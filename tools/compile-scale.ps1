# What this file is: the compile-time workflow and scaling measurement,
# run by `pwsh ./tools/buk.ps1 scale`.
# What it does: generates the Buk and Rust scaling programs with
# tools/generate-scale.ps1, retains bsum/Rift/Weave and their edit variants, then
# measures cold, dependency-warm, unchanged, private and public edits and facts.
# The std workload builds bsum, edits a private Std.Kernel body (PlanPadding),
# re-issues the program's authority grant as timed setup and times the one
# rebuild; then (candidate only) it prepares bsum's Std closure into a fresh
# store with `bukc prepare` as setup and times bsum's first build (prepared). The pathology workload builds the `[42; 4096]` repeat program and, per
# -PathologyStatements value N, one function of N chained and one of N independent
# `let` statements and one chained generic function with `use`, defers and
# panic-capable interface calls; it reports each outcome (ok, compile-error, crash, timeout,
# wrong-exit), wall time and exclusive phase spans without failing the run, and,
# over two or more counts (-PathologyGrowth runs 1000/2000/4000/8000), the
# least-squares growth exponent of wall time and of each phase per shape.
# The borrow workload reuses those cold build/run samples for pinned shared-view
# loan widths and genuine summary rings plus sequential/disjoint and DAG controls.
# Requested source cardinalities stay distinct from materialized producer facts.
# Generated programs carry cold/warm/edit cells, plus
# `cargo build` (cold, no-op, one-module edit) and `cargo check` for Rust. Every
# built program runs and its exit code and stdout are checked against the
# generator's model. It writes results.json (every sample and the per-cell
# medians) and prints a readable table.
# Edits (PERF-VERIFY-001 T3.16): each round applies its own edit of every kind,
# derived from the seed and the round (generate-scale.ps1 -Edits for the generated
# programs), so a warmed compile host never serves an edit from an earlier round; the
# work oracle (Assert-ScenarioWork) accepts memory hits only on rows whose premise is a
# warmed process (cold, dependency-warm, prepared) and fails an edit row without the
# compile work, and the run fails if an edit repeats across rounds.
# Routes (ruling R10): -Bukc names the image's client `bukc`, with bukc-host beside
# it. Rows run the client one-shot (BUK_HOST=0: the user command, the gate rows),
# and for the bsum workload also bukc-host directly (`candidate-direct`,
# informative, ruling R24). -ViaHost instead runs every row through the client
# against a warmed compile host (plan §6 M3): the client starts the host on its
# first request, round 0 is a discarded warm-up of every scenario, the client's
# route record (BUK_CLIENT_ROUTE_FILE) must name the host for each sample (no
# silent one-shot fallback; PERF-PRODUCTS-001 R56), and the run stops the host at
# the end; a host already serving this image refuses the run. On the client and
# host routes the started process is the client, so its CPU time and peak are not
# the compiler's: those fields come from the compiler's report or are null with a
# "client only" basis, and speedups compare only like bases (R55).
# A compiler without a client beside it (a historical image) runs directly.
# -BaselineCompiler alternates a preserved historical compiler and the verified
# candidate, with independent caches. Compiler assembly/configuration hashes and
# generated output hashes accompany the samples; a historical binary is never
# validation evidence for the current tree.
# Why and how: the compiler's own spans (`bukc measure native`, including the
# sf-* phase spans of the package compile) give the per-phase split, managed
# allocations and peak working set. Caches, Cargo target directories and build
# outputs live in a private temporary directory, and BUK_CACHE_DIR and
# BUK_CACHE_KEY_DIR point there, so the user's real cache is never read or
# written. The generated programs live under -OutputDirectory, because a Buk
# manifest admits only relative dependency paths to lib/. The harness passes the
# verified compiler; this script never builds it. NIGHTLY-001 can call this
# script with its own -OutputDirectory and read results.json (results.partial.json
# after each round). -SelfTest checks the grant admission rule and the median and
# exits; the harness self-test runs it.
[CmdletBinding()]
param(
    [string] $Bukc,
    [string] $BaselineCompiler,
    [ValidateSet('baseline', 'development', 'o2', 'o3', 'size', 'size-aggressive')] [string] $Optimization = 'baseline',
    [ValidateSet('baseline', 'development', 'o2', 'o3', 'size', 'size-aggressive')] [string] $BaselineOptimization = 'baseline',
    [ValidateSet('scale', 'bsum', 'rift', 'weave', 'std', 'pathology', 'borrow')] [string[]] $Workloads = @('scale', 'bsum'),
    [ValidateRange(0, 1024)] [int[]] $LoanCounts = @(8, 32, 64),
    [ValidateRange(1, 128)] [int[]] $SummaryMembers = @(2, 8, 32),
    [ValidateRange(1, 1000000)] [int[]] $PathologyStatements = @(8000),
    [switch] $PathologyGrowth,
    [ValidateRange(1, 86400)] [int] $PathologyTimeoutSeconds = 900,
    [string] $RepositoryRoot,
    [object] $CandidateIdentity,
    [string] $OutputDirectory,
    [int[]] $Sizes = @(1000, 5000, 20000, 50000),
    [ValidateRange(1, 20)] [int] $Repeat = 3,
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,
    [switch] $SkipRust,
    [switch] $SkipBsum,
    [switch] $SessionEdits,
    [switch] $OrdinaryBuilds,
    [switch] $Trace,
    [switch] $ViaHost,
    [switch] $SelfTest
)
$Optimization = $Optimization.ToLowerInvariant()
$BaselineOptimization = $BaselineOptimization.ToLowerInvariant()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)

# ---- Processes ----

# Runs one child process with the given extra environment and returns its exit
# code, wall time and output. Both pipes drain concurrently. Standard input is an
# empty pipe, so a measured program that reads it (bsum without arguments) sees
# end of input instead of waiting on the console.
function Invoke-Child([string] $File, [string[]] $Arguments, [string] $Directory, [hashtable] $Environment, [byte[]] $InputBytes = @(), [int] $TimeoutSeconds = 0) {
    Assert-OneShotClientCall $File $Arguments $Environment
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.WorkingDirectory = $Directory
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardInput = $true
    if ($Environment) { foreach ($entry in $Environment.GetEnumerator()) { $start.Environment[$entry.Key] = $entry.Value } }
    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if ($InputBytes.Length) { $process.StandardInput.BaseStream.Write($InputBytes, 0, $InputBytes.Length) }
        $process.StandardInput.Close()
        # A bounded child (pathology fixtures) is killed with its tree at the limit.
        $timedOut = $false
        if ($TimeoutSeconds -gt 0 -and -not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $timedOut = $true
            $process.Kill($true)
        }
        $process.WaitForExit()
        $timer.Stop()
        return [pscustomobject]@{ startedUtc = $startedUtc; completedUtc = [DateTimeOffset]::UtcNow.ToString('O'); exitCode = $process.ExitCode; timedOut = $timedOut; milliseconds = $timer.Elapsed.TotalMilliseconds; processCpuMilliseconds = $process.TotalProcessorTime.TotalMilliseconds; peakWorkingSetBytes = $process.PeakWorkingSet64; stdout = $stdout.GetAwaiter().GetResult(); stderr = $stderr.GetAwaiter().GetResult() }
    }
    finally { $process.Dispose() }
}

# The garbage collector a compiler route runs (decision SGC1, PERF-VERIFY-001
# T3.16(b)): the client starts its host with DOTNET_gcServer=1 unless the variable is
# set; its one-shot child, a direct bukc-host and a historical compiler inherit the
# run's environment over their workstation runtimeconfig.
function Get-EffectiveGcMode([string] $Route) {
    $preset = [Environment]::GetEnvironmentVariable('DOTNET_gcServer')
    if ($null -ne $preset) { return "DOTNET_gcServer=$preset (set for the run)" }
    if ($Route -ceq 'host') { return 'server (host start, decision SGC1)' }
    return 'workstation (runtimeconfig)'
}

# Outside -ViaHost a client call runs one-shot (ruling R10): it carries BUK_HOST=0,
# from its own environment or the run's, so no call of a one-shot row, setup probe
# or warm-up starts a compile host (ruling R50).
function Assert-OneShotClientCall([string] $File, [string[]] $Arguments, [hashtable] $Environment) {
    if ($ViaHost -or -not (Get-CompilerHostBeside $File)) { return }
    $setting = if ($Environment -and $Environment.ContainsKey('BUK_HOST')) { $Environment['BUK_HOST'] } else { $env:BUK_HOST }
    if ($setting -cne '0') { throw "a one-shot client call without BUK_HOST=0 would start a compile host: $File $($Arguments -join ' ')" }
}

# The compile host beside a client `bukc`, or $null for a compiler that has no
# client (bukc-host itself, or a historical image whose `bukc` is the compiler).
function Get-CompilerHostBeside([string] $Path) {
    if ([IO.Path]::GetFileNameWithoutExtension($Path) -cne 'bukc') { return $null }
    $hostPath = Join-Path (Split-Path -Parent $Path) $(if ($IsWindows) { 'bukc-host.exe' } else { 'bukc-host' })
    if (Test-Path -LiteralPath $hostPath -PathType Leaf) { return [IO.Path]::GetFullPath($hostPath) }
    return $null
}

# The compile-host processes of the candidate image (at most one serves its pipe).
function Get-ServingHosts {
    return @(Get-Process -Name 'bukc-host' -ErrorAction SilentlyContinue | Where-Object {
        try { $_.Path -and [IO.Path]::GetFullPath($_.Path) -ieq $candidateHost } catch { $false }
    })
}

# One child invocation of a -ViaHost row: the client's own route record
# (BUK_CLIENT_ROUTE_FILE, PERF-PRODUCTS-001 R56) must name the compile host and
# the image's host must exist after it, so a sample the client ran one-shot (an
# unreachable host, a host failure) is never recorded as a host sample. Host CPU
# time cannot show service: it advances in 15.625 ms ticks on Windows, and a warm
# small build or a no-op needs less.
function Invoke-HostedChild([string] $File, [string[]] $Arguments, [string] $Directory, [hashtable] $Environment, $Sample) {
    if (-not $ViaHost) { return Invoke-Child $File $Arguments $Directory $Environment }
    $record = Join-Path ([IO.Path]::GetTempPath()) "buk-scale-route-$([guid]::NewGuid().ToString('N')).txt"
    $routed = @{}
    if ($Environment) { foreach ($entry in $Environment.GetEnumerator()) { $routed[$entry.Key] = $entry.Value } }
    $routed['BUK_CLIENT_ROUTE_FILE'] = $record
    try {
        $result = Invoke-Child $File $Arguments $Directory $routed
        $route = if (Test-Path -LiteralPath $record -PathType Leaf) { (Get-Content -LiteralPath $record -Raw).TrimEnd("`n") } else { $null }
    }
    finally { Remove-Item -LiteralPath $record -Force -ErrorAction SilentlyContinue }
    if ($null -eq $route -or -not $route.StartsWith('host ', [StringComparison]::Ordinal)) {
        throw "$($Sample.id): the client did not use the compile host (route record: $(if ($null -eq $route) { 'none' } else { $route }))"
    }
    $after = @(Get-ServingHosts)
    if ($after.Count -ne 1) { throw "$($Sample.id): no compile host served the request" }
    $Sample.hostRoute = $route
    $Sample.hostProcessId = $after[0].Id
    return $result
}

# A measurement of the started process: the compiler's on the direct route, the
# client's on the client and host routes (Windows TotalProcessorTime and the peak
# working set exclude the bukc-host child or host), where it is null (R55).
function Get-CompilerProcessMeasure($Value) {
    if ($compilerRoute -ceq 'direct') { return $Value }
    return $null
}

# The compiler environment of one measurement: a private cache and key.
# The size cap is pinned so a caller's BUK_CACHE_MAX_BYTES (0 turns the store off)
# can never turn a warm cell into a cold one.
function Get-BukEnvironment([string] $Cache) { return @{ BUK_CACHE_DIR = $Cache; BUK_CACHE_KEY_DIR = $keyDirectory; BUK_CACHE_MAX_BYTES = '4294967296' } }

# The measured compilers and their routes. A route-less informative row runs only
# for the programs it names.
function Get-ScaleCompilers {
    $route = if ($ViaHost) { 'host' } elseif ($candidateHost) { 'client' } else { 'direct' }
    $list = @([pscustomobject]@{ label = 'candidate'; path = $Bukc; profile = $Optimization; route = $route; programs = $null })
    if ($candidateHost -and -not $ViaHost) { $list += [pscustomobject]@{ label = 'candidate-direct'; path = $candidateHost; profile = $Optimization; route = 'direct'; programs = @('bsum') } }
    if ($BaselineCompiler) {
        if (-not (Test-Path -LiteralPath $BaselineCompiler -PathType Leaf)) { throw 'baseline compiler does not exist' }
        $list = @([pscustomobject]@{ label = 'baseline'; path = $BaselineCompiler; profile = $BaselineOptimization; route = $(if (Get-CompilerHostBeside $BaselineCompiler) { 'client' } else { 'direct' }); programs = $null }) + $list
    }
    return $list
}

# Independent evidence checks, using the canonical BKI archive directory layout.
function Get-BkiContent([byte[]] $Bytes) {
    $encoding = [Text.UTF8Encoding]::new($false, $true)
    $stream = [IO.MemoryStream]::new($Bytes, $false)
    $reader = [IO.BinaryReader]::new($stream, [Text.UTF8Encoding]::new($false, $true))
    try {
        if ($Bytes.Length -gt 16MB -or [Text.Encoding]::ASCII.GetString($reader.ReadBytes(8)) -cne 'BUKBKI01') { throw 'invalid BKI image' }
        $count = $reader.ReadInt32()
        if ($count -lt 1 -or $count -gt 256) { throw 'invalid BKI section count' }
        $sections = [ordered]@{}
        $entries = [Collections.Generic.List[object]]::new()
        $previous = $null
        for ($i = 0; $i -lt $count; $i++) {
            $length = $reader.ReadUInt16()
            if ($length -lt 1 -or $length -gt 240) { throw 'invalid BKI section name' }
            $name = $encoding.GetString($reader.ReadBytes($length))
            if ($name -cnotmatch '^[a-z0-9][a-z0-9._/-]*$' -or ($null -ne $previous -and [StringComparer]::Ordinal.Compare($previous, $name) -ge 0)) { throw 'noncanonical BKI section name/order' }
            $previous = $name
            $offset = $reader.ReadInt64(); $length = $reader.ReadInt32()
            $declared = [Text.Encoding]::ASCII.GetString($reader.ReadBytes(64))
            if ($offset -lt 0 -or $length -lt 0 -or $length -gt 4MB -or $offset + $length -gt $Bytes.Length -or $sections.Contains($name)) { throw 'invalid BKI section bounds' }
            $entries.Add(@{ offset = $offset; length = $length })
            $payload = [byte[]]::new($length)
            [Array]::Copy($Bytes, $offset, $payload, 0, $length)
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($payload)).ToLowerInvariant()
            if ($hash -cne $declared) { throw "BKI section hash mismatch: $name" }
            if ($name -ceq 'manifest') {
                # Only process authority/signature rows are nondeterministic.
                $text = $encoding.GetString($payload)
                $rows = @($text.Split("`n"))
                if ($rows.Count -lt 6 -or $rows[-1] -cne '' -or $rows[0] -cnotmatch '^package\t[^\r\n]+$' -or $rows[1] -cnotmatch '^cohort\t[^\r\n]+$' -or $rows[2] -cnotmatch '^public\t[a-f0-9]{64}$' -or $rows[3] -cnotmatch '^authority\t[a-f0-9]{64}$' -or $rows[-2] -cnotmatch '^signature\t[A-Za-z0-9+/]+={0,2}$' -or @($rows | Where-Object { $_ -cmatch '^authority\t' }).Count -ne 1 -or @($rows | Where-Object { $_ -cmatch '^signature\t' }).Count -ne 1) { throw 'noncanonical BKI manifest signing rows' }
                $null = [Convert]::FromBase64String($rows[-2].Substring(10))
                $canonical = [regex]::Replace($text, '(?m)^(authority|signature)\t[^\n]*\n', '')
                $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($canonical))).ToLowerInvariant()
                $length = [Text.Encoding]::UTF8.GetByteCount($canonical)
            }
            $sections[$name] = [ordered]@{ bytes = $length; sha256 = $hash }
        }
        $expectedOffset = $stream.Position
        foreach ($entry in $entries) {
            if ($entry.offset -ne $expectedOffset) { throw 'noncanonical BKI payload offsets' }
            $expectedOffset += $entry.length
        }
        if ($expectedOffset -ne $Bytes.Length -or -not $sections.Contains('manifest')) { throw 'noncanonical BKI archive extent/manifest' }
        return $sections
    }
    finally { $reader.Dispose(); $stream.Dispose() }
}

# On the host route a dependency can also be a memory hit (library-cache-hit),
# which is published to a request store that lacks it (PERF-PRODUCTS-001 R53):
# every dependency is a memory or store hit or a store miss, a cold (empty) store
# receives every dependency, and otherwise only the misses are published.
function Assert-CacheSplit([string] $Id, [string] $Scenario, [int] $Expected, $Phases, [int] $ExpectedMisses = -1, [string] $Route = 'client') {
    $calls = { param($name) if ($Phases.Contains($name)) { $Phases[$name].calls } else { 0 } }
    foreach ($name in @('library-store-rejected', 'library-store-disabled', 'library-store-publish-failed')) {
        if ((& $calls $name) -ne 0) { throw "$Id has invalid dependency cache disposition: $name" }
    }
    $hits = & $calls 'library-store-hit'; $misses = & $calls 'library-store-miss'; $published = & $calls 'library-store-publish'
    if ($Route -ceq 'host') {
        $hits += & $calls 'library-cache-hit'
        $coldStore = $Scenario -ceq 'cold' -and $ExpectedMisses -lt 0
        if ($ExpectedMisses -lt 0) { $ExpectedMisses = 0 }
        if ($hits + $misses -ne $Expected -or ($coldStore -and $published -ne $Expected) -or (-not $coldStore -and ($misses -ne $ExpectedMisses -or $published -ne $misses))) {
            throw "$Id host dependency cache count: $hits hits, $misses misses, $published publications for $Expected dependencies"
        }
        return
    }
    if ($ExpectedMisses -lt 0) { $ExpectedMisses = if ($Scenario -ceq 'cold') { $Expected } else { 0 } }
    if ($hits -ne ($Expected - $ExpectedMisses) -or $misses -ne $ExpectedMisses -or $published -ne $ExpectedMisses) {
        throw "$Id dependency cache count: $hits hits, $misses misses, $published publications, expected $($Expected - $ExpectedMisses)/$ExpectedMisses/$ExpectedMisses"
    }
}

# The premise of each native Buk scenario (PERF-VERIFY-001 T3.16). A `warm-process`
# row (cold, dependency-warm, prepared) measures whatever a warmed process serves, so a
# compile host's memory hits are accepted; an `unchanged` row must hit the executable;
# an `edit` row applies an edit no earlier round applied and must do the compile work.
function Get-ScenarioPremise([string] $Scenario) {
    if ($Scenario -cin @('cold', 'dependency-warm', 'prepared')) { return 'warm-process' }
    if ($Scenario -cin @('warm', 'unchanged', 'missing-output')) { return 'unchanged' }
    if ($Scenario -cin @('edit', 'private-edit', 'public-dependent', 'std-private-edit')) { return 'edit' }
    throw "no premise for scenario $Scenario"
}

# The work oracle of one native Buk sample, by its premise. The candidate's executable
# is exactly one memory hit (host only), store hit or store miss; an unchanged row and
# the std edit (a private Kernel edit leaves the root object unchanged, ECUT1) hit it,
# and a root edit misses both memory and store. A one-shot candidate also misses on
# cold, dependency-warm and prepared. Compile spans prove the work: a root edit, and a
# dependency-warm row whose root missed, carry the root's spans; the std edit carries
# the dependency compile's spans, `leaf-*` for a package without dependencies such as
# Kernel and `sf-*` otherwise (its library split, exactly Kernel missing, is
# Assert-CacheSplit's). A memory hit replays only work charges, never these spans.
function Assert-ScenarioWork([string] $Id, [string] $Scenario, $Phases, [string] $Route, [switch] $Candidate) {
    $calls = { param($name) if ($Phases.Contains($name)) { $Phases[$name].calls } else { 0 } }
    $premise = Get-ScenarioPremise $Scenario
    $memoryHits = & $calls 'executable-cache-hit'
    $storeHits = & $calls 'executable-store-hit'
    $misses = & $calls 'executable-store-miss'
    if ($Candidate) {
        $hit = $premise -ceq 'unchanged' -or $Scenario -ceq 'std-private-edit'
        if (($Route -cne 'host' -and $memoryHits) -or $memoryHits + $storeHits + $misses -ne 1 -or ($hit -and $misses) -or (-not $hit -and ($premise -ceq 'edit' -or $Route -cne 'host') -and $misses -ne 1)) {
            throw "$Id has invalid executable cache counts for a $premise row: $memoryHits memory hits, $storeHits store hits, $misses misses"
        }
    }
    # Each requirement names alternative spans, one of which must have run.
    $required = if ($Scenario -ceq 'std-private-edit') { @('library-store-miss', 'sf-bind|leaf-bind', 'sf-mir-lower|leaf-mir-lower', 'llvm-emit') }
        elseif ($premise -ceq 'edit' -or ($Scenario -ceq 'dependency-warm' -and -not $memoryHits)) { @('compile-consumer', 'sf-bind', 'sf-hir-lower', 'sf-mir-lower', 'llvm-emit') }
        else { @() }
    foreach ($names in $required) {
        if (-not @($names.Split('|') | Where-Object { (& $calls $_) -gt 0 }).Count) { throw "$Id did no compile work: $Scenario omitted $names" }
    }
}

# Every edit row applies an edit its host has not seen: per program, tool and edit
# scenario, the samples' edit identities (Set-ProgramSource) are pairwise distinct over
# all rounds, the -ViaHost warm-up included, and per tool (one compiler, one host) no
# identity belongs to two programs, so one program's edit never serves another's in
# the same or a later round (PERF-VERIFY-001 T3.16). The run checks the frozen recipes
# up front (New-RecipeEdit) and the measured samples again at the end.
function Assert-DistinctEdits($Samples) {
    $edits = @($Samples | Where-Object { $_.Contains('editIdentity') -and $null -ne $_.editIdentity })
    foreach ($group in $edits | Group-Object { "$($_.program)|$($_.tool)|$($_.scenario)" }) {
        if (@($group.Group | ForEach-Object { $_.editIdentity } | Sort-Object -Unique -CaseSensitive).Count -ne $group.Count) { throw "$($group.Name.Replace('|', ' ')) repeats an edit across rounds" }
    }
    foreach ($group in $edits | Group-Object { "$($_.tool)|$($_.editIdentity)" }) {
        $owners = @($group.Group | ForEach-Object { $_.program } | Sort-Object -Unique -CaseSensitive)
        if ($owners.Count -gt 1) { throw "$($group.Group[0].tool) repeats an edit across programs: $($owners -join ', ')" }
    }
}

function Assert-ArtifactParity($Left, $Right, [string] $Context, [switch] $InterfaceOnly) {
    foreach ($field in $(if ($InterfaceOnly) { @('bkiContents') } else { @('outputHashes', 'bkiContents') })) {
        $leftValues = $Left[$field]; $rightValues = $Right[$field]
        $names = @($leftValues.Keys | Where-Object { $field -cne 'outputHashes' -or -not $_.EndsWith('.bki') } | Sort-Object -CaseSensitive)
        $otherNames = @($rightValues.Keys | Where-Object { $field -cne 'outputHashes' -or -not $_.EndsWith('.bki') } | Sort-Object -CaseSensitive)
        if (($names -join '|') -cne ($otherNames -join '|')) { throw "artifact name set differs: $field $Context" }
        foreach ($name in $names) {
            if (($leftValues[$name] | ConvertTo-Json -Depth 6 -Compress) -cne ($rightValues[$name] | ConvertTo-Json -Depth 6 -Compress)) { throw "artifact content differs: $name $Context" }
        }
    }
}

