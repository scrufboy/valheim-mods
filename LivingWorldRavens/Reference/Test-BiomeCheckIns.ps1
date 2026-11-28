param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll
)

$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Join-Path $GamePath 'valheim_server_Data\Managed\Newtonsoft.Json.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic'
$chatterType = $assembly.GetType('LwcRavens.RavenChatter', $true)
$observationType = $assembly.GetType('LwcRavens.RavenObservation', $true)
$journalType = $assembly.GetType('LwcRavens.RavenJournal', $true)
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('LWC-BiomeCheckIn-' + [guid]::NewGuid().ToString('N'))
$warn = [Action[string]]{ param($message) throw $message }
$journal = $journalType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]15, [int]32, $warn))
$key = 'b' * 64
$otherKey = 'a' * 64
$now = [DateTimeOffset]::UtcNow

foreach ($biome in 'Meadows', 'Black Forest', 'Swamp', 'Mountains', 'Plains', 'Ocean', 'Mistlands', 'Ashlands', 'Deep North') {
    if ($journal.Discoveries.Sample($key, $biome) -ne 'None' -or
        $journal.Discoveries.Sample($key, $biome) -ne 'First' -or
        $journal.Discoveries.Sample($key, $biome) -ne 'None') { throw "Expected one confirmed first visit to $biome." }
}
$journal.Flush()
$reload = $journalType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, [long]15, [int]32, $warn))
if ($reload.Discoveries.Sample($key, 'Meadows') -ne 'None' -or $reload.Discoveries.Sample($key, 'Meadows') -ne 'None') {
    throw 'The spawn biome repeated after restart.'
}
if ($reload.Discoveries.Sample($key, 'Black Forest') -ne 'None' -or
    $reload.Discoveries.Sample($key, 'Meadows') -ne 'None' -or
    $reload.Discoveries.Sample($key, 'Black Forest') -ne 'None' -or
    $reload.Discoveries.Sample($key, 'Black Forest') -ne 'Return' -or
    $reload.Discoveries.Sample($key, 'Black Forest') -ne 'None') {
    throw 'A confirmed return or transient border sample was classified incorrectly.'
}

function New-Observation($time, [string]$route, [string]$fact, [string]$identity, [string]$biome = '') {
    $event = $observationType.GetConstructors()[0].Invoke([object[]]@(
        $time, $route, 'Devin', $fact, $null, $identity, $null, $null))
    if ($biome) { $event.Biome = $biome }
    return $event
}
$journal.Record((New-Observation $now.AddMinutes(-8) 'PlayerShout' 'The prior session shout.' $key))
$journal.Record((New-Observation $now.AddMinutes(-7) 'PlayerJoin' 'Devin arrived.' $key))
$journal.Record((New-Observation $now.AddMinutes(-5) 'PlayerBossReveal' 'Devin received a location for The Elder.' $key))
$journal.Record((New-Observation $now.AddMinutes(-4) 'PlayerPing' 'A same-name character marked the map.' $otherKey))
$journal.Record((New-Observation $now.AddMinutes(-2) 'PlayerBiomeReturn' 'Devin returned to Black Forest.' $key))
$snapshot = New-Observation $now 'PlayerBiomeCheckIn' 'Devin is in Black Forest.' $key 'Black Forest'
$fixtureState = @{ Snapshot = $snapshot }
$posts = [Collections.Generic.List[string]]::new()
$send = [Action[string]]{ param($report) $posts.Add($report) }
$readerType = $chatterType.GetMethod('Tick').GetParameters()[8].ParameterType
$observe = [Management.Automation.LanguagePrimitives]::ConvertTo({
    $results = [Array]::CreateInstance($observationType, 1)
    $results.SetValue($fixtureState.Snapshot, 0)
    return ,$results
}, $readerType)

Add-Type -TypeDefinition @'
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
public sealed class BiomeCheckInModel : HttpMessageHandler
{
    public readonly List<string> Requests = new List<string>();
    private readonly List<TaskCompletionSource<HttpResponseMessage>> pending =
        new List<TaskCompletionSource<HttpResponseMessage>>();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Requests.Add(request.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.Add(response);
        token.Register(() => response.TrySetCanceled());
        return response.Task;
    }
    public void Complete(int index, string json)
    {
        pending[index].SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
    }
}
'@
$model = [BiomeCheckInModel]::new()
$chatter = $chatterType.GetConstructors()[0].Invoke([object[]]@(
    [uri]'http://localhost/api/chat', 'fixture', [int]45, '', $warn, $send))
