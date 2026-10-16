# Sprint 1 truth and proposal reconciliation

This is the T1.9/T1.10 evidence map for the provisional integration candidate.
The root authorized these compiler-free canonical edits after clean checkpoint
`454682998bcebe934c359b2778e9cfe0be2764f8`, actual tree
`10436d0709e9d22252ab2fd667c6af17bcd54220`. They describe settled, narrowly
executed behavior; they do not qualify the whole sprint. Final authoritative
refresh, truth/check, affected execution, independent review and S3 remain
post-PERF-PARALLEL-001. Lane C, CONTEXT and `nextGoal` advancement remain
pending actual Sprint 1 completion.

## Executed source identities

| Evidence | Original executable source / actual Git tree | Count / evidence boundary |
| --- | --- | --- |
| [I1](i1-results.json) | `622f2baf76a01e35a99941799eaae9833978e7de` / `96b6b46b0eb1575344a7a069f234a7d2db87d713` | Actual146/146, zero failed/skipped, including eight production experiments. Whole TRX/log/phase files and before/after identities retained. |
| [I2](i2-results.json) | `654cec7b685df1b019c53a562a70fd961446237b` / `55a491f3a1c44eb7ddeae967e56a2068263316e7` | Actual40/40, zero failed/skipped, including four truth, seven CallableIdentity, nine C28 and three historical integrity rows. No explicit before-image recapture. |

Both were authorized ordinary builds and focused interactions under Production,
with both parity capture flags unset. Global source/image/driver/input tuples
matched before/after. The loaded compiler IL SHA-256 was
`25d6ea2169b6fd94f780592a237c752202411848e773bed0bb99b91740609b15`;
driver `ce2c9efe4f401946cf152f78042470831a205c310dc21d71154219e21fdc10d1`.
I1 test assembly was
`660620dd32d8fbf8d7e43658626de7535145e09c3e4d8d0ab2a41f00c3cdd1f0`;
I2 test assembly was
`250d86bc7324e730b6f47a5ed2ec44eb97dd4ff710d4698195cf7f017df77f21`.
I2's separate selected CLI compiler/host and each complete route's identities
remain in its manifest; the loaded IL is not substituted for those images.
Whole TRX SHA-256s are I1
`d04158224d76f0309dfa997eb4f645e219dd713c84b3766f737065f11bf3ea04`
and I2 `b3920cb448487258f4b5ab1479833954dfb6a30b58460e0364299cc09dcbf602`.
Documentation commits do not repin these executions to their newer tree.

Native outcomes here are Windows under ordinary storage policy, before ORACLE
integration. Passing tests do not close C05/C20 unsafe reachability, C33,
suspected Join(a), MIR051 or CENSUS's independent failed replay. BR25/26/27's
raw classes, failed-run counts and strict publication adapter remain required.

## BA13 fixed-array index effects

