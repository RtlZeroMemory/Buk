# What this file is: the generator of the compile-time scaling programs
# (COMPILE-SCALE-001): equivalent Buk and Rust programs of a requested size.
# What it does: writes one program (a Buk package or a Cargo crate) into
# -OutputDirectory, plus `scale.json`, which names the edit target of the
# one-module rebuild, its -Edits variants (edit/<n>/, each raising the edited
# leaf constant by a distinct delta, so a measurement can apply an edit no earlier
# round applied: PERF-VERIFY-001 T3.16) and the exit code and stdout the program
# must produce before and after each edit.
# Why and how: it is a pure function of its parameters (the size, the seed and
# the language; no clock, no environment, LF line endings), so a measurement
# can be repeated and compared across machines and nights. Every module is built
# from the same few step templates. Each template has three owners here: a Buk
# emitter, a Rust emitter and a model evaluator, and the model computes the
# program's expected total, so a build that runs but computes the wrong answer
# fails the exit-code check. A size and seed whose one-module edit cannot change
# the output (no module calls another module's leaf), or that yields fewer than
# -Edits distinct outputs, is refused before anything is written. The Buk programs use only syntax that compiles
# today: modules with imports, enums, structs, unions, `match` on enum, union and
# integer literal patterns, an interface with conformances in other modules,
# generics with interface bounds, `change` borrows, spans over List storage,
# typed failures with `catch`, loops, cross-module calls, Std text predicates and
# Display formatting.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateRange(500, 1000000)] [int] $Lines,
    [Parameter(Mandatory)] [ValidateSet('buk', 'rust')] [string] $Language,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,
    # The number of distinct one-module edit variants (one per measured round).
    [ValidateRange(1, 64)] [int] $Edits = 1,
    # Buk only: the lib/ directory whose Std.Kernel and Std.Platform the package depends on.
    [string] $StdRoot
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---- Shape ----

# About this many lines per feature module; a program has at least two feature
# modules besides the core and main modules.
$ModuleLines = 250
$Modulus = 1000
$TotalModulus = 1000003

$random = [Random]::new($Seed)
function Pick([int] $Low, [int] $High) { return $random.Next($Low, $High + 1) }

$featureCount = [Math]::Max(2, [int][Math]::Round($Lines / $ModuleLines) - 1)
$StepKinds = @('shape', 'digits', 'kind', 'cross', 'list', 'tally', 'literal', 'text')

# Every module is data first: its constants and its steps. The emitters and the
# model read the same data, so they cannot drift apart.
function New-Module([int] $Index) {
    return [ordered]@{
        Index = $Index
        Tag = $Index.ToString('0000')
        PointWeight = Pick 2 5
        PointY = Pick 1 9
        CircleWeight = Pick 2 6
        EmptyValue = Pick 1 9
        Limit = Pick 900 990
        Divisor = Pick 5 13
        CheckAdd = Pick 1 20
        TooLargeValue = Pick 10 99
        DivisibleValue = Pick 10 99
        LeafAdd = Pick 1 50
        Imports = @()
        Steps = [Collections.Generic.List[object]]::new()
    }
}

function New-Step([hashtable] $Module, [string] $Kind, [int] $Number) {
    $step = [ordered]@{ Kind = $Kind; Number = $Number; A = (Pick 1 30); B = (Pick 2 9); C = (Pick 2 40); N = (Pick 3 9) }
    if ($Kind -ceq 'cross') {
        # A cross step calls the leaf of up to two earlier feature modules, or its own.
        $first = if ($Module.Index -gt 1) { Pick 1 ($Module.Index - 1) } else { $Module.Index }
        $second = if ($Module.Index -gt 2) { Pick 1 ($Module.Index - 1) } else { $Module.Index }
        $step.Targets = @($first, $second)
    }
    return $step
}

# Line cost of each emitted step (Buk), used only to size modules.
$StepLines = @{ shape = 13; digits = 15; kind = 10; cross = 5; list = 14; tally = 12; literal = 11; text = 16 }
$PreambleLines = 110

