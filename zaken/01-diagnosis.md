# 01 — Diagnosis: where Buk is, and what "overdone" means in numbers

Method: eight parallel research passes over the repository (language
owners, compiler, borrow/`.bki`, Std/dogfood, decisions/history) plus
external designs, one adversarial pass, one synthesis. Every Buk claim
below names the path that was opened. Line counts were measured in the
research checkout; treat them as dated, not eternal.

## 1. What Buk is today

A native, no-GC, LLVM systems language. Compiler in F# under `src/`,
standard library in Buk under `lib/` ([CONTEXT.md](../CONTEXT.md)).

The semantic core, per the owners:

- **Ownership as three modes.** Look = shared loan, Change = exclusive
  loan, Take = ownership transfer; `change`/`take` visible at call sites.
  `MustDrop` (a semantic obligation discharged by `use`/`@cleanup`) is
  split from compiler `StorageReclaim` (backing only)
  ([language/ownership.md](../language/ownership.md)).
- **Lifetime-free borrowing.** No reference type, no lifetime glyphs.
  Loans end at last reachable use; two-phase Change; at bodyless
  boundaries a finite algebra (`Owned`, `SharedBorrow`,
  `ExclusiveBorrow`, `BackedBy`, `PriorBackedBy`, `Disjoint`, …) is
  projected into `.bki` ([language/borrowing.md](../language/borrowing.md),
  [compiler/borrow-solver.md](../compiler/borrow-solver.md)).
- **Typed failure.** `func … : T fails E` is an edge, distinct from
  `Result[T,E]` data; mandatory prefix `try`, `catch`, `attempt`, failure
  sets `fails A | B`; panic, trap and cancellation are separate
  ([language/failure.md](../language/failure.md)).
- **Colorless execution.** Direct/Suspending/Selectable inferred, explicit
  `await`, no `Future`/`Task` in normal code; cancellation is drain, not
  failure ([language/async-execution.md](../language/async-execution.md)).
- **Explicit storage.** No global allocator; `in:`/`into:`/`in storage:
  Allocator`, owners capture their storage
  ([language/memory-allocation.md](../language/memory-allocation.md),
  [language/arrays.md](../language/arrays.md)).
- **Modules and projection.** One file = one module, declared name
  authoritative, `buk.toml`/`buk.lock`/`.bki`, package DAG
  ([language/modules-packages.md](../language/modules-packages.md)).

[CONTEXT.md](../CONTEXT.md) says it plainly: *"The semantic core is
mature. The ordinary-program surface is not."* That sentence is the whole
diagnosis in miniature.

## 2. The size of the thing

| Fact | Value | Source |
| --- | --- | --- |
| Compiler F# | 248 `.fs`/`.fsi` files, 259,305 lines (9 projects) | measured at candidate base `e6e83b743` under `src/`, excluding `obj/`/`bin/` |
| Largest project | `Buk.Semantics`: 113 files, 122,559 lines | same measurement |
| Largest file | `BodyBinding.fs`, 13,340 lines | `src/Buk.Semantics/Binding/BodyBinding.fs` |
| Architecture owners | 107 (104 `actual`, 3 `planned` by ledger status) | [status/compiler-architecture.json](../status/compiler-architecture.json) |
| MIR phases | 5 phantom-typed phases | `src/Buk.Mir/MirModel.fs` |
| Primitives | 112 identities, 11 families, each needing 5–8 hostile-evidence dimensions | [status/compiler-primitives.json](../status/compiler-primitives.json) |
| Harness | `tools/buk.ps1` ~4,300 lines + state/train ~4,000; 28 commands | `tools/buk.ps1` |
| Full suite (S3) | 12–24 min, ~11k tests (recent sprints) | `roadmap/assessments/perf-*/README.md` |

For calibration: this is a compiler larger, in lines, than many
production languages' front ends — built before the ordinary-program
surface (formatting, parsing numbers, a hash map, an LSP) exists.

## 3. Why compiler development feels tedious

