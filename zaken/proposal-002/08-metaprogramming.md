# 8. Metaprogramming

**Decision.** There is one compile-time language, and it is Zaken. Ordinary
functions run at compile time in a deterministic, hermetic, budgeted
interpreter. Programs use it through four parts:
- **Typed reflection** over declarations.
- **Typed code values**: `quote` produces them and `$( )` splices them in.
- **Two declared generation points.** `@derive(...)` on a type, and a top-level
  `$(…)` splice in a module, such as `$(sql.Query(Schema, "GetUser", "..."))`.
- **A build program** written in Zaken, which can also generate modules, such as
  C bindings.

Generic bodies are never staged or re-elaborated per instantiation. They stay
checked once, against their bounds. Generated code is ordinary code, checked
once. It is written to disk where people and agents can read it.

This is "Model B" of [research/06-ext-meta-types.md](research/06-ext-meta-types.md)
§2. Compared with Buk's Meta V2 it removes staged generics, body transforms and
quoted closures. It keeps typed reflection, `quote`/`$`, hermetic inputs, step
budgets and `expand`.

Status: Zaken proposal. Buk's own metaprogramming is about 1,400 lines of
design of which scalar `const` and four compiler-known derives run
([01-buk-assessment](01-buk-assessment.md) §1.4). Zaken's metaprogramming
arrives in steps ([16-roadmap](16-roadmap.md)): Phase 2a (M2) brings scalar
`const`, `const` parameters and `requires`; Phase 3 (M4) brings minimal
reflection and `quote`, enough for basic derive, so `@derive(Eq, Hash, Copy,
Debug)` is Std code from the start; Phase 4 (M5) adds module splices, the JSON
deriver and the build program (D-57).

## 8.1 Comparison

