# Compiler Testing Strategy

This document owns compiler, runtime, Std, tooling, and optimizer test
categories. Scheduling belongs to [validation](validation-policy.md).

Test the final production route with the smallest evidence that proves its
obligation. Exact diagnostics are behavior. Construct invalid internal states
deliberately. Tests never become alternate owners.
Documented future-capability suites activate only with their admitted roadmap
implementation phase; their presence here is not present support or an early gate.

## Required scenario matrix

Every feature and behavioral repair must cover all applicable contract paths,
negative neighbors, boundary classes and materially interacting mechanisms.
Before writing tests, enumerate this finite matrix in the existing acceptance
record: canonical requirement, scenario/input or injected fault, exact expected
behavior, test/evidence and any justified non-applicability. Missing cells remain
open work. Never claim all possible inputs from a few examples or use an
implementation's current output as the specification.

| Surface | Required cases when applicable |
| --- | --- |
| Ordinary behavior | Empty/zero, one, many, minimum/maximum, exact limit and just outside it; ordering, duplicates, identities, repeated use and relevant type/value shapes. |
| Rejection | Each rule's nearest invalid neighbor: absent, mismatched, duplicate, ambiguous, stale or forged facts; unsupported combinations and authority escalation. |
| Failure/state | Inject each declared failure at first, intermediate and final steps; partial progress, rollback, retry, early exit and failure precedence; prove forbidden side effects do not occur. |
| Ownership/lifetime | Copy/MoveOnly/MustDrop as relevant; aliases, retained loans, invalidation, transfer, residual inputs/partial outputs, exact cleanup counts/order on success, typed failure and controlled Panic; Trap's distinct contract. |
| Compiler boundaries | Direct and generic/default/associated/closure forms; producer/consumer and import/specialization/erasure transport; valid versus independently malformed HIR/MIR/artifacts at each affected admission boundary. |
| Platform/execution | Actual source-present/source-free/native and target claims; ABI values/layout, async/cancellation and controlled race schedules where affected; bounded work, invalidation and determinism. |

