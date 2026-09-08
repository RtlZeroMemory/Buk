#!/usr/bin/env pwsh
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('doctor', 'truth', 'restore', 'format', 'build', 'test', 'linux-test', 'resolve', 'package', 'ffi-authorize', 'numeric-policy', 'concurrency-map', 'check', 'validate', 'identity', 'status', 'diff', 'harness-test', 'publish', 'sync')]
    [string] $Command,

    [switch] $Check,

    [switch] $Locked,

    [string] $Filter,

    [string] $Manifest,

    [string] $SourceRoot,

    [string] $Target,

    [switch] $Strict,

    [switch] $WithCompiler,

    [string[]] $Package,

    [string] $Output,

    [string] $ReviewReport,

    [string] $Receipt,

    [string] $Message,

    [ValidateSet('S0', 'S1')]
    [string] $Stage,

    [ValidateSet('foundation', 'native-spine', 'semantic-algebraic', 'semantic-generics-interfaces', 'semantic-ownership-modes', 'semantic-typed-failure', 'semantic-panic-trap', 'semantic-allocation-routing', 'semantic-system-allocator', 'semantic-storage-reclaim', 'semantic-core', 'borrow-relations', 'borrow-core', 'projection-core', 'stdlib-core', 'c-ffi-core', 'advanced-concurrency')]
    [string] $Profile
)

$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'harness-state.ps1')
$script:CanonicalStates = @(
    'designed-foundation-required',
    'designed-implement-later',
    'ready',
    'implementation-active',
    'implemented',
    'validated'
)
$script:RequiredArchitectureIds = @(
    'source-text', 'lexer', 'lossless-syntax-parser', 'package-loader',
    'query-executor', 'binder-typechecker', 'hir', 'relation-solver', 'mir',
    'projection-bki', 'abi-layout', 'llvm-backend', 'diagnostics',
    'compiler-service', 'terminal-linker-adapter', 'meta-semantic-owner',
    'ffi-semantic-owner'
)

function Read-Json([string] $Path) {
    try {
        return Get-Content -Raw -LiteralPath $Path | ConvertFrom-Json -Depth 100
    }
    catch {
        throw "Malformed JSON: $Path ($($_.Exception.Message))"
    }
}

function Write-TestJson([string] $Path, [object] $Value) {
    $Value | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $Path -Encoding utf8NoBOM
}

function Get-ImplementationWorkspace([string] $Root = $script:RepositoryRoot) {
    $solution = Get-ChildItem -LiteralPath $Root -File -ErrorAction SilentlyContinue |
        Where-Object Extension -In '.sln', '.slnx' |
        Select-Object -First 1
    if ($solution) { return $solution.FullName }

    $project = Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Filter '*.fsproj' -File -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($project) { return $project.FullName }
    return $null
}

function Assert-ImplementationWorkspace {
    $workspace = Get-ImplementationWorkspace
    if (-not $workspace) {
        throw 'NOT IMPLEMENTED: implementation workspace not initialized yet.'
    }
    return $workspace
}

function Get-LinkerCommand {
    $candidates = if ($IsWindows) { @('lld-link') } else { @('cc', 'clang', 'gcc') }
    foreach ($candidate in $candidates) {
        $found = Get-Command $candidate -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) { return $found }
    }
    return $null
}

function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild) {
    if ($RequireCurrentBuild) { Assert-ReleaseBuild } else { Ensure-ReleaseBuild }
    Add-HarnessCommand 'bukc' $Arguments
    $runtime = if ($IsWindows) { 'win-x64' } else { 'linux-x64' }
    $name = if ($IsWindows) { 'bukc.exe' } else { 'bukc' }
    $compiler = Join-Path $script:RepositoryRoot "src/Buk.Compiler/bin/Release/net10.0/$runtime/$name"
    if (-not (Test-Path -LiteralPath $compiler)) { throw "release bukc does not exist: $compiler" }
    & $compiler @Arguments
    if ($LASTEXITCODE -ne 0) { throw "bukc $($Arguments[0]) failed with exit $LASTEXITCODE" }
}

function Get-LinkerVersionArgument([string] $Name) {
    if ($Name -match '^(?i)link(\.exe)?$') { return '/?' }
    return '--version'
}

function Get-DoctorErrors([string] $Root = $script:RepositoryRoot, [switch] $PolicyOnly, [switch] $LinkerUnavailable) {
    $errors = [System.Collections.Generic.List[string]]::new()
    if (-not (Test-Path -LiteralPath (Join-Path $Root '.git'))) { $errors.Add('repository root has no .git') }
    if ($PSVersionTable.PSVersion.Major -lt 7) { $errors.Add('PowerShell 7 or newer is required') }

    $globalPath = Join-Path $Root 'global.json'
    if (-not (Test-Path -LiteralPath $globalPath)) {
        $errors.Add('missing global.json')
    }
    else {
        try {
            $global = Read-Json $globalPath
            if ($global.sdk.version -ne '10.0.303') { $errors.Add("global.json must pin exact SDK 10.0.303, found '$($global.sdk.version)'") }
            if ($global.sdk.rollForward -ne 'latestPatch') { $errors.Add('global.json rollForward must be latestPatch') }
            if ($global.sdk.allowPrerelease -ne $false) { $errors.Add('global.json must set allowPrerelease=false') }
        }
        catch { $errors.Add($_.Exception.Message) }
    }

    $nugetPath = Join-Path $Root 'NuGet.Config'
    if (-not (Test-Path -LiteralPath $nugetPath)) {
        $errors.Add('missing NuGet.Config')
    }
    else {
        try {
            [xml] $nuget = Get-Content -Raw -LiteralPath $nugetPath
            $sources = @($nuget.configuration.packageSources.ChildNodes | Where-Object NodeType -EQ Element)
            $clear = @($sources | Where-Object Name -EQ 'clear')
            $adds = @($sources | Where-Object Name -EQ 'add')
            if ($clear.Count -ne 1) { $errors.Add('NuGet.Config must clear ambient package sources') }
            if ($adds.Count -ne 1 -or $adds[0].key -ne 'nuget.org' -or $adds[0].value -ne 'https://api.nuget.org/v3/index.json') {
                $errors.Add('NuGet.Config must declare only nuget.org')
            }
        }
        catch { $errors.Add("invalid NuGet.Config: $($_.Exception.Message)") }
    }

    foreach ($relative in @(
        'status/project-state.json',
        'status/language-capabilities.json',
        'status/stdlib-capabilities.json',
        'status/compiler-architecture.json',
        'status/compiler-primitives.json',
        'development/agent-workflow-profiles.json'
    )) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $relative))) { $errors.Add("missing canonical truth file: $relative") }
    }
    if (Test-Path -LiteralPath (Join-Path $Root ('roadmap/' + 'project-state.json'))) { $errors.Add('stale roadmap project-state owner exists') }
    foreach ($standard in @(Get-RequiredReviewStandards @())) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $standard) -PathType Leaf)) { $errors.Add("missing code standard: $standard") }
    }

    if (-not $PolicyOnly) {
        if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
            $errors.Add('git is unavailable')
        }
        else {
            $gitRoot = (& git -C $Root rev-parse --show-toplevel 2>$null | Select-Object -First 1)
            if (-not $gitRoot -or [IO.Path]::GetFullPath($gitRoot).TrimEnd('\', '/') -ne [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')) {
                $errors.Add('repository root does not match git top level')
            }
        }
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
            $errors.Add('.NET SDK is unavailable')
        }
        else {
            $selectedSdk = (& dotnet --version 2>$null | Select-Object -First 1).Trim()
            if ($selectedSdk -ne '10.0.303') { $errors.Add("selected .NET SDK must be exact stable 10.0.303, found '$selectedSdk'") }
            if ($selectedSdk -match '(?i)preview|rc') { $errors.Add('preview .NET SDK selection is forbidden') }
        }
        $linker = if ($LinkerUnavailable) { $null } else { Get-LinkerCommand }
        if (-not $linker) {
            $errors.Add('no admitted host linker found (lld-link on Windows; cc/clang/gcc elsewhere)')
        }
        else {
            $versionArgument = Get-LinkerVersionArgument $linker.Name
            & $linker.Source $versionArgument *> $null
            if ($LASTEXITCODE -ne 0) { $errors.Add("host linker '$($linker.Name)' is present but not runnable") }
        }
    }
    return $errors
}

