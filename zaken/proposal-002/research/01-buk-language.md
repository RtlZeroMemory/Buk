# 01 — Buk language audit: where the complexity comes from, and what to keep

Research input for the Zaken proposal. Repository `F:\Buk`, `main` at `3cf422e1c`, read on 2026-10-26.
Read-only; every fact cites `path:line`. **Interpretation** is labelled as such. State classes:
**works** (compiles and runs; corpus or ledger evidence), **partial**, **designed** (in `language/*.md`, not
implemented), **planned** (roadmap only), **unknown**. `showcase/*.buk` is never cited as Buk today.

## 0. Headline numbers

| Measure | Value | Source |
| --- | --- | --- |
| Language spec | 10,595 lines in 28 `language/*.md` | `wc -l language/*.md` |
| Largest language docs | metaprogramming 883 (+ meta-examples 532), borrowing 736, source-ergonomics 702, generics-interfaces 619, syntax 589, types 583, modules-packages 560, grammar 528, callables 514 | same |
| Borrow spec incl. solver doc | borrowing.md 736 + compiler/borrow-solver.md 1,855 + ownership.md 407 = 2,998 lines | `wc -l` |
| Compiler F# | 259,473 lines (CONTEXT.md still says ~168K); Buk.Semantics 122,372, Buk.Mir 76,032 | `find src -name '*.fs' \| xargs cat \| wc -l` |
| Borrow-named F# files | 29,478 lines (lower bound: borrow logic also lives in MirFacts, MirRelationInference, MirContracts...) | grep on file names `borrow\|relation\|provenance\|loan` |
| Std (Buk) | 9,167 lines | `wc -l lib/**/*.buk` |
| Corpus | 5,944 `.buk` (run 2,756, fail 3,170, check 18) in 243 subdirectories | `find tests/corpus` |
| Corpus in borrow-programme directories | **4,494 of 5,944 (75.6 %)** (`memory-safety` alone: 1,366 fail + 916 run) | dirs matching `borrow\|memory\|relation\|view\|loan\|alias` |
| Decision log | 562 non-separator rows (incl. per-table header rows; 636 lines starting with `\|`) | `development/decision-log.md` |
| Slice specs | 373; 54 `BORROW-*`, 85 whose name contains borrow/memory-safety/relation/view/callable | `ls roadmap/slices` |
| Lexer reserved keywords | **58** | `src/Buk.SourceSyntax/Syntax.fs:805-865` |
| Grammar word terminals | 78 quoted words (76 excluding `_` and `e`) | `grep -o '"[a-z_]+"' language/grammar.md` |
| Diagnostic codes | 892 distinct codes in 16 families; SEM 345 (up to SEM421), SYN 131, BKI 124, MIR 82, HIR 68, PRJ 31 | grep `\b[A-Z]{2,5}\d{3}\b` over `src/**/*.fs`, filtered to diagnostic families |
| Ledger rows | 56 language capabilities: 21 validated, 22 implemented, 3 implementation-active, 9 designed-implement-later, 1 designed-foundation-required | `status/language-capabilities.json:4-59` |
| Fact lists written in all of Std | **4** (`kernel.buk:50`, `:198`, `:242`, `thread.buk:49`) plus one associated relation (`kernel.buk:196`) | grep `borrows(\|backed_by(\|applies(\|relation` in `lib/` |

**Interpretation.** The spec, the compiler and the tests are dominated by one subsystem: borrowing/relations and
its interactions with ownership, generics, failure and cleanup. Three quarters of the corpus is borrow
evidence, yet first-party Std needed only four written fact lists. The public-contract machinery is very large
relative to what ordinary code ever spells.

## 1. Concept inventory

### 1.1 Keywords

The lexer reserves 58 words (`Syntax.fs:807-864`): `module import as export internal func return fails fail
catch attempt try panic trap let var if else while for await suspends always in loop break continue defer use
scratch true false not and or sealed struct view enum flags union match is const type relation interface
opaque erased conform to requires change take using trusted unsafe extern`.

Grammar words that are **contextual** (parsed by position, not reserved): `must_drop` (`grammar.md:320-326`),
`self`, `into`, `copy` (capture modifier, `grammar.md:259`), `with` (product update, `grammar.md:224`),
`scoped`/`escaping`/`noalloc`/`nonblocking`/`no_panic`/`no_trap` (callable prefixes and callback facts,
`grammar.md:65-71`, `169-174`), `open` (`grammar.md:97-99`), `static`, `capability` (`grammar.md:129-133`).
**Designed, not admitted:** `yield`, `yields`, `next` (generators, `grammar.md:499-528`), `quote` and `$`
splices (Meta, `grammar.md:334-370`, "describe accepted design; they do not assert parser implementation").

Total surface vocabulary a reader meets: ~58 reserved + ~18 contextual/designed words + 13 attributes in use
(below) + ~25 fact/relation spellings. **Interpretation:** Rust has about 38 strict keywords; Buk's reserved set is
already larger before counting fact vocabulary.

### 1.2 Inventory table

Spec size = lines of the owning `language/*.md` (whole doc unless noted).

