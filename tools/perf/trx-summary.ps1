# What this file is: the test-run summary behind `pwsh ./tools/buk.ps1 trx-summary`
# (plan §6 M4).
# What it does: reads one xUnit TRX and writes a JSON summary: run wall time,
# summed test-seconds, concurrency per minute (running test-seconds in each
# 60-second bucket divided by 60), per-class counts and seconds, and the corpus
# cases by mode (run/fail/check) with count, sum, median, p90 and max.
# Why and how: the compiler performance plan measures S3 wall, test-seconds,
# concurrency and the corpus by these numbers; they were Python scripts in the
# baseline's raw data. This is their PowerShell port, so the harness needs no
# Python. It only reads the TRX. Results without start or end time are skipped
# for timing (as the scripts did); a class is the last segment of the test
# method's class name. -SelfTest checks the arithmetic on a fixture TRX.
[CmdletBinding()]
param(
    [string] $Trx,
    [string] $Output,
    [switch] $SelfTest
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function ConvertFrom-TrxDuration([string] $Text) {
    $parts = $Text.Split(':')
    if ($parts.Count -ne 3) { throw "malformed TRX duration '$Text'" }
    return [int]$parts[0] * 3600 + [int]$parts[1] * 60 + [double]::Parse($parts[2], [Globalization.CultureInfo]::InvariantCulture)
}

# Median as the Python statistics module defines it (mean of the middle pair).
function Get-SortedMedian([double[]] $Sorted) {
    $middle = [int][Math]::Floor($Sorted.Count / 2)
    if ($Sorted.Count % 2) { return $Sorted[$middle] }
    return ($Sorted[$middle - 1] + $Sorted[$middle]) / 2
}

function Get-TrxSummary([string] $Path) {
    $document = [xml]::new()
    $document.PreserveWhitespace = $false
    $document.Load([IO.Path]::GetFullPath($Path))
    $namespace = [Xml.XmlNamespaceManager]::new($document.NameTable)
    $namespace.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
    $classes = @{}
    foreach ($test in $document.SelectNodes('//t:TestDefinitions/t:UnitTest', $namespace)) {
        $method = $test.SelectSingleNode('t:TestMethod', $namespace)
        $classes[$test.GetAttribute('id')] = if ($method) { $method.GetAttribute('className') } else { '?' }
    }
    $results = [Collections.Generic.List[object]]::new()
    $corpus = @{}
    $outcomes = [ordered]@{}
    foreach ($result in $document.SelectNodes('//t:Results/t:UnitTestResult', $namespace)) {
        $name = $result.GetAttribute('testName')
        $duration = $result.GetAttribute('duration')
        $case = [regex]::Match($name, 'corpus case\(path: "([^"]+)"')
        if ($case.Success -and $duration) {
            $mode = $case.Groups[1].Value.Split('/')[0]
            if (-not $corpus.ContainsKey($mode)) { $corpus[$mode] = [Collections.Generic.List[double]]::new() }
            $corpus[$mode].Add((ConvertFrom-TrxDuration $duration))
        }
        $start = $result.GetAttribute('startTime'); $end = $result.GetAttribute('endTime')
        if (-not $start -or -not $end) { continue }
        $className = $classes[$result.GetAttribute('testId')]
        $class = if ($className) { $className.Split('.')[-1] } else { '?' }
        $startTime = [DateTimeOffset]::Parse($start, [Globalization.CultureInfo]::InvariantCulture)
        $endTime = [DateTimeOffset]::Parse($end, [Globalization.CultureInfo]::InvariantCulture)
        $seconds = if ($duration) { ConvertFrom-TrxDuration $duration } else { ($endTime - $startTime).TotalSeconds }
        $outcome = $result.GetAttribute('outcome')
        $outcomes[$outcome] = 1 + $(if ($outcomes.Contains($outcome)) { $outcomes[$outcome] } else { 0 })
        $results.Add([pscustomobject]@{ class = $class; start = $startTime; end = $endTime; seconds = $seconds })
    }
    if (-not $results.Count) { throw "TRX has no timed results: $Path" }
    $first = ($results | Measure-Object -Property start -Minimum).Minimum
    $last = ($results | Measure-Object -Property end -Maximum).Maximum
    $wall = ($last - $first).TotalSeconds
    $buckets = [int][Math]::Floor($wall / 60) + 1
    $concurrency = [double[]]::new($buckets)
    $byClass = @{}
    foreach ($result in $results) {
        $begin = ($result.start - $first).TotalSeconds; $finish = ($result.end - $first).TotalSeconds
        $bucket = [int][Math]::Floor($begin / 60)
        while ($begin -lt $finish -and $bucket -lt $buckets) {
            $edge = ($bucket + 1) * 60
            $concurrency[$bucket] += ([Math]::Min($finish, $edge) - $begin) / 60
            $begin = $edge; $bucket++
        }
        if (-not $byClass.ContainsKey($result.class)) { $byClass[$result.class] = [pscustomobject]@{ name = $result.class; count = 0; seconds = 0.0; startSeconds = [double]::MaxValue; endSeconds = 0.0; maxSeconds = 0.0 } }
        $class = $byClass[$result.class]
        $class.count++; $class.seconds += $result.seconds
        $class.maxSeconds = [Math]::Max($class.maxSeconds, $result.seconds)
        $class.startSeconds = [Math]::Min($class.startSeconds, ($result.start - $first).TotalSeconds)
        $class.endSeconds = [Math]::Max($class.endSeconds, ($result.end - $first).TotalSeconds)
    }
    $modes = [ordered]@{}
    foreach ($mode in $corpus.Keys | Sort-Object -CaseSensitive) {
        $sorted = [double[]]@($corpus[$mode] | Sort-Object)
        $modes[$mode] = [ordered]@{ count = $sorted.Count; seconds = ($sorted | Measure-Object -Sum).Sum; median = Get-SortedMedian $sorted; p90 = $sorted[[int][Math]::Floor(0.9 * $sorted.Count)]; max = $sorted[-1] }
    }
    return [ordered]@{
        schemaVersion = 'buk.trx-summary.v1'
        trx = [IO.Path]::GetFullPath($Path)
        tests = $results.Count
        outcomes = $outcomes
        start = $first.ToString('O'); end = $last.ToString('O')
        wallSeconds = $wall
        testSeconds = ($results | Measure-Object -Property seconds -Sum).Sum
        concurrencyPerMinute = $concurrency
        classes = @($byClass.Values | Sort-Object -Property @{ Expression = 'seconds'; Descending = $true }, @{ Expression = 'name'; Descending = $false })
        corpusByMode = $modes
    }
}

function Invoke-TrxSummarySelfTest {
    $directory = Join-Path ([IO.Path]::GetTempPath()) ('buk-trx-summary-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $directory
    try {
        $path = Join-Path $directory 'fixture.trx'
        $rows = @(
            @('A', 'Buk.Tests.CorpusTests1', 'Buk.Tests.CorpusTests1.corpus case(path: &quot;run/one.buk&quot;)', '00:00:30.0000000', '2026-01-01T10:00:00.0000000+04:00', '2026-01-01T10:00:30.0000000+04:00'),
            @('B', 'Buk.Tests.CorpusTests1', 'Buk.Tests.CorpusTests1.corpus case(path: &quot;run/two.buk&quot;)', '00:00:10.0000000', '2026-01-01T10:00:50.0000000+04:00', '2026-01-01T10:01:00.0000000+04:00'),
            @('C', 'Buk.Tests.BackendTests', 'Buk.Tests.BackendTests.slow', '00:01:30.0000000', '2026-01-01T10:00:30.0000000+04:00', '2026-01-01T10:02:00.0000000+04:00'),
            @('D', 'Buk.Tests.CorpusTests2', 'Buk.Tests.CorpusTests2.corpus case(path: &quot;fail/three.buk&quot;)', '00:00:20.0000000', '2026-01-01T10:01:00.0000000+04:00', '2026-01-01T10:01:20.0000000+04:00'),
            @('E', 'Buk.Tests.CorpusTests2', 'Buk.Tests.CorpusTests2.corpus case(path: &quot;run/four.buk&quot;)', '00:00:20.0000000', '', '')
        )
        $definitions = ($rows | ForEach-Object { "<UnitTest name=`"$($_[2])`" id=`"$($_[0])`"><TestMethod className=`"$($_[1])`" name=`"x`" /></UnitTest>" }) -join ''
        $results = ($rows | ForEach-Object { $times = if ($_[4]) { " startTime=`"$($_[4])`" endTime=`"$($_[5])`"" } else { '' }; "<UnitTestResult testId=`"$($_[0])`" testName=`"$($_[2])`" duration=`"$($_[3])`"$times outcome=`"Passed`" />" }) -join ''
        [IO.File]::WriteAllText($path, "<?xml version=`"1.0`" encoding=`"utf-8`"?><TestRun xmlns=`"http://microsoft.com/schemas/VisualStudio/TeamTest/2010`"><Results>$results</Results><TestDefinitions>$definitions</TestDefinitions></TestRun>")
        $summary = Get-TrxSummary $path
        if ($summary.tests -ne 4 -or $summary.wallSeconds -ne 120 -or $summary.testSeconds -ne 150) { throw "trx-summary totals: $($summary.tests) $($summary.wallSeconds) $($summary.testSeconds)" }
        # Minute 0: A 30 s + B 10 s + C 30 s; minute 1: C 60 s + D 20 s; minute 2: nothing (the end edge).
        if (($summary.concurrencyPerMinute | ForEach-Object { [Math]::Round($_, 6) }) -join ',' -cne '1.166667,1.333333,0') { throw "trx-summary concurrency: $($summary.concurrencyPerMinute -join ',')" }
        $classes = ($summary.classes | ForEach-Object { "$($_.name):$($_.count):$($_.seconds)" }) -join ','
        if ($classes -cne 'BackendTests:1:90,CorpusTests1:2:40,CorpusTests2:1:20') { throw "trx-summary classes: $classes" }
        $run = $summary.corpusByMode['run']
        if ($run.count -ne 3 -or $run.seconds -ne 60 -or $run.median -ne 20 -or $run.p90 -ne 30 -or $run.max -ne 30 -or $summary.corpusByMode['fail'].count -ne 1) { throw 'trx-summary corpus modes' }
        $even = Get-SortedMedian @(1.0, 2.0, 4.0, 8.0)
        if ($even -ne 3) { throw 'trx-summary median of an even count' }
    }
    finally { Remove-Item -LiteralPath $directory -Recurse -Force }
    Write-Host 'PASS trx-summary self-test'
}

if ($SelfTest) { Invoke-TrxSummarySelfTest; return }
if (-not $Trx -or -not $Output) { throw 'trx-summary requires -Trx <path> and -Output <json>' }
$summary = Get-TrxSummary $Trx
$outputPath = [IO.Path]::GetFullPath($Output)
$null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outputPath)
[IO.File]::WriteAllText($outputPath, ($summary | ConvertTo-Json -Depth 8) + "`n", [Text.UTF8Encoding]::new($false))
$corpusSeconds = (@($summary.corpusByMode.Values | ForEach-Object { $_.seconds }) | Measure-Object -Sum).Sum
Write-Host ('trx-summary: tests={0} wall={1:0.0}min testSeconds={2:0} corpusSeconds={3:0}' -f $summary.tests, ($summary.wallSeconds / 60), $summary.testSeconds, $corpusSeconds)
Write-Host "SUMMARY $outputPath"
