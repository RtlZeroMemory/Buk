# TOTAL-MIR design note (Phase A, re-anchored on `ef13ad251`)

Source reading only (no build/run in Phase A); each owner is confirmed from MIR dumps at `GO`.

**Re-anchor (function names on `ef13ad251`; the member specs cite no line numbers).**
- MIR056 placement: `MirCleanupVerification.invalidTransferPlacement` (~1214), reported by
  `MirContracts.verifyProgramMetadata` (~3770) via `MirVerification` (~291). Producer:
  `MirLowering.lowerFunction` (`transferOwnedLocal` ~1066, return spill in `lowerStatement` ~4872).
- MIR046/MIR055: `MirFlowVerification.verifyFunction` → `simulate` (`checkInstruction` ~2067/2332,
  `checkTerminator` ~2680/2687, panic escape ~2662). Producer: `MirLowering.sequenceValue` (invoke
  success snapshot ~1835–1870) and `materializeTemporary` (~1121; binder SEM166 for MustDrop
  temporaries observed, `BodyBinding.fs`).
- MIR049 text `cleanup run exceeds active stack ... requested [CleanupId 4; CleanupId 3]` is
  `MirCleanupVerification` (~607); the production planner twin is `MirDeferPlan.runCleanups` (~758).
- AGC: Production `CGN004` is `RuntimePlan.planFunction` (`closureTypes` ~1133–1139); Paranoid
  MIR051 is `MirFlowVerification` "invalid async phase metadata" (~947), fed by
  `MirAsync` plan validity (`emittedFrameClosureSitesValid` ~946, `frameClosureSitesAt` ~296).
- Site claims still hold except MTP: its reconstructed probe is accepted (42) on Sprint 1 L6b, so
  the original trigger must be re-found (census-refresh rule, plan §8); md01 has no executed base.

**Owners and data flow (hypotheses).**
- CJT: `lowerStatement` `HirIf` returns `conditionActive` as the join's active stack, ignoring the
  registrations both branches disarmed (`lowerScopeWith` returns each branch's `nextActive`, which
  the `HirIf` arm discards as `_`). The scope end then emits `MirRunCleanups [4;3]` against an
  empty verified stack. Fix: the join takes the branch end stacks (equal when both fall through and
  agree; a non-falling branch contributes nothing), mirroring `statementDisarmed`'s value-block
  rule. Single-branch passing (statement `afterExpression`) and same-order failing support this.
  Disagreeing branches (take on one path only) are the open question (Q2).
- MTP: return spill vs storage transfer placement for a binding retired inside a value `match`
  that is the return operand; candidate owner `transferOwnedLocal` / return-spill ordering.
- MDI: an owned invoke result of a may-panic call whose only use is another invoke's `take`
  argument gets no immediate disposition in the success block; owner `sequenceValue`'s snapshot
  (the result must be stored into a hidden local of the statement scope and transferred, as
  `materializeTemporary` does for observed temporaries). Field reads of MustDrop temporaries: the
  binder's SEM166 already rejects some; the rest get the same owner or that located diagnostic.
- AGC: `MirClosureSite` is positional (block, position, ordinal). Specialization/primitive lowering
  inserts instructions (suspend markers) after the plan, and `awaitPoint` remaps only the block,
  so a planned site can name a non-closure position in an instantiated template. Fix in the one
  producer of `FrameClosureSites` (recompute or carry identity through the insertion), no closure
  special case. Both repros are checked against this one owner before fixing either.

**From other members (BP-R12).** None: no capacity handling, no `BorrowSolve.fs` edits. TOTAL-VERIFY
(MIR027/MIR062) may name `MirLowering`/`MirFlowVerification` functions: coordinator told first.

**Verdict flips expected.** Only these rows: internal error → accepted (CJT, AGC, MDI-1, MTP) or
→ located diagnostic (possibly MDI-3..5, MDI-7, CJT-6). mirWork: lowering changes may shift it by
a few blocks/instructions on affected shapes only; any delta is reported with attribution.

**Risks.** CJT join change could alter cleanup placement on currently accepted programs (wrong
code if a disarmed owner is still cleaned or an armed one skipped): native corpus parity and the
cleanup corpus gate it. AGC touches async frames: ModeParity, async corpus, job parity. MDI-7 generic shapes may reach GENERIC-PANIC-EDGE-001's gate (Q1).

**KILL plan.** Two failed approaches to one invariant stop that spec's rows (with data); the others
continue. Any unrecorded verdict flip or accepted-unsound repro → `BLOCKED`.

**Evidence plan.** Per spec: corpus run/fail cases under `tests/corpus/{run,fail}/borrow-core/`
(native, T1.4 oracle where a runtime claim exists, `expect-output` for CJT cleanup order); focused
`-Filter` on `MirCleanup`, `ModeParity`, async and cleanup tests; corpus slices cleanup/async;
borrow-matrix sample; `Slice=architecture`; BUK_JOBS 1/2/8 on the new cases; numeric policy if
work changes; `check`. TRX counted with `trx-summary`.
