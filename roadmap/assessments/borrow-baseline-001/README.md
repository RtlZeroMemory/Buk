# Borrow baseline provisional census member

> **Final (Sprint 1 landing).** The census is re-anchored on the landing code candidate `687f1f303`
> (tree `c99bd1a9`): `phase` is `post-performance`, anchor `int-b4-final-source`
> ([observations](../borrow-baseline-integration-001/evidence/int-b4-final/observations.json), 385/385 anchored run).
> Rows with observation records carry post-performance observations, and their earlier provisional ones are kept as
> `historicalObservations`. Every other row was re-derived by the ledger validator on that tree. Every row stays open
> unless adjudicated. The provisional text below is the member history.

This is the CENSUS/POLICY member of
[BORROW-BASELINE-001](../../slices/BORROW-BASELINE-001.md), with
[member scope](../../slices/BORROW-BASELINE-CENSUS-001.md) and
[completion matrix](completion-matrix.md); the [checkpoint handoff](handoff.md)
records queued commands and remaining execution work. Final baseline adjudication,
measurements, reviews and S3 wait for PERF-PARALLEL-001 integration.

[census.json](census.json) is the sole checked ledger. The
[consumer contract](census-contract.md) owns its fields and observation bindings.
The preparation inventory's 445 provenance links remain intact. Additional
baseline obligations preserve fourteen internal/stage members, sixteen absent
historical fallible paths, raw/pipeline claims, C33 and precision sources.
Source inspection never supplies a compiler verdict. Open candidate counts
are an upper-bound reconciliation workload, not newly diagnosed defects.
The frozen member join checked 513 retained source rows, 229 canonical inputs,
349 applicable open source links and 164 explicit non-census provenance rows
(112 FR, 58 internal-error, 35 soundness); those numbers are history. The
current `provisionalAccounting`, recomputed by the ledger test, counts 567 source
rows, 313 cases, 403 applicable open links and 164 non-census rows (115 FR, 65
internal-error, 44 soundness) and publishes the partition counts
(programme-owned 132, residual 0, shrinkage 0, unassigned 435). Duplicate
sources have not been given invented reviewed convergence, and the candidate
rows include historical uncertainty. Final diagnoses and combined observations
belong to INT.

The current source projection uses:

```powershell
pwsh -NoProfile -File ./tools/borrow-matrix.ps1 census -Path tests/borrow-matrix -CensusPaths .buk/census-pin-paths.json -Output .buk/borrow-baseline-census-001/source-projection.json
```

It reads only source metadata through the runner's existing owners and starts
no compiler, build, test or grant process. Initial source base is
`f542889c50698bcf42873b74bb2dd5ba39918eeb`; the library input hash is
`5187444e92a22e70413249413b12aea926e0b05a5afef123329b2ffc5b96af3a`.
The projection is local analysis evidence, subject to current-source validation
by the compiled ledger tests. `.buk` outputs are not publication receipts.
The compiled test regenerates its path manifest from the checked census, so a
fresh worktree needs no prior private `.buk` file:

```powershell
pwsh ./tools/buk.ps1 test -Filter "Category=BorrowBaselineLedger"
```

Qualifying executions stage/commit their actual sources before capture.
`census -CaptureExecutionIdentity` reuses the existing image/driver identity
owner and records separate source commit and Git tree fields without starting
the compiler. Before/after metadata binds the actual image used by the test.
Authentic qualifying evidence is retained publicly; private logs remain
supplemental and earlier execution identities are never repinned.

The independently reconstructed [fallible probes](fallible-probes/) and
[internal probes](internal-probes/) retain complete source inputs. Unavailable
historical bodies remain separate records, with explicit recovery gaps.
Reconstruction does not establish exact equivalence to a lost historical body.
Compiler-free checks can establish source/header/input agreement only;
current verdicts, phase facts and native cleanup require their executed probes.

