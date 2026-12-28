//! Downloads, installs, updates and removes a real setup program that installs one text file for this user only.
//! Needs Inno Setup 6 to build it; it asks for no permission and touches none of the add-ins.

use super::*;
use sha2::{Digest, Sha256};
use std::io::{Read, Write};
use std::net::TcpListener;

const FIXTURE: App = App {
    id: "launcher-test",
    legacy_id: "",
    name: "Launcher test",
    description: "",
    details: "",
    setup: Setup::Inno("{A060D023-C943-4B87-AF4A-68580601182C}"),
    addin: "",
    program: None,
};

fn build_setup(version: &str) -> Vec<u8> {
    let folder = Path::new(env!("CARGO_MANIFEST_DIR")).join("build").join("test-setup");
    let compiler = PathBuf::from(std::env::var_os("ProgramFiles(x86)").unwrap()).join(r"Inno Setup 6\ISCC.exe");
    let status = Command::new(compiler)
        .arg("/Q")
        .arg(format!("/DAppVersion={version}"))
        .arg(format!("/O{}", folder.display()))
        .arg(Path::new(env!("CARGO_MANIFEST_DIR")).join(r"tests\fixture.iss"))
        .status()
        .expect("Inno Setup 6 is needed for this test");
    assert!(status.success());
    std::fs::read(folder.join(format!("launcher-test-{version}.exe"))).unwrap()
}

/// Serves one file to every request, and returns its address.
fn serve(content: Vec<u8>) -> String {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let address = format!("http://{}/setup.exe", listener.local_addr().unwrap());
    std::thread::spawn(move || {
        for stream in listener.incoming() {
            let mut stream = stream.unwrap();
            let _ = stream.read(&mut [0u8; 4096]);
            let _ = write!(stream, "HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n", content.len());
            let _ = stream.write_all(&content);
        }
    });
    address
}

fn release(version: &str, content: Vec<u8>) -> Release {
    Release {
        version: version.into(),
        sha256: Sha256::digest(&content).iter().map(|byte| format!("{byte:02x}")).collect(),
        size: content.len() as u64,
        url: serve(content),
        notes: String::new(),
    }
}

fn installed_version() -> Option<String> {
    detect::installed(&FIXTURE).and_then(|installed| installed.version)
}

#[test]
fn installs_updates_and_uninstalls() {
    if installed_version().is_some() {
        uninstall(&FIXTURE).unwrap();
    }
    let keep_going = AtomicBool::new(false);
    let (first, second) = (release("1.0.0", build_setup("1.0.0")), release("1.1.0", build_setup("1.1.0")));

    let mut downloaded = 0;
    install(&FIXTURE, &first, &keep_going, |step| {
        if let Step::Downloading(done) = step {
            downloaded = done;
        }
    })
    .unwrap();
    assert_eq!(downloaded, first.size);
    assert_eq!(installed_version().as_deref(), Some("1.0.0"));

    // A file that doesn't match its checksum is never run.
    let damaged = Release { sha256: "0".repeat(64), ..second.clone() };
    assert!(install(&FIXTURE, &damaged, &keep_going, |_| ()).unwrap_err().contains("checksum"));
    let short = Release { size: second.size - 1, ..second.clone() };
    assert!(install(&FIXTURE, &short, &keep_going, |_| ()).unwrap_err().contains("checksum"));
    assert_eq!(install(&FIXTURE, &second, &AtomicBool::new(true), |_| ()).unwrap_err(), catalog::CANCELLED);
    assert_eq!(installed_version().as_deref(), Some("1.0.0"));

    // A setup program that installs another version than the catalog says is reported.
    let mislabelled = Release { version: "9.0.0".into(), ..first.clone() };
    assert!(install(&FIXTURE, &mislabelled, &keep_going, |_| ()).unwrap_err().contains("isn't installed"));

    install(&FIXTURE, &second, &keep_going, |_| ()).unwrap();
    assert_eq!(installed_version().as_deref(), Some("1.1.0"));
    let folder = detect::installed(&FIXTURE).unwrap().folder.unwrap();
    assert!(folder.join("version.txt").is_file());

    assert_eq!(std::fs::read_dir(data_folder().join("downloads")).unwrap().count(), 0, "a download was left behind");
    uninstall(&FIXTURE).unwrap();
    assert_eq!(detect::installed(&FIXTURE), None);
    assert!(uninstall(&FIXTURE).is_err());
    // The uninstaller keeps its log open for a moment after its entry is gone.
    let start = Instant::now();
    while std::fs::remove_dir_all(data_folder()).is_err() && start.elapsed() < Duration::from_secs(10) {
        std::thread::sleep(Duration::from_millis(200));
    }
    assert!(!data_folder().exists());
}

#[test]
fn a_locked_download_cannot_be_changed() {
    let file = std::env::temp_dir().join(format!("launcher-lock-{}.bin", std::process::id()));
    std::fs::write(&file, b"setup").unwrap();
    let release = Release {
        version: "1".into(),
        url: String::new(),
        sha256: Sha256::digest(b"setup").iter().map(|byte| format!("{byte:02x}")).collect(),
        size: 5,
        notes: String::new(),
    };
    let locked = catalog::lock(&release, &file).unwrap();
    assert!(std::fs::write(&file, b"other").is_err());
    assert!(std::fs::remove_file(&file).is_err());
    assert!(std::fs::rename(&file, file.with_extension("old")).is_err());
    drop(locked);
    std::fs::write(&file, b"other").unwrap();
    assert!(catalog::lock(&release, &file).is_err());
    std::fs::remove_file(&file).unwrap();
}