| Concept | Meaning (one line) | State | Evidence | Spec |
| --- | --- | --- | --- | --- |
| Declarations: `func`, `struct`, `view struct`, `enum`, `flags enum`, `union`, `unsafe union`, `opaque`, `sealed`, `interface`, `conform ... to`, `type` alias, `const`, `capability`, `unsafe static` | nominal algebraic core | works (capability decl: designed, 0 uses in lib/corpus) | `grammar.md:41-147`; ledger `lang.algebraic-core` validated (`language-capabilities.json:10`) | types 583 |
| Visibility `export`/`internal`/private | module-private default | works | `constitution.md:67-69`; `lang.multi-file-packages` (`:50`) | modules 560 |
| Name-first slots `value: T` | uniform declaration shape | works | `lang.name-first-declarations` (`:45`) | grammar §488 |
| `let` / `var` / `use` / `_ =` bindings | immutable, mutable, cleanup-registered, discard | works | `grammar.md:182-185`; `lang.mustdrop-use-static-cleanup` (`:19`) | ownership 407 |
| Value `if`, block arms, `match`, `is`, `is not`, or-patterns, `name @ p` | expression control | works | `lang.value-control` (`:54`), `lang.pattern-alternatives` (`:55`), `lang.surviving-pattern-bindings` (`:39`) | control-patterns 286 |
| `and`/`or`/`not` | word Boolean operators | works | `grammar.md:211-222`; bsum `aggregate.buk:112,140` | — |
| Look / Change / Take | read / exclusive mutate / own | works | `lang.ownership-modes` validated (`:12`) | ownership 407 |
| Call-site markers `change x`, `take x` | visible authority | works | `ownership.md:14-19`; bsum `aggregate.buk:125-161` | ownership |
| `take x with { ... }` | consuming product update | works | `grammar.md:224`; `tests/corpus/run/borrow-precision/g3b4-fr27-loop-carried-update.buk:17` | — |
| Receivers `self` / `change self` / `take self` | mode in declaration, no call marker | works | `grammar.md:75`; `constitution.md:89-91` | ownership |
| Copy / MoveOnly (`@move_only`) | Copy-aware transfer; move-only types | works | `ownership.md:57-69`; 456 `@move_only` uses | ownership |
| `fails E`, `fail`, `catch`, `attempt`, `try` | typed failure as a control edge | works | `lang.typed-failure` validated (`:13`), `lang.try-marker` (`:57`) | failure 248 |
| Failure sets `fails A \| B`, bare `fails` | n-ary, normalized; private inference | works | `lang.failure-sets` (`:56`); `tests/corpus/run/failure-set-partial-catch.buk` | failure |
| `From[S]` propagation conversion, `@derive(From)` | one direct conversion on propagation | works | `failure.md:22-29`, `:82-89`; `lang.derive` (`:58`) | failure, derivation 218 |
| `panic` / `trap` | controlled cleanup exit vs fatal | works | `lang.panic-trap` validated (`:14`) | failure |
| MustDrop (`@must_drop`), `use`, `@cleanup` | semantic obligation, cleanup fallback | works | `lang.mustdrop-use-static-cleanup` (`:19`); 914 `@cleanup`, 774 `@must_drop` | ownership |
| Fallible `Finish`/`Commit` | domain finalization, distinct from cleanup | works (pattern) | `ownership.md:169-171`; `lang.fallible-take-disposition` (`:21`) | ownership |
| Five failure dispositions (Returned/Transferred/Discharged/Committed/Reclaimed) | every fallible Take proves one per edge | works (with SEM174 gap) | `ownership.md:173-194`; blocker at `language-capabilities.json:54` | ownership |
| `Discharge[T]` + `@default_noop` + `using discharge:` | fallback policy for abandoned elements | works | `ownership.md:218-268`; 126 run files mention Discharge; `kernel.buk:238-246` | ownership |
| StorageReclaim | compiler-owned backing release | works | `lang.storage-reclaim-system-allocation` (`:17`) | ownership, memory |
| `defer` | LIFO infallible Unit action | works | `lang.lexical-defer-copy-actions` (`:18`) | ownership |
| `must_drop func take` callables | obligation-bearing closure environment | works (implemented) | `lang.callable-environment-disposal` (`:20`); 355 run files | callables 514 |
| `in storage: Allocator`, `in:`, forwarding | explicit allocation destination | works | `lang.allocation-routing` validated (`:15`); bsum `main.buk:22-24,95-102` | memory 204 |
| `into:` | caller-owned destination | partial (5 corpus files) | grep `into:` | memory |
| `scratch N as t { }` | bounded lexical storage | works | S07 evidence in `language-capabilities.json:15,17` | memory |
| `Arena`, `in: arena` | grouped regional lifetime, reset/rewind | **designed** (0 occurrences in lib and corpus) | `memory-allocation.md:24-33,58-66`; CONTEXT.md:87 lists "HashMap and Arena" as missing | memory |
| `Pool[T]`/`Handle[T]` | generational identity | designed (0 uses) | `memory-allocation.md:31` | memory |
| `View[T]`, `MutView[T]`, `Span`, `MutableSpan`, `view struct` | non-owning views; MoveOnly write tokens | works | `borrowing.md:11-37`; `lang.borrow-core` validated (`:23`), 463 files with `view struct` | borrowing 736 |
| Inferred in-body borrowing (NLL, two-phase Change) | no lifetime syntax | works (22 accepted-wrong-code defects on main) | `borrowing.md:42-67`; `10-diagnosis.md:11` | borrowing |
| Boundary relation atoms (12) | finite public borrow algebra | partial: 4 atoms produced by nothing | `borrowing.md:91-124`; `findings/w1-semantics.md:110` | borrowing + solver 1,855 |
| Normal presentations (5) `.SharedFrom` ... | sugar over atoms | partial (`.RetainedBy` vacuous) | `borrowing.md:648-668` | borrowing |
| Associated `relation` + `applies(...)` | generic lending (Iterator) | works | `kernel.buk:196-198` | borrowing, iteration |
| ItemRelation presets (6) | `.Independent .StableShared .SharedLend .ExclusiveLend .ExclusivePartition .Forwarded` | partial (`.ExclusivePartition` admitted without proof) | `iteration.md:42-76`; `10-diagnosis.md:150` | iteration 371 |
| Access summaries, `Disjoint` | write ceilings; split views | partial ("no production CFG Disjoint join") | `lang.borrow-finish` implemented with blocker (`:30`) | borrowing |
| `Shared[T]`/`Weak[T]` | refcounted claims | works | `lang.shared-weak` validated (`:31`); 194 run files | ownership §309 |
| Execution classes Direct / Suspending / Selectable | inferred execution facts | works | `lang.async-core` implemented (`:25`) | async 241 |
| `await`, `await for`, `suspends`, `suspends always`, Direct await elision | explicit suspension sites | works | `lang.execution-ergonomics` (`:59`); 116 run files with `await` | async |
| `RuntimeHost`, `Runtime[C]` | explicit runtime entry | partial (bounded host) | `ADVCONC003.bounded-runtime-host` (`:25`); `runtime.buk:204-218` | std docs |
| `Scope[E]`/`Child`/ChildSet/Supervisor | structured children | **partial**: `Spawn` is a compiler-owned trusted primitive (its Buk body is a `trap;` placeholder under `@trusted(runtime-scope-spawn)`); it runs inside the bounded host (62 run files use `Scope[`); scheduled Scope/ChildSet/Supervisor/`Child.Cancel` are ASYNC-SCOPES-001 (Sprint 3, not started) | `lib/Std.Runtime/src/runtime.buk:405-409`; `tests/corpus/run/borrow-fix-g1c/structured-child-one-handle.buk` | async |
| `Operation[T]`, `ExternalCompleter`, `DrainSet` | split-phase completion | partial: value-backed only | `async-execution.md:166-174`; `runtime.buk:433-445` (BlockingExecutor completes synchronously) | async |
| `Select.Two/Any`, Channel, deadlines, IO providers | waiting and selection | **planned** (Sprints 4-7; 0 `Select.` uses) | `roadmap/async-sprint-plan.md:56-68`; `roadmap/roadmap.md:258` | async |
| Native threads (`Std.Thread` Scope/Spawn) | structured OS threads | works (implementation-active row) | `ADVCONC003S5.*` in `:32`; `thread.buk:49` | concurrency 158 |
| Crossing facts Send/Share/Sync/ThreadLocal/NoSuspend/NoSend | cross-context law | partial | `concurrency.md:15-30`; `lang.advanced-concurrency` blockers (`:32`) | concurrency |
| Effects `[uses(Io)]`, effect ceilings | observable authority | **designed** (0 `uses(` in lib/corpus) | `effects-capabilities.md:11-27` | effects 167 |
| Callable/effect facts `noalloc`, `no_panic`, `no_trap`, `nonblocking`, `pure` | checked ceilings | works | `grammar.md:70-71`; 362 corpus files with `noalloc` | effects |
| `using` parameters (lexical capability insertion) | omittable typed parameter | works | `lang.allocation-routing` SC006A.using-parameters (`:15`); 202 files | effects |
| Platform authority capabilities | capability-scoped IO | designed | `lang.explicit-platform-authority` (`:42`) | effects §144 |
| Build-graph authority grants | permission for FFI/trusted Std | works (tooling) | PAIN-POINTS row 20 (`dogfood/bsum/PAIN-POINTS.md:42`) | — |
| Generics `[T]`, `requires`, const generics `const N: usize` | monomorphized static generics | works | `lang.generics-static-interfaces` validated (`:11`) | generics 619 |
| HKT `F[_]`, partial constructors, type lambdas | constructor abstraction | works per ledger, barely exercised (2 run files) | `lang.hkt` validated (`:28`); `generics-interfaces.md:208-230` | generics |
| Specialization | strict-specificity selection | works per ledger | `lang.specialization` (`:29`) | generics |
| `opaque I` results, `erased I` | static hidden type / runtime dispatch | partial (erased callable types do not parse) | blocker at `language-capabilities.json:20`; 22 files with `erased ` | generics |
| Associated types/consts; interface defaults | — | partial (generic interfaces SEM108) | blockers at `:11` | generics |
| Integers i8-i64, u8-u64, isize, usize; f32/f64; Rune; bool | scalars | works (i128/u128 designed) | `types.md:18-25,50-52`; `lang.complete-integers`, `lang.floats` | types |
| `[T; N]`, `SmallList`, `OwnedArray`, `List` | four array/collection storage classes | works | `constitution.md:111-117`; arrays 456 | arrays |
| Range values / slices | `0..n`, slice views | works | `lang.range-values-slices` (`:38`) | arrays |
| `$"..."` interpolation | typed formatting | works | `lang.interpolation` (`:5`) | syntax |
| Iterator (one protocol), `for`, `try for`, `await for`, adapters | colorless iteration | works | `kernel.buk:191-247`; `TRYMARKER001.try-for-corpus` | iteration |
| Generators `yields`/`yield` | iterator bodies | designed (foundation required) | `lang.generator-iterators` (`:7`); generators 260 | generators |
| `const`, const evaluation | scalar CTFE only | partial | `metaprogramming.md:14-76` | meta 883 |
| `@derive(Eq, Hash, Ord, From)` | compiler-known derives | works | `lang.derive` (`:58`); 66 `@derive` uses | derivation 218 |
| General Meta (`$`, `quote`, Meta reflection, attached generators, build actions) | typed metaprogramming | designed (Eras 2-4) / planned slices | `lang.general-meta` designed-implement-later (`:33`); `roadmap/meta-architecture-freeze.md:27-36` | meta 883 + examples 532 |
| Open sums, generative domains | — | designed | `language-capabilities.json:34-35` | types |
| `unsafe "reason" { }`, `trusted`, raw pointers, `FromRaw` | reasoned unsafe | works | `lang.c-ffi-core` validated (`:27`); 300 run files with `unsafe "` | unsafe-ffi 250 |
| `extern unsafe func ... [noalloc, no_panic, no_trap]`, `@callconv`, `@link` | C FFI | works (F# test evidence; 2 corpus files) | `lib/Std.Sys.Console/src/linux.buk:15-17`; FFI001.* | c-abi 152, ffi-treaties 185 |
| Attributes in use (13) | `@cleanup @must_drop @move_only @derive @callconv @trusted @link @no_suspend @repr @default_noop @no_send @export @generative` | works | grep over lib+corpus (counts: 914/774/456/66/48/24/18/8/7/5/4/2/1) | various |

## 2. Look / Change / Take

**Facts.**
- Look reads and creates a shared loan for non-Copy values; Change is an exclusive loan; Take transfers
  ownership (`ownership.md:7-9`). Look is the unmarked default; Change and Take are spelled at the call
  (`ownership.md:14-19`; `constitution.md:89-94`).
- Receivers carry their mode in the declaration and need no call marker (`constitution.md:89-91`,
  `grammar.md:75`).
- Copy: "A bare proven-Copy value can satisfy Take and remain live. A named non-Copy or unproven generic requires
  `take` and retires. Explicit `take` always retires, including Copy" (`ownership.md:57-59`). Storing a named value
  in a field/tuple/payload copies Copy and moves others, but "a MustDrop value still needs `take`"
  (`ownership.md:60-63`).
- Generic code: an unproven generic `T` in Look storage is borrowed like a non-Copy value; copying it out is
  SEM207; `requires T: Copy` proves Copy (decision GC4, `ownership.md:71-76`).
- Change places may be moved out of only if restored before every exit, including panic and suspension exits
  (`ownership.md:76-84`).
- Write tokens invert Look: for a directly held `MutView`/`MutableSpan`, "Look instead lends exclusive authority
  over its referent", but a token reached through a Look container is a shared downgrade (`ownership.md:9-12`,
  `borrowing.md:69-80`).
