# 1. Buk assessment

**Verdict.** Buk's ordinary language is good, and most of it works today: three
passing modes, typed failure, one forwarded allocator, linear resources, one
iterator protocol and readable name-first syntax. Buk did not become heavy
through its everyday features. It became heavy because three **proof-carrying**
facts are inferred from function bodies and must travel unchanged through every
**abstraction** in the language:
- borrow relations, which say what a result borrows from;
- resource obligations;
- execution class.

The abstractions they cross are generics, callables, interfaces and source-free
`.bki` interfaces that must survive forged input. Each new fact therefore
multiplies across every abstraction, and each multiplication needed a decision,
a slice, a verifier and a corpus family. The compiler then grew around that
multiplication: several producers answer each fact, verifiers re-derive them,
and the library lives inside the compiler. The process grew around the compiler
in turn. Zaken keeps the ordinary language and rejects the multiplication at its
source.

Sources: three research reports written for this proposal (`research/01-buk-language.md`, `research/02-buk-compiler-process.md`, `research/03-buk-std-modules-tooling.md`). It also draws on two earlier Buk assessments: the September analysis (`roadmap/assessments/buk-critical-analysis-2026-09-24.md`) and the October borrow audit (`roadmap/assessments/borrow-audit-2026-10/`, working files in `.buk/orchestration/borrow-audit-2026-10/`). Every number below comes from those reports or from commands run on `main` at `3cf422e1c` on 26 October 2026.

## 1.1 What Buk is today, in numbers

| Measure | Value | Source |
| --- | --- | --- |
| Compiler | 259,305 lines of F# (tracked). It was 97.7K on 1 September, 172.5K on 24 September and 222.4K on 9 October. `CONTEXT.md` still says "~168K". | research/02 §0 |
| Largest projects | Buk.Semantics 122,559 lines in 113 files; Buk.Mir 76,087 lines in 48 files | `git ls-files src/<project>`, `.fs`/`.fsi`, newline counts (reader-b fact check 4) |
| Borrow-specific compiler code | ≈33.5K lines (10.1K on 24 September), plus 23K lines of F# borrow tests | research/02 §3.1 |
| Checking code (verifiers, admission, re-derivation) | ≈43.6K lines, ≈17% of the compiler. HIR has ≈4.9 lines of checking per production line, for a 47-case IR that clones the 47-case bound tree. | research/02 §2 |
| Standard library | 9,167 lines of Buk in 39 files. Flat since 9 October. | research/02 §0 |
| Dogfood programs | 1,246 lines of Buk | research/02 §0 |
| Language specification | 10,595 lines in 28 documents. The borrow specification alone, including the solver design, is ≈3,000 lines. | research/01 §0 |
| Reserved keywords | 58 (Rust has about 38), plus about 18 contextual or designed words, 13 attributes in use and about 25 fact spellings | `src/Buk.SourceSyntax/Syntax.fs:807-864`; research/01 §1.1 |
| Diagnostic codes | ≈ 892 distinct codes in 16 families (906 tokens in 24 prefixes; the count depends on the prefixes included). SEM alone has 345. | research/01 §13; reader-b |
| Corpus | 5,944 test programs. 75.6% sit in borrow, memory-safety, relation or view directories; 30% under `*borrow*` paths alone. | research/01 §0; research/02 §0 |
| Decisions and slices | 562 decision-log rows in one 562 KB file; 373 slice specifications | research/01 §0; research/02 §6.1 |
| Tracked evidence | `roadmap/assessments` holds 6,029 files and 9.44 million newline-separated "lines", but about 41% of those are binaries (`.dll`, `.exe`, `.obj`). Text alone is ≈ 5.57M lines, about 21 times the compiler: 1.30M lines of `.fs` copies, 2.19M of JSON, 55K of Markdown | research/02 §0; reader-b fact check 3 |
| Commits | 2,770 from 25 August to 23 October. Since 25 September, 602 non-merge commits are BORROW-prefixed, 515 PERF-prefixed and 14 STD-prefixed (721 and 564 with merges). | research/02 §6.4 |
| Build performance at the last gate (Sprint 5) | 50K-line cold build 23.55 s; one-body host edit 10.657 s; host no-op bsum build 177.7 ms against ≤ 30 ms. Allocation per 50K-line edit is two rows: CLI 22.546 GB and host 25.488 GB, the host figure "unattributed". Host heap growth +27.1% over cycles 11–50, attributed by the gate to Buk's LibraryCompilationMemo retention, not to the GC | `roadmap/assessments/perf-parallel-001/gate.md`: 133, 312; 177.7 ms at 124, 189, 313; 135, 136, 228; 139, 217-218 |
| Known wrong-code defects | 22 accepted-wrong-code borrow defects on `main` | audit `10-diagnosis.md:11` |

