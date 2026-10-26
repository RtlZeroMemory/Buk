# Agent Workflow

This document owns agent coordination, context selection, single-writer
delivery, review, recovery, and handoff. Sessions start with
[CONTEXT.md](../CONTEXT.md). Work is organized into parallel lanes of slices
([roadmap](../roadmap/roadmap.md), [slice specs](../roadmap/slices/README.md)).
Each slice has one writer in its own worktree and branch, reviews follow the
risk-tiered [review policy](slice-review-policy.md), and a validated branch
lands on `origin/main` with `buk.ps1 land`. Decisions are recorded in the
[decision log](decision-log.md).

The machine truth plane stays small:

    status/project-state.json
    status/language-capabilities.json
    status/stdlib-capabilities.json
    status/compiler-architecture.json
    status/compiler-primitives.json
    roadmap/roadmap.md
    roadmap/slices/*.md
    development/decision-log.md
    development/agent-workflow-profiles.json

It answers: what is implemented, ready next, blocked, architecturally owned,
and evidenced.

The foundation owns these files before issue-driven work begins. Each capability
row has stable ID, state, owner, evidence IDs, and blockers;
project state names current lane/goal; architecture rows name one production
owner; roadmap rows name prerequisites; profiles name the steps of each root
gate. Missing or contradictory truth blocks promotion rather than falling back
to prose.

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

## Specification alignment and strategic fixes

Before implementation, map each material acceptance requirement to its canonical
language/Std owner and the compiler owner that must establish it. Check the
current user direction, design constraints and existing evidence; task shorthand,
old examples and current implementation bugs do not override the spec.

The assigned executor owns implementation research and uses its authorized
research helpers before escalation. Do not send ordinary code tracing or
mechanism-selection work to the coordinator. Research helpers return bounded
evidence; the executor verifies it, owns integration and keeps final reviewers
independent of implementation. Model assignments and dispatch details belong in
the current execution contract, not AGENTS.md.

For ambiguity, read the owning documents and trace existing callers, projection
and tests first. Distinguish missing implementation from missing design. If
research leaves multiple materially different semantics, a conflict or an
unstated authority/error/lifetime/API behavior, the choice follows the
[decision log](decision-log.md#how-decisions-are-made) process:

- record a `proposed` entry with the options, a recommended default and the
  slices it blocks;
- continue independent work meanwhile;
- the default ratifies automatically 48 hours after it was recorded unless the
  owner objects, and dependent work may then use it;
- a choice that fixes irreversible public semantics waits for explicit owner
  ratification instead.

Routine internal choices that preserve the settled contract need no entry.
Silence without a recorded default, implementation convenience and a green test
are not semantic decisions.

Record material interpretations of the settled contract, with their source, in
the slice spec or its acceptance record; decisions themselves live only in the
decision log. Derive positive and negative cases from the contract, not from the
behavior of the proposed implementation. Unresolved semantic choices block
dependent implementation/acceptance, not unrelated progress. Approved design
changes update their canonical owners and evidence together; never silently
lower acceptance.

A compiler failure after feature implementation requires a strategic owner fix:
trace the invariant from its producer through normalization, transport,
specialization, verification and consumers; inspect sibling paths before editing.
Repair the smallest complete shared mechanism and delete displaced workarounds.
Strategic means maintaining one sound owner, not launching an unrelated rewrite
or speculative framework. Preserve dependency direction and exact phase proofs.

Reject source-spelling tricks, compatibility bridges, duplicate algorithms,
per-call-site exceptions, fabricated facts and relaxed verification that merely
make the failing example compile. An intrinsic/trusted primitive is justified
only by an irreducible language, machine or platform boundary. First show why
ordinary Buk plus the existing compiler mechanisms cannot express that boundary;
missing generic/ownership/contract transport support is a compiler repair, not
an irreducibility argument. Use the existing primitive inventory for actual new
primitive identities, with one owner, admitted phases, exact checks and hostile
evidence. Do not add an inventory entry to bless an avoidable intrinsic.

Every reviewer independently checks these rules within its assigned surface.
Apply [test adequacy](testing-strategy.md#required-scenario-matrix) to every
feature and repair. Reports cite the controlling clauses, material decisions and spec-derived
counterexamples, then name the repaired owner and justify any new/retained
special handling. Incorrect assumptions and ad-hoc fixes are defects even when
tests pass. Rejection of a finding needs evidence, not writer intent.

## Std migration rule and idiom gate

Std is the reference Buk that users and agents copy, so it never lags the
language (decision SB7 in the [decision log](decision-log.md)).

- A language slice that changes an idiom (a new canonical spelling, a removed
  form, a new inference that makes written ceremony redundant) ships a
  machine-applicable canonical fix for the old form.
- The same slice applies the fix over `lib/`, `dogfood/` and `tests/` with
  `bukc fix`, reviews and lands the result, and deletes the old route
  (greenfield). `bukc fix` is added by
  [STD-LINT-001](../roadmap/slices/STD-LINT-001.md); until then the slice
  applies the machine-applicable fixes that `bukc facts` reports. A test that
  pins the old form as rejected stays; a test that exercised the old form as
  valid source is migrated.
- Idiom gate: S3 requires zero canonical-fix findings in `lib/` and `dogfood/`.
  [STD-LINT-001](../roadmap/slices/STD-LINT-001.md) adds this gate to the
  harness. Until then, reviewers of an idiom-changing slice check that
  `bukc facts` reports no canonical fix in `lib/` and `dogfood/`.
- A Std slice queued behind a language slice that would substantially reshape
  it waits for that slice, and the roadmap's cross-lane table records why
  (SB10). Otherwise the Std slice proceeds and the later language slice
  migrates it under this rule.
- A Std stand-in for a designed but unimplemented feature is listed in that
  feature slice's "Adoption list", and the feature slice migrates it (SB8).

## Implementation and review

Design review applies the evolution deletion test before scheduling machinery.
Each touched concept is reported as KEEP, COLLAPSED, or DELETED with one
unique-capability sentence; the root removes every obsolete grammar, semantic,
IR, query, diagnostic, test, roadmap, and example owner in the same change.

Broad work uses one tracked writer per isolated slice. Explicitly authorized
helpers (research or review subagents) stay read-only and may stage private
material under ignored `.buk/product-workers/<slice>/`. Helpers never review
their own implementation for clearance.

A vertical capability crosses every required syntax, semantics, HIR, MIR,
borrow/projection, ABI/backend/native, diagnostics, and test boundary. Do not
deliver percentage-complete horizontal stages.

The publication loop is branch-based. A pull request is the visible handoff
and discussion surface. The harness receipt remains the gate, and a
fast-forward of the validated branch head onto `origin/main` is the
publication, which GitHub records as the PR merge:

```text
slice-start (worktree + slice/<id> branch from origin/main)
  -> implement, commit
  -> focused S0/S1 checks (build, test -Affected, corpus, check)
  -> slice-pr (draft PR)
  -> tiered reviews, consolidated findings, fixes/rechecks
  -> truth reconciliation (ledgers, docs, spec status)
  -> exactly one S3 (validate -Profile … -ReviewReport …; holds the S3 slot)
  -> receipt
  -> land -Rebase (rebase with review/evidence carry-over if origin/main
     advanced; verify receipt, fast-forward push origin/main; never force main)
  -> next slice in the lane
```

The main-checkout route (`publish` commits an uncommitted candidate on local
`main` and pushes) remains available for coordinator reconciliations.

If `origin/main` advanced, `land -Rebase` rebases the slice and carries the
reviews over by patch identity when upstream touched no slice path. It carries
the evidence over when every upstream path is inert, and otherwise reruns the
profile ([rebase carry-over](validation-policy.md#rebase-carry-over)). When it
refuses (upstream touched a slice path, or the rebase conflicts), rebase by hand
and rerun the affected tests. That manual rebase creates a new candidate:
reviewers issue new reports naming the rebased candidate's `treeIdentity` from
`identity` (short, delta-scoped reports are fine), then write a new attestation
and validate again. Every final report contains the tree identity it reviewed.
CI or nightly jobs invoke the same harness profiles and validate the same
receipts. They do not invent another gate or truth system.

Reviews choose orthogonal surfaces (language, ownership/storage, compiler,
failure/async, Std usability, F# quality, workflow/deletion, fresh reader) as
the tier requires. Additionally, any change containing production Buk source or a first-party Buk
API requires one explicit **Buk-source ergonomics** lens against
[Buk source code standards](buk-code-standards.md). The reviewer identifies legal
but ceremonial Buk: forwarding catches, Result-as-universal-failure, Operation
as Future, unnecessary relation annotations/clones/erasure/allocator plumbing,
misused `use`, detached concurrency, hidden allocation/dispatch, and advanced
features with no unique semantic need. A repeated mechanism that the paved
language can hide is treated as an API/Std usability defect, not normalized as
style.

Findings are confirmed, rejected-with-reason, duplicate, or
future-design-question. Fix confirmed findings. For a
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
follows [policy](validation-policy.md). Every profile runs `truth`, which
includes Markdown link integrity, so canonical code-policy links are part of the
S3 candidate; reviewers check semantic ergonomics rather than a regex linter.

After two similar or migrating failures, freeze edits, map facts across stages,
run bounded read-only inspections, reconcile centrally, change hypothesis, and
resume focused.

Handoff reports base/final identity, review tier, issue/criteria, added/deleted owners,
implemented surface, diagnostics/tests, safety/projection, receipt,
blockers/nonclaims, truth/roadmap movement, exact stale-reference searches, and
for Buk-source changes the ergonomics review result plus any explicit power-road
mechanisms retained with their semantic justification.

## Lane executor contract

Implementation sessions (Claude Code with Opus 5.5 by default, decision W5)
each own one slice in one lane. The session:

1. reads [CONTEXT.md](../CONTEXT.md), the slice spec and the canonical owners it
   names;
2. runs `slice-start` and works only in that worktree, running every harness
   command from inside (normally the root of) that worktree with its own
   `tools/buk.ps1` (the
   harness refuses any other worktree: one root per invocation; reviewers and
   coordinators follow the same rule in their own worktrees);
3. implements the whole slice (vertical, not a horizontal phase), with corpus
   and focused tests;
4. runs the tiered reviews, consolidates and fixes findings;
5. runs one S3 and `land`;
6. reports what landed, the reviewer identities and findings, follow-up specs,
   and the lane's next slice.

Publication goes only through the receipt-enforcing harness workflow:
`pwsh ./tools/buk.ps1` commands (`slice-pr`, `validate`, `land`, `train`,
`publish`), which check receipts, leases and fast-forward-only integration.
Agents do not update `main`, merge or publish with direct Git or GitHub
commands outside that workflow; the only direct push is the one the harness
prints for the agent's own `slice/<id>` branch.
The owner authorized this workflow for agents without
repetitive prompts, not a blanket bypass (decision OD10); the permission
configuration itself is the owner's, and agents never edit it.

It never becomes a second writer in another lane's worktree. A coordinator
(owner, Astra or a Claude session) may assign several lanes to parallel sessions.
Lanes coordinate only through `origin/main`, the decision log and slice specs.

Briefs stay lean: one binding brief per role plus the task card, nothing else.
A multi-card programme runs one fresh writer per card (cards sized to one
writer-run, about 200k context) and never rotates mid-card; limit changes
mid-sprint and mode switches mid-sprint are process defects (CLOSEOUT-002
measured 31 rotations, 47 handoffs and four limit changes in two days, each
rotation re-reading oversized briefs).

An authorized slice continues through context compaction until it lands or is
split under the round cap. A sleeping owner is not approval for a new design or
a destructive operation. Routine implementation within the approved design and a
`proposed` decision with a named default (48-hour rule) are already authorized.
User instructions take precedence over local skills and guidelines; system and
developer constraints still apply. If a restriction prevents progress, identify
its exact source, finish independent work and request only the missing input.

```powershell
pwsh ./tools/buk.ps1 help
pwsh ./tools/buk.ps1 context
pwsh ./tools/buk.ps1 slice-start -SliceId SCALAR-001
pwsh ./tools/buk.ps1 build
pwsh ./tools/buk.ps1 test -Affected
pwsh ./tools/buk.ps1 check
pwsh ./tools/buk.ps1 identity
pwsh ./tools/buk.ps1 test -Filter 'Category=NativeSpine'
pwsh ./tools/buk.ps1 test -Slice native
pwsh ./tools/buk.ps1 test -Slice semantics -Filter 'Category=SemanticCore'
pwsh ./tools/buk.ps1 test -FullSuite
pwsh ./tools/buk.ps1 validate -Profile foundation -ReviewReport .buk/reviews/<slice>/review.json
pwsh ./tools/buk.ps1 land -Rebase -Receipt <emitted-receipt.json>
pwsh ./tools/buk.ps1 publish -Receipt <emitted-receipt.json> -Message '<concrete slice outcome>'   # main-checkout route
```

Profile/filter above are examples, not defaults for compiler changes. Select
the profile whose required lanes cover the slice; verify filters against actual
test declarations. `docs` covers a candidate whose every path is docs-eligible
([docs profile](validation-policy.md#docs-profile)); `foundation` covers
docs/harness structure, not native compiler semantics. Do not weaken a profile to conceal a failing required lane.

Ordinary tests require `-Affected`, an explicit filter/slice or `-FullSuite`.
Group coherent edits, run the smallest discriminating regression, then the
affected interaction matrix. The harness prints its build decision (reuse,
incremental or full) and timed restore, build and test commands. A rebuild or
ordinary failed test is handled by the assigned writer without a new owner
approval. Preserve the single-writer lock and refresh only invalidated
evidence/review surfaces; one terminal run qualifies the settled candidate.

`identity` includes every prospective changed path: unignored additions,
deletions and pre-existing edits, plus raw content and Git tree identities. Its
temporary index preserves the real staging state. Inspect all paths; preserve
unknown changes and establish scope before adopting them into a publication.
Publication stages the complete attested tree. Never reset, silently discard,
force-push or commit a partial tree while claiming the whole receipt.
Run one writer/harness command at a time; identity checks detect persistent
concurrent edits, not an external process restoring bytes after changing an input.

Preserve every real reviewer report under ignored `.buk/reviews/<slice>/`. After
fixes and rechecks, write the tiered attestation described in the
[review policy](slice-review-policy.md#attestation-format). Do not represent
missing or incomplete review as clearance or handwrite successful test/receipt
claims.

If `origin/main` advanced, `publish` and a plain `land` stop before changing
anything; `land -Rebase` rebases the slice branch (see above) and never forces
`main`.
`context -Fetch` shows the live tip and the ahead/behind counts. Bring a main
checkout forward only by fast-forward, never reset, force or autostash:
`git fetch origin` then `git merge --ff-only --no-overwrite-ignore
origin/main`, which refuses divergence and conflicting tracked, untracked or
ignored files. A divergent checkout remains blocked for explicit
reconciliation. After advancement, re-attest the reconciled tree and validate it
against the new base; the old identity authorizes no publication. If a push
fails after commit, retain that exact local commit and retry `publish` with its
receipt; do not amend, recreate or force it. The harness verifies the remote tip
before reporting publication. A transport failure is not success.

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
| Ordinary transient tool/reviewer failure | Retry only where the error is transient and the action remains authorized. A policy event is not a transport retry. Missing independent clearance is never a pass. |

Do not obscure operations, remove checks or loosen permissions in response to a
policy event. An unavailable reviewer is not a clear review. The work remains pending until a real independent source covers its required lens.
If the platform prevents turns entirely, no goal text can guarantee recovery.

Latest user limits override the saved long-running loop. A request to finish the
current slice and stop remains binding across retries and compaction. Record it
in the continuation handoff and do not select another slice after publication.

## Specification-preserving documentation changes

Normative prose is an input to implementation and review. A source-syntax
migration identifies actual code regions with the owning syntax service and
preserves surrounding prose and trivia. Never apply declaration-rewrite regexes
to an entire Markdown document. Intentional prose edits are a separately listed,
reviewed part of the change; unaffected prose must remain byte-identical.

When corruption is suspected, compare the last coherent Git revision and later
accepted amendments. Restore the smallest verified region; do not invent rules
from damaged words or roll back later semantic decisions. Audit sibling files
affected by the same transformation. Check headings/links/fences and documented
code forms, then review meaning. Mechanical checks do not certify prose meaning.

Examples distinguish implemented/admitted source, expected rejection, and
future/candidate design. A future example is not executable evidence. Source
examples use the same compiler parser/formatter when their syntax is admitted;
no Markdown-specific Buk grammar or second semantic checker is introduced.
