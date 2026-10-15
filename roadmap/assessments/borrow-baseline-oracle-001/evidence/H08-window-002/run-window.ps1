$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$oracleWindow = Join-Path (Get-Location) '.buk/oracle/H08-window-002'
$oracleTestDirectory = 'tests/Buk.Tests/bin/Release/net10.0/win-x64'
$oracleProject = 'src/Buk.Mir/Buk.Mir.fsproj'
$oracleFixture = 'tests/corpus/fail/memory-safety/call-access-callable-local.buk'
$oraclePatch = '.buk/oracle/call-access-control.patch'
$oracleGitCommands = [Collections.Generic.List[object]]::new()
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

function Invoke-H08Git([string[]] $Arguments) {
    $oracleGitPath = (Get-Command git).Source
    $oracleGitStart = [Diagnostics.ProcessStartInfo]::new($oracleGitPath)
    $oracleGitStart.UseShellExecute = $false
    $oracleGitStart.CreateNoWindow = $true
    $oracleGitStart.RedirectStandardOutput = $true
    $oracleGitStart.RedirectStandardError = $true
    $oracleGitStart.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $oracleGitStart.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($oracleArgument in $Arguments) { $oracleGitStart.ArgumentList.Add($oracleArgument) }
    $oracleGitProcess = [Diagnostics.Process]::new()
    $oracleGitProcess.StartInfo = $oracleGitStart
    try {
        $oracleGitProcess.Start() | Out-Null
        $oracleOutTask = $oracleGitProcess.StandardOutput.ReadToEndAsync()
        $oracleErrorTask = $oracleGitProcess.StandardError.ReadToEndAsync()
        $oracleGitProcess.WaitForExit()
        $oracleStdout = $oracleOutTask.GetAwaiter().GetResult()
        $oracleStderr = $oracleErrorTask.GetAwaiter().GetResult()
        $oracleExit = $oracleGitProcess.ExitCode
    }
    finally { $oracleGitProcess.Dispose() }
    $oracleGitPrefix = Join-Path $oracleWindow ('git-' + $oracleGitCommands.Count.ToString('D2'))
    [IO.File]::WriteAllText(($oracleGitPrefix + '.stdout.log'),$oracleStdout,[Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText(($oracleGitPrefix + '.stderr.log'),$oracleStderr,[Text.UTF8Encoding]::new($false))
    $oracleGitCommands.Add([ordered]@{ tool = Get-OracleFile $oracleGitPath; arguments = $Arguments; exitCode = $oracleExit; stdoutPath = $oracleGitPrefix + '.stdout.log'; stderrPath = $oracleGitPrefix + '.stderr.log'; stdoutSha256 = (Get-FileHash ($oracleGitPrefix + '.stdout.log') -Algorithm SHA256).Hash.ToLowerInvariant(); stderrSha256 = (Get-FileHash ($oracleGitPrefix + '.stderr.log') -Algorithm SHA256).Hash.ToLowerInvariant() })
    $oracleGitCommands.ToArray() | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $oracleWindow 'git-commands.json') -Encoding utf8NoBOM
    if ($oracleStderr.Length) { [Console]::Error.Write($oracleStderr) }
    if ($oracleExit -ne 0) { throw ('git ' + ($Arguments -join ' ') + ' failed: ' + $oracleStderr) }
    # Only actual stdout rows participate in changed-path/source/tree guards; stderr remains authentic diagnostics.
    $oracleStdout -split '\r?\n' | Where-Object { $_.Length -gt 0 }
}

function Save-H08Image([string] $Name) {
    $oracleIdentity = Get-OracleIdentity
    $oracleImageRoot = Join-Path $oracleWindow ('images/' + $Name)
    New-Item -ItemType Directory -Path $oracleImageRoot -Force | Out-Null
    foreach ($oracleModule in $oracleIdentity.compilerImage) {
        $oracleCopy = Join-Path $oracleImageRoot ($oracleModule.name + '.dll')
        Copy-Item -LiteralPath $oracleModule.path -Destination $oracleCopy
        if ((Get-FileHash -LiteralPath $oracleCopy -Algorithm SHA256).Hash.ToLowerInvariant() -cne $oracleModule.sha256) { throw 'compiler image bytes drifted while preserving H08 stage' }
    }
    Copy-Item -LiteralPath (Join-Path $oracleTestDirectory 'Buk.Tests.dll') -Destination (Join-Path $oracleImageRoot 'Buk.Tests.dll')
    Copy-Item -LiteralPath 'tests/Buk.Tests/RuntimeOracleTests.fs' -Destination (Join-Path $oracleImageRoot 'RuntimeOracleTests.fs')
    $oracleIdentity | ConvertTo-Json -Depth 13 | Set-Content -LiteralPath (Join-Path $oracleImageRoot 'identity.json') -Encoding utf8NoBOM
    $oracleIdentity
}

function Assert-H08Fixture {
    if ((Get-FileHash -LiteralPath $oracleFixture -Algorithm SHA256).Hash.ToLowerInvariant() -cne $oracleFixtureHash) { throw 'H08 source bytes changed within the image window' }
    if ((Get-FileHash -LiteralPath 'tests/Buk.Tests/TestHelpers.fs' -Algorithm SHA256).Hash.ToLowerInvariant() -cne $oracleRecipeOwnerHash) { throw 'H08 existing source package recipe owner changed within the window' }
}

function Get-H08GeneratedMainHash([string] $Path) {
    $oracleGeneratedHash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($oracleGeneratedHash -cne $oracleGeneratedMainHash) { throw 'actual helper-generated H08 compiler input differs from the audited original-fixture/driver/recipe linkage' }
    $oracleGeneratedHash
}

function Invoke-H08Step([string] $Name, [string[]] $Arguments) {
    $oracleLog = Join-Path $oracleWindow ($Name + '.log')
    $oracleSource = (@(Invoke-H08Git @('rev-parse','HEAD')))[0].Trim()
    $oracleTree = (@(Invoke-H08Git @('rev-parse','HEAD^{tree}')))[0].Trim()
    Assert-H08Fixture
    $oracleStarted = [DateTime]::UtcNow.ToString('o')
    pwsh @Arguments 2>&1 | Tee-Object -FilePath $oracleLog | Out-Host
    $oracleExit = $LASTEXITCODE
    $oracleAfterSource = (@(Invoke-H08Git @('rev-parse','HEAD')))[0].Trim()
    $oracleAfterTree = (@(Invoke-H08Git @('rev-parse','HEAD^{tree}')))[0].Trim()
    $oracleAfterFixture = (Get-FileHash -LiteralPath $oracleFixture -Algorithm SHA256).Hash.ToLowerInvariant()
    $oracleSteps.Add([ordered]@{ name = $Name; executable = 'pwsh'; arguments = $Arguments; sourceCommit = $oracleSource; tree = $oracleTree; sourceCommitAfter = $oracleAfterSource; treeAfter = $oracleAfterTree; fixtureSha256Before = $oracleFixtureHash; fixtureSha256After = $oracleAfterFixture; startedUtc = $oracleStarted; completedUtc = [DateTime]::UtcNow.ToString('o'); exitCode = $oracleExit; log = $oracleLog; logSha256 = (Get-FileHash -LiteralPath $oracleLog -Algorithm SHA256).Hash.ToLowerInvariant() })
    if ($oracleExit -ne 0) { throw ($Name + ' failed with exit ' + $oracleExit) }
    if ($oracleAfterSource -cne $oracleSource -or $oracleAfterTree -cne $oracleTree -or $oracleAfterFixture -cne $oracleFixtureHash) { throw ($Name + ' source/tree/fixture drifted') }
}

function Require-H08Focus([string] $Directory) {
    $oracleRun = Get-Content -LiteralPath (Join-Path $Directory 'run.json') -Raw | ConvertFrom-Json
    if ($oracleRun.exitCode -ne 0 -or -not $oracleRun.identityStable -or -not $oracleRun.selectionExact -or $oracleRun.resultCounts.attempted -ne 1 -or $oracleRun.resultCounts.passed -ne 1 -or $oracleRun.resultCounts.failed -ne 0 -or $oracleRun.resultCounts.skipped -ne 0) { throw 'H08 requires actual stable exact1/1/0/0' }
    $oracleRun
}

function Require-H08RunImage($Run, $Image, [string] $Commit, [string] $Tree) {
    if ($Run.identityBefore.sourceCommit -cne $Commit -or $Run.identityBefore.tree -cne $Tree -or $Run.identityBefore.compilerSha256 -cne $Image.compilerSha256 -or $Run.identityBefore.assemblySha256 -cne $Image.assemblySha256 -or $Run.identityBefore.driverSha256 -cne $Image.driverSha256 -or $Run.identityBefore.verificationPolicy -cne 'Production') { throw 'H08 focused tuple differs from the committed loaded stage image' }
    Assert-H08Fixture
}

function Save-H08ControlArtifacts {
    # Copy the authentic ordered observations before restoring the compiler image.
    $oracleArtifactRoot = Join-Path $oracleWindow 'artifacts/control'
    New-Item -ItemType Directory -Path $oracleArtifactRoot -Force | Out-Null
    $oracleArtifacts = [Collections.Generic.List[object]]::new()
    $oracleObservations = [Collections.Generic.List[object]]::new()
    foreach ($oracleFile in Get-ChildItem -LiteralPath '.buk/test-artifacts' -Filter 'observation.json' -File -Recurse) {
        $oracleObservation = Get-Content -LiteralPath $oracleFile.FullName -Raw | ConvertFrom-Json
        if ($oracleObservation.anchorId -cne 'oracle-h08-control-002-source' -or $oracleObservation.sourceCommit -cne $oracleControlCommit) { continue }
        $oracleName = $oracleObservation.caseId + '-' + $oracleObservation.instrumentation + '-' + $oracleObservation.inputSha256.Substring(0,12)
        $oracleDestination = Join-Path $oracleArtifactRoot $oracleName
        New-Item -ItemType Directory -Path $oracleDestination | Out-Null
        Copy-Item -LiteralPath $oracleFile.FullName -Destination (Join-Path $oracleDestination 'observation.json')
        foreach ($oracleInput in @('main.executed.buk','buk.toml','emitted.ll','runtime-instrumentation.json','native-link-plan.json','native-link-launch.json','native-link-completed.json','native-link-receipt-reused.json','native-observer-errors.log')) {
            $oracleInputPath = Join-Path $oracleFile.Directory.FullName $oracleInput
            if (Test-Path -LiteralPath $oracleInputPath) { Copy-Item -LiteralPath $oracleInputPath -Destination (Join-Path $oracleDestination $oracleInput) }
        }
        $oracleActualMainHash = Get-H08GeneratedMainHash (Join-Path $oracleDestination 'main.executed.buk')
        $oracleOrdinal = 0
        foreach ($oracleObject in $oracleObservation.objects) {
            $oracleHash = $null
            $oraclePortable = $null
            $oracleStatus = 'absent-before-normal-restoration'
            if (Test-Path -LiteralPath $oracleObject.path) {
                $oracleHash = (Get-FileHash -LiteralPath $oracleObject.path -Algorithm SHA256).Hash.ToLowerInvariant()
                if ($oracleHash -ceq $oracleObject.sha256) {
                    $oraclePortable = Join-Path $oracleDestination ($oracleOrdinal.ToString('D2') + '-' + [IO.Path]::GetFileName($oracleObject.path))
                    Copy-Item -LiteralPath $oracleObject.path -Destination $oraclePortable
                    $oracleStatus = 'authentic-ordered-bytes-retained-before-normal-restoration'
                } else { $oracleStatus = 'current-object-drift-before-normal-restoration' }
            }
            $oracleArtifacts.Add([ordered]@{ mode = $oracleObservation.instrumentation; ordinal = $oracleOrdinal; originalPath = $oracleObject.path; expectedSha256 = $oracleObject.sha256; currentSha256 = $oracleHash; status = $oracleStatus; portablePath = $oraclePortable })
            $oracleOrdinal++
        }
        $oracleExpectedExit = if ($oracleObservation.instrumentation -ceq 'none') { 42 } elseif ($oracleObservation.instrumentation -ceq 'poison-quarantine-v1') { 221 } else { $null }
        $oracleAligned = $oracleObservation.caseId -ceq 'O01-H08' -and $oracleObservation.tree -ceq $oracleControlTree -and $oracleObservation.compilerSha256 -ceq $oracleControlIdentity.compilerSha256 -and $oracleObservation.assemblySha256 -ceq $oracleControlIdentity.assemblySha256 -and $oracleObservation.driverSha256 -ceq $oracleControlIdentity.driverSha256 -and $oracleObservation.inputSha256 -ceq $oracleFixtureHash -and $oracleObservation.verificationPolicy -ceq 'production' -and $oracleObservation.route -ceq 'source' -and $oracleObservation.exitCode -eq $oracleExpectedExit
        $oracleObservations.Add([ordered]@{ mode = $oracleObservation.instrumentation; sourceCommit = $oracleObservation.sourceCommit; tree = $oracleObservation.tree; exitCode = $oracleObservation.exitCode; identityStable = $oracleObservation.identityStable; sourceImageOutcomeAligned = $oracleAligned; originalFixtureSha256 = $oracleFixtureHash; nativeObservationInputMeaning = 'original fixture passed to observeSource'; generatedMainSha256 = $oracleActualMainHash; recipeOwnerSha256 = $oracleRecipeOwnerHash; evidencePath = (Join-Path $oracleDestination 'observation.json'); evidenceSha256 = (Get-FileHash -LiteralPath (Join-Path $oracleDestination 'observation.json') -Algorithm SHA256).Hash.ToLowerInvariant() })
    }
    [ordered]@{ sourceCommit = $oracleControlCommit; tree = $oracleControlTree; observations = $oracleObservations.ToArray(); retainedOrderedObjects = $oracleArtifacts.ToArray(); qualification = 'Genuine control program inputs in observed canonical order; missing/drift remains explicit. Source rejection or failed link never implies native execution.' } | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $oracleArtifactRoot 'index.json') -Encoding utf8NoBOM
    if ($null -ne $oracleControlRun -and ($oracleObservations.Count -ne 2 -or @($oracleObservations | Where-Object { -not $_.identityStable -or -not $_.sourceImageOutcomeAligned }).Count -or @($oracleObservations.mode | Select-Object -Unique).Count -ne 2 -or @($oracleArtifacts | Where-Object status -cne 'authentic-ordered-bytes-retained-before-normal-restoration').Count)) { throw 'successful H08 control lacks two stable aligned native observations or complete ordered object bytes' }
}