function Get-RepositoryTextFiles([string] $Root) {
    Get-ChildItem -LiteralPath $Root -File -Recurse -ErrorAction SilentlyContinue |
        Where-Object {
            $_.FullName -notmatch '[\\/]\.git[\\/]' -and
            $_.FullName -notmatch '[\\/]\.buk[\\/]' -and
            $_.Extension -in '.md', '.json', '.ps1', '.toml', '.props', '.config'
        }
}

function Get-TruthErrors([string] $Root = $script:RepositoryRoot) {
    $errors = [System.Collections.Generic.List[string]]::new()
    $paths = @{
        project = Join-Path $Root 'status/project-state.json'
        language = Join-Path $Root 'status/language-capabilities.json'
        stdlib = Join-Path $Root 'status/stdlib-capabilities.json'
        architecture = Join-Path $Root 'status/compiler-architecture.json'
        profiles = Join-Path $Root 'development/agent-workflow-profiles.json'
    }
    foreach ($path in $paths.Values) {
        if (-not (Test-Path -LiteralPath $path)) { $errors.Add("missing truth file: $path") }
    }
    if ($errors.Count -gt 0) { return $errors }

    try { $project = Read-Json $paths.project } catch { $errors.Add($_.Exception.Message); return $errors }
    try { $language = Read-Json $paths.language } catch { $errors.Add($_.Exception.Message); return $errors }
    try { $stdlib = Read-Json $paths.stdlib } catch { $errors.Add($_.Exception.Message); return $errors }
    try { $architecture = Read-Json $paths.architecture } catch { $errors.Add($_.Exception.Message); return $errors }
    try { $profiles = Read-Json $paths.profiles } catch { $errors.Add($_.Exception.Message); return $errors }

    $actualVocabulary = @($project.statusVocabulary | Sort-Object -Unique)
    if ($actualVocabulary.Count -ne $script:CanonicalStates.Count -or
        @($actualVocabulary | Where-Object { $_ -notin $script:CanonicalStates }).Count -gt 0) {
        $errors.Add('project state vocabulary is not canonical')
    }
    foreach ($feature in $project.features.PSObject.Properties) {
        if ($feature.Value -notin $script:CanonicalStates) { $errors.Add("illegal state '$($feature.Value)' on feature '$($feature.Name)'") }
    }

    $capabilities = @($language.capabilities) + @($stdlib.capabilities)
    foreach ($group in ($capabilities | Group-Object id | Where-Object Count -GT 1)) { $errors.Add("duplicate capability ID '$($group.Name)'") }
    $capabilityIds = @($capabilities.id)
    $actualOwners = @($architecture.owners | Where-Object state -EQ 'actual')
    $plannedOwners = @($architecture.owners | Where-Object state -EQ 'planned')
    $ownerNames = @($actualOwners.productionOwner) + @($plannedOwners.plannedOwner)

    foreach ($group in (@($architecture.owners) | Group-Object id | Where-Object Count -GT 1)) { $errors.Add("duplicate architecture responsibility '$($group.Name)'") }
    foreach ($owner in @($architecture.owners)) {
        if ($owner.state -notin @('actual', 'planned')) { $errors.Add("illegal architecture state '$($owner.state)' on '$($owner.id)'") }
    }
    foreach ($owner in $actualOwners) {
        if (-not $owner.productionOwner) { $errors.Add("actual architecture responsibility '$($owner.id)' has no production owner") }
        if ($owner.plannedOwner) { $errors.Add("actual architecture responsibility '$($owner.id)' also claims a planned owner") }
    }
    foreach ($owner in $plannedOwners) {
        if (-not $owner.plannedOwner) { $errors.Add("planned architecture responsibility '$($owner.id)' has no planned owner") }
        if ($owner.productionOwner) { $errors.Add("planned architecture responsibility '$($owner.id)' claims a production owner") }
    }
    foreach ($group in ($actualOwners | Group-Object productionOwner | Where-Object Count -GT 1)) { $errors.Add("duplicate production owner '$($group.Name)'") }
    foreach ($group in ($plannedOwners | Group-Object plannedOwner | Where-Object Count -GT 1)) { $errors.Add("duplicate planned owner '$($group.Name)'") }
    foreach ($requiredId in $script:RequiredArchitectureIds) {
        if ($requiredId -notin @($architecture.owners.id)) { $errors.Add("missing required architecture responsibility '$requiredId'") }
    }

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
        $matchingCapabilityIds = @("lang.$($feature.Name)", "std.$($feature.Name)")
        if (@($matchingCapabilityIds | Where-Object { $_ -in $capabilityIds }).Count -eq 0) {
            $errors.Add("active project feature '$($feature.Name)' has no corresponding capability row")
        }
    }
    if ($project.PSObject.Properties.Name -contains 'implementation') { $errors.Add('redundant project-level implementation field exists') }
    if ($project.features.'native-spine' -eq 'ready' -and @($project.blockers).Count -gt 0) { $errors.Add('ready native-spine has project blockers') }

    $knownSteps = @($profiles.knownStepIds)
    foreach ($profileProperty in $profiles.profiles.PSObject.Properties) {
        foreach ($step in @($profileProperty.Value.rootSteps)) {
            if ($step -notin $knownSteps) { $errors.Add("profile '$($profileProperty.Name)' references unknown step '$step'") }
        }
        $policySteps = @($profileProperty.Value.rootSteps | Where-Object { $_ -ceq 'numeric-policy' })
        $policyMode = $profileProperty.Value.numericPolicyMode
        if (($policySteps.Count -gt 0 -or $policyMode) -and ($policySteps.Count -ne 1 -or $policyMode -cnotin @('report', 'strict'))) {
            $errors.Add("profile '$($profileProperty.Name)' requires exactly one numeric-policy step and report or strict mode")
        }
    }

    $staleFragments = @(
        ('roadmap/' + 'project-state.json'),
        ('docs/' + 'status'),
        ('docs/' + 'roadmap'),
        ('docs/' + 'development')
    )
    foreach ($file in Get-RepositoryTextFiles $Root) {
        $content = Get-Content -Raw -LiteralPath $file.FullName
        foreach ($fragment in $staleFragments) {
            if ($content.Contains($fragment, [StringComparison]::OrdinalIgnoreCase)) {
                $relative = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
                $errors.Add("stale path '$fragment' in '$relative'")
            }
        }
    }
    return $errors
}

