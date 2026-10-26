# 06: Metaprogramming and type system for Zaken (external research, decision report)

Date: 2026-10-26. Author: research agent (Opus 5.5), for the Zaken coordinator.

**Scope.** Zaken is a simpler derivative of Buk. The owner has three goals:

1. Metaprogramming at Jai level or better, easy to use, without copying Zig comptime or Jai.
2. A small, descriptive type system.
3. Extremely fast builds.

This report compares 14 external systems plus Buk's accepted Meta V2 design. It develops two candidate models against twelve hard cases and recommends one. It then specifies a minimal type core and gives build-speed rules.

**Evidence conventions.**
- `[Sn]` cites a source opened this session (list at the end).
- **[recalled, unverified]** marks claims from memory.
- **[interpretation]** and **[speculation]** mark my own reasoning.
- Jai has no public documentation. Every Jai claim comes from community material (*The Way to Jai*, the Jai Community Library wiki, 2015 demo notes) and refers to a closed beta.

Buk references are to `F:\Buk\language\metaprogramming.md` (Meta V2, "accepted design, not a claim that the examples execute today"), `meta-examples.md`, `generics-interfaces.md`, `types.md` and `roadmap\meta-architecture-freeze.md`.

---

## 0. Executive answer

1. **Generics: definition-checked, not duck-typed.**
   - A generic body is type-checked once, against its interface bounds. Instantiation only substitutes and generates code.
   - Precedent: Carbon checked generics ("clearer and earlier error messages", "fast builds, particularly development builds" [S16]), Mojo ("fully type-checks the function without instantiation" [S14]) and Go type sets [S18].
   - This rules out the Zig/Jai/C++ template model, where errors appear only per use [S3][S30] and interfaces were declined [S22].
