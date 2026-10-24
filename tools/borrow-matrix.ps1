# What this file is: the borrow-matrix runner of BORROW-MATRIX-001:
# `pwsh ./tools/borrow-matrix.ps1 <action>`. Part 1 made it a measurement tool,
# run on demand; part 2 adds the plan of the S3 sample, whose verdicts the test
# suite checks in-process, one shard per class (BorrowMatrixSampleShard<N>Tests).
# What it does:
#   run       builds (and, when accepted, runs) every case under -Path (default
#             the audit's program store, tests/borrow-matrix/audit), or the cases
#             tools/generate-borrow-matrix.ps1 writes for -Selection, then
#             classifies each outcome against the case's expected verdict,
#             compares every twin (metamorphic rewrite or source-free copy) with
#             its base case, and writes results.json and report.md into the run
#             directory (default .buk/borrow-matrix/<timestamp>);
#   snapshot  runs the cases and writes the verdict snapshot: per case the
#             outcome, exit code and every diagnostic's ID, position, message and
#             related spans, plus `bukc explain borrow` for accepted cases under
#             a memory-safety directory (BORROW-SPLIT-001 step S0);
#   compare   compares two snapshots and lists every case whose record differs;
#   plan      writes the cases of the S3 sample into a new run directory, one
#             package per case, and plan.json: the pairwise set of a fixed
#             seed, a 100-case sample of the full product seeded by the base
#             commit, and the fixed core: the store's known-hole programs and
#             every hand-written regression (each program outside audit/);
#             each case gets one of the plan's shards, a twin its base case's;
#   classify  reads the outcome.json that an engine wrote for each case of a
#             planned run (with -Shard, of that shard only), classifies them
#             like `run`, writes results.json and report.md (into shard-<n>
#             with -Shard), and exits 1 when a class of the plan's failOn
#             occurs (a case without an outcome is a tool error);
#   selftest  checks the header grammar (known-failure marks included), the
#             verdict classes, the twin comparison, the base seed, the plan's
#             shard assignment (twin groups, cycles refused), the default
#             worker count under DOTNET_PROCESSOR_COUNT, classify on synthetic
#             outcomes (classify -Shard included), the case limit with a fake
#             compiler that never exits and the judgement of failed builds with
#             fake compilers, without a real compiler.
#   census    projects discovered inputs and headers without compiling. The
#             baseline ledger uses this owner instead of parsing matrix headers.
#             It refuses any hashed repository input whose working bytes are
#             not the bytes git commits for it (a CRLF working copy of an LF
#             blob), so a pin never comes from working bytes a clean checkout
#             lacks (BORROW-CLOSEOUT-002 C10).
# Why and how: tests/borrow-matrix/README.md is the format reference. A case is
# one .buk file (package `probe`, entry src/main.buk), a directory holding
# main.buk and lib.buk (lib.buk is module Lib of a separate
# library package, executed in source-path or published-artifact mode), or a corpus package
# directory (one holding a buk.toml; snapshot only). Each case builds in its own
# package as `bukc build --diagnostics json` builds it; the resolved-authority
# grants a build names (PRJ032) are issued and the build repeated. Command-line
# workers are separate pwsh processes, each with a private BUK_CACHE_DIR and
# BUK_CACHE_KEY_DIR under .buk/borrow-matrix/cache; the in-process engine
# attaches no persistent cache. So the user's real cache is never read or
# written. Every internal error (bukc exit 2, 3, 4, 5 or 64, `internal compiler
# error` or `infrastructure:` text, a diagnostic of category Infrastructure or
# Invariant, or a failed build without a diagnostic) is its own class whatever the expectation,
# and `run` exits 1 when any case has one (oracle 5 of the audit's section 6.3).
# A compile over the case limit ($CaseSeconds) is one: bukc's process tree is
# killed by PID. A known-failure mark keeps a case with a known false rejection or wrong diagnostic
# from failing a run while it still fails that way, and fails the run once it
# does not.
# `run`, `snapshot` and a plan's cases are built by the in-process engine of the
# test suite (BorrowMatrixEngine in tests/Buk.Tests/BorrowMatrixToolTests.fs):
# `run` and `snapshot` write the plan of their cases into the run directory and
# start the checkout's test assembly on it (`dotnet test --filter
# Category=BorrowMatrixEngine`, BUK_BORROW_MATRIX_RUN naming the run directory,
# its output in engine.log), about two to three times faster than a bukc process
# per case (about 2 s of thread time per case against 7; see the README). With -Bukc (a compiler binary other than the checkout's build, such as a
# copied base compiler) the cases build through that compiler's command line in
# worker processes. Both engines build, run and record each case alike, in the
# outcome format of this file's worker, and this file stays the one owner of the
# case format, the plan, the case limit, the oracle and the classes.
# Usage (coordinator): `run -Path tests/borrow-matrix` (the store) and
# `snapshot -Path <scope> -Output <dir>` build in-process from the checkout's
# build (`pwsh ./tools/buk.ps1 build` first); `snapshot -Bukc <base>\bukc-host.exe`
# snapshots new cases with a copied base compiler; `compare -Baseline <a>
# -Output <b>` lists the differences.
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('run', 'snapshot', 'compare', 'plan', 'classify', 'selftest', 'worker', 'census', 'parity', 'parity-plan', 'parity-classify', 'parity-rejudge')]
    [string] $Action = 'run',
    # plan: the base commit whose seed rotates the sample (default $env:BUK_BORROW_MATRIX_BASE, else the
    # merge base of HEAD and origin/main, else HEAD).
    [string] $Base,
    # run/snapshot: case files or directories (default tests/borrow-matrix/audit).
    [string[]] $Path,
    # run/snapshot: generate this selection first (pairs, triples, full, sample:<n>, slice:<dim>=<value>).
    [string] $Selection,
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,
    # run/snapshot with -Selection: also generate the metamorphic and source-free twins.
    [switch] $Twins,
    # parity/parity-plan: plan the S3 sampled form of the parity subset instead of all of it.
    [switch] $Sample,
    # run/snapshot: keep only cases whose relative path, hole or story slice matches (case-insensitive regex).
    [string] $Filter,
    # run/snapshot/plan/classify: the run directory; compare: the candidate snapshot.
    [string] $Output,
    # compare: the baseline snapshot; parity-rejudge: the stored parity run whose outcomes are judged.
    [string] $Baseline,
    # run/snapshot/plan: the parallel workers (default half the logical CPUs, at most 8; see Get-DefaultJobs).
    [ValidateRange(1, 64)] [int] $Jobs,
    # classify: classify only this shard of a planned run (plan.json `shards`).
    [ValidateRange(0, 63)] [int] $Shard,
    # run: the classes that make the run exit 1.
    [string[]] $FailOn = @('internal-error', 'wrong-code', 'tool-error', 'stale-known-failure', 'false-rejection', 'wrong-diagnostic', 'twin-mismatch', 'no-verdict'),
    [ValidateSet('source-path', 'published-artifact')] [string] $LibraryMode = 'source-path',
    [switch] $Qualification,
    [string] $ScopeManifest,
    # census: a JSON array of additional repository case paths (beside -Path).
    [string] $CensusPaths,
    # census: also capture the selected existing compiler/engine bytes, without starting them.
    [switch] $CaptureExecutionIdentity,
    [string] $Dispositions,
    [switch] $WriteSnapshot,
    [string] $Bukc,
    [string] $RepositoryRoot,
    # worker (internal): the chunk file a worker process runs.
    [string] $Chunk
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)
$script:LibraryInputHash = $null
$script:RunSources = @()
if (-not $RepositoryRoot) { $RepositoryRoot = Split-Path -Parent $PSScriptRoot }
$RepositoryRoot = [IO.Path]::GetFullPath($RepositoryRoot)

# The machine's logical CPU count as the operating system reports it:
# NUMBER_OF_PROCESSORS on Windows, `nproc` (else `getconf _NPROCESSORS_ONLN`)
# elsewhere. [Environment]::ProcessorCount is only the fallback, since
# DOTNET_PROCESSOR_COUNT overrides it: an S3 run with DOTNET_PROCESSOR_COUNT=1
# built the whole sample with one worker.
function Get-LogicalProcessorCount {
    $count = 0
    if ($IsWindows) { [void][int]::TryParse("$env:NUMBER_OF_PROCESSORS", [ref] $count) }
    else {
        foreach ($probe in @(@('nproc'), @('getconf', '_NPROCESSORS_ONLN'))) {
            if ($count -gt 0) { break }
            $tool = Get-Command $probe[0] -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($tool) { [void][int]::TryParse("$(& $tool.Source @($probe | Select-Object -Skip 1) 2>$null)".Trim(), [ref] $count) }
        }
    }
    if ($count -lt 1) { $count = [Environment]::ProcessorCount }
    return $count
}

# The default worker count: half the logical CPUs, at least 1 and at most 8.
function Get-DefaultJobs { return [Math]::Max(1, [Math]::Min(8, [int][Math]::Floor((Get-LogicalProcessorCount) / 2))) }

if (-not $PSBoundParameters.ContainsKey('Jobs')) { $Jobs = Get-DefaultJobs }
$ShardIndex = if ($PSBoundParameters.ContainsKey('Shard')) { $Shard } else { $null }
if ($null -ne $ShardIndex -and $Action -cne 'classify') { throw "-Shard selects the shard that classify judges; $Action takes none" }

# ---- Case headers ----

# The directives a case header may hold. The corpus keys are known so that the
# corpus can be snapshotted; this runner ignores them (CorpusTests owns them).
$MatrixKeys = @('expect-stage', 'deps', 'expect-verdict', 'hole', 'known-failure', 'matrix', 'twin')
$CorpusKeys = @('corpus', 'expect-exit', 'expect-stdout', 'expect-error')
$ClassNames = @('ok', 'wrong-code', 'false-rejection', 'wrong-diagnostic', 'internal-error', 'twin-mismatch', 'unsupported', 'no-verdict', 'tool-error', 'known-failure', 'stale-known-failure')
# A mark may tolerate precision/diagnostic debt, never a soundness or compiler-invariant fault.
$MarkableClasses = @('false-rejection', 'wrong-diagnostic')

# Parses one expected verdict: `reject ID|ID`, `accept N`, both joined by ` or `
# (precision cells that are safe either way), `unmodeled accept N` (a generated case
# outside the verdict model: any located rejection, or an acceptance that exits N), or
# `unsupported <reason>`.
function ConvertFrom-Verdict([string] $Text) {
    $text = $Text.Trim()
    if ($text -cmatch '\Aunsupported\s+(?<reason>\S.*)\z') { return [pscustomobject]@{ kind = 'unsupported'; reject = $null; accept = $null; reason = $Matches.reason } }
    if ($text -cmatch '\Aunmodeled\s+accept\s+(?<exit>[0-9]{1,3})\z') { return [pscustomobject]@{ kind = 'unmodeled'; reject = $null; accept = [int] $Matches.exit; reason = $null } }
    $reject = $null
    $accept = $null
    foreach ($part in @($text -csplit '\s+or\s+')) {
        if ($part -cmatch '\Areject\s+(?<ids>[A-Z]+[0-9]{3}(\|[A-Z]+[0-9]{3})*)\z') {
            if ($null -ne $reject) { throw "two reject alternatives in '$Text'" }
            $reject = @($Matches.ids -split '\|' | Sort-Object -Unique)
        }
        elseif ($part -cmatch '\Aaccept\s+(?<exit>[0-9]{1,3})\z') {
            if ($null -ne $accept) { throw "two accept alternatives in '$Text'" }
            $accept = [int] $Matches.exit
        }
        else { throw "invalid expect-verdict '$Text'; write 'reject ID|ID', 'accept N', both joined by ' or ', 'unmodeled accept N' or 'unsupported <reason>'" }
    }
    return [pscustomobject]@{ kind = 'verdict'; reject = $reject; accept = $accept; reason = $null }
}

# Reads the comment block before the first code line. A `// key: value` line
# with a lowercase key must be a known directive; free text starts otherwise.
function Read-CaseHeader([string] $Text) {
    $header = [ordered]@{ stage = $null; deps = @(); verdict = $null; holes = @(); knownFailure = $null; matrix = $null; twinOf = $null; rewrite = $null }
    $problems = [Collections.Generic.List[string]]::new()
    foreach ($line in @($Text -split "`n")) {
        $trimmed = $line.Trim()
        if (-not $trimmed) { continue }
        if (-not $trimmed.StartsWith('//')) { break }
        if ($trimmed -cnotmatch '\A//\s*(?<key>[a-z][a-z-]*):(?<value>.*)\z') { continue }
        $key = $Matches.key
        $value = $Matches.value.Trim()
        if ($CorpusKeys -ccontains $key) { continue }
        if ($MatrixKeys -cnotcontains $key) { $problems.Add("unknown directive '$key'"); continue }
        switch ($key) {
            'expect-stage' { if ($value -cnotin @('producer', 'consumer')) { $problems.Add('expect-stage must name producer or consumer') } else { $header.stage = $value } }
            'deps' { $header.deps += @($value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
            'expect-verdict' {
                if ($null -ne $header.verdict) { $problems.Add('duplicate expect-verdict'); continue }
                try { $header.verdict = ConvertFrom-Verdict $value } catch { $problems.Add($_.Exception.Message) }
            }
            'hole' { $header.holes += @($value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
            'known-failure' {
                if ($null -ne $header.knownFailure) { $problems.Add('duplicate known-failure'); continue }
                if ($value -cnotmatch '\A(?<class>[a-z-]+)\s+(?<id>[A-Z]+[0-9]{3})\s+(?<reason>\S.*)\z' -or $MarkableClasses -cnotcontains $Matches.class) { $problems.Add("invalid known-failure '$value'; write 'known-failure: <$($MarkableClasses -join '|')> <diagnostic ID> <reason>'"); continue }
                $header.knownFailure = [pscustomobject]@{ class = $Matches.class; id = $Matches.id; reason = $Matches.reason }
            }
            'matrix' { $header.matrix = $value }
            'twin' {
                if ($value -cnotmatch '\A(?<base>\S+)\s+(?<rewrite>[a-z-]+)\z') { $problems.Add("invalid twin '$value'; write 'twin: <base case> <rewrite>'"); continue }
                $header.twinOf = $Matches.base
                $header.rewrite = $Matches.rewrite
            }
        }
    }
    foreach ($hole in $header.holes) { if ($hole -cnotmatch '\AH-[0-9]{2}\z') { $problems.Add("invalid hole '$hole'") } }
    $header.problems = @($problems)
    return [pscustomobject]$header
}

# ---- Discovery ----

# Every case under the given paths, in ordinal order of its path relative to the
# repository: .buk files outside case directories, source-free directories
# (main.buk and lib.buk) and corpus package directories (buk.toml).
function Get-MatrixCases([string[]] $Paths) {
    $cases = [Collections.Generic.List[object]]::new()
    $visit = $null
    $visit = {
        param([string] $Directory)
        if (Test-Path -LiteralPath (Join-Path $Directory 'buk.toml')) { $cases.Add((New-MatrixCase 'package' $Directory)); return }
        if ((Test-Path -LiteralPath (Join-Path $Directory 'main.buk')) -and (Test-Path -LiteralPath (Join-Path $Directory 'lib.buk'))) { $cases.Add((New-MatrixCase $LibraryMode $Directory)); return }
        foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Filter '*.buk') { $cases.Add((New-MatrixCase 'file' $file.FullName)) }
        foreach ($child in Get-ChildItem -LiteralPath $Directory -Directory) { & $visit $child.FullName }
    }
    foreach ($item in $Paths) {
        $full = [IO.Path]::GetFullPath($item, $RepositoryRoot)
        if (Test-Path -LiteralPath $full -PathType Leaf) { $cases.Add((New-MatrixCase 'file' $full)) }
        elseif (Test-Path -LiteralPath $full -PathType Container) { & $visit $full }
        else { throw "no case file or directory at $item" }
    }
    return @($cases | Sort-Object -Property id -Unique -CaseSensitive)
}

# A case id: the path relative to the repository, or, for a generated case, the
# path relative to its programs directory under `generated/`, so snapshots of two
# runs of one selection name the same cases.
$script:GeneratedRoot = $null

function Get-RelativeName([string] $Full) {
    if ($script:GeneratedRoot) {
        $generated = [IO.Path]::GetRelativePath($script:GeneratedRoot, $Full).Replace('\', '/')
        if (-not $generated.StartsWith('../', [StringComparison]::Ordinal) -and -not [IO.Path]::IsPathRooted($generated) -and $generated -cne '.') { return "generated/$generated" }
    }
    $relative = [IO.Path]::GetRelativePath($RepositoryRoot, $Full).Replace('\', '/')
    if ($relative.StartsWith('../', [StringComparison]::Ordinal) -or [IO.Path]::IsPathRooted($relative)) { return $Full.Replace('\', '/') }
    return $relative
}

# Every file a case or library hash read, for the census's committed-form check.
$script:HashedInputs = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

# The repository inputs among $Paths whose working bytes differ from the bytes git
# would store for them (its clean filters and end-of-line normalization, as
# `git hash-object` applies them against `--no-filters`). A hash pinned from such a
# file matches no clean checkout. Paths outside the repository are not git inputs.
function Get-UncommittedFormInputs([string[]] $Paths) {
    $relative = @($Paths | Where-Object { $name = [IO.Path]::GetRelativePath($RepositoryRoot, $_).Replace('\', '/'); -not $name.StartsWith('../', [StringComparison]::Ordinal) -and -not [IO.Path]::IsPathRooted($name) } | ForEach-Object { [IO.Path]::GetFullPath($_).Replace('\', '/') } | Sort-Object -Unique -CaseSensitive)
    if (-not $relative.Count) { return @() }
    $ids = foreach ($filters in @($true, $false)) {
        $start = [Diagnostics.ProcessStartInfo]::new('git')
        foreach ($argument in @('-C', $RepositoryRoot, 'hash-object') + $(if ($filters) { @() } else { @('--no-filters') }) + @('--stdin-paths')) { $start.ArgumentList.Add($argument) }
        $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true; $start.UseShellExecute = $false
        $child = [Diagnostics.Process]::Start($start)
        $errors = $child.StandardError.ReadToEndAsync()
        $output = $child.StandardOutput.ReadToEndAsync()
        $child.StandardInput.Write(($relative -join "`n") + "`n"); $child.StandardInput.Close()
        $child.WaitForExit()
        $lines = @($output.Result -split "`n" | Where-Object { $_ })
        if ($child.ExitCode -ne 0 -or $lines.Count -ne $relative.Count) { throw "git hash-object over the census inputs failed ($($child.ExitCode)): $($errors.Result.Trim())" }
        , $lines
    }
    return @(for ($i = 0; $i -lt $relative.Count; $i++) { if ($ids[0][$i] -cne $ids[1][$i]) { $relative[$i] } })
}

# The conservative shared input: the complete library tree, including native
# inputs. A case whose Std closure cannot be read exactly hashes this instead
# (Get-CaseLibraryInput).
function Get-LibraryInputHash {
    if (-not $script:LibraryInputHash) {
        $root = Join-Path $RepositoryRoot 'lib'
        $lines = @(Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object { [IO.Path]::GetRelativePath($root, $_.FullName) -notmatch '(^|[\\/])\.buk([\\/]|$)' } | ForEach-Object { $null = $script:HashedInputs.Add($_.FullName); "$([IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')) $((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())" } | Sort-Object -CaseSensitive)
        $script:LibraryInputHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($lines -join "`n") + "`n"))).ToLowerInvariant()
    }
    return $script:LibraryInputHash
}

# The Std packages a case uses (BORROW-CLOSEOUT-002 C10, ruling CO-R14), so a Std edit
# invalidates only the pins of cases whose closure it touches. A file, pair or
# consumer case names its packages in its `deps` header (the runner writes exactly
# those as dependencies, Get-DependencyLines), and each lib/<name>/buk.toml names
# its own dependencies; the compiler loads no package a manifest does not name
# (BorrowBaselineLedgerTests pins this against the loader). Fail closed: a package
# case with any dependency, an unknown or unreadable package, a dependency without
# a path or outside lib/, or a target-specific source list yields $null, and the
# case keys on the whole library tree as before.
function Get-CaseLibraryPackages([string] $Kind, [string] $Full, $Header) {
    $libraryRoot = [IO.Path]::GetFullPath((Join-Path $RepositoryRoot 'lib'))
    # A package case's manifest declares no dependencies of its own: the runner appends the entry
    # header's `deps` as path dependencies (tests/corpus/README.md), so its closure is the header's,
    # as for a file case. A manifest that declares its own dependencies or target-specific sources
    # cannot be read exactly and falls back to the whole tree.
    if ($Kind -ceq 'package') {
        $manifest = [IO.File]::ReadAllText((Join-Path $Full 'buk.toml'))
        if ($manifest -match '(?m)^\s*\[(dependencies|source\.targets)') { return $null }
    }
    $closure = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    $pending = [Collections.Generic.Stack[string]]::new()
    foreach ($name in @($Header.deps)) { $pending.Push($name) }
    while ($pending.Count) {
        $name = $pending.Pop()
        if ($name -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9.]*\z') { return $null }
        if (-not $closure.Add($name)) { continue }
        $manifestPath = Join-Path $libraryRoot "$name/buk.toml"
        if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { return $null }
        $manifest = try { [IO.File]::ReadAllText($manifestPath) } catch { return $null }
        if ($manifest -match '(?m)^\s*\[source\.targets') { return $null }
        $section = [regex]::Match($manifest, '(?ms)^\s*\[dependencies\]\s*$(?<body>.*?)(?=^\s*\[|\z)')
        if ($manifest -match '(?m)^\s*\[dependencies\.') { return $null }
        foreach ($line in @(if ($section.Success) { $section.Groups['body'].Value -split "`n" } else { @() })) {
            $line = $line.Trim()
            if (-not $line -or $line.StartsWith('#')) { continue }
            if ($line -notmatch '\A[A-Za-z0-9_-]+\s*=\s*\{.*\bpath\s*=\s*"(?<path>[^"]+)"') { return $null }
            $target = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $manifestPath) $Matches.path))
            if ([IO.Path]::GetDirectoryName($target) -cne $libraryRoot.TrimEnd('\', '/')) { return $null }
            $pending.Push([IO.Path]::GetFileName($target))
        }
    }
    return , @($closure)
}

# The library part of a case's input identity: the closure's files (sorted, with
# their hashes) or, when the closure is $null, the whole tree (Get-LibraryInputHash).
function Get-CaseLibraryInput($Packages) {
    if ($null -eq $Packages) { return "lib $(Get-LibraryInputHash)" }
    $libraryRoot = Join-Path $RepositoryRoot 'lib'
    $lines = @(@(foreach ($name in $Packages) {
            $root = Join-Path $libraryRoot $name
            Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object { [IO.Path]::GetRelativePath($root, $_.FullName) -notmatch '(^|[\\/])\.buk([\\/]|$)' } | ForEach-Object {
                $null = $script:HashedInputs.Add($_.FullName)
                "$([IO.Path]::GetRelativePath($libraryRoot, $_.FullName).Replace('\', '/')) $((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())"
            }
        }) | Sort-Object -CaseSensitive)
    $closureHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($lines -join "`n") + "`n"))).ToLowerInvariant()
    return "lib-closure $(@($Packages) -join ',') $closureHash"
}

function New-MatrixCase([string] $Kind, [string] $Full) {
    # A published-artifact case is a pair directory, or one consumer file (a library-shaped corpus
    # case, BP-R119) whose producer is its dependencies alone; that file hashes as a file case does.
    $single = $Kind -ceq 'file' -or ($Kind -ceq 'published-artifact' -and (Test-Path -LiteralPath $Full -PathType Leaf))
    $headerFile = switch ($Kind) {
        { $single } { $Full; break }
        { $_ -in @('source-path', 'published-artifact') } { Join-Path $Full 'main.buk' }
        'package' {
            $manifest = [IO.File]::ReadAllText((Join-Path $Full 'buk.toml'))
            if ($manifest -notmatch '(?m)^\s*entry\s*=\s*"(?<entry>[^"]+)"') { throw "$Full`: a package case needs an executable manifest with entry" }
            Join-Path $Full $Matches.entry
        }
    }
    $id = Get-RelativeName $Full
    $header = Read-CaseHeader ([IO.File]::ReadAllText($headerFile))
    $files = if ($single) { @(Get-Item -LiteralPath $Full) } else { @(Get-ChildItem -LiteralPath $Full -File -Recurse | Where-Object { [IO.Path]::GetRelativePath($Full, $_.FullName) -notmatch '(^|[\\/])\.buk([\\/]|$)' }) }
    foreach ($file in $files) { $null = $script:HashedInputs.Add($file.FullName) }
    $images = @($files | ForEach-Object { $name = if ($single) { 'source.buk' } else { [IO.Path]::GetRelativePath($Full, $_.FullName).Replace('\', '/') }; "$name $((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())" } | Sort-Object -CaseSensitive)
    $packages = Get-CaseLibraryPackages $Kind $Full $header
    $inputHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($images -join "`n") + "`n$(Get-CaseLibraryInput $packages)`n"))).ToLowerInvariant()
    # The same files keyed on the whole library tree (the identity before CO-R14). An observation
    # recorded under it stays valid exactly while the whole tree is unchanged, so the ledger also
    # admits it; it is never weaker than the closure key.
    $wholeHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($images -join "`n") + "`nlib $(Get-LibraryInputHash)`n"))).ToLowerInvariant()
    return [pscustomobject]@{ id = $id; kind = $Kind; path = $Full; header = $header; inputSha256 = $inputHash; wholeInputSha256 = $wholeHash; sourceSha256 = (Get-FileHash -LiteralPath $headerFile -Algorithm SHA256).Hash.ToLowerInvariant(); libraryPackages = $packages }
}

# The index's tree without touching the shared index: parallel identity captures (and any other
# git user of the worktree) never contend for its lock. write-tree runs on a private copy of the
# index (the index is replaced by rename, so a copy is one consistent snapshot) that is removed.
function Get-SourceTree {
    $index = "$(& git -C $RepositoryRoot rev-parse --path-format=absolute --git-path index)".Trim()
    $private = Join-Path ([IO.Path]::GetTempPath()) ('buk-index-' + [guid]::NewGuid().ToString('N'))
    try {
        Copy-Item -LiteralPath $index -Destination $private
        # The private index reaches only this child; the process environment is never changed.
        $start = [Diagnostics.ProcessStartInfo]::new('git')
        foreach ($argument in @('-C', $RepositoryRoot, 'write-tree')) { $start.ArgumentList.Add($argument) }
        $start.Environment['GIT_INDEX_FILE'] = $private
        $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true; $start.UseShellExecute = $false
        $child = [Diagnostics.Process]::Start($start)
        $errors = $child.StandardError.ReadToEndAsync()
        $tree = $child.StandardOutput.ReadToEnd().Trim()
        $child.WaitForExit()
        if ($child.ExitCode -ne 0 -or $tree -notmatch '^[0-9a-f]{40}$') { throw "git write-tree on a private index copy failed ($($child.ExitCode)): $($errors.Result.Trim())" }
        return $tree
    }
    finally {
        if (Test-Path -LiteralPath $private) { Remove-Item -LiteralPath $private -Force }
    }
}

# Compiler-free projection for the checked baseline. Discovery, header grammar,
# package input and library identity stay with the runner's existing owners.
function Invoke-CensusAction {
    [string[]] $censusSources = if ($script:Path) { @($script:Path) } else { @('tests/borrow-matrix') }
    if ($CensusPaths) {
        $additional = Get-Content -LiteralPath $CensusPaths -Raw | ConvertFrom-Json -NoEnumerate
        if ($additional -isnot [array] -or @($additional | Where-Object { $_ -isnot [string] -or -not $_.Trim() }).Count) { throw 'census paths must be a JSON array of nonempty strings' }
        $censusSources += @($additional)
    }
    $cases = @(Get-MatrixCases $censusSources | ForEach-Object {
            [ordered]@{ id = $_.id; kind = $_.kind; inputSha256 = $_.inputSha256; sourceSha256 = $_.sourceSha256; header = $_.header; libraryPackages = $_.libraryPackages; wholeInputSha256 = $_.wholeInputSha256 }
        })
    $projection = [ordered]@{ schemaVersion = 'buk.borrow-matrix-census.v1'; libraryInputSha256 = Get-LibraryInputHash; cases = $cases }
    $uncommitted = @(Get-UncommittedFormInputs @($script:HashedInputs))
    if ($uncommitted.Count) { throw "census inputs are not in their committed form (working bytes differ from the bytes git stores, for example CRLF in an LF blob); renormalize them before pinning: $(@($uncommitted | Select-Object -First 10) -join ', ')" }
    if ($CaptureExecutionIdentity) {
        $projection.executionIdentity = Get-ExecutionIdentity (Resolve-Engine)
        $projection.sourceCommit = "$(& git -C $RepositoryRoot rev-parse HEAD)".Trim()
        $projection.sourceTree = Get-SourceTree
        $projection.verificationSetting = $env:BUK_VERIFY
    }
    $json = $projection | ConvertTo-Json -Depth 12
    if ($Output) {
        $full = [IO.Path]::GetFullPath($Output, $RepositoryRoot)
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($full)) | Out-Null
        [IO.File]::WriteAllText($full, $json + "`n", $utf8)
    }
    else { Write-Output $json }
}