# Returns whether the pair supports a same-profile speed ratio. Pricing another
# admitted policy is explicit, ordinary-build only, and keeps all runtime oracles.
function Assert-PairedProducts($Left, $Right, [string] $Context) {
    if ($Left.profile -cne $Right.profile) {
        if (-not $OrdinaryBuilds) { throw 'cross-profile pricing requires -OrdinaryBuilds' }
        Assert-ArtifactParity $Left $Right $Context -InterfaceOnly
        return $false
    }
    Assert-ArtifactParity $Left $Right $Context
    return $true
}

function Get-CompilerHashes([string] $Path) {
    $hashes = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath (Split-Path -Parent $Path) -File | Where-Object { $_.Extension -in @('.dll', '.exe') -or $_.Name -like '*.runtimeconfig.json' -or $_.Name -like '*.deps.json' } | Sort-Object Name) {
        $hashes[$file.Name] = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    }
    return $hashes
}

# ---- Rust toolchain ----

# rustc links with the newest Visual Studio it finds. On a machine whose newest
# MSVC toolset has no x64 libraries that fails (LNK1104 msvcrt.lib), so the
# Cargo child gets the newest complete toolset (found with vswhere) and the
# newest complete Windows SDK. Process-local; nothing on the system changes.
function Get-RustEnvironment {
    $environment = @{}
    $cargoBin = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.cargo/bin'
    if (-not $IsWindows) { return [pscustomobject]@{ environment = $environment; toolset = 'default' } }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere)) { return [pscustomobject]@{ environment = $environment; toolset = 'default (no vswhere)' } }
    $toolsets = foreach ($installation in @(& $vswhere -all -products * -property installationPath)) {
        $msvc = Join-Path $installation 'VC/Tools/MSVC'
        if (Test-Path -LiteralPath $msvc) {
            foreach ($directory in Get-ChildItem -LiteralPath $msvc -Directory) {
                $version = [version]::new(0, 0)
                if ([version]::TryParse($directory.Name, [ref] $version) -and (Test-Path -LiteralPath (Join-Path $directory.FullName 'lib/x64/msvcrt.lib')) -and (Test-Path -LiteralPath (Join-Path $directory.FullName 'bin/HostX64/x64/link.exe'))) {
                    [pscustomobject]@{ version = $version; path = $directory.FullName }
                }
            }
        }
    }
    $toolset = @($toolsets | Sort-Object version -Descending | Select-Object -First 1)
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/Lib'
    $sdks = if (Test-Path -LiteralPath $kits) {
        foreach ($directory in Get-ChildItem -LiteralPath $kits -Directory) {
            $version = [version]::new(0, 0)
            if ([version]::TryParse($directory.Name, [ref] $version) -and (Test-Path -LiteralPath (Join-Path $directory.FullName 'um/x64/kernel32.lib')) -and (Test-Path -LiteralPath (Join-Path $directory.FullName 'ucrt/x64/ucrt.lib'))) {
                [pscustomobject]@{ version = $version; path = $directory.FullName }
            }
        }
    }
    $sdk = @($sdks | Sort-Object version -Descending | Select-Object -First 1)
    if (-not $toolset.Count -or -not $sdk.Count) { return [pscustomobject]@{ environment = $environment; toolset = 'default (no complete MSVC toolset or SDK found)' } }
    $environment.LIB = @((Join-Path $toolset[0].path 'lib/x64'), (Join-Path $sdk[0].path 'um/x64'), (Join-Path $sdk[0].path 'ucrt/x64')) -join ';'
    $environment.PATH = @((Join-Path $toolset[0].path 'bin/HostX64/x64'), $cargoBin, $env:PATH) -join ';'
    return [pscustomobject]@{ environment = $environment; toolset = "MSVC $($toolset[0].version) ($($toolset[0].path)); Windows SDK $($sdk[0].version)" }
}

# ---- Programs ----

function Get-SourceLines([string] $Directory, [string] $Pattern) {
    $total = 0
    foreach ($file in Get-ChildItem -LiteralPath $Directory -Recurse -File -Filter $Pattern) { $total += @([IO.File]::ReadAllLines($file.FullName)).Count }
    return $total
}

# The Buk packages a manifest depends on, transitively, by path dependency. A
# dependency path is relative to its manifest's directory or absolute (the
# generated programs name lib/ absolutely).
function Get-DependencyClosure([string] $Manifest) {
    $seen = [Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $pending = [Collections.Generic.Queue[string]]::new()
    $pending.Enqueue([IO.Path]::GetFullPath($Manifest))
    while ($pending.Count) {
        $current = $pending.Dequeue()
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($current), 'path\s*=\s*"(?<path>[^"]+)"')) {
            $dependency = [IO.Path]::GetFullPath([IO.Path]::Combine((Split-Path -Parent $current), $match.Groups['path'].Value, 'buk.toml'))
            if ($seen.Add($dependency)) { $pending.Enqueue($dependency) }
        }
    }
    return @($seen)
}

function New-GeneratedProgram([string] $Language, [int] $Lines) {
    $directory = Join-Path $runDirectory "programs/$Language-$Lines"
    # One edit variant per round (round r applies variant r + 1), so no round repeats an
    # edit an earlier round applied (PERF-VERIFY-001 T3.16).
    $arguments = @('-NoProfile', '-NonInteractive', '-File', (Join-Path $root 'tools/generate-scale.ps1'), '-Lines', $Lines, '-Language', $Language, '-Seed', $Seed, '-Edits', ($Repeat + 1), '-OutputDirectory', $directory)
    # The run's own copy of lib/: the manifest names it relatively (a run directory on
    # another drive than the checkout could not), and repository edits during the run
    # cannot reach the measured program.
    if ($Language -ceq 'buk') { $arguments += @('-StdRoot', (Join-Path $runDirectory 'programs/lib')) }
    $run = Invoke-Child (Get-Process -Id $PID).Path $arguments $root $null
    if ($run.exitCode -ne 0) { throw "generate-scale.ps1 failed for $Language $Lines`: $($run.stderr.Trim())" }
    $description = Get-Content -LiteralPath (Join-Path $directory 'scale.json') -Raw | ConvertFrom-Json
    return [pscustomobject]@{
        name = "$Language-$Lines"; language = $Language; size = $Lines; directory = $directory; lines = $description.lines
        modules = $description.files; expectedExit = $description.expectedExit; expectedStdout = $description.expectedStdout
        editPath = $description.editPath; edits = @($description.edits)
        base = [IO.File]::ReadAllText((Join-Path $directory $description.editPath))
        state = 'base'; round = $null; editIdentity = $null; grantScopes = @{}
    }
}

function Write-ScaleJson([string] $Path, $Value) {
    $temporary = $Path + '.' + [Guid]::NewGuid().ToString('N')
    try {
        [IO.File]::WriteAllText($temporary, ($Value | ConvertTo-Json -Depth 40) + "`n", $utf8)
        [IO.File]::Move($temporary, $Path, $true)
    }
    finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
}

function Write-ScalePartialResults {
    Write-ScaleJson (Join-Path $runDirectory 'results.partial.json') ([ordered]@{ schemaVersion = 'buk.compile-scale.v2'; seed = $Seed; repeat = $Repeat; completedRounds = $completedRounds; currentRound = $round; sizes = @($Sizes); workloads = $Workloads; toolchain = $toolchain; setups = @($setups); samples = @($samples); sessionSamples = @($sessionSamples); pathologySamples = @($pathologySamples) })
}

function Replace-Exactly([string] $Text, [string] $Before, [string] $After, [int] $Expected) {
    $count = [regex]::Matches($Text, [regex]::Escape($Before)).Count
    if ($count -ne $Expected) { throw "edit recipe expected $Expected occurrences of '$Before', got $count" }
    return $Text.Replace($Before, $After)
}

# The letters of an edit tag: (Seed + Round) modulo 26^Width in base 26, lowercase,
# fixed width. Rounds 0 to 20 give pairwise distinct tags for every width, so each
# round's edit is content no earlier round produced (PERF-VERIFY-001 T3.16).
function Get-EditTag([int] $Round, [int] $Width) {
    $value = ([long]$Seed + $Round) % [long][Math]::Pow(26, $Width)
    $letters = [char[]]::new($Width)
    for ($index = $Width - 1; $index -ge 0; $index--) { $letters[$index] = [char]([int][char]'a' + [int]($value % 26)); $value = [long][Math]::Floor($value / 26) }
    return [string]::new($letters)
}

# The private and public edit of one dogfood program for one round. Every edit keeps
# the kind and size of the original recipe and is a pure function of the seed and the
# round, so a warmed compile host never sees one round's edit again in another round
# (PERF-VERIFY-001 T3.16). `std` flips the PlanPadding comparison to its mirror and
# adds a round constant that cancels (`+ K - K`), so the edited body itself differs per
# round while Kernel's interface and the program's behavior stay unchanged. Public
# edits: Rift renames a Std.IO export it calls (its consumers are rewritten too); bsum
# and Weave append a new Std.Kernel export (Get-PublicProbeName: distinct per program
# and round, since both edit the run's one Kernel copy under one host), which changes
# Kernel's public interface without touching the program's own source. `word` is the
# text the private edit prints in place of the original (`bytes`, `equal`, the
# separator space).
function Get-PublicProbeName([string] $Program, [int] $Round) {
    return 'PerfPublicProbe' + $Program.Substring(0, 1).ToUpperInvariant() + $Program.Substring(1) + (Get-EditTag $Round 4).ToUpperInvariant()
}

function Get-DogfoodEdit($Program, [int] $Round) {
    $private = [ordered]@{}
    $public = [ordered]@{}
    $word = $null
    $base = $Program.baseFiles
    switch -CaseSensitive ($Program.name) {
        'std' {
            $constant = 1 + ([long]$Seed + $Round) % 1000
            $private[$Program.kernelFormat] = (Replace-Exactly $base[$Program.kernelFormat] 'if width > length { padding = width - length; }' "if length < width { padding = width - length + $constant - $constant; }" 1) + "`n// scale std workload: private Std.Kernel edit`n"
        }
        'bsum' {
            $word = 'o' + (Get-EditTag $Round 4)
            $private[$Program.bodyPath] = Replace-Exactly $base[$Program.bodyPath] 'const BytesHeading: StringView = "bytes";' "const BytesHeading: StringView = `"$word`";" 1
        }
        'rift' {
            $word = 's' + (Get-EditTag $Round 3)
            $private[$Program.bodyPath] = Replace-Exactly $base[$Program.bodyPath] '\"equal\"' ('\"' + $word + '\"') 2
        }
        'weave' {
            $word = (Get-EditTag $Round 1) + ' '
            $private[$Program.bodyPath] = Replace-Exactly $base[$Program.bodyPath] 'if not first { try output.WriteFormat($" "); }' ('if not first { try output.WriteFormat($"' + $word + '"); }') 1
        }
    }
    if ($Program.name -ceq 'rift') {
        $renamed = 'ReadAtMost' + (Get-EditTag $Round 3).ToUpperInvariant()
        foreach ($path in $base.Keys) {
            $occurrences = if ($path -ceq $Program.ioPath) { 2 } else { [regex]::Matches($base[$path], [regex]::Escape('ReadUpTo')).Count }
            if ($occurrences) { $public[$path] = Replace-Exactly $base[$path] 'ReadUpTo' $renamed $occurrences }
        }
        if ($public.Count -lt 2) { throw "$($Program.name) public edit did not update a consumer" }
    }
    elseif ($Program.name -cne 'std') {
        $public[$Program.kernelFormat] = $base[$Program.kernelFormat] + "`nexport func $(Get-PublicProbeName $Program.name $Round)(): i32 { return 0; }`n"
    }
    return [pscustomobject]@{ private = $private; public = $public; word = $word }
}

# A dogfood program and its frozen edit variants: one private and one public edit per
# round of -Rounds (Get-DogfoodEdit). `std` is bsum (in its own directory) with a
# private Std.Kernel body edit instead of a program edit.
function New-DogfoodProgram([string] $Name, [int[]] $Rounds) {
    $source = if ($Name -ceq 'std') { 'bsum' } else { $Name }
    $package = switch ($source) { 'bsum' { 'bsum' }; 'rift' { 'Rift' }; 'weave' { 'Weave' } }
    $directory = Join-Path $runDirectory "programs/dogfood/$(if ($Name -ceq 'std') { 'bsum-std' } else { $package })"
    $null = New-Item -ItemType Directory -Force -Path $directory
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root "dogfood/$package/src") -File) {
        $destination = Join-Path $directory "src/$($file.Name)"
        $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination)
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
    Copy-Item -LiteralPath (Join-Path $root "dogfood/$package/buk.toml") -Destination $directory
    $base = [ordered]@{}
    $kernelManifest = [IO.Path]::GetFullPath((Join-Path $runDirectory 'programs/lib/Std.Kernel/buk.toml'))
    $kernelFormat = Join-Path (Split-Path -Parent $kernelManifest) 'src/format.buk'
    $editManifest = $kernelManifest
    $bodyPath = $null; $ioPath = $null
    if ($Name -ceq 'std') { $base[$kernelFormat] = [IO.File]::ReadAllText($kernelFormat) }
    else {
        $bodyPath = Join-Path $directory $(if ($Name -ceq 'bsum') { 'src/output.buk' } else { 'src/main.buk' })
        $base[$bodyPath] = [IO.File]::ReadAllText($bodyPath)
        if ($Name -ceq 'rift') {
            $editManifest = [IO.Path]::GetFullPath((Join-Path $runDirectory 'programs/lib/Std.IO/buk.toml'))
            $ioPath = Join-Path (Split-Path -Parent $editManifest) 'src/io.buk'
            $base[$ioPath] = [IO.File]::ReadAllText($ioPath)
            foreach ($file in Get-ChildItem -LiteralPath (Join-Path $directory 'src') -File) {
                $text = [IO.File]::ReadAllText($file.FullName)
                if ($text.Contains('ReadUpTo')) { $base[$file.FullName] = $text }
            }
        }
        else {
            $base[$kernelFormat] = [IO.File]::ReadAllText($kernelFormat)
            if ($base[$kernelFormat].Contains('PerfPublicProbe')) { throw "$Name public edit probe already exists" }
        }
    }
    $std = @(Get-DependencyClosure (Join-Path $directory 'buk.toml'))
    # The packages the dependency edit invalidates: the edited one and its dependents
    # (public-dependent misses for bsum/Rift/Weave; a pre-ECUT1 baseline's std-private-edit misses).
    $affected = @($std | Where-Object { $_ -ceq $editManifest -or $editManifest -cin @(Get-DependencyClosure $_) })
    $program = [pscustomobject]@{
        name = $Name; source = $source; language = 'buk'; size = 0; directory = $directory; real = $true; state = 'base'; round = $null; editIdentity = $null; grantScopes = @{}
        lines = Get-SourceLines (Join-Path $directory 'src') '*.buk'; modules = @(Get-ChildItem -LiteralPath (Join-Path $directory 'src') -File).Count
        kernelFormat = $kernelFormat; bodyPath = $bodyPath; ioPath = $ioPath
        baseFiles = $base; privateFiles = @{}; publicFiles = @{}; privateWords = @{}; publicAffected = $affected
        stdPackages = $std.Count; stdLines = (@($std | ForEach-Object { Get-SourceLines (Join-Path (Split-Path -Parent $_) 'src') '*.buk' }) | Measure-Object -Sum).Sum
    }
    $variants = [ordered]@{ base = [ordered]@{} }
    foreach ($round in $Rounds) {
        $edit = Get-DogfoodEdit $program $round
        $program.privateFiles[$round] = $edit.private
        $program.publicFiles[$round] = $edit.public
        $program.privateWords[$round] = $edit.word
        $variants["private-r$round"] = $edit.private
        if ($edit.public.Count) { $variants["public-r$round"] = $edit.public }
    }
    foreach ($variant in $variants.GetEnumerator()) {
        foreach ($path in $base.Keys) {
            $text = if ($variant.Value.Contains($path)) { $variant.Value[$path] } else { $base[$path] }
            $destination = Join-Path $runDirectory "variants/$Name/$($variant.Key)/$([IO.Path]::GetRelativePath((Join-Path $runDirectory 'programs'), $path))"
            $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination)
            [IO.File]::WriteAllText($destination, $text, $utf8)
        }
    }
    return $program
}

function Get-ProgramInputHashes($Program) {
    $manifestName = if ($Program.language -ceq 'rust') { 'Cargo.toml' } else { 'buk.toml' }
    $paths = @((Join-Path $Program.directory $manifestName)) + @(Get-ChildItem -LiteralPath (Join-Path $Program.directory 'src') -File -Recurse | ForEach-Object FullName)
    if ($Program.PSObject.Properties['inputDirectory']) { $paths += @(Get-ChildItem -LiteralPath $Program.inputDirectory -File -Recurse | ForEach-Object FullName) }
    foreach ($manifest in $(if ($Program.language -ceq 'buk') { Get-DependencyClosure (Join-Path $Program.directory 'buk.toml') } else { @() })) {
        $paths += $manifest
        $paths += @(Get-ChildItem -LiteralPath (Split-Path -Parent $manifest) -File -Recurse | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|\.buk)[\\/]' -and $_.Name -cne 'buk.lock' } | ForEach-Object FullName)
    }
    $hashes = [ordered]@{}
    foreach ($path in $paths | Sort-Object -Unique -CaseSensitive) {
        $hashes[[IO.Path]::GetRelativePath($runDirectory, $path).Replace('\', '/')] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    return $hashes
}

function Get-ProgramAuthorityHashes($Program) {
    $hashes = [ordered]@{}
    $grantDirectory = Join-Path $Program.directory '.buk'
    $paths = if (Test-Path -LiteralPath $grantDirectory) { @(Get-ChildItem -LiteralPath $grantDirectory -File -Filter 'resolved-authority.*.grant.json' | ForEach-Object FullName) } else { @() }
    foreach ($manifest in @((Join-Path $Program.directory 'buk.toml')) + @(Get-DependencyClosure (Join-Path $Program.directory 'buk.toml'))) {
        $paths += @(Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $manifest) 'src') -File -Recurse -Filter '*.receipt.json' | ForEach-Object FullName)
    }
    foreach ($path in $paths | Sort-Object -Unique -CaseSensitive) { $hashes[[IO.Path]::GetRelativePath($runDirectory, $path).Replace('\', '/')] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
    return $hashes
}

# The current store directory, read from its one owner (LibraryArtifactStore.storeDirectoryName)
# in this script's checkout, so the self-test follows the next store bump.
function Get-CurrentStoreDirectoryName {
    $source = Join-Path $PSScriptRoot '../src/Buk.Compiler/LibraryArtifactStore.fs'
    $match = [regex]::Match([IO.File]::ReadAllText($source), 'let private storeDirectoryName = "(package-v\d+)"')
    if (-not $match.Success) { throw 'LibraryArtifactStore.storeDirectoryName not found' }
    return $match.Groups[1].Value
}

# The stored leaf identities one executable entry references (LibraryArtifactStore.encode:
# magic, key id, key text, three lengths, then the receipt: role 1, codegen identity, then
# the NativeObjectReference list of partition key, stored leaf identity, image identity).
function Get-ExecutableLeafIdentities([string] $Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $magic = [Text.Encoding]::ASCII.GetBytes('BUKPCE04')
    $header = $magic.Length + 32 + 64
    if ($bytes.Length -lt $header + 12 -or [Text.Encoding]::ASCII.GetString($bytes, 0, $magic.Length) -cne 'BUKPCE04') { throw "unreadable executable entry $Path" }
    $receiptLength = [BitConverter]::ToInt32($bytes, $header)
    $offset = $header + 12
    $end = $offset + $receiptLength
    if ($receiptLength -lt 5 -or $end -gt $bytes.Length -or $bytes[$offset] -ne 1) { throw "unreadable executable receipt $Path" }
    $offset++
    function Read-EntryString {
        $length = 0; $shift = 0
        do {
            if ($script:entryOffset -ge $end -or $shift -gt 28) { throw "unreadable executable receipt $Path" }
            $byte = $bytes[$script:entryOffset]; $script:entryOffset++
            $length = $length -bor (($byte -band 0x7f) -shl $shift); $shift += 7
        } while ($byte -band 0x80)
        if ($script:entryOffset + $length -gt $end) { throw "unreadable executable receipt $Path" }
        $text = [Text.Encoding]::UTF8.GetString($bytes, $script:entryOffset, $length)
        $script:entryOffset += $length
        return $text
    }
    $script:entryOffset = $offset
    $null = Read-EntryString
    if ($script:entryOffset + 4 -gt $end) { throw "unreadable executable receipt $Path" }
    $count = [BitConverter]::ToInt32($bytes, $script:entryOffset); $script:entryOffset += 4
    if ($count -lt 0 -or $count -gt 257) { throw "unreadable executable receipt $Path" }
    $leaves = @(for ($index = 0; $index -lt $count; $index++) {
        $null = Read-EntryString
        Read-EntryString
        $null = Read-EntryString
    })
    if ($script:entryOffset -ne $end) { throw "unreadable executable receipt $Path" }
    return $leaves
}

function Remove-ExecutableEntries([string] $Cache) {
    $prefix = [IO.Path]::GetFullPath($scratch).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $cachePath = [IO.Path]::GetFullPath($Cache)
    if (-not $cachePath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'executable cache removal escaped private scratch' }
    # Every store version the measured compiler wrote (a baseline may write an older one);
    # each removal stays in its private scratch. Completed-link receipts (link-*.entry) go
    # too, so cold scenarios relink. Since package-v5 a root's objects are root-independent
    # partition-*.entry leaves: exactly the leaves the root's executable entries reference
    # are removed (dependency leaves stay warm), so the root emits cold. A store with leaves
    # whose executable entry cannot be read is refused rather than measured warm.
    if (-not (Test-Path -LiteralPath $cachePath)) { return }
    foreach ($directory in Get-ChildItem -LiteralPath $cachePath -Directory -Filter 'package-v*') {
      $store = $directory.FullName
      Assert-CleanTarget (Join-Path $store 'guard') $store (Split-Path -Parent (Split-Path -Parent $scratch))
      $leaves = [Collections.Generic.List[string]]::new()
      $hasLeaves = @(Get-ChildItem -LiteralPath $store -File -Filter 'partition-*.entry').Count -gt 0
      foreach ($file in Get-ChildItem -LiteralPath $store -File -Filter 'executable-*.entry') {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'linked executable cache entry' }
        if ($hasLeaves) { foreach ($leaf in Get-ExecutableLeafIdentities $file.FullName) { $leaves.Add($leaf) } }
      }
      foreach ($leaf in $leaves) {
        if ($leaf -notmatch '^[0-9a-fA-F]{64}$') { throw 'malformed partition leaf identity' }
        $path = Join-Path $store "partition-$($leaf.ToLowerInvariant()).entry"
        if (Test-Path -LiteralPath $path) {
          if ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'linked partition cache entry' }
          Remove-Item -LiteralPath $path
        }
      }
      foreach ($filter in @('executable-*.entry', 'link-*.entry')) {
        foreach ($file in Get-ChildItem -LiteralPath $store -File -Filter $filter) {
          if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'linked executable cache entry' }
          Remove-Item -LiteralPath $file.FullName
        }
      }
    }
}

function New-DogfoodCases($Program) {
    $directory = Join-Path $runDirectory "inputs/$($Program.name)"
    $null = New-Item -ItemType Directory -Force -Path $directory
    $cases = [Collections.Generic.List[object]]::new()
    function Add-Case($Name, [string[]] $Arguments, [int] $Exit, [string] $Stdout, [string] $Stderr = '', [byte[]] $InputBytes = @()) {
        $cases.Add([pscustomobject]@{ name = $Name; arguments = $Arguments; expectedExit = $Exit; expectedStdout = $Stdout; expectedStderr = $Stderr; inputBytes = $InputBytes })
    }
    if ($Program.source -ceq 'bsum') {
        [IO.File]::WriteAllText((Join-Path $directory 'sales.csv'), "region,item,units`nnorth,`"widget, large`",4`n`nsouth,gadget,7`neast,gizmo", $utf8)
        [IO.File]::WriteAllText((Join-Path $directory 'crlf.csv'), "a,b`r`nc,d`r`n`r`ne`r`n", $utf8)
        [IO.File]::WriteAllText((Join-Path $directory 'chunked.csv'), "p`n" + ("a,b`r`n" * 1000), $utf8)
        [IO.File]::WriteAllText((Join-Path $directory 'empty.csv'), '', $utf8)
        $heading = 'lines  bytes  blank  min  max  file'
        Add-Case 'csv-boundary' @('--csv', 'sales.csv', 'crlf.csv', 'chunked.csv', 'empty.csv') 0 ((@($heading, '    5     68      1    2    3  sales.csv', '    4     15      1    1    2  crlf.csv', ' 1001   5002      0    1    2  chunked.csv', '    0      0      0    0    0  empty.csv', ' 1010   5085      2    1    3  total') -join "`n") + "`n")
        Add-Case 'stdin-tsv' @('--tsv') 0 "$heading`n    4     15      1    1    1  -`n" '' ([IO.File]::ReadAllBytes((Join-Path $directory 'crlf.csv')))
        Add-Case 'missing-then-valid' @('missing.csv', 'sales.csv') 1 "$heading`n    5     68      1    2    3  sales.csv`n" "bsum: cannot read 'missing.csv': native error 2`n"
    }
    elseif ($Program.source -ceq 'rift') {
        foreach ($name in @('left', 'right', 'different')) { [IO.File]::WriteAllBytes((Join-Path $directory "$name.bin"), [byte[]]@(0, 1, 2, $(if ($name -ceq 'different') { 4 } else { 3 }), 255)) }
        foreach ($side in @('left', 'right', 'changed')) {
            $null = New-Item -ItemType Directory -Force -Path (Join-Path $directory "$side/nested")
            $order = if ($side -ceq 'left') { @('b.txt', 'a.txt', 'nested/données.txt') } else { @('nested/données.txt', 'a.txt', 'b.txt') }
            foreach ($name in $order) { [IO.File]::WriteAllText((Join-Path $directory "$side/$name"), $(if ($side -ceq 'changed' -and $name -ceq 'nested/données.txt') { 'changed nested contents' } else { $name }), $utf8) }
        }
        Add-Case 'equal-file' @('file', 'left.bin', 'right.bin') 0 "{`"equal`":true}`n"
        Add-Case 'different-file' @('file', 'left.bin', 'different.bin') 1 "{`"equal`":false}`n"
        Add-Case 'ordered-unicode-directory' @('dir', 'left', 'right') 0 "{`"equal`":true}`n"
        Add-Case 'different-nested-directory' @('dir', 'left', 'changed') 1 "{`"equal`":false}`n"
        Add-Case 'missing-file' @('file', 'left.bin', 'missing.bin') 2 '' "rift: operational failure`n"
    }
    else {
        Add-Case 'diamond' @('A', 'A>B', 'A>C', 'B>D', 'C>D', 'D>E') 0 "A B C D E`n"
        Add-Case 'reordered-diamond' @('A', 'D>E', 'C>D', 'B>D', 'A>C', 'A>B') 0 "A B C D E`n"
        Add-Case 'singleton' @('H') 0 "H`n"
        Add-Case 'usage' @() 2 '' "usage: weave <A-H> [A>B ...]`n"
    }
    $Program | Add-Member -NotePropertyName inputDirectory -NotePropertyValue $directory
    $Program | Add-Member -NotePropertyName cases -NotePropertyValue @($cases)
}

