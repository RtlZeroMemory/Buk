# PERF-IDENTITY-001: Sprint 4, stable identities and query families

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 4 of 5 in the [compiler performance plan](../compiler-performance-plan.md) |
| Minimum review tier | C (semantic identity, projection keys, symbols, diagnostics) |
| Pre-review | required after M1 and after M3 |
| Depends on | PERF-VERIFY-001 landed and measured |
| Unblocks | PERF-PARALLEL-001 |
| Decisions | ID1, DS1, FP1, CS-NATIVE2 (symbol half) (decided; plan §7 and §10.5) |
| Profile | stdlib-core |
| Status | PR77 is an [owner review/merge candidate](https://github.com/RtlZeroMemory/Buk/pull/77). Code candidate `a0be1b5c` has completed corrected final pre-check, three Tier C surfaces, authentic S3 and measured GT4. Host timing, pathology and heap misses are priced below; Tier A review of the four records is pending. “Landed through PR77” elsewhere describes the state after owner merge ([sprint record](../assessments/perf-identity-001/README.md)) |
| Supersedes | [QUERY-DRIVER-001](QUERY-DRIVER-001.md); [COMPILE-SCALE-003](COMPILE-SCALE-003.md) item 8 |

Line numbers are those of `8c1767cb`; re-anchor by function name.

## Goal

An edit costs its own body, its changed-interface fan-out and one relink. Every
identity that crosses a product boundary is stable (derived from content and
declaration keys, never from dense counters, allocation order or package-space
offsets), and the front end and MIR run as demand-driven query families whose
cache unit is the module and whose compute and dependency-recording unit is the
body. Execution stays serial in this sprint; Sprint 5 parallelizes the same
graph.

## Design constraints (from sceptic D)

- Bodies already feed headers before ordinary body binding: private bare-`fails`
  bodies are rebound in rounds that rewrite headers (`Binding/Binding.fs`
  ~1407-1478); constant initializers bind inside declaration completion;
  default-noop witnesses are allocated after all bodies and a second
  `fulfillConformances` follows (~1519-1580); `completeSignature` runs inside
  `findDeclaredOwnedHeaders` (header completion is lookup-driven). A strict
  "freeze headers, then bind bodies" barrier is therefore false. Header-affecting
  bodies become their own query nodes, solved as strongly connected components
  before the declaration layer they affect is frozen.
- `SemanticContext` is one package-wide set of dense counters whose `merge` keeps
  only high-water marks (`SemanticContext.fs` ~262-264); bodies need interned
  types immediately. Each body binds against a frozen global interner plus a
  body-local overlay interner; the merge assigns dense IDs by sorted stable key.
- `QueryExecutor` is single-threaded; query families must be demand-driven and
  re-entrant (Meta binds and evaluates a function while its package is binding,
  `compiler/meta-evaluation.md` items 3 and 7), never a fixed phase barrier.

## Milestones

- **M1 (identity groundwork):** T4.1–T4.5. Each output change is one decided,
  one-time change.
- **M2 (stable symbols):** T4.6.
- **M3 (query families):** T4.7–T4.8.
- **M4 (host reuse and gates):** T4.9.

## Tasks

### T4.1 Leak audit and the incremental parity comparator

- **WHERE.** The leaks sceptic D listed: closure/defer names from package
  offsets (`Binding/ClosureBinding.fs` ~1015, ~1061, ~1395, ~1431 →
  `Projection/ProjectionSourceIndex.fs` ~785-790 and code symbols); private
  symbols `buk_fn_{FunctionId}` (`Backend.Llvm/LlvmDeclarations.fs` ~273-282);
  counter-named literals and helpers (`LlvmValues.fs` ~37-60, `LlvmCallables.fs`
  ~205, ~567, ~671, `LlvmConcurrency.fs` ~886, ~1279); first-error selection by
  function order (`MirVerification.fs` ~1030-1040); `Relations` errors sorted by
  reflective `string` (`Relations.fs` ~1392); `MemberDemand` in import keys;
  package-space ranges and parse keys (`SourceSyntax/Syntax.fs` ~4613,
  `CompilerSession.fs` ~237); tests pinning raw IDs
  (`FiniteScalarNativeTests.fs` ~333, `NativeCollectionTests.fs` ~990,
  `ClosureContextTests.fs` ~330-366).
- **WHAT.** (a) Confirm or extend the list by a mechanical search for
  `FunctionId`, `TypeId`, `LocalId` and counters reaching `sprintf`/string
  interpolation in symbol, key or diagnostic construction; record each leak with
  its owner and the task that removes it. (b) Build the comparator used by every
  later task: for a program and an edit script (insert text before the first
  declaration of an earlier file; edit one body; revert), it compares an
  incremental result with a clean build of the final state: diagnostics (IDs,
  positions, order), `.bki` bytes, objects, executables. Pin bsum, the 50k
  program and 20 corpus packages.
- **WHY.** Every reuse in M3 is wrong if an identity shifts under an unrelated
  edit; every intentional output change must be a decided one-time change.
- **INVARIANTS.** none changed by this task.
- **TESTS.** The comparator and its edit scripts (`IncrementalParityTests`, new
  file; test-affinity rule).
- **ACCEPTANCE.** Audit list complete; comparator runs in `test -Filter`.
- **KILL.** none.
- **DEPENDS / TIER / SURFACES.** Sprint 3 / C / identity.

### T4.2 File-relative syntax and parse keys

- **WHERE.** Parser rebasing of ranges into package space (`Syntax.fs` ~4613);
  the parse-cache key including `member.Base` (`CompilerSession.fs` ~237).
- **WHAT.** Syntax trees store file-relative ranges; the package-space mapping is
  applied where diagnostics are rendered and where a range is compared across
  files. Parse keys are (file path, file content hash, parser identity).
- **WHY.** Inserting text in an earlier file today changes every later file's
  parse key and every range-derived identity.
- **INVARIANTS.** Diagnostic positions in output unchanged.
- **TESTS.** Comparator: insertion before the first declaration of file 1 reuses
  every later file's parse product (counter) and diagnostics are identical.
- **ACCEPTANCE.** Parse reuse 100% of unchanged files.
- **KILL.** none expected.
- **DEPENDS / TIER / SURFACES.** T4.1 / B / syntax.

### T4.3 Body-relative generated names (ID1)

- **WHERE.** `ClosureBinding.fs` ~1015, ~1061, ~1395, ~1431; `ProjectionSourceIndex.fs`
  ~785-790.
- **WHAT.** Closure and defer names become `<enclosing declaration stable key>/closure#<n>`
  and `/defer#<n>`, `n` the ordinal in the body's source order. Projection keys
  and symbols use them.
- **WHY.** Package-offset names change on unrelated edits, defeating every
  later cache.
- **INVARIANTS.** Under ID1, `.bki` stable keys and private symbols change once;
  diagnostics unchanged; runtime behavior unchanged.
- **TESTS.** Comparator: inserting code before a function does not change its
  closures' keys; the three raw-ID tests migrate to stable keys.
- **ACCEPTANCE.** Std `.bki` change only in the closure/defer key rows (diff
  report attached).
- **KILL.** If a name collision becomes possible (two closures with one key),
  stop.
- **DEPENDS / TIER / SURFACES.** ID1, T4.2 / C / projection keys.

### T4.4 Canonical diagnostic selection (DS1)

- **WHERE.** `MirVerification.fs` ~1030-1040 (first failing function in function
  order, then the first problem in worklist order); `Relations.fs` ~1392 (error
  sort by reflective `string`, also NR1 debt).
- **WHAT.** The first failing function is chosen by canonical source order
  (declaring file path, start offset, stable key); within a function the
  analysis's first problem is chosen by an explicit comparator (point order by
  block source position, then instruction index, then rule ID), not by dense IDs
  or worklist order. `Relations` sorts by an explicit key record, not `string`.