$modules = [Collections.Generic.List[object]]::new()
$budget = [Math]::Max($PreambleLines + 40, [int](($Lines - 40 - 2 * $featureCount) / $featureCount))
for ($index = 1; $index -le $featureCount; $index++) {
    $module = New-Module $index
    # The first step is local and infallible: the leaf other modules call is built on it.
    $module.Steps.Add((New-Step $module 'shape' 1))
    $used = $PreambleLines + $StepLines.shape
    $number = 2
    while ($used -lt $budget) {
        $kind = $StepKinds[$random.Next(0, $StepKinds.Count)]
        $module.Steps.Add((New-Step $module $kind $number))
        $used += $StepLines[$kind] + 1
        $number++
    }
    $module.Imports = @($module.Steps | Where-Object { $_.Kind -ceq 'cross' } | ForEach-Object { $_.Targets } | Where-Object { $_ -ne $index } | Sort-Object -Unique)
    $modules.Add($module)
}
# The one-module edit changes one constant in the leaf of a module whose leaf
# another module calls, so the edit reaches that module's dependents and changes
# the program's output: the middle module when its leaf is called, otherwise the
# called module nearest the middle. A program in which no module calls another
# module's leaf has no such edit and is refused.
$middle = [int][Math]::Ceiling($featureCount / 2)
$calledLeaves = @($modules | ForEach-Object { $caller = $_; $caller.Steps | Where-Object { $_.Kind -ceq 'cross' } | ForEach-Object { $_.Targets } | Where-Object { $_ -ne $caller.Index } } | Sort-Object -Unique)
if (-not $calledLeaves.Count) { throw "seed $Seed at $Lines lines generates no cross-module leaf call; choose another seed" }
$editIndex = @($calledLeaves | Sort-Object { [Math]::Abs($_ - $middle) }, { $_ })[0]

# ---- Model ----

function Get-Rem([long] $Value, [long] $Divisor) { return $Value % $Divisor }
function Get-Div([long] $Value, [long] $Divisor) { return [long][Math]::Truncate($Value / $Divisor) }

function Measure-Point($Module, [long] $X, [long] $Y) { return $X * $Module.PointWeight + $Y }
function Get-KindOf([long] $X) { return (Get-Rem $X 3) }
function Measure-Shape($Module, [long] $X) {
    switch (Get-KindOf $X) {
        0 { return (Get-Rem $X 50) * $Module.CircleWeight }
        1 { return Measure-Point $Module (Get-Rem $X 20) $Module.PointY }
        default { return [long]$Module.EmptyValue }
    }
}
function Get-Score([long] $Measured, [long] $Weight) { return Get-Rem ($Measured * $Weight) $Modulus }
function Get-Checked($Module, [long] $X) {
    if ($X -gt $Module.Limit) { return [long]$Module.TooLargeValue }
    if ((Get-Rem $X $Module.Divisor) -eq 0) { return [long]$Module.DivisibleValue }
    return $X + $Module.CheckAdd
}