- A Look argument named as a relation source is "lent by reference" when its storage can back a view, else passed
  as a copy (`ownership.md:21-36`); indirect calls lend every such Look argument (`ownership.md:38-50`).
- Closures: capture mode is inferred (Look < Change < Take) from visible use (`callables.md:61-71`, `116-132`);
  inference never escalates authority (`callables.md:134-149`); explicit lists `[copy x]`, `[change s]`,
  `[take o]`, `[]` pin it (`callables.md:177-193`).

**Real compiling examples.**
1. `dogfood/bsum/src/aggregate.buk:121-155` (native golden suite, `PAIN-POINTS.md:28`):
   `func Accept(change scanner: Scanner, byte: u8)` calls `EndLine(change scanner)` and
   `AcceptPendingReturn(change scanner)`; `Feed` loops `for byte in bytes { Accept(change scanner, byte); }`.
2. `dogfood/bsum/src/main.buk:40`: `if not try SummarizeStandardInputRow(change rows, .Argument(index), mode)`
   — Change and the failure marker on one call.
3. `lib/Std.Kernel/src/kernel.buk:200-211`: `func Map[...](take self, take transform: (func change(Self.Item):
   Item fails CallbackError)) ... { return MapIterator[...] { Source: take self, Transform: take transform }; }`
   — `take` on parameter, inside a grouped callable type, and at every store.
4. `tests/corpus/run/use-construction/copy-field.buk` (expect-exit 142): `func Wrap(take x: Handle): Handle {
   return take x; }`, `Finish(take s);` after `use s = Shared[i32].Create(0) catch { _ => panic, };`.

**Assessment (interpretation).**
- *Effective:* three modes cover the read/mutate/own trichotomy with no reference types; call-site visibility
  makes data flow readable (bsum is easy to follow); declared receiver modes keep method calls clean; Copy
  exemptions keep scalar code quiet (`DataLines(scanner.Totals)` needs no marker).
- *Awkward:* (a) the Copy exemption is asymmetric: a Copy value passed to Take stays live unless you write `take`,
  which then retires it, so `take` sometimes means "move" and sometimes "retire a copy"; (b) MustDrop overrides
  the store rule (stores move silently, MustDrop stores need `take`); (c) write tokens make Look mean
  "exclusive" in one type family, a rule the audit traces several defects to (`findings/w1-semantics.md` rows
  for OD2b, D-22, D-23); (d) "lent by reference vs copy depending on whether the callee's relations name it"
  makes argument passing depend on the callee's inferred contract; (e) Change-restore-before-every-exit couples
  ownership to panic and cancellation edges.

## 3. Borrowing model

**What is inferred in bodies (facts).** Loans arise from Look, Change, views, captures, iterators, returned
backing and pending operations; there is no reference constructor and no lifetime glyph (`borrowing.md:7-9`).
Liveness is non-lexical, edge-sensitive may-liveness without path correlation (`borrowing.md:42-58`). Change
arguments reserve then activate at callee entry (two-phase; `borrowing.md:60-67`). Places are field-sensitive
with finite disjointness facts (`borrowing.md:38-41`). Body-bearing code "normally writes no relation or access
clause" (`borrowing.md:703-704`).

