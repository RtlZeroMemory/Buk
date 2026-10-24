# What this file is: the EXPLAIN E13 pricing command (BORROW-CLOSEOUT-002 C9, census row
# residual/explain-e13-pricing).
# What it does: runs ExplainPricingTests with N interleaved rounds (fresh `explain borrow` versus
# build then explain on one retained session) and writes the JSON sample plus a median summary.
# Why and how: the gate run happens once in a quiet window at code freeze (CO-R61); run from the
# worktree root: pwsh -NoProfile -File roadmap/assessments/borrow-closeout-002/members/c9-e13.ps1 [-Rounds 7] [-Out <json>]
param([int] $Rounds = 7, [string] $Out = '.buk/measurements/c9-e13/e13.json')
$ErrorActionPreference = 'Stop'
$env:BUK_E13_ROUNDS = "$Rounds"
$env:BUK_E13_OUT = [IO.Path]::GetFullPath($Out)
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~ExplainPricingTests'
if ($LASTEXITCODE -ne 0) { throw "ExplainPricingTests failed (exit $LASTEXITCODE)" }
$sample = Get-Content -Raw $env:BUK_E13_OUT | ConvertFrom-Json
$median = { param($values) $sorted = @($values | Sort-Object); $sorted[[int][math]::Floor(($sorted.Count - 1) / 2)] }
$summary = foreach ($group in ($sample.samples | Group-Object workload)) {
    [ordered]@{
        workload = $group.Name
        rounds = $group.Count
        freshMs = & $median ($group.Group | ForEach-Object freshMs)
        buildMs = & $median ($group.Group | ForEach-Object buildMs)
        explainAfterBuildMs = & $median ($group.Group | ForEach-Object explainAfterBuildMs)
        freshBytes = & $median ($group.Group | ForEach-Object freshBytes)
        explainAfterBuildBytes = & $median ($group.Group | ForEach-Object explainAfterBuildBytes)
    }
}
$summaryPath = [IO.Path]::ChangeExtension($env:BUK_E13_OUT, '.summary.json')
$summary | ConvertTo-Json | Set-Content -Encoding utf8 $summaryPath
$summary | ForEach-Object { [pscustomobject]$_ } | Format-Table -AutoSize | Out-String | Write-Host
Write-Host "E13 sample: $($env:BUK_E13_OUT)"
Write-Host "E13 summary: $summaryPath"
