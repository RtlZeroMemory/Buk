# What this file is: the compile-time scaling measurement of COMPILE-SCALE-001,
# run by `pwsh ./tools/buk.ps1 scale`.
# What it does: generates the Buk and Rust scaling programs with
# tools/generate-scale.ps1, copies bsum as the real-code point, then measures
# each program in interleaved rounds: a cold build (empty compiler cache), a warm
# build (the same cache, no change) and a rebuild after a one-module edit, plus
# `cargo build` (cold, no-op, one-module edit) and `cargo check` for Rust. Every
# built program runs and its exit code and stdout are checked against the
# generator's model. It writes results.json (every sample and the per-cell
# medians) and prints a readable table.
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
    [string] $RepositoryRoot,
    [string] $OutputDirectory,
    [int[]] $Sizes = @(1000, 5000, 20000, 50000),
    [ValidateRange(1, 20)] [int] $Repeat = 3,
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,
    [switch] $SkipRust,
    [switch] $SkipBsum,
    [switch] $SelfTest
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)

# ---- Processes ----

# Runs one child process with the given extra environment and returns its exit
# code, wall time and output. Both pipes drain concurrently. Standard input is an
# empty pipe, so a measured program that reads it (bsum without arguments) sees
# end of input instead of waiting on the console.
function Invoke-Child([string] $File, [string[]] $Arguments, [string] $Directory, [hashtable] $Environment) {
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.WorkingDirectory = $Directory
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardInput = $true
    if ($Environment) { foreach ($entry in $Environment.GetEnumerator()) { $start.Environment[$entry.Key] = $entry.Value } }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.Close()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $timer.Stop()
        return [pscustomobject]@{ exitCode = $process.ExitCode; milliseconds = $timer.Elapsed.TotalMilliseconds; stdout = $stdout.GetAwaiter().GetResult(); stderr = $stderr.GetAwaiter().GetResult() }
    }
    finally { $process.Dispose() }
}

# The compiler environment of one measurement: a private cache and key.
# The size cap is pinned so a caller's BUK_CACHE_MAX_BYTES (0 turns the store off)
# can never turn a warm cell into a cold one.
function Get-BukEnvironment([string] $Cache) { return @{ BUK_CACHE_DIR = $Cache; BUK_CACHE_KEY_DIR = $keyDirectory; BUK_CACHE_MAX_BYTES = '4294967296' } }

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

# The Buk packages a manifest depends on, transitively, by path dependency.
function Get-DependencyClosure([string] $Manifest) {
    $seen = [Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $pending = [Collections.Generic.Queue[string]]::new()
    $pending.Enqueue([IO.Path]::GetFullPath($Manifest))
    while ($pending.Count) {
        $current = $pending.Dequeue()
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($current), 'path\s*=\s*"(?<path>[^"]+)"')) {
            $dependency = [IO.Path]::GetFullPath((Join-Path (Join-Path (Split-Path -Parent $current) $match.Groups['path'].Value) 'buk.toml'))
            if ($seen.Add($dependency)) { $pending.Enqueue($dependency) }
        }
    }
    return @($seen)
}

function New-GeneratedProgram([string] $Language, [int] $Lines) {
    $directory = Join-Path $runDirectory "programs/$Language-$Lines"
    $arguments = @('-NoProfile', '-NonInteractive', '-File', (Join-Path $root 'tools/generate-scale.ps1'), '-Lines', $Lines, '-Language', $Language, '-Seed', $Seed, '-OutputDirectory', $directory)
    if ($Language -ceq 'buk') { $arguments += @('-StdRoot', (Join-Path $root 'lib')) }
    $run = Invoke-Child (Get-Process -Id $PID).Path $arguments $root $null
    if ($run.exitCode -ne 0) { throw "generate-scale.ps1 failed for $Language $Lines`: $($run.stderr.Trim())" }
    $description = Get-Content -LiteralPath (Join-Path $directory 'scale.json') -Raw | ConvertFrom-Json
    return [pscustomobject]@{
        name = "$Language-$Lines"; language = $Language; size = $Lines; directory = $directory; lines = $description.lines
        modules = $description.files; expectedExit = $description.expectedExit; expectedStdout = $description.expectedStdout
        editPath = $description.edit.path; editReplacement = $description.edit.replacement; editStdout = $description.edit.expectedStdout; editExit = $null
        base = [IO.File]::ReadAllText((Join-Path $directory $description.edit.path))
    }
}