function Test-DocumentLinks {
    $errors = [System.Collections.Generic.List[string]]::new()
    foreach ($file in Get-ChildItem -LiteralPath $script:RepositoryRoot -Filter '*.md' -File -Recurse) {
        if ($file.FullName -match '[\\/]\.git[\\/]') { continue }
        $content = Get-Content -Raw -LiteralPath $file.FullName
        foreach ($match in [regex]::Matches($content, '\[[^\]]+\]\((?<path>[^)#]+)(?:#[^)]*)?\)')) {
            $target = [Uri]::UnescapeDataString($match.Groups['path'].Value)
            if ($target -match '^(?i:https?|mailto):') { continue }
            if ($target -notmatch '(?i)(\.md|\.json|/)$') { continue }
            $resolved = [IO.Path]::GetFullPath((Join-Path $file.DirectoryName $target))
            if (-not (Test-Path -LiteralPath $resolved)) {
                $relative = [IO.Path]::GetRelativePath($script:RepositoryRoot, $file.FullName).Replace('\', '/')
                $errors.Add("broken Markdown link '$target' in '$relative'")
            }
        }
    }
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    Write-Host 'PASS design-reference-integrity'
}

function Test-StaleContracts {
    $errors = Get-TruthErrors
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    $forbidden = @(
        ('Truth states are ' + 'Proposed'),
        ('alpha closure requires compile/link/run evidence for ' + 'all three'),
        ('cannot originate a new semantic ' + 'vectorization decision'),
        ('no ' + 'exception runtime')
    )
    foreach ($file in Get-RepositoryTextFiles $script:RepositoryRoot) {
        $content = Get-Content -Raw -LiteralPath $file.FullName
        foreach ($phrase in $forbidden) {
            if ($content.Contains($phrase, [StringComparison]::OrdinalIgnoreCase)) {
                $relative = [IO.Path]::GetRelativePath($script:RepositoryRoot, $file.FullName).Replace('\', '/')
                throw "stale contract '$phrase' in '$relative'"
            }
        }
    }
    Write-Host 'PASS stale-contracts'
}

function Get-ProspectiveTrackedFiles {
    $output = Invoke-HarnessGit @('ls-files', '-z', '--cached', '--others', '--exclude-standard')
    $paths = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in $output.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
        # Deletions are bound by the prospective Git tree, not phantom bytes.
        if (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $path)) { [void] $paths.Add($path) }
    }
    return @($paths)
}

function Get-TrackedContentDigest([string[]] $Paths = (Get-ProspectiveTrackedFiles)) {
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        $orderedPaths = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
        foreach ($relative in $Paths) { [void] $orderedPaths.Add($relative) }
        foreach ($relative in $orderedPaths) {
            $normalized = $relative.Replace('\', '/')
            $pathBytes = [Text.Encoding]::UTF8.GetBytes($normalized + "`0")
            $hash.AppendData($pathBytes)
            $fullPath = Join-Path $script:RepositoryRoot $relative
            if (Test-Path -LiteralPath $fullPath) {
                $bytes = [IO.File]::ReadAllBytes($fullPath)
                $hash.AppendData([Text.Encoding]::ASCII.GetBytes($bytes.LongLength.ToString([Globalization.CultureInfo]::InvariantCulture) + "`0"))
                $hash.AppendData($bytes)
            }
            else {
                $hash.AppendData([Text.Encoding]::ASCII.GetBytes("-1`0"))
            }
        }
        return [Convert]::ToHexString($hash.GetHashAndReset()).ToLowerInvariant()
    }
    finally { $hash.Dispose() }
}

function New-SelfTestRoot {
    $root = Join-Path ([IO.Path]::GetTempPath()) ('buk-harness-' + [guid]::NewGuid().ToString('N'))
    foreach ($relative in @('status', 'development')) { New-Item -ItemType Directory -Path (Join-Path $root $relative) | Out-Null }
    foreach ($relative in @(
        'status/project-state.json', 'status/language-capabilities.json',
        'status/stdlib-capabilities.json', 'status/compiler-architecture.json',
        'development/agent-workflow-profiles.json', 'development/buk-code-standards.md',
        'development/buk-stdlib-code-standards.md', 'global.json', 'NuGet.Config'
    )) {
        Copy-Item -LiteralPath (Join-Path $script:RepositoryRoot $relative) -Destination (Join-Path $root $relative)
    }
    New-Item -ItemType Directory -Path (Join-Path $root '.git') | Out-Null
    return $root
}

function Remove-GeneratedDirectory([string] $Path, [string] $AllowedParent, [string] $NamePattern) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $allowedPrefix = [IO.Path]::GetFullPath($AllowedParent).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolved) -notlike $NamePattern) {
        throw "unsafe generated-directory cleanup target '$resolved'"
    }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

function Assert-SelfTestDetection([string] $Name, [string] $Expected, [scriptblock] $Mutation, [switch] $Doctor) {
    $root = New-SelfTestRoot
    try {
        & $Mutation $root
        $errors = if ($Doctor) { Get-DoctorErrors -Root $root -PolicyOnly } else { Get-TruthErrors -Root $root }
        if (-not (@($errors) -match [regex]::Escape($Expected))) { throw "self-test '$Name' was not rejected as '$Expected': $($errors -join '; ')" }
    }
    finally { Remove-GeneratedDirectory $root ([IO.Path]::GetTempPath()) 'buk-harness-*' }
}

