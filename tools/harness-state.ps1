# Harness state and evidence gates, dot-sourced by tools/buk.ps1 (the only command
# entry point): Git access, candidate identity, the verified Release build stamp,
# TRX test evidence, numeric-policy evidence, tiered review evidence, receipt
# verification, publication (publish/land) and the slice branch flow. The Test-*
# functions at the end are the self-tests run by `buk.ps1 harness-test`.
$script:HarnessCommands = [Collections.Generic.List[object]]::new()
$script:TestEvidence = [Collections.Generic.List[object]]::new()
$script:NumericPolicyEvidence = [Collections.Generic.List[object]]::new()
# True while concurrent validation steps read the Release outputs: nobody may rebuild.
$script:RequireVerifiedBuild = $false
# Bump when the build recipe (restore/build arguments) or the stamped facts change.
$script:BuildStampSchema = 'buk.build.v3'
$script:ReceiptSchema = 'buk.validation-receipt.v3'

# ---- Primitives: Git, JSON, hashing, temporary directories ----

# Runs Git in $Root (default: the repository) with UTF-8 output, no ambient
# repository routing and no global excludes; a nonzero exit throws.
function Invoke-HarnessGit([string[]] $GitArguments, [string] $IndexFile, [string] $Root = $script:RepositoryRoot) {
    $start = [Diagnostics.ProcessStartInfo]::new('git')
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($name in @('GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE', 'GIT_COMMON_DIR', 'GIT_OBJECT_DIRECTORY', 'GIT_ALTERNATE_OBJECT_DIRECTORIES')) {
        if (-not $script:HarnessFixture -and $start.Environment[$name]) { throw "unsupported ambient Git routing: $name" }
        $null = $start.Environment.Remove($name)
    }
    if ($script:HarnessFixture) {
        $start.Environment['GIT_CONFIG_NOSYSTEM'] = '1'
        $start.Environment['GIT_CONFIG_GLOBAL'] = ''
        $null = $start.Environment.Remove('GIT_CONFIG_COUNT')
        $null = $start.Environment.Remove('GIT_CONFIG_PARAMETERS')
        foreach ($argument in @('-c', 'commit.gpgSign=false', '-c', 'init.templateDir=')) { $start.ArgumentList.Add($argument) }
    }
    foreach ($argument in @('-C', $Root, '-c', 'core.excludesFile=') + $GitArguments) { $start.ArgumentList.Add($argument) }
    if ($IndexFile) { $start.Environment['GIT_INDEX_FILE'] = $IndexFile }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $text = $stdout.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw "git $($GitArguments[0]) failed ($($process.ExitCode)): $($stderr.GetAwaiter().GetResult())" }
        return $text
    }
    finally { $process.Dispose() }
}

function Split-GitList([string] $Text) { return @($Text.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) }

# Ordinal string tests for evidence. PowerShell's -ceq/-cin compare culturally and
# ignore format characters (U+00AD, U+200B) and NUL, so "C<U+00AD>" -ceq "C".
function Test-Ordinal($Value, [string] $Expected) { return $Value -is [string] -and [string]::Equals($Value, $Expected, [StringComparison]::Ordinal) }
function New-OrdinalSet($Values) {
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($value in @($Values)) { if ($value -is [string]) { [void] $set.Add($value) } }
    return , $set
}

# Commands recorded into the current step's receipt record (numeric-policy
# evidence requires its exact generation command).
function Add-HarnessCommand([string] $Executable, [string[]] $Arguments) {
    $script:HarnessCommands.Add([ordered]@{ executable = $Executable; arguments = $Arguments })
}

function Invoke-Dotnet([string[]] $Arguments, [string] $Reason) {
    Add-HarnessCommand 'dotnet' $Arguments
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & dotnet @Arguments | Out-Host
    $exitCode = $LASTEXITCODE
    Write-Host "TIMING dotnet $($Arguments[0]) ($Reason): $([math]::Round($timer.Elapsed.TotalSeconds, 1))s, exit $exitCode"
    return $exitCode
}

function Read-Json([string] $Path) {
    try { return Get-Content -Raw -LiteralPath $Path | ConvertFrom-Json -Depth 100 }
    catch { throw "Malformed JSON: $Path ($($_.Exception.Message))" }
}