**Boundary facts.** Exported, bodyless, interface and foreign boundaries normalize into a closed algebra of 12
atoms (`borrowing.md:91-124`): `Owned`, `SharedBorrow`, `ExclusiveBorrow`, `BackedBy`, `PriorBackedBy` (FN2),
`InvalidatedBy`, `RetainedUntil`, `GenerationBound`, `NoSuspendWhileLive`, `CrossingRequirement`, `Disjoint`,
`FailureRelation` (FR1). Source spellings in the compiler include `borrows`, `backed_by`, `prior_backed_by`,
`invalidated_by`, `retained_until`, `generation_bound`, `no_suspend_while_live`, `disjoint`, `applies`
(grep over `src/**/*.fs`). On top: five "normal presentations" `.SharedFrom`, `.ExclusiveFrom`,
`.SharedUntilChange`, `.ExclusiveUntilChange`, `.RetainedBy` (`borrowing.md:650-668`); six ItemRelation presets
(`iteration.md:42-76`); associated `relation Name = ...;` descriptors applied with `applies(...)`
(`borrowing.md:261-263`).

How they are written for bodyless declarations: one trailing fact list (`constitution.md:126-127`,
`grammar.md:55-59`, `fact = name, [ "(" args ")" ]` at `grammar.md:293`). Missing facts on interface slots and
callable types are read by the **EL1 default reading** (`borrowing.md:202-227`), with "rule 3": a writable path
with two or more exclusive-capable sources has *no* reading and is rejected (SEM355/SEM357,
`borrowing.md:223-226`, `245-247`).

**Returning references.** A function returns a view type whose contract says what backs it; inferred for bodies,
stated otherwise. Mixed shared+exclusive origins reduce to a "mixed-authority pair" with subsumption rules
B0/B0-above (`borrowing.md:181-200`).

**Views stored in structs.** Allowed: a `view struct`'s backing is the union of its fields, and ordinary structs
and containers "retain the backing of borrowed fields/elements" (`types.md:141-147`); e.g.
`struct Pair[T] { A: Span[T]; L: List[T]; }` (`tests/corpus/run/borrow-core-exits/t212b-closure-described-outer-backing.buk:8`).
Self-referential internal views are admitted only under six lifecycle conditions; no `Pin`
(`borrowing.md:496-512`).

**Closures capturing borrows.** A stored borrowed capture keeps its place loan live (`callables.md:38-39`); a
callable without stated result facts is read as depending on its environment by invocation mode
(`ownership.md:42-50`); stable escaping closures are "not currently implemented" (`callables.md:151-156`); a
closure failing with a borrow stays rejected (IE-40, `borrowing.md:123-124`).

**Generic code.** `Iterator` carries `relation ItemRelation = .Independent;` and `Next` states
`[applies(Self.ItemRelation, result.Some, self)]` (`kernel.buk:196-198`). Generic results are decided by
TEMPLATE-RESULT1/PATTERN1/DEFER1/DROP1 (`borrowing.md:147-164`): when the template cannot name a source, the
result is decided at each application and "a precompiled consumer of a deferred template is rejected until a
mixed contract form exists" (`borrowing.md:163-164`). Conformance members must refine their slot including
allocation backing (CONFREF1, `borrowing.md:273-300`).

**Invalidation, arenas, generations.** Growth, reset, rewind, release, owner movement and pool reuse invalidate
dependents (`borrowing.md:484-486`); Arena reset/rewind rules are specified (`memory-allocation.md:58-66`) but
Arena does not exist in Std or the corpus (grep: 0). `generation_bound` has no producer and a stated one "is
accepted vacuously" (`10-diagnosis.md:148-149`; `findings/w1-semantics.md:110`).

**Does a body edit change a public contract? Yes.** "Body-bearing declarations infer a reducible public summary
unless source pins it" (`borrowing.md:181-182`); "Exports do not have to repeat solver-proven result relations"
(`borrowing.md:715-717`). Edits that preserve normalized facts preserve the contract; others change the
projected `.bki` facts (`borrowing.md:729-736`). Drift is detected only by the API-diff service against "an
explicitly selected prior public baseline. No baseline means no compatibility claim" (`borrowing.md:722-724`).
The same holds for execution class (`async-execution.md:11-13`) and inferred failure sets for private bodies
(`failure.md:14-20`; public ones must be spelled).

**Two real fact lists.**
- `lib/Std.Kernel/src/kernel.buk:50`: `export func GetDisjointMut[T, const K: usize](change span: MutableSpan[T],
  indices: [usize; K]): [MutView[T]; K] fails DisjointIndexError [borrows(result, span), backed_by(result, span)]`
- `lib/Std.Kernel/src/kernel.buk:238-243`: `func Collect[D](change self, using discharge: D, in storage:
  Allocator): List[Self.Item] fails Self.Error | AllocError suspends [backed_by(result, storage, self)]
  requires D: Discharge[Self.Item]`

**State.** Works for the admitted scope (`lang.borrow-core` validated, `:23`), but the Oct 25 audit records 22
accepted-wrong-code defects on main (`10-diagnosis.md:11`), four dead atoms (`:148-149`) and that "the ledger
row `lang.borrow-core = validated` overstates the state (D-05)" (`:151-152`). Partial in practice.

## 4. Failure model

| Item | Rule | State | Evidence |
| --- | --- | --- | --- |
| `fails E` | success T, failure E; Result[T,E] has no failure edge | works | `failure.md:6-12`; `lang.typed-failure` validated |
| Failure sets `A \| B` | flattened, Never-dropped, deduped, canonical order; subset conversion; adding a member is an API break | works | `failure.md:98-112`; `lang.failure-sets` |
| Bare `fails` | private bodies, closures, private generators infer the set; SEM412 on public | works | `failure.md:14-20`; `run/failure-set-bare-fails.buk` |
| `try` marker | every propagating expression; covers calls in operand; re-enters Result; `try for`; SEM416 + fix CAN019; redundant `try` warns (CAN020) | works | `failure.md:42-80`; `lang.try-marker` |
| `catch` | match arms over failure; typed arms select set members; partial catch narrows | works | `failure.md:114-148`; `run/failure-set-partial-catch.buk` |
| `attempt` | materializes canonical prelude Result | works | `failure.md:150-159`; `lang.prelude-result` |
| `From` on propagation | exactly one direct, pure, noalloc, no_panic, no_trap From; no chaining/Into | works | `failure.md:82-89`; `@derive(From)` (5 uses) |
| Panic vs Trap | Panic runs use/defer cleanup and may be contained; Trap runs nothing | works | `failure.md:185-204`; `lang.panic-trap` |
| Failure in cleanup | `@cleanup` is infallible; fallible Finish separate | works | `ownership.md:117-118,169-171` |
| Fallible Take dispositions | 5 named dispositions per failure edge | works, one gap | `ownership.md:173-194`; SEM174 blocker `language-capabilities.json:54` |
| Borrowed failure payload | `FailureRelation`: `[borrows(failure, s), backed_by(failure, s)]` | works (recent, FR1) | `borrowing.md:103-124` |
| Iterator failure | `Self.Error = Never` default; `fails Self.Error`; adapter errors compose as sets; `MapError` | works | `kernel.buk:193-197,225-236`; `failure.md:174-176` |
| Closures | `try` inside a closure propagates to the closure's contract | works | `failure.md:61-63` |
| FaultContext | bounded application context with one Wrap | designed | `failure.md:178-180` |

