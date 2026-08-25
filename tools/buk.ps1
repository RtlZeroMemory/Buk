#!/usr/bin/env pwsh
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('doctor', 'truth', 'format', 'build', 'test', 'check', 'validate')]
    [string] $Command,

    [switch] $Check,

    [ValidateSet('S0', 'S1')]
    [string] $Stage,

    [ValidateSet('foundation', 'native-spine')]
    [string] $Profile
)

$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = Split-Path -Parent $PSScriptRoot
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
    $candidates = if ($IsWindows) { @('lld-link', 'link') } else { @('cc', 'clang', 'gcc') }
    foreach ($candidate in $candidates) {
        $found = Get-Command $candidate -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) { return $found }
    }
    return $null
}

function Get-LinkerVersionArgument([string] $Name) {
    if ($Name -match '^(?i)link(\.exe)?$') { return '/?' }
    return '--version'
}

function Get-DoctorErrors([string] $Root = $script:RepositoryRoot, [switch] $PolicyOnly) {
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
        'development/agent-workflow-profiles.json'
    )) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $relative))) { $errors.Add("missing canonical truth file: $relative") }
    }
    if (Test-Path -LiteralPath (Join-Path $Root ('roadmap/' + 'project-state.json'))) { $errors.Add('stale roadmap project-state owner exists') }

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
        $linker = Get-LinkerCommand
        if (-not $linker) {
            $errors.Add('no admitted host linker found (lld-link/link on Windows; cc/clang/gcc elsewhere)')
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
    $ownerNames = @($architecture.owners.productionOwner)

    foreach ($group in (@($architecture.owners) | Group-Object id | Where-Object Count -GT 1)) { $errors.Add("duplicate architecture responsibility '$($group.Name)'") }
    foreach ($group in (@($architecture.owners) | Group-Object productionOwner | Where-Object Count -GT 1)) { $errors.Add("duplicate production owner '$($group.Name)'") }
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
    if ($null -ne $project.activeGoal -and $project.implementation -ne 'implementation-active') { $errors.Add('activeGoal requires implementation=implementation-active') }
    if ($project.features.'native-spine' -eq 'ready' -and @($project.blockers).Count -gt 0) { $errors.Add('ready native-spine has project blockers') }

    $knownSteps = @($profiles.knownStepIds)
    foreach ($profileProperty in $profiles.profiles.PSObject.Properties) {
        foreach ($step in @($profileProperty.Value.rootSteps)) {
            if ($step -notin $knownSteps) { $errors.Add("profile '$($profileProperty.Name)' references unknown step '$step'") }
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
    $output = & git -C $script:RepositoryRoot ls-files --cached --others --exclude-standard
    if ($LASTEXITCODE -ne 0) { throw 'git ls-files failed' }
    return @($output | Where-Object { $_ -and (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $_)) } | Sort-Object -Unique)
}

function Get-TrackedContentDigest([string[]] $Paths = (Get-ProspectiveTrackedFiles)) {
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($relative in @($Paths | Sort-Object -Unique)) {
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
        'development/agent-workflow-profiles.json', 'global.json', 'NuGet.Config'
    )) {
        Copy-Item -LiteralPath (Join-Path $script:RepositoryRoot $relative) -Destination (Join-Path $root $relative)
    }
    New-Item -ItemType Directory -Path (Join-Path $root '.git') | Out-Null
    return $root
}

function Assert-SelfTestDetection([string] $Name, [string] $Expected, [scriptblock] $Mutation, [switch] $Doctor) {
    $root = New-SelfTestRoot
    try {
        & $Mutation $root
        $errors = if ($Doctor) { Get-DoctorErrors -Root $root -PolicyOnly } else { Get-TruthErrors -Root $root }
        if (-not (@($errors) -match [regex]::Escape($Expected))) { throw "self-test '$Name' was not rejected as '$Expected': $($errors -join '; ')" }
    }
    finally { Remove-Item -LiteralPath $root -Recurse -Force }
}

