param(
    [string]$SolidWorksDirectory = 'C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS',
    [switch]$Register
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw "C# compiler not found: $compiler" }

$interop = foreach ($name in 'sldworks','swconst','swpublished') {
    $file = Join-Path $SolidWorksDirectory "SolidWorks.Interop.$name.dll"
    if (!(Test-Path -LiteralPath $file)) { throw "SolidWorks API library missing: $file" }
    $file
}

$out = Join-Path $root 'build'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$dll = Join-Path $out 'RRay.Tools.Addin.dll'
$src = Join-Path $root 'sw-addin\RRayToolsAddin.cs'

$icons = @(
    'pdm.png',
    'bom.png',
    'cutlist.png',
    'export.png',
    'drawing.png',
    'launcher.png'
) | ForEach-Object {
    $p = Join-Path $root "ui\icons\$_"
    if (!(Test-Path -LiteralPath $p)) { throw "Icon missing: $p" }
    "/resource:$p,RRay.Tools.$_"
}

$common = @(
    '/nologo', '/target:library', '/platform:x64', '/optimize+',
    "/out:$dll",
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll',
    '/reference:Microsoft.CSharp.dll'
) + $icons

& $compiler @common ($interop | ForEach-Object { "/link:$_" }) $src
if ($LASTEXITCODE) {
    Write-Warning 'Could not embed SolidWorks interop types; referencing interop DLLs instead.'
    & $compiler @common ($interop | ForEach-Object { "/reference:$_" }) $src
    if ($LASTEXITCODE) { throw 'RRay.Tools.Addin.dll compilation failed.' }
}
Write-Host "Built $dll"

if ($Register) {
    $inprocKey = 'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID\{7D4C8E32-4B9A-4D21-9E5F-2A7C1E6B8F41}\InprocServer32'
    if (Test-Path -LiteralPath $inprocKey) {
        Get-ChildItem -LiteralPath $inprocKey -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath 'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Classes\RrayTools.Addin' -Recurse -Force -ErrorAction SilentlyContinue
    $legacyDll = Join-Path $out 'RrayTools.Addin.dll'
    if (Test-Path -LiteralPath $legacyDll) { Remove-Item -LiteralPath $legacyDll -Force -ErrorAction SilentlyContinue }
    $regasm = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe'
    & $regasm /codebase $dll
    if ($LASTEXITCODE) { throw 'RegAsm failed. Run this script in an elevated (Administrator) PowerShell.' }
    Write-Host "Registered $dll with SolidWorks."
}
