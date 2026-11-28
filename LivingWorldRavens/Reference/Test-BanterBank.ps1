param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll
)

$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Join-Path $GamePath 'valheim_server_Data\Managed\Newtonsoft.Json.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$type = $assembly.GetType('LwcRavens.RavenBanterBank', $true)
$stream = $assembly.GetManifestResourceStream('LwcRavens.Reference.RavenBanterBank.json')
$reader = [IO.StreamReader]::new($stream)
try { $data = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
$root = [IO.Directory]::CreateTempSubdirectory('LWC-BanterBank-').FullName
$warnings = [Collections.Generic.List[string]]::new()
$warn = [Action[string]]{ param($message) $warnings.Add($message) }
$bank = $type.GetConstructors()[0].Invoke([object[]]@($root, $warn))
$routeCount = @($data.categories.routes | Sort-Object -Unique).Count
if ($data.categories.Count -ne 31 -or $routeCount -ne 36) { throw 'Unexpected banter coverage.' }
$count = 0
foreach ($category in $data.categories) {
    $total = $category.exchanges.Count
    if ($total -lt 50) { throw "Incomplete authored coverage: $($category.key)" }
    foreach ($route in $category.routes) {
        $last = $null
        foreach ($cycle in 1..3) {
            $used = [Collections.Generic.HashSet[string]]::new()
            foreach ($slot in 1..$total) {
                $choice = $bank.Select($route, $null)
                if (!$choice.Proves -or !$choice.Boundary -or $choice.Example.Id -ceq $last -or
                    !$used.Add($choice.Example.Id)) {
                    throw "Unusable or repeated pair for $route."
                }
                $last = $choice.Example.Id
            }
            if ($used.Count -ne $total) { throw "Some exchanges are missing for $route." }
        }
    }
    $count += $category.exchanges.Count
}
$stable = $bank.Select('PlayerBiomeCheckIn', 'PlayerEquipmentChanged')
$other = $bank.Select('PlayerBiomeCheckIn', 'PlayerKillCredit')
if ($stable.Example.Id -notlike 'equipment-*' -or $other.Example.Id -notlike 'kill-credit-*' -or
    $other.Proves -notmatch 'currently in the named biome') {
    throw 'Context selection mixed distinct player activities or changed the confirmed event.'
}
if ($bank.Select('UnregisteredRoute', $null)) { throw 'An unknown event received an unrelated category.' }

$feedbackPath = Join-Path $root 'raven-dialogue-feedback.json'
$feedback = @{
    version = 1
    entries = @(
        @{ id='feedback-portal-rewrite'; route='PlayerPortalTravel'; decision='rewrite'; exampleId='portal-travel-01'
           hugin='How much of a walk did that save?'; munin='Save the answer for somebody carrying the stone.'
           guidance='A portal tag gives the spell a name. Ask before assigning a destination.' },
        @{ id='feedback-portal-retire'; route='PlayerPortalTravel'; decision='retire'; exampleId='portal-travel-02' },
        @{ id='feedback-death-rewrite'; route='PlayerDeath'; decision='rewrite'; exampleId='death-01'
           hugin='Make the next trip a little easier.'; munin='Start by asking who can make it with you.' },
        @{ id='feedback-death-retire'; route='PlayerDeath'; decision='retire'; exampleId='death-02' }
    )
}
$feedback | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $feedbackPath -Encoding utf8
$bank = $type.GetConstructors()[0].Invoke([object[]]@($root, $warn))
$portalTotal = ($data.categories | Where-Object key -ceq 'portal-travel').exchanges.Count
$choices = @(1..$portalTotal | ForEach-Object { $bank.Select('PlayerPortalTravel', $null) })
if ($choices.Example.Id -notcontains 'feedback-portal-rewrite' -or
    $choices.Example.Id -contains 'portal-travel-01' -or $choices.Example.Id -contains 'portal-travel-02' -or
    $choices[0].Feedback[0] -notlike 'A portal tag*') {
    throw 'Reviewed, superseded or retired language was handled incorrectly.'
}
$deathTotal = ($data.categories | Where-Object key -ceq 'death').exchanges.Count
$choices = @(1..$deathTotal | ForEach-Object { $bank.Select('PlayerFirstDeath', $null) })
if ($choices.Example.Id -notcontains 'feedback-death-rewrite' -or
    $choices.Example.Id -contains 'death-01' -or $choices.Example.Id -contains 'death-02') {
    throw 'A corrected pair returned through a route that shares the same authored bank.'
}
Set-Content -LiteralPath $feedbackPath -Value '{"version":2,"entries":[]}'
$type.GetField('nextFeedbackRead', [Reflection.BindingFlags]'Instance,NonPublic').SetValue($bank, [datetime]::MinValue)
$lastGood = $bank.Select('PlayerPortalTravel', $null)
if ($warnings.Count -ne 1 -or $lastGood.Feedback.Count -ne 1) { throw 'An invalid edit removed valid feedback.' }

$chatter = $assembly.GetType('LwcRavens.RavenChatter', $true)
$reviewLine = $chatter.GetMethod('ReviewExchange', [Reflection.BindingFlags]'Static,NonPublic')
$candidate = [Newtonsoft.Json.Linq.JObject]::Parse('{"speaker":"Both","hugin":"The realm has loaded. Which road gets first claim on our feet?","munin":"The one you marked on the map, if you can find it."}')
$report = 'The realm has loaded.'
$arguments = [object[]]@($candidate, 'ServerStart', '', $report, $false, [int]0, $null, $report)
$cleaned = $reviewLine.Invoke($null, $arguments)
if ($cleaned -match 'realm has loaded' -or $cleaned -notmatch 'Which road gets first claim' -or $cleaned -notmatch 'Munin') {
    throw 'A copied heading was not removed without losing the two useful lines.'
}
$copy = [Newtonsoft.Json.Linq.JObject]::Parse('{"speaker":"Both","hugin":"The realm has loaded.","munin":"The one you marked on the map, if you can find it."}')
$arguments[0] = $copy
if ($reviewLine.Invoke($null, $arguments)) { throw 'A reply that only repeats the heading slipped through.' }

"Validated $count paired exchanges, $routeCount routes, shuffle cycles, contextual lookup and feedback retention."
