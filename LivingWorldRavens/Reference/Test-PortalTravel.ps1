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
$trackerType = $assembly.GetType('LwcRavens.RavenPortalTravel', $true)
$portalType = $assembly.GetType('LwcRavens.RavenPortalTravel+Portal', $true)
$pair = [Array]::CreateInstance($portalType, 3)

$homePortal = [ZDOID]::new([long]12, [uint32]1)
$forest = [ZDOID]::new([long]12, [uint32]2)
$unrelated = [ZDOID]::new([long]12, [uint32]3)
$player = [ZDOID]::new([long]7, [uint32]1)
$newLife = [ZDOID]::new([long]7, [uint32]2)
$entry = [UnityEngine.Vector3]::new(3, 2, 1)
$exit = [UnityEngine.Vector3]::new(720, 20, 8)
$alternate = [UnityEngine.Vector3]::new(250, 5, 6)
$constructor = $portalType.GetConstructors()[0]
$tag = 'Main *Home* @everyone'
$pair.SetValue($constructor.Invoke([object[]]@($homePortal, $forest, $entry, $tag)), 0)
$pair.SetValue($constructor.Invoke([object[]]@($forest, $homePortal, $exit, $tag)), 1)
$pair.SetValue($constructor.Invoke([object[]]@($unrelated, $forest, $alternate, 'Different')), 2)

$tracker = [Activator]::CreateInstance($trackerType)
if ($tracker.Observe(7, $player, 1, $entry, $pair)) { throw 'A starting sample counted as a trip.' }
$trip = $tracker.Observe(7, $player, 2, $exit, $pair)
if (!$entry.Equals($trip.Departure) -or $trip.Tag -cne $tag) {
    throw 'A reciprocal, same-character portal journey was lost.'
}
if ($tracker.Observe(7, $player, 3, $exit, $pair)) { throw 'Standing by the exit reposted a journey.' }
if ($tracker.Observe(7, $player, 4, $alternate, $pair)) { throw 'An unrelated portal was accepted.' }
if ($tracker.Observe(7, $player, 5, $exit, $pair)) { throw 'A one-way link was treated as paired.' }
if ($tracker.Observe(7, $newLife, 6, $entry, $pair)) { throw 'A new avatar or respawn reused the previous position.' }
if ($tracker.Observe(7, $player, 24, $entry, $pair)) { throw 'A stale departure matched with a later arrival.' }
if (!$entry.Equals($tracker.Observe(7, $player, 27, $exit, $pair).Departure)) {
    throw 'A later legitimate passage was lost.'
}
$disconnected = [Collections.Generic.HashSet[ZDOID]]::new()
$tracker.RetainOnline($disconnected)
if ($tracker.Observe(7, $player, 30, $entry, $pair)) { throw 'An offline character retained a departure sample.' }
$rapid = [Activator]::CreateInstance($trackerType)
$null = $rapid.Observe(7, $player, 1, $entry, $pair)
if (!$rapid.Observe(7, $player, 2, $exit, $pair) -or
    !$rapid.Observe(7, $player, 3, $entry, $pair) -or
    !$rapid.Observe(7, $player, 4, $exit, $pair) -or
    $rapid.Observe(7, $player, 5, $exit, $pair)) {
    throw 'Distinct rapid trips did not each produce one detection.'
}
'Portal replay passed. Reciprocal passages report once per distinct trip.'
$describe = $trackerType.GetMethod('Describe', [Reflection.BindingFlags]'Static,NonPublic')
$report = $describe.Invoke($null, [object[]]@('Floki', 'Black Forest', 'Meadows', $tag))
if (!$report.Contains('Main \*Home\* @' + [char]0x200b + 'everyone')) {
    throw 'The display did not preserve and escape the player-authored tag.'
}
$pair.SetValue($constructor.Invoke([object[]]@($forest, $homePortal, $exit, 'Different')), 1)
$retagged = [Activator]::CreateInstance($trackerType)
$null = $retagged.Observe(7, $player, 1, $entry, $pair)
$trip = $retagged.Observe(7, $player, 2, $exit, $pair)
if ($null -eq $trip -or $trip.Tag) { throw 'A disagreeing tag was reported as established.' }

$pair.SetValue($constructor.Invoke([object[]]@($forest, $homePortal, $exit, $tag)), 1)
$multi = [Activator]::CreateInstance($trackerType)
$otherPlayer = [ZDOID]::new([long]8, [uint32]1)
$belongs = $trackerType.GetMethod('MatchesPeer', [Reflection.BindingFlags]'Static,NonPublic')
if (!$belongs.Invoke($null, [object[]]@([long]7, $player, [long]7)) -or
    $belongs.Invoke($null, [object[]]@([long]8, $player, [long]8)) -or
    $belongs.Invoke($null, [object[]]@([long]7, $player, [long]8))) {
    throw 'Portal tracking accepted the wrong character or current owner.'
}
$null = $multi.Observe(7, $player, 1, $entry, $pair)
$null = $multi.Observe(8, $otherPlayer, 1, $entry, $pair)
$trip = $multi.Observe(7, $player, 2, $exit, $pair)
if ($null -eq $trip -or !$entry.Equals($trip.Departure) -or
    $multi.Observe(8, $otherPlayer, 2, $entry, $pair)) {
    throw 'A passage was copied to another connected character.'
}
'Two-player replay passed. A mismatched character owner cannot produce a portal report.'

$observationType = $assembly.GetType('LwcRavens.RavenObservation', $true)
$chatterType = $assembly.GetType('LwcRavens.RavenChatter', $true)
$validate = $chatterType.GetMethod('PortalReplyIsGrounded', [Reflection.BindingFlags]'Static,NonPublic')
$now = [DateTimeOffset]::UtcNow
$observation = $observationType.GetConstructors()[0]
$journey = $observation.Invoke([object[]]@($now, 'PlayerPortalTravel', 'Bhonk Binghson', 'Two linked portals.',
    $null, 'character-a', $null, $null))
$journey.OriginBiome = 'Black Forest'
$journey.Biome = 'Black Forest'
$history = [Array]::CreateInstance($observationType, 1)
$other = $observation.Invoke([object[]]@($now.AddMinutes(-8), 'PlayerBiome', 'Bhonk Binghson', 'A different character.',
    $null, 'character-b', $null, $null))
$other.Biome = 'Black Forest'
$history.SetValue($other, 0)
$invented = "They've gone and done it, have they? Binghson off to the Deep North again?"
if ($validate.Invoke($null, [object[]]@($invented, $journey, $history)) -or
    $validate.Invoke($null, [object[]]@('Back to the Black Forest again?', $journey, $history)) -or
    !$validate.Invoke($null, [object[]]@('Two ends in the Black Forest. Efficient, if you like trees.', $journey, $history))) {
    throw 'Portal dialogue did not respect the observed biomes and character history.'
}
$earlier = $observation.Invoke([object[]]@($now.AddMinutes(-7), 'PlayerBiome', 'Bhonk Binghson', 'An earlier visit.',
    $null, 'character-a', $null, $null))
$earlier.Biome = 'Black Forest'
$history.SetValue($earlier, 0)
if (!$validate.Invoke($null, [object[]]@('Back to the Black Forest again?', $journey, $history)) -or
    $validate.Invoke($null, [object[]]@($invented, $journey, $history))) {
    throw 'A real prior visit did not license only the observed destination.'
}
'Portal voice checks passed for the live bad line, the observed endpoints and same-character history.'
