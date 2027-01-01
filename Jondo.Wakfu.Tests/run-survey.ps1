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
    $filter = 'FullyQualifiedName~Melmac_accepts_a_shared_permit|FullyQualifiedName~Astrub_tour_restores_party_history|FullyQualifiedName~Astrub_tour_waits_for_the_party|FullyQualifiedName~Assisted_hunts_preserve|FullyQualifiedName~AbraknydeTests|FullyQualifiedName~SchnekQueenTests|FullyQualifiedName~WildGobballTests|FullyQualifiedName~BilbyQueenTests|FullyQualifiedName~ChuchokuTests|FullyQualifiedName~ScaradorTests|FullyQualifiedName~The_first_quest_begins_in_its_house|FullyQualifiedName~Grandmeows_exit_in_a_private_copy|FullyQualifiedName~StoryPlay|FullyQualifiedName~JourneyTests|FullyQualifiedName~DungeonSweepTests|FullyQualifiedName~ShinLarvaTests|FullyQualifiedName~GobballChargeTests|FullyQualifiedName~TofuTests|FullyQualifiedName~BossMindTests|FullyQualifiedName~PlacementTests|FullyQualifiedName~MonsterTests|FullyQualifiedName~Hunters_assign_one_target|FullyQualifiedName~Mineral_Tower_clears|FullyQualifiedName~The_Giant_Moon|FullyQualifiedName~CommunityTests'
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
$strict = [Collections.Generic.HashSet[int]]::new()
$prayerTest = 'Jondo.Wakfu.Tests.JourneyTests.Fifty_daily_prayers_pay_each_hero_once_and_survive_reconnect'
if ($results.testName -contains $prayerTest) {
    $proof = Get-Content -Raw -LiteralPath "$folder/journey-prayers.json" | ConvertFrom-Json
    if ("Jondo.Wakfu.Tests.JourneyTests.$($proof.Test)" -ne $prayerTest -or $proof.Characters -ne 3 -or
        $proof.VirtualDays -ne 50 -or $proof.DuplicateAttempts -ne 50 -or ($proof.ReconnectedAfter -join ',') -ne '1,49,50' -or
        $proof.Level -ne 10 -or $proof.Start.World -ne 436 -or $proof.Results.Count -ne 2 -or
        !($results.testName -contains 'Jondo.Wakfu.Tests.JourneyTests.Almanax_checks_the_level_before_granting_a_prayer')) {
        throw 'Missing prayer evidence'
    }
    foreach ($entry in $proof.Results) {
        if ($entry.Quest -notin $catalogue.Id -or !$strict.Add($entry.Quest) -or
            "$($entry.Quest)/$($entry.Reward)/$($entry.Quantity)" -notin '5259/14168/50','4249/23958/1') {
            throw 'Unexpected journey result'
        }
    }
} elseif (!$ReportOnly) { throw 'Missing prayer test' }
$ruel = 'Jondo.Wakfu.Tests.JourneyTests.Ruel_checks_the_level_and_remembers_the_three_hunters'
$ruelTests = @($results.testName | Where-Object { $_.StartsWith($ruel) })
if ($ruelTests.Count) {
    if ($ruelTests.Count -ne 2) { throw 'Incomplete Ruel level checks' }
    foreach ($level in 14,15) {
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-ruel-$level.json" | ConvertFrom-Json
        $expected = if ($level -eq 15) { 3 } else { 0 }
        if ("Jondo.Wakfu.Tests.JourneyTests.$($proof.Test)" -ne $ruel -or $proof.Level -ne $level -or
            $proof.Start.World -ne 527 -or $proof.Start.X -ne -24 -or $proof.Start.Y -ne 2 -or
            $proof.Npc -ne 4573 -or $proof.Quest -ne 3971 -or $proof.Characters -ne 3 -or
            $proof.CompletionCount -ne $expected -or $proof.Reconnected -ne $true) { throw 'Missing Ruel evidence' }
    }
    if (3971 -notin $catalogue.Id -or !$strict.Add(3971)) { throw 'Unexpected Ruel journey' }
} elseif (!$ReportOnly) { throw 'Missing Ruel test' }
$chad = 'Chad_waits_for_the_report_before_the_militia_ambush'
$chadRuns = @($results.testName | Where-Object { $_.StartsWith("Jondo.Wakfu.Tests.JourneyTests.$chad") })
if ($chadRuns.Count -or !$ReportOnly) {
    if ($chadRuns.Count -ne 3) { throw 'Incomplete ambush checks' }
    foreach ($count in 0,2,3) {
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-chad-$count.json" | ConvertFrom-Json
        if ($proof.Test -ne $chad -or $proof.Quest -ne 1976 -or $proof.Level -ne 140 -or $proof.Previous -ne 1975 -or
            $proof.Start.World -ne 845 -or $proof.Start.X -ne 1 -or $proof.Start.Y -ne 2 -or $proof.Start.Altitude -ne 0 -or
            $proof.Active -ne $count -or $proof.Npc -ne 3238 -or $proof.Steps -ne 6 -or $proof.Ambush -ne ($count -gt 0) -or
            $proof.Characters -ne 3 -or $proof.CompletionCount -ne $count -or $proof.ExperiencePerCompletion -ne 11568230 -or
            $proof.Reconnected -ne $true) { throw 'Invalid ambush evidence' }
    }
    if (1976 -notin $catalogue.Id -or !$strict.Add(1976)) { throw 'Unexpected ambush journey' }
}
$melmac = 'Melmac_accepts_a_shared_permit_without_replaying_the_tour'
$melmacRuns = @($results.testName | Where-Object { $_.StartsWith("Jondo.Wakfu.Tests.HeroTests.$melmac") })
if ($melmacRuns.Count -or !$ReportOnly) {
    if ($melmacRuns.Count -ne 3) { throw 'Incomplete Melmac checks' }
    foreach ($count in 0,2,3) {
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-melmac-$count.json" | ConvertFrom-Json
        if ($proof.Test -ne $melmac -or $proof.Quest -ne 5594 -or
            $proof.Start.World -ne 527 -or $proof.Start.X -ne -88 -or $proof.Start.Y -ne -57 -or $proof.Start.Altitude -ne 0 -or
            $proof.HeroLevel -ne $(if ($count -eq 2) { 34 } else { 35 }) -or
            $proof.Permit -ne $(if ($count) { 1 } else { 0 }) -or $proof.Mounts -ne $count -or
            $proof.Receipts.Count -ne $count -or @($proof.Completed | Sort-Object -Unique).Count -ne $count -or
            ($proof.Receipts -join ',') -ne ($proof.Completed -join ',')) { throw 'Invalid Melmac evidence' }
    }
    if (5594 -notin $catalogue.Id -or !$strict.Add(5594)) { throw 'Unexpected Melmac journey' }
}
$house = 'Xelorium_house_requires_the_rescue_and_records_the_visit'
$houseRuns = @($results.testName | Where-Object { $_.StartsWith("Jondo.Wakfu.Tests.JourneyTests.$house") })
if ($houseRuns.Count -or !$ReportOnly) {
    if ($houseRuns.Count -ne 3) { throw 'Incomplete Xelorium house checks' }
    foreach ($count in 0,2,3) {
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-house-$count.json" | ConvertFrom-Json
        if ($proof.Test -ne $house -or $proof.Quest -ne 2448 -or $proof.Level -ne 155 -or $proof.Previous -ne 2447 -or
            $proof.Start.World -ne 922 -or $proof.Start.X -ne -29 -or $proof.Start.Y -ne 45 -or $proof.Start.Altitude -ne -35 -or
            $proof.Active -ne $count -or $proof.Npc -ne 3405 -or $proof.Element -ne 25093 -or $proof.Action -ne 1056 -or
            ($proof.Replies -join ',') -ne $(if ($count) { '7585,7587' } else { '' }) -or
            $proof.Entered -ne $(if ($count) { 919 } else { 0 }) -or $proof.Characters -ne 3 -or
            $proof.CompletionCount -ne $count -or $proof.ExperiencePerCompletion -ne 54228600 -or
            $proof.Reconnected -ne $true) { throw 'Invalid Xelorium house evidence' }
    }
    if (2448 -notin $catalogue.Id -or !$strict.Add(2448)) { throw 'Unexpected Xelorium house journey' }
}
$visits = 'Field_reports_pay_only_eligible_heroes'
$visitRuns = @($results.testName | Where-Object { $_.StartsWith("Jondo.Wakfu.Tests.JourneyTests.$visits") })
if ($visitRuns.Count -or !$ReportOnly) {
    if ($visitRuns.Count -ne 3) { throw 'Incomplete field checks' }
    foreach ($route in @(
        @(1568,1567,135,593,-4,9,2,2625,'5437,5434',3905613),
        @(1978,1977,140,845,1,-4,0,3238,'6368,6369,6371,6372',23106230),
        @(1995,1994,145,858,2,-4,0,3119,'6320,6321,6323',32012181),
        @(1986,1983,140,859,179,-4,0,3116,'6281,6411,6413,6410,6414,6415',11568230),
        @(1418,1249,102,1384,-57,-50,6,5537,'5299,5300',230760),
        @(1761,1760,115,796,4,26,0,2979,'6171,6208',2959497),
        @(1859,1848,115,800,-14,-11,0,2997,'6236,6237',2959497),
        @(1860,1859,115,792,-121,-92,-80,2978,'6233,6235',2959497),
        @(1764,1763,115,796,4,26,0,2979,'6212,6214',3374865),
        @(1949,1948,140,838,2,-1,0,3150,'6253,6255',703818),
        @(1955,1954,140,839,-8,3,5,3108,'',703818),
        @(2705,2704,20,1134,16,9,0,3819,'8008,8074,8075,8078',3461),
        @(2707,2706,20,1134,16,9,0,3819,'8080,8081',9230),
        @(2709,2708,20,1134,16,9,0,3819,'8083,8084,8085',3461),
        @(2712,2720,20,1134,16,9,0,3819,'8086,8087',3461),
        @(2713,2712,20,1134,-22,78,-11,3814,'8088,8089',3461),
        @(2714,2713,20,436,0,1,0,2805,'8094,8098,8102,8103',5769),
        @(3233,3231,115,1120,5,6,4,4273,'9733,9734',11538,1848),
        @(3238,3236,120,1120,5,6,4,4273,'9741,9742',11538,1409),
        @(3243,3241,145,1120,5,6,4,4273,'9747,9748',11538,2000),
        @(2963,2928,35,1063,-59,-2,0,4041,'9099,9100',23076),
        @(1112,1111,100,507,13,-18,0,2370,'4589,4590',751412),
        @(1125,1244,100,508,-9,12,0,2371,'4649',751412),
        @(1224,1109,100,504,1,-60,8,2394,'4738,4739',876888)
    )) {
        $id,$previous,$level,$world,$x,$y,$z,$npc,$answers,$xp,$artifact = $route
        foreach ($count in 0,2,3) {
            $proof = Get-Content -Raw -LiteralPath "$folder/journey-visit-$id-$count.json" | ConvertFrom-Json
            if ($proof.Test -ne $visits -or $proof.Quest -ne $id -or $proof.Level -ne $level -or $proof.Previous -ne $previous -or
                $proof.Start.World -ne $world -or $proof.Start.X -ne $x -or $proof.Start.Y -ne $y -or $proof.Start.Altitude -ne $z -or
                $proof.Active -ne $(if ($artifact) { 3 } else { $count }) -or $proof.Eligible -ne $count -or
                $proof.ArtifactQuest -ne [int]$artifact -or $proof.Npc -ne $npc -or ($proof.Replies -join ',') -ne $answers -or
                $proof.Characters -ne 3 -or $proof.CompletionCount -ne $count -or $proof.ExperiencePerCompletion -ne $xp -or
                $proof.Reconnected -ne $true) { throw "Invalid visit evidence for $id" }
        }
        if ($id -notin $catalogue.Id -or !$strict.Add($id)) { throw "Unexpected visit quest $id" }
    }
}
$dig = 'Sunken_door_scene_then_three_archaeologists_in_order'
$digRuns = @($results.testName | Where-Object { $_.StartsWith("Jondo.Wakfu.Tests.JourneyTests.$dig") })
if ($digRuns.Count -or !$ReportOnly) {
    if ($digRuns.Count -ne 3) { throw 'Incomplete temple checks' }
    foreach ($count in 0,2,3) {
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-dig-$count.json" | ConvertFrom-Json
        $expectedScene = if ($count) { 2055 } else { 0 }
        $signal = if ($count) { 16299 } else { 0 }
        if ($proof.Test -ne $dig -or $proof.Level -ne 20 -or $proof.Previous -ne 2700 -or
            $proof.Start.World -ne 1003 -or $proof.Start.X -ne -9 -or $proof.Start.Y -ne -3 -or $proof.Start.Altitude -ne -15 -or
            $proof.Active -ne $count -or $proof.Door -ne 25603 -or $proof.Scene -ne $expectedScene -or $proof.Signal -ne $signal -or
            $proof.Characters -ne 3 -or $proof.CompletionCount -ne (4 * $count) -or $proof.ExperiencePerCompletion -ne 3461 -or
            ($proof.Quests -join ',') -ne '2701,2702,2703,2704' -or $proof.Reconnected -ne $true) { throw 'Invalid temple evidence' }
    }
    foreach ($id in 2701..2704) {
        if ($id -notin $catalogue.Id -or !$strict.Add($id)) { throw "Unexpected temple quest $id" }
    }
}
$turnIns = @(
    @{ Route='laura'; World=1134; Test='Laura_checks_the_temple_and_pays_each_archaeologist_once'; Level=20; X=-22; Y=78; Z=-11;
       Previous=2698; Npc=3814; Quest=2699; Kamas=500; XP=3461; Items=@{ Title=385 } }
    @{ Route='chaos'; World=527; Test='Chaos_seed_requires_an_active_report_and_pays_each_hero_once'; Level=5; X=58; Y=15; Z=4;
       Previous=2158; Npc=3272; Quest=2159; Kamas=250; XP=577; Items=@{ Item=32788 } }
    @{ Route='bounty'; World=527; Test='First_bounty_pays_only_after_the_verdict_and_only_once'; Level=15; X=-24; Y=2; Z=0;
       Previous=3973; Npc=4573; Quest=3974; Kamas=3000; XP=8077; Items=@{ Title=518; Emote=20230 } }
)
foreach ($turnIn in $turnIns) {
    $method = "Jondo.Wakfu.Tests.JourneyTests.$($turnIn.Test)"
    $runs = @($results.testName | Where-Object { $_.StartsWith($method) })
    if (!$runs.Count -and $ReportOnly) { continue }
    if ($runs.Count -ne 3) { throw "Incomplete checks for $method" }
    foreach ($count in 0,2,3) {
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-$($turnIn.Route)-$count.json" | ConvertFrom-Json
        if ($proof.Test -ne $turnIn.Test -or $proof.Level -ne $turnIn.Level -or
            $proof.Start.World -ne $turnIn.World -or $proof.Start.X -ne $turnIn.X -or $proof.Start.Y -ne $turnIn.Y -or $proof.Start.Altitude -ne $turnIn.Z -or
            $proof.Previous -ne $turnIn.Previous -or $proof.Active -ne $count -or $proof.Characters -ne 3 -or
            $proof.Npc -ne $turnIn.Npc -or $proof.Quest -ne $turnIn.Quest -or $proof.Kamas -ne ($turnIn.Kamas * $count) -or
            $proof.ExperiencePerCompletion -ne $turnIn.XP -or $proof.CompletionCount -ne $count -or
            $proof.Reconnected -ne $true) { throw "Invalid evidence for $method" }
        foreach ($key in $turnIn.Items.Keys) {
            if ($proof.$key -ne $turnIn.Items[$key]) { throw "Missing $key for $method" }
        }
    }
    if ($turnIn.Quest -notin $catalogue.Id -or !$strict.Add($turnIn.Quest)) { throw "Unexpected quest for $method" }
}
$ullu = 'Jondo.Wakfu.Tests.JourneyTests.Ullu_needs_the_cult_and_all_five_replies'
$ulluTests = @($results.testName | Where-Object { $_.StartsWith($ullu) })
if ($ulluTests.Count) {
    if ($ulluTests.Count -ne 4) { throw 'Incomplete Ullu checks' }
    foreach ($case in @(@(20,3,0), @(21,0,0), @(21,2,2), @(21,3,3))) {
        $level, $prepared, $expected = $case
        $proof = Get-Content -Raw -LiteralPath "$folder/journey-ullu-$level-$prepared.json" | ConvertFrom-Json
        if ("Jondo.Wakfu.Tests.JourneyTests.$($proof.Test)" -ne $ullu -or $proof.Level -ne $level -or
            $proof.Start.World -ne 527 -or $proof.Start.X -ne 38 -or $proof.Start.Y -ne 2 -or $proof.Start.Altitude -ne 4 -or
            $proof.Previous -ne 2170 -or $proof.Prepared -ne $prepared -or $proof.Characters -ne 3 -or
            $proof.Npc -ne 1134 -or $proof.Quest -ne 2675 -or $proof.Item -ne 18768 -or
            $proof.ExperiencePerCompletion -ne 2308 -or $proof.CompletionCount -ne $expected -or
            $proof.Reconnected -ne $true) { throw 'Invalid Ullu evidence' }
    }
    if (2675 -notin $catalogue.Id -or !$strict.Add(2675)) { throw 'Unexpected Ullu journey' }
} elseif (!$ReportOnly) { throw 'Missing Ullu test' }
$trial = 'Jondo.Wakfu.Tests.JourneyTests.The_court_needs_evidence_before_the_verdict'
if ($trial -in $results.testName) {
    $proof = Get-Content -Raw -LiteralPath "$folder/journey-court.json" | ConvertFrom-Json
    if ("Jondo.Wakfu.Tests.JourneyTests.$($proof.Test)" -ne $trial -or $proof.Level -ne 15 -or
        $proof.Start.World -ne 1214 -or $proof.Start.X -ne 0 -or $proof.Start.Y -ne 0 -or
        $proof.Previous -ne 3972 -or $proof.Quest -ne 3973 -or $proof.Next -ne 3974 -or
        $proof.Characters -ne 3 -or $proof.Reconnected -ne $true -or
        3973 -notin $catalogue.Id -or !$strict.Add(3973)) { throw 'Invalid courtroom evidence' }
} elseif (!$ReportOnly) { throw 'Missing courtroom test' }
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
    # These are overlapping observations from the replay log, never a proof of unassisted play.
    $credited = foreach ($note in $r.Notes) {
        if ($note -match '^quest (\d+) was taken for done$') { [int]$Matches[1] }
    }
    $creditedGoals = foreach ($note in $r.Notes) {
        if ($note -match '^goal (\d+) of another quest was taken for done$') { [int]$Matches[1] }
    }
    $boosts = foreach ($note in $r.Notes) {
        if ($note -match '^level (\d+) to win a fight$') { [int]$Matches[1] }
    }
    $adjusted = foreach ($note in $r.Notes) {
        if ($note -match '^goal (\d+): some of the .* beaten, the others counted$') { [int]$Matches[1] }
    }
    [pscustomobject]@{Id=$q.Id; Category=$q.Category; Level=$q.Level; Assisted=$r.How; Protocol=$strict.Contains($q.Id); Scenes=$r.Scenes.Count; Dialogs=$r.Dialogs.Count; CompletionReceived=($r.Completions -contains $q.Id); Reason=$why; Milliseconds=$r.Took
        CreditedQuests=($credited -join ','); CreditedGoals=($creditedGoals -join ','); FightBoostLevels=($boosts -join ','); AdjustedKillGoals=($adjusted -join ',')
    }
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
    ProtocolQuestIds=@($strict | Sort-Object)
    ProtocolCompleted=$strict.Count
    AssistedWithScenes=@($rows | Where-Object Scenes -gt 0).Count
    AssistedWithDialogs=@($rows | Where-Object Dialogs -gt 0).Count
    AssistedOkWithCompletion=@($rows | Where-Object { $_.Assisted -eq 'Ok' -and $_.CompletionReceived }).Count
    AssistedOkWithCreditedQuests=@($rows | Where-Object { $_.Assisted -eq 'Ok' -and $_.CreditedQuests }).Count
    AssistedOkWithCreditedGoals=@($rows | Where-Object { $_.Assisted -eq 'Ok' -and $_.CreditedGoals }).Count
    AssistedOkWithFightBoosts=@($rows | Where-Object { $_.Assisted -eq 'Ok' -and $_.FightBoostLevels }).Count
    AssistedOkWithAdjustedKills=@($rows | Where-Object { $_.Assisted -eq 'Ok' -and $_.AdjustedKillGoals }).Count
    AssistedOk=@($rows | Where-Object Assisted -eq 'Ok').Count
    AssistedSkipped=@($rows | Where-Object Assisted -eq 'Skipped').Count
    AssistedFailed=@($rows | Where-Object Assisted -eq 'Failed').Count
    OutsideCatalogue=$byId.Count-$rows.Count
    Blockers=@($rows | Where-Object Reason | Group-Object Reason | Sort-Object Count -Descending | Select-Object Name,Count)
    ProtocolScenarios=@($results.testName -match 'JourneyTests') + $melmacRuns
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
$terrain = @($cases | Where-Object { $null -ne $_.data.isolated })
if ($terrain.Count -or !$ReportOnly) {
    if ($terrain.Count -ne $cases.Count) { throw 'Incomplete terrain checks' }
    $summary.TerrainChecks = $terrain.Count
    $summary.NoRoundTrip = @($terrain | Where-Object { $_.data.isolated.Count -gt 0 }).Count
}
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$folder/summary.json"
[pscustomobject]$summary
