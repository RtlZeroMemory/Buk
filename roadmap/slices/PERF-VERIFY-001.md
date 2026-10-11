# PERF-VERIFY-001: Sprint 3, verify once at the fact-complete phase; dense analysis state

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 3 of 5 in the [compiler performance plan](../compiler-performance-plan.md) |
| Minimum review tier | C (verification policy, borrow, MIR) |
| Pre-review | required after M1 and after M2 (adversarial, soundness lens) |
| Depends on | PERF-PRODUCTS-001 landed and measured |
| Unblocks | PERF-IDENTITY-001 |
| Decisions | VC1, VC1-R, CORPUS1, FP1 (decided; plan §7 and §10.4) |
| Profile | stdlib-core |
| Status | landed (Sprint 3 of the [compiler performance plan](../compiler-performance-plan.md); seven members plus APPFACTS and CONFREF (owner ruling of 11 October) integrated on one branch; landed at `2f25b663` (S3 receipt: 10,789 tests under Shadow-assert, 12.0 min; gate measured after landing, decision GT3: every row met except mirWork 5,925,947, carried to PERF-IDENTITY-001 T4.11(a)); [sprint record](../assessments/perf-verify-001/README.md)) |
| Supersedes | [VERIFY-CONSOLIDATE-001](VERIFY-CONSOLIDATE-001.md) (all items); [COMPILE-SCALE-003](COMPILE-SCALE-003.md) item 3 |

Line numbers are those of `8c1767cb`; re-anchor by function name.

## Goal

Production verifies MIR once, at the phase where every borrow, cleanup and
suspension fact of the source program exists, and the compiler's later
transforms are verified in Paranoid mode only. The remaining analyses run on
dense per-function state. No program's acceptance, diagnostics or outputs
change.

## Why the order inside this sprint is fixed

At the baseline, 21 fail-corpus programs are rejected only after
SemanticGeneric: 3 await-result loan writes, 9 defer cases, 8 storage-reclaim and
scratch cases (Primitive) and one case at Instantiated. Defers are expanded,
storage reclaims inserted and awaits lowered only in the Primitive transform, so
their facts do not exist at SemanticGeneric. Gating the later verifiers first
would accept those programs. The facts move first (M2), a shadow run proves
nothing is left behind (M1 tooling, rerun at M3), and only then does the policy
change (M3).

## Milestones

- **M1 (shadow classification):** T3.1. Landable alone (test-only tooling).
- **M2 (fact producers):** T3.2–T3.4. Adversarial pre-review after M2.
- **M3 (policy):** T3.5–T3.6 and T3.11 (verifier ordering).
- **M4 (dense analyses, checked contracts and HIR allocation):** T3.7–T3.10 and T3.12.
- **Carried from PERF-PRODUCTS-001:** T3.13 (after T3.5), T3.14 (measured after M3 and M4)
  and T3.15 (first candidate); T3.16 is entry work, before the sprint's first timing.

## Tasks

### T3.1 Shadow verification: classify every later-phase rejection

- **WHERE.** `src/Buk.Mir/MirAdmission.fs` (`verifyWithReuse` ~134-171,
  `specializeWithWork` ~322-365, `primitiveWithWork` ~369-434 with the rejection
  relocation ~378-413, `codegenReadyWithWork` ~438-471); test helpers
  `tests/Buk.Tests/TestHelpers.fs` ~59-68, ~197-215; corpus runner; borrow-matrix
  engine.
- **WHAT.** A test-only verification policy `Shadow` (a value of the
  `VerificationPolicy` introduced in T3.5, built here first): every one of the
  five verifiers runs on its phase input; a rejection by a verifier after
  SemanticGeneric is recorded (phase, rule, rendered diagnostic ID and location
  after the existing relocation) and the pipeline continues with the unverified
  output **only** while the program had no SemanticGeneric rejection; the
  outcome reported to the test is the program's ordinary outcome. A harness
  command `pwsh ./tools/buk.ps1 test -Filter <f> -VerifyShadow <out.json>` runs
  the corpus and the borrow-matrix sample under it and writes the list of
  programs with any later-only rejection, with each later phase that rejects.
- **WHY.** The baseline log (first rejection only) cannot say whether Primitive
  would also catch the Instantiated-only case or whether a later phase reports a
  different ID or location. VC1 needs the full matrix.
- **INVARIANTS.** Production and test behavior unchanged when the policy is not
  `Shadow`.
- **TESTS.** The command itself on the corpus; expected first result: the 21
  programs of the baseline assessment §5 plus any matrix cases.