function Invoke-Step($Module, $Step, [long] $X, $Edit) {
    switch ($Step.Kind) {
        'shape' {
            $checked = Get-Checked $Module (Get-Rem $X $Modulus)
            return Get-Rem ((Get-Score (Measure-Shape $Module ($X + $Step.A)) $Step.B) + $checked) $Modulus
        }
        'digits' {
            $rest = $X + $Step.A; $sum = 0L; $count = 0L
            while ($rest -ne 0) { $sum += Get-Rem $rest 10; $rest = Get-Div $rest 10; $count++ }
            return Get-Rem ($sum * $Step.B + $count) $Modulus
        }
        'kind' {
            switch (Get-KindOf ($X + $Step.A)) {
                0 { return Get-Rem ($X * $Step.B) $Modulus }
                1 { return Get-Rem ($X + $Step.C) $Modulus }
                default { return Get-Score (Measure-Point $Module (Get-Rem $X 10) $Step.B) $Step.C }
            }
        }
        'cross' {
            $first = Invoke-Leaf $modules[$Step.Targets[0] - 1] ($X + $Step.A) $Edit
            $second = Invoke-Leaf $modules[$Step.Targets[1] - 1] ((Get-Rem $X 100) + $Step.B) $Edit
            return Get-Rem ($first + $second) $Modulus
        }
        'list' {
            $values = for ($index = 0; $index -lt $Step.N; $index++) { Get-Rem ($X * $Step.B + $index * $Step.C) $Modulus }
            $largest = 0L; $sum = 0L
            foreach ($value in $values) { if ($largest -lt $value) { $largest = $value }; $sum = Get-Rem ($sum + $value) $Modulus }
            return Get-Rem ($largest + $sum) $Modulus
        }
        'tally' {
            $count = 0L; $sum = 0L
            for ($index = 0; $index -lt $Step.N; $index++) { $count++; $sum = Get-Rem ($sum + (Get-Rem ($X + $index * $Step.A) $Step.C)) $Modulus }
            return Get-Rem ($sum * $Step.B + $count) $Modulus
        }
        'literal' {
            switch (Get-Rem $X 5) {
                0 { return [long]$Step.A }
                1 { return Get-Rem $X $Step.C }
                2 { return Get-Rem ($X + $Step.C) $Modulus }
                default { return Get-Rem $X $Modulus }
            }
        }
        'text' {
            $label = @('alpha', 'beta', 'gamma')[(Get-KindOf ($X + $Step.A))]
            if ($label.StartsWith('al', [StringComparison]::Ordinal)) { return Get-Rem ($X + $Step.C) $Modulus }
            if ($label.Contains('et', [StringComparison]::Ordinal)) { return Get-Rem ($X * $Step.B) $Modulus }
            return Get-Rem $X $Step.C
        }
    }
    throw "unknown step kind $($Step.Kind)"
}

function Get-LeafAdd($Module, $Edit) { if ($Module.Index -eq $Edit.Index) { return $Module.LeafAdd + $Edit.Delta } else { return $Module.LeafAdd } }
function Invoke-Leaf($Module, [long] $X, $Edit) {
    return Get-Rem ((Invoke-Step $Module $Module.Steps[0] $X $Edit) + (Get-LeafAdd $Module $Edit)) $Modulus
}
function Invoke-Run($Module, [long] $X, $Edit) {
    $count = 0L; $sum = 0L
    foreach ($step in $Module.Steps) { $count++; $sum = Get-Rem ($sum + (Invoke-Step $Module $step ($X + $step.Number) $Edit)) $Modulus }
    return Get-Rem ($sum + $count) $Modulus
}
function Get-RunInput($Module) { return [long](Get-Rem ($Module.Index * 7) $Modulus) + 1 }
function Get-Total($Edit) {
    $total = 0L
    foreach ($module in $modules) { $total = Get-Rem ($total + (Invoke-Run $module (Get-RunInput $module) $Edit)) $TotalModulus }
    return $total
}

# ---- Buk emitter ----

