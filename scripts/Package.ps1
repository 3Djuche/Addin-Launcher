$ErrorActionPreference = 'Stop'
# Builds the launcher and its setup program, build\AddinLauncher-setup-<version>.exe. Needs Rust and Inno Setup 6.
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -Raw (Join-Path $root 'tauri.conf.json') | ConvertFrom-Json).version
$cargo = [regex]::Match((Get-Content -Raw (Join-Path $root 'Cargo.toml')), '(?m)^version\s*=\s*"([^"]+)"').Groups[1].Value
if ($cargo -ne $version) { throw "tauri.conf.json says version $version but Cargo.toml says $cargo. Make them the same." }

# The Rust and C compilers record source paths in the program, which would publish the Windows user name in them.
$env:RUSTFLAGS = "--remap-path-prefix=$env:USERPROFILE=user"
$env:CFLAGS = "/d1trimfile:$env:USERPROFILE\"
Push-Location $root
try {
    cargo build --release --locked
    if ($LASTEXITCODE) { throw 'The launcher could not be built.' }
} finally { Pop-Location }

$compiler = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | ForEach-Object Source),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (!$compiler) { throw 'Inno Setup 6 is not installed. Install it with: winget install JRSoftware.InnoSetup' }
& $compiler /Q "/DAppVersion=$version" (Join-Path $root 'installer\AddinLauncher.iss')
if ($LASTEXITCODE) { throw 'Inno Setup could not build the setup program.' }
Write-Host "Built $(Join-Path $root "build\AddinLauncher-setup-$version.exe")"
