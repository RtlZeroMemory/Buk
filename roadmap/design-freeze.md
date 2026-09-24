# Design Freeze

Buk's foundational language, compiler architecture, package-interface
protocol, ownership/resource model, execution model, initial contiguous-storage
model, and implementation dependency plan are design-frozen for implementation.

The project owner ratified [D01–D12](buk-long-term-design-improvements-plan.md)
on 2026-09-05. Their canonical topic owners now include the product objective,
captured lock policy, timeout results, library artifact/trust contract, compiler
service/work bounds and product qualification. The restricted-if experiment is
accepted with its readability gate; it is not yet admitted source syntax.
(Superseded 2026-09-24: decision D3 in the
[decision log](../development/decision-log.md) ratifies value `if` and
withdraws the readability gate.)
The [roadmap](roadmap.md) owns the reconciled compiler-first execution order.
No implementation/evidence state advances merely because design is ratified.

The owner's 2026-09-08 [abstraction-composition amendment](abstraction-composition-plan.md)
additionally accepts consuming From with verified implicit eligibility,
explicit/inherent/default fulfillment and dispatch evolution, expected callable
context completion, and precise runtime-erasure eligibility. Topic owners are
reconciled below this freeze. Its explicit Map/Collect Error target is a bounded
experiment with an admission gate, not approved production API. The active
const/IO program continues under the amended roadmap without replaying evidence.

The frozen doctrine is: Look/Change/Take and visible call-site `change`/`take`;
principal closure capture/parameter authority inferred when one unique solution
exists, without hidden authority escalation; inferred local borrowing normalized
at public boundaries into a finite relation algebra; relation polymorphism for
generic lending without user lifetime variables; compiler-owned automatic
StorageReclaim distinct from MustDrop and explicit graceful finalization;
complete fallible-Take disposition; typed failure as control and Result as data;
compiler-owned cross-frame Panic cleanup and fatal no-cleanup Trap; colorless
inferred execution with optional published ceilings and explicit `await`; one
Iterator; `func`/`func change`/`func take`; nominal conformance with exact
inherent autobinding; visibly distinct named static, `opaque I`, and `erased I`
boundaries; honest captured storage policy; and one authenticated logical `.bki`
protocol consumed by compiler, LSP, and API diff.

Native fixed arrays are frozen as the dedicated structural type `[T; N]` with
compile-time `usize` N, element-list literals `[a, b, c]`, Copy-only repeat
`[value; N]`, inline owner-relative backing, checked indexing, Span/view
projection, and the ordinary Iterator/ownership/resource laws. There is no
`Array[T,N]` compatibility type. The contiguous ownership taxonomy is frozen:
`[T; N]` exact compile-time inline length; `SmallList[T,N]` inline bounded
runtime count with no spill; `OwnedArray[T]` separately allocated fixed runtime
length with no growth; `List[T]` separately allocated growable storage;
Span/MutableSpan borrowed access. Raw fixed arrays capture no Discharge payload
and never hide recursive resource destruction; dynamic/bounded resource
containers use the ordinary explicit Discharge doctrine. Exact array semantics
are owned by [arrays](../language/arrays.md).

## Post-Phase-5 normal-source amendment

Real Rift dogfood plus a second independent language review provided the
implementation/dogfood evidence required by this freeze to refine the normal
source boundary without reducing language power. The final target is owned by
[Normal-Source Ergonomics](../language/source-ergonomics.md) and is implemented
through the completed Phase-5R reconciliation plus later focused amendments such
as [Principal Closure Authority Inference](principal-closure-authority-inference-freeze.md).

The design-cemented amendment is:

- preserve the semantic allocation doctrine `choose -> propagate -> capture`,
  but replace allocator-specific `using Allocator storage` with a dedicated
  `StorageDestination` parameter role spelled `in storage: Allocator`;
- retain generic `using` for genuine non-storage lexical capabilities;
- allow at most one forwarded StorageDestination per function; auxiliary
  allocators remain ordinary explicitly selected values;
- never infer storage from locals/names/imports/globals and never synthesize
  System;
