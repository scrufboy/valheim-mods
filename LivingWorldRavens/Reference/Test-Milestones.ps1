param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'valheim_server_Data\Managed'
foreach ($name in 'UnityEngine.CoreModule.dll', 'UnityEngine.dll', 'assembly_valheim.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $managed $name))
}
foreach ($name in '0Harmony.dll', 'BepInEx.dll', 'Mono.Cecil.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $GamePath ('BepInEx\core\' + $name)))
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$signals = $assembly.GetType('LwcRavens.RavenBossSignals', $true)
$static = [Reflection.BindingFlags]'Static,Public,NonPublic'
$instance = [Reflection.BindingFlags]'Instance,Public,NonPublic'
$bosses = $signals.GetField('Bosses', $static).GetValue($null)
$start = $signals.GetMethod('BeginReveal', $static)
$respond = $signals.GetMethod('ObserveResponse', $static)
$finish = $signals.GetMethod('EndReveal', $static)
$beforeKey = $signals.GetMethod('BeforeSetKey', $static)
$afterKey = $signals.GetMethod('AfterSetKey', $static)
$describe = $signals.GetMethod('Describe', $static)

# The installed methods must have the vanilla payload and routing shapes the hooks expect.
$game = [Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $managed 'assembly_valheim.dll'))
try {
    $location = $game.GetType('Game').Methods | Where-Object Name -CEQ 'RPC_DiscoverClosestLocation'
    $worldKey = $game.GetType('ZoneSystem').Methods | Where-Object Name -CEQ 'RPC_SetGlobalKey'
    $response = $location.Body.Instructions | Where-Object { $_.Operand -ceq 'RPC_DiscoverLocationResponse' }
    $pin = ($game.GetType('Minimap').NestedTypes | Where-Object Name -CEQ 'PinType').Fields |
        Where-Object Name -CEQ 'Boss'
    if (($location.Parameters.ParameterType.FullName -join ',') -cne
            'System.Int64,System.String,UnityEngine.Vector3,System.String,System.Int32,System.Boolean,System.Boolean' -or
        ($worldKey.Parameters.ParameterType.FullName -join ',') -cne 'System.Int64,System.String' -or
        !$response -or $pin.Constant -ne 9) {
        throw 'The game methods do not match the dedicated-server milestone hooks.'
    }
} finally {
    $game.Dispose()
}

$reveals = [Collections.Generic.List[string]]::new()
$defeats = [Collections.Generic.List[string]]::new()
$revealField = $signals.GetField('onReveal', $static)
$defeatField = $signals.GetField('onDefeat', $static)
$revealField.SetValue($null, [Management.Automation.LanguagePrimitives]::ConvertTo(
    { param($requester, $boss) $reveals.Add(('{0}:{1}' -f $requester, $boss.Name)) }, $revealField.FieldType))
$defeatField.SetValue($null, [Management.Automation.LanguagePrimitives]::ConvertTo(
    { param($boss) $defeats.Add($boss.Name) }, $defeatField.FieldType))

function Replay-Reveal($boss, [string]$mode) {
    $pinType = if ($mode -eq 'normal-pin') { 14 } else { 9 }
    $pinName = if ($mode -eq 'wrong-pin') { '$enemy_troll' } else { $boss.Pin }
    $request = [object[]]@([long]42, $boss.Location, $pinName, [int]$pinType, $null)
    $start.Invoke($null, $request)
    if ($mode -ne 'no-reply') {
        $recipient = if ($mode -eq 'wrong-recipient') { [long]10 } else { [long]42 }
        $argsForResponse = [object[]]@($recipient, 'RPC_DiscoverLocationResponse',
            [object[]]@($pinName, [int]$pinType, [UnityEngine.Vector3]::new(123, 4, 456), $true))
        $respond.Invoke($null, $argsForResponse)
        $respond.Invoke($null, $argsForResponse)
    }
    $failure = if ($mode -eq 'failed') { [InvalidOperationException]::new('Fixture failed') } else { $null }
    $finish.Invoke($null, [object[]]@($failure, $request[4]))
}

$zoneType = [type]'ZoneSystem'
$zone = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($zoneType)
$keys = [Collections.Generic.Dictionary[string,string]]::new()
$zoneType.GetField('m_globalKeysValues', $instance).SetValue($zone, $keys)
function Replay-WorldKey([string]$key, [bool]$apply) {
    $arguments = [object[]]@($zone, $key, $null)
    $beforeKey.Invoke($null, $arguments)
    if ($apply) { $keys[$key] = '' }
    $afterKey.Invoke($null, [object[]]@($zone, $arguments[2]))
}

$firstBoss = $bosses[0]
foreach ($mode in 'no-reply', 'wrong-recipient', 'wrong-pin', 'normal-pin', 'failed') {
    Replay-Reveal $firstBoss $mode
}
Replay-WorldKey $firstBoss.DefeatKey $false
Replay-WorldKey 'defeated_frozenking' $true
Replay-WorldKey 'defeated_unknown' $true
Replay-WorldKey 'killed_foo' $true
if ($reveals.Count -ne 0 -or $defeats.Count -ne 0) { throw 'An unconfirmed milestone was reported.' }
foreach ($boss in $bosses) {
    Replay-Reveal $boss 'successful'
    Replay-WorldKey $boss.DefeatKey $true
    Replay-WorldKey $boss.DefeatKey $true
}
if ($bosses.Count -ne 8 -or $reveals.Count -ne 8 -or $defeats.Count -ne 8) {
    throw 'The replay did not produce exactly one response and one new key observation per boss.'
}
if (($reveals -join '|') -cne (($bosses | ForEach-Object { '42:' + $_.Name }) -join '|') -or
    ($defeats -join '|') -cne ($bosses.Name -join '|')) {
    throw 'A reveal or defeat was associated with the wrong boss or player.'
}

