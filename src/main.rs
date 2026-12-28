#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

// RRay Tools Launcher: installs, updates and removes the SolidWorks add-ins listed in apps.rs.

mod apps;
mod catalog;
mod detect;
mod install;

use catalog::Catalog;
use install::Step;
use serde_json::{json, Value};
use std::process::Command;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use tauri::{AppHandle, Emitter, Manager, State};

#[derive(Default)]
struct Launcher {
    catalog: Mutex<Option<Catalog>>,
    /// One setup program at a time: Windows Installer refuses two, and they'd each ask for permission.
    busy: AtomicBool,
    cancel: AtomicBool,
}

impl Launcher {
    fn catalog(&self) -> Option<Catalog> {
        self.catalog.lock().unwrap().clone()
    }
}

type Shared = Arc<Launcher>;

/// Marks the launcher as busy until it's dropped, however the work ends.
struct Busy(Shared);

impl Busy {
    fn start(launcher: &Shared) -> Result<Busy, String> {
        if launcher.busy.swap(true, Ordering::SeqCst) {
            return Err("Something is already being installed. Wait for it to finish.".into());
        }
        launcher.cancel.store(false, Ordering::SeqCst);
        Ok(Busy(launcher.clone()))
    }
}

impl Drop for Busy {
    fn drop(&mut self) {
        self.0.busy.store(false, Ordering::SeqCst);
    }
}

async fn in_background<T: Send + 'static>(work: impl FnOnce() -> T + Send + 'static) -> Result<T, String> {
    tauri::async_runtime::spawn_blocking(work).await.map_err(|error| error.to_string())
}

fn saved_catalog() -> std::path::PathBuf {
    install::data_folder().join("catalog.json")
}

/// Everything the window shows, read fresh from Windows. Only published add-ins are listed: one that isn't in the
/// catalog yet stays out of sight, even on a PC that has it.
fn describe(launcher: &Launcher) -> Value {
    let catalog = launcher.catalog();
    let version = env!("CARGO_PKG_VERSION");
    let apps: Vec<Value> = apps::APPS
        .iter()
        .filter_map(|app| {
            let release = catalog.as_ref()?.release(app.id)?;
            let installed = detect::installed(app);
            let current = installed.as_ref().and_then(|installed| installed.version.as_deref());
            let update = current.is_some_and(|current| catalog::is_newer(&release.version, current));
            let can_open = match (app.program, installed.as_ref().and_then(|installed| installed.folder.as_ref())) {
                (Some(program), Some(folder)) => folder.join(program).is_file(),
                _ => false,
            };
            Some(json!({
                "id": app.id, "name": app.name, "description": app.description, "details": app.details,
                "installed": installed, "release": release, "update": update, "canOpen": can_open,
            }))
        })
        .collect();
    let update = catalog.and_then(|catalog| catalog.launcher).filter(|release| catalog::is_newer(&release.version, version));
    json!({
        "version": version, "launcherUpdate": update, "apps": apps, "solidworksOpen": detect::solidworks_running(),
    })
}

#[tauri::command]
async fn read_state(launcher: State<'_, Shared>) -> Result<Value, String> {
    let launcher = launcher.inner().clone();
    in_background(move || describe(&launcher)).await
}

/// Gets the current versions from GitHub. The last ones received are kept if that fails.
#[tauri::command]
async fn check_for_updates(launcher: State<'_, Shared>) -> Result<(), String> {
    let launcher = launcher.inner().clone();
    in_background(move || {
        let catalog = catalog::fetch(&saved_catalog())?;
        *launcher.catalog.lock().unwrap() = Some(catalog);
        Ok(())
    })
    .await?
}

fn report(window: &AppHandle, id: &str, phase: &str, percent: u64) {
    let _ = window.emit("progress", json!({ "id": id, "phase": phase, "percent": percent }));
}

