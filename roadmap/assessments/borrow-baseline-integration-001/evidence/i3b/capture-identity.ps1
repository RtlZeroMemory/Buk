param([Parameter(Mandatory)][string] $Output)
$ErrorActionPreference = 'Stop'
$base = (Get-Location).Path
$testDirectory = 'tests/Buk.Tests/bin/Release/net10.0/win-x64'
$manifestPath = '.buk/compiler/ready-to-run.json'
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$cliDirectory = $manifest.directory
$cliHost = Join-Path $cliDirectory 'bukc-host.exe'
function Relative([string] $path) { [IO.Path]::GetRelativePath($base, [IO.Path]::GetFullPath($path)).Replace('\','/') }
function Hash([string] $path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Files([string] $directory) {
    @(Get-ChildItem -LiteralPath $directory -File -Recurse | Sort-Object FullName | ForEach-Object { [ordered]@{ path=(Relative $_.FullName); sha256=(Hash $_.FullName); bytes=$_.Length } })
}
$ledger = Get-Content roadmap/assessments/borrow-baseline-001/census.json -Raw | ConvertFrom-Json
$old = Get-Content .buk/borrow-baseline-integration/i2/before.json -Raw | ConvertFrom-Json
$inputPaths = @($old.inputs.path) + @($ledger.sourceFiles.path) + @($ledger.cases.path) + @(
    'roadmap/assessments/borrow-baseline-001/census.json',
    'roadmap/assessments/borrow-baseline-001/census-contract.md',
    'roadmap/assessments/borrow-baseline-001/manifest-retention.json',
    'roadmap/assessments/borrow-baseline-001/evidence/original-replay-run-manifest-7308e3f5.json',
    'tests/Buk.Tests/BorrowBaselineLedgerTests.fs',
    'tests/Buk.Tests/BorrowBaselineReplayTests.fs',
    'tools/buk.ps1','tools/harness-state.ps1','tools/borrow-matrix.ps1',
    'development/test-affinity.json','tests/Buk.Tests/Buk.Tests.fsproj'
) + @(git ls-files lib)
$inputPaths = @($inputPaths | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Sort-Object -Unique)
$sourceCommit = (git rev-parse HEAD).Trim()
$tree = (git rev-parse 'HEAD^{tree}').Trim()
$changes = @(git status --porcelain=v1)
$identity = [ordered]@{
    phase='provisional';lease='I3b';sourceCommit=$sourceCommit;tree=$tree;sourceChanges=($changes.Count -ne 0)
    compilerPath="$testDirectory/bukc-host.dll";compilerSha256=(Hash "$testDirectory/bukc-host.dll")
    assemblyPath="$testDirectory/Buk.Tests.dll";assemblySha256=(Hash "$testDirectory/Buk.Tests.dll")
    driverPath='tools/buk.ps1';driverSha256=(Hash 'tools/buk.ps1')
    harnessStateSha256=(Hash 'tools/harness-state.ps1');matrixDriverSha256=(Hash 'tools/borrow-matrix.ps1')
    ledgerDriverSha256=(Hash 'tests/Buk.Tests/BorrowBaselineLedgerTests.fs');replayDriverSha256=(Hash 'tests/Buk.Tests/BorrowBaselineReplayTests.fs')
    verificationPolicy= $(if (-not $env:BUK_VERIFY) {'Production'} else {$env:BUK_VERIFY})
    verificationSetting=$env:BUK_VERIFY;routes=@('retained-evidence-consumer','generic-trx','raw-replay-consumer')
    command='pwsh ./tools/buk.ps1 test -Filter "Category=BorrowBaselineLedger|FullyQualifiedName~BorrowBaselineReplayConsumerTests"'
    sourcePinEnvironment=[ordered]@{sourceCommit=$env:BUK_BASELINE_SOURCE_COMMIT;tree=$env:BUK_BASELINE_SOURCE_TREE}
    captureEnvironment=@([ordered]@{name='BUK_PERF_PARITY_CAPTURE';value=$env:BUK_PERF_PARITY_CAPTURE;isUnset=(-not (Test-Path Env:BUK_PERF_PARITY_CAPTURE))},[ordered]@{name='BUK_BORROW_BASELINE_PARITY_CAPTURE';value=$env:BUK_BORROW_BASELINE_PARITY_CAPTURE;isUnset=(-not (Test-Path Env:BUK_BORROW_BASELINE_PARITY_CAPTURE))})
    requestEnvironment=@(Get-ChildItem Env: | Where-Object Name -match '^BUK_' | Sort-Object Name | ForEach-Object {[ordered]@{name=$_.Name;value=$_.Value}})
    images=(Files $testDirectory)
    selectedCli=[ordered]@{manifestPath=$manifestPath;manifestSha256=(Hash $manifestPath);inputIdentity=$manifest.inputIdentity;policy=$manifest.facts.policy;directory=(Relative $cliDirectory);compilerPath=(Relative (Join-Path $cliDirectory 'bukc-host.dll'));compilerSha256=(Hash (Join-Path $cliDirectory 'bukc-host.dll'));hostPath=(Relative $cliHost);hostSha256=(Hash $cliHost);images=(Files $cliDirectory);catalogFacts=$manifest.facts}
    inputs=@($inputPaths | ForEach-Object {[ordered]@{path=$_;sha256=(Hash $_)}})
}
if ($identity.sourceChanges) { throw 'source changed before qualifying I3b boundary' }
if ($identity.sourceCommit -cne $env:BUK_BASELINE_SOURCE_COMMIT -or $identity.tree -cne $env:BUK_BASELINE_SOURCE_TREE) { throw 'source pin environment drift' }
if (@($identity.captureEnvironment | Where-Object {-not $_.isUnset}).Count) { throw 'parity capture is set' }
[IO.File]::WriteAllText((Join-Path $base $Output), ($identity | ConvertTo-Json -Depth 100), [Text.UTF8Encoding]::new($false))
[ordered]@{sourceCommit=$sourceCommit;tree=$tree;loadedCompiler=$identity.compilerSha256;testAssembly=$identity.assemblySha256;selectedCliCompiler=$identity.selectedCli.compilerSha256;selectedCliHost=$identity.selectedCli.hostSha256;testImages=$identity.images.Count;cliImages=$identity.selectedCli.images.Count;inputs=$identity.inputs.Count} | ConvertTo-Json -Compress
