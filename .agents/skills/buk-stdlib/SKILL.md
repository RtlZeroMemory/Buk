---
name: buk-stdlib
description: Write or review Buk standard-library source and public APIs using the repository's final source conventions, semantic numeric constants and publication evidence. Apply to Std packages, target variants and generated production Buk.
---

# Buk Stdlib

Read [Buk Stdlib code standards](../../../development/buk-stdlib-code-standards.md)
and [Buk source code standards](../../../development/buk-code-standards.md).
Language owners define semantics; these standards define first-party source.

Use expected-contract inference and existing protocols. Integer literals with
value 0, 1 or 2 may appear anywhere (decision D5 in the
[decision log](../../../development/decision-log.md)); every other numeric
literal belongs inside a named const initializer. Constants name semantic roles,
not digits. New library capability is written in Buk, not as compiler intrinsics
(decision P5).
Do not delete authority, cleanup, first-class scope or native obligations to make
source shorter. Repair a required compiler owner instead of keeping ceremony.

Apply [specification alignment and strategic fixes](../../../development/agent-workflow.md#specification-alignment-and-strategic-fixes).
Research ambiguous semantics and ask the coordinator/owner about unresolved
material choices before dependent work. Do not infer design from a workaround
that happens to compile. Repair the shared compiler owner instead of adding a
Std shim, duplicate algorithm or intrinsic for missing ordinary language support.

Follow the live [review policy](../../../development/slice-review-policy.md) and
[validation policy](../../../development/validation-policy.md). Every reviewer
checks spec alignment, strategic maintainability and
[test adequacy](../../../development/testing-strategy.md#required-scenario-matrix)
within its surface, including misplaced intrinsics and unsupported assumptions,
and records actual negative/boundary/failure evidence, not only compilation.
Apply/hash the required standards; missing review is never clearance. Historical
exceptions and task schedules do not belong in this skill.

Std follows the architecture and de-shimming program (decisions SB1–SB15 in the
[decision log](../../../development/decision-log.md#2026-09-24-std-architecture-and-de-shimming-program-std-arch-001))
and the package chain in [package architecture](../../../std/package-architecture.md):

- **No lying API (SB6, SB6a).** Never export a placeholder (code whose
  exported behavior is a no-op, such as pretending to run work), a raw `extern`
  outside the Sys ABI base packages, or a public field on a guard or resource
  type. A `@trusted(...)` bridge whose stub body the compiler lowers is not a
  placeholder. Ledger rows claim only what tests show.
- **Std use and adoption list (SB8).** A feature slice lands the Std change its
  "Std use" section names. When Std must use a stand-in for a designed but
  unimplemented feature, add the stand-in to the adoption list of the slice
  that owns the feature; do not write a TODO comment.
- **Thin generic shells (SB15).** Where the generic part of a Std API is only
  dispatch, write a non-generic core and a thin generic shell over it (as
  TEXT-001's formatting does). Capsule size is a reviewed metric: record the
  numeric-policy session imports before and after a slice that adds generic
  code, and respect the capacity rule in the roadmap's cross-lane table.
- **Language changes migrate Std (SB7).** An idiom change arrives with its
  canonical fix already applied to `lib/`; keep `lib/` free of canonical-fix
  findings.

The pre-D5 [modernization plan](../../../roadmap/history/stdlib-modernization-plan.md)
is historical. Use only
`pwsh ./tools/buk.ps1` for repository operations. This skill grants no additional
publication authority and does not launch an executor.