function Get-BukStep($Module, $Step, $Edit) {
    $t = $Module.Tag
    $name = "Step${t}_$($Step.Number)"
    switch ($Step.Kind) {
        'shape' {
            return @"
func $name(x: i64): i64
{
    let shape = ShapeOf$t(x + $($Step.A));
    let checked = Check$t(x % $Modulus) catch
    {
        .TooLarge => $($Module.TooLargeValue),
        .Divisible => $($Module.DivisibleValue),
    };
    return (Score(shape, $($Step.B)) + checked) % $Modulus;
}
"@
        }
        'digits' {
            return @"
func $name(x: i64): i64
{
    var rest = x + $($Step.A);
    var sum: i64 = 0;
    var count: i64 = 0;
    while rest != 0
    {
        sum += rest % 10;
        rest /= 10;
        count += 1;
    }
    return (sum * $($Step.B) + count) % $Modulus;
}
"@
        }
        'kind' {
            return @"
func $name(x: i64): i64
{
    return match KindOf$t(x + $($Step.A))
    {
        .Alpha => x * $($Step.B) % $Modulus,
        .Beta => (x + $($Step.C)) % $Modulus,
        .Gamma => Score(Point$t { X: x % 10, Y: $($Step.B) }, $($Step.C)),
    };
}
"@
        }
        'cross' {
            $first = $modules[$Step.Targets[0] - 1].Tag
            $second = $modules[$Step.Targets[1] - 1].Tag
            return @"
func $name(x: i64): i64
{
    return (Leaf$first(x + $($Step.A)) + Leaf$second(x % 100 + $($Step.B))) % $Modulus;
}
"@
        }
        'list' {
            return @"
func $name(x: i64, in storage: Allocator): i64 fails AllocError
{
    var values = try List[i64].Create($($Step.N));
    var index: i64 = 0;
    while index < $($Step.N)
    {
        values.AddReserved((x * $($Step.B) + index * $($Step.C)) % $Modulus);
        index += 1;
    }
    return (Largest$t(values.AsSpan()) + Sum$t(values.AsSpan())) % $Modulus;
}
"@
        }
        'tally' {
            return @"
func $name(x: i64): i64
{
    var tally = Tally$t { Count: 0, Sum: 0 };
    var index: i64 = 0;
    while index < $($Step.N)
    {
        Record$t(change tally, (x + index * $($Step.A)) % $($Step.C));
        index += 1;
    }
    return (tally.Sum * $($Step.B) + tally.Count) % $Modulus;
}
"@
        }
        'literal' {
            return @"
func $name(x: i64): i64
{
    return match x % 5
    {
        0 => $($Step.A),
        1 => x % $($Step.C),
        2 => (x + $($Step.C)) % $Modulus,
        _ => x % $Modulus,
    };
}
"@
        }
        'text' {
            return @"
func $name(x: i64): i64
{
    let label = match KindOf$t(x + $($Step.A))
    {
        .Alpha => "alpha",
        .Beta => "beta",
        .Gamma => "gamma",
    };
    if TextStartsWith(label, "al") { return (x + $($Step.C)) % $Modulus; }
    if TextContains(label, "et") { return x * $($Step.B) % $Modulus; }
    return x % $($Step.C);
}
"@
        }
    }
}

