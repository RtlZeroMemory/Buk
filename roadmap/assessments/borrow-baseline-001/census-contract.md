# Borrow baseline census contract

`census.json` is the sole checked ledger. Schema `buk.borrow-baseline-census.v1`
retains one `rows[]` entry per documentary/source obligation, even when several
entries reference the same `cases[]` input. Repository IDs use forward slashes
and ordinal spelling. The preparation's 445 provenance records remain verbatim
in each row's `sourceRecord`; added claim/stub obligations have their own keys.
The original 445 source keys have an immutable ordinal identity seal in the
validator. Their `sourceRecord.status` is dated provenance, independent of the
row's current status. Removing a later live mark cannot erase its original
source record; newly discovered obligations do not acquire this dated marker.
`baselineCommit` names the fetched base commit; `baselineTree` names that
commit's actual Git tree. `sourceInspection` records `baseCommit`/`baseTree`,
with `tree: null` and `sourceChanges: true` for source inspection captured
without an immutable execution identity. This remains dated metadata after a
later source commit; execution anchors capture their own actual source identity.
An observation's `tree` always means the actual staged/committed execution
source tree. It never means a commit hash or the later final candidate tree.

Each row has `id`, `sourceKey`, `sourceRecord`, `censusKind`, `rowKind`,
`caseRefs[]`, `historicalPins[]`, `contractArgument` (null or canonical `path`,
`section`, `text`), `unsafeTwinRefs[]`, `partition`, `owner`, `mechanism`,
`openGaps[]`, `status`, `observations[]` and `shrinkage` (null or review record).
`applicability` distinguishes pending or linked census obligations from
documentary non-census records, with explicit `censusRefs` and a reason.
Historical WC/IE/FR and known-FR residual sources remain open candidates until
current evidence supports their disposition. Counts distinguish source rows,
candidate obligations and shared canonical inputs; historical classifications
are never reported as current diagnoses.
`provisionalAccounting` records and checks source-row, canonical-input,
applicable-open-source/link and explicit non-census counts separately. Its
candidate-source-kind counts remain source-inspection workload until reviewed
reconciliation; copied historical provenance cannot become current diagnoses.
Partitions are `programme-owned`, `residual`, `shrinkage`, `unassigned`.
Status is `open`, `adjudicated` or `ejected`; ejected rows retain their programme
owner and re-entry condition. Open rows count in their partition. Mechanisms
name `REPAIR`, `NEW` or `unresolved`, a rationale, trigger and Std impact.
No unresolved mechanism becomes a final residual.

Canonical cases have `id`, `kind`, `path`, `variant`, `inputSha256`, `sourceSha256`,
`header` and `reproductionCommand`. The existing matrix discovery/header/hash
owner projects matrix and standalone probe cases; `Corpus.parse/headerFile`
owns corpus oracles. A test-method case instead names an exact existing method
and source hash. `historicalPins` preserve unavailable private paths separately
from reconstructed successor cases. Neither a pin nor a source assertion is
executed evidence.

A case's `inputSha256` (owner: `tools/borrow-matrix.ps1`, `New-MatrixCase`) hashes
the case's own files and the Std packages it uses (BORROW-CLOSEOUT-002 C10, ruling
CO-R14): the closure of its `deps` header over each `lib/<name>/buk.toml`
`[dependencies]`, projected as `libraryPackages`. It fails closed to the whole
`lib/` tree (`libraryPackages: null`) for a package case with any dependency, an
unknown or unreadable package, a dependency without a path or outside `lib/`, or a
package with a target-specific source list. The compiler loads no package a manifest
does not name; the prelude is the compiler's (BorrowBaselineLedgerTests pins both).
So a Std edit invalidates exactly the pins, observations and replay records of the
cases whose closure it touches; there is no whole-library identity check. Inputs are
hashed in their committed form: the projection refuses a working copy that differs
from what git stores. A Markdown `sourceFiles` pin is content-anchored (ruling
CO-R10, `roadmap/assessments/borrow-closeout-002/census-anchor-repin.py`); any other
source is pinned by its bytes.

Consumers (ORACLE/SOLVER/INT) supply a row's `observations[]` entry:

