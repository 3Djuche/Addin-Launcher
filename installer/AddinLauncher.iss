; Add-in Launcher: the Windows setup program.
; Built by scripts\Package.ps1 with Inno Setup 6. Package.ps1 passes the version: /DAppVersion=0.1.0
; It installs for the current user only, so installing and updating the launcher needs no administrator.

#define AppName "RRay Tools Launcher"
#define RepoUrl "https://github.com/3Djuche/Addin-Launcher"

[Setup]
; Never change AppId: Windows uses it to recognize upgrades and the uninstaller.
AppId={{4018B944-841B-4859-BBE4-12D65C392F2D}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=3Djuche
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
DefaultDirName={localappdata}\Programs\RRay Tools Launcher
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\icons\icon.ico
UninstallDisplayIcon={app}\rray-tools.exe
OutputDir=..\build
OutputBaseFilename=AddinLauncher-setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
; The launcher closes itself before updating; this waits for it if it's still closing.
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}

[Tasks]
Name: "desktopicon"; Description: "Add a desktop shortcut"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\addin-launcher.exe"

[Files]
Source: "..\target\release\rray-tools.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE-MIT"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE-APACHE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\rray-tools.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\rray-tools.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\rray-tools.exe"; Description: "Open RRay Tools Launcher"; Flags: postinstall nowait skipifsilent
; When the launcher updates itself it runs this setup silently and asks to be opened again.
Filename: "{app}\rray-tools.exe"; Flags: nowait; Check: Relaunch

[UninstallDelete]
; Setup logs and leftover downloads. The add-ins themselves stay installed.
Type: filesandordirs; Name: "{localappdata}\RRay\Tools"
Type: filesandordirs; Name: "{localappdata}\com.rray.tools"
Type: filesandordirs; Name: "{localappdata}\AddinLauncher"
Type: filesandordirs; Name: "{localappdata}\com.3djuche.addin-launcher"

[Code]
const
  WebView2Client = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function Relaunch(): Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;

function HasVersion(Root: Integer; Key: String): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0');
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  // Microsoft's documented check: the runtime records its version ("pv") under EdgeUpdate\Clients.
  if HasVersion(HKLM32, 'SOFTWARE\' + WebView2Client) or HasVersion(HKLM64, 'SOFTWARE\' + WebView2Client) or
      HasVersion(HKCU, 'Software\' + WebView2Client) then
    Exit;
  if SuppressibleMsgBox('RRay Tools Launcher and the add-ins need the Microsoft Edge WebView2 Runtime, which isn''t installed on this PC.' + #13#10#13#10 +
      'Click Yes to open Microsoft''s download page, install the Evergreen Runtime, then run this setup again. ' +
      'Click No to install anyway.', mbConfirmation, MB_YESNO, IDNO) = IDYES then
  begin
    ShellExec('open', 'https://developer.microsoft.com/microsoft-edge/webview2/', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
end;
