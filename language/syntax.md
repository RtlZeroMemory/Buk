# Buk Syntax

This document is the explanatory source-surface guide. Semantic meaning belongs
to the linked topic documents; [grammar.md](grammar.md) is the sole normative
production owner.

Buk files use .buk. Blocks use braces and statements end with semicolons.
General block-tail returns do not exist; a narrow expression body is allowed.

Current `if` is statement control; `match` produces values. The ratified
[conditional-expression experiment](control-patterns.md#restricted-conditional-expression-experiment)
does not admit new syntax before its evidence gate.

    func Main(): i32
    {
        let answer = 42;
        return answer;
    }

    func Double(i32 value): i32 = value * 2;

`$"...{expression}..."` is a typed formatting expression, not an owned String.
Its normative segment, escaped-brace, width, precision, and specifier grammar
is in [grammar.md](grammar.md); braces contain ordinary expressions and static
specifiers, never runtime format parsing.

The current compiler uses `func`, type-first parameters, an optional `: ReturnType`, an
optional fails clause, an optional execution clause, and one optional trailing
fact list. Unit success omits the return annotation. A body may omit execution
and infer its exact public contract, or deliberately publish `suspends` as a
Selectable ceiling different from its inferred implementation. Body-bearing
`suspends always` and redundant `suspends` are rejected. Bodyless declarations
and first-class callable types spell exact execution contracts explicitly.

Declaration order is `attributes visibility modifiers func name generics
parameters return fails execution facts requires body`. `meta func` is compile-time-only.
Ordinary higher-order parameters are declaration-shaped and scoped,
nonescaping by default:

    func Visit(func visitor(Node node)) {}
    func Update(func change visitor(change Node node)) {}
    func Consume(func take visitor(take Node node)) {}

Use a grouped first-class callable type only when outer parameter disposition
and invocation kind intentionally differ, such as
`take (func(Event): Result) handler`. Callable values and grouped callable types
use `func`, `func change`, or `func take`.

## Bindings and passing

    let name: StringView = "Buk";
    var index: usize = 0;
    const HeaderSize: usize = 16;

Let is immutable. Var may be reassigned without changing type. Same-block let
rebinding creates a new binding when no live loan or obligation is obscured.
Mut is never binding syntax.

    func Observe(T value) {}
    func Update(change T value) {}
    func Consume(take T value) {}

    Update(change value);
    Consume(take value);

Receivers are self, change self, and take self.

## Declarations

    @derive(Eq, Hash)
    export struct Point
    {
        i32 X;
        i32 Y;

        export func Offset(
            change self,
            i32 dx,
            i32 dy,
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

```buk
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
`@derive(...)` entries resolve typed derive-compatible meta functions, and
user metadata resolves to a declared `@attribute` compile-time value. Attributes
may precede fields and variants as well as declarations and functions.
Exceptional explicit contracts use one trailing fact list:

    func Write(change self, ByteSpan bytes) fails WriteError
        [uses(Io), noalloc];

The structural attribute vocabulary is `attribute`, `derive`, `repr`, `cleanup`,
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
inside a body.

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

```buk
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
while `using Interface name` remains the dedicated lexical capability form.

Public borrow/backing contracts use only the finite fact algebra (`borrows`,
`backed_by`, `invalidated_by`, `retained_until`, `generation_bound`,
`no_suspend_while_live`, and crossing requirements) over receiver, parameters,
result, fields, and sum payloads. A body may infer a reducible contract or pin it
explicitly; a bodyless/interface/foreign declaration must supply enough facts.
Associated `relation Name = ...;` descriptors carry the same compile-time-only
algebra through generic interfaces without lifetime variables.

Bounded lexical storage is spelled exactly `scratch CAP as storage { ... }`, where CAP is
a compile-time capacity expression. It has no external/System fallback, cannot
escape or cross `await`, and panics if its fixed capacity is exceeded.

Meta syntax has one invocation boundary: `expand expression;` in declaration
context and `expand expression` in expression context. Typed quotation is
`quote { ... }`; `$(expression)` splices a contextual name, type, declaration,
expression, or value. See [metaprogramming](metaprogramming.md).

Integer literals are target-typed and support decimal, hexadecimal, binary,
and separators. Integer suffixes and octal literals do not exist. Byte and
text literals are distinct.

Failure keywords are fails, fail, catch, attempt, and try. Public functions
spell E; a private body-bearing helper may infer one identity-only failure
type. Control syntax is owned by [control-patterns.md](control-patterns.md);
ownership syntax by [ownership.md](ownership.md).

## Representative source battery

These complete source-shaped snippets pressure-test composition. Their APIs and
semantics are owned by the linked language and Std documents.

### A. CLI and file loading

```buk
func InputArgument(): Option[OsStringView]
{
    return Args.Current().Get(1);
}

export opaque Config
{
    export func Parse(ByteSpan input, in: Allocator storage): Config
        fails ConfigParseError;
}

union LoadError
{
    Read(ReadAllError),
    Parse(ConfigParseError),
}

func Load(Path path, in: Allocator storage): Config fails LoadError
{
    let bytes = File.ReadAll(path.AsView())
        catch { error => fail .Read(error), };
    return Config.Parse(bytes.AsSpan())
        catch { error => fail .Parse(error), };
}
```

### B. Parser surface

```buk
export union Primary
{
    Integer(i64),
    Identifier(SymbolId),
}

export struct Parser
{
    Span[Token] Tokens;
    usize Position;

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

```buk
export interface Functor
{
    func Map[A,B](Self[A] value, func map(A): B): Self[B];
}

func Transform[F[_], A, B](F[A] value, func map(A): B): F[B]
requires F: Functor
{
    return F.Map(value, map);
}
```

### D. Iterator-generic algorithm

```buk
func ProcessAll[I](take I iterator) fails I.Error
requires I: Iterator
{
    await for item in iterator
    {
        Process(item);
    }
}

func ActiveIds(Span[User] users, in: Allocator storage): List[UserId]
    fails AllocError
{
    return users.Iter()
        .Filter(|user| user.Active)
        .Map(|user| user.Id)
        .Collect();
}
```

### E. Typed derive

```buk
export meta func Json(
    DeriveInput input,
    JsonOptions options = JsonOptions {},
): Declarations;

@derive(Eq, Hash, Json(options: JsonOptions { Rename: .SnakeCase }))
export struct User
{
    UserId Id;
    String Name;
}
```

### F. Raw FFI and safe wrapper

```buk
@link(database)
module Bindings.Database.Raw;

export opaque DatabaseHandle;
export extern unsafe func database_destroy(Ptr[DatabaseHandle] database);
```

```buk
module Bindings.Database;
import Bindings.Database.Raw as Raw;

@must_drop
struct Database
{
    Ptr[Raw.DatabaseHandle] Handle;

    unsafe func Adopt(Ptr[Raw.DatabaseHandle] handle): Database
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

```buk
union ServerRunError
{
    Config(RuntimeConfigError),
    Runtime(RuntimeRunError[ServeError]),
}

func RunServer(in: Allocator storage) fails ServerRunError
{
    let config = RuntimeConfig.Create(
        workers: 1,
        queueCapacity: 1024,
        frameCapacity: 1024,
        frameBytes: 2048,
    ) catch { error => fail .Config(error), };
    return RuntimeHost.Run(
        config,
        |runtime| await Serve(runtime),
        in: storage,
    ) catch { error => fail .Runtime(error), };
}
```

### H. Scope and heterogeneous children

```buk
union AppError
{
    Allocation(AllocError),
    ScopeCapacity,
}

func LoadDashboard[C](Runtime[C] runtime, in: Allocator storage)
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
        .Capacity { Work } =>
        {
            PresentProfile(take (await Work()));
            fail .ScopeCapacity;
        },
    };
    use activity = match scope.Spawn(|| GetActivity())
    {
        .Started(child) => child,
        .Capacity { Work } =>
        {
            PresentActivity(take (await Work()));
            fail .ScopeCapacity;
        },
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

```buk
func Publish[C](
    Std.Runtime.Mutex[State,C] mutex,
    Sender[Message,C] sender,
    take Message message,
)
{
    await mutex.WithLock(|change State state| { state.Count += 1; });
    match sender.TrySend(take message)
    {
        .Sent => { },
        .Full(message) => RetryLater(take message),
        .Closed(message) => HandleClosed(take message),
    }
}
```

### J. Temporal and DST mapping

```buk
func ResolveMeeting(
    TimeZoneDatabase zones,
    TimeZoneId zoneId,
    LocalDateTime local,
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

```buk
export func AddEight(
    change MutableSpan[i32] output,
    Span[i32] left,
    Span[i32] right,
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

```buk
@export(.C)
export func Hash(Ptr[u8] data, C.Size length): u64
{
    unsafe "data names length initialized bytes for this call"
    {
        return HashBytes(Span.FromRaw(data, length));
    }
}
```

## Declaration spelling and the normal reference

Before CORE-DECLARATIONS-001 lands, let/var/const bind name-first, with an optional or required trailing type
annotation as their grammar specifies. Parameters and fields are type-first,
including when they have defaults. Static declarations and product-literal field
labels retain their own productions. Initializer presence alone does not choose
declaration order.

Receivers declare self/change self/take self; `value.Method()` uses that declared
authority without an extra receiver marker. Ordinary argument Change/Take
continues to be visible under the existing Copy/temporary rules.
[Normal Buk](normal-buk.md) is the compact programmer entry reference; topic
owners and capability evidence distinguish current source from future targets.

## Accepted name-first declarations

The final target now puts every named value slot before its type:
`value: T`, `change value: T`, `take value: T`, `Field: T`,
`in storage: Allocator` and `using capability: C`. Typed closure parameters
use `|state: Counter| ...`; ordinary `|state| ...` remains inferred.
This supersedes type-first declarations as the final target, while the current
examples above still describe pre-migration admission.

Role/authority modifiers prefix declarations; call-site labels remain
`label: value`, including `in: arena`. Return/failure syntax, receivers,
declaration-shaped callbacks, anonymous callable type slots and inferred
annotations keep their existing forms. No local using declaration is added.
See the [exact target grammar](grammar.md#name-first-declaration-target) and
[S12 atomic migration](../roadmap/name-first-declarations-plan.md).
