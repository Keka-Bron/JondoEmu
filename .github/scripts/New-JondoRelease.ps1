<#
.SYNOPSIS
  Packages a release of the emulator for one platform: the setup players download, the full zip,
  the server and Studio as assets of their own, and the manifest the launcher updates from.

.DESCRIPTION
  The folder a player installs is what git versions of datos/, content/, launcher_assets/, the
  root marker, plus the built executables and mods. Every file of it goes
  in the manifest with its size and SHA-256:

    - the versioned ones as "raw": the launcher fetches them one by one from the repository at
      the release's tag. They are taken with LF line endings, which is how the repository stores
      them, so their hashes are the raw files' hashes;
    - the executables, client mods and bundled server packages as "asset": uploaded beside the zip. The
      launcher's asset is the setup itself (the same file), so it is uploaded once.

  An update fetches only the files whose hash changed, or the full zip when most did. Runs on
  Windows PowerShell 5.1 and on PowerShell 7, on Windows and on Linux.

.EXAMPLE
  ./New-JondoRelease.ps1 -Tag v0.3.0 -Platform win-x64 -OutDir release `
      -Executables @{ 'Jondo Emulator Launcher.exe' = 'Jondo Emulator Launcher.exe'; ... }
#>
param(
    [Parameter(Mandatory)] [string] $Tag,
    [Parameter(Mandatory)] [ValidateSet('win-x64', 'linux-x64')] [string] $Platform,
    [Parameter(Mandatory)] [string] $OutDir,
    # Name in the folder -> the built file to put there.
    [Parameter(Mandatory)] [hashtable] $Executables,
    [string] $Ref = 'HEAD',
    [string[]] $Data = @('.jondo-root', 'datos', 'content', 'launcher_assets'),
    [switch] $BundleServerMods,
    # The folder of the 2.07 Flash client's captive AIR runtime (Dofus.exe, Adobe AIR/, META-INF/, mimetype),
    # unpacked from its release; it goes in «Dofus 2.07/», where the launcher plays that client from.
    [string] $FlashRuntime
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not [IO.Path]::IsPathRooted($OutDir)) { $OutDir = Join-Path (Get-Location).ProviderPath $OutDir }
$OutDir = [IO.Path]::GetFullPath($OutDir)
$work = Join-Path $OutDir ".stage-$Platform"
$stage = Join-Path $work 'JondoEmu'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $stage | Out-Null

# The versioned files, as the repository stores them (LF), whatever this checkout's settings.
$tar = Join-Path $work 'data.tar'
git -c core.autocrlf=false -c core.eol=lf archive --format=tar --output="$tar" $Ref -- @Data
if ($LASTEXITCODE -ne 0) { throw 'git archive failed' }
tar -xf "$tar" -C "$stage"
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Remove-Item $tar

# The executables, and their asset names: no spaces, the platform in them. The launcher's is the
# setup's: the launcher is the setup, and the manifest sends an update to whichever name it holds.
$setupName = if ($Platform -eq 'win-x64') { "JondoEmu-Setup-$Platform.exe" } else { "JondoEmu-Setup-$Platform" }
$assets = @{}
foreach ($name in $Executables.Keys) {
    Copy-Item -LiteralPath $Executables[$name] -Destination (Join-Path $stage $name)
    $base = [IO.Path]::GetFileNameWithoutExtension($name).ToLowerInvariant() -replace '^jondo\s+', '' -replace '\s+', '-'
    $ext = [IO.Path]::GetExtension($name)
    $assets[$name] = if ($name -like 'Jondo Emulator Launcher*') { $setupName } else { "$base-$Platform$ext" }
}

$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
foreach ($path in 'JondoFix/JondoFix.dll', 'JondoModLoader/JondoModLoader.dll') {
    $source = Join-Path $root $path
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Missing built client DLL: $path. Run Build-ClientMods.ps1 before packaging."
    }
    $target = Join-Path $stage $path
    New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target
    $assets[$path] = "client-mod-$Platform-$(Split-Path -Leaf $path)"
}

if ($BundleServerMods) {
    $mods = Join-Path $stage 'mods'
    New-Item -ItemType Directory -Force $mods | Out-Null
    & (Join-Path $PSScriptRoot 'New-ServerModPackages.ps1') -OutDir $OutDir `
        -BundledModsDirectory $mods -SkipArchives:($Platform -eq 'linux-x64')
    foreach ($id in 'heroes', 'headhunters', 'playerbots', 'stuffhelper') {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $mods $id) -File) {
            $assets["mods/$id/$($file.Name)"] = "server-mod-$Platform-$id-$($file.Name)"
        }
    }
    # Single-file server mods, loose in mods/: off until the owner turns them on in the Mods page.
    foreach ($single in @{ 'dynamic-economy' = 'DynamicEconomy.dll' }.GetEnumerator()) {
        if (-not (Test-Path -LiteralPath (Join-Path $mods $single.Value) -PathType Leaf)) {
            throw "Missing bundled server mod: mods/$($single.Value)."
        }
        $assets["mods/$($single.Value)"] = "server-mod-$Platform-$($single.Key)-$($single.Value)"
    }
    # Client mods, loose in mods/. The experimental open-world one is served only while «Open world» is on
    # (Settings, or its row in the Mods page); NPC portraits only once the owner turns it on in the Mods page.
    foreach ($path in @('JondoOpenWorld/JondoOpenWorld.dll', 'ModSources/NpcPortraits/NpcPortraits.dll')) {
        $source = Join-Path $root $path
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Missing built client DLL: $path. Run Build-ClientMods.ps1 before packaging."
        }
        $name = Split-Path -Leaf $path
        Copy-Item -LiteralPath $source -Destination (Join-Path $mods $name)
        $assets["mods/$name"] = "client-mod-$Platform-$name"
        $manifest = Join-Path (Split-Path -Parent $source) 'manifest.json'
        if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
            throw "Missing client mod manifest: $manifest."
        }
        $manifestName = [System.IO.Path]::ChangeExtension($name, '.manifest.json')
        Copy-Item -LiteralPath $manifest -Destination (Join-Path $mods $manifestName)
        $assets["mods/$manifestName"] = "client-mod-$Platform-$manifestName"
    }
}

