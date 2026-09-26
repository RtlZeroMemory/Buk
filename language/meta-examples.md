# Metaprogramming examples

These examples illustrate the accepted [Meta contract](metaprogramming.md).
They specify future behavior and library roles, not executed compiler evidence.
Helpers such as the field reader/writer, query backend and build tools are supplied
by their owning libraries. Explicit failure, allocation and backing remain part
of those APIs. The [delivery plan](../roadmap/meta-architecture-freeze.md) assigns
each demonstration to a slice and requires an independent handwritten oracle.

## A. Embedded data with ordinary functions

```rust
const KeywordText = Meta.Text("data/keywords.txt");
const Keywords = Meta.Freeze(try SplitLines(KeywordText, in: Meta.Scratch));
```

- `data/` is a declared input root in the manifest (`meta.inputs`), so the read
  is explicit, confined to that root and recorded.
- `SplitLines` is the function a program also calls at runtime.
- `Meta.Freeze` consumes the compile-time `List[StringView]` and returns a
  `Span[StringView]` over static data.

## B. Reflection instead of a macro

```rust
export func WriteFields[T, W](value: T, change output: W) fails W.Error
requires W: FieldWriter
{
    const for field in Meta.Fields(T)
    {
        const if not field.Has[Wire.Skip]()
        {
            try output.Field(field.Name, value.$(field));
        }
    }
}
```

For `User { Id: u64; Active: bool; }` the residual body is
`try output.Field("Id", value.Id); try output.Field("Active", value.Active);`.
`value.$(field)` is the ordinary place `value.Id`, so the existing rules apply:
- `Observe(value.$(field))` borrows;
- `Update(change value.$(field))` needs a writable base;
- `Consume(take value.$(field))` moves that one field and leaves `value`
  partially moved.

Reading uses `const for` inside a struct literal:

```rust
export func ReadFields[T, R](change input: R): T fails R.Error
requires R: FieldReader
{
    return T
    {
        const for field in Meta.Fields(T)
        {
            $(field): try input.Field[field.Type](field.Name),
        }
    };
}
```

Unions use generated match arms:

```rust
match value
{
    const for case in Meta.Cases(T)
    {
        v @ .$(case) =>
        {
            try output.Case(case.Name);
            const for field in case.Fields()
            {
                try output.Field(field.Name, v.$(field));
            }
        },
    }
}
```

`.$(case)` in a pattern matches that case, whatever its payload. Inside that
arm, `v.$(field)` projects a payload field of that case from `v` (the whole
value bound by `v @`) with the subject's authority. Positional payload fields
reflect as fields numbered from 0.

This projection is new. It exists only for reflected fields in the active
case refinement and retains ordinary ownership. The base is evaluated once;
zero-sized fields, nested places, temporaries and partial moves obey the same
rules as handwritten access. Changing the union's tag invalidates the refinement;
no payload loan may survive that change. A mismatched case/field handle rejects.
This permits generic payload access without adding named payload syntax.

## C. Derives are short functions

A derive names the interface it implements, and the interface names its
generator with typed metadata:

```rust
@Meta.DerivedBy(DeriveEq)
export interface Eq
{
    func Equals(self, other: Self): bool [pure, noalloc];
}

export func DeriveEq(target: Decl): Code
{
    let head = target.Head();   // User, or Box[T] inside a generic conformance
    return Derive.Conformance(target, Eq, quote
    {
        func Equals(self, other: $(head)): bool
        {
            const for field in Meta.Fields($(head))
            {
                if self.$(field) != other.$(field) { return false; }
            }
            return true;
        }
    });
}

@derive(Eq, Hash)
export struct Point { X: i32; Y: i32; }
```

- **The candidate head is indexed at once.** `@derive(Eq)` names the interface,
  so `Point: Eq` is reserved before the generator runs. It is not a proved
  conformance until its head, prerequisites and ordinary checks succeed ([the semantic contract](metaprogramming.md)).
- **Third-party generators.** Another library's generator for the same
  interface declares it with `@Meta.Derives(Eq)` and is attached as, for
  example, `@derive(CaselessEq)`.
