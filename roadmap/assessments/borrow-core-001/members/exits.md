# BORROW-CORE-001 member EXITS: completion matrix

Member EXITS of [BORROW-CORE-001](../../../slices/BORROW-CORE-001.md) owns T2.8–T2.12,
including [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](../../../slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md).
Branch `slice/borrow-core-exits-001`, base `ef13ad251`, merged with the soundness bundle tip `ffe430cce` (BP-R94) at `b4c614a45`: no conflicts (the branch held only these two documents). Design: [exits-design.md](exits-design.md).
Every row is `open` until an executed test names it; designed is not implemented.

## Re-anchor on `ffe430cce` (plan §8 census refresh; first anchored on `ef13ad251`)

| Cited site (spec, `2d5e2a3b`) | Owner on `ffe430cce` | Claim still holds? |
| --- | --- | --- |
| `BorrowSolve.fs` ~415 resume policy | `BorrowSolve.relationInput` (`:374` before T2.8); T2.8 names it `BorrowSolve.productionResumePolicy`; consumed by `Relations.solve` (`Relations.fs:1003`) | yes; no other production constructor |
| `runtime.buk` ~12 | `lib/Std.Runtime/src/runtime.buk:12`, guard `:135` in `RuntimeConfig.Create` | yes |
| `BorrowSolve.collectSharedClaims` ~250-337 | same function `:250`, called from `MirBorrow.fs:306` | yes (per-local last-store-wins `addSharedClaim`) |
| `BorrowIssue` backing binding ~1794-1806 | `BorrowIssue.issueCompilerKnownLoans` | yes |
| `BorrowAccesses.withPlannedPoints`; `MirReclaimPlan` | `BorrowAccesses.fs:2497`; only defer executions and reclaims are planned | yes |
| `MirSummaryScheduler.fs` ~1281-1291 | `witnessedAccesses` (`:1028`), registration arm `:1294-1295` | yes: place-cleanup registrations add no summary access |
| `BorrowAccesses.fs` ~1841-1891 | `addInstructionAccesses` `MirStoreField` arm `:1876` | yes |
| `BorrowAccesses.fs` ~530-543 | `loanUses` (`:501`) carrier-reach guard | yes |
| Census C19/C20/C21 | no `claim/C19` row (claims register: REFUTED); `claim/C20/place-cleanup-summary` open, unresolved; no C21 row (register: VERIFIED dormant) | T2.9 pins only; T2.10 resolve |

## Rows

