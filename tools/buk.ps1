#!/usr/bin/env pwsh
# Buk repository harness: the single command entry point (`pwsh ./tools/buk.ps1 help`).
# This file holds the commands, repository checks (doctor, truth, Markdown links,
# architecture), workspace operations and validation-profile execution;
# harness-state.ps1 holds identity, build, evidence, review and publication gates;
# harness-train.ps1 holds the merge train.
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('help', 'context', 'slice-start', 'slice-pr', 'identity', 'build', 'test', 'format', 'check',
        'validate', 'land', 'publish', 'slot', 'grants', 'locks', 'scalars', 'truth', 'doctor', 'clean', 'restore', 'harness-test',
        'measure', 'scale', 'trx-summary', 'numeric-policy', 'linux-test', 'profile-step', 'train-enqueue', 'train-leave', 'train-status', 'train', 'fuzz')]
    [string] $Command = 'help',
    [switch] $Check,            # format/numeric-policy: verify only
    [switch] $Locked,           # restore: lock-file mode
    [switch] $Full,             # build: authoritative locked restore plus full rebuild
    [switch] $UserCompiler,     # build: also publish the incremental ReadyToRun user image
    [string] $Filter,
    [string] $Slice,            # test/linux-test: xUnit Slice trait (slice-start also accepts it as the ID)
    [switch] $FullSuite,
    [switch] $Affected,         # test: filter from paths changed since merge-base(HEAD, origin/main)
    [switch] $AllowFullSuite,   # test -Affected: run everything when a changed path cannot be narrowed
    [string] $VerifyShadow,     # test -Filter/-Slice: run under BUK_VERIFY=shadow and write the later-only rejections here
    [string] $SliceId,
    [switch] $DryRun,           # slice-pr
    [switch] $Fetch,            # context
    [switch] $Apply,            # clean: delete (default is a dry run)
    [ValidateRange(1, 876000)] [int] $RetentionHours = 72,
    [switch] $Measure,          # clean: also sum eligible sizes
    [switch] $Strict,           # numeric-policy
    [switch] $WithCompiler,     # harness-test
    [ValidateSet('native', 'session')] [string] $Mode,
    [switch] $Requests,         # measure session: fresh requests in one retained compiler session
    [string] $EditMember,       # measure session -Requests: package member to replace
    [string] $EditSource,       # measure session -Requests: frozen replacement file
    [string] $Manifest,
    [ValidateSet('baseline', 'development', 'o2', 'o3', 'size', 'size-aggressive')] [string] $Optimization,
    [ValidateSet('baseline', 'development', 'o2', 'o3', 'size', 'size-aggressive')] [string] $BaselineOptimization = 'baseline',
    [string] $BuildOut,
    [int[]] $Sizes,             # scale: program sizes in lines (default 1000, 5000, 20000, 50000)
    [ValidateRange(1, 20)] [int] $Repeat = 3,   # scale: interleaved rounds
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,   # scale: generator seed
    [switch] $SkipRust,         # scale
    [switch] $SkipBsum,         # scale
    [switch] $SessionEdits,     # scale: supplemental edited retained-session comparison
    [switch] $OrdinaryBuilds,   # scale: time the actual build command, without LLVM dumps/runtime
    [switch] $ViaHost,          # scale: measure the client against a warmed compile host (plan §6 M3)
    [switch] $Trace,            # measure/scale: diagnostic profiles only, never speed ratios
    [string] $BaselineCompiler, # scale: historical compiler, interleaved with the verified candidate
    [ValidateSet('scale', 'bsum', 'rift', 'weave', 'std', 'pathology', 'borrow')] [string[]] $Workloads = @('scale', 'bsum'),
    [ValidateRange(0, 1024)] [int[]] $LoanCounts,     # scale borrow: requested view results (default 8,32,64)
    [ValidateRange(1, 128)] [int[]] $SummaryMembers, # scale borrow: ring/chain declarations (default 2,8,32)
    [ValidateRange(1, 1000000)] [int[]] $PathologyStatements,   # scale pathology: let statements per function and shape (default 8000)
    [switch] $PathologyGrowth,  # scale pathology: counts 1000/2000/4000/8000 and growth exponents
    [string] $Trx,              # trx-summary: the xUnit TRX to summarize
    [string] $Target,           # fuzz: relation, borrow-program or bki-relation
    [string] $Control,          # fuzz: a control of tests/fuzz/controls/controls.json
    [ValidateRange(0, 100000000)] [int] $Cases = 0,      # fuzz: case budget
    [ValidateRange(0, 604800)] [int] $Seconds = 0,       # fuzz: time budget
    [string] $Step,             # profile-step (internal)
    [string] $Profile,          # validate/profile-step: a profile of development/agent-workflow-profiles.json
    [string] $Output,
    [string] $ReviewReport,
    [string] $Receipt,
    [string] $Message,
    [switch] $Rebase,           # land: rebase onto origin/main with review/evidence carry-over
    [ValidateRange(0, 10080)] [int] $WaitMinutes = 240   # validate/land -Rebase: wait for the S3 slot
)

$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = Split-Path -Parent $PSScriptRoot
$script:SlotWaitMinutes = $WaitMinutes
. (Join-Path $PSScriptRoot 'harness-state.ps1')
. (Join-Path $PSScriptRoot 'harness-train.ps1')
$script:SdkVersion = '10.0.303'
$script:CanonicalStates = @('designed-foundation-required', 'designed-implement-later', 'ready', 'implementation-active', 'implemented', 'validated')
$script:RequiredArchitectureIds = @(
    'source-text', 'lexer', 'lossless-syntax-parser', 'package-loader', 'query-executor', 'binder-typechecker', 'hir',
    'relation-solver', 'mir', 'projection-bki', 'abi-layout', 'llvm-backend', 'diagnostics', 'compiler-service',
    'terminal-linker-adapter', 'meta-semantic-owner', 'ffi-semantic-owner'
)
# Validation steps with a route in Invoke-Step; profiles may use only these.
$script:ProfileSteps = @('doctor', 'truth', 'harness-self-test', 'format-check', 'release-build', 'tests', 'architecture', 'native-run', 'numeric-policy', 'lock-check', 'linux-native', 'diff-check')
# Steps that neither build nor produce test evidence. In a profile with 'tests'
# they run as isolated child processes concurrently with the suite. The harness
# self-test works in generated fixture repositories; its one real test run reads the
# verified build and leaves no evidence in the record (C10, ruling CO-R19), so it
# adds no serial time to an S3.
$script:ConcurrentProfileSteps = @('truth', 'harness-self-test', 'architecture', 'numeric-policy', 'lock-check', 'diff-check')

# ---- Help ----

# One row per command; the self-test keeps this table equal to the -Command ValidateSet.
$script:CommandHelp = @(
    @{ group = 'session'; command = 'context'; text = 'Briefing: branch, origin/main, slice, changed paths, review tier, affected tests, specs.'; example = 'context [-Fetch]' }
    @{ group = 'session'; command = 'slice-start'; text = 'Create ../Buk-worktrees/<id> on slice/<id> from fetched origin/main.'; example = 'slice-start -SliceId SCALAR-001' }
    @{ group = 'session'; command = 'slice-pr'; text = 'Push the slice branch and open (or show) its draft PR.'; example = 'slice-pr [-DryRun]' }
    @{ group = 'session'; command = 'identity'; text = 'Print the candidate identity, changed paths and review tier for the review JSON.'; example = 'identity' }
    @{ group = 'inner loop'; command = 'build'; text = 'Verified Release IL build; -Full forces locked restore + rebuild; -UserCompiler also publishes incremental ReadyToRun.'; example = 'build [-Full] [-UserCompiler]' }
    @{ group = 'inner loop'; command = 'test'; text = 'Run tests: -Affected (changed paths), -Filter/-Slice, or -FullSuite; -VerifyShadow <out.json> lists later-only MIR rejections.'; example = 'test -Affected | test -Filter "Category=Corpus" [-VerifyShadow out.json]' }
    @{ group = 'inner loop'; command = 'format'; text = 'Format F# with the pinned Fantomas (-Check verifies only).'; example = 'format [-Check]' }
    @{ group = 'inner loop'; command = 'check'; text = 'Pre-review checkpoint: truth, format -Check, build, architecture, locks, scalars, diff --check.'; example = 'check' }
    @{ group = 'gates'; command = 'validate'; text = 'S3: run one profile for the reviewed candidate and write its receipt (holds the S3 slot).'; example = 'validate -Profile stdlib-core -ReviewReport .buk/reviews/<id>/review.json [-WaitMinutes 240]' }
    @{ group = 'gates'; command = 'land'; text = 'Fast-forward origin/main to the validated slice branch; -Rebase first rebases with review/evidence carry-over.'; example = 'land -Receipt .buk/receipts/<profile>/<base>-<digest>.json [-Rebase [-WaitMinutes 240]]' }
    @{ group = 'gates'; command = 'publish'; text = 'Commit and push a validated candidate on local main.'; example = 'publish -Receipt <receipt.json> -Message "<outcome>"' }
    @{ group = 'gates'; command = 'train-enqueue'; text = 'Queue this reviewed slice branch for the merge train (entry gate: check, or truth and diff-check for docs).'; example = 'train-enqueue -Profile stdlib-core -ReviewReport .buk/reviews/<id>/review.json' }
    @{ group = 'gates'; command = 'train-leave'; text = 'Take this slice branch (or -SliceId) out of the train queue.'; example = 'train-leave [-SliceId <ID>]' }
    @{ group = 'gates'; command = 'train-status'; text = 'Show the train queue, its members and the S3 slot.'; example = 'train-status' }
    @{ group = 'gates'; command = 'train'; text = 'Stack the queue on origin/main, run one full S3 on the combined tree and land the stack (holds the S3 slot).'; example = 'train [-WaitMinutes 240]' }
    @{ group = 'gates'; command = 'slot'; text = "Show who holds this clone's S3 slot (validate of a building profile waits for it)."; example = 'slot' }
    @{ group = 'gates'; command = 'locks'; text = 'Verify every tracked buk.lock against its resolved graph (-Apply regenerates stale ones).'; example = 'locks [-Apply]' }
    @{ group = 'gates'; command = 'scalars'; text = 'Verify lib/Std.Kernel/src/scalars.buk against tools/generate-scalars.ps1 (-Apply regenerates it).'; example = 'scalars [-Apply]' }
    @{ group = 'gates'; command = 'grants'; text = 'Issue the PRJ032 authority grants for lib (strict numeric policy), then prepare every lib package into the library store; or grant one tracked manifest.'; example = 'grants [-Manifest dogfood/Rift/buk.toml]' }
    @{ group = 'maintenance'; command = 'truth'; text = 'Check status ledgers, profiles and Markdown links/anchors.'; example = 'truth' }
    @{ group = 'maintenance'; command = 'doctor'; text = 'Check PowerShell, SDK pin, NuGet sources, git and linker.'; example = 'doctor' }
    @{ group = 'maintenance'; command = 'clean'; text = 'List (-Apply: delete) old generated test and Linux lane directories.'; example = 'clean [-Apply] [-RetentionHours 72] [-Measure]' }
    @{ group = 'maintenance'; command = 'restore'; text = 'Restore tools and packages; without -Locked lock files may change.'; example = 'restore [-Locked]' }
    @{ group = 'maintenance'; command = 'harness-test'; text = 'Harness self-tests (-WithCompiler adds real-compiler fixtures).'; example = 'harness-test [-WithCompiler]' }
    @{ group = 'tools'; command = 'measure'; text = 'Time one compiler invocation; -Mode session -Requests also records fresh-request operation latency in a retained session.'; example = 'measure -Mode native -Manifest <buk.toml> -Output <sample.json> [-Optimization o2] [-BuildOut <dir>] | measure -Mode session -Requests -Manifest <buk.toml> -Output <sample.json>' }
    @{ group = 'tools'; command = 'scale'; text = 'Compiler workflows: bsum/Rift/Weave cold, dependency-warm, unchanged, private/public edits and facts; private Std.Kernel edit and prepared Std (std); chained/independent/generic statement growth (pathology); shared-view loan widths and genuine summary rings with controls (borrow). Borrow/pathology are cold one-shot only; measure -Trace supplies separate diagnostic traces. Supplementary generated Buk/Rust scaling and retained sessions; private caches and optional historical compiler.'; example = 'scale [-Workloads scale,bsum,rift,weave,std,pathology,borrow] [-ViaHost] [-Sizes 1000,5000] [-PathologyStatements 1000,8000 | -PathologyGrowth] [-LoanCounts 8,32,64] [-SummaryMembers 2,8,32] [-Repeat 3] [-Seed 1] [-Output <run directory>] [-SkipRust] [-SkipBsum] [-SessionEdits] [-BaselineCompiler <bukc>]' }
    @{ group = 'tools'; command = 'fuzz'; text = 'Borrow fuzz (BORROW-CORE-001 T2.14): a recorded soak of one target on the verified build, or one negative control (a tracked patch built into a private image) that must be detected within the case budget.'; example = 'fuzz -Target relation|borrow-program|bki-relation -Cases <n> -Seconds <s> [-Seed 1] [-Output <dir>] | fuzz -Control <name> -Cases <n> -Seconds <s>' }
    @{ group = 'tools'; command = 'trx-summary'; text = 'Summarize an xUnit TRX: wall, test-seconds, concurrency per minute, classes, corpus by mode (plan §6 M4).'; example = 'trx-summary -Trx <run.trx> -Output <summary.json>' }
    @{ group = 'tools'; command = 'numeric-policy'; text = 'Numeric-policy report for lib (-Strict), or -Check an existing report.'; example = 'numeric-policy [-Strict] [-Output <report.json>] | numeric-policy -Check -Output <report.json>' }
    @{ group = 'tools'; command = 'linux-test'; text = 'Build and test a committed copy of the candidate in the pinned Linux container.'; example = 'linux-test -Slice native' }
    @{ group = 'other'; command = 'help'; text = 'Show this command list (default).'; example = 'help' }
    @{ group = 'other'; command = 'profile-step'; text = 'Internal: one isolated validation step (validate runs these next to the tests).'; example = 'profile-step -Step truth -Profile stdlib-core -Output <record.json>' }
)

function Show-Help {
    Write-Output 'Buk repository harness: pwsh ./tools/buk.ps1 <command> [options]'
    Write-Output 'Run it from inside (normally the root of) the worktree whose tools/buk.ps1 you invoke; it refuses any other worktree, and a directory outside every worktree (one root per invocation).'
    foreach ($group in @('session', 'inner loop', 'gates', 'maintenance', 'tools', 'other')) {
        Write-Output "`n${group}:"
        foreach ($row in @($script:CommandHelp | Where-Object { $_.group -eq $group })) {
            Write-Output ('  {0,-15} {1}' -f $row.command, $row.text)
            Write-Output ('  {0,-15}   e.g. pwsh ./tools/buk.ps1 {1}' -f '', $row.example)
        }
    }
}

# ---- Doctor and truth ----

function Get-LinkerCommand {
    foreach ($candidate in $(if ($IsWindows) { @('lld-link') } else { @('cc', 'clang', 'gcc') })) {
        $found = Get-Command $candidate -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) { return $found }
    }
    return $null
}

# Toolchain facts bound into build stamps and receipts.
function Get-ToolchainReceipt {
    $linker = Get-LinkerCommand
    $kitRoot = if ($IsWindows -and ${env:ProgramFiles(x86)}) { Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/Lib' } else { $null }
    $kernel32 = if ($kitRoot -and (Test-Path -LiteralPath $kitRoot)) {
        Get-ChildItem -LiteralPath $kitRoot -Directory | Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'um/x64/kernel32.lib' } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }
    return [ordered]@{
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
        pwsh = $PSVersionTable.PSVersion.ToString()
        dotnet = (& dotnet --version | Select-Object -First 1)
        git = (& git --version | Select-Object -First 1)
        linker = if ($linker) { $linker.Name } else { $null }
        linkerVersion = if ($linker) { (& $linker.Source --version 2>$null | Select-Object -First 1) } else { $null }
        kernel32 = if ($kernel32) { [ordered]@{ path = $kernel32; sha256 = (Get-FileHash -LiteralPath $kernel32 -Algorithm SHA256).Hash } } else { $null }
    }
}

function Get-DoctorErrors([string] $Root = $script:RepositoryRoot, [switch] $PolicyOnly, [switch] $LinkerUnavailable) {
    $errors = [Collections.Generic.List[string]]::new()
    if (-not (Test-Path -LiteralPath (Join-Path $Root '.git'))) { $errors.Add('repository root has no .git') }
    if ($PSVersionTable.PSVersion.Major -lt 7) { $errors.Add('PowerShell 7 or newer is required') }
    $globalPath = Join-Path $Root 'global.json'
    if (-not (Test-Path -LiteralPath $globalPath)) { $errors.Add('missing global.json') }
    else {
        try {
            $global = Read-Json $globalPath
            if ($global.sdk.version -ne $script:SdkVersion) { $errors.Add("global.json must pin exact SDK $($script:SdkVersion), found '$($global.sdk.version)'") }
            if ($global.sdk.rollForward -ne 'latestPatch') { $errors.Add('global.json rollForward must be latestPatch') }
            if ($global.sdk.allowPrerelease -ne $false) { $errors.Add('global.json must set allowPrerelease=false') }
        }
        catch { $errors.Add($_.Exception.Message) }
    }
    $nugetPath = Join-Path $Root 'NuGet.Config'
    if (-not (Test-Path -LiteralPath $nugetPath)) { $errors.Add('missing NuGet.Config') }
    else {
        try {
            [xml] $nuget = Get-Content -Raw -LiteralPath $nugetPath
            $sources = @($nuget.configuration.packageSources.ChildNodes | Where-Object NodeType -EQ Element)
            $adds = @($sources | Where-Object Name -EQ 'add')
            if (@($sources | Where-Object Name -EQ 'clear').Count -ne 1) { $errors.Add('NuGet.Config must clear ambient package sources') }
            if ($adds.Count -ne 1 -or $adds[0].key -ne 'nuget.org' -or $adds[0].value -ne 'https://api.nuget.org/v3/index.json') { $errors.Add('NuGet.Config must declare only nuget.org') }
        }
        catch { $errors.Add("invalid NuGet.Config: $($_.Exception.Message)") }
    }
    foreach ($relative in @('status/project-state.json', 'status/language-capabilities.json', 'status/stdlib-capabilities.json', 'status/compiler-architecture.json', 'status/compiler-primitives.json', 'development/agent-workflow-profiles.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $relative))) { $errors.Add("missing canonical truth file: $relative") }
    }
    foreach ($standard in @(Get-RequiredReviewStandards @())) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $standard) -PathType Leaf)) { $errors.Add("missing code standard: $standard") }
    }
    if ($PolicyOnly) { return $errors }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { $errors.Add('git is unavailable') }
    else {
        $gitRoot = (& git -C $Root rev-parse --show-toplevel 2>$null | Select-Object -First 1)
        if (-not $gitRoot -or [IO.Path]::GetFullPath($gitRoot).TrimEnd('\', '/') -ne [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')) { $errors.Add('repository root does not match git top level') }
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $errors.Add('.NET SDK is unavailable') }
    else {
        $selectedSdk = "$(& dotnet --version 2>$null | Select-Object -First 1)".Trim()
        if ($selectedSdk -ne $script:SdkVersion) { $errors.Add("selected .NET SDK must be exact stable $($script:SdkVersion), found '$selectedSdk'") }
    }
    $linker = if ($LinkerUnavailable) { $null } else { Get-LinkerCommand }
    if (-not $linker) { $errors.Add('no admitted host linker found (lld-link on Windows; cc/clang/gcc elsewhere)') }
    else {
        & $linker.Source --version *> $null
        if ($LASTEXITCODE -ne 0) { $errors.Add("host linker '$($linker.Name)' is present but not runnable") }
    }
    return $errors
}

function Invoke-Doctor {
    $errors = Get-DoctorErrors
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    Write-Host "PASS doctor: pwsh $($PSVersionTable.PSVersion); dotnet $(& dotnet --version); linker $((Get-LinkerCommand).Name)"
}

# Structure and consistency of the status ledgers and profiles. This proves no
# implementation or test sufficiency; review and executed evidence do.
function Get-TruthErrors([string] $Root = $script:RepositoryRoot) {
    $errors = [Collections.Generic.List[string]]::new()
    $data = @{}
    foreach ($entry in ([ordered]@{ project = 'status/project-state.json'; language = 'status/language-capabilities.json'; stdlib = 'status/stdlib-capabilities.json'; architecture = 'status/compiler-architecture.json'; profiles = 'development/agent-workflow-profiles.json' }).GetEnumerator()) {
        $path = Join-Path $Root $entry.Value
        if (-not (Test-Path -LiteralPath $path)) { $errors.Add("missing truth file: $($entry.Value)"); continue }
        try { $data[$entry.Key] = Read-Json $path } catch { $errors.Add($_.Exception.Message) }
    }
    if ($errors.Count -gt 0) { return $errors }
    $project = $data.project; $architecture = $data.architecture; $profiles = $data.profiles

    $vocabulary = @($project.statusVocabulary | Sort-Object -Unique)
    if ($vocabulary.Count -ne $script:CanonicalStates.Count -or @($vocabulary | Where-Object { $_ -notin $script:CanonicalStates }).Count -gt 0) { $errors.Add('project state vocabulary is not canonical') }
    foreach ($feature in $project.features.PSObject.Properties) {
        if ($feature.Value -notin $script:CanonicalStates) { $errors.Add("illegal state '$($feature.Value)' on feature '$($feature.Name)'") }
    }

    $capabilities = @($data.language.capabilities) + @($data.stdlib.capabilities)
    foreach ($group in ($capabilities | Group-Object id | Where-Object Count -GT 1)) { $errors.Add("duplicate capability ID '$($group.Name)'") }
    $capabilityIds = @($capabilities.id)
    $actualOwners = @($architecture.owners | Where-Object state -EQ 'actual')
    $plannedOwners = @($architecture.owners | Where-Object state -EQ 'planned')
    foreach ($group in (@($architecture.owners) | Group-Object id | Where-Object Count -GT 1)) { $errors.Add("duplicate architecture responsibility '$($group.Name)'") }
    foreach ($owner in @($architecture.owners)) {
        # An actual responsibility names only its production owner; a planned one only its planned owner.
        if ($owner.state -notin @('actual', 'planned')) { $errors.Add("illegal architecture state '$($owner.state)' on '$($owner.id)'"); continue }
        $own, $other = if ($owner.state -eq 'actual') { 'productionOwner', 'plannedOwner' } else { 'plannedOwner', 'productionOwner' }
        if (-not $owner.$own) { $errors.Add("$($owner.state) architecture responsibility '$($owner.id)' has no $own") }
        if ($owner.$other) { $errors.Add("$($owner.state) architecture responsibility '$($owner.id)' claims a $other") }
    }
    foreach ($group in ($actualOwners | Group-Object productionOwner | Where-Object Count -GT 1)) { $errors.Add("duplicate production owner '$($group.Name)'") }
    foreach ($group in ($plannedOwners | Group-Object plannedOwner | Where-Object Count -GT 1)) { $errors.Add("duplicate planned owner '$($group.Name)'") }
    foreach ($requiredId in $script:RequiredArchitectureIds) {
        if ($requiredId -notin @($architecture.owners.id)) { $errors.Add("missing required architecture responsibility '$requiredId'") }
    }
    $ownerNames = @($actualOwners.productionOwner) + @($plannedOwners.plannedOwner)
    foreach ($capability in $capabilities) {
        if ($capability.state -notin $script:CanonicalStates) { $errors.Add("illegal state '$($capability.state)' on '$($capability.id)'") }
        if ($capability.owner -notin $ownerNames) { $errors.Add("unknown owner '$($capability.owner)' on '$($capability.id)'") }
        foreach ($dependency in @($capability.dependsOn)) {
            if ($dependency -notin $capabilityIds) { $errors.Add("unknown capability dependency '$dependency' on '$($capability.id)'") }
        }
        if ($capability.state -eq 'ready' -and @($capability.blockers).Count -gt 0) { $errors.Add("ready capability '$($capability.id)' has blockers") }
        if ($capability.state -eq 'validated' -and @($capability.evidence).Count -eq 0) { $errors.Add("validated capability '$($capability.id)' has no evidence") }
    }

    $activeFeatures = @($project.features.PSObject.Properties | Where-Object Value -EQ 'implementation-active')
    if ($null -eq $project.activeGoal -and $activeFeatures.Count -gt 0) { $errors.Add('active feature exists while activeGoal is null') }
    if ($null -ne $project.activeGoal -and $activeFeatures.Count -eq 0) { $errors.Add('activeGoal requires at least one implementation-active feature') }
    foreach ($feature in $activeFeatures) {
        if (@("lang.$($feature.Name)", "std.$($feature.Name)" | Where-Object { $_ -in $capabilityIds }).Count -eq 0) { $errors.Add("active project feature '$($feature.Name)' has no corresponding capability row") }
    }

    foreach ($profile in $profiles.profiles.PSObject.Properties) {
        # truth carries the checks every profile must run (test-affinity coverage among them).
        if ('truth' -cnotin @($profile.Value.rootSteps)) { $errors.Add("profile '$($profile.Name)' has no truth step") }
        foreach ($step in @($profile.Value.rootSteps)) {
            if ($step -cnotin $script:ProfileSteps) { $errors.Add("profile '$($profile.Name)' references unknown step '$step'") }
        }
        $policySteps = @($profile.Value.rootSteps | Where-Object { $_ -ceq 'numeric-policy' }).Count
        $mode = $profile.Value.numericPolicyMode
        if (($policySteps -gt 0 -or $mode) -and ($policySteps -ne 1 -or $mode -cnotin @('report', 'strict'))) {
            $errors.Add("profile '$($profile.Name)' requires exactly one numeric-policy step and report or strict mode")
        }
    }
    if ($project.rootProfile -and $project.rootProfile -cnotin @($profiles.profiles.PSObject.Properties.Name)) { $errors.Add("project rootProfile '$($project.rootProfile)' is not a validation profile") }
    $roadmap = Join-Path $Root 'roadmap/roadmap.md'
    if (-not (Test-Path -LiteralPath $roadmap -PathType Leaf)) { $errors.Add('missing truth file: roadmap/roadmap.md') }
    else {
        $expected = Get-RoadmapNextGoal ([IO.File]::ReadAllText($roadmap))
        $lanes = @($expected -split '; ' | Where-Object { $_ } | ForEach-Object { ($_ -split ' ')[0] })
        if (-not $expected) { $errors.Add('roadmap/roadmap.md has no lane rows') }
        elseif (@($lanes | Group-Object -CaseSensitive | Where-Object Count -GT 1).Count) { $errors.Add("roadmap/roadmap.md repeats a lane row: $expected") }
        elseif (-not (Test-Ordinal $project.nextGoal $expected)) { $errors.Add("project nextGoal '$($project.nextGoal)' differs from the roadmap lane rows; expected '$expected'") }
        $context = Join-Path $Root 'CONTEXT.md'
        if ($expected -and (Test-Path -LiteralPath $context -PathType Leaf)) {
            $contextNext = Get-ContextNextSlices ([IO.File]::ReadAllText($context))
            if (-not (Test-Ordinal $contextNext $expected)) { $errors.Add("CONTEXT.md lane table '$contextNext' differs from the roadmap lane rows; expected '$expected'") }
        }
    }
    $policy = Join-Path $Root 'development/validation-policy.md'
    if (-not (Test-Path -LiteralPath $policy -PathType Leaf)) { $errors.Add('missing truth file: development/validation-policy.md') }
    else {
        $text = [IO.File]::ReadAllText($policy)
        foreach ($block in $script:PolicyPathBlocks) { try { $null = ConvertFrom-PathRuleBlock $text $block 'development/validation-policy.md' } catch { $errors.Add($_.Exception.Message) } }
    }
    return $errors
}

# The next slice of every lane: the first slice link of each "| **<lane>: ...** |"
# row of the roadmap's lane table, as "<lane> <ID>" joined by "; ".
function Get-RoadmapNextGoal([string] $Text) {
    $entries = foreach ($line in ($Text -split '\r?\n')) {
        if ($line -cmatch '^\| \*\*(?<lane>[A-Z][A-Z0-9]*): [^|*]+\*\* \| [^|]*?\[(?<id>[A-Z][A-Z0-9-]*)\]\(slices/') { "$($Matches.lane) $($Matches.id)" }
    }
    return (@($entries) -join '; ')
}

# The next slice of every lane in CONTEXT.md's lane table ("| <lane>: ... | [ID](...) |"),
# in the same "<lane> <ID>; ..." form as Get-RoadmapNextGoal.
function Get-ContextNextSlices([string] $Text) {
    $entries = foreach ($line in ($Text -split '\r?\n')) {
        if ($line -cmatch '^\| (?<lane>[A-Z][A-Z0-9]*): [^|]+ \| \[(?<id>[A-Z][A-Z0-9-]*)\]\(roadmap/slices/') { "$($Matches.lane) $($Matches.id)" }
    }
    return (@($entries) -join '; ')
}

# Canonical docs use ATX headings and inline links. Skip fenced/indented examples
# so code cannot invent a heading target. This checks structure, not prose meaning.
function Get-DocumentStructure([string] $Content, [string] $Relative, $Errors) {
    $anchors = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $lines = [Collections.Generic.List[string]]::new()
    $fence = ''; $fenceLength = 0; $fenceLine = 0; $lineNumber = 0
    foreach ($line in ($Content -split '\r?\n')) {
        $lineNumber++
        if ($fence) {
            if ($line -match '^ {0,3}(?<marks>`{3,}|~{3,})[ \t]*$' -and
                $Matches.marks[0].ToString()[0] -ceq $fence[0] -and $Matches.marks.Length -ge $fenceLength) {
                $fence = ''
            }
            continue
        }
        if ($line -match '^ {0,3}(?<marks>`{3,}|~{3,})(?<info>.*)$') {
            # A backtick fence's info string cannot itself contain a backtick.
            if ($Matches.marks[0] -eq '~' -or -not $Matches.info.Contains('`')) {
                $fence = $Matches.marks[0].ToString(); $fenceLength = $Matches.marks.Length
                $fenceLine = $lineNumber
                continue
            }
        }
        if ($line -match '^( {4}|\t)') { continue }
        $lines.Add($line)
        foreach ($anchor in [regex]::Matches($line, '<a\s+[^>]*(?:id|name)\s*=\s*["''](?<id>[^"'']+)["'']', 'IgnoreCase')) {
            $null = $anchors.Add([Net.WebUtility]::HtmlDecode($anchor.Groups['id'].Value))
        }
        if ($line -match '^ {0,3}#{1,6}(?:[ \t]+(?<heading>.*?)|[ \t]*)$') {
            $heading = [regex]::Replace([string]$Matches.heading, '[ \t]+#+[ \t]*$', '').Trim()
            $heading = [regex]::Replace($heading, '\[([^\]]+)\]\([^)]+\)', '$1')
            $heading = [Net.WebUtility]::HtmlDecode([regex]::Replace($heading, '<[^>]+>', ''))
            $slug = [regex]::Replace($heading.ToLowerInvariant(), '[^\p{L}\p{M}\p{N}_\-\s]', '')
            $slug = [regex]::Replace($slug, '\s', '-')
            $candidate = $slug; $suffix = 0
            while (-not $anchors.Add($candidate)) { $suffix++; $candidate = "$slug-$suffix" }
        }
    }
    if ($fence) { $Errors.Add("unterminated Markdown fence in '$Relative' at line $fenceLine") }
    return [pscustomobject]@{ anchors = $anchors; text = $lines -join "`n" }
}

# Local Markdown link and heading-anchor errors over Git's tracked plus
# unignored-untracked .md files (ignored generated trees are never read).
function Get-DocumentLinkErrors([string] $Root = $script:RepositoryRoot) {
    $errors = [Collections.Generic.List[string]]::new()
    $documents = @{}
    foreach ($relative in Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', ':(icase)*.md') -Root $Root)) {
        $full = [IO.Path]::GetFullPath((Join-Path $Root $relative))
        # Deleted tracked paths are not document content.
        if ([IO.File]::Exists($full) -and -not $documents.ContainsKey($full)) { $documents[$full] = Get-DocumentStructure ([IO.File]::ReadAllText($full)) $relative $errors }
    }
    foreach ($path in $documents.Keys) {
        $relative = [IO.Path]::GetRelativePath($Root, $path).Replace('\', '/')
        foreach ($match in [regex]::Matches($documents[$path].text, '\[[^\]\r\n]+\]\((?<target>[^)\r\n]+)\)')) {
            $target = [regex]::Replace($match.Groups['target'].Value.Trim(), '\s+"[^"]*"$', '').Trim('<', '>')
            if ($target -match '^(?i:[a-z][a-z0-9+.-]*:|//)') { continue }
            $parts = $target.Split('#', 2)
            $filePart = [Uri]::UnescapeDataString($parts[0])
            if ($filePart -and $filePart -notmatch '(?i)(\.md|\.json|/)$') { continue }
            $resolved = if ($filePart) { [IO.Path]::GetFullPath((Join-Path (Split-Path $path -Parent) $filePart)) } else { $path }
            if (-not (Test-Path -LiteralPath $resolved)) { $errors.Add("broken Markdown link '$target' in '$relative'"); continue }
            if ($parts.Count -gt 1 -and $parts[1] -and $resolved -match '(?i)\.md$') {
                if (-not $documents.ContainsKey($resolved)) { $errors.Add("unindexed Markdown heading target '$target' in '$relative'") }
                elseif (-not $documents[$resolved].anchors.Contains([Uri]::UnescapeDataString($parts[1]))) { $errors.Add("broken Markdown heading '$target' in '$relative'") }
            }
        }
    }
    return $errors
}

# Truth is the one gate the docs profile runs, so it owns every check that reads
# docs-eligible Markdown: the roadmap and CONTEXT.md lane tables, links and
# anchors, and the agent guides' machine-path check (Get-AgentDefinitionErrors).
# Every profile runs truth, so it also owns the live test-affinity coverage.
function Get-RepositoryTruthErrors([string] $Root = $script:RepositoryRoot) {
    return @(Get-TruthErrors $Root) + @(Get-DocumentLinkErrors $Root) + @(Get-AgentDefinitionErrors $Root | ForEach-Object { "agent definitions: $_" }) + @(Get-TestAffinityErrors $Root) + @(Get-CensusAnchorErrors $Root)
}

# The borrow-baseline census pins a Markdown source by content (CO-R10): each anchor
# is the SHA-256 of one line it cites (UTF-8, without its line terminator), with an
# advisory line number. Truth checks, without a build, that every anchor still
# resolves to some line of the candidate's bytes, so a docs edit elsewhere in a pinned
# document passes and an edit of a cited line fails here instead of in the ledger
# tests on main. Whole-file pins (sha256) stay with the ledger tests; their paths are
# test inputs (Get-CensusPinnedPaths).
$script:CensusAnchorRepin = 'roadmap/assessments/borrow-closeout-002/census-anchor-repin.py'
function Get-CensusAnchorErrors([string] $Root = $script:RepositoryRoot) {
    $census = Join-Path $Root 'roadmap/assessments/borrow-baseline-001/census.json'
    if (-not (Test-Path -LiteralPath $census -PathType Leaf)) { return @() }
    $errors = [Collections.Generic.List[string]]::new()
    $sources = ([Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($census)))['sourceFiles']
    if ($sources -isnot [Text.Json.Nodes.JsonArray]) { return @('census: no sourceFiles array') }
    foreach ($source in $sources) {
        $path = try { $source['path'].GetValue[string]() } catch { $null }
        if (-not $path) { $errors.Add('census: a sourceFiles entry has no path'); continue }
        $anchors = $source['anchors']
        $markdown = $path -cmatch '\.md\z'
        if ($markdown -ne ($anchors -is [Text.Json.Nodes.JsonArray]) -or $markdown -eq ($null -ne $source['sha256'])) { $errors.Add("census: $path must be pinned by content anchors if it is Markdown and by sha256 otherwise, never both"); continue }
        if (-not $markdown) { continue }
        $full = Join-Path $Root $path
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { $errors.Add("census: pinned source $path is missing; re-pin through $script:CensusAnchorRepin"); continue }
        $lines = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($line in [IO.File]::ReadAllText($full).Split("`n")) { $null = $lines.Add([Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($line.TrimEnd("`r"))))) }
        foreach ($anchor in $anchors) {
            $line = try { $anchor['line'].GetValue[int]() } catch { $null }
            $sha = try { $anchor['sha256'].GetValue[string]() } catch { $null }
            if ($null -eq $line -or -not $sha) { $errors.Add("census: malformed anchor in $path"); continue }
            if (-not $lines.Contains($sha)) { $errors.Add("census: the line $path cites at $line changed or vanished; restore it, or re-adjudicate the citing rows and re-pin through $script:CensusAnchorRepin") }
        }
    }
    return @($errors)
}

# `land`: a train receipt lands only its exact stack, from the train worktree
# (a retry; never rebased); every other receipt is a slice landing.
function Invoke-Land([string] $ReceiptPath, [switch] $Rebase) {
    if ($ReceiptPath -and (Test-Path -LiteralPath $ReceiptPath -PathType Leaf) -and (Test-Ordinal (Read-Json $ReceiptPath).schemaVersion $script:TrainReceiptSchema)) {
        if ($Rebase) { throw 'a train receipt cannot be rebased; run train again' }
        Invoke-TrainLandRetry $ReceiptPath
    }
    else { Invoke-SliceLand $ReceiptPath -Rebase:$Rebase }
}

# Edit-loop checkpoint, not publication evidence: the S3 checks except tests, on
# the incremental build (run test -Affected for tests). It is also the train's
# entry gate for a code member.
function Invoke-Check {
    Invoke-Truth
    Invoke-Format -Check
    Ensure-ReleaseBuild
    Test-Architecture
    # The BA3/BA4 source gates (exhaustive fact producers, size ceiling, one definition) are
    # xUnit tests; check runs them through the one test entry point.
    Invoke-Tests 'Category=ArchitectureGate'
    Invoke-LockCheck
    Invoke-ScalarsCheck
    Invoke-DiffCheck
    Write-Host 'PASS check (only the architecture-gate tests are included; run test -Affected)'
}

function Invoke-Truth {
    $errors = @(Get-RepositoryTruthErrors)
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    Write-Host 'PASS truth: status ledgers, profiles, agent guides and Markdown links (structure only; review and executed evidence establish sufficiency)'
}

# ---- Workspace: build, tests, format and tools ----

function Get-Workspace {
    $solution = Join-Path $script:RepositoryRoot 'Buk.sln'
    if (-not (Test-Path -LiteralPath $solution)) { throw "missing workspace $solution" }
    return $solution
}

# The compiler executable is bukc-host; the user command `bukc` is the NativeAOT client
# (src/Buk.Client) that the user image carries beside it (decision HOST1).
function Get-CompilerHostName { return $(if ($IsWindows) { 'bukc-host.exe' } else { 'bukc-host' }) }
function Get-CompilerClientName { return $(if ($IsWindows) { 'bukc.exe' } else { 'bukc' }) }
function Get-JitCompilerPath { return [IO.Path]::Combine($script:RepositoryRoot, 'src', 'Buk.Compiler', 'bin', 'Release', (Get-ReleaseTargetSuffix), (Get-CompilerHostName)) }

# The ordinary compiler-development build stays IL. User-facing commands publish
# a separate immutable image. Exact source/output and publisher identities admit
# a no-op image or unchanged per-assembly R2R bytes; SDK crossgen owns every miss.
function Get-CompilerImageFiles([string] $Directory, [string[]] $Except = @()) {
    return @(Get-ChildItem -LiteralPath $Directory -Recurse -Force | ForEach-Object {
        if ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "linked compiler image input: $($_.FullName)" }
        $name = [IO.Path]::GetRelativePath($Directory, $_.FullName).Replace('\', '/')
        if (-not $_.PSIsContainer -and $name -cnotin $Except) { [ordered]@{ name = $name; sha256 = Get-FileSha256 $_.FullName } }
    } | Sort-Object { $_.name })
}

# The image manifest: the harness pointer .buk/compiler/ready-to-run.json and its
# byte-identical copy inside the image, whose bytes name the image's compile-host
# pipe (ruling R5). The image's file list excludes that copy.
$script:UserCompilerManifestName = 'ready-to-run.json'

function Test-UserCompilerImage($Manifest, [string] $Parent, [string] $Root = $script:RepositoryRoot) {
    try {
        if (-not $Manifest -or $Manifest.schemaVersion -ne 2) { return $false }
        $required = @('bukc-host.dll', (Get-CompilerHostName), (Get-CompilerClientName))
        if (@($required | Where-Object { $_ -cnotin @($Manifest.outputs.name) }).Count) { return $false }
        $directory = [IO.Path]::GetFullPath([string] $Manifest.directory)
        if (-not $directory.StartsWith($Parent.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { return $false }
        Assert-CleanTarget $directory $Parent $Root
        if ((Get-Item -LiteralPath $directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
        # The image copy of the manifest names the host's pipe: it must be the pointer's bytes.
        $copy = Join-Path $directory $script:UserCompilerManifestName
        $pointer = Join-Path $Parent $script:UserCompilerManifestName
        if (-not (Test-Path -LiteralPath $copy -PathType Leaf) -or -not (Test-Path -LiteralPath $pointer -PathType Leaf) -or (Get-FileSha256 $copy) -cne (Get-FileSha256 $pointer)) { return $false }
        return (Get-JsonIdentity @(Get-CompilerImageFiles $directory @($script:UserCompilerManifestName))) -ceq (Get-JsonIdentity @($Manifest.outputs))
    } catch { return $false }
}

# The admitted project graph owns source references. A noncomposite assembly's
# full reachable reference catalog guards reuse; unrelated refs cannot invalidate
# it. External managed images and all framework packs remain common policy inputs.
function Get-UserCompilerReferenceCatalogs($Projects, $CompilerInputs) {
    $byPath = @{}; foreach ($project in $Projects) { $byPath[$project.path] = $project }
    $images = @{}; foreach ($input in $CompilerInputs) { $images[$input.name] = $input.sha256 }
    $catalogs = [ordered]@{}
    foreach ($project in $Projects | Where-Object { $_.path.StartsWith('src/', [StringComparison]::Ordinal) }) {
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $pending = [Collections.Generic.Stack[string]]::new()
        foreach ($reference in $project.references) { $pending.Push($reference) }
        while ($pending.Count) {
            $current = $pending.Pop()
            if (-not $seen.Add($current)) { continue }
            foreach ($reference in $byPath[$current].references) { $pending.Push($reference) }
        }
        $facts = @(foreach ($path in $seen | Sort-Object -CaseSensitive) {
            $identity = Get-ProjectReferenceIdentity $byPath[$path]
            $implementation = $images[$byPath[$path].assembly + '.dll']
            if (-not $identity -or -not $implementation) { throw "missing user compiler reference image: $path" }
            [ordered]@{ assembly = $byPath[$path].assembly; identity = $identity; implementation = $implementation }
        })
        $catalogs[$project.assembly + '.dll'] = Get-JsonIdentity ([ordered]@{ references = $facts })
    }
    return $catalogs
}

function Get-UserCompilerFacts {
    $directory = Split-Path -Parent (Get-JitCompilerPath)
    $assets = Get-Content -LiteralPath (Join-Path $script:RepositoryRoot 'src/Buk.Compiler/obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $packs = @(foreach ($name in @($assets.libraries.Keys | Sort-Object)) {
        if ($name -notmatch '^Microsoft\.NETCore\.App\.(Crossgen2|Runtime)\.') { continue }
        $package = $assets.libraries[$name]
        $locations = @(foreach ($parent in $assets.packageFolders.Keys) {
            $path = Join-Path $parent $package.path
            if (Test-Path -LiteralPath $path -PathType Container) { $path }
        })
        if ($locations.Count -ne 1) { throw "R2R pack has no unique restored location: $name" }
        [ordered]@{ name = $name; contentHash = $package.sha512; files = @(Get-CompilerImageFiles $locations[0]) }
    })
    # The harness supports native x64 publication on these two hosts. Bind every
    # locked pack, but require the host crossgen and matching target runtime pair.
    $rid = Split-Path -Leaf (Get-ReleaseTargetSuffix)
    $active = @(foreach ($kind in @('Crossgen2', 'Runtime')) {
        $selected = @($packs | Where-Object { $_.name.StartsWith("Microsoft.NETCore.App.$kind.$rid/", [StringComparison]::Ordinal) })
        if ($selected.Count -ne 1) { throw "locked R2R $kind pack for $rid is missing; run restore then build" }
        $selected[0].name
    })
    $projects = @(Get-BuildProjectGraph)
    $inputs = @(Get-CompilerImageFiles $directory)
    $sourceAssemblies = @($projects | ForEach-Object { $_.assembly + '.dll' })
    $toolchain = Get-ToolchainReceipt
    $policy = [ordered]@{
        schemaVersion = 1; composite = $false; selfContained = $true
        # The self-contained host carries this runtime, whatever the selected SDK bundles.
        hostRuntime = "Microsoft.NETCore.App/$(Get-RuntimePackPin)"
        toolchain = $toolchain; packs = $packs; activePacks = $active
        externalAssemblies = @($inputs | Where-Object { $_.name.EndsWith('.dll', [StringComparison]::Ordinal) -and $_.name -cnotin $sourceAssemblies })
        manifests = @($inputs | Where-Object { $_.name.EndsWith('.deps.json', [StringComparison]::Ordinal) -or $_.name.EndsWith('.runtimeconfig.json', [StringComparison]::Ordinal) })
        publisher = Get-TrackedContentDigest @('tools/buk.ps1', 'tools/compiler-r2r.targets', 'src/Buk.Compiler/packages.lock.json')
        publishDefinitions = Get-TrackedContentDigest (@(Get-SharedBuildInputs $projects) + @($projects.path))
    }
    return [ordered]@{ policy = Get-JsonIdentity $policy; inputs = $inputs; referenceCatalogs = Get-UserCompilerReferenceCatalogs $projects $inputs; client = Get-UserClientFacts $projects $toolchain }
}

# The platform linker ILC drives: the newest Visual Studio with the C++ x64 tools
# (ILC's own vswhere query) on Windows, clang elsewhere.
function Get-AotLinkerIdentity {
    if ($IsWindows) {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
        if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) { return $null }
        return "$(& $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationVersion | Select-Object -First 1)"
    }
    $clang = Get-Command clang -ErrorAction SilentlyContinue
    if ($clang) { return "$(& $clang.Source --version | Select-Object -First 1)" }
    return $null
}

# The NativeAOT runtime packs the client links are SDK PackageDownloads: no lock entry
# binds them, so their exact version and the restored package's content hash do.
function Get-ClientNativeAotPacks($Assets) {
    $runtimePacks = @(foreach ($download in @($Assets.project.frameworks.Values | ForEach-Object { @($_.downloadDependencies) })) {
        if ($download.name -notmatch '^Microsoft\.NETCore\.App\.Runtime\.NativeAOT\.') { continue }
        if ($download.version -notmatch '^\[([^,\]]+),\s*\1\]$') { throw "the client's NativeAOT runtime pack $($download.name) has no exact version" }
        $version = $Matches[1]; $id = $download.name.ToLowerInvariant()
        $hashPaths = @(foreach ($parent in $Assets.packageFolders.Keys) {
            $path = [IO.Path]::Combine($parent, $id, $version, "$id.$version.nupkg.sha512")
            if (Test-Path -LiteralPath $path -PathType Leaf) { $path }
        })
        if ($hashPaths.Count -ne 1) { throw "the client's NativeAOT runtime pack $($download.name) $version has no unique restored location; run restore then build" }
        [ordered]@{ name = "$($download.name)/$version"; contentHash = [IO.File]::ReadAllText($hashPaths[0]).Trim() }
    })
    if ($runtimePacks.Count -eq 0) { throw 'the client has no NativeAOT runtime pack; run restore then build' }
    return $runtimePacks
}

# The NativeAOT client's inputs: its verified Release IL outputs, the locked
# ILCompiler packs, the content-hashed NativeAOT runtime packs, the publisher, the
# client project and the shared build inputs (ILC properties live there and leave
# the IL unchanged), the toolchain receipt and the platform linker (ruling R50).
# Equal facts let an image reuse the previous image's client bytes instead of
# running ILC again.
function Get-UserClientFacts([object[]] $Projects, $Toolchain) {
    $directory = [IO.Path]::Combine($script:RepositoryRoot, 'src', 'Buk.Client', 'bin', 'Release', (Get-ReleaseTargetSuffix))
    $assets = Get-Content -LiteralPath (Join-Path $script:RepositoryRoot 'src/Buk.Client/obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $packs = @(foreach ($name in @($assets.libraries.Keys | Sort-Object)) {
        if ($name -notmatch 'Microsoft\.DotNet\.ILCompiler/') { continue }
        [ordered]@{ name = $name; contentHash = $assets.libraries[$name].sha512 }
    })
    if ($packs.Count -eq 0) { throw 'the client has no locked ILCompiler pack; run restore then build' }
    $runtimePacks = @(Get-ClientNativeAotPacks $assets)
    $packs = @($packs) + @($runtimePacks | Sort-Object { $_.name })
    return Get-JsonIdentity ([ordered]@{
        inputs = @(Get-CompilerImageFiles $directory); packs = $packs
        publisher = Get-TrackedContentDigest @('tools/buk.ps1', 'src/Buk.Client/packages.lock.json')
        publishDefinitions = Get-TrackedContentDigest (@(Get-SharedBuildInputs $Projects) + @('src/Buk.Client/Buk.Client.fsproj'))
        toolchain = $Toolchain; linker = Get-AotLinkerIdentity
    })
}

# Publishes the NativeAOT client into the image. vcvarsall (the SDK's MSVC linker
# discovery) fails under a very long PATH, so the publish sees only the system,
# dotnet and Visual Studio installer directories; the user PATH never selects
# the toolchain. The client's symbols stay out of the image.
function Publish-UserClient([string] $Image, [string] $Parent) {
    $stage = Join-Path $Parent ('client-' + [guid]::NewGuid().ToString('N'))
    $savedPath = $env:PATH
    try {
        if ($IsWindows) {
            $dotnet = Split-Path -Parent (Get-Command dotnet -ErrorAction Stop).Source
            $env:PATH = (@([Environment]::SystemDirectory, $env:SystemRoot, $dotnet, (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer')) -join [IO.Path]::PathSeparator)
        }
        $arguments = @('publish', (Join-Path $script:RepositoryRoot 'src/Buk.Client/Buk.Client.fsproj'), '--configuration', 'Release', '--no-build', '--no-restore', '--output', $stage,
            # ILC's native intermediates default to bin/; keeping them in the stage leaves the
            # stamped Release outputs and the client facts unchanged.
            "-p:NativeOutputPath=$(Join-Path $stage 'native')$([IO.Path]::DirectorySeparatorChar)")
        if ((Invoke-Dotnet $arguments 'NativeAOT client publish') -ne 0) { throw 'NativeAOT client publish failed; no user compiler was selected' }
    } finally { $env:PATH = $savedPath }
    try { Copy-Item -LiteralPath (Join-Path $stage (Get-CompilerClientName)) -Destination (Join-Path $Image (Get-CompilerClientName)) }
    finally { Remove-Item -LiteralPath $stage -Recurse -Force }
}

# Replace the name, never follow a writable list leaf left by another process.
function Write-UserCompilerReuseList([string] $Path, [string[]] $Names) {
    $temporary = $Path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllLines($temporary, $Names)
        [IO.File]::Move($temporary, $Path, $true)
    } finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
}

# The compiler host is self-contained (decision RUNTIME-PATCH1): its apphost starts the
# runtime the image carries, never an installed one. The published runtimeconfig must name
# exactly the pinned Microsoft.NETCore.App as an included framework and no shared framework,
# the apphost must be present, and the image's runtime host and core files must be the
# active locked Runtime pack's bytes.
function Get-RuntimeCoreFileNames {
    if ($IsWindows) { return @('hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll', 'clrjit.dll', 'System.Private.CoreLib.dll') }
    return @('libhostfxr.so', 'libhostpolicy.so', 'libcoreclr.so', 'libclrjit.so', 'System.Private.CoreLib.dll')
}

# name -> SHA-256 of each runtime core file in the active locked Runtime pack at the pin.
function Get-ActiveRuntimePackCoreFiles([string] $Pin) {
    $rid = Split-Path -Leaf (Get-ReleaseTargetSuffix)
    $assets = Get-Content -LiteralPath (Join-Path $script:RepositoryRoot 'src/Buk.Compiler/obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $package = $assets.libraries["Microsoft.NETCore.App.Runtime.$rid/$Pin"]
    if (-not $package) { throw "the compiler has no locked Microsoft.NETCore.App.Runtime.$rid $Pin; run restore then build" }
    $locations = @(foreach ($parent in $assets.packageFolders.Keys) {
        $path = Join-Path $parent $package.path
        if (Test-Path -LiteralPath $path -PathType Container) { $path }
    })
    if ($locations.Count -ne 1) { throw "Microsoft.NETCore.App.Runtime.$rid $Pin has no unique restored location" }
    $files = @{}
    foreach ($name in Get-RuntimeCoreFileNames) {
        $found = @(Get-ChildItem -LiteralPath (Join-Path $locations[0] "runtimes/$rid") -Recurse -File -Filter $name | Where-Object { $_.Name -ceq $name })
        if ($found.Count -ne 1) { throw "Microsoft.NETCore.App.Runtime.$rid $Pin has no unique $name" }
        $files[$name] = Get-FileSha256 $found[0].FullName
    }
    return $files
}

function Get-SelfContainedHostImageErrors([string] $Image, [string] $Pin, [hashtable] $RuntimeFiles) {
    $errors = [Collections.Generic.List[string]]::new()
    if (-not (Test-Path -LiteralPath (Join-Path $Image (Get-CompilerHostName)) -PathType Leaf)) { $errors.Add("the compiler image has no $(Get-CompilerHostName) apphost") }
    $configPath = Join-Path $Image 'bukc-host.runtimeconfig.json'
    if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) { $errors.Add('the compiler image has no bukc-host.runtimeconfig.json') }
    else {
        $config = (Read-Json $configPath).runtimeOptions
        $names = @($config.PSObject.Properties.Name)
        foreach ($shared in @('framework', 'frameworks')) { if ($names -ccontains $shared) { $errors.Add("the compiler image's runtimeconfig names a shared $shared") } }
        $included = @($config.includedFrameworks)
        if ($included.Count -ne 1 -or $included[0].name -cne 'Microsoft.NETCore.App' -or $included[0].version -cne $Pin) {
            $errors.Add("the compiler image's runtimeconfig includes [$((@($included | ForEach-Object { "$($_.name) $($_.version)" })) -join ', ')], not exactly Microsoft.NETCore.App $Pin")
        }
    }
    foreach ($name in @($RuntimeFiles.Keys | Sort-Object)) {
        $path = Join-Path $Image $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $errors.Add("the compiler image has no $name") }
        elseif ((Get-FileSha256 $path) -cne $RuntimeFiles[$name]) { $errors.Add("the compiler image's $name is not the pinned Runtime pack's file") }
    }
    return @($errors)
}

function Assert-SelfContainedHostImage([string] $Image) {
    $pin = Get-RuntimePackPin
    $errors = @(Get-SelfContainedHostImageErrors $Image $pin (Get-ActiveRuntimePackCoreFiles $pin))
    if ($errors.Count) { throw "the compiler image is not self-contained on Microsoft.NETCore.App ${pin}: $($errors -join '; '); no user compiler was selected" }
}

function Publish-UserCompiler {
    Assert-ReleaseBuild
    $parent = Join-Path $script:RepositoryRoot '.buk/compiler'
    Assert-CleanTarget $parent (Split-Path -Parent $parent) $script:RepositoryRoot
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    Assert-CleanTarget (Join-Path $parent 'image-check') $parent $script:RepositoryRoot
    $manifestPath = Join-Path $parent 'ready-to-run.json'
    $previous = if (Test-Path -LiteralPath $manifestPath) { try { Read-Json $manifestPath } catch { $null } } else { $null }
    $facts = Get-UserCompilerFacts
    $identity = Get-JsonIdentity $facts
    $validPrevious = Test-UserCompilerImage $previous $parent
    if ($validPrevious -and $previous.inputIdentity -ceq $identity) {
        Write-Host 'R2R reuse (zero crossgen)'
        $script:UserCompilerPath = Join-Path $previous.directory (Get-CompilerHostName)
        return $script:UserCompilerPath
    }
    $reusable = @(if ($validPrevious -and $previous.facts.policy -ceq $facts.policy) {
        $old = @{}; foreach ($file in $previous.facts.inputs) { $old[$file.name] = $file.sha256 }
        foreach ($file in $facts.inputs) {
            if ($file.name -notmatch '/' -and $file.name.EndsWith('.dll', [StringComparison]::Ordinal) -and $old[$file.name] -ceq $file.sha256 -and
                $previous.facts.referenceCatalogs.($file.name) -ceq $facts.referenceCatalogs[$file.name]) { $file.name }
        }
    })
    $image = Join-Path $parent ($identity + '-' + [guid]::NewGuid().ToString('N'))
    $reuseList = Join-Path $parent 'reuse.txt'
    $compiledList = Join-Path $parent 'compiled.txt'
    Write-UserCompilerReuseList $reuseList ([string[]] $reusable)
    if (Test-Path -LiteralPath $compiledList) { Remove-Item -LiteralPath $compiledList }
    $extension = Join-Path $script:RepositoryRoot 'tools/compiler-r2r.targets'
    $arguments = @('publish', (Join-Path $script:RepositoryRoot 'src/Buk.Compiler/Buk.Compiler.fsproj'), '--configuration', 'Release', '--no-build', '--no-restore', '--output', $image,
        "-p:CustomAfterMicrosoftCommonTargets=$extension", "-p:BukR2RReuseList=$reuseList", "-p:BukR2RCompiledList=$compiledList",
        "-p:BukR2RReuseDirectory=$(if ($validPrevious) { $previous.directory } else { $parent })")
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if ((Invoke-Dotnet $arguments 'ReadyToRun publish') -ne 0) { throw 'ReadyToRun publish failed; no user compiler was selected' }
    $watch.Stop()
    Assert-ReleaseBuild
    if ((Get-JsonIdentity (Get-UserCompilerFacts)) -cne $identity) { throw 'compiler/publisher inputs changed during ReadyToRun publish; no user compiler was selected' }
    Assert-SelfContainedHostImage $image
    $compiled = @(Get-Content -LiteralPath $compiledList | Where-Object { $_ })
    # The client beside bukc-host: the previous image's bytes when its facts are equal.
    if ($validPrevious -and $previous.facts.client -ceq $facts.client) {
        Copy-Item -LiteralPath (Join-Path $previous.directory (Get-CompilerClientName)) -Destination (Join-Path $image (Get-CompilerClientName))
        Write-Host 'client reuse (zero ILC)'
    }
    else { Publish-UserClient $image $parent }
    if ((Get-JsonIdentity (Get-UserCompilerFacts)) -cne $identity) { throw 'compiler/publisher inputs changed during the client publish; no user compiler was selected' }
    $manifest = [ordered]@{ schemaVersion = 2; inputIdentity = $identity; facts = $facts; directory = $image; outputs = @(Get-CompilerImageFiles $image @($script:UserCompilerManifestName)); crossgenAssemblies = $compiled; publishMilliseconds = $watch.Elapsed.TotalMilliseconds }
    Write-HarnessJson $manifestPath $manifest
    # The image's copy is the pointer's exact bytes: they name its host's pipe (ruling R5).
    [IO.File]::Copy($manifestPath, (Join-Path $image $script:UserCompilerManifestName), $true)
    if (-not (Test-UserCompilerImage (Read-Json $manifestPath) $parent)) { throw 'the published user compiler image does not verify' }
    # Old immutable images may still serve a running command or host. Publishing never
    # unlinks them; automatic pruning requires an explicit image-lifetime owner.
    Write-Host "R2R published: $($compiled.Count) crossgen assemblies in $($watch.Elapsed.TotalSeconds.ToString('0.0'))s"
    $script:UserCompilerPath = Join-Path $image (Get-CompilerHostName)
    return $script:UserCompilerPath
}

function Get-BukCompilerPath {
    if ($script:UserCompilerPath -and $script:UserCompilerRoot -ceq $script:RepositoryRoot) { return $script:UserCompilerPath }
    # Parallel validation consumers share the SDK's obj/R2R directory and current
    # manifest. Serialize the entire observation/publish operation across processes.
    $name = 'Buk.UserCompiler.' + (Get-JsonIdentity $script:RepositoryRoot.ToUpperInvariant())
    $gate = [Threading.Mutex]::new($false, $name)
    $acquired = $false
    try {
        try { $acquired = $gate.WaitOne([TimeSpan]::FromSeconds(60)) }
        catch [Threading.AbandonedMutexException] { $acquired = $true }
        if (-not $acquired) { throw 'another user-compiler publisher held the gate for 60 seconds' }
        $path = Publish-UserCompiler
        $script:UserCompilerRoot = $script:RepositoryRoot
        return $path
    } finally {
        if ($acquired) { $gate.ReleaseMutex() }
        $gate.Dispose()
    }
}

# The user image's NativeAOT client `bukc`, beside the compiler image's bukc-host.
function Get-BukClientPath { return Join-Path (Split-Path -Parent (Get-BukCompilerPath)) (Get-CompilerClientName) }

# Runs the verified bukc-host directly (harness-internal invocations never go through
# the client, ruling R21); -AllowFailure returns the exit code instead of throwing.
function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild, [switch] $AllowFailure) {
    if ($RequireCurrentBuild) { Assert-ReleaseBuild } else { Ensure-ReleaseBuild }
    Add-HarnessCommand 'bukc' $Arguments
    & (Get-BukCompilerPath) @Arguments | Out-Host
    $exitCode = $LASTEXITCODE
    if ($AllowFailure) { return $exitCode }
    if ($exitCode -ne 0) { throw "bukc $($Arguments[0]) failed with exit $exitCode" }
}

# One profiler command plan for native and retained-session measurements. The
# caller keeps its existing process, fresh-output and evidence-envelope owner.
function Get-BukMeasurementCommand([string] $Bukc, [string[]] $Arguments, [string] $TracePath) {
    if ($TracePath) {
        return [ordered]@{ executable = (Get-Command dotnet-trace -ErrorAction Stop).Source; arguments = @('collect', '--profile', 'dotnet-sampled-thread-time,gc-verbose', '--format', 'Speedscope', '--output', $TracePath, '--show-child-io', '--', $Bukc) + $Arguments; profiled = $true; tracePath = $TracePath }
    }
    return [ordered]@{ executable = $Bukc; arguments = $Arguments; profiled = $false; tracePath = $null }
}

# Profiler exit zero also permits conversion failures. A diagnostic sample needs
# both completed outputs; its caller records any missing/malformed trace failure.
function Assert-BukMeasurementTrace($MeasurementCommand) {
    if (-not $MeasurementCommand.profiled) { return }
    $speedscope = [IO.Path]::ChangeExtension($MeasurementCommand.tracePath, 'speedscope.json')
    foreach ($path in @($MeasurementCommand.tracePath, $speedscope)) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { throw "profiler wrote no completed trace: $path" }
    }
    # Speedscope may contain hundreds of MB of events. Skip each complete value
    # with the runtime's streaming JSON reader; never retain its event graph.
    $reader = [Newtonsoft.Json.JsonTextReader]::new([IO.StreamReader]::new($speedscope))
    try {
        if (-not $reader.Read() -or $reader.TokenType -ne [Newtonsoft.Json.JsonToken]::StartObject) { throw 'profiler wrote an incomplete Speedscope document' }
        $hasFrames = $false; $hasProfiles = $false
        while ($reader.Read() -and $reader.TokenType -ne [Newtonsoft.Json.JsonToken]::EndObject) {
            if ($reader.TokenType -ne [Newtonsoft.Json.JsonToken]::PropertyName) { throw 'profiler wrote an incomplete Speedscope document' }
            $property = [string]$reader.Value
            if (-not $reader.Read()) { throw 'profiler wrote an incomplete Speedscope document' }
            if ($property -ceq 'shared' -and $reader.TokenType -eq [Newtonsoft.Json.JsonToken]::StartObject) {
                while ($reader.Read() -and $reader.TokenType -ne [Newtonsoft.Json.JsonToken]::EndObject) {
                    if ($reader.TokenType -ne [Newtonsoft.Json.JsonToken]::PropertyName) { throw 'profiler wrote an incomplete Speedscope document' }
                    $sharedProperty = [string]$reader.Value
                    if (-not $reader.Read()) { throw 'profiler wrote an incomplete Speedscope document' }
                    if ($sharedProperty -ceq 'frames' -and $reader.TokenType -eq [Newtonsoft.Json.JsonToken]::StartArray) { $hasFrames = $true }
                    $reader.Skip()
                }
            }
            elseif ($property -ceq 'profiles' -and $reader.TokenType -eq [Newtonsoft.Json.JsonToken]::StartArray) {
                while ($reader.Read() -and $reader.TokenType -ne [Newtonsoft.Json.JsonToken]::EndArray) {
                    if ($reader.TokenType -ne [Newtonsoft.Json.JsonToken]::StartObject) { throw 'profiler wrote an incomplete Speedscope document' }
                    $hasProfiles = $true
                    $reader.Skip()
                }
            }
            else { $reader.Skip() }
        }
        if (-not $hasFrames -or -not $hasProfiles -or $reader.TokenType -ne [Newtonsoft.Json.JsonToken]::EndObject -or $reader.Depth -ne 0 -or $reader.Read()) { throw 'profiler wrote an incomplete Speedscope document' }
    }
    finally { $reader.Close() }
}

# Runs the verified bukc with --diagnostics json and returns its exit code and stderr text.
function Invoke-BukCompilerDiagnostics([string[]] $Arguments) {
    Ensure-ReleaseBuild
    $arguments = @($Arguments) + @('--diagnostics', 'json')
    Add-HarnessCommand 'bukc' $arguments
    $errorPath = Join-Path $script:RepositoryRoot ('.buk/grants/' + [guid]::NewGuid().ToString('N') + '.stderr')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $errorPath) | Out-Null
    try {
        & (Get-BukCompilerPath) @arguments 2> $errorPath | Out-Host
        return [pscustomobject]@{ exitCode = $LASTEXITCODE; stderr = [IO.File]::ReadAllText($errorPath) }
    }
    finally { if (Test-Path -LiteralPath $errorPath) { Remove-Item -LiteralPath $errorPath } }
}

function Invoke-Restore([switch] $Locked) {
    $config = Join-Path $script:RepositoryRoot 'NuGet.Config'
    if ((Invoke-Dotnet @('tool', 'restore', '--configfile', $config) 'tool restore') -ne 0) { throw 'dotnet tool restore failed' }
    $arguments = @('restore', (Get-Workspace), '--configfile', $config) + @(if ($Locked) { '--locked-mode' })
    if ((Invoke-Dotnet $arguments 'package restore') -ne 0) { throw 'dotnet restore failed' }
    Assert-RestoredRuntimePacks
}

# The runtime-family packs every restore resolved (decision RUNTIME-PATCH1). The SDK restores
# its runtime and apphost packs as PackageDownloads, which no lock file records and NuGetAudit
# does not audit, and takes a pack from its own installation (<dotnet root>/packs) without any
# download when that installation holds the requested version. So every project's assets must
# name each runtime-family download and library at exactly BukRuntimePackVersion, and every
# project must obtain the runtime and apphost packs of both supported RIDs at the pin: as a
# download, or from the selected SDK installation's packs directory at exactly the pin.
# This harness check is the one owner of the restore-time pin; the R2R publish guard
# (tools/compiler-r2r.targets) owns the publish-time crossgen and runtime packs.
$script:RuntimeFamilyPackPattern = '^(Microsoft\.[A-Za-z]+\.App\.(Runtime|Host|Crossgen2)\..+|(runtime\.[^.]+\.)?Microsoft\.DotNet\.ILCompiler|Microsoft\.NET\.ILLink\.Tasks)$'

function Get-RuntimePackPin([string] $Root = $script:RepositoryRoot) {
    [xml] $props = Get-Content -LiteralPath (Join-Path $Root 'Directory.Build.props') -Raw
    $pin = "$(@($props.SelectNodes('/Project/PropertyGroup/BukRuntimePackVersion'))[0].InnerText)".Trim()
    if ($pin -notmatch '^\d+\.\d+\.\d+$') { throw "Directory.Build.props must pin BukRuntimePackVersion to an exact release, found '$pin'" }
    return $pin
}

# The runtime and apphost packs every project must obtain at the pin: one of each for every
# RuntimeIdentifier that Directory.Build.props names.
function Get-RequiredRuntimePacks([string] $Root = $script:RepositoryRoot) {
    [xml] $props = Get-Content -LiteralPath (Join-Path $Root 'Directory.Build.props') -Raw
    $rids = @("$(@($props.SelectNodes('/Project/PropertyGroup/RuntimeIdentifiers'))[0].InnerText)".Split(';', [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object Trim | Where-Object { $_ })
    if (-not $rids.Count) { throw 'Directory.Build.props names no RuntimeIdentifiers' }
    return @(foreach ($rid in $rids) { "Microsoft.NETCore.App.Runtime.$rid"; "Microsoft.NETCore.App.Host.$rid" })
}

# The packs directory of the selected SDK installation (the SDK's NetCoreTargetingPackRoot).
function Get-SdkPacksRoot { return Join-Path (Split-Path -Parent (Get-Command dotnet -ErrorAction Stop).Source) 'packs' }

function Get-RestoredRuntimePackErrors([string] $Pin, [hashtable] $AssetsByProject, [string] $PacksRoot, [string[]] $Required) {
    $errors = [Collections.Generic.List[string]]::new()
    foreach ($project in @($AssetsByProject.Keys | Sort-Object)) {
        $assets = $AssetsByProject[$project]
        $downloads = @($assets.project.frameworks.Values | ForEach-Object { @($_.downloadDependencies) } | Where-Object { $_ })
        foreach ($download in $downloads) {
            if ($download.name -notmatch $script:RuntimeFamilyPackPattern) { continue }
            if ($download.version -cne "[$Pin, $Pin]") { $errors.Add("$project downloads $($download.name) $($download.version), not $Pin") }
        }
        foreach ($library in @($assets.libraries.Keys)) {
            $name, $version = $library -split '/', 2
            if ($name -match $script:RuntimeFamilyPackPattern -and $version -cne $Pin) { $errors.Add("$project resolves $name $version, not $Pin") }
        }
        foreach ($name in $Required) {
            if (@($downloads | Where-Object { $_.name -ceq $name }).Count) { continue }
            $installed = [IO.Path]::Combine($PacksRoot, $name, $Pin)
            if (-not (Test-Path -LiteralPath $installed -PathType Container)) { $errors.Add("$project does not download $name at $Pin, and the SDK installation has no $installed") }
        }
    }
    return @($errors)
}

function Assert-RestoredRuntimePacks {
    $pin = Get-RuntimePackPin
    $assets = @{}
    foreach ($project in @(Get-BuildProjectGraph)) {
        $path = [IO.Path]::Combine($project.directory, 'obj', 'project.assets.json')
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "restore wrote no assets for $($project.path)" }
        $assets[$project.path] = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    }
    $errors = @(Get-RestoredRuntimePackErrors $pin $assets (Get-SdkPacksRoot) (Get-RequiredRuntimePacks))
    if ($errors.Count) { throw "runtime-family packs outside BukRuntimePackVersion: $($errors -join '; ')" }
}

function Invoke-Format([switch] $Check) {
    if ((Invoke-Dotnet @('tool', 'restore', '--configfile', (Join-Path $script:RepositoryRoot 'NuGet.Config')) 'tool restore') -ne 0) { throw 'dotnet tool restore failed' }
    foreach ($relative in @('src', 'tests/Buk.Tests')) {
        $arguments = @('tool', 'run', 'fantomas', '--', (Join-Path $script:RepositoryRoot $relative)) + @(if ($Check) { '--check' })
        if ((Invoke-Dotnet $arguments "fantomas $relative") -ne 0) { throw "Fantomas failed for '$relative'" }
    }
}

function Join-TestFilter([string] $TestFilter, [string] $TraitSlice) {
    return (@($TestFilter, $(if ($TraitSlice) { "Slice=$TraitSlice" })) | Where-Object { $_ }) -join '&'
}

function Assert-TestSelection([string] $TestFilter, [switch] $FullSuite, [switch] $Affected) {
    if ($Affected) {
        if ($TestFilter -or $FullSuite) { throw 'test -Affected is exclusive with -Filter/-Slice/-FullSuite' }
        return
    }
    if ($FullSuite -eq [bool]$TestFilter) { throw 'test requires an explicit Filter/Slice or -FullSuite, exclusively (or -Affected)' }
}

# Runs tests on the verified build into a fresh results directory; the run must
# leave the candidate, build inputs and test outputs unchanged, and its TRX
# evidence is recorded (and written to $EvidencePath for the Linux lane).
# A test that runs longer than $script:TestHangTimeout (a native program in an
# endless loop or deadlock is wrong code) ends the run: the blame collector names
# the test, stops the test host and its child processes, and the run fails,
# instead of hanging and holding the machine's test capacity.
$script:TestHangTimeout = '20m'
# The one owner of a run's blame-hang timeout. A fuzz soak is one test that runs up to its seconds
# budget and then its native twin phase (the bki-relation genuine, exchange and reclaim twins took
# ~19 min on a quiet machine, BORROW-CLOSEOUT-002 C10b), so a soak's timeout is its seconds budget
# plus 10 minutes, never below the ordinary $script:TestHangTimeout. A selection that may include
# a long-running category (one test per shard: the borrow-matrix sample shards ran 34-35 min under
# load, CO-R123) gets that category's minutes: a full suite, a selection without a filter, a filter
# that names the category, or a negated filter (which may keep it). Every other run keeps 20m.
$script:LongRunningTestCategories = [ordered]@{ BorrowMatrixSample = 90 }
function Get-TestHangTimeout([int] $SecondsBudget = 0, [string] $Filter = '', [switch] $FullSuite) {
    $minutes = [int]($script:TestHangTimeout -replace 'm$', '')
    if ($SecondsBudget -gt 0) { $minutes = [Math]::Max($minutes, [int][Math]::Ceiling($SecondsBudget / 60.0) + 10) }
    foreach ($category in $script:LongRunningTestCategories.Keys) {
        if ($FullSuite -or -not $Filter -or $Filter.Contains($category) -or $Filter.Contains('!=') -or $Filter.Contains('!~')) {
            $minutes = [Math]::Max($minutes, $script:LongRunningTestCategories[$category])
        }
    }
    return "$($minutes)m"
}
function Invoke-Tests([string] $TestFilter, [switch] $FullSuite, [string] $EvidencePath, [string] $HangTimeout = '') {
    if (-not $HangTimeout) { $HangTimeout = Get-TestHangTimeout -Filter $TestFilter -FullSuite:$FullSuite }
    Assert-TestSelection $TestFilter -FullSuite:$FullSuite
    Ensure-ReleaseBuild
    # Only subprocess tests select this image; the xUnit host still loads the IL
    # assemblies in its verified Release directory.
    $compiler = Get-BukCompilerPath
    $before = Get-TestRunIdentity
    $directory = Join-Path $script:RepositoryRoot ('.buk/test-results/' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $directory | Out-Null
    $arguments = @('test', (Get-Workspace), '--configuration', 'Release', '--no-build', '--logger', 'trx', '--results-directory', $directory, '--blame-hang-timeout', $HangTimeout, '--blame-hang-dump-type', 'none') + @(if ($TestFilter) { '--filter', $TestFilter })
    $priorCompiler = $env:BUK_COMPILER_PATH
    try {
        $env:BUK_COMPILER_PATH = $compiler
        $exitCode = Invoke-Dotnet $arguments 'tests'
    } finally { $env:BUK_COMPILER_PATH = $priorCompiler }
    Assert-TestRunIdentity $before
    if ($exitCode -ne 0) { throw 'dotnet test failed' }
    $result = Read-TestEvidence @(Get-ChildItem -LiteralPath $directory -Filter '*.trx' -File -Recurse | ForEach-Object FullName) $TestFilter (Get-TestAssemblyPath)
    $script:TestEvidence.Add($result)
    if ($EvidencePath) {
        $result.toolchain = Get-ToolchainReceipt
        $result.toolchainIdentity = Get-JsonIdentity $result.toolchain
        Write-HarnessJson $EvidencePath $result
    }
    Write-Host "PASS test-evidence: $($result.executed) executed, $($result.passed) passed, $($result.skipped) skipped"
}

# A Shadow verification run (decision VC1, PERF-VERIFY-001 T3.1): the selection runs with
# BUK_VERIFY=shadow and a fresh BUK_VERIFY_SHADOW_DIR, which every in-process and subprocess
# compilation of the run inherits. Each compiler process appends one record per rejection that only
# a check Production skips produces; the corpus runner labels its build roots with their cases.
# The merged list is written even when the run is red (Production may differ by exactly this list).
function Invoke-VerifyShadowTests(
    [string] $TestFilter,
    [string] $Output,
    [scriptblock] $Run = { param($filter) Invoke-Tests $filter },
    [string] $ShadowRoot = (Join-Path $script:RepositoryRoot '.buk/verify-shadow')
) {
    if (-not $TestFilter) { throw 'test -VerifyShadow requires an explicit -Filter or -Slice' }
    $directory = Join-Path $ShadowRoot ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $directory | Out-Null
    $priorVerify = $env:BUK_VERIFY
    $priorDirectory = $env:BUK_VERIFY_SHADOW_DIR
    $failure = $null
    try {
        $env:BUK_VERIFY = 'shadow'
        $env:BUK_VERIFY_SHADOW_DIR = $directory
        try { & $Run $TestFilter } catch { $failure = $_.Exception.Message }
    }
    finally {
        $env:BUK_VERIFY = $priorVerify
        $env:BUK_VERIFY_SHADOW_DIR = $priorDirectory
    }
    $merged = Merge-VerifyShadow $directory
    $merged.filter = $TestFilter
    $merged.testRunFailure = $failure
    Write-HarnessJson ([IO.Path]::GetFullPath($Output, $script:RepositoryRoot)) $merged
    Write-Host "VERIFY-SHADOW $(@($merged.programs).Count) program(s), $($merged.records) record(s) with a later-only rejection -> $Output (raw: $directory)"
    # The records are written either way; a failed test run fails the command (FINAL-POLICY F1).
    if ($failure) { throw "test -VerifyShadow: the test run failed ($failure); records in $Output" }
}

# A build root's case: its label when the corpus runner wrote one, else its path below the test
# artifact root with the artifact directory's random suffix removed, else the path itself.
function Get-VerifyShadowCase([string] $Root, $Labels, [string] $ArtifactRoot) {
    $key = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/').ToLowerInvariant()
    if ($Labels.ContainsKey($key)) { return $Labels[$key] }
    $artifacts = [IO.Path]::GetFullPath($ArtifactRoot).TrimEnd('\', '/')
    $relative = [IO.Path]::GetRelativePath($artifacts, [IO.Path]::GetFullPath($Root)).Replace('\', '/')
    if ($relative.StartsWith('..') -or [IO.Path]::IsPathRooted($relative)) { return $Root.Replace('\', '/') }
    return ($relative -replace '^([^/]+)-[0-9a-f]{32}(?=/|$)', '$1')
}

# Merges the records and labels of a Shadow run directory: one entry per case with its rejecting
# phases and its records, in ordinal order.
function Merge-VerifyShadow([string] $Directory, [string] $ArtifactRoot = (Join-Path $script:RepositoryRoot '.buk/test-artifacts')) {
    $labels = @{}
    foreach ($file in @(Get-ChildItem -LiteralPath $Directory -Filter 'cases-*.jsonl' -File)) {
        foreach ($line in [IO.File]::ReadAllLines($file.FullName)) {
            if (-not $line.Trim()) { continue }
            $label = $line | ConvertFrom-Json
            $labels[[IO.Path]::GetFullPath($label.root).TrimEnd('\', '/').ToLowerInvariant()] = [string]$label.case
        }
    }
    $records = [Collections.Generic.List[object]]::new()
    foreach ($file in @(Get-ChildItem -LiteralPath $Directory -Filter 'shadow-*.jsonl' -File)) {
        foreach ($line in [IO.File]::ReadAllLines($file.FullName)) {
            if (-not $line.Trim()) { continue }
            $record = $line | ConvertFrom-Json
            $records.Add([ordered]@{ case = (Get-VerifyShadowCase ([string]$record.case) $labels $ArtifactRoot); phase = [string]$record.phase; rule = [string]$record.rule; id = [string]$record.id; file = [string]$record.file; offset = [int]$record.offset })
        }
    }
    $key = { param($r) '{0}|{1}|{2}|{3}|{4}|{5:D10}' -f $r.case, $r.phase, $r.rule, $r.id, $r.file, ($r.offset + 1) }
    $unique = [ordered]@{}
    foreach ($record in $records) { $unique[(& $key $record)] = $record }
    $sorted = @($unique.Keys | Sort-Object -Culture '' -CaseSensitive | ForEach-Object { $unique[$_] })
    $programs = @($sorted | Group-Object { $_.case } | Sort-Object Name -Culture '' -CaseSensitive | ForEach-Object {
        $group = @($_.Group)
        [ordered]@{
            case = $_.Name
            phases = @($group | ForEach-Object { $_.phase } | Sort-Object -Unique -Culture '' -CaseSensitive)
            records = @($group | ForEach-Object { [ordered]@{ phase = $_.phase; rule = $_.rule; id = $_.id; file = $_.file; offset = $_.offset } })
        }
    })
    return [ordered]@{ schemaVersion = 'buk.verify-shadow.v1'; programs = $programs; records = $sorted.Count }
}

function Test-VerifyShadowMerge {
    $root = New-GeneratedDirectory 'buk-harness-verify-shadow-'
    try {
        $artifacts = Join-Path $root 'artifacts'
        $labelled = Join-Path $artifacts ('corpus-case-' + ('a' * 32))
        $unlabelled = Join-Path $artifacts ('matrix-' + ('b' * 32))
        $records = @(
            '{"case":"' + ($labelled.Replace('\', '\\')) + '","phase":"Primitive","rule":"borrow","id":"BOR001","file":"src/main.buk","offset":12}'
            '{"case":"' + ($unlabelled.Replace('\', '\\')) + '","phase":"Instantiated","rule":"invariant","id":"MIR062","file":"","offset":-1}'
            '{"case":"' + ($labelled.Replace('\', '\\')) + '","phase":"CodegenReady","rule":"borrow","id":"BOR001","file":"src/main.buk","offset":12}'
            '{"case":"' + ($labelled.Replace('\', '\\')) + '","phase":"Primitive","rule":"borrow","id":"BOR001","file":"src/main.buk","offset":12}'
        )
        [IO.File]::WriteAllLines((Join-Path $root 'shadow-1.jsonl'), $records[0..1])
        [IO.File]::WriteAllLines((Join-Path $root 'shadow-2.jsonl'), $records[2..3])
        [IO.File]::WriteAllLines((Join-Path $root 'cases-1.jsonl'), @('{"root":"' + ($labelled.Replace('\', '\\')) + '","case":"corpus/fail/x.buk"}'))
        $merged = Merge-VerifyShadow $root $artifacts
        if ($merged.records -ne 3) { throw "verify-shadow merge kept $($merged.records) records, expected 3 (duplicates removed)" }
        $cases = @($merged.programs | ForEach-Object { $_.case }) -join ','
        if ($cases -cne 'corpus/fail/x.buk,matrix') { throw "verify-shadow merge named the cases '$cases'" }
        $phases = @($merged.programs[0].phases) -join ','
        if ($phases -cne 'CodegenReady,Primitive') { throw "verify-shadow merge listed the phases '$phases'" }
        New-Item -ItemType Directory -Path $artifacts | Out-Null
        if (@((Merge-VerifyShadow $artifacts $artifacts).programs).Count) { throw 'verify-shadow merge of an empty run listed programs' }
        # A failed test run still writes the merged records, then fails the command.
        $failedOutput = Join-Path $root 'failed-run.json'
        Assert-HarnessRejects 'verify-shadow failed test run' 'the test run failed (synthetic test failure)' {
            Invoke-VerifyShadowTests 'Category=Synthetic' $failedOutput { param($filter) throw 'synthetic test failure' } (Join-Path $root 'shadow-runs')
        }
        if (-not (Test-Path -LiteralPath $failedOutput)) { throw 'verify-shadow did not write its records before failing' }
        if ((Read-Json $failedOutput).testRunFailure -cne 'synthetic test failure') { throw 'verify-shadow records do not name the test run failure' }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-verify-shadow-*' }
}

function Read-TestAffinity([string] $Root = $script:RepositoryRoot) {
    $affinity = Read-Json (Join-Path $Root 'development/test-affinity.json')
    if ($affinity.schemaVersion -cne 'buk.test-affinity.v1' -or @($affinity.rules).Count -eq 0) { throw 'unsupported or empty test affinity map' }
    foreach ($rule in @($affinity.rules) + @($affinity.noTests)) {
        if ($rule.pattern -isnot [string] -or -not $rule.pattern) { throw 'test affinity entries require a pattern' }
        try { $null = [regex]::new($rule.pattern) } catch { throw "invalid test affinity pattern '$($rule.pattern)'" }
    }
    foreach ($rule in @($affinity.rules)) {
        if ($rule.fullSuite -eq $true) {
            if (-not $rule.reason -or $null -ne $rule.filters) { throw "full-suite affinity rule '$($rule.pattern)' needs a reason and no filters" }
            continue
        }
        if (@($rule.filters | Where-Object { $_ -isnot [string] -or $_ -cnotmatch '^(Slice|Category)=[A-Za-z0-9_.-]+$' }).Count -gt 0 -or @($rule.filters).Count -eq 0) { throw "test affinity rule '$($rule.pattern)' needs Slice=/Category= filters" }
    }
    return $affinity
}

# Live coverage of the test affinity map, part of `truth` and so of `check` and
# of every profile: every filter names a trait some test declares, every F# file
# on disk under tests/Buk.Tests (bin/ and obj/ aside; stricter than the compile
# list) is classified, and every file that declares tests (a Fact or Theory
# attribute, or a *Tests.fs name) has a narrowing rule. A test file added without
# a rule would otherwise land and break `test -Affected` for every later slice.
function Get-TestAffinityErrors([string] $Root = $script:RepositoryRoot) {
    $errors = [Collections.Generic.List[string]]::new()
    try { $affinity = Read-TestAffinity $Root } catch { $errors.Add("test affinity: $($_.Exception.Message)"); return $errors }
    $testDirectory = Join-Path $Root 'tests/Buk.Tests'
    if (-not (Test-Path -LiteralPath $testDirectory -PathType Container)) { $errors.Add('test affinity: missing tests/Buk.Tests'); return $errors }
    $traits = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $sources = [ordered]@{}
    foreach ($file in @(Get-ChildItem -LiteralPath $testDirectory -Filter '*.fs' -File -Recurse | Sort-Object FullName)) {
        $relative = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        if ($relative -cmatch '^tests/Buk\.Tests/(.+/)?(bin|obj)/') { continue }
        $text = [IO.File]::ReadAllText($file.FullName)
        $sources[$relative] = $text
        foreach ($match in [regex]::Matches($text, 'Trait\(\s*"(?<name>Slice|Category)"\s*,\s*"(?<value>[^"]+)"\s*\)')) { [void] $traits.Add("$($match.Groups['name'].Value)=$($match.Groups['value'].Value)") }
    }
    foreach ($fragment in @($affinity.rules | ForEach-Object { $_.filters } | Where-Object { $null -ne $_ } | Sort-Object -Unique -CaseSensitive)) {
        if (-not $traits.Contains($fragment)) { $errors.Add("test affinity names a trait no test declares: $fragment") }
    }
    foreach ($relative in $sources.Keys) {
        $selection = Get-AffectedTestSelection @($relative) $affinity
        $declaresTests = $relative.EndsWith('Tests.fs', [StringComparison]::Ordinal) -or $sources[$relative] -cmatch '\[<[^\]]*\b(Fact|Theory)(Attribute)?\b'
        if ($declaresTests -and (-not $selection.filter -or $selection.unmapped.Count -or $selection.fullSuite.Count)) { $errors.Add("test file has no narrowing rule in development/test-affinity.json: $relative") }
        elseif ($selection.unmapped.Count) { $errors.Add("test project file matches no rule or noTests entry in development/test-affinity.json: $relative") }
    }
    return $errors
}

# Maps changed paths to one xUnit filter: every matching rule contributes its
# fragments (joined with '|'); a path matching no rule is a declared no-test path
# or unmapped. Full-suite rules and unmapped paths cannot be narrowed. Matching is
# case-sensitive like Git paths, so a case variant is unmapped, not skipped.
function Get-AffectedTestSelection([string[]] $Paths, $Affinity) {
    $fragments = [Collections.Generic.List[string]]::new()
    $unmapped = [Collections.Generic.List[string]]::new()
    $fullSuite = [Collections.Generic.List[string]]::new()
    foreach ($path in @($Paths)) {
        $matched = $false
        foreach ($rule in @($Affinity.rules | Where-Object { $path -cmatch $_.pattern })) {
            $matched = $true
            if ($rule.fullSuite -eq $true) { $fullSuite.Add("$path ($($rule.reason))") }
            foreach ($fragment in @($rule.filters | Where-Object { $null -ne $_ })) { if (-not $fragments.Contains($fragment)) { $fragments.Add($fragment) } }
        }
        if (-not $matched -and @($Affinity.noTests | Where-Object { $path -cmatch $_.pattern }).Count -eq 0) { $unmapped.Add($path) }
    }
    return [ordered]@{ filter = ($fragments -join '|'); fragments = @($fragments); fullSuite = @($fullSuite); unmapped = @($unmapped) }
}

# The paths test -Affected selects from. A project file whose only change since
# $Base is its Compile list (plain Include items added or removed in groups
# without attributes, the others keeping their order and group), with every
# added or removed file itself a changed path, is left out: those files' own
# rules select every test the change can affect. Any other project change,
# including a reorder, a move between groups, a conditional group or item
# metadata, stays in the list, so its affinity rule decides (a full suite for
# the test project).
function Get-AffectedSelectionPaths([string] $Base, [string[]] $Paths) {
    $changed = New-OrdinalSet $Paths
    return @(foreach ($path in @($Paths)) { if (-not ($path -cmatch '\.fsproj$' -and (Test-CompileListOnlyChange $Base $path $changed))) { $path } })
}

function Test-CompileListOnlyChange([string] $Base, [string] $Path, $Changed) {
    $full = Join-Path $script:RepositoryRoot $Path
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { return $false }
    $read = {
        param([string] $Text)
        $document = [xml]::new(); $document.PreserveWhitespace = $false; $document.LoadXml($Text)
        $groups = @($document.SelectNodes('/Project/ItemGroup'))
        $items = @($document.SelectNodes('/Project/ItemGroup/Compile'))
        foreach ($item in $items) {
            $include = $item.GetAttribute('Include')
            # A group with a condition or label decides whether its items compile at all.
            if ($item.Attributes.Count -ne 1 -or -not $include -or $item.HasChildNodes -or $include -match '[*?;$@%]' -or $item.ParentNode.Attributes.Count -ne 0) { throw 'not a plain compile item' }
        }
        # Each item keeps its group: moving an item between groups is not an addition or removal.
        $includes = @($items | ForEach-Object { $_.GetAttribute('Include') })
        $placed = @(for ($index = 0; $index -lt $groups.Count; $index++) { foreach ($item in @($groups[$index].SelectNodes('Compile'))) { "$index|$($item.GetAttribute('Include'))" } })
        foreach ($item in $items) { [void] $item.ParentNode.RemoveChild($item) }
        return [pscustomobject]@{ shape = $document.OuterXml; includes = $includes; placed = $placed }
    }
    try { $old = & $read (Invoke-HarnessGit @('show', "${Base}:$Path")); $new = & $read ([IO.File]::ReadAllText($full)) } catch { return $false }
    if ($old.shape -cne $new.shape) { return $false }
    $oldSet = New-OrdinalSet $old.includes; $newSet = New-OrdinalSet $new.includes
    if ($oldSet.Count -ne @($old.includes).Count -or $newSet.Count -ne @($new.includes).Count) { return $false }
    if ((@($old.placed | Where-Object { $newSet.Contains($_.Substring($_.IndexOf('|') + 1)) }) -join "`n") -cne (@($new.placed | Where-Object { $oldSet.Contains($_.Substring($_.IndexOf('|') + 1)) }) -join "`n")) { return $false }
    $directory = Split-Path -Parent $full
    foreach ($include in @($old.includes | Where-Object { -not $newSet.Contains($_) }) + @($new.includes | Where-Object { -not $oldSet.Contains($_) })) {
        $relative = Get-RelativePath ([IO.Path]::GetFullPath((Join-Path $directory $include)))
        if (-not $Changed.Contains($relative)) { return $false }
    }
    return $true
}

# test -Affected: paths changed since merge-base(HEAD, origin/main), including
# uncommitted and untracked work, select the filter; documentation-only work
# runs nothing; unnarrowable code requires -AllowFullSuite.
function Invoke-AffectedTests([switch] $AllowFullSuite) {
    $changes = Get-BranchChangedPaths
    $paths = Get-AffectedSelectionPaths $changes.base $changes.paths
    $selection = Get-AffectedTestSelection $paths (Read-TestAffinity)
    Write-Host "AFFECTED $(@($changes.paths).Count) changed paths vs merge-base $($changes.base)"
    foreach ($project in @($changes.paths | Where-Object { $_ -cnotin $paths })) { Write-Host "AFFECTED $project changes only its Compile list; its added and removed files select the tests" }
    $wide = @($selection.fullSuite) + @($selection.unmapped | ForEach-Object { "$_ (no rule in development/test-affinity.json)" })
    if ($wide.Count -gt 0) {
        if (-not $AllowFullSuite) { throw ("test -Affected cannot narrow these changed paths; add an affinity rule or pass -AllowFullSuite:`n  " + ($wide -join "`n  ")) }
        Write-Host "AFFECTED full suite (-AllowFullSuite): $($wide -join '; ')"
        Invoke-Tests -FullSuite
    }
    elseif (-not $selection.filter) { Write-Host 'AFFECTED no affected tests (only documentation, roadmap, status, policy or harness paths changed)' }
    else { Write-Host "AFFECTED filter: $($selection.filter)"; Invoke-Tests $selection.filter }
}

# Whitespace errors in the worktree, the index and the committed work since
# merge-base(HEAD, origin/main): a slice branch (clean or dirty), local main ahead of
# origin or any other branch. Without origin/main only the uncommitted work is checked.
function Invoke-DiffCheck {
    $ranges = @(, @('diff', '--check')) + @(, @('diff', '--cached', '--check'))
    $remote = Get-OriginMainTip
    if ($remote) {
        $base = (Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim()
        $ranges += , @('diff', '--check', $base, 'HEAD')
    }
    else { Write-Warning 'diff-check: no refs/remotes/origin/main, so committed work is not checked; run git fetch origin main' }
    foreach ($arguments in $ranges) {
        & git -C $script:RepositoryRoot @arguments | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "git $($arguments -join ' ') failed" }
    }
    Write-Host 'PASS diff-check'
}

function Invoke-NativeRun {
    $output = Join-Path $script:RepositoryRoot '.buk/native-spine'
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
    New-Item -ItemType Directory -Path $output | Out-Null
    # --locked: validation never rewrites the fixture's tracked lock.
    Invoke-BukCompiler @('build', (Join-Path $script:RepositoryRoot 'tests/fixtures/native-spine/basic/buk.toml'), '--out', $output, '--locked')
    # CS-NATIVE2 (S5-R133): the package's objects are exactly its partition set: one support
    # object and contiguous buckets 000..N-1 with N a power of two, and no single stem object.
    $extension = if ($IsWindows) { '.obj' } else { '.o' }
    $objects = @(Get-ChildItem -LiteralPath $output -File | Where-Object { $_.Name.StartsWith('native-spine-basic', [StringComparison]::Ordinal) -and $_.Name.EndsWith($extension, [StringComparison]::Ordinal) } | ForEach-Object Name)
    if (-not $objects.Count) { throw 'native object was not emitted' }
    $support = @($objects | Where-Object { $_ -ceq "native-spine-basic.support$extension" })
    $buckets = @($objects | Where-Object { $_ -cmatch ('\Anative-spine-basic\.bucket-[0-9]{3}' + [regex]::Escape($extension) + '\z') } | Sort-Object -CaseSensitive)
    $other = @($objects | Where-Object { $_ -cne "native-spine-basic.support$extension" -and $_ -cnotin $buckets })
    if ($support.Count -ne 1) { throw "native partition set has $($support.Count) support objects: $($objects -join ', ')" }
    if ($other.Count) { throw "native partition set has unexpected objects: $($other -join ', ')" }
    $count = $buckets.Count
    if ($count -lt 1 -or ($count -band ($count - 1)) -ne 0) { throw "native partition set has $count buckets, not a power of two: $($objects -join ', ')" }
    for ($index = 0; $index -lt $count; $index++) {
        $expected = 'native-spine-basic.bucket-{0:D3}{1}' -f $index, $extension
        if ($buckets[$index] -cne $expected) { throw "native partition buckets are not contiguous: $($buckets -join ', ')" }
    }
    $executable = Join-Path $output $(if ($IsWindows) { 'native-spine-basic.exe' } else { 'native-spine-basic' })
    if (-not (Test-Path -LiteralPath $executable)) { throw 'native executable was not linked' }
    Add-HarnessCommand $executable @()
    & $executable | Out-Host
    if ($LASTEXITCODE -ne 42) { throw "generated Buk executable exited $LASTEXITCODE, expected 42" }
    Write-Host 'PASS native-run: generated executable exit 42'
}

function Invoke-Docker([string[]] $Arguments, [string] $Name, [switch] $Capture) {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'docker is required for linux-test' }
    Add-HarnessCommand 'docker' $Arguments
    if ($Capture) { $output = & docker @Arguments } else { & docker @Arguments | Out-Host }
    if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit $LASTEXITCODE" }
    if ($Capture) { return $output }
}

# Builds the pinned Linux image and runs the Linux lane from the host.
function Invoke-LinuxTest([string] $TestFilter) {
    if ($IsLinux) { throw 'linux-test must run from the host, not recursively inside its container' }
    Invoke-Docker @('build', '--tag', 'buk-linux-x64', '--file', (Join-Path $script:RepositoryRoot 'tools/docker/linux-x64.Dockerfile'), $script:RepositoryRoot) 'linux image build'
    $image = "$(@(Invoke-Docker @('image', 'inspect', '--format', '{{.Id}}', 'buk-linux-x64') 'Linux image identity' -Capture)[0])".Trim()
    if ($image -notmatch '^sha256:[0-9a-f]{64}$') { throw 'Linux image identity was not resolved' }
    Invoke-LinuxLane $image $TestFilter
}

# Copies the candidate files into the fresh directory $Lane and commits them in a
# private repository there (forced: a tracked file may match .gitignore).
function New-LinuxLaneCopy([string] $Lane) {
    foreach ($relative in Get-ProspectiveTrackedFiles) {
        $destination = Join-Path $lane $relative
        [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
        [IO.File]::Copy((Join-Path $script:RepositoryRoot $relative), $destination)
    }
    $settings = @('-c', 'init.templateDir=', '-c', 'core.autocrlf=false', '-c', 'commit.gpgSign=false', '-c', 'user.name=Buk Linux lane', '-c', 'user.email=linux-lane@buk.invalid')
    foreach ($arguments in @(@('init', '--quiet', '--initial-branch=main'), @('add', '--all', '--force', '--', '.'), @('commit', '--quiet', '--no-verify', '-m', 'Linux lane candidate'))) {
        $null = Invoke-HarnessGit ($settings + $arguments) -Root $lane
    }
}

# Restores, fully builds, grants authority and tests (-Filter, else the full
# suite) in the container over an isolated committed copy of the candidate, never
# the host checkout: the container must not rewrite the host build stamp, restore
# assets or authority grant that concurrent validation steps verify, and a slice
# worktree's .git file names a host gitdir the container cannot reach. The TRX
# evidence moves into the host .buk/test-results, the copy is deleted, and a host
# build current before the lane must still be current after it.
function Invoke-LinuxLane([string] $Image, [string] $TestFilter) {
    $hostBuild = Test-CurrentReleaseBuild
    # The copy is created inside the try, so a failed or interrupted copy is removed too.
    $lane = Join-Path $script:RepositoryRoot ('.buk/linux-lane/' + [guid]::NewGuid().ToString('N'))
    try {
        New-LinuxLaneCopy $lane
        $packages = @('Buk.Std.Kernel', 'Buk.Std.Runtime', 'Buk.Std.Sync', 'Buk.Std.Sys.Scheduling', 'Buk.Std.Sys.Sync.Mutex', 'Buk.Std.Sys.Sync.RwLock', 'Buk.Std.Sys.Threading', 'Buk.Std.Sys.Time')
        # The borrow-matrix sample in the lane's full suite draws from the candidate's base, not the lane copy's commit.
        $base = if ($env:BUK_BORROW_MATRIX_BASE) { @('--env', "BUK_BORROW_MATRIX_BASE=$env:BUK_BORROW_MATRIX_BASE") } else { @() }
        $run = @('run', '--rm', '--env', 'DOTNET_CLI_HOME=/tmp/dotnet', '--env', 'BUK_AUTHORITY_SIGNING_KEY=buk-linux-test-authority-v1') + $base + @('--volume', 'buk-nuget:/tmp/dotnet/.nuget/packages', '--volume', "${lane}:$($script:LinuxLaneRoot)", '--workdir', $script:LinuxLaneRoot, $Image)
        $harness = $run + @('pwsh', './tools/buk.ps1')
        $evidence = '.buk/test-results/linux-' + [guid]::NewGuid().ToString('N') + '.json'
        Invoke-Docker ($harness + @('restore', '-Locked')) 'linux restore'
        Invoke-Docker ($harness + @('build', '-Full')) 'linux build'
        Invoke-Docker ($run + @('./src/Buk.Compiler/bin/Release/net10.0/linux-x64/bukc-host', 'authority', 'grant', 'lib/Std.Runtime/buk.toml') + $packages) 'linux authority grant'
        Invoke-Docker ($harness + @('test', '-Output', $evidence) + $(if ($TestFilter) { @('-Filter', $TestFilter) } else { @('-FullSuite') })) 'linux tests'
        $results = Join-Path $script:RepositoryRoot '.buk/test-results'
        New-Item -ItemType Directory -Force -Path $results | Out-Null
        foreach ($entry in Get-ChildItem -LiteralPath (Join-Path $lane '.buk/test-results')) { Move-Item -LiteralPath $entry.FullName -Destination (Join-Path $results $entry.Name) }
        $result = Read-Json (Join-Path $script:RepositoryRoot $evidence)
        if ($result.executed -le 0 -or $result.passed -ne $result.executed) { throw 'Linux test evidence is missing executed passing tests' }
        $result | Add-Member -NotePropertyName imageIdentity -NotePropertyValue $Image
        # The moved TRX files must read back from the lane copy's own test assembly.
        Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = @($result) })
        $script:TestEvidence.Add($result)
    }
    finally {
        if (Test-Path -LiteralPath $lane) { try { Remove-GeneratedDirectory $lane '*' (Split-Path -Parent $lane) } catch { Write-Warning "Linux lane copy was not removed: $($_.Exception.Message)" } }
    }
    if ($hostBuild) { Assert-ReleaseBuild }
}

function Invoke-NumericPolicyReport([string] $Mode) {
    if ($Mode -cnotin @('report', 'strict')) { throw 'numeric-policy profile requires report or strict mode' }
    $root = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot 'lib'))
    $path = Join-Path $script:RepositoryRoot ('.buk/numeric-policy/' + [Guid]::NewGuid().ToString('N') + '.json')
    Invoke-BukCompiler (@('numeric-policy', $root, '--out', $path) + @(if ($Mode -ceq 'strict') { '--strict' }))
    $report = Read-Json $path
    $script:NumericPolicyEvidence.Add([ordered]@{
        path = Get-RelativePath $path; sha256 = Get-FileSha256 $path; mode = $Mode; root = $root
        inventoryIdentity = $report.inventoryIdentity; compliant = $report.compliant; violations = $report.violations
    })
}

# ---- Lock currency ----

# Every tracked buk.lock must equal the graph its manifest resolves to today
# (`bukc resolve --locked`, read-only). Library packages under lib/ commit no lock
# (decision HH1): only a build root reads its lock. -Apply regenerates the stale
# locks with `bukc resolve` and verifies them again.
function Invoke-LockCheck([switch] $Apply) {
    $locks = @(Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached', '--', ':(glob)**/buk.lock')) | Where-Object { Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $_) -PathType Leaf })
    $problems = [Collections.Generic.List[string]]::new()
    $stale = [Collections.Generic.List[string]]::new()
    foreach ($lock in $locks) {
        if ($lock -cmatch '^lib/') { $problems.Add("$lock is a library lock; library packages under lib/ commit no lock (git rm it)"); continue }
        $manifest = Join-Path $script:RepositoryRoot ([IO.Path]::GetDirectoryName($lock) + '/buk.toml')
        if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) { $problems.Add("$lock has no buk.toml beside it"); continue }
        $state = Get-LockState $manifest
        if ($state.current) { continue }
        if (-not $state.stale) { $problems.Add("$lock could not be verified: $($state.problem)"); continue }
        if (-not $Apply) { $stale.Add($lock); continue }
        Invoke-BukCompiler @('resolve', $manifest)
        if (-not (Get-LockState $manifest).current) { $problems.Add("$lock is still stale after bukc resolve") } else { Write-Host "LOCK regenerated $lock" }
    }
    if ($stale.Count) { $problems.Add("stale tracked locks (regenerate with: pwsh ./tools/buk.ps1 locks -Apply): $($stale -join ', ')") }
    if ($problems.Count) { throw ($problems -join [Environment]::NewLine) }
    Write-Host "PASS lock-check: $($locks.Count) tracked lock(s) current"
}

# Std.Kernel.Scalars is generated (decision SB5): the tracked module must equal the
# output of tools/generate-scalars.ps1 byte for byte. The generator runs in a child
# pwsh whose stdout is read as one string, so line endings and trailing lines are
# compared exactly. -Apply rewrites a stale module. STD-LINT-001 moves this
# freshness check into `truth`.
function Invoke-ScalarsCheck([switch] $Apply, [string] $Root = $script:RepositoryRoot) {
    $generator = Join-Path $Root 'tools/generate-scalars.ps1'
    $module = Join-Path $Root 'lib/Std.Kernel/src/scalars.buk'
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', $generator)) { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $child = [Diagnostics.Process]::Start($start)
    $errors = $child.StandardError.ReadToEndAsync()
    $expected = $child.StandardOutput.ReadToEnd()
    $child.WaitForExit()
    if ($child.ExitCode -ne 0) { throw "tools/generate-scalars.ps1 failed with exit $($child.ExitCode): $($errors.Result.Trim())" }
    if (-not $expected.StartsWith('// Generated by tools/generate-scalars.ps1', [StringComparison]::Ordinal)) { throw 'tools/generate-scalars.ps1 printed no generated module' }
    $actual = if (Test-Path -LiteralPath $module -PathType Leaf) { [IO.File]::ReadAllText($module) } else { $null }
    if ($actual -ceq $expected) { Write-Host 'PASS scalars: lib/Std.Kernel/src/scalars.buk is current'; return }
    if (-not $Apply) { throw 'lib/Std.Kernel/src/scalars.buk is stale (regenerate with: pwsh ./tools/buk.ps1 scalars -Apply)' }
    [IO.File]::WriteAllText($module, $expected, [Text.UTF8Encoding]::new($false))
    Write-Host 'SCALARS regenerated lib/Std.Kernel/src/scalars.buk'
}

# One tracked lock through `bukc resolve --locked`: current, stale (only PRJ023
# missing / PRJ024 mismatch) or failing for another reason, which is reported as itself.
function Get-LockState([string] $Manifest) {
    $run = Invoke-BukCompilerDiagnostics @('resolve', '--locked', $Manifest)
    try { $diagnostics = Read-CompilerDiagnostics $run "bukc resolve --locked $(Get-RelativePath $Manifest)" }
    catch { return [pscustomobject]@{ current = $false; stale = $false; problem = $_.Exception.Message } }
    if ($diagnostics.Count -eq 0) { return [pscustomobject]@{ current = $true; stale = $false; problem = $null } }
    $stale = @($diagnostics | Where-Object { $_.id -cnotin @('PRJ023', 'PRJ024') }).Count -eq 0
    return [pscustomobject]@{ current = $false; stale = $stale; problem = Format-CompilerDiagnostic $diagnostics[0] }
}

# ---- Grants ----

# One PRJ032 grant command as bukc arguments. Only the exact form the compiler
# prints is admitted: `bukc authority grant [--target <triple>] <manifest>
# <package>...`, tokens separated by single spaces and double-quoted only when
# they contain whitespace (the text must round-trip exactly), with a manifest that
# is a tracked buk.toml of this repository. No shell ever sees the text.
function ConvertTo-GrantArguments([string] $Command, $Tracked) {
    $tokens = @([regex]::Matches($Command, '"(?<quoted>[^"]*)"|(?<bare>[^\s"]+)') | ForEach-Object { if ($_.Groups['quoted'].Success) { $_.Groups['quoted'].Value } else { $_.Groups['bare'].Value } })
    $spelled = @($tokens | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } elseif ($_) { $_ } else { '""' } }) -join ' '
    if (-not (Test-Ordinal $spelled $Command) -or $tokens.Count -lt 5 -or -not (Test-Ordinal $tokens[0] 'bukc') -or -not (Test-Ordinal $tokens[1] 'authority') -or -not (Test-Ordinal $tokens[2] 'grant')) {
        throw "refused grant command (not the exact 'bukc authority grant' form): $Command"
    }
    $arguments = @('authority', 'grant')
    $index = 3
    if (Test-Ordinal $tokens[3] '--target') {
        if ($tokens.Count -lt 7 -or $tokens[4] -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9_.-]*\z') { throw "refused grant command (malformed target): $Command" }
        $arguments += @('--target', $tokens[4])
        $index = 5
    }
    $manifest = [IO.Path]::GetFullPath($tokens[$index], $script:RepositoryRoot)
    $relative = Get-RelativePath $manifest
    if ($relative -cnotmatch '(\A|/)buk\.toml\z' -or $relative.StartsWith('../', [StringComparison]::Ordinal) -or [IO.Path]::IsPathRooted($relative) -or -not $Tracked.Contains($relative)) {
        throw "refused grant command (manifest is not a tracked buk.toml of this repository): $Command"
    }
    $packages = @($tokens | Select-Object -Skip ($index + 1))
    if ($packages.Count -eq 0 -or @($packages | Where-Object { $_ -cnotmatch '\A[A-Za-z][A-Za-z0-9._-]*\z' }).Count) { throw "refused grant command (malformed package list): $Command" }
    return @($arguments + @($manifest) + $packages)
}

# The diagnostics of one `bukc ... --diagnostics json` run ($Run from
# Invoke-BukCompilerDiagnostics). Only two outcomes are admitted: exit 0 with
# nothing on stderr (no diagnostics), or exit 1 with one buk.cli-diagnostics.v1
# document of failure 'diagnostics' listing at least one diagnostic with an id
# and a message. Anything else (no document, a malformed or truncated one, an
# infrastructure, internal or usage failure, diagnostics under another exit
# code) throws, naming the exit code and the first diagnostic or the output.
function Read-CompilerDiagnostics($Run, [string] $Name) {
    $text = "$($Run.stderr)".Trim()
    if ($Run.exitCode -eq 0 -and -not $text) { return , @() }
    $excerpt = if ($text.Length -gt 400) { $text.Substring(0, 400) + '...' } else { $text }
    if (-not $text) { throw "$Name failed with exit $($Run.exitCode) and wrote no diagnostics document" }
    try { $document = ConvertFrom-Json -InputObject $text -Depth 20 -NoEnumerate } catch { $document = $null }
    $isObject = { param($value) $null -ne $value -and $value.PSObject.BaseObject -is [Management.Automation.PSCustomObject] }
    if (-not (& $isObject $document)) { throw "$Name exited $($Run.exitCode) with output that is not a diagnostics document: $excerpt" }
    if (-not (Test-Ordinal $document.schemaVersion 'buk.cli-diagnostics.v1')) { throw "$Name exited $($Run.exitCode) with an unsupported diagnostics document: $excerpt" }
    if (-not (Test-Ordinal $document.failure 'diagnostics')) { throw "$Name failed with exit $($Run.exitCode) ($($document.failure)): $($document.message)" }
    $diagnostics = @($document.diagnostics)
    if ($document.diagnostics -isnot [array] -or $diagnostics.Count -eq 0) { throw "$Name exited $($Run.exitCode) with a diagnostics document that lists no diagnostic: $excerpt" }
    foreach ($diagnostic in $diagnostics) {
        if (-not (& $isObject $diagnostic) -or $diagnostic.id -isnot [string] -or -not $diagnostic.id -or $diagnostic.message -isnot [string]) { throw "$Name exited $($Run.exitCode) with a malformed diagnostic: $excerpt" }
    }
    if ($Run.exitCode -ne 1) { throw "$Name exited $($Run.exitCode) with diagnostics, first: $(Format-CompilerDiagnostic $diagnostics[0])" }
    return , $diagnostics
}

function Format-CompilerDiagnostic($Diagnostic) {
    $location = if ($Diagnostic.path) { "$($Diagnostic.path):$($Diagnostic.line):$($Diagnostic.column) " } else { '' }
    return "$($Diagnostic.id) $location$($Diagnostic.message)"
}

# The grant commands still needed. With $Manifest: from the PRJ032 diagnostics of
# the route whose authority a build checks, `bukc build --locked` into a
# temporary directory that is removed afterwards (a stale lock fails as PRJ023
# or PRJ024 and is never rewritten). The graph needs no grant only when that
# build succeeds; every other diagnostic is `remaining`, reported after the
# grants of the same pass. Without $Manifest: from the strict numeric-policy
# report over lib.
function Get-PendingGrants([string] $Manifest) {
    $pattern = 'run: (?<command>bukc authority grant [^\r\n]+)'
    $commands = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    if ($Manifest) {
        $out = Join-Path $script:RepositoryRoot ('.buk/grants/' + [guid]::NewGuid().ToString('N') + '-build')
        try { $run = Invoke-BukCompilerDiagnostics @('build', '--locked', $Manifest, '--out', $out) }
        finally { if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force } }
        $diagnostics = Read-CompilerDiagnostics $run "bukc build --locked $Manifest"
        $others = @($diagnostics | Where-Object { -not (Test-Ordinal $_.id 'PRJ032') })
        foreach ($diagnostic in @($diagnostics | Where-Object { Test-Ordinal $_.id 'PRJ032' })) {
            if ($diagnostic.message -cmatch $pattern) { [void] $commands.Add($Matches.command.Trim()) } else { throw "PRJ032 names no grant command: $($diagnostic.message)" }
        }
        $remaining = if ($others.Count) { "$($others.Count) diagnostic(s) that no grant resolves, first: $(Format-CompilerDiagnostic $others[0])" } else { $null }
        # The build is --locked: a program edited since its lock was written, or one without a lock, is (re)locked first.
        if (@($others | Where-Object { $_.id -cin @('PRJ023', 'PRJ024') }).Count) { $remaining += '; lock the program first (pwsh ./tools/buk.ps1 locks -Apply for a tracked lock, or bukc resolve <buk.toml>); grants -Manifest applies to programs with a committed lock, not to lib/ packages' }
        return [pscustomobject]@{ satisfied = $diagnostics.Count -eq 0; commands = @($commands); remaining = $remaining }
    }
    $root = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot 'lib'))
    $report = Join-Path $script:RepositoryRoot ('.buk/grants/' + [guid]::NewGuid().ToString('N') + '.json')
    try {
        $exitCode = Invoke-BukCompiler @('numeric-policy', $root, '--out', $report, '--strict') -AllowFailure
        if (-not (Test-Path -LiteralPath $report -PathType Leaf)) { throw "bukc numeric-policy wrote no report (exit $exitCode)" }
        $json = Read-Json $report
        if ($json.compliant -eq $true -and $exitCode -eq 0) { return [pscustomobject]@{ satisfied = $true; commands = @(); remaining = $null } }
        foreach ($qualification in @($json.qualifications)) { if ($qualification.failure -and $qualification.failure -cmatch $pattern) { [void] $commands.Add($Matches.command.Trim()) } }
        $remaining = if ($commands.Count -gt 0) { $null }
        elseif ($json.compliant -eq $true) { "bukc numeric-policy wrote a compliant report with a failing exit $exitCode" }
        else { "strict numeric policy is not compliant (exit $exitCode, $($json.violations) violation(s)) and names no grant; fix the reported sources (bukc numeric-policy lib --strict)" }
        return [pscustomobject]@{ satisfied = $false; commands = @($commands); remaining = $remaining }
    }
    finally { if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report } }
}

# Publishes every tracked lib package, compiled for the host target and the
# baseline profile, into the user's library store (prepared Std, PERF-PRODUCTS-001
# T2.4): one `bukc prepare` process over every lib manifest, after the grants
# passed, so a new application's first build is served Std from the store. Library
# keys hold no root identity, so any root with equal grant scopes hits; each build
# still admits the entries and checks its own authority.
function Publish-PreparedStd($Tracked) {
    [string[]] $manifests = @($Tracked | Where-Object { $_ -cmatch '\Alib/[^/]+/buk\.toml\z' } | ForEach-Object { [IO.Path]::GetFullPath($_, $script:RepositoryRoot) })
    if (-not $manifests.Count) { return }
    [Array]::Sort($manifests, [StringComparer]::Ordinal)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try { Invoke-BukCompiler (@('prepare') + $manifests) } catch { throw "grants: preparing Std failed: $($_.Exception.Message)" }
    Write-Host ("PREPARED {0} lib package(s) into the library store in {1:0.0} s" -f $manifests.Count, $timer.Elapsed.TotalSeconds)
}

# Issues the PRJ032 grants until none is pending, at most $MaxPasses grant passes.
# PASS means the checked route succeeded with nothing pending; a pass that also
# reports diagnostics no grant resolves issues its grants, then fails naming them.
# Without $Manifest, a PASS also publishes prepared Std (Publish-PreparedStd).
function Invoke-Grants([string] $Manifest, [int] $MaxPasses = 3) {
    $tracked = New-OrdinalSet (Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached')))
    $scope = if ($Manifest) { $Manifest } else { 'the strict numeric policy over lib' }
    for ($pass = 0; ; $pass++) {
        $pending = Get-PendingGrants $Manifest
        if ($pending.satisfied -and @($pending.commands).Count -eq 0 -and -not $pending.remaining) {
            if (-not $Manifest) { Publish-PreparedStd $tracked }
            Write-Host "PASS grants: $scope needs no further grant after $pass grant pass(es)"; return $pass
        }
        if (@($pending.commands).Count -eq 0) { throw "grants: $(if ($pending.remaining) { $pending.remaining } else { "$scope is not satisfied and names no grant" })" }
        if ($pass -ge $MaxPasses) { throw "grants: $scope still names grants after $MaxPasses passes: $($pending.commands -join '; ')" }
        foreach ($command in $pending.commands) {
            $arguments = ConvertTo-GrantArguments $command $tracked
            Write-Host "GRANT $command"
            try { Invoke-BukCompiler $arguments } catch { throw "grants: $command failed: $($_.Exception.Message)" }
        }
        if ($pending.remaining) { throw "grants: issued $(@($pending.commands).Count) grant(s) for $scope, but $($pending.remaining)" }
    }
}

# Wraps one `bukc measure` sample with the host wall time of the (verified,
# already current) compiler invocation.
function Invoke-Measure {
    if (-not $Mode -or -not $Manifest -or -not $Output) { throw 'measure requires -Mode native|session -Manifest <buk.toml> -Output <sample.json>' }
    $measureMode = $Mode.ToLowerInvariant()
    if ($measureMode -ceq 'session' -and ($Optimization -or $BuildOut)) { throw '-Optimization and -BuildOut are only valid for native measurements' }
    if ($Requests -and $measureMode -cne 'session') { throw '-Requests is only valid for session measurements' }
    if (($EditMember -or $EditSource) -and (-not $Requests -or -not $EditMember -or -not $EditSource)) { throw 'session edits require -Requests, -EditMember and -EditSource together' }
    $outputPath = [IO.Path]::GetFullPath($Output, $script:RepositoryRoot)
    # A unique raw sample prevents a failed invocation from consuming an older report.
    $samplePath = $outputPath + '.compiler-' + [Guid]::NewGuid().ToString('N') + '.json'
    $arguments = @('measure', $measureMode, $Manifest, '--out', $samplePath)
    if ($Requests) { $arguments += '--requests' }
    if ($EditMember) { $arguments += @('--edit-member', $EditMember, '--edit-source', [IO.Path]::GetFullPath($EditSource, $script:RepositoryRoot)) }
    if ($BuildOut) { $arguments += @('--build-out', [IO.Path]::GetFullPath($BuildOut, $script:RepositoryRoot)) }
    if ($Optimization) { $arguments += @('--profile', $Optimization) }
    Ensure-ReleaseBuild
    $tracePath = if ($Trace) { $samplePath + '.nettrace' } else { $null }
    $measurementCommand = $null
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $exitCode = -1
    $failure = $null
    try {
        if ($Trace) { $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $tracePath) }
        $measurementCommand = Get-BukMeasurementCommand (Get-BukCompilerPath) $arguments $tracePath
        $measurementCommand.environment = [ordered]@{}
        foreach ($name in @('BUK_CACHE_DIR', 'BUK_CACHE_KEY_DIR', 'BUK_CACHE_MAX_BYTES')) { $measurementCommand.environment[$name] = [Environment]::GetEnvironmentVariable($name) }
        if ($measurementCommand.profiled) {
            Assert-ReleaseBuild
            Add-HarnessCommand $measurementCommand.executable $measurementCommand.arguments
            & $measurementCommand.executable @($measurementCommand.arguments) | Out-Host
            $exitCode = $LASTEXITCODE
            Assert-BukMeasurementTrace $measurementCommand
        }
        else { $exitCode = Invoke-BukCompiler $arguments -RequireCurrentBuild -AllowFailure }
    }
    catch { $failure = $_.Exception.Message }
    finally { $timer.Stop() }
    $sample = $null
    if (Test-Path -LiteralPath $samplePath -PathType Leaf) {
        try { $sample = Read-Json $samplePath }
        catch { $failure = $_.Exception.Message }
    } elseif (-not $failure) { $failure = 'compiler wrote no fresh measurement sample' }
    Write-HarnessJson $outputPath ([ordered]@{ schemaVersion = 'buk.measure-host.v2'; mode = $measureMode; profiled = [bool]$Trace; tracePath = $tracePath; command = $measurementCommand; hostProcessWallMilliseconds = $timer.Elapsed.TotalMilliseconds; compilerExitCode = $exitCode; failure = $failure; compilerSamplePath = $samplePath; compiler = $sample })
    if ($failure) { throw "bukc measure failed: $failure (exit $exitCode)" }
    if ($exitCode -ne 0) { throw "bukc measure failed with exit $exitCode" }
    Write-Host "PASS measure: $measureMode wall=$([math]::Round($timer.Elapsed.TotalMilliseconds, 1))ms"
}

# ---- Fuzz (BORROW-CORE-001 T2.14) ----

# The borrow fuzz targets. FUZZ-001's general targets (parser, bki, mir) extend this list.
$script:FuzzTargets = @('relation', 'borrow-program', 'bki-relation')
$script:FuzzControlSchema = 'buk.fuzz-controls.v1'
$script:FuzzRecordSchema = 'buk.fuzz-record.v1'

function Get-FuzzControls([string] $Root = $script:RepositoryRoot) {
    $path = Join-Path $Root 'tests/fuzz/controls/controls.json'
    $manifest = Read-Json $path
    if ($manifest.schemaVersion -cne $script:FuzzControlSchema) { throw "unsupported fuzz control manifest: $path" }
    foreach ($control in @($manifest.controls)) {
        if ($control.name -cnotmatch '\A[a-z0-9][a-z0-9-]*\z' -or $control.kind -cnotin @('fuzz', 'test') -or -not $control.patch) { throw "invalid fuzz control: $($control | ConvertTo-Json -Compress)" }
        if ($control.kind -ceq 'fuzz' -and ($script:FuzzTargets -cnotcontains $control.target -or -not @($control.detect).Count)) { throw "fuzz control $($control.name) names no target or detection kind" }
        if ($control.kind -ceq 'test' -and -not $control.filter) { throw "test control $($control.name) names no filter" }
    }
    return @($manifest.controls)
}

function Get-FuzzControl([string] $Name) {
    $controls = @(Get-FuzzControls)
    $control = @($controls | Where-Object { $_.name -ceq $Name })
    if ($control.Count -ne 1) { throw "unknown fuzz control '$Name'; tests/fuzz/controls/controls.json lists: $(@($controls.name) -join ', ')" }
    return $control[0]
}

# Runs git outside every repository: the ceiling stops discovery at the image's parent,
# so `git apply` patches the export instead of this worktree.
function Invoke-GitOutsideRepository([string] $Directory, [string[]] $Arguments) {
    $prior = $env:GIT_CEILING_DIRECTORIES
    try {
        $env:GIT_CEILING_DIRECTORIES = Split-Path -Parent $Directory
        $output = & git -C $Directory @Arguments 2>&1
        return [pscustomobject]@{ exitCode = $LASTEXITCODE; output = ($output | Out-String) }
    } finally { $env:GIT_CEILING_DIRECTORIES = $prior }
}

# The identity of a control image's built outputs: every Buk and bukc assembly and executable
# under the compiler's and the test project's output directories, by relative path and SHA-256.
# The compiler host is an apphost that every patch leaves identical, so the patched assemblies
# are what tell two images apart and what the "changed during its run" check must watch.
function Get-FuzzImageOutputsIdentity([string[]] $Directories, [string] $Root) {
    $files = foreach ($directory in $Directories) {
        Get-ChildItem -LiteralPath $directory -File | Where-Object { $_.Name -clike 'Buk.*.dll' -or $_.Name -clike 'bukc*' }
    }
    if (-not @($files).Count) { throw "control image outputs are missing under $($Directories -join ', ')" }
    $entries = @($files | ForEach-Object { [ordered]@{ path = [IO.Path]::GetRelativePath($Root, $_.FullName).Replace('\', '/'); sha256 = Get-FileSha256 $_.FullName } } | Sort-Object { $_.path })
    return Get-JsonIdentity $entries
}

# The private Release image of one control: HEAD's tree (roadmap/ excluded) exported with
# `git archive`, the control's tracked patch applied and the solution built into the export's
# own outputs. The image is cached by (patch hash, tree); a patch that no longer applies fails.
function Get-FuzzControlImage($Control) {
    if ((Invoke-HarnessGit @('status', '--porcelain', '--untracked-files=no')).Trim()) { throw 'fuzz -Control needs a committed candidate: its image is HEAD plus the control patch' }
    $tree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
    $patch = Join-Path $script:RepositoryRoot "tests/fuzz/controls/$($Control.patch)"
    if (-not (Test-Path -LiteralPath $patch -PathType Leaf)) { throw "control patch is missing: $patch" }
    $patchSha256 = Get-FileSha256 $patch
    $key = (Get-JsonIdentity ([ordered]@{ tree = $tree; patch = $patchSha256; image = 'outputs-v2' })).Substring(0, 16)
    $directory = Join-Path $script:RepositoryRoot ".buk/fuzz/images/$([IO.Path]::GetFileNameWithoutExtension($Control.patch))-$key"
    $marker = Join-Path $directory 'fuzz-control-image.json'
    if (Test-Path -LiteralPath $marker -PathType Leaf) { Write-Host "FUZZ control image reused: $directory"; return Read-Json $marker }
    if (Test-Path -LiteralPath $directory) { Remove-Item -LiteralPath $directory -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $archive = "$directory.tar"
    try {
        $null = Invoke-HarnessGit @('archive', '--format=tar', '-o', $archive, 'HEAD', '--', '.', ':(exclude)roadmap')
        & tar -xf $archive -C $directory
        if ($LASTEXITCODE -ne 0) { throw "could not extract the control export $archive" }
    } finally { if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force } }
    $check = Invoke-GitOutsideRepository $directory @('apply', '--check', $patch)
    if ($check.exitCode -ne 0) { throw "control patch $($Control.patch) no longer applies to HEAD; refresh it against the current owner:`n$($check.output)" }
    $apply = Invoke-GitOutsideRepository $directory @('apply', $patch)
    if ($apply.exitCode -ne 0) { throw "control patch $($Control.patch) failed to apply:`n$($apply.output)" }
    $solution = Join-Path $directory 'Buk.sln'
    if ((Invoke-Dotnet @('restore', $solution, '--locked-mode') "control image $($Control.name) restore") -ne 0) { throw "control image $($Control.name) failed to restore" }
    if ((Invoke-Dotnet @('build', $solution, '--configuration', 'Release', '--no-restore') "control image $($Control.name)") -ne 0) { throw "control image $($Control.name) failed to build" }
    $suffix = Get-ReleaseTargetSuffix
    $compiler = [IO.Path]::Combine($directory, 'src', 'Buk.Compiler', 'bin', 'Release', $suffix, (Get-CompilerHostName))
    $assembly = [IO.Path]::Combine($directory, 'tests', 'Buk.Tests', 'bin', 'Release', $suffix, 'Buk.Tests.dll')
    $outputs = @((Split-Path -Parent $compiler), (Split-Path -Parent $assembly))
    $image = [ordered]@{
        patch = "tests/fuzz/controls/$($Control.patch)"
        patchSha256 = $patchSha256
        sourceTree = $tree
        directory = $directory
        compiler = $compiler
        compilerSha256 = Get-FileSha256 $compiler
        testAssemblySha256 = Get-FileSha256 $assembly
        outputDirectories = $outputs
        outputsSha256 = Get-FuzzImageOutputsIdentity $outputs $directory
    }
    Write-HarnessJson $marker $image
    return Read-Json $marker
}

# Runs one test selection with extra environment variables, against the checkout's verified
# build (evidence recorded like `test`) or against a control image (its own outputs).
function Invoke-FuzzTests([string] $Filter, [hashtable] $Environment, $Image, [string] $ResultsDirectory) {
    $prior = @{}
    foreach ($name in $Environment.Keys) { $prior[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $Environment[$name]) }
    # A soak's own budget sets its hang timeout (Get-TestHangTimeout); a test control has none.
    $hangTimeout = Get-TestHangTimeout ([int]("0$($Environment['BUK_FUZZ_SECONDS'])")) -Filter $Filter
    try {
        if (-not $Image) { Invoke-Tests $Filter -HangTimeout $hangTimeout; return }
        $priorCompiler = $env:BUK_COMPILER_PATH
        try {
            $env:BUK_COMPILER_PATH = $Image.compiler
            $project = Join-Path $Image.directory 'tests/Buk.Tests/Buk.Tests.fsproj'
            $exit = Invoke-Dotnet @('test', $project, '--configuration', 'Release', '--no-build', '--logger', 'trx', '--results-directory', $ResultsDirectory, '--blame-hang-timeout', $hangTimeout, '--blame-hang-dump-type', 'none', '--filter', $Filter) "control image $($Image.patch) tests"
        } finally { $env:BUK_COMPILER_PATH = $priorCompiler }
        if ($exit -ne 0) { throw "control image $($Image.patch): the selection failed" }
        if ((Get-FileSha256 $Image.compiler) -cne $Image.compilerSha256 -or (Get-FuzzImageOutputsIdentity @($Image.outputDirectories) $Image.directory) -cne $Image.outputsSha256) { throw "control image $($Image.patch) changed during its run" }
    } finally { foreach ($name in $Environment.Keys) { [Environment]::SetEnvironmentVariable($name, $prior[$name]) } }
}

# One run of a fuzz target; returns its fuzz-run.json.
function Invoke-FuzzTarget([string] $Target, [string] $Directory, [int] $RunSeed, [int] $RunCases, [int] $RunSeconds, [string] $ControlName, $Image, [string[]] $Detect = @()) {
    New-Item -ItemType Directory -Force -Path $Directory | Out-Null
    if ($Target -ceq 'borrow-program') { return Invoke-BorrowProgramFuzz $Directory $RunSeed $RunCases $RunSeconds $ControlName $Image }
    $environment = @{
        BUK_FUZZ_TARGET = $Target; BUK_FUZZ_SEED = "$RunSeed"; BUK_FUZZ_CASES = "$RunCases"; BUK_FUZZ_SECONDS = "$RunSeconds"
        BUK_FUZZ_OUTPUT = $Directory; BUK_FUZZ_CONTROL = $ControlName; BUK_FUZZ_DETECT = ($Detect -join ',')
    }
    Invoke-FuzzTests 'FullyQualifiedName~FuzzSoakTests.soak' $environment $Image (Join-Path $Directory 'results')
    $record = Join-Path $Directory 'fuzz-run.json'
    if (-not (Test-Path -LiteralPath $record -PathType Leaf)) { throw "fuzz target $Target wrote no run record ($record)" }
    $run = Read-Json $record
    # The bki-relation soak's genuine twin writes its admitted and refused counts beside the run.
    $twin = Join-Path $Directory 'genuine-twin.json'
    if (Test-Path -LiteralPath $twin -PathType Leaf) { $run | Add-Member -NotePropertyName genuineTwin -NotePropertyValue (Read-Json $twin) }
    return $run
}

# The finding kind of one borrow-program case of the first (4-worker) run against its 1-worker
# twin, or $null. Soundness and crash classes, an unlocated family rejection, a twin that
# disagrees with its base (including a source-free twin), a case without a verdict and any
# disagreement between the two runs are findings; other precision classes are observations.
function Get-BorrowProgramFindingKind($Record, $Other, [string] $Shape, [string] $OtherShape) {
    $family = $Record.id -match '(^|/)f-[^/]+$'
    if ($Record.class -cin @('wrong-code', 'internal-error', 'tool-error', 'twin-mismatch', 'no-verdict')) { return $Record.class }
    if ($family -and $Record.class -ceq 'wrong-diagnostic') { return 'unlocated-rejection' }
    if (-not $Other -or $Shape -cne $OtherShape) { return 'nondeterministic' }
    return $null
}

# The verdict of one fuzz run. A soak is clean only when it completed its whole case budget with
# no finding. A control is detected only when it showed a detection kind and its production
# replay completed every replayed case with no finding of any kind.
function Get-FuzzVerdict($Run, [int] $RunCases, $Control, $Production, [int] $ReplayCases) {
    if (-not $Control) {
        if (@($Run.findings).Count) { return 'findings' }
        if ([int] $Run.completed -lt $RunCases) { return 'incomplete' }
        return 'clean'
    }
    if (-not @($Run.findings | Where-Object { @($Control.detect) -ccontains $_.kind }).Count) { return 'not-detected' }
    if (@($Production.findings | Where-Object { @($Control.detect) -ccontains $_.kind }).Count) { return 'production-shows-detection-kind' }
    if (@($Production.findings).Count) { return 'production-findings' }
    if ([int] $Production.completed -lt $ReplayCases) { return 'production-incomplete' }
    return 'detected'
}

# The borrow-program target: tools/borrow-matrix.ps1 generates `fuzz:<cases>` (half model rows
# with their metamorphic and source-free twins, half notCovered family cases), builds each case
# in-process and runs every accepted case natively under the T1.4 oracle. A second run with one
# worker must agree case by case (determinism). Findings are the soundness and crash classes
# (wrong-code, internal-error, tool-error), an unlocated rejection of a family case and any
# disagreement between the two runs; precision classes of model rows are recorded as observations.
function Invoke-BorrowProgramFuzz([string] $Directory, [int] $RunSeed, [int] $RunCases, [int] $RunSeconds, [string] $ControlName, $Image) {
    $root = if ($Image) { $Image.directory } else { $script:RepositoryRoot }
    $exits = [ordered]@{}
    $wall = [ordered]@{}
    $runs = foreach ($jobs in @(4, 1)) {
        $output = Join-Path $Directory "matrix-jobs$jobs"
        $prior = $env:GIT_CEILING_DIRECTORIES
        try {
            if ($Image) { $env:GIT_CEILING_DIRECTORIES = Split-Path -Parent $root }
            Push-Location $root
            try {
                $watch = [Diagnostics.Stopwatch]::StartNew()
                & pwsh -NoProfile -File (Join-Path $root 'tools/borrow-matrix.ps1') run -Selection "fuzz:$RunCases" -Seed $RunSeed -Twins -Jobs $jobs -Output $output -FailOn 'stale-known-failure' | Out-Host
                $exits["jobs$jobs"] = $LASTEXITCODE
                $wall["jobs$jobs"] = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
            }
            finally { Pop-Location }
        } finally { $env:GIT_CEILING_DIRECTORIES = $prior }
        $results = Join-Path $output 'results.json'
        if (-not (Test-Path -LiteralPath $results -PathType Leaf)) { throw "borrow-program fuzz: the matrix run wrote no results ($output)" }
        , @((Read-Json $results).cases)
    }
    $first, $second = $runs
    $byId = @{}
    foreach ($record in $second) { $byId[$record.id] = $record }
    $shape = { param($Record) "$($Record.class)|$($Record.outcome.kind)|$($Record.outcome.runExit)|$(@($Record.outcome.diagnostics | ForEach-Object { $_.id }) -join ',')" }
    # Findings and completion count generated programs: a twin belongs to the program it rewrites.
    $programs = [Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
    $programOf = { param($Record) $name = if ($Record.twinOf) { [string] $Record.twinOf } else { ([string] $Record.id -split '/')[-1] }; if (-not $programs.ContainsKey($name)) { $programs[$name] = $programs.Count }; $programs[$name] }
    $findings = [Collections.Generic.List[object]]::new()
    $observations = [Collections.Generic.SortedDictionary[string, int]]::new([StringComparer]::Ordinal)
    for ($index = 0; $index -lt $first.Count; $index++) {
        $record = $first[$index]
        $other = if ($byId.ContainsKey($record.id)) { $byId[$record.id] } else { $null }
        $kind = Get-BorrowProgramFindingKind $record $other (& $shape $record) $(if ($other) { & $shape $other } else { '' })
        $program = & $programOf $record
        if ($kind) { $findings.Add([ordered]@{ case = $program; record = $index; kind = $kind; detail = "$($record.id): $(& $shape $record) $($record.outcome.failure)" }) }
        elseif ($record.class -cnotin @('ok', 'known-failure')) { $observations[$record.class] = 1 + $(if ($observations.ContainsKey($record.class)) { $observations[$record.class] } else { 0 }) }
    }
    $run = [ordered]@{
        schemaVersion = 'buk.fuzz-run.v1'; target = 'borrow-program'; seed = $RunSeed; casesBudget = $RunCases; secondsBudget = $RunSeconds
        control = $ControlName; completed = $programs.Count; records = $first.Count; matrixExits = $exits
        # The whole selection is drawn and built at once, so a detection is evidenced within the
        # first (4-worker) run's wall time.
        runSeconds = $wall; findings = @($findings); firstFinding = $(if ($findings.Count) { $findings[0].case } else { $null })
        observations = $observations; coverage = [ordered]@{ families = @($first | Where-Object { $_.id -match '(^|/)f-[^/]+$' }).Count; modelRows = @($first | Where-Object { $_.id -notmatch '(^|/)f-[^/]+$' }).Count }
    }
    Write-HarnessJson (Join-Path $Directory 'fuzz-run.json') $run
    return Read-Json (Join-Path $Directory 'fuzz-run.json')
}

# `fuzz`: a recorded soak of one target on the verified build, or one control on its image.
function Invoke-Fuzz([string] $Target, [string] $ControlName, [int] $RunSeed, [int] $RunCases, [int] $RunSeconds, [string] $OutputDirectory) {
    if ([bool] $Target -eq [bool] $ControlName) { throw 'fuzz takes exactly one of -Target <relation|borrow-program|bki-relation> or -Control <name>' }
    if ($Target -and $script:FuzzTargets -cnotcontains $Target) { throw "unknown fuzz target '$Target'; use $($script:FuzzTargets -join ', ')" }
    $control = if ($ControlName) { Get-FuzzControl $ControlName } else { $null }
    if ($RunCases -lt 1 -or $RunSeconds -lt 1) { throw 'fuzz needs a positive -Cases and -Seconds budget (the gate table names them)' }
    $label = if ($control) { "control-$($control.name)" } else { $Target }
    $directory = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory, $script:RepositoryRoot) } else { Join-Path $script:RepositoryRoot ('.buk/fuzz/runs/' + $label + '-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')) }
    if ((Test-Path -LiteralPath $directory) -and @(Get-ChildItem -LiteralPath $directory -Force).Count) { throw "fuzz output directory is not empty: $directory" }
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $record = [ordered]@{
        schemaVersion = $script:FuzzRecordSchema
        command = "pwsh ./tools/buk.ps1 fuzz $(if ($control) { "-Control $($control.name)" } else { "-Target $Target" }) -Seed $RunSeed -Cases $RunCases -Seconds $RunSeconds"
        head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        tree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
        trackedContentDigest = Get-TrackedContentDigest
        startedUtc = [DateTime]::UtcNow.ToString('o')
        budgets = [ordered]@{ seed = $RunSeed; cases = $RunCases; seconds = $RunSeconds }
    }
    $verdict = $null
    if (-not $control) {
        Ensure-ReleaseBuild
        $run = Invoke-FuzzTarget $Target (Join-Path $directory 'run') $RunSeed $RunCases $RunSeconds $null $null
        $record.target = $Target
        $record.run = $run
        $verdict = Get-FuzzVerdict $run $RunCases $null $null 0
    } else {
        $image = Get-FuzzControlImage $control
        $record.control = [ordered]@{ name = $control.name; kind = $control.kind; removes = $control.removes; image = $image }
        if ($control.kind -ceq 'test') {
            $environment = @{}
            foreach ($property in $control.environment.PSObject.Properties) { $environment[$property.Name] = [string] $property.Value }
            Invoke-FuzzTests $control.filter $environment $image (Join-Path $directory 'results')
            # The production sibling: the same selection on the verified build, without the
            # control's environment, must pass too (production rejects what the image accepts).
            Ensure-ReleaseBuild
            Invoke-FuzzTests $control.filter @{} $null $null
            $record.production = [ordered]@{ filter = $control.filter; passed = $true }
            $verdict = 'detected'
        } else {
            $run = Invoke-FuzzTarget $control.target (Join-Path $directory 'control') $RunSeed $RunCases $RunSeconds $control.name $image @($control.detect)
            $record.target = $control.target
            $record.run = $run
            $detection = @($run.findings | Where-Object { @($control.detect) -ccontains $_.kind } | Select-Object -First 1)
            if (-not $detection.Count) { $verdict = Get-FuzzVerdict $run $RunCases $control $null 0 }
            else {
                # The production image on the same seed and cases must not show the detected kind.
                Ensure-ReleaseBuild
                # A raw case stream is a prefix of the run; a generated program selection is drawn whole, so it replays whole.
                $replayCases = if ($control.target -ceq 'borrow-program') { $RunCases } else { [int] $detection[0].case + 1 }
                $production = Invoke-FuzzTarget $control.target (Join-Path $directory 'production') $RunSeed $replayCases $RunSeconds $null $null
                $record.production = $production
                $verdict = Get-FuzzVerdict $run $RunCases $control $production $replayCases
                $record.detection = [ordered]@{ case = [int] $detection[0].case; kind = $detection[0].kind; detail = $detection[0].detail; casesBudget = $RunCases }
            }
        }
    }
    $record.verdict = $verdict
    $record.finishedUtc = [DateTime]::UtcNow.ToString('o')
    Write-HarnessJson (Join-Path $directory 'fuzz-record.json') $record
    Write-Host "FUZZ $label $verdict -> $(Join-Path $directory 'fuzz-record.json')"
    if ($verdict -cnotin @('clean', 'detected')) { throw "fuzz $label`: $verdict (see $directory)" }
}

# Runs the compile-time scaling measurement (tools/compile-scale.ps1) on the
# verified build. Results go to -Output (default .buk/scale/<timestamp>).
function Invoke-Scale([Collections.Generic.IDictionary[string,object]] $CommandParameters) {
    Ensure-ReleaseBuild
    $identity = Get-CandidateIdentity
    $identity.patchIdentity = Get-PatchIdentity $identity.baseIdentity $identity.treeIdentity
    $directory = if ($Output) { [IO.Path]::GetFullPath($Output, $script:RepositoryRoot) } else { Join-Path $script:RepositoryRoot ('.buk/scale/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')) }
    # Gate rows measure the user command, the image's client (ruling R10).
    $parameters = @{ Bukc = (Get-BukClientPath); RepositoryRoot = $script:RepositoryRoot; OutputDirectory = $directory; CandidateIdentity = $identity; Repeat = $Repeat; Seed = $Seed; SkipRust = $SkipRust; SkipBsum = $SkipBsum; Workloads = $Workloads; Trace = $Trace; SessionEdits = $SessionEdits; OrdinaryBuilds = $OrdinaryBuilds; ViaHost = $ViaHost }
    if ($PathologyStatements) { $parameters.PathologyStatements = $PathologyStatements }
    if ($PathologyGrowth) { $parameters.PathologyGrowth = $true }
    if ($CommandParameters.ContainsKey('LoanCounts')) { $parameters.LoanCounts = $LoanCounts }
    if ($CommandParameters.ContainsKey('SummaryMembers')) { $parameters.SummaryMembers = $SummaryMembers }
    if ($BaselineCompiler) { $parameters.BaselineCompiler = [IO.Path]::GetFullPath($BaselineCompiler, $script:RepositoryRoot) }
    if ($Optimization) { $parameters.Optimization = $Optimization }
    $parameters.BaselineOptimization = $BaselineOptimization
    if ($Sizes) { $parameters.Sizes = $Sizes }
    & (Join-Path $PSScriptRoot 'compile-scale.ps1') @parameters
    Assert-SameIdentity $identity (Get-CandidateIdentity)
    Assert-ReleaseBuild
}

# ---- Clean ----

# Removes one generated tree without traversing reparse points: a symlink or
# junction is deleted as a link and its target is never visited.
function Remove-TreeWithoutFollowing([IO.FileSystemInfo] $Entry) {
    if ($Entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        if ($IsWindows -and $Entry -is [IO.DirectoryInfo]) { [IO.Directory]::Delete($Entry.FullName, $false) } else { [IO.File]::Delete($Entry.FullName) }
        return
    }
    if ($Entry -is [IO.DirectoryInfo]) {
        foreach ($child in @($Entry.EnumerateFileSystemInfos())) { Remove-TreeWithoutFollowing $child }
        [IO.Directory]::Delete($Entry.FullName, $false)
        return
    }
    if ($Entry.Attributes -band [IO.FileAttributes]::ReadOnly) { $Entry.Attributes = $Entry.Attributes -band -bnot [IO.FileAttributes]::ReadOnly }
    [IO.File]::Delete($Entry.FullName)
}

# A clean target must be a direct, named child of its fixed generated parent, and
# neither that parent nor any of its ancestors below the root may be a reparse
# point (a linked parent would redirect deletion outside the checkout).
function Assert-CleanTarget([string] $Path, [string] $AllowedParent, [string] $Root) {
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    $resolved = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $parent = [IO.Path]::GetFullPath($AllowedParent).TrimEnd('\', '/')
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $name = [IO.Path]::GetFileName($resolved)
    if (-not $name -or $name -in @('.', '..') -or -not [string]::Equals([IO.Path]::GetDirectoryName($resolved), $parent, $comparison) -or
        -not $parent.StartsWith($rootPath + [IO.Path]::DirectorySeparatorChar, $comparison)) { throw "unsafe generated-directory cleanup target '$resolved'" }
    for ($cursor = $parent; $cursor.Length -gt $rootPath.Length; $cursor = [IO.Path]::GetDirectoryName($cursor)) {
        if ([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) { throw "unsafe generated-directory cleanup parent is a link '$cursor'" }
    }
}

# Names referenced by any validation receipt: every test-results path component
# and every 32-hex token. An unreadable receipt aborts cleanup (fail closed).
function Get-ReceiptReferencedNames([string] $Root) {
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $receipts = Join-Path $Root '.buk/receipts'
    if (-not (Test-Path -LiteralPath $receipts -PathType Container)) { return , $names }
    foreach ($file in Get-ChildItem -LiteralPath $receipts -Filter '*.json' -File -Recurse -ErrorAction Stop) {
        $text = [IO.File]::ReadAllText($file.FullName)
        foreach ($match in [regex]::Matches($text, 'test-results(?:\\\\|\\|/)+(?<name>[^\\/"\s]+)')) { [void] $names.Add($match.Groups['name'].Value) }
        foreach ($match in [regex]::Matches($text, '(?<![0-9A-Fa-f])[0-9A-Fa-f]{32}(?![0-9A-Fa-f])')) { [void] $names.Add($match.Value) }
    }
    return , $names
}

function Get-TreeSize([IO.DirectoryInfo] $Directory) {
    $bytes = 0L
    foreach ($entry in $Directory.EnumerateFileSystemInfos()) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
        $bytes += if ($entry -is [IO.DirectoryInfo]) { Get-TreeSize $entry } else { $entry.Length }
    }
    return $bytes
}

# Garbage-collects generated test directories older than the retention window:
# children of .buk/test-artifacts, artifacts/tests, .buk/test-results (except
# test-results directories named by a receipt), leftover .buk/linux-lane copies and the raw
# record directories of `test -VerifyShadow` (.buk/verify-shadow). Dry run by default (counts; sizes
# only with -Measure); -Apply deletes without following links.
function Invoke-ArtifactClean([string] $Root = $script:RepositoryRoot, [int] $RetentionHours = 72, [switch] $Apply, [switch] $Measure, [DateTime] $NowUtc = [DateTime]::UtcNow) {
    if ($RetentionHours -lt 1) { throw 'clean requires -RetentionHours of at least 1' }
    $cutoff = $NowUtc.AddHours(-$RetentionHours)
    $referenced = Get-ReceiptReferencedNames $Root
    Write-Host "CLEAN $(if ($Apply) { 'apply' } else { 'dry-run' }) (retention ${RetentionHours}h; cutoff $($cutoff.ToString('O')))"
    $summary = [Collections.Generic.List[object]]::new()
    $failures = [Collections.Generic.List[string]]::new()
    # The user compiler image that ready-to-run.json names, and the publisher's check
    # directory, stay protected; older images are generated output like any other.
    $currentImage = $null
    $pointer = Join-Path $Root '.buk/compiler/ready-to-run.json'
    if (Test-Path -LiteralPath $pointer -PathType Leaf) {
        try { $currentImage = [IO.Path]::GetFileName(([string](Read-Json $pointer).directory).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)) } catch { $currentImage = $null }
    }
    foreach ($relative in @('.buk/test-artifacts', 'artifacts/tests', '.buk/test-results', '.buk/linux-lane', '.buk/compiler', '.buk/verify-shadow')) {
        $parent = Join-Path $Root $relative
        $row = [ordered]@{ target = $relative; total = 0; eligible = [Collections.Generic.List[string]]::new(); protected = 0; bytes = $null; removed = 0 }
        $summary.Add($row)
        if (-not (Test-Path -LiteralPath $parent -PathType Container)) { Write-Host "  ${relative}: absent"; continue }
        foreach ($directory in [IO.DirectoryInfo]::new($parent).EnumerateDirectories()) {
            $row.total++
            if ($directory.LastWriteTimeUtc -ge $cutoff) { continue }
            if ($relative -eq '.buk/test-results' -and $referenced.Contains($directory.Name)) { $row.protected++ }
            elseif ($relative -eq '.buk/compiler' -and ($directory.Name -ceq $currentImage -or $directory.Name -ceq 'image-check')) { $row.protected++ }
            else { $row.eligible.Add($directory.FullName) }
        }
        if ($Measure) { $row.bytes = [long]0; foreach ($path in $row.eligible) { $row.bytes += Get-TreeSize ([IO.DirectoryInfo]::new($path)) } }
        $size = if ($Measure) { '{0:N1} MiB' -f ($row.bytes / 1MB) } else { 'size: pass -Measure' }
        Write-Host ("  {0}: {1} directories, {2} older than retention, {3} receipt-protected; {4}" -f $relative, $row.total, ($row.eligible.Count + $row.protected), $row.protected, $size)
        if (-not $Apply) { continue }
        foreach ($path in $row.eligible) {
            try { Assert-CleanTarget $path $parent $Root; Remove-TreeWithoutFollowing ([IO.DirectoryInfo]::new($path)); $row.removed++ }
            catch { $failures.Add("${path}: $($_.Exception.Message)") }
        }
        Write-Host "  ${relative}: removed $($row.removed)"
    }
    if (-not $Apply) { Write-Host 'CLEAN dry run only; re-run with -Apply to delete the eligible directories.' }
    if ($failures.Count -gt 0) { throw ("clean could not remove $($failures.Count) directories:`n" + ($failures -join "`n")) }
    return $summary
}

# ---- Context ----

# Session briefing on stdout from Git state only; fetches origin main only with -Fetch.
function Invoke-Context([switch] $Fetch) {
    $branch = Get-CurrentBranch
    $remote = if ($Fetch) { Update-OriginMain } else { Get-OriginMainTip }
    $status = @(Split-GitList (Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all')) | Where-Object { $_ -match '^[ MADRCU?!]{2} ' })
    Write-Output "root        $($script:RepositoryRoot)"
    Write-Output "branch      $(if ($branch) { $branch } else { '(detached)' })"
    Write-Output "HEAD        $((Invoke-HarnessGit @('log', '-1', '--format=%h %s')).Trim())"
    Write-Output "worktree    $(if ($status.Count) { "dirty ($($status.Count) entries)" } else { 'clean' })"
    if ($remote) {
        $counts = (Invoke-HarnessGit @('rev-list', '--left-right', '--count', "HEAD...$remote")).Trim() -split '\s+'
        $age = (Invoke-HarnessGit @('log', '-1', '--format=%cr', $remote)).Trim()
        Write-Output "origin/main $($remote.Substring(0, 12)) ($(if ($Fetch) { 'fetched now' } else { 'last fetch; -Fetch refreshes' }); committed $age); ahead $($counts[0]), behind $($counts[1])"
    }
    else { Write-Output 'origin/main unknown (no refs/remotes/origin/main; run context -Fetch)' }
    $slice = if ($branch) { Get-ActiveSlice $branch } else { $null }
    Write-Output "slice       $(if ($slice) { "$($slice.id) ($($slice.branch); spec $($slice.spec))" } else { 'none' })"
    if ($remote) {
        $changes = Get-BranchChangedPaths
        Write-Output "changes     $($changes.paths.Count) paths vs merge-base $($changes.base.Substring(0, 12))"
        foreach ($path in @($changes.paths | Select-Object -First 40)) { Write-Output "            $path" }
        if ($changes.paths.Count -gt 40) { Write-Output "            ... $($changes.paths.Count - 40) more" }
        Write-Output "review tier $(if ($changes.paths.Count) { "$(Get-EffectiveReviewTier $changes.base $changes.paths $changes.tree) (reviewers: A=1, B=1, C=3)" } else { 'none (no changes)' })"
        if ($changes.paths.Count) {
            # Advisory only: validate, land and publish enforce it (Assert-ProfileCoversChanges).
            $docsText = try {
                $rules = Get-PublishedPathRules $changes.base 'buk-docs-paths'
                $ineligible = @($changes.paths | Where-Object { -not (Test-DocsPath $_ $rules) })
                if ($ineligible.Count) { "not eligible ($(@($ineligible | Select-Object -First 3) -join ', '))" } else { 'eligible: validate -Profile docs' }
            }
            catch { "unknown ($($_.Exception.Message))" }
            Write-Output "docs profile $docsText"
        }
        $selection = Get-AffectedTestSelection (Get-AffectedSelectionPaths $changes.base $changes.paths) (Read-TestAffinity)
        $wide = @($selection.fullSuite) + @($selection.unmapped | ForEach-Object { "$_ (unmapped)" })
        Write-Output "affected    $(if ($wide.Count) { "full suite required (-AllowFullSuite): $($wide -join '; ')" } elseif ($selection.filter) { $selection.filter } else { 'no affected tests' })"
    }
    $specDirectory = Join-Path $script:RepositoryRoot 'roadmap/slices'
    if (Test-Path -LiteralPath $specDirectory -PathType Container) {
        $specs = @(Get-ChildItem -LiteralPath $specDirectory -Filter '*.md' -File | Sort-Object Name)
        Write-Output "slice specs $($specs.Count) in roadmap/slices"
        foreach ($spec in $specs) { Write-Output ('            {0,-28} {1}' -f $spec.BaseName, "$(Get-FirstMarkdownHeading $spec.FullName)") }
    }
}

# ---- Architecture ----

# The ledger declares physical ownership, not inferred F# dependencies. Compile
# order/signatures enforce language boundaries; these finite checks guard inventory
# and named prohibitions. Review still establishes semantic ownership and prose quality.
function Test-ArchitectureInventory([string] $Root, $Compiled, $Architecture) {
    $groups = @($Architecture.implementationGroups)
    $seenGroups = @{}
    $seenFiles = @{}
    foreach ($group in $groups) {
        if (-not $group.id -or $seenGroups.ContainsKey($group.id)) { throw 'duplicate or missing implementation group owner' }
        foreach ($field in @('ownerIds', 'files', 'uses', 'stateLifetime', 'constructs')) {
            if ($field -notin $group.PSObject.Properties.Name) { throw "implementation group '$($group.id)' lacks '$field'" }
        }
        if (-not $group.stateLifetime -or @($group.files).Count -eq 0) { throw "empty implementation group '$($group.id)'" }
        foreach ($owner in @($group.ownerIds)) {
            if ($owner -cnotin @($Architecture.owners.id)) { throw "unknown logical owner '$owner'" }
        }
        # Requiring earlier declared groups makes the permission graph acyclic.
        foreach ($dependency in @($group.uses)) {
            if (-not $seenGroups.ContainsKey($dependency)) { throw "upward or unknown group permission '$($group.id)' -> '$dependency'" }
        }
        $seenGroups[$group.id] = $true
        $previousPosition = -1
        foreach ($path in @($group.files)) {
            if ($seenFiles.ContainsKey($path)) { throw "duplicate implementation file owner '$path'" }
            if (-not $Compiled.Contains($path)) { throw "uncompiled implementation file '$path'" }
            $position = $Compiled.IndexOf($path)
            if ($position -le $previousPosition) { throw "implementation group compile order differs for '$path'" }
            $previousPosition = $position
            $seenFiles[$path] = $group.id
            if ($path.EndsWith('.fsi')) {
                if ($position + 1 -ge $Compiled.Count -or $Compiled[$position + 1] -cne ($path -replace '\.fsi$', '.fs')) {
                    throw "signature must immediately precede implementation '$path'"
                }
            }
        }
    }
    foreach ($path in $Compiled) {
        if (-not $seenFiles.ContainsKey($path)) { throw "unclassified compiled source '$path'" }
    }
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $Root 'src') -File -Recurse | Where-Object { $_.Extension -in '.fs', '.fsi' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }) {
        $path = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        if (-not $seenFiles.ContainsKey($path)) { throw "unclassified production source '$path'" }
    }
}

function Get-LfFileSha256([string] $Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $bytes = $bytes[3..($bytes.Length - 1)]
    }
    $text = [Text.Encoding]::UTF8.GetString($bytes).Replace("`r`n", "`n").Replace("`r", "`n")
    $normalized = [Text.Encoding]::UTF8.GetBytes($text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return (($sha.ComputeHash($normalized) | ForEach-Object { $_.ToString('x2') }) -join '')
    }
    finally {
        $sha.Dispose()
    }
}

function Test-CompilerDocumentation([string] $Root, $Compiled, $Architecture, $PreviousArchitecture) {
    # This published inventory fixes the initial byte identities. HEAD additionally
    # prevents restoring an exemption removed by an earlier publication. Fixtures
    # supply their own previous ledger, so they never depend on a temporary Git repo.
    # Hash LF-normalized UTF-8 so a Windows autocrlf working copy matches the
    # committed inventory blob instead of failing on CR bytes.
    $inventoryPath = Join-Path $Root 'roadmap/compiler-modularization/source-inventory.json'
    if ((Get-LfFileSha256 $inventoryPath) -cne '13bd7ff49f9d15fcef075f8fa6186caa91b7bf3ec7ec0dc1f7e9b55e394d7d0e') {
        throw 'compiler documentation baseline inventory changed'
    }
    $inventory = Read-Json $inventoryPath
    $ratchet = $Architecture.documentationRatchet
    if (-not $ratchet -or $ratchet.baselineCommit -cne $inventory.baselineCommit -or 'exemptions' -notin $ratchet.PSObject.Properties.Name) { throw 'missing or changed compiler documentation baseline' }
    $initial = @{}
    foreach ($file in $inventory.files) { $initial[$file.path] = $file.sha256 }
    $previous = if ($null -ne $PreviousArchitecture.documentationRatchet) { @($PreviousArchitecture.documentationRatchet.exemptions.path) } else { @($initial.Keys) }
    $exempt = @{}
    foreach ($file in @($ratchet.exemptions)) {
        if (-not $initial.ContainsKey($file.path) -or $file.sha256 -cne $initial[$file.path] -or $file.path -cnotin $previous -or $exempt.ContainsKey($file.path)) { throw "compiler documentation exemption grew or changed '$($file.path)'" }
        if (-not $Compiled.Contains($file.path)) { throw "stale compiler documentation exemption '$($file.path)'" }
        $exempt[$file.path] = $file.sha256
    }
    foreach ($path in $Compiled) {
        $absolute = Join-Path $Root $path
        $source = Get-Content -Raw -LiteralPath $absolute
        # Presence only: labels must belong to ordinary line comments preceding code.
        $header = [regex]::Match($source, '\A(?:\uFEFF)?(?:\s*//[^\r\n]*(?:\r?\n|$)|\s*\r?\n)*').Value
        $documented = $true
        foreach ($label in @('What this file is:', 'What it does:', 'Why and how:')) {
            if ($header -notmatch ('(?m)^\s*//\s*' + [regex]::Escape($label))) { $documented = $false }
        }
        if ($exempt.ContainsKey($path)) {
            if ($documented) { throw "remove completed compiler documentation exemption '$path'" }
            if ((Get-FileHash -LiteralPath $absolute -Algorithm SHA256).Hash.ToLowerInvariant() -cne $exempt[$path]) { throw "edited compiler source requires documentation '$path'" }
        }
        elseif (-not $documented) { throw "compiler source lacks maintainer overview '$path'" }
    }
}

# Mask comments and, normally, string literals before named source prohibitions.
# Nested F# block comments require a depth counter; strings are consumed as units
# so comment delimiters inside them do not change that depth. This is a lexical
# filter for finite checks, not an F# dependency/type analyzer.
# -KeepLiterals keeps the text of string and character literals (comments stay masked), for the
# NR1 format-specifier check, which reads literals only.
function Get-ArchitectureCode([string] $Source, [switch] $KeepNativeLibraryStrings, [switch] $KeepLiterals, [ref] $Cursor = ([ref] 0), [int] $ClosingBraces = 0) {
    $result = [Text.StringBuilder]::new()
    $position = $Cursor.Value
    $depth = 0
    $braces = 0
    $comments = [regex]::new('\(\*|\*\)')
    $tokens = [regex]::new('//[^\r\n]*|\(\*|(?:\$+@?|@\$+)(?:"""|")|[{}]|''(?:\\(?:u[0-9a-fA-F]{4}|U[0-9a-fA-F]{8}|[0-9]{3}|.)|[^''\\\r\n])''|"""[\s\S]*?"""|@"(?:[^"]|"")*"|"(?:\\[\s\S]|[^"\\])*"')
    while ($position -lt $Source.Length) {
        $match = if ($depth -gt 0) { $comments.Match($Source, $position) } else { $tokens.Match($Source, $position) }
        # Absolute coordinates avoid rescanning/copying the remaining source.
        # Whitespace masks prevent neighboring identifiers from joining together.
        $start = if ($match.Success) { $match.Index } else { $Source.Length }
        $prefix = $Source.Substring($position, $start - $position)
        [void] $result.Append($(if ($depth -gt 0) { [regex]::Replace($prefix, '[^\r\n]', ' ') } else { $prefix }))
        if (-not $match.Success) { $position = $Source.Length; break }
        $token = $match.Value
        $comment = $depth -gt 0 -or $token.StartsWith('//') -or $token -eq '(*'
        if (-not $comment -and $token -match '^(?:\$+@?|@\$+)"') {
            # Literal spans are masked, but interpolation holes recursively use
            # the same code filter. Hole braces inside strings/comments do not
            # end the expression; nested record braces have their own depth.
            $delimiter = if ($token.EndsWith('"""')) { '"""' } else { '"' }
            $arity = @($token.ToCharArray() | Where-Object { $_ -eq '$' }).Count
            $verbatim = $token.Contains('@')
            [void] $result.Append(' ' * $token.Length)
            $position = $start + $token.Length
            while ($position -lt $Source.Length) {
                if ($delimiter -eq '"' -and -not $verbatim -and $Source[$position] -eq '\') {
                    [void] $result.Append('  '); $position += 2; continue
                }
                if ($verbatim -and [string]::CompareOrdinal($Source, $position, '""', 0, 2) -eq 0) {
                    [void] $result.Append('  '); $position += 2; continue
                }
                if ([string]::CompareOrdinal($Source, $position, $delimiter, 0, $delimiter.Length) -eq 0) {
                    [void] $result.Append(' ' * $delimiter.Length); $position += $delimiter.Length; break
                }
                if ($Source[$position] -eq '{') {
                    $run = 1
                    while ($position + $run -lt $Source.Length -and $Source[$position + $run] -eq '{') { $run++ }
                    [void] $result.Append(' ' * $run); $position += $run
                    if ($run % (2 * $arity) -ge $arity) {
                        $hole = [ref] $position
                        [void] $result.Append((Get-ArchitectureCode $Source -KeepNativeLibraryStrings:$KeepNativeLibraryStrings -KeepLiterals:$KeepLiterals -Cursor $hole -ClosingBraces $arity))
                        $position = $hole.Value
                    }
                    continue
                }
                [void] $result.Append($(if ($KeepLiterals -or $Source[$position] -in "`r", "`n") { $Source[$position] } else { ' ' }))
                $position++
            }
            continue
        }
        if (-not $comment -and $token -in '{', '}') {
            if ($token -eq '}' -and $ClosingBraces -gt 0 -and $braces -eq 0 -and [string]::CompareOrdinal($Source, $start, ('}' * $ClosingBraces), 0, $ClosingBraces) -eq 0) {
                [void] $result.Append(' ' * $ClosingBraces)
                $position = $start + $ClosingBraces
                break
            }
            if ($token -eq '{') { $braces++ } else { $braces-- }
            [void] $result.Append($token)
            $position = $start + 1
            continue
        }
        if ($token -eq '(*') { $depth++ } elseif ($token -eq '*)') { $depth-- }
        $libraryLiteral = $KeepNativeLibraryStrings -and $token -match '^@?"libLLVM(?:[."]|$)'
        [void] $result.Append($(if ($comment -or -not ($libraryLiteral -or $KeepLiterals)) { [regex]::Replace($token, '[^\r\n]', ' ') } else { $token }))
        $position = $start + $token.Length
    }
    $Cursor.Value = $position
    return $result.ToString()
}

# Compiler sources that used .NET reflection before decision NR1's gate (pre-existing debt,
# removed by later work; never extended except the decided NR1-REPLAY1 owner). ValueRewrite's
# cached store plans require registered-store coverage and fail-closed replay/range oracles
# (PERF-IDENTITY-001 R96/R103/R111). Formatting and text-key bans still apply to every source.
$script:ReflectionDebtSources = @('src/Buk.Base/StructuralFingerprint.fs', 'src/Buk.Compiler/CommandLine.fs', 'src/Buk.Semantics/ValueRewrite.fs')

# NR1 reflective formatting debt (PERF-IDENTITY-001 T4.11(f)): the `%A` specifiers each compiler
# source held when the gate was extended, counted exactly. The list only shrinks: a removed use is
# removed here in the same change (a stale count is refused), and a new use is refused.
$script:ReflectionFormatDebt = [ordered]@{
    'src/Buk.Compiler/CompilationDriver.fs' = 1
    'src/Buk.Compiler/ImportAdmission.fs' = 1
    'src/Buk.Compiler/PackageCompilation.fs' = 5
    'src/Buk.Mir/MirAsync.fs' = 1
    'src/Buk.Mir/MirCleanupVerification.fs' = 2
    'src/Buk.Mir/MirValueVerification.fs' = 5
    'src/Buk.Mir/Pipeline.fs' = 1
    'src/Buk.Semantics/Binding/DeclarationCompletion.fs' = 1
    'src/Buk.Semantics/Ffi.fs' = 1
    'src/Buk.Semantics/FfiTreaty.fs' = 1
    'src/Buk.Semantics/Hir/HirExpressionVerification.fs' = 2
    'src/Buk.Semantics/Imports/ImportedDeclarations.fs' = 1
}

# NR1 reflective text debt (PERF-IDENTITY-001 R69): named uses of `string` on structured values
# that the gate cannot see without types, kept because a digest is built from them (the async ABI
# digest: runtime program texts and host plans). Each row is an exact live-code fragment that
# must still occur in its source: a removed use is removed here in the same change (a stale row is
# refused). A type-aware check of new uses is a follow-up (R35).
$script:ReflectiveTextDebt = [ordered]@{
    'src/Buk.Codegen/RuntimePlan.fs' = @(
        'host.BodyParameterModes |> List.map string'
        'host.BodyParameterPassing |> List.map string'
        'string program ]'
    )
    'src/Buk.Codegen/RuntimePrograms.fs' = @(
        'lazy (string enqueueProgram)'
        'lazy (string allocateFrameProgram)'
        'lazy (string releaseFrameProgram)'
        'lazy (string enqueueProgram.ProgramBlocks)'
        'lazy (string allocateFrameProgram.ProgramBlocks)'
        'lazy (string releaseFrameProgram.ProgramBlocks)'
    )
}

# The reflective format specifiers `%A` and `%O` (with flags, width and precision; `%%` is an
# escaped percent) of one source, counted inside string literals only: $Literals masks comments
# and keeps literals, $Code masks both, so a match counts only where $Code is blank.
function Get-ReflectiveFormatCount([string] $Code, [string] $Literals, [string] $Specifier) {
    $count = 0
    foreach ($match in [regex]::Matches($Literals, "(?<!%)(?:%%)*%[-+0 ]*(?:\d+|\*)?(?:\.(?:\d+|\*))?$Specifier")) {
        if ([string]::IsNullOrWhiteSpace($Code.Substring($match.Index, $match.Length))) { $count++ }
    }
    return $count
}

# NR1 reflective text keys in masked live code: `string`, `sprintf` or `ToString` as the key of a
# keyed sort, dedupe, grouping or extremum (bare, `_.ToString()`, or anywhere inside a lambda or
# parenthesized key argument, including a `sortWith` comparer), and a `map string` (or
# `map (sprintf ...)`) whose result is sorted, deduplicated or made a set.
function Test-ReflectiveTextKey([string] $Code) {
    $keyed = '\b(?:sortBy|sortByDescending|sortWith|distinctBy|groupBy|countBy|minBy|maxBy)'
    if ($Code -cmatch "$keyed\s+(?:string|sprintf|_\s*\.\s*ToString)\b") { return $true }
    $argument = "$keyed\s*(?<argument>\((?>[^()]+|\((?<depth>)|\)(?<-depth>))*(?(depth)(?!))\))"
    foreach ($match in [regex]::Matches($Code, $argument)) {
        # `string` as a type (`(path: string)`, `list<string>`) is not a key.
        if ($match.Groups['argument'].Value -cmatch '(?<![:<]\s*)\b(?:string|sprintf)\b(?!\s*>)|\.\s*ToString\b') { return $true }
    }
    $mapped = '\bmap\s+(?:string\b|\(\s*(?:string|sprintf)\b(?>[^()]+|\((?<depth>)|\)(?<-depth>))*(?(depth)(?!))\))'
    $ordered = '\|>\s*(?:(?:List|Seq|Array)\s*\.\s*(?:sort|sortDescending|sortWith|distinct)|Set\s*\.\s*of(?:List|Seq|Array))\b'
    return $Code -cmatch "$mapped\s*$ordered"
}

function Test-Architecture([string] $Root = $script:RepositoryRoot, $PreviousArchitecture, $FormatDebt, $TextDebt) {
    $expected = @(
        'Buk.Base', 'Buk.SourceSyntax', 'Buk.Project', 'Buk.Semantics',
        'Buk.Mir', 'Buk.Codegen', 'Buk.Backend.Llvm', 'Buk.Compiler', 'Buk.Client'
    )
    $rank = @{}
    for ($index = 0; $index -lt $expected.Count; $index++) { $rank[$expected[$index]] = $index }

    $projects = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Filter '*.fsproj' -File -Recurse)
    $names = @($projects.BaseName | Sort-Object)
    if (@(Compare-Object ($expected | Sort-Object) $names).Count -gt 0) {
        throw "production project set differs from architecture: $($names -join ', ')"
    }

    $compiled = [System.Collections.Generic.List[string]]::new()
    foreach ($project in ($projects | Sort-Object { $rank[$_.BaseName] })) {
        [xml] $xml = Get-Content -Raw -LiteralPath $project.FullName
        # The repository uses literal compile lists. Reject MSBuild shaping rather
        # than pretending the raw XML inventory evaluates conditions/removals.
        foreach ($item in @($xml.SelectNodes('//Compile'))) {
            if ($item.ParentNode.Name -ne 'ItemGroup' -or $item.ParentNode.ParentNode.Name -ne 'Project' -or
                @($item.Attributes | Where-Object Name -NE 'Include').Count -gt 0 -or
                $item.ParentNode.HasAttribute('Condition') -or -not $item.HasAttribute('Include') -or
                $item.Include -match '[$@%;]') { throw 'production compile items must be unconditional literal Includes' }
        }
        if (@($xml.SelectNodes('//Import')).Count -gt 0) { throw 'production projects must not import alternate compile lists' }
        $compileItems = @($xml.Project.ItemGroup.Compile | Where-Object Include)
        if ($compileItems.Count -eq 0) { throw "empty placeholder production project '$($project.BaseName)'" }
        foreach ($item in $compileItems) {
            if ($item.Include -match '[*?]' -or [IO.Path]::GetExtension($item.Include) -notin '.fs', '.fsi') { throw 'production compile items must be explicit F# source paths' }
            $sourcePath = Join-Path $project.DirectoryName $item.Include
            $relative = [IO.Path]::GetRelativePath($Root, [IO.Path]::GetFullPath($sourcePath)).Replace('\', '/')
            if (-not $relative.StartsWith("src/$($project.BaseName)/", [StringComparison]::Ordinal)) { throw "compiled source escapes its project '$relative'" }
            if ($compiled.Contains($relative)) { throw "duplicate compile item '$relative'" }
            $compiled.Add($relative)
            if (-not (Test-Path -LiteralPath $sourcePath)) { throw "missing compiled source '$sourcePath'" }
            $source = Get-Content -Raw -LiteralPath $sourcePath
            if ($source -notmatch '(?m)^\s*(type|module|let|namespace)\b') { throw "compiled source has no production behavior '$sourcePath'" }
        }

        foreach ($reference in @($xml.Project.ItemGroup.ProjectReference | Where-Object Include)) {
            $targetPath = [IO.Path]::GetFullPath((Join-Path $project.DirectoryName $reference.Include))
            $targetName = [IO.Path]::GetFileNameWithoutExtension($targetPath)
            if (-not (Test-Path -LiteralPath $targetPath -PathType Leaf)) { throw "missing production project reference '$targetPath'" }
            if (-not $rank.ContainsKey($targetName)) { throw "unknown production project reference '$targetName' from '$($project.BaseName)'" }
            if ($rank[$targetName] -ge $rank[$project.BaseName]) { throw "illegal project direction '$($project.BaseName)' -> '$targetName'" }
        }

        $llvmReferences = @($xml.Project.ItemGroup.PackageReference | Where-Object { $_.Include -like 'LLVMSharp*' -or $_.Include -eq 'libLLVM' })
        if ($llvmReferences.Count -gt 0 -and $project.BaseName -ne 'Buk.Backend.Llvm') {
            throw "LLVMSharp dependency leaked into '$($project.BaseName)'"
        }
    }

    $architecture = Read-Json (Join-Path $Root 'status/compiler-architecture.json')
    Test-ArchitectureInventory $Root $compiled $architecture
    # The NR1 format debt of this checkout; a fixture names its own (none by default).
    if ($null -eq $FormatDebt) { $FormatDebt = if ($Root -eq $script:RepositoryRoot) { $script:ReflectionFormatDebt } else { @{} } }
    foreach ($debtPath in @($FormatDebt.Keys)) {
        if ($debtPath -cnotin $compiled) { throw "NR1 format allowlist names a source that is not compiled: '$debtPath'" }
    }
    if ($null -eq $TextDebt) { $TextDebt = if ($Root -eq $script:RepositoryRoot) { $script:ReflectiveTextDebt } else { @{} } }
    foreach ($debtPath in @($TextDebt.Keys)) {
        if ($debtPath -cnotin $compiled) { throw "NR1 reflective text allowlist names a source that is not compiled: '$debtPath'" }
    }
    # Finite R11 spelling checks use masked live code, not a semantic dependency parser.
    # Signatures/compiler checks own inferred types and constructor visibility.
    foreach ($path in $compiled) {
        if ([IO.Path]::GetFileNameWithoutExtension($path) -cin @('BodyBindingServices', 'MirCore')) {
            throw "displaced compiler owner path '$path'"
        }
        $raw = Get-Content -Raw -LiteralPath (Join-Path $Root $path)
        $code = Get-ArchitectureCode $raw
        if ($code -cmatch '\b(?:BodyBindingServices|MirCore)\b') { throw "displaced compiler owner reference in '$path'" }
        # NR1: no .NET reflection outside the pre-existing debt and exact NR1-REPLAY1 owner.
        if ($path -cnotin $script:ReflectionDebtSources -and $code -cmatch '\bFSharp\s*\.\s*Reflection\b|\bFSharp(?:Value|Type)\b') {
            throw "reflection in compiler code (NR1) in '$path'"
        }
        # NR1 beyond the reflection API (PERF-IDENTITY-001 T4.11(f)): reflective formatting (`%A`,
        # exact shrink-only debt; `%O`), `GetType()` dispatch, and reflective text used as an
        # order, dedupe or grouping key. Union `ToString()`/`string` elsewhere needs types and is
        # left to review.
        $literals = Get-ArchitectureCode $raw -KeepLiterals
        $structured = Get-ReflectiveFormatCount $code $literals 'A'
        $allowed = if ($FormatDebt.Contains($path)) { [int] $FormatDebt[$path] } else { 0 }
        if ($structured -gt $allowed) { throw "reflective format %A in compiler code (NR1) in '$path' ($structured, allowed $allowed)" }
        if ($structured -lt $allowed) { throw "NR1 format allowlist is stale for '$path' ($structured, listed $allowed): shrink it" }
        if ((Get-ReflectiveFormatCount $code $literals 'O') -gt 0) { throw "reflective format %O in compiler code (NR1) in '$path'" }
        if ($TextDebt.Contains($path)) {
            foreach ($fragment in @($TextDebt[$path])) {
                if (-not $code.Contains([string] $fragment, [StringComparison]::Ordinal)) { throw "NR1 reflective text allowlist is stale for '$path' ('$fragment'): shrink it" }
            }
        }
        if ($path -cnotin $script:ReflectionDebtSources -and $code -cmatch '\bGetType\s*\(\s*\)') {
            throw "GetType() dispatch in compiler code (NR1) in '$path'"
        }
        if (Test-ReflectiveTextKey $code) {
            throw "reflective text as an order or grouping key (NR1) in '$path'"
        }
        if ($path.StartsWith('src/Buk.Backend.Llvm/', [StringComparison]::Ordinal)) {
            $qualifiedScalar = $code -cmatch '\bFfi\s*\.\s*scalarLayout\b'
            $openedFfi = $code -cmatch '(?m)^\s*open\s+(?:Buk\s*\.\s*Semantics\s*\.\s*)?Ffi\b'
            if ($qualifiedScalar -or ($openedFfi -and $code -cmatch '(?<![\w.])scalarLayout\b')) {
                throw "backend semantic scalar recovery in '$path'"
            }
            if ($code -cmatch '\b(?:structuredOutcomeShape|structuredScopeShape|structuredChildShape|structuredScopeShapeFor)\b') {
                throw "displaced backend structured shape helper in '$path'"
            }
        }
        if ($path -cin @('src/Buk.Backend.Llvm/LlvmModule.fs', 'src/Buk.Backend.Llvm/LlvmLowering.fs')) {
            # These entry owners have no raw-plan annotation or admission role.
            # Aliases and unannotated parameter types are intentionally not inferred.
            if ($code -cmatch ':\s*(?:Buk\s*\.\s*Codegen\s*\.\s*)?CodegenUnit\b') {
                throw "raw CodegenUnit annotation at admitted LLVM boundary '$path'"
            }
            $qualifiedAdmission = $code -cmatch '\bAbi\s*\.\s*admit\b'
            $openedAbi = $code -cmatch '(?m)^\s*open\s+(?:Buk\s*\.\s*Codegen\s*\.\s*)?Abi\b'
            if ($qualifiedAdmission -or ($openedAbi -and $code -cmatch '(?<![\w.])admit\b')) {
                throw "raw admission inside admitted LLVM boundary '$path'"
            }
        }
    }
    $sources = @($compiled | Where-Object { $_.EndsWith('.fs') } | ForEach-Object { Get-Item -LiteralPath (Join-Path $Root $_) })
    $allSource = $sources | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName }
    if (@($allSource | Select-String -Pattern '(?m)^\s*module\s+Parser\s*=' -AllMatches).Matches.Count -ne 1) { throw 'production must contain exactly one Parser owner' }
    if (@($allSource | Select-String -Pattern '(?m)^\s*module\s+Backend\s*=' -AllMatches).Matches.Count -ne 1) { throw 'production must contain exactly one LLVM Backend owner' }
    if (@($allSource | Select-String -Pattern '(?m)^\s*module\s+Loader\s*=' -AllMatches).Matches.Count -ne 1) { throw 'production must contain exactly one package Loader owner' }
    if (@($allSource | Select-String -Pattern '(?m)^\s*module\s+(?:(?:Bootstrap|Mini|Phase1|Legacy|Old|New|V2|Compat)\w*(?:Parser|Backend|Loader)|(?:Parser|Backend|Loader)\w*(?:Bootstrap|Mini|Phase1|Legacy|Old|New|V2|Compat))\s*=' -AllMatches).Matches.Count -gt 0) { throw 'production contains an alternate parser/backend/package owner' }

    foreach ($path in @($sources.FullName) + @($projects.FullName)) {
        $relative = [IO.Path]::GetRelativePath($Root, $path)
        if ($relative -match '(^|[\\.])(Legacy|Old|New|V2|Compat|Deprecated|Temporary|Fallback|Shim)([\\.]|$)') {
            throw "stale production owner name '$relative'"
        }
    }

    $bindingFiles = @($architecture.implementationGroups | Where-Object id -EQ 'binding' | ForEach-Object files)
    $binding = (@($bindingFiles | ForEach-Object { Get-Content -Raw -LiteralPath (Join-Path $Root $_) }) -join "`n")
    $identityOwners = @($architecture.implementationGroups | Where-Object { $_.id -in 'binding', 'semantic-types', 'imports' } | ForEach-Object files)
    foreach ($path in $identityOwners) {
        if ((Get-Content -Raw -LiteralPath (Join-Path $Root $path)) -match '(FunctionId|BodyId|TypeId|ModuleId)\.create') { throw 'binding assigns numeric semantic ID meaning instead of using SemanticContext' }
    }
    $entryPoint = (@($architecture.implementationGroups | Where-Object id -EQ 'entry-policy' | ForEach-Object files | ForEach-Object { Get-Content -Raw -LiteralPath (Join-Path $Root $_) }) -join "`n")
    if ($entryPoint -notmatch '(?m)^module\s+EntryPoint\s*=' -or $binding -notmatch '\bbindModule\b') { throw 'binding and executable entry policy are not separated' }
    if ($binding -match 'SEM099') { throw 'impossible binding state is represented as a user diagnostic' }
    if (($allSource -join "`n") -match 'TypeId\.value[^\r\n]*(?:=|<>)\s*1\b') { throw 'production assigns numeric meaning to TypeId outside SemanticContext' }
    foreach ($path in $compiled) {
        $source = Get-Content -Raw -LiteralPath (Join-Path $Root $path)
        if (-not $path.StartsWith('src/Buk.Backend.Llvm/', [StringComparison]::Ordinal) -and $source -match '\b(?:LLVMSharp|LLVM[A-Za-z]*Ref|libLLVM)\b') {
            if ((Get-ArchitectureCode $source) -match '\b(LLVMSharp|LLVM[A-Za-z]*Ref)\b' -or
                (Get-ArchitectureCode $source -KeepNativeLibraryStrings) -match '\b(?:DllImport|LibraryImport|NativeLibrary\.(?:Load|TryLoad))\s*\(\s*@?"libLLVM(?:[."]|$)') { throw "LLVM native type leaked into '$path'" }
        }
    }
    if ($null -eq $PreviousArchitecture) { $PreviousArchitecture = (Invoke-HarnessGit @('show', 'HEAD:status/compiler-architecture.json')) | ConvertFrom-Json -Depth 100 }
    Test-CompilerDocumentation $Root $compiled $architecture $PreviousArchitecture
    Write-Host 'PASS architecture'
}

# ---- Validation profiles (S3) ----

# The S3 tests step runs the full suite under BUK_VERIFY=shadow-assert (decision CORPUS1, ruling
# R8): every in-process and subprocess compilation of the run takes Production's route plus the
# checks Production skips, and a rejection only those checks make fails the test that compiled it.
# $Run is the suite (a self-test substitutes a recorder); the caller's BUK_VERIFY is restored even
# when it fails.
function Invoke-ShadowAssertTests([scriptblock] $Run = { Invoke-Tests -FullSuite }) {
    $priorVerify = $env:BUK_VERIFY
    try {
        $env:BUK_VERIFY = 'shadow-assert'
        & $Run
    }
    finally { $env:BUK_VERIFY = $priorVerify }
}

# Pins the S3 routing (decision CORPUS1, ruling R8): validate's `tests` step is exactly
# Invoke-ShadowAssertTests, whose suite is the full suite, run under BUK_VERIFY=shadow-assert with
# the caller's setting restored afterwards, also on failure.
function Test-ShadowAssertRouting {
    $ast = [Management.Automation.Language.Parser]::ParseInput([IO.File]::ReadAllText((Join-Path $script:RepositoryRoot 'tools/buk.ps1')), [ref] $null, [ref] $null)
    $definitions = @(Get-ScriptScopeFunctionDefinitions $ast)
    $step = @($definitions | Where-Object Name -EQ 'Invoke-StepBody')
    if ($step.Count -ne 1 -or $step[0].Extent.Text -cnotmatch "(?m)^\s*'tests'\s*\{\s*Invoke-ShadowAssertTests\s*\}\s*$") { throw "validate's tests step does not route through Invoke-ShadowAssertTests" }
    $dispatch = @($definitions | Where-Object Name -EQ 'Invoke-Step')
    if ($dispatch.Count -ne 1 -or $dispatch[0].Extent.Text -cnotmatch "(?m)^\s*if \(\`$Step -ceq 'tests'\) \{ & \`$run \} else \{ Invoke-WithoutVerifySetting \`$run \}\s*$") { throw 'validate does not run its other steps under Production' }
    $runner = @($definitions | Where-Object Name -EQ 'Invoke-ShadowAssertTests')
    $parameters = if ($runner.Count -eq 1 -and $runner[0].Parameters) { $runner[0].Parameters } elseif ($runner.Count -eq 1 -and $runner[0].Body.ParamBlock) { $runner[0].Body.ParamBlock.Parameters } else { @() }
    $default = @($parameters | Where-Object { $_.Name.VariablePath.UserPath -ceq 'Run' })
    if ($default.Count -ne 1 -or $default[0].DefaultValue.Extent.Text -cne '{ Invoke-Tests -FullSuite }') { throw 'the shadow-assert tests step does not run the full suite' }
    $prior = $env:BUK_VERIFY
    try {
        $env:BUK_VERIFY = 'paranoid'
        $observed = Invoke-ShadowAssertTests { $env:BUK_VERIFY }
        if ($observed -cne 'shadow-assert') { throw "the tests step ran under BUK_VERIFY='$observed'" }
        if ($env:BUK_VERIFY -cne 'paranoid') { throw 'the tests step did not restore BUK_VERIFY' }
        Assert-HarnessRejects 'shadow-assert suite failure' 'synthetic suite failure' { Invoke-ShadowAssertTests { throw 'synthetic suite failure' } }
        if ($env:BUK_VERIFY -cne 'paranoid') { throw 'a failing tests step did not restore BUK_VERIFY' }
        $priorDirectory = $env:BUK_VERIFY_SHADOW_DIR
        try {
            $env:BUK_VERIFY = 'shadow-assert'
            $env:BUK_VERIFY_SHADOW_DIR = 'shadow-directory'
            $observed = Invoke-WithoutVerifySetting { "[$env:BUK_VERIFY][$env:BUK_VERIFY_SHADOW_DIR]" }
            if ($observed -cne '[][]') { throw "a non-tests step ran under '$observed'" }
            if ($env:BUK_VERIFY -cne 'shadow-assert' -or $env:BUK_VERIFY_SHADOW_DIR -cne 'shadow-directory') { throw 'a non-tests step did not restore the verification settings' }
            Assert-HarnessRejects 'production step failure' 'synthetic step failure' { Invoke-WithoutVerifySetting { throw 'synthetic step failure' } }
            if ($env:BUK_VERIFY -cne 'shadow-assert' -or $env:BUK_VERIFY_SHADOW_DIR -cne 'shadow-directory') { throw 'a failing non-tests step did not restore the verification settings' }
        }
        finally { $env:BUK_VERIFY_SHADOW_DIR = $priorDirectory }
    }
    finally { $env:BUK_VERIFY = $prior }
    Write-Host 'PASS shadow-assert routing'
}

# Runs a block with BUK_VERIFY and BUK_VERIFY_SHADOW_DIR cleared (Production), restoring the
# caller's settings afterwards, also on failure.
function Invoke-WithoutVerifySetting([scriptblock] $Run) {
    $priorVerify = $env:BUK_VERIFY
    $priorDirectory = $env:BUK_VERIFY_SHADOW_DIR
    try {
        $env:BUK_VERIFY = $null
        $env:BUK_VERIFY_SHADOW_DIR = $null
        & $Run
    }
    finally {
        $env:BUK_VERIFY = $priorVerify
        $env:BUK_VERIFY_SHADOW_DIR = $priorDirectory
    }
}

# Every step except `tests` (shadow-assert, CORPUS1) runs under Production, so numeric-policy and
# native-run measure what a build ships (FINAL-POLICY F3).
function Invoke-Step([string] $Step, [string] $NumericPolicyMode) {
    $run = { Invoke-StepBody $Step $NumericPolicyMode }
    if ($Step -ceq 'tests') { & $run } else { Invoke-WithoutVerifySetting $run }
}

function Invoke-StepBody([string] $Step, [string] $NumericPolicyMode) {
    switch ($Step) {
        'doctor' { Invoke-Doctor }
        'truth' { Invoke-Truth }
        'harness-self-test' { Test-Harness }
        'format-check' { Invoke-Format -Check }
        'release-build' { Invoke-FullReleaseBuild }
        'tests' { Invoke-ShadowAssertTests }
        'architecture' { Test-Architecture; Test-ArchitectureSelfTest }
        'native-run' { Invoke-NativeRun }
        'numeric-policy' { Invoke-NumericPolicyReport $NumericPolicyMode }
        'lock-check' { Invoke-LockCheck }
        'linux-native' { Invoke-LinuxTest }
        'diff-check' { Invoke-DiffCheck }
        default { throw "unknown validation step '$Step'" }
    }
}

# Runs one step and returns its receipt record: the commands, test evidence and
# numeric-policy evidence it produced.
function Invoke-RecordedStep([string] $Step, [string] $NumericPolicyMode) {
    $starts = @($script:HarnessCommands.Count, $script:TestEvidence.Count, $script:NumericPolicyEvidence.Count)
    Invoke-Step $Step $NumericPolicyMode | Out-Host
    return [ordered]@{
        step = $Step; result = 'passed'
        commands = @($script:HarnessCommands | Select-Object -Skip $starts[0])
        tests = @($script:TestEvidence | Select-Object -Skip $starts[1])
        numericPolicy = @($script:NumericPolicyEvidence | Select-Object -Skip $starts[2])
    }
}

# Runs profile steps in order. With a 'tests' step, the steps admitted for
# isolation start when 'tests' starts (after every earlier step, including
# release-build) and are awaited after the last sequential step; records keep
# their profile positions. A sequential failure stops started children; a child
# failure fails the run after every started child is accounted for. $Runner
# (run/start/complete/stop; self-tests substitute fakes) receives every input as
# an argument: a runner block reading caller variables would resolve them here.
$script:ProfileRunner = @{
    run = { param($step, $profileName, $mode) Invoke-RecordedStep $step $mode }
    start = { param($step, $profileName) Start-ConcurrentProfileStep $step $profileName }
    complete = { param($handle) Complete-ConcurrentProfileStep $handle }
    stop = { param($handle) Stop-ConcurrentProfileStep $handle }
}

function Invoke-ProfileSteps([string[]] $Steps, [string] $ProfileName, [string] $NumericPolicyMode, [hashtable] $Runner = $script:ProfileRunner) {
    $concurrent = if ('tests' -cin $Steps) { @($Steps | Where-Object { $_ -cin $script:ConcurrentProfileSteps }) } else { @() }
    $records = @{}
    $handles = [Collections.Generic.List[object]]::new()
    $settled = $false
    try {
        foreach ($step in $Steps) {
            if ($step -cin $concurrent) { continue }
            if ($step -ceq 'tests') { foreach ($isolated in $concurrent) { $handles.Add((& $Runner.start $isolated $ProfileName)) } }
            $records[$step] = & $Runner.run $step $ProfileName $NumericPolicyMode
        }
        $failures = [Collections.Generic.List[string]]::new()
        foreach ($handle in $handles) {
            try { $records[$handle.step] = & $Runner.complete $handle } catch { $failures.Add("$($handle.step): $($_.Exception.Message)") }
        }
        $settled = $true
        if ($failures.Count -gt 0) { throw ("concurrent validation steps failed:`n" + ($failures -join "`n")) }
    }
    finally { if (-not $settled) { foreach ($handle in $handles) { try { & $Runner.stop $handle } catch { } } } }
    return @(foreach ($step in $Steps) { $records[$step] })
}

# Starts one admitted step as `buk.ps1 profile-step` in a child pwsh process. The
# child reads the Release outputs, so rebuilding is forbidden until the caller settles.
function Start-ConcurrentProfileStep([string] $Step, [string] $ProfileName) {
    $script:RequireVerifiedBuild = $true
    $stem = Join-Path $script:RepositoryRoot ('.buk/steps/' + [guid]::NewGuid().ToString('N') + "-$Step")
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $stem) | Out-Null
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.WorkingDirectory = $script:RepositoryRoot
    foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', (Join-Path $script:RepositoryRoot 'tools/buk.ps1'), 'profile-step', '-Step', $Step, '-Profile', $ProfileName, '-Output', "$stem.json")) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    Write-Host "CONCURRENT start $Step (pid $($process.Id))"
    return [pscustomobject]@{ step = $Step; process = $process; record = "$stem.json"; stdout = $process.StandardOutput.ReadToEndAsync(); stderr = $process.StandardError.ReadToEndAsync() }
}

function Complete-ConcurrentProfileStep($Handle) {
    $Handle.process.WaitForExit()
    $exitCode = $Handle.process.ExitCode
    foreach ($line in ("$($Handle.stdout.GetAwaiter().GetResult())".TrimEnd() -split '\r?\n')) { if ($line) { Write-Host "[$($Handle.step)] $line" } }
    $errorText = $Handle.stderr.GetAwaiter().GetResult()
    $Handle.process.Dispose()
    if ($exitCode -ne 0 -or -not (Test-Path -LiteralPath $Handle.record -PathType Leaf)) { throw "exit $exitCode; $(("$errorText".Trim() -split '\r?\n' | Select-Object -Last 12) -join ' | ')" }
    $record = Read-Json $Handle.record
    Remove-Item -LiteralPath $Handle.record
    if ($record.step -cne $Handle.step -or $record.result -cne 'passed') { throw 'child step record does not match its step' }
    $record | Add-Member -NotePropertyName execution -NotePropertyValue 'concurrent-with-tests' -Force
    Write-Host "CONCURRENT done $($Handle.step)"
    return $record
}

function Stop-ConcurrentProfileStep($Handle) { try { if (-not $Handle.process.HasExited) { $Handle.process.Kill($true) } } catch { } }

# Runs $Body with BUK_BORROW_MATRIX_BASE set to $BaseIdentity and restores the
# previous value. The S3 sample of the borrow matrix (the BorrowMatrixSampleShard<N>Tests
# classes in the full suite) draws its rotating programs from this base commit, so the
# receipt's base identity reproduces the sample.
function Use-BorrowMatrixBase([string] $BaseIdentity, [scriptblock] $Body) {
    if ($BaseIdentity -cnotmatch '\A[0-9a-f]{40}\z') { throw "the borrow-matrix base must be a full commit ID, not '$BaseIdentity'" }
    $previous = $env:BUK_BORROW_MATRIX_BASE
    $env:BUK_BORROW_MATRIX_BASE = $BaseIdentity
    try { return & $Body }
    finally { $env:BUK_BORROW_MATRIX_BASE = $previous }
}

function Test-BorrowMatrixBase {
    $previous = $env:BUK_BORROW_MATRIX_BASE
    $base = 'fdcaee455076a0fe4552e3fd7e6bde65ca550db9'
    $env:BUK_BORROW_MATRIX_BASE = 'outer'
    try {
        if ((Use-BorrowMatrixBase $base { $env:BUK_BORROW_MATRIX_BASE }) -cne $base) { throw 'the borrow-matrix base is not set for the profile run' }
        if ($env:BUK_BORROW_MATRIX_BASE -cne 'outer') { throw 'the borrow-matrix base is not restored after the profile run' }
        try { Use-BorrowMatrixBase $base { throw 'fixture step failure' } } catch { if ($_.Exception.Message -cne 'fixture step failure') { throw } }
        if ($env:BUK_BORROW_MATRIX_BASE -cne 'outer') { throw 'the borrow-matrix base is not restored after a failed profile run' }
        Assert-HarnessRejects 'short borrow-matrix base' 'full commit ID' { Use-BorrowMatrixBase 'fdcaee45' { } }
    }
    finally { $env:BUK_BORROW_MATRIX_BASE = $previous }
}

# The executed part of an S3 shared by validate and the train: runs the profile's
# steps on the settled candidate $Identity, re-verifies that the candidate and the
# toolchain did not change, and verifies the test and numeric-policy evidence.
# The caller admits the review and holds the S3 slot when the profile needs it.
function Invoke-ProfileRun([string] $Name, $ProfileData, $Identity) {
    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $toolchain = Get-ToolchainReceipt
    $toolchainIdentity = Get-JsonIdentity $toolchain
    try { $results = @(Use-BorrowMatrixBase $Identity.baseIdentity { Invoke-ProfileSteps @($ProfileData.rootSteps) $Name $ProfileData.numericPolicyMode }) }
    finally {
        $script:RequireVerifiedBuild = $false
        Assert-SameIdentity $Identity (Get-CandidateIdentity)
        if ($toolchainIdentity -cne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'toolchain changed during validation' }
    }
    Assert-ReceiptTestEvidence $results
    Assert-ReceiptNumericPolicyEvidence $Name $results $Identity.baseIdentity
    return [ordered]@{ startedUtc = $startedUtc; toolchain = $toolchain; toolchainIdentity = $toolchainIdentity; results = $results }
}

# S3: admits the profile for the changed paths and the review for the (freshly
# fetched) candidate identity, runs the profile, re-verifies identity, toolchain,
# evidence and review, then writes the receipt that land/publish consume.
# A profile with a building step holds the clone's S3 slot for the whole run.
# $CarryOver (land -Rebase) replaces the attestation with $CarriedReview, the
# review admitted for the reviewed identity, which must carry over to this
# candidate by patch identity; the receipt then records the carry-over.
function Invoke-Profile([string] $Name, [string] $ReviewPath, $CarryOver, $CarriedReview) {
    $profileData = (Read-Profiles).profiles.$Name
    if ($null -eq $profileData) { throw "unknown validation profile '$Name' (see development/agent-workflow-profiles.json)" }
    $identity = Get-CandidateIdentity -Fetch
    Assert-ProfileCoversChanges $Name $profileData @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity) $identity.baseIdentity
    if ($null -ne $CarryOver) {
        $reviewed = $CarryOver.review.reviewedIdentity
        $null = Assert-ReviewCarryOver $reviewed $identity.baseIdentity $identity.treeIdentity
        $review = $CarriedReview
        Assert-ReviewUnchanged $review $Name $reviewed
        $CarryOver.evidence.evidenceIdentity = [ordered]@{ baseIdentity = $identity.baseIdentity; treeIdentity = $identity.treeIdentity }
    }
    else { $reviewed = $identity; $review = Read-ReviewEvidence $ReviewPath $Name $identity }
    Assert-TruthClaimsMapped $identity $review
    $slot = if (Test-ProfileNeedsS3Slot $profileData) { Enter-S3Slot (Get-S3SlotOwner) $script:SlotWaitMinutes } else { $null }
    if ($slot) { Enable-ProcessTreeKillOnExit }
    try {
        $run = Invoke-ProfileRun $Name $profileData $identity
        $results = $run.results
        Assert-TruthEvidence $identity $review $results
        Assert-ReviewUnchanged $review $Name $reviewed
        Assert-SameIdentity $identity (Get-CandidateIdentity)
        $receiptPath = Join-Path $script:RepositoryRoot ".buk/receipts/$Name/$($identity.baseIdentity)-$($identity.trackedContentDigest).json"
        $receipt = [ordered]@{
            schemaVersion = $script:ReceiptSchema; result = 'passed'; profile = $Name; profileIdentity = Get-JsonIdentity $profileData
            baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity
            review = $review; toolchain = $run.toolchain; toolchainIdentity = $run.toolchainIdentity; results = $results
            startedUtc = $run.startedUtc; completedUtc = [DateTimeOffset]::UtcNow.ToString('O')
        }
        if ($null -ne $CarryOver) { $receipt.carryOver = $CarryOver }
        Write-HarnessJson $receiptPath $receipt
    }
    finally { Exit-S3Slot $slot }
    Write-Host "RECEIPT $receiptPath"
    return $receiptPath
}

function Get-S3SlotOwner {
    $slice = Get-ActiveSlice
    if ($slice) { return $slice.id }
    $branch = Get-CurrentBranch
    return $(if ($branch) { $branch } else { '(detached)' })
}

# ---- Self-tests ----

function Test-CommandHelp {
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $script:RepositoryRoot 'tools/buk.ps1'), [ref] $null, [ref] $null)
    $parameter = @($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Command' })[0]
    $declared = @(@($parameter.Attributes | Where-Object { $_.TypeName.Name -eq 'ValidateSet' })[0].PositionalArguments.Value | Sort-Object)
    $documented = @($script:CommandHelp.command | Sort-Object)
    if (($declared -join ',') -cne ($documented -join ',')) { throw "help table differs from the command set: $(@(Compare-Object $declared $documented | ForEach-Object InputObject) -join ', ')" }
}

function Get-ScriptScopeFunctionNames([Management.Automation.Language.Ast] $Ast) { foreach ($definition in Get-ScriptScopeFunctionDefinitions $Ast) { $definition.Name } }

# One script-scope definition per function name across the harness files:
# buk.ps1 defines its functions after dot-sourcing harness-state.ps1 and
# harness-train.ps1, so a
# same-named function (names are case-insensitive), even one defined inside a
# dot-sourced or pipeline script block, would silently replace an evidence gate.
function Test-HarnessFunctionOwners([string[]] $Sources) {
    if (-not $Sources) { $Sources = @('tools/harness-state.ps1', 'tools/harness-train.ps1', 'tools/buk.ps1' | ForEach-Object { [IO.File]::ReadAllText((Join-Path $script:RepositoryRoot $_)) }) }
    $names = foreach ($source in $Sources) { Get-ScriptScopeFunctionNames ([Management.Automation.Language.Parser]::ParseInput($source, [ref] $null, [ref] $null)) }
    $duplicates = @($names | Group-Object | Where-Object Count -GT 1 | ForEach-Object Name)
    if ($duplicates.Count -or @($names).Count -lt 100) { throw "harness functions are defined more than once (or the files were not parsed): $($duplicates -join ', ')" }
}

# The guard sees every script-scope definition, including dot-sourced ones and a
# redefined tier gate, and ignores nested and invoked definitions.
function Test-HarnessFunctionOwnersFixture {
    $fixture = 'function A {}; if ($true) { function B {} }; . { function C {}; . { function D {} } }; function E { function Nested {} }; & { function Invoked {} }; $stored = { function Stored {} }; 1 | ForEach-Object { function F {} }; @(1).ForEach({ function G {} }); 1 | Where-Object { function H {}; $true }'
    $names = @(Get-ScriptScopeFunctionNames ([Management.Automation.Language.Parser]::ParseInput($fixture, [ref] $null, [ref] $null)) | Sort-Object)
    if (($names -join ',') -cne 'A,B,C,D,E,F,G,H,Stored') { throw "the function-owner guard saw the wrong definitions: $($names -join ',')" }
    $live = @('tools/harness-state.ps1', 'tools/harness-train.ps1', 'tools/buk.ps1' | ForEach-Object { [IO.File]::ReadAllText((Join-Path $script:RepositoryRoot $_)) })
    Test-HarnessFunctionOwners $live
    foreach ($case in @(
        @('dot-sourced redefinition', '. { function Get-ReviewTier([string[]] $ChangedPaths) { return ''A'' } }'),
        @('case-variant redefinition', 'function get-reviewtier { ''A'' }'),
        @('conditional redefinition', 'if ($true) { function Assert-PublishableReceipt { } }'),
        @('pipeline redefinition', '1 | ForEach-Object { function Get-ReviewTier { ''A'' } }'),
        @('stored then dot-sourced redefinition', '$gate = { function Assert-ReviewUnchanged { } }; . $gate')
    )) { Assert-HarnessRejects "function guard $($case[0])" 'defined more than once' { Test-HarnessFunctionOwners ($live + @($case[1])) } }
}

# CO-R10: an unrelated edit of a content-anchored Markdown pin passes truth; an edit of a
# cited line, a vanished pinned file, a whole-file Markdown pin, an anchored non-Markdown pin
# and a malformed anchor fail it.
function Test-CensusAnchorDetection {
    $root = New-GeneratedDirectory 'buk-harness-anchor-'
    try {
        $plan = Join-Path $root 'roadmap/plan.md'
        $census = Join-Path $root 'roadmap/assessments/borrow-baseline-001/census.json'
        $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $plan), (Split-Path -Parent $census)
        $cited = '| Row | cited |'
        $sha = [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($cited)))
        $write = { param($sources) [IO.File]::WriteAllText($census, (ConvertTo-Json -Depth 6 -InputObject ([ordered]@{ sourceFiles = @($sources) }))) }
        $anchored = [ordered]@{ path = 'roadmap/plan.md'; anchors = @([ordered]@{ line = 3; sha256 = $sha }) }
        & $write @($anchored, [ordered]@{ path = 'roadmap/data.json'; sha256 = '00' })
        [IO.File]::WriteAllText($plan, "# Plan`r`n`n$cited`nlater`n")
        $errors = @(Get-CensusAnchorErrors $root); if ($errors.Count) { throw "an intact anchor was rejected: $($errors -join '; ')" }
        [IO.File]::WriteAllText($plan, "# Plan, edited`n`nnew line`n$cited`n")
        $errors = @(Get-CensusAnchorErrors $root); if ($errors.Count) { throw "an unrelated edit of an anchored document was rejected: $($errors -join '; ')" }
        foreach ($case in @(
            @('cited line edited', { [IO.File]::WriteAllText($plan, "# Plan`n`n| Row | edited |`n") }, 'cites at 3 changed or vanished'),
            @('pinned document removed', { Remove-Item -LiteralPath $plan }, 'pinned source roadmap/plan.md is missing'),
            @('whole-file Markdown pin', { & $write @([ordered]@{ path = 'roadmap/plan.md'; sha256 = '00' }) }, 'roadmap/plan.md must be pinned by content anchors'),
            @('Markdown pin with both', { & $write @([ordered]@{ path = 'roadmap/plan.md'; sha256 = '00'; anchors = @() }) }, 'roadmap/plan.md must be pinned by content anchors'),
            @('anchored non-Markdown pin', { & $write @([ordered]@{ path = 'roadmap/data.json'; anchors = @() }) }, 'roadmap/data.json must be pinned by content anchors'),
            @('malformed anchor', { & $write @([ordered]@{ path = 'roadmap/plan.md'; anchors = @([ordered]@{ line = 'x' }) }) }, 'malformed anchor in roadmap/plan.md')
        )) {
            [IO.File]::WriteAllText($plan, "# Plan`n`n$cited`n"); & $write @($anchored)
            & $case[1]
            $errors = @(Get-CensusAnchorErrors $root) -join '; '
            if ($errors -notlike "*$($case[2])*") { throw "census anchor check missed: $($case[0]) ($errors)" }
        }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-anchor-*' }
    Write-Host 'PASS census anchors: unrelated edits pass truth; cited-line, missing-file and pin-kind faults fail it'
}

function New-SelfTestRoot {
    $root = New-GeneratedDirectory 'buk-harness-truth-'
    foreach ($relative in @('status/project-state.json', 'status/language-capabilities.json', 'status/stdlib-capabilities.json', 'status/compiler-architecture.json',
        'development/agent-workflow-profiles.json', 'development/buk-code-standards.md', 'development/buk-stdlib-code-standards.md', 'development/validation-policy.md', 'roadmap/roadmap.md', 'CONTEXT.md', 'global.json', 'NuGet.Config')) {
        $destination = Join-Path $root $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath (Join-Path $script:RepositoryRoot $relative) -Destination $destination
    }
    New-Item -ItemType Directory -Path (Join-Path $root '.git') | Out-Null
    return $root
}

# Each mutation of a copy of the live truth files must be rejected with its message.
function Test-TruthDetection {
    $root = New-SelfTestRoot
    try { $errors = @(Get-TruthErrors -Root $root); if ($errors.Count) { throw "unmodified truth fixture was rejected: $($errors -join '; ')" } }
    finally { Remove-GeneratedDirectory $root 'buk-harness-truth-*' }
    $language = 'status/language-capabilities.json'; $architecture = 'status/compiler-architecture.json'; $project = 'status/project-state.json'; $profiles = 'development/agent-workflow-profiles.json'
    foreach ($case in @(
        @('Malformed JSON', $project, $null, { param($p) [IO.File]::WriteAllText($p, '{') }),
        @('duplicate capability ID', $language, { param($j) $j.capabilities = @($j.capabilities) + @($j.capabilities[0]) }),
        @('unknown capability dependency', $language, { param($j) $j.capabilities[0].dependsOn = @('missing.capability') }),
        @('unknown owner', $language, { param($j) $j.capabilities[0].owner = 'Missing.Owner' }),
        @('illegal state', $language, { param($j) $j.capabilities[0].state = 'Proposed' }),
        @('has blockers', $language, { param($j) $j.capabilities[0].state = 'ready'; $j.capabilities[0].blockers = @('blocked') }),
        @('has no evidence', $language, { param($j) $j.capabilities[0].state = 'validated'; $j.capabilities[0].evidence = @() }),
        @('duplicate production owner', $architecture, { param($j) $j.owners[1].productionOwner = $j.owners[0].productionOwner }),
        @('claims a productionOwner', $architecture, { param($j) $owner = @($j.owners | Where-Object state -EQ 'planned')[0]; $owner | Add-Member -NotePropertyName productionOwner -NotePropertyValue $owner.plannedOwner }),
        @('missing required architecture responsibility', $architecture, { param($j) $j.owners = @($j.owners | Where-Object id -NE 'source-text') }),
        @('vocabulary is not canonical', $project, { param($j) $j.statusVocabulary[1] = $j.statusVocabulary[0] }),
        @('requires at least one implementation-active feature', $project, { param($j) $j.features.PSObject.Properties | Where-Object Value -EQ 'implementation-active' | ForEach-Object { $_.Value = 'implemented' }; $j.activeGoal = 'goal' }),
        @('has no corresponding capability row', $project, { param($j) $j.features | Add-Member -NotePropertyName 'fixture-feature' -NotePropertyValue 'implementation-active'; $j.activeGoal = 'goal' }),
        @('is not a validation profile', $project, { param($j) $j.rootProfile = 'retired-profile' }),
        @('differs from the roadmap lane rows', $project, { param($j) $j.nextGoal = 'L1 STALE-001' }),
        @('has no lane rows', 'roadmap/roadmap.md', $null, { param($p) [IO.File]::WriteAllText($p, '# Roadmap without lanes') }),
        @('missing truth file: roadmap/roadmap.md', 'roadmap/roadmap.md', $null, { param($p) Remove-Item -LiteralPath $p }),
        @('repeats a lane row', 'roadmap/roadmap.md', $null, { param($p) $t = [IO.File]::ReadAllText($p); $row = @($t -split '\r?\n' | Where-Object { $_ -cmatch '^\| \*\*F: ' })[0]; [IO.File]::WriteAllText($p, $t.Replace($row, "$row`n$row")) }),
        @('CONTEXT.md lane table', 'CONTEXT.md', $null, { param($p) $t = [IO.File]::ReadAllText($p); [IO.File]::WriteAllText($p, [regex]::Replace($t, '(?m)^(\| H: [^|]+ \| \[)[A-Z0-9-]+(\]\(roadmap/slices/)[A-Z0-9-]+', '${1}STALE-001${2}STALE-001')) }),
        @('exactly one buk-inert-paths block', 'development/validation-policy.md', $null, { param($p) [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p).Replace('```buk-inert-paths', '```text')) }),
        @('is not ''+ ^regex''', 'development/validation-policy.md', $null, { param($p) [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p).Replace("``````buk-inert-paths`n", "``````buk-inert-paths`n+ roadmap/unanchored.md`n")) }),
        @('exactly one buk-docs-paths block', 'development/validation-policy.md', $null, { param($p) [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p).Replace('```buk-docs-paths', '```text')) }),
        @('exactly one buk-docs-paths block', 'development/validation-policy.md', $null, { param($p) $t = [IO.File]::ReadAllText($p); [IO.File]::WriteAllText($p, $t + "`n``````buk-docs-paths`n+ ^roadmap/.+\.md$`n```````n") }),
        @('buk-docs-paths pattern is invalid', 'development/validation-policy.md', $null, { param($p) [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p).Replace("``````buk-docs-paths`n", "``````buk-docs-paths`n+ ^(roadmap`n")) }),
        @("profile 'stdlib-core' has no truth step", $profiles, { param($j) $j.profiles.'stdlib-core'.rootSteps = @($j.profiles.'stdlib-core'.rootSteps | Where-Object { $_ -cne 'truth' }) }),
        @('unknown step', $profiles,{ param($j) $j.profiles.foundation.rootSteps = @($j.profiles.foundation.rootSteps) + @('unknown-step') }),
        @('exactly one numeric-policy step', $profiles, { param($j) $j.profiles.foundation | Add-Member -NotePropertyName numericPolicyMode -NotePropertyValue 'strict' }),
        @('missing global.json', 'doctor', $null, { param($p, $r) Remove-Item -LiteralPath (Join-Path $r 'global.json') }),
        @('missing code standard', 'doctor', $null, { param($p, $r) Remove-Item -LiteralPath (Join-Path $r 'development/buk-stdlib-code-standards.md') }),
        @("exact SDK $($script:SdkVersion)", 'doctor', $null, { param($p, $r) Edit-FixtureJson (Join-Path $r 'global.json') { param($j) $j.sdk.version = '9.0.100' } }),
        @('only nuget.org', 'doctor', $null, { param($p, $r) $c = Join-Path $r 'NuGet.Config'; [IO.File]::WriteAllText($c, [IO.File]::ReadAllText($c).Replace('</packageSources>', '<add key="ambient" value="https://example.invalid/v3/index.json" /></packageSources>')) })
    )) {
        $root = New-SelfTestRoot
        try {
            if ($case[2]) { Edit-FixtureJson (Join-Path $root $case[1]) $case[2] } else { & $case[3] (Join-Path $root $case[1]) $root }
            $errors = if ($case[1] -ceq 'doctor') { Get-DoctorErrors -Root $root -PolicyOnly } else { Get-TruthErrors -Root $root }
            if (-not (@($errors) -match [regex]::Escape($case[0]))) { throw "truth self-test was not rejected as '$($case[0])': $($errors -join '; ')" }
        }
        finally { Remove-GeneratedDirectory $root 'buk-harness-truth-*' }
    }
    if (-not (@(Get-DoctorErrors -LinkerUnavailable) -match 'no admitted host linker found')) { throw 'doctor self-test did not detect a missing linker' }
}

# Link checking over a Git fixture: ignored and deleted files are not read;
# headings, anchors and fences resolve as documented.
function Test-DocumentLinkFixture {
    $root = New-GeneratedDirectory 'buk-harness-links-'
    $fixture = $script:HarnessFixture
    $write = { param($relative, $content) $path = Join-Path $root $relative; New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null; [IO.File]::WriteAllText($path, $content) }
    try {
        $script:HarnessFixture = $true
        $null = Invoke-HarnessGit @('init', '--initial-branch=main') -Root $root
        & $write '.gitignore' "generated/`n"
        & $write 'generated/ignored.md' '[generated](missing.md)'
        & $write 'deleted.md' '[deleted](missing.md)'
        $null = Invoke-HarnessGit @('add', 'deleted.md') -Root $root
        Remove-Item -LiteralPath (Join-Path $root 'deleted.md')
        # Code spans, duplicate slugs, non-ASCII, explicit anchors; fenced headings/links are not content.
        $target = @('# Contract `T`', '## Repeated', '## Repeated', '## Repeated-1', '## Café', '<a id="explicit-target"></a>', '````text', '# Ghost', '[not a link](absent.md)', '```', '````') -join "`n"
        $source = @('# Local', '[same](#local)', '[cross](target.md#contract-t)', '[duplicate](target.md#repeated-1)', '[collision](target.md#repeated-1-1)',
            '[encoded](target.md#caf%C3%A9)', '[explicit](target.md#explicit-target)', '[external](https://example.invalid/absent.md#anything)') -join "`n"
        & $write 'docs/target.md' $target
        & $write 'docs/source.md' $source
        $errors = @(Get-DocumentLinkErrors $root)
        if ($errors.Count) { throw "valid documentation fixture was rejected: $($errors -join '; ')" }
        foreach ($case in @(
            @('broken file link', '[bad](missing.md)', $target, 'broken Markdown link'),
            @('missing heading', '[bad](target.md#missing)', $target, 'broken Markdown heading'),
            @('same-file heading', '[bad](#missing)', $target, 'broken Markdown heading'),
            @('code heading cannot authenticate', '[bad](target.md#ghost)', $target, 'broken Markdown heading'),
            @('changed heading', $source, $target.Replace('# Contract `T`', '# Changed'), 'broken Markdown heading'),
            @('unterminated fence', '# Fine', (@('```buk', '# Hidden') -join "`n"), 'unterminated Markdown fence'),
            @('wrong closing marker', '# Fine', (@('~~~buk', '# Hidden', '```') -join "`n"), 'unterminated Markdown fence')
        )) {
            & $write 'docs/source.md' $case[1]
            & $write 'docs/target.md' $case[2]
            if (-not (@(Get-DocumentLinkErrors $root) -like "*$($case[3])*")) { throw "documentation self-test did not detect '$($case[0])'" }
        }
    }
    finally {
        $script:HarnessFixture = $fixture
        Remove-GeneratedDirectory $root 'buk-harness-links-*'
    }
}

function Test-ArtifactClean {
    $root = New-GeneratedDirectory 'buk-harness-clean-'
    try {
        $old = [DateTime]::UtcNow.AddDays(-10)
        $referenced = [guid]::NewGuid().ToString('N'); $unreferenced = [guid]::NewGuid().ToString('N'); $fresh = [guid]::NewGuid().ToString('N')
        foreach ($relative in @('.buk/test-artifacts/old-a/src', '.buk/test-artifacts/new-b', 'artifacts/tests/old-c/nested', ".buk/test-results/$referenced", ".buk/test-results/$unreferenced", ".buk/test-results/$fresh", '.buk/linux-lane/old-lane/src', '.buk/compiler/old-image', '.buk/compiler/current-image', '.buk/compiler/image-check', '.buk/verify-shadow/old-raw', '.buk/verify-shadow/new-raw', 'sentinel')) {
            New-Item -ItemType Directory -Force -Path (Join-Path $root $relative) | Out-Null
        }
        [IO.File]::WriteAllText((Join-Path $root 'sentinel/keep.txt'), 'outside the clean targets')
        [IO.File]::WriteAllText((Join-Path $root '.buk/test-artifacts/old-a/src/main.buk'), 'module Old;')
        $readOnly = Join-Path $root 'artifacts/tests/old-c/nested/readonly.txt'
        [IO.File]::WriteAllText($readOnly, 'read-only generated output')
        [IO.File]::SetAttributes($readOnly, [IO.FileAttributes]::ReadOnly)
        $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
        $linked = $true
        try { New-Item -ItemType $linkType -Path (Join-Path $root 'artifacts/tests/old-c/link') -Target (Join-Path $root 'sentinel') -ErrorAction Stop | Out-Null }
        catch { $linked = $false; Write-Host "SKIP clean reparse-point case: $($_.Exception.Message)" }
        Write-HarnessJson (Join-Path $root '.buk/receipts/foundation/receipt.json') ([ordered]@{ results = @([ordered]@{ tests = @([ordered]@{ reports = @([ordered]@{ path = ".buk/test-results/$referenced/run.trx" }) }) }) })
        Write-HarnessJson (Join-Path $root '.buk/compiler/ready-to-run.json') ([ordered]@{ directory = (Join-Path $root '.buk/compiler/current-image') })
        foreach ($relative in @('.buk/test-artifacts/old-a', 'artifacts/tests/old-c', ".buk/test-results/$referenced", ".buk/test-results/$unreferenced", '.buk/linux-lane/old-lane', '.buk/compiler/old-image', '.buk/compiler/current-image', '.buk/compiler/image-check', '.buk/verify-shadow/old-raw')) { [IO.Directory]::SetLastWriteTimeUtc((Join-Path $root $relative), $old) }
        $dry = Invoke-ArtifactClean -Root $root -Measure
        $counts = @($dry | ForEach-Object { "$($_.target)=$($_.eligible.Count)/$($_.protected)" }) -join ','
        if ($counts -cne '.buk/test-artifacts=1/0,artifacts/tests=1/0,.buk/test-results=1/1,.buk/linux-lane=1/0,.buk/compiler=1/2,.buk/verify-shadow=1/0') { throw "clean dry run selected the wrong targets: $counts" }
        if (-not (Test-Path -LiteralPath (Join-Path $root '.buk/test-artifacts/old-a')) -or ($dry | Where-Object { $_.removed -ne 0 })) { throw 'clean dry run deleted a directory' }
        if (($dry | Where-Object target -EQ '.buk/test-artifacts').bytes -le 0) { throw 'clean -Measure reported no size' }
        $null = Invoke-ArtifactClean -Root $root -Apply
        foreach ($gone in @('.buk/test-artifacts/old-a', 'artifacts/tests/old-c', ".buk/test-results/$unreferenced", '.buk/linux-lane/old-lane', '.buk/compiler/old-image', '.buk/verify-shadow/old-raw')) { if (Test-Path -LiteralPath (Join-Path $root $gone)) { throw "clean -Apply retained '$gone'" } }
        foreach ($kept in @('.buk/test-artifacts/new-b', '.buk/verify-shadow/new-raw', ".buk/test-results/$referenced", ".buk/test-results/$fresh", 'sentinel/keep.txt', '.buk/receipts/foundation/receipt.json', '.buk/compiler/current-image', '.buk/compiler/image-check', '.buk/compiler/ready-to-run.json')) {
            if (-not (Test-Path -LiteralPath (Join-Path $root $kept))) { throw "clean -Apply removed protected '$kept'" }
        }
        if ($linked -and [IO.File]::ReadAllText((Join-Path $root 'sentinel/keep.txt')) -cne 'outside the clean targets') { throw 'clean followed a reparse point' }
        Assert-HarnessRejects 'clean target outside parent' 'unsafe generated-directory cleanup target' { Assert-CleanTarget (Join-Path $root 'sentinel') (Join-Path $root 'artifacts/tests') $root }
        Assert-HarnessRejects 'clean nested target' 'unsafe generated-directory cleanup target' { Assert-CleanTarget (Join-Path $root '.buk/test-artifacts/new-b/x') (Join-Path $root '.buk/test-artifacts') $root }
        Assert-HarnessRejects 'clean parent escaping root' 'unsafe generated-directory cleanup target' { Assert-CleanTarget (Join-Path $root 'x/y') (Join-Path $root 'x') (Join-Path $root 'sentinel') }
        if ($linked) {
            $linkedParent = Join-Path $root '.buk/linked-parent'
            New-Item -ItemType $linkType -Path $linkedParent -Target (Join-Path $root 'sentinel') | Out-Null
            Assert-HarnessRejects 'clean through linked parent' 'parent is a link' { Assert-CleanTarget (Join-Path $linkedParent 'keep') $linkedParent $root }
            Remove-TreeWithoutFollowing ([IO.DirectoryInfo]::new($linkedParent))
            if (-not (Test-Path -LiteralPath (Join-Path $root 'sentinel/keep.txt'))) { throw 'link removal followed its target' }
        }
        Assert-HarnessRejects 'clean zero retention' 'at least 1' { Invoke-ArtifactClean -Root $root -RetentionHours 0 }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-clean-*' }
}

# The scalars freshness check compares the generator's exact bytes, rejects a stale,
# missing or CRLF module, a failing generator and one that prints no module, and
# -Apply writes exactly the generated bytes.
function Test-ScalarsCheck {
    $root = New-GeneratedDirectory 'buk-harness-scalars-'
    try {
        New-Item -ItemType Directory -Force -Path (Join-Path $root 'tools'), (Join-Path $root 'lib/Std.Kernel/src') | Out-Null
        $generator = Join-Path $root 'tools/generate-scalars.ps1'
        $module = Join-Path $root 'lib/Std.Kernel/src/scalars.buk'
        $text = "// Generated by tools/generate-scalars.ps1; fixture`nmodule Std.Kernel.Scalars;`n"
        $emit = { param($body) [IO.File]::WriteAllText($generator, "[Console]::Out.Write(`"$body`")") }
        & $emit '// Generated by tools/generate-scalars.ps1; fixture`nmodule Std.Kernel.Scalars;`n'
        Assert-HarnessRejects 'scalars module missing' 'is stale' { Invoke-ScalarsCheck -Root $root }
        [IO.File]::WriteAllText($module, $text)
        Invoke-ScalarsCheck -Root $root
        [IO.File]::WriteAllText($module, $text.Replace("`n", "`r`n"))
        Assert-HarnessRejects 'scalars module with CRLF' 'is stale' { Invoke-ScalarsCheck -Root $root }
        [IO.File]::WriteAllText($module, $text + "`n")
        Assert-HarnessRejects 'scalars module with a trailing line' 'is stale' { Invoke-ScalarsCheck -Root $root }
        Invoke-ScalarsCheck -Root $root -Apply
        if ([IO.File]::ReadAllText($module) -cne $text) { throw 'scalars -Apply did not write the exact generated bytes' }
        & $emit '// Generated by tools/generate-scalars.ps1; fixture`r`nmodule Std.Kernel.Scalars;`r`n'
        Assert-HarnessRejects 'scalars generator printing CRLF' 'is stale' { Invoke-ScalarsCheck -Root $root }
        & $emit ''
        Assert-HarnessRejects 'scalars generator printing nothing' 'printed no generated module' { Invoke-ScalarsCheck -Root $root -Apply }
        if ([IO.File]::ReadAllText($module) -cne $text) { throw 'scalars -Apply wrote the output of a broken generator' }
        [IO.File]::WriteAllText($generator, 'throw "fixture generator failure"')
        Assert-HarnessRejects 'scalars generator failure' 'failed with exit' { Invoke-ScalarsCheck -Root $root }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-scalars-*' }
}

# tools/generate-scale.ps1 is a pure function of its parameters: the same size,
# seed and language write the same bytes (LF only), for Buk and for Rust; both
# languages expect the model's output; the one-module edit changes that output;
# the line count is near the request; another seed writes another program; a seed
# with no cross-module leaf call is refused; and a non-empty output directory is
# refused. The model itself is checked against the emitted programs only by
# building and running them: `scale` does that for every program it measures
# (NIGHTLY-001 runs it). compile-scale.ps1 -SelfTest checks its grant admission
# rule and its median.
# Execute the real script binder, scale dispatch and wrapper with only compiler
# operations replaced. The child keeps the scale binder and generation owners.
function Test-ScaleParameterForwarding([string] $Directory) {
    $harness = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'buk.ps1'), [ref] $null, [ref] $null)
    $scale = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'compile-scale.ps1'), [ref] $null, [ref] $null)
    $wrapper = $harness.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq 'Invoke-Scale' }, $false)
    $dispatch = $harness.Find({ param($node) $node -is [Management.Automation.Language.SwitchStatementAst] -and $node.Condition.Extent.Text -ceq '$Command' }, $true)
    if (-not $wrapper -or -not $dispatch) { throw 'scale wrapper/dispatch owner missing' }
    $definitions = foreach ($name in @('Get-BorrowWorkloadSource', 'New-BorrowPrograms')) {
        $definition = $scale.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name }, $false)
        if (-not $definition) { throw "scale generation owner missing: $name" }
        $definition.Extent.Text
    }
    $fixture = Join-Path $Directory 'wrapper'
    $null = New-Item -ItemType Directory -Force $fixture
    $mocks = @'
$script:RepositoryRoot = $PSScriptRoot
function Ensure-ReleaseBuild {}
function Get-CandidateIdentity { @{ baseIdentity = 'fixture'; treeIdentity = 'fixture' } }
function Get-PatchIdentity { 'fixture' }
function Get-BukClientPath { 'unused compiler fixture' }
function Assert-SameIdentity {}
function Assert-ReleaseBuild {}
'@
    [IO.File]::WriteAllText((Join-Path $fixture 'buk.ps1'), ("[CmdletBinding()]`n" + $harness.ParamBlock.Extent.Text + "`n" + $mocks + "`n" + $wrapper.Extent.Text + "`n" + $dispatch.Extent.Text), [Text.UTF8Encoding]::new($false))
    $generation = @'
$utf8 = [Text.UTF8Encoding]::new($false)
$runDirectory = $OutputDirectory
$programs = @(New-BorrowPrograms)
$captured = [ordered]@{ loanBound = $PSBoundParameters.ContainsKey('LoanCounts'); summaryBound = $PSBoundParameters.ContainsKey('SummaryMembers'); loans = $LoanCounts; summaries = $SummaryMembers; programs = $programs }
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'forwarded.json'), ($captured | ConvertTo-Json -Depth 20), $utf8)
'@
    [IO.File]::WriteAllText((Join-Path $fixture 'compile-scale.ps1'), ("[CmdletBinding()]`n" + $scale.ParamBlock.Extent.Text + "`n" + ($definitions -join "`n") + "`n" + $generation), [Text.UTF8Encoding]::new($false))
    $cases = @(
        @{ name = 'custom'; arguments = [ordered]@{ LoanCounts = @(0, 1); SummaryMembers = @(3, 5) }; loans = @(0, 1); summaries = @(3, 5) },
        @{ name = 'zero'; arguments = [ordered]@{ LoanCounts = @(0); SummaryMembers = @(1) }; loans = @(0); summaries = @(1) },
        @{ name = 'omitted'; arguments = @{}; loans = @(8, 32, 64); summaries = @(2, 8, 32) },
        @{ name = 'empty'; arguments = [ordered]@{ LoanCounts = @(); SummaryMembers = @() }; loans = @(); summaries = @() },
        @{ name = 'null'; arguments = [ordered]@{ LoanCounts = $null; SummaryMembers = $null }; loans = $null; summaries = $null }
    )
    foreach ($case in $cases) {
        $output = Join-Path $fixture $case.name
        $null = New-Item -ItemType Directory -Force $output
        # Ordered splats: a binder failure names the first invalid argument in splat order.
        $arguments = [ordered]@{ Command = 'scale'; Workloads = @('borrow'); Output = $output; SkipRust = $true; Repeat = 1 }
        foreach ($key in $case.arguments.Keys) { $arguments[$key] = $case.arguments[$key] }
        $referenceOutput = Join-Path $fixture ($case.name + '-reference')
        $null = New-Item -ItemType Directory -Force $referenceOutput
        $referenceArguments = [ordered]@{ OutputDirectory = $referenceOutput; Workloads = @('borrow') }
        foreach ($key in $case.arguments.Keys) { $referenceArguments[$key] = $case.arguments[$key] }
        $referenceFailure = $null; $wrapperFailure = $null
        try { & (Join-Path $fixture 'compile-scale.ps1') @referenceArguments } catch {
            if ($_.Exception -isnot [Management.Automation.ParameterBindingException]) { throw }
            $referenceFailure = $_.FullyQualifiedErrorId.Split(',')[0] + ':' + $_.Exception.ParameterName
        }
        try { & (Join-Path $fixture 'buk.ps1') @arguments } catch {
            if ($_.Exception -isnot [Management.Automation.ParameterBindingException]) { throw }
            $wrapperFailure = $_.FullyQualifiedErrorId.Split(',')[0] + ':' + $_.Exception.ParameterName
        }
        if ($referenceFailure -or $wrapperFailure) {
            if ($case.name -cin @('custom', 'zero', 'omitted') -or $referenceFailure -cne $wrapperFailure) { throw "scale wrapper changed binder admission: $($case.name) [$referenceFailure] [$wrapperFailure]" }
            continue
        }
        $captured = Get-Content -LiteralPath (Join-Path $output 'forwarded.json') -Raw | ConvertFrom-Json
        $reference = Get-Content -LiteralPath (Join-Path $referenceOutput 'forwarded.json') -Raw | ConvertFrom-Json
        foreach ($pair in @(@('loans', 'LoanCounts'), @('summaries', 'SummaryMembers'))) {
            if (($captured.($pair[0]) | ConvertTo-Json -Compress) -cne ($case.($pair[0]) | ConvertTo-Json -Compress)) { throw "scale wrapper changed $($pair[1]): $($case.name)" }
            if (($captured.($pair[0]) | ConvertTo-Json -Compress) -cne ($reference.($pair[0]) | ConvertTo-Json -Compress)) { throw "scale wrapper changed existing empty/null values: $($case.name)" }
            $bound = if ($pair[0] -ceq 'loans') { $captured.loanBound } else { $captured.summaryBound }
            if ($bound -ne $case.arguments.Contains($pair[1])) { throw "scale wrapper changed omission: $($case.name) $($pair[1])" }
        }
        $expected = @(foreach ($shape in @('loans-live', 'loans-sequential', 'loans-disjoint', 'summary-ring', 'summary-chain')) {
            $counts = if ($shape.StartsWith('loans-', [StringComparison]::Ordinal)) { $case.loans } else { $case.summaries }
            foreach ($count in $counts | Sort-Object -Unique) { "$shape-$count" }
        })
        if ((@($captured.programs | ForEach-Object name) -join '|') -cne ($expected -join '|')) { throw "scale wrapper generated different identities: $($case.name)" }
        foreach ($program in $captured.programs) {
            if ($program.name -cne "$($program.dimensions.shape)-$($program.dimensions.requestedCount)") { throw 'scale fixture dimensions differ from identity' }
            if ((Get-FileSha256 (Join-Path $program.directory 'src/main.buk')) -cne $program.sourceSha256) { throw 'scale fixture bytes differ from recorded identity' }
        }
    }
    Write-Host "PASS scale wrapper: $($cases.Count) bound/omitted/empty/null selections with actual generated identities"
}

function Test-ScaleGenerator {
    $root = New-GeneratedDirectory 'buk-harness-scale-'
    try {
        Test-ScaleParameterForwarding $root
        $generate = {
            param([string] $Name, [string] $Language, [int] $Seed, [int] $Lines = 600)
            $arguments = @('-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'generate-scale.ps1'), '-Lines', $Lines, '-Language', $Language, '-Seed', $Seed, '-Edits', 3, '-OutputDirectory', (Join-Path $root $Name))
            if ($Language -ceq 'buk') { $arguments += @('-StdRoot', (Join-Path $root 'lib')) }
            $output = & (Get-Process -Id $PID).Path @arguments 2>&1
            if ($LASTEXITCODE -ne 0) { throw "generate-scale.ps1 failed: $output" }
            $directory = Join-Path $root $Name
            $files = [ordered]@{}
            foreach ($file in Get-ChildItem -LiteralPath $directory -Recurse -File | Sort-Object FullName) { $files[[IO.Path]::GetRelativePath($directory, $file.FullName).Replace('\', '/')] = [IO.File]::ReadAllText($file.FullName) }
            return $files
        }
        $first = & $generate 'buk-a' 'buk' 7
        $second = & $generate 'buk-b' 'buk' 7
        if (($first.Keys -join '|') -cne ($second.Keys -join '|') -or @($first.Keys | Where-Object { $first[$_] -cne $second[$_] }).Count) { throw 'generate-scale.ps1 wrote different programs for one seed' }
        if (@($first.Values | Where-Object { $_.Contains("`r") }).Count) { throw 'generate-scale.ps1 wrote a CR' }
        foreach ($required in @('buk.toml', 'scale.json', 'src/core.buk', 'src/main.buk', 'src/m0001.buk', 'src/m0002.buk')) { if (-not $first.Contains($required)) { throw "generate-scale.ps1 wrote no $required" } }
        $description = $first['scale.json'] | ConvertFrom-Json
        # Three edit variants (PERF-VERIFY-001 T3.16): distinct modules and outputs, none the base's.
        $variants = @($description.edits | ForEach-Object { $_.replacement })
        if ($variants.Count -ne 3 -or @($variants | Where-Object { -not $first.Contains($_) }).Count -or @(@($variants | ForEach-Object { $first[$_] }) + $first[$description.editPath] | Sort-Object -Unique -CaseSensitive).Count -ne 4) { throw 'generate-scale.ps1 wrote no three distinct edited modules' }
        if (@(@($description.edits | ForEach-Object { $_.expectedStdout }) + $description.expectedStdout | Sort-Object -Unique -CaseSensitive).Count -ne 4) { throw 'the one-module edits do not change the expected output distinctly' }
        if ([Math]::Abs($description.lines - 600) -gt 90) { throw "generate-scale.ps1 wrote $($description.lines) lines for 600 requested" }
        $rust = & $generate 'rust' 'rust' 7
        $rustAgain = & $generate 'rust-b' 'rust' 7
        if (@($rust.Keys | Where-Object { $rust[$_] -cne $rustAgain[$_] }).Count) { throw 'generate-scale.ps1 wrote different Rust programs for one seed' }
        $rustDescription = $rust['scale.json'] | ConvertFrom-Json
        if (-not $rust.Contains('Cargo.toml') -or $rustDescription.expectedStdout -cne $description.expectedStdout -or (@($rustDescription.edits | ForEach-Object { $_.expectedStdout }) -join '|') -cne (@($description.edits | ForEach-Object { $_.expectedStdout }) -join '|')) { throw 'the Buk and Rust programs of one seed expect different output' }
        $other = & $generate 'buk-c' 'buk' 8
        if (@($first.Keys | Where-Object { $first[$_] -cne $other[$_] }).Count -eq 0) { throw 'generate-scale.ps1 ignored its seed' }
        Assert-HarnessRejects 'scale generator into a non-empty directory' 'is not empty' { & $generate 'buk-a' 'buk' 7 }
        # At 500 lines seed 0 has no cross-module leaf call, so no edit can reach a dependent.
        Assert-HarnessRejects 'scale program without a cross-module leaf call' 'no cross-module leaf call' { & $generate 'buk-d' 'buk' 0 500 }
        # The command plan preserves arguments as tokens and resolves no profiler
        # for ordinary measurements. A fake resolver checks the trace branch.
        $measurementArguments = @('measure', 'session', 'fixture with spaces/buk.toml', '--requests')
        $plainMeasurement = Get-BukMeasurementCommand 'fixture bukc' $measurementArguments $null
        if ($plainMeasurement.profiled -or $plainMeasurement.tracePath -or $plainMeasurement.executable -cne 'fixture bukc' -or ($plainMeasurement.arguments -join '|') -cne ($measurementArguments -join '|')) { throw 'ordinary measurement command changed argument boundaries' }
        & {
            function Get-Command([string] $Name) { if ($Name -cne 'dotnet-trace') { throw 'unexpected profiler lookup' }; return [pscustomobject]@{ Source = 'fixture profiler' } }
            $profiledMeasurement = Get-BukMeasurementCommand 'fixture bukc' $measurementArguments 'trace with spaces.nettrace'
            $expected = @('collect', '--profile', 'dotnet-sampled-thread-time,gc-verbose', '--format', 'Speedscope', '--output', 'trace with spaces.nettrace', '--show-child-io', '--', 'fixture bukc') + $measurementArguments
            if (-not $profiledMeasurement.profiled -or $profiledMeasurement.tracePath -cne 'trace with spaces.nettrace' -or $profiledMeasurement.executable -cne 'fixture profiler' -or ($profiledMeasurement.arguments -join '|') -cne ($expected -join '|')) { throw 'profiled measurement command changed target or argument boundaries' }
        }
        $traceCommand = @{ profiled = $true; tracePath = (Join-Path $root 'missing.nettrace') }
        Assert-HarnessRejects 'missing profiler conversion' 'no completed trace' { Assert-BukMeasurementTrace $traceCommand }
        [IO.File]::WriteAllText($traceCommand.tracePath, 'trace fixture')
        [IO.File]::WriteAllText([IO.Path]::ChangeExtension($traceCommand.tracePath, 'speedscope.json'), '{"shared":{"frames":[]},"profiles":[]}')
        Assert-HarnessRejects 'incomplete profiler conversion' 'incomplete Speedscope' { Assert-BukMeasurementTrace $traceCommand }
        $speedscopeFixture = [IO.Path]::ChangeExtension($traceCommand.tracePath, 'speedscope.json')
        [IO.File]::WriteAllText($speedscopeFixture, '{"shared":{"frames":[]},"profiles":[{"events":[]}]}')
        Assert-BukMeasurementTrace $traceCommand
        foreach ($truncated in @('{"shared":{"frames":[]},"profiles":[{},', '{"shared":{"frames":[]},"profiles":[{"events":[{},')) {
            [IO.File]::WriteAllText($speedscopeFixture, $truncated)
            Assert-HarnessRejects 'truncated profiler conversion' '' { Assert-BukMeasurementTrace $traceCommand }
        }
        . (Join-Path $PSScriptRoot 'compile-scale.ps1') -SelfTest -Optimization DeVeLoPmEnT -BaselineOptimization BASELINE -RepositoryRoot $script:RepositoryRoot
        & (Join-Path $PSScriptRoot 'perf/trx-summary.ps1') -SelfTest
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-scale-*' }
}

# With the verified compiler: one real `scale` round over the generated 1k
# program (it must build and exit 42 in every scenario), so a generator or
# recipe that no longer compiles fails here, not in a gate measurement.
function Test-ScaleWorkloads {
    $root = New-GeneratedDirectory 'buk-harness-scale-run-'
    try {
        $run = Join-Path $root 'run'
        & (Join-Path $PSScriptRoot 'compile-scale.ps1') -Bukc (Get-BukClientPath) -RepositoryRoot $script:RepositoryRoot -OutputDirectory $run -Workloads scale -Sizes 1000 -Repeat 1 -SkipRust -OrdinaryBuilds | Out-Host
        $results = Get-Content -LiteralPath (Join-Path $run 'results.json') -Raw | ConvertFrom-Json -Depth 100
        $built = @($results.samples | Where-Object { $_.program -ceq 'buk-1000' -and $_.scenario -cin @('cold', 'warm', 'missing-output', 'edit') })
        if ($built.Count -ne 4 -or @($built | Where-Object { $_.validity -cne 'valid' }).Count) { throw 'scale did not measure the generated 1k program in every scenario' }
        if (@($built | Where-Object { $_.scenario -cne 'edit' -and $_.exitCode -ne 42 }).Count) { throw 'the generated 1k program did not exit 42' }
        # PERF-PRODUCTS-001 R56: one real -ViaHost run of the 1k program; the client's route
        # record must name the compile host for every measured sample.
        $hosted = Join-Path $root 'via-host'
        & (Join-Path $PSScriptRoot 'compile-scale.ps1') -Bukc (Get-BukClientPath) -RepositoryRoot $script:RepositoryRoot -OutputDirectory $hosted -Workloads scale -Sizes 1000 -Repeat 1 -SkipRust -OrdinaryBuilds -ViaHost | Out-Host
        $hostedResults = Get-Content -LiteralPath (Join-Path $hosted 'results.json') -Raw | ConvertFrom-Json -Depth 100
        $served = @($hostedResults.samples | Where-Object { $_.program -ceq 'buk-1000' -and $_.round -ge 1 -and $_.scenario -cin @('cold', 'warm', 'missing-output', 'edit') })
        if ($served.Count -ne 4 -or @($served | Where-Object { $_.validity -cne 'valid' -or -not "$($_.hostRoute)".StartsWith('host ', [StringComparison]::Ordinal) }).Count) { throw 'scale -ViaHost did not measure the generated 1k program through the compile host in every scenario' }
        # PERF-VERIFY-001 T3.16: the timed edit is not the warm-up's edit, and the host compiled it.
        $edits = @(@($hostedResults.warmupSamples) + @($served) | Where-Object { $_.program -ceq 'buk-1000' -and $_.scenario -ceq 'edit' })
        $timed = @($edits | Where-Object { $_.round -eq 1 })
        if ($edits.Count -ne 2 -or $edits[0].editIdentity -ceq $edits[1].editIdentity -or $timed.Count -ne 1 -or -not $timed[0].phases.PSObject.Properties['compile-consumer'] -or $timed[0].phases.PSObject.Properties['executable-cache-hit']) { throw 'scale -ViaHost timed an edit the compile host had already seen' }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-scale-run-*' }
    Write-Host 'PASS scale workloads: generated 1k program builds and exits 42, one-shot and through the compile host (a new edit per round, compiled)'
}

# The live affinity map is well formed, names only existing traits, narrows every
# test file and classifies representative paths; test selection is exclusive.
function Test-TestAffinity {
    Assert-HarnessRejects 'implicit full suite' 'explicit Filter/Slice or -FullSuite' { Assert-TestSelection '' }
    Assert-HarnessRejects 'conflicting selectors' 'exclusively' { Assert-TestSelection 'Category=HIR' -FullSuite }
    Assert-HarnessRejects 'affected with filter' 'exclusive with -Filter/-Slice/-FullSuite' { Assert-TestSelection 'Slice=native' -Affected }
    Assert-HarnessRejects 'affected with full suite' 'exclusive with -Filter/-Slice/-FullSuite' { Assert-TestSelection '' -FullSuite -Affected }
    Assert-TestSelection 'Category=HIR'; Assert-TestSelection '' -FullSuite; Assert-TestSelection '' -Affected
    if ((Join-TestFilter 'Category=A' 'native') -cne 'Category=A&Slice=native' -or (Join-TestFilter '' '') -cne '') { throw 'test filter composition is wrong' }
    Test-TestAffinityCoverageFixture
    Test-AffectedProjectFixture
    $affinity = Read-TestAffinity
    foreach ($case in @(
        @{ paths = @('roadmap/plan.md', 'language/syntax.md', 'status/stdlib-capabilities.json', 'tools/buk.ps1', 'development/test-affinity.json'); filter = ''; wide = 0 },
        @{ paths = @('lib/Std.Runtime/src/runtime.buk'); includes = 'Slice=runtime'; wide = 0 },
        @{ paths = @('src/Buk.Backend.Llvm/LlvmModule.fs'); includes = 'Category=LLVM'; wide = 0 },
        @{ paths = @('status/compiler-primitives.json'); filter = 'Slice=architecture'; wide = 0 },
        @{ paths = @('tests/Buk.Tests/QueryTests.fs', 'roadmap/plan.md'); filter = 'Slice=query'; wide = 0 },
        @{ paths = @('global.json'); wide = 1 }, @{ paths = @('lib/Std.Kernel/src/kernel.buk'); wide = 1 },
        @{ paths = @('unknown/code.fs'); wide = 1 }, @{ paths = @('SRC/Buk.Mir/MirLowering.fs'); wide = 1 }
    )) {
        $selection = Get-AffectedTestSelection $case.paths $affinity
        $wide = $selection.fullSuite.Count + $selection.unmapped.Count
        if ($wide -ne $case.wide -or ($case.ContainsKey('filter') -and $selection.filter -cne $case.filter) -or ($case.includes -and $case.includes -cnotin $selection.fragments)) {
            throw "test affinity misclassified '$($case.paths -join ', ')': filter '$($selection.filter)', wide $wide"
        }
    }
}

# Compile-list narrowing of test -Affected over a fixture repository: only a
# change that adds or removes plain Compile items whose files changed as well is
# narrowed; a reorder, other project content, item metadata, a file outside the
# change, a new or malformed project file keep the project path (so the test
# project still needs the full suite).
function Test-AffectedProjectFixture {
    $root = New-GeneratedDirectory 'buk-harness-affected-'
    $originalRoot = $script:RepositoryRoot; $fixture = $script:HarnessFixture
    try {
        $script:HarnessFixture = $true; $script:RepositoryRoot = $root
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'), @('core.autocrlf', 'false'))) { $null = Invoke-HarnessGit (@('config') + $setting) }
        $project = 'tests/Buk.Tests/Buk.Tests.fsproj'
        # A plain group, a second plain group and a Debug-only group; items go into the three.
        $shape = {
            param([string[]] $Items, [string] $Extra = '', [string[]] $Second = @(), [string[]] $Debug = @())
            $list = { param($names) (@($names) | Where-Object { $_ } | ForEach-Object { "    <Compile Include=`"$_`" />`n" }) -join '' }
            "<Project Sdk=`"Microsoft.NET.Sdk`">`n  <ItemGroup>`n" + (& $list $Items) + "  </ItemGroup>`n  <ItemGroup>`n" + (& $list $Second) +
            "  </ItemGroup>`n  <ItemGroup Condition=`"'`$(Configuration)'=='Debug'`">`n" + (& $list $Debug) + "  </ItemGroup>$Extra`n</Project>`n"
        }
        $null = Set-FixtureFile $project (& $shape @('TestHelpers.fs', 'ATests.fs', 'BTests.fs'))
        foreach ($file in @('TestHelpers.fs', 'ATests.fs', 'BTests.fs')) { $null = Set-FixtureFile "tests/Buk.Tests/$file" "module $($file.Replace('.fs', ''))" }
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Affected fixture')
        $base = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        foreach ($case in @(
            @{ name = 'added test file'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', 'CTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $true },
            @{ name = 'inserted test file'; items = @('TestHelpers.fs', 'CTests.fs', 'ATests.fs', 'BTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $true },
            @{ name = 'removed test file'; items = @('TestHelpers.fs', 'BTests.fs'); changed = @('tests/Buk.Tests/ATests.fs'); narrowed = $true },
            @{ name = 'unchanged listed file'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', 'CTests.fs'); changed = @(); narrowed = $false },
            @{ name = 'reorder'; items = @('TestHelpers.fs', 'BTests.fs', 'ATests.fs'); changed = @(); narrowed = $false },
            @{ name = 'reorder with an addition'; items = @('TestHelpers.fs', 'BTests.fs', 'ATests.fs', 'CTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $false },
            @{ name = 'package change'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', 'CTests.fs'); extra = "`n  <ItemGroup><PackageReference Include=`"X`" Version=`"1.0.0`" /></ItemGroup>"; changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $false },
            @{ name = 'wildcard item'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', '*.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $false },
            @{ name = 'malformed project'; raw = '<Project><ItemGroup>'; changed = @(); narrowed = $false },
            @{ name = 'item moved into the Debug-only group'; items = @('TestHelpers.fs', 'ATests.fs'); debug = @('BTests.fs'); changed = @(); narrowed = $false },
            @{ name = 'new item in the Debug-only group'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs'); debug = @('CTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $false },
            @{ name = 'item moved to the second plain group'; items = @('TestHelpers.fs', 'ATests.fs'); second = @('BTests.fs'); changed = @(); narrowed = $false },
            @{ name = 'new item in the second plain group'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs'); second = @('CTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $true },
            @{ name = 'duplicate item'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', 'CTests.fs', 'CTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $false },
            @{ name = 'case variant of a changed file'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', 'ctests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $false },
            @{ name = 'parent-relative include'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', '..\Buk.Tests\CTests.fs'); changed = @('tests/Buk.Tests/CTests.fs'); narrowed = $true },
            @{ name = 'Compile Remove'; items = @('TestHelpers.fs', 'ATests.fs', 'BTests.fs'); extra = "`n  <ItemGroup><Compile Remove=`"ATests.fs`" /></ItemGroup>"; changed = @(); narrowed = $false }
        )) {
            $text = if ($case.raw) { $case.raw } else { & $shape $case.items $case.extra $case.second $case.debug }
            $null = Set-FixtureFile $project $text
            $paths = @($project) + @($case.changed)
            $selected = @(Get-AffectedSelectionPaths $base $paths)
            if (($project -cnotin $selected) -ne $case.narrowed -or @($selected | Where-Object { $_ -cne $project }).Count -ne @($case.changed).Count) { throw "compile-list narrowing misjudged the $($case.name): $($selected -join ', ')" }
        }
        $null = Set-FixtureFile 'tests/Other/Other.fsproj' (& $shape @('X.fs'))
        if (@(Get-AffectedSelectionPaths $base @('tests/Other/Other.fsproj', 'tests/Other/X.fs')) -cnotcontains 'tests/Other/Other.fsproj') { throw 'a project file new since the base was narrowed' }
        # A narrowed test project selects its files' rules instead of the full suite.
        $null = Set-FixtureFile $project (& $shape @('TestHelpers.fs', 'ATests.fs', 'BTests.fs', 'QueryTests.fs'))
        $selection = Get-AffectedTestSelection (Get-AffectedSelectionPaths $base @($project, 'tests/Buk.Tests/QueryTests.fs')) (Read-TestAffinity $originalRoot)
        if ($selection.filter -cne 'Slice=query' -or $selection.fullSuite.Count -or $selection.unmapped.Count) { throw "a narrowed test project did not select its new file's rule: $($selection.filter)" }
    }
    finally {
        $script:HarnessFixture = $fixture; $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $root 'buk-harness-affected-*'
    }
}

# Live affinity coverage over a fixture root: a clean map passes; an unmapped or
# widened test file, an unclassified helper and a filter naming no declared trait
# are truth errors, so `check` fails, and so does every profile (each has a truth
# step, the same Invoke-Step route whether it runs in-process or as a child).
function Test-TestAffinityCoverageFixture {
    $root = New-GeneratedDirectory 'buk-harness-affinity-'
    $originalRoot = $script:RepositoryRoot; $fixture = $script:HarnessFixture
    try {
        $script:HarnessFixture = $true
        $null = Invoke-HarnessGit @('init', '--initial-branch=main') -Root $root
        $write ={ param($relative, $text) $path = Join-Path $root $relative; New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null; [IO.File]::WriteAllText($path, $text) }
        $map = [ordered]@{ schemaVersion = 'buk.test-affinity.v1'; rules = @(
                [ordered]@{ pattern = '^tests/Buk\.Tests/AlphaTests\.fs$'; filters = @('Slice=alpha') },
                [ordered]@{ pattern = '^tests/Buk\.Tests/Helpers\.fs$'; fullSuite = $true; reason = 'shared helpers' }); noTests = @([ordered]@{ pattern = '\.md$' }) }
        & $write 'development/test-affinity.json' ($map | ConvertTo-Json -Depth 5)
        & $write 'tests/Buk.Tests/AlphaTests.fs' "module AlphaTests`n[<Fact; Trait(`"Slice`", `"alpha`")>]`nlet alpha () = ()`n"
        & $write 'tests/Buk.Tests/Helpers.fs' "module Helpers`nlet help () = ()`n"
        & $write 'tests/Buk.Tests/obj/Release/Generated.fs' "module Generated`n[<Fact>]`nlet generated () = ()`n"
        $clean = @(Get-TestAffinityErrors $root)
        if ($clean.Count) { throw "clean affinity fixture was rejected: $($clean -join '; ')" }
        foreach ($case in @(
            @('unmapped test file', 'tests/Buk.Tests/BetaTests.fs', "module BetaTests`n", 'test file has no narrowing rule in development/test-affinity.json: tests/Buk.Tests/BetaTests.fs'),
            @('unmapped Fact file', 'tests/Buk.Tests/Gamma.fs', "module Gamma`n[<Fact>]`nlet gamma () = ()`n", 'test file has no narrowing rule in development/test-affinity.json: tests/Buk.Tests/Gamma.fs'),
            @('nested Theory file', 'tests/Buk.Tests/Sub/Delta.fs', "module Delta`n[< Theory >]`nlet delta () = ()`n", 'no narrowing rule in development/test-affinity.json: tests/Buk.Tests/Sub/Delta.fs'),
            @('tests in a full-suite file', 'tests/Buk.Tests/Helpers.fs', "module Helpers`n[<Fact>]`nlet help () = ()`n", 'no narrowing rule in development/test-affinity.json: tests/Buk.Tests/Helpers.fs'),
            @('unclassified helper', 'tests/Buk.Tests/Support.fs', "module Support`n", 'matches no rule or noTests entry in development/test-affinity.json: tests/Buk.Tests/Support.fs'),
            @('undeclared trait', 'development/test-affinity.json', (($map | ConvertTo-Json -Depth 5).Replace('"Slice=alpha"', '"Slice=alpha", "Slice=missing"')), 'names a trait no test declares: Slice=missing')
        )) {
            $path = Join-Path $root $case[1]
            $saved = if (Test-Path -LiteralPath $path) { [IO.File]::ReadAllText($path) } else { $null }
            & $write $case[1] $case[2]
            try {
                if (-not (@(Get-TestAffinityErrors $root) -like "*$($case[3])*")) { throw "affinity coverage missed the $($case[0])" }
                if (-not (@(Get-RepositoryTruthErrors $root) -like "*$($case[3])*")) { throw "truth does not report the $($case[0])" }
                if ($case[0] -ceq 'unmapped test file') {
                    # The gates themselves: check, and the truth step every profile runs
                    # (a building profile runs it as a profile-step child through this
                    # same Invoke-RecordedStep; Test-ConcurrentProfileStep covers the child route).
                    $script:RepositoryRoot = $root
                    try {
                        Assert-HarnessRejects 'check with an unmapped test file' $case[3] { Invoke-Check }
                        foreach ($profile in (Read-Json (Join-Path $originalRoot 'development/agent-workflow-profiles.json')).profiles.PSObject.Properties) {
                            if ('truth' -cnotin @($profile.Value.rootSteps)) { throw "profile '$($profile.Name)' does not run truth" }
                        }
                        Assert-HarnessRejects 'profile truth step with an unmapped test file' $case[3] { Invoke-RecordedStep 'truth' 'strict' }
                    }
                    finally { $script:RepositoryRoot = $originalRoot }
                }
            }
            finally { if ($null -eq $saved) { Remove-Item -LiteralPath $path } else { [IO.File]::WriteAllText($path, $saved) } }
        }
        if (@(Get-TestAffinityErrors $root).Count) { throw 'affinity fixture was not restored' }
    }
    finally {
        $script:RepositoryRoot = $originalRoot; $script:HarnessFixture = $fixture
        Remove-GeneratedDirectory $root 'buk-harness-affinity-*'
    }
}

# Scheduling with a fake runner: concurrent steps start when 'tests' starts with
# the profile name, records keep profile order, profiles without tests stay
# sequential, and sequential or child failures stop or await every started child.
function Test-ProfileSchedule {
    $scheduleLog = [Collections.Generic.List[string]]::new()
    $scheduleFail = ''
    $fake = @{
        run = { param($s, $p, $m) $scheduleLog.Add("run:$s"); if ($p -cne 'fixture-profile' -or $m -cne 'strict') { throw 'runner lost the profile or mode' }; if ($s -ceq $scheduleFail) { throw "fixture $s failed" }; [ordered]@{ step = $s; mode = 'sequential' } }
        start = { param($s, $p) $scheduleLog.Add("start:$s"); if ($p -cne 'fixture-profile') { throw 'concurrent start lost the profile' }; [pscustomobject]@{ step = $s } }
        complete = { param($h) $scheduleLog.Add("complete:$($h.step)"); if ($h.step -ceq $scheduleFail) { throw "fixture $($h.step) failed" }; [ordered]@{ step = $h.step; mode = 'concurrent' } }
        stop = { param($h) $scheduleLog.Add("stop:$($h.step)") }
    }
    $invoke = { param($steps) Invoke-ProfileSteps $steps 'fixture-profile' 'strict' $fake }
    $steps = @('doctor', 'format-check', 'release-build', 'tests', 'architecture', 'native-run', 'numeric-policy', 'truth', 'diff-check')
    $records = @(& $invoke $steps)
    if (($records.step -join ',') -cne ($steps -join ',')) { throw 'profile schedule changed the receipt step order' }
    if ((@($records | Where-Object { $_.mode -eq 'concurrent' }).step -join ',') -cne 'architecture,numeric-policy,truth,diff-check') { throw 'profile schedule ran the wrong steps concurrently' }
    $expected = 'run:doctor,run:format-check,run:release-build,start:architecture,start:numeric-policy,start:truth,start:diff-check,run:tests,run:native-run,complete:architecture,complete:numeric-policy,complete:truth,complete:diff-check'
    if (($scheduleLog -join ',') -cne $expected) { throw "profile schedule order is wrong: $($scheduleLog -join ',')" }
    $scheduleLog.Clear()
    $foundation = @('doctor', 'truth', 'harness-self-test', 'diff-check')
    $null = & $invoke $foundation
    if (($scheduleLog -join ',') -cne (($foundation | ForEach-Object { "run:$_" }) -join ',')) { throw 'a profile without tests ran steps concurrently' }
    $scheduleLog.Clear(); $scheduleFail = 'tests'
    Assert-HarnessRejects 'sequential failure with children' 'fixture tests failed' { & $invoke $steps }
    if (@($scheduleLog -like 'stop:*').Count -ne 4 -or @($scheduleLog -like 'complete:*').Count -ne 0) { throw 'a sequential failure did not stop every started child' }
    $scheduleLog.Clear(); $scheduleFail = 'architecture'
    Assert-HarnessRejects 'concurrent step failure' 'architecture: fixture architecture failed' { & $invoke $steps }
    if (@($scheduleLog -like 'complete:*').Count -ne 4 -or @($scheduleLog -like 'stop:*').Count -ne 0) { throw 'a child failure did not await every started child' }
}

# The Linux lane under RequireVerifiedBuild with Docker stubbed (the container's
# stamp/restore writes are simulated): every run mounts only a committed copy of
# the candidate under .buk/linux-lane, host build state is untouched and
# re-verified, TRX evidence moves to the host, and the copy is deleted after
# success and failure.
function Test-LinuxLane {
    $laneHost = New-GeneratedDirectory 'buk-harness-linux-'
    $originalRoot = $script:RepositoryRoot; $fixture = $script:HarnessFixture
    $laneLog = [Collections.Generic.List[string]]::new(); $laneFail = ''; $laneStorage = $null
    $hostState = @('.buk/build/release.json', 'obj/project.assets.json')
    function Test-CurrentReleaseBuild { return $true }
    function Assert-ReleaseBuild { $laneLog.Add('verify-host'); foreach ($relative in $hostState) { if ([IO.File]::ReadAllText((Join-Path $laneHost $relative)) -cne 'host') { throw "container changed host $relative" } } }
    function Invoke-Docker([string[]] $Arguments, [string] $Name) {
        $laneLog.Add($Name)
        if ($Name -ceq 'linux restore' -and '-Locked' -cnotin $Arguments) { throw 'Linux lane rewrites committed package locks before qualification' }
        if ($Name -ceq $laneFail) { throw "fixture $Name failed" }
        $mounts = @(for ($index = 0; $index -lt $Arguments.Count - 1; $index++) { if ($Arguments[$index] -ceq '--volume') { $Arguments[$index + 1] } })
        $copy = @($mounts | Where-Object { $_.EndsWith(':/workspace', [StringComparison]::Ordinal) } | ForEach-Object { $_.Substring(0, $_.Length - ':/workspace'.Length) })
        if ($mounts.Count -ne 2 -or $copy.Count -ne 1 -or 'buk-nuget:/tmp/dotnet/.nuget/packages' -cnotin $mounts -or
            [IO.Path]::GetDirectoryName($copy[0]) -cne [IO.Path]::GetFullPath((Join-Path $laneHost '.buk/linux-lane'))) { throw "container mounts more than a lane copy: $($mounts -join ', ')" }
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}') -Root $copy[0]).Trim() -cne $laneTree) { throw 'lane copy does not commit the candidate tree' }
        if ($Name -ceq 'linux build') { foreach ($relative in $hostState) { $path = Join-Path $copy[0] $relative; [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)); [IO.File]::WriteAllText($path, 'container') } }
        if ($Name -ceq 'linux tests') {
            $run = '.buk/test-results/' + [guid]::NewGuid().ToString('N') + '/run.trx'
            $trx = Join-Path $copy[0] $run
            [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($trx))
            [IO.File]::WriteAllText($trx, (Get-FixtureTrx $laneStorage))
            $toolchain = [ordered]@{ os = 'fixture-linux' }
            Write-HarnessJson (Join-Path $copy[0] $Arguments[[array]::IndexOf($Arguments, '-Output') + 1]) ([ordered]@{
                filter = 'Slice=native'; assembly = $laneStorage; executed = 1; passed = 1; skipped = 0; toolchain = $toolchain; toolchainIdentity = Get-JsonIdentity $toolchain
                reports = @([ordered]@{ path = $run; sha256 = Get-FileSha256 $trx; passedTests = @('fixture.passes') })
            })
        }
    }
    try {
        $script:HarnessFixture = $true; $script:RepositoryRoot = $laneHost
        $script:TestAssemblyOverride = 'tests/Fixture.Tests/bin/Release/Fixture.Tests.dll'; $laneStorage = Get-TestAssemblyPath -LinuxLane
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'))) { $null = Invoke-HarnessGit (@('config') + $setting) }
        foreach ($file in @(@('.gitignore', ".buk/`nobj/`n"), @('src/App.fs', 'module App'), @('obj/Forced.props', '<Project />')) + @($hostState | ForEach-Object { , @($_, 'host') })) {
            $path = Join-Path $laneHost $file[0]; [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)); [IO.File]::WriteAllText($path, $file[1])
        }
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('add', '--force', 'obj/Forced.props'); $null = Invoke-HarnessGit @('commit', '-m', 'Linux lane fixture')
        $null = Set-FixtureFile 'src/Uncommitted.fs' 'module Uncommitted'
        $laneTree = Get-ProspectiveTree
        $script:RequireVerifiedBuild = $true
        $before = $script:TestEvidence.Count
        Invoke-LinuxLane ('sha256:' + 'a' * 64) 'Slice=native'
        if (($laneLog -join ',') -cne 'linux restore,linux build,linux authority grant,linux tests,verify-host') { throw "Linux lane order is wrong: $($laneLog -join ',')" }
        if ($script:TestEvidence.Count -ne $before + 1 -or $script:TestEvidence[$before].imageIdentity -cne ('sha256:' + 'a' * 64)) { throw 'Linux lane evidence was not recorded' }
        Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = @($script:TestEvidence[$before]) })
        $script:TestEvidence.RemoveAt($before)
        # Container tests that name another assembly (a host path) are refused.
        $laneLog.Clear(); $laneStorage = Get-TestAssemblyPath
        Assert-HarnessRejects 'Linux lane testing another assembly' "not this worktree's $(Get-TestAssemblyPath -LinuxLane)" { Invoke-LinuxLane ('sha256:' + 'a' * 64) 'Slice=native' }
        if ($script:TestEvidence.Count -ne $before) { throw 'a foreign Linux test run recorded evidence' }
        $laneStorage = Get-TestAssemblyPath -LinuxLane
        $laneLog.Clear(); $laneFail = 'linux tests'
        Assert-HarnessRejects 'failed Linux lane' 'fixture linux tests failed' { Invoke-LinuxLane ('sha256:' + 'a' * 64) '' }
        if ($script:TestEvidence.Count -ne $before -or @(Get-ChildItem -LiteralPath (Join-Path $laneHost '.buk/linux-lane')).Count) { throw 'Linux lane kept evidence or a copy' }
        # A copy that fails half-way is removed as well.
        function New-LinuxLaneCopy([string] $Lane) { $null = New-Item -ItemType Directory -Force -Path (Join-Path $Lane 'partial'); throw 'fixture copy failed' }
        $laneLog.Clear(); $laneFail = ''
        Assert-HarnessRejects 'failed Linux lane copy' 'fixture copy failed' { Invoke-LinuxLane ('sha256:' + 'a' * 64) '' }
        if ($laneLog.Count -or @(Get-ChildItem -LiteralPath (Join-Path $laneHost '.buk/linux-lane')).Count) { throw 'a failed Linux lane copy was kept or reached the container' }
    }
    finally {
        $script:RequireVerifiedBuild = $false; $script:HarnessFixture = $fixture; $script:RepositoryRoot = $originalRoot; $script:TestAssemblyOverride = $null
        Remove-GeneratedDirectory $laneHost 'buk-harness-linux-*'
    }
}

# Grants over a fixture repository with the compiler stubbed: the exact PRJ032
# command form is admitted (quoted spaced manifests, --target, lib and dogfood
# manifests); foreign verbs, untracked, foreign or non-manifest paths, shell text
# and malformed spelling are refused; passes stop when nothing is pending and
# fail after three grant passes or when no grant can resolve the failure.
function Test-Grants {
    $grantRoot = New-GeneratedDirectory 'buk-harness-grants-'
    $originalRoot = $script:RepositoryRoot; $fixture = $script:HarnessFixture
    $grantLog = [Collections.Generic.List[string]]::new()
    $grantScript = [Collections.Generic.Queue[object]]::new()
    $prepareLog = [Collections.Generic.List[string]]::new()
    $prepareFails = $false
    function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild, [switch] $AllowFailure) {
        if ($Arguments[0] -ceq 'prepare') { $prepareLog.Add(($Arguments -join ' ')); if ($prepareFails) { throw 'bukc prepare failed with exit 1' }; return }
        if ($Arguments[0] -ceq 'authority') { $grantLog.Add(($Arguments -join ' ')); if ($Arguments[-1] -ceq 'Buk.Std.Fail') { throw 'fixture grant failure' }; return }
        if ($Arguments[0] -cne 'numeric-policy' -or $Arguments[2] -cne '--out' -or $Arguments[4] -cne '--strict' -or -not $AllowFailure) { throw "unexpected compiler call: $($Arguments -join ' ')" }
        $next = $grantScript.Dequeue()
        if ($null -ne $next.report) { if ($next.report) { [IO.File]::WriteAllText($Arguments[3], $next.report) }; return 1 }
        Write-HarnessJson $Arguments[3] ([ordered]@{ compliant = $next.compliant; violations = 0; qualifications = @($next.failures | ForEach-Object { [ordered]@{ passed = $false; failure = $_ } }) })
        if ($null -ne $next.exitCode) { return $next.exitCode }
        return $(if ($next.compliant) { 0 } else { 1 })
    }
    # The manifest route: `bukc build --locked <manifest> --out <temporary>`. A
    # script entry is either diagnostics (exit 1 with a document, exit 0 without)
    # or a raw exitCode and stderr.
    $buildOuts = [Collections.Generic.List[string]]::new()
    function Invoke-BukCompilerDiagnostics([string[]] $Arguments) {
        if ($Arguments.Count -ne 5 -or (($Arguments[0..3]) -join ' ') -cne 'build --locked dogfood/my app/buk.toml --out' -or
            -not $Arguments[4].StartsWith((Join-Path $script:RepositoryRoot '.buk/grants/'), [StringComparison]::Ordinal)) { throw "unexpected diagnostics call: $($Arguments -join ' ')" }
        $buildOuts.Add($Arguments[4]); New-Item -ItemType Directory -Force -Path $Arguments[4] | Out-Null
        $next = $grantScript.Dequeue()
        if ($null -ne $next.exitCode) { return [pscustomobject]@{ exitCode = $next.exitCode; stderr = $next.stderr } }
        $diagnostics = @($next.diagnostics | ForEach-Object { [ordered]@{ id = $_[0]; category = 'Semantic'; stage = 'binding'; path = $_[2]; line = 3; column = 7; message = $_[1] } })
        return [pscustomobject]@{ exitCode = $(if ($diagnostics.Count) { 1 } else { 0 }); stderr = $(if ($diagnostics.Count) { [ordered]@{ schemaVersion = 'buk.cli-diagnostics.v1'; failure = 'diagnostics'; diagnostics = $diagnostics } | ConvertTo-Json -Depth 5 -Compress } else { '' }) }
    }
    try {
        $script:HarnessFixture = $true; $script:RepositoryRoot = $grantRoot
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($relative in @('lib/Std.A/buk.toml', 'lib/Std.A/other.toml', 'dogfood/my app/buk.toml', 'dogfood/my app/buk.lock')) { $null = Set-FixtureFile $relative '[package]' }
        $null = Invoke-HarnessGit @('add', '--all')
        $null = Set-FixtureFile 'lib/Std.Untracked/buk.toml' '[package]'
        $tracked = New-OrdinalSet (Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached')))
        $lib = Join-Path $grantRoot 'lib/Std.A/buk.toml'
        $app = Join-Path $grantRoot 'dogfood/my app/buk.toml'
        $spell = { param($path) if ($path -match '\s') { '"' + $path + '"' } else { $path } }
        foreach ($case in @(
            @("bukc authority grant $(& $spell $lib) Buk.Std.A Buk.Std.Kernel", "authority grant $([IO.Path]::GetFullPath($lib)) Buk.Std.A Buk.Std.Kernel"),
            @("bukc authority grant --target x86_64-unknown-linux-gnu $(& $spell $lib) Buk.Std.A", "authority grant --target x86_64-unknown-linux-gnu $([IO.Path]::GetFullPath($lib)) Buk.Std.A"),
            @("bukc authority grant `"$app`" App", "authority grant $([IO.Path]::GetFullPath($app)) App")
        )) {
            if ((@(ConvertTo-GrantArguments $case[0] $tracked) -join ' ') -cne $case[1]) { throw "grant command was not admitted exactly: $($case[0])" }
        }
        $outside = Join-Path (Split-Path -Parent $grantRoot) 'buk.toml'
        foreach ($case in @(
            @('non-grant verb', "bukc authority revoke $(& $spell $lib) Buk.Std.A", 'exact'),
            @('other command', "bukc build $(& $spell $lib) --out x", 'exact'),
            @('doubled space', "bukc  authority grant $(& $spell $lib) Buk.Std.A", 'exact'),
            @('unquoted spaced manifest', "bukc authority grant $app App", 'tracked buk.toml'),
            @('untracked manifest', "bukc authority grant $(& $spell (Join-Path $grantRoot 'lib/Std.Untracked/buk.toml')) Buk.Std.U", 'tracked buk.toml'),
            @('outside manifest', "bukc authority grant $(& $spell $outside) Buk.Std.A", 'tracked buk.toml'),
            @('non-manifest file', "bukc authority grant $(& $spell (Join-Path $grantRoot 'lib/Std.A/other.toml')) Buk.Std.A", 'tracked buk.toml'),
            @('shell text', "bukc authority grant $(& $spell $lib) Buk.Std.A;calc", 'malformed package'),
            @('chained command', "bukc authority grant $(& $spell $lib) Buk.Std.A && calc", 'malformed package'),
            @('no packages', "bukc authority grant $(& $spell $lib)", 'exact'),
            @('malformed target', "bukc authority grant --target `"x y`" $(& $spell $lib) Buk.Std.A", 'malformed target'),
            @('option as target', "bukc authority grant --target --help $(& $spell $lib) Buk.Std.A", 'malformed target'),
            @('case-variant verb', "bukc Authority grant $(& $spell $lib) Buk.Std.A", 'exact'),
            @('case-variant manifest', "bukc authority grant $(& $spell (Join-Path $grantRoot 'lib/std.a/buk.toml')) Buk.Std.A", 'tracked buk.toml')
        )) { Assert-HarnessRejects "grant $($case[0])" $case[2] { ConvertTo-GrantArguments $case[1] $tracked } }

        $needed = "package 'Buk.Std.A' requires a resolved-authority grant for this build graph; run: bukc authority grant $(& $spell $lib) Buk.Std.A"
        foreach ($case in @(
            @{ name = 'compliant'; script = @(@{ compliant = $true }); passes = 0; grants = 0; prepares = 1 },
            @{ name = 'two passes'; script = @(@{ compliant = $false; failures = @($needed) }, @{ compliant = $false; failures = @($needed.Replace('Buk.Std.A', 'Buk.Std.B')) }, @{ compliant = $true }); passes = 2; grants = 2; prepares = 1 },
            @{ name = 'one pass'; script = @(@{ compliant = $false; failures = @($needed, $needed) }, @{ compliant = $true }); passes = 1; grants = 1; prepares = 1 },
            @{ name = 'failing prepare'; script = @(@{ compliant = $true }); prepareFails = $true; expected = 'preparing Std failed: bukc prepare failed with exit 1'; grants = 0; prepares = 1 },
            @{ name = 'never compliant'; script = @(1..4 | ForEach-Object { @{ compliant = $false; failures = @($needed) } }); expected = 'still names grants after 3 passes'; grants = 3 },
            @{ name = 'no grant named'; script = @(@{ compliant = $false; failures = @('a numeric literal violation') }); expected = 'names no grant'; grants = 0 },
            @{ name = 'refused command'; script = @(@{ compliant = $false; failures = @("x; run: bukc authority grant $(& $spell $outside) Buk.Std.A") }); expected = 'tracked buk.toml'; grants = 0 },
            @{ name = 'failing grant'; script = @(@{ compliant = $false; failures = @($needed.Replace('Buk.Std.A', 'Buk.Std.Fail')) }); expected = 'Buk.Std.Fail failed: fixture grant failure'; grants = 1 },
            @{ name = 'no numeric-policy report'; script = @(@{ report = '' }); expected = 'wrote no report (exit 1)'; grants = 0 },
            @{ name = 'malformed numeric-policy report'; script = @(@{ report = '{"compliant": tr' }); expected = 'Malformed JSON'; grants = 0 },
            @{ name = 'compliant report with a failing exit'; script = @(@{ compliant = $true; exitCode = 1 }); expected = 'compliant report with a failing exit 1'; grants = 0 }
        )) {
            $grantLog.Clear(); $grantScript.Clear(); $prepareLog.Clear(); $prepareFails = [bool] $case.prepareFails
            foreach ($entry in $case.script) { $grantScript.Enqueue([pscustomobject]$entry) }
            if ($case.expected) { Assert-HarnessRejects "grants $($case.name)" $case.expected { Invoke-Grants } }
            elseif ((Invoke-Grants) -ne $case.passes) { throw "grants $($case.name) took the wrong number of passes" }
            if ($grantLog.Count -ne $case.grants -or $grantScript.Count) { throw "grants $($case.name) issued $($grantLog.Count) grant(s) with $($grantScript.Count) unused compiler result(s)" }
            # Only a passing lib route prepares, once, over exactly the tracked lib manifests.
            $expectedPrepare = "prepare $([IO.Path]::GetFullPath($lib))"
            if ($prepareLog.Count -ne [int] $case.prepares -or ($prepareLog.Count -and $prepareLog[0] -cne $expectedPrepare)) { throw "grants $($case.name) prepared $($prepareLog.Count) time(s): $($prepareLog -join '; ')" }
        }

        # -Manifest: PASS only for a build that succeeds; everything else fails naming
        # the first underlying diagnostic or the output, whatever the exit code.
        $manifest = 'dogfood/my app/buk.toml'
        $appGrant = "package 'App' requires a resolved-authority grant for this build graph; run: bukc authority grant `"$app`" App"
        $unknownType = "unknown type 'ConsoleError'"
        $document = { param($body) '{"schemaVersion":"buk.cli-diagnostics.v1",' + $body + '}' }
        foreach ($case in @(
            @{ name = 'clean build'; script = @(@{ diagnostics = @() }); passes = 0; grants = 0 },
            @{ name = 'one grant pass'; script = @(@{ diagnostics = @(, @('PRJ032', $appGrant)) }, @{ diagnostics = @() }); passes = 1; grants = 1 },
            @{ name = 'repro diagnostic'; script = @(@{ diagnostics = @(, @('SEM010', $unknownType, 'src/main.buk')) }); expected = "1 diagnostic(s) that no grant resolves, first: SEM010 src/main.buk:3:7 $unknownType"; grants = 0 },
            @{ name = 'repro diagnostic under exit 0'; script = @(@{ exitCode = 0; stderr = (& $document '"failure":"diagnostics","diagnostics":[{"id":"SEM010","path":"src/main.buk","line":3,"column":7,"message":"unknown type"}]') }); expected = 'exited 0 with diagnostics, first: SEM010 src/main.buk:3:7 unknown type'; grants = 0 },
            @{ name = 'grant plus another diagnostic'; script = @(@{ diagnostics = @(@('PRJ032', $appGrant), @('SEM010', $unknownType, 'src/main.buk')) }); expected = "issued 1 grant(s) for $manifest, but 1 diagnostic(s) that no grant resolves, first: SEM010 src/main.buk:3:7"; grants = 1 },
            @{ name = 'PRJ032 without a command'; script = @(@{ diagnostics = @(, @('PRJ032', "package 'App' requires a resolved-authority grant")) }); expected = 'PRJ032 names no grant command'; grants = 0 },
            @{ name = 'not JSON'; script = @(@{ exitCode = 1; stderr = 'error: something broke' }); expected = 'not a diagnostics document: error: something broke'; grants = 0 },
            @{ name = 'truncated JSON'; script = @(@{ exitCode = 1; stderr = '{"schemaVersion":"buk.cli-diagnostics.v1","failure":"diagnos' }); expected = 'not a diagnostics document'; grants = 0 },
            @{ name = 'JSON array'; script = @(@{ exitCode = 1; stderr = '[{"id":"SEM010","message":"x"}]' }); expected = 'not a diagnostics document'; grants = 0 },
            @{ name = 'other schema'; script = @(@{ exitCode = 1; stderr = '{"failure":"diagnostics","diagnostics":[{"id":"SEM010","message":"x"}]}' }); expected = 'unsupported diagnostics document'; grants = 0 },
            @{ name = 'no diagnostics member'; script = @(@{ exitCode = 1; stderr = (& $document '"failure":"diagnostics"') }); expected = 'lists no diagnostic'; grants = 0 },
            @{ name = 'empty diagnostics'; script = @(@{ exitCode = 1; stderr = (& $document '"failure":"diagnostics","diagnostics":[]') }); expected = 'lists no diagnostic'; grants = 0 },
            @{ name = 'stale lock'; script = @(@{ diagnostics = @(, @('PRJ024', 'buk.lock does not match the resolved package graph')) }); expected = 'first: PRJ024 buk.lock does not match the resolved package graph; lock the program first (pwsh ./tools/buk.ps1 locks -Apply'; grants = 0 },
            @{ name = 'null diagnostic'; script = @(@{ exitCode = 1; stderr = (& $document '"failure":"diagnostics","diagnostics":[{"id":"SEM010","message":"x"},null]') }); expected = 'malformed diagnostic'; grants = 0 },
            @{ name = 'diagnostics object instead of a list'; script = @(@{ exitCode = 1; stderr = (& $document '"failure":"diagnostics","diagnostics":{"id":"SEM010","message":"x"}') }); expected = 'lists no diagnostic'; grants = 0 },
            @{ name = 'diagnostic without id'; script = @(@{ exitCode = 1; stderr = (& $document '"failure":"diagnostics","diagnostics":[{"message":"x"}]') }); expected = 'malformed diagnostic'; grants = 0 },
            @{ name = 'infrastructure failure'; script = @(@{ exitCode = 2; stderr = (& $document '"failure":"infrastructure","message":"disk full"') }); expected = 'failed with exit 2 (infrastructure): disk full'; grants = 0 },
            @{ name = 'failure without output'; script = @(@{ exitCode = 5; stderr = '' }); expected = 'failed with exit 5 and wrote no diagnostics document'; grants = 0 },
            @{ name = 'success with stray output'; script = @(@{ exitCode = 0; stderr = 'warning: odd' }); expected = 'exited 0 with output that is not a diagnostics document'; grants = 0 }
        )) {
            $grantLog.Clear(); $grantScript.Clear(); $buildOuts.Clear(); $prepareLog.Clear(); $prepareFails = $false
            foreach ($entry in $case.script) { $grantScript.Enqueue([pscustomobject]$entry) }
            $trackedBefore = Get-TrackedContentDigest (Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached')))
            $statusBefore = Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all', '--', '.', ':(exclude).buk')
            if ($case.expected) { Assert-HarnessRejects "grants -Manifest $($case.name)" $case.expected { Invoke-Grants $manifest } }
            elseif ((Invoke-Grants $manifest) -ne $case.passes) { throw "grants -Manifest $($case.name) took the wrong number of passes" }
            if ($grantLog.Count -ne $case.grants -or $grantScript.Count) { throw "grants -Manifest $($case.name) issued $($grantLog.Count) grant(s) with $($grantScript.Count) unused compiler result(s)" }
            if ($prepareLog.Count) { throw "grants -Manifest $($case.name) prepared Std" }
            if (@($buildOuts | Where-Object { Test-Path -LiteralPath $_ }).Count) { throw "grants -Manifest $($case.name) left its build output behind" }
            # The route is `build --locked` (checked by the stub): no pass, grant or failure writes a tracked file.
            if ((Get-TrackedContentDigest (Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached')))) -cne $trackedBefore -or
                (Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all', '--', '.', ':(exclude).buk')) -cne $statusBefore) { throw "grants -Manifest $($case.name) changed a tracked file (the lock or manifest) or wrote outside .buk/" }
        }
    }
    finally {
        $script:HarnessFixture = $fixture; $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $grantRoot 'buk-harness-grants-*'
    }
}

# Agent definitions: the reviewer and the lane writer pin medium effort, the lane
# writer describes the in-harness flow and foreground reviewers, and no agent,
# skill or session guide names a machine path or a retired coordinator helper.
function Get-AgentDefinitionErrors([string] $Root = $script:RepositoryRoot) {
    $errors = [Collections.Generic.List[string]]::new()
    $frontmatter = { param($text) if ($text -cmatch '\A---\r?\n(?<body>(?:.*\r?\n)*?)---\r?\n') { $Matches.body } else { '' } }
    foreach ($agent in @('buk-reviewer', 'buk-lane-writer')) {
        $path = Join-Path $Root ".claude/agents/$agent.md"
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $errors.Add("missing agent definition .claude/agents/$agent.md"); continue }
        $header = & $frontmatter ([IO.File]::ReadAllText($path))
        if ($header -cnotmatch "(?m)^name: $agent\r?$" -or $header -cnotmatch '(?m)^model: opus\r?$' -or $header -cnotmatch '(?m)^effort: medium\r?$') { $errors.Add("agent $agent must pin name, model: opus and effort: medium") }
    }
    $writer = Join-Path $Root '.claude/agents/buk-lane-writer.md'
    if (Test-Path -LiteralPath $writer -PathType Leaf) {
        $text = [IO.File]::ReadAllText($writer)
        foreach ($required in @('slice-start', 'pwsh ./tools/buk.ps1 grants', 'validate', 'land -Rebase', 'run_in_background: false', 'foreground')) { if (-not $text.Contains($required)) { $errors.Add("buk-lane-writer.md does not describe '$required'") } }
    }
    # Guides are repository files (tracked or unignored), never ignored trees such
    # as .claude/worktrees/<name>, which hold whole checkouts.
    $guides = @('CONTEXT.md', 'AGENTS.md', 'CLAUDE.md') + @(Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', ':(glob,icase).claude/**/*.md', ':(glob,icase).agents/**/*.md') -Root $Root))
    foreach ($relative in $guides) {
        $path = Join-Path $Root $relative
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($path), '(?i)\b[a-z]:[\\/][^\s`]+|/Users/[^\s`]+|s3-lock\.ps1|grant-std\.ps1')) { $errors.Add("$relative names a machine path or retired helper: $($match.Value)") }
    }
    return $errors
}

# The live repository check runs in truth (Get-RepositoryTruthErrors); these are
# its fixtures, in a Git repository so that an ignored Claude Code worktree under
# .claude/worktrees/ (a whole checkout naming machine paths) is never read while an
# unignored guide there is, and truth itself reports a guide violation.
function Test-AgentDefinitions {
    $fixture = $script:HarnessFixture
    # Fixture Git runs without the user's global or system configuration.
    $script:HarnessFixture = $true
    $root = New-GeneratedDirectory 'buk-harness-agents-'
    $prepare = {
        Remove-GeneratedDirectory $root 'buk-harness-agents-*'
        New-Item -ItemType Directory -Path $root | Out-Null
        $null = Invoke-HarnessGit @('init', '--quiet') -Root $root
        foreach ($relative in @('.claude/agents/buk-reviewer.md', '.claude/agents/buk-lane-writer.md', '.claude/skills/buk-slice/SKILL.md', 'CONTEXT.md')) {
            $destination = Join-Path $root $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
            [IO.File]::WriteAllText($destination, [IO.File]::ReadAllText((Join-Path $script:RepositoryRoot $relative)).Replace("`r`n", "`n"))
        }
        [IO.File]::WriteAllText((Join-Path $root '.gitignore'), ".claude/worktrees/`n")
        # The guides are tracked, as in the repository; case files add untracked ones.
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'), @('core.autocrlf', 'false'))) { $null = Invoke-HarnessGit (@('config') + $setting) -Root $root }
        $null = Invoke-HarnessGit @('add', '--all') -Root $root
        $null = Invoke-HarnessGit @('commit', '--quiet', '-m', 'Agent fixture') -Root $root
        $ignored = Join-Path $root '.claude/worktrees/other/development/agent-workflow.md'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $ignored) | Out-Null
        [IO.File]::WriteAllText($ignored, "Run pwsh C:\Users\someone\coord\s3-lock.ps1 in F:\Buk.`n")
        if (@(Get-AgentDefinitionErrors $root).Count) { throw "an unmodified agent fixture was rejected: $(@(Get-AgentDefinitionErrors $root) -join '; ')" }
    }
    try {
        foreach ($case in @(
            @('.claude/agents/buk-reviewer.md', { param($t) $t.Replace("effort: medium`n", '') }, 'must pin name'),
            @('.claude/agents/buk-lane-writer.md', { param($t) $t.Replace('land -Rebase', 'land') }, "does not describe 'land -Rebase'"),
            @('.claude/agents/buk-lane-writer.md', { param($t) $t.Replace('run_in_background: false', 'run_in_background: true') }, "does not describe 'run_in_background: false'"),
            @('.claude/skills/buk-slice/SKILL.md', { param($t) $t + "`nRun pwsh C:\Users\someone\coord\s3-lock.ps1 acquire.`n" }, 'names a machine path or retired helper'),
            @('.claude/notes/unignored.md', { param($t) "Work in F:/Buk-worktrees/example.`n" }, '.claude/notes/unignored.md names a machine path'),
            @('.claude/notes/upper.MD', { param($t) "Work in F:/Buk-worktrees/example.`n" }, '.claude/notes/upper.MD names a machine path'),
            @('CONTEXT.md', { param($t) $t + "`nWork in F:/Buk-worktrees/example.`n" }, 'names a machine path or retired helper')
        )) {
            & $prepare
            $target = Join-Path $root $case[0]
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            [IO.File]::WriteAllText($target, (& $case[1] $(if (Test-Path -LiteralPath $target) { [IO.File]::ReadAllText($target) } else { '' })))
            if (-not (@(Get-AgentDefinitionErrors $root) -like "*$($case[2])*")) { throw "agent definition check missed: $($case[2]) in $($case[0])" }
        }
        # truth reports a guide violation (the docs profile runs no other gate).
        & $prepare
        $context = Join-Path $root 'CONTEXT.md'
        [IO.File]::WriteAllText($context, [IO.File]::ReadAllText($context) + "`nWork in C:\x.`n")
        if (-not (@(Get-RepositoryTruthErrors $root) -like '*agent definitions: CONTEXT.md names a machine path*')) { throw 'truth does not report an agent-guide violation' }
    }
    finally { $script:HarnessFixture = $fixture; Remove-GeneratedDirectory $root 'buk-harness-agents-*' }
}

# Lock currency over a fixture repository with the compiler stubbed: a stale lock
# names the regeneration command, -Apply regenerates and re-verifies it, a library
# lock and a lock without a manifest are refused, and untracked locks are ignored.
function Test-LockCheck {
    $lockRoot = New-GeneratedDirectory 'buk-harness-locks-'
    $originalRoot = $script:RepositoryRoot; $fixture = $script:HarnessFixture
    $lockLog = [Collections.Generic.List[string]]::new()
    $staleLocks = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $failingManifest = ''; $crashManifest = ''
    function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild, [switch] $AllowFailure) {
        $relative = Get-RelativePath $Arguments[-1]
        $lockLog.Add("$($Arguments[0..($Arguments.Count - 2)] -join ' ') $relative")
        [void] $staleLocks.Remove($relative)
    }
    function Invoke-BukCompilerDiagnostics([string[]] $Arguments) {
        $relative = Get-RelativePath $Arguments[-1]
        $lockLog.Add("$($Arguments[0..($Arguments.Count - 2)] -join ' ') $relative")
        if ($relative -ceq $crashManifest) { return [pscustomobject]@{ exitCode = 2; stderr = '' } }
        $id = if ($relative -ceq $failingManifest) { 'PRJ010' } elseif ($staleLocks.Contains($relative)) { 'PRJ024' } else { $null }
        if (-not $id) { return [pscustomobject]@{ exitCode = 0; stderr = '' } }
        return [pscustomobject]@{ exitCode = 1; stderr = ([ordered]@{ schemaVersion = 'buk.cli-diagnostics.v1'; failure = 'diagnostics'; diagnostics = @([ordered]@{ id = $id; message = $(if ($id -ceq 'PRJ010') { 'manifest problem' } else { 'stale' }) }) } | ConvertTo-Json -Depth 5 -Compress) }
    }
    try {
        $script:HarnessFixture = $true; $script:RepositoryRoot = $lockRoot
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($relative in @('dogfood/App/buk.toml', 'dogfood/App/buk.lock', 'tests/fixtures/f/buk.toml', 'tests/fixtures/f/buk.lock')) { $null = Set-FixtureFile $relative 'x' }
        $null = Invoke-HarnessGit @('add', '--all')
        $null = Set-FixtureFile 'dogfood/Untracked/buk.lock' 'x'
        Invoke-LockCheck
        if (($lockLog -join ',') -cne 'resolve --locked dogfood/App/buk.toml,resolve --locked tests/fixtures/f/buk.toml') { throw "lock check verified the wrong manifests: $($lockLog -join ',')" }
        [void] $staleLocks.Add('dogfood/App/buk.toml')
        Assert-HarnessRejects 'stale tracked lock' 'stale tracked locks (regenerate with: pwsh ./tools/buk.ps1 locks -Apply): dogfood/App/buk.lock' { Invoke-LockCheck }
        $lockLog.Clear()
        Invoke-LockCheck -Apply
        if (($lockLog -join ',') -cne 'resolve --locked dogfood/App/buk.toml,resolve dogfood/App/buk.toml,resolve --locked dogfood/App/buk.toml,resolve --locked tests/fixtures/f/buk.toml') { throw "locks -Apply did not regenerate and re-verify: $($lockLog -join ',')" }
        # native-run builds its tracked fixture --locked.
        $nativeArguments = [Collections.Generic.List[string]]::new()
        function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild, [switch] $AllowFailure) { $nativeArguments.AddRange($Arguments); throw 'fixture native build stop' }
        Assert-HarnessRejects 'native-run build' 'fixture native build stop' { Invoke-NativeRun }
        if ($nativeArguments[0] -cne 'build' -or '--locked' -cnotin $nativeArguments -or (Get-RelativePath $nativeArguments[1]) -cne 'tests/fixtures/native-spine/basic/buk.toml') { throw "native-run does not build its tracked fixture --locked: $($nativeArguments -join ' ')" }
        # The concurrent step only verifies, whatever is stale.
        [void] $staleLocks.Add('dogfood/App/buk.toml'); $lockLog.Clear()
        Assert-HarnessRejects 'lock-check step' 'stale tracked locks' { Invoke-Step 'lock-check' '' }
        if (@($lockLog | Where-Object { $_ -cnotlike 'resolve --locked *' }).Count) { throw "the lock-check step wrote a lock: $($lockLog -join ',')" }
        [void] $staleLocks.Remove('dogfood/App/buk.toml')
        # A compiler failure that is not a stale lock is reported as itself.
        $failingManifest = 'tests/fixtures/f/buk.toml'
        Assert-HarnessRejects 'non-lock compiler failure' 'tests/fixtures/f/buk.lock could not be verified: PRJ010 manifest problem' { Invoke-LockCheck }
        # A failure without a diagnostics object keeps its exit code as the reason.
        $failingManifest = 'crash'
        $crashManifest = 'tests/fixtures/f/buk.toml'
        Assert-HarnessRejects 'silent compiler failure' 'tests/fixtures/f/buk.lock could not be verified: bukc resolve --locked tests/fixtures/f/buk.toml failed with exit 2 and wrote no diagnostics document' { Invoke-LockCheck }
        $failingManifest = ''; $crashManifest = ''
        foreach ($case in @(@('lib/Std.X/buk.lock', 'library packages under lib/ commit no lock'), @('dogfood/Orphan/buk.lock', 'has no buk.toml beside it'))) {
            $null = Set-FixtureFile $case[0] 'x'
            $null = Invoke-HarnessGit @('add', '--', $case[0])
            Assert-HarnessRejects "tracked $($case[0])" $case[1] { Invoke-LockCheck }
            $null = Invoke-HarnessGit @('rm', '--quiet', '--cached', '--', $case[0])
        }
    }
    finally {
        $script:HarnessFixture = $fixture; $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $lockRoot 'buk-harness-locks-*'
    }
}

# diff-check covers committed work on any branch: local main ahead of origin and a
# dirty slice branch (both were skipped when only clean slice branches were checked).
function Test-DiffCheckFixture {
    $root = New-GeneratedDirectory 'buk-harness-diffcheck-'
    $remote = New-GeneratedDirectory 'buk-harness-diffremote-'
    $originalRoot = $script:RepositoryRoot; $fixture = $script:HarnessFixture
    try {
        $script:HarnessFixture = $true; $script:RepositoryRoot = $root
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'), @('core.autocrlf', 'false'))) { $null = Invoke-HarnessGit (@('config') + $setting) }
        $null = Set-FixtureFile 'seed.txt' 'seed'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Seed')
        $null = Invoke-HarnessGit @('init', '--bare', $remote) -Root $remote
        $null = Invoke-HarnessGit @('remote', 'add', 'origin', $remote)
        $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')
        $base = Update-OriginMain
        Invoke-DiffCheck
        $null = Set-FixtureFile 'bad.txt' "trailing whitespace   `n"
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Whitespace on main')
        Assert-HarnessRejects 'committed whitespace on local main' "git diff --check $base HEAD failed" { Invoke-DiffCheck *> $null }
        $null = Invoke-HarnessGit @('checkout', '--quiet', '-b', 'slice/dirty', $base)
        $null = Set-FixtureFile 'bad.txt' "trailing whitespace   `n"
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Whitespace on a slice')
        $null = Set-FixtureFile 'untracked.txt' 'clean dirty work'
        Assert-HarnessRejects 'committed whitespace on a dirty slice branch' "git diff --check $base HEAD failed" { Invoke-DiffCheck *> $null }
        # Without origin/main only the uncommitted work is checked (with a warning).
        $null = Invoke-HarnessGit @('checkout', '--quiet', '--force', 'main')
        $null = Invoke-HarnessGit @('remote', 'remove', 'origin')
        Remove-Item -LiteralPath (Join-Path $root 'untracked.txt') -ErrorAction SilentlyContinue
        Invoke-DiffCheck 3> $null
        [IO.File]::AppendAllText((Join-Path $root 'seed.txt'), "   `n")
        Assert-HarnessRejects 'uncommitted whitespace without origin' 'git diff --check failed' { Invoke-DiffCheck *> $null }
    }
    finally {
        $script:HarnessFixture = $fixture; $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $root 'buk-harness-diffcheck-*'
        Remove-GeneratedDirectory $remote 'buk-harness-diffremote-*'
    }
}

# Real child processes: an admitted step returns its passed record; a step not
# admitted for isolation fails in the child and is reported by the parent.
# A real child profile step, started while this process's working directory is
# outside the worktree: the child runs in its root (the one-root rule) and passes.
function Test-ConcurrentProfileStep {
    $elsewhere = New-GeneratedDirectory 'buk-harness-step-cwd-'
    $directory = [Environment]::CurrentDirectory
    try {
        [Environment]::CurrentDirectory = $elsewhere
        try { $handle = Start-ConcurrentProfileStep 'truth' 'stdlib-core' } finally { [Environment]::CurrentDirectory = $directory }
        $record = Complete-ConcurrentProfileStep $handle
        if ($record.step -cne 'truth' -or $record.result -cne 'passed' -or $record.execution -cne 'concurrent-with-tests' -or -not $script:RequireVerifiedBuild) { throw 'concurrent child step record is wrong' }
        $handle = Start-ConcurrentProfileStep 'tests' 'stdlib-core'
        Assert-HarnessRejects 'isolated non-admitted step' 'not admitted for isolated execution' { Complete-ConcurrentProfileStep $handle }
    }
    finally { $script:RequireVerifiedBuild = $false; [Environment]::CurrentDirectory = $directory; Remove-GeneratedDirectory $elsewhere 'buk-harness-step-cwd-*' }
}

# Minimal synthetic compiler tree that satisfies every Test-Architecture rule:
# the nine production projects with documented sources (the parser, loader,
# backend, binding and entry-policy owners among them), a ledger classifying
# them and a copy of the pinned documentation inventory.
function New-ArchitectureFixture {
    $root = New-GeneratedDirectory 'buk-architecture-'
    $banner = "// What this file is:`n// Architecture fixture source.`n// What it does:`n// Declares one value.`n// Why and how:`n// Synthetic input for the architecture self-test.`n"
    $sources = [ordered]@{
        'Buk.Base' = @('Primitives.fs|module Primitives = let value = 0', 'Text.fs|module Text = let value = 0')
        'Buk.SourceSyntax' = @('Parser.fs|module Parser = let parse = 0')
        'Buk.Project' = @('Loader.fs|module Loader = let load = 0')
        'Buk.Semantics' = @('Binding/Binding.fs|module Binding = let bindModule = 0', 'EntryPoint.fs|module EntryPoint = let entry = 0')
        'Buk.Mir' = @('Mir.fs|module Mir = let lower = 0')
        'Buk.Codegen' = @('Abi.fs|module Abi = let plan = 0')
        'Buk.Backend.Llvm' = @('LlvmModule.fs|module Backend = let emit = 0', 'LlvmLowering.fs|module LlvmLowering = let lower = 0')
        'Buk.Compiler' = @('Program.fs|module Program = let main = 0')
        'Buk.Client' = @('ClientRoute.fs|module ClientRoute = let run = 0')
    }
    $groups = [ordered]@{}
    foreach ($project in $sources.Keys) {
        $items = foreach ($entry in $sources[$project]) {
            $include, $code = $entry -split '\|', 2
            $path = "src/$project/$include"
            $absolute = Join-Path $root $path
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $absolute) | Out-Null
            [IO.File]::WriteAllText($absolute, $banner + $code + "`n")
            $group = if ($include -like 'Binding/*') { 'binding' } elseif ($include -ceq 'EntryPoint.fs') { 'entry-policy' } else { $project }
            if (-not $groups.Contains($group)) { $groups[$group] = [ordered]@{ id = $group; ownerIds = @('fixture'); files = [Collections.Generic.List[string]]::new(); uses = @(); stateLifetime = 'none'; constructs = @() } }
            $groups[$group].files.Add($path)
            "<Compile Include=`"$include`" />"
        }
        [IO.File]::WriteAllText((Join-Path $root "src/$project/$project.fsproj"), "<Project Sdk=`"Microsoft.NET.Sdk`"><ItemGroup>$($items -join '')</ItemGroup></Project>")
    }
    $inventory = 'roadmap/compiler-modularization/source-inventory.json'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent (Join-Path $root $inventory)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $script:RepositoryRoot $inventory) -Destination (Join-Path $root $inventory)
    Write-HarnessJson (Join-Path $root 'status/compiler-architecture.json') ([ordered]@{
        owners = @([ordered]@{ id = 'fixture'; state = 'actual'; productionOwner = 'Fixture' })
        implementationGroups = @($groups.Values)
        documentationRatchet = [ordered]@{ baselineCommit = (Read-Json (Join-Path $root $inventory)).baselineCommit; exemptions = @() }
    })
    return $root
}

# Registers a fixture source in its project's compile order and ledger group.
function Add-ArchitectureFixtureSource([string] $Root, [string] $Group, [string] $Path, [string] $Source) {
    $absolute = Join-Path $Root $Path
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $absolute) | Out-Null
    [IO.File]::WriteAllText($absolute, $Source)
    $projectName = $Path.Split('/')[1]
    $projectPath = Join-Path $Root "src/$projectName/$projectName.fsproj"
    [IO.File]::WriteAllText($projectPath, [IO.File]::ReadAllText($projectPath).Replace('</Project>', "<ItemGroup><Compile Include=`"$($Path.Substring("src/$projectName/".Length))`" /></ItemGroup></Project>"))
    Edit-FixtureJson (Join-Path $Root 'status/compiler-architecture.json') { param($ledger) ($ledger.implementationGroups | Where-Object id -EQ $Group).files += $Path }
}

function Assert-ArchitectureRejects([string] $Name, [string] $Expected, [scriptblock] $Mutation, [object[]] $Arguments = @()) {
    $root = New-ArchitectureFixture
    try {
        $previous = Read-Json (Join-Path $root 'status/compiler-architecture.json')
        & $Mutation $root @Arguments
        Assert-HarnessRejects "architecture $Name" $Expected { Test-Architecture -Root $root -PreviousArchitecture $previous }
    }
    finally { Remove-GeneratedDirectory $root 'buk-architecture-*' }
}

# Every architecture rule rejects its violation on the synthetic fixture; a
# documented .fsi/.fs pair with prohibited names only inside comments and
# literals passes; the documentation ratchet refuses edited or restored exemptions.
function Test-ArchitectureSelfTest {
    $ledgerEdit = { param($root, $edit) Edit-FixtureJson (Join-Path $root 'status/compiler-architecture.json') $edit }
    $projectEdit = { param($root, $old, $new) $path = Join-Path $root 'src/Buk.Base/Buk.Base.fsproj'; [IO.File]::WriteAllText($path, [IO.File]::ReadAllText($path).Replace($old, $new)) }
    $cases = [Collections.Generic.List[object]]::new()
    $cases.Add(@('upward reference', 'illegal project direction', { param($r) & $projectEdit $r '</Project>' '<ItemGroup><ProjectReference Include="..\Buk.Compiler\Buk.Compiler.fsproj" /></ItemGroup></Project>' }))
    $cases.Add(@('LLVM package leak', 'LLVMSharp dependency leaked', { param($r) & $projectEdit $r '</Project>' '<ItemGroup><PackageReference Include="LLVMSharp" /></ItemGroup></Project>' }))
    $cases.Add(@('unclassified source', 'unclassified production source', { param($r) [IO.File]::WriteAllText((Join-Path $r 'src/Buk.Base/Unclassified.fs'), 'module Unclassified') }))
    $cases.Add(@('unclassified compile item', 'unclassified compiled source', { param($r) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let value = 0'; & $ledgerEdit $r { param($l) $l.implementationGroups[0].files = @($l.implementationGroups[0].files | Where-Object { $_ -ne 'src/Buk.Base/Fixture.fs' }) } }))
    $cases.Add(@('duplicate group owner', 'duplicate or missing implementation group owner', { param($r) & $ledgerEdit $r { param($l) $l.implementationGroups[1].id = $l.implementationGroups[0].id } }))
    $cases.Add(@('ledger order differs', 'implementation group compile order differs', { param($r) & $ledgerEdit $r { param($l) [array]::Reverse($l.implementationGroups[0].files) } }))
    $cases.Add(@('duplicate file family', 'duplicate implementation file owner', { param($r) & $ledgerEdit $r { param($l) $l.implementationGroups[1].files += $l.implementationGroups[0].files[0] } }))
    $cases.Add(@('upward group permission', 'upward or unknown group permission', { param($r) & $ledgerEdit $r { param($l) $l.implementationGroups[0].uses = @('Buk.Compiler') } }))
    $cases.Add(@('changed baseline hash', 'compiler documentation exemption grew or changed', { param($r) & $ledgerEdit $r { param($l) $l.documentationRatchet.exemptions += [pscustomobject]@{ path = 'src/Buk.Base/Fixture.fs'; sha256 = ('0' * 64) } } }))
    $cases.Add(@('direct native import outside backend', 'LLVM native type leaked', { param($r) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fs' 'module Fixture = [<System.Runtime.InteropServices.DllImport("libLLVM", EntryPoint = "LLVMContextCreate")>] extern nativeint CreateContext()' }))
    $cases.Add(@('native type in interpolation', 'LLVM native type leaked', { param($r) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let description = $"{Unchecked.defaultof<LLVMSharp.Interop.LLVMValueRef>}"' }))
    $cases.Add(@('binder allocates IDs', 'binding assigns numeric semantic ID', { param($r) Add-ArchitectureFixtureSource $r 'binding' 'src/Buk.Semantics/Binding/Fixture.fs' 'module Fixture = let allocate () = TypeId.create 2' }))
    $cases.Add(@('undocumented source', 'compiler source lacks maintainer overview', { param($r) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let value = 0' }))
    $cases.Add(@('missing signature', 'missing compiled source', { param($r) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fsi' 'module Fixture'; Remove-Item -LiteralPath (Join-Path $r 'src/Buk.Base/Fixture.fsi') }))
    $cases.Add(@('signature order', 'signature must immediately precede implementation', { param($r) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fsi' 'module Fixture' }))
    foreach ($shaping in @(@('<Compile Include="Fixture.fsi"', '<Compile Condition="false" Include="Fixture.fsi"'), @('<ItemGroup><Compile Include="Fixture.fsi"', '<ItemGroup Condition="false"><Compile Include="Fixture.fsi"'), @('</Project>', '<ItemGroup><Compile Remove="Fixture.fsi" /></ItemGroup></Project>'))) {
        $cases.Add(@("MSBuild shaping $($shaping[1])", 'production compile items must be unconditional literal Includes', { param($r, $old, $new) Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fsi' 'module Fixture'; Add-ArchitectureFixtureSource $r 'Buk.Base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let value = 0'; & $projectEdit $r $old $new }, @($shaping[0], $shaping[1])))
    }
    $appends = [Collections.Generic.List[object]]::new()
    foreach ($owner in @('Parser', 'Backend', 'Loader')) {
        $appends.Add(@("second $owner", 'exactly one', 'src/Buk.Base/Primitives.fs', "module $owner =`n    let duplicate = true"))
        $appends.Add(@("alternate $owner", 'alternate parser/backend/package owner', 'src/Buk.Base/Primitives.fs', "module Bootstrap$owner =`n    let duplicate = true"))
    }
    $appends.Add(@('LLVM type outside backend', 'LLVM native type leaked', 'src/Buk.Base/Primitives.fs', 'type LeakedHandle = LLVMValueRef'))
    foreach ($route in @("open Microsoft.FSharp.Reflection`nlet reflected = 0", "open FSharp.Reflection`nlet reflected = 0", 'let reflected = FSharpValue.GetUnionFields(Some 1, typeof<int option>)', 'let reflected = FSharpType.IsUnion typeof<int>')) {
        $appends.Add(@("reflection $route", 'reflection in compiler code (NR1)', 'src/Buk.Base/Primitives.fs', $route))
    }
    # NR1 beyond the reflection API (T4.11(f)): reflective formats in plain, verbatim, triple-quoted
    # and interpolated literals, with flags and width; GetType() dispatch; reflective sort keys.
    foreach ($route in @('let shown = sprintf "%A" 1', 'let shown = sprintf "value %+A" 1', 'let shown = $"value %A{1}"', 'let shown = sprintf @"%-8A" 1', ('let shown = sprintf ' + ('"' * 3) + '%0.2A' + ('"' * 3) + ' 1'))) {
        $appends.Add(@("reflective format $route", 'reflective format %A in compiler code (NR1)', 'src/Buk.Base/Primitives.fs', $route))
    }
    # An escaped percent before a real specifier is still reflective (`%` runs count by parity).
    $appends.Add(@('reflective format after an escaped percent', 'reflective format %A in compiler code (NR1)', 'src/Buk.Base/Primitives.fs', 'let shown = sprintf "100%%%A" 1'))
    foreach ($route in @('let shown = sprintf "%O" 1', 'let shown = $"%O{1}"')) {
        $appends.Add(@("object format $route", 'reflective format %O in compiler code (NR1)', 'src/Buk.Base/Primitives.fs', $route))
    }
    $appends.Add(@('GetType dispatch', 'GetType() dispatch in compiler code (NR1)', 'src/Buk.Base/Primitives.fs', 'let kind = (box 1).GetType ()'))
    foreach ($route in @(
            'let sorted = [ 2; 10 ] |> List.sortBy string', 'let unique = [ 2; 10 ] |> Seq.distinctBy string', 'let counts = [ 2; 10 ] |> List.countBy string',
            'let sorted = [ 2; 10 ] |> List.sortBy (fun value -> string value)', "let sorted = [ 2; 10 ] |> List.sortBy (fun value ->`n    (string value).Length)",
            'let sorted = [ 2; 10 ] |> List.sortBy _.ToString()', 'let least = [ 2; 10 ] |> List.minBy (fun value -> value.ToString())',
            'let sorted = [ 2; 10 ] |> List.sortWith (fun left right -> compare (string left) (string right))',
            'let sorted = [ 2; 10 ] |> List.map string |> List.sort', "let unique = [ 2; 10 ]`n    |> List.map string`n    |> List.distinct",
            'let names = [ 2; 10 ] |> Seq.map string |> Set.ofSeq', 'let sorted = [ 2; 10 ] |> List.map (sprintf "%d") |> List.sortDescending')) {
        $appends.Add(@("reflective key $route", 'reflective text as an order or grouping key (NR1)', 'src/Buk.Base/Primitives.fs', $route))
    }
    foreach ($owner in @('BodyBindingServices', 'MirCore')) {
        $appends.Add(@("displaced $owner reference", 'displaced compiler owner reference', 'src/Buk.Base/Primitives.fs', "let displacedOwner = $owner.value"))
        $cases.Add(@("displaced $owner path", 'displaced compiler owner path', { param($r, $name) Add-ArchitectureFixtureSource $r 'Buk.Base' "src/Buk.Base/$name.fs" 'module Fixture = let value = 0' }, @($owner)))
    }
    foreach ($route in @('let recovered = Buk.Semantics.Ffi.scalarLayout target scalar', 'let recovered = Ffi . scalarLayout target scalar', "open Buk.Semantics.Ffi`nlet recovered = scalarLayout target scalar", "open Ffi`nlet recovered = scalarLayout target scalar", 'let recovered = $"{Ffi.scalarLayout target scalar}"')) {
        $appends.Add(@("backend scalar route $route", 'backend semantic scalar recovery', 'src/Buk.Backend.Llvm/LlvmLowering.fs', $route))
    }
    foreach ($helper in @('structuredOutcomeShape', 'structuredScopeShape', 'structuredChildShape', 'structuredScopeShapeFor')) {
        $appends.Add(@("backend $helper", 'displaced backend structured shape helper', 'src/Buk.Backend.Llvm/LlvmLowering.fs', "let recovered = $helper unit value"))
    }
    foreach ($owner in @('LlvmModule', 'LlvmLowering')) {
        foreach ($annotation in @('CodegenUnit', 'Buk.Codegen.CodegenUnit')) { $appends.Add(@("$owner raw $annotation", 'raw CodegenUnit annotation at admitted LLVM boundary', "src/Buk.Backend.Llvm/$owner.fs", "let rawBoundary (unit: $annotation) = unit")) }
        foreach ($route in @('let readmit unit = Abi.admit unit', "open Buk.Codegen.Abi`nlet readmit unit = admit unit")) { $appends.Add(@("$owner readmission $route", 'raw admission inside admitted LLVM boundary', "src/Buk.Backend.Llvm/$owner.fs", $route)) }
    }
    # Case data travels as explicit arguments: GetNewClosure would bind the blocks to a
    # dynamic module that cannot see this script's functions.
    foreach ($append in $appends) { $cases.Add(@($append[0], $append[1], { param($r, $path, $text) Add-Content -LiteralPath (Join-Path $r $path) -Value $text }, @($append[2], $append[3]))) }
    foreach ($case in $cases) { Assert-ArchitectureRejects $case[0] $case[1] $case[2] @($case | Select-Object -Skip 3 | ForEach-Object { $_ }) }

    $root = New-ArchitectureFixture
    try {
        $banner = "// What this file is:`n// Fixture's finite public value contract.`n// What it does:`n// Exposes an integer value for the architecture fixture.`n// Why and how:`n// The signature precedes its sole implementation; no mutable state escapes.`n"
        Add-ArchitectureFixtureSource $root 'Buk.Base' 'src/Buk.Base/Fixture.fsi' ($banner + "module Fixture`nval value: int")
        Add-ArchitectureFixtureSource $root 'Buk.Base' 'src/Buk.Base/Fixture.fs' ($banner + "module Fixture`nlet value = 0")
        # Prohibited spellings inside comments and literals, and longer identifiers, are not code.
        Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Fixture.fs') -Value @'
// LLVMSharp and LLVMValueRef stay in the backend.
// FSharpValue, FSharpType and Microsoft.FSharp.Reflection are banned (NR1).
let reflectionNote = "FSharp.Reflection is not code here"
(* LLVMSharp (* nested LLVMValueRef *) is not imported here. *)
let description = "LLVMValueRef // is a name"
let verbatim = @"LLVMSharp ""quoted"" (* text *)"
let multiline = """LLVMValueRef
still text"""
let importExample = """DllImport("libLLVM")"""
let quote = '"'
let interpolatedLiteral = $"LLVMSharp {{LLVMValueRef}} {1}"
let interpolatedString = $"{"LLVMSharp"}"
// sprintf "%A" and "%O" in a comment, an escaped percent and other specifiers are not reflective.
let escapedPercent = sprintf "100%%A %d %s" 1 "x"
let plainType = typeof<int>.Name
let sortedText = [ "b"; "a" ] |> List.sortBy id
let keyedText = [ 2; 10 ] |> List.sortBy (fun value -> value + 1) |> List.map string |> String.concat ","
let lengths = [ "b"; "a" ] |> List.map String.length |> List.sort
let doubleEscape = sprintf "100%%%%A %d" 1
let annotated = [ "b"; "a" ] |> List.sortWith (fun (left: string) (right: string) -> compare left right)
'@
        Add-Content -LiteralPath (Join-Path $root 'src/Buk.Backend.Llvm/LlvmLowering.fs') -Value @'
// BodyBindingServices MirCore Ffi.scalarLayout structuredScopeShape : CodegenUnit Abi.admit
(* MirCore (* Ffi.scalarLayout *) structuredChildShape *)
let finalBoundaryExample = "BodyBindingServices Ffi.scalarLayout structuredOutcomeShape : CodegenUnit Abi.admit"
let finalBoundaryVerbatim = @"open Ffi scalarLayout structuredScopeShapeFor"
let finalBoundaryInterpolation = $"MirCore structuredScopeShape {{Ffi.scalarLayout}} {1}"
let structuredScopeShapeDescription = "a distinct identifier is not a displaced helper"
'@
        $ledger = Read-Json (Join-Path $root 'status/compiler-architecture.json')
        Test-Architecture -Root $root -PreviousArchitecture $ledger
        # NR1-REPLAY1 admits only the exact store-rewrite owner, including runtime-type dispatch.
        $replaySource = $banner + "module ValueRewrite`nopen Microsoft.FSharp.Reflection`nlet runtimeType (value: obj) = value.GetType()`n"
        Add-ArchitectureFixtureSource $root 'binding' 'src/Buk.Semantics/ValueRewrite.fs' $replaySource
        $ledger = Read-Json (Join-Path $root 'status/compiler-architecture.json')
        Test-Architecture -Root $root -PreviousArchitecture $ledger
        Add-ArchitectureFixtureSource $root 'binding' 'src/Buk.Semantics/NeighborRewrite.fs' $replaySource
        $ledger = Read-Json (Join-Path $root 'status/compiler-architecture.json')
        Assert-HarnessRejects 'NR1-REPLAY1 neighboring source' 'reflection in compiler code (NR1)' { Test-Architecture -Root $root -PreviousArchitecture $ledger }
        $neighborPath = Join-Path $root 'src/Buk.Semantics/NeighborRewrite.fs'
        [IO.File]::WriteAllText($neighborPath, $banner + "module NeighborRewrite`nlet runtimeType (value: obj) = value.GetType()`n")
        Assert-HarnessRejects 'NR1-REPLAY1 neighboring GetType' 'GetType() dispatch in compiler code (NR1)' { Test-Architecture -Root $root -PreviousArchitecture $ledger }
        [IO.File]::WriteAllText($neighborPath, $banner + "module NeighborRewrite`nlet value = 0`n")
        $replayPath = Join-Path $root 'src/Buk.Semantics/ValueRewrite.fs'
        Add-Content -LiteralPath $replayPath -Value 'let shown = sprintf "%A" 1'
        Assert-HarnessRejects 'NR1-REPLAY1 format remains refused' 'reflective format %A in compiler code (NR1)' { Test-Architecture -Root $root -PreviousArchitecture $ledger }
        [IO.File]::WriteAllText($replayPath, $replaySource)
        Add-Content -LiteralPath $replayPath -Value 'let ordered = [1; 2] |> List.sortBy string'
        Assert-HarnessRejects 'NR1-REPLAY1 text keys remain refused' 'reflective text as an order or grouping key (NR1)' { Test-Architecture -Root $root -PreviousArchitecture $ledger }
        [IO.File]::WriteAllText($replayPath, $replaySource)
        # The NR1 format debt is exact: a listed use passes, a stale count and an unknown path fail.
        Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Fixture.fs') -Value 'let listed = sprintf "%A" 1'
        Test-Architecture -Root $root -PreviousArchitecture $ledger -FormatDebt @{ 'src/Buk.Base/Fixture.fs' = 1 }
        Assert-HarnessRejects 'architecture NR1 unlisted format' 'reflective format %A in compiler code (NR1)' { Test-Architecture -Root $root -PreviousArchitecture $ledger }
        Assert-HarnessRejects 'architecture NR1 stale format debt' 'NR1 format allowlist is stale' { Test-Architecture -Root $root -PreviousArchitecture $ledger -FormatDebt @{ 'src/Buk.Base/Fixture.fs' = 2 } }
        Assert-HarnessRejects 'architecture NR1 unknown format debt' 'NR1 format allowlist names a source that is not compiled' { Test-Architecture -Root $root -PreviousArchitecture $ledger -FormatDebt @{ 'src/Buk.Base/Fixture.fs' = 1; 'src/Buk.Base/Missing.fs' = 1 } }
        # The NR1 reflective text rows are named: a present fragment passes, a removed one and an
        # unknown path fail.
        Test-Architecture -Root $root -PreviousArchitecture $ledger -FormatDebt @{ 'src/Buk.Base/Fixture.fs' = 1 } -TextDebt @{ 'src/Buk.Base/Fixture.fs' = @('let value = 0') }
        Assert-HarnessRejects 'architecture NR1 stale text debt' 'NR1 reflective text allowlist is stale' { Test-Architecture -Root $root -PreviousArchitecture $ledger -FormatDebt @{ 'src/Buk.Base/Fixture.fs' = 1 } -TextDebt @{ 'src/Buk.Base/Fixture.fs' = @('lazy (string removed)') } }
        Assert-HarnessRejects 'architecture NR1 unknown text debt' 'NR1 reflective text allowlist names a source that is not compiled' { Test-Architecture -Root $root -PreviousArchitecture $ledger -FormatDebt @{ 'src/Buk.Base/Fixture.fs' = 1 } -TextDebt @{ 'src/Buk.Base/Missing.fs' = @('x') } }
        # The ratchet independently of the live exemption count: an edited exempt
        # source and a restored exemption are refused; a documented source passes.
        $inventory = Read-Json (Join-Path $root 'roadmap/compiler-modularization/source-inventory.json')
        $original = $inventory.files[0]
        $compiled = [Collections.Generic.List[string]]::new()
        $compiled.Add($original.path)
        $exempt = [pscustomobject]@{ documentationRatchet = [pscustomobject]@{ baselineCommit = $inventory.baselineCommit; exemptions = @($original) } }
        $empty = [pscustomobject]@{ documentationRatchet = [pscustomobject]@{ baselineCommit = $inventory.baselineCommit; exemptions = @() } }
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent (Join-Path $root $original.path)) | Out-Null
        [IO.File]::WriteAllText((Join-Path $root $original.path), 'module Fixture = let changed = 0')
        Assert-HarnessRejects 'ratchet edited exempt source' 'edited compiler source requires documentation' { Test-CompilerDocumentation $root $compiled $exempt $exempt }
        Assert-HarnessRejects 'ratchet restored exemption' 'compiler documentation exemption grew or changed' { Test-CompilerDocumentation $root $compiled $exempt $empty }
        [IO.File]::WriteAllText((Join-Path $root $original.path), $banner + "module Fixture`nlet value = 0")
        Test-CompilerDocumentation $root $compiled $empty $empty
    }
    finally { Remove-GeneratedDirectory $root 'buk-architecture-*' }
    Write-Host "PASS architecture-self-test ($($cases.Count) rejection cases)"
}

# The one-root rule end to end, with the real harness files in a fixture clone:
# a main checkout M with a worktree W nested inside it and a sibling worktree V
# at the same commit. A harness runs only from inside its own worktree (Git
# decides, so the nested W is not part of M); the hand-off helper starts another
# worktree's harness from inside that worktree.
function Test-InvocationRoot {
    $clone = New-GeneratedDirectory 'buk-harness-roots-'
    $fixture = $script:HarnessFixture
    try {
        $script:HarnessFixture = $true
        $main = Join-Path $clone 'M'
        New-Item -ItemType Directory -Path (Join-Path $main 'tools') | Out-Null
        foreach ($name in @('buk.ps1', 'harness-state.ps1', 'harness-train.ps1')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $main "tools/$name") }
        [IO.File]::WriteAllText((Join-Path $main '.gitignore'), ".claude/`n")
        $null = Invoke-HarnessGit @('init', '--initial-branch=main') -Root $main
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'), @('core.autocrlf', 'false'))) { $null = Invoke-HarnessGit (@('config') + $setting) -Root $main }
        $null = Invoke-HarnessGit @('add', '--all') -Root $main
        $null = Invoke-HarnessGit @('commit', '-m', 'Root fixture') -Root $main
        $nested = Join-Path $main '.claude/worktrees/W'
        $sibling = Join-Path $clone 'V'
        $null = Invoke-HarnessGit @('worktree', 'add', '--detach', $nested, 'HEAD') -Root $main
        $null = Invoke-HarnessGit @('worktree', 'add', '--detach', $sibling, 'HEAD') -Root $main
        $outside = New-Item -ItemType Directory -Path (Join-Path $clone 'outside')
        New-Item -ItemType Directory -Path (Join-Path $nested 'tools/sub') | Out-Null
        $run = {
            param([string] $Directory, [string] $Worktree)
            $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
            $start.UseShellExecute = $false; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true; $start.WorkingDirectory = $Directory
            foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', (Join-Path $Worktree 'tools/buk.ps1'), 'help')) { $start.ArgumentList.Add($argument) }
            $process = [Diagnostics.Process]::Start($start)
            try { $out = $process.StandardOutput.ReadToEndAsync(); $err = $process.StandardError.ReadToEnd(); $process.WaitForExit(); return [pscustomobject]@{ exitCode = $process.ExitCode; stdout = $out.GetAwaiter().GetResult(); stderr = $err } }
            finally { $process.Dispose() }
        }
        foreach ($case in @(
            @{ name = 'own worktree'; directory = $nested; worktree = $nested },
            @{ name = 'own worktree subdirectory'; directory = (Join-Path $nested 'tools/sub'); worktree = $nested },
            @{ name = 'main checkout'; directory = $main; worktree = $main },
            @{ name = 'sibling harness from W'; directory = $nested; worktree = $sibling; refused = "is in the worktree $nested" },
            @{ name = 'enclosing checkout harness from nested W'; directory = $nested; worktree = $main; refused = "is in the worktree $nested" },
            @{ name = 'nested harness from M'; directory = $main; worktree = $nested; refused = "is in the worktree $main" },
            @{ name = 'harness from outside any worktree'; directory = $outside.FullName; worktree = $sibling; refused = 'is in no Git worktree' }
        )) {
            $result = & $run $case.directory $case.worktree
            if ($case.refused) {
                if ($result.exitCode -ne 1 -or $result.stderr -notlike "*this is the harness of the worktree $($case.worktree), but the current directory*$($case.refused)*" -or $result.stdout -like '*Buk repository harness*') { throw "one-root rule did not refuse the $($case.name): exit $($result.exitCode) $($result.stderr)" }
            }
            elseif ($result.exitCode -ne 0 -or $result.stdout -notlike '*Buk repository harness*') { throw "one-root rule refused the $($case.name): exit $($result.exitCode) $($result.stderr)" }
        }
        # A harness copy in a plain directory inside a worktree is not a root of its own.
        $copy = Join-Path $main '.claude/copy'
        New-Item -ItemType Directory -Path (Join-Path $copy 'tools') | Out-Null
        foreach ($name in @('buk.ps1', 'harness-state.ps1', 'harness-train.ps1')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $copy "tools/$name") }
        foreach ($directory in @($main, $copy)) {
            $result = & $run $directory $copy
            if ($result.exitCode -ne 1 -or $result.stderr -notlike "*this harness lives in $copy, which is not the top level of a Git worktree*" -or $result.stdout -like '*Buk repository harness*') { throw "one-root rule admitted a harness copy inside a worktree (from $directory): exit $($result.exitCode) $($result.stderr)" }
        }
        Push-Location -LiteralPath $nested
        try { if ((Invoke-HarnessProcess $sibling @('help')) -ne 0) { throw 'the hand-off helper did not run the sibling harness from inside its worktree' } }
        finally { Pop-Location }
    }
    finally {
        $script:HarnessFixture = $fixture
        Remove-GeneratedDirectory $clone 'buk-harness-roots-*'
    }
}

function Test-UserCompilerReferenceCatalogs {
    $base = [pscustomobject]@{ path = 'src/Base/Base.fsproj'; assembly = 'Base'; references = @(); api = 'base' }
    $semantics = [pscustomobject]@{ path = 'src/Semantics/Semantics.fsproj'; assembly = 'Semantics'; references = @($base.path); api = 'semantics' }
    $compiler = [pscustomobject]@{ path = 'src/Compiler/Compiler.fsproj'; assembly = 'Compiler'; references = @($base.path, $semantics.path); api = 'compiler' }
    $unrelated = [pscustomobject]@{ path = 'src/Other/Other.fsproj'; assembly = 'Other'; references = @(); api = 'other' }
    $projects = @($base, $semantics, $compiler, $unrelated)
    $images = @($projects | ForEach-Object { @{ name = $_.assembly + '.dll'; sha256 = $_.api + '-il' } })
    function Get-ProjectReferenceIdentity($Project) { return $Project.api }
    $before = Get-UserCompilerReferenceCatalogs $projects $images
    $semantics.api = 'changed semantics'
    $changed = Get-UserCompilerReferenceCatalogs $projects $images
    if ($before['Compiler.dll'] -ceq $changed['Compiler.dll'] -or
        @('Base.dll', 'Semantics.dll', 'Other.dll' | Where-Object { $before[$_] -cne $changed[$_] }).Count) { throw 'reference catalog does not isolate the outgoing dependency closure' }
    $compiler.api = 'changed compiler'
    if ((Get-JsonIdentity (Get-UserCompilerReferenceCatalogs $projects $images)) -cne (Get-JsonIdentity $changed)) { throw 'a root own-reference edit invalidated unrelated images' }
    $images[1].sha256 = 'private-semantics-implementation'
    $private = Get-UserCompilerReferenceCatalogs $projects $images
    if ($private['Compiler.dll'] -ceq $changed['Compiler.dll'] -or $private['Other.dll'] -cne $changed['Other.dll']) { throw 'an unchanged public reference lost a private implementation change' }
    $base.api = 'changed base'
    $ancestor = Get-UserCompilerReferenceCatalogs $projects $images
    if ($ancestor['Semantics.dll'] -ceq $changed['Semantics.dll'] -or $ancestor['Compiler.dll'] -ceq $changed['Compiler.dll'] -or $ancestor['Other.dll'] -cne $changed['Other.dll']) { throw 'transitive reference catalog change was lost' }
    $base.api = $null
    Assert-HarnessRejects 'missing R2R reference catalog' 'missing user compiler reference image' { Get-UserCompilerReferenceCatalogs $projects $images }
    Write-Host 'PASS user compiler reference catalogs: transitive/diamond closure, unrelated cutoff, own-ref cutoff and missing-image refusal'
}

# The R2R publish guard (tools/compiler-r2r.targets) fails closed unless the SDK resolved
# exactly the pinned BukRuntimePackVersion for both the crossgen and the runtime pack. A
# fixture project imports the live targets with fake resolved pack items and runs only the
# guard's hook target.
function Test-CompilerR2RPackGuard {
    $root = New-GeneratedDirectory 'buk-harness-r2r-guard-'
    try {
        $targets = [Security.SecurityElement]::Escape((Join-Path $script:RepositoryRoot 'tools/compiler-r2r.targets'))
        $project = Join-Path $root 'guard.proj'
        [IO.File]::WriteAllText($project, @"
<Project>
  <PropertyGroup>
    <PublishReadyToRunComposite>false</PublishReadyToRunComposite>
    <PublishReadyToRunUseCrossgen2>true</PublishReadyToRunUseCrossgen2>
    <Crossgen2TasksOverriden>false</Crossgen2TasksOverriden>
    <PublishReadyToRunUseRuntimePackOptimizationData>false</PublishReadyToRunUseRuntimePackOptimizationData>
    <BukR2RCompiledList>`$(MSBuildThisFileDirectory)compiled.txt</BukR2RCompiledList>
  </PropertyGroup>
  <ItemGroup>
    <ResolvedCrossgen2Pack Include="Microsoft.NETCore.App.Crossgen2.fixture" NuGetPackageVersion="`$(FixtureCrossgen)" Condition="'`$(FixtureCrossgen)' != ''" />
    <ResolvedRuntimePack Include="Microsoft.NETCore.App.Runtime.fixture" NuGetPackageVersion="`$(FixtureRuntime)" Condition="'`$(FixtureRuntime)' != ''" />
  </ItemGroup>
  <Import Project="$targets" />
  <Target Name="_CreateR2RImages" />
</Project>
"@)
        $pin = '1.2.3'; $other = '1.2.4'
        foreach ($case in @(
            @('pinned packs', $pin, $pin, $pin, $null),
            @('unpinned crossgen pack', $pin, $other, $pin, 'unpinned crossgen pack'),
            @('unpinned runtime pack', $pin, $pin, $other, 'unpinned runtime pack'),
            @('no resolved packs', $pin, '', '', 'unpinned crossgen pack'),
            @('empty pin', '', $pin, $pin, 'unpinned crossgen pack')
        )) {
            $output = & dotnet msbuild $project -nologo -nodeReuse:false -t:_CreateR2RImages "-p:BukRuntimePackVersion=$($case[1])" "-p:FixtureCrossgen=$($case[2])" "-p:FixtureRuntime=$($case[3])" 2>&1 | Out-String
            $exitCode = $LASTEXITCODE
            if ($null -eq $case[4]) {
                if ($exitCode -ne 0) { throw "R2R pack guard refused $($case[0]): $output" }
            }
            elseif ($exitCode -eq 0 -or $output -notlike "*$($case[4])*") { throw "R2R pack guard case '$($case[0])' expected '$($case[4])', got exit $exitCode`: $output" }
        }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-r2r-guard-*' }
    Write-Host 'PASS R2R pack guard: pinned packs pass; a crossgen or runtime mismatch, no resolved pack or an empty pin fails closed'
}

# The restored runtime-pack check (decision RUNTIME-PATCH1) on fixture assets: the pinned
# graph passes; a wrong download version, a runtime-family library resolved only through the
# libraries section, a missing apphost download (an SDK-installed pack) and an inexact pin fail
# with the project, pack and version named.
function Test-RestoredRuntimePacks {
    $pin = '1.2.3'
    $required = @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.NETCore.App.Runtime.linux-x64', 'Microsoft.NETCore.App.Host.win-x64', 'Microsoft.NETCore.App.Host.linux-x64')
    $graph = {
        $downloads = @(foreach ($pack in $required) { @{ name = $pack; version = "[$pin, $pin]" } })
        @{ 'src/A/A.fsproj' = @{ project = @{ frameworks = @{ 'net10.0' = @{ downloadDependencies = $downloads } } }; libraries = @{ 'FSharp.Core/10.1.301' = @{}; "Microsoft.DotNet.ILCompiler/$pin" = @{} } } }
    }
    $withoutHost = { $a = & $graph; $d = $a['src/A/A.fsproj'].project.frameworks['net10.0']; $d.downloadDependencies = @($d.downloadDependencies | Where-Object { $_.name -cne 'Microsoft.NETCore.App.Host.win-x64' }); $a }
    $root = New-GeneratedDirectory 'buk-harness-runtime-pin-'
    try {
        $packs = Join-Path $root 'packs'
        New-Item -ItemType Directory -Force -Path (Join-Path $packs 'Microsoft.NETCore.App.Host.win-x64/1.2.2') | Out-Null
        $errors = @(Get-RestoredRuntimePackErrors $pin (& $graph) $packs $required)
        if ($errors.Count) { throw "restored runtime-pack check refused the pinned fixture: $($errors -join '; ')" }
        $missing = [IO.Path]::Combine($packs, 'Microsoft.NETCore.App.Host.win-x64', $pin)
        foreach ($case in @(
            @('wrong download version', { $a = & $graph; $a['src/A/A.fsproj'].project.frameworks['net10.0'].downloadDependencies[0].version = '[1.2.2, 1.2.2]'; $a }, 'src/A/A.fsproj downloads Microsoft.NETCore.App.Runtime.win-x64 [1.2.2, 1.2.2], not 1.2.3'),
            @('library-only runtime pack', { $a = & $graph; $a['src/A/A.fsproj'].libraries['Microsoft.NETCore.App.Runtime.win-x64/1.2.2'] = @{}; $a }, 'src/A/A.fsproj resolves Microsoft.NETCore.App.Runtime.win-x64 1.2.2, not 1.2.3'),
            @('library-only ILCompiler', { $a = & $graph; $a['src/A/A.fsproj'].libraries['runtime.win-x64.Microsoft.DotNet.ILCompiler/1.2.2'] = @{}; $a }, 'src/A/A.fsproj resolves runtime.win-x64.Microsoft.DotNet.ILCompiler 1.2.2, not 1.2.3'),
            @('SDK-installed apphost at another version', $withoutHost, "src/A/A.fsproj does not download Microsoft.NETCore.App.Host.win-x64 at 1.2.3, and the SDK installation has no $missing")
        )) {
            $errors = @(Get-RestoredRuntimePackErrors $pin (& $case[1]) $packs $required)
            if (-not @($errors | Where-Object { $_.Contains($case[2]) }).Count) { throw "restored runtime-pack case '$($case[0])' expected '$($case[2])', got: $($errors -join '; ')" }
        }
        # An apphost pack the selected SDK installation holds at exactly the pin is not downloaded.
        New-Item -ItemType Directory -Force -Path $missing | Out-Null
        $errors = @(Get-RestoredRuntimePackErrors $pin (& $withoutHost) $packs $required)
        if ($errors.Count) { throw "restored runtime-pack check refused an SDK-installed apphost at the pin: $($errors -join '; ')" }
        foreach ($value in @('', '10.0', '[10.0.13]')) {
            [IO.File]::WriteAllText((Join-Path $root 'Directory.Build.props'), "<Project><PropertyGroup><BukRuntimePackVersion>$value</BukRuntimePackVersion></PropertyGroup></Project>")
            Assert-HarnessRejects "runtime pin '$value'" 'must pin BukRuntimePackVersion to an exact release' { Get-RuntimePackPin $root }
        }
        # The required packs follow the RuntimeIdentifiers that Directory.Build.props names.
        [IO.File]::WriteAllText((Join-Path $root 'Directory.Build.props'), '<Project><PropertyGroup><RuntimeIdentifiers>win-x64;osx-arm64</RuntimeIdentifiers></PropertyGroup></Project>')
        $derived = @(Get-RequiredRuntimePacks $root) -join ','
        if ($derived -cne 'Microsoft.NETCore.App.Runtime.win-x64,Microsoft.NETCore.App.Host.win-x64,Microsoft.NETCore.App.Runtime.osx-arm64,Microsoft.NETCore.App.Host.osx-arm64') { throw "required runtime packs not derived from RuntimeIdentifiers: $derived" }
        [IO.File]::WriteAllText((Join-Path $root 'Directory.Build.props'), '<Project><PropertyGroup /></Project>')
        Assert-HarnessRejects 'no RuntimeIdentifiers' 'names no RuntimeIdentifiers' { Get-RequiredRuntimePacks $root }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-runtime-pin-*' }
    if ((Get-RuntimePackPin) -notmatch '^\d+\.\d+\.\d+$') { throw 'the live runtime pack pin is not exact' }
    if (@(Get-RequiredRuntimePacks).Count -lt 2) { throw 'the live RuntimeIdentifiers derive no required runtime packs' }
    Test-RestoreAssertsRuntimePacks
    Write-Host 'PASS restored runtime packs: pinned graph and an SDK-installed apphost at the pin pass; wrong download, library-only pack, SDK-installed apphost at another version, inexact pin and missing RuntimeIdentifiers are refused; both restore modes assert'
}

# Both restore modes end in the restored-pack assertion: with dotnet stubbed, a locked and an
# unlocked Invoke-Restore each run tool restore, package restore, then the assertion.
function Test-RestoreAssertsRuntimePacks {
    $seen = [Collections.Generic.List[string]]::new()
    function Invoke-Dotnet([string[]] $Arguments, [string] $Reason) { $seen.Add("$Reason$(if ($Arguments -contains '--locked-mode') { ' locked' })"); return 0 }
    function Assert-RestoredRuntimePacks { $seen.Add('assert') }
    Invoke-Restore
    Invoke-Restore -Locked
    if (($seen -join ',') -cne 'tool restore,package restore,assert,tool restore,package restore locked,assert') { throw "restore did not end in the restored-pack assertion: $($seen -join ',')" }
}

# The self-contained image check (decision RUNTIME-PATCH1) on fixture images: the pinned
# image passes; another included runtime version, a shared `framework` or `frameworks`, two
# included frameworks, a missing apphost and a swapped or missing runtime core file are refused,
# each with its message.
function Test-SelfContainedHostImage {
    $root = New-GeneratedDirectory 'buk-harness-self-contained-'
    try {
        $pin = '1.2.3'
        $write = {
            param([string] $Image, [string] $Options)
            if (Test-Path -LiteralPath $Image) { Remove-Item -LiteralPath $Image -Recurse -Force }
            New-Item -ItemType Directory -Path $Image | Out-Null
            [IO.File]::WriteAllBytes((Join-Path $Image (Get-CompilerHostName)), [byte[]](1, 2, 3))
            foreach ($name in Get-RuntimeCoreFileNames) { [IO.File]::WriteAllText((Join-Path $Image $name), "pinned $name") }
            [IO.File]::WriteAllText((Join-Path $Image 'bukc-host.runtimeconfig.json'), "{ `"runtimeOptions`": { `"tfm`": `"net10.0`", $Options } }")
        }
        $pinned = '"includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "1.2.3" } ]'
        $image = Join-Path $root 'image'
        & $write $image $pinned
        $runtime = @{}; foreach ($name in Get-RuntimeCoreFileNames) { $runtime[$name] = Get-FileSha256 (Join-Path $image $name) }
        $errors = @(Get-SelfContainedHostImageErrors $image $pin $runtime)
        if ($errors.Count) { throw "self-contained image check refused the pinned fixture: $($errors -join '; ')" }
        $core = @(Get-RuntimeCoreFileNames)[2]
        foreach ($case in @(
            @('another runtime version', '"includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "1.2.2" } ]', $null, 'includes [Microsoft.NETCore.App 1.2.2], not exactly Microsoft.NETCore.App 1.2.3'),
            @('shared framework', ($pinned + ', "framework": { "name": "Microsoft.NETCore.App", "version": "1.2.3" }'), $null, 'names a shared framework'),
            @('shared frameworks', ($pinned + ', "frameworks": [ { "name": "Microsoft.NETCore.App", "version": "1.2.3" } ]'), $null, 'names a shared frameworks'),
            @('two included frameworks', '"includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "1.2.3" }, { "name": "Microsoft.AspNetCore.App", "version": "1.2.3" } ]', $null, 'not exactly Microsoft.NETCore.App 1.2.3'),
            @('missing apphost', $pinned, { param($i) Remove-Item -LiteralPath (Join-Path $i (Get-CompilerHostName)) }, "has no $(Get-CompilerHostName) apphost"),
            @('swapped runtime file', $pinned, { param($i) [IO.File]::WriteAllText((Join-Path $i $core), 'machine runtime') }, "$core is not the pinned Runtime pack's file"),
            @('missing runtime file', $pinned, { param($i) Remove-Item -LiteralPath (Join-Path $i $core) }, "has no $core")
        )) {
            & $write $image $case[1]
            if ($case[2]) { & $case[2] $image }
            $errors = @(Get-SelfContainedHostImageErrors $image $pin $runtime)
            if (-not @($errors | Where-Object { $_.Contains($case[3]) }).Count) { throw "self-contained image case '$($case[0])' expected '$($case[3])', got: $($errors -join '; ')" }
        }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-self-contained-*' }
    Write-Host 'PASS self-contained host image: pinned image passes; another runtime, a shared framework(s), two frameworks, a missing apphost and a swapped or missing runtime file are refused'
}

# The client's NativeAOT runtime-pack facts on fixture assets: the version and the restored
# content hash are bound; an inexact version, a missing restored pack and no pack are refused.
function Test-ClientNativeAotPacks {
    $root = New-GeneratedDirectory 'buk-harness-nativeaot-'
    try {
        $packName = 'Microsoft.NETCore.App.Runtime.NativeAOT.win-x64'; $id = $packName.ToLowerInvariant()
        $writeHash = { param($version, $hash) $d = [IO.Path]::Combine($root, $id, $version); New-Item -ItemType Directory -Force -Path $d | Out-Null; [IO.File]::WriteAllText((Join-Path $d "$id.$version.nupkg.sha512"), $hash) }
        & $writeHash '1.2.3' 'hash-a'; & $writeHash '1.2.4' 'hash-a'
        $assets = { param($range) @{ packageFolders = @{ $root = @{} }; project = @{ frameworks = @{ 'net10.0' = @{ downloadDependencies = @(@{ name = $packName; version = $range }, @{ name = 'Microsoft.NETCore.App.Host.win-x64'; version = '[1.2.3, 1.2.3]' }) } } } } }
        $base = Get-JsonIdentity @(Get-ClientNativeAotPacks (& $assets '[1.2.3, 1.2.3]'))
        if ($base -cne (Get-JsonIdentity @([ordered]@{ name = "$packName/1.2.3"; contentHash = 'hash-a' }))) { throw 'NativeAOT pack facts do not name the exact version and content hash' }
        if ((Get-JsonIdentity @(Get-ClientNativeAotPacks (& $assets '[1.2.4, 1.2.4]'))) -ceq $base) { throw 'a NativeAOT pack version change left the client facts unchanged' }
        & $writeHash '1.2.3' 'hash-b'
        if ((Get-JsonIdentity @(Get-ClientNativeAotPacks (& $assets '[1.2.3, 1.2.3]'))) -ceq $base) { throw 'a NativeAOT pack content change left the client facts unchanged' }
        Assert-HarnessRejects 'inexact NativeAOT version' 'has no exact version' { Get-ClientNativeAotPacks (& $assets '[1.2.3, )') }
        Assert-HarnessRejects 'unrestored NativeAOT pack' 'has no unique restored location' { Get-ClientNativeAotPacks (& $assets '[1.2.5, 1.2.5]') }
        $without = & $assets '[1.2.3, 1.2.3]'
        $without.project.frameworks['net10.0'].downloadDependencies = @($without.project.frameworks['net10.0'].downloadDependencies | Where-Object { $_.name -cne $packName })
        Assert-HarnessRejects 'no NativeAOT pack' 'the client has no NativeAOT runtime pack' { Get-ClientNativeAotPacks $without }
    }
    finally { Remove-GeneratedDirectory $root 'buk-harness-nativeaot-*' }
    Write-Host 'PASS client NativeAOT packs: version and content hash bound; inexact version, unrestored pack and no pack refused'
}

function Test-UserCompilerImages {
    $root = Join-Path ([IO.Path]::GetTempPath()) ('buk-harness-user-' + [guid]::NewGuid().ToString('N'))
    $parent = Join-Path $root 'images'
    $directory = Join-Path $parent ('a' * 64 + '-' + 'b' * 32)
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    try {
        $apphost = Get-CompilerHostName
        foreach ($name in @('bukc-host.dll', $apphost, (Get-CompilerClientName))) { [IO.File]::WriteAllBytes((Join-Path $directory $name), [byte[]](1, 2, 3)) }
        $pointer = Join-Path $parent $script:UserCompilerManifestName
        $copy = Join-Path $directory $script:UserCompilerManifestName
        [IO.File]::WriteAllText($pointer, '{"schemaVersion":2}')
        [IO.File]::WriteAllText($copy, '{"schemaVersion":2}')
        $manifest = [ordered]@{ schemaVersion = 2; directory = $directory; outputs = @(Get-CompilerImageFiles $directory @($script:UserCompilerManifestName)) }
        if (-not (Test-UserCompilerImage $manifest $parent $root)) { throw 'valid user compiler image was refused' }
        # The image copy of the manifest names the host's pipe: it must be the pointer's bytes.
        [IO.File]::WriteAllText($copy, '{"schemaVersion":2} ')
        if (Test-UserCompilerImage $manifest $parent $root) { throw 'an image whose manifest copy differs from the pointer was reused' }
        Remove-Item -LiteralPath $copy
        if (Test-UserCompilerImage $manifest $parent $root) { throw 'an image without its manifest copy was reused' }
        [IO.File]::WriteAllText($copy, '{"schemaVersion":2}')
        foreach ($name in @('bukc-host.dll', (Get-CompilerClientName))) {
            $saved = [IO.File]::ReadAllBytes((Join-Path $directory $name))
            Remove-Item -LiteralPath (Join-Path $directory $name)
            $missing = [ordered]@{ schemaVersion = 2; directory = $directory; outputs = @(Get-CompilerImageFiles $directory @($script:UserCompilerManifestName)) }
            if (Test-UserCompilerImage $missing $parent $root) { throw "compiler image without $name was reused" }
            [IO.File]::WriteAllBytes((Join-Path $directory $name), $saved)
        }
        $assembly = Join-Path $directory 'bukc-host.dll'
        $time = [IO.File]::GetLastWriteTimeUtc($assembly)
        [IO.File]::WriteAllBytes($assembly, [byte[]](1, 4, 3))
        [IO.File]::SetLastWriteTimeUtc($assembly, $time)
        if (Test-UserCompilerImage $manifest $parent $root) { throw 'equal size/mtime compiler output replacement was reused' }
        [IO.File]::WriteAllBytes($assembly, [byte[]](1, 2, 3))
        [IO.File]::WriteAllBytes((Join-Path $directory 'extra.dll'), [byte[]](5))
        if (Test-UserCompilerImage $manifest $parent $root) { throw 'extra compiler image file was ignored' }
        Remove-Item -LiteralPath (Join-Path $directory 'extra.dll')
        $manifest.schemaVersion = 1
        if (Test-UserCompilerImage $manifest $parent $root) { throw 'superseded user compiler schema was reused' }
        $manifest.schemaVersion = 2
        if (Test-UserCompilerImage $manifest $directory $root) { throw 'compiler image outside its parent was reused' }
        Remove-Item -LiteralPath (Join-Path $directory $apphost)
        $manifest.outputs = @(Get-CompilerImageFiles $directory @($script:UserCompilerManifestName))
        if (Test-UserCompilerImage $manifest $parent $root) { throw 'compiler image without an apphost was reused' }
        [IO.File]::WriteAllBytes((Join-Path $directory $apphost), [byte[]](1, 2, 3))
        $manifest.outputs = @(Get-CompilerImageFiles $directory @($script:UserCompilerManifestName))
        if (-not (Test-UserCompilerImage $manifest $parent $root)) { throw 'restored compiler image was refused' }
        $linked = Join-Path $root 'linked'
        New-Item -ItemType $(if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }) -Path $linked -Target $parent | Out-Null
        $throughLink = Join-Path $linked (Split-Path -Leaf $directory)
        $manifest.directory = $throughLink
        if (Test-UserCompilerImage $manifest $linked $root) { throw 'linked compiler image parent was admitted' }
        Remove-Item -LiteralPath $linked
        $outside = Join-Path $root 'outside.txt'
        [IO.File]::WriteAllText($outside, 'outside')
        $list = Join-Path $parent 'reuse.txt'
        New-Item -ItemType $(if ($IsWindows) { 'HardLink' } else { 'SymbolicLink' }) -Path $list -Target $outside | Out-Null
        Write-UserCompilerReuseList $list @('Buk.Semantics.dll')
        if ([IO.File]::ReadAllText($outside) -cne 'outside' -or [IO.File]::ReadAllLines($list)[0] -cne 'Buk.Semantics.dll' -or
            (Get-Item -LiteralPath $list -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'reuse-list publication followed its linked leaf' }
    } finally { Remove-GeneratedDirectory $root 'buk-harness-user-*' }
    Write-Host 'PASS user compiler: exact bytes/file set, schema, path, host, client, manifest copy and linked-parent refusal'
}

# The fuzz command refuses ambiguous or unbudgeted runs before building anything, and the
# tracked control manifest parses with every patch present.
function Test-FuzzCommand {
    # The soak hang timeout (Get-TestHangTimeout): ordinary runs keep 20m; a soak gets its budget + 10m.
    foreach ($case in @(@(0, '20m'), @(60, '20m'), @(600, '20m'), @(601, '21m'), @(1800, '40m'), @(5400, '100m'))) {
        $actual = Get-TestHangTimeout $case[0] 'Category=Corpus'
        if ($actual -cne $case[1]) { throw "soak hang timeout for $($case[0]) s is $actual, not $($case[1])" }
    }
    # A selection that may include the borrow-matrix sample shards gets 90m (CO-R123).
    foreach ($case in @(@('', $false, '90m'), @('Category=Corpus', $true, '90m'), @('Category=BorrowMatrixSample', $false, '90m'), @('Category=BorrowMatrix|Category=BorrowMatrixSample', $false, '90m'), @('Category!=Corpus', $false, '90m'), @('Category=Corpus', $false, '20m'), @('FullyQualifiedName~FuzzTests', $false, '20m'))) {
        $actual = Get-TestHangTimeout 0 $case[0] -FullSuite:$case[1]
        if ($actual -cne $case[2]) { throw "hang timeout for filter '$($case[0])' (full suite $($case[1])) is $actual, not $($case[2])" }
    }
    if ((Get-TestHangTimeout 7200 'Category=BorrowMatrixSample') -cne '130m') { throw 'a soak budget above the long-running minimum does not win' }
    # Invoke-FuzzTests hands a soak's budget to the test run and a control's absent budget as 20m.
    & {
        $capturedHang = [ref] $null
        function Invoke-Tests([string] $TestFilter, [switch] $FullSuite, [string] $EvidencePath, [string] $HangTimeout) { $capturedHang.Value = $HangTimeout }
        Invoke-FuzzTests 'FullyQualifiedName~FuzzSoakTests.soak' @{ BUK_FUZZ_SECONDS = '1800' } $null 'unused'
        if ($capturedHang.Value -cne '40m') { throw "a 1800 s soak ran with hang timeout $($capturedHang.Value), not 40m" }
        Invoke-FuzzTests 'FullyQualifiedName~RuntimeOracleTests' @{ BUK_ORACLE_CONTROL_EXPECTED = '1' } $null 'unused'
        if ($capturedHang.Value -cne '20m') { throw "a test control ran with hang timeout $($capturedHang.Value), not 20m" }
    }
    foreach ($control in Get-FuzzControls) {
        if (-not (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot "tests/fuzz/controls/$($control.patch)") -PathType Leaf)) { throw "fuzz control $($control.name) has no patch" }
    }
    Assert-HarnessRejects 'fuzz target and control' 'exactly one of' { Invoke-Fuzz 'relation' 'relation-exclusive-write' 1 10 10 $null }
    Assert-HarnessRejects 'fuzz without target' 'exactly one of' { Invoke-Fuzz $null $null 1 10 10 $null }
    Assert-HarnessRejects 'fuzz unknown target' 'unknown fuzz target' { Invoke-Fuzz 'parser' $null 1 10 10 $null }
    Assert-HarnessRejects 'fuzz unknown control' 'unknown fuzz control' { Invoke-Fuzz $null 'no-such-control' 1 10 10 $null }
    Assert-HarnessRejects 'fuzz without case budget' 'positive -Cases' { Invoke-Fuzz 'relation' $null 1 0 10 $null }
    Assert-HarnessRejects 'fuzz without time budget' 'positive -Cases' { Invoke-Fuzz 'relation' $null 1 10 0 $null }
    # Verdicts (P3-2 of the FUZZ member review): an incomplete soak, any production-replay finding
    # and an incomplete replay fail; twin-mismatch and no-verdict borrow-program cases are findings.
    $control = [pscustomobject]@{ detect = @('verdict') }
    $hit = [pscustomobject]@{ case = 3; kind = 'verdict' }
    $run = { param([int] $Completed, $Findings) [pscustomobject]@{ completed = $Completed; findings = @($Findings) } }
    $cases = @(
        @('clean soak', 'clean', { Get-FuzzVerdict (& $run 10 @()) 10 $null $null 0 }),
        @('incomplete soak', 'incomplete', { Get-FuzzVerdict (& $run 9 @()) 10 $null $null 0 }),
        @('soak finding', 'findings', { Get-FuzzVerdict (& $run 10 @($hit)) 10 $null $null 0 }),
        @('control missed', 'not-detected', { Get-FuzzVerdict (& $run 10 @()) 10 $control $null 0 }),
        @('control detected', 'detected', { Get-FuzzVerdict (& $run 4 @($hit)) 10 $control (& $run 4 @()) 4 }),
        @('replay shows kind', 'production-shows-detection-kind', { Get-FuzzVerdict (& $run 4 @($hit)) 10 $control (& $run 4 @($hit)) 4 }),
        @('replay other finding', 'production-findings', { Get-FuzzVerdict (& $run 4 @($hit)) 10 $control (& $run 4 @([pscustomobject]@{ case = 1; kind = 'exception' })) 4 }),
        @('replay incomplete', 'production-incomplete', { Get-FuzzVerdict (& $run 4 @($hit)) 10 $control (& $run 2 @()) 4 }),
        @('twin mismatch', 'twin-mismatch', { Get-BorrowProgramFindingKind ([pscustomobject]@{ id = 'm/x'; class = 'twin-mismatch' }) $null 'a' 'a' }),
        @('no verdict', 'no-verdict', { Get-BorrowProgramFindingKind ([pscustomobject]@{ id = 'm/x'; class = 'no-verdict' }) ([pscustomobject]@{ id = 'm/x' }) 'a' 'a' }),
        @('family wrong diagnostic', 'unlocated-rejection', { Get-BorrowProgramFindingKind ([pscustomobject]@{ id = 'fuzz/f-3'; class = 'wrong-diagnostic' }) ([pscustomobject]@{ id = 'fuzz/f-3' }) 'a' 'a' }),
        @('runs disagree', 'nondeterministic', { Get-BorrowProgramFindingKind ([pscustomobject]@{ id = 'm/x'; class = 'ok' }) ([pscustomobject]@{ id = 'm/x' }) 'a' 'b' }),
        @('model precision row', '', { Get-BorrowProgramFindingKind ([pscustomobject]@{ id = 'm/x'; class = 'false-rejection' }) ([pscustomobject]@{ id = 'm/x' }) 'a' 'a' })
    )
    foreach ($case in $cases) {
        $actual = [string] (& $case[2])
        if ($actual -cne $case[1]) { throw "fuzz verdict '$($case[0])': expected '$($case[1])', got '$actual'" }
    }
    # Control image identity (final review P3-6): an identical apphost beside a differently patched
    # assembly gives a different identity.
    $image = Join-Path ([IO.Path]::GetTempPath()) ('buk-harness-fuzz-image-' + [guid]::NewGuid().ToString('N'))
    try {
        $bin = Join-Path $image 'bin'
        New-Item -ItemType Directory -Force -Path $bin | Out-Null
        [IO.File]::WriteAllText((Join-Path $bin 'bukc-host.exe'), 'apphost')
        [IO.File]::WriteAllText((Join-Path $bin 'Buk.Mir.dll'), 'production')
        [IO.File]::WriteAllText((Join-Path $bin 'libLLVM.dll'), 'ignored')
        $production = Get-FuzzImageOutputsIdentity @($bin) $image
        [IO.File]::WriteAllText((Join-Path $bin 'libLLVM.dll'), 'still ignored')
        if ((Get-FuzzImageOutputsIdentity @($bin) $image) -cne $production) { throw 'fuzz image identity hashed a file outside the Buk outputs' }
        [IO.File]::WriteAllText((Join-Path $bin 'Buk.Mir.dll'), 'patched')
        if ((Get-FuzzImageOutputsIdentity @($bin) $image) -ceq $production) { throw 'fuzz image identity missed a patched assembly' }
    } finally { Remove-GeneratedDirectory $image 'buk-harness-fuzz-image-*' }
    Write-Host 'PASS fuzz command: refusals, verdicts, borrow-program finding kinds and control image identity'
}

function Test-Harness([switch] $WithCompiler) {
    Test-CommandHelp
    Test-HarnessFunctionOwners
    Test-HarnessFunctionOwnersFixture
    Test-AgentDefinitions
    Test-TruthDetection
    Test-CensusAnchorDetection
    Test-DocumentLinkFixture
    Test-ArtifactClean
    Test-ScalarsCheck
    Test-VerifyShadowMerge
    Test-ShadowAssertRouting
    Test-ScaleGenerator
    Test-UserCompilerReferenceCatalogs
    Test-CompilerR2RPackGuard
    Test-RestoredRuntimePacks
    Test-SelfContainedHostImage
    Test-ClientNativeAotPacks
    Test-UserCompilerImages
    Test-TestAffinity
    Test-InvocationRoot
    Test-ProfileSchedule
    Test-BorrowMatrixBase
    Test-LinuxLane
    Test-Grants
    Test-LockCheck
    Test-DiffCheckFixture
    Test-ConcurrentProfileStep
    Test-FuzzCommand
    & git -C $script:RepositoryRoot check-ignore -q '.buk/receipts/foundation/test.json'
    if ($LASTEXITCODE -ne 0) { throw '.buk receipt directory is not ignored' }
    Test-HarnessState -WithCompiler:$WithCompiler
    if ($WithCompiler) { Test-ScaleWorkloads }
    Test-Architecture
    Test-ArchitectureSelfTest
    Write-Host 'PASS harness-self-test'
}


try {
    Assert-InvocationRoot (Get-Location -PSProvider FileSystem).ProviderPath
    Set-Location $script:RepositoryRoot
    switch ($Command) {
        'help' { Show-Help }
        'context' { Invoke-Context -Fetch:$Fetch }
        'slice-start' { $null = Invoke-SliceStart $(if ($SliceId) { $SliceId } else { $Slice }) }
        'slice-pr' { $null = Invoke-SlicePullRequest -DryRun:$DryRun }
        'identity' {
            # Local main/dirty work: base HEAD + prospective tree. Clean slice branch:
            # base merge-base(HEAD, freshly fetched origin/main) + HEAD^{tree}.
            $identity = Get-CandidateIdentity -Fetch
            # Not $slice: at script scope that is the [string] -Slice parameter.
            $branchContext = Get-SliceBranchContext
            $identity.candidate = if ($branchContext) { 'slice-branch' } else { 'worktree' }
            if ($branchContext) { $identity.branch = $branchContext.branch; $identity.originMain = $branchContext.remoteMain }
            $identity.paths = @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)
            $identity.reviewTier = if ($identity.paths.Count) { Get-EffectiveReviewTier $identity.baseIdentity $identity.paths $identity.treeIdentity } else { $null }
            $identity.patchIdentity = Get-PatchIdentity $identity.baseIdentity $identity.treeIdentity
            # The new truth claims since base: each needs one evidenceClaims mapping in the review
            # JSON before S3 (validate refuses an unmapped claim before its run).
            $identity.truthClaims = @(Get-TruthClaims $identity)
            $identity | ConvertTo-Json -Depth 8
        }
        'build' {
            if ($Full) { Invoke-FullReleaseBuild } else { Ensure-ReleaseBuild }
            if ($UserCompiler) { Write-Host "USER COMPILER $(Get-BukCompilerPath)" }
        }
        'test' {
            $selection = Join-TestFilter $Filter $Slice
            Assert-TestSelection $selection -FullSuite:$FullSuite -Affected:$Affected
            if ($AllowFullSuite -and -not $Affected) { throw '-AllowFullSuite applies only to test -Affected' }
            if ($VerifyShadow) {
                if ($Affected -or $FullSuite -or $Output) { throw 'test -VerifyShadow takes only -Filter/-Slice' }
                Invoke-VerifyShadowTests $selection $VerifyShadow
            }
            elseif ($Affected) { Invoke-AffectedTests -AllowFullSuite:$AllowFullSuite } else { Invoke-Tests $selection -FullSuite:$FullSuite -EvidencePath $Output }
        }
        'format' { Invoke-Format -Check:$Check }
        'check' { Invoke-Check }

        'validate' {
            if (-not $Profile) { throw 'validate requires -Profile <name> -ReviewReport <review.json>' }
            $null = Invoke-Profile $Profile $ReviewReport
        }
        'land' { Invoke-Land $Receipt -Rebase:$Rebase }

        'train-enqueue' { $null = Invoke-TrainEnqueue $ReviewReport $Profile }
        'train-leave' { Invoke-TrainLeave $SliceId }
        'train-status' { Show-TrainStatus }
        'train' { $null = Invoke-Train }
        'slot' { Write-Output "S3 slot $(Get-S3SlotStatus)" }
        'grants' { $null = Invoke-Grants $Manifest }
        'locks' { Invoke-LockCheck -Apply:$Apply }
        'scalars' { Invoke-ScalarsCheck -Apply:$Apply }
        'publish' { Invoke-ReviewedPublish $Receipt $Message }
        'truth' { Invoke-Truth }
        'doctor' { Invoke-Doctor }
        'clean' { $null = Invoke-ArtifactClean -RetentionHours $RetentionHours -Apply:$Apply -Measure:$Measure }
        'restore' { Invoke-Restore -Locked:$Locked }
        'harness-test' {
            if ($WithCompiler) { Ensure-ReleaseBuild }
            Test-Harness -WithCompiler:$WithCompiler
        }
        'measure' { Invoke-Measure }
        'scale' { Invoke-Scale $PSBoundParameters }
        'fuzz' { Invoke-Fuzz $Target $Control $Seed $Cases $Seconds $Output }
        'trx-summary' {
            if (-not $Trx -or -not $Output) { throw 'trx-summary requires -Trx <run.trx> -Output <summary.json>' }
            & (Join-Path $PSScriptRoot 'perf/trx-summary.ps1') -Trx ([IO.Path]::GetFullPath($Trx, $script:RepositoryRoot)) -Output ([IO.Path]::GetFullPath($Output, $script:RepositoryRoot))
        }
        'numeric-policy' {
            $root = Join-Path $script:RepositoryRoot 'lib'
            if ($Check) {
                if (-not $Output) { throw 'numeric-policy -Check requires -Output <existing report.json>' }
                Invoke-BukCompiler @('numeric-policy', 'verify-inputs', $root, $Output) -RequireCurrentBuild
            }
            else {
                $report = if ($Output) { $Output } else { Join-Path $script:RepositoryRoot ('.buk/numeric-policy/' + [Guid]::NewGuid().ToString('N') + '.json') }
                Invoke-BukCompiler (@('numeric-policy', $root, '--out', $report) + @(if ($Strict) { '--strict' }))
                Write-Host "REPORT $report"
            }
        }
        'linux-test' { Invoke-LinuxTest (Join-TestFilter $Filter $Slice) }
        'profile-step' {
            if (-not $Step -or -not $Profile -or -not $Output) { throw 'profile-step requires -Step <id> -Profile <name> -Output <record.json>' }
            if ($Step -cnotin $script:ConcurrentProfileSteps) { throw "step '$Step' is not admitted for isolated execution" }
            $profileData = (Read-Profiles).profiles.$Profile
            if ($null -eq $profileData -or $Step -cnotin @($profileData.rootSteps)) { throw "profile '$Profile' has no step '$Step'" }
            $script:RequireVerifiedBuild = $true
            Write-HarnessJson $Output (Invoke-RecordedStep $Step $profileData.numericPolicyMode)
        }
    }
}
catch {
    # The message alone: a PowerShell error record adds source excerpts and color codes.
    [Console]::Error.WriteLine("buk $Command failed: $($_.Exception.Message)")
    exit 1
}
