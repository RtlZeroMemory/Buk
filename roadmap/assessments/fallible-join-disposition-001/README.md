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

## Change

- `FunctionSummaries.analyzeParameter` (binder owner): `movesIntoLocal` recognises any local
  declaration, assignment or field assignment whose value stores the owner, through `storesOwner`.
  The owner may be stored as itself, or as a struct or tuple field, case payload, fixed-array
  element, pack, match arm value or block tail. A call argument is not stored; it is that call's
  disposition. Such a path publishes no disposition, which the existing check reports as SEM174.
  This is the ERA1 FR2 R2-4 rule, extended from the bare forms to every stored form.
- `HirCallContracts.analyzeDisposition` (independent verifier): the same rule is derived on HIR, so
  HIR049 refuses a published disposition for such a body. This strengthens the verifier; no check
  is weakened.

## Evidence

- **Regression before the fix.** The source was reverted with the new tests kept. Of 25 tests in
  TRX `.buk/test-results/cee6e947416340cc9266129b3d2eb8c3`, 10 failed:
  - the 7 SEM174 theory rows;
  - the forged-HIR case, which verified;
  - the source-free case, whose library published;
  - the corpus fail case.
- **After the first fix (`bb0febd43`):**
  - focused selection 20/20, TRX `3a39120139624f748239158caf793b9b`;
  - corpus selection 5/5, TRX `7c16d9bd5a3b418784e4676c2ff19962`;
  - corpus, borrow-matrix sample and `Slice=architecture` 5027/5027, TRX
    `3bf19e102a0e4037bd5690226e201e2a`.
- **Final candidate (`6b224f35c`).** The stored-owner predicate is exhaustive in the binder and
  in HIR, because FactProducerGateTests refuses a new catch-all over IR forms. Closure captures,
  catch handlers and attempt operands now count as stored values. The spellings tried for those
  forms are already rejected for other reasons (SEM169 for a catch handler that conditionally
  consumes; SEM227 for a repeatable callback that takes its environment).
  - Corpus, borrow-matrix sample, `Slice=architecture`, MustDropUseTests and the source-free case
    passed 5185/5185, TRX `3f16b262a8744221b18980ca60575c59`. By class: corpus 4803, sample 4
    shards, MustDropUseTests 157, CapsuleDispatchTests 1, architecture and others 220.
  - `check` PASS.
  - Std grants (strict numeric policy over lib) PASS.
  - Dogfood bsum, Rift and Weave build PASS (`grants -Manifest`).
- **`test -Affected`.** It cannot narrow against `ef13ad251`: the merged Sprint 1 tree adds
  fixtures under `tests/fixtures/borrow-baseline/` and `tests/fixtures/runtime-oracle/` without
  affinity rules. This slice's own delta is the two owners, `MustDropUseTests`,
  `CapsuleDispatchTests` and two corpus cases, all covered by the selections above.

## Flip list

| Program | Base | After | Disposition |
| --- | --- | --- | --- |
| The 7 accepting Join(a) reconstructions and the field-store and case-payload shapes | accepted, false `Committed(Eat)` | SEM174 | the defect's own shape |
| `if v == 1 { Eat(take l); fail A.X; } let h = Holder { L: take l }; return h;` (`.buk/fjd/src/agg-local-nofail-after.buk`) | accepted, exit 42 | SEM174 | sound: no failure edge follows the store and every failure edge commits. The binder's rule is path-insensitive, as R2-4 already is for `_ = l; return 0;` (SEM174 at base, verified). Census false-rejection row, owner FALLIBLE-TAKE-RECLAIM-001 / BB1 (path-sensitive disposition precision). |

## Found, pre-existing, not changed here

A library export with a mixed published disposition `Returned|Committed(Eat)` fails bundle
verification when imported, at base and after the fix:

```buk
export func Reject(v: i32, take l: List[i32]): i32 fails Rejected
{ if v == 0 { Eat(take l); return 0; } fail Rejected { L: take l }; }
```

The import gives `infrastructure: VerificationFailed "BKI201 invalid callable contract: Reject"`
(exit 2). Committed-only and Returned-only exports admit. Reported to the coordinator; the
source-free test uses the single-disposition twins.