# The story slice of each hole (tests/borrow-matrix/holes.json).
function Read-Holes {
    $path = Join-Path $RepositoryRoot 'tests/borrow-matrix/holes.json'
    $holes = @{}
    foreach ($hole in @((Get-Content -LiteralPath $path -Raw | ConvertFrom-Json).holes)) { $holes[$hole.id] = $hole }
    return $holes
}

function Select-MatrixCases($Cases, $Holes) {
    if (-not $Filter) { return @($Cases) }
    return @($Cases | Where-Object {
            $case = $_
            $slices = @($case.header.holes | ForEach-Object { if ($Holes.ContainsKey($_)) { $Holes[$_].slice } })
            @(@($case.id) + @($case.header.holes) + $slices | Where-Object { $_ -match $Filter }).Count -gt 0
        })
}

# ---- Building and running one case ----

# The time limit of one case's compile, in seconds, in both engines: its grants,
# its build and (for a snapshot) its explanation together. The in-process engine
# reads it from plan.json (caseSeconds). A compile over
# the limit is an internal error whose failure starts `timed out after N s`; the
# run of an accepted program has its own limit (a hang there is wrong code).
# Measured on 2026-09-27 (16 hardware threads, 8 workers, the machine fully
# loaded by other lanes): the slowest compile of the 548-case S3 sample took
# 15.4 s in-process, and the slowest of the 131 hand-written regressions 32.6 s
# from the command line with a cold worker cache. The limit is about eleven
# times the slower.
$CaseSeconds = 360
# After this many compiles timed out, an engine (each command-line worker, or
# the in-process engine as a whole) builds no further case; the rest are tool
# errors that say why, so a compiler that hangs on every case costs at most
# this many case limits, not one per case.
$StopAfterTimeouts = 3
$script:TimedOutCompiles = 0

# Runs one child process with a time limit; stdin is an empty pipe.
function Invoke-Child([string] $File, [string[]] $Arguments, [string] $Directory, [hashtable] $Environment, [int] $Seconds) {
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.WorkingDirectory = $Directory
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardInput = $true
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    if ($Environment) { foreach ($entry in $Environment.GetEnumerator()) { $start.Environment[$entry.Key] = $entry.Value } }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.Close()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($Seconds * 1000)) {
            $process.Kill($true)
            $process.WaitForExit()
            return [pscustomobject]@{ exitCode = $null; timedOut = $true; stdout = $stdout.GetAwaiter().GetResult(); stderr = $stderr.GetAwaiter().GetResult() }
        }
        $process.WaitForExit()
        return [pscustomobject]@{ exitCode = $process.ExitCode; timedOut = $false; stdout = $stdout.GetAwaiter().GetResult(); stderr = $stderr.GetAwaiter().GetResult() }
    }
    finally { $process.Dispose() }
}

