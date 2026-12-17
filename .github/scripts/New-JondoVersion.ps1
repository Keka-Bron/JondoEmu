<#
.SYNOPSIS
  Packages another version of the game for one platform: what the launcher installs beside the
  emulator when that version is chosen in it.

.DESCRIPTION
  The same datos/ and content/ as the emulator's release, with the server built for that version
  and the data its client changes (AssetImport/import-beta.py stages them and lists them in its
  report). The manifest has every file with its size and SHA-256; the zip, only the ones that are
  not in the repository as they are. The launcher copies the rest from the emulator already
  installed, so that a whole second server is a small download.

.EXAMPLE
  ./New-JondoVersion.ps1 -Tag v1.0.77 -Platform win-x64 -OutDir release -Key experimental `
      -Client 3.8.2.5 -Server 'Jondo Server.exe' -Staged host-artifacts/december-data/3.8.2.5
#>
param(
    [Parameter(Mandatory)] [string] $Tag,
    [Parameter(Mandatory)] [ValidateSet('win-x64', 'linux-x64')] [string] $Platform,
    [Parameter(Mandatory)] [string] $OutDir,
    # The launcher's name for the version (GameVersion.Key) and its client's number.
    [Parameter(Mandatory)] [string] $Key,
    [Parameter(Mandatory)] [string] $Client,
    # The server built for it, and the data root staged from its client.
    [Parameter(Mandatory)] [string] $Server,
    [Parameter(Mandatory)] [string] $Staged,
    # Its client's mod (JondoFix built for it); without one that client is played with no mods.
    [string] $ClientMod = '',
    [string] $Ref = 'HEAD',
    [string[]] $Data = @('.jondo-root', 'datos', 'content')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not [IO.Path]::IsPathRooted($OutDir)) { $OutDir = Join-Path (Get-Location).ProviderPath $OutDir }
$OutDir = [IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force $OutDir | Out-Null
$work = Join-Path $OutDir ".stage-$Key-$Platform"
$stage = Join-Path $work 'all'
$name = "JondoEmu-$Client-$Platform"
$packed = Join-Path $work $name
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $stage, $packed | Out-Null

# The versioned files as the repository stores them (LF): the emulator's release has the same ones.
$tar = Join-Path $work 'data.tar'
git -c core.autocrlf=false -c core.eol=lf archive --format=tar --output="$tar" $Ref -- @Data
if ($LASTEXITCODE -ne 0) { throw 'git archive failed' }
tar -xf "$tar" -C "$stage"
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Remove-Item $tar

$report = Get-ChildItem -LiteralPath $Staged -Filter '*-assets.json' -File | Select-Object -First 1
if (-not $report) { throw "No import report in $Staged." }
$import = Get-Content -LiteralPath $report.FullName -Raw | ConvertFrom-Json
if ($import.version -ne $Client) { throw "$Staged holds the data of $($import.version), not of $Client." }
$own = @{}
foreach ($path in $import.changed) {
    Copy-Item -LiteralPath (Join-Path $Staged $path) -Destination (Join-Path $stage $path) -Force
    $own[$path] = $true
}
$executable = if ($Platform -eq 'win-x64') { 'Jondo Server.exe' } else { 'Jondo Server' }
Copy-Item -LiteralPath $Server -Destination (Join-Path $stage $executable)
$own[$executable] = $true
if ($ClientMod) {
    New-Item -ItemType Directory -Force (Join-Path $stage 'JondoFix') | Out-Null
    Copy-Item -LiteralPath $ClientMod -Destination (Join-Path $stage 'JondoFix/JondoFix.dll')
    $own['JondoFix/JondoFix.dll'] = $true
}

$prefix = $stage.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$files = foreach ($file in (Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Sort-Object FullName)) {
    $relative = $file.FullName.Substring($prefix.Length).Replace('\', '/')
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    $entry = [ordered]@{ path = $relative; size = $file.Length; sha256 = $sha }
    if (-not $own.ContainsKey($relative)) { $entry.raw = $true }
    [pscustomobject]$entry
}
foreach ($path in $own.Keys) {
    $target = Join-Path $packed $path
    New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
    Move-Item -LiteralPath (Join-Path $stage $path) -Destination $target
}

$manifest = [ordered]@{ version = $Tag; platform = $Platform; client = $Client; full = "$name.zip"; files = @($files) }
$json = $manifest | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText((Join-Path $OutDir "manifest-$Key-$Platform.json"), $json, (New-Object Text.UTF8Encoding $false))

$zip = Join-Path $OutDir "$name.zip"
if (Test-Path $zip) { Remove-Item $zip }
if ($Platform -eq 'linux-x64' -and (Get-Command zip -ErrorAction SilentlyContinue)) {
    Push-Location $work
    try { zip -qr "$zip" $name; if ($LASTEXITCODE -ne 0) { throw 'zip failed' } } finally { Pop-Location }
} else {
    [IO.Compression.ZipFile]::CreateFromDirectory($packed, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
}

Remove-Item -Recurse -Force $work
Write-Host "[Release] $Key $Client $Platform $Tag : $(@($files).Count) files, $($own.Count) of its own in $name.zip"
