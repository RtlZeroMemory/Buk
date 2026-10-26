# Risk-tiered slice reviews

**Owner direction, 24 September 2026 (decision W1).** Review depth follows risk.
Tiered review is the only review mode the harness admits. It computes the
minimum tier from the changed paths; a slice may declare a higher tier but never
a lower one. Receipts from the retired `strict` and `deferred-combined` modes
remain history and cannot be published.

## Tiers

| Tier | When (paths and exact Git blobs for mixed owners) | Required reviews |
| --- | --- | --- |
| **C** | Language/Std semantics, compiler contracts/ownership/verifiers, projection/imports, MIR, ABI/LLVM, trust/cache identities, unsafe Std, Std manifests/locks, publication/evidence gate code and controlling policies | Three distinct reviewers on three distinct surfaces; each reviewer names one surface |
| **B** | Ordinary compiler features, safe Std source, diagnostics, agent configuration and byte-identical performance refactors outside C owners | One final reviewer; no mandatory pre-review |
| **A** | Ordinary lowercase Markdown outside `language/`/`std/` and gate policies, tests, roadmap, capability/project/architecture ledgers, measurement tools and proven non-gate harness edits | One final reviewer |

Decision RT1 (26 September 2026) sets these distinctions. `Get-ReviewTier` in
`tools/harness-state.ps1` is the single classification owner; this table and
that owner change together. A coordinator may raise the floor, never lower it.
Byte-identical performance evidence does not exempt a critical owner from C.

The floor is the higher of the candidate classifier and the base commit's own
classifier for the complete changed-path set. The base definition runs alone in
an isolated runspace. New definitions receive the same exact Git blob sources
and modes; older definitions still receive their original path input. Thus this
gate change itself stays C against the published all-tools floor, and finer
tiers become available after it lands. No report or author declaration supplies
a non-gate proof. Renames are deletion plus addition; unignored files enter the
prospective tree. C paths match case-insensitively; A spelling stays case-sensitive.

C includes the canonical language/Std directories, primitive inventory,
projection/imports, HIR, Codegen/LLVM, all MIR owners, and compiler file families for
borrow/ownership/relations/tokens, authority/admission/verification/contracts,
cache/artifact identity/fingerprints, FFI/atomic/concurrency/execution/effects and
semantic type machinery. Mixed ownership-bearing binder owners (body/state,
argument/closure/construction/place/storage and function contracts/applications/
summaries, foreign/failure/pattern/type/interface/conformance completion) remain C.
Project authority, package/native compilation, host trust, scoped runtime domains
and numeric-policy evidence owners also stay C. `ExpressionInference` remains C
as the shared engine for structural type equations, callable contracts and
inferred constructor identities. Ordinary feature owners such as
`NumericBinding` and
`Diagnostics` are B. Query/session/source-free/compilation driver/memo owners
remain C because they carry admitted facts/identities. Exact finite patterns
live in the function; there is no blanket binder exemption.

Unsafe Std source owners stay C: `Std.Sys.*`, `Std.Platform`, `Std.Runtime`,
`Std.Sync`, `Std.Thread`, Kernel/Memory text/format. Other Std source is B only
when each existing source side is an authenticated ordinary blob without the
whole words `unsafe`, `trusted`, `primitive`, `ffi`, `extern`,
`builtin_representation` or `default_noop`. The scan counts plain modifiers,
attributes separated by trivia and comments/strings conservatively. An absent
side is valid for an addition/deletion; missing facts or existing unsupported
tree/gitlink/symlink entries stay C. Std manifests/locks remain
C for authority/native/import graph changes; ordinary package README files are A.

`tools/compile-scale.ps1` and `tools/generate-scale.ps1` are A. Unknown tools,
`harness-state.ps1`, `harness-train.ps1`, qualification/evidence scripts and
build/platform inputs remain C. In mixed `tools/buk.ps1`, A is proved only when
both scripts parse and their entire text outside existing, uniquely named
top-level non-gate functions is identical. The admitted names are `Show-Help`,
`Invoke-Measure`, `Invoke-Scale`, `Get-BukMeasurementCommand`,
`Assert-BukMeasurementTrace`, `Invoke-ArtifactClean`, `Get-ReceiptReferencedNames`,
`Get-TreeSize`, `Remove-TreeWithoutFollowing`. `Assert-CleanTarget` remains C:
compiler-image publication also uses it. Dispatch, parameters, help registration,
new/deleted/renamed functions, mode changes, parse errors, mixed-file additions/
deletions and ambiguity stay C. The highest floor wins in mixed candidates.

Controlling workflow/review/validation/testing/source-standard policies under
`development/` remain C. Other lowercase `.md` paths outside `language/`/`std/`,
`tests/`, `roadmap/`, the four named capability/project/architecture ledgers and
`CONTEXT.md` qualify for A as before.

A preliminary review is optional unless a ratified slice contract requires it.
Async sprints require one after their first milestone (decision AT8). When supplied, its
`preReview { reviewer, report }` and report hash remain part of the admitted
snapshot. It does not substitute for any final independent review.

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
5. Zero unresolved P1 findings (a P1 is wrong code, an internal error or a mode
   disagreement), the required clear reports for the tier, current standards
   hashes and complete collective lenses together permit the attestation and
   the terminal S3. P2/P3 findings do not block: they are recorded in
   `unresolvedConfirmedFindings`, bound into the receipt, and land with a
   follow-up card. Severity is the reviewers' recorded judgment; consolidation
   verifies it (downgrading a P1 to pass is a false clearance).

## Attestation format

`buk.review.v1` JSON, admitted by `Read-ReviewEvidence` in
`tools/harness-state.ps1`. `pwsh ./tools/buk.ps1 review-init -Profile <profile>
-SliceId <id> -Message "<goal>"` writes the mechanical skeleton (identities,
paths, tier, standards, report stubs naming the tree) after the candidate
freezes; reviewers fill identity, surface, verdict and findings, and replace
every stub (a stub carrying the placeholder marker is rejected). The filled
shape is in the `buk-review` skill (`.claude/skills/buk-review/SKILL.md`).
The harness rejects the attestation unless:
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
- a supplied `preReview { reviewer, report }` names a nonempty report;
- every C entry has a nonempty string `surface` without control or format
  characters; at least three surfaces are distinct after trimming and ignoring
  case. Each independent C reviewer names one surface; repeated reports cannot
  inflate its count. A/B reports need no surface field;
- the reviews' lenses together include `correctness` and `architecture`, plus
  `buk-source-ergonomics` when a changed path is Buk source (`.buk`), under
  `language/`, `std/` or `dogfood/`, `AGENTS.md`, `AI.md`, a Buk code standard,
  the `buk-stdlib` skill or a source-ergonomics/design-improvements document,
  plus `harness` when a path is under `tools/` or starts with
  `development/agent-workflow` (including the profiles) or
  `development/validation-policy`;
- `unresolvedConfirmedFindings` is present and carries no P1: each entry is
  `{id, severity}` with severity exactly `P1`, `P2` or `P3` (`blocker`,
  `major`, `minor` read as P1, P2, P3); a bare string entry blocks as a legacy
  P1. Non-P1 entries are bound into the receipt record;
- every review has verdict `clear` (no unresolved P1 on its surface), a nonempty `report` file, the exact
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
