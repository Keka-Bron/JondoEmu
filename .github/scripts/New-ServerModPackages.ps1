param(
    [Parameter(Mandatory)] [string] $OutDir,
    [string] $Configuration = 'Release',
    [string] $BundledModsDirectory,
    # The client whose mods go in the packages, when it is not the usual one (Build-ClientMods.ps1 -ClientVersion).
    [string] $ClientVersion = '',
    [switch] $SkipArchives
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$output = New-Item -ItemType Directory -Force $OutDir
# Not CreateTempSubdirectory: Windows PowerShell 5.1 has none.
$stage = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) "jondo-server-mods-$([guid]::NewGuid().ToString('N'))")

try {
    $clientOf = @(if ($ClientVersion) { "-p:JondoClientVersion=$ClientVersion" })
    $modules = [ordered]@{
        Headhunters = 'headhunters'
        Heroes = 'heroes'
        Playerbots = 'playerbots'
    }
    # Its client side is only made for the usual client.
    if (-not $ClientVersion) { $modules['StuffHelper'] = 'stuffhelper' }
    foreach ($module in $modules.Keys) {
        $id = $modules[$module]
        $project = Join-Path $root "ModSources/$module.Server/$module.Server.csproj"
        $package = Join-Path $stage.FullName $id
        dotnet build $project --configuration $Configuration --nologo -m:1 -nr:false -p:StageServerMod=true "-p:${module}PackageDirectory=$package" @clientOf
        if ($LASTEXITCODE -ne 0) { throw "Building $id failed." }

        if ($BundledModsDirectory -and $id -in 'headhunters', 'heroes', 'playerbots', 'stuffhelper') {
            Copy-Item -LiteralPath $package -Destination (Join-Path $BundledModsDirectory $id) -Recurse
        }
        if (-not $SkipArchives) {
            Compress-Archive -LiteralPath $package -DestinationPath (Join-Path $output.FullName "$id-server-mod.zip") -Force
        }
    }

    # Single-file mods carry their manifest inside the assembly; the archive holds only the DLL, which goes straight into mods/.
    $singleFile = [ordered]@{
        DynamicEconomy = 'dynamic-economy'
    }
    foreach ($module in $singleFile.Keys) {
        $id = $singleFile[$module]
        $project = Join-Path $root "ModSources/$module.Server/$module.Server.csproj"
        $package = Join-Path $stage.FullName $id
        dotnet build $project --configuration $Configuration --nologo -m:1 -nr:false -p:StageServerMod=true "-p:${module}PackageDirectory=$package"
        if ($LASTEXITCODE -ne 0) { throw "Building $id failed." }

        # Bundled as a loose DLL in the mods/ root. It stays off until the owner adds it to ServerMods (the Mods page).
        if ($BundledModsDirectory) {
            Copy-Item -LiteralPath (Join-Path $package "$module.dll") -Destination $BundledModsDirectory
        }
        if (-not $SkipArchives) {
            Compress-Archive -LiteralPath (Join-Path $package "$module.dll") -DestinationPath (Join-Path $output.FullName "$id-server-mod.zip") -Force
        }
    }
}
finally {
    # This is the absolute path returned when creating this run's temporary directory.
    $stage.Delete($true)
}