# Atomic write: a reader never observes a partial file.
function Write-HarnessJson([string] $Path, $Value) {
    $parent = Split-Path -Parent $Path
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
    $temporary = Join-Path $parent ([IO.Path]::GetFileName($Path) + '.' + [guid]::NewGuid().ToString('N'))
    try {
        [IO.File]::WriteAllText($temporary, ($Value | ConvertTo-Json -Depth 40), [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($temporary, $Path, $true)
    }
    finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
}

function Get-JsonIdentity($Value) {
    $bytes = [Text.Encoding]::UTF8.GetBytes(($Value | ConvertTo-Json -Depth 40 -Compress))
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
}

function Get-FileSha256([string] $Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Get-RelativePath([string] $Path) { return [IO.Path]::GetRelativePath($script:RepositoryRoot, $Path).Replace('\', '/') }

function Read-Profiles { return Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json') }

# Writable parent for self-test directories: the user temp directory, else the
# ignored repository-local artifacts/harness-tmp (sandboxed hosts).
function Get-GeneratedTempParent {
    foreach ($parent in @([IO.Path]::GetTempPath(), (Join-Path $script:RepositoryRoot 'artifacts/harness-tmp'))) {
        try {
            $probe = Join-Path $parent ('buk-harness-probe-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Force -Path $probe | Out-Null
            Remove-Item -LiteralPath $probe -Force
            return [IO.Path]::GetFullPath($parent)
        }
        catch { continue }
    }
    throw 'no writable harness temp directory'
}

function New-GeneratedDirectory([string] $Prefix) {
    $path = Join-Path (Get-GeneratedTempParent) ($Prefix + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $path | Out-Null
    return $path
}

# Deletes a generated directory only when it is a named child of $AllowedParent
# (default: the temp parent), retrying briefly for Windows file locks.
function Remove-GeneratedDirectory([string] $Path, [string] $NamePattern, [string] $AllowedParent = (Get-GeneratedTempParent)) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $allowedPrefix = [IO.Path]::GetFullPath($AllowedParent).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolved) -notlike $NamePattern) {
        throw "unsafe generated-directory cleanup target '$resolved'"
    }
    foreach ($attempt in 1..8) {
        if (-not (Test-Path -LiteralPath $resolved)) { return }
        try { Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction Stop; return }
        catch { if ($attempt -eq 8) { throw } else { Start-Sleep -Milliseconds (50 * $attempt * $attempt) } }
    }
}

function Assert-HarnessRejects([string] $Name, [string] $Expected, [scriptblock] $Action) {
    $reason = $null
    try { & $Action | Out-Null } catch { $reason = $_.Exception.Message }
    if (-not $reason -or $reason -notlike "*$Expected*") { throw "harness case '$Name' expected '$Expected', got '$reason'" }
}

# ---- Candidate identity and Git state ----

function Get-ProspectiveTrackedFiles {
    $paths = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in Split-GitList (Invoke-HarnessGit @('ls-files', '-z', '--cached', '--others', '--exclude-standard'))) {
        # Deletions are bound by the prospective Git tree, not phantom bytes.
        if (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $path)) { [void] $paths.Add($path) }
    }
    return @($paths)
}

# SHA-256 over (path, length, bytes) of $Paths in ordinal order; a missing path
# hashes differently from an empty file.
function Get-TrackedContentDigest([string[]] $Paths = (Get-ProspectiveTrackedFiles)) {
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        $ordered = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
        foreach ($relative in $Paths) { [void] $ordered.Add($relative) }
        foreach ($relative in $ordered) {
            $hash.AppendData([Text.Encoding]::UTF8.GetBytes($relative.Replace('\', '/') + "`0"))
            $fullPath = Join-Path $script:RepositoryRoot $relative
            if (Test-Path -LiteralPath $fullPath) {
                $bytes = [IO.File]::ReadAllBytes($fullPath)
                $hash.AppendData([Text.Encoding]::ASCII.GetBytes($bytes.LongLength.ToString([Globalization.CultureInfo]::InvariantCulture) + "`0"))
                $hash.AppendData($bytes)
            }
            else { $hash.AppendData([Text.Encoding]::ASCII.GetBytes("-1`0")) }
        }
        return [Convert]::ToHexString($hash.GetHashAndReset()).ToLowerInvariant()
    }
    finally { $hash.Dispose() }
}

# Git tree of the complete prospective worktree (tracked edits, modes, deletions
# and unignored additions), written through a temporary copy of the index.
function Get-ProspectiveTree {
    $flags = Split-GitList (Invoke-HarnessGit @('ls-files', '-v', '-z'))
    if (@($flags | Where-Object { $_[0] -cmatch '[a-zS]' }).Count -gt 0) { throw 'unsupported assume-unchanged/skip-worktree index flags; restore ordinary index tracking before settlement' }
    $directory = Join-Path $script:RepositoryRoot '.buk/indexes'
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $temporary = Join-Path $directory ([guid]::NewGuid().ToString('N'))
    try {
        $indexPath = (Invoke-HarnessGit @('rev-parse', '--path-format=absolute', '--git-path', 'index')).Trim()
        if (Test-Path -LiteralPath $indexPath) { Copy-Item -LiteralPath $indexPath -Destination $temporary }
        else { $null = Invoke-HarnessGit @('read-tree', 'HEAD') $temporary }
        $null = Invoke-HarnessGit @('add', '--all', '--', '.') $temporary
        return (Invoke-HarnessGit @('write-tree') $temporary).Trim()
    }
    finally { foreach ($path in @($temporary, ($temporary + '.lock'))) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path } } }
}

# Complete changed-path inventory; renames appear as deletion plus addition.
function Get-ChangedPaths([string] $Base, [string] $Tree) {
    return @(Split-GitList (Invoke-HarnessGit @('diff', '--name-only', '--no-renames', '-z', $Base, $Tree)))
}

function Get-CurrentBranch { return (Invoke-HarnessGit @('branch', '--show-current')).Trim() }
function Test-CleanWorktree { return -not (Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all')) }
function Test-GitReference([string] $Reference) { try { $null = Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', $Reference); return $true } catch { return $false } }

# The branch flow trusts only refs/remotes/origin/main. Fetching refreshes it
# (remote-tracking refs mirror the remote, hence '+'); reading never fetches.
function Update-OriginMain {
    $null = Invoke-HarnessGit @('fetch', '--no-tags', 'origin', '+refs/heads/main:refs/remotes/origin/main')
    return (Invoke-HarnessGit @('rev-parse', '--verify', 'refs/remotes/origin/main^{commit}')).Trim()
}

function Get-OriginMainTip { try { return (Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', 'refs/remotes/origin/main^{commit}')).Trim() } catch { return $null } }

# ls-remote patterns match ref tails (refs/heads/x/refs/heads/main matches
# refs/heads/main), so only the exact ref name counts.
function Get-RemoteTip([string] $Reference) {
    foreach ($line in (Invoke-HarnessGit @('ls-remote', 'origin', $Reference)).Split("`n", [StringSplitOptions]::RemoveEmptyEntries)) {
        $object, $name = $line.TrimEnd("`r").Split("`t", 2)
        if (Test-Ordinal $name $Reference) { return $object }
    }
    return $null
}

# Parents of $Commit (rev-list --parents prints the commit first).
function Get-CommitParents([string] $Commit) { return @((Invoke-HarnessGit @('rev-list', '--parents', '-n', '1', $Commit)).Trim().Split(' ') | Select-Object -Skip 1) }

# Slice-branch candidate context: HEAD is a named branch other than main
# (compared case-insensitively) and the worktree is clean. The committed slice is
# then the candidate with base = merge-base(HEAD, origin/main). $null means the
# worktree candidate (local main, detached HEAD or uncommitted work).
function Get-SliceBranchContext([switch] $Fetch) {
    $branch = Get-CurrentBranch
    if (-not $branch -or $branch -ieq 'main' -or -not (Test-CleanWorktree)) { return $null }
    $remote = if ($Fetch) { Update-OriginMain } else { Get-OriginMainTip }
    if (-not $remote) { throw 'slice-branch identity requires refs/remotes/origin/main; run identity or validate (they fetch it) or git fetch origin main' }
    return [ordered]@{ branch = $branch; remoteMain = $remote; base = (Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim() }
}

# Candidate identity (identity/validate/publish/land). Worktree candidate: base
# HEAD plus the prospective tree. Clean slice branch: base merge-base(HEAD,
# origin/main) and tree HEAD^{tree}, so the reviewed paths are the branch diff.
function Get-CandidateIdentity([switch] $Fetch) {
    $slice = Get-SliceBranchContext -Fetch:$Fetch
    $tree = Get-ProspectiveTree
    if ($slice -and $tree -cne (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()) { throw 'clean slice branch prospective tree differs from HEAD^{tree}' }
    return [ordered]@{
        baseIdentity = if ($slice) { $slice.base } else { (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() }
        trackedContentDigest = Get-TrackedContentDigest
        treeIdentity = $tree
    }
}

function Assert-SameIdentity($Expected, $Actual) {
    foreach ($field in @('baseIdentity', 'trackedContentDigest', 'treeIdentity')) {
        if ($Expected.$field -isnot [string] -or -not (Test-Ordinal $Actual.$field $Expected.$field)) { throw "settled identity changed: $field" }
    }
}

# Shared preconditions of every command that pushes: no unfinished Git operation
# and one identical origin fetch/push URL (aliases and multiple destinations must
# be reconciled explicitly rather than assumed to be one repository).
function Assert-PushPreconditions([string] $Command) {
    foreach ($state in @('MERGE_HEAD', 'CHERRY_PICK_HEAD', 'REVERT_HEAD', 'rebase-merge', 'rebase-apply', 'sequencer')) {
        if (Test-Path -LiteralPath (Invoke-HarnessGit @('rev-parse', '--path-format=absolute', '--git-path', $state)).Trim()) { throw "unfinished Git operation: $state" }
    }
    $fetchUrls = @((Invoke-HarnessGit @('remote', 'get-url', '--all', 'origin')).Trim().Split("`n"))
    $pushUrls = @((Invoke-HarnessGit @('remote', 'get-url', '--push', '--all', 'origin')).Trim().Split("`n"))
    if ($fetchUrls.Count -ne 1 -or $pushUrls.Count -ne 1 -or $fetchUrls[0] -cne $pushUrls[0]) { throw "$Command requires one identical origin fetch/push destination; reconcile distinct URLs explicitly" }
}

# Pushes $Head to origin main without force and confirms the remote tip.
function Push-VerifiedMain([string] $Head, [string] $Failure) {
    try {
        $null = Invoke-HarnessGit @('push', 'origin', "${Head}:refs/heads/main")
        if ((Get-RemoteTip 'refs/heads/main') -cne $Head) { throw 'remote main tip does not equal the pushed commit' }
    }
    catch { throw "$Failure $($_.Exception.Message)" }
}

# ---- Verified Release build stamp ----

# Admitted MSBuild project graph in dependency order. Only literal items without
# conditions, imports, targets or tasks are admitted, so the hashed inputs are
# exactly what MSBuild compiles. Projects and their explicit items must belong to
# the candidate: an ignored file would build without being reviewed or landed.
function Get-BuildProjectGraph {
    $root = $script:RepositoryRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $candidate = New-OrdinalSet (Get-ProspectiveTrackedFiles)
    $projects = @(foreach ($directory in @('src', 'tests')) {
        Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot $directory) -Filter '*.fsproj' -File -Recurse | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
    })
    if ($projects.Count -eq 0) { throw 'Release project graph is missing' }
    $nodes = @(foreach ($project in $projects) {
        [xml] $document = Get-Content -LiteralPath $project.FullName -Raw
        if ($document.Project.Sdk -ne 'Microsoft.NET.Sdk' -or $document.SelectNodes('//Import|//Target|//UsingTask').Count -gt 0) { throw "unsupported MSBuild project behavior: $($project.FullName)" }
        $path = Get-RelativePath $project.FullName
        if (-not $candidate.Contains($path)) { throw "MSBuild project is not part of the candidate (Git-ignored or missing): $path" }
        $inputs = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
        [void] $inputs.Add($path)
        $references = [Collections.Generic.List[string]]::new()
        foreach ($item in $document.SelectNodes('//Compile|//None|//Content|//EmbeddedResource|//ProjectReference')) {
            $include = $item.GetAttribute('Include')
            if (-not $include -or $include -match '[*?;$]' -or $item.HasAttribute('Condition') -or
                ($item.ParentNode -is [Xml.XmlElement] -and $item.ParentNode.HasAttribute('Condition'))) { throw "unsupported MSBuild item in $path" }
            $absolute = [IO.Path]::GetFullPath((Join-Path $project.DirectoryName $include))
            if (-not $absolute.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw "MSBuild input escapes the repository: $include" }
            if ($item.LocalName -eq 'ProjectReference') { $references.Add((Get-RelativePath $absolute)); continue }
            $relative = Get-RelativePath $absolute
            if (-not $candidate.Contains($relative)) { throw "MSBuild input is not part of the candidate (Git-ignored or missing): $relative" }
            [void] $inputs.Add($relative)
        }
        foreach ($file in Get-ChildItem -LiteralPath $project.DirectoryName -File -Recurse) {
            if ($file.FullName -match '[\\/](bin|obj)[\\/]' -or $file.Extension -notin @('.fs', '.fsi', '.props', '.targets')) { continue }
            if ($file.Extension -in @('.props', '.targets')) {
                [xml] $import = Get-Content -LiteralPath $file.FullName -Raw
                if ($import.SelectNodes('//Import|//Target|//UsingTask').Count -gt 0) { throw "unsupported MSBuild behavior: $($file.FullName)" }
            }
            [void] $inputs.Add((Get-RelativePath $file.FullName))
        }
        $assembly = @($document.SelectNodes('//AssemblyName') | Select-Object -First 1)
        [pscustomobject]@{
            path = $path; full = $project.FullName; directory = $project.DirectoryName
            assembly = if ($assembly.Count) { $assembly[0].InnerText } else { $project.BaseName }
            references = @($references); inputs = @($inputs)
        }
    })
    $byPath = @{}
    foreach ($node in $nodes) { $byPath[$node.path] = $node }
    $ordered = [Collections.Generic.List[object]]::new()
    $pending = [Collections.Generic.List[object]]::new()
    foreach ($node in $nodes) { $pending.Add($node) }
    while ($pending.Count) {
        $advanced = $false
        foreach ($node in @($pending)) {
            foreach ($reference in $node.references) { if (-not $byPath.ContainsKey($reference)) { throw "unknown project reference: $reference" } }
            if (@($node.references | Where-Object { $_ -cnotin @($ordered.path) }).Count -eq 0) { $ordered.Add($node); [void] $pending.Remove($node); $advanced = $true }
        }
        if (-not $advanced) { throw 'cyclic Release project graph' }
    }
    return @($ordered)
}

# Repository-level build/restore definition inputs, including every Directory.*
# file on the ancestor chain of each project inside the repository. Such files
# outside the repository, response files and shared imports/targets are refused.
function Get-SharedBuildInputs($Projects) {
    $names = @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'Directory.Solution.props', 'Directory.Solution.targets')
    $paths = @('Buk.sln', 'global.json', 'NuGet.Config', '.config/dotnet-tools.json') + $names
    $paths += @(Get-ChildItem -LiteralPath $script:RepositoryRoot -File | Where-Object { $_.Extension -in @('.props', '.targets') } | ForEach-Object Name)
    $root = $script:RepositoryRoot.TrimEnd('\', '/')
    $directories = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($project in $Projects) {
        $directory = $project.directory
        while ($directory -and $directories.Add($directory)) {
            $parent = [IO.Path]::GetDirectoryName($directory)
            if ($parent -eq $directory) { break }
            $directory = $parent
        }
    }
    foreach ($directory in $directories) {
        if (Test-Path -LiteralPath (Join-Path $directory 'Directory.Build.rsp')) { throw "unsupported MSBuild response file: $(Join-Path $directory 'Directory.Build.rsp')" }
        $inside = $directory.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or $directory.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
        foreach ($name in $names) {
            $full = Join-Path $directory $name
            if ($inside) { $paths += Get-RelativePath $full } elseif (Test-Path -LiteralPath $full) { throw "unsupported ambient MSBuild input: $full" }
        }
    }
    $paths = @($paths | Sort-Object -Unique)
    foreach ($path in $paths | Where-Object { $_ -match '\.(props|targets)$' }) {
        $full = Join-Path $script:RepositoryRoot $path
        if (-not (Test-Path -LiteralPath $full)) { continue }
        [xml] $document = Get-Content -LiteralPath $full -Raw
        if ($document.SelectNodes('//Import|//Target|//UsingTask').Count -gt 0) { throw "unsupported shared MSBuild behavior: $path" }
    }
    return $paths
}

function Get-ReleaseTargetSuffix {
    [xml] $properties = Get-Content -LiteralPath (Join-Path $script:RepositoryRoot 'Directory.Build.props') -Raw
    $framework = @($properties.SelectNodes('//TargetFramework') | Select-Object -First 1)
    if ($framework.Count -ne 1 -or -not $framework[0].InnerText -or $framework[0].InnerText -match '[$;*?]') { throw 'unsupported Release target framework' }
    $rid = if ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64' } else { throw 'unsupported Release host platform' }
    return [IO.Path]::Combine($framework[0].InnerText, $rid)
}

function Get-ProjectOutputDirectory($Project) {
    $directory = [IO.Path]::Combine($Project.directory, 'bin', 'Release', (Get-ReleaseTargetSuffix))
    if (-not (Test-Path -LiteralPath (Join-Path $directory "$($Project.assembly).dll"))) { throw "Release assembly is missing: $($Project.path)" }
    return $directory
}

function Get-ProjectReferenceIdentity($Project) {
    $path = [IO.Path]::Combine($Project.directory, 'obj', 'Release', (Get-ReleaseTargetSuffix), 'ref', "$($Project.assembly).dll")
    if (Test-Path -LiteralPath $path) { return Get-FileSha256 $path } else { return $null }
}

# Build inputs: project graph shape, shared definitions, restore inputs and the
# per-project compile inputs (content, never timestamps).
function Get-BuildInputFacts($Projects) {
    $shared = @(Get-SharedBuildInputs $Projects)
    $lockFiles = @($Projects | ForEach-Object { Get-RelativePath (Join-Path $_.directory 'packages.lock.json') })
    return [ordered]@{
        graphIdentity = Get-JsonIdentity @($Projects | ForEach-Object { [ordered]@{ path = $_.path; assembly = $_.assembly; references = @($_.references) } })
        sharedIdentity = Get-TrackedContentDigest $shared
        restoreInputIdentity = Get-TrackedContentDigest (@($shared) + @($Projects.path) + $lockFiles)
        projectInputs = @($Projects | ForEach-Object { [ordered]@{ path = $_.path; digest = Get-TrackedContentDigest $_.inputs } })
    }
}

# Input facts plus restore assets, reference assemblies, toolchain and every
# Release output byte; this is exactly what a build stamp records.
function Get-ReleaseBuildFacts($Projects) {
    $facts = Get-BuildInputFacts $Projects
    $restoreOutputs = @(foreach ($project in $Projects) {
        $obj = Join-Path $project.directory 'obj'
        foreach ($name in @('project.assets.json', 'project.nuget.cache')) { Get-RelativePath (Join-Path $obj $name) }
        if (Test-Path -LiteralPath $obj) { Get-ChildItem -LiteralPath $obj -File -Filter '*.nuget.g.*' | ForEach-Object { Get-RelativePath $_.FullName } }
    })
    $segment = [IO.Path]::DirectorySeparatorChar + [IO.Path]::Combine('bin', 'Release', (Get-ReleaseTargetSuffix)) + [IO.Path]::DirectorySeparatorChar
    $outputs = @(foreach ($directory in @('src', 'tests')) {
        Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot $directory) -File -Recurse | Where-Object { $_.FullName.Contains($segment, [StringComparison]::OrdinalIgnoreCase) } | ForEach-Object { Get-RelativePath $_.FullName }
    })
    $facts.restoreOutputIdentity = Get-TrackedContentDigest $restoreOutputs
    $facts.referenceOutputs = @($Projects | ForEach-Object { [ordered]@{ path = $_.path; digest = Get-ProjectReferenceIdentity $_ } })
    $facts.toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
    $facts.outputIdentity = if ($outputs.Count) { Get-TrackedContentDigest $outputs } else { $null }
    return $facts
}

function Get-BuildStampPath { return Join-Path $script:RepositoryRoot '.buk/build/release.json' }
function Read-BuildStamp { $path = Get-BuildStampPath; if (Test-Path -LiteralPath $path) { return Read-Json $path } else { return $null } }
function Remove-BuildStamp { $path = Get-BuildStampPath; if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path } }

function Write-BuildStamp($Facts) {
    $stamp = [ordered]@{ schemaVersion = $script:BuildStampSchema }
    foreach ($key in $Facts.Keys) { $stamp[$key] = $Facts[$key] }
    $stamp.timestampUtc = [DateTimeOffset]::UtcNow.ToString('O')
    Write-HarnessJson (Get-BuildStampPath) $stamp
}

# 'reuse' when every stamped fact matches, 'incremental' when only project
# compile inputs changed, otherwise 'full' (no/foreign stamp, no outputs, or a
# changed graph, definition, restore, reference, toolchain or output identity).
function Get-BuildDecision($Stamp, $Facts) {
    if ($null -eq $Stamp -or $Stamp.schemaVersion -cne $script:BuildStampSchema -or -not $Facts.outputIdentity) { return 'full' }
    $drift = @($Facts.Keys | Where-Object { (Get-JsonIdentity $Stamp.$_) -cne (Get-JsonIdentity $Facts[$_]) })
    if ($drift.Count -eq 0) { return 'reuse' }
    if ($drift.Count -eq 1 -and $drift[0] -ceq 'projectInputs') { return 'incremental' }
    return 'full'
}

function Test-CurrentReleaseBuild {
    try { return (Get-BuildDecision (Read-BuildStamp) (Get-ReleaseBuildFacts @(Get-BuildProjectGraph))) -ceq 'reuse' } catch { return $false }
}

function Assert-ReleaseBuild {
    if (-not (Test-CurrentReleaseBuild)) { throw 'this step requires the current verified Release build; run build (or rebuild and revalidate the candidate)' }
}

function Assert-RebuildAllowed {
    if ($script:RequireVerifiedBuild) { throw 'a Release rebuild is forbidden while concurrent validation steps read the build outputs' }
}

function Assert-BuildUnchanged([string] $InputIdentity, [string] $ToolchainIdentity) {
    if ($InputIdentity -cne (Get-JsonIdentity (Get-BuildInputFacts @(Get-BuildProjectGraph)))) { throw 'build inputs changed during the Release build; no build stamp was issued' }
    if ($ToolchainIdentity -cne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'build toolchain changed during the Release build; no build stamp was issued' }
}

# Reuses a verified stamp, rebuilds only changed projects (and dependents whose
# reference assembly changed), or falls back to the authoritative full build.
function Ensure-ReleaseBuild {
    Add-HarnessCommand 'harness' @('verify-release')
    if ($script:RequireVerifiedBuild) {
        Assert-ReleaseBuild
        Write-Host 'BUILD verified (concurrent validation steps forbid rebuilding)'
        return
    }
    $projects = @(Get-BuildProjectGraph)
    $stamp = Read-BuildStamp
    $facts = Get-ReleaseBuildFacts $projects
    $decision = Get-BuildDecision $stamp $facts
    Write-Host "BUILD $decision"
    if ($decision -ceq 'incremental') { Invoke-IncrementalReleaseBuild $projects $stamp $facts }
    elseif ($decision -ceq 'full') { Invoke-FullReleaseBuild }
}

# Authoritative build: locked restore plus a full Release rebuild. A failed or
# interrupted build, or inputs/toolchain changing meanwhile, issues no stamp.
function Invoke-FullReleaseBuild {
    Assert-RebuildAllowed
    Remove-BuildStamp
    $projects = @(Get-BuildProjectGraph)
    $inputIdentity = Get-JsonIdentity (Get-BuildInputFacts $projects)
    $toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
    Invoke-Restore -Locked
    if ((Invoke-Dotnet @('build', (Get-Workspace), '--configuration', 'Release', '--no-restore', '-t:Rebuild') 'full Release rebuild') -ne 0) { throw 'Release rebuild failed; no build stamp was issued' }
    Assert-BuildUnchanged $inputIdentity $toolchainIdentity
    Write-BuildStamp (Get-ReleaseBuildFacts $projects)
}

function Invoke-IncrementalReleaseBuild($Projects, $Stamp, $Before) {
    Assert-RebuildAllowed
    Remove-BuildStamp
    $changedReferences = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $priorInputs = @($Stamp.projectInputs)
    for ($index = 0; $index -lt $Projects.Count; $index++) {
        $project = $Projects[$index]
        $sourceChanged = $priorInputs[$index].path -cne $project.path -or $priorInputs[$index].digest -cne $Before.projectInputs[$index].digest
        if (-not $sourceChanged -and @($project.references | Where-Object { $changedReferences.Contains($_) }).Count -eq 0) { continue }
        $oldReference = $Before.referenceOutputs[$index].digest
        if ((Invoke-Dotnet @('build', $project.full, '--configuration', 'Release', '--no-restore', '-t:Rebuild', '-p:BuildProjectReferences=false') "project $($project.path)") -ne 0) {
            throw "incremental Release rebuild failed: $($project.path)"
        }
        $newReference = Get-ProjectReferenceIdentity $project
        if (-not $oldReference -or -not $newReference -or $oldReference -cne $newReference) { [void] $changedReferences.Add($project.path) }
        # Dependents keep copies of this project's outputs; refresh them.
        $ownOutputs = @(Get-ChildItem -LiteralPath (Get-ProjectOutputDirectory $project) -File | Where-Object { $_.Name -ceq $project.assembly -or $_.Name.StartsWith($project.assembly + '.', [StringComparison]::Ordinal) })
        if ($ownOutputs.Count -eq 0) { throw "own Release outputs are missing: $($project.path)" }
        $descendants = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($candidate in $Projects) {
            if (@($candidate.references | Where-Object { $_ -ceq $project.path -or $descendants.Contains($_) }).Count -eq 0) { continue }
            [void] $descendants.Add($candidate.path)
            $destination = Get-ProjectOutputDirectory $candidate
            foreach ($output in $ownOutputs) { Copy-Item -LiteralPath $output.FullName -Destination (Join-Path $destination $output.Name) -Force }
        }
        Write-Host "BUILD project $($project.path); reference changed: $($changedReferences.Contains($project.path))"
    }
    $inputKeys = @('graphIdentity', 'sharedIdentity', 'restoreInputIdentity', 'projectInputs')
    $inputs = [ordered]@{}
    foreach ($key in $inputKeys) { $inputs[$key] = $Before[$key] }
    Assert-BuildUnchanged (Get-JsonIdentity $inputs) $Before.toolchainIdentity
    Write-BuildStamp (Get-ReleaseBuildFacts $Projects)
}

# ---- Test evidence ----

function Get-TestOutputIdentity {
    $tests = @(Get-BuildProjectGraph | Where-Object { $_.path -like 'tests/*' })
    if ($tests.Count -ne 1) { throw 'expected one Release test project' }
    return Get-TrackedContentDigest @(Get-ChildItem -LiteralPath (Get-ProjectOutputDirectory $tests[0]) -File -Recurse | ForEach-Object { Get-RelativePath $_.FullName })
}

# Identities a test run must leave unchanged: the complete tracked candidate, the
# Release build inputs and the test project's output bytes.
function Get-TestRunIdentity {
    return [ordered]@{ tracked = Get-TrackedContentDigest; build = Get-JsonIdentity (Get-BuildInputFacts @(Get-BuildProjectGraph)); testOutput = Get-TestOutputIdentity }
}

# Build-input or test-output drift (or an unobservable after-state) means the
# stamp may no longer describe the binaries under test, so it is deleted. Other
# tracked drift (a documentation edit) still refuses the evidence but keeps the stamp.
function Assert-TestRunIdentity($Before, [scriptblock] $Observe = { Get-TestRunIdentity }) {
    $after = $null
    try { $after = & $Observe } catch { $after = $null }
    if ($null -eq $after -or $Before.build -cne $after.build -or $Before.testOutput -cne $after.testOutput) {
        Remove-BuildStamp
        throw 'test inputs changed during execution; no test evidence was issued'
    }
    if ($Before.tracked -cne $after.tracked) { throw 'tracked content changed during test execution; no test evidence was issued (Release build stamp retained)' }
}

# Reads TRX files: every run must be complete, execute tests, pass them all and
# have per-test outcomes that agree with the counters.
function Read-TestEvidence([string[]] $Files, [string] $TestFilter) {
    $files = @($Files | Where-Object { $_ })
    if ($files.Count -eq 0) { throw 'test run produced no fresh TRX results' }
    $executed = 0L; $passed = 0L; $skipped = 0L
    $reports = @(foreach ($file in $files) {
        try { [xml] $result = Get-Content -LiteralPath $file -Raw } catch { throw "malformed TRX result '$([IO.Path]::GetFileName($file))'" }
        $summary = $result.TestRun.ResultSummary
        $counters = $summary.Counters
        if (-not $counters -or $summary.outcome -notin @('Completed', 'Passed')) { throw 'TRX result is incomplete or failed' }
        foreach ($name in @('total', 'executed', 'passed', 'failed', 'error', 'aborted', 'timeout', 'notExecuted')) {
            if ($counters.$name -notmatch '^\d+$') { throw "TRX counter '$name' is missing or invalid" }
        }
        if ([long]$counters.executed -eq 0 -or [long]$counters.passed -ne [long]$counters.executed -or
            ([long]$counters.failed + [long]$counters.error + [long]$counters.aborted + [long]$counters.timeout) -ne 0) {
            throw 'TRX must contain executed passing tests and no failed/error/aborted/timed-out tests'
        }
        $results = @($result.TestRun.Results.UnitTestResult)
        if ($results.Count -ne [long]$counters.total -or [long]$counters.total -ne ([long]$counters.executed + [long]$counters.notExecuted) -or
            @($results | Where-Object outcome -EQ 'NotExecuted').Count -ne [long]$counters.notExecuted -or
            @($results | Where-Object outcome -EQ 'Passed').Count -ne [long]$counters.passed -or
            @($results | Where-Object { $_.outcome -notin @('Passed', 'NotExecuted') }).Count -gt 0) { throw 'TRX test results disagree with counters' }
        $executed += [long]$counters.executed; $passed += [long]$counters.passed; $skipped += [long]$counters.notExecuted
        [ordered]@{ path = Get-RelativePath $file; sha256 = Get-FileSha256 $file; passedTests = @($results | Where-Object outcome -EQ 'Passed' | ForEach-Object testName) }
    })
    return [ordered]@{ filter = $TestFilter; executed = $executed; passed = $passed; skipped = $skipped; reports = $reports }
}

# Every test step carries evidence whose TRX files are unchanged and still read
# back to the recorded counts; Linux evidence also names its image and toolchain.
function Assert-ReceiptTestEvidence($Results) {
    foreach ($step in $Results) {
        if ($step.step -cin @('tests', 'linux-native') -and -not $step.tests) { throw "receipt missing test evidence for '$($step.step)'" }
        if ($null -eq $step.tests) { continue }
        foreach ($test in @($step.tests)) {
            if ($null -eq $test -or @($test.reports).Count -eq 0) { throw 'receipt test evidence contains an empty entry' }
            $paths = @(foreach ($report in $test.reports) {
                $path = Join-Path $script:RepositoryRoot $report.path
                if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileSha256 $path) -cne $report.sha256) { throw 'receipt TRX report is missing or changed' }
                $path
            })
            $actual = Read-TestEvidence $paths $test.filter
            if ($test.executed -ne $actual.executed -or $test.passed -ne $actual.passed -or $test.skipped -ne $actual.skipped -or
                (Get-JsonIdentity @($test.reports)) -cne (Get-JsonIdentity @($actual.reports))) { throw 'receipt test evidence disagrees with TRX' }
            if ($step.step -ceq 'linux-native' -and (-not $test.imageIdentity -or -not $test.toolchain -or
                $test.toolchainIdentity -cne (Get-JsonIdentity $test.toolchain))) { throw 'receipt Linux execution identity is missing or inconsistent' }
        }
    }
}

# ---- Numeric-policy evidence ----

# A profile that was strict at the base must stay strict with exactly one
# numeric-policy step, whichever profile the candidate selects.
function Assert-NoStrictNumericDowngrade($Profiles, [string] $BaseIdentity) {
    $relative = 'development/agent-workflow-profiles.json'
    if (-not (Invoke-HarnessGit @('ls-tree', '--name-only', $BaseIdentity, '--', $relative))) { return }
    $base = (Invoke-HarnessGit @('show', "${BaseIdentity}:$relative")) | ConvertFrom-Json -Depth 100
    foreach ($property in $base.profiles.PSObject.Properties | Where-Object { $_.Value.numericPolicyMode -ceq 'strict' }) {
        $current = $Profiles.profiles.($property.Name)
        if ($null -eq $current -or $current.numericPolicyMode -cne 'strict' -or @($current.rootSteps | Where-Object { $_ -ceq 'numeric-policy' }).Count -ne 1) {
            throw "published strict numeric policy cannot be downgraded: $($property.Name)"
        }
    }
}

# The selected profile's numeric-policy step produced exactly one report with its
# exact generation command, the report is unchanged and agrees with the receipt,
# strict mode is fully compliant, and the current compiler re-verifies its inputs.
function Assert-ReceiptNumericPolicyEvidence([string] $ProfileName, $Results, [string] $BaseIdentity) {
    $profiles = Read-Profiles
    Assert-NoStrictNumericDowngrade $profiles $BaseIdentity
    $profileData = $profiles.profiles.$ProfileName
    $mode = $profileData.numericPolicyMode
    $steps = @($Results | Where-Object step -CEQ 'numeric-policy')
    $evidence = @($Results | ForEach-Object { @($_.numericPolicy) } | Where-Object { $null -ne $_ })
    if ('numeric-policy' -cnotin @($profileData.rootSteps)) {
        if ($mode -or $steps.Count -or $evidence.Count) { throw 'numeric-policy evidence does not belong to the selected profile' }
        return
    }
    if ($mode -cnotin @('report', 'strict')) { throw 'numeric-policy profile requires report or strict mode' }
    if ($steps.Count -ne 1 -or @($steps[0].numericPolicy).Count -ne 1 -or $evidence.Count -ne 1) { throw 'receipt requires exactly one executed numeric-policy report' }
    $record = $evidence[0]
    $root = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot 'lib'))
    if ($record.mode -cne $mode -or $record.root -cne $root) { throw 'numeric-policy receipt root or mode mismatch' }
    $path = Join-Path $script:RepositoryRoot $record.path
    $arguments = @('numeric-policy', $root, '--out', $path) + @(if ($mode -ceq 'strict') { '--strict' })
    $generation = @($steps[0].commands | Where-Object { $_.arguments[0] -ceq 'numeric-policy' -and $_.arguments[1] -cne 'verify-inputs' })
    if ($generation.Count -ne 1 -or $generation[0].executable -cne 'bukc' -or (Get-JsonIdentity @($generation[0].arguments)) -cne (Get-JsonIdentity $arguments)) {
        throw 'numeric-policy receipt requires its exact generation command'
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileSha256 $path) -cne $record.sha256) { throw 'numeric-policy report is missing or changed' }
    $report = Read-Json $path
    if ($report.schemaVersion -cne 'buk.numeric-policy.v2' -or $report.root -cne $root -or $report.strict -isnot [bool] -or $report.strict -ne ($mode -ceq 'strict') -or
        $report.inventoryIdentity -cne $record.inventoryIdentity -or $report.compliant -isnot [bool] -or $report.compliant -ne $record.compliant -or
        $report.violations -ne $record.violations) { throw 'numeric-policy report disagrees with receipt evidence' }
    if ($mode -ceq 'strict' -and (-not $report.compliant -or $report.violations -ne 0 -or @($report.unqualifiedSources).Count -ne 0 -or
        @($report.qualifications | Where-Object { -not $_.passed }).Count -ne 0 -or @($report.files | ForEach-Object diagnostics).Count -ne 0)) { throw 'strict numeric policy did not pass' }
    # Rediscovers source membership and target/native/authority inputs (~1s).
    Invoke-BukCompiler @('numeric-policy', 'verify-inputs', $root, $path) -RequireCurrentBuild
}

# ---- Tiered review evidence ----

function Get-RequiredReviewStandards([string[]] $Paths) {
    'development/buk-code-standards.md'
    'development/buk-stdlib-code-standards.md'
    if (@($Paths | Where-Object { $_ -match '\.(fs|fsi|fsx|fsproj)$|fsharp-code-standards' }).Count -gt 0) { 'development/fsharp-code-standards.md' }
}

function Assert-ReviewStandards($Entries, [string[]] $Required) {
    if ($null -eq $Entries -or $Required.Count -eq 0 -or @($Entries).Count -ne $Required.Count) { throw 'each review must acknowledge all required code standards' }
    $canonical = New-OrdinalSet $Required
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($entry in $Entries) {
        if ($null -eq $entry -or $entry.path -isnot [string] -or -not $canonical.Contains($entry.path) -or -not $seen.Add($entry.path)) { throw 'review standards contain duplicate or noncanonical paths' }
        if ($entry.applied -isnot [bool] -or -not $entry.applied -or $entry.sha256 -isnot [string] -or $entry.sha256 -cnotmatch '\A[a-f0-9]{64}\z') { throw 'review standards require applied=true and an exact SHA256' }
        $standardPath = Join-Path $script:RepositoryRoot $entry.path
        if (-not (Test-Path -LiteralPath $standardPath -PathType Leaf) -or (Get-FileSha256 $standardPath) -cne $entry.sha256) { throw "review standard is missing or changed: $($entry.path)" }
    }
}

# Collective lenses: always correctness/architecture, plus path-triggered
# Buk-source ergonomics and harness lenses.
function Get-RequiredReviewLenses([string[]] $Changed) {
    $required = @('correctness', 'architecture')
    if (@($Changed | Where-Object { $_ -match '(^|/)AGENTS\.md$|^AI\.md$|^language/|^std/|^dogfood/|\.buk$|buk-(stdlib-)?code-standards|^\.agents/skills/buk-stdlib/|source-ergonomics|design-improvements' }).Count -gt 0) { $required += 'buk-source-ergonomics' }
    if (@($Changed | Where-Object { $_ -match '^tools/|^development/(agent-workflow|validation-policy)' }).Count -gt 0) { $required += 'harness' }
    return $required
}

$script:ReviewTierReviewers = @{ A = 1; B = 1; C = 3 }

# Minimum review tier of a changed-path set (development/slice-review-policy.md
# mirrors these patterns). C: language/Std design, projection/imports,
# codegen/backend, borrow/relation/async/admission MIR, system Std packages, the
# primitive inventory, the harness (every tools/ path, so weakening this gate
# needs three reviewers) or the profiles (matched case-insensitively, so spelling
# cannot lower the tier). A: every path is Markdown outside language/std, tests,
# roadmap or a status ledger (case-sensitive). Everything else is B, including
# agent configuration such as .claude/settings.json.
function Get-ReviewTier([string[]] $ChangedPaths) {
    $critical = '^language/|^std/|^src/Buk\.Semantics/Projection/|^src/Buk\.Semantics/Imports/|^src/Buk\.Codegen/|^src/Buk\.Backend\.Llvm/|^src/Buk\.Mir/(MirBorrow|Relations|MirRelationInference|MirAsync|MirAdmission)|^lib/Std\.Sys\.|^status/compiler-primitives\.json$|^tools/|^development/agent-workflow-profiles\.json$'
    if (@($ChangedPaths | Where-Object { $_ -match $critical }).Count -gt 0) { return 'C' }
    $low = '^tests/|^roadmap/|^status/(project-state|language-capabilities|stdlib-capabilities|compiler-architecture)\.json$|^CONTEXT\.md$'
    foreach ($path in $ChangedPaths) {
        if (-not ($path -cmatch '\.md$' -and $path -notmatch '^(language|std)/') -and $path -cnotmatch $low) { return 'B' }
    }
    return 'A'
}

# A nonempty report file; a final review report must name the candidate tree, so
# a rebased candidate needs new reports rather than re-acknowledged old ones.
function Read-ReviewReportFile([string] $Relative, [string] $Failure, [string] $TreeIdentity) {
    $path = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $Relative))
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { throw $Failure }
    if ($TreeIdentity -and -not [IO.File]::ReadAllText($path).Contains($TreeIdentity, [StringComparison]::Ordinal)) { throw "review report does not name the candidate tree ${TreeIdentity}: $Relative" }
    return Get-FileSha256 $path
}

# Admits a buk.review.v1 attestation for $Identity: complete changed paths, a
# declared tier at or above Get-ReviewTier, the tier's distinct clear reports
# naming the candidate tree (B also a preReview), collective and per-report
# lenses, current standards and zero unresolved findings, all compared
# ordinally. The returned record binds every file hash, so an identical re-read
# proves nothing changed (Assert-ReviewUnchanged).
function Read-ReviewEvidence([string] $Path, [string] $SelectedProfile, $Identity) {
    if (-not $Path) { throw 'validate requires -ReviewReport <review JSON>; obtain the candidate with the identity command' }
    $attestation = [IO.Path]::GetFullPath($Path, $script:RepositoryRoot)
    $review = Read-Json $attestation
    if (-not (Test-Ordinal $review.schemaVersion 'buk.review.v1') -or -not (Test-Ordinal $review.profile $SelectedProfile)) { throw 'review schema/profile mismatch' }
    Assert-SameIdentity $Identity $review
    if (-not $review.goal) { throw 'review requires a goal' }
    $changed = @(Get-ChangedPaths $Identity.baseIdentity $Identity.treeIdentity)
    $sorted = { param($paths) $array = [string[]] @($paths); [Array]::Sort($array, [StringComparer]::Ordinal); $array -join "`0" }
    if ($changed.Count -eq 0 -or $null -eq $review.paths -or @($review.paths | Where-Object { $_ -isnot [string] }).Count -or -not (Test-Ordinal (& $sorted $review.paths) (& $sorted $changed))) {
        throw 'review paths must name the complete changed tree, including pre-existing changes and deletions'
    }
    $computed = Get-ReviewTier $changed
    $tier = $review.tier
    if ($tier -isnot [string] -or $tier -cnotmatch '\A[ABC]\z') { throw "review requires tier 'A', 'B' or 'C'" }
    if ([string]::CompareOrdinal($tier, $computed) -lt 0) { throw "review tier '$tier' is below the computed tier '$computed' of the changed paths" }
    $minimum = $script:ReviewTierReviewers[$tier]
    $reviewers = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in @($review.reviews)) {
        if ($entry.reviewer -isnot [string] -or -not $entry.reviewer.Trim() -or $entry.reviewer -cmatch '\p{C}') { throw 'each review requires one reviewer name without control or format characters' }
        [void] $reviewers.Add($entry.reviewer.Trim())
    }
    if (@($review.reviews).Count -lt $minimum -or $reviewers.Count -lt $minimum) { throw "tier $tier review requires at least $minimum distinct independent reviewer reports" }
    $preReview = $null
    if ($tier -ceq 'B' -or $null -ne $review.preReview) {
        $failure = 'tier B review requires preReview { reviewer, report } naming a nonempty pre-review report'
        if ($review.preReview.reviewer -isnot [string] -or -not $review.preReview.reviewer -or $review.preReview.report -isnot [string] -or -not $review.preReview.report) { throw $failure }
        $preReview = [ordered]@{ reviewer = $review.preReview.reviewer; report = $review.preReview.report; sha256 = Read-ReviewReportFile $review.preReview.report $failure }
    }
    $lenses = New-OrdinalSet @($review.reviews | ForEach-Object { @($_.lenses) })
    $required = Get-RequiredReviewLenses $changed
    foreach ($lens in $required) { if (-not $lenses.Contains($lens)) { throw "review missing required lens '$lens'" } }
    if ($null -eq $review.unresolvedConfirmedFindings -or @($review.unresolvedConfirmedFindings).Count -ne 0) { throw 'review has unresolved confirmed findings or omits their disposition' }
    $standards = @(Get-RequiredReviewStandards $changed)
    $reports = @(foreach ($entry in $review.reviews) {
        if (-not (Test-Ordinal $entry.verdict 'clear') -or $entry.report -isnot [string] -or -not $entry.report) { throw 'review report is not cleared' }
        # Individual obligations of every report, never covered by another reviewer.
        $entryLenses = New-OrdinalSet $entry.lenses
        foreach ($lens in @('spec-alignment', 'strategic-maintainability', 'test-adequacy')) {
            if (-not $entryLenses.Contains($lens)) { throw "each review must include required lens '$lens'" }
        }
        Assert-ReviewStandards $entry.standards $standards
        $sha256 = Read-ReviewReportFile $entry.report 'review report is missing or empty' $Identity.treeIdentity
        [ordered]@{ reviewer = $entry.reviewer; lenses = $entry.lenses; report = $entry.report; sha256 = $sha256; standards = @($entry.standards) }
    })
    return [ordered]@{
        tier = $tier; computedTier = $computed; goal = $review.goal; attestation = $attestation; sha256 = Get-FileSha256 $attestation
        reports = $reports; preReview = $preReview; requiredLenses = $required; requiredStandards = $standards
    }
}

function Assert-ReviewUnchanged($Evidence, [string] $SelectedProfile, $Identity) {
    $current = Read-ReviewEvidence $Evidence.attestation $SelectedProfile $Identity
    if ((Get-JsonIdentity $current) -cne (Get-JsonIdentity $Evidence)) { throw 'review attestation, report or pre-review changed since admission' }
}

# New implemented/validated states and new evidence IDs in the capability ledgers
# and project features, relative to the candidate base.
function Get-TruthClaims($Identity) {
    foreach ($path in @('status/language-capabilities.json', 'status/stdlib-capabilities.json', 'status/project-state.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $path))) { continue }
        $current = Read-Json (Join-Path $script:RepositoryRoot $path)
        $previous = $null
        try { $previous = Invoke-HarnessGit @('show', "$($Identity.baseIdentity):$path") | ConvertFrom-Json -Depth 100 } catch { }
        if ($path -like '*project-state*') {
            $rows = @($current.features.PSObject.Properties | ForEach-Object { [pscustomobject]@{ id = $_.Name; state = $_.Value; evidence = @() } })
            $oldRows = @($previous.features.PSObject.Properties | ForEach-Object { [pscustomobject]@{ id = $_.Name; state = $_.Value; evidence = @() } })
        }
        else { $rows = @($current.capabilities); $oldRows = @($previous.capabilities) }
        foreach ($row in $rows) {
            $old = $oldRows | Where-Object id -CEQ $row.id | Select-Object -First 1
            if ($row.state -in @('implemented', 'validated') -and $row.state -ne $old.state) { [ordered]@{ path = $path; id = $row.id; claim = "state:$($row.state)" } }
            foreach ($evidence in @($row.evidence)) {
                if ($null -ne $evidence -and $evidence -cnotin @($old.evidence)) { [ordered]@{ path = $path; id = $row.id; claim = "evidence:$evidence" } }
            }
        }
    }
}

# Every new truth claim maps (evidenceClaims) to exact test names that passed in this S3.
function Assert-TruthEvidence($Identity, $Review, $Results) {
    $claims = @(Get-TruthClaims $Identity)
    if ($claims.Count -eq 0) { return }
    $attestation = Read-Json $Review.attestation
    $passed = New-OrdinalSet @($Results | ForEach-Object tests | ForEach-Object reports | ForEach-Object passedTests)
    foreach ($claim in $claims) {
        $mapping = @($attestation.evidenceClaims | Where-Object { (Test-Ordinal $_.path $claim.path) -and (Test-Ordinal $_.id $claim.id) -and (Test-Ordinal $_.claim $claim.claim) })
        if ($mapping.Count -ne 1 -or -not $mapping[0].tests -or @($mapping[0].tests | Where-Object { -not $passed.Contains($_) }).Count -gt 0) {
            throw "truth claim requires exact passing S3 test names: $($claim.path) $($claim.id) $($claim.claim)"
        }
    }
}

# ---- Receipts and publication ----

# A profile validating compiler, test, Std or dogfood source, or a build/restore
# definition, must build and run the suite (release-build and tests); Markdown
# there, and every other path, may use a profile without them (foundation).
function Assert-ProfileCoversChanges([string] $ProfileName, $ProfileData, [string[]] $Changed) {
    $steps = New-OrdinalSet $ProfileData.rootSteps
    if ($steps.Contains('release-build') -and $steps.Contains('tests')) { return }
    $build = @($Changed | Where-Object { ($_ -match '^(src|tests|lib|dogfood)/' -and $_ -notmatch '\.md$') -or $_ -match '(^|/)(Directory\.Build\.[^/]+|Directory\.Packages\.props|packages\.lock\.json)$|^(global\.json|Buk\.sln|NuGet\.Config)$' })
    if ($build.Count) { throw "profile '$ProfileName' lacks the release-build and tests steps its changed build inputs require: $(@($build | Select-Object -First 5) -join ', ')" }
}

# Receipt verification shared by publish and land: exact successful steps of the
# unchanged profile, unchanged toolchain, intact TRX and numeric-policy evidence,
# an unchanged review re-admitted against the receipt identity, and executed
# evidence for every new truth claim.
function Assert-PublishableReceipt($Receipt) {
    if ($Receipt.schemaVersion -cne $script:ReceiptSchema -or $Receipt.result -cne 'passed') { throw "publication requires a passing $($script:ReceiptSchema) receipt" }
    $profileData = (Read-Profiles).profiles.($Receipt.profile)
    if ($null -eq $profileData -or $Receipt.profileIdentity -cne (Get-JsonIdentity $profileData)) { throw 'receipt profile is unknown or changed' }
    if ((Get-JsonIdentity @($Receipt.results.step)) -cne (Get-JsonIdentity @($profileData.rootSteps)) -or @($Receipt.results | Where-Object result -CNE 'passed').Count -gt 0) {
        throw 'receipt does not contain the exact successful profile steps'
    }
    if ($Receipt.toolchainIdentity -cne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'receipt toolchain changed' }
    Assert-ProfileCoversChanges $Receipt.profile $profileData @(Get-ChangedPaths $Receipt.baseIdentity $Receipt.treeIdentity)
    Assert-ReceiptTestEvidence $Receipt.results
    Assert-ReceiptNumericPolicyEvidence $Receipt.profile $Receipt.results $Receipt.baseIdentity
    Assert-ReviewUnchanged $Receipt.review $Receipt.profile $Receipt
    Assert-TruthEvidence $Receipt $Receipt.review $Receipt.results
}

# Main-checkout publication: commits the validated worktree candidate on local
# main and pushes it without force. A retry accepts HEAD only as the exact
# single-parent commit already created from the receipt; a failed push preserves it.
function Invoke-ReviewedPublish([string] $ReceiptPath, [string] $CommitMessage) {
    if (-not $ReceiptPath -or -not $CommitMessage) { throw 'publish requires -Receipt <S3 JSON> -Message <commit message>' }
    $receipt = Read-Json $ReceiptPath
    Assert-PublishableReceipt $receipt
    if ((Get-CurrentBranch) -cne 'main') { throw 'publication requires local main' }
    Assert-PushPreconditions 'publish'
    $current = Get-CandidateIdentity
    if ($current.trackedContentDigest -cne $receipt.trackedContentDigest -or $current.treeIdentity -cne $receipt.treeIdentity) { throw 'publication content differs from reviewed receipt' }
    $head = $current.baseIdentity
    $isRetry = $head -cne $receipt.baseIdentity
    # The publication commit has exactly one parent, the receipt base (never a merge).
    if ($isRetry -and ((@(Get-CommitParents 'HEAD') -join ' ') -cne $receipt.baseIdentity -or (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -cne $receipt.treeIdentity)) {
        throw 'HEAD is neither receipt base nor its exact publication commit'
    }
    $remote = Update-OriginMain
    if ($isRetry -and $remote -ceq $head) { Write-Host "PUBLISHED $head (already remote)"; return }
    if ($remote -cne $receipt.baseIdentity) { throw 'origin/main advanced; reconcile without force, then review and validate the changed result' }
    if (-not $isRetry) {
        $null = Invoke-HarnessGit @('add', '--all', '--', '.')
        if ((Invoke-HarnessGit @('write-tree')).Trim() -cne $receipt.treeIdentity) { throw 'staged tree differs from reviewed tree' }
        $null = Invoke-HarnessGit @('commit', '-m', $CommitMessage)
        $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    }
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -cne $receipt.treeIdentity -or (@(Get-CommitParents 'HEAD') -join ' ') -cne $receipt.baseIdentity) { throw 'commit hook changed the reviewed publication tree/base' }
    if ((Get-TrackedContentDigest) -cne $receipt.trackedContentDigest -or (Get-ProspectiveTree) -cne $receipt.treeIdentity) { throw 'worktree changed before push; preserve the local commit and reconcile' }
    Push-VerifiedMain $head "local reviewed commit $head is preserved; publication is unconfirmed. Retry publish with the same receipt after resolving the transport/remote condition."
    Write-Host "PUBLISHED $head"
}

# Validated slice landing: fast-forwards origin/main to the committed slice. It
# requires a clean named non-main branch whose merge-base with freshly fetched
# origin/main is the receipt base and equals origin/main, HEAD^{tree} equal to
# the receipt tree, the receipt digest and the same receipt checks as publish.
# It pushes the branch ref (so its pull request is marked merged), then HEAD to
# main, never forcing either. A retry after an unconfirmed push reports the landing.
function Invoke-SliceLand([string] $ReceiptPath) {
    if (-not $ReceiptPath) { throw 'land requires -Receipt <S3 JSON>' }
    $receipt = Read-Json $ReceiptPath
    $branch = Get-CurrentBranch
    if (-not $branch) { throw 'land requires a named slice branch; detached HEAD cannot be landed' }
    if ($branch -ieq 'main') { throw 'land requires a slice branch, not main; publish local main candidates with publish' }
    Assert-PushPreconditions 'land'
    if (-not (Test-CleanWorktree)) { throw 'land requires a clean worktree; commit the complete reviewed slice first' }
    $remote = Update-OriginMain
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $headTree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
    if ($remote -ceq $head) {
        if ($headTree -cne $receipt.treeIdentity -or (Get-TrackedContentDigest) -cne $receipt.trackedContentDigest -or -not (Test-GitReference "$($receipt.baseIdentity)^{commit}") -or
            (Invoke-HarnessGit @('merge-base', 'HEAD', $receipt.baseIdentity)).Trim() -cne $receipt.baseIdentity) { throw 'origin/main already equals HEAD, but HEAD is not the reviewed receipt candidate' }
        Write-Host "LANDED $head (already remote)"
        return
    }
    if ($receipt.baseIdentity -cne $remote) {
        throw "origin/main advanced to $remote since receipt base $($receipt.baseIdentity); rebase the slice onto origin/main, repeat the tier-appropriate review for the rebased candidate, revalidate, then land the new receipt (never force)"
    }
    if ((Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim() -cne $remote) { throw 'land requires HEAD to descend from origin/main (fast-forward only)' }
    if ($headTree -cne $receipt.treeIdentity) { throw 'landing tree differs from the reviewed receipt tree' }
    if ((Get-TrackedContentDigest) -cne $receipt.trackedContentDigest) { throw 'landing content differs from the reviewed receipt' }
    Assert-PublishableReceipt $receipt
    # Receipt verification can execute the compiler; the candidate must be unchanged.
    Assert-SameIdentity $receipt (Get-CandidateIdentity)
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $head) { throw 'HEAD moved during landing verification' }
    try { $null = Invoke-HarnessGit @('push', 'origin', "${head}:refs/heads/$branch") }
    catch { throw "the slice branch push was rejected, so main was not updated. If the branch was rebased, update it explicitly (git push --force-with-lease origin HEAD:refs/heads/$branch) and retry land. $($_.Exception.Message)" }
    Push-VerifiedMain $head "landing of $head is unconfirmed. Retry land with the same receipt after resolving the transport/remote condition."
    Write-Host "LANDED $head on origin/main from $branch; update the main checkout with: git fetch origin; git merge --ff-only --no-overwrite-ignore origin/main"
}

# ---- Slice branch flow ----

# Creates <parent-of-repo>/Buk-worktrees/<id> on a new slice/<id> branch at the
# freshly fetched origin/main and records .buk/slice.json there.
function Invoke-SliceStart([string] $Id, [string] $WorktreeParent) {
    if (-not $Id -or $Id -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$' -or $Id.EndsWith('.') -or $Id.Contains('..') -or $Id.EndsWith('.lock')) {
        throw 'slice-start requires -SliceId <ID> of letters, digits, dot, dash or underscore (for example S21)'
    }
    $lower = $Id.ToLowerInvariant()
    $branch = "slice/$lower"
    if (-not $WorktreeParent) { $WorktreeParent = Join-Path (Split-Path -Parent $script:RepositoryRoot) 'Buk-worktrees' }
    $directory = [IO.Path]::GetFullPath((Join-Path $WorktreeParent $lower))
    if (Test-Path -LiteralPath $directory) { throw "slice worktree directory already exists: $directory" }
    if (Test-GitReference "refs/heads/$branch") { throw "slice branch already exists: $branch" }
    Assert-PushPreconditions 'slice-start'
    $base = Update-OriginMain
    New-Item -ItemType Directory -Force -Path $WorktreeParent | Out-Null
    $null = Invoke-HarnessGit @('worktree', 'add', '--no-track', '-b', $branch, $directory, $base)
    $record = [ordered]@{ schemaVersion = 'buk.slice.v1'; id = $Id; branch = $branch; base = $base; createdUtc = [DateTimeOffset]::UtcNow.ToString('O'); spec = "roadmap/slices/$Id.md" }
    Write-HarnessJson (Join-Path $directory '.buk/slice.json') $record
    Write-Host "SLICE $Id started: $directory on $branch at origin/main $base"
    if (-not (Test-Path -LiteralPath (Join-Path $directory $record.spec))) { Write-Host "  note: spec $($record.spec) is not on origin/main yet" }
    Write-Host "  next: cd `"$directory`"; pwsh ./tools/buk.ps1 context; implement and commit; build; test -Affected; check; slice-pr;"
    Write-Host "        identity; tiered review; validate -Profile <profile> -ReviewReport .buk/reviews/$lower/review.json; land -Receipt <receipt>"
    return $record
}

# Changed paths of the current work against merge-base(HEAD, origin/main),
# including uncommitted, staged, untracked (unignored) and deleted paths.
function Get-BranchChangedPaths {
    $remote = Get-OriginMainTip
    if (-not $remote) { throw 'changed-path analysis requires refs/remotes/origin/main; run git fetch origin main (or context -Fetch)' }
    $base = (Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim()
    return [ordered]@{ remoteMain = $remote; base = $base; paths = @(Get-ChangedPaths $base (Get-ProspectiveTree)) }
}

# Slice identity for PR/context: .buk/slice.json when it names this branch,
# otherwise the suffix of a slice/<id> branch; $null for other branches.
function Get-ActiveSlice([string] $Branch = (Get-CurrentBranch)) {
    $recordPath = Join-Path $script:RepositoryRoot '.buk/slice.json'
    if (Test-Path -LiteralPath $recordPath -PathType Leaf) {
        $record = Read-Json $recordPath
        if ($record.schemaVersion -ceq 'buk.slice.v1' -and $record.branch -ceq $Branch) { return $record }
    }
    if ($Branch -cmatch '^slice/(?<id>.+)$') { return [pscustomobject]@{ id = $Matches.id; branch = $Branch; spec = "roadmap/slices/$($Matches.id).md" } }
    return $null
}

function Get-FirstMarkdownHeading([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    foreach ($line in [IO.File]::ReadAllLines($Path)) { if ($line -match '^ {0,3}#{1,6}[ \t]+(?<text>.+?)[ \t#]*$') { return $Matches.text.Trim() } }
    return $null
}

# Push and draft-PR plan for the current slice branch; slice-pr executes it or,
# with -DryRun, only prints it.
function Get-SlicePullRequestPlan {
    $branch = Get-CurrentBranch
    if (-not $branch -or $branch -ieq 'main') { throw 'slice-pr requires a slice branch (see slice-start); main is published with land/publish' }
    $slice = Get-ActiveSlice $branch
    $id = if ($slice) { $slice.id } else { $branch }
    $spec = if ($slice) { $slice.spec } else { $null }
    $heading = if ($spec) { Get-FirstMarkdownHeading (Join-Path $script:RepositoryRoot $spec) } else { $null }
    $title = if (-not $heading) { $id } elseif ($heading.StartsWith($id, [StringComparison]::OrdinalIgnoreCase)) { $heading } else { "${id}: $heading" }
    $changes = Get-BranchChangedPaths
    $tier = Get-ReviewTier $changes.paths
    $reviewers = @{ A = 'one independent reviewer'; B = 'one independent reviewer plus the mid-slice adversarial pre-review'; C = 'three independent reviewers on distinct surfaces' }[$tier]
    $body = @(
        "Slice: $id", "Spec: $(if ($spec) { $spec } else { '(none recorded)' })",
        "Review tier: $tier ($reviewers; computed from $($changes.paths.Count) changed paths vs merge-base $($changes.base))", '',
        'Landing checklist (validated land of this branch is publication):',
        '- [ ] Spec acceptance implemented; canonical owners and status ledgers updated',
        '- [ ] test -Affected and focused tests pass; check passes',
        "- [ ] Tier $tier review attestation with zero unresolved confirmed findings",
        '- [ ] validate (S3) receipt for the frozen identity',
        '- [ ] land -Receipt <receipt> (fast-forward origin/main; never force)'
    ) -join "`n"
    $bodyPath = Join-Path $script:RepositoryRoot ('.buk/pr/' + ($branch -replace '[^A-Za-z0-9._-]', '-') + '.md')
    return [ordered]@{
        branch = $branch; id = $id; spec = $spec; title = $title; tier = $tier; body = $body; bodyPath = $bodyPath
        push = @('push', '-u', 'origin', $branch)
        view = @('pr', 'view', $branch, '--json', 'url', '--jq', '.url')
        create = @('pr', 'create', '--draft', '--base', 'main', '--head', $branch, '--title', $title, '--body-file', $bodyPath)
    }
}

function Invoke-SlicePullRequest([switch] $DryRun) {
    if (-not $DryRun -and -not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'slice-pr requires the GitHub CLI (gh); install and authenticate it, or use -DryRun' }
    $plan = Get-SlicePullRequestPlan
    if ($DryRun) {
        Write-Host "DRY-RUN git $($plan.push -join ' ')"
        Write-Host "DRY-RUN gh $($plan.view -join ' ')"
        Write-Host "DRY-RUN gh $(@($plan.create | ForEach-Object { if ($_ -match '\s') { "'$_'" } else { $_ } }) -join ' ')"
        Write-Host "DRY-RUN body ($($plan.bodyPath)):`n$($plan.body)"
        return $plan
    }
    Assert-PushPreconditions 'slice-pr'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $plan.bodyPath) | Out-Null
    [IO.File]::WriteAllText($plan.bodyPath, $plan.body, [Text.UTF8Encoding]::new($false))
    $null = Invoke-HarnessGit $plan.push
    $existing = & gh @($plan.view) 2>$null
    if ($LASTEXITCODE -eq 0 -and "$existing".Trim()) { Write-Host "PR $("$existing".Trim()) (already open for $($plan.branch))"; return $plan }
    $created = & gh @($plan.create)
    if ($LASTEXITCODE -ne 0) { throw "gh pr create failed with exit $LASTEXITCODE" }
    Write-Host "PR $("$created".Trim()) (draft, $($plan.title))"
    return $plan
}

# ---- Self-tests (synthetic fixtures exercise harness refusals, never Buk capability evidence) ----

function Set-FixtureFile([string] $Relative, [string] $Content) {
    $path = Join-Path $script:RepositoryRoot $Relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
    [IO.File]::WriteAllText($path, $Content)
    return $path
}

# Commit of $Tree plus one added blob, built in a private index (worktree untouched).
function New-FixtureTree([string] $Tree, [hashtable] $Add = @{}, [string[]] $Remove = @()) {
    $index = Join-Path $script:RepositoryRoot ('.buk/fixture-index-' + [guid]::NewGuid().ToString('N'))
    try {
        if ($Tree) { $null = Invoke-HarnessGit @('read-tree', $Tree) $index } else { $null = Invoke-HarnessGit @('read-tree', '--empty') $index }
        foreach ($path in $Remove) { $null = Invoke-HarnessGit @('update-index', '--force-remove', $path) $index }
        foreach ($entry in $Add.GetEnumerator()) {
            $content = Set-FixtureFile ('.buk/fixture-blob-' + [guid]::NewGuid().ToString('N')) $entry.Value
            $blob = (Invoke-HarnessGit @('hash-object', '-w', $content)).Trim()
            Remove-Item -LiteralPath $content
            $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "100644,$blob,$($entry.Key)") $index
        }
        return (Invoke-HarnessGit @('write-tree') $index).Trim()
    }
    finally { if (Test-Path -LiteralPath $index) { Remove-Item -LiteralPath $index } }
}

function New-FixtureCommit([string] $Tree, [string] $Parent, [string] $Message = 'Harness fixture') {
    $arguments = @('commit-tree', $Tree) + @(if ($Parent) { '-p', $Parent }) + @('-m', $Message)
    return (Invoke-HarnessGit $arguments).Trim()
}

# Writes a buk.review.v1 attestation for $Identity with clear fixture reports.
function Write-FixtureReview($Identity, $Tier, [string[]] $Reviewers = @('fixture-1', 'fixture-2', 'fixture-3'), [switch] $PreReview, [string] $Name = 'fixture') {
    $directory = ".buk/reviews/$Name"
    $paths = @(Get-ChangedPaths $Identity.baseIdentity $Identity.treeIdentity)
    $standards = @(foreach ($standard in @(Get-RequiredReviewStandards $paths)) { [ordered]@{ path = $standard; sha256 = Get-FileSha256 (Join-Path $script:RepositoryRoot $standard); applied = $true } })
    $review = [ordered]@{
        schemaVersion = 'buk.review.v1'; profile = 'foundation'; goal = 'harness fixture'; tier = $Tier
        baseIdentity = $Identity.baseIdentity; trackedContentDigest = $Identity.trackedContentDigest; treeIdentity = $Identity.treeIdentity
        paths = $paths; unresolvedConfirmedFindings = @()
        reviews = @(for ($index = 0; $index -lt $Reviewers.Count; $index++) {
            $null = Set-FixtureFile "$directory/report-$index.md" "Synthetic harness fixture report for tree $($Identity.treeIdentity)."
            [ordered]@{
                reviewer = $Reviewers[$index]; verdict = 'clear'; report = "$directory/report-$index.md"; standards = $standards
                lenses = @('correctness', 'architecture', 'harness', 'buk-source-ergonomics', 'spec-alignment', 'strategic-maintainability', 'test-adequacy')
            }
        })
    }
    if ($PreReview) { $null = Set-FixtureFile "$directory/pre.md" 'Synthetic pre-review.'; $review.preReview = [ordered]@{ reviewer = 'fixture-pre'; report = "$directory/pre.md" } }
    $path = Join-Path $script:RepositoryRoot "$directory/review.json"
    Write-HarnessJson $path $review
    return $path
}

# Rewrites a JSON fixture file through $JsonEdit. The parameter names avoid
# shadowing caller variables such as $Path that the edit block reads (dynamic scope).
function Edit-FixtureJson([string] $JsonPath, [scriptblock] $JsonEdit) {
    $json = Read-Json $JsonPath
    & $JsonEdit $json
    Write-HarnessJson $JsonPath $json
}

function Test-IdentityFixture([string] $Root) {
    $unicode = Set-FixtureFile 'данные with spaces.txt' 'first'
    $paths = @(Get-ProspectiveTrackedFiles)
    if ('данные with spaces.txt' -cnotin $paths) { throw 'NUL path enumeration omitted Unicode/spaces' }
    $forward = Get-TrackedContentDigest $paths
    [array]::Reverse($paths)
    if ((Get-TrackedContentDigest $paths) -cne $forward) { throw 'tracked-content digest depends on enumeration order' }
    $empty = Set-FixtureFile '.buk/digest/empty' ''
    $emptyDigest = Get-TrackedContentDigest @('.buk/digest/empty')
    Remove-Item -LiteralPath $empty
    if ((Get-TrackedContentDigest @('.buk/digest/empty')) -ceq $emptyDigest) { throw 'tracked-content digest does not distinguish missing from empty content' }
    $mtime = (Get-Item -LiteralPath $unicode).LastWriteTimeUtc
    [IO.File]::WriteAllText($unicode, 'other')
    (Get-Item -LiteralPath $unicode).LastWriteTimeUtc = $mtime
    if ((Get-TrackedContentDigest) -ceq $forward) { throw 'same-mtime content change escaped identity' }
    $tree = Get-ProspectiveTree
    foreach ($flag in @('assume-unchanged', 'skip-worktree')) {
        $null = Invoke-HarnessGit @('update-index', "--$flag", 'seed.txt')
        Assert-HarnessRejects 'hidden index changes' 'unsupported assume-unchanged/skip-worktree' { Get-ProspectiveTree }
        $null = Invoke-HarnessGit @('update-index', "--no-$flag", 'seed.txt')
    }
    $null = Invoke-HarnessGit @('update-index', '--chmod=+x', 'seed.txt')
    if ((Get-ProspectiveTree) -ceq $tree) { throw 'Git mode change escaped tree identity' }
    $null = Invoke-HarnessGit @('update-index', '--chmod=-x', 'seed.txt')
    Remove-Item -LiteralPath (Join-Path $Root 'seed.txt')
    if ((Get-ProspectiveTree) -ceq $tree) { throw 'Git deletion escaped tree identity' }
    $null = Set-FixtureFile 'seed.txt' 'seed'
    if ((Get-ProspectiveTree) -cne $tree) { throw 'restored fixture tree differs' }
}

function Test-BuildStampFixture([string] $Root) {
    $newFacts = { [ordered]@{
        graphIdentity = 'graph'; sharedIdentity = 'shared'; restoreInputIdentity = 'restore-input'; projectInputs = @([ordered]@{ path = 'p'; digest = 'input' })
        restoreOutputIdentity = 'restore-output'; referenceOutputs = @([ordered]@{ path = 'p'; digest = 'ref' }); toolchainIdentity = 'sdk'; outputIdentity = 'binary'
    } }
    $stampPath = Get-BuildStampPath
    Write-BuildStamp (& $newFacts)
    foreach ($case in @(
        @('reuse', {}), @('incremental', { param($s, $f) $f.projectInputs[0].digest = 'changed' }),
        @('full', { param($s, $f) $f.graphIdentity = 'changed' }), @('full', { param($s, $f) $f.sharedIdentity = 'changed' }),
        @('full', { param($s, $f) $f.restoreInputIdentity = 'changed' }), @('full', { param($s, $f) $f.restoreOutputIdentity = 'changed' }),
        @('full', { param($s, $f) $f.referenceOutputs[0].digest = 'changed' }), @('full', { param($s, $f) $f.toolchainIdentity = 'changed' }),
        @('full', { param($s, $f) $f.outputIdentity = 'changed' }), @('full', { param($s, $f) $f.outputIdentity = $null }),
        @('full', { param($s, $f) $s.schemaVersion = 'buk.build.v2' })
    )) {
        $stamp = Read-Json $stampPath
        $facts = & $newFacts
        & $case[1] $stamp $facts
        if ((Get-BuildDecision $stamp $facts) -cne $case[0]) { throw "build decision is not $($case[0]) for: $($case[1])" }
    }
    if ((Get-BuildDecision $null (& $newFacts)) -cne 'full') { throw 'a missing build stamp was reused' }
    # Test-run drift: only build-input/test-output drift may delete the stamp.
    $before = [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'output' }
    foreach ($case in @(
        @{ name = 'unchanged test run'; after = { [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'output' } }; expected = $null; retained = $true },
        @{ name = 'unrelated tracked drift'; after = { [ordered]@{ tracked = 'doc-edit'; build = 'build'; testOutput = 'output' } }; expected = 'stamp retained'; retained = $true },
        @{ name = 'build input drift'; after = { [ordered]@{ tracked = 'source-edit'; build = 'changed'; testOutput = 'output' } }; expected = 'test inputs changed'; retained = $false },
        @{ name = 'test output drift'; after = { [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'changed' } }; expected = 'test inputs changed'; retained = $false },
        @{ name = 'unobservable test outputs'; after = { throw 'Release assembly is missing' }; expected = 'test inputs changed'; retained = $false }
    )) {
        Write-BuildStamp (& $newFacts)
        if ($case.expected) { Assert-HarnessRejects $case.name $case.expected { Assert-TestRunIdentity $before $case.after } } else { Assert-TestRunIdentity $before $case.after }
        if ((Test-Path -LiteralPath $stampPath) -ne $case.retained) { throw "test-run stamp disposition is wrong for '$($case.name)'" }
    }
    Remove-BuildStamp
    $script:RequireVerifiedBuild = $true
    try {
        Assert-HarnessRejects 'concurrent full rebuild' 'forbidden while concurrent validation' { Invoke-FullReleaseBuild }
        Assert-HarnessRejects 'concurrent incremental rebuild' 'forbidden while concurrent validation' { Invoke-IncrementalReleaseBuild @() $null $null }
        Assert-HarnessRejects 'concurrent ensure without a current build' 'requires the current verified Release build' { Ensure-ReleaseBuild }
    }
    finally { $script:RequireVerifiedBuild = $false }

    # Project graph admission and content identity (a nested repository in an ignored sub-root).
    $graphRoot = Join-Path $Root '.buk/graph-fixture'
    $script:RepositoryRoot = $graphRoot
    try {
        New-Item -ItemType Directory -Force -Path $graphRoot | Out-Null
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        $null = Set-FixtureFile 'Directory.Build.props' '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
        $null = Set-FixtureFile 'src/A/A.fsproj' '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="A.fs" /><Compile Include="../../generated.fs" /></ItemGroup></Project>'
        $null = Set-FixtureFile 'tests/B/B.fsproj' '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../../src/A/A.fsproj" /><Compile Include="B.fs" /></ItemGroup></Project>'
        $source = Set-FixtureFile 'src/A/A.fs' 'module A'
        $generated = Set-FixtureFile 'generated.fs' 'module Generated'
        $null = Set-FixtureFile 'tests/B/B.fs' 'module B'
        $graph = @(Get-BuildProjectGraph)
        if ($graph.Count -ne 2 -or $graph[0].path -cne 'src/A/A.fsproj' -or $graph[1].path -cne 'tests/B/B.fsproj') { throw 'project graph fixture did not follow references' }
        $input = Get-BuildInputFacts $graph
        $inputOf = { param($key) $facts = Get-BuildInputFacts @(Get-BuildProjectGraph); if ($key -ceq 'projectInputs') { $facts.projectInputs[0].digest } else { $facts[$key] } }
        $time = (Get-Item -LiteralPath $source).LastWriteTimeUtc
        [IO.File]::WriteAllText($source, 'module Changed'); (Get-Item -LiteralPath $source).LastWriteTimeUtc = $time
        if ((& $inputOf 'projectInputs') -ceq $input.projectInputs[0].digest) { throw 'same-mtime compile edit escaped build identity' }
        [IO.File]::WriteAllText($source, 'module A'); [IO.File]::WriteAllText($generated, 'module Changed')
        if ((& $inputOf 'projectInputs') -ceq $input.projectInputs[0].digest) { throw 'generated compile edit escaped build identity' }
        [IO.File]::WriteAllText($generated, 'module Generated')
        # A Git-ignored compile input would build without being part of the reviewed candidate.
        $exclude = Set-FixtureFile '.git/info/exclude' "generated.fs`n"
        Assert-HarnessRejects 'ignored compile input' 'MSBuild input is not part of the candidate' { Get-BuildProjectGraph }
        [IO.File]::WriteAllText($exclude, "tests/B/B.fsproj`n")
        Assert-HarnessRejects 'ignored project' 'MSBuild project is not part of the candidate' { Get-BuildProjectGraph }
        Remove-Item -LiteralPath $exclude
        $extra = Set-FixtureFile 'src/A/Extra.fs' 'module Extra'
        if ((& $inputOf 'projectInputs') -ceq $input.projectInputs[0].digest) { throw 'added compile file escaped build identity' }
        Remove-Item -LiteralPath $extra
        foreach ($case in @(
            @{ file = 'src/A/Directory.Build.props'; content = '<Project><Import Project="extra.props" /></Project>'; expected = 'unsupported MSBuild behavior' },
            @{ file = 'src/Directory.Build.props'; content = '<Project><PropertyGroup><DefineConstants>FIXTURE</DefineConstants></PropertyGroup></Project>'; changes = 'sharedIdentity' },
            @{ file = 'src/Directory.Build.props'; content = '<Project><Import Project="extra.props" /></Project>'; expected = 'unsupported shared MSBuild behavior' },
            @{ file = 'src/Directory.Packages.props'; content = '<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>'; changes = 'restoreInputIdentity' },
            @{ file = 'src/Directory.Build.rsp'; content = '-p:DefineConstants=HIDDEN'; expected = 'unsupported MSBuild response file' }
        )) {
            $path = Set-FixtureFile $case.file $case.content
            if ($case.expected) { Assert-HarnessRejects $case.file $case.expected { Get-BuildInputFacts @(Get-BuildProjectGraph) } }
            elseif ((& $inputOf $case.changes) -ceq $input[$case.changes]) { throw "$($case.file) escaped $($case.changes)" }
            Remove-Item -LiteralPath $path
        }
        $null = Set-FixtureFile 'Directory.Build.props' '<Project><Import Project="extra.props" /></Project>'
        Assert-HarnessRejects 'shared import' 'unsupported shared MSBuild behavior' { Get-BuildInputFacts @(Get-BuildProjectGraph) }
    }
    finally {
        $script:RepositoryRoot = $Root
        Remove-GeneratedDirectory $graphRoot 'graph-fixture' (Join-Path $Root '.buk')
    }
}

function Test-TestEvidenceFixture {
    $trx = Join-Path $script:RepositoryRoot '.buk/trx/test.trx'
    Assert-HarnessRejects 'missing TRX' 'no fresh TRX' { Read-TestEvidence @() '' }
    $passing = '<TestRun><Results><UnitTestResult testName="fixture.passes" outcome="Passed" /></Results><ResultSummary outcome="Completed"><Counters total="1" executed="1" passed="1" failed="0" error="0" aborted="0" timeout="0" notExecuted="0" /></ResultSummary></TestRun>'
    $mixed = $passing.Replace('</Results>', '<UnitTestResult outcome="NotExecuted" /></Results>').Replace('total="1"', 'total="2"').Replace('notExecuted="0"', 'notExecuted="1"')
    foreach ($case in @(
        @('<bad', 'malformed TRX'), @($passing.Replace('executed="1"', 'executed="0"').Replace('passed="1"', 'passed="0"'), 'executed passing tests'),
        @($passing.Replace('failed="0"', 'failed="1"'), 'executed passing tests'), @($passing.Replace('outcome="Passed"', 'outcome="Failed"'), 'disagree with counters'),
        @($passing.Replace('outcome="Completed"', 'outcome="Aborted"'), 'incomplete or failed'), @($mixed.Replace('notExecuted="1"', 'notExecuted="0"'), 'disagree with counters')
    )) {
        $null = Set-FixtureFile '.buk/trx/test.trx' $case[0]
        Assert-HarnessRejects "TRX $($case[1])" $case[1] { Read-TestEvidence @($trx) '' }
    }
    $null = Set-FixtureFile '.buk/trx/test.trx' $mixed
    if ((Read-TestEvidence @($trx) '').skipped -ne 1) { throw 'passing plus skipped TRX rejected' }
    $null = Set-FixtureFile '.buk/trx/test.trx' $passing
    $step = [pscustomobject]@{ step = 'tests'; tests = @((Read-TestEvidence @($trx) 'fixture')) }
    if ($step.tests[0].executed -ne 1) { throw 'fresh passing TRX rejected' }
    Assert-ReceiptTestEvidence @($step)
    Assert-HarnessRejects 'missing receipt tests' 'missing test evidence' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests' }) }
    Assert-HarnessRejects 'missing Linux tests' 'missing test evidence' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = @() }) }
    Assert-HarnessRejects 'null-only receipt tests' 'empty entry' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests'; tests = @($null, $null) }) }
    Assert-HarnessRejects 'Linux evidence without image' 'Linux execution identity' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = $step.tests }) }
    $null = Set-FixtureFile '.buk/trx/test.trx' $mixed
    Assert-HarnessRejects 'changed receipt TRX' 'missing or changed' { Assert-ReceiptTestEvidence @($step) }
    $null = Set-FixtureFile '.buk/trx/test.trx' $passing
    return $step
}

