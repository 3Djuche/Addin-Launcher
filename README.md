# Add-in Launcher

One window that installs, updates, opens and uninstalls the 3Djuche SolidWorks add-ins. Modeled on
[ArtCraft Launcher](https://github.com/storytold/craft-launcher); no code from it is used.

## How it works

- Every release of this repository holds the add-ins' setup programs and a `catalog.json` with their versions, sizes
  and SHA-256 checksums. The launcher reads the latest one when it opens and every 4 hours while it's open. Only
  add-ins in the catalog are shown, and only add-ins with a public repository are put in it.
- It only downloads from `https://github.com/3Djuche/`. Each download is checked against its checksum, then locked so
  it can't be changed before it runs.
- What's installed is read from Windows, so add-ins installed by hand show up too. An add-in registered without a setup
  program (`Install.cmd`, or a development build) is marked, and is only replaced after you confirm.
- Setup programs run without their own windows. Windows asks for permission once per add-in. SolidWorks has to be closed.
- The launcher installs for the current user, without an administrator, and updates itself.

Downloads and setup logs are in `%LOCALAPPDATA%\AddinLauncher`.

## Releasing

1. Raise the version of each add-in that changed. Without a new version number nobody is offered the update.
2. Build its setup program: `Package.cmd` in Auto-Cut-List, Auto-Export, Auto BOM and Drawing-Editor, or
   `scripts\Build-Installer.ps1 -ProductVersion 1.0.1` in FastFeatureTree.
3. If the launcher changed, raise its version in `tauri.conf.json` and `Cargo.toml`, and run `scripts\Package.ps1`.
4. Run `scripts\New-Release.ps1`. It collects the public add-ins in `release\<date>\`, stops if a published version's contents
   changed without a new number, and prints the command that publishes the release.

Never change an add-in's AppId or UpgradeCode: they're how the launcher finds it (`src\apps.rs`). A new add-in needs an
entry there, an icon in `ui\icons\<id>.png` and a line in `scripts\New-Release.ps1`.

## Building and testing

Needs Rust (MSVC) and Inno Setup 6. `cargo run` opens the launcher.

`cargo test` also installs, updates and uninstalls a small stand-in program for the current user. It doesn't touch the
add-ins. `cargo test this_pc -- --ignored --nocapture` prints what's installed on this PC.

Licensed under MIT or Apache-2.0.
