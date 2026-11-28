param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$RavenDll,
    [Parameter(Mandatory)][string]$PhraseConfig
)
$ErrorActionPreference = 'Stop'
$core = Join-Path $GamePath 'BepInEx\core'
foreach ($name in 'BepInEx.dll','0Harmony.dll','Mono.Cecil.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $core $name))
}
$connector = [Mono.Cecil.ModuleDefinition]::ReadModule(
    (Join-Path $GamePath 'BepInEx\plugins\DiscordConnector\DiscordConnector.dll'))
try {
    $selector = $connector.GetType('DiscordConnector.Config.MessagesConfig').Methods |
        Where-Object Name -ceq 'GetRandomStringFromValue'
    if ($selector.Parameters[0].ParameterType.FullName -cne 'BepInEx.Configuration.ConfigEntry`1<System.String>') {
        throw 'The Connector selector signature changed.'
    }
} finally { $connector.Dispose() }
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $RavenDll).Path)
$type = $assembly.GetType('LwcRavens.RavenPhraseRotation', $true)
$bank = Get-Content -LiteralPath $PhraseConfig | Where-Object {
    $_ -match '^(Server (Saved|New Day|Launch|Started|Stop|Shutdown)|Player (First )?(Join|Leave|Death|Ping|Shout)) Message = '
}
$counts = @{}
foreach ($row in $bank) {
    $key,$lines = $row -split ' = ',2
    $expected = @($lines.Split(';'))
    if ($expected.Count -lt 50 -or @($expected | Select-Object -Unique).Count -ne $expected.Count) {
        throw "Too few distinct alternatives for $key."
    }
    $counts[$key] = $expected.Count
    $rotation = [Activator]::CreateInstance($type, $true)
    $last = $null
    foreach ($cycle in 1..3) {
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($i in 1..$expected.Count) {
            $picked = $rotation.Next($lines)
            if ($picked -ceq $last -or !$seen.Add($picked)) { throw "Repeated choice for $key during rotation $cycle." }
            $last = $picked
        }
        if (!$seen.SetEquals([string[]]$expected)) { throw "A phrase was lost from $key." }
    }
    if ($rotation.Next('Reloaded A;Reloaded B') -cnotmatch '^Reloaded [AB]$') { throw "Reload reused a prior choice for $key." }
}
if ($counts.Count -ne 16) {
    throw 'The expanded phrase bank did not cover the expected categories.'
}

$shout = $assembly.GetType('LwcRavens.Voice', $true).GetMethod('Shout')
$breaks = [string]([char]10) + [char]10
foreach ($first in $false,$true) {
    $headings = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $last = $null
    foreach ($i in 1..51) {
        $line = [string]$shout.Invoke($null, [object[]]@('Devin', 'Raven check: *gate* clear!!', $first, '', [int]-1))
        $parts = $line.Split([string[]]@($breaks), [StringSplitOptions]::None)
        if ($parts.Count -ne 2 -or $parts[1] -cne '**Raven check: \*gate\* clear!!**' -or
            $parts[0] -ceq $last -or ($i -le 50 -and !$headings.Add($parts[0]))) {
            throw 'Shout rotation or player text preservation failed.'
        }
        $last = $parts[0]
    }
}
'Verified three full rotations for 16 authored categories, config reload, and 50 first and 50 regular shout headings with exact bold payload text.'