function Test-Harness([switch] $WithCompiler) {
    Assert-SelfTestDetection 'malformed JSON' 'Malformed JSON' { param($r) Set-Content -LiteralPath (Join-Path $r 'status/project-state.json') -Value '{' }
    Assert-SelfTestDetection 'duplicate ID' 'duplicate capability ID' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities=@($j.capabilities)+@($j.capabilities[0]); Write-TestJson $p $j }
    Assert-SelfTestDetection 'unknown dependency' 'unknown capability dependency' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].dependsOn=@('missing.capability'); Write-TestJson $p $j }
    Assert-SelfTestDetection 'unknown owner' 'unknown owner' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].owner='Missing.Owner'; Write-TestJson $p $j }
    Assert-SelfTestDetection 'duplicate owner' 'duplicate production owner' { param($r) $p=Join-Path $r 'status/compiler-architecture.json'; $j=Read-Json $p; $j.owners[1].productionOwner=$j.owners[0].productionOwner; Write-TestJson $p $j }
    Assert-SelfTestDetection 'planned owner claimed as production' 'claims a production owner' { param($r) $p=Join-Path $r 'status/compiler-architecture.json'; $j=Read-Json $p; $owner=@($j.owners | Where-Object state -EQ 'planned')[0]; $owner | Add-Member -NotePropertyName productionOwner -NotePropertyValue $owner.plannedOwner; Write-TestJson $p $j }
    Assert-SelfTestDetection 'missing required owner' 'missing required architecture responsibility' { param($r) $p=Join-Path $r 'status/compiler-architecture.json'; $j=Read-Json $p; $j.owners=@($j.owners | Where-Object id -NE 'source-text'); Write-TestJson $p $j }
    Assert-SelfTestDetection 'illegal state' 'illegal state' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].state='Proposed'; Write-TestJson $p $j }
    Assert-SelfTestDetection 'duplicate vocabulary state' 'vocabulary is not canonical' { param($r) $p=Join-Path $r 'status/project-state.json'; $j=Read-Json $p; $j.statusVocabulary[1]=$j.statusVocabulary[0]; Write-TestJson $p $j }
    Assert-SelfTestDetection 'ready blocker' 'has blockers' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].state='ready'; $j.capabilities[0].blockers=@('blocked'); Write-TestJson $p $j }
    Assert-SelfTestDetection 'validated evidence' 'has no evidence' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].state='validated'; $j.capabilities[0].evidence=@(); Write-TestJson $p $j }
    Assert-SelfTestDetection 'active goal without active feature' 'requires at least one implementation-active feature' { param($r) $p=Join-Path $r 'status/project-state.json'; $j=Read-Json $p; $j.features.PSObject.Properties | Where-Object Value -EQ 'implementation-active' | ForEach-Object { $_.Value='implemented' }; Write-TestJson $p $j }
    Assert-SelfTestDetection 'missing active feature capability' 'has no corresponding capability row' { param($r) foreach ($relative in @('status/language-capabilities.json', 'status/stdlib-capabilities.json')) { $p=Join-Path $r $relative; $j=Read-Json $p; $j.capabilities=@($j.capabilities | Where-Object id -NotLike '*.advanced-concurrency'); Write-TestJson $p $j } }
    Assert-SelfTestDetection 'stale project path' 'stale path' { param($r) Set-Content -LiteralPath (Join-Path $r 'stale.md') -Value ('roadmap/' + 'project-state.json') }
    Assert-SelfTestDetection 'stale docs path' 'stale path' { param($r) Set-Content -LiteralPath (Join-Path $r 'stale.md') -Value ('docs/' + 'status/project-state.json') }
    Assert-SelfTestDetection 'missing global' 'missing global.json' { param($r) Remove-Item -LiteralPath (Join-Path $r 'global.json') } -Doctor
    Assert-SelfTestDetection 'missing Stdlib standard' 'missing code standard' { param($r) Remove-Item -LiteralPath (Join-Path $r 'development/buk-stdlib-code-standards.md') } -Doctor
    Assert-SelfTestDetection 'wrong SDK' 'exact SDK 10.0.303' { param($r) $p=Join-Path $r 'global.json'; $j=Read-Json $p; $j.sdk.version='9.0.100'; Write-TestJson $p $j } -Doctor
    Assert-SelfTestDetection 'ambient NuGet' 'only nuget.org' { param($r) $p=Join-Path $r 'NuGet.Config'; $s=Get-Content -Raw $p; $s=$s.Replace('</packageSources>', '<add key="ambient" value="https://example.invalid/v3/index.json" /></packageSources>'); Set-Content -LiteralPath $p -Value $s } -Doctor
    Assert-SelfTestDetection 'unknown profile step' 'unknown step' { param($r) $p=Join-Path $r 'development/agent-workflow-profiles.json'; $j=Read-Json $p; $j.profiles.foundation.rootSteps=@($j.profiles.foundation.rootSteps)+@('unknown-step'); Write-TestJson $p $j }
    if (-not (@(Get-DoctorErrors -LinkerUnavailable) -match 'no admitted host linker found')) { throw 'doctor self-test did not detect a missing linker' }

    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    if ($profiles.profiles.'native-spine'.implemented -eq $false) {
        $nativeRejected = $false
        try { Invoke-Profile native-spine } catch { $nativeRejected = $_.Exception.Message -like 'NOT IMPLEMENTED:*' }
        if (-not $nativeRejected) { throw 'native-spine profile did not return NOT IMPLEMENTED before its routes were activated' }
    }
    & git -C $script:RepositoryRoot check-ignore -q '.buk/receipts/foundation/test.json'
    if ($LASTEXITCODE -ne 0) { throw '.buk receipt directory is not ignored' }
    $paths = Get-ProspectiveTrackedFiles
    $forward = Get-TrackedContentDigest $paths
    [array]::Reverse($paths)
    $reverse = Get-TrackedContentDigest $paths
    if ($forward -ne $reverse) { throw 'tracked-content digest depends on enumeration order' }
    $digestTestDirectory = Join-Path $script:RepositoryRoot '.buk/selftest'
    $digestTestPath = Join-Path $digestTestDirectory 'empty'
    New-Item -ItemType Directory -Force -Path $digestTestDirectory | Out-Null
    try {
        [IO.File]::WriteAllBytes($digestTestPath, [byte[]]@())
        $emptyDigest = Get-TrackedContentDigest @('.buk/selftest/empty')
        Remove-Item -LiteralPath $digestTestPath
        $missingDigest = Get-TrackedContentDigest @('.buk/selftest/empty')
        if ($emptyDigest -eq $missingDigest) { throw 'tracked-content digest does not distinguish missing from empty content' }
    }
    finally {
        Remove-GeneratedDirectory $digestTestDirectory (Join-Path $script:RepositoryRoot '.buk') 'selftest'
    }
    Test-HarnessState -WithCompiler:$WithCompiler
    Write-Host 'PASS harness-self-test'
}

