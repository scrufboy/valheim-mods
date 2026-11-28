param(
    [Parameter(Mandatory)][string]$RavenDll
)

$ErrorActionPreference = 'Stop'
$a = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$type = $a.GetType('LwcRavens.RavenDelivery', $true)
$render = $type.GetMethod('HudMessage', $flags)
foreach ($case in @(
    @{ speaker='Munin'; target=''; expected='<color=#FF7568>The gate is clear.</color>'; centered=$true }
    @{ speaker='Munin'; target='Floki'; expected='The gate is clear.'; centered=$true }
    @{ speaker='Hugin'; target=''; expected='Hugin: The gate is clear.'; centered=$false }
    @{ speaker='Hugin'; target='Floki'; expected='Hugin: The gate is clear.'; centered=$true }
)) {
    $delivery = $type::Read([string[]]@('fixture', '109', $case.speaker, $case.target, 'The gate is clear.'), 'fixture', 100)
    $args = [object[]]@($false)
    $result = $render.Invoke($delivery, $args)
    if ($result -cne $case.expected -or $args[0] -ne $case.centered) { throw 'Unexpected HUD text or placement.' }
}

$type = $a.GetType('LwcRavens.RavenAnnouncementHold', $true)
$hold = [Activator]::CreateInstance($type)
$replace = $type.GetMethod('Replace', $flags)
$refresh = $type.GetMethod('Refresh', $flags)
$deliveries = [Collections.Generic.List[string]]::new()
$online = [Collections.Generic.HashSet[long]]::new()
[void]$online.Add(1)
[void]$online.Add(2)
$present = [Func[long,bool]]{ param($id) $online.Contains($id) }
$send = [Action[long,string]]{ param($id,$message) $deliveries.Add("$id $message") }
function Put([long[]]$recipients, [string]$message, [float]$now, [int]$seconds) {
    [void]$replace.Invoke($hold, [object[]]@($recipients, $message, $now, $seconds))
}
function Tick([float]$time) { [void]$refresh.Invoke($hold, [object[]]@($time, $present, $send)) }
function Expect([string[]]$expected) {
    $received = ($deliveries | Sort-Object) -join ','
    if ($received -cne (($expected | Sort-Object) -join ',')) { throw "Unexpected refresh: $received" }
    $deliveries.Clear()
}
Put @(1,2) 'broadcast' 0 14
Tick 1
Expect @()
Tick 2
Expect @('1 broadcast', '2 broadcast')
Put @(2) 'private' 2 9
Tick 4
Expect @('1 broadcast', '2 private')
Tick 6
Expect @('1 broadcast', '2 private')
Tick 7
Expect @('2 private')
Tick 8
Expect @('1 broadcast')
Tick 10
Expect @('1 broadcast')
Tick 12
Expect @()
Put @(1,2) 'departing' 15 24
[void]$online.Remove(2)
Tick 17
Expect @('1 departing')
Tick 23
Expect @()
'Munin say and tell render the exact text without a speaker label. Duration, replacement, private routing, and disconnect handling passed.'