- keep all body-bearing borrowing inference and add a very small source
  presentation layer for common bodyless/public relation contracts while exact
  finite relation atoms remain the power road;
- infer omitted closure capture set/modes and closure-parameter authority when
  body demand plus the expected callable contract yield one principal result;
  keep ordinary call-site `change`/`take` visible, and never infer Copy/Take/
  Clone/Retain/Shared merely to make an escape or crossing legal;
- keep explicit capture lists as the power road for pinned Look/Change/Take,
  deliberate ownership transfer, exact capture-set auditing, or explicit Copy
  snapshot semantics;
- admit sealed Iterator-specific inference so an exact body-bearing
  `conform X to Iterator;` may derive Item, Error, ItemRelation, and selected
  Next execution only when each has one authenticated principal solution;
- do not generalize that rule into arbitrary associated-item inference;
- add principal local generic call inference from receiver/arguments/expected
  result/already-resolved projections, with constraints validating rather than
  searching and ambiguity falling back to explicit arguments;
- preserve `if` for Boolean control/early exit, `match` for algebraic/value
  branching, `is` for one refutable case, explicit return in statement bodies,
  and the existing loop forms;
- use objective semantics-preserving canonical diagnostics rather than
  subjective functional-style warnings;
- define Normal Buk as the default human/AI subset and require escalation only
  for a unique boundary/power capability;
- keep one canonical `Create` road per owner family and the existing Iterator
  `.Collect(...)` terminal as the materialization road;
- keep mutable collection iteration as `for item in values.Mut()`; no new
  `for change` syntax is introduced;
- keep storage-only builders under StorageReclaim and preserve `Build` for
  consuming ownership transfer rather than treating allocation as MustDrop or
  renaming it to semantic `Finish`;
- reserve unambiguous unary-case `@derive(From)` for the existing derive stage
  based on Rift boilerplate evidence; it does not create conversion chains and
  is not a bespoke pre-derive syntax.

All source shorthand must normalize before verified HIR/MIR and `.bki` to the
same explicit semantic truth as fully spelled source. No new runtime model,
allocation, boxing, reflection, exception control, GC, Future wrapper, or
Iterator universe is introduced.

The completed Phase-5/5R implementation remains historical executable evidence;
later focused source amendments must preserve its semantic contracts and update
first-party source atomically when their implementation lands.

## Semantic metaprogramming refinement

The later Phase-8 meta architecture has now completed its own focused design
review and is cemented in
[Semantic Metaprogramming Architecture Freeze](meta-architecture-freeze.md),
with normative user/compiler owners in
[`language/metaprogramming.md`](../language/metaprogramming.md) and
[`compiler/meta-evaluation.md`](../compiler/meta-evaluation.md).

That refinement preserves the original one-evaluator/no-backdoor doctrine while
simplifying the public surface and strengthening incrementality:

- ordinary deterministic Buk functions are dual-use compile-time functions in
  const-required contexts; there is no `const func` or `__ctfe`-like phase
  introspection;
- `meta func` is reserved for semantic/generation authority rather than ordinary
  table/value computation;
- the one evaluator exposes four authority profiles: ordinary const,
  derivation, provider expression, and explicit expansion;
- derives use `DeriveInput -> TypeView -> quote -> Declarations`; public
  `MetaValue[T]`, root `DeriveView`, `DeclSet`, and the mirrored builder-AST
  direction are rejected;
- provider `expr` is the deliberate bounded code-reification road for SQL,
  shaders, validation, compute and similar DSLs; ordinary body/HIR/MIR rewrite
  hooks remain forbidden;
- broad `ProgramView` is replaced by explicit `PackageSet` plus indexed lazy
  semantic queries and exact property-read dependencies;
- expansion uses immutable dependency-driven declaration-elaboration rounds so
  generated declarations can serve later source signatures without exposing
  same-round partial state;
- declarations and logical `Artifacts` are separate outputs; `MetaInput` and
  hermetic external tool actions replace ambient build-script authority;
- exported ordinary/meta functions use lazy authenticated
  `CompileTimeExecutable` companions so source-free CTFE/meta matches
  source-present semantics;
