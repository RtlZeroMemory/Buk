# FALLIBLE-JOIN-DISPOSITION-001 record

This is a pre-emptive soundness slice (plan §8, ruling BP-R32), written by TOTAL-MIR. The spec is
[FALLIBLE-JOIN-DISPOSITION-001](../../slices/FALLIBLE-JOIN-DISPOSITION-001.md). Base: `ef13ad251`
merged with `origin/slice/borrow-baseline-integration-001` at `0dd24fc24` (merge `5ef988ea7`).
It answers the Sprint 1 census review `final-census-r1.md`, findings F1 (P1) and F8 (P3).

Builds set `NuGetAudit=false` for the command only (BP-R19 interim, disclosed). Native probes use a
private `BUK_CACHE_DIR` / `BUK_CACHE_KEY_DIR` under the ignored `.buk/fjd/`.

## Before the fix (merged base, executed)

`bukc facts failure`, then `bukc build` and a native run, for each probe.

| Probe | Published disposition of `l` | Outcome |
| --- | --- | --- |
| join-a-p-struct, p-var, p-letty, p-assign, p-tuple, p-match, p-nested | `parameter[1]=Committed(Eat)` | accepted, exit 42 |
| join-a-p-let | none | SEM149 @ 10:121, SEM174 @ 10:146 (rejected before the join; F8) |
| `held.L = take l` (field store), `.Some(take l)` (case payload) | `parameter[1]=Committed(Eat)` | accepted (in the 9-function fail case, exit 42) |

On every accepted shape `Eat` never runs on the second path: `l` is moved into `held`, which is
reclaimed when `try FA(v)` fails. The published `Committed(Eat)` is therefore false for that
failure edge (ownership.md: "An incomplete or merely assumed disposition rejects").

The independent HIR derivation `HirCallContracts.analyzeDisposition` had no incomplete-path rule at
all: a HIR body whose second path stores the owner verified with the binder's `Committed(Eat)`.

## Change (round 2, review join-r1, rulings BP-R43, BP-R51)

- **One total rule.** `FunctionSummaries.analyzeTake` (binder) and `HirCallContracts.analyzeCalls`
  (HIR check) walk every move of each fallible Take parameter through a total
  classifier of expression forms (`ownerStep`; no catch-all, BA3 gate).
  - A move reaches a recognised disposition site:
    - a direct `take` argument of a consuming callee;
    - an invocation of the owner;
    - a callback environment;
    - `use` or `defer` of the bare owner;
    - a propagated failure payload;
    - an insertion into a container reached through a parameter;
    - a success return.
  - Otherwise the path is incomplete: SEM174 in the binder, HIR049 for a forged HIR body.
- **Hand-back callees (J3).** A callee whose declared result can hold storage is never Committed.
  The owner continues in the call's value, so `let h = Wrap(take l)` is incomplete.
  - The binder, HIR and MIR (`MirCallContracts.takeHandsBack`, MIR057) read the same declared
    result, and the HIR and MIR validations refuse a published `Committed` naming such a callee.
  - mirWork is unchanged: 5,344,379 from the numeric policy over lib.
- The first cut of round 2 rejected Std.Memory `StringMap.Add`, which inserts an aggregate holding
  the owner into a `change` container. Insertions into a parameter-reached container are therefore
  recognised, bare or inside an aggregate.

## Change (round 3, review join-r2, rulings BP-R57, BP-R58)

- **Taken thunks (N1).** A taken thunk argument capturing the owner gets the same hands-back gate
  and site rule as a direct argument (`invokedBy` beside `consumedBy` in the binder and its HIR
  mirror; `captureInvocations` in MIR): a callee whose result can hold storage (`Hold`, `HoldS`)
  is not the disposition, and a payload or stored site makes the path incomplete.
- **Retention into a caller-local `change` argument (N2, BP-R58).** The BA8 retention facts cannot
  decide owner types (inference covers only callable-holding and generic types, and runs in MIR,
  after the binder), so the rule reads the call site, identically in all three owners: a `take owner`
  argument (direct, or captured by a taken thunk) beside a `change` argument (receiver or parameter)
  that does not reach a caller parameter is a stored site, so the path is incomplete. Beside only
  parameter-reached `change` arguments the callee's disposition stands, as for a parameter-reached
  insertion. Foreign and runtime-link calls fall under the same rule. The binder and HIR classify
  `change` passes as `OwnerStep.Changed`; MIR reads `MirValue.changePassRoot` (total, no catch-all).
- **Taken field (N5).** A retiring `take h.L` (single-field owner, SEM124) is a move of `h`
  (`OwnerStep.Projected` in the binder and HIR, the field case of `dispositionTakenLocal` in MIR), so
  the consuming call is recorded. This also closes one more false fact: `let w = Wrap(take h.L);` on
  a second path published only the other path's `Committed(EatH)` and ran to exit 42; it is SEM174.
