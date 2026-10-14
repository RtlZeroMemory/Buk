# INT developer handoff after 234ebd34

Root requested this handoff immediately so a visible developer chat can take
over. This checkpoint preserves partial, unexecuted SSR1/SSR2 test changes and
seven exact original artifacts. It is not a READY candidate, a coherent repaired
SSR1–3/MSR5 completion, or a new validation request. Do not infer compilation or
execution from the source changes below.

The worktree is
`C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-integration-001`,
branch `slice/borrow-baseline-integration-001`. The checkpoint's parent is clean
`234ebd34980af0719456c8c070d3cf723509cdee`, tree
`04f2ce53025230db2f8dee1f24c54261375b79cc`. Root will verify this handoff checkpoint
and explicitly retire the outgoing writer before granting the incoming writer
sole ownership. Until that transfer the incoming chat may only read.

## Authority and current boundary

- Read `CONTEXT.md`, `AGENTS.md`, the assigned slice/canonical owners, F# standards,
  greenfield rules, review and validation policies before editing. Root's live
  common brief, leases and dispatches are under
  `C:/Users/k3nig/.codex/worktrees/ae84/Buk/.buk/orchestration/2026-10-13/borrow-baseline-001/`;
  they are in ROOT, not this integration worktree's ignored `.buk` directory.
- This work is compiler-free only. No compiler/F#/format/build/test/check/native,
  harness-test, benchmark, full suite, S3, publication, next member merge, lane or
  nextGoal advancement. A separate exact root GO is required for execution.
- ORACLE remains unmerged; its check-only/freeze/reconciliation obligations are
  owned by root and ORACLE. Do not merge it before exact root authorization.
- Root is resolving an oversized historical LLVM artifact (> GitHub's 100 MiB
  limit). No branch rewrite, PR push or member merge while that scoped storage
  resolution is pending. Preserve all original member ancestry.
- No helpers; never message retired SOLVER/CONTRACT/CENSUS/MEASUREMENTS writers.
  Root retains the same independent SOLVER and MSR reviewers for later deltas.
- All final numbers, readiness, reviews and S3 remain provisional until actual
  PERF landing/impact reconciliation. No Sprint1 completion or public decision
  ratification. The three public proposed decisions remain proposed.
- No owned heavy process is running; scoped process inventory at handoff was 0.

## Preserved original evidence

[Original retention manifest](solver-repair-original-retention.json) binds seven
files under `evidence/solver-repairs-001/` by raw SHA256, raw Git blob and byte
length. All seven matched before this handoff commit; existing parent
`evidence/.gitattributes` preserves their bytes with scoped `-text`. The manifest
itself was written as LF UTF-8 without BOM; original copied files were unchanged.

- [Original SOLVER source consultation](evidence/solver-repairs-001/solver-source-a269bfef-consultation-original.md),
  SHA `97cc1dbe68080a60d53fec8cddcbbed8981c57e91daf9a07b795ee30adf79242`.
- [Original I4b result reconciliation](evidence/solver-repairs-001/measurements-i4b-234ebd34-result-reconciliation-original.md),
  SHA `4d71033fa8a134c554dd26ab283a12541c9f7804fc83091a6da75003bc3aaf68`.
- Original current SOLVER consumer, SHA `d4558f0c381b484af955a786e40569646f650922e5dad756219be119201110d8`.
- Original current combined census, SHA `abf107db2e46bfe1b441da949914f0d0e84abd75f243c2d26a8f0b130cb23171`.
- Original I4b repair provenance, SHA `946dd4bb526d9611ec019decdd9777699589dd1705abc08f8a9094caecdc8f0b`.
- Original dedicated baseline golden, SHA `2cc6aa1e5e29e526e4e59c16cbca9591de6604c916410bc1acb9c2da661f5fd3`.
- Original DenseParity source blob from parent Git, SHA
  `530dd2df7637fb567405a1964dad36942944c81265420cb020d662ea4518a51f`,
  blob `d99fbcb5f4a80af868cd1985f8728ea2fab3458d`. This is a raw blob snapshot,
  not F# execution or a newly formatted source file.