function Test-Harness {
    Assert-SelfTestDetection 'malformed JSON' 'Malformed JSON' { param($r) Set-Content -LiteralPath (Join-Path $r 'status/project-state.json') -Value '{' }
    Assert-SelfTestDetection 'duplicate ID' 'duplicate capability ID' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities=@($j.capabilities)+@($j.capabilities[0]); Write-TestJson $p $j }
    Assert-SelfTestDetection 'unknown dependency' 'unknown capability dependency' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].dependsOn=@('missing.capability'); Write-TestJson $p $j }
    Assert-SelfTestDetection 'unknown owner' 'unknown owner' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].owner='Missing.Owner'; Write-TestJson $p $j }
    Assert-SelfTestDetection 'duplicate owner' 'duplicate production owner' { param($r) $p=Join-Path $r 'status/compiler-architecture.json'; $j=Read-Json $p; $j.owners[1].productionOwner=$j.owners[0].productionOwner; Write-TestJson $p $j }
    Assert-SelfTestDetection 'missing required owner' 'missing required architecture responsibility' { param($r) $p=Join-Path $r 'status/compiler-architecture.json'; $j=Read-Json $p; $j.owners=@($j.owners | Where-Object id -NE 'source-text'); Write-TestJson $p $j }
    Assert-SelfTestDetection 'illegal state' 'illegal state' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].state='Proposed'; Write-TestJson $p $j }
    Assert-SelfTestDetection 'duplicate vocabulary state' 'vocabulary is not canonical' { param($r) $p=Join-Path $r 'status/project-state.json'; $j=Read-Json $p; $j.statusVocabulary[1]=$j.statusVocabulary[0]; Write-TestJson $p $j }
    Assert-SelfTestDetection 'ready blocker' 'has blockers' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].state='ready'; $j.capabilities[0].blockers=@('blocked'); Write-TestJson $p $j }
    Assert-SelfTestDetection 'validated evidence' 'has no evidence' { param($r) $p=Join-Path $r 'status/language-capabilities.json'; $j=Read-Json $p; $j.capabilities[0].state='validated'; $j.capabilities[0].evidence=@(); Write-TestJson $p $j }
    Assert-SelfTestDetection 'stale project path' 'stale path' { param($r) Set-Content -LiteralPath (Join-Path $r 'stale.md') -Value ('roadmap/' + 'project-state.json') }
    Assert-SelfTestDetection 'stale docs path' 'stale path' { param($r) Set-Content -LiteralPath (Join-Path $r 'stale.md') -Value ('docs/' + 'status/project-state.json') }
    Assert-SelfTestDetection 'missing global' 'missing global.json' { param($r) Remove-Item -LiteralPath (Join-Path $r 'global.json') } -Doctor
    Assert-SelfTestDetection 'wrong SDK' 'exact SDK 10.0.303' { param($r) $p=Join-Path $r 'global.json'; $j=Read-Json $p; $j.sdk.version='9.0.100'; Write-TestJson $p $j } -Doctor
    Assert-SelfTestDetection 'ambient NuGet' 'only nuget.org' { param($r) $p=Join-Path $r 'NuGet.Config'; $s=Get-Content -Raw $p; $s=$s.Replace('</packageSources>', '<add key="ambient" value="https://example.invalid/v3/index.json" /></packageSources>'); Set-Content -LiteralPath $p -Value $s } -Doctor
    Assert-SelfTestDetection 'unknown profile step' 'unknown step' { param($r) $p=Join-Path $r 'development/agent-workflow-profiles.json'; $j=Read-Json $p; $j.profiles.foundation.rootSteps=@($j.profiles.foundation.rootSteps)+@('unknown-step'); Write-TestJson $p $j }

    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    if ($profiles.profiles.'native-spine'.implemented -ne $false -or (Get-ImplementationWorkspace)) { throw 'native-spine pre-implementation guard is not active' }
    $nativeRejected = $false
    try { Invoke-Profile native-spine } catch { $nativeRejected = $_.Exception.Message -like 'NOT IMPLEMENTED:*' }
    if (-not $nativeRejected) { throw 'native-spine profile did not return NOT IMPLEMENTED before workspace initialization' }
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
        if (Test-Path -LiteralPath $digestTestDirectory) { Remove-Item -LiteralPath $digestTestDirectory -Recurse -Force }
    }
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
    Write-Host 'PASS repository-truth'
}

function Invoke-DiffCheck {
    & git -C $script:RepositoryRoot diff --check
    if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed' }
    & git -C $script:RepositoryRoot diff --cached --check
    if ($LASTEXITCODE -ne 0) { throw 'git diff --cached --check failed' }
    Write-Host 'PASS diff-check'
}

