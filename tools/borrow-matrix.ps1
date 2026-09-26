# What this file is: the borrow-matrix runner of BORROW-MATRIX-001 part 1, a
# measurement tool (not a gate): `pwsh ./tools/borrow-matrix.ps1 <action>`.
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
#   selftest  checks the header grammar, the verdict classes and the twin
#             comparison on synthetic outcomes, without a compiler.
# Why and how: tests/borrow-matrix/README.md is the format reference. A case is
# one .buk file (package `probe`, entry src/main.buk), a directory holding
# main.buk and lib.buk (a source-free case: lib.buk is module Lib of a separate
# library package that main.buk imports through its .bki), or a corpus package
# directory (one holding a buk.toml; snapshot only). Each case builds in its own
# package with `bukc build --diagnostics json`; the resolved-authority grants a
# build names (PRJ032) are issued and the build repeated. Workers are separate
# pwsh processes, each with a private BUK_CACHE_DIR and BUK_CACHE_KEY_DIR under
# the run directory's parent, so the user's real cache is never read or
# written. Every internal error (bukc exit 2, 3, 4, 5 or 64, `internal compiler
# error` or `infrastructure:` text) is its own class whatever the expectation,
# and `run` exits 1 when any case has one (oracle 5 of the audit's section 6.3).
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('run', 'snapshot', 'compare', 'selftest', 'worker')]
    [string] $Action = 'run',
    # run/snapshot: case files or directories (default tests/borrow-matrix/audit).
    [string[]] $Path,
    # run/snapshot: generate this selection first (pairs, triples, nightly, full, slice:<dim>=<value>).
    [string] $Selection,
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,
    # run/snapshot with -Selection: also generate the metamorphic and source-free twins.
    [switch] $Twins,
    # run/snapshot: keep only cases whose relative path, hole or story slice matches (case-insensitive regex).
    [string] $Filter,
    # run/snapshot: the run directory; compare: the candidate snapshot.
    [string] $Output,
    # compare: the baseline snapshot.
    [string] $Baseline,
    [ValidateRange(1, 64)] [int] $Jobs = [Math]::Max(1, [Math]::Min(8, [int][Math]::Floor([Environment]::ProcessorCount / 2))),
    # run: the classes that make the run exit 1.
    [string[]] $FailOn = @('internal-error', 'tool-error'),
    [string] $Bukc,
    [string] $RepositoryRoot,
    # worker (internal): the chunk file a worker process runs.
    [string] $Chunk
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)
if (-not $RepositoryRoot) { $RepositoryRoot = Split-Path -Parent $PSScriptRoot }
$RepositoryRoot = [IO.Path]::GetFullPath($RepositoryRoot)

# ---- Case headers ----

# The directives a case header may hold. The corpus keys are known so that the
# corpus can be snapshotted; this runner ignores them (CorpusTests owns them).
$MatrixKeys = @('deps', 'expect-verdict', 'hole', 'matrix', 'twin')
$CorpusKeys = @('corpus', 'expect-exit', 'expect-stdout', 'expect-error')
$ClassNames = @('ok', 'wrong-code', 'false-rejection', 'wrong-diagnostic', 'internal-error', 'twin-mismatch', 'unsupported', 'no-verdict', 'tool-error')

# Parses one expected verdict: `reject ID|ID`, `accept N`, both joined by ` or `
# (precision cells that are safe either way), or `unsupported <reason>`.
function ConvertFrom-Verdict([string] $Text) {
    $text = $Text.Trim()
    if ($text -cmatch '\Aunsupported\s+(?<reason>\S.*)\z') { return [pscustomobject]@{ kind = 'unsupported'; reject = $null; accept = $null; reason = $Matches.reason } }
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
        else { throw "invalid expect-verdict '$Text'; write 'reject ID|ID', 'accept N', both joined by ' or ', or 'unsupported <reason>'" }
    }
    return [pscustomobject]@{ kind = 'verdict'; reject = $reject; accept = $accept; reason = $null }
}