- **ACCEPTANCE.** The list exists for corpus + borrow-matrix sample + the MIR
  verifier, hostile and native suites, and is attached to the sprint report.
- **KILL.** If a later transform crashes on an input that only a later verifier
  rejects, record it as its own later-only case and stop continuing that input.
- **DEPENDS / TIER / SURFACES.** Sprint 2 / C / verification.

### T3.2 One defer-exit plan, read by SemanticGeneric and by `expandDefers`

- **WHERE.** `src/Buk.Mir/MirTransforms.fs` `expandDefers` (~2116, first point
  where a deferred thunk's accesses appear on exit edges); the SemanticGeneric
  borrow model (`BorrowIssue`, `BorrowForms`, `BorrowAccesses`).
- **WHAT.** Extract the decision "which deferred thunk runs on which exit edge,
  with which captured places" into one producer computed from the
  SemanticGeneric body (`MirDeferPlan`, new file in Buk.Mir after `MirFacts.fs`;
  fsproj and architecture ledger). `expandDefers` consumes the plan instead of
  deriving it. The SemanticGeneric borrow solver models each planned thunk
  execution as the accesses of the thunk's captured places at that exit edge.
- **WHY.** 9 defer programs are rejected only at Primitive today.
- **INVARIANTS.** Primitive MIR after `expandDefers` is identical to today's
  (fingerprint parity over the corpus); the 9 programs keep their diagnostic IDs
  and positions (now produced at SemanticGeneric); no accepted program becomes
  rejected (run the whole corpus, the matrix sample and the dogfood builds).
- **TESTS.** The 9 corpus cases (unchanged expectations); new fail cases for a
  defer that writes through an alias on a loop back edge and on a `fail` exit;
  run cases proving no new false positive (`run/defer/*`).
- **CARRIED (PERF-REDUNDANT-001 MIRB, ruling R21).** `expandDefers` was priced
  and left unchanged in Sprint 1: in Std's Primitive work (188,983 units at the
  baseline) it charges 52,334, of which 15,705 (30%) are `containsAwait`
  re-walking each rewritten value; every block is dequeued once. Fold that
  re-walk into the defer plan here (the plan knows which exits await) instead of
  a separate fix; ceiling about 1.4% of mirWork.
- **ACCEPTANCE.** Shadow list loses all defer cases.
- **KILL.** If any accepted program becomes rejected, stop and report.
- **DEPENDS / TIER / SURFACES.** T3.1 / C / borrow, defers.

### T3.3 One reclaim-liveness producer, read by SemanticGeneric and by `addReclaims`

- **WHERE.** `MirTransforms.addReclaims` (~3146; after T1.4 it runs on cached
  read sets and a backward liveness table); storage-owner reaching
  (`MirStorageOwners.reachingWithWork`).
- **WHAT.** Lift the availability and liveness computation that decides where
  storage is reclaimed into `MirReclaimPlan` (new file next to `MirDeferPlan`),
  computed from the SemanticGeneric body; `addReclaims` inserts reclaims from the
  plan; the SemanticGeneric solver treats each planned reclaim as a kill/write
  event of the reclaimed storage.
- **WHY.** 8 reclaim/scratch programs (g10, g10b, g10b2b,
  `scratch-exit-panicking-store`) are rejected only at Primitive.
- **INVARIANTS.** As T3.2.
- **TESTS.** The 8 corpus cases; matrix sample; the storage-reclaim suites.
- **ACCEPTANCE.** Shadow list loses all reclaim cases.
- **KILL.** As T3.2.
- **DEPENDS / TIER / SURFACES.** T3.1, T1.4 / C / borrow, storage.

### T3.4 Await facts and generic coverage at SemanticGeneric

- **WHERE.** `BorrowIssue.fs` ~2107 and `BorrowForms.fs` ~83-85 (`MirAwait` forms
  no loans and has no call form at SemanticGeneric); `BorrowAccesses.fs`
  ~1347-1400 (suspension demands read `Frame.AwaitPoints`, set only by
  `MirAsync.prepareSpecialization` ~1885; lowering sets `Frame = None`,
  `MirLowering.fs` ~5112); `MirTransforms.fs` ~2978-3061 (AwaitCancellation
  snapshots at Primitive); `MirVerification.fs` ~190-246 (SemanticGeneric
  materializes reachable applications) against `MirTransforms.fs` ~976
  (instantiation materializes all applications).