function Test-NumericPolicyFixture([string] $Root) {
    $profilesPath = Join-Path $Root 'development/agent-workflow-profiles.json'
    $profilesBytes = [IO.File]::ReadAllBytes($profilesPath)
    $emptyBase = New-FixtureCommit (New-FixtureTree '') '' 'Base without profiles'
    try {
        Edit-FixtureJson $profilesPath { param($p) $p.profiles.'stdlib-core'.numericPolicyMode = 'report' }
        $policyRoot = [IO.Path]::GetFullPath((Join-Path $Root 'lib'))
        $reportPath = Join-Path $Root '.buk/numeric-policy-fixture.json'
        $report = [ordered]@{ schemaVersion = 'buk.numeric-policy.v2'; root = $policyRoot; strict = $false; inventoryIdentity = 'a' * 64; compliant = $true; violations = 0; files = @(); qualifications = @(); unqualifiedSources = @() }
        Write-HarnessJson $reportPath $report
        $record = [ordered]@{ path = '.buk/numeric-policy-fixture.json'; sha256 = Get-FileSha256 $reportPath; mode = 'report'; root = $policyRoot; inventoryIdentity = $report.inventoryIdentity; compliant = $true; violations = 0 }
        $command = [ordered]@{ executable = 'bukc'; arguments = @('numeric-policy', $policyRoot, '--out', $reportPath) }
        $step = [ordered]@{ step = 'numeric-policy'; numericPolicy = @($record); commands = @($command) }
        $check = { param($results) Assert-ReceiptNumericPolicyEvidence 'stdlib-core' $results $emptyBase }
        Assert-HarnessRejects 'missing numeric evidence' 'exactly one executed' { & $check @() }
        Assert-HarnessRejects 'duplicated numeric evidence' 'exactly one executed' { & $check @($step, $step) }
        Assert-HarnessRejects 'foreign numeric evidence' 'does not belong to the selected profile' { Assert-ReceiptNumericPolicyEvidence 'foundation' @($step) $emptyBase }
        foreach ($case in @(
            @{ name = 'wrong numeric mode'; expected = 'root or mode mismatch'; edit = { $record.mode = 'strict' } },
            @{ name = 'wrong numeric root'; expected = 'root or mode mismatch'; edit = { $record.root = $Root } },
            @{ name = 'missing numeric generation'; expected = 'exact generation command'; edit = { $step.commands = @() } },
            @{ name = 'duplicate numeric generation'; expected = 'exact generation command'; edit = { $step.commands = @($command, $command) } },
            @{ name = 'wrong numeric output'; expected = 'exact generation command'; edit = { $command.arguments = @('numeric-policy', $policyRoot, '--out', "$reportPath.wrong") } },
            @{ name = 'verification without generation'; expected = 'exact generation command'; edit = { $command.arguments = @('numeric-policy', 'verify-inputs', $policyRoot, $reportPath) } },
            @{ name = 'changed numeric report'; expected = 'missing or changed'; edit = { [IO.File]::AppendAllText($reportPath, ' ') } },
            @{ name = 'report disagreement'; expected = 'disagrees with receipt'; edit = { $record.violations = 3 } }
        )) {
            & $case.edit
            Assert-HarnessRejects $case.name $case.expected { & $check @($step) }
            $record.mode = 'report'; $record.root = $policyRoot; $record.violations = 0; $step.commands = @($command)
            $command.arguments = @('numeric-policy', $policyRoot, '--out', $reportPath)
            Write-HarnessJson $reportPath $report; $record.sha256 = Get-FileSha256 $reportPath
        }
        Edit-FixtureJson $profilesPath { param($p) $p.profiles.'stdlib-core'.numericPolicyMode = 'strict' }
        $record.mode = 'strict'; $record.compliant = $false; $record.violations = 1; $command.arguments += '--strict'
        $report.strict = $true; $report.compliant = $false; $report.violations = 1
        Write-HarnessJson $reportPath $report; $record.sha256 = Get-FileSha256 $reportPath
        Assert-HarnessRejects 'strict numeric debt' 'strict numeric policy did not pass' { & $check @($step) }
        # HEAD (the seed) carries the real profiles, whose Std profiles are strict.
        $strictBase = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        Edit-FixtureJson $profilesPath { param($p) $p.profiles.'stdlib-core'.numericPolicyMode = 'report' }
        Assert-HarnessRejects 'published strict downgrade' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($step) $strictBase }
        Assert-HarnessRejects 'other profile strict downgrade' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'foundation' @() $strictBase }
        Edit-FixtureJson $profilesPath { param($p) $p.profiles.'stdlib-core'.numericPolicyMode = 'strict'; $p.profiles.'stdlib-core'.rootSteps = @($p.profiles.'stdlib-core'.rootSteps | Where-Object { $_ -cne 'numeric-policy' }) }
        Assert-HarnessRejects 'strict step removal' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'foundation' @() $strictBase }
        Edit-FixtureJson $profilesPath { param($p) $p.profiles.PSObject.Properties.Remove('stdlib-core') }
        Assert-HarnessRejects 'strict profile removal' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'foundation' @() $strictBase }
    }
    finally { [IO.File]::WriteAllBytes($profilesPath, $profilesBytes) }
}

