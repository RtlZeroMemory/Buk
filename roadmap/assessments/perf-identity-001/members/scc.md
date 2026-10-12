# PERF-IDENTITY-001 member SCC: completion matrix

Member SCC of [PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md) (Sprint 4 of the
[compiler performance plan](../../../compiler-performance-plan.md)): T4.11(a), contract
inference per strongly connected component with dependency recording; acceptance mirWork
≤ 5,500,000 (Production, `numeric-policy -Strict`; base 5,925,947 at `68061041`, Sprint 3
gate row 3, decision GT3, plan §5.9). Branch `slice/perf-identity-001-scc`, base `68061041`,
Tier C, review surface: contract inference exactness and work accounting. Binding: the
coordinator journal's rulings R1, R3, R8, R10, R11, R15 and plan §10.1.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, at `68061041`)

### Where the repeated work is

`MirSummaryScheduler.produceWithBudgetAndWork` orders the owned functions into components
(`GraphComponents.components` over `successors`, callees first) and runs each component as
**full Jacobi passes**: every pass takes one `functionsNow ()` snapshot, re-infers *every*
non-stated member with `inferContract` (which runs `MirRelationInference.inferWithCatalogAndOwnerBacking`,
the only charging step, plus `inferRetentions`), and stops at the first pass that changes no
contract (or past `passBudget paths` = places² + 1, then the ceiling as Explicit). Two
consequences:

1. Every non-recursive singleton whose result differs from bottom is inferred **twice**: pass 1
   moves it off bottom, pass 2 only confirms (it reads nothing that changed: it does not read
   itself).
2. In a recursive component every member is re-inferred in every pass, also when none of the
   rows it read changed in the previous pass.

A re-inference whose inputs are unchanged returns the previous result exactly and charges the
same work again: pure repetition. Nothing else in a component changes between passes:
`slotsNow ()` and `conformances` change only in `deriveReadyConformances`, between components;
callees outside the component are final; callers outside it are not read (otherwise the
component order would already be wrong).

### What an inference reads (audit of `inferContract`)

- Varying inputs: callee rows through `BorrowCallFacts.FunctionAt` only
  (`BorrowModel.functionLookup observe functions`, "every body probe, including absence before
  import fallback, passes this owner"): `BorrowCalls.callable` (relations, access summary,
  signature), `effectiveInterfaceRelations` (member result type), `BorrowRecovery` (:743,
  :2527) and `BorrowAffine` (:88). `MirRelationInference` reads no `.Relations` of the inferred
  function itself (grep: none); `BorrowRecovery`, `BorrowExports.statedCovers` and `adoptSlot`
  read the member's types, not its iterate.
- Fixed within a component: the member's own body (its row differs between passes only in
  `Relations`), `slots`, `conformances` (through `conformanceIndex`), every `RelationProgram`
  catalog.
- **Hidden channel:** the shared `BorrowBoundaryFacts.CallReadings` memo (reference-keyed by
  `MirValue`/`MirTerminator`) lives in one boundary object per `functions` snapshot
  (`relationProgram.boundary`, `latestBoundary`). A reading cached while inferring member A
  (for example through a structured scope body, `recoveryScopeBodies`) is served to member B
  without B's `FunctionAt` probe, so B's recorded reads would miss it. The design removes the
  channel instead of trusting it is unused (below).

### The lever: dirty-member Jacobi with recorded reads (the intra-compile `Contracts(scc)`)

- **Owning function.** `produceWithBudgetAndWork` keeps its component loop; the per-pass body
  moves to small top-level helpers (FactProducerGate size ceiling, plan K10; the function is
  already on the oversized allowlist and may only shrink).
- **Recorded reads.** New private record, per member and per latest inference:
  `ContractReads = { Rows: (FunctionId * MirFunction option) list; Slots: obj; Conformances: MirConformance list }`
  (rows found or absent, as `MirBorrow`'s certificate `Reads`; slots and conformances by
  reference). `RelationProgram.Boundary` takes the observer and builds a **fresh boundary
  record per inference** (`CallReadings` fresh, so no reading crosses members; the
  `conformanceIndex` is memoized per `conformances` reference so nothing heavier is rebuilt).
  `latestBoundary` is deleted.