$banterType = $assembly.GetType('LwcRavens.RavenBanterBank', $true)
$banter = $banterType.GetConstructors()[0].Invoke([object[]]@([string]$fixture, $warn))
$chatterType.GetProperty('Banter', $flags).SetValue($chatter, $banter)
$client = $chatterType.GetField('client', $flags)
$client.GetValue($chatter).Dispose()
$client.SetValue($chatter, [Net.Http.HttpClient]::new($model))
$chatterType.GetField('nextFarewell', $flags).SetValue($chatter, [float]::PositiveInfinity)
function Tick-Fixture([float]$time, [bool]$raid = $false) {
    $chatter.Tick('Bonko', 1, $null, 'daylight', $raid, $time, $journal, $null, $observe)
}
function Complete-Reply([int]$index, [string]$hugin, [string]$munin) {
    $request = $model.Requests[$index] | ConvertFrom-Json
    $speaker = $request.format.properties.speaker.enum[0]
    $reply = @{ speaker = $speaker; hugin = $hugin; munin = $munin; hugin_style = 'plain'; munin_style = 'plain' } |
        ConvertTo-Json -Compress
    $model.Complete($index, (@{ message = @{ content = $reply } } | ConvertTo-Json -Compress))
}
try {
    Tick-Fixture 0
    Tick-Fixture 1499
    if ($model.Requests.Count -ne 0) { throw 'The occupied quiet window fired too early.' }
    Tick-Fixture 2100
    if ($model.Requests.Count -ne 1) { throw 'The first eligible check-in was not generated.' }
    $request = $model.Requests[0] | ConvertFrom-Json
    $brief = $request.messages[1].content | ConvertFrom-Json
    if ($brief.event_type -cne 'PlayerBiomeCheckIn' -or $brief.biome -cne 'Black Forest' -or
        $brief.character_name -cne 'Devin' -or $brief.earlier_observations.Count -ne 2 -or
        !$brief.paired_writing_example.hugin -or !$brief.paired_writing_example.munin -or
        $brief.route_meaning -notmatch 'currently in the named biome' -or
        $brief.earlier_observations[0].Fact -cne 'Devin returned to Black Forest.' -or
        $brief.earlier_observations[1].Fact -cne 'Devin received a location for The Elder.') {
        throw 'The check-in brief mixed peers, sessions, or biome context.'
    }
    $requested = $request.format.properties.speaker.enum[0]
    Complete-Reply 0 'Devin is currently building a new hall.' 'Devin is currently building a new hall.'
    foreach ($attempt in 1..30) {
        Tick-Fixture 2101
        if ($model.Requests.Count -eq 2) { break }
        Start-Sleep -Milliseconds 10
    }
    if ($model.Requests.Count -ne 2) { throw 'An invalid reply did not trigger a retry.' }
    $retry = $model.Requests[1] | ConvertFrom-Json
    if ($retry.format.properties.speaker.enum[0] -cne $requested -or
        $retry.messages[0].content -notmatch 'Reason to revise:') {
        throw 'The retry dropped a requested voice or its reason.'
    }
    Complete-Reply 1 'Is the Elder worth another look?' 'Give the bark a chance to answer.'
    foreach ($attempt in 1..30) {
        Tick-Fixture 2101
        if ($posts.Count) { break }
        Start-Sleep -Milliseconds 10
    }
    if ($posts.Count -ne 1 -or $posts[0] -notmatch 'From the realm of Bonko' -or
        $posts[0] -notmatch '\*\*Devin\*\* is in \*\*Black Forest\*\*') {
        throw 'The current biome and name were not published once with the dialogue.'
    }
    Tick-Fixture 3599
    if ($model.Requests.Count -ne 2) { throw 'The same character was selected during their 25-minute cooldown.' }
    Tick-Fixture 4200
    if ($model.Requests.Count -ne 3) { throw 'A later check-in could not be generated.' }
    $fixtureState.Snapshot = New-Observation $now 'PlayerBiomeCheckIn' 'Devin is in Swamp.' $key 'Swamp'
    Complete-Reply 2 'What would a raven find here?' 'Something less damp if we left now.'
    foreach ($attempt in 1..30) {
        Tick-Fixture 4201
        Start-Sleep -Milliseconds 10
    }
    if ($posts.Count -ne 1) { throw 'Stale biome dialogue was posted after the player moved.' }
    Tick-Fixture 4220 $true
    Tick-Fixture 6500 $true
    if ($model.Requests.Count -ne 3) { throw 'A check-in competed with an active raid.' }
} finally {
    $chatter.Dispose()
}

$format = $chatterType.GetMethod('FormatExchange', $flags)
$unsupported = [Newtonsoft.Json.Linq.JObject]::Parse('{"speaker":"Hugin","hugin":"Devin is currently building a new hall."}')
if ($format.Invoke($null, [object[]]@($unsupported, 'PlayerBiomeCheckIn', 'Devin', '', $false, [int]1))) {
    throw 'An inferred present action slipped into check-in dialogue.'
}
'Biome replay: all nine tracked biomes, including the starting biome, report once per character and survive restart.'
'Check-in replay: current biome and recent same-session context, delayed scheduling, per-character cooldown, stale reply suppression, and raid priority passed.'
