//! What is installed on this PC, read from Windows itself, so tools installed by hand are found too.

use crate::apps::{App, Setup};
use serde::Serialize;
use std::path::{Path, PathBuf};
use windows_sys::Win32::Foundation::{CloseHandle, INVALID_HANDLE_VALUE};
use windows_sys::Win32::System::ApplicationInstallationAndServicing::{MsiEnumRelatedProductsW, MsiGetProductInfoW};
use windows_sys::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W, TH32CS_SNAPPROCESS,
};
use winreg::enums::{HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, KEY_READ, KEY_WOW64_64KEY};
use winreg::RegKey;

#[derive(Clone, Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Installed {
    /// The version the setup program recorded. None when the add-in was registered some other way.
    pub version: Option<String>,
    /// The folder SolidWorks loads the add-in from.
    pub folder: Option<PathBuf>,
    /// Set when a setup program installed one copy but SolidWorks loads a different one, such as a development build.
    pub other_copy: bool,
    #[serde(skip)]
    pub uninstall: Option<Uninstall>,
}

#[derive(Clone, Debug, PartialEq)]
pub enum Uninstall {
    Inno(PathBuf),
    Msi(String),
}

struct Record {
    version: String,
    folder: Option<PathBuf>,
    uninstall: Uninstall,
}

pub fn installed(app: &App) -> Option<Installed> {
    let record = match app.setup {
        Setup::Inno(id) => inno_record(id),
        Setup::Msi(code, default_folder) => msi_record(code, default_folder),
    };
    let loaded = addin_folder(app.addin);
    match record {
        Some(record) => {
            let other_copy = match (&record.folder, &loaded) {
                (Some(own), Some(loaded)) => !same_folder(own, loaded),
                _ => false,
            };
            Some(Installed {
                version: Some(record.version),
                folder: loaded.or(record.folder),
                other_copy,
                uninstall: Some(record.uninstall),
            })
        }
        None => loaded.map(|folder| Installed { folder: Some(folder), ..Installed::default() }),
    }
}

/// Whether SolidWorks can find the add-in after its setup program ran. Some setup programs report success even when
/// registering the add-in failed.
pub fn registered(app: &App) -> bool {
    app.addin.is_empty() || addin_folder(app.addin).is_some()
}