function Invoke-Doctor {
    $errors = Get-DoctorErrors
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    $linker = Get-LinkerCommand
    Write-Host "PASS doctor: pwsh $($PSVersionTable.PSVersion); dotnet $(& dotnet --version); linker $($linker.Name)"
}

function Invoke-Truth {
    $errors = Get-TruthErrors
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    Write-Host 'PASS repository-truth structure (implementation/test sufficiency requires review and executed evidence)'
}

function Invoke-DiffCheck {
    & git -C $script:RepositoryRoot diff --check
    if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed' }
    & git -C $script:RepositoryRoot diff --cached --check
    if ($LASTEXITCODE -ne 0) { throw 'git diff --cached --check failed' }
    Write-Host 'PASS diff-check'
}

function Invoke-WorkspaceCommand([string] $Operation, [switch] $VerifyFormat, [switch] $LockedRestore, [string] $TestFilter) {
    $workspace = Assert-ImplementationWorkspace
    switch ($Operation) {
        'format' {
            Add-HarnessCommand 'dotnet' @('tool', 'restore')
            & dotnet tool restore *> $null
            if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed' }
            foreach ($relative in @('src', 'tests/Buk.Tests')) {
                $arguments = @('tool', 'run', 'fantomas', '--', (Join-Path $script:RepositoryRoot $relative))
                if ($VerifyFormat) { $arguments += '--check' }
                Add-HarnessCommand 'dotnet' $arguments
                & dotnet @arguments
                if ($LASTEXITCODE -ne 0) { throw "Fantomas failed for '$relative'" }
            }
        }
        'restore' {
            Add-HarnessCommand 'dotnet' @('tool', 'restore')
            & dotnet tool restore
            if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed' }
            $arguments = @('restore', $workspace)
            if ($LockedRestore) { $arguments += '--locked-mode' }
            Add-HarnessCommand 'dotnet' $arguments
            & dotnet @arguments
        }
        'build' { Invoke-VerifiedReleaseBuild $workspace }
        'test' {
            Ensure-ReleaseBuild
            $resultDirectory = Join-Path $script:RepositoryRoot ('.buk/test-results/' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path $resultDirectory | Out-Null
            $arguments = @('test', $workspace, '--configuration', 'Release', '--no-build', '--logger', 'trx', '--results-directory', $resultDirectory)
            if ($TestFilter) { $arguments += @('--filter', $TestFilter) }
            Add-HarnessCommand 'dotnet' $arguments
            & dotnet @arguments
            if ($LASTEXITCODE -ne 0) { throw 'dotnet test failed' }
            $result = Read-TestEvidence $resultDirectory $TestFilter
            $script:TestEvidence.Add($result)
            if ($Output) {
                $result.toolchain = Get-ToolchainReceipt
                $result.toolchainIdentity = Get-JsonIdentity $result.toolchain
                Write-HarnessJson $Output $result
            }
            Write-Host "PASS test-evidence: $($result.executed) executed, $($result.passed) passed, $($result.skipped) skipped"
        }
    }
    if ($LASTEXITCODE -ne 0) { throw "dotnet $Operation failed" }
}

function Test-Architecture([string] $Root = $script:RepositoryRoot) {
    $expected = @(
        'Buk.Base', 'Buk.SourceSyntax', 'Buk.Project', 'Buk.Semantics',
        'Buk.Mir', 'Buk.Codegen', 'Buk.Backend.Llvm', 'Buk.Compiler'
    )
    $rank = @{}
    for ($index = 0; $index -lt $expected.Count; $index++) { $rank[$expected[$index]] = $index }

    $projects = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Filter '*.fsproj' -File -Recurse)
    $names = @($projects.BaseName | Sort-Object)
    if (@(Compare-Object ($expected | Sort-Object) $names).Count -gt 0) {
        throw "production project set differs from architecture: $($names -join ', ')"
    }

    foreach ($project in $projects) {
        [xml] $xml = Get-Content -Raw -LiteralPath $project.FullName
        $compileItems = @($xml.Project.ItemGroup.Compile | Where-Object Include)
        if ($compileItems.Count -eq 0) { throw "empty placeholder production project '$($project.BaseName)'" }
        foreach ($item in $compileItems) {
            $sourcePath = Join-Path $project.DirectoryName $item.Include
            if (-not (Test-Path -LiteralPath $sourcePath)) { throw "missing compiled source '$sourcePath'" }
            $source = Get-Content -Raw -LiteralPath $sourcePath
            if ($source -notmatch '(?m)^\s*(type|module|let|namespace)\b') { throw "compiled source has no production behavior '$sourcePath'" }
        }

        foreach ($reference in @($xml.Project.ItemGroup.ProjectReference | Where-Object Include)) {
            $targetPath = [IO.Path]::GetFullPath((Join-Path $project.DirectoryName $reference.Include))
            $targetName = [IO.Path]::GetFileNameWithoutExtension($targetPath)
            if (-not $rank.ContainsKey($targetName)) { throw "unknown production project reference '$targetName' from '$($project.BaseName)'" }
            if ($rank[$targetName] -ge $rank[$project.BaseName]) { throw "illegal project direction '$($project.BaseName)' -> '$targetName'" }
        }

        $llvmReferences = @($xml.Project.ItemGroup.PackageReference | Where-Object { $_.Include -like 'LLVMSharp*' -or $_.Include -eq 'libLLVM' })
        if ($llvmReferences.Count -gt 0 -and $project.BaseName -ne 'Buk.Backend.Llvm') {
            throw "LLVMSharp dependency leaked into '$($project.BaseName)'"
        }
    }

    $sources = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Filter '*.fs' -File -Recurse)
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

    $bindingPath = Join-Path $Root 'src/Buk.Semantics/Binding.fs'
    $binding = Get-Content -Raw -LiteralPath $bindingPath
    if ($binding -match '(FunctionId|BodyId|TypeId|ModuleId)\.create') { throw 'binding assigns numeric semantic ID meaning instead of using SemanticContext' }
    $entryPointPath = Join-Path $Root 'src/Buk.Semantics/EntryPoint.fs'
    $entryPoint = if (Test-Path -LiteralPath $entryPointPath) { Get-Content -Raw -LiteralPath $entryPointPath } else { '' }
    if ($entryPoint -notmatch '(?m)^module\s+EntryPoint\s*=' -or $binding -notmatch '\bbindModule\b') { throw 'binding and executable entry policy are not separated' }
    if ($binding -match 'SEM099') { throw 'impossible binding state is represented as a user diagnostic' }
    if (($allSource -join "`n") -match 'TypeId\.value[^\r\n]*(?:=|<>)\s*1\b') { throw 'production assigns numeric meaning to TypeId outside SemanticContext' }
    Write-Host 'PASS architecture'
}