# Tier classification, rename exposure, the tiered attestation rules, standards,
# unchanged-review re-admission and truth-claim mapping.
function Test-ReviewFixture([string] $Root, $TestStep) {
    foreach ($case in @(
        'A roadmap/plan.md tests/Buk.Tests/QueryTests.fs status/project-state.json status/compiler-architecture.json CONTEXT.md development/agent-workflow.md .claude/agents/buk-reviewer.md README.md',
        'A AGENTS.md', 'B roadmap/plan.md src/Buk.Compiler/Program.fs', 'B .claude/settings.json', 'B Tests/Upper.fs', 'B compiler/mir.MD',
        'C tools/buk.ps1', 'C TOOLS/docker/linux-x64.Dockerfile',
        'B lib/Std.Kernel/src/kernel.buk', 'B src/Buk.Mir/MirLowering.fs', 'B status/compiler-primitives.json.bak', 'C roadmap/plan.md language/ownership.md',
        'C std/charter.md', 'C SRC/Buk.Codegen/AbiPlan.fs', 'C src/Buk.Semantics/Projection/Bki.fs', 'C src/Buk.Semantics/Imports/Imports.fs',
        'C src/Buk.Backend.Llvm/LlvmModule.fs', 'C src/Buk.Mir/MirBorrow.fs', 'C src/Buk.Mir/MirAdmission.fsi', 'C src/Buk.Mir/Relations.fs',
        'C lib/Std.Sys.Files/src/files.buk', 'C status/compiler-primitives.json', 'C tools/harness-state.ps1', 'C tests/x.fs development/agent-workflow-profiles.json'
    )) {
        $expected, $paths = $case -split ' '
        if ((Get-ReviewTier $paths) -cne $expected) { throw "review tier for '$($paths -join ', ')' is not $expected" }
    }
    # A rename exposes its deleted source path (Git rename detection would hide a C-tier source moved to an A-tier path).
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $movedTree = New-FixtureTree "$head^{tree}" @{ 'src/Buk.Codegen/Moved.fs' = 'module Moved' }
    $renamed = New-FixtureTree $movedTree @{ 'roadmap/Moved.fs' = 'module Moved' } @('src/Buk.Codegen/Moved.fs')
    $renamePaths = @(Get-ChangedPaths (New-FixtureCommit $movedTree $head) $renamed)
    if (($renamePaths | Sort-Object) -join ',' -cne 'roadmap/Moved.fs,src/Buk.Codegen/Moved.fs' -or (Get-ReviewTier $renamePaths) -cne 'C') { throw "rename hid its source path from review: $($renamePaths -join ', ')" }

    $identityFor = { param($path) [ordered]@{ baseIdentity = $head; trackedContentDigest = "fixture:$path"; treeIdentity = New-FixtureTree "$head^{tree}" @{ $path = 'tier fixture' } } }
    $low = & $identityFor 'roadmap/tier-fixture.md'
    $medium = & $identityFor 'src/Buk.Compiler/TierFixture.fs'
    $high = & $identityFor 'src/Buk.Codegen/TierFixture.fs'
    $read = { param($path, $identity) Read-ReviewEvidence $path 'foundation' $identity }
    $evidence = & $read (Write-FixtureReview $low 'A' @('solo')) $low
    if ($evidence.tier -cne 'A' -or $evidence.computedTier -cne 'A' -or @($evidence.reports).Count -ne 1 -or $null -ne $evidence.preReview) { throw 'valid tier A review was not admitted' }
    $evidence = & $read (Write-FixtureReview $medium 'B' @('solo') -PreReview) $medium
    if ($evidence.tier -cne 'B' -or $null -eq $evidence.preReview) { throw 'valid tier B review lost its pre-review' }
    $evidence = & $read (Write-FixtureReview $high 'C') $high
    if (@($evidence.reports).Count -ne 3) { throw 'valid tier C review was not admitted' }
    foreach ($case in @(
        @{ name = 'tier A collective lens'; identity = $low; tier = 'A'; reviewers = @('solo'); expected = "missing required lens 'architecture'"; edit = { param($r) $r.reviews[0].lenses = @($r.reviews[0].lenses | Where-Object { $_ -cne 'architecture' }) } },
        @{ name = 'voluntary tier C keeps its count'; identity = $low; tier = 'C'; reviewers = @('solo'); expected = 'at least 3 distinct' },
        @{ name = 'lowercase tier'; identity = $low; tier = 'a'; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        @{ name = 'unknown tier'; identity = $low; tier = 'D'; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        @{ name = 'missing tier'; identity = $low; tier = $null; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        @{ name = 'numeric tier'; identity = $low; tier = 1; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        # Culture comparison ignores U+00AD, U+200B and NUL; every evidence string is ordinal.
        @{ name = 'soft-hyphen tier'; identity = $low; tier = "C`u{00AD}"; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        @{ name = 'zero-width tier'; identity = $medium; tier = "B`u{200B}"; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        @{ name = 'NUL tier'; identity = $low; tier = "A`0"; reviewers = @('solo'); expected = "requires tier 'A', 'B' or 'C'" },
        @{ name = 'format-character collective lens'; identity = $low; tier = 'A'; reviewers = @('solo'); expected = "missing required lens 'architecture'"; edit = { param($r) $r.reviews[0].lenses = @($r.reviews[0].lenses | ForEach-Object { if ($_ -ceq 'architecture') { "architecture`u{200B}" } else { $_ } }) } },
        @{ name = 'mixed-case collective lens'; identity = $low; tier = 'A'; reviewers = @('solo'); expected = "missing required lens 'architecture'"; edit = { param($r) $r.reviews[0].lenses = @($r.reviews[0].lenses | ForEach-Object { if ($_ -ceq 'architecture') { 'Architecture' } else { $_ } }) } },
        @{ name = 'soft-hyphen individual lens'; identity = $high; tier = 'C'; expected = "required lens 'spec-alignment'"; edit = { param($r) $r.reviews[0].lenses = @($r.reviews[0].lenses | ForEach-Object { if ($_ -ceq 'spec-alignment') { "spec-alignment`u{00AD}" } else { $_ } }) } },
        @{ name = 'format-character verdict'; identity = $high; tier = 'C'; expected = 'not cleared'; edit = { param($r) $r.reviews[0].verdict = "clear`u{200B}" } },
        @{ name = 'soft-hyphen standard path'; identity = $high; tier = 'C'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[0].path += "`u{00AD}" } },
        @{ name = 'array reviewer'; identity = $high; tier = 'C'; reviewers = @('same', 'same', 'same'); expected = 'one reviewer name'; edit = { param($r) $r.reviews[0].reviewer = @('one', 'two', 'three') } },
        @{ name = 'format-character reviewer'; identity = $high; tier = 'C'; reviewers = @('same', "same`u{200B}", 'other'); expected = 'one reviewer name' },
        @{ name = 'case-variant reviewers'; identity = $high; tier = 'C'; reviewers = @('same', 'SAME', 'other'); expected = 'at least 3 distinct' },
        @{ name = 'report for another tree'; identity = $high; tier = 'C'; expected = 'does not name the candidate tree'; edit = { param($r) $null = Set-FixtureFile $r.reviews[1].report "Report for tree $($medium.treeIdentity)." } },
        @{ name = 'tier below computed B'; identity = $medium; tier = 'A'; reviewers = @('solo'); expected = "below the computed tier 'B'" },
        @{ name = 'tier B without pre-review'; identity = $medium; tier = 'B'; reviewers = @('solo'); expected = 'requires preReview' },
        @{ name = 'tier B empty pre-review'; identity = $medium; tier = 'B'; reviewers = @('solo'); pre = $true; expected = 'requires preReview'; edit = { param($r) $null = Set-FixtureFile $r.preReview.report '' } },
        @{ name = 'tier B below computed C'; identity = $high; tier = 'B'; reviewers = @('solo'); pre = $true; expected = "below the computed tier 'C'" },
        @{ name = 'tier C with two reviewers'; identity = $high; tier = 'C'; reviewers = @('one', 'two'); expected = 'at least 3 distinct' },
        @{ name = 'tier C duplicate reviewers'; identity = $high; tier = 'C'; reviewers = @('same', 'same', 'other'); expected = 'at least 3 distinct' },
        @{ name = 'not cleared'; identity = $high; tier = 'C'; expected = 'not cleared'; edit = { param($r) $r.reviews[2].verdict = 'blocked' } },
        @{ name = 'empty report'; identity = $high; tier = 'C'; expected = 'missing or empty'; edit = { param($r) $null = Set-FixtureFile $r.reviews[0].report '' } },
        @{ name = 'unresolved finding'; identity = $high; tier = 'C'; expected = 'unresolved confirmed'; edit = { param($r) $r.unresolvedConfirmedFindings = @('unfixed') } },
        @{ name = 'omitted findings'; identity = $high; tier = 'C'; expected = 'unresolved confirmed'; edit = { param($r) $r.PSObject.Properties.Remove('unresolvedConfirmedFindings') } },
        @{ name = 'incomplete paths'; identity = $high; tier = 'C'; expected = 'complete changed tree'; edit = { param($r) $r.paths = @() } },
        @{ name = 'wrong profile'; identity = $high; tier = 'C'; expected = 'schema/profile mismatch'; edit = { param($r) $r.profile = 'stdlib-core' } },
        @{ name = 'identity mismatch'; identity = $high; tier = 'C'; expected = 'settled identity changed'; edit = { param($r) $r.treeIdentity = $medium.treeIdentity } },
        @{ name = 'omitted individual lens'; identity = $high; tier = 'C'; expected = "each review must include required lens 'test-adequacy'"; edit = { param($r) $r.reviews[1].lenses = @($r.reviews[1].lenses | Where-Object { $_ -cne 'test-adequacy' }) } },
        @{ name = 'case-variant individual lens'; identity = $high; tier = 'C'; expected = "required lens 'spec-alignment'"; edit = { param($r) $r.reviews[0].lenses = @($r.reviews[0].lenses | ForEach-Object { if ($_ -ceq 'spec-alignment') { 'SPEC-ALIGNMENT' } else { $_ } }) } },
        @{ name = 'reviewer omits standards'; identity = $high; tier = 'C'; expected = 'all required code standards'; edit = { param($r) $r.reviews[0].standards = $null } },
        @{ name = 'reviewer omits one standard'; identity = $high; tier = 'C'; expected = 'all required code standards'; edit = { param($r) $r.reviews[0].standards = @($r.reviews[0].standards | Select-Object -Skip 1) } },
        @{ name = 'standard not applied'; identity = $high; tier = 'C'; expected = 'applied=true'; edit = { param($r) $r.reviews[0].standards[0].applied = $false } },
        @{ name = 'string standard application'; identity = $high; tier = 'C'; expected = 'applied=true'; edit = { param($r) $r.reviews[0].standards[0].applied = 'true' } },
        @{ name = 'array standard hash'; identity = $high; tier = 'C'; expected = 'exact SHA256'; edit = { param($r) $r.reviews[0].standards[0].sha256 = @($r.reviews[0].standards[0].sha256) } },
        @{ name = 'stale standard hash'; identity = $high; tier = 'C'; expected = 'standard is missing or changed'; edit = { param($r) $r.reviews[0].standards[0].sha256 = 'a' * 64 } },
        @{ name = 'duplicate standard'; identity = $high; tier = 'C'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[1] = $r.reviews[0].standards[0] } },
        @{ name = 'case alias standard'; identity = $high; tier = 'C'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[0].path = $r.reviews[0].standards[0].path.ToUpperInvariant() } },
        @{ name = 'unrelated standard'; identity = $high; tier = 'C'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[0].path = 'development/agent-workflow-profiles.json' } }
    )) {
        $reviewers = if ($case.reviewers) { $case.reviewers } else { @('fixture-1', 'fixture-2', 'fixture-3') }
        $path = Write-FixtureReview $case.identity $case.tier $reviewers -PreReview:([bool]$case.pre)
        if ($case.edit) { Edit-FixtureJson $path $case.edit }
        Assert-HarnessRejects $case.name $case.expected { & $read $path $case.identity }
    }
    $bukOnly = @(Get-RequiredReviewStandards @('lib/Std.Kernel/src/kernel.buk'))
    foreach ($extension in @('fs', 'fsi', 'fsx', 'fsproj')) {
        if (@(Get-RequiredReviewStandards @("src/fixture.$extension")).Count -ne $bukOnly.Count + 1) { throw "F# standard not required for .$extension" }
    }
    # An admitted review must re-read identically: report, pre-review, attestation and standards are bound.
    $path = Write-FixtureReview $medium 'B' @('solo') -PreReview
    $evidence = & $read $path $medium
    Assert-ReviewUnchanged $evidence 'foundation' $medium
    foreach ($case in @(@('.buk/reviews/fixture/report-0.md', 'changed since admission'), @('.buk/reviews/fixture/pre.md', 'changed since admission'), @('development/buk-stdlib-code-standards.md', 'standard is missing or changed'))) {
        $file = Join-Path $Root $case[0]
        $bytes = [IO.File]::ReadAllBytes($file)
        try { [IO.File]::AppendAllText($file, ' changed'); Assert-HarnessRejects "changed $($case[0])" $case[1] { Assert-ReviewUnchanged $evidence 'foundation' $medium } }
        finally { [IO.File]::WriteAllBytes($file, $bytes) }
    }
    Edit-FixtureJson $path { param($r) $r.goal = 'edited goal' }
    Assert-HarnessRejects 'changed attestation' 'changed since admission' { Assert-ReviewUnchanged $evidence 'foundation' $medium }

    # Truth promotion needs an evidenceClaims mapping to exact passing test names.
    $ledger = Set-FixtureFile 'status/language-capabilities.json' '{"capabilities":[{"id":"fixture","state":"validated","evidence":["fixture.native"]}]}'
    $claims = Join-Path $Root '.buk/reviews/claims.json'
    $claimReview = [pscustomobject]@{ attestation = $claims }
    $identity = Get-CandidateIdentity
    Write-HarnessJson $claims ([ordered]@{ evidenceClaims = @() })
    Assert-HarnessRejects 'unsupported truth promotion' 'exact passing S3 test names' { Assert-TruthEvidence $identity $claimReview @($TestStep) }
    Write-HarnessJson $claims ([ordered]@{ evidenceClaims = @(Get-TruthClaims $identity | ForEach-Object { $_.tests = @('fixture.passes'); $_ }) })
    if (@(Get-TruthClaims $identity).Count -ne 2) { throw 'truth claims omit the state or evidence promotion' }
    Assert-TruthEvidence $identity $claimReview @($TestStep)
    Assert-HarnessRejects 'truth without executed evidence' 'exact passing S3 test names' { Assert-TruthEvidence $identity $claimReview @() }
    Edit-FixtureJson $claims { param($c) foreach ($claim in $c.evidenceClaims) { $claim.tests = @('Fixture.Passes') } }
    Assert-HarnessRejects 'case-mismatched test name' 'exact passing S3 test names' { Assert-TruthEvidence $identity $claimReview @($TestStep) }
    Remove-Item -LiteralPath $ledger
    Remove-Item -LiteralPath (Split-Path -Parent $ledger)
}

# Publication refusals, publish, push rejection with exact-commit retry and an
# advanced origin.
function Test-PublishFixture([string] $Root, [string] $Remote, [scriptblock] $MakeReceipt) {
    $unicode = Join-Path $Root 'данные with spaces.txt'
    # Profiles without release-build and tests cannot validate or publish build inputs.
    $profiles = (Read-Profiles).profiles
    foreach ($path in @('src/Buk.Mir/Mir.fs', 'SRC/Buk.Mir/Mir.fs', 'tests/corpus/case.buk', 'tests/Buk.Tests/Buk.Tests.fsproj', 'lib/Std.Kernel/src/kernel.buk', 'dogfood/app/buk.toml',
        'src/Directory.Build.props', 'Directory.Packages.props', 'tests/Buk.Tests/packages.lock.json', 'global.json', 'Buk.sln', 'NuGet.Config')) {
        Assert-HarnessRejects "foundation over $path" 'lacks the release-build and tests' { Assert-ProfileCoversChanges 'foundation' $profiles.foundation @('roadmap/plan.md', $path) }
        Assert-ProfileCoversChanges 'stdlib-core' $profiles.'stdlib-core' @($path)
    }
    Assert-ProfileCoversChanges 'foundation' $profiles.foundation @('tools/buk.ps1', 'lib/Std.IO/README.md', 'tests/README.md', 'status/project-state.json', 'development/validation-policy.md')
    $compilerSource = Set-FixtureFile 'src/Fixture.fs' 'module Fixture'
    Assert-HarnessRejects 'foundation validation over compiler source' 'lacks the release-build and tests' { Invoke-Profile 'foundation' '' }
    Assert-HarnessRejects 'foundation receipt over compiler source' 'lacks the release-build and tests' { Invoke-ReviewedPublish (& $MakeReceipt) 'Must not publish' }
    Remove-Item -LiteralPath (Split-Path -Parent $compilerSource) -Recurse
    $receiptPath = & $MakeReceipt
    $sequencer = Join-Path $Root '.git/sequencer'
    New-Item -ItemType Directory -Path $sequencer | Out-Null
    Assert-HarnessRejects 'publish unfinished sequencer' 'unfinished Git operation: sequencer' { Invoke-ReviewedPublish $receiptPath 'Must preserve sequencer' }
    Remove-Item -LiteralPath $sequencer
    $base = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $null = Invoke-HarnessGit @('symbolic-ref', 'HEAD', 'refs/heads/Main')
    $null = Invoke-HarnessGit @('update-ref', 'refs/heads/Main', $base)
    Assert-HarnessRejects 'publish case-variant branch' 'publication requires local main' { Invoke-ReviewedPublish $receiptPath 'Must preserve branch' }
    $null = Invoke-HarnessGit @('symbolic-ref', 'HEAD', 'refs/heads/main')
    $null = Invoke-HarnessGit @('config', 'remote.origin.pushurl', ($Remote + '-other'))
    Assert-HarnessRejects 'distinct push destination' 'one identical origin' { Invoke-ReviewedPublish $receiptPath 'Must not update wrong destination' }
    $null = Invoke-HarnessGit @('config', '--unset', 'remote.origin.pushurl')
    Assert-HarnessRejects 'missing receipt message' 'publish requires' { Invoke-ReviewedPublish $receiptPath '' }
    Assert-HarnessRejects 'foreign receipt schema' 'passing buk.validation-receipt.v3' { Edit-FixtureJson $receiptPath { param($r) $r.schemaVersion = 'buk.validation-receipt.v2' }; Invoke-ReviewedPublish $receiptPath 'Must not publish' }
    $receiptPath = & $MakeReceipt
    foreach ($case in @(
        @{ name = 'failed receipt step'; expected = 'exact successful profile steps'; edit = { param($r) $r.results[0].result = 'failed' } },
        @{ name = 'missing receipt step'; expected = 'exact successful profile steps'; edit = { param($r) $r.results = @($r.results | Select-Object -Skip 1) } },
        @{ name = 'changed receipt profile'; expected = 'unknown or changed'; edit = { param($r) $r.profileIdentity = 'a' * 64 } },
        @{ name = 'changed receipt toolchain'; expected = 'toolchain changed'; edit = { param($r) $r.toolchainIdentity = 'a' * 64 } }
    )) {
        Edit-FixtureJson $receiptPath $case.edit
        Assert-HarnessRejects $case.name $case.expected { Invoke-ReviewedPublish $receiptPath 'Must not publish' }
        $receiptPath = & $MakeReceipt
    }
    [IO.File]::WriteAllText($unicode, 'stale')
    Assert-HarnessRejects 'stale publish' 'content differs' { Invoke-ReviewedPublish $receiptPath 'Must not commit' }
    [IO.File]::WriteAllText($unicode, 'other')
    Invoke-ReviewedPublish $receiptPath 'Publish harness fixture'
    if ((Get-RemoteTip 'refs/heads/main') -cne (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -or -not (Test-CleanWorktree)) { throw 'publish did not push the reviewed commit' }

    [IO.File]::WriteAllText($unicode, 'next slice')
    $receiptPath = & $MakeReceipt
    $hook = Join-Path $Remote 'hooks/pre-receive'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $hook) | Out-Null
    [IO.File]::WriteAllText($hook, "#!/bin/sh`nexit 1`n", [Text.UTF8Encoding]::new($false))
    if (-not $IsWindows) { [IO.File]::SetUnixFileMode($hook, [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite -bor [IO.UnixFileMode]::UserExecute) }
    $before = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    Assert-HarnessRejects 'push rejection' 'local reviewed commit' { Invoke-ReviewedPublish $receiptPath 'Preserved after push rejection' }
    $preserved = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    if ($preserved -ceq $before -or (Get-RemoteTip 'refs/heads/main') -cne $before) { throw 'push-rejected local commit was not preserved' }
    # A merge whose first parent is the base and whose tree is reviewed is not the publication commit.
    $merge = (Invoke-HarnessGit @('commit-tree', "$preserved^{tree}", '-p', $before, '-p', (New-FixtureCommit (New-FixtureTree '') '' 'Unrelated root'), '-m', 'Merge fixture')).Trim()
    $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $merge)
    Assert-HarnessRejects 'merge-commit publish retry' 'neither receipt base nor its exact publication commit' { Invoke-ReviewedPublish $receiptPath 'Must not publish a merge' }
    $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $preserved)
    Remove-Item -LiteralPath $hook
    Invoke-ReviewedPublish $receiptPath 'Retry must preserve original commit'
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $preserved -or (Get-RemoteTip 'refs/heads/main') -cne $preserved) { throw 'publish retry created a different commit' }

    [IO.File]::WriteAllText($unicode, 'third')
    $receiptPath = & $MakeReceipt
    $foreign = New-FixtureCommit (New-FixtureTree "$preserved^{tree}" @{ 'remote-added.txt' = 'remote content' }) $preserved 'Remote advancement fixture'
    $null = Invoke-HarnessGit @('push', 'origin', "${foreign}:refs/heads/main")
    Assert-HarnessRejects 'remote advance' 'origin/main advanced' { Invoke-ReviewedPublish $receiptPath 'Must not overwrite remote' }
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $preserved -or (Get-RemoteTip 'refs/heads/main') -cne $foreign) { throw 'remote rejection changed local or remote main' }
    $null = Invoke-HarnessGit @('checkout', '--', 'данные with spaces.txt')
    $null = Invoke-HarnessGit @('merge', '--ff-only', 'refs/remotes/origin/main')
}