function Get-DependencyLines([string] $PackageDirectory, [string[]] $Dependencies) {
    $lines = foreach ($dependency in $Dependencies) {
        $target = Join-Path $RepositoryRoot "lib/$dependency"
        if (-not (Test-Path -LiteralPath (Join-Path $target 'buk.toml'))) { throw "unknown dependency '$dependency'; name a lib/ package directory" }
        $relative = [IO.Path]::GetRelativePath($PackageDirectory, $target).Replace('\', '/')
        if ([IO.Path]::IsPathRooted($relative)) { throw "the run directory must be on the drive of $RepositoryRoot (a manifest admits only relative dependency paths)" }
        '{0} = {{ path = "{1}" }}' -f $dependency.ToLowerInvariant().Replace('.', '_'), $relative
    }
    return @($lines)
}

# Writes the case's package(s) under $Directory and returns the manifest to build.
function New-CasePackage($Case, [string] $Directory) {
    $dependencies = @($Case.header.deps)
    switch ($Case.kind) {
        'file' {
            $package = Join-Path $Directory 'pkg'
            New-Item -ItemType Directory -Force -Path (Join-Path $package 'src') | Out-Null
            Copy-Item -LiteralPath $Case.path -Destination (Join-Path $package 'src/main.buk')
            $manifest = "[package]`nname = `"probe`"`nkind = `"executable`"`nroot = `"src`"`nentry = `"src/main.buk`"`n"
            $lines = @(Get-DependencyLines $package $dependencies)
            if ($lines.Count) { $manifest += "[dependencies]`n" + ($lines -join "`n") + "`n" }
            [IO.File]::WriteAllText((Join-Path $package 'buk.toml'), $manifest, $utf8)
            return Join-Path $package 'buk.toml'
        }
        { $_ -ceq 'published-artifact' -and (Test-Path -LiteralPath $Case.path -PathType Leaf) } {
            # A consumer file without a library (a library-shaped corpus case, BP-R119): the scratch
            # producer is an empty application with the case's dependencies, so the consumer is
            # admitted against their published .bki only.
            $application = Join-Path $Directory 'app'
            $consumer = Join-Path $Directory 'consumer'
            New-Item -ItemType Directory -Force -Path (Join-Path $application 'src'), $consumer | Out-Null
            Copy-Item -LiteralPath $Case.path -Destination (Join-Path $consumer 'main.buk')
            [IO.File]::WriteAllText((Join-Path $application 'src/main.buk'), 'module Main; export func Main(): i32 { return 0; }', $utf8)
            $applicationManifest = "[package]`nname = `"probe`"`nkind = `"executable`"`nroot = `"src`"`nentry = `"src/main.buk`"`n"
            $lines = @(Get-DependencyLines $application $dependencies)
            if ($lines.Count) { $applicationManifest += "[dependencies]`n" + ($lines -join "`n") + "`n" }
            [IO.File]::WriteAllText((Join-Path $application 'buk.toml'), $applicationManifest, $utf8)
            return Join-Path $application 'buk.toml'
        }
        { $_ -in @('source-path', 'published-artifact') } {
            $library = Join-Path $Directory 'lib'
            $application = Join-Path $Directory 'app'
            New-Item -ItemType Directory -Force -Path (Join-Path $library 'src'), (Join-Path $application 'src') | Out-Null
            Copy-Item -LiteralPath (Join-Path $Case.path 'lib.buk') -Destination (Join-Path $library 'src/lib.buk')
            Copy-Item -LiteralPath (Join-Path $Case.path 'main.buk') -Destination (Join-Path $application 'src/main.buk')
            $libraryLines = @(Get-DependencyLines $library $dependencies)
            $libraryManifest = "[package]`nname = `"Probe.Lib`"`nversion = `"0.1.0`"`nkind = `"library`"`nroot = `"src`"`n"
            if ($libraryLines.Count) { $libraryManifest += "[dependencies]`n" + ($libraryLines -join "`n") + "`n" }
            [IO.File]::WriteAllText((Join-Path $library 'buk.toml'), $libraryManifest, $utf8)
            $applicationLines = @(Get-DependencyLines $application $dependencies) + @('probe_lib = { path = "../lib" }')
            $applicationManifest = "[package]`nname = `"probe`"`nkind = `"executable`"`nroot = `"src`"`nentry = `"src/main.buk`"`n[dependencies]`n" + ($applicationLines -join "`n") + "`n"
            [IO.File]::WriteAllText((Join-Path $application 'buk.toml'), $applicationManifest, $utf8)
            if ($Case.kind -ceq 'published-artifact') {
                $consumer = Join-Path $Directory 'consumer'
                New-Item -ItemType Directory -Force -Path $consumer | Out-Null
                Copy-Item -LiteralPath (Join-Path $Case.path 'main.buk') -Destination (Join-Path $consumer 'main.buk')
                [IO.File]::WriteAllText((Join-Path $application 'src/main.buk'), 'module Main; export func Main(): i32 { return 0; }', $utf8)
            }
            return Join-Path $application 'buk.toml'
        }
        'package' {
            $package = Join-Path $Directory 'pkg'
            Copy-Item -LiteralPath $Case.path -Destination $package -Recurse
            $lines = @(Get-DependencyLines $package $dependencies)
            if ($lines.Count) { [IO.File]::AppendAllText((Join-Path $package 'buk.toml'), "`n[dependencies]`n" + ($lines -join "`n") + "`n", $utf8) }
            return Join-Path $package 'buk.toml'
        }
    }
}

# The diagnostics document of one `bukc ... --diagnostics json` run, or $null.
function Read-DiagnosticsDocument([string] $Text) {
    $trimmed = $Text.Trim()
    if (-not $trimmed.StartsWith('{')) { return $null }
    try { $document = $trimmed | ConvertFrom-Json -Depth 20 } catch { return $null }
    if ($document.PSObject.Properties.Name -notcontains 'schemaVersion' -or $document.schemaVersion -cne 'buk.cli-diagnostics.v1') { return $null }
    return $document
}

# The diagnostics a document lists; a failure document (internal, infrastructure) lists none.
function Get-DocumentDiagnostics($Document) {
    if ($null -eq $Document -or $Document.PSObject.Properties.Name -notcontains 'diagnostics') { return @() }
    return @($Document.diagnostics)
}

# A position relative to the case directory, so snapshots compare across runs.
function Get-CasePosition([string] $CaseDirectory, $Located) {
    if (-not $Located.path) { return $null }
    return [ordered]@{ path = [IO.Path]::GetRelativePath($CaseDirectory, $Located.path).Replace('\', '/'); line = $Located.line; column = $Located.column }
}

function ConvertTo-CaseDiagnostics([string] $CaseDirectory, $Document) {
    return @(foreach ($diagnostic in (Get-DocumentDiagnostics $Document)) {
            [ordered]@{
                id = $diagnostic.id
                position = Get-CasePosition $CaseDirectory $diagnostic
                message = $diagnostic.message
                related = @(foreach ($related in @($diagnostic.related)) { [ordered]@{ position = Get-CasePosition $CaseDirectory $related; label = $related.label } })
                notes = @($diagnostic.notes)
            }
        })
}

$InternalText = 'internal compiler error|infrastructure:'
$InternalCategories = @('Infrastructure', 'Invariant')

# The outcome of a case without a verdict: a tool error, or an internal error.
function New-FailedOutcome([string] $Kind, [string] $Failure, $Seconds) {
    return [pscustomobject][ordered]@{ kind = $Kind; bukcExit = $null; runExit = $null; diagnostics = @(); failure = $Failure; stdout = $null; explain = $null; seconds = $Seconds }
}

# Builds one case (issuing the grants its build names), runs it when accepted
# and returns its outcome with the seconds its compile took. Grant requests belong
# to this build's graph; another case's declarations cannot supply its requests.
function Invoke-MatrixCase($Case, [string] $Directory, [hashtable] $Environment, [switch] $Explain) {
    if (Test-Path -LiteralPath $Directory) { Remove-Item -LiteralPath $Directory -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Directory | Out-Null
    # The compile clock runs through the grants, the build and the explanation, not the program's run.
    $compile = [Diagnostics.Stopwatch]::StartNew()
    $outcome = Invoke-MatrixCaseSteps $Case $Directory $Environment $compile -Explain:$Explain
    if ($Case.kind -ceq 'published-artifact') {
        $evidence = Join-Path $Directory 'execution.json'
        $outcome | Add-Member -NotePropertyName execution -NotePropertyValue $(if (Test-Path -LiteralPath $evidence) { Get-Content -LiteralPath $evidence -Raw | ConvertFrom-Json -Depth 12 } else { $null })
    }
    $outcome.seconds = [Math]::Round($compile.Elapsed.TotalSeconds, 1)
    return $outcome
}

# One bukc child of a case, given what is left of the case's compile limit.
function Invoke-CaseCompiler([string[]] $Arguments, [string] $Directory, [hashtable] $Environment, [Diagnostics.Stopwatch] $Compile) {
    return Invoke-Child $Bukc $Arguments $Directory $Environment ([Math]::Max(1, $CaseSeconds - [int][Math]::Floor($Compile.Elapsed.TotalSeconds)))
}

# The CLI engine loads the same artifact driver as the in-process engine, with
# the selected compiler's exact assemblies. Both publication and consumption
# run in this one process under the existing ephemeral projection authority.
function Invoke-ArtifactCompiler([string] $Directory, [string] $Manifest, [string] $Out, [hashtable] $Environment, [Diagnostics.Stopwatch] $Compile) {
    $compilerDirectory = Split-Path -Parent $Bukc
    $literal = { param([string] $Text) '@"' + $Text.Replace('"', '""') + '"' }
    $references = @(Get-ChildItem -LiteralPath $compilerDirectory -File | Where-Object { $_.Name -match '^(Buk\..*|bukc-host|LLVMSharp|LLVMSharp.Interop)\.dll$' } | Sort-Object Name -CaseSensitive | ForEach-Object { '#r ' + (& $literal $_.FullName) })
    $driver = Join-Path $RepositoryRoot 'tests/Buk.Tests/BorrowMatrixArtifact.fs'
    $text = ($references + @(('#load ' + (& $literal $driver)), ('let code, output, errors = Buk.Tests.BorrowMatrixArtifact.build {0} {1} {2}' -f (& $literal $Directory), (& $literal $Manifest), (& $literal $Out)), 'System.Console.Out.Write output', 'System.Console.Error.Write errors', 'exit code')) -join "`n"
    $script = Join-Path $Directory 'artifact.fsx'
    [IO.File]::WriteAllText($script, $text, $utf8)
    return Invoke-Child 'dotnet' @('fsi', '--quiet', '--exec', $script) $Directory $Environment ([Math]::Max(1, $CaseSeconds - [int][Math]::Floor($Compile.Elapsed.TotalSeconds)))
}

# Native evidence is produced by NativeBuild; this boundary verifies current physical bytes.
function Get-NativeRunWitness([string] $File, [string] $Executable) {
    $rows = @(Get-Content -LiteralPath $File -Raw | ConvertFrom-Json -Depth 32)
    $row = @($rows | Where-Object { $_.State -cin @('completed', 'receipt-reused') })[-1]
    if (-not $row -or -not $row.CodegenIdentity.Contains('|poison-quarantine-v1|') -or -not @($row.Objects).Count) { throw 'native evidence has no captured oracle completion' }
    $paths = [Collections.Generic.List[string]]::new()
    # Mirrors the owner NativeBuild.verifyDependencyInstrumentation: under the oracle every
    # non-empty Buk object (any partition; native inputs excluded) carries the oracle anchor.
    foreach ($object in @($row.Objects)) {
        $actual = (Get-FileHash -LiteralPath $object.PublishedPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -cne $object.PublishedSha256 -or $actual -cne $object.LinkedSha256) { throw 'native object differs from the actual link witness' }
        $ffi = @($row.NativeInputs | Where-Object { $_.Kind -ceq 'object' -and $_.Path -ceq $object.PublishedPath }).Count
        if (-not $ffi) {
            $bytes = [IO.File]::ReadAllBytes($object.PublishedPath)
            if ($bytes.Length -and -not [Text.Encoding]::ASCII.GetString($bytes).Contains('__buk_runtime_instrumentation_poison_quarantine_v1')) { throw 'Buk object lacks captured oracle anchor' }
        }
        $paths.Add($object.PublishedPath)
    }
    foreach ($input in @($row.NativeInputs)) {
        if ($input.Path) {
            $actual = (Get-FileHash -LiteralPath $input.Path -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actual -cne $input.CurrentSha256) { throw 'native input differs from link witness' }
            $paths.Add($input.Path)
        }
    }
    foreach ($library in @($row.SystemLibraries)) {
        $actual = (Get-FileHash -LiteralPath $library.Path -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -cne $library.RecordedSha256 -or $actual -cne $library.CurrentSha256) { throw 'system library differs from canonical link witness' }
        $paths.Add($library.Path)
    }
    $occurrence = 0
    foreach ($library in @($row.SdkLibraries)) {
        if ($library.Occurrence -ne $occurrence) { throw 'SDK occurrence order differs from canonical link witness' }
        $occurrence++
        if ($library.Path) {
            $actual = (Get-FileHash -LiteralPath $library.Path -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actual -cne $library.RecordedSha256 -or $actual -cne $library.CurrentSha256) { throw 'SDK library differs from canonical link witness' }
            $paths.Add($library.Path)
        }
    }
    foreach ($payload in @($row.RuntimePayloads)) {
        $source = (Get-FileHash -LiteralPath $payload.SourcePath -Algorithm SHA256).Hash.ToLowerInvariant()
        $deployed = (Get-FileHash -LiteralPath $payload.DeployedPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($source -cne $payload.RecordedSha256 -or $source -cne $payload.SourceSha256 -or $deployed -cne $source) { throw 'runtime deployment differs from authenticated payload source' }
        if ($row.State -ceq 'receipt-reused' -and $payload.DeployedSha256 -cne $deployed) { throw 'reused runtime deployment differs from receipt witness' }
        $paths.Add($payload.SourcePath); $paths.Add($payload.DeployedPath)
    }
    $paths.Add($row.LinkerPath); $paths.Add($Executable); $paths.Add($File)
    $files = @($paths | ForEach-Object { [ordered]@{ path = $_; sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() } })
    if ($files[-2].sha256 -cne $row.ExecutableSha256) { throw 'executable differs from link witness' }
    return [ordered]@{ runtimeInstrumentation = 'poison-quarantine-v1'; nativeLink = $row; files = $files; physical = (Get-ExecutionIdentity (Resolve-Engine)) }
}

function Invoke-MatrixCaseSteps($Case, [string] $Directory, [hashtable] $Environment, [Diagnostics.Stopwatch] $Compile, [switch] $Explain) {
    # A case overlays the oracle on its own copy; a caller without an overlay passes none.
    $Environment = if ($Environment) { $Environment.Clone() } else { @{} }
    $Environment['BUK_RUNTIME_ORACLE'] = 'poison-quarantine-v1'
    $linkEvidence = Join-Path $Directory 'native-link-evidence.json'
    if ($Case.kind -ceq 'published-artifact') { $linkEvidence = Join-Path $Directory 'consumer-native-link.json' }
    $outcome = [ordered]@{ kind = $null; bukcExit = $null; runExit = $null; diagnostics = @(); failure = $null; stdout = $null; explain = $null; seconds = $null }
    $timedOut = { param([string] $Step) $script:TimedOutCompiles++; New-FailedOutcome 'internal' "timed out after $CaseSeconds s: bukc $Step did not finish" $null }
    if ($Case.header.problems.Count) { $outcome.kind = 'tool-error'; $outcome.failure = 'invalid header: ' + ($Case.header.problems -join '; '); return [pscustomobject]$outcome }
    try { $manifest = New-CasePackage $Case $Directory } catch { $outcome.kind = 'tool-error'; $outcome.failure = $_.Exception.Message; return [pscustomobject]$outcome }
    $packageDirectory = if ($Case.kind -ceq 'published-artifact') { Join-Path $Directory 'consumer' } else { Split-Path -Parent $manifest }
    $out = Join-Path $Directory 'out'
    for ($pass = 0; ; $pass++) {
        $build = if ($Case.kind -ceq 'published-artifact') { Invoke-ArtifactCompiler $Directory $manifest $out $Environment $Compile } else { Invoke-CaseCompiler @('build', $manifest, '--out', $out, '--diagnostics', 'json', '--native-link-evidence', $linkEvidence) $Directory $Environment $Compile }
        if ($build.timedOut) { return & $timedOut 'build' }
        $document = Read-DiagnosticsDocument $build.stderr
        $pending = @(if ($build.exitCode -eq 1) { Get-DocumentDiagnostics $document | Where-Object { $_.id -ceq 'PRJ032' } })
        if (-not $pending.Count) { break }
        if ($pass -ge 2) { $outcome.kind = 'tool-error'; $outcome.failure = 'the build still names grants after two grant passes'; return [pscustomobject]$outcome }
        $packages = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
        foreach ($diagnostic in $pending) {
            if ($diagnostic.message -notmatch 'run: bukc authority grant (?:--target \S+ )?\S+ (?<packages>[A-Za-z0-9._ -]+)$') { $outcome.kind = 'tool-error'; $outcome.failure = "PRJ032 names no grant command: $($diagnostic.message)"; return [pscustomobject]$outcome }
            foreach ($package in @($Matches.packages.Trim() -split '\s+')) { [void] $packages.Add($package) }
        }
        $grant = Invoke-CaseCompiler (@('authority', 'grant', $manifest) + @($packages)) $Directory $Environment $Compile
        if ($grant.timedOut) { return & $timedOut 'authority grant' }
        if ($grant.exitCode -ne 0) { $outcome.kind = 'tool-error'; $outcome.failure = "grant failed: $($grant.stderr.Trim())"; return [pscustomobject]$outcome }
    }
    $outcome.bukcExit = $build.exitCode
    if ($document) { $outcome.diagnostics = @(ConvertTo-CaseDiagnostics $Directory $document) }
    $text = "$($build.stdout)`n$($build.stderr)"
    $listed = @(Get-DocumentDiagnostics $document)
    # A diagnostic of the compiler's own failure categories, or a failed build that lists no
    # diagnostic, reports a failure of the compiler rather than of the program.
    $compilerFault = @($listed | Where-Object { $_.category -cin $InternalCategories }).Count -or ($build.exitCode -eq 1 -and $document -and -not $listed.Count)
    if (($build.exitCode -notin @(0, 1)) -or ($text -match $InternalText) -or ($build.exitCode -eq 1 -and (-not $document -or $document.failure -cne 'diagnostics')) -or $compilerFault) {
        $outcome.kind = 'internal'
        $first = if ($listed.Count) { "$($listed[0].id) $($listed[0].message)" } elseif ($document) { "$($document.failure): $(if ($document.PSObject.Properties.Name -contains 'message') { $document.message })" } else { $build.stderr.Trim() }
        # A failure that names the case's files (a linker's object paths) names them under <case>, so snapshots of two runs compare.
        $first = $first.Replace($Directory, '<case>').Replace($Directory.Replace('\', '/'), '<case>')
        $outcome.failure = "bukc exit $($build.exitCode): " + $(if ($first.Length -gt 300) { $first.Substring(0, 300) + '...' } else { $first })
        return [pscustomobject]$outcome
    }
    if ($build.exitCode -eq 1) { $outcome.kind = 'rejected'; return [pscustomobject]$outcome }
    $extension = if ($IsWindows) { '.exe' } else { '' }
    # A build that wrote no output directory wrote no executable.
    $executable = @(Get-ChildItem -LiteralPath $out -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -ceq $extension } | Sort-Object FullName)
    if ($executable.Count -ne 1) { $outcome.kind = 'tool-error'; $outcome.failure = "the build wrote $($executable.Count) executables, not one"; return [pscustomobject]$outcome }
    $Compile.Stop()
    $beforeNative = Get-NativeRunWitness $linkEvidence $executable[0].FullName
    [IO.File]::WriteAllText((Join-Path $Directory 'runtime-instrumentation-before.json'), ($beforeNative | ConvertTo-Json -Depth 32), $utf8)
    $run = Invoke-Child $executable[0].FullName @() $packageDirectory $null 60
    $afterNative = Get-NativeRunWitness $linkEvidence $executable[0].FullName
    [IO.File]::WriteAllText((Join-Path $Directory 'runtime-instrumentation-after.json'), ($afterNative | ConvertTo-Json -Depth 32), $utf8)
    if (($beforeNative | ConvertTo-Json -Depth 32 -Compress) -cne ($afterNative | ConvertTo-Json -Depth 32 -Compress)) { throw 'native object/executable/compiler/driver identity changed during execution' }
    [IO.File]::WriteAllText((Join-Path $Directory 'runtime-stderr.txt'), $run.stderr, $utf8)
    $Compile.Start()
    $outcome.kind = 'accepted'
    $outcome.stdout = $run.stdout
    if (@($run.stderr -split '\r?\n') -ccontains 'BUK_RUNTIME_ORACLE_VIOLATION_V1') { $outcome.failure = 'BUK_RUNTIME_ORACLE_VIOLATION_V1' }
    if ($run.timedOut) { $outcome.runExit = 'timeout' } else { $outcome.runExit = $run.exitCode }
    if ($Explain) {
        # The explanation names the case's files; the case directory becomes <case> so snapshots of two runs compare.
        $explanation = Invoke-CaseCompiler @('explain', 'borrow', $manifest) $Directory $Environment $Compile
        if ($explanation.timedOut) { return & $timedOut 'explain borrow' }
        $outcome.explain = if ($explanation.exitCode -eq 0) { $explanation.stdout.Replace("`r`n", "`n").Replace($Directory, '<case>').Replace($Directory.Replace('\', '/'), '<case>') } else { "explain borrow exited $($explanation.exitCode): $((@($explanation.stderr.Trim() -split "`n") | Select-Object -First 1).Trim())" }
    }
    return [pscustomobject]$outcome
}

# ---- Classification ----

# The class of one outcome against its expected verdict. An internal error is its
# own class whatever the expectation; without a verdict only oracle 5 applies.
function Get-MatrixClass($Verdict, $Outcome) {
    switch ($Outcome.kind) {
        'tool-error' { return 'tool-error' }
        'internal' { return 'internal-error' }
    }
    if ($Outcome.kind -ceq 'accepted' -and $Outcome.failure -ceq 'BUK_RUNTIME_ORACLE_VIOLATION_V1') { return 'wrong-code' }
    if ($null -eq $Verdict) { return 'no-verdict' }
    if ($Verdict.kind -ceq 'unsupported') { return 'unsupported' }
    # Outside the model: an acceptance must exit as generated; a rejection needs at least one
    # diagnostic, and every diagnostic must be located (a position in the case).
    if ($Verdict.kind -ceq 'unmodeled') {
        if ($Outcome.kind -ceq 'accepted') { if ("$($Outcome.runExit)" -ceq "$($Verdict.accept)") { return 'ok' } else { return 'wrong-code' } }
        $diagnostics = @($Outcome.diagnostics)
        if ($diagnostics.Count -and -not @($diagnostics | Where-Object { -not ($_.PSObject.Properties.Name -contains 'position' -and $_.position) }).Count) { return 'ok' }
        return 'wrong-diagnostic'
    }
    if ($Outcome.kind -ceq 'accepted') {
        if ($null -ne $Verdict.accept -and "$($Outcome.runExit)" -ceq "$($Verdict.accept)") { return 'ok' }
        return 'wrong-code'
    }
    if ($null -eq $Verdict.reject) { return 'false-rejection' }
    $ids = @($Outcome.diagnostics | ForEach-Object { $_.id } | Sort-Object -Unique)
    if ($ids.Count -and @($ids | Where-Object { $Verdict.reject -cnotcontains $_ }).Count -eq 0) { return 'ok' }
    return 'wrong-diagnostic'
}

# The class of a case with a known-failure mark: `known-failure` while the
# outcome still has the marked class and names the marked diagnostic ID (in a
# diagnostic or in the failure text), `stale-known-failure` otherwise, so a
# case that starts passing or fails differently turns the run red until its
# mark is updated or removed.
function Get-CaseClass($Header, $Outcome) {
    $class = Get-MatrixClass $Header.verdict $Outcome
    if ($Outcome.PSObject.Properties.Name -contains 'execution' -and $Outcome.execution) {
        $stage = if ($Header.stage) { $Header.stage } else { 'consumer' }
        if ($class -ceq 'ok' -and $Outcome.execution.stage -cne $stage) { $class = 'wrong-diagnostic' }
    }
    $mark = $Header.knownFailure
    if ($null -eq $mark) { return $class }
    $named = ($mark.id -ceq '<none>') -or @($Outcome.diagnostics | Where-Object { $_.id -ceq $mark.id }).Count -or "$($Outcome.failure)" -cmatch "(?<![A-Za-z0-9])$($mark.id)(?![0-9])"
    if ($class -ceq $mark.class -and $named) { return 'known-failure' }
    return 'stale-known-failure'
}

# What a twin must share with its base: the verdict (accepted with its exit code,
# or rejected) and any internal error.
function Get-VerdictSignature($Outcome) {
    switch ($Outcome.kind) {
        'accepted' { return "accepted exit $($Outcome.runExit)" }
        'rejected' { return 'rejected' }
        'internal' { return 'internal error' }
        default { return $Outcome.kind }
    }
}

# Adds `twin` (base case, rewrite, signatures, equal) to every twin record. A twin
# whose verdict differs from its base keeps its own class when that already says
# the twin is wrong; an ok twin that differs becomes twin-mismatch (the rewrite
# found what the verdict oracle alone did not: an internal error of the base, or
# two admissible verdicts of an `either` cell).
# The id of the case that the twin $Id (header `twin: $TwinOf ...`) compares
# with: $TwinOf beside the twin, else $TwinOf as an id; $null when $Ids (a
# hashtable keyed by case id) holds neither.
function Resolve-TwinBase([string] $Id, [string] $TwinOf, $Ids) {
    $baseId = (Join-Path (Split-Path -Parent $Id) $TwinOf).Replace('\', '/')
    if ($Ids.ContainsKey($baseId)) { return $baseId }
    if ($Ids.ContainsKey($TwinOf)) { return $TwinOf }
    return $null
}

function Compare-MatrixTwins($Records) {
    $byId = @{}
    foreach ($record in $Records) { $byId[$record.id] = $record }
    foreach ($record in $Records) {
        if (-not $record.twinOf) { continue }
        $baseId = Resolve-TwinBase $record.id $record.twinOf $byId
        if (-not $baseId) { $record.twin = [ordered]@{ base = $record.twinOf; rewrite = $record.rewrite; equal = $null; note = 'the base case is not in this run' }; if ($record.class -cin @('ok', 'known-failure', 'unsupported')) { $record.class = 'twin-mismatch' }; continue }
        $base = $byId[$baseId]
        $mine = Get-VerdictSignature $record.outcome
        $theirs = Get-VerdictSignature $base.outcome
        $equal = $mine -ceq $theirs
        $record.twin = [ordered]@{ base = $baseId; rewrite = $record.rewrite; signature = $mine; baseSignature = $theirs; equal = $equal }
        if (-not $equal -and $record.class -cin @('ok', 'known-failure', 'unsupported')) { $record.class = 'twin-mismatch' }
    }
}

# ---- Runs ----

# The engine of `run` and `snapshot`, and the identity of its compiler. Without
# -Bukc the cases build in-process in this checkout's test assembly
# (BorrowMatrixEngineRunTests), which holds this checkout's compiler build;
# with -Bukc they build through that compiler's command line, the one route for
# a compiler binary other than the checkout's build (a copied base compiler has
# no test assembly, and its assemblies cannot load beside the test assembly's).
# Both engines write the same outcome format; this file judges both.
function Resolve-Engine {
    if (-not $Bukc) {
        $script:RepositoryRoot = $RepositoryRoot
        . (Join-Path $PSScriptRoot 'harness-state.ps1')
        $script:TestAssembly = [IO.Path]::Combine($RepositoryRoot, 'tests', 'Buk.Tests', 'bin', 'Release', (Get-ReleaseTargetSuffix), 'Buk.Tests.dll')
        if (-not (Test-Path -LiteralPath $script:TestAssembly -PathType Leaf)) { throw "no test assembly at $script:TestAssembly; run pwsh ./tools/buk.ps1 build first" }
        return Get-CompilerIdentity 'in-process' (Split-Path -Parent $script:TestAssembly)
    }
    if (-not (Test-Path -LiteralPath $script:Bukc -PathType Leaf)) { throw "no compiler at $script:Bukc" }
    $script:Bukc = [IO.Path]::GetFullPath($script:Bukc)
    return Get-CompilerIdentity 'bukc' (Split-Path -Parent $script:Bukc)
}

# The assembly of every compiler project under src/, in ordinal project order:
# Buk.Compiler is bukc-host.dll; the NativeAOT client Buk.Client is no compiler
# assembly (it references none and never compiles).
function Get-CompilerAssemblyNames {
    return @(Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src') -Directory | Sort-Object Name -CaseSensitive | Where-Object { $_.Name -cne 'Buk.Client' } | ForEach-Object {
        if ($_.Name -ceq 'Buk.Compiler') { 'bukc-host.dll' } else { "$($_.Name).dll" }
    })
}

# The compiler a run used: the directory of its assemblies (bukc-host's for the
# command-line route, the test assembly's for the in-process engine) and one
# digest over the assembly of every compiler project, so a change in any
# compiler project changes the identity.
function Get-CompilerIdentity([string] $Engine, [string] $Directory) {
    $lines = foreach ($assembly in Get-CompilerAssemblyNames) {
        $path = Join-Path $Directory $assembly
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "the compiler directory $Directory has no $assembly" }
        "$assembly $((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant())"
    }
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($lines -join "`n") + "`n"))).ToLowerInvariant()
    $commit = (& git -C $RepositoryRoot rev-parse HEAD 2>$null)
    $dirty = [bool] (& git -C $RepositoryRoot --no-optional-locks status --porcelain --untracked-files=no -- src 2>$null)
    return [ordered]@{ engine = $Engine; compiler = $Directory; compilerSha256 = $digest; assemblies = @($lines); commit = "$commit".Trim(); sourceChanges = $dirty }
}

# Capture evidence before execution. Reclassification must not relabel retained
# outcomes with whatever compiler or driver happens to occupy the old path later.
function Get-ExecutionIdentity($Compiler, [string] $BinaryPath) {
    $drivers = [ordered]@{}
    foreach ($name in @('tests/Buk.Tests/BorrowMatrixArtifact.fs', 'tests/Buk.Tests/BorrowMatrixToolTests.fs')) { $drivers[$name] = (Get-FileHash -LiteralPath (Join-Path $RepositoryRoot $name) -Algorithm SHA256).Hash.ToLowerInvariant() }
    $binary = if ($BinaryPath) { $BinaryPath } elseif ($Compiler.engine -ceq 'in-process') { Join-Path $Compiler.compiler 'Buk.Tests.dll' } elseif ($Compiler.engine -ceq 'selftest') { Join-Path $Compiler.compiler 'engine.dll' } else { $Bukc }
    return [ordered]@{
        compiler = $Compiler
        runtimeInstrumentation = 'poison-quarantine-v1'
        engineBinary = [ordered]@{ path = $binary; sha256 = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant() }
        libraryInputSha256 = (Get-LibraryInputHash); driverSources = $drivers
        runnerRevision = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()
        generatorRevision = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'generate-borrow-matrix.ps1') -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

function Save-ExecutionIdentity([string] $RunDirectory, $Compiler) {
    $script:ExecutionIdentity = Get-ExecutionIdentity $Compiler
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'execution-identity.json'), ($script:ExecutionIdentity | ConvertTo-Json -Depth 8), $utf8)
}

# With $Stored (parity-rejudge) the runner may differ, since a later runner judges the stored
# outcomes and names itself as judgeRevision; every other part of the identity (compiler,
# engine binary, drivers, Std input, generator, instrumentation) must still be the current one.
function Read-ExecutionIdentity([string] $RunDirectory, [bool] $Stored = $false) {
    $file = Join-Path $RunDirectory 'execution-identity.json'
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "$RunDirectory has no captured execution identity" }
    $captured = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -Depth 12
    $current = Get-ExecutionIdentity (Get-CompilerIdentity $captured.compiler.engine $captured.compiler.compiler) $captured.engineBinary.path
    $rerun = if ($Stored) { '; the stored outcomes are from another compiler or driver: rerun parity' } else { '' }
    if ($captured.PSObject.Properties.Name -contains 'runtimeInstrumentation' -and $captured.runtimeInstrumentation -cne $current.runtimeInstrumentation) { throw "execution runtime instrumentation changed after the run$rerun" }
    foreach ($name in @('engineBinary', 'libraryInputSha256', 'driverSources', 'runnerRevision', 'generatorRevision')) {
        if ($Stored -and $name -ceq 'runnerRevision') { continue }
        if (($captured.$name | ConvertTo-Json -Depth 8 -Compress) -cne ($current[$name] | ConvertTo-Json -Depth 8 -Compress)) { throw "execution identity changed after the run: $name$rerun" }
    }
    if ($captured.compiler.compilerSha256 -cne $current.compiler.compilerSha256) { throw "execution compiler identity changed after the run$rerun" }
    return $captured
}

function Get-RunDirectory {
    if ($Output) { return [IO.Path]::GetFullPath($Output, $RepositoryRoot) }
    return Join-Path $RepositoryRoot ('.buk/borrow-matrix/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
}

# A case directory name (BP-R26). The one owner of case directory naming: every writer and reader
# derives the directory from the full case id, which records keep, so nothing reverses a hash. Ids
# up to the cap keep their readable form; longer ids keep a readable prefix, '-', then 12 hex of
# SHA256 of the full id, so a deep checkout stays under MAX_PATH for process launches (exe and
# working directory; see Test-SafeNameSelf).
$script:SafeNameCap = 32
function Get-SafeName([string] $Id) {
    $plain = $Id -replace '[^A-Za-z0-9._-]', '.'
    if ($plain.Length -le $script:SafeNameCap) { return $plain }
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Id))).ToLowerInvariant().Substring(0, 12)
    return $plain.Substring(0, $script:SafeNameCap - 13) + '-' + $hash
}

# Writes each case's package under <run>/cases (or its tool-error outcome when the
# case cannot be built) and returns the plan entries an engine builds; with
# -Explain an accepted case under a memory-safety directory is also explained.
function New-PlanEntries($Cases, [string] $RunDirectory, [switch] $Explain) {
    $caseRoot = Join-Path $RunDirectory 'cases'
    return @(foreach ($case in $Cases) {
            $directory = Join-Path $caseRoot (Get-SafeName $case.id)
            if (Test-Path -LiteralPath $directory) { throw "two cases share the case directory $directory" }
            New-Item -ItemType Directory -Force -Path $directory | Out-Null
            $manifest = $null
            $failure = if ($case.header.problems.Count) { 'invalid header: ' + ($case.header.problems -join '; ') } else { $null }
            if (-not $failure) { try { $manifest = New-CasePackage $case $directory } catch { $failure = $_.Exception.Message } }
            if ($failure) {
                [IO.File]::WriteAllText((Join-Path $directory 'outcome.json'), ((New-FailedOutcome 'tool-error' $failure $null) | ConvertTo-Json -Depth 4), $utf8)
            }
            [ordered]@{ id = $case.id; inputSha256 = $case.inputSha256; kind = $case.kind; path = $case.path; directory = $directory; manifest = $manifest; deps = @($case.header.deps); explain = [bool] ($Explain -and $case.id -match '(^|/)memory-safety/') }
        })
}

# Gives each plan entry (one per case of $Cases, in order) its shard, 0 to
# $Shards - 1. A twin group (a base case and every twin that compares with it,
# through any chain of twins) is one unit, so each twin is classified in its
# base case's shard; the groups take the shards round-robin in plan order. A
# chain of twins that returns to one of its cases has no base and is refused.
function Set-PlanShards($Entries, $Cases, [int] $Shards) {
    if ($Shards -lt 1) { throw 'a plan needs at least one shard' }
    $byId = @{}
    foreach ($case in $Cases) { $byId[$case.id] = $case }
    $groups = @{}
    for ($index = 0; $index -lt $Cases.Count; $index++) {
        $root = $Cases[$index]
        $seen = @{}
        while ($root.header.twinOf) {
            if ($seen.ContainsKey($root.id)) { throw "the twin cases $(@($seen.Keys | Sort-Object) -join ', ') form a cycle without a base case" }
            $seen[$root.id] = $true
            $baseId = Resolve-TwinBase $root.id $root.header.twinOf $byId
            if (-not $baseId) { break }
            $root = $byId[$baseId]
        }
        if (-not $groups.ContainsKey($root.id)) { $groups[$root.id] = $groups.Count % $Shards }
        $Entries[$index].shard = $groups[$root.id]
    }
}

# The in-process engine: writes the plan of $Cases and runs the test assembly's
# BorrowMatrixEngineRunTests on it, which builds every case with $Jobs workers
# and writes each outcome; its output goes to engine.log in the run directory.
function Invoke-InProcessRun($Cases, [string] $RunDirectory, [switch] $Explain) {
    $entries = @(New-PlanEntries $Cases $RunDirectory -Explain:$Explain)
    Set-PlanShards $entries @($Cases) 1
    $plan = [ordered]@{ schemaVersion = $PlanSchema; plan = 'run'; caseSeconds = $CaseSeconds; stopAfterTimeouts = $StopAfterTimeouts; jobs = $Jobs; shards = 1; cases = $entries; generatedRoot = $script:GeneratedRoot; failOn = $PlanFailOn; runnerRevision = (Get-FileHash $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant(); generatorRevision = (Get-FileHash (Join-Path $PSScriptRoot 'generate-borrow-matrix.ps1') -Algorithm SHA256).Hash.ToLowerInvariant(); base = (& git -C $RepositoryRoot rev-parse HEAD); seed = $Seed; selections = @(); sources = $script:RunSources }
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
    Invoke-PlannedEngine $RunDirectory
}

# Runs the test assembly's BorrowMatrixEngineRunTests on the plan already written in
# $RunDirectory; its output goes to engine.log.
function Invoke-PlannedEngine([string] $RunDirectory) {
    $log = Join-Path $RunDirectory 'engine.log'
    $arguments = @('test', $script:TestAssembly, '--filter', 'Category=BorrowMatrixEngine', '--results-directory', (Join-Path $RunDirectory 'test-results'), '--logger', 'console;verbosity=normal')
    $saved = $env:BUK_BORROW_MATRIX_RUN
    $env:BUK_BORROW_MATRIX_RUN = $RunDirectory
    $started = [DateTime]::UtcNow
    Push-Location -LiteralPath $RepositoryRoot
    try { & dotnet @arguments *> $log; $exitCode = $LASTEXITCODE }
    finally { Pop-Location; $env:BUK_BORROW_MATRIX_RUN = $saved }
    if ($exitCode -ne 0) { throw "the in-process engine failed (dotnet test exit $exitCode); see $log" }
    Assert-EngineRan $RunDirectory $started $log
}

# The engine names itself in engine.json when it starts; a skipped or missing test writes none,
# and an engine.json older than the run's start is a previous run's.
function Assert-EngineRan([string] $RunDirectory, [DateTime] $Started, [string] $Log) {
    $engine = Get-Item -LiteralPath (Join-Path $RunDirectory 'engine.json') -ErrorAction SilentlyContinue
    if (-not $engine -or $engine.LastWriteTimeUtc -lt $Started) { throw "the in-process engine did not run; see $Log" }
}

# The command-line engine: $Jobs worker processes run the chunks of $Cases with
# $Bukc (Invoke-Worker).
function Invoke-CommandLineRun($Cases, [string] $RunDirectory, [switch] $Explain) {
    $caseRoot = Join-Path $RunDirectory 'cases'
    # Worker caches live in one place under .buk and are reused by later runs.
    $cacheRoot = Join-Path $RepositoryRoot '.buk/borrow-matrix/cache'
    $workers = [Math]::Max(1, [Math]::Min($Jobs, $Cases.Count))
    $processes = @(for ($worker = 0; $worker -lt $workers; $worker++) {
            $chunk = [ordered]@{
                bukc = $Bukc; explain = [bool] $Explain; caseSeconds = $CaseSeconds; stopAfterTimeouts = $StopAfterTimeouts; cache =(Join-Path $cacheRoot "worker-$worker")
                cases = @(for ($index = $worker; $index -lt $Cases.Count; $index += $workers) { [ordered]@{ path = $Cases[$index].path; kind = $Cases[$index].kind; directory = (Join-Path $caseRoot (Get-SafeName $Cases[$index].id)) } })
            }
            $chunkPath = Join-Path $RunDirectory "chunk-$worker.json"
            [IO.File]::WriteAllText($chunkPath, ($chunk | ConvertTo-Json -Depth 6), $utf8)
            $arguments = @('-NoProfile', '-NonInteractive', '-File', $PSCommandPath, 'worker', '-Chunk', $chunkPath, '-RepositoryRoot', $RepositoryRoot)
            Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList $arguments -NoNewWindow -PassThru -RedirectStandardError (Join-Path $RunDirectory "worker-$worker.stderr.txt") -RedirectStandardOutput (Join-Path $RunDirectory "worker-$worker.stdout.txt")
        })
    foreach ($process in $processes) { $process.WaitForExit() }
}

# Runs every case in $Cases with the engine Resolve-Engine chose and returns one record per case.
function Invoke-MatrixRun($Cases, [string] $RunDirectory, [switch] $Explain) {
    $identity = Resolve-Engine
    Save-ExecutionIdentity $RunDirectory $identity
    $caseRoot = Join-Path $RunDirectory 'cases'
    # A reused run directory must not lend a stale outcome to a case whose engine died.
    if (Test-Path -LiteralPath $caseRoot) { Remove-Item -LiteralPath $caseRoot -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $caseRoot | Out-Null
    if ($Bukc) { Invoke-CommandLineRun $Cases $RunDirectory -Explain:$Explain }
    else { Invoke-InProcessRun $Cases $RunDirectory -Explain:$Explain }
    $script:ExecutionIdentity = Read-ExecutionIdentity $RunDirectory
    return @(Read-MatrixRecords $Cases $caseRoot)
}

$OutcomeKinds = @('accepted', 'rejected', 'internal', 'tool-error')

# The outcome an engine wrote for one case: a missing, unreadable or malformed
# outcome is a tool error, never a verdict.
function Read-CaseOutcome([string] $Path) {
    $failure = { param([string] $Text) New-FailedOutcome 'tool-error' $Text $null }
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return & $failure 'the engine wrote no outcome for this case (see worker-*.stderr.txt or the test output)' }
    try { $outcome = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -Depth 20 } catch { return & $failure "unreadable outcome: $($_.Exception.Message)" }
    if ($null -eq $outcome -or $outcome -isnot [pscustomobject] -or $outcome.PSObject.Properties.Name -notcontains 'kind' -or $OutcomeKinds -cnotcontains $outcome.kind) { return & $failure 'the outcome names no known kind' }
    foreach ($name in @('bukcExit', 'runExit', 'diagnostics', 'failure', 'stdout', 'explain', 'seconds')) { if ($outcome.PSObject.Properties.Name -notcontains $name) { return & $failure "the outcome has no '$name'" } }
    return $outcome
}

# One record per case from the outcomes under $CaseRoot, classified, with every twin compared.
function Read-MatrixRecords($Cases, [string] $CaseRoot) {
    $records = foreach ($case in $Cases) {
        $outcome = Read-CaseOutcome (Join-Path (Join-Path $CaseRoot (Get-SafeName $case.id)) 'outcome.json')
        if ($case.kind -ceq 'published-artifact' -and $outcome.kind -cne 'tool-error') {
            $execution = if ($outcome.PSObject.Properties.Name -contains 'execution') { $outcome.execution } else { $null }
            $problem = Get-ArtifactEvidenceProblem $execution
            if ($problem) { $outcome = New-FailedOutcome 'tool-error' $problem $null }
        }
        [pscustomobject][ordered]@{
            id = $case.id; kind = $case.kind; inputSha256 = $case.inputSha256; holes = @($case.header.holes); matrix = $case.header.matrix
            expected = $(if ($case.header.verdict) { $case.header.verdict } else { $null })
            expectedStage = $case.header.stage
            twinOf = $case.header.twinOf; rewrite = $case.header.rewrite
            knownFailure = $case.header.knownFailure; outcome = $outcome; class = (Get-CaseClass $case.header $outcome); twin = $null
        }
    }
    $records = @($records)
    Compare-MatrixTwins $records
    return $records
}

# The worker process: runs its chunk's cases in order with its own cache.
function Invoke-Worker {
    $chunk = Get-Content -LiteralPath $Chunk -Raw | ConvertFrom-Json -Depth 6
    $script:Bukc = $chunk.bukc
    $script:CaseSeconds = [int] $chunk.caseSeconds
    $script:StopAfterTimeouts = [int] $chunk.stopAfterTimeouts
    New-Item -ItemType Directory -Force -Path (Join-Path $chunk.cache 'store'), (Join-Path $chunk.cache 'key') | Out-Null
    $environment = @{ BUK_CACHE_DIR = (Join-Path $chunk.cache 'store'); BUK_CACHE_KEY_DIR = (Join-Path $chunk.cache 'key') }
    $script:TimedOutCompiles = 0
    foreach ($entry in @($chunk.cases)) {
        $case = New-MatrixCase $entry.kind $entry.path
        if ($script:TimedOutCompiles -ge $StopAfterTimeouts) {
            $outcome = New-FailedOutcome 'tool-error' "not built: the engine stopped after $StopAfterTimeouts compile(s) timed out" $null
        }
        else {
            try { $outcome = Invoke-MatrixCase $case $entry.directory $environment -Explain:($chunk.explain -and $case.id -match '(^|/)memory-safety/') }
            catch { $outcome = New-FailedOutcome 'tool-error' $_.Exception.Message $null }
        }
        New-Item -ItemType Directory -Force -Path $entry.directory | Out-Null
        [IO.File]::WriteAllText((Join-Path $entry.directory 'outcome.json'), ($outcome | ConvertTo-Json -Depth 20), $utf8)
        # Passing cases keep only their outcome; the packages of the others stay for inspection.
        if ($outcome.kind -in @('accepted', 'rejected')) { Get-ChildItem -LiteralPath $entry.directory -Directory | Remove-Item -Recurse -Force }
    }
}

# Runs the generator for one selection into $Directory and returns its matrix.json.
function Invoke-Generator([string] $Name, [int] $GeneratorSeed, [bool] $WithTwins, [string] $Directory) {
    $arguments = @('-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'generate-borrow-matrix.ps1'), '-Seed', $GeneratorSeed, '-Selection', $Name, '-OutputDirectory', $Directory)
    if ($WithTwins) { $arguments += '-Twins' }
    & (Get-Process -Id $PID).Path @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "generate-borrow-matrix.ps1 -Selection $Name failed with exit $LASTEXITCODE" }
    return Get-Content -LiteralPath (Join-Path $Directory 'matrix.json') -Raw | ConvertFrom-Json -Depth 8
}

function Get-GeneratedCases([string] $RunDirectory) {
    $directory = Join-Path $RunDirectory 'programs'
    $null = Invoke-Generator $Selection $Seed ([bool] $Twins) $directory
    return $directory
}

function Format-Outcome($Record) {
    $outcome = $Record.outcome
    switch ($outcome.kind) {
        'accepted' { return "accepted, exit $($outcome.runExit)" }
        'rejected' { return 'rejected: ' + ((@($outcome.diagnostics | ForEach-Object { $_.id }) | Group-Object | ForEach-Object { if ($_.Count -gt 1) { "$($_.Name)x$($_.Count)" } else { $_.Name } }) -join ' ') }
        default { return "$($outcome.kind): $($outcome.failure)" }
    }
}

function Format-Expected($Record) {
    $verdict = $Record.expected
    if ($null -eq $verdict) { return '(none)' }
    if ($verdict.kind -ceq 'unsupported') { return "unsupported ($($verdict.reason))" }
    $parts = @()
    if ($null -ne $verdict.reject) { $parts += 'reject ' + ($verdict.reject -join '|') }
    if ($null -ne $verdict.accept) { $parts += "accept $($verdict.accept)" }
    return $parts -join ' or '
}

# The run facts of `run` and `snapshot`: the selection, seed, twins and filter.
function Get-RunFacts {
    return [ordered]@{ selection = $Selection; seed = $(if ($Selection) { $Seed } else { $null }); twins = [bool] $Twins; filter = $Filter; description = $(if ($Selection) { "selection $Selection, seed $Seed$(if ($Twins) { ', with twins' })" } else { $null }) }
}

# Writes results.json (the compiler, the sources, $Facts, the counts and every
# case) and report.md, and returns the counts by class.
function Write-MatrixReport($Records, [string] $RunDirectory, $Identity, $Holes, [string[]] $Sources, $Facts) {
    $counts = [ordered]@{}
    foreach ($name in $ClassNames) { $counts[$name] = @($Records | Where-Object { $_.class -ceq $name }).Count }
    $twinDifferences = @($Records | Where-Object { $_.twin -and $_.twin.equal -eq $false }).Count
    $document = [ordered]@{ schemaVersion = 'buk.borrow-matrix-run.v1'; compiler = $Identity; sources = $Sources }
    foreach ($fact in $Facts.GetEnumerator()) { if ($fact.Key -cne 'description') { $document[$fact.Key] = $fact.Value } }
    $document.counts = $counts
    $document.twinDifferences = $twinDifferences
    $document.cases = $Records
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'results.json'), ($document | ConvertTo-Json -Depth 24), $utf8)
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('# Borrow matrix run')
    $lines.Add('')
    $lines.Add("Compiler ($($Identity.engine)): ``$($Identity.compilerSha256.Substring(0, 16))`` at commit ``$($Identity.commit)``$(if ($Identity.sourceChanges) { ' (uncommitted compiler source changes)' }). Cases: $($Records.Count) from $($Sources -join ', ')$(if ($Facts.description) { " ($($Facts.description))" }).")
    $lines.Add('')
    $lines.Add('| Class | Cases |')
    $lines.Add('| --- | --- |')
    foreach ($name in $ClassNames) { if ($counts[$name]) { $lines.Add("| $name | $($counts[$name]) |") } }
    $timed = @($Records | Where-Object { $null -ne $_.outcome.seconds } | Sort-Object { [double] $_.outcome.seconds } -Descending)
    if ($timed.Count) {
        $lines.Add('')
        $lines.Add("Slowest compile: $($timed[0].outcome.seconds) s (``$($timed[0].id)``); the case limit is $CaseSeconds s.")
    }
    if ($Records | Where-Object { $_.twinOf }) {
        $lines.Add('')
        $lines.Add("Twins whose verdict differs from their base case (in any class): $twinDifferences.")
    }
    $holeIds = @($Records | ForEach-Object { $_.holes } | Sort-Object -Unique)
    if ($holeIds.Count) {
        $lines.Add('')
        $lines.Add('## By hole')
        $lines.Add('')
        $lines.Add('| Hole | Story slice | Spec | Cases | Classes |')
        $lines.Add('| --- | --- | --- | --- | --- |')
        foreach ($hole in $holeIds) {
            $members = @($Records | Where-Object { $_.holes -ccontains $hole })
            $classes = ($members | Group-Object class | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '
            $info = if ($Holes.ContainsKey($hole)) { $Holes[$hole] } else { [pscustomobject]@{ slice = '?'; spec = '?' } }
            $lines.Add("| $hole | $($info.slice) | $($info.spec) | $($members.Count) | $classes |")
        }
    }
    $lines.Add('')
    $lines.Add('## Cases that are not ok')
    $lines.Add('')
    $notOk = @($Records | Where-Object { $_.class -notin @('ok', 'unsupported') })
    if (-not $notOk.Count) { $lines.Add('None.') }
    foreach ($record in $notOk | Sort-Object class, id) {
        $twin = if ($record.twin -and $record.twin.Contains('baseSignature')) { " Twin of ``$($record.twin.base)`` ($($record.twin.rewrite)): base $($record.twin.baseSignature)." } elseif ($record.twin) { " Twin of ``$($record.twin.base)`` ($($record.twin.rewrite)): $($record.twin.note)." } else { '' }
        $holeText = if (@($record.holes).Count) { ' [' + (@($record.holes) -join ', ') + ']' } else { '' }
        $mark = if ($record.knownFailure) { " Marked known failure: $($record.knownFailure.class) $($record.knownFailure.id) ($($record.knownFailure.reason))$(if ($record.class -ceq 'stale-known-failure') { '; the outcome no longer matches it: update or remove the mark' })." } else { '' }
        $lines.Add("- **$($record.class)** ``$($record.id)``$holeText$(if ($record.matrix) { " ($($record.matrix))" }): expected $(Format-Expected $record); got $(Format-Outcome $record).$twin$mark")
    }
    $unsupported = @($Records | Where-Object { $_.class -ceq 'unsupported' })
    if ($unsupported.Count) {
        $lines.Add('')
        $lines.Add('## Outside the oracle (unsupported)')
        $lines.Add('')
        foreach ($record in $unsupported | Sort-Object id) { $lines.Add("- ``$($record.id)``: $($record.expected.reason); got $(Format-Outcome $record).") }
    }
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'report.md'), ($lines -join "`n") + "`n", $utf8)
    return $counts
}

