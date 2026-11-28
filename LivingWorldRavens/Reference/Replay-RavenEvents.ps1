<#
.SYNOPSIS
Replays authored Raven events into a local HTML gallery and Discord JSON fixtures.
.DESCRIPTION
Loads a staged Raven DLL and reads the Valheim dependencies and card art. The game, Ollama,
and Discord stay offline for this preview. The generated index, images, and payloads live
in a new output folder. Supply -Shuffle and a different -Seed to vary the fixture order.
.EXAMPLE
& .\Replay-RavenEvents.ps1 -GamePath 'C:\ValheimDedicatedServer' -RavenDll 'C:\staging\LwcRavens.dll'
#>
param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll,
    [string]$OutputDirectory = [IO.Path]::Combine([IO.Path]::GetTempPath(), ('Raven-Replay-' + [guid]::NewGuid().ToString('N'))),
    [string]$PortraitDirectory,
    [int]$Seed = 19,
    [switch]$Shuffle
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
if ($output.Equals($game, [StringComparison]::OrdinalIgnoreCase) -or
    $output.StartsWith($game.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose a preview output folder outside the game directory.'
}
if (Test-Path -LiteralPath $output) {
    throw 'Choose a new output folder so each replay has its own files.'
}
$defaultPortraits = Join-Path $game 'BepInEx\config\lwc-ravens\card-art'
if (!$PortraitDirectory) { $PortraitDirectory = $defaultPortraits }

$managed = Join-Path $game 'valheim_server_Data\Managed'
foreach ($name in 'UnityEngine.CoreModule.dll', 'assembly_utils.dll', 'assembly_valheim.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $managed $name))
}
[void][Reflection.Assembly]::LoadFrom((Join-Path $game 'BepInEx\core\0Harmony.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic'
$cardType = $assembly.GetType('LwcRavens.RaidCards', $true)
$renderer = $assembly.GetType('LwcRavens.EventCardArt', $true).GetMethod('Render', $flags)
$buildPayload = $cardType.GetMethod('BuildPayload', $flags)
$createRaid = $cardType.GetMethod('For', $flags)
$createBoss = $cardType.GetMethod('ForBoss', $flags)
$createDeath = $cardType.GetMethod('ForDeath', $flags)
$format = $assembly.GetType('LwcRavens.RavenChatter', $true).GetMethod('FormatExchange', $flags)
$observation = $assembly.GetType('LwcRavens.RavenObservation', $true).GetConstructors()[0]
$bosses = $assembly.GetType('LwcRavens.RavenBossSignals', $true).GetField('Bosses', $flags).GetValue($null)
$eikthyr = ($bosses | Where-Object Prefab -eq 'Eikthyr').PSObject.BaseObject
if (!$eikthyr) { throw 'The staged assembly does not define Eikthyr.' }
$bankStream = $assembly.GetManifestResourceStream('LwcRavens.Reference.RavenBanterBank.json')
if (!$bankStream) { throw 'Use a staged Ravens build with the embedded dialogue bank.' }
$reader = [IO.StreamReader]::new($bankStream)
try { $bank = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
$routeBank = @{}
foreach ($category in $bank.categories) {
    foreach ($route in $category.routes) { $routeBank[$route] = $category }
}

$assets = Join-Path $output 'assets'
$payloadRoot = Join-Path $output 'payloads'
[void][IO.Directory]::CreateDirectory($assets)
[void][IO.Directory]::CreateDirectory($payloadRoot)
$artwork = $cardType.GetField('Artwork', $flags).GetValue($null)
$prefix = 'LwcRavens.RaidCards.'
foreach ($resource in $assembly.GetManifestResourceNames()) {
    if (!$resource.StartsWith($prefix + 'lwc-raid-') -or !$resource.EndsWith('.png')) { continue }
    $icon = $resource.Substring($prefix.Length)
    $stream = $assembly.GetManifestResourceStream($resource)
    $buffer = [IO.MemoryStream]::new()
    try { $stream.CopyTo($buffer); $artwork[$icon] = $buffer.ToArray() }
    finally { $stream.Dispose(); $buffer.Dispose() }
}

$portraitNames = @(
    'hugin_warning.png', 'hugin_alarmed.png', 'hugin_watchful.png', 'hugin_thoughtful.png',
    'munin_smirking_2.png', 'munin_grim.png', 'munin_solemn_3.png'
)
foreach ($name in $portraitNames + 'lwc-raid-tombstone.png') {
    $file = Join-Path $PortraitDirectory $name
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { $file = Join-Path $defaultPortraits $name }
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
    $size = (Get-Item -LiteralPath $file).Length
    if ($size -le 0 -or $size -gt 4MB) { continue }
    if ($name -eq 'lwc-raid-tombstone.png') { $artwork[$name] = [IO.File]::ReadAllBytes($file) }
    else { Copy-Item -LiteralPath $file -Destination (Join-Path $assets $name) }
}
foreach ($direction in 'left', 'right') {
    $folder = Join-Path $PortraitDirectory "emotes\$direction"
    if (!(Test-Path -LiteralPath $folder -PathType Container)) { continue }
    $destination = Join-Path $assets "emotes\$direction"
    [void][IO.Directory]::CreateDirectory($destination)
    foreach ($file in Get-ChildItem -LiteralPath $folder -File -Filter '*.png') {
        if ($file.Name -match '^(hugin|munin)_[a-z0-9_]+\.png$' -and $file.Length -gt 0 -and $file.Length -le 2MB) {
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $destination $file.Name)
        }
    }
}

$realm = 'Bonko · Replay'
$cases = @(
    @{ route='ServerStart'; subject=''; kind='text'; fact='The realm has loaded.' },
    @{ route='PlayerFirstJoin'; subject='Sigrid'; kind='text'; fact='Sigrid arrived for the first time in this realm.' },
    @{ route='PlayerPortalTravel'; subject='Sigrid'; kind='text'; fact='Sigrid used the Harbor portal.' },
    @{ route='BossEncounterStart'; subject='Eikthyr'; kind='boss-start'; fact='The fight with Eikthyr has begun.' },
    @{ route='BossFirstDefeat'; subject='Eikthyr'; kind='boss-defeat'; fact="The realm recorded Eikthyr's first defeat." },
    @{ route='EventStart'; subject='foresttrolls'; kind='raid'; fact='The ground is shaking.' },
    @{ route='EventPaused'; subject='foresttrolls'; kind='raid'; fact='The raid timer has paused.' },
    @{ route='EventResumed'; subject='foresttrolls'; kind='raid'; fact='The raid timer has resumed.' },
    @{ route='EventStop'; subject='foresttrolls'; kind='raid'; fact='The shaking begins to fade.' },
    @{ route='PlayerDeath'; subject='Sigrid'; kind='death'; fact='Sigrid fell.' },
    @{ route='RealmSleepStart'; subject=''; kind='text'; fact='The realm began to skip the night.' },
    @{ route='NewDayNumber'; subject=''; kind='text'; fact='Day 24 began in the realm.' },
    @{ route='PlayerBiomeCheckIn'; subject='Sigrid'; kind='text'; fact='Sigrid was last seen in the Meadows with a hammer equipped.' }
)
$rng = [Random]::new($Seed)
if ($Shuffle) { $cases = @($cases | Sort-Object { $rng.Next() }) }

function Escape-Html([string]$value) { [Net.WebUtility]::HtmlEncode($value) }
function Write-Text([string]$path, [string]$value) { [IO.File]::WriteAllText($path, $value, [Text.UTF8Encoding]::new($false)) }

$page = [Text.StringBuilder]::new()
[void]$page.AppendLine(@'
<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Ravens event replay</title>
<style>
body{margin:0;background:#17191d;color:#f3f2f1;font:16px/1.55 system-ui,sans-serif}
main{width:min(880px,calc(100% - 36px));margin:32px auto 60px}
h1,h2{line-height:1.12}h1{font-size:2.4rem;margin-bottom:6px}
article{margin:18px 0;padding:20px;border-left:5px solid var(--tone);border-radius:10px;background:#22252a}
header{display:flex;gap:18px;align-items:center;justify-content:space-between}h2{margin:4px 0 10px;font-size:1.38rem}
header img{width:94px;max-height:88px;object-fit:contain}.intro,.note,.meta{color:#bdc2cd}
.meta{font-weight:650;margin:0}.pair{display:grid;gap:10px;margin:13px 0}.line{display:flex;gap:10px;align-items:center}
.line img{width:50px;height:50px;object-fit:contain}.quote{background:#26333c;border-radius:12px;padding:8px 13px;margin:0}
.quote strong{color:#a9e0ea;display:block}.munin{flex-direction:row-reverse;text-align:right}
.munin .quote{background:#342b3e}.munin .quote strong{color:#e1cbfb}.panel{width:100%;max-width:100%;border-radius:7px}
a{color:#a9e0ea}summary{cursor:pointer}small{display:block;color:#bdc2cd;margin-top:4px}
</style></head><body><main>
<h1>Ravens event replay</h1>
<p class="intro">Offline fixtures using the staged formatter and card builders. The dialogue comes from the authored bank. Each payload can be inspected locally.</p>
'@)
$rendered = 0
$renderWarning = ''
$results = [Collections.Generic.List[object]]::new()
for ($index = 0; $index -lt $cases.Count; $index++) {
    $event = $cases[$index]
    $category = $routeBank[$event.route]
    if (!$category) { throw "No authored fixture lines for $($event.route)." }
    $options = @($category.exchanges)
    $exchange = $null
    $first = $rng.Next($options.Count)
    $reactions = switch ($event.route) {
        'BossEncounterStart' { @('swords', 'shield') }
        'BossFirstDefeat' { @('cheer', 'relief') }
        'EventStart' { @('alarm', 'shield') }
        'EventPaused' { @('eyes', 'thought') }
        'EventResumed' { @('shield', 'swords') }
        'EventStop' { @('relief', 'scroll') }
        'PlayerDeath' { @('thought', 'candle') }
        'PlayerFirstJoin' { @('wave', 'hearth') }
        'PlayerPortalTravel' { @('spark', 'smirk') }
        'RealmSleepStart' { @('sleep', 'moon') }
        'NewDayNumber' { @('sunrise', 'scroll') }
        default { @('compass', 'smirk') }
    }
    for ($offset = 0; $offset -lt $options.Count; $offset++) {
        $pair = $options[($first + $offset) % $options.Count]
        $speakerPayload = [Newtonsoft.Json.Linq.JObject]::Parse((@{
            speaker='Both'; hugin=$pair.hugin; munin=$pair.munin; hugin_emoji=$reactions[0]; munin_emoji=$reactions[1];
            hugin_style='plain'; munin_style='italic'
        } | ConvertTo-Json -Compress))
        $exchange = $format.Invoke($null, [object[]]@($speakerPayload, $event.route, $event.subject, $event.fact, $false, [int]1))
        if ($exchange) { break }
    }
    if (!$exchange) { throw "Every authored pair failed formatter review for $($event.route)." }
    $obs = $observation.Invoke([object[]]@([datetimeoffset]::UtcNow, $event.route, $event.subject,
        $event.fact, $null, $null, $null, $null))
    $card = switch ($event.kind) {
        'raid' { $createRaid.Invoke($null, [object[]]@($obs, $realm, $null)) }
        'boss-start' { $createBoss.Invoke($null, [object[]]@($eikthyr, $realm, $false, $false)) }
        'boss-defeat' { $createBoss.Invoke($null, [object[]]@($eikthyr, $realm, $true, $false)) }
        'death' { $createDeath.Invoke($null, [object[]]@($obs, $realm)) }
        default { $null }
    }
    $stub = @{ content=$event.fact; username='Munin Replay'; allowed_mentions=@{ parse=@() } } | ConvertTo-Json -Compress
    $name = '{0:D2}-{1}' -f ($index + 1), $event.route
    $img = ''
    $panel = ''
    $label = $event.fact
    $phase = $event.route
    $color = '#527685'
    if ($card) {
        $label = $card.Heading
        $phase = $card.Phase
        $color = '#{0:X6}' -f $card.Color
        $card.GetType().GetProperty('Exchange', $flags).SetValue($card, $exchange)
        if ($card.Image -and $artwork.ContainsKey($card.Image)) {
            $img = $card.Image
            [IO.File]::WriteAllBytes((Join-Path $assets $img), $artwork[$img])
            if (!$renderWarning -and (Test-Path -LiteralPath (Join-Path $assets 'hugin_warning.png'))) {
                try {
                    $png = $renderer.Invoke($null, [object[]]@($card.PSObject.BaseObject, $artwork[$img], $assets.PSObject.BaseObject, $exchange))
                    if ($png) {
                        $panel = $name + '.png'
                        [IO.File]::WriteAllBytes((Join-Path $assets $panel), $png)
                        $card.GetType().GetProperty('PanelFile', $flags).SetValue($card, $panel)
                        $rendered++
                    }
                }
                catch { $renderWarning = $_.Exception.GetBaseException().Message }
            }
        }
    }
    $json = if ($card) { $buildPayload.Invoke($null, [object[]]@($stub.PSObject.BaseObject, $card.PSObject.BaseObject, $false)) }
            else { @{ content=($event.fact + "`n`n" + $exchange); allowed_mentions=@{ parse=@() } } | ConvertTo-Json -Compress }
    Write-Text (Join-Path $payloadRoot ($name + '.json')) (($json | ConvertFrom-Json) | ConvertTo-Json -Depth 12)
    $display = if ($img) { '<img alt="" src="assets/' + (Escape-Html $img) + '">' } else { '' }
    [void]$page.AppendLine("<article style=`"--tone:$color`"><header><div><p class=`"meta`">$(Escape-Html $phase)</p><h2>$(Escape-Html $label)</h2></div>$display</header>")
    if ($panel) {
        [void]$page.AppendLine("<img class=`"panel`" src=`"assets/$panel`" alt=`"$(Escape-Html ($label + ' · ' + $exchange))`">")
    } else {
        $portraits = @{
            Hugin = if ($event.kind -eq 'death') { 'hugin_thoughtful.png' } else { 'hugin_warning.png' }
            Munin = if ($event.kind -eq 'death') { 'munin_solemn_3.png' } else { 'munin_smirking_2.png' }
        }
        [void]$page.AppendLine('<div class="pair">')
        foreach ($speaker in 'Hugin', 'Munin') {
            $portrait = $portraits[$speaker]
            $imgTag = if (Test-Path -LiteralPath (Join-Path $assets $portrait)) { "<img src=`"assets/$portrait`" alt=`"`">" } else { '' }
            $class = if ($speaker -eq 'Munin') { 'line munin' } else { 'line' }
            $line = if ($speaker -eq 'Hugin') { $pair.hugin } else { $pair.munin }
            [void]$page.AppendLine("<div class=`"$class`">$imgTag<p class=`"quote`"><strong>$speaker</strong>$(Escape-Html $line)</p></div>")
        }
        [void]$page.AppendLine('</div>')
    }
    [void]$page.AppendLine("<small>$(Escape-Html $event.route) · $(Escape-Html $pair.id) · <a href=`"payloads/$name.json`">Payload</a></small><details><summary>Observed facts</summary><p>$(Escape-Html $category.proves) $(Escape-Html $category.boundary)</p></details></article>")
    $results.Add([pscustomobject]@{ route=$event.route; example=$pair.id; phase=$phase; card=[bool]$card; png=[bool]$panel })
}
if ($renderWarning) {
    [void]$page.AppendLine("<p class=`"note`">The local image renderer could not run here. The gallery displays the native card fields and dialogue. $(Escape-Html $renderWarning)</p>")
}
[void]$page.AppendLine('</main></body></html>')
Write-Text (Join-Path $output 'index.html') $page.ToString()
Write-Text (Join-Path $output 'events.json') ($results | ConvertTo-Json -Depth 6)
Write-Output "Replayed $($results.Count) events locally. Rendered $rendered production PNGs."
Write-Output (Join-Path $output 'index.html')
