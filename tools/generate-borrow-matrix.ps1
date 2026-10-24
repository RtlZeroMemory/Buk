# What this file is: the generator of the borrow matrix (BORROW-MATRIX-001 part
# 1): Buk programs over the dimensions of the borrow audit's section 6.1, each
# with its coordinates and the outcome the verdict model expects.
# What it does: writes one case per admissible combination of the chosen
# selection into -OutputDirectory (a .buk file, or a directory holding main.buk
# and lib.buk when the boundary is a library), plus matrix.json, which lists the
# seed, the selection, the generator revision, every case and every skipped
# combination with its reason. With -Twins it also writes each case's
# metamorphic rewrites and its source-free twin (tools/borrow-matrix.ps1
# compares their verdicts with the base case's).
# Why and how: it is a pure function of -Seed and -Selection (no clock, no
# environment, ordinal order, LF line endings), so a run can be reproduced from
# the seed and the generator revision. The selection `sample:<n>` draws n
# distinct admissible rows of the full product (the rotating part of the S3
# sample, seeded by the base commit). A program creates a borrow of b.Bytes
# (creation C), carries it (carrier K), performs an access (W) in a context (X)
# through a boundary (B), and reads index 0 through the carrier after or before
# the access (U). The model of the audit's section 6.3 gives the verdict:
# reject with SEM202 exactly when the access overlaps the loan (an exclusive
# loan meets any access to b.Bytes, a shared loan meets a write, move or
# invalidation) and the carrier is used afterwards; a call's own argument
# conflict (a closure argument beside `change b`) is SEM125. An accepted program
# exits 42, the byte the carrier reads. A cell whose verdict depends on the
# precision of an access summary (a method that changes only Count, while the
# loan may cover all of b) accepts either verdict; it is safe either way, so
# `either` measures precision, never soundness. Combinations outside the
# model's fragment are skipped with a reason, never guessed. The model encodes
# two corrections of the audit's prototype: a `let` holder of a MutableSpan is a
# shared downgrade (the holder here is a `var`), and a closure that captures b
# captures the whole receiver, so a Count-only method in a closure conflicts.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Selection,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [ValidateRange(0, 2147483647)] [int] $Seed = 1,
    [switch] $Twins
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)

# ---- Dimensions ----

$Dimensions = [ordered]@{
    C = @('span', 'mspan', 'slice', 'xslice', 'split', 'fnview', 'method', 'methodx', 'fnexcl', 'iface', 'take', 'closure', 'gcall', 'scratch')
    K = @('direct', 'alias', 'varalias', 'field', 'option', 'idfn', 'generic', 'closure', 'varbranch', 'loopcarry', 'matchjoin', 'fieldstore', 'elemstore', 'isbind', 'ownertake')
    W = @('write', 'read', 'change', 'method', 'bump', 'assign', 'take', 'other', 'nested', 'nestedread', 'callable', 'closurearg', 'midarg')
    X = @('plain', 'if', 'while', 'loop', 'match', 'catch', 'closure')
    U = @('after', 'before')
    B = @('same', 'helper', 'generic', 'library', 'scopehelper')
}

# Creation: loan kind (S shared, X exclusive), view type, statements, expression.
$Creations = @{
    span = @('S', 'Span[u8]', @(), 'b.Bytes.AsSpan()')
    mspan = @('X', 'MutableSpan[u8]', @(), 'b.Bytes.AsMutableSpan()')
    slice = @('S', 'Span[u8]', @(), 'b.Bytes.AsSpan()[0..2]')
    xslice = @('X', 'MutableSpan[u8]', @('var ms = b.Bytes.AsMutableSpan();'), '(change ms)[0..2]')
    split = @('X', 'MutableSpan[u8]', @('var whole = b.Bytes.AsMutableSpan();', 'let (h, t) = whole.SplitAtMut(2);'), 'h')
    fnview = @('S', 'Span[u8]', @(), 'HeadS(b.Bytes.AsSpan())')
    method = @('S', 'Span[u8]', @(), 'b.ViewS()')
    methodx = @('X', 'MutableSpan[u8]', @(), 'b.ViewX()')
    fnexcl = @('X', 'MutableSpan[u8]', @(), 'ExclOf(change b)')
    iface = @('S', 'Span[u8]', @(), 'b.IView()')
    take = @('X', 'MutableSpan[u8]', @(), 'IdX(take b.Bytes.AsMutableSpan())')
    closure = @('S', 'Span[u8]', @('let mk: scoped func(): Span[u8] = || b.Bytes.AsSpan();'), 'mk()')
    gcall = @('S', 'Span[u8]', @(), 'Call(|| b.Bytes.AsSpan())')
    scratch = @('S', 'Span[u8]', @('var values = List[u8].Create(1, in: temp) catch { _ => panic, };', 'values.Add(42) catch { _ => panic, };'), 'values.AsSpan()')
}
# Creations whose loan may cover all of b rather than b.Bytes.
$WholeReceiver = @('method', 'methodx', 'fnexcl', 'iface', 'closure', 'gcall')

# Access: the loan kinds it conflicts with, the statement in Main, the expression
# form (for match and catch arms; $null when none), the helper call and the
# generic helper call ($null when none). A helper or generic call is an i32
# expression. `bump` changes only Count; `other` changes another variable.
$Accesses = @{
    write = @('SX', 'b.Bytes[0] = 7;', $null, 'ActWrite(change b)', 'GPoke(change b)')
    read = @('X', 'extra = extra + i32.From(b.Bytes[0]) - 42;', 'i32.From(b.Bytes[0]) - 42', 'ActRead(b)', 'GPeek(b)')
    change = @('SX', 'Poke(change b);', 'PokeR(change b)', 'ActChange(change b)', 'GPoke(change b)')
    method = @('SX', 'b.Poke();', $null, 'ActMethod(change b)', 'GPoke(change b)')
    bump = @('', 'b.Bump();', $null, 'ActBump(change b)', 'GBump(change b)')
    assign = @('SX', 'b = B { Bytes: [7; 4], Count: 0 };', $null, 'ActAssign(change b)', 'GSet(change b, take B { Bytes: [7; 4], Count: 0 })')
    take = @('SX', 'extra = extra + Consume(take b);', 'Consume(take b)', 'ActTake(take b)', 'GTake(take b)')
    other = @('', 'Poke(change c);', 'PokeR(change c)', 'ActChange(change c)', 'GPoke(change c)')
    nested = @('SX', 'extra = extra + Outer(Inner(change b));', 'Outer(Inner(change b))', 'ActNested(change b)', $null)
    nestedread = @('SX', 'extra = extra + NestedRead(change b);', 'NestedRead(change b)', 'ActNestedRead(change b)', $null)
    callable = @('SX', 'let g: func(change y: B) = Poke; g(change b);', $null, 'ActCallable(change b)', $null)
    closurearg = @('SX', 'extra = extra + RunC(change b, || ReadB(b));', 'RunC(change b, || ReadB(b))', 'ActClosureArg(change b)', $null)
    midarg = @('SX', 'extra = extra + Ordered(change b, Inner(change b));', 'Ordered(change b, Inner(change b))', $null, $null)
}

# ---- Program text ----

