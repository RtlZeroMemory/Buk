# Agent Workflow

This document owns agent coordination, context selection, single-writer
delivery, review, recovery, and handoff.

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

Start by inspecting the current base, reading the live issue when one exists, selecting one profile/root
gate, reading canonical owners, naming the final owner, and implementing the
smallest complete vertical slice. Any goal that writes, generates, reviews, or
publishes repository-owned Buk source, Std, Runtime, dogfood, examples, or Buk
public APIs also reads [Buk source code standards](buk-code-standards.md) before
editing. The language documents own semantic legality; that standard owns the
paved low-ceremony first-party composition.

Design review applies the evolution deletion test before scheduling machinery.
Each touched concept is reported as KEEP, COLLAPSED, or DELETED with one
unique-capability sentence; the root removes every obsolete grammar, semantic,
IR, query, diagnostic, test, roadmap, and example owner in the same change.

Broad work uses one root writer plus read-only specialists. Specialists inspect
distinct domains, compare contracts and review. Only root mutates the worktree.
Each settled publication slice uses at least three distinct subagents. One
attacks correctness, one architecture/phase boundaries, and one product/source
ergonomics; add the harness lens when tooling or workflow changes. Combine
compatible lenses within those reviewers rather than spawning a standing team.
They inspect code/contracts and propose independent counterexamples, not merely
agree with the root's summary. This is explicit delegation authorization.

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
  -> read-only adversarial review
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
[Buk source code standards](buk-code-standards.md). The reviewer attacks legal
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
adversarial-review responsibility rather than a brittle regex linter.

After two similar or migrating failures, freeze edits, map facts across stages,
run bounded read-only inspections, reconcile centrally, change hypothesis, and
resume focused.

Handoff reports base/final identity, issue/criteria, added/deleted owners,
implemented surface, diagnostics/tests, safety/projection, receipt,
blockers/nonclaims, truth/roadmap movement, exact stale-reference searches, and
for Buk-source changes the ergonomics review result plus any explicit power-road
mechanisms retained with their semantic justification.

## Astra executor contract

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
concurrent edits, not a malicious process restoring bytes after changing an input.

Store real reviewer reports under ignored `.buk/reviews/<slice>/`. After fixes
and targeted rereview, create the attestation in
[validation policy](validation-policy.md). The root may faithfully transcribe
actual findings/clearance, but must not invent reviewers, clear findings on their
behalf or handwrite successful test/receipt claims. This is auditable attestation,
not proof that an agent cannot lie.

If origin/main advanced, publication stops before making a commit. No sync/merge
command is currently exposed. Implement and independently review a narrowly
bounded harness reconciliation route before using it, preserving all work and
rejecting destructive reset/force behavior; never fall back to raw Git. Review
the reconciled tree and validate it against the new base.
If push fails after commit, retain that exact local commit and retry `publish`
with its receipt; do not amend, recreate or force it. The harness verifies the
remote tip before reporting publication. A transport failure is not success.