- **MIR057 import row (N4).** A synthetic imported twin publishing `Committed(Wrap)` or
  `Committed(Hold)` is MIR057; with `Committed(Eat)` it passes the disposition validation.

## Change (round 4, review join-r3, ruling BP-R61)

- **Disposition-Copy `change` arguments (R3-3).** A `change` argument whose type is
  disposition-Copy cannot hold the owner, so it is exempt from the BP-R58 call-site rule,
  identically in the binder (`OwnerSites.Copy`, the binder's `resultCopy`), HIR
  (`rowDispositionCopy`) and MIR (`dispositionCopy` in `retainedLocally`). A local `i32` counter
  beside `take l` is admitted again (`run/control/fallible-take-retained-parameter-twins`,
  CounterLocal, `Committed(Eat)|Committed(CountI)`); a non-Copy local `change` argument stays
  SEM174 (theory row `Touch`, pin ChangeLocalConsume).
- **HIR is hand-maintained (R3-2).** The HIR walk in `HirCallContracts` mirrors the binder's
  `FunctionSummaries` walk by hand; no generator owns it. HIR049 compares the HIR derivation with
  the published rows, so it verifies lowering fidelity and forged dispositions, not the rule
  itself: a gap in the rule is shared by the binder and HIR. The algorithmically separate
  derivation is MIR's. Any rule change goes into all three together.

## Open contract class (BP-R61, review join-r3 R3-1)

A callee can keep the owner in caller-local storage through a mutable alias that is not a `change`
argument: a `MutView` passed by `look` (mutview), by `take` (mutviewtake) or inside a taken
aggregate (mutviewstruct), and a `MutableSpan` passed by `look` (spanalias). The call-site rule
reads only `change` arguments, so each is accepted and publishes a false `Committed(<callee>)`
beside `Committed(Eat)`. It is a false published disposition under compiler reclaim, not wrong
code: the owner is reclaimed exactly once when the later failure edge is taken. The class is owned
by FALLIBLE-TAKE-RECLAIM-001 / BB1 (the general "where does the owner end up" analysis, Sprint 4),
and the coordinator routes its census row to Sprint 1. The four probes are pinned, as an open row
and not as a mark, in `run/control/fallible-take-mutable-alias-open-row` (accepted, exit 42 under
the poison-quarantine oracle); when the class closes, that case moves to fail/ with SEM174.

## Evidence

### Before the fix

- **Round 1.** The source was reverted and the new tests kept. Of 25 tests in TRX `cee6e947`, 10
  failed.
- **Round 2.** The source was reverted to the round-1 candidate `706156340` and the round-2 tests
  kept. Of 42 tests in TRX `759bd852`, 11 failed:
  - the 6 new J1/J3 theory rows;
  - 3 HIR049 rows (aggregate call argument, local container, `use` of an aggregate);
  - the twins (ReturnedWrap published `Committed(Wrap)`);
  - the hidden-store corpus case.
- **Probes on the merged base.** The 7 Join(a) reconstructions, the review's idcall, optid,
  usenoeat, listadd, boxcreate and wrapcall, and the field-store and case-payload shapes all
  published `Committed(Eat)` (wrapcall also `Committed(Wrap)`) and ran to exit 42. Review join-r1
  executed these too.

- **Round 3.** The source was reverted to the round-2 candidate `9502c3cc9` and the round-3 tests
  kept. Of 190 tests in TRX `b2efbd70`, 11 failed: the 4 new SEM174 theory rows (Hold, HoldS,
  Stash, Push), the 4 new HIR049 rows, the twins (FieldMove published only `Committed(EatH)`), and
  the corpus cases `fallible-take-retained-mixed-paths` and `fallible-take-sound-false-rejections`.
  The MIR057 import theory guards the round-2 MIR clause: with `|| takeHandsBack target` removed
  from the import validation, its Wrap and Hold rows fail (TRX `2185b88e`). The review's probes
  thunkhold, thunkholdS, stash, smap and fieldmove2, and the new fieldwrap, published false facts
  and ran to exit 42 on `9502c3cc9` (review join-r2 executed the first five on the base too).

### After the fix

Round 3 (candidate given in READY):
- Focused selection 252/252, TRX `fa328e0b`.
- Corpus (4,808), borrow-matrix sample (4 shards), MustDropUseTests, MirVerifierTests,
  MirBorrowTests, FactProducerGate, CapsuleDispatch, HirCallSummary, GenericCopyBound,
  OwnershipDefinitionGate, MirLocalNumbering, CompilerPrimitiveInventory and CorpusHeader:
  5,406/5,406, TRX `9946eb01`. No corpus or matrix verdict flipped outside this slice's own cases.
- Std grants PASS; numeric policy compliant, mirWork 5,344,379 (unchanged). bsum, Rift and Weave
  PASS (`grants -Manifest`). No Std or dogfood code flips under BP-R58.
- Probes: thunkhold, thunkholdS, stash, smap and fieldwrap are SEM174; smapparam is accepted with
  `Returned|Committed(Eat)` (exit 42); fieldmove2 publishes `Committed(Eat)|Committed(EatH)`.

Round 2 (candidate `9502c3cc9`):
- Focused selection 71/71, TRX `83a224d8`: the theories, twins, HIR049 theory, source-free
  consumer, gate tests and corpus cases.
- Std grants: the strict numeric policy over lib is compliant and mirWork is unchanged.
- The bsum, Rift and Weave builds pass (`grants -Manifest`).
- All 27 of the review's probes were re-run (`.buk/fjd/r2-probes.log`). Every accepted-at-base
  store shape is SEM174. blocktail and deferthen are syntax errors, as the reviewer also found.

## Flip list

| Program | Base | After | Disposition |
| --- | --- | --- | --- |
| 7 Join(a) reconstructions; field store; case payload; idcall, optid, usenoeat, listadd, boxcreate, wrapcall, genericcall | accepted, false `Committed(Eat)` (and `Committed(Wrap)`/`Committed(commit)`) | SEM174 | the defect's own shapes (corpus `fallible-take-aggregate-local-mixed-paths`, `fallible-take-hidden-store-mixed-paths`) |
| ThenCommit: `let h = Holder { L: take l }; EatH(take h);` | accepted | SEM174 | sound: the owner is committed through `h` before the failure point. Census false-rejection row owned by FALLIBLE-TAKE-RECLAIM-001 / BB1 |
| FailViaLocal: `let h = Holder { L: take l }; fail Rejected { H: take h };` | accepted | SEM174 | sound: the owner leaves in the failure payload (Returned in substance). Same owner |
| ChangeParam: `out.L = take l;` with `out` a `change` parameter | accepted | SEM174 | sound: the owner survives in the caller's object. Same owner |
| UseCleanup: `use h = CH { L: take l };`, where CH's cleanup commits `L` | accepted | SEM174 | sound: the registration's cleanup commits the owner on every exit. Same owner |
| StoreThenReturn: the store follows the last failure edge (BP-R37) | accepted | SEM174 | sound. Same owner |
| `run/memory-safety/generic-guard-backing-only-path`: `use lock = Keep(take incoming)`, where Keep hands its Take parameter back | accepted, `Committed(Keep)` | SEM174 | sound: `use lock` discharges the owner. Recognising it needs a call-result identity fact (BP-R51), owned by BB1 / FALLIBLE-TAKE-RECLAIM-001. Pinned as `fail/control/fallible-take-use-handed-back-owner`; the run case keeps its guard coverage with `use lock = take incoming;` |

| ClosureInvoke: `let g: func take() = [take l] \|\| Eat(take l); g();` (join-r2 N3) | accepted, `Committed(Eat)` | SEM174 | sound: the invocation consumes the owner before the failure point. Same owner |
| FailWrap: `fail Rejected { H: Wrap(take l) };` (join-r2 N3) | accepted | SEM174 | sound: the owner leaves in the failure payload through Wrap's result. Same owner |
| WrapThenCommit: `EatH(Wrap(take l));` (join-r2 N3) | accepted | SEM174 | sound: committed through EatH. Same owner (call-result identity, BP-R51) |
| ChangeLocalConsume: `Count(change c, take l)`, `c` a non-Copy local (`Tally`), Count consumes `l` (BP-R58; a disposition-Copy `c` is exempt, BP-R61) | accepted, `Committed(Count)` | SEM174 | sound: Count keeps nothing. A precise per-parameter owner-retention fact is owned by BB1 / FALLIBLE-TAKE-RECLAIM-001 |
| ThunkIntoResultCallee: `Run([take l] \|\| Eat(take l))`, where Run invokes the thunk and returns fresh storage (BP-R57 N1) | accepted, `Committed(Run)` | SEM174 | sound: the result is not the thunk. Same class as BP-R51 (call-result identity), same owner |
| fieldwrap: `let w = Wrap(take h.L);` (N5) | accepted, only the other path's `Committed(EatH)` | SEM174 | the defect's own shape (`fallible-take-retained-mixed-paths`) |
| thunkhold, thunkholdS, stash, smap (join-r2 N1, N2) | accepted, false `Committed(Eat)` plus `Committed(Hold/HoldS/Stash)` | SEM174 | the defect's own shapes (`fallible-take-retained-mixed-paths`) |

The first five sound rows, and the five round-3 sound rows, are pinned in `fail/control/fallible-take-sound-false-rejections`, which
asserts today's SEM174. They are not known-failure marks.

## Found, pre-existing, not changed here

A library export with a mixed published disposition `Returned|Committed(Eat)` fails bundle
verification when imported: `BKI201 invalid callable contract`. Routed to TOTAL-VERIFY (TV-12b).