- **WHAT.** (a) `MirAwait` carries the awaited call's result relation and the
  SemanticGeneric solver forms the same loans the Primitive form produces.
  (b) Await points are planned at lowering (the set of points is a property of
  the body; the frame layout stays in specialization), so suspension demands
  exist at SemanticGeneric. (c) Instantiation materializes no application that
  SemanticGeneric did not verify: it prunes unreachable applications with the
  same reachability SemanticGeneric uses. (d) Explain the Instantiated-only case
  (`runtime-spawn-direct-change-parent-write`, SEM125 inside generic `Serve[C]`)
  from the shadow data and move its fact the same way.
- **WHY.** 3 await cases and 1 Instantiated case.
- **INVARIANTS.** As T3.2; SEM349 and transform-produced suspension conflicts
  keep their IDs and positions.
- **TESTS.** The 4 corpus cases; async suites (`MirAsyncTests`,
  `RuntimeCancellationTests`); a generic await test through a capsule.
- **ACCEPTANCE.** Shadow list is empty for corpus, matrix and suites.
- **KILL.** As T3.2. If (c) changes which applications are emitted, stop.
- **DEPENDS / TIER / SURFACES.** T3.1 / C / async, borrow, generics.

### T3.5 The verification policy owner (VC1, VC1-R, CORPUS1)

- **WHERE.** `MirAdmission.fs` (all five verifications; `verifyDerivation`
  ~114-124; phase-keyed `MirReuseFacts` ~27-97; physical CodegenReady proof
  branch ~442-446; Primitive relocation ~378-413); `LlvmModule.fs` ~104-114
  (`BUK_LLVM_VERIFY_EACH`) and its three other readers in
  `LibraryCompilationMemo.fs` (~192, ~288, ~491); `TestHelpers.fs`; `tools/buk.ps1`
  `validate`.
- **WHAT.**
  1. `VerificationPolicy = Production | Paranoid | Shadow` in `Buk.Base` (one
     owner), read once from `BUK_VERIFY` (absent = Production; `paranoid`;
     `shadow` test-only) by the request entry and carried in `CompilationWork`;
     `BUK_LLVM_VERIFY_EACH` is absorbed (Paranoid implies per-pass LLVM
     verification) and its four readers deleted.
  2. Production: verify SemanticGeneric (structure, authority, refinement P6,
     borrow, flow, cleanup); imported `.bki` always fully verified; the four later
     verifications and P6 re-derivation (VC1-R) do not run. Paranoid: today's five
     verifications, fresh, without certificates, plus re-derivation and LLVM
     per-pass verification. Shadow: T3.1.
     *Amended by ruling R70 (decision-log VC1):* Production also verifies, at
     Specialized, exactly the functions that are Selectable at SemanticGeneric and
     that specialization resolves Suspending (the phase where their suspension facts
     complete); the narrowed Instantiated verifier of R52 is deleted. Removing the
     Specialized class is TEMPLATE-SUSPENSION-FACTS-001.
  3. The policy is part of every memo and store key; Paranoid bypasses process
     and persistent reuse. *Overridden by plan §10.4 and ruling R6:* Paranoid
     bypasses only MIR reuse facts and certificates; its library, link and store
     products are memoized and stored under Paranoid-keyed entries (one key
     schema).
  4. Work charged by verifications that only Paranoid runs goes to a separate
     counter `verify-work` capped at `MaxMirWork`; numeric policy measures
     Production.
  5. Tests default to Paranoid (TestHelpers); the inner-loop corpus and
     `test -Affected` run Production; `validate` sets `BUK_VERIFY=shadow-assert`
     for the whole tests step (CORPUS1); MIR verifier and hostile tests force
     Paranoid by trait.
  6. Delete: phase-keyed reuse facts beyond SemanticGeneric, the later-phase
     borrow certificates and their counters, the physical CodegenReady
     proof branch, and the tests that pinned those counters
     (`QueryTests.fs` ~85-110 and ~181-191, `BorrowRelationTests.fs` ~556-610,
     `CompilerCliTests.fs` ~1515-1565 as listed by R2).
  7. Add forged-input entries for Specialized and Primitive
     (`tryAdmitSpecializedUnchecked`, `tryAdmitPrimitiveUnchecked`) so hostile
     tests cover every phase's verifier.
