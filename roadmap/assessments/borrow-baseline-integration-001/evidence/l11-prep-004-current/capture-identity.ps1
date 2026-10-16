param(
    [Parameter(Mandatory)][string] $Output,
    [Parameter(Mandatory)][string] $Phase,
    [switch] $BuildSucceeded
)
$ErrorActionPreference = 'Stop'
$base = (Get-Location).Path
function Relative([string] $path) { [IO.Path]::GetRelativePath($base, [IO.Path]::GetFullPath($path)).Replace('\','/') }
function Hash([string] $path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Files([string] $directory) {
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) { return @() }
    @(Get-ChildItem -LiteralPath $directory -File -Recurse | Sort-Object FullName | ForEach-Object { [ordered]@{path=(Relative $_.FullName);sha256=(Hash $_.FullName);bytes=$_.Length} })
}
$ledger = Get-Content roadmap/assessments/borrow-baseline-001/census.json -Raw | ConvertFrom-Json
$inputPaths = @($ledger.sourceFiles.path) + @($ledger.cases.path) + @(git ls-files src lib tools development tests/Buk.Tests tests/corpus tests/borrow-matrix tests/fixtures) + @(
    'roadmap/assessments/borrow-baseline-001/census.json',
    'roadmap/assessments/borrow-baseline-001/census-contract.md',
    'roadmap/assessments/borrow-baseline-001/manifest-retention.json',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-001-request.json',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-001-source-inventory.json',
    'roadmap/assessments/borrow-baseline-integration-001/l11-preparation-002-current-pins.json',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-006-input-inventory.json',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-006-source-inventory.json',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-002.md',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-004.md',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-004-retention.json',
    'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-005-preparation.json',
    'roadmap/assessments/borrow-baseline-integration-001/l11-prep-004-format-and-current-pins.json',
    'roadmap/assessments/borrow-baseline-integration-001/l11-prep-002-format-and-current-pins.json',
    'roadmap/assessments/borrow-baseline-integration-001/evidence/l11-prep-004-current/capture-identity.ps1',
    'roadmap/assessments/borrow-baseline-integration-001/evidence/l11-prep-004-current/execute-l11.ps1',
    'roadmap/assessments/borrow-baseline-integration-001/evidence/l11-prep-004-current/read-run-evidence.ps1'
)
$inputPaths = @($inputPaths | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Sort-Object -Unique)
$head = (git rev-parse HEAD).Trim()
$tree = (git rev-parse 'HEAD^{tree}').Trim()
$changes = @(git status --porcelain=v1)
if ($LASTEXITCODE -ne 0 -or $changes.Count -or $head -cne $env:BUK_BASELINE_SOURCE_COMMIT -or $tree -cne $env:BUK_BASELINE_SOURCE_TREE) { throw 'actual clean source pin drift' }
foreach ($name in @('BUK_PERF_PARITY_CAPTURE','BUK_BORROW_BASELINE_PARITY_CAPTURE','BUK_ORACLE_CONTROL_EXPECTED','DOTNET_PROCESSOR_COUNT')) {
    if (Test-Path "Env:$name") { throw "$name must be absent" }
}
if (-not $env:BUK_BASELINE_REQUEST_COMMAND) { throw 'exact authorized command is missing' }
$testDirectory = 'tests/Buk.Tests/bin/Release/net10.0/win-x64'
$images = Files $testDirectory
$manifestPath = '.buk/compiler/ready-to-run.json'
$selectedCli = $null
if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $selectedCli = [ordered]@{manifestPath=$manifestPath;manifestSha256=(Hash $manifestPath);inputIdentity=$manifest.inputIdentity;directory=(Relative $manifest.directory);images=(Files $manifest.directory);catalogFacts=$manifest.facts;meaning='physical pointer observation; automatic test setup may select a new image; this inventory is not dynamic loaded-assembly evidence'}
}
if ($BuildSucceeded) {
    foreach ($file in @('Buk.Tests.dll','Buk.Tests.deps.json','bukc-host.dll','bukc-host.deps.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $testDirectory $file) -PathType Leaf)) { throw "successful build lacks current physical test/compiler output $file" }
    }
}
$actualPowerShell = (Get-Process -Id $PID).Path
$resolvedPowerShell = (Get-Command pwsh -CommandType Application | Select-Object -First 1).Source
$parserAssembly = [Management.Automation.Language.Parser].Assembly.Location
$identity = [ordered]@{
    phase=$Phase;lease='L11 execution preparation; only a separate ROOT execution GO may run';sourceCommit=$head;tree=$tree;sourceChanges=$false
    buildSucceeded=[bool]$BuildSucceeded;physicalOutputMeaning=$(if($BuildSucceeded){'complete physical Release directory after successful ordinary build; actual loaded test interval is owned by Invoke-Tests/Get-TestRunIdentity and native preposts'}else{'partial or stale outputs only; no current loaded tuple'})
    compilerPath="$testDirectory/bukc-host.dll";assemblyPath="$testDirectory/Buk.Tests.dll";images=$images;selectedCli=$selectedCli
    driverPath='tools/buk.ps1';driverSha256=(Hash 'tools/buk.ps1');harnessStateSha256=(Hash 'tools/harness-state.ps1');matrixDriverSha256=(Hash 'tools/borrow-matrix.ps1')
    captureWrapperSha256=(Hash $PSCommandPath);powerShell=[ordered]@{actualProcessPath=$actualPowerShell;actualProcessSha256=(Hash $actualPowerShell);resolvedCommandPath=$resolvedPowerShell;resolvedCommandSha256=(Hash $resolvedPowerShell);parserAssemblyPath=$parserAssembly;parserAssemblySha256=(Hash $parserAssembly);version=$PSVersionTable.PSVersion.ToString()}
    verificationPolicy=$(if(-not $env:BUK_VERIFY){'Production'}else{$env:BUK_VERIFY});verificationSetting=$env:BUK_VERIFY;runtimeInstrumentation=$env:BUK_RUNTIME_ORACLE
    command=$env:BUK_BASELINE_REQUEST_COMMAND;requestEnvironment=@(Get-ChildItem Env: | Where-Object Name -match '^BUK_' | Sort-Object Name | ForEach-Object {[ordered]@{name=$_.Name;value=$_.Value}})
    inputs=@($inputPaths | ForEach-Object {[ordered]@{path=$_;sha256=(Hash $_)}})
    intervalOwners=@('tools/buk.ps1 Invoke-Tests automatic CLI setup before Get-TestRunIdentity then Assert-TestRunIdentity','NativeBuild scoped observer actual plan/launch/completed or receipt-reused','NativeSupport and PS Get-NativeRunWitness native input/mode/object/executable preposts','BorrowBaselineReplayTests complete25 outcome capture before assertions')
}
[IO.File]::WriteAllText($Output,($identity | ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false))
[ordered]@{phase=$Phase;sourceCommit=$head;tree=$tree;buildSucceeded=[bool]$BuildSucceeded;physicalTestFiles=$images.Count;physicalCliFiles=$(if($null -eq $selectedCli){0}else{@($selectedCli.images).Count});inputs=$inputPaths.Count} | ConvertTo-Json -Compress