The proportions matter more than the totals:
- The compiler is 28 times the size of the standard library written in the language.
- Three quarters of the tests exercise one subsystem.
- All 9,167 lines of Std contain only **four** hand-written borrow fact lists (`lib/Std.Kernel/src/kernel.buk:50,198,242`; `lib/Std.Thread/src/thread.buk:49`).

The public borrow-contract machinery is very large compared with what real code
ever writes.

## 1.2 Feature state

Five classes are used, as the brief requires:
- **works** — compiles and runs today, with corpus or ledger evidence;
- **partial**;
- **designed** — specified in `language/*.md`, not implemented;
- **planned** — on the roadmap only;
- **unknown**.

The full inventory is `research/01-buk-language.md` §1.2.

| Area | Works | Partial | Designed only | Planned only |
| --- | --- | --- | --- | --- |
| Ownership | Look / Change / Take with call-site `change`/`take`; Copy and `@move_only`; `take x with {}` | — | — | — |
| Borrowing | In-body inference with no lifetime syntax; `view struct`; `Shared`/`Weak` | Boundary algebra: 12 atoms, of which 4 have no producer; `.ExclusivePartition` admitted without its proof; 22 wrong-code defects | — | — |
| Failure | `fails E`, failure sets, bare private `fails`, `try`, `try for`, `catch`, `attempt`, one-step `From`, Panic vs Trap | — | `FaultContext` | — |
| Resources | MustDrop, `use`, `@cleanup`, fallible `Finish`, `defer`, StorageReclaim, Discharge | Five failure dispositions, with one gap (SEM174) | — | — |
| Allocation | `in storage: Allocator` forwarding, `scratch` | `into:` (5 corpus files) | `Arena`, `in: arena` (0 uses anywhere, yet the canonical teaching example), `Pool`/`Handle` | — |
| Execution | Inferred Direct / Suspending / Selectable; `await`; await elision for Direct calls; native threads | `Scope.Spawn` (a compiler primitive whose Buk body is `trap;`); `Operation` (value-backed only) | — | Select, Channel, deadlines, IO providers, worker lanes (async Sprints 3–8, none started) |
| Effects | Callable facts such as `noalloc`, `no_panic` | — | Effect ceilings `[uses(...)]`, capability declarations (0 uses) | — |
| Types | Structs, enums, unions, sealed types, integers, floats, const generics, `[T; N]` | Generic interfaces (SEM108), associated types, `erased` callables (do not parse) | Open sums, generative domains, i128 | — |
| Generics | Monomorphized static generics with `requires` | HKT `F[_]` and specialization: "validated" in the ledger but exercised by 2 run files | — | — |
| Metaprogramming | Scalar `const` (65,536-step evaluator); compiler-known `@derive(Eq, Hash, Ord, From)` | — | `$`, `quote`, reflection, generators, build actions (≈1,400 design lines) | Meta Eras 2–4 (17 slices) |
| Modules and packages | One file per module, explicit imports, three visibility levels, lock file | Manifest parser accepts a subset of the documented manifest | Workspaces, features, `[meta]`, artifact dependencies | Registry, version solving |
| `.bki` interfaces | Sectioned, content-addressed contract with separate identities; source-free compilation; early cutoff | Cross-machine trust | — | Distribution (DIST-001 parked) |
| Tooling | `--diagnostics json` with stable IDs, spans and fixes; `explain` for 30 codes; `facts` | — | `check`, formatter, LSP, test runner | — |
| Std | Kernel vocabulary, files, process, console, text output (mostly Windows) | Memory, async runtime | Number parsing, hashing, HashMap, Unicode, JSON, networking | The full Std rewrite (SR1–SR39), blocked behind the borrow close-out |

