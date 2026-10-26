# 09 — Borrow-restriction impact census (Zaken vs Rust vs Buk)

Date: 2026-10-26. Research input for `F:\Buk-worktrees\zaken-proposal-002\zaken\proposal-002\17-open-questions.md` Q2:
"How often do real programs need a borrow inside an owned struct?", with its decision rule
"if more than 10% of structs would need restructuring, revisit the restriction".

All numbers are regex/brace-matching counts of **type declarations and function signatures**. They are approximate
(see §1.3). No code was built or run, and no body, call site or value placement was counted.

**Amendments of the review-and-fix cycle (2026-10-26, D-120).** This report is kept as measured. Read it with these
corrections, which chapter 19 applies:
- **Scope.** Every figure is about declarations. Bodies, call sites and placement are unmeasured until the parsed
  audit of §6 runs (before M2). D-Q2 is decided, with verification pending.
- **bevy share.** bevy is 4,291 of the 7,600 types (56%) and 18,529 of the 45,308 functions (41%). Every "all types"
  percentage must be read beside that share.
- **Stale after D-36.** D-36 lets a view struct own fields, so the "needs split" column of §2.3, pattern 3 of §4.1 and
  the 1.0–2.1% totals of §2.9 describe the first draft. After D-29 and D-36 the declarations that need more than a
  keyword are the 8 borrowed errors, the separation-reliant types and the 1 self-reference: about 12–17 of 7,600.
- **Separation-reliant types.** §0 said "2–5", §2.4 names 3, and §2.9 sums "≈8". The reconciled figure is 3 named
  from declarations (clap_lex `Split`, syn `StepCursor`, typst's flow layout), with about 8 as an upper estimate (E).
- **101 of 117 collapse.** That is "no loss visible in the declarations". Their bodies were not read, and pattern 1
  of §4.1 (clap `Split`) itself shows a loss when the needle is a temporary.
- **Buk Std.** The 9 declarations are 6 distinct types: `CStr`, `DirectoryEntryValue` and `NativeTextValue` are each
  declared twice (once per platform file), plus the 3 guards. "6 are already view structs" counted 3 types twice.
- **Buk showcase provenance.** `showcase/` is an untracked working-tree directory at Buk `3cf422e1c` (20 `.buk`
  files at the time of the fix cycle). Its "24" is 24 type declarations, not 24 sketches, and cannot be reproduced
  from a commit. dogfood is 1,246 lines at `3cf422e1c` (§3.1 said 1,198).
- **Default modes.** D-111 makes every view struct borrow by default; the `like(self)` mappings of §2.2 and §4.1
  (iterators, patterns 1 and 8) are the explicit opt-in.

## 0. Summary

| Question | Answer from the data |
| --- | --- |
| How many Rust types carry a lifetime at all? | 871 of 7,600 types (11.5%) in 1.23M lines. Of these, 754 have exactly one lifetime and 117 (1.5% of all types) have two or more. |
| Do Rust's lifetime types map to Zaken `view struct` unchanged? | About 75% do (584 of 780 structs fit as-is; 36 more fit if a `view struct` may hold `List[view]`). Between 61 and 143 of the 780 (7.8–18.3%) also own heap or non-Copy data, and §4.5 says a view struct "never owns storage". Those need a split. The split rate is highest in compiler contexts: typst 28–42% of its lifetime structs. |
| Two or more lifetimes? | Of the 117: 55 are Bevy's `<'w, 's>` system parameters, 40 are `&'x mut T<'y>` (a variance workaround), 6 have outlives bounds. All 101 collapse to one dependency set with no practical loss. 16 hold independent sources. About 2–5 of those (clap `Split<'s,'n>`, syn `StepCursor`, typst's flow layout) actually rely on the separation. |
| `&'static` refs in owned structs | 158 structs (2.1% of all types) hold 228 `&'static` fields. 152 of the fields are `&'static str`. They concentrate in Bevy reflection (92 structs) and typst native-function tables (37). There are also 51 `Cow<'static, str>` fields, 50 of them in Bevy. |
| Graphs through `Rc<RefCell>`/`Weak` | Rare: 39 `Rc`/`Arc`-wrapped interior-mutability fields and 3 `Weak` fields in 7,600 types. Zaken keeps `Shared`/`Weak`/`RefCell`, so these port as they are. |
| Stored callbacks that borrow (`dyn Fn + 'a` fields) | 5 in all codebases. Stored callbacks are almost always `'static` (27 `dyn Fn` fields in owned structs). |
| Self-referential values | One real case: typst `FontInner` (a `Face<'static>` pointing into its own `Bytes`, made with `unsafe`). Plus `PhantomPinned` inside core's `Pin` machinery. No ouroboros/self_cell/yoke. |
| Signatures that need explicit lifetimes (Zaken `from(...)`) | 254 free functions (0.56% of 45,308 functions) fail elision. 86 methods return a borrow of a non-`self` parameter. Zaken writes `from(...)` exactly where Rust writes lifetimes. About 12 more functions would need `from` in Zaken only, because owned look parameters count as sources (rule E3). |
| Buk code | Std: 9 of 193 type declarations hold views. 6 are already `view struct`s. The other 3 are lock guards, which become `view struct`s under Zaken. dogfood: 0. showcase: 3 of 24. Two need only the `view` keyword; one (`route.buk` `Map`) owns storage and needs restructuring. Corpus (test-biased): 475 owned structs hold views. |
| Verdict | Under Q2's 10% rule, the restriction passes for every codebase measured. typst (the compiler) is the one near the line: 8.0–9.8% of its structs at the upper bound. All restructuring together is about 3.1–4.2% of types without the static-view extension, and about 1.0–2.1% with it. The cost lands on compiler/layout engines, through the "view structs never own storage" rule, and on metadata-heavy code (reflection, built-in tables), through the lack of static views. The ban on views in owned structs costs almost nothing beyond what Rust already imposes. The static-view extension is justified. A "view struct with owned fields" relaxation is the more valuable second extension. A second dependency set is not justified. |

## 1. Method

### 1.1 Corpora

| Codebase | Domain | Source | Rust LOC scanned |
| --- | --- | --- | --- |
| core | language runtime library | rustup stable `library/core/src` | 155,646 |
| alloc | collections | `library/alloc/src` | 51,343 |
| std | OS library | `library/std/src` | 145,973 |
| syn 3.0.3 | parser library | cargo registry | 51,753 |
| clap 4.6 (clap, clap_builder, clap_lex) | CLI parsing library | cargo registry | 31,426 |
| ripgrep (6892bc2) | CLI application | `git clone --depth 1` | 47,995 |
| axum (86aa615) | web server framework | clone | 35,053 |
| typst (64c5e8c) | compiler / typesetter | clone | 151,815 |
| bevy (fe54404) | game engine / ECS | clone | 563,931 |