function Get-RunCases([string] $RunDirectory) {
    # `pwsh -File` passes -Path a,b as one string, so entries may also be comma-separated.
    $paths = @($Path | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    # @() around the whole `if`: its output of one path would otherwise be a string, and [0] its first character.
    $sources = @(if ($Selection) { Get-GeneratedCases $RunDirectory } elseif ($paths.Count) { $paths } else { Join-Path $RepositoryRoot 'tests/borrow-matrix/audit' })
    if ($Selection) { $script:GeneratedRoot = [IO.Path]::GetFullPath($sources[0]) }
    if ($Selection -and $paths.Count) { $sources += $paths }
    $holes = Read-Holes
    $cases = @(Select-MatrixCases @(Get-MatrixCases $sources) $holes)
    if (-not $cases.Count) { throw 'no case matches' }
    $script:RunSources = @($sources | ForEach-Object { Get-RelativeName ([IO.Path]::GetFullPath($_, $RepositoryRoot)) })
    return [pscustomobject]@{ cases = $cases; holes = $holes; sources = @($sources | ForEach-Object { Get-RelativeName ([IO.Path]::GetFullPath($_, $RepositoryRoot)) }) }
}

function Invoke-RunAction {
    # `pwsh -File` passes -FailOn a,b as one string; an unknown class is refused rather than ignored.
    $failOn = @($FailOn | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    foreach ($name in $failOn) { if ($ClassNames -cnotcontains $name) { throw "unknown -FailOn class '$name'; use one of $($ClassNames -join ', ')" } }
    $identity = Resolve-Engine
    $runDirectory = Get-RunDirectory
    New-Item -ItemType Directory -Force -Path $runDirectory | Out-Null
    $selected = Get-RunCases $runDirectory
    Write-Host "borrow-matrix: $($selected.cases.Count) case(s), $Jobs worker(s) ($($identity.engine)), run directory $runDirectory"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $records = Invoke-MatrixRun $selected.cases $runDirectory
    $counts = Write-MatrixReport $records $runDirectory $identity $selected.holes $selected.sources (Get-RunFacts)
    if ($WriteSnapshot) { Write-VerdictSnapshot $records $runDirectory $identity $selected.sources }
    $summary = ($counts.GetEnumerator() | Where-Object { $_.Value } | ForEach-Object { "$($_.Key) $($_.Value)" }) -join ', '
    Write-Host "borrow-matrix: $summary ($([Math]::Round($timer.Elapsed.TotalMinutes, 1)) min)"
    Write-Host "report: $(Join-Path $runDirectory 'report.md')"
    $failing = @($failOn | Where-Object { $counts[$_] })
    if ($failing.Count) { Write-Host "FAIL borrow-matrix: $(($failing | ForEach-Object { "$_ $($counts[$_])" }) -join ', ')"; exit 1 }
}

# ---- The plan of the S3 sample ----

# Every unexpected class fails a planned run. Exact historical marks and
# explicitly unsupported cells remain separately visible.
$PlanFailOn = @('internal-error', 'wrong-code', 'tool-error', 'stale-known-failure', 'false-rejection', 'wrong-diagnostic', 'twin-mismatch', 'no-verdict')
# The S3 sample: the pairwise set of one fixed seed, so every six-dimension pair
# is checked on every landing, and a sample of the full product whose seed the
# base commit gives, so successive landings check different programs.
$S3PairsSeed = 1
$S3SampleSize = 100
$PlanSchema = 'buk.borrow-matrix-plan.v2'
# The shards of the S3 sample: BorrowMatrixSampleShard0Tests to
# BorrowMatrixSampleShard3Tests each build and classify one; the test suite
# checks that its shard classes match this count.
$S3Shards = 4
# The store's staged audit probes; every other stored program is a hand-written regression.
$AuditPrefix = 'tests/borrow-matrix/audit/'

# The base commit that seeds a plan: -Base, else BUK_BORROW_MATRIX_BASE (S3 sets
# it to the candidate's base identity), else the merge base of HEAD and
# origin/main, else HEAD.
function Resolve-BaseCommit {
    $text = if ($Base) { $Base } elseif ($env:BUK_BORROW_MATRIX_BASE) { $env:BUK_BORROW_MATRIX_BASE } else { $null }
    if (-not $text) {
        $remote = "$(& git -C $RepositoryRoot rev-parse --verify --quiet 'refs/remotes/origin/main^{commit}' 2>$null)".Trim()
        $text = if ($remote) { "$(& git -C $RepositoryRoot merge-base HEAD $remote 2>$null)".Trim() } else { "$(& git -C $RepositoryRoot rev-parse HEAD 2>$null)".Trim() }
    }
    if ($text -cnotmatch '\A[0-9a-f]{40}\z') { throw "the base commit must be a full lowercase commit ID, not '$text'" }
    return $text
}

# The seed of a base commit: its first eight hexadecimal digits, without the sign bit.
function Get-BaseSeed([string] $Commit) {
    if ($Commit -cnotmatch '\A[0-9a-f]{40}\z') { throw "the base commit must be a full lowercase commit ID, not '$Commit'" }
    return [int] ([Convert]::ToInt64($Commit.Substring(0, 8), 16) -band 0x7FFFFFFF)
}

# The generated selections of the S3 sample.
function Get-PlanSelections([int] $RotatingSeed) {
    return @(
        [ordered]@{ name = 'pairs'; selection = 'pairs'; seed = $S3PairsSeed; twins = $false }
        [ordered]@{ name = 'sample'; selection = "sample:$S3SampleSize"; seed = $RotatingSeed; twins = $false }
    )
}

# Writes the S3 sample's programs, one package per case (or its tool-error
# outcome when the case cannot be built), and plan.json into a new run directory.
function Invoke-PlanAction {
    if (-not $Output) { throw 'plan needs -Output <new run directory>' }
    $runDirectory = Get-RunDirectory
    if (Test-Path -LiteralPath $runDirectory) { throw "plan writes a new run directory, and $runDirectory exists" }
    $commit = Resolve-BaseCommit
    $rotating = Get-BaseSeed $commit
    $programs = Join-Path $runDirectory 'programs'
    New-Item -ItemType Directory -Force -Path $programs | Out-Null
    $script:GeneratedRoot = [IO.Path]::GetFullPath($programs)
    $selections = @(foreach ($selection in Get-PlanSelections $rotating) {
            $matrix = Invoke-Generator $selection.selection $selection.seed $selection.twins (Join-Path $programs $selection.name)
            $selection.cases = [int] $matrix.counts.cases
            $selection.skipped = [int] $matrix.counts.skipped
            $selection.generatorRevision = $matrix.generatorRevision
            if ($selection.cases -eq 0) { throw "the $($selection.name) selection generated no case" }
            $selection
        })
    $generated = @(Get-MatrixCases @($programs))
    if ($generated.Count -ne ($selections | ForEach-Object { $_.cases } | Measure-Object -Sum).Sum) { throw 'the generated programs differ from the cases the generator listed' }
    if ($selections[1].cases -ne $S3SampleSize) { throw "the rotating sample holds $($selections[1].cases) cases, not $S3SampleSize" }
    $store = @(Get-MatrixCases @(Join-Path $RepositoryRoot 'tests/borrow-matrix'))
    # The fixed core: every stored program of a known hole, so a fixed hole cannot
    # silently reopen, and every hand-written regression (each program outside
    # audit/, the store's staged audit probes).
    $core = @($store | Where-Object { @($_.header.holes).Count -or -not $_.id.StartsWith($AuditPrefix, [StringComparison]::Ordinal) })
    $regressions = @($core | Where-Object { -not $_.id.StartsWith($AuditPrefix, [StringComparison]::Ordinal) }).Count
    if (-not $core.Count) { throw 'the plan has no stored case' }
    $planned = @(@($generated) + @($core))
    $entries = @(New-PlanEntries $planned $runDirectory)
    Set-PlanShards $entries $planned $S3Shards
    $document = [ordered]@{
        schemaVersion = $PlanSchema; plan = 's3'; base = $commit; seed = $rotating
        generatorRevision = $selections[0].generatorRevision
        runnerRevision = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()
        failOn = $PlanFailOn; caseSeconds = $CaseSeconds; stopAfterTimeouts = $StopAfterTimeouts; jobs = $Jobs; shards = $S3Shards; generatedRoot = $script:GeneratedRoot; selections = $selections
        storeCases = $core.Count; regressionCases = $regressions
        sources = @(@($selections | ForEach-Object { "generated/$($_.name) ($($_.selection), seed $($_.seed))" }) + @('tests/borrow-matrix (programs with a hole, and every program outside audit/)'))
        cases = $entries
    }
    [IO.File]::WriteAllText((Join-Path $runDirectory 'plan.json'), ($document | ConvertTo-Json -Depth 8), $utf8)
    Save-ExecutionIdentity $runDirectory (Resolve-Engine)
    Write-Host "borrow-matrix plan s3: $($entries.Count) case(s) ($(($selections | ForEach-Object { "$($_.name) $($_.cases)" }) -join ', '), store $($core.Count) of which $regressions outside audit/), $S3Shards shards, $Jobs worker(s), base $commit, seed $rotating, generator $($document.generatorRevision.Substring(0, 16)) -> $runDirectory"
}

# Classifies the outcomes of a planned run and writes its results.json and
# report.md. The engine that built the cases names itself in engine.json. With
# $Only (a shard of the plan) it classifies only that shard's cases and writes
# its results.json and report.md into <run>/shard-<n>.
function Invoke-Classify([string] $RunDirectory, $Only = $null) {
    $planPath = Join-Path $RunDirectory 'plan.json'
    if (-not (Test-Path -LiteralPath $planPath -PathType Leaf)) { throw "$RunDirectory holds no plan.json" }
    $plan = Get-Content -LiteralPath $planPath -Raw | ConvertFrom-Json -Depth 10
    if ($plan.schemaVersion -cne $PlanSchema) { throw "$planPath is not a $PlanSchema document" }
    $enginePath = Join-Path $RunDirectory 'engine.json'
    if (-not (Test-Path -LiteralPath $enginePath -PathType Leaf)) { throw "$RunDirectory holds no engine.json: no engine built this plan" }
    $engine = Get-Content -LiteralPath $enginePath -Raw | ConvertFrom-Json -Depth 4
    $script:ExecutionIdentity = Read-ExecutionIdentity $RunDirectory
    if ($engine.engine -cne $script:ExecutionIdentity.compiler.engine -or [IO.Path]::GetFullPath($engine.compiler) -cne [IO.Path]::GetFullPath($script:ExecutionIdentity.compiler.compiler)) { throw 'engine differs from captured execution identity' }
    if ($plan.runnerRevision -cne $script:ExecutionIdentity.runnerRevision -or $plan.generatorRevision -cne $script:ExecutionIdentity.generatorRevision) { throw 'plan differs from captured tool identity' }
    $script:GeneratedRoot = $plan.generatedRoot
    # Every case belongs to exactly one shard of the plan.
    $shards = if ($plan.PSObject.Properties.Name -contains 'shards') { $plan.shards } else { $null }
    if ($shards -isnot [long] -or $shards -lt 1) { throw "$planPath names no shard count" }
    foreach ($entry in @($plan.cases)) {
        if ($entry.PSObject.Properties.Name -notcontains 'shard' -or $entry.shard -isnot [long] -or $entry.shard -lt 0 -or $entry.shard -ge $shards) { throw "the plan's case $($entry.id) has no shard of 0 to $($shards - 1)" }
    }
    $selected = @($plan.cases)
    $reportDirectory = $RunDirectory
    if ($null -ne $Only) {
        if ($Only -ge $shards) { throw "the plan has $shards shard(s); there is no shard $Only" }
        $selected = @($selected | Where-Object { $_.shard -eq $Only })
        $reportDirectory = Join-Path $RunDirectory "shard-$Only"
        New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    }
    $cases = @(foreach ($entry in $selected) {
            $case = New-MatrixCase $entry.kind $entry.path
            if ($case.id -cne $entry.id) { throw "the plan's case $($entry.id) now reads as $($case.id)" }
            if ($entry.inputSha256 -cne $case.inputSha256) { throw "the plan's input changed: $($entry.id)" }
            $case
        })
    if (-not $cases.Count) { throw "$planPath lists no case$(if ($null -ne $Only) { " in shard $Only" })" }
    $failOn = @($plan.failOn)
    foreach ($name in $failOn) { if ($ClassNames -cnotcontains $name) { throw "the plan's failOn names the unknown class '$name'" } }
    $records = @(Read-MatrixRecords $cases (Join-Path $RunDirectory 'cases'))
    $facts = [ordered]@{
        plan = $plan.plan; base = $plan.base; seed = $plan.seed; generatorRevision = $plan.generatorRevision; runnerRevision = $plan.runnerRevision
        selections = $plan.selections; failOn = $failOn; description = "plan $($plan.plan), base $($plan.base), seed $($plan.seed), generator $("$($plan.generatorRevision)".Substring(0, 16))$(if ($null -ne $Only) { ", shard $Only of $shards" })"
    }
    if ($null -ne $Only) { $facts.shard = $Only; $facts.shards = $shards }
    $identity = $script:ExecutionIdentity.compiler
    $counts = Write-MatrixReport $records $reportDirectory $identity (Read-Holes) @($plan.sources) $facts
    if ($WriteSnapshot) { Write-VerdictSnapshot $records $reportDirectory $identity @($plan.sources) }
    return [pscustomobject]@{ counts = $counts; failing = @($failOn | Where-Object { $counts[$_] }); description = "$($facts.description), runner $("$($plan.runnerRevision)".Substring(0, 16)), compiler $($identity.engine) $($identity.compilerSha256)"; cases = $records.Count; reportDirectory = $reportDirectory }
}

function Invoke-ClassifyAction {
    if (-not $Output) { throw 'classify needs -Output <run directory>' }
    $runDirectory = Get-RunDirectory
    $result = Invoke-Classify $runDirectory $ShardIndex
    $summary = ($result.counts.GetEnumerator() | Where-Object { $_.Value } | ForEach-Object { "$($_.Key) $($_.Value)" }) -join ', '
    Write-Host "borrow-matrix classify: $($result.cases) case(s), $summary ($($result.description))"
    Write-Host "report: $(Join-Path $result.reportDirectory 'report.md')"
    if ($result.failing.Count) { Write-Host "FAIL borrow-matrix: $(($result.failing | ForEach-Object { "$_ $($result.counts[$_])" }) -join ', ')"; exit 1 }
    Write-Host 'PASS borrow-matrix classify'
}

# ---- The source-free parity oracle (BORROW-QUALIFY-001 T5.1, exit gate 5) ----

# Each case of the named subset is planned twice, from source and source-free, and the two
# outcomes must agree. The entry ids carry the side after '@', so both sides share the
# runner's case directories, engines and classes; no second pipeline exists.
$ParitySides = [ordered]@{ source = $null; 'source-free' = 'published-artifact' }
# Family 2: every generated library cell (B=library) of this selection and seed.
$ParityLibrarySelection = 'triples'
$ParityLibrarySeed = 1
# The S3 sampled form (spec T5.1, fixed at assignment): every stored pair, plus draws of
# these sizes from families 2 and 3 seeded by the base commit, never above the ceiling.
$ParitySampleLibrary = 16
$ParitySampleCorpus = 32
$ParitySampleCeiling = 240
# A side whose own class is one of these is a finding whatever the other side did.
$ParityFaultClasses = @('internal-error', 'tool-error', 'wrong-code')

# The named subset: family 1, the stored cross-package matrix pairs; family 2, the generated
# library cells; family 3, the library-shaped corpus cases (BP-R119: a single-file corpus case
# with a non-empty deps; multi-module package cases cross no package boundary). With $Paths
# (fixtures and focused runs) the subset is the pairs and dependency-bearing files under them.
function Get-ParitySubset([string] $RunDirectory, [string[]] $Paths) {
    $pairKind = { param($Case) $Case.kind -cin @('source-path', 'published-artifact') }
    if (@($Paths | Where-Object { $_ }).Count) {
        $named = @(Get-MatrixCases $Paths | Where-Object { (& $pairKind $_) -or ($_.kind -ceq 'file' -and @($_.header.deps).Count) })
        return @($named | ForEach-Object { [pscustomobject]@{ family = 'paths'; case = $_ } })
    }
    $stored = @(Get-MatrixCases @(Join-Path $RepositoryRoot 'tests/borrow-matrix') | Where-Object { & $pairKind $_ })
    $programs = Join-Path $RunDirectory 'programs'
    $null = Invoke-Generator $ParityLibrarySelection $ParityLibrarySeed $false (Join-Path $programs $ParityLibrarySelection)
    $script:GeneratedRoot = [IO.Path]::GetFullPath($programs)
    $generated = @(Get-MatrixCases @($programs) | Where-Object { & $pairKind $_ })
    $corpus = @(Get-MatrixCases @(Join-Path $RepositoryRoot 'tests/corpus') | Where-Object { $_.kind -ceq 'file' -and @($_.header.deps).Count })
    if (-not $stored.Count -or -not $generated.Count -or -not $corpus.Count) { throw "a parity family is empty: stored $($stored.Count), library $($generated.Count), corpus $($corpus.Count)" }
    return @(
        @($stored | ForEach-Object { [pscustomobject]@{ family = 'stored-pair'; case = $_ } })
        @($generated | ForEach-Object { [pscustomobject]@{ family = 'library-cell'; case = $_ } })
        @($corpus | ForEach-Object { [pscustomobject]@{ family = 'corpus'; case = $_ } })
    )
}

# The first $Count members in the order of SHA256(seed:id): deterministic for one seed,
# different for another, independent of the runtime's Random.
function Select-ParityDraw($Members, [int] $DrawSeed, [int] $Count) {
    $keyed = @($Members | ForEach-Object { [pscustomobject]@{ key = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes("$($DrawSeed):$($_.case.id)"))); member = $_ } })
    return @($keyed | Sort-Object -Property key -CaseSensitive | Select-Object -First $Count | ForEach-Object { $_.member })
}