function New-ArchitectureTestRoot {
    $root = Join-Path ([IO.Path]::GetTempPath()) ('buk-architecture-' + [guid]::NewGuid().ToString('N'))
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot 'src') -File -Recurse | Where-Object { $_.Extension -in '.fs', '.fsproj' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }) {
        $relative = [IO.Path]::GetRelativePath($script:RepositoryRoot, $file.FullName)
        $destination = Join-Path $root $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
    return $root
}

function Assert-ArchitectureRejects([string] $Name, [string] $Expected, [scriptblock] $Mutation) {
    $root = New-ArchitectureTestRoot
    try {
        & $Mutation $root
        $rejected = $false
        try { Test-Architecture -Root $root } catch { $rejected = $_.Exception.Message -like "*$Expected*" }
        if (-not $rejected) { throw "architecture self-test '$Name' was not rejected as '$Expected'" }
    }
    finally {
        Remove-GeneratedDirectory $root ([IO.Path]::GetTempPath()) 'buk-architecture-*'
    }
}

function Test-ArchitectureSelfTest {
    Assert-ArchitectureRejects 'upward reference' 'illegal project direction' {
        param($root)
        $path = Join-Path $root 'src/Buk.Base/Buk.Base.fsproj'
        $content = Get-Content -Raw -LiteralPath $path
        Set-Content -LiteralPath $path -Encoding utf8NoBOM -Value $content.Replace('</Project>', '<ItemGroup><ProjectReference Include="..\Buk.Compiler\Buk.Compiler.fsproj" /></ItemGroup></Project>')
    }
    Assert-ArchitectureRejects 'LLVM leak' 'LLVMSharp dependency leaked' {
        param($root)
        $path = Join-Path $root 'src/Buk.Base/Buk.Base.fsproj'
        $content = Get-Content -Raw -LiteralPath $path
        Set-Content -LiteralPath $path -Encoding utf8NoBOM -Value $content.Replace('</Project>', '<ItemGroup><PackageReference Include="LLVMSharp" /></ItemGroup></Project>')
    }
    foreach ($owner in @('Parser', 'Backend', 'Loader')) {
        $mutation = {
            param($root)
            Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Primitives.fs') -Encoding utf8NoBOM -Value "`nmodule $owner =`n    let duplicate = true`n"
        }.GetNewClosure()
        Assert-ArchitectureRejects "second $owner" 'exactly one' $mutation

        $alternate = {
            param($root)
            Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Primitives.fs') -Encoding utf8NoBOM -Value "`nmodule Bootstrap$owner =`n    let duplicate = true`n"
        }.GetNewClosure()
        Assert-ArchitectureRejects "alternate $owner" 'alternate parser/backend/package owner' $alternate
    }
    Write-Host 'PASS architecture-self-test'
}

function Invoke-TestCategory([string] $Category) {
    Invoke-WorkspaceCommand test -TestFilter "Category=$Category"
}

function Invoke-NativeRun {
    Ensure-ReleaseBuild
    $manifest = Join-Path $script:RepositoryRoot 'tests/fixtures/native-spine/basic/buk.toml'
    $output = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot '.buk/native-spine'))
    $allowed = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot '.buk')).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not $output.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw "native output escaped .buk: $output" }
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
    New-Item -ItemType Directory -Path $output | Out-Null

    Invoke-BukCompiler @('build', $manifest, '--out', $output)
    $object = Join-Path $output $(if ($IsWindows) { 'native-spine-basic.obj' } else { 'native-spine-basic.o' })
    $executable = Join-Path $output $(if ($IsWindows) { 'native-spine-basic.exe' } else { 'native-spine-basic' })
    if (-not (Test-Path -LiteralPath $object)) { throw 'native object was not emitted' }
    if (-not (Test-Path -LiteralPath $executable)) { throw 'native executable was not linked' }
    Add-HarnessCommand $executable @()
    & $executable
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 42) { throw "generated Buk executable exited $exitCode, expected 42" }
    Write-Host 'PASS native-run: generated executable exit 42'
}

function Invoke-LinuxTest([string] $TestFilter) {
    if ($IsLinux) { throw 'linux-test must run from the host, not recursively inside its container' }
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'docker is required for linux-test' }

    $image = 'buk-linux-x64'
    $dockerfile = Join-Path $script:RepositoryRoot 'tools/docker/linux-x64.Dockerfile'
    Add-HarnessCommand 'docker' @('build', '--tag', $image, '--file', $dockerfile, $script:RepositoryRoot)
    & docker build --tag $image --file $dockerfile $script:RepositoryRoot
    if ($LASTEXITCODE -ne 0) { throw "linux image build failed with exit $LASTEXITCODE" }
    $imageIdentity = (& docker image inspect --format '{{.Id}}' $image | Select-Object -First 1)
    if ($LASTEXITCODE -ne 0 -or $imageIdentity -notmatch '^sha256:[0-9a-f]{64}$') { throw 'Linux image identity was not resolved' }

    $mount = "$($script:RepositoryRoot):/workspace"
    $authorityPackages = @('Buk.Std.Kernel', 'Buk.Std.Memory', 'Buk.Std.Runtime', 'Buk.Std.Sync', 'Buk.Std.Sys.Scheduling', 'Buk.Std.Sys.Sync.Mutex', 'Buk.Std.Sys.Sync.RwLock', 'Buk.Std.Sys.Threading', 'Buk.Std.Sys.Time')
    $common = @('run', '--rm', '--env', 'DOTNET_CLI_HOME=/tmp/dotnet', '--env', 'BUK_AUTHORITY_SIGNING_KEY=buk-linux-test-authority-v1', '--volume', 'buk-nuget:/tmp/dotnet/.nuget/packages', '--volume', $mount, '--workdir', '/workspace', $imageIdentity, 'pwsh', './tools/buk.ps1')

    try {
        foreach ($operation in @('restore', 'build')) {
            Add-HarnessCommand 'docker' (@($common) + @($operation))
            & docker @common $operation
            if ($LASTEXITCODE -ne 0) { throw "linux $operation failed with exit $LASTEXITCODE" }
        }

        Add-HarnessCommand 'docker' (@($common) + @('ffi-authorize', '-Manifest', 'lib/Std.Runtime/buk.toml', '-Package', ($authorityPackages -join ',')))
        & docker @common 'ffi-authorize' '-Manifest' 'lib/Std.Runtime/buk.toml' '-Package' ($authorityPackages -join ',')
        if ($LASTEXITCODE -ne 0) { throw "linux authority grant failed with exit $LASTEXITCODE" }

        $linuxEvidence = '.buk/test-results/linux-' + [guid]::NewGuid().ToString('N') + '.json'
        $arguments = @($common) + @('test', '-Output', $linuxEvidence)
        if ($TestFilter) { $arguments += @('-Filter', $TestFilter) }
        Add-HarnessCommand 'docker' $arguments
        & docker @arguments
        if ($LASTEXITCODE -ne 0) { throw "linux tests failed with exit $LASTEXITCODE" }
        $linuxResult = Read-Json (Join-Path $script:RepositoryRoot $linuxEvidence)
        if ($linuxResult.executed -le 0 -or $linuxResult.passed -ne $linuxResult.executed) { throw 'Linux test evidence is missing executed passing tests' }
        $linuxResult | Add-Member -NotePropertyName imageIdentity -NotePropertyValue $imageIdentity
        $script:TestEvidence.Add($linuxResult)
    }
    finally {
        Invoke-WorkspaceCommand restore
        Invoke-BukCompiler (@('authority', 'grant', 'lib/Std.Runtime/buk.toml') + $authorityPackages)
    }
}