# The declarations every program uses. With a library boundary they form module
# Lib of a separate package (every declaration exported) that Main imports.
# ActClosureArg is the one declaration the model rejects (a closure argument
# beside `change x`, SEM125), so only the case whose access it is declares it:
# every other program must stay valid whatever that rule's fix reports. It never
# goes into a library: a closure literal in both packages fails to link today
# (LNK006, a duplicate buk_callable symbol; tests/borrow-matrix/t1 holds the repro).
function Get-Support([string] $X, [switch] $ClosureArgument) {
    $C = if ($ClosureArgument) { "func ActClosureArg(change x: B): i32 { return RunC(change x, || ReadB(x)); }`n" } else { '' }
    return @"
${X}struct B
{
    Bytes: [u8; 4];
    Count: u8;
    ${X}func Poke(change self) { self.Bytes[0] = 7; }
    ${X}func Bump(change self) { self.Count = self.Count + 1; }
    ${X}func ViewS(self): Span[u8] { return self.Bytes.AsSpan(); }
    ${X}func ViewX(change self): MutableSpan[u8] { return self.Bytes.AsMutableSpan(); }
}
${X}interface HasView { func IView(self): Span[u8]; }
conform B to HasView { func IView(self): Span[u8] { return self.Bytes.AsSpan(); } }
${X}interface Pokeable { func IPoke(change self); func IBump(change self); func IPeek(self): u8; }
conform B to Pokeable
{
    func IPoke(change self) { self.Bytes[0] = 7; }
    func IBump(change self) { self.Count = self.Count + 1; }
    func IPeek(self): u8 { return self.Bytes[0]; }
}
${X}struct HS { S: Span[u8]; }
${X}struct HX { S: MutableSpan[u8]; }
@move_only ${X}struct OS { S: Span[u8]; }
@move_only ${X}struct OX { S: MutableSpan[u8]; }
${X}func MoveS(take owner: OS): OS { return owner; }
${X}func MoveX(take owner: OX): OX { return owner; }
${X}func FillS(change target: HS, source: Span[u8]) { target.S = source; }
${X}func FillX(change target: HX, take source: MutableSpan[u8]) { target.S = source; }
${X}func FillSlot(change target: [Span[u8]; 1], source: Span[u8]) { target[0] = source; }
${X}func Poke(change x: B) { x.Bytes[0] = 7; }
${X}func PokeR(change x: B): i32 { x.Bytes[0] = 7; return 0; }
${X}func Consume(take x: B): i32 { return i32.From(x.Bytes[0]) - 42; }
${X}func Fallible(): i32 fails i32 { fail 3; }
${X}func IdS(s: Span[u8]): Span[u8] { return s; }
${X}func IdX(take s: MutableSpan[u8]): MutableSpan[u8] { return s; }
${X}func IdG[T](take x: T): T { return x; }
${X}func Call[T](f: scoped func(): T): T { return f(); }
${X}func HeadS(s: Span[u8]): Span[u8] { return s[0..2]; }
${X}func ExclOf(change x: B): MutableSpan[u8] { return x.Bytes.AsMutableSpan(); }
${X}func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
${X}func ReadX(s: MutableSpan[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
${X}func ReadB(x: B): u8 { return x.Bytes[0]; }
${X}func Inner(change x: B): i32 { x.Bytes[0] = 7; return 0; }
${X}func Outer(n: i32): i32 { return n; }
${X}func Ordered(change x: B, n: i32): i32 { x.Bytes[0] = 7; return n; }
${X}func NestedRead(change x: B): i32 { let k = x.Bytes[1]; return Outer(Inner(change x)) + i32.From(k) - 42; }
${X}func RunC(change x: B, f: scoped func(): u8): i32 { x.Bytes[0] = 7; return i32.From(f()) - 7; }
${X}func RunCSwapped(f: scoped func(): u8, change x: B): i32 { x.Bytes[0] = 7; return i32.From(f()) - 7; }
${X}func ActWrite(change x: B): i32 { x.Bytes[0] = 7; return 0; }
${X}func ActRead(x: B): i32 { return i32.From(x.Bytes[0]) - 42; }
${X}func ActChange(change x: B): i32 { Poke(change x); return 0; }
${X}func ActMethod(change x: B): i32 { x.Poke(); return 0; }
${X}func ActBump(change x: B): i32 { x.Bump(); return 0; }
${X}func ActAssign(change x: B): i32 { x = B { Bytes: [7; 4], Count: 0 }; return 0; }
${X}func ActTake(take x: B): i32 { return Consume(take x); }
${X}func ActNested(change x: B): i32 { return Outer(Inner(change x)); }
${X}func ActNestedRead(change x: B): i32 { let k = x.Bytes[1]; return Outer(Inner(change x)) + i32.From(k) - 42; }
${X}func ActCallable(change x: B): i32 { let g: func(change y: B) = Poke; g(change x); return 0; }
${C}${X}func GPoke[T](change x: T): i32 requires T: Pokeable { x.IPoke(); return 0; }
${X}func GPeek[T](x: T): i32 requires T: Pokeable { return i32.From(x.IPeek()) - 42; }
${X}func GBump[T](change x: T): i32 requires T: Pokeable { x.IBump(); return 0; }
${X}func GSet[T](change x: T, take v: T): i32 requires T: Copy { x = v; return 0; }
${X}func GTake[T](take x: T): i32 { return 0; }
"@
}

$SupportNames = @('B', 'HasView', 'Pokeable', 'HS', 'HX', 'OS', 'OX', 'MoveS', 'MoveX', 'FillS', 'FillX', 'FillSlot', 'Ordered', 'Poke', 'PokeR', 'Consume', 'Fallible', 'IdS', 'IdX', 'IdG', 'Call', 'HeadS', 'ExclOf',
    'ReadS', 'ReadX', 'ReadB', 'Inner', 'Outer', 'NestedRead', 'RunC', 'RunCSwapped', 'ActWrite', 'ActRead', 'ActChange', 'ActMethod', 'ActBump',
    'ActAssign', 'ActTake', 'ActNested', 'ActNestedRead', 'ActCallable', 'GPoke', 'GPeek', 'GBump', 'GSet', 'GTake')

# The carrier's statements and the read through it; $null when the carrier has
# no form for the creation. The rewrites `generic` and `parenthesize` change the
# creation expression and the read.
function Get-Carrier([string] $K, [string] $Expression, [string] $Kind, [string] $ViewType, [string] $Rewrite) {
    $read = if ($Kind -ceq 'S') { 'ReadS' } else { 'ReadX' }
    $holder = if ($Kind -ceq 'S') { 'HS' } else { 'HX' }
    if ($Rewrite -ceq 'generic') { $Expression = "IdG(take $Expression)" }
    $use = { param([string] $Name) if ($Rewrite -ceq 'parenthesize') { "$read(($Name))" } else { "$read($Name)" } }
    switch ($K) {
        'direct' { return @(@("let v = $Expression;"), (& $use 'v')) }
        'alias' { return @(@("let v0 = $Expression;", 'let v = v0;'), (& $use 'v')) }
        'varalias' { return @(@("let v0 = $Expression;", 'var v = v0;'), (& $use 'v')) }
        # A `let` holder of a MutableSpan lends only shared access (the OD2b downgrade), so the exclusive holder is a `var`.
        'field' { return @(@("$(if ($Kind -ceq 'S') { 'let' } else { 'var' }) hv = $holder { S: $Expression };"), (& $use 'hv.S')) }
        'fieldstore' { return @(@("var hv = $holder { S: $(if ($Kind -ceq 'S') { 'other.AsSpan()' } else { 'other.AsMutableSpan()' }) };", $(if ($Kind -ceq 'S') { "FillS(change hv, $Expression);" } else { "FillX(change hv, take $Expression);" })), (& $use 'hv.S')) }
        'elemstore' { if ($Kind -ceq 'S') { return @(@('var slots: [Span[u8]; 1] = [other.AsSpan()];', "FillSlot(change slots, $Expression);"), (& $use 'slots[0]')) } }
        'isbind' { if ($Kind -ceq 'S') { return @(@("let ov: Option[$ViewType] = .Some($Expression);", 'if ov is not .Some(v) { return 9; }'), (& $use 'v')) } }
        'ownertake' { $owner = if ($Kind -ceq 'S') { 'OS' } else { 'OX' }; $move = if ($Kind -ceq 'S') { 'MoveS' } else { 'MoveX' }; return @(@("var original = $owner { S: $Expression };", "var moved = $move(take original);"), (& $use 'moved.S')) }
        'option' { return @(@("let ov: Option[$ViewType] = .Some($Expression);"), "match ov { .None => 9, .Some(s) => $(& $use 's'), }") }
        'idfn' { if ($Kind -ceq 'S') { return @(@("let v = IdS($Expression);"), (& $use 'v')) } else { return @(@("let v = IdX(take $Expression);"), (& $use 'v')) } }
        'generic' { return @(@("let v = IdG(take $Expression);"), (& $use 'v')) }
        'closure' { return @(@("let v0 = $Expression;", "let rd: scoped func(): u8 = || $(& $use 'v0');"), 'rd()') }
        'varbranch' { if ($Kind -ceq 'S') { return @(@('var v = other.AsSpan();', "if flag { v = $Expression; }"), (& $use 'v')) } }
        'loopcarry' { if ($Kind -ceq 'S') { return @(@('var v = other.AsSpan();', 'var li: usize = 0;', "while li < 2 { if li == 1 { v = $Expression; } li = li + 1; }"), (& $use 'v')) } }
        'matchjoin' { if ($Kind -ceq 'S') { return @(@("let v = match flag { true => $Expression, false => other.AsSpan(), };"), (& $use 'v')) } }
    }
    return $null
}

# The access statement and expression through boundary $B; $null when the
# access has no form there.
function Get-AccessForm([string] $W, [string] $B, [string] $Rewrite) {
    $entry = $Accesses[$W]
    if ($B -ceq 'same') {
        $statement = $entry[1]
        $expression = $entry[2]
        if ($W -ceq 'closurearg' -and $Rewrite -ceq 'let-bind') {
            return @('let f: scoped func(): u8 = || ReadB(b); extra = extra + RunC(change b, f);', $null)
        }
        if ($W -ceq 'closurearg' -and $Rewrite -ceq 'reorder') {
            return @('extra = extra + RunCSwapped(|| ReadB(b), change b);', 'RunCSwapped(|| ReadB(b), change b)')
        }
        return @($statement, $expression)
    }
    $call = if ($B -ceq 'generic') { $entry[4] } else { $entry[3] }
    if (-not $call -or ($W -ceq 'closurearg' -and $B -ceq 'library')) { return $null }
    return @("extra = extra + $call;", $call)
}

# The statements of the access in context $X; $null when the context has no form.
function Get-Context([string] $X, [string] $W, [string] $Statement, [string] $Expression) {
    switch ($X) {
        'plain' { return @($Statement) }
        'if' { return @("if flag { $Statement }") }
        'while' { if ($W -cne 'take') { return @('var wi: usize = 0;', "while wi < 1 { $Statement wi = wi + 1; }") } }
        # A take inside a loop body is a move in a loop (SEM123), even when the body runs once.
        'loop' { if ($W -cne 'take') { return @("loop { $Statement break; }") } }
        'match' { if ($Expression) { return @("extra = extra + match flag { true => $Expression, false => 0, };") } }
        'catch' { if ($Expression) { return @("extra = extra + (Fallible() catch { _ => $Expression, });") } }
        'closure' { if ($W -notin @('take', 'assign', 'closurearg')) { return @("var act: scoped func change() = || { $Statement };", 'act();') } }
    }
    return $null
}

# The model's verdict for one combination.
function Get-Expectation([string] $C, [string] $W, [string] $X, [string] $U, [string] $B) {
    if ($W -cin @('closurearg', 'midarg')) { return 'reject SEM125|SEM202' }
    if ($U -ceq 'before') { return 'accept 42' }
    $kind = $Creations[$C][0]
    $conflicts = $Accesses[$W][0]
    # A closure captures the variable b, so a Count-only method in a closure changes the whole receiver.
    if ($X -ceq 'closure' -and $W -ceq 'bump') { $conflicts = 'SX' }
    if ($W -ceq 'bump' -and $X -cne 'closure' -and ($B -cne 'same' -or $WholeReceiver -ccontains $C)) { return 'reject SEM202 or accept 42' }
    if ($conflicts.Contains($kind)) { return 'reject SEM202' }
    return 'accept 42'
}

# The program of one combination: $null and a reason when it is outside the
# model's fragment, otherwise its main.buk text and (library boundary) lib.buk.
function New-ScopeProgram([string[]] $Row, [string] $Rewrite, [string] $Twin) {
    $C, $K, $W, $X, $U, $B = $Row
    $kind, $viewType, $pre, $expression = $Creations[$C]
    $carrier = Get-Carrier $K $expression $kind $viewType $Rewrite
    $access = 'try SpawnAndWrite(change scope, change ' + $(if ($W -ceq 'other') { 'c' } else { 'b' }) + ');'
    if ($Rewrite -ceq 'block') { $access = '{ ' + $access + ' }' }
    $body = @($carrier[0])
    if ($U -ceq 'before') { $body += "let item = $($carrier[1]);" }
    $body += $access
    if ($U -ceq 'after') { $body += "let item = $($carrier[1]);" }
    $body += 'if ' + $(if ($W -ceq 'other') { 'c' } else { 'b' }) + '.Bytes[0] != 7 { panic; }'
    $body += 'answer = i32.From(item);'
    $header = @('// deps: Std.Kernel, Std.Thread', "// expect-verdict: $(Get-Expectation $C $W $X $U $B)", "// matrix: C=$C K=$K W=$W X=$X U=$U B=$B")
    if ($Twin) { $header += "// twin: $Twin $Rewrite" }
    $text = @($header) + @('module Main;', 'import Std.Kernel.{Option, Range};', 'import Std.Thread.{Scope, ThreadScope, ThreadScopeOutcome};', (Get-Support ''))
    $text += @'
func Empty(): Unit fails i32 { return; }
func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; panic; }
func SpawnAndWrite(change scope: ThreadScope[i32], change target: B) fails i32 {
    match scope.Spawn(|| try Empty()) {
        .Started => 0,
        .NotStarted(failure) => Discard(take failure.Work),
        .Capacity(failure) => Discard(take failure.Work),
    };
    target.Bytes[0] = 7;
}
func Run(in storage: Allocator): i32 fails AllocError {
    var answer: i32 = 0;
    use events = try Scope[i32](1, |scope| {
        var b = B { Bytes: [42; 4], Count: 0 };
        var c = B { Bytes: [5; 4], Count: 0 };
'@
    $text += @($body | ForEach-Object { "        $_" })
    $text += @'
    }, in: storage).IntoEvents();
    if events.Count() != 2 { return 3; }
    return answer;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 3, }; }
'@
    return [pscustomobject]@{ skip = $null; main = ($text -join "`n") + "`n"; lib = $null }
}

