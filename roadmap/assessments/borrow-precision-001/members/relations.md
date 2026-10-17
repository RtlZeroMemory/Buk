# BORROW-PRECISION-001 member RELATIONS: completion matrix

Branch `slice/borrow-precision-relations-001`, base `ffe430cce` (BP-R94 fast track). Writers
RELATIONS-W1 (T4.1, FN2 code), RELATIONS-W2 (tests, RA remainder, P3-2/BP-R129, O2, census, MERGE-BASE 728524c42) and RELATIONS-W3 (BP-R134 TV-20, evidence). Verdict moves are reported against `ffe430cce` (BP-R38). Status: `open`,
`done`, `deferred` (with REPAIR/NEW verdict), `struck`.

## T4.1 BA11: Take inputs of bodyless slots read as transfer sources (C17)

| Item | Acceptance line | Test / evidence | Status |
| --- | --- | --- | --- |
| T4.1-a | slot completion admits the transfer reading for Take inputs under the three guards | code + corpus | done: `BorrowClassifier.instantiatedSlotReading`, read by MirSummaryScheduler and BorrowCalls |
| T4.1-b | `fail/from-union-borrowed-case` becomes a run case (native 42, oracle 42) | corpus run | done: run/from-union-borrowed-case 42 native and oracle |
| T4.1-c | the two `g10r-` neighbours flip SEM356 -> SEM202 at the caller write (census rows: three candidates) | corpus fail | done: g10r-* SEM202 at the caller write |
| T4.1-d | `From[Wrap]` returning a view of the input's own storage stays SEM351 | corpus fail | done: fail/borrow-precision/ba11-from-own-storage |
| T4.1-e | guard 1: a non-carrying Take type gains no transfer | corpus fail | done: ba11-noncarrying-take |
| T4.1-f | guard 3: writable path with >= 2 exclusive-capable sources (transfer + lending, two writable transfers) keeps no reading | corpus fail pair | done: ba11-transfer-plus-lending, ba11-two-writable-transfers |
| T4.1-g | lone writable transfer positive | corpus run | done: run ba11-lone-writable-transfer + conflict twin |
| T4.1-h | `take self` receiver form | corpus run/fail | done: run ba11-take-self-slot, ba11-take-self-result-self + conflict twin |
| T4.1-i | source-free consumers agree | BorrowRelationNativeTests `.bki`-only | done: BorrowRelationNativeTests source-free BA11 transfers |
| T4.1-j | forged descriptor claiming a transfer for a Look input is refused | hostile descriptor test | done: ProjectionHostileTests forged slot transfer from a Look input |
| T4.1-k | `language/borrowing.md` EL1 text gains the transfer source; BA11 row implemented | docs | done: language/borrowing.md EL1 transfer source; decision-log BA11 row |

## REPLACE-RESULT-BACKING-001 (FN2, `prior_backed_by`)

