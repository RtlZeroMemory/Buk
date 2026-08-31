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

Start by synchronizing base, reading the live issue, selecting one profile/root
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
distinct domains, compare contracts, draft non-overlapping bodies, and review.
Only root mutates the worktree.

A vertical capability crosses every required syntax, semantics, HIR, MIR,
borrow/projection, ABI/backend/native, diagnostics, and test boundary. Do not
deliver percentage-complete horizontal stages.

The bootstrap publication loop is explicit and has no PR, merge queue, or CI
truth system:

```text
local main
  -> implement
  -> S0/S1
  -> settle exact HEAD
  -> read-only adversarial review
  -> root fixes
  -> targeted rereview
  -> truth reconciliation
  -> exactly one S3
  -> receipt
  -> commit
  -> push origin/main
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
