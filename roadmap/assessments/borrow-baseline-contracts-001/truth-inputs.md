# Truth repair inputs for INT

These are bounded publication inputs, not canonical truth edits or qualification.
The parent owns final integration evidence and lane advancement.

| Claim | Settled scope and owner | Current execution / publication boundary |
| --- | --- | --- |
| BA13 / C18 | [Arrays](../../../language/arrays.md), checked index: a compile-time constant in `[0,N)` is panic-free; outside the extent diagnoses; a runtime index retains may-Panic | `run/borrow-precision/constant-index-defer.buk` executes 42. Pair `fail/memory-safety/capture-demand-defer-element-write-runtime-index.buk` (SEM168). Add only this precise effect-table rule |
| EDGE-RECLAIM / C30 | [EDGE-RECLAIM](../../slices/EDGE-RECLAIM-001.md), Part 1: original aggregate bug was double reclaim, repaired in R6 `0928f2f7`, with ordinary field-wise aggregate reclaim | `run/edge-reclaim/aggregate-temporary-argument.buk` and `aggregate-local-dropped.buk` observe native 42 and the storage balance trap. Remove only the stale aggregate-leak blocker from `lang.storage-reclaim-system-allocation`; preserve other limits |
| MS003 / C29 | [MS003](../../slices/MEMORY-SAFETY-003.md) and VIEW-WRITE, VIEW-TOKEN-EDGE, RELATION-INFER-REASSIGN landed through PR66 | Its own S3 failed 7,777/7,779 with two failures and no passing receipt. Later exact authentic S3 receipts contained corrected checkpoint `10d30fea`, and supplement its historical execution only |
| EL1 / C28 | [CALLABLE-IDENTITY-EL1](../../slices/CALLABLE-IDENTITY-EL1-001.md) delivered completed-reading identity at every funnel with PR69 | Equivalent completed readings in invariant positions are equal; narrower explicit facts remain distinct. Missing reading (rule 3) retains spelling-based identity and SEM357. No capability promotion or broader first-class contract claim |
| Point liveness / C28 | [Borrowing](../../../language/borrowing.md), Branch and loop liveness: point may-liveness propagates through CFG edges, kills and backedges | Restate exactly this scope. The old conditional/get-or-insert/filter paragraph overclaims path correlation. C28 fixture outcomes qualify only their named shapes, never the whole paragraph |

Authentic original receipts and complete raw TRXs are retained as gzip archives
under [history](evidence/historical-receipts.json). Each envelope pins archive and
expanded byte hashes, exact original base/commit/tree, counts, ten passed steps,
bound TRX hash and read-only ancestry command/exit. Hash/count/required native-row
tests re-open those retained bytes. They do not rerun the receipt verifier or
certify reuse with current tools, compiler, review hashes or source tree.
PERF-IDENTITY's receipt covers `a0be1b5c`, not its later one-shot fix or merged
candidate. PERF-REDUNDANT GT1 and ERA1 pre-checks had no applicable receipt and
are excluded.

The failed MS003 original run remains in its tracked [execution history](../memory-safety-003/execution-history.json),
raw path `.buk/test-results/6071d600752240bf9d6dcd87126dd27d/k3nig_NULLPTRXDE_2026-10-07_16_06_37_net10.0.trx`,
SHA256 `89e8cd0ecfd46db44727928b98e5b65ffa22d8c0f9ad9289e27dacbc90a56ec1`.
The original bytes are unavailable at the inspected old private worktree path;
that gap remains explicit. The two failures were
`CompilerPrimitiveInventoryTests.the synthetic origin is never a diagnostic location`
and `BindingHirTests.HIR keeps MutView field reads projected and authenticates their storage slot`.
The later bounded fixes do not change the historical failed result.

Retain all [MS003 assessment](../memory-safety-003/manifest.md) remainders:
vt06 / DQ-05 escape clarity belongs to DIAG-003 and borrow-witness work; rr23 /
PP-04 descriptor dependency precision stays with the precision member; source
origin and Take-owner corrections preserve independent HIR/MIR admission. The
three member landed statuses are already recorded; no status resurrection,
blanket qualified checker claim or nextGoal advancement occurs here.

Final evidence IDs need exact passing test-name mappings in INT's attested
`evidenceClaims`, with current source tree/assembly/report identities. Historical
shard names are not copied into current claims. Post-performance refresh remains
mandatory before canonical wording, lane C, CONTEXT or `nextGoal` moves.