function Get-BukModule($Module, $Edit) {
    $t = $Module.Tag
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append(@"
// Generated by tools/generate-scale.ps1 (COMPILE-SCALE-001); do not edit.
module Scale.M$t;

import Std.Kernel.Text.{TextContains, TextStartsWith};
import Scale.Core.{Larger, Metric, Score};

"@)
    foreach ($import in $Module.Imports) { $null = $builder.Append("import Scale.M$($modules[$import - 1].Tag).{Leaf$($modules[$import - 1].Tag)};`n") }
    if ($Module.Imports.Count) { $null = $builder.Append("`n") }
    $null = $builder.Append(@"
internal enum Kind$t { Alpha, Beta, Gamma }

internal struct Point$t
{
    X: i64;
    Y: i64;
}

internal union Shape$t
{
    Circle(i64),
    Rect(Point$t),
    Empty,
}

internal enum Fault$t { TooLarge, Divisible }

internal struct Tally$t
{
    Count: i64;
    Sum: i64;
}

conform Point$t to Metric
{
    func Measure(self): i64 { return self.X * $($Module.PointWeight) + self.Y; }
}

conform Shape$t to Metric
{
    func Measure(self): i64
    {
        return match self
        {
            .Circle(radius) => radius * $($Module.CircleWeight),
            .Rect(corner) => corner.Measure(),
            .Empty => $($Module.EmptyValue),
        };
    }
}

func Record$t(change tally: Tally$t, value: i64)
{
    tally.Count += 1;
    tally.Sum = (tally.Sum + value) % $Modulus;
}

func KindOf$t(x: i64): Kind$t
{
    return match x % 3
    {
        0 => .Alpha,
        1 => .Beta,
        _ => .Gamma,
    };
}

func ShapeOf$t(x: i64): Shape$t
{
    return match KindOf$t(x)
    {
        .Alpha => Shape$t.Circle(x % 50),
        .Beta => Shape$t.Rect(Point$t { X: x % 20, Y: $($Module.PointY) }),
        .Gamma => Shape$t.Empty,
    };
}

func Check$t(x: i64): i64 fails Fault$t
{
    if x > $($Module.Limit) { fail Fault$t.TooLarge; }
    if x % $($Module.Divisor) == 0 { fail Fault$t.Divisible; }
    return x + $($Module.CheckAdd);
}

func Largest$t(values: Span[i64]): i64
{
    var best: i64 = 0;
    for value in values
    {
        let item: i64 = value;
        best = Larger(best, item);
    }
    return best;
}

func Sum$t(values: Span[i64]): i64
{
    var total: i64 = 0;
    for value in values
    {
        let item: i64 = value;
        total = (total + item) % $Modulus;
    }
    return total;
}

"@)
    foreach ($step in $Module.Steps) { $null = $builder.Append((Get-BukStep $Module $step $Edit)).Append("`n`n") }
    $null = $builder.Append(@"
internal func Leaf$t(x: i64): i64
{
    return (Step${t}_1(x) + $(Get-LeafAdd $Module $Edit)) % $Modulus;
}

internal func Run$t(x: i64, in storage: Allocator): i64 fails AllocError
{
    var tally = Tally$t { Count: 0, Sum: 0 };

"@)
    foreach ($step in $Module.Steps) { $mark = if ($step.Kind -ceq 'list') { 'try ' } else { '' }; $null = $builder.Append("    Record$t(change tally, ${mark}Step${t}_$($step.Number)(x + $($step.Number)));`n") }
    $null = $builder.Append(@"
    return (tally.Sum + tally.Count) % $Modulus;
}
"@)
    return $builder.ToString()
}

function Get-BukCore {
    return @"
// Generated by tools/generate-scale.ps1 (COMPILE-SCALE-001); do not edit.
module Scale.Core;

import Std.Kernel.{Ord, Ordering};

// Every feature module conforms its own types to Metric and scores them
// through the one generic Score, so each module adds generic instances.
internal interface Metric
{
    func Measure(self): i64;
}

internal func Score[T](item: T, weight: i64): i64 requires T: Metric
{
    return item.Measure() * weight % $Modulus;
}

internal func Larger[T](left: T, right: T): T requires T: Ord + Copy
{
    if left.Compare(right) is .Less { return right; }
    return left;
}
"@
}

function Get-BukMain([long] $Expected) {
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append(@"
// Generated by tools/generate-scale.ps1 (COMPILE-SCALE-001); do not edit.
module Main;

import Std.Platform.{Output};

"@)
    foreach ($module in $modules) { $null = $builder.Append("import Scale.M$($module.Tag).{Run$($module.Tag)};`n") }
    $null = $builder.Append(@"

const Expected: i64 = $Expected;

func Total(in storage: Allocator): i64 fails AllocError
{
    var total: i64 = 0;

"@)
    foreach ($module in $modules) { $null = $builder.Append("    total = (total + try Run$($module.Tag)($(Get-RunInput $module))) % $TotalModulus;`n") }
    $null = $builder.Append(@"
    return total;
}

export func Main(in storage: Allocator): i32
{
    let total = Total() catch { _ => -1, };
    var output = Output.Standard;
    total.Display(change output) catch { _ => panic, };
    output.Write("\n") catch { _ => panic, };
    if total == Expected { return 42; }
    return 1;
}
"@)
    return $builder.ToString()
}

# ---- Rust emitter ----

function Get-RustStep($Module, $Step) {
    $t = $Module.Tag
    $name = "step_${t}_$($Step.Number)"
    switch ($Step.Kind) {
        'shape' {
            return @"
fn $name(x: i64) -> i64 {
    let shape = shape_of_$t(x + $($Step.A));
    let checked = match check_$t(x % $Modulus) {
        Ok(value) => value,
        Err(Fault$t::TooLarge) => $($Module.TooLargeValue),
        Err(Fault$t::Divisible) => $($Module.DivisibleValue),
    };
    (score(&shape, $($Step.B)) + checked) % $Modulus
}
"@
        }
        'digits' {
            return @"
fn $name(x: i64) -> i64 {
    let mut rest = x + $($Step.A);
    let mut sum: i64 = 0;
    let mut count: i64 = 0;
    while rest != 0 {
        sum += rest % 10;
        rest /= 10;
        count += 1;
    }
    (sum * $($Step.B) + count) % $Modulus
}
"@
        }
        'kind' {
            return @"
fn $name(x: i64) -> i64 {
    match kind_of_$t(x + $($Step.A)) {
        Kind$t::Alpha => x * $($Step.B) % $Modulus,
        Kind$t::Beta => (x + $($Step.C)) % $Modulus,
        Kind$t::Gamma => score(&Point$t { x: x % 10, y: $($Step.B) }, $($Step.C)),
    }
}
"@
        }
        'cross' {
            $first = $modules[$Step.Targets[0] - 1].Tag
            $second = $modules[$Step.Targets[1] - 1].Tag
            return @"
fn $name(x: i64) -> i64 {
    (leaf_$first(x + $($Step.A)) + leaf_$second(x % 100 + $($Step.B))) % $Modulus
}
"@
        }
        'list' {
            return @"
fn $name(x: i64) -> i64 {
    let mut values: Vec<i64> = Vec::with_capacity($($Step.N));
    let mut index: i64 = 0;
    while index < $($Step.N) {
        values.push((x * $($Step.B) + index * $($Step.C)) % $Modulus);
        index += 1;
    }
    (largest_$t(&values) + sum_$t(&values)) % $Modulus
}
"@
        }
        'tally' {
            return @"
fn $name(x: i64) -> i64 {
    let mut tally = Tally$t { count: 0, sum: 0 };
    let mut index: i64 = 0;
    while index < $($Step.N) {
        record_$t(&mut tally, (x + index * $($Step.A)) % $($Step.C));
        index += 1;
    }
    (tally.sum * $($Step.B) + tally.count) % $Modulus
}
"@
        }
        'literal' {
            return @"
fn $name(x: i64) -> i64 {
    match x % 5 {
        0 => $($Step.A),
        1 => x % $($Step.C),
        2 => (x + $($Step.C)) % $Modulus,
        _ => x % $Modulus,
    }
}
"@
        }
        'text' {
            return @"
fn $name(x: i64) -> i64 {
    let label = match kind_of_$t(x + $($Step.A)) {
        Kind$t::Alpha => "alpha",
        Kind$t::Beta => "beta",
        Kind$t::Gamma => "gamma",
    };
    if label.starts_with("al") {
        return (x + $($Step.C)) % $Modulus;
    }
    if label.contains("et") {
        return x * $($Step.B) % $Modulus;
    }
    x % $($Step.C)
}
"@
        }
    }
}

function Get-RustModule($Module, $Edit) {
    $t = $Module.Tag
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append(@"
// Generated by tools/generate-scale.ps1 (COMPILE-SCALE-001); do not edit.
use crate::scale_core::{larger, score, Metric};

"@)
    foreach ($import in $Module.Imports) { $null = $builder.Append("use crate::m$($modules[$import - 1].Tag)::leaf_$($modules[$import - 1].Tag);`n") }
    if ($Module.Imports.Count) { $null = $builder.Append("`n") }
    $null = $builder.Append(@"
#[derive(Clone, Copy)]
pub(crate) enum Kind$t {
    Alpha,
    Beta,
    Gamma,
}

#[derive(Clone, Copy)]
pub(crate) struct Point$t {
    x: i64,
    y: i64,
}

#[derive(Clone, Copy)]
pub(crate) enum Shape$t {
    Circle(i64),
    Rect(Point$t),
    Empty,
}

pub(crate) enum Fault$t {
    TooLarge,
    Divisible,
}

pub(crate) struct Tally$t {
    count: i64,
    sum: i64,
}

impl Metric for Point$t {
    fn measure(&self) -> i64 {
        self.x * $($Module.PointWeight) + self.y
    }
}

impl Metric for Shape$t {
    fn measure(&self) -> i64 {
        match self {
            Shape$t::Circle(radius) => radius * $($Module.CircleWeight),
            Shape$t::Rect(corner) => corner.measure(),
            Shape$t::Empty => $($Module.EmptyValue),
        }
    }
}

fn record_$t(tally: &mut Tally$t, value: i64) {
    tally.count += 1;
    tally.sum = (tally.sum + value) % $Modulus;
}

fn kind_of_$t(x: i64) -> Kind$t {
    match x % 3 {
        0 => Kind$t::Alpha,
        1 => Kind$t::Beta,
        _ => Kind$t::Gamma,
    }
}

fn shape_of_$t(x: i64) -> Shape$t {
    match kind_of_$t(x) {
        Kind$t::Alpha => Shape$t::Circle(x % 50),
        Kind$t::Beta => Shape$t::Rect(Point$t { x: x % 20, y: $($Module.PointY) }),
        Kind$t::Gamma => Shape$t::Empty,
    }
}

fn check_$t(x: i64) -> Result<i64, Fault$t> {
    if x > $($Module.Limit) {
        return Err(Fault$t::TooLarge);
    }
    if x % $($Module.Divisor) == 0 {
        return Err(Fault$t::Divisible);
    }
    Ok(x + $($Module.CheckAdd))
}

fn largest_$t(values: &[i64]) -> i64 {
    let mut best: i64 = 0;
    for &item in values {
        best = larger(best, item);
    }
    best
}

fn sum_$t(values: &[i64]) -> i64 {
    let mut total: i64 = 0;
    for &item in values {
        total = (total + item) % $Modulus;
    }
    total
}

"@)
    foreach ($step in $Module.Steps) { $null = $builder.Append((Get-RustStep $Module $step)).Append("`n`n") }
    $null = $builder.Append(@"
pub(crate) fn leaf_$t(x: i64) -> i64 {
    (step_${t}_1(x) + $(Get-LeafAdd $Module $Edit)) % $Modulus
}

pub(crate) fn run_$t(x: i64) -> i64 {
    let mut tally = Tally$t { count: 0, sum: 0 };

"@)
    foreach ($step in $Module.Steps) { $null = $builder.Append("    record_$t(&mut tally, step_${t}_$($step.Number)(x + $($step.Number)));`n") }
    $null = $builder.Append(@"
    (tally.sum + tally.count) % $Modulus
}
"@)
    return $builder.ToString()
}

function Get-RustCore {
    return @"
// Generated by tools/generate-scale.ps1 (COMPILE-SCALE-001); do not edit.
pub(crate) trait Metric {
    fn measure(&self) -> i64;
}

pub(crate) fn score<T: Metric>(item: &T, weight: i64) -> i64 {
    item.measure() * weight % $Modulus
}

pub(crate) fn larger<T: Ord + Copy>(left: T, right: T) -> T {
    if left < right {
        return right;
    }
    left
}
"@
}

function Get-RustMain([long] $Expected) {
    $builder = [Text.StringBuilder]::new()
    $null = $builder.Append("// Generated by tools/generate-scale.ps1 (COMPILE-SCALE-001); do not edit.`n#![allow(dead_code)]`n`nmod scale_core;`n")
    foreach ($module in $modules) { $null = $builder.Append("mod m$($module.Tag);`n") }
    $null = $builder.Append("`nconst EXPECTED: i64 = $Expected;`n`nfn total() -> i64 {`n    let mut total: i64 = 0;`n")
    foreach ($module in $modules) { $null = $builder.Append("    total = (total + m$($module.Tag)::run_$($module.Tag)($(Get-RunInput $module))) % $TotalModulus;`n") }
    $null = $builder.Append(@"
    total
}

fn main() {
    let total = total();
    println!("{}", total);
    std::process::exit(if total == EXPECTED { 42 } else { 1 });
}
"@)
    return $builder.ToString()
}

# ---- Output ----

function Write-Text([string] $Path, [string] $Text) {
    $directory = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $directory)) { $null = New-Item -ItemType Directory -Path $directory }
    [IO.File]::WriteAllText($Path, $Text.Replace("`r`n", "`n").TrimEnd("`n") + "`n", [Text.UTF8Encoding]::new($false))
}

$noEdit = [pscustomobject]@{ Index = 0; Delta = 0 }
$expected = Get-Total $noEdit
# The -Edits variants raise the edited leaf constant by the first deltas (1, 2, ...)
# whose totals differ from the base and from each other: the after-edit output check
# proves a rebuild only when the edit changes the output, and distinct outputs prove
# which variant's executable ran (PERF-VERIFY-001 T3.16). The leaf is taken modulo
# $Modulus, so deltas stay below it.
$variants = [Collections.Generic.List[object]]::new()
$totals = [Collections.Generic.HashSet[long]]::new()
$null = $totals.Add($expected)
for ($delta = 1; $variants.Count -lt $Edits -and $delta -lt $Modulus; $delta++) {
    $candidate = [pscustomobject]@{ Index = $editIndex; Delta = $delta }
    $total = Get-Total $candidate
    if ($totals.Add($total)) { $variants.Add([pscustomobject]@{ Edit = $candidate; Total = $total }) }
}
if ($variants.Count -lt $Edits) { throw "seed $Seed at $Lines lines: the one-module edit does not yield $Edits distinct outputs; choose another seed" }

$root = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $root) {
    if (@(Get-ChildItem -LiteralPath $root -Force).Count) { throw "output directory $root is not empty" }
}
else { $null = New-Item -ItemType Directory -Path $root }
$editModule = $modules[$editIndex - 1]
$sources = [ordered]@{}
if ($Language -ceq 'buk') {
    if (-not $StdRoot) { throw 'a Buk program needs -StdRoot <lib directory>' }
    # Manifests admit only relative dependency paths.
    $std = [IO.Path]::GetRelativePath($root, [IO.Path]::GetFullPath($StdRoot)).Replace('\', '/')
    Write-Text (Join-Path $root 'buk.toml') @"
[package]
name = "Scale.Program"
version = "0.1.0"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
kernel = { path = "$std/Std.Kernel", version = "0.1.0" }
platform = { path = "$std/Std.Platform", version = "0.1.0" }
"@
    $sources['src/core.buk'] = Get-BukCore
    foreach ($module in $modules) { $sources["src/m$($module.Tag).buk"] = Get-BukModule $module $noEdit }
    $sources['src/main.buk'] = Get-BukMain $expected
    $editPath = "src/m$($editModule.Tag).buk"
    $editTexts = @($variants | ForEach-Object { Get-BukModule $editModule $_.Edit })
}
else {
    Write-Text (Join-Path $root 'Cargo.toml') @"
[package]
name = "scale_program"
version = "0.1.0"
edition = "2021"

[dependencies]

[profile.dev]
incremental = true
"@
    $sources['src/scale_core.rs'] = Get-RustCore
    foreach ($module in $modules) { $sources["src/m$($module.Tag).rs"] = Get-RustModule $module $noEdit }
    $sources['src/main.rs'] = Get-RustMain $expected
    $editPath = "src/m$($editModule.Tag).rs"
    $editTexts = @($variants | ForEach-Object { Get-RustModule $editModule $_.Edit })
}
$lineCount = 0
foreach ($entry in $sources.GetEnumerator()) {
    Write-Text (Join-Path $root $entry.Key) $entry.Value
    $lineCount += ($entry.Value.TrimEnd("`n") -split "`n").Count
}
# The edited module variants live outside the source root (edit/<n>/, n from 1); the
# measurement copies one over.
for ($index = 0; $index -lt $variants.Count; $index++) { Write-Text (Join-Path $root "edit/$($index + 1)/$editPath") $editTexts[$index] }

$description = [ordered]@{
    schemaVersion = 'buk.compile-scale-program.v2'
    language = $Language
    seed = $Seed
    requestedLines = $Lines
    lines = $lineCount
    featureModules = $featureCount
    files = $sources.Count
    functions = [int](@($modules | ForEach-Object { $_.Steps.Count + 2 } | Measure-Object -Sum).Sum)
    expectedExit = 42
    expectedStdout = "$expected`n"
    editPath = $editPath
    edits = @(for ($index = 0; $index -lt $variants.Count; $index++) {
        [ordered]@{ replacement = "edit/$($index + 1)/$editPath"; leafDelta = $variants[$index].Edit.Delta; expectedExit = 1; expectedStdout = "$($variants[$index].Total)`n" }
    })
}
Write-Text (Join-Path $root 'scale.json') ($description | ConvertTo-Json -Depth 4)
