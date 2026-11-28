param(
    [Parameter(Mandatory)][string]$JournalDirectory,
    [datetimeoffset]$Since = [datetimeoffset]::MinValue
)

$ErrorActionPreference = 'Stop'
$entries = @(
    Get-ChildItem -LiteralPath $JournalDirectory -File -Filter 'dialogue-review.jsonl*' |
        ForEach-Object {
            Get-Content -LiteralPath $_.FullName | ForEach-Object {
                try {
                    $entry = ConvertFrom-Json -InputObject $_ -ErrorAction Stop
                    if ([datetimeoffset]$entry.at -ge $Since) { $entry }
                } catch {
                    # A process interruption can leave an incomplete last line.
                }
            }
        }
)
if ($entries.Count -eq 0) {
    Write-Output 'No dialogue review entries in the requested period.'
    return
}

$entries | Group-Object route | Sort-Object Name | ForEach-Object {
    $accepted = @($_.Group | Where-Object outcome -eq 'accepted')
    $authored = @($_.Group | Where-Object outcome -eq 'authored').Count
    $skipped = @($_.Group | Where-Object outcome -eq 'skipped').Count
    $both = @($accepted | Where-Object detail -eq 'Hugin and Munin').Count
    $decided = $accepted.Count + $authored + $skipped
    [pscustomobject]@{
        Event = $_.Name
        Sessions = @($_.Group.session | Sort-Object -Unique).Count
        Accepted = $accepted.Count
        BothVoices = $both
        PromptExamplesSeen = @($_.Group | Where-Object outcome -eq 'example' |
            ForEach-Object detail | Sort-Object -Unique).Count
        ModelsRequested = (@($_.Group | Where-Object { $_.outcome -eq 'asked' -and $_.detail -match ' attempt \d+ on (.+)$' } |
            ForEach-Object { $_.detail -replace '^.+ attempt \d+ on ', '' } | Sort-Object -Unique) -join ', ')
        Authored = $authored
        Skipped = $skipped
        AcceptancePercent = if ($decided) { [math]::Round(100 * $accepted.Count / $decided, 1) } else { $null }
        CommonRejections = (
            $_.Group | Where-Object outcome -in ('rejected', 'unavailable') |
                ForEach-Object { $_.detail -replace '^(Both|Hugin|Munin) attempt \d+: ', '' } |
                Group-Object | Sort-Object Count -Descending | Select-Object -First 3 |
                ForEach-Object { "$($_.Count) × $($_.Name)" }
        ) -join '; '
    }
}