$chatter = $assembly.GetType('LwcRavens.RavenChatter', $true)
$send = $chatter.GetMethod('ReportMilestone', $static)
$posts = [Collections.Generic.List[string]]::new()
$destination = [Action[string]]{ param($report) $posts.Add($report) }
$journalType = $assembly.GetType('LwcRavens.RavenJournal', $true)
$observationType = $assembly.GetType('LwcRavens.RavenObservation', $true)
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('LWC-Milestones-' + [guid]::NewGuid().ToString('N'))
$warn = [Action[string]]{ param($message) throw $message }
$localUser = 'a' * 64
$otherUser = 'b' * 64
$journal = $journalType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]11, [int]32, $warn))
$elder = $bosses[1]

if ($journal.Discoveries.Sample($localUser, 'Meadows') -ne 'None' -or
    $journal.Discoveries.Sample($localUser, 'Meadows') -ne 'First' -or
    $journal.Discoveries.Sample($localUser, 'Meadows') -ne 'None') {
    throw 'The first stable starting biome did not report exactly once.'
}
if (!$journal.BossMilestones.Remember($localUser, $elder.DefeatKey) -or
    $journal.BossMilestones.Remember($localUser, $elder.DefeatKey)) {
    throw 'A reread repeated a boss location reveal.'
}
$reveal = $describe.Invoke($null, [object[]]@('Bonko', $elder, 'Devin', $localUser))
$send.Invoke($null, [object[]]@($journal, $reveal.Item1, $reveal.Item2, $null, $destination))

if ($journal.Discoveries.Sample($localUser, 'Black Forest') -ne 'None' -or
    $journal.Discoveries.Sample($localUser, 'Black Forest') -ne 'First' -or
    $journal.Discoveries.Sample($localUser, 'Black Forest') -ne 'None') {
    throw 'The first biome discovery did not fire exactly once.'
}
$biome = $observationType.GetConstructors()[0].Invoke([object[]]@(
    [DateTimeOffset]::UtcNow, 'PlayerBiome', 'Devin', 'Devin reached the Black Forest.', $null, $localUser, $null, $null))
$biome.Biome = 'Black Forest'
$send.Invoke($null, [object[]]@($journal, $biome, 'Devin reached the Black Forest.', $null, $destination))

if (!$journal.BossMilestones.Remember('world', $elder.DefeatKey) -or
    $journal.BossMilestones.Remember('world', $elder.DefeatKey)) {
    throw 'The first realm defeat was not distinct from the player reveal, or it duplicated.'
}
$defeat = $describe.Invoke($null, [object[]]@('Bonko', $elder, $null, $null))
$send.Invoke($null, [object[]]@($journal, $defeat.Item1, $defeat.Item2, $null, $destination))
$journal.Flush()

if ($posts.Count -ne 3 -or $posts[0] -notmatch '\*\*Devin\*\* received a location for \*\*The Elder\*\*' -or
    $posts[1] -cne 'Devin reached the Black Forest.' -or
    $posts[2] -notmatch 'First defeat of \*\*The Elder\*\* recorded in \*\*Bonko\*\*') {
    throw 'The existing delivery path did not emit the three expected authored reports.'
}
$saved = Get-Content -LiteralPath (Join-Path $fixture '000000000000000B.json') -Raw | ConvertFrom-Json
if (($saved.observations.Route -join ',') -cne 'PlayerBossReveal,PlayerBiome,BossFirstDefeat' -or
    $saved.observations[0].CharacterKey -cne $localUser -or $saved.observations[1].Biome -cne 'Black Forest' -or
    $saved.observations[2].Boss -cne 'The Elder' -or $saved.observations[2].CharacterKey) {
    throw 'The journal did not retain the right subjects, boss, and biome for all three events.'
}
$reload = $journalType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]11, [int]32, $warn))
if ($reload.BossMilestones.Remember($localUser, $elder.DefeatKey) -or
    $reload.BossMilestones.Remember('world', $elder.DefeatKey) -or
    !$reload.BossMilestones.Remember($otherUser, $elder.DefeatKey) -or
    $reload.Discoveries.Sample($localUser, 'Black Forest') -ne 'None' -or
    $reload.Discoveries.Sample($localUser, 'Black Forest') -ne 'None') {
    throw 'A restart lost an existing milestone or reused a different character identity.'
}
$anotherWorld = $journalType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]12, [int]32, $warn))
if (!$anotherWorld.BossMilestones.Remember('world', $elder.DefeatKey)) {
    throw 'A boss defeat carried over into an unrelated world.'
}

'Boss milestones: 8 boss locations and 8 progression keys passed. Failed reveals, wrong recipients, repeats, and the early Frozen King key were excluded.'
'Delivery replay: a boss reveal, a biome discovery, and a first world defeat reached the same journal and test destination exactly once. Character and world isolation survived reload.'