[Arrays](../../../language/arrays.md#indexing-mutation-and-ownership) now states
that a compile-time constant proven within a fixed array's `[0,N)` makes the
element projection panic-free in the effect table. Receiver/index/value
evaluation keeps its own effects. Runtime indices remain may-Panic and produce
SEM168 where a panic-free action is required; this is not a blanket runtime
index rejection or a static-extent claim for Span.

I2 passed these exact TRX rows:

- `Buk.Tests.BorrowBaselineContractTests.truth repair native shapes execute on this provisional source(path: "run/borrow-precision/constant-index-defer.buk")`: native42, with the in-range access inside defer.
- `Buk.Tests.BorrowBaselineContractTests.truth repair native shapes execute on this provisional source(path: "fail/memory-safety/capture-demand-defer-element-wr"···)`: the complete input is `fail/memory-safety/capture-demand-defer-element-write-runtime-index.buk`, rejected with SEM168 at the deferred runtime-index write.

The second display name is authentically truncated by the runner; it is retained
verbatim rather than fabricated as a full TRX name. The constant out-of-range
diagnostic rule was already canonical and is unchanged.

## Aggregate storage reclaim

Only the stale aggregate-leak blocker is removed from
`lang.storage-reclaim-system-allocation` in
[the language ledger](../../../status/language-capabilities.json). Its existing
`validated` state, phase, owner, dependency and every old evidence ID are
unchanged. [EDGE-RECLAIM-001](../../slices/EDGE-RECLAIM-001.md) Part 1 records
that the original aggregate argument bug was double reclaim, repaired in R6
`0928f2f7`, rather than the stale leak description.

| New evidence ID | Exact I2 passing TRX name | Bounded result |
| --- | --- | --- |
| BORROWBASELINE001.aggregate-temporary-argument-windows | `Buk.Tests.BorrowBaselineContractTests.truth repair native shapes execute on this provisional source(path: "run/edge-reclaim/aggregate-temporary-argument.buk")` | Native42; a temporary aggregate containing a moved List reaches its Take receiver, with the runtime storage-balance trap not firing. |
| BORROWBASELINE001.aggregate-local-dropped-windows | `Buk.Tests.BorrowBaselineContractTests.truth repair native shapes execute on this provisional source(path: "run/edge-reclaim/aggregate-local-dropped.buk")` | Native42; local field-wise reclaim and a local aggregate moved to a Take receiver, with the storage-balance trap not firing. |

These shapes do not prove general partial-field movement, MustDrop semantic
cleanup, all exit paths or another target. Exactly these two additions have a
candidate [harness truth-claim mapping](evidence-claims.json), using the exact
passing test names above. It is prepared input for the eventual attestation;
only matching final S3 results can clear the strict truth-evidence gate. It is
not a review, receipt or state promotion.

## Completed EL1 callable identity

[Borrowing](../../../language/borrowing.md) now describes the delivered
[CALLABLE-IDENTITY-EL1-001](../../slices/CALLABLE-IDENTITY-EL1-001.md) scope:
equivalent completed implied/explicit readings have one type and `.bki` key,
including invariant positions, order-independent cycles and substitution.
Narrower stated facts remain distinct. Missing rule-3 readings retain
spelling-based identity and SEM357; completion invents no public borrow source.

I2 passed all seven exact names, each prefixed `Buk.Tests.CallableIdentityTests.`:

- `a substituted generic callable is the concrete spelling from source and source-free`
- `a callable over a by-value cycle has one identity in every declaration order`
- `a callable over a cycle through Box has one identity in every declaration order`
- `an implied and explicit alias pair over a cycle has one identity in every order`
- `a narrower stated callable reading keeps a distinct bki key`
- `a non-generic exported implied alias is the explicit alias in an invariant position on both paths`
- `a provisional callable identity is unsettled until reconciliation merges its spellings`

The adjacent stale RE6 mutable-adoption sentence is also reconciled with EL1:
known-body mutable locals adopt the contract as their type, same-contract
reassignment preserves it, and a different contract is SEM025. This is supported
by the following **historical**, independently retained PERF-IDENTITY TRX rows,
read directly from its archive without execution or a new receipt:

| Exact historical passing name | Execution ID |
| --- | --- |
| `Buk.Tests.CorpusTests3.corpus case(path: "run/relations/el1-callable-mutable-local-adopted.b"···)` | `4bafad0a-bb30-488f-b543-ca60e53db3e1` |
| `Buk.Tests.CorpusTests4.corpus case(path: "run/relations/el1-callable-var-adopts-change-closu"···)` | `2bf9ae07-0c51-40d9-be9b-0dfb8625f85f` |
| `Buk.Tests.CorpusTests1.corpus case(path: "fail/relations/el1-callable-var-adopted-other-cont"···)` | `742f55af-4af5-4336-8358-a3e1f7dcf874` |

Their original source/tree and bound TRX hash are the PERF-IDENTITY tuple below.
They are not fresh I2 mutable-adoption executions and provide no current S3
clearance. Original completed-reading and adoption contracts remain unchanged.

## Point liveness and C28

The borrowing paragraph now matches
[baseline fixed-point semantics](../../../compiler/borrow-solver.md#baseline-fixed-point-semantics):
edge-sensitive point may-liveness over reachable edges/kills/backedges with
conservative joins, without general branch-predicate or presence correlation.
I1 passed `Buk.Tests.BorrowRelationTests.NLL ends a shared loan at its last use across a loop`.
I2 passed all nine instances of
`Buk.Tests.BorrowBaselineContractTests.C28 source probes retain today's corpus verdict`:

| Input under `tests/corpus/` | Actual outcome retained |
| --- | --- |
| `run/borrow-baseline/conditional-reborrow-ended.buk` | Native42 |
| `run/borrow-baseline/conditional-reborrow-disjoint.buk` | Native42 |
| `run/borrow-baseline/conditional-reborrow-loop-ended.buk` | Native42 |
| `run/borrow-baseline/get-or-insert-found.buk` | Native42 |
| `run/borrow-baseline/get-or-insert-missing.buk` | Native42 |
| `run/borrow-baseline/get-or-insert-option-join.buk` | Native42 |
| `fail/borrow-baseline/conditional-reborrow-live.buk` | SEM202; complete human/CLI/service capture executed in I2 |
| `fail/borrow-baseline/get-or-insert-live-view-write.buk` | SEM202; complete human/CLI/service capture executed in I2 |
| `fail/borrow-baseline/conditional-reborrow-loop-carried.buk` | Earlier SEM123; complete routes retained, intended unsafe backedge predicate unresolved |

[I2 results](i2-results.json) preserve exact runner display names, source hashes,
and the three complete negative captures. Six passing native shapes and these
three source rejections cannot establish a whole conditional/get-or-insert/
lending-filter/path-correlation promise.

## MS003 receipt ancestry

MEMORY-SAFETY-003 and its VIEW-WRITE, VIEW-TOKEN-EDGE and
RELATION-INFER-REASSIGN members already have landed statuses through PR66.
The [member truth inputs](../borrow-baseline-contracts-001/truth-inputs.md)
and [historical envelopes](../borrow-baseline-contracts-001/evidence/historical-receipts.json)
retain the actual limits. No status is resurrected or fresh receipt asserted.

All three later authentic `stdlib-core` S3 receipts have ten passed steps and
contain corrected MS003 checkpoint
`10d30fea383d30782fb396df34e69bedaab53c70`; their recorded read-only
`git merge-base --is-ancestor` commands each exited zero:

| Receipt owner | Original source / actual Git tree | Actual test counts | Bound whole TRX SHA-256 |
| --- | --- | --- | --- |
| PERF-PRODUCTS-001 | `f5ba531039805ee6c97c8505513053535b093607` / `2f0572ac55ce8987e7abacdc4e842b349035af06` | 9441/9441, zero failed/skipped | `0f45e37ea42cb4b74abe68c5c0da956b9a662552e62dd6e3cc3747f677cfd473` |
| PERF-VERIFY-001 | `2f25b663659bd9cbf9e3bcc96c5d277968ca7d59` / `f436fe5a329e735ffd9c7526689076f6e44f4d1e` | 10789/10789, zero failed/skipped | `4a5a658d29028baabc20d850ad26514645290e60c29a5857cab38592865a7fa1` |
| PERF-IDENTITY-001 | `a0be1b5c01eb86037b26433b912cb4c9291f2c4c` / `98149b27125db985f8eab261abde1830f2fa5d46` | 11067/11067, zero failed/skipped | `8ad62b6d4d234f5f89e7ba7fb74155b18327308bbb1c2dc124fc4761d7c2748e` |

I2 passed three exact instances of
`Buk.Tests.BorrowBaselineContractTests.historical receipt and TRX preserve authentic bytes and original counts`,
with `owner: "perf-products-001"`, `owner: "perf-verify-001"` and
`owner: "perf-identity-001"`. The envelopes pin the expanded receipt SHA-256s
`30139e112bb862839ab369a56f76476fb8dddbb41e44b9ffe8f534b4e045cf7f`,
`a8d5a4e4c3924b7ff9c5961c7c0a577fb6adceb522d21c0cc25e940868d073a1`
and `d2cdc5cf2559c629208bb014ac86cea49172b8907d2206d199e838c626a50734`,
respectively, plus archive hashes and byte lengths. Those tests establish
retained byte/count integrity, not receipt re-admission by current tools.
PERF-IDENTITY covers exact `a0be1b5c`, not its later one-shot fix or merged tree.

MS003's own original S3 remained failed, **7777/7779 with two failures** and no
passing receipt. Its [execution history](../memory-safety-003/execution-history.json)
preserves original TRX SHA-256
`89e8cd0ecfd46db44727928b98e5b65ffa22d8c0f9ad9289e27dacbc90a56ec1`;
the original private bytes are unavailable and have not been reconstructed.
The synthetic-origin diagnostic-location and MutView storage-slot test failures
remain historical failures. vt06/DQ-05 clarity and rr23/PP-04 precision remain
with their diagnostic/witness and precision owners. Later ancestry evidence
supplies neither current compiler/toolchain/review hashes nor broad checker
qualification.

## T1.10 proposal provenance

The exactly-three original CONTRACT inputs remain byte-preserved at INT's
ignored handoff path `.buk/borrow-baseline-integration/private/proposed-decision-inputs.md`,
SHA-256 `e745edd3d74a0c885304fe6fc1534cbe0a71d51298683f9032cd6df00e9241d0`.
Their local draft IDs were unreserved. Canonical reconciliation now publishes
exactly three unique public rows in
[the decision log](../../../development/decision-log.md#2026-10-13-sprint-1-ownership-proposals-borrow-baseline-001):

| Original draft | Public proposed ID / member | Canonical basis / unresolved boundary |
| --- | --- | --- |
| BORROW-RECLAIMED-DISPOSITION | BB1 / [FALLIBLE-TAKE-RECLAIM-001](../../slices/FALLIBLE-TAKE-RECLAIM-001.md) | K58/CE1 explicit statement-end storage discard; every-failure-edge ownership law; independent summary/projection verification. New wire disposition requires owner ratification; suspected mixed-path Join(a) is not cleared. |
| BORROW-PARTIAL-REMAINDER-RECLAIM | BB2 / [PARTIAL-MOVE-RECLAIM-001](../../slices/PARTIAL-MOVE-RECLAIM-001.md) | Storage versus semantic cleanup, whole transfer/Change restoration and consuming patterns. New partial state/remainder reclaim is narrowly obligation-free; general semantic/custom cleanup is not settled. |
| BORROW-GENERIC-PANIC-DESIGN-GATE | BB3 / [GENERIC-PANIC-EDGE-001](../../slices/GENERIC-PANIC-EDGE-001.md) | Existing BF-G3 permission plus GC4/BA12/MP1 definition/signature laws. Historical unbounded panic-free MustDrop acceptance conflicts with the canonical rule; conservative reconciliation is recommended, owner choice remains explicit. |

Each member links its row and every row has options, a recommended default,
blocked member and **proposed — explicit owner ratification required; never
auto-ratifies** status. No proposal is ratified, no dependent implementation
starts here, and no historical generic Pass/Drop verdict is inferred or repinned.
T1.10's publication work is implemented; presentation at Sprint 1 landing and
owner ratification remain pending. T1.9 remains incomplete until authentic
post-performance truth/final evidence and actual sprint completion.

BR37 current checkpoint: reviewed gzip Oracle actually adopted through b48d80a4 and exact aced6876 custody. [Consumer source repair](consumer-repairs-001.md) is implemented but UNEXECUTED; no new qualification or repinned old tuple. Local delivery verified, remote delivery/final readiness pending. Final review requires five distinct surfaces, including dedicated SOLVER and CONTRACT. Current-only pin reconciliation and every heavy command await the separate serialized GO.

## Post-performance execution of the T1.9 repairs (Claude INT-B2)

The repairs above cite I1/I2 runs on the pre-performance tree. The same evidence was re-executed on
the merged tree (origin/main `ef13ad251` merged at `a50af0923`, current head). The old tuples stay as
written; these rows add current execution and change no capability state.

| Repair | Current evidence (TRX, counted) | Result |
| --- | --- | --- |
| BA13 fixed-array index effects | `BorrowBaselineContract|BorrowBaselineCapture|CallableIdentity` 49/49, TRX `.buk/test-results/225af755…`: "truth repair native shapes …" `constant-index-defer` and `capture-demand-defer-element-wr…` (runtime index) | passed: native42 and the SEM168 rejection, as stated |
| Aggregate storage reclaim (`BORROWBASELINE001.aggregate-*-windows`) | same TRX: `aggregate-local-dropped`, `aggregate-temporary-argument` | passed |
| Completed EL1 callable identity | corpus-wide 4829/4829, TRX `.buk/test-results/5f6d9713…`: 19 `el1-callable*` cases; CallableIdentity in the 49/49 | passed, under the oracle |
| Point liveness and C28 | corpus-wide TRX: 5 `conditional-reborrow*` and 4 `get-or-insert*` cases; C28 rows in BorrowBaselineContract | passed (native42 / SEM202 / SEM123 as tabled) |
| MS003 receipt ancestry | documentary: historical receipts only, not re-executable | unchanged |
| T1.10 proposals | BB1–BB3 stay proposed, owner-only | unchanged |

The status ledgers need no further change. No capability `state` moved in Sprint 1, and the only
ledger edit (the stale aggregate blocker) keeps its evidence IDs, which pass on the merged tree.