2. **Compile-time execution: one language, without a separate macro language or process.**
   - Ordinary Zaken functions run in a deterministic, budgeted, hermetic evaluator, the same idea as Buk Meta V2, Zig and Jai `#run`.
   - There are no proc-macro crates (Rust [S6]), external plugin processes (Swift [S12]) or Roslyn-style generators (C# [S8]).
3. **Code generation: allowed only at declared, per-declaration points, never inside generic bodies.**
   - Generators are `@derive(G)` on a type, a module-level `$G(...)` declaration splice, and `const` values (data only).
   - They emit typed declarations through `quote`/`$`, never strings.
   - Each generator runs once per target declaration, not once per generic instantiation. Its output is ordinary code that is checked once.
   - This is the main simplification of Buk. Buk's *staged generics*, where `const for`/`$` sit inside generic bodies and are re-checked per instance, are cut. They break "check once, cache by content" and multiply evaluator work by the instantiation count.
4. **Compile-time branching inside generic bodies is limited to signature-known facts.** These are interface bounds, `const` parameters, and target/config constants. All arms are checked under their refinements. Per-type representation choices, such as bit-packed `bool`, go through compile-time *type functions* whose result is constrained by an interface. That keeps the body checked.
5. **The type core is small.** It has:
   - structs, enums (tagged unions), tuples, fixed arrays, views/slices and Buk's ownership modes;
   - nominal interfaces with associated types and consts, static members and default methods;
   - explicit `dyn I` existentials;
   - `Option[T]`, with `?T` sugar under consideration;
   - fixed-width integers that trap on overflow in all builds, with explicit wrapping and saturating operators;
   - no implicit numeric conversion;
   - local-only inference.

   It omits higher-kinded types, variance, inheritance, overloading, specialization/SFINAE and blanket impls beyond a simple coherence rule.
6. **Build speed is a property of the design.** The levers:
   - bodies checked once;
   - a content-hash cache key for every compile-time evaluation, covering body hash, arguments, target, profile and the bytes of declared inputs;
   - early cutoff on output equality (rustc red-green [S27], Roslyn step equality [S8]);
   - instantiation deduplication;
   - an *optional* shape-shared or dictionary mode for debug builds (Go [S15]). Swift shows what fully dynamic generics cost [S20][S21, search snippet].

---

## 1. Metaprogramming comparison matrix

**Columns.**
- **Power** is what can be generated or inspected.
- **Ease** is the learning curve and the number of concepts.
- **Safety** covers termination, determinism and hermeticity.
- **Tooling** is how an IDE or agent sees the output.
- **Incr. cost** is the effect on incremental builds.
- **Impl. cost** is how hard the system is for the compiler team.

**Ratings.** H/M/L are my interpretation, grounded in the cited facts.

| System | Mechanism (fact) | Power | Ease | Safety | Tooling | Incr. cost | Impl. cost |
|---|---|---|---|---|---|---|---|
| **Jai** (community docs, closed beta) | `#run` executes in a bytecode interpreter [S2][S31]. `#insert` inserts a string or `Code` [S31]. `#expand` macros can reach caller scope with backticks [S32]. `#modify` runs per resolved call and can rewrite or reject polymorph types [S32]. `$T` polymorphs are copied per type and checked per instance [S30]. Build scripts are Jai programs driving a workspace and message loop (`.TYPECHECKED`, `add_build_string`) [S2][S29]. | H (whole-program inspection and injection after typecheck) | M (few concepts, but string inserts and message-loop ordering) | L–M (`#run` can print; FFI is disallowed during `#run` [S31]; budgets undocumented) | L (generated strings are not addressable artifacts) [interpretation] | L–M (compile speed is a stated goal: "1M lines … <1s"; 250k lines/s on x64 [S34]; incremental story undocumented) | M |
| **Zig** | Types are values. Generics are functions returning `type` [S23][S24]. `@typeInfo` reflects and `@Type` reifies, with partial coverage noted [S24]. Analysis is lazy and per unit; errors appear only when reachable [S3][S28]. | H | H for simple cases | M (deterministic, no side effects; backward-branch counting [S3]; global mutable comptime state "will never be an intended feature" [S35]) | L–M (no declared interfaces [S22]; ZLS often fails on generic return types [S36, search snippet]) | M (fine-grained `decl_val` and `func_ies` dependencies [S28]; incremental still experimental in 0.14 [S25]) | M–H |
| **D** | CTFE of ordinary `pure`-like functions with no globals or `extern` [S37, secondary]. String mixins, `static if`, templates and `import("file")` with `-J` paths [S37]. | H | M | M | L (string mixins) | M–L | M |
| **Nim** | AST macros over `NimNode`; typed and untyped parameters; `genSym` and `bindSym` hygiene [S38]. The compile-time VM bans FFI, casts and ref types [S11]. | H | M–L (AST kinds) | M | M | M | M |
| **Rust proc macros** | A separate `proc-macro` crate maps `TokenStream` to `TokenStream`. Macros have "the same resources that the compiler has" and are unhygienic [S6]. They can loop forever [S6]. | H (syntax only, untyped) | L | L (I/O, nondeterminism; sandbox proposed only [S40]) | M (rust-analyzer runs a proc-macro server out of process [S41, search snippet]) | L (syn/quote on the critical path [S40]; serde shipped precompiled binaries in 2023 [S42, search snippet]) | M |
| **Rust const fn and const generics** | Constants are evaluated strictly and type-checked before evaluation [S3]. Const-generic parameters are limited to integers, `bool` and `char`; `M + 1` is rejected [S26]. | L–M | H | H | H | H | M |
| **C++26 reflection** (P2996 family) | Seven reflection papers were voted into draft C++26 at Sofia, June 2025 [S9]. `std::meta::info` values come from `^^`, with `consteval` metafunctions and `[: :]` splices [S7]. Generation is narrow (`define_aggregate`); token injection is future work [S7][S9]. | M–H | L–M | H (`consteval`) | M | M (templates per TU) | H |
| **Scala 3** | `inline def` with quotes `'{}` and splices `${}` over typed `Expr[T]`. A macro cannot be defined and used in the same file [S13]. | H | M | H (typed) | M | M | H |
| **Swift macros** | Implementations are separate swift-syntax programs, "executed in a sandbox" without file or network access. Arguments are type-checked before expansion. Expansion is visible as Swift source [S12]. Attached roles must declare the names they add [S43, search snippet]. | M–H | M | H | H (Xcode expansion view) [S43, search snippet] | M (process spawn and serialization) [interpretation] | H |
| **C# incremental generators** | A pipeline of cached steps with equality-based skipping. `ForAttributeWithMetadataName` is "usually 99x more efficient" [S8]. Generators add sources only and must be deterministic [S8]. | M (additive only) | M | H | H (generated files) | H (designed for the IDE) | M |
| **Mojo** | `[params]` are compile-time. `comptime if` and `comptime for` exist. Parameterized code is checked before instantiation [S14]. | M–H | H | H | H | H [interpretation] | M |
| **Terra** | Lua stages Terra: quotes, `[ ]` escapes, types as Lua values. Compile order is observable [S3][S39]. | H | L–M | L | L | L | M |
| **Carbon** | Checked generics plus templates for C++ interop. Checked generics give earlier errors and faster development builds [S16]. Witness tables are used for dynamic dispatch [S20]. | M (no codegen) | M | H | H | H | H |
| **Odin** | `$T` and `$N` parameters, `where` clauses and specialization `typeid/[]$E`. `#config` overrides via `-define`. `#load` embeds files. `ODIN_OS`/`ODIN_ARCH` drive `when`, whose chosen branch is type-checked [S17]. | L–M | H | H | H | H | L |
| **Buk Meta V2** (accepted design, not implemented) | Ordinary functions with `const`, `$` and `quote`. A `Meta` module provides reflection. Staged generics. `@derive` and `@transform`. Quoted closures. Declared build actions. No ambient I/O and no text insertion. Every input is a dependency fact. `bukc expand`. (`metaprogramming.md`) | H | M (six rules, staged contracts, generation-order law) | H | H by design | M by design (staged extents re-checked per instance) | **Very H** (Eras 2–4, M1–M5) |

**What the matrix says** [interpretation]:
- The systems that score high on both safety and incremental cost (Mojo, Carbon, C#, Rust `const`) all keep generic checking separate from code generation, and all keep generation additive.
- The high-power, low-safety systems (Jai, Rust proc macros, Terra, D mixins) all rely on strings or untyped tokens, or on ambient I/O.
- Buk Meta V2 already chose typed code and hermetic inputs. Its cost lies in staged generics, transforms, quoted closures and the generation-order law. Zaken should cut there.

---

## 2. Two candidate models

The constraint that separates the two models is narrow. Both require **checked generics**: the owner wants understandable errors and IDE quality, and both point the same way [S16][S14][S3][S22]. So the question is *where compile-time code may select or generate program code*:

- **Model A: one compile-time language, staged anywhere.**
  - Ordinary functions run at compile time over typed reflection values.
  - `const if`, `const for` and `$` may appear anywhere, including inside generic bodies.
  - A body region that depends on a type parameter is *staged*: checked once symbolically where possible, and re-elaborated per instantiation otherwise.
  - Generics are compile-time parameters constrained by interfaces.
  - This is Buk Meta V2 with transforms and quoted closures removed.
  - It differs from Zig because signatures carry interface bounds, so non-staged code is checked at definition and calls are checked against signatures, not bodies. It differs from Jai because there are no strings, no message loop and no caller-scope backticks.
- **Model B: checked generics plus a declared generation phase.**
  - Generic bodies are never staged. They type-check once against bounds.
  - Compile-time code runs in three places only:
    - `const` bindings, which compute data such as tables, parsed schemas and compiled regexes;
    - `@derive(G)` on a declaration, which emits declarations once per target;
    - a module-level `$G(args)` splice, which emits declarations once per site.
  - Inside ordinary and generic bodies, `const if` may branch on constants, target facts and bounds, never on reflected shape.
  - Generators are ordinary Zaken functions in the same evaluator (not Rust crates, not Swift processes).

### 2.1 Shared vocabulary

Pseudo-Zaken, with Buk-like syntax, for illustration only:

```zaken-draft
const X = expr;                    // compile-time value (data); same evaluator in A and B
$(expr)                            // splice a compile-time entity (type, decl, expr) here
quote { ... } / quote (expr)       // typed code value; names resolve at the quote site (hygiene)
Meta.fields(T), Meta.cases(T), Meta.size_of(T), Meta.has[Attr](f) // typed reflection
build.mode, build.target, features.X   // typed constants of a compiler-generated module
embed("path")                       // bytes from a declared input root
const fail "message";               // compile-time diagnostic at this elaboration point
```

### 2.2 Hard cases, side by side

**HC1: derive Eq, Hash, Debug and Serialize for a struct.**

```zaken-draft
// Model A: a reflective generic body, staged per T
func write_fields[T, W: FieldWriter](v: T, change w: W) fails W.Error {
    const for f in Meta.fields(T) {               // staged extent: re-elaborated per T
        const if not f.has[Wire.Skip]() { try w.field(f.name, v.$(f)); }
    }
}
// Model B: a generator emits an ordinary conformance once per type
func derive_serialize(target: Decl): Code {
    return quote {
        conform $(target) to Serialize {
            func write[W: FieldWriter](self, change w: W) fails W.Error {
                $(for f in Meta.fields(target) if not f.has[Wire.Skip]() {
                    quote { try w.field($(f.name), self.$(f)); }
                })
            }
        }
    };
}
@derive(Eq, Hash, Debug, Serialize) struct User { id: u64, @Wire.Skip session: Token }
```

- In A, every `write_fields[User, JsonWriter]`, `write_fields[User, BinWriter]` and so on re-runs reflection and re-checks the region.
- **Generic targets** (`@derive(Eq) struct Box[T] { value: T }`): the generator runs once over the *generic* declaration and emits `conform[T: Eq] Box[T] to Eq`. The bound set is computed by a closed fieldwise rule: every field type used in a compared position requires the derived interface, and skipped or phantom fields add nothing. It is never inferred from instances or found by searching for a smaller bound (this is Buk's `Derive.Conformance` rule). The emitted conformance is then an ordinary checked generic, so "checked once" survives generic derives. Recursive types use the ordinary finite recursive-conformance proof.
- In B, the per-type body is generated once. It is generic only over `W`, so it is checked once and instantiated per writer by ordinary monomorphization.
- B is the C#, Swift and Rust shape, with typed Code instead of tokens [S6][S8][S43, search snippet].

**HC2: a format string checked at compile time.**

```zaken-draft
// Both models: the format string is a const parameter, parsed by an ordinary function
func print[const fmt: Str, Args: Tuple](args: Args)
requires FormatPlan.check(fmt, Args)            // a const predicate: a signature-level obligation
{ const plan = FormatPlan.parse(fmt);  ... }
print["x={} y={:.2}"]((x, y));                  // error at the call site: "2 holes, 3 args"
```

- `FormatPlan.check` is a pure function of `(fmt, Args)`. It runs once per distinct call shape and its result is cached by that key.
- In **B**, the body iterates `Args` through a `Tuple` interface whose elements are bounded by `Display`, using variadic generics or tuple recursion. This is checked. Alternatively, a `$format("...", x, y)` splice expands to direct `write` calls; this is the Rust `format_args!` shape [recalled, unverified].
- In **A**, `const for` iterates the plan and `Meta.fields(Args)` directly. This is easier to write but staged.
- Zig implements `std.fmt` in plain comptime Zig [S23]. Zaken matches that power, with the error at the call's signature obligation.

**HC3: a lookup table computed at compile time** (the same in both models).

```zaken-draft
func make_crc_table(): [u32; 256] { var t: [u32; 256] = [0; 256]; for i in 0..256 { ... } return t; }
const CRC_TABLE = make_crc_table();             // same function also callable at runtime
```

Cache key: body hash of `make_crc_table` plus its transitive callees, and the target. The step budget applies.

**HC4: embedding a file** (the same in both).

```zaken-draft
const LOGO: Bytes = embed("assets/logo.png");   // assets/ declared in zaken.toml [meta.inputs]
const KEYWORDS = Meta.freeze(split_lines(embed_text("data/keywords.txt"), in: Meta.scratch));
```

- Precedents: Odin `#load` [S17], D `import()` with `-J` [S37], Buk `Meta.Bytes`.
- The file's content hash enters the cache key. Reads outside declared roots are errors.

**HC5: SIMD width selected by target.**

```zaken-draft
const W: usize = build.target.simd_lanes(f32);  // 4 on SSE2, 8 on AVX2, 16 on AVX-512
type Lane = Simd[f32, W];
func dot(a: View[f32], b: View[f32]): f32 {
    const if build.target.has(.fma) { ... fused path ... } else { ... }
}
```

- In both models every arm of `const if` is type-checked; only the chosen arm is emitted.
- Mojo checks parameterized code up front [S14]. Odin type-checks only the chosen `when` branch [S17]. Zaken should check *all* arms whenever they do not depend on unavailable target declarations [recommendation]. The open question is target-only declarations (§5).

**HC6: a generic container specialized for a type property, such as bit-packed bools.**

```zaken-draft
// Model A: staged representation choice inside the generic type
struct Vec[T] { const if T == bool { bits: BitBuf } else { items: Buf[T] } }   // staged
// Model B: a compile-time type function whose result is bounded by an interface
interface VecStore[T] { func get(self, i: usize): T; func set(change self, i: usize, v: T); ... }
func store_for(T: Type): Type requires result: VecStore[T] {    // a type function, checked
    return if T == bool { BitStore } else { DenseStore[T] };
}
struct Vec[T] { store: $(store_for(T)) }     // the body only uses VecStore[T] members: checked once
```

- B keeps `Vec`'s methods checked against `VecStore[T]`.
- The type function runs once per `T`, and its result is cached by `(store_for hash, T)`.
- This replaces C++ `vector<bool>`-style specialization and Rust's unstable `specialization`. The specialization is *closed*: it lives in the owner's function, so another package cannot override it, and coherence is preserved. Buk's closed-interface rule is the same idea.

**HC7: generating C bindings from a header.**

The C parser should not run in the general-purpose evaluator. In both models it is a **declared build action** with a compiler-supplied tool:

```zaken-draft
// zaken.build (optional)
func build(change b: Build) {
    let sdl = b.c_import("vendor/SDL.h", defines: ["SDL_MAIN_HANDLED"], include: ["vendor"]);
    b.provide_module("Sdl", sdl);   // output: a real .zk file under .zaken/gen/<hash>/Sdl.zk
}
```

- Cache key: the tool version, arguments, target, and the bytes of the header's include closure.
- The output is an ordinary, readable module that is checked once.
- Precedents: Jai ships a `Bindings_Generator` module used from its build metaprogram [S29]. Zig's `@cImport` uses translate-c [recalled, unverified]. Buk L declares build actions through a `Build` capability (`meta-examples.md` §L).
- A generator can then post-process the result, for example `@derive(Debug)` on the imported structs.

**HC8: a regex or SQL statement validated at compile time.**

```zaken-draft
const EMAIL = Regex.compile("^[a-z0-9.]+@[a-z0-9.]+$");   // CTFE: the same parser as runtime; fails at compile time
// SQL against a schema known at compile time (from an embedded schema file)
const DB = Schema.parse(embed_text("db/schema.sql"));
$Sql.query(DB, "get_user", "select id, name from users where id = ?");
// emits: func get_user(c: change Conn, id: u64): ?UserRow fails SqlError { ... }
```

- The regex is data. Its DFA tables are frozen into static memory.
- The SQL generator emits a typed function declaration, once per site.
- In A, the same can be done with a staged `query[const s: Str]` generic. B's splice yields a nameable, inspectable declaration, which is better for agents.
- Buk's quoted-closure SQL translation (`meta-examples.md` §H) is powerful but is the most expensive feature in Meta V2. Defer it.

**HC9: a custom compile-time diagnostic, for example "struct must be ≤ 64 bytes."**

```zaken-draft
// declaration-level: a const assertion in the module
const assert Meta.size_of(Packet) <= 64, "Packet must fit one cache line; is {Meta.size_of(Packet)}";
// bound-level: a const predicate in requires (Jai #modify can likewise reject with a message [S32])
func ring[T](cap: usize): Ring[T] requires Meta.size_of(T) <= 64 else "T must be ≤ 64 bytes" { ... }
// generator-level: typed failure carrying a handle → points at the field
fail DeriveError.unsupported(f);
```

- In both models the diagnostic leads with the user's site, then the generator frame, then the fact. This follows Buk's diagnostic ordering.
- A layout-dependent predicate in `requires` is evaluated at the call. It is a *signature* obligation, not a body error, so checked generics still hold [interpretation].

**HC10: build configuration visible to code** (the same in both).

```zaken-draft
const if build.mode == .debug { log.level = .trace; }
const if features.tracing { ... }          // features declared in zaken.toml with types and defaults
const OS = build.target.os;                // enum; .linux, .windows, ...
```

- Precedents: Odin `#config`, `ODIN_OS` and `ODIN_ARCH` [S17]; Jai build options set from the build metaprogram [S29]; Buk `Features.X`.
- Each read is recorded, so changing a feature invalidates only its readers.

**HC11: derive-free registries, such as a test runner.**

- Model A: `const for t in Meta.functions(Meta.package()).with[Test]()` inside `main` (Buk §G).
- Model B: the same query, used inside a module `$` splice that emits `const TESTS = [...]` plus a runner.
- Both need "complete enumeration waits for producers" (Buk rule 4). B keeps that simpler: producers are only derives and module splices, never staged generic bodies.

**HC12: an AI agent inspecting what code a meta step generated.**

Requirements:
1. Every generator output is materialized as real, formatted source under `.zaken/gen/<content-hash>/`, with an origin header listing the generator, call site and input hashes.
2. `zk expand <item> [--json]` prints the expanded declarations, the values that selected each `const if` arm, and origin spans.
3. Diagnostics inside generated code point at both the generated span and the originating quote and call.
4. The compiler never reparses the rendering; Buk makes the same rule.

Precedents:
- Swift's expansion view (with a reported case where the visible expansion and the checked semantics diverged [S43, search snippet]);
- Rust's proc-macro server for IDE expansion [S41, search snippet];
- C#'s generated files [S8];
- `bukc expand`.

B's outputs are discrete declarations with stable identities, so `.zaken/gen` is a natural cache *and* agent view. A's staged regions have no single textual output: they exist per instantiation, which is harder to show and to diff.

### 2.3 Scoring against the owner's goals

| Criterion | Model A (staged anywhere) | Model B (checked generics plus declared generation) |
|---|---|---|
| Power (Jai level or better) | Highest: reflective generic bodies, computed fields in generic types | High: every hard case is covered. Computed members of a generic type are expressed through type functions bounded by interfaces |
| Ease | One idea everywhere, but users must learn staging, phase boundaries and "unknown is not false" (Buk's six rules) | Two places to remember (bodies are checked; generators emit declarations), but each is ordinary |
| Error quality / IDE | Errors inside staged extents appear per instantiation (the Zig pathology [S3]) | Generic errors appear at the definition. Generator errors appear at the `@derive` or `$` site |
| Build speed | Evaluator work ∝ number of instantiations of staged generics. Cache keys must include the full substitution | Evaluator work ∝ number of annotated declarations. Generic checking ∝ number of definitions |
| Incremental | A field added to `User` invalidates every staged instance over `User` and every caller's contract check | It invalidates one generated conformance. Early cutoff applies if its signature is unchanged |
| Implementation cost | Very high (Buk's staged contracts, symbolic expansion, deferred extents) | Moderate: evaluator, reflection, quote/splice, derive, module splice, build actions |
| Agent visibility | Per-instance only | Stable files |

**Verdict: Model B, keeping Model A's "one language" property.**
- Generators are ordinary Zaken functions that run in the same evaluator as `const`. Zaken needs no `proc-macro` crate, no plugin process and no stringly AST.
- What B removes from Buk Meta V2:
  - staged generic extents;
  - `@transform`, deferred to a later era;
  - quoted closures, deferred;
  - most of the generation-order law, since the producer set becomes finite and syntactic;
  - text-free but body-inspecting `code.Walk` patterns, deferred until after derive and splice prove themselves.
- What B keeps from Buk:
  - typed reflection handles;
  - `quote`/`$`;
  - typed metadata attributes;
  - hermetic declared inputs;
  - a step budget;
  - failure-as-diagnostic;
  - build actions;
  - `expand`.

---

## 3. Recommended type-system core

### 3.1 Type constructors (the whole list)

| Constructor | Notes |
|---|---|
| Scalars | `i8`…`i64`, `u8`…`u64`, `isize`/`usize`, `f32`/`f64`, `bool`, `Rune`, `Never`. No implicit widening. Literals are untyped until context fixes them, with a default of `i64`/`f64` when nothing does. Defaults resolve locally and never search overloads. |
| `struct S { … }` | Nominal product. Field visibility per field. |
| `enum E { A, B(x: T), … }` | Nominal tagged union with payloads. `match` is exhaustive and arms must be reachable. |
| `(A, B)` | Structural tuple. Also carries variadic arguments in generators (HC2). |
| `[T; N]`, `View[T]` / `MutView[T]` | Fixed array; borrowed slice in Look/Change modes (Buk ownership is retained). |
| Ownership modes | Look / Change / Take at parameters and calls. This is Buk's lifetime-free borrowing, and it is not part of this report's scope. |
| `func(A): R [fails E]` | Function and closure types. Failure is part of the type, as in Buk `fails E`. |
| `S[T, const N: usize]` | Generic nominal types and functions with type and const parameters. Const parameters may have any *structural constant* type: integers, bool, Rune, Str, arrays and structs of those. Rust's MVP limits are what to avoid [S26]. Buk's `Quantity[S, const D: Dimensions]` shows why this matters. |
| `interface I { … }` | Nominal and explicitly conformed. May contain methods, `static` members (C#'s static abstract members are the precedent for generic math [S19]), associated types and consts, and default bodies. |
| `dyn I` | Explicit existential. Fat pointer: data pointer plus witness table. The cost is visible in the spelling, following Swift's lesson in SE-0335 [S44]. Only "dyn-safe" interfaces qualify: no `Self` by value, no generic methods (Rust's dyn-compatibility rule [S20]). |
| `Option[T]` | An ordinary enum. **Recommendation:** `?T` as pure syntax for `Option[T]`, with `.?` / `orelse` sugar. There is no null: `?*T` is pointer-sized through niche layout. Buk already has `Option[T]` with no null. |
| `Type`, `Decl`, `Field`, `Code` | Compile-time-only types (§2). A function that mentions them is compile-time-only, an inferred fact as in Buk rule 2. |

### 3.2 Rules

1. **Nominal by default.** Interfaces are conformed explicitly: `conform User to Eq`, or `@derive`. Go's structural interfaces are convenient [S18], but explicit conformance helps in three ways:
   - it gives cheap, cacheable conformance lookup;
   - it gives readable errors;
   - derive becomes "emit a conformance".

   Tuples and views are the only structural types.
2. **Coherence: the orphan rule, simply stated.** A conformance `T: I` must be declared in the package that owns `T` or the package that owns `I` (Rust's rule, simplified [S5]). Overlap is an error.
   - Blanket conformances such as `conform[T: Display] Box[T] to Display` are allowed only in the owner of `I` or of the outer type constructor.
   - There is no specialization of overlapping impls.
   - The cost is newtype wrappers. That is accepted, because it makes "who implements what" a per-package, cacheable fact.
3. **Checked generics.** A generic body may use only:
   - operations its bounds supply;
   - structural operations every type has: move, Look, and `Meta.size_of` only in `const` positions.

   Bounds are checked at every call against the signature. Instantiation never introduces a type error, with one exception: a `requires` const predicate (HC9), which is a signature-level obligation evaluated at the call. Buk's generics law already states "definition-checked generic bodies do not acquire new typing errors after monomorphization" (`generics-interfaces.md`). Zaken keeps that law and drops the staged exception.
4. **Inference is local.**
   - Function signatures, including results and failure sets, are written out.
   - Inference runs inside bodies: `let` types, closure parameters, generic arguments at calls and literal defaulting.
   - There is no overloading, so no disjunction search. Swift's solver gives up after one million disjunction attempts or 512 MB, because overloads and literals make it exponential [S45].
   - Local-only inference also makes every body's check independent and parallel, which serves build speed (§4).
   - Buk allows inferred contracts (effects, allocation) to be *projected*. Keep that for facts, not types.
5. **Integers.**
   - `+ - *` trap on overflow in **all** build modes.
   - Explicit `+%` is wrapping (Zig's spelling; Zig itself makes plain overflow illegal behavior [S24]). `+|` is saturating. `checked_add` returns `?T`.
   - Rationale:
     - Rust's debug-panic, release-wrap split makes behavior mode-dependent [S46].
     - Go wraps silently and forbids optimization on non-overflow [S47].
     - Trapping always is Swift's choice [recalled, unverified] and Buk's ("checked integer arithmetic panics on overflow", `types.md`).
   - A trap costs one branch on the overflow flag.
   - Provide `unchecked { }` blocks only for audited hot loops, with an open question on whether they are needed at all.
6. **Conversions are explicit.**
   - `x.as[T]()` is checked and traps if the value does not fit.
   - `x.truncate[T]()` and `x.widen[T]()` are lossless or explicitly lossy.
   - Literal typing is the only implicit step. This matches Buk ("no implicit conversions or shifts").
7. **Sum types and matching.**
   - Exhaustiveness is required.
   - Or-patterns, guards and nested payload patterns are supported.
   - `if x is .Some(v)` is a single-arm refinement, if Zaken accepts it, since Buk forbids `if let`. Decide this in the syntax report.
8. **Failure.** Buk's typed `fails E` with visible `try` is retained; it is part of the type.

### 3.3 What is omitted, and why

| Omitted | Why |
|---|---|
| **Higher-kinded types** (`F[_]`, which Buk has) | **Judgement: drop.** Buk's own example is `Transform[F[_],A,B]` with `requires F: Functor`. Systems code rarely abstracts over container constructors. Iteration is covered by one Iterator interface with an associated `Item`, and storage choice by type functions (HC6). Rust shipped GATs instead of HKT [S48]; even GATs carry trait-solver and borrow-checker limitations there, and those arise from lifetimes, which Zaken does not have. HKT adds kind checking, partial-application identities (`Result[_,E]`), and harder inference and error messages, at a large cost to the conceptual footprint. Reconsider only if Std design proves a concrete need (§5). |
| **Variance** | Without lifetimes or subtyping, no type relation exists to vary over. `View[T]` and `MutView[T]` are distinct types, not variant uses of one. |
| **Inheritance and subclassing** | Interfaces with default methods plus composition suffice. Inheritance couples layout and dispatch, which hurts separate checking. |
| **Overloading and implicit conversion** | These cause exponential inference (Swift [S45]) and surprising resolution. Buk has no overloading. |
| **Specialization, SFINAE, "does this compile"** | They break coherence, checked generics and caching. Buk also forbids SFINAE. Closed specialization goes through type functions (HC6). |
| **Structural interfaces / duck typing** | See rule 1. Zig declined declared interfaces [S22], and errors and tooling suffer for it [S3][S36, search snippet]. |
| **Associated-type families with their own generics (GATs)** | Not needed without lifetimes. An associated type may depend on the conformer's parameters only. |
| **Global type inference / HM let-polymorphism** | See rule 4. |
| **Haskell-style type classes with dictionary passing as the only strategy; ML functors** | Zaken interfaces are type classes with nominal coherence, the useful core. ML functors (module-level parameterization) are subsumed by generic types plus const parameters [recalled, unverified: general PL knowledge]. |

### 3.4 How the type system and metaprogramming integrate

- **Are generics just compile-time parameters?** *Syntactically and semantically, yes*: `[T]`, `[const N: usize]` and `[const fmt: Str]` are compile-time parameters, the same family that `const` bindings evaluate.
- **But they are bound by interfaces and checked.** A compile-time parameter of type `Type` may appear only:
  - in type positions;
  - in `const` positions such as `Meta.size_of(T)`;
  - as an argument to type functions whose *results* are interface-bounded.

  This is the line between Zaken and Zig's "types are values" [S23]: a Zaken type value is a first-class compile-time value, but a generic body cannot call arbitrary members on `T`.
- **Generators see everything.** Inside a generator, `Type`, `Decl` and `Field` are full reflection handles. The generator's output is ordinary checked code, so reflection power lives at the declaration level and safety lives at the body level.
- **Interfaces are the contract for generated code.** `@derive(Eq)` names the interface. The compiler reserves the conformance head before the generator runs, then checks the emitted body like a handwritten one. Buk's derive rule is the same.
- **Type functions** (`func f(T: Type): Type requires result: I`) are the single bridge from compile-time computation to representation choice. Their results are cached by content and they never weaken body checking.

---

## 4. Build-speed analysis

### 4.1 Where time goes, per design choice

| Choice | Work units | Cost driver |
|---|---|---|
| Checked generics | Type-check per **definition**, codegen per **instantiation** | Codegen and LLVM time ∝ instantiations. In Rust, a generic used across crates "does all the type-checking and translation work twice" [S49], and LLVM time tracks IR lines [S50, search snippet]. |
| Duck-typed or staged generics (Zig, Jai, Model A) | Check **and** codegen per instantiation | Analysis repeats per instance. Errors repeat per instance. Zig's lazy per-unit analysis amortizes only reachable work [S28]. |
| Proc-macro-style external generators | Compile the generator, then run it per invocation | Build-dependency compile on the critical path (syn/quote [S40]) and process overhead. |
| In-language evaluator (B) | Interpret per **evaluation key** | Interpreter speed: Jai's `#run` is bytecode-interpreted and "a little slower" than native [S31]. This is mitigated by caching and budgets. |
| Dictionary-passing / witness generics (Go shape, Swift) | Codegen per **shape** (Go) or once (Swift) | Smaller codegen, plus runtime indirection, runtime metadata, and dynamic field offsets for generic layouts [S15][S20][S21, search snippet]. |

### 4.2 Cache keys

The rule: every compile-time evaluation is a pure query whose key is the content hash of all its inputs. Buk already states the input set ("all inputs used by meta are dependency facts … cache keys cannot use only a public signature", `metaprogramming.md`). Zaken's B model makes the set small.

```
EvalKey(const X)        = H(verified body of X's initializer
                            ⊕ transitive callee body hashes (MIR-level, not source text)
                            ⊕ reflection facts actually read (per-fact hashes, see below)
                            ⊕ target triple + CPU features read ⊕ profile/features read
                            ⊕ bytes of each declared input read ⊕ directory membership if listed
                            ⊕ evaluator/schema version)
GenKey(@derive(G) on D) = H(G's body closure ⊕ D's *shape* facts read (fields, attrs, cases)
                            ⊕ options ⊕ the same environmental parts as above)
TypeFnKey(f, args)      = H(f's body closure ⊕ normalized argument identities ⊕ facts read)
InstKey(g, args)        = H(g's checked body hash ⊕ normalized type/const args ⊕ target)
```

- **Per-fact dependencies, not per declaration.** A derive that reads only field names and types must not be invalidated by an edit to a method body of `D`. Zig tracks `decl_val`, `namespace` and `src_hash` dependencies separately [S28]. Roslyn generators are told to "extract small information early" and compare by value [S8]. Record each fact a reflection call returns, and hash it.
- **Negative facts count.** "`D` has no attribute `Skip`" is a dependency too, as in Buk.
- **Early cutoff.** After re-running a generator, compare the *output* hash. If it is equal, dependents stay green. This is rustc's try-mark-green: "even when inputs changed, a query whose new result matches the old one is marked green" [S27]. Cut off on signature hashes separately from body hashes, so a changed generated body re-codegens one function but does not re-check callers.
- **Failures are cached under the same key**, as in Buk, so a broken derive does not re-run until an input changes.
- **Budgets apply to cached results too**, as in Buk, so a warm build does not mask a tightened limit.

### 4.3 Invalidation scenarios (Model B)

| Edit | Re-work |
|---|---|
| Add a field to `User` (`@derive(Eq, Serialize)`) | Re-run two generators, for one declaration each. Re-check the two emitted conformances. Re-codegen their instances. Callers of `User: Eq` keep green signatures and are not re-checked. |
| Change the body of the `derive_serialize` generator | Re-run it for every annotated type, in parallel and keyed by type. Early cutoff stops at types whose output did not change. |
| Change the body of generic `Vec[T].push` | Re-check it once. Re-codegen each instance of `push`. Instance count is the cost, so dedupe (§4.4). |
| Change an embedded schema file | Re-evaluate the `const` that read it, then its generator splice, then its emitted declarations. Nothing else. |
| Toggle a feature flag | Only readers of `features.X` are invalidated, because reads are recorded. |
| Same edit in Model A | Every staged instance over `User` is re-elaborated and re-checked, and every staged contract is re-joined. |

### 4.4 Design rules that keep generics and meta fast

1. **Bodies are checked once (checked generics).** This is the largest win, and it also gives error quality. Carbon lists "fast builds, particularly development builds" as a reason for checked generics [S16].
2. **Prefer "thin generic shell over a non-generic core."** Buk SB15 uses this pattern and Rust practitioners recommend it [S49][S50, search snippet]. Lint generic functions whose body exceeds N MIR nodes without calling a non-generic core [recommendation].
3. **Deduplicate instantiations by content.** `InstKey` normalizes type aliases and const values, and identical keys share one object across the whole build, not per package. Rust duplicates instances per crate unless `-Zshare-generics` is used [S49][S50, search snippet]. Zaken has one build graph, so dedupe globally.
4. **Optional layout-shape sharing.**
   - For parameters used only by pointer or by `View`, instantiate per *layout shape*: size, alignment, and whether a drop is needed. This is Go's GC-shape stenciling [S15], applied to layout instead of GC.
   - Pass a small static dictionary for the remaining operations (drop function, interface witnesses).
   - Offer it in debug builds first. Release keeps full monomorphization.
   - Swift's experience shows the risk: dynamic layouts force runtime metadata and dynamic field offsets [S21, search snippet], and missing witness-table specialization creates a "performance cliff" [S21, search snippet]. So restrict sharing to shapes that are fully known at compile time. Never use runtime-sized generics.
5. **The evaluator runs verified MIR, not the AST.**
   - It shares the body cache with codegen. Buk already plans "verified MIR, target semantics and logical memory".
   - It uses a bytecode or register interpreter and is deterministic.
   - Its step budget counts back-edges and calls. Zig counts backward branches [S3] and Rust counts calls and back-edges [S3].
   - The default budget is generous (on the order of 10⁶ steps per evaluation), and it can be raised per site with an explicit annotation. Zig's `@setEvalBranchQuota` default is 1000 [recalled, unverified].
6. **Hermetic inputs only.**
   - The evaluator has no clock, environment, network or randomness, and iteration is ordered.
   - Rust's pre-RFC cites `HashMap` iteration nondeterminism as a cache breaker [S40].
   - Zig's core team rejects global mutable comptime state because it makes results order-dependent [S35].
   - Hermeticity is what makes `EvalKey` sound and shareable across machines.
7. **Generators are indexed by attribute, not by scan.** Producers are syntactically visible: an `@derive(...)` or a module `$G(...)`. Roslyn's attribute index is "usually 99x more efficient" than predicate scans [S8]. The producer set for a module is known after parsing, so declaration enumeration never waits on an unknown producer. This removes most of Buk's generation-order machinery.
8. **Parallel by construction.**
   - Body checks are independent, because inference is local and signatures are explicit.
   - Generator runs are independent per target.
   - Codegen partitions by instance.
   - Buk's PERF-PARALLEL-001 already parallelizes body binding and per-partition emission. Zaken inherits that design.
9. **Persist the query graph.** rustc persists the DAG and result hashes and loads results lazily [S27]. Zig's 0.14 incremental mode lacked serialization and relied on a watch process [S25]. Zaken should do both, a resident compile host and an on-disk graph. Buk's `bukc-host` and completed-link receipts are the template.
10. **Make `.zaken/gen` the cache *and* the agent view.** Materialized generator output keyed by `GenKey` gives "expand" for free and makes generated code diffable in review.

### 4.5 Rough cost model [speculation, to be measured]

```
T_check    ≈ Σ_definitions c_body                     (independent of instantiation count)
T_meta     ≈ Σ_{distinct EvalKey/GenKey misses} c_eval (a warm build has ≈ 0 misses)
T_codegen  ≈ Σ_{distinct InstKey} c_ir · s_inst       (shape sharing reduces the count in debug)
```

Model A adds `Σ_{staged instances} (c_expand + c_check_region)` to `T_check`. That term grows with program size × number of distinct type arguments, which is the term the owner's build-speed goal forbids.

---

## 5. Open questions and experiments

1. **Do we need any staging at all?** Prototype HC1, HC2, HC6, HC8 and HC11 in Model B. Count how often a type function plus interface or a generator is awkward compared with Buk's staged `const for`. Decision rule: add a restricted staged form only if more than 2 of ~20 Std and flagship examples need it. One candidate restricted form is `const for f in Meta.fields(T)` with `T: Reflect`, desugared to a per-type generated visitor.
2. **Variadic generics.** HC2 needs a way to iterate a tuple of `Display` values in a checked body. Options:
   - (a) `Args: Tuple` plus a compiler-provided `Tuple.each` with a per-element bound;
   - (b) a `$format` splice;
   - (c) a `[..Ts: Display]` parameter pack.

   Experiment: implement (a), measure error messages, then decide.
3. **`const if` on target-only declarations.** Checking all arms (HC5) fails when an arm references symbols that exist only on another target. Should Zaken check against the union of target modules, or check only the selected arm (Odin [S17])? Experiment on Windows and Linux platform modules.
4. **Shape-sharing mode.** Build a debug-mode prototype that shares instances by `(size, align, needs_drop)` for pointer-only uses. Measure codegen time, binary size and debug-run slowdown on `dogfood/bsum`-scale code. Abandon the mode if the gain is under 20 %.
5. **Evaluator speed.** Jai's bytecode `#run` [S31]. Target: CTFE no worse than about 50× native speed for table builders, and a CRC/regex table in under 5 ms. Measure.
6. **Generator API stability.** Typed `Decl`/`Field`/`Code` handles are a public API surface. Decide the minimum: fields, cases, attributes, size/align, interface conformance queries and `quote`. Exclude function-body inspection for now. C++26 began similarly narrow: the first paper "doesn't include generation (code injection)" [S9], and `define_aggregate` is called narrow [S7].
7. **HKT.** Confirm with the Std rewrite plan whether any accepted Std API needs `F[_]`. If one needs it, prefer an associated-type workaround first.
8. **Overflow in release.** Measure the trap-always cost on hot loops. If it exceeds 3 %, consider `unchecked` blocks rather than a mode-dependent semantics.
9. **Coherence pain.** Count newtype wrappers in a 20k-line program. If they are excessive, consider a "conformance may live in a third package if both owners are dependencies and the root package declares it" rule. That rule is not cacheable per package, so treat it as an open risk.
10. **Agent view format.** Agree a JSON schema for `zk expand --json`: item id, generator id, input hashes, arm selections and origin spans. Test that an agent can locate and explain a failure in generated code without reading compiler internals.

---

## Sources

Sources marked *search snippet* were not opened in full; treat their inline citations as **[recalled, unverified]** corroboration.

Opened this session unless marked otherwise.

- [S1] Wikipedia, Jai (programming language): closed beta status. https://en.wikipedia.org/wiki/Jai_(programming_language) *(from search snippet; not opened)*
- [S2] Jai Community Library wiki, Metaprogramming (community). https://github-wiki-see.page/m/Jai-Community/Jai-Community-Library/wiki/Metaprogramming
- [S3] J. Brandon, "A rough survey of compilation, recompilation and compile-time evaluation." https://www.scattered-thoughts.net/writing/a-rough-survey-of-compilation-recompilation-and-compile-time-evaluation
- [S5] Rust Reference, Implementations (coherence and orphan rules). https://doc.rust-lang.org/reference/items/implementations.html
- [S6] Rust Reference, Procedural macros. https://doc.rust-lang.org/reference/procedural-macros.html
- [S7] WG21 P3687R1, Final Adjustments to C++26 Reflection. https://open-std.org/jtc1/sc22/wg21/docs/papers/2025/p3687r1.html
- [S8] Roslyn, Incremental generators design. https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.md
- [S9] H. Sutter, Trip report, June 2025 (Sofia). https://herbsutter.com/2025/06/
- [S10] (merged into S28)
- [S11] Nim Manual (compile-time restrictions). https://nim-lang.org/docs/manual.html
- [S12] Swift Evolution SE-0382, Expression macros. https://github.com/swiftlang/swift-evolution/blob/main/proposals/0382-expression-macros.md
- [S13] Scala 3 Macros guide. https://docs.scala-lang.org/scala3/guides/macros/macros.html
- [S14] Mojo manual, Parameters. https://mojolang.org/docs/manual/parameters
- [S15] Go generics implementation: GC shape stenciling and dictionaries. https://github.com/golang/proposal/blob/master/design/generics-implementation-dictionaries-go1.18.md
- [S16] Carbon generics overview. https://github.com/carbon-language/carbon-lang/blob/trunk/docs/design/generics/overview.md
- [S17] Odin overview (parametric polymorphism, `#config`, `#load`, `when`). https://odin-lang.org/docs/overview/
- [S18] Go specification (type sets, constraints, conversions). https://go.dev/ref/spec
- [S19] Microsoft Learn, Static virtual members in C# interfaces. https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/tutorials/static-virtual-interface-members
- [S20] Carbon, Generics appendix: witness tables (Swift and Rust comparison). https://docs.carbon-lang.dev/docs/design/generics/appendix-witness.html
- [S21, search snippet] Swift dispatch costs: Pestov and McCall, "Implementing Swift Generics" (LLVM 2017), https://llvm.org/devmtg/2017-10/slides/Pestov-McCall-ImplementingGenerics.pdf, and the swift-dev thread on metadata uniqueness, https://lists.swift.org/pipermail/swift-dev/Week-of-Mon-20170724/005014.html *(both from search-result summaries; not opened in full)*
- [S22] Zig issue #1268, comptime interfaces (closed, not planned). https://github.com/ziglang/zig/issues/1268
- [S23] Zig overview. https://ziglang.org/learn/overview/
- [S24] zig.guide, Comptime. https://zig.guide/language-basics/comptime (also the Zig language reference on overflow operators, https://ziglang.org/documentation/master/)
- [S25] Zig 0.14.0 release notes. https://ziglang.org/download/0.14.0/release-notes.html
- [S26] Rust blog, Const generics MVP. https://blog.rust-lang.org/2021/02/26/const-generics-mvp-beta/
- [S27] rustc dev guide, Incremental compilation (red-green). https://rustc-dev-guide.rust-lang.org/queries/incremental-compilation.html
- [S28] Ziggit, How Zig incremental compilation is implemented internally. https://ziggit.dev/t/how-zig-incremental-compilation-is-implemented-internally/3543/2
- [S29] *The Way to Jai*, ch. 30B, Manipulating the build process (community). https://github.com/Ivo-Balbaert/The_Way_to_Jai/blob/main/book/30B_Manipulating_the_build_process.md
- [S30] *The Way to Jai*, ch. 22A, Polymorphic procedures (community). https://github.com/Ivo-Balbaert/The_Way_to_Jai/blob/main/book/22A_Polymorphic_procedures.md
- [S31] *The Way to Jai*, ch. 26A, Metaprogramming (community). https://github.com/Ivo-Balbaert/The_Way_to_Jai/blob/main/book/26A_Metaprogramming.md
- [S32] *The Way to Jai*, ch. 26B, Macros (`#expand`, `#modify`, `Type_Info`) (community). https://github.com/Ivo-Balbaert/The_Way_to_Jai/blob/main/book/26B_Macros.md
- [S33] JaiPrimer, Undocumented notes, 2015 (`#modify`, `#bake`; outdated). https://github.com/BSVino/JaiPrimer/blob/master/Undocumented.md
- [S34] Jai Community Library wiki, Overview (compile-speed goals, `#insert`). https://github-wiki-see.page/m/Jai-Community/Jai-Community-Library/wiki/Overview
- [S35] Ziggit, "Comptime and incremental compilation" (mlugg replies, July 2024). https://ziggit.dev/t/comptime-and-incremental-compilation/5389
- [S36, search snippet] Ziggit, user report that ZLS fails on generic return types, and Zig proposals #4821 and #22182 (search results). https://github.com/ziglang/zig/issues/4821 *(search snippet)*
- [S37] *CTFE* (Leanpub, secondary source for D; dlang.org returned HTTP 521). https://leanpub.com/read/ctfe/leanpub-auto-exploring-language-support
- [S38] Nim `macros` module. https://nim-lang.org/docs/macros.html
- [S39] Terra. https://terralang.org/
- [S40] Rust internals, Pre-RFC: sandboxed, deterministic, reproducible Wasm proc macros. https://internals.rust-lang.org/t/pre-rfc-sandboxed-deterministic-reproducible-efficient-wasm-compilation-of-proc-macros/19359
- [S41, search snippet] rust-analyzer `proc-macro-srv-cli` README (search result summary). https://rust.googlesource.com/rust/+show/HEAD/src/tools/rust-analyzer/crates/proc-macro-srv-cli/README.md *(search snippet)*
- [S42, search snippet] serde precompiled-binary dispute, 2023 (search results: Slashdot, BleepingComputer, serde issue #2530). https://developers.slashdot.org/story/23/08/19/176226/rust-users-push-back-as-popular-serde-project-ships-precompiled-binaries *(search snippet)*
- [S43, search snippet] SE-0389 Attached macros (forum, search results), and the Swift forum thread on expansion versus conformance. https://forums.swift.org/t/se-0389-attached-macros/63165 *(search snippet)*
- [S44] Swift Evolution SE-0335, Existential `any`. https://github.com/swiftlang/swift-evolution/blob/main/proposals/0335-existential-any.md
- [S45] Swift forums, Roadmap for improving the type checker. https://forums.swift.org/t/roadmap-for-improving-the-type-checker/82952
- [S46] Rust RFC 560, Integer overflow. https://rust-lang.github.io/rfcs/0560-integer-overflow.html
- [S47] Go specification, Integer overflow (same URL as S18).
- [S48] Rust blog, GATs stabilization. https://blog.rust-lang.org/2022/10/28/gats-stabilization/
- [S49] B. Anderson (PingCAP), Generics and compile-time in Rust. https://pingcap.com/blog/generics-and-compile-time-in-rust/
- [S50, search snippet] Rust internals / users forum: explicit monomorphization, `-Zshare-generics`, cargo-llvm-lines (search results). https://internals.rust-lang.org/t/explicit-monomorphization-for-compilation-time-reduction/15907 *(search snippet)*

**Buk internal references** (read, not edited): `F:\Buk\language\metaprogramming.md`, `F:\Buk\language\meta-examples.md`, `F:\Buk\language\generics-interfaces.md`, `F:\Buk\language\types.md`, `F:\Buk\roadmap\meta-architecture-freeze.md`.
