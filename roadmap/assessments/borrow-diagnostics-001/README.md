# BORROW-DIAGNOSTICS-001 evidence

Implemented in this PR from merged PR55, base
`08b34f0064101f3393547bc4c1659326fc80aba9`, in
`F:/Buk-worktrees/borrow-diagnostics-001`. The owner-authorized slice-pr workflow
ends at the reviewed PR; no merge, S3 receipt or whole-core qualification is
claimed. The finite [manifest](manifest.md) precedes compiler edits.

The repair carries authentic generic/template/instantiation identities through
existing HIR/MIR application and interface records. Synthetic origins remain
unavailable. Local template names and local-ID reversal improve source names;
source-free diagnostics use the real consumer demand or an available consumer
contract, rather than a fabricated 1:1. No semantic ID is allocated for rendering.

SEM095 locates the requesting obligation/type application and relates the
concrete cleanup declaration. Its advice distinguishes MustDrop permission from
an exact cleanup proof. SEM168 names each disallowed operation/effect at the
operation; the same cause collapses, while nested distinct causes remain.
SmallList insertion keeps its existing conservative rejection and says it lacks
a compiler noalloc proof. It does not claim that SmallList allocates or panics.

SEM356/359 carry typed result, retention, access, uninhabitable and associated
relation witnesses, source input names and actual contract spans. Classification
reads the canonical contract predicates. Preserving Unspecified in the result
projection is owner accuracy; the generic retention control already rejected for
retention before that preventative change, so it is not a reproduced source bug.

SEM125 hoist advice requires a selected argument that is an actual computed call
through the existing passing/snapshot/call classifiers, excludes retiring Take,
and rechecks the unchanged canonical argument conflict after removing only that
argument's transient facts. Created/carried loans remain. A Copy hint is limited
to an applicable generic Look input; whole-root capture advice reads existing
capture dependencies. Optional compound-expression hints may be omitted when
this computation proof is unavailable. A scalar Bump hoist can end call access
while a pre-existing carried span independently remains subject to SEM202.

SEM202 keeps move/read/change/shared-downgrade wording and relevant later
borrowers. A use at the conflict PointId is not described as a later use; genuinely
self-named captures use neutral wording. Duplicate rendered reports collapse
for a known source. Missing-origin roots retain function/place identity, so two
unrelated anonymous places do not collapse. Existing diagnostic counts remain.

ce01/i01 are invalid source on the saved base. Explicit Take capture now calls
the existing transferAuthority admission owner; expression closure completion
uses the same Change-restoration check as block/return completion. Both now
report located SEM207. Their new paired invalid controls have the same change;
restored, owned, Copy and block neighbors execute 42. Independent HIR027
verification is unchanged. RR30b's original SEM125 oracle is retained as history;
the settled source-order retirement is pinned by a current SEM117 control and an
executed valid neighbor. Retirement timing does not change.

## Execution and exact comparison

Final production freeze: [execution-identity.json](execution-identity.json).
The final filter is [final-filter.txt](final-filter.txt). Executions use the harness
and the expressly authorized v2 borrow matrix runner. Compiler assemblies,
engine binaries, library/driver fingerprints, source blobs, TRX paths and local
raw records are hashed in [evidence.json](evidence.json).

Production was frozen at tree `079cb55577f04cd270b838077d7c1a9b4ed0690d`.
The matrix/header-corrected tree is `809dd86f298eb5ae903e6c1622f6daf76b538229`;
its only differences are two corpus directive headers and shifted expected lines.
The final witness assertion was strengthened at
`857e9959cf2017b7a8da86e7f0da4f6e9df4a413` and passed directly. No production
source or matrix input changed after the production freeze.

| Executed scope | Actual result |
| --- | --- |
| Final focused diagnostic + fact-producer + HIR-verifier tests | 81/81 passed, zero skipped |
| Final combined corpus/borrow-smoke/architecture/diagnostic batch | 6,251 executed: 6,249 passed, two invalid corpus headers failed, zero skipped |
| Both corrected corpus headers, direct check | 2/2 passed, zero skipped; SEM125 at 10:5 and SEM117 at 11:23 |
| Strengthened current-operation witness assertion | 1/1 passed, zero skipped |
| Whole matrix, 3,209 exact inputs | 3,075 ok, 60 unsupported, 41 known failures, 25 false rejections, seven wrong diagnostics, one internal error |
| Strict store comparison, 3,025 inputs | Passed: 2,927 ok, 57 unsupported, 41 known failures; 498 individually disposed diagnostic changes |
| Strict focused comparison, 33 inputs | Passed: 13 execute 42, 20 reject; 16 individually disposed changes |
| Fresh published-artifact comparison, two consumers | Passed; one authentic-origin diagnostic change |
| Structural checks | Architecture and 46 rejection controls, format, ten locks and scalar freshness passed |

