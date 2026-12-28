//! The list of current versions, published with every release, and the downloads it points to.

use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::fs::File;
use std::io::{Read, Write};
use std::path::Path;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

/// Only files released from this account are ever downloaded, whatever the catalog says.
const TRUSTED: &str = "https://github.com/3Djuche/";
const CATALOG_URL: &str = "https://github.com/3Djuche/Addin-Launcher/releases/latest/download/catalog.json";
const LARGEST_SETUP: u64 = 2 * 1024 * 1024 * 1024;

pub const CANCELLED: &str = "Cancelled.";
const DAMAGED: &str = "The download doesn't match the published checksum, so it wasn't installed. Try again.";

#[derive(Clone, Debug, Deserialize, Serialize)]
pub struct Release {
    pub version: String,
    pub url: String,
    pub sha256: String,
    pub size: u64,
    #[serde(default)]
    pub notes: String,
}

#[derive(Clone, Debug, Deserialize)]
pub struct Entry {
    pub id: String,
    #[serde(flatten)]
    pub release: Release,
}

#[derive(Clone, Debug, Deserialize)]
pub struct Catalog {
    pub schema: u32,
    pub launcher: Option<Release>,
    pub apps: Vec<Entry>,
}

impl Catalog {
    pub fn release(&self, id: &str) -> Option<&Release> {
        let legacy = crate::apps::find(id).map(|app| app.legacy_id);
        self.apps
            .iter()
            .find(|entry| entry.id == id || legacy == Some(entry.id.as_str()))
            .map(|entry| &entry.release)
    }

    pub fn parse(text: &str) -> Result<Catalog, String> {
        let catalog: Catalog =
            serde_json::from_str(text).map_err(|error| format!("The list of versions couldn't be read: {error}"))?;
        if catalog.schema != 1 {
            return Err("The list of versions needs a newer RRay Tools Launcher. Download it again from GitHub.".into());
        }
        for release in catalog.apps.iter().map(|entry| &entry.release).chain(catalog.launcher.iter()) {
            release.check()?;
        }
        Ok(catalog)
    }
}

impl Release {
    fn check(&self) -> Result<(), String> {
        let trusted = self.url.starts_with(TRUSTED) && !self.url.contains("..") && !self.url.contains(['?', '#', '\\', '%']);
        let hash = self.sha256.len() == 64 && self.sha256.bytes().all(|byte| byte.is_ascii_hexdigit());
        if !trusted || !hash || parse_version(&self.version).is_none() || self.size == 0 || self.size > LARGEST_SETUP {
            return Err(format!("The list of versions has an entry that isn't valid: {}", self.url));
        }
        Ok(())
    }
}

/// "1.2.3" as numbers, without trailing zeros, so 1.2 and 1.2.0.0 are the same version.
pub fn parse_version(text: &str) -> Option<Vec<u64>> {
    let mut parts = text.trim().split('.').map(|part| part.parse().ok()).collect::<Option<Vec<u64>>>()?;
    while parts.last() == Some(&0) {
        parts.pop();
    }
    Some(parts)
}

/// Whether `available` is newer than `installed`. A version that can't be read counts as older.
pub fn is_newer(available: &str, installed: &str) -> bool {
    parse_version(available) > parse_version(installed)
}

fn agent() -> ureq::Agent {
    ureq::Agent::config_builder()
        .https_only(!cfg!(test))
        .timeout_connect(Some(Duration::from_secs(20)))
        .timeout_recv_response(Some(Duration::from_secs(30)))
        .timeout_recv_body(Some(Duration::from_secs(60)))
        .tls_config(ureq::tls::TlsConfig::builder().root_certs(ureq::tls::RootCerts::PlatformVerifier).build())
        .build()
        .into()
}

fn explain(error: ureq::Error) -> String {
    match error {
        ureq::Error::StatusCode(404) => "Not found on GitHub. It may not have been published yet.".into(),
        ureq::Error::StatusCode(code) => format!("GitHub answered with error {code}. Try again in a few minutes."),
        other => format!("Couldn't reach GitHub. Check the internet connection. ({other})"),
    }
}

/// Gets the published catalog, and keeps a copy at `saved` for when there's no connection.
pub fn fetch(saved: &Path) -> Result<Catalog, String> {
    let mut response = agent().get(CATALOG_URL).call().map_err(explain)?;
    let text = response.body_mut().with_config().limit(1024 * 1024).read_to_string().map_err(explain)?;
    let catalog = Catalog::parse(&text)?;
    if let Some(folder) = saved.parent() {
        let _ = std::fs::create_dir_all(folder);
    }
    let temp = saved.with_extension("json.tmp");
    if std::fs::write(&temp, text).is_ok() {
        if std::fs::rename(&temp, saved).is_err() {
            let _ = std::fs::remove_file(&temp);
        }
    }
    Ok(catalog)
}

