# Buk strategic finishing map

Status: strategic planning owner, ratified 2026-09-06.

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
[bounded compiler throughput work](development-throughput-plan.md) immediately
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

Rift and Weave remain required regression/product fixtures, but they are too small
to establish large-project ergonomics. Before activating the general Meta stack,
qualify at least one materially larger real Buk application (Beacon is an eligible
candidate) using multiple packages, IO, collections, typed failure, generic
utilities, testing, source-free dependencies and concurrency where appropriate.

Target order-of-magnitude: 20K-50K lines of maintained ordinary Buk, not generated
fixtures. Any repeated boilerplate or compiler/tooling pain found there outranks
speculative convenience syntax.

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
rather than adding syntax to excuse bad library APIs.

### Era 3 — finish concurrency/runtime

Retire bootstrap runtime bridges while implementing final waiter queues,
Operation/ExternalCompleter, Scope/Child, Select/DrainSet, canonical Channel,
BlockingExecutor, Supervisor/ServiceHandle and the admitted multi-worker host.
Exercise these in Beacon/serious dogfood. Reuse already validated native Thread,
Shared/Weak, borrow, projection and FFI work instead of rebuilding them.

### Era 4 — activate frozen advanced power

Only after ordinary Buk, runtime and distribution are credible: implement the one
const/CTFE evaluator, then derive/typed serialization/quote/provider-expand/Smart
FFI on that evaluator. Follow with optimization wave II, SIMD/parallel/LTO/PGO,
and remaining accepted open/generative/globalization breadth when named workloads
justify them.

## Dependency-oriented finishing sequence

Use this strategic sequence unless `roadmap.md` identifies a more specific already-
ratified dependency:

`semantic closure -> semantic explain/repair -> compiler responsiveness -> ordinary
Std/product road -> baseline code quality -> fresh-process .bki distribution ->
advanced concurrency/runtime -> serious dogfood qualification -> one CTFE/meta
stack -> optimization wave II -> remaining advanced breadth -> release exercise`.

Some independent work may interleave (notably source-free distribution with Std or
runtime work), but do not use interleaving to skip an explicit dependency or leave
a scaffold silently permanent.

## Current CODEX boundary and next-goal rule

**Do not disturb the currently authorized CODEX goal or reorder its three slices.**
Those slices were selected under the current roadmap/harness law and should finish,
receive their required independent reviews/evidence, publish individually as
applicable, and stop at their existing goal boundary.

This document is planning for what comes **after all three current slices finish**.
The next explicit owner-issued `/goal` should not reopen already-completed semantic
work. It should choose the earliest unfinished eligible work from the strategic
sequence above, normally beginning the remaining Era-1 closure/product-core work
that is not already satisfied by those three slices. Before authoring that goal:

1. reconcile live `origin/main` and the three published slice receipts;
2. re-run this map against actual code/status rather than assuming percentages;
3. mark which Era-1 obligations the just-finished slices actually closed;
4. form one bounded goal with a small ordered slice set and exact stop rule;
5. require cross-system acceptance so a local compiler fix is not accepted while
   projection, source-free consumers, runtime, Std or tooling truth silently drifts.

The next goal must preserve the repository's one-slice-at-a-time review/validation/
publication law. This strategic map authorizes no autonomous work beyond the
current CODEX goal by itself.

## Release-direction rule

Buk's next success criterion is not "implement every frozen advanced feature". It
is: **the already-built semantic power becomes fast, predictable and nearly
invisible in ordinary native software development.** New semantic universes lose
priority to correctness, responsiveness, diagnostics, Std/product quality,
distribution, code quality and real dogfood unless a concrete workload proves the
new feature is the blocker.

## 14 September 2026 reconciliation

The historical percentage estimates above are not recalculated from newly
accepted design. [The proposal matrix](fable-design-reassessment-2026-09-14.md)
identifies concrete missing integer/range/control/callable/aggregate contracts
and corrects overbroad cleanup, authority and annotation proposals.
[The live roadmap](roadmap.md) schedules them before their actual consumers.
They are designed targets, not reasons to downgrade bounded historical evidence
or to claim higher whole-product completion.

The [N1–N12 matrix](claude-follow-up-reassessment-2026-09-14.md) further closes
finite scalar/flags, encapsulation, backing/Clone, partition/disjoint access and
graph-handle contracts. It preserves the categories and existing semantic owners,
corrects false coherence/automatic-repair claims and schedules real consumer
proof in the live roadmap. This is design coverage, not new product maturity.