The combined coverage is a corrected composite, not a single green 6,251-test
invocation. An earlier 6,244/6,244 passing invocation belongs to the intermediate
`66c7d05334a573c6c51854bfd4e25f13d5f70cce` tree and is retained separately.
The final complete observational comparison has 543 changed records and no
pairing problems. All ordinary verdicts, runtime exits, and ordered diagnostic
IDs/counts remain unchanged. Only ce01/i01 and their two new invalid controls
move from HIR027 internal failure to located SEM207 rejection. The
[strict whole comparison](comparison-whole.json) refuses clearance with 33
problems: the 32 original historical disagreements plus unchanged i18/no-Std.
Its `complete=false` and `passed=false` are preserved.

The [complete detailed differences](comparison-whole.json) contain exact
before/after diagnostics and hashes. [Dispositions](whole-dispositions.json)
describe every actual change; [inputs](whole-inputs.json) and the
[verdict index](final-verdicts.json) preserve the full final scope. Store/focused
reports reference the same detailed journal rather than duplicate it.

The final matrix command was:

```powershell
pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix,roadmap/assessments/borrow-backlog-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-astra-probes -WriteSnapshot -Output .buk/reviews/borrow-diagnostics-001/final-production-whole -Jobs 8
```

Each strict comparison uses `compare -Qualification -Baseline <snapshot.json>
-Output <snapshot.json> -ScopeManifest <exact inputs.json> -Dispositions <exact
dispositions.json>`. All paths, report hashes and executable identities are
recorded in evidence.json. No historical mark was broadened or source oracle
rewritten to make a strict scope pass.

The exact base composite preserves 3,176 original inputs plus 25 verified
additions, one RR30 control, one corrected RR30 neighbor, four reviewer controls
and two retiring-Take controls. Every supplement uses the saved exact-base
compiler; all eight assembly hashes match. Each component retains its engine
identity, including CLI versus in-process execution. The abandoned RR30 neighbor
with SEM173 is retained locally and is excluded from the final composite.

Store/focused/historical snapshots are exact subsets of the whole execution with
parent snapshot hashes, not reruns. Strict comparisons retain exact input/mode
and original oracle hashes. Each changed diagnostic has its own exact before/after
disposition, inspected by the semantic and outcome reviewers. A disposition
approves only that diagnostic change, never a historical oracle group.

Three published-source-free checks cover a generic conflict, missing MustDrop
permission, and a generic conformance contract. The two matrix consumers record
producer-source removal and successful consumer import; the third focused test
builds/runs a good consumer, removes both producer and consumer sources, then
pins SEM356 at the actual consumer interface method declaration. A source-path
folder alone is not artifact-only evidence.

## Remaining owners and evidence limits

The 32 original historical disagreements remain in
[historical-probe-owners.json](../borrow-evidence-001/historical-probe-owners.json).
The unchanged i18/no-Std CMP001 remains BORROW-QUALIFICATION-001. Whole
qualification stays refused. Deferred failure relations, nested storage,
View-write API and affine/item precision are outside this PR; CS-15/18/19/26/28
remain BORROW-STRUCTURE-FOLLOWUP-001 and LNK006 remains
CALLABLE-THUNK-LINK-001. No full suite or generated triples ran.

Two precision limits have concrete owners: FunctionSummaries.effectSafeCore
conservatively rejects SmallList insertion without a noalloc proof; the current
generic/source-pattern provenance can classify a previously bound child as an
argument temporary. The optional hint now avoids replaying that old computation;
the provenance/admission catalog is unchanged. Reproducers and owner details are
in [remaining-owners.json](remaining-owners.json).

Intermediate failures remain raw evidence, not clearance: initial new probe
syntax/source errors; 15 SEM202 count regressions plus seven intentional SEM168
column relocations in the first combined batch; the runtime test's incomplete
authority grants and the ineffective initial named-origin guard; one zero-test
probe filter; and the two final corpus headers corrected by direct checks.

Three independent GPT-6.1 Sol xhigh reviewers cover
[semantics](review-semantics.md), [architecture](review-architecture.md), and
[tests/outcomes](review-testing.md). Each checks specification alignment,
strategic maintainability and test adequacy; one round with targeted correction
checks. Their current exact attestations are in [review.json](review.json).