```json
{
  "phase": "provisional",
  "anchorId": "executed-evidence-anchor-id",
  "caseId": "canonical-case-id",
  "inputSha256": "64 lower-case hex",
  "sourceCommit": "40 lower-case hex",
  "tree": "40 lower-case hex",
  "compilerSha256": "64 lower-case hex",
  "assemblySha256": "64 lower-case hex",
  "driverSha256": "64 lower-case hex",
  "verificationPolicy": "Production",
  "route": "raw-contract|source|source-free|native",
  "command": "exact harness command",
  "outcome": "accepted|rejected|internal-error|throw|non-detection|producible|unproducible|unresolved",
  "diagnosticIds": [],
  "stage": null,
  "exitCode": null,
  "evidencePath": "roadmap/assessments/.../retained-authentic-evidence.json",
  "classificationArgument": null
}
```

Use `phase: post-performance` only after the coordinator re-anchors the final
baseline. A production experiment's `unproducible` conclusion requires an
affirmative `classificationArgument` naming producer/phase evidence. Actual
internal errors require diagnostic IDs; verifier-tripwire and template-stage
obligations retain null historical IDs with a reason. C33 remains
contract-unsound after `non-detection`. C04 records today's throw. FALLIBLE
Join(a) remains suspected until replay establishes every failure-path fact;
a confirmed inexact disposition is reported before any compiler change.

Observations bind their exact case input and compiler/assembly/driver identities.
The top-level `evidenceAnchors[]` names each executed identity tuple and pins
`evidencePath` with `evidenceSha256`; the validator compares every observation
to its anchor and the existing evidence file. Each anchor has `sourceCommit`,
`tree`, `compilerSha256`, `assemblySha256`, `driverSha256`, `verificationPolicy`,
`route`, `command`, `evidencePath`, `evidenceSha256`, `resultCounts` with
`attempted`, `passed`, `failed`, and `identityBefore`/`identityAfter` with the
same immutable identity/policy/route fields. Counts name the exact harness
selection, including expected-negative probes that pass their assertions.
Before/after records must agree. Every anchor additionally has mandatory
`evidenceKind`, exactly `member-evidence` or `replay-collection`. The kind
must agree with the retained container and actual payload schema. Raw JSON
with schema `buk.borrow-baseline-replay-evidence.v1` remains a collection even
when a caller removes or changes its kind: kind disagreement is refused and
its actual raw cases still determine failed-row closure. Deleting all kind/run
bindings or optional observation tags cannot certify a failed replay.

Generic JSON member evidence keeps the original full identity, input, hash,
count and portable-evidence checks. A generic member TRX anchor also supplies
the original `assemblyPath` metadata and hash-pinned `identityEvidencePath` /
`identityEvidenceSha256`. The same sole harness `Read-TestRunEvidence` checks
complete counters, definitions and original assembly provenance, then binds
those counts to the anchor and retained identity packet. This permits an
authentic historical failed member selection to remain failed evidence. It
never enters the all-pass publication adapter. Before/after source/tree,
assembly/driver and exact command also agree with the retained packet.
The retained packet must include authentic `resultCounts.skipped`, equal to
the sole harness reader's actual skipped count. The projected anchor may omit
`skipped`; if present, it must match. Both count objects have only `attempted`,
`passed`, `failed` and optional/projected or mandatory/retained `skipped`.
Unsupported `notExecuted`/`total` aliases are refused. The existing reader
already establishes actual total/executed/not-executed/result agreement;
this consumer adds no arithmetic reinterpretation or second TRX parser.

Every generic TRX anchor has explicit `routeProvenance`. A `captured-source`
entry selects the closed `physicalRoute` `cli-source` or `service-source` and
the retained packet's existing `identitySource`: `captures`, `comparisons`
or `request`. All those actual request identities must match source/tree,
assembly/driver, qualifying source pins and actual verification policy. CLI
source binds `cliCompilerSha256`; service source binds `compilerSha256`.
The loaded IL and selected ReadyToRun image stay distinct. Neither anchor ID
nor the original free-form `routeDetail` chooses or bypasses this check.
The mixed global wrapper never supplies per-request policy or route proof.

The five original native/source-free/raw-contract TRX anchors lack a matching
per-route request capture. Their `routeProvenance.state` is `historical-gap`,
with a reason and `qualification: historical-only`; original image/policy
claims, routes, native results and source interpretations remain historical.
Those anchors retain authentic counters and global source/assembly/driver
provenance, but cannot qualify any current `observations[]` entry. Diagnostic
source captures are not projected onto another route. A future genuinely
captured native or other request needs its owning evidence before qualification.

