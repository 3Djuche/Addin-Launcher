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
$dll = Join-Path $out 'RrayTools.Addin.dll'
$src = Join-Path $root 'sw-addin\RrayToolsAddin.cs'

$icons = @(
    'fast-feature-tree.png',
    'auto-bom.png',
    'auto-cut-list.png',
    'auto-export.png',
    'drawing-editor.png',
    'launcher.png'
) | ForEach-Object {
    $p = Join-Path $root "ui\icons\$_"
    if (!(Test-Path -LiteralPath $p)) { throw "Icon missing: $p" }
    "/resource:$p,RrayTools.$_"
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
    if ($LASTEXITCODE) { throw 'RrayTools.Addin.dll compilation failed.' }
}
Write-Host "Built $dll"

if ($Register) {
    $regasm = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe'
    & $regasm /codebase $dll
    if ($LASTEXITCODE) { throw 'RegAsm failed. Run this script in an elevated (Administrator) PowerShell.' }
    Write-Host "Registered $dll with SolidWorks."
}