| Item | Acceptance line | Test / evidence | Status |
| --- | --- | --- | --- |
| FN2-a | atom `PriorBackedBy(result, <Change input>)` in the relation model; source spelling `prior_backed_by` | code | done: `PriorBackedBy` (Buk.Base), `prior_backed_by` spelling |
| FN2-b | body inference only for the moved-out payload of `MirViewReplace`, with proven entry-referent lineage and no store, Replace or write-through before it | code + F# tests | done: `PriorPayloadOrigin` in MirRelationInference with entry-lineage proof |
| FN2-c | caller applies only the prior payload's loans, no loan of the token place | code | done: `RelationDescriptor.priorPayloads`, BorrowCalls/BorrowRecovery |
| FN2-d | `fail/borrow-precision/exchange-old-payload-backing` back to run, exit 42 | corpus run | done: run/borrow-precision/exchange-old-payload-backing 42 native and oracle |
| FN2-e | native test mutateOld=false accepted, native 42; mutateOld=true stays SEM202 | BorrowRelationNativeTests | done: BorrowRelationNativeTests mutateOld true/false |
| FN2-f | unsafe twins stay SEM202: exchange-call-source-write, retention-call-source-write, retention-call-holder-write, set-holder-source-write | corpus fail | done: fn2-old-payload-write, fn2-holders-read-after-write, fn2-call-mediated-write + existing unsafe twins |
| FN2-g | `slot.Replace(x); return slot.Get();` keeps borrowing the token | corpus fail | done: fn2-get-after-replace |
| FN2-h | rebind-then-Replace (direct, alias, call-mediated), double-Replace and unknown-lineage joins refuse the atom; unchanged-token positive | corpus + F# | done: fn2-rebind/double/loop-replace (stated and inferred) + BorrowRelationTests |
| FN2-i | never EL1-default-read; refines only an identical atom | F# raw descriptor tests | done: BorrowRelationTests prior payload atoms |
| FN2-j | new `.bki` atom kind, cohort advance, forged-input verification | projection + hostile tests | done: ProjectionHostileTests prior payload rows and forged Look prior payload; .bki needs the Sprint 4 format step (atom kind `prior`, cohort relation-3) |
| FN2-k | source-free exchange cells agree; writing the returned payload's source while live stays SEM202 | BorrowRelationNativeTests | done: source-free prior payload exchanges test |
| FN2-l | `status/compiler-primitives.json`, `language/borrowing.md`, `compiler/borrow-solver.md`, `lang.borrow-core` | docs/ledgers | done in part: language/borrowing.md, compiler/borrow-solver.md; status/compiler-primitives.json models primitive identities with hostile test IDs, not relation atoms, so no entry is invented; the lang.borrow-core evidence id is left to the integration truth pass |
| FN2-m (BP-R134, TV-20) | `a.Replace(take e)` over an allocation-backed Holder through a Look write token (was MIR062: the contract was not produced, because the lineage proof admitted only Change tokens) runs 42 natively and in an oracle build; scratch twins stay rejected; source-free agrees | corpus + native | superseded by BP-R178 (see FIX round 1; TV-20 not closed by FN2): a directly held Look write token lends exclusive authority over its referent (language/ownership.md), so the FN2 lineage proof and the atom's authority check admit it (`MirRelationInference.priorPayloadTokens`, `RelationDescriptor.validateSignatureWithEnvironment`); run/borrow-precision/fn2-look-token-allocation-backed-exchange, fn2-look-token-two-token-bound-exchange (z8e bound form), fn2-change-token-allocation-backed-exchange: 42 native and in oracle builds; fail twins fn2-look-token-allocation-backed-scratch, fn2-look-token-two-token-bound-scratch SEM329; BorrowRelationNativeTests source-free Look token exchange (42 / SEM329); BorrowRelationTests Look write token admitted, Look non-token refused. The nested form z8d (`a.Replace(b.Replace(take e))`) is MIR056, TV-16's (BP-R117), not this row. Observation (sound, imprecise, no verdict move: ffe430cce ICEs): a consumer that writes or drops the array behind the token while the exchanged-out Holder lives is SEM202 (.buk/probes/tv20w/v1-look-prior-storage, v3-no-out), in both token modes. |

## RELATION-ANY-SOURCE-002 remainder

| Item | Acceptance line | Test / evidence | Status |
| --- | --- | --- | --- |
| RA-1 (FR-15) | EL1 reading of represented opaque results: one borrowed path at the root; inline opaque keeps fields; cells over Span, struct, view struct, nested, inline; slot and callable; run and conflict; source-free | corpus + native | done (borrow-fix-g2b3 cells; ra01 42 native and oracle, conflict twin SEM202) |
| RA-2 (IE-20, MIR006) | RE5 coercion in a generic body (ra02b) gives a located diagnostic, never MIR006; one owner for the MIR006 rule (BP-R93) | corpus fail | done: SEM019 (ras2-generic-forward) and SEM359 (ras2-generic-closure); one MIR006 predicate `MirValueVerification.malformedFunction` at program and body (P3-a, P3-b) |
| RA-3 | one RE5 validator (slot `statedFactValid` vs `BodylessReading.sharedOnWritable`); SEM359 names the callable type | code + corpus | done: slot `statedFactValid` uses `BodylessReading.sharedOnWritable`; SEM359 message names the required callable type as uninhabitable |
| RA-4 (FR-16) | multi-field union payload through a callable type (ra03) accepted, 42 | corpus run + twin | done (borrow-fix-g2b3 fr16 cells; ra03 42 native and oracle) |
| RA-5 | forged any-source set test asserts the refusing check per forgery | F# test | done: forged any-source test asserts BKI206, BKI206, BKI229 per forgery |
| RA-6 (DQ-11) | closure capture of a Look write token returning a SplitAtMut half: located, fail cell | corpus fail | done: ras2-closure-look-token-split (SEM015 + 2x SEM357) |
| RA-7 (CS-13) | one return walker and one mismatch channel: confirm no HIR copy remains | inspection | done: inspection, no HIR walker or shared mismatch channel remains |
| RA-8 (CS-12) | one `sourceLends` predicate derived from the classifier; message fits `change` sources | code + corpus | done: `SignatureBinding.sourceLends` read by three binders; message fits every mode (scalar table, not the classifier: header-time types are incomplete) |
| RA-9 (ra06) | overlapping sources normalize to one identity or are rejected; corpus cell and projection identity test | corpus + F# | done: canonical source folding + ras2-overlapping-sources run/fail + BorrowRelationTests identity |
| RA-10 | panic edge of an any-source result: run and fail cell; source-free negatives for callable-type, generic-bound and shared-list routes | corpus + native | done: ras2-any-source-panic-edge run/fail; source-free negatives already in BorrowRelationNativeTests any-source consumer test |