typst stands in for "compiler/tooling": a full pipeline from lexer through evaluator, layout and export, at a moderate size. rust-analyzer is too large. Bevy was added as the fourth clone because games/ECS is a domain Zaken targets. Without it, no measured codebase would show the ECS borrowing pattern. GUI, embedded and data processing were not cloned (4-repo limit). Their verdicts in §5 are argued, not measured.

Excluded: directories `tests`, `benches`, `examples`, `fuzz`, `docs`, `ui`, `target`; files `tests.rs` and `*_tests.rs`; `#[cfg(test)] mod … { }` blocks. Comments and string contents were blanked before matching.

Buk: `F:\Buk\lib` (Std), `F:\Buk\dogfood` (bsum, Rift, Weave), `F:\Buk\showcase\*.buk` (uncompiled sketches of intended style) and `F:\Buk\tests\corpus\run` (reported separately).

### 1.2 What was counted

- **Type declarations**: `struct`/`enum`/`union` with their generic list. A lifetime parameter is a top-level `'x` in the generic list, other than `'static`. Fields are split at top-level commas.
- **Role** of each lifetime type: a heuristic on the type name plus `impl Iterator for`/`impl Drop for` detection (12 roles, §2.2).
- **Fit as a Zaken `view struct`**: each field is classified as one of:
  - view (`&`, a raw pointer, or a lifetime-bearing type);
  - Copy (primitives, a small set of std Copy types, or a type that `#[derive(Copy)]` in the same codebase);
  - heap owner (`Vec`, `String`, `Box`, `HashMap`, `Arc`, `Rc`, `EcoString`, …);
  - container of views (a heap owner whose argument carries a lifetime);
  - bare generic;
  - other owned.
- **Owned structs** (no lifetime): fields with `&'static`; `'static` type arguments (`Cow<'static, str>`); `Rc`/`Arc` with `RefCell`/`Mutex`; `Weak`; raw pointers; `dyn Fn` fields.
- **Functions**: signature from `fn` to `{`/`;`. A borrow result means the return type has `&` or a non-static lifetime. Elision fails when a free function has two or more reference-or-lifetime inputs and a borrow result. Those are split into the output tied to two or more inputs ("union", Zaken `from(a, b)`) and tied to one input (Zaken `from(a)`).
- **Self-reference markers**: `PhantomPinned`, `ouroboros`, `self_cell`, `yoke`, `rental`, and manual `'static` laundering found by inspection.

Scripts and raw JSON: `C:\Users\k3nig\AppData\Local\Temp\claude\F--Buk\e45a9db7-89dd-4077-b359-85778daadc6e\scratchpad\census\` (`rust_census.py`, `viewfit.py`, `table.py`, `e3.py`, `buk_census.py`, `r_*.json`, `buk_full.txt`). That is a temporary directory; committing the scripts beside this report is a request to the coordinator, and §6 states what they do so that the counts can be replicated without them.

### 1.3 Limits (read before quoting a number)

- **Regex, not a parser.** Macros are counted as written. Bevy's proc-macro crates contain `quote!` bodies that look like signatures, which inflates Bevy's elision counts by perhaps 10–20. `macro_rules!` bodies are partly counted.
- **Role classification is name-based.** In a random spot check of 16 lifetime types across all codebases, 12–13 roles were right (about 75–80%). Mislabels were close neighbours: a ripgrep `Context` record labelled "context/state", core `Utf8Chunk` left as "other".
- **"Fits a view struct" is a range.** Copy-ness of types from other crates (`AssetId`, `UVec3`, `TextureFormat`, `ValidRawFd`) cannot be resolved by regex. The lower bound counts only known heap owners (61). The upper bound counts every unrecognised non-reference type (143). `#[derive(Copy)]` is detected per codebase, so the std scan cannot see core's Copy types, which inflates std's upper bound.
- **Survivorship bias.** Rust code has already been shaped by Rust's rules. Rust also forbids non-`'static` borrows in owned structs, so these counts measure **what Zaken loses relative to Rust**, not the latent demand for "views in any struct" that Buk's design serves. The Buk showcase is the better, if small, signal of that demand (§3).
- **Not measured:**
  - Restriction 3's "methods borrow all of `self`" rule. Rust has the same rule, so the loss relative to Rust is zero, but the demand was not counted.
  - How often Rust lifetime structs are stored in places Zaken forbids for view structs (globals, escaping closures, detached tasks). Rust forbids the same places for non-`'static` types, so the loss relative to Rust should be zero.

## 2. Rust results

### 2.1 Lifetimes per type

| Codebase | types | with lifetime | % | 1 lt | 2+ lt | 2+ as % of all types | hold `&'a mut` | `PhantomData` lifetime |
|---|---|---|---|---|---|---|---|---|
| core | 344 | 94 | 27.3% | 84 | 10 | 2.9% | 26 | 13 |
| alloc | 133 | 60 | 45.1% | 57 | 3 | 2.3% | 33 | 11 |
| std | 884 | 112 | 12.7% | 109 | 3 | 0.3% | 19 | 29 |
| syn | 270 | 33 | 12.2% | 32 | 1 | 0.4% | 3 | 3 |
| clap | 94 | 14 | 14.9% | 12 | 2 | 2.1% | 3 | 0 |
| ripgrep | 246 | 33 | 13.4% | 30 | 3 | 1.2% | 4 | 0 |
| axum | 247 | 16 | 6.5% | 16 | 0 | 0.0% | 2 | 0 |
| typst | 1,091 | 154 | 14.1% | 134 | 20 | 1.8% | 24 | 0 |
| bevy | 4,291 | 355 | 8.3% | 280 | 75 | 1.7% | 100 | 12 |
| **total** | **7,600** | **871** | **11.5%** | **754** | **117** | **1.5%** | **214** | **68** |

The library crates (core, alloc) are iterator-heavy, which is why they reach 27–45%. Applications sit at 6.5–14%. The server (axum) has the fewest, because its handlers and state are `'static` by design (`Arc<AppState>`).

### 2.2 Roles of lifetime-bearing types