function Save-H08NormalArtifacts {
    $oracleArtifactRoot = Join-Path $oracleWindow 'artifacts/normal'
    New-Item -ItemType Directory -Path $oracleArtifactRoot -Force | Out-Null
    $oracleMatches = 0
    foreach ($oracleFile in Get-ChildItem -LiteralPath '.buk/test-artifacts' -Filter 'h08-rejections.json' -File -Recurse) {
        $oracleRejections = @(Get-Content -LiteralPath $oracleFile.FullName -Raw | ConvertFrom-Json)
        if ($oracleRejections.Count -eq 0 -or $oracleRejections[0].anchorId -cne 'oracle-h08-normal-002' -or $oracleRejections[0].sourceCommit -cne $oracleRestoreCommit) { continue }
        $oracleMatches++
        Copy-Item -LiteralPath $oracleFile.FullName -Destination (Join-Path $oracleArtifactRoot 'h08-rejections.json')
        Copy-Item -LiteralPath (Join-Path $oracleFile.Directory.FullName 'src/main.buk') -Destination (Join-Path $oracleArtifactRoot 'main.executed.buk')
        Copy-Item -LiteralPath (Join-Path $oracleFile.Directory.FullName 'buk.toml') -Destination (Join-Path $oracleArtifactRoot 'buk.toml')
        $oracleActualMainHash = Get-H08GeneratedMainHash (Join-Path $oracleArtifactRoot 'main.executed.buk')
        [ordered]@{ originalFixtureSha256 = $oracleFixtureHash; generatedMainSha256 = $oracleActualMainHash; recipeOwnerSha256 = $oracleRecipeOwnerHash; driverSha256 = $oracleRestoreIdentity.driverSha256; rejectionInputMeaning = 'actual helper-generated compiler input'; canonicalVerificationPolicy = 'production'; wrapperVerificationPolicy = 'Production'; sourceCommit = $oracleRestoreCommit; tree = $oracleRestoreTree } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $oracleArtifactRoot 'source-linkage.json') -Encoding utf8NoBOM
        if ($oracleRejections.Count -ne 2 -or @($oracleRejections | Where-Object { $_.tree -cne $oracleRestoreTree -or $_.compilerSha256 -cne $oracleRestoreIdentity.compilerSha256 -or $_.assemblySha256 -cne $oracleRestoreIdentity.assemblySha256 -or $_.driverSha256 -cne $oracleRestoreIdentity.driverSha256 -or $_.inputSha256 -cne $oracleActualMainHash -or $_.verificationPolicy -cne 'production' -or $_.route -cne 'source' -or $_.outcome -cne 'rejected' -or $_.nativeExecuted -or 'SEM202' -cnotin $_.diagnosticIds }).Count -or (@($oracleRejections.instrumentation) -join ',') -cne 'none,poison-quarantine-v1') { throw 'normal H08 rejection records differ from the restored image/generated source or required two canonical production SEM202 modes' }
    }
    if ($oracleMatches -ne 1) { throw 'normal H08 requires one authentic two-mode rejection artifact' }
}

