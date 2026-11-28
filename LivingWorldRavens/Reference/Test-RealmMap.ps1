param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'valheim_server_Data\Managed'
foreach ($name in 'UnityEngine.CoreModule.dll', 'assembly_utils.dll', 'assembly_valheim.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $managed $name))
}
[void][Reflection.Assembly]::LoadFrom((Join-Path $GamePath 'BepInEx\core\0Harmony.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$mapType = $assembly.GetType('LwcRavens.RavenRealmMap', $true)
$journalType = $assembly.GetType('LwcRavens.RavenJournal', $true)
$observationType = $assembly.GetType('LwcRavens.RavenObservation', $true)
$static = [Reflection.BindingFlags]'Static, NonPublic'
$private = [Reflection.BindingFlags]'Instance, NonPublic'
$parse = $mapType.GetMethod('ReadPins', $static)

function New-MapData([int]$version, [string[]]$labels) {
    $data = [IO.MemoryStream]::new()
    $gzip = [IO.Compression.GZipStream]::new($data, [IO.Compression.CompressionLevel]::Fastest, $true)
    $writer = [IO.BinaryWriter]::new($gzip)
    try {
        $writer.Write($version)
        $writer.Write([int]4)
        $writer.Write([byte[]]@(1, 0, 1, 0))
        $writer.Write([int]$labels.Count)
        for ($index = 0; $index -lt $labels.Count; $index++) {
            $writer.Write([long]19574633)
            $writer.Write([string]$labels[$index])
            $writer.Write([float](8765 + $index))
            $writer.Write([float]456)
            $writer.Write([float]1234)
            $writer.Write([int]1)
            $writer.Write($false)
            if ($version -ge 3) { $writer.Write('PrivateAccountId') }
        }
    }
    finally { $writer.Dispose() }
    return ,$data.ToArray()
}

$marker = 'Gate near spawn'
$existing = $parse.Invoke($null, [object[]]@(,(New-MapData 2 @($marker))))
$changed = $parse.Invoke($null, [object[]]@(,(New-MapData 3 @($marker, 'Mine'))))
if ($existing.Count -ne 1 -or $changed.Count -ne 2 -or @($changed | Where-Object Name -ceq $marker).Count -ne 1) {
    throw 'The Valheim shared pin snapshots were not decoded correctly.'
}
try {
    $null = $parse.Invoke($null, [object[]]@(,(New-MapData 4 @($marker))))
    throw 'Unsupported map format was accepted.'
}
catch {
    if ($_.Exception.GetBaseException() -isnot [IO.InvalidDataException]) { throw }
}

$fixture = Join-Path $env:TEMP ('LWC-Map-' + [Guid]::NewGuid().ToString('N'))
$warn = [Action[string]]{ param($message) throw $message }
$map = $mapType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]82, $warn))
$journal = $journalType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]82, 32, $warn))
$posts = [Collections.Generic.List[string]]::new()
$send = [Action[string]]{ param($text) $posts.Add($text) }
$accept = $mapType.GetMethod('Accept', $private)
$changeType = $accept.GetParameters()[0].ParameterType
$tableId = [ZDOID]::new([long]8, [uint32]3)
$baseline = [Activator]::CreateInstance($changeType, [object[]]@($tableId, $existing, $existing, $false))
$accept.Invoke($map, [object[]]@($baseline, 'Bonko', [float]0, $journal, $send))
if ($posts.Count -ne 0) { throw 'The retro scan announced pins already on the table.' }
$update = [Activator]::CreateInstance($changeType, [object[]]@($tableId, $existing, $changed, $true))
$accept.Invoke($map, [object[]]@($update, 'Bonko', [float]3, $journal, $send))
$accept.Invoke($map, [object[]]@($update, 'Bonko', [float]7, $journal, $send))
if ($posts.Count -ne 1 -or $posts[0] -notmatch 'Markers added: 1' -or $posts[0].Contains('Mine')) {
    throw 'Shared map changes, name privacy, or the Discord cooldown failed.'
}
$mapType.GetMethod('Flush', $private).Invoke($map, [object[]]@('Bonko'))
$index = Get-Content -LiteralPath (Join-Path $fixture '0000000000000052.map.json') -Raw
$journal.Flush()
$history = Get-Content -LiteralPath (Join-Path $fixture '0000000000000052.json') -Raw
if ($index -notmatch 'Gate near spawn' -or $index -notmatch 'Mine' -or $history -notmatch 'Mine' -or
    ($index + $history) -match '8765|1234|19574633|PrivateAccountId') {
    throw 'Realm storage missed a label or disclosed coordinate or author data.'
}
$probe = $observationType.GetConstructors()[0].Invoke([object[]]@(
    [DateTimeOffset]::UtcNow, 'PlayerPortalTravel', 'Floki', 'Portal travel.', $null, 'player', $null, $null))
$probe.PortalTag = 'Mine'
if ($map.FindLabels($probe) -cnotcontains 'Shared map pin label: Mine') {
    throw 'A matching portal trip could not look up the shared pin label.'
}
'Cartography replay passed. Existing labels loaded silently, shared updates were journaled and throttled, and no coordinates or account IDs were published.'