- **WHY.** Function IDs change when bodies are reused or bound in parallel; the
  reported error must not depend on it.
- **INVARIANTS.** Single-error programs unchanged; multi-error programs may report
  a different (canonical) first error once, under DS1.
- **TESTS.** A multi-error fixture with errors in two functions declared in
  reverse ID order; corpus expectations updated only where DS1 changes them
  (each listed in the sprint report).
- **ACCEPTANCE.** Comparator: renumbering functions (insert a declaration
  earlier) does not change the reported error.
- **KILL.** If more than 2% of fail-corpus expectations change, stop and report
  for an owner review of DS1's order.
- **DEPENDS / TIER / SURFACES.** DS1 / C / diagnostics.

### T4.5 Function-local MIR identities and per-function work capture

- **WHERE.** MIR local, block, point and loan IDs allocated package-wide
  (`MirModel.fs` ~941-972: `MirFunction` has no stable key);
  `MirAdmission`/`Pipeline` work capture per request.
- **WHAT.** Locals, blocks, points and loans are numbered per function;
  `MirFunction` carries its stable key (declaration key, or template key plus
  instance argument keys); each function's phase products capture their own work
  trace, replayed when reused.
- **WHY.** Prerequisite for per-function MIR products (T4.7) and for parallel MIR
  (Sprint 5).