| Role | core | alloc | std | syn | clap | rg | axum | typst | bevy | total | Zaken mapping |
|---|---|---|---|---|---|---|---|---|---|---|---|
| iterator/cursor | 50 | 23 | 50 | 17 | 4 | 2 | 3 | 5 | 58 | **212** | `view struct` + `Iterator` with `like(self)`, or `Cursor` |
| builder/formatter/adapter/sink | 12 | 1 | 6 | 11 | 3 | 7 | 8 | 12 | 49 | **109** | `view struct` holding `change` views; split if it owns buffers |
| guard (Drop + borrow) | 13 | 24 | 25 | 1 | 0 | 0 | 0 | 7 | 36 | **106** | `view struct` with `Drop` (allowed: §4.4 "Drops and views") |
| ECS accessor (`Res`, `Query`, `Mut`, `EntityRef`) | 1 | 1 | 0 | 0 | 0 | 2 | 0 | 1 | 83 | **88** | `view struct`; scoped to a system run |
| parser/lexer/view over input | 5 | 0 | 14 | 3 | 3 | 7 | 3 | 21 | 32 | **88** | `view struct` over `str`/`T[]` |
| IR node / record over input | 1 | 0 | 3 | 1 | 0 | 0 | 1 | 56 | 21 | **83** | `view struct`/`view enum`; `List[Item]` of views |
| context/state (compiler pass, layouter) | 1 | 1 | 3 | 0 | 1 | 2 | 0 | 37 | 30 | **75** | `view struct` **only if it owns nothing**; otherwise split (§4.1 example 3) |
| other | 1 | 0 | 5 | 0 | 0 | 4 | 1 | 7 | 32 | 50 | mostly view-over-input |
| raw-pointer/phantom view | 10 | 0 | 4 | 0 | 0 | 0 | 0 | 0 | 5 | 19 | Std-internal `unsafe` view types |
| event/result record | 0 | 0 | 0 | 0 | 0 | 9 | 0 | 5 | 3 | 17 | `view struct` |
| entry/handle into container | 0 | 9 | 2 | 0 | 3 | 0 | 0 | 2 | 0 | 16 | `change` view struct |
| error with borrowed data | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 1 | 6 | **8** | **rejected**: Zaken errors are owned; copy the context |

Iterators, guards, accessors, view-over-input, records and entries (about 530 of 871) are the classic scoped-borrow roles. They map to a `view struct` without design change. They are not long-lived application state.

### 2.3 Do lifetime structs fit a Zaken `view struct` as written?

04-memory.md §4.5: view structs "hold views and Copy data. They never own storage". This census assumes that text. If view structs were meant to allow owned fields, the text should say so, and the "needs split" column below would fall to near zero.

| Codebase | lt structs | fits as-is | bare generic field | container of views only | needs split | split % | of which: holds a known heap owner | of which: other non-Copy only |
|---|---|---|---|---|---|---|---|---|
| core | 91 | 86 | 3 | 0 | 2 | 2.2% | 0 | 2 |
| alloc | 57 | 48 | 2 | 2 | 5 | 8.8% | 0 | 5 |
| std | 107 | 94 | 0 | 3 | 10 | 9.3% | 5 | 5 |
| syn | 33 | 23 | 0 | 4 | 6 | 18.2% | 1 | 5 |
| clap | 13 | 11 | 1 | 0 | 1 | 7.7% | 0 | 1 |
| ripgrep | 26 | 16 | 2 | 0 | 8 | 30.8% | 1 | 7 |
| axum | 15 | 13 | 0 | 0 | 2 | 13.3% | 0 | 2 |
| typst | 113 | 48 | 2 | 16 | 47 | 41.6% | 32 | 15 |
| bevy | 325 | 245 | 7 | 11 | 62 | 19.1% | 22 | 40 |
| **total** | **780** | **584** | **17** | **36** | **143** | **18.3%** | **61** | **82** |

The "other non-Copy" column contains many false positives: Copy types from other crates, and core's `TaggedOption`/alloc's `Layout`. Treat the truthful split figure as **between 61 (7.8%) and 143 (18.3%) of lifetime structs**, which is **0.8–1.9% of all types**.

By role, the split rate (upper bound) is:
- context/state: 42%
- IR node / record: 31%
- parser/view-over-input: 30%
- builder/formatter: 25%
- guard: 21%
- ECS accessor: 11%
- iterator: 9%

Examples:
- typst `StackLayouter` (`Vec<StackItem>`, `Vec<Frame>`);
- typst `GridLayouter` (6 `Vec` fields next to `&'a` refs);
- typst `Composer` and `Distributor` (`Vec<Item<'a,'b>>`, footnote queue);
- ripgrep `StandardSink` (owns `Replacer<M>`, `Stats`, an `Interpolator`, next to `&'s mut Standard<W>`);
- bevy `LoadContext` (`HashSet`, `HashMap`, `Vec` next to `&'a AssetServer`).

"Container of views only" (36 structs) asks whether a `view struct` may hold `List[str]`. §4.1 classifies `List[str]` as a view kind, yet it owns a buffer. The proposal should say whether a view struct may hold one. This census counts these as fitting.

### 2.4 Two or more lifetimes (Restriction 2)

| Pattern | Count | Example | Under one dependency set |
|---|---|---|---|
| Bevy system parameters `<'w, 's>` (world + system state) | 55 | `Query<'w,'s,D,F>`, `Commands<'w,'s>`, `MessageReader<'w,'s,M>` | Both sources live for the whole system run. Merging them loses nothing in system bodies. |
| `&'x mut T<'y>` (mutable reference to a view, separate lifetimes to dodge invariance) | 40 | core `DebugStruct<'a,'b:'a>` holds `&'a mut Formatter<'b>`; alloc `DropGuard<'r,'a>` holds `&'r mut Drain<'a>`; typst `Composer<'a,'b,'x,'y>` | Zaken has no variance, so a `change Formatter` field with one union set is exact for scoped use |
| outlives-bounded only (`'b: 'a`) | 6 | std `thread::Scope<'scope, 'env: 'scope>`, core `VaList<'a,'f:'a>` | Collapses. Zaken's structured `scope` replaces `thread::Scope`. |
| independent sources | 16 | clap_lex `Split<'s,'n>` (haystack, needle); syn `StepCursor<'c,'a>`; ripgrep `StandardSink<'p,'s>` (path, printer); std `Copier<'a,'b>` (reader, writer); typst `DistributionSnapshot<'a,'b>`, `ShapingContext<'a,'b>` | Mostly harmless: both sources outlive the struct. It bites only when a result must outlive one of the sources. Inferred from the declarations and a few bodies, not a full read. |

Only a handful of the 16 rely on the separation:
- clap `Split` yields `&'s OsStr` that do not borrow the needle. Under one set, items would depend on the needle too. That is harmless for literal needles, which are static.
- syn `StepCursor` uses invariance as a soundness device for its `step` closure API. Zaken would need a different API shape.
- typst's flow layout (`Work<'a,'b>`, `Item<'a,'b>`). The source comments say the only interesting lifetimes are `'a` and `'b`: content and per-region data.

