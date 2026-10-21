# Buk Syntax

This document is the explanatory source-surface guide. Semantic meaning belongs
to the linked topic documents; [grammar.md](grammar.md) is the sole normative
production owner.

Buk files use .buk. Blocks use braces and statements end with semicolons.
General block-tail returns do not exist; a narrow expression body is allowed.

`if` selects values when both branches are present, and controls statements
otherwise. Value `if` branches and value-position match/catch arm blocks may
end with one unterminated tail expression. Statement arm blocks contain only
statements; `{}` yields Unit. `_ = expression;` discards only values proven
free of MustDrop obligations. See [control and patterns](control-patterns.md#conditional-expressions-and-value-blocks).

    func Main(): i32
    {
        let answer = 42;
        return answer;
    }

    func Double(value: i32): i32 = value * 2;

`$"...{expression}..."` is a typed formatting expression, not an owned String.
Its normative segment, escaped-brace, width, precision, and specifier grammar
is in [grammar.md](grammar.md); braces contain ordinary expressions and static
specifiers, never runtime format parsing.
Static interpolation is implemented through ordinary typed formatting products
and shared captures. Sink spelling, supported presentations, evaluation order
and backing rules are owned by [formatting](../std/formatting.md).

The current compiler uses `func`, name-first parameters, an optional `: ReturnType`, an
optional fails clause, an optional execution clause, and one optional trailing
fact list. Unit success omits the return annotation. A body may omit execution
and infer its exact public contract, or deliberately publish `suspends` as a
Selectable ceiling different from its inferred implementation. Body-bearing
`suspends always` and redundant `suspends` are rejected. Bodyless declarations
and first-class callable types spell exact execution contracts explicitly.

Declaration order is `attributes visibility modifiers func name generics
parameters return fails execution facts requires body`. Compile-time-only
behavior is inferred for ordinary functions under the [Meta contract](metaprogramming.md).
Ordinary higher-order parameters are declaration-shaped and scoped,
nonescaping by default:

    func Visit(func visitor(node: Node)) {}
    func Update(func change visitor(change node: Node)) {}
    func Consume(func take visitor(take node: Node)) {}

Use a grouped first-class callable type only when outer parameter disposition
and invocation kind intentionally differ, such as
`take handler: (func(Event): Result)`. Callable values and grouped callable types
use `func`, `func change`, or `func take`. A one-shot callable that may own
cleanup obligations carries the `must_drop` permission after the scope prefix:
`func Run(must_drop func take job(): i32)` or
`take job: scoped must_drop func take(): i32`
([callables](callables.md#the-obligation-permission-must_drop)).

## Bindings and passing

    let name: StringView = "Buk";
    var index: usize = 0;
    const HeaderSize: usize = 16;

Let is immutable. Var may be reassigned without changing type. Same-block let
rebinding creates a new binding when no live loan or obligation is obscured.
Mut is never binding syntax.

    func Observe(value: T) {}
    func Update(change value: T) {}
    func Consume(take value: T) {}

    Update(change value);
    Consume(take value);

Receivers are self, change self, and take self.

## Declarations

    @derive(Eq, Hash)
    export struct Point
    {
        X: i32;
        Y: i32;

        export func Offset(
            change self,
            dx: i32,
            dy: i32,
        )
        {
            self.X += dx;
            self.Y += dy;
        }
    }

    let point = Point { X: 40, Y: 2 };
    let changed = take point with { X: 41 };

Fields and sum cases carry no visibility modifier: they inherit the containing
declaration. A public ordinary product/sum therefore exposes construction and
destructuring; use `opaque` for a hidden representation.
The accepted later [sealed aggregate amendment](modules-packages.md#restricted-construction-aggregates)
exposes Look shape while reserving construction and field authority to the
module. It also permits hidden inline fields under opaque. Those forms and
[named static opaque representations](generics-interfaces.md#named-opaque-static-representations)
follow their roadmap gates; they are not extra syntax work inside S12.
Inherent functions live only inside their owning type declaration. Member
functions independently use default, `internal`, or `export` visibility. A
package cannot reopen a type or add apparent inherent methods to a foreign type;
nominal interface relationships use `conform Type to Interface`.

Enum, flags enum, union, opaque, capability, interface, struct, and view struct
have distinct meanings. Expected type permits .Case shorthand.
The [finite scalar/flags amendment](types.md#finite-scalar-enums) adds intrinsic
nominal Eq/Hash, explicit enum representation and bounded const case tables at
the numeric lane, with strict raw ingress and declared bits. Designed examples
below do not establish current parser or target support.

```rust
export enum Color { Red, Green, Blue }
export open union Message { Text(String), Quit }
export flags enum Access: u32 { Read = 1, Write = 2 }
export opaque UserId: u64;
export capability FileSystem;
```

Closures use vertical-bar parameters and an optional explicit capture list:

    [threshold] |value| value > threshold

Canonical callable syntax is defined by [callables](callables.md). Loop grammar
is `for pattern in expression block` or `await for pattern in expression block`
as defined by [iteration](iteration.md).

Attributes use `@name(...)`. Structural attributes are compiler-known;
`@derive(...)` selects an interface's default or an explicitly named ordinary
generator; `@transform(...)` attaches an ordinary body generator. Typed
user metadata resolves to a declared `@attribute` compile-time value. Attributes
may precede fields and variants as well as declarations and functions.
Exceptional explicit contracts use one trailing fact list:

    func Write(change self, bytes: Span[u8]) fails WriteError
        [uses(Io), noalloc];

The structural attribute vocabulary is `attribute`, `derive`, `transform`, `repr`, `cleanup`,
`must_drop`, `move_only`, `no_send`, `no_suspend`, `generative`, `link`,
`extern_name`, `callconv`, and `export`.
`@generative(C)` is valid only on a generic function: callers cannot supply C,
each dynamic invocation creates a fresh scoped nominal identity, and C may
occur only inside its nonescaping callback boundary.
Ordinary extern declarations intrinsically carry C ABI, Ffi, and no-unwind;
redundant ABI/no-unwind restatements are rejected. Their allocation/cost fact is
unknown unless an audited declaration or treaty supplies evidence such as
`noalloc`.
The fact vocabulary is `uses`, `pure`, `noalloc`, `alloc`, `backing`, `prov`,
`Send`, `Share`, `Sync`, `ThreadLocal`, `NoSuspend`, `NoSend`, `Blocking`,
`WallClockRead`, `MonotonicClockRead`, `no_panic`, and `no_trap`.
`suspends` and `suspends always` are
execution clauses, not fact-list entries.

Callable types may add `nonblocking`, `no_panic`, and `no_trap` ceilings. They participate
in callable satisfaction/projection; omission does not assert either property.

Imports are explicit and may be grouped:

    import Std.{Args, Path, Result, String};

`import` occurs at module scope. Resource `use name = expression;` occurs only
inside a body; `use name: Type = expression;` gives the initializer its expected
type as `let` does, which a `must_drop` closure local needs.

Pattern precedence is primary, then optional `name @ pattern`, then
left-associative `|`. `take` applies only to binding leaves or payload bindings;
whole-subject transfer is `match take value`. Or-pattern alternatives bind
identical names, modes, and compatible types. `name @ pattern` binds the whole
matched value with subject-derived authority and never implies Take.
Match-arm conditions follow a pattern with `if expression`; matching is source
ordered and closed sums are checked for exhaustiveness. Buk has no standalone
guard statement.

Generic parameters and nominal type/constructor applications use square
brackets: `List[User]`, `Result[_,IoError]`, and `F[_]`. There is no alternate
generic delimiter. Native fixed arrays are the dedicated structural type
`[T; N]`, for example `[u8; 64]`; there is no `Array[T,N]` compatibility type.
Every expression postfix bracket is one neutral lossless syntax node; binding
classifies it as generic application or indexing from the resolved base
category. Ambiguous categories diagnose. A leading bracket in a type context is
the native-array production. `<` and `>` are only comparison operators.

Native array literals use the same deliberate `[]` family:

```rust
let magic: [u8; 4] = [0x42, 0x55, 0x4B, 0x21];
let zeroes: [u8; 64] = [0; 64];
let inferred = [1, 2, 3];
```

`[value; N]` is the Copy-only repeat form; `[]` requires an expected `[T; 0]`.
Array patterns are not part of the core grammar. Exact typing, inline storage,
checked indexing, views, resource obligations, and the SmallList/OwnedArray/List
split are owned by [arrays](arrays.md).

`using` appears only on a parameter declaration. An omitted argument may be
filled from one unambiguous directly satisfying lexical `using` parameter.
Allocator destinations use the canonical explicit label `in: arena`; other
`using` parameters use their declared parameter name.

Ordinary interface abstraction uses an explicit named generic plus `requires`.
`opaque Reader` returns one hidden static implementer; `erased Reader` requests
runtime dispatch. Bare ordinary interface parameters and returns are rejected,
while `using name: Interface` remains the dedicated lexical capability form.

Public borrow/backing contracts use only the finite fact algebra (`borrows`,
`backed_by`, `prior_backed_by` (decision FN2), `invalidated_by`, `retained_until`,
`generation_bound`, `no_suspend_while_live`, and crossing requirements) over
receiver, parameters, result, the typed failure payload `failure` (decision FR1),
fields, and sum payloads. A body may infer a reducible contract or pin it
explicitly; a bodyless/interface/foreign declaration must supply enough facts.
Associated `relation Name = ...;` descriptors carry the same compile-time-only
algebra through generic interfaces without lifetime variables.

Bounded lexical storage is spelled exactly `scratch CAP as storage { ... }`, where CAP is
a compile-time capacity expression. It has no external/System fallback, cannot
escape or cross `await`, and panics if its fixed capacity is exceeded.

The accepted Meta surface uses ordinary functions and three marks:
`const` for bindings, static control and evaluation; `$F(...)` / `$(...)` for
insertion; `quote { ... }`, `quote (expression)` and `quote |x| body` for Code
and quoted closures. `const if`, `const match` and `const for` also populate
declaration, member, case, arm, initializer, argument and parameter lists.
`value.$(field)` is an ordinary checked place, not runtime reflection.
`$"..."` remains formatting. [Metaprogramming](metaprogramming.md) owns staging,
access, hygiene and the implementation boundary; [examples](meta-examples.md)
show the final source family.

Integer literals are target-typed and support decimal, hexadecimal, binary,
and separators. Integer suffixes and octal literals do not exist. Byte and
text literals are distinct.

- An integer literal is decimal digits, `0x` followed by hexadecimal digits, or
  `0b` followed by binary digits. The prefixes are lowercase; hexadecimal digits
  may use either case. `_` may separate digits but cannot end a literal.
  Spelling never changes the value: a literal must lie within its selected
  type's range, so `0xFF` is 255 and is not an `i8`.
- The escape set is `\"`, `\'`, `\\`, `\n`, `\r`, `\t`, `\0` and `\u{h}`, where
  `h` is one to six hexadecimal digits naming a Unicode scalar value (not a
  surrogate, at most `10FFFF`). String and character literals use this one set.
- `'A'` is a `Rune` literal: exactly one Unicode scalar value, written directly
  or as one escape.
- `b'A'` is a `u8` literal: exactly one ASCII character, written directly or as
  an escape other than `\u{h}`. It is always `u8`, never target-typed.

Failure keywords are fails, fail, catch, attempt, and try. Public functions
spell E; a private body-bearing helper may infer one identity-only failure
type. Control syntax is owned by [control-patterns.md](control-patterns.md);
ownership syntax by [ownership.md](ownership.md).

## Representative source battery

These complete source-shaped snippets pressure-test composition. Their APIs and
semantics are owned by the linked language and Std documents.

### A. CLI and file loading

```rust
func InputArgument(): Option[OsStringView]
{
    return Args.Current().Get(1);
}

export opaque Config
{
    export func Parse(input: Span[u8], in storage: Allocator): Config
        fails ConfigParseError;
}

union LoadError
{
    Read(ReadAllError),
    Parse(ConfigParseError),
}

func Load(path: Path, in storage: Allocator): Config fails LoadError
{
    let bytes = File.ReadAll(path.AsView())
        catch { error => fail .Read(error), };
    return Config.Parse(bytes.AsSpan())
        catch { error => fail .Parse(error), };
}
```

### B. Parser surface

```rust
export union Primary
{
    Integer(i64),
    Identifier(SymbolId),
}

export struct Parser
{
    Tokens: Span[Token];
    Position: usize;

    func Peek(self): Token
    {
        return self.Tokens[self.Position];
    }

    func Advance(change self)
    {
        self.Position += 1;
    }

    export func ParsePrimary(change self): Primary fails ParseError
    {
        match self.Peek()
        {
            .Integer(value) =>
            {
                self.Advance();
                return .Integer(value);
            },
            .Identifier(symbol) =>
            {
                self.Advance();
                return .Identifier(symbol);
            },
            token => fail ParseError.ExpectedPrimary(token),
        }
    }
}
```

### C. Higher-kinded generic algorithm

```rust
export interface Functor
{
    func Map[A,B](value: Self[A], func map(item: A): B): Self[B];
}

func Transform[F[_], A, B](value: F[A], func map(item: A): B): F[B]
requires F: Functor
{
    return F.Map(value, map);
}
```

### D. Iterator-generic algorithm

```rust
func ProcessAll[I](take iterator: I) fails I.Error
requires I: Iterator
{
    await for item in iterator
    {
        Process(item);
    }
}

func ActiveIds(users: Span[User], in storage: Allocator): List[UserId]
    fails AllocError
{
    return users.Iter()
        .Filter(|user| user.Active)
        .Map(|user| user.Id)
        .Collect();
}
```

### E. Typed derive

```rust
@Meta.Derives(Serialize)
export func DeriveSerialize(target: Decl, options: JsonOptions = JsonOptions {}): Code;

@derive(Serialize, Deserialize)
export struct User
{
    @Json.Field(Rename: .Some("user_name"))
    Name: String;
}
```

This is designed source. Generators provide ordinary checked declarations;
typed metadata alone performs no generation.

### F. Raw FFI and safe wrapper

```rust
@link(database)
module Bindings.Database.Raw;

export opaque DatabaseHandle;
export extern unsafe func database_destroy(database: Ptr[DatabaseHandle]);
```

```rust
module Bindings.Database;
import Bindings.Database.Raw as Raw;

@must_drop
struct Database
{
    Handle: Ptr[Raw.DatabaseHandle];

    unsafe func Adopt(handle: Ptr[Raw.DatabaseHandle]): Database
    {
        return Database { Handle: handle };
    }

    @cleanup
    func Release(take self)
    {
        unsafe "the treaty proves database_destroy infallibly abandons this owner"
        {
            Raw.database_destroy(self.Handle);
        }
    }
}
```

### G. TCP runtime service

```rust
union ServerRunError
{
    Config(RuntimeConfigError),
    Runtime(RuntimeRunError[ServeError]),
}

func RunServer(in storage: Allocator) fails ServerRunError
{
    let pools = [TaskPool { Bytes: 2048, Count: 1024 }];
    let config = RuntimeConfig.Create(
        workers: 1,
        taskPools: pools.AsSpan(),
        handleCapacity: 1024,
    ) catch { error => fail .Config(error), };
    return RuntimeHost.Run(
        config,
        |runtime| try await Serve(runtime),
        in: storage,
    ) catch { error => fail .Runtime(error), };
}
```

### H. Scope and heterogeneous children

```rust
union AppError
{
    Allocation(AllocError),
    ScopeCapacity,
}

func LoadDashboard[C](runtime: Runtime[C], in storage: Allocator)
    fails AppError
{
    use scope = Scope[AppError].Create(
        runtime.Workers(),
        .FailFast,
        capacity: 2,
        in: storage,
    ) catch { error => fail .Allocation(error), };
    use profile = match scope.Spawn(|| GetProfile())
    {
        .Started(child) => child,
        .Capacity { Work, Limit } =>
        {
            RejectProfile(take Work, Limit);
            fail .ScopeCapacity;
        },
        .Closed { Work } => { RejectClosed(take Work); fail .ScopeCapacity; },
    };
    use activity = match scope.Spawn(|| GetActivity())
    {
        .Started(child) => child,
        .Capacity { Work, Limit } =>
        {
            RejectActivity(take Work, Limit);
            fail .ScopeCapacity;
        },
        .Closed { Work } => { RejectClosed(take Work); fail .ScopeCapacity; },
    };

    let profileOutcome: ChildOutcome[Profile,AppError] = await profile.Join();
    let activityOutcome: ChildOutcome[Activity,AppError] = await activity.Join();
    Present(take profileOutcome, take activityOutcome);

    for event in (await scope.Finish()).IntoEvents()
    {
        Observe(event);
    }
}
```

### I. Mutex and bounded channel

```rust
func Publish[C](
    mutex: Std.Runtime.Mutex[State,C],
    sender: Sender[Message,C],
    take message: Message,
)
{
    await mutex.WithLock(|change state: State| { state.Count += 1; });
    match sender.TrySend(take message)
    {
        .Sent => { },
        .Full(message) => RetryLater(take message),
        .Closed(message) => HandleClosed(take message),
    }
}
```

### J. Temporal and DST mapping

```rust
func ResolveMeeting(
    zones: TimeZoneDatabase,
    zoneId: TimeZoneId,
    local: LocalDateTime,
): ZonedDateTime fails ScheduleError
{
    let zone = match zones.Get(zoneId)
    {
        .Some(value) => value,
        .None => fail .UnknownTimeZone,
    };

    return match zone.Map(local)
    {
        .Unique(value) => value,
        .Ambiguous { Earlier, Later } => Choose(Earlier, Later),
        .Skipped { Before, After, .. } =>
            fail ScheduleError.LocalTimeDoesNotExist(Before, After),
    };
}
```

### K. Portable SIMD kernel

```rust
export func AddEight(
    change output: MutableSpan[i32],
    left: Span[i32],
    right: Span[i32],
) fails BoundsError
{
    if output.Count() < 8 or left.Count() < 8 or right.Count() < 8
    {
        fail .MismatchedLengths;
    }

    let sum = Simd[i32,8].Load(left) + Simd[i32,8].Load(right);
    sum.Store(into: change output);
}
```

### L. Direct C export

```rust
@export(.C)
export func Hash(data: Ptr[u8], length: C.Size): u64
{
    unsafe "data names length initialized bytes for this call"
    {
        return HashBytes(Span.FromRaw(data, length));
    }
}
```

## Declaration spelling and the normal reference

Named value slots are name-first: `value: T`, `change value: T`, `take value: T`,
`Field: T`, `in storage: Allocator` and `using capability: C`. Let/var/const keep
their existing optional or required trailing type. Typed closures may write
`|state: Counter| ...`; ordinary `|state| ...` remains inferred. Anonymous
callable slots, tuples and positional union payloads stay type-only. Receivers
remain `self` / `change self` / `take self`. Call-site labels stay `label: value`,
including `in: arena`.
[Normal Buk](normal-buk.md) is the compact programmer entry reference; topic
owners and capability evidence distinguish current source from later designed
surfaces. Old type-first named slots are rejected. See the
[grammar](grammar.md#name-first-declaration-target).