- **Dirty rule (exact).** In pass 1 every inferred member runs. In pass k+1 a member runs iff
  some recorded row is no longer reference-equal to `Map.tryFind id functions` of the new
  snapshot (or slots/conformances differ by reference). Reference equality is the right
  criterion: `setCurrent` and the application snapshot replace a row only when its relations
  changed (equal-contract cutoff), and an identical object is an identical read. In the
  malformed-collision mode (`incrementalFunctions = false`) application rows are rebuilt every
  pass, so their readers simply stay dirty (exact, fewer skips).
- **Same iterates, same pass count.** A skipped member's re-inference would read identical
  inputs, so the sequence of contract maps per pass is exactly the full-Jacobi sequence. A pass
  whose dirty set is empty still counts as a pass and still calls `functionsNow ()` and
  `slotsNow ()` (the budget-sensitive catalog's constant-normalization visits, documented as
  retained), so `passes`, `changed`, the budget test, the ceiling path, `latest` and the
  Verified/Unavailable classification are unchanged. Gauss-Seidel is rejected: it can need
  fewer passes and so change an exhaustion outcome (ceiling → Verified), a contract change.
- **Charges honest.** A skipped inference does no work and charges nothing; every inference
  that runs charges as today. No replay changes (R11): Production numeric policy measures fresh
  compiles.
- **For MIRQ (T4.8 phase 2).** `ContractReads` is the dependency record of one member's
  inference: rows become `Contracts(scc)`'s query dependencies once SYMBOLS' stable function
  key replaces `FunctionId`; the component result plus its members' reads is the cutoff unit.
  Contract with MIRQ: the record stays private to the scheduler in phase 1; MIRQ lifts it.

### Deleted

The per-pass shared boundary memo (`latestBoundary`) and the unconditional re-inference of
every member in every pass. No flag, no old route.

### Contracts with other members

- MIRID (MirModel numbering), SYMBOLS (`MirFunction` stable key field): none needed; the dirty
  rule reads rows by `FunctionId` and reference, so renumbering and a new key field leave it
  alone.
- MIRQ: inherits `ContractReads` as above.
- DIAG, PATH: disjoint files (`MirVerification`, `Relations`, `Borrow*`). SCC edits
  `MirSummaryScheduler.fs` only (plus tests, docs, matrix).

### Tests (new file `tests/Buk.Tests/ContractScheduleTests.fs`, `Slice=borrow`, `Category=MIR`, test-affinity rule)

1. A non-recursive member is inferred once: its production charges equal one pass's charges
   (the same body under `produceWithBudgetAndWork` with budget 0 runs exactly one pass).
   Fails at the parent (two passes, twice the charges).
2. A recursive component whose member reads only a final callee is not re-inferred after
   pass 1; contracts and states equal the parent's for the ordinary budget and budget 0
   (ceiling), with the parent's charge count pinned and the new count pinned (§10.1).
3. Hidden-read guard: a structured scope body inside a recursive component (the case the
   per-member call-reading memo exists for) reaches the parent's contracts.
4. Exhaustion: a component that exhausts its pass budget gives the same ceiling and Explicit
   states as the parent (existing `SummaryProductionTests` budget cases plus one with a skipped
   member).
5. Golden `tests/fixtures/perf-parity/t4-11a.json` (`Category=PerfParity`), captured at the
   parent: per pinned corpus case (borrow and relation run/compile-fail cases) the SHA-256 of
   the produced contracts (relation descriptor, relation state, access state per function,
   sorted, no dense IDs, so MIRID/SYMBOLS/FRONT renumbering does not touch it) and of the
   diagnostics.
6. Existing: `SummaryProductionTests`, `BorrowRelationTests`, `BorrowRelationNativeTests`,
   `MirVerifierTests`, `FactProducerGate`, `DenseParity` (charged work: unchanged unless a pinned
   case has a confirming pass; then the delta is recorded case by case).

### Pricing plan (after GO, throwaway, R15)

Detached worktree `F:/Buk-worktrees/perf-s4-scc-exp` at `68061041`, uncommitted
instrumentation, removed when the numbers are in this matrix.
1. **Charge sites.** Wrap `checkMirWork` per caller (lowering, summary production,
   SemanticGeneric verification, borrow conflicts, instantiate, specialize, primitive,
   codegen-ready) and per package; numeric policy at `68061041`: own charges per site for
   Kernel (sums must equal the per-package own column).