function Invoke-NumericPolicyReport([string] $Mode) {
    if ($Mode -cnotin @('report', 'strict')) { throw 'numeric-policy profile requires report or strict mode' }
    $root = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot 'lib'))
    $path = Join-Path $script:RepositoryRoot ('.buk/numeric-policy/' + [Guid]::NewGuid().ToString('N') + '.json')
    $arguments = @('numeric-policy', $root, '--out', $path)
    if ($Mode -eq 'strict') { $arguments += '--strict' }
    Invoke-BukCompiler $arguments
    $report = Read-Json $path
    $script:NumericPolicyEvidence.Add([ordered]@{
        path = [IO.Path]::GetRelativePath($script:RepositoryRoot, $path).Replace('\', '/')
        sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        mode = $Mode; root = $root; inventoryIdentity = $report.inventoryIdentity
        compliant = $report.compliant; violations = $report.violations
    })
}

function Invoke-Step([string] $Step, [string] $NumericPolicyMode) {
    switch ($Step) {
        'doctor' { Invoke-Doctor }
        'truth' { Invoke-Truth }
        'design-reference-integrity' { Test-DocumentLinks }
        'stale-contracts' { Test-StaleContracts }
        'harness-self-test' { Test-Harness }
        'format-check' { Invoke-WorkspaceCommand format -VerifyFormat }
        'locked-restore' { Invoke-WorkspaceCommand restore -LockedRestore }
        'release-build' { Invoke-WorkspaceCommand build }
        'tests' { Invoke-WorkspaceCommand test }
        'architecture' { Test-Architecture; Test-ArchitectureSelfTest }
        'hir-verifier' { Invoke-TestCategory HIR }
        'mir-verifier' { Invoke-TestCategory MIR }
        'llvm-verifier' { Invoke-TestCategory LLVM }
        'native-run' { Invoke-NativeRun }
        'dogfood' { Invoke-TestCategory Dogfood }
        'linux-native' { Invoke-LinuxTest }
        'numeric-policy' { Invoke-NumericPolicyReport $NumericPolicyMode }
        'diff-check' { Invoke-DiffCheck }
        default { throw "NOT IMPLEMENTED: validation step '$Step' has no production route yet." }
    }
}

function Get-ToolchainReceipt {
    $linker = Get-LinkerCommand
    $linkerVersion = if ($linker) { (& $linker.Source (Get-LinkerVersionArgument $linker.Name) 2>$null | Select-Object -First 1) } else { $null }
    $kitRoot = if ($IsWindows -and ${env:ProgramFiles(x86)}) { Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/Lib' } else { $null }
    $kernel32 = if ($kitRoot -and (Test-Path -LiteralPath $kitRoot)) {
        Get-ChildItem -LiteralPath $kitRoot -Directory |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName 'um/x64/kernel32.lib' } |
            Where-Object { Test-Path -LiteralPath $_ } |
            Select-Object -First 1
    } else { $null }
    return [ordered]@{
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
        pwsh = $PSVersionTable.PSVersion.ToString()
        dotnet = (& dotnet --version | Select-Object -First 1)
        git = (& git --version | Select-Object -First 1)
        linker = if ($linker) { $linker.Name } else { $null }
        linkerVersion = $linkerVersion
        kernel32 = if ($kernel32) { [ordered]@{ path = $kernel32; sha256 = (Get-FileHash -LiteralPath $kernel32 -Algorithm SHA256).Hash } } else { $null }
    }
}