function New-MatrixProgram([string[]] $Row, [string] $Rewrite, [string] $Twin) {
    $C, $K, $W, $X, $U, $B = $Row
    $kind, $viewType, $pre, $expression = $Creations[$C]
    $extension = $C -ceq 'scratch' -or $K -cin @('fieldstore', 'elemstore', 'isbind', 'ownertake') -or $W -ceq 'midarg' -or $B -ceq 'scopehelper'
    if ($extension -and ($X -cne 'plain' -or $Rewrite -notin @('', 'block', 'parenthesize'))) { return [pscustomobject]@{ skip = 'new forms currently model only plain contexts and block/parenthesized twins' } }
    if ($C -ceq 'scratch' -and ($K -cne 'direct' -or $W -cnotin @('write', 'read', 'other') -or $B -cne 'same')) { return [pscustomobject]@{ skip = 'scratch models a shared List view with local write/read/unrelated access; owner escape and scope crossing use fixed controls' } }
    if ($K -cin @('fieldstore', 'elemstore', 'isbind', 'ownertake') -and ($C -cnotin @('span', 'mspan') -or $W -cnotin @('write', 'read', 'other') -or $B -cne 'same')) { return [pscustomobject]@{ skip = 'new carriers model direct shared/exclusive array backing with local write/read/unrelated access' } }
    if ($W -ceq 'midarg' -and ($C -cnotin @('span', 'mspan') -or $K -cne 'direct' -or $B -cne 'same')) { return [pscustomobject]@{ skip = 'midarg models a later nested Change during the first argument reservation' } }
    if ($B -ceq 'scopehelper') {
        if ($C -cnotin @('span', 'mspan') -or $K -cne 'direct' -or $W -cnotin @('write', 'other')) { return [pscustomobject]@{ skip = 'scopehelper models synchronous writes and a noncapturing child; a child borrowing a helper input is outside BA8 retention and uses fixed SEM351 controls' } }
        return New-ScopeProgram $Row $Rewrite $Twin
    }
    # The binder rejects a take of a slice expression (SEM124 "field transfer requires Phase 3 place analysis",
    # a binder limit; the audit's matrix met it in two cells), so these cells are outside the model.
    $takesCreation = $K -ceq 'generic' -or ($K -ceq 'idfn' -and $kind -ceq 'X') -or $Rewrite -ceq 'generic'
    if ($takesCreation -and $C -cin @('slice', 'xslice')) { return [pscustomobject]@{ skip = "a take of the slice expression of $C is a binder limit (SEM124)" } }
    $carrier = Get-Carrier $K $expression $kind $viewType $Rewrite
    if ($null -eq $carrier) { return [pscustomobject]@{ skip = "carrier $K has no form for the exclusive creation $C" } }
    $access = Get-AccessForm $W $B $Rewrite
    if ($C -ceq 'scratch') {
        $access = switch ($W) {
            'write' { @('values.Add(7) catch { _ => panic, };', $null) }
            'read' { @('extra = extra + i32.From(ReadS(values.AsSpan())) - 42;', $null) }
            'other' { @('Poke(change c);', $null) }
        }
    }
    if ($null -eq $access) { return [pscustomobject]@{ skip = $(if ($W -ceq 'closurearg' -and $B -ceq 'library') { 'access closurearg has no library form: a closure literal in both packages fails to link (LNK006)' } else { "access $W has no $B form" }) } }
    $context = Get-Context $X $W $access[0] $access[1]
    if ($null -eq $context) { return [pscustomobject]@{ skip = "access $W has no form in context $X" } }
    if ($Rewrite -ceq 'block') { $context = @('{') + @($context | ForEach-Object { "    $_" }) + @('}') }
    if ($Rewrite -ceq 'closure') { $context = @("var act: scoped func change() = || { $($context -join ' ') };", 'act();') }
    $lines = @($pre) + @($carrier[0])
    if ($U -ceq 'after') { $lines += $context; $lines += "let item: u8 = $($carrier[1]);" }
    else { $lines += "let item: u8 = $($carrier[1]);"; $lines += $context }
    if ($U -ceq 'before' -and $W -ceq 'write') { $lines += $(if ($C -ceq 'scratch') { 'if values.Count() != 2 { return 3; } if ReadS(values.AsSpan()[1..]) != 7 { return 4; }' } else { 'if b.Bytes[0] != 7 { return 3; }' }) }
    if ($W -ceq 'other') { $lines += 'if c.Bytes[0] != 7 { return 3; }' }
    $lines += 'return i32.From(item) + extra;'
    $library = $B -ceq 'library'
    $header = @($(if ($C -ceq 'scratch') { '// deps: Std.Kernel, Std.Memory' } else { '// deps: Std.Kernel' }), "// expect-verdict: $(Get-Expectation $C $W $X $U $B)", "// matrix: C=$C K=$K W=$W X=$X U=$U B=$B")
    if ($Twin) { $header += "// twin: $Twin $Rewrite" }
    $imports = @('import Std.Kernel.{Option, Range, Rejected};')
    if ($library) { $imports += "import Lib.{$($SupportNames -join ', ')};" }
    $main = @($header) + @('module Main;') + $imports
    if (-not $library) { $main += @((Get-Support '' -ClosureArgument:($W -ceq 'closurearg' -and $B -ceq 'helper')) -split "`n") }
    $main += @('export func Main(): i32', '{')
    if ($C -ceq 'scratch') { $main += '    scratch 256 as temp {' }
    $main += @('    var b = B { Bytes: [42; 4], Count: 0 };', '    var c = B { Bytes: [5; 4], Count: 0 };', '    var other: [u8; 4] = [9; 4];', '    let flag = true;', '    var extra: i32 = 0;')
    $main += @($lines | ForEach-Object { "    $_" })
    $main += '}'
    if ($C -ceq 'scratch') { $main += '}' }
    $lib = if ($library) { (@('module Lib;', 'import Std.Kernel.{Option, Range};') + @((Get-Support 'export ') -split "`n")) -join "`n" } else { $null }
    return [pscustomobject]@{ skip = $null; main = (($main -join "`n") + "`n"); lib = $(if ($lib) { $lib + "`n" } else { $null }) }
}