fn inno_record(id: &str) -> Option<Record> {
    let path = format!(r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{id}_is1");
    let key = [HKEY_LOCAL_MACHINE, HKEY_CURRENT_USER]
        .into_iter()
        .find_map(|root| RegKey::predef(root).open_subkey_with_flags(&path, KEY_READ | KEY_WOW64_64KEY).ok())?;
    let command: String = key.get_value("UninstallString").ok()?;
    let program = uninstall_executable(&command)?;
    // What's left of an install whose files were deleted by hand isn't an install.
    if !program.is_file() {
        return None;
    }
    let folder = key.get_value::<String, _>("InstallLocation").ok().filter(|text| !text.is_empty()).map(PathBuf::from);
    Some(Record { version: key.get_value("DisplayVersion").ok()?, folder, uninstall: Uninstall::Inno(program) })
}

fn uninstall_executable(command: &str) -> Option<PathBuf> {
    let trimmed = command.trim();
    if trimmed.is_empty() {
        return None;
    }
    let exe = if let Some(rest) = trimmed.strip_prefix('"') {
        rest.split('"').next()?
    } else {
        trimmed
    };
    (!exe.is_empty()).then(|| PathBuf::from(exe))
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain([0]).collect()
}

fn msi_record(upgrade_code: &str, default_folder: Option<&str>) -> Option<Record> {
    let mut product = [0u16; 39];
    if unsafe { MsiEnumRelatedProductsW(wide(upgrade_code).as_ptr(), 0, 0, product.as_mut_ptr()) } != 0 {
        return None;
    }
    let info = |name: &str| {
        let mut buffer = [0u16; 1024];
        let mut length = buffer.len() as u32;
        let code = unsafe { MsiGetProductInfoW(product.as_ptr(), wide(name).as_ptr(), buffer.as_mut_ptr(), &mut length) };
        (code == 0 && length > 0).then(|| String::from_utf16_lossy(&buffer[..length as usize]))
    };
    let version = info("VersionString")?;
    let folder = info("InstallLocation").map(PathBuf::from).or_else(|| {
        default_folder.and_then(|name| std::env::var_os("ProgramFiles").map(|root| PathBuf::from(root).join(name)))
    });
    Some(Record { version, folder, uninstall: Uninstall::Msi(String::from_utf16_lossy(&product[..38])) })
}

/// The folder of the DLL SolidWorks loads for an add-in, if it's registered and the DLL exists.
fn addin_folder(class: &str) -> Option<PathBuf> {
    if class.is_empty() {
        return None;
    }
    let machine = RegKey::predef(HKEY_LOCAL_MACHINE);
    machine.open_subkey_with_flags(format!(r"SOFTWARE\SolidWorks\AddIns\{class}"), KEY_READ | KEY_WOW64_64KEY).ok()?;
    let code_base: String = RegKey::predef(HKEY_CLASSES_ROOT)
        .open_subkey_with_flags(format!(r"CLSID\{class}\InprocServer32"), KEY_READ | KEY_WOW64_64KEY)
        .ok()?
        .get_value("CodeBase")
        .ok()?;
    let file = code_base_path(&code_base);
    if !file.is_file() {
        return None;
    }
    file.parent().map(Path::to_path_buf)
}

fn code_base_path(text: &str) -> PathBuf {
    let path = text.strip_prefix("file:///").unwrap_or(text);
    PathBuf::from(path.replace("%20", " ").replace('/', "\\"))
}

fn same_folder(a: &Path, b: &Path) -> bool {
    let plain = |path: &Path| path.to_string_lossy().trim_end_matches('\\').to_lowercase();
    plain(a) == plain(b)
}

pub fn solidworks_running() -> bool {
    unsafe {
        let snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if snapshot == INVALID_HANDLE_VALUE {
            return false;
        }
        let mut entry: PROCESSENTRY32W = std::mem::zeroed();
        entry.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
        let mut found = false;
        let mut more = Process32FirstW(snapshot, &mut entry);
        while more != 0 && !found {
            let end = entry.szExeFile.iter().position(|unit| *unit == 0).unwrap_or(entry.szExeFile.len());
            found = String::from_utf16_lossy(&entry.szExeFile[..end]).eq_ignore_ascii_case("SLDWORKS.exe");
            more = Process32NextW(snapshot, &mut entry);
        }
        CloseHandle(snapshot);
        found
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn code_base_becomes_a_windows_path() {
        assert_eq!(code_base_path("file:///C:/Program Files/A%20B/x.DLL"), PathBuf::from(r"C:\Program Files\A B\x.DLL"));
        assert!(same_folder(Path::new(r"C:\Program Files\A\"), Path::new(r"c:\program files\a")));
    }

    #[test]
    fn uninstall_executable_handles_quotes_and_args() {
        assert_eq!(
            uninstall_executable(r#""C:\Program Files\App\unins000.exe" /SILENT"#),
            Some(PathBuf::from(r"C:\Program Files\App\unins000.exe"))
        );
        assert_eq!(
            uninstall_executable(r"C:\App\unins000.exe"),
            Some(PathBuf::from(r"C:\App\unins000.exe"))
        );
        assert_eq!(uninstall_executable("   "), None);
    }

    /// Prints what's found on this PC: cargo test this_pc -- --ignored --nocapture
    #[test]
    #[ignore]
    fn this_pc() {
        println!("SolidWorks running: {}", solidworks_running());
        for app in crate::apps::APPS {
            println!("{}: {:?}", app.name, installed(app));
        }
    }
}