The reports were read before these partial changes. The SOLVER report identifies
SSR1–3 as P2 existing-owner repairs. The MSR reconciliation supports bounded I4b
MSR1–4 execution and identifies MSR5's stale capture metadata. Neither original
report has been edited or converted into a final review attestation.

## Partial source changes, all unexecuted

### SSR1 — DenseParity new-baseline encoding

`tests/Buk.Tests/DenseParityTests.fs` now retains the original nested `%A`
preimage as `historicalInputHash`, used only by `historicalRelationHash`.
Historical t3-7/t4-4 formatter bodies and fixtures are unchanged. New-baseline
`inputHash` uses local counted atomic rows for all three loan-state collections,
conflict witnesses and errors, followed by all telemetry fields. Any `...` in an
atomic row refuses encoding; the encoding refusal is outside the solver's budget
exception handler, so truncation cannot become a valid hashed refusal.

Authored checks cover collections of 99/100/101/118 rows, unchanged first 100
entries with a changed tail, all five collection surfaces, the actual seeded
118 LiveLoans, every record field, all seven telemetry scalars, and a nested
error value that would truncate. The existing nineteen semantic sensitivity
families remain in the source. These are proposed checks, not executed evidence.

The old dedicated `borrow-baseline-live.json` is intentionally still unchanged.
Its original algorithm truncates each actual 118-row LiveLoans collection under
default `%A` limits. The new dedicated baseline replay will require a separately
authorized authentic recapture; no new hashes were invented. Do not regenerate
historical t3-7/t4-4 goldens. Current source-derived DenseParity population is nine
(three original Facts + four boundary Theory rows + two new Facts), unexecuted.
Compilation, format, actual complete preimage/row proof and dedicated recapture
remain pending. This source has not been formatted or compiled.

### SSR2 — existing overlap control

`tests/Buk.Tests/BorrowBaselineProductionTests.fs` now finds the actual HIR `Run`
function's collected facts and checks scheduled raw ConflictingAccess and
ConflictingLoans for live exclusive equal-place loans, the issuing write-through
carrier and a later-use witness. It separately checks independent Paranoid
admission `MIR061 conflicting imported boundary relation` and actual session
eight `SEM202` diagnostics, category Semantic, stage `borrow`, with source spans
and a related `current` span. Clearing raw errors must fail the raw predicate.

Eight authored neighboring result cases refuse wrong ID, stage, category,
CompilerInvariantFailure MIR051, diagnostic count, accepted session, wrong
admission ID and accepted admission. No source fixture, production compiler,
diagnostic verdict or solver algorithm changed. The existing overlap production
case plus these eight neighbors gives a narrow expected nine-row selection;
the whole BorrowBaselineExperiment category now has seventeen rows because the
unchanged MEAS live/write row is also present. Neither population has run.

### SSR3 and MSR5 — investigation/retention only

No active consumer, census, validator, provenance, claims, matrix or golden
documentation correction has been applied yet. Only the immutable originals
above have been retained. No current source/method pins were refreshed. The
current catalogue/ledger therefore still binds the prior F# bytes and will
require owning pin reconciliation before a coherent execution request.

## Remaining work, agreed contract

1. **Complete SSR3 at the sole current metadata/validator owner.** In
   `roadmap/assessments/borrow-baseline-solver-evidence-001/consumer-records.json`,
   the two flat observations for
   `solver-evidence/production/c05-overlap-control` currently conflate actual
   CodegenReady with independent admission: diagnosticIds MIR061, outcomes
   rejected and unresolved. Their authentic old phase file is
   `roadmap/assessments/borrow-baseline-solver-evidence-001/evidence/phases/c05-overlap-control.txt`:
   admission MIR061; actual CodegenReady UserDiagnostics has eight SEM202,
   Semantic/borrow. Root accepted changing only the current interpretation to
   SEM202 while retaining exact outcomes/source/tree/images/command/anchor.
   Separately bind independent admission MIR061 and actual session count/class/
   stage to the real old phase hash. Do not add a new current execution.