Cross this matrix with already-admitted mechanisms the feature can trigger,
following the [cross-system pressure tests](#cross-system-pressure-tests) below.
Exercise interacting pairs and higher-order combinations where order, state or
ownership changes the result; isolated happy paths are insufficient. Exhaust
small finite domains. For large domains use explicit equivalence classes,
boundary values and reproducible generated/property/fuzz cases, retaining seeds
and minimized regressions. Generated tests supplement targeted scenarios.
Do not activate unrelated unimplemented features or manufacture enormous test
cross-products without a distinct invariant, but never omit a relevant case to
save a gate. Unavailable evidence stays explicit and cannot satisfy its claim.

### Cross-system pressure tests

A feature is not vertically complete merely because its isolated syntax/API and
happy path work. Before publication, the slice inventories every already-admitted
semantic axis the feature can materially trigger and either tests that
interaction or records why it is structurally impossible or not applicable.
Relevant axes include:

```text
Look / Change / Take and Copy/move retirement
typed failure, Panic/Trap and fallible-Take disposition
MustDrop / cleanup / Discharge / StorageReclaim
allocation and StorageDestination forwarding
borrow/backing/invalidation/generation/access summaries
Direct / Selectable / Suspending execution and crossing
Iterator ownership/lending/residual semantics
capabilities/effects and unsafe/FFI boundaries
projection, source-free reconstruction and API diff
query identity/invalidation and structured explanation/repair
```

This is a bounded interaction matrix, not a Cartesian test explosion. Test only
interactions reachable through the feature's contract, and prefer seam-crossing
compositions that exercise several subsystem boundaries over many redundant
same-layer examples. A public or generic feature normally needs source-free
parity; an ownership/resource feature normally needs success, typed-failure and
Panic/controlled-exit traces; a suspending feature normally needs retained-loan,
cancellation/drain and crossing negatives; generated code must pass ordinary
admission rather than generator-only assertions.

Reviewers challenge the interaction inventory. A missing relevant axis is a
correctness finding, not optional polish: new power must compose through
existing owners instead of creating a parallel semantic universe.

## Assertions and negative injection

- Derive the oracle independently from the canonical contract. Assert actual
  results, state, values/error payloads, counts/order and absence of forbidden
  effects. Native claims require execution. Compilation is evidence only for
  compilation/admission; an unconditional exit code cannot prove unused behavior.
- A negative test starts from a known-valid seed, injects the intended defect
  and proves rejection at the intended owner/phase with the expected diagnostic
  ID and relevant witness/span. An unrelated parser failure, arbitrary exception
  or any nonzero exit must not make a semantic or verifier test pass.
- Inject missing/wrong/forged metadata directly at the affected trust boundary;
  parser rejection alone cannot prove the downstream verifier is sound. Fault
  injection preserves every unrelated precondition so the intended path executes.
- For each repaired defect/new safety invariant, show a failing-before result
  or a targeted mutation/counterexample that the assertion detects. Never merely
  mirror private helper output, update a golden to the buggy result, broaden the
  accepted error set or suppress a failure to turn the test green.
- Use independent reference/differential and metamorphic checks where the
  contract provides a sound oracle (for example loop versus adapter or optimized
  versus unoptimized). Two routes sharing the defective helper are not independent
  proof. Check invalid/precondition-false non-fire cases as well as equivalence.
- Make cases deterministic and isolated with bounded synchronization, fake
  clocks and exclusive artifact roots; no sleep-based race assertions, shared
  mutable fixture contamination or silent platform skips. Preserve production
  entry points, domain/slice traits and exact retained evidence identities.

## Review and completion

Every required reviewer deeply inspects test adequacy within their surface and carries
the individual `test-adequacy` lens. Reconstruct the matrix from the spec, inspect
the assertions and propose omitted failure/boundary/interaction cases before
accepting the writer's inventory. The writer executes proposed repros, fixes
confirmed gaps and obtains rechecks. A test count, green suite or line coverage
percentage does not discharge an untested requirement. No clearance with an
unresolved applicable matrix cell or a test that can pass for the wrong reason.

Use the existing modular suite and reusable domain helpers. Group independent
data cases and reuse immutable inputs where safe; avoid repetitive full compiler
builds, unnecessary native runs and a full tower per helper. Efficiency comes
from isolation, scheduling and reuse of valid evidence, not weaker assertions or
omitted negative cases. The final gate still runs every required scenario.

## Domain coverage

Frontend covers lexer invalidity, parser accept/reject/recovery, lossless round
trip, formatter idempotence, malformed source, exact spans, and package/import.

Semantics covers types/generics/interfaces, patterns, failure, ownership/use,
effects, allocation/backing, execution inference, and projection. Every
accepted shape has negative neighbors. Visibility cases prove inherited public/
internal/private fields and cases, opaque construction denial, and rejection of
mixed modifiers. Open sums prove mandatory fallbacks and stable-layout denial;
generative domains prove nonescape and non-unification.
Execution fixtures prove body inference, explicit suspension sites, bodyless
and callable Direct/Selectable/Suspending ceilings, Direct await erasure, and
rejection of execution keywords, constraints, interfaces, or generic
parameters. One Iterator serves both `for` and `await for`.
Ownership fixtures cover `take original with { ... }`, reject product update
without `take`, prove unchanged-field transfer/replacement obligations, cover
`take` patterns and receiver calls without a call-site receiver marker, and
preserve independent outer/callable/parameter modes such as
`take (func(...)) handler`, alongside declaration-shaped `func change
callback(change T)` normalization.

Control tests reject standalone `guard`, prove if/CFG refinement
after every Never-producing branch, and keep match-arm conditions scoped and
non-covering. Parser fixtures cover `Foo[Bar[Baz[Qux]]]`,
`Result[_,HashMap[String,List[User]]]`, `Array[T,N + 1]`, `F[G[_]]`,
`Map[Result[_,E],Array[T,N]]`, `Map[K = String,V = User]`, valid positional-
then-labeled and invalid positional-after-labeled/duplicate/unknown labels,
HKT holes, `Array[T,(N > 0)]`, `a < b`, and `a < b > c`. Expression fixtures
cover generic call/member/product-literal commitment, comparison lookalikes
beside all three continuations, malformed committed lists, missing closes,
doubled commas, deterministic bounded recovery, and formatter idempotence
without alternate generic syntax.

Interface tests prove that matching inherent members without an explicit
conformance do not conform; declaration-only and partial conformances bind
exactly one visible member; defaults and explicit associated items remain
deterministic; missing,
inexact, private-inaccessible, or ambiguous candidates diagnose; HKT and sealed
specialization retain nominal conformance identity; and `.bki` import never rebinds in
the consumer.
Interface-boundary fixtures distinguish named static parameters such as
`func Write[W](W writer) requires W: Writer`, opaque static returns such as
`func Open(): opaque Reader`, and runtime `func OpenDynamic(): erased Reader`;
prove associated-fact `.bki`
round-trip and consumer non-reselection; reject invalid erasure and hidden
materialization; and prove erasure allocates nothing unless separately boxed.

Type-member fixtures cover direct inherent functions on struct, view struct,
enum, flags enum, union, unsafe union, and opaque declarations; observing,
changing, consuming, associated, generic, constrained, and visibility forms;
opaque associated constants; foreign-type ownership rejection; and rejection
of every attempted reopen block. Derive fixtures prove that generation can add
conformances and helpers but cannot inject an inherent function into an
existing type.

Iteration covers Direct/await for, Iter/Mut/IntoIter, adapter execution/failure
merge, CollectError reductions, residual discharge, and fusion parity. HKT
covers holes, partial constructors, aliases, type lambdas, associated bindings,
const arguments, specialization, and `.bki` round trip. Callables cover
satisfaction, bounded lazy-adapter shared-capture inference, every explicit-
capture escape edge, and ABI pointers. Using tests cover zero/one/multiple
direct lexical candidates, same-name shadowing, explicit ordinary overrides,
nested scopes, nominal interface satisfaction, forbidden factories/chains, and
rejection of global/import/prelude ambient candidates. Availability cases cover
a moved candidate, an active conflicting loan, immutable-for-Change, and one
available candidate alongside one unavailable typed binding.

Meta tests cover evaluator equivalence, stage stability, authority attacks,
determinism, dynamic dependencies, immutable expansion rounds, hygiene,
multi-origin maps, derive imitability, cross-package executables, stale receipts,
cutoff, artifact conflicts, budgets, and malformed generated inputs.
Typed metadata adds field/variant grammar, independent metadata types, exact
typed value reads, wrong target/argument/default/duplicate rejection,
derive imitability including JSON, deterministic public `.bki`, private
redaction, and proof that no runtime reflection data or MIR operation appears.

HIR/MIR use readable semantic goldens plus adversarial invalid structures:
syntax-dependent HIR, missing facts, phase-inappropriate MIR, missing cleanup,
invalid failure/transfer/execution/ABI.

Borrow relation tests cover Look/Change/Take, two-phase Change, branches/loops,
backing/container provenance, reset/rewind/children, pending operations,
cross-await, and Send/NoSend, asserting facts and diagnostics.

Projection/ABI covers deterministic .bki, malformed import, API diff,
layout/calling convention, symbol identity, and private-data exclusion.

LLVM/native covers verification, object/link/run, unsupported fail-closed,
debug maps, runtime symbols, and no alternate backend.

Every optimization has before/after MIR, proof preconditions, equivalence,
stale invalidation, and non-fire cases. Optimized/unoptimized are differential.

Queries/services cover dependencies, cutoff, invalidation, cycles,
cancellation, snapshot isolation, concurrency, LSP parity, and explain reuse.

Std/runtime covers storage/invalidation/resources, collection atomicity,
Unicode/path round-trip, short IO, serialization, scopes/drain/select/channels,
and blocking saturation.

Fuzz lexer/parser, .bki importer, IR verifiers, borrow facts, JSON/serialization,
unsafe wrappers, and query schedules. Minimized failures become regressions.
The borrow targets exist: `pwsh ./tools/buk.ps1 fuzz -Target relation|borrow-program|bki-relation`
(BORROW-CORE-001 T2.14, [tests/fuzz](../tests/fuzz/README.md)). Each case has a
process-independent seed, every target has a negative control (a tracked patch built into a
private image) that must be detected within the gate-table budget, and the ordinary suite runs a
fixed-seed budget of each target (Category=Fuzz).

Unsafe tests attack unsafe-func body loopholes, reasons, trust grants, default-
deny RawFfi declaration/import/call, attempted unsafe-block bypass, exact-module
grant drift, pointer escape, Out/Uninit, packed borrows, detach, and unsafe-map
projection. FFI
treaty corpora cover SQLite, zlib, SDL, libcurl, and LLVM-C-like shapes,
including missing/guessed facts, lifecycle failure, errno ordering, retention,
callbacks, blocking, unknown extern allocation versus evidence-backed noalloc,
debug checks, and generated-wrapper re-entry.
Native-link corpora cover Windows system/static/import `.lib` distinctions and
DLL packaging, Linux/macOS archives and dynamic inputs, Apple frameworks,
object files, duplicate transitive occurrences, stable order, archive groups,
whole-archive, missing target entries, root confinement, content/SDK/toolchain
invalidation, product-boundary propagation, bindgen identity, loader/payload
pairing, normalized destination escape/collision, final verified LinkPlan, and
verified RuntimePackagePlan.
Parser fixtures cover unsafe statement blocks, unsafe-function internal blocks,
and value-producing unsafe expressions. Relation adversaries cover retention
without canonical loan/origin, early/wrong-owner/cancel-only retention end,
registered callback end, duplicate adoption/detach, detach without retirement,
detach followed by cleanup, unused Operation, cancel-then-drop, containment
transfer, arena reset, backing cleanup, and terminal drain.

For every supported C classifier, Clang-oracle fixtures call both C -> Buk and
Buk -> C across integer sign/zero extension, pointers, structs/unions/arrays,
homogeneous and mixed floating aggregates, nested aggregates, direct register
split returns, indirect/sret returns, alignment/packing/transparent wrappers,
callbacks, and function pointers on every Tier-1 target, checking layout and
runtime values. Tests search for and reject any C-source/alternate backend route.

SIMD validators attack overflow/float/reduction equivalence, tails,
gather/scatter/shuffle, OOB/alignment/alias/stale proofs, unsupported ISA,
logical width, hidden dispatch, fallback, and target cache identity. Text
validators attack invalid UTF-8/revalidation, unchecked conversion, boundaries,
builder bytes/borrow/Build/Clone/ToOwned/backing, Rune/Grapheme failure/escape,
Unicode clusters, native paths, NUL, formatting allocation/runtime parsing/
sink failure/capture escape, and display policy.

Comparison/localization validation attacks byte-different normalized Eq,
Hash/Ord laws, hidden folding/normalization/comparer state, ASCII protocols,
Unicode caseless correctness, Turkish I, linguistic/ordinal sort, and locale
influence on ordinary parsing/formatting. Ordinary String behavior is identical
across machine, user locale, environment, process/thread state, and presence of
the globalization package.

Temporal validation attacks every local/offset/zoned/instant conversion,
unique/ambiguous/skipped DST and resolver policy, TZDB version/provider/replay,
future intent, Jan 31/leap/DST Period arithmetic, wall-clock jumps, monotonic
domain mixing, scoped generative fake-clock escape/repeat/concurrency, fake
clocks, deadline/cancellation races, ISO/RFC precision,
explicit locale, and durable zoned schema consistency.

Concurrency validation attacks crossing/ThreadLocal/scoped arena captures,
forgotten Join/no detach, disjoint mutable children, heterogeneous result
types, worker failure/Panic and fatal-Trap domain behavior,
guard escape/await/reentrancy/poison/repair, Runtime acquisition cancellation,
channel/permit ownership, direct/proven/potential lock cycles, every atomic
order/strength/target/volatile case, Polonius branches/loops, safe data-race
adversaries, and explicit parallel effects/disjointness/allocator/reduction/
hidden-worker cases. FakeMonotonicClock replaces sleeps.

## Design-freeze adversarial battery

The Phase 0 corpus reserves one executable battery with these named groups:

- A, fallible Take: returned List input, preserved Resize allocation,
  Box discharge, generic rejection, and consuming-FFI disposition.
- B, reclaim: System versus Arena reclaim, builder-plan transfer, and semantic
  resource elements plus explicit container Discharge.
- C, boundary relations: one/either/multiple source, mutation/next-call and
  generation invalidation, bodyless declaration, inferred export, and
  unrepresentable provenance rejection.
- D, Iterator: owned/shared/mutable lending, `Next` invalidation, stable backing,
  generic ItemRelation, rejecting self-referential FlatMap, and Direct
  `await for` erasure.
- E, Panic: caller cleanup continuation, `no_panic` elision, containment after
  cleanup, Trap no-cleanup, and no Panic propagation through C.
- F, `.bki`: source-free use, closed generic capsules, relation import, lazy
  overlays, PublicContractHash cutoff, hostile counts/hashes/trust forgery,
  cohort rebuild, and hover without capsule loading.
- G, snapshots: private/public/docs edits, stable-product rehydration into new
  dense IDs, and rejection of cross-snapshot ID mixing.
- H, execution: Direct/Suspending inference, a Selectable ceiling with Direct
  body and later suspending implementation, exact-contract API diff, and
  rejection of colored constraint/keyword spellings.
- I, callables: all three invocation kinds, outer Take of `func take`, parameter
  mode independence, target-inferred erasure, and ambiguity rejection.
- J, Select: observable winner despite a stuck loser, DrainSet loan retention,
  backing-reuse rejection, Finish/DeferTo disposition, and explicit strict
  TwoAndDrain behavior.

## Running the suite

All builds and tests go through `pwsh ./tools/buk.ps1 ...`. The xUnit project
under `tests/Buk.Tests` is one assembly with explicit F# compile order. Each
test class is one collection; `xunit.runner.json` parallelizes collections up to
twelve threads. Native LLVM emission uses a fresh context per compile, and
artifact roots live under the current worktree `.buk/test-artifacts/` so
simultaneous worktrees cannot overwrite each other.

Slice traits (`Slice=syntax|semantics|borrow|mir|projection|backend|native|ffi|runtime|query|stdlib|concurrency|architecture`)
select product domains. Existing `Category=` traits, hostile-test IDs and
primitive-evidence attributes are unchanged. Type moves are recorded in
[test-suite-mapping.md](test-suite-mapping.md).

```powershell
pwsh ./tools/buk.ps1 test -FullSuite
pwsh ./tools/buk.ps1 test -Slice native
pwsh ./tools/buk.ps1 test -Filter 'Category=HirVerifier'
pwsh ./tools/buk.ps1 test -Slice semantics -Filter 'Category=SemanticCore'
pwsh ./tools/buk.ps1 test -Affected
pwsh ./tools/buk.ps1 check
```

A publication profile executes the full suite once; its TRX, which must contain
no failed, aborted or timed-out result, is the test evidence for every category,
including the HIR/MIR/LLVM verifier and Dogfood tests.

An ordinary `test` call requires `-Affected`, a `-Filter`, `-Slice`, or explicit `-FullSuite`.
`-Affected` maps the paths changed since the merge-base with `origin/main` to
filters through `development/test-affinity.json`; documentation-only changes run
nothing, and a path no rule can narrow needs `-AllowFullSuite`. A project file
whose only change is plain `Compile` items added or removed (in groups without
a condition or label, the other items keeping their order and group), with each
of those files changed too, selects through those files' rules. Any other
project change, including a reorder or a move between groups, keeps its own rule; for the test project
that rule is the full suite. `truth` requires every test file of the test
project to have a narrowing rule and every other file of it to be
classified.
Use the smallest test that distinguishes an edit, then an affected interaction
matrix at a coherent checkpoint. The harness verifies content and Release outputs
before reuse: documentation edits reuse compilation, a test-source edit rebuilds
the test project, and changed project references rebuild affected dependents.
Runtime-read inputs still invalidate test evidence. The terminal profile does
its complete settled qualification once.


## Tooling product acceptance

When the relevant tooling capability is implemented, apply the existing finite
scenario matrix to [editor services](../compiler/editor-services.md),
[debugging](../compiler/debug-information.md) and the
[delivery qualification matrix](../roadmap/tooling-product-plan.md#delivery-qualification-matrix).
Formatter reconstruction/idempotence alone, mocked LSP responses, plugin
registration and process launch do not establish their advertised product.

Use independent expected formatting and semantic/trivia invariants; unsaved
cross-file edits, stale/out-of-order/cancelled/failed generations, Unicode and
bounded lifecycle/protocol tests; proof/intent, name capture, partial edit and
undo counterexamples; real source breakpoint/step/locals with matched native
symbols and moved/unavailable/corrupt-value cases. Source-free navigation tests
observe lazy imports and honest coverage. Actual CLion/debugger evidence is
required for client/platform claims; CLI-only evidence stays CLI-only.

Every required reviewer reconstructs their surface's negative/boundary/interacting
matrix and inspects assertions and plausible corruption witnesses. Record the
fixed corpus, compiler/client/debugger/toolchain/profile identities and measured
latency/memory limits. Do not add fragile wall-clock unit assertions or rerun
unchanged full towers. Designed future tooling does not become a gate on S13
or another unrelated language feature merely through this section.

## Documentation integrity and example evidence

Documentation mutations use the existing harness tests: valid and missing local
files/headings, same-file and percent-encoded fragments, repeated headings,
headings hidden inside fenced examples, and unterminated or mismatched fences.
Generated `.buk` evidence remains outside canonical documentation checks. A
prose-migration regression must prove that prose outside explicitly selected
code regions is unchanged, including prose resembling declarations.

Parser-backed example qualification is delivered with the formatter/source
service corpus. Explicitly classify admitted examples, expected rejections and
future candidates; retain the fixture/context needed to parse or compile each
claimed executable example. Exercise whole and fragment forms, generic modes,
named payloads, comments, recovery and formatting round trips. Rejections assert
the intended diagnostic; future syntax is not silently counted as passing or
allowed to block unrelated language work. Syntax checks do not prove semantics,
native outcomes or the truth of surrounding prose.
