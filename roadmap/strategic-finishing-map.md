# Buk strategic finishing map

Status: strategic planning owner, ratified 2026-09-06; corrected 2026-09-24.

The current big picture is the [finishing map](finishing-map.md), and the live
delivery order is the roadmap's Delivery order (decision SQ1, 25 September
2026). This document keeps the long-term strategy and the maturity estimates.

**24 September 2026 correction.** The [assessment](assessments/buk-critical-analysis-2026-09-24.md)
found ordinary-program foundations missing that the estimates below understate:
single-file packages, no floats, no `u64`, no formatting or parsing, no HashMap
or Arena, and no Buk test framework. The whole-product estimate is corrected to
about 30–35% (semantic core about 75–80%). The eras are re-specified as lanes
in the [roadmap](roadmap.md#eras): Era 1 is now "ordinary programs", ahead of
distribution and advanced power. Where this map and the roadmap differ, the
roadmap and the [decision log](../development/decision-log.md) win.

This document turns the current implementation into a long-term finishing strategy.
It does not replace normative language/compiler/Std design, the capability ledgers,
or the vertical ordering in `roadmap.md`. It adds the missing planning lens: Buk is
very deep in selected semantic/compiler verticals, but final product completion is
uneven. A historical phase number or a `validated` bounded capability must never be
read as a percentage of the whole frozen language/product vision.

The canonical machine truth remains `status/*.json`. Percentages below are
engineering estimates against the final frozen design and exist only for planning.
They must not be copied into capability state or used as release evidence.

## Strategic diagnosis

Buk is not a prototype compiler. The repository has real production owners for
source syntax, binding/typechecking, HIR, MIR, borrow relations/provenance,
projection, ABI/codegen, LLVM lowering, compiler services, package loading and the
query engine, with substantial native/source-free/hostile tests. The strongest
areas are semantic correctness, ownership/resources, borrowing/provenance,
projection, raw C FFI and baseline native lowering.

The project is nevertheless not close to broad product completion. The largest
remaining gaps are final Std breadth, production async/runtime behavior, tooling
UX, package distribution qualification, measured compiler responsiveness,
Buk-specific optimization, serious dogfood scale, and the frozen general
CTFE/meta stack. Therefore the next strategic era is closure/productization, not
another wave of unrelated semantic breadth.

Approximate whole-vision completion is **55-60%**. This is deliberately not a
machine state and is not arithmetically derived.

## Implementation maturity by layer

| Layer | Planning estimate | Interpretation |
| --- | ---: | --- |
| Frozen language design | ~95% | Design is intentionally much further ahead than implementation. |
| Normal syntax/parser | ~90% | Real broad syntax/control/type surface. Meta/open-sum syntax remains future. |
| Semantic/type-system core | ~85-90% | Deep real implementation; closure and integration dominate remaining work. |
| Ownership/resource semantics | ~90% | One of the most mature areas. Partial construction and future subsystem integration remain. |
| Borrow/provenance | ~85-90% | Real NLL, relations, lending/provenance/disjointness. Improve diagnostics, stress and future-feature integration. |
| Generics/HKT/static abstraction | ~80-85% | Core semantics/source-free behavior exist; advanced ergonomics/performance tail remains. |
| Failure/Panic/control | ~90% | Mature semantic vertical with remaining bounded correctness closure. |
| Projection / `.bki` semantics | ~80-85% | Strong semantic artifact; distribution/trust/clean-process product story is less complete. |
| Raw C FFI | ~85-90% | Strong compiler side. High-level safe/Smart FFI remains future. |
| Baseline native backend | ~75-80% | Real native executables over a broad admitted surface. Not yet a mature optimization program. |
| Query/incremental architecture | ~50-60% | Real dependency/fingerprint/cutoff engine; industrial responsiveness/budgets/persistence/parallelism remain. |
| Buk-specific optimization | ~20-30% | Semantic specialization exists; broad MIR optimization/SIMD/PGO/LTO work remains. |
| Async compiler semantics | ~75-80% | Real stackless async/execution/state-machine work. Runtime completion is separate. |
| Production async runtime | ~35-45% | Bounded host and real pieces coexist with polling and explicit bootstrap seams. |
| Advanced concurrency | ~45-55% | Native thread/atomic/ring/sync mechanisms exist; final waiters/scope/operations/multiworker remain. |
| Std foundation | ~55-60% | Useful bounded foundation, not final Std completion. |
| Final Std breadth | ~35-45% | Collections/text/formatting/JSON/testing/temporal/globalization need substantial work. |
| Tooling/IDE/explain UX | ~30-40% | Compiler service and facts exist; final unified human/agent experience is incomplete. |
| Package/source-free distribution | ~55-60% | Strong projection/source-free semantics; fresh-process/clean-machine distribution remains. |
| General CTFE/meta | ~0-5% | Architecture/design is frozen; general production owner/evaluator remains future. |
| SIMD/parallel/LTO/PGO | ~0-10% | Predominantly designed future work. |
| Serious application qualification | ~30% | Rift/Weave are valuable but too small to prove large-project ergonomics. |

## Capability classification law

Every planned feature must be described using one of these implementation classes
in reviews and future goals. Avoid a single ambiguous `done` label.

1. **Production-real** — implemented through the actual compiler/runtime/Std path
   with meaningful semantic/native evidence. Examples include the parser, binder,
   HIR/MIR, ownership core, borrow solver, projection, raw FFI, native lowering,
   Shared/Weak and native thread foundations.
2. **Real but bounded** — genuine implementation with an intentionally restricted
   admitted envelope. Examples include the current RuntimeHost topology, query
   executor, foundation IO/Std surfaces and several concurrency primitives.
3. **Bootstrap-temporary** — authenticated bridge that exists only until ordinary
   Buk plus admitted FFI/runtime code can own the behavior. The compiler primitive
   inventory and its removal trigger are authoritative.
4. **Semantic scaffold / placeholder runtime** — public shape or ownership law is
   useful, but operational behavior is not yet the frozen production behavior.
   Scope spawn, production BlockingExecutor behavior and parts of Operation /
   ExternalCompleter / Select-Drain machinery currently fall here.
5. **Designed-implement-later** — frozen/reserved design without a production
   implementation claim. General Meta/CTFE, open sums, broad generative domains,
   SIMD/parallel and globalization remain in this category where capability ledgers
   say so.

A bounded or scaffold implementation is not a defect by itself. The defect is
allowing it to become an undocumented permanent compatibility path.

## Explicit temporary/runtime debt

The `bootstrap-temporary` trusted-runtime bridge family in
`status/compiler-primitives.json` is a deletion list, not permanent architecture.
Future concurrency/runtime goals must retire each role when ordinary Buk plus the
admitted native boundary can implement it. Do not add alternate compatibility
spellings when retiring a bridge.

The current runtime must also be judged operationally, not by API presence:

- the admitted RuntimeHost is bounded and not the final multi-worker host;
- Scope/Child heterogeneous ownership/outcome behavior is incomplete;
- Operation/ExternalCompleter paired producer/completion behavior is incomplete;
- BlockingExecutor is not yet a production blocking executor;
- suspending Mutex/Semaphore/Signal/Channel paths still rely on yield/polling where
  final waiter queues/wakeup ownership are required;
- Select/DrainSet loser ownership and cancellation are incomplete;
- Supervisor/ServiceHandle remain unfinished.

Conversely, do not call Channel/Mutex/Semaphore/Thread "fake": their existing
native storage, ownership, atomic/ring or OS mechanisms are real. The unfinished
part is the final scheduler/wakeup/cancellation/product contract around them.

## Std interpretation

`std.foundation = validated` means the bounded Phase-5 foundation milestone is
real; it must never be paraphrased as "the standard library is almost finished".

Near-term product work should prioritize:

- final Path/OsString owner-view ergonomics and short native IO;
- direct output/sinks/formatting without gratuitous owned intermediates;
- useful Iterator adapters/materialization in the order Copy -> owned/resource ->
  lending;
- real HashMap/HashSet and broader collection algorithms;
- production JSON parsing/serialization rather than narrow dogfood helpers;
- a real testing package rather than minimal Expect helpers;
- String/text/Unicode completion;
- temporal/globalization only after the core native-tools road is strong.

Std growth must remain explicit about storage, failure and ownership. Do not hide
missing runtime behavior behind convenience wrappers.

## Compiler responsiveness program

Compiler speed is a first-class product project. The owner now prioritizes
[bounded compiler throughput work](history/development-throughput-plan.md) immediately
after S11 and test-suite integration, before S12 and further features. Reuse
enough existing query/contract truth to measure and preserve correctness; full
explanation/editor completion is not a prerequisite. Measure before changing architecture.

Maintain reproducible baselines for cold parse/check/build and warm edits including
one-body, one-signature, one-generic/public-contract and dependency `.bki` changes,
plus Rift, Weave and a larger synthetic package. Record wall time, allocations,
peak memory, query count, cache hit/cutoff/recompute count, invalidated work and
phase timing.

Likely optimization candidates include parser allocation, semantic lookup tables,
stable-key/string churn, normalized type/conformance caches, projection lazy
loading, finer query ownership, retained generations, cancellation and bounded
request work. File size alone does not authorize a parser/binder/MIR/backend
rewrite or a cosmetic file-splitting project. Split owners only when a stable
semantic boundary and measured maintenance/performance benefit exist.

## Code-quality/optimization program

Baseline code generation correctness is real; Buk-specific optimization is a
separate unfinished program. Before advanced feature breadth multiplies lowering
complexity, maintain benchmark/code-shape gates for integer/array loops, bounds,
struct passing, enums/match, generics, static interface selection, Iterator chains,
strings/parsing, allocations, JSON, Shared/Weak, async direct erasure and FFI.
Compare against appropriate optimized Rust/Clang/Zig baselines to find catastrophic
abstraction overhead, not to manufacture benchmark wins.

First optimization wave should favor semantic facts Buk already owns: bounds-check
elimination, dead cleanup removal, static interface-call resolution, useful generic
specialization, noalias/disjoint metadata, direct-await erasure, scalarization-
friendly aggregates and simple Iterator fusion. LLVM remains the ordinary backend
optimizer; do not build a second general-purpose optimizer without evidence.

SIMD, parallel planning, aggressive inlining, vectorization proofs, LTO and PGO are
a later wave driven by named workloads.

## Source-free distribution closure

`.bki` semantics are one of Buk's strongest subsystems, but ecosystem completion
requires a stronger black-box boundary. A release-quality source-free gate must
prove a producer process can exit, producer source can be unavailable, a fresh
consumer process can authenticate the admitted signer/trust state, compile generic
and borrowed APIs plus native dependencies from the packaged artifact, link and
run. Repeat on clean supported target environments before claiming distribution
closure.

Same-process source deletion remains valuable evidence but is not equivalent.

## Serious dogfood threshold

Rift and Weave remain required regression/product fixtures. Qualify larger real
multi-package applications as ordinary Buk, runtime and distribution mature;
20K–50K maintained lines remain an order-of-magnitude goal for later large-project
ergonomics, not a prerequisite for core Meta. Era 2 Meta uses small independent
native oracles plus real JSON/schema/flagship consumers. Repeated product pain
continues to outrank speculative convenience features.

## Strategic eras

The long-term program is grouped into four eras. `roadmap.md` still owns precise
vertical order and dependency eligibility inside/between them.

### Era 1 — finish the compiler product core

Finish correctness closure already in flight, then converge stable semantic facts,
root-cause diagnostics/repairs, request accounting/budgets/cancellation/retained
generations and measured compiler responsiveness. Keep architecture evidence-
driven; no rewrite-by-file-size.

### Era 2 — make ordinary Buk excellent

Finish Path/IO/output, Iterator/materialization, collections, text/formatting, JSON,
testing and ordinary dogfood ergonomics. Establish baseline code-quality gates and
complete fresh-process source-free package transport/trust. Simplify Rift/Weave
rather than adding syntax to excuse bad library APIs. Deliver Meta M1–M3:
ordinary CTFE, reflection/static control, structural constants and user generation
with JSON. Close their [explicit gates](meta-architecture-freeze.md) before preview.

### Era 3 — finish concurrency/runtime

Retire bootstrap runtime bridges while implementing final waiter queues,
Operation/ExternalCompleter, Scope/Child, Select/DrainSet, canonical Channel,
BlockingExecutor, Supervisor/ServiceHandle and the admitted multi-worker host.
Exercise these in Beacon/serious dogfood. Reuse already validated native Thread,
Shared/Weak, borrow, projection and FFI work instead of rebuilding them.
Meta M4 adds authorized Code inspection, body transforms and quoted providers
against named product consumers, following its own prerequisites.

### Era 4 — activate frozen advanced power

Complete Meta M5 declared build actions and Smart FFI after M4 and distribution
integration. Follow with optimization wave II, SIMD/parallel/LTO/PGO and remaining
accepted breadth when named workloads justify it. Core CTFE and user derives
already belong to Era 2; they do not wait for this era.

## Dependency-oriented finishing sequence

Use this strategic sequence unless `roadmap.md` identifies a more specific already-
ratified dependency:

`semantic closure -> semantic explain/repair -> compiler responsiveness -> ordinary
Std/product road and Meta M1–M3 -> baseline code quality and fresh-process .bki
distribution -> public preview -> concurrency/runtime and Meta M4 -> serious
dogfood qualification -> Meta M5 and optimization wave II -> release exercise`.

Some independent work may interleave (notably source-free distribution with Std or
runtime work), but do not use interleaving to skip an explicit dependency or leave
a scaffold silently permanent.

## Next-goal rule

Lanes and their order live in the [roadmap](roadmap.md#lanes). A coordinator
starts lanes by assigning each session its lane's next slice spec. This map
authorizes no work by itself.

## Release-direction rule

Buk's next success criterion is not "implement every frozen advanced feature". It
is: **the already-built semantic power becomes fast, predictable and nearly
invisible in ordinary native software development.** New semantic universes lose
priority to correctness, responsiveness, diagnostics, Std/product quality,
distribution, code quality and real dogfood unless a concrete workload proves the
new feature is the blocker.

## 14 September 2026 reconciliation

The historical percentage estimates above are not recalculated from newly
accepted design. [The proposal matrix](history/fable-design-reassessment-2026-09-14.md)
identifies concrete missing integer/range/control/callable/aggregate contracts
and corrects overbroad cleanup, authority and annotation proposals.
[The live roadmap](roadmap.md) schedules them before their actual consumers.
They are designed targets, not reasons to downgrade bounded historical evidence
or to claim higher whole-product completion.

The [N1–N12 matrix](history/claude-follow-up-reassessment-2026-09-14.md) further closes
finite scalar/flags, encapsulation, backing/Clone, partition/disjoint access and
graph-handle contracts. It preserves the categories and existing semantic owners,
corrects false coherence/automatic-repair claims and schedules real consumer
proof in the live roadmap. This is design coverage, not new product maturity.
