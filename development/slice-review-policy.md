# Three independent end-of-slice reviews

**Owner direction, 15 September 2026:** S13 and every later product slice use
three independent deep reviewers before publication. S12 and earlier deferred
receipts remain historical exemptions. The active harness mode is `strict`.
GPT Pro Web review is separate and remains deferred.

For future owner-authorized slices, the coordinator assigns one fresh task per
substantial slice. The executor performs implementation and branch-ready
publication; three independent reviewers are subagents inside that task. Main
branch publication remains a later serial coordinator step after handoff.
Review is at the completed slice boundary, not after each helper. The
[completion contract](../roadmap/autonomous-product-execution-goal.md) owns the
future Luna XHigh writer, Sol High reviewer and Astra coordinator assignments,
dispatch authorization and callback delivery. S20's retained publication is a
historical exception; current slices use the active completion contract.

For a harness change, assign explicit review of build input invalidation,
test/receipt integrity and measured performance across the three surfaces.
Reviewers check the frozen numeric gates and report misses as misses. The sole
writer fixes confirmed defects and rechecks only affected surfaces before all
three acknowledge the final identity. A strict terminal run occurs once after
that settlement.

## Assign three distinct surfaces

Give each reviewer the same frozen base/content/tree identity, complete changed
path inventory, its primary surface, canonical owners and finite tests. Initial
reports are independent of other reviewers' findings. Follow
[review language policy](review-language-policy.md): ask about exact invariants,
negative cases, resource transitions and phase boundaries. Seek counterexamples
and sibling-path defects, not endorsement of the writer's explanation.

For S13:

| Reviewer | Primary surface | Required depth |
| --- | --- | --- |
| 1 | Callable result contracts and source/API semantics | Result/access relations through context, aliases, closures and generics; ambiguity/bodyless rejection; consumed-environment escape; clear first-party source. |
| 2 | Mutable authority and resource lifecycle | Successive disjoint yields, surrendered storage, source invalidation, partial targets/residual inputs, exactly-once callback/resource cleanup across ordinary return, typed failure and panic. |
| 3 | Contract transport and native admission | HIR/MIR/substitution/projection/import identities, source-deleted consumers, malformed/forged facts, ABI/native parity, architecture/performance and the changed harness review/evidence boundary. |

Reassign these surfaces to the actual next slice; do not copy irrelevant S13
questions forever. Every reviewer examines maintainability and test quality
within its surface and independently applies
[specification alignment and strategic fixes](agent-workflow.md#specification-alignment-and-strategic-fixes).
Each report must cite the controlling specification/decisions and explain the
shared repair owner, sibling paths, spec-derived counterexamples and any
primitive/intrinsic justification; explicitly state when no such change exists.
Inspect writer assumptions rather than treating its interpretation or tests as
authority. Ad-hoc fixes and unapproved semantic drift remain defects even when
the implementation runs successfully.

Every review entry must include the exact lenses `spec-alignment`,
`strategic-maintainability` and `test-adequacy`. These three checks are individual, never satisfied
by another reviewer's coverage. The harness rejects any reviewer omitting them;
existing standards/report hashes bind the obligation to the settled candidate.
Labels and hashes do not prove analysis: consolidation must inspect the actual
reports and resolve unsupported claims. Together the reports must truthfully cover the existing
`correctness`, `architecture`, and triggered `buk-source-ergonomics`/`harness`
lenses. A label without the work cannot supply coverage.

All three apply and hash both Buk source standards and the F# standard when
required by the changed tree. Each report names its candidate, scope, checked
invariants, evidence and limitations. A finding gives location, impact,
expected/actual behavior, minimal reproduction or exact source argument,
responsible owner and missing regression evidence. Finding no defect is valid;
an unperformed check is not clearance.

## Test adequacy in every review

Independently reconstruct the [required scenario matrix](testing-strategy.md#required-scenario-matrix)
from the contract before accepting the writer's inventory. Inspect assertions,
reachability, failure injection and diagnostic specificity. Search for missing
boundary classes, invalid-state neighbors and interacting ownership/phase paths.
Propose discriminating counterexamples and have the sole writer execute them.
Check that the repaired defect or a plausible broken invariant would fail the
tests; success/compile-only probes and coverage percentages do not prove this.
Reports name checked cells, evidence, omissions and applicability reasons.
Confirmed missing in-scope evidence blocks clearance until supplied.

## Single writer, consolidation and repair

The executor remains the sole tracked writer and harness runner. Reviewers
stay read-only and may stage exact repro/test proposals under exclusive ignored
`.buk/product-workers/<slice>/reviewers/<reviewer>/` paths. The executor runs
them through the harness and returns the evidence. No competing build, formatter
or shared artifact mutation runs during review.

1. Preserve all three original reports. Consolidate findings into one ledger,
   deduplicate root causes and independently verify every finding. Record
   confirmed, rejected-with-evidence, duplicate, or out-of-scope-with-rationale.
   Resolve suspicions explicitly. Inconvenient in-scope bugs are not deferred
   merely to publish; reviewer majority is not proof.
2. Fix confirmed bugs/quality defects at their owning boundary and inspect
   sibling callers. Behavioral fixes need meaningful failing-before/passing-after
   regressions and relevant negative neighbors. Documentation/style defects
   use the appropriate check rather than meaningless unit tests.
3. Affected reviewers reinspect repairs and evidence. All three acknowledge the
   final candidate and relevant intervening changes. Reopen a full surface only
   when its earlier analysis was invalidated; do not force three full reviews
   after each tiny edit. Keep the original finding and resolution history.
4. Zero unresolved confirmed in-scope findings, three real final clear reports,
   current standards and complete collective lenses permit strict attestation
   and terminal S3. A failed gate is repaired; refresh invalidated reviews before
   the next settled gate. Record reports/hashes and dispositions in the handoff.

Reuse `buk.review.v1` and `Read-ReviewEvidence` in `tools/harness-state.ps1`.
Do not create another review framework, invent reports, reuse stale clearances,
or replace native/source-free/verifier tests with judgment. An unavailable reviewer
must be replaced by a real independent reviewer; missing required review blocks
publication, not unrelated implementation progress.

## Required worker-prompt footer

Before terminal S3/publication, freeze the completed slice candidate and launch
three independent deep reviewers, each owning the distinct surface specified
in this prompt. Use the designated reviewer model and reasoning effort from the
completion contract or an explicit current-slice exception; do not silently
inherit the executor's model. Give exact changed paths, canonical contracts, candidate identity
and test entry points. Require counterexamples, negative/malformed cases and
sibling-path analysis, including code quality. Each reviewer independently checks
`spec-alignment`, `strategic-maintainability` and `test-adequacy`: verify assumptions against the
canonical spec/explicit decisions and reject ad-hoc shims, misplaced intrinsics,
duplicated owners and weakened checks. Reports must give sources, repair-owner
reasoning and evidence; reconstruct the scenario matrix and challenge assertions,
negative injections, boundaries and interactions. A passing test alone is not
clearance. Keep initial findings independent;
you remain the only tracked writer and harness runner.

Consolidate all reports, deduplicate and independently verify every finding.
Record dispositions with evidence. Fix every confirmed in-scope defect at its
owner and cover behavioral fixes with meaningful regressions. Have affected
reviewers recheck repairs; all three acknowledge the final candidate and relevant
changes. Preserve original reports and the resolution chain. Use strict harness
attestation with current standards and all required collective lenses. Publish
only after three actual clear reports, zero unresolved confirmed findings and
the matching successful S3. Include review/report identities and findings in
your completion callback and handoff, then stop.
