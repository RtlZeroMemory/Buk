#!/usr/bin/env pwsh
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('help', 'context', 'slice-start', 'slice-pr', 'land', 'clean', 'profile-step', 'doctor', 'truth', 'restore', 'format', 'build', 'test', 'linux-test', 'resolve', 'package', 'ffi-authorize', 'numeric-policy', 'concurrency-map', 'check', 'validate', 'identity', 'status', 'diff', 'harness-test', 'publish', 'sync', 'measure', 'design-reference-integrity', 'stale-contracts')]
    [string] $Command = 'help',

    [switch] $Check,

    [switch] $Locked,

    [string] $Filter,

    # xUnit Slice trait filter for test/linux-test (not a roadmap slice ID; see -SliceId).
    [string] $Slice,

    [switch] $FullSuite,

    # test: derive the filter from paths changed since merge-base(HEAD, origin/main).
    [switch] $Affected,

    # test -Affected: run the full suite when a changed code path has no affinity rule.
    [switch] $AllowFullSuite,

    # slice-start: roadmap slice identifier, e.g. S21.
    [string] $SliceId,

    # slice-pr: print the push/gh commands instead of executing them.
    [switch] $DryRun,

    # context: refresh origin/main before reporting.
    [switch] $Fetch,

    # clean: delete eligible directories (default is a dry run).
    [switch] $Apply,

    # clean: keep generated directories younger than this many hours.
    [ValidateRange(1, 876000)]
    [int] $RetentionHours = 72,

    # clean: also compute the size of eligible directories (walks every file).
    [switch] $Measure,

    # profile-step (internal): the isolated validation step to run.
    [string] $Step,

    [string] $Manifest,

    [string] $SourceRoot,

    [string] $Target,

    [switch] $Strict,

    [switch] $WithCompiler,

    [string[]] $Package,

    [string] $Output,

    [string] $BuildOut,

    [ValidateSet('native', 'session')]
    [string] $Mode,

    [ValidateSet('baseline', 'o2', 'o3', 'size', 'size-aggressive')]
    [string] $Optimization,

    [string] $ReviewReport,

    [string] $Receipt,

    [string] $Message,

    [ValidateSet('S0', 'S1')]
    [string] $Stage,

    # Must equal the profiles in development/agent-workflow-profiles.json (self-tested).
    [ValidateSet('foundation', 'stdlib-core', 'semantic-generics-interfaces', 'advanced-concurrency')]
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

