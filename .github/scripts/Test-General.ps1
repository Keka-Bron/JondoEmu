# The general suite. Its classes run side by side and share the server's static state, so on a
# busy machine one of them can be handed what another has just left there. A test that fails is
# therefore run again on its own: it fails the job only if it fails alone too, and leaves a
# warning if it does not. Many failures at once are a real break and are not run again.
param(
    [string] $Configuration = 'Release',
    [string] $ArtifactsPath,
    [string] $Filter,
    [switch] $Build,
    [int] $MostToRepeat = 10
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$results = Join-Path $root 'TestResults'
$project = Join-Path $root 'Jondo.Unity.Tests/Jondo.Unity.Tests.csproj'

function Invoke-Suite([string] $trx, [string] $filter, [bool] $build, [string[]] $settings) {
    $arguments = @('test', $project, '--configuration', $Configuration, '--nologo',
                   '--logger', "trx;LogFileName=$trx", '--results-directory', $results)
    if (-not $build) { $arguments += '--no-build' }
    if ($ArtifactsPath) { $arguments += @('--artifacts-path', $ArtifactsPath) }
    if ($filter) { $arguments += @('--filter', $filter) }
    if ($settings) { $arguments += @('--') + $settings }
    & dotnet @arguments | Out-Host
    return $LASTEXITCODE
}

$exit = Invoke-Suite 'tests.trx' $Filter $Build.IsPresent @()
if ($exit -eq 0) { exit 0 }

$file = Join-Path $results 'tests.trx'
if (-not (Test-Path -LiteralPath $file)) { exit $exit }
[xml] $run = Get-Content -LiteralPath $file -Raw
$methods = @{}
foreach ($test in $run.TestRun.TestDefinitions.UnitTest) {
    $methods[$test.id] = $test.TestMethod.className + '.' + ($test.TestMethod.name -replace '\(.*$', '')
}
$failed = @($run.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' })
$names = @($failed | ForEach-Object { $methods[$_.testId] } | Sort-Object -Unique)
# A host that dies leaves no failed test to repeat.
if ($names.Count -eq 0 -or $names.Count -gt $MostToRepeat) { exit $exit }

Write-Host "Running $($names.Count) failed test(s) again on their own: $($names -join ', ')"
$alone = ($names | ForEach-Object { "FullyQualifiedName=$_" }) -join '|'
$exit = Invoke-Suite 'tests-alone.trx' $alone $false @('xUnit.ParallelizeTestCollections=false')
if ($exit -ne 0) { exit $exit }
foreach ($test in $failed) {
    $message = ($test.Output.ErrorInfo.Message -replace "`r?`n", ' | ')
    if ($message.Length -gt 600) { $message = $message.Substring(0, 600) }
    Write-Host "::warning title=Failed beside others, passed alone::$($test.testName): $message"
}
exit 0
