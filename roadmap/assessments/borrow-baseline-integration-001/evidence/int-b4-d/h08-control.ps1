# INT-B4 D, H08 control (i) (BP-R60): runs the one H08 row on the private control image
# (prepare-image.ps1 -Kind h08) with the test expectation BUK_ORACLE_CONTROL_EXPECTED=1, and on
# the worktree's production image through the harness with the expectation absent.
param([Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
$wt = (git rev-parse --show-toplevel).Trim()
$img = Join-Path $wt '.buk/int-b4/img-h08'
New-Item -ItemType Directory -Force $Out | Out-Null
$filter = 'FullyQualifiedName~H08 production sibling'
$dir = Join-Path $img ('.buk/test-results/' + [guid]::NewGuid().ToString('N'))
$env:BUK_COMPILER_PATH = Join-Path $img 'src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe'
$env:BUK_ORACLE_CONTROL_EXPECTED = '1'
dotnet test (Join-Path $img 'Buk.sln') --configuration Release --no-build --logger trx --results-directory $dir --filter $filter 2>&1 | Tee-Object (Join-Path $Out 'control-test.log') | Select-Object -Last 6
$controlExit = $LASTEXITCODE
Remove-Item Env:BUK_ORACLE_CONTROL_EXPECTED; Remove-Item Env:BUK_COMPILER_PATH
$ctrx = Get-ChildItem $dir -Filter *.trx -Recurse | Select-Object -First 1
Copy-Item $ctrx.FullName (Join-Path $Out 'control.trx')
Push-Location $wt
try { pwsh ./tools/buk.ps1 test -Filter $filter 2>&1 | Tee-Object (Join-Path $Out 'production-test.log') | Select-Object -Last 6; $prodExit = $LASTEXITCODE } finally { Pop-Location }
[ordered]@{ controlExit = $controlExit; productionExit = $prodExit; controlTrx = $ctrx.FullName } | ConvertTo-Json | Set-Content (Join-Path $Out 'h08-result.json')