# ---- Twins ----

# The metamorphic rewrites that apply to a base combination, with the
# precondition that keeps each an equivalence (the audit's section 6.3).
function Get-Rewrites([string[]] $Row) {
    $C, $K, $W, $X, $U, $B = $Row
    $rewrites = [Collections.Generic.List[object]]::new()
    if ($C -ceq 'scratch' -or $K -cin @('fieldstore', 'elemstore', 'isbind', 'ownertake') -or $W -ceq 'midarg' -or $B -ceq 'scopehelper') { return @(@('block', $Row), @('parenthesize', $Row)) }
    # 1. Bind a temporary to a let: the closure argument of the call.
    if ($W -ceq 'closurearg' -and $B -ceq 'same') { $rewrites.Add(@('let-bind', $Row)) }
    # 2. Reorder two independent arguments: the closure and `change b` (the closure has no effect before the call).
    if ($W -ceq 'closurearg' -and $B -ceq 'same') { $rewrites.Add(@('reorder', $Row)) }
    # 3. Wrap the access statements in a block (they declare nothing used after it).
    $rewrites.Add(@('block', $Row))
    # 4. Move a plain access into a closure invoked at once: only accesses whose place is already all of b or unrelated to b,
    #    because the closure captures the variable b (a Count-only method would become a whole-receiver change).
    if ($X -ceq 'plain' -and $W -notin @('bump', 'take', 'assign', 'closurearg')) { $rewrites.Add(@('closure', $Row)) }
    # 5. Route the created value through a generic take identity (its dependencies must follow the value).
    if ($K -cin @('direct', 'alias', 'field', 'option', 'closure')) { $rewrites.Add(@('generic', $Row)) }
    # 6. Split the function at the access into a helper with the same parameters (not for a Count-only method:
    #    the helper's summary may then cover all of b, which changes the contract).
    if ($B -ceq 'same' -and $W -cne 'bump' -and $null -ne $Accesses[$W][3]) { $rewrites.Add(@('helper', @($C, $K, $W, $X, $U, 'helper'))) }
    # 7. Move the helper into a library (the source-free twin).
    if ($B -ceq 'helper') { $rewrites.Add(@('library', @($C, $K, $W, $X, $U, 'library'))) }
    # 8. Parenthesize the operand of the read through the carrier.
    $rewrites.Add(@('parenthesize', $Row))
    return $rewrites
}

# ---- Families outside the model (the manifest's notCovered list; BORROW-CORE-001 T2.14) ----