- **WHY.** Later verifications are ≈11.5% of mirWork and a large share of MIR
  time (they re-run borrow and flow verification per function four more times);
  re-derivation is 6.2%.
  PERF-REDUNDANT-001 confirmed this is the measured lever for the MIR chain:
  its exact borrow and relation memos (T1.8) left mirWork and outputs unchanged
  but moved the 50k edit MIR chain (`sf-mir-codegen-ready` inclusive) by only
  −1% (40.9 to 40.5 s, A/B N=5, shared machine; ruling R26). In the baseline
  50k edit trace, `MirFlowVerification.verifyFunction` is 26.7% of inclusive
  samples, of which `MirBorrow.deriveBoundaryLoans` 14.2% (`BorrowRecovery`
  6.3%, `BorrowSolve.solveAccesses` 3.2%, `BorrowIssue.collectLoans` 2.7%),
  `checkTerminator` 5.2% and the `verifyFunction` continuation 2.9%;
  `MirFacts.createGraph` 5.7%; `MirSummaryScheduler.inferContract` /
  `MirRelationInference.inferRetentions` 6.8%. Verify once removes four of the
  five flow and borrow verifications per compile (BORROW matrix, carried
  finding row).
- **INVARIANTS.** Every program accepted or rejected in Paranoid is accepted or
  rejected identically, with the same diagnostics, in Production (T3.6 proves it);
  outputs identical; capacity outcomes identical.
- **TESTS.** Mode parity (T3.6); forged-input tests for all five phases; a
  capacity-limit program yields the same capacity diagnostic in both modes.
- **ACCEPTANCE.** 50k private edit (host) ≤30 s with T3.6; mirWork ≤6.0M before
  M4.
- **KILL.** Any mode-parity difference: Production keeps the verifier that
  differs, and the case is reported.
- **DEPENDS / TIER / SURFACES.** VC1, VC1-R, CORPUS1, T3.2–T3.4 / C / verification policy.

### T3.6 Mode parity proof

- **WHAT.** Run the corpus, the borrow-matrix sample, bsum, Rift, Weave, the 50k
  program and every Std package in Production and in Paranoid; compare outcomes,
  diagnostics (IDs, positions, order), `.bki` bytes and objects. Pin the
  comparison as a test over 50 representative corpus cases (`run/`, `fail/`,
  async, defer, generics) and the dogfood programs.
- **ACCEPTANCE.** Zero differences.
- **KILL.** As T3.5.
- **DEPENDS / TIER / SURFACES.** T3.5 / C / evidence.

### T3.11 Structural shape verification precedes every fact producer (R16)

- **WHERE.** `src/Buk.Mir/MirFlowVerification.fs` `verifyFunction` (borrow and
  provenance fact producers such as `MirBorrow.deriveBoundaryLoans` run before
  `verifyValue`, whose MIR021 arity check would reject a malformed value);
  `Provenance.collect`; the unchecked `List.zip` sites that PERF-REDUNDANT-001
  BORROW listed at `4b80ef07` (re-anchor by function): `BorrowAccesses` (1),
  `BorrowArguments` (1), `BorrowCalls` (2), `BorrowExports` (1), `BorrowIssue`
  (2, incl. `heldTokenComponents`), `BorrowRecovery` (4), `MirBorrow` (3),
  `Provenance.collect` (1), `MirFlowVerification` (1).
- **WHAT.** Run the structural shape verification of a function (MIR021
  sum-case payload arity and the other shape rules) before any flow, borrow,
  relation or provenance fact producer reads it, in every mode of T3.5; fact
  producers may then assume well-shaped input. The ordering is part of the
  verification policy owner, not a per-producer guard.
