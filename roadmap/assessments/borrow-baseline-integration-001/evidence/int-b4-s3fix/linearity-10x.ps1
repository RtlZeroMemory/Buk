# BP-R84 evidence: the two oracle linearity tests 10 times in a row per BUK_VERIFY mode, while a concurrent
# heavy load runs (started separately). Each repetition is one harness test run; results go to linearity-10x.log.
$wt = (git rev-parse --show-toplevel).Trim()
Set-Location $wt
$filter = 'FullyQualifiedName~oracle deep cons list teardown grows linearly with depth|FullyQualifiedName~oracle scratch exits over a growing quarantine grow linearly'
foreach ($mode in 'production', 'shadow-assert') {
  if ($mode -eq 'production') { Remove-Item Env:BUK_VERIFY -ErrorAction SilentlyContinue } else { $env:BUK_VERIFY = 'shadow-assert' }
  foreach ($i in 1..10) {
    $load = @(Get-Process -Name 'bukc-host','dotnet' -ErrorAction SilentlyContinue).Count
    $out = pwsh ./tools/buk.ps1 test -Filter $filter 2>&1 | Out-String
    $line = ($out -split "`n" | Where-Object { $_ -match 'Passed!|Failed!' } | Select-Object -Last 1)
    $trx = ([regex]::Match($out, 'Results File: (\S+\.trx)')).Groups[1].Value
    "{0} {1,2} load-processes={2} {3} {4}" -f $mode, $i, $load, $line.Trim(), $trx
  }
}
Remove-Item Env:BUK_VERIFY -ErrorAction SilentlyContinue
"LINEARITY-10X DONE"