- **Generic targets.** `Derive.Conformance` is an ordinary library function.
  It reuses the target's binders and closes requirements from the generated
  semantic uses, through the ordinary constraint owner. In this fieldwise Eq
  example, every compared field needs Eq. Other derives must not constrain
  skipped or phantom fields. Normalize by declared subsumption only, never by
  searching today's environment for a smaller bound. Recursive and mutually
  recursive derives must use the ordinary finite recursive-conformance proof;
  if that owner cannot establish it, reject instead of inventing a successful
  circular constraint. `Meta.Fields(Box[T])` expands symbolically when its shape
  is known. M3 must expose enough checked requirement/binder fragments for this
  helper to be ordinary library code; a privileged Derive.Conformance intrinsic
  would fail acceptance.
- **Stages.** Inside the quote, `$(head)` is the generator's value, and
  `$(field)` belongs to the generated `const for` ([quote stages](metaprogramming.md#quotes-and-hygiene)).
- **Access.** The loop runs where the conformance is inserted, so it sees the
  hidden fields of the target's own module.
- **No allocator boilerplate.** This generator needs no user storage; its code
  values use budgeted compiler storage ([the semantic contract](metaprogramming.md)).

Options and field metadata are ordinary typed values. Here `Json` is the JSON
library's module; `Serialize` is the serialization interface and `Json.Field`
is its typed metadata:

```rust
@derive(Serialize(Rename: .SnakeCase))
export struct User
{
    Id: u64;
    @Json.Field(Rename: .Some("display_name"))
    Name: String;
    @Json.Field(Ignore: true)
    Session: SessionToken;
}
```

A generator reports errors through typed failure:
`fail DeriveError.Unsupported(field)` becomes a diagnostic at
`@derive(Serialize)` that points at the field, because the error value holds
the field's handle.

## D. Computed types

```rust
const U8Maximum: u64 = 0xFF;
const U16Maximum: u64 = 0xFFFF;
const U32Maximum: u64 = 0xFFFF_FFFF;

func StorageFor(maximum: u64): Type
{
    if maximum <= U8Maximum { return u8; }
    if maximum <= U16Maximum { return u16; }
    if maximum <= U32Maximum { return u32; }
    return u64;
}

type MessageTag = $StorageFor(LargestMessageTag);
```

Units with a structural const argument:

```rust
export struct Dimensions
{
    Length: i8;
    Time: i8;

    export func Over(self, other: Dimensions): Dimensions
    {
        return Dimensions
        {
            Length: self.Length - other.Length,
            Time: self.Time - other.Time,
        };
    }
}

export struct Quantity[Scalar, const D: Dimensions] { Value: Scalar; }

export func Divide[S, const A: Dimensions, const B: Dimensions](
    left: Quantity[S, A],
    right: Quantity[S, B],
): Quantity[S.Output, A.Over(B)]
requires S: Div   // the accepted future arithmetic contract, with its Output
{
    return Quantity[S.Output, A.Over(B)] { Value: left.Value / right.Value };
}

let speed = Divide(distance, duration);  // Quantity[f64, Dimensions { Length: 1, Time: -1 }]
```

Adding meters to seconds is an ordinary type mismatch that names both
dimension values. The two mentions of `A.Over(B)` are one type because they are
the same normalized term, never because the compiler proves two functions
equal.

## E. Types from data are generic types

```rust
export struct Column { Name: StringView; Kind: ColumnKind; }   // Copy

export struct Record[const columns: Span[Column]]
{
    const for column in columns
    {
        $(Name(column.Name)): $(ColumnType(column.Kind));
    }
}

const MessageText = Meta.Text("schema/message.txt");
const MessageColumns = Meta.Freeze(try Columns.Parse(MessageText, in: Meta.Scratch));
type Message = Record[MessageColumns];
```

- `Columns.Parse` returns a `List[Column]` whose names are views into the file
  text. A program can call the same function at runtime.
- `Meta.Freeze` turns the list into a `Span[Column]` over static data, which is
  a valid const argument.
- Identity is the existing generic identity: `Record` plus the normalized value
  of the columns. Equal schemas give one type, and a changed schema gives
  another.
- No factory anchor and no `.Type()` are needed.

A whole module from a file:

```rust
module App.Wire;
import Protocols.{Generate};

$Generate(Meta.Text("schema/messages.proto"));
```

The generated declarations belong to `App.Wire`, and other modules import them
normally.

## F. Macros

The smallest useful assert preserves the original condition as an expression:

```rust
export func Assert(condition: Code): Code
{
    return quote
    {
        if not $(condition)
        {
            Assertion.Fail($(condition.Text()));
        }
    };
}

$Assert(user.Age == expected); // assertion failed: user.Age == expected
```

It evaluates the condition exactly once, retains short-circuiting and observes
move-only operands as the original operator does. There are no operand
temporaries that might move a value, extend a loan, or evaluate the right side
too early. A richer assertion library may capture values, but it must prove
the same place/evaluation/cleanup behavior; two ordinary `let`s are not a
universal implementation.

Taking code apart still uses ordinary `match`, on a checked provider body:

```rust
match predicateBody
{
    quote ($(left) and $(right)) => /* translate both with SQL's null rules */,
    quote ($(row).$(column)) if row.IsParameter() => /* resolve the column */,
    _ => fail .Unsupported(predicateBody),
}
```

These are pattern examples, not complete translator functions. Matching an
operator identifies its source construct, not proof that a rewrite preserves
Buk's types, overflow, short-circuiting or failure semantics.

Custom control keeps its targets:

```rust
export func Timed(label: StringView, body: Code): Code
{
    return quote
    {
        use span = Profile.Span($(label));
        $(body);
    };
}

func Load(path: Path): Config fails LoadError
{
    $Timed("load config",
    {
        let text = try Files.ReadText(path);
        if text.IsEmpty() { fail .Empty; }
        return try Config.Parse(text);
    });
}
```

`Profile.Span` here is assumed infallible with infallible cleanup; its actual
effects become effects of `Load`. The caller's return/failure exits keep their
bindings, while the inserted span still closes on every crossed exit. A break
can leave a caller loop, never a loop the macro adds. Wrapping the fragment in
a new closure would make those external exits invalid ([the semantic contract](metaprogramming.md)).

## G. Registries without registration

```rust
func Main(): i32
{
    var failed: i32 = 0;
    const for test in Meta.Functions(Meta.Package()).With[Testing.Test]()
    {
        if Testing.Run(test.Name, $(test)) is .Failed { failed += 1; }
    }
    return failed;
}
```

The declaration-set query waits for producers that could add tests, not for
all other function bodies. It therefore does not wait on Main's own body. Tests in other modules are explicitly `internal` and live in test-only modules.
The runner validates signatures and invokes authenticated package-visible Func
identities; these references add no textual imports and cannot access private
tests. `bukc test` rejects a private `@Testing.Test` during ordinary per-module
semantic diagnostics rather than silently omitting it. Its fixed runner entry
is ordinary source in the tested package; no compiler path synthesizes the test
list or bypasses visibility. Order is canonical ([the semantic contract](metaprogramming.md)).

Across packages, an imported module is a value:
`Meta.Types(Messages).With[Protocol.Message]()` after
`import Plugins.Messages as Messages;`.

## H. Quoted closures

```rust
let adults = users.Where(quote |user| user.Age >= minimumAge and user.Active);
```

Inside `Table[Row]`:

```rust
export func Where[Q](take self, take predicate: Q): Query[Row, Q]
requires Q: Quoted[func(Row): bool]
{
    const Sql = Meta.Freeze(try SqlText.Translate(Q.Code, in: Meta.Scratch));
    return Query[Row, Q] { Source: take self, Predicate: take predicate, Sql: Sql };
}

func BindCaptures[Q](predicate: Q, change statement: Statement) fails SqlError
requires Q: Quoted[func(Row): bool]
{
    const for capture in Q.Code.Captures()
    {
        try statement.Bind(predicate.$(capture));  // minimumAge, read through Look
    }
}
```

- **Translation.** `SqlText.Translate` is a compile-time function built on the
  [quote patterns](metaprogramming.md#quotes-and-hygiene). It fails with a diagnostic at the call site when the
  predicate uses something SQL cannot express with the same semantics.
  Nullability, overflow, integer widths, text comparison, short-circuiting and
  failures need explicit mappings or refusal, not just matching operator names.
- **Instantiation.** Each quoted closure has its own type, so `Where` is
  instantiated per call site by ordinary monomorphization.
- **Captures.** The environment binds `minimumAge` by ordinary inferred Look,
  not an implicit value snapshot. Translation never reads its runtime value;
  each execution binds the current value through that environment. Explicit
  Copy capture instead takes a snapshot, with ordinary escape/backing checks.
- **Authority.** `predicate.$(capture)` through the Look parameter only reads,
  whatever mode the capture holds.

## I. Transforms and body providers

```rust
export func Traced(function: Func): Code
{
    return quote
    {
        use span = Trace.Enter($(function.Name));
        $(function.Body());
    };
}

@transform(Tracing.Traced)
module App.Handlers;
import Std.Tracing as Tracing;
```

Names in module attributes resolve with the file's imports, like any other
name in the file.

```rust
export struct UserService
{
    Client: RpcClient;

    @transform(Rpc.Call)
    export func GetUser(self, id: UserId): User fails RpcError;  // the transform supplies the body
}

export func Call(function: Func): Code
{
    return quote
    {
        var call = try $(function.Receiver()).Client.Begin($(function.Name));
        const for parameter in $(function.Params())
        {
            try call.Argument(parameter.Name, $(parameter));
        }
        return try call.Finish[$(function.Result)]();
    };
}
```

- **Two stages in one quote.** `$(function.Params())` embeds the list of
  parameter handles in the generated code as a compile-time constant, and the
  generated `const for` iterates it. `$(parameter)` belongs to that loop and
  inserts a reference to the parameter.
- **Only the body changes.** A transform returns a body, so the header,
  visibility and declared contract cannot change: the transform never touches
  them.
- **Callers see the result.** Inferred facts are recomputed from the new body.

## J. Rules over meaning

```rust
module Firmware.Control;
import Firmware.Rules as Rules;

const try Rules.NoHeapInInterrupts(Meta.Module());
```

```rust
export func NoHeapInInterrupts(unit: Module) fails RuleError
{
    for function in Meta.Functions(unit).With[Interrupt]()
    {
        if function.Contract().MayAllocate()
        {
            fail .Allocates(function);  // reported at the function
        }
    }
}
```

`MayAllocate` reads Buk's inferred, transitive allocation fact from final
bodies. An unresolved contract is not proof of no allocation; the rule observes
transitive semantic effects rather than guessing from source spellings.

## K. Variadics from tuples

```rust
export func PrintAll[T, W](values: T, change output: W) fails W.Error
requires W: FieldWriter
{
    const for element in Meta.Fields(T)
    {
        try output.Field(element.Name, values.$(element));
    }
}

try PrintAll((count, total, ratio), change output);
```

Tuple elements reflect in declaration order, numbered from zero;
`values.$(element)` is an ordinary place with the tuple base's authority.
This uses reflective projection without numeric dot syntax. Building
an owned tuple from a named move-only value needs explicit `take`; passing the
resulting tuple to PrintAll by Look does not consume it. As in the field-writing example, FieldWriter
supplies the field call's full public contract, including W.Error and its
effect/execution bounds; each element's operation must satisfy that contract.
The runtime output capability is explicit.

## L. Build (the last milestone)

```rust
// build.buk, optional, next to buk.toml
func Build(change build: Build) fails BuildError
{
    let shaders = try build.Run(build.Tool("glslc"), inputs: build.Files("shaders"));
    build.Provide("shaders", shaders);  // becomes a declared input root
    build.Transform(build.Modules("App.*"), Tracing.Traced);
    build.Check(build.Packages(), Rules.NoPanicInHandlers);
}
```

The build function declares a finite action graph. `Run` returns a typed
artifact handle, not immediate output bytes; `Provide` connects that handle to
a later declared input root. Validation errors can fail graph construction;
tool failures fail graph execution. Code cannot inspect unproduced bytes while
constructing the graph or change the graph based on compiler timing. Generators
consume completed artifacts through the same declared input mechanism.

Build actions record tool identity, arguments, target, input bytes, declared
environment and outputs. An actual confinement mechanism is needed for a
hermetic/shared-cache claim; an ordinary subprocess is insufficient. A clearly
marked owner opt-out permits unrestricted tools without that claim. Completed
artifacts publish atomically only after required checks; partial output is never
a successful package. Build transforms/checks use [generation and attachment rules](metaprogramming.md#generation-order) and
authority. An owned build script is explicit package consent, not permission
to change a dependency's code.
