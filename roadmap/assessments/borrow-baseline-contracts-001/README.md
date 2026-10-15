# Borrow baseline contract evidence

This is the assessment for [BORROW-BASELINE-CONTRACTS-001](../../slices/BORROW-BASELINE-CONTRACTS-001.md),
member of parent [BORROW-BASELINE-001](../../slices/BORROW-BASELINE-001.md).
Fetched base commit is `f542889c50698bcf42873b74bb2dd5ba39918eeb`, actual tree
`c01502c169d941a9742deec307f39015dfa36c8f`. The member's observations were taken
before PERF-PARALLEL-001 landed; the Sprint 1 integration re-executed them on the
merged tree (`roadmap/assessments/borrow-baseline-integration-001/`), which owns
the final evidence. The human-route goldens are Windows-only (they carry the
`src\main.buk` separator; see `normalization` in the fixtures). The test name
"truth repair native shapes execute on this provisional source" keeps its
original wording because historical TRX bindings (`claims.json`,
`consumer-records.json` and the census member evidence) name it as executed.

The registered [contract tests](../../../tests/Buk.Tests/BorrowBaselineContractTests.fs)
reuse Corpus staging/grants, actual CLI diagnostics and the existing service DTO
and renderer. [Fixture identities](diagnostics/fixtures.json) retain exact source
bytes, package members, routes and normalization. No compiler verdict changes.

| Assignment | Current disposition | Evidence / remaining obligation |
| --- | --- | --- |
| CM06 SEM202/349/351/354/356/410 | Nine deterministic captures and nine checked comparisons passed provisionally; seven deliberate drift mutations and full-package input integrity passed | [L4 capture](evidence/l4/capture.json) and [L7 comparison](evidence/l7/comparison.json) retain complete cascades, order, ranges, labels/advice and DTO label loss; tests cannot update the 27 inspected tracked files |
| CM07 C28 probes | Six native 42 acceptances, two exact SEM202 rejections, one earlier SEM123 binding rejection | [Safety/twin matrix](probes.md), [original L7](evidence/l7/comparison.json), [one-case recheck](evidence/l7-delta/result.json); intended unsafe borrow-backedge reach remains unresolved because SEM123 pre-empts it |
| CM08 BA13 | Constant-index native 42 and runtime-index SEM168 assertion passed provisionally | [L4 capture](evidence/l4/capture.json); runtime indices keep may-Panic; INT publishes only the bounded effect-table rule with final evidence |
| CM09 EDGE-RECLAIM | Both exact aggregate native 42/storage-balance shapes passed provisionally | [L4 capture](evidence/l4/capture.json); remove only disproven aggregate-leak blocker through INT |
| CM10 MS003 | Failed own S3 gap and three authentic later receipts/TRXs retained; three integrity tests passed provisionally | [Original envelopes](evidence/historical-receipts.json), [L7](evidence/l7/comparison.json). No retroactive replacement or current receipt clearance |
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

L7's bounded selection at `adf014e8fb251ad3aa7e61cb5a1daea33fd31937`, tree
`cb0a1d2a13ffb458b02799feaf8fea69862b06da`, executed 29/28 passed/1 failed,
zero skipped. The sole mismatch was a bootstrap SEM202 expectation against the
actual earlier SEM123. The exact observed SEM123 @13:5 header and complete
negative route capture passed a one-case recheck at
`fde60248f5d27445511193b4c2e1b8f1e15b83f1`, tree
`25a6c6bb22cb2a02c6b67ca935317cb750f72d2d`: 1/1 passed, zero failed/skipped.
No previous successful selection was repeated. The new test assembly hash is
bound only to that later recheck; older evidence retains its original images.

The original L7 global wrapper misnamed the `bukc.exe` client hash as its CLI
apphost. It remains unchanged and nonqualifying for CLI. All nine authentic
comparison request records separately pin the real selected `bukc-host.exe`,
loaded IL/ReadyToRun compiler, test/driver, Production policy and source tree
before/after. The one-case recheck correctly distinguishes client and host.
Final integration still replays affected evidence after the performance landing.

Provisional member [check](evidence/check/result.json) passed at
`442a0e8c784a8ea367c7a922987041d2e4875fb2`, tree
`94a2f71a8e7d17b5e103c0838b57ec4549b2444a`, with matching before/after images.
Its 33 ArchitectureGate tests passed, with zero failed/skipped; truth, formatting,
ordinary build, architecture, ten locks, scalars and diff checks also passed.
The only following edits retain that result and mark this provisional member
ready for integration. No executable source or expected diagnostic changed.

Reviewer entry points are the [member spec](../../slices/BORROW-BASELINE-CONTRACTS-001.md),
[contract tests](../../../tests/Buk.Tests/BorrowBaselineContractTests.fs),
[fixture and package identities](diagnostics/fixtures.json),
[C28 safety/twin matrix](probes.md), [claim/test mappings](claims.json),
[route/identity consumer records](consumer-records.json) and
[bounded truth inputs](truth-inputs.md). The three owner-ratification drafts
remain private inputs to INT. Historical failed attempts, earlier owner gates
and missing evidence stay visible; this readiness is not a final baseline or PR.
