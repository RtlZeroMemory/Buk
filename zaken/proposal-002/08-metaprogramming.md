# 8. Metaprogramming

**Decision (D-95).** Metaprogramming is a headline capability of Zaken. There is one compile-time language, and it is
Zaken: ordinary functions, run by the compiler's MIR interpreter, deterministic, hermetic and budgeted. With it a
program can compute tables, check strings, derive conformances, **construct new nominal types**, turn a schema file into
types and code, and **collect registrations across its whole dependency closure**. The aim is Jai's reach with the ease
of the rest of the language, and three rules keep it easy to reason about:
1. **Declared points.** Compile-time code runs at six kinds of site, all visible after parsing (D-170): `const` (with
   `const` parameters, `requires`, `const if` and type functions), `@derive`, constructed declarations, module splices, `@register` collections and `build.zk`. Nothing runs anywhere
   else, and nothing runs per generic instance.
2. **Hermetic and recorded.** Compile-time code reads only declared inputs, every read is recorded with its answer,
   and results are cached by those reads.
3. **Checked once.** Generics are checked once against their bounds (D-Q13). A `quote` is checked once where it is
   written (D-172). A constructed type is checked once at its declaration (D-171). Generated code is ordinary code
   that people and agents can read on disk.

This chapter is the user's view, rung by rung. The engineering design, which wins where the two differ (D-101), is
[design/08-interp-meta](design/08-interp-meta.md). The decisions are D-95, D-106 and D-170–D-183 in
[17-open-questions](17-open-questions.md).

Status: Zaken proposal; nothing is implemented. Buk's own metaprogramming is about 1,400 lines of design of which
scalar `const` and four compiler-known derives run ([01-buk-assessment](01-buk-assessment.md) §1.4). Zaken's arrives
in steps (§8.15): `const` at M2, typed `quote` and the Std derivers at M4 (D-57), type construction, module splices,
collectors and the build program at M5 (D-95).

## 8.1 The ladder at a glance

| Rung | You write | Runs when | Cached by | Re-runs when | Errors appear at |
| --- | --- | --- | --- | --- | --- |
| 1 `const` | `const T = F(…)`, `const assert(…)` | when a signature, body or codegen needs the value | the function's MIR hashes, the inputs it read | `F` or a callee changes; a read input changes | the `const` line, with a compile-time trace |
| 2 `@derive` | `@derive(Eq, Debug)` on a type | once per type, on demand for its bodies | the type's shape and attributes, the deriver's MIR | a field or field attribute changes; the deriver changes | the `@derive` line (missing bound), or the deriver's line |
| 3 a deriver | `func DeriveX(target: meta.Decl, in alloc): meta.Code` in an upstream module | as rung 2 | as rung 2 | as rung 2 | its `quote` line, once, when the deriver is compiled |
| 4 type construction | `struct N[…] = $(C(…))` | once per declaration, in the signature phase | the constructor's MIR and what it read | the constructor or an argument's shape changes | the declaration, the constructor's line |
| 5 module splice | `$(G(…))` at file level | once per site, in the signature phase | the generator's MIR, its reads, embedded bytes | the generator, the schema file or a read fact changes | the splice, or inside its string arguments |
| 6 collectors | `@register(R)` on items; `meta.Collect[R]()` in a generator | when the collecting site runs | the `collect` sections of the closure | a registration for `R` is added, removed or edited | the registrant, or the collecting site |
| 7 checked strings | `$"…"`, `regex.Compile("…")` at a `const` | at the call site's check | the literal and the parser's MIR | the literal changes | the exact column inside the literal |
| 8 `build.zk` | `export func Build(change b: build.Graph)` | before compiling the package | its reads; each action by its inputs | a declared input or the build program changes | the build program, or the failing action |

## 8.2 Rung 1: `const` and compile-time asserts

```zaken
// corpus: accept
func MakeCrcTable(): u32[256] {
    var table = u32[256]{}
    for i in 0..256 {
        var c = u32(i)
        for _ in 0..8 { c = if c & 1 != 0 { 0xEDB88320 ^ (c >> 1) } else { c >> 1 } }
        table[i] = c
    }
    return table
}

struct Packet {
    seq: u32
    len: u16
    flags: u16
    payload: u8[56]
}

const CrcTable = MakeCrcTable()                // runs at compile time; the same function also runs at run time
const Logo: static byte[] = embed("assets/logo.png")
const assert(meta.SizeOf[Packet]() <= 64, "Packet must fit one cache line")
```

- **What runs.** Any function whose inputs are known at compile time. It may use Std's containers and allocators; the
  compiler interprets the same Std code that runs at run time. User `unsafe` code may run too: such a result is
  verified under the oracle before it is used (§8.11.2).
- **What it may not do.** Call `extern` functions, read clocks, the environment, the network or undeclared files, or
  spawn tasks (ZK0620). `embed(path)` reads files only under the input roots the manifest declares
  ([09-modules-build](09-modules-build.md) §9.5), and the bytes become part of the cache key.
- **Allocation.** Compile-time code allocates through `meta.Arena`, the evaluation's own arena, passed with `in:` like
  any allocator (D-93, D-170). `meta.Freeze` turns a list built there into a static view, which is how a compile-time
  computation returns variable-size data:

```zaken
// corpus: accept
// Compile-time-only: the signature names meta.EvalArena (D-170).
func Squares(n: int, in alloc: meta.EvalArena): static int[] {
    var out = List[int].New(in: alloc)
    for i in 0..n { out.Push(i * i) }
    return meta.Freeze(change out)            // the arena's bytes become the constant's data
}

const SmallSquares = Squares(1_000, in: meta.Arena)
```

  A function whose signature mentions a `meta` type is compile-time-only, and calling it from run-time code is
  ZK0627. That is read from the signature, never inferred from the body.
- **Failures.** A compile-time function that fails or panics is ZK0626 at the `const` site, with the failure value,
  the compile-time trace and any `meta.Log` lines. Had the outer loop been written `for i in 0..=256`:

```text
error[ZK0626]: compile-time evaluation failed: index 256 is out of bounds for length 256
  --> src/crc.zk:21:18
21 | const CrcTable = MakeCrcTable()
   |                  ^^^^^^^^^^^^^^ while evaluating this constant
   = note: compile-time trace: CrcTable → MakeCrcTable (src/crc.zk:6, i = 256, step 18,433)
   = help: `zaken expand CrcTable --debug` steps through the evaluation
```