# Branch flow on the fixture repository and its bare origin: slice identity, land
# refusals (main, detached, dirty, unfinished operation, distinct push URL,
# changed tree, advanced origin, diverged branch ref), fast-forward landing with
# branch push and retry, then slice-start and the slice-pr plan.
function Test-SliceFlowFixture([string] $Root, [scriptblock] $MakeReceipt) {
    $mainHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    if (-not (Test-CleanWorktree) -or (Update-OriginMain) -cne $mainHead) { throw 'slice-flow fixture requires a clean published main' }
    # A decoy ref whose tail is refs/heads/main (listed first by ls-remote) stays for every land below.
    $null = Invoke-HarnessGit @('push', 'origin', "$(New-FixtureCommit "$mainHead^{tree}" $mainHead 'Decoy'):refs/heads/a/refs/heads/main")
    if ((Get-RemoteTip 'refs/heads/main') -cne $mainHead) { throw 'remote tip followed a decoy ref ending in refs/heads/main' }
    $placeholder = Join-Path $Root '.buk/land-placeholder.json'
    Write-HarnessJson $placeholder ([ordered]@{ schemaVersion = 'placeholder' })
    Assert-HarnessRejects 'land on main' 'not main' { Invoke-SliceLand $placeholder }
    if ($null -ne (Get-SliceBranchContext)) { throw 'local main was treated as a slice branch' }
    $null = Invoke-HarnessGit @('checkout', '--detach', 'HEAD')
    Assert-HarnessRejects 'land detached' 'detached HEAD' { Invoke-SliceLand $placeholder }
    if ($null -ne (Get-SliceBranchContext)) { throw 'detached HEAD was treated as a slice branch' }
    $null = Invoke-HarnessGit @('checkout', 'main')

    $branch = 'slice/land-fixture'
    $null = Invoke-HarnessGit @('checkout', '-b', $branch)
    $landPath = Set-FixtureFile 'land-fixture.txt' 'first landing'
    $null = Invoke-HarnessGit @('add', 'land-fixture.txt')
    $null = Invoke-HarnessGit @('commit', '-m', 'Land fixture')
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $identity = Get-CandidateIdentity -Fetch
    if ($identity.baseIdentity -cne $mainHead -or $identity.treeIdentity -cne (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -or
        (@(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity) -join ',') -cne 'land-fixture.txt') { throw 'clean slice branch identity is not its committed diff against origin/main' }
    [IO.File]::WriteAllText($landPath, 'uncommitted')
    if ((Get-CandidateIdentity).baseIdentity -cne $head) { throw 'dirty slice branch did not keep the worktree candidate' }
    [IO.File]::WriteAllText($landPath, 'first landing')
    $receiptPath = & $MakeReceipt $identity

    $dirty = Set-FixtureFile 'land-dirty.txt' 'dirty'
    Assert-HarnessRejects 'land dirty worktree' 'clean worktree' { Invoke-SliceLand $receiptPath }
    Remove-Item -LiteralPath $dirty
    foreach ($operation in @('MERGE_HEAD', 'CHERRY_PICK_HEAD', 'REVERT_HEAD', 'rebase-merge', 'rebase-apply', 'sequencer')) {
        $operationPath = Join-Path $Root ".git/$operation"
        [IO.File]::WriteAllText($operationPath, $head)
        Assert-HarnessRejects "land unfinished $operation" "unfinished Git operation: $operation" { Invoke-SliceLand $receiptPath }
        Remove-Item -LiteralPath $operationPath
    }
    $remoteUrl = (Invoke-HarnessGit @('remote', 'get-url', 'origin')).Trim()
    $null = Invoke-HarnessGit @('config', 'remote.origin.pushurl', ($remoteUrl + '-other'))
    Assert-HarnessRejects 'land distinct push destination' 'one identical origin' { Invoke-SliceLand $receiptPath }
    $null = Invoke-HarnessGit @('config', '--unset', 'remote.origin.pushurl')
    [IO.File]::WriteAllText($landPath, 'unreviewed follow-up')
    $null = Invoke-HarnessGit @('commit', '-am', 'Unreviewed follow-up')
    Assert-HarnessRejects 'land changed tree' 'landing tree differs' { Invoke-SliceLand $receiptPath }
    $null = Invoke-HarnessGit @('reset', '--hard', $head)
    if ((Get-RemoteTip 'refs/heads/main') -cne $mainHead) { throw 'a refused land updated origin/main' }

    Invoke-SliceLand $receiptPath
    if ((Get-RemoteTip 'refs/heads/main') -cne $head -or (Get-RemoteTip "refs/heads/$branch") -cne $head) { throw 'land did not fast-forward origin/main and push the slice branch' }
    Invoke-SliceLand $receiptPath

    [IO.File]::WriteAllText($landPath, 'second landing')
    $null = Invoke-HarnessGit @('commit', '-am', 'Second land fixture')
    $null = Invoke-HarnessGit @('push', 'origin', "HEAD:refs/heads/$branch")
    $receiptPath = & $MakeReceipt (Get-CandidateIdentity -Fetch)
    $foreign = New-FixtureCommit "$head^{tree}" $head 'Remote advancement fixture'
    $null = Invoke-HarnessGit @('push', 'origin', "${foreign}:refs/heads/main")
    Assert-HarnessRejects 'land after origin advanced' 'origin/main advanced' { Invoke-SliceLand $receiptPath }
    if ((Get-RemoteTip 'refs/heads/main') -cne $foreign) { throw 'land overwrote an advanced origin/main' }

    # Rebase equivalent: the reviewed change re-applied on the advanced tip.
    $null = Invoke-HarnessGit @('reset', '--hard', $foreign)
    [IO.File]::WriteAllText($landPath, 'second landing')
    $null = Invoke-HarnessGit @('commit', '-am', 'Rebased second land fixture')
    $rebased = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $receiptPath = & $MakeReceipt (Get-CandidateIdentity -Fetch)
    Assert-HarnessRejects 'land diverged branch ref' 'slice branch push was rejected' { Invoke-SliceLand $receiptPath }
    if ((Get-RemoteTip 'refs/heads/main') -cne $foreign) { throw 'a rejected branch push still updated origin/main' }
    $null = Invoke-HarnessGit @('push', "--force-with-lease=refs/heads/${branch}", 'origin', "HEAD:refs/heads/$branch")
    Invoke-SliceLand $receiptPath
    if ((Get-RemoteTip 'refs/heads/main') -cne $rebased) { throw 'rebased slice did not land' }
    $null = Invoke-HarnessGit @('checkout', 'main')
    $null = Invoke-HarnessGit @('merge', '--ff-only', 'refs/remotes/origin/main')

    $slicesParent = New-GeneratedDirectory 'buk-harness-slices-'
    $sliceRoot = Join-Path $slicesParent 's99-fixture'
    try {
        foreach ($bad in @('', 'bad/id', '-flag', 'dots..id', 'name.lock')) { Assert-HarnessRejects "slice-start id '$bad'" 'requires -SliceId' { Invoke-SliceStart $bad $slicesParent } }
        $record = Invoke-SliceStart 'S99-Fixture' $slicesParent
        $recorded = Read-Json (Join-Path $sliceRoot '.buk/slice.json')
        if ($record.branch -cne 'slice/s99-fixture' -or $recorded.id -cne 'S99-Fixture' -or $recorded.base -cne $rebased -or $recorded.spec -cne 'roadmap/slices/S99-Fixture.md' -or
            (Invoke-HarnessGit @('rev-parse', 'HEAD') -Root $sliceRoot).Trim() -cne $rebased -or
            (Invoke-HarnessGit @('branch', '--show-current') -Root $sliceRoot).Trim() -cne 'slice/s99-fixture') { throw 'slice-start did not create the recorded worktree branch at origin/main' }
        Assert-HarnessRejects 'slice-start existing branch' 'slice branch already exists' { Invoke-SliceStart 'S99-Fixture' (Join-Path $slicesParent 'elsewhere') }
        New-Item -ItemType Directory -Path (Join-Path $slicesParent 's98-fixture') | Out-Null
        Assert-HarnessRejects 'slice-start existing directory' 'directory already exists' { Invoke-SliceStart 'S98-Fixture' $slicesParent }
        if (Test-GitReference 'refs/heads/slice/s98-fixture') { throw 'refused slice-start created a branch' }
        Assert-HarnessRejects 'slice-pr on main' 'requires a slice branch' { Invoke-SlicePullRequest -DryRun }
        $script:RepositoryRoot = $sliceRoot
        try {
            $null = Set-FixtureFile 'roadmap/slices/S99-Fixture.md' "Intro`n# S99-Fixture: Fixture slice`n## Later`n"
            $plan = Invoke-SlicePullRequest -DryRun
            if ($plan.title -cne 'S99-Fixture: Fixture slice' -or $plan.tier -cne 'A' -or $plan.body -notmatch 'Review tier: A' -or $plan.body -notmatch 'roadmap/slices/S99-Fixture\.md' -or
                ($plan.push -join ' ') -cne 'push -u origin slice/s99-fixture' -or ($plan.create[0..8] -join ' ') -cne "pr create --draft --base main --head slice/s99-fixture --title $($plan.title)") { throw 'slice-pr dry-run plan is wrong' }
            if (Test-Path -LiteralPath $plan.bodyPath) { throw 'slice-pr dry run wrote files' }
            $null = Set-FixtureFile 'roadmap/slices/S99-Fixture.md' "# Fixture heading`n"
            $null = Set-FixtureFile 'src/Buk.Codegen/Fixture.fs' 'module Fixture'
            $plan = Invoke-SlicePullRequest -DryRun
            if ($plan.title -cne 'S99-Fixture: Fixture heading' -or $plan.tier -cne 'C') { throw 'slice-pr plan did not follow the spec heading and changed-tree tier' }
        }
        finally { $script:RepositoryRoot = $Root }
    }
    finally {
        try { $null = Invoke-HarnessGit @('worktree', 'remove', '--force', $sliceRoot) } catch { }
        Remove-GeneratedDirectory $slicesParent 'buk-harness-slices-*'
    }
}

# With the verified build of the real repository: a corrupted copied output is
# not trusted, and a real numeric-policy profile run emits a receipt that publishes.
function Test-CompilerFixture([string] $Root, [string] $OriginalRoot) {
    $script:RepositoryRoot = $OriginalRoot
    try {
        Assert-ReleaseBuild
        $testProject = @(Get-BuildProjectGraph | Where-Object { $_.path -like 'tests/*' })[0]
        $copied = Join-Path (Get-ProjectOutputDirectory $testProject) 'Buk.Semantics.dll'
        $bytes = [IO.File]::ReadAllBytes($copied)
        try { [IO.File]::WriteAllBytes($copied, ([byte[]]@($bytes) + [byte]0)); if (Test-CurrentReleaseBuild) { throw 'corrupted copied runtime output was trusted' } }
        finally { [IO.File]::WriteAllBytes($copied, $bytes) }
        Assert-ReleaseBuild
    }
    finally { $script:RepositoryRoot = $Root }
    # Fixture inputs run through the original verified compiler.
    $productionCompiler = ${function:Invoke-BukCompiler}
    function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild) {
        $fixtureRoot = $script:RepositoryRoot
        try { $script:RepositoryRoot = $OriginalRoot; & $productionCompiler $Arguments -RequireCurrentBuild }
        finally { $script:RepositoryRoot = $fixtureRoot }
    }
    # The Std fixture is published first: a profile without release-build and tests
    # may not validate lib/ changes, only the profile change that adds numeric-policy.
    $null = Set-FixtureFile 'lib/fixture/buk.toml' "[package]`nname = `"fixture`"`nkind = `"library`"`nroot = `"src`"`n"
    $null = Set-FixtureFile 'lib/fixture/src/main.buk' 'module NumericFixture; export func Read(): i32 { return 42; }'
    $null = Invoke-HarnessGit @('add', '--', 'lib/fixture')
    $null = Invoke-HarnessGit @('commit', '-m', 'Numeric-policy fixture package')
    $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')
    Edit-FixtureJson (Join-Path $Root 'development/agent-workflow-profiles.json') { param($p) $p.profiles.foundation.rootSteps = @('numeric-policy'); $p.profiles.foundation | Add-Member -NotePropertyName numericPolicyMode -NotePropertyValue 'report' -Force }
    $identity = Get-CandidateIdentity
    $reviewPath = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview
    Invoke-Profile 'foundation' $reviewPath
    $receiptPath = Join-Path $Root ".buk/receipts/foundation/$($identity.baseIdentity)-$($identity.trackedContentDigest).json"
    $record = (Read-Json $receiptPath).results[0].numericPolicy[0]
    $report = Read-Json (Join-Path $Root $record.path)
    if ($record.compliant -or $record.violations -ne 1 -or @($report.qualifications).Count -ne 2 -or @($report.qualifications | Where-Object { -not $_.passed }).Count) {
        throw 'real numeric-policy fixture did not retain qualified report-mode debt'
    }
    Invoke-ReviewedPublish $receiptPath 'Real numeric-policy fixture'
    Write-Host 'PASS compiler fixture: stamp output corruption, real numeric-policy receipt and publication'
}

