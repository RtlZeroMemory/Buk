# Risk-tiered slice reviews

**Owner direction, 24 September 2026 (decision W1).** Review depth follows risk.
Tiered review is the only review mode the harness admits. It computes the
minimum tier from the changed paths; a slice may declare a higher tier but never
a lower one. Receipts from the retired `strict` and `deferred-combined` modes
remain history and cannot be published.

## Tiers

| Tier | When (computed from changed paths) | Required reviews |
| --- | --- | --- |
| **C** | Any path under `language/`, `std/`, `src/Buk.Semantics/Projection/`, `src/Buk.Semantics/Imports/`, `src/Buk.Codegen/`, `src/Buk.Backend.Llvm/`, `src/Buk.Mir/` borrow/relations/async/admission owners, `lib/Std.Sys.*`, `status/compiler-primitives.json`, any path under `tools/`, `development/agent-workflow-profiles.json`, `development/validation-policy.md` (it owns the inert-path gate input) | Three distinct reviewers on distinct surfaces |
| **B** | Everything that is neither A nor C (most compiler and Std changes, agent configuration such as `.claude/settings.json`) | One final reviewer **plus** a mid-slice adversarial pre-review (`preReview`) |
| **A** | Only Markdown outside `language/`/`std/`, `tests/`, `roadmap/`, capability/project/architecture ledgers, `CONTEXT.md` | One reviewer |

The exact patterns live in `Get-ReviewTier` in `tools/harness-state.ps1`. That
function is the single owner. Change the patterns there and in this table
together. The harness takes the higher of the candidate's tier and the tier
that the base commit's own `Get-ReviewTier` computes for the same paths, so a
candidate that edits the function cannot lower its own tier. C paths match case-insensitively, so a spelling variant cannot lower
the tier. A requires every changed path to qualify, matched case-sensitively: a
`.md` file outside `language/` and `std/` (so `.claude/` Markdown such as skills
stays A), or a path under `tests/` or `roadmap/`, or one of
`status/project-state.json`,
`status/language-capabilities.json`, `status/stdlib-capabilities.json`,
`status/compiler-architecture.json` and `CONTEXT.md`. The MIR owners are the
files whose names start with `MirBorrow`, `Borrow`, `Relations`, `MirRelationInference`,
`MirAsync` or `MirAdmission`. The changed paths are the full base-to-tree diff
without rename detection, so a moved file counts at both paths.

The **pre-review** (tier B) happens once the slice's design and first vertical
path work, before the remaining breadth is built. It asks: "is this the right
owner, and which negative cases will break it?" Its report is recorded as
`preReview { reviewer, report }` in the final attestation. Finding problems
early is the point; do not run it at the end as a formality. The async sprints
are tier C and still require one, after their first milestone (decision AT8);
their attestation records it the same way.

## What every reviewer checks

Every review entry includes the exact lenses `spec-alignment`,
`strategic-maintainability` and `test-adequacy`. They are individual obligations
and are never satisfied by another reviewer's coverage.