if (@(git status --porcelain).Count) { throw 'H08 window requires clean committed ordinary sources' }
if ((Get-Content -LiteralPath $oracleProject -Raw).Contains('BUK_ORACLE_CALL_ACCESS_CONTROL',[StringComparison]::Ordinal)) { throw 'ordinary Mir project already has the control define' }
if ((Get-FileHash -LiteralPath $oraclePatch -Algorithm SHA256).Hash.ToLowerInvariant() -cne '794274ffaf802027c8fb6f99c2bc85c29bda0a10e002bc98e7030dad15700d35') { throw 'H08 patch bytes differ' }
if (Test-Path -LiteralPath (Join-Path $oracleWindow 'window.json')) { throw 'H08 window already has an attempt; use a fresh coordinated window' }
foreach ($oracleStage in @('.buk/oracle/H08-control-002','.buk/oracle/H08-normal-002')) {
    if (Test-Path -LiteralPath (Join-Path $oracleStage 'run.json')) { throw 'H08 focused stage already has an attempt' }
}
New-Item -ItemType Directory -Path $oracleWindow -Force | Out-Null
$oracleBaseBytes = [IO.File]::ReadAllBytes($oracleProject)
[IO.File]::WriteAllBytes((Join-Path $oracleWindow 'Mir.normal.before.fsproj'),$oracleBaseBytes)
Copy-Item -LiteralPath $oracleFixture -Destination (Join-Path $oracleWindow 'H08.same-source.buk')
$oracleProjectHash = (Get-FileHash -LiteralPath $oracleProject -Algorithm SHA256).Hash.ToLowerInvariant()
$oracleFixtureHash = (Get-FileHash -LiteralPath $oracleFixture -Algorithm SHA256).Hash.ToLowerInvariant()
$oraclePriorAuditPath = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/H08-window-001/restoration-audit.json'
if ((Get-FileHash -LiteralPath $oraclePriorAuditPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne '1c5d318e2e808e7946dd92a03377d97680d4b070b472f16cad2acf515f5831e7') { throw 'prior genuine normal-restoration/source-recipe linkage audit changed' }
$oraclePriorAudit = Get-Content -LiteralPath $oraclePriorAuditPath -Raw | ConvertFrom-Json
$oracleRecipeOwnerHash = (Get-FileHash -LiteralPath 'tests/Buk.Tests/TestHelpers.fs' -Algorithm SHA256).Hash.ToLowerInvariant()
if (-not $oraclePriorAudit.ordinaryRestorationEstablished -or $oracleFixtureHash -cne $oraclePriorAudit.originalFixtureSha256 -or $oracleRecipeOwnerHash -cne $oraclePriorAudit.recipeOwner.sha256) { throw 'original fixture or actual existing helper recipe differs from audited normal input producer' }
$oracleGeneratedMainHash = $oraclePriorAudit.generatedMainSha256
Copy-Item -LiteralPath 'roadmap/assessments/borrow-baseline-oracle-001/evidence/H08-window-001/artifacts/normal/main.executed.buk' -Destination (Join-Path $oracleWindow 'H08.generated-baseline.buk')
Get-H08GeneratedMainHash (Join-Path $oracleWindow 'H08.generated-baseline.buk') | Out-Null
Copy-Item -LiteralPath 'tests/Buk.Tests/TestHelpers.fs' -Destination (Join-Path $oracleWindow 'TestHelpers.recipe-owner.fs')
$oracleBefore = Save-H08Image 'ordinary-before'
if ($oracleBefore.verificationPolicy -cne 'Production') { throw 'H08 requires ordinary Production policy' }
if ($oracleBefore.driverSha256 -cne $oraclePriorAudit.driverSha256) { throw 'H08 source recipe driver differs from the actual audited normal input producer' }
$oracleAcceptedOrdinary = Get-Content -LiteralPath 'roadmap/assessments/borrow-baseline-oracle-001/evidence/L8-004/check.json' -Raw | ConvertFrom-Json
if ($oracleAcceptedOrdinary.exitCode -ne 0 -or -not $oracleAcceptedOrdinary.identityStable -or $oracleBefore.compilerSha256 -cne $oracleAcceptedOrdinary.identityAfter.compilerSha256 -or $oracleBefore.assemblySha256 -cne $oracleAcceptedOrdinary.identityAfter.assemblySha256 -or $oracleBefore.driverSha256 -cne $oracleAcceptedOrdinary.identityAfter.driverSha256) { throw 'H08 requires the actual coherent ordinary L8c compiler/test/driver image' }
if (@(Invoke-H08Git @('diff','--name-only',$oracleAcceptedOrdinary.identityAfter.sourceCommit,'HEAD','--','src','tests','lib','tools')).Count) { throw 'H08 compiler/test/source inputs differ from the ordinary accepted checkpoint' }
$oracleSteps = [Collections.Generic.List[object]]::new()
$oracleRestoreErrors = [Collections.Generic.List[string]]::new()
$oracleControlError = $null
$oracleControlIdentity = $null
$oracleControlRun = $null
$oracleRestoreIdentity = $null
$oracleRestoreRun = $null
$oracleControlCommit = $null
$oracleControlTree = $null
$oracleRestoreCommit = $null
$oracleRestoreTree = $null
$oracleSourcesRestored = $false
$oracleNormalBuildCompleted = $false
$oracleNormalFocusCompleted = $false
$oracleNormalImageMatches = $false
$oracleTreeRestored = $false
$oracleStarted = [DateTime]::UtcNow.ToString('o')
[ordered]@{ status = 'running'; restorationRequired = $true; sourceCommit = $oracleBefore.sourceCommit; tree = $oracleBefore.tree; projectSha256 = $oracleProjectHash; originalFixtureSha256 = $oracleFixtureHash; generatedMainSha256 = $oracleGeneratedMainHash; recipeOwnerSha256 = $oracleRecipeOwnerHash; startedUtc = $oracleStarted } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $oracleWindow 'window.json') -Encoding utf8NoBOM

