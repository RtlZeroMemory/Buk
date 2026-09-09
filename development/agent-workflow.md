# Agent Workflow

CORE-ARCH-001 follows the [parallel execution plan](../roadmap/compiler-modularization/parallel-execution-plan.md).
The user authorizes private implementation workers under ignored
`.buk/parallel-refactor/`; root remains the sole tracked integration writer
and harness publisher. R02–R11 ordering governs integration and qualification,
while independent private implementation may overlap. Formal reviewers remain
independent and read-only. Group coherent owner migrations before focused checks;
retain exactly the A/B/C publication gates and keep supervision off.

This document owns agent coordination, context selection, single-writer
delivery, review, recovery, and handoff.

Every independent reviewer applies both [Buk source standards](buk-code-standards.md)
and [Buk Stdlib standards](buk-stdlib-code-standards.md) within the assigned lens.
This obligation is not delegated solely to an ergonomics specialist. The harness
requires each reviewer's exact standard hashes and explicit application; F#
changes also require its standard. See the validation policy for the schema.

The machine truth plane stays small:

    status/project-state.json
    status/language-capabilities.json
    status/stdlib-capabilities.json
    status/compiler-architecture.json
    status/compiler-primitives.json
    roadmap/roadmap.md
    development/agent-workflow-profiles.json

It answers: what is implemented, ready next, blocked, architecturally owned,
and evidenced.

The foundation owns these files before issue-driven work begins. Each capability
row has stable ID, state, owner, evidence IDs, and blockers;
project state names current lane/goal; architecture rows name one production
owner; roadmap rows name prerequisites; profiles name triggers, one root gate,
conditional lanes, and receipt schema. Missing or contradictory truth blocks
promotion rather than falling back to prose.

`activeGoal` plus the capability delivery states own implementation lifecycle.
Project state has no redundant project-level `implementation` field.

The Manager is a read-only coordination role. It asks exactly those five
questions, selects one bounded goal, and never edits owners or invents readiness.

Start by inspecting the current base, reading the live issue when one exists,
selecting one profile/root gate, reading canonical owners, naming the final owner,
and implementing the smallest complete vertical slice. Any goal that writes,
generates, reviews, or publishes repository-owned Buk source, Std, Runtime,
dogfood, examples, or Buk public APIs also reads
[Buk source code standards](buk-code-standards.md) before editing. The language
documents own semantic legality; that standard owns the paved low-ceremony
first-party composition.

Design review applies the evolution deletion test before scheduling machinery.
Each touched concept is reported as KEEP, COLLAPSED, or DELETED with one
unique-capability sentence; the root removes every obsolete grammar, semantic,
IR, query, diagnostic, test, roadmap, and example owner in the same change.

Broad work uses one tracked integration writer plus independent read-only reviewers.
For CORE-ARCH-001, explicitly authorized implementation workers also stage code
privately under the parallel plan above. Only root mutates tracked candidates.
Each settled publication slice uses at least three distinct independent reviewer
reports by default. Required lenses are properties of the complete review set,
not permanently assigned reviewer identities. A single reviewer may cover
compatible lenses such as correctness + architecture when that produces a
clearer bounded task; another may cover product/source ergonomics; another may
cover evidence/fresh-reader/harness concerns. Do not create a standing team or a
single reviewer identity whose unavailability deadlocks one mandatory lens.

Reviewers inspect code/contracts and propose independent failure cases, not
merely agree with the root's summary. This is explicit delegation authorization.

A vertical capability crosses every required syntax, semantics, HIR, MIR,
borrow/projection, ABI/backend/native, diagnostics, and test boundary. Do not
deliver percentage-complete horizontal stages.

The bootstrap publication loop is explicit and has no PR, merge queue, or CI
truth system:

```text
local main
  -> implement
  -> focused S0/S1 checks as needed
  -> settle base + prospective content/tree identity
  -> independent read-only reviews covering required lenses
  -> root fixes
  -> targeted rereview
  -> truth reconciliation
  -> exactly one S3
  -> receipt
  -> harness publish (commit + non-force push origin/main)
  -> next eligible slice
```

`origin/main` is publication. Later CI invokes these exact harness profiles and
validates the same receipts; it does not invent another gate, state model, or
readiness authority. PR/merge-queue policy may be added after bootstrap only as
transport around this loop, never as a competing truth system.

Review uses orthogonal language, ownership/storage, compiler, failure/async,
Std usability, F# quality, workflow/deletion, and fresh-reader lenses.
Additionally, any change containing production Buk source or a first-party Buk
API requires one explicit **Buk-source ergonomics** lens against
[Buk source code standards](buk-code-standards.md). The reviewer identifies legal
but ceremonial Buk: forwarding catches, Result-as-universal-failure, Operation
as Future, unnecessary relation annotations/clones/erasure/allocator plumbing,
misused `use`, detached concurrency, hidden allocation/dispatch, and advanced
features with no unique semantic need. A repeated mechanism that the paved
language can hide is treated as an API/Std usability defect, not normalized as
style.