The research converged on structural multipliers, not on F# or effort:

1. **Two semantic trees and five MIR phases.** HIR then five
   phantom-typed MIR phases (`SemanticGeneric` → `CodegenReady`), each
   constructible only through one admission owner. Every fact must be
   produced, translated and re-verified across phases. Verify-once was
   *unsound* until Sprint 3 moved defer/reclaim/await facts to the first
   phase; 21 later-phase-only rejections were measured on the way
   ([roadmap/compiler-performance-plan.md](../roadmap/compiler-performance-plan.md)).
2. **Inference of wide public contracts.** Contract inference was 24.7%
   of MIR work (including a 6.2% confirmation re-run and 6.2% P6
   re-derivation); interface-call resolution ran twice for 18.9%; the
   borrow solver itself was ~0%. The expensive part of Buk is not
   borrowing — it is re-deriving what was never written down.
3. **Identity and replay economy.** Stable identities, per-phase
   fingerprints, body replay (a 50k-line private edit "binds 1/replays
   4,215, lowers 1 and verifies 389") and query families keyed on
   executors that retain nothing ("10,446 family queries in one 50k
   edit", zero hits before a fix) — a whole second compiler whose
   subject is the first compiler's caching
   (`roadmap/assessments/perf-identity-001/README.md` lines 85 and 129).
4. **Carried performance gates.** GT1–GT5 repeatedly missed and carried:
   S3 ≤ 16 min missed at 23.98 min; 50k edit ≤ 1 s missed at 10.66 s;
   heap ≤ +5% missed at +32%
   (`roadmap/assessments/perf-parallel-001/README.md`,
   `perf-identity-001/README.md`). Breadth kept landing on top of the
   miss. Process, not people: no rule froze features while a gate was red.
5. **Host-language friction.** Every F# file needs a maintainer header;
   compile order is explicit in the fsproj (113 `Compile` items for
   Semantics alone); no wildcards, no `module rec`; new files must also
   enter `status/compiler-architecture.json`; FS1182 is an error
   ([development/fsharp-code-standards.md](../development/fsharp-code-standards.md)).
   Each rule is defensible; together they tax every edit.
6. **Publication weight.** Tiered reviews, S3 receipts, authority grants,
   `land -Rebase` — the strict harness is doing real work (it caught real
   unsoundness), but its fixed cost is paid per slice, so slices grow,
   so reviews grow. The harness is ~8k lines of PowerShell that must
   itself be maintained and reviewed as gate code (tier C).

None of this says the *semantics* are wrong. It says the *presentation
and production machinery* costs more than the semantics earn, at Buk's
current team size (owner + agents).

## 4. What is "overdone" in the language itself

Overdone does not mean "has features". It means a feature's *reasoning
cost to every reader* exceeds the capability it buys the few who need it.
By that test, from the owners:

- **Higher-kinded generics and specialization.** `[]` is the sole
  generic syntax *including* `F[_]` partial constructors; specialization
  is validated in the ledger
  ([language/generics-interfaces.md](../language/generics-interfaces.md),
  [status/language-capabilities.json](../status/language-capabilities.json)).
  Rust took a decade and still ships neither stably. For a simple
  language these are the first cuts.
- **Surface presentations of rare relations.** `.SharedFrom`,
  `.ExclusiveUntilChange`, trailing fact lists
  (`[pure, noalloc, borrows(...)]`), five fallible-Take dispositions,
  `view struct` beside `struct`, three allocator spellings
  (`in:`/`into:`/`in storage:`), `$` overloaded three ways
  ([language/source-ergonomics.md](../language/source-ergonomics.md),
  [language/syntax.md](../language/syntax.md)). Each is a second way to
  say something, i.e. a tax on the *one obvious way* rule Buk itself
  wants ([AI.md](../AI.md)).
- **Contract inference breadth.** A ten-dimension public contract
  (borrow, failure, execution, allocation, panic, send, …) is inferred
  and projected rather than spelled. Machines re-derive it (cost above);
  humans and agents cannot *see* it at the declaration. This is the
  single deepest "compiler does more than Rust" choice, and the one with
  the highest carrying cost. Zaken reverses it for public APIs
  ([03-language.md](03-language.md)).
- **Designed-ahead mass.** General meta, open sums and generative
  domains are `designed-implement-later`; generators
  `designed-foundation-required`
  ([status/language-capabilities.json](../status/language-capabilities.json)).
  Meta V2 is an accepted design whose own document says the examples do
  not execute today ([language/metaprogramming.md](../language/metaprogramming.md)).
  Design depth ran ahead of executable breadth: the language a newcomer
  must hold in mind includes facilities no program can run.
- **Authority ceremony.** Every edit to the flagship app invalidated its
  Std-graph grant: the next build fails `PRJ032` until grants re-run
  ([dogfood/bsum/PAIN-POINTS.md](../dogfood/bsum/PAIN-POINTS.md) row 20).
  Correct-by-trust-root and hostile to the inner loop, at once.

## 5. What is *underdone* — the other half of the problem

The dogfood flagship is a five-module file summarizer, and it still hit:
no number parsing, no `HashMap` (`StringMap` is a linear scan over a
`List`), no `Arena`, no text splitting or lines, no width formatting,
`Args` not iterable, file errors carrying a native code only
([dogfood/bsum/PAIN-POINTS.md](../dogfood/bsum/PAIN-POINTS.md),
`lib/Std.Memory/src/collections.buk`,
[status/stdlib-capabilities.json](../status/stdlib-capabilities.json)).
The Buk test framework is two functions (`Expect`, `ExpectEqual` on
`i32`); the formatter formats F#, not Buk; JSON has no parser; there is
no LSP slice or server project.

A language can survive missing libraries for a while. It cannot teach
itself: without `fmt`, `test`, parsing and a hash map, every new program
re-litigates basics, and agents have no fast feedback loop. Buk spent
its effort where compilers are hard (borrow soundness, projection,
verification) and deferred where languages are *adopted*. Zaken's
day-one rule ([07-stdlib.md](07-stdlib.md)) exists to invert this.

## 6. What Buk got right — and must not be thrown away

- The borrow core has **no reproduced accepted-unsound case** in the
  final-plan audit; the finishing direction is explicitly *not* "add
  Polonius" but finish the same least-fixed-point solver on
  edge-sensitivity, disjointness and discriminant axes
  (`roadmap/borrow-checker-finishing.md`,
  [roadmap/borrow-final-plan.md](../roadmap/borrow-final-plan.md)).
  Lifetime-free borrowing is proven *buildable* by Buk. Zaken starts
  from Buk's two-layer design rather than reinventing it.
- The **truth discipline**: accepted design, implemented behavior and
  executed evidence are separate states with separate ledgers. Agents
  did not hallucinate progress because the repo made it expensive to.
  Zaken keeps this as process law ([02-principles.md](02-principles.md)).
- **Slice, review and receipt machinery** — heavy, but it landed a
  five-sprint borrow programme and a five-sprint performance programme
  with dated assessments. Zaken keeps tiered review and affected tests;
  it cuts fixed costs, not gates ([08-compiler.md](08-compiler.md)).
- **The borrow witnesses.** Diagnostics that keep their loan graph and
  can be *explained* (`bukc explain`) are exactly the agent-first seed.
  Zaken generalizes witnesses into a facts API.

## 7. Root cause, in one paragraph

Buk optimized for *compiler-proven completeness* — infer everything,
verify every phase, project every fact, admit every primitive with
hostile evidence — on the assumption that completeness compounds. At
small-team scale it anti-compounds: each mechanism multiplies the
others (meta × incremental × projection × generics), while the surface
a programmer actually touches stayed unfinished. Zaken's thesis is the
dual: **spell the contract, shrink the mechanisms, finish the surface,
and let the compiler's extra work be spent on diagnostics and compile
speed — the two things both humans and agents feel every minute.**