`BorrowBaselineLedgerTests` owns structural, negative and boundary validation.
`BorrowMatrixToolTests` runs the runner selftest, preserving real wrong-code,
internal-error, stale-marker and malformed-outcome detection after the mark ban.
The exact JSON affinity protects ledger-only edits. Provisional test/check
evidence is recorded below when it executes; no unexecuted check is clearance.

## Provisional execution evidence

The [first focus](evidence/history/index.json) retained 68 attempted tests,
51 passes and 17 failures, including sixteen passing mark-policy tool tests.
The [ledger repair attempt](evidence/history/ledger-first-results.json) retained
55 attempted tests, 42 passes and thirteen exact-selector fixture failures.
The [final identity selection](evidence/identity-negatives-results.json) passed
13/13, including its unmutated positive anchor in each row. These results have
distinct source/image tuples; they are not one passing 71-test run.

The [first check](evidence/history/check-first-results.json) passed its 33
architecture tests and source gates, then failed diff checking on authentic
artifact CRLF/padding. The coordinator's BR22 requires assessment-local raw
byte preservation with explicit CRLF/log-whitespace semantics; source, schema
and human-authored documentation retain normal checks. The [check retry](evidence/check-results.json)
passed all gates, including 33/33 architecture tests, ten locks and diff checking.
Its before/after source/image metadata agrees; the source execution tuple stays
permanent when these evidence files are committed later. Bounded source/native
replay is implemented in the separately categorized `BorrowBaselineReplayTests`
wrapper, with fixed25 scope, complete capture, canonical snapshot validation and
fault-refusing final assertions. L6 compiled and executed it. The first selection
ran5 tests: four policy assertions passed and the native fact failed after
capturing25 rows (7ok/18failed). A prefix-only Windows artifact-root repair
removed two concrete launch errors; the one native fact rerun captured25 rows
(9ok/16failed). Its remaining classes are7 wrong-code,7 internal-error,1 false
rejection and1 wrong diagnostic. Source/input/header hashes are unchanged;
both before/after image/source/request tuples agree. The two captures are
distinct executions, permanently retained in [replay results](replay-results.json)
and their authentic public artifacts. No failed source/native outcome is cleared.

Seven Join(a) inputs accepted/native42 against their rejection oracle. The
Sprint 1 integration confirmed the defect (BP-R32): `facts failure` publishes
`Save` parameter[1]=Committed(Eat) on the path where Eat never ran. The rows
stay open, owned by FALLIBLE-JOIN-DISPOSITION-001. The result packet names the canonical owning mechanisms.
Snapshot `package` stage is a route fact, not an inferred compiler phase.
L6 check passed all gates, including33/33 architecture tests and ten locks.
L6 is released; this is an IMPLEMENTED checkpoint, with no READY or acceptance.
BR25 accepts the consultation's collection/qualification distinction. The
unexecuted repair now makes collection assert exact retention, inputs, classes
and identities, while emitting an independent failed replay result/counts.
Consumer regressions admit authentic WC/ICE captures into the existing ledger
with failed rows open, and reject loss, duplication, class/input/identity drift
and forbidden marks. Expectations, raw classes, receipts and compiler verdicts
remain unchanged. Compilation and delta checks await L6b GO; final baseline,
reviews and S3 remain unexecuted here.

BR26 repairs two consumer provenance gaps identified by the independent
consultation. The live ledger now binds collection facts to the hash-pinned
original run manifest, wrapper, canonical snapshot and public TRX. It derives
failed status from raw cases, so changing or deleting optional tags cannot close
a failed row. Original outer counts are read by the extracted existing harness
owner; the strict publication adapter retains its all-pass admission and output
shape. The retained prefix run stays1 attempted/0 passed/1 failed, separately
from25 native cases/9ok/16failed. Eight post-consumption injections independently
assert raw-fact/count refusal and failed closure. Valid open and programme-owned
ejected rows remain accepted. The repair awaits L6b format/build/focused tests,
compiler-free harness selftests and check; no execution or formal clearance is
claimed for these source changes.

