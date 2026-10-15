# INT-B4 D (BP-R10(c)): one side of one paired oracle suite-time repetition.
#   -Side oracle : the worktree's own harness route, `pwsh ./tools/buk.ps1 test -Filter <filter>`
#                  (the suite request selects poison-quarantine-v1, the production test policy).
#   -Side normal : the private normal image (prepare-image.ps1 -Kind normal), the same dotnet test
#                  arguments the harness uses, BUK_COMPILER_PATH at that image's bukc-host.
# Writes <out>/<side>-r<rep>.json with the TRX path, counters and the TRX host interval.
param([Parameter(Mandatory)] [ValidateSet('oracle','normal')] [string] $Side, [Parameter(Mandatory)] [int] $Rep,
      [Parameter(Mandatory)] [string] $Filter, [Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
$wt = (git rev-parse --show-toplevel).Trim()
New-Item -ItemType Directory -Force $Out | Out-Null
$wall = [Diagnostics.Stopwatch]::StartNew()
if ($Side -eq 'oracle') {
  $before = @(Get-ChildItem (Join-Path $wt '.buk/test-results') -Directory | ForEach-Object FullName)
  Push-Location $wt
  try { pwsh ./tools/buk.ps1 test -Filter $Filter | Select-Object -Last 3; $code = $LASTEXITCODE } finally { Pop-Location }
  $dir = Get-ChildItem (Join-Path $wt '.buk/test-results') -Directory | Where-Object { $before -notcontains $_.FullName } | Select-Object -First 1
} else {
  $img = Join-Path $wt '.buk/int-b4/img-normal'
  $dir = New-Item -ItemType Directory -Force (Join-Path $img ('.buk/test-results/' + [guid]::NewGuid().ToString('N')))
  $env:BUK_COMPILER_PATH = Join-Path $img 'src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe'
  dotnet test (Join-Path $img 'Buk.sln') --configuration Release --no-build --logger trx --results-directory $dir.FullName --blame-hang-timeout 20m --blame-hang-dump-type none --filter $Filter | Select-Object -Last 3
  $code = $LASTEXITCODE
}
$wall.Stop()
$trx = Get-ChildItem $dir.FullName -Filter *.trx -Recurse | Select-Object -First 1
[xml] $x = Get-Content $trx.FullName -Raw
$times = $x.TestRun.Times; $c = $x.TestRun.ResultSummary.Counters
$durations = @($x.TestRun.Results.UnitTestResult | ForEach-Object { [TimeSpan]::Parse($_.duration).TotalSeconds })
$result = [ordered]@{ side = $Side; rep = $Rep; filter = $Filter; exit = $code; trx = $trx.FullName
  trxSha256 = (Get-FileHash $trx.FullName).Hash.ToLowerInvariant()
  total = [int]$c.total; executed = [int]$c.executed; passed = [int]$c.passed; failed = [int]$c.failed
  hostIntervalSeconds = [math]::Round(([DateTimeOffset]::Parse($times.finish) - [DateTimeOffset]::Parse($times.start)).TotalSeconds, 1)
  summedTestSeconds = [math]::Round((($durations | Measure-Object -Sum).Sum), 1)
  commandWallSeconds = [math]::Round($wall.Elapsed.TotalSeconds, 1) }
$result | ConvertTo-Json | Set-Content (Join-Path $Out "$Side-r$Rep.json")
$result | ConvertTo-Json
