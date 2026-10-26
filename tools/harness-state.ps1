# Harness state and evidence gates, dot-sourced by tools/buk.ps1 (the only command
# entry point): Git access, candidate identity, the S3 slot, the verified Release
# build stamp, TRX test evidence, numeric-policy evidence, tiered review evidence,
# receipt verification, rebase carry-over, publication (publish/land) and the
# slice branch flow. The Test-* functions at the end are the self-tests run by
# `buk.ps1 harness-test`.
$script:HarnessCommands = [Collections.Generic.List[object]]::new()
$script:TestEvidence = [Collections.Generic.List[object]]::new()
$script:NumericPolicyEvidence = [Collections.Generic.List[object]]::new()
# True while concurrent validation steps read the Release outputs: nobody may rebuild.
$script:RequireVerifiedBuild = $false
# Bump when the build recipe (restore/build arguments) or the stamped facts change.
$script:BuildStampSchema = 'buk.build.v3'
$script:ReceiptSchema = 'buk.validation-receipt.v3'
# The Linux lane's candidate copy is mounted here in its container.
$script:LinuxLaneRoot = '/workspace'
# Self-tests only: the test assembly path relative to the root (no project graph).
$script:TestAssemblyOverride = $null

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

# One root per invocation: a harness process runs only from inside its own
# worktree, the one whose Git top level is $script:RepositoryRoot's. Every build,
# reuse and test decision derives from that root, so another worktree's
# tools/buk.ps1 run from here would build, reuse and test that worktree while
# its caller believes it checks its own. Git decides membership, never a path
# prefix: worktrees nest inside other checkouts (.claude/worktrees/...).
function Assert-InvocationRoot([string] $Directory) {
    $own = [IO.Path]::GetFullPath((Invoke-HarnessGit @('rev-parse', '--show-toplevel')).Trim())
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    # The harness root itself must be a worktree top level, not a copy inside one.
    if (-not [string]::Equals($own, [IO.Path]::GetFullPath($script:RepositoryRoot).TrimEnd('\', '/'), $comparison)) {
        throw "this harness lives in $($script:RepositoryRoot), which is not the top level of a Git worktree (Git places it in $own); run the harness of that worktree, from inside it"
    }
    $current = $null; $where = $null
    try { $current = [IO.Path]::GetFullPath((Invoke-HarnessGit @('rev-parse', '--show-toplevel') -Root $Directory).Trim()); $where = "the worktree $current" }
    catch { $where = "no Git worktree ($($_.Exception.Message.Trim()))" }
    if ($current -and [string]::Equals($current, $own, $comparison)) { return }
    throw "this is the harness of the worktree $own, but the current directory $Directory is in $where. Run the harness of the worktree you are in, from inside it (pwsh ./tools/buk.ps1 ...), or change to $own first."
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

# ---- S3 slot ----

# One full suite at a time per clone: `validate` of a heavy profile holds the slot
# in the Git common directory, shared by every worktree of the clone. The slot
# is an exclusive operating-system handle on buk-s3-slot.lock, so it belongs to
# the holding process: only that process (with its token) releases it, and the
# operating system frees it the moment the process exits. Staleness is therefore
# "holder process gone", never wall-clock age. buk-s3-slot.json names the holder
# for waiters and `slot`; buk-s3-slot.log records every transition.
$script:S3Slots = @{}
$script:S3SlotSteps = @('release-build', 'tests', 'linux-native')

function Get-S3SlotDirectory { return [IO.Path]::GetFullPath((Invoke-HarnessGit @('rev-parse', '--path-format=absolute', '--git-common-dir')).Trim()) }
function Test-ProfileNeedsS3Slot($ProfileData) { return @($ProfileData.rootSteps | Where-Object { $_ -cin $script:S3SlotSteps }).Count -gt 0 }

function Write-S3SlotLog([string] $Directory, [string] $Text) {
    try { [IO.File]::AppendAllText((Join-Path $Directory 'buk-s3-slot.log'), ('{0} pid={1} {2}' -f [DateTimeOffset]::UtcNow.ToString('O'), $PID, $Text) + [Environment]::NewLine) } catch { }
}

# The exclusive handle, or $null while another process (or handle) holds it. Only
# a sharing or lock violation means "held" (on Windows the exact error codes;
# elsewhere the flock failure's IOException); a missing directory or any other
# I/O failure is thrown rather than waited on.
function Open-S3SlotHandle([string] $Directory) {
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { throw "the S3 slot directory does not exist: $Directory" }
    try { return [IO.File]::Open((Join-Path $Directory 'buk-s3-slot.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
    catch [IO.IOException] { if (Test-S3SlotHeldFailure $_.Exception) { return $null } else { throw } }
}

# A failed open means "held" only for a sharing or lock violation: on Windows the
# exact error codes 32/33, elsewhere the flock failure's plain IOException.
function Test-S3SlotHeldFailure([Exception] $Failure, [bool] $Windows = $IsWindows) {
    if ($Failure -isnot [IO.IOException] -or $Failure -is [IO.DirectoryNotFoundException] -or $Failure -is [IO.FileNotFoundException] -or
        $Failure -is [IO.PathTooLongException] -or $Failure -is [IO.DriveNotFoundException]) { return $false }
    return (-not $Windows) -or (($Failure.HResult -band 0xFFFF) -in @(32, 33))
}

# Windows: binds this process and every process it starts to a kill-on-close job, so
# killing a validation that holds the slot also stops its suite (dotnet test,
# testhost, profile-step children) instead of leaving it running after the slot
# frees. MSBuild node reuse is disabled first: a reusable node started inside the
# job would serve other lanes' builds and die with this process. Best-effort: a
# host that refuses nested jobs keeps the documented "stop the whole process
# tree" rule. No-op elsewhere.
function Enable-ProcessTreeKillOnExit {
    if (-not $IsWindows -or $script:ProcessTreeJob) { return }
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    try {
        if (-not ('Buk.Harness.KillOnCloseJob' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace Buk.Harness {
public static class KillOnCloseJob {
    [StructLayout(LayoutKind.Sequential)] struct Basic { public long PerProcessUserTimeLimit; public long PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize; public UIntPtr MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass; public uint SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)] struct Counters { public ulong ReadOperationCount; public ulong WriteOperationCount; public ulong OtherOperationCount; public ulong ReadTransferCount; public ulong WriteTransferCount; public ulong OtherTransferCount; }
    [StructLayout(LayoutKind.Sequential)] struct Extended { public Basic BasicLimitInformation; public Counters IoInfo; public UIntPtr ProcessMemoryLimit; public UIntPtr JobMemoryLimit; public UIntPtr PeakProcessMemoryUsed; public UIntPtr PeakJobMemoryUsed; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref Extended info, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    public static IntPtr BindCurrentProcess() {
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        Extended info = new Extended();
        info.BasicLimitInformation.LimitFlags = 0x2000;
        if (!SetInformationJobObject(job, 9, ref info, (uint)Marshal.SizeOf(typeof(Extended)))) throw new System.ComponentModel.Win32Exception();
        if (!AssignProcessToJobObject(job, GetCurrentProcess())) throw new System.ComponentModel.Win32Exception();
        return job;
    }
}
}
'@
        }
        $script:ProcessTreeJob = [Buk.Harness.KillOnCloseJob]::BindCurrentProcess()
    }
    catch { Write-Warning "the validation's process tree is not bound to a kill-on-close job ($($_.Exception.Message)); stop the whole tree to abandon it" }
}

# Best-effort writes of the informational holder record: a reader holding it open
# (a waiter, `slot`) must not fail an acquisition or a release.
function Invoke-S3SlotRecordAction([string] $Directory, [string] $Name, [scriptblock] $Action) {
    foreach ($attempt in 1..6) {
        try { & $Action; return }
        catch {
            if ($attempt -eq 6) { Write-S3SlotLog $Directory "$Name skipped: $($_.Exception.Message)"; Write-Warning "S3 slot $Name skipped (the slot itself is unaffected): $($_.Exception.Message)"; return }
            Start-Sleep -Milliseconds (40 * $attempt)
        }
    }
}

# The holder record, informational only (the handle is the authority): $null when absent or unreadable.
function Read-S3SlotHolder([string] $Directory) {
    $path = Join-Path $Directory 'buk-s3-slot.json'
    try { if (Test-Path -LiteralPath $path -PathType Leaf) { return Read-Json $path } } catch { }
    return $null
}

function Format-S3SlotHolder($Holder) {
    if ($null -eq $Holder) { return 'an unrecorded holder' }
    # ConvertFrom-Json turns the ISO stamp into a DateTime; show it as UTC, never in the local culture.
    $since = if ($Holder.acquiredUtc -is [DateTime]) { $Holder.acquiredUtc.ToUniversalTime().ToString('O') } else { "$($Holder.acquiredUtc)" }
    return "$($Holder.owner) (pid $($Holder.pid) on $($Holder.machine), worktree $($Holder.worktree), since $since)"
}

# Waits up to $WaitMinutes (0: refuse at once) for the slot and returns the holding
# slot; a process holds at most one slot per directory.
function Enter-S3Slot([string] $Owner, [int] $WaitMinutes, [string] $Directory = (Get-S3SlotDirectory), [int] $PollSeconds = 15) {
    if ("$env:DOTNET_SYSTEM_IO_DISABLEFILELOCKING" -match '^(?i:1|true)$') { throw 'the S3 slot requires operating-system file locking; unset DOTNET_SYSTEM_IO_DISABLEFILELOCKING' }
    $Directory = [IO.Path]::GetFullPath($Directory)
    if ($script:S3Slots.ContainsKey($Directory)) { throw "this process already holds the S3 slot in $Directory" }
    $deadline = [DateTime]::UtcNow.AddMinutes($WaitMinutes)
    $announced = $null
    while ($true) {
        $handle = Open-S3SlotHandle $Directory
        if ($handle) { break }
        $holder = Format-S3SlotHolder (Read-S3SlotHolder $Directory)
        if ([DateTime]::UtcNow -ge $deadline) { throw "the S3 slot is held by $holder; waited $WaitMinutes minute(s). The slot frees when its holder process exits (pwsh ./tools/buk.ps1 slot shows it)." }
        if ($holder -cne $announced) { Write-Host "S3 SLOT waiting: held by $holder"; $announced = $holder; Write-S3SlotLog $Directory "$Owner waiting for $holder" }
        Start-Sleep -Seconds $PollSeconds
    }
    $record = [ordered]@{
        schemaVersion = 'buk.s3-slot.v1'; owner = $Owner; pid = $PID; processStartUtc = (Get-Process -Id $PID).StartTime.ToUniversalTime().ToString('O')
        token = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(16)).ToLowerInvariant()
        machine = [Environment]::MachineName; worktree = $script:RepositoryRoot; acquiredUtc = [DateTimeOffset]::UtcNow.ToString('O')
    }
    Invoke-S3SlotRecordAction $Directory 'holder record' { Write-HarnessJson (Join-Path $Directory 'buk-s3-slot.json') $record }
    $slot = [pscustomobject]@{ directory = $Directory; handle = $handle; token = $record.token; owner = $Owner }
    $script:S3Slots[$Directory] = $slot
    Write-S3SlotLog $Directory "acquired by $Owner token $($record.token)"
    Write-Host "S3 SLOT acquired by $Owner (pid $PID)"
    return $slot
}

# Releases $Slot only while it is this process's current holder of its directory:
# releasing an old slot object again cannot touch a later holder or its record.
# It never throws, so a release in a finally block cannot hide the run's own failure.
function Exit-S3Slot($Slot) {
    if ($null -eq $Slot) { return }
    $current = $script:S3Slots[$Slot.directory]
    if ($null -eq $current -or -not (Test-Ordinal $current.token $Slot.token)) { Write-S3SlotLog $Slot.directory "release refused for token $($Slot.token): not the current holder"; return }
    Invoke-S3SlotRecordAction $Slot.directory 'holder record removal' {
        $holder = Read-S3SlotHolder $Slot.directory
        if ($null -ne $holder -and (Test-Ordinal $holder.token $Slot.token)) { [IO.File]::Delete((Join-Path $Slot.directory 'buk-s3-slot.json')) }
    }
    try { $Slot.handle.Dispose() } catch { }
    $script:S3Slots.Remove($Slot.directory)
    Write-S3SlotLog $Slot.directory "released by $($Slot.owner) token $($Slot.token)"
}

function Get-S3SlotStatus([string] $Directory = (Get-S3SlotDirectory)) {
    $holder = Read-S3SlotHolder $Directory
    $probe = Open-S3SlotHandle $Directory
    if ($null -eq $probe) { return "held by $(Format-S3SlotHolder $holder)" }
    $probe.Dispose()
    return 'free' + $(if ($holder) { " (last holder record: $(Format-S3SlotHolder $holder); that process has exited)" } else { '' })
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
        # MSBuild imports <project>.user automatically; like a response file, it is refused.
        if (Test-Path -LiteralPath ($project.FullName + '.user')) { throw "unsupported MSBuild user file (imported automatically): $path.user" }
        # MSBuild also imports obj/<project file>.*.props|targets; only NuGet's generated pair
        # (hashed as restore outputs) is admitted.
        $extensions = Join-Path $project.DirectoryName 'obj'
        if (Test-Path -LiteralPath $extensions -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $extensions -File -Filter "$($project.Name).*") {
                if ($file.Name -match '\.(props|targets)$' -and $file.Name -cne "$($project.Name).nuget.g.props" -and $file.Name -cne "$($project.Name).nuget.g.targets") {
                    throw "unsupported MSBuild project extension (imported automatically): $(Get-RelativePath $file.FullName)"
                }
            }
        }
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
    # NuGet also reads a NuGet.Config on the ancestor chain of each project.
    $names = @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'Directory.Solution.props', 'Directory.Solution.targets', 'NuGet.Config')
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

function Get-ReleaseTargetSuffix([string] $Rid) {
    [xml] $properties = Get-Content -LiteralPath (Join-Path $script:RepositoryRoot 'Directory.Build.props') -Raw
    $framework = @($properties.SelectNodes('//TargetFramework') | Select-Object -First 1)
    if ($framework.Count -ne 1 -or -not $framework[0].InnerText -or $framework[0].InnerText -match '[$;*?]') { throw 'unsupported Release target framework' }
    $rid = if ($Rid) { $Rid } elseif ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64' } else { throw 'unsupported Release host platform' }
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
# per-project compile inputs (content, never timestamps), all of them candidate files.
function Get-BuildInputFacts($Projects) {
    $shared = @(Get-SharedBuildInputs $Projects)
    $lockFiles = @($Projects | ForEach-Object { Get-RelativePath (Join-Path $_.directory 'packages.lock.json') })
    # Like explicit MSBuild items, an existing shared or restore input must belong to
    # the candidate: an ignored Directory.Build.props would build without being reviewed.
    $candidate = New-OrdinalSet (Get-ProspectiveTrackedFiles)
    foreach ($path in @($shared) + $lockFiles) {
        if ((Test-Path -LiteralPath (Join-Path $script:RepositoryRoot $path) -PathType Leaf) -and -not $candidate.Contains($path)) { throw "shared build or restore input is not part of the candidate (Git-ignored): $path" }
    }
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
    # Every stamped byte lies inside this worktree: a symbolic link or junction
    # under src/ or tests/ (a linked bin or obj, say) could make the build write,
    # and the tests load, another tree's outputs while every digest matched.
    $outputs = @(foreach ($directory in @('src', 'tests')) {
        $top = Get-Item -LiteralPath (Join-Path $script:RepositoryRoot $directory) -Force
        foreach ($item in @($top) + @(Get-ChildItem -LiteralPath $top.FullName -Recurse -Force)) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "linked path in the worktree (symbolic link or junction): $(Get-RelativePath $item.FullName); Release inputs and outputs must be bytes inside this worktree" }
            if (-not $item.PSIsContainer -and -not ($item.Attributes -band [IO.FileAttributes]::Hidden) -and $item.FullName.Contains($segment, [StringComparison]::OrdinalIgnoreCase)) { Get-RelativePath $item.FullName }
        }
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

function Get-TestProject {
    $tests = @(Get-BuildProjectGraph | Where-Object { $_.path -like 'tests/*' })
    if ($tests.Count -ne 1) { throw 'expected one Release test project' }
    return $tests[0]
}

function Get-TestOutputIdentity {
    return Get-TrackedContentDigest @(Get-ChildItem -LiteralPath (Get-ProjectOutputDirectory (Get-TestProject)) -File -Recurse | ForEach-Object { Get-RelativePath $_.FullName })
}

# The one test assembly a test run of this worktree may load: the Release output
# of its test project, as a full path under this root; -LinuxLane gives the same
# assembly in the Linux lane's container copy. TRX evidence must name exactly it.
function Get-TestAssemblyPath([switch] $LinuxLane) {
    $relative = if ($script:TestAssemblyOverride) { $script:TestAssemblyOverride } else {
        $project = Get-TestProject
        [IO.Path]::Combine((Get-RelativePath $project.directory), 'bin', 'Release', (Get-ReleaseTargetSuffix $(if ($LinuxLane) { 'linux-x64' })), "$($project.assembly).dll").Replace('\', '/')
    }
    if ($LinuxLane) { return "$($script:LinuxLaneRoot)/$relative" }
    return [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $relative))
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

# The single TRX reader: complete runs, exact counters/per-test outcomes and
# assembly provenance. Measurements may retain failed runs; -RequirePassing is
# the unchanged publication admission contract used by Read-TestEvidence.
# A historical assembly path is metadata; reading its TRX never loads that image.
function Read-TestRunEvidence([string[]] $Files, [string] $TestFilter, [string] $Assembly, [switch] $RequirePassing) {
    $files = @($Files | Where-Object { $_ })
    if (-not $Assembly) { throw 'test evidence needs the expected test assembly' }
    if ($files.Count -eq 0) { throw 'test run produced no fresh TRX results' }
    $executed = 0L; $passed = 0L; $failed = 0L; $skipped = 0L
    $reports = @(foreach ($file in $files) {
        try { [xml] $result = Get-Content -LiteralPath $file -Raw } catch { throw "malformed TRX result '$([IO.Path]::GetFileName($file))'" }
        $summary = $result.TestRun.ResultSummary
        $counters = $summary.Counters
        $complete = if ($RequirePassing) { @('Completed', 'Passed') } else { @('Completed', 'Passed', 'Failed') }
        if (-not $counters -or $summary.outcome -notin $complete) { throw 'TRX result is incomplete or failed' }
        foreach ($name in @('total', 'executed', 'passed', 'failed', 'error', 'aborted', 'timeout', 'notExecuted')) {
            if ($counters.$name -notmatch '^\d+$') { throw "TRX counter '$name' is missing or invalid" }
        }
        if ($RequirePassing -and ([long]$counters.executed -eq 0 -or [long]$counters.passed -ne [long]$counters.executed -or
            ([long]$counters.failed + [long]$counters.error + [long]$counters.aborted + [long]$counters.timeout) -ne 0)) {
            throw 'TRX must contain executed passing tests and no failed/error/aborted/timed-out tests'
        }
        $results = @($result.TestRun.Results.UnitTestResult)
        if ($results.Count -ne [long]$counters.total -or [long]$counters.total -ne ([long]$counters.executed + [long]$counters.notExecuted) -or
            @($results | Where-Object outcome -EQ 'NotExecuted').Count -ne [long]$counters.notExecuted -or
            @($results | Where-Object outcome -EQ 'Passed').Count -ne [long]$counters.passed -or
            @($results | Where-Object { $_.outcome -notin @('Passed', 'Failed', 'Error', 'Aborted', 'Timeout', 'NotExecuted') }).Count -gt 0 -or
            ($RequirePassing -and @($results | Where-Object { $_.outcome -notin @('Passed', 'NotExecuted') }).Count -gt 0)) { throw 'TRX test results disagree with counters' }
        foreach ($outcome in @(@('Failed', 'failed'), @('Error', 'error'), @('Aborted', 'aborted'), @('Timeout', 'timeout'))) {
            if (@($results | Where-Object outcome -EQ $outcome[0]).Count -ne [long]$counters.($outcome[1])) { throw 'TRX test results disagree with counters' }
        }
        $failures = [long]$counters.failed + [long]$counters.error + [long]$counters.aborted + [long]$counters.timeout
        if ([long]$counters.executed -eq 0 -or [long]$counters.executed -ne ([long]$counters.passed + $failures) -or
            ($summary.outcome -eq 'Passed' -and $failures -ne 0) -or
            ($summary.outcome -eq 'Failed' -and $failures -eq 0)) { throw 'TRX test results disagree with counters' }
        $definitions = @($result.TestRun.TestDefinitions.UnitTest | Where-Object { $null -ne $_ })
        if ($definitions.Count -eq 0) { throw 'TRX names no test definitions, so the tested assembly is unknown' }
        $foreign = @($definitions | ForEach-Object { "$($_.storage)" } | Where-Object { -not [string]::Equals($_, $Assembly, [StringComparison]::OrdinalIgnoreCase) } | Select-Object -Unique)
        if ($foreign.Count) { throw "TRX tests come from $($foreign[0]), not this worktree's test assembly $Assembly" }
        $defined = New-OrdinalSet @($definitions | ForEach-Object { "$($_.id)" })
        if (@($results | Where-Object { -not $defined.Contains("$($_.testId)") }).Count) { throw 'TRX results name tests without a definition' }
        $executed += [long]$counters.executed; $passed += [long]$counters.passed; $failed += $failures; $skipped += [long]$counters.notExecuted
        [ordered]@{ path = Get-RelativePath $file; sha256 = Get-FileSha256 $file; passedTests = @($results | Where-Object outcome -EQ 'Passed' | ForEach-Object testName) }
    })
    return [ordered]@{ filter = $TestFilter; assembly = $Assembly; executed = $executed; passed = $passed; failed = $failed; skipped = $skipped; reports = $reports }
}

# Publication still requires executed passing tests, no failures and the same
# report shape. Raw failed measurements never enter a receipt through this gate.
function Read-TestEvidence([string[]] $Files, [string] $TestFilter, [string] $Assembly) {
    $evidence = Read-TestRunEvidence $Files $TestFilter $Assembly -RequirePassing
    $evidence.Remove('failed')
    return $evidence
}

# Every test step carries evidence whose TRX files are unchanged and still read
# back to the recorded counts from this worktree's test assembly (the Linux
# lane's for linux-native, recomputed, never read from the receipt); Linux
# evidence also names its image and toolchain.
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
            $assembly = Get-TestAssemblyPath -LinuxLane:($step.step -ceq 'linux-native')
            if (-not $test.assembly) { throw "receipt test evidence names no test assembly (a receipt from before test-assembly provenance); validate again" }
            if (-not [string]::Equals("$($test.assembly)", $assembly, [StringComparison]::OrdinalIgnoreCase)) { throw "receipt test evidence names test assembly '$($test.assembly)', not this worktree's $assembly" }
            $actual = Read-TestEvidence $paths $test.filter $assembly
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
    if ($report.schemaVersion -cne 'buk.numeric-policy.v3' -or $report.root -cne $root -or $report.strict -isnot [bool] -or $report.strict -ne ($mode -ceq 'strict') -or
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
# Written into every review-init report stub; admission rejects a report that
# still carries it, so a generated skeleton can never pass as a review.
$script:ReviewPlaceholderMarker = 'BUK-REVIEW-PLACEHOLDER: replace this stub with the review report (keep the tree identity line)'

# RT1 floor, mirrored by development/slice-review-policy.md. This function is
# self-contained: the published definition runs alone in an isolated runspace.
# Sources, when available, come from the exact base/candidate Git blobs, never
# the attestation. Missing/ambiguous mixed-script evidence stays C.
function Get-ReviewTier([string[]] $ChangedPaths, [hashtable] $Sources) {
    $critical = '^language/|^std/|^src/Buk\.Semantics/(Projection|Imports|Hir)/|^src/Buk\.Codegen/|^src/Buk\.Backend\.Llvm/|^src/Buk\.Mir/|^lib/.*\.(toml|lock)$|^status/compiler-primitives\.json$|^development/(agent-workflow[^/]*|validation-policy|slice-review-policy|review-language-policy|buk-(stdlib-)?code-standards|fsharp-code-standards|greenfield-rules|testing-strategy)\.(md|json)$'
    # Compiler contracts/proofs and trust owners are C even outside MIR. Mixed
    # ownership-bearing binder owners stay C; ordinary feature owners stay B.
    $compilerCritical = '^src/.*(Borrow|Ownership|Relations?|TokenReach|Authority|Admission|Verif(y|ication)|Contracts?|Cache|ArtifactStore|Fingerprint|BuildIdentity|UserDataProtection|Ffi|Atomic|Concurrency|Execution|Effects|Primitives|Builtins|SemanticModel|SemanticContext|SemanticType|TypeNormalization|Specialization|SignatureBinding|PatternCoverage)\w*\.(fs|fsi)$|^src/Buk\.Semantics/(Query|ScopedRuntimeDomain|Binding/(ArgumentBinding|BodyBinding|BodyState|BoundFlow|ClosureBinding|ConstructionBinding|PlaceBinding|StorageBinding|FunctionApplications|FunctionSignatures|FunctionSummaries|ForeignExpressionBinding|FailureBinding|PatternBinding|TypeDefinitions|InterfaceBinding|ConformanceBinding|DeclarationCompletion|ExpressionInference))\.fs$|^src/Buk\.Compiler/(CompilerSession|LibraryCompilationMemo|SourceFree\w*|DependencyImports|CompilationDriver|PackageCompilation|CompilationHost|NativeBuild|NumericPolicy\w*)\.fs$|^src/Buk\.Project/Project\.fs$'
    $unsafeStd = '^lib/Std\.(Sys\.[^/]+|Platform|Runtime|Sync|Thread)/.*\.(buk|toml|lock)$|^lib/Std\.(Kernel|Memory)/src/(text|format)\.buk$'
    $measurement = @('tools/compile-scale.ps1', 'tools/generate-scale.ps1')
    # Assert-CleanTarget is shared with compiler-image publication: it is C.
    $nonGate = @('Show-Help', 'Invoke-Measure', 'Invoke-Scale', 'Get-BukMeasurementCommand', 'Assert-BukMeasurementTrace',
        'Invoke-ArtifactClean', 'Get-ReceiptReferencedNames', 'Get-TreeSize', 'Remove-TreeWithoutFollowing')
    $maskNonGate = {
        param([string] $Source)
        $errors = $null
        $ast = [Management.Automation.Language.Parser]::ParseInput($Source, [ref] $null, [ref] $errors)
        if ($errors.Count) { return $null }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $definitions = @($ast.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] }, $true) |
            Where-Object { $_.Parent -eq $ast.EndBlock -and $_.Name -cin $nonGate })
        foreach ($definition in $definitions | Sort-Object { $_.Extent.StartOffset } -Descending) {
            if (-not $seen.Add($definition.Name)) { return $null }
            $extent = $definition.Extent
            $Source = $Source.Remove($extent.StartOffset, $extent.EndOffset - $extent.StartOffset).Insert($extent.StartOffset, "<non-gate:$($definition.Name)>")
        }
        return $Source
    }
    $tier = 'A'
    foreach ($path in $ChangedPaths) {
        if ($path -cmatch '\.md$' -and $path -notmatch '^(language|std)/' -and -not ($path -match '^development/' -and $path -match $critical)) { continue }
        if ($path -match $critical -or $path -match $compilerCritical -or $path -match $unsafeStd) { return 'C' }
        if ($path -match '^tools/') {
            if ($path -cin $measurement) { continue }
            if ($path -ceq 'tools/buk.ps1' -and $Sources -and $Sources.ContainsKey($path)) {
                $change = $Sources[$path]
                if ($change.before -is [string] -and $change.after -is [string] -and $change.beforeMode -ceq $change.afterMode -and $change.beforeMode -cin @('100644', '100755')) {
                    $before = & $maskNonGate $change.before
                    $after = & $maskNonGate $change.after
                    if ($null -ne $before -and $null -ne $after -and [string]::Equals($before, $after, [StringComparison]::Ordinal)) { continue }
                }
            }
            return 'C'
        }
        if ($path -match '^lib/.*\.buk$') {
            if (-not $Sources -or -not $Sources.ContainsKey($path)) { return 'C' }
            $change = $Sources[$path]
            # Whole-file scan is conservative: comments/strings also count.
            if ($change.before -match '\b(unsafe|trusted|primitive|ffi|extern|builtin_representation|default_noop)\b' -or $change.after -match '\b(unsafe|trusted|primitive|ffi|extern|builtin_representation|default_noop)\b') { return 'C' }
            foreach ($side in @('before', 'after')) {
                $mode = $change[$side + 'Mode']
                if ($mode -ceq 'absent') { continue }
                if ($mode -cnotin @('100644', '100755') -or $change[$side] -isnot [string]) { return 'C' }
            }
            if ($change.beforeMode -ceq 'absent' -and $change.afterMode -ceq 'absent') { return 'C' }
        }
        if ($path -cnotmatch '^tests/|^roadmap/|^status/(project-state|language-capabilities|stdlib-capabilities|compiler-architecture)\.json$|^CONTEXT\.md$') { $tier = 'B' }
    }
    return $tier
}

# Exact blob sources and modes for the two content-sensitive path families.
# Complete changed paths still come from the no-renames base-to-tree diff.
function Get-ReviewChangeSources([string] $Base, [string] $Tree, [string[]] $Paths) {
    $sources = @{}
    if (-not $Tree) { return $sources }
    foreach ($path in $Paths | Where-Object { $_ -match '^tools/buk\.ps1$|^lib/.*\.buk$' }) {
        $change = @{}
        foreach ($side in @(@('before', $Base), @('after', $Tree))) {
            $entry = (Invoke-HarnessGit @('ls-tree', $side[1], '--', $path)).TrimEnd("`r", "`n")
            # A missing side is valid for an addition/deletion. An existing
            # tree/gitlink or unknown record cannot prove ordinary source.
            $change[$side[0] + 'Mode'] = if (-not $entry) { 'absent' } else { 'unsupported' }
            if ($entry -match '^(?<mode>[0-9]+) blob (?<blob>[a-f0-9]+)\t') {
                $change[$side[0] + 'Mode'] = $Matches.mode
                $change[$side[0]] = Invoke-HarnessGit @('cat-file', 'blob', $Matches.blob)
            }
        }
        $sources[$path] = $change
    }
    return $sources
}


# Syntactic function definitions a script makes in its own scope: every
# `function` statement counts except one nested in another function or in a
# script block invoked with `&` (a child scope), so top-level, statement-block,
# dot-sourced, stored and pipeline (ForEach-Object, .ForEach()) definitions all
# count. Runtime definitions (the function: provider, Invoke-Expression, a
# dot-invoked function that defines functions) are outside what an AST guard sees.
function Get-ScriptScopeFunctionDefinitions([Management.Automation.Language.Ast] $Ast) {
    foreach ($definition in $Ast.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
        $inScope = $true
        for ($node = $definition.Parent; $null -ne $node -and $node -ne $Ast; $node = $node.Parent) {
            if ($node -is [Management.Automation.Language.FunctionDefinitionAst]) { $inScope = $false; break }
            if ($node -is [Management.Automation.Language.ScriptBlockExpressionAst]) {
                $command = $node.Parent
                if ($command -is [Management.Automation.Language.CommandAst] -and $command.InvocationOperator -eq [Management.Automation.Language.TokenKind]::Ampersand -and $command.CommandElements[0] -eq $node) { $inScope = $false; break }
            }
        }
        if ($inScope) { $definition }
    }
}

# The base commit's own tier for $Paths: the one script-scope Get-ReviewTier of its
# tools/harness-state.ps1 runs in a fresh runspace, so no candidate function can
# shadow what it calls. $null only when the base has no harness file (a fixture
# repository); an unreadable base fails.
function Get-BaseReviewTier([string] $BaseIdentity, [string[]] $Paths, [hashtable] $Sources) {
    if (-not (Invoke-HarnessGit @('ls-tree', '--name-only', $BaseIdentity, '--', 'tools/harness-state.ps1')).Trim()) { return $null }
    $source = Invoke-HarnessGit @('show', "${BaseIdentity}:tools/harness-state.ps1")
    $ast = [Management.Automation.Language.Parser]::ParseInput($source, [ref] $null, [ref] $null)
    $definitions = @(@(Get-ScriptScopeFunctionDefinitions $ast).Where({ $_.Name -ieq 'Get-ReviewTier' }))
    if ($definitions.Count -ne 1) { throw "the base harness at $BaseIdentity does not define exactly one Get-ReviewTier" }
    # Older published classifiers accept only paths. Their floor still applies.
    $withSources = @($definitions[0].Parameters | Where-Object { $_.Name.VariablePath.UserPath -ceq 'Sources' }).Count -gt 0
    return Invoke-IsolatedReviewTier $definitions[0].Extent.Text $Paths "the base Get-ReviewTier at $BaseIdentity" $(if ($withSources) { $Sources } else { $null })
}

# Runs one Get-ReviewTier definition alone in a fresh runspace and admits only A, B or C.
function Invoke-IsolatedReviewTier([string] $Definition, [string[]] $Paths, [string] $Name, [hashtable] $Sources) {
    $shell = [PowerShell]::Create([Management.Automation.Runspaces.InitialSessionState]::CreateDefault2())
    try {
        $null = $shell.AddScript($Definition).AddStatement().AddCommand('Get-ReviewTier').AddArgument([string[]] @($Paths))
        if ($null -ne $Sources) { $null = $shell.AddParameter('Sources', $Sources) }
        $output = @($shell.Invoke())
        if ($shell.HadErrors -or $output.Count -ne 1) { throw "$Name failed: $(@($shell.Streams.Error) -join '; ')" }
        $tier = $output[0].psobject.BaseObject
    }
    finally { $shell.Dispose() }
    if ($tier -isnot [string] -or $tier -cnotmatch '\A[ABC]\z') { throw "$Name returned '$tier'" }
    return $tier
}

# The minimum tier is the higher of this harness's and the base commit's
# Get-ReviewTier, so a candidate cannot lower its own tier by editing the function.
function Get-EffectiveReviewTier([string] $BaseIdentity, [string[]] $Paths, [string] $TreeIdentity) {
    $sources = Get-ReviewChangeSources $BaseIdentity $TreeIdentity $Paths
    $current = Get-ReviewTier $Paths $sources
    $base = if ($BaseIdentity) { Get-BaseReviewTier $BaseIdentity $Paths $sources } else { $null }
    if ($base -and [string]::CompareOrdinal($base, $current) -gt 0) { return $base }
    return $current
}

# A nonempty report file; a final review report must name the tree it reviewed, so
# a changed or manually rebased candidate needs new reports rather than
# re-acknowledged old ones (land -Rebase carries reports over by patch identity).
function Read-ReviewReportFile([string] $Relative, [string] $Failure, [string] $TreeIdentity) {
    $path = [IO.Path]::GetFullPath((Join-Path $script:RepositoryRoot $Relative))
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { throw $Failure }
    if ([IO.File]::ReadAllText($path).Contains($script:ReviewPlaceholderMarker, [StringComparison]::Ordinal)) { throw "review report is an unfilled review-init stub: $Relative" }
    if ($TreeIdentity -and -not [IO.File]::ReadAllText($path).Contains($TreeIdentity, [StringComparison]::Ordinal)) { throw "review report does not name the candidate tree ${TreeIdentity}: $Relative" }
    return Get-FileSha256 $path
}

# ConvertFrom-Json resolves duplicate property names last-wins, so an
# attestation could carry two severities and be read as the benign one.
# Evidence JSON must name each property once, ordinally.
function Assert-NoDuplicateJsonProperties([string] $Path) {
    $stack = [Collections.Generic.Stack[Text.Json.JsonElement]]::new()
    $document = [Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($Path))
    $stack.Push($document.RootElement)
    while ($stack.Count -gt 0) {
        $element = $stack.Pop()
        if ($element.ValueKind -eq [Text.Json.JsonValueKind]::Object) {
            $seen = New-OrdinalSet @()
            foreach ($property in $element.EnumerateObject()) {
                if (-not $seen.Add($property.Name)) { throw "duplicate JSON property '$($property.Name)' in evidence: $Path" }
                $stack.Push($property.Value)
            }
        } elseif ($element.ValueKind -eq [Text.Json.JsonValueKind]::Array) {
            foreach ($item in $element.EnumerateArray()) { $stack.Push($item) }
        }
    }
    $document.Dispose()
}

# Admits a buk.review.v1 attestation for $Identity: complete changed paths, a
# declared tier at or above Get-ReviewTier, the tier's distinct clear reports
# naming the candidate tree (an optional preReview remains hash-bound), collective and per-report
# lenses, current standards and zero unresolved P1 findings, all compared
# ordinally. The returned record binds every file hash, so an identical re-read
# proves nothing changed (Assert-ReviewUnchanged).
function Read-ReviewEvidence([string] $Path, [string] $SelectedProfile, $Identity) {
    if (-not $Path) { throw 'validate requires -ReviewReport <review JSON>; obtain the candidate with the identity command' }
    $attestation = [IO.Path]::GetFullPath($Path, $script:RepositoryRoot)
    Assert-NoDuplicateJsonProperties $attestation
    $review = Read-Json $attestation
    if (-not (Test-Ordinal $review.schemaVersion 'buk.review.v1') -or -not (Test-Ordinal $review.profile $SelectedProfile)) { throw 'review schema/profile mismatch' }
    Assert-SameIdentity $Identity $review
    if (-not $review.goal) { throw 'review requires a goal' }
    $changed = @(Get-ChangedPaths $Identity.baseIdentity $Identity.treeIdentity)
    $sorted = { param($paths) $array = [string[]] @($paths); [Array]::Sort($array, [StringComparer]::Ordinal); $array -join "`0" }
    if ($changed.Count -eq 0 -or $null -eq $review.paths -or @($review.paths | Where-Object { $_ -isnot [string] }).Count -or -not (Test-Ordinal (& $sorted $review.paths) (& $sorted $changed))) {
        throw 'review paths must name the complete changed tree, including pre-existing changes and deletions'
    }
    $computed = Get-EffectiveReviewTier $Identity.baseIdentity $changed $Identity.treeIdentity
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
    if ($tier -ceq 'C') {
        $surfaces = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $reviewerSurfaces = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $review.reviews) {
            if ($entry.surface -isnot [string] -or -not $entry.surface.Trim() -or $entry.surface -cmatch '\p{C}') { throw 'tier C requires each independent review to name its surface' }
            $reviewerName = $entry.reviewer.Trim()
            $surface = $entry.surface.Trim()
            if ($reviewerSurfaces.ContainsKey($reviewerName) -and -not [string]::Equals($reviewerSurfaces[$reviewerName], $surface, [StringComparison]::OrdinalIgnoreCase)) { throw 'tier C requires one surface per independent reviewer' }
            $reviewerSurfaces[$reviewerName] = $surface
            [void] $surfaces.Add($surface)
        }
        if ($surfaces.Count -lt $minimum) { throw 'tier C requires at least 3 distinct independent review surfaces' }
    }
    $preReview = $null
    if ($null -ne $review.preReview) {
        $failure = 'optional preReview requires { reviewer, report } naming a nonempty pre-review report'
        if ($review.preReview.reviewer -isnot [string] -or -not $review.preReview.reviewer -or $review.preReview.report -isnot [string] -or -not $review.preReview.report) { throw $failure }
        $preReview = [ordered]@{ reviewer = $review.preReview.reviewer; report = $review.preReview.report; sha256 = Read-ReviewReportFile $review.preReview.report $failure }
    }
    $lenses = New-OrdinalSet @($review.reviews | ForEach-Object { @($_.lenses) })
    $required = Get-RequiredReviewLenses $changed
    foreach ($lens in $required) { if (-not $lenses.Contains($lens)) { throw "review missing required lens '$lens'" } }
    # Only P1 findings block (slice-review-policy: a P1 is wrong code, an internal
    # error or a mode disagreement). A bare string entry is a legacy finding and
    # blocks as P1; an object entry names a distinct nonempty id and severity
    # P1|P2|P3 (blocker|major|minor read as P1|P2|P3), compared ordinally like
    # every evidence string (culture-sensitive comparison would let an invisible
    # character smuggle a P1 past the gate). Non-P1 entries are bound into the
    # record, so a landing with open P2/P3s is auditable, never silent.
    if ($null -eq $review.unresolvedConfirmedFindings) { throw 'review has unresolved confirmed findings or omits their disposition' }
    $severities = New-OrdinalSet @('P1', 'P2', 'P3', 'blocker', 'major', 'minor')
    $findingIds = New-OrdinalSet @()
    $nonBlockingFindings = @(foreach ($finding in @($review.unresolvedConfirmedFindings)) {
        if ($finding -is [string]) { throw 'review has unresolved confirmed findings or omits their disposition' }
        if ($finding.id -isnot [string] -or -not $finding.id.Trim() -or -not $findingIds.Add($finding.id)) { throw 'unresolved finding requires a distinct nonempty id' }
        $severity = $finding.severity
        if ($severity -isnot [string] -or -not $severities.Contains($severity)) { throw 'unresolved finding requires severity P1, P2 or P3' }
        $normalized = if ((Test-Ordinal $severity 'P1') -or (Test-Ordinal $severity 'blocker')) { 'P1' }
            elseif ((Test-Ordinal $severity 'P2') -or (Test-Ordinal $severity 'major')) { 'P2' } else { 'P3' }
        if (Test-Ordinal $normalized 'P1') { throw 'review has unresolved P1 confirmed findings' }
        [ordered]@{ id = $finding.id; severity = $normalized }
    })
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
        $record = [ordered]@{ reviewer = $entry.reviewer; lenses = $entry.lenses; report = $entry.report; sha256 = $sha256; standards = @($entry.standards) }
        if ($null -ne $entry.surface) { $record.surface = $entry.surface }
        $record
    })
    return [ordered]@{
        tier = $tier; computedTier = $computed; goal = $review.goal; attestation = $attestation; sha256 = Get-FileSha256 $attestation
        reports = $reports; preReview = $preReview; requiredLenses = $required; requiredStandards = $standards
        unresolvedNonP1Findings = $nonBlockingFindings
    }
}

function Assert-ReviewUnchanged($Evidence, [string] $SelectedProfile, $Identity) {
    $current = Read-ReviewEvidence $Evidence.attestation $SelectedProfile $Identity
    if ((Get-JsonIdentity $current) -cne (Get-JsonIdentity $Evidence)) { throw 'review attestation, report or pre-review changed since admission' }
}

# Writes the mechanical part of a buk.review.v1 attestation for a frozen
# candidate: identities, the complete changed paths, the computed tier, the
# required standards with their current hashes, the collectively required
# lenses, and one report stub per required reviewer (each naming the tree and
# carrying the placeholder marker admission rejects). Reviewer identity,
# surface, verdict and findings start empty/pending and stay human-filled;
# the skeleton never validates as written.
function New-ReviewSkeleton($Identity, [string] $SelectedProfile, [string] $Goal, [string] $Name) {
    if (-not $SelectedProfile) { throw 'review-init requires -Profile <name>' }
    if (-not $Goal) { throw 'review-init requires a goal (-Message "<slice>: <one line>")' }
    if (-not $Name -or $Name -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]*[A-Za-z0-9_-]\z' -or $Name -cmatch '\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)') { throw 'review-init requires -SliceId <id> (starts alphanumeric; letters, digits, ., _ or -; not a device name)' }
    $directory = ".buk/reviews/$($Name.ToLowerInvariant())"
    $attestationPath = Join-Path $script:RepositoryRoot "$directory/review.json"
    if (Test-Path -LiteralPath $attestationPath) { throw "review attestation already exists: $directory/review.json (review-init never overwrites)" }
    $paths = @(Get-ChangedPaths $Identity.baseIdentity $Identity.treeIdentity)
    if ($paths.Count -eq 0) { throw 'review-init requires a frozen candidate with changed paths' }
    $tier = Get-EffectiveReviewTier $Identity.baseIdentity $paths $Identity.treeIdentity
    $minimum = $script:ReviewTierReviewers[$tier]
    $standards = @(foreach ($standard in @(Get-RequiredReviewStandards $paths)) { [ordered]@{ path = $standard; sha256 = Get-FileSha256 (Join-Path $script:RepositoryRoot $standard); applied = $true } })
    $requiredLenses = @(@(Get-RequiredReviewLenses $paths) + @('spec-alignment', 'strategic-maintainability', 'test-adequacy') | Select-Object -Unique)
    $fullDirectory = Join-Path $script:RepositoryRoot $directory
    $null = New-Item -ItemType Directory -Path $fullDirectory -Force
    $reviews = @(for ($index = 0; $index -lt $minimum; $index++) {
        $report = "$directory/report-$($index + 1).md"
        $reportPath = Join-Path $script:RepositoryRoot $report
        if (Test-Path -LiteralPath $reportPath) { throw "review report already exists: $report (review-init never overwrites)" }
        [IO.File]::WriteAllText($reportPath, "$script:ReviewPlaceholderMarker`ntreeIdentity: $($Identity.treeIdentity)`n")
        # Reviewer and surface start empty: admission rejects them until a
        # reviewer fills them (a placeholder string would pass untouched).
        $entry = [ordered]@{
            reviewer = ''
            verdict = 'pending'; report = $report; standards = $standards; lenses = $requiredLenses
        }
        if ($tier -ceq 'C') { $entry.surface = '' }
        $entry
    })
    $review = [ordered]@{
        schemaVersion = 'buk.review.v1'; profile = $SelectedProfile; goal = $Goal; tier = $tier
        baseIdentity = $Identity.baseIdentity; trackedContentDigest = $Identity.trackedContentDigest; treeIdentity = $Identity.treeIdentity
        paths = $paths; reviews = $reviews; unresolvedConfirmedFindings = @(); evidenceClaims = @()
    }
    Write-HarnessJson $attestationPath $review
    return $attestationPath
}

# New implemented/validated states and new evidence IDs in the capability ledgers
# and project features of the identity's tree, relative to its base. Both sides
# are read from Git objects, so a train can ask it for one member's position in
# the stack (base = the stack below the member, tree = the stack with it).
function Get-TruthClaims($Identity) {
    foreach ($path in @('status/language-capabilities.json', 'status/stdlib-capabilities.json', 'status/project-state.json')) {
        if (-not (Invoke-HarnessGit @('ls-tree', '--name-only', $Identity.treeIdentity, '--', $path)).Trim()) { continue }
        $current = Invoke-HarnessGit @('show', "$($Identity.treeIdentity):$path") | ConvertFrom-Json -Depth 100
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

# What a profile may validate follows from its steps:
# - with release-build and tests: every path;
# - with harness-self-test but no build and tests (foundation): every path except
#   compiler, test, Std or dogfood source, a build/restore definition and the
#   primitive inventory (a test input); Markdown there is allowed;
# - with neither (docs): only docs-eligible paths (Test-DocsPath) under the
#   buk-docs-paths list published at $RulesCommit (the candidate base, which is
#   origin/main when landing), so the candidate's own edit of the list never
#   widens its eligibility. Renames count at both paths (Get-ChangedPaths).
function Assert-ProfileCoversChanges([string] $ProfileName, $ProfileData, [string[]] $Changed, [string] $RulesCommit) {
    $steps = New-OrdinalSet $ProfileData.rootSteps
    if ($steps.Contains('release-build') -and $steps.Contains('tests')) { return }
    $build = @($Changed | Where-Object { ($_ -match '^(src|tests|lib|dogfood)/' -and $_ -notmatch '\.md$') -or $_ -match '(^|/)(Directory\.Build\.[^/]+|Directory\.Packages\.props|packages\.lock\.json)$|^(global\.json|Buk\.sln|NuGet\.Config|status/compiler-primitives\.json)$' })
    if ($build.Count) { throw "profile '$ProfileName' lacks the release-build and tests steps its changed build inputs require: $(@($build | Select-Object -First 5) -join ', ')" }
    if ($steps.Contains('harness-self-test')) { return }
    if (-not $RulesCommit) { throw "profile '$ProfileName' needs the published buk-docs-paths list, but no base commit was given" }
    $rules = Get-PublishedPathRules $RulesCommit 'buk-docs-paths'
    $ineligible = @($Changed | Where-Object { -not (Test-DocsPath $_ $rules) })
    if ($ineligible.Count) { throw "profile '$ProfileName' runs no build, test or harness self-test, so every changed path must be docs-eligible under the buk-docs-paths list at ${RulesCommit}; not eligible: $(@($ineligible | Select-Object -First 5) -join ', ')" }
}

# The profile run a receipt (slice or train) records: its profile is known and
# unchanged, its results are exactly that profile's steps and all passed, and
# the toolchain is unchanged. Returns the profile definition.
function Assert-ReceiptProfileRun($Receipt) {
    $profileData = (Read-Profiles).profiles.($Receipt.profile)
    if ($null -eq $profileData -or $Receipt.profileIdentity -cne (Get-JsonIdentity $profileData)) { throw 'receipt profile is unknown or changed' }
    if ((Get-JsonIdentity @($Receipt.results.step)) -cne (Get-JsonIdentity @($profileData.rootSteps)) -or @($Receipt.results | Where-Object result -CNE 'passed').Count -gt 0) {
        throw 'receipt does not contain the exact successful profile steps'
    }
    if ($Receipt.toolchainIdentity -cne (Get-JsonIdentity (Get-ToolchainReceipt))) { throw 'receipt toolchain changed' }
    return $profileData
}

# Receipt verification shared by publish and land: exact successful steps of the
# unchanged profile, unchanged toolchain, intact TRX and numeric-policy evidence,
# an unchanged review re-admitted against the receipt identity, and executed
# evidence for every new truth claim.
function Assert-PublishableReceipt($Receipt) {
    if ($Receipt.schemaVersion -cne $script:ReceiptSchema -or $Receipt.result -cne 'passed') { throw "publication requires a passing $($script:ReceiptSchema) receipt" }
    $profileData = Assert-ReceiptProfileRun $Receipt
    Assert-ProfileCoversChanges $Receipt.profile $profileData @(Get-ChangedPaths $Receipt.baseIdentity $Receipt.treeIdentity) $Receipt.baseIdentity
    Assert-ReceiptTestEvidence $Receipt.results
    Assert-ReceiptNumericPolicyEvidence $Receipt.profile $Receipt.results $Receipt.baseIdentity
    $explanation = Assert-ReceiptCarryOver $Receipt
    Assert-ReviewUnchanged $Receipt.review $Receipt.profile (Get-ReceiptReviewedIdentity $Receipt)
    Assert-TruthEvidence $Receipt $Receipt.review $Receipt.results
    Write-Host "RECEIPT accepted: $explanation"
}

# ---- Carry-over across a rebase (land -Rebase) ----

# Steps land reruns on the rebased tree when the evidence carries over.
$script:CarryOverRerunSteps = @('truth', 'architecture', 'diff-check')

# Exact identity of a candidate's change: SHA-256 of the raw base-to-tree diff
# (paths, modes and blob IDs; no rename detection). It is a function of (base,
# tree), which an attestation already binds, and it is equal for a rebased
# candidate exactly when the same paths change from the same content to the
# same content.
function Get-PatchIdentity([string] $Base, [string] $Tree) {
    $raw = Invoke-HarnessGit @('diff-tree', '-r', '--no-renames', '--no-abbrev', '-z', $Base, $Tree)
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($raw))).ToLowerInvariant()
}

# The path lists that development/validation-policy.md owns, each one fenced
# block: buk-inert-paths (evidence carry-over) and buk-docs-paths (the docs
# profile's eligible paths).
$script:PolicyPathBlocks = @('buk-inert-paths', 'buk-docs-paths')

# The rules of the one fenced $Block block: lines "+ <regex>" include and
# "- <regex>" exclude; patterns are anchored and case-sensitive.
function ConvertFrom-PathRuleBlock([string] $Text, [string] $Block, [string] $Source) {
    if ($Block -cnotin $script:PolicyPathBlocks) { throw "unknown policy path block '$Block'" }
    $blocks = [regex]::Matches($Text, '(?m)^```' + [regex]::Escape($Block) + '[ \t]*\r?\n(?<body>(?:(?!```).*\r?\n)*?)```[ \t]*\r?$')
    if ($blocks.Count -ne 1) { throw "$Source must contain exactly one $Block block" }
    $include = [Collections.Generic.List[string]]::new(); $exclude = [Collections.Generic.List[string]]::new()
    foreach ($line in ($blocks[0].Groups['body'].Value -split '\r?\n')) {
        $text = $line.Trim()
        if (-not $text -or $text.StartsWith('#')) { continue }
        if ($text -cnotmatch '\A(?<sign>[+-]) (?<pattern>\^\S*\$?)\z') { throw "$Source $Block line is not '+ ^regex' or '- ^regex': $text" }
        try { $null = [regex]::new($Matches.pattern) } catch { throw "$Source $Block pattern is invalid: $($Matches.pattern)" }
        if ($Matches.sign -ceq '+') { $include.Add($Matches.pattern) } else { $exclude.Add($Matches.pattern) }
    }
    if ($include.Count -eq 0) { throw "$Source $Block block includes no path" }
    return [pscustomobject]@{ include = @($include); exclude = @($exclude) }
}

# The published rules: development/validation-policy.md at $Commit (origin/main,
# or a base on it), never the candidate's own edit of the list.
function Get-PublishedPathRules([string] $Commit, [string] $Block) {
    $relative = 'development/validation-policy.md'
    try { $text = Invoke-HarnessGit @('show', "${Commit}:$relative") } catch { throw "the $Block list is unreadable at ${Commit}: $relative" }
    return ConvertFrom-PathRuleBlock $text $Block "$relative at $Commit"
}

# Rule match shared by both lists: an include matches (case-sensitive) and no
# exclude does (ignoring case, so a case variant of an excluded file, which a
# case-insensitive checkout would write over that file, stays excluded).
function Test-PathRules([string] $Path, $Rules) {
    if (@($Rules.exclude | Where-Object { $Path -imatch $_ }).Count) { return $false }
    return @($Rules.include | Where-Object { $Path -cmatch $_ }).Count -gt 0
}

# Inert: a Markdown path the rules include and do not exclude. The floor holds
# whatever the list says: only .md paths, and never the list's own owner.
function Test-InertPath([string] $Path, $Rules) {
    if ($Path -cnotmatch '\.md\z' -or $Path -ceq 'development/validation-policy.md') { return $false }
    return Test-PathRules $Path $Rules
}

# Docs-eligible: a Markdown path the buk-docs-paths rules include and do not
# exclude. The floor holds whatever the list says: only .md paths, never the
# policy file, and nothing under a directory that builds, tests, gates or agent
# configuration read (compared ignoring case, so a case variant cannot pass).
function Test-DocsPath([string] $Path, $Rules) {
    if ($Path -cnotmatch '\.md\z' -or $Path -imatch '\A(development/validation-policy\.md\z|(status|tools|src|tests|lib|dogfood|\.claude|\.agents)/)') { return $false }
    return Test-PathRules $Path $Rules
}

function Get-NonInertPaths([string] $From, [string] $To, [string] $RulesCommit) {
    $rules = Get-PublishedPathRules $RulesCommit 'buk-inert-paths'
    return @(Get-ChangedPaths $From $To | Where-Object { -not (Test-InertPath $_ $rules) })
}

# Slice paths that upstream paths collide with: equal ignoring case, or one a
# directory prefix of the other.
function Get-OverlappingPaths([string[]] $Slice, [string[]] $Upstream) {
    $comparison = [StringComparison]::OrdinalIgnoreCase
    foreach ($path in $Slice) {
        foreach ($other in $Upstream) {
            if ([string]::Equals($path, $other, $comparison) -or $path.StartsWith($other + '/', $comparison) -or $other.StartsWith($path + '/', $comparison)) { $path; break }
        }
    }
}

# Receipt identities a carry-over chain always compares against: the identity the
# reviews named, and the (base, tree) the executed evidence ran on.
function Get-ReceiptReviewedIdentity($Receipt) {
    $source = if ($null -ne $Receipt.carryOver) { $Receipt.carryOver.review.reviewedIdentity } else { $Receipt }
    return [ordered]@{ baseIdentity = $source.baseIdentity; trackedContentDigest = $source.trackedContentDigest; treeIdentity = $source.treeIdentity }
}

function Get-ReceiptEvidenceIdentity($Receipt) {
    $source = if ($null -ne $Receipt.carryOver -and (Test-Ordinal $Receipt.carryOver.evidence.rule 'inert-upstream')) { $Receipt.carryOver.evidence.evidenceIdentity } else { $Receipt }
    return [ordered]@{ baseIdentity = $source.baseIdentity; treeIdentity = $source.treeIdentity }
}

# Review carry-over, path part (checked before any rebase): the reviewed base is
# an ancestor of $Base and the upstream commits since it touch no slice path.
function Assert-ReviewCarryOverPaths($Reviewed, [string] $Base) {
    foreach ($field in @('baseIdentity', 'trackedContentDigest', 'treeIdentity')) { if ($Reviewed.$field -isnot [string] -or -not $Reviewed.$field) { throw "review carry-over refused: the reviewed identity lacks $field" } }
    try { $null = Invoke-HarnessGit @('merge-base', '--is-ancestor', $Reviewed.baseIdentity, $Base) }
    catch { throw "review carry-over refused: reviewed base $($Reviewed.baseIdentity) is not an ancestor of $Base (origin/main history changed)" }
    $slice = @(Get-ChangedPaths $Reviewed.baseIdentity $Reviewed.treeIdentity)
    $upstream = @(Get-ChangedPaths $Reviewed.baseIdentity $Base)
    $overlap = @(Get-OverlappingPaths $slice $upstream)
    if ($overlap.Count) {
        throw "review carry-over refused: upstream commits since the reviewed base changed slice paths ($(@($overlap | Select-Object -First 5) -join ', ')); rebase manually, have the reviewers recheck the new identity, and validate again"
    }
    return , $upstream
}

# Full review carry-over from $Reviewed to the candidate ($Base, $Tree): the path
# rule plus an equal patch identity.
function Assert-ReviewCarryOver($Reviewed, [string] $Base, [string] $Tree) {
    $upstream = Assert-ReviewCarryOverPaths $Reviewed $Base
    $patch = Get-PatchIdentity $Reviewed.baseIdentity $Reviewed.treeIdentity
    if ($patch -cne (Get-PatchIdentity $Base $Tree)) { throw "review carry-over refused: the candidate's patch identity differs from the reviewed patch identity $patch" }
    return [ordered]@{ patchIdentity = $patch; upstreamPaths = $upstream.Count }
}

# Verifies a receipt's carry-over record and returns why the receipt is admitted.
# Fresh receipts carry nothing; a carried receipt proves its review rule
# (patch-identity) and its evidence rule (inert-upstream: every path differing
# from the evidence tree is inert under the receipt base's published list, and
# exactly the rerun steps are fresh; rerun: the whole profile ran on this tree).
function Assert-ReceiptCarryOver($Receipt) {
    $executions = @($Receipt.results | ForEach-Object { $_.execution } | Where-Object { $_ -cin @('carried', 'carry-over-rerun') })
    $carry = $Receipt.carryOver
    if ($null -eq $carry) {
        if ($executions.Count) { throw 'receipt without a carryOver record contains carried step results' }
        return "fresh S3 of tree $($Receipt.treeIdentity)"
    }
    if (-not (Test-Ordinal $carry.review.rule 'patch-identity')) { throw "carry-over refused: unknown review rule '$($carry.review.rule)'" }
    $reviewed = Get-ReceiptReviewedIdentity $Receipt
    $proof = Assert-ReviewCarryOver $reviewed $Receipt.baseIdentity $Receipt.treeIdentity
    if (-not (Test-Ordinal $carry.review.patchIdentity $proof.patchIdentity)) { throw "carry-over refused: the recorded patch identity is not the reviewed patch identity $($proof.patchIdentity)" }
    $reviewText = "review carried by patch identity $($proof.patchIdentity) from reviewed tree $($reviewed.treeIdentity) (upstream changed $($proof.upstreamPaths) path(s), none in the slice)"
    $evidence = $carry.evidence
    if (Test-Ordinal $evidence.rule 'inert-upstream') {
        $from = $evidence.evidenceIdentity.treeIdentity
        if ($from -isnot [string] -or -not $from) { throw 'carry-over refused: the evidence identity is missing' }
        $nonInert = @(Get-NonInertPaths $from $Receipt.treeIdentity $Receipt.baseIdentity)
        if ($nonInert.Count) { throw "carry-over refused: non-inert paths differ from the tree the evidence ran on: $(@($nonInert | Select-Object -First 5) -join ', ')" }
        foreach ($result in @($Receipt.results)) {
            $expected = if ($result.step -cin $script:CarryOverRerunSteps) { 'carry-over-rerun' } else { 'carried' }
            if (-not (Test-Ordinal $result.execution $expected)) { throw "carry-over refused: step '$($result.step)' must be $expected under inert-upstream evidence carry-over" }
        }
        $rerun = @($Receipt.results | Where-Object { $_.execution -ceq 'carry-over-rerun' } | ForEach-Object step)
        return "$reviewText; evidence carried from tree $from ($(@(Get-ChangedPaths $from $Receipt.treeIdentity).Count) differing path(s), all inert); reran $(if ($rerun.Count) { $rerun -join ', ' } else { 'nothing' }) on this tree"
    }
    if (Test-Ordinal $evidence.rule 'rerun') {
        if (-not (Test-Ordinal $evidence.evidenceIdentity.baseIdentity $Receipt.baseIdentity) -or -not (Test-Ordinal $evidence.evidenceIdentity.treeIdentity $Receipt.treeIdentity) -or $executions.Count) {
            throw 'carry-over refused: rerun evidence must come from a full run of this tree'
        }
        return "$reviewText; full profile rerun on tree $($Receipt.treeIdentity)"
    }
    throw "carry-over refused: unknown evidence rule '$($evidence.rule)'"
}

function Set-RecordField($Record, [string] $Name, $Value) {
    if ($Record -is [Collections.IDictionary]) { $Record[$Name] = $Value } else { $Record | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }
}

# Runs `tools/buk.ps1 <arguments>` of the worktree $Root in a fresh pwsh whose
# working directory is $Root, as the one-root rule requires; returns its exit
# code. Every harness hand-off to another harness process goes through it (or,
# for a concurrent profile step, sets the same working directory).
function Invoke-HarnessProcess([string] $Root, [string[]] $Arguments) {
    Push-Location -LiteralPath $Root
    try {
        & (Get-Process -Id $PID).Path -NoProfile -NonInteractive -File (Join-Path $Root 'tools/buk.ps1') @Arguments | Out-Host
        return $LASTEXITCODE
    }
    finally { Pop-Location }
}

# The process that continues a landing after land -Rebase rebased the branch: a
# fresh harness process of the rebased tree, so the rerun, the receipt admission
# and the push run the gates of the origin/main being landed on, never the
# pre-rebase harness still loaded here. Self-tests substitute an in-process call.
function Get-LandContinuationArguments([string] $ReceiptPath) {
    return @('land', '-Rebase', '-Receipt', [IO.Path]::GetFullPath($ReceiptPath, $script:RepositoryRoot), '-WaitMinutes', "$($script:SlotWaitMinutes)")
}
$script:LandContinuation = {
    param([string] $ReceiptPath, [string] $PreRebaseHead)
    $exitCode = Invoke-HarnessProcess $script:RepositoryRoot @(Get-LandContinuationArguments $ReceiptPath)
    if ($exitCode -ne 0) { throw "the landing continuation in the rebased tree failed (exit $exitCode); the branch stays rebased. Fix the cause and rerun land -Rebase -Receipt $ReceiptPath, or restore the pre-rebase branch with git reset --hard $PreRebaseHead" }
}

# Rebase stage of land -Rebase. It returns the receipt to land in this process:
# the given one when HEAD is its candidate on the current origin/main, or a new
# carry-over receipt when HEAD is an already rebased, carried candidate of its
# reviewed patch on the current origin/main (a continuation or a resumed land).
# Otherwise it rebases HEAD onto origin/main (review paths checked first; a
# conflict aborts; a failed carry-over proof resets the branch), hands the rest
# of the landing to $script:LandContinuation and returns $null.
function Invoke-RebaseStage([string] $ReceiptPath, $Receipt, [string] $Remote, [string] $Branch) {
    if (-not (Test-Ordinal $Receipt.schemaVersion $script:ReceiptSchema) -or -not (Test-Ordinal $Receipt.result 'passed')) { throw "land -Rebase requires a passing $($script:ReceiptSchema) receipt" }
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $headTree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
    $reviewed = Get-ReceiptReviewedIdentity $Receipt
    $isCandidate = $headTree -ceq $Receipt.treeIdentity -and (Test-GitReference "$($Receipt.baseIdentity)^{commit}") -and
        (Invoke-HarnessGit @('merge-base', 'HEAD', $Receipt.baseIdentity)).Trim() -ceq $Receipt.baseIdentity
    if ($isCandidate) {
        if ($Receipt.baseIdentity -ceq $Remote) { return $ReceiptPath }
        Assert-PublishableReceipt $Receipt
        $from = $Receipt.baseIdentity
    }
    else {
        $from = (Invoke-HarnessGit @('merge-base', 'HEAD', $Remote)).Trim()
        try { $null = Assert-ReviewCarryOver $reviewed $from $headTree }
        catch { throw "land -Rebase: HEAD is neither the receipt candidate nor a rebased carry-over of its reviewed patch ($($_.Exception.Message))" }
        if ($from -ceq $Remote) { Assert-LinearSliceHistory $from; return New-CarryOverReceipt $Receipt }
    }
    Assert-LinearSliceHistory $from
    $upstream = Assert-ReviewCarryOverPaths $reviewed $Remote
    Write-Host "REBASE $Branch from $head onto origin/main $Remote ($($upstream.Count) upstream path(s) since the reviewed base, none in the slice)"
    try { $null = Invoke-HarnessGit @('rebase', '--no-autostash', '--no-update-refs', '--no-autosquash', '--onto', $Remote, $from) }
    catch {
        $reason = $_.Exception.Message
        try { $null = Invoke-HarnessGit @('rebase', '--abort') } catch { }
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $head -or (Get-CurrentBranch) -cne $Branch -or -not (Test-CleanWorktree)) {
            throw "rebase onto $Remote failed and its abort did not restore $Branch at $head; inspect the worktree. $reason"
        }
        throw "rebase onto origin/main $Remote conflicted; aborted with no change. Rebase manually, have the reviewers recheck the new identity, and validate again. $reason"
    }
    try {
        $proof = Assert-ReviewCarryOver $reviewed $Remote (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
        Assert-ReviewUnchanged $Receipt.review $Receipt.profile $reviewed
    }
    catch {
        $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', $head)
        throw "$($_.Exception.Message) (the rebase was undone; $Branch is unchanged at $head)"
    }
    Write-Host "REBASED $Branch onto $Remote (patch identity $($proof.patchIdentity)); the landing continues in a harness process of the rebased tree. If it fails, the branch stays rebased: fix the cause and rerun land -Rebase -Receipt $ReceiptPath (git reset --hard $head restores the pre-rebase branch)."
    # Killing this land must also stop a continuation that reruns the profile.
    Enable-ProcessTreeKillOnExit
    & $script:LandContinuation $ReceiptPath $head
    return $null
}

# land -Rebase carries a review only over linear slice history: a merge commit
# between the base and HEAD would land a merge on main.
function Assert-LinearSliceHistory([string] $Base) {
    $merges = @((Invoke-HarnessGit @('rev-list', '--min-parents=2', "$Base..HEAD")).Split("`n", [StringSplitOptions]::RemoveEmptyEntries))
    if ($merges.Count) { throw "land -Rebase requires linear slice history; merge commit $($merges[0].Trim()) is between $Base and HEAD (rebase instead of merging origin/main)" }
}

# Receipt of the rebased candidate HEAD on origin/main, built by this (rebased)
# harness: the review carries over by patch identity; the evidence carries over
# when every path differing from the evidence tree is inert (only the cheap steps
# rerun), otherwise the full profile reruns here with the carried review.
function New-CarryOverReceipt($Receipt) {
    $identity = Get-CandidateIdentity
    $reviewed = Get-ReceiptReviewedIdentity $Receipt
    $evidence = Get-ReceiptEvidenceIdentity $Receipt
    $proof = Assert-ReviewCarryOver $reviewed $identity.baseIdentity $identity.treeIdentity
    Assert-ReviewUnchanged $Receipt.review $Receipt.profile $reviewed
    $carry = [ordered]@{
        fromReceipt = [ordered]@{ baseIdentity = $Receipt.baseIdentity; treeIdentity = $Receipt.treeIdentity }
        review = [ordered]@{ rule = 'patch-identity'; reviewedIdentity = $reviewed; patchIdentity = $proof.patchIdentity; upstreamPaths = $proof.upstreamPaths }
    }
    $profileData = (Read-Profiles).profiles.($Receipt.profile)
    $nonInert = @(Get-NonInertPaths $evidence.treeIdentity $identity.treeIdentity $identity.baseIdentity)
    if ($nonInert.Count -eq 0 -and $null -ne $profileData -and (Get-JsonIdentity $profileData) -ceq $Receipt.profileIdentity) {
        $carry.evidence = [ordered]@{ rule = 'inert-upstream'; evidenceIdentity = $evidence; differingPaths = @(Get-ChangedPaths $evidence.treeIdentity $identity.treeIdentity) }
        Write-Host "EVIDENCE carried from tree $($evidence.treeIdentity): every differing path is inert"
        return Write-CarriedEvidenceReceipt $Receipt $identity $carry $profileData
    }
    Write-Host "EVIDENCE rerun on the rebased tree: $(if ($nonInert.Count) { "non-inert paths $(@($nonInert | Select-Object -First 5) -join ', ')" } else { 'the profile changed' })"
    $carry.evidence = [ordered]@{ rule = 'rerun'; evidenceIdentity = [ordered]@{ baseIdentity = $identity.baseIdentity; treeIdentity = $identity.treeIdentity }; nonInertPaths = $nonInert }
    return Invoke-Profile $Receipt.profile '' $carry $Receipt.review
}

# Inert-upstream carry-over receipt: the rerun steps run fresh on the rebased
# tree; every other step keeps its recorded evidence (marked carried).
function Write-CarriedEvidenceReceipt($Receipt, $Identity, $CarryOver, $ProfileData) {
    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $fresh = @{}
    foreach ($step in @($ProfileData.rootSteps | Where-Object { $_ -cin $script:CarryOverRerunSteps })) {
        $record = & $script:ProfileRunner.run $step $Receipt.profile $ProfileData.numericPolicyMode
        Set-RecordField $record 'execution' 'carry-over-rerun'
        $fresh[$step] = $record
    }
    Assert-SameIdentity $Identity (Get-CandidateIdentity)
    $results = @(foreach ($step in $ProfileData.rootSteps) {
        if ($fresh.ContainsKey($step)) { $fresh[$step]; continue }
        $old = @($Receipt.results | Where-Object { $_.step -ceq $step })
        if ($old.Count -ne 1) { throw "carried receipt lacks the step '$step'" }
        Set-RecordField $old[0] 'execution' 'carried'
        $old[0]
    })
    $path = Join-Path $script:RepositoryRoot ".buk/receipts/$($Receipt.profile)/$($Identity.baseIdentity)-$($Identity.trackedContentDigest).json"
    Write-HarnessJson $path ([ordered]@{
        schemaVersion = $script:ReceiptSchema; result = 'passed'; profile = $Receipt.profile; profileIdentity = $Receipt.profileIdentity
        baseIdentity = $Identity.baseIdentity; trackedContentDigest = $Identity.trackedContentDigest; treeIdentity = $Identity.treeIdentity
        review = $Receipt.review; carryOver = $CarryOver; toolchain = $Receipt.toolchain; toolchainIdentity = $Receipt.toolchainIdentity; results = $results
        startedUtc = $startedUtc; completedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    })
    Write-Host "RECEIPT $path (carried over)"
    return $path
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

# Push of the slice branch ref: a fast-forward, or, when the remote copy is an
# earlier version of this slice (its tree is one of $ReplaceableTrees), a lease
# pinned to exactly that remote commit, so no other push is ever overwritten.
function Get-SliceBranchPush([string] $Branch, [string] $Head, [string[]] $ReplaceableTrees) {
    $tip = Get-RemoteTip "refs/heads/$Branch"
    if ($tip -and $tip -cne $Head -and @($ReplaceableTrees).Count) {
        $tipTree = try { (Invoke-HarnessGit @('rev-parse', '--verify', '--quiet', "$tip^{tree}")).Trim() } catch { $null }
        if ($tipTree -and $tipTree -cin @($ReplaceableTrees)) { return @('push', "--force-with-lease=refs/heads/${Branch}:$tip", 'origin', "${Head}:refs/heads/$Branch") }
    }
    return @('push', 'origin', "${Head}:refs/heads/$Branch")
}

# Validated slice landing: fast-forwards origin/main to the committed slice. It
# requires a clean named non-main branch whose merge-base with freshly fetched
# origin/main is the receipt base and equals origin/main, HEAD^{tree} equal to
# the receipt tree, the receipt digest and the same receipt checks as publish.
# With -Rebase, Invoke-RebaseStage first absorbs an advanced origin/main (the
# landing then continues in a harness process of the rebased tree). It pushes the
# branch ref (so its pull request is marked merged; after -Rebase the remote copy
# of an earlier version of the slice is replaced by lease), then HEAD to main,
# never forcing main. A retry after an unconfirmed push reports the landing.
function Invoke-SliceLand([string] $ReceiptPath, [switch] $Rebase) {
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
    $replaceable = @()
    if ($Rebase) {
        $replaceable = @($receipt.treeIdentity, (Get-ReceiptReviewedIdentity $receipt).treeIdentity)
        $ReceiptPath = Invoke-RebaseStage $ReceiptPath $receipt $remote $branch
        if (-not $ReceiptPath) { return }
        $receipt = Read-Json $ReceiptPath
        $remote = Update-OriginMain
        $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $headTree = (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim()
        if ($receipt.baseIdentity -cne $remote) { throw "origin/main advanced again to $remote while the carry-over ran; run land -Rebase -Receipt $ReceiptPath" }
    }
    elseif ($receipt.baseIdentity -cne $remote) {
        throw "origin/main advanced to $remote since receipt base $($receipt.baseIdentity); run land -Rebase -Receipt <receipt> (the review carries over when upstream touched no slice path; the evidence carries over when every upstream path is inert), or rebase manually, repeat the tier-appropriate review for the rebased candidate, revalidate, then land the new receipt (never force)"
    }
    if ((Invoke-HarnessGit @('merge-base', 'HEAD', $remote)).Trim() -cne $remote) { throw 'land requires HEAD to descend from origin/main (fast-forward only)' }
    if ($headTree -cne $receipt.treeIdentity) { throw 'landing tree differs from the reviewed receipt tree' }
    if ((Get-TrackedContentDigest) -cne $receipt.trackedContentDigest) { throw 'landing content differs from the reviewed receipt' }
    Assert-PublishableReceipt $receipt
    # Receipt verification can execute the compiler; the candidate must be unchanged.
    Assert-SameIdentity $receipt (Get-CandidateIdentity)
    if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $head) { throw 'HEAD moved during landing verification' }
    try { $null = Invoke-HarnessGit (Get-SliceBranchPush $branch $head $replaceable) }
    catch { throw "the slice branch push was rejected, so main was not updated. If you rebased the branch by hand, update its remote copy explicitly (git push --force-with-lease origin HEAD:refs/heads/$branch) and retry land. $($_.Exception.Message)" }
    Push-VerifiedMain $head "landing of $head is unconfirmed. Retry land with the receipt $ReceiptPath after resolving the transport/remote condition."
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
    $tree = Get-ProspectiveTree
    return [ordered]@{ remoteMain = $remote; base = $base; tree = $tree; paths = @(Get-ChangedPaths $base $tree) }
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
    $tier = Get-EffectiveReviewTier $changes.base $changes.paths $changes.tree
    $reviewers = @{ A = 'one independent reviewer'; B = 'one independent reviewer'; C = 'three independent reviewers on distinct surfaces' }[$tier]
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

# Commit of $Tree plus added blobs (file mode $Mode), built in a private index (worktree untouched).
function New-FixtureTree([string] $Tree, [hashtable] $Add = @{}, [string[]] $Remove = @(), [string] $Mode = '100644') {
    $index = Join-Path $script:RepositoryRoot ('.buk/fixture-index-' + [guid]::NewGuid().ToString('N'))
    try {
        if ($Tree) { $null = Invoke-HarnessGit @('read-tree', $Tree) $index } else { $null = Invoke-HarnessGit @('read-tree', '--empty') $index }
        foreach ($path in $Remove) { $null = Invoke-HarnessGit @('update-index', '--force-remove', $path) $index }
        foreach ($entry in $Add.GetEnumerator()) {
            $content = Set-FixtureFile ('.buk/fixture-blob-' + [guid]::NewGuid().ToString('N')) $entry.Value
            $blob = (Invoke-HarnessGit @('hash-object', '-w', $content)).Trim()
            Remove-Item -LiteralPath $content
            $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "$Mode,$blob,$($entry.Key)") $index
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
                reviewer = $Reviewers[$index]; surface = "fixture-surface-$index"; verdict = 'clear'; report = "$directory/report-$index.md"; standards = $standards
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
            @{ file = 'src/Directory.Build.rsp'; content = '-p:DefineConstants=HIDDEN'; expected = 'unsupported MSBuild response file' },
            @{ file = 'src/NuGet.Config'; content = '<configuration />'; changes = 'restoreInputIdentity' }
        )) {
            $path = Set-FixtureFile $case.file $case.content
            if ($case.expected) { Assert-HarnessRejects $case.file $case.expected { Get-BuildInputFacts @(Get-BuildProjectGraph) } }
            elseif ((& $inputOf $case.changes) -ceq $input[$case.changes]) { throw "$($case.file) escaped $($case.changes)" }
            Remove-Item -LiteralPath $path
        }
        $null = Set-FixtureFile 'Directory.Build.props' '<Project><Import Project="extra.props" /></Project>'
        Assert-HarnessRejects 'shared import' 'unsupported shared MSBuild behavior' { Get-BuildInputFacts @(Get-BuildProjectGraph) }
        $null = Set-FixtureFile 'Directory.Build.props' '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
        # Automatic project extension imports other than NuGet's are refused.
        foreach ($name in @('A.fsproj.injected.props', 'A.fsproj.injected.targets')) {
            $extension = Set-FixtureFile "src/A/obj/$name" '<Project><PropertyGroup><DefineConstants>INJECTED</DefineConstants></PropertyGroup></Project>'
            Assert-HarnessRejects "project extension $name" "unsupported MSBuild project extension (imported automatically): src/A/obj/$name" { Get-BuildProjectGraph }
            Remove-Item -LiteralPath $extension
        }
        $nuget = Set-FixtureFile 'src/A/obj/A.fsproj.nuget.g.props' '<Project />'
        $null = Get-BuildProjectGraph
        Remove-Item -LiteralPath $nuget
        # An auto-imported project user file is refused, tracked or ignored.
        $user = Set-FixtureFile 'src/A/A.fsproj.user' '<Project><PropertyGroup><DefineConstants>INJECTED</DefineConstants></PropertyGroup></Project>'
        Assert-HarnessRejects 'project user file' 'unsupported MSBuild user file (imported automatically): src/A/A.fsproj.user' { Get-BuildProjectGraph }
        Remove-Item -LiteralPath $user
        # Ignored shared and restore inputs would build without being reviewed.
        foreach ($case in @(@('src/Directory.Build.props', '<Project />'), @('src/A/packages.lock.json', '{}'), @('global.json', '{}'), @('NuGet.Config', '<configuration />'), @('src/NuGet.Config', '<configuration />'))) {
            $exclude = Set-FixtureFile '.git/info/exclude' "$($case[0])`n"
            $path = Set-FixtureFile $case[0] $case[1]
            Assert-HarnessRejects "ignored $($case[0])" "shared build or restore input is not part of the candidate (Git-ignored): $($case[0])" { Get-BuildInputFacts @(Get-BuildProjectGraph) }
            Remove-Item -LiteralPath $exclude
            $null = Get-BuildInputFacts @(Get-BuildProjectGraph)
            Remove-Item -LiteralPath $path
        }
        # Stamped outputs are bytes inside this root: a bin or obj directory, or an
        # output file, linked to another tree (a junction or symbolic link) is refused
        # before any build decision, so a matching digest can never reuse them.
        $elsewhere = New-GeneratedDirectory 'buk-harness-elsewhere-'
        try {
            $null = Set-FixtureFile 'tests/B/bin/Release/net10.0/win-x64/B.dll' 'own'
            $null = Get-ReleaseBuildFacts @(Get-BuildProjectGraph)
            [IO.File]::WriteAllText((Join-Path $elsewhere 'B.dll'), 'other')
            foreach ($case in @(@{ link = 'tests/B/obj'; kind = 'directory' }, @{ link = 'src/A/bin'; kind = 'directory' }, @{ link = 'tests/B/bin/Release/net10.0/win-x64/Linked.dll'; kind = 'file' })) {
                $path = Join-Path $graphRoot $case.link
                if ($case.kind -ceq 'file') {
                    try { $null = New-Item -ItemType SymbolicLink -Path $path -Target (Join-Path $elsewhere 'B.dll') -ErrorAction Stop }
                    catch { Write-Warning "harness self-test: file symbolic links are unavailable here ($($_.Exception.Message)); the linked-file case is skipped"; continue }
                }
                else { $null = New-Item -ItemType $(if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }) -Path $path -Target $elsewhere }
                try { Assert-HarnessRejects "linked $($case.link)" "linked path in the worktree (symbolic link or junction): $($case.link)" { Get-ReleaseBuildFacts @(Get-BuildProjectGraph) } }
                finally { if ((Get-Item -LiteralPath $path -Force).PSIsContainer) { [IO.Directory]::Delete($path) } else { [IO.File]::Delete($path) } }
            }
            $null = Get-ReleaseBuildFacts @(Get-BuildProjectGraph)
        }
        finally { Remove-GeneratedDirectory $elsewhere 'buk-harness-elsewhere-*' }
    }
    finally {
        $script:RepositoryRoot = $Root
        Remove-GeneratedDirectory $graphRoot 'graph-fixture' (Join-Path $Root '.buk')
    }
}

# A TRX of passing tests from $Storage (lowercased, as the TRX logger writes it);
# $Skipped adds that many not-executed tests.
function Get-FixtureTrx([string] $Storage, [int] $Skipped = 0) {
    $storage = [Security.SecurityElement]::Escape($Storage.ToLowerInvariant())
    $definitions = @('<UnitTest id="t0" name="fixture.passes" storage="' + $storage + '" />') + @(1..$Skipped | Where-Object { $Skipped } | ForEach-Object { '<UnitTest id="t' + $_ + '" name="fixture.skipped' + $_ + '" storage="' + $storage + '" />' })
    $results = @('<UnitTestResult testId="t0" testName="fixture.passes" outcome="Passed" />') + @(1..$Skipped | Where-Object { $Skipped } | ForEach-Object { '<UnitTestResult testId="t' + $_ + '" testName="fixture.skipped' + $_ + '" outcome="NotExecuted" />' })
    return '<TestRun><TestDefinitions>' + ($definitions -join '') + '</TestDefinitions><Results>' + ($results -join '') + '</Results><ResultSummary outcome="Completed"><Counters total="' + (1 + $Skipped) + '" executed="1" passed="1" failed="0" error="0" aborted="0" timeout="0" notExecuted="' + $Skipped + '" /></ResultSummary></TestRun>'
}

# TRX evidence: counters, outcomes and provenance. Every test must come from this
# worktree's test assembly (Read-TestEvidence, receipt verification and the
# Linux lane's container path), and a test run of one worktree is unaffected by
# another worktree being deleted or changed meanwhile.
function Test-TestEvidenceFixture {
    $trx = Join-Path $script:RepositoryRoot '.buk/trx/test.trx'
    $assembly = Get-TestAssemblyPath
    $other = Join-Path (Split-Path -Parent $script:RepositoryRoot) ('buk-harness-other-' + [guid]::NewGuid().ToString('N'))
    $otherAssembly = [IO.Path]::GetFullPath((Join-Path $other $script:TestAssemblyOverride))
    Assert-HarnessRejects 'missing TRX' 'no fresh TRX' { Read-TestEvidence @() '' $assembly }
    Assert-HarnessRejects 'no expected assembly' 'needs the expected test assembly' { Read-TestEvidence @($trx) '' '' }
    $passing = Get-FixtureTrx $assembly
    $mixed = Get-FixtureTrx $assembly 1
    # Retained failed measurements use the same owner, while strict publication
    # still refuses them. Actual counters cannot be replaced by a caller summary.
    $failed = $passing.Replace('outcome="Completed"', 'outcome="Failed"').Replace('outcome="Passed"', 'outcome="Failed"').Replace('passed="1"', 'passed="0"').Replace('failed="0"', 'failed="1"')
    $null = Set-FixtureFile '.buk/trx/test.trx' $failed
    $retained = Read-TestRunEvidence @($trx) 'fixture' $assembly
    if ($retained.executed -ne 1 -or $retained.passed -ne 0 -or $retained.failed -ne 1 -or $retained.skipped -ne 0) { throw 'retained failed TRX counts were changed' }
    Assert-HarnessRejects 'failed retained run is not publication evidence' 'incomplete or failed' { Read-TestEvidence @($trx) '' $assembly }
    foreach ($case in @(
        @('<bad', 'malformed TRX'),
        @($failed.Replace('outcome="Failed"', 'outcome="Aborted"'), 'incomplete or failed'),
        @($failed.Replace('executed="1"', 'executed="0"'), 'disagree with counters'),
        @($failed.Replace('failed="1"', 'failed="0"'), 'disagree with counters'),
        @($failed.Replace('passed="0"', 'passed="1"'), 'disagree with counters'),
        @($failed.Replace('testId="t0"', 'testId="missing"'), 'without a definition'),
        @(($failed -replace '<TestDefinitions>.*</TestDefinitions>', ''), 'names no test definitions'),
        @($failed.Replace($assembly.ToLowerInvariant(), $otherAssembly.ToLowerInvariant()), "not this worktree's test assembly")
    )) {
        $null = Set-FixtureFile '.buk/trx/test.trx' $case[0]
        Assert-HarnessRejects "retained TRX $($case[1])" $case[1] { Read-TestRunEvidence @($trx) '' $assembly }
    }
    foreach ($counter in @('error', 'aborted', 'timeout')) {
        $null = Set-FixtureFile '.buk/trx/test.trx' $passing.Replace(($counter + '="0"'), ($counter + '="1"'))
        Assert-HarnessRejects "strict TRX $counter" 'executed passing tests' { Read-TestEvidence @($trx) '' $assembly }
    }
    foreach ($case in @(
        @('<bad', 'malformed TRX'), @($passing.Replace('executed="1"', 'executed="0"').Replace('passed="1"', 'passed="0"'), 'executed passing tests'),
        @($passing.Replace('failed="0"', 'failed="1"'), 'executed passing tests'), @($passing.Replace('outcome="Passed"', 'outcome="Failed"'), 'disagree with counters'),
        @($passing.Replace('outcome="Completed"', 'outcome="Aborted"'), 'incomplete or failed'), @($mixed.Replace('notExecuted="1"', 'notExecuted="0"'), 'disagree with counters'),
        @((Get-FixtureTrx $otherAssembly), "not this worktree's test assembly"),
        @(($passing -replace '<TestDefinitions>.*</TestDefinitions>', ''), 'names no test definitions'),
        @($mixed.Replace('name="fixture.skipped1" storage="' + $assembly.ToLowerInvariant(), 'name="fixture.skipped1" storage="' + $otherAssembly.ToLowerInvariant()), "not this worktree's test assembly"),
        @($passing.Replace('testId="t0"', 'testId="t9"'), 'without a definition')
    )) {
        $null = Set-FixtureFile '.buk/trx/test.trx' $case[0]
        Assert-HarnessRejects "TRX $($case[1])" $case[1] { Read-TestEvidence @($trx) '' $assembly }
    }
    $null = Set-FixtureFile '.buk/trx/test.trx' $mixed
    if ((Read-TestEvidence @($trx) '' $assembly).skipped -ne 1) { throw 'passing plus skipped TRX rejected' }
    $null = Set-FixtureFile '.buk/trx/test.trx' $passing
    $step = [pscustomobject]@{ step = 'tests'; tests = @((Read-TestEvidence @($trx) 'fixture' $assembly)) }
    if ($step.tests[0].Contains('failed')) { throw 'publication TRX evidence changed its published shape' }
    if ($step.tests[0].executed -ne 1 -or $step.tests[0].assembly -cne $assembly) { throw 'fresh passing TRX rejected' }
    Assert-ReceiptTestEvidence @($step)
    Assert-HarnessRejects 'missing receipt tests' 'missing test evidence' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests' }) }
    Assert-HarnessRejects 'missing Linux tests' 'missing test evidence' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = @() }) }
    Assert-HarnessRejects 'null-only receipt tests' 'empty entry' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests'; tests = @($null, $null) }) }
    # Receipt verification recomputes the assembly: a forged field, a host TRX
    # presented as Linux evidence, or a TRX from another tree is refused.
    $forged = [pscustomobject]@{ step = 'tests'; tests = @(($step.tests[0] | ConvertTo-Json -Depth 8 | ConvertFrom-Json)) }
    $forged.tests[0].assembly = $otherAssembly
    Assert-HarnessRejects 'receipt naming another assembly' "names test assembly '$otherAssembly', not this worktree's" { Assert-ReceiptTestEvidence @($forged) }
    Assert-HarnessRejects 'host TRX as Linux evidence' "not this worktree's $(Get-TestAssemblyPath -LinuxLane)" { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = $step.tests }) }
    $null = Set-FixtureFile '.buk/trx/linux.trx' (Get-FixtureTrx (Get-TestAssemblyPath -LinuxLane))
    $linux = Read-TestEvidence @((Join-Path $script:RepositoryRoot '.buk/trx/linux.trx')) 'fixture' (Get-TestAssemblyPath -LinuxLane)
    Assert-HarnessRejects 'Linux evidence without image' 'Linux execution identity' { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'linux-native'; tests = @($linux) }) }
    Assert-HarnessRejects 'Linux TRX as host evidence' "not this worktree's $assembly" { Assert-ReceiptTestEvidence @([pscustomobject]@{ step = 'tests'; tests = @($linux) }) }
    $null = Set-FixtureFile '.buk/trx/test.trx' (Get-FixtureTrx $otherAssembly)
    $foreign = [pscustomobject]@{ step = 'tests'; tests = @(($step.tests[0] | ConvertTo-Json -Depth 8 | ConvertFrom-Json)) }
    $foreign.tests[0].reports[0].sha256 = Get-FileSha256 $trx
    Assert-HarnessRejects 'receipt TRX from another worktree' "not this worktree's test assembly" { Assert-ReceiptTestEvidence @($foreign) }
    $null = Set-FixtureFile '.buk/trx/test.trx' $mixed
    Assert-HarnessRejects 'changed receipt TRX' 'missing or changed' { Assert-ReceiptTestEvidence @($step) }
    $null = Set-FixtureFile '.buk/trx/test.trx' $passing

    # Invoke-Tests with the build and dotnet stubbed: another worktree holds a
    # built test assembly. A run whose TRX names it fails; a run of this
    # worktree passes. Deleting or changing the other worktree during the run
    # changes neither the result nor the evidence: a guard that Invoke-Tests
    # reads nothing outside its root (the storage gate carries the real proof,
    # and Test-CompilerFixture runs a real suite under -WithCompiler).
    $runStorage = $assembly; $duringRun = $null
    function Ensure-ReleaseBuild { }
    $userCompiler = Join-Path $script:RepositoryRoot '.buk/compiler/fixture/bukc-host'
    function Get-BukCompilerPath { return $userCompiler }
    function Get-TestRunIdentity { return [ordered]@{ tracked = 'tracked'; build = 'build'; testOutput = 'output' } }
    function Invoke-Dotnet([string[]] $Arguments, [string] $Reason) {
        if ($env:BUK_COMPILER_PATH -cne $userCompiler) { throw 'test run did not select its user compiler' }
        if ($Arguments[0] -cne 'test' -or $Arguments[1] -cne (Join-Path $script:RepositoryRoot 'Buk.sln')) { throw "unexpected dotnet call: $($Arguments -join ' ')" }
        $hang = [array]::IndexOf($Arguments, '--blame-hang-timeout')
        if ($hang -lt 0 -or $Arguments[$hang + 1] -cnotin @($script:TestHangTimeout, $script:FullSuiteHangTimeout)) { throw "test run without the hang timeout: $($Arguments -join ' ')" }
        $script:LastHangTimeout = $Arguments[$hang + 1]
        $script:CaptureEnvDuringRun = $env:BUK_PERF_PARITY_CAPTURE
        if ($duringRun) { & $duringRun }
        $results = $Arguments[[array]::IndexOf($Arguments, '--results-directory') + 1]
        if ($runStorage -ceq 'none') { return 0 }
        $text = Get-FixtureTrx $(if ($runStorage -ceq 'empty') { $assembly } else { $runStorage })
        if ($runStorage -ceq 'empty') { $text = $text -replace '<TestDefinitions>.*</Results>', '<TestDefinitions /><Results></Results>' -replace 'total="1" executed="1" passed="1"', 'total="0" executed="0" passed="0"' }
        [IO.File]::WriteAllText((Join-Path $results 'run.trx'), $text)
        return 0
    }
    function Get-Workspace { return Join-Path $script:RepositoryRoot 'Buk.sln' }
    $makeOther = { New-Item -ItemType Directory -Force -Path (Split-Path -Parent $otherAssembly) | Out-Null; [IO.File]::WriteAllText($otherAssembly, 'other build') }
    try {
        & $makeOther
        $start = $script:TestEvidence.Count
        $runStorage = $otherAssembly
        Assert-HarnessRejects 'test run of another worktree' "not this worktree's test assembly" { Invoke-Tests 'Slice=fixture' }
        # A selected run that exits 0 with no results file, or with zero executed tests, fails.
        $runStorage = 'none'
        Assert-HarnessRejects 'test run without results' 'no fresh TRX results' { Invoke-Tests 'Slice=fixture' }
        $runStorage = 'empty'
        Assert-HarnessRejects 'test run executing nothing' 'executed passing tests' { Invoke-Tests 'Slice=fixture' }
        if ($script:TestEvidence.Count -ne $start) { throw 'a foreign or empty test run recorded evidence' }
        $runStorage = $assembly
        Invoke-Tests 'Slice=fixture'
        if ($script:LastHangTimeout -cne $script:TestHangTimeout) { throw 'filtered test run did not use the tight hang timeout' }
        Invoke-Tests -FullSuite
        if ($script:LastHangTimeout -cne $script:FullSuiteHangTimeout) { throw 'full-suite test run did not use the proportional hang timeout' }
        $env:BUK_PERF_PARITY_CAPTURE = '1'
        try { Invoke-Tests 'Slice=fixture' } finally { Remove-Item -Path Env:BUK_PERF_PARITY_CAPTURE -ErrorAction SilentlyContinue }
        if ($script:CaptureEnvDuringRun) { throw 'gated test run inherited an ambient golden-capture variable' }
        $baseline = $script:TestEvidence[$start]
        foreach ($mutation in @({ Remove-GeneratedDirectory $other 'buk-harness-other-*' (Split-Path -Parent $other) }, { & $makeOther; [IO.File]::WriteAllText($otherAssembly, 'changed build') })) {
            $duringRun = $mutation
            Invoke-Tests 'Slice=fixture'
            $run = $script:TestEvidence[$script:TestEvidence.Count - 1]
            if ($run.assembly -cne $assembly -or $run.executed -ne $baseline.executed -or $run.passed -ne $baseline.passed -or
                (Get-JsonIdentity @($run.reports | ForEach-Object passedTests)) -cne (Get-JsonIdentity @($baseline.reports | ForEach-Object passedTests))) { throw 'another worktree changing during a test run changed its evidence' }
        }
        while ($script:TestEvidence.Count -gt $start) { $script:TestEvidence.RemoveAt($script:TestEvidence.Count - 1) }
    }
    finally { if (Test-Path -LiteralPath $other) { Remove-GeneratedDirectory $other 'buk-harness-other-*' (Split-Path -Parent $other) } }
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
        $report = [ordered]@{ schemaVersion = 'buk.numeric-policy.v3'; root = $policyRoot; strict = $false; inventoryIdentity = 'a' * 64; compliant = $true; violations = 0; files = @(); qualifications = @(); unqualifiedSources = @() }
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
# Classifies/admit exact Git candidates rather than mocked classifier results.
# Uses a future published RT1 definition as its base, and the actual buk.ps1
# source; the transitional old base is tested separately below.
function Test-ReviewRiskFixture([string] $Root) {
    $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    $ast = [Management.Automation.Language.Parser]::ParseInput([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'harness-state.ps1')), [ref] $null, [ref] $null)
    $definition = @(@(Get-ScriptScopeFunctionDefinitions $ast).Where({ $_.Name -ceq 'Get-ReviewTier' }))[0].Extent.Text
    $source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'buk.ps1'))
    $baseTree = New-FixtureTree "$head^{tree}" @{ 'tools/harness-state.ps1' = $definition; 'tools/buk.ps1' = $source; 'lib/Std.IO/src/io.buk' = 'export func Value(): i32 { return 1; }' }
    $base = New-FixtureCommit $baseTree $head 'Published RT1 fixture'
    $sourceAst = [Management.Automation.Language.Parser]::ParseInput($source, [ref] $null, [ref] $null)
    $replaceBody = {
        param([string] $Name)
        $function = @(@(Get-ScriptScopeFunctionDefinitions $sourceAst).Where({ $_.Name -ceq $Name }))[0]
        $extent = $function.Body.Extent
        $source.Remove($extent.StartOffset, $extent.EndOffset - $extent.StartOffset).Insert($extent.StartOffset, '{ Write-Host "fixture changed command" }')
    }
    $cases = @(
        @{ name = 'measure command'; tier = 'A'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-Measure' } },
        @{ name = 'scale command'; tier = 'A'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-Scale' } },
        @{ name = 'clean command'; tier = 'A'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-ArtifactClean' } },
        @{ name = 'help command'; tier = 'A'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Show-Help' } },
        @{ name = 'measurement helper'; tier = 'A'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Get-BukMeasurementCommand' } },
        @{ name = 'publication helper shared with clean'; tier = 'C'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Assert-CleanTarget' } },
        @{ name = 'validation gate'; tier = 'C'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-Profile' } },
        @{ name = 'truth gate'; tier = 'C'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-Truth' } },
        @{ name = 'doctor gate'; tier = 'C'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-Doctor' } },
        @{ name = 'grants gate'; tier = 'C'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Invoke-Grants' } },
        @{ name = 'top-level change'; tier = 'C'; edit = @{ 'tools/buk.ps1' = $source + "`nWrite-Host 'changed dispatch'" } },
        @{ name = 'malformed script'; tier = 'C'; edit = @{ 'tools/buk.ps1' = $source + "`n{" } },
        @{ name = 'duplicate non-gate definition'; tier = 'C'; edit = @{ 'tools/buk.ps1' = $source + "`nfunction Show-Help { }" } },
        @{ name = 'new unknown tool'; tier = 'C'; edit = @{ 'tools/new-tool.ps1' = 'Write-Host fixture' } },
        @{ name = 'measurement standalone'; tier = 'A'; edit = @{ 'tools/compile-scale.ps1' = 'Write-Host fixture' } },
        @{ name = 'generator standalone'; tier = 'A'; edit = @{ 'tools/generate-scale.ps1' = 'Write-Host fixture' } },
        @{ name = 'safe Std'; tier = 'B'; edit = @{ 'lib/Std.IO/src/io.buk' = 'export func Value(): i32 { return 2; }' } },
        @{ name = 'added safe Std'; tier = 'B'; edit = @{ 'lib/Std.IO/src/new.buk' = 'export func Value(): i32 { return 2; }' } },
        @{ name = 'new unsafe in safe Std'; tier = 'C'; edit = @{ 'lib/Std.IO/src/io.buk' = 'export unsafe func Value(): i32 { return 2; }' } },
        @{ name = 'new trusted declaration'; tier = 'C'; edit = @{ 'lib/Std.IO/src/io.buk' = '@trusted(fixture) export func Value(): i32 { return 2; }' } },
        @{ name = 'mixed low and medium'; tier = 'B'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Show-Help'; 'src/Buk.Semantics/Binding/NumericBinding.fs' = 'module NumericBinding' } },
        @{ name = 'mixed low and critical'; tier = 'C'; edit = @{ 'tools/buk.ps1' = & $replaceBody 'Show-Help'; 'src/Buk.Mir/MirBorrow.fs' = 'module MirBorrow' } },
        @{ name = 'non-gate edit plus gate edit'; tier = 'C'; edit = @{ 'tools/buk.ps1' = (& $replaceBody 'Show-Help').Replace("function Invoke-Truth {", "function Invoke-Truth {`n    throw 'gate changed'") } }
    )
    # These existing owners implement admission/proof/identity, regardless of
    # names shared with ordinary compiler features.
    foreach ($path in @(
        'src/Buk.Semantics/Hir/HirTypes.fs', 'src/Buk.Semantics/Hir/HirFacts.fs',
        'src/Buk.Semantics/Binding/ForeignExpressionBinding.fs', 'src/Buk.Semantics/Binding/FailureBinding.fs',
        'src/Buk.Semantics/Binding/PatternBinding.fs', 'src/Buk.Semantics/Binding/TypeDefinitions.fs',
        'src/Buk.Semantics/Binding/InterfaceBinding.fs', 'src/Buk.Semantics/Binding/ConformanceBinding.fs',
        'src/Buk.Semantics/Binding/DeclarationCompletion.fs', 'src/Buk.Semantics/Binding/ExpressionInference.fs', 'src/Buk.Semantics/ScopedRuntimeDomain.fs',
        'src/Buk.Compiler/PackageCompilation.fs', 'src/Buk.Compiler/CompilationHost.fs', 'src/Buk.Compiler/NativeBuild.fs',
        'src/Buk.Compiler/NumericPolicy.fs', 'src/Buk.Compiler/NumericPolicyService.fs', 'src/Buk.Project/Project.fs'
    )) { $cases += @{ name = $path; tier = 'C'; edit = @{ $path = 'module CriticalOwner' } } }
    $stdPath = 'lib/Std.IO/src/io.buk'
    $markers = @(
        'export trusted func Value(): i32 { return 2; }',
        '@ trusted(role) export func Value(): i32 { return 2; }',
        ('@' + [Environment]::NewLine + 'trusted(role) export func Value(): i32 { return 2; }'),
        '@/* comment */trusted(role) export func Value(): i32 { return 2; }',
        ('@// comment' + [Environment]::NewLine + 'trusted(role) export func Value(): i32 { return 2; }'),
        '@ primitive(role) export func Value(): i32 { return 2; }',
        '@/* comment */ffi(role) export func Value(): i32 { return 2; }',
        'extern func Value(): i32;',
        '@ builtin_representation export struct Value { }',
        '@default_noop export interface Value { }'
    )
    foreach ($marker in $markers) {
        $cases += @{ name = "introduced marker $marker"; tier = 'C'; edit = @{ $stdPath = $marker } }
        # The original side counts for body edits, removal and deletion alike.
        $markedTree = New-FixtureTree $baseTree @{ $stdPath = $marker }
        $markedBase = New-FixtureCommit $markedTree $base 'Trust-bearing source fixture'
        $cases += @{ name = "changed marker $marker"; tier = 'C'; base = $markedBase; edit = @{ $stdPath = $marker.Replace('2;', '3;') + [Environment]::NewLine } }
        $cases += @{ name = "removed marker $marker"; tier = 'C'; base = $markedBase; tree = $baseTree }
        $cases += @{ name = "deleted marker $marker"; tier = 'C'; base = $markedBase; tree = New-FixtureTree $baseTree @{} @($stdPath) }
    }
    $cases += @{ name = 'deleted safe Std'; tier = 'B'; tree = New-FixtureTree $baseTree @{} @($stdPath) }
    $cases += @{ name = 'source symlink entry'; tier = 'C'; tree = New-FixtureTree $baseTree @{ $stdPath = 'target.buk' } @() '120000' }
    $directoryTree = New-FixtureTree $baseTree @{ "$stdPath/nested.txt" = 'not source' } @($stdPath)
    $cases += @{ name = 'source directory entry'; tier = 'C'; tree = $directoryTree }
    $index = Join-Path $Root ('.buk/review-risk-index-' + [guid]::NewGuid().ToString('N'))
    try {
        $null = Invoke-HarnessGit @('read-tree', $baseTree) $index
        $null = Invoke-HarnessGit @('update-index', '--add', '--cacheinfo', "160000,$base,$stdPath") $index
        $gitlinkTree = (Invoke-HarnessGit @('write-tree') $index).Trim()
    }
    finally { if (Test-Path -LiteralPath $index) { Remove-Item -LiteralPath $index } }
    $cases += @{ name = 'source gitlink entry'; tier = 'C'; tree = $gitlinkTree }
    $unsupportedBase = New-FixtureCommit $gitlinkTree $base 'Unsupported source before'
    $cases += @{ name = 'removed gitlink source'; tier = 'C'; base = $unsupportedBase; tree = $baseTree }
    foreach ($case in $cases) {
        $caseBase = if ($case.base) { $case.base } else { $base }
        $tree = if ($case.tree) { $case.tree } else { New-FixtureTree $baseTree $case.edit }
        $identity = [ordered]@{ baseIdentity = $caseBase; trackedContentDigest = "fixture:$($case.name)"; treeIdentity = $tree }
        $paths = @(Get-ChangedPaths $caseBase $tree)
        $tier = Get-EffectiveReviewTier $caseBase $paths $tree
        if ($tier -cne $case.tier) { throw "RT1 $($case.name): expected $($case.tier), got $tier" }
        $evidence = Read-ReviewEvidence (Write-FixtureReview $identity $tier $(if ($tier -ceq 'C') { @('one', 'two', 'three') } else { @('solo') })) 'foundation' $identity
        if ($evidence.computedTier -cne $case.tier -or $null -ne $evidence.preReview) { throw "RT1 $($case.name): admission differs from classification" }
        if ($tier -ceq 'C') {
            Assert-HarnessRejects "RT1 $($case.name) refuses B" "below the computed tier 'C'" {
                Read-ReviewEvidence (Write-FixtureReview $identity 'B' @('solo')) 'foundation' $identity
            }
        }
        # Published definition sees the same authenticated before/after sources.
        $sources = Get-ReviewChangeSources $caseBase $tree $paths
        if ((Invoke-IsolatedReviewTier $definition $paths 'isolated RT1' $sources) -cne $tier) { throw "RT1 $($case.name): isolated base differs" }
    }
    # A rename counts the deleted mixed script, not just its new measurement path.
    $renamed = New-FixtureTree $baseTree @{ 'tools/compile-scale.ps1' = $source } @('tools/buk.ps1')
    if ((Get-EffectiveReviewTier $base @(Get-ChangedPaths $base $renamed) $renamed) -cne 'C') { throw 'RT1 rename hid the mixed gate source' }
    # Removing unsafe remains critical because the deleted before-blob counts.
    $unsafeTree = New-FixtureTree $baseTree @{ 'lib/Std.IO/src/io.buk' = 'export unsafe func Value(): i32 { return 1; }' }
    $unsafeBase = New-FixtureCommit $unsafeTree $base 'Unsafe before fixture'
    if ((Get-EffectiveReviewTier $unsafeBase @('lib/Std.IO/src/io.buk') $baseTree) -cne 'C') { throw 'RT1 removed unsafe escaped the floor' }
    # A mode change cannot be masked away along with a non-gate body edit.
    $modeTree = New-FixtureTree $baseTree @{ 'tools/buk.ps1' = $source } @() '100755'
    if ((Get-EffectiveReviewTier $base @('tools/buk.ps1') $modeTree) -cne 'C') { throw 'RT1 mode change escaped the floor' }
    # Added/untracked scripts are represented by the prospective tree, with no
    # old blob to establish an unchanged gate remainder.
    $newBase = New-FixtureCommit (New-FixtureTree $baseTree @{} @('tools/buk.ps1')) $base 'No script base'
    if ((Get-EffectiveReviewTier $newBase @('tools/buk.ps1') $baseTree) -cne 'C') { throw 'RT1 added script escaped the floor' }
    # Rollout cannot lower this slice against the old published all-tools gate.
    $oldDefinition = "function Get-ReviewTier([string[]] `$ChangedPaths) { if (@(`$ChangedPaths | Where-Object { `$_ -match '^tools/' }).Count) { 'C' } else { 'A' } }"
    $oldBase = New-FixtureCommit (New-FixtureTree $baseTree @{ 'tools/harness-state.ps1' = $oldDefinition }) $base 'Old policy base'
    $measurementTree = New-FixtureTree "$oldBase^{tree}" @{ 'tools/compile-scale.ps1' = 'Write-Host fixture' }
    if ((Get-EffectiveReviewTier $oldBase @('tools/compile-scale.ps1') $measurementTree) -cne 'C') { throw 'RT1 transition bypassed the old base floor' }
    Write-Host 'PASS RT1 exact-candidate classification/admission: non-gates, critical owners, mixed paths, unsafe before/after, renames, additions, modes and rollout'
}


function Test-ReviewFixture([string] $Root, $TestStep) {
    Test-ReviewRiskFixture $Root
    foreach ($case in @(
        'A roadmap/plan.md tests/Buk.Tests/QueryTests.fs status/project-state.json status/compiler-architecture.json CONTEXT.md .claude/agents/buk-reviewer.md README.md',
        'A AGENTS.md', 'B roadmap/plan.md src/Buk.Compiler/Program.fs', 'B .claude/settings.json', 'B Tests/Upper.fs', 'B compiler/mir.MD',
        'A tools/compile-scale.ps1', 'A tools/generate-scale.ps1', 'C tools/buk.ps1', 'C TOOLS/docker/linux-x64.Dockerfile',
        'C lib/Std.Kernel/src/kernel.buk', 'C src/Buk.Mir/MirLowering.fs', 'B status/compiler-primitives.json.bak', 'C roadmap/plan.md language/ownership.md',
        'C std/charter.md', 'C SRC/Buk.Codegen/AbiPlan.fs', 'C src/Buk.Semantics/Projection/Bki.fs', 'C src/Buk.Semantics/Imports/Imports.fs',
        'C src/Buk.Backend.Llvm/LlvmModule.fs', 'C src/Buk.Mir/MirBorrow.fs', 'C src/Buk.Mir/BorrowIssue.fs', 'C src/Buk.Mir/MirAdmission.fsi', 'C src/Buk.Mir/Relations.fs',
        'C lib/Std.Sys.Files/src/files.buk', 'C status/compiler-primitives.json', 'C tools/harness-state.ps1', 'C tests/x.fs development/agent-workflow-profiles.json',
        'C development/validation-policy.md', 'C DEVELOPMENT/Validation-Policy.md', 'C development/slice-review-policy.md', 'C development/agent-workflow.md',
        'B src/Buk.Semantics/Binding/NumericBinding.fs', 'B src/Buk.Semantics/Diagnostics.fs', 'C src/Buk.Semantics/Hir/HirVerification.fs',
        'C src/Buk.Mir/MirFlowVerification.fs', 'C src/Buk.Compiler/LibraryCacheKey.fs', 'C src/Buk.Compiler/UserDataProtection.fs',
        'C src/Buk.Base/ArgumentAuthority.fs', 'C src/Buk.Semantics/Binding/BodyState.fs', 'C lib/Std.Memory/src/text.buk',
        'A lib/Std.Sys.Files/README.md', 'A src/Buk.Mir/README.md', 'A tools/README.md', 'C lib/Std.IO/buk.toml', 'C tests/x.fs src/Buk.Semantics/Projection/ProjectionEncoding.fs'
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
    $evidence = & $read (Write-FixtureReview $medium 'B' @('solo')) $medium
    if ($evidence.tier -cne 'B' -or @($evidence.reports).Count -ne 1 -or $null -ne $evidence.preReview) { throw 'tier B without pre-review was not admitted' }
    foreach ($raisedTier in @('B', 'C')) {
        $evidence = & $read (Write-FixtureReview $low $raisedTier $(if ($raisedTier -ceq 'B') { @('solo') } else { @('one', 'two', 'three') })) $low
        if ($evidence.tier -cne $raisedTier -or $evidence.computedTier -cne 'A') { throw 'coordinator tier raise was not admitted' }
    }
    # Existing A/B attestations without a surface keep their snapshot shape.
    $legacyPath = Write-FixtureReview $medium 'B' @('solo')
    Edit-FixtureJson $legacyPath { param($r) $r.reviews[0].PSObject.Properties.Remove('surface') }
    $legacy = & $read $legacyPath $medium
    if ($legacy.reports[0].Contains('surface')) { throw 'legacy tier B snapshot acquired a new field' }
    Assert-ReviewUnchanged $legacy 'foundation' $medium
    $evidence = & $read (Write-FixtureReview $high 'C') $high
    if (@($evidence.reports).Count -ne 3) { throw 'valid tier C review was not admitted' }
    # P2/P3-only findings do not block (severity vocabulary normalized) and are bound into the record.
    $nonBlockingPath = Write-FixtureReview $high 'C'
    Edit-FixtureJson $nonBlockingPath { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F2'; severity = 'P2' }, [ordered]@{ id = 'F3'; severity = 'minor' }) }
    $nonBlocking = & $read $nonBlockingPath $high
    if (@($nonBlocking.unresolvedNonP1Findings).Count -ne 2 -or $nonBlocking.unresolvedNonP1Findings[0].severity -cne 'P2' -or $nonBlocking.unresolvedNonP1Findings[1].severity -cne 'P3') { throw 'P2/P3 findings were not bound into the admitted record' }
    Assert-ReviewUnchanged $nonBlocking 'foundation' $high
    # review-init: the skeleton never admits; filled by reviewers it round-trips.
    $skeletonPath = New-ReviewSkeleton $high 'foundation' 'harness fixture' 'fixture-skeleton'
    Assert-HarnessRejects 'unfilled review skeleton' 'one reviewer name' { & $read $skeletonPath $high }
    Edit-FixtureJson $skeletonPath { param($r)
        for ($i = 0; $i -lt @($r.reviews).Count; $i++) {
            $r.reviews[$i].reviewer = "skeleton-reviewer-$i"; $r.reviews[$i].verdict = 'clear'; $r.reviews[$i].surface = "skeleton-surface-$i"
            $r.reviews[$i].lenses = @('correctness', 'architecture', 'harness', 'buk-source-ergonomics', 'spec-alignment', 'strategic-maintainability', 'test-adequacy')
        }
    }
    Assert-HarnessRejects 'stub report left in place' 'unfilled review-init stub' { & $read $skeletonPath $high }
    $skeletonJson = Read-Json $skeletonPath
    foreach ($entry in $skeletonJson.reviews) { $null = Set-FixtureFile $entry.report "Filled fixture report for tree $($high.treeIdentity)." }
    $skeleton = & $read $skeletonPath $high
    if ($skeleton.tier -cne 'C' -or @($skeleton.reports).Count -ne 3) { throw 'filled review skeleton was not admitted' }
    Assert-HarnessRejects 'review-init overwrite' 'never overwrites' { New-ReviewSkeleton $high 'foundation' 'harness fixture' 'fixture-skeleton' }
    Assert-HarnessRejects 'review-init dotdot id' 'review-init requires -SliceId' { New-ReviewSkeleton $high 'foundation' 'harness fixture' '..' }
    $placeholderPath = New-ReviewSkeleton $high 'foundation' 'harness fixture' 'fixture-skeleton-2'
    $placeholderJson = Read-Json $placeholderPath
    foreach ($entry in $placeholderJson.reviews) { $null = Set-FixtureFile $entry.report "Filled fixture report for tree $($high.treeIdentity)." }
    Edit-FixtureJson $placeholderPath { param($r) foreach ($entry in $r.reviews) { $entry.verdict = 'clear' } }
    Assert-HarnessRejects 'placeholder reviewer left in place' '' { & $read $placeholderPath $high }
    # Duplicate property names read last-wins without the dedicated assertion.
    $duplicatePath = Write-FixtureReview $high 'C'
    Edit-FixtureJson $duplicatePath { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F2'; severity = 'P2' }) }
    $duplicateText = [IO.File]::ReadAllText($duplicatePath).Replace('"severity": "P2"', '"severity": "P1", "severity": "P2"')
    [IO.File]::WriteAllText($duplicatePath, $duplicateText)
    Assert-HarnessRejects 'duplicate severity key' 'duplicate JSON property' { & $read $duplicatePath $high }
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
        @{ name = 'tier B empty pre-review'; identity = $medium; tier = 'B'; reviewers = @('solo'); pre = $true; expected = 'optional preReview requires'; edit = { param($r) $null = Set-FixtureFile $r.preReview.report '' } },
        @{ name = 'tier B below computed C'; identity = $high; tier = 'B'; reviewers = @('solo'); pre = $true; expected = "below the computed tier 'C'" },
        @{ name = 'tier C with two reviewers'; identity = $high; tier = 'C'; reviewers = @('one', 'two'); expected = 'at least 3 distinct' },
        @{ name = 'tier C non-string surface'; identity = $high; tier = 'C'; expected = 'name its surface'; edit = { param($r) $r.reviews[0].surface = 3 } },
        @{ name = 'tier C blank surface'; identity = $high; tier = 'C'; expected = 'name its surface'; edit = { param($r) $r.reviews[0].surface = ' ' } },
        @{ name = 'tier C missing surface'; identity = $high; tier = 'C'; expected = 'name its surface'; edit = { param($r) $r.reviews[0].PSObject.Properties.Remove('surface') } },
        @{ name = 'tier C duplicate surfaces'; identity = $high; tier = 'C'; expected = 'distinct independent review surfaces'; edit = { param($r) $r.reviews[1].surface = $r.reviews[0].surface } },
        @{ name = 'tier C case-variant surfaces'; identity = $high; tier = 'C'; expected = 'distinct independent review surfaces'; edit = { param($r) $r.reviews[1].surface = $r.reviews[0].surface.ToUpperInvariant() } },
        @{ name = 'tier C one reviewer inflates surfaces'; identity = $high; tier = 'C'; reviewers = @('one', 'one', 'one', 'two', 'three'); expected = 'one surface per independent reviewer'; edit = { param($r) $r.reviews[3].surface = $r.reviews[0].surface; $r.reviews[4].surface = $r.reviews[0].surface } },
        @{ name = 'tier C invisible surface'; identity = $high; tier = 'C'; expected = 'name its surface'; edit = { param($r) $r.reviews[0].surface += "`u{200B}" } },
        @{ name = 'tier C duplicate reviewers'; identity = $high; tier = 'C'; reviewers = @('same', 'same', 'other'); expected = 'at least 3 distinct' },
        @{ name = 'not cleared'; identity = $high; tier = 'C'; expected = 'not cleared'; edit = { param($r) $r.reviews[2].verdict = 'blocked' } },
        @{ name = 'empty report'; identity = $high; tier = 'C'; expected = 'missing or empty'; edit = { param($r) $null = Set-FixtureFile $r.reviews[0].report '' } },
        @{ name = 'unresolved finding'; identity = $high; tier = 'C'; expected = 'unresolved confirmed'; edit = { param($r) $r.unresolvedConfirmedFindings = @('unfixed') } },
        @{ name = 'unresolved P1 finding'; identity = $high; tier = 'C'; expected = 'unresolved P1'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F1'; severity = 'P1' }) } },
        @{ name = 'unresolved blocker finding'; identity = $high; tier = 'C'; expected = 'unresolved P1'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F1'; severity = 'blocker' }) } },
        @{ name = 'malformed severity'; identity = $high; tier = 'C'; expected = 'severity P1, P2 or P3'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F9'; severity = 'low' }) } },
        @{ name = 'missing severity'; identity = $high; tier = 'C'; expected = 'severity P1, P2 or P3'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F9' }) } },
        @{ name = 'ghost severity inside P1'; identity = $high; tier = 'C'; expected = 'severity P1, P2 or P3'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F1'; severity = "P`u{00AD}1" }) } },
        @{ name = 'ghost severity after P1'; identity = $high; tier = 'C'; expected = 'severity P1, P2 or P3'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F1'; severity = "P1`u{200B}" }) } },
        @{ name = 'ghost blocker'; identity = $high; tier = 'C'; expected = 'severity P1, P2 or P3'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F1'; severity = "bloc`u{00AD}ker" }) } },
        @{ name = 'finding without id'; identity = $high; tier = 'C'; expected = 'distinct nonempty id'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ severity = 'P2' }) } },
        @{ name = 'finding with duplicate id'; identity = $high; tier = 'C'; expected = 'distinct nonempty id'; edit = { param($r) $r.unresolvedConfirmedFindings = @([ordered]@{ id = 'F2'; severity = 'P2' }, [ordered]@{ id = 'F2'; severity = 'P3' }) } },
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
    # The base's Get-ReviewTier also binds: a candidate that lowers the function
    # is judged at the higher of the two tiers.
    $tierBase = New-FixtureCommit (New-FixtureTree "$head^{tree}" @{ 'tools/harness-state.ps1' = "function Get-ReviewTier([string[]] `$ChangedPaths) { return 'C' }" }) $head 'Base tier fixture'
    $raised = [ordered]@{ baseIdentity = $tierBase; trackedContentDigest = 'fixture:raised'; treeIdentity = New-FixtureTree "$tierBase^{tree}" @{ 'roadmap/raised.md' = 'tier fixture' } }
    if ((Get-EffectiveReviewTier $tierBase @('roadmap/raised.md')) -cne 'C' -or (Get-ReviewTier @('roadmap/raised.md')) -cne 'A') { throw 'the base tier did not raise the effective tier' }
    Assert-HarnessRejects 'tier lowered below the base function' "below the computed tier 'C'" { & $read (Write-FixtureReview $raised 'A' @('solo')) $raised }
    if (@((& $read (Write-FixtureReview $raised 'C') $raised).reports).Count -ne 3) { throw 'a review at the base tier was not admitted' }
    if ((Get-EffectiveReviewTier $head @('roadmap/raised.md')) -cne 'A') { throw 'a base without a harness changed the tier' }
    $twoTiers = New-FixtureCommit (New-FixtureTree "$head^{tree}" @{ 'tools/harness-state.ps1' = "function Get-ReviewTier { 'A' }`nfunction Get-ReviewTier { 'B' }" }) $head 'Two tier functions'
    Assert-HarnessRejects 'ambiguous base tier function' 'does not define exactly one Get-ReviewTier' { Get-EffectiveReviewTier $twoTiers @('roadmap/raised.md') }
    $badTier = New-FixtureCommit (New-FixtureTree "$head^{tree}" @{ 'tools/harness-state.ps1' = "function Get-ReviewTier { 'Z' }" }) $head 'Bad tier function'
    Assert-HarnessRejects 'invalid base tier' "returned 'Z'" { Get-EffectiveReviewTier $badTier @('roadmap/raised.md') }
    # The live function runs alone, as it will once it is the published base.
    $live = @(@(Get-ScriptScopeFunctionDefinitions ([Management.Automation.Language.Parser]::ParseInput([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'harness-state.ps1')), [ref] $null, [ref] $null))).Where({ $_.Name -ieq 'Get-ReviewTier' }))
    if ($live.Count -ne 1) { throw 'the live harness does not define exactly one Get-ReviewTier' }
    foreach ($paths in @(@('roadmap/plan.md'), @('src/Buk.Mir/Mir.fs'), @('tools/buk.ps1'), @('development/validation-policy.md'), @('CONTEXT.md', 'lib/Std.Kernel/src/kernel.buk'))) {
        if ((Invoke-IsolatedReviewTier $live[0].Extent.Text $paths 'the live Get-ReviewTier') -cne (Get-ReviewTier $paths)) { throw "the live Get-ReviewTier is not self-contained for $($paths -join ', ')" }
    }
    # A test stub nested in a function is not the base's tier function.
    $stubbed = New-FixtureCommit (New-FixtureTree "$head^{tree}" @{ 'tools/harness-state.ps1' = "function Get-ReviewTier([string[]] `$ChangedPaths) { return 'C' }`nfunction Test-Stub { function Get-ReviewTier { 'A' } }" }) $head 'Nested stub'
    if ((Get-EffectiveReviewTier $stubbed @('roadmap/raised.md')) -cne 'C') { throw 'a nested test stub displaced the base tier function' }
    # The base runs in a fresh runspace: a candidate function cannot shadow what it calls.
    $piped = New-FixtureCommit (New-FixtureTree "$head^{tree}" @{ 'tools/harness-state.ps1' = "function Get-ReviewTier([string[]] `$ChangedPaths) { if (@(`$ChangedPaths | Where-Object { `$_ -like 'roadmap/*' }).Count) { 'C' } else { 'A' } }" }) $head 'Pipeline base tier'
    function Where-Object { }
    try { if ((Get-EffectiveReviewTier $piped @('roadmap/raised.md')) -cne 'C') { throw 'a candidate function shadowed the base tier function' } }
    finally { Remove-Item -LiteralPath Function:\Where-Object }
    Assert-HarnessRejects 'unreadable base' 'failed' { Get-EffectiveReviewTier ('0' * 40) @('roadmap/raised.md') }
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
        'src/Directory.Build.props', 'Directory.Packages.props', 'tests/Buk.Tests/packages.lock.json', 'global.json', 'Buk.sln', 'NuGet.Config', 'status/compiler-primitives.json')) {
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

# The S3 slot with real holder processes in a private directory (never the
# clone's slot): a live holder refuses others however old its record claims to
# be; a killed (crashed) holder frees the slot at once; a waiter acquires when
# the holder exits; a stale slot object's release cannot touch a later holder.
function Test-S3SlotFixture {
    $directory = New-GeneratedDirectory 'buk-harness-slot-'
    $holders = [Collections.Generic.List[object]]::new()
    $startHolder = {
        param([int] $Seconds)
        $source = "`$ErrorActionPreference = 'Stop'; . '$((Join-Path $PSScriptRoot 'harness-state.ps1').Replace("'", "''"))'; `$slot = Enter-S3Slot 'fixture-holder' 0 '$($directory.Replace("'", "''"))'; [Console]::Out.WriteLine('HELD ' + `$slot.token); [Console]::Out.Flush(); Start-Sleep -Seconds $Seconds"
        $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
        $start.UseShellExecute = $false; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
        foreach ($argument in @('-NoProfile', '-NonInteractive', '-EncodedCommand', [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($source)))) { $start.ArgumentList.Add($argument) }
        $process = [Diagnostics.Process]::Start($start)
        $holders.Add($process)
        $errors = $process.StandardError.ReadToEndAsync()
        $deadline = [DateTime]::UtcNow.AddMinutes(2)
        while ($true) {
            $line = $process.StandardOutput.ReadLineAsync()
            $remaining = [Math]::Max(0, ($deadline - [DateTime]::UtcNow).TotalMilliseconds)
            if (-not $line.Wait([int] $remaining) -or $null -eq $line.Result) {
                try { $process.Kill($true) } catch { }
                throw "slot holder process did not acquire: $($errors.GetAwaiter().GetResult())"
            }
            if ($line.Result -match '^HELD (?<token>[0-9a-f]{32})$') { return [pscustomobject]@{ process = $process; token = $Matches.token } }
        }
    }
    try {
        if ((Get-S3SlotStatus $directory) -cne 'free') { throw 'a fresh slot directory is not free' }
        $holder = & $startHolder 600
        $held = "held by fixture-holder (pid $($holder.process.Id)"
        if (-not (Get-S3SlotStatus $directory).StartsWith($held, [StringComparison]::Ordinal)) { throw "slot status does not name the live holder: $(Get-S3SlotStatus $directory)" }
        Assert-HarnessRejects 'second holder of a live slot' $held { Enter-S3Slot 'second' 0 $directory }
        # Wall-clock age never frees a slot whose holder lives.
        Edit-FixtureJson (Join-Path $directory 'buk-s3-slot.json') { param($record) $record.acquiredUtc = '2000-01-01T00:00:00.0000000+00:00' }
        Assert-HarnessRejects 'ancient record of a live holder' 'held by fixture-holder' { Enter-S3Slot 'second' 0 $directory }
        # A crash (killed process) frees the slot at once; its record stays only as history.
        $holder.process.Kill($true); $holder.process.WaitForExit()
        if (-not (Get-S3SlotStatus $directory).StartsWith('free (last holder record: fixture-holder', [StringComparison]::Ordinal)) { throw "a killed holder did not free the slot: $(Get-S3SlotStatus $directory)" }
        $first = Enter-S3Slot 'first' 0 $directory
        if (-not (Test-Ordinal (Read-S3SlotHolder $directory).token $first.token) -or (Read-S3SlotHolder $directory).pid -ne $PID) { throw 'the new holder record does not name this process and token' }
        Assert-HarnessRejects 'nested acquisition' 'already holds the S3 slot' { Enter-S3Slot 'nested' 0 $directory }
        Exit-S3Slot $first
        if (Test-Path -LiteralPath (Join-Path $directory 'buk-s3-slot.json')) { throw 'release left the holder record' }
        $second = Enter-S3Slot 'second' 0 $directory
        # An earlier attempt's release (a stale slot object) must not free the later holder.
        Exit-S3Slot $first
        $probe = Open-S3SlotHandle $directory
        if ($null -ne $probe) { $probe.Dispose(); throw 'a stale release freed the newer holder' }
        if (-not (Test-Ordinal (Read-S3SlotHolder $directory).token $second.token)) { throw 'a stale release removed the newer holder record' }
        Exit-S3Slot $second
        # A waiter acquires as soon as a holder exits, and not before.
        $holder = & $startHolder 3
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $waiter = Enter-S3Slot 'waiter' 1 $directory 1
        $timer.Stop()
        if (-not $holder.process.WaitForExit(10000) -or $timer.Elapsed.TotalSeconds -lt 1) { throw 'a waiter acquired while the holder lived' }
        Exit-S3Slot $waiter
        # A reader holding the record open cannot fail a release or an acquisition.
        $contended = Enter-S3Slot 'contended' 0 $directory
        $reader = [IO.File]::Open((Join-Path $directory 'buk-s3-slot.json'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try { Exit-S3Slot $contended 3> $null } finally { $reader.Dispose() }
        $probe = Open-S3SlotHandle $directory
        if ($null -eq $probe) { throw 'a contended record kept the slot held after release' }
        $probe.Dispose()
        $reader = [IO.File]::Open((Join-Path $directory 'buk-s3-slot.json'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try { $next = Enter-S3Slot 'next' 0 $directory 3> $null } finally { $reader.Dispose() }
        if ($null -ne (Open-S3SlotHandle $directory)) { throw 'an acquisition with a contended record did not hold the slot' }
        Exit-S3Slot $next
        # A missing slot directory fails at once instead of waiting.
        $timer = [Diagnostics.Stopwatch]::StartNew()
        Assert-HarnessRejects 'missing slot directory' 'slot directory does not exist' { Enter-S3Slot 'missing' 5 (Join-Path $directory 'missing') }
        if ($timer.Elapsed.TotalSeconds -gt 30) { throw 'a missing slot directory was waited on' }
        $log = [IO.File]::ReadAllText((Join-Path $directory 'buk-s3-slot.log'))
        foreach ($entry in @('acquired by first', 'release refused', 'waiter waiting for fixture-holder', 'released by waiter', 'holder record removal skipped', 'holder record skipped')) { if (-not $log.Contains($entry)) { throw "slot log lacks '$entry'" } }
        if (Test-ProfileNeedsS3Slot ([pscustomobject]@{ rootSteps = @('doctor', 'truth', 'harness-self-test', 'diff-check') })) { throw 'a profile without building steps takes the slot' }
        # Only sharing and lock violations mean "held"; every other failure is thrown.
        foreach ($case in @(
            @{ failure = [IO.IOException]::new('sharing', [int] 0x80070020); windows = $true; held = $true },
            @{ failure = [IO.IOException]::new('lock', [int] 0x80070021); windows = $true; held = $true },
            @{ failure = [IO.IOException]::new('disk full', [int] 0x80070070); windows = $true; held = $false },
            @{ failure = [IO.IOException]::new('flock'); windows = $false; held = $true },
            @{ failure = [IO.DirectoryNotFoundException]::new('gone'); windows = $false; held = $false },
            @{ failure = [IO.FileNotFoundException]::new('gone'); windows = $true; held = $false },
            @{ failure = [UnauthorizedAccessException]::new('denied'); windows = $true; held = $false }
        )) { if ((Test-S3SlotHeldFailure $case.failure $case.windows) -ne $case.held) { throw "slot failure classification is wrong for $($case.failure.GetType().Name) '$($case.failure.Message)'" } }
        if ($IsWindows) {
            # A validation bound to the kill-on-close job takes its children down when killed.
            $source = "`$ErrorActionPreference = 'Stop'; . '$((Join-Path $PSScriptRoot 'harness-state.ps1').Replace("'", "''"))'; Enable-ProcessTreeKillOnExit 3> `$null; if (-not `$script:ProcessTreeJob) { throw 'not bound' }; [Console]::Out.WriteLine('REUSE ' + `$env:MSBUILDDISABLENODEREUSE + ' ' + `$env:DOTNET_CLI_USE_MSBUILD_SERVER); `$start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id `$PID).Path); `$start.UseShellExecute = `$false; foreach (`$a in @('-NoProfile', '-Command', 'Start-Sleep 600')) { `$start.ArgumentList.Add(`$a) }; `$child = [Diagnostics.Process]::Start(`$start); [Console]::Out.WriteLine('CHILD ' + `$child.Id); [Console]::Out.Flush(); Start-Sleep 600"
            $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
            $start.UseShellExecute = $false; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
            # The child must set the variables itself (this process may already be bound).
            foreach ($name in @('MSBUILDDISABLENODEREUSE', 'DOTNET_CLI_USE_MSBUILD_SERVER')) { $null = $start.Environment.Remove($name) }
            foreach ($argument in @('-NoProfile', '-NonInteractive', '-EncodedCommand', [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($source)))) { $start.ArgumentList.Add($argument) }
            $bound = [Diagnostics.Process]::Start($start)
            $holders.Add($bound)
            $errors = $bound.StandardError.ReadToEndAsync()
            $reuse = $bound.StandardOutput.ReadLineAsync()
            if (-not $reuse.Wait(120000) -or "$($reuse.Result)" -cne 'REUSE 1 0') { try { $bound.Kill($true) } catch { }; throw "a bound validation did not disable MSBuild node reuse: $($reuse.Result) $($errors.GetAwaiter().GetResult())" }
            $line = $bound.StandardOutput.ReadLineAsync()
            if (-not $line.Wait(120000) -or "$($line.Result)" -notmatch '^CHILD (?<pid>\d+)$') { try { $bound.Kill($true) } catch { }; throw "the bound validation did not start its child: $($line.Result) $($errors.GetAwaiter().GetResult())" }
            $grandchild = Get-Process -Id ([int] $Matches.pid)
            $bound.Kill($false); $bound.WaitForExit()
            if (-not $grandchild.WaitForExit(15000)) { $grandchild.Kill(); throw 'a killed validation left its child process running' }
        }
        foreach ($step in $script:S3SlotSteps) { if (-not (Test-ProfileNeedsS3Slot ([pscustomobject]@{ rootSteps = @('doctor', $step) }))) { throw "a profile with '$step' does not take the slot" } }
    }
    finally {
        foreach ($process in $holders) { try { if (-not $process.HasExited) { $process.Kill($true); $process.WaitForExit() } } catch { }; $process.Dispose() }
        foreach ($slot in @($script:S3Slots.Values)) { if ($slot.directory -ceq [IO.Path]::GetFullPath($directory)) { Exit-S3Slot $slot } }
        Remove-GeneratedDirectory $directory 'buk-harness-slot-*'
    }
}

# The inert-path list and its floor, then land -Rebase on the fixture repository:
# collisions with slice paths (exact, case variant, directory), a conflicting
# rebase, rewritten history and a changed standard all leave the branch, other
# branches (even with rebase.updateRefs) and the remotes unchanged; after a
# rebase the rebasing process runs nothing more and hands the landing to a
# harness process of the rebased tree; inert upstream carries review and
# evidence (only the cheap steps rerun); forged carry-over records, unreviewed
# content or modes under the reviewed paths are refused; a chain keeps the
# original reviewed and evidence identities; another writer's branch copy is
# never overwritten; a non-inert upstream reruns the whole profile with the
# carried review, and after a failed rerun land -Rebase resumes from the
# rebased branch and replaces the earlier branch copy by lease.
function Test-CarryOverFixture([string] $Root, [scriptblock] $MakeReceipt) {
    $rules = ConvertFrom-PathRuleBlock ([IO.File]::ReadAllText((Join-Path $Root 'development/validation-policy.md'))) 'buk-inert-paths' 'live list'
    foreach ($path in @('roadmap/plan.md', 'roadmap/slices/X-001.md', 'development/agent-workflow.md', 'CONTEXT.md', 'README.md')) { if (-not (Test-InertPath $path $rules)) { throw "inert path not admitted: $path" } }
    foreach ($path in @('ROADMAP/plan.md', 'roadmap/plan.MD', 'roadmap/data.json', 'development/Buk-Code-Standards.md', 'roadmap/compiler-modularization/source-inventory.json', 'development/buk-code-standards.md', 'development/fsharp-code-standards.md',
        'development/validation-policy.md', 'development/agent-workflow-profiles.json', 'status/compiler-primitives.json', 'language/types.md', 'src/Buk.Mir/README.md', 'SRC/Buk.Mir/README.md',
        'tools/README.md', 'AGENTS.md', 'tests/corpus/README.md', 'lib/Std.IO/README.md', 'lib/Std.Sys.X/include/README.md', 'dogfood/App/README.md')) {
        if (Test-InertPath $path $rules) { throw "non-inert path admitted as inert: $path" }
    }
    $everything = [pscustomobject]@{ include = @('^.*$'); exclude = @() }
    foreach ($path in @('development/validation-policy.md', 'src/Buk.Mir/Mir.fs', 'status/project-state.json')) { if (Test-InertPath $path $everything) { throw "the inert floor admitted $path" } }
    $block = "``````buk-inert-paths`n+ ^roadmap/.+\.md$`n``````"
    foreach ($case in @(
        @('no block', 'text only', 'exactly one buk-inert-paths block'), @('two blocks', "$block`n$block", 'exactly one buk-inert-paths block'),
        @('unanchored', "``````buk-inert-paths`n+ roadmap/.+\.md$`n``````", "is not '+ ^regex'"), @('invalid regex', "``````buk-inert-paths`n+ ^(roadmap`n``````", 'pattern is invalid'),
        @('only excludes', "``````buk-inert-paths`n- ^src/`n``````", 'includes no path')
    )) { Assert-HarnessRejects "inert block $($case[0])" $case[2] { ConvertFrom-PathRuleBlock $case[1] 'buk-inert-paths' 'fixture' } }

    $carryLog = [Collections.Generic.List[string]]::new()
    $carryFail = ''
    $productionRunner = $script:ProfileRunner
    $productionContinuation = $script:LandContinuation
    $script:ProfileRunner = @{
        run = { param($step, $profileName, $mode) $carryLog.Add($step); if ($step -ceq $carryFail) { throw "fixture $step failed" }; [ordered]@{ step = $step; result = 'passed'; commands = @(); tests = @(); numericPolicy = @() } }
        start = { throw 'the fixture profile has no concurrent steps' }; complete = { throw 'unexpected' }; stop = { }
    }
    # The rebasing process must run nothing after the rebase: it only hands off.
    $stopAfterRebase = { param($ReceiptPath, $PreRebaseHead) $carryLog.Add("continue"); $preRebaseHeads.Add($PreRebaseHead) }
    $preRebaseHeads = [Collections.Generic.List[string]]::new()
    # The rebasing process binds its tree before the continuation (the binding itself
    # is exercised by Test-S3SlotFixture); here it only records the order.
    function Enable-ProcessTreeKillOnExit { $carryLog.Add('bind') }
    $continueInProcess = { param($ReceiptPath, $PreRebaseHead) $carryLog.Add('continue'); Invoke-SliceLand $ReceiptPath -Rebase }
    $script:LandContinuation = $stopAfterRebase
    $advance = {
        param([hashtable] $Files)
        $tip = Update-OriginMain
        $commit = New-FixtureCommit (New-FixtureTree "$tip^{tree}" $Files) $tip 'Upstream fixture'
        $null = Invoke-HarnessGit @('push', 'origin', "${commit}:refs/heads/main")
        return Update-OriginMain
    }
    $resetMain = { param($Commit) $null = Invoke-HarnessGit @('push', '--force', 'origin', "${Commit}:refs/heads/main"); $null = Update-OriginMain }
    $assertUnchanged = {
        param($Name, $Head, $MainTip)
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -cne $Head -or -not (Test-CleanWorktree) -or (Get-RemoteTip 'refs/heads/main') -cne $MainTip -or
            (Invoke-HarnessGit @('rev-parse', 'refs/heads/carry-backup')).Trim() -cne $backup -or
            (Test-Path -LiteralPath (Join-Path $Root '.git/rebase-merge')) -or (Test-Path -LiteralPath (Join-Path $Root '.git/rebase-apply'))) { throw "$Name changed a branch, the worktree or the remote" }
    }
    try {
        $mainHead = Update-OriginMain
        $null = Invoke-HarnessGit @('checkout', '-b', 'slice/carry')
        $null = Set-FixtureFile 'carry/slice.txt' 'slice change'
        $null = Set-FixtureFile 'scratch.txt' 'intermediate'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Carry fixture')
        # A second branch on a slice commit, with rebase.updateRefs on, must never move.
        $null = Invoke-HarnessGit @('branch', 'carry-backup')
        $backup = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $null = Invoke-HarnessGit @('config', 'rebase.updateRefs', 'true')
        $null = Invoke-HarnessGit @('rm', '--quiet', 'scratch.txt'); $null = Invoke-HarnessGit @('commit', '-m', 'Carry fixture cleanup')
        $sliceHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $first = Join-Path $Root '.buk/carry-first.json'
        Copy-Item -LiteralPath (& $MakeReceipt (Get-CandidateIdentity -Fetch)) -Destination $first
        $firstReceipt = Read-Json $first
        $expected = @('land', '-Rebase', '-Receipt', $first, '-WaitMinutes', "$($script:SlotWaitMinutes)") -join "`n"
        if ((@(Get-LandContinuationArguments $first) -join "`n") -cne $expected) { throw 'the landing continuation is not a fresh land -Rebase process of the rebased tree' }
        # The production continuation runs tools/buk.ps1 of the (rebased) worktree,
        # from inside that worktree (the one-root rule), with the land arguments,
        # and turns its failure into the recovery message.
        $marker = Join-Path $Root '.buk/continuation.txt'
        $stub = Set-FixtureFile 'tools/buk.ps1' "[IO.File]::WriteAllText('$($marker.Replace("'", "''"))', (Get-Location).ProviderPath + '|' + (`$args -join ' ')); exit 3"
        Push-Location -LiteralPath (Split-Path -Parent $Root)
        try { Assert-HarnessRejects 'failing continuation' "failed (exit 3); the branch stays rebased. Fix the cause and rerun land -Rebase -Receipt $first, or restore the pre-rebase branch with git reset --hard $sliceHead" { & $productionContinuation $first $sliceHead } }
        finally { Pop-Location; Remove-Item -LiteralPath (Split-Path -Parent $stub) -Recurse -Force }
        if ([IO.File]::ReadAllText($marker) -cne "$Root|$($expected.Replace("`n", ' '))") { throw "the landing continuation did not run in its worktree: $([IO.File]::ReadAllText($marker))" }
        Remove-Item -LiteralPath $marker

        # Refusals before or after the rebase leave everything unchanged.
        foreach ($case in @(
            @{ name = 'upstream slice path'; files = @{ 'carry/slice.txt' = 'upstream' }; expected = 'changed slice paths (carry/slice.txt)' },
            @{ name = 'case-variant slice path'; files = @{ 'Carry/Slice.txt' = 'upstream' }; expected = 'changed slice paths (carry/slice.txt)' },
            @{ name = 'directory collision'; files = @{ 'carry' = 'a file where the slice has a directory' }; expected = 'changed slice paths (carry/slice.txt)' },
            @{ name = 'conflicting rebase'; files = @{ 'scratch.txt' = 'upstream content' }; expected = 'conflicted; aborted with no change' },
            @{ name = 'changed standard'; files = @{ 'development/buk-code-standards.md' = 'edited standard' }; expected = 'review standard is missing or changed' }
        )) {
            $tip = & $advance $case.files
            Assert-HarnessRejects "land -Rebase $($case.name)" $case.expected { Invoke-SliceLand $first -Rebase }
            & $assertUnchanged $case.name $sliceHead $tip
            & $resetMain $mainHead
        }
        # A failed receipt, an unrelated extra commit and a merged origin/main are refused unchanged.
        $failedReceipt = Join-Path $Root '.buk/carry-failed.json'
        Copy-Item -LiteralPath $first -Destination $failedReceipt -Force
        Edit-FixtureJson $failedReceipt { param($r) $r.result = 'failed' }
        $tip = & $advance @{ 'roadmap/zero.md' = '# Zero' }
        Assert-HarnessRejects 'land -Rebase failed receipt' 'requires a passing' { Invoke-SliceLand $failedReceipt -Rebase }
        & $assertUnchanged 'failed receipt' $sliceHead $tip
        Copy-Item -LiteralPath $first -Destination $failedReceipt -Force
        Edit-FixtureJson $failedReceipt { param($r) $r.schemaVersion = 'buk.validation-receipt.v2' }
        Assert-HarnessRejects 'land -Rebase older receipt schema' 'requires a passing' { Invoke-SliceLand $failedReceipt -Rebase }
        & $assertUnchanged 'older receipt schema' $sliceHead $tip
        $null = Invoke-HarnessGit @('merge', '--no-ff', '--quiet', '-m', 'Merge origin/main', 'refs/remotes/origin/main')
        $merged = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        Assert-HarnessRejects 'land -Rebase merge commit' 'requires linear slice history' { Invoke-SliceLand $first -Rebase }
        & $assertUnchanged 'merge commit' $merged $tip
        $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', $sliceHead)
        $extra = Set-FixtureFile 'carry/extra.txt' 'unreviewed'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Unreviewed extra commit')
        $extraHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        Assert-HarnessRejects 'land -Rebase extra commit' 'neither the receipt candidate nor a rebased carry-over' { Invoke-SliceLand $first -Rebase }
        & $assertUnchanged 'extra commit' $extraHead $tip
        $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', $sliceHead)
        & $resetMain $mainHead
        $unrelated = New-FixtureCommit (New-FixtureTree '' @{ 'unrelated.txt' = 'rewritten history' }) '' 'Unrelated history'
        & $resetMain $unrelated
        Assert-HarnessRejects 'land -Rebase rewritten history' 'is not an ancestor' { Invoke-SliceLand $first -Rebase }
        & $assertUnchanged 'rewritten history' $sliceHead $unrelated
        & $resetMain $mainHead
        if ($carryLog.Count) { throw "a refused carry-over ran steps: $($carryLog -join ',')" }

        # Inert upstream: the rebasing process only rebases and hands off; the
        # continuation carries review and evidence and reruns only the cheap steps.
        $tip = & $advance @{ 'roadmap/one.md' = '# One' }
        Assert-HarnessRejects 'land without -Rebase' 'run land -Rebase' { Invoke-SliceLand $first }
        Invoke-SliceLand $first -Rebase
        if (($preRebaseHeads -join ',') -cne $sliceHead) { throw "the continuation was not given the pre-rebase commit: $($preRebaseHeads -join ',')" }
        $carryLog.Remove('bind') | Out-Null
        if (($carryLog -join ',') -cne 'continue' -or (Invoke-HarnessGit @('merge-base', 'HEAD', $tip)).Trim() -cne $tip -or (Get-RemoteTip 'refs/heads/main') -cne $tip -or
            (Invoke-HarnessGit @('rev-parse', 'refs/heads/carry-backup')).Trim() -cne $backup) { throw "the rebase stage did more than rebase and hand off: $($carryLog -join ',')" }
        $secondPath = New-CarryOverReceipt $firstReceipt
        $second = Read-Json $secondPath
        if (($carryLog -join ',') -cne 'continue,truth,diff-check') { throw "inert carry-over reran the wrong steps: $($carryLog -join ',')" }
        if ((@(Get-ChangedPaths $firstReceipt.treeIdentity $second.treeIdentity) -join ',') -cne 'roadmap/one.md') { throw 'the rebased candidate is not the slice on the new base' }
        if ($second.carryOver.review.reviewedIdentity.treeIdentity -cne $firstReceipt.treeIdentity -or $second.carryOver.evidence.rule -cne 'inert-upstream' -or
            $second.carryOver.evidence.evidenceIdentity.treeIdentity -cne $firstReceipt.treeIdentity -or $second.baseIdentity -cne $tip -or
            (@($second.results | ForEach-Object { "$($_.step)=$($_.execution)" }) -join ',') -cne 'doctor=carried,truth=carry-over-rerun,harness-self-test=carried,diff-check=carry-over-rerun') { throw 'the inert carry-over receipt records the wrong rules' }
        Assert-PublishableReceipt $second

        # Forged carry-over records and unreviewed content are refused.
        $forged = Join-Path $Root '.buk/carry-forged.json'
        foreach ($case in @(
            @{ name = 'forged patch identity'; expected = 'recorded patch identity is not'; edit = { param($r) $r.carryOver.review.patchIdentity = 'a' * 64 } },
            @{ name = 'unreviewed content at a reviewed path'; expected = 'patch identity differs'; edit = { param($r) $r.treeIdentity = New-FixtureTree $r.treeIdentity @{ 'carry/slice.txt' = 'unreviewed change' } } },
            @{ name = 'unreviewed mode at a reviewed path'; expected = 'patch identity differs'; edit = { param($r) $r.treeIdentity = New-FixtureTree $r.treeIdentity @{ 'carry/slice.txt' = 'slice change' } -Mode '100755' } },
            @{ name = 'non-inert source claimed inert'; expected = 'non-inert paths differ from the tree the evidence ran on: src/Hidden.fs'; edit = { param($r) $r.carryOver.evidence.evidenceIdentity.treeIdentity = New-FixtureTree $r.carryOver.evidence.evidenceIdentity.treeIdentity @{ 'src/Hidden.fs' = 'module Hidden' } } },
            @{ name = 'policy owner claimed inert'; expected = 'non-inert paths differ from the tree the evidence ran on: development/validation-policy.md'; edit = { param($r) $r.carryOver.evidence.evidenceIdentity.treeIdentity = New-FixtureTree $r.carryOver.evidence.evidenceIdentity.treeIdentity @{ 'development/validation-policy.md' = 'older policy' } } },
            @{ name = 'cheap step not rerun'; expected = "step 'truth' must be carry-over-rerun"; edit = { param($r) $r.results[1].execution = 'carried' } },
            @{ name = 'unmarked carried step'; expected = "step 'doctor' must be carried"; edit = { param($r) $r.results[0].PSObject.Properties.Remove('execution') } },
            @{ name = 'unknown review rule'; expected = "unknown review rule 'tree'"; edit = { param($r) $r.carryOver.review.rule = 'tree' } },
            @{ name = 'unknown evidence rule'; expected = "unknown evidence rule 'trusted'"; edit = { param($r) $r.carryOver.evidence.rule = 'trusted' } },
            @{ name = 'rerun rule over carried evidence'; expected = 'must come from a full run'; edit = { param($r) $r.carryOver.evidence.rule = 'rerun' } },
            @{ name = 'reviewed identity replaced by the receipt'; expected = 'settled identity changed'; edit = { param($r) foreach ($field in @('baseIdentity', 'trackedContentDigest', 'treeIdentity')) { $r.carryOver.review.reviewedIdentity.$field = $r.$field } } },
            @{ name = 'carried steps without a record'; expected = 'without a carryOver record contains carried'; edit = { param($r) $r.PSObject.Properties.Remove('carryOver') } }
        )) {
            Copy-Item -LiteralPath $secondPath -Destination $forged -Force
            Edit-FixtureJson $forged $case.edit
            Assert-HarnessRejects $case.name $case.expected { Assert-PublishableReceipt (Read-Json $forged) }
        }

        # A chain compares against the original reviewed identity and evidence tree.
        $carryLog.Clear()
        $tip = & $advance @{ 'CONTEXT.md' = '# Context' }
        Invoke-SliceLand $secondPath -Rebase
        $carryLog.Remove('bind') | Out-Null
        $thirdPath = New-CarryOverReceipt (Read-Json $secondPath)
        $third = Read-Json $thirdPath
        if ($third.carryOver.review.reviewedIdentity.treeIdentity -cne $firstReceipt.treeIdentity -or $third.carryOver.evidence.evidenceIdentity.treeIdentity -cne $firstReceipt.treeIdentity -or
            (@($third.carryOver.evidence.differingPaths) -join ',') -cne 'CONTEXT.md,roadmap/one.md' -or ($carryLog -join ',') -cne 'continue,truth,diff-check') { throw 'a chained carry-over lost the original identities' }

        # Another writer's copy of the slice branch is never overwritten; this slice's
        # own earlier copy is replaced by a lease pinned to exactly that commit.
        $head = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $foreignBranch = New-FixtureCommit (New-FixtureTree "$sliceHead^{tree}" @{ 'carry/other.txt' = 'another writer' }) $sliceHead 'Another writer'
        $null = Invoke-HarnessGit @('push', 'origin', "${foreignBranch}:refs/heads/slice/carry")
        Assert-HarnessRejects 'land over another writer''s branch copy' 'slice branch push was rejected' { Invoke-SliceLand $thirdPath -Rebase }
        if ((Get-RemoteTip 'refs/heads/main') -cne $tip -or (Get-RemoteTip 'refs/heads/slice/carry') -cne $foreignBranch) { throw 'a refused branch push changed main or the other writer''s branch' }
        $null = Invoke-HarnessGit @('push', '--force', 'origin', "${sliceHead}:refs/heads/slice/carry")
        if ((@(Get-SliceBranchPush 'slice/carry' $head @($firstReceipt.treeIdentity)) -join ' ') -cne "push --force-with-lease=refs/heads/slice/carry:$sliceHead origin ${head}:refs/heads/slice/carry" -or
            (@(Get-SliceBranchPush 'slice/carry' $head @()) -join ' ') -cne "push origin ${head}:refs/heads/slice/carry") { throw 'the branch push is not a lease pinned to the earlier copy' }
        Invoke-SliceLand $thirdPath -Rebase
        if ((Get-RemoteTip 'refs/heads/main') -cne $head -or (Get-RemoteTip 'refs/heads/slice/carry') -cne $head) { throw 'the carried receipt did not land' }

        # Non-inert upstream: the whole profile reruns with the carried review. A
        # failed rerun leaves the rebased branch; land -Rebase resumes from it.
        $null = Invoke-HarnessGit @('checkout', 'main'); $null = Invoke-HarnessGit @('merge', '--ff-only', 'refs/remotes/origin/main')
        $null = Invoke-HarnessGit @('checkout', '-b', 'slice/carry-rerun')
        $null = Set-FixtureFile 'carry/rerun.txt' 'rerun change'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '-m', 'Rerun fixture')
        $rerunHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/slice/carry-rerun')
        $rerunReceipt = & $MakeReceipt (Get-CandidateIdentity -Fetch)
        $policy = [IO.File]::ReadAllText((Join-Path $Root 'development/validation-policy.md'))
        $tip = & $advance @{ 'development/validation-policy.md' = ($policy + "`nUpstream policy prose.`n") }
        $carryLog.Clear(); $carryFail = 'harness-self-test'
        $script:LandContinuation = $continueInProcess
        Assert-HarnessRejects 'failing rerun' 'fixture harness-self-test failed' { Invoke-SliceLand $rerunReceipt -Rebase }
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ceq $rerunHead -or (Invoke-HarnessGit @('merge-base', 'HEAD', $tip)).Trim() -cne $tip -or
            (Get-RemoteTip 'refs/heads/main') -cne $tip -or (Get-RemoteTip 'refs/heads/slice/carry-rerun') -cne $rerunHead) { throw 'a failed rerun did not leave the rebased branch with main and the branch copy unchanged' }
        if ($carryLog[0] -cne 'bind' -or $carryLog[1] -cne 'continue') { throw "the rebasing process did not bind before its continuation: $($carryLog -join ',')" }
        $carryLog.Clear(); $carryFail = ''
        Invoke-SliceLand $rerunReceipt -Rebase
        $landed = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $final = Read-Json (Join-Path $Root ".buk/receipts/foundation/$tip-$(Get-TrackedContentDigest).json")
        if (($carryLog -join ',') -cne 'doctor,truth,harness-self-test,diff-check' -or $final.carryOver.evidence.rule -cne 'rerun' -or $final.treeIdentity -cne (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -or
            @($final.results | Where-Object { $_.execution }).Count -or (Get-RemoteTip 'refs/heads/main') -cne $landed -or (Get-RemoteTip 'refs/heads/slice/carry-rerun') -cne $landed) { throw "a resumed land -Rebase did not rerun the profile and land by lease: $($carryLog -join ',')" }
    }
    finally {
        $script:ProfileRunner = $productionRunner
        $script:LandContinuation = $productionContinuation
        try { $null = Invoke-HarnessGit @('rebase', '--abort') } catch { }
        try { $null = Invoke-HarnessGit @('config', '--unset', 'rebase.updateRefs') } catch { }
        $null = Invoke-HarnessGit @('checkout', '--force', 'main')
        $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', 'refs/remotes/origin/main')
        try { $null = Invoke-HarnessGit @('branch', '-D', 'carry-backup') } catch { }
    }
}

# The docs profile: exactly truth and diff-check without the S3 slot; the
# published buk-docs-paths list, its floor and its block format; then, on the
# fixture repository, validate, land and publish refuse code, ledger, standard,
# floor and renamed paths (a code path committed under a docs receipt too); the
# candidate's own edit of the list does not widen its eligibility; a docs
# receipt validates without the slot, a stale one is refused, land -Rebase
# reruns truth and diff-check on the rebased tree and lands, and an upstream
# list change that drops a slice path refuses the rebased landing.
function Test-DocsProfileFixture([string] $Root) {
    $docs = (Read-Profiles).profiles.docs
    if ($null -eq $docs -or (@($docs.rootSteps) -join ',') -cne 'truth,diff-check' -or $docs.numericPolicyMode -or (Test-ProfileNeedsS3Slot $docs)) { throw 'the docs profile is not exactly truth and diff-check without the S3 slot' }
    $policyPath = Join-Path $Root 'development/validation-policy.md'
    $rules = ConvertFrom-PathRuleBlock ([IO.File]::ReadAllText($policyPath)) 'buk-docs-paths' 'live list'
    foreach ($path in @('roadmap/roadmap.md', 'roadmap/slices/X-001.md', 'development/agent-workflow.md', 'development/slice-review-policy.md', 'development/decision-log.md',
        'language/ownership.md', 'language/types.md', 'language/borrowing.md', 'std/charter.md', 'compiler/diagnostics.md', 'compiler/services-tooling.md', 'CONTEXT.md', 'README.md', 'AI.md', 'AGENTS.md')) {
        if (-not (Test-DocsPath $path $rules)) { throw "docs path not admitted: $path" }
    }
    foreach ($path in @('development/validation-policy.md', 'development/buk-code-standards.md', 'development/buk-stdlib-code-standards.md', 'development/fsharp-code-standards.md',
        'development/agent-workflow-profiles.json', 'development/test-affinity.json', 'development/sub/notes.md', 'status/project-state.json', 'status/notes.md', 'tools/README.md',
        'src/Buk.Mir/README.md', 'tests/corpus/README.md', 'lib/Std.IO/README.md', 'dogfood/bsum/README.md', '.claude/agents/buk-reviewer.md', '.claude/skills/buk-slice/SKILL.md',
        '.agents/skills/buk-stdlib/SKILL.md', 'CLAUDE.md', 'optimization/simd.md', 'roadmap/data.json', 'ROADMAP/plan.md', 'roadmap/plan.MD', 'Language/types.md',
        'development/Buk-Code-Standards.md', 'development/FSHARP-code-standards.md')) {
        if (Test-DocsPath $path $rules) { throw "path admitted as docs-eligible: $path" }
    }
    $everything = [pscustomobject]@{ include = @('^.*$'); exclude = @() }
    foreach ($path in @('development/validation-policy.md', 'Development/Validation-Policy.md', 'status/x.md', 'Status/x.md', 'tools/x.md', 'SRC/x.md', 'tests/x.md', 'lib/x.md', 'Dogfood/x.md', '.claude/x.md', '.Agents/x.md', 'notes.txt', 'notes.MD')) {
        if (Test-DocsPath $path $everything) { throw "the docs floor admitted $path" }
    }
    if (-not (Test-DocsPath 'elsewhere/notes.md' $everything)) { throw 'the docs floor refused a path the list admits' }
    $block = "``````buk-docs-paths`n+ ^roadmap/.+\.md$`n``````"
    foreach ($case in @(
        @('missing', "``````buk-inert-paths`n+ ^roadmap/.+\.md$`n``````", 'exactly one buk-docs-paths block'), @('duplicated', "$block`n$block", 'exactly one buk-docs-paths block'),
        @('unanchored', "``````buk-docs-paths`n+ roadmap/.+\.md$`n``````", "is not '+ ^regex'"), @('invalid regex', "``````buk-docs-paths`n+ ^(roadmap`n``````", 'pattern is invalid'),
        @('only excludes', "``````buk-docs-paths`n- ^src/`n``````", 'includes no path')
    )) { Assert-HarnessRejects "docs block $($case[0])" $case[2] { ConvertFrom-PathRuleBlock $case[1] 'buk-docs-paths' 'fixture' } }
    Assert-HarnessRejects 'unknown policy block' 'unknown policy path block' { ConvertFrom-PathRuleBlock $block 'buk-other-paths' 'fixture' }

    # Coverage against the published list at a base commit; renames count at both paths.
    $base = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
    Assert-ProfileCoversChanges 'docs' $docs @('roadmap/plan.md', 'language/types.md', 'CONTEXT.md', 'AGENTS.md') $base
    Assert-HarnessRejects 'docs coverage without a base' 'no base commit was given' { Assert-ProfileCoversChanges 'docs' $docs @('roadmap/plan.md') '' }
    foreach ($path in @('tools/buk.ps1', 'status/project-state.json', 'development/validation-policy.md', 'development/buk-code-standards.md', '.claude/agents/buk-reviewer.md', 'lib/Std.IO/README.md', 'CLAUDE.md')) {
        Assert-HarnessRejects "docs coverage of $path" "not eligible: $path" { Assert-ProfileCoversChanges 'docs' $docs @('roadmap/plan.md', $path) $base }
    }
    Assert-HarnessRejects 'docs coverage of compiler source' 'lacks the release-build and tests' { Assert-ProfileCoversChanges 'docs' $docs @('roadmap/plan.md', 'src/Buk.Mir/Mir.fs') $base }
    # The rule follows the steps, not the name: any profile without build+tests or the harness self-test.
    Assert-HarnessRejects 'weak profile of another name' "profile 'weak' runs no build, test or harness self-test" { Assert-ProfileCoversChanges 'weak' ([pscustomobject]@{ rootSteps = @('truth') }) @('tools/x.ps1') $base }
    $withTool = New-FixtureCommit (New-FixtureTree "$base^{tree}" @{ 'tools/notes.md' = '# Notes' }) $base 'Tool notes'
    $renamed = New-FixtureTree "$withTool^{tree}" @{ 'roadmap/notes.md' = '# Notes' } @('tools/notes.md')
    if ((@(Get-ChangedPaths $withTool $renamed) -join ',') -cne 'roadmap/notes.md,tools/notes.md') { throw 'the rename fixture does not change both paths' }
    Assert-HarnessRejects 'docs rename out of tools/' 'not eligible: tools/notes.md' { Assert-ProfileCoversChanges 'docs' $docs @(Get-ChangedPaths $withTool $renamed) $withTool }

    $docsLog = [Collections.Generic.List[string]]::new()
    $productionRunner = $script:ProfileRunner
    $productionContinuation = $script:LandContinuation
    $script:ProfileRunner = @{
        run = {
            param($step, $profileName, $mode)
            $probe = Open-S3SlotHandle (Get-S3SlotDirectory)
            if ($null -eq $probe) { throw "docs step $step ran under the S3 slot" }
            $probe.Dispose()
            $docsLog.Add($step)
            [ordered]@{ step = $step; result = 'passed'; commands = @(); tests = @(); numericPolicy = @() }
        }
        start = { throw 'the docs profile has no concurrent steps' }; complete = { throw 'unexpected' }; stop = { }
    }
    function Enable-ProcessTreeKillOnExit { $docsLog.Add('bind') }
    $script:LandContinuation = { param($ReceiptPath, $PreRebaseHead) Invoke-SliceLand $ReceiptPath -Rebase }
    $docsReview = {
        param($identity, [string] $name = 'docs')
        $review = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview -Name $name
        Edit-FixtureJson $review { param($r) $r.profile = 'docs' }
        return $review
    }
    # A docs receipt written without validate, as a harness without this gate would.
    $handReceipt = {
        param($identity)
        $receiptPath = Join-Path $script:RepositoryRoot '.buk/docs-hand-receipt.json'
        Write-HarnessJson $receiptPath ([ordered]@{
            schemaVersion = $script:ReceiptSchema; result = 'passed'; profile = 'docs'; profileIdentity = Get-JsonIdentity $docs
            baseIdentity = $identity.baseIdentity; trackedContentDigest = $identity.trackedContentDigest; treeIdentity = $identity.treeIdentity
            review = Read-ReviewEvidence (& $docsReview $identity 'docs-hand') 'docs' $identity; toolchainIdentity = Get-JsonIdentity (Get-ToolchainReceipt)
            results = @($docs.rootSteps | ForEach-Object { [ordered]@{ step = $_; result = 'passed' } })
        })
        return $receiptPath
    }
    $restoreMain = { $null = Invoke-HarnessGit @('checkout', '--force', '--quiet', 'main'); $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', 'refs/remotes/origin/main'); $null = Invoke-HarnessGit @('clean', '-fdq') }
    $advance = {
        param([hashtable] $Files)
        $tip = Update-OriginMain
        $commit = New-FixtureCommit (New-FixtureTree "$tip^{tree}" $Files) $tip 'Upstream docs fixture'
        $null = Invoke-HarnessGit @('push', 'origin', "${commit}:refs/heads/main")
        return Update-OriginMain
    }
    try {
        & $restoreMain
        # validate refuses ineligible worktree candidates before reading any review.
        foreach ($case in @(
            @{ name = 'compiler source'; files = @{ 'src/Fixture.fs' = 'module Fixture' }; expected = 'lacks the release-build and tests' },
            @{ name = 'harness script'; files = @{ 'tools/sneak.ps1' = 'exit 0' }; expected = 'not eligible: tools/sneak.ps1' },
            @{ name = 'status ledger'; files = @{ 'status/project-state.json' = '{}' }; expected = 'not eligible: status/project-state.json' },
            @{ name = 'hashed standard'; files = @{ 'development/buk-code-standards.md' = 'edited standard' }; expected = 'not eligible: development/buk-code-standards.md' },
            @{ name = 'agent configuration'; files = @{ '.claude/agents/extra.md' = 'agent' }; expected = 'not eligible: .claude/agents/extra.md' }
        )) {
            foreach ($entry in $case.files.GetEnumerator()) { $null = Set-FixtureFile $entry.Key $entry.Value }
            $null = Set-FixtureFile 'roadmap/docs-fixture.md' '# Docs fixture'
            Assert-HarnessRejects "validate docs over $($case.name)" $case.expected { Invoke-Profile 'docs' '' }
            & $restoreMain
        }
        # The candidate's own list edit admits extra/ in its tree, never at its base.
        $policy = [IO.File]::ReadAllText($policyPath)
        [IO.File]::WriteAllText($policyPath, $policy.Replace("``````buk-docs-paths`n", "``````buk-docs-paths`n+ ^extra/.+\.md$`n"))
        if (-not (Test-DocsPath 'extra/notes.md' (ConvertFrom-PathRuleBlock ([IO.File]::ReadAllText($policyPath)) 'buk-docs-paths' 'edited list'))) { throw 'the edited fixture list does not admit extra/' }
        $null = Set-FixtureFile 'extra/notes.md' '# Extra'
        Assert-HarnessRejects 'docs coverage under the candidate''s own list' 'not eligible: extra/notes.md' { Assert-ProfileCoversChanges 'docs' $docs @('extra/notes.md') $base }
        Assert-HarnessRejects 'validate docs with a self-widened list' 'not eligible: development/validation-policy.md, extra/notes.md' { Invoke-Profile 'docs' '' }
        & $restoreMain
        # publish refuses a hand-made docs receipt over a ledger change.
        $null = Set-FixtureFile 'status/project-state.json' '{}'
        $null = Set-FixtureFile 'roadmap/docs-fixture.md' '# Docs fixture'
        $ledgerReceipt = & $handReceipt (Get-CandidateIdentity)
        Assert-HarnessRejects 'publish docs receipt over a ledger' 'not eligible: status/project-state.json' { Invoke-ReviewedPublish $ledgerReceipt 'Must not publish' }
        & $restoreMain
        # publish (main-checkout route) accepts a validated docs receipt.
        $null = Set-FixtureFile 'roadmap/docs-publish.md' '# Published docs'
        $publishReceipt = Invoke-Profile 'docs' (& $docsReview (Get-CandidateIdentity -Fetch))
        Invoke-ReviewedPublish $publishReceipt 'Docs publish fixture'
        if ((Get-RemoteTip 'refs/heads/main') -cne (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -or (Invoke-HarnessGit @('rev-parse', 'HEAD^{tree}')).Trim() -cne (Read-Json $publishReceipt).treeIdentity) { throw 'the docs receipt was not published' }
        $null = Update-OriginMain
        $docsLog.Clear()
        & $restoreMain

        # A docs slice validates without the slot and records exactly its steps.
        $null = Invoke-HarnessGit @('checkout', '--quiet', '-b', 'slice/docs')
        $null = Set-FixtureFile 'language/docs-fixture.md' '# Language fixture'
        $null = Set-FixtureFile 'roadmap/docs-fixture.md' '# Docs fixture'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', 'Docs fixture')
        $docsHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $identity = Get-CandidateIdentity -Fetch
        $receiptPath = Invoke-Profile 'docs' (& $docsReview $identity)
        $receipt = Read-Json $receiptPath
        if (($docsLog -join ',') -cne 'truth,diff-check' -or $receipt.profile -cne 'docs' -or (@($receipt.results.step) -join ',') -cne 'truth,diff-check' -or
            -not $receiptPath.Replace('\', '/').Contains('/.buk/receipts/docs/', [StringComparison]::Ordinal)) { throw "the docs validation ran the wrong steps or wrote the wrong receipt: $($docsLog -join ',')" }
        Assert-PublishableReceipt $receipt
        # Code or ledger paths forged into the docs receipt are refused.
        $forged = Join-Path $Root '.buk/docs-forged.json'
        foreach ($path in @('tools/sneak.ps1', 'status/language-capabilities.json')) {
            Copy-Item -LiteralPath $receiptPath -Destination $forged -Force
            Edit-FixtureJson $forged { param($r) $r.treeIdentity = New-FixtureTree $r.treeIdentity @{ $path = 'sneaked' } }
            Assert-HarnessRejects "docs receipt forged over $path" "not eligible: $path" { Assert-PublishableReceipt (Read-Json $forged) }
        }
        # land refuses a committed code path under a hand-made docs receipt.
        $null = Set-FixtureFile 'tools/sneak.ps1' 'exit 0'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', 'Sneaked harness change')
        $sneakReceipt = & $handReceipt (Get-CandidateIdentity -Fetch)
        Assert-HarnessRejects 'land docs receipt over a harness script' 'not eligible: tools/sneak.ps1' { Invoke-SliceLand $sneakReceipt }
        if ((Get-RemoteTip 'refs/heads/main') -cne (Update-OriginMain) -or (Get-RemoteTip 'refs/heads/slice/docs')) { throw 'a refused docs landing pushed something' }
        $null = Invoke-HarnessGit @('reset', '--hard', '--quiet', $docsHead)

        # A stale docs receipt is refused; land -Rebase reruns truth and diff-check on the rebased tree.
        $tip = & $advance @{ 'roadmap/upstream-one.md' = '# One' }
        Assert-HarnessRejects 'land stale docs receipt' 'run land -Rebase' { Invoke-SliceLand $receiptPath }
        $docsLog.Clear()
        Invoke-SliceLand $receiptPath -Rebase
        $landed = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $carried = Read-Json (Join-Path $Root ".buk/receipts/docs/$tip-$(Get-TrackedContentDigest).json")
        if (($docsLog -join ',') -cne 'bind,truth,diff-check' -or (Get-RemoteTip 'refs/heads/main') -cne $landed -or (Invoke-HarnessGit @('merge-base', 'HEAD', $tip)).Trim() -cne $tip -or
            $carried.carryOver.evidence.rule -cne 'inert-upstream' -or (@($carried.results | ForEach-Object { "$($_.step)=$($_.execution)" }) -join ',') -cne 'truth=carry-over-rerun,diff-check=carry-over-rerun') {
            throw "the rebased docs landing did not rerun truth and diff-check: $($docsLog -join ',')"
        }

        # Eligibility is re-checked against the list published at the rebased base.
        & $restoreMain
        $null = Invoke-HarnessGit @('checkout', '--quiet', '-b', 'slice/docs-recheck')
        $null = Set-FixtureFile 'language/recheck.md' '# Recheck'
        $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', 'Docs recheck fixture')
        $recheckHead = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
        $recheckReceipt = Invoke-Profile 'docs' (& $docsReview (Get-CandidateIdentity -Fetch))
        $narrowed = [IO.File]::ReadAllText($policyPath).Replace("``````buk-docs-paths`n", "``````buk-docs-paths`n- ^language/recheck\.md$`n")
        $tip = & $advance @{ 'development/validation-policy.md' = $narrowed }
        $docsLog.Clear()
        Assert-HarnessRejects 'land -Rebase after the list dropped a slice path' 'not eligible: language/recheck.md' { Invoke-SliceLand $recheckReceipt -Rebase }
        if ((Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim() -ceq $recheckHead -or (Invoke-HarnessGit @('merge-base', 'HEAD', $tip)).Trim() -cne $tip -or (Get-RemoteTip 'refs/heads/main') -cne $tip -or
            @($docsLog | Where-Object { $_ -cne 'bind' }).Count) { throw "a docs landing whose path the published list dropped was not refused on the rebased branch: $($docsLog -join ',')" }

        # A docs receipt lands directly; after a non-inert upstream that keeps it
        # eligible, land -Rebase reruns the whole docs profile (no slot) and lands.
        foreach ($case in @(@{ name = 'direct'; upstream = $null }, @{ name = 'rerun'; upstream = @{ 'tools/upstream.ps1' = 'exit 0' } })) {
            & $restoreMain
            $null = Invoke-HarnessGit @('checkout', '--quiet', '-b', "slice/docs-$($case.name)")
            $null = Set-FixtureFile "roadmap/docs-$($case.name).md" "# $($case.name)"
            $null = Invoke-HarnessGit @('add', '--all'); $null = Invoke-HarnessGit @('commit', '--quiet', '-m', "Docs $($case.name) fixture")
            $caseReceipt = Invoke-Profile 'docs' (& $docsReview (Get-CandidateIdentity -Fetch))
            $tip = if ($case.upstream) { & $advance $case.upstream } else { Update-OriginMain }
            $docsLog.Clear()
            Invoke-SliceLand $caseReceipt -Rebase:([bool] $case.upstream)
            $landed = (Invoke-HarnessGit @('rev-parse', 'HEAD')).Trim()
            $expectedLog = if ($case.upstream) { 'bind,truth,diff-check' } else { '' }
            if ((Get-RemoteTip 'refs/heads/main') -cne $landed -or (Invoke-HarnessGit @('merge-base', 'HEAD', $tip)).Trim() -cne $tip -or ($docsLog -join ',') -cne $expectedLog) { throw "the $($case.name) docs landing did not land as expected: $($docsLog -join ',')" }
            if ($case.upstream) {
                $rerun = Read-Json (Join-Path $Root ".buk/receipts/docs/$tip-$(Get-TrackedContentDigest).json")
                if ($rerun.carryOver.evidence.rule -cne 'rerun' -or @($rerun.results | Where-Object { $_.execution }).Count) { throw 'the docs rerun receipt does not record a fresh full rerun' }
            }
        }
    }
    finally {
        $script:ProfileRunner = $productionRunner
        $script:LandContinuation = $productionContinuation
        try { $null = Invoke-HarnessGit @('rebase', '--abort') } catch { }
        & $restoreMain
    }
}

# validate of a profile with a building step holds the clone's S3 slot around
# every step and releases it after success and failure, with the step's own
# failure surfacing.
function Test-ProfileSlotFixture([string] $Root) {
    $profilesPath = Join-Path $Root 'development/agent-workflow-profiles.json'
    $profilesBytes = [IO.File]::ReadAllBytes($profilesPath)
    $slotLog = [Collections.Generic.List[string]]::new()
    $slotFail = ''
    # The binding itself is exercised by Test-S3SlotFixture in a child process; here it
    # must only be requested once the slot is held, never bind the test process.
    function Enable-ProcessTreeKillOnExit { $holder = Read-S3SlotHolder (Get-S3SlotDirectory); $slotLog.Add("bound:$($holder.pid -eq $PID)") }
    $productionRunner = $script:ProfileRunner
    $script:ProfileRunner = @{
        run = {
            param($step, $profileName, $mode)
            $directory = Get-S3SlotDirectory
            $probe = Open-S3SlotHandle $directory
            if ($null -ne $probe) { $probe.Dispose(); throw "step $step ran without the S3 slot" }
            $holder = Read-S3SlotHolder $directory
            if ($holder.pid -ne $PID) { throw "the slot holder record does not name this process during $step" }
            $slotLog.Add("${step}:$($holder.owner)")
            if ($step -ceq $slotFail) { throw "fixture $step failed" }
            [ordered]@{ step = $step; result = 'passed'; commands = @(); tests = @(); numericPolicy = @() }
        }
        start = { throw 'unexpected' }; complete = { throw 'unexpected' }; stop = { }
    }
    $assertFree = {
        param($Name)
        $directory = Get-S3SlotDirectory
        $probe = Open-S3SlotHandle $directory
        if ($null -eq $probe -or (Test-Path -LiteralPath (Join-Path $directory 'buk-s3-slot.json'))) { if ($probe) { $probe.Dispose() }; throw "$Name left the S3 slot held or recorded" }
        $probe.Dispose()
    }
    try {
        Edit-FixtureJson $profilesPath { param($p) $p.profiles | Add-Member -NotePropertyName 'slot-fixture' -NotePropertyValue ([pscustomobject]@{ rootSteps = @('doctor', 'release-build', 'harness-self-test') }) }
        $identity = Get-CandidateIdentity
        $review = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview
        Edit-FixtureJson $review { param($r) $r.profile = 'slot-fixture' }
        $null = Invoke-Profile 'slot-fixture' $review
        if (($slotLog -join ',') -cne 'bound:True,doctor:main,release-build:main,harness-self-test:main') { throw "the building profile's steps did not run under the slot: $($slotLog -join ',')" }
        & $assertFree 'a passing validate'
        $slotFail = 'release-build'
        Assert-HarnessRejects 'failing step under the slot' 'fixture release-build failed' { Invoke-Profile 'slot-fixture' $review }
        & $assertFree 'a failing validate'
        # A profile without building steps takes no slot and binds nothing.
        $slotLog.Clear(); $slotFail = ''
        # (harness-self-test lets the profile validate its own profiles edit; see Assert-ProfileCoversChanges.)
        Edit-FixtureJson $profilesPath { param($p) $p.profiles.'slot-fixture'.rootSteps = @('doctor', 'truth', 'harness-self-test') }
        $script:ProfileRunner.run = { param($step, $profileName, $mode) $slotLog.Add("run:$step"); [ordered]@{ step = $step; result = 'passed'; commands = @(); tests = @(); numericPolicy = @() } }
        $identity = Get-CandidateIdentity
        $review = Write-FixtureReview $identity (Get-ReviewTier @(Get-ChangedPaths $identity.baseIdentity $identity.treeIdentity)) -PreReview
        Edit-FixtureJson $review { param($r) $r.profile = 'slot-fixture' }
        $null = Invoke-Profile 'slot-fixture' $review
        if (($slotLog -join ',') -cne 'run:doctor,run:truth,run:harness-self-test') { throw "a profile without building steps took the slot or bound its tree: $($slotLog -join ',')" }
    }
    finally {
        $script:ProfileRunner = $productionRunner
        [IO.File]::WriteAllBytes($profilesPath, $profilesBytes)
        # A leaked slot must not surface as a cleanup error that hides the assertion above.
        foreach ($slot in @($script:S3Slots.Values)) { Exit-S3Slot $slot }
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
        # A real run executes this worktree's own test assembly, and its evidence says so.
        $override = $script:TestAssemblyOverride; $script:TestAssemblyOverride = $null
        $start = $script:TestEvidence.Count
        try {
            Invoke-Tests 'FullyQualifiedName~Buk.Tests.TestArtifactTests'
            $evidence = $script:TestEvidence[$start]
            if ($evidence.assembly -cne (Get-TestAssemblyPath) -or -not $evidence.assembly.StartsWith($OriginalRoot, [StringComparison]::OrdinalIgnoreCase) -or $evidence.executed -lt 1) { throw "a real test run did not execute this worktree's assembly: $($evidence.assembly)" }
        }
        finally { $script:TestAssemblyOverride = $override; while ($script:TestEvidence.Count -gt $start) { $script:TestEvidence.RemoveAt($script:TestEvidence.Count - 1) } }
    }
    finally { $script:RepositoryRoot = $Root }
    # Fixture inputs run through the original verified compiler.
    $productionCompiler = ${function:Invoke-BukCompiler}
    function Invoke-BukCompiler([string[]] $Arguments, [switch] $RequireCurrentBuild) {
        $fixtureRoot = $script:RepositoryRoot
        try { $script:RepositoryRoot = $OriginalRoot; & $productionCompiler $Arguments -RequireCurrentBuild }
        finally { $script:RepositoryRoot = $fixtureRoot }
    }
    # The Std fixture and the numeric-policy-only profile are published first: a
    # profile without release-build and tests may not validate lib/ changes, and one
    # without harness-self-test only docs-eligible paths, so the candidate is a document.
    $null = Set-FixtureFile 'lib/fixture/buk.toml' "[package]`nname = `"fixture`"`nkind = `"library`"`nroot = `"src`"`n"
    $null = Set-FixtureFile 'lib/fixture/src/main.buk' 'module NumericFixture; export func Read(): i32 { return 42; }'
    Edit-FixtureJson (Join-Path $Root 'development/agent-workflow-profiles.json') { param($p) $p.profiles.foundation.rootSteps = @('numeric-policy'); $p.profiles.foundation | Add-Member -NotePropertyName numericPolicyMode -NotePropertyValue 'report' -Force }
    $null = Invoke-HarnessGit @('add', '--', 'lib/fixture', 'development/agent-workflow-profiles.json')
    $null = Invoke-HarnessGit @('commit', '-m', 'Numeric-policy fixture package and profile')
    $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')
    $null = Set-FixtureFile 'roadmap/numeric-fixture.md' '# Numeric-policy fixture'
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
        $script:TestAssemblyOverride = 'tests/Fixture.Tests/bin/Release/Fixture.Tests.dll'
        $null = Invoke-HarnessGit @('init', '--initial-branch=main')
        foreach ($setting in @(@('user.name', 'Buk harness self-test'), @('user.email', 'harness@example.invalid'), @('core.autocrlf', 'false'))) { $null = Invoke-HarnessGit (@('config') + $setting) }
        $null = Set-FixtureFile '.gitignore' ".buk/`n"
        $null = Set-FixtureFile 'seed.txt' 'seed'
        foreach ($relative in @('development/agent-workflow-profiles.json', 'development/validation-policy.md') + @(Get-RequiredReviewStandards @('x.fs'))) {
            $null = Set-FixtureFile $relative ([IO.File]::ReadAllText((Join-Path $originalRoot $relative)))
        }
        $null = Invoke-HarnessGit @('add', '--all')
        $null = Invoke-HarnessGit @('commit', '-m', 'Seed harness test')
        $null = Invoke-HarnessGit @('init', '--bare', $remote)
        $null = Invoke-HarnessGit @('remote', 'add', 'origin', $remote)
        $null = Invoke-HarnessGit @('push', 'origin', 'HEAD:refs/heads/main')
        $null = Update-OriginMain

        Test-S3SlotFixture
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
        Test-CarryOverFixture $root $makeReceipt
        Test-DocsProfileFixture $root
        Test-TrainFixture $root $testStep
        Test-ProfileSlotFixture $root
        if ($WithCompiler) { Test-CompilerFixture $root $originalRoot }
        Write-Host 'PASS harness-state: S3 slot, identity, build stamp, TRX, numeric policy, tiered review, truth claims, publish, land, slice flow, rebase carry-over, the docs profile and the merge train'
    }
    finally {
        $script:HarnessFixture = $false; $script:TestAssemblyOverride = $null
        $script:RepositoryRoot = $originalRoot
        Remove-GeneratedDirectory $root 'buk-harness-state-*'
        Remove-GeneratedDirectory $remote 'buk-harness-remote-*'
    }
}
