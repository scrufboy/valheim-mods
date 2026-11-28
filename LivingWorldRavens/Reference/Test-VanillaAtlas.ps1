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
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic'
$equipment = $assembly.GetType('LwcRavens.VanillaEquipment', $true)
$creatures = $assembly.GetType('LwcRavens.VanillaBestiary', $true)
$manifest = [IO.File]::ReadAllLines((Join-Path $GamePath 'valheim_server_Data\StreamingAssets\SoftRef\manifest_extended'))
$equipmentNames = $equipment.GetMethod('EquipmentAssets', $flags).Invoke($null, [object[]]@(,$manifest))
$creatureNames = $creatures.GetMethod('CharacterAssets', $flags).Invoke($null, [object[]]@(,$manifest))
foreach ($name in 'Club', 'SwordIron', 'ArmorLeatherChest', 'HelmetLeather', 'ShieldWood', 'ArrowWood', 'FishingRod') {
    if (!$equipmentNames.Contains($name)) { throw "Installed manifest did not include $name." }
}
foreach ($name in 'Abomination', 'Eikthyr', 'Fish1', 'Leviathan') {
    if (!$creatureNames.Contains($name)) { throw "Installed manifest did not include the creature $name." }
}

$classify = $equipment.GetMethod('CategoryOf', $flags)
$itemType = [ItemDrop+ItemData+ItemType]
foreach ($entry in @{ OneHandedWeapon='weapon'; Chest='armor'; Shield='shield'; Ammo='ammunition';
        Utility='accessory'; Torch='light'; Tool='tool' }.GetEnumerator()) {
    if ($classify.Invoke($null, [object[]]@([Enum]::Parse($itemType, $entry.Key))) -cne $entry.Value) {
        throw "Equipment category did not match $($entry.Key)."
    }
}
if ($classify.Invoke($null, [object[]]@($itemType::Trophy))) { throw 'A trophy entered the gear atlas.' }

$weapon = [HitData+DamageTypes]::new()
$weapon.m_blunt = [float]12
$weapon.m_nonPlayer = [float]4
$weapon.m_frost = [float]::PositiveInfinity
$types = $equipment.GetMethod('Damage', $flags).Invoke($null, [object[]]@($weapon))
if ($types.Count -ne 2 -or $types['blunt'] -ne 12 -or $types['non-player'] -ne 4) {
    throw 'The damage export lost a registered positive type or kept a zero/invalid value.'
}

$fixture = [IO.Directory]::CreateTempSubdirectory('LWC-GearAtlas-').FullName
$warn = [Action[string]]{ param($message) throw $message }
$game = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'assembly_valheim.dll'))
$gameVersion = $game.GetType('Version', $true).GetMethod('GetVersionString', [type[]]@([bool])).Invoke($null, [object[]]@($false))
@{ valheimVersion=$gameVersion; items=@(
    @{ prefab='Club'; name='Club'; category='weapon'; baseDamage=@{ blunt=12 } },
    @{ prefab='ArmorLeatherChest'; name='Leather tunic'; category='armor'; baseArmor=2; damageModifiers=@('Frost Resistant') },
    @{ prefab='SameNameA'; name='Ambiguous gear'; category='armor'; baseArmor=1 },
    @{ prefab='SameNameB'; name='Ambiguous gear'; category='armor'; baseArmor=2 }
)} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $fixture 'vanilla-equipment.json') -Encoding utf8
$read = $equipment.GetMethod('Read', $flags)
$catalog = $read.Invoke($null, [object[]]@([string]$fixture, [string]$gameVersion, $warn))
$wrong = $read.Invoke($null, [object[]]@([string]$fixture, 'older-version', $warn))
if (!$catalog.ContainsKey('club') -or $catalog['Leather tunic'] -notmatch 'base armor 2' -or
    $catalog.ContainsKey('Ambiguous gear') -or $wrong.Count -ne 0) {
    throw 'Local equipment retrieval lost the grounded facts or accepted stale/ambiguous gear.'
}
@(
    @{ prefab='Eikthyr'; name='Eikthyr'; valheimVersion=$gameVersion; faction='ForestMonsters'; boss=$true; baseHealth=500 },
    @{ prefab='Fish1'; name='Perch'; valheimVersion=$gameVersion; ai='Fish' },
    @{ prefab='Leviathan'; name='Leviathan'; valheimVersion=$gameVersion; ai='Leviathan' }
) | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $fixture 'vanilla-creatures.json') -Encoding utf8
$knowledge = $assembly.GetType('LwcRavens.RavenKnowledge', $true).GetConstructors()[0].Invoke(
    [object[]]@([string]$fixture, $false, '', $warn))
try {
    $observation = $assembly.GetType('LwcRavens.RavenObservation', $true).GetConstructors()[0].Invoke(
        [object[]]@([DateTimeOffset]::UtcNow, 'PlayerEquipmentChanged', 'Floki', 'Floki changed visible equipment.',
            [string[]]@('Club','Leather tunic'), $null, [string[]]@('Right hand: Club','Chest: Leather tunic'), $null))
    $facts = $knowledge.FindMechanics($observation) -join ' '
    if ($facts -notmatch 'blunt' -or $facts -notmatch 'base armor 2' -or
        $knowledge.FindLore('Eikthyr') -notmatch 'Prefab base health: 500' -or
        $knowledge.FindLore('Perch') -notmatch 'component Fish' -or
        $knowledge.FindLore('Leviathan') -notmatch 'component Leviathan') {
        throw 'Ollama lookup did not receive the versioned equipment and creature facts.'
    }
} finally {
    $knowledge.Dispose()
}

'Installed manifest keys, gear classification, typed damage, version/ambiguity checks, and Ollama equipment/aquatic context passed.'
