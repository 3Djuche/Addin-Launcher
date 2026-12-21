; A stand-in for an add-in's setup program, used by src\install_cycle.rs. Installs for this user only.
[Setup]
AppId={{A060D023-C943-4B87-AF4A-68580601182C}
AppName=Launcher test
AppVersion={#AppVersion}
DefaultDirName={localappdata}\AddinLauncher-test-app
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputBaseFilename=launcher-test-{#AppVersion}

[Files]
Source: "fixture.iss"; DestDir: "{app}"; DestName: "version.txt"; Flags: ignoreversion