| System | Mechanism | Power | Ease | Safety | What tools see | Incremental cost |
| --- | --- | --- | --- | --- | --- | --- |
| Jai | `#run` interpreter, `#insert` strings or code, `#modify`, polymorphic procedures checked per instance, build programs with a compiler message loop | very high | medium | low–medium (strings; compile-time I/O allowed) | generated strings are not addressable | unknown (closed beta) |
| Zig | types as values, `comptime` parameters, `@typeInfo`/`@Type`, lazy analysis | high | high for simple cases | deterministic, no global comptime state | generic errors only where reached; no declared interfaces (issue #1268 closed) | fine-grained but experimental |
| Rust | `const fn` (limited) plus procedural macros over token streams in a separate crate | high (syntax only) | low | low (unsandboxed, may loop) | macro-expansion server | high (proc macros on the critical path) |
| C++26 | static reflection (P2996) with `consteval` and splices; generation narrow | medium–high | low–medium | high | medium | per translation unit |
| Swift | macros as separate sandboxed programs over syntax trees | medium–high | medium | high | expansion view | process spawn |
| C# | incremental source generators (additive) | medium | medium | high | generated files | designed for the IDE |
| Mojo | compile-time parameters, `comptime if`/`for`, checked before instantiation | medium–high | high | high | high | good |
| Buk Meta V2 (design) | functions with `const`, `$`, `quote`; staged generics; derive and transform; build actions | high | medium | high | high by design | staged generics re-checked per instance |
| **Zaken** | **one language; reflection; quote/splice; derive and module splices only; build program** | **high** | **high** | **high (hermetic, budgeted)** | **real files** | **per declaration, content-hashed** |

The systems that score well on both safety and incremental cost (Mojo, Carbon,
C#, Rust's `const`) keep generic checking separate from code generation and
keep generation additive. Zaken follows them, and adds Jai's "the
meta-language is the language" and Zig's reflection over types as values.

## 8.2 Compile-time evaluation

```zaken
// Zaken proposal
func MakeCrcTable(): [256]u32 {
    var table = [256]u32{}
    for i in 0..256 {
        var c = u32(i)
        for _ in 0..8 { c = if c & 1 != 0 { 0xEDB88320 ^ (c >> 1) } else { c >> 1 } }
        table[i] = c
    }
    return table
}

const CrcTable = MakeCrcTable()              // runs at compile time; the same function also runs at run time
const Logo: []byte = embed("assets/logo.png")
const assert(meta.SizeOf[Packet]() <= 64, "Packet must fit one cache line")
```

- **What runs.** Any function whose inputs are known at compile time can be
  evaluated by `const`. User compile-time code may not:
  - contain `unsafe` blocks or call `extern` functions;
  - read clocks, the environment or the network;
  - spawn tasks.

  Std's trusted `unsafe` code (containers, allocators) does run at compile
  time. It runs on the interpreter's emulated, provenance-tracking heap, the
  same heap the dynamic borrow oracle uses, so a `List` built at compile time
  behaves as it does at run time.
- **Upstream only.** A function evaluated to produce a signature, a field type,
  a constant used in a type or a `requires` predicate, and every generator,
  deriver or type function a module uses, must be declared in an *upstream*
  module, never in the module that uses it. This is Rust's rule that procedural
  macros live in another crate. It keeps a module's own signatures computable
  without checking that module's bodies first. The rule does not cover
  `CrcTable` above, whose value is not used in a type.

  `embed(path)` reads files, but only under input roots declared in the
  manifest, and the bytes become part of the cache key.
- **Determinism.** Iteration orders are defined: Std's `Map` iterates in
  insertion order. No compile-time global state survives between evaluations.
  The same inputs always give the same output, so results can be cached and
  shared across machines.
- **Budgets.** Each evaluation has a step budget, counting loop back-edges and
  calls; the default is 10⁷ steps. It also has a memory budget (default 256
  MiB). `@budget(steps: …)` raises the step budget at one site. Exceeding a
  budget is a compile error that names the evaluation and its call path.
- **Failures.** A compile-time function that fails or panics produces a
  compile error at the `const` site. The error shows the failure value and the
  compile-time trace.
- **The evaluator** interprets the compiler's MIR, the same IR the borrow
  checker reads ([11-compiler](11-compiler.md)). The same interpreter, run in a
  checking mode, is the dynamic oracle that tests the borrow checker
  ([04-memory](04-memory.md) §4.13). One component serves two purposes. For
  speed, compile-time evaluation runs without full borrow tracking; the tests
  run it in oracle mode, so compile-time code is checked too (D-58).
- **Layouts.** `meta.SizeOf` and every other layout the evaluator needs come
  from `zaken_sema::layout`, the one layout producer, which also feeds the
  `.zki` layout section and code generation (D-56).

## 8.3 Compile-time parameters and `const if`

```zaken
// Zaken proposal
export func Dot[const N: int](a: [N]f32, b: [N]f32): f32 { … }

const Lanes = build.Target.SimdLanes(f32)             // 4, 8 or 16

export func Sum(xs: []f32): f32 {
    const if build.Target.Has(.Avx2) { return SumAvx2(xs) } else { return SumPortable(xs) }
}
```

- `const N: int` parameters are generic parameters whose argument is a value.
  Integers, `bool`, `rune`, `str`, and arrays and structs of those are allowed.
- `const if` and `const match` select code by a compile-time condition. **Every
  arm is type-checked; only the chosen arm generates code.** Every arm is checked against the interfaces of **every target the package declares support for**; Std ships its platform modules' interfaces for all supported targets, so this needs no other toolchain. An arm that names a declaration absent from a supported target is an error.
- Inside a generic body, `const if` may test only facts known from the
  signature: bounds, `const` parameters, target and build options. It may not
  reflect on the shape of `T`. That restriction is what keeps generics checked
  once. The ban on reflection applies to generic *function* bodies; type
  functions (§8.4) run per type argument when a generic *type* is instantiated.
- **Target-tainted values.** A value computed from `build.Target` or
  `build.Options` is tainted. One derived from `build.Options` may never appear
  in an exported signature, constant or layout. One derived from
  `build.Target` may, but only in a platform-named module (D-46). So a
  package's public interface does not change with the build target by
  accident.

## 8.4 Type functions

A **type function** is a compile-time function that returns a type, and its
result is constrained by an interface. It is the one bridge from compile-time
computation to data representation:

```zaken
// Zaken proposal (Std)
export interface Storage[T] {
    func Get(self, i: int): T
    func Set(change self, i: int, v: T)
    func Len(self): int
}

// in an upstream module (§8.2), exported to List's module
export func StorageFor(T: meta.Type): meta.Type requires result: Storage[T] {
    return if T == bool { BitStorage } else { DenseStorage[T] }
}

// in List's module
export struct List[T] {
    store: $(StorageFor(T))          // List's methods use only Storage[T]: checked once
}
```

This replaces C++'s `vector<bool>` specialization and Rust's unstable
`specialization`. The choice is closed: it lives in the owning package, so no
other package can override it and coherence holds. A type function is
evaluated per type argument when a generic *type* is instantiated (`List[bool]`),
never inside a generic function body, and its result is cached per
`(StorageFor, T)`. The bound on the result is spelled `requires result:
Storage[T]`. Like every function that shapes a type, `StorageFor` lives in an
upstream module (§8.2).

## 8.5 Generators: `@derive` and module splices

**Reflection.** Inside compile-time code, declarations are values:
- `meta.Type`, `meta.Decl`, `meta.Field`, `meta.Case`, `meta.Func`;
- queries such as `t.Fields()`, `t.Cases()`, `f.Name()`, `f.Type()`,
  `f.Attribute[json.Name]()`, `t.Implements(Eq)`, `meta.SizeOf[T]()`.

Function bodies are not inspectable in 1.0. `meta.Module().Decls()` sees the
module's source-written and derived declarations, never the outputs of
splices, so no splice can observe another.

Every generator, deriver and type function is declared in an upstream module
(§8.2). A module never runs code it is still compiling.

**Code values.** `quote { declarations }` and `quote(expression)` build typed
code fragments. `$(expr)` splices a compile-time value inside a quote: a type, a
name, a fragment or a constant. Names in a quote resolve where the quote is
written (hygiene). Code is never a string.

**Attributes** are typed constants: `@json.Name("user_id")` is a value of the
struct `json.Name` defined in Std's `json` module. Generators read them through
reflection.

**Generation point 1: `@derive`.** An interface names the generator that
derives it. `@derive(I)` on a type runs that generator once for that type
declaration. The generator returns the conformance. The compiler reserves the
conformance head before running it, then checks the emitted body like
handwritten code. An interface with a `@deriver` may declare associated types
and constants only with defaults, so the signature phase never has to run a
deriver to learn them (D-42).

```zaken
// Zaken proposal (Std): the Eq deriver
@deriver(DeriveEq)
export interface Eq {
    func Equals(self, other: Self): bool
}

func DeriveEq(target: meta.Decl): meta.Code fails meta.Error {
    var checks = List[meta.Code].New()
    for f in target.Fields() {
        checks.Push(quote(self.$(f.Name()) == other.$(f.Name())))
    }
    return quote {
        extend $(target.Type()): Eq {
            func Equals(self, other: Self): bool { return $(meta.AllOf(checks)) }
        }
    }
}

// Use
@derive(Eq, Hash, Debug, json.Serialize)
export struct User {
    id: u64
    @json.Name("user_name") name: String
    @json.Skip session: Token
}
```

For a generic type (`@derive(Eq) struct Box[T]`), the generator runs once over
the generic declaration. It emits `extend[T: Eq] Box[T]: Eq`, where the bound
comes from a fixed fieldwise rule. The output is an ordinary checked generic
conformance.

**Generation point 2: module splices.** A top-level `$(Generator(args))` in a
module emits declarations once at that site:

```zaken
// Zaken proposal
const Schema = sql.Parse(embed("db/schema.sql"))
$(sql.Query(Schema, "GetUser", "select id, name from users where id = ?"))
// emits: export func GetUser(change conn: sql.Conn, id: u64): ?UserRow fails sql.Error { … }
```

**That is all.** No generator can add code inside a function body, change
another declaration or run per generic instantiation. A module's set of
producers is visible right after parsing, because they are syntactic. The
compiler therefore never waits for an unknown generator before it can list a
module's declarations. That removes Buk's generation-order law.

## 8.6 Hard cases

| # | Case | How Zaken does it |
| --- | --- | --- |
| 1 | Derive Eq, Hash, Debug, serialization | `@derive(...)`; generators in Std (§8.5) |
| 2 | Format string checked at compile time | `$"…"` interpolation. The compiler checks every hole and format spec at compile time and lowers the value to one non-generic call (§8.6a) |
| 3 | Lookup table | `const CrcTable = MakeCrcTable()` |
| 4 | Embedded file | `const Logo = embed("assets/logo.png")`; the root is declared in the manifest |
| 5 | SIMD width by target | `const Lanes = build.Target.SimdLanes(f32)`; `simd.Vec[f32, Lanes]` |
| 6 | Specialized container representation | A type function (§8.4) |
| 7 | C bindings from a header | The build program calls `b.CImport("vendor/sdl.h")`, which writes a real `sdl.zk` module under `.zaken/gen/` (§8.7) |
| 8 | Regex validated at compile time | `const Email = regex.Compile("^[a-z0-9.]+@[a-z0-9.]+$")`, using the runtime parser at compile time; its tables are frozen into static data |
| 9 | SQL checked against a schema | A module splice (§8.5) |
| 10 | Custom compile-time diagnostic | `const assert(cond, "message")`, or a generator failing with `meta.Error.At(field, "…")`, which points at the field |
| 11 | Build configuration in code | `build.Mode`, `build.Target.Os`, `build.Options.Tracing` are typed constants; reading one records a dependency |
| 12 | Registries (tests, commands, plugins) | `test "name" { … }` blocks are collected by the compiler. Other registries use a module splice that queries `meta.Module().Decls().WithAttribute[cli.Command]()`; it sees source-written and derived declarations, and its result is keyed by their names and attributes |
| 13 | Agent inspection of generated code | `.zaken/gen/<hash>/…zk` files with origin headers; `zaken expand User --json` (§8.8) |

## 8.6a Format checking in full

Formatted output is the compile-time check programs meet most often. Zaken
does it without a `const` generic parameter or a variadic generic:

```zaken
// Zaken proposal
io.Print($"{name} has {count} items\n")          // holes are expressions
io.Print($"{total,7} {ratio:.2}\n")              // width 7; two decimals
let line: fmt.Text = $"{user.id}: {user.name}"   // a value; nothing allocated yet
let owned = String.From(line)                    // allocates here, with the forwarded allocator
```

- `$"…"` is a value of type `fmt.Text`: a lazy formatter that holds a static
  plan and views of its arguments. It allocates nothing until something asks
  for a `String`.
- A hole is `{expr}`, with an optional alignment (`{expr,7}`) or format spec
  (`{x:.2}`). Each hole's type must conform to `Display`, and its spec must be
  valid for that type.
- The compiler parses the literal and checks every hole and spec at compile
  time. It lowers the value to one call of a single non-generic Std function
  that takes the static plan and a slice of `any Display`. There is no
  instance per format string, and no `const` generic parameter is involved.
- `io.Print` and `io.PrintErr` take a `fmt.Text` (or a `str`), write it to
  stdout or stderr, and panic if the write fails. `io.Out.Write…` is the
  fallible form for programs that handle a closed pipe.

```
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

## 8.7 The build program

Most packages need only the manifest ([09-modules-build](09-modules-build.md)).
A package that compiles C code, generates bindings or produces assets adds a
`build.zk`:

```zaken
// Zaken proposal — build.zk
import std/build

export func Build(change b: build.Graph) fails build.Error {
    let sdl = try b.CImport("vendor/SDL3/include/SDL.h", defines: ["SDL_MAIN_HANDLED"])
    b.ProvideModule("sdl", sdl)                        // a readable .zk module
    try b.CompileC(["vendor/miniz.c"], flags: ["-O2"])
    b.Link("SDL3")
}
```

- The build program is compile-time code with one extra capability: it
  declares actions such as compiling C, importing headers and linking. Every
  action's inputs are content-hashed and its tools are version-locked.
- It cannot reach the network, and it cannot read files outside its declared
  inputs.
- It returns a build graph, which is cached. It does not perform the work
  itself, so a build reruns only the changed actions. Zig's split between
  configuring and making cut `zig build -h` time by 90%.
- `CImport` is a compiler-supplied tool, not code running in the interpreter.
  Its output is an ordinary Zaken module that can be read, diffed and
  annotated.

## 8.8 What tools and agents see

1. Every generator output is formatted source in `.zaken/gen/<content-hash>/`.
   Each file has a header that names the generator, the target declaration and
   the input hashes.
2. `zaken expand <item> [--json]` prints the expanded declarations, the value
   that chose each `const if` arm, and origin spans.
3. A diagnostic inside generated code points at both the generated span and the
   `@derive` or splice site that produced it.
4. The compiler never re-parses the rendered text; the files are a view of the
   typed code. Buk's design makes the same promise.

Agents can therefore read generated code like any other file. This is the main
practical difference from Jai's `#insert` strings and Rust's procedural macros.

## 8.9 What is deliberately left out

| Left out | Present in | Why | What covers the need |
| --- | --- | --- | --- |
| Staged generics (reflection inside generic bodies) | Buk Meta V2, Zig, Jai | Re-checked per instantiation; errors per instance; evaluator work grows with instances × types | Generators and type functions |
| A compiler message loop that sees and rewrites every declaration | Jai | Makes compilation order observable and invalidation global | Module splices with explicit queries |
| Code transforms of existing bodies (`@transform`, `#modify`) | Buk Meta V2, Jai | Hidden semantics; hard to cache; hard to read | Deferred. A future version may add it if real cases appear. |
| Quoted closures (translating lambdas to SQL and the like) | Buk Meta V2 | The most expensive Meta V2 feature | Deferred |
| String insertion (`#insert "…"`, D mixins) | Jai, D | Untyped and unreadable for tools | Typed `quote` |
| Token-stream macros | Rust | Untyped, unsandboxed, slow | Generators |
| Compile-time I/O | Jai | Breaks determinism and caching | `embed` and build actions with declared inputs |
| Function-body reflection | Buk Meta V2 (inspection) | API surface and invalidation cost | Deferred; C++26 also started without code injection |

**What Jai can do that Zaken cannot.** Jai can rewrite or reject any
declaration from a build program that sees the whole compilation, and can
generate code from strings anywhere. Zaken trades that for:
- results that are cached per declaration;
- generated code that can be read;
- generics checked once.

Zaken 1.0 has no staging. Derive, module splices, type functions and `const` cover the cases in §8.6; reflection inside generic bodies is not part of 1.0 and is not planned (the decision record, [17](17-open-questions.md) D-Q13).
## 8.10 Cost and invalidation

| Edit | What re-runs |
| --- | --- |
| A field added to `User` (`@derive(Eq, json.Serialize)`) | Two generators for one declaration; the two emitted conformances are re-checked. Callers of `User.Equals` are not re-checked, because the signature is unchanged. |
| The body of a generator changed | The generator, once per annotated declaration, in parallel. Outputs that come out identical stop invalidation there. |
| An embedded file changed | The `const` that read it, then whatever depends on that value |
| A build option toggled | Only the declarations that read it, because reads are recorded |
| The body of an ordinary function used at compile time | Only the evaluations that called it. Such a function always lives upstream of its users (§8.2), so editing it never forces its own module's signatures to be recomputed before that module's bodies are checked. |

Cache keys contain:
- the generator's MIR body hash and those of its callees;
- the reflection facts it read, with each fact hashed;
- the target and the options it read;
- the bytes of embedded inputs;
- the evaluator version.

A fact the generator checked and found absent ("no `json.Skip` attribute") is
recorded as a dependency too. Evaluation results, failures included, are cached
under the same keys. These are the rules of rustc's red-green incremental
system and Roslyn's incremental generators
([12-performance](12-performance.md) §12.4).

## 8.11 Implementation requirements

| Component | Size estimate | Notes |
| --- | --- | --- |
| MIR interpreter | ≈15–25K lines (a Miri-class subset) | Shared with the dynamic borrow oracle; an emulated, provenance-tracking heap so Std's trusted `unsafe` code can run; a compact value representation and a step counter |
| Reflection tables | ≈2K lines | Read-only views of the resolved declarations |
| `quote` and splice | ≈3–4K lines | Produces typed AST fragments that enter type checking like source |
| Derive and module-splice drivers | ≈1–2K lines | Run per declaration, in parallel |
| Build-graph runner and `CImport` | ≈5K lines plus a C header parser (libclang or a vendored parser) | `CImport` may start as a libclang-based tool |
| `.zaken/gen` writer and `expand` | ≈1K lines | Uses the formatter |

These are estimates, not measurements. The point is the order of magnitude:
tens of thousands of lines, not Buk's planned Eras 2–4.
