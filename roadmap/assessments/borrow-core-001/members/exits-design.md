# EXITS design note (T2.8–T2.12c)

Base: `ef13ad251` merged with the soundness bundle tip `ffe430cce` (BP-R94). Re-anchoring in [exits.md](exits.md).
T2.12 (C33) is delivered by the soundness bundle and not redone.

- **T2.8 tripwire (C21).** One internal binding `BorrowSolve.productionResumePolicy`, read by `relationInput`
  (one-line edit beside SOLVER's T2.5 record work). `BorrowRelationTests` asserts its value and parses
  `lib/Std.Runtime/src/runtime.buk` with the compiler's own parser: `MaximumSupportedWorkers` is the literal 1 and
  `RuntimeConfig.Create` rejects `workers > MaximumSupportedWorkers` with `UnsupportedWorkerCount`. The same check
  fails on a raised bound and on a removed guard. No compiler↔Std.Runtime fact contract (rejected by the spec).
- **T2.9 C19.** The census holds no claim-loss false rejection (`claim/C19` absent; register REFUTED). Pins only:
  the two-allocation CE1 shape (old view used after its claims are released and the local is reassigned: SEM202)
  and a valid neighbour (fresh view after reassignment, native 42 under the runtime oracle). `collectSharedClaims`
  untouched. `compiler/borrow-solver.md` records per-local claim identity and why it is sound today.
- **T2.10 C20.** Witness search, then a cannot-target proof by producer enumeration. Place cleanups
  (`MirStatic/Intrinsic/CallablePlaceCleanup`) have one producer, `MirTransforms` canonical rollback origins: the
  place a retiring Take pass (argument or taken callable) of the same suspending invoke moves. That move is an
  AccessTake in the summary and a MoveAccess in the body, so any loan of the place conflicts there; effects the
  cleanup has through views the moved value carries are authorized by loans that value carries. Moving out of a
  Look parameter, or out of a Change parameter at a suspension (GC4, SEM207), is rejected first, so no cleanup can
  target a Look/Change parameter place. Pins: corpus negatives (Look field, Change field, whole Change), a Take
  positive, and an executed MIR test over every await plan of the compiled cases: every place cleanup is rooted in
  a local or a Take parameter, equals a place its invoke moves, and the summary takes that root. A witness
  instead → the spec's repair (planned cancellation points, summary accesses).
- **T2.11 field carriers.** Document the reaching-definition argument (`MirStoreLocal` kills what a reassigned
  whole local carried; `loanUses`/`carrierReaches` keep a loan live only through carriers that reach the use).
  Pins: reassigned while a copied old view lives, branch-only, loop read-before-reassign, through a MutView field,
  each with a valid twin. Path-keyed kills only if a pin fails.
- **T2.12b (BP-R105, BP-R111, BP-R132).** One rule: every call through a callable type or an interface slot
  (`BorrowCalls.readsContract`) reads the caller backing default on every result path, described or not:
  `BorrowRecovery.undescribedBacking` (the recovery) and `BorrowCalls.contractBacking` (the inference reading
  stated in the inferring body's summary). A declaration's stated contract of an allocation-backed result is
  compared at export (`BorrowExports`, SEM358). Source-free MIR027 (pre-existing): `MirContracts.invalidConformanceTarget`
  classified an imported conformance member as an unknown target; `targetShape` now reads `facts.Types.Imports`,
  the same lookup as TOTAL-VERIFY TV-3's `targetShape`, which replaces it at integration.
- **T2.12c (BP-R123).** A `MutView.Replace` result is the owner moved out of the token's referent: the allocation
  backing recovery follows it into that referent (`BorrowRecovery` Replace arm) also when it holds no view, so the
  C33 store check sees it. Verified in a temporary tree with TOTAL-MIR's TM-34 side branch `ddfaf4acd`.
- **Needs from others.** SOLVER: the `relationInput` region stays mergeable. TOTAL-MIR: `c20-take-callable-field`
  (MIR051) is theirs. No mirWork change expected; any delta reported with attribution.
- **Risks / KILL.** A C20 witness would need the repair in shared owners (QUESTION first). Any verdict flip outside
  BP-R12 item 5 → BLOCKED with the case. Two failed approaches to one invariant stop the task.
- **Evidence.** Focused `BorrowRelationTests`/`BorrowBaselineProductionTests` and the new corpus cases in
  Production and `BUK_VERIFY=shadow-assert`; corpus slices and matrix sample (heavy); `Slice=architecture`;
  BP-R77 census re-pin of edited pinned files; `check`.
