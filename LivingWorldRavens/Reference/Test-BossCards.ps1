param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll,
    [string]$PreviewDirectory
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'valheim_server_Data\Managed'
foreach ($name in 'UnityEngine.CoreModule.dll', 'assembly_utils.dll', 'assembly_valheim.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $managed $name))
}
[void][Reflection.Assembly]::LoadFrom((Join-Path $GamePath 'BepInEx\core\0Harmony.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic'
$signals = $assembly.GetType('LwcRavens.RavenBossSignals', $true)
$cards = $assembly.GetType('LwcRavens.RaidCards', $true)
$bosses = $signals.GetField('Bosses', $flags).GetValue($null)
$active = $signals.GetMethod('FindActiveEncounter', $flags)
$activationFlags = $signals.GetMethod('HasActivationFlags', $flags)
$describe = $signals.GetMethod('DescribeEncounter', $flags)
$make = $cards.GetMethod('ForBoss', $flags)
$payload = $cards.GetMethod('BuildPayload', $flags)
$art = $cards.GetField('Artwork', $flags).GetValue($null)
$eikthyr = $bosses[0]
$bonemass = $bosses[2]
foreach ($boss in $bosses) {
    $filename = 'lwc-raid-boss-' + $boss.Prefab.ToLowerInvariant() + '.png'
    $stream = $assembly.GetManifestResourceStream('LwcRavens.RaidCards.' + $filename)
    if (!$stream) { throw "The packaged creature icon is missing for $($boss.Name)." }
    $bytes = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($bytes)
        $art.Add($filename, $bytes.ToArray())
    } finally { $stream.Dispose(); $bytes.Dispose() }
    if ($make.Invoke($null, [object[]]@($boss, 'Bonko', $false, $false)).Image -cne $filename -or
        $make.Invoke($null, [object[]]@($boss, 'Bonko', $true, $false)).Image -cne $filename) {
        throw "One boss phase lost its original creature art for $($boss.Name)."
    }
    $hash = [StringExtensionMethods]::GetStableHashCode($boss.Prefab)
    if ($active.Invoke($null, [object[]]@($hash, $true, $true)).Name -cne $boss.Name -or
        $active.Invoke($null, [object[]]@($hash, $true, $false)) -or
        $active.Invoke($null, [object[]]@($hash, $false, $true))) {
        throw "The activation gate failed for $($boss.Name)."
    }
}
if ($activationFlags.Invoke($null, [object[]]@($true, $false)) -or
    $activationFlags.Invoke($null, [object[]]@($false, $true)) -or
    !$activationFlags.Invoke($null, [object[]]@($true, $true))) {
    throw 'A separate network update of the count or alert flag blocked the eventual start.'
}
$phase = [StringExtensionMethods]::GetStableHashCode('FrozenKing_p3')
if ($active.Invoke($null, [object[]]@($phase, $true, $true))) { throw 'A phase change opened another encounter.' }
$repeat = $describe.Invoke($null, [object[]]@('Bonko', $bonemass, $true))
if ($repeat.Item1.Route -cne 'BossEncounterStart' -or $repeat.Item2 -notmatch 'underway again') {
    throw 'Repeat boss starts did not get a new rally message.'
}
$first = $make.Invoke($null, [object[]]@($eikthyr, 'Bonko', $true, $false))
$start = $make.Invoke($null, [object[]]@($eikthyr, 'Bonko', $false, $false))
$opening = $make.Invoke($null, [object[]]@($bonemass, 'Bonko', $false, $true))
if ($first.Phase -cne 'First realm defeat' -or $first.Heading -cne 'Eikthyr slain' -or
    $start.Phase -cne 'Encounter started' -or $start.Heading -cne 'Eikthyr' -or
    $first.Color -eq $start.Color -or $opening.Phase -cne 'Encounter started again' -or
    !$first.GetType().GetProperty('BossDefeat', $flags).GetValue($first) -or
    $start.GetType().GetProperty('BossDefeat', $flags).GetValue($start)) {
    throw 'Eikthyr start and slain presentations are not distinct.'
}
$opening.GetType().GetProperty('Exchange', $flags).SetValue($opening, 'Hugin: Bring poison resistance if you can.')
$json = $payload.Invoke($null, [object[]]@('{"content":"original","username":"Munin"}', $opening, $true)) | ConvertFrom-Json
if ($json.embeds[0].title -notmatch 'Bonemass' -or $json.embeds[0].footer.text -cne 'Bonko' -or
    $json.embeds[0].description -notmatch 'poison resistance' -or $json.username -cne 'Munin') {
    throw 'The native card fallback lost the realm, boss, sender, or dialogue.'
}
$slain = $payload.Invoke($null, [object[]]@('{"content":"original","username":"Munin"}', $first, $true)) | ConvertFrom-Json
if ($slain.embeds[0].title -notmatch 'Eikthyr slain' -or $slain.embeds[0].color -ne $first.Color) {
    throw 'The native card fallback lost the slain title or defeat color.'
}

if ($PreviewDirectory) {
    [void][IO.Directory]::CreateDirectory($PreviewDirectory)
    $render = $assembly.GetType('LwcRavens.EventCardArt', $true).GetMethod('Render', $flags)
    $portraits = Join-Path $GamePath 'BepInEx\config\lwc-ravens\card-art'
    $pair = '**Hugin** · “What should they keep close?”', '**Munin** · “A way to help and a way to get out.”' -join [Environment]::NewLine
    $victory = '**Hugin** · “What belongs beside that entry?”', '**Munin** · “A little respect and a good deal of blank page.”' -join [Environment]::NewLine
    $startImage = $render.Invoke($null, [object[]]@($start, $art[$start.Image], [string]$portraits, [string]$pair))
    $defeatImage = $render.Invoke($null, [object[]]@($first, $art[$first.Image], [string]$portraits, [string]$victory))
    if ($startImage.Length -lt 1000 -or $defeatImage.Length -lt 1000 -or
        [Convert]::ToBase64String($startImage) -ceq [Convert]::ToBase64String($defeatImage)) {
        throw 'Eikthyr card images did not render as separate compositions.'
    }
    [IO.File]::WriteAllBytes((Join-Path $PreviewDirectory 'eikthyr-encounter.png'), $startImage)
    [IO.File]::WriteAllBytes((Join-Path $PreviewDirectory 'eikthyr-first-defeat.png'), $defeatImage)
}

Add-Type -TypeDefinition @'
public static class BossCardTestDestination
{
    public static int Count { get; private set; }
    public static void Dispatch(object route, string json) { Count++; }
}
'@
$current = $cards.GetField('Current', $flags)
$cards.GetField('dispatchReport', $flags).SetValue($null, [BossCardTestDestination].GetMethod('Dispatch'))
$queue = $cards.GetMethod('QueueCard', $flags)
$current.SetValue($null, $opening)
if ($queue.Invoke($null, [object[]]@('Other', '{"content":"original"}'))) {
    throw 'The boss card would allow a second text post.'
}
$obs = $assembly.GetType('LwcRavens.RavenObservation', $true)
$raid = $obs.GetConstructors()[0].Invoke([object[]]@(
    [DateTimeOffset]::UtcNow, 'EventStart', 'foresttrolls', 'The ground is shaking.', $null, $null, $null, $null))
$raidCard = $cards.GetMethod('For', $flags).Invoke($null, [object[]]@($raid, 'Bonko', $null))
$current.SetValue($null, $raidCard)
if (!$queue.Invoke($null, [object[]]@('Other', '{"content":"original"}')) -or [BossCardTestDestination]::Count -ne 2) {
    throw 'The additive raid-card behavior changed.'
}

$knowledgeType = $assembly.GetType('LwcRavens.RavenKnowledge', $true)
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('LWC-BossPlaybook-' + [guid]::NewGuid().ToString('N'))
$warn = [Action[string]]{ param($message) throw $message }
$knowledge = $knowledgeType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, $false, '', $warn))
try {
    $advice = $knowledge.FindBossPlaybook($repeat.Item1) -join ' '
    if ($advice -notmatch 'poison resistance' -or $advice -notmatch 'return portal' -or $advice -match 'fire arrows') {
        throw 'The playbook did not select the rally guide and Bonemass tactics.'
    }
    $death = $obs.GetConstructors()[0].Invoke([object[]]@(
        [DateTimeOffset]::UtcNow, 'PlayerDeath', 'Devin', 'Devin died.', $null, $null, $null, $null))
    if (($knowledge.FindBossPlaybook($death) -join ' ') -notmatch 'Recover the tombstone') {
        throw 'Death dialogue did not receive the recovery guide.'
    }
} finally { $knowledge.Dispose() }

'Eight boss activations, split alert/count flags, distinct Eikthyr phases, one-post boss delivery, additive raids, native fallback, and tactical lookups passed.'
