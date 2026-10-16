$ErrorActionPreference = 'Stop'
$oracleRun = Join-Path (Get-Location) '.buk/oracle/boundaries-003'
$oracleTestDirectory = 'tests/Buk.Tests/bin/Release/net10.0/win-x64'
$oracleSelection = @(@{ method = 'inner scratch lexical retirement precedes the enclosing function exit'; rows = 3 })
$oracleFilter = 'Category=RuntimeOracle&FullyQualifiedName~Buk.Tests.RuntimeOracleTests.inner scratch lexical retirement precedes the enclosing function exit'
$oracleCommand = "pwsh ./tools/buk.ps1 test -Filter '$oracleFilter'"
if (Test-Path -LiteralPath (Join-Path $oracleRun 'run.json')) { throw 'boundaries-003 already has an attempt; use a fresh anchor for another run' }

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

Remove-Item -LiteralPath Env:BUK_ORACLE_CONTROL_EXPECTED -ErrorAction SilentlyContinue
$oracleBefore = Get-OracleIdentity
if ($oracleBefore.worktreeStatus.Count) { throw 'qualifying oracle execution requires clean committed source' }
$env:BUK_KEEP_TEST_ARTIFACTS = '1'
$env:BUK_ORACLE_COMMIT = $oracleBefore.sourceCommit
$env:BUK_ORACLE_TREE = $oracleBefore.tree
$env:BUK_ORACLE_ANCHOR = 'oracle-boundaries-003'
$env:BUK_ORACLE_COMMAND = $oracleCommand
$oracleStarted = [DateTime]::UtcNow.ToString('o')
$oracleBefore | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $oracleRun 'identity-before.json') -Encoding utf8NoBOM
pwsh ./tools/buk.ps1 test -Filter $oracleFilter 2>&1 | Tee-Object -FilePath (Join-Path $oracleRun 'focus.log')
$oracleExit = $LASTEXITCODE
$oracleResultsLine = @(Get-Content -LiteralPath (Join-Path $oracleRun 'focus.log') | Where-Object { $_ -like 'Results File: *' })
$oracleTrx = if ($oracleResultsLine.Count -eq 1) { $oracleResultsLine[0].Substring('Results File: '.Length).Trim() } else { $null }
$oracleCounts = $null
$oracleSelectionObserved = @()
$oracleSelectionExact = $false
if ($oracleTrx -and (Test-Path -LiteralPath $oracleTrx)) {
    [xml]$oracleReport = Get-Content -LiteralPath $oracleTrx -Raw
    $oracleResults = @($oracleReport.SelectNodes('//*[local-name()="UnitTestResult"]'))
    $oracleCounts = [ordered]@{ attempted = $oracleResults.Count; passed = @($oracleResults | Where-Object outcome -ceq 'Passed').Count; failed = @($oracleResults | Where-Object outcome -ceq 'Failed').Count; skipped = @($oracleResults | Where-Object outcome -ceq 'NotExecuted').Count }
    $oracleSelectionObserved = @($oracleSelection | ForEach-Object {
        $oracleMethod = $_.method
        [ordered]@{ method = $oracleMethod; expected = $_.rows; actual = @($oracleResults | Where-Object { $_.testName.Contains($oracleMethod, [StringComparison]::Ordinal) }).Count }
    })
    $oracleSelectionExact = $oracleResults.Count -eq 3 -and @($oracleSelectionObserved | Where-Object { $_.expected -ne $_.actual }).Count -eq 0 -and @(@('fallthrough', 'break', 'continue') | Where-Object { $oracleBoundary = $_; @($oracleResults | Where-Object { $_.testName.Contains(('boundary: "' + $oracleBoundary + '"'), [StringComparison]::Ordinal) }).Count -ne 1 }).Count -eq 0
}
$oracleAfter = Get-OracleIdentity
$oracleAfter | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $oracleRun 'identity-after.json') -Encoding utf8NoBOM
$oracleStable = ($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -ceq ($oracleAfter | ConvertTo-Json -Depth 12 -Compress)
[ordered]@{ command = $oracleCommand; startedUtc = $oracleStarted; completedUtc = [DateTime]::UtcNow.ToString('o'); exitCode = $oracleExit; expectedRows = 3; selection = $oracleSelectionObserved; selectionExact = $oracleSelectionExact; resultCounts = $oracleCounts; trx = $oracleTrx; identityStable = $oracleStable; identityBefore = $oracleBefore; identityAfter = $oracleAfter } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oracleRun 'run.json') -Encoding utf8NoBOM
if (-not $oracleStable) { throw 'oracle execution identity drifted; retained results do not qualify' }
if (-not $oracleSelectionExact) { throw 'oracle boundary selection was not exactly the accepted three lexical rows' }
exit $oracleExit
