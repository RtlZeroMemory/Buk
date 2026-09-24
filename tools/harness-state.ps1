# Internal state/evidence helpers. tools/buk.ps1 is the only command entry point.
$script:HarnessCommands = [System.Collections.Generic.List[object]]::new()
$script:TestEvidence = [System.Collections.Generic.List[object]]::new()
$script:NumericPolicyEvidence = [System.Collections.Generic.List[object]]::new()
$script:FullSuiteEvidence = $null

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
        $start.ArgumentList.Add('-c'); $start.ArgumentList.Add('commit.gpgSign=false')
        $start.ArgumentList.Add('-c'); $start.ArgumentList.Add('init.templateDir=')
    }
    foreach ($argument in @('-C', $Root, '-c', 'core.excludesFile=') + $GitArguments) {
        $start.ArgumentList.Add($argument)
    }
    if ($IndexFile) { $start.Environment['GIT_INDEX_FILE'] = $IndexFile }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $text = $stdout.GetAwaiter().GetResult()
        $errorText = $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw "git $($GitArguments[0]) failed ($($process.ExitCode)): $errorText" }
        return $text
    }
    finally { $process.Dispose() }
}

function Add-HarnessCommand([string] $Executable, [string[]] $Arguments) {
    $script:HarnessCommands.Add([ordered]@{
        executable = $Executable; arguments = $Arguments
        startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    })
}

function Invoke-TimedDotnet([string[]] $Arguments, [string] $Reason) {
    Add-HarnessCommand 'dotnet' $Arguments
    $record = $script:HarnessCommands[$script:HarnessCommands.Count - 1]
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $exitCode = -1
    try {
        & dotnet @Arguments | Out-Host
        $exitCode = $LASTEXITCODE
        return $exitCode
    }
    finally {
        $timer.Stop()
        $record['elapsedMilliseconds'] = $timer.Elapsed.TotalMilliseconds
        $record['exitCode'] = $exitCode
        $record['reason'] = $Reason
        Write-Host "TIMING dotnet $($Arguments[0]): $([math]::Round($timer.Elapsed.TotalMilliseconds, 1))ms; $Reason; exit=$exitCode"
    }
}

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

function Get-ProspectiveTree {
    $flags = (Invoke-HarnessGit @('ls-files', '-v', '-z')).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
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
    finally {
        foreach ($path in @($temporary, ($temporary + '.lock'))) {
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
        }
    }
}

function Get-HarnessIdentity {
    return [ordered]@{
        baseIdentity = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        trackedContentDigest = Get-TrackedContentDigest
        treeIdentity = Get-ProspectiveTree
    }
}

function Assert-SameIdentity($Expected, $Actual) {
    foreach ($field in @('baseIdentity', 'trackedContentDigest', 'treeIdentity')) {
        if ($Expected.$field -ne $Actual.$field) { throw "settled identity changed: $field" }
    }
}