# Reads the comment block before the first code line. A `// key: value` line
# with a lowercase key must be a known directive; free text starts otherwise.
function Read-CaseHeader([string] $Text) {
    $header = [ordered]@{ deps = @(); verdict = $null; holes = @(); matrix = $null; twinOf = $null; rewrite = $null }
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
            'deps' { $header.deps += @($value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
            'expect-verdict' {
                if ($null -ne $header.verdict) { $problems.Add('duplicate expect-verdict'); continue }
                try { $header.verdict = ConvertFrom-Verdict $value } catch { $problems.Add($_.Exception.Message) }
            }
            'hole' { $header.holes += @($value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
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
        if ((Test-Path -LiteralPath (Join-Path $Directory 'main.buk')) -and (Test-Path -LiteralPath (Join-Path $Directory 'lib.buk'))) { $cases.Add((New-MatrixCase 'source-free' $Directory)); return }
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

function New-MatrixCase([string] $Kind, [string] $Full) {
    $headerFile = switch ($Kind) {
        'file' { $Full }
        'source-free' { Join-Path $Full 'main.buk' }
        'package' {
            $manifest = [IO.File]::ReadAllText((Join-Path $Full 'buk.toml'))
            if ($manifest -notmatch '(?m)^\s*entry\s*=\s*"(?<entry>[^"]+)"') { throw "$Full`: a package case needs an executable manifest with entry" }
            Join-Path $Full $Matches.entry
        }
    }
    $id = Get-RelativeName $Full
    $header = Read-CaseHeader ([IO.File]::ReadAllText($headerFile))
    return [pscustomobject]@{ id = $id; kind = $Kind; path = $Full; header = $header }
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
        'source-free' {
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

# Builds one case (issuing the grants its build names), runs it when accepted
# and returns its outcome. $Grants memoizes the grant packages per dependency set.
function Invoke-MatrixCase($Case, [string] $Directory, [hashtable] $Environment, [hashtable] $Grants, [switch] $Explain) {
    if (Test-Path -LiteralPath $Directory) { Remove-Item -LiteralPath $Directory -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Directory | Out-Null
    $outcome = [ordered]@{ kind = $null; bukcExit = $null; runExit = $null; diagnostics = @(); failure = $null; stdout = $null; explain = $null }
    if ($Case.header.problems.Count) { $outcome.kind = 'tool-error'; $outcome.failure = 'invalid header: ' + ($Case.header.problems -join '; '); return [pscustomobject]$outcome }
    try { $manifest = New-CasePackage $Case $Directory } catch { $outcome.kind = 'tool-error'; $outcome.failure = $_.Exception.Message; return [pscustomobject]$outcome }
    $packageDirectory = Split-Path -Parent $manifest
    $grantKey = "$($Case.kind)|$(@($Case.header.deps) -join ',')"
    if ($Grants.ContainsKey($grantKey) -and $Grants[$grantKey].Count) {
        $grant = Invoke-Child $Bukc (@('authority', 'grant', $manifest) + $Grants[$grantKey]) $Directory $Environment 120
        if ($grant.exitCode -ne 0) { $outcome.kind = 'tool-error'; $outcome.failure = "grant failed: $($grant.stderr.Trim())"; return [pscustomobject]$outcome }
    }
    $out = Join-Path $Directory 'out'
    for ($pass = 0; ; $pass++) {
        $build = Invoke-Child $Bukc @('build', $manifest, '--out', $out, '--diagnostics', 'json') $Directory $Environment 600
        $document = Read-DiagnosticsDocument $build.stderr
        $pending = @(if ($build.exitCode -eq 1) { Get-DocumentDiagnostics $document | Where-Object { $_.id -ceq 'PRJ032' } })
        if (-not $pending.Count) { break }
        if ($pass -ge 2) { $outcome.kind = 'tool-error'; $outcome.failure = 'the build still names grants after two grant passes'; return [pscustomobject]$outcome }
        $packages = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
        foreach ($diagnostic in $pending) {
            if ($diagnostic.message -notmatch 'run: bukc authority grant (?:--target \S+ )?\S+ (?<packages>[A-Za-z0-9._ -]+)$') { $outcome.kind = 'tool-error'; $outcome.failure = "PRJ032 names no grant command: $($diagnostic.message)"; return [pscustomobject]$outcome }
            foreach ($package in @($Matches.packages.Trim() -split '\s+')) { [void] $packages.Add($package) }
        }
        if ($Grants.ContainsKey($grantKey)) { foreach ($package in $Grants[$grantKey]) { [void] $packages.Add($package) } }
        $Grants[$grantKey] = @($packages)
        $grant = Invoke-Child $Bukc (@('authority', 'grant', $manifest) + @($packages)) $Directory $Environment 120
        if ($grant.exitCode -ne 0) { $outcome.kind = 'tool-error'; $outcome.failure = "grant failed: $($grant.stderr.Trim())"; return [pscustomobject]$outcome }
    }
    $outcome.bukcExit = $build.exitCode
    if ($document) { $outcome.diagnostics = @(ConvertTo-CaseDiagnostics $Directory $document) }
    $text = "$($build.stdout)`n$($build.stderr)"
    if ($build.timedOut) { $outcome.kind = 'internal'; $outcome.failure = 'bukc did not finish within ten minutes'; return [pscustomobject]$outcome }
    if (($build.exitCode -notin @(0, 1)) -or ($text -match $InternalText) -or ($build.exitCode -eq 1 -and (-not $document -or $document.failure -cne 'diagnostics'))) {
        $outcome.kind = 'internal'
        $listed = @(Get-DocumentDiagnostics $document)
        $first = if ($listed.Count) { "$($listed[0].id) $($listed[0].message)" } elseif ($document) { "$($document.failure): $(if ($document.PSObject.Properties.Name -contains 'message') { $document.message })" } else { $build.stderr.Trim() }
        $outcome.failure = "bukc exit $($build.exitCode): " + $(if ($first.Length -gt 300) { $first.Substring(0, 300) + '...' } else { $first })
        return [pscustomobject]$outcome
    }
    if ($build.exitCode -eq 1) { $outcome.kind = 'rejected'; return [pscustomobject]$outcome }
    $extension = if ($IsWindows) { '.exe' } else { '' }
    $executable = @(Get-ChildItem -LiteralPath $out -Recurse -File | Where-Object { $_.Extension -ceq $extension } | Sort-Object FullName)
    if ($executable.Count -ne 1) { $outcome.kind = 'tool-error'; $outcome.failure = "the build wrote $($executable.Count) executables, not one"; return [pscustomobject]$outcome }
    $run = Invoke-Child $executable[0].FullName @() $packageDirectory $null 60
    $outcome.kind = 'accepted'
    $outcome.stdout = $run.stdout
    if ($run.timedOut) { $outcome.runExit = 'timeout' } else { $outcome.runExit = $run.exitCode }
    if ($Explain) {
        # The explanation names the case's files; the case directory becomes <case> so snapshots of two runs compare.
        $explanation = Invoke-Child $Bukc @('explain', 'borrow', $manifest) $Directory $Environment 600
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
    if ($null -eq $Verdict) { return 'no-verdict' }
    if ($Verdict.kind -ceq 'unsupported') { return 'unsupported' }
    if ($Outcome.kind -ceq 'accepted') {
        if ($null -ne $Verdict.accept -and "$($Outcome.runExit)" -ceq "$($Verdict.accept)") { return 'ok' }
        return 'wrong-code'
    }
    if ($null -eq $Verdict.reject) { return 'false-rejection' }
    $ids = @($Outcome.diagnostics | ForEach-Object { $_.id } | Sort-Object -Unique)
    if ($ids.Count -and @($ids | Where-Object { $Verdict.reject -cnotcontains $_ }).Count -eq 0) { return 'ok' }
    return 'wrong-diagnostic'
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
function Compare-MatrixTwins($Records) {
    $byId = @{}
    foreach ($record in $Records) { $byId[$record.id] = $record }
    foreach ($record in $Records) {
        if (-not $record.twinOf) { continue }
        $baseId = (Join-Path (Split-Path -Parent $record.id) $record.twinOf).Replace('\', '/')
        if (-not $byId.ContainsKey($baseId)) { $baseId = $record.twinOf }
        if (-not $byId.ContainsKey($baseId)) { $record.twin = [ordered]@{ base = $record.twinOf; rewrite = $record.rewrite; equal = $null; note = 'the base case is not in this run' }; continue }
        $base = $byId[$baseId]
        $mine = Get-VerdictSignature $record.outcome
        $theirs = Get-VerdictSignature $base.outcome
        $equal = $mine -ceq $theirs
        $record.twin = [ordered]@{ base = $baseId; rewrite = $record.rewrite; signature = $mine; baseSignature = $theirs; equal = $equal }
        if (-not $equal -and $record.class -ceq 'ok') { $record.class = 'twin-mismatch' }
    }
}

# ---- Runs ----

function Resolve-Compiler {
    if (-not $Bukc) {
        $script:RepositoryRoot = $RepositoryRoot
        . (Join-Path $PSScriptRoot 'harness-state.ps1')
        $script:Bukc = [IO.Path]::Combine($RepositoryRoot, 'src', 'Buk.Compiler', 'bin', 'Release', (Get-ReleaseTargetSuffix), $(if ($IsWindows) { 'bukc.exe' } else { 'bukc' }))
    }
    if (-not (Test-Path -LiteralPath $script:Bukc -PathType Leaf)) { throw "no compiler at $script:Bukc; run pwsh ./tools/buk.ps1 build first" }
    $script:Bukc = [IO.Path]::GetFullPath($script:Bukc)
}

function Get-CompilerIdentity {
    $hash = (Get-FileHash -LiteralPath $Bukc -Algorithm SHA256).Hash.ToLowerInvariant()
    $commit = (& git -C $RepositoryRoot rev-parse HEAD 2>$null)
    $dirty = [bool] (& git -C $RepositoryRoot status --porcelain --untracked-files=no -- src 2>$null)
    return [ordered]@{ bukc = $Bukc; bukcSha256 = $hash; commit = "$commit".Trim(); sourceChanges = $dirty }
}

function Get-RunDirectory {
    if ($Output) { return [IO.Path]::GetFullPath($Output, $RepositoryRoot) }
    return Join-Path $RepositoryRoot ('.buk/borrow-matrix/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
}

function Get-SafeName([string] $Id) { return ($Id -replace '[^A-Za-z0-9._-]', '.') }

# Runs every case in $Cases with $Jobs worker processes and returns one record per case.
function Invoke-MatrixRun($Cases, [string] $RunDirectory, [switch] $Explain) {
    $caseRoot = Join-Path $RunDirectory 'cases'
    # A reused run directory must not lend a stale outcome to a case whose worker died.
    if (Test-Path -LiteralPath $caseRoot) { Remove-Item -LiteralPath $caseRoot -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $caseRoot | Out-Null
    # Worker caches live in one place under .buk and are reused by later runs.
    $cacheRoot = Join-Path $RepositoryRoot '.buk/borrow-matrix/cache'
    $workers = [Math]::Max(1, [Math]::Min($Jobs, $Cases.Count))
    $processes = @(for ($worker = 0; $worker -lt $workers; $worker++) {
            $chunk = [ordered]@{
                bukc = $Bukc; explain = [bool] $Explain; cache = (Join-Path $cacheRoot "worker-$worker")
                cases = @(for ($index = $worker; $index -lt $Cases.Count; $index += $workers) { [ordered]@{ path = $Cases[$index].path; kind = $Cases[$index].kind; directory = (Join-Path $caseRoot (Get-SafeName $Cases[$index].id)) } })
            }
            $chunkPath = Join-Path $RunDirectory "chunk-$worker.json"
            [IO.File]::WriteAllText($chunkPath, ($chunk | ConvertTo-Json -Depth 6), $utf8)
            $arguments = @('-NoProfile', '-NonInteractive', '-File', $PSCommandPath, 'worker', '-Chunk', $chunkPath, '-RepositoryRoot', $RepositoryRoot)
            Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList $arguments -NoNewWindow -PassThru -RedirectStandardError (Join-Path $RunDirectory "worker-$worker.stderr.txt") -RedirectStandardOutput (Join-Path $RunDirectory "worker-$worker.stdout.txt")
        })
    $done = 0
    foreach ($process in $processes) { $process.WaitForExit(); $done++ }
    $records = foreach ($case in $Cases) {
        $resultPath = Join-Path (Join-Path $caseRoot (Get-SafeName $case.id)) 'outcome.json'
        $outcome = if (Test-Path -LiteralPath $resultPath) { Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json -Depth 20 } else { [pscustomobject]@{ kind = 'tool-error'; bukcExit = $null; runExit = $null; diagnostics = @(); failure = 'the worker wrote no outcome (see worker-*.stderr.txt)'; stdout = $null; explain = $null } }
        [pscustomobject][ordered]@{
            id = $case.id; kind = $case.kind; holes = @($case.header.holes); matrix = $case.header.matrix
            expected = $(if ($case.header.verdict) { $case.header.verdict } else { $null })
            twinOf = $case.header.twinOf; rewrite = $case.header.rewrite
            outcome = $outcome; class = (Get-MatrixClass $case.header.verdict $outcome); twin = $null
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
    New-Item -ItemType Directory -Force -Path (Join-Path $chunk.cache 'store'), (Join-Path $chunk.cache 'key') | Out-Null
    $environment = @{ BUK_CACHE_DIR = (Join-Path $chunk.cache 'store'); BUK_CACHE_KEY_DIR = (Join-Path $chunk.cache 'key') }
    $grants = @{}
    foreach ($entry in @($chunk.cases)) {
        $case = New-MatrixCase $entry.kind $entry.path
        try { $outcome = Invoke-MatrixCase $case $entry.directory $environment $grants -Explain:($chunk.explain -and $case.id -match '(^|/)memory-safety/') }
        catch { $outcome = [pscustomobject]@{ kind = 'tool-error'; bukcExit = $null; runExit = $null; diagnostics = @(); failure = $_.Exception.Message; stdout = $null; explain = $null } }
        New-Item -ItemType Directory -Force -Path $entry.directory | Out-Null
        [IO.File]::WriteAllText((Join-Path $entry.directory 'outcome.json'), ($outcome | ConvertTo-Json -Depth 20), $utf8)
        # Passing cases keep only their outcome; the packages of the others stay for inspection.
        if ($outcome.kind -in @('accepted', 'rejected')) { Get-ChildItem -LiteralPath $entry.directory -Directory | Remove-Item -Recurse -Force }
    }
}

function Get-GeneratedCases([string] $RunDirectory) {
    $directory = Join-Path $RunDirectory 'programs'
    $arguments = @('-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'generate-borrow-matrix.ps1'), '-Seed', $Seed, '-Selection', $Selection, '-OutputDirectory', $directory)
    if ($Twins) { $arguments += '-Twins' }
    & (Get-Process -Id $PID).Path @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "generate-borrow-matrix.ps1 failed with exit $LASTEXITCODE" }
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

function Write-MatrixReport($Records, [string] $RunDirectory, $Identity, $Holes, [string[]] $Sources) {
    $counts = [ordered]@{}
    foreach ($name in $ClassNames) { $counts[$name] = @($Records | Where-Object { $_.class -ceq $name }).Count }
    $twinDifferences = @($Records | Where-Object { $_.twin -and $_.twin.equal -eq $false }).Count
    $document = [ordered]@{ schemaVersion = 'buk.borrow-matrix-run.v1'; compiler = $Identity; sources = $Sources; selection = $Selection; seed = $(if ($Selection) { $Seed } else { $null }); twins = [bool] $Twins; filter = $Filter; counts = $counts; twinDifferences = $twinDifferences; cases = $Records }
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'results.json'), ($document | ConvertTo-Json -Depth 24), $utf8)
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('# Borrow matrix run')
    $lines.Add('')
    $lines.Add("Compiler: ``$($Identity.bukcSha256.Substring(0, 16))`` at commit ``$($Identity.commit)``$(if ($Identity.sourceChanges) { ' (uncommitted compiler source changes)' }). Cases: $($Records.Count) from $($Sources -join ', ')$(if ($Selection) { " (selection $Selection, seed $Seed$(if ($Twins) { ', with twins' }))" }).")
    $lines.Add('')
    $lines.Add('| Class | Cases |')
    $lines.Add('| --- | --- |')
    foreach ($name in $ClassNames) { if ($counts[$name]) { $lines.Add("| $name | $($counts[$name]) |") } }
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
        $lines.Add("- **$($record.class)** ``$($record.id)``$holeText$(if ($record.matrix) { " ($($record.matrix))" }): expected $(Format-Expected $record); got $(Format-Outcome $record).$twin")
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
    return [pscustomobject]@{ cases = $cases; holes = $holes; sources = @($sources | ForEach-Object { Get-RelativeName ([IO.Path]::GetFullPath($_, $RepositoryRoot)) }) }
}

function Invoke-RunAction {
    # `pwsh -File` passes -FailOn a,b as one string; an unknown class is refused rather than ignored.
    $failOn = @($FailOn | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    foreach ($name in $failOn) { if ($ClassNames -cnotcontains $name) { throw "unknown -FailOn class '$name'; use one of $($ClassNames -join ', ')" } }
    Resolve-Compiler
    $runDirectory = Get-RunDirectory
    New-Item -ItemType Directory -Force -Path $runDirectory | Out-Null
    $selected = Get-RunCases $runDirectory
    $identity = Get-CompilerIdentity
    Write-Host "borrow-matrix: $($selected.cases.Count) case(s), $Jobs worker(s), run directory $runDirectory"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $records = Invoke-MatrixRun $selected.cases $runDirectory
    $counts = Write-MatrixReport $records $runDirectory $identity $selected.holes $selected.sources
    $summary = ($counts.GetEnumerator() | Where-Object { $_.Value } | ForEach-Object { "$($_.Key) $($_.Value)" }) -join ', '
    Write-Host "borrow-matrix: $summary ($([Math]::Round($timer.Elapsed.TotalMinutes, 1)) min)"
    Write-Host "report: $(Join-Path $runDirectory 'report.md')"
    $failing = @($failOn | Where-Object { $counts[$_] })
    if ($failing.Count) { Write-Host "FAIL borrow-matrix: $(($failing | ForEach-Object { "$_ $($counts[$_])" }) -join ', ')"; exit 1 }
}

# ---- Snapshots ----

function ConvertTo-SnapshotCase($Record) {
    $outcome = $Record.outcome
    return [ordered]@{
        id = $Record.id
        outcome = $outcome.kind
        runExit = $outcome.runExit
        failure = $outcome.failure
        diagnostics = @($outcome.diagnostics)
        explain = $outcome.explain
    }
}

function Invoke-SnapshotAction {
    Resolve-Compiler
    $runDirectory = Get-RunDirectory
    New-Item -ItemType Directory -Force -Path $runDirectory | Out-Null
    $selected = Get-RunCases $runDirectory
    $identity = Get-CompilerIdentity
    Write-Host "borrow-matrix snapshot: $($selected.cases.Count) case(s), $Jobs worker(s), run directory $runDirectory"
    $records = Invoke-MatrixRun $selected.cases $runDirectory -Explain
    $snapshot = [ordered]@{ schemaVersion = 'buk.borrow-verdict-snapshot.v1'; compiler = $identity; sources = $selected.sources; selection = $Selection; seed = $(if ($Selection) { $Seed } else { $null }); cases = @($records | ForEach-Object { ConvertTo-SnapshotCase $_ }) }
    $path = Join-Path $runDirectory 'snapshot.json'
    [IO.File]::WriteAllText($path, ($snapshot | ConvertTo-Json -Depth 24), $utf8)
    Write-Host "snapshot: $path"
}

function Invoke-CompareAction {
    if (-not $Baseline -or -not $Output) { throw 'compare needs -Baseline <snapshot.json> -Output <snapshot.json>' }
    $before = Get-Content -LiteralPath ([IO.Path]::GetFullPath($Baseline, $RepositoryRoot)) -Raw | ConvertFrom-Json -Depth 24
    $after = Get-Content -LiteralPath ([IO.Path]::GetFullPath($Output, $RepositoryRoot)) -Raw | ConvertFrom-Json -Depth 24
    $left = @{}
    foreach ($case in @($before.cases)) { $left[$case.id] = $case }
    $right = @{}
    foreach ($case in @($after.cases)) { $right[$case.id] = $case }
    $differences = [Collections.Generic.List[string]]::new()
    foreach ($id in @(@($left.Keys) + @($right.Keys) | Sort-Object -Unique -CaseSensitive)) {
        if (-not $left.ContainsKey($id)) { $differences.Add("+ $id (only in $Output)"); continue }
        if (-not $right.ContainsKey($id)) { $differences.Add("- $id (only in $Baseline)"); continue }
        $a = $left[$id] | ConvertTo-Json -Depth 24 -Compress
        $b = $right[$id] | ConvertTo-Json -Depth 24 -Compress
        if ($a -cne $b) { $differences.Add("~ $id`n    before: $a`n    after:  $b") }
    }
    if ($differences.Count) {
        $differences | ForEach-Object { Write-Host $_ }
        Write-Host "FAIL compare: $($differences.Count) case(s) differ"
        exit 1
    }
    Write-Host "PASS compare: $(@($after.cases).Count) case(s) equal"
}

# ---- Self-test ----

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
    & $check 'reject: a listed ID is ok' ((Get-MatrixClass $reject (& $rejected @('SEM202', 'SEM202'))) -ceq 'ok')
    & $check 'reject: IDs from the set are ok' ((Get-MatrixClass $reject (& $rejected @('SEM125', 'SEM202'))) -ceq 'ok')
    & $check 'reject: an ID outside the set is a wrong diagnostic' ((Get-MatrixClass $reject (& $rejected @('SEM202', 'SEM124'))) -ceq 'wrong-diagnostic')
    & $check 'reject: accepted is wrong code' ((Get-MatrixClass $reject (& $accepted 7)) -ceq 'wrong-code')
    & $check 'reject: accepted with the model exit is still wrong code' ((Get-MatrixClass $reject (& $accepted 42)) -ceq 'wrong-code')
    & $check 'accept: the model exit is ok' ((Get-MatrixClass $accept (& $accepted 42)) -ceq 'ok')
    & $check 'accept: another exit is wrong code' ((Get-MatrixClass $accept (& $accepted 7)) -ceq 'wrong-code')
    & $check 'accept: a timeout is wrong code' ((Get-MatrixClass $accept (& $accepted 'timeout')) -ceq 'wrong-code')
    & $check 'accept: a rejection is a false rejection' ((Get-MatrixClass $accept (& $rejected @('SEM202'))) -ceq 'false-rejection')
    & $check 'either: a listed rejection is ok' ((Get-MatrixClass $either (& $rejected @('SEM202'))) -ceq 'ok')
    & $check 'either: the model exit is ok' ((Get-MatrixClass $either (& $accepted 42)) -ceq 'ok')
    & $check 'either: another exit is wrong code' ((Get-MatrixClass $either (& $accepted 7)) -ceq 'wrong-code')
    & $check 'an internal error wins over every expectation' (@($reject, $accept, $either, $unsupported, $null | ForEach-Object { Get-MatrixClass $_ $internal }) -join ',' -ceq 'internal-error,internal-error,internal-error,internal-error,internal-error')
    & $check 'unsupported has no verdict' ((Get-MatrixClass $unsupported (& $accepted 7)) -ceq 'unsupported')
    & $check 'no expect-verdict has no verdict' ((Get-MatrixClass $null (& $accepted 7)) -ceq 'no-verdict')
    foreach ($bad in @('reject', 'reject sem202', 'accept', 'accept 42 or accept 7', 'reject SEM202 or reject SEM125', 'unsupported', 'reject SEM202 and accept 42')) {
        $threw = $false
        try { ConvertFrom-Verdict $bad | Out-Null } catch { $threw = $true }
        & $check "invalid verdict '$bad' is refused" $threw
    }
    $header = Read-CaseHeader "// deps: Std.Kernel, Std.Runtime`n// expect-verdict: reject SEM202`n// hole: H-01, H-04`n// matrix: C=split K=direct`n// twin: base.buk let-bind`n// A free-text line: with a colon.`nmodule Main;`n// expect-verdict: accept 1`n"
    & $check 'header: directives parse' ($header.problems.Count -eq 0 -and ($header.deps -join ',') -ceq 'Std.Kernel,Std.Runtime' -and ($header.holes -join ',') -ceq 'H-01,H-04' -and $header.twinOf -ceq 'base.buk' -and $header.rewrite -ceq 'let-bind' -and ($header.verdict.reject -join ',') -ceq 'SEM202')
    & $check 'header: an unknown directive is a problem' ((Read-CaseHeader "// expect-verdit: accept 42`nmodule Main;").problems.Count -eq 1)
    & $check 'header: a duplicate verdict is a problem' ((Read-CaseHeader "// expect-verdict: accept 42`n// expect-verdict: accept 42`nmodule Main;").problems.Count -eq 1)
    & $check 'header: an invalid hole is a problem' ((Read-CaseHeader "// hole: H1`nmodule Main;").problems.Count -eq 1)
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
    if ($failures.Count) { $failures | ForEach-Object { Write-Host "FAIL $_" }; exit 1 }
    Write-Host 'PASS borrow-matrix selftest'
}

switch ($Action) {
    'run' { Invoke-RunAction }
    'snapshot' { Invoke-SnapshotAction }
    'compare' { Invoke-CompareAction }
    'selftest' { Invoke-SelfTest }
    'worker' { Invoke-Worker }
}
