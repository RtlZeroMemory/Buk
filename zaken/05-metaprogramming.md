# 05 — Metaprogramming: Jai parity, disciplined

**Hard requirement (owner): at least Jai level.** This chapter is
written against that bar, item by item.

Source honesty: Jai is closed-source and unreleased; there is no
official manual to cite. Jai facts here come from the community
primer and wiki and long-form practitioner blogs (see *Sources* in
[09-comparison.md](09-comparison.md)). Where Jai behavior is
second-hand, the Zaken design states *our* rule, not a claim about
Jai's internals.

## 1. What "Jai level" means, as a checklist

Jai's metaprogramming reputation rests on five capabilities. Zaken
commits to each, with one explicit strengthening (typed code, §4) and
one explicit hardening (determinism, §6):

| # | Capability | Jai form | Zaken form | Era |
| --- | --- | --- | --- | --- |
| 1 | Run arbitrary code at compile time | `#run` — ordinary functions execute during compilation | any pure fn called from a comptime context; `const X = f()` | E1 |
| 2 | Inspect types and declarations | `Type_Info` structures at comptime | `std.meta`: `fields(T)`, `variants(T)`, `decls(M)`, annotations | E2 |
| 3 | Generate/modify code and types | run-time type construction, `#insert`, modify blocks | `quote`, `type` values, builders (§4–5) | E2–E3 |
| 4 | Drive the compiler | compiler message loop; the build is a program in the language | `build.zaken`; finite action DAG + messages (§7) | E2/E4 |
| 5 | Replace macros/derives/templates entirely | no macro system exists | no macro system exists; derives are std meta functions | E1–E2 |

If a use case is expressible in Jai's model with ordinary code, it
must be expressible in Zaken's. The portfolio in §8 is the acceptance
test: each case ships with a handwritten oracle (Buk's meta-examples
method, [language/meta-examples.md](../language/meta-examples.md))
and generated output must match it.

## 2. Compile-time execution is ordinary execution

```zaken
fn build_crc_table() -> [u32; 256] {          // a normal function
    var table: [u32; 256] = undefined
    for i in 0..<256 { table[i] = poly_step(i as u32) }
    return table
}
const CRC_TABLE = build_crc_table()           // runs now, at compile time
let  also_now   = comptime build_crc_table()  // explicit form, same engine

comptime if target.os == .windows { import std.sys.windows }
```

- No marker on the callee. Any function whose evaluation the
  interpreter can perform purely (no IO, no syscalls, no FFI) is a
  comptime function when called from `const`, a generic argument, a
  `comptime` block, or another comptime evaluation. This is `#run`
  without the sigil, and Zig's `comptime` without a dialect.
- One evaluator, owned once: a MIR interpreter in the compiler with
  logical memory (deterministic addresses, no host pointers). Buk's
  META-EVAL/META-MEMORY split owners are the cautionary tale: Zaken
  has exactly one const-eval, used by constants, generics, reflection
  and optimization folds alike.
- Budgets (steps, memory, expansion size) are **located diagnostics**,
  never silent fallbacks to runtime. "Too much comptime" is an error
  with the call chain, not a slower build mystery.
- Compile-time `panic`/`fail` produces a diagnostic with the comptime
  stack and the offending values. `comptime require(cond, msg)` in a
  generic body is the constraint language ([03-language.md](03-language.md) §6):
  readable because it *is* the language.

## 3. Reflection without macros

```zaken
import std.meta

pub fn derive_eq(T: type) -> type {           // returns an impl witness; library code!
    comptime for f in meta.fields(T) {
        require(meta.implements(f.type, Eq), "field {} of {} is not Eq", f.name, T)
    }
    return EqImpl(T)                            // typed construction (§4)
}
impl Eq for Point = derive_eq(Point)
```

- `std.meta` exposes stable, versioned shapes: fields (name, type,
  offset policy, annotations), enum variants, function signatures,
  module declarations, source locations. Stability is contractual:
  `meta` mirrors the *checked* program, never parser trivia.
- Derives — `Eq`, `Hash`, `Ord`, `Display`, `Debug`, JSON, binary
  codecs, CLI parsing, test discovery — are ordinary std functions
  over this API. Buk's compiler-known derives (`@derive`) are retired
  by this move (its own META-DERIVE slice planned the same). An agent
  can read, fork and debug a derive; nobody debugs a compiler builtin.
- Annotations are comptime values attached to declarations
  (`@json.rename("user_name")` where `@json.rename` is a const
  struct), read back through `meta`, type-checked like anything else.
  No attribute mini-language.

## 4. Typed code construction: `quote` and splice

Zaken's strengthening over Jai's text-level insertion: generated code
is *typed construction*, checked at the construction site with origin
spans into both generator and generated code.

```zaken
fn accessors(T: type) -> meta.Code {
    var out = meta.Code.empty
    comptime for f in meta.fields(T) {
        out.add(quote {
            pub fn $(f.name)(self) -> $(f.type) { return self.$(f.name) }
        })
    }
    return out
}
```