# The S3 sampled form of a subset: every stored pair and the seeded draws.
function Select-ParitySample($Subset, [int] $DrawSeed) {
    $sample = @(
        @($Subset | Where-Object { $_.family -ceq 'stored-pair' })
        @(Select-ParityDraw @($Subset | Where-Object { $_.family -ceq 'library-cell' }) $DrawSeed $ParitySampleLibrary)
        @(Select-ParityDraw @($Subset | Where-Object { $_.family -ceq 'corpus' }) $DrawSeed $ParitySampleCorpus)
    )
    if ($sample.Count -gt $ParitySampleCeiling) { throw "the parity sample holds $($sample.Count) cases, above its ceiling of $ParitySampleCeiling (spec T5.1)" }
    return $sample
}

# The two sides of one subset case: copies with the side in the id and no twin header (the
# parity pairing replaces the twin comparison for these entries).
function New-ParitySides($Member) {
    $case = $Member.case
    foreach ($side in $ParitySides.Keys) {
        $kind = if ($ParitySides[$side]) { $ParitySides[$side] } elseif ($case.kind -ceq 'file') { 'file' } else { 'source-path' }
        $header = $case.header.PSObject.Copy()
        $header.twinOf = $null
        $header.rewrite = $null
        [pscustomobject]@{ id = "$($case.id)@$side"; kind = $kind; path = $case.path; header = $header; inputSha256 = $case.inputSha256; sourceSha256 = $case.sourceSha256; family = $Member.family; baseId = $case.id; side = $side }
    }
}

# Writes a parity plan: the subset (or its sample), both sides of every case, one shard.
function Write-ParityPlan([string] $RunDirectory, [bool] $Sampled, [string[]] $Paths) {
    if (Test-Path -LiteralPath $RunDirectory) { throw "a parity plan writes a new run directory, and $RunDirectory exists" }
    New-Item -ItemType Directory -Force -Path $RunDirectory | Out-Null
    $commit = Resolve-BaseCommit
    $drawSeed = Get-BaseSeed $commit
    $subset = @(Get-ParitySubset $RunDirectory $Paths)
    if (-not $subset.Count) { throw 'the parity subset is empty' }
    $members = if ($Sampled) { @(Select-ParitySample $subset $drawSeed) } else { $subset }
    $cases = @($members | ForEach-Object { New-ParitySides $_ })
    $entries = @(New-PlanEntries $cases $RunDirectory)
    for ($index = 0; $index -lt $entries.Count; $index++) {
        $entries[$index].shard = 0
        $entries[$index].baseId = $cases[$index].baseId
        $entries[$index].side = $cases[$index].side
        $entries[$index].family = $cases[$index].family
    }
    $families = [ordered]@{}
    foreach ($name in @('stored-pair', 'library-cell', 'corpus', 'paths')) {
        $count = @($subset | Where-Object { $_.family -ceq $name }).Count
        if ($count) { $families[$name] = [ordered]@{ subset = $count; planned = @($members | Where-Object { $_.family -ceq $name }).Count } }
    }
    $sources = if (@($Paths | Where-Object { $_ }).Count) { @($Paths | ForEach-Object { Get-RelativeName ([IO.Path]::GetFullPath($_, $RepositoryRoot)) }) } else { @('tests/borrow-matrix (pairs)', "generated/$ParityLibrarySelection seed $ParityLibrarySeed (B=library)", 'tests/corpus (single-file cases with deps)') }
    $document = [ordered]@{
        schemaVersion = $PlanSchema; plan = $(if ($Sampled) { 'parity-sample' } else { 'parity' }); base = $commit; seed = $drawSeed
        librarySelection = "$ParityLibrarySelection seed $ParityLibrarySeed"; sampleCeiling = $ParitySampleCeiling
        generatorRevision = (Get-FileHash (Join-Path $PSScriptRoot 'generate-borrow-matrix.ps1') -Algorithm SHA256).Hash.ToLowerInvariant()
        runnerRevision = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()
        failOn = $PlanFailOn; caseSeconds = $CaseSeconds; stopAfterTimeouts = $StopAfterTimeouts; jobs = $Jobs; shards = 1; generatedRoot = $script:GeneratedRoot; selections = @()
        sources = $sources; subsetCases = $subset.Count; plannedCases = $members.Count; families = $families
        cases = $entries
    }
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'plan.json'), ($document | ConvertTo-Json -Depth 8), $utf8)
    Save-ExecutionIdentity $RunDirectory (Resolve-Engine)
    Write-Host "borrow-matrix parity plan: $($members.Count) of $($subset.Count) subset case(s) ($(($families.GetEnumerator() | ForEach-Object { "$($_.Key) $($_.Value.planned)/$($_.Value.subset)" }) -join ', ')), $($entries.Count) build(s), $Jobs worker(s), base $commit -> $RunDirectory"
    return $document
}

# The ordered diagnostic IDs of an outcome.
function Get-ParityIds($Outcome) { return @(@($Outcome.diagnostics) | Where-Object { $_ } | ForEach-Object { "$($_.id)" }) }

# The ordered diagnostic positions and messages of an outcome, paths stripped: the two sides
# lay one program out under different package directories (pkg/src/main.buk against
# consumer/main.buk), so a path names the layout, not the verdict.
function Get-ParityPositions($Outcome) {
    return @(@($Outcome.diagnostics) | Where-Object { $_ } | ForEach-Object {
            $names = $_.PSObject.Properties.Name
            $position = if ($names -ccontains 'position' -and $_.position) { "$($_.position.line):$($_.position.column)" } else { '-' }
            $message = if ($names -ccontains 'message') { "$($_.message)" -replace '[A-Za-z0-9_.\\/:-]*\.buk\b', '<path>' } else { '' }
            "$($_.id)@$position $message"
        })
}

# The stage the source-free route reached, and whether the producer source was removed first.
function Get-ParityStage($Outcome) {
    if ($Outcome.PSObject.Properties.Name -cnotcontains 'execution' -or -not $Outcome.execution) { return [pscustomobject]@{ stage = $null; sourceUnavailable = $false } }
    $unavailable = $Outcome.execution.PSObject.Properties.Name -ccontains 'sourceUnavailable' -and $Outcome.execution.sourceUnavailable -eq $true
    return [pscustomobject]@{ stage = $Outcome.execution.stage; sourceUnavailable = $unavailable }
}

# Pairs the two sides of every subset case into one of three categories (spec T5.1 Agreement):
# - agree: neither side is a fault or a run timeout, the source-free side reached its consumer
#   with the producer source removed, and both sides have the same verdict signature, the same
#   ordered diagnostic IDs, the same stdout (accepted) and the same positions and path-stripped
#   messages;
# - notCompared (library rejected): both sides rejected the library alike, so the source-free
#   side stopped at its producer stage and admitted no consumer from a `.bki`; counted, never
#   an agreement;
# - a divergence: anything else, including a missing side, a fault, a run timeout and a
#   source-free side that stopped before its consumer for any other reason.
# `direction` names an acceptance on one side only (source-free-accepts is an
# accepted-unsound candidate).
function Compare-ParitySides($Records) {
    $groups = [ordered]@{}
    foreach ($record in $Records) {
        if ($record.id -cnotmatch '\A(?<base>.+)@(?<side>source|source-free)\z') { throw "the parity record $($record.id) names no side" }
        if (-not $groups.Contains($Matches.base)) { $groups[$Matches.base] = @{} }
        $groups[$Matches.base][$Matches.side] = $record
    }
    return @(foreach ($base in $groups.Keys) {
            $source = $groups[$base]['source']
            $free = $groups[$base]['source-free']
            $row = [ordered]@{ id = $base; family = $null; agree = $false; notCompared = $false; reason = $null; direction = $null; source = $null; sourceFree = $null }
            foreach ($pair in @(@('source', $source), @('sourceFree', $free))) {
                if ($pair[1]) {
                    $stage = Get-ParityStage $pair[1].outcome
                    $row[$pair[0]] = [ordered]@{ signature = (Get-VerdictSignature $pair[1].outcome); ids = @(Get-ParityIds $pair[1].outcome); class = $pair[1].class; failure = $pair[1].outcome.failure; stage = $stage.stage; sourceUnavailable = $stage.sourceUnavailable }
                }
            }
            if (-not $source -or -not $free) { $row.reason = "missing the $(if (-not $source) { 'source' } else { 'source-free' }) side" }
            elseif ($ParityFaultClasses -ccontains $source.class -or $ParityFaultClasses -ccontains $free.class) { $row.reason = "fault: source $($source.class), source-free $($free.class)" }
            elseif ("$($source.outcome.runExit)" -ceq 'timeout' -or "$($free.outcome.runExit)" -ceq 'timeout') { $row.reason = "timeout: source run $($source.outcome.runExit), source-free run $($free.outcome.runExit)" }
            elseif ($row.source.signature -cne $row.sourceFree.signature) { $row.reason = "verdict: source $($row.source.signature), source-free $($row.sourceFree.signature)" }
            elseif (($row.source.ids -join ',') -cne ($row.sourceFree.ids -join ',')) { $row.reason = "diagnostic IDs: source [$($row.source.ids -join ', ')], source-free [$($row.sourceFree.ids -join ', ')]" }
            elseif ($source.outcome.kind -ceq 'accepted' -and "$($source.outcome.stdout)" -cne "$($free.outcome.stdout)") { $row.reason = 'stdout differs' }
            elseif ((@(Get-ParityPositions $source.outcome) -join "`n") -cne (@(Get-ParityPositions $free.outcome) -join "`n")) { $row.reason = "diagnostic positions or messages: source [$(@(Get-ParityPositions $source.outcome) -join '; ')], source-free [$(@(Get-ParityPositions $free.outcome) -join '; ')]" }
            elseif ($row.sourceFree.stage -ceq 'producer' -and $free.outcome.kind -ceq 'rejected') { $row.notCompared = $true; $row.reason = 'not compared (library rejected): the source-free side stopped at its producer stage' }
            elseif ($row.sourceFree.stage -cne 'consumer' -or -not $row.sourceFree.sourceUnavailable) { $row.reason = "the source-free side never reached its consumer with the producer source removed (stage $($row.sourceFree.stage))" }
            else { $row.agree = $true }
            if ($source -and $free) {
                if ($free.outcome.kind -ceq 'accepted' -and $source.outcome.kind -cne 'accepted') { $row.direction = 'source-free-accepts' }
                elseif ($source.outcome.kind -ceq 'accepted' -and $free.outcome.kind -cne 'accepted') { $row.direction = 'source-free-rejects' }
            }
            [pscustomobject]$row
        })
}

# Judges a planned parity run: rebuilds each entry's case from its file (refusing changed input),
# reads the engine's outcomes, pairs the sides and writes parity.json and parity.md. With
# $Stored (parity-rejudge) the outcomes are a preserved run's: their captured execution identity
# must still equal the current compiler, engine binary, drivers and inputs (only the runner may
# differ), the report goes to $ReportDirectory beside the run, and judgeRevision names the runner
# that judged them.
function Invoke-ParityJudge([string] $RunDirectory, [string] $ReportDirectory = $RunDirectory, [bool] $Stored = $false) {
    $planPath = Join-Path $RunDirectory 'plan.json'
    if (-not (Test-Path -LiteralPath $planPath -PathType Leaf)) { throw "$RunDirectory holds no plan.json" }
    $plan = Get-Content -LiteralPath $planPath -Raw | ConvertFrom-Json -Depth 10
    if ($plan.schemaVersion -cne $PlanSchema -or $plan.plan -cnotin @('parity', 'parity-sample')) { throw "$planPath is not a parity plan" }
    $enginePath = Join-Path $RunDirectory 'engine.json'
    if (-not (Test-Path -LiteralPath $enginePath -PathType Leaf)) { throw "$RunDirectory holds no engine.json: no engine built this plan" }
    $engine = Get-Content -LiteralPath $enginePath -Raw | ConvertFrom-Json -Depth 4
    $script:ExecutionIdentity = Read-ExecutionIdentity $RunDirectory $Stored
    if ($engine.engine -cne $script:ExecutionIdentity.compiler.engine -or [IO.Path]::GetFullPath($engine.compiler) -cne [IO.Path]::GetFullPath($script:ExecutionIdentity.compiler.compiler)) { throw 'engine differs from captured execution identity' }
    if ($plan.runnerRevision -cne $script:ExecutionIdentity.runnerRevision) { throw 'plan differs from captured tool identity' }
    $script:GeneratedRoot = $plan.generatedRoot
    $cases = @(foreach ($entry in @($plan.cases)) {
            $case = New-MatrixCase $entry.kind $entry.path
            if ("$($case.id)@$($entry.side)" -cne $entry.id) { throw "the plan's case $($entry.id) now reads as $($case.id)" }
            if ($entry.inputSha256 -cne $case.inputSha256) { throw "the plan's input changed: $($entry.id)" }
            $header = $case.header.PSObject.Copy()
            $header.twinOf = $null
            $header.rewrite = $null
            [pscustomobject]@{ id = $entry.id; kind = $entry.kind; path = $entry.path; header = $header; inputSha256 = $case.inputSha256; family = $entry.family; baseId = $entry.baseId }
        })
    $records = @(Read-MatrixRecords $cases (Join-Path $RunDirectory 'cases'))
    $families = @{}
    foreach ($case in $cases) { $families[$case.baseId] = $case.family }
    $rows = @(Compare-ParitySides $records)
    foreach ($row in $rows) { $row.family = $families[$row.id] }
    $divergent = @($rows | Where-Object { -not $_.agree -and -not $_.notCompared })
    $notCompared = @($rows | Where-Object { $_.notCompared })
    $document = [ordered]@{
        schemaVersion = 'buk.borrow-parity-run.v1'; plan = $plan.plan; base = $plan.base; seed = $plan.seed; compiler = $script:ExecutionIdentity.compiler
        runnerRevision = $plan.runnerRevision; judgeRevision = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()
        rejudgedFrom = $(if ($Stored) { [IO.Path]::GetRelativePath($RepositoryRoot, $RunDirectory).Replace([char]92, [char]47) } else { $null }); subsetCases = $plan.subsetCases; plannedCases = $plan.plannedCases; families = $plan.families
        agreements = @($rows | Where-Object { $_.agree }).Count; notCompared = $notCompared.Count; divergences = $divergent.Count
        sourceFreeAccepts = @($rows | Where-Object { $_.direction -ceq 'source-free-accepts' }).Count
        rows = $rows
    }
    New-Item -ItemType Directory -Force -Path $ReportDirectory | Out-Null
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'parity.json'), ($document | ConvertTo-Json -Depth 12), $utf8)
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('# Source-free parity run')
    $lines.Add('')
    if ($Stored) { $lines.Add("Re-judged from the stored run ``$($document.rejudgedFrom)`` (runner ``$("$($plan.runnerRevision)".Substring(0, 16))``) by runner ``$($document.judgeRevision.Substring(0, 16))``.") }
    $lines.Add("Plan $($plan.plan), base ``$($plan.base)``, seed $($plan.seed); compiler ($($document.compiler.engine)) ``$("$($document.compiler.compilerSha256)".Substring(0, 16))``.")
    $lines.Add("Subset $($plan.subsetCases) case(s), planned $($plan.plannedCases); $(($plan.families.PSObject.Properties | ForEach-Object { "$($_.Name) $($_.Value.planned)/$($_.Value.subset)" }) -join ', ').")
    $lines.Add("Agreements $($document.agreements), not compared (library rejected) $($notCompared.Count), divergences $($divergent.Count) (source-free accepts what source does not: $($document.sourceFreeAccepts)).")
    if ($divergent.Count) {
        $lines.Add('')
        $lines.Add('## Divergences')
        $lines.Add('')
        foreach ($row in $divergent) { $lines.Add("- ``$($row.id)`` ($($row.family))$(if ($row.direction) { " **$($row.direction)**" }): $($row.reason)") }
    }
    if ($notCompared.Count) {
        $lines.Add('')
        $lines.Add('## Not compared (library rejected)')
        $lines.Add('')
        foreach ($row in $notCompared) { $lines.Add("- ``$($row.id)`` ($($row.family)): [$($row.source.ids -join ', ')]") }
    }
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'parity.md'), ($lines -join "`n") + "`n", $utf8)
    return [pscustomobject]@{ rows = $rows; notCompared = $notCompared.Count; divergences = $divergent.Count; sourceFreeAccepts = $document.sourceFreeAccepts; report = (Join-Path $ReportDirectory 'parity.md') }
}

function Write-ParityVerdict($Judged) {
    Write-Host "borrow-matrix parity: $(@($Judged.rows).Count) case(s), $($Judged.notCompared) not compared (library rejected), $($Judged.divergences) divergence(s), $($Judged.sourceFreeAccepts) source-free acceptance(s) of a source rejection"
    Write-Host "report: $($Judged.report)"
    if ($Judged.divergences) { Write-Host "FAIL borrow-matrix parity: divergence $($Judged.divergences)"; exit 1 }
    Write-Host 'PASS borrow-matrix parity'
}

function Get-ParityPaths { return @($Path | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }

# parity: the full oracle on demand (or -Sample, or -Path); the in-process engine builds both sides.
function Invoke-ParityAction {
    $runDirectory = Get-RunDirectory
    $plan = Write-ParityPlan $runDirectory ([bool] $Sample) (Get-ParityPaths)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Invoke-PlannedEngine $runDirectory
    Write-Host "borrow-matrix parity: built $(@($plan.cases).Count) side(s) in $([Math]::Round($timer.Elapsed.TotalMinutes, 1)) min"
    Write-ParityVerdict (Invoke-ParityJudge $runDirectory)
}

function Invoke-ParityPlanAction {
    if (-not $Output) { throw 'parity-plan needs -Output <new run directory>' }
    $null = Write-ParityPlan (Get-RunDirectory) ([bool] $Sample) (Get-ParityPaths)
}

function Invoke-ParityClassifyAction {
    if (-not $Output) { throw 'parity-classify needs -Output <run directory>' }
    Write-ParityVerdict (Invoke-ParityJudge (Get-RunDirectory))
}

# parity-rejudge: judges a preserved run's stored outcomes with this runner's judge, without
# rebuilding (the full run takes over an hour); the report goes to a new -Output directory.
function Invoke-ParityRejudgeAction {
    if (-not $Baseline -or -not $Output) { throw 'parity-rejudge needs -Baseline <stored parity run> and -Output <new report directory>' }
    $report = Get-RunDirectory
    if (Test-Path -LiteralPath $report) { throw "parity-rejudge writes a new report directory, and $report exists" }
    Write-ParityVerdict (Invoke-ParityJudge ([IO.Path]::GetFullPath($Baseline, $RepositoryRoot)) $report $true)
}

# ---- Snapshots ----

function ConvertTo-SnapshotCase($Record) {
    $outcome = $Record.outcome
    return [ordered]@{
        id = $Record.id
        inputSha256 = $Record.inputSha256
        mode = $(if ($Record.kind -ceq 'published-artifact') { 'published-artifact' } else { 'source-path' })
        stage = $(if ($outcome.PSObject.Properties.Name -contains 'execution' -and $outcome.execution) { $outcome.execution.stage } else { 'package' })
        execution = $(if ($outcome.PSObject.Properties.Name -contains 'execution') { $outcome.execution } else { $null })
        outcome = $outcome.kind
        runExit = $outcome.runExit
        failure = $outcome.failure
        diagnostics = @($outcome.diagnostics)
        explain = $outcome.explain
        class = $Record.class
        knownFailure = $Record.knownFailure
        expected = $Record.expected
        expectedStage = $Record.expectedStage
        twinOf = $Record.twinOf
        rewrite = $Record.rewrite
    }
}

function Write-VerdictSnapshot($Records, [string] $RunDirectory, $Identity, $Sources) {
    $cases = @($Records | ForEach-Object { ConvertTo-SnapshotCase $_ })
    $snapshot = [ordered]@{ schemaVersion = 'buk.borrow-verdict-snapshot.v2'; sources = $Sources; cases = $cases }
    foreach ($name in @('compiler', 'engineBinary', 'libraryInputSha256', 'driverSources', 'runnerRevision', 'generatorRevision')) { $snapshot[$name] = $script:ExecutionIdentity.$name }
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'snapshot.json'), ($snapshot | ConvertTo-Json -Depth 24), $utf8)
    $scope = [ordered]@{ schemaVersion = 'buk.borrow-inputs.v1'; cases = @($cases | ForEach-Object { [ordered]@{ id = $_.id; inputSha256 = $_.inputSha256; mode = $_.mode } }) }
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'inputs.json'), ($scope | ConvertTo-Json -Depth 6), $utf8)
}