## 1.3 What Buk got right (keep)

| Idea | Why it is worth keeping | Evidence that it works |
| --- | --- | --- |
| **Look / Change / Take**, with `change` and `take` visible at the call and the mode declared on receivers | Read, mutate and own are the three things a reader needs at every call. No reference types and no `&`/`&mut` noise. | `dogfood/bsum/src/aggregate.buk:121-161`; ledger `lang.ownership-modes` validated |
| **Typed failure as a separate control edge**: `fails E`, failure sets `A \| B`, visible `try`, `catch`, `attempt` | Compact and visible. No `Result` wrapping in signatures. Error sets compose without wrapper types; bsum's error union boilerplate disappeared. | `dogfood/bsum/PAIN-POINTS.md:34-36`; `language/failure.md:42-80` |
| **One forwarded allocation destination** (`in storage`) | Allocation is visible in signatures and nearly invisible at call sites. There is no hidden global allocator. | `dogfood/bsum/src/main.buk:22-24,95-113` |
| **Memory release separate from semantic finalization**: `@cleanup` (infallible) vs `Finish` (fallible) | It fixes the "Drop cannot fail" problem (Rust's `BufWriter` flush on drop). | `language/ownership.md:109-171` |
| **Borrow inference inside bodies, with no lifetime syntax** | The right user experience. bsum, 690 lines of real code, never mentions a borrow. | research/01 §9 |
| **Panic vs Trap**; nothing unwinds across C | Simple and honest at FFI | `language/failure.md:185-204` |
| **One Iterator protocol** with `for` and `try for` | One loop story; failure composes as sets | `lib/Std.Kernel/src/kernel.buk:191-247` |
| **Name-first declarations, word operators, value `if`, exhaustive `match`** | Regular and readable, and already implemented | ledger rows `lang.name-first-declarations`, `lang.value-control` |
| **Reasoned `unsafe "reason" { }`** | Machine-readable justification at every unsafe site | 300 run files use it |
| **The `.bki` idea**: one content-addressed interface with separate identities (contract, body, codegen, tooling) | With early cutoff, a Kernel edit followed by a bsum build went from 9.94 s to 2.77 s on the CLI, and to 0.82 s through the compile host | `roadmap/assessments/perf-parallel-001/gate.md:129-130` |
| **Structured JSON diagnostics** with stable IDs, spans and machine-applicable fixes | The right foundation for agents | `src/Buk.Compiler/Program.fs:72-196` |
| **Engineering practice**: phase-typed sealed IRs, the header-driven corpus format, fail-closed budgets, the greenfield rule, structural fingerprints, the partition object cache, honest measured gates | Each paid for itself | research/02 §9 |

## 1.4 Where the complexity comes from

### The mechanism

The language audit counted, for each pair of language axes, the decision rows,
slice specifications and corpus files that mention both. The method is a
keyword co-mention count, so it is approximate (`research/01-buk-language.md`
§10, scripts `matrix2.py`).

| Rank | Interaction | Decision rows | Slice specs | What the rule is |
| --- | --- | ---: | ---: | --- |
| 1 | ownership × borrowing | 69 | 194 | A Look argument is lent by reference or copied, depending on whether the callee's *inferred* relations name it. Write tokens make Look mean "exclusive". Change places must be restored before every exit. |
| 2 | borrowing × generics | 57 | 163 | Default readings for missing facts (EL1, "rule 3"), template deferral ("a precompiled consumer of a deferred template is rejected"), conformance refinement (CONFREF1) |
| 3 | ownership × generics | 80 | 187 | `requires T: MustDrop` is a *permission*, not a constraint; the generic disposal law BF-G3 |
| 4 | ownership × failure | 39 | 178 | Every fallible Take proves one of five dispositions on every failure edge |
| 5 | failure × generics | 62 | 177 | Failure sets normalize after substitution; duplicate-arm errors surface at consumer call sites |
| 6 | ownership × cleanup | 54 | 149 | MustDrop overrides the ordinary store rule; an unregistered MustDrop may not be live across any operation not proven panic-free |
| 7 | borrowing × failure | 28 | 154 | Borrowed failure payloads (FR1) duplicate the result-fact machinery on a second exit |
| 8 | callables × {ownership, borrowing, cleanup, generics} | 37–57 each | 106–133 each | Capture inference, invocation kind, environment reclaim, `must_drop` callables, default readings for callable types |
| 9 | cleanup × generics | 50 | 136 | `Discharge` with a compiler-synthesized `@default_noop` witness and `using` insertion |
| 10 | execution × {cleanup, borrowing, ownership} | 9–21 each | 63–72 each | Every suspension is a cancellation exit; pending operations retain loans. Few rows so far because async is mostly unbuilt; eight planned sprints would multiply them. |

**The pattern** (interpretation, research/01 §10). Every costly pair has a
proof-carrying side (borrow relations, obligations, execution class) and an
abstraction side (generics, callables, interfaces, `.bki` projection). Pairs
without a proof-carrying side are cheap; metaprogramming × iteration and
allocation × execution barely register. Every abstraction had to transport
every proof fact faithfully, and re-verifiably against forged input. Each new
fact therefore multiplied across generics × callables × interfaces × projection.

**Why the proof facts are inferred.** Buk infers public contracts from bodies in
about ten dimensions:
- borrow relations, access summaries and crossing facts;
- execution class and no-suspend;
- effects and allocation;
- `no_panic`, `no_trap`;
- failure eligibility.

The sources are September analysis A7 and `compiler/incremental-compilation.md:27-30`. "Body-bearing declarations infer a reducible public summary unless source pins it" (`language/borrowing.md:181-182`). That one decision has five consequences:
1. **Body edits are not local.** "A runtime-private edit *with unchanged public
   contract* does not semantically rebuild dependents"
   (`compiler/incremental-compilation.md:56-57`). The condition is the point.
2. **Contracts need a whole-program fixed point.** Relations and accesses are
   solved by SCC over call graphs, and their results feed the callers' lowering
   ("pending" arguments, phases P2–P6, `compiler/borrow-solver.md:915-923`).
   One designed phase never existed (P4). Another ran before the information it
   needed existed (P3 before P5), which caused defect #19 (audit RC5).
3. **Many producers per fact.** Of the 14 borrow questions the checker asks, 12
   have two or more producers. 10 of the 22 defects are two producers
   disagreeing (audit RC1).
4. **Verification cannot be independent.** Verifiers re-run the same inference,
   so "a mode disagreement is not possible by construction" (audit RC4).
5. **Caches must key on whole interface images** and replay recorded work
   (research/02 §1.4, §3.3).

Zaken's first rule follows directly: **public facts are declared, never
inferred from bodies** (see [02-philosophy](02-philosophy.md) P3).

### Concrete examples of overengineering

Each example is quoted or measured; the interpretation is labelled.

1. **Argument passing depends on the callee's inferred contract.** "A Look
   receiver or parameter that the callee's relations name as a borrow or backing
   source is lent by reference when its own storage can back a view … a view,
   span or other handle is passed as a copy" (`language/ownership.md:21-24`).
   The ownership document continues for another 30 lines of such cases before
   reaching Copy. *Interpretation:* the reader cannot know how an argument is
   passed without the callee's inferred relations.
2. **The boundary algebra outgrew its users.**
   - It has 12 atoms (`language/borrowing.md:91-124`), 5 "normal presentations"
     (`:650-668`), 6 iterator presets (`language/iteration.md:42-76`), the EL1
     default reading with an exception and a "rule 3" refusal (`borrowing.md:202-227`),
     and four TEMPLATE rules (`:147-164`).
   - Four atoms are produced by nothing; `generation_bound` is "accepted vacuously"
     (audit `10-diagnosis.md:156`).
   - It grew by five atoms or readings in four weeks (`:160-163`).
   - Std writes four fact lists in total.
3. **Five dispositions for every fallible Take.** Returned, Transferred,
   Discharged, Committed or Reclaimed, proved per failure edge
   (`language/ownership.md:173-194`). The published vocabulary still lacks a
   reclaim case (SEM174, `status/language-capabilities.json:54`).
4. **A permission spelled as a constraint.** `requires T: MustDrop` means "T *may*
   carry an obligation" (`language/ownership.md:202-206`). `Discharge[T]` needs
   a compiler-synthesized `@default_noop` witness, a lexical `using`
   insertion and value-specific proofs for `must_drop` callables (`:218-268`).
   It is threaded through generic Std code (`kernel.buk:240`).
5. **Type-parameter explosion in the iterator library (historical).** The
   September analysis (§2.8) recorded `MapIterator[I, Item, CallbackError,
   Error]` with four type parameters and two `From` bounds: typed failure
   composed through `From` edges. ERROR-COMPOSE-001 has since reduced it to
   `MapIterator[I, Item, CallbackError]` with `type Error = I.Error |
   CallbackError` (`lib/Std.Kernel/src/kernel.buk:249`). That structural
   failure set is the form Zaken keeps.
6. **Advanced type features came before basic ones.**
   - Higher-kinded types (`F[_]`) and specialization are "validated" in the
     ledger (`status/language-capabilities.json:28-29`). Two run files use `[_]`.
   - They were built before `f64`, number parsing, a hash map or a test framework.
7. **Metaprogramming is designed, not built.**
   - About 1,400 lines specify metaprogramming: 13% of the language
     specification (`language/metaprogramming.md`, `meta-examples.md`).
   - What runs is scalar `const` and four compiler-known derives
     (`metaprogramming.md:16-68`).
8. **The async runtime is designed, not built.**
   - The plan is eight large sprints (`roadmap/async-sprint-plan.md:18-26`).
   - `Scope.Spawn` exists as a compiler primitive whose Buk body is `trap;`
     (`lib/Std.Runtime/src/runtime.buk:405-409`).
   - Its rules already constrain ownership: every suspension is a cancellation
     exit (EI-CANCEL-MUSTDROP, `ownership.md:144-152`).
9. **The library lives in the compiler.**
   - There are 72 unary MIR operator cases for List, SmallList, Span, Box,
     Shared, Weak, Range and Process (`src/Buk.Mir/MirModel.fs:32-110`).
   - `GetDisjointMut` is special-cased in 136 places across 40 files.
   - Methods are still dispatched by spelling in places
     (`ForeignExpressionBinding.fs:246-263`, `Binding/BodyBinding.fs:5139,5848,7064`).
   - Adding one intrinsic touches 11–19 files (`roadmap/stdlib-rewrite-plan.md:56-64`).
10. **Verification became a second implementation.**
    - HIR is checked at ≈4.9 lines per production line.
    - Contract inference was 24.7% of compile work, including a confirmation pass
      with unchanged inputs (6.2%) and a re-derivation of the scheduler's own
      results (6.2%).
    - One interface pass ran twice (18.9%).
    - Borrow *solving* cost ≈0% (`roadmap/compiler-performance-plan.md:51-56`).
11. **The specification reads like a verifier checklist.**
    - Normative text cites decision IDs (EL1, BA11, RE1, FN3, CONFREF1,
      TEMPLATE-*, FAIL-EXIT1, NORETURN-CEIL1) within 200 lines of `borrowing.md`.
    - No sentence in `language/*.md` states the soundness promise
      (`10-diagnosis.md:154`).
    - The pre-`try` rule survives in four documents, including `AI.md:75`, though
      the compiler now rejects code written that way (SEM416).
12. **Evidence outgrew the code.**
    - 909 commits touched only documents; 599 touched only code.
    - One week added 4.2 million tracked "document" lines, mostly logs and JSON,
      including one 270,000-line diff log (research/02 §6.2).

### Root causes of tedious development, ranked

Condensed from research/02 §8. Each cause is classified so that Zaken can
attack it at the right level.

| # | Cause | Kind | What Zaken does instead |
| --- | --- | --- | --- |
| 1 | Rich public contracts inferred from bodies | language semantics | Declared boundaries; inference only inside bodies ([04-memory](04-memory.md)) |
| 2 | The same facts re-derived by many phases and producers | IR and architecture | One producer per fact, registered and tested ([11-compiler](11-compiler.md) §3) |
| 3 | Rules written as lists over IR forms, not one operation catalog | IR and architecture | One exhaustive operation table; no catch-all arms in semantic analyses |
| 4 | Depth before breadth: borrow precision and performance before a usable Std | sequencing | Breadth-first milestones driven by real programs ([16-roadmap](16-roadmap.md)) |
| 5 | Verification as a second copy of inference | architecture | Verify at trust boundaries; independence through a different algorithm (a dynamic checking interpreter) |
| 6 | Review and evidence ceremony on nearly every change (Tier C covers most compiler code) | process | Risk-sized review; defects tracked by the layer that found them |
| 7 | Semantics specified at the boundary, silent in the body | specification | A per-construct semantics table written before the checker |
| 8 | No generator over the semantic lattice; tests judge only human-written programs | testing | Generated programs with expected verdicts and runtime oracles from the first checker commit |
| 9 | Slow inner loop: 95.6 s compiler self-build, S3 24 min, full suite 37–38 min, ≈1.3 s .NET startup and JIT per compile | implementation language and tooling | A natively compiled compiler; loop budgets enforced as gates |
| 10 | Std inside the compiler and written against a moving language | sequencing and architecture | A fixed budget of compiler intrinsics; Std written against frozen milestones |
| 11 | Deterministic work-budget replay as a caching invariant | self-imposed architecture | Budgets bound input size; caches need not replay work |
| 12 | Monolithic files (`Binding/BodyBinding.fs` 13,340 lines) plus F# file order plus agent context limits | implementation language and process | Size limits without allowlists; a language without file-order constraints |

Two findings cut against the easy reading, and the proposal respects both:
- **The core semantics were judged correct twice.** The boundary algebra and the
  code agree in 14 of 15 probes (audit H3). The problem is not that the ideas
  were wrong. They were too many, too inferred and too entangled.
- **Reviews were costly but were the only effective defect finder.** Reviewers
  found 11 of the 22 defects, writers the other 11, and test layers found none
  (audit `10-diagnosis.md:107`). Zaken does not remove review; it adds the
  generators that would have found those defects first.

## 1.5 Where Buk took too much from Rust

Buk avoided Rust's most visible features: there is no `&`, no `'a` and no `?`.
It inherited Rust's *ambitions*, and with them Rust's hardest problems:

| Rust idea | Buk's version | Cost in Buk | Zaken |
| --- | --- | --- | --- |
| Lifetimes as first-class, fully general borrows | Lifetime-free, but every view anywhere, with inferred relations at every boundary | The 12-atom algebra; 33.5K lines of borrow code; 22 wrong-code defects | Views are restricted: declared at boundaries, one dependency per view value ([04-memory](04-memory.md)) |
| `Send`/`Sync` auto traits | Six crossing facts (Send, Share, Sync, ThreadLocal, NoSuspend, NoSend) | Partial after months (`language/concurrency.md:15-30`) | One type property, `local`, declared on exported types ([07-concurrency](07-concurrency.md)) |
| `impl Trait for`, coherence, `where` clauses | `conform … to`, `requires`, HKT, specialization | Validated features with almost no users | Interfaces with explicit conformance, no HKT, no specialization ([06-types](06-types.md)) |
| `Drop` plus linear types (Austral, Vale) | MustDrop, `@cleanup`, Finish, five dispositions, Discharge | Rows 3, 4, 6 and 9 of the interaction table | Destructors on every exit plus `@must_finish` types, with no per-edge proof vocabulary ([04-memory](04-memory.md) §4.2) |
| `async fn` with zero-cost futures | Inferred execution classes, explicit `await`, Operation, DrainSet, Select, Supervisor | Eight-sprint runtime plan; cancellation rules inside ownership | Stackful tasks, structured scopes, no `await` ([07-concurrency](07-concurrency.md)) |
| `\|x\|` closures, `[T; N]` arrays | Same | Syntax that reads like Rust | Zaken syntax drawn from Go, Zig and C#, with `(x) => …` lambdas and C-family postfix arrays `T[N]` (D-92). Zaken keeps `match … { .X => … }`, which C# switch expressions share ([03-language](03-language.md) §3.12) |
| Procedural macros and token streams (rejected) replaced by semantic Meta | A typed meta system with four authority profiles and Eras 2–4 | Designed for months, mostly unbuilt | One compile-time language with typed reflection, delivered early ([08-metaprogramming](08-metaprogramming.md)) |

Some Rust influence was good and stays: exhaustive sum types, `Option`-style
absence instead of null, explicit conversions, no exceptions, and
monomorphized generics for release builds.

## 1.6 Disposition of every major Buk mechanism

R = retain, M = modify, X = replace, D = remove. The "where" column points to
the Zaken section.

| Buk mechanism | Disposition | Where | Reason |
| --- | --- | --- | --- |
| Look / Change / Take and call-site markers | **R**, respelled lighter | 03, 04 | Best idea in the language; costs nothing in ordinary code |
| Copy-aware `take` rules | **M** | 04 | One rule: `take` moves; a Copy value is copied; no "retire a copy" case |
| In-body borrow inference, no lifetime syntax | **R** | 04 | Right user experience |
| Inferred public borrow relations (12 atoms, presets, EL1, TEMPLATE-*) | **X** | 04 | Replaced by declared view results with one default rule and one `from` clause |
| Views stored in any struct or container | **M** | 04 | Only `view` types hold views; owners never hide a borrow |
| Write tokens (`MutView`) where Look means exclusive | **D** | 04 | Mutable views are `change` views; mode words mean one thing |
| Lent-by-reference vs copy argument passing | **D** | 04 | Passing depends only on the declared mode |
| `fails`, failure sets, `try`, `catch`, `attempt` | **R** | 05 | Works and is distinctive |
| One-step `From`, `@derive(From)` | **D** | 05 | Structural error sets plus an explicit `catch e => fail …` replace implicit conversion |
| Borrowed failure payloads (FR1) | **D** | 05 | Errors are owned values |
| Panic vs Trap | **M** | 05 | One `panic`, which aborts; traps are an implementation detail |
| MustDrop, `use`, `@cleanup`, `Finish` | **M** | 04, 05 | Destructors on every exit; `@must_finish` for fallible finalization; no `use` keyword |
| Five failure dispositions, Discharge, `@default_noop`, `requires T: MustDrop` | **D** | 04 | Replaced by ordinary destructor semantics on every exit |
| `in storage` allocator forwarding | **R**, simplified | 04, 10 | Signature-visible allocation; direct arena allocations are views, arena-backed containers hold counted handles ([04-memory](04-memory.md) §4.6) |
| `scratch` bounded storage | **M** | 10 | Becomes a Std stack arena |
| Inferred Direct / Suspending / Selectable, `await` | **X** | 07 | No colour and no `await`; structured `scope`; a stackful first runtime, subject to the Phase 1 measurements ([07-concurrency](07-concurrency.md)) |
| Scope, ChildSet, Supervisor, Select, Operation, DrainSet | **M** | 07, 10 | One `scope` construct plus a small Std surface |
| Six crossing facts | **X** | 07 | One `local` type property, declared on exported types |
| Effect ceilings, capability declarations, authority grants | **D** (grants: **X**) | 09, 13 | Unsafe and FFI permissions become manifest facts checked in lock diffs |
| Nominal interfaces, `conform`, `requires` | **R**, smaller | 06 | Checked generics are needed for build speed and error quality |
| HKT, specialization, generative domains, open sums | **D** | 06 | No users; large cost |
| `opaque` / `erased` | **M** | 06 | `any Interface` for dynamic dispatch; opaque results dropped |
| Scalar `const`, compiler-known derives | **X** | 08 | Full compile-time execution of ordinary functions; derives written in Zaken |
| Meta Eras 2–4 | **X** | 08 | One compile-time language with derive and module splices, in roadmap Phase 4 |
| One file = one module, three visibility levels | **M** | 09 | One directory = one module; two visibility levels |
| `buk.toml`, relative-path dependencies, lock file | **M** | 09 | One manifest, minimal version selection, content-hash lock |
| `.bki` interface bundle | **R** as an idea, **M** in content | 09 | Declared facts only; generic bodies as typed IR; one identity per module |
| Authority grants (DPAPI-signed per machine) | **X** | 09 | Toolchain-owned std needs no grant; FFI permission is a manifest fact |
| JSON diagnostics, `explain`, `facts` | **R**, extended | 13 | The agent interface; `explain` for every code |
| Phase-typed sealed IRs | **R** | 11 | Cheap and effective |
| HIR as a clone of the bound tree | **D** | 11 | Every IR must genuinely lower |
| Verify-everywhere, Shadow and Paranoid modes | **X** | 11 | One structural verifier plus an independent dynamic oracle |
| Containers and spelling-dispatched intrinsics in the compiler | **D** | 10, 11 | At most 25 intrinsics with irreducible reasons, resolved by declared identity ([10-stdlib](10-stdlib.md) §10.1) |
| Header-driven corpus format | **R** | 11 | Cheap to extend |
| Greenfield rule, fail-closed budgets, honest gates | **R** | 11, 16 | They prevented other problems |
| Receipts binding reviews and tests | **M** | 16 | Kept for releases; not on every edit |
| Tracked evidence in git | **D** | 16 | Evidence goes to artifacts with a size cap |
| F# on .NET | **X** | 11 | Rust, the owner's decision (D-Q5; [11-compiler](11-compiler.md) §11.1) |

## 1.7 Lessons Zaken must not relearn

1. **A fact the compiler infers across a boundary becomes public API, a
   whole-program analysis and a second producer, all at once.** Declare it or
   keep it inside the body.
2. **A proof-carrying feature costs `features × abstractions`.** Before adding
   one, list every abstraction it must cross. If the list is long, find a design
   that needs no proof at that boundary.
3. **Every IR form needs a row in one catalog**; every analysis reads the
   catalog. An unlisted form is a compile error in the compiler, not a `| _ ->`.
4. **Independence must be designed.** A verifier that calls the producer
   confirms only that the producer agrees with itself.
5. **A language is usable when programs can be written, not when its hardest
   proofs are precise.** Breadth first.
6. **A feature in the documentation is a liability until it runs.** Design text
   that exists ahead of code leaks into the rules of features that do run, as
   cancellation exits leaked into ownership.
7. **The inner loop is the product for the people building it.** A 95 s self-build and
   a 24-minute S3 decide how many ideas get tried.
8. **Keep the library out of the compiler.**