- `$(expr)` is the one and only splice form (Buk overloads `$` three
  ways; Zaken spends it once). Spliced identifiers are *values*
  (names, types, code), not text.
- Hygiene: quoted code resolves names at its definition site by
  default; capturing the use site's scope requires one explicit form
  (`quote(in: scope) { … }`). Accidental capture — the classic macro
  bug class — is unrepresentable.
- Every generated node keeps an origin chain. Errors inside generated
  code point at the generated line *and* the generator line;
  `zaken expand` prints the expansion as ordinary Zaken an agent can
  read, diff and check in as a golden file.
- `[E3]` transforms: functions taking `meta.Code` of a declaration to
  `meta.Code` (instrumentation, logging wrappers, RPC stubs), with
  the final result fully re-checked — borrowed (Jai modify blocks,
  Buk META-TRANSFORM) but bounded: transforms see checked structure,
  not tokens.

## 5. Computed types

Types are comptime values, so generic *construction* is code:

```zaken
const PairTable = make_table(row: Point, key: .x)   // a struct built by a builder
type  Vec3 = tuple_type(f32, 3)                     // library function, not syntax
```

A `meta.TypeBuilder` (add field, add variant, set layout policy)
finalizes into a nominal type with a generated, readable name.
Computed types appear in `.zki` by their final shape; another package
never has to re-run the builder to know the layout.

## 6. Determinism, caching, and the one IO exception

Jai grants `#run` broad power; Zaken keeps the power and fences the
ambient parts, because agent-era builds must be reproducible:

- The evaluator is pure. No comptime globals: a comptime call has one
  immutable result per distinct input (inputs are values, types and
  *declared* file contents).
- File inputs are declared (`const SCHEMA = meta.embed("schema.json")`)
  and recorded as build dependencies; cycles are located diagnostics.
  Undeclared IO in comptime does not exist.
- Expansions are cached on (function identity, canonical input hash).
  Two compilations of the same tree produce byte-identical expansions;
  `zaken expand --check` is a CI gate when a project wants it.
- The single ambient-IO site is `build.zaken` (§7), and using it tags
  artifacts non-hermetic. Hermetic packages stay the default.

## 7. Driving the compiler: `build.zaken` without a fixpoint loop

Jai's killer feature is the build *being* a program that exchanges
messages with the compiler (parsed / typechecked / complete), adding
work as compilation proceeds. Zaken keeps the capability and changes
the control shape for cacheability:

```zaken
// build.zaken — an ordinary Zaken program, run by the driver
import std.build

pub fn build(b: build.Graph) {
    const gen = b.action(run: "tools/gen_proto.zaken",
                         inputs: ["api.proto"], outputs: ["gen/api.zaken"])
    b.library("app", sources: ["src/"], after: [gen])
    b.on(.typechecked, "app") |facts| check_no_unbounded_alloc(facts)
}
```

- The graph is finite and declared: actions with inputs/outputs,
  libraries, tests, message subscriptions. Same expressive reach as
  an imperative loop for every portfolio case in §8, but the driver
  can hash, cache, parallelize and *explain* it (`zaken build --why`).
- Message handlers receive the same facts structures as the facts
  API ([08-compiler.md](08-compiler.md)): one vocabulary for build
  logic, lints and agents.
- `build.zaken` is `[E2]` for actions, `[E4]` for treaty-driven FFI
  wrapper generation (Buk's SmartFFI ambition, staged honestly).

## 8. The parity portfolio (acceptance)

Each case: handwritten oracle + generator + golden expansion test.

1. **Freeze data:** parse a JSON/CSV asset at compile time into typed
   static tables (Jai's canonical `#run` demo).
2. **Derives:** `Eq/Hash/Display/JSON` over arbitrary user structs
   with no macros and bespoke-eq override points.
3. **Computed record types:** row types from a schema value; a
   register map from a table (embedded-style codegen without a DSL).
4. **Registries:** collect all `@test`, `@route`, `@command`
   declarations across a package into a dispatch table — package
   reflection, no link-time magic.
5. **Validation DSLs:** comptime-checked format strings, SQL-ish
   builders, state machines — invalid programs fail with domain
   messages written by the library author.
6. **Build actions:** code generation steps, asset baking, fact-gated
   release checks — inside `build.zaken`, cached.

If any case needs a compiler builtin, the design has failed its own
test and goes back. That rule is what "Jai level" buys at its best:
the language gets *smaller* as libraries get stronger.

## 9. Risks, named now

Meta × incremental × `.zki` capsules is the multiplier that hurt Buk
planning ([01-diagnosis.md](01-diagnosis.md)). Mitigations are
structural: expansions keyed by canonical input hash; `.zki` ships
*final shapes plus verified generic capsules*, never re-runs user
builders implicitly; an E0 prototype (parser + checker + evaluator
slice) must demonstrate incremental re-expansion bounds before Era 2
opens. Interpreter speed is the second risk: if the MIR interpreter
cannot hit the Era 2 budget on the portfolio, the escape is a
comptime bytecode JIT — an implementation change, not a language one,
because semantics were defined on values, not on the interpreter.
