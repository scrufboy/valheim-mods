param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'valheim_server_Data\Managed'
foreach ($name in 'UnityEngine.CoreModule.dll', 'assembly_utils.dll', 'assembly_valheim.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $managed $name))
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$warn = [Action[string]]{ param($message) throw $message }
$fixture = [IO.Directory]::CreateTempSubdirectory('LWC-Ravens-Review-').FullName
$audit = $assembly.GetType('LwcRavens.RavenDialogueAudit', $true).GetConstructors()[0]
$first = $audit.Invoke([object[]]@($fixture, 'first-run', $warn))
$first.Record('NewDayNumber', 'asked', 'Both attempt 1', $null)
$first.Record('NewDayNumber', 'rejected', 'Both attempt 1: a line repeated the day number', 'Day 256.')
$first.Record('NewDayNumber', 'asked', 'Both attempt 2', $null)
$first.Record('NewDayNumber', 'accepted', 'Hugin and Munin', 'Two grounded lines.')
$first.Flush()

$auditPath = Join-Path $fixture 'dialogue-review.jsonl'
$stream = [IO.File]::OpenWrite($auditPath)
try { $stream.SetLength(2 * 1024 * 1024) } finally { $stream.Dispose() }
$second = $audit.Invoke([object[]]@($fixture, 'second-run', $warn))
$second.Record('NewDayNumber', 'authored', 'no new grounded model reply', $null)
$second.Flush()
if (!(Test-Path -LiteralPath "$auditPath.1")) { throw 'The prior review log was lost after rotation.' }
$review = @( & (Join-Path $PSScriptRoot 'Review-RavenDialogue.ps1') -JournalDirectory $fixture )
if ($review.Count -ne 1 -or $review[0].Sessions -ne 2 -or $review[0].BothVoices -ne 1 -or
    $review[0].Authored -ne 1 -or $review[0].AcceptancePercent -ne 50 -or
    $review[0].CommonRejections -notmatch 'repeated the day number') {
    throw 'The review miscounted sessions, retries, or accepted replies.'
}

$watch = [Activator]::CreateInstance($assembly.GetType('LwcRavens.RavenPlayerWatch', $true))
$avatar = [ZDOID]::new([long]17, [uint32]1)
$equipped = [int[]]@(11, 2, 3, 4, 5, 6, 7)
$next = [int[]]@(22, 2, 3, 4, 5, 6, 7)
$later = [int[]]@(33, 2, 3, 4, 5, 6, 7)
$change = $watch.Sample($avatar, 'floki', $false, $equipped, 0)
if ($change.Item1 -or $change.Item2) { throw 'Initial player state was treated as a change.' }
$change = $watch.Sample($avatar, 'floki', $true, $next, 1)
if (!$change.Item1 -or !$change.Item2) { throw 'A bed or equipment change was lost.' }
$change = $watch.Sample($avatar, 'floki', $false, $later, 2)
if (!$change.Item1 -or $change.Item2) { throw 'An equipment rate limit suppressed a bed transition.' }
$change = $watch.Sample($avatar, 'floki', $false, $later, 16)
if ($change.Item1 -or !$change.Item2) { throw 'A stable equipment change did not become journal context.' }
$change = $watch.Sample($avatar, 'other', $true, $equipped, 17)
if ($change.Item1 -or $change.Item2) { throw 'Player state survived an identity change.' }
$game = [Game].GetMethod('RegisterKill')
$route = [ZRoutedRpc].GetMethod('InvokeRoutedRPC', [type[]]@([long],[ZDOID],[string],[object[]]))
if (!$game -or $game.GetParameters()[5].ParameterType -ne [bool] -or !$route) {
    throw 'The staged signal observers do not match the installed game methods.'
}

'Dialogue review persisted across sessions, rated one accepted reply and one fallback, and preserved player attribution.'

$journalType = $assembly.GetType('LwcRavens.RavenJournal', $true)
$observationType = $assembly.GetType('LwcRavens.RavenObservation', $true)
$journal = $journalType.GetConstructors()[0].Invoke([object[]]@($fixture, [long]32, [int]64, $warn))
$dayStart = [datetimeoffset]::UtcNow.AddMinutes(-30)
function Add-Fact([int]$minute, [string]$route, [string]$fact) {
    $event = $observationType.GetConstructors()[0].Invoke([object[]]@(
        $dayStart.AddMinutes($minute), $route, 'Bonko', $fact, $null, $null, $null, $null))
    $journal.Record($event)
    return $event
}
$null = Add-Fact -1 'BossFirstDefeat' 'An older boss defeat to exclude.'
$null = Add-Fact 0 'NewDayNumber' 'Day 255 has begun.'
$null = Add-Fact 4 'PlayerPortalTravel' 'Floki traveled through Spawn.'
$null = Add-Fact 8 'PlayerPortalTravel' 'Floki traveled through Spawn.'
$null = Add-Fact 9 'NewDayNumber' 'Day 255 has begun.'
$null = Add-Fact 12 'EventStart' 'The ground is shaking.'
$null = Add-Fact 25 'ServerSave' 'The realm saved.'
$current = Add-Fact 30 'NewDayNumber' 'Day 256 has begun.'
$current.GameDay = 256
$highlights = @($journal.Recall($current))
if (($highlights.Route -join ',') -cne 'EventStart,PlayerPortalTravel') {
    throw 'Dawn context included stale activity, repeated travel, or lost the day before a restart.'
}
$repeated = Add-Fact 31 'NewDayNumber' 'Day 256 has begun.'
if (@($journal.Recall($repeated)).Count -ne 0) { throw 'A restart repeated the previous game day recap.' }
$untracked = Add-Fact 32 'NewDayNumber' 'Day 258 has begun.'
if (@($journal.Recall($untracked)).Count -ne 0) { throw 'An incomplete day was treated as known history.' }
'Dawn replay used the previous game day only and withheld repeated or unbounded recaps.'
