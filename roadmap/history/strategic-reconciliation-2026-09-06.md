# Strategic reconciliation — 2026-09-06

This is a dated assessment and rationale. [The roadmap](../roadmap.md) remains the
only execution-order owner; [the saved executor goal](../autonomous-product-execution-goal.md)
supplies the repeated implementation/review/publication procedure. No compiler
capability is promoted by this documentation change.

## Inspected baseline

The initial checkout was clean at `c16057a65e17b0a1768c7b0469744b11c904c318`.
`pwsh ./tools/buk.ps1 identity -Check` fetched main at
`43313614ce6208daccb0d378d62e2329da7bec15`; the common base was the local HEAD.
The two later commit subjects concern semantic-consistency reviewer wording and
making the neutral review policy override historical roadmap wording.
After three independent reviews of this report, the existing reviewed sync
route advanced the checkout to `43313614ce6208daccb0d378d62e2329da7bec15`.
The final roadmap/goal reconciliation therefore uses that actual upstream base.

The substantive compiler delivery is `c16057a`: resource construction,
explanations/repair and request accounting were published together under an
explicit maintainer exception. Publication is established; full acceptance and
a successful product S3 are not. Earlier operators have their own published
evidence and must not be implemented again.

A fresh focused run on the unchanged compiler reproduced all three recorded S1
failures. It executed six cases: three passed, three failed, zero skipped, after
a Release build with zero warnings/errors. Actual evidence is retained in
`.buk/test-results/c561c28ad1fe44329badfcb2c3a04140/`.

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~aggregate layouts reject admitted-range overflow|FullyQualifiedName~conditional and argument-order failure cannot strand Take|FullyQualifiedName~owned collections reclaim nested storage owners'
```

- `BackendTests.aggregate layouts reject admitted-range overflow` expects
  ABI008 but reaches ABI011 first. Check the two distinct layout contracts and
  diagnostic precedence; changing an expectation needs contract evidence and
  retained coverage of the other bound.
- `MustDropUseTests.conditional and argument-order failure cannot strand Take`
  admits one case that its theory expects to reject. Identify the exact variant
  and ownership path before deciding whether binding or the fixture is wrong.
- `NativeTests.owned collections reclaim nested storage owners` fails source
  index 3 with MIR046 for an owned invocation without immediate disposition.
  Preserve the verifier: provide the legal construction/disposition path or
  reject unsupported source at admission, with retained positive reclamation
  and partial-construction evidence appropriate to the frozen contract.

This focused rerun is not a fresh full-suite result or a product receipt.

## Strategic judgment

The product direction still makes sense. Existing owners already implement much
of the needed language. Another compiler restart, a new harness framework, or a
new feature family would increase risk before the current composition is proved.
The correction is execution order and acceptance discipline.

1. **Restore the trusted baseline first.** Repair the reproduced failures, then
   settle the remaining resource/explanation acceptance from their inventories.
   A maintainer exception for an earlier publication is not standing permission
   to skip reviews or failed tests in a later slice. A green regression run also
   does not retrospectively establish every claim of that earlier delivery.
2. **Implement the closure freeze before expanding higher-order source.** The
   parser still collapses omission to Look and binding rejects inferred non-Look
   capture demand. The accepted design needs omission versus explicit `[]`,
   contextual parameter authority, nested/projected capture demand, and reuse of
   existing borrow/retirement/crossing rules. Native collection callbacks supply
   useful sequential acceptance before Beacon exists.
3. **Make ordinary sequential workloads the next product feedback loop.** Native
   path views, short IO/direct output and Iterator materialization can expose
   real language defects without waiting for scheduler breadth. Copy pipelines
   precede resource/lending materialization. Simplify Rift/Weave only through
   public admitted APIs, preserving cleanup and failure semantics.
4. **Attach work bounds to the boundary they protect.** The query checkpoint has
   real accounting and cancellation work, but still records gaps in recursive
   values, async preparation, import authentication/decoding and LLVM. Complete
   the relevant limits before advertising that boundary as bounded. Do not make
   every sequential Std improvement wait for all incremental optimization; use
   real workloads to select subsequent performance work.
5. **Keep source-free distribution independent of runtime breadth.** Artifact
   transport, persistent explicit trust, bounded import and fresh-process native,
   generic and borrowing consumers are a product lane once their actual identity
   and resource limits hold. Same-process producer deletion does not close it.
6. **Resume concurrency against the new source contract.** Reuse accepted Thread
   work; finish synchronization ownership/storage, runtime containment and
   completion ownership, Channel waiters and Beacon in dependency order. Linux
   execution remains an explicit target obligation. Keep const/meta, full typed
   JSON and the restricted-if human gate in their accepted later positions.

## Harness and autonomous execution

Canonical mirrors are reconciled with the existing freeze: the source standard
no longer mandates repeated Change/Take captures, grammar permits explicit `[]`,
and closure examples use the actual `MutableSpan.SplitAtMut` operation. Capture
lists still contain names; no capture initializer syntax or compatibility alias
is introduced. Concurrency fragments explicitly omit application outcome handling
and make no current compilation claim.

The current harness already binds prospective content, reviews, exact tests and
publication. Its current review policy uses at least three real independent
reports with collective lens coverage; a missing reviewer identity need not
deadlock a lens that another real reviewer can inspect. Keep those gates.

One operational gap is concrete: `identity -Check` can fetch on a clean checkout,
but `sync` requires a nonempty, reviewed local candidate. The workflow explicitly
does not support clean-checkout sync. A narrow harness follow-up should admit
safe clean fast-forward synchronization with ancestry, operation-state,
destination and untracked/ignored-collision checks; dirty candidates retain the
reviewed route. This is synchronization, not permission to publish unreviewed
work. Do not introduce a scheduler or another Git workflow.

The saved goal must replace the obsolete resource-only continuation, explicitly
authorize several successive slices, and distinguish an implementation blocker
from routine decisions. Ordinary engineering, focused repair, reviewer assignment
and selecting the next eligible obligation proceed autonomously. Human evidence,
missing credentials, destructive reconciliation, and actual platform restrictions
remain genuine limits. Missing review clearance never becomes a passing report.

The outer loop continues across commits and context compaction. A slice closes
only after its reviews, selected S3, commit and verified push. A blocked optional
human experiment permits independent work; a failed current candidate does not
permit mixing the next feature into an unreviewed publication.