# Each family is a program shape the verdict model does not state. Its cases carry
# `expect-verdict: unmodeled accept 42`: the oracle demands no internal error, a located
# diagnostic for every rejection and, for every acceptance, an oracle-clean native run that
# exits 42. The shapes are arranged so an unsound acceptance changes the exit: the access
# writes 7 where the carrier reads 42, or grows the container the carrier views.
# W: write (the carrier's source), read (the source), other (an unrelated array); U: the read
# through the carrier after or before the access; X: the access's context.
$Families = [ordered]@{
    getmutchecked = 'C: GetMutChecked item'
    iternext = 'C: MutableSpan iterator item'
    getdisjointmut = 'C: GetDisjointMut items'
    boxget = 'C: Box.Get of a view'
    letmut = 'other: a let holder of a MutableSpan (the OD2b downgrade)'
    tuple = 'K: tuple carrier'
    catchjoin = 'K: catch-join carrier'
    twocarriers = 'K: several simultaneous carriers'
    growth = 'W: container growth beyond the bounded scratch List.Add form'
    defer = 'X: defer use'
    genericbody = 'X: generic body'
    isguard = 'X: is-guarded branch'
    afterawait = 'X: after await'
    # FUZZ L1-L3 program shapes (BORROW-CLOSEOUT-002 C10; the qualification's named gaps and the
    # CO-R16 two-allocator element-provenance class): W picks the allocators (write: an element in
    # temp that the program keeps past its scratch region, unsafe; read: the container in temp and
    # the element in storage; other: both in storage), U the route (after: the element exchanged OUT
    # of the container through a token's Replace, the FN2 prior payload; before: an element
    # exchanged IN to a container that outlives the region), X the exchange's context.
    elemprov = 'L1/CO-R16: element provenance across two allocators through Replace'
    # CRS1 (L3): a view returned from a Change parameter, so its backing is the caller's source.
    changesource = 'L3: a view backed by a Change-source parameter'
    # FR1/Reclaimed (L2): a view of a Take owner that a fallible callee consumes (W write: the call
    # fails and reclaims the owner; read: it returns; other: an unrelated owner is taken).
    reclaimtake = 'L2: a view across a fallible Take call that may reclaim its owner'
    # CO-R16(b) seeds (C1's u-oa-* / v-oa-* probes): elemprov with an OwnedArray container whose
    # initializer callback allocates the elements (W picks the callback's and the array's allocators).
    elemprovarray = 'L1/CO-R16: element provenance through an OwnedArray initializer and Replace'
}
$FamilyAccesses = @('write', 'read', 'other')
$FamilyUses = @('after', 'before')
$FamilyContexts = @('plain', 'if', 'loop', 'while')

$FamilySupport = @'
struct P { X: u8; }
func FirstX(s: Span[P]): u8 { return match s.GetChecked(0) { .None => 9, .Some(p) => p.X, }; }
func FirstXM(s: MutableSpan[P]): u8 { return match s.GetChecked(0) { .None => 9, .Some(p) => p.X, }; }
func PickS(s: Span[P]): Span[P] fails i32 { return s; }
func ViewX(item: MutView[P]): u8 { return item.X; }
'@

function Get-FamilyAccess([string] $W, [string] $Source) {
    switch ($W) {
        'write' { return "$Source[0] = P { X: 7 };" }
        'read' { return "extra = extra + i32.From($Source[0].X) - 42;" }
        'other' { return 'c[0] = P { X: 7 };' }
    }
}

function Get-FamilyContext([string] $X, [string] $Statement) {
    switch ($X) {
        'plain' { return @($Statement) }
        'if' { return @("if flag { $Statement }") }
        'loop' { return @("loop { $Statement break; }") }
        'while' { return @('var wi: usize = 0;', "while wi < 1 { $Statement wi = wi + 1; }") }
    }
}