Findings are confirmed, rejected-with-reason, duplicate, or
future-design-question. Fix confirmed findings and target re-review. For a
Buk-source ergonomics finding, rejection requires the concrete semantic
capability that makes the explicit mechanism necessary; "the current helper/API
made this easier" is not enough for first-party Std.

`future-design-question` is reserved for an explicitly admitted design owner;
implementation-blocking gaps remain confirmed. Machine truth uses only
`designed-foundation-required`, `designed-implement-later`, `ready`,
`implementation-active`, `implemented`, and `validated`. Evidence is a separate
field. Promotion requires matching code/test proof, and reconciliation publishes
ledgers, matrices, roadmap, and receipts atomically or leaves them unchanged.

Every replacement follows [greenfield law](greenfield-rules.md). Validation
follows [policy](validation-policy.md). All implemented terminal profiles run
Markdown reference integrity and stale-contract checks so canonical code-policy
links are part of the S3 tracked identity; semantic ergonomics itself remains an
independent-review responsibility rather than a brittle regex linter.

After two similar or migrating failures, freeze edits, map facts across stages,
run bounded read-only inspections, reconcile centrally, change hypothesis, and
resume focused.

Handoff reports base/final identity, issue/criteria, added/deleted owners,
implemented surface, diagnostics/tests, safety/projection, receipt,
blockers/nonclaims, truth/roadmap movement, exact stale-reference searches, and
for Buk-source changes the ergonomics review result plus any explicit power-road
mechanisms retained with their semantic justification.

## Astra executor contract

