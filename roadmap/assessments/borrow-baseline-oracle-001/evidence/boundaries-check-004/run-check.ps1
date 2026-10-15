$ErrorActionPreference = 'Stop'
$oracleRun = Join-Path (Get-Location) '.buk/oracle/boundaries-check-004'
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

$oraclePins = @(
    @{ path='roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-003/index.json'; sha256='17f95f59abbd16fba2a8255dd596620a16744a862926600e4d026c938dee780b' },
    @{ path='roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-byte-witness-003/index.json'; sha256='fb4cbbfe365c50c314a1226be52a7b1d01328f5b4a51da8d9c42a53e603b3d2a' },
    @{ path='roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-003/run.json'; sha256='a6b9bd3fd486e5fbc2dc017e0f36b7587fe9db87785f5bce57b0f57fbe73f73c' },
    @{ path='roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-003/check.json'; sha256='5e1601d57717197c9d32dec9c6c18fd299c7cb7ac094732ad5183e3beebba3e9' },
    @{ path='roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-001/index.json'; sha256='a8b6ceaf5a90cb1cce9fb9c2d21ee749846d9dedf45f6f36157842cbdcb55ca6' },
    @{ path='roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-build-003-001/implementation.patch'; sha256='e924be80e39b6ce90ef06123e7e415ed672a3bfc1797cbe69341d50b21da53c2' }
)
foreach ($oraclePin in $oraclePins) {
    if ((Get-OracleFile $oraclePin.path).sha256 -cne $oraclePin.sha256) { throw ('original execution/retention bytes differ: ' + $oraclePin.path) }
}
$oracleFocus = Get-Content -LiteralPath $oraclePins[2].path -Raw | ConvertFrom-Json
$oracleFailedCheck = Get-Content -LiteralPath $oraclePins[3].path -Raw | ConvertFrom-Json
$oracleNativeIndex = Get-Content -LiteralPath $oraclePins[0].path -Raw | ConvertFrom-Json
$oracleByteIndex = Get-Content -LiteralPath $oraclePins[1].path -Raw | ConvertFrom-Json
if ($oracleFocus.exitCode -ne 0 -or -not $oracleFocus.identityStable -or -not $oracleFocus.selectionExact -or $oracleFocus.resultCounts.attempted -ne 3 -or $oracleFocus.resultCounts.passed -ne 3 -or $oracleFocus.resultCounts.failed -ne 0 -or $oracleFocus.resultCounts.skipped -ne 0 -or $oracleFocus.identityBefore.sourceCommit -cne 'be5a7650f1bc109a9cee0b86b046eb8264556005' -or $oracleFocus.identityBefore.tree -cne '5f46e6dea5ccbf1c98b2e8801e785921ef290f88') { throw 'carried lexical3 is not the authentic stable executed be5 tuple' }
if ($oracleFailedCheck.exitCode -ne 1 -or -not $oracleFailedCheck.identityStable -or $oracleNativeIndex.observations.Count -ne 6 -or $oracleNativeIndex.retainedOrderedObjects.Count -ne 18 -or $oracleByteIndex.executables.Count -ne 6 -or $oracleByteIndex.runtimeImages.Count -ne 32) { throw 'carried result/failed check/actual native image population differs' }
if (Test-Path -LiteralPath (Join-Path $oracleRun 'check.json')) { throw 'fresh check anchor already attempted; never overwrite it' }

function Get-OracleSourceChanges {
    $oracleGitStart = [Diagnostics.ProcessStartInfo]::new((Get-Command git).Source)
    $oracleGitStart.UseShellExecute = $false
    $oracleGitStart.CreateNoWindow = $true
    $oracleGitStart.RedirectStandardOutput = $true
    $oracleGitStart.RedirectStandardError = $true
    foreach ($oracleArgument in @('diff', '--name-only', 'be5a7650f1bc109a9cee0b86b046eb8264556005', 'HEAD')) { $oracleGitStart.ArgumentList.Add($oracleArgument) }
    $oracleGitProcess = [Diagnostics.Process]::Start($oracleGitStart)
    $oracleStdoutTask = $oracleGitProcess.StandardOutput.ReadToEndAsync()
    $oracleStderrTask = $oracleGitProcess.StandardError.ReadToEndAsync()
    $oracleGitProcess.WaitForExit()
    $oracleStdout = $oracleStdoutTask.GetAwaiter().GetResult()
    $oracleStderr = $oracleStderrTask.GetAwaiter().GetResult()
    if ($oracleGitProcess.ExitCode -ne 0) { throw ('source-input comparison failed: ' + $oracleStderr) }
    $oraclePaths = @($oracleStdout -split '\r?\n' | Where-Object { $_ -cne '' })
    if (@($oraclePaths | Where-Object { -not $_.StartsWith('roadmap/assessments/borrow-baseline-oracle-001/', [StringComparison]::Ordinal) }).Count) { throw 'compiler/test/Std/tools/config or other executable input changed; reassess affected scope' }
    [ordered]@{ comparedExecutionSource='be5a7650f1bc109a9cee0b86b046eb8264556005'; actualCurrentSource=(git rev-parse HEAD).Trim(); changes=$oraclePaths; standardError=$oracleStderr; equivalentCompilerTestStdToolsAndOtherExecutionInputs=$true; boundary='every changed Git path is retained Oracle assessment metadata, including exact patch attributes; no execution input changed' }
}