# The body of one family case: setup, the access (in its context) and the use, ordered by U.
function New-FamilyProgram([string] $Family, [string] $W, [string] $U, [string] $X) {
    $setup = @(); $use = @(); $access = Get-FamilyAccess $W 'a'; $deps = 'Std.Kernel'; $imports = @(); $allocator = $false
    switch ($Family) {
        'getmutchecked' { $setup = @('var v = a.AsMutableSpan();', 'let slot = match v.GetMutChecked(0) { .Some(item) => item, .None => trap, };'); $use = @('let item: u8 = slot.X;') }
        'iternext' { $setup = @('var v = a.AsMutableSpan();', 'var it = v.Mut();', 'let first = match it.Next() { .Some(item) => item, .None => trap, };'); $use = @('let item: u8 = first.X;') }
        'getdisjointmut' { $setup = @('var v = a.AsMutableSpan();', 'let idx: [usize; 2] = [0, 1];', 'let views = v.GetDisjointMut(idx) catch { _ => trap, };'); $use = @('let item: u8 = ViewX(views[0]);') }
        'boxget' { $deps = 'Std.Kernel, Std.Memory'; $allocator = $true; $setup = @('let box = Box[Span[P]].Create(a.AsSpan()) catch { _ => trap, };'); $use = @('let item: u8 = FirstX(box.Get());') }
        'letmut' { $setup = @('let h = a.AsMutableSpan();'); $use = @('let item: u8 = FirstXM(h);') }
        'tuple' { $setup = @('let (t, n) = (a.AsSpan(), 1);', 'extra = extra + n - 1;'); $use = @('let item: u8 = FirstX(t);') }
        'catchjoin' { $setup = @('let t = PickS(a.AsSpan()) catch { _ => c.AsSpan(), };'); $use = @('let item: u8 = FirstX(t);') }
        'twocarriers' { $setup = @('let v1 = a.AsSpan();', 'let v2 = v1;'); $use = @('extra = extra + i32.From(FirstX(v1)) - 42;', 'let item: u8 = FirstX(v2);') }
        'growth' {
            $allocator = $true
            $imports = @('import Std.Kernel.{Rejected};')
            $setup = @('var list = List[P].Create(2) catch { _ => trap, };', 'list.AddReserved(P { X: 42 });', 'let v = list.AsSpan();')
            $use = @('let item: u8 = FirstX(v);')
            $access = switch ($W) { 'write' { 'list.Add(P { X: 7 }) catch { _ => trap, };' } 'read' { 'extra = extra + i32.From(FirstX(list.AsSpan())) - 42;' } 'other' { 'c[0] = P { X: 7 };' } }
        }
    }
    $header = @("// deps: $deps", '// expect-verdict: unmodeled accept 42', "// matrix: F=$Family W=$W U=$U X=$X", "// Family ($($Families[$Family])) outside the verdict model.")
    switch ($Family) {
        { $_ -in @('elemprov', 'elemprovarray') } {
            # Every value read is 1, so an accepted program exits 42 unless it reads a dead region.
            $element = if ($W -ceq 'write') { 'temp' } else { 'storage' }
            $container = if ($W -ceq 'read') { 'temp' } else { 'storage' }
            # elemprovarray: the container is an OwnedArray whose initializer allocates each element.
            $array = $Family -ceq 'elemprovarray'
            if ($U -ceq 'after') {
                $exchange = @(Get-FamilyContext $X 'keep.AddReserved(take a.Replace(take e));')
                $filled = if ($array) { @("var xs = OwnedArray[Box[i32]].Create(1, |i| Box[i32].Create(1, in: $element) catch { _ => trap, }, in: $container) catch { _ => trap, };") } else { @("var xs = List[Box[i32]].Create(1, in: $container) catch { _ => trap, };", "xs.AddReserved(Box[i32].Create(1, in: $element) catch { _ => trap, });") }
                $region = $filled + @('let e = Box[i32].Create(1, in: storage) catch { _ => trap, };', 'var h = xs.AsMutableSpan();', 'let a = match h.GetMutChecked(0) { .Some(x) => x, .None => trap, };') + $exchange
                $outer = @('var keep = List[Box[i32]].Create(1, in: storage) catch { _ => trap, };')
            }
            else {
                $exchange = @(Get-FamilyContext $X 'let _ = a.Replace(take e);')
                $region = @("let e = Box[i32].Create(1, in: $element) catch { _ => trap, };", 'var h = keep.AsMutableSpan();', 'let a = match h.GetMutChecked(0) { .Some(x) => x, .None => trap, };') + $exchange
                $outer = if ($array) { @('var keep = OwnedArray[Box[i32]].Create(1, |i| Box[i32].Create(1, in: storage) catch { _ => trap, }, in: storage) catch { _ => trap, };') } else { @('var keep = List[Box[i32]].Create(1, in: storage) catch { _ => trap, };', 'keep.AddReserved(Box[i32].Create(1, in: storage) catch { _ => trap, });') }
            }
            $body = @('export func Main(in storage: Allocator): i32', '{', '    let flag = true;') + @($outer | ForEach-Object { "    $_" }) + @('    scratch 256 as temp', '    {') + @($region | ForEach-Object { "        $_" }) + @('    }', '    let s = keep.AsSpan();', '    return s[0].Get() + 41;', '}')
            return [pscustomobject]@{ skip = $null; lib = $null; main = ((@($header) + @('module Main;') + $body) -join "`n") + "`n" }
        }
        'changesource' {
            $access = Get-FamilyAccess $W 'a'
            $context = @(Get-FamilyContext $X $access)
            $use = @('let item: u8 = FirstX(v);')
            $inner = @('var a: [P; 4] = [P { X: 42 }; 4];', 'var c: [P; 4] = [P { X: 5 }; 4];', 'let flag = true;', 'var extra: i32 = 0;', 'let v = Front(change a);') + $(if ($U -ceq 'after') { $context + $use } else { $use + $context }) + @('return i32.From(item) + extra;')
            $body = @('func Front(change a: [P; 4]): Span[P] { return a.AsSpan(); }', 'export func Main(): i32', '{') + @($inner | ForEach-Object { "    $_" }) + @('}')
            return [pscustomobject]@{ skip = $null; lib = $null; main = ((@($header) + @('module Main;', $FamilySupport) + $body) -join "`n") + "`n" }
        }
        'reclaimtake' {
            $value = if ($W -ceq 'write') { 1 } else { 0 }
            $owner = if ($W -ceq 'other') { 'other' } else { 'list' }
            $call = @(Get-FamilyContext $X "extra = extra + (Save($value, take $owner) catch { _ => 0, });")
            $use = @('let item: u8 = FirstX(v);')
            $inner = @('let flag = true;', 'var extra: i32 = 0;', 'var list = List[P].Create(2, in: storage) catch { _ => trap, };', 'list.AddReserved(P { X: 42 });', 'var other = List[P].Create(2, in: storage) catch { _ => trap, };', 'other.AddReserved(P { X: 5 });', 'let v = list.AsSpan();') + $(if ($U -ceq 'after') { $call + $use } else { $use + $call }) + @('return i32.From(item) + extra;')
            $body = @('enum A { X }', 'func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; }', 'func Save(v: i32, take l: List[P]): i32 fails A { _ = l; return try FA(v); }', 'export func Main(in storage: Allocator): i32', '{') + @($inner | ForEach-Object { "    $_" }) + @('}')
            return [pscustomobject]@{ skip = $null; lib = $null; main = ((@($header) + @('module Main;', $FamilySupport) + $body) -join "`n") + "`n" }
        }
    }
    $lines = @('var a: [P; 4] = [P { X: 42 }; 4];', 'var c: [P; 4] = [P { X: 5 }; 4];', 'let flag = true;', 'var extra: i32 = 0;')
    $context = @(Get-FamilyContext $X $access)
    switch ($Family) {
        'defer' {
            # The deferred access runs at exit, after the last use, whatever U says.
            $body = @('func Run(change a: [P; 4], change c: [P; 4]): i32', '{', "    defer { $(if ($W -ceq 'read') { 'c[1] = P { X: a[0].X };' } else { $access }) }", '    let v = a.AsSpan();', '    let item: u8 = FirstX(v);', '    return i32.From(item);', '}')
            $main = @('export func Main(): i32', '{', '    var a: [P; 4] = [P { X: 42 }; 4];', '    var c: [P; 4] = [P { X: 5 }; 4];', '    return Run(change a, change c);', '}')
            return [pscustomobject]@{ skip = $null; lib = $null; main = ((@($header) + @('module Main;', $FamilySupport) + $body + $main) -join "`n") + "`n" }
        }
        'genericbody' {
            $generic = switch ($W) { 'write' { 'arr[0] = x;' } 'read' { 'let _ = arr[0];' } 'other' { 'other[0] = x;' } }
            $generic = @(Get-FamilyContext $X $generic)
            $read = 'let item = match v.GetChecked(0) { .None => x, .Some(e) => e, };'
            $inner = @('let flag = true;', 'let v = arr.AsSpan();') + $(if ($U -ceq 'after') { $generic + @($read) } else { @($read) + $generic }) + @('return item;')
            $body = @('func G[T](change arr: [T; 4], x: T, change other: [T; 4]): T requires T: Copy', '{') + @($inner | ForEach-Object { "    $_" }) + @('}')
            $main = @('export func Main(): i32', '{', '    var a: [P; 4] = [P { X: 42 }; 4];', '    var c: [P; 4] = [P { X: 5 }; 4];', '    return i32.From(G(change a, P { X: 7 }, change c).X);', '}')
            return [pscustomobject]@{ skip = $null; lib = $null; main = ((@($header) + @('module Main;', $FamilySupport) + $body + $main) -join "`n") + "`n" }
        }
        'isguard' {
            $inner = $(if ($U -ceq 'after') { $context + @('let item: u8 = FirstX(s);') } else { @('let item: u8 = FirstX(s);') + $context }) + @('return i32.From(item) + extra;')
            $lines += @('let o: Option[Span[P]] = .Some(a.AsSpan());', 'if o is .Some(s)', '{') + @($inner | ForEach-Object { "    $_" }) + @('}', 'return 1;')
            $imports = @('import Std.Kernel.{Option};')
        }
        'afterawait' {
            $deps = 'Std.Kernel, Std.Runtime'
            $header[0] = "// deps: $deps"
            $inner = @('var a: [P; 4] = [P { X: 42 }; 4];', 'var c: [P; 4] = [P { X: 5 }; 4];', 'let flag = true;', 'var extra: i32 = 0;', 'await runtime.Yield();', 'let v = a.AsSpan();')
            $inner += $(if ($U -ceq 'after') { $context + @('let item: u8 = FirstX(v);') } else { @('let item: u8 = FirstX(v);') + $context }) + @('return i32.From(item) + extra;')
            $body = @('import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost};', 'func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; }', 'func Serve[C](runtime: Runtime[C]): i32', '{') + @($inner | ForEach-Object { "    $_" }) + @('}')
            $main = @('export func Main(in storage: Allocator): i32', '{', '    let config = Config();', '    return RuntimeHost.Run(config, |runtime| await Serve(runtime), in: storage) catch { _ => 0, };', '}')
            return [pscustomobject]@{ skip = $null; lib = $null; main = ((@($header) + @('module Main;') + $body + @($FamilySupport) + $main) -join "`n") + "`n" }
        }
        default {
            $lines += $setup
            $lines += $(if ($U -ceq 'after') { $context + $use } else { $use + $context })
            $lines += 'return i32.From(item) + extra;'
        }
    }
    $signature = if ($allocator) { 'export func Main(in storage: Allocator): i32' } else { 'export func Main(): i32' }
    $text = @($header) + @('module Main;') + $imports + @($FamilySupport, $signature, '{') + @($lines | ForEach-Object { "    $_" }) + @('}')
    return [pscustomobject]@{ skip = $null; lib = $null; main = (($text -join "`n") + "`n") }
}

