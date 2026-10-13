# Distinct seed golden ownership

`historicalRelationInput` retains the historical random algorithm used by
t3-7 and the DS1 order-free t4-4 contract. Both fixture files are byte-identical
to fetched base f542889c and passed their existing tests in the 146/146 focus.
Their SHA-256 values are respectively
`d3dcb707e0c8de56d1e42a55a24238d0b5377fe46e0962bd4419dadd67386c51` and
`841b5586f1ad8dcfda2ec2be9f3e06710722c1ec93394fc3b04ece1d88bff831`.

The new `relationInput` is a deliberate T1.5 input-contract replacement for
the every-live-field test only. `borrow-baseline-live.json`, SHA-256
`2cc6aa1e5e29e526e4e59c16cbca9591de6604c916410bc1acb9c2da661f5fd3`,
has a seed-contract note and 100 historical solution hashes. This delta is not a
DS1 ordering-only claim. The exact owning algorithm source hash at qualified
execution is `530dd2df7637fb567405a1964dad36942944c81265420cb020d662ea4518a51f`.

Initial capture ran one selected method, wrote an ignored local artifact
using only BUK_BORROW_BASELINE_PARITY_CAPTURE, and copied it into the new
fixture between runs. Capture was unset before ordinary checks. The original
capture image tuple was not saved, so its 1/1 receipt is historical only.
The ordinary committed-fixture replay at c019911a (exact tree/images in
evidence/focus-before.json) passed the 100 seeds, 1,900 sensitivities and
historical fixtures; that replay is the qualifying provisional evidence.

## SSR1 completeness correction

The [original source consultation](../borrow-baseline-integration-001/evidence/solver-repairs-001/solver-source-a269bfef-consultation-original.md)
found that the new baseline's nested whole-list `%A` encoder omits the last 18
of its actual 118 LiveLoans rows. The named structural assertions still establish
the original 1,900 semantic deltas; the old hashes do not establish complete
solution coverage. The original golden and algorithm are retained in the
[original retention manifest](../borrow-baseline-integration-001/solver-repair-original-retention.json).

The integration encoder now emits counted atomic rows for all three loan-state
lists, witnesses and errors, plus telemetry. A truncated atomic value refuses
encoding outside the solver-budget handler. Authored regressions cover
99/100/101/118 rows, every collection tail, every solution field and telemetry
scalar, and truncating nested errors. No solver input, verdict or historical
t3-7/t4-4 formatter changes. All 19 semantic sensitivities remain required.

At b87a9d705 the replacement was uncaptured. Under the later L10-002 GO, the
[actual capture](../borrow-baseline-integration-001/solver-repairs-001-l10-002-capture.json)
passed1/1/0/0 on source A2 258f7b1d40ca08f4df380023de741c42d88e293a/tree
358dc8c2dfe273b755060bbe4aa3241d7aed0a79, checking100 seeds/1900 semantic
sensitivities. The encoder source SHA256 is
`ded9a5010226254fad4a76a3e99787bc91e853582c1fdbee69834a37872e496e`.
All100 hashes changed from the historical encoder. The authentic raw fixture,
SHA256 `c25dd866eaba156debdf8de520337dabd2376e8762be5358b8a9528d8ee738fd`,
was copied after the capture process ended and its flag was unset, for a distinct
ordinary replay source B2. The original2cc6aa1e golden/algorithm/member descriptors
remain historical and archived, with unchanged tuples. Historical t3-7/t4-4 are
unchanged. [Actual ordinary replay](../borrow-baseline-integration-001/solver-repairs-001-l10-002-results.json)
then passed all nine DenseParity rows, including tail/truncation negatives, with
both capture flags absent at B2 e1885a6fb/treee723e7ec. Guarded check passed33/33
plus ten locks. Source/image/input stability and whole TRX are retained; no
post-performance/final review/S3 clearance follows from this bounded replay.