$madeEmpty = @{}
if ($FlashRuntime) {
    $flash = Join-Path $stage 'Dofus 2.07'
    New-Item -ItemType Directory -Force $flash | Out-Null
    Copy-Item -Path (Join-Path $FlashRuntime '*') -Destination $flash -Recurse -Force
    if (-not (Test-Path -LiteralPath (Join-Path $flash 'Dofus.exe') -PathType Leaf)) { throw 'The 2.07 runtime has no Dofus.exe.' }
    $flashPrefix = $flash.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    # An empty file is no asset (a release holds none) nor in git: the launcher makes it.
    foreach ($file in Get-ChildItem -LiteralPath $flash -Recurse -File -Force) {
        $inside = $file.FullName.Substring($flashPrefix.Length).Replace('\', '/')
        if ($file.Length -eq 0) { $madeEmpty["Dofus 2.07/$inside"] = $true; continue }
        $assets["Dofus 2.07/$inside"] = "flash-runtime-$Platform-" + ($inside -replace '[^A-Za-z0-9._-]+', '-')
    }
}

# The manifest.
$prefix = $stage.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$files = foreach ($file in (Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Sort-Object FullName)) {
    $relative = $file.FullName.Substring($prefix.Length).Replace('\', '/')
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    $entry = [ordered]@{ path = $relative; size = $file.Length; sha256 = $sha }
    if ($assets.ContainsKey($relative)) { $entry.asset = $assets[$relative] } elseif (-not $madeEmpty.ContainsKey($relative)) { $entry.raw = $true }
    [pscustomobject]$entry
}

# «JondoEmu-v1.0.12-win-x64.zip»: after the setup in the release's list, which sorts by name, so
# the file to download comes first. The launcher reads the name from the manifest.
$full = "JondoEmu-$Tag-$Platform.zip"
$manifest = [ordered]@{
    version  = $Tag
    platform = $Platform
    full     = $full
    setup    = $setupName
    files    = @($files)
}
$json = $manifest | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText((Join-Path $OutDir "manifest-$Platform.json"), $json, (New-Object Text.UTF8Encoding $false))

# The full zip, with JondoEmu/ at its root. zip keeps the Unix permissions where there is one.
$zip = Join-Path $OutDir $full
if (Test-Path $zip) { Remove-Item $zip }
if ($Platform -eq 'linux-x64' -and (Get-Command zip -ErrorAction SilentlyContinue)) {
    Push-Location $work
    try { zip -qr "$zip" JondoEmu; if ($LASTEXITCODE -ne 0) { throw 'zip failed' } } finally { Pop-Location }
} else {
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
}

# Uploadable assets, including the launcher under the setup's name.
foreach ($name in $assets.Keys) {
    Copy-Item -LiteralPath (Join-Path $stage $name) -Destination (Join-Path $OutDir $assets[$name]) -Force
}

Remove-Item -Recurse -Force $work
Write-Host "[Release] $Platform $Tag : $(@($files).Count) files, $full"
Get-ChildItem $OutDir | Select-Object Name, Length | Format-Table -AutoSize | Out-String | Write-Host
