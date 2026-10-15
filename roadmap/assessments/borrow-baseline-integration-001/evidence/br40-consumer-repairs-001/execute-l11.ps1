param(
    [Parameter(Mandatory)][string] $SourceCommit,
    [Parameter(Mandatory)][string] $SourceTree,
    [Parameter(Mandatory)][string] $RequestSha256,
    [Parameter(Mandatory)][string] $ExecutionGoPath,
    [Parameter(Mandatory)][string] $Output
)
# Prepared orchestration only: existing buk.ps1 commands, identity capture and TRX owner.
# No compiler/native runner, verdict parser, formatter or pin mutation lives here.
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$requestPath = Join-Path $root 'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-001-request.json'
$capture = Join-Path $PSScriptRoot 'capture-identity.ps1'
$reader = Join-Path $PSScriptRoot 'read-run-evidence.ps1'
$go = Get-Content -LiteralPath $ExecutionGoPath -Raw | ConvertFrom-Json
if ($go.phase -cne 'ROOT L11 EXECUTION GO' -or $go.sourceCommit -cne $SourceCommit -or $go.sourceTree -cne $SourceTree -or $go.requestSha256 -cne $RequestSha256) { throw 'a matching explicit ROOT execution lease is required' }
if ((Get-FileHash -LiteralPath $requestPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $RequestSha256) { throw 'exact authorized request hash drift' }
$request = Get-Content -LiteralPath $requestPath -Raw | ConvertFrom-Json
if ($request.expectedHarnessRows -ne 94 -or $request.finalReviewRequiredSurfaces.Count -ne 5) { throw 'selection/review population drift' }
foreach ($name in @('BUK_PERF_PARITY_CAPTURE','BUK_BORROW_BASELINE_PARITY_CAPTURE','BUK_ORACLE_CONTROL_EXPECTED','DOTNET_PROCESSOR_COUNT')) {
    if (Test-Path "Env:$name") { throw "$name must be absent" }
}
if ($env:BUK_VERIFY -and $env:BUK_VERIFY -cne 'production') { throw 'the lease is Production only' }
$env:BUK_BASELINE_SOURCE_COMMIT = $SourceCommit
$env:BUK_BASELINE_SOURCE_TREE = $SourceTree
$outputRoot = [IO.Path]::GetFullPath($Output,$root)
if (Test-Path -LiteralPath $outputRoot) { throw 'execution evidence must use a fresh directory' }
New-Item -ItemType Directory -Path $outputRoot | Out-Null
[IO.File]::Copy($PSCommandPath,(Join-Path $outputRoot 'execute-l11-used.ps1'))
[IO.File]::Copy($capture,(Join-Path $outputRoot 'capture-identity-used.ps1'))
[IO.File]::Copy($reader,(Join-Path $outputRoot 'read-run-evidence-used.ps1'))
[IO.File]::Copy($ExecutionGoPath,(Join-Path $outputRoot 'execution-go-original.json'))
$stage = 'initial'
$buildSucceeded = $false
$failure = $null
$children = @{}
$currentChild = $null
$testAttempted = $false
$beforeTrx = @()
$stdoutTask = $null
$stderrTask = $null
function Save([string] $name, $value) { [IO.File]::WriteAllText((Join-Path $outputRoot $name),($value | ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false)) }
function Observe-Owned {
    $all = @(Get-CimInstance Win32_Process)
    do {
        $added = $false
        $liveParents = @($all | Where-Object { $children.ContainsKey([int]$_.ProcessId) -and $children[[int]$_.ProcessId] -eq $_.CreationDate } | ForEach-Object ProcessId)
        foreach ($row in $all) {
            if ($row.ParentProcessId -in $liveParents -and -not $children.ContainsKey([int]$row.ProcessId)) { $children[[int]$row.ProcessId]=$row.CreationDate; $added=$true }
        }
    } while ($added)
    @($all | Where-Object { $children.ContainsKey([int]$_.ProcessId) -and $children[[int]$_.ProcessId] -eq $_.CreationDate })
}
function Capture([string] $boundary) {
    & pwsh $capture -Output (Join-Path $outputRoot "$boundary.json") -Phase $boundary -BuildSucceeded:$buildSucceeded > (Join-Path $outputRoot "$boundary.metadata.stdout.log") 2> (Join-Path $outputRoot "$boundary.metadata.stderr.log")
    if ($LASTEXITCODE -ne 0) { throw "identity capture failed: $boundary" }
}
function Invoke-Stage([string] $name, [string[]] $arguments) {
    $script:stage = $name
    $env:BUK_BASELINE_REQUEST_COMMAND = 'pwsh ./tools/buk.ps1 ' + ($arguments -join ' ')
    Capture "$name-before"
    $started = [DateTime]::UtcNow.ToString('o')
    $start = [Diagnostics.ProcessStartInfo]::new('pwsh')
    $start.WorkingDirectory=$root; $start.UseShellExecute=$false; $start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
    $start.ArgumentList.Add('./tools/buk.ps1')
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $script:currentChild = [Diagnostics.Process]::Start($start)
    $ownedRoot = Get-CimInstance Win32_Process -Filter "ProcessId=$($currentChild.Id)"
    if ($ownedRoot) { $children[$currentChild.Id] = $ownedRoot.CreationDate }
    $script:stdoutTask = $currentChild.StandardOutput.ReadToEndAsync()
    $script:stderrTask = $currentChild.StandardError.ReadToEndAsync()
    while (-not $currentChild.WaitForExit(500)) { $null = Observe-Owned }
    $code = $currentChild.ExitCode
    [IO.File]::WriteAllText((Join-Path $outputRoot "$name.stdout.log"),$stdoutTask.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $outputRoot "$name.stderr.log"),$stderrTask.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
    Save "$name.exit.json" ([ordered]@{command=$env:BUK_BASELINE_REQUEST_COMMAND;arguments=$arguments;startedUtc=$started;completedUtc=[DateTime]::UtcNow.ToString('o');exit=$code})
    if ($name -ceq 'build' -and $code -eq 0) { $script:buildSucceeded=$true }
    Capture "$name-after"
    $before = Get-Content (Join-Path $outputRoot "$name-before.json") -Raw | ConvertFrom-Json
    $after = Get-Content (Join-Path $outputRoot "$name-after.json") -Raw | ConvertFrom-Json
    if (($before.inputs | ConvertTo-Json -Depth 100 -Compress) -cne ($after.inputs | ConvertTo-Json -Depth 100 -Compress)) { throw "$name source/fixture/script inputs changed" }
    if ($name -cne 'build' -and ($before.images | ConvertTo-Json -Depth 100 -Compress) -cne ($after.images | ConvertTo-Json -Depth 100 -Compress)) { throw "$name physical test/compiler/dependency files changed" }
    Save "$name.cli-setup-transition.json" ([ordered]@{before=$before.selectedCli;after=$after.selectedCli;meaning='outer command includes canonical automatic CLI selection before the stable test interval; preserve transition, do not infer stable loaded CLI from this outer envelope';stableIntervalOwner='Invoke-Tests Get-TestRunIdentity/Assert-TestRunIdentity plus actual engine/native request and input preposts'})
    return $code
}
function Retain-TestEvidence {
    $fresh = @(Get-ChildItem (Join-Path $root '.buk/test-results') -Filter '*.trx' -Recurse -File -ErrorAction SilentlyContinue | Where-Object FullName -NotIn $beforeTrx)
    foreach ($file in $fresh) {
        $destination = Join-Path $outputRoot ($file.Directory.Name + '-' + $file.Name)
        if (-not (Test-Path -LiteralPath $destination)) { [IO.File]::Copy($file.FullName,$destination) }
    }
    Save 'test-trx-fresh.json' @($fresh | ForEach-Object {[ordered]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant();bytes=$_.Length}})
    if ($fresh.Count) {
        & $reader -Root $root -Trx @($fresh.FullName) -Assembly (Join-Path $root 'tests/Buk.Tests/bin/Release/net10.0/win-x64/Buk.Tests.dll') -Filter "$($request.filter)" -Output (Join-Path $outputRoot 'test-counts.json') | Out-Host
    }
    return $fresh.Count
}
try {
    $code = Invoke-Stage 'build' @('build')
    if ($code -ne 0) { throw "build failed: $code" }
    $beforeTrx = @(Get-ChildItem (Join-Path $root '.buk/test-results') -Filter '*.trx' -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object FullName)
    Save 'test-trx-before.json' $beforeTrx
    $testAttempted = $true
    $code = Invoke-Stage 'test' @('test','-Filter',"$($request.filter)")
    $freshCount = Retain-TestEvidence
    if ($code -ne 0) { throw "bounded test failed: $code" }
    if (-not $freshCount) { throw 'bounded test produced no fresh authentic TRX' }
    $counts = Get-Content (Join-Path $outputRoot 'test-counts.json') -Raw | ConvertFrom-Json
    if ($counts.executed -ne 94 -or $counts.failed -ne 0 -or $counts.skipped -ne 0) { throw 'actual harness count differs from authorized94; do not widen or repredict' }
    $code = Invoke-Stage 'check' @('check')
    if ($code -ne 0) { throw "check failed: $code" }
} catch {
    $failure = $_.ToString()
    Save 'failure.json' ([ordered]@{stage=$stage;failure=$failure;observedUtc=[DateTime]::UtcNow.ToString('o');selectionWidened=$false;verdictChanged=$false})
} finally {
    if ($currentChild -and -not $currentChild.HasExited) { $currentChild.Kill($true); $currentChild.WaitForExit() }
    if ($stdoutTask) { [IO.File]::WriteAllText((Join-Path $outputRoot "$stage.stdout.log"),$stdoutTask.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false)) }
    if ($stderrTask) { [IO.File]::WriteAllText((Join-Path $outputRoot "$stage.stderr.log"),$stderrTask.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false)) }
    if ($testAttempted -and -not (Test-Path -LiteralPath (Join-Path $outputRoot 'test-counts.json'))) {
        try { $null = Retain-TestEvidence } catch { Save 'test-count-reader-failure.json' ([ordered]@{failure=$_.ToString();meaning='raw TRX retained; rejected counts supply no clearance'}) }
    }
    $owned = @(Observe-Owned)
    Save 'owned-before-cleanup.json' @($owned | Select-Object ProcessId,ParentProcessId,CreationDate,Name,CommandLine)
    foreach ($row in $owned) { Stop-Process -Id $row.ProcessId -Force -ErrorAction SilentlyContinue }
    $remaining = @(Observe-Owned)
    Save 'release.json' ([ordered]@{lease='L11';state=$(if($remaining.Count){'NOT RELEASED: owned processes remain'}else{'RELEASED'});stage=$stage;failed=[bool]$failure;ownedCount=$remaining.Count;owned=@($remaining | Select-Object ProcessId,ParentProcessId,CreationDate,Name,CommandLine);observedUtc=[DateTime]::UtcNow.ToString('o');finalQualification=$false})
    if ($remaining.Count) { $failure = 'owned cleanup is incomplete' }
}
if ($failure) { Write-Error $failure -ErrorAction Continue; exit 1 }
Write-Output 'L11 bounded commands complete; RELEASED. Native outcome counts require the existing retained collection owner; no final qualification.'
exit 0