Only 4 functions in 45,308 return a tuple whose parts carry distinct named lifetimes. Two are in typst (`layout() -> (Frame, Option<MultiSpill<'a,'b>>)` and `handle_pair -> (&'a, &'b)`) and two in bevy. Zaken's "one dependency set per tuple result" affects about nothing.

### 2.5 `'static` views in owned structs (the proposed extension)

| Codebase | `&'static str` fields | `&'static [T]` | other `&'static T` | owned structs with any `&'static` | % of all types | `Cow<'static, str>` fields |
|---|---|---|---|---|---|---|
| core | 0 | 0 | 4 | 4 | 1.2% | 0 |
| alloc | 0 | 0 | 0 | 0 | 0% | 0 |
| std | 4 | 4 | 6 | 13 | 1.5% | 0 |
| syn | 1 | 1 | 0 | 2 | 0.7% | 0 |
| clap | 3 | 0 | 2 | 5 | 5.3% | 1 |
| ripgrep | 4 | 0 | 2 | 3 | 1.2% | 0 |
| axum | 1 | 0 | 1 | 2 | 0.8% | 0 |
| typst | 49 | 2 | 12 | 37 | 3.4% | 0 |
| bevy | 90 | 1 | 41 | 92 | 2.1% | 50 |
| **total** | **152** | **8** | **68** | **158** | **2.1%** | **51** |

What they are:
- **Metadata tables** (the majority). Examples:
  - typst `NativeFuncData { name: &'static str, title, docs, keywords: &'static [&'static str], … }`, `NativeTypeData`, `RequiredFieldData`;
  - bevy reflection `StructInfo`, `TypePathTable`, `VariantInfo` (names, docs), `TypeRegistry: HashMap<&'static str, TypeId>`;
  - ripgrep `HyperlinkAlias`, `FlagInfo`; std `io::SimpleMessage`.
- **Static singletons by reference**: std `Stdin`/`Stdout` (`&'static Mutex<…>`), core `RawWaker` vtable, ripgrep `&'static Encoding`, panic `Location<'static>`.
- **Literal-or-owned strings**: clap's hand-made `Str` enum `Static(&'static str) | Owned(Box<str>)`, bevy `Cow<'static, str>`/`CowArc<'static, str>` in names and asset labels.
- **Type-level markers, not storage**: Bevy `QueryData` structs with `&'static ComputedNode` fields. Bevy uses `'static` there as a type-level placeholder. A Zaken ECS would not spell queries this way.

Without the extension, each of these needs a `String` (one allocation per value at registration time) or a hand-made literal-or-owned enum. The number of structs is small (2.1%). But in the metadata-table pattern the coverage is 100%: every built-in table in typst and every reflection descriptor in bevy is written this way.

### 2.6 Owned structs that need restructuring for graph/closure reasons (Restrictions 3–4)

| Codebase | `Rc`/`Arc` + cell fields | `Weak` | raw pointer fields | `NonNull` | `dyn Fn` field ('static) | `dyn Fn + 'a` in lifetime struct |
|---|---|---|---|---|---|---|
| core | 0 | 0 | 19 | 2 | 0 | 0 |
| alloc | 0 | 0 | 3 | 15 | 0 | 0 |
| std | 2 | 0 | 70 | 21 | 4 | 1 |
| syn | 1 | 0 | 0 | 0 | 0 | 0 |
| clap | 0 | 0 | 0 | 0 | 0 | 0 |
| ripgrep | 1 | 1 | 0 | 0 | 2 | 0 |
| axum | 2 | 0 | 1 | 0 | 0 | 0 |
| typst | 2 | 0 | 2 | 1 | 1 | 1 |
| bevy | 31 | 2 | 3 | 6 | 20 | 3 |
| **total** | **39** | **3** | **98** | **45** | **27** | **5** |

- Reference-based graphs are already absent from Rust application code. typst uses `Arc` plus memoization, bevy uses `Entity` indices, and ripgrep uses neither. `Rc<RefCell>`/`Weak` graphs port to Zaken's `Shared`/`Weak`/`RefCell` unchanged. They are not "restructuring".
- Raw pointers are Std/FFI internals (std: 70) and stay `unsafe` Std code in Zaken.
- Stored callbacks are `'static` in 27 of 32 cases. They map to `take (A) => R`.
- The 5 borrowing ones are short-lived, e.g. bevy `DynParamBuilder` (`Box<dyn FnOnce(&mut World) -> … + 'a>`). They become a view struct holding a lambda by value.

### 2.7 Signatures: where Zaken needs `from(...)`

| Codebase | fns | return a borrow | methods returning a borrow | method result borrows a non-`self` param | free fn, borrow result, no ref input | free fn, 1 ref input (elides) | elision fails: result tied to 2+ inputs | tied to 1 input |
|---|---|---|---|---|---|---|---|---|
| core | 4,168 | 840 | 512 | 0 | 40 | 256 | 20 | 12 |
| alloc | 1,763 | 385 | 271 | 2 | 89 | 24 | 0 | 0 |
| std | 8,413 | 711 | 592 | 7 | 32 | 87 | 0 | 0 |
| syn | 3,094 | 78 | 51 | 0 | 14 | 12 | 0 | 1 |
| clap | 1,134 | 200 | 193 | 1 | 4 | 3 | 0 | 0 |
| ripgrep | 1,544 | 281 | 243 | 0 | 3 | 25 | 9 | 1 |
| axum | 950 | 71 | 64 | 0 | 1 | 6 | 0 | 0 |
| typst | 5,713 | 726 | 493 | 6 | 133 | 37 | 41 | 19 |
| bevy | 18,529 | 3,425 | 2,762 | 70 | 204 | 312 | 104 | 43 |
| **total** | **45,308** | **6,717** | **5,181** | **86** | **520** | **762** | **174** | **76** |

- **250 free functions** (0.55% of all functions) fail Rust elision. Each becomes `from(a, b)` (174) or `from(a)` (76) in Zaken. Examples:
  - ripgrep `strip_prefix(prefix: &'a P, path: &'a Path) -> Option<&'a Path>` becomes `from(prefix, path)`;
  - typst `collect(engine, bump: &'a Bump, children: &[Pair<'a>], locator: Locator<'a>, …) -> Vec<Child<'a>>` becomes `from(bump, children, locator)`;
  - ripgrep `trim_line_terminator(searcher, buf: &'b [u8], line) -> &'b [u8]` becomes `from(buf)`.