## Routed items

| Item | Disposition |
| --- | --- |
| P3-a, P3-b (rev-sound-int, rev-c33-anchors) | done: early gates run before any value read; the value verifier's fallback uses `payloadPresent` with one message |
| P3-2 (MIR027 on the b15m holder-downgrade wrapper) | done: `MirRelationInference.inferFrom` keeps an inferred reading whose authority its source lacks unavailable (fail closed); the body's SEM202 is reported (ras2-holder-downgrade-return) |
| BP-R129 (`internal/look-holder-write-token-forward-MIR027`, JOINS h2/h3) | done: same root, same rule: both programs are invalid (a token in a Look holder is a shared downgrade) and are a located SEM202 (rechecked by RELATIONS-W3 at 7:27 and 8:43), never MIR027; pinned ras2-look-holder-forward-h2-excl/h3-visible. The row lives in JOINS's census; `relations-census.py` closes it when present (integration) |
| O2 (stated `borrows` without `backed_by`) | done: SEM358 names the missing backing (`ReturnOutsideStatedRelation missingBacking`), fail/run twins ras2-borrows-* |
| BP-R131/BP-R132/BP-R137 (generic slot return, Instantiated SEM351) | g6/g7/g8 are SEM351 at SemanticGeneric in both modes after MERGE-BASE 728524c42 (EXITS T2.12b owns them, pinned there as a14/g6/g7). g1 runs 42 natively and in an oracle build; its shadow-assert Instantiated SEM351 is the direct-call forward imprecision (g4-direct-wrap), ruled REPAIR to REPAIRS R4 (BP-R137); g1 is not pinned here. Census internal/generic-slot-return-instantiated-disagreement: owner REPAIRS. |

## Census rows

| Row | Status |
| --- | --- |
| precision/tests/corpus/fail/from-union-borrowed-case.buk | adjudicated REPAIR (script `relations-census.py`) |
| precision/BA11-unnamed-neighbor/g10r-* (three) | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |
| precision/tests/corpus/fail/borrow-precision/exchange-old-payload-backing.buk | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |
| precision/REPLACE-native-mutateOld-false | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |
| precision/.../ra01-opaque-slot-result.buk | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |
| precision/.../ra03-union-payload-callable.buk | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |
| internal/RELATION-ANY-SOURCE-002 (MIR006) | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |
| backlog FR-15, FR-16, IE-20, CS-12, DQ-11; plan-disposition BA11, RELATION-ANY-SOURCE-002, REPLACE; ra06 | adjudicated by `relations-census.py` (REPAIR, FN2 rows NEW) |

## Evidence (READY)

Focused selections in Production and `BUK_VERIFY=shadow-assert`; borrow corpus (heavy); matrix
sample (heavy) with BP-R38 moves; native and `BUK_RUNTIME_ORACLE=poison-quarantine-v1` runs of
every flip; `Slice=architecture`; `check`. TRX paths counted here.

### Perf-parity goldens (BP-R150)

`Category=PerfParity` on this branch: 384 of 456 fail (TRX
`.buk/test-results/351fbabd71674c3790ae15b97365d618/k3nig_NULLPTRXDE_2026-10-17_01_26_32_net10.0.trx`),
classified from the TRX messages:
- 357 moved MIR fingerprints (DeferPlanParity 107, PrimitiveParity 37, ReclaimPlanParity 165,
  SpecializationResidual 48);
- 19 moved artifact hashes (NativeOutputParity 17, InterfaceRequest 2): `.bki` payloads and
  support objects; the sampled bucket objects are unchanged;