try {
    Invoke-H08Git @('apply','--check',$oraclePatch) | Out-Host
    Invoke-H08Git @('apply',$oraclePatch) | Out-Host
    $oracleChanged = @(Invoke-H08Git @('diff','--name-only'))
    if ($oracleChanged.Count -ne 1 -or $oracleChanged[0] -cne $oracleProject) { throw 'control patch changed more than the explicit Mir project' }
    Invoke-H08Git @('diff','--',$oracleProject) | Set-Content -LiteralPath (Join-Path $oracleWindow 'actual-control.diff') -Encoding utf8NoBOM
    Copy-Item -LiteralPath $oracleProject -Destination (Join-Path $oracleWindow 'Mir.control.actual.fsproj')
    Invoke-H08Git @('add','--',$oracleProject) | Out-Host
    Invoke-H08Git @('commit','-m','Build isolated H08 callable-access control image','--',$oracleProject) | Out-Host
    $oracleControlCommit = (@(Invoke-H08Git @('rev-parse','HEAD')))[0].Trim()
    $oracleControlTree = (@(Invoke-H08Git @('rev-parse','HEAD^{tree}')))[0].Trim()
    if ($oracleControlTree -ceq $oracleBefore.tree) { throw 'control project/tree did not change' }
    Invoke-H08Step 'control-build' @('./tools/buk.ps1','build')
    $oracleControlIdentity = Save-H08Image 'control'
    $oracleBeforeMir = ($oracleBefore.compilerImage | Where-Object name -ceq 'Buk.Mir').sha256
    $oracleControlMir = ($oracleControlIdentity.compilerImage | Where-Object name -ceq 'Buk.Mir').sha256
    if ($oracleBeforeMir -ceq $oracleControlMir -or $oracleBefore.compilerSha256 -ceq $oracleControlIdentity.compilerSha256) { throw 'control Mir DLL/composite image is not distinct' }
    Invoke-H08Step 'control-test' @('-NoProfile','-File','.buk/oracle/H08-control-002/run-focus.ps1')
    $oracleControlRun = Require-H08Focus '.buk/oracle/H08-control-002'
    Require-H08RunImage $oracleControlRun $oracleControlIdentity $oracleControlCommit $oracleControlTree
    Save-H08Image 'control-after-test' | Out-Null
}
catch {
    $oracleControlError = $_ | Out-String
}
finally {
    try { Save-H08ControlArtifacts }
    catch {
        $oracleRetentionError = $_ | Out-String
        $oracleControlError = (@($oracleControlError,$oracleRetentionError) | Where-Object { $null -ne $_ }) -join [Environment]::NewLine
    }
    # Restore only the explicit project delta, even if any control step failed.
    try {
        [IO.File]::WriteAllBytes($oracleProject,$oracleBaseBytes)
        $oracleSourcesRestored = (Get-FileHash -LiteralPath $oracleProject -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $oracleProjectHash -and (Get-FileHash -LiteralPath $oracleFixture -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $oracleFixtureHash
        if (-not $oracleSourcesRestored) { throw 'normal Mir project/H08 source bytes were not restored' }
        Invoke-H08Git @('add','--',$oracleProject) | Out-Host
        Invoke-H08Git @('commit','--allow-empty','-m','Restore ordinary Mir project after H08 control','--',$oracleProject) | Out-Host
        $oracleRestoreCommit = (@(Invoke-H08Git @('rev-parse','HEAD')))[0].Trim()
        $oracleRestoreTree = (@(Invoke-H08Git @('rev-parse','HEAD^{tree}')))[0].Trim()
        $oracleTreeRestored = $oracleRestoreTree -ceq $oracleBefore.tree
        if (-not $oracleTreeRestored) { $oracleRestoreErrors.Add('Actual restored tree differs from pre-control tree; no public evidence/docs were committed by this script') }
        Copy-Item -LiteralPath $oracleProject -Destination (Join-Path $oracleWindow 'Mir.normal.after.fsproj')
    }
    catch { $oracleRestoreErrors.Add(($_ | Out-String)) }

    # Always attempt the ordinary rebuild after source restoration, including control failures.
    if ($oracleSourcesRestored) {
        try {
            Invoke-H08Step 'normal-restored-build' @('./tools/buk.ps1','build')
            $oracleNormalBuildCompleted = $true
            $oracleRestoreIdentity = Save-H08Image 'ordinary-restored'
            $oracleRestoredMir = ($oracleRestoreIdentity.compilerImage | Where-Object name -ceq 'Buk.Mir').sha256
            $oracleBaseMir = ($oracleBefore.compilerImage | Where-Object name -ceq 'Buk.Mir').sha256
            $oracleNormalImageMatches = $oracleRestoreIdentity.compilerSha256 -ceq $oracleBefore.compilerSha256 -and $oracleRestoredMir -ceq $oracleBaseMir
            if (-not $oracleNormalImageMatches) { throw 'restored ordinary compiler/Mir image differs from pre-control ordinary image' }
            Invoke-H08Step 'normal-restored-test' @('-NoProfile','-File','.buk/oracle/H08-normal-002/run-focus.ps1')
            $oracleRestoreRun = Require-H08Focus '.buk/oracle/H08-normal-002'
            Require-H08RunImage $oracleRestoreRun $oracleRestoreIdentity $oracleRestoreCommit $oracleRestoreTree
            $oracleNormalFocusCompleted = $true
            Save-H08Image 'ordinary-after-rejections' | Out-Null
        }
        catch { $oracleRestoreErrors.Add(($_ | Out-String)) }
        if ($null -ne $oracleRestoreIdentity) {
            try { Save-H08NormalArtifacts }
            catch { $oracleRestoreErrors.Add(($_ | Out-String)) }
        }
    }
    else {
        $oracleRestoreErrors.Add('Normal build cannot run on unrestored source; restoration remains required and the host lease must not be released')
    }
    $oracleRestorationComplete = $oracleSourcesRestored -and $oracleNormalBuildCompleted -and $oracleNormalImageMatches -and $oracleNormalFocusCompleted -and $oracleTreeRestored -and $oracleRestoreErrors.Count -eq 0
    $oracleAccepted = $oracleRestorationComplete -and $null -eq $oracleControlError -and $null -ne $oracleControlRun
    [ordered]@{ status = if ($oracleAccepted) { 'control-and-restoration-complete' } elseif ($oracleRestorationComplete) { 'control-failed-ordinary-restoration-complete' } else { 'restoration-incomplete-hold-host-lease' }; accepted = $oracleAccepted; restorationComplete = $oracleRestorationComplete; releasePermitted = $oracleRestorationComplete; startedUtc = $oracleStarted; completedUtc = [DateTime]::UtcNow.ToString('o'); projectSha256Before = $oracleProjectHash; originalFixtureSha256 = $oracleFixtureHash; generatedMainSha256 = $oracleGeneratedMainHash; recipeOwnerSha256 = $oracleRecipeOwnerHash; priorNormalRecipeAuditSha256 = '1c5d318e2e808e7946dd92a03377d97680d4b070b472f16cad2acf515f5831e7'; observationPolicy = 'production'; wrapperPolicy = 'Production'; before = $oracleBefore; controlCommit = $oracleControlCommit; controlTree = $oracleControlTree; controlIdentity = $oracleControlIdentity; controlRun = $oracleControlRun; controlError = $oracleControlError; restoredCommit = $oracleRestoreCommit; restoredTree = $oracleRestoreTree; actualTreeEqualsBefore = $oracleTreeRestored; restoredSourceBytes = $oracleSourcesRestored; normalBuildCompleted = $oracleNormalBuildCompleted; normalImageMatchesBefore = $oracleNormalImageMatches; normalRejectionsCompleted = $oracleNormalFocusCompleted; restoredIdentity = $oracleRestoreIdentity; restoredRun = $oracleRestoreRun; restorationErrors = $oracleRestoreErrors.ToArray(); steps = $oracleSteps.ToArray(); gitCommands = $oracleGitCommands.ToArray() } | ConvertTo-Json -Depth 18 | Set-Content -LiteralPath (Join-Path $oracleWindow 'window.json') -Encoding utf8NoBOM
}
if (-not $oracleRestorationComplete) { throw 'H08 ordinary restoration is incomplete; do not release the host lease or claim acceptance' }
if (-not $oracleAccepted) { throw 'H08 control failed; ordinary restoration succeeded, but required control acceptance remains open' }
