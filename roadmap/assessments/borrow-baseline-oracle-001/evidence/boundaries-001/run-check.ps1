$ErrorActionPreference = 'Stop'
$oracleRun = Join-Path (Get-Location) '.buk/oracle/boundaries-001'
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
if ($oracleFocus.exitCode -ne 0 -or -not $oracleFocus.identityStable -or -not $oracleFocus.selectionExact -or $oracleFocus.resultCounts.attempted -ne 6 -or $oracleFocus.resultCounts.passed -ne 6 -or $oracleFocus.resultCounts.failed -ne 0 -or $oracleFocus.resultCounts.skipped -ne 0) { throw 'check requires the coherent exact6 successful focused window' }
if (Test-Path -LiteralPath (Join-Path $oracleRun 'check.json')) { throw 'check already has an attempt; retain and use a fresh anchor' }
$oracleBefore = Get-OracleIdentity
if (($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -cne ($oracleFocus.identityAfter | ConvertTo-Json -Depth 12 -Compress)) { throw 'check image/source differs from the successful focus' }
$oracleStarted = [DateTime]::UtcNow.ToString('o')
pwsh ./tools/buk.ps1 check 2>&1 | Tee-Object -FilePath (Join-Path $oracleRun 'check.log')
$oracleExit = $LASTEXITCODE
$oracleAfter = Get-OracleIdentity
$oracleStable = ($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -ceq ($oracleAfter | ConvertTo-Json -Depth 12 -Compress)
[ordered]@{ command = 'pwsh ./tools/buk.ps1 check'; startedUtc = $oracleStarted; completedUtc = [DateTime]::UtcNow.ToString('o'); exitCode = $oracleExit; identityStable = $oracleStable; identityBefore = $oracleBefore; identityAfter = $oracleAfter; gateEvidence = 'actual check.log; no guessed architecture/lock/gate counts' } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oracleRun 'check.json') -Encoding utf8NoBOM
if (-not $oracleStable) { throw 'check source/image drifted; recorded result does not qualify' }
exit $oracleExit