- **86 methods** return a borrow of a parameter other than `self` (bevy 70, mostly `&'w World` accessors). Zaken E1 defaults to `self`, so these need `from(world)`. Rust annotates the same functions.
- **520 free functions** return a borrow with no reference input. Their lifetime comes from the `impl` header, from `self` by value, or is `'static`. In Zaken these are `from()` (static) or rule G.
- **Zaken-only annotations.** E3 counts owned look parameters as sources. Of the 762 elided one-reference free functions, about 12 (2%; typst 6, bevy 4) also take a non-Copy owned parameter by value. Rust elides those, while Zaken would demand `from(x)`. Example: typst `access_dict(vm: &'a mut Vm, access: ast::FieldAccess) -> &'a mut Dict`.

In annotation burden, Zaken is at parity with Rust within about 0.03% of functions.

### 2.8 Self-reference

- typst `FontInner { ttf: ttf_parser::Face<'static>, data: Bytes }`, with a second instance for `rustybuzz::Face<'static>`. `ttf` points into `data` through `unsafe { slice::from_raw_parts }`, and a comment warns about field drop order. This is the only self-reference found. The search was not systematic beyond markers and `Face<'static>`-style `'static` laundering.
- No `ouroboros`, `self_cell`, `yoke` or `rental` in any scanned codebase.
- `PhantomPinned` appears 4 times, all inside core's `Pin`/future machinery. That machinery exists for compiler-generated self-referential futures, which Zaken's stackful tasks (07-concurrency §7, "first runtime: stackful lightweight tasks") do not create.

### 2.9 Restructuring totals against the Q2 threshold

| Codebase | types | needs split (view + owned state), low–high | `&'static` owned structs | borrowed errors | 2+ lt that rely on separation | self-ref | total without static extension | total with static extension |
|---|---|---|---|---|---|---|---|---|
| core+alloc+std | 1,361 | 5–17 | 17 | 1 | ≈1 | 0 | 1.8–2.6% | 0.5–1.4% |
| syn | 270 | 1–6 | 2 | 0 | 1 | 0 | 1.5–3.3% | 0.7–2.6% |
| clap | 94 | 0–1 | 5 | 0 | 1 | 0 | 6.4–7.4% | 1.1–2.1% |
| ripgrep | 246 | 1–8 | 3 | 0 | 0 | 0 | 1.6–4.5% | 0.4–3.3% |
| axum | 247 | 0–2 | 2 | 0 | 0 | 0 | 0.8–1.6% | 0–0.8% |
| typst | 1,091 | 32–47 | 37 | 1 | ≈3 | 1 | 6.8–8.2% | 3.4–4.8% |
| bevy | 4,291 | 22–62 | 92 (+≈40 more with only `Cow<'static>`, not included) | 6 | ≈2 | 0 | 2.8–3.8% | 0.7–1.6% |
| **all** | **7,600** | **61–143** | **158** | **8** | **≈8** | **1** | **3.1–4.2%** | **1.0–2.1%** |

Q2 says "10% of structs", so the same numerators are also divided by structs alone. Enum holders of `&'static` payloads (typst `CastInfo`, `Docs`, `SymbolInner`, `Tracepoint`) were removed by a heuristic, so these figures are approximate.

| Codebase | structs | static holders that are structs | restructuring / structs, without static ext. | with static ext. |
|---|---|---|---|---|
| core | 303 | 4 of 4 | 1.3–2.0% | 0.0–0.7% |
| alloc | 111 | 0 | 0.9–5.4% | 0.9–5.4% |
| std | 800 | 12 of 13 | 2.2–2.9% | 0.8–1.4% |
| syn | 225 | 0 of 2 | 0.9–3.1% | 0.9–3.1% |
| clap | 72 | 3 of 5 | 5.6–6.9% | 1.4–2.8% |
| ripgrep | 194 | 3 of 3 | 2.1–5.7% | 0.5–4.1% |
| axum | 201 | 2 of 2 | 1.0–2.0% | 0.0–1.0% |
| typst | 824 | 30 of 37 | **8.0–9.8%** | 4.4–6.2% |
| bevy | 3,637 | 77 of 92 | 2.9–4.0% | 0.8–1.9% |

No codebase crosses the 10% threshold under either denominator, but the compiler comes close: typst sits at 8.0–9.8% of structs at the upper bound, just under the line. Two changes bring it well under:
- the static-view extension takes it to 4.4–6.2%;
- the mixed-view-struct relaxation (§5.2 item 2) removes most of the rest.