- stable semantic reflection may expose ownership/resource, failure, execution,
  public relations/crossing, HKT/conformance identity and authenticated FFI
  treaty facts, but never compiler AST/HIR/MIR/solver/backend identities.

This refinement is a design freeze, not implementation evidence. Capability
state remains truthful until Phase-8 executable receipts land.

## Borrow-checker precision finish

The validated Phase-3 Borrow Core is retained as the production foundation. Its
Phase-8 finish is cemented in
[Borrow Checker Finishing Story](borrow-checker-finishing.md), with normative
language/compiler owners in [`language/borrowing.md`](../language/borrowing.md)
and [`compiler/borrow-solver.md`](../compiler/borrow-solver.md).

The finish does **not** replace the existing Polonius-family fixed-point solver
or add another checker. It completes the same engine along the remaining
high-value precision axes:

- full edge/path-sensitive conditional reborrowing rather than coarse branch
  joins;
- inferred/projected finite callable AccessSummary so field/place precision
  survives function boundaries;
- bounded compiler-owned disjointness/partition proofs for fields, constant
  indices, checked ranges, split APIs, chunks, iterator partitions and later
  parallel partitions;
- discriminant-sensitive sum payload places and strong updates that preserve
  loans/resource obligations;
- safe internal backing/self-reference only when existing backing/address
  stability and construction/cleanup rules prove it, with no `Pin` or lifetime
  glyphs;
- static provenance continuity through supported raw operations, while lost or
  foreign provenance still requires explicit unsafe/authenticated evidence;
- demand-driven precision, exact source-free summaries, malformed/mutation
  proof-fact validation, and shortest missing-proof diagnostics.

The public boundary relation algebra gains exactly one new stable atom,
`Disjoint(place, place)`. AccessSummary is a separate callable-contract class.
Edge predicates, partition identities, arithmetic proof state, provenance IDs,
loan/point IDs and proof graphs remain compiler-internal. There is no general
SMT solver, separation-logic syntax, fractional-permission language, place
lifetime syntax, `Pin`, or theorem/proof scripting.

Strategically this is `BORROW-FINISH-001`, implemented after HKT/specialization
and before Shared/Weak, broader concurrency, semantic meta, retained callbacks,
SIMD/parallel iteration. Later features reuse the one finished alias/ownership
analysis rather than growing feature-specific borrow/race checkers.

Runtime alias/provenance sanitizing, dynamic UAF instrumentation, or a paranoid
memory-safety mode are intentionally **not** part of this static gate and remain
a separate design discussion.

## Rejected ergonomics alternatives

The reconciliation specifically rejects:

- merely renaming allocator `using` while retaining generalized allocator
  candidate search;
- allocator context/dynamic-scope-looking blocks;
- hidden System/default allocation;
- allocator type parameters on ordinary owner identities;
- lifetime glyphs or runtime borrow counters as the normal model;
- implicit Clone/Shared/erased dispatch or unsafe ownership bypass;
- forcing explicit closure capture lists or closure-parameter `change`/`take`
  when one principal authority solution is already derivable;
- silently upgrading an inferred closure borrow into Copy/Take/Clone/Retain/
  Shared to satisfy escape or concurrency;
- universal `?`, exceptions, universal Result-returning functions, or
  Task/Future coloring;
- generator/yield implementation before the separately accepted
  [CORE-GENERATOR-001 contract and qualification](generator-iterators-plan.md);
- AsyncIterator/LendingIterator/FallibleIterator parallel protocols;
- structural interface satisfaction or general associated-item inference;
- arbitrary relation theorem/preset-composition syntax;
- active/extractor/property/regex pattern ecosystems or if-let/while-let/
  let-else/standalone-guard proliferation;
- universal tail-valued statement blocks;
- a free `Collect(source, ...)` alternate alongside the Iterator terminal;
- `for change` mutable-loop syntax during this reconciliation;
- universal collection aliases or constructor alias proliferation;
- subjective compiler warnings such as "prefer functional style";
- removing/depowering HKT, type lambdas, meta, FFI, unsafe, colorless async,
  specialization, or projection to achieve surface simplicity.