/// The catalog from the last successful check, held to the same rules as a new one.
pub fn saved(path: &Path) -> Option<Catalog> {
    Catalog::parse(&std::fs::read_to_string(path).ok()?).ok()
}

/// Downloads a setup program and checks it against the catalog. On any failure nothing is left behind.
pub fn download(release: &Release, target: &Path, cancel: &AtomicBool, progress: impl FnMut(u64)) -> Result<(), String> {
    let result = download_to(release, target, cancel, progress);
    if result.is_err() {
        let _ = std::fs::remove_file(target);
    }
    result
}

fn download_to(release: &Release, target: &Path, cancel: &AtomicBool, mut progress: impl FnMut(u64)) -> Result<(), String> {
    let mut response = agent().get(&release.url).call().map_err(explain)?;
    let mut body = response.body_mut().with_config().limit(LARGEST_SETUP).reader();
    let mut file = File::create(target).map_err(|error| format!("Couldn't save the download: {error}"))?;
    let mut hash = Sha256::new();
    let mut buffer = vec![0u8; 256 * 1024];
    let mut done = 0u64;
    loop {
        if cancel.load(Ordering::Relaxed) {
            return Err(CANCELLED.into());
        }
        let count = body.read(&mut buffer).map_err(|error| format!("The download stopped: {error}"))?;
        if count == 0 {
            break;
        }
        done += count as u64;
        if done > release.size {
            return Err(DAMAGED.into());
        }
        hash.update(&buffer[..count]);
        file.write_all(&buffer[..count]).map_err(|error| format!("Couldn't save the download: {error}"))?;
        progress(done);
    }
    file.sync_all().map_err(|error| format!("Couldn't save the download: {error}"))?;
    if done != release.size || !same_hash(&hash.finalize(), &release.sha256) {
        return Err(DAMAGED.into());
    }
    Ok(())
}

fn same_hash(actual: &[u8], expected: &str) -> bool {
    actual.iter().map(|byte| format!("{byte:02x}")).collect::<String>().eq_ignore_ascii_case(expected)
}

/// Opens a downloaded setup program so that nothing can change or replace it, and checks it once more. It runs as
/// administrator, so it must still be the checked file when it starts: keep the result until it has finished.
pub fn lock(release: &Release, path: &Path) -> Result<File, String> {
    use std::os::windows::fs::OpenOptionsExt;
    const FILE_SHARE_READ: u32 = 1;
    let mut file = File::options()
        .read(true)
        .share_mode(FILE_SHARE_READ)
        .open(path)
        .map_err(|error| format!("Couldn't open the download: {error}"))?;
    let mut hash = Sha256::new();
    std::io::copy(&mut file, &mut hash).map_err(|error| format!("Couldn't read the download: {error}"))?;
    if !same_hash(&hash.finalize(), &release.sha256) {
        return Err(DAMAGED.into());
    }
    Ok(file)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn text(url: &str, version: &str) -> String {
        let hash = "a".repeat(64);
        format!(r#"{{"schema":1,"launcher":null,"apps":[{{"id":"auto-bom","version":"{version}","url":"{url}","sha256":"{hash}","size":5}}]}}"#)
    }

    #[test]
    fn versions_compare_as_numbers() {
        assert!(is_newer("0.10.0", "0.9.9"));
        assert!(is_newer("1.0.1", "1.0"));
        assert!(!is_newer("1.0.0.0", "1.0"));
        assert!(!is_newer("0.9.0", "1.0.0"));
        assert!(is_newer("1.0.0", "unknown"));
    }

    #[test]
    fn only_trusted_downloads_are_accepted() {
        assert!(Catalog::parse(&text("https://github.com/3Djuche/Auto-Export/releases/download/v1/a.exe", "1.0.0")).is_ok());
        for url in [
            "https://github.com/3Djuche.evil.com/a.exe",
            "https://github.com/someone/a.exe",
            "http://github.com/3Djuche/a.exe",
            "https://github.com/3Djuche/../someone/a.exe",
            "https://github.com/3Djuche/%2e%2e/someone/a.exe",
        ] {
            assert!(Catalog::parse(&text(url, "1.0.0")).is_err(), "{url}");
        }
        assert!(Catalog::parse(&text("https://github.com/3Djuche/a.exe", "new")).is_err());
        assert!(Catalog::parse(&text("https://github.com/3Djuche/a.exe", "1").replace("\"schema\":1", "\"schema\":2")).is_err());
    }

    /// Checks a catalog made by scripts\New-Release.ps1: set CATALOG to its path, then
    /// cargo test release_catalog -- --ignored
    #[test]
    #[ignore]
    fn release_catalog() {
        let text = std::fs::read_to_string(std::env::var("CATALOG").unwrap()).unwrap();
        let catalog = Catalog::parse(&text).unwrap();
        for entry in &catalog.apps {
            assert!(crate::apps::find(&entry.id).is_some(), "the launcher doesn't know {}", entry.id);
        }
    }
}