function Invoke-WorkspaceCommand([string] $Operation, [switch] $VerifyFormat) {
    $workspace = Assert-ImplementationWorkspace
    switch ($Operation) {
        'format' {
            $arguments = @('format', $workspace)
            if ($VerifyFormat) { $arguments += '--verify-no-changes' }
            & dotnet @arguments
        }
        'build' { & dotnet build $workspace --configuration Release --no-restore }
        'test' { & dotnet test $workspace --configuration Release --no-build }
    }
    if ($LASTEXITCODE -ne 0) { throw "dotnet $Operation failed" }
}

function Invoke-Step([string] $Step) {
    switch ($Step) {
        'doctor' { Invoke-Doctor }
        'truth' { Invoke-Truth }
        'design-reference-integrity' { Test-DocumentLinks }
        'stale-contracts' { Test-StaleContracts }
        'harness-self-test' { Test-Harness }
        'format-check' { Invoke-WorkspaceCommand format -VerifyFormat }
        'locked-restore' { $w=Assert-ImplementationWorkspace; & dotnet restore $w --locked-mode; if ($LASTEXITCODE -ne 0) { throw 'locked restore failed' } }
        'release-build' { Invoke-WorkspaceCommand build }
        'tests' { Invoke-WorkspaceCommand test }
        'diff-check' { Invoke-DiffCheck }
        default { throw "NOT IMPLEMENTED: validation step '$Step' has no production route yet." }
    }
}

function Get-ToolchainReceipt {
    $linker = Get-LinkerCommand
    $linkerVersion = if ($linker) { (& $linker.Source (Get-LinkerVersionArgument $linker.Name) 2>$null | Select-Object -First 1) } else { $null }
    return [ordered]@{
        pwsh = $PSVersionTable.PSVersion.ToString()
        dotnet = (& dotnet --version | Select-Object -First 1)
        git = (& git --version | Select-Object -First 1)
        linker = if ($linker) { $linker.Name } else { $null }
        linkerVersion = $linkerVersion
    }
}

function Invoke-Profile([string] $Name, [switch] $EmitReceipt) {
    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    $profileData = $profiles.profiles.$Name
    if ($null -eq $profileData) { throw "unknown validation profile '$Name'" }
    if ($profileData.implemented -ne $true) { throw "NOT IMPLEMENTED: validation profile '$Name' is not runnable until its production workspace exists." }

    $results = [System.Collections.Generic.List[object]]::new()
    foreach ($step in @($profileData.rootSteps)) {
        Invoke-Step $step
        $results.Add([ordered]@{ step = $step; result = 'passed' })
    }
    if ($EmitReceipt) {
        $digest = Get-TrackedContentDigest
        $receiptDirectory = Join-Path $script:RepositoryRoot ".buk/receipts/$Name"
        New-Item -ItemType Directory -Force -Path $receiptDirectory | Out-Null
        $receipt = [ordered]@{
            schemaVersion = $profiles.receiptSchemaVersion
            profile = $Name
            trackedContentDigest = $digest
            baseIdentity = (& git -C $script:RepositoryRoot rev-parse HEAD).Trim()
            toolchain = Get-ToolchainReceipt
            platform = [ordered]@{ os = [Runtime.InteropServices.RuntimeInformation]::OSDescription; architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() }
            executedStepIds = @($profileData.rootSteps)
            triggeredConditionalLanes = @($profileData.conditionalLanes)
            results = @($results)
            timestampUtc = [DateTimeOffset]::UtcNow.ToString('O')
        }
        $receiptPath = Join-Path $receiptDirectory "$digest.json"
        $receipt | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $receiptPath -Encoding utf8NoBOM
        Write-Host "RECEIPT $receiptPath"
    }
}

try {
    Set-Location $script:RepositoryRoot
    switch ($Command) {
        'doctor' { Invoke-Doctor }
        'truth' { Invoke-Truth }
        'format' { Invoke-WorkspaceCommand format -VerifyFormat:$Check }
        'build' { Invoke-WorkspaceCommand build }
        'test' { Invoke-WorkspaceCommand test }
        'check' {
            if (-not $Stage) { throw 'check requires -Stage S0 or S1' }
            if ($Stage -eq 'S0') {
                Invoke-Truth
                Test-DocumentLinks
                Test-StaleContracts
                Test-Harness
            }
            else { Invoke-Profile foundation }
        }
        'validate' {
            if (-not $Profile) { throw 'validate requires -Profile foundation or native-spine' }
            Invoke-Profile $Profile -EmitReceipt
        }
    }
}
catch {
    Write-Error $_.Exception.Message
    exit 1
}
