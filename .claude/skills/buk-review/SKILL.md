---
name: buk-review
description: Run the risk-tiered independent review of a Buk slice candidate - pick surfaces, launch buk-reviewer subagents in parallel, consolidate and verify findings, and write the buk.review.v1 JSON the harness requires. Use before validate/land, or when asked to review a Buk branch, PR or diff.
---

# Tiered review for Buk slices

The policy is `development/slice-review-policy.md`; its "Attestation format"
section lists every check `validate`, `land` and `publish` apply to the JSON.

## 1. Freeze and classify

- Commit the candidate, then run `pwsh ./tools/buk.ps1 identity`. Record
  `baseIdentity`, `trackedContentDigest` and `treeIdentity`.
- Generate the attestation skeleton with `pwsh ./tools/buk.ps1 review-init
  -Profile <profile> -SliceId <ID> -Message "<ID>: <one line>"` (identities,
  paths, tier, standards, report stubs). Reviewers replace every stub; a stub
  left in place is rejected at admission.
- Run `pwsh ./tools/buk.ps1 context` to get the computed tier (A/B/C) and the
  changed paths.
- Required reviewers per tier:
  - **A:** 1.
  - **B:** 1 final; no mandatory `preReview`.
  - **C:** 3 distinct reviewers on 3 distinct named surfaces.

## 2. Choose surfaces (tier C: three distinct; B: one broad)

Derive each surface from the slice's risk, not from a fixed list. Typical
splits:
- **Semantics/source:** spec alignment, source ergonomics and diagnostics, with
  negative cases from the canonical doc.
- **Ownership/resources/phases:** borrow and ownership transitions, cleanup on
  every exit, HIR/MIR/verifier consistency.
- **Transport/native/evidence:** projection and `.bki`, ABI/LLVM, source-free
  consumers, test adequacy and harness evidence.

## 3. Launch reviewers in parallel

Launch one `buk-reviewer` subagent per surface in a single message. Each gets:
- the identity triple;
- the full changed-path list;
- the slice spec path and canonical owners;
- its surface and the focused test entry points.

Keep initial reviews independent: do not share other reviewers' findings.
Reviewers may run focused tests read-only (the writer is idle during review).
They must not edit tracked files.

## 4. Consolidate

- Keep every original report under `.buk/reviews/<id>/<reviewer>-r<round>.md`.
- Deduplicate findings and verify each one yourself. Record each as confirmed,
  rejected-with-evidence, duplicate, or out-of-scope-with-rationale.
- Fix confirmed findings at their owner, with a regression that fails before the
  fix.
- Send the affected reviewer only the repair diff and the finding to recheck. Do
  not reopen whole surfaces for small edits.
- Every report names the tree identity it reviewed. A fix or a rebase changes
  the identity: the reviewer's recheck is a new report (it may be scoped to the
  delta) that names the new tree identity.
- Round cap: a slice not clear after two rounds is split (W4). Land the clear
  part and write a follow-up spec for the rest.

## 5. Write the attestation

`.buk/reviews/<id>/review.json`:

```json
{
  "schemaVersion": "buk.review.v1",
  "profile": "stdlib-core",
  "goal": "<ID>: <one line>",
  "tier": "C",
  "baseIdentity": "…", "trackedContentDigest": "…", "treeIdentity": "…",
  "paths": ["<every changed path, exactly as identity lists them>"],
  "preReview": { "reviewer": "claude-opus-5-5/buk-reviewer#pre", "report": ".buk/reviews/<id>/pre.md" },
  "reviews": [
    { "reviewer": "claude-opus-5-5/buk-reviewer#1", "surface": "semantics/source", "verdict": "clear",
      "lenses": ["spec-alignment", "strategic-maintainability", "test-adequacy", "correctness", "architecture"],
      "report": ".buk/reviews/<id>/r1-final.md",
      "standards": [ { "path": "development/buk-code-standards.md", "sha256": "…", "applied": true } ] }
  ],
  "unresolvedConfirmedFindings": [ { "id": "F2", "severity": "P2" } ],
  "evidenceClaims": [ { "path": "status/language-capabilities.json", "id": "lang.x", "claim": "state:implemented", "tests": ["<exact passing test name>"] } ]
}
```

- **Standards.** Each review lists every required standard with its current
  SHA-256:
  - both Buk standards always;
  - the F# standard when an `.fs`/`.fsi`/`.fsx`/`.fsproj` file or that standard changed.

  Compute hashes with `(Get-FileHash -Algorithm SHA256 <path>).Hash.ToLowerInvariant()`;
  the harness requires lowercase hex.
- **Lenses.** Collectively cover `correctness` and `architecture`. Also cover
  `buk-source-ergonomics` when Buk source, language docs or standards changed,
  and `harness` when `tools/` or the workflow/validation policy changed.
- **Reports and reviewers.** Every final report file contains the candidate's
  full `treeIdentity`; after a fix or a manual rebase the recheck is a new report
  naming the new identity. `land -Rebase` carries the reviews over by patch
  identity when upstream touched no slice path, so no recheck is needed then. Each `reviewer` is one string without control or format
  characters, and names must be distinct ignoring case. The harness compares
  tier, reviewer names, lenses, verdicts and paths ordinally: `tier` is exactly
  `A`, `B` or `C`, and invisible characters (U+00AD, U+200B) count.
- **Optional preliminary review.** Omit `preReview` when none ran; A/B do not
  require it. A supplied nonempty report remains hash-bound. For C, every entry
  has a nonempty `surface`; three are distinct after trimming/ignoring case,
  without control/format characters. Each C reviewer names one surface; repeated
  reports cannot inflate its count. A/B need no surface field.
- **Honesty.** Name reviewers by their real model and agent. Never author a
  report yourself and label it independent. A missing review blocks landing.