function Invoke-Profile([string] $Name, [switch] $EmitReceipt) {
    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    $profileData = $profiles.profiles.$Name
    if ($null -eq $profileData) { throw "unknown validation profile '$Name'" }
    if ($profileData.implemented -ne $true) { throw "NOT IMPLEMENTED: validation profile '$Name' is not runnable until its production workspace exists." }

    $identity = Get-HarnessIdentity
    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $toolchain = Get-ToolchainReceipt
    $toolchainIdentity = Get-JsonIdentity $toolchain
    $profileIdentity = Get-JsonIdentity $profileData
    $review = if ($EmitReceipt) { Read-ReviewEvidence $ReviewReport $Name $identity } else { $null }
    $results = [System.Collections.Generic.List[object]]::new()
    foreach ($step in @($profileData.rootSteps)) {
        $commandStart = $script:HarnessCommands.Count
        $testStart = $script:TestEvidence.Count
        $policyStart = $script:NumericPolicyEvidence.Count
        $stepStart = [DateTimeOffset]::UtcNow.ToString('O')
        Invoke-Step $step $profileData.numericPolicyMode
        $results.Add([ordered]@{
            step = $step; result = 'passed'; startedUtc = $stepStart
            completedUtc = [DateTimeOffset]::UtcNow.ToString('O')
            commands = @($script:HarnessCommands | Select-Object -Skip $commandStart)
            tests = @($script:TestEvidence | Select-Object -Skip $testStart)
            numericPolicy = @($script:NumericPolicyEvidence | Select-Object -Skip $policyStart)
        })
    }
    if ($EmitReceipt) {
        Assert-ReceiptTestEvidence $results
        Assert-ReceiptNumericPolicyEvidence $Name $results $identity.baseIdentity
        Assert-TruthEvidence $identity $review $results
        Assert-SameIdentity $identity (Get-HarnessIdentity)
        Assert-ReviewFiles $review
        if ($toolchainIdentity -ne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'toolchain changed during validation' }
        $digest = $identity.trackedContentDigest
        $receiptDirectory = Join-Path $script:RepositoryRoot ".buk/receipts/$Name"
        New-Item -ItemType Directory -Force -Path $receiptDirectory | Out-Null
        $receipt = [ordered]@{
            schemaVersion = 'buk.validation-receipt.v2'
            result = 'passed'
            profile = $Name
            profileIdentity = $profileIdentity
            trackedContentDigest = $digest
            treeIdentity = $identity.treeIdentity
            baseIdentity = $identity.baseIdentity
            review = $review
            toolchain = $toolchain
            toolchainIdentity = $toolchainIdentity
            platform = [ordered]@{ os = [Runtime.InteropServices.RuntimeInformation]::OSDescription; architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() }
            executedStepIds = @($profileData.rootSteps)
            configuredConditionalLanes = @($profileData.conditionalLanes)
            executedConditionalEvidence = @($results | Where-Object { $_.step -in @('native-run', 'dogfood', 'linux-native') })
            results = @($results)
            startedUtc = $startedUtc
            timestampUtc = [DateTimeOffset]::UtcNow.ToString('O')
        }
        $receiptPath = Join-Path $receiptDirectory "$($identity.baseIdentity)-$digest.json"
        Write-HarnessJson $receiptPath $receipt
        Write-Host "RECEIPT $receiptPath"
    }
}

try {
    Set-Location $script:RepositoryRoot
    switch ($Command) {
        'doctor' { Invoke-Doctor }
        'identity' {
            $identity = Get-HarnessIdentity
            if ($Check) {
                $null = Invoke-HarnessGit @('fetch', 'origin', 'refs/heads/main')
                $identity.remoteMain = (Invoke-HarnessGit @('rev-parse', 'FETCH_HEAD')).Trim()
                $identity.remoteHistory = Invoke-HarnessGit @('log', '-8', '--format=%H %s', $identity.remoteMain)
                $identity.commonBase = (Invoke-HarnessGit @('merge-base', 'HEAD', $identity.remoteMain)).Trim()
            }
            $identity.paths = @((Invoke-HarnessGit @('diff', '--name-only', '-z', $identity.baseIdentity, $identity.treeIdentity)).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
            $identity | ConvertTo-Json -Depth 8
        }
        'status' { Write-Output (Invoke-HarnessGit @('status', '--short', '--branch')) }
        'diff' { Write-Output (Invoke-HarnessGit @('diff', 'HEAD', (Get-ProspectiveTree), '--')) }
        'harness-test' {
            if ($WithCompiler) { Ensure-ReleaseBuild }
            Test-Harness -WithCompiler:$WithCompiler
        }
        'publish' { Invoke-ReviewedPublish $Receipt $Message }
        'sync' { Invoke-ReviewedSync $ReviewReport }
        'truth' { Invoke-Truth }
        'restore' { Invoke-WorkspaceCommand restore -LockedRestore:$Locked }
        'format' { Invoke-WorkspaceCommand format -VerifyFormat:$Check }
        'build' { Invoke-WorkspaceCommand build }
        'test' { Invoke-WorkspaceCommand test -TestFilter $Filter }
        'linux-test' { Invoke-LinuxTest -TestFilter $Filter }
        'resolve' {
            if (-not $Manifest) { throw 'resolve requires -Manifest <buk.toml>' }
            Invoke-BukCompiler @('resolve', $Manifest)
        }
        'package' {
            if (-not $Manifest -or -not $Output) { throw 'package requires -Manifest <buk.toml> -Output <archive.zip>' }
            Invoke-BukCompiler @('package', $Manifest, '--out', $Output)
        }
        'ffi-authorize' {
            if (-not $Manifest -or -not $Package) {
                throw 'ffi-authorize requires -Manifest <buk.toml> -Package <name>[,<name>...]'
            }
            $packages = $Package | ForEach-Object { $_ -split ',' } | Where-Object { $_ }
            $arguments = @('authority', 'grant')
            if ($Target) { $arguments += @('--target', $Target) }
            Invoke-BukCompiler ($arguments + @($Manifest) + $packages)
        }
        'numeric-policy' {
            $root = if ($SourceRoot) { $SourceRoot } else { Join-Path $script:RepositoryRoot 'lib' }
            if ($Check) {
                if (-not $Output) { throw 'numeric-policy -Check requires -Output <existing report.json>' }
                Invoke-BukCompiler @('numeric-policy', 'verify-inputs', $root, $Output) -RequireCurrentBuild
            }
            else {
                $report = if ($Output) { $Output } else { Join-Path $script:RepositoryRoot ('.buk/numeric-policy/' + [Guid]::NewGuid().ToString('N') + '.json') }
                $arguments = @('numeric-policy', $root, '--out', $report)
                if ($Strict) { $arguments += '--strict' }
                Invoke-BukCompiler $arguments
            }
        }
        'concurrency-map' {
            if (-not $Manifest) { throw 'concurrency-map requires -Manifest <buk.toml>' }
            Invoke-BukCompiler @('concurrency-map', $Manifest)
        }
        'check' {
            if (-not $Stage) { throw 'check requires -Stage S0 or S1' }
            if ($Stage -eq 'S0') {
                Invoke-Truth
                Invoke-WorkspaceCommand format -VerifyFormat
                Invoke-WorkspaceCommand restore
                Invoke-WorkspaceCommand build
                Invoke-TestCategory NativeSpine
            }
            else {
                Invoke-Doctor
                Invoke-Truth
                Test-Harness
                Invoke-WorkspaceCommand format -VerifyFormat
                Invoke-WorkspaceCommand restore -LockedRestore
                Invoke-WorkspaceCommand build
                Invoke-WorkspaceCommand test
                Test-Architecture
                Test-ArchitectureSelfTest
                Invoke-DiffCheck
            }
        }
        'validate' {
            if (-not $Profile) { throw 'validate requires a named implemented profile' }
            Invoke-Profile $Profile -EmitReceipt
        }
    }
}
catch {
    Write-Error $_.Exception.Message
    exit 1
}
