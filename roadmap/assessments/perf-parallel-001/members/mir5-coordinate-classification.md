# MIR5 source-coordinate classification checkpoint

S5-R46 accepts the metadata attribution below. It is not passing golden parity,
total stable reuse, whole-member readiness or publication evidence. Final INT
owns the one consolidated identity/source-coordinate golden update.

The exact baseline is `bbc289efb2caae689d5dbcf1d59014f8ad75dfe5`; the guarded
candidate is `ee5e0939209e3133a0022c9a4b661a4c817e4ee5`. Each capture restored
**all src and tests** to that commit, then applied only the same ignored
MirRenumbering capture hook. Production source diffs were empty. Original
assertions and complete authority/body hashes stayed controlling. Both exact
captures executed one original assertion and failed it, without skips:
baseline TRX `2f8f6b005d3544609df73fef96c52803`, candidate
`74f893a39147447cb90dbeba39fc7a37`. No pass is inferred.

All 515 rows match by name. Complete hashes change in 415 rows; 100 remain
unchanged. Missing, added, unmatched, unscoped and other-field differences are
zero. Every baseline complete/ranked hash matches the accepted `c0b2beb0`
function-key metadata capture. Each changed complete rank text adds exactly
``UncheckedMir.SourceCoordinates=FSharpMap`2()`` and changes no other field.
These one-shot rows intentionally have empty descriptor maps under S5-R29/R31.
The [per-row hashes](mir5-coordinate-hashes.json) retain all 515 old/new complete
authority/body and bare-body hashes, plus both full comparison results.

| Family | Rows | Changed |
| --- | --- | --- |
| sealed-phase | 5 | 5 |
| t1-4 | 50 | 50 |
| t1-5 | 20 | 20 |
| t1-6 | 50 | 50 |
| t3-2 | 122 | 122 |
| t3-3 | 168 | 168 |
| t3-7 | 100 | 0 |

Full ignored evidence is `.buk/perf/mir5-g5-classification/`: provenance,
source/test/assembly manifests, compiler images, exact hook, rank texts,
complete field diffs and original failures. Hook SHA-256 is
`e77d7b497df2c1e59fafc00b3487664248619646b0272f6f850d300227faadbc`;
test source SHA-256 is `e0f443808957a1e10e5e6fe1c4a267d1fe2dd2e3420c0c473d4b96463173419a`.
R2R input identities are `82f9fb46cb2fef5725ed350062cda1024744691386ce08671194e766ad33bf68`
and `6746c57bd297f006c9f916e8ecfc0c6a8d7f5e26c9942fc74db480cdc29f3757`.
The earlier doc-edited capture is INVALID and preserved separately in
`.buk/perf/mir5-g5-classification-invalid-doc-edit/`.

Guard focus passes 60/60. Broader neighbors execute 733, pass 732 and expose one
Query fixture comparing different executor modes. Its fresh oracle now starts
with a genuinely empty retained executor; full fingerprints/work/bytes and
capacity/retry/revert/rejection assertions remain. Query/body/one-shot neighbors
pass 106/106; the final explicit zero-initial-hit and demanded=bound assertions
pass 1/1. The [matrix](mir5.md) records exact TRXs and the final owning check.