/// Reports download progress, at most once per percent.
fn download_reporter(window: AppHandle, id: String, total: u64) -> impl FnMut(u64) {
    let mut last = None;
    move |done| {
        let percent = done * 100 / total.max(1);
        if last != Some(percent) {
            last = Some(percent);
            report(&window, &id, "downloading", percent);
        }
    }
}

#[tauri::command]
async fn install_app(window: AppHandle, launcher: State<'_, Shared>, id: String) -> Result<(), String> {
    let launcher = launcher.inner().clone();
    let busy = Busy::start(&launcher)?;
    in_background(move || {
        let _busy = busy;
        let app = apps::find(&id).ok_or("Unknown add-in.")?;
        let release = launcher
            .catalog()
            .and_then(|catalog| catalog.release(&id).cloned())
            .ok_or_else(|| format!("{} hasn't been published yet.", app.name))?;
        let mut downloading = download_reporter(window.clone(), id.clone(), release.size);
        downloading(0);
        install::install(app, &release, &launcher.cancel, |step| match step {
            Step::Downloading(done) => downloading(done),
            Step::Installing => report(&window, &id, "installing", 100),
        })
    })
    .await?
}

#[tauri::command]
async fn uninstall_app(window: AppHandle, launcher: State<'_, Shared>, id: String) -> Result<(), String> {
    let busy = Busy::start(launcher.inner())?;
    in_background(move || {
        let _busy = busy;
        let app = apps::find(&id).ok_or("Unknown add-in.")?;
        report(&window, &id, "uninstalling", 100);
        install::uninstall(app)
    })
    .await?
}

#[tauri::command]
async fn update_launcher(window: AppHandle, launcher: State<'_, Shared>) -> Result<(), String> {
    let launcher = launcher.inner().clone();
    let busy = Busy::start(&launcher)?;
    in_background(move || {
        let _busy = busy;
        let release =
            launcher.catalog().and_then(|catalog| catalog.launcher).ok_or("There's no update for the launcher.")?;
        let downloading = download_reporter(window.clone(), "launcher".into(), release.size);
        install::update_launcher(&release, &launcher.cancel, downloading)?;
        window.exit(0);
        Ok(())
    })
    .await?
}

/// Stops the current download. A setup program that has started runs to its end.
#[tauri::command]
fn cancel_download(launcher: State<'_, Shared>) {
    launcher.cancel.store(true, Ordering::SeqCst);
}

#[tauri::command]
fn open_app(id: String) -> Result<(), String> {
    let app = apps::find(&id).ok_or("Unknown add-in.")?;
    let folder = detect::installed(app).and_then(|installed| installed.folder);
    let (Some(program), Some(folder)) = (app.program, folder) else {
        return Err(format!("Open {} from inside SolidWorks.", app.name));
    };
    Command::new(folder.join(program))
        .current_dir(&folder)
        .spawn()
        .map(|_| ())
        .map_err(|error| format!("{} couldn't be opened: {error}", app.name))
}

#[tauri::command]
fn show_folder(id: String) -> Result<(), String> {
    let app = apps::find(&id).ok_or("Unknown add-in.")?;
    let folder = detect::installed(app).and_then(|installed| installed.folder).ok_or("It isn't installed.")?;
    Command::new("explorer.exe").arg(folder).spawn().map(|_| ()).map_err(|error| error.to_string())
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_single_instance::init(|app, _, _| {
            if let Some(window) = app.get_webview_window("main") {
                let _ = window.unminimize();
                let _ = window.set_focus();
            }
        }))
        .manage(Shared::default())
        // A second launcher stops before this, so it can't clear a download the first one is making.
        .setup(|app| {
            install::clean_downloads();
            *app.state::<Shared>().catalog.lock().unwrap() = catalog::saved(&saved_catalog());
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            read_state,
            check_for_updates,
            install_app,
            uninstall_app,
            update_launcher,
            cancel_download,
            open_app,
            show_folder
        ])
        .run(tauri::generate_context!())
        .expect("the window couldn't be opened");
}