clap's rate is high only because its small type count is dominated by the `&'static str` pattern.

## 3. Buk results

### 3.1 Std, dogfood, showcase

| Tree | type declarations (struct/enum + union) | hold views | already `view struct` | owned structs holding views |
|---|---|---|---|---|
| lib/ (Std) | 124 + 69 unions (193) | 9 (4.7%) | 6 | 3 |
| dogfood/ (bsum, Rift, Weave; 1,198 lines) | 13 | 0 | 0 | 0 |
| showcase/*.buk | 24 | 3 (12.5%) | 0 | 3 |

No union in any tree has a view payload. dogfood mentions views 28 times, all in locals and parameters (`OsStringView` arguments, spans), which Zaken allows.

| Case | Location | Fields | Zaken verdict | Rewrite |
|---|---|---|---|---|
| `CStr` | `F:\Buk\lib\Std.Platform\src\linux.buk:345`, `windows.buk:442` | `Bytes: Span[u8]` | accept as-is | `view struct CStr { bytes: byte[] }` |
| `DirectoryEntryValue` | `Std.Platform\src\linux.buk:524`, `windows.buk:685` | `Name: Span[u8/u16]`, two `bool` | accept as-is | `view struct` |
| `NativeTextValue` | `Std.Sys.Arguments\src\linux.buk:14`, `windows.buk:16` | `Units: Span`, `Start`, `Count` | accept as-is | `view struct` |
| `MutexGuard[T]` | `Std.Sync\src\sync.buk:162` | `Native: NativeMutex` (opaque i64/pointer handle), `Protected: MutView[T]` | needs `view struct` | `view struct MutexGuard[T] { native: NativeMutex; protected: change T }` with `Drop`. 04-memory §4.8: "Guards are views". |
| `ReadGuard[T]`, `WriteGuard[T]` | `Std.Sync\src\sync.buk:282`, `:298` | `NativeRwLock` + `View[T]`/`MutView[T]` | needs `view struct` | same |
| `ThreadScope[E]` | `Std.Thread\src\thread.buk:110` | already `view struct`; no view fields (a pointer handle) | accept | — |
| `Author` | `F:\Buk\showcase\gitwho.buk:18` | `Name: StringView`, `Commits: u32` | needs `view struct` | `view struct Author { name: str; commits: int }`. `List[Author]` stays local to `Main`. |
| `Row` | `showcase\wordfreq.buk:22` | `Word: StringView`, `Count: usize` | needs `view struct` | same pattern |
| `Map` | `showcase\route.buk:37` | `Names: List[StringView]`, `Ids: HashMap[StringView, usize]`, `Roads: List[List[Road]]` | **needs restructuring** | It owns `Roads`, so it cannot be a view struct (§4.5). Options: (a) owned copy, `names: List[String]` and `ids: Map[String, int]`, one allocation per city; (b) split into an owned `Graph { roads }` and a `view struct Names { names: List[str]; ids: Map[str, int] }` returned beside it. See §4.1 example 6. |

No guard is stored in an owned struct anywhere in lib/, dogfood/ or showcase/. A search for `MutexGuard|ReadGuard|WriteGuard` outside `Std.Sync` finds nothing.

Std is therefore 3 keyword changes and 0 restructurings. The showcase, the best available proxy for latent demand because it is written in Buk's intended style, is 2 keyword changes and 1 restructuring in 24 types (4%).

### 3.2 Corpus (`tests\corpus\run`; heavily biased toward borrow edge cases)

| Metric | Count |
|---|---|
| type declarations | 2,898 (2,656 structs, 242 enums) |
| declared `view struct` | 217 |
| declarations with view fields | 657 (22.7%) |
| … already `view struct` | 182 (125 with 1 view field, 56 with 2, 1 with 3) |
| … owned structs holding views | 475 (446 with 1 view field, 29 with 2) |
| field types in owned holders | 282 `MutableSpan`, 166 `Span`, 54 `MutView`, 2 `StringView` |
| top directories | memory-safety 201 (+51 view), view-write-landing 55, borrow-precision 43 (+12), borrow-core 34 (+13), relations 5 (+34), borrow-joins 2 (+26) |

These programs exist to exercise Buk's inferred backing for views inside ordinary structs (`Holder { Data: MutableSpan[i32] }`), which is exactly the mechanism Zaken removes. Under Zaken each of the 475 becomes a `view struct` or is deleted as out of scope. The 57 multi-view-field view structs, such as `Pair { Left: Span; Right: Span }` in `relations\el1-slot-partial-facts.buk`, test per-field backing facts that Zaken merges into one set. The corpus measures test design, not program demand, and should not feed the verdict.

## 4. Rewrite cost

### 4.1 Seven representative patterns

**1. Iterator with two borrowed inputs (clap_lex `Split<'s,'n>`, `ext.rs:247`).** One set; zero cost.

```rust
pub struct Split<'s, 'n> { haystack: Option<&'s OsStr>, needle: &'n str }
impl<'s> Iterator for Split<'s, '_> { type Item = &'s OsStr; /* … */ }
```
```zaken
// corpus: accept
view struct Split {
    haystack: ?str
    needle: str
}
// Iterator: Next(change self): ?str like(self) — items inherit haystack AND needle
```
Cost: 0 lines beyond syntax, no runtime cost. The loss is that items now also depend on `needle`. That matters only when the needle is a temporary dropped before the items are used. For literal needles (`from()`, static) it never matters.

**2. Formatter builder (core `DebugStruct<'a, 'b: 'a>`, `fmt/builders.rs:84`).** Collapse.

```rust
pub struct DebugStruct<'a, 'b: 'a> { fmt: &'a mut Formatter<'b>, result: Result, has_fields: bool }
```
```zaken
// corpus: accept
view struct DebugStruct {
    fmt: change Formatter
    result: ?FmtError
    hasFields: bool
}
```
Cost: 0. Zaken has no variance, so the second lifetime, which exists only to dodge `&mut` invariance, has no counterpart. The same holds for all 40 `&'x mut T<'y>` types and alloc's 3 `DropGuard<'r,'a>`.

**3. View plus owned state (ripgrep `StandardSink<'p,'s,M,W>`, `printer/src/standard.rs:638`).** This is the common rejected case.

```rust
pub struct StandardSink<'p, 's, M: Matcher, W> {
    matcher: M, standard: &'s mut Standard<W>, replacer: Replacer<M>,
    interpolator: hyperlink::Interpolator, path: Option<PrinterPath<'p>>,
    start_time: Instant, match_count: u64, binary_byte_offset: Option<u64>,
    stats: Option<Stats>, needs_match_granularity: bool,
}
```
```zaken
// corpus: accept
struct SinkState[M] {                 // owned: survives the search
    matcher: M
    replacer: Replacer[M]
    interpolator: Interpolator
    startTime: Instant
    matchCount: int
    binaryByteOffset: ?int
    stats: ?Stats
    needsMatchGranularity: bool
}
view struct StandardSink[M, W] {      // scoped: one per searched file
    state: change SinkState[M]
    standard: change Standard[W]
    path: ?PrinterPath
}
```
Cost: about 10–15 lines (a new type, a constructor that builds the view over the state, and `self.state.x` in roughly 40 field accesses). No runtime cost, because the extra indirection is a pointer the optimiser usually folds. Readability is neutral to slightly worse. This pattern covers the 61–143 "needs split" structs and dominates typst's layout contexts (`StackLayouter`, `GridLayouter`, `Composer`, `Distributor`). It would disappear if a `view struct` could own non-view fields while its view fields share one set. Section 5.2 recommends exactly that.

**4. `'static` metadata table (typst `NativeFuncData`, `foundations/func.rs:702`; bevy reflection).**

```rust
pub struct NativeFuncData { pub name: &'static str, pub title: &'static str,
    pub docs: &'static str, pub keywords: &'static [&'static str], /* … */ }
```
Zaken today, with no static views in owned structs:
```zaken
// corpus: accept
struct NativeFuncData {
    name: String                 // allocated once at registration
    title: String
    docs: String
    keywords: List[String]
}
```
Zaken with the extension:
```zaken
// corpus: accept
struct NativeFuncData {
    name: static str
    title: static str
    docs: static str
    keywords: static (static str)[]
}
```
Cost without the extension:
- 0 lines changed, but every literal becomes `String.From("…")`, about 4 call-site edits per entry;
- one allocation per field at start-up. For typst that is a few thousand small allocations;
- every `const`-table definition becomes runtime initialisation, which loses the "data in `.rodata`" property and the `const` construction of the table.

The last point is the real cost, more than the allocation. The extension costs nothing at run time.

**5. Self-referential owner (typst `FontInner`, `text/font/mod.rs:44`).**

