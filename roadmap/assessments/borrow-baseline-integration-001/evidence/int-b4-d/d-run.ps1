# INT-B4 D: the timed gate-table measurements (BP-R10/R11/R31), run only after QUIET GO.
# Every timed command runs through heavy-exclusive.ps1 (both heavy slots). Quiet snapshots
# (process population, CPU noise, free commit) bracket the window and every group.
param([int] $Pairs = 5, [string[]] $Only)
$ErrorActionPreference = 'Continue'
$wt = 'C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-integration-001'
$d = "$wt/.buk/int-b4/d"
New-Item -ItemType Directory -Force $d | Out-Null
$ex = 'F:/Buk/.buk/orchestration/borrow-programme/tools/heavy-exclusive.ps1'
$cal = "FullyQualifiedName~DenseParityTests.baseline seeded inputs cover every live field with semantic sensitivity|FullyQualifiedName~BorrowRelationTests.C05 raw dead alias authorizes write through|FullyQualifiedName~DenseParityTests.pinned borrow cases decide and charge as at the parent commit|FullyQualifiedName~RuntimeOracleTests.raw free then read authentic paired control|FullyQualifiedName~RuntimeOracleTests.C33 read through escaped scratch claim authentic paired control|FullyQualifiedName~ProjectionHostileTests.noncanonical any-source relation rows are refused at decode|FullyQualifiedName~BorrowRelationNativeTests.source-free consumers loan every source of an any-source result"
function Snap([string] $label) { pwsh -NoProfile -File "$wt/.buk/int-b4/quiet-snapshot.ps1" -Label $label -Output "$d/quiet-$label.json" | Out-Null; "SNAP $label cpu=$((Get-Content "$d/quiet-$label.json" | ConvertFrom-Json).cpuPercentMean)" }
function Run([string] $key, [string] $cmd) {
  $w = [Diagnostics.Stopwatch]::StartNew()
  pwsh -NoProfile -File $ex -Command "Set-Location $wt; $cmd" *> "$d/$key.log"
  "RUN $key exit=$LASTEXITCODE wall=$([math]::Round($w.Elapsed.TotalMinutes,1))min at $(Get-Date -Format o)"
}
$groups = [ordered]@{
  borrow = { Run 'borrow' "./tools/buk.ps1 scale -Workloads borrow -LoanCounts @(8,32,64) -SummaryMembers @(2,8,32) -Repeat 5 -Seed 1 -SkipRust -Output $d/borrow" }
  pathology = { Run 'pathology' "./tools/buk.ps1 scale -Workloads pathology -PathologyGrowth -Repeat 5 -Seed 1 -SkipRust -Output $d/pathology" }
  dogfood = { Run 'dogfood-cli' "./tools/buk.ps1 scale -Workloads @('bsum','rift') -Repeat 5 -Seed 1 -OrdinaryBuilds -SkipRust -Output $d/dogfood-cli"
              Run 'dogfood-host' "./tools/buk.ps1 scale -Workloads @('bsum','rift') -Repeat 5 -Seed 1 -OrdinaryBuilds -SkipRust -ViaHost -Output $d/dogfood-host" }
  calibration = { 1..5 | ForEach-Object { Run "calibration-r$_" "./tools/buk.ps1 test -Filter '$cal'" } }
  c11trace = { 1..3 | ForEach-Object { Run "c11-trace-r$_" "./tools/buk.ps1 measure -Mode native -Manifest $d/pathology/programs/pathology/chained-generic-4000/buk.toml -Trace -Output $d/c11-trace-r$_.json" } }
  oracle = { # ABBA interleaving: odd pairs normal then oracle, even pairs oracle then normal
    1..$Pairs | ForEach-Object { $r = $_
      $order = if ($r % 2) { 'normal','oracle' } else { 'oracle','normal' }
      foreach ($side in $order) { Run "suite-$side-r$r" "pwsh -NoProfile -File .buk/int-b4/suite-side.ps1 -Side $side -Rep $r -Filter 'Category=Corpus' -Out $d/suite" } } }
}
Snap 'before'
foreach ($k in $groups.Keys) {
  if ($Only -and $Only -notcontains $k) { continue }
  & $groups[$k]
  Snap "after-$k"
}
"D-LAST-TIMED-DONE $(Get-Date -Format o)"
