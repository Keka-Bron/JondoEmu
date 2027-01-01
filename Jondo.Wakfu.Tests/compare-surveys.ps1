#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Previous,
    [Parameter(Mandatory)][string]$Current
)
$ErrorActionPreference = 'Stop'
function Read-QuestSurvey([string]$Directory) {
    $summary = Get-Content -Raw -LiteralPath (Join-Path $Directory summary.json) | ConvertFrom-Json
    $rows = @{}
    foreach ($row in Import-Csv -LiteralPath (Join-Path $Directory quests.csv)) {
        $id = [int]$row.Id
        if ($id -le 0 -or $rows.ContainsKey($id) -or $row.Assisted -notin 'Ok','Skipped','Failed') {
            throw "Invalid or duplicate quest $id in $Directory"
        }
        $rows[$id] = $row
    }
    if (!$rows.Count -or $rows.Count -ne $summary.Visible) { throw "Incomplete survey in $Directory" }
    return $rows
}
$before = Read-QuestSurvey $Previous
$after = Read-QuestSurvey $Current
if ($before.Count -ne $after.Count) { throw 'Catalogue sizes differ' }
$confirmed = 0
$changes = foreach ($id in $after.Keys | Sort-Object) {
    if (!$before.ContainsKey($id)) { throw "Quest $id missing from previous catalogue" }
    $a = $before[$id]
    $b = $after[$id]
    if ($a.Assisted -eq 'Ok' -and $b.Assisted -eq 'Ok' -and
        $a.CompletionReceived -eq 'True' -and $b.CompletionReceived -eq 'True') { $confirmed++ }
    if ($a.Assisted -ne $b.Assisted -or $a.CompletionReceived -ne $b.CompletionReceived) {
        [pscustomobject]@{Id=$id; Before=$a.Assisted; After=$b.Assisted; PreviousReason=$a.Reason;
            CurrentReason=$b.Reason; PreviousReceipt=$a.CompletionReceived; CurrentReceipt=$b.CompletionReceived}
    }
}
[pscustomobject]@{
    Visible=$after.Count
    AssistedWithReceiptBothTimes=$confirmed
    Changes=@($changes | Where-Object { $_ })
    ReplayIds=($changes.Id -join ',')
}