function Invoke-SnapshotAction {
    $identity = Resolve-Engine
    $runDirectory = Get-RunDirectory
    New-Item -ItemType Directory -Force -Path $runDirectory | Out-Null
    $selected = Get-RunCases $runDirectory
    Write-Host "borrow-matrix snapshot: $($selected.cases.Count) case(s), $Jobs worker(s) ($($identity.engine)), run directory $runDirectory"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $records = Invoke-MatrixRun $selected.cases $runDirectory -Explain
    Write-Host "borrow-matrix snapshot: built in $([Math]::Round($timer.Elapsed.TotalMinutes, 1)) min"
    Write-VerdictSnapshot $records $runDirectory $identity $selected.sources
    $path = Join-Path $runDirectory 'snapshot.json'
    Write-Host "snapshot: $path"
}

# Identity fields are compared separately. Only observable compiler evidence
# enters this hash, so runner/schema changes cannot appear as language changes.
function Get-VerdictEvidenceHash($Case) {
    $record = [ordered]@{}
    foreach ($name in @('outcome', 'runExit', 'failure', 'diagnostics', 'explain', 'stage', 'class', 'knownFailure')) { $record[$name] = $Case.$name }
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($record | ConvertTo-Json -Depth 24 -Compress)))).ToLowerInvariant()
}

function Get-ArtifactEvidenceProblem($Execution) {
    if (-not $Execution) { return 'missing artifact execution identity' }
    if ($Execution.mode -cne 'published-artifact' -or $Execution.stage -cnotin @('producer', 'consumer') -or $Execution.producerInputSha256 -cnotmatch '\A[0-9a-f]{64}\z' -or $Execution.consumerInputSha256 -cnotmatch '\A[0-9a-f]{64}\z') { return 'invalid artifact execution identity' }
    if ($Execution.stage -ceq 'consumer') {
        if (-not $Execution.sourceUnavailable -or -not $Execution.consumerImportReached -or -not @($Execution.artifacts).Count -or -not $Execution.producerCodegenIdentity) { return 'missing isolated artifact import evidence' }
        foreach ($artifact in @($Execution.artifacts)) { if (-not $artifact.package -or $artifact.sha256 -cnotmatch '\A[0-9a-f]{64}\z') { return 'invalid artifact bytes identity' } }
    }
    return $null
}

function Read-ComparisonSnapshot([string] $File) {
    if (-not $File -or -not (Test-Path -LiteralPath $File -PathType Leaf)) { throw "missing snapshot: '$File'" }
    $snapshot = Get-Content -LiteralPath $File -Raw | ConvertFrom-Json -Depth 24
    if ($snapshot.schemaVersion -cne 'buk.borrow-verdict-snapshot.v2') { throw "$File is not a buk.borrow-verdict-snapshot.v2 snapshot with exact input evidence" }
    if ($snapshot.compiler.compilerSha256 -cnotmatch '\A[0-9a-f]{64}\z' -or $snapshot.compiler.engine -cnotin @('in-process', 'bukc', 'selftest') -or -not $snapshot.compiler.compiler -or $snapshot.compiler.commit -cnotmatch '\A[0-9a-f]{40}\z' -or $snapshot.compiler.sourceChanges -isnot [bool]) { throw "$File has incomplete compiler identity" }
    foreach ($name in @('runnerRevision', 'generatorRevision', 'libraryInputSha256')) { if ($snapshot.$name -cnotmatch '\A[0-9a-f]{64}\z') { throw "$File has incomplete $name" } }
    if (-not $snapshot.engineBinary.path -or $snapshot.engineBinary.sha256 -cnotmatch '\A[0-9a-f]{64}\z') { throw "$File has incomplete engine binary identity" }
    foreach ($name in @('tests/Buk.Tests/BorrowMatrixArtifact.fs', 'tests/Buk.Tests/BorrowMatrixToolTests.fs')) { if ($snapshot.driverSources.$name -cnotmatch '\A[0-9a-f]{64}\z') { throw "$File has incomplete driver identity: $name" } }
    $lines = @($snapshot.compiler.assemblies)
    if (@($lines | Where-Object { $_ -cnotmatch '\A(?:Buk\.[A-Za-z.]+|bukc-host)\.dll [0-9a-f]{64}\z' }).Count -or @($lines | Select-Object -Unique).Count -ne $lines.Count) { throw "$File has invalid compiler assemblies" }
    $required = @(Get-CompilerAssemblyNames)
    if ((@($lines | ForEach-Object { ($_ -split ' ')[0] }) -join ',') -cne ($required -join ',')) { throw "$File has an incomplete compiler assembly set" }
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($lines -join "`n") + "`n"))).ToLowerInvariant()
    if ($digest -cne $snapshot.compiler.compilerSha256) { throw "$File compiler digest does not match its assemblies" }
    $cases = @{}
    foreach ($case in @($snapshot.cases)) {
        if (-not $case.id -or $cases.ContainsKey($case.id)) { throw "$File contains an empty or duplicate case ID '$($case.id)'" }
        foreach ($name in @('inputSha256', 'mode', 'stage', 'execution', 'outcome', 'runExit', 'failure', 'diagnostics', 'explain', 'class', 'knownFailure', 'expected', 'expectedStage', 'twinOf', 'rewrite')) {
            if ($case.PSObject.Properties.Name -cnotcontains $name) { throw "$File case $($case.id) lacks '$name'" }
        }
        if ($case.inputSha256 -cnotmatch '\A[0-9a-f]{64}\z' -or $case.mode -cnotin @('source-path', 'published-artifact') -or $case.stage -cnotin @('package', 'producer', 'consumer') -or $OutcomeKinds -cnotcontains $case.outcome -or $ClassNames -cnotcontains $case.class) { throw "$File case $($case.id) has invalid input or outcome evidence" }
        if ($case.outcome -ceq 'accepted' -and "$($case.runExit)" -cnotmatch '\A(-?[0-9]+|timeout)\z') { throw "$File case $($case.id) has no accepted runtime result" }
        if ($case.mode -ceq 'published-artifact') {
            $problem = Get-ArtifactEvidenceProblem $case.execution
            if ($problem -or $case.execution.stage -cne $case.stage) { throw "$File case $($case.id): $problem (stage $($case.stage))" }
        }
        $cases[$case.id] = $case
    }
    if (-not $cases.Count) { throw "$File lists no cases" }
    $judged = @(foreach ($case in $cases.Values) {
        $outcome = [pscustomobject]@{ kind = $case.outcome; runExit = $case.runExit; diagnostics = $case.diagnostics; failure = $case.failure; execution = $(if ($case.mode -ceq 'published-artifact') { [pscustomobject]@{ stage = $case.stage } } else { $null }) }
        $header = [pscustomobject]@{ verdict = $case.expected; knownFailure = $case.knownFailure; stage = $case.expectedStage }
        [pscustomobject]@{ id = $case.id; outcome = $outcome; twinOf = $case.twinOf; rewrite = $case.rewrite; twin = $null; class = (Get-CaseClass $header $outcome) }
    })
    Compare-MatrixTwins $judged
    foreach ($record in $judged) { if ($record.class -cne $cases[$record.id].class) { throw "$File case $($record.id) has a classification inconsistent with the canonical judge" } }
    return $cases
}

function Invoke-CompareAction {
    if (-not $Baseline -or -not $Output) { throw 'compare needs -Baseline <snapshot.json> -Output <snapshot.json>' }
    $beforePath = [IO.Path]::GetFullPath($Baseline, $RepositoryRoot)
    $afterPath = [IO.Path]::GetFullPath($Output, $RepositoryRoot)
    $left = Read-ComparisonSnapshot $beforePath
    $right = Read-ComparisonSnapshot $afterPath
    $problems = [Collections.Generic.List[string]]::new()
    $differences = [Collections.Generic.List[object]]::new()
    $approved = @{}
    $dispositionHash = $null
    if ($Dispositions) {
        $file = [IO.Path]::GetFullPath($Dispositions, $RepositoryRoot)
        $document = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -Depth 8
        if ($document.schemaVersion -cne 'buk.borrow-dispositions.v1') { throw 'invalid comparison dispositions' }
        foreach ($entry in @($document.cases)) {
            if (-not $entry.id -or $approved.ContainsKey($entry.id) -or -not $entry.reason -or -not $entry.owner -or $entry.beforeSha256 -cnotmatch '\A[0-9a-f]{64}\z' -or $entry.afterSha256 -cnotmatch '\A[0-9a-f]{64}\z') { throw 'incomplete or duplicate comparison disposition' }
            $approved[$entry.id] = $entry
        }
        $dispositionHash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $scopeHash = $null
    if ($Qualification) {
        if (-not $ScopeManifest) { throw 'qualification compare requires -ScopeManifest <inputs.json>' }
        $file = [IO.Path]::GetFullPath($ScopeManifest, $RepositoryRoot)
        $scope = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -Depth 8
        if ($scope.schemaVersion -cne 'buk.borrow-inputs.v1' -or -not @($scope.cases).Count) { throw 'invalid or empty qualification scope' }
        $scopeIds = @{}
        foreach ($entry in @($scope.cases)) {
            if (-not $entry.id -or $scopeIds.ContainsKey($entry.id)) { throw 'duplicate or empty qualification scope ID' }
            $scopeIds[$entry.id] = $true
            foreach ($view in @($left, $right)) {
                if (-not $view.ContainsKey($entry.id)) { $problems.Add("missing scoped case $($entry.id)") }
                elseif ($view[$entry.id].inputSha256 -cne $entry.inputSha256 -or $view[$entry.id].mode -cne $entry.mode) { $problems.Add("scope input/mode differs: $($entry.id)") }
            }
        }
        foreach ($id in @(@($left.Keys) + @($right.Keys) | Sort-Object -Unique -CaseSensitive)) { if (-not $scopeIds.ContainsKey($id)) { $problems.Add("case outside requested scope: $id") } }
        $scopeHash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $used = @{}
    foreach ($id in @(@($left.Keys) + @($right.Keys) | Sort-Object -Unique -CaseSensitive)) {
        if (-not $left.ContainsKey($id) -or -not $right.ContainsKey($id)) { $problems.Add("missing before/after case: $id (new cases need an exact-input baseline supplement)"); continue }
        $a, $b = $left[$id], $right[$id]
        if ($a.inputSha256 -cne $b.inputSha256 -or $a.mode -cne $b.mode) { $problems.Add("input/mode differs: $id"); continue }
        foreach ($name in @('expected', 'expectedStage', 'twinOf', 'rewrite')) {
            if (($a.$name | ConvertTo-Json -Depth 12 -Compress) -cne ($b.$name | ConvertTo-Json -Depth 12 -Compress)) { $problems.Add("oracle differs: $id ($name)") }
        }
        $beforeHash = Get-VerdictEvidenceHash $a
        $afterHash = Get-VerdictEvidenceHash $b
        $entry = $approved[$id]
        $reviewed = $null -ne $entry -and $entry.beforeSha256 -ceq $beforeHash -and $entry.afterSha256 -ceq $afterHash
        if ($entry) { $used[$id] = $true; if (-not $reviewed) { $problems.Add("stale disposition: $id") } }
        if ($beforeHash -cne $afterHash) {
            $differences.Add([ordered]@{ id = $id; before = $a; after = $b; beforeSha256 = $beforeHash; afterSha256 = $afterHash; reviewed = $reviewed; disposition = $entry })
            Write-Host "~ $id ($($a.outcome)/$($a.class) -> $($b.outcome)/$($b.class))"
            Write-Host "    before: $($a | ConvertTo-Json -Depth 24 -Compress)"
            Write-Host "    after:  $($b | ConvertTo-Json -Depth 24 -Compress)"
            if ($Qualification -and -not $reviewed) { $problems.Add("unreviewed changed verdict: $id") }
        }
        if ($Qualification -and $b.class -cnotin @('ok', 'unsupported', 'known-failure')) {
            # Only an unchanged historical internal outcome may be an explicit
            # residual owner. New errors and unmarked wrong code never clear.
            $historical = $b.class -ceq 'internal-error' -and $beforeHash -ceq $afterHash -and $reviewed
            if (-not $historical) { $problems.Add("qualification class $($b.class): $id") }
        }
    }
    foreach ($id in $approved.Keys) { if (-not $used.ContainsKey($id)) { $problems.Add("unused disposition: $id") } }
    $passed = -not $problems.Count -and ($Qualification -or -not $differences.Count)
    $report = [ordered]@{
        schemaVersion = 'buk.borrow-comparison.v1'; complete = ($problems.Count -eq 0); qualification = [bool] $Qualification; passed = $passed
        baselineSha256 = (Get-FileHash -LiteralPath $beforePath -Algorithm SHA256).Hash.ToLowerInvariant()
        candidateSha256 = (Get-FileHash -LiteralPath $afterPath -Algorithm SHA256).Hash.ToLowerInvariant()
        scopeSha256 = $scopeHash; dispositionsSha256 = $dispositionHash; cases = $right.Count; differences = @($differences); problems = @($problems)
    }
    $reportPath = Join-Path (Split-Path -Parent $afterPath) 'comparison.json'
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 28), $utf8)
    foreach ($problem in $problems) { Write-Host "FAIL $problem" }
    Write-Host "$(if ($passed) { 'PASS' } else { 'FAIL' }) compare: $($right.Count) cases, $($differences.Count) differences; report $reportPath"
    if (-not $passed) { exit 1 }
}


# ---- Self-test ----

# The plan's shard assignment (twin groups and cycles) and the default worker
# count, which DOTNET_PROCESSOR_COUNT must not lower.
function Test-ShardSelf([scriptblock] $Check) {
    $case = { param([string] $Id, [string] $TwinOf) [pscustomobject]@{ id = $Id; header = [pscustomobject]@{ twinOf = $TwinOf } } }
    $cases = @(
        (& $case 'g/a.buk' $null), (& $case 'g/b-twin.buk' 'b.buk'), (& $case 'g/b.buk' $null), (& $case 'g/c.buk' $null)
        (& $case 'g/b-twin-twin.buk' 'b-twin.buk'), (& $case 'g/d.buk' $null), (& $case 'g/lost.buk' 'absent.buk'))
    $entries = @($cases | ForEach-Object { [ordered]@{ id = $_.id } })
    Set-PlanShards $entries $cases 2
    $shards = ($entries | ForEach-Object { "$($_.id)=$($_.shard)" }) -join ','
    & $Check 'plan: twin groups take shards round-robin and a twin shares its base case''s shard' ($shards -ceq 'g/a.buk=0,g/b-twin.buk=1,g/b.buk=1,g/c.buk=0,g/b-twin-twin.buk=1,g/d.buk=1,g/lost.buk=0')
    Set-PlanShards $entries $cases 1
    & $Check 'plan: one shard holds every case' (@($entries | Where-Object { $_.shard -ne 0 }).Count -eq 0)
    $threw = $false
    try { Set-PlanShards $entries $cases 0 } catch { $threw = $true }
    & $Check 'plan: a plan needs a shard' $threw
    $cycle = @((& $case 'g/x.buk' 'y.buk'), (& $case 'g/y.buk' 'x.buk'), (& $case 'g/z.buk' $null))
    $threw = $false
    try { Set-PlanShards @($cycle | ForEach-Object { [ordered]@{ id = $_.id } }) $cycle 2 } catch { $threw = $_.Exception.Message.Contains('form a cycle') }
    & $Check 'plan: twins that form a cycle are refused' $threw
    $unused = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-matrix-shard-refusal-' + [guid]::NewGuid().ToString('N'))
    try {
        foreach ($action in 'run', 'plan', 'snapshot') {
            $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-NonInteractive', '-File', $PSCommandPath, $action, '-Shard', '1', '-Output', $unused) $RepositoryRoot @{} 60
            & $Check "$action refuses -Shard" ($child.exitCode -ne 0 -and $child.stderr.Contains('-Shard selects the shard that classify judges'))
        }
    }
    finally { if (Test-Path -LiteralPath $unused) { Remove-Item -LiteralPath $unused -Recurse -Force } }
    # DOTNET_PROCESSOR_COUNT changes what .NET reports, not the logical CPU count the default reads.
    $probe = "function Get-LogicalProcessorCount {${function:Get-LogicalProcessorCount}}; ""`$(Get-LogicalProcessorCount) `$([Environment]::ProcessorCount)"""
    $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-NonInteractive', '-Command', $probe) $RepositoryRoot @{ DOTNET_PROCESSOR_COUNT = '1' } 60
    $counts = @("$($child.stdout)".Trim() -split '\s+')
    $logical = Get-LogicalProcessorCount
    & $Check 'jobs: the logical CPU count ignores DOTNET_PROCESSOR_COUNT' ($child.exitCode -eq 0 -and $counts.Count -eq 2 -and [int] $counts[0] -eq $logical -and [int] $counts[1] -eq 1)
    & $Check 'jobs: the default is half the logical CPUs, at least 1 and at most 8' ((Get-DefaultJobs) -eq [Math]::Max(1, [Math]::Min(8, [int][Math]::Floor($logical / 2))))
    if ($IsWindows) { & $Check 'jobs: Windows reads NUMBER_OF_PROCESSORS' ($logical -eq [int] $env:NUMBER_OF_PROCESSORS) }
}

# classify on a synthetic planned run: outcomes of every class, a missing and a
# malformed outcome, the plan's failOn and its shards (classify -Shard). The run
# lives in the system temporary directory and is removed afterwards.
function Test-ClassifySelf([scriptblock] $Check) {
    $run = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-matrix-selftest-' + [guid]::NewGuid().ToString('N'))
    try {
        $programs = Join-Path $run 'programs'
        New-Item -ItemType Directory -Force -Path $programs | Out-Null
        $script:GeneratedRoot = $programs
        $specs = [ordered]@{
            'ok-accept' = @('accept 42', [ordered]@{ kind = 'accepted'; runExit = 42 })
            'ok-reject' = @('reject SEM202', [ordered]@{ kind = 'rejected'; diagnostics = @([ordered]@{ id = 'SEM202' }) })
            'false-rejection' = @('accept 42', [ordered]@{ kind = 'rejected'; diagnostics = @([ordered]@{ id = 'SEM202' }) })
            'wrong-code' = @('reject SEM202', [ordered]@{ kind = 'accepted'; runExit = 42 })
            'internal' = @('accept 42', [ordered]@{ kind = 'internal'; failure = 'bukc exit 5' })
            'missing' = @('accept 42', $null)
            'malformed' = @('accept 42', 'not json')
            'unknown-kind' = @('accept 42', [ordered]@{ kind = 'built' })
            'timed-out' = @('accept 42', [ordered]@{ kind = 'internal'; failure = "timed out after $CaseSeconds s: bukc build did not finish"; seconds = $CaseSeconds })
            'known' = @("accept 42`n// known-failure: false-rejection SEM202 conservative conflict", [ordered]@{ kind = 'rejected'; diagnostics = @([ordered]@{ id = 'SEM202' }) })
            'known-passes' = @("accept 42`n// known-failure: false-rejection SEM202 conservative conflict", [ordered]@{ kind = 'accepted'; runExit = 42 })
            'known-other-id' = @("accept 42`n// known-failure: false-rejection SEM202 conservative conflict", [ordered]@{ kind = 'rejected'; diagnostics = @([ordered]@{ id = 'SEM351' }); failure = 'SEM2020 is not the marked ID' })
            'wrong-diagnostic' = @('reject SEM202', [ordered]@{ kind = 'rejected'; diagnostics = @([ordered]@{ id = 'SEM351' }) })
            'unsupported' = @('unsupported a stated boundary', [ordered]@{ kind = 'rejected'; diagnostics = @([ordered]@{ id = 'SEM410' }) })
            'missing-twin' = @("accept 42`n// twin: absent.buk block", [ordered]@{ kind = 'accepted'; runExit = 42 })
            'no-verdict' = @('', [ordered]@{ kind = 'accepted'; runExit = 42 })
        }
        $entries = foreach ($name in $specs.Keys) {
            $file = Join-Path $programs "$name.buk"
            [IO.File]::WriteAllText($file, $(if ($name -ceq 'no-verdict') { 'module Main;' } else { "// expect-verdict: $($specs[$name][0])`nmodule Main;`n" }), $utf8)
            $case = New-MatrixCase 'file' $file
            $directory = Join-Path $run "cases/$(Get-SafeName $case.id)"
            New-Item -ItemType Directory -Force -Path $directory | Out-Null
            $outcome = $specs[$name][1]
            if ($outcome -is [string]) { [IO.File]::WriteAllText((Join-Path $directory 'outcome.json'), $outcome, $utf8) }
            elseif ($null -ne $outcome) {
                $full = [ordered]@{ kind = $null; bukcExit = $null; runExit = $null; diagnostics = @(); failure = $null; stdout = $null; explain = $null; seconds = 1.5 }
                foreach ($key in $outcome.Keys) { $full[$key] = $outcome[$key] }
                [IO.File]::WriteAllText((Join-Path $directory 'outcome.json'), ($full | ConvertTo-Json -Depth 4), $utf8)
            }
            [ordered]@{ id = $case.id; inputSha256 = $case.inputSha256; kind = 'file'; path = $file; directory = $directory; manifest = $null; deps = @(); shard = 0 }
        }
        $plan = [ordered]@{ schemaVersion = $PlanSchema; plan = 's3'; base = ('0' * 40); seed = 0; generatorRevision = (Get-FileHash (Join-Path $PSScriptRoot 'generate-borrow-matrix.ps1')).Hash.ToLowerInvariant(); runnerRevision = (Get-FileHash $PSCommandPath).Hash.ToLowerInvariant(); failOn = $PlanFailOn; generatedRoot = $programs; selections = @(); storeCases = 0; sources = @('selftest'); shards = 1; cases = @($entries) }
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $threw = $false
        try { Invoke-Classify $run | Out-Null } catch { $threw = $threw -or $_.Exception.Message -match 'engine\.json' }
        & $Check 'classify: a run without engine.json is refused' $threw
        $compiler = Join-Path $run 'compiler'
        New-Item -ItemType Directory -Force -Path $compiler | Out-Null
        foreach ($assembly in Get-CompilerAssemblyNames) { [IO.File]::WriteAllText((Join-Path $compiler $assembly), [IO.Path]::GetFileNameWithoutExtension($assembly), $utf8) }
        [IO.File]::WriteAllText((Join-Path $compiler 'engine.dll'), 'synthetic engine', $utf8)
        Save-ExecutionIdentity $run (Get-CompilerIdentity 'selftest' $compiler)
        [IO.File]::WriteAllText((Join-Path $run 'engine.json'), ([ordered]@{ engine = 'selftest'; compiler = $compiler } | ConvertTo-Json), $utf8)
        $result = Invoke-Classify $run
        $classes = @{}
        foreach ($record in (Get-Content -LiteralPath (Join-Path $run 'results.json') -Raw | ConvertFrom-Json -Depth 24).cases) { $classes[(Split-Path -Leaf $record.id)] = $record.class }
        & $Check 'classify: outcomes take their classes' ($classes['ok-accept.buk'] -ceq 'ok' -and $classes['ok-reject.buk'] -ceq 'ok' -and $classes['false-rejection.buk'] -ceq 'false-rejection' -and $classes['wrong-code.buk'] -ceq 'wrong-code' -and $classes['internal.buk'] -ceq 'internal-error')
        & $Check 'classify: a missing, malformed or unknown outcome is a tool error' ($classes['missing.buk'] -ceq 'tool-error' -and $classes['malformed.buk'] -ceq 'tool-error' -and $classes['unknown-kind.buk'] -ceq 'tool-error')
        & $Check 'classify: a known failure that still occurs is not ok but passes; one that passes or changes is stale' ($classes['known.buk'] -ceq 'known-failure' -and $classes['known-passes.buk'] -ceq 'stale-known-failure' -and $classes['known-other-id.buk'] -ceq 'stale-known-failure')
        & $Check 'classify: all unexpected classes fail while exact marks remain separate' (($result.failing -join ',') -ceq 'internal-error,wrong-code,tool-error,stale-known-failure,false-rejection,wrong-diagnostic,twin-mismatch,no-verdict')
        $report = Get-Content -LiteralPath (Join-Path $run 'report.md') -Raw
        & $Check 'classify: the report names a timed-out case with its limit' ($report -cmatch "(?m)^- \*\*internal-error\*\* ``generated/timed-out\.buk``: .*timed out after $CaseSeconds s")
        & $Check 'classify: the report names the slowest compile and the case limit' ($report.Contains("Slowest compile: $CaseSeconds s (``generated/timed-out.buk``); the case limit is $CaseSeconds s."))
        & $Check 'classify: the report names the plan' ((Get-Content -LiteralPath (Join-Path $run 'report.md') -Raw).Contains('plan s3, base 0000000000000000000000000000000000000000, seed 0'))
        # Shards: each shard classifies exactly its own cases into shard-<n>, and
        # the shards' records together are the whole run's.
        $plan.shards = 2
        for ($index = 0; $index -lt @($entries).Count; $index++) { $entries[$index].shard = $index % 2 }
        $plan.cases = @($entries)
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $whole = @((Get-Content -LiteralPath (Join-Path $run 'results.json') -Raw | ConvertFrom-Json -Depth 24).cases | ForEach-Object { "$($_.id)=$($_.class)" })
        $sharded = @(foreach ($shard in 0, 1) {
                $part = Invoke-Classify $run $shard
                & $Check "classify -Shard $shard`: only the shard's cases, reported in shard-$shard" ($part.cases -eq @($entries | Where-Object { $_.shard -eq $shard }).Count -and (Test-Path -LiteralPath (Join-Path $run "shard-$shard/report.md")))
                (Get-Content -LiteralPath (Join-Path $run "shard-$shard/results.json") -Raw | ConvertFrom-Json -Depth 24).cases | ForEach-Object { "$($_.id)=$($_.class)" }
            })
        & $Check 'classify -Shard: the shards classify every case once, as the whole run does' ((@($sharded | Sort-Object) -join ';') -ceq (@($whole | Sort-Object) -join ';'))
        $threw = $false
        try { Invoke-Classify $run 2 | Out-Null } catch { $threw = $_.Exception.Message.Contains('no shard 2') }
        & $Check 'classify -Shard: a shard outside the plan is refused' $threw
        $entries[0].shard = 2
        $plan.cases = @($entries)
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $threw = $false
        try { Invoke-Classify $run | Out-Null } catch { $threw = $_.Exception.Message.Contains('has no shard') }
        & $Check 'classify: a case without a shard of the plan is refused' $threw
        $entries[0].shard = 0
        $plan.shards = 3
        $plan.cases = @($entries)
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $threw = $false
        try { Invoke-Classify $run 2 | Out-Null } catch { $threw = $_.Exception.Message.Contains('lists no case in shard 2') }
        & $Check 'classify -Shard: an empty shard is refused' $threw
        $plan.Remove('shards')
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $threw = $false
        try { Invoke-Classify $run | Out-Null } catch { $threw = $_.Exception.Message.Contains('names no shard count') }
        & $Check 'classify: a plan without a shard count is refused' $threw
        $plan.shards = 1
        foreach ($entry in $entries) { $entry.shard = 0 }
        foreach ($entry in $entries) {
            $name = [IO.Path]::GetFileNameWithoutExtension($entry.path)
            $plan.cases = @($entry)
            [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
            $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-File', $PSCommandPath, 'classify', '-Output', $run) $RepositoryRoot @{} 30
            $passing = $name -cin @('ok-accept', 'ok-reject', 'known', 'unsupported')
            & $Check "classify command exit: $name" (($child.exitCode -eq 0) -eq $passing)
        }
        $plan.cases = @($entries)
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $changed = $entries[0].path
        $originalInput = [IO.File]::ReadAllText($changed)
        [IO.File]::AppendAllText($changed, '// altered input', $utf8)
        $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-File', $PSCommandPath, 'classify', '-Output', $run) $RepositoryRoot @{} 30
        & $Check 'classify command refuses changed input bytes' ($child.exitCode -ne 0)
        [IO.File]::WriteAllText($changed, $originalInput, $utf8)
        $identity = Get-CompilerIdentity 'selftest' $compiler
        [IO.File]::WriteAllText((Join-Path $compiler 'Buk.Mir.dll'), 'changed', $utf8)
        & $Check 'identity: a change in any compiler assembly changes the compiler identity' ($identity.compilerSha256 -cne (Get-CompilerIdentity 'selftest' $compiler).compilerSha256)
        $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-File', $PSCommandPath, 'classify', '-WriteSnapshot', '-Output', $run) $RepositoryRoot @{} 30
        & $Check 'classify command refuses a replaced execution compiler' ($child.exitCode -ne 0 -and $child.stderr.Contains('compiler identity changed'))
        [IO.File]::WriteAllText((Join-Path $compiler 'Buk.Mir.dll'), 'Buk.Mir', $utf8)
        [IO.File]::WriteAllText((Join-Path $compiler 'engine.dll'), 'changed engine', $utf8)
        $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-File', $PSCommandPath, 'classify', '-WriteSnapshot', '-Output', $run) $RepositoryRoot @{} 30
        & $Check 'classify command refuses a replaced execution engine' ($child.exitCode -ne 0 -and $child.stderr.Contains('engineBinary'))
        [IO.File]::WriteAllText((Join-Path $compiler 'engine.dll'), 'synthetic engine', $utf8)
        $plan.runnerRevision = '0' * 64
        [IO.File]::WriteAllText((Join-Path $run 'plan.json'), ($plan | ConvertTo-Json -Depth 8), $utf8)
        $child = Invoke-Child (Get-Process -Id $PID).Path @('-NoProfile', '-File', $PSCommandPath, 'classify', '-Output', $run) $RepositoryRoot @{} 30
        & $Check 'classify command refuses a different plan judge' ($child.exitCode -ne 0 -and $child.stderr.Contains('plan differs'))
    }
    finally {
        $script:GeneratedRoot = $null
        if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force }
    }
}