Compiler refactor reviews include maintainer comprehension under
[F# compiler standards](fsharp-code-standards.md): accurate what/does/why-and-how
overviews for files/modules and local explanations of difficult invariants.
One of the existing independent reviewers reads the changed owner as a fresh
maintainer and checks that the explanation matches its actual state, callers
and failure behavior. Use the existing three-report review set; documentation
does not require a fourth reviewer or a separate review ceremony.

For CORE-ARCH-001, exactly three remaining publication batches supersede older
per-sub-slice schedules: A completes remaining R02 then R03; B completes R04,
R05, R06 then R07; C completes R08, R09, R10 then R11. Preserve the existing
AtomicBinding candidate in A and the closed R00/R01 and R02a1/R02a2 evidence.
R02–R11 are internal architecture milestones, not separate release units.
Implement each whole batch before its at least three independent read-only
reports, targeted repair/rereview, one matching terminal S3 and harness push.
Use builds/focused regressions during coding; reserve full-suite/verifier/native
towers for the batch terminal gate. No routine preview review or publication
cycle per helper, owner or internal stage. Failed checks still require repair.
Continue all three batches in the saved checkout with one writer, then stop.
Existing successful evidence is historical, not a receipt for changed code.

The [official Astra guide](https://developers.openai.com/api/docs/guides/latest-model?model=gpt-6-astra)
informs the orchestration rules here: explicitly authorize sustained work and
routine assumptions, remove conflicting local instructions, define delegation,
and calibrate testing to changed behavior. It does not supply a second compiler,
API client, scheduler or repository truth system.

An authorized long-running goal continues across slice publication and context
compaction. A completed slice is a checkpoint, not an invitation to ask whether
to continue. Read the current roadmap and choose the earliest eligible remaining
obligation. `nextGoal` is a scheduled handoff, not a claim implementation began.
Update activeGoal/rootProfile when entering a slice and reconcile the next
checkpoint before its terminal run. A sleeping user is not approval for a new
design or destructive operation; routine implementation within the approved
design already has authorization.

User instructions take precedence over local skills/guidelines; system/developer
constraints still apply. Do not turn optional skill planning questions into new
approval gates. If an actual restriction prevents progress, identify its exact
source and action, complete independent work and request only the missing input.
Do not launch another task when the user requested a saved goal.

```powershell
pwsh ./tools/buk.ps1 status
pwsh ./tools/buk.ps1 diff
pwsh ./tools/buk.ps1 identity
pwsh ./tools/buk.ps1 test -Filter 'Category=NativeSpine'
pwsh ./tools/buk.ps1 validate -Profile foundation -ReviewReport .buk/reviews/<slice>/review.json
pwsh ./tools/buk.ps1 publish -Receipt <emitted-receipt.json> -Message '<concrete slice outcome>'
```

Profile/filter above are examples, not defaults for compiler changes. Select
the profile whose required lanes cover the slice; verify filters against actual
test declarations. `foundation` covers docs/harness structure, not native compiler
semantics. Do not weaken a profile to conceal a failing required lane.

`identity` includes every prospective changed path: unignored additions,
deletions and pre-existing edits, plus raw content and Git tree identities. Its
temporary index preserves the real staging state. Inspect all paths; preserve
unknown changes and establish scope before adopting them into a publication.
Publication stages the complete reviewed tree. Never reset, silently discard,
force-push or commit an unreviewed subset while claiming the whole receipt.
Run one writer/harness command at a time; identity checks detect persistent
concurrent edits, not an external process restoring bytes after changing an input.

Store real reviewer reports under ignored `.buk/reviews/<slice>/`. After fixes
and targeted rereview, create the attestation in
[validation policy](validation-policy.md). The root may faithfully transcribe
actual findings/clearance, but must not invent reviewers, clear findings on their
behalf or handwrite successful test/receipt claims. This is auditable attestation,
not proof that an agent cannot lie.

If origin/main advanced, publication stops before making a commit. Inspect the
live tip and ancestry with `pwsh ./tools/buk.ps1 identity -Check`. A clean checkout
on exact `main` uses `pwsh ./tools/buk.ps1 sync` without a candidate review.
Staged, unstaged or nonignored untracked work requires `pwsh ./tools/buk.ps1 sync -ReviewReport
.buk/reviews/<slice>/review.json` with a current `foundation` review attestation.
The candidate route retains the nonempty changed-tree review law; clean transport
does not authorize publication. Both routes permit only fast-forward ancestry,
reject unfinished Git operations and conflicting tracked/untracked/ignored
files, and never reset, force or autostash. A divergent checkout remains
blocked for explicit reconciliation. After advancement, review the reconciled
tree and validate it against the new base; the old identity authorizes no
publication. An already-current tip reports `CURRENT` without changing HEAD.
If push fails after commit, retain that exact local commit and retry `publish`
with its receipt; do not amend, recreate or force it. The harness verifies the
remote tip before reporting publication. A transport failure is not success.

## Scoped compiler review requests

All orchestrated reviewer prompts follow
[Neutral Subagent Review Language Policy](review-language-policy.md). Describe
what the reviewer must establish: source evaluation order, ownership disposition,
diagnostic admission, phase consistency, source ergonomics, artifact identity,
resource bounds, or another exact compiler invariant. Name the actual paths,
approved local fixtures, expected outcomes and execution limits. Supply the
current diff and relevant owners, not the entire historical task transcript.
This improves precision and keeps review scoped; it does not reduce review depth.

Use a concrete request such as:

```text
Independently review CORE-RESOURCE-001 in the owner's F:\Buk checkout.
Read the supplied Binding/HIR/MIR diff, native fixtures and ownership/collection
contracts. Check that Set returns the replaced value on success and the incoming
value on bounds rejection, with exactly one cleanup per owned resource on
success, typed failure and controlled Panic. Inspect sibling paths and propose
small local failure cases. Return confirmed findings with file/line, expected
versus actual behavior, and missing evidence. Read-only file/search commands
are allowed. Do not edit, build, run tests or execute fixture programs; the root
runs named local tests. Do not infer a pass from another reviewer's verdict.
```

Exact compiler/API/test names, including Unsafe, Panic, Trap, authority and
existing test identifiers, remain unchanged when technically required. Negative
and malformed-input verifier tests remain mandatory. The wording policy changes
no review depth, allowed action, or acceptance criterion.

## Reviewer unavailability and external independent evidence

A platform content-policy event or service limitation can make one reviewer task
unavailable even when the local compiler work is legitimate. Do not loop on the
same unavailable task and do not manufacture clearance.

The review requirement is independent evidence, not allegiance to one subagent
slot. If one subagent review is unavailable, the missing required lens may be
satisfied by another **real independent reviewer source** that actually performs
the review, including a separately supplied human or external model review. The
root may transcribe that real report into `.buk/reviews/<slice>/` with its true
reviewer identity; the root may not author the report and label it independent.
The complete review set must still cover every required lens and contain no
unresolved confirmed finding.

If no real independent reviewer source is available, publication remains blocked.
This is preferable to either endless retries or silently weakening the gate.

Reviewer prompts should not be permanently tied one-to-one to lens names. For
example, one successful semantic/architecture reviewer may legitimately cover
both `correctness` and `architecture`, while separate product and evidence/fresh-
reader reviewers provide the remaining independent reports. Record only lenses
the reviewer truly inspected.

## Classify a stalled action before recovery

| Observed failure | Required response |
| --- | --- |
| Compiler diagnostic, failing test or harness identity/evidence check | Record the exact failure, fix the actual producer/consumer or fixture, and rerun only invalidated checks. Never mark a failed run as passed. |
| Tool execution approval denial | Record the denied command and stated reason. Correct the action's real scope or safety problem; obtain required authorization through the supported mechanism if still necessary. Do not replay the same effect through another tool. |
| Platform content-policy event, including a task ending with no tool action | Preserve the exact notice, task/turn identity and available operation context. The trigger is unknown unless the platform identifies it. Clarify the legitimate task's actual scope; do not promise that particular wording will prevent a flag. Use a genuinely independent reviewer source if available; do not relabel the root's own review as independent. |
| Ordinary transient tool/reviewer failure | Retry only where the error is transient and the action remains authorized. A policy event is not a transport retry. Missing independent clearance still blocks publication. |

Do not obscure operations, remove checks or loosen permissions in response to a
policy event. An unavailable reviewer is not a clear review. If the service
permits independent work, continue only unaffected authorized steps; the blocked
review remains pending until a real independent source covers its required lens.
If the platform prevents turns entirely, no goal text can guarantee recovery.

Latest user limits override the saved long-running loop. A request to finish the
current slice and stop remains binding across retries and compaction. Record it
in the continuation handoff and do not select another slice after publication.