# bsum as real code: a copy (tracked files are never edited) whose dependency
# paths point back at lib/. Its one-module edit appends a comment line.
function New-BsumProgram {
    $source = Join-Path $root 'dogfood/bsum'
    $directory = Join-Path $runDirectory 'programs/bsum'
    $null = New-Item -ItemType Directory -Path (Join-Path $directory 'src')
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $source 'src') -File) { Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $directory "src/$($file.Name)") }
    $lib = [IO.Path]::GetRelativePath($directory, (Join-Path $root 'lib')).Replace('\', '/')
    $manifest = [IO.File]::ReadAllText((Join-Path $source 'buk.toml')).Replace('"../../lib/', """$lib/")
    [IO.File]::WriteAllText((Join-Path $directory 'buk.toml'), $manifest, $utf8)
    $editPath = 'src/aggregate.buk'
    $base = [IO.File]::ReadAllText((Join-Path $directory $editPath))
    $null = New-Item -ItemType Directory -Path (Join-Path $directory 'edit/src')
    [IO.File]::WriteAllText((Join-Path $directory "edit/$editPath"), $base + "// compile-scale edit`n", $utf8)
    $std = @(Get-DependencyClosure (Join-Path $directory 'buk.toml'))
    return [pscustomobject]@{
        name = 'bsum'; language = 'buk'; size = 0; directory = $directory; lines = (Get-SourceLines (Join-Path $directory 'src') '*.buk')
        modules = @(Get-ChildItem -LiteralPath (Join-Path $directory 'src') -File).Count; expectedExit = 0; expectedStdout = $null
        editPath = $editPath; editReplacement = "edit/$editPath"; editStdout = $null; editExit = 0; base = $base
        stdPackages = $std.Count
        stdLines = (@($std | ForEach-Object { Get-SourceLines (Join-Path (Split-Path -Parent $_) 'src') '*.buk' }) | Measure-Object -Sum).Sum
    }
}

function Set-ProgramSource($Program, [switch] $Edited) {
    $text = if ($Edited) { [IO.File]::ReadAllText((Join-Path $Program.directory $Program.editReplacement)) } else { $Program.base }
    [IO.File]::WriteAllText((Join-Path $Program.directory $Program.editPath), $text, $utf8)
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

# Issues the resolved-authority grant a generated or copied program needs: a
# build without the grant stops at PRJ032 before compiling and names the exact
# command. Only a grant for this program's own manifest and Std packages is
# admitted. The probe runs once with the cache off, so it never warms a measured
# cache; the grant is not re-probed (a confirming build would compile the whole
# program), and a grant that is still insufficient fails the measurement itself.
function Grant-Program($Program) {
    $manifest = Join-Path $Program.directory 'buk.toml'
    $out = Join-Path $scratch ('grant-' + [Guid]::NewGuid().ToString('N'))
    $probe = Invoke-Child $Bukc @('build', $manifest, '--out', $out) $Program.directory @{ BUK_CACHE_MAX_BYTES = '0'; BUK_CACHE_KEY_DIR = $keyDirectory }
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
    $commands = @([regex]::Matches($probe.stdout + $probe.stderr, 'run: bukc authority grant (?<rest>[^\r\n]+)') | ForEach-Object { $_.Groups['rest'].Value.Trim() } | Sort-Object -Unique)
    if (-not $commands.Count) {
        if ($probe.exitCode -ne 0) { throw "$($Program.name) does not build: $(($probe.stdout + $probe.stderr).Trim())" }
        return
    }
    foreach ($command in $commands) {
        $tokens = ConvertTo-AdmittedGrant $command $manifest
        $grant = Invoke-Child $Bukc (@('authority', 'grant') + $tokens) $Program.directory $null
        if ($grant.exitCode -ne 0) { throw "grant for $($Program.name) failed: $($grant.stderr.Trim())" }
    }
}

# ---- Samples ----

# Exclusive span times per phase group. The sf-* spans of compileSourceFreeModules
# also run for dependency libraries inside compile-dependencies, so the split is
# exact only when no library compiles: warm and edit builds, whose dependencies
# are cache hits. A cold build reports the dependency compile and the root
# compile (compile-consumer) as wholes.
$PhaseGroups = [ordered]@{
    imports = @('sf-import-prepare', 'import-admission-miss', 'import-admission-hit', 'import-parse')
    parse = @('sf-parse')
    bind = @('sf-bind')
    hir = @('sf-hir-lower', 'sf-hir-verify')
    mir = @('sf-mir-lower', 'sf-mir-instantiate', 'sf-mir-specialize', 'sf-mir-primitive', 'sf-mir-codegen-ready')
    projection = @('sf-projection', 'preliminary-projection', 'final-projection', 'package-interface-emit')
    codegen = @('source-free-abi-plan', 'llvm-emit')
    link = @('link-plan', 'link-verify', 'link-execute')
    render = @('render-hir', 'render-mir')
}

function Measure-Buk($Program, [string] $Scenario, [string] $Cache, [int] $Round) {
    $id = "$($Program.name)-$Scenario-r$Round"
    $json = Join-Path $scratch "$id.json"
    $out = Join-Path $scratch "$id-out"
    $run = Invoke-Child $Bukc @('measure', 'native', (Join-Path $Program.directory 'buk.toml'), '--out', $json, '--build-out', $out) $Program.directory (Get-BukEnvironment $Cache)
    if ($run.exitCode -ne 0) { throw "bukc measure failed for $id`: $(($run.stdout + $run.stderr).Trim())" }
    $compiler = Get-Content -LiteralPath $json -Raw | ConvertFrom-Json
    $phases = [ordered]@{}
    foreach ($phase in $compiler.phases) { $phases[$phase.name] = [ordered]@{ inclusive = $phase.inclusiveMilliseconds; exclusive = $phase.exclusiveMilliseconds; allocated = $phase.allocatedBytes; calls = $phase.callCount } }
    $sum = { param($names) (@($names | Where-Object { $phases.Contains($_) } | ForEach-Object { $phases[$_].exclusive }) | Measure-Object -Sum).Sum }
    $dependencies = if ($phases.Contains('compile-dependencies')) { $phases['compile-dependencies'].inclusive } else { 0 }
    $root = if ($phases.Contains('compile-consumer')) { $phases['compile-consumer'].inclusive } else { 0 }
    $runtime = if ($compiler.runtimeWallMilliseconds) { $compiler.runtimeWallMilliseconds } else { 0 }
    # The compile excludes the program run that `measure native` appends.
    $compile = $run.milliseconds - $runtime
    $cacheHits = if ($phases.Contains('library-store-hit')) { $phases['library-store-hit'].calls } else { 0 }
    # A warm or edit build must take every dependency from the private cache.
    if ($Scenario -cne 'cold' -and $cacheHits -eq 0) { throw "$id took no dependency from the private cache; the warm cell would be a cold build" }
    # A cold build compiles dependency libraries through the same sf-* spans, so it
    # carries only the groups that do not overlap compile-dependencies.
    $groups = [ordered]@{ dependencies = $dependencies }
    if ($Scenario -ceq 'cold') { $groups.link = & $sum $PhaseGroups.link }
    else {
        foreach ($group in $PhaseGroups.GetEnumerator()) { $groups[$group.Key] = & $sum $group.Value }
        $groups.other = [Math]::Max(0, $compile - (@($groups.Values) | Measure-Object -Sum).Sum)
    }
    $executable = Get-ChildItem -LiteralPath $out -Filter '*.exe' -File | Select-Object -First 1
    if (-not $executable) { $executable = Get-ChildItem -LiteralPath $out -File | Where-Object { -not $_.Extension } | Select-Object -First 1 }
    $check = Invoke-Child $executable.FullName @() $Program.directory $null
    Remove-Item -LiteralPath $out -Recurse -Force
    foreach ($evidence in @("$id.raw.ll", "$id.optimized.ll")) { $path = Join-Path $scratch $evidence; if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
    return [ordered]@{
        program = $Program.name; language = 'buk'; tool = 'bukc'; scenario = $Scenario; round = $Round
        wallMilliseconds = $compile; hostWallMilliseconds = $run.milliseconds; compilerWallMilliseconds = $compiler.wallMilliseconds
        processCpuMilliseconds = $compiler.processCpuMilliseconds; gcAllocatedBytes = $compiler.gcAllocatedBytes; peakWorkingSetBytes = $compiler.peakWorkingSetBytes
        rootMilliseconds = $root; exitCode = $check.exitCode; stdout = $check.stdout
        phaseSplitExact = $Scenario -cne 'cold'; groups = $groups; phases = $phases; cacheHits = $cacheHits
    }
}

function Measure-Cargo($Program, [string] $Scenario, [string[]] $Arguments, [string] $Target, [int] $Round, [switch] $Run) {
    $environment = @{} + $rust.environment
    $environment.CARGO_TARGET_DIR = $Target
    $environment.CARGO_INCREMENTAL = '1'
    $build = Invoke-Child 'cargo' $Arguments $Program.directory $environment
    if ($build.exitCode -ne 0) { throw "cargo $($Arguments -join ' ') failed for $($Program.name): $($build.stderr.Trim())" }
    $sample = [ordered]@{ program = $Program.name; language = 'rust'; tool = "cargo $($Arguments[0])"; scenario = $Scenario; round = $Round; wallMilliseconds = $build.milliseconds; exitCode = $null; stdout = $null }
    if ($Run) {
        $check = Invoke-Child (Join-Path $Target ('debug/scale_program' + $(if ($IsWindows) { '.exe' } else { '' }))) @() $Program.directory $null
        $sample.exitCode = $check.exitCode
        $sample.stdout = $check.stdout
    }
    return $sample
}

function Assert-Output($Program, $Sample, [switch] $Edited) {
    if ($null -eq $Sample.exitCode) { return }
    $stdout = if ($Edited) { $Program.editStdout } else { $Program.expectedStdout }
    $exit = if ($Edited) { $Program.editExit } else { $Program.expectedExit }
    $actual = $Sample.stdout.Replace("`r`n", "`n")
    if ($null -ne $stdout -and $actual -cne $stdout) { throw "$($Program.name) $($Sample.scenario) printed '$($actual.Trim())', expected '$($stdout.Trim())'" }
    if ($null -ne $exit -and $Sample.exitCode -ne $exit) { throw "$($Program.name) $($Sample.scenario) exited $($Sample.exitCode), expected $exit" }
}

# ---- Run ----

function Get-Median([double[]] $Values) {
    $sorted = @($Values | Sort-Object)
    if (-not $sorted.Count) { return $null }
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

function Invoke-SelfTest {
    $manifest = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) 'scale self test/buk.toml'))
    $admitted = ConvertTo-AdmittedGrant ('"' + $manifest + '" Buk.Std.Kernel Buk.Std.Sys.Console') $manifest
    if (($admitted -join '|') -cne ($manifest, 'Buk.Std.Kernel', 'Buk.Std.Sys.Console' -join '|')) { throw 'grant admission did not keep a quoted manifest path with spaces' }
    $other = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) 'other/buk.toml'))
    foreach ($hostile in @("`"$other`" Buk.Std.Kernel", "`"$manifest`" Evil.Package", "`"$manifest`" Buk.Std.Kernel --force", "`"$manifest`"", "`"$manifest`" Buk.Std.Kernel;calc")) {
        $refused = $false
        try { $null = ConvertTo-AdmittedGrant $hostile $manifest } catch { $refused = $_.Exception.Message -like 'refused grant command*' }
        if (-not $refused) { throw "grant admission accepted: $hostile" }
    }
    foreach ($case in @(@{ values = @(3.0); median = 3.0 }, @{ values = @(4.0, 1.0); median = 2.5 }, @{ values = @(5.0, 1.0, 3.0); median = 3.0 }, @{ values = @(8.0, 2.0, 6.0, 4.0); median = 5.0 })) {
        if ((Get-Median $case.values) -ne $case.median) { throw "median of $($case.values -join ',') is not $($case.median)" }
    }
    if ($null -ne (Get-Median @())) { throw 'the median of no values is not null' }
    Write-Host 'PASS compile-scale self-test'
}

if ($SelfTest) { Invoke-SelfTest; return }
if (-not $Bukc -or -not $RepositoryRoot -or -not $OutputDirectory) { throw 'compile-scale.ps1 requires -Bukc, -RepositoryRoot and -OutputDirectory (or -SelfTest)' }
$root = [IO.Path]::GetFullPath($RepositoryRoot)
$runDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $runDirectory) { if (@(Get-ChildItem -LiteralPath $runDirectory -Force).Count) { throw "output directory $runDirectory is not empty" } }
else { $null = New-Item -ItemType Directory -Path $runDirectory }
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('buk-scale-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$keyDirectory = Join-Path $scratch 'key'

try {
    $rust = Get-RustEnvironment
    $programs = [Collections.Generic.List[object]]::new()
    if (-not $SkipBsum) { $programs.Add((New-BsumProgram)) }
    foreach ($size in ($Sizes | Sort-Object)) {
        $programs.Add((New-GeneratedProgram 'buk' $size))
        if (-not $SkipRust) { $programs.Add((New-GeneratedProgram 'rust' $size)) }
    }
    $toolchain = [ordered]@{
        bukc = $Bukc
        bukcSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $Bukc).Hash.ToLowerInvariant()
        repositoryCommit = (Invoke-Child 'git' @('-C', $root, 'rev-parse', 'HEAD') $root $null).stdout.Trim()
        rustc = if ($SkipRust) { $null } else { ((Invoke-Child 'rustc' @('-V') $root $rust.environment).stdout.Trim()) }
        cargo = if ($SkipRust) { $null } else { ((Invoke-Child 'cargo' @('-V') $root $rust.environment).stdout.Trim()) }
        rustLinker = $rust.toolset
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        processors = [Environment]::ProcessorCount
    }
    $samples = [Collections.Generic.List[object]]::new()
    # Interleaved: every round visits every program and scenario once, so
    # machine drift spreads over all cells instead of biasing one.
    for ($round = 1; $round -le $Repeat; $round++) {
        foreach ($program in $programs) {
            Write-Host "round $round/$Repeat $($program.name)"
            if ($program.language -ceq 'buk') {
                $cache = Join-Path $scratch "cache-$($program.name)-r$round"
                Set-ProgramSource $program
                Grant-Program $program
                $sample = Measure-Buk $program 'cold' $cache $round; Assert-Output $program $sample; $samples.Add($sample)
                $sample = Measure-Buk $program 'warm' $cache $round; Assert-Output $program $sample; $samples.Add($sample)
                Set-ProgramSource $program -Edited
                Grant-Program $program
                $sample = Measure-Buk $program 'edit' $cache $round; Assert-Output $program $sample -Edited; $samples.Add($sample)
                Set-ProgramSource $program
                Remove-Item -LiteralPath $cache -Recurse -Force
            }
            else {
                $target = Join-Path $scratch "target-$($program.name)-r$round"
                $checkTarget = Join-Path $scratch "check-$($program.name)-r$round"
                Set-ProgramSource $program
                $sample = Measure-Cargo $program 'cold' @('build', '-q') $target $round -Run; Assert-Output $program $sample; $samples.Add($sample)
                $sample = Measure-Cargo $program 'warm' @('build', '-q') $target $round -Run; Assert-Output $program $sample; $samples.Add($sample)
                Set-ProgramSource $program -Edited
                $sample = Measure-Cargo $program 'edit' @('build', '-q') $target $round -Run; Assert-Output $program $sample -Edited; $samples.Add($sample)
                Set-ProgramSource $program
                $samples.Add((Measure-Cargo $program 'check-cold' @('check', '-q') $checkTarget $round))
                Set-ProgramSource $program -Edited
                $samples.Add((Measure-Cargo $program 'check-edit' @('check', '-q') $checkTarget $round))
                Set-ProgramSource $program
                foreach ($directory in @($target, $checkTarget)) { Remove-Item -LiteralPath $directory -Recurse -Force }
            }
        }
        # A run that fails later still leaves every completed round.
        [IO.File]::WriteAllText((Join-Path $runDirectory 'results.partial.json'), ([ordered]@{ schemaVersion = 'buk.compile-scale.v1'; seed = $Seed; repeat = $Repeat; completedRounds = $round; sizes = @($Sizes); toolchain = $toolchain; samples = @($samples) } | ConvertTo-Json -Depth 8).Replace("`r`n", "`n") + "`n", $utf8)
    }

    $cells = foreach ($program in $programs) {
        foreach ($scenario in @('cold', 'warm', 'edit', 'check-cold', 'check-edit')) {
            $group = @($samples | Where-Object { $_.program -ceq $program.name -and $_.scenario -ceq $scenario })
            if (-not $group.Count) { continue }
            $cell = [ordered]@{
                program = $program.name; language = $program.language; lines = $program.lines; modules = $program.modules; scenario = $scenario; tool = $group[0].tool; samples = $group.Count
                medianMilliseconds = Get-Median @($group | ForEach-Object { $_.wallMilliseconds })
                minMilliseconds = (@($group | ForEach-Object { $_.wallMilliseconds }) | Measure-Object -Minimum).Minimum
                maxMilliseconds = (@($group | ForEach-Object { $_.wallMilliseconds }) | Measure-Object -Maximum).Maximum
            }
            if ($program.language -ceq 'buk') {
                $cell.medianAllocatedBytes = Get-Median @($group | ForEach-Object { $_.gcAllocatedBytes })
                $cell.medianPeakWorkingSetBytes = Get-Median @($group | ForEach-Object { $_.peakWorkingSetBytes })
                $cell.medianRootMilliseconds = Get-Median @($group | ForEach-Object { $_.rootMilliseconds })
                $cell.medianGroups = [ordered]@{}
                $cell.medianProcessCpuMilliseconds = Get-Median @($group | ForEach-Object { $_.processCpuMilliseconds })
                $cell.phaseSplitExact = $scenario -cne 'cold'
                foreach ($name in $group[0].groups.Keys) { $cell.medianGroups[$name] = Get-Median @($group | ForEach-Object { $_.groups[$name] }) }
            }
            if ($program.name -ceq 'bsum') { $cell.stdPackages = $program.stdPackages; $cell.stdLines = $program.stdLines }
            $cell
        }
    }
    $result = [ordered]@{
        schemaVersion = 'buk.compile-scale.v1'
        seed = $Seed; repeat = $Repeat; sizes = @($Sizes)
        toolchain = $toolchain
        noisePolicy = "interleaved rounds (every program and scenario once per round), medians of $Repeat; wall time of the compiler process minus the program run; Buk process CPU time recorded; cold cells carry no phase split; shared machine"
        cells = @($cells)
        samples = @($samples)
    }
    [IO.File]::WriteAllText((Join-Path $runDirectory 'results.json'), ($result | ConvertTo-Json -Depth 8).Replace("`r`n", "`n") + "`n", $utf8)

    $table = [Text.StringBuilder]::new()
    $format = '{0,-12} {1,7} {2,-10} {3,9} {4,8} {5,8} {6,8} {7,7} {8,7} {9,8} {10,7} {11,7} {12,7} {13,8} {14,6} {15,6}'
    $null = $table.AppendLine(($format -f 'program', 'lines', 'scenario', 'median s', 'lines/s', 'alloc GB', 'peak MB', 'deps', 'root', 'imports', 'bind', 'hir', 'mir', 'codegen', 'link', 'other'))
    foreach ($cell in $cells) {
        $seconds = $cell.medianMilliseconds / 1000
        $row = @($cell.program, $cell.lines, $cell.scenario, ('{0:0.00}' -f $seconds), ('{0:0}' -f ($cell.lines / [Math]::Max($seconds, 0.001))))
        if ($cell.Contains('medianGroups')) {
            $g = $cell.medianGroups
            $row += @(('{0:0.0}' -f ($cell.medianAllocatedBytes / 1e9)), ('{0:0}' -f ($cell.medianPeakWorkingSetBytes / 1e6)))
            $row += @($g.dependencies, $cell.medianRootMilliseconds) | ForEach-Object { '{0:0.0}' -f ($_ / 1000) }
            # The phase split is exact only when no dependency library compiles (see $PhaseGroups).
            if ($cell.scenario -ceq 'cold') { $row += @('-', '-', '-', '-', '-', ('{0:0.0}' -f ($g.link / 1000)), '-') }
            else { $row += @($g.imports, ($g.parse + $g.bind), $g.hir, $g.mir, ($g.codegen + $g.projection), $g.link, ($g.other + $g.render)) | ForEach-Object { '{0:0.0}' -f ($_ / 1000) } }
        }
        else { $row += @('-', '-', '-', '-', '-', '-', '-', '-', '-', '-', '-') }
        $null = $table.AppendLine(($format -f $row))
    }
    [IO.File]::WriteAllText((Join-Path $runDirectory 'summary.txt'), $table.ToString().Replace("`r`n", "`n"), $utf8)
    Write-Host $table.ToString()
    Write-Host "RESULTS $(Join-Path $runDirectory 'results.json')"
}
finally {
    if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force }
}