# Real command exits over compiler-free evidence fixtures. There is no second
# verdict classifier here: records are formed and validated by the same judge.
function Test-ComparisonSelf([scriptblock] $Check) {
    $run = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-compare-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $run | Out-Null
    try {
        $assemblies = @(Get-CompilerAssemblyNames | ForEach-Object { $_ + ' ' + ('a' * 64) })
        $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($assemblies -join "`n") + "`n"))).ToLowerInvariant()
        $compiler = [ordered]@{ engine = 'selftest'; compiler = 'synthetic'; commit = ('0' * 40); sourceChanges = $false; compilerSha256 = $digest; assemblies = $assemblies }
        $base = Join-Path $run 'before.json'
        $after = Join-Path $run 'after.json'
        $scopeFile = Join-Path $run 'inputs.json'
        $dispositionFile = Join-Path $run 'dispositions.json'
        $header = Read-CaseHeader "// expect-verdict: reject SEM202 or accept 42`nmodule Main;"
        $case = [ordered]@{ id = 'fixture'; inputSha256 = ('b' * 64); mode = 'source-path'; stage = 'package'; execution = $null; outcome = 'accepted'; runExit = 42; failure = $null; diagnostics = @(); explain = $null; class = 'ok'; knownFailure = $null; expected = $header.verdict; expectedStage = $null; twinOf = $null; rewrite = $null }
        $snapshot = [ordered]@{ schemaVersion = 'buk.borrow-verdict-snapshot.v2'; compiler = $compiler; runnerRevision = ('c' * 64); generatorRevision = ('c' * 64); libraryInputSha256 = ('c' * 64); engineBinary = @{ path = 'synthetic'; sha256 = ('c' * 64) }; driverSources = @{ 'tests/Buk.Tests/BorrowMatrixArtifact.fs' = ('c' * 64); 'tests/Buk.Tests/BorrowMatrixToolTests.fs' = ('c' * 64) }; cases = @($case) }
        $write = { param($file, $value) [IO.File]::WriteAllText($file, ($value | ConvertTo-Json -Depth 24), $utf8) }
        $reset = {
            $snapshot.cases = @($case)
            & $write $base $snapshot
            & $write $after $snapshot
            & $write $scopeFile ([ordered]@{ schemaVersion = 'buk.borrow-inputs.v1'; cases = @([ordered]@{ id = $case.id; inputSha256 = $case.inputSha256; mode = $case.mode }) })
        }
        $command = {
            param([string] $Name, [bool] $Pass, [string[]] $Extra = @())
            $child = Invoke-Child (Get-Process -Id $PID).Path (@('-NoProfile', '-File', $PSCommandPath, 'compare', '-Qualification', '-Baseline', $base, '-Output', $after, '-ScopeManifest', $scopeFile) + $Extra) $RepositoryRoot @{} 30
            & $Check "qualification command exit: $Name" (($child.exitCode -eq 0) -eq $Pass)
            if ($Pass) {
                $report = Get-Content (Join-Path $run 'comparison.json') -Raw | ConvertFrom-Json -Depth 24
                & $Check "qualification comparison evidence: $Name" ($report.complete -and $report.passed -and $report.cases -eq 1)
            }
        }
        & $reset; & $command 'unchanged evidence' $true
        Remove-Item -LiteralPath $base; & $command 'missing baseline' $false
        & $reset; Remove-Item -LiteralPath $after; & $command 'missing candidate/comparison' $false
        & $reset; Remove-Item -LiteralPath $scopeFile; & $command 'missing required scope' $false
        & $reset; $snapshot.cases = @(); & $write $after $snapshot; & $command 'missing case ID' $false
        & $reset; $snapshot.cases = @($case, $case); & $write $after $snapshot; & $command 'duplicate case ID' $false
        & $reset; $copy = $case | ConvertTo-Json -Depth 12 | ConvertFrom-Json; $copy.inputSha256 = ('d' * 64); $snapshot.cases = @($copy); & $write $after $snapshot; & $command 'changed input' $false
        & $reset; $copy.inputSha256 = $case.inputSha256; $copy.mode = 'published-artifact'; $copy.stage = 'consumer'; $snapshot.cases = @($copy); & $write $after $snapshot; & $command 'mode/absent isolation proof' $false
        & $reset; $snapshot.compiler.compilerSha256 = ('e' * 64); & $write $after $snapshot; & $command 'invalid compiler identity' $false; $snapshot.compiler.compilerSha256 = $digest
        & $reset; $compiler.assemblies = @($assemblies | Select-Object -Skip 1); $compiler.compilerSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes(($compiler.assemblies -join "`n") + "`n"))).ToLowerInvariant(); & $write $after $snapshot; & $command 'missing compiler assembly with recomputed digest' $false; $compiler.assemblies = $assemblies; $compiler.compilerSha256 = $digest
        & $reset; $snapshot.driverSources.Remove('tests/Buk.Tests/BorrowMatrixArtifact.fs'); & $write $after $snapshot; & $command 'missing driver identity' $false; $snapshot.driverSources['tests/Buk.Tests/BorrowMatrixArtifact.fs'] = 'c' * 64
        foreach ($fault in @('wrong-code', 'internal-error', 'tool-error', 'stale-known-failure', 'false-rejection', 'wrong-diagnostic', 'no-verdict', 'twin-mismatch')) {
            & $reset
            $copy = $case | ConvertTo-Json -Depth 12 | ConvertFrom-Json
            switch ($fault) {
                'wrong-code' { $copy.runExit = 7 }
                'internal-error' { $copy.outcome = 'internal'; $copy.failure = 'MIR900 omitted fact' }
                'tool-error' { $copy.outcome = 'tool-error'; $copy.failure = 'tool failed' }
                'stale-known-failure' { $copy.knownFailure = [pscustomobject]@{ class = 'wrong-code'; id = '<none>'; reason = 'historical' } }
                'false-rejection' { $copy.expected = (ConvertFrom-Verdict 'accept 42'); $copy.outcome = 'rejected'; $copy.diagnostics = @([pscustomobject]@{ id = 'SEM202' }) }
                'wrong-diagnostic' { $copy.outcome = 'rejected'; $copy.diagnostics = @([pscustomobject]@{ id = 'SEM351' }) }
                'no-verdict' { $copy.expected = $null }
                'twin-mismatch' { $copy.twinOf = 'missing'; $copy.rewrite = 'block' }
            }
            $outcome = [pscustomobject]@{ kind = $copy.outcome; runExit = $copy.runExit; failure = $copy.failure; diagnostics = $copy.diagnostics }
            $copy.class = Get-CaseClass ([pscustomobject]@{ verdict = $copy.expected; knownFailure = $copy.knownFailure; stage = $null }) $outcome
            if ($fault -ceq 'twin-mismatch') { $copy.class = 'twin-mismatch' }
            $snapshot.cases = @($copy); & $write $after $snapshot
            & $command $fault $false
        }
        & $reset
        $copy = $case | ConvertTo-Json -Depth 12 | ConvertFrom-Json
        $copy.outcome = 'rejected'; $copy.runExit = $null; $copy.diagnostics = @([pscustomobject]@{ id = 'SEM202' })
        $snapshot.cases = @($copy); & $write $after $snapshot
        & $command 'unreviewed changed verdict' $false
        & $write $dispositionFile ([ordered]@{ schemaVersion = 'buk.borrow-dispositions.v1'; cases = @([ordered]@{ id = $case.id; beforeSha256 = (Get-VerdictEvidenceHash $case); afterSha256 = (Get-VerdictEvidenceHash $copy); reason = 'exact changed precision verdict reviewed'; owner = 'fixture review' }) })
        & $command 'exact reviewed change' $true @('-Dispositions', $dispositionFile)
        & $reset; & $command 'stale disposition' $false @('-Dispositions', $dispositionFile)
    }
    finally { Remove-Item -LiteralPath $run -Recurse -Force }
}

# The case limit on the command line: a worker runs two cases with a fake
# compiler that never exits and whose own child holds the output pipes. The
# first compile is killed with its process tree after the limit and is an
# internal error that says so; the worker then builds no further case. Were a
# descendant left alive, reading the pipes would wait for it, so a prompt
# return shows the whole tree is gone.
function Test-CaseLimitSelf([scriptblock] $Check) {
    $run = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-matrix-limit-' + [guid]::NewGuid().ToString('N'))
    $saved = @{ CaseSeconds = $script:CaseSeconds; StopAfterTimeouts = $script:StopAfterTimeouts; Bukc = $script:Bukc; Chunk = $script:Chunk }
    try {
        New-Item -ItemType Directory -Force -Path $run | Out-Null
        if ($IsWindows) {
            $script:Bukc = Join-Path $run 'bukc.cmd'
            [IO.File]::WriteAllText($script:Bukc, "@`"$(Join-Path ([Environment]::SystemDirectory) 'ping.exe')`" -n 300 127.0.0.1 >nul`r`n", $utf8)
        }
        else {
            $script:Bukc = Join-Path $run 'bukc'
            [IO.File]::WriteAllText($script:Bukc, "#!/bin/sh`nsleep 300`n", $utf8)
            [IO.File]::SetUnixFileMode($script:Bukc, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute')
        }
        $cases = @(foreach ($name in @('slow-1', 'slow-2')) {
                $file = Join-Path $run "$name.buk"
                [IO.File]::WriteAllText($file, "// expect-verdict: accept 42`nmodule Main;`n", $utf8)
                [ordered]@{ path = $file; kind = 'file'; directory = (Join-Path $run "cases/$name") }
            })
        $script:Chunk = Join-Path $run 'chunk.json'
        [IO.File]::WriteAllText($script:Chunk, ([ordered]@{ bukc = $script:Bukc; explain = $false; caseSeconds = 2; stopAfterTimeouts = 1; cache = (Join-Path $run 'cache'); cases = $cases } | ConvertTo-Json -Depth 4), $utf8)
        $timer = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Worker
        $elapsed = $timer.Elapsed.TotalSeconds
        $first = Read-CaseOutcome (Join-Path $cases[0].directory 'outcome.json')
        $second = Read-CaseOutcome (Join-Path $cases[1].directory 'outcome.json')
        & $Check 'limit: a compile over the case limit returns promptly' ($elapsed -lt 30)
        & $Check 'limit: a compile over the case limit is an internal error that says so' ($first.kind -ceq 'internal' -and $first.failure -ceq 'timed out after 2 s: bukc build did not finish' -and (Get-MatrixClass (ConvertFrom-Verdict 'accept 42') $first) -ceq 'internal-error')
        & $Check 'limit: the timed-out case records its compile seconds' ($first.seconds -ge 2 -and $first.seconds -lt 30)
        & $Check 'limit: a worker builds no case after its timed-out compiles' ($second.kind -ceq 'tool-error' -and $second.failure -ceq 'not built: the engine stopped after 1 compile(s) timed out')
    }
    finally {
        $script:CaseSeconds = $saved.CaseSeconds
        $script:StopAfterTimeouts = $saved.StopAfterTimeouts
        $script:Bukc = $saved.Bukc
        $script:Chunk = $saved.Chunk
        if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force }
    }
}

# The worker's judgement of a failed build, with fake compilers that print one
# diagnostics document and exit 1: a diagnostic of the compiler's own failure
# categories, or a failed build that lists no diagnostic, is an internal error;
# a semantic diagnostic is a rejection.
function Test-CompilerFaultSelf([scriptblock] $Check) {
    $run = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-matrix-fault-' + [guid]::NewGuid().ToString('N'))
    $saved = $script:Bukc
    try {
        New-Item -ItemType Directory -Force -Path $run | Out-Null
        $file = Join-Path $run 'case.buk'
        [IO.File]::WriteAllText($file, "// expect-verdict: reject SEM202`nmodule Main;`n", $utf8)
        $case = New-MatrixCase 'file' $file
        $diagnostic = { param([string] $Id, [string] $Category) "{`"id`":`"$Id`",`"category`":`"$Category`",`"path`":null,`"message`":`"m`",`"related`":[],`"notes`":[]}" }
        $documents = [ordered]@{
            'no-diagnostic' = ''
            'invariant' = (& $diagnostic 'SEM202' 'Semantic') + ',' + (& $diagnostic 'MIR900' 'Invariant')
            'infrastructure' = (& $diagnostic 'PRJ900' 'Infrastructure')
            'semantic' = (& $diagnostic 'SEM202' 'Semantic')
        }
        $kinds = @{}
        foreach ($name in $documents.Keys) {
            $documentPath = Join-Path $run "$name.json"
            [IO.File]::WriteAllText($documentPath, "{`"schemaVersion`":`"buk.cli-diagnostics.v1`",`"failure`":`"diagnostics`",`"diagnostics`":[$($documents[$name])]}", $utf8)
            if ($IsWindows) {
                $script:Bukc = Join-Path $run "$name.cmd"
                [IO.File]::WriteAllText($script:Bukc, "@type `"$documentPath`" 1>&2`r`n@exit /b 1`r`n", $utf8)
            }
            else {
                $script:Bukc = Join-Path $run $name
                [IO.File]::WriteAllText($script:Bukc, "#!/bin/sh`ncat '$documentPath' >&2`nexit 1`n", $utf8)
                [IO.File]::SetUnixFileMode($script:Bukc, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute')
            }
            $kinds[$name] = Invoke-MatrixCase $case (Join-Path $run "cases/$name") $null
        }
        & $Check 'judge: a failed build without a diagnostic is an internal error' ($kinds['no-diagnostic'].kind -ceq 'internal' -and $kinds['no-diagnostic'].failure -ceq 'bukc exit 1: diagnostics: ')
        & $Check 'judge: a diagnostic of category Invariant or Infrastructure is an internal error' ($kinds['invariant'].kind -ceq 'internal' -and $kinds['invariant'].failure -ceq 'bukc exit 1: SEM202 m' -and $kinds['infrastructure'].kind -ceq 'internal')
        & $Check 'judge: a semantic diagnostic is a rejection' ($kinds['semantic'].kind -ceq 'rejected' -and $kinds['semantic'].diagnostics[0].id -ceq 'SEM202')
    }
    finally {
        $script:Bukc = $saved
        if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force }
    }
}

# The guard that refuses an in-process run whose test was skipped or never started.
function Test-EngineGuardSelf([scriptblock] $Check) {
    $run = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-matrix-guard-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $run | Out-Null
        $refused = { param([DateTime] $Started) try { Assert-EngineRan $run $Started 'engine.log'; $false } catch { $_.Exception.Message -ceq 'the in-process engine did not run; see engine.log' } }
        & $Check 'guard: a run without engine.json is refused' (& $refused ([DateTime]::UtcNow))
        $engine = Join-Path $run 'engine.json'
        [IO.File]::WriteAllText($engine, '{}', $utf8)
        [IO.File]::SetLastWriteTimeUtc($engine, [DateTime]::UtcNow.AddMinutes(-5))
        & $Check 'guard: an engine.json older than the run is refused' (& $refused ([DateTime]::UtcNow.AddMinutes(-1)))
        & $Check 'guard: an engine.json the run wrote is accepted' (-not (& $refused ([DateTime]::UtcNow.AddMinutes(-10))))
    }
    finally { if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force } }
}