function Test-HarnessState([switch] $WithCompiler) {
    $script:HarnessFixture = $true
    $originalRoot = $script:RepositoryRoot
    $root = New-GeneratedDirectory 'buk-harness-state-'
    $remote = Join-Path (Get-GeneratedTempParent) ('buk-harness-remote-' + [guid]::NewGuid().ToString('N'))
    try {
        $script:RepositoryRoot = $root
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'), @('core.autocrlf', 'false'))) { $null = Invoke-HarnessGit (@('config') + $setting) }
        $null = Set-FixtureFile '.gitignore' ".buk/`n"
        $null = Set-FixtureFile 'seed.txt' 'seed'
        foreach ($relative in @('development/agent-workflow-profiles.json') + @(Get-RequiredReviewStandards @('x.fs'))) {
            $null = Set-FixtureFile $relative ([IO.File]::ReadAllText((Join-Path $originalRoot $relative)))
        }
        $null = Invoke-HarnessGit @('add', '--all')
        $null = Invoke-HarnessGit @('commit', '-m', 'Seed harness test')
        $null = Invoke-HarnessGit @('init', '--bare', $remote)
        $null = Invoke-HarnessGit @('remote', 'add', 'origin', $remote)
        $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')
        $null = Update-OriginMain

        Test-IdentityFixture $root
        Test-BuildStampFixture $root
        $testStep = Test-TestEvidenceFixture
        Test-NumericPolicyFixture $root
        Test-ReviewFixture $root $testStep
        $makeReceipt = {
            param($identity)
            if ($null -eq $identity) { $identity = Get-CandidateIdentity }
            $reviewPath = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview
            $profile = (Read-Profiles).profiles.foundation
            $receiptPath = Join-Path $script:RepositoryRoot '.buk/receipt.json'
            Write-HarnessJson $receiptPath ([ordered]@{
                schemaVersion = $script:ReceiptSchema; result = 'passed'; profile = 'foundation'; profileIdentity = Get-JsonIdentity $profile
                baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity
                review = Read-ReviewEvidence $reviewPath 'foundation' $identity; toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
                results = @($profile.rootSteps | ForEach-Object { [ordered]@{ step = $_; result = 'passed' } })
            })
            return $receiptPath
        }
        Test-PublishFixture $root $remote $makeReceipt
        Test-SliceFlowFixture $root $makeReceipt
        if ($WithCompiler) { Test-CompilerFixture $root $originalRoot }
        Write-Host 'PASS harness-state: identity, build stamp, TRX, numeric policy, tiered review, truth claims, publish, land and slice flow'
    }
    finally {
        $script:HarnessFixture = $false
        $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $root 'buk-harness-state-*'
        Remove-GeneratedDirectory $remote 'buk-harness-remote-*'
    }
}

