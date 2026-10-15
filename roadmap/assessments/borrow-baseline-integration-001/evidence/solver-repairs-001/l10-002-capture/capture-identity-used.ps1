param([Parameter(Mandatory)][string] $Output, [Parameter(Mandatory)][ValidateSet('capture','ordinary','check')][string] $Phase)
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
$old = Get-Content .buk/borrow-baseline-integration/i3b/before.json -Raw | ConvertFrom-Json
$inputPaths = @($old.inputs.path) + @($ledger.sourceFiles.path) + @($ledger.cases.path) + @(
    'roadmap/assessments/borrow-baseline-001/census.json',
    'roadmap/assessments/borrow-baseline-001/census-contract.md',
    'roadmap/assessments/borrow-baseline-001/manifest-retention.json',
    'roadmap/assessments/borrow-baseline-001/evidence/original-replay-run-manifest-7308e3f5.json',
    'tests/Buk.Tests/BorrowBaselineLedgerTests.fs',
    'tests/Buk.Tests/BorrowBaselineReplayTests.fs',
    'tools/buk.ps1','tools/harness-state.ps1','tools/borrow-matrix.ps1',
    'development/test-affinity.json','tests/Buk.Tests/Buk.Tests.fsproj',
    'tools/compile-scale.ps1','tests/Buk.Tests/SummaryProductionTests.fs',
    'tests/Buk.Tests/MirQueryFamilyTests.fs','tests/Buk.Tests/BorrowBaselineProductionTests.fs',
    'roadmap/assessments/borrow-baseline-measurements-001/methodology.md',
    'tests/Buk.Tests/DenseParityTests.fs',
    'tests/fixtures/perf-parity/borrow-baseline-live.json',
    'tests/fixtures/perf-parity/t3-7.json','tests/fixtures/perf-parity/t4-4.json',
    'roadmap/assessments/borrow-baseline-integration-001/solver-overlap-reconciliation.json',
    'roadmap/assessments/borrow-baseline-integration-001/solver-repair-original-retention.json',
    'roadmap/assessments/borrow-baseline-solver-evidence-001/consumer-records.json',
    'roadmap/assessments/borrow-baseline-solver-evidence-001/evidence/experiments-results.json',
    'roadmap/assessments/borrow-baseline-solver-evidence-001/evidence/phases/c05-overlap-control.txt',
    'roadmap/assessments/borrow-baseline-integration-001/msr5-capture-reconciliation.json',
    '.buk/borrow-baseline-integration/solver-repairs-001/capture-identity.ps1'
) + @(git ls-files lib tests/fixtures/borrow-baseline-measurements)
$inputPaths = @($inputPaths | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Sort-Object -Unique)
$sourceCommit = (git rev-parse HEAD).Trim()
$tree = (git rev-parse 'HEAD^{tree}').Trim()
$changes = @(git status --porcelain=v1)
$actualPowerShell = (Get-Process -Id $PID).Path
$resolvedPowerShell = (Get-Command pwsh -CommandType Application | Select-Object -First 1).Source
$parserAssembly = [Management.Automation.Language.Parser].Assembly.Location
$identity = [ordered]@{
    phase='provisional';lease='SSR1-3';selectionPhase=$Phase;sourceCommit=$sourceCommit;tree=$tree;sourceChanges=($changes.Count -ne 0)
    compilerPath="$testDirectory/bukc-host.dll";compilerSha256=(Hash "$testDirectory/bukc-host.dll")
    assemblyPath="$testDirectory/Buk.Tests.dll";assemblySha256=(Hash "$testDirectory/Buk.Tests.dll")
    driverPath='tools/buk.ps1';driverSha256=(Hash 'tools/buk.ps1')
    harnessStateSha256=(Hash 'tools/harness-state.ps1');matrixDriverSha256=(Hash 'tools/borrow-matrix.ps1')
    scaleDriverSha256=(Hash 'tools/compile-scale.ps1');captureWrapperSha256=(Hash '.buk/borrow-baseline-integration/solver-repairs-001/capture-identity.ps1')
    powerShell=[ordered]@{actualProcessPath=$actualPowerShell;actualProcessSha256=(Hash $actualPowerShell);resolvedCommandPath=$resolvedPowerShell;resolvedCommandSha256=(Hash $resolvedPowerShell);parserAssemblyPath=$parserAssembly;parserAssemblySha256=(Hash $parserAssembly);version=$PSVersionTable.PSVersion.ToString()}
    ledgerDriverSha256=(Hash 'tests/Buk.Tests/BorrowBaselineLedgerTests.fs');replayDriverSha256=(Hash 'tests/Buk.Tests/BorrowBaselineReplayTests.fs')
    verificationPolicy= $(if (-not $env:BUK_VERIFY) {'Production'} else {$env:BUK_VERIFY})
    verificationSetting=$env:BUK_VERIFY;routes=@('raw-contract Relations.solve DenseParity','in-process CompilerSession production source','independent Paranoid SemanticGeneric admission','compiler-free ledger reconciliation','check')
    command= $env:BUK_BASELINE_REQUEST_COMMAND
    sourcePinEnvironment=[ordered]@{sourceCommit=$env:BUK_BASELINE_SOURCE_COMMIT;tree=$env:BUK_BASELINE_SOURCE_TREE}
    captureEnvironment=@([ordered]@{name='BUK_PERF_PARITY_CAPTURE';value=$env:BUK_PERF_PARITY_CAPTURE;isUnset=(-not (Test-Path Env:BUK_PERF_PARITY_CAPTURE))},[ordered]@{name='BUK_BORROW_BASELINE_PARITY_CAPTURE';value=$env:BUK_BORROW_BASELINE_PARITY_CAPTURE;isUnset=(-not (Test-Path Env:BUK_BORROW_BASELINE_PARITY_CAPTURE))})
    requestEnvironment=@(Get-ChildItem Env: | Where-Object Name -match '^BUK_' | Sort-Object Name | ForEach-Object {[ordered]@{name=$_.Name;value=$_.Value}})
    images=(Files $testDirectory)
    selectedCli=[ordered]@{manifestPath=$manifestPath;manifestSha256=(Hash $manifestPath);inputIdentity=$manifest.inputIdentity;policy=$manifest.facts.policy;directory=(Relative $cliDirectory);compilerPath=(Relative (Join-Path $cliDirectory 'bukc-host.dll'));compilerSha256=(Hash (Join-Path $cliDirectory 'bukc-host.dll'));hostPath=(Relative $cliHost);hostSha256=(Hash $cliHost);images=(Files $cliDirectory);catalogFacts=$manifest.facts}
    inputs=@($inputPaths | ForEach-Object {[ordered]@{path=$_;sha256=(Hash $_)}})
}
if ($identity.sourceChanges) { throw 'source changed before qualifying solver repair boundary' }
if ($identity.sourceCommit -cne $env:BUK_BASELINE_SOURCE_COMMIT -or $identity.tree -cne $env:BUK_BASELINE_SOURCE_TREE) { throw 'source pin environment drift' }
if (Test-Path Env:BUK_PERF_PARITY_CAPTURE) { throw 'historical parity capture must be unset' }
if ($Phase -eq 'capture') {
    if ($env:BUK_BORROW_BASELINE_PARITY_CAPTURE -cne '1') { throw 'dedicated baseline capture was not explicitly set' }
} elseif (Test-Path Env:BUK_BORROW_BASELINE_PARITY_CAPTURE) { throw 'dedicated capture must be unset for ordinary/check' }
if (-not $identity.command) { throw 'exact authorized command is missing' }
[IO.File]::WriteAllText((Join-Path $base $Output), ($identity | ConvertTo-Json -Depth 100), [Text.UTF8Encoding]::new($false))
[ordered]@{sourceCommit=$sourceCommit;tree=$tree;loadedCompiler=$identity.compilerSha256;testAssembly=$identity.assemblySha256;selectedCliCompiler=$identity.selectedCli.compilerSha256;selectedCliHost=$identity.selectedCli.hostSha256;testImages=$identity.images.Count;cliImages=$identity.selectedCli.images.Count;inputs=$identity.inputs.Count} | ConvertTo-Json -Compress