```rust
struct FontInner { index: u32, info: FontInfo, ttf: ttf_parser::Face<'static>, data: Bytes }
// `ttf` points into `data` via unsafe slice::from_raw_parts
```
```zaken
// corpus: accept
struct FontInner {
    index: int
    info: FontInfo
    data: Bytes                          // shared, immutable
    tables: FaceTables                   // owned offsets/ranges parsed once

    func Face(self): Face {              // E1: borrows self; cheap re-wrap of ranges
        return Face.FromTables(self.data.AsBytes(), self.tables)
    }
}
```
Cost: about 15–30 lines, depending on how much of `Face` must be cacheable as offsets. Runtime: a re-wrap on each access, cheap if `Face` is a thin view over precomputed table offsets and expensive if it re-parses. Readability improves: the `unsafe` and the comment about drop order go away. This is one case in 1.23M lines.

**6. Map of borrowed names next to owned data (Buk `showcase\route.buk:37`).**

```buk
struct Map { Names: List[StringView]; Ids: HashMap[StringView, usize]; Roads: List[List[Road]]; }
```
Option A, owned copy (simplest):
```zaken
// corpus: accept
struct Map {
    names: List[String]
    ids: Map[String, int]
    roads: List[List[Road]]
}
```
Option B, keep zero-copy by splitting:
```zaken
// corpus: parse
struct Roads { adj: List[List[Road]] }
view struct Cities { names: List[str]; ids: Map[str, int] }
func Load(text: str, in alloc): (Cities, Roads) fails … { … }   // E3: text is the only source
```
Cost: Option A is about 3 lines plus `String.From(name)` in `City()`, and one allocation per distinct city, which is negligible next to parsing. Option B is about 10 lines plus a second value at every call site; the tuple has one dependency set, which is fine here. Readability: A is better, B is equal. The showcase comment "the graph is plain arrays" shows this program already uses indices for the graph itself.

**7. Lock guard (Buk `Std.Sync\src\sync.buk:162`; Rust `MutexGuard<'a,T>`).**

```buk
@move_only @must_drop … export struct MutexGuard[T] { Native: NativeMutex; Protected: MutView[T]; … }
```
```zaken
// corpus: accept
export view struct MutexGuard[T] {
    native: NativeMutex
    protected: change T
    export func Value(change self): change T { return self.protected }
}
```
Cost: one keyword. No runtime cost. The 106 Rust guards and Buk's 3 behave the same.

**8. ECS system parameter (bevy `Query<'w, 's, D, F>`).**

```rust
pub struct Query<'world, 'state, D: QueryData, F: QueryFilter = ()> {
    world: UnsafeWorldCell<'world>, state: &'state QueryState<D, F>, last_run: Tick, this_run: Tick }
```
```zaken
// corpus: accept
view struct Query[D, F] {
    world: WorldCell          // view of the World
    state: view QueryState[D, F]
    lastRun: Tick
    thisRun: Tick
}
```
Cost: 0. Items would depend on both world and state. Both live for the system run, so systems are unaffected. Bevy's internal executor plumbing (`get_param<'w,'s>`) loses the ability to hand out world-lifetime items that outlive a state borrow. Nothing in the user-facing API appears to need that. This is inferred from the type structure (both sources live for the system run); the bodies of `iter_inner`, `get_inner` and `reborrow` were not read to verify it.

### 4.2 Cost summary

| Pattern | Frequency (Rust, all types) | Lines changed | Runtime | Readability |
|---|---|---|---|---|
| Pure scoped view (iterator, guard, accessor, parser) | ≈7.7% (584 structs) | 1 keyword | none | same |
| 2+ lifetimes that collapse | ≈1.3% (101) | delete lifetimes | none | better |
| View plus owned state | 0.8–1.9% (61–143) | 10–30 per type; field paths | none (pointer folds) | slightly worse |
| `&'static` fields without the extension | 2.1% (158) | per literal `String.From` | one allocation each; loses `const` tables | worse |
| Borrowed error payload | 0.1% (8) | copy fields into the error | one copy on the failure path | same |
| 2+ lifetimes that rely on separation | ≈0.1% (≈8) | API reshape | none | worse locally |
| Self-reference | 0.01% (1) | 15–30 | possible re-wrap | better (no `unsafe`) |
| Graphs via `Shared`/`Weak` | 0.5% (42 fields) | none (same Std types) | same as Rust | same |
| Graphs via handles (where Buk/Rust use references) | not observed in these codebases | about 1 line per access | 4–6 instructions per `pool[h]` (04-memory §4.7) | slightly worse |

## 5. Verdict

### 5.1 By domain

| Domain | Evidence | How hard it feels | Main pressure point |
|---|---|---|---|
| CLI tools | ripgrep, clap: lifetime types 13–15%, about 75% fit a view struct, static strings in flag tables | **Low** | static strings in flag/alias tables (clap `Str`, ripgrep `FlagInfo`), and sinks that mix state and views |
| Servers | axum: 6.5% lifetime types, 0 multi-lifetime, everything `'static` | **Very low** | none. Handlers and state are already owned/`Arc`. Async borrow across `await` is easier with stackful tasks than with Rust futures. |
| Compilers / parsers / layout engines | typst: 41.6% of lifetime structs (upper bound) mix views and owned state; 37 static-metadata structs; 20 multi-lifetime types; the one self-reference; syn: 18% split | **Highest** | "view struct never owns storage": every pass context that holds `&'a Arena` plus its own `Vec`s must split. Built-in tables need static views. |
| Data processing | wordfreq/gitwho/route showcase: views in rows and keys, short-lived | **Low** | rows of borrowed keys are fine as view structs. Only a mixed aggregate (route `Map`) needs a copy or split. |
| Games / ECS | bevy: 55 `'w,'s` params collapse safely; 62 split candidates (1.4%); 92 static-metadata structs (reflection); `Entity` indices already used for graphs | **Low–medium** | reflection metadata (static views) and cache/scratch structs mixing `Vec` with borrows |
| GUI / event systems | not measured | **Probably medium** | Long-lived callbacks capturing borrowed widget state are exactly Restriction 4. Rust GUIs avoid it the same way Zaken would (`'static` closures plus `Rc<RefCell>` or message enums), so the loss versus Rust is near zero, but the loss versus Buk's design is real. |
| Embedded | not measured; std's xous/sgx platform code has `&'static [u8]` and `&'static mut UserRef` fields | **Probably medium–high without static views** | `&'static mut` peripheral and buffer handles stored in driver structs (the embassy/`static_cell` idiom). That needs static *mutable* views, not only `static str`. |

### 5.2 Extensions

1. **Static views in owned structs: justified.**
   - The pattern is 2.1% of all types, but it is the only form of metadata tables: typst's native registry, bevy reflection, clap and ripgrep flag tables, std error messages.
   - Without it, Zaken loses `const` tables, not just a few allocations.
   - It is cheap to make sound: `from()` already denotes static storage, and Containment already allows it in constants.
   - Recommended shape: allow `static str`, `static T[]` and `static view T` fields in owned structs, with `from()` checked at construction.
   - Consider a Std `Text` enum (`static str | String`) to replace clap's hand-rolled `Str` and Rust's `Cow<'static, str>` (51 fields).
   - `static change T` (embedded) should be a separate, later decision.