function Get-OracleNativeAssets {
    $oracleAssets = @()
    foreach ($oracleObject in $oracleNativeIndex.retainedOrderedObjects) {
        $oracleAsset = Get-OracleFile $oracleObject.originalPath
        if ($oracleAsset.sha256 -cne $oracleObject.expectedSha256 -or $oracleObject.status -cne 'authentic-bytes-retained') { throw 'original ordered native object changed' }
        $oracleAssets += [ordered]@{ kind='actual-native-object'; observation=$oracleObject.observation; ordinal=$oracleObject.ordinal; path=$oracleAsset.path; sha256=$oracleAsset.sha256 }
    }
    foreach ($oracleExecutable in $oracleByteIndex.executables) {
        $oracleAsset = Get-OracleFile $oracleExecutable.artifact.originalPath
        if ($oracleAsset.sha256 -cne $oracleExecutable.artifact.sha256) { throw 'original native executable changed' }
        $oracleAssets += [ordered]@{ kind='actual-native-executable'; observation=$oracleExecutable.observation; path=$oracleAsset.path; sha256=$oracleAsset.sha256 }
    }
    $oracleAssets
}

$oracleBefore = Get-OracleIdentity
if ($oracleBefore.worktreeStatus.Count) { throw 'check-only qualification requires clean committed source' }
foreach ($oracleField in @('compilerSha256','assemblySha256','driverSha256','verificationPolicy','compilerImage','runtimeImages','toolchain','harness')) {
    if (($oracleBefore[$oracleField] | ConvertTo-Json -Depth 12 -Compress) -cne ($oracleFocus.identityAfter.$oracleField | ConvertTo-Json -Depth 12 -Compress)) { throw ('executed loaded compiler/test/driver/tool image differs: ' + $oracleField) }
}
$oracleSourceBefore = Get-OracleSourceChanges
$oracleNativeBefore = @(Get-OracleNativeAssets)
$oracleBefore | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $oracleRun 'identity-before.json') -Encoding utf8NoBOM
$oracleStarted = [DateTime]::UtcNow.ToString('o')
pwsh ./tools/buk.ps1 check 2>&1 | Tee-Object -FilePath (Join-Path $oracleRun 'check.log')
$oracleExit = $LASTEXITCODE
$oracleAfter = Get-OracleIdentity
$oracleSourceAfter = Get-OracleSourceChanges
$oracleNativeAfter = @(Get-OracleNativeAssets)
$oracleAfter | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $oracleRun 'identity-after.json') -Encoding utf8NoBOM
$oracleStable = ($oracleBefore | ConvertTo-Json -Depth 12 -Compress) -ceq ($oracleAfter | ConvertTo-Json -Depth 12 -Compress)
$oracleNativeStable = ($oracleNativeBefore | ConvertTo-Json -Depth 12 -Compress) -ceq ($oracleNativeAfter | ConvertTo-Json -Depth 12 -Compress)
[ordered]@{ command='pwsh ./tools/buk.ps1 check'; startedUtc=$oracleStarted; completedUtc=[DateTime]::UtcNow.ToString('o'); exitCode=$oracleExit; identityStable=$oracleStable; identityBefore=$oracleBefore; identityAfter=$oracleAfter; sourceInputComparisonBefore=$oracleSourceBefore; sourceInputComparisonAfter=$oracleSourceAfter; originalNativeAssetsBefore=$oracleNativeBefore; originalNativeAssetsAfter=$oracleNativeAfter; originalNativeAssetsStable=$oracleNativeStable; pinnedOriginals=$oraclePins; runtimeReplayed=$false; lexicalSource='be5a7650f1bc109a9cee0b86b046eb8264556005'; lexicalTree='5f46e6dea5ccbf1c98b2e8801e785921ef290f88'; logicalSource='dc67a3374d429ed02a71482d58489ebe4f4d8be8'; logicalTree='980e19b1402502e8545722a082c471504d0e1b15'; gateEvidence='actual check.log/TRX; no guessed gate counts'; qualification='Fresh check on actual new assessment/attribute tree with every execution input/image unchanged. Lexical3/six native observations remain be5; logical3/five observations remain dc67. No reanchored runtime or synthetic6/6 current tuple.' } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oracleRun 'check.json') -Encoding utf8NoBOM
if (-not $oracleStable -or -not $oracleNativeStable) { throw 'check source/image/native artifact drifted; result does not qualify' }
exit $oracleExit

