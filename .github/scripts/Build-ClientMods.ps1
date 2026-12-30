param(
    [Parameter(Mandatory)] [string] $DofusClientDir,
    [string] $Configuration = 'Release',
    # A client besides the usual one: JondoFix (JondoFix/Clients/<version>.cs) and the client side of the server mods
    # that go with its version, each left in its Clients/<version> folder.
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
    foreach ($mod in 'Heroes', 'Headhunters') {
        dotnet build (Join-Path $root "ModSources/$mod/$mod.csproj") --configuration $Configuration --nologo `
            "-p:DofusClientDir=$client" "-p:JondoProtocolTarget=$ClientVersion" -p:SkipModDeploy=true
        if ($LASTEXITCODE -ne 0) { throw "Building $mod for $ClientVersion failed." }
    }
    # It names nothing of the game, so the same one serves every client.
    dotnet build (Join-Path $root 'JondoModLoader/JondoModLoader.csproj') --configuration $Configuration --nologo `
        "-p:DofusClientDir=$client" -p:SkipModDeploy=true
    if ($LASTEXITCODE -ne 0) { throw 'Building JondoModLoader failed.' }
    return
}

foreach ($mod in 'JondoFix', 'JondoModLoader', 'JondoOpenWorld', 'ModSources/Heroes', 'ModSources/Headhunters',
                 'ModSources/NpcPortraits', 'ModSources/StuffHelper') {
    $project = Join-Path $root "$mod/$(Split-Path $mod -Leaf).csproj"
    dotnet build $project --configuration $Configuration --nologo `
        "-p:DofusClientDir=$client" -p:SkipModDeploy=true
    if ($LASTEXITCODE -ne 0) { throw "Building $mod failed." }
}
