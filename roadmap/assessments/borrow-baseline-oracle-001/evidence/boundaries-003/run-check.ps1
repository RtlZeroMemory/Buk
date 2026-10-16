$ErrorActionPreference = 'Stop'
$oracleRun = Join-Path (Get-Location) '.buk/oracle/boundaries-003'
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
if ($oracleFocus.exitCode -ne 0 -or -not $oracleFocus.identityStable -or -not $oracleFocus.selectionExact -or $oracleFocus.resultCounts.attempted -ne 3 -or $oracleFocus.resultCounts.passed -ne 3 -or $oracleFocus.resultCounts.failed -ne 0 -or $oracleFocus.resultCounts.skipped -ne 0) { throw 'check requires the coherent exact3 successful lexical delta, with unchanged logical3 on the old tuple' }
if (Test-Path -LiteralPath (Join-Path $oracleRun 'check.json')) { throw 'check already has an attempt; retain and use a fresh anchor' }
$oracleCarriedPath = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-001/index.json'
if ((Get-FileHash -LiteralPath $oracleCarriedPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne 'a8b6ceaf5a90cb1cce9fb9c2d21ee749846d9dedf45f6f36157842cbdcb55ca6') { throw 'old failed6/passed5 packet drifted' }
$oracleCarried = Get-Content -LiteralPath $oracleCarriedPath -Raw | ConvertFrom-Json
if (-not $oracleCarried.identityStable -or -not $oracleCarried.selectionExact -or $oracleCarried.resultCounts.attempted -ne 6 -or $oracleCarried.resultCounts.passed -ne 5 -or $oracleCarried.resultCounts.failed -ne 1 -or $oracleCarried.resultCounts.skipped -ne 0 -or $oracleCarried.failedTests.Count -ne 1 -or -not $oracleCarried.failedTests[0].Contains('boundary: "continue"', [StringComparison]::Ordinal)) { throw 'original failed6/passed5 packet no longer authenticates the three logical-count rows' }
$oracleProof = Get-Content -LiteralPath (Join-Path $oracleRun 'rendering-proof.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $oracleProof.oldDriverPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $oracleProof.oldDriverSha256) { throw 'original executed driver differs from rendering proof' }
$oracleDriver = [IO.File]::ReadAllText((Join-Path (Get-Location) 'tests/Buk.Tests/RuntimeOracleTests.fs'))
$oracleLexical = $oracleDriver.IndexOf($oracleProof.lexicalMarker, [StringComparison]::Ordinal)
if ($oracleLexical -lt 0) { throw 'current lexical source owner missing' }
foreach ($oracleRegion in $oracleProof.regions) {
    $oracleStart = if ($oracleRegion.startMarker -ceq '') { 0 } elseif ($oracleRegion.afterLexical) { $oracleDriver.IndexOf($oracleRegion.startMarker, $oracleLexical, [StringComparison]::Ordinal) } else { $oracleDriver.IndexOf($oracleRegion.startMarker, [StringComparison]::Ordinal) }
    $oracleEnd = if ($oracleRegion.endMarker -ceq '') { $oracleDriver.Length } else { $oracleDriver.IndexOf($oracleRegion.endMarker, $oracleStart, [StringComparison]::Ordinal) }
    if ($oracleStart -lt 0 -or $oracleEnd -le $oracleStart) { throw 'unchanged source proof marker missing' }
    $oracleHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($oracleDriver.Substring($oracleStart, $oracleEnd - $oracleStart)))).ToLowerInvariant()
    if ($oracleHash -cne $oracleRegion.utf8Sha256) { throw ('unchanged source/helper/native rendering differs: ' + $oracleRegion.name) }
}
[xml]$oracleOldTrx = Get-Content -LiteralPath 'roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-001/focus.trx' -Raw
$oracleOldRows = @($oracleOldTrx.SelectNodes('//*[local-name()="UnitTestResult"]'))
foreach ($oracleOldMethod in @(@{name='genuine nonzero System count traps in both runtime modes';rows=1}, @{name='logical leak wins over a real canary collision with a balanced sibling';rows=2})) {
    $oracleLogicalRows = @($oracleOldRows | Where-Object { $_.testName.Contains($oracleOldMethod.name, [StringComparison]::Ordinal) })
    if ($oracleLogicalRows.Count -ne $oracleOldMethod.rows -or @($oracleLogicalRows | Where-Object outcome -cne 'Passed').Count) { throw 'old logical-count rows do not qualify' }
}
if (@($oracleCarried.observations | Where-Object { $_.caseId.StartsWith('O25-', [StringComparison]::Ordinal) }).Count -ne 5) { throw 'old logical-count native observations incomplete' }
if ($oracleCarried.identityBefore.compilerSha256 -cne $oracleFocus.identityBefore.compilerSha256) { throw 'normal compiler image changed; carried evidence requires new affected ownership assessment' }
$oracleBefore = Get-OracleIdentity
if (($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -cne ($oracleFocus.identityAfter | ConvertTo-Json -Depth 12 -Compress)) { throw 'check image/source differs from the successful focus' }
$oracleStarted = [DateTime]::UtcNow.ToString('o')
pwsh ./tools/buk.ps1 check 2>&1 | Tee-Object -FilePath (Join-Path $oracleRun 'check.log')
$oracleExit = $LASTEXITCODE
$oracleAfter = Get-OracleIdentity
$oracleStable = ($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -ceq ($oracleAfter | ConvertTo-Json -Depth 12 -Compress)
[ordered]@{ command = 'pwsh ./tools/buk.ps1 check'; startedUtc = $oracleStarted; completedUtc = [DateTime]::UtcNow.ToString('o'); exitCode = $oracleExit; identityStable = $oracleStable; identityBefore = $oracleBefore; identityAfter = $oracleAfter; gateEvidence = 'actual check.log; no guessed architecture/lock/gate counts'; carriedUnchangedLogical3 = $oracleCarriedPath; carriedSource = $oracleCarried.sourceCommit; carriedTree = $oracleCarried.tree; qualification = 'No synthetic6/6 on current source: fresh lexical3 plus unchanged logical3/five native observations on originaldc67 tuple' } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oracleRun 'check.json') -Encoding utf8NoBOM
if (-not $oracleStable) { throw 'check source/image drifted; recorded result does not qualify' }
exit $oracleExit