2. **A view struct that may own non-view fields: the extension the data supports most.**
   - 61–143 Rust structs (7.8–18.3% of lifetime structs, 25–42% of compiler contexts) are rejected only because a borrowing context also owns a `Vec` or a counter.
   - Allowing owned fields in a `view struct`, still one dependency set, still not storable in owned structs, would remove the split rewrite (example 3) and the showcase `Map` case without touching the soundness argument. The view fields keep one set, and owned fields drop with the struct.
   - If the current text was not meant to forbid this, clarify §4.5. Also state whether `List[str]` counts as a view field (36 structs depend on that answer).
3. **Two dependency sets: not justified.**
   - 101 of 117 multi-lifetime types collapse without loss.
   - About 8 types (0.1%) rely on the separation, and each has a local workaround.
   - The cost (named sets or positional sets in signatures, and their effect on rule E and on W1–W3) is far larger than the benefit.
4. **Borrowed errors (8 types):** keep them owned. The cost is one copy on the failure path.
5. **Self-references (1 case):** no feature needed. Store offsets or ranges.

### 5.3 How critical overall

Against Rust, Zaken's borrowing restrictions add little: the main measurable losses are static views and mixed view structs. Rust already forbids non-`'static` borrows in owned structs, already borrows all of `self` in methods, and already pushes graphs to indices and `Rc`. The measured extra restructuring is 3.1–4.2% of types without the static extension and 1.0–2.1% with it. That is under Q2's 10% line in every codebase. The exception to "well under" is the compiler: typst reaches 6.8–8.2% of all types and 8.0–9.8% of structs. The two recommended extensions bring it to about 3–5%.

Against Buk's design, which lets any struct hold views with inferred backing, the loss is larger in principle. In practice it is small too:
- Buk's Std uses that freedom in 3 guards;
- dogfood uses it nowhere;
- the showcase uses it in 3 of 24 types, one of which needs a real rewrite.

The corpus's 475 owned holders exist to test the mechanism, not because programs need it.

Uncertainty:
- the counts are regex-based (±10–20% on any cell; role labels about 75–80% accurate);
- the Copy-ness of external types widens the split range by a factor of 2;
- GUI and embedded are argued, not measured;
- Rust code is pre-shaped by Rust's rules, so latent demand for views in long-lived structs (the Buk freedom) is underestimated. The only direct measure of that demand is the small Buk showcase.

## 6. Replication protocol and the parsed follow-up audit (R2-4)

### 6.1 Replicating this census

| Input | Pin |
| --- | --- |
| Rust `core`, `alloc`, `std` | `library/` of the rustc 1.93.0 (2026-01-19) `rust-src` component |
| `syn`, `clap` | crates.io `syn-3.0.3`; `clap-4.6.6`, `clap_builder-4.6.6`, `clap_lex-1.1.0` |
| ripgrep, axum, typst, bevy | `git clone --depth 1`, then check out `6892bc2`, `86aa615`, `64c5e8c`, `fe54404` |
| Buk | `F:\Buk` at `3cf422e1c`: `lib/`, `dogfood/`, `tests/corpus/run` from `git ls-files`; `showcase/` is untracked and is recorded with its file list and SHA-256 hashes, or excluded |

Procedure, per corpus:
1. Walk the source tree. Skip the directories `tests`, `benches`, `examples`, `fuzz`, `test-data`, `testdata`, `ui`,
   `target`, `.git` and `docs`, and the files `tests.rs` and `*_tests.rs`.
2. Remove block comments, then `//` comments outside strings. Replace string literal contents with `""` and char
   literals with `'c'`. Remove `#[cfg(test)] mod name { … }` blocks by brace matching.
3. **Type declarations:** every `struct`, `enum` and `union` with its generic list. A lifetime parameter is a
   top-level `'x` other than `'static` in that list. Split fields at top-level commas, and classify each field as in
   §1.2.
4. **Functions:** each `fn` signature up to `{` or `;`. A borrow result has `&` or a non-static lifetime in its return
   type. Elision fails for a free function with two or more reference-or-lifetime inputs and a borrow result.
5. Emit one JSON record per declaration and per function, and aggregate them into the tables of §2.
6. **Buk:** the declaration regex is
   `^\s*(@\w+(\([^)]*\))?\s+)*((export|internal)\s+)?(view\s+)?(struct|enum|resource)\s+(\w+)` with its body
   found by brace matching, and a field holds a view when its type names `Span`, `MutableSpan`, `View`, `MutView`,
   `StringView`, `OsStringView`, `Utf8View`, `TextView` or `CStr`. Report distinct types as well as declarations, so
   that one type declared per platform counts once.

Acceptance: a rerun reproduces every table cell within ±5% and every per-codebase total exactly. A difference is a
finding against this report, never a silent update.

### 6.2 The parsed follow-up audit (verification of D-Q2, due before M2)

| Item | Specification |
| --- | --- |
| Tool | A Rust program over `syn` 2.x with the `full` and `visit` features, so macros are left unexpanded but every item and body is parsed; `rustc -Zunpretty` is not used |
| Corpora | The nine of §6.1 at the same pins, plus one graph-heavy corpus (`petgraph`, latest release, pinned at audit time) and one parser-heavy corpus (`oxc_parser` with `oxc_ast`, an arena-allocated AST with lifetimes, pinned at audit time) |
| Bodies | Per function: whether a borrow is held across a call that mutates its source; whether two `&mut` borrows of disjoint fields reach one method call through `self`; borrows of temporaries kept past their statement |
| Call sites | Calls that pass both a `&mut` place and a borrow derived from the same place; calls through closures whose result borrows a captured variable (the D-110 loss) |
| Placement | References stored in owned fields, statics, `thread_local!`, channels (`Sender<&T>`), `Box<dyn Fn + 'a>` and collections that outlive their source |
| Declarations | Rerun §2, now by parse; methods that return the struct's own lifetime `'a` (the `like(self)` sites of D-111) |
| Output | JSON per corpus, the tables of §2 by parse, and the per-KLOC rates of each restructuring pattern of 04 §4.9 |
| Verdict rule | D-Q2's 10% rule applied per corpus to the patterns of 04 §4.9. A corpus above 10% reopens the restriction by a new decision with the measured cause. |
| Gate | Before M2; D-Q2 stays "decided, verification pending" until it runs (D-120) |

