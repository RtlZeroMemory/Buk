$ErrorActionPreference = 'Stop'
$oracleRun = Join-Path (Get-Location) '.buk/oracle/L8-004'
$oracleTestDirectory = 'tests/Buk.Tests/bin/Release/net10.0/win-x64'
function Get-OracleFile([string] $Path) {
    [ordered]@{ path = $Path.Replace('\', '/'); sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
}

function Get-OracleIdentity {
    $oracleModules = @('Buk.Base', 'Buk.SourceSyntax', 'Buk.Project', 'Buk.Semantics', 'Buk.Mir', 'Buk.Codegen', 'Buk.Backend.Llvm', 'bukc-host', 'FSharp.Core')
    $oracleModulesObserved = @($oracleModules | ForEach-Object {
        $oracleImage = Get-OracleFile (Join-Path $oracleTestDirectory ($_ + '.dll'))
        [ordered]@{ name = $_; path = $oracleImage.path; sha256 = $oracleImage.sha256 }
    })
    $oracleImageString = ($oracleModulesObserved | ForEach-Object { $_.name + '=' + $_.sha256 }) -join ','
    $oracleCompilerHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($oracleImageString))).ToLowerInvariant()
    $oracleTools = @('clang.exe', 'lld-link.exe', 'llvm-lib.exe' | ForEach-Object { Get-OracleFile (Get-Command $_).Source })
    $oracleRuntimeImages = @(Get-ChildItem -LiteralPath $oracleTestDirectory -File | Where-Object Extension -in '.dll', '.exe' | Sort-Object Name | ForEach-Object { Get-OracleFile $_.FullName })
    $oraclePolicy = if ([string]::IsNullOrWhiteSpace($env:BUK_VERIFY)) { 'Production' } else { $env:BUK_VERIFY }
    [ordered]@{
        sourceCommit = (git rev-parse HEAD).Trim()
        tree = (git rev-parse 'HEAD^{tree}').Trim()
        worktreeStatus = @((git status --porcelain))
        compilerSha256 = $oracleCompilerHash
        assemblySha256 = (Get-OracleFile (Join-Path $oracleTestDirectory 'Buk.Tests.dll')).sha256
        driverSha256 = (Get-OracleFile 'tests/Buk.Tests/RuntimeOracleTests.fs').sha256
        verificationPolicy = $oraclePolicy
        compilerImage = $oracleModulesObserved
        runtimeImages = $oracleRuntimeImages
        toolchain = $oracleTools
        harness = @(Get-OracleFile 'tools/buk.ps1'; Get-OracleFile 'tools/harness-state.ps1'; Get-OracleFile 'tests/Buk.Tests/NativeSupport.fs')
    }
}

$oracleFocus = Get-Content -LiteralPath (Join-Path $oracleRun 'run.json') -Raw | ConvertFrom-Json
if ($oracleFocus.exitCode -ne 0 -or -not $oracleFocus.identityStable -or -not $oracleFocus.selectionExact -or $oracleFocus.resultCounts.attempted -ne 7 -or $oracleFocus.resultCounts.passed -ne 7 -or $oracleFocus.resultCounts.failed -ne 0 -or $oracleFocus.resultCounts.skipped -ne 0) { throw 'check requires the coherent exact7 successful focused window' }
if (Test-Path -LiteralPath (Join-Path $oracleRun 'check.json')) { throw 'check already has an attempt; retain and use a fresh anchor' }
$oraclePriorPath = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/L8-002/index.json'
$oraclePriorHash = (Get-FileHash -LiteralPath $oraclePriorPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($oraclePriorHash -cne '2465a7113728423c1849909cf7f830a854af959f017ea874624b2773bb4115d6') { throw 'historical coverage index drifted' }
$oraclePrior = Get-Content -LiteralPath $oraclePriorPath -Raw | ConvertFrom-Json
$oracleAffectedMethods = @('captured allocator hostile native words reach existing authentication guards', 'null resize allocates through the captured System provider and balances reclaim', 'C33 read through escaped scratch claim authentic paired control', 'native link observer restores nested failures and isolates concurrent siblings')
[xml]$oraclePriorTrx = Get-Content -LiteralPath 'roadmap/assessments/borrow-baseline-oracle-001/evidence/L8-002/focus.trx' -Raw
$oraclePriorRows = @($oraclePriorTrx.SelectNodes('//*[local-name()="UnitTestResult"]'))
$oracleUnchangedRows = @($oraclePriorRows | Where-Object { $oracleTestName = $_.testName; @($oracleAffectedMethods | Where-Object { $oracleTestName.Contains($_, [StringComparison]::Ordinal) }).Count -eq 0 })
if (-not $oraclePrior.identityStable -or -not $oraclePrior.selectionExact -or $oraclePriorRows.Count -ne 27 -or $oracleUnchangedRows.Count -ne 20 -or @($oracleUnchangedRows | Where-Object outcome -cne 'Passed').Count) { throw 'unchanged20 coverage is not the approved prior successful subset' }
$oracleCoverage = [ordered]@{ path = $oraclePriorPath; sha256 = $oraclePriorHash; sourceCommit = $oraclePrior.sourceCommit; tree = $oraclePrior.tree; passingRowsCarried = 20; testNames = @($oracleUnchangedRows.testName); replayedAtCurrentTuple = $false; qualification = '20 historical passing rows plus fresh affected7, distinct source/image tuples; never27/27 at one tuple' }
$oracleBefore = Get-OracleIdentity
if (($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -cne ($oracleFocus.identityAfter | ConvertTo-Json -Depth 12 -Compress)) { throw 'check image/source differs from the successful focus' }
$oracleStarted = [DateTime]::UtcNow.ToString('o')
pwsh ./tools/buk.ps1 check 2>&1 | Tee-Object -FilePath (Join-Path $oracleRun 'check.log')
$oracleExit = $LASTEXITCODE
$oracleAfter = Get-OracleIdentity
$oracleStable = ($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -ceq ($oracleAfter | ConvertTo-Json -Depth 12 -Compress)
[ordered]@{ command = 'pwsh ./tools/buk.ps1 check'; startedUtc = $oracleStarted; completedUtc = [DateTime]::UtcNow.ToString('o'); exitCode = $oracleExit; identityStable = $oracleStable; identityBefore = $oracleBefore; identityAfter = $oracleAfter; unchanged20Coverage = $oracleCoverage; gateEvidence = 'actual check.log; no guessed architecture/lock/gate counts' } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oracleRun 'check.json') -Encoding utf8NoBOM
if (-not $oracleStable) { throw 'check source/image drifted; recorded result does not qualify' }
exit $oracleExit