# n distinct family cases drawn uniformly over family x W x U x X, in draw order.
function Get-FamilyCases([int] $Count, [Random] $Random) {
    $names = @($Families.Keys)
    $drawn = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $cases = [Collections.Generic.List[object]]::new()
    $total = $names.Count * $FamilyAccesses.Count * $FamilyUses.Count * $FamilyContexts.Count
    for ($attempt = 0; $cases.Count -lt [Math]::Min($Count, $total) -and $attempt -lt 100 * $Count; $attempt++) {
        $row = @($names[$Random.Next($names.Count)], $FamilyAccesses[$Random.Next($FamilyAccesses.Count)], $FamilyUses[$Random.Next($FamilyUses.Count)], $FamilyContexts[$Random.Next($FamilyContexts.Count)])
        if ($drawn.Add(($row -join ' '))) { $cases.Add([string[]] $row) }
    }
    return , $cases
}

# ---- Selections ----

function Test-Row([string[]] $Row) { return $null -eq (New-MatrixProgram $Row $null $null).skip }

function Get-PairKey([int] $I, [string] $A, [int] $J, [string] $V) { return "$I=$A|$J=$V" }

# A greedy all-pairs covering array over the dimensions, rows that $Admissible
# admits only. A pair that no admitted row covers is returned as skipped.
function Get-Pairwise($Dims, [Random] $Random, [scriptblock] $Admissible) {
    $names = @($Dims.Keys)
    $uncovered = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    for ($i = 0; $i -lt $names.Count; $i++) {
        for ($j = $i + 1; $j -lt $names.Count; $j++) {
            foreach ($a in $Dims[$names[$i]]) { foreach ($v in $Dims[$names[$j]]) { [void] $uncovered.Add((Get-PairKey $i $a $j $v)) } }
        }
    }
    $pick = { param([string] $Name) $values = $Dims[$Name]; $values[$Random.Next($values.Count)] }
    $score = {
        param([string[]] $Row)
        $count = 0
        for ($i = 0; $i -lt $Row.Count; $i++) { for ($j = $i + 1; $j -lt $Row.Count; $j++) { if ($uncovered.Contains((Get-PairKey $i $Row[$i] $j $Row[$j]))) { $count++ } } }
        $count
    }
    $rows = [Collections.Generic.List[object]]::new()
    $skipped = [Collections.Generic.List[string]]::new()
    while ($uncovered.Count) {
        $best = $null
        $bestScore = 0
        for ($attempt = 0; $attempt -lt 60; $attempt++) {
            $row = [string[]] @($names | ForEach-Object { & $pick $_ })
            $value = & $score $row
            if ($value -gt $bestScore -and (& $Admissible $row)) { $best = $row; $bestScore = $value }
        }
        if (-not $best) {
            # Cover the first uncovered pair on purpose, filling the other dimensions at random.
            $first = $uncovered.Min
            $parts = $first -split '\|'
            $i, $a = $parts[0] -split '=', 2
            $j, $v = $parts[1] -split '=', 2
            for ($attempt = 0; $attempt -lt 400 -and -not $best; $attempt++) {
                $row = [string[]] @($names | ForEach-Object { & $pick $_ })
                $row[[int] $i] = $a
                $row[[int] $j] = $v
                if (& $Admissible $row) { $best = $row }
            }
            if (-not $best) {
                $probe = [string[]] @($names | ForEach-Object { $Dims[$_][0] })
                $probe[[int] $i] = $a
                $probe[[int] $j] = $v
                $skipped.Add("$($names[[int] $i])=$a with $($names[[int] $j])=$v`: no admissible program covers the pair ($((New-MatrixProgram $probe $null $null).skip))")
                [void] $uncovered.Remove($first)
                continue
            }
        }
        $rows.Add($best)
        for ($i = 0; $i -lt $best.Count; $i++) { for ($j = $i + 1; $j -lt $best.Count; $j++) { [void] $uncovered.Remove((Get-PairKey $i $best[$i] $j $best[$j])) } }
    }
    return [pscustomobject]@{ rows = $rows; skipped = $skipped }
}

function Get-Product($Dims) {
    $rows = [Collections.Generic.List[object]]::new()
    $rows.Add([string[]] @())
    foreach ($name in $Dims.Keys) {
        $next = [Collections.Generic.List[object]]::new()
        foreach ($row in $rows) { foreach ($value in $Dims[$name]) { $next.Add([string[]] (@($row) + @($value))) } }
        $rows = $next
    }
    # The comma keeps a one-row product a list of rows (a fully fixed slice: selection).
    return , $rows
}

function Get-SelectionRows([string] $Name, [Random] $Random) {
    $skipped = [Collections.Generic.List[string]]::new()
    switch -Regex -CaseSensitive ($Name) {
        '\Aevidence\z' {
            # Finite behavioral selection fixed before execution. It crosses each
            # new form with authority, overlapping/unrelated access and last use.
            $rows = [Collections.Generic.List[object]]::new()
            foreach ($k in @('fieldstore', 'elemstore', 'isbind', 'ownertake')) {
                foreach ($c in @('span', 'mspan')) { foreach ($w in @('write', 'read', 'other')) { foreach ($u in @('before', 'after')) {
                    $row = [string[]] @($c, $k, $w, 'plain', $u, 'same')
                    if (Test-Row $row) { $rows.Add($row) } else { $skipped.Add("$($row -join ' '): $((New-MatrixProgram $row $null $null).skip)") }
                } } }
            }
            foreach ($u in @('before', 'after')) {
                foreach ($w in @('write', 'read', 'other')) { $rows.Add([string[]] @('scratch', 'direct', $w, 'plain', $u, 'same')) }
                foreach ($c in @('span', 'mspan')) {
                    $rows.Add([string[]] @($c, 'direct', 'midarg', 'plain', $u, 'same'))
                    foreach ($w in @('write', 'other')) { $rows.Add([string[]] @($c, 'direct', $w, 'plain', $u, 'scopehelper')) }
                }
            }
            return [pscustomobject]@{ rows = $rows; skipped = $skipped }
        }
        '\Apairs\z' { return Get-Pairwise $Dimensions $Random { param($Row) Test-Row $Row } }
        '\Atriples\z' {
            # The full C x K x W product; X, U and B cycle through a pairwise covering array of their own. A tail
            # is not a program, so the cover admits every tail; each placed row is tested whole below.
            $cover = (Get-Pairwise ([ordered]@{ X = $Dimensions.X; U = $Dimensions.U; B = $Dimensions.B }) $Random { param($Row) $true }).rows
            $rows = [Collections.Generic.List[object]]::new()
            $index = 0
            foreach ($c in $Dimensions.C) {
                foreach ($k in $Dimensions.K) {
                    foreach ($w in $Dimensions.W) {
                        $placed = $false
                        for ($try = 0; $try -lt $cover.Count -and -not $placed; $try++) {
                            $tail = $cover[($index + $try) % $cover.Count]
                            $row = [string[]] @($c, $k, $w, $tail[0], $tail[1], $tail[2])
                            if (Test-Row $row) { $rows.Add($row); $placed = $true }
                        }
                        if (-not $placed) {
                            $reason = (New-MatrixProgram ([string[]] @($c, $k, $w, 'plain', 'after', 'same')) $null $null).skip
                            $skipped.Add("C=$c K=$k W=$w`: $(if ($reason) { $reason } else { 'no X U B row of the cover admits it' })")
                        }
                        $index++
                    }
                }
            }
            return [pscustomobject]@{ rows = $rows; skipped = $skipped }
        }
        '\Afull\z' { return [pscustomobject]@{ rows = (Get-Product $Dimensions); skipped = $skipped } }
        # Family cases only (written by the caller); fuzz:<n> draws half model rows, half families.
        '\Afamilies:(?<size>[1-9][0-9]{0,3})\z' { return [pscustomobject]@{ rows = [Collections.Generic.List[object]]::new(); skipped = $skipped } }
        '\Afuzz:(?<size>[1-9][0-9]{0,3})\z' { return Get-SelectionRows "sample:$([int][Math]::Ceiling([int] $Matches.size / 2))" $Random }
        '\Asample:(?<size>[1-9][0-9]{0,3})\z' {
            # n distinct admissible rows drawn uniformly from the full product, in draw order. The product holds
            # far more admissible rows than any n allowed here, so the attempt bound only guards a broken model.
            $count = [int] $Matches.size
            $names = @($Dimensions.Keys)
            $rows = [Collections.Generic.List[object]]::new()
            $drawn = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            for ($attempt = 0; $rows.Count -lt $count -and $attempt -lt 100 * $count; $attempt++) {
                $row = [string[]] @(foreach ($name in $names) { $values = $Dimensions[$name]; $values[$Random.Next($values.Count)] })
                if ($drawn.Add(($row -join ' ')) -and (Test-Row $row)) { $rows.Add($row) }
            }
            if ($rows.Count -ne $count) { throw "sample:$count found only $($rows.Count) admissible rows" }
            return [pscustomobject]@{ rows = $rows; skipped = $skipped }
        }
        '\Aslice:' {
            $fixed = [ordered]@{}
            foreach ($dimension in $Dimensions.Keys) { $fixed[$dimension] = $Dimensions[$dimension] }
            foreach ($term in @($Name.Substring(6) -split ',')) {
                if ($term -cnotmatch '\A(?<dim>[CKWXUB])=(?<value>[a-z]+)\z' -or $Dimensions[$Matches.dim] -cnotcontains $Matches.value) { throw "invalid slice term '$term'; write <dim>=<value> with dim one of C K W X U B and a value of that dimension" }
                $fixed[$Matches.dim] = @($Matches.value)
            }
            return [pscustomobject]@{ rows = (Get-Product $fixed); skipped = $skipped }
        }
    }
    throw "unknown selection '$Name'; use evidence, pairs, triples, full, sample:<n> (n from 1 to 9999), families:<n>, fuzz:<n> or slice:<dim>=<value>[,<dim>=<value>...]"
}