| Row | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| T2.8a | Production resume policy has one named owner | `BorrowSolve.productionResumePolicy`, read by `relationInput` (no behavior change) | `BorrowRelationTests` "production resume policy is pinned to the one-worker runtime bound" asserts the value | done (EVIDENCE) |
| T2.8b | Tripwire on `MaximumSupportedWorkers` | passes at `MaximumSupportedWorkers = 1` with the `RuntimeConfig.Create` guard present, parsed with `Parser.parse` | same test | done (EVIDENCE) |
| T2.8c | Tripwire is sensitive | fails on the runtime text with the bound raised to 2, and with the guard removed (exact problem lists asserted) | same test | done (EVIDENCE) |
| T2.8d | Documentation | `compiler/borrow-solver.md` "Resume policy (C21)": dormant assumption, derivation deferred to the multi-worker async sprint | doc diff; `check` | done |
| T2.9a | Census check for a claim-loss false rejection | none: no `claim/C19` row in the census at `ffe430cce`; claims register C19 REFUTED | census search (re-anchor table) | done |
| T2.9b | Repair (only if a row exists) | not applicable (T2.9a); `collectSharedClaims` untouched | — | not applicable |
| T2.9c | Adversarial pins (two-allocation CE1 shape) | `Shared` locals are `use`-bound and cannot be reassigned (SEM166), so the CE1 shape is pinned on the other per-local claim types: a reassigned Box and OwnedArray local whose old view lives is SEM202 at the reassignment; fresh-view neighbours run 42 under the corpus runtime oracle | `fail/borrow-core-exits/c19-reassigned-{box-old-view,owned-array-old-span}`, `run/borrow-core-exits/c19-reassigned-{box-fresh-view,owned-array-fresh-span}` | done (EVIDENCE) |
| T2.9d | Documentation | `compiler/borrow-solver.md` "Shared claims per local (C19)": per-local identity, why sound (co-issued loan of the owning local), why no repair | doc diff | done |
| T2.10a | C20 witness attempt | attempted, none: a live view across the pending take is SEM202 at the move (and SEM349); Look/Change parameter places cannot be moved into a pending call (SEM207); a structured child cannot be live at a cancel edge because a Std.Thread Scope body is non-suspending (Std signature; the await-in-closure probes reach HIR079/HIR052 ICEs, routed to TOTAL-VERIFY TV-14 by the coordinator, not pinned here) | `fail/borrow-core-exits/c20-*` | done (EVIDENCE) |
| T2.10b | C20 cannot-target proof | one producer (MirTransforms canonical rollback origins = places a retiring Take pass of the same invoke moves); executed MIR pin over every await plan of the accepted cases: each place cleanup is rooted in a local or Take parameter, equals a place its invoke moves, and the summary takes the root | `BorrowBaselineProductionTests` "cancellation place cleanups target only places their invoke moves" (c20-static-field, c20-whole-local control, `check/borrow-core-exits/c20-take-field-pending-take`) | done (EVIDENCE) |
| T2.10c | C20 repair (if witness) | not applicable: no witness (T2.10a), proof pinned (T2.10b) | — | not applicable |
| T2.10d | C20 census disposition | `claim/C20/place-cleanup-summary`: reason, contract argument and pins recorded by `exits-census.py`; the affirmative-pipeline-facts gap closed; the row keeps `current-execution` for the integration's executed observation (the ledger admits `adjudicated` only with one) | census diff | done (member part); integration observes |
| T2.11a | Reaching-definition argument | `compiler/borrow-solver.md` "Field-carrier reassignment" (`storeKills`, `loanUses`/`carrierReaches`) | doc diff | done |
| T2.11b | Adversarial reassignment pins | copied old view (SEM202), branch-only (SEM202), loop read-before-reassign (SEM202), MutView field branch-only (SEM202), each valid twin accepted and run 42 | `fail/borrow-core-exits/field-carrier-*`, `run/borrow-core-exits/field-carrier-*` | done (EVIDENCE) |
| T2.11c | Carrier kills (only if a pin fails) | not needed: every pin passes without kills | — | not applicable |
| T2.12 | C33 SCRATCH-CLAIM-CONTAINER-ESCAPE-001 | delivered by the soundness bundle (C33 plus BP-R89–R93 hardening) | [integration record](../../borrow-soundness-integration-001/integration-record.md); not redone here | delivered (soundness bundle) |
| T2.12b-a | One caller-default rule for calls through a callable type or slot (BP-R105) | `readsContract` calls read the caller backing default on every result path in recovery (`undescribedBacking`) and inference (`contractBacking`) | corpus `fail/borrow-core-exits/t212b-*` (a04 closure-described-scratch-backing, a10 callable-described-take-transfer, a12 slot-described-take-transfer: SEM351) and their `run/` twins (42 native and oracle) | open (evidence below) |
| T2.12b-b | Stated contract omitting a Take transfer (a13, BP-R111) | export compares a stated contract of an allocation-backed result: SEM358; the honest contract's scratch escape SEM329 | `t212b-a13-*` fail/run cases | open |
| T2.12b-c | Slot that describes the result, undescribed Take path (a14/g6/g7, BP-R132) | SEM351 at SemanticGeneric in both modes; g1 (sound) stays accepted | `t212b-a14-*`, `t212b-g6-*`, `t212b-g7-*`; g1 is not pinned in the corpus: it is accepted in Production but trips the Instantiated shadow (BP-R131, RELATIONS T4.1), so the run twin uses the result inside the generic | open |
| T2.12b-d | Source-free | a04/a10/a12/a14/g6 SEM351, a13 SEM351 (its List leaves the region), library omitting the transfer SEM358, twins run 42 | `NativeCallableTests` "source-free callable and slot contracts keep the allocation backing their implementations drop" | open |
| T2.12b-e | a06 under the A precondition | stays rejected (SEM359 today; JOINS's A rule must keep it rejected, BP-R114) | `fail/borrow-core-exits/t212b-closure-described-list-only` | open |
| T2.12b-f | MIR027 on a source-free conformance (pre-existing on main) | `MirContracts.invalidConformanceTarget.targetShape` reads imported members (`facts.Types.Imports`); identical to TV-3's `targetShape` (slice/borrow-core-total-verify-001 `8d8139842`), which the integration keeps as the one lookup | the source-free test's first build (was MIR027 on main's compiler too) | open |
| T2.12b-g | Census and docs | rows `soundness/callable-refinement-drops-backing`, `soundness/slot-described-result-undescribed-take-path` added open by `exits-census.py` (integration observes); `language/borrowing.md` premise corrected | ledger tests, `check` | open |
| T2.12c | Replace result carries `from`'s referent backing (BP-R123, BP-R146, BP-R152) | `BorrowRecovery` Replace arm follows an allocation-backed Replace result into the token's referent; `elementStorage` resolves span/list GetChecked tokens to their operand's element storage (without it c2/q1 stay accepted); c2/q1 SEM351 in Move's body (C33/BA8 Change-to-Change backing store) | temporary tree `exits-t212c-tmp` (this head merged with `ddfaf4acd`), TRX `729cc2f3…` (Production), `43d94097…` (shadow-assert), `4353e3b9…` (oracle-env): c2, q1, re-pinned into-list (CRS1 residual) and the returned scratch twin SEM351 in every mode; these go to CORE-INT with TM-34 (`.buk/t212c-handover/`). On this branch the BP-R28 MIR032 probe is now SEM351 (ledger pin). The returned run twin is MIR062 with or without the T2.12c arms: census row `internal-error/replace-return-explicit-contract-MIR062`, REPAIR, open, owner REPAIRS (BP-R152), not pinned | implemented; executed in the temporary tree |
| EV1 | Verdict parity | corpus and matrix-sample verdicts identical to `ffe430cce` (T2.12 flips already in the base; T2.9/T2.10 only if they repair) | corpus category, matrix sample (heavy wrapper) | open |
| EV2 | Determinism | job-count parity BUK_JOBS 1/2/8 on the new cases | parity run | open |
| EV3 | Work | numeric policy: mirWork delta, if any, reported with attribution | numeric-policy run | open |
| EV4 | Gate | `Slice=architecture` and `check` pass | TRX counted with `trx-summary` | open |
