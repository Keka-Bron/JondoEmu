param(
    [Parameter(Mandatory = $true)][string] $QaRoot,
    [string] $Configuration = 'Release',
    [string] $Filter = 'FullyQualifiedName~Shop|FullyQualifiedName~Gift|FullyQualifiedName~JondoCoin|FullyQualifiedName~Remodel',
    [string] $ArtifactsPath,
    [switch] $PrepareOnly
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not [IO.Path]::IsPathRooted($QaRoot) -or [IO.Path]::GetFullPath($QaRoot).TrimEnd('\', '/') -ne $QaRoot.TrimEnd('\', '/')) { throw 'QaRoot must be a normalized absolute path.' }
$qa = [IO.Path]::GetFullPath($QaRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
$sourceFull = [IO.Path]::GetFullPath($source).TrimEnd([IO.Path]::DirectorySeparatorChar)
if ($qa -eq $sourceFull -or $qa.StartsWith($sourceFull + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $sourceFull.StartsWith($qa + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'QA data must have its own directory, outside the source root and its ancestors.'
}
$marker = Join-Path $qa 'shop-qa.json'
if (Test-Path -LiteralPath $qa) {
    if (-not (Test-Path -LiteralPath $marker -PathType Leaf)) { throw 'Refusing to reuse an unmarked data directory.' }
    $previous = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
    if ($previous.source -ne $sourceFull) { throw 'The QA directory belongs to another source checkout.' }
} else {
    New-Item -ItemType Directory -Path $qa | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $qa 'bases') | Out-Null
    Copy-Item -LiteralPath (Join-Path $source 'datos') -Destination (Join-Path $qa 'datos') -Recurse
    Expand-Archive -LiteralPath (Join-Path $qa 'datos/world.zip') -DestinationPath (Join-Path $qa 'bases')
    @{
        source = $sourceFull
        origin = 'committed datos/world.zip; never a running server database'
        worldZipSha256 = (Get-FileHash -LiteralPath (Join-Path $source 'datos/world.zip') -Algorithm SHA256).Hash
    } | ConvertTo-Json | Set-Content -LiteralPath $marker -Encoding UTF8
}
# Shop and gift tests use the checkout's authored catalogue and native data.
# Refresh these on reuse too, including a marked QA root prepared before content was copied.
$content = Join-Path $qa 'content'
New-Item -ItemType Directory -Path $content -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $source 'content') -Force | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $content -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $source '.jondo-root') -Destination (Join-Path $qa '.jondo-root') -Force
$env:JONDO_EMULATOR_ROOT = $qa
$env:MMOPP_JONDO_PROFILE = Join-Path $qa 'profile'
$env:JONDO_SIN_REGISTRO_DE_TRAFICO = '1'
$env:DOTNET_CLI_HOME = Join-Path $qa 'dotnet-home'
$env:DOTNET_PROCESSOR_COUNT = '2'
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
$env:TEMP = Join-Path $qa 'temp'
$env:TMP = $env:TEMP
$env:NUGET_HTTP_CACHE_PATH = Join-Path $qa 'nuget-http-cache'
if (-not $env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $qa 'nuget-packages' }
foreach ($directory in @($env:DOTNET_CLI_HOME, $env:TEMP, $env:NUGET_HTTP_CACHE_PATH, $env:NUGET_PACKAGES)) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}
if ($PrepareOnly) { Write-Output "Prepared isolated data root: $qa"; exit 0 }
if (-not $ArtifactsPath) { $ArtifactsPath = Join-Path $qa 'artifacts' }
$project = Join-Path $source 'Jondo.Unity.Tests/Jondo.Unity.Tests.csproj'
# These variables precede dotnet/vstest and TestDatabases' module initializers.
# Only ephemeral loopback ClientPipe sockets are used. No ServerProgram or fixed listener is started.
$arguments = @('test', $project, '--configuration', $Configuration, '--artifacts-path', $ArtifactsPath,
    '--nologo', '-m:1', '-nr:false', '-p:BuildInParallel=false', '-p:UseSharedCompilation=false',
    '-p:SkipRootDeploy=true', '-p:SkipModDeploy=true', '--filter', $Filter,
    '--logger', 'trx;LogFileName=shop.trx', '--results-directory', (Join-Path $qa 'results'))
dotnet @arguments
exit $LASTEXITCODE