- **WHY.** A forged SemanticGeneric MIR whose sum-case payload arity does not
  match its case (`union Choice { Some(i32), None }`, a stored `Choice.Some(41)`
  rewritten to payload `[x; x]`) throws `ArgumentException` ("The lists had
  different lengths") out of admission instead of a structured MIR021 rejection:
  at the base from `Provenance.collect`; after PERF-REDUNDANT-001 T1.8(c)
  without a raw reconstruction from `BorrowIssue.heldTokenComponents` via
  `deriveBoundaryLoans`, with one still from `Provenance.collect` (BORROW matrix
  row T1.8c-hostile). Fail-closed today (no program is accepted), but verifiers
  reject hostile input structurally and never throw (ruling R16).
- **INVARIANTS.** Every program's acceptance and outputs unchanged; diagnostic
  precedence changes only for MIR that is both malformed and otherwise
  rejected, which no source program produces (record the precedence rule).
- **TESTS.** Hostile forged-arity MIR with and without a `FromRaw`
  reconstruction yields a structured MIR021 rejection in Production and
  Paranoid; the corpus and the MIR verifier and hostile suites unchanged.
- **ACCEPTANCE.** No hostile MIR input reaches a fact producer unverified; no
  exception escapes admission for the forged-arity cases.
- **KILL.** None (a REPAIR of verifier ordering); a precedence change visible on
  a source program stops and is reported.
- **DEPENDS / TIER / SURFACES.** T3.5 / C / verification policy, hostile input.

### T3.7 Dense per-function state in flow, cleanup and relation analyses

- **WHERE.** `src/Buk.Mir/MirFlowVerification.fs` (block → three persistent sets,
  facts keyed by whole MIR values ~19-25; FIFO without "already queued" ~364-391;
  a second full pass ~3561-3570); `MirCleanupVerification.fs` (structural
  comparison of whole cleanup stacks at joins ~196); `Relations.fs` live sets.
- **WHAT.** Inside one function's analysis lifetime: blocks indexed by dense
  position (array), locals as bitsets, facts interned to integers per function,
  cleanup stacks interned (hash-consed) so joins compare integers, a worklist
  with an in-queue bitset. Publish results as today's immutable values.
  Preserve the order-sensitive choices recorded by R7 (first problem by queue
  and block order, MIR055 edge choice, `Relations` error sort): keep the same
  visiting order, or compute the canonical choice explicitly when the order
  changes. Respect FactProducerGate ceilings (small top-level helpers).
- **WHY.** Flow verification is the largest managed owner at 50k (26.7% of
  sampled time; 30.9 GB of allocation in the 5 October trace); allocation is the
  cause of 14 s of GC pauses.
- **INVARIANTS.** Identical verification results, first problems, witnesses,
  work counters and diagnostics.
- **TESTS.** Old-versus-new verifier comparison over every corpus function's MIR
  (local experiment, then 100 pinned functions); MirVerifierTests.
- **ACCEPTANCE.** 50k allocation ≤20 GB; 50k private edit (host) ≤25 s.
- **KILL.** A first-problem difference that cannot be resolved by an explicit
  canonical choice: keep the old structure for that analysis.
- **DEPENDS / TIER / SURFACES.** T3.5 / C / MIR analyses.

### T3.8 Relation inference without repeated point reads

- **WHERE.** `src/Buk.Mir/MirRelationInference.fs` ~1985-2075 (recovery-backed
  point reads, unmemoized; `reading` is only a cycle guard); fact families
  iterated per store up to `passLimit` (~1637, ~2459, ~2505).
- **WHAT.** Memoize point reads that completed without hitting the cycle guard,
  per inference run, replaying their work charges; keep the pass-counted loops
  exactly (their pass count decides `inferenceDiverged`).
- **WHY.** Contract inference passes are 12.3% of mirWork; relation inference
  outweighs lowering in the 50k trace; the likely owner of ERA1's 1.8M
  interaction.
- **INVARIANTS.** Identical contracts, divergence outcomes and work charges.
- **TESTS.** `SummaryProductionTests`; relation suites; `.bki` parity of Std.
- **ACCEPTANCE.** mirWork ≤5.5M with T3.5.
- **KILL.** Any contract difference.
- **DEPENDS / TIER / SURFACES.** T3.5 / C / summaries.

### T3.9 HIR call contracts: check published claims instead of re-solving

- **WHERE.** `src/Buk.Semantics/Hir/HirCallContracts.fs` `analyzeCalls` (~1524)
  re-solves infallible, exit-safe, non-blocking and effect-safe summaries that
  mirror `FunctionSummaries` (~235-828); `effectiveBody` substitutes application
  bodies without memoization, including to test whether a call target exists
  (~1678); the two Panic-edge classifications (`FunctionSummaries.bodyExitSafe`
  and `HirCallContracts.bodyExitSafeWithFacts`) are VERIFY-CONSOLIDATE-001 item 4.
- **WHAT.** The binder's published claims are checked in one pass per body: each
  claim must cover the body's own facts plus its callees' claims (a claim that
  passes can only over-approximate, so acceptance is sound). Effects are already
  checked this way (~998-1183, ~2467); extend the same scheme to the other three
  summaries and to the Panic-edge classification, with one classification
  shared by binder facts and HIR046. Paranoid mode re-solves and compares. Add
  the forged-HIR test for a MustDrop Take parameter across a Panic edge that
  VERIFY-CONSOLIDATE-001 item 4 asks for. Delete the re-solving routes.
- **WHY.** Re-solving is an estimated 10–20% of HIR verification. Sprint 1's
  prologue hoist (PERF-REDUNDANT-001 T1.9) did not reduce its time: at 50k,
  `sf-hir-verify` stayed at about 1.7 s (A/B medians 1,670 and 1,694 ms) and its
  allocation fell only 16.5% (1,615 to 1,349 MB). In that 1,349 MB,
  `analyzeCalls` holds 362 MB: `checkExecution` 246 MB and
  `invalidInterfaceMetadata` -> `prerequisitesSatisfied` -> `Specialization.prove`
  / `TypeNormalization` 147 MB (allocation-tick attribution in the
  [FRONT matrix](../assessments/perf-redundant-001/members/front.md), rows 9.5,
  9.6, 9.F).
- **INVARIANTS.** Same acceptance, diagnostics (HIR046 included) and outputs;
  hostile HIR still rejected in both modes.
- **TESTS.** HIR verifier and hostile suites in both modes; the new forged-HIR
  test.
- **ACCEPTANCE.** `sf-hir-verify` at 50k falls ≥10% against Sprint 2.
- **KILL.** A claim that cannot be checked without re-solving stays re-solved in
  Production; report it.
- **DEPENDS / TIER / SURFACES.** T3.5 / C / HIR verification.

### T3.10 HIR verification allocation (priced; carried from PERF-REDUNDANT-001 T1.9)

- **WHERE.** `sf-hir-verify` at 50k after Sprint 1: 1,349 MB allocated
  (allocation-tick attribution under `HirVerification.`, FRONT matrix row 9.F):
  `HirCallContracts.analyzeCalls` 362 MB (T3.9's target; `checkExecution` 246,
  `prerequisitesSatisfied` -> `Specialization.prove`/`TypeNormalization` 147);
  `HirOwnershipVerification` statement walks 206 MB; conformance matching
  (`HirTypes.matchConformance`, `selectExactConformanceIn`) 132 MB; the
  expression verifier 145 MB inclusive; the ownership verifier's per-expression
  prologue about 50 MB (not hoisted by T1.9, ruling R24).
- **WHAT.** Price first, after T3.9 lands: re-attribute `sf-hir-verify`
  allocation at 50k, then remove the largest remaining owners' repeated
  allocation at their mechanism (memoized conformance selection per body and
  type key; ownership statement state without per-statement copies; the
  ownership per-expression prologue built once per body like T1.9's
  `HirExpressionBodyFacts`). Each cut names the bytes it removes.
- **WHY.** Sprint 3's gate is 50k allocation ≤20 GB; T1.9 showed that hoisting
  the expression verifier's prologue removed only 16.5% of HIR verification
  allocation (1,615 to 1,349 MB) and no time, so the remaining owners need their
  own measured cuts rather than an estimate.
- **INVARIANTS.** Identical HIR verification results, first problems and
  diagnostics (IDs, positions, order); hostile HIR still rejected.
- **TESTS.** `HirVerifierTests`, HIR and hostile suites, the corpus; A/B
  allocation at 50k (N ≥ 5, deterministic allocation within 1 MB).
- **ACCEPTANCE.** `sf-hir-verify` allocation at 50k falls ≥40% against Sprint
  1's 1,349 MB, measured with T3.9 landed; contributes to gate 4.
- **KILL.** A cut that changes a first problem or a diagnostic: keep the old
  structure for that owner and report it.
- **DEPENDS / TIER / SURFACES.** T3.9 / C / HIR verification.

### T3.12 Chained-statement pathology (priced; carried from PERF-REDUNDANT-001, ruling R33)

- **WHERE.** `MirBorrow.deriveBoundaryLoans` inside the flow verification after
  instantiation: `BorrowRecovery.valueCompletions` (per-point closure over F#
  `Map` lookups and generic comparison), `BorrowForwarding.propagateCarriers` /
  `invokedCaptureStores` (via `BorrowIssue.collectLoans` /
  `issueCallbackStoredViews`), `BorrowAffine.affineScope` (`settle`, `stale`,
  `reachableAfter`).
- **WHAT.** Dense per-function state and indexed lookups for these borrow
  analyses (as T3.7 does for flow and cleanup): points and locals by dense
  index, value completions computed once per point with array-indexed reads,
  carrier propagation over a worklist with an in-queue bitset, affine
  reachability by precomputed per-block order. Identical facts and work charges.
- **WHY.** One function of N chained `let` statements (`let v{i}: i32 = v{i-1} + 1;`)
  still grows superlinearly after Sprint 1. Sprint 1 removed the stack overflows
  (FRONT, BORROW) and the flow-verification quadratics (MIRA), measured on the
  integrated Sprint 1 tree with the default CLI (shared machine, informative):
  chained 4,000 statements 14.5 s and 8,000 statements 46.3 s (independent
  4,000: 3.0 s), with `sf-mir-instantiate` 10.5 s and 38.8 s (exponent about
  1.9). A sampled trace of the chained 8,000 build (one round before MIRB's
  merge, 33,113 busy samples) puts 85.3% in the post-instantiation flow
  verification and 80.8% in `deriveBoundaryLoans`: `valueCompletions` 66.6%,
  carrier forwarding 23.1%, `affineScope` 11.7% (inclusive, overlapping)
  ([integration record](../assessments/perf-redundant-001/integration-record.md)).
  Two more shapes miss the gate: an independent function of 8,000 statements
  (7.5 s at FRONT's member head; 3.0 s at 4,000 on the integrated tree; mostly
  MIRA's instantiate and `inferContract`), and a chained generic function with a
  `use` owner, defers and panic-edged interface calls, where instantiate,
  primitive and specialize each grow about 5x per doubling (600 statements:
  6.8/2.4/2.2 s; 1,200: 34.5/12.6/11.7 s; final review ADV-1 F1).
- **INVARIANTS.** Identical borrow facts, verification results, first problems,
  diagnostics and work counters; outputs identical.
- **TESTS.** The borrow suites, the borrow-matrix sample, BORROW's 100,000-local
  affine regressions; old-versus-new comparison of `deriveBoundaryLoans` over
  every corpus function (local experiment).
- **ACCEPTANCE.** With MEAS's pathology workload (`scale -Workloads pathology
  -PathologyGrowth`: counts 1,000 to 8,000 with growth exponents): chained 8,000 statements ≤3 s, independent 8,000 statements ≤3 s, and a
  growth exponent ≤1.2 for every phase in both shapes and in the chained
  generic shape with `use`, defers and panicking interface calls (add that
  shape to the pathology workload); Sprint 1's numbers above
  are the starting point.
- **KILL.** Any fact or diagnostic difference: keep the old structure for that
  analysis and report it.
- **DEPENDS / TIER / SURFACES.** T3.7 / C / borrow analyses.

### T3.13 Incremental wire closure (priced; carried from PERF-PRODUCTS-001, ruling R41)

- **WHERE.** `SourceFreeDependencies.selectSourceFree` inside the wire closure
  (`compileSourceFreeClosureCore`): `invalidConformance` re-verifies every
  selected conformance in every closure round
  (`Projection.verifyConformanceSemanticsIndexed`), and the identity/canonical
  admission tail runs over the whole selection each round.
- **WHAT.** An incremental closure: each round verifies only the conformances
  it newly selected and runs identity admission over the round's delta, with
  the previous rounds' verified set carried as an immutable value.
- **WHY.** IMPORTS' T2.1b pricing over the corpus (2,492 test-s at
  `9a180efa`) attributes 377 s to 4,744 wire closures (3.2 rounds each):
  conformance re-verification 169.8 s and the identity tail about 133 s, about
  303 test-s together. The exact index cuts of T2.1b reach only about 40–50 s
  and were not implemented (R41;
  [IMPORTS matrix](../assessments/perf-products-001/members/imports.md)).
- **INVARIANTS.** The same selected declarations, conformances and capsules in
  the same order; identical rejections, first problems and diagnostics; every
  imported conformance still verified once per closure before use.
- **TESTS.** `ImportFactsTests`, `ImportAdmissionTests`, the projection and
  hostile suites, the parity goldens, the corpus; a per-round comparison of the
  incremental and the full selection over every corpus closure (local
  experiment).
- **ACCEPTANCE.** Corpus wire-closure time falls by at least 200 test-s against
  the T2.1b attribution, measured by `trx-summary` at the parent and the task
  commit.
- **KILL.** Any selection, rejection or diagnostic difference: keep full
  verification for that round kind and report it.
- **DEPENDS / TIER / SURFACES.** T3.5 (verification policy) / C / projection
  admission.

### T3.14 Kernel private edit remainder (carried from PERF-PRODUCTS-001 T2.3)

- **WHERE.** A private `Std.Kernel` edit under bsum after early cutoff (ECUT1):
  only Kernel recompiles and the dependents hit, but Kernel's own pipeline
  remains: the `dependencies` group was 3.61 s of 5.72 s (KEYS 3.A1, shared
  machine, indicative), mostly its MIR phases and verification.
- **WHAT.** No separate mechanism: this sprint's verification and dense
  analysis tasks (T3.5, T3.7, T3.11) apply to Kernel's own compile. Measure the
  row after M3 and M4 and attribute what remains; body-level reuse of Kernel's
  unchanged functions is PERF-IDENTITY-001's.
- **ACCEPTANCE.** CLI Kernel private edit → bsum ≤4.0 s (PERF-PRODUCTS-001
  gate 2) and host ≤3.0 s (gate 1), measured at the quiet post-landing gate; a
  remainder is recorded with its owner.
- **DEPENDS / TIER / SURFACES.** T3.5, T3.7 / B / measurement.

### T3.15 Linux verification of PERF-PRODUCTS-001's paths (carried, ruling R52)

- **WHERE.** PERF-PRODUCTS-001's Linux code paths that the sprint did not run
  (the owner skipped its Linux lane, R52): the client's uid pipe name and
  `setsid` host start, the host's Unix-domain pipe and `CurrentUserOnly`
  checks, the Linux cache-key policy in the cached store identity (R51), the
  `fstat` toolchain lease, the per-output lock on Linux, and `bukc prepare`
  and `grants` in the container.
- **WHAT.** Run `linux-test -Slice native` and the client, host, store and
  link-receipt classes (`Slice=client`, `Category=CompileHost`,
  `Category=RequestInputs`, `Category=LinkReceipt`, `Category=StoreIndex`,
  `Category=LibraryCache`, `Category=PreparedStd`) in the pinned container on
  this sprint's first candidate. Every failure that is not in the base set gets
  a fix at its owner or a bug slice.
- **ACCEPTANCE.** The Linux lane's failures equal the base set, with the
  classes above passing or recorded per test.
- **DEPENDS / TIER / SURFACES.** none / B / Linux evidence.

### T3.16 Host measurement route and the SGC1 re-check (entry; carried from PERF-PRODUCTS-001's gate)

- **WHERE.** `tools/compile-scale.ps1` `-ViaHost` (the scenario sequence per
  round, the `dependency-warm` and cache-split oracles, the edit recipes);
  `src/Buk.Client` (`DOTNET_gcServer` for the one-shot child).
- **WHAT.** (a) Under `-ViaHost`, every timed edit scenario applies an edit the
  host has not seen (per-round distinct private and public edits, and a distinct
  Kernel edit for `std`), and the oracles accept the host's memory hits where a
  scenario's premise is a warm process (`dependency-warm`, `prepared`, repeated
  cold); a self-test pins it. Then run plan §6 M3 for bsum, std and the 50k
  program and record rows 1a–1d of the PERF-PRODUCTS-001 gate. (b) SGC1: an
  interleaved A/B (N ≥ 5) of direct `bukc-host` bsum scenarios with and without
  `DOTNET_gcServer=1`; if any scenario regresses by more than 2% or peak reaches
  1.5×, the client stops setting `DOTNET_gcServer` for the one-shot child and
  the forwarded request (the host start keeps it), and the SGC1 row records the
  outcome. The non-interleaved post-landing re-check already fired the rule, so
  the revert is the default; only an interleaved A/B within the rule re-adopts.
  PERF-PRODUCTS-001's gate was measured under GT2 except rows 1a–1d, which this
  task completes; the sprint's non-timing work may start before it (plan §5.1
  entry, PERF-PRODUCTS-001 coordinator ruling R57).
- **WHY.** The post-landing gate found that `-ViaHost` measures memory hits as
  edits (50k edit 0.60 s) and fails its own oracles on bsum; the non-interleaved
  SGC1 re-check showed unchanged +2.4% and missing-output +4.3%.
- **ACCEPTANCE.** A `-ViaHost` self-test pins per-round distinct edits and the
  host-aware oracles; M3 runs for bsum, std and 50k with every edit row a real
  edit; rows 1a–1d of the PERF-PRODUCTS-001 gate are recorded with met or missed
  verdicts, and misses go through plan §5.9; the SGC1 outcome is recorded by the
  rule.
- **DEPENDS / TIER / SURFACES.** none / A (measurement tool) and B (client) /
  harness.

## Acceptance (sprint gate)

1. Shadow list empty; mode parity zero differences.
2. Host: 50k private edit ≤25 s; bsum private edit ≤0.8 s.
3. mirWork ≤5.5M (current metric; Production mode).
4. 50k allocation ≤20 GB.
5. S3 ≤19 min (the whole tests step runs under Shadow-assert, CORPUS1).

## Review surfaces

1. Soundness of the fact producers (defer, reclaim, await, coverage) with an
   adversarial reviewer writing new probes.
2. Verification policy, modes, keys and capacity accounting.
3. Dense analyses: first-problem and witness equivalence.

## Greenfield

Deleted: later-phase certificates and counters, the relocation, the
`BUK_LLVM_VERIFY_EACH` readers, the derivations inside `expandDefers` and
`addReclaims` that the plans now own. VERIFY-CONSOLIDATE-001 and
COMPILE-SCALE-003 item 3 are closed by this sprint.

## Exit and stop conditions

M1 and M2 may land without M3 if M3's parity cannot be shown; Production then
keeps all five verifications and the sprint reports the remaining shadow cases.