Original assembly paths are historical metadata, without loading any image;
path-only logs do not prove unavailable old physical image bytes. Missing
physical provenance remains an explicit gap. Repeated route anchors share a
count read only within one validation and for the exact file/assembly/mode;
every anchor retains its own hash and identity checks.

Consumers may project these fields from
retained authentic metadata; original evidence bytes and identities remain
unchanged. Initially no local execution anchor exists. Missing anchors cannot
certify an observation.
`oracleClass` and `replayResult` are optional collection-consumer fields on
observations. When present they must equal the hash-pinned raw case's canonical
class and independent source/native result. The validator derives failure from
that raw case even when these optional fields are absent. A failed case requires
an open row or a programme-owned ejection with re-entry obligations; passing
collection, consumer validation or outer TRX cannot close it. BR25
separates collection integrity from qualification without changing required
schema fields, raw historical receipts or the canonical judge. The collection
packet reports `collectionResult` separately from `replayResult` and actual
case-class counts; original harness counts in anchors stay unchanged.

BR26 collection anchors additionally carry `runId`, `runEvidencePath` and
`runEvidenceSha256`, binding the original public run manifest. That run's
`artifacts[]` pins the authentic snapshot and original TRX by path/hash. The
existing matrix comparison owner rejudges the snapshot; wrapper cases, exact
case inputs/oracles and projected outcomes/diagnostics/native exit must agree.
Original source/image/request identities and the exact harness command match
the run and raw wrapper. The existing harness TRX reader validates counters,
per-test results, definitions and the original assembly path from the pinned
snapshot. It derives outer harness `resultCounts`; caller arithmetic alone is
insufficient. No previous private image must exist or be loaded. These
collection-specific bindings do not change other member evidence formats.
For the retained prefix-repair execution, outer harness counts are1/0/1;
native case counts are25/9/16. A later passing collection test preserves both
original counts and failed replay/open obligations. The publication adapter
still requires complete passing tests with unchanged receipt evidence shape;
reading a failed measurement cannot issue clearance.

BR28 retains the original run manifest's authentic working bytes at
[`evidence/original-replay-run-manifest-7308e3f5.json`](evidence/original-replay-run-manifest-7308e3f5.json).
The live collection anchor uses that copy for `runEvidencePath`; its SHA-256 is
`7308e3f5b2570384a037d67819d2c11e28f0731cf5a83021cd6bb5fc3225dc8d`.
The original `replay-results.json` path, fields and execution identities remain
unchanged. The copy's scoped `-text` attribute preserves those exact bytes in
Git; [retention provenance](manifest-retention.json) records the original
working-byte/committed-blob mismatch and copied-byte identity. This changes
the portable manifest location, without changing the schema, parser, canonical
classifications, original harness counts or failed/open obligations.

Qualifying anchors reference retained authentic evidence under
`roadmap/assessments/`, so a fresh harness/S3 checkout can validate them.
Private `.buk` logs/TRX paths may be supplemental references, never required
inputs of a checked qualifying anchor. At baseline refresh, preserve stale
provisional observations as `historicalObservations[]` with their exact original
input and image identities; they cannot qualify the refreshed current input.
Do not repin an old observation to the new compiler, assembly or driver bytes.
Changed inputs cannot reuse evidence. `openGaps` are explicit acceptance debts,
including missing pins, arguments, twins, execution and post-performance
refresh. No mark, absent file or clean oracle run supplies clearance.

A new provisional obligation reported by another member retains that member's
exact case, input/source/fixture hashes, observation, execution commit/tree and
public artifact links in `sourceRecord.memberEvidence`. Its current census kind
counts the reported obligation, while `observations[]` remains empty until INT
integrates the authentic case/anchor files. This retains the finding without
inventing a standalone case hash or claiming execution in the census worktree.

The ledger tests re-derive documentary keys, live marks, stub membership, pin
hashes and headers. They reject missing/duplicate records, stale inputs/oracles,
unreviewed shrinkage and invalid partitions. Tests of injected mutations cover
the negative and boundary matrix. Final baseline adjudication, reviews and S3
remain with post-performance integration.
