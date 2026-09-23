# Agent Workflow

The current product queue uses [one fresh worker per substantial publication slice](../roadmap/autonomous-product-execution-goal.md). CORE-ARCH-001 is published; its private-refactor A/B/C schedule is historical. Keep supervision off and use completion handoffs to dispatch the next worker.

This document owns agent coordination, context selection, single-writer
delivery, review, recovery, and handoff.

The owner resumed serial Luna XHigh tasks after published S12. S13 and every
later slice use [three independent deep reviews](slice-review-policy.md) at
the end of implementation, consolidation/verification of findings, repairs and
regressions, then targeted rechecks and strict harness publication. Both Buk
standards and the F# standard when applicable retain exact hash acknowledgements.
S12 and earlier deferred receipts remain historical; GPT Pro Web stays deferred.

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
unstated authority/error/lifetime/API behavior, ask the coordinator or owner
before implementing that choice. Continue independent work. Routine internal
choices that preserve the settled contract need no confirmation. Silence,
implementation convenience and a green test are not semantic decisions.

Record material interpretations and their source or explicit decision in the
existing slice acceptance/progress record; no separate decision system is needed.
Derive positive and negative cases from the contract, not from the behavior of
the proposed implementation. Unresolved semantic choices block dependent
implementation/acceptance, not unrelated progress. Approved design changes update
their canonical owners and evidence together; never silently lower acceptance.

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

## Implementation and review

Design review applies the evolution deletion test before scheduling machinery.
Each touched concept is reported as KEEP, COLLAPSED, or DELETED with one
unique-capability sentence; the root removes every obsolete grammar, semantic,
IR, query, diagnostic, test, roadmap, and example owner in the same change.

Broad work uses one tracked writer per isolated slice and one later serial
integration writer on main. Explicitly authorized helpers may stage private
candidates under ignored `.buk/product-workers/<slice>/`; only the assigned
executor edits tracked files in its worktree and runs the slice checks. Helpers
never review their own implementation for clearance, and a branch-ready handoff
does not claim main publication.
S13 onward requires three independent reviewers on distinct surfaces. Existing
real reports remain historical evidence and missing reports are never clearance.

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
  -> author source-standard and ergonomics checks
  -> three independent surface reviews, consolidated findings, fixes/rechecks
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

The combined or restored strict review uses orthogonal language, ownership/storage, compiler, failure/async,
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
follows [policy](validation-policy.md). All implemented terminal profiles run
Markdown reference integrity and stale-contract checks so canonical code-policy
links are part of the S3 tracked identity; under deferred mode the author checks
semantic ergonomics rather than replacing it with a brittle regex linter.

After two similar or migrating failures, freeze edits, map facts across stages,
run bounded read-only inspections, reconcile centrally, change hypothesis, and
resume focused.

Handoff reports base/final identity, review-policy mode, issue/criteria, added/deleted owners,
implemented surface, diagnostics/tests, safety/projection, receipt,
blockers/nonclaims, truth/roadmap movement, exact stale-reference searches, and
for Buk-source changes the ergonomics review result plus any explicit power-road
mechanisms retained with their semantic justification.

## Astra executor contract