- **Budgets.** Each evaluation may run 10⁷ steps (one step is one MIR statement, ≈ 0.2 s at the planning rate, **E**)
  and use 256 MiB. `@budget(steps: …)` raises it at one site; a package's total on a clean build is bounded too
  (§8.11.4).

## 8.3 Rung 2: using `@derive`, with field attributes

```zaken
// corpus: parse
@derive(Eq, Hash, Debug, json.Serialize)
export struct User {
    export id: u64
    @json.Name("user_name") export name: String
    @eq.Skip @debug.Skip @json.Skip session: Token     // a secret: never compared, hashed, printed or serialized
}
```

- `@derive(I)` runs `I`'s deriver once for the declaration. The output is an ordinary conformance, checked like
  hand-written code; `zaken expand User` shows it.
- **Skip attributes** belong to the deriver (D-173): `eq.Skip` is honoured by `Eq`, `Hash` and `Ordered` together, so
  two values that are equal always hash equally; `debug.Skip` keeps a field out of `Debug` output, so secrets do not
  print; `json.Skip` and `json.Name` belong to the json derivers.
- **Bounds come from the fields** (R6-2, D-173). For a generic type the compiler computes the conformance's bounds from
  the fields that are compared, through the conformances those field types have:

```zaken
// corpus: accept
@derive(Eq, Hash)
export struct Id[T] {             // T is used by no field
    export raw: u64
}
// emitted: extend[T] Id[T]: Eq and extend[T] Id[T]: Hash. Nothing is demanded of T.

@derive(Eq)
export struct Index[K] {
    counts: Map[K, int]
}
// emitted: extend[K: Eq + Hash] Index[K]: Eq, because Map[K, V]: Eq needs K: Eq + Hash and V: Eq.
```

  Rust's derive puts `T: Eq` on every parameter, so `Id[T]` would demand `T: Eq` for no reason; Zaken's rule follows
  the fields (Buk's design states the same rule, `F:\Buk\language\derivation.md:61`). A field whose type cannot conform
  is an error at the `@derive`, before any generator runs:

```zaken
// corpus: reject ZK0654
import std/net

@derive(Eq)
export struct Peer {
    addr: net.Address
    socket: net.Socket            // net.Socket does not implement Eq
}
```

```text
error[ZK0654]: cannot derive `Eq` for `Peer`: field `socket` has type `net.Socket`, which does not implement `Eq`
  --> src/peer.zk:3:9
3 | @derive(Eq)
  |         ^^ derived here
6 |     socket: net.Socket            // net.Socket does not implement Eq
  |     ------ this field needs `net.Socket: Eq`
  = help: mark the field `@eq.Skip` if equality should ignore it, or write `extend Peer: Eq` by hand
```

- **What re-runs.** Adding a field to `User` re-runs its four derivers once each; callers of `User.Equals` are not
  re-checked, because its signature did not change. A private field counts: the deriver records the type's full
  shape, private fields included (D-175), so a derived `Eq` never silently ignores a new field.

## 8.4 Rung 3: writing a deriver

A deriver is an ordinary function over `meta.Decl` that returns `quote`. It must live in a module upstream of the
types it derives (D-35), as Rust's procedural macros live in another crate; Std's derivers are upstream of every user
module. This is Std's `Eq` deriver for structs in full:

```zaken
// corpus: accept
// std/core/eq.zk (Std)
@deriver(DeriveEq, skip: eq.Skip)
export interface Eq {
    func Equals(self, other: Self): bool
}

/// Derives Equals field by field: one `==` per field, skipped fields left out.
func DeriveEq(target: meta.Decl, in alloc): meta.Code {
    var parts = List[meta.Expr[(meta.Self, meta.Self) => bool]].New(in: alloc)
    for f in target.Fields() {
        if f.Has[eq.Skip]() { continue }
        let field = f.As[Eq]()!                 // the derived bounds guarantee it (rung 2)
        parts.Push(quote((a: Self, b: Self) => a.$(field) == b.$(field)))
    }
    return quote {
        extend Self: Eq {
            func Equals(self, other: Self): bool { return $(meta.AllOf(parts[..]))(self, other) }
        }
    }
}
```

What each piece means:
- `quote(…)` builds a typed expression: `meta.Expr[(meta.Self, meta.Self) => bool]`. `quote { … }` builds declarations.
- `$(field)` is a **hole**. Its value's type says what the hole may stand for: `field` is a `meta.FieldOf[Eq]`, "a field
  whose type implements `Eq`", so `a.$(field) == b.$(field)` is checked **once, when `DeriveEq` is compiled**, not once
  per derived type (R6-3, D-172).
- `Self` is the one name that means "the type at the landing site". Every other name means what it means where the
  quote is written.
- `$(meta.AllOf(parts[..]))(self, other)` is an **applied hole**: each quoted lambda is inlined with `self` and `other`
  substituted, so the output contains no lambdas.

`zaken expand User` shows the result:

```zaken
// corpus: parse
// generated by std/core/eq.zk:15 (DeriveEq) for src/user.zk:2 @derive(Eq); inputs 7f3a…
extend User: Eq {
    func Equals(self, other: User): bool { return self.id == other.id && self.name == other.name }
}
```

A mistake in a deriver is reported at the deriver's own line. If `DeriveEq` used `f` (a `meta.Field`, with no bound)
instead of `field`:

```text
error[ZK0657]: `==` needs `Eq`, and the hole `f` carries no bound
  --> std/core/eq.zk:14:50
14 |         parts.Push(quote((a: Self, b: Self) => a.$(f) == b.$(f)))
   |                                                  ^^^^^^^^^^^^^^^ checked here, once
   = help: use `f.As[Eq]()`, which gives a `meta.FieldOf[Eq]`
```

The error appears once, for the deriver's author, and never for the deriver's users. The Std derivers of 1.0 are
`Eq`, `Hash`, `Ordered`, `Copy`, `Debug`, `Default` and the two json derivers (§8.15).

## 8.5 Rung 4: constructing types

A **constructed declaration** builds a nominal type from a compile-time description (D-95 principle 2, D-171). Its
name, kind (`struct` or `enum`), generic parameters, visibility and attributes are written in source; its members come
from a constructor:

```zaken
// corpus: parse
@derive(Eq, Debug)
export struct Vec3[T: Numeric] = $(shape.Axes(["x", "y", "z"], T))
```

**When no constructor is needed.** A shape that does not depend on a compile-time value is an ordinary generic type,
checked once:

```zaken
// corpus: accept
export struct Vec[const N: int, T: Numeric] {
    export lanes: T[N]
}
```

**Named fields from a value.** When the field *names* or *count* depend on a value, a constructor builds them:

```zaken
// corpus: accept
// Module geom/shape: upstream of geom (D-35).
import std/meta

/// The members `export x: T, export y: T, …`, one per axis name.
export func Axes(names: str[], t: meta.Type): meta.Code {
    var members = quote struct {}
    for n in names {
        members = quote struct { $(members)  export $(meta.Name(n)): $(t) }
    }
    return members
}
```

```zaken
// corpus: accept
// Module geom.
import geom/shape

@derive(Eq, Debug)
export struct Vec3[T: Numeric] = $(shape.Axes(["x", "y", "z"], T))

extend[T: Numeric] Vec3[T] {
    export func Dot(self, o: Vec3[T]): T { return self.x * o.x + self.y * o.y + self.z * o.z }
}
```

**A struct-of-arrays transform.** The constructor reads another struct's fields and builds one column per field:

```zaken
// corpus: accept
// Module soa (a library).
import std/meta

/// One List column per field of `of`, all in allocator type `a`, plus Len.
export func Columns(of: meta.Type, a: meta.TypeOf[Allocator]): meta.Code fails meta.Error {
    let fields = of.Fields()
    if fields.Len() == 0 { fail meta.Error.At(of, "a struct of arrays needs at least one field") }
    let first = meta.Name(fields[0].Name())
    var members = quote struct {
        export func Len(self): int { return self.$(first).Len() }   // a name reference: checked when materialized
    }
    for f in fields {
        members = quote struct { $(members)  export $(meta.Name(f.Name())): List[$(f.Type()), $(a)] }
    }
    return members
}
```

```zaken
// corpus: accept
// Module sim.
import soa

export struct Particle {
    export x: f32
    export y: f32
    export mass: f32
}

export struct Particles[A: Allocator] = $(soa.Columns(Particle, A))
// zaken expand Particles:
//   export struct Particles[A: Allocator] {
//       export func Len(self): int { return self.x.Len() }
//       export x: List[f32, A]
//       export y: List[f32, A]
//       export mass: List[f32, A]
//   }
```

**A tagged union from a schema.** The schema is data in the repository; the enum is computed from it:

```zaken
// corpus: parse
// Module api. protolite is a library whose Parse and Union run at compile time.
import protolite

const Schema = protolite.Parse(embed("schema/api.proto"), in: meta.Arena)   // a static view, parsed once

@derive(Eq, Debug, json.Serialize)
export enum Message = $(protolite.Union(Schema, "Message"))
// expands to: export enum Message { Login(user: String, token: Token)  Logout  Ping(seq: u64) … }
```

The rules, in plain words:
- **Once per declaration.** The constructor runs once for `Vec3`, never for `Vec3[f32]` and `Vec3[f64]` separately,
  and never per use. `Vec3[f32]` is an ordinary instantiation of a generic type.
- **Parameters are opaque.** Inside `$(…)`, `T` and `A` are handles to the declaration's own parameters. They can be
  placed in member types; asking for their shape (`T.Fields()`, `meta.SizeOf[T]()`, `T == f32`) is ZK0632, because
  there is no `T` yet. A parameter's declared bounds travel with it: `A: Allocator` is a `meta.TypeOf[Allocator]`.
- **Checked at the declaration.** The members are checked once, at the declaration, like hand-written members. An
  error inside them points at the declaration and, through the origin chain, at the constructor's quote line.
- **One identity.** The type is `geom.Vec3`, by name. There is no anonymous `Vec(3, f32)` written in a type position,
  as Zig has: a named declaration gives one identity, one check and one cache key (§8.14 counts this as a loss in
  brevity).
- **What re-runs.** Editing `Axes` re-runs every declaration constructed with it, once each; an output that comes out
  identical stops invalidation there.
  Adding a field to `Particle` re-runs `Columns` for `Particles`, because the constructor recorded `Particle`'s shape.

## 8.6 Rung 5: module splices, or the program is data

A top-level `$(G(args))` in a module emits declarations at that site. A generator can check a string against a schema
and emit typed code for it:

```zaken
// corpus: parse
// Module db. sql is a library.
import sql

const Schema = sql.Parse(embed("db/schema.sql"), in: meta.Arena)

$(sql.Query(Schema, "GetUser", "select id, name from users where id = ?"))
// emits: export func GetUser(change conn: sql.Conn, id: u64): ?GetUserRow fails sql.Error { … }
//        export struct GetUserRow { export id: u64  export name: String }
```

The generator parses the SQL text at compile time with the same parser the library uses at run time, and points into
the literal when something is wrong:

```text
error[ZK0626]: compile-time evaluation failed: unknown column `nmae` in table `users`
  --> src/db/queries.zk:5:44
5 | $(sql.Query(Schema, "GetUser", "select id, nmae from users where id = ?"))
  |                                           ^^^^ did you mean `name`?
  = origin: sql.Query (sql/query.zk:88), at this splice
```

A splice can also turn a whole schema into a module's types and codecs. This is Jai's "the program is data"
capability, with the data a declared input:

```zaken
// corpus: parse
// Module api/types: every message type of the schema, with Eq, Debug and its codec.
import protolite

const Schema = protolite.Parse(embed("schema/api.proto"), in: meta.Arena)

$(protolite.Types(Schema))
```

- **Rung 4 or rung 5.** A constructed declaration keeps each type's name in source, so go-to-definition and importers
  find it without running anything. A module splice decides the *set* of names from the data; its outputs are found by
  running it, and `zaken expand api/types` lists them.
- **Visibility.** Outputs are exported when the quote says `export`. Importers see them like source declarations and
  never run the generator (D-178).
- **Isolation.** A splice sees its module's source-written and derived declarations, never another splice's outputs,
  so splice order cannot be observed.
- **What re-runs.** Editing `schema/api.proto` re-runs `Schema` and then the splices that read it; a generator edit
  re-runs its sites; outputs that come out identical stop invalidation.

## 8.7 Rung 6: collectors

An item registers itself with `@register(R)`; a generator that the root calls collects the registrations of its whole
dependency closure with `meta.Collect[R]()` (D-106, D-177). This replaces linker-section tricks and global
constructors with a typed, cached, deterministic mechanism.

**A CLI command registry.** The library defines the registry type and a generator:

```zaken
// corpus: parse
// Package std/cli (excerpt).
export struct Command {
    export name: str
    export help: str
}

export struct Entry {
    export name: str
    export help: str
    export run: (change Context) => int fails Error
}

/// Emits `export const Commands = Entry[_]{ … }` over every function registered with
/// `@register(cli.Command{…})` in the calling package's closure.
export func Table(in alloc): meta.Code fails meta.Error {
    var entries = List[meta.Expr[Entry]].New(in: alloc)
    for e in meta.Collect[Command]() {
        let cmd = e.Value()!
        let run = e.Decl().AsFunc[(change Context) => int fails Error]()
            ?? fail meta.Error.At(e.Decl(), "a command is `func (change ctx: cli.Context): int fails cli.Error`")
        entries.Push(quote(Entry{name: $(cmd.name), help: $(cmd.help), run: $(run)}))
    }
    return quote { export const Commands = Entry[_]{ $(entries[..]) } }
}
```

Any module of the program, or of a plugin package it depends on, registers a command:

```zaken
// corpus: parse
// Package plug/b, module plug/b/export.
import std/cli

@register(cli.Command{name: "export", help: "Write the data set as CSV"})
export func Export(change ctx: cli.Context): int fails cli.Error { … }
```

The root calls the generator at its own site:

```zaken
// corpus: parse
// Package app, module app/main.
import std/cli

$(cli.Table())

export func Main(args: str[], in alloc): int fails cli.Error {
    return cli.Run(Commands, args, in: alloc)
}
```

- **Scope.** A collection sees the registrations of the *demanding* package's closure: `cli.Table` runs at `app`'s
  splice, so it sees `app` and every package `app` depends on. A library cannot collect over the final program by
  itself; it ships the generator, and the root calls it. That is the stated loss against Jai's message loop (§8.14).
- **Order** is canonical (package, module, item), whatever the build order.
- **Invalidation** (traced step by step in [design/08-interp-meta](design/08-interp-meta.md) §7.15). Adding `Export`
  changes one `collect` section; the splice re-runs once; `Commands` gains an entry; `Main` is re-checked. That is 1
  evaluation and 2 bodies, and no other package is touched. Editing `Export`'s body re-runs nothing but that body.
  Editing its help text re-runs the splice, which changes only `Commands`' data.
- **A plugin table** is the same shape with a different registry type: `@register(plugin.Plugin{…})` on exported
  types, and a generator that emits a constant table of their constructors.
- **Test registration.** `test "name" { … }` blocks are collected by the compiler directly. A library adds its own kind
  of test through a collector whose generator emits `test` blocks:

```zaken
// corpus: parse
// Package prop (a property-testing library), excerpt.
export struct Property {}

/// One `test` block per `@register(prop.Property)` function of the calling package's closure.
export func Suite(in alloc): meta.Code fails meta.Error {
    var tests = quote {}
    for e in meta.Collect[Property]() {
        let check = e.Decl().AsFunc[(change Gen) => bool]()
            ?? fail meta.Error.At(e.Decl(), "a property is `func (change g: prop.Gen): bool`")
        tests = quote { $(tests)  test $(e.Decl().QualifiedName()) { Check($(check)) } }   // Check: exported by prop
    }
    return tests
}
// In the package's tests: `$(prop.Suite())` in a *_test.zk file.
```

## 8.8 Rung 7: checked strings

**Format strings.** `$"…"` is compiler-checked syntax (D-Q12). It needs neither a `const` generic parameter nor a
variadic generic:

```zaken
// corpus: parse
io.Print($"{name} has {count} items\n")          // holes are expressions
io.Print($"{total,7} {ratio:.2}\n")              // width 7; two decimals
let line: fmt.Text = $"{user.id}: {user.name}"   // a value; nothing allocated yet
let owned = String.From(line)                    // allocates here, with the forwarded allocator
```

- `$"…"` is a value of type `fmt.Text`: a lazy formatter that holds a static plan and views of its arguments. It
  allocates nothing until something asks for a `String` (D-Q23).
- A hole is `{expr}`, with an optional alignment (`{expr,7}`) or format spec (`{x:.2}`). Each hole's type must conform
  to `Display`, and its spec must be valid for that type.
- The compiler checks every hole and spec at compile time and lowers the value to one call of a single non-generic Std
  function that takes the static plan and a slice of `any Display`. There is no instance per format string.
- `io.Print` and `io.PrintErr` take a `fmt.Text` (or a `str`) and panic if the write fails (D-32); `io.Out.Write…` is
  the fallible form.

```text
error[ZK0610]: invalid format spec `.2x` for `f64`
  --> src/report.zk:14:24
14 |     io.Print($"{a} {b:.2x}\n")
   |                       ^^^^ `f64` accepts `.N`, `e` and `%`
   = fix (machine-applicable): {b:.2}

error[ZK0610]: unknown name `cuont` in format hole
  --> src/report.zk:15:31
15 |     io.Print($"{name} has {cuont} items\n")
   |                            ^^^^^ did you mean `count`?
```

**Regular expressions** compile at a `const` with the run-time parser, and their tables are frozen into static data:

```zaken
// corpus: parse
const Email = regex.Compile("^[a-z0-9.]+@[a-z0-9.]+$", in: meta.Arena)   // a static view (D-55)

func IsEmail(s: str): bool { return Email.Match(s) }
```

A syntax error in the pattern is ZK0626 with the column inside the literal (`meta.Error.AtLiteral`), exactly as the SQL
example of rung 5 shows. Any library can offer the same experience for its own little languages: a parser written in
Zaken, run at a `const` or a splice, with errors placed in the literal.

## 8.9 Rung 8: the build program

Most packages need only the manifest ([09-modules-build](09-modules-build.md)). A package that compiles C code,
imports headers or produces assets adds a `build.zk`:

```zaken
// corpus: parse
// build.zk
import std/build

export func Build(change b: build.Graph) fails build.Error {
    let sdl = try b.CImport("vendor/SDL3/include/SDL.h", defines: ["SDL_MAIN_HANDLED"], bind: "bind/sdl.toml")
    b.ProvideModule("sdl", sdl)                        // a readable .zk module
    try b.CompileC(["vendor/miniz.c"], flags: ["-O2"])
    b.Link("SDL3")
}
```

- **It declares; it does not do.** The build program is compile-time code with one extra capability: declaring actions
  such as importing headers, compiling C and linking. It returns a build graph, which is cached; the driver runs the
  actions on demand. Zig's split between configuring and making cut `zig build -h` time by 90%.
- **Declared inputs.** It reads files only through `embed` under the manifest's roots, and every path it passes to an
  action must lie under a declared root (`[native]` sources and headers, `embed` roots). It cannot reach the network.
- **Keys.** Every action is keyed by its kind, arguments, declared inputs and the locked tool identity. Header import
  also records the include closure it discovered, including paths that were probed and absent, so a new header that
  would shadow an old one re-runs the import ([design/15-ffi-unsafe](design/15-ffi-unsafe.md) INV-FFI-5, D-181).
- **`CImport`** runs the bundled clang through its AST bridge, then a pure mapping to two generated, readable modules,
  raw and safe; `bind:` names the binding file that drives the safe layer (D-78, D-91). The output can be read,
  diffed and annotated like any module ([20-ffi-unsafe](20-ffi-unsafe.md)).
- **What re-runs.** An unchanged graph with unchanged inputs runs nothing (≤ 5 ms within T6, REQ-INT-9). Editing
  `bind/sdl.toml` regenerates the safe module with no clang run.

## 8.10 Ease: what you see when it goes wrong

Ease is a requirement here, and each part of it is specified and tested (D-180).

**Errors in generated code point at the generator.** Every node of generated code remembers the quote node it came
from. A diagnostic in generated code carries an origin chain: the quote line in the generator, the hole that supplied
the offending value, the generator's call path and the generation site. Suppose `soa.Columns` (rung 4) had prefixed
its column names with `col_` but not the name in `Len`:

```text
error[ZK0653]: the hole `first` names `x`, but `Particles` has no member `x`
  --> .zaken/gen/4c1e…/sim/Particles.zk:2:46
2 |     export func Len(self): int { return self.x.Len() }
  |                                              ^ no member `x` here
  = note: `Particles` has the members `Len`, `col_x`, `col_y`, `col_mass`
  = origin: generated by soa/columns.zk:10 (this quote, in soa.Columns)
  = origin: `x` came from the hole `first` = meta.Name(fields[0].Name()), the field `x` of `sim.Particle`
  = origin: constructed for src/sim/sim.zk:10 `export struct Particles[A: Allocator] = $(soa.Columns(Particle, A))`
```

**`zaken expand` shows the output and why it would re-run.**

```text
$ zaken expand sim.Particles
// generated by soa.Columns (soa/columns.zk:4) for src/sim/sim.zk:10; evaluator 1; steps 1,912 of 10,000,000
// unsafe reached: None
// re-runs when: the fields of sim.Particle change; soa.Columns or a function it calls changes
export struct Particles[A: Allocator] {
    export func Len(self): int { return self.x.Len() }
    export x: List[f32, A]
    export y: List[f32, A]
    export mass: List[f32, A]
}
```

`--json` gives the same data to tools and agents. The files are also on disk under `.zaken/gen/`, with a header naming
the generator, the site and the input hashes.

**Logging.** `meta.Log($"…")` records a line during an evaluation. The log is deterministic, stored with the cached
result and outside its hash, so it never causes a rebuild; it is printed with every compile-time failure, by
`zaken expand <item> --log`, and by `zaken build --comptime-log <pattern>`. A cache hit replays it.

**Stepping.** `zaken expand <item> --debug` re-runs the evaluation under a Debug Adapter Protocol session: breakpoints
in generator source, stepping, locals with `meta` values shown as source (`meta.Type(User)`, a `meta.Code` shown as
formatted Zaken) and the fragment as it is built. Because evaluation is deterministic, stepping backwards is
re-execution to the previous step; nothing is recorded, and nothing is written to the cache.

**Hygiene in plain words** (D-172).
1. A name you write in a quote means what it means **where you wrote the quote**, whatever is in scope where the code
   lands.
2. A name you bind inside a quote (a parameter, a local) is private to the generated code. It cannot capture a user's
   name, and a user's name cannot capture it.
3. The only way to put a new name where the code lands is a `meta.Name` hole in declaration position. A clash there is
   an error (ZK0651).
4. A quote can use only what its module exports, because its code always lands in another module (ZK0656, reported at
   the quote).
5. `Self` is the one name that means "the type where the code lands".

There is no string-pasting anywhere: code is a typed tree from the quote to the checker, and the files on disk are a
view of it (INV-INT-9).

## 8.11 Semantics

### 8.11.1 Hermetic evaluation

- **Declared inputs only.** Compile-time code reads files through `embed` under declared roots, the target and options
  through `build.Target`, `build.Options` and `build.Mode`, declarations through reflection, registrations through
  `meta.Collect`, and constants by name. Nothing else is reachable: no clock, environment, network, undeclared file or
  global state.
- **Recorded reads.** Each read is recorded with the hash of its whole answer (D-175): a type's full shape including
  private fields, its layout when a size was asked for, its properties, its attributes, the conformances asked about
  (present or absent), the MIR of every function executed.
- **Content keys.** A result is keyed by its site, arguments and evaluator version, and stays valid while every
  recorded read gives the same hash. Failures are cached too. Results are shared across machines because the same
  inputs always give the same output.
- **Determinism.** Iteration orders are defined (Std's `Map` iterates in insertion order), addresses are
  deterministic, collections come in canonical order, and an evaluation is single-threaded.

### 8.11.2 `unsafe` reached at compile time

Compile-time evaluation runs without full borrow tracking, for speed (D-58), so it cannot see aliasing errors in
`unsafe` code. The design never relies on it to (R6-1, D-174):
- Every result records whether it reached `unsafe` code: `None`, `Trusted` (only the toolchain's Std) or `User` (any
  other package; only the root and packages in `[unsafe] allow` may contain such code).
- A `User` result is **not used** until the same evaluation has run again under the oracle (Tree Borrows, protectors,
  D-81) on that cache miss. A violation is ZK0621 with the oracle's report; nothing is baked into a constant, a layout
  or `.zki`. The worked example is in [design/08-interp-meta](design/08-interp-meta.md) §7.3. The price is up to 40× the
  evaluation's normal time (**E**), paid once per cache miss.
- A `Trusted` result is used at once; `zaken test --oracle` and the milestone deep run re-run every `Trusted`
  evaluation under the oracle.
- The class is stored with the result, shown by `zaken expand`, answered by `zaken query effects` and listed by
  `zaken audit`.

### 8.11.3 Typed quotes, checked where they are written

A quote is checked once, where it is written, as a generic body whose parameters are its holes (R6-3, D-172). Each
hole's type says what it stands for:

| Hole value | Stands for | Checked at the quote |
| --- | --- | --- |
| `meta.Expr[T]` | an expression of type `T` | yes |
| `meta.Expr[T][]` | a list of them, in an array literal or, applied, as statements | yes |
| `meta.TypeOf[B]` | a type with bounds `B` | yes, against `B` |
| `meta.Type` | a type with no bounds | yes: only operations that need no bound are allowed |
| `meta.FieldOf[B]` / `meta.Field` | a field whose type has bounds `B` / no bounds | yes |
| `meta.Name` as a declaration name | a fresh name | yes |
| `meta.Name` as a reference | a name resolved where the code lands | **when materialized** |
| `meta.Code` | declarations or members, each checked at its own quote | yes |
| a constant | a literal | yes |

Only references through `meta.Name` (as in `Columns`' `Len`) and expressions of unknown type wait until the code is
materialized; their errors then point at the quote line through the origin chain. Std's struct derivers use none of
them. Enum derivers bind payload fields to names in patterns (`quote match { … }`), so their case arms are checked
when materialized; the M4 derive corpus runs every Std deriver over a matrix of enum shapes for that reason.

### 8.11.4 Budgets at cache-miss scale

| Level | Default | Raised by | Error |
| --- | --- | --- | --- |
| One evaluation | 10⁷ steps (≈ 0.2 s, **E**) and 256 MiB | `@budget(steps: …, bytes: …)` at the site, up to 10¹⁰ steps and 4 GiB | ZK0624, with the call path and the hottest loop |
| One package, clean build | 2×10⁸ steps (≈ 4 core-seconds, **E**) | `[comptime] steps = …` in its manifest | ZK0625, with its five largest evaluations |

A step is one executed MIR statement, so steps track time and budgets are exact on every machine (INV-INT-8). The
package budget bounds what a dependency can cost a clean build, and it is visible before anyone builds: the manifest
declares it, the registry shows it, and `zaken query comptime --cold` sums the recorded costs of a build. On the
benchmark workspace, compile-time interpretation is planned at ≈ 5% of `zaken check`'s CPU time and ≈ 1% of a cold
debug build's (**E**, the arithmetic is in [design/08-interp-meta](design/08-interp-meta.md) §7.14). Results are
cached by content, so a clean build of a package version already built on the machine interprets nothing.

### 8.11.5 Bodies are not boundary facts

Compile-time code **executes** the bodies of upstream functions; it never **reads** a body as a fact (D-183).
- An evaluation's dependence on the MIR it ran is a cache key: editing that body re-runs the evaluation (E3b), and an
  unchanged result stops there.
- Reflection exposes declarations and signatures, never bodies. Facts computed from bodies (what a function allocates,
  blocks on or reaches) have no reflection query; declared signature facts (`noalloc`, `no_panic`, D-99) do.
- Everything a signature needs from compile-time code is computed from upstream code only (§8.12), so a module's own
  signatures never wait for its own bodies.

### 8.11.6 Target and option taint

A value computed from the target or the build options carries a taint bit, Target or Options (D-176). Layout queries
such as `meta.SizeOf` count as Target reads, because layouts differ by target. A constant carries the bits of what it
read, and a constructed or generated declaration carries the bits of its evaluation. An Options-tainted value may never
appear in an exported signature, constant or layout; a Target-tainted one may, only in a platform-named module (D-46).
So a package's public interface cannot change with the build by accident.

## 8.12 Compile-time parameters, `const if` and type functions

```zaken
// corpus: parse
export func Dot[const N: int](a: f32[N], b: f32[N]): f32 { … }

const Lanes = build.Target.SimdLanes(f32)             // 4, 8 or 16

export func Sum(xs: f32[]): f32 {
    const if build.Target.Has(.Avx2) { return SumAvx2(xs) } else { return SumPortable(xs) }
}
```

- `const N: int` parameters are generic parameters whose argument is a value. Integers, `bool`, `rune`, `str`, and
  arrays and structs of those are allowed.
- `const if` and `const match` select code by a compile-time condition. **Every arm is type-checked; only the chosen
  arm generates code.** Every arm is checked against the interfaces of every target the package declares (D-Q11); an
  arm that names a declaration absent from a supported target is an error.
- Inside a generic body, `const if` may test only facts known from the signature: bounds, `const` parameters, the
  target and options. It may not reflect on the shape of `T`. That is what keeps generics checked once.
- **Upstream only.** A function evaluated for a signature (a field type, a constant used in a type, a `requires`
  predicate, a constructor, a module splice) and every deriver must be declared upstream of the module that uses it
  (D-35). Rust's procedural macros live in another crate for the same reason. Evaluations demanded by bodies, such as
  `CrcTable` above, may call their own module.

A **type function** returns an existing type, constrained by an interface. It selects a representation; it does not
build one:

```zaken
// corpus: parse
// Zaken proposal (Std)
export interface Storage[T] {
    func Get(self, i: int): T
    func Set(change self, i: int, v: T)
    func Len(self): int
}

// in an upstream module, exported to List's module
export func StorageFor(T: meta.Type, A: meta.Type): meta.Type requires result: Storage[T] {
    return if T == bool { BitStorage[A] } else { DenseStorage[T, A] }
}

// in List's module (D-105: the allocator is a type parameter)
export struct List[T, A: Allocator = mem.Heap] {
    store: $(StorageFor(T, A))       // List's methods use only Storage[T]: checked once
}
```

This replaces C++'s `vector<bool>` specialization and Rust's unstable `specialization`. The choice lives in the owning
package, so coherence holds. A type function runs per type argument when a generic *type* is instantiated
(`List[bool]`), never inside a generic function body, and its result is cached per `(StorageFor, T)`. That is the
difference from a constructor (rung 4): a type function picks among existing types for each instance, behind an
interface bound; a constructor builds one new declaration once.

## 8.13 What is deliberately left out

| Left out | Present in | Why | What covers the need |
| --- | --- | --- | --- |
| Staged generics (reflection inside generic bodies) | Zig, Jai, C++ templates, Buk Meta V2 | Re-checked per instantiation; errors per instance; evaluator work grows with instances × types (D-Q13) | Derivers, constructors and type functions, which run per declaration |
| A compiler message loop that sees and rewrites every declaration | Jai | Makes compilation order observable and invalidation global | Collectors with declared scope; module splices with explicit queries |
| Code transforms of existing bodies (`#modify`, attribute macros) | Jai, Rust, Buk Meta V2 | Hidden semantics; hard to cache; hard to read | Post-1.0 if real cases appear (D-182) |
| Quoted closures (translating lambdas to SQL and the like) | Buk Meta V2 | The most expensive Meta V2 feature | Post-1.0; strings checked at compile time cover the SQL case |
| String insertion (`#insert "…"`, D mixins) | Jai, D | Untyped and unreadable for tools | Typed `quote` |
| Token-stream and expression macros | Rust | Untyped, unsandboxed, slow; caller-scope effects | Generators; `$"…"`, `assert` and `const` cover the common expression cases |
| Compile-time I/O | Jai, Rust procedural macros | Breaks determinism and caching | `embed` and build actions with declared inputs |
| Function-body reflection | Jai, Buk Meta V2 (inspection) | API surface and invalidation cost; bodies are not boundary facts | Post-1.0 (D-182) |
| Anonymous types constructed at a use site | Zig | Identity by use site or global memoization | Named constructed declarations (rung 4) |

## 8.14 Comparison

D-95 sets the goal: as powerful as Jai, more powerful than Zig's comptime, beyond Rust's macros, and easy. The honesty
rule of R6-6 still applies: the comparison is feature by feature, with build-speed cost, and no unqualified win is
claimed. Ratings are interpretation, grounded in [research/06](research/06-ext-meta-types.md) §1; cells marked
"recalled" are not from that report and support no decision. Zaken's column is a design, not a measurement.

**Feature by feature.**

| Feature | Jai | Zig comptime | Rust `macro_rules!` | Rust procedural macros | C++ templates, `constexpr`, C++26 reflection | Zaken | Verdict |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Run ordinary code at compile time | any code through `#run`; FFI disallowed there | ordinary code; no general heap at compile time | none | any Rust, in a separate crate | `constexpr`/`consteval` subset; transient allocation | ordinary Zaken with Std containers and verified `unsafe` | ties Jai, beats Zig and C++ on reach, below procedural macros only on I/O |
| Types as values, reflection | full type info | `@typeInfo` | none (tokens) | syntax only, no types | P2996 `std::meta::info` | declarations, fields, cases, attributes, conformances, layout; no bodies | ties Zig and C++26 on declarations; **loses** to Jai on body reflection |
| Building new types | polymorphic structs, generated code | functions returning `type`; `@Type` without declarations (recalled) | items from tokens | items from tokens | templates; C++26 `define_aggregate` (aggregates) | named constructed declarations with fields, cases, methods, attributes and derives, checked once | beats Zig and C++26 on what can be built; **loses** to Zig on brevity (no anonymous use-site types) |
| Generics and compile-time code | polymorphs checked per instance | duck-typed, checked per instantiation | — | — | per instantiation (concepts help) | checked once against bounds; no staging | wins on errors and build cost; **loses** reflection inside generic bodies |
| Code generation form | strings or `Code` | none beyond types | token patterns, partly hygienic | token streams, unhygienic | templates | typed `quote` checked where written | wins on typing and hygiene; **loses** custom surface syntax |
| Derive | library code over the build loop | comptime functions, no attributes | — | `#[derive]`, bounds on every parameter | none built in | Std functions, field-derived bounds, skip attributes | wins |
| Whole-program registration | the message loop sees everything | `@import("root")` reads the root's declarations (recalled) | none | linker-section crates, platform-specific | static initializers, linker tricks | collectors over the demanding package's closure, cached | beats Zig, Rust and C++; **loses** to Jai (a library cannot collect over the final program) |
| Compile-time I/O | yes | `@embedFile` | none | yes, unsandboxed | `#embed` (C23/C++26) | `embed` under declared roots; build actions | **loses** to Jai and procedural macros, by design |
| Build program | Jai programs drive the compiler | `build.zig`, configure/make split | `build.rs`, unsandboxed | `build.rs` | external tools | `build.zk`, interpreted, sandboxed actions, cached graph | ties Zig; **loses** to Jai's control of compilation |
| Rewriting existing code | `#modify`, the message loop | no | no | attribute macros rewrite the item | no | no | **loses** to Jai and Rust |
| Expression macros with caller scope | `#expand` with backtick access | no | yes | yes | preprocessor | no | **loses** to Jai and Rust |
| Debugging compile-time code | interpreter output; tooling undocumented | `@compileLog` | `cargo expand` | ordinary debugging of the macro crate; `cargo expand` | notoriously poor template errors | origin chains to generator lines, `expand` with the read-set, `meta.Log`, stepping and reverse stepping | wins if DEL-INT-M5-3 passes (M5) |
| Incremental behaviour | whole-program fast compiles; incremental story undocumented | per-declaration memoization; incremental still experimental | expanded on every build | on the critical path; little caching | per translation unit | per declaration, keyed by recorded reads, early cutoff, budgets | wins if E11, E13b and REQ-INT-12 pass (M5) |
| Determinism and sandboxing | low | deterministic, no global comptime state | deterministic | neither | deterministic `constexpr` | hermetic, budgeted, `unsafe` verified | ties Zig and `constexpr`; beats Jai and procedural macros |
| Maturity | closed beta | shipping | shipping | shipping | shipping | a design | **loses** until M5 |

**By dimension.**

| Dimension | Jai | Zig | `macro_rules!` | Procedural macros | C++ | Zaken | Verdict |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Power | very high | high | low–medium | high (syntax only) | medium–high | high: losses on body rewriting, caller-scope macros, compile-time I/O, final-program collection, generic staging | Jai stays ahead; Zaken ≥ Zig and beyond Rust's macros |
| Ease | medium | high for simple cases | medium | low | low–medium | targeted high: one language, ordinary functions, typed holes; two-line registration | a target, tested by ZAB and the flagships |
| Hygiene | low (strings) | n/a (no codegen) | partial | none | n/a | five stated rules, enforced at the quote | wins |
| Debuggability | medium | low–medium | medium | medium | low | origin chains, `expand`, log, stepping | wins if delivered (M5) |
| Build-speed cost | interpreter speed unknown | heavy comptime reported slow (recalled) | low | high (syntax crates on the critical path) | high per translation unit | interpreter ≤ 50× native (REQ-INT-1); per-package budget; generated code counts as front-end lines | a target, gated by REQ-INT-1 and REQ-INT-12 |
| Incremental behaviour | undocumented | fine-grained, experimental | re-expanded | re-run | per translation unit | recorded reads, early cutoff, `collect` sections | wins if E11/E13b pass |

**Where Zaken loses, named.**
1. **A library collecting over the final program.** Jai's message loop lets library code see every declaration of the
   program; a Zaken library ships a generator that the root calls (D-106).
2. **Arbitrary I/O at compile time.** Jai and procedural macros can read anything; Zaken reads declared inputs only.
3. **Custom surface syntax.** Procedural macros parse arbitrary tokens (`html! { <div> }`); Zaken's generators take
   Zaken values, so a little language goes in a string literal, checked at compile time with errors placed inside it.
4. **Rewriting existing declarations and bodies.** Jai's `#modify` and Rust's attribute macros can; Zaken cannot in 1.0.
5. **Expression macros with caller-scope access**, such as a `dbg!` that prints its argument's source text. Zaken has
   `$"…"`, `assert` and `const`, and no user expression macros.
6. **Reflection inside generic bodies.** Zig, Jai and C++ templates can inspect `T` in a generic body; Zaken keeps
   generics checked once (D-Q13).
7. **Anonymous type construction at a use site.** Zig's `Vec(3, f32)` works inline; Zaken needs a named declaration.
8. **Function-body reflection**, which Jai has.
9. **Maturity.** All of the above exist and ship; Zaken's design does not run yet.

What Zaken offers in exchange, if its gates pass: generated code that is checked once, readable on disk and debuggable
at its source; results cached per declaration by recorded reads; and no generator that can make a build
nondeterministic or silently slow.

## 8.15 Milestones and the frozen 1.0 subset

The 1.0 metaprogramming subset is frozen **by name at M3 exit** (R6-5, D-182); the full list is
[design/08-interp-meta](design/08-interp-meta.md) §9.1. Placement:

| Milestone | Delivers |
| --- | --- |
| M1 | The comptime `unsafe` fixture on the toy-IR oracle (R6-1) |
| M2 | `const` evaluation, `const` parameters, `requires`, budgets, two-bit taint, the `unsafe` class, `meta.Arena` |
| M3 | Oracle verification of `User` results; the E5a reflection fixtures; the 1.0 subset frozen |
| M4 | **Minimal reflection and typed `quote` (D-57)**, field-derived bounds, the Std derivers `Eq`, `Hash`, `Ordered`, `Copy`, `Debug` and `Default`, `.zaken/gen`, `zaken expand` with `--log`, origin chains |
| M5 | **Type construction and collectors (D-95)**, module splices, full reflection, the json derivers, `build.zk` and `CImport`, `expand --debug`, the per-package budget measured on the benchmark workspace |
| M6 | `expand` and stepping in the language server and MCP |
| M7 | `std/meta` frozen for the edition |

Post-1.0: body transforms, quoted closures, function-body reflection, member splices inside hand-written type bodies.
Never: staging inside generic bodies, string insertion, compile-time I/O beyond declared inputs.

## 8.16 Cost and invalidation

| Edit | What re-runs |
| --- | --- |
| A field added to `User` (`@derive(Eq, json.Serialize)`) | Two derivers for one declaration; the two emitted conformances are re-checked. Callers of `User.Equals` are not re-checked, because the signature is unchanged. |
| A private field added to a derived type | The same: the derivers recorded the full shape (D-175). |
| A private field added to a type whose size a constant reads | The constant re-runs (it recorded the layout); readers of its value re-check. |
| The body of a generator changed | The generator, once per annotated or constructed declaration, in parallel. Outputs that come out identical stop invalidation. |
| An embedded file changed | The `const` that read it, then whatever depends on that value |
| A build option toggled | Only the evaluations and declarations that read it |
| A registration added or removed | Only the collections of that registry type whose scope contains it; then readers of their output |
| A registrant's body edited | Only that body |
| The body of an ordinary function used at compile time | Only the evaluations that ran it. Such a function always lives upstream of signature-level uses (§8.12). |

Cache keys contain the generator's MIR hash and its callees', the hash of every reflection answer it read, the target
and options it read, the bytes of embedded inputs, the `collect` sub-hashes it read, and the evaluator version. A fact
the generator checked and found absent ("no `json.Skip` attribute") is a dependency too. These are the rules of
rustc's red-green incremental system and Roslyn's incremental generators ([12-performance](12-performance.md) §12.4).

## 8.17 Implementation size

| Component | Size estimate (E) | Notes |
| --- | --- | --- |
| MIR interpreter and oracle | ≈ 15–20K lines (a Miri-class subset) | Shared with the dynamic borrow oracle; an emulated, provenance-tracking heap; a compact value representation and a step counter |
| Reflection, collectors | ≈ 2.5K lines | Read-only views of resolved declarations; answer recording |
| `quote`, holes and materialization | ≈ 3.5K lines, plus quote checking in the type checker | Typed holes are checked by the generic-body checker |
| Derive, construct and splice drivers, build graph | ≈ 2.5K lines | Run per declaration, in parallel |
| `.zaken/gen` writer, `expand`, the debugger front end | ≈ 2.5K lines | Uses the formatter |

These are estimates, not measurements ([design/08-interp-meta](design/08-interp-meta.md) §2 holds the budget). The
point is the order of magnitude: tens of thousands of lines, not Buk's planned Eras 2–4.