# True only when $Root is the top level of a real Git work tree. Self-test roots
# carry an empty fake .git directory (Git then discovers an enclosing repository
# or none), so a matching top level is required before trusting Git enumeration.
function Test-GitWorkTreeRoot([string] $Root) {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return $false }
    try {
        $probe = (Invoke-HarnessGit @('rev-parse', '--is-inside-work-tree', '--show-toplevel') -Root $Root).Split("`n", [StringSplitOptions]::RemoveEmptyEntries)
    }
    catch { return $false }
    if ($probe.Count -ne 2 -or $probe[0].Trim() -cne 'true') { return $false }
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    return [string]::Equals([IO.Path]::GetFullPath($probe[1].Trim()).TrimEnd('\', '/'), [IO.Path]::GetFullPath($Root).TrimEnd('\', '/'), $comparison)
}

# Enumerates existing repository files with one of $Extensions. A real work tree
# uses Git's tracked plus unignored-untracked set (global excludes disabled, as in
# the settled identity), so ignored generated trees such as .buk/, artifacts/,
# bin/ and obj/ are never walked. Other roots use a filesystem walk that prunes
# those generated directories while descending and never follows reparse points.
# Both routes exclude any .git/.buk path segment relative to $Root.
function Get-RepositoryFiles([string] $Root, [string[]] $Extensions) {
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $wanted = [Collections.Generic.HashSet[string]]::new([string[]]$Extensions, [StringComparer]::OrdinalIgnoreCase)
    $excluded = '(^|/)\.(git|buk)(/|$)'
    $files = [Collections.Generic.List[IO.FileInfo]]::new()
    if (Test-GitWorkTreeRoot $rootPath) {
        $listing = Invoke-HarnessGit @('ls-files', '-z', '--cached', '--others', '--exclude-standard') -Root $rootPath
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($relative in $listing.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
            if (-not $seen.Add($relative) -or $relative -match $excluded) { continue }
            if (-not $wanted.Contains([IO.Path]::GetExtension($relative))) { continue }
            $full = [IO.Path]::GetFullPath((Join-Path $rootPath $relative))
            # Deleted tracked paths and gitlink directories are not file content.
            if ([IO.File]::Exists($full)) { $files.Add([IO.FileInfo]::new($full)) }
        }
        return $files
    }
    $pruned = [Collections.Generic.HashSet[string]]::new([string[]]@('.git', '.buk', 'bin', 'obj', 'artifacts'), [StringComparer]::OrdinalIgnoreCase)
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($rootPath))
    while ($pending.Count -gt 0) {
        $directory = $pending.Pop()
        try { $entries = @($directory.EnumerateFileSystemInfos()) } catch { continue }
        foreach ($entry in $entries) {
            if ($entry -is [IO.DirectoryInfo]) {
                if ($pruned.Contains($entry.Name) -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
                $pending.Push($entry)
            }
            elseif ($wanted.Contains($entry.Extension)) {
                $relative = [IO.Path]::GetRelativePath($rootPath, $entry.FullName).Replace('\', '/')
                if ($relative -notmatch $excluded) { $files.Add($entry) }
            }
        }
    }
    return $files
}

function Get-RepositoryTextFiles([string] $Root) {
    Get-RepositoryFiles $Root @('.md', '.json', '.ps1', '.toml', '.props', '.config')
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

function Test-DocumentLinks([string] $Root = $script:RepositoryRoot) {
    $errors = [Collections.Generic.List[string]]::new()
    $documents = @{}
    # .buk and other ignored generated trees are harness evidence and worker
    # state, not canonical docs; Get-RepositoryFiles never enumerates them.
    foreach ($file in Get-RepositoryFiles $Root @('.md')) {
        $relative = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        $documents[$file.FullName] = Get-DocumentStructure (Get-Content -Raw -LiteralPath $file.FullName) $relative $errors
    }
    foreach ($path in $documents.Keys) {
        $relative = [IO.Path]::GetRelativePath($Root, $path).Replace('\', '/')
        foreach ($match in [regex]::Matches($documents[$path].text, '\[[^\]\r\n]+\]\((?<target>[^)\r\n]+)\)')) {
            $target = $match.Groups['target'].Value.Trim()
            $target = [regex]::Replace($target, '\s+"[^"]*"$', '').Trim('<', '>')
            if ($target -match '^(?i:[a-z][a-z0-9+.-]*:|//)') { continue }
            $parts = $target.Split('#', 2)
            $filePart = [Uri]::UnescapeDataString($parts[0])
            if ($filePart -and $filePart -notmatch '(?i)(\.md|\.json|/)$') { continue }
            $resolved = if ($filePart) { [IO.Path]::GetFullPath((Join-Path (Split-Path $path -Parent) $filePart)) } else { $path }
            if (-not (Test-Path -LiteralPath $resolved)) {
                $errors.Add("broken Markdown link '$target' in '$relative'")
                continue
            }
            if ($parts.Count -gt 1 -and $parts[1] -and $resolved -match '(?i)\.md$') {
                $fragment = [Uri]::UnescapeDataString($parts[1])
                if (-not $documents.ContainsKey($resolved)) {
                    $errors.Add("unindexed Markdown heading target '$target' in '$relative'")
                }
                elseif (-not $documents[$resolved].anchors.Contains($fragment)) {
                    $errors.Add("broken Markdown heading '$target' in '$relative'")
                }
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

function Get-GeneratedTempParent {
    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($env:LOCALAPPDATA) { [void]$candidates.Add((Join-Path $env:LOCALAPPDATA 'Temp')) }
    if ($env:USERPROFILE) { [void]$candidates.Add((Join-Path $env:USERPROFILE 'AppData\Local\Temp')) }
    [void]$candidates.Add((Join-Path $script:RepositoryRoot 'artifacts/harness-tmp'))
    foreach ($parent in $candidates) {
        try {
            New-Item -ItemType Directory -Force -Path $parent | Out-Null
            $probe = Join-Path $parent ('buk-harness-probe-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Force -Path $probe | Out-Null
            Remove-Item -LiteralPath $probe -Recurse -Force -ErrorAction Stop
            return [IO.Path]::GetFullPath($parent)
        }
        catch { continue }
    }
    throw 'no writable harness temp directory'
}

function New-SelfTestRoot {
    $root = Join-Path (Get-GeneratedTempParent) ('buk-harness-' + [guid]::NewGuid().ToString('N'))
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
    if (-not (Test-Path -LiteralPath $resolved)) { return }
    $last = $null
    foreach ($attempt in 1..8) {
        try {
            Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            $last = $_
            Start-Sleep -Milliseconds ([Math]::Min(50 * [Math]::Pow(2, $attempt - 1), 1000))
        }
    }
    throw $last
}

# Removes one generated directory tree without traversing reparse points: a
# symlink/junction is deleted as a link and its target is never visited.
function Remove-TreeWithoutFollowing([IO.FileSystemInfo] $Entry) {
    if ($Entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        if ($IsWindows -and $Entry -is [IO.DirectoryInfo]) { [IO.Directory]::Delete($Entry.FullName, $false) }
        else { [IO.File]::Delete($Entry.FullName) }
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
        -not $parent.StartsWith($rootPath + [IO.Path]::DirectorySeparatorChar, $comparison)) {
        throw "unsafe generated-directory cleanup target '$resolved'"
    }
    $cursor = $parent
    while ($cursor.Length -gt $rootPath.Length) {
        if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint)) { throw "unsafe generated-directory cleanup parent is a link '$cursor'" }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
}

# Names referenced by any validation receipt: every test-results path component
# and every 32-hex token. Unreadable receipts abort cleanup (fail closed).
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
        if ($entry -is [IO.DirectoryInfo]) { $bytes += Get-TreeSize $entry } else { $bytes += $entry.Length }
    }
    return $bytes
}

# Garbage-collects generated test directories older than the retention window:
# children of .buk/test-artifacts, artifacts/tests and .buk/test-results, except
# test-results directories named by any receipt under .buk/receipts. Dry run by
# default (counts; sizes only with -Measure); -Apply deletes without following links.
function Invoke-ArtifactClean([string] $Root = $script:RepositoryRoot, [int] $RetentionHours = 72, [switch] $Apply, [switch] $Measure, [DateTime] $NowUtc = [DateTime]::UtcNow) {
    if ($RetentionHours -lt 1) { throw 'clean requires -RetentionHours of at least 1' }
    $cutoff = $NowUtc.AddHours(-$RetentionHours)
    $referenced = Get-ReceiptReferencedNames $Root
    $verb = if ($Apply) { 'apply' } else { 'dry-run' }
    Write-Host "CLEAN $verb (retention ${RetentionHours}h; cutoff $($cutoff.ToString('O')))"
    $summary = [Collections.Generic.List[object]]::new()
    $failures = [Collections.Generic.List[string]]::new()
    foreach ($relative in @('.buk/test-artifacts', 'artifacts/tests', '.buk/test-results')) {
        $parent = Join-Path $Root $relative
        $row = [ordered]@{ target = $relative; total = 0; eligible = [Collections.Generic.List[string]]::new(); protected = 0; bytes = $null; removed = 0 }
        $summary.Add($row)
        if (-not (Test-Path -LiteralPath $parent -PathType Container)) { Write-Host "  ${relative}: absent"; continue }
        foreach ($directory in [IO.DirectoryInfo]::new($parent).EnumerateDirectories()) {
            $row.total++
            if ($directory.LastWriteTimeUtc -ge $cutoff) { continue }
            if ($relative -eq '.buk/test-results' -and $referenced.Contains($directory.Name)) { $row.protected++; continue }
            $row.eligible.Add($directory.FullName)
        }
        if ($Measure) { $row.bytes = [long]0; foreach ($path in $row.eligible) { $row.bytes += Get-TreeSize ([IO.DirectoryInfo]::new($path)) } }
        $size = if ($Measure) { '{0:N1} MiB' -f ($row.bytes / 1MB) } else { 'size: pass -Measure' }
        Write-Host ("  {0}: {1} directories, {2} older than retention, {3} receipt-protected; {4}" -f $relative, $row.total, ($row.eligible.Count + $row.protected), $row.protected, $size)
        if (-not $Apply) { continue }
        foreach ($path in $row.eligible) {
            try {
                Assert-CleanTarget $path $parent $Root
                Remove-TreeWithoutFollowing ([IO.DirectoryInfo]::new($path))
                $row.removed++
            }
            catch { $failures.Add("${path}: $($_.Exception.Message)") }
        }
        Write-Host "  ${relative}: removed $($row.removed)"
    }
    if (-not $Apply) { Write-Host 'CLEAN dry run only; re-run with -Apply to delete the eligible directories.' }
    if ($failures.Count -gt 0) { throw ("clean could not remove $($failures.Count) directories:" + [Environment]::NewLine + ($failures -join [Environment]::NewLine)) }
    return $summary
}

function Test-ArtifactClean {
    $parent = Get-GeneratedTempParent
    $root = Join-Path $parent ('buk-harness-clean-' + [guid]::NewGuid().ToString('N'))
    try {
        $old = [DateTime]::UtcNow.AddDays(-10)
        $referenced = [guid]::NewGuid().ToString('N'); $unreferenced = [guid]::NewGuid().ToString('N'); $fresh = [guid]::NewGuid().ToString('N')
        $layout = @('.buk/test-artifacts/old-a/src', '.buk/test-artifacts/new-b', 'artifacts/tests/old-c/nested', ".buk/test-results/$referenced", ".buk/test-results/$unreferenced", ".buk/test-results/$fresh", '.buk/receipts/foundation', 'sentinel')
        foreach ($relative in $layout) { New-Item -ItemType Directory -Force -Path (Join-Path $root $relative) | Out-Null }
        [IO.File]::WriteAllText((Join-Path $root 'sentinel/keep.txt'), 'outside the clean targets')
        [IO.File]::WriteAllText((Join-Path $root '.buk/test-artifacts/old-a/src/main.buk'), 'module Old;')
        $readOnly = Join-Path $root 'artifacts/tests/old-c/nested/readonly.txt'
        [IO.File]::WriteAllText($readOnly, 'read-only generated output')
        [IO.File]::SetAttributes($readOnly, [IO.FileAttributes]::ReadOnly)
        $linked = $true
        try {
            $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
            New-Item -ItemType $linkType -Path (Join-Path $root 'artifacts/tests/old-c/link') -Target (Join-Path $root 'sentinel') -ErrorAction Stop | Out-Null
        }
        catch { $linked = $false; Write-Host "SKIP clean reparse-point case: $($_.Exception.Message)" }
        Write-HarnessJson (Join-Path $root '.buk/receipts/foundation/receipt.json') ([ordered]@{ results = @([ordered]@{ tests = @([ordered]@{ reports = @([ordered]@{ path = ".buk/test-results/$referenced/run.trx" }) }) }) })
        foreach ($relative in @('.buk/test-artifacts/old-a', 'artifacts/tests/old-c', ".buk/test-results/$referenced", ".buk/test-results/$unreferenced")) {
            [IO.Directory]::SetLastWriteTimeUtc((Join-Path $root $relative), $old)
        }
        $dry = Invoke-ArtifactClean -Root $root -Measure
        $counts = @($dry | ForEach-Object { "$($_.target)=$($_.eligible.Count)/$($_.protected)" }) -join ','
        if ($counts -cne '.buk/test-artifacts=1/0,artifacts/tests=1/0,.buk/test-results=1/1') { throw "clean dry run selected the wrong targets: $counts" }
        if (-not (Test-Path -LiteralPath (Join-Path $root '.buk/test-artifacts/old-a')) -or ($dry | Where-Object { $_.removed -ne 0 })) { throw 'clean dry run deleted a directory' }
        if (($dry | Where-Object target -EQ '.buk/test-artifacts').bytes -le 0) { throw 'clean -Measure reported no size' }
        $null = Invoke-ArtifactClean -Root $root -Apply
        foreach ($gone in @('.buk/test-artifacts/old-a', 'artifacts/tests/old-c', ".buk/test-results/$unreferenced")) {
            if (Test-Path -LiteralPath (Join-Path $root $gone)) { throw "clean -Apply retained '$gone'" }
        }
        foreach ($kept in @('.buk/test-artifacts/new-b', ".buk/test-results/$referenced", ".buk/test-results/$fresh", 'sentinel/keep.txt', '.buk/receipts/foundation/receipt.json')) {
            if (-not (Test-Path -LiteralPath (Join-Path $root $kept))) { throw "clean -Apply removed protected '$kept'" }
        }
        if ($linked -and [IO.File]::ReadAllText((Join-Path $root 'sentinel/keep.txt')) -cne 'outside the clean targets') { throw 'clean followed a reparse point' }
        Assert-HarnessRejects 'clean target outside parent' 'unsafe generated-directory cleanup target' { Assert-CleanTarget (Join-Path $root 'sentinel') (Join-Path $root 'artifacts/tests') $root }
        Assert-HarnessRejects 'clean nested target' 'unsafe generated-directory cleanup target' { Assert-CleanTarget (Join-Path $root '.buk/test-artifacts/new-b/x') (Join-Path $root '.buk/test-artifacts') $root }
        Assert-HarnessRejects 'clean parent escaping root' 'unsafe generated-directory cleanup target' { Assert-CleanTarget (Join-Path $parent 'x/y') (Join-Path $parent 'x') $root }
        if ($linked) {
            $linkedParent = Join-Path $root '.buk/linked-parent'
            New-Item -ItemType $linkType -Path $linkedParent -Target (Join-Path $root 'sentinel') | Out-Null
            Assert-HarnessRejects 'clean through linked parent' 'parent is a link' { Assert-CleanTarget (Join-Path $linkedParent 'keep') $linkedParent $root }
            Remove-TreeWithoutFollowing ([IO.DirectoryInfo]::new($linkedParent))
            if (-not (Test-Path -LiteralPath (Join-Path $root 'sentinel/keep.txt'))) { throw 'link removal followed its target' }
        }
        Assert-HarnessRejects 'clean zero retention' 'at least 1' { Invoke-ArtifactClean -Root $root -RetentionHours 0 }
    }
    finally { Remove-GeneratedDirectory $root $parent 'buk-harness-clean-*' }
}

function Assert-SelfTestDetection([string] $Name, [string] $Expected, [scriptblock] $Mutation, [switch] $Doctor) {
    $root = New-SelfTestRoot
    try {
        & $Mutation $root
        $errors = if ($Doctor) { Get-DoctorErrors -Root $root -PolicyOnly } else { Get-TruthErrors -Root $root }
        if (-not (@($errors) -match [regex]::Escape($Expected))) { throw "self-test '$Name' was not rejected as '$Expected': $($errors -join '; ')" }
    }
    finally { Remove-GeneratedDirectory $root (Get-GeneratedTempParent) 'buk-harness-*' }
}

# Enumeration self-test: the filesystem fallback prunes generated directories and
# the Git route admits tracked plus unignored-untracked files only. Both must
# still surface an ordinary broken link or stale path.
function Test-RepositoryEnumeration {
    $parent = Get-GeneratedTempParent
    $walkRoot = Join-Path $parent ('buk-harness-walk-' + [guid]::NewGuid().ToString('N'))
    try {
        foreach ($relative in @('.git', '.buk/evidence', 'artifacts/tests/x', 'src/A/bin/Release', 'src/A/obj', 'docs/nested')) {
            New-Item -ItemType Directory -Force -Path (Join-Path $walkRoot $relative) | Out-Null
        }
        foreach ($relative in @('.buk/evidence/g.md', 'artifacts/tests/x/g.md', 'src/A/bin/Release/g.md', 'src/A/obj/g.md')) {
            Set-Content -LiteralPath (Join-Path $walkRoot $relative) -Value '[generated](missing.md)'
        }
        Set-Content -LiteralPath (Join-Path $walkRoot 'docs/nested/kept.md') -Value '# Kept'
        $found = @(Get-RepositoryTextFiles $walkRoot | ForEach-Object { [IO.Path]::GetRelativePath($walkRoot, $_.FullName).Replace('\', '/') })
        if ($found.Count -ne 1 -or $found[0] -cne 'docs/nested/kept.md') { throw "filesystem enumeration did not prune generated trees: $($found -join ', ')" }
        Test-DocumentLinks -Root $walkRoot
        Set-Content -LiteralPath (Join-Path $walkRoot 'docs/nested/kept.md') -Value '[published](missing.md)'
        Assert-HarnessRejects 'fallback broken link' 'broken Markdown link' { Test-DocumentLinks -Root $walkRoot }
    }
    finally { Remove-GeneratedDirectory $walkRoot $parent 'buk-harness-walk-*' }

    $gitRoot = Join-Path $parent ('buk-harness-gitwalk-' + [guid]::NewGuid().ToString('N'))
    $priorFixture = $script:HarnessFixture
    try {
        New-Item -ItemType Directory -Path (Join-Path $gitRoot 'generated') | Out-Null
        $script:HarnessFixture = $true
        $null = Invoke-HarnessGit @('init', '--initial-branch=main') -Root $gitRoot
        if (-not (Test-GitWorkTreeRoot $gitRoot)) { throw 'real Git work tree root was not recognized' }
        if (Test-GitWorkTreeRoot (Join-Path $gitRoot 'generated')) { throw 'Git subdirectory was accepted as a work tree root' }
        [IO.File]::WriteAllText((Join-Path $gitRoot '.gitignore'), "generated/`n")
        foreach ($name in @('tracked.md', 'deleted.md', 'untracked.json', 'generated/ignored.md')) {
            [IO.File]::WriteAllText((Join-Path $gitRoot $name), ('docs/' + 'status'))
        }
        $null = Invoke-HarnessGit @('add', 'tracked.md', 'deleted.md') -Root $gitRoot
        Remove-Item -LiteralPath (Join-Path $gitRoot 'deleted.md')
        $found = @(Get-RepositoryTextFiles $gitRoot | ForEach-Object { [IO.Path]::GetRelativePath($gitRoot, $_.FullName).Replace('\', '/') } | Sort-Object)
        if (($found -join ',') -cne 'tracked.md,untracked.json') { throw "Git enumeration admitted the wrong file set: $($found -join ', ')" }
    }
    finally {
        $script:HarnessFixture = $priorFixture
        Remove-GeneratedDirectory $gitRoot $parent 'buk-harness-gitwalk-*'
    }
}

function Test-Harness([switch] $WithCompiler) {
    Assert-HarnessRejects 'implicit full suite' 'explicit Filter/Slice or -FullSuite' { Assert-TestSelection '' }
    Assert-HarnessRejects 'conflicting selectors' 'exclusively' { Assert-TestSelection 'Category=HIR' -FullSuite }
    Assert-TestSelection 'Category=HIR'
    Assert-TestSelection '' -FullSuite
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

    $linkRoot = Join-Path (Get-GeneratedTempParent) ('buk-harness-links-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path (Join-Path $linkRoot '.buk/evidence') | Out-Null
        Set-Content -LiteralPath (Join-Path $linkRoot '.buk/evidence/generated.md') -Value '[generated](missing.md)'
        Test-DocumentLinks -Root $linkRoot
        Set-Content -LiteralPath (Join-Path $linkRoot 'docs.md') -Value '[published](missing.md)'
        $rejected = $false
        try { Test-DocumentLinks -Root $linkRoot } catch { $rejected = $_.Exception.Message -like '*broken Markdown link*' }
        if (-not $rejected) { throw 'document-link self-test did not reject a broken published link' }
    }
    finally { Remove-GeneratedDirectory $linkRoot (Get-GeneratedTempParent) 'buk-harness-links-*' }
    Test-RepositoryEnumeration
    Test-ArtifactClean
    Test-TestAffinity
    Test-CommandHelp
    Test-ProfileSchedule
    Test-ConcurrentProfileStep
    Test-ArchitectureSelfTestCache
    Test-NumericPolicyReuse

    $documentRoot = Join-Path (Get-GeneratedTempParent) ('buk-harness-documents-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $documentRoot | Out-Null
        $targetPath = Join-Path $documentRoot 'target.md'
        $sourcePath = Join-Path $documentRoot 'source.md'
        $validTarget = @'
# Contract `T`
## Repeated
## Repeated
## Repeated-1
## Café
<a id="explicit-target"></a>
````text
# Ghost
[not a link](absent.md)
```
````
'@
        $validSource = @'
# Local
[same](#local)
[cross](target.md#contract-t)
[duplicate](target.md#repeated-1)
[collision](target.md#repeated-1-1)
[encoded](target.md#caf%C3%A9)
[explicit](target.md#explicit-target)
[external](https://example.invalid/absent.md#anything)
'@
        Set-Content -LiteralPath $targetPath -Value $validTarget
        Set-Content -LiteralPath $sourcePath -Value $validSource
        Test-DocumentLinks -Root $documentRoot
        $cases = @(
            @{ name = 'missing heading'; source = '[bad](target.md#missing)'; target = $validTarget; expected = '*broken Markdown heading*' },
            @{ name = 'same-file heading'; source = '[bad](#missing)'; target = $validTarget; expected = '*broken Markdown heading*' },
            @{ name = 'code heading cannot authenticate'; source = '[bad](target.md#ghost)'; target = $validTarget; expected = '*broken Markdown heading*' },
            @{ name = 'changed heading'; source = $validSource; target = $validTarget.Replace('# Contract `T`', '# Changed'); expected = '*broken Markdown heading*' },
            @{ name = 'unterminated fence'; source = '# Fine'; target = (@('```buk', '# Hidden') -join "`n"); expected = '*unterminated Markdown fence*' },
            @{ name = 'wrong closing marker'; source = '# Fine'; target = (@('~~~buk', '# Hidden', '```') -join "`n"); expected = '*unterminated Markdown fence*' }
        )
        foreach ($case in $cases) {
            Set-Content -LiteralPath $sourcePath -Value $case.source
            Set-Content -LiteralPath $targetPath -Value $case.target
            $rejected = $false
            try { Test-DocumentLinks -Root $documentRoot }
            catch { $rejected = $_.Exception.Message -like $case.expected }
            if (-not $rejected) { throw "documentation self-test did not detect '$($case.name)'" }
        }
    }
    finally { Remove-GeneratedDirectory $documentRoot (Get-GeneratedTempParent) 'buk-harness-documents-*' }

    Test-ProfileSet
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
    Test-Architecture
    Invoke-ArchitectureSelfTest
    Write-Host 'PASS harness-self-test'
}

# One row per routed command; help prints them grouped and the self-test keeps
# this table equal to the -Command ValidateSet.
$script:CommandHelp = @(
    @{ group = 'session'; command = 'context'; text = 'Session briefing: branch, origin/main, slice, review tier, affected tests, slice specs.'; example = 'context [-Fetch]' }
    @{ group = 'session'; command = 'slice-start'; text = 'Create ../Buk-worktrees/<id> on slice/<id> from fetched origin/main.'; example = 'slice-start -SliceId S21' }
    @{ group = 'session'; command = 'slice-pr'; text = 'Push the slice branch and open (or show) its draft PR.'; example = 'slice-pr [-DryRun]' }
    @{ group = 'session'; command = 'land'; text = 'Fast-forward origin/main to a validated slice branch (publication; never force).'; example = 'land -Receipt .buk/receipts/<profile>/<base>-<digest>.json' }
    @{ group = 'inner loop'; command = 'build'; text = 'Authoritative locked restore plus full Release rebuild and build stamp.'; example = 'build' }
    @{ group = 'inner loop'; command = 'test'; text = 'Run tests: -Affected (changed paths), -Filter/-Slice, or -FullSuite.'; example = 'test -Affected | test -Filter "Category=MIR"' }
    @{ group = 'inner loop'; command = 'format'; text = 'Format F# with the pinned Fantomas (-Check verifies only).'; example = 'format [-Check]' }
    @{ group = 'inner loop'; command = 'check'; text = 'Checkpoint: S0 (truth, format, incremental build, NativeSpine) or S1.'; example = 'check -Stage S0' }
    @{ group = 'gates'; command = 'validate'; text = 'S3: run one profile and emit the receipt for the reviewed identity.'; example = 'validate -Profile stdlib-core -ReviewReport .buk/reviews/<id>/review.json' }
    @{ group = 'gates'; command = 'publish'; text = 'Commit and push a validated local-main candidate.'; example = 'publish -Receipt <receipt.json> -Message "<outcome>"' }
    @{ group = 'gates'; command = 'sync'; text = 'Fast-forward local main to origin/main (reviewed candidate if dirty).'; example = 'sync [-ReviewReport <review.json>]' }
    @{ group = 'gates'; command = 'identity'; text = 'Print the candidate identity, changed paths and review tier.'; example = 'identity [-Check]' }
    @{ group = 'maintenance'; command = 'clean'; text = 'Dry-run (or -Apply) removal of old generated test directories.'; example = 'clean [-Apply] [-RetentionHours 72] [-Measure]' }
    @{ group = 'maintenance'; command = 'doctor'; text = 'Check toolchain, SDK pin, NuGet sources and linker.'; example = 'doctor' }
    @{ group = 'maintenance'; command = 'truth'; text = 'Check status ledgers, profiles and stale paths.'; example = 'truth' }
    @{ group = 'maintenance'; command = 'harness-test'; text = 'Run the harness, state and architecture self-tests.'; example = 'harness-test [-WithCompiler]' }
    @{ group = 'other'; command = 'help'; text = 'Show this command list (default).'; example = 'help' }
    @{ group = 'other'; command = 'profile-step'; text = 'Internal: run one admitted validation step in isolation (validate runs these concurrently with tests).'; example = 'profile-step -Step truth -Profile stdlib-core -Output .buk/steps/truth.json' }
    @{ group = 'other'; command = 'restore'; text = 'Restore tools and packages (-Locked uses lock files).'; example = 'restore [-Locked]' }
    @{ group = 'other'; command = 'linux-test'; text = 'Build and test inside the pinned Linux container.'; example = 'linux-test -Slice native' }
    @{ group = 'other'; command = 'resolve'; text = 'Resolve a package manifest with bukc.'; example = 'resolve -Manifest <buk.toml> [-Optimization o2]' }
    @{ group = 'other'; command = 'package'; text = 'Package a manifest into an archive.'; example = 'package -Manifest <buk.toml> -Output <archive.zip>' }
    @{ group = 'other'; command = 'ffi-authorize'; text = 'Grant FFI authority to packages.'; example = 'ffi-authorize -Manifest <buk.toml> -Package <name>' }
    @{ group = 'other'; command = 'numeric-policy'; text = 'Generate (or -Check verify) a numeric-policy report.'; example = 'numeric-policy [-Strict] [-Output <report.json>]' }
    @{ group = 'other'; command = 'concurrency-map'; text = 'Print the concurrency map of a manifest.'; example = 'concurrency-map -Manifest <buk.toml>' }
    @{ group = 'other'; command = 'status'; text = 'git status --short --branch.'; example = 'status' }
    @{ group = 'other'; command = 'diff'; text = 'Diff HEAD against the prospective tree.'; example = 'diff' }
    @{ group = 'other'; command = 'measure'; text = 'Measure native or session compilation.'; example = 'measure -Mode native -Manifest <buk.toml> -Output <sample.json>' }
    @{ group = 'other'; command = 'design-reference-integrity'; text = 'Check Markdown links and heading anchors.'; example = 'design-reference-integrity' }
    @{ group = 'other'; command = 'stale-contracts'; text = 'Check truth plus retired contract phrases.'; example = 'stale-contracts' }
)

function Show-Help {
    Write-Output 'Buk repository harness: pwsh ./tools/buk.ps1 <command> [options]'
    foreach ($group in @('session', 'inner loop', 'gates', 'maintenance', 'other')) {
        Write-Output ''
        Write-Output "${group}:"
        foreach ($row in @($script:CommandHelp | Where-Object { $_.group -eq $group })) {
            Write-Output ('  {0,-27} {1}' -f $row.command, $row.text)
            Write-Output ('  {0,-27}   e.g. pwsh ./tools/buk.ps1 {1}' -f '', $row.example)
        }
    }
}

# The -Profile ValidateSet and the profile ledger name the same set; every
# profile is implemented; the active rootProfile exists; and receipts of
# retired profiles stay readable JSON (they can no longer be published).
function Test-ProfileSet {
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $script:RepositoryRoot 'tools/buk.ps1'), [ref] $null, [ref] $null)
    $parameter = @($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Profile' })[0]
    $set = @($parameter.Attributes | Where-Object { $_.TypeName.Name -eq 'ValidateSet' })[0]
    $declared = @($set.PositionalArguments | ForEach-Object { $_.Value } | Sort-Object)
    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    $ledger = @($profiles.profiles.PSObject.Properties.Name | Sort-Object)
    if (($declared -join ',') -cne ($ledger -join ',')) { throw "-Profile ValidateSet differs from the profile ledger: $(@(Compare-Object $declared $ledger | ForEach-Object InputObject) -join ', ')" }
    foreach ($name in $ledger) { if ($profiles.profiles.$name.implemented -ne $true) { throw "profile '$name' is declared but not implemented" } }
    $project = Read-Json (Join-Path $script:RepositoryRoot 'status/project-state.json')
    if ($project.rootProfile -and $project.rootProfile -cnotin $ledger) { throw "project rootProfile '$($project.rootProfile)' is not a validation profile" }
    $receipts = Join-Path $script:RepositoryRoot '.buk/receipts'
    if (Test-Path -LiteralPath $receipts -PathType Container) {
        foreach ($directory in Get-ChildItem -LiteralPath $receipts -Directory | Where-Object { $_.Name -cnotin $ledger }) {
            foreach ($file in Get-ChildItem -LiteralPath $directory.FullName -Filter '*.json' -File | Select-Object -First 1) { $null = Read-Json $file.FullName }
        }
    }
}

function Test-CommandHelp {
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $script:RepositoryRoot 'tools/buk.ps1'), [ref] $null, [ref] $null)
    $parameter = @($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Command' })[0]
    $set = @($parameter.Attributes | Where-Object { $_.TypeName.Name -eq 'ValidateSet' })[0]
    $declared = @($set.PositionalArguments | ForEach-Object { $_.Value } | Sort-Object)
    $documented = @($script:CommandHelp | ForEach-Object { $_.command } | Sort-Object)
    if (($declared -join ',') -cne ($documented -join ',')) { throw "help table differs from the command set: $(@(Compare-Object $declared $documented | ForEach-Object InputObject) -join ', ')" }
}

# Session briefing on stdout. Reads Git state only (the prospective tree uses a
# temporary index that is removed); fetches origin main only with -Fetch.
function Invoke-Context([switch] $Fetch) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $branch = Get-CurrentBranch
    $head = (Invoke-HarnessGit @('log', '-1', '--format=%h %s')).Trim()
    $remote = if ($Fetch) { Update-OriginMain } else { Get-OriginMainTip }
    $status = @((Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all')).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries) | Where-Object { $_ -match '^[ MADRCU?!]{2} ' })
    Write-Output "root        $($script:RepositoryRoot)"
    Write-Output "branch      $(if ($branch) { $branch } else { '(detached)' })"
    Write-Output "HEAD        $head"
    Write-Output "worktree    $(if ($status.Count) { "dirty ($($status.Count) entries)" } else { 'clean' })"
    if (-not $remote) {
        Write-Output 'origin/main unknown (no refs/remotes/origin/main; run context -Fetch)'
    }
    else {
        $counts = (Invoke-HarnessGit @('rev-list', '--left-right', '--count', "HEAD...$remote")).Trim() -split '\s+'
        $age = (Invoke-HarnessGit @('log', '-1', '--format=%cr', $remote)).Trim()
        Write-Output "origin/main $($remote.Substring(0, 12)) ($(if ($Fetch) { 'fetched now' } else { 'last fetch; -Fetch refreshes' }); committed $age); ahead $($counts[0]), behind $($counts[1])"
    }
    $slice = if ($branch) { Get-ActiveSlice $branch } else { $null }
    Write-Output "slice       $(if ($slice) { "$($slice.id) ($($slice.branch); spec $($slice.spec))" } else { 'none' })"
    if ($remote) {
        $changes = Get-BranchChangedPaths
        $tier = Get-ReviewTier $changes.paths
        Write-Output "changes     $($changes.paths.Count) paths vs merge-base $($changes.base.Substring(0, 12))"
        foreach ($path in @($changes.paths | Select-Object -First 40)) { Write-Output "            $path" }
        if ($changes.paths.Count -gt 40) { Write-Output "            ... $($changes.paths.Count - 40) more" }
        Write-Output "review tier $(if ($changes.paths.Count) { "$tier (reviewers: A=1, B=1+preReview, C=3)" } else { 'none (no changes)' })"
        $selection = Get-AffectedTestSelection $changes.paths (Read-TestAffinity)
        $wide = @($selection.fullSuite) + @($selection.unmapped | ForEach-Object { "$_ (unmapped)" })
        $affected = if ($wide.Count) { "full suite required (-AllowFullSuite): $($wide -join '; ')" } elseif ($selection.filter) { $selection.filter } else { 'no affected tests' }
        Write-Output "affected    $affected"
    }
    $specDirectory = Join-Path $script:RepositoryRoot 'roadmap/slices'
    if (Test-Path -LiteralPath $specDirectory -PathType Container) {
        $specs = @(Get-ChildItem -LiteralPath $specDirectory -Filter '*.md' -File | Sort-Object Name)
        Write-Output "slice specs $($specs.Count) in roadmap/slices"
        foreach ($spec in $specs) {
            $heading = Get-FirstMarkdownHeading $spec.FullName
            Write-Output ('            {0,-28} {1}' -f $spec.BaseName, $(if ($heading) { $heading } else { '' }))
        }
    }
    Write-Output "context     $([math]::Round($timer.Elapsed.TotalMilliseconds))ms"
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
    # A clean slice branch's candidate is its committed diff, which the worktree
    # checks above cannot see.
    $slice = Get-SliceBranchContext
    if ($slice) {
        & git -C $script:RepositoryRoot diff --check $slice.base HEAD
        if ($LASTEXITCODE -ne 0) { throw 'git diff --check of the slice branch failed' }
    }
    Write-Host 'PASS diff-check'
}

function Assert-TestSelection([string] $TestFilter, [switch] $FullSuite, [switch] $Affected) {
    if ($Affected) {
        if ($TestFilter -or $FullSuite) { throw 'test -Affected is exclusive with -Filter/-Slice/-FullSuite' }
        return
    }
    if ($FullSuite -eq [bool]$TestFilter) { throw 'test requires an explicit Filter/Slice or -FullSuite, exclusively (or -Affected)' }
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
        if ($null -eq $rule.filters -or @($rule.filters).Count -eq 0) { throw "test affinity rule '$($rule.pattern)' has no filters" }
        foreach ($fragment in @($rule.filters)) {
            if ($fragment -isnot [string] -or $fragment -cnotmatch '^(Slice|Category)=[A-Za-z0-9_.-]+$') { throw "invalid test affinity fragment '$fragment'" }
        }
    }
    return $affinity
}

# Maps changed paths to one xUnit filter. Every matching rule contributes its
# fragments (joined with '|'); a path matching no rule is a declared no-test path
# or unmapped. Full-suite rules and unmapped paths cannot be narrowed. Matching
# is case-sensitive like Git paths, so a case variant is unmapped, not skipped.
function Get-AffectedTestSelection([string[]] $Paths, $Affinity) {
    $fragments = [Collections.Generic.List[string]]::new()
    $unmapped = [Collections.Generic.List[string]]::new()
    $fullSuite = [Collections.Generic.List[string]]::new()
    $noTest = [Collections.Generic.List[string]]::new()
    foreach ($path in @($Paths)) {
        $matched = $false
        foreach ($rule in @($Affinity.rules)) {
            if ($path -cnotmatch $rule.pattern) { continue }
            $matched = $true
            if ($rule.fullSuite -eq $true) { $fullSuite.Add("$path ($($rule.reason))") }
            foreach ($fragment in @($rule.filters | Where-Object { $null -ne $_ })) { if (-not $fragments.Contains($fragment)) { $fragments.Add($fragment) } }
        }
        if ($matched) { continue }
        if (@($Affinity.noTests | Where-Object { $path -cmatch $_.pattern }).Count -gt 0) { $noTest.Add($path) } else { $unmapped.Add($path) }
    }
    return [ordered]@{ filter = ($fragments -join '|'); fragments = @($fragments); fullSuite = @($fullSuite); unmapped = @($unmapped); noTest = @($noTest) }
}

# test -Affected: paths changed since merge-base(HEAD, origin/main) (including
# uncommitted and untracked work) select the filter; documentation-only work
# runs nothing; unnarrowable code requires -AllowFullSuite.
function Invoke-AffectedTests([switch] $AllowFullSuite) {
    $changes = Get-BranchChangedPaths
    $selection = Get-AffectedTestSelection $changes.paths (Read-TestAffinity)
    Write-Host "AFFECTED $(@($changes.paths).Count) changed paths vs merge-base $($changes.base)"
    $wide = @($selection.fullSuite) + @($selection.unmapped | ForEach-Object { "$_ (no rule in development/test-affinity.json)" })
    if ($wide.Count -gt 0) {
        if (-not $AllowFullSuite) {
            throw ("test -Affected cannot narrow these changed paths; add an affinity rule or pass -AllowFullSuite:" + [Environment]::NewLine + '  ' + ($wide -join ([Environment]::NewLine + '  ')))
        }
        Write-Host "AFFECTED full suite (-AllowFullSuite): $($wide -join '; ')"
        Invoke-WorkspaceCommand test -FullSuite
    }
    elseif (-not $selection.filter) {
        Write-Host 'AFFECTED no affected tests (only documentation, roadmap, status, policy or harness paths changed)'
    }
    else {
        Write-Host "AFFECTED filter: $($selection.filter)"
        Invoke-WorkspaceCommand test -TestFilter $selection.filter
    }
}

# Affinity self-test: the live map is well formed, names only existing traits,
# narrows every test file, and classifies representative paths.
function Test-TestAffinity {
    $affinity = Read-TestAffinity
    $traits = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $testDirectory = Join-Path $script:RepositoryRoot 'tests/Buk.Tests'
    foreach ($file in Get-ChildItem -LiteralPath $testDirectory -Filter '*.fs' -File) {
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($file.FullName), 'Trait\(\s*"(?<name>Slice|Category)"\s*,\s*"(?<value>[^"]+)"\s*\)')) {
            [void] $traits.Add("$($match.Groups['name'].Value)=$($match.Groups['value'].Value)")
        }
    }
    foreach ($fragment in @($affinity.rules | ForEach-Object { $_.filters } | Where-Object { $null -ne $_ })) {
        if (-not $traits.Contains($fragment)) { throw "test affinity names a trait no test declares: $fragment" }
    }
    foreach ($file in Get-ChildItem -LiteralPath $testDirectory -Filter '*Tests.fs' -File) {
        $selection = Get-AffectedTestSelection @("tests/Buk.Tests/$($file.Name)") $affinity
        if (-not $selection.filter -or $selection.unmapped.Count -or $selection.fullSuite.Count) { throw "test file has no narrowing affinity rule: $($file.Name)" }
    }
    foreach ($case in @(
        @{ paths = @('roadmap/plan.md', 'language/ownership.md', 'status/stdlib-capabilities.json', 'tools/buk.ps1', 'development/test-affinity.json'); filter = ''; wide = 0 },
        @{ paths = @('lib/Std.Runtime/src/runtime.buk'); includes = 'Slice=runtime'; wide = 0 },
        @{ paths = @('src/Buk.Backend.Llvm/LlvmModule.fs'); includes = 'Category=LLVM'; wide = 0 },
        @{ paths = @('status/compiler-primitives.json'); filter = 'Slice=architecture'; wide = 0 },
        @{ paths = @('tests/Buk.Tests/QueryTests.fs', 'roadmap/plan.md'); filter = 'Slice=query'; wide = 0 },
        @{ paths = @('global.json'); wide = 1 },
        @{ paths = @('lib/Std.Kernel/src/kernel.buk'); wide = 1 },
        @{ paths = @('unknown/code.fs'); wide = 1 },
        @{ paths = @('SRC/Buk.Mir/MirLowering.fs'); wide = 1 }
    )) {
        $selection = Get-AffectedTestSelection $case.paths $affinity
        $wide = $selection.fullSuite.Count + $selection.unmapped.Count
        if ($wide -ne $case.wide -or ($case.ContainsKey('filter') -and $selection.filter -cne $case.filter) -or
            ($case.includes -and $case.includes -cnotin $selection.fragments)) { throw "test affinity misclassified '$($case.paths -join ', ')': filter '$($selection.filter)', wide $wide" }
    }
    Assert-HarnessRejects 'affected with filter' 'exclusive with -Filter/-Slice/-FullSuite' { Assert-TestSelection 'Slice=native' -Affected }
    Assert-HarnessRejects 'affected with full suite' 'exclusive with -Filter/-Slice/-FullSuite' { Assert-TestSelection '' -FullSuite -Affected }
    Assert-TestSelection '' -Affected
}

function Invoke-WorkspaceCommand([string] $Operation, [switch] $VerifyFormat, [switch] $LockedRestore, [string] $TestFilter, [switch] $FullSuite) {
    $workspace = Assert-ImplementationWorkspace
    switch ($Operation) {
        'format' {
            $toolArguments = @('tool', 'restore', '--configfile', (Join-Path $script:RepositoryRoot 'NuGet.Config'))
            Add-HarnessCommand 'dotnet' $toolArguments
            & dotnet @toolArguments *> $null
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
            $config = Join-Path $script:RepositoryRoot 'NuGet.Config'
            if ((Invoke-TimedDotnet @('tool', 'restore', '--configfile', $config) 'tool restore') -ne 0) { throw 'dotnet tool restore failed' }
            $arguments = @('restore', $workspace, '--configfile', $config)
            if ($LockedRestore) { $arguments += '--locked-mode' }
            if ((Invoke-TimedDotnet $arguments 'workspace restore') -ne 0) { throw 'dotnet restore failed' }
        }
        'build' { Invoke-VerifiedReleaseBuild $workspace }
        'test' {
            Assert-TestSelection $TestFilter -FullSuite:$FullSuite
            Ensure-ReleaseBuild
            $runBefore = Get-TestRunIdentity
            $resultDirectory = Join-Path $script:RepositoryRoot ('.buk/test-results/' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path $resultDirectory | Out-Null
            $arguments = @('test', $workspace, '--configuration', 'Release', '--no-build', '--logger', 'trx', '--results-directory', $resultDirectory)
            if ($TestFilter) { $arguments += @('--filter', $TestFilter) }
            $testExit = Invoke-TimedDotnet $arguments 'selected test execution'
            Assert-TestRunIdentity $runBefore
            if ($testExit -ne 0) { throw 'dotnet test failed' }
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
function Get-ArchitectureCode([string] $Source, [switch] $KeepNativeLibraryStrings, [ref] $Cursor = ([ref] 0), [int] $ClosingBraces = 0) {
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
                        [void] $result.Append((Get-ArchitectureCode $Source -KeepNativeLibraryStrings:$KeepNativeLibraryStrings -Cursor $hole -ClosingBraces $arity))
                        $position = $hole.Value
                    }
                    continue
                }
                [void] $result.Append($(if ($Source[$position] -in "`r", "`n") { $Source[$position] } else { ' ' }))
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
        [void] $result.Append($(if ($comment -or -not $libraryLiteral) { [regex]::Replace($token, '[^\r\n]', ' ') } else { $token }))
        $position = $start + $token.Length
    }
    $Cursor.Value = $position
    return $result.ToString()
}

function Test-Architecture([string] $Root = $script:RepositoryRoot, $PreviousArchitecture) {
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
    # Finite R11 spelling checks use masked live code, not a semantic dependency parser.
    # Signatures/compiler checks own inferred types and constructor visibility.
    foreach ($path in $compiled) {
        if ([IO.Path]::GetFileNameWithoutExtension($path) -cin @('BodyBindingServices', 'MirCore')) {
            throw "displaced compiler owner path '$path'"
        }
        $code = Get-ArchitectureCode (Get-Content -Raw -LiteralPath (Join-Path $Root $path))
        if ($code -cmatch '\b(?:BodyBindingServices|MirCore)\b') { throw "displaced compiler owner reference in '$path'" }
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

# Inputs of Test-ArchitectureSelfTest: both harness scripts and every file
# New-ArchitectureTestRoot copies (production F# sources/projects outside
# bin/obj, the architecture ledger and the documentation source inventory).
function Get-ArchitectureSelfTestInputs {
    $paths = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($relative in @('tools/buk.ps1', 'tools/harness-state.ps1', 'status/compiler-architecture.json', 'roadmap/compiler-modularization/source-inventory.json')) { [void] $paths.Add($relative) }
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot 'src') -File -Recurse | Where-Object { $_.Extension -in '.fs', '.fsi', '.fsproj' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }) {
        [void] $paths.Add([IO.Path]::GetRelativePath($script:RepositoryRoot, $file.FullName).Replace('\', '/'))
    }
    return @($paths)
}

function Get-ArchitectureSelfTestKey {
    return Get-JsonIdentity ([ordered]@{
        schemaVersion = 'buk.architecture-selftest.v1'
        pwsh = $PSVersionTable.PSVersion.ToString()
        platform = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        inputs = Get-TrackedContentDigest (Get-ArchitectureSelfTestInputs)
    })
}

# The architecture self-test mutates ~46 copies of src; its outcome is a pure
# function of the key inputs. A passing run is recorded under .buk for its key
# (recomputed after the run and recorded only if unchanged) and an identical key
# reuses it. The cache hit/miss is recorded as a harness command of the step.
function Invoke-ArchitectureSelfTest {
    $key = Get-ArchitectureSelfTestKey
    $marker = Join-Path $script:RepositoryRoot ".buk/architecture-selftest/$key.json"
    Add-HarnessCommand 'harness' @('architecture-self-test', $key)
    $record = $script:HarnessCommands[$script:HarnessCommands.Count - 1]
    if (Test-Path -LiteralPath $marker -PathType Leaf) {
        $record['reason'] = 'cache hit: identical harness and fixture inputs passed before'
        Write-Host "PASS architecture-self-test (cache hit $key)"
        return
    }
    $record['reason'] = 'cache miss: executed'
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Test-ArchitectureSelfTest
    $record['elapsedMilliseconds'] = $timer.Elapsed.TotalMilliseconds
    if ((Get-ArchitectureSelfTestKey) -eq $key) {
        Write-HarnessJson $marker ([ordered]@{ schemaVersion = 'buk.architecture-selftest.v1'; key = $key; passedUtc = [DateTimeOffset]::UtcNow.ToString('O') })
    }
}

function New-ArchitectureTestRoot {
    $root = Join-Path (Get-GeneratedTempParent) ('buk-architecture-' + [guid]::NewGuid().ToString('N'))
    $files = @(Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot 'src') -File -Recurse | Where-Object { $_.Extension -in '.fs', '.fsi', '.fsproj' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    $files += @(Get-Item -LiteralPath (Join-Path $script:RepositoryRoot 'status/compiler-architecture.json'), (Join-Path $script:RepositoryRoot 'roadmap/compiler-modularization/source-inventory.json'))
    foreach ($file in $files) {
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
        try { Test-Architecture -Root $root -PreviousArchitecture (Read-Json (Join-Path $script:RepositoryRoot 'status/compiler-architecture.json')) } catch { $rejected = $_.Exception.Message -like "*$Expected*"; if (-not $rejected) { throw } }
        if (-not $rejected) { throw "architecture self-test '$Name' was not rejected as '$Expected'" }
    }
    finally {
        Remove-GeneratedDirectory $root (Get-GeneratedTempParent) 'buk-architecture-*'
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
    Assert-ArchitectureRejects 'unclassified source' 'unclassified production source' {
        param($root)
        Set-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Unclassified.fs') -Value 'module Unclassified'
    }
    Assert-ArchitectureRejects 'unclassified compile item' 'unclassified compiled source' {
        param($root)
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let value = 0'
        $path = Join-Path $root 'status/compiler-architecture.json'
        $ledger = Read-Json $path
        $ledger.implementationGroups[0].files = @($ledger.implementationGroups[0].files | Where-Object { $_ -ne 'src/Buk.Base/Fixture.fs' })
        Write-TestJson $path $ledger
    }
    Assert-ArchitectureRejects 'duplicate group owner' 'duplicate or missing implementation group owner' {
        param($root)
        $path = Join-Path $root 'status/compiler-architecture.json'
        $ledger = Read-Json $path
        $ledger.implementationGroups[1].id = $ledger.implementationGroups[0].id
        Write-TestJson $path $ledger
    }
    Assert-ArchitectureRejects 'ledger order differs' 'implementation group compile order differs' {
        param($root)
        $path = Join-Path $root 'status/compiler-architecture.json'
        $ledger = Read-Json $path
        [array]::Reverse($ledger.implementationGroups[0].files)
        Write-TestJson $path $ledger
    }
    Assert-ArchitectureRejects 'duplicate file family' 'duplicate implementation file owner' {
        param($root)
        $path = Join-Path $root 'status/compiler-architecture.json'
        $ledger = Read-Json $path
        $ledger.implementationGroups[1].files += $ledger.implementationGroups[0].files[0]
        Write-TestJson $path $ledger
    }
    Assert-ArchitectureRejects 'upward group permission' 'upward or unknown group permission' {
        param($root)
        $path = Join-Path $root 'status/compiler-architecture.json'
        $ledger = Read-Json $path
        $ledger.implementationGroups[0].uses = @('host')
        Write-TestJson $path $ledger
    }
    Assert-ArchitectureRejects 'LLVM type outside backend' 'LLVM native type leaked' {
        param($root)
        Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Primitives.fs') -Value 'type LeakedHandle = LLVMValueRef'
    }
    Assert-ArchitectureRejects 'direct native import outside backend' 'LLVM native type leaked' {
        param($root)
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fs' 'module Fixture = [<System.Runtime.InteropServices.DllImport("libLLVM", EntryPoint = "LLVMContextCreate")>] extern nativeint CreateContext()'
    }
    Assert-ArchitectureRejects 'native type in interpolation expression' 'LLVM native type leaked' {
        param($root)
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let description = $"{Unchecked.defaultof<LLVMSharp.Interop.LLVMValueRef>}"'
    }
    Assert-ArchitectureRejects 'moved binder allocates IDs' 'binding assigns numeric semantic ID' {
        param($root)
        Add-ArchitectureFixtureSource $root 'binding' 'src/Buk.Semantics/Binding/Fixture.fs' 'module Fixture = let allocate () = TypeId.create 2'
    }
    Assert-ArchitectureRejects 'new source needs documentation' 'compiler source lacks maintainer overview' {
        param($root)
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let value = 0'
    }
    Assert-ArchitectureRejects 'changed baseline hash' 'compiler documentation exemption grew or changed' {
        param($root)
        $path = Join-Path $root 'status/compiler-architecture.json'
        $ledger = Read-Json $path
        $ledger.documentationRatchet.exemptions += [pscustomobject]@{ path = 'src/Buk.Base/Fixture.fs'; sha256 = ('0' * 64) }
        Write-TestJson $path $ledger
    }
    Assert-ArchitectureRejects 'missing signature' 'missing compiled source' {
        param($root)
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fsi' 'module Fixture'
        Remove-Item -LiteralPath (Join-Path $root 'src/Buk.Base/Fixture.fsi')
    }
    Assert-ArchitectureRejects 'signature order' 'signature must immediately precede implementation' {
        param($root)
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fsi' 'module Fixture'
    }
    foreach ($shaping in @('item-condition', 'group-condition', 'remove')) {
        $mutation = {
            param($root)
            Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fsi' 'module Fixture'
            Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fs' 'module Fixture = let value = 0'
            $path = Join-Path $root 'src/Buk.Base/Buk.Base.fsproj'
            $source = Get-Content -Raw -LiteralPath $path
            $source = switch ($shaping) {
                'item-condition' { $source.Replace('<Compile Include="Fixture.fsi"', '<Compile Condition="false" Include="Fixture.fsi"') }
                'group-condition' { $source.Replace('<ItemGroup><Compile Include="Fixture.fsi"', '<ItemGroup Condition="false"><Compile Include="Fixture.fsi"') }
                'remove' { $source.Replace('</Project>', '<ItemGroup><Compile Remove="Fixture.fsi" /></ItemGroup></Project>') }
            }
            Set-Content -LiteralPath $path -Value $source -Encoding utf8NoBOM
        }.GetNewClosure()
        Assert-ArchitectureRejects "signature $shaping" 'production compile items must be unconditional literal Includes' $mutation
    }
    foreach ($owner in @('BodyBindingServices', 'MirCore')) {
        $mutation = {
            param($root)
            Add-ArchitectureFixtureSource $root 'base' "src/Buk.Base/$owner.fs" 'module Fixture = let value = 0'
        }.GetNewClosure()
        Assert-ArchitectureRejects "displaced $owner path" 'displaced compiler owner path' $mutation
        $mutation = {
            param($root)
            Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Primitives.fs') -Value "let displacedOwner = $owner.value"
        }.GetNewClosure()
        Assert-ArchitectureRejects "displaced $owner reference" 'displaced compiler owner reference' $mutation
    }
    foreach ($route in @(
        'let recovered = Buk.Semantics.Ffi.scalarLayout target scalar',
        'let recovered = Ffi . scalarLayout target scalar',
        "open Buk.Semantics.Ffi`nlet recovered = scalarLayout target scalar",
        "open Ffi`nlet recovered = scalarLayout target scalar",
        'let recovered = $"{Ffi.scalarLayout target scalar}"'
    )) {
        $mutation = {
            param($root)
            Add-Content -LiteralPath (Join-Path $root 'src/Buk.Backend.Llvm/LlvmTypes.fs') -Value $route
        }.GetNewClosure()
        Assert-ArchitectureRejects "backend scalar route $route" 'backend semantic scalar recovery' $mutation
    }
    foreach ($helper in @('structuredOutcomeShape', 'structuredScopeShape', 'structuredChildShape', 'structuredScopeShapeFor')) {
        $mutation = {
            param($root)
            Add-Content -LiteralPath (Join-Path $root 'src/Buk.Backend.Llvm/LlvmConcurrency.fs') -Value "let recovered = $helper unit value"
        }.GetNewClosure()
        Assert-ArchitectureRejects "backend displaced $helper" 'displaced backend structured shape helper' $mutation
    }
    foreach ($owner in @('LlvmModule', 'LlvmLowering')) {
        foreach ($annotation in @('CodegenUnit', 'Buk.Codegen.CodegenUnit')) {
            $mutation = {
                param($root)
                Add-Content -LiteralPath (Join-Path $root "src/Buk.Backend.Llvm/$owner.fs") -Value "let rawBoundary (unit: $annotation) = unit"
            }.GetNewClosure()
            Assert-ArchitectureRejects "$owner raw $annotation" 'raw CodegenUnit annotation at admitted LLVM boundary' $mutation
        }
        foreach ($route in @('let readmit unit = Abi.admit unit', "open Buk.Codegen.Abi`nlet readmit unit = admit unit")) {
            $mutation = {
                param($root)
                Add-Content -LiteralPath (Join-Path $root "src/Buk.Backend.Llvm/$owner.fs") -Value $route
            }.GetNewClosure()
            Assert-ArchitectureRejects "$owner repeated admission $route" 'raw admission inside admitted LLVM boundary' $mutation
        }
    }
    # A positive pair checks that .fsi inventory support is usable, not an
    # unconditional rejection. It also exercises newly documented source admission.
    $root = New-ArchitectureTestRoot
    try {
        $banner = "// What this file is:`n// Fixture's finite public value contract.`n// What it does:`n// Exposes an integer value for the architecture fixture.`n// Why and how:`n// The signature precedes its sole implementation; no mutable state escapes.`n"
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fsi' ($banner + "module Fixture`nval value: int")
        Add-ArchitectureFixtureSource $root 'base' 'src/Buk.Base/Fixture.fs' ($banner + "module Fixture`nlet value = 0")
        Add-Content -LiteralPath (Join-Path $root 'src/Buk.Base/Fixture.fs') -Value @'
// LLVMSharp and LLVMValueRef stay in the backend.
(* LLVMSharp (* nested LLVMValueRef *) is not imported here. *)
let description = "LLVMValueRef // is a name"
let verbatim = @"LLVMSharp ""quoted"" (* text *)"
let multiline = """LLVMValueRef
still text"""
let importExample = """DllImport("libLLVM")"""
let quote = '"'
let interpolatedLiteral = $"LLVMSharp {{LLVMValueRef}} {1}"
let interpolatedString = $"{"LLVMSharp"}"
'@
        # R11 exclusions ignore comments/literals and do not ban longer identifiers.
        Add-Content -LiteralPath (Join-Path $root 'src/Buk.Backend.Llvm/LlvmLowering.fs') -Value @'
// BodyBindingServices MirCore Ffi.scalarLayout structuredScopeShape : CodegenUnit Abi.admit
(* MirCore (* Ffi.scalarLayout *) structuredChildShape *)
let finalBoundaryExample = "BodyBindingServices Ffi.scalarLayout structuredOutcomeShape : CodegenUnit Abi.admit"
let finalBoundaryVerbatim = @"open Ffi scalarLayout structuredScopeShapeFor"
let finalBoundaryInterpolation = $"MirCore structuredScopeShape {{Ffi.scalarLayout}} {1}"
let structuredScopeShapeDescription = "a distinct identifier is not a displaced helper"
'@
        Test-Architecture -Root $root -PreviousArchitecture (Read-Json (Join-Path $script:RepositoryRoot 'status/compiler-architecture.json'))

        # Exercise the ratchet independently of the live exemption count, including
        # after R11. Only this tiny fixture's declared compilation is under test.
        $inventory = Read-Json (Join-Path $root 'roadmap/compiler-modularization/source-inventory.json')
        $original = $inventory.files[0]
        $compiled = [System.Collections.Generic.List[string]]::new()
        $compiled.Add($original.path)
        $ledger = [pscustomobject]@{ documentationRatchet = [pscustomobject]@{ baselineCommit = $inventory.baselineCommit; exemptions = @($original) } }
        Set-Content -LiteralPath (Join-Path $root $original.path) -Value 'module Fixture = let changed = 0'
        $rejected = $false
        try { Test-CompilerDocumentation $root $compiled $ledger $ledger } catch { $rejected = $_.Exception.Message -like '*edited compiler source requires documentation*' }
        if (-not $rejected) { throw 'documentation ratchet allowed edited exempt source' }
        $empty = [pscustomobject]@{ documentationRatchet = [pscustomobject]@{ baselineCommit = $inventory.baselineCommit; exemptions = @() } }
        $rejected = $false
        try { Test-CompilerDocumentation $root $compiled $ledger $empty } catch { $rejected = $_.Exception.Message -like '*compiler documentation exemption grew or changed*' }
        if (-not $rejected) { throw 'documentation ratchet allowed restored exemptions' }
        Set-Content -LiteralPath (Join-Path $root $original.path) -Value ($banner + "module Fixture`nlet value = 0")
        Test-CompilerDocumentation $root $compiled $empty $empty
    }
    finally { Remove-GeneratedDirectory $root (Get-GeneratedTempParent) 'buk-architecture-*' }
    Write-Host 'PASS architecture-self-test'
}

# Fixture-only source registration keeps project order and the ledger aligned;
# individual tests then alter exactly one invariant. It creates no production owner.
function Add-ArchitectureFixtureSource([string] $Root, [string] $Group, [string] $Path, [string] $Source) {
    $absolute = Join-Path $Root $Path
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $absolute) | Out-Null
    Set-Content -LiteralPath $absolute -Value $Source -Encoding utf8NoBOM
    $projectName = $Path.Split('/')[1]
    $projectPath = Join-Path $Root "src/$projectName/$projectName.fsproj"
    $include = $Path.Substring("src/$projectName/".Length)
    $project = Get-Content -Raw -LiteralPath $projectPath
    Set-Content -LiteralPath $projectPath -Encoding utf8NoBOM -Value $project.Replace('</Project>', "<ItemGroup><Compile Include=`"$include`" /></ItemGroup></Project>")
    $ledgerPath = Join-Path $Root 'status/compiler-architecture.json'
    $ledger = Read-Json $ledgerPath
    ($ledger.implementationGroups | Where-Object id -EQ $Group).files += $Path
    Write-TestJson $ledgerPath $ledger
}

function Combine-TestFilter([string] $Filter, [string] $Slice) {
    $parts = @()
    if ($Filter) { $parts += $Filter }
    if ($Slice) { $parts += "Slice=$Slice" }
    if ($parts.Count -eq 0) { return $null }
    if ($parts.Count -eq 1) { return $parts[0] }
    return ($parts -join '&')
}

function Get-ListedTestNames([string] $Filter) {
    $workspace = Assert-ImplementationWorkspace
    $arguments = @('test', $workspace, '--configuration', 'Release', '--no-build', '--list-tests', '--filter', $Filter)
    Add-HarnessCommand 'dotnet' $arguments
    $listed = & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet test --list-tests failed for filter '$Filter'" }
    $names = @(
        foreach ($line in @($listed)) {
            $text = "$line".Trim()
            if ($text.StartsWith('Buk.Tests.')) { $text }
        }
    )
    if ($names.Count -eq 0) { throw "filter '$Filter' listed no tests" }
    return $names
}

function Invoke-CategoryCoverageFromFullSuite([string] $Filter) {
    if (-not $script:FullSuiteEvidence -or $script:FullSuiteEvidence.filter) {
        throw "category coverage requires a prior unfiltered full-suite TRX for '$Filter'"
    }
    $names = @(Get-ListedTestNames $Filter)
    $passed = [string[]]@($script:FullSuiteEvidence.reports | ForEach-Object { $_.passedTests })
    if (-not (Test-CategoryCoverageNames $names $passed)) {
        return $false
    }
    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
    $stamp = Read-Json $stampPath
    $result = [ordered]@{
        filter = $Filter
        executed = [long]$names.Count
        passed = [long]$names.Count
        skipped = 0L
        coverageFromFullSuite = $true
        discoveredTests = @($names)
        buildOutputIdentity = $stamp.outputIdentity
        toolchainIdentity = $stamp.toolchainIdentity
        reports = @($script:FullSuiteEvidence.reports)
        passedTests = @($names)
    }
    $script:TestEvidence.Add($result)
    Write-Host "PASS test-evidence: $($result.executed) executed, $($result.passed) passed, reused full-suite TRX for $Filter"
    return $true
}

function Invoke-TestCategory([string] $Category) {
    $filter = "Category=$Category"
    if ($script:FullSuiteEvidence -and -not $script:FullSuiteEvidence.filter) {
        if (Invoke-CategoryCoverageFromFullSuite $filter) { return }
        Write-Host "WARN category coverage listing is ambiguous for $filter; running filtered tests"
        Invoke-WorkspaceCommand test -TestFilter $filter
        return
    }
    Invoke-WorkspaceCommand test -TestFilter $filter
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
        if ($TestFilter) { $arguments += @('-Filter', $TestFilter) } else { $arguments += '-FullSuite' }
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
    $contentBefore = if (Test-Path -LiteralPath $root -PathType Container) { Get-DirectoryContentDigest $root } else { $null }
    Invoke-BukCompiler $arguments
    # Generation verifies its inputs before writing the report; record that
    # verification so receipt/publication checks reuse it while nothing changed.
    Register-NumericPolicyVerification $root $path $Mode $contentBefore
    $report = Read-Json $path
    $script:NumericPolicyEvidence.Add([ordered]@{
        path = [IO.Path]::GetRelativePath($script:RepositoryRoot, $path).Replace('\', '/')
        sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        mode = $Mode; root = $root; inventoryIdentity = $report.inventoryIdentity
        compliant = $report.compliant; violations = $report.violations
    })
}

# Steps that neither build nor consume test evidence. When a profile has a
# 'tests' step they run as isolated child harness processes concurrently with
# the suite (only verifying, never rebuilding, the Release build).
$script:ConcurrentProfileSteps = @('truth', 'stale-contracts', 'design-reference-integrity', 'architecture', 'numeric-policy', 'diff-check')
$script:RequireVerifiedBuild = $false

# Runs one step and returns its receipt record (commands, tests and numeric
# policy evidence produced by that step).
function Invoke-RecordedStep([string] $Step, [string] $NumericPolicyMode) {
    $commandStart = $script:HarnessCommands.Count
    $testStart = $script:TestEvidence.Count
    $policyStart = $script:NumericPolicyEvidence.Count
    $stepStart = [DateTimeOffset]::UtcNow.ToString('O')
    Invoke-Step $Step $NumericPolicyMode
    return [ordered]@{
        step = $Step; result = 'passed'; startedUtc = $stepStart
        completedUtc = [DateTimeOffset]::UtcNow.ToString('O')
        commands = @($script:HarnessCommands | Select-Object -Skip $commandStart)
        tests = @($script:TestEvidence | Select-Object -Skip $testStart)
        numericPolicy = @($script:NumericPolicyEvidence | Select-Object -Skip $policyStart)
    }
}

# Runs profile steps in order. With a 'tests' step, the steps admitted for
# isolation start when 'tests' starts (after every earlier step, including
# release-build) and are awaited after the last sequential step; records keep
# their profile positions. A sequential failure stops started children; a child
# failure fails the run after every started child is accounted for.
function Invoke-ProfileSteps([string[]] $Steps, [scriptblock] $RunStep, [scriptblock] $StartStep, [scriptblock] $CompleteStep, [scriptblock] $StopStep) {
    $concurrent = if ('tests' -cin $Steps) { @($Steps | Where-Object { $_ -cin $script:ConcurrentProfileSteps }) } else { @() }
    $records = @{}
    $handles = [Collections.Generic.List[object]]::new()
    $settled = $false
    try {
        foreach ($step in $Steps) {
            if ($step -cin $concurrent) { continue }
            if ($step -ceq 'tests') { foreach ($name in $concurrent) { $handles.Add((& $StartStep $name)) } }
            $records[$step] = & $RunStep $step
        }
        $failures = [Collections.Generic.List[string]]::new()
        foreach ($handle in $handles) {
            try { $records[$handle.step] = & $CompleteStep $handle }
            catch { $failures.Add("$($handle.step): $($_.Exception.Message)") }
        }
        $settled = $true
        if ($failures.Count -gt 0) { throw ('concurrent validation steps failed:' + [Environment]::NewLine + ($failures -join [Environment]::NewLine)) }
    }
    finally {
        if (-not $settled) { foreach ($handle in $handles) { try { & $StopStep $handle } catch { } } }
    }
    return @(foreach ($step in $Steps) { $records[$step] })
}

# Starts one admitted step as `buk.ps1 profile-step` in a child pwsh process with
# its output captured under .buk/steps.
function Start-ConcurrentProfileStep([string] $Step, [string] $ProfileName) {
    $directory = Join-Path $script:RepositoryRoot '.buk/steps'
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $stem = Join-Path $directory ([guid]::NewGuid().ToString('N') + "-$Step")
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', (Join-Path $script:RepositoryRoot 'tools/buk.ps1'), 'profile-step', '-Step', $Step, '-Profile', $ProfileName, '-Output', "$stem.json")) {
        $start.ArgumentList.Add($argument)
    }
    $process = [Diagnostics.Process]::Start($start)
    Write-Host "CONCURRENT start $Step (pid $($process.Id))"
    return [pscustomobject]@{
        step = $Step; process = $process; record = "$stem.json"
        stdout = $process.StandardOutput.ReadToEndAsync(); stderr = $process.StandardError.ReadToEndAsync()
    }
}

function Complete-ConcurrentProfileStep($Handle) {
    $Handle.process.WaitForExit()
    $exitCode = $Handle.process.ExitCode
    $output = $Handle.stdout.GetAwaiter().GetResult()
    $errorText = $Handle.stderr.GetAwaiter().GetResult()
    foreach ($line in ("$output".TrimEnd() -split '\r?\n')) { if ($line) { Write-Host "[$($Handle.step)] $line" } }
    $Handle.process.Dispose()
    if ($exitCode -ne 0 -or -not (Test-Path -LiteralPath $Handle.record -PathType Leaf)) {
        $detail = ("$errorText".Trim() -split '\r?\n' | Select-Object -Last 12) -join ' | '
        throw "exit $exitCode; $detail"
    }
    $record = Read-Json $Handle.record
    Remove-Item -LiteralPath $Handle.record
    if ($record.step -cne $Handle.step -or $record.result -cne 'passed') { throw 'child step record does not match its step' }
    $record | Add-Member -NotePropertyName execution -NotePropertyValue 'concurrent-with-tests' -Force
    Write-Host "CONCURRENT done $($Handle.step)"
    return $record
}

function Stop-ConcurrentProfileStep($Handle) {
    try { if (-not $Handle.process.HasExited) { $Handle.process.Kill($true) } } catch { }
}

# Schedule self-test with fake runners: concurrent steps start when 'tests'
# starts, records keep profile order, profiles without tests stay sequential,
# and sequential or child failures stop or report every started child.
function Test-ProfileSchedule {
    $scheduleLog = [Collections.Generic.List[string]]::new()
    $scheduleFail = ''
    $run = { param($name) $scheduleLog.Add("run:$name"); if ($name -ceq $scheduleFail) { throw "fixture $name failed" }; [ordered]@{ step = $name; mode = 'sequential' } }
    $start = { param($name) $scheduleLog.Add("start:$name"); [pscustomobject]@{ step = $name } }
    $complete = { param($handle) $scheduleLog.Add("complete:$($handle.step)"); if ($handle.step -ceq $scheduleFail) { throw "fixture $($handle.step) failed" }; [ordered]@{ step = $handle.step; mode = 'concurrent' } }
    $stop = { param($handle) $scheduleLog.Add("stop:$($handle.step)") }
    $steps = @('doctor', 'design-reference-integrity', 'release-build', 'tests', 'architecture', 'mir-verifier', 'numeric-policy', 'truth', 'diff-check')
    $records = @(Invoke-ProfileSteps $steps -RunStep $run -StartStep $start -CompleteStep $complete -StopStep $stop)
    if (($records | ForEach-Object { $_.step }) -join ',' -cne ($steps -join ',')) { throw 'profile schedule changed the receipt step order' }
    if (@($records | Where-Object { $_.mode -eq 'concurrent' } | ForEach-Object { $_.step }) -join ',' -cne 'design-reference-integrity,architecture,numeric-policy,truth,diff-check') { throw 'profile schedule ran the wrong steps concurrently' }
    $expected = 'run:doctor,run:release-build,start:design-reference-integrity,start:architecture,start:numeric-policy,start:truth,start:diff-check,run:tests,run:mir-verifier,complete:design-reference-integrity,complete:architecture,complete:numeric-policy,complete:truth,complete:diff-check'
    if (($scheduleLog -join ',') -cne $expected) { throw "profile schedule order is wrong: $($scheduleLog -join ',')" }
    $scheduleLog.Clear()
    $foundation = @('doctor', 'truth', 'design-reference-integrity', 'harness-self-test', 'diff-check')
    $records = @(Invoke-ProfileSteps $foundation -RunStep $run -StartStep $start -CompleteStep $complete -StopStep $stop)
    if (($scheduleLog -join ',') -cne (($foundation | ForEach-Object { "run:$_" }) -join ',')) { throw 'a profile without tests ran steps concurrently' }
    $scheduleLog.Clear(); $scheduleFail = 'tests'
    Assert-HarnessRejects 'sequential failure with children' 'fixture tests failed' { Invoke-ProfileSteps $steps -RunStep $run -StartStep $start -CompleteStep $complete -StopStep $stop }
    if (@($scheduleLog | Where-Object { $_ -like 'stop:*' }).Count -ne 5 -or @($scheduleLog | Where-Object { $_ -like 'complete:*' }).Count -ne 0) { throw 'a sequential failure did not stop every started child' }
    $scheduleLog.Clear(); $scheduleFail = 'architecture'
    Assert-HarnessRejects 'concurrent step failure' 'architecture: fixture architecture failed' { Invoke-ProfileSteps $steps -RunStep $run -StartStep $start -CompleteStep $complete -StopStep $stop }
    if (@($scheduleLog | Where-Object { $_ -like 'complete:*' }).Count -ne 5 -or @($scheduleLog | Where-Object { $_ -like 'stop:*' }).Count -ne 0) { throw 'a child failure did not await every started child' }
}

# Real child processes: an admitted step returns its passed record; a step not
# admitted for isolation fails in the child and is reported by the parent.
function Test-ConcurrentProfileStep {
    $record = Complete-ConcurrentProfileStep (Start-ConcurrentProfileStep 'truth' 'stdlib-core')
    if ($record.step -cne 'truth' -or $record.result -cne 'passed' -or $record.execution -cne 'concurrent-with-tests' -or -not $record.startedUtc -or -not $record.completedUtc) { throw 'concurrent child step record is wrong' }
    $handle = Start-ConcurrentProfileStep 'tests' 'stdlib-core'
    Assert-HarnessRejects 'isolated non-admitted step' 'not admitted for isolated execution' { Complete-ConcurrentProfileStep $handle }
}

# Architecture self-test cache key: covers harness scripts, ledger, inventory and
# production F# sources/projects, ignores bin/obj, and a recorded key is a hit.
function Test-ArchitectureSelfTestCache {
    $originalRoot = $script:RepositoryRoot
    $parent = Get-GeneratedTempParent
    $root = Join-Path $parent ('buk-harness-archcache-' + [guid]::NewGuid().ToString('N'))
    try {
        foreach ($relative in @('tools/buk.ps1', 'tools/harness-state.ps1', 'status/compiler-architecture.json', 'roadmap/compiler-modularization/source-inventory.json', 'src/Buk.Base/Buk.Base.fsproj', 'src/Buk.Base/Primitives.fs')) {
            $destination = Join-Path $root $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
            Copy-Item -LiteralPath (Join-Path $originalRoot $relative) -Destination $destination
        }
        $script:RepositoryRoot = $root
        $key = Get-ArchitectureSelfTestKey
        foreach ($relative in @('src/Buk.Base/Primitives.fs', 'tools/harness-state.ps1', 'status/compiler-architecture.json', 'roadmap/compiler-modularization/source-inventory.json')) {
            $path = Join-Path $root $relative
            $bytes = [IO.File]::ReadAllBytes($path)
            [IO.File]::AppendAllText($path, ' ')
            if ((Get-ArchitectureSelfTestKey) -eq $key) { throw "architecture self-test key ignored '$relative'" }
            [IO.File]::WriteAllBytes($path, $bytes)
        }
        New-Item -ItemType Directory -Force -Path (Join-Path $root 'src/Buk.Base/obj') | Out-Null
        [IO.File]::WriteAllText((Join-Path $root 'src/Buk.Base/obj/Generated.fs'), 'module Generated')
        [IO.File]::WriteAllText((Join-Path $root 'src/Buk.Base/Added.fsi'), 'module Added')
        if ((Get-ArchitectureSelfTestKey) -eq $key) { throw 'architecture self-test key ignored an added signature' }
        Remove-Item -LiteralPath (Join-Path $root 'src/Buk.Base/Added.fsi')
        if ((Get-ArchitectureSelfTestKey) -ne $key) { throw 'architecture self-test key depends on obj output' }
        Write-HarnessJson (Join-Path $root ".buk/architecture-selftest/$key.json") ([ordered]@{ key = $key })
        $commandStart = $script:HarnessCommands.Count
        Invoke-ArchitectureSelfTest
        $recorded = @($script:HarnessCommands | Select-Object -Skip $commandStart)
        if ($recorded.Count -ne 1 -or $recorded[0].arguments[1] -cne $key -or $recorded[0].reason -notlike 'cache hit*') { throw 'recorded architecture self-test key was not reused' }
    }
    finally {
        $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $root $parent 'buk-harness-archcache-*'
    }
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
        'tests' {
            Invoke-WorkspaceCommand test -FullSuite
            $script:FullSuiteEvidence = $script:TestEvidence[$script:TestEvidence.Count - 1]
        }
        'architecture' { Test-Architecture; Invoke-ArchitectureSelfTest }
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

    # A clean slice branch validates its committed diff against freshly fetched
    # origin/main; local main keeps the worktree candidate (Get-CandidateIdentity).
    $identity = Get-CandidateIdentity -Fetch
    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $script:FullSuiteEvidence = $null
    $toolchain = Get-ToolchainReceipt
    $toolchainIdentity = Get-JsonIdentity $toolchain
    $profileIdentity = Get-JsonIdentity $profileData
    $review = if ($EmitReceipt) { Read-PublicationEvidence $ReviewReport $Name $identity } else { $null }
    $results = [System.Collections.Generic.List[object]]::new()
    try {
        $records = Invoke-ProfileSteps @($profileData.rootSteps) `
            -RunStep { param($step) Invoke-RecordedStep $step $profileData.numericPolicyMode } `
            -StartStep { param($step) $script:RequireVerifiedBuild = $true; Start-ConcurrentProfileStep $step $Name } `
            -CompleteStep { param($handle) Complete-ConcurrentProfileStep $handle } `
            -StopStep { param($handle) Stop-ConcurrentProfileStep $handle }
        foreach ($record in $records) { $results.Add($record) }
    }
    finally {
        $script:RequireVerifiedBuild = $false
        # Re-verified after every sequential and concurrent step has finished.
        Assert-SameIdentity $identity (Get-CandidateIdentity)
        if ($toolchainIdentity -ne (Get-JsonIdentity (Get-ToolchainReceipt))) {
            throw 'toolchain changed during validation'
        }
    }
    if ($EmitReceipt) {
        Assert-ReceiptTestEvidence $results
        Assert-ReceiptNumericPolicyEvidence $Name $results $identity.baseIdentity
        Assert-TruthEvidence $identity $review $results
        Assert-SameIdentity $identity (Get-CandidateIdentity)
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
        'help' { Show-Help }
        'profile-step' {
            if (-not $Step -or -not $Profile -or -not $Output) { throw 'profile-step requires -Step <id> -Profile <name> -Output <record.json>' }
            if ($Step -cnotin $script:ConcurrentProfileSteps) { throw "step '$Step' is not admitted for isolated execution" }
            $profileData = (Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')).profiles.$Profile
            if ($null -eq $profileData -or $Step -cnotin @($profileData.rootSteps)) { throw "profile '$Profile' has no step '$Step'" }
            $script:RequireVerifiedBuild = $true
            Write-HarnessJson $Output (Invoke-RecordedStep $Step $profileData.numericPolicyMode)
        }
        'context' { Invoke-Context -Fetch:$Fetch }
        'doctor' { Invoke-Doctor }
        'identity' {
            # Local main/dirty work: base HEAD + prospective tree. Clean slice branch:
            # base merge-base(HEAD, freshly fetched origin/main) + HEAD^{tree}.
            $identity = Get-CandidateIdentity -Fetch
            $slice = Get-SliceBranchContext
            $identity.candidate = if ($slice) { 'slice-branch' } else { 'worktree' }
            if ($slice) { $identity.branch = $slice.branch; $identity.originMain = $slice.remoteMain }
            if ($Check) {
                $null = Invoke-HarnessGit @('fetch', 'origin', 'refs/heads/main')
                $identity.remoteMain = (Invoke-HarnessGit @('rev-parse', 'FETCH_HEAD')).Trim()
                $identity.remoteHistory = Invoke-HarnessGit @('log', '-8', '--format=%H %s', $identity.remoteMain)
                $identity.commonBase = (Invoke-HarnessGit @('merge-base', 'HEAD', $identity.remoteMain)).Trim()
            }
            $identity.paths = @((Invoke-HarnessGit @('diff', '--name-only', '--no-renames', '-z', $identity.baseIdentity, $identity.treeIdentity)).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
            $identity.reviewTier = Get-ReviewTier $identity.paths
            $identity | ConvertTo-Json -Depth 8
        }
        'status' { Write-Output (Invoke-HarnessGit @('status', '--short', '--branch')) }
        'diff' { Write-Output (Invoke-HarnessGit @('diff', 'HEAD', (Get-ProspectiveTree), '--')) }
        'harness-test' {
            if ($WithCompiler) { Ensure-ReleaseBuild }
            Test-Harness -WithCompiler:$WithCompiler
        }
        'publish' { Invoke-ReviewedPublish $Receipt $Message }
        'land' { Invoke-SliceLand $Receipt }
        'slice-start' {
            # -Slice is accepted as the ID here: slice-start has no test-trait filter.
            $id = if ($SliceId) { $SliceId } else { $Slice }
            $null = Invoke-SliceStart $id
        }
        'slice-pr' { $null = Invoke-SlicePullRequest -DryRun:$DryRun }
        'sync' { Invoke-ReviewedSync $ReviewReport }
        'truth' { Invoke-Truth }
        'clean' { $null = Invoke-ArtifactClean -RetentionHours $RetentionHours -Apply:$Apply -Measure:$Measure }
        'design-reference-integrity' { Test-DocumentLinks }
        'stale-contracts' { Test-StaleContracts }
        'restore' { Invoke-WorkspaceCommand restore -LockedRestore:$Locked }
        'format' { Invoke-WorkspaceCommand format -VerifyFormat:$Check }
        'build' { Invoke-WorkspaceCommand build }
        'test' {
            $selection = Combine-TestFilter $Filter $Slice
            Assert-TestSelection $selection -FullSuite:$FullSuite -Affected:$Affected
            if ($AllowFullSuite -and -not $Affected) { throw '-AllowFullSuite applies only to test -Affected' }
            if ($Affected) { Invoke-AffectedTests -AllowFullSuite:$AllowFullSuite }
            else { Invoke-WorkspaceCommand test -TestFilter $selection -FullSuite:$FullSuite }
        }
        'linux-test' { Invoke-LinuxTest -TestFilter (Combine-TestFilter $Filter $Slice) }
        'measure' {
            if ($Mode -cnotin @('native', 'session')) { throw 'measure requires -Mode native|session' }
            if (-not $Manifest -or -not $Output) { throw 'measure requires -Manifest <buk.toml> -Output <sample.json>' }
            if ($Mode -eq 'session' -and $Optimization) { throw '-Optimization is only valid for native measurements' }
            if ($Mode -eq 'session' -and $BuildOut) { throw '-BuildOut is only valid for native measurements' }
            $outputPath =
                if ([IO.Path]::IsPathRooted($Output)) {
                    [IO.Path]::GetFullPath($Output)
                }
                else {
                    [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $Output))
                }
            $rebuildMilliseconds = 0
            $neededRebuild = -not (Test-CurrentReleaseBuild)
            $rebuildTimer = [Diagnostics.Stopwatch]::StartNew()
            Ensure-ReleaseBuild
            $rebuildTimer.Stop()
            if ($neededRebuild) { $rebuildMilliseconds = $rebuildTimer.Elapsed.TotalMilliseconds }
            $hostTimer = [Diagnostics.Stopwatch]::StartNew()
            if ($Mode -eq 'native') {
                $arguments = @('measure', 'native', $Manifest, '--out', $outputPath)
                if ($BuildOut) {
                    $buildPath =
                        if ([IO.Path]::IsPathRooted($BuildOut)) {
                            [IO.Path]::GetFullPath($BuildOut)
                        }
                        else {
                            [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $BuildOut))
                        }

                    $arguments += @('--build-out', $buildPath)
                }
                if ($Optimization) { $arguments += @('--profile', $Optimization) }
                Invoke-BukCompiler $arguments -RequireCurrentBuild
            }
            else {
                Invoke-BukCompiler @('measure', 'session', $Manifest, '--out', $outputPath) -RequireCurrentBuild
            }
            $hostTimer.Stop()
            $compiler = Read-Json $outputPath
            Write-TestJson $outputPath ([ordered]@{
                schemaVersion = 'buk.measure-host.v1'
                mode = $Mode
                hostProcessWallMilliseconds = $hostTimer.Elapsed.TotalMilliseconds
                hostReleaseRebuildMilliseconds = $rebuildMilliseconds
                compiler = $compiler
            })
            Write-Host "PASS measure: $Mode wall=$([math]::Round($hostTimer.Elapsed.TotalMilliseconds, 1))ms rebuild=$([math]::Round($rebuildMilliseconds, 1))ms"
        }
        'resolve' {
            if (-not $Manifest) { throw 'resolve requires -Manifest <buk.toml>' }
            $arguments = @('resolve', $Manifest)
            if ($Optimization) { $arguments += @('--profile', $Optimization) }
            Invoke-BukCompiler $arguments
        }
        'package' {
            if (-not $Manifest -or -not $Output) { throw 'package requires -Manifest <buk.toml> -Output <archive.zip>' }
            $arguments = @('package', $Manifest, '--out', $Output)
            if ($Optimization) { $arguments += @('--profile', $Optimization) }
            Invoke-BukCompiler $arguments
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
            # S0/S1 are edit-loop checkpoints, not publication evidence. They use the
            # verified Release stamp: reuse when inputs/outputs match, rebuild only
            # changed projects (and dependents whose reference assembly changed),
            # and fall back to a locked restore plus full rebuild when the graph,
            # restore, toolchain or output identity changed. A stale lock file
            # therefore fails here; refresh it explicitly with `restore`. Only the
            # S3 profile step 'release-build' performs the authoritative full rebuild.
            if ($Stage -eq 'S0') {
                Invoke-Truth
                Invoke-WorkspaceCommand format -VerifyFormat
                Ensure-ReleaseBuild
                Invoke-TestCategory NativeSpine
            }
            else {
                Invoke-Doctor
                Invoke-Truth
                Test-Harness
                Invoke-WorkspaceCommand format -VerifyFormat
                Invoke-WorkspaceCommand restore -LockedRestore
                Ensure-ReleaseBuild
                Invoke-WorkspaceCommand test -FullSuite
                Test-Architecture
                Invoke-ArchitectureSelfTest
                Invoke-DiffCheck
            }
        }
        'validate' {
            if (-not $Profile) { throw 'validate requires a named implemented profile' }
            Invoke-Profile $Profile -EmitReceipt
        }
        default { throw "NOT IMPLEMENTED: command '$Command' has no route" }
    }
}
catch {
    Write-Error $_.Exception.Message
    exit 1
}
