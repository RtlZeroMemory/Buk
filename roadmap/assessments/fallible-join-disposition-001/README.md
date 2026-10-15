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
  (independent HIR check) walk every move of each fallible Take parameter through a total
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

### After the fix

Candidate commit is given in READY.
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

The first five sound rows are pinned in `fail/control/fallible-take-sound-false-rejections`, which
asserts today's SEM174. They are not known-failure marks.

## Found, pre-existing, not changed here

A library export with a mixed published disposition `Returned|Committed(Eat)` fails bundle
verification when imported: `BKI201 invalid callable contract`. Routed to TOTAL-VERIFY (TV-12b).
