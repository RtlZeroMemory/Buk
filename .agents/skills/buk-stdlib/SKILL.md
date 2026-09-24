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

For the final migration follow the exhaustive package/target inventory in
[the modernization plan](../../../roadmap/stdlib-modernization-plan.md), including
implemented Runtime code and all sources added during the goal. Use only
`pwsh ./tools/buk.ps1` for repository operations. This skill grants no additional
publication authority and does not launch an executor.