An `if` expression remains unadmitted, not constitutionally impossible forever.
Future dogfood must show a net reduction in normal-source entropy that cannot be
served cleanly by `match` before such a form can reopen design.

Preserved for later dependency milestones are HKT, constructor interfaces and
possible type lambdas; specialization; the frozen `BORROW-FINISH-001` precision
gate; the frozen semantic meta system (`const`, `@derive`, `meta func`, typed
`quote`, provider `expr`, explicit `expand`, `PackageSet` indexed queries,
logical artifacts and source-free executable companions); Shared/Weak; Smart FFI
wrapper automation and complex retained callbacks; open sums; generative
domains; broader channels, synchronization, native threading and lock-order
analysis; SIMD, semantic vector planning and parallel iteration; TZDB and
globalization; and LTO/PGO. Deferral removes none of their reserved
architecture.

Future design changes require an implementation-discovered correctness defect,
dogfood evidence, measurable usability/performance evidence, or a capability
that cannot compose through these frozen owners. This is the last broad
speculative design pass. Remaining intentionally unresolved language questions:
**none in the admitted surface**; explicitly deferred forms remain absent until
their evidence gate is met.

## Accepted 14 September 2026 amendments

[The full proposal assessment](history/fable-design-reassessment-2026-09-14.md)
records the corrected owner-requested additions and rejected rules. Canonical
topic owners now hold accepted future bits/ranges, surviving pattern bindings,
callable result relations, restricted-construction aggregates, consumer-led
arithmetic and bounded N-way selection. [The roadmap](roadmap.md) owns timing;
capability rows retain designed states until real implementation/evidence.

This is a bounded design amendment, not reopening settled ownership or source
doctrine. Keep explicit MustDrop/Discharge, inferred public contracts with
optional pins, orthogonal effects/authority, and the restricted-if human gate
(superseded by decision D3).
The narrow structural-range numeric exception activates only through its atomic
compiler-policy/standard/skill/source migration. Current strict policy remains.

## Name-first follow-up — CORE-DECLARATIONS-001

The owner-requested P16 amendment accepts name-first named value slots and
`in storage: Allocator` declarations, retaining call-site `in: arena`.
This supersedes type-first declaration order as the final source target and
the earlier final spelling of StorageDestination. Parameter roles, authority,
inference and storage semantics remain frozen.

[The atomic S12 migration](history/name-first-declarations-plan.md) follows S11 before
new callable/API breadth; the former callable/resource S12 moves to S13.
Current source stays on the old grammar until that publication. No permanent
dual syntax or extra human approval gate is added to this owner-authorized
change; restricted-if's separate human evidence requirement is unaffected
(that requirement is itself superseded by decision D3).

## Claude follow-up — N1–N12

[The corrected matrix](history/claude-follow-up-reassessment-2026-09-14.md) cements
intrinsic nominal enum Eq/Hash and represented conversion, strict declared-bit
flags, sealed readable aggregates versus hidden inline opaque representation,
bounded named static opaque storage, exact Clone/backing, authenticated retained
mutable partitioning and finite disjoint access. It strengthens the existing
Pool/Handle road and coherence/repair/naming documentation.

Reject the blanket struct/view-struct reclassification, package-DAG-only
coherence argument, automatic-equivalence repair classes, privileged derive
rebasing and closed consuming-name whitelist. Preserve ordinary ownership,
source-free authority, user-derive imitability and explicit cleanup. No new
compiler behavior or review clearance follows from these amendments.
The roadmap preserves S11/S12 and places each prerequisite before its consumer.

## 2026-09-16 generator amendment

The owner accepts [yields/yield/yield-next](../language/generators.md) to remove
adapter state/conformance boilerplate after ordinary static opaque completion.
It creates the one existing Iterator with explicit ownership/error/execution
contracts, not another protocol. The factory is lazy-body, Direct and inline;
forwarded None/error is nonterminal, ordinary return/fail terminal. Complete
never-started and parked cleanup, backing, source-free import and equivalence
evidence gate implementation. Earlier generator exclusions are superseded only
by this future gate; historical receipts and S13 scope are unchanged.
