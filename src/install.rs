//! Installs, updates and removes add-ins with their own setup programs.

use crate::apps::{App, Setup};
use crate::catalog::{self, Release};
use crate::detect::{self, Uninstall};
use std::ffi::OsStr;
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::atomic::AtomicBool;
use std::time::{Duration, Instant};

pub enum Step {
    Downloading(u64),
    Installing,
}

fn make_folder(name: &str) -> Result<PathBuf, String> {
    let folder = data_folder().join(name);
    std::fs::create_dir_all(&folder).map_err(|error| format!("Couldn't create {}: {error}", folder.display()))?;
    Ok(folder)
}

pub fn data_folder() -> PathBuf {
    let root = std::env::var_os("LOCALAPPDATA").map(PathBuf::from).unwrap_or_else(std::env::temp_dir);
    if cfg!(test) {
        return root.join("RRay").join("Tools-test");
    }
    let target = root.join("RRay").join("Tools");
    if !target.exists() {
        let legacy = root.join("AddinLauncher");
        if legacy.exists() {
            let _ = std::fs::create_dir_all(&target);
            if let Ok(entries) = std::fs::read_dir(&legacy) {
                for entry in entries.flatten() {
                    let from = entry.path();
                    let to = target.join(entry.file_name());
                    if from.is_file() && !to.exists() {
                        let _ = std::fs::copy(&from, &to);
                    }
                }
            }
        }
    }
    target
}

fn solidworks_closed(app: &App) -> Result<(), String> {
    if !app.addin.is_empty() && detect::solidworks_running() {
        return Err("SolidWorks is open. Save your work, close SolidWorks and try again.".into());
    }
    Ok(())
}

/// Installs or updates one add-in.
pub fn install(app: &App, release: &Release, cancel: &AtomicBool, mut step: impl FnMut(Step)) -> Result<(), String> {
    solidworks_closed(app)?;
    let extension = if matches!(app.setup, Setup::Msi(..)) { "msi" } else { "exe" };
    let file = make_folder("downloads")?.join(format!("{}-{}.{extension}", app.id, release.version));
    catalog::download(release, &file, cancel, |done| step(Step::Downloading(done)))?;
    step(Step::Installing);
    let result = run_setup(app, release, &file);
    let _ = std::fs::remove_file(&file);
    result
}

fn run_setup(app: &App, release: &Release, file: &Path) -> Result<(), String> {
    let locked = catalog::lock(release, file)?;
    // It could have been opened during a long download.
    solidworks_closed(app)?;
    let log = make_folder("logs")?.join(format!("{}.log", app.id));
    let code = match app.setup {
        Setup::Inno(_) => run(inno(file, &log))?,
        Setup::Msi(..) => run(msi("/i", file.as_os_str(), &log))?,
    };
    drop(locked);
    outcome(&app.setup, code, &log)?;

    let version = detect::installed(app).and_then(|installed| installed.version);
    if version.as_deref().and_then(catalog::parse_version) != catalog::parse_version(&release.version) {
        return Err(format!("Setup finished, but version {} isn't installed. Details: {}", release.version, log.display()));
    }
    if !detect::registered(app) {
        return Err(format!("{} was copied, but it couldn't be registered with SolidWorks. Details: {}", app.name, log.display()));
    }
    Ok(())
}

/// The setup program is started as the current user and asks for administrator permission itself. That way it still
/// knows whose SolidWorks settings to change when an administrator types a different account's password.
fn inno(program: &Path, log: &Path) -> Command {
    let mut command = Command::new(program);
    command.args(["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"]);
    // Inno Setup wants the quotes after the equals sign.
    command.raw_arg(format!("/LOG=\"{}\"", log.display()));
    command
}

fn msi(action: &str, target: &OsStr, log: &Path) -> Command {
    let system = std::env::var_os("SystemRoot").map(PathBuf::from).unwrap_or_else(|| r"C:\Windows".into());
    let mut command = Command::new(system.join(r"System32\msiexec.exe"));
    command.arg(action).arg(target).args(["/passive", "/norestart", "/l*v"]).arg(log);
    command
}

fn run(mut command: Command) -> Result<i32, String> {
    let status = command.status().map_err(|error| format!("Setup couldn't start: {error}"))?;
    Ok(status.code().unwrap_or(-1))
}

fn outcome(setup: &Setup, code: i32, log: &Path) -> Result<(), String> {
    match (setup, code) {
        (_, 0) | (Setup::Msi(..), 3010 | 1641) => Ok(()),
        (Setup::Inno(_), 2 | 5) | (Setup::Msi(..), 1602) => {
            Err("Permission wasn't given, or setup was cancelled. Nothing was changed.".into())
        }
        (Setup::Msi(..), 1618) => Err("Another installation is running. Wait for it to finish and try again.".into()),
        // Inno Setup gives 1 both when permission is refused and when it can't begin.
        (Setup::Inno(_), 1) => Err("Setup didn't start. Click Yes when Windows asks for permission, and make sure SolidWorks is closed.".into()),
        _ => Err(format!("Setup failed (code {code}). Details: {}", log.display())),
    }
}

pub fn uninstall(app: &App) -> Result<(), String> {
    solidworks_closed(app)?;
    let Some(uninstall) = detect::installed(app).and_then(|installed| installed.uninstall) else {
        return Err(format!("{} wasn't installed with a setup program, so it can't be uninstalled from here.", app.name));
    };
    let log = make_folder("logs")?.join(format!("{}-uninstall.log", app.id));
    let code = match &uninstall {
        Uninstall::Inno(program) => run(inno(program, &log))?,
        Uninstall::Msi(product) => run(msi("/x", product.as_ref(), &log))?,
    };
    outcome(&app.setup, code, &log)?;
    // The uninstaller hands over to a copy of itself, which can take a moment to finish.
    let start = Instant::now();
    while detect::installed(app).is_some_and(|installed| installed.uninstall.is_some()) {
        if start.elapsed() > Duration::from_secs(20) {
            return Err(format!("{} is still installed. Details: {}", app.name, log.display()));
        }
        std::thread::sleep(Duration::from_millis(250));
    }
    Ok(())
}

/// Downloads the launcher's own update and starts it. The launcher has to close right after; setup opens it again.
pub fn update_launcher(release: &Release, cancel: &AtomicBool, progress: impl FnMut(u64)) -> Result<(), String> {
    let file = make_folder("downloads")?.join(format!("launcher-{}.exe", release.version));
    catalog::download(release, &file, cancel, progress)?;
    // Verify and lock the file across spawn so it can't be swapped before Windows starts it.
    let locked = catalog::lock(release, &file)?;
    let log = make_folder("logs")?.join("launcher.log");
    let mut command = inno(&file, &log);
    command.arg("/RELAUNCH=1");
    let result = command.spawn().map(|_| ()).map_err(|error| format!("The update couldn't start: {error}"));
    drop(locked);
    result
}

/// Clears setup programs left from an earlier run, such as the launcher's own update.
pub fn clean_downloads() {
    if let Ok(files) = std::fs::read_dir(data_folder().join("downloads")) {
        for file in files.flatten() {
            let _ = std::fs::remove_file(file.path());
        }
    }
}

#[cfg(test)]
#[path = "install_cycle.rs"]
mod install_cycle;