**Contradictions found (fact).** The docs still contain the pre-`try` rule:
- `failure.md:222-234` ("Why ordinary propagation is implicit": "Repeating a propagation marker at every
  same-domain call adds no new decision") contradicts `failure.md:42-80`.
- `development/buk-code-standards.md:149-163` shows as *preferred* `let header = ReadHeader(bytes);` in a
  `fails DecodeError` body — rejected today by SEM416.
- `AI.md:75`: "Let same-domain `fails` propagate automatically."
- `constitution.md:51-53`: "until the language capability ledger records it as implemented, typed failure
  propagates without it" — the ledger records it (`language-capabilities.json:57`).

**Interpretation.** The failure model is one of Buk's cleanest parts and works. Its cost sits where it crosses
ownership (dispositions), borrowing (FR1 payload facts) and generics (normalization at instantiation, SEM415).

## 5. Resources and allocation

**Facts.**
- MustDrop: "a transitive semantic obligation, not destruction or memory reclamation"; must be transferred,
  returned, stored, consumed or bound with `use` (`ownership.md:90-95`).
- `use` arms after successful acquisition; take/return/store disarms; cleanup runs LIFO on controlled exits incl.
  Panic (`ownership.md:120-129`, `154-158`). A MustDrop owner without registration may not be live across a Panic
  edge or a suspension (SEM170; `ownership.md:136-152`).
- `@cleanup` is consuming, infallible, Direct, noalloc, panic-free, trap-free (`ownership.md:111-118`).
- StorageReclaim: compiler-defined, never user-implementable, never discharges element obligations
  (`ownership.md:97-107`). SEM149: a storage owner cannot be silently discarded by an expression statement
  (`ownership.md:160-167`).
- Generic disposal: unbounded `T` admits only obligation-free arguments (SEM095); `requires T: MustDrop` is a
  *permission* meaning T may carry an obligation (`ownership.md:196-213`; used at `kernel.buk:204,229`).
- Discharge: `@default_noop interface Discharge[T]` with a compiler-synthesized zero-state Unit witness for
  obligation-free payloads; value-specific proof for `must_drop` callables (`ownership.md:218-268`);
  threaded as `using discharge: D` (`kernel.buk:240`).
- Callables: an unmarked `func take` environment is a storage owner reclaimed once; `must_drop func take` is a
  MustDrop root (`ownership.md:102-107`; `callables.md:28`).
- Allocation: no global allocator (`constitution.md:104-109`); omitted storage only forwards the caller's one
  StorageDestination (`memory-allocation.md:41-48`); collections capture storage once (`:54-55`). In bsum,
  `Main(in storage: Allocator)` → `Run()` → `Summarize(arguments, mode)` → `List[FileRow].Create(arguments.Count())`
  forwards silently (`main.buk:24,95-113`).
- `in: arena` is the canonical teaching example (`memory-allocation.md:35-37`; `normal-buk.md:25`) but Arena is
  not implemented (0 occurrences in `lib/` and `tests/corpus`).

**State and cost.** Use/cleanup/MustDrop/StorageReclaim/forwarding: works (ledger rows `:15-21`). Arena, Pool:
designed. Interpretation: the *idea* (semantic obligations separate from memory release; one forwarded
destination) is cheap for users; the *proof law* around it is expensive: five dispositions, Panic-edge and
cancellation-edge rules, `requires T: MustDrop` permissions, `@default_noop` witnesses and per-value
`must_drop` proofs. Ownership ∩ cleanup has 54 decision rows and 149 slice specs (§10).

## 6. Async and concurrency

| Item | State | Evidence |
| --- | --- | --- |
| Inferred Direct/Suspending/Selectable execution | works | `async-execution.md:6-17`; `lang.async-core` (`:25`) |
| Explicit `await`, `await for` | works | ASYNC001 evidence; 116 run files |
| Await elision for Direct calls (D2) | works | `lang.execution-ergonomics` (`:59`); stale caveat at `async-execution.md:22-25` |
| Deliberate `suspends` ceiling; `suspends always` for bodyless | works | `grammar.md:430-437`; 10 files with `suspends always` |
| Five-state frames, cancellation/panic cleanup, closure frame slots (SEM349) | works | `ADVCONC003.*`; `async-execution.md:97-106` |
| RuntimeHost (bounded, non-reentrant) | partial | `async-execution.md:29-37`; `runtime.buk:204-218` |
| Scope/Child | partial: `Spawn` is a compiler-owned trusted primitive (Buk body is a `trap;` placeholder) that runs in the bounded host (62 run files); `Finish` awaits one resume; scheduled Scope/ChildSet/Supervisor are Sprint 3 | `runtime.buk:394-421` |
| Operation/ExternalCompleter/DrainSet | partial: value-backed, "do not establish genuine pending native containment" | `async-execution.md:166-174`; `runtime.buk:427-445` |
| Select, Channel, deadlines, WithDeadline/Shield, IO providers, worker lanes | planned (Sprints 3-8, none started) | `async-sprint-plan.md:56-68`; `roadmap.md:258` |
| Native threads Thread.Scope/Spawn, atomics, Mutex | works | `ADVCONC001/003S5.*` (`:32`) |
| Crossing facts (6) | partial | `concurrency.md:15-30`; blockers `:32` |

**Interpretation.** What exists is "colorless" inference plus explicit `await` and a minimal host; all of the
heavy runtime (Select/DrainSet/cancellation drain/Operation loans) is design text whose rules already leak into
ownership (EI-CANCEL-MUSTDROP, `ownership.md:144-152`) and borrowing (`borrowing.md:564-571`). The async sprint
plan is eight large sprints with tier-C reviews each (`async-sprint-plan.md:18-26`).

## 7. Metaprogramming

- **Implemented:** scalar `const` at module/local/inherent/associated scope with a 65,536-step evaluator; repeat
  counts and array extents; nothing else ("Ordinary function execution and the remaining general Meta facilities
  below are not implemented", `metaprogramming.md:16-68`). Compiler-known `@derive(Eq, Hash, Ord, From)` (works,
  `lang.derive`). Text constants (works, `lang.text-constants`).
- **Designed:** `$` splices, `quote`, `Meta` reflection, static `const if/match/for`, attached generators,
  quoted closures, typed metadata, build actions, provider vocabulary (`metaprogramming.md:77-883`;
  `meta-examples.md`, 532 lines). Ledger `lang.general-meta` = designed-implement-later, no evidence (`:33`).
- **Planned:** Era 2 M1-M3 (evaluator, reflection, quote/macro/derive in Buk, JSON), Era 3 M4 (inspection and
  transformation), Era 4 M5 (build DAG, Smart FFI), 17 META/SMART-FFI slices
  (`roadmap/meta-architecture-freeze.md:27-70`). Derive is to be re-implemented in Buk and the compiler route
  deleted (`derivation.md:209-218`).

Interpretation: ~1,400 lines of Meta design (13 % of the language spec) back a feature of which only scalar
CTFE and four derives run.

## 8. Generics and types

| Item | State | Evidence / note |
| --- | --- | --- |
| Square-bracket generics, monomorphization, SEM080 polymorphic-recursion guard | works | `generics-interfaces.md:7-47` |
| Nominal interfaces, explicit `conform`, `requires T: I + J` | works | `lang.generics-static-interfaces` validated |
| Generic interfaces (`interface I[T]`) | partial: "remain outside the admitted subset" (SEM108) | blocker `language-capabilities.json:11` |
| Associated types/consts/relations | partial | same blocker ("general associated-type completion ... remain open") |
| Const generics `const N: usize` | works | `kernel.buk:50` |
| HKT `F[_]`, partial constructors, type lambdas | works per ledger (PHASE8A F# tests), 2 run files | `lang.hkt` (`:28`) |
| Specialization | works per ledger | `lang.specialization` (`:29`) |
| `opaque I` result | partial (opaque-result capsule work pending) | `lang.named-opaque-static-representations` designed (`:49`) |
| `erased I` | partial: interfaces yes (`check/borrow-core-exits/c20-*.buk:15`), erased callables do not parse | `language-capabilities.json:20` |
| Sums: enum, flags enum, union, sealed; Option/Result prelude | works | `lang.algebraic-core`, `lang.prelude-result` |
| Open sums, generative domains | designed | `:34-35` |
| Never | partial: NEVER-VALUE-001 queued (lane L2) | CONTEXT.md lanes table |
| Integers i8-i64/u8-u64/isize/usize | works; i128/u128 designed (SCALAR-002) | `types.md:18-25,50-52` |
| f32/f64 | works (Windows) | `lang.floats` (`:4`) |
| Conversions: exact `From`, checked `TryFrom`, explicit `Truncate`; no implicit conversion | works | `types.md:37-48` |
| Copy as a bound (`requires T: Copy`) | works | GCB001 evidence (`:11`) |
| MustDrop as a bound (permission) | works | `ownership.md:202-206` |

## 9. Syntax character

**Facts.** Brace-based and semicolon-terminated (`constitution.md:8-10`; `syntax.md:7`); `func`; `export`/
`internal`/private (`grammar.md:45`); name-first slots (`grammar.md:488-497`); PascalCase for types, functions,
methods and fields in Std and dogfood (`kernel.buk`, `aggregate.buk`); `and`/`or`/`not` (`grammar.md:211-222`);
square brackets for generics, constructor holes, fixed arrays `[T; N]`, array literals, indexing, capture lists
and fact lists (`grammar.md:59,79-82,156,226-228,258,280`; "six meanings", Sept-24 analysis `:162`); neutral
bracket syntax classified by the binder (`grammar.md:412-422`); lambdas `|x| expr` with optional capture list
`[take x] || ...` (`grammar.md:255-259`); `match` arms `=>` with trailing commas; `.Case` contextual
constructors; `$"..."` interpolation. Brace placement is **not stated** in `syntax.md` or
`development/buk-code-standards.md` (grep for brace/Allman: none); first-party Std and bsum use Allman; the
corpus mixes K&R and one-liners (e.g. `run/failure-set-partial-catch.buk:9-12`).

**Rust resemblance (interpretation).** Rust-like: `match` with `=>`, `|x|` closures, `[T; N]` arrays, `let`/`var`
(Swift), `enum`/`struct`/`union` with payloads, conform ≈ `impl Trait for`, `requires` ≈ `where`, Option/Result,
`panic`. Not Rust: no `&`/`'a`/`?`, word operators, name-first everything, `fails` instead of `Result`, call-site
`change`/`take` (closer to C#'s `ref`/Swift `inout`), PascalCase members (C#).

**Representative excerpt** (`dogfood/bsum/src/main.buk:22-69`, abridged lines 22-57):

```buk
func Summarize(arguments: Args, mode: FieldMode, in storage: Allocator): i32 fails ConsoleError | AllocError
{
    var rows = try List[FileRow].Create(arguments.Count());
    var failed = false;
    var inputs: usize = 0;
    var index = FirstArgument;
    while index < arguments.Count()
    {
        if IsInputArgument(arguments, index)
        {
            inputs += 1;
            let argument = match arguments.Get(index)
            {
                .None => panic,
                .Some(value) => value,
            };
            if IsStandardInput(argument)
            {
                if not try SummarizeStandardInputRow(change rows, .Argument(index), mode) { failed = true; }
            }
            else
            {
                let path = match arguments.GetPath(index)
                {
                    .None => panic,
                    .Some(value) => value,
                };
                match attempt SummarizeFile(path, mode)
                {
                    .Ok(counts) => { rows.AddReserved(FileRow { Name: .Argument(index), Counts: counts }); },
                    .Err(error) =>
                    {
                        try ReportInputFailure(arguments, index, error);
                        failed = true;
                    },
                };
            }
        }
        index += 1;
```

Interpretation: ordinary Buk is pleasant and readable; none of the borrow/effect machinery is visible. The
friction is API absence (no Args iteration → `match ... { .None => panic }`, PAIN-POINTS rows 6, 8, 9, 11).

## 10. Feature-interaction matrix

**Method.** A Python script (scratchpad `matrix2.py`) counts units whose text matches both axes' keyword sets.
Units: 562 decision-log content rows, 373 slice specs, 5,944 corpus files. Keyword sets (regex):
own `change|take|Look|Change|Take|Copy|move_only|MoveOnly`; borrow `borrow|loan|relation|backed_by|View[|MutView|
MutableSpan|SharedFrom|ExclusiveFrom|Disjoint|invalidat|provenance`; fail `fails|try|catch|attempt|From[|failure`;
clean `MustDrop|must_drop|@cleanup|use x|Finish|Discharge|StorageReclaim|disposition|defer`; alloc `Allocator|in
storage|in:|into:|Arena|arena|scratch|noalloc|AllocError`; exec `await|suspend|Selectable|RuntimeHost|
cancellation|Operation[|Scope[|Select|async`; effect `effect(s)|uses(|capabilit|using x:|no_panic|nonblocking|
Blocking`; generic `generic|requires|interface|conform|HKT|[_]|associated|opaque|erased|specializ|capsule`; iter
`Iterator|Next(|ItemRelation|for x in|generator|yield`; call `closure|callable|capture|func take|func change|
lambda|\|\|`; meta `meta|derive|@derive|const|quote|splice`; unsafe `unsafe|FFI|extern|foreign|Ptr[|treaty|
trusted`. **Counts are approximate** (word-level co-mention, not semantic interaction). The corpus column
mostly measures the borrow programme's test cost (75.6 % of files), and `in storage` appears in most `Main`s,
inflating alloc×* corpus counts.

Singles: decisions own 160, generic 179, borrow 121, fail 114, iter 34, clean 99, call 98, unsafe 52, meta 43,
alloc 39, exec 38, effect 30.

| Pair | Dec | Slices | Corpus | Interaction rule(s) |
| --- | --- | --- | --- | --- |
| own × generic | 80 | 187 | 1,049 | Unproven `T` in Look storage is borrowed (GC4); `requires T: Copy`; unbounded `T` admits no obligation (SEM095, BF-G3); `requires T: MustDrop` is a permission (`ownership.md:71-76,196-213`) |
| own × borrow | 69 | 194 | 2,943 | Look lent by reference vs by copy per callee relations; write tokens lend exclusive under Look; Change-restore; two-phase reservation (`ownership.md:7-36,76-88`; `borrowing.md:60-80`) |
| fail × generic | 62 | 177 | 591 | Failure sets normalize at instantiation; SEM415 duplicate arms at consumer; unresolved generic Error never redundant; From eligibility through substitution (`failure.md:73-76,98-124`) |
| own × fail | 39 | 178 | 1,894 | Fallible Take: five dispositions per failure edge; catch keeps MustDrop success values; consuming finalizer ownership at call entry (`ownership.md:173-194`; `failure.md:206-211`) |
| borrow × generic | 57 | 163 | 702 | EL1 default reading, rule 3; BA11 transfer sources; TEMPLATE-RESULT1/PATTERN1/DEFER1/DROP1; CONFREF1; associated relations; callable identity carries EL1 (`borrowing.md:147-164,202-300`) |
| own × clean | 54 | 149 | 1,108 | MustDrop needs `take` in every store; `use retained = take incoming`; no unregistered MustDrop across Panic (`ownership.md:60-63,131-142`) |
| borrow × fail | 28 | 154 | 1,373 | FailureRelation (FR1), FAIL-EXIT1 ceilings at every fail exit, NORETURN-CEIL1, frame-pointing payload rejected (`borrowing.md:103-124`) |
| clean × generic | 50 | 136 | 397 | `Box[T]`/`Shared[T]` of a bounded `T` follow MustDrop-payload rules (SEM165/166); `@default_noop` Discharge witness; generic disposal never fixed at instantiation (`ownership.md:196-216,220-239`) |
| own × call | 56 | 132 | 898 | Capture inference Look<Change<Take; invocation kind vs parameter disposition; grouped types; invariant `change` callable slots (SEM019) (`callables.md:12-45,61-71`) |
| generic × call | 57 | 130 | 149 | Callable contracts through generic substitution; template deferral for callable-only results (`borrowing.md:157-160,237-244`) |
| borrow × call | 41 | 133 | 648 | Callable result contract read from environment by invocation mode; adopted callable locals; SEM357; no stable escaping closures (`ownership.md:38-50`; `borrowing.md:245-255`; `callables.md:151-156`) |
| fail × clean | 24 | 132 | 800 | Typed failure is a controlled exit running LIFO cleanup; failed `use` initializer arms nothing; cleanup infallible, Finish fallible (`failure.md:206-211`; `ownership.md:169-171`) |
| borrow × clean | 29 | 128 | 702 | Cleanup order "destroys dependents before backing"; Replace vs Set for obligation-carrying payloads (`borrowing.md:32-36,503`) |
| clean × call | 37 | 106 | 314 | `must_drop func take` permission; environment reclaim; value-specific Discharge proof (`ownership.md:241-268`; `callables.md:28`) |
| own × exec | 21 | 72 | 317 | Change places restored before suspension; `take` argument of awaited call owned by rollback (`ownership.md:76-84,150-152`) |
| clean × exec | 15 | 63 | 252 | EI-CANCEL-MUSTDROP: every suspension is a cancellation exit; unregistered MustDrop live at `await` is SEM170; no async destructor (`ownership.md:144-152`; `async-execution.md:68-74,129-130`) |
| borrow × exec | 9 | 65 | 190 | Pending operations retain loans; NoSuspend by CFG last use; scratch never crosses await; closure frame slots (SEM349) (`borrowing.md:564-571`; `async-execution.md:89-106`) |
| alloc × borrow | 11 | 77 | 1,296 | Allocator destination is a backing source; `backed_by(result, storage)` (`borrowing.md:126-131`; `kernel.buk:242`) |
| generic × iter | 18 | 75 | 255 | ItemRelation descriptors, sealed conformance inference, adapters `requires Item: MustDrop` (`iteration.md:42-76`; `kernel.buk:200-247`) |
| generic × meta | 22 | 87 | 37 | Staged generics, structural const identity, derive output coherence (`generics-interfaces.md:49-60`; `derivation.md:57-80`) |
| generic × unsafe | 23 | 79 | 106 | Trusted boundaries, capsule authenticity, hostile `.bki` reconstruction (ledger evidence names "hostile" in 15+ rows) |
| exec × generic | 21 | 70 | 171 | Selectable dispatch rejected when runtime-erased; Direct specialization erases await (`async-execution.md:26-27`) |
| effect × generic | 13 | 132 | 277 | Generic noalloc inference open (GENERIC-EFFECT-001; blocker `language-capabilities.json:5`) |

### The ten costliest pairs, and why

Ranked by decision rows plus slice specs, adjusted by the qualitative weight of their rules (interpretation).

1. **own × borrow.** Two passing conventions (copy vs lent-by-reference) chosen by the callee's inferred
   relations; write tokens invert Look; field-sensitive places. Every new construct (index store, `Replace`,
   pattern binding) needed its own reading; the audit's dominant defect class is "two producers disagree" on
   "which storage does this value view" (`10-diagnosis.md:15,53`).
2. **borrow × generic.** Boundary facts must be expressible without lifetimes for open types, so the algebra grew
   default readings (EL1), deferral (TEMPLATE-DEFER1) and conformance refinement (CONFREF1); deferral leaves a
   hole ("precompiled consumer ... rejected", `borrowing.md:163-164`).
3. **own × generic.** Ownership categories (Copy, MoveOnly, MustDrop, storage owner) must be proven from bounds,
   producing permission-style bounds (`requires T: MustDrop`) and the BF-G3 disposal law.
4. **own × fail.** Typed failure plus Take requires a disposition proof per edge; the published vocabulary still
   lacks a reclaim case (SEM174, `language-capabilities.json:54`).
5. **fail × generic.** Set normalization after substitution, duplicate-arm diagnostics deferred to consumer
   calls for source-free capsules (SEM415, `failure.md:118-121`).
6. **own × clean.** MustDrop is transitive and overrides the ordinary store rule; Panic-edge liveness checks on
   every call that is not proven panic-free (`ownership.md:136-142`).
7. **borrow × fail.** Borrowed failure payloads (FR1) duplicate the whole result-fact machinery on a second exit.
8. **callables × {own, borrow, clean, generic}.** Capture inference, invocation kind, environment reclaim,
   `must_drop`, EL1 for callable types, callable identity (`callables.md` 514 lines; 5 CALLABLE + 5 CLOSURE slices;
   62+59 corpus files in `callable-env-drop` alone).
9. **clean × generic** (Discharge): a fallback policy interface with a compiler-synthesized witness, lexical
   `using` insertion and value-specific proofs (`ownership.md:218-268`).
10. **exec × {clean, borrow, own}.** Few decisions so far (async is mostly unbuilt) but the rules already
    constrain ownership and borrowing (cancellation = Panic-like exit; operation loans), and eight planned
    sprints will multiply them.

**Pattern (interpretation).** Cost concentrates where a *proof-carrying* axis (borrow relations, MustDrop
obligations, execution class) meets *abstraction* (generics, callables, source-free `.bki`). Every abstraction
must transport every proof fact faithfully and "hostilely" re-verifiable, so each new fact multiplies across
generics × callables × interfaces × projection. Pairs without a proof-carrying side (meta × iter, alloc × exec)
are cheap.

## 11. Complexity hot spots

1. **The relation algebra keeps growing.** "the algebra grew by five atoms or readings in four weeks (BA1, BA8,
   CRS1, FN2, FR1), three more are designed on branches, and nine named expressiveness limits each reject a sound
   program" (`10-diagnosis.md:160-163`). `borrowing.md` changed 52 times and the decision log 345 times since
   2026-09-24 (`10-diagnosis.md:152-153`).
2. **Dead or vacuous vocabulary.** `generation_bound` and `.RetainedBy` are "accepted and projected; produced by
   nothing" (`findings/w1-semantics.md:110`); four atoms have no producer (`10-diagnosis.md:148-149`). Grep over
   lib+corpus+dogfood: `generation_bound` 0, `retained_until` 0, `no_suspend_while_live` 0, `disjoint(` 0,
   `.ExclusivePartition` 0 (yet "admitted without the proof", `10-diagnosis.md:150`), `open enum/union` 0, `Pool[`
   0, `Arena` 0, `uses(` 0, `capability` declarations 0, `into:` 5.
3. **Exception-laden rules.** EL1 has a "one exception" for defaults over `Self` (`borrowing.md:205-207`) and rule 3
   (no reading); the mixed-authority pair has B0, B0-above and an unreachable SEM410 guard
   (`borrowing.md:188-197`); Copy-to-Take keeps the binding live unless `take` is written (`ownership.md:57-59`);
   MustDrop overrides the store rule (`:62`); Look means exclusive for directly held write tokens (`:9-12`);
   `requires T: MustDrop` reads as a constraint but is a permission (`:202-206`).
4. **Overloaded brackets and near-synonyms.** Six-plus bracket meanings (`grammar.md:412-422`); `scoped`/
   `escaping`/unmarked callables (`callables.md:23-28`); `in`/`into`/`using`/`in storage` roles
   (`source-ergonomics.md:108-118`); Finish/Commit/Stop/FlushAndClose/Wait vs `@cleanup` (`ownership.md:169-171`);
   Direct/Suspending/Selectable plus `suspends`/`suspends always`/no clause, with redundancy rejections
   (`grammar.md:430-437`).
5. **Doc/code contradictions.** Pre-`try` text in `failure.md:222-234`, `buk-code-standards.md:149-163`,
   `AI.md:75`, `constitution.md:51-53`; pre-elision text in `async-execution.md:22-25`; `normal-buk.md:78-79`
   says callable result relations "remain designed" while the ledger row is implementation-active (`:40`);
   CONTEXT.md's 168K-line compiler figure vs 259K measured. The audit lists 25 discrepancies (6 doc-vs-code, 5
   doc-vs-doc) and "No sentence in `language/*.md` states the soundness promise" (`10-diagnosis.md:147-151`).
6. **Spec style.** Normative text is dense with decision IDs (EL1, BA11, RE1, FN3, CONFREF1, TEMPLATE-*, FAIL-EXIT1,
   NORETURN-CEIL1 within 200 lines of `borrowing.md:82-300`), so rules can only be read with the decision log.
   In-body construct semantics have no normative table (`10-diagnosis.md:156-159`).
7. **Verification surface.** 892 diagnostic codes (SEM 345); HIR (68) and MIR (82) codes are largely verifier
   invariants that should never reach users (interpretation, extrapolated from the MIR row at
   `compiler/diagnostics.md:148`); four open internal errors (CMP001, HIR023, MIR056, MIR032) are absorbed by
   CLOSEOUT-002 C11 (commit `43aa4192f`).
8. **Projection everywhere.** Nearly every ledger row carries "source-free"/"source-deleted"/"hostile" evidence
   (`language-capabilities.json:9-59`): every feature must round-trip `.bki` and survive forged capsules, which
   doubles the acceptance matrix of each feature.

## 12. Keep list (interpretation, with reasons)

| Keep | Why |
| --- | --- |
| Look / Change / Take with visible `change`/`take` at calls and mode-carrying receivers | Small, readable, no reference types; bsum shows it costs nothing in ordinary code (`aggregate.buk:121-161`) |
| Typed failure as a separate edge: `fails E`, `try`, `catch`, `attempt`, failure sets, one-step `From` | Works, compact, visible; avoids `Result` wrapping and `?` overloading; `@derive(From)` removed bsum's error union boilerplate (`PAIN-POINTS.md:34-36`) |
| Explicit allocation destination with one forwarded `in storage` | Distinctive, nearly invisible inside a call tree (`main.buk:95-113`), no hidden global allocator |
| MustDrop + `use` + infallible `@cleanup` + fallible `Finish`, separate from storage reclaim | Clear split between "release memory" and "finish semantically"; matches real resource APIs |
| Inferred in-body borrowing with no lifetime syntax, views as ordinary types | The right user experience; keep the *body* inference, drop the public algebra |
| Panic vs Trap separation; Panic runs cleanup, never crosses C | Simple, honest, FFI-safe |
| One Iterator protocol with `for`/`try for` | One loop story; failure composes as sets |
| Name-first declarations, word Boolean operators, value `if`, exhaustive `match`/`is` with or-patterns | Readable, regular, already implemented |
| No hidden allocation, dispatch or ambient services (constitution) | A coherent design principle that keeps cost visible |
| Compiler-known derives (Eq/Hash/Ord/From) | High value per line; no Meta system needed |
| Structured concurrency principle (no detached work) | Good principle; adopt with a much smaller runtime surface |

**Simplify or remove signals for Zaken (interpretation):** the 12-atom boundary algebra + 5 presentations + 6
ItemRelation presets + EL1 (replace with a few coarse, explicit view-returning rules, or forbid returning
borrows from non-trivial public boundaries); borrowed failure payloads (FR1); write-token "Look lends exclusive";
lent-by-reference-vs-copy argument passing; inferred public contracts (spell public facts, so body edits never
change APIs); Selectable ceilings and `suspends always`; `@default_noop` Discharge witnesses and `using`
insertion; `must_drop` callable permission and `requires T: MustDrop`; HKT, specialization, generative domains,
open sums; Meta Eras 2-4; the six crossing facts; Arena/Pool until there is a real implementation; source-free
hostile-`.bki` reconstruction as a per-feature requirement.

## 13. Diagnostic codes

Grep of `\b[A-Z]{2,5}[0-9]{3}\b` over `src/**/*.fs`: 907 distinct tokens; 892 after keeping the 16 diagnostic
families: SEM 345 (highest SEM421), SYN 131, BKI 124 (to BKI505), MIR 82 (to MIR190), HIR 68 (to HIR190), PRJ 31,
ABI 22, FFI 20, CAN 17 (canonical fixes, e.g. CAN019), SVC 16, LNK 13, BND 8, LEX 6, CGN 5, PKG 2, ORC 2. Dropped
as non-diagnostic: LLVM, CACHE, SHA, LEB, TOOL, PRP, QRY, STD, CMP (CMP001 is an open internal error). Interpretation:
HIR/MIR/BKI codes are mostly verifier/projection invariants (the MIR row at `compiler/diagnostics.md:148` says
"internal compiler error"), so user-facing rules are approximately SEM + SYN + PRJ + CAN ≈ 524.
Interpretation: SEM alone (345 semantic rejections) is a reasonable proxy for language rule count; it is
several times what a "simpler derivative" should need.