# ---- Output ----

function Get-CaseName([string[]] $Row) { return 'm-' + ($Row -join '-') }

function Write-Case([string] $Directory, [string] $Name, $Program) {
    if ($Program.lib) {
        $caseDirectory = Join-Path $Directory $Name
        New-Item -ItemType Directory -Force -Path $caseDirectory | Out-Null
        [IO.File]::WriteAllText((Join-Path $caseDirectory 'main.buk'), $Program.main, $utf8)
        [IO.File]::WriteAllText((Join-Path $caseDirectory 'lib.buk'), $Program.lib, $utf8)
        return $Name
    }
    [IO.File]::WriteAllText((Join-Path $Directory "$Name.buk"), $Program.main, $utf8)
    return "$Name.buk"
}

$withTwins = [bool] $Twins
$random = [Random]::new($Seed)
$selected = Get-SelectionRows $Selection $random
$directory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $directory) { Remove-Item -LiteralPath $directory -Recurse -Force }
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$cases = [Collections.Generic.List[object]]::new()
$familyCount = if ($Selection -cmatch '\Afamilies:(?<n>[0-9]+)\z') { [int] $Matches.n } elseif ($Selection -cmatch '\Afuzz:(?<n>[0-9]+)\z') { [int][Math]::Floor([int] $Matches.n / 2) } else { 0 }
if ($familyCount) {
    $familyRows = Get-FamilyCases $familyCount $random
    foreach ($row in $familyRows) {
        $file = Write-Case $directory ('f-' + ($row -join '-')) (New-FamilyProgram $row[0] $row[1] $row[2] $row[3])
        $cases.Add([ordered]@{ case = $file; coordinates = 'F=' + ($row -join ' '); expected = 'unmodeled accept 42'; twin = $null })
    }
}
$skips = [Collections.Generic.SortedDictionary[string, int]]::new([StringComparer]::Ordinal)
foreach ($reason in $selected.skipped) { $skips[$reason] = 1 }
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($row in $selected.rows) {
    $name = Get-CaseName $row
    if (-not $seen.Add($name)) { continue }
    $program = New-MatrixProgram $row $null $null
    if ($program.skip) { $skips[$program.skip] = 1 + $(if ($skips.ContainsKey($program.skip)) { $skips[$program.skip] } else { 0 }); continue }
    $file = Write-Case $directory $name $program
    $cases.Add([ordered]@{ case = $file; coordinates = $row -join ' '; expected = (Get-Expectation $row[0] $row[2] $row[3] $row[4] $row[5]); twin = $null })
    if (-not $withTwins) { continue }
    foreach ($rewrite in Get-Rewrites $row) {
        $twinName = "$name~$($rewrite[0])"
        $twinRow = [string[]] $rewrite[1]
        $twinProgram = New-MatrixProgram $twinRow $rewrite[0] $file
        if ($twinProgram.skip) { $key = "twin $($rewrite[0]): $($twinProgram.skip)"; $skips[$key] = 1 + $(if ($skips.ContainsKey($key)) { $skips[$key] } else { 0 }); continue }
        $twinFile = Write-Case $directory $twinName $twinProgram
        $cases.Add([ordered]@{ case = $twinFile; coordinates = $twinRow -join ' '; expected = (Get-Expectation $twinRow[0] $twinRow[2] $twinRow[3] $twinRow[4] $twinRow[5]); twin = "$file $($rewrite[0])" })
    }
}
$revision = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = [ordered]@{
    schemaVersion = 'buk.borrow-matrix.v1'
    generatorRevision = $revision
    selection = $Selection
    seed = $Seed
    twins = [bool] $withTwins
    dimensions = $Dimensions
    families = $Families
    notCovered = @(
        'C: GetDisjointMut items, MutableSpan iterator items, GetMutChecked, Box.Get/GetMut, generic interface dispatch and awaited borrowing calls (their views are not u8 spans; the audit store holds hand-written probes of each)'
        'K: tuple and catch-join carriers, several simultaneous carriers, an overwrite with another alias surviving; fixed-array element store and is-binding are shared-only in this model; parent and child reborrows use fixed controls'
        'extensions: plain context and block/parenthesized twins only; scratch is a shared List view inside its region; scopehelper writes synchronously and spawns noncapturing work (child borrowing a helper input is SEM351 under BA8)'
        'stores: field/element stores use parameter-mediated helpers; direct stores of newly created local views hit SEM351 and are retained as an excluded compiler finding'
        'W: container growth beyond the bounded scratch List.Add form, scope end of the source, return and fail escapes, interface change calls'
        'X: defer and cleanup uses, generic bodies, after await, is-guarded branches (their expected verdicts need rules the model does not state: BR-37 has no test and async needs a runtime)'
        'other: failure during argument evaluation, generic bounds, the OD2b downgrade, empty versus unavailable summaries, numeric boundaries (empty and adjacent ranges, zero-length arrays, checked affine overflow)'
    )
    counts = [ordered]@{ cases = $cases.Count; twins = @($cases | Where-Object { $_.twin }).Count; skipped = [int] ($skips.Values | Measure-Object -Sum).Sum }
    skipped = @($skips.GetEnumerator() | ForEach-Object { [ordered]@{ reason = $_.Key; count = $_.Value } })
    cases = $cases
}
[IO.File]::WriteAllText((Join-Path $directory 'matrix.json'), ($manifest | ConvertTo-Json -Depth 8).Replace("`r`n", "`n") + "`n", $utf8)
Write-Host "generate-borrow-matrix: $($cases.Count) case(s) ($($manifest.counts.twins) twin(s)), $($manifest.counts.skipped) skipped, selection $Selection, seed $Seed -> $directory"