2. Mirror that correction in only the two top-level historical C05 projections
   under `claim/C05/pipeline-kill-at-write` in
   `roadmap/assessments/borrow-baseline-001/census.json`. Embedded sourceRecords,
   resultPackets and all original raw artifacts stay immutable, including the
   distinct C20/MIR051 member row. The archived originals make the mistaken old
   projection auditable. Compute actual counts; do not force old counts or drop
   cases/rows/source records. Prior accounting was 549 rows/279 cases/385 open/
   164 non-census, 38 historical observations and zero current observations.
3. Add mandatory correction validation at the sole `BorrowBaselineLedger`
   validator (`tests/Buk.Tests/BorrowBaselineLedgerTests.fs`, `validate` starts
   near 621). Require correction by actual target case identity, not an optional
   tag whose deletion restores the conflation. Refuse wrong stage/ID/category/
   diagnostic count/admission neighborhoods and deleted correction facts. No
   second diagnostic parser/replay or artificial route. Retain every old tuple;
   the old phase hash and provenance-preserving interpretation are the evidence.
4. **MSR5 metadata only:** active `i4b-repair-provenance.json.privateCapture.meaning`
   says the private capture was authored but not executed. Preserve its archived
   original SHA946dd4bb and separately identify the historical preparation
   wording versus actual I4b use of capture SHA
   `d48b064f52930ba0891e47eae6a4d64c198ef3b55a1dacca74ad01c2a707e241`.
   Link genuine before/after captures, I4b results and the original 4d71033f
   reconciliation. Do not mutate the used private capture script or old captures.
5. Document SSR1's old/new dedicated algorithm and fixture delta honestly, SSR2's
   distinct diagnostic surfaces, SSR3's original/corrected interpretation and
   MSR5's historical/current metadata distinction. Reconcile the sole completion
   matrix and claims with actual source-only/pending dispositions. Refresh only
   materially changed current source/method/input pins; never repin old runs.
6. Finish one coherent clean source checkpoint with exact HEAD/tree and source-
   counted bounded review/recapture/focus request. The final count depends on new
   ledger mutations and real registrations; no exact GO request is completed by
   this handoff. Unchanged BorrowRelation135, native25, policy16, C28nine,
   CONTRACT40, MEAS58, harness/check/full suite/timing are not automatically
   repeated. Root alone grants execution/recapture and later Oracle no-ff/adoption.

## Last authentic integration validation

I4b executed clean source `04a69c42989b53fb5f4c82f5e723fa85f53bba7f`, tree
`0bf75f6a7eb55440f4032a3e2e75614d356cf6cf`: ordinary initialization/build PASS,
58/58/0/0 focused tests, compiler-free harness PASS (5 actual wrapper selections,
28 actual cell projections, 71 architecture negatives, one Administrator skip),
guarded check 33/33/0/0 plus ten locks. Explicit RELEASE at
`2026-10-13T21:16:42.1541530Z`. This execution does not qualify the new SSR source.

Root verified all 53 I4b artifacts plus three packets (56 raw committed blobs,
zero drift) at parent 234ebd34. [I4b results](i4b-results.json),
[manifest](i4b-artifact-manifest.json), [journal](journal.md),
[matrix](completion-matrix.md), [execution claims](execution-claims.md) and
[evidence claims](evidence-claims.json) are the durable owners. Preserve the
initial I4 FS0072 and real harness Contains failures and original I3 97/69/28
failure. I4b focus used in-process IL: 131 loaded outputs/431 inputs and canonical
3249 inputs were stable. Existing test preparation changed the separately
selected CLI bundle before dotnet test; principal compiler hash equality is not
whole compiler stability. Full old/new physical tuples remain authentic. No
current selected-CLI telemetry or global old-CLI-stability claim follows.

Historical failed native 25/9/16 and passing outer collection remain distinct;
Joina/SEM174/p-let oracle debt is suspected and C33 always unsound. Do not infer
clearance from passing collection or source-only reports. Numerical freeze,
C11/native42, post-PERF impact, final affected evidence, at least three core TierC
surfaces plus dedicated previously unreviewed SOLVER/CONTRACT surfaces and all
personal row/benchmark obligations remain open.