- **INVARIANTS.** Outputs identical (MIR dumps change numbering only;
  StructuralFingerprint goldens re-captured under the decided change, once, with a
  diff showing only renumbering).
- **TESTS.** Comparator; MIR dump goldens.
- **ACCEPTANCE.** No output difference beyond renumbering in dumps.
- **KILL.** none expected.
- **DEPENDS / TIER / SURFACES.** T4.1 / C / MIR model.

### T4.6 Stable private symbols (CS-NATIVE2, symbol half)

- **WHERE.** `LlvmDeclarations.fs` ~273-282, ~421-451; `LlvmValues.fs` ~37-60;
  `LlvmCallables.fs` ~205-213, ~375-380, ~451-456, ~567-577, ~671-687, ~993-998;
  `LlvmConcurrency.fs` ~679-684, ~886-901, ~1279-1294; `LlvmCleanup.fs` ~483-485.
- **WHAT.** Private functions are named `__buk_<8-hex package key>_<16-hex hash of
  the function's stable key>`; literals become content-named `linkonce_odr`
  constants in a COMDAT (`any`); counter-named helpers become content- or
  owner-key-named. Public projection-owned symbols are unchanged.
- **WHY.** Objects of one module must not change when another module's functions
  are renumbered (Sprint 5's per-partition cache).
- **INVARIANTS.** Same-policy determinism; public ABI and `.bki` symbol facts
  unchanged; runtime behavior unchanged.
- **TESTS.** Comparator on objects; a hash-collision test (two keys forced to the
  same short hash are detected and rejected at plan time).
- **ACCEPTANCE.** Inserting a declaration in one module leaves every other
  module's private symbol names unchanged.
- **KILL.** If a hash collision cannot be detected deterministically, use the
  full 32-byte hash.
- **DEPENDS / TIER / SURFACES.** CS-NATIVE2, T4.5 / C / LLVM.

### T4.7 Front-end query families

- **WHERE.** `CompilerSession.fs` (query keys `BindModule:entry`,
  `TypecheckBody:Main`, `HirBody:Main`), `Binding/Binding.fs`,
  `DeclarationCompletion.fs` (State ~46-123: 6 mutable scalars, ~33 mutable
  stores), `BodyBinding.fs` (`ModuleState` ~25-41, `prepareFunction`),
  `Semantics/Query.fs`.
- **WHAT.**
  1. Query kinds: `Parse(file)`, `Headers(module)`, `HeaderBodyScc(scc)` (bodies
     whose results change headers: bare-`fails` inference, constant
     initializers), `DeclarationLayer(package)` (frozen after header-affecting
     SCCs), `Body(declaration key)` (bind + HIR + HIR verify), `DefaultWitnesses(package)`
     and `Conformances(package)` post-passes as explicit nodes.
  2. A `Body` product holds the bound body with body-local ordinals, generated
     closures/thunks/cleanup functions with ID1 names, requested applications and
     interned shapes as stable keys, facts, diagnostics, and its observed
     dependencies: positive and negative name, member, import and conformance
     lookups, candidate-bucket membership, constants and selected generic bodies.
  3. Binding a body reads a frozen global interner and writes only its overlay
     interner; replay registers the product's additions with the current
     snapshot's catalogs, allocating fresh dense IDs in sorted stable-key order.
  4. The module is the persisted cache unit (its bodies' products together); the
     body is the unit of recomputation and dependency recording.
  5. An unsupported replay shape recomputes through the same binder (one route),
     counted.
  6. The three hand-sequenced drivers (`CompilerSession`, `PackageCompilation`,
     `SourceFreeCompilation`) become one driver over these query families
     (QUERY-DRIVER-001's goal); the library, source-free and root compiles are
     query demands of the same driver. Delete the replaced sequencing code.
- **WHY.** At 50k a private edit rebinds and re-lowers 201 modules for one changed
  body (bind 4.6 s, HIR 1.7 s, plus MIR below).
- **INVARIANTS.** The comparator passes for every edit script; work and capacity
  replay identical; Meta's re-entrant demand remains expressible (a query may
  demand another while binding).
- **TESTS.** Comparator edit scripts: body edit, signature edit, insertion of a
  declaration that shadows an import (negative lookup invalidates), constant
  value change, generic body change consumed by an instance, revert.
- **ACCEPTANCE.** 50k private edit through the host rebinds only the edited
  module's bodies (counter: bodies bound = 1 for a one-body edit).
- **KILL.** If body products cannot replay the binder's state additions exactly
  after two approaches, fall back to the module as the compute unit (recompute
  the whole edited module and its dependents) and report; the module-level gate
  then applies.
- **DEPENDS / TIER / SURFACES.** T4.1–T4.5 / C / binder, query engine.

### T4.8 MIR query families

- **WHERE.** `MirAdmission`, `MirSummaryScheduler` (SCC loop), `MirTransforms`.
- **WHAT.** `MirLowered(function)`, `Contracts(scc)` with equal-contract cutoff,
  `Verified(function)` (Production verification from Sprint 3),
  `Instances(package)` as a worklist over stable application keys,
  `PhaseChain(function instance)` for specialize, primitive and codegen-ready.
  A changed function invalidates its SCC's contracts; equal contracts cut off
  callers.
- **WHY.** MIR is the largest cost of the 50k edit.
- **INVARIANTS.** Comparator; contracts identical.
- **TESTS.** A contract-changing edit propagates to callers; a private body edit
  with equal contract does not.
- **ACCEPTANCE.** 50k private edit through the host re-verifies only the edited
  module's functions and their changed-contract callers (counter).
- **KILL.** As T4.7.
- **CARRIED (PERF-REDUNDANT-001 T1.14(b), ruling R19).** A borrow explanation
  (`bukc explain borrow`) still compiles the program a second time: the borrow
  matrix engine's `snapshot -Explain` route and any user who builds and then
  explains pay two front-end runs, and source dependencies are not connected
  to the explanation (SVC007). Sprint 1 dropped a `build --explain-borrow`
  surface because the S3 sample explains no case. Serve the explanation as a
  query over this sprint's MIR query products (the `Verified(function)` facts
  of the last build), with one explanation and rendering owner, so explaining
  after a build recompiles nothing.
- **DEPENDS / TIER / SURFACES.** T4.5, T4.7 / C / MIR.

### T4.9 Host reuse across requests and memory plateau

- **WHAT.** The host retains the last successful snapshot's query products per
  workspace (LRU, memory ceiling); 50 edit/revert cycles of the 50k program end
  with a managed-heap plateau (no growth beyond 5% after cycle 10).
- **ACCEPTANCE.** Sprint gate below.
- **DEPENDS / TIER / SURFACES.** T4.7, T4.8 / C / host.

### T4.10 Per-root import preparation and body-level reuse (carried from PERF-PRODUCTS-001)

- **WHERE.** Per-root import preparation that PERF-PRODUCTS-001 T2.1 left per
  root (IMPORTS attribution over the corpus at `9a180efa`, summed test-s): wire
  merge `combineSourceFreeCompilations` 45.4, `ImportedDeclarations.prepare`
  27.4, `ImportedTypeCatalog.prepare` 14.1, catalog `rehydrate` 3.9
  ([IMPORTS matrix](../assessments/perf-products-001/members/imports.md)). Also
  the edit rows the host and early cutoff left: the 50k private edit through the
  host is the root's own compile of every module (HOST T2.7(b)), and a Kernel
  private edit recompiles all of Kernel (KEYS T2.3; PERF-VERIFY-001 T3.14 takes
  the verification share).
- **WHAT.** Inputs to T4.7/T4.8: price these rows again after T4.7 and T4.8, and
  remove what query families keyed by declaration and body identity make
  reusable (per-root preparation over unchanged imports; unchanged functions of
  an edited package).
- **ACCEPTANCE.** Contributes to gates 1 and 2 below; each removed row is named
  with its measured share.
- **DEPENDS / TIER / SURFACES.** T4.7, T4.8 / C / query families.

### T4.11 Carried from PERF-VERIFY-001 (priced remainders)

Each row was measured in Sprint 3 and left there by ruling; the numbers are the
Sprint 3 members' (indicative where timed on the shared machine). Price each again
after T4.7 and T4.8, then do it or record it `measured-short`. Two rows differ: (a)'s
acceptance is the carried plan §3 mirWork row, so if (a) ends `measured-short` the miss goes
through plan §5.9 again with data; (g) depends on neither T4.7 nor T4.8 and is not bound to
that pricing order.

- **(a) Contract inference by SCC with dependency recording** (PERF-VERIFY-001
  T3.8, ruling R34). T3.8's 12.3% is charge volume of the summary scheduler's
  pass structure, not time: an exact point-read memo of relation inference was
  priced at < 0.2% of wall (Std numeric policy: 1,361 inference runs in 858 ms of
  31.5 s, point reads 51 ms, 264 memo hits; 50k: 408 runs in 298 ms of a 44 s MIR
  column) and not committed (patch and pricing source kept in the Sprint 3
  coordination directory, `perf-s3/t38/`). The remaining lever is inference per
  contract SCC that records the facts each summary read, so an unchanged SCC is
  not re-inferred (the plan §4.2 MIR layer; T4.8's query family). mirWork must
  replay reused charges (plan §4.3).
  **Acceptance (PERF-VERIFY-001 R75, decision GT3):** mirWork ≤ 5.5M (Production),
  measured by `numeric-policy -Strict`. Sprint 3's gate row 3 missed it on the landed
  tree `2f25b663`: 5,925,947 (−15.1% from Sprint 2's 6,983,797), carried here under plan
  §5.9. Pricing: Kernel is 81.4% of the metric at 15 charges per target (two targets; own
  321,676, replayed 4,503,464), so cutting Kernel's own work by 8.8% removes 425,947 once its
  replays are counted (two targets × 15 charges). No budget is raised; a metric change stays
  a separate decision (MW1).
- **(b) SemanticGeneric borrow certificates keyed by stable identities** (ruling
  R44). For packages that import Kernel/Std, the previous and current
  `BorrowEnvironment` differ only in dense `TypeId`s (applications, definitions,
  arrays, type parameters, `CopyBound`), so SemanticGeneric certificates never
  hit; before Sprint 3 the later phases hit and hid it. A dense-ID leak across a
  product boundary (plan §4.3, K6), in T4.1's audit scope: key certificates by
  stable keys. Affects the host private-edit rows of Std programs such as bsum.
- **(c) Binder `TypeNormalization` remainder of HIR verification** (ruling R47).
  After T3.9/T3.10 the largest owner left in `sf-hir-verify` at 50k is
  `TypeNormalization` prove/matchHead through `HirTypes.prerequisitesSatisfied`
  (144 MiB sampled, about 150 MB): an O(rules²) same-interface scan in binder
  normalization with budget and `MatchWork` charges (declaration layer, T4.7).
  T3.10 measured `sf-hir-verify` 1,349 → 940 MB (−30.3%, short of −40%).
- **(d) The chained-statement pathology remainder** (PERF-VERIFY-001 T3.12,
  `measured-short`). One-shot, indicative: chained 8,000 statements 12.4 s
  (target ≤ 3 s); chained-generic 1,000/2,000 6.1/20.5 s, wall exponent 1.75
  (target ≤ 1.2), 4,000 and above refused by the BND001 relation budget. Trace of
  chained-generic 2,400: `deriveBoundaryLoans` 55% inclusive, of which
  `BorrowForwarding.rejectEscapingStores` → `survivesBoundary` 28% (for every
  exit, `MirStoreRecovery.originReaches` walks the target's reaching stores back
  from that exit: exits × body length) and `BorrowArguments.transientFacts` 22%
  through `BorrowExports.checkCallBoundaries` (every cleanup call the exit paths
  repeat re-walks its argument's temporary chain). Each needs an algorithmic
  change: reaching stores shared across exits; a per-function memo of transient
  facts that keeps `RecoveryProblem.set`'s last-writer effect for cyclic
  temporaries.
- **(e) `MirVerification`'s shape pre-pass ahead of P6 refinement** (ruling R56).
  T3.11's shape pre-pass runs after the header checks, SemanticGeneric
  materialization and the P6 refinement check and before every fact producer;
  moving it ahead of refinement needs the restructuring of
  `verifyUncheckedWithStructures` that T4.8's MIR query families bring (a
  forged-input precedence difference only; refinement is a source error that
  dominates verifier invariants by design).
- **(f) The NR1 architecture gate beyond the reflection API** (PERF-VERIFY-001
  final review FINAL-POLICY F4). The gate added in Sprint 3 refuses only
  `FSharp.Reflection`, `FSharpValue` and `FSharpType` in `src`. NR1 also bans
  `%A` and reflective `sprintf`, reflective union `ToString()` and `GetType()`
  dispatch. At Sprint 3, 20 `%A` uses remain in `src`, none added by the sprint.
  Extend the gate with a shrink-only allowlist of the existing uses.
- **(g) Host child processes start without a console** (PERF-VERIFY-001 post-landing
  gate, ruling R76). The client starts `bukc-host` with `DETACHED_PROCESS`
  (`HostLaunch.fs`), and `ChildProcess.run` does not set `CreateNoWindow`, so every console
  tool the host spawns (the linker) gets a new console allocated. Measured on `2f25b663`:
  host `link-execute` about 335 ms against about 46 ms one-shot, in every host scenario
  that links (also on Sprint 2's compiler). A throwaway probe (`lld-link --version`, ten
  interleaved starts from a process without a console) took 305 ms with
  `CreateNoWindow=false` and 26 ms with `true`. It is about 37% of the host bsum private
  edit (0.789 s), so it serves gate 2's ≤ 0.5 s. Fix at the one spawn owner,
  `ChildProcess.run`: `CreateNoWindow=true` for every redirected tool spawn. Acceptance:
  host `link-execute` within the one-shot band, and a test that the spawn options set no
  console. Sprint 4 picks it up because it serves that sprint's target.
- **DEPENDS / TIER / SURFACES.** (a), (e) T4.8; (b) T4.1; (c) T4.7; (d), (f), (g) none /
  C / MIR, HIR, harness, host.

## Acceptance (sprint gate)

1. Comparator passes on every pinned program and edit script.
2. Host: 50k private edit ≤4 s (LLVM is still one module); bsum private edit ≤0.5 s.
3. Memory plateau over 50 edit/revert cycles.
4. Decided one-time changes only (ID1, DS1, CS-NATIVE2 symbols, MIR renumbering
   in dumps), each with its diff in the sprint report.
5. Carried from PERF-VERIFY-001's gate (row 3, decision GT3): mirWork ≤ 5.5M
   (Production, `numeric-policy -Strict`), owned by T4.11(a); a miss goes through plan
   §5.9 again with data.

### Measured GT4 acceptance (12 October 2026)

The [full gate record](../assessments/perf-identity-001/gate.md) is on exact code
candidate `a0be1b5c01eb86037b26433b912cb4c9291f2c4c`, tree
`98149b27125db985f8eab261abde1830f2fa5d46`, before owner merge under R108.

| Acceptance | Actual result | Disposition |
| --- | --- | --- |
| Comparator | Exact S3 ordinary/aggregate/50k pins and negative oracles passed | met |
| Host 50k private edit ≤4 s; bsum ≤0.5 s | 18.145204 s [17.944817–18.5183737]; 0.6522457 s [0.6073798–0.6967717], N=5 | missed; existing T5.4/T5.5/T5.7/T5.8 owners, no target raised |
| 50k/50-cycle heap ≤5% after cycle 10 | 346,345,760 → maximum cycles 11–50 457,331,968 bytes; +110,986,208 bytes (+32.044916%), all 50 cycles completed | missed; R125 retention REPAIR assigned below |
| Approved output changes only | 45 corpus +48 matrix DS1 differences; zero phase-2/package differences; approved FP1/output records retained | met |
| Carried Production mirWork ≤5.5M | 5,344,379 ×3, distinct 1,019,595, compliant 39 sources/zero violations | met |
| M5 no regression (plan §6) | repeat 1.1086252/chained 7.4494874/independent 3.0074067 s, N=5, exceed GT3; chained-generic capacity failure ×5 | missed; existing PATH/HIR/MIR T5.8 with T5.2/T5.3, T5.7 as needed; failed generic row is not a runtime/performance pass |

Corrected authorized full pre-check and authentic S3 passed 11,067/11,067,
zero skips; three independent final-r2 Tier C surfaces cleared. Receipt/TRX and
review identities are in the gate record. M4 receipt 1285.739152 s =21.4289858667 min
is informative, separate from wrapper/grants time. Resource and idle-resident-
process deviations are disclosed; no fully strict protocol or causal historical
ratio is claimed. The frozen implemented language ledger's pending note dates to
the code-candidate pre-qualification checkpoint; completed executions above do
not promote it to validated. Owner merge, measured misses and priced carries
remain open. Raw values, allocation outliers and failed setup remain preserved.

## Review surfaces

1. Identity and projection keys (T4.1–T4.6).
2. Query families and replay exactness (T4.7–T4.9).
3. Diagnostics and test migration.

## Greenfield

Deleted: package-offset names, ID-ordered selection, reflective error sort, the
whole-package `BindModule`/`TypecheckBody`/`HirBody` keys, `MirReuseFacts`'s
SemanticGeneric remnants that body products replace.

## Exit and stop conditions

M1–M2 are landable without M3. If T4.7 falls back to module granularity, the
50k gate becomes ≤8 s and Sprint 5 proceeds.

## Final scoped dispositions (R104, R108)

The [completion matrices](../assessments/perf-identity-001/README.md#member-results)
and integration record preserve every executed result. R104 skips separate early
FRONT2/MIRQ reviews; FINAL-QUERY covers both, alongside the other two independent
Tier C surfaces. R108 requires an integration PR for the owner's merge; no
agent land/publish/train or main push. The coordinator runs S3 on the final code
candidate, then GT4 on that exact commit, then docs-only gate records and Tier A
review before owner merge. The four-body 50-cycle regression is not the 50k gate.

Exact stage-1 body replay and conservative MIR query families are retained.
Per-body HIR, fine dependencies, import bottom-layer wiring, total stable MIR
translation, substitution/instance products and receipt dedup have priced
REPAIR/NEW dispositions in [PERF-PARALLEL-001](PERF-PARALLEL-001.md#t58-priced-sprint-4-carries).
The second explain-borrow carry has its own [slice](EXPLAIN-BORROW-QUERY-001.md).
No confirmed wrong-code acceptance is carried. Phase 2 changes no output golden;
all 93 common-case diagnostics differences from 68061041 are the phase-1 DS1 set.

### R125 priced retention repair assignment

This is the tracked postqualification four-path amendment assigning a priced
follow-up to existing [PERF-PARALLEL-001 T5.8](PERF-PARALLEL-001.md#t58-priced-sprint-4-carries)
under plan §5.9/R125 and [decision GT4](../../development/decision-log.md).
The four-path scope leaves the later-slice spec, ledger and
[code-candidate coordinator snapshot](../assessments/perf-identity-001/coordinator-decisions.md)
unchanged; that snapshot covers **R0–R124**, while GT4 records R125.

- **OWNER / VERDICT.** LibraryCompilationMemo physical-product retention,
  T4.9 follow-up, assigned to existing T5.8: **REPAIR** of existing retention
  ownership/representation.
- **PRICE.** After cycle 10, +110,986,208 retained bytes (+32.044916%):
  346,345,760 → maximum cycles 11–50 457,331,968. Root object 2,750,223 bytes;
  query entries fixed at 14,481/14,482. Nine library plus 51 root versions
  (60 successful products) are inferred from complete telemetry and existing
  below-capacity owner behavior, not a runtime table census or profiled heap
  attribution. Bounded warming is a hypothesis, not a leak finding or waiver.
- **COMPLETE OWNING TASK.** Attribute retained bytes and repair their retention
  ownership/representation while preserving exact authority, admission, outputs,
  work/capacity, parent backing, cleanup and physical-hit policy, with default
  product capacity 64 and workspace capacity 4 unchanged.
- **ACCEPTANCE.** Repeat the original 50k/50 edit/revert cycle forced-compaction
  **≤5% post-cycle-10** gate; cover eviction beyond the existing capacity and
  cancellation/failure cleanup. No smaller cap, cache disabling, source/workload/
  GC tuning, weaker oracle or budget increase.

Timing/PATH repricing remains with T5.4/T5.5/T5.7/T5.8 (T5.2/T5.3 as appropriate).
The second Explain carry stays [EXPLAIN-BORROW-QUERY-001](EXPLAIN-BORROW-QUERY-001.md).
R97 production wiring is complete and has no carry. No wrong-code acceptance
is deferred. Qualified soundness/work wins remain distinct from missed gates;
owner merge and Sprint 5 start remain owner decisions.
