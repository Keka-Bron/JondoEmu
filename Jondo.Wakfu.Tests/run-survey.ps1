#requires -Version 7.0
# Run in a new PowerShell process. Supply the path of a fresh output directory.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$Client = $env:JONDO_WAKFU_CLIENT,
    [switch]$ReportOnly
)
$ErrorActionPreference = 'Stop'
if (!$ReportOnly) {
    if (!$Client -or !(Test-Path -LiteralPath $Client -PathType Container)) { throw 'Set JONDO_WAKFU_CLIENT to the installed game.' }
    $folder = (New-Item -ItemType Directory -Path $OutputPath).FullName
    $env:JONDO_WAKFU_CLIENT = (Resolve-Path -LiteralPath $Client).Path
    $env:JONDO_PLAY_REPORT = $folder
    $env:JONDO_DUNGEON_REPORT = Join-Path $folder 'rooms.ndjson'
    $env:JONDO_PLAY_STORIES = 'catalogue'
    $filter = 'FullyQualifiedName~StoryPlay|FullyQualifiedName~JourneyTests|FullyQualifiedName~DungeonSweepTests|FullyQualifiedName~PlacementTests|FullyQualifiedName~MonsterTests|FullyQualifiedName~Hunters_assign_one_target|FullyQualifiedName~Mineral_Tower_clears|FullyQualifiedName~The_Giant_Moon|FullyQualifiedName~CommunityTests'
    dotnet test "$PSScriptRoot/Jondo.Wakfu.Tests.csproj" --configuration Release -m:1 --disable-build-servers -p:NuGetAudit=false --filter $filter --results-directory $folder --logger "trx;LogFileName=tests.trx"
    if ($LASTEXITCODE -ne 0) { throw 'Test failure. Inspect logs before publishing.' }
}
$folder = (Resolve-Path -LiteralPath $OutputPath).Path
$catalogue = Get-Content -Raw -LiteralPath "$folder/catalogue.json" | ConvertFrom-Json
[xml]$tests = Get-Content -Raw -LiteralPath "$folder/tests.trx"
$results = @($tests.TestRun.Results.UnitTestResult)
if (!$catalogue.Count -or !$results.Count -or @($results | Where-Object outcome -ne 'Passed').Count) { throw 'Incomplete run or test failure.' }
foreach ($name in 'JourneyTests','DungeonSweepTests','Full_survey_has_one_route_per_visible_client_quest') {
    if (!($results.testName -match $name)) { throw "Missing $name" }
}
$byId = @{}
Get-ChildItem -LiteralPath $folder -Filter '*.jsonl' | Get-Content | ForEach-Object {
    $q = ConvertFrom-Json -InputObject $_
    if ($q.How -notin 'Ok','Skipped','Failed') { throw 'Unknown story outcome' }
    $byId.Add([long]$q.Quest, $q)
}
$rows = foreach ($q in $catalogue) {
    $r = $byId[[long]$q.Id]
    if (!$r) { throw "Missing quest $($q.Id)" }
    $why = switch -Regex ($r.Failure) {
        'nobody gives it' { 'No known start'; break }
        'CanResetAchievement' { 'Reset or offer condition'; break }
        'IsAfter\(|IsBefore\(|IsNeoServer' { 'Calendar or server condition'; break }
        'cannot be begun' { 'Other start condition'; break }
        '^goal ' { 'Objective'; break }
        default { if ($r.How -eq 'Skipped') { ($r.Skipped[0] -split ':')[0] } elseif ($r.How -eq 'Failed') { 'Other failure' } else { '' } }
    }
    [pscustomobject]@{Id=$q.Id; Category=$q.Category; Level=$q.Level; Assisted=$r.How; Reason=$why; Milliseconds=$r.Took}
}
$rooms = @(Get-Content -LiteralPath "$folder/rooms.ndjson" | ForEach-Object { ConvertFrom-Json -InputObject $_ })
$cases = @($rooms | Where-Object { $_.data.status -in 'deployed','review' })
if (!$cases.Count) { throw 'No deployment results' }
$keys = @($cases | ForEach-Object { "$($_.Id)/$($_.data.Room)/$($_.data.Order)/$($_.data.level)" } | Sort-Object -Unique)
if ($keys.Count -ne $cases.Count) { throw 'Duplicate room and difficulty' }
# Older report directories only contain deployments. Never infer AI coverage for those.
$probes = $null
if ($cases[0].data.levels -or !$ReportOnly) {
    $expected = [Collections.Generic.HashSet[string]]::new()
    foreach ($case in $cases) {
        $row = $case.data
        $prefix = "$($case.Id)/$($row.Room)/$($row.Order)"
        if ($row.levels -eq 1) { [void]$expected.Add("$prefix/2") }
        elseif ($row.levels -gt 1) {
            foreach ($level in 1..$row.levels) { [void]$expected.Add("$prefix/$level") }
        } else { throw "Missing difficulty count for $prefix" }
    }
    if (!$expected.SetEquals([string[]]$keys)) { throw 'Incomplete Stasis range' }
    $probes = @(Get-Content -LiteralPath "$folder/rooms.turns.ndjson" | ForEach-Object {
        $turn = ConvertFrom-Json -InputObject $_
        $key = "$($turn.Id)/$($turn.Room)/$($turn.Order)/$($turn.level)"
        if (!$expected.Remove($key)) { throw "Unexpected or duplicate AI probe $key" }
        $turn
    })
    if ($expected.Count) { throw "Missing $($expected.Count) AI probes" }
}
$issues = @($rooms | Where-Object { $_.data.status -ne 'deployed' } | ForEach-Object {
    [pscustomobject]@{Dungeon=$_.Id; World=$_.world; Room=$_.data.Room; Order=$_.data.Order; Stasis=$_.data.level; Status=$_.data.status; Reason=$_.data.issues -join ', '}
})
$rows | Export-Csv -LiteralPath "$folder/quests.csv"
$issues | Export-Csv -LiteralPath "$folder/inspect.csv"
$summary = [ordered]@{
    Visible=$rows.Count
    AssistedOk=@($rows | Where-Object Assisted -eq 'Ok').Count
    AssistedSkipped=@($rows | Where-Object Assisted -eq 'Skipped').Count
    AssistedFailed=@($rows | Where-Object Assisted -eq 'Failed').Count
    OutsideCatalogue=$byId.Count-$rows.Count
    Blockers=@($rows | Where-Object Reason | Group-Object Reason | Sort-Object Count -Descending | Select-Object Name,Count)
    ProtocolScenarios=@($results.testName -match 'JourneyTests')
    DungeonIds=@($cases.Id | Sort-Object -Unique).Count
    Groups=@($keys | ForEach-Object { $_ -replace '/\d+$','' } | Sort-Object -Unique).Count
    Deployments=$cases.Count
    ToReview=@($issues | Where-Object Status -eq 'review').Count
    OtherRecords=$rooms.Count-$cases.Count
}
if ($null -ne $probes) {
    $summary.AiProbes = $probes.Count
    $summary.AiPlayed = @($probes | Where-Object played).Count
    $summary.AiBossPlayed = @($probes | Where-Object { $_.played -and $_.boss }).Count
    $summary.AiOutside = @($probes | Where-Object outside).Count
    $summary.AiNoMoveNetApOrDamage = @($probes | Where-Object { $_.played -and !$_.moved -and !$_.spent -and !$_.hurt }).Count
}
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$folder/summary.json"
[pscustomobject]$summary