Compiler refactor implementation and the later combined review include maintainer comprehension under
[F# compiler standards](fsharp-code-standards.md): accurate what/does/why-and-how
overviews for files/modules and local explanations of difficult invariants.
The writer checks that explanations match actual state, callers and failure
behavior; the combined review after the owner-authorized continuation rechecks
that evidence.

The [eight scoped slices](../roadmap/post-refactor-slices.md) remain the closed
original queue; each owner-authorized continuation slice is likewise one
publication unit. Each fresh worker implements its entire assigned slice,
records the author attestation, runs one matching terminal S3 and publishes
through the harness. Internal
milestones use builds/focused regressions, with no routine full tower or review
cycle per helper. Required triggered checks remain; repair failed checks.
The worker verifies publication, hands off to the coordinator and stops. Only the
coordinator dispatches the next slice after bounded completion verification.
No periodic supervision, automatic feature expansion or duplicate tracked writer.
Existing evidence is reusable only for its actual unchanged scope and candidate.

The [official Astra guide](https://developers.openai.com/api/docs/guides/latest-model?model=gpt-6-astra)
informs the orchestration rules here: explicitly authorize sustained work and
routine assumptions, remove conflicting local instructions, define delegation,
and calibrate testing to changed behavior. It does not supply a second compiler,
API client, scheduler or repository truth system.

An authorized goal continues through its whole assigned slice and context
compaction. Publication ends that worker's scope. Send the completion handoff;
the coordinator verifies it and dispatches the earliest eligible remaining slice
in a fresh task without routine user confirmation. `nextGoal` is a scheduled handoff, not a claim implementation began.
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
pwsh ./tools/buk.ps1 test -Slice native
pwsh ./tools/buk.ps1 test -Slice semantics -Filter 'Category=SemanticCore'
pwsh ./tools/buk.ps1 test -FullSuite
pwsh ./tools/buk.ps1 validate -Profile foundation -ReviewReport .buk/reviews/<slice>/review.json
pwsh ./tools/buk.ps1 publish -Receipt <emitted-receipt.json> -Message '<concrete slice outcome>'
```

Profile/filter above are examples, not defaults for compiler changes. Select
the profile whose required lanes cover the slice; verify filters against actual
test declarations. `foundation` covers docs/harness structure, not native compiler
semantics. Do not weaken a profile to conceal a failing required lane.

Ordinary tests require an explicit filter/slice or `-FullSuite`. Group coherent
edits, run the smallest discriminating regression, then the affected interaction
matrix. The harness prints timed input verification, restore, build and test
commands with its reuse/rebuild reason. A cache miss or ordinary failed test is
handled by the assigned writer without a new owner approval. Preserve the
single-writer lock and refresh only invalidated evidence/review surfaces; one
strict terminal run qualifies the settled candidate.

`identity` includes every prospective changed path: unignored additions,
deletions and pre-existing edits, plus raw content and Git tree identities. Its
temporary index preserves the real staging state. Inspect all paths; preserve
unknown changes and establish scope before adopting them into a publication.
Publication stages the complete attested tree. Never reset, silently discard,
force-push or commit a partial tree while claiming the whole receipt.
Run one writer/harness command at a time; identity checks detect persistent
concurrent edits, not an external process restoring bytes after changing an input.

Preserve any real reviewer reports under ignored `.buk/reviews/<slice>/`. After
fixes and the author checks, create the deferred attestation in
[validation policy](validation-policy.md). Do not represent missing or incomplete
review as clearance or handwrite successful test/receipt claims.

If origin/main advanced, publication stops before making a commit. Inspect the
live tip and ancestry with `pwsh ./tools/buk.ps1 identity -Check`. A clean checkout
on exact `main` uses `pwsh ./tools/buk.ps1 sync` without a candidate review.
Staged, unstaged or nonignored untracked work requires `pwsh ./tools/buk.ps1 sync -ReviewReport
.buk/reviews/<slice>/review.json` with a current `foundation` publication attestation.
The candidate route retains the nonempty changed-tree attestation law; clean transport
does not authorize publication. Both routes permit only fast-forward ancestry,
reject unfinished Git operations and conflicting tracked/untracked/ignored
files, and never reset, force or autostash. A divergent checkout remains
blocked for explicit reconciliation. After advancement, re-attest the reconciled
tree and validate it against the new base; the old identity authorizes no
publication. An already-current tip reports `CURRENT` without changing HEAD.
If push fails after commit, retain that exact local commit and retry `publish`
with its receipt; do not amend, recreate or force it. The harness verifies the
remote tip before reporting publication. A transport failure is not success.

## Scoped compiler review requests

This section applies only to the combined continuation review or when policy mode is
restored to `strict`; deferred per-slice workers do not launch reviewer tasks.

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

This section applies only to the combined continuation review or restored `strict`
mode. Reviewer availability does not block a deferred per-slice publication.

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
| Ordinary transient tool/reviewer failure | Retry only where the error is transient and the action remains authorized. A policy event is not a transport retry. Strict/combined review never treats missing independent clearance as a pass. |

Do not obscure operations, remove checks or loosen permissions in response to a
policy event. An unavailable reviewer is not a clear review. Under strict or
combined review, the work remains pending until a real independent source covers its required lens.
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