L6b executed the repair at source `3373f8b61e7397c69838cee9927aba09964622ab`,
tree `90543955c19baebacf952841b2bfc098fcd51daa`:18/18 focused tests passed.
Its fixed25 collection reports integrity passed and independently failed replay,
9ok/16failed (7WC,7ICE,1FR,1WD), with stable production/source identities.
The original failed harness1/0/1 and raw evidence remain immutable. The new
[L6b packet](replay-l6b-results.json) retains all parser/format/build attempts,
the counted TRX, raw25 outcomes and exact before/after images. Two parser
hypotheses failed; the coherent fix restored the existing strict-indentation
shape of the multiline helper call. No source/header/oracle/verdict was changed.

The first harness selftest failed because an optional rule narrowed canonical
documents to the member category, conflicting with documentation `noTests`.
Infrastructure paths themselves retained their canonical `noTests/harness-test`;
the initial broad-path shorthand was inaccurate. Removing only that optional
document rule preserved the selection owner, fixture and required census/probe/
test/tool rules. The retry passed at `222220524b992096c606489843fc81319c2d87d9`,
tree `e1c441c38264c6cb115de519d516410be1e1a52c`, including71 architecture
rejection cases. One existing file-symlink fixture was skipped because
Administrator privilege was unavailable. The18 tests/native25 were not repeated.
Check over the retained evidence is the remaining L6b step. These results prove
collection/consumer integrity; all failed replay and Join(a) owner-fact gaps stay open.

L6b check passed at `1a7d4d0ec1e35efb26b7f32d0f73f88e6ef2b10d`, tree
`5ed05018f2e80ca901167631897e7fe255c4be8b`:33/33 architecture-gate tests,
ten locks and all source/diff gates. L6b is released after preservation.
BR28 identified an actual portability debt: the original ordinary-text run
manifest's working bytes and committed blob differ through CRLF normalization.
Its original file/fields stay immutable. An authentic assessment-local `-text`
copy and live reference binding are required next; no READY is claimed while
that repair awaits separate17-consumer L6c validation. Original18/25/native
and harness results remain permanent and will not be repeated.

BR28's compiler-free repair now retains the exact original working bytes in
[the immutable evidence copy](evidence/original-replay-run-manifest-7308e3f5.json)
and binds the existing collection manifest owner to it. The positive consumer
fixture pins SHA-256 `7308e3f5b2570384a037d67819d2c11e28f0731cf5a83021cd6bb5fc3225dc8d`.
[Retention provenance](manifest-retention.json) records the original blob
normalization mismatch, exact copy and scoped reviewable attributes. Source
validation awaits L6c's17 consumer rows and check; no new native replay or
harness selftest result is claimed.

L6c format changed no source bytes; ordinary incremental build passed with
zero warnings/errors. All17 consumer rows passed at source
`91fff6891cd405767e971eecfe83156adadac629`, tree
`10b4d4d5437971658ccd825f17e3226410b4ad93`, with stable before/after compiler,
test assembly and driver hashes. [L6c evidence](replay-l6c-results.json) retains
the exact commands, identities, public TRX and counts. It validates portable
manifest consumption and raw-fact/count/closure boundaries, with no new native25
replay or harness selftests. The retained native9ok/16failed and missing Join(a)
owner facts remain unchanged; check of this preservation checkpoint is next.

L6c check passed all gates at `a2e080edcea10577e4cd07a8049df6009217cd50`,
tree `4a4017a89621c0bde276ee74f644cce47174fe06`:33/33 architecture tests,
zero skipped and ten current locks, with identical source/image metadata before
and after. The separate L6c packet retains check evidence and exact counted
TRX. All heavy processes ended and L6c is released. This member is provisional
READY and frozen for INT integration. The native replay remains failed/open;
Join(a) producer/publication/every-failure-path facts, post-performance baseline,
independent Tier C reviews and S3 remain outstanding programme work.
