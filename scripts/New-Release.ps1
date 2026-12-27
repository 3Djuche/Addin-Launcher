<#
.SYNOPSIS
  Collects the setup programs already built in the add-ins' repositories into one release, with its catalog.json.
.DESCRIPTION
  Writes release\<tag>\. Nothing is uploaded: the command that publishes it is printed at the end.
  Only add-ins whose GitHub repository is public are included. One made public later joins the next release.
  Each release holds every public add-in, because the launcher only reads the latest one.
#>
param(
    [string]$Repositories = (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)),
    [string]$Tag = (Get-Date -Format 'yyyy.MM.dd')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$address = 'https://github.com/3Djuche/Addin-Launcher/releases'

$sources = @(
    @{ id = 'launcher';          files = 'Addin-Launcher\build\AddinLauncher-setup-*.exe' }
    @{ id = 'fast-feature-tree'; repository = 'FastFeatureTree'; files = 'PDM\installer\bin\Release\FastFeatureTree.msi' }
    @{ id = 'auto-cut-list';     repository = 'CutList'; files = 'CutList\build\AutoCutList-setup-*.exe' }
    @{ id = 'auto-export';       repository = 'Export'; files = 'Export\build\AutoExport-setup-*.exe' }
    @{ id = 'auto-bom';          repository = 'BOM'; files = 'BOM\build\AutoBom-setup-*.exe' }
    @{ id = 'drawing-editor';    repository = 'Drawing'; files = 'Drawing\artifacts\DrawingEditor-setup-*.exe' }
)

function Get-MsiVersion([string]$Path) {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($Path, 0)
    $view = $database.OpenView("SELECT Value FROM Property WHERE Property='ProductVersion'")
    # Unlike .NET methods, these return blanks, which would become part of the result.
    [void]$view.Execute()
    $version = $view.Fetch().StringData(1)
    [void]$view.Close()
    foreach ($object in $view, $database, $installer) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($object) }
    $version
}

[Net.ServicePointManager]::SecurityProtocol = 'Tls12'

# Asked without signing in, so GitHub answers as it would to anyone: a private repository isn't found.
function Test-Public([string]$Repository) {
    $client = New-Object Net.WebClient
    $client.Headers.Add('User-Agent', 'release-script')
    try {
        return ($client.DownloadString("https://api.github.com/repos/3Djuche/$Repository") | ConvertFrom-Json).private -eq $false
    } catch [Net.WebException] {
        if ($_.Exception.Response.StatusCode -eq 404) { return $false }
        throw
    }
}
$sources = foreach ($source in $sources) {
    if (!$source.repository -or (Test-Public $source.repository)) { $source }
    else { Write-Host "Left out $($source.id): its repository is private." }
}

# What's published now. A changed setup program under an old version number would never reach anyone.
$published = $null
try {
    $catalogClient = New-Object Net.WebClient
    $catalogClient.Headers.Add('User-Agent', 'release-script')
    $published = $catalogClient.DownloadString("$address/latest/download/catalog.json") | ConvertFrom-Json
} catch [Net.WebException] {
    if ($_.Exception.Response.StatusCode -ne 404) { throw }
    Write-Host 'Nothing is published yet, so there is no earlier release to compare with.'
}

$folder = Join-Path $root "release\$Tag"
if (Test-Path -LiteralPath $folder) { throw "$folder already exists. Delete it, or pass another -Tag." }
$found = foreach ($source in $sources) {
    $file = Get-ChildItem -Path (Join-Path $Repositories $source.files) -ErrorAction SilentlyContinue |
        Sort-Object { if ($_.BaseName -match '-(\d+(\.\d+)+)$') { [version]$Matches[1] } else { [version]'0.0' } } | Select-Object -Last 1
    if (!$file) { throw "No setup program found at $($source.files). Build it first." }
    if ($file.Extension -eq '.msi') {
        $version = Get-MsiVersion $file.FullName
        $name = "$($file.BaseName)-setup-$version.msi"
    } else {
        $version = [regex]::Match($file.BaseName, '-(\d+(\.\d+)+)$').Groups[1].Value
        $name = $file.Name
    }
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $before = if ($source.id -eq 'launcher') { $published.launcher } else { $published.apps | Where-Object id -eq $source.id }
    if ($before -and $before.version -eq $version -and $before.sha256 -ne $hash) {
        throw "$($source.id) $version is already published with different contents. Raise its version and build it again."
    }
    [pscustomobject]@{ id = $source.id; version = $version; name = $name; hash = $hash; file = $file }
}

New-Item -ItemType Directory -Path $folder | Out-Null
$entries = foreach ($item in $found) {
    Copy-Item -LiteralPath $item.file.FullName -Destination (Join-Path $folder $item.name)
    [ordered]@{ id = $item.id; version = $item.version; url = "$address/download/$Tag/$($item.name)"; sha256 = $item.hash; size = $item.file.Length }
}
$launcher = $entries | Where-Object { $_.id -eq 'launcher' }
$launcher.Remove('id')
$catalog = [ordered]@{ schema = 1; launcher = $launcher; apps = @($entries | Where-Object { $_.Contains('id') }) }
[IO.File]::WriteAllText((Join-Path $folder 'catalog.json'), ($catalog | ConvertTo-Json -Depth 5))

$found | Format-Table id, version, @{ n = 'built'; e = { $_.file.LastWriteTime } }, name -AutoSize | Out-String | Write-Host
Write-Host "Ready in $folder. To publish it:"
Write-Host "gh release create $Tag (Get-ChildItem '$folder' | ForEach-Object FullName) --repo 3Djuche/Addin-Launcher --title 'Add-ins $Tag' --latest"