# BP-R26: case directory names are capped, deterministic and unique over the current matrix store
# (every case file and package directory id under tests/borrow-matrix) plus constructed ids that
# share a long prefix; and the runner's process launches (<case>/out/probe.exe and the working
# directory <case>/pkg) stay under MAX_PATH for a 120-character checkout root under the longest
# known artifact run directories (the sample shard runs and the engine tests' in-process cases).
# The parity judge on synthetic records (BORROW-QUALIFY-001 T5.1): agreement needs both sides,
# no fault, no run timeout, a source-free side that reached its consumer with the source
# removed, an equal verdict signature, equal ordered diagnostic IDs, equal stdout and equal
# positions and path-stripped messages; a library rejected alike is counted as not compared.
# The sampled form keeps every stored pair, draws deterministically and refuses a sample above
# its ceiling.
function Test-ParitySelf([scriptblock] $Check) {
    $side = { param([string] $Id, [string] $Kind, $Exit, [string[]] $Ids, [string] $Class = 'ok', [string] $Stage = 'consumer', [string] $Stdout = '42', [int] $Line = 3)
        $execution = if ($Id -cmatch '@source-free\z') { [pscustomobject]@{ mode = 'published-artifact'; stage = $Stage; sourceUnavailable = ($Stage -ceq 'consumer') } } else { $null }
        $diagnostics = @($Ids | ForEach-Object { [pscustomobject]@{ id = $_; position = [pscustomobject]@{ path = $(if ($execution) { 'consumer/main.buk' } else { 'pkg/src/main.buk' }); line = $Line; column = 5 }; message = "'b' is changed here (module Main, $(if ($execution) { 'main.buk' } else { 'src/main.buk' }))" } })
        [pscustomobject]@{ id = $Id; class = $Class; outcome = [pscustomobject]@{ kind = $Kind; runExit = $Exit; failure = $null; stdout = $(if ($Kind -ceq 'accepted') { $Stdout } else { $null }); diagnostics = $diagnostics; execution = $execution } } }
    $judge = { param($Records) @(Compare-ParitySides @($Records)) }
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202')), (& $side 'a@source-free' 'rejected' $null @('SEM202')))
    & $Check 'parity: equal rejections with equal IDs agree' ($rows.Count -eq 1 -and $rows[0].agree -and $null -eq $rows[0].direction)
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @()), (& $side 'a@source-free' 'accepted' 42 @()))
    & $Check 'parity: equal acceptances agree' ($rows[0].agree)
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @()), (& $side 'a@source-free' 'accepted' 7 @()))
    & $Check 'parity: a different run exit diverges' (-not $rows[0].agree -and $rows[0].reason -cmatch '\Averdict')
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202')), (& $side 'a@source-free' 'accepted' 42 @()))
    & $Check 'parity: a source-free acceptance of a source rejection diverges and is named' (-not $rows[0].agree -and $rows[0].direction -ceq 'source-free-accepts')
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @()), (& $side 'a@source-free' 'rejected' $null @('SEM202')))
    & $Check 'parity: a source-free rejection of a source acceptance diverges and is named' (-not $rows[0].agree -and $rows[0].direction -ceq 'source-free-rejects')
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202')), (& $side 'a@source-free' 'rejected' $null @('SEM125')))
    & $Check 'parity: different diagnostic IDs diverge' (-not $rows[0].agree -and $rows[0].reason -cmatch '\Adiagnostic IDs')
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202', 'SEM125')), (& $side 'a@source-free' 'rejected' $null @('SEM125', 'SEM202')))
    & $Check 'parity: the same IDs in another order diverge' (-not $rows[0].agree)
    $rows = & $judge @((& $side 'a@source' 'internal' $null @() 'internal-error'), (& $side 'a@source-free' 'internal' $null @() 'internal-error'))
    & $Check 'parity: an internal error on both sides is a fault, not an agreement' (-not $rows[0].agree -and $rows[0].reason -cmatch '\Afault')
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @() 'wrong-code'), (& $side 'a@source-free' 'accepted' 42 @()))
    & $Check 'parity: a runtime-oracle violation on one side is a fault' (-not $rows[0].agree)
    $rows = & $judge @((& $side 'a@source' 'accepted' 'timeout' @()), (& $side 'a@source-free' 'accepted' 'timeout' @()))
    & $Check 'parity: a run timeout on both sides is a fault, not an agreement' (-not $rows[0].agree -and -not $rows[0].notCompared -and $rows[0].reason -cmatch '\Atimeout')
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @()), (& $side 'a@source-free' 'accepted' 'timeout' @()))
    & $Check 'parity: a run timeout on one side is a fault' (-not $rows[0].agree -and -not $rows[0].notCompared -and $rows[0].reason -cmatch '\Atimeout')
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202')), (& $side 'a@source-free' 'rejected' $null @('SEM202') 'ok' 'producer'))
    & $Check 'parity: a library rejected alike is not compared, never an agreement' (-not $rows[0].agree -and $rows[0].notCompared -and $rows[0].reason -cmatch 'library rejected')
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @()), (& $side 'a@source-free' 'accepted' 42 @() 'ok' 'producer'))
    & $Check 'parity: a source-free side that never reached its consumer diverges' (-not $rows[0].agree -and -not $rows[0].notCompared -and $rows[0].reason -cmatch 'never reached its consumer')
    $rows = & $judge @((& $side 'a@source' 'accepted' 42 @()), (& $side 'a@source-free' 'accepted' 42 @() 'ok' 'consumer' '41'))
    & $Check 'parity: a different stdout diverges' (-not $rows[0].agree -and $rows[0].reason -cmatch '\Astdout')
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202')), (& $side 'a@source-free' 'rejected' $null @('SEM202') 'ok' 'consumer' '' 4))
    & $Check 'parity: a different diagnostic position diverges' (-not $rows[0].agree -and $rows[0].reason -cmatch '\Adiagnostic positions')
    $rows = & $judge @((& $side 'a@source' 'rejected' $null @('SEM202')))
    & $Check 'parity: a missing source-free side diverges' (-not $rows[0].agree -and $rows[0].reason -cmatch 'missing the source-free side')
    $threw = $false
    try { $null = & $judge @((& $side 'a' 'rejected' $null @('SEM202'))) } catch { $threw = $true }
    & $Check 'parity: a record without a side is refused' $threw
    $member = { param([string] $Family, [string] $Id) [pscustomobject]@{ family = $Family; case = [pscustomobject]@{ id = $Id } } }
    $subset = @(@(1..3 | ForEach-Object { & $member 'stored-pair' "s$_" }) + @(1..40 | ForEach-Object { & $member 'library-cell' "l$_" }) + @(1..60 | ForEach-Object { & $member 'corpus' "c$_" }))
    $first = @(Select-ParitySample $subset 7)
    $again = @(Select-ParitySample $subset 7)
    $other = @(Select-ParitySample $subset 8)
    & $Check 'parity sample: every stored pair and the fixed draws' ($first.Count -eq (3 + $ParitySampleLibrary + $ParitySampleCorpus) -and @($first | Where-Object { $_.family -ceq 'stored-pair' }).Count -eq 3)
    & $Check 'parity sample: one seed reproduces the draw' ((@($first | ForEach-Object { $_.case.id }) -join ',') -ceq (@($again | ForEach-Object { $_.case.id }) -join ','))
    & $Check 'parity sample: another seed changes the draw' ((@($first | ForEach-Object { $_.case.id }) -join ',') -cne (@($other | ForEach-Object { $_.case.id }) -join ','))
    $large = @(@(1..($ParitySampleCeiling) | ForEach-Object { & $member 'stored-pair' "s$_" }) + @(1..40 | ForEach-Object { & $member 'library-cell' "l$_" }))
    $threw = $false
    try { $null = Select-ParitySample $large 7 } catch { $threw = $true }
    & $Check 'parity sample: a sample above the ceiling is refused' $threw
}

# parity-rejudge provenance (review r2 F1): a stored run's captured identity must equal the
# current compiler and driver; only the runner may differ, and only in stored mode.
function Test-ParityProvenanceSelf([scriptblock] $Check) {
    $run = Join-Path ([IO.Path]::GetTempPath()) ('buk-borrow-matrix-provenance-' + [guid]::NewGuid().ToString('N'))
    try {
        $compiler = Join-Path $run 'compiler'
        New-Item -ItemType Directory -Force -Path $compiler | Out-Null
        foreach ($name in @(Get-CompilerAssemblyNames) + @('engine.dll')) { [IO.File]::WriteAllText((Join-Path $compiler $name), "selftest $name", $utf8) }
        $identity = Get-ExecutionIdentity (Get-CompilerIdentity 'selftest' $compiler)
        $write = { param($Mutate) $copy = $identity | ConvertTo-Json -Depth 8 | ConvertFrom-Json -Depth 8; if ($Mutate) { & $Mutate $copy }; [IO.File]::WriteAllText((Join-Path $run 'execution-identity.json'), ($copy | ConvertTo-Json -Depth 8), $utf8) }
        $refused = { param([bool] $Stored) try { $null = Read-ExecutionIdentity $run $Stored; $null } catch { $_.Exception.Message } }
        & $write $null
        & $Check 'provenance: a stored run of the current compiler and driver is judged' ($null -eq (& $refused $true))
        & $write { param($c) $c.compiler.compilerSha256 = '0' * 64 }
        & $Check 'provenance: a stored run of another compiler is refused' ("$(& $refused $true)" -cmatch 'compiler identity changed.*rerun parity')
        & $write { param($c) $c.driverSources.'tests/Buk.Tests/BorrowMatrixArtifact.fs' = '0' * 64 }
        & $Check 'provenance: a stored run of another source-free driver is refused' ("$(& $refused $true)" -cmatch 'driverSources.*rerun parity')
        & $write { param($c) $c.engineBinary.sha256 = '0' * 64 }
        & $Check 'provenance: a stored run of another engine binary is refused' ("$(& $refused $true)" -cmatch 'engineBinary.*rerun parity')
        & $write { param($c) $c.runnerRevision = '0' * 64 }
        & $Check 'provenance: a stored run judged by a later runner is judged' ($null -eq (& $refused $true))
        & $Check 'provenance: an ordinary classify still refuses another runner' ("$(& $refused $false)" -cmatch 'runnerRevision')
    }
    finally { if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force } }
}

function Test-SafeNameSelf([scriptblock] $Check) {
    $store = Join-Path $RepositoryRoot 'tests/borrow-matrix'
    $ids = [Collections.Generic.List[string]]::new()
    foreach ($file in Get-ChildItem -LiteralPath $store -File -Recurse -Filter '*.buk') { $ids.Add((Get-RelativeName $file.FullName)); $ids.Add((Get-RelativeName $file.DirectoryName)) }
    $long = 'tests/borrow-matrix/generated/pairs/m-closure-alias-nested-plain-after-same'
    foreach ($suffix in @('', '-a', '-b', '.buk', '/a.buk', '/b.buk')) { $ids.Add($long + $suffix) }
    $distinct = @($ids | Sort-Object -Unique -CaseSensitive)
    $names = @($distinct | ForEach-Object { Get-SafeName $_ })
    & $Check 'safe name: capped' (-not @($names | Where-Object { $_.Length -gt $script:SafeNameCap }).Count)
    & $Check 'safe name: unique' (@($names | Sort-Object -Unique).Count -eq $distinct.Count)
    & $Check 'safe name: deterministic' ((@($distinct | ForEach-Object { Get-SafeName $_ }) -join '|') -ceq ($names -join '|'))
    & $Check 'safe name: short ids unchanged' ((Get-SafeName 'tests/borrow-matrix/a.buk') -ceq 'tests.borrow-matrix.a.buk')
    $root = 'C:/' + ('r' * 117)
    $hex = 'f' * 32
    $deepest = 0
    foreach ($run in @("$root/.buk/test-artifacts/borrow-matrix-sample-$hex/run", "$root/.buk/test-artifacts/link-receipt-payload-$hex/in-process", "$root/.buk/test-artifacts/borrow-matrix-engines-$hex/in-process")) {
        foreach ($name in $names) {
            $case = "$run/cases/$name"
            foreach ($path in @("$case/out/probe.exe", "$case/pkg")) { if ($path.Length -gt $deepest) { $deepest = $path.Length } }
        }
    }
    & $Check "safe name: deepest launch path $deepest < 260 for a 120-character root" ($deepest -lt 260)
    Write-Host "safe-name: $($distinct.Count) ids, cap $($script:SafeNameCap), deepest launch path $deepest of 259 for a 120-character root"
}

function Invoke-SelfTest {
    $failures = [Collections.Generic.List[string]]::new()
    $check = { param([string] $Name, [bool] $Condition) if (-not $Condition) { $failures.Add($Name) } }
    $rejected = { param([string[]] $Ids) [pscustomobject]@{ kind = 'rejected'; runExit = $null; diagnostics = @($Ids | ForEach-Object { [pscustomobject]@{ id = $_ } }); failure = $null } }
    $accepted = { param($Exit) [pscustomobject]@{ kind = 'accepted'; runExit = $Exit; diagnostics = @(); failure = $null } }
    $internal = [pscustomobject]@{ kind = 'internal'; runExit = $null; diagnostics = @(); failure = 'bukc exit 5' }
    $reject = ConvertFrom-Verdict 'reject SEM202|SEM125'
    $accept = ConvertFrom-Verdict 'accept 42'
    $either = ConvertFrom-Verdict 'reject SEM202 or accept 42'
    $unsupported = ConvertFrom-Verdict 'unsupported probe error (SEM105)'
    $unmodeled = ConvertFrom-Verdict 'unmodeled accept 42'
    $located = & $rejected @('SEM202'); $located.diagnostics[0] | Add-Member -NotePropertyName position -NotePropertyValue 'main.buk:3:5'
    & $check 'unmodeled: the generated exit is ok' ((Get-MatrixClass $unmodeled (& $accepted 42)) -ceq 'ok')
    & $check 'unmodeled: another exit is wrong code' ((Get-MatrixClass $unmodeled (& $accepted 7)) -ceq 'wrong-code')
    & $check 'unmodeled: a located rejection is ok' ((Get-MatrixClass $unmodeled $located) -ceq 'ok')
    & $check 'unmodeled: an unlocated rejection is a wrong diagnostic' ((Get-MatrixClass $unmodeled (& $rejected @('SEM202'))) -ceq 'wrong-diagnostic')
    & $check 'unmodeled: a rejection without a diagnostic is a wrong diagnostic' ((Get-MatrixClass $unmodeled (& $rejected @())) -ceq 'wrong-diagnostic')
    $omissions = Get-Content -LiteralPath (Join-Path $RepositoryRoot 'tests/borrow-matrix/evidence/omissions.json') -Raw | ConvertFrom-Json -Depth 6
    & $check 'omission inventory has the six original and four additional controls' ((@($omissions.controls.id) -join ',') -ceq 'm1,m2,m3,m4,m5,m6,take,store,argument-window,child')
    foreach ($control in $omissions.controls) {
        $header = Read-CaseHeader ([IO.File]::ReadAllText((Join-Path $RepositoryRoot $control.source)))
        & $check "omission control $($control.id) has an independent source oracle" ($header.verdict -and $header.verdict.reject -and $null -eq $header.knownFailure)
        & $check "omission control $($control.id) detects synthetic omitted-fact acceptance" ((Get-CaseClass $header (& $accepted 7)) -ceq 'wrong-code')
    }
    & $check 'reject: a listed ID is ok' ((Get-MatrixClass $reject (& $rejected @('SEM202', 'SEM202'))) -ceq 'ok')
    & $check 'reject: IDs from the set are ok' ((Get-MatrixClass $reject (& $rejected @('SEM125', 'SEM202'))) -ceq 'ok')
    & $check 'reject: an ID outside the set is a wrong diagnostic' ((Get-MatrixClass $reject (& $rejected @('SEM202', 'SEM124'))) -ceq 'wrong-diagnostic')
    & $check 'reject: accepted is wrong code' ((Get-MatrixClass $reject (& $accepted 7)) -ceq 'wrong-code')
    & $check 'reject: accepted with the model exit is still wrong code' ((Get-MatrixClass $reject (& $accepted 42)) -ceq 'wrong-code')
    & $check 'accept: the model exit is ok' ((Get-MatrixClass $accept (& $accepted 42)) -ceq 'ok')
    $exit125 = ConvertFrom-Verdict 'accept 125'
    & $check 'ordinary expected exit125 remains ok' ((Get-MatrixClass $exit125 (& $accepted 125)) -ceq 'ok')
    $marker125 = & $accepted 125
    $marker125.failure = 'BUK_RUNTIME_ORACLE_VIOLATION_V1'
    & $check 'native marker wins over colliding expected125' ((Get-MatrixClass $exit125 $marker125) -ceq 'wrong-code')
    & $check 'unmodeled: the oracle marker is wrong code' ((Get-MatrixClass $unmodeled $marker125) -ceq 'wrong-code')
    & $check 'accept: another exit is wrong code' ((Get-MatrixClass $accept (& $accepted 7)) -ceq 'wrong-code')
    & $check 'accept: a timeout is wrong code' ((Get-MatrixClass $accept (& $accepted 'timeout')) -ceq 'wrong-code')
    & $check 'accept: a rejection is a false rejection' ((Get-MatrixClass $accept (& $rejected @('SEM202'))) -ceq 'false-rejection')
    & $check 'either: a listed rejection is ok' ((Get-MatrixClass $either (& $rejected @('SEM202'))) -ceq 'ok')
    & $check 'either: the model exit is ok' ((Get-MatrixClass $either (& $accepted 42)) -ceq 'ok')
    & $check 'either: another exit is wrong code' ((Get-MatrixClass $either (& $accepted 7)) -ceq 'wrong-code')
    & $check 'an internal error wins over every expectation' (@($reject, $accept, $either, $unsupported, $null | ForEach-Object { Get-MatrixClass $_ $internal }) -join ',' -ceq 'internal-error,internal-error,internal-error,internal-error,internal-error')
    & $check 'unsupported has no verdict' ((Get-MatrixClass $unsupported (& $accepted 7)) -ceq 'unsupported')
    & $check 'no expect-verdict has no verdict' ((Get-MatrixClass $null (& $accepted 7)) -ceq 'no-verdict')
    foreach ($bad in @('reject', 'reject sem202', 'accept', 'accept 42 or accept 7', 'reject SEM202 or reject SEM125', 'unsupported', 'reject SEM202 and accept 42', 'unmodeled', 'unmodeled reject SEM202', 'unmodeled accept 42 or accept 7')) {
        $threw = $false
        try { ConvertFrom-Verdict $bad | Out-Null } catch { $threw = $true }
        & $check "invalid verdict '$bad' is refused" $threw
    }
    $header = Read-CaseHeader "// deps: Std.Kernel, Std.Runtime`n// expect-verdict: reject SEM202`n// hole: H-01, H-04`n// matrix: C=split K=direct`n// twin: base.buk let-bind`n// A free-text line: with a colon.`nmodule Main;`n// expect-verdict: accept 1`n"
    & $check 'header: directives parse' ($header.problems.Count -eq 0 -and ($header.deps -join ',') -ceq 'Std.Kernel,Std.Runtime' -and ($header.holes -join ',') -ceq 'H-01,H-04' -and $header.twinOf -ceq 'base.buk' -and $header.rewrite -ceq 'let-bind' -and ($header.verdict.reject -join ',') -ceq 'SEM202')
    & $check 'header: an unknown directive is a problem' ((Read-CaseHeader "// expect-verdit: accept 42`nmodule Main;").problems.Count -eq 1)
    & $check 'header: a duplicate verdict is a problem' ((Read-CaseHeader "// expect-verdict: accept 42`n// expect-verdict: accept 42`nmodule Main;").problems.Count -eq 1)
    & $check 'header: an invalid hole is a problem' ((Read-CaseHeader "// hole: H1`nmodule Main;").problems.Count -eq 1)
    $marked = Read-CaseHeader "// expect-verdict: accept 42`n// known-failure: false-rejection SEM202 conservative conflict`nmodule Main;"
    & $check 'header: a known-failure mark parses' ($marked.problems.Count -eq 0 -and $marked.knownFailure.class -ceq 'false-rejection' -and $marked.knownFailure.id -ceq 'SEM202' -and $marked.knownFailure.reason -ceq 'conservative conflict')
    $diagnosticMark = Read-CaseHeader "// expect-verdict: reject SEM202`n// known-failure: wrong-diagnostic SEM351 wrong stage`nmodule Main;"
    & $check 'header: a wrong-diagnostic mark parses' ($diagnosticMark.problems.Count -eq 0 -and $diagnosticMark.knownFailure.class -ceq 'wrong-diagnostic' -and $diagnosticMark.knownFailure.id -ceq 'SEM351' -and $diagnosticMark.knownFailure.reason -ceq 'wrong stage')
    foreach ($bad in @('wrong-code <none> a reason', 'internal-error MIR061 a reason', 'internal-error LNK006 a reason', 'wrong-code SEM202 a reason', 'internal-error <none> a reason', 'false-rejection <none> a reason', 'false-rejection SEM202', 'wrong-diagnostic sem351 a reason', 'wrong-diagnostic a reason', 'ok SEM202 a reason')) {
        & $check "header: known-failure '$bad' is a problem" ((Read-CaseHeader "// known-failure: $bad`nmodule Main;").problems.Count -eq 1)
    }
    & $check 'header: a duplicate known-failure is a problem' ((Read-CaseHeader "// known-failure: false-rejection SEM202 a`n// known-failure: false-rejection SEM202 b`nmodule Main;").problems.Count -eq 1)
    foreach ($newline in @("`n", "`r`n")) {
        foreach ($forbidden in @('wrong-code <none> a reason', 'internal-error MIR061 a reason')) {
            $text = @('// Free prose.', "  // known-failure: $forbidden", 'module Main;') -join $newline
            & $check 'header: forbidden marks remain rejected after prose and whitespace' ((Read-CaseHeader $text).problems.Count -eq 1)
            & $check 'header: a directive after code stays outside the header' ((Read-CaseHeader ("module Main;" + $newline + '// known-failure: ' + $forbidden)).problems.Count -eq 0)
        }
    }
    & $check 'header: corpus directives are ignored' ((Read-CaseHeader "// corpus: run`n// expect-exit: 3`nmodule Main;").problems.Count -eq 0)
    $problem = $null
    try { $bad = New-MatrixCase 'file' (Join-Path $RepositoryRoot 'tools/borrow-matrix.ps1') } catch { $problem = $_ }
    & $check 'a non-Buk file still parses as a header-less case' ($null -eq $problem -and $null -eq $bad.header.verdict)
    $records = @(
        [pscustomobject]@{ id = 'g/base.buk'; twinOf = $null; rewrite = $null; class = 'ok'; twin = $null; outcome = (& $rejected @('SEM202')) }
        [pscustomobject]@{ id = 'g/same.buk'; twinOf = 'base.buk'; rewrite = 'block'; class = 'ok'; twin = $null; outcome = (& $rejected @('SEM125')) }
        [pscustomobject]@{ id = 'g/differs.buk'; twinOf = 'base.buk'; rewrite = 'let-bind'; class = 'ok'; twin = $null; outcome = (& $accepted 7) }
        [pscustomobject]@{ id = 'g/broken.buk'; twinOf = 'base.buk'; rewrite = 'library'; class = 'internal-error'; twin = $null; outcome = $internal }
        [pscustomobject]@{ id = 'g/wrong.buk'; twinOf = 'base.buk'; rewrite = 'generic'; class = 'wrong-code'; twin = $null; outcome = (& $accepted 7) }
    )
    Compare-MatrixTwins $records
    & $check 'twins: an equal verdict stays ok' ($records[1].class -ceq 'ok' -and $records[1].twin.equal)
    & $check 'twins: an ok twin with a different verdict is a twin mismatch' ($records[2].class -ceq 'twin-mismatch' -and -not $records[2].twin.equal)
    & $check 'twins: a wrong twin with a different verdict keeps its class' ($records[4].class -ceq 'wrong-code' -and -not $records[4].twin.equal)
    & $check 'twins: an internal error keeps its class' ($records[3].class -ceq 'internal-error')
    $script:GeneratedRoot = Join-Path $RepositoryRoot '.buk/borrow-matrix/run-a/programs'
    & $check 'ids: a generated case is named relative to its programs directory' ((Get-RelativeName (Join-Path $script:GeneratedRoot 'm-x.buk')) -ceq 'generated/m-x.buk')
    & $check 'ids: other cases stay relative to the repository' ((Get-RelativeName (Join-Path $RepositoryRoot 'tests/borrow-matrix/audit/p0/x.buk')) -ceq 'tests/borrow-matrix/audit/p0/x.buk')
    $script:GeneratedRoot = $null
    $store = Get-MatrixCases @(Join-Path $RepositoryRoot 'tests/borrow-matrix/audit')
    $holes = Read-Holes
    & $check 'store: the audit store holds 518 programs' ($store.Count -eq 518)
    & $check 'store: every header parses and states a verdict' (@($store | Where-Object { $_.header.problems.Count -or $null -eq $_.header.verdict }).Count -eq 0)
    & $check 'store: every hole is in holes.json' (@($store | ForEach-Object { $_.header.holes } | Where-Object { -not $holes.ContainsKey($_) }).Count -eq 0)
    # A prototype matrix program never escapes, so SEM351 is never its right diagnostic (it would hide H-26).
    & $check 'store: no matrix-prototype cell accepts SEM351' (@($store | Where-Object { $_.id -match '/mall/' -and $_.header.verdict.reject -ccontains 'SEM351' }).Count -eq 0)
    $regressions = @(Get-MatrixCases @(Join-Path $RepositoryRoot 'tests/borrow-matrix') | Where-Object { -not $_.id.StartsWith($AuditPrefix, [StringComparison]::Ordinal) })
    & $check 'store: the hand-written regressions outside audit/ are not empty' ($regressions.Count -gt 0)
    & $check 'store: every regression outside audit/ parses and states a verdict' (@($regressions | Where-Object { $_.header.problems.Count -or $null -eq $_.header.verdict }).Count -eq 0)
    & $check 'store: the S3 core (programs with a hole) is not empty' (@(Get-MatrixCases @(Join-Path $RepositoryRoot 'tests/borrow-matrix') | Where-Object { @($_.header.holes).Count }).Count -gt 0)
    & $check 'seed: a base commit gives its first eight digits without the sign bit' ((Get-BaseSeed 'fdcaee455076a0fe4552e3fd7e6bde65ca550db9') -eq 0x7dcaee45 -and (Get-BaseSeed '0000000100000000000000000000000000000000') -eq 1)
    foreach ($bad in @('fdcaee45', 'FDCAEE455076A0FE4552E3FD7E6BDE65CA550DB9', '')) {
        $threw = $false
        try { Get-BaseSeed $bad | Out-Null } catch { $threw = $true }
        & $check "seed: '$bad' is refused" $threw
    }
    Test-ShardSelf $check
    Test-ClassifySelf $check
    Test-ComparisonSelf $check
    Test-CaseLimitSelf $check
    Test-CompilerFaultSelf $check
    Test-EngineGuardSelf $check
    Test-SafeNameSelf $check
    Test-ParitySelf $check
    Test-ParityProvenanceSelf $check
    if ($failures.Count) { $failures | ForEach-Object { Write-Host "FAIL $_" }; exit 1 }
    Write-Host 'PASS borrow-matrix selftest'
}

switch ($Action) {
    'run' { Invoke-RunAction }
    'snapshot' { Invoke-SnapshotAction }
    'compare' { Invoke-CompareAction }
    'plan' { Invoke-PlanAction }
    'classify' { Invoke-ClassifyAction }
    'selftest' { Invoke-SelfTest }
    'worker' { Invoke-Worker }
    'census' { Invoke-CensusAction }
    'parity' { Invoke-ParityAction }
    'parity-plan' { Invoke-ParityPlanAction }
    'parity-classify' { Invoke-ParityClassifyAction }
    'parity-rejudge' { Invoke-ParityRejudgeAction }
}
