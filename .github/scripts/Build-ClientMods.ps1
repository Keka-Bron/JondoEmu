param(
    [Parameter(Mandatory)] [string] $DofusClientDir,
    [string] $Configuration = 'Release',
    # A client besides the usual one (JondoFix/Clients/<version>.cs): only JondoFix is built for it.
    [string] $ClientVersion = ''
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$client = (Resolve-Path -LiteralPath $DofusClientDir).Path
$interop = Join-Path $client 'MelonLoader/Il2CppAssemblies'
if (-not (Test-Path -LiteralPath (Join-Path $client 'MelonLoader/net6/MelonLoader.dll') -PathType Leaf) -or
    -not (Test-Path -LiteralPath $interop -PathType Container) -or
    -not (Get-ChildItem -LiteralPath $interop -Filter '*.dll' -File)) {
    throw "Expected MelonLoader and generated Il2Cpp assemblies in $client."
}

if ($ClientVersion) {
    dotnet build (Join-Path $root 'JondoFix/JondoFix.csproj') --configuration $Configuration --nologo `
        "-p:DofusClientDir=$client" "-p:JondoClientVersion=$ClientVersion" -p:SkipModDeploy=true
    if ($LASTEXITCODE -ne 0) { throw "Building JondoFix for $ClientVersion failed." }
    return
}

foreach ($mod in 'JondoFix', 'JondoModLoader', 'JondoOpenWorld', 'ModSources/Heroes', 'ModSources/Headhunters',
                 'ModSources/NpcPortraits') {
    $project = Join-Path $root "$mod/$(Split-Path $mod -Leaf).csproj"
    dotnet build $project --configuration $Configuration --nologo `
        "-p:DofusClientDir=$client" -p:SkipModDeploy=true
    if ($LASTEXITCODE -ne 0) { throw "Building $mod failed." }
}
