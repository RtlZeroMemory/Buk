# On-demand RR-38 controls. Six fixed, one-fact source omissions are built in
# this slice worktree, sequentially, then restored before the next build.
# Existing SummaryProduction, SharedDowngrade and ArgumentAuthority tests cover
# m1/m4/m5/store. This is neither a production switch nor a mutation framework.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Output,
    [ValidateSet('m2', 'm3', 'm6', 'take', 'argument-window', 'child')][string[]] $Only
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$outputRoot = [IO.Path]::GetFullPath($Output, $root)
if (-not $outputRoot.StartsWith((Join-Path $root '.buk/reviews/'), [StringComparison]::OrdinalIgnoreCase)) { throw 'omission evidence must stay under this worktree .buk/reviews' }
New-Item -ItemType Directory -Force $outputRoot | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
$child = 'tests/borrow-matrix/evidence/child-reservation-after-start.buk'
$controls = @(
    @{ id = 'm2'; file = 'src/Buk.Mir/BorrowIssue.fs'; before = 'issueCaptureLoan issuePoint target source ExclusiveLoan'; after = 'issueCaptureLoan issuePoint target source SharedLoan'; source = 'tests/borrow-matrix/g1a/a01-p42-bound-capture-control.buk' }
    @{ id = 'm3'; file = 'src/Buk.Mir/BorrowIssue.fs'; before = '[ None, ExclusiveLoan, source, guards; None, BackingLoan, source, guards ]'; after = '[ None, BackingLoan, source, guards ]'; source = 'tests/borrow-matrix/evidence/rr38-split-source-reborrow.buk' }
    @{ id = 'm6'; file = 'src/Buk.Mir/BorrowCalls.fs'; before = 'RelationDescriptor.transfers signature relations'; after = 'RelationDescriptor.transfers signature relations |> List.filter (fun _ -> false)'; source = 'tests/borrow-matrix/audit/b2/t01-take-inline-view.buk' }
    @{ id = 'take'; file = 'src/Buk.Mir/BorrowAccesses.fs'; before = '| MirPass(_, Take, retires, _, passed) ->'; after = '| MirPass(_, Take, retires, _, passed) when false ->'; source = 'tests/borrow-matrix/s5/box-create-take-live-span.buk' }
    @{ id = 'argument-window'; file = 'src/Buk.Mir/BorrowAccesses.fs'; before = 'let loanUses = loanUses @ addArgumentWindows accessPass'; after = 'let loanUses = loanUses @ (if false then addArgumentWindows accessPass else [])'; source = 'tests/borrow-matrix/g11/rr06a-kept-look-argument-closure-write.buk' }
    @{ id = 'child'; file = 'src/Buk.Mir/BorrowAccesses.fs'; before = "ActivatedAt = afterPoint |> Option.orElse (Some pointId)`n                  CompletedAt = None"; after = "ActivatedAt = afterPoint |> Option.orElse (Some pointId)`n                  CompletedAt = Some pointId"; source = $child }
)
if ($Only) { $controls = @($controls | Where-Object { $_.id -cin $Only }) }
$records = [Collections.Generic.List[object]]::new()
Push-Location -LiteralPath $root
try {
    # Prove each exact source is a rejection on the ordinary candidate first.
    & ./tools/buk.ps1 build *> (Join-Path $outputRoot 'ordinary-build.log')
    if ($LASTEXITCODE) { throw 'ordinary control build failed' }
    & ./tools/borrow-matrix.ps1 run -Path @($controls.source) -Jobs 8 -WriteSnapshot -Output (Join-Path $outputRoot 'ordinary') *> (Join-Path $outputRoot 'ordinary.log')
    if ($LASTEXITCODE) { throw 'ordinary omission controls failed their canonical source oracle' }
    $ordinary = Get-Content -LiteralPath (Join-Path $outputRoot 'ordinary/snapshot.json') -Raw | ConvertFrom-Json -AsHashtable -Depth 24
    foreach ($control in $controls) {
        $file = Join-Path $root $control.file
        $original = [IO.File]::ReadAllBytes($file)
        $text = [IO.File]::ReadAllText($file)
        if (($text.Split($control.before, [StringSplitOptions]::None).Length - 1) -ne 1) { throw "omission anchor is not unique: $($control.id)" }
        $patched = $text.Replace($control.before, $control.after)
        $directory = Join-Path $outputRoot $control.id
        New-Item -ItemType Directory -Force $directory | Out-Null
        try {
            [IO.File]::WriteAllText($file, $patched, $utf8)
            $patchSha = (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()
            & ./tools/buk.ps1 build *> (Join-Path $directory 'build.log')
            if ($LASTEXITCODE) { throw "omission build failed: $($control.id)" }
            & ./tools/borrow-matrix.ps1 snapshot -Path $control.source -Jobs 1 -Output (Join-Path $directory 'run') *> (Join-Path $directory 'run.log')
            if ($LASTEXITCODE) { throw "omission execution failed: $($control.id)" }
            $snapshot = Get-Content -LiteralPath (Join-Path $directory 'run/snapshot.json') -Raw | ConvertFrom-Json -Depth 24
            $case = @($snapshot.cases)[0]
            $baseline = $ordinary.Clone()
            $baseline.cases = @($ordinary.cases | Where-Object { $_.id -ceq $case.id })
            [IO.File]::WriteAllText((Join-Path $directory 'before.json'), ($baseline | ConvertTo-Json -Depth 24), $utf8)
            & ./tools/borrow-matrix.ps1 compare -Qualification -Baseline (Join-Path $directory 'before.json') -Output (Join-Path $directory 'run/snapshot.json') -ScopeManifest (Join-Path $directory 'run/inputs.json') *> (Join-Path $directory 'comparison.log')
            $comparisonExit = $LASTEXITCODE
            $comparison = Get-Content -LiteralPath (Join-Path $directory 'run/comparison.json') -Raw | ConvertFrom-Json -Depth 28
            $caught = $comparisonExit -ne 0 -and ($comparison.problems -contains "qualification class wrong-code: $($case.id)")
            $admission = $control.id -ceq 'child' -and $case.outcome -ceq 'internal' -and $case.failure.Contains('MIR061 conflicting imported boundary relation') -and $comparisonExit -ne 0 -and ($comparison.problems -contains "qualification class internal-error: $($case.id)")
            $records.Add([ordered]@{ id = $control.id; source = $control.source; owner = $control.file; before = $control.before; after = $control.after; omittedSourceSha256 = $patchSha; compiler = $snapshot.compiler; case = $case; comparisonExit = $comparisonExit; status = $(if ($caught) { 'caught by independent outcome oracle: wrong-code' } elseif ($admission) { 'caught by independent boundary admission: MIR061; qualification refuses internal-error' } else { 'undetected: concrete owner follow-up required' }) })
            [IO.File]::WriteAllText((Join-Path $outputRoot 'results.json'), ($records.ToArray() | ConvertTo-Json -Depth 28), $utf8)
            if (-not ($caught -or $admission)) { throw "omission was not caught for its intended reason: $($control.id)" }
        }
        finally { [IO.File]::WriteAllBytes($file, $original) }
    }
}
finally { Pop-Location }
Write-Host "RR-38: $($records.Count) exact omissions recorded; source restored, rebuild candidate before final verification."