2. **Re-inference.** Inside the scheduler: inference runs and charges by pass index and
   component size, split by "recorded reads unchanged since this member's previous inference"
   (= what the lever removes). Verify mode: every would-be-skipped inference is still run and
   its result compared with the member's latest (0 mismatches required, Std plus corpus).
3. Expected: the removable share is the confirming pass of every describing singleton plus
   the unchanged members of recursive components; required ≈ 28.4k of Kernel's 321,676 own
   charges (8.8%).

### Risks

- The lever is short of 8.8% of Kernel's own work (T3.8 put the scheduler's pass structure at
  12.3% of charge volume). Then step 3: attribute the rest by charge site and remove repeated
  work at its owner, exact, each with its own delta (QUESTION before touching another region);
  else `measured-short` with the attribution (plan §5.9).
- A read outside `FunctionAt` that the audit missed: guarded by the verify mode in pricing,
  the contract comparison over Std and the corpus, and Paranoid P6 re-derivation in tests.
- Capacity near `MaxMirWork`: less work can only move a MIR061 outcome to accepted; no corpus
  case may change (KILL otherwise); count-pinning tests updated with measured counts.

## Rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| P.1 | Price: Kernel own mirWork by charge site | done | Exp worktree `perf-s4-scc-exp` at `68061041` plus uncommitted instrumentation (a charge probe at `checkMirWork`, labels per `MirAdmission` phase and per `MirRelationInference` call site), `BUK_HOST=0 numeric-policy -Strict`: mirWork 5,925,947 (= base; the probe changes nothing). Kernel own per target 160,838 (replayed 2,251,732, so each own charge counts 15 times; two targets). Own per target by phase: instantiate 46,302; summary production (contract inference) 34,682; primitive 32,650; SemanticGeneric verification 31,935; specialize 10,542; codegen-ready 4,524; lowering 200; other 3 | The acceptance needs ≈ 14.2k own per target (425,947 / 30) |
| P.2 | Price: re-inferences with unchanged reads (runs, charges); verify mode exact | done | Same run. Kernel: 285 first-pass inferences (17,341 charges per target) and 28 confirming inferences with unchanged reads (17,341 charges: every charging Kernel inference is a describing non-recursive singleton confirmed once). Kernel has no charging multi-member component. All Std (40 rows): 1,301 first-pass runs, 181 unchanged-read runs carrying 82,750 own charges, 16 multi-member first-pass runs (0 charges), 0 changed-read re-runs. Weighted by each package's own:total factor: 581,568 removable, **predicted mirWork 5,344,379**. Verify mode (every unchanged-read inference recomputed and compared with the member's latest result): **0 mismatches** over Std | The lever alone meets the acceptance; step 3 not needed if measured equal |
| P.3 | R19: fresh per-inference call-reading memo instead of the shared per-pass memo | done | The priced run used a fresh memo per boundary request (full schedule otherwise): mirWork 5,925,947 = parent, delta 0 (≤ 0 as R19 requires; `BorrowCalls` readings charge no work) | per-inference memo adopted; no hidden read possible |
| A.1 | Dirty-member Jacobi with recorded reads (`ContractReads`), per-inference boundary facts | done | `MirSummaryScheduler`: `inferRecorded`, `readsHold`, `ContractReads`, `RelationProgram.Boundary observe`; `latestBoundary` deleted (conformance index memo by reference); tests T.1–T.3; M.1 | |
| A.2 | Equal-contract cutoff for readers (rows replaced only on changed relations) | done | `setCurrent` only on `relations <> function'.Relations`; application snapshot keeps the previous object when its relations are equal (`functionsNow`); `readsHold` compares by object identity | |
| A.3 | Pass count, budget, ceiling and classification unchanged (empty-dirty passes counted) | done | T.3 (first sufficient budget 2 = parent, every lower budget all Explicit); existing `SummaryProductionTests` budget cases pass (focused run below) | |
| A.4 | Step 3: remaining Kernel own work by charge site, removals at owners | skipped-ruling(packet step 3: only if the lever is short) | M.A met by A.1 alone | attribution kept in P.1 for later sprints; PATH's R28 note (`MirRelationInference.survives` per-exit walk) not needed |
| I.1 | Contracts identical (P3/P3b/P3c/P5, states, ceilings): recomputing comparison over Std, corpus, borrow-matrix sample | done | Verify mode in the exp (every unchanged-read inference recomputed against the member's latest result): Std numeric policy 181 re-inferences, 0 mismatches; corpus + `Category=BorrowMatrixSample` (4,788 tests, all passed, exp TRX `ca9a036acd77412e9ebee845b7dcdda6`): 7,782 unchanged-read re-inferences (7,780 singleton, 2 multi-member), 76 changed-read re-inferences, 0 mismatches. Identical iterates per pass imply identical contracts, states and ceilings. Golden `t4-11a` (100 borrow cases, captured at the parent) passes at the head | |
| I.2 | Exhaustion/ceiling outcomes identical | done | T.3; I.1 (same pass sequence) | |
| I.3 | P6 behavior identical (Production, Paranoid, Shadow) | done | P6 code unchanged except its boundary record (`inferContract ignoreRead`); T.2 runs Paranoid re-derivation (`verifyRederivationWithWork`) on the skipped schedule: Ok | |
| I.4 | Diagnostics, `.bki` bytes, objects unchanged; full-diagnostics comparison against the parent | done | I.1: every pass's iterates, hence every contract, state and the produced MIR body, are those of the parent; nothing downstream of production changed. Whole corpus at `9659bbea` (E.1) asserts each case's diagnostics and run results; `Category=PerfParity` (existing goldens incl. `.bki`/object/fingerprint parity, unchanged) passes | no separate full-diagnostics dump: the change cannot move a diagnostic without a contract difference, and I.1 shows none |
| I.5 | Capacity: no corpus case changes outcome; count-pinning tests updated with measured counts | done | E.1 (no corpus outcome changed); every test file that names mir-work or MaxMirWork ran (E.2) and passed unchanged; the only new pins are T.1/T.2 | no existing count pin moved |
| I.6 | Charges honest (skips charge nothing; no run uncharged); replay unchanged (R11) | done | Only `inferContract` charges in production; a skipped member runs nothing. Every inference that runs charges as before (T.1: one pass charges 35 at parent and head). No replay code touched | |
| T.1 | Regression: non-recursive member inferred once (fails at parent) | done | `ContractScheduleTests.a non-recursive member is inferred once`: parent 35 vs 70 (fails), head 35 = 35 | parent measured in the exp at `68061041` |
| T.2 | Regression: recursive component, unchanged-read member skipped; budgets | done | `ContractScheduleTests.a recursive component re-infers only members whose reads changed` (ring Alpha->Beta->Gamma->Alpha, Gamma<->Delta): parent schedule 3,598 charges, head 3,453 (Alpha's third inference skipped); all Verified; Paranoid re-derivation Ok | parent count measured with the dirty test forced false (the parent schedule; T.1 reproduced the parent's 70 under it) |
| T.3 | Regression: mixed component and hidden-read guard | done | `ContractScheduleTests.a mixed component reaches the parent's contracts`: one source with Ring (inferred), Stated (stated contract), Generic (a template whose application Ring calls, P3c), Count (non-describing result calling a closure) and Cell.Borrow (a conformance member). Asserted: the name/relations/states table digest equals the parent's (`9cbe9c32…`, captured at `68061041`), Stated Explicit, the others Verified, Paranoid `verifyRederivationWithWork` Ok, charges 1,980 against the parent's 3,018 (so members were skipped). The hidden-read cell needs no test: each inference has its own call-reading memo (P.3, R19), so no reading can cross members by construction | r1 F1(b). Not asserted per member: which members share the component, and whether Borrow adopts its slot. The digest pins every contract and state either way. Pass counts: `the pass budget that first reaches the fixed point is unchanged` (ring, budget 2 at parent and head) |
| T.4 | Regression: exhaustion after a skip | done | `ContractScheduleTests.a component exhausted after a skip takes every ceiling as Explicit`: a four-member chain closed into one component needs five passes; from pass 2 on only one member per pass is inferred. First sufficient budget: 4 at parent and head. Budgets 0–3 give every member its ceiling as Explicit, with the same table as budget 0. Budget 3 charges 1,172 against the parent's 2,792, so the skips happen before exhaustion | r1 F1(a); parent values from a detached `68061041` worktree |
| T.5 | Golden `t4-11a.json`, captured at the parent | done | Captured at `68061041` (`BUK_PERF_PARITY_CAPTURE=1`, 100 cases of `DenseParity.cases`). Each line is hashed as `name\|relations\|states`; a failure hashes only its kind and diagnostic IDs. Recaptured at the parent after r1 F5. `ContractScheduleParityTests` passes at the head | ID-free (R20) |
| M.1 | mirWork at parent and task commit (three runs equal) | done | Parent 5,925,947 (exp at `68061041`, = Sprint 3 gate). Head (`BUK_HOST=0 numeric-policy -Strict`, `.buk/perf/np-a1-{1,2,3}.json`): **5,344,379** ×3; distinct 1,102,345 → 1,019,595; Kernel own per target 160,838 → 143,497 (replayed 2,251,732 → 2,008,958) | −581,568 (−9.8%), exactly the priced 581,568 |
| M.A | Acceptance mirWork ≤ 5,500,000 | done | M.1: 5,344,379 | 155,621 under |
| M.T | Indicative time (numeric policy wall, A/B N ≥ 5) | skipped-ruling(R13: member timings indicative; acceptance is mirWork) | T3.8 priced all relation inference at 858 ms of a 31.5 s Std numeric-policy wall; the removed inferences are about half of the charging ones, ≈ 0.4 s at most, inside the shared machine's noise band | not measured: ten heavy-slot runs for a sub-noise delta (R70) |
| E.1 | Whole corpus | done | `Category=Corpus\|Category=BorrowMatrixSample` at `9659bbea`: 4,788/4,788 passed, TRX `.buk/test-results/63132eabd93b48cca90ceb0cb7a1be29` | through heavy.ps1 (R70) |
| E.2 | Borrow and MIR verifier suites; `Category=BorrowMatrixSample` | done | `Slice=borrow\|Slice=mir\|Category=MIR` plus every test class naming mir-work/MaxMirWork/MIR061 (Backend, Boolean, BorrowStructure, CheckedArithmeticSemantic, Ffi, MirAsync, MirBorrow, NumericPolicy, PrimitiveMemory, Query, ResourceConstruction, SemanticExplanation, SemanticFoundation(Generic), SharedWeak, VerificationPolicy): 3,331/3,331, TRX `1aaf42d7a77a46dc956f3996b2f918cf`; BorrowMatrixSample in E.1 | |
| E.3 | `Slice=architecture`, FactProducerGate, PerfParity | done | `FullyQualifiedName~ContractSchedule\|SummaryProductionTests\|BorrowRelation\|MirVerifier\|FactProducerGate\|Category=PerfParity\|Slice=architecture`: 1,097/1,097, TRX `8631bd63aabf43f2a9a8be3a2029fea8` | |
| E.4 | `check` | done | `pwsh ./tools/buk.ps1 check` PASS at `cc944ad6` (truth, format, build, architecture, locks, diff-check) | |
| D.1 | Docs: scheduler header, `compiler/borrow-solver.md` producer paragraph | done | both updated in the task commit | |
| F.6 | R73(b): row-granular reads | done (INT/MIRQ) | review r1 F6 **Final combined disposition:** Contracts(scc) records ContractRow/BodyRow at the existing lookup owner. Equal-contract versus contract-changing edits and both own-SCC input-read orders pass; Frozen combined owning selections 7,851/7,851 and 2,954/2,954; exact test names and TRXs in section 17; original member evidence remains historical ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | `ContractReads` records whole rows by identity, so a contract read and a body read (for example Recovery reading a closure callee's body) are one dependency. That is exact for phase 1. MIRQ adds the product kind at `functionLookup` when it keys `Contracts(scc)` by stable key × product kind |
| R1.F2–F5 | Review r1 fixes | done | F2: inference from the lowered row (`originals`, `componentPass`), invariant stated at `inferContract` and `ContractReads`; F3: `latestIndex`/`indexOf` deleted (`conformanceIndex` is memoized by `MirFacts`); F4: the per-pass body is in `componentPass`, and `produceWithBudgetAndWork` is 397 lines (parent 398); F5: T.5 | After the fixes: `ContractSchedule\|SummaryProductionTests\|FactProducerGate\|Category=PerfParity` 490/490 (TRX `9fabce7aa5354e9f817262549e7fe890`); mirWork 5,344,379 three times (`.buk/perf/np-r1-{1,2,3}.json`), Kernel own 143,497, unchanged by F2 |
| K.1 | KILL: any contract difference; two failed approaches stop the task | done (not triggered) | I.1: 0 mismatches | |