function Assert-DogfoodOutput($Program, $Sample) {
    foreach ($case in $Program.cases) {
        $stdout = $case.expectedStdout
        # The std workload's Kernel edit keeps the program's behavior.
        if ($Program.state -ceq 'private' -and $Program.name -cne 'std') {
            $word = $Program.privateWords[$Program.round]
            $stdout = switch ($Program.name) { 'bsum' { $stdout.Replace('bytes', $word) }; 'rift' { $stdout.Replace('"equal"', "`"$word`"") }; 'weave' { $stdout.Replace(' ', $word) } }
        }
        $actual = Invoke-Child $Sample.executable $case.arguments $Program.inputDirectory $null $case.inputBytes
        $Sample.checks += [ordered]@{ name = $case.name; arguments = $case.arguments; stdinSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$case.inputBytes)).ToLowerInvariant(); expectedExit = $case.expectedExit; expectedStdout = $stdout; expectedStderr = $case.expectedStderr; actual = $actual }
        if ($actual.exitCode -ne $case.expectedExit -or $actual.stdout.Replace("`r`n", "`n") -cne $stdout -or $actual.stderr.Replace("`r`n", "`n") -cne $case.expectedStderr) { throw "$($Sample.id) failed runtime oracle $($case.name)" }
    }
}

# Writes the base sources or one round's edit (-Round names the round of every state
# but base) and records the state, the round and the edit's identity: SHA-256 over the
# edited files' run-relative paths and contents, which the run requires to differ
# between rounds (Assert-DistinctEdits, PERF-VERIFY-001 T3.16).
function Set-ProgramSource($Program, [switch] $Edited, [ValidateSet('base', 'private', 'public')] [string] $State = 'base', [int] $Round = -1) {
    $changes = [ordered]@{}
    $resolved = $State
    if ($Program.PSObject.Properties['real']) {
        foreach ($path in $Program.baseFiles.Keys) { [IO.File]::WriteAllText($path, $Program.baseFiles[$path], $utf8) }
        if ($State -cne 'base') {
            if ($Round -lt 0) { throw "a $State edit needs its round" }
            $changes = if ($State -ceq 'private') { $Program.privateFiles[$Round] } else { $Program.publicFiles[$Round] }
        }
        foreach ($path in $changes.Keys) { [IO.File]::WriteAllText($path, $changes[$path], $utf8) }
    }
    else {
        $resolved = if ($Edited) { 'edit' } else { 'base' }
        $path = Join-Path $Program.directory $Program.editPath
        if ($Edited) {
            if ($Round -lt 0) { throw 'an edit needs its round' }
            $changes[$path] = [IO.File]::ReadAllText((Join-Path $Program.directory $Program.edits[$Round].replacement))
        }
        [IO.File]::WriteAllText($path, $(if ($Edited) { $changes[$path] } else { $Program.base }), $utf8)
    }
    $Program.state = $resolved
    $Program.round = if ($resolved -ceq 'base') { $null } else { $Round }
    $Program.editIdentity = if ($resolved -ceq 'base') { $null } else { Get-EditIdentity $changes }
}

# SHA-256 over edited files (run-relative path, then content, in path order).
function Get-EditIdentity($Changes) {
    $text = (@($Changes.Keys | Sort-Object -CaseSensitive | ForEach-Object { [IO.Path]::GetRelativePath($runDirectory, $_).Replace('\', '/') + "`n" + $Changes[$_] }) -join "`n")
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes($text))).ToLowerInvariant()
}

# The frozen-input key of a program's current sources: `base` or `<state>-r<round>`.
function Get-FixtureKey($Program) {
    if ($Program.state -ceq 'base') { return 'base' }
    return "$($Program.state)-r$($Program.round)"
}

# The rounds of this run: round 0 is the discarded -ViaHost warm-up.
function Get-RunRounds { return @($(if ($ViaHost) { 0 } else { 1 })..$Repeat) }

function Assert-InputHashes($Expected, $Actual, [string] $Context) {
    if (($Expected | ConvertTo-Json -Compress) -cne ($Actual | ConvertTo-Json -Compress)) { throw "$Context fixture differs from frozen inputs" }
}

function Freeze-ProgramInputs($Program) {
    $hashes = [ordered]@{}
    $recipes = [Collections.Generic.List[object]]::new()
    Set-ProgramSource $Program
    $hashes['base'] = Get-ProgramInputHashes $Program
    foreach ($round in Get-RunRounds) {
        if ($Program.PSObject.Properties['real']) {
            foreach ($state in @('private', 'public')) {
                if ($state -ceq 'public' -and -not $Program.publicFiles[$round].Count) { continue }
                Set-ProgramSource $Program -State $state -Round $round
                $hashes[(Get-FixtureKey $Program)] = Get-ProgramInputHashes $Program
                $recipes.Add((New-RecipeEdit $Program))
            }
        }
        else {
            Set-ProgramSource $Program -Edited -Round $round
            $hashes[(Get-FixtureKey $Program)] = Get-ProgramInputHashes $Program
            $recipes.Add((New-RecipeEdit $Program))
        }
    }
    Set-ProgramSource $Program
    $Program | Add-Member -NotePropertyName frozenInputs -NotePropertyValue $hashes
    $Program | Add-Member -NotePropertyName recipeEdits -NotePropertyValue @($recipes)
    Write-ScaleJson (Join-Path $runDirectory "inputs-$($Program.name).json") $hashes
}

# The applied edit of a program's current state as an Assert-DistinctEdits record. Edit
# identities do not depend on the compiler, so one pseudo-tool stands for every host.
function New-RecipeEdit($Program) {
    return [ordered]@{ program = $Program.name; tool = 'recipe'; scenario = $Program.state; round = $Program.round; editIdentity = $Program.editIdentity }
}

function Remove-ScaleScratch([string] $Path) {
    $resolved = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $scratchPath = [IO.Path]::GetFullPath($scratch).TrimEnd('\', '/')
    if ($resolved -cne $scratchPath -and -not $resolved.StartsWith($scratchPath + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'cleanup escaped private scale scratch' }
    if (Test-Path -LiteralPath $resolved) {
        Assert-CleanTarget $resolved (Split-Path -Parent $resolved) (Split-Path -Parent (Split-Path -Parent $scratch))
        Remove-TreeWithoutFollowing (Get-Item -LiteralPath $resolved -Force)
    }
}

# The arguments of one printed `bukc authority grant` command, admitted only when
# they name exactly this program's manifest and Buk.Std packages. The compiler
# quotes a path with spaces (the harness's ConvertTo-GrantArguments tokenization).
function ConvertTo-AdmittedGrant([string] $Command, [string] $Manifest) {
    $tokens = @([regex]::Matches($Command, '"(?<quoted>[^"]*)"|(?<bare>[^\s"]+)') | ForEach-Object { if ($_.Groups['quoted'].Success) { $_.Groups['quoted'].Value } else { $_.Groups['bare'].Value } })
    if ($tokens.Count -lt 2 -or -not [string]::Equals([IO.Path]::GetFullPath($tokens[0]), $Manifest, [StringComparison]::OrdinalIgnoreCase) -or @($tokens | Select-Object -Skip 1 | Where-Object { $_ -cnotmatch '\ABuk\.Std\.[A-Za-z.]+\z' }).Count) {
        throw "refused grant command: bukc authority grant $Command"
    }
    return $tokens
}

# Discover exact requested Std scopes once per compiler/program without a root
# grant, then issue those grants for each frozen state. Every setup process is
# retained and counted in workflow totals; no confirming native build is hidden.
function Grant-Program($Program) {
    $manifest = Join-Path $Program.directory 'buk.toml'
    $id = "$($Program.name)-$compilerLabel-grant-r$round-" + [Guid]::NewGuid().ToString('N')
    $record = [ordered]@{ id = $id; program = $Program.name; compiler = $compilerLabel; profile = $compilerProfile; round = $round; state = $Program.state; validity = 'running'; failure = $null; invocations = @(); preservedGrants = [ordered]@{} }
    try {
        Assert-InputHashes $Program.frozenInputs[(Get-FixtureKey $Program)] (Get-ProgramInputHashes $Program) $id
        $environment = Get-BukEnvironment (Join-Path $scratch $id)
        $environment.BUK_CACHE_MAX_BYTES = '0'
        if (-not $Program.grantScopes.ContainsKey($compilerLabel)) {
            $grantDirectory = Join-Path $Program.directory '.buk'
            $evidenceDirectory = Join-Path $runDirectory "measurements/$id-grants"
            if (Test-Path -LiteralPath $grantDirectory) {
                foreach ($file in Get-ChildItem -LiteralPath $grantDirectory -File -Filter 'resolved-authority.*.grant.json') {
                    Assert-CleanTarget $file.FullName $grantDirectory (Split-Path -Parent $runDirectory)
                    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'linked root grant in benchmark fixture' }
                    $null = New-Item -ItemType Directory -Force -Path $evidenceDirectory
                    $record.preservedGrants[$file.Name] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                    Move-Item -LiteralPath $file.FullName -Destination (Join-Path $evidenceDirectory $file.Name)
                }
            }
            $arguments = @('build', $manifest, '--profile', $compilerProfile, '--out', (Join-Path $runDirectory "measurements/$id-out"))
            $probe = Invoke-Child $Bukc $arguments $Program.directory $environment
            $record.invocations += [ordered]@{ arguments = $arguments; environment = $environment; result = $probe }
            $commands = @([regex]::Matches($probe.stdout + $probe.stderr, 'run: bukc authority grant (?<rest>[^\r\n]+)') | ForEach-Object { $_.Groups['rest'].Value.Trim() } | Sort-Object -Unique)
            if (-not $commands.Count -and $probe.exitCode -ne 0) { throw "$($Program.name) does not build: $(($probe.stdout + $probe.stderr).Trim())" }
            $Program.grantScopes[$compilerLabel] = @(foreach ($command in $commands) { [ordered]@{ tokens = @(ConvertTo-AdmittedGrant $command $manifest) } })
        }
        $record.scopes = $Program.grantScopes[$compilerLabel]
        foreach ($scope in $record.scopes) {
            $arguments = @('authority', 'grant') + $scope.tokens
            $grant = Invoke-Child $Bukc $arguments $Program.directory $environment
            $record.invocations += [ordered]@{ arguments = $arguments; environment = $environment; result = $grant }
            if ($grant.exitCode -ne 0) { throw "grant for $($Program.name) failed: $($grant.stderr.Trim())" }
        }
        Assert-InputHashes $Program.frozenInputs[(Get-FixtureKey $Program)] (Get-ProgramInputHashes $Program) $id
        $record.validity = 'valid'
    }
    catch { $record.validity = 'invalid'; $record.failure = $_.Exception.Message; throw }
    finally {
        $setups.Add($record)
        $null = New-Item -ItemType Directory -Force -Path (Join-Path $runDirectory 'measurements')
        Write-ScaleJson (Join-Path $runDirectory "measurements/$id.invocation.json") $record
        Write-ScalePartialResults
    }
}

# Prepared Std (PERF-PRODUCTS-001 T2.4) as timed setup: `bukc prepare` publishes
# the program's Std closure (the run's lib copies) into the fresh private store,
# as `grants` does for lib, issuing each lib root's own PRJ032 grant first. Only
# exact grant commands for those lib manifests and Buk.Std packages are admitted.
function Publish-PreparedStd($Program, [string] $Cache) {
    $id = "$($Program.name)-$compilerLabel-prepare-r$round-" + [Guid]::NewGuid().ToString('N')
    $record = [ordered]@{ id = $id; program = $Program.name; compiler = $compilerLabel; profile = $compilerProfile; round = $round; state = $Program.state; validity = 'running'; failure = $null; invocations = @() }
    try {
        [string[]] $manifests = @(Get-DependencyClosure (Join-Path $Program.directory 'buk.toml'))
        $environment = Get-BukEnvironment $Cache
        for ($pass = 0; ; $pass++) {
            $arguments = @('prepare') + $manifests + @('--profile', $compilerProfile)
            $result = Invoke-Child $Bukc $arguments $Program.directory $environment
            $record.invocations += [ordered]@{ arguments = $arguments; environment = $environment; result = $result }
            if ($result.exitCode -eq 0) { break }
            $commands = @([regex]::Matches($result.stdout + $result.stderr, 'run: bukc authority grant (?<rest>[^\r\n]+)') | ForEach-Object { $_.Groups['rest'].Value.Trim() } | Sort-Object -Unique)
            if (-not $commands.Count -or $pass -ge $manifests.Count) { throw "prepare of $($Program.name)'s Std failed: $(($result.stdout + $result.stderr).Trim())" }
            foreach ($command in $commands) {
                $manifest = @($manifests | Where-Object { $command.StartsWith($_ + ' ', [StringComparison]::OrdinalIgnoreCase) -or $command.StartsWith('"' + $_ + '" ', [StringComparison]::OrdinalIgnoreCase) })
                if ($manifest.Count -ne 1) { throw "refused grant command: bukc authority grant $command" }
                $grantArguments = @('authority', 'grant') + @(ConvertTo-AdmittedGrant $command $manifest[0])
                $grant = Invoke-Child $Bukc $grantArguments $Program.directory $environment
                $record.invocations += [ordered]@{ arguments = $grantArguments; environment = $environment; result = $grant }
                if ($grant.exitCode -ne 0) { throw "grant for $($manifest[0]) failed: $($grant.stderr.Trim())" }
            }
        }
        $record.validity = 'valid'
    }
    catch { $record.validity = 'invalid'; $record.failure = $_.Exception.Message; throw }
    finally {
        $setups.Add($record)
        $null = New-Item -ItemType Directory -Force -Path (Join-Path $runDirectory 'measurements')
        Write-ScaleJson (Join-Path $runDirectory "measurements/$id.invocation.json") $record
        Write-ScalePartialResults
    }
}

# ---- Samples ----

# Native and retained edits use the same optional profiler command while keeping
# the current private environment and failed-invocation envelope.
function Invoke-Measurement($Program, [string] $Cache, $Sample, [string[]] $Arguments) {
    $tracePath = if ($Trace) { Join-Path $runDirectory "measurements/$($Sample.id).nettrace" } else { $null }
    $Sample.command = Get-BukMeasurementCommand $Bukc $Arguments $tracePath
    $Sample.profiled = $Sample.command.profiled
    $Sample.tracePath = $Sample.command.tracePath
    $Sample.command.environment = Get-BukEnvironment $Cache
    $Sample.route = $compilerRoute
    $Sample.invocation = Invoke-HostedChild $Sample.command.executable $Sample.command.arguments $Program.directory $Sample.command.environment $Sample
    if ($Sample.invocation.exitCode -eq 0) { Assert-BukMeasurementTrace $Sample.command }
    return $Sample.invocation
}

# Supplemental in-process edit comparison uses the admitted base grant and an independent
# cache/key. It never contributes to historical native/workflow ratios. Both edited
# snapshots must agree on identity, work and object bytes; the compiler checks object parity.
function Assert-SessionEditReport($Report) {
    $labels = @('cold-check', 'retained-repeat-check', 'explain-after-check', 'retained-repeat-explain', 'codegen-after-explain', 'retained-repeat-codegen', 'edited-snapshot', 'edited-fresh-codegen', 'edited-reused-codegen', 'edited-fresh-object', 'edited-reused-object', 'released')
    if ($Report.outcome -cne 'ok' -or ($Report.sessionOperations.label -join '|') -cne ($labels -join '|') -or @($Report.sessionOperations | Where-Object outcome -cne 'ok').Count) { throw 'session edit has incomplete successful operations' }
    $fresh = @($Report.sessionOperations | Where-Object label -ceq 'edited-fresh-codegen')[0]
    $reused = @($Report.sessionOperations | Where-Object label -ceq 'edited-reused-codegen')[0]
    if (-not $fresh.snapshotIdentity -or $fresh.snapshotIdentity -cne $reused.snapshotIdentity -or $fresh.snapshotIdentity -ceq $Report.sessionOperations[0].snapshotIdentity) { throw 'session edit snapshot identities disagree or source did not change' }
    if (($fresh.requestWork | ConvertTo-Json -Depth 8 -Compress) -cne ($reused.requestWork | ConvertTo-Json -Depth 8 -Compress)) { throw 'session edit request-work differs' }
    if ($Report.codegenIdentity -cnotmatch '^[0-9a-f]{64}$') { throw 'session edit has no matching object-content identity' }
}

function Measure-SessionEdit($Program, [int] $Round) {
    $id = "$($Program.name)-candidate-session-edit-r$Round"
    $directory = Join-Path $runDirectory 'measurements'
    $null = New-Item -ItemType Directory -Force -Path $directory
    $json = Join-Path $directory "$id.json"
    $sample = [ordered]@{ id = $id; program = $Program.name; round = $Round; profiled = [bool]$Trace; validity = 'running'; failure = $null; invocation = $null; fixtureHashesBefore = $null; authorityHashesBefore = $null; reportPath = $json }
    $cache = Join-Path $scratch "$id-cache"
    try {
        $sample.fixtureHashesBefore = Get-ProgramInputHashes $Program
        Assert-InputHashes $Program.frozenInputs['base'] $sample.fixtureHashesBefore $id
        $sample.authorityHashesBefore = Get-ProgramAuthorityHashes $Program
        if ($Program.PSObject.Properties['real']) {
            $changed = @($Program.privateFiles[$Round].Keys)
            if ($changed.Count -ne 1) { throw 'session edit requires one frozen private member' }
            $member = [IO.Path]::GetRelativePath($Program.directory, $changed[0]).Replace('\', '/')
            $relative = [IO.Path]::GetRelativePath((Join-Path $runDirectory 'programs'), $changed[0])
            $replacement = Join-Path $runDirectory "variants/$($Program.name)/private-r$Round/$relative"
        }
        else { $member = $Program.editPath; $replacement = Join-Path $Program.directory $Program.edits[$Round].replacement }
        $sample.replacementPath = $replacement
        $sample.replacementHashBefore = (Get-FileHash -LiteralPath $replacement -Algorithm SHA256).Hash.ToLowerInvariant()
        if (Test-Path -LiteralPath $json) { throw 'session sample path already exists' }
        $arguments = @('measure', 'session', (Join-Path $Program.directory 'buk.toml'), '--requests', '--edit-member', $member, '--edit-source', $replacement, '--out', $json)
        $null = Invoke-Measurement $Program $cache $sample $arguments
        if ($sample.invocation.exitCode -ne 0) { throw "session edit failed: $(($sample.invocation.stdout + $sample.invocation.stderr).Trim())" }
        $report = Get-Content -LiteralPath $json -Raw | ConvertFrom-Json -Depth 100
        Assert-SessionEditReport $report
        $sample.operations = $report.sessionOperations
        $sample.objectContentIdentity = $report.codegenIdentity
        $sample.fixtureHashesAfter = Get-ProgramInputHashes $Program
        Assert-InputHashes $sample.fixtureHashesBefore $sample.fixtureHashesAfter "$id source"
        $sample.authorityHashesAfter = Get-ProgramAuthorityHashes $Program
        Assert-InputHashes $sample.authorityHashesBefore $sample.authorityHashesAfter "$id authority"
        $sample.replacementHashAfter = (Get-FileHash -LiteralPath $replacement -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($sample.replacementHashBefore -cne $sample.replacementHashAfter) { throw 'session replacement changed during measurement' }
        $sample.validity = 'valid'
    }
    catch { $sample.validity = 'invalid'; $sample.failure = $_.Exception.Message; throw }
    finally {
        $sessionSamples.Add($sample)
        Write-ScaleJson (Join-Path $directory "$id.invocation.json") $sample
        Write-ScalePartialResults
        Remove-ScaleScratch $cache
    }
}

# Exclusive span times per phase group. The sf-* spans of the driver's consumer route
# also run inside compile-dependencies, including producer admission on cache
# hits. Name-aggregated phases have no owner scope, so these groups may overlap
# the inclusive dependency/root totals; they are never an exact wall-time split.
# Cold builds report dependency/root totals and linking only.
$PhaseGroups = [ordered]@{
    imports = @('sf-import-prepare', 'import-admission-miss', 'import-admission-hit', 'import-admission-shared-hit', 'import-parse',
        'import-library-environment', 'import-dependencies', 'import-load-closure', 'import-selection',
        'import-overlay', 'import-wire-closure', 'import-wire-merge', 'import-wire-hit', 'import-type-catalog',
        'import-declarations', 'import-generic-inventory')
    parse = @('sf-parse')
    bind = @('sf-bind')
    hir = @('sf-hir-lower', 'sf-hir-verify')
    mir = @('sf-mir-lower', 'sf-mir-instantiate', 'sf-mir-specialize', 'sf-mir-primitive', 'sf-mir-codegen-ready')
    projection = @('sf-projection', 'preliminary-projection', 'final-projection', 'package-interface-emit')
    codegen = @('source-free-abi-plan', 'llvm-emit')
    link = @('link-plan', 'link-verify', 'link-execute')
    render = @('render-hir', 'render-mir')
}

function Measure-BukNative($Program, [string] $Scenario, [string] $Cache, [int] $Round, $Sample) {
    $id = "$($Program.name)-$compilerLabel-$Scenario-r$Round"
    $evidenceDirectory = Join-Path $runDirectory 'measurements'
    $json = Join-Path $evidenceDirectory "$id.json"
    # Ordinary scenarios share their destination, so unchanged means the actual
    # executable is present. Diagnostic native measurements retain separate outputs.
    $out = Join-Path $evidenceDirectory $(if ($OrdinaryBuilds) { "$($Program.name)-$compilerLabel-r$Round-out" } else { "$id-out" })
    if ($OrdinaryBuilds -and $Scenario -ceq 'missing-output') {
        # Manifest names may differ from the benchmark label. Delete only the
        # observed executable inside this exact private output directory.
        foreach ($executable in Get-ChildItem -LiteralPath $out -File | Where-Object { $_.Extension -ceq '.exe' -or -not $_.Extension }) {
            if ([IO.Path]::GetDirectoryName($executable.FullName) -cne [IO.Path]::GetFullPath($out)) { throw 'missing-output escaped private output' }
            Remove-Item -LiteralPath $executable.FullName
        }
    }
    $arguments = if ($OrdinaryBuilds) {
        @('build', (Join-Path $Program.directory 'buk.toml'), '--out', $out, '--report', $json)
    } else {
        @('measure', 'native', (Join-Path $Program.directory 'buk.toml'), '--out', $json, '--build-out', $out)
    }
    $arguments += @('--profile', $compilerProfile)
    $run = Invoke-Measurement $Program $Cache $Sample $arguments
    if ($run.exitCode -ne 0) { throw "bukc measure failed for $id`: $(($run.stdout + $run.stderr).Trim())" }
    $compiler = Get-Content -LiteralPath $json -Raw | ConvertFrom-Json
    if ($compiler.profile -cne $compilerProfile) { throw "$id reported unexpected profile: $($compiler.profile)" }
    $Sample.counters = $compiler.counters
    $phases = [ordered]@{}
    foreach ($phase in $compiler.phases) { $phases[$phase.name] = [ordered]@{ inclusive = $phase.inclusiveMilliseconds; exclusive = $phase.exclusiveMilliseconds; allocated = $phase.allocatedBytes; calls = $phase.callCount } }
    $sum = { param($names) (@($names | Where-Object { $phases.Contains($_) } | ForEach-Object { $phases[$_].exclusive }) | Measure-Object -Sum).Sum }
    $dependencies = if ($phases.Contains('compile-dependencies')) { $phases['compile-dependencies'].inclusive } else { 0 }
    $root = if ($phases.Contains('compile-consumer')) { $phases['compile-consumer'].inclusive } else { 0 }
    $runtime = if ($compiler.runtimeWallMilliseconds) { $compiler.runtimeWallMilliseconds } else { 0 }
    # The compile excludes the program run that `measure native` appends.
    $compile = $run.milliseconds - $runtime
    $cacheHits = if ($phases.Contains('library-store-hit')) { $phases['library-store-hit'].calls } else { 0 }
    foreach ($field in ([ordered]@{ wallMilliseconds = $compile; hostWallMilliseconds = $run.milliseconds; hostProcessCpuMilliseconds = Get-CompilerProcessMeasure $run.processCpuMilliseconds; compilerWallMilliseconds = $compiler.wallMilliseconds; processCpuMilliseconds = $compiler.processCpuMilliseconds; gcAllocatedBytes = $compiler.gcAllocatedBytes; peakWorkingSetBytes = $compiler.peakWorkingSetBytes; runtimeWallMilliseconds = $runtime; phases = $phases; cacheHits = $cacheHits; rootMilliseconds = $root }).GetEnumerator()) { $Sample[$field.Key] = $field.Value }
    # A private Kernel edit leaves Kernel's image unchanged, so with early cutoff (decision
    # ECUT1) exactly Kernel misses and the root object hits; a historical baseline compiler
    # predates ECUT1 and recompiles Kernel and every dependent.
    $misses = if ($Scenario -ceq 'public-dependent' -or ($Scenario -ceq 'std-private-edit' -and $compilerLabel -cne 'candidate')) { $Program.publicAffected.Count } elseif ($Scenario -ceq 'std-private-edit') { 1 } else { -1 }
    Assert-CacheSplit $id $Scenario (@(Get-DependencyClosure (Join-Path $Program.directory 'buk.toml')).Count) $phases $misses $compilerRoute
    foreach ($counter in $compiler.counters) {
        if ($counter.value -gt 0 -and $counter.name -match '^(library|executable)-store-(publish-failed|rejected|disabled)') { throw "$id invalid cache outcome: $($counter.name)" }
    }
    Assert-ScenarioWork $id $Scenario $phases $compilerRoute -Candidate:($compilerLabel -ceq 'candidate')
    # A cold build compiles dependency libraries through the same sf-* spans, so it
    # carries only the groups that do not overlap compile-dependencies.
    $groups = [ordered]@{ dependencies = $dependencies }
    if ($Scenario -ceq 'cold') { $groups.link = & $sum $PhaseGroups.link }
    else {
        foreach ($group in $PhaseGroups.GetEnumerator()) { $groups[$group.Key] = & $sum $group.Value }
    }
    $executable = Get-ChildItem -LiteralPath $out -Filter '*.exe' -File | Select-Object -First 1
    if (-not $executable) { $executable = Get-ChildItem -LiteralPath $out -File | Where-Object { -not $_.Extension } | Select-Object -First 1 }
    $Sample.executable = $executable.FullName
    $check = if ($Program.PSObject.Properties['real']) { $null } else { Invoke-Child $executable.FullName @() $Program.directory $null }
    if ($check) { $Sample.checks += [ordered]@{ name = 'generated-model'; actual = $check } }
    $outputHashes = [ordered]@{}
    $outputSizes = [ordered]@{}
    $bkiContents = [ordered]@{}
    $Sample.outputHashes = $outputHashes
    $Sample.bkiContents = $bkiContents
    foreach ($path in $(if ($OrdinaryBuilds) { @() } else { @("$id.raw.ll", "$id.optimized.ll") })) {
        $file = Get-Item -LiteralPath (Join-Path $evidenceDirectory $path)
        if ($file.Length -le 0) { throw "$id missing LLVM evidence: $path" }
    }
    $inspectionFiles = if ($OrdinaryBuilds) { @() } else { @(Get-Item -LiteralPath (Join-Path $evidenceDirectory "$id.raw.ll"), (Join-Path $evidenceDirectory "$id.optimized.ll")) }
    foreach ($file in @(Get-ChildItem -LiteralPath $out -File) + $inspectionFiles) {
        if ($file.Extension -ceq '.bki') { $bkiContents[$file.Name] = Get-BkiContent ([IO.File]::ReadAllBytes($file.FullName)) }
        $outputHashes[$file.Name.Replace($id, 'program')] = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
        $outputSizes[$file.Name.Replace($id, 'program')] = $file.Length
    }
    return [ordered]@{
        program = $Program.name; language = 'buk'; tool = "bukc-$compilerLabel"; profile = $compilerProfile; codegenIdentity = $compiler.codegenIdentity; scenario = $Scenario; round = $Round; outputHashes = $outputHashes; outputSizes = $outputSizes; bkiContents = $bkiContents; startedUtc = $run.startedUtc; completedUtc = $run.completedUtc
        runtimeWallMilliseconds = $runtime; wallMilliseconds = $compile; hostWallMilliseconds = $run.milliseconds; compilerWallMilliseconds = $compiler.wallMilliseconds
        processCpuMilliseconds = $compiler.processCpuMilliseconds; gcAllocatedBytes = $compiler.gcAllocatedBytes; peakWorkingSetBytes = $compiler.peakWorkingSetBytes
        estimatedManagedLiveBytes = Get-OptionalTelemetry $compiler 'estimatedManagedLiveBytes'; workingSetBytes = Get-OptionalTelemetry $compiler 'workingSetBytes'; privateMemoryBytes = Get-OptionalTelemetry $compiler 'privateMemoryBytes'
        operation = if ($OrdinaryBuilds) { 'ordinary-build' } else { 'diagnostic-native' }; operationId = Get-OptionalTelemetry $compiler 'operationId'
        jitCompiledMethods = Get-OptionalTelemetry $compiler 'jitCompiledMethods'; jitMilliseconds = Get-OptionalTelemetry $compiler 'jitMilliseconds'
        gcGen0Collections = Get-OptionalTelemetry $compiler 'gcGen0Collections'; gcGen1Collections = Get-OptionalTelemetry $compiler 'gcGen1Collections'; gcGen2Collections = Get-OptionalTelemetry $compiler 'gcGen2Collections'; gcPauseMilliseconds = Get-OptionalTelemetry $compiler 'gcPauseMilliseconds'
        rootMilliseconds = $root; exitCode = if ($check) { $check.exitCode } else { $null }; stdout = if ($check) { $check.stdout } else { $null }; stderr = if ($check) { $check.stderr } else { $null }
        phaseSplitExact = $false; groups = $groups; phases = $phases; cacheHits = $cacheHits
    }
}

function Measure-Buk($Program, [string] $Scenario, [string] $Cache, [int] $Round) {
    $id = "$($Program.name)-$compilerLabel-$Scenario-r$Round"
    $evidenceDirectory = Join-Path $runDirectory 'measurements'
    $null = New-Item -ItemType Directory -Force -Path $evidenceDirectory
    $state = if ($Program.PSObject.Properties['real'] -or $Scenario -ceq 'edit') { Get-FixtureKey $Program } else { 'base' }
    $sample = [ordered]@{ id = $id; program = $Program.name; language = 'buk'; tool = "bukc-$compilerLabel"; profile = $compilerProfile; scenario = $Scenario; round = $Round; profiled = [bool]($Trace -and $Scenario -cne 'inspection'); cpuBasis = if ($Scenario -ceq 'inspection') { if ($compilerRoute -ceq 'direct') { 'whole child process' } else { 'client only: the compiler CPU and peak are not observed (null)' } } elseif ($compilerRoute -ceq 'direct') { 'NativeBuild.reportBuild interval; hostProcessCpuMilliseconds also retained' } else { 'NativeBuild.reportBuild interval; hostProcessCpuMilliseconds null (client only)' }; validity = 'running'; failure = $null; invocation = $null; fixtureState = $state; editIdentity = $(if ($state -cne 'base') { $Program.editIdentity } else { $null }); fixtureHashesBefore = $null; fixtureHashesAfter = $null; authorityHashesBefore = $null; authorityHashesAfter = $null; outputHashes = [ordered]@{}; bkiContents = [ordered]@{}; checks = @(); phaseSplitExact = $false }
    try {
        $sample.fixtureHashesBefore = Get-ProgramInputHashes $Program
        Assert-InputHashes $Program.frozenInputs[$state] $sample.fixtureHashesBefore $id
        $sample.authorityHashesBefore = Get-ProgramAuthorityHashes $Program
        if ($Scenario -ceq 'inspection') {
            $sample.route = $compilerRoute
            $run = Invoke-HostedChild $Bukc @('facts', 'check', (Join-Path $Program.directory 'buk.toml')) $Program.directory (Get-BukEnvironment $Cache) $sample
            $sample.invocation = $run
            $sample.wallMilliseconds = $run.milliseconds
            $sample.processCpuMilliseconds = Get-CompilerProcessMeasure $run.processCpuMilliseconds
            $sample.hostProcessCpuMilliseconds = Get-CompilerProcessMeasure $run.processCpuMilliseconds
            $sample.peakWorkingSetBytes = Get-CompilerProcessMeasure $run.peakWorkingSetBytes
            $sample.gcAllocatedBytes = $null
            $sample.rootMilliseconds = $null
            $sample.groups = [ordered]@{}
            $sample.phases = [ordered]@{}
            [IO.File]::WriteAllText((Join-Path $evidenceDirectory "$id.facts.json"), $run.stdout, $utf8)
            if ($run.exitCode -ne 0 -or $run.stderr) { throw "$id inspection failed: $($run.stderr)" }
            $report = $run.stdout | ConvertFrom-Json -Depth 100
            if (@($report.diagnostics | Where-Object { $_.severity -ceq 'error' }).Count -or -not @($report.facts | Where-Object { $_.kind -ceq 'check' }).Count) { throw "$id has no successful check fact" }
            $sample.report = $report
            $sample.outputHashes['facts.json'] = (Get-FileHash -LiteralPath (Join-Path $evidenceDirectory "$id.facts.json") -Algorithm SHA256).Hash.ToLowerInvariant()
        }
        else {
            $native = Measure-BukNative $Program $Scenario $Cache $Round $sample
            foreach ($field in $native.GetEnumerator()) { $sample[$field.Key] = $field.Value }
            if ($Program.PSObject.Properties['real']) { Assert-DogfoodOutput $Program $sample }
            else { Assert-Output $Program $sample -Edited:($Scenario -ceq 'edit') }
        }
        $sample.fixtureHashesAfter = Get-ProgramInputHashes $Program
        Assert-InputHashes $Program.frozenInputs[$state] $sample.fixtureHashesAfter $id
        $sample.authorityHashesAfter = Get-ProgramAuthorityHashes $Program
        Assert-InputHashes $sample.authorityHashesBefore $sample.authorityHashesAfter "$id authority"
        $sample.validity = 'valid'
        return $sample
    }
    catch { $sample.validity = 'invalid'; $sample.failure = $_.Exception.Message; throw }
    finally {
        $samples.Add($sample)
        Write-ScaleJson (Join-Path $evidenceDirectory "$id.invocation.json") $sample
        Write-ScalePartialResults
    }
}

function Measure-Cargo($Program, [string] $Scenario, [string[]] $Arguments, [string] $Target, [int] $Round, [switch] $Run) {
    $id = "$($Program.name)-cargo-$Scenario-r$Round"
    $state = if ($Scenario -cin @('edit', 'check-edit')) { Get-FixtureKey $Program } else { 'base' }
    $sample = [ordered]@{ id = $id; program = $Program.name; language = 'rust'; tool = "cargo $($Arguments[0])"; scenario = $Scenario; round = $Round; profiled = $false; cpuBasis = 'whole cargo process (descendant rustc excluded)'; validity = 'running'; failure = $null; invocation = $null; checks = @(); fixtureState = $state; editIdentity = $(if ($state -cne 'base') { $Program.editIdentity } else { $null }); fixtureHashesBefore = $null; fixtureHashesAfter = $null; exitCode = $null; stdout = $null; stderr = $null }
    try {
        $sample.fixtureHashesBefore = Get-ProgramInputHashes $Program
        Assert-InputHashes $Program.frozenInputs[$state] $sample.fixtureHashesBefore $id
        $environment = @{} + $rust.environment
        $environment.CARGO_TARGET_DIR = $Target
        $environment.CARGO_INCREMENTAL = '1'
        $build = Invoke-Child 'cargo' $Arguments $Program.directory $environment
        $sample.invocation = $build
        foreach ($field in @('processCpuMilliseconds', 'peakWorkingSetBytes')) { $sample[$field] = $build.$field }
        $sample.hostProcessCpuMilliseconds = $build.processCpuMilliseconds
        $sample.wallMilliseconds = $build.milliseconds
        if ($build.exitCode -ne 0) { throw "cargo $($Arguments -join ' ') failed for $($Program.name): $($build.stderr.Trim())" }
        if ($Run) {
            $check = Invoke-Child (Join-Path $Target ('debug/scale_program' + $(if ($IsWindows) { '.exe' } else { '' }))) @() $Program.directory $null
            $sample.checks += [ordered]@{ name = 'generated-model'; actual = $check }
            $sample.exitCode = $check.exitCode
            $sample.stdout = $check.stdout
            $sample.stderr = $check.stderr
            Assert-Output $Program $sample -Edited:($state -cne 'base')
        }
        $sample.fixtureHashesAfter = Get-ProgramInputHashes $Program
        Assert-InputHashes $Program.frozenInputs[$state] $sample.fixtureHashesAfter $id
        $sample.validity = 'valid'
        return $sample
    }
    catch { $sample.validity = 'invalid'; $sample.failure = $_.Exception.Message; throw }
    finally {
        $samples.Add($sample)
        Write-ScaleJson (Join-Path $runDirectory "measurements/$id.invocation.json") $sample
        Write-ScalePartialResults
    }
}

function Assert-Output($Program, $Sample, [switch] $Edited) {
    if ($null -eq $Sample.exitCode) { return }
    if ($Sample.stderr) { throw "$($Program.name) $($Sample.scenario) wrote stderr: $($Sample.stderr)" }
    $stdout = if ($Edited) { $Program.edits[$Program.round].expectedStdout } else { $Program.expectedStdout }
    $exit = if ($Edited) { $Program.edits[$Program.round].expectedExit } else { $Program.expectedExit }
    $actual = $Sample.stdout.Replace("`r`n", "`n")
    if ($null -ne $stdout -and $actual -cne $stdout) { throw "$($Program.name) $($Sample.scenario) printed '$($actual.Trim())', expected '$($stdout.Trim())'" }
    if ($null -ne $exit -and $Sample.exitCode -ne $exit) { throw "$($Program.name) $($Sample.scenario) exited $($Sample.exitCode), expected $exit" }
}

# ---- Pathology fixtures ----

# The source of one function of $Count `let` statements; it returns 42. The
# chained shape makes every local read the previous one (`v{i} = v{i-1} + 1`); the
# independent shape binds each local to a small literal (`v{i} = i % 100`).
function Get-StatementsProgram([int] $Count, [string] $Shape) {
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append("module Main;`n`nexport func Main(): i32`n{`n")
    $last = $Count - 1
    switch -CaseSensitive ($Shape) {
        'chained' {
            $null = $builder.Append("    let v0: i32 = 0;`n")
            for ($index = 1; $index -lt $Count; $index++) { $null = $builder.Append("    let v$($index): i32 = v$($index - 1) + 1;`n") }
            $null = $builder.Append("    return v$last - $last + 42;`n}`n")
        }
        'independent' {
            for ($index = 0; $index -lt $Count; $index++) { $null = $builder.Append("    let v$($index): i32 = $($index % 100);`n") }
            $null = $builder.Append("    return v$last - $($last % 100) + 42;`n}`n")
        }
        'chained-generic' { return Get-ChainedGenericProgram $Count }
        default { throw "unknown statement shape '$Shape'" }
    }
    return $builder.ToString()
}

# The chained generic shape of PERF-REDUNDANT-001's final review (ADV-1 F1): a
# generic body with a `use` owner, a fixed array, $Count chained `let`s where every
# 100th calls a panic-capable interface method, a `defer` every 250th and a scoped
# closure at the end. Every step adds one, so the result is 42.
function Get-ChainedGenericProgram([int] $Count) {
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append("module Main;`n`ninterface Step { func Next(self, value: i32): i32; }`nstruct Counter { Limit: i32; }`n")
    $null = $builder.Append("conform Counter to Step { func Next(self, value: i32): i32 { if value > self.Limit { panic; } return value + 1; } }`n")
    $null = $builder.Append("@must_drop struct Res { Value: i32; @cleanup func Close(take self) { return; } }`nfunc Note(value: i32) { return; }`n`n")
    $null = $builder.Append("func Run[T](s: T): i32 requires T: Step`n{`n    use r = Res { Value: 1 };`n    var a: [i32; 4] = [0; 4];`n    let v0: i32 = r.Value - 1;`n")
    for ($index = 1; $index -lt $Count; $index++) {
        $value = if ($index % 100 -eq 0) { "s.Next(v$($index - 1))" } else { "v$($index - 1) + 1" }
        $null = $builder.Append("    let v$($index): i32 = $value;`n")
        if ($index % 250 -eq 0) { $null = $builder.Append("    defer { Note(v$index); }`n") }
    }
    $last = $Count - 1
    $null = $builder.Append("    a[1] = v$last;`n    let read: scoped func(): i32 = || a[1];`n    return read() - $last + 42;`n}`n`n")
    $null = $builder.Append("export func Main(): i32 { return Run(Counter { Limit: 1000000000 }); }`n")
    return $builder.ToString()
}

# The plan's M5 fixtures: the one-line `[42; 4096]` program of BackendTests'
# repeat test (length 4096, item 42) and, per statement count, one chained, one
# independent and one chained generic function. None depends on Std, so none needs a grant.
function New-PathologyPrograms {
    $sources = [ordered]@{
        'repeat-4096' = 'module Main; struct Cell { Value: i32; } export func Main(): i32 { let bytes: [u8; 4096] = [42; 4096]; let integers: [i32; 4096] = [42; 4096]; let nested: [[i32; 2]; 3] = [[42; 2]; 3]; let cells: [Cell; 3] = [Cell { Value: 42 }; 3]; if bytes[4095] != 42 { return 1; } if integers[4095] != 42 { return 2; } if nested[2][1] != 42 { return 3; } if cells[2].Value != 42 { return 4; } return 42; }'
    }
    $shapes = @{ 'repeat-4096' = $null }; $counts = @{ 'repeat-4096' = $null }
    foreach ($shape in @('chained', 'independent', 'chained-generic')) {
        foreach ($count in @($PathologyStatements | Sort-Object -Unique)) {
            $name = "$shape-$count"
            $sources[$name] = Get-StatementsProgram $count $shape
            $shapes[$name] = $shape; $counts[$name] = $count
        }
    }
    foreach ($name in $sources.Keys) {
        $directory = Join-Path $runDirectory "programs/pathology/$name"
        $null = New-Item -ItemType Directory -Force -Path (Join-Path $directory 'src')
        [IO.File]::WriteAllText((Join-Path $directory 'buk.toml'), "[package]`nname = `"pathology`"`nkind = `"executable`"`nroot = `"src`"`nentry = `"src/main.buk`"`n", $utf8)
        [IO.File]::WriteAllText((Join-Path $directory 'src/main.buk'), $sources[$name], $utf8)
        [pscustomobject]@{
            name = $name; directory = $directory; language = 'buk'; shape = $shapes[$name]; statements = $counts[$name]; dimensions = $null
            sourceSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($sources[$name]))).ToLowerInvariant()
        }
    }
}

# Requested view results are source dimensions. Only the production input observer
# can establish materialized loan counts and simultaneous liveness.
function Get-BorrowWorkloadSource([ValidateSet('loans-live', 'loans-sequential', 'loans-disjoint', 'summary-ring', 'summary-chain')] [string] $Shape, [ValidateRange(0, 1024)] [int] $Count) {
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append("// corpus: check`nmodule Main;`nview struct BorrowScaleView { Value: i32; }`n")
    if ($Shape.StartsWith('loans-', [StringComparison]::Ordinal)) {
        $null = $builder.Append("struct Cell { Value: i32; }`nfunc Borrow(source: Cell): BorrowScaleView [borrows(result, source)] { return BorrowScaleView { Value: source.Value }; }`n")
        $null = $builder.Append("export func Main(): i32`n{`n    var total: i32 = 0;`n")
        if ($Shape -cne 'loans-disjoint') { $null = $builder.Append("    let cell = Cell { Value: 42 };`n") }
        for ($index = 0; $index -lt $Count; $index++) {
            $cell = if ($Shape -ceq 'loans-disjoint') { "cell$index" } else { 'cell' }
            if ($Shape -ceq 'loans-disjoint') { $null = $builder.Append("    let $cell = Cell { Value: 42 };`n") }
            $null = $builder.Append("    let view$index = Borrow($cell);`n")
            if ($Shape -ceq 'loans-sequential') { $null = $builder.Append("    total = total + view$index.Value;`n") }
        }
        if ($Shape -cne 'loans-sequential') {
            for ($index = 0; $index -lt $Count; $index++) { $null = $builder.Append("    total = total + view$index.Value;`n") }
        }
        $null = $builder.Append("    return total - $($Count * 42) + 42;`n}`n")
    }
    else {
        if ($Count -lt 1 -or $Count -gt 128) { throw 'summary member count must be 1..128' }
        for ($index = 0; $index -lt $Count; $index++) {
            $source = if ($index % 2 -eq 0) { 'left' } else { 'right' }
            $next = ($index + 1) % $Count
            $tail = if ($Shape -ceq 'summary-chain' -and $index -eq $Count - 1) { "return $source;" } else { "return Node$next(left, right, n - 1);" }
            $null = $builder.Append("func Node$index(left: BorrowScaleView, right: BorrowScaleView, n: i32): BorrowScaleView { if n <= 0 { return $source; } $tail }`n")
        }
        $null = $builder.Append("export func Main(): i32 { let value = BorrowScaleView { Value: 42 }; return Node0(value, value, $Count).Value; }`n")
    }
    return $builder.ToString()
}

function New-BorrowPrograms {
    foreach ($shape in @('loans-live', 'loans-sequential', 'loans-disjoint', 'summary-ring', 'summary-chain')) {
        $sizes = if ($shape.StartsWith('loans-', [StringComparison]::Ordinal)) { $LoanCounts } else { $SummaryMembers }
        foreach ($count in $sizes | Sort-Object -Unique) {
            $name = "$shape-$count"
            $source = Get-BorrowWorkloadSource $shape $count
            $directory = Join-Path $runDirectory "programs/borrow/$name"
            $null = New-Item -ItemType Directory -Force -Path (Join-Path $directory 'src')
            [IO.File]::WriteAllText((Join-Path $directory 'buk.toml'), "[package]`nname = `"borrow-scale`"`nkind = `"executable`"`nroot = `"src`"`nentry = `"src/main.buk`"`n", $utf8)
            [IO.File]::WriteAllText((Join-Path $directory 'src/main.buk'), $source, $utf8)
            [pscustomobject]@{
                name = $name; directory = $directory; language = 'buk'; shape = $null; statements = $null
                dimensions = [ordered]@{ shape = $shape; requestedCount = $count; countBasis = if ($shape.StartsWith('loans-', [StringComparison]::Ordinal)) { 'source view results; materialized input counts require production observer' } else { 'source declarations; actual summary SCC histogram in compiler counters' } }
                sourceSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($source))).ToLowerInvariant()
            }
        }
    }
}

# The least-squares slope of log(y) over log(x): the growth exponent of y in x. Null
# without two distinct positive x values; points with a non-positive y are skipped.
function Get-GrowthExponent([double[]] $X, [double[]] $Y) {
    $points = @(for ($index = 0; $index -lt $X.Count; $index++) { if ($X[$index] -gt 0 -and $Y[$index] -gt 0) { , @([Math]::Log($X[$index]), [Math]::Log($Y[$index])) } })
    if (@($points | ForEach-Object { $_[0] } | Sort-Object -Unique).Count -lt 2) { return $null }
    $meanX = ($points | ForEach-Object { $_[0] } | Measure-Object -Average).Average
    $meanY = ($points | ForEach-Object { $_[1] } | Measure-Object -Average).Average
    $covariance = 0.0; $variance = 0.0
    foreach ($point in $points) { $covariance += ($point[0] - $meanX) * ($point[1] - $meanY); $variance += ($point[0] - $meanX) * ($point[0] - $meanX) }
    return $covariance / $variance
}

# Growth per statement shape and compiler over the counts whose every sample built
# and ran (`ok`): wall time and each exclusive phase span against the count. Every
# shape the pathology cells carry is fitted (the generator's shapes, in fixture
# order), so a newly generated shape cannot be left without a fit.
function Get-PathologyGrowthFits([object[]] $Cells) {
    foreach ($shape in @($Cells | Where-Object { $_.shape } | ForEach-Object { $_.shape } | Select-Object -Unique)) {
        foreach ($tool in @($Cells | Where-Object { $_.shape -ceq $shape } | ForEach-Object { $_.tool } | Sort-Object -Unique)) {
            $series = @($Cells | Where-Object { $_.shape -ceq $shape -and $_.tool -ceq $tool -and -not @($_.outcomes | Where-Object { $_ -cne 'ok' }).Count } | Sort-Object { $_.statements })
            if (@($series | ForEach-Object { $_.statements } | Sort-Object -Unique).Count -lt 2) { continue }
            $counts = @($series | ForEach-Object { [double]$_.statements })
            $phases = [ordered]@{}; $largest = [ordered]@{}
            foreach ($name in @($series | ForEach-Object { $_.medianExclusivePhaseMilliseconds.Keys } | Sort-Object -Unique)) {
                $spans = @($series | ForEach-Object { if ($_.medianExclusivePhaseMilliseconds.Contains($name)) { [double]$_.medianExclusivePhaseMilliseconds[$name] } else { 0.0 } })
                $phases[$name] = Get-GrowthExponent $counts $spans
                $largest[$name] = ($spans | Measure-Object -Maximum).Maximum
            }
            [ordered]@{ shape = $shape; tool = $tool; statements = @($series | ForEach-Object { $_.statements }); wallExponent = Get-GrowthExponent $counts @($series | ForEach-Object { [double]$_.medianMilliseconds }); phaseExponents = $phases; phaseLargestMilliseconds = $largest }
        }
    }
}

# Classifies one pathology build: a timeout, a compiler crash (any exit other than
# 0 or 1), a compile error (exit 1), or a built program that must exit 42.
function Get-PathologyOutcome($Build, $Run) {
    if ($Build.timedOut) { return 'timeout' }
    if ($Build.exitCode -eq 1) { return 'compile-error' }
    if ($Build.exitCode -ne 0) { return 'crash' }
    if (-not $Run) { return 'no-executable' }
    if ($Run.timedOut) { return 'run-timeout' }
    if ($Run.exitCode -ne 42) { return 'wrong-exit' }
    return 'ok'
}

# One cold ordinary build of a fixture (private cache) and, when it builds, one run.
# The outcome is reported, never thrown: the fixtures exist to expose failures.
function Measure-Pathology($Fixture, [int] $Round) {
    $id = "pathology-$($Fixture.name)-$compilerLabel-r$Round"
    $directory = Join-Path $runDirectory 'measurements'
    $null = New-Item -ItemType Directory -Force -Path $directory
    $json = Join-Path $directory "$id.json"
    $out = Join-Path $directory "$id-out"
    $cache = Join-Path $scratch "$id-cache"
    $sample = [ordered]@{ id = $id; fixture = $Fixture.name; shape = $Fixture.shape; statements = $Fixture.statements; dimensions = $Fixture.dimensions; sourceSha256 = $Fixture.sourceSha256; tool = "bukc-$compilerLabel"; profile = $compilerProfile; round = $Round; validity = 'running'; failure = $null; outcome = $null }
    try {
        $sample.fixtureHashesBefore = Get-ProgramInputHashes $Fixture
        Assert-InputHashes $Fixture.frozenInputs $sample.fixtureHashesBefore $id
        $arguments = @('build', (Join-Path $Fixture.directory 'buk.toml'), '--out', $out, '--report', $json, '--profile', $compilerProfile)
        $build = Invoke-Child $Bukc $arguments $Fixture.directory (Get-BukEnvironment $cache) @() $PathologyTimeoutSeconds
        $sample.arguments = $arguments
        $sample.wallMilliseconds = $build.milliseconds
        $sample.processCpuMilliseconds = Get-CompilerProcessMeasure $build.processCpuMilliseconds
        $sample.peakWorkingSetBytes = Get-CompilerProcessMeasure $build.peakWorkingSetBytes
        $sample.cpuBasis = if ($compilerRoute -ceq 'direct') { 'whole child process' } else { 'client only: the compiler CPU and peak are not observed (null)' }
        $sample.compileExitCode = $build.exitCode
        $sample.timedOut = $build.timedOut
        $sample.stderr = if ($build.stderr.Length -gt 4000) { $build.stderr.Substring(0, 4000) } else { $build.stderr }
        $sample.rawStreams = [ordered]@{}
        foreach ($stream in @('stdout', 'stderr')) {
            $path = Join-Path $directory "$id.$stream.log"
            [IO.File]::WriteAllText($path, $build.$stream, $utf8)
            $sample.rawStreams[$stream] = [ordered]@{ path = "measurements/$id.$stream.log"; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
        }
        $sample.report = $null
        if (-not $build.timedOut -and (Test-Path -LiteralPath $json -PathType Leaf)) {
            $report = Get-Content -LiteralPath $json -Raw | ConvertFrom-Json
            $phases = [ordered]@{}
            foreach ($phase in $report.phases) { $phases[$phase.name] = [ordered]@{ inclusive = $phase.inclusiveMilliseconds; exclusive = $phase.exclusiveMilliseconds; calls = $phase.callCount } }
            $sample.report = [ordered]@{
                outcome = $report.outcome; compilerWallMilliseconds = $report.wallMilliseconds; gcAllocatedBytes = $report.gcAllocatedBytes
                processCpuMilliseconds = Get-OptionalTelemetry $report 'processCpuMilliseconds'; peakWorkingSetBytes = Get-OptionalTelemetry $report 'peakWorkingSetBytes'
                estimatedManagedLiveBytes = Get-OptionalTelemetry $report 'estimatedManagedLiveBytes'; workingSetBytes = Get-OptionalTelemetry $report 'workingSetBytes'; privateMemoryBytes = Get-OptionalTelemetry $report 'privateMemoryBytes'
                counters = Get-OptionalTelemetry $report 'counters'
                jitCompiledMethods = Get-OptionalTelemetry $report 'jitCompiledMethods'; jitMilliseconds = Get-OptionalTelemetry $report 'jitMilliseconds'
                gcGen0Collections = Get-OptionalTelemetry $report 'gcGen0Collections'; gcGen1Collections = Get-OptionalTelemetry $report 'gcGen1Collections'; gcGen2Collections = Get-OptionalTelemetry $report 'gcGen2Collections'; gcPauseMilliseconds = Get-OptionalTelemetry $report 'gcPauseMilliseconds'
                phases = $phases
            }
            if ($null -ne $sample.report.processCpuMilliseconds -and $null -ne $sample.report.peakWorkingSetBytes) {
                $sample.processCpuMilliseconds = $sample.report.processCpuMilliseconds
                $sample.peakWorkingSetBytes = $sample.report.peakWorkingSetBytes
                $sample.cpuBasis = 'compiler-reported process CPU delta and process-lifetime peak working set'
            }
        }
        $run = $null
        if ($build.exitCode -eq 0 -and -not $build.timedOut -and (Test-Path -LiteralPath $out)) {
            $executable = @(Get-ChildItem -LiteralPath $out -File | Where-Object { $_.Extension -ceq '.exe' -or -not $_.Extension } | Select-Object -First 1)
            if ($executable.Count) { $run = Invoke-Child $executable[0].FullName @() $Fixture.directory $null @() 60 }
        }
        $sample.runExitCode = if ($run) { $run.exitCode } else { $null }
        $sample.runtimeWallMilliseconds = if ($run) { $run.milliseconds } else { $null }
        $sample.outcome = Get-PathologyOutcome $build $run
        $sample.fixtureHashesAfter = Get-ProgramInputHashes $Fixture
        Assert-InputHashes $Fixture.frozenInputs $sample.fixtureHashesAfter $id
        $sample.validity = 'valid'
    }
    catch { $sample.validity = 'invalid'; $sample.failure = $_.Exception.Message; throw }
    finally {
        $pathologySamples.Add($sample)
        Write-ScaleJson (Join-Path $directory "$id.invocation.json") $sample
        Write-ScalePartialResults
        Remove-ScaleScratch $cache
    }
}

# ---- Run ----

# A speedup only between two observed values of the same basis (a null value is a
# client-only measurement, never comparable with a compiler's).
function Get-Ratio($Baseline, $Candidate) {
    if ($null -eq $Baseline -or $null -eq $Candidate -or $Candidate -le 0) { return $null }
    return $Baseline / $Candidate
}

function Get-Median([double[]] $Values) {
    $sorted = @($Values | Sort-Object)
    if (-not $sorted.Count) { return $null }
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

# Historical compiler reports predate optional host telemetry. Preserve their
# absence as null; they are external benchmark inputs, not current-tree evidence.
function Get-OptionalTelemetry($Report, [string] $Name) {
    if ($Report -is [Collections.IDictionary]) {
        if ($Report.Contains($Name)) { return $Report[$Name] }
        return $null
    }
    $property = $Report.PSObject.Properties[$Name]
    if ($property) { return $property.Value }
    return $null
}

# A missing observation makes the summary incomplete. It cannot disappear into
# a median of fewer samples or be converted to a zero-footprint observation.
function Get-TelemetrySummary([object[]] $Samples, [string] $Name) {
    $values = @(foreach ($sample in $Samples) { $value = Get-OptionalTelemetry $sample $Name; if ($null -ne $value) { $value } })
    $complete = $Samples.Count -gt 0 -and $values.Count -eq $Samples.Count
    return [ordered]@{ samples = $Samples.Count; observed = $values.Count; complete = $complete; median = if ($complete) { Get-Median $values } else { $null }; minimum = if ($complete) { ($values | Measure-Object -Minimum).Minimum } else { $null }; maximum = if ($complete) { ($values | Measure-Object -Maximum).Maximum } else { $null } }
}

# The actual dogfood/generated cell projection shares the same complete-or-missing
# telemetry owner as cold borrow/pathology; raw samples and route bases stay intact.
function Get-ScaleCells([object[]] $Programs, [object[]] $Samples) {
    foreach ($program in $Programs) {
      foreach ($tool in @($Samples | Where-Object { $_.program -ceq $program.name } | ForEach-Object { $_.tool } | Sort-Object -Unique)) {
        foreach ($scenario in Get-Scenarios) {
            $group = @($Samples | Where-Object { $_.program -ceq $program.name -and $_.scenario -ceq $scenario -and $_.tool -ceq $tool })
            if (-not $group.Count) { continue }
            $cell = [ordered]@{
                program = $program.name; language = $program.language; lines = $program.lines; modules = $program.modules; scenario = $scenario; tool = $group[0].tool; samples = $group.Count
                medianMilliseconds = Get-Median @($group | ForEach-Object { $_.wallMilliseconds })
                minMilliseconds = (@($group | ForEach-Object { $_.wallMilliseconds }) | Measure-Object -Minimum).Minimum
                maxMilliseconds = (@($group | ForEach-Object { $_.wallMilliseconds }) | Measure-Object -Maximum).Maximum
                telemetry = [ordered]@{}
                profiled = [bool]$group[0].profiled; cpuBasis = $group[0].cpuBasis
            }
            foreach ($field in @('processCpuMilliseconds', 'hostProcessCpuMilliseconds', 'peakWorkingSetBytes')) {
                $summary = Get-TelemetrySummary $group $field
                $cell.telemetry[$field] = $summary
                $cell["median$($field.Substring(0, 1).ToUpperInvariant())$($field.Substring(1))"] = $summary.median
            }
            if ($program.language -ceq 'buk' -and $scenario -cne 'inspection') {
                $cell.telemetry.gcAllocatedBytes = Get-TelemetrySummary $group 'gcAllocatedBytes'
                $cell.medianAllocatedBytes = $cell.telemetry.gcAllocatedBytes.median
                foreach ($field in @('estimatedManagedLiveBytes', 'workingSetBytes', 'privateMemoryBytes', 'jitCompiledMethods', 'jitMilliseconds', 'gcGen0Collections', 'gcGen1Collections', 'gcGen2Collections', 'gcPauseMilliseconds')) {
                    $summary = Get-TelemetrySummary $group $field
                    $cell.telemetry[$field] = $summary
                    $cell["median$field"] = $summary.median
                }
                $cell.medianRootMilliseconds = Get-Median @($group | ForEach-Object { $_.rootMilliseconds })
                $cell.medianGroups = [ordered]@{}
                $cell.phaseSplitExact = $false
                foreach ($name in $group[0].groups.Keys) { $cell.medianGroups[$name] = Get-Median @($group | ForEach-Object { $_.groups[$name] }) }
            }
            if ($program.PSObject.Properties['real']) { $cell.stdPackages = $program.stdPackages; $cell.stdLines = $program.stdLines }
            $cell
        }
      }
    }
}

function Assert-ColdFixtureRoute([string[]] $Selected, [bool] $Hosted, [bool] $Profiled) {
    if (@($Selected | Where-Object { $_ -cin @('pathology', 'borrow') }).Count -and ($Hosted -or $Profiled)) {
        throw 'pathology/borrow fixtures support cold one-shot scale only; use measure -Trace for a separate diagnostic trace'
    }
}

function Assert-OrdinaryBuildCompilers($Compilers, [string] $Directory) {
    foreach ($compiler in $Compilers) {
        # A setup probe: one-shot on every route, -ViaHost included.
        $help = Invoke-Child $compiler.path @('help') $Directory @{ BUK_HOST = '0' }
        if ($help.exitCode -ne 0 -or ($help.stdout + $help.stderr) -cnotmatch '--report') { throw "ordinary-build timing requires build --report support: $($compiler.label) ($($compiler.path)); preserve a compiler image with this capability first" }
    }
}

function Get-Scenarios { @('cold', 'warm', 'edit', 'dependency-warm', 'unchanged', 'missing-output', 'private-edit', 'public-dependent', 'std-private-edit', 'prepared', 'inspection', 'check-cold', 'check-edit') }

function Invoke-SelfTest {
    Assert-ColdFixtureRoute @('borrow', 'pathology') $false $false
    foreach ($route in @(@($true, $false), @($false, $true))) {
        $refused = $false
        try { Assert-ColdFixtureRoute @('borrow') $route[0] $route[1] } catch { $refused = $true }
        if (-not $refused) { throw 'cold borrow fixtures accepted a hosted or unsupported trace route' }
    }
    $missingPeak = Get-TelemetrySummary @(@{ peak = 0 }, @{ peak = $null }, @{}) 'peak'
    if ($missingPeak.complete -or $missingPeak.observed -ne 1 -or $null -ne $missingPeak.median) { throw 'missing telemetry became a complete or zero-valued memory result' }
    $realPeak = Get-TelemetrySummary @(@{ peak = 0 }, @{ peak = 10 }) 'peak'
    if (-not $realPeak.complete -or $realPeak.median -ne 5 -or $realPeak.maximum -ne 10) { throw 'zero-valued real telemetry was dropped' }
    # Exercise the actual dogfood cell consumer, including route-specific host
    # absence while ordinary process observations remain present.
    $fields = @('processCpuMilliseconds', 'hostProcessCpuMilliseconds', 'peakWorkingSetBytes', 'gcAllocatedBytes', 'estimatedManagedLiveBytes', 'workingSetBytes', 'privateMemoryBytes')
    $fixtureProgram = [pscustomobject]@{ name = 'fixture-bsum'; language = 'buk'; lines = 1; modules = 1 }
    foreach ($population in @('complete-zero', 'null', 'absent', 'all-missing')) {
        foreach ($field in $fields) {
            $fixtureSamples = @(foreach ($index in 0..4) {
                $sample = [ordered]@{ program = $fixtureProgram.name; tool = 'bukc-fixture'; scenario = 'cold'; wallMilliseconds = 1; profiled = $false; cpuBasis = 'fixture compiler route'; rootMilliseconds = 0; groups = [ordered]@{} }
                foreach ($name in $fields) { $sample[$name] = $index * 10 }
                if ($population -ceq 'null' -and $index -eq 4) { $sample[$field] = $null }
                if (($population -ceq 'absent' -and $index -eq 4) -or $population -ceq 'all-missing') { $sample.Remove($field) }
                $sample
            })
            $cell = @(Get-ScaleCells @($fixtureProgram) $fixtureSamples)
            if ($cell.Count -ne 1 -or $cell[0].samples -ne 5) { throw 'dogfood projection changed the N5 population' }
            $summary = $cell[0].telemetry[$field]
            $expectedObserved = if ($population -ceq 'complete-zero') { 5 } elseif ($population -ceq 'all-missing') { 0 } else { 4 }
            if ($summary.samples -ne 5 -or $summary.observed -ne $expectedObserved -or $summary.complete -ne ($population -ceq 'complete-zero')) { throw "dogfood telemetry population changed: $population $field" }
            $medianField = if ($field -ceq 'gcAllocatedBytes') { 'medianAllocatedBytes' } elseif ($field -cin @('processCpuMilliseconds', 'hostProcessCpuMilliseconds', 'peakWorkingSetBytes')) { "median$($field.Substring(0, 1).ToUpperInvariant())$($field.Substring(1))" } else { "median$field" }
            if ($population -ceq 'complete-zero') {
                if ($summary.median -ne 20 -or $summary.minimum -ne 0 -or $summary.maximum -ne 40 -or $cell[0][$medianField] -ne 20) { throw 'dogfood measured zero was discarded' }
            } elseif ($null -ne $summary.median -or $null -ne $summary.minimum -or $null -ne $summary.maximum -or $null -ne $cell[0][$medianField]) { throw "dogfood incomplete telemetry became an aggregate: $population $field" }
        }
    }
    Write-Host "PASS dogfood telemetry: 4 populations x $($fields.Count) actual N5 cell projections"
    if ($Optimization -cne $Optimization.ToLowerInvariant() -or $BaselineOptimization -cne $BaselineOptimization.ToLowerInvariant()) { throw 'admitted profiles were not canonicalized' }
    $manifest = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) 'scale self test/buk.toml'))
    $admitted = ConvertTo-AdmittedGrant ('"' + $manifest + '" Buk.Std.Kernel Buk.Std.Sys.Console') $manifest
    if (($admitted -join '|') -cne ($manifest, 'Buk.Std.Kernel', 'Buk.Std.Sys.Console' -join '|')) { throw 'grant admission did not keep a quoted manifest path with spaces' }
    $other = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) 'other/buk.toml'))
    foreach ($hostile in @("`"$other`" Buk.Std.Kernel", "`"$manifest`" Evil.Package", "`"$manifest`" Buk.Std.Kernel --force", "`"$manifest`"", "`"$manifest`" Buk.Std.Kernel;calc")) {
        $refused = $false
        try { $null = ConvertTo-AdmittedGrant $hostile $manifest } catch { $refused = $_.Exception.Message -like 'refused grant command*' }
        if (-not $refused) { throw "grant admission accepted: $hostile" }
    }
    # Dependency closure over relative and absolute path dependencies.
    $closureRoot = New-GeneratedDirectory 'buk-scale-closure-'
    try {
        foreach ($name in @('app', 'a', 'b')) { $null = New-Item -ItemType Directory -Force -Path (Join-Path $closureRoot $name) }
        $absolute = (Join-Path $closureRoot 'b').Replace('\', '/')
        [IO.File]::WriteAllText((Join-Path $closureRoot 'app/buk.toml'), "[dependencies]`na = { path = `"../a`" }`n", $utf8)
        [IO.File]::WriteAllText((Join-Path $closureRoot 'a/buk.toml'), "[dependencies]`nb = { path = `"$absolute`" }`n", $utf8)
        [IO.File]::WriteAllText((Join-Path $closureRoot 'b/buk.toml'), "[package]`n", $utf8)
        $closure = @(Get-DependencyClosure (Join-Path $closureRoot 'app/buk.toml') | ForEach-Object { [IO.Path]::GetRelativePath($closureRoot, $_).Replace('\', '/') })
        if (($closure -join ',') -cne 'a/buk.toml,b/buk.toml') { throw "dependency closure $($closure -join ',')" }
    }
    finally { Remove-GeneratedDirectory $closureRoot 'buk-scale-closure-*' }
    foreach ($case in @(@{ values = @(3.0); median = 3.0 }, @{ values = @(4.0, 1.0); median = 2.5 }, @{ values = @(5.0, 1.0, 3.0); median = 3.0 }, @{ values = @(8.0, 2.0, 6.0, 4.0); median = 5.0 })) {
        if ((Get-Median $case.values) -ne $case.median) { throw "median of $($case.values -join ',') is not $($case.median)" }
    }
    if ($null -ne (Get-Median @())) { throw 'the median of no values is not null' }
    if ($null -ne (Get-OptionalTelemetry ([pscustomobject]@{}) 'operationId')) { throw 'historical missing telemetry was invented' }
    if ((Get-OptionalTelemetry ([pscustomobject]@{ operationId = 'observed' }) 'operationId') -cne 'observed') { throw 'current telemetry was lost' }
    if ((Get-OptionalTelemetry ([ordered]@{ privateMemoryBytes = 42 }) 'privateMemoryBytes') -ne 42) { throw 'sample telemetry was lost' }
    if ('missing-output' -cnotin (Get-Scenarios)) { throw 'missing-output omitted from scorecard scenarios' }
    function Invoke-Child([string] $File, [string[]] $Arguments, [string] $Directory, $Environment) {
        if ($File -ceq 'failed-launch') { throw 'self-test help launch failure' }
        return [pscustomobject]@{ exitCode = if ($File -ceq 'failed-help') { 1 } else { 0 }; stdout = if ($File -ceq 'old') { 'build --out' } else { 'build --report' }; stderr = '' }
    }
    Assert-OrdinaryBuildCompilers @([pscustomobject]@{ label = 'candidate'; path = 'current' }) '.'
    foreach ($path in @('old', 'failed-help', 'failed-launch')) {
        $refused = $false
        try { Assert-OrdinaryBuildCompilers @([pscustomobject]@{ label = 'baseline'; path = $path }) '.' } catch { $refused = $true }
        if (-not $refused) { throw 'unsupported ordinary compiler preflight was accepted' }
    }
    Assert-CacheSplit 'self-test' 'cold' 2 ([ordered]@{ 'library-store-miss' = @{ calls = 2 }; 'library-store-publish' = @{ calls = 2 } })
    Assert-CacheSplit 'self-test' 'warm' 2 ([ordered]@{ 'library-store-hit' = @{ calls = 2 } })
    $refused = $false
    try { Assert-CacheSplit 'self-test' 'warm' 2 ([ordered]@{ 'library-store-hit' = @{ calls = 2 }; 'library-store-miss' = @{ calls = 1 } }) } catch { $refused = $true }
    if (-not $refused) { throw 'mixed dependency hits/misses accepted as warm' }
    foreach ($phases in @([ordered]@{ 'library-store-miss' = @{ calls = 2 } }, [ordered]@{ 'library-store-hit' = @{ calls = 2 }; 'library-store-publish' = @{ calls = 1 } })) {
        $refused = $false
        try { Assert-CacheSplit 'self-test' $(if ($phases.Contains('library-store-miss')) { 'cold' } else { 'warm' }) 2 $phases } catch { $refused = $true }
        if (-not $refused) { throw 'wrong publication count accepted' }
    }
    Assert-CacheSplit 'self-test' 'public-dependent' 3 ([ordered]@{ 'library-store-hit' = @{ calls = 1 }; 'library-store-miss' = @{ calls = 2 }; 'library-store-publish' = @{ calls = 2 } }) 2
    # Host route: memory hits count, a cold store receives every dependency (R53).
    Assert-CacheSplit 'self-test' 'cold' 2 ([ordered]@{ 'library-cache-hit' = @{ calls = 2 }; 'library-store-publish' = @{ calls = 2 } }) -1 'host'
    Assert-CacheSplit 'self-test' 'warm' 2 ([ordered]@{ 'library-cache-hit' = @{ calls = 2 } }) -1 'host'
    foreach ($phases in @([ordered]@{ 'library-cache-hit' = @{ calls = 2 } }, [ordered]@{ 'library-cache-hit' = @{ calls = 1 }; 'library-store-publish' = @{ calls = 1 } })) {
        $refused = $false
        try { Assert-CacheSplit 'self-test' $(if ($phases.Contains('library-store-publish')) { 'warm' } else { 'cold' }) 2 $phases -1 'host' } catch { $refused = $true }
        if (-not $refused) { throw 'a wrong host dependency split was accepted' }
    }
    Assert-InputHashes ([ordered]@{ 'src/main.buk' = 'frozen' }) ([ordered]@{ 'src/main.buk' = 'frozen' }) 'self-test'
    $refused = $false
    try { Assert-InputHashes ([ordered]@{ 'src/main.buk' = 'frozen' }) ([ordered]@{ 'src/main.buk' = 'drifted' }) 'self-test' } catch { $refused = $true }
    if (-not $refused) { throw 'stable drifted fixture accepted' }
    # Exercise the production envelope and cleanup with one failing input read.
    $runDirectory = New-GeneratedDirectory 'buk-scale-self-test-'
    $scratch = Join-Path $runDirectory 'scratch'
    $null = New-Item -ItemType Directory -Path $scratch
    $samples = [Collections.Generic.List[object]]::new(); $setups = [Collections.Generic.List[object]]::new(); $sessionSamples = [Collections.Generic.List[object]]::new(); $pathologySamples = [Collections.Generic.List[object]]::new()
    $round = 1; $completedRounds = 0; $toolchain = @{}; $compilerLabel = 'candidate'; $compilerProfile = 'baseline'; $compilerRoute = 'client'
    & {
        try {
            function Get-ProgramInputHashes($Program) { throw 'self-test source admission failure' }
            $refused = $false
            try { $null = Measure-Buk ([pscustomobject]@{ name = 'fixture' }) 'cold' $scratch 1 } catch { $refused = $_.Exception.Message -like '*source admission failure*' }
            if (-not $refused -or $samples.Count -ne 1 -or $samples[0].validity -cne 'invalid' -or $samples[0].invocation -or -not (Test-Path -LiteralPath (Join-Path $runDirectory 'measurements/fixture-candidate-cold-r1.invocation.json'))) { throw 'source admission failure lost its envelope' }
            $refused = $false
            try { Measure-SessionEdit ([pscustomobject]@{ name = 'fixture' }) 1 } catch { $refused = $_.Exception.Message -like '*source admission failure*' }
            if (-not $refused -or $sessionSamples.Count -ne 1 -or $sessionSamples[0].validity -cne 'invalid' -or $sessionSamples[0].invocation -or -not (Test-Path -LiteralPath (Join-Path $runDirectory 'measurements/fixture-candidate-session-edit-r1.invocation.json'))) { throw 'session source admission failure lost its envelope' }
            $store = Join-Path $scratch 'cache/package-v2'
            $null = New-Item -ItemType Directory -Force -Path $store
            [IO.File]::WriteAllText((Join-Path $store 'executable-test.entry'), 'root')
            [IO.File]::WriteAllText((Join-Path $store 'library-test.entry'), 'dependency')
            Remove-ExecutableEntries (Split-Path -Parent $store)
            if ((Test-Path -LiteralPath (Join-Path $store 'executable-test.entry')) -or -not (Test-Path -LiteralPath (Join-Path $store 'library-test.entry'))) { throw 'root-only cache removal failed' }
            # The current store (partition leaves): exactly the root's referenced leaves go cold.
            $current = Join-Path $scratch "cache/$(Get-CurrentStoreDirectoryName)"
            $null = New-Item -ItemType Directory -Force -Path $current
            $rootLeaves = @(('1' * 64), ('2' * 64)); $dependencyLeaf = '3' * 64
            $receipt = [IO.MemoryStream]::new(); $writer = [IO.BinaryWriter]::new($receipt, [Text.UTF8Encoding]::new($false, $true))
            $writer.Write([byte] 1); $writer.Write('c' * 64); $writer.Write([int] $rootLeaves.Count)
            for ($index = 0; $index -lt $rootLeaves.Count; $index++) { $writer.Write($(if ($index -eq 0) { 'support' } else { 'bucket-000' })); $writer.Write($rootLeaves[$index]); $writer.Write('d' * 64) }
            $writer.Flush(); $receiptBytes = $receipt.ToArray()
            $entry = [IO.MemoryStream]::new()
            $entry.Write([Text.Encoding]::ASCII.GetBytes('BUKPCE04')); $entry.Write([byte[]]::new(32)); $entry.Write([Text.Encoding]::ASCII.GetBytes('e' * 64))
            foreach ($length in @($receiptBytes.Length, 0, 0)) { $entry.Write([BitConverter]::GetBytes([int] $length)) }
            $entry.Write($receiptBytes); $entry.Write([byte[]]::new(32))
            [IO.File]::WriteAllBytes((Join-Path $current 'executable-root.entry'), $entry.ToArray())
            foreach ($leaf in $rootLeaves + @($dependencyLeaf)) { [IO.File]::WriteAllText((Join-Path $current "partition-$leaf.entry"), 'leaf') }
            [IO.File]::WriteAllText((Join-Path $current 'link-root.entry'), 'link')
            [IO.File]::WriteAllText((Join-Path $current 'library-test.entry'), 'dependency')
            Remove-ExecutableEntries (Split-Path -Parent $current)
            foreach ($name in @('executable-root.entry', 'link-root.entry') + @($rootLeaves | ForEach-Object { "partition-$_.entry" })) {
                if (Test-Path -LiteralPath (Join-Path $current $name)) { throw "root entry $name stayed warm" }
            }
            foreach ($name in @("partition-$dependencyLeaf.entry", 'library-test.entry')) {
                if (-not (Test-Path -LiteralPath (Join-Path $current $name))) { throw "dependency entry $name was removed" }
            }
            [IO.File]::WriteAllText((Join-Path $current 'executable-torn.entry'), 'torn')
            [IO.File]::WriteAllText((Join-Path $current "partition-$dependencyLeaf.entry"), 'leaf')
            $refused = $false
            try { Remove-ExecutableEntries (Split-Path -Parent $current) } catch { $refused = $_.Exception.Message -like '*unreadable executable entry*' }
            if (-not $refused -or -not (Test-Path -LiteralPath (Join-Path $current "partition-$dependencyLeaf.entry"))) { throw 'an unreadable root entry beside leaves was accepted' }
            Remove-Item -LiteralPath (Join-Path $current 'executable-torn.entry')
            if ($IsWindows) {
                $outside = Join-Path $runDirectory 'outside'; $null = New-Item -ItemType Directory -Path $outside
                [IO.File]::WriteAllText((Join-Path $outside 'executable-test.entry'), 'keep')
                $linkedCache = Join-Path $scratch 'linked'; $null = New-Item -ItemType Directory -Path $linkedCache
                $null = New-Item -ItemType Junction -Path (Join-Path $linkedCache 'package-v2') -Target $outside
                $refused = $false
                try { Remove-ExecutableEntries $linkedCache } catch { $refused = $_.Exception.Message -like '*parent is a link*' }
                if (-not $refused -or -not (Test-Path -LiteralPath (Join-Path $outside 'executable-test.entry'))) { throw 'linked store removal escaped scratch' }
            }
            Remove-ScaleScratch $scratch
            if (Test-Path -LiteralPath $scratch) { throw 'private scratch cleanup failed' }
        }
        finally { Remove-TreeWithoutFollowing (Get-Item -LiteralPath $runDirectory) }
    }
    $left = @{ profile = 'baseline'; outputHashes = [ordered]@{ 'a.obj' = 'a'; 'b.exe' = 'b' }; bkiContents = @{} }
    $right = @{ profile = 'baseline'; outputHashes = [ordered]@{ 'b.exe' = 'b'; 'a.obj' = 'a' }; bkiContents = @{} }
    Assert-ArtifactParity $left $right 'self-test'
    $right.outputHashes['extra.obj'] = 'a'
    $refused = $false
    try { Assert-ArtifactParity $left $right 'self-test' } catch { $refused = $true }
    if (-not $refused) { throw 'changed artifact filename set accepted' }
    $refused = $false
    try { $null = Assert-PairedProducts $left $right 'self-test' } catch { $refused = $true }
    if (-not $refused) { throw 'same-profile comparison bypassed byte parity' }
    $right.profile = 'development'
    $OrdinaryBuilds = $false
    $refused = $false
    try { $null = Assert-PairedProducts $left $right 'self-test' } catch { $refused = $true }
    if (-not $refused) { throw 'diagnostic cross-profile comparison accepted' }
    $OrdinaryBuilds = $true
    if (Assert-PairedProducts $left $right 'self-test') { throw 'profile pricing claimed a same-profile ratio' }
    $right.bkiContents['changed.bki'] = @{}
    $refused = $false
    try { $null = Assert-PairedProducts $left $right 'self-test' } catch { $refused = $true }
    if (-not $refused) { throw 'cross-profile interface change accepted' }
    # Tiny independent wire fixtures: signing rows may change; archive layout
    # and semantic payload bytes may not disappear from the comparison.
    function New-TestArchive([string] $AuthorityRows, [string] $Body, [string] $Signature = 'AA==') {
        $data = [Text.Encoding]::UTF8.GetBytes($Body)
        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)).ToLowerInvariant()
        $manifest = "package`tBuk.Test`ncohort`tZml4dHVyZQ==`npublic`t$hash`n$AuthorityRows" + "section`taW5kZXgvYQ==`t$hash`nsection`taW5kZXgvYg==`t$hash`nsignature`t$Signature`n"
        $sections = [ordered]@{ 'index/a' = $data; 'index/b' = $data; 'manifest' = [Text.Encoding]::UTF8.GetBytes($manifest) }
        $stream = [IO.MemoryStream]::new(); $writer = [IO.BinaryWriter]::new($stream)
        try {
            $writer.Write([Text.Encoding]::ASCII.GetBytes('BUKBKI01')); $writer.Write([int]3)
            $offset = 12 + (@($sections.Keys | ForEach-Object { 2 + $_.Length + 8 + 4 + 64 }) | Measure-Object -Sum).Sum
            $positions = @()
            foreach ($name in $sections.Keys) {
                $writer.Write([uint16]$name.Length); $writer.Write([Text.Encoding]::ASCII.GetBytes($name))
                $positions += $stream.Position
                $writer.Write([long]$offset); $writer.Write([int]$sections[$name].Length)
                $writer.Write([Text.Encoding]::ASCII.GetBytes([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($sections[$name])).ToLowerInvariant()))
                $offset += $sections[$name].Length
            }
            foreach ($bytes in $sections.Values) { $writer.Write([byte[]]$bytes) }
            return @{ bytes = $stream.ToArray(); positions = $positions }
        }
        finally { $writer.Dispose(); $stream.Dispose() }
    }
    $authority = 'authority' + "`t" + ('a' * 64) + "`n"
    $base = New-TestArchive $authority 'first'
    $canonical = Get-BkiContent $base.bytes | ConvertTo-Json -Depth 6 -Compress
    $resealed = New-TestArchive ('authority' + "`t" + ('b' * 64) + "`n") 'first' 'AQ=='
    if ((Get-BkiContent $resealed.bytes | ConvertTo-Json -Depth 6 -Compress) -cne $canonical) { throw 'signing-only BKI change differs' }
    $changed = New-TestArchive $authority 'second'
    if ((Get-BkiContent $changed.bytes | ConvertTo-Json -Depth 6 -Compress) -ceq $canonical) { throw 'semantic BKI change disappeared' }
    $overlap = [byte[]]$base.bytes.Clone()
    [BitConverter]::GetBytes([BitConverter]::ToInt64($overlap, $base.positions[0])).CopyTo($overlap, $base.positions[1])
    $gap = [byte[]]$base.bytes.Clone()
    [BitConverter]::GetBytes([BitConverter]::ToInt64($gap, $base.positions[0]) + 1L).CopyTo($gap, $base.positions[0])
    $duplicate = New-TestArchive ($authority + $authority) 'first'
    $missing = New-TestArchive '' 'first'
    foreach ($bytes in @([byte[]]($base.bytes + 42), $overlap, $gap, $duplicate.bytes, $missing.bytes)) {
        $refused = $false
        try { $null = Get-BkiContent $bytes } catch { $refused = $true }
        if (-not $refused) { throw 'malformed BKI image accepted' }
    }
    # Pathology classification: timeouts and crashes are outcomes, never failures.
    foreach ($case in @(
        @(@{ timedOut = $true; exitCode = -1 }, $null, 'timeout'), @(@{ timedOut = $false; exitCode = 1 }, $null, 'compile-error'),
        @(@{ timedOut = $false; exitCode = -1073741571 }, $null, 'crash'), @(@{ timedOut = $false; exitCode = 0 }, $null, 'no-executable'),
        @(@{ timedOut = $false; exitCode = 0 }, @{ timedOut = $true; exitCode = -1 }, 'run-timeout'), @(@{ timedOut = $false; exitCode = 0 }, @{ timedOut = $false; exitCode = 7 }, 'wrong-exit'),
        @(@{ timedOut = $false; exitCode = 0 }, @{ timedOut = $false; exitCode = 42 }, 'ok'))) {
        $outcome = Get-PathologyOutcome ([pscustomobject]$case[0]) $(if ($case[1]) { [pscustomobject]$case[1] } else { $null })
        if ($outcome -cne $case[2]) { throw "pathology outcome $outcome, expected $($case[2])" }
    }
    if ((Get-StatementsProgram 3 'chained') -cne "module Main;`n`nexport func Main(): i32`n{`n    let v0: i32 = 0;`n    let v1: i32 = v0 + 1;`n    let v2: i32 = v1 + 1;`n    return v2 - 2 + 42;`n}`n") { throw 'chained statement fixture changed shape' }
    $independent = Get-StatementsProgram 102 'independent'
    foreach ($line in @('    let v0: i32 = 0;', '    let v99: i32 = 99;', '    let v100: i32 = 0;', '    let v101: i32 = 1;', '    return v101 - 1 + 42;')) {
        if (-not $independent.Contains("`n$line`n")) { throw "independent statement fixture lost '$line'" }
    }
    if (-not $independent.StartsWith("module Main;`n`nexport func Main(): i32`n{`n    let v0: i32 = 0;`n") -or ($independent.Split("`n").Count -ne 109)) { throw 'independent statement fixture changed shape' }
    $generic = Get-StatementsProgram 501 'chained-generic'
    foreach ($line in @('    use r = Res { Value: 1 };', '    let v100: i32 = s.Next(v99);', '    defer { Note(v250); }', '    let v500: i32 = s.Next(v499);', '    return read() - 500 + 42;')) {
        if (-not $generic.Contains("`n$line`n")) { throw "chained generic fixture lost '$line'" }
    }
    if (-not $generic.Contains('    defer { Note(v500); }') -or ($generic.Split("`n").Count -ne 522)) { throw 'chained generic fixture changed shape' }
    $refused = $false
    try { $null = Get-StatementsProgram 3 'nested' } catch { $refused = $true }
    if (-not $refused) { throw 'unknown statement shape accepted' }
    # Growth exponents: linear and quadratic series, a skipped zero point, one count.
    foreach ($case in @(@(@(1000, 2000, 4000, 8000), @(3, 6, 12, 24), 1.0), @(@(1000, 2000, 4000), @(1, 4, 16), 2.0), @(@(1000, 2000, 4000), @(0, 5, 10), 1.0))) {
        $exponent = Get-GrowthExponent $case[0] $case[1]
        if ($null -eq $exponent -or [Math]::Abs($exponent - $case[2]) -gt 1e-9) { throw "growth exponent $exponent, expected $($case[2])" }
    }
    if ($null -ne (Get-GrowthExponent @(8000, 8000) @(1, 2))) { throw 'growth exponent from one count' }
    # The edit recipes and fixtures against this checkout: every anchor matches exactly
    # and every variant differs from its base where it must.
    if ($RepositoryRoot) {
        $root = [IO.Path]::GetFullPath($RepositoryRoot)
        $runDirectory = New-GeneratedDirectory 'buk-scale-recipes-'
        try {
            foreach ($relative in (& git -C $root ls-files -- lib)) {
                if ($relative.EndsWith('/buk.lock')) { continue }
                $destination = Join-Path $runDirectory "programs/$relative"
                $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination)
                Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $destination
            }
            # Per-round edits (PERF-VERIFY-001 T3.16): every round's private and public
            # edit changes its files and differs from every other round's, and so does the
            # word the private edit prints.
            $rounds = @(0, 1, 2, 20)
            $recipes = [Collections.Generic.List[object]]::new()
            foreach ($name in @('bsum', 'rift', 'weave', 'std')) {
                $program = New-DogfoodProgram $name $rounds
                foreach ($round in $rounds) {
                    foreach ($kind in @('private', 'public')) {
                        $changes = ($program."$($kind)Files")[$round]
                        if ($changes.Count) { $recipes.Add([ordered]@{ program = $name; tool = 'recipe'; scenario = $kind; round = $round; editIdentity = Get-EditIdentity $changes }) }
                    }
                }
                foreach ($kind in @('privateFiles', 'publicFiles')) {
                    $identities = @(foreach ($round in $rounds) {
                        $changes = ($program.$kind)[$round]
                        if (($kind -ceq 'publicFiles') -and ($name -ceq 'std')) { if ($changes.Count) { throw 'std public recipe presence' }; continue }
                        if (-not $changes.Count -or @($changes.Keys | Where-Object { $changes[$_] -ceq $program.baseFiles[$_] }).Count) { throw "$name $kind recipe changed nothing in round $round" }
                        Get-EditIdentity $changes
                    })
                    if (@($identities | Sort-Object -Unique -CaseSensitive).Count -ne $identities.Count) { throw "$name $kind recipe repeats an edit across rounds" }
                }
                $words = @($rounds | ForEach-Object { $program.privateWords[$_] })
                if ($name -cne 'std' -and @($words | Where-Object { $_ } | Sort-Object -Unique -CaseSensitive).Count -ne $rounds.Count) { throw "$name private oracle words repeat across rounds" }
                if ($program.publicAffected.Count -lt 1) { throw "$name edit invalidates no package" }
                foreach ($state in @('private', 'public')) {
                    if ($state -ceq 'public' -and $name -ceq 'std') { continue }
                    Set-ProgramSource $program -State $state -Round 2
                    $changes = if ($state -ceq 'private') { $program.privateFiles[2] } else { $program.publicFiles[2] }
                    if ((Get-FixtureKey $program) -cne "$state-r2" -or $program.editIdentity -cne (Get-EditIdentity $changes) -or @($changes.Keys | Where-Object { [IO.File]::ReadAllText($_) -cne $changes[$_] }).Count) { throw "$name $state edit of round 2 was not applied" }
                }
                Set-ProgramSource $program
                if ((Get-FixtureKey $program) -cne 'base' -or @($program.baseFiles.Keys | Where-Object { [IO.File]::ReadAllText($_) -cne $program.baseFiles[$_] }).Count) { throw "$name base was not restored" }
            }
            # One host serves every program of a run: no two programs share an edit.
            Assert-DistinctEdits $recipes
            # The generated program: one edit variant per round, each with its own output.
            $generated = Join-Path $runDirectory 'generated'
            $null = & (Get-Process -Id $PID).Path -NoProfile -NonInteractive -File (Join-Path $root 'tools/generate-scale.ps1') -Lines 1000 -Language buk -Seed 1 -Edits 4 -StdRoot (Join-Path $runDirectory 'programs/lib') -OutputDirectory $generated
            if ($LASTEXITCODE -ne 0) { throw "generate-scale.ps1 -Edits failed with exit $LASTEXITCODE" }
            $description = Get-Content -LiteralPath (Join-Path $generated 'scale.json') -Raw | ConvertFrom-Json
            $texts = @($description.edits | ForEach-Object { [IO.File]::ReadAllText((Join-Path $generated $_.replacement)) }) + @([IO.File]::ReadAllText((Join-Path $generated $description.editPath)))
            $outputs = @($description.edits | ForEach-Object { $_.expectedStdout }) + @($description.expectedStdout)
            if ($description.edits.Count -ne 4 -or @($texts | Sort-Object -Unique -CaseSensitive).Count -ne 5 -or @($outputs | Sort-Object -Unique -CaseSensitive).Count -ne 5) { throw 'generated edit variants are not distinct from each other and the base' }
            # Set-ProgramSource writes round r's variant and records its identity, then restores the base.
            $program = [pscustomobject]@{ directory = $generated; editPath = $description.editPath; edits = @($description.edits); base = $texts[-1]; state = 'base'; round = $null; editIdentity = $null }
            $identities = @(foreach ($round in 0..3) {
                Set-ProgramSource $program -Edited -Round $round
                if ((Get-FixtureKey $program) -cne "edit-r$round" -or [IO.File]::ReadAllText((Join-Path $generated $description.editPath)) -cne $texts[$round]) { throw "generated edit round $round was not applied" }
                $program.editIdentity
            })
            Set-ProgramSource $program
            if ((Get-FixtureKey $program) -cne 'base' -or $null -ne $program.editIdentity -or [IO.File]::ReadAllText((Join-Path $generated $description.editPath)) -cne $texts[-1] -or @($identities | Sort-Object -Unique -CaseSensitive).Count -ne 4) { throw 'generated edit identities repeat or the base was not restored' }
            $PathologyStatements = @(5, 2, 2)
            $fixtures = @(New-PathologyPrograms)
            if (($fixtures.name -join ',') -cne 'repeat-4096,chained-2,chained-5,independent-2,independent-5,chained-generic-2,chained-generic-5' -or $fixtures[2].statements -ne 5 -or $fixtures[3].shape -cne 'independent' -or $fixtures[6].shape -cne 'chained-generic' -or $null -ne $fixtures[0].shape) { throw 'pathology fixtures' }
            if (-not [IO.File]::ReadAllText((Join-Path $fixtures[0].directory 'src/main.buk')).Contains('[42; 4096]')) { throw 'repeat fixture lost its repeat' }
            $LoanCounts = @(0, 1, 8, 32, 64, 8); $SummaryMembers = @(1, 2, 8, 32, 2)
            $borrow = @(New-BorrowPrograms)
            if ($borrow.Count -ne 23 -or @($borrow | Where-Object { $_.shape -or $null -ne $_.statements }).Count) { throw 'borrow dimensions were treated as statement-growth inputs' }
            foreach ($fixture in $borrow) {
                $pin = Join-Path $root "tests/fixtures/borrow-baseline-measurements/$($fixture.name).buk"
                $text = [IO.File]::ReadAllText((Join-Path $fixture.directory 'src/main.buk'))
                if ($text -cne [IO.File]::ReadAllText($pin)) { throw "$($fixture.name): generated workload differs from its production-count pin" }
                if ($text -cne (Get-BorrowWorkloadSource $fixture.dimensions.shape $fixture.dimensions.requestedCount) -or $text.Contains("`r")) { throw 'borrow source generation is not deterministic LF text' }
            }
            $negative = (Get-BorrowWorkloadSource 'loans-live' 1).Replace('let cell =', 'var cell =').Replace('    total = total + view0.Value;', "    cell.Value = 0;`n    total = total + view0.Value;")
            if ($negative -cne [IO.File]::ReadAllText((Join-Path $root 'tests/fixtures/borrow-baseline-measurements/loans-live-1-write.buk'))) { throw 'borrow negative control differs from its generated live-loan sibling' }
            foreach ($bad in @(@('summary-ring', 0), @('summary-chain', 129), @('unknown', 8), @('loans-live', -1))) {
                $refused = $false
                try { $null = Get-BorrowWorkloadSource $bad[0] $bad[1] } catch { $refused = $true }
                if (-not $refused) { throw 'invalid borrow generation dimension was accepted' }
            }
            $pinned = Get-ProgramInputHashes $borrow[0]
            [IO.File]::AppendAllText((Join-Path $borrow[0].directory 'src/main.buk'), ' ')
            $refused = $false
            try { Assert-InputHashes $pinned (Get-ProgramInputHashes $borrow[0]) 'borrow mutation' } catch { $refused = $true }
            if (-not $refused) { throw 'mutated borrow fixture was accepted' }
            # Every generated statement shape gets a growth fit (ms = count^1.5).
            $syntheticCells = @(foreach ($fixture in $fixtures) {
                $milliseconds = if ($fixture.shape) { [Math]::Pow($fixture.statements, 1.5) } else { 7.0 }
                [ordered]@{ fixture = $fixture.name; shape = $fixture.shape; statements = $fixture.statements; tool = 'buk'; samples = 1; outcomes = @('ok'); medianMilliseconds = $milliseconds; medianExclusivePhaseMilliseconds = [ordered]@{ 'mir-borrow' = $milliseconds } }
            })
            $fits = @(Get-PathologyGrowthFits $syntheticCells)
            $generatedShapes = @($fixtures | Where-Object { $_.shape } | ForEach-Object { $_.shape } | Select-Object -Unique)
            if (($fits.shape -join ',') -cne ($generatedShapes -join ',') -or $generatedShapes -cnotcontains 'chained-generic') { throw "pathology growth fits cover '$($fits.shape -join ',')', not every generated shape" }
            if (@($fits | Where-Object { [Math]::Abs($_.wallExponent - 1.5) -gt 1e-9 -or [Math]::Abs($_.phaseExponents['mir-borrow'] - 1.5) -gt 1e-9 }).Count) { throw 'pathology growth exponent' }
            $syntheticCells[-1].outcomes = @('crash')
            if ((@(Get-PathologyGrowthFits $syntheticCells).shape -join ',') -cne 'chained,independent') { throw 'pathology growth fit over a refused count' }
        }
        finally { Remove-GeneratedDirectory $runDirectory 'buk-scale-recipes-*' }
    }
    Test-HostEditRoute
    Test-ScaleRoutes
    Write-Host 'PASS compile-scale self-test'
}

# The host measurement route (PERF-VERIFY-001 T3.16): edit tags are distinct per round,
# the premise table is pinned, memory hits pass only where the premise is a warmed
# process, a memory-hit or work-less edit row fails, and a repeated edit fails the run.
function Test-HostEditRoute {
    $Seed = 7
    foreach ($width in @(1, 3, 4)) {
        $tags = @(0..20 | ForEach-Object { Get-EditTag $_ $width })
        if (@($tags | Sort-Object -Unique -CaseSensitive).Count -ne 21 -or @($tags | Where-Object { $_ -cnotmatch "^[a-z]{$width}$" }).Count) { throw "edit tags of width $width repeat or are malformed: $($tags -join ',')" }
    }
    if ((Get-EditTag 0 3) -cne (Get-EditTag 0 3) -or (Get-EditTag 0 3) -ceq (Get-EditTag 1 3)) { throw 'edit tags are not a function of the round' }
    $Seed = 1
    $premises = @(Get-Scenarios | Where-Object { $_ -cnotin @('inspection', 'check-cold', 'check-edit') } | ForEach-Object { "$($_):$(Get-ScenarioPremise $_)" })
    if (($premises -join ',') -cne 'cold:warm-process,warm:unchanged,edit:edit,dependency-warm:warm-process,unchanged:unchanged,missing-output:unchanged,private-edit:edit,public-dependent:edit,std-private-edit:edit,prepared:warm-process') { throw "scenario premises: $($premises -join ',')" }
    $root = @('compile-consumer', 'sf-bind', 'sf-hir-lower', 'sf-mir-lower', 'llvm-emit')
    function New-Phases([string[]] $Names) { $phases = [ordered]@{}; foreach ($name in $Names) { $phases[$name] = @{ calls = 1 } }; return $phases }
    $memory = @('executable-cache-hit')
    $compiled = @('executable-store-miss') + $root
    $accepted = @(
        @('cold', 'host', $memory), @('dependency-warm', 'host', $memory), @('prepared', 'host', $memory), @('dependency-warm', 'host', $compiled),
        @('unchanged', 'host', $memory), @('missing-output', 'host', @('executable-store-hit')), @('edit', 'host', $compiled), @('private-edit', 'host', $compiled),
        @('public-dependent', 'host', $compiled), @('std-private-edit', 'host', @('executable-cache-hit', 'library-store-miss', 'leaf-bind', 'leaf-mir-lower', 'llvm-emit')), @('std-private-edit', 'host', @('executable-store-hit', 'library-store-miss', 'sf-bind', 'sf-mir-lower', 'llvm-emit')),
        @('cold', 'client', $compiled), @('dependency-warm', 'client', $compiled), @('unchanged', 'client', @('executable-store-hit')), @('edit', 'client', $compiled),
        @('std-private-edit', 'client', @('executable-store-hit', 'library-store-miss', 'leaf-bind', 'leaf-mir-lower', 'llvm-emit')))
    foreach ($case in $accepted) { Assert-ScenarioWork 'self-test' $case[0] (New-Phases $case[2]) $case[1] -Candidate }
    $rejected = @(
        @('edit', 'host', $memory), @('private-edit', 'host', $memory), @('public-dependent', 'host', $memory), @('private-edit', 'host', (@('executable-store-hit') + $root)),
        @('private-edit', 'host', @('executable-store-miss')), @('std-private-edit', 'host', @('executable-cache-hit')), @('std-private-edit', 'host', @('executable-cache-hit', 'library-cache-hit', 'llvm-emit')), @('dependency-warm', 'host', @('executable-store-miss')),
        @('unchanged', 'host', @('executable-store-miss')), @('cold', 'client', $memory), @('cold', 'client', @('executable-store-hit')), @('edit', 'client', @('executable-store-miss')))
    foreach ($case in $rejected) {
        $refused = $false
        try { Assert-ScenarioWork 'self-test' $case[0] (New-Phases $case[2]) $case[1] -Candidate } catch { $refused = $_.Exception.Message -like 'self-test *' }
        if (-not $refused) { throw "a $($case[1]) $($case[0]) row with $($case[2] -join '+') was accepted" }
    }
    # A Kernel memory hit leaves no library miss: the std edit's split refuses it.
    $refused = $false
    try { Assert-CacheSplit 'self-test' 'std-private-edit' 2 ([ordered]@{ 'library-cache-hit' = @{ calls = 2 } }) 1 'host' } catch { $refused = $true }
    if (-not $refused) { throw 'a std edit served from memory was accepted' }
    $edits = @(
        [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'private-edit'; round = 0; editIdentity = 'a' },
        [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'private-edit'; round = 1; editIdentity = 'b' },
        [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'public-dependent'; round = 0; editIdentity = 'a' },
        [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'cold'; round = 0; editIdentity = $null },
        [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'cold'; round = 1; editIdentity = $null })
    Assert-DistinctEdits $edits
    $edits += [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'private-edit'; round = 2; editIdentity = 'a' }
    $refused = $false
    try { Assert-DistinctEdits $edits } catch { $refused = $_.Exception.Message -like '*repeats an edit across rounds' }
    if (-not $refused) { throw 'a repeated edit was accepted' }
    # bsum and Weave edit the run's one Kernel copy: their public probes differ per
    # program and round, and an edit shared by two programs on one host is refused.
    $probes = @(0..20 | ForEach-Object { $round = $_; foreach ($name in @('bsum', 'rift', 'weave')) { Get-PublicProbeName $name $round } })
    if (@($probes | Sort-Object -Unique -CaseSensitive).Count -ne 63 -or @($probes | Where-Object { $_ -cnotmatch '^PerfPublicProbe[A-Z][a-z]+[A-Z]{4}$' }).Count) { throw "public probes repeat across programs or rounds: $($probes -join ',')" }
    $shared = @(
        [ordered]@{ program = 'bsum'; tool = 'bukc-candidate'; scenario = 'public-dependent'; round = 1; editIdentity = 'k' },
        [ordered]@{ program = 'weave'; tool = 'bukc-baseline'; scenario = 'public-dependent'; round = 1; editIdentity = 'k' })
    Assert-DistinctEdits $shared
    $shared += [ordered]@{ program = 'weave'; tool = 'bukc-candidate'; scenario = 'public-dependent'; round = 1; editIdentity = 'k' }
    $refused = $false
    try { Assert-DistinctEdits $shared } catch { $refused = $_.Exception.Message -like '*repeats an edit across programs: bsum, weave' }
    if (-not $refused) { throw 'an edit shared by two programs on one host was accepted' }
    Write-Host 'PASS scale host edits: per-round and per-program distinct edits, premise table, memory hits only for warm-process rows, work-less edits refused'
}

# Routes (ruling R10): a client image runs the gate rows through `bukc`, adds the
# informative direct bsum rows and, with -ViaHost, accepts only samples a live
# host served. On a branch without a host the -ViaHost route refuses.
function Test-ScaleRoutes {
    $images = New-GeneratedDirectory 'buk-scale-routes-'
    try {
        $hostName = if ($IsWindows) { 'bukc-host.exe' } else { 'bukc-host' }
        $clientName = if ($IsWindows) { 'bukc.exe' } else { 'bukc' }
        $image = Join-Path $images 'image'
        $historical = Join-Path $images 'historical'
        foreach ($directory in @($image, $historical)) { $null = New-Item -ItemType Directory -Path $directory }
        foreach ($name in @($hostName, $clientName)) { [IO.File]::WriteAllText((Join-Path $image $name), 'x') }
        [IO.File]::WriteAllText((Join-Path $historical $clientName), 'x')
        $client = Join-Path $image $clientName
        if ((Get-CompilerHostBeside $client) -cne [IO.Path]::GetFullPath((Join-Path $image $hostName))) { throw 'the host beside a client image was not found' }
        if ($null -ne (Get-CompilerHostBeside (Join-Path $image $hostName))) { throw 'bukc-host was taken for a client' }
        if ($null -ne (Get-CompilerHostBeside (Join-Path $historical $clientName))) { throw 'a historical compiler without a host was taken for a client' }

        $Bukc = $client; $Optimization = 'baseline'; $BaselineOptimization = 'baseline'; $BaselineCompiler = $null
        $candidateHost = Get-CompilerHostBeside $client
        $ViaHost = $false
        $routes = @(Get-ScaleCompilers | ForEach-Object { "$($_.label):$($_.route):$($_.programs -join '+')" })
        if (($routes -join ',') -cne 'candidate:client:,candidate-direct:direct:bsum') { throw "one-shot routes: $($routes -join ',')" }
        $BaselineCompiler = Join-Path $historical $clientName
        $routes = @(Get-ScaleCompilers | ForEach-Object { "$($_.label):$($_.route)" })
        if (($routes -join ',') -cne 'baseline:direct,candidate:client,candidate-direct:direct') { throw "baseline routes: $($routes -join ',')" }
        $BaselineCompiler = $null
        $ViaHost = $true
        $routes = @(Get-ScaleCompilers | ForEach-Object { "$($_.label):$($_.route)" })
        if (($routes -join ',') -cne 'candidate:host') { throw "host routes: $($routes -join ',')" }
        $priorGc = $env:DOTNET_gcServer
        try {
            Remove-Item Env:DOTNET_gcServer -ErrorAction SilentlyContinue
            $modes = @('client', 'host', 'direct' | ForEach-Object { Get-EffectiveGcMode $_ })
            if (($modes -join '|') -cne 'workstation (runtimeconfig)|server (host start, decision SGC1)|workstation (runtimeconfig)') { throw "gc modes: $($modes -join '|')" }
            $env:DOTNET_gcServer = '0'
            if ((Get-EffectiveGcMode 'client') -cne 'DOTNET_gcServer=0 (set for the run)') { throw 'a preset DOTNET_gcServer was not recorded' }
        }
        finally { $env:DOTNET_gcServer = $priorGc }

        # A host sample needs the client's route record to name the host (R56) and a
        # live host afterwards; CPU time is not evidence.
        $script:hostAlive = $false
        $script:route = $null
        function Get-ServingHosts { if (-not $script:hostAlive) { return @() } return @([pscustomobject]@{ Id = 7 }) }
        function Invoke-Child { param($File, $Arguments, $Directory, $Environment) if ($null -ne $script:route) { Set-Content -LiteralPath $Environment['BUK_CLIENT_ROUTE_FILE'] -Value $script:route -NoNewline }; return [pscustomobject]@{ exitCode = 0 } }
        $sample = [ordered]@{ id = 'route-sample' }
        foreach ($case in @(@{ route = 'one-shot no-host'; alive = $false; message = '*did not use the compile host*' }, @{ route = 'one-shot host-ended'; alive = $true; message = '*did not use the compile host*' }, @{ route = $null; alive = $true; message = '*route record: none*' }, @{ route = 'host buk-test'; alive = $false; message = '*no compile host served*' })) {
            $script:route = $case.route; $script:hostAlive = $case.alive
            $refused = $false
            try { $null = Invoke-HostedChild $client @('build') '.' @{} $sample } catch { $refused = $_.Exception.Message -like $case.message }
            if (-not $refused) { throw "a sample with route record '$($case.route)' was accepted as a host sample" }
        }
        $script:route = 'host buk-test'; $script:hostAlive = $true
        $null = Invoke-HostedChild $client @('build') '.' @{} $sample
        if ($sample.hostProcessId -ne 7 -or $sample.hostRoute -cne 'host buk-test') { throw 'the serving host was not recorded' }
        # Client-route CPU and peak are null and never form a speedup (R55).
        $compilerRoute = 'client'
        if ($null -ne (Get-CompilerProcessMeasure 12.5)) { throw 'a client-only CPU time was recorded as the compiler''s' }
        $compilerRoute = 'direct'
        if ((Get-CompilerProcessMeasure 12.5) -ne 12.5) { throw 'a direct compiler''s CPU time was dropped' }
        if ($null -ne (Get-Ratio 10 $null) -or (Get-Ratio 10 4) -ne 2.5) { throw 'speedups compare unlike bases' }

        # One-shot client calls carry BUK_HOST=0 (ruling R50): the guard refuses a call
        # that would start a host and the setup probe passes it explicitly.
        $ViaHost = $false
        $prior = $env:BUK_HOST
        try {
            Remove-Item Env:BUK_HOST -ErrorAction SilentlyContinue
            $refused = $false
            try { Assert-OneShotClientCall $client @('build') @{} } catch { $refused = $_.Exception.Message -like '*without BUK_HOST=0*' }
            if (-not $refused) { throw 'a one-shot client call without BUK_HOST=0 was accepted' }
            Assert-OneShotClientCall $client @('build') @{ BUK_HOST = '0' }
            Assert-OneShotClientCall (Join-Path $image $hostName) @('build') @{}
            $env:BUK_HOST = '0'
            Assert-OneShotClientCall $client @('build') @{}
            Remove-Item Env:BUK_HOST
            $script:probes = [Collections.Generic.List[object]]::new()
            function Invoke-Child { param($File, $Arguments, $Directory, $Environment) Assert-OneShotClientCall $File $Arguments $Environment; $script:probes.Add($Environment); return [pscustomobject]@{ exitCode = 0; stdout = '--report'; stderr = '' } }
            Assert-OrdinaryBuildCompilers @([pscustomobject]@{ label = 'candidate'; path = $client }) '.'
            if ($script:probes.Count -ne 1 -or $script:probes[0]['BUK_HOST'] -cne '0') { throw 'the setup probe did not run one-shot' }
        }
        finally { $env:BUK_HOST = $prior }
    }
    finally { Remove-GeneratedDirectory $images 'buk-scale-routes-*' }
    Write-Host 'PASS scale routes: client one-shot (every call BUK_HOST=0), informative direct bsum, historical direct, host samples only from a serving host'
}

if ($SelfTest) { Invoke-SelfTest; return }
if (-not $Bukc -or -not $RepositoryRoot -or -not $OutputDirectory) { throw 'compile-scale.ps1 requires -Bukc, -RepositoryRoot and -OutputDirectory (or -SelfTest)' }
$root = [IO.Path]::GetFullPath($RepositoryRoot)
$requestedWorkloads = @($Workloads)
$Workloads = @($Workloads | ForEach-Object { $_.ToLowerInvariant() } | Where-Object { -not ($_ -ceq 'bsum' -and $SkipBsum) } | Select-Object -Unique)
if (-not $Workloads.Count) { throw 'no effective workloads selected' }
Assert-ColdFixtureRoute $Workloads ([bool] $ViaHost) ([bool] $Trace)
if ($SessionEdits -and $Optimization -cne 'baseline') { throw 'supplemental session measurements currently support only baseline' }
if ($PathologyGrowth) {
    if ($PSBoundParameters.ContainsKey('PathologyStatements')) { throw '-PathologyGrowth fixes the statement counts; omit -PathologyStatements' }
    $PathologyStatements = @(1000, 2000, 4000, 8000)
}
if ($BaselineCompiler -and $Optimization -cne $BaselineOptimization -and -not $OrdinaryBuilds) { throw 'cross-profile pricing requires -OrdinaryBuilds' }
$candidateHost = Get-CompilerHostBeside $Bukc
if ($ViaHost) {
    if (-not $candidateHost) { throw '-ViaHost needs the image client (bukc with bukc-host beside it)' }
    if (-not $OrdinaryBuilds) { throw '-ViaHost measures ordinary builds; add -OrdinaryBuilds' }
    if ($Trace -or $SessionEdits -or $BaselineCompiler) { throw '-ViaHost excludes -Trace, -SessionEdits and -BaselineCompiler' }
    if (@(Get-ServingHosts).Count) { throw 'a compile host already serves this image; stop it before a -ViaHost run' }
}
$hasRust = 'scale' -cin $Workloads -and -not $SkipRust
$runDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $runDirectory) { if (@(Get-ChildItem -LiteralPath $runDirectory -Force).Count) { throw "output directory $runDirectory is not empty" } }
else { $null = New-Item -ItemType Directory -Path $runDirectory }
if ($BaselineCompiler -and -not (Test-Path -LiteralPath $BaselineCompiler -PathType Leaf)) { throw 'baseline compiler does not exist' }
$compilers = @(Get-ScaleCompilers)

if ($OrdinaryBuilds) { Assert-OrdinaryBuildCompilers $compilers $root }
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('buk-scale-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
# Every child inherits the route: one-shot clients run with BUK_HOST=0; -ViaHost
# clear it so the client uses (and starts) the image's host.
$priorHostSetting = $env:BUK_HOST
if ($ViaHost) { Remove-Item Env:BUK_HOST -ErrorAction SilentlyContinue } else { $env:BUK_HOST = '0' }
$keyDirectory = Join-Path $scratch 'key'

try {
    $rust = if ($hasRust) { Get-RustEnvironment } else { [pscustomobject]@{ environment = @{}; toolset = $null } }
    $programs = [Collections.Generic.List[object]]::new()
    $dogfood = @($Workloads | Where-Object { $_ -cnotin @('scale', 'pathology', 'borrow') -and -not ($_ -ceq 'bsum' -and $SkipBsum) } | Select-Object -Unique)
    if ($dogfood.Count -or 'scale' -cin $Workloads) {
        $files = (Invoke-Child 'git' @('-C', $root, 'ls-files', '--', 'lib') $root $null).stdout.Split("`n", [StringSplitOptions]::RemoveEmptyEntries)
        foreach ($relative in $files) {
            if ($relative.Trim().EndsWith('/buk.lock')) { continue }
            $destination = Join-Path $runDirectory ("programs/" + $relative.Trim())
            $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination)
            Copy-Item -LiteralPath (Join-Path $root $relative.Trim()) -Destination $destination
        }
    }
    if ($dogfood.Count) {
        foreach ($name in $dogfood) {
            $program = New-DogfoodProgram $name (Get-RunRounds)
            New-DogfoodCases $program
            $programs.Add($program)
        }
    }
    foreach ($size in $(if ('scale' -cin $Workloads) { $Sizes | Sort-Object } else { @() })) {
        $programs.Add((New-GeneratedProgram 'buk' $size))
        if ($hasRust) { $programs.Add((New-GeneratedProgram 'rust' $size)) }
    }
    $pathologies = @(if ('pathology' -cin $Workloads) { New-PathologyPrograms }; if ('borrow' -cin $Workloads) { New-BorrowPrograms })
    foreach ($fixture in $pathologies) { $fixture | Add-Member -NotePropertyName frozenInputs -NotePropertyValue (Get-ProgramInputHashes $fixture) }
    if (-not $programs.Count -and -not $pathologies.Count) { throw 'no programs selected' }
    foreach ($program in $programs) { Freeze-ProgramInputs $program }
    # Before any timed work: a recipe repeat would otherwise fail the run only at its end.
    Assert-DistinctEdits @($programs | ForEach-Object { $_.recipeEdits })
    $toolchain = [ordered]@{
        bukc = $Bukc
        bukcSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $Bukc).Hash.ToLowerInvariant()
        repositoryCommit = (Invoke-Child 'git' @('-C', $root, 'rev-parse', 'HEAD') $root $null).stdout.Trim()
        rustc = if ($hasRust) { ((Invoke-Child 'rustc' @('-V') $root $rust.environment).stdout.Trim()) } else { $null }
        cargo = if ($hasRust) { ((Invoke-Child 'cargo' @('-V') $root $rust.environment).stdout.Trim()) } else { $null }
        rustLinker = $rust.toolset
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        processors = [Environment]::ProcessorCount
        candidateIdentity = $CandidateIdentity
        profiled = [bool]$Trace
        ordinaryBuilds = [bool]$OrdinaryBuilds
        profiler = if ($Trace) { (Get-Command dotnet-trace -ErrorAction Stop).Source } else { $null }
        environment = [ordered]@{}
        cachePolicy = 'private cache/key per compiler/program/round; limit 4294967296 bytes; dependency-warm removes only authenticated root entries; setup probes use disabled private caches'

        compilers = @(foreach ($compiler in $compilers) {
            $identity = Get-CompilerHashes $compiler.path
            [ordered]@{ label = $compiler.label; path = $compiler.path; profile = $compiler.profile; route = $compiler.route; gc = (Get-EffectiveGcMode $compiler.route); programs = $compiler.programs; binaryHashes = $identity }
        })
    }
    foreach ($name in @('DOTNET_gcServer', 'DOTNET_GCHeapCount', 'DOTNET_GCHeapHardLimit', 'DOTNET_TieredCompilation', 'DOTNET_TieredPGO', 'DOTNET_ReadyToRun', 'COMPlus_gcServer', 'COMPlus_GCHeapCount', 'COMPlus_GCHeapHardLimit', 'COMPlus_TieredCompilation', 'COMPlus_TieredPGO', 'COMPlus_ReadyToRun', 'BUK_LIBRARY_CACHE_ENTRIES', 'BUK_VERIFY', 'BUK_HOST')) {
        $toolchain.environment[$name] = [Environment]::GetEnvironmentVariable($name)
    }
    $samples = [Collections.Generic.List[object]]::new()
    $setups = [Collections.Generic.List[object]]::new()
    $sessionSamples = [Collections.Generic.List[object]]::new()
    $pathologySamples = [Collections.Generic.List[object]]::new()
    $completedRounds = 0
    # Interleaved: every round visits every program and scenario once, so
    # machine drift spreads over all cells instead of biasing one.
    # -ViaHost: round 0 warms the host on every scenario and is discarded.
    for ($round = $(if ($ViaHost) { 0 } else { 1 }); $round -le $Repeat; $round++) {
        foreach ($program in $programs) {
            Write-Host "round $round/$Repeat $($program.name)"
            if ($program.language -ceq 'buk') {
              $order = @($compilers)
              if ($round % 2 -eq 0) { [array]::Reverse($order) }
              foreach ($compiler in $order) {
                if ($compiler.programs -and $program.name -cnotin $compiler.programs) { continue }
                $Bukc = $compiler.path
                $compilerLabel = $compiler.label
                $compilerProfile = $compiler.profile
                $compilerRoute = $compiler.route
                Write-Host "  $compilerLabel"
                $cache = Join-Path $scratch "cache-$($program.name)-$compilerLabel-r$round"
                $keyDirectory = Join-Path $scratch "key-$($program.name)-$compilerLabel-r$round"
                if ($program.name -ceq 'std') {
                    # Cold bsum, then the private Kernel edit: the grant is re-issued as
                    # timed setup (bare `bukc authority grant`, no build) before the one
                    # measured rebuild, whose cache split proves Kernel and its dependents
                    # recompiled and which fails if PRJ032 remains.
                    try {
                        Set-ProgramSource $program
                        Grant-Program $program
                        $null = Measure-Buk $program 'cold' $cache $round
                        Set-ProgramSource $program -State 'private' -Round $round
                        Grant-Program $program
                        $null = Measure-Buk $program 'std-private-edit' $cache $round
                    }
                    finally { Set-ProgramSource $program }
                    Remove-ScaleScratch $cache
                    # The first build of the unedited program on a fresh store that holds only
                    # prepared Std: every Std package must hit (`bukc prepare` is
                    # PERF-PRODUCTS-001's; a historical baseline has no such command).
                    if ($compilerLabel -ceq 'candidate') {
                        $preparedCache = Join-Path $scratch "cache-$($program.name)-$compilerLabel-prepared-r$round"
                        Grant-Program $program
                        Publish-PreparedStd $program $preparedCache
                        $null = Measure-Buk $program 'prepared' $preparedCache $round
                        Remove-ScaleScratch $preparedCache
                    }
                    continue
                }
                if ($program.PSObject.Properties['real']) {
                    try {
                        Set-ProgramSource $program
                        Grant-Program $program
                        $null = Measure-Buk $program 'cold' $cache $round
                        $null = Measure-Buk $program 'unchanged' $cache $round
                        if ($OrdinaryBuilds) { $null = Measure-Buk $program 'missing-output' $cache $round }
                        Remove-ExecutableEntries $cache
                        $null = Measure-Buk $program 'dependency-warm' $cache $round
                        Set-ProgramSource $program -State 'private' -Round $round
                        if ($compilerLabel -cne 'candidate') { Grant-Program $program }
                        $null = Measure-Buk $program 'private-edit' $cache $round
                        Set-ProgramSource $program -State 'public' -Round $round
                        Grant-Program $program
                        $null = Measure-Buk $program 'public-dependent' $cache $round
                        Set-ProgramSource $program
                        Grant-Program $program
                        $null = Measure-Buk $program 'inspection' $cache $round
                        if ($SessionEdits -and $compilerLabel -ceq 'candidate') { Measure-SessionEdit $program $round }
                    }
                    finally { Set-ProgramSource $program }
                    continue
                }
                Set-ProgramSource $program
                Grant-Program $program
                $null = Measure-Buk $program 'cold' $cache $round
                $null = Measure-Buk $program 'warm' $cache $round
                if ($OrdinaryBuilds) { $null = Measure-Buk $program 'missing-output' $cache $round }
                Set-ProgramSource $program -Edited -Round $round
                if ($compilerLabel -cne 'candidate') { Grant-Program $program }
                $null = Measure-Buk $program 'edit' $cache $round
                Set-ProgramSource $program
                if ($SessionEdits -and $compilerLabel -ceq 'candidate') { Measure-SessionEdit $program $round }
                Remove-ScaleScratch $cache
              }
            }
            else {
                $target = Join-Path $scratch "target-$($program.name)-r$round"
                $checkTarget = Join-Path $scratch "check-$($program.name)-r$round"
                Set-ProgramSource $program
                $null = Measure-Cargo $program 'cold' @('build', '-q') $target $round -Run
                $null = Measure-Cargo $program 'warm' @('build', '-q') $target $round -Run
                Set-ProgramSource $program -Edited -Round $round
                $null = Measure-Cargo $program 'edit' @('build', '-q') $target $round -Run
                Set-ProgramSource $program
                $null = Measure-Cargo $program 'check-cold' @('check', '-q') $checkTarget $round
                Set-ProgramSource $program -Edited -Round $round
                $null = Measure-Cargo $program 'check-edit' @('check', '-q') $checkTarget $round
                Set-ProgramSource $program
                foreach ($directory in @($target, $checkTarget)) { Remove-ScaleScratch $directory }
            }
        }
        foreach ($fixture in $pathologies) {
            Write-Host "round $round/$Repeat pathology $($fixture.name)"
            $order = @($compilers)
            if ($round % 2 -eq 0) { [array]::Reverse($order) }
            foreach ($compiler in $order) {
                if ($compiler.programs) { continue }
                $Bukc = $compiler.path; $compilerLabel = $compiler.label; $compilerProfile = $compiler.profile; $compilerRoute = $compiler.route
                Measure-Pathology $fixture $round
            }
        }
        # A run that fails later still leaves every completed round.
        $completedRounds = $round
        Write-ScalePartialResults
    }

    Assert-DistinctEdits $samples
    # The -ViaHost warm-up round is evidence of the run, never of a cell.
    $warmupSamples = @($samples | Where-Object { $_.round -eq 0 }) + @($pathologySamples | Where-Object { $_.round -eq 0 })
    foreach ($list in @($samples, $pathologySamples)) { foreach ($warmup in @($list | Where-Object { $_.round -eq 0 })) { [void] $list.Remove($warmup) } }
    if (@($samples | Where-Object { $_.validity -cne 'valid' }).Count -or @($setups | Where-Object { $_.validity -cne 'valid' }).Count -or @($sessionSamples | Where-Object { $_.validity -cne 'valid' }).Count -or @($pathologySamples | Where-Object { $_.validity -cne 'valid' }).Count) { throw 'invalid evidence cannot produce a scorecard' }
    foreach ($compiler in $toolchain.compilers) {
        if (($compiler.binaryHashes | ConvertTo-Json -Compress) -cne ((Get-CompilerHashes $compiler.path) | ConvertTo-Json -Compress)) { throw "compiler changed during benchmark: $($compiler.label)" }
    }
    $comparisons = @(foreach ($candidate in $samples | Where-Object { $_.tool -ceq 'bukc-candidate' }) {
        $baseline = @($samples | Where-Object { $_.tool -ceq 'bukc-baseline' -and $_.program -ceq $candidate.program -and $_.scenario -ceq $candidate.scenario -and $_.round -eq $candidate.round })
        if (-not $baseline.Count) { continue }
        $baseline = $baseline[0]
        if (($baseline.fixtureHashesBefore | ConvertTo-Json -Compress) -cne ($candidate.fixtureHashesBefore | ConvertTo-Json -Compress)) { throw 'paired source fixtures differ' }
        # Explicit profile pricing still requires identical fixtures and every runtime
        # oracle. Native bytes can differ across policies; same-policy comparisons
        # retain the full historical native and BKI content check.
        if (-not (Assert-PairedProducts $baseline $candidate "$($candidate.program) $($candidate.scenario)")) { continue }
        if ($Trace) { continue }
        [ordered]@{ program = $candidate.program; scenario = $candidate.scenario; round = $candidate.round
            wallSpeedup = $baseline.wallMilliseconds / $candidate.wallMilliseconds
            cpuSpeedup = Get-Ratio $baseline.processCpuMilliseconds $candidate.processCpuMilliseconds
            hostCpuSpeedup = Get-Ratio $baseline.hostProcessCpuMilliseconds $candidate.hostProcessCpuMilliseconds
            allocationReduction = if ($null -ne $candidate.gcAllocatedBytes -and $candidate.gcAllocatedBytes -gt 0) { $baseline.gcAllocatedBytes / $candidate.gcAllocatedBytes } else { $null } }
    })
    $cells = @(Get-ScaleCells $programs $samples)
    $workflowScenarios = @('cold', 'unchanged', 'private-edit', 'public-dependent', 'inspection')
    $workflows = @(foreach ($program in $programs | Where-Object { $_.PSObject.Properties['real'] -and $_.name -cne 'std' }) {
        foreach ($compiler in $compilers | Where-Object { -not $_.programs -or $program.name -cin $_.programs }) {
            for ($round = 1; $round -le $Repeat; $round++) {
                $parts = @($samples | Where-Object { $_.program -ceq $program.name -and $_.tool -ceq "bukc-$($compiler.label)" -and $_.round -eq $round -and $_.scenario -cin $workflowScenarios })
                if ($parts.Count -ne $workflowScenarios.Count) { throw 'incomplete practical workflow' }
                $setup = @($setups | Where-Object { $_.program -ceq $program.name -and $_.compiler -ceq $compiler.label -and $_.round -eq $round } | ForEach-Object { $_.invocations | ForEach-Object { $_.result.milliseconds } })
                $compileWall = (@($parts | ForEach-Object wallMilliseconds) | Measure-Object -Sum).Sum
                $setupWall = ($setup | Measure-Object -Sum).Sum
                [ordered]@{ program = $program.name; compiler = $compiler.label; round = $round; scenarios = $workflowScenarios; sampleIds = @($parts | ForEach-Object id); compilerWallMilliseconds = $compileWall; setupWallMilliseconds = $setupWall; wallMilliseconds = $compileWall + $setupWall }
            }
        }
    })
    $workflowComparisons = @(foreach ($candidate in $workflows | Where-Object { $_.compiler -ceq 'candidate' }) {
        $baseline = @($workflows | Where-Object { $_.compiler -ceq 'baseline' -and $_.program -ceq $candidate.program -and $_.round -eq $candidate.round })
        if (-not $Trace -and $baseline.Count -eq 1 -and $Optimization -ceq $BaselineOptimization) { [ordered]@{ program = $candidate.program; round = $candidate.round; wallSpeedup = $baseline[0].wallMilliseconds / $candidate.wallMilliseconds } }
    })
    $pathologyCells = @(foreach ($fixture in $pathologies) {
        foreach ($tool in @($pathologySamples | Where-Object { $_.fixture -ceq $fixture.name } | ForEach-Object { $_.tool } | Sort-Object -Unique)) {
            $group = @($pathologySamples | Where-Object { $_.fixture -ceq $fixture.name -and $_.tool -ceq $tool })
            $walls = @($group | ForEach-Object { $_.wallMilliseconds })
            # Exclusive phase spans of the builds that produced a report (medians by phase name).
            $reported = @($group | Where-Object { $_.report })
            $phases = [ordered]@{}
            foreach ($name in @($reported | ForEach-Object { $_.report.phases.Keys } | Sort-Object -Unique)) {
                $phases[$name] = Get-Median @($reported | ForEach-Object { if ($_.report.phases.Contains($name)) { $_.report.phases[$name].exclusive } else { 0 } })
            }
            [ordered]@{ fixture = $fixture.name; shape = $fixture.shape; statements = $fixture.statements; dimensions = $fixture.dimensions; tool = $tool; samples = $group.Count; outcomes = @($group | ForEach-Object { $_.outcome }); medianMilliseconds = Get-Median $walls; minMilliseconds = ($walls | Measure-Object -Minimum).Minimum; maxMilliseconds = ($walls | Measure-Object -Maximum).Maximum; processCpuMilliseconds = Get-TelemetrySummary $group 'processCpuMilliseconds'; peakWorkingSetBytes = Get-TelemetrySummary $group 'peakWorkingSetBytes'; medianExclusivePhaseMilliseconds = $phases }
        }
    })
    $growthFits = @(Get-PathologyGrowthFits $pathologyCells)
    $result = [ordered]@{
        schemaVersion = 'buk.compile-scale.v2'
        seed = $Seed; repeat = $Repeat; sizes = if ('scale' -cin $Workloads) { @($Sizes) } else { @() }; requestedWorkloads = $requestedWorkloads; workloads = $Workloads
        toolchain = $toolchain
        noisePolicy = "interleaved rounds (every program, compiler and scenario once per round; alternate compiler order), medians of $Repeat; wall time of the compiler process minus the program run; Buk process CPU time recorded; cold cells carry no phase split; shared machine"
        phaseGroupingPolicy = 'name-aggregated exclusive phases may overlap inclusive dependency/root totals; no exact wall-time partition or residual other is claimed'
        profilePolicy = 'Trace runs are diagnostic only. Cross-profile runs price distinct policies with identical fixtures and runtime oracles; native parity and speedup ratios apply only to matching codegen profiles. Compiler/profile identities, native sizes and raw samples are retained.'
        comparisons = $comparisons
        workflowPolicy = 'cold -> unchanged -> private implementation edit -> consumed public-contract edit/dependent rebuild -> facts check; all required grant setup included; forced dependency-warm diagnostic reported separately; executable oracle processes excluded'
        workflows = $workflows; workflowComparisons = $workflowComparisons
        cells = @($cells)
        samples = @($samples)
        warmupSamples = @($warmupSamples)
        routePolicy = 'ruling R10: candidate rows run the image client bukc (one-shot with BUK_HOST=0, or with -ViaHost against a warmed compile host that the client route record names for each sample, PERF-PRODUCTS-001 R56; round 0 is a discarded warm-up); candidate-direct runs bukc-host directly for bsum (informative, ruling R24). GC differs by route (decision SGC1, PERF-VERIFY-001 T3.16(b)): the client starts its host with server GC unless DOTNET_gcServer is set, while its one-shot child and a direct bukc-host keep their workstation runtimeconfig; each compiler records its effective mode in gc. Edits (T3.16): every round applies its own private, public and Kernel edit (content derived from the seed and the round; samples carry editIdentity, distinct across rounds), and an edit row must do the compile work (no executable memory or store hit, compile spans present), while cold, dependency-warm and prepared accept a warmed host''s memory hits'
        setups = @($setups)
        sessionPolicy = 'supplemental candidate-only retained edits; independent caches; fixed fresh-before-reused order; current snapshot/work equality and object-byte parity; no runtime execution or historical workflow ratio'
        sessionSamples = @($sessionSamples)
        pathologyPolicy = 'one cold ordinary build per fixture, compiler and round (private cache), then one run that must exit 42; outcomes are reported, never thrown; compiler timeout ' + $PathologyTimeoutSeconds + ' s'
        pathologyCells = @($pathologyCells)
        pathologyGrowthPolicy = 'least-squares slope of log(median ms) over log(statement count), per shape and compiler, over counts whose every sample is ok; phases use median exclusive spans; points with a zero span are skipped; summary.txt lists phases reaching 50 ms'
        pathologyGrowth = @($growthFits)
        pathologySamples = @($pathologySamples)
    }
    Write-ScaleJson (Join-Path $runDirectory 'results.json') $result

    $table = [Text.StringBuilder]::new()
    $format = '{0,-12} {1,7} {2,-10} {3,9} {4,8} {5,8} {6,8} {7,7} {8,7} {9,8} {10,7} {11,7} {12,7} {13,8} {14,6} {15,6} {16,7} {17,6} {18,12} {19,7}'
    $null = $table.AppendLine(($format -f 'program', 'lines', 'scenario', 'median s', 'lines/s', 'alloc GB', 'peak MB', 'deps', 'root', 'imports', 'bind', 'hir', 'mir', 'codegen', 'link', 'other', 'jit n', 'jit s', 'gc 0/1/2', 'pause s'))
    # Absolute process JIT and GC counters (medians); historical compilers report none.
    $runtime = {
        param($cell)
        if (-not $cell.Contains('medianjitCompiledMethods') -or $null -eq $cell.medianjitCompiledMethods) { return @('-', '-', '-', '-') }
        return @(('{0:0}' -f $cell.medianjitCompiledMethods), ('{0:0.00}' -f ($cell.medianjitMilliseconds / 1000)), ('{0:0}/{1:0}/{2:0}' -f $cell.mediangcGen0Collections, $cell.mediangcGen1Collections, $cell.mediangcGen2Collections), ('{0:0.00}' -f ($cell.mediangcPauseMilliseconds / 1000)))
    }
    foreach ($cell in $cells) {
        $seconds = $cell.medianMilliseconds / 1000
        $label = if ($cell.language -ceq 'buk') { "$($cell.program)/$($cell.tool.Replace('bukc-', ''))" } else { $cell.program }
        $row = @($label, $cell.lines, $cell.scenario, ('{0:0.00}' -f $seconds), ('{0:0}' -f ($cell.lines / [Math]::Max($seconds, 0.001))))
        if ($cell.Contains('medianGroups')) {
            $g = $cell.medianGroups
            $row += @($(if ($null -ne $cell.medianAllocatedBytes) { '{0:0.0}' -f ($cell.medianAllocatedBytes / 1e9) } else { '-' }), $(if ($null -ne $cell.medianPeakWorkingSetBytes) { '{0:0}' -f ($cell.medianPeakWorkingSetBytes / 1e6) } else { '-' }))
            $row += @($g.dependencies, $cell.medianRootMilliseconds) | ForEach-Object { '{0:0.0}' -f ($_ / 1000) }
            # Detailed groups can overlap the inclusive dependency/root totals.
            if ($cell.scenario -ceq 'cold') { $row += @('-', '-', '-', '-', '-', ('{0:0.0}' -f ($g.link / 1000)), '-') }
            else { $row += @($g.imports, ($g.parse + $g.bind), $g.hir, $g.mir, ($g.codegen + $g.projection), $g.link) | ForEach-Object { '{0:0.0}' -f ($_ / 1000) }; $row += '-' }
        }
        else { $row += @('-', '-', '-', '-', '-', '-', '-', '-', '-', '-', '-') }
        $row += & $runtime $cell
        $null = $table.AppendLine(($format -f $row))
    }
    if ($pathologyCells.Count) {
        $null = $table.AppendLine()
        $null = $table.AppendLine(('{0,-22} {1,-10} {2,9} {3,9} {4,9}  {5}' -f 'pathology', 'tool', 'median s', 'min s', 'max s', 'outcomes'))
        foreach ($cell in $pathologyCells) {
            $null = $table.AppendLine(('{0,-22} {1,-10} {2,9:0.00} {3,9:0.00} {4,9:0.00}  {5}' -f $cell.fixture, $cell.tool.Replace('bukc-', ''), ($cell.medianMilliseconds / 1000), ($cell.minMilliseconds / 1000), ($cell.maxMilliseconds / 1000), ($cell.outcomes -join ',')))
            # The five largest exclusive phases of the cell (median ms).
            $top = @($cell.medianExclusivePhaseMilliseconds.GetEnumerator() | Sort-Object { -$_.Value } | Select-Object -First 5 | ForEach-Object { '{0}={1:0}' -f $_.Key, $_.Value })
            if ($top.Count) { $null = $table.AppendLine(('{0,-22} exclusive ms: {1}' -f '', ($top -join ' '))) }
        }
    }
    foreach ($growth in $growthFits) {
        $null = $table.AppendLine()
        $null = $table.AppendLine(('growth {0} {1} over {2}: wall exponent {3:0.00}' -f $growth.shape, $growth.tool.Replace('bukc-', ''), ($growth.statements -join '/'), $growth.wallExponent))
        # Phases that reach 50 ms at some count; results.json keeps every exponent.
        foreach ($phase in $growth.phaseExponents.GetEnumerator() | Where-Object { $null -ne $_.Value -and $growth.phaseLargestMilliseconds[$_.Key] -ge 50 } | Sort-Object { -$_.Value }) {
            $null = $table.AppendLine(('  {0,-40} {1,6:0.00}  (max {2:0} ms)' -f $phase.Key, $phase.Value, $growth.phaseLargestMilliseconds[$phase.Key]))
        }
    }
    [IO.File]::WriteAllText((Join-Path $runDirectory 'summary.txt'), $table.ToString().Replace("`r`n", "`n"), $utf8)
    Write-Host $table.ToString()
    Write-Host "RESULTS $(Join-Path $runDirectory 'results.json')"
}
finally {
    # The run started the host through the client; it stops it, never another's.
    if ($ViaHost) { foreach ($process in Get-ServingHosts) { try { $process.Kill($true); $process.WaitForExit() } catch { Write-Warning "compile host $($process.Id) was not stopped: $($_.Exception.Message)" } } }
    $env:BUK_HOST = $priorHostSetting
    Remove-ScaleScratch $scratch
}