function Get-BuildProjectGraph {
    $root = $script:RepositoryRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $projects = @(
        foreach ($directory in @('src', 'tests')) {
            Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot $directory) -Filter '*.fsproj' -File -Recurse |
                Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
        }
    )
    if ($projects.Count -eq 0) { throw 'Release project graph is missing' }
    $nodes = @(
        foreach ($project in $projects) {
            [xml] $document = Get-Content -LiteralPath $project.FullName -Raw
            if ($document.Project.Sdk -ne 'Microsoft.NET.Sdk' -or
                $document.SelectNodes('//Import|//Target|//UsingTask').Count -gt 0) {
                throw "unsupported MSBuild project behavior: $($project.FullName)"
            }
            $directory = $project.DirectoryName
            $path = [IO.Path]::GetRelativePath($script:RepositoryRoot, $project.FullName).Replace('\', '/')
            $inputs = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
            [void] $inputs.Add($path)
            $references = [System.Collections.Generic.List[string]]::new()
            foreach ($item in $document.SelectNodes('//Compile|//None|//Content|//EmbeddedResource|//ProjectReference')) {
                $include = $item.GetAttribute('Include')
                if (-not $include -or $include -match '[*?;$]' -or $item.HasAttribute('Condition') -or
                    ($item.ParentNode -is [System.Xml.XmlElement] -and $item.ParentNode.HasAttribute('Condition'))) {
                    throw "unsupported MSBuild item in $path"
                }
                $absolute = [IO.Path]::GetFullPath((Join-Path $directory $include))
                if (-not $absolute.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
                    throw "MSBuild input escapes the repository: $include"
                }
                $relative = [IO.Path]::GetRelativePath($script:RepositoryRoot, $absolute).Replace('\', '/')
                if ($item.LocalName -eq 'ProjectReference') { $references.Add($relative) }
                else { [void] $inputs.Add($relative) }
            }
            foreach ($file in Get-ChildItem -LiteralPath $directory -File -Recurse) {
                if ($file.FullName -match '[\\/](bin|obj)[\\/]') { continue }
                if ($file.Extension -in @('.fs', '.fsi', '.props', '.targets')) {
                    if ($file.Extension -in @('.props', '.targets')) {
                        [xml] $import = Get-Content -LiteralPath $file.FullName -Raw
                        if ($import.SelectNodes('//Import|//Target|//UsingTask').Count -gt 0) {
                            throw "unsupported MSBuild behavior: $($file.FullName)"
                        }
                    }
                    [void] $inputs.Add([IO.Path]::GetRelativePath($script:RepositoryRoot, $file.FullName).Replace('\', '/'))
                }
            }
            $assembly = @($document.SelectNodes('//AssemblyName') | Select-Object -First 1)
            [pscustomobject]@{
                path = $path; full = $project.FullName; directory = $directory
                assembly = if ($assembly.Count) { $assembly[0].InnerText } else { $project.BaseName }
                references = @($references); inputs = @($inputs)
            }
        }
    )
    $byPath = @{}
    foreach ($node in $nodes) { $byPath[$node.path] = $node }
    $ordered = [System.Collections.Generic.List[object]]::new()
    $pending = [System.Collections.Generic.List[object]]::new()
    foreach ($node in $nodes) { $pending.Add($node) }
    while ($pending.Count) {
        $advanced = $false
        foreach ($node in @($pending)) {
            foreach ($reference in $node.references) {
                if (-not $byPath.ContainsKey($reference)) { throw "unknown project reference: $reference" }
            }
            if (@($node.references | Where-Object { $_ -cnotin @($ordered | ForEach-Object path) }).Count -eq 0) {
                $ordered.Add($node)
                [void] $pending.Remove($node)
                $advanced = $true
            }
        }
        if (-not $advanced) { throw 'cyclic Release project graph' }
    }
    return @($ordered)
}

function Get-SharedBuildInputs($Projects) {
    $paths = @('Buk.sln', 'global.json', 'NuGet.Config', 'Directory.Build.props',
        'Directory.Build.targets', 'Directory.Packages.props', 'Directory.Solution.props',
        'Directory.Solution.targets', '.config/dotnet-tools.json',
        'tools/buk.ps1', 'tools/harness-state.ps1')
    $paths += @(Get-ChildItem -LiteralPath $script:RepositoryRoot -File |
        Where-Object { $_.Extension -in @('.props', '.targets') } |
        ForEach-Object Name)
    $root = $script:RepositoryRoot.TrimEnd('\', '/')
    $prefix = $root + [IO.Path]::DirectorySeparatorChar
    $directories = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($project in $Projects) {
        $directory = $project.directory
        while ($directory) {
            if (-not $directories.Add($directory)) { break }
            $parent = [IO.Path]::GetDirectoryName($directory)
            if (-not $parent -or $parent -eq $directory) { break }
            $directory = $parent
        }
    }
    foreach ($directory in $directories) {
        $response = Join-Path $directory 'Directory.Build.rsp'
        if (Test-Path -LiteralPath $response) { throw "unsupported MSBuild response file: $response" }
        $inside = $directory.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or
            $directory.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
        foreach ($name in @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props',
                'Directory.Solution.props', 'Directory.Solution.targets')) {
            $full = Join-Path $directory $name
            if ($inside) { $paths += [IO.Path]::GetRelativePath($root, $full).Replace('\', '/') }
            elseif (Test-Path -LiteralPath $full) { throw "unsupported ambient MSBuild input: $full" }
        }
    }
    $paths = @($paths | Sort-Object -Unique)
    foreach ($path in $paths | Where-Object { $_ -match '\.(props|targets)$' }) {
        $full = Join-Path $script:RepositoryRoot $path
        if (-not (Test-Path -LiteralPath $full)) { continue }
        [xml] $document = Get-Content -LiteralPath $full -Raw
        if ($document.SelectNodes('//Import|//Target|//UsingTask').Count -gt 0) {
            throw "unsupported shared MSBuild behavior: $path"
        }
    }
    return $paths
}

function Get-RestoreOutputPaths($Projects) {
    return @(
        foreach ($project in $Projects) {
            $directory = Join-Path $project.directory 'obj'
            foreach ($name in @('project.assets.json', 'project.nuget.cache')) {
                [IO.Path]::GetRelativePath($script:RepositoryRoot, (Join-Path $directory $name)).Replace('\', '/')
            }
            if (Test-Path -LiteralPath $directory) {
                Get-ChildItem -LiteralPath $directory -File -Filter '*.nuget.g.*' |
                    ForEach-Object { [IO.Path]::GetRelativePath($script:RepositoryRoot, $_.FullName).Replace('\', '/') }
            }
        }
    )
}

function Get-BuildInputSnapshot($Projects) {
    $shared = @(Get-SharedBuildInputs $Projects)
    $restore = @($shared) + @($Projects | ForEach-Object path) + @(
        $Projects | ForEach-Object {
            [IO.Path]::GetRelativePath($script:RepositoryRoot, (Join-Path $_.directory 'packages.lock.json')).Replace('\', '/')
        }
    )
    return [ordered]@{
        graphIdentity = Get-JsonIdentity @($Projects | ForEach-Object {
            [ordered]@{ path = $_.path; assembly = $_.assembly; references = @($_.references) }
        })
        sharedIdentity = Get-TrackedContentDigest $shared
        restoreInputIdentity = Get-TrackedContentDigest $restore
        projectInputs = @($Projects | ForEach-Object {
            [ordered]@{ path = $_.path; digest = Get-TrackedContentDigest $_.inputs }
        })
    }
}

function Get-ReleaseTargetSuffix {
    [xml] $properties = Get-Content -LiteralPath (Join-Path $script:RepositoryRoot 'Directory.Build.props') -Raw
    $framework = @($properties.SelectNodes('//TargetFramework') | Select-Object -First 1)
    if ($framework.Count -ne 1 -or -not $framework[0].InnerText -or $framework[0].InnerText -match '[$;*?]') {
        throw 'unsupported Release target framework'
    }
    $rid = if ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64' } else { throw 'unsupported Release host platform' }
    return (Join-Path $framework[0].InnerText $rid)
}

function Get-ProjectReferenceIdentity($Project) {
    $path = Join-Path $Project.directory (Join-Path 'obj/Release' (Join-Path (Get-ReleaseTargetSuffix) (Join-Path 'ref' "$($Project.assembly).dll")))
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-ProjectOutputDirectory($Project) {
    $directory = Join-Path $Project.directory (Join-Path 'bin/Release' (Get-ReleaseTargetSuffix))
    if (-not (Test-Path -LiteralPath (Join-Path $directory "$($Project.assembly).dll"))) {
        throw "Release assembly is missing: $($Project.path)"
    }
    return $directory
}

function Get-BuildOutputs {
    $segment = [IO.Path]::DirectorySeparatorChar + 'bin' + [IO.Path]::DirectorySeparatorChar +
        'Release' + [IO.Path]::DirectorySeparatorChar + (Get-ReleaseTargetSuffix) +
        [IO.Path]::DirectorySeparatorChar
    $paths = @(
        foreach ($directory in @('src', 'tests')) {
            Get-ChildItem -LiteralPath (Join-Path $script:RepositoryRoot $directory) -File -Recurse |
                Where-Object { $_.FullName.Contains($segment, [StringComparison]::OrdinalIgnoreCase) } |
                ForEach-Object { [IO.Path]::GetRelativePath($script:RepositoryRoot, $_.FullName).Replace('\', '/') }
        }
    )
    return [ordered]@{ paths = $paths; digest = Get-TrackedContentDigest $paths }
}

function Get-TestOutputIdentity {
    $tests = @(Get-BuildProjectGraph | Where-Object { $_.path -like 'tests/*' })
    if ($tests.Count -ne 1) { throw 'expected one Release test project' }
    $directory = Get-ProjectOutputDirectory $tests[0]
    $paths = @(Get-ChildItem -LiteralPath $directory -File -Recurse |
        ForEach-Object { [IO.Path]::GetRelativePath($script:RepositoryRoot, $_.FullName).Replace('\', '/') })
    return (Get-TrackedContentDigest $paths)
}

function Get-ReleaseBuildFacts($Projects) {
    $inputs = Get-BuildInputSnapshot $Projects
    $outputs = Get-BuildOutputs
    return [ordered]@{
        inputs = $inputs; outputs = $outputs
        restoreOutputIdentity = Get-TrackedContentDigest (Get-RestoreOutputPaths $Projects)
        referenceOutputs = @($Projects | ForEach-Object {
            [ordered]@{ path = $_.path; digest = Get-ProjectReferenceIdentity $_ }
        })
        toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
    }
}

function Test-BuildStamp($Stamp, $Facts) {
    return $null -ne $Stamp -and $Stamp.schemaVersion -eq 'buk.build.v2' -and
        $Stamp.graphIdentity -eq $Facts.inputs.graphIdentity -and
        $Stamp.sharedIdentity -eq $Facts.inputs.sharedIdentity -and
        $Stamp.restoreInputIdentity -eq $Facts.inputs.restoreInputIdentity -and
        (Get-JsonIdentity $Stamp.projectInputs) -eq (Get-JsonIdentity $Facts.inputs.projectInputs) -and
        $Stamp.restoreOutputIdentity -eq $Facts.restoreOutputIdentity -and
        (Get-JsonIdentity $Stamp.referenceOutputs) -eq (Get-JsonIdentity $Facts.referenceOutputs) -and
        $Stamp.toolchainIdentity -eq $Facts.toolchainIdentity -and
        $Stamp.outputIdentity -eq $Facts.outputs.digest -and $Facts.outputs.paths.Count -gt 0
}

function Write-ReleaseBuildStamp($Facts) {
    Write-HarnessJson (Join-Path $script:RepositoryRoot '.buk/build/release.json') ([ordered]@{
        schemaVersion = 'buk.build.v2'
        graphIdentity = $Facts.inputs.graphIdentity
        sharedIdentity = $Facts.inputs.sharedIdentity
        restoreInputIdentity = $Facts.inputs.restoreInputIdentity
        projectInputs = $Facts.inputs.projectInputs
        restoreOutputIdentity = $Facts.restoreOutputIdentity
        referenceOutputs = $Facts.referenceOutputs
        toolchainIdentity = $Facts.toolchainIdentity
        outputIdentity = $Facts.outputs.digest
        timestampUtc = [DateTimeOffset]::UtcNow.ToString('O')
    })
}

function Invoke-VerifiedReleaseBuild([string] $Workspace) {
    if ($script:RequireVerifiedBuild) { throw 'a Release rebuild is forbidden while concurrent validation steps read the build outputs' }
    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
    if (Test-Path -LiteralPath $stampPath) { Remove-Item -LiteralPath $stampPath }
    $projects = @(Get-BuildProjectGraph)
    $inputIdentity = Get-JsonIdentity (Get-BuildInputSnapshot $projects)
    $toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
    Invoke-WorkspaceCommand restore -LockedRestore
    # A changed-content build cannot refresh a stamp using timestamp-only reuse.
    $arguments = @('build', $Workspace, '--configuration', 'Release', '--no-restore', '-t:Rebuild')
    if ((Invoke-TimedDotnet $arguments 'full Release rebuild') -ne 0) {
        throw 'Release rebuild failed; no build stamp was issued'
    }
    if ($inputIdentity -ne (Get-JsonIdentity (Get-BuildInputSnapshot (Get-BuildProjectGraph)))) {
        throw 'build inputs changed during Release rebuild'
    }
    if ($toolchainIdentity -ne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'build toolchain changed during Release rebuild' }
    Write-ReleaseBuildStamp (Get-ReleaseBuildFacts $projects)
}

function Test-CurrentReleaseBuild {
    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
    $stamp = $null
    $facts = $null
    try {
        if (Test-Path -LiteralPath $stampPath) { $stamp = Read-Json $stampPath }
        $facts = Get-ReleaseBuildFacts (Get-BuildProjectGraph)
    }
    catch { $stamp = $null }
    return (Test-BuildStamp $stamp $facts)
}

function Assert-ReleaseBuild {
    if (-not (Test-CurrentReleaseBuild)) { throw 'receipt input verification requires the current verified Release build; rebuild and revalidate the candidate' }
}

function Ensure-ReleaseBuild {
    Add-HarnessCommand 'harness' @('verify-release')
    $record = $script:HarnessCommands[$script:HarnessCommands.Count - 1]
    if ($script:RequireVerifiedBuild) {
        # Concurrent validation steps share the built outputs; nobody may rebuild them.
        $record['reason'] = 'verify only: concurrent validation forbids rebuilding'
        Assert-ReleaseBuild
        Write-Host 'BUILD verified (concurrent validation; no rebuild)'
        return
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $reason = 'input verification failed'
    try {
    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
    $stamp = if (Test-Path -LiteralPath $stampPath) { Read-Json $stampPath } else { $null }
    $projects = @(Get-BuildProjectGraph)
    $facts = Get-ReleaseBuildFacts $projects
    if (Test-BuildStamp $stamp $facts) {
        $reason = 'reuse: verified Release inputs and outputs'
        $timer.Stop()
        Write-Host "BUILD $reason"
        return
    }
    $sameFoundation = $null -ne $stamp -and $stamp.schemaVersion -eq 'buk.build.v2' -and
        $stamp.graphIdentity -eq $facts.inputs.graphIdentity -and
        $stamp.sharedIdentity -eq $facts.inputs.sharedIdentity -and
        $stamp.restoreInputIdentity -eq $facts.inputs.restoreInputIdentity -and
        $stamp.restoreOutputIdentity -eq $facts.restoreOutputIdentity -and
        (Get-JsonIdentity $stamp.referenceOutputs) -eq (Get-JsonIdentity $facts.referenceOutputs) -and
        $stamp.toolchainIdentity -eq $facts.toolchainIdentity -and
        $stamp.outputIdentity -eq $facts.outputs.digest
    if ($sameFoundation) {
        $reason = 'incremental: project source inputs changed'
        $timer.Stop()
        Write-Host 'BUILD incremental: project source inputs changed'
        Invoke-IncrementalReleaseBuild $projects $stamp $facts
    }
    else {
        $reason = 'full: stamp, graph, restore, toolchain or output identity changed'
        $timer.Stop()
        Write-Host 'BUILD full: stamp, graph, restore, toolchain or output identity changed'
        Invoke-VerifiedReleaseBuild (Assert-ImplementationWorkspace)
    }
    }
    finally {
        $timer.Stop()
        $record['elapsedMilliseconds'] = $timer.Elapsed.TotalMilliseconds
        $record['reason'] = $reason
        Write-Host "TIMING harness verify-release: $([math]::Round($timer.Elapsed.TotalMilliseconds, 1))ms; $reason"
    }
}

function Invoke-IncrementalReleaseBuild($Projects, $Stamp, $Before) {
    if ($script:RequireVerifiedBuild) { throw 'a Release rebuild is forbidden while concurrent validation steps read the build outputs' }
    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
    Remove-Item -LiteralPath $stampPath
    $changedReferences = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $priorInputs = @($Stamp.projectInputs)
    for ($index = 0; $index -lt $Projects.Count; $index++) {
        $project = $Projects[$index]
        $sourceChanged = $priorInputs[$index].path -ne $project.path -or
            $priorInputs[$index].digest -ne $Before.inputs.projectInputs[$index].digest
        $referenceChanged = @($project.references | Where-Object { $changedReferences.Contains($_) }).Count -gt 0
        if (-not $sourceChanged -and -not $referenceChanged) { continue }
        $oldReference = $Before.referenceOutputs[$index].digest
        $arguments = @('build', $project.full, '--configuration', 'Release', '--no-restore',
            '-t:Rebuild', '-p:BuildProjectReferences=false')
        if ((Invoke-TimedDotnet $arguments "project rebuild: $($project.path)") -ne 0) {
            throw "incremental Release rebuild failed: $($project.path)"
        }
        $newReference = Get-ProjectReferenceIdentity $project
        if (-not $oldReference -or -not $newReference -or $oldReference -ne $newReference) {
            [void] $changedReferences.Add($project.path)
        }
        $outputDirectory = Get-ProjectOutputDirectory $project
        $ownOutputs = @(Get-ChildItem -LiteralPath $outputDirectory -File |
            Where-Object { $_.Name -eq $project.assembly -or $_.Name.StartsWith($project.assembly + '.', [StringComparison]::Ordinal) })
        if ($ownOutputs.Count -eq 0) { throw "own Release outputs are missing: $($project.path)" }
        $descendants = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($candidate in $Projects) {
            if (@($candidate.references | Where-Object { $_ -eq $project.path -or $descendants.Contains($_) }).Count -eq 0) { continue }
            [void] $descendants.Add($candidate.path)
            $destination = Get-ProjectOutputDirectory $candidate
            foreach ($output in $ownOutputs) { Copy-Item -LiteralPath $output.FullName -Destination (Join-Path $destination $output.Name) -Force }
        }
        Write-Host "BUILD project: $($project.path); referenceChanged=$($changedReferences.Contains($project.path))"
    }
    if ((Get-JsonIdentity $Before.inputs) -ne (Get-JsonIdentity (Get-BuildInputSnapshot (Get-BuildProjectGraph)))) {
        throw 'build inputs changed during incremental Release rebuild'
    }
    if ($Before.toolchainIdentity -ne (Get-JsonIdentity (Get-ToolchainReceipt))) {
        throw 'build toolchain changed during incremental Release rebuild'
    }
    Write-ReleaseBuildStamp (Get-ReleaseBuildFacts $Projects)
}

# Identities a test run must leave unchanged: the complete tracked candidate, the
# Release build inputs and the test project's output bytes.
function Get-TestRunIdentity {
    return [ordered]@{
        tracked = Get-TrackedContentDigest
        build = Get-JsonIdentity (Get-BuildInputSnapshot (Get-BuildProjectGraph))
        testOutput = Get-TestOutputIdentity
    }
}

# Rechecks a test run against $Before. Build-input or test-output drift (or an
# unobservable after-state) means the stamp may no longer describe the binaries
# under test, so it is deleted. Drift confined to other tracked content (for
# example a documentation edit) still refuses test evidence for this candidate,
# but the stamp keeps describing the current build and is retained.
function Assert-TestRunIdentity($Before, [scriptblock] $Observe = { Get-TestRunIdentity }) {
    $after = $null
    try { $after = & $Observe } catch { $after = $null }
    if ($null -eq $after -or $Before.build -ne $after.build -or $Before.testOutput -ne $after.testOutput) {
        $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
        if (Test-Path -LiteralPath $stampPath) { Remove-Item -LiteralPath $stampPath }
        throw 'test inputs changed during execution; no test evidence was issued'
    }
    if ($Before.tracked -ne $after.tracked) {
        throw 'tracked content changed during test execution; no test evidence was issued (Release build stamp retained: build inputs and test outputs are unchanged)'
    }
}

function Read-TestEvidence([string] $Directory, [string] $TestFilter, [string[]] $ReportPaths) {
    $files = @(if ($ReportPaths) { $ReportPaths | ForEach-Object { Get-Item -LiteralPath $_ } } else { Get-ChildItem -LiteralPath $Directory -Filter '*.trx' -File -Recurse })
    if ($files.Count -eq 0) { throw 'test run produced no fresh TRX results' }
    $executed = 0L; $passed = 0L; $skipped = 0L
    $reports = @(
        foreach ($file in $files) {
            try { [xml] $result = Get-Content -LiteralPath $file.FullName -Raw }
            catch { throw "malformed TRX result '$($file.Name)'" }
            $summary = $result.TestRun.ResultSummary
            $counters = $summary.Counters
            if (-not $counters -or $summary.outcome -notin @('Completed', 'Passed')) { throw 'TRX result is incomplete or failed' }
            foreach ($name in @('total', 'executed', 'passed', 'failed', 'error', 'aborted', 'timeout', 'notExecuted')) {
                if ($counters.$name -notmatch '^\d+$') { throw "TRX counter '$name' is missing or invalid" }
            }
            if ([long]$counters.executed -eq 0 -or [long]$counters.passed -ne [long]$counters.executed -or
                [long]$counters.failed -ne 0 -or [long]$counters.error -ne 0 -or
                [long]$counters.aborted -ne 0 -or [long]$counters.timeout -ne 0) {
                throw 'TRX must contain executed passing tests and no failed/error/aborted/timed-out tests'
            }
            $testResults = @($result.TestRun.Results.UnitTestResult)
            if ($testResults.Count -ne [long]$counters.total -or
                [long]$counters.total -ne ([long]$counters.executed + [long]$counters.notExecuted) -or
                @($testResults | Where-Object outcome -EQ 'NotExecuted').Count -ne [long]$counters.notExecuted -or
                @($testResults | Where-Object outcome -EQ 'Passed').Count -ne [long]$counters.passed -or
                @($testResults | Where-Object { $_.outcome -notin @('Passed', 'NotExecuted') }).Count -gt 0) {
                throw 'TRX test results disagree with counters'
            }
            $executed += [long]$counters.executed
            $passed += [long]$counters.passed
            $skipped += [long]$counters.notExecuted
            [ordered]@{ path = [IO.Path]::GetRelativePath($script:RepositoryRoot, $file.FullName).Replace('\', '/'); sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant(); passedTests = @($testResults | Where-Object outcome -EQ 'Passed' | ForEach-Object testName) }
        }
    )
    return [ordered]@{ filter = $TestFilter; executed = $executed; passed = $passed; skipped = $skipped; reports = $reports }
}

# Ordinal, case-sensitive name -> occurrence count.
function Get-NameMultiplicity([string[]] $Names) {
    $counts = [Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
    foreach ($name in @($Names)) {
        if ($null -eq $name) { continue }
        if ($counts.ContainsKey($name)) { $counts[$name]++ } else { $counts[$name] = 1 }
    }
    return , $counts
}

# xUnit v2 truncates long theory string arguments in display names (50
# characters then an ellipsis), so distinct rows of one theory can share a
# display name. Category coverage therefore compares multisets: every listed
# display name needs at least as many passing full-suite results with that exact
# name. Rows sharing a display name belong to one method and share its traits,
# and the full suite admits no failed result, so equal names cannot hide one.
function Test-CategoryCoverageNames([string[]] $Listed, [string[]] $Passed) {
    $available = Get-NameMultiplicity $Passed
    foreach ($entry in (Get-NameMultiplicity $Listed).GetEnumerator()) {
        if (-not $available.ContainsKey($entry.Key) -or $available[$entry.Key] -lt $entry.Value) { return $false }
    }
    return $true
}

function Test-SameNameMultiset([string[]] $Left, [string[]] $Right) {
    $leftCounts = Get-NameMultiplicity $Left
    $rightCounts = Get-NameMultiplicity $Right
    if ($leftCounts.Count -ne $rightCounts.Count) { return $false }
    foreach ($entry in $leftCounts.GetEnumerator()) {
        if (-not $rightCounts.ContainsKey($entry.Key) -or $rightCounts[$entry.Key] -ne $entry.Value) { return $false }
    }
    return $true
}

function Assert-ReceiptTestEvidence($Results) {
    foreach ($step in $Results) {
        if ($step.step -in @('tests', 'hir-verifier', 'mir-verifier', 'llvm-verifier', 'dogfood', 'linux-native') -and -not $step.tests) { throw "receipt missing test evidence for '$($step.step)'" }
        if ($null -eq $step.tests) { continue }
        foreach ($test in @($step.tests)) {
            if ($null -eq $test) { throw 'receipt test evidence contains a null entry' }
            if (@($test.reports).Count -eq 0) { throw 'receipt test reports are missing' }
            $paths = @(foreach ($report in $test.reports) {
                $path = Join-Path $script:RepositoryRoot $report.path
                if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $report.sha256) { throw 'receipt TRX report is missing or changed' }
                $path
            })
            $actual = Read-TestEvidence '' $test.filter $paths
            if ($test.coverageFromFullSuite) {
                if (-not $test.filter) { throw 'receipt category coverage requires the selected filter' }
                if ((Get-JsonIdentity @($test.reports)) -ne (Get-JsonIdentity @($actual.reports))) { throw 'receipt test evidence disagrees with TRX' }
                $passed = [string[]]@($actual.reports | ForEach-Object { $_.passedTests })
                $claimed = @($test.passedTests)
                if (@($claimed | Where-Object { $null -eq $_ }).Count -gt 0) { throw 'receipt test evidence contains a null entry' }
                if ($test.executed -ne $claimed.Count -or $test.passed -ne $claimed.Count -or $test.skipped -ne 0) {
                    throw 'receipt category coverage counts disagree with listed tests'
                }
                # Display names are a multiset (xUnit truncates long theory arguments):
                # each claimed occurrence needs its own passing full-suite result.
                $missing = @($claimed | Where-Object { $_ -cnotin $passed })
                if ($missing.Count -gt 0) { throw 'receipt category coverage missing from full-suite TRX' }
                if (-not (Test-CategoryCoverageNames $claimed $passed)) { throw 'receipt category coverage claims duplicate case identities beyond the full-suite TRX' }
                $discovered = $null
                if ($script:HarnessFixture) {
                    if ($null -eq $test.discoveredTests) { throw 'receipt category coverage requires discovered case identities' }
                    $discovered = @($test.discoveredTests)
                }
                else {
                    if (-not (Get-Command Get-ListedTestNames -ErrorAction SilentlyContinue)) {
                        throw 'receipt category coverage requires current filtered discovery'
                    }
                    Assert-ReleaseBuild
                    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
                    $stamp = Read-Json $stampPath
                    if (-not $test.buildOutputIdentity -or $test.buildOutputIdentity -ne $stamp.outputIdentity) {
                        throw 'receipt category coverage build identity is missing or stale'
                    }
                    if (-not $test.toolchainIdentity -or $test.toolchainIdentity -ne $stamp.toolchainIdentity) {
                        throw 'receipt category coverage toolchain identity is missing or stale'
                    }
                    $discovered = @(Get-ListedTestNames $test.filter)
                }
                if (-not (Test-SameNameMultiset $claimed $discovered)) {
                    throw 'receipt category coverage is incomplete for current discovery'
                }
            }
            elseif ($test.executed -ne $actual.executed -or $test.passed -ne $actual.passed -or $test.skipped -ne $actual.skipped -or
                (Get-JsonIdentity @($test.reports)) -ne (Get-JsonIdentity @($actual.reports))) { throw 'receipt test evidence disagrees with TRX' }
            if ($step.step -eq 'linux-native' -and (-not $test.imageIdentity -or -not $test.toolchain -or
                $test.toolchainIdentity -ne (Get-JsonIdentity $test.toolchain))) { throw 'receipt Linux execution identity is missing or inconsistent' }
        }
    }
}

function Assert-ReceiptNumericPolicyEvidence([string] $ProfileName, $Results, [string] $BaseIdentity) {
    $profilesPath = 'development/agent-workflow-profiles.json'
    $profiles = Read-Json (Join-Path $script:RepositoryRoot $profilesPath)
    $profileData = $profiles.profiles.$ProfileName
    if (Invoke-HarnessGit @('ls-tree', '--name-only', $BaseIdentity, '--', $profilesPath)) {
        $baseProfiles = (Invoke-HarnessGit @('show', "${BaseIdentity}:$profilesPath")) | ConvertFrom-Json -Depth 100
        foreach ($baseProfile in $baseProfiles.profiles.PSObject.Properties) {
            if ($baseProfile.Value.numericPolicyMode -eq 'strict' -and
                ($profiles.profiles.($baseProfile.Name).implemented -ne $true -or
                $profiles.profiles.($baseProfile.Name).numericPolicyMode -cne 'strict' -or
                @($profiles.profiles.($baseProfile.Name).rootSteps | Where-Object { $_ -ceq 'numeric-policy' }).Count -ne 1)) {
                throw "published strict numeric policy cannot be downgraded: $($baseProfile.Name)"
            }
        }
    }
    $mode = $profileData.numericPolicyMode
    $steps = @($Results | Where-Object step -EQ 'numeric-policy')
    $evidence = @($Results | ForEach-Object { @($_.numericPolicy) } | Where-Object { $null -ne $_ })
    if ('numeric-policy' -notin @($profileData.rootSteps)) {
        if ($mode -or $steps.Count -or $evidence.Count) { throw 'numeric-policy evidence does not belong to the selected profile' }
        return
    }
    if ($mode -cnotin @('report', 'strict')) { throw 'numeric-policy profile requires report or strict mode' }
    if ($steps.Count -ne 1 -or @($steps[0].numericPolicy).Count -ne 1 -or $evidence.Count -ne 1) { throw 'receipt requires exactly one executed numeric-policy report' }
    $record = $evidence[0]
    $root = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot 'lib'))
    if ($record.mode -cne $mode -or $record.root -cne $root) { throw 'numeric-policy receipt root or mode mismatch' }
    $path = Join-Path $script:RepositoryRoot $record.path
    $arguments = @('numeric-policy', $root, '--out', $path)
    if ($mode -eq 'strict') { $arguments += '--strict' }
    $generation = @($steps[0].commands | Where-Object { $_.arguments[0] -ceq 'numeric-policy' -and $_.arguments[1] -cne 'verify-inputs' })
    if ($generation.Count -ne 1 -or $generation[0].executable -cne 'bukc' -or
        (Get-JsonIdentity @($generation[0].arguments)) -cne (Get-JsonIdentity $arguments)) {
        throw 'numeric-policy receipt requires its exact generation command'
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $record.sha256) { throw 'numeric-policy report is missing or changed' }
    $report = Read-Json $path
    if ($report.schemaVersion -cne 'buk.numeric-policy.v2' -or $report.root -cne $root -or
        $report.strict -isnot [bool] -or $report.strict -ne ($mode -eq 'strict') -or
        $report.inventoryIdentity -cne $record.inventoryIdentity -or
        $report.compliant -isnot [bool] -or $report.compliant -ne $record.compliant -or
        $report.violations -ne $record.violations) { throw 'numeric-policy report disagrees with receipt evidence' }
    if ($mode -eq 'strict' -and (-not $report.compliant -or $report.violations -ne 0 -or
        @($report.unqualifiedSources).Count -ne 0 -or @($report.qualifications | Where-Object { -not $_.passed }).Count -ne 0 -or
        @($report.files | ForEach-Object diagnostics).Count -ne 0)) { throw 'strict numeric policy did not pass' }
    Assert-NumericPolicyInputs $root $path $mode
}

# Content digest of every file below $Root, ignored files included (authority
# grants live in ignored package .buk directories), keyed by relative path;
# reparse points are not followed.
function Get-DirectoryContentDigest([string] $Root) {
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $files = [Collections.Generic.SortedDictionary[string, string]]::new([StringComparer]::Ordinal)
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($rootPath))
    while ($pending.Count -gt 0) {
        foreach ($entry in $pending.Pop().EnumerateFileSystemInfos()) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { $files[[IO.Path]::GetRelativePath($rootPath, $entry.FullName).Replace('\', '/')] = 'link'; continue }
            if ($entry -is [IO.DirectoryInfo]) { $pending.Push($entry) }
            else { $files[[IO.Path]::GetRelativePath($rootPath, $entry.FullName).Replace('\', '/')] = $entry.FullName }
        }
    }
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            $hash.AppendData([Text.Encoding]::UTF8.GetBytes($entry.Key + "`0"))
            if ($entry.Value -ceq 'link') { $hash.AppendData([Text.Encoding]::ASCII.GetBytes("link`0")); continue }
            $bytes = [IO.File]::ReadAllBytes($entry.Value)
            $hash.AppendData([Text.Encoding]::ASCII.GetBytes($bytes.LongLength.ToString([Globalization.CultureInfo]::InvariantCulture) + "`0"))
            $hash.AppendData($bytes)
        }
        return [Convert]::ToHexString($hash.GetHashAndReset()).ToLowerInvariant()
    }
    finally { $hash.Dispose() }
}

# Facts a numeric-policy input verification depends on, or $null when a result
# must not be reused: no current verified Release build, a missing report, or a
# manifest path dependency outside the audited root (its inputs are not hashed).
# True when every manifest `path = "..."` below $Root resolves inside it, so
# the root's content digest covers every package source and manifest input.
function Test-NumericPolicyRootClosed([string] $Root) {
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    foreach ($manifest in Get-ChildItem -LiteralPath $rootPath -Filter 'buk.toml' -File -Recurse) {
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($manifest.FullName), '\bpath\s*=\s*"(?<path>[^"]*)"')) {
            $target = [IO.Path]::GetFullPath((Join-Path $manifest.DirectoryName $match.Groups['path'].Value))
            if (-not $target.StartsWith($rootPath + [IO.Path]::DirectorySeparatorChar, $comparison)) { return $false }
        }
    }
    return $true
}

function Get-NumericPolicyVerificationFacts([string] $Root, [string] $ReportPath, [string] $Mode) {
    $stampPath = Join-Path $script:RepositoryRoot '.buk/build/release.json'
    if (-not (Test-Path -LiteralPath $stampPath -PathType Leaf) -or -not (Test-Path -LiteralPath $ReportPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $Root -PathType Container) -or -not (Test-NumericPolicyRootClosed $Root) -or
        -not (Test-CurrentReleaseBuild)) { return $null }
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $stamp = Read-Json $stampPath
    return [ordered]@{
        schemaVersion = 'buk.numeric-policy-verification.v1'; root = $rootPath; mode = $Mode
        report = (Get-FileHash -LiteralPath $ReportPath -Algorithm SHA256).Hash.ToLowerInvariant()
        content = Get-DirectoryContentDigest $rootPath
        buildOutputIdentity = $stamp.outputIdentity; toolchainIdentity = $stamp.toolchainIdentity
    }
}

# Records a verified (report, audited content, compiler build, toolchain) key.
# Only records when the audited content still equals $ContentBefore, the state
# the preceding bukc run verified.
function Register-NumericPolicyVerification([string] $Root, [string] $ReportPath, [string] $Mode, [string] $ContentBefore,
    [scriptblock] $Observe = { param($observedRoot, $observedReport, $observedMode) Get-NumericPolicyVerificationFacts $observedRoot $observedReport $observedMode }) {
    if (-not $ContentBefore) { return }
    $facts = & $Observe $Root $ReportPath $Mode
    if ($null -eq $facts -or $facts.content -ne $ContentBefore) { return }
    $key = Get-JsonIdentity $facts
    Write-HarnessJson (Join-Path $script:RepositoryRoot ".buk/numeric-policy/verified/$key.json") ([ordered]@{ key = $key; facts = $facts; verifiedUtc = [DateTimeOffset]::UtcNow.ToString('O') })
}

# Input verification for a numeric-policy report. Generation already verifies
# its inputs before writing; receipt issuance and publication preflight/post-hook
# checks reuse that verification only for an identical key (report bytes, every
# file under the audited root, compiler build output and toolchain). Any change,
# or an unkeyable state, runs bukc verify-inputs against the current build.
function Assert-NumericPolicyInputs([string] $Root, [string] $ReportPath, [string] $Mode,
    [scriptblock] $Observe = { param($observedRoot, $observedReport, $observedMode) Get-NumericPolicyVerificationFacts $observedRoot $observedReport $observedMode },
    [scriptblock] $Verify = { param($verifiedRoot, $verifiedReport) Invoke-BukCompiler @('numeric-policy', 'verify-inputs', $verifiedRoot, $verifiedReport) -RequireCurrentBuild }) {
    $facts = & $Observe $Root $ReportPath $Mode
    if ($null -ne $facts) {
        $key = Get-JsonIdentity $facts
        if (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot ".buk/numeric-policy/verified/$key.json") -PathType Leaf) {
            Add-HarnessCommand 'harness' @('numeric-policy-verify-inputs', 'reuse', $key)
            $script:HarnessCommands[$script:HarnessCommands.Count - 1]['reason'] = 'reuse: identical report, audited content, compiler build and toolchain were verified'
            Write-Host "NUMERIC-POLICY inputs reuse verified key $key"
            return
        }
    }
    & $Verify $Root $ReportPath
    if ($null -ne $facts) { Register-NumericPolicyVerification $Root $ReportPath $Mode $facts.content $Observe }
}

function Get-RequiredReviewStandards([string[]] $Paths) {
    'development/buk-code-standards.md'
    'development/buk-stdlib-code-standards.md'
    if (@($Paths | Where-Object { $_ -match '\.(fs|fsi|fsx|fsproj)$|fsharp-code-standards' }).Count -gt 0) {
        'development/fsharp-code-standards.md'
    }
}

function Assert-ReviewStandards($Entries, [string[]] $Required) {
    if ($null -eq $Entries -or $Required.Count -eq 0 -or @($Entries).Count -ne $Required.Count) {
        throw 'publication evidence must acknowledge all required code standards'
    }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $Entries) {
        if ($null -eq $entry -or $entry.path -isnot [string] -or $entry.path -cnotin $Required -or -not $seen.Add($entry.path)) {
            throw 'review standards contain duplicate or noncanonical paths'
        }
        if ($entry.applied -isnot [bool] -or -not $entry.applied -or $entry.sha256 -isnot [string] -or $entry.sha256 -cnotmatch '^[a-f0-9]{64}$') {
            throw 'review standards require applied=true and an exact SHA256'
        }
        $standardPath = Join-Path $script:RepositoryRoot $entry.path
        if (-not (Test-Path -LiteralPath $standardPath -PathType Leaf) -or
            (Get-FileHash -LiteralPath $standardPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $entry.sha256) {
            throw "review standard is missing or changed: $($entry.path)"
        }
    }
}

# Complete changed-path inventory of a candidate (base commit to prospective tree).
function Get-ReviewChangedPaths($Identity) {
    return @((Invoke-HarnessGit @('diff', '--name-only', '--no-renames', '-z', $Identity.baseIdentity, $Identity.treeIdentity)).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
}

function Assert-ReviewPaths($Review, [string[]] $Changed) {
    if ($null -eq $Review.paths -or @($Changed).Count -eq 0 -or
        @((Compare-Object -CaseSensitive -ReferenceObject @($Changed) -DifferenceObject @($Review.paths))).Count -gt 0) {
        throw 'review paths must name the complete changed tree, including pre-existing changes and deletions'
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

function Assert-CollectiveReviewLenses($Review, [string[]] $Required) {
    $lenses = @($Review.reviews.lenses | ForEach-Object { $_ })
    foreach ($lens in $Required) { if ($lens -notin $lenses) { throw "review missing required lens '$lens'" } }
}

# Per-report obligations shared by strict and tiered review: cleared verdict,
# the three individual lenses, exact standard acknowledgements and a nonempty
# report whose hash is bound into the evidence.
function Read-ReviewReports($Review, [string[]] $Standards) {
    return @(
        foreach ($entry in $Review.reviews) {
            if (-not $entry.reviewer -or $entry.verdict -ne 'clear' -or -not $entry.report) { throw 'review report is not cleared' }
            # These obligations apply to every independent surface, not collective coverage.
            foreach ($lens in @('spec-alignment', 'strategic-maintainability', 'test-adequacy')) {
                if ($lens -cnotin @($entry.lenses)) { throw "each review must include required lens '$lens'" }
            }
            Assert-ReviewStandards $entry.standards $Standards
            $reportPath = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $entry.report))
            if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf) -or (Get-Item -LiteralPath $reportPath).Length -eq 0) { throw 'review report is missing or empty' }
            [ordered]@{ reviewer = $entry.reviewer; lenses = $entry.lenses; report = $entry.report; sha256 = (Get-FileHash -LiteralPath $reportPath -Algorithm SHA256).Hash.ToLowerInvariant(); standards = @($entry.standards) }
        }
    )
}

function Read-ReviewEvidence([string] $Path, [string] $SelectedProfile, $Identity) {
    if (-not $Path) { throw 'S3 requires -ReviewReport <settled review JSON>; obtain identity with the identity command' }
    $review = Read-Json $Path
    if ($review.schemaVersion -ne 'buk.review.v1' -or $review.profile -ne $SelectedProfile) { throw 'review schema/profile mismatch' }
    Assert-SameIdentity $Identity $review
    if (-not $review.goal -or @($review.reviews).Count -lt 3) { throw 'review requires a goal and at least three independent subagent reports' }
    $reviewers = @($review.reviews.reviewer | Sort-Object -Unique)
    if ($reviewers.Count -lt 3) { throw 'review requires three distinct reviewer identities' }
    $changed = @(Get-ReviewChangedPaths $Identity)
    Assert-ReviewPaths $review $changed
    $required = Get-RequiredReviewLenses $changed
    Assert-CollectiveReviewLenses $review $required
    if ($null -eq $review.unresolvedConfirmedFindings -or @($review.unresolvedConfirmedFindings).Count -ne 0) { throw 'review has unresolved confirmed findings or omits their disposition' }
    $standards = @(Get-RequiredReviewStandards $changed)
    $reports = @(Read-ReviewReports $review $standards)
    return [ordered]@{ mode = 'strict'; goal = $review.goal; attestation = [IO.Path]::GetFullPath($Path); sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant(); reports = $reports; requiredLenses = $required; requiredStandards = $standards }
}

$script:ReviewTierRank = @{ A = 1; B = 2; C = 3 }
$script:ReviewTierReviewers = @{ A = 1; B = 1; C = 3 }

# Risk tier of a changed-path set. C (three reviewers) is any language/Std design,
# projection/import, codegen/backend, borrow/relation/async/admission MIR, system
# Std package, primitive inventory, review-policy harness or profile change
# (case-insensitive, so spelling cannot lower the tier). A (one reviewer) needs
# every path to be documentation, tests, roadmap, the status ledgers or local
# agent configuration (case-sensitive). Everything else is B (one reviewer plus
# a mid-slice adversarial pre-review).
function Get-ReviewTier([string[]] $ChangedPaths) {
    $critical = '^language/|^std/|^src/Buk\.Semantics/Projection/|^src/Buk\.Semantics/Imports/|^src/Buk\.Codegen/|^src/Buk\.Backend\.Llvm/|^src/Buk\.Mir/(MirBorrow|Relations|MirRelationInference|MirAsync|MirAdmission)|^lib/Std\.Sys\.|^status/compiler-primitives\.json$|^tools/harness-state\.ps1$|^development/agent-workflow-profiles\.json$'
    if (@($ChangedPaths | Where-Object { $_ -match $critical }).Count -gt 0) { return 'C' }
    $low = '^tests/|^roadmap/|^status/(project-state|language-capabilities|stdlib-capabilities|compiler-architecture)\.json$|^\.claude/|^CONTEXT\.md$'
    foreach ($path in $ChangedPaths) {
        $documentation = $path -cmatch '\.md$' -and $path -notmatch '^(language|std)/'
        if (-not $documentation -and $path -cnotmatch $low) { return 'B' }
    }
    return 'A'
}

# Optional (A/C) or required (B) mid-slice adversarial pre-review record.
function Read-PreReview($PreReview) {
    if ($null -eq $PreReview -or $PreReview.reviewer -isnot [string] -or -not $PreReview.reviewer -or
        $PreReview.report -isnot [string] -or -not $PreReview.report) {
        throw 'tier B review requires preReview { reviewer, report } naming a nonempty pre-review report'
    }
    $reportPath = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $PreReview.report))
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf) -or (Get-Item -LiteralPath $reportPath).Length -eq 0) {
        throw 'tier B review requires preReview { reviewer, report } naming a nonempty pre-review report'
    }
    return [ordered]@{ reviewer = $PreReview.reviewer; report = $PreReview.report; sha256 = (Get-FileHash -LiteralPath $reportPath -Algorithm SHA256).Hash.ToLowerInvariant() }
}

# Tiered policy: strict identity/path/lens/standard/finding rules with a
# reviewer count set by the declared tier, which may exceed but never undercut
# Get-ReviewTier of the complete changed tree.
function Read-TieredReviewEvidence([string] $Path, [string] $SelectedProfile, $Identity) {
    if (-not $Path) { throw 'S3 requires -ReviewReport <settled tiered review JSON>; obtain identity with the identity command' }
    $review = Read-Json $Path
    if ($review.schemaVersion -ne 'buk.review.v1' -or $review.profile -ne $SelectedProfile -or
        ('reviewMode' -in $review.PSObject.Properties.Name -and $review.reviewMode -cne 'tiered')) { throw 'tiered review schema/profile/mode mismatch' }
    Assert-SameIdentity $Identity $review
    if (-not $review.goal) { throw 'tiered review requires a goal' }
    $changed = @(Get-ReviewChangedPaths $Identity)
    Assert-ReviewPaths $review $changed
    $computed = Get-ReviewTier $changed
    $tier = $review.tier
    if ($tier -isnot [string] -or $tier -cnotin @('A', 'B', 'C')) { throw "tiered review requires tier 'A', 'B' or 'C'" }
    if ($script:ReviewTierRank[$tier] -lt $script:ReviewTierRank[$computed]) { throw "review tier '$tier' is below the computed tier '$computed' of the changed paths" }
    $minimum = $script:ReviewTierReviewers[$tier]
    if (@($review.reviews).Count -lt $minimum -or @($review.reviews.reviewer | Sort-Object -Unique).Count -lt $minimum) {
        throw "tier $tier review requires at least $minimum distinct independent reviewer reports"
    }
    $preReview = if ($tier -ceq 'B' -or $null -ne $review.preReview) { Read-PreReview $review.preReview } else { $null }
    $required = Get-RequiredReviewLenses $changed
    Assert-CollectiveReviewLenses $review $required
    if ($null -eq $review.unresolvedConfirmedFindings -or @($review.unresolvedConfirmedFindings).Count -ne 0) { throw 'review has unresolved confirmed findings or omits their disposition' }
    $standards = @(Get-RequiredReviewStandards $changed)
    $reports = @(Read-ReviewReports $review $standards)
    return [ordered]@{
        mode = 'tiered'; tier = $tier; computedTier = $computed; goal = $review.goal; attestation = [IO.Path]::GetFullPath($Path)
        sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
        reports = $reports; preReview = $preReview; requiredLenses = $required; requiredStandards = $standards
    }
}

function Get-ReviewPolicyMode($Profiles) {
    $mode = $Profiles.reviewPolicy.mode
    if ($mode -cnotin @('strict', 'tiered', 'deferred-combined')) { throw "unsupported review policy mode '$mode'" }
    return $mode
}

function Assert-ReviewPolicyMode($Evidence, $Profiles) {
    $mode = Get-ReviewPolicyMode $Profiles
    if ($Evidence.mode -cne $mode) { throw "receipt review mode '$($Evidence.mode)' does not match configured policy '$mode'" }
}

function Read-DeferredReviewEvidence([string] $Path, [string] $SelectedProfile, $Identity) {
    if (-not $Path) { throw 'S3 requires -ReviewReport <publication attestation JSON>; obtain identity with the identity command' }
    $review = Read-Json $Path
    if ($review.schemaVersion -ne 'buk.review.v1' -or $review.profile -ne $SelectedProfile -or $review.reviewMode -cne 'deferred-combined') {
        throw 'deferred publication attestation schema/profile/mode mismatch'
    }
    Assert-SameIdentity $Identity $review
    if (-not $review.goal) { throw 'deferred publication attestation requires a goal' }
    $changed = @(Get-ReviewChangedPaths $Identity)
    Assert-ReviewPaths $review $changed
    if ($null -eq $review.unresolvedConfirmedFindings -or @($review.unresolvedConfirmedFindings).Count -ne 0) {
        throw 'publication attestation has unresolved confirmed findings or omits their disposition'
    }
    $standards = @(Get-RequiredReviewStandards $changed)
    Assert-ReviewStandards $review.authorStandards $standards
    return [ordered]@{
        mode = 'deferred-combined'; goal = $review.goal; attestation = [IO.Path]::GetFullPath($Path)
        sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
        reports = @(); standards = @($review.authorStandards); requiredLenses = @(); requiredStandards = $standards
    }
}

function Read-PublicationEvidence([string] $Path, [string] $SelectedProfile, $Identity) {
    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    $mode = Get-ReviewPolicyMode $profiles
    $evidence = switch ($mode) {
        'strict' { Read-ReviewEvidence $Path $SelectedProfile $Identity }
        'tiered' { Read-TieredReviewEvidence $Path $SelectedProfile $Identity }
        default { Read-DeferredReviewEvidence $Path $SelectedProfile $Identity }
    }
    Assert-ReviewPolicyMode $evidence $profiles
    return $evidence
}

function Get-TruthClaims($Identity) {
    foreach ($path in @('status/language-capabilities.json', 'status/stdlib-capabilities.json', 'status/project-state.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $path))) { continue }
        $current = Read-Json (Join-Path $script:RepositoryRoot $path)
        $previous = $null
        try { $previous = Invoke-HarnessGit @('show', "$($Identity.baseIdentity):$path") | ConvertFrom-Json -Depth 100 } catch { }
        if ($path -like '*project-state*') {
            $rows = @($current.features.PSObject.Properties | ForEach-Object { [pscustomobject]@{ id = $_.Name; state = $_.Value; evidence = @() } })
            $oldRows = @($previous.features.PSObject.Properties | ForEach-Object { [pscustomobject]@{ id = $_.Name; state = $_.Value; evidence = @() } })
        } else { $rows = @($current.capabilities); $oldRows = @($previous.capabilities) }
        foreach ($row in $rows) {
            $old = $oldRows | Where-Object id -CEQ $row.id | Select-Object -First 1
            if ($row.state -in @('implemented', 'validated') -and $row.state -ne $old.state) {
                [ordered]@{ path = $path; id = $row.id; claim = "state:$($row.state)" }
            }
            foreach ($evidence in @($row.evidence)) {
                if ($null -ne $evidence -and $evidence -cnotin @($old.evidence)) { [ordered]@{ path = $path; id = $row.id; claim = "evidence:$evidence" } }
            }
        }
    }
}

function Assert-TruthEvidence($Identity, $Review, $Results) {
    $claims = @(Get-TruthClaims $Identity)
    if ($claims.Count -eq 0) { return }
    $attestation = Read-Json $Review.attestation
    $passed = @($Results | ForEach-Object tests | ForEach-Object reports | ForEach-Object passedTests)
    foreach ($claim in $claims) {
        $mapping = @($attestation.evidenceClaims | Where-Object { $_.path -ceq $claim.path -and $_.id -ceq $claim.id -and $_.claim -ceq $claim.claim })
        if ($mapping.Count -ne 1 -or -not $mapping[0].tests -or @($mapping[0].tests | Where-Object { $_ -cnotin $passed }).Count -gt 0) {
            throw "truth claim requires exact passing S3 test names: $($claim.path) $($claim.id) $($claim.claim)"
        }
    }
}

function Assert-ReviewFiles($Evidence) {
    if ((Get-FileHash -LiteralPath $Evidence.attestation -Algorithm SHA256).Hash.ToLowerInvariant() -ne $Evidence.sha256) { throw 'review attestation changed' }
    if ($Evidence.mode -eq 'deferred-combined') {
        Assert-ReviewStandards $Evidence.standards $Evidence.requiredStandards
        return
    }
    foreach ($report in $Evidence.reports) {
        Assert-ReviewStandards $report.standards $Evidence.requiredStandards
        $path = Join-Path $script:RepositoryRoot $report.report
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $report.sha256) { throw 'review report changed' }
    }
    if ($Evidence.mode -eq 'tiered' -and $null -ne $Evidence.preReview) {
        $path = Join-Path $script:RepositoryRoot $Evidence.preReview.report
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $Evidence.preReview.sha256) { throw 'review pre-review report changed' }
    }
}

function Assert-NoUnfinishedGitOperation {
    foreach ($state in @('MERGE_HEAD', 'CHERRY_PICK_HEAD', 'REVERT_HEAD', 'rebase-merge', 'rebase-apply', 'sequencer')) {
        $path = (Invoke-HarnessGit @('rev-parse', '--path-format=absolute', '--git-path', $state)).Trim()
        if (Test-Path -LiteralPath $path) { throw "unfinished Git operation: $state" }
    }
}

# Aliases and multiple destinations must be reconciled explicitly rather than
# assuming they identify one repository.
function Assert-SingleOriginDestination([string] $Message) {
    $fetchUrls = @((Invoke-HarnessGit @('remote', 'get-url', '--all', 'origin')).Trim().Split("`n"))
    $pushUrls = @((Invoke-HarnessGit @('remote', 'get-url', '--push', '--all', 'origin')).Trim().Split("`n"))
    if ($fetchUrls.Count -ne 1 -or $pushUrls.Count -ne 1 -or $fetchUrls[0] -cne $pushUrls[0]) { throw $Message }
}

function Test-CleanWorktree {
    return -not (Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all'))
}

function Get-CurrentBranch {
    return (Invoke-HarnessGit @('branch', '--show-current')).Trim()
}

function Test-GitReference([string] $Reference) {
    try { $null = Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', $Reference); return $true } catch { return $false }
}

# The branch flow trusts only refs/remotes/origin/main. Fetching refreshes it
# (remote-tracking refs mirror the remote, hence '+'); reading never fetches.
function Update-OriginMain {
    $null = Invoke-HarnessGit @('fetch', '--no-tags', 'origin', '+refs/heads/main:refs/remotes/origin/main')
    return (Invoke-HarnessGit @('rev-parse', '--verify', 'refs/remotes/origin/main^{commit}')).Trim()
}

function Get-OriginMainTip {
    try { return (Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', 'refs/remotes/origin/main^{commit}')).Trim() } catch { return $null }
}

# Slice-branch candidate context: HEAD is a named branch other than main
# (compared case-insensitively) and the worktree is clean. The committed slice is
# then the candidate: base = merge-base(HEAD, origin/main). $null means the
# worktree candidate (local main, detached HEAD or uncommitted work).
function Get-SliceBranchContext([switch] $Fetch) {
    $branch = Get-CurrentBranch
    if (-not $branch -or $branch -ieq 'main' -or -not (Test-CleanWorktree)) { return $null }
    $remote = if ($Fetch) { Update-OriginMain } else { Get-OriginMainTip }
    if (-not $remote) { throw 'slice-branch identity requires refs/remotes/origin/main; run identity or validate (they fetch it) or git fetch origin main' }
    return [ordered]@{ branch = $branch; remoteMain = $remote; base = (Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim() }
}

# Candidate identity for identity/validate/land. Worktree candidates keep
# Get-HarnessIdentity exactly (base = HEAD, prospective tree). A clean slice
# branch uses base = merge-base(HEAD, origin/main) and tree = HEAD^{tree}, so the
# reviewed paths are the whole branch diff. sync/publish keep Get-HarnessIdentity.
function Get-CandidateIdentity([switch] $Fetch) {
    $slice = Get-SliceBranchContext -Fetch:$Fetch
    if ($null -eq $slice) { return Get-HarnessIdentity }
    $tree = Get-ProspectiveTree
    if ($tree -ne (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()) { throw 'clean slice branch prospective tree differs from HEAD^{tree}' }
    return [ordered]@{ baseIdentity = $slice.base; trackedContentDigest = Get-TrackedContentDigest; treeIdentity = $tree }
}

function Invoke-ReviewedSync([string] $ReviewPath) {
    $identity = Get-HarnessIdentity
    $dirty = [bool](Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all'))
    $review = $null
    if ($dirty) {
        if (-not $ReviewPath) { throw 'sync requires -ReviewReport <settled review JSON> for the local candidate' }
        $review = Read-PublicationEvidence $ReviewPath 'foundation' $identity
    }
    if ((Get-CurrentBranch) -cne 'main') { throw 'sync requires local main' }
    Assert-NoUnfinishedGitOperation
    Assert-SingleOriginDestination 'sync requires one identical origin fetch/push destination'
    $null = Invoke-HarnessGit @('fetch', 'origin', 'refs/heads/main')
    $remote = (Invoke-HarnessGit @('rev-parse', 'FETCH_HEAD')).Trim()
    if ((Invoke-HarnessGit @('merge-base', $identity.baseIdentity, $remote)).Trim() -ne $identity.baseIdentity) { throw 'sync requires fast-forward ancestry; preserve divergent work for explicit reconciliation' }
    Assert-SameIdentity $identity (Get-HarnessIdentity)
    if ($dirty) { Assert-ReviewFiles $review }
    elseif (Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all')) { throw 'clean sync checkout changed during fetch' }
    if ($remote -eq $identity.baseIdentity) { Write-Host "CURRENT $remote"; return }
    $null = Invoke-HarnessGit @('merge', '--ff-only', '--no-autostash', '--no-overwrite-ignore', $remote)
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $remote) { throw 'sync did not reach fetched main' }
    Write-Host "SYNCED $remote; prior review and validation identities are stale"
}

# Receipt verification shared by publish and land, so both routes admit exactly
# the same evidence: the exact successful profile steps, unchanged profile and
# toolchain, intact TRX and numeric-policy evidence, the configured review
# policy with unchanged attestation/report/standard files re-admitted against
# the receipt identity, and executed evidence for every new truth claim.
function Assert-PublishableReceipt($Receipt) {
    if ($Receipt.schemaVersion -ne 'buk.validation-receipt.v2' -or $Receipt.result -ne 'passed') { throw 'publication requires a successful reviewed v2 receipt' }
    $profiles = Read-Json (Join-Path $script:RepositoryRoot 'development/agent-workflow-profiles.json')
    $selectedProfile = $profiles.profiles.($Receipt.profile)
    if (-not $selectedProfile -or $selectedProfile.implemented -ne $true -or
        (Get-JsonIdentity @($Receipt.executedStepIds)) -ne (Get-JsonIdentity @($selectedProfile.rootSteps)) -or
        @($Receipt.results).Count -ne @($selectedProfile.rootSteps).Count -or
        @($Receipt.results | Where-Object result -NE 'passed').Count -gt 0 -or
        (Get-JsonIdentity @($Receipt.results.step)) -ne (Get-JsonIdentity @($selectedProfile.rootSteps))) { throw 'receipt does not contain the exact successful profile steps' }
    if ($Receipt.profileIdentity -ne (Get-JsonIdentity $profiles.profiles.($Receipt.profile))) { throw 'receipt profile changed' }
    if ($Receipt.toolchainIdentity -ne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'receipt toolchain changed' }
    Assert-ReceiptTestEvidence $Receipt.results
    Assert-ReceiptNumericPolicyEvidence $Receipt.profile $Receipt.results $Receipt.baseIdentity
    Assert-ReviewPolicyMode $Receipt.review $profiles
    Assert-ReviewFiles $Receipt.review
    $null = Read-PublicationEvidence $Receipt.review.attestation $Receipt.profile $Receipt
    Assert-TruthEvidence $Receipt $Receipt.review $Receipt.results
}

function Invoke-ReviewedPublish([string] $ReceiptPath, [string] $CommitMessage) {
    if (-not $ReceiptPath -or -not $CommitMessage) { throw 'publish requires -Receipt <S3 JSON> -Message <commit message>' }
    $receipt = Read-Json $ReceiptPath
    Assert-PublishableReceipt $receipt
    if ((Get-CurrentBranch) -cne 'main') { throw 'publication requires local main' }
    Assert-NoUnfinishedGitOperation
    $current = Get-HarnessIdentity
    if ($current.trackedContentDigest -ne $receipt.trackedContentDigest -or $current.treeIdentity -ne $receipt.treeIdentity) { throw 'publication content differs from reviewed receipt' }
    $head = $current.baseIdentity
    $isRetry = $head -ne $receipt.baseIdentity
    if ($isRetry) {
        $parent = (Invoke-HarnessGit @('rev-parse', 'HEAD^')).Trim()
        $tree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
        if ($parent -ne $receipt.baseIdentity -or $tree -ne $receipt.treeIdentity) { throw 'HEAD is neither receipt base nor its exact publication commit' }
    }
    Assert-SingleOriginDestination 'publication requires one identical origin fetch/push destination; reconcile distinct URLs explicitly before publication'
    $null = Invoke-HarnessGit @('fetch', 'origin', 'refs/heads/main')
    $remote = (Invoke-HarnessGit @('rev-parse', 'FETCH_HEAD')).Trim()
    if ($remote -eq $head -and $isRetry) { Write-Host "PUBLISHED $head (already remote)"; return }
    if ($remote -ne $receipt.baseIdentity) { throw 'origin/main advanced; reconcile without force, then review and validate the changed result' }
    if (-not $isRetry) {
        $null = Invoke-HarnessGit @('add', '--all', '--', '.')
        if ((Invoke-HarnessGit @('write-tree')).Trim() -ne $receipt.treeIdentity) { throw 'staged tree differs from reviewed tree' }
        $null = Invoke-HarnessGit @('commit', '-m', $CommitMessage)
        $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    }
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -ne $receipt.treeIdentity -or
        (Invoke-HarnessGit @('rev-parse', 'HEAD^')).Trim() -ne $receipt.baseIdentity) { throw 'commit hook changed the reviewed publication tree/base' }
    if ((Get-TrackedContentDigest) -ne $receipt.trackedContentDigest -or (Get-ProspectiveTree) -ne $receipt.treeIdentity) { throw 'worktree changed before push; preserve the local commit and reconcile' }
    Assert-ReceiptNumericPolicyEvidence $receipt.profile $receipt.results $receipt.baseIdentity
    try {
        $null = Invoke-HarnessGit @('push', 'origin', "${head}:refs/heads/main")
        $remoteTip = (Invoke-HarnessGit @('ls-remote', '--exit-code', 'origin', 'refs/heads/main')).Split("`t")[0].Trim()
        if ($remoteTip -ne $head) { throw 'remote tip does not equal publication commit' }
    }
    catch { throw "local reviewed commit $head is preserved; publication is unconfirmed. Retry publish with the same receipt after resolving the transport/remote condition. $($_.Exception.Message)" }
    Write-Host "PUBLISHED $head"
}

# Validated slice-branch landing: a validated fast-forward of origin/main to the
# committed slice is publication. It requires a clean named non-main branch whose
# merge-base with freshly fetched origin/main is the receipt base and equals
# origin/main, HEAD^{tree} equal to the receipt tree, the receipt digest, and the
# same receipt checks as publish. It pushes the branch ref (so a pull request for
# it is marked merged) and then HEAD to main, never forcing either, and confirms
# the remote tip. A retry after an unconfirmed push reports the existing landing.
function Invoke-SliceLand([string] $ReceiptPath) {
    if (-not $ReceiptPath) { throw 'land requires -Receipt <S3 JSON>' }
    $receipt = Read-Json $ReceiptPath
    $branch = Get-CurrentBranch
    if (-not $branch) { throw 'land requires a named slice branch; detached HEAD cannot be landed' }
    if ($branch -ieq 'main') { throw 'land requires a slice branch, not main; publish local main candidates with publish' }
    Assert-NoUnfinishedGitOperation
    if (-not (Test-CleanWorktree)) { throw 'land requires a clean worktree; commit the complete reviewed slice first' }
    Assert-SingleOriginDestination 'land requires one identical origin fetch/push destination; reconcile distinct URLs explicitly before landing'
    $remote = Update-OriginMain
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $headTree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
    if ($remote -eq $head) {
        if ($headTree -ne $receipt.treeIdentity -or (Get-TrackedContentDigest) -ne $receipt.trackedContentDigest -or
            -not (Test-GitReference "$($receipt.baseIdentity)^{commit}") -or
            (Invoke-HarnessGit @('merge-base', 'HEAD', $receipt.baseIdentity)).Trim() -ne $receipt.baseIdentity) {
            throw 'origin/main already equals HEAD, but HEAD is not the reviewed receipt candidate'
        }
        Write-Host "LANDED $head (already remote)"
        return
    }
    if ($receipt.baseIdentity -ne $remote) {
        throw "origin/main advanced to $remote since receipt base $($receipt.baseIdentity); rebase the slice onto origin/main, repeat the tier-appropriate review for the rebased candidate, revalidate, then land the new receipt (never force)"
    }
    if ((Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim() -ne $remote) { throw 'land requires HEAD to descend from origin/main (fast-forward only)' }
    if ($headTree -ne $receipt.treeIdentity) { throw 'landing tree differs from the reviewed receipt tree' }
    if ((Get-TrackedContentDigest) -ne $receipt.trackedContentDigest) { throw 'landing content differs from the reviewed receipt' }
    Assert-PublishableReceipt $receipt
    # Receipt verification can execute the compiler; the candidate must be unchanged.
    Assert-SameIdentity $receipt (Get-CandidateIdentity)
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $head) { throw 'HEAD moved during landing verification' }
    try { $null = Invoke-HarnessGit @('push', 'origin', "${head}:refs/heads/$branch") }
    catch { throw "the slice branch push was rejected, so main was not updated. If the branch was rebased, update it explicitly (git push --force-with-lease origin HEAD:refs/heads/$branch) and retry land. $($_.Exception.Message)" }
    try {
        $null = Invoke-HarnessGit @('push', 'origin', "${head}:refs/heads/main")
        $remoteTip = (Invoke-HarnessGit @('ls-remote', '--exit-code', 'origin', 'refs/heads/main')).Split("`t")[0].Trim()
        if ($remoteTip -ne $head) { throw 'remote tip does not equal the landed commit' }
    }
    catch { throw "landing of $head is unconfirmed. Retry land with the same receipt after resolving the transport/remote condition. $($_.Exception.Message)" }
    Write-Host "LANDED $head on origin/main from $branch; update local main with sync from the main checkout"
}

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
    Assert-SingleOriginDestination 'slice-start requires one identical origin fetch/push destination'
    $base = Update-OriginMain
    New-Item -ItemType Directory -Force -Path $WorktreeParent | Out-Null
    $null = Invoke-HarnessGit @('worktree', 'add', '--no-track', '-b', $branch, $directory, $base)
    $record = [ordered]@{
        schemaVersion = 'buk.slice.v1'; id = $Id; branch = $branch; base = $base
        createdUtc = [DateTimeOffset]::UtcNow.ToString('O'); spec = "roadmap/slices/$Id.md"
    }
    Write-HarnessJson (Join-Path $directory '.buk/slice.json') $record
    Write-Host "SLICE $Id started: $directory on $branch at origin/main $base"
    if (-not (Test-Path -LiteralPath (Join-Path $directory $record.spec))) { Write-Host "  note: spec $($record.spec) is not on origin/main yet" }
    Write-Host '  next:'
    Write-Host "    cd `"$directory`""
    Write-Host '    pwsh ./tools/buk.ps1 context'
    Write-Host '    (implement; commit on the slice branch; test -Affected; build)'
    Write-Host '    pwsh ./tools/buk.ps1 slice-pr'
    Write-Host '    pwsh ./tools/buk.ps1 identity   # freeze, then tiered review'
    Write-Host "    pwsh ./tools/buk.ps1 validate -Profile <profile> -ReviewReport .buk/reviews/$lower/review.json"
    Write-Host '    pwsh ./tools/buk.ps1 land -Receipt <receipt printed by validate>'
    return $record
}

# Changed paths of the current work against merge-base(HEAD, origin/main),
# including uncommitted, staged, untracked (unignored) and deleted paths.
function Get-BranchChangedPaths {
    $remote = Get-OriginMainTip
    if (-not $remote) { throw 'changed-path analysis requires refs/remotes/origin/main; run git fetch origin main (or context -Fetch)' }
    $base = (Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim()
    $tree = Get-ProspectiveTree
    $paths = @((Invoke-HarnessGit @('diff', '--name-only', '--no-renames', '-z', $base, $tree)).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
    return [ordered]@{ remoteMain = $remote; base = $base; tree = $tree; paths = $paths }
}

# Slice identity for PR/context: .buk/slice.json when it names this branch,
# otherwise the suffix of a slice/<id> branch; $null for other branches.
function Get-ActiveSlice([string] $Branch = (Get-CurrentBranch)) {
    $recordPath = Join-Path $script:RepositoryRoot '.buk/slice.json'
    if (Test-Path -LiteralPath $recordPath -PathType Leaf) {
        $record = Read-Json $recordPath
        if ($record.schemaVersion -ceq 'buk.slice.v1' -and $record.branch -ceq $Branch) { return $record }
    }
    if ($Branch -cmatch '^slice/(?<id>.+)$') {
        return [pscustomobject]@{ schemaVersion = 'buk.slice.v1'; id = $Matches.id; branch = $Branch; base = $null; createdUtc = $null; spec = "roadmap/slices/$($Matches.id).md" }
    }
    return $null
}

function Get-FirstMarkdownHeading([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    # ReadAllLines closes the file; an abandoned ReadLines enumerator keeps it open.
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        if ($line -match '^ {0,3}#{1,6}[ \t]+(?<text>.+?)[ \t#]*$') { return $Matches.text.Trim() }
    }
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
    $reviewers = switch ($tier) { 'A' { 'one independent reviewer' } 'B' { 'one independent reviewer plus the mid-slice adversarial pre-review' } default { 'three independent reviewers on distinct surfaces' } }
    $body = @(
        "Slice: $id",
        "Spec: $(if ($spec) { $spec } else { '(none recorded)' })",
        "Review tier: $tier ($reviewers; computed from $($changes.paths.Count) changed paths vs merge-base $($changes.base))",
        '',
        'Landing checklist (validated land of this branch is publication):',
        '- [ ] Spec acceptance implemented; canonical owners and status ledgers updated',
        '- [ ] test -Affected and focused tests pass',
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
        Write-Host "DRY-RUN body ($($plan.bodyPath)):"
        Write-Host $plan.body
        return $plan
    }
    Assert-SingleOriginDestination 'slice-pr requires one identical origin fetch/push destination'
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


function Assert-HarnessRejects([string] $Name, [string] $Expected, [scriptblock] $Action) {
    $reason = $null
    try { & $Action | Out-Null } catch { $reason = $_.Exception.Message }
    if (-not $reason -or $reason -notlike "*$Expected*") { throw "harness case '$Name' expected '$Expected', got '$reason'" }
}

# Numeric-policy verification reuse: the audited-content digest covers ignored
# authority files and paths, a root with an escaping path dependency is not
# keyable, and a verification is reused only for an identical key that was
# unchanged across a successful verification.
function Test-NumericPolicyReuse {
    $parent = Get-GeneratedTempParent
    $root = Join-Path $parent ('buk-harness-numeric-' + [guid]::NewGuid().ToString('N'))
    $originalRoot = $script:RepositoryRoot
    try {
        $lib = Join-Path $root 'lib'
        foreach ($relative in @('lib/A/src', 'lib/A/.buk', 'lib/B/src', 'outside')) { New-Item -ItemType Directory -Force -Path (Join-Path $root $relative) | Out-Null }
        [IO.File]::WriteAllText((Join-Path $lib 'A/buk.toml'), "[package]`nname = `"a`"`n[dependencies]`nb = { path = `"../B`" }`n")
        [IO.File]::WriteAllText((Join-Path $lib 'B/buk.toml'), "[package]`nname = `"b`"`n")
        [IO.File]::WriteAllText((Join-Path $lib 'A/src/main.buk'), 'module A;')
        $grant = Join-Path $lib 'A/.buk/resolved-authority.grant.json'
        [IO.File]::WriteAllText($grant, '{"grant":1}')
        $digest = Get-DirectoryContentDigest $lib
        [IO.File]::WriteAllText($grant, '{"grant":2}')
        if ((Get-DirectoryContentDigest $lib) -eq $digest) { throw 'numeric-policy content digest ignored an authority grant' }
        [IO.File]::WriteAllText($grant, '{"grant":1}')
        Move-Item -LiteralPath (Join-Path $lib 'A/src/main.buk') -Destination (Join-Path $lib 'B/src/main.buk')
        if ((Get-DirectoryContentDigest $lib) -eq $digest) { throw 'numeric-policy content digest ignored a moved source' }
        Move-Item -LiteralPath (Join-Path $lib 'B/src/main.buk') -Destination (Join-Path $lib 'A/src/main.buk')
        if ((Get-DirectoryContentDigest $lib) -ne $digest) { throw 'numeric-policy content digest is not stable' }
        if (-not (Test-NumericPolicyRootClosed $lib)) { throw 'in-root path dependency was treated as external' }
        [IO.File]::WriteAllText((Join-Path $lib 'B/buk.toml'), "[package]`nname = `"b`"`n[dependencies]`nx = { path = `"../../outside`" }`n")
        if (Test-NumericPolicyRootClosed $lib) { throw 'escaping path dependency was accepted as keyable' }

        $script:RepositoryRoot = $root
        $numericFacts = [ordered]@{ schemaVersion = 'fixture'; content = 'content-1'; report = 'report-1' }
        $numericVerifications = [Collections.Generic.List[string]]::new()
        $numericDrift = $false
        $numericObservations = [Collections.Generic.List[int]]::new()
        $numericFailure = $false
        $observe = { param($observedRoot, $observedReport, $observedMode) if ($null -eq $numericFacts) { return $null }; $copy = [ordered]@{}; foreach ($entry in $numericFacts.GetEnumerator()) { $copy[$entry.Key] = $entry.Value }; if ($numericDrift) { $numericObservations.Add(1); $copy.content = "drift-$($numericObservations.Count)" }; $copy }
        $verify = { param($verifiedRoot, $verifiedReport) $numericVerifications.Add($verifiedReport); if ($numericFailure) { throw 'bukc numeric-policy failed' } }
        $check = { Assert-NumericPolicyInputs $lib 'report.json' 'strict' -Observe $observe -Verify $verify }
        & $check; & $check
        if ($numericVerifications.Count -ne 1) { throw 'identical numeric-policy key was not reused' }
        $numericFacts.content = 'content-2'
        & $check
        if ($numericVerifications.Count -ne 2) { throw 'changed numeric-policy content reused a verification' }
        $numericFacts.content = 'content-3'; $numericFailure = $true
        Assert-HarnessRejects 'failed numeric verification' 'bukc numeric-policy failed' { & $check }
        $numericFailure = $false
        & $check
        if ($numericVerifications.Count -ne 4) { throw 'failed numeric-policy verification was recorded' }
        $numericFacts.content = 'content-4'; $numericDrift = $true
        & $check; & $check
        if ($numericVerifications.Count -ne 6) { throw 'numeric-policy verification was recorded despite content drift' }
        $numericDrift = $false; $numericFacts = $null
        & $check; & $check
        if ($numericVerifications.Count -ne 8) { throw 'unkeyable numeric-policy state reused a verification' }
    }
    finally {
        $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $root $parent 'buk-harness-numeric-*'
    }
}

# Synthetic candidate: HEAD plus one added path, built in a private index so the
# fixture worktree is untouched. Only the review readers consume it.
function New-TierFixtureIdentity([string] $Root, [string] $RelativePath) {
    $content = Join-Path $Root ('.buk/tier-content-' + [guid]::NewGuid().ToString('N'))
    $index = Join-Path $Root ('.buk/tier-index-' + [guid]::NewGuid().ToString('N'))
    try {
        [IO.File]::WriteAllText($content, "tier fixture $RelativePath")
        $blob = (Invoke-HarnessGit @('hash-object', '-w', $content)).Trim()
        $null = Invoke-HarnessGit @('read-tree', 'HEAD') $index
        $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "100644,$blob,$RelativePath") $index
        $tree = (Invoke-HarnessGit @('write-tree') $index).Trim()
    }
    finally { foreach ($path in @($content, $index)) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path } } }
    return [ordered]@{ baseIdentity = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim(); trackedContentDigest = "tier-fixture:$RelativePath"; treeIdentity = $tree }
}

function Write-TierFixtureReview([string] $Root, [string] $Directory, $Identity, $Tier, [int] $Reviewers, [string[]] $ReviewerNames, [switch] $PreReview) {
    $paths = @(Get-ReviewChangedPaths $Identity)
    $names = if ($ReviewerNames) { $ReviewerNames } else { @(1..$Reviewers | ForEach-Object { "tier-reviewer-$_" }) }
    $value = [ordered]@{
        schemaVersion = 'buk.review.v1'; reviewMode = 'tiered'; profile = 'foundation'; goal = 'harness-fixture'; tier = $Tier
        baseIdentity = $Identity.baseIdentity; trackedContentDigest = $Identity.trackedContentDigest; treeIdentity = $Identity.treeIdentity
        paths = $paths; unresolvedConfirmedFindings = @()
        reviews = @(for ($index = 0; $index -lt $names.Count; $index++) { [ordered]@{
            reviewer = $names[$index]; lenses = @('correctness', 'architecture', 'harness', 'buk-source-ergonomics', 'spec-alignment', 'strategic-maintainability', 'test-adequacy'); verdict = 'clear'; report = ".buk/reviews/tier/$($index + 1).md"
            standards = @(foreach ($standard in @(Get-RequiredReviewStandards $paths)) {
                [ordered]@{ path = $standard; sha256 = (Get-FileHash -LiteralPath (Join-Path $Root $standard) -Algorithm SHA256).Hash.ToLowerInvariant(); applied = $true }
            })
        } })
    }
    if ($PreReview) { $value.preReview = [ordered]@{ reviewer = 'tier-pre-reviewer'; report = '.buk/reviews/tier/pre.md' } }
    $path = Join-Path $Directory 'tier/review.json'
    Write-HarnessJson $path $value
    return $path
}

# Tiered review self-test: path classification, declared tier floor, per-tier
# reviewer counts, B pre-review, collective lenses and policy-mode dispatch.
function Test-TieredReviewFixture([string] $Root, [string] $ReviewDirectory, [string] $ProfilePath) {
    foreach ($case in @(
        @{ tier = 'A'; paths = @('roadmap/plan.md', 'tests/Buk.Tests/QueryTests.fs', 'status/project-state.json', 'status/compiler-architecture.json', 'CONTEXT.md', 'development/agent-workflow.md', '.claude/settings.json', 'README.md') },
        @{ tier = 'A'; paths = @('AGENTS.md') },
        @{ tier = 'B'; paths = @('roadmap/plan.md', 'src/Buk.Compiler/Program.fs') },
        @{ tier = 'B'; paths = @('tools/buk.ps1') },
        @{ tier = 'B'; paths = @('Tests/Upper.fs') },
        @{ tier = 'B'; paths = @('compiler/mir.MD') },
        @{ tier = 'B'; paths = @('lib/Std.Kernel/src/kernel.buk') },
        @{ tier = 'B'; paths = @('src/Buk.Mir/MirLowering.fs') },
        @{ tier = 'B'; paths = @('status/compiler-primitives.json.bak') },
        @{ tier = 'C'; paths = @('roadmap/plan.md', 'language/ownership.md') },
        @{ tier = 'C'; paths = @('std/charter.md') },
        @{ tier = 'C'; paths = @('SRC/Buk.Codegen/AbiPlan.fs') },
        @{ tier = 'C'; paths = @('src/Buk.Semantics/Projection/Bki.fs') },
        @{ tier = 'C'; paths = @('src/Buk.Semantics/Imports/Imports.fs') },
        @{ tier = 'C'; paths = @('src/Buk.Backend.Llvm/LlvmModule.fs') },
        @{ tier = 'C'; paths = @('src/Buk.Mir/MirBorrow.fs') },
        @{ tier = 'C'; paths = @('src/Buk.Mir/MirAdmission.fsi') },
        @{ tier = 'C'; paths = @('lib/Std.Sys.Files/src/files.buk') },
        @{ tier = 'C'; paths = @('status/compiler-primitives.json') },
        @{ tier = 'C'; paths = @('tools/harness-state.ps1') },
        @{ tier = 'C'; paths = @('tests/x.fs', 'development/agent-workflow-profiles.json') }
    )) {
        $actual = Get-ReviewTier $case.paths
        if ($actual -cne $case.tier) { throw "review tier for '$($case.paths -join ', ')' was $actual, expected $($case.tier)" }
    }
    # A rename must expose its deleted source path; Git's default rename
    # detection would otherwise hide a C-tier source moved to an A-tier path.
    $moved = New-TierFixtureIdentity $Root 'src/Buk.Codegen/Moved.fs'
    $movedBase = (Invoke-HarnessGit @('commit-tree', $moved.treeIdentity, '-p', 'HEAD', '-m', 'Rename fixture base')).Trim()
    $renameIndex = Join-Path $Root ('.buk/tier-index-' + [guid]::NewGuid().ToString('N'))
    try {
        $null = Invoke-HarnessGit @('read-tree', $moved.treeIdentity) $renameIndex
        $movedBlob = (Invoke-HarnessGit @('rev-parse', "$($moved.treeIdentity):src/Buk.Codegen/Moved.fs")).Trim()
        $null = Invoke-HarnessGit @('update-index', '--force-remove', 'src/Buk.Codegen/Moved.fs') $renameIndex
        $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "100644,$movedBlob,roadmap/Moved.fs") $renameIndex
        $renamedTree = (Invoke-HarnessGit @('write-tree') $renameIndex).Trim()
    }
    finally { if (Test-Path -LiteralPath $renameIndex) { Remove-Item -LiteralPath $renameIndex } }
    $renamePaths = @(Get-ReviewChangedPaths ([ordered]@{ baseIdentity = $movedBase; treeIdentity = $renamedTree }))
    if (($renamePaths | Sort-Object) -join ',' -cne 'roadmap/Moved.fs,src/Buk.Codegen/Moved.fs' -or (Get-ReviewTier $renamePaths) -cne 'C') { throw "rename hid its source path from review: $($renamePaths -join ', ')" }
    New-Item -ItemType Directory -Force -Path (Join-Path $ReviewDirectory 'tier') | Out-Null
    foreach ($name in @('1', '2', '3', 'pre')) { [IO.File]::WriteAllText((Join-Path $ReviewDirectory "tier/$name.md"), 'Synthetic tier fixture; not compiler evidence.') }
    $low = New-TierFixtureIdentity $Root 'roadmap/tier-fixture.md'
    $medium = New-TierFixtureIdentity $Root 'src/Buk.Compiler/TierFixture.fs'
    $high = New-TierFixtureIdentity $Root 'src/Buk.Codegen/TierFixture.fs'

    $path = Write-TierFixtureReview $Root $ReviewDirectory $low 'A' 1
    $evidence = Read-TieredReviewEvidence $path 'foundation' $low
    if ($evidence.mode -cne 'tiered' -or $evidence.tier -cne 'A' -or $evidence.computedTier -cne 'A' -or @($evidence.reports).Count -ne 1) { throw 'valid tier A review was not admitted as tiered evidence' }
    Assert-ReviewFiles $evidence
    $mutated = Read-Json $path; $mutated.reviews[0].lenses = @($mutated.reviews[0].lenses | Where-Object { $_ -cne 'architecture' }); Write-HarnessJson $path $mutated
    Assert-HarnessRejects 'tier A collective lens' "review missing required lens 'architecture'" { Read-TieredReviewEvidence $path 'foundation' $low }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $low 'C' 1
    Assert-HarnessRejects 'voluntary tier C keeps its reviewer count' 'at least 3 distinct' { Read-TieredReviewEvidence $path 'foundation' $low }
    foreach ($badTier in @($null, 'a', 'D', 1)) {
        $path = Write-TierFixtureReview $Root $ReviewDirectory $low $badTier 1
        Assert-HarnessRejects "invalid tier '$badTier'" "requires tier 'A', 'B' or 'C'" { Read-TieredReviewEvidence $path 'foundation' $low }
    }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $low 'A' 1
    $mutated = Read-Json $path; $mutated.reviewMode = 'deferred-combined'; Write-HarnessJson $path $mutated
    Assert-HarnessRejects 'tiered review mode' 'schema/profile/mode mismatch' { Read-TieredReviewEvidence $path 'foundation' $low }

    $path = Write-TierFixtureReview $Root $ReviewDirectory $medium 'A' 1
    Assert-HarnessRejects 'tier below computed' "below the computed tier 'B'" { Read-TieredReviewEvidence $path 'foundation' $medium }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $medium 'B' 1
    Assert-HarnessRejects 'tier B without pre-review' 'requires preReview' { Read-TieredReviewEvidence $path 'foundation' $medium }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $medium 'B' 1 -PreReview
    $preReport = Join-Path $ReviewDirectory 'tier/pre.md'
    [IO.File]::WriteAllText($preReport, '')
    Assert-HarnessRejects 'tier B empty pre-review' 'requires preReview' { Read-TieredReviewEvidence $path 'foundation' $medium }
    [IO.File]::WriteAllText($preReport, 'Synthetic tier fixture; not compiler evidence.')
    $evidence = Read-TieredReviewEvidence $path 'foundation' $medium
    if ($evidence.tier -cne 'B' -or $null -eq $evidence.preReview) { throw 'valid tier B review lost its pre-review' }
    Assert-ReviewFiles $evidence
    [IO.File]::AppendAllText($preReport, ' changed')
    Assert-HarnessRejects 'changed pre-review report' 'pre-review report changed' { Assert-ReviewFiles $evidence }
    [IO.File]::WriteAllText($preReport, 'Synthetic tier fixture; not compiler evidence.')
    $path = Write-TierFixtureReview $Root $ReviewDirectory $high 'B' 1 -PreReview
    Assert-HarnessRejects 'tier B below computed C' "below the computed tier 'C'" { Read-TieredReviewEvidence $path 'foundation' $high }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $high 'C' 2
    Assert-HarnessRejects 'tier C with two reviewers' 'at least 3 distinct' { Read-TieredReviewEvidence $path 'foundation' $high }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $high 'C' 3 -ReviewerNames @('same', 'same', 'other')
    Assert-HarnessRejects 'tier C duplicate reviewers' 'at least 3 distinct' { Read-TieredReviewEvidence $path 'foundation' $high }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $high 'C' 3
    $mutated = Read-Json $path; $mutated.reviews[1].lenses = @($mutated.reviews[1].lenses | Where-Object { $_ -cne 'test-adequacy' }); Write-HarnessJson $path $mutated
    Assert-HarnessRejects 'tier C individual lens' "each review must include required lens 'test-adequacy'" { Read-TieredReviewEvidence $path 'foundation' $high }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $high 'C' 3
    $mutated = Read-Json $path; $mutated.unresolvedConfirmedFindings = @('unfixed'); Write-HarnessJson $path $mutated
    Assert-HarnessRejects 'tier C unresolved finding' 'unresolved confirmed' { Read-TieredReviewEvidence $path 'foundation' $high }
    $path = Write-TierFixtureReview $Root $ReviewDirectory $high 'C' 3
    Assert-HarnessRejects 'tiered identity mismatch' 'settled identity changed' { Read-TieredReviewEvidence $path 'foundation' $medium }

    $profilesBytes = [IO.File]::ReadAllBytes($ProfilePath)
    try {
        $profiles = Read-Json $ProfilePath
        $profiles.reviewPolicy.mode = 'tiered'
        Write-HarnessJson $ProfilePath $profiles
        $evidence = Read-PublicationEvidence $path 'foundation' $high
        if ($evidence.mode -cne 'tiered' -or $evidence.tier -cne 'C' -or @($evidence.reports).Count -ne 3) { throw 'tiered policy did not dispatch to tiered evidence' }
        Assert-ReviewPolicyMode $evidence $profiles
        $strictEvidence = [ordered]@{ mode = 'strict' }
        Assert-HarnessRejects 'tiered policy rejects strict receipt' 'does not match configured policy' { Assert-ReviewPolicyMode $strictEvidence $profiles }
        $profiles.reviewPolicy.mode = 'Tiered'
        Assert-HarnessRejects 'case-variant policy mode' 'unsupported review policy mode' { Get-ReviewPolicyMode $profiles }
    }
    finally { [IO.File]::WriteAllBytes($ProfilePath, $profilesBytes) }
    Write-Host 'PASS tiered-review: classification, tier floor, reviewer counts, pre-review and policy dispatch'
}

function Get-RemoteReference([string] $Reference) {
    $line = (Invoke-HarnessGit @('ls-remote', 'origin', $Reference)).Trim()
    if (-not $line) { return $null }
    return $line.Split("`t")[0].Trim()
}

# Branch-flow self-test on the fixture repository and its bare origin: slice
# identity, land refusals (main, detached, dirty, unfinished operation, distinct
# push URL, changed tree, advanced origin, diverged branch ref), fast-forward
# landing with branch push and retry, then slice-start and the slice-pr plan.
function Test-SliceFlowFixture([string] $Root, [string] $GeneratedParent, [scriptblock] $MakeReceipt) {
    $mainHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    if (-not (Test-CleanWorktree) -or (Update-OriginMain) -ne $mainHead) { throw 'slice-flow fixture requires a clean published main' }
    $placeholder = Join-Path $Root '.buk/land-placeholder.json'
    Write-HarnessJson $placeholder ([ordered]@{ schemaVersion = 'placeholder' })
    Assert-HarnessRejects 'land on main' 'not main' { Invoke-SliceLand $placeholder }
    if ($null -ne (Get-SliceBranchContext)) { throw 'local main was treated as a slice branch' }
    $null = Invoke-HarnessGit @('checkout', '--detach', 'HEAD')
    Assert-HarnessRejects 'land detached' 'detached HEAD' { Invoke-SliceLand $placeholder }
    if ($null -ne (Get-SliceBranchContext)) { throw 'detached HEAD was treated as a slice branch' }
    $null = Invoke-HarnessGit @('checkout', 'main')

    $branch = 'slice/land-fixture'
    $landPath = Join-Path $Root 'land-fixture.txt'
    $null = Invoke-HarnessGit @('checkout', '-b', $branch)
    [IO.File]::WriteAllText($landPath, 'first landing')
    $null = Invoke-HarnessGit @('add', 'land-fixture.txt')
    $null = Invoke-HarnessGit @('commit', '-m', 'Land fixture')
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $identity = Get-CandidateIdentity -Fetch
    if ($identity.baseIdentity -ne $mainHead -or $identity.treeIdentity -ne (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -or
        @(Get-ReviewChangedPaths $identity) -join ',' -cne 'land-fixture.txt') { throw 'clean slice branch identity is not its committed diff against origin/main' }
    if ((Get-HarnessIdentity).baseIdentity -ne $head) { throw 'Get-HarnessIdentity changed behavior on a slice branch' }
    [IO.File]::WriteAllText($landPath, 'uncommitted')
    if ((Get-CandidateIdentity).baseIdentity -ne $head) { throw 'dirty slice branch did not keep the worktree candidate' }
    [IO.File]::WriteAllText($landPath, 'first landing')
    $receiptPath = & $MakeReceipt $identity

    $dirtyPath = Join-Path $Root 'land-dirty.txt'
    [IO.File]::WriteAllText($dirtyPath, 'dirty')
    Assert-HarnessRejects 'land dirty worktree' 'clean worktree' { Invoke-SliceLand $receiptPath }
    Remove-Item -LiteralPath $dirtyPath
    $mergeHead = Join-Path $Root '.git/MERGE_HEAD'
    [IO.File]::WriteAllText($mergeHead, $head)
    Assert-HarnessRejects 'land unfinished merge' 'unfinished Git operation: MERGE_HEAD' { Invoke-SliceLand $receiptPath }
    Remove-Item -LiteralPath $mergeHead
    $remoteUrl = (Invoke-HarnessGit @('remote', 'get-url', 'origin')).Trim()
    $null = Invoke-HarnessGit @('config', 'remote.origin.pushurl', ($remoteUrl + '-other'))
    Assert-HarnessRejects 'land distinct push destination' 'one identical origin' { Invoke-SliceLand $receiptPath }
    $null = Invoke-HarnessGit @('config', '--unset', 'remote.origin.pushurl')
    [IO.File]::WriteAllText($landPath, 'unreviewed follow-up')
    $null = Invoke-HarnessGit @('commit', '-am', 'Unreviewed follow-up')
    Assert-HarnessRejects 'land changed tree' 'landing tree differs' { Invoke-SliceLand $receiptPath }
    $null = Invoke-HarnessGit @('reset', '--hard', $head)
    if ((Get-RemoteReference 'refs/heads/main') -ne $mainHead) { throw 'a refused land updated origin/main' }

    Invoke-SliceLand $receiptPath
    if ((Get-RemoteReference 'refs/heads/main') -ne $head -or (Get-RemoteReference "refs/heads/$branch") -ne $head) { throw 'land did not fast-forward origin/main and push the slice branch' }
    Invoke-SliceLand $receiptPath

    [IO.File]::WriteAllText($landPath, 'second landing')
    $null = Invoke-HarnessGit @('commit', '-am', 'Second land fixture')
    $null = Invoke-HarnessGit @('push', 'origin', "HEAD:refs/heads/$branch")
    $receiptPath = & $MakeReceipt (Get-CandidateIdentity -Fetch)
    $remoteTree = (Invoke-HarnessGit @('rev-parse', "$head^{tree}")).Trim()
    $foreign = (Invoke-HarnessGit @('commit-tree', $remoteTree, '-p', $head, '-m', 'Remote advancement fixture')).Trim()
    $null = Invoke-HarnessGit @('push', 'origin', "${foreign}:refs/heads/main")
    Assert-HarnessRejects 'land after origin advanced' 'origin/main advanced' { Invoke-SliceLand $receiptPath }
    if ((Get-RemoteReference 'refs/heads/main') -ne $foreign) { throw 'land overwrote an advanced origin/main' }

    # Rebase equivalent: the reviewed change re-applied on the advanced tip.
    $null = Invoke-HarnessGit @('reset', '--hard', $foreign)
    [IO.File]::WriteAllText($landPath, 'second landing')
    $null = Invoke-HarnessGit @('commit', '-am', 'Rebased second land fixture')
    $rebased = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $receiptPath = & $MakeReceipt (Get-CandidateIdentity -Fetch)
    Assert-HarnessRejects 'land diverged branch ref' 'slice branch push was rejected' { Invoke-SliceLand $receiptPath }
    if ((Get-RemoteReference 'refs/heads/main') -ne $foreign) { throw 'a rejected branch push still updated origin/main' }
    $null = Invoke-HarnessGit @('push', "--force-with-lease=refs/heads/${branch}", 'origin', "HEAD:refs/heads/$branch")
    Invoke-SliceLand $receiptPath
    if ((Get-RemoteReference 'refs/heads/main') -ne $rebased) { throw 'rebased slice did not land' }
    $null = Invoke-HarnessGit @('checkout', 'main')
    $null = Invoke-HarnessGit @('merge', '--ff-only', 'refs/remotes/origin/main')
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $rebased -or -not (Test-CleanWorktree)) { throw 'fixture main did not return to the landed tip' }

    $slicesParent = Join-Path $GeneratedParent ('buk-harness-slices-' + [guid]::NewGuid().ToString('N'))
    $sliceRoot = Join-Path $slicesParent 's99-fixture'
    try {
        foreach ($bad in @('', 'bad/id', '-flag', 'dots..id', 'name.lock')) {
            Assert-HarnessRejects "slice-start id '$bad'" 'requires -SliceId' { Invoke-SliceStart $bad $slicesParent }
        }
        $record = Invoke-SliceStart 'S99-Fixture' $slicesParent
        $recorded = Read-Json (Join-Path $sliceRoot '.buk/slice.json')
        if ($record.branch -cne 'slice/s99-fixture' -or $recorded.schemaVersion -cne 'buk.slice.v1' -or $recorded.id -cne 'S99-Fixture' -or
            $recorded.base -ne $rebased -or $recorded.spec -cne 'roadmap/slices/S99-Fixture.md' -or
            (Invoke-HarnessGit @('rev-parse', 'HEAD') -Root $sliceRoot).Trim() -ne $rebased -or
            (Invoke-HarnessGit @('branch', '--show-current') -Root $sliceRoot).Trim() -cne 'slice/s99-fixture') { throw 'slice-start did not create the recorded worktree branch at origin/main' }
        Assert-HarnessRejects 'slice-start existing branch' 'slice branch already exists' { Invoke-SliceStart 'S99-Fixture' (Join-Path $slicesParent 'elsewhere') }
        New-Item -ItemType Directory -Path (Join-Path $slicesParent 's98-fixture') | Out-Null
        Assert-HarnessRejects 'slice-start existing directory' 'directory already exists' { Invoke-SliceStart 'S98-Fixture' $slicesParent }
        if (Test-GitReference 'refs/heads/slice/s98-fixture') { throw 'refused slice-start created a branch' }
        Assert-HarnessRejects 'slice-pr on main' 'requires a slice branch' { Invoke-SlicePullRequest -DryRun }
        $script:RepositoryRoot = $sliceRoot
        try {
            New-Item -ItemType Directory -Force -Path (Join-Path $sliceRoot 'roadmap/slices') | Out-Null
            [IO.File]::WriteAllText((Join-Path $sliceRoot 'roadmap/slices/S99-Fixture.md'), "Intro`n# S99-Fixture: Fixture slice`n## Later`n")
            $plan = Invoke-SlicePullRequest -DryRun
            if ($plan.title -cne 'S99-Fixture: Fixture slice' -or $plan.tier -cne 'A' -or $plan.body -notmatch 'Review tier: A' -or
                $plan.body -notmatch 'roadmap/slices/S99-Fixture\.md' -or ($plan.push -join ' ') -cne 'push -u origin slice/s99-fixture' -or
                ($plan.create[0..6] -join ' ') -cne 'pr create --draft --base main --head slice/s99-fixture' -or
                $plan.create[7] -cne '--title' -or $plan.create[8] -cne $plan.title) { throw 'slice-pr dry-run plan is wrong' }
            if (Test-Path -LiteralPath $plan.bodyPath) { throw 'slice-pr dry run wrote files' }
            [IO.File]::WriteAllText((Join-Path $sliceRoot 'roadmap/slices/S99-Fixture.md'), "# Fixture heading`n")
            New-Item -ItemType Directory -Force -Path (Join-Path $sliceRoot 'src/Buk.Codegen') | Out-Null
            [IO.File]::WriteAllText((Join-Path $sliceRoot 'src/Buk.Codegen/Fixture.fs'), 'module Fixture')
            $plan = Invoke-SlicePullRequest -DryRun
            if ($plan.title -cne 'S99-Fixture: Fixture heading' -or $plan.tier -cne 'C') { throw 'slice-pr plan did not follow the spec heading and changed-tree tier' }
        }
        finally { $script:RepositoryRoot = $Root }
    }
    finally {
        try { $null = Invoke-HarnessGit @('worktree', 'remove', '--force', $sliceRoot) } catch { }
        if (Test-Path -LiteralPath $slicesParent) { Remove-GeneratedDirectory $slicesParent $GeneratedParent 'buk-harness-slices-*' }
    }
    Write-Host 'PASS slice-flow: slice identity, land refusals, fast-forward landing, retry, slice-start and slice-pr plan'
}

function Test-HarnessState([switch] $WithCompiler) {
    $script:HarnessFixture = $true
    # These synthetic inputs test harness rejection only, never Buk capability evidence.
    $originalRoot = $script:RepositoryRoot
    $generatedParent = Get-GeneratedTempParent
    $temporaryRoot = Join-Path $generatedParent ('buk-harness-state-' + [guid]::NewGuid().ToString('N'))
    $remoteRoot = Join-Path $generatedParent ('buk-harness-remote-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temporaryRoot | Out-Null
    try {
        $script:RepositoryRoot = $temporaryRoot
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        $null = Invoke-HarnessGit @('config', 'user.name', 'Buk harness self-test')
        $null = Invoke-HarnessGit @('config', 'user.email', 'harness@example.invalid')
        $null = Invoke-HarnessGit @('config', 'core.autocrlf', 'false')
        [IO.File]::WriteAllText((Join-Path $temporaryRoot '.gitignore'), ".buk/`n")
        [IO.File]::WriteAllText((Join-Path $temporaryRoot 'seed.txt'), 'seed')
        $null = Invoke-HarnessGit @('add', '--all')
        $null = Invoke-HarnessGit @('commit', '-m', 'Seed harness test')
        $null = Invoke-HarnessGit @('init', '--bare', $remoteRoot)
        $null = Invoke-HarnessGit @('remote', 'add', 'origin', $remoteRoot)
        $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')

        $cleanIdentity = Get-HarnessIdentity
        Invoke-ReviewedSync ''
        Assert-SameIdentity $cleanIdentity (Get-HarnessIdentity)
        $seedPath = Join-Path $temporaryRoot 'seed.txt'
        [IO.File]::WriteAllText($seedPath, 'unstaged')
        Assert-HarnessRejects 'unreviewed unstaged sync' 'sync requires -ReviewReport' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('add', 'seed.txt')
        Assert-HarnessRejects 'unreviewed staged sync' 'sync requires -ReviewReport' { Invoke-ReviewedSync '' }
        [IO.File]::WriteAllText($seedPath, 'seed')
        Assert-HarnessRejects 'staged work canceled in worktree' 'sync requires -ReviewReport' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('add', 'seed.txt')
        $untrackedPath = Join-Path $temporaryRoot 'untracked.txt'
        [IO.File]::WriteAllText($untrackedPath, 'preserve')
        Assert-HarnessRejects 'unreviewed untracked sync' 'sync requires -ReviewReport' { Invoke-ReviewedSync '' }
        if ([IO.File]::ReadAllText($untrackedPath) -ne 'preserve') { throw 'sync altered untracked work' }
        Remove-Item -LiteralPath $untrackedPath
        foreach ($operation in @('MERGE_HEAD', 'CHERRY_PICK_HEAD', 'REVERT_HEAD', 'rebase-merge', 'rebase-apply', 'sequencer')) {
            $operationPath = Join-Path $temporaryRoot ".git/$operation"
            [IO.File]::WriteAllText($operationPath, $cleanIdentity.baseIdentity)
            Assert-HarnessRejects "clean sync unfinished $operation" "unfinished Git operation: $operation" { Invoke-ReviewedSync '' }
            Remove-Item -LiteralPath $operationPath
        }
        $null = Invoke-HarnessGit @('checkout', '--detach', 'HEAD')
        Assert-HarnessRejects 'clean detached sync' 'sync requires local main' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('checkout', 'main')
        $null = Invoke-HarnessGit @('checkout', '-b', 'other')
        Assert-HarnessRejects 'clean other branch sync' 'sync requires local main' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('checkout', 'main')
        $null = Invoke-HarnessGit @('config', 'remote.origin.pushurl', ($remoteRoot + '-other'))
        Assert-HarnessRejects 'clean sync distinct destinations' 'one identical origin' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('config', '--unset', 'remote.origin.pushurl')
        $ahead = (Invoke-HarnessGit @('commit-tree', $cleanIdentity.treeIdentity, '-p', 'HEAD', '-m', 'Ahead fixture')).Trim()
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $ahead)
        Assert-HarnessRejects 'clean sync local ahead' 'fast-forward ancestry' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $cleanIdentity.baseIdentity)
        $unrelated = (Invoke-HarnessGit @('commit-tree', $cleanIdentity.treeIdentity, '-m', 'Unrelated fixture')).Trim()
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $unrelated)
        Assert-HarnessRejects 'clean sync unrelated history' 'git merge-base failed' { Invoke-ReviewedSync '' }
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $cleanIdentity.baseIdentity)

        $cleanOutput = Join-Path $temporaryRoot '.buk/clean-output.txt'
        [IO.File]::WriteAllText($cleanOutput, 'preserve ignored output')
        $cleanBlob = (Invoke-HarnessGit @('hash-object', '-w', $cleanOutput)).Trim()
        $cleanIndex = Join-Path $temporaryRoot '.buk/clean-index'
        $null = Invoke-HarnessGit @('read-tree', 'HEAD') $cleanIndex
        foreach ($name in @('clean-remote.txt', '.buk/clean-collision.txt')) {
            $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "100644,$cleanBlob,$name") $cleanIndex
        }
        $cleanTree = (Invoke-HarnessGit @('write-tree') $cleanIndex).Trim()
        $cleanRemote = (Invoke-HarnessGit @('commit-tree', $cleanTree, '-p', 'HEAD', '-m', 'Clean advancement fixture')).Trim()
        $null = Invoke-HarnessGit @('push', 'origin', "${cleanRemote}:refs/heads/main")
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $ahead)
        Assert-HarnessRejects 'clean sync diverged history' 'fast-forward ancestry' { Invoke-ReviewedSync '' }
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $ahead) { throw 'sync altered divergent main' }
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/main', $cleanIdentity.baseIdentity)
        $collisionPath = Join-Path $temporaryRoot '.buk/clean-collision.txt'
        [IO.File]::WriteAllText($collisionPath, 'local ignored work')
        Assert-HarnessRejects 'clean sync ignored collision' 'overwritten' { Invoke-ReviewedSync '' }
        Assert-SameIdentity $cleanIdentity (Get-HarnessIdentity)
        if ([IO.File]::ReadAllText($collisionPath) -ne 'local ignored work') { throw 'clean sync altered ignored collision' }
        Remove-Item -LiteralPath $collisionPath
        Invoke-ReviewedSync ''
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $cleanRemote -or
            [IO.File]::ReadAllText((Join-Path $temporaryRoot 'clean-remote.txt')) -ne 'preserve ignored output' -or
            [IO.File]::ReadAllText($cleanOutput) -ne 'preserve ignored output' -or
            (Invoke-HarnessGit @('status', '--porcelain=v1', '-z', '--untracked-files=all'))) { throw 'clean fast-forward changed local output or failed to advance cleanly' }

        $unicodePath = 'данные with spaces.txt'
        [IO.File]::WriteAllText((Join-Path $temporaryRoot $unicodePath), 'first')
        if ($unicodePath -notin @(Get-ProspectiveTrackedFiles)) { throw 'NUL path enumeration omitted Unicode/spaces' }
        $before = Get-TrackedContentDigest
        $sourcePath = Join-Path $temporaryRoot $unicodePath
        $mtime = (Get-Item -LiteralPath $sourcePath).LastWriteTimeUtc
        [IO.File]::WriteAllText($sourcePath, 'other')
        (Get-Item -LiteralPath $sourcePath).LastWriteTimeUtc = $mtime
        if ((Get-TrackedContentDigest) -eq $before) { throw 'same-mtime content change escaped identity' }
        $stamp = [pscustomobject]@{
            schemaVersion = 'buk.build.v2'; graphIdentity = 'graph'; sharedIdentity = 'shared'
            restoreInputIdentity = 'restore-input'; projectInputs = @([pscustomobject]@{ path = 'project'; digest = 'input' })
            restoreOutputIdentity = 'restore-output'; referenceOutputs = @([pscustomobject]@{ path = 'project'; digest = 'ref' })
            toolchainIdentity = 'sdk'; outputIdentity = 'binary'
        }
        $facts = [pscustomobject]@{
            inputs = [pscustomobject]@{
                graphIdentity = 'graph'; sharedIdentity = 'shared'; restoreInputIdentity = 'restore-input'
                projectInputs = @([pscustomobject]@{ path = 'project'; digest = 'input' })
            }
            restoreOutputIdentity = 'restore-output'; referenceOutputs = @([pscustomobject]@{ path = 'project'; digest = 'ref' })
            toolchainIdentity = 'sdk'; outputs = [pscustomobject]@{ paths = @('compiler.dll'); digest = 'binary' }
        }
        if (-not (Test-BuildStamp $stamp $facts)) { throw 'matching build stamp rejected' }
        foreach ($scenario in @('source', 'toolchain', 'binary', 'missing', 'failed', 'old-schema', 'restore', 'reference')) {
            $candidate = $stamp | ConvertTo-Json -Depth 8 | ConvertFrom-Json
            $observed = $facts | ConvertTo-Json -Depth 8 | ConvertFrom-Json
            switch ($scenario) {
                'source' { $observed.inputs.projectInputs[0].digest = 'changed' }
                'toolchain' { $observed.toolchainIdentity = 'changed' }
                'binary' { $observed.outputs.digest = 'changed' }
                'missing' { $observed.outputs.paths = @() }
                'failed' { $candidate = $null }
                'old-schema' { $candidate.schemaVersion = 'buk.build.v1' }
                'restore' { $observed.restoreOutputIdentity = 'changed' }
                'reference' { $observed.referenceOutputs[0].digest = 'changed' }
            }
            if (Test-BuildStamp $candidate $observed) { throw "stale build stamp accepted: $scenario" }
        }
        # Test-run drift: only build-input/test-output drift may delete the stamp.
        $runStampPath = Join-Path $temporaryRoot '.buk/build/release.json'
        $runBefore = [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'output' }
        foreach ($case in @(
            @{ name = 'unchanged test run'; after = { [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'output' } }; expected = $null; retained = $true },
            @{ name = 'unrelated tracked drift'; after = { [ordered]@{ tracked = 'doc-edit'; build = 'build'; testOutput = 'output' } }; expected = 'Release build stamp retained'; retained = $true },
            @{ name = 'build input drift'; after = { [ordered]@{ tracked = 'source-edit'; build = 'changed'; testOutput = 'output' } }; expected = 'test inputs changed during execution'; retained = $false },
            @{ name = 'test output drift'; after = { [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'changed' } }; expected = 'test inputs changed during execution'; retained = $false },
            @{ name = 'unobservable test outputs'; after = { throw 'Release assembly is missing' }; expected = 'test inputs changed during execution'; retained = $false }
        )) {
            Write-HarnessJson $runStampPath ([ordered]@{ schemaVersion = 'buk.build.v2' })
            if ($case.expected) { Assert-HarnessRejects $case.name $case.expected { Assert-TestRunIdentity $runBefore $case.after } }
            else { Assert-TestRunIdentity $runBefore $case.after }
            if ((Test-Path -LiteralPath $runStampPath) -ne $case.retained) { throw "test-run stamp disposition is wrong for '$($case.name)'" }
        }
        if (Test-Path -LiteralPath $runStampPath) { Remove-Item -LiteralPath $runStampPath }
        # While concurrent validation steps read the build, nothing may rebuild it.
        $script:RequireVerifiedBuild = $true
        try {
            Assert-HarnessRejects 'concurrent full rebuild' 'forbidden while concurrent validation' { Invoke-VerifiedReleaseBuild 'fixture.sln' }
            Assert-HarnessRejects 'concurrent incremental rebuild' 'forbidden while concurrent validation' { Invoke-IncrementalReleaseBuild @() $null $null }
            Assert-HarnessRejects 'concurrent ensure without a current build' 'requires the current verified Release build' { Ensure-ReleaseBuild }
        }
        finally { $script:RequireVerifiedBuild = $false }
        $graphRoot = Join-Path $temporaryRoot '.buk/graph-fixture'
        $script:RepositoryRoot = $graphRoot
        try {
            New-Item -ItemType Directory -Force -Path (Join-Path $graphRoot 'src/A'), (Join-Path $graphRoot 'tests/B') | Out-Null
            [IO.File]::WriteAllText((Join-Path $graphRoot 'Directory.Build.props'), '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
            [IO.File]::WriteAllText((Join-Path $graphRoot 'src/A/A.fsproj'), '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="A.fs" /><Compile Include="../../generated.fs" /></ItemGroup></Project>')
            [IO.File]::WriteAllText((Join-Path $graphRoot 'tests/B/B.fsproj'), '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../../src/A/A.fsproj" /><Compile Include="B.fs" /></ItemGroup></Project>')
            $source = Join-Path $graphRoot 'src/A/A.fs'
            $generated = Join-Path $graphRoot 'generated.fs'
            [IO.File]::WriteAllText($source, 'module A')
            [IO.File]::WriteAllText($generated, 'module Generated')
            [IO.File]::WriteAllText((Join-Path $graphRoot 'tests/B/B.fs'), 'module B')
            $graph = @(Get-BuildProjectGraph)
            if ($graph.Count -ne 2 -or $graph[0].path -ne 'src/A/A.fsproj' -or $graph[1].path -ne 'tests/B/B.fsproj') { throw 'project graph fixture did not follow references' }
            $input = Get-BuildInputSnapshot $graph
            $time = (Get-Item -LiteralPath $source).LastWriteTimeUtc
            [IO.File]::WriteAllText($source, 'module Changed')
            (Get-Item -LiteralPath $source).LastWriteTimeUtc = $time
            if ((Get-BuildInputSnapshot (Get-BuildProjectGraph)).projectInputs[0].digest -eq $input.projectInputs[0].digest) { throw 'same-mtime compile edit escaped build identity' }
            [IO.File]::WriteAllText($source, 'module A')
            [IO.File]::WriteAllText($generated, 'module Changed')
            if ((Get-BuildInputSnapshot (Get-BuildProjectGraph)).projectInputs[0].digest -eq $input.projectInputs[0].digest) { throw 'generated compile edit escaped build identity' }
            [IO.File]::WriteAllText($generated, 'module Generated')
            [IO.File]::WriteAllText((Join-Path $graphRoot 'src/A/Extra.fs'), 'module Extra')
            if ((Get-BuildInputSnapshot (Get-BuildProjectGraph)).projectInputs[0].digest -eq $input.projectInputs[0].digest) { throw 'added compile file escaped build identity' }
            Remove-Item -LiteralPath (Join-Path $graphRoot 'src/A/Extra.fs')
            $localProps = Join-Path $graphRoot 'src/A/Directory.Build.props'
            [IO.File]::WriteAllText($localProps, '<Project><Import Project="extra.props" /></Project>')
            Assert-HarnessRejects 'project-local import' 'unsupported MSBuild behavior' { Get-BuildProjectGraph }
            Remove-Item -LiteralPath $localProps
            $ancestorProps = Join-Path $graphRoot 'src/Directory.Build.props'
            [IO.File]::WriteAllText($ancestorProps, '<Project><PropertyGroup><DefineConstants>FIXTURE</DefineConstants></PropertyGroup></Project>')
            if ((Get-BuildInputSnapshot (Get-BuildProjectGraph)).sharedIdentity -eq $input.sharedIdentity) { throw 'ancestor build props escaped shared identity' }
            [IO.File]::WriteAllText($ancestorProps, '<Project><Import Project="extra.props" /></Project>')
            Assert-HarnessRejects 'ancestor import' 'unsupported shared MSBuild behavior' { Get-BuildInputSnapshot (Get-BuildProjectGraph) }
            Remove-Item -LiteralPath $ancestorProps
            $packagesProps = Join-Path $graphRoot 'src/Directory.Packages.props'
            [IO.File]::WriteAllText($packagesProps, '<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>')
            if ((Get-BuildInputSnapshot (Get-BuildProjectGraph)).restoreInputIdentity -eq $input.restoreInputIdentity) { throw 'ancestor package props escaped restore identity' }
            Remove-Item -LiteralPath $packagesProps
            $response = Join-Path $graphRoot 'src/Directory.Build.rsp'
            [IO.File]::WriteAllText($response, '-p:DefineConstants=HIDDEN')
            Assert-HarnessRejects 'ancestor response file' 'unsupported MSBuild response file' { Get-BuildInputSnapshot (Get-BuildProjectGraph) }
            Remove-Item -LiteralPath $response
            [IO.File]::WriteAllText((Join-Path $graphRoot 'Directory.Build.props'), '<Project><Import Project="extra.props" /></Project>')
            Assert-HarnessRejects 'shared import' 'unsupported shared MSBuild behavior' { Get-BuildInputSnapshot (Get-BuildProjectGraph) }
        }
        finally {
            $script:RepositoryRoot = $temporaryRoot
            Remove-GeneratedDirectory $graphRoot (Join-Path $temporaryRoot '.buk') 'graph-fixture'
        }
        $originalTree = Get-ProspectiveTree
        foreach ($flag in @('assume-unchanged', 'skip-worktree')) {
            $null = Invoke-HarnessGit @('update-index', "--$flag", 'seed.txt')
            Assert-HarnessRejects 'hidden index changes' 'unsupported assume-unchanged/skip-worktree' { Get-ProspectiveTree }
            $null = Invoke-HarnessGit @('update-index', "--no-$flag", 'seed.txt')
        }
        $null = Invoke-HarnessGit @('update-index', '--chmod=+x', 'seed.txt')
        if ((Get-ProspectiveTree) -eq $originalTree) { throw 'Git mode change escaped tree identity' }
        Remove-Item -LiteralPath (Join-Path $temporaryRoot 'seed.txt')
        if ((Get-ProspectiveTree) -eq $originalTree) { throw 'Git deletion escaped tree identity' }

        $trxDirectory = Join-Path $temporaryRoot '.buk/trx'
        New-Item -ItemType Directory -Path $trxDirectory | Out-Null
        Assert-HarnessRejects 'missing TRX' 'no fresh TRX' { Read-TestEvidence $trxDirectory '' }
        $trxPath = Join-Path $trxDirectory 'test.trx'
        [IO.File]::WriteAllText($trxPath, '<bad')
        Assert-HarnessRejects 'malformed TRX' 'malformed TRX' { Read-TestEvidence $trxDirectory '' }
        $passing = '<TestRun><Results><UnitTestResult testName="fixture.passes" outcome="Passed" /></Results><ResultSummary outcome="Completed"><Counters total="1" executed="1" passed="1" failed="0" error="0" aborted="0" timeout="0" notExecuted="0" /></ResultSummary></TestRun>'
        [IO.File]::WriteAllText($trxPath, $passing)
        if ((Read-TestEvidence $trxDirectory 'fixture').executed -ne 1) { throw 'fresh passing TRX rejected' }
        [IO.File]::WriteAllText($trxPath, $passing.Replace('executed="1"', 'executed="0"').Replace('passed="1"', 'passed="0"'))
        Assert-HarnessRejects 'empty/all-skipped TRX' 'executed passing tests' { Read-TestEvidence $trxDirectory '' }
        [IO.File]::WriteAllText($trxPath, $passing.Replace('failed="0"', 'failed="1"'))
        Assert-HarnessRejects 'failed TRX' 'executed passing tests' { Read-TestEvidence $trxDirectory '' }
        [IO.File]::WriteAllText($trxPath, $passing.Replace('outcome="Passed"', 'outcome="Failed"'))
        Assert-HarnessRejects 'counter-only fake pass' 'disagree with counters' { Read-TestEvidence $trxDirectory '' }
        $mixed = $passing.Replace('</Results>', '<UnitTestResult outcome="NotExecuted" /></Results>').Replace('total="1"', 'total="2"').Replace('notExecuted="0"', 'notExecuted="1"')
        [IO.File]::WriteAllText($trxPath, $mixed)
        if ((Read-TestEvidence $trxDirectory '').skipped -ne 1) { throw 'passing plus skipped TRX rejected' }
        [IO.File]::WriteAllText($trxPath, $mixed.Replace('notExecuted="1"', 'notExecuted="0"'))
        Assert-HarnessRejects 'false skip totals' 'disagree with counters' { Read-TestEvidence $trxDirectory '' }
        [IO.File]::WriteAllText($trxPath, $passing)
        $testStep = [pscustomobject]@{ step = 'tests'; tests = @((Read-TestEvidence $trxDirectory 'fixture')) }
        $covered = Read-TestEvidence $trxDirectory 'fixture'
        $covered.coverageFromFullSuite = $true
        $covered.filter = 'Category=HirVerifier'
        $covered.passedTests = @($covered.reports | ForEach-Object { $_.passedTests })
        $covered.discoveredTests = @($covered.passedTests)
        Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'hir-verifier'; tests = @($covered) })
        $covered.passedTests = @('missing.fixture')
        Assert-HarnessRejects 'coverage missing from TRX' 'missing from full-suite TRX' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'hir-verifier'; tests = @($covered) }) }
        $twoPassing = '<TestRun><Results><UnitTestResult testName="Buk.Tests.Mir.One" outcome="Passed" /><UnitTestResult testName="Buk.Tests.Mir.Two" outcome="Passed" /></Results><ResultSummary outcome="Completed"><Counters total="2" executed="2" passed="2" failed="0" error="0" aborted="0" timeout="0" notExecuted="0" /></ResultSummary></TestRun>'
        [IO.File]::WriteAllText($trxPath, $twoPassing)
        $subset = Read-TestEvidence $trxDirectory 'Category=MirVerifier'
        $subset.coverageFromFullSuite = $true
        $subset.filter = 'Category=MirVerifier'
        $subset.passedTests = @('Buk.Tests.Mir.One')
        $subset.discoveredTests = @('Buk.Tests.Mir.One', 'Buk.Tests.Mir.Two')
        $subset.executed = 1
        $subset.passed = 1
        Assert-HarnessRejects 'incomplete category coverage' 'incomplete for current discovery' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($subset) }) }
        $subset.passedTests = @('Buk.Tests.Mir.One', 'Buk.Tests.Mir.One')
        $subset.executed = 2
        $subset.passed = 2
        Assert-HarnessRejects 'duplicate category coverage' 'duplicate case identities' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($subset) }) }
        $subset.passedTests = @('Buk.Tests.Mir.One', 'Buk.Tests.Mir.Two')
        $subset.discoveredTests = @('Buk.Tests.Mir.One')
        $subset.executed = 2
        $subset.passed = 2
        Assert-HarnessRejects 'invented category coverage' 'incomplete for current discovery' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($subset) }) }
        $subset.Remove('discoveredTests')
        $subset.passedTests = @('Buk.Tests.Mir.One')
        $subset.executed = 1
        $subset.passed = 1
        Assert-HarnessRejects 'coverage without discovery' 'requires discovered case identities' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($subset) }) }
        # Truncated theory display names repeat; coverage is a multiset comparison.
        if (-not (Test-CategoryCoverageNames @('a', 'a') @('a', 'b', 'a')) -or (Test-CategoryCoverageNames @('a', 'a') @('a', 'b')) -or
            (Test-CategoryCoverageNames @('A') @('a'))) { throw 'category coverage multiset comparison is wrong' }
        $truncated = 'Buk.Tests.Mir.Theory(body: "let ignored = match flag { true => Consume(take to"' + [char]0x00B7 + [char]0x00B7 + [char]0x00B7 + ')'
        $escapedTruncated = [Security.SecurityElement]::Escape($truncated)
        [IO.File]::WriteAllText($trxPath, $twoPassing.Replace('Buk.Tests.Mir.One', $escapedTruncated).Replace('Buk.Tests.Mir.Two', $escapedTruncated))
        $repeated = Read-TestEvidence $trxDirectory 'Category=MirVerifier'
        $repeated.coverageFromFullSuite = $true
        $repeated.passedTests = @($truncated, $truncated)
        $repeated.discoveredTests = @($truncated, $truncated)
        Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($repeated) })
        $repeated.discoveredTests = @($truncated)
        Assert-HarnessRejects 'repeated display name beyond discovery' 'incomplete for current discovery' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($repeated) }) }
        $repeated.discoveredTests = @($truncated, $truncated, $truncated)
        $repeated.passedTests = @($truncated, $truncated, $truncated); $repeated.executed = 3; $repeated.passed = 3
        Assert-HarnessRejects 'repeated display name beyond full suite' 'duplicate case identities' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'mir-verifier'; tests = @($repeated) }) }
        [IO.File]::WriteAllText($trxPath, $passing)
        [IO.File]::WriteAllText($trxPath, $passing)
        [IO.File]::WriteAllText($trxPath, $passing)
        Assert-ReceiptTestEvidence @($testStep)
        Assert-HarnessRejects 'missing receipt tests' 'missing test evidence' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests' }) }
        Assert-HarnessRejects 'null-only receipt tests' 'null entry' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests'; tests = @($null, $null) }) }
        [IO.File]::WriteAllText($trxPath, $mixed)
        Assert-HarnessRejects 'changed receipt TRX' 'missing or changed' { Assert-ReceiptTestEvidence @($testStep) }
        [IO.File]::WriteAllText($trxPath, $passing)

        New-Item -ItemType Directory -Path (Join-Path $temporaryRoot 'development') | Out-Null
        Copy-Item -LiteralPath (Join-Path $originalRoot 'development/agent-workflow-profiles.json') -Destination (Join-Path $temporaryRoot 'development/agent-workflow-profiles.json')
        $policyProfilePath = Join-Path $temporaryRoot 'development/agent-workflow-profiles.json'
        $policyProfileBytes = [IO.File]::ReadAllBytes($policyProfilePath)
        $policyProfiles = Read-Json $policyProfilePath
        $policyProfiles.profiles.'stdlib-core'.numericPolicyMode = 'report'
        Write-HarnessJson $policyProfilePath $policyProfiles
        $policyBase = (Get-HarnessIdentity).baseIdentity
        $policyRoot = [IO.Path]::GetFullPath((Join-Path $temporaryRoot 'lib'))
        $policyPath = Join-Path $temporaryRoot '.buk/numeric-policy-fixture.json'
        # Synthetic report metadata exercises refusal paths only, never compiler compliance.
        $policyReport = [ordered]@{ schemaVersion = 'buk.numeric-policy.v2'; root = $policyRoot; strict = $false; inventoryIdentity = 'a' * 64; compliant = $true; violations = 0; files = @(); qualifications = @(); unqualifiedSources = @() }
        Write-HarnessJson $policyPath $policyReport
        $policyRecord = [ordered]@{ path = '.buk/numeric-policy-fixture.json'; sha256 = (Get-FileHash -LiteralPath $policyPath -Algorithm SHA256).Hash.ToLowerInvariant(); mode = 'report'; root = $policyRoot; inventoryIdentity = $policyReport.inventoryIdentity; compliant = $true; violations = 0 }
        $policyCommand = [ordered]@{ executable = 'bukc'; arguments = @('numeric-policy', $policyRoot, '--out', $policyPath) }
        $policyStep = [ordered]@{ step = 'numeric-policy'; numericPolicy = @($policyRecord); commands = @($policyCommand) }
        Assert-HarnessRejects 'missing numeric evidence' 'exactly one executed' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @() $policyBase }
        Assert-HarnessRejects 'duplicated numeric evidence' 'exactly one executed' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep, $policyStep) $policyBase }
        $policyRecord.mode = 'strict'
        Assert-HarnessRejects 'wrong numeric mode' 'root or mode mismatch' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyRecord.mode = 'report'; $policyRecord.root = $temporaryRoot
        Assert-HarnessRejects 'wrong numeric root' 'root or mode mismatch' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyRecord.root = $policyRoot
        $policyStep.commands = @()
        Assert-HarnessRejects 'missing numeric generation' 'exact generation command' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyStep.commands = @($policyCommand, $policyCommand)
        Assert-HarnessRejects 'duplicate numeric generation' 'exact generation command' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyStep.commands = @($policyCommand)
        $policyCommand.arguments = @('numeric-policy', $policyRoot, '--out', "$policyPath.wrong")
        Assert-HarnessRejects 'wrong numeric generation output' 'exact generation command' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyCommand.arguments = @('numeric-policy', 'verify-inputs', $policyRoot, $policyPath)
        Assert-HarnessRejects 'verification without generation' 'exact generation command' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyCommand.arguments = @('numeric-policy', $policyRoot, '--out', $policyPath)
        [IO.File]::AppendAllText($policyPath, ' ')
        Assert-HarnessRejects 'changed numeric artifact' 'missing or changed' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        Remove-Item -LiteralPath $policyPath
        Assert-HarnessRejects 'missing numeric artifact' 'missing or changed' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyProfiles.profiles.'stdlib-core'.numericPolicyMode = 'strict'
        Write-HarnessJson $policyProfilePath $policyProfiles
        $strictTree = Get-ProspectiveTree
        $strictBase = (Invoke-HarnessGit @('commit-tree', $strictTree, '-p', 'HEAD', '-m', 'Synthetic strict policy base')).Trim()
        $policyRecord.mode = 'strict'; $policyRecord.compliant = $false; $policyRecord.violations = 1
        $policyCommand.arguments += '--strict'
        $policyReport.strict = $true; $policyReport.compliant = $false; $policyReport.violations = 1
        Write-HarnessJson $policyPath $policyReport
        $policyRecord.sha256 = (Get-FileHash -LiteralPath $policyPath -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-HarnessRejects 'strict numeric debt' 'strict numeric policy did not pass' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $policyBase }
        $policyProfiles.profiles.'stdlib-core'.numericPolicyMode = 'report'
        Write-HarnessJson $policyProfilePath $policyProfiles
        Assert-HarnessRejects 'published strict downgrade' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'stdlib-core' @($policyStep) $strictBase }
        Assert-HarnessRejects 'other profile strict downgrade' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'foundation' @() $strictBase }
        $policyProfiles.profiles.'stdlib-core'.numericPolicyMode = 'strict'
        $policyProfiles.profiles.'stdlib-core'.implemented = $false
        Write-HarnessJson $policyProfilePath $policyProfiles
        Assert-HarnessRejects 'other profile strict disablement' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'foundation' @() $strictBase }
        $policyProfiles.profiles.PSObject.Properties.Remove('stdlib-core')
        Write-HarnessJson $policyProfilePath $policyProfiles
        Assert-HarnessRejects 'other profile strict removal' 'cannot be downgraded' { Assert-ReceiptNumericPolicyEvidence 'foundation' @() $strictBase }
        [IO.File]::WriteAllBytes($policyProfilePath, $policyProfileBytes)
        foreach ($standard in @(Get-RequiredReviewStandards @('fixture.fs'))) {
            Copy-Item -LiteralPath (Join-Path $originalRoot $standard) -Destination (Join-Path $temporaryRoot $standard)
        }
        $reviewDirectory = Join-Path $temporaryRoot '.buk/reviews'
        New-Item -ItemType Directory -Path $reviewDirectory | Out-Null
        $deferredPath = Join-Path $reviewDirectory 'deferred.json'
        # Exercise each policy explicitly; the live repository may already be strict.
        $policyProfiles = Read-Json $policyProfilePath
        $policyProfiles.reviewPolicy.mode = 'deferred-combined'
        Write-HarnessJson $policyProfilePath $policyProfiles
        $deferredIdentity = Get-HarnessIdentity
        $deferredPaths = @((Invoke-HarnessGit @('diff', '--name-only', '--no-renames', '-z', $deferredIdentity.baseIdentity, $deferredIdentity.treeIdentity)).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
        Write-HarnessJson $deferredPath ([ordered]@{
            schemaVersion = 'buk.review.v1'; reviewMode = 'deferred-combined'; profile = 'foundation'; goal = 'harness-fixture'
            baseIdentity = $deferredIdentity.baseIdentity; trackedContentDigest = $deferredIdentity.trackedContentDigest; treeIdentity = $deferredIdentity.treeIdentity
            paths = $deferredPaths; unresolvedConfirmedFindings = @(); reviews = @()
            authorStandards = @(foreach ($standard in @(Get-RequiredReviewStandards $deferredPaths)) {
                [ordered]@{ path = $standard; sha256 = (Get-FileHash -LiteralPath (Join-Path $temporaryRoot $standard) -Algorithm SHA256).Hash.ToLowerInvariant(); applied = $true }
            })
        })
        $deferredEvidence = Read-PublicationEvidence $deferredPath 'foundation' $deferredIdentity
        Assert-ReviewFiles $deferredEvidence
        Assert-HarnessRejects 'strict rejects deferred evidence' 'at least three independent' { Read-ReviewEvidence $deferredPath 'foundation' $deferredIdentity }
        $policyProfiles = Read-Json $policyProfilePath
        $policyProfiles.reviewPolicy.mode = 'strict'
        Write-HarnessJson $policyProfilePath $policyProfiles
        Assert-HarnessRejects 'receipt review mode consistency' 'does not match configured policy' { Assert-ReviewPolicyMode $deferredEvidence $policyProfiles }
        foreach ($id in 1..3) { [IO.File]::WriteAllText((Join-Path $reviewDirectory "$id.md"), 'Synthetic harness fixture; not compiler evidence.') }
        $makeReview = {
            param($identity)
            if ($null -eq $identity) { $identity = Get-HarnessIdentity }
            $reviewPath = Join-Path $reviewDirectory 'review.json'
            $fixturePaths = @((Invoke-HarnessGit @('diff', '--name-only', '--no-renames', '-z', $identity.baseIdentity, $identity.treeIdentity)).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
            $reviewValue = [ordered]@{
                schemaVersion = 'buk.review.v1'; profile = 'foundation'; goal = 'harness-fixture'
                baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity
                paths = $fixturePaths
                unresolvedConfirmedFindings = @()
                reviews = @(foreach ($id in 1..3) { [ordered]@{
                    reviewer = "fixture-$id"; lenses = @('correctness', 'architecture', 'harness', 'buk-source-ergonomics', 'spec-alignment', 'strategic-maintainability', 'test-adequacy'); verdict = 'clear'; report = ".buk/reviews/$id.md"
                    standards = @(foreach ($standard in @(Get-RequiredReviewStandards $fixturePaths)) {
                        [ordered]@{ path = $standard; sha256 = (Get-FileHash -LiteralPath (Join-Path $temporaryRoot $standard) -Algorithm SHA256).Hash.ToLowerInvariant(); applied = $true }
                    })
                } })
            }
            Write-HarnessJson $reviewPath $reviewValue
            return $reviewPath
        }
        $makeReceipt = {
            param($identity)
            if ($null -eq $identity) { $identity = Get-HarnessIdentity }
            $reviewPath = & $makeReview $identity
            $review = Read-ReviewEvidence $reviewPath 'foundation' $identity
            $profile = (Read-Json (Join-Path $temporaryRoot 'development/agent-workflow-profiles.json')).profiles.foundation
            $receipt = [ordered]@{
                schemaVersion = 'buk.validation-receipt.v2'; result = 'passed'; profile = 'foundation'
                profileIdentity = Get-JsonIdentity $profile; toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
                baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity
                executedStepIds = @($profile.rootSteps); results = @($profile.rootSteps | ForEach-Object { [ordered]@{ step = $_; result = 'passed' } }); review = $review
            }
            $receiptPath = Join-Path $temporaryRoot '.buk/receipt.json'
            Write-HarnessJson $receiptPath $receipt
            return $receiptPath
        }
        $receiptPath = & $makeReceipt
        $sequencerPath = Join-Path $temporaryRoot '.git/sequencer'
        New-Item -ItemType Directory -Path $sequencerPath | Out-Null
        Assert-HarnessRejects 'sync unfinished sequencer' 'unfinished Git operation: sequencer' { Invoke-ReviewedSync (Join-Path $reviewDirectory 'review.json') }
        Assert-HarnessRejects 'publish unfinished sequencer' 'unfinished Git operation: sequencer' { Invoke-ReviewedPublish $receiptPath 'Must preserve sequencer' }
        Remove-Item -LiteralPath $sequencerPath
        $null = Invoke-HarnessGit @('symbolic-ref', 'HEAD', 'refs/heads/Main')
        $null = Invoke-HarnessGit @('update-ref', 'refs/heads/Main', (Read-Json $receiptPath).baseIdentity)
        Assert-HarnessRejects 'sync case-variant branch' 'sync requires local main' { Invoke-ReviewedSync (Join-Path $reviewDirectory 'review.json') }
        Assert-HarnessRejects 'publish case-variant branch' 'publication requires local main' { Invoke-ReviewedPublish $receiptPath 'Must preserve branch' }
        $null = Invoke-HarnessGit @('symbolic-ref', 'HEAD', 'refs/heads/main')
        $null = Invoke-HarnessGit @('config', 'remote.origin.pushurl', ($remoteRoot + '-other'))
        Assert-HarnessRejects 'distinct push destination' 'one identical origin' { Invoke-ReviewedPublish $receiptPath 'Must not update wrong destination' }
        $null = Invoke-HarnessGit @('config', '--unset', 'remote.origin.pushurl')
        $statusDirectory = Join-Path $temporaryRoot 'status'
        New-Item -ItemType Directory -Path $statusDirectory | Out-Null
        $ledgerPath = Join-Path $statusDirectory 'language-capabilities.json'
        Write-HarnessJson $ledgerPath ([ordered]@{ capabilities = @([ordered]@{ id = 'fixture'; state = 'validated'; evidence = @('fixture.native') }) })
        $claimReviewPath = Join-Path $reviewDirectory 'claims.json'
        Write-HarnessJson $claimReviewPath ([ordered]@{ evidenceClaims = @() })
        $claimReview = [pscustomobject]@{ attestation = $claimReviewPath }
        Assert-HarnessRejects 'unsupported truth promotion' 'exact passing S3 test names' { Assert-TruthEvidence (Get-HarnessIdentity) $claimReview @($testStep) }
        Write-HarnessJson $claimReviewPath ([ordered]@{ evidenceClaims = @(Get-TruthClaims (Get-HarnessIdentity) | ForEach-Object { $_.tests = @('fixture.passes'); $_ }) })
        Assert-TruthEvidence (Get-HarnessIdentity) $claimReview @($testStep)
        $validClaims = Get-Content -LiteralPath $claimReviewPath -Raw
        [IO.File]::WriteAllText($claimReviewPath, $validClaims.Replace('fixture.passes', 'Fixture.Passes'))
        Assert-HarnessRejects 'case-mismatched test name' 'exact passing S3 test names' { Assert-TruthEvidence (Get-HarnessIdentity) $claimReview @($testStep) }
        [IO.File]::WriteAllText($claimReviewPath, $validClaims)
        Assert-HarnessRejects 'truth without executed evidence' 'exact passing S3 test names' { Assert-TruthEvidence (Get-HarnessIdentity) $claimReview @() }
        Remove-Item -LiteralPath $ledgerPath
        Remove-Item -LiteralPath $statusDirectory
        $reviewPath = Join-Path $reviewDirectory 'review.json'
        $goodReview = Get-Content -LiteralPath $reviewPath -Raw
        $standardsEvidence = Read-ReviewEvidence $reviewPath 'foundation' (Get-HarnessIdentity)
        $bukStandards = @($standardsEvidence.reports[0].standards | Where-Object path -NE 'development/fsharp-code-standards.md')
        Assert-ReviewStandards $bukStandards @(Get-RequiredReviewStandards @('lib/Std.Kernel/src/kernel.buk'))
        foreach ($extension in @('fs', 'fsi', 'fsx', 'fsproj')) {
            $sourceStandards = @(Get-RequiredReviewStandards @("src/fixture.$extension"))
            Assert-HarnessRejects "missing F# standard for .$extension" 'all required code standards' { Assert-ReviewStandards $bukStandards $sourceStandards }
        }
        foreach ($lens in @('spec-alignment', 'strategic-maintainability', 'test-adequacy')) {
            foreach ($replacement in @('', $lens.ToUpperInvariant())) {
                $mutated = $goodReview | ConvertFrom-Json -Depth 100
                $mutated.reviews[0].lenses = @($mutated.reviews[0].lenses | Where-Object { $_ -cne $lens })
                if ($replacement) { $mutated.reviews[0].lenses += $replacement }
                Write-HarnessJson $reviewPath $mutated
                Assert-HarnessRejects "individual review lens $lens '$replacement'" "each review must include required lens '$lens'" {
                    Read-ReviewEvidence $reviewPath 'foundation' (Get-HarnessIdentity)
                }
            }
        }
        [IO.File]::WriteAllText($reviewPath, $goodReview)
        foreach ($mutation in @(
            @{ name = 'one reviewer omits standards'; expected = 'all required code standards'; edit = { param($r) $r.reviews[0].standards = $null } },
            @{ name = 'one reviewer omits one standard'; expected = 'all required code standards'; edit = { param($r) $r.reviews[0].standards = @($r.reviews[0].standards | Select-Object -Skip 1) } },
            @{ name = 'standard not applied'; expected = 'applied=true'; edit = { param($r) $r.reviews[0].standards[0].applied = $false } },
            @{ name = 'null standard application'; expected = 'applied=true'; edit = { param($r) $r.reviews[0].standards[0].applied = $null } },
            @{ name = 'string standard application'; expected = 'applied=true'; edit = { param($r) $r.reviews[0].standards[0].applied = 'true' } },
            @{ name = 'missing standard hash'; expected = 'exact SHA256'; edit = { param($r) $r.reviews[0].standards[0].sha256 = '' } },
            @{ name = 'array standard hash'; expected = 'exact SHA256'; edit = { param($r) $r.reviews[0].standards[0].sha256 = @($r.reviews[0].standards[0].sha256) } },
            @{ name = 'stale standard hash'; expected = 'standard is missing or changed'; edit = { param($r) $r.reviews[0].standards[0].sha256 = 'a' * 64 } },
            @{ name = 'duplicate standard'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[1] = $r.reviews[0].standards[0] } },
            @{ name = 'case alias standard'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[0].path = $r.reviews[0].standards[0].path.ToUpperInvariant() } },
            @{ name = 'unrelated standard'; expected = 'duplicate or noncanonical'; edit = { param($r) $r.reviews[0].standards[0].path = 'development/agent-workflow-profiles.json' } }
        )) {
            $mutated = $goodReview | ConvertFrom-Json -Depth 100
            & $mutation.edit $mutated
            Write-HarnessJson $reviewPath $mutated
            Assert-HarnessRejects $mutation.name $mutation.expected { Read-ReviewEvidence $reviewPath 'foundation' (Get-HarnessIdentity) }
        }
        [IO.File]::WriteAllText($reviewPath, $goodReview)
        $standardPath = Join-Path $temporaryRoot 'development/buk-stdlib-code-standards.md'
        $standardBytes = [IO.File]::ReadAllBytes($standardPath)
        try {
            [IO.File]::AppendAllText($standardPath, 'Synthetic changed standard.')
            Assert-HarnessRejects 'receipt standard changed' 'standard is missing or changed' { Assert-ReviewFiles $standardsEvidence }
            Assert-HarnessRejects 'publish changed standard' 'standard is missing or changed' { Invoke-ReviewedPublish $receiptPath 'Must not publish stale standards' }
        }
        finally { [IO.File]::WriteAllBytes($standardPath, $standardBytes) }
        Assert-ReviewFiles $standardsEvidence
        $badReview = Read-Json $reviewPath
        $badReview.unresolvedConfirmedFindings = @('unfixed')
        Write-HarnessJson $reviewPath $badReview
        Assert-HarnessRejects 'unresolved review' 'unresolved confirmed' { Read-ReviewEvidence $reviewPath 'foundation' (Get-HarnessIdentity) }
        [IO.File]::WriteAllText($reviewPath, $goodReview)
        Assert-HarnessRejects 'wrong review profile' 'schema/profile mismatch' { Read-ReviewEvidence $reviewPath 'semantic-core' (Get-HarnessIdentity) }
        Test-TieredReviewFixture $temporaryRoot $reviewDirectory $policyProfilePath
        $recorded = Get-HarnessIdentity
        [IO.File]::WriteAllText($sourcePath, 'stale')
        Assert-HarnessRejects 'changed S3 identity' 'settled identity changed' { Assert-SameIdentity $recorded (Get-HarnessIdentity) }
        Assert-HarnessRejects 'stale publish' 'content differs' { Invoke-ReviewedPublish $receiptPath 'Must not commit' }
        [IO.File]::WriteAllText($sourcePath, 'other')
        Invoke-ReviewedPublish $receiptPath 'Publish harness fixture'

        [IO.File]::WriteAllText($sourcePath, 'next slice')
        $receiptPath = & $makeReceipt
        $incomingPath = Join-Path $temporaryRoot '.buk/incoming-content'
        [IO.File]::WriteAllText($incomingPath, 'remote content')
        $incomingBlob = (Invoke-HarnessGit @('hash-object', '-w', $incomingPath)).Trim()
        $incomingIndex = Join-Path $temporaryRoot '.buk/incoming-index'
        $null = Invoke-HarnessGit @('read-tree', 'HEAD') $incomingIndex
        foreach ($incomingName in @('remote-added.txt', '.buk/remote-ignored.txt', '.gitignore')) {
            $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "100644,$incomingBlob,$incomingName") $incomingIndex
        }
        $incomingTree = (Invoke-HarnessGit @('write-tree') $incomingIndex).Trim()
        # Retain the ignore rule while testing a tracked-file collision.
        $originalIgnore = [IO.File]::ReadAllText((Join-Path $temporaryRoot '.gitignore'))
        [IO.File]::WriteAllText($incomingPath, ($originalIgnore + "# remote`n"))
        $ignoreBlob = (Invoke-HarnessGit @('hash-object', '-w', $incomingPath)).Trim()
        $null = Invoke-HarnessGit @('update-index', '--cacheinfo', "100644,$ignoreBlob,.gitignore") $incomingIndex
        $incomingTree = (Invoke-HarnessGit @('write-tree') $incomingIndex).Trim()
        $foreign = (Invoke-HarnessGit @('commit-tree', $incomingTree, '-p', 'HEAD', '-m', 'Remote advancement fixture')).Trim()
        $null = Invoke-HarnessGit @('push', 'origin', "${foreign}:refs/heads/main")
        $headBefore = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        Assert-HarnessRejects 'remote advance' 'origin/main advanced' { Invoke-ReviewedPublish $receiptPath 'Must not overwrite remote' }
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $headBefore) { throw 'remote rejection committed local changes' }
        foreach ($collisionName in @('remote-added.txt', '.buk/remote-ignored.txt', '.gitignore')) {
            $collisionPath = Join-Path $temporaryRoot $collisionName
            $collisionContent = if ($collisionName -eq '.gitignore') { $originalIgnore + "# local`n" } else { 'local collision' }
            [IO.File]::WriteAllText($collisionPath, $collisionContent)
            $receiptPath = & $makeReceipt
            Assert-HarnessRejects "sync collision $collisionName" 'overwritten' { Invoke-ReviewedSync (Join-Path $reviewDirectory 'review.json') }
            if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $headBefore -or
                [IO.File]::ReadAllText($collisionPath) -ne $collisionContent) { throw "sync collision changed local work: $collisionName" }
            if ($collisionName -eq '.gitignore') { [IO.File]::WriteAllText($collisionPath, $originalIgnore) }
            else { Remove-Item -LiteralPath $collisionPath }
        }
        $receiptPath = & $makeReceipt
        Invoke-ReviewedSync (Join-Path $reviewDirectory 'review.json')
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $foreign -or
            [IO.File]::ReadAllText($sourcePath) -ne 'next slice' -or
            [IO.File]::ReadAllText((Join-Path $temporaryRoot 'remote-added.txt')) -ne 'remote content') { throw 'sync failed to preserve local work while advancing main' }
        $receiptPath = & $makeReceipt
        $hookPath = Join-Path $remoteRoot 'hooks/pre-receive'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $hookPath) | Out-Null
        [IO.File]::WriteAllText($hookPath, "#!/bin/sh`nexit 1`n", [Text.UTF8Encoding]::new($false))
        if (-not $IsWindows) { [IO.File]::SetUnixFileMode($hookPath, [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite -bor [IO.UnixFileMode]::UserExecute) }
        Assert-HarnessRejects 'push rejection' 'local reviewed commit' { Invoke-ReviewedPublish $receiptPath 'Preserved after push rejection' }
        $preserved = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        if ($preserved -eq $foreign) { throw 'push-rejected local commit was not preserved' }
        Remove-Item -LiteralPath $hookPath
        Invoke-ReviewedPublish $receiptPath 'Retry must preserve original commit'
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $preserved) { throw 'publish retry created a different commit' }
        Test-SliceFlowFixture $temporaryRoot $generatedParent $makeReceipt
        if ($WithCompiler) {
            $script:RepositoryRoot = $originalRoot
            try {
                Assert-ReleaseBuild
                $realProjects = @(Get-BuildProjectGraph)
                $testProject = @($realProjects | Where-Object { $_.path -like 'tests/*' })[0]
                $copiedOutput = Join-Path (Get-ProjectOutputDirectory $testProject) 'Buk.Semantics.dll'
                $originalOutput = [IO.File]::ReadAllBytes($copiedOutput)
                try {
                    [IO.File]::WriteAllBytes($copiedOutput, ([byte[]]@($originalOutput) + [byte]0))
                    if (Test-CurrentReleaseBuild) { throw 'corrupted copied runtime output was trusted' }
                }
                finally { [IO.File]::WriteAllBytes($copiedOutput, $originalOutput) }
                Assert-ReleaseBuild
            }
            finally { $script:RepositoryRoot = $temporaryRoot }
            # Execute the real compiler against fixture inputs using the original verified build.
            $productionCompilerInvoker = ${function:Invoke-BukCompiler}
            function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild) {
                $fixtureRoot = $script:RepositoryRoot
                try {
                    $script:RepositoryRoot = $originalRoot
                    & $productionCompilerInvoker $Arguments -RequireCurrentBuild
                }
                finally { $script:RepositoryRoot = $fixtureRoot }
            }
            $collisionRoot = Join-Path $temporaryRoot '.buk/input-integrity'
            $collisionAudit = Join-Path $collisionRoot 'audit'
            $collisionConsumer = Join-Path $collisionAudit 'consumer'
            $collisionOutside = Join-Path $collisionRoot 'outside'
            New-Item -ItemType Directory -Force -Path (Join-Path $collisionConsumer 'src'), (Join-Path $collisionOutside 'src') | Out-Null
            [IO.File]::WriteAllText((Join-Path $collisionConsumer 'buk.toml'), "[package]`nname = `"consumer`"`nkind = `"library`"`nroot = `"src`"`n[dependencies]`noutside = { path = `"../../outside`" }`n")
            [IO.File]::WriteAllText((Join-Path $collisionConsumer 'src/main.buk'), 'module Consumer; import Outside.{Answer}; export func Read(): i32 { return Answer; }')
            $collisionManifest = Join-Path $collisionOutside 'buk.toml'
            $collisionSource = Join-Path $collisionOutside 'src/main.buk'
            [IO.File]::WriteAllText($collisionManifest, "[package]`nname = `"outside`"`nkind = `"library`"`nroot = `"src`"`n")
            [IO.File]::WriteAllText($collisionSource, 'module Outside; export const Answer = 42;')
            foreach ($collisionStrict in @($false, $true)) {
                foreach ($collisionInput in @($collisionSource, $collisionManifest)) {
                    $collisionHash = (Get-FileHash -LiteralPath $collisionInput).Hash
                    $collisionArguments = @('numeric-policy', $collisionAudit, '--out', $collisionInput)
                    if ($collisionStrict) { $collisionArguments += '--strict' }
                    Assert-HarnessRejects 'external numeric-policy input replacement' 'bukc numeric-policy failed' { Invoke-BukCompiler $collisionArguments -RequireCurrentBuild }
                    if ((Get-FileHash -LiteralPath $collisionInput).Hash -cne $collisionHash) { throw 'numeric-policy replaced an external input' }
                }
            }
            $collisionOutput = Join-Path $collisionOutside 'report.json'
            Invoke-BukCompiler @('numeric-policy', $collisionAudit, '--out', $collisionOutput) -RequireCurrentBuild
            Invoke-BukCompiler @('numeric-policy', 'verify-inputs', $collisionAudit, $collisionOutput) -RequireCurrentBuild
            if ((Read-Json $collisionOutput).compliant) { throw 'external dependency expanded the audited numeric inventory' }
            Write-Host 'PASS numeric-policy harness: external input bytes preserved in report and strict modes'

            $policyProfiles = Read-Json $policyProfilePath
            $policyProfiles.profiles.foundation.rootSteps = @('numeric-policy')
            $policyProfiles.profiles.foundation | Add-Member -NotePropertyName numericPolicyMode -NotePropertyValue 'report' -Force
            Write-HarnessJson $policyProfilePath $policyProfiles
            $library = Join-Path $temporaryRoot 'lib/fixture'
            New-Item -ItemType Directory -Force -Path (Join-Path $library 'src') | Out-Null
            [IO.File]::WriteAllText((Join-Path $library 'buk.toml'), "[package]`nname = `"fixture`"`nkind = `"library`"`nroot = `"src`"`n")
            [IO.File]::WriteAllText((Join-Path $library 'src/main.buk'), 'module NumericFixture; export func Read(): i32 { return 42; }')
            $ReviewReport = & $makeReview
            $policyIdentity = Get-HarnessIdentity
            Invoke-Profile 'foundation' -EmitReceipt
            $receiptPath = Join-Path $temporaryRoot ".buk/receipts/foundation/$($policyIdentity.baseIdentity)-$($policyIdentity.trackedContentDigest).json"
            $actualReceipt = Read-Json $receiptPath
            $actualRecord = $actualReceipt.results[0].numericPolicy[0]
            $actualReport = Read-Json (Join-Path $temporaryRoot $actualRecord.path)
            if ($actualRecord.compliant -or $actualRecord.violations -ne 1 -or
                @($actualReport.qualifications).Count -ne 2 -or @($actualReport.qualifications | Where-Object { -not $_.passed }).Count) {
                throw 'real numeric-policy fixture did not retain qualified report-mode debt'
            }
            $hookPath = Join-Path $temporaryRoot '.git/hooks/post-commit'
            $lateSource = Join-Path $library 'src/.buk/late.buk'
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $hookPath) | Out-Null
            [IO.File]::WriteAllText($hookPath, "#!/bin/sh`nmkdir -p lib/fixture/src/.buk`nprintf 'module Late;' > lib/fixture/src/.buk/late.buk`n", [Text.UTF8Encoding]::new($false))
            if (-not $IsWindows) { [IO.File]::SetUnixFileMode($hookPath, [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite -bor [IO.UnixFileMode]::UserExecute) }
            Assert-HarnessRejects 'post-hook ignored numeric source' 'bukc numeric-policy failed' { Invoke-ReviewedPublish $receiptPath 'Real numeric-policy fixture' }
            $preserved = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
            $remoteTip = (Invoke-HarnessGit @('ls-remote', '--exit-code', 'origin', 'refs/heads/main')).Split("`t")[0].Trim()
            if (-not (Test-Path -LiteralPath $lateSource) -or $preserved -eq $policyIdentity.baseIdentity -or
                (Invoke-HarnessGit @('rev-parse', 'HEAD^')).Trim() -ne $policyIdentity.baseIdentity -or
                (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -ne $policyIdentity.treeIdentity -or
                $remoteTip -ne $policyIdentity.baseIdentity) { throw 'numeric-policy post-hook rejection did not preserve local commit and remote base' }
            Remove-Item -LiteralPath $lateSource
            Remove-Item -LiteralPath $hookPath
            Invoke-ReviewedPublish $receiptPath 'Retry real numeric-policy fixture'
            if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ne $preserved) { throw 'numeric-policy retry changed the publication commit' }
            Write-Host 'PASS numeric-policy harness: actual generation, receipt, ignored post-hook source rejection and exact commit retry'
        }
        Write-Host 'PASS harness-state: freshness, TRX, review identity, Git paths/modes/deletions, publication and retry'
    }
    finally {
        $script:HarnessFixture = $false
        $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $temporaryRoot $generatedParent 'buk-harness-state-*'
        if (Test-Path -LiteralPath $remoteRoot) { Remove-GeneratedDirectory $remoteRoot $generatedParent 'buk-harness-remote-*' }
    }
}