- 8 row lists that name moved fingerprints (MirRenumbering* 7, SealedShapeParity 1);
- 0 moved verdicts, diagnostics, admission results or work counts.
Cause: FN2's cohort advance (`relation-2` -> `relation-3`, ProjectionCohort), which enters every
library identity. Not re-captured here: FINAL-INT re-captures once after its `.bki` format step (BP-R150).

### RELATIONS-W3 evidence (TRX in this worktree's `.buk/test-results/`)

- Focused selection (BorrowRelation*, ProjectionHostile, DenseAnalysis, BackendTests, corpus borrow-precision/ and
  relations/): Production 784/784 (`39675ca7ee224075a3bfe090aebbd3ae`), shadow-assert 784/784
  (`6fe2d650e8c241cc8b517ad2f4862a1e`).
- BorrowBaselineLedgerTests + FactProducerGateTests 120/120 (`27da391052ea4c4ab1ddd103475d4cc5`).
- `Slice=architecture` 192/192 (`b472d8c18f2f4165ae675b1755e06cac`); `check` PASS.
- Heavy, once, shadow-assert (BP-R142): corpus + BorrowMatrix + sample, 5103/5108
  (`5062f2fddfcc44c3a064a4a3f7d2b5a4`). The 5 failures were T4.1 moves (BP-R38 against ffe430cce), all now
  documented and rechecked under shadow-assert (corpus 45/45 `e5e972a1f8094c309759cce9d801701b`, matrix run 8/8 ok
  `.buk/w3-mx-shadow`):
  - g10r2 default-view and nested-view-transfer: SEM356 -> accepted (42). Sound: the default member returns its
    Take input, which BA11 reads as a transfer; twins keep rejecting (source write SEM202 direct and generic,
    nested write SEM202, scratch Box SEM329). Corpus moved to run/ with twins `ba11-g10r2-*`; matrix accept 42.
  - g10r matrix copies (from-take-ownedarray-of-span, iface-take-list-of-span, iface-take-ownedarray-of-span):
    SEM356 -> SEM202 at the caller write, as their corpus mirrors already were.
  - rr15b, rr15d: known false-rejection SEM202 -> accepted, 42 native and oracle builds; rr15b's
    write-while-held twin stays SEM202. Marks removed; live-matrix-mark rows adjudicated.
- Run cells: all 26 run cases added on the branch run 42 natively and in oracle builds
  (`.buk/w3-oracle-cells.txt`; native and oracle executables differ).
- Carried: `internal-error/box-get-noncopy-payload-MIR061` (REPAIR, owner RELATIONS, open): `Get()` on a non-Copy
  Box payload is an internal MIR061 instead of a located diagnostic, pre-existing on ffe430cce; probe
  `members/probes/box-get-noncopy-payload-MIR061.buk`.
- BP-R157 full `tests/borrow-matrix` snapshot (Production, `.buk/w3-snap-cand`) against places `snap-base`
  (ffe430cce): 3,182 cases on both sides. Classes are base-identical apart from the documented flips (ok 3,111 vs
  3,109; known-failure 8 vs 10; the same 2 internal errors and 5 wrong diagnostics as base, none new). Every move:
  - accepted, was rejected: g10r2/default-view, g10r2/nested-view-transfer (SEM356), rr15b, rr15d (SEM202);
  - diagnostic code SEM356 -> SEM202 at the caller write: g10r-from-take-ownedarray-of-span,
    g10r-iface-take-list-of-span, g10r-iface-take-ownedarray-of-span, g10r-sf-from-take-span (expected set
    contains both);
  - same verdict, fewer diagnostics: rr15b-pull-item-kept-across-write loses three duplicate SEM202s on `c`
    and keeps the true SEM202 at the write of `a` (31:5).
  No Look-token (FN2) move appears outside the new corpus cells; no undocumented move.

### FIX round 1 (rev-relations-r1, BP-R167, BP-R178)

