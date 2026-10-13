# Borrow baseline contract evidence — provisional

This is the assessment for [BORROW-BASELINE-CONTRACTS-001](../../slices/BORROW-BASELINE-CONTRACTS-001.md),
member of parent [BORROW-BASELINE-001](../../slices/BORROW-BASELINE-001.md).
Fetched base commit is `f542889c50698bcf42873b74bb2dd5ba39918eeb`, actual tree
`c01502c169d941a9742deec307f39015dfa36c8f`. Source changes and observations are
provisional. PERF-PARALLEL-001 landing and refresh remain prerequisites for any
final baseline, measurements, ready PR, review clearance or S3.

The registered [contract tests](../../../tests/Buk.Tests/BorrowBaselineContractTests.fs)
reuse Corpus staging/grants, actual CLI diagnostics and the existing service DTO
and renderer. [Fixture identities](diagnostics/fixtures.json) retain exact source
bytes, package members, routes and normalization. No compiler verdict changes.

| Assignment | Current disposition | Evidence / remaining obligation |
| --- | --- | --- |
| CM06 SEM202/349/351/354/356/410 | Nine deterministic capture tests passed provisionally; 27 inspected before-images installed | [L4 capture](evidence/l4/capture.json) retains complete cascades, order, ranges, labels/advice and DTO label loss; checked comparison/drift qualification pending |
| CM07 C28 probes | Nine original fixtures failed syntax; reserved identifiers corrected coherently | Original failures retained; no current borrow classification. Repaired native/rejection execution pending; safe rejection remains census-open |
| CM08 BA13 | Constant-index native 42 and runtime-index SEM168 assertion passed provisionally | [L4 capture](evidence/l4/capture.json); runtime indices keep may-Panic; INT publishes only the bounded effect-table rule with final evidence |
| CM09 EDGE-RECLAIM | Both exact aggregate native 42/storage-balance shapes passed provisionally | [L4 capture](evidence/l4/capture.json); remove only disproven aggregate-leak blocker through INT |
| CM10 MS003 | Failed own S3 gap and three authentic later receipts/TRXs retained | [Original envelopes](evidence/historical-receipts.json); integrity tests pending. No retroactive replacement or current receipt clearance |
| CM11 EL1 / liveness | Seven existing CallableIdentity tests passed provisionally | [L4 capture](evidence/l4/capture.json); completed-reading scope only, missing rule 3 retains spelling identity; no general path/presence-correlation claim |
| CM12 Reclaimed | Private three-option draft supplied to INT | Conservative narrow schema recommendation; production remains current; explicit owner ratification required |
| CM13 partial-owner remainder | Private three-option draft supplied to INT | Obligation-free field-wise remainder only; existing whole-owner rule remains current; explicit owner ratification required |
| CM14 generic-Panic | Private three-option draft supplied to INT | Preserve BF-G3 `requires T: MustDrop` permission and reconcile member drift; explicit owner ratification required |

Every row retains post-performance re-anchor, final affected evidence, independent
review and S3 as open. Compiler defects found by probes are reported before any
semantic change. C33 remains contract-unsound; C05/C20 are SOLVER-owned unresolved
reach experiments and are not closed by this member.

Native behavioral cells are Windows only. Compilation/diagnostic snapshots make
no native, cleanup, source-free or broad checker qualification claim by themselves.

L4 executed the exact mixed selection recorded in its metadata at commit
`3bfc1db32000b9453225371cc53ba581c7166a95`, actual tree
`1418ec93c202654fd0dc688338a47370c8d59773`: 29 attempted, 20 passed,
9 failed, zero skipped. Before/after compiler/test/driver identities agree.
The nine failures are authored-fixture syntax errors from using reserved `view`
as an identifier, not C28 borrow diagnoses. Original raw TRX, commands/logs and
route captures remain portable under `evidence/l4/raw`; original hashes survive
Git normalization. The correction and installed goldens do not repin that run.

The first ordinary initialization build failed on an unparenthesized chained
JSON receiver, and the second on ambiguous chained JSON-node index syntax.
Both owning fixture expressions were corrected before the third ordinary build
passed with zero warnings/errors. Format/build attempts are retained alongside
the original focus result. No explicit Full build or performance claim was made.