- **Spec alignment.**
  - Derive expected behavior from the canonical owners, the slice spec and the
    [decision log](decision-log.md), not from the implementation.
  - Reject ad-hoc shims, misplaced intrinsics, duplicated owners, weakened checks
    and unapproved semantic drift, even when tests pass.
  - Apply [specification alignment and strategic fixes](agent-workflow.md#specification-alignment-and-strategic-fixes).
- **Strategic maintainability.** The repair sits at the owning mechanism.
  Siblings sharing the owner are checked. Standards are applied. Maintainer
  headers match the behavior. No dead or parallel paths remain.
- **Test adequacy.**
  - Reconstruct the [required scenario matrix](testing-strategy.md#required-scenario-matrix)
    from the contract and look for missing boundary classes, invalid-state
    neighbors and interacting ownership/phase paths.
  - Check that a revert or a plausible broken invariant would fail the tests.
    Compile-only probes do not prove runtime or cleanup claims.

Collectively the reports cover `correctness` and `architecture`, plus
`buk-source-ergonomics` when Buk source, language documents or standards change,
and `harness` when `tools/` or the workflow/validation policies change.

Each report:
- names its reviewer (real model and agent), the candidate tree identity it
  reviewed (`treeIdentity` from `identity`), its scope, the invariants checked
  and the commands run. A fix or rebase creates a new candidate; the recheck is a
  new report, possibly scoped to the delta, that names the new tree identity;
- gives each finding a location, impact, expected versus actual behavior, a
  reproduction or exact argument, the owner to fix and the missing regression;
- treats finding no defect as a valid result, but never counts an unperformed
  check as clearance.

Reviewers use the [review language policy](review-language-policy.md).

## Executable reviews

Reviewers may build and run focused tests and probe programs against the
frozen candidate (the writer is idle during review). They never edit tracked
files; scratch programs go under
`.buk/product-workers/<slice>/reviewers/<reviewer>/`. Every confirmed finding
must come with a failing test or reproduction the writer turns into a
regression. For Claude Code, use the `buk-reviewer` subagent
(`.claude/agents/buk-reviewer.md`) and the `buk-review` skill. Codex, Claude or
human reviewers are all valid; the report must name the real reviewer.

## Consolidation, repair and round limits

1. Preserve every original report. Consolidate findings into one ledger,
   deduplicate root causes, and verify each finding independently. Record it as
   confirmed, rejected-with-evidence, duplicate, or out-of-scope-with-rationale.
   Reviewer majority is not proof.
2. Fix confirmed defects at their owner. Behavioral fixes get a regression that
   fails before the fix, plus its negative neighbor.
3. The reviewer who owns a finding rechecks its repair. Reopen a whole surface
   only when its earlier analysis was invalidated.
4. **Round cap (W4).** A slice that is not clear after two review rounds, or
   after twelve working hours, is split. The clear part lands, and the rest gets
   a follow-up spec. Do not grind through twenty rounds. An async sprint applies
   the cap to its final review and the clock to each milestone, and splits only
   at a milestone boundary its spec marks as landable (decision AT8).
5. Zero unresolved confirmed in-scope findings, the required clear reports for
   the tier, current standards hashes and complete collective lenses together
   permit the attestation and the terminal S3.

## Attestation format

`buk.review.v1` JSON, admitted by `Read-ReviewEvidence` in
`tools/harness-state.ps1`. The template is in the `buk-review` skill
(`.claude/skills/buk-review/SKILL.md`). The harness rejects the attestation
unless:
- `schemaVersion` is `buk.review.v1` and `profile` is the validated profile;
- `baseIdentity`, `trackedContentDigest` and `treeIdentity` equal the candidate
  (`identity` prints them) and `goal` is nonempty;
- `paths` lists exactly the changed paths (no more, no fewer);
- `tier` is exactly the string `A`, `B` or `C` (compared ordinally) and not
  below the computed tier;
- `reviews[]` has at least 1 (A, B) or 3 (C) entries with that many distinct
  `reviewer` names. Each `reviewer` is one string without control or format
  characters, and the names must be distinct ignoring case;
- all reviewer names, lenses, verdicts and paths are compared ordinally, so
  invisible characters such as U+00AD or U+200B count as characters;
- each final report file contains the candidate's full `treeIdentity`;
- tier B has `preReview { reviewer, report }` with a nonempty report. A
  `preReview` on tier A or C is optional and checked the same way when present;
- the reviews' lenses together include `correctness` and `architecture`, plus
  `buk-source-ergonomics` when a changed path is Buk source (`.buk`), under
  `language/`, `std/` or `dogfood/`, `AGENTS.md`, `AI.md`, a Buk code standard,
  the `buk-stdlib` skill or a source-ergonomics/design-improvements document,
  plus `harness` when a path is under `tools/` or starts with
  `development/agent-workflow` (including the profiles) or
  `development/validation-policy`;
- `unresolvedConfirmedFindings` is present and empty;
- every review has verdict `clear`, a nonempty `report` file, the exact
  lenses `spec-alignment`, `strategic-maintainability` and `test-adequacy`, and
  `standards` naming exactly the required standards, each with `applied: true`
  (a Boolean) and its current lowercase SHA-256. Both Buk standards are always
  required; `development/fsharp-code-standards.md` is also required when an
  `.fs`, `.fsi`, `.fsx` or `.fsproj` file or that standard changed.

The receipt records the hashes of the attestation, every report and the
pre-review. `validate` re-admits the attestation after the profile ran, and
`land`/`publish` re-admit it against the receipt identity; any changed file or
standard rejects the receipt.

## Carry-over across a rebase

A review binds to the slice's patch identity (see
[rebase carry-over](validation-policy.md#rebase-carry-over)).
`land -Rebase` keeps the attestation for the rebased candidate, with no
reviewer recheck, when:
- the upstream commits since the reviewed base touch no slice path;
- the rebased candidate has the same patch identity;
- the attestation, reports and standards are unchanged.

The reports keep naming the reviewed tree, and the receipt records the reviewed
identity and the patch identity. When upstream touched a slice path, the
carry-over is refused: rebase manually, and the reviewers issue new reports
naming the new tree identity (possibly scoped to the rebase delta).

The [merge train](validation-policy.md#merge-train) applies the same rule at
each stack position: a member's attestation carries over when no path changed
between its reviewed base and the stack below it (upstream or an earlier
member) collides with its paths, and the stack with the member has the member's
patch identity relative to the stack below it. The train re-admits the review
snapshot taken at enqueue. Otherwise the train ejects the member, which then
needs a manual rebase and new reports. Truth claims are checked per member:
each member's attestation maps the claims its own position adds, to tests that
passed in the train's one S3.

When a capability state or evidence ID is new relative to the base, an
`evidenceClaims` entry must name exact test names that passed in that S3 (see
the [validation policy](validation-policy.md#settled-review-and-publication)).