- **BP-R178 (soundness, supersedes FN2-m's TV-20 closure).** TOTAL-MIR's probe a1 (`members/probes/fn2-bp-r117b-rev-a1-scratch-old-into-outer.buk`)
  and its Change twin (`fn2-a1-change-token.buk`) were accepted WRONG CODE on 9f8b73189 (native 42, oracle build
  127): an FN2 exchange of an allocation-backed payload out of a scratch `List[Box]` element, kept in an outer
  List. The caller payload recovery (`BorrowRecovery.priorPayloadArguments`) does not follow the allocation backing
  of an owner element. Fix: `MirRelationInference.priorPayloadTokens` admits only a token whose payload type is
  relation-carrying and not allocation-backed. On this branch a1 and a1-change are MIR061 again (fail-closed, as on
  ffe430cce); FINAL-INT f83a3cedd rejects them with SEM329. TV-20 (`internal/view-replace-allocation-backed-holder-MIR062`)
  is therefore NOT closed by FN2: on this branch it is MIR062 again (probes `members/probes/tv20-fn2-*`, moved out of
  the corpus); the integrated tree reads T2.12c's replacedBacking upper bound; any remaining rejection is a REPAIR
  owned by CLOSEOUT-B. The scratch twins stay SEM329. The Look-token widening stays for view payloads.
- **P2-1.** FN2 decision row amended (dated note, BP-R134, ownership.md); `language/borrowing.md` and
  `compiler/borrow-solver.md` say "a Change input or a directly held Look write token"; comments in SemanticModel,
  Projection, SignatureBinding and BoundaryRelations fixed.
- **P2-2 (view payloads, BP-R178 scope).** A wrapper forwarding its lineage-proven token to a callee whose result is
  only that callee's prior payload is itself `prior_backed_by(result, slot)` (`forwardedTokenArgument`): corpus
  run/borrow-precision/fn2-forward-change-token (42) and fail/borrow-precision/fn2-forward-old-payload-write
  (SEM202); source-free: the exchange native test now also calls `Forward`. A Look token cannot carry a view payload
  through Replace (SEM351 at the retention, reviewer g1/g2), so the view forward is Change-only. The allocation-backed
  forwards f1/f1c/f2/f2c are MIR062 on this branch (no FN2 for them), covered by T2.12c on the integrated tree.
  The source-free Look Holder native test is withdrawn with the TV-20 claim (BP-R178).
- **P3-1.** `priorPayloadTokens` checks that the single load is a Replace operand (or the forwarded token argument).
- **P3-2.** FINAL-INT's BP-R150 re-capture also covers ImportFactsTests T2.1 (1 case) and WireClosureParityTests
  T3.13 (3 cases): identity-only Std object-hash moves.
- **FIX r1 evidence** (TRX under `.buk/test-results/`): focused + gate + ledger + borrow corpus slices, Production
  949/949 (`394f62e4133442d9a75270806b61e1f3`), shadow-assert 949/949 (`fba1e6a5420b4ffd8c01fbadc8b649d7`);
  `check` PASS; full matrix snapshot (`.buk/w3-snap-fix1`) 0 verdict moves against the READY snapshot, same 9
  documented differences against places `snap-base`.
- **On a FINAL-INT temp tree** (`F:/Buk-worktrees/relations-w3-fi-verify`, 3bd012575 + this fix, local only), both
  modes, native and oracle builds: the three TV-20 programs run 42 through T2.12c's fallback; the scratch twins are
  SEM329; the wrappers f1/f1c/f2/f2c are a located SEM202 (f2/f2c are sound: false rejections for BP-R185); a1 and
  a1-change are MIR061 (fail-closed): without FN2 they reach the T2.12c caller path, TOTAL-MIR's open REPAIR row
  `internal/list-span-box-token-call-MIR061` (BP-R117(b)); they become located only with element backing (BP-R185).
  Pinned as member probes, not corpus fail pins, because the corpus cannot pin an internal error.
- BP-R185 design note: `members/element-backing-design.md` (design only; implementation waits for its slot).

BP-R190 (FINAL-INT, integrated tree 27cd5c66d, `.buk/r190/no-r1`): with REPAIRS R1's associated-relation read
(`MirSummaryScheduler.copyForwarded` `forwardsAssociated`) disabled, the matrix cells rr15b-generic-iterator-pull
and rr15d-generic-iterator-first-item still accept 42 (RELATIONS T4.1 admits them on its own, as on its branch) and
the twin rr15b-pull-item-kept-across-write stays SEM202; but `run/borrow-fix-g2b2/rr15b-read-cursor-while-item`
becomes SEM202 (reading the cursor while the shared item lives). R1 alone admits both cells (REPAIRS branch). Split:
R1 owns RR-15's associated-relation reading of a bound's Change input (the cursor stays readable while the item
lives); RELATIONS's general T4.1 completion also admits the two cells as a side effect and serves its own pins.
Both mechanisms stay.
