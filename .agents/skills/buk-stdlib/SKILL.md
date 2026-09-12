---
name: buk-stdlib
description: Write or review Buk standard-library source and public APIs using the repository's final source conventions, semantic numeric constants and publication evidence. Apply to Std packages, target variants and generated production Buk.
---

# Buk Stdlib

Read [Buk Stdlib code standards](../../../development/buk-stdlib-code-standards.md)
and [Buk source code standards](../../../development/buk-code-standards.md).
Language owners define semantics; these standards define first-party source.

Use expected-contract inference and existing protocols. Numeric literals belong
only inside named const initializers; constants name semantic roles, not digits.
Do not delete authority, cleanup, first-class scope or native obligations to make
source shorter. Repair a required compiler owner instead of keeping ceremony.

When review policy is `deferred-combined`, the writer applies every applicable
standard and records exact hashes in the harness attestation; no per-slice review
or rereview is required. Preserve real reports without inventing clearance. A
combined review follows S08; `strict` mode restores independent-report enforcement.

For the final migration follow the exhaustive package/target inventory in
[the modernization plan](../../../roadmap/stdlib-modernization-plan.md), including
implemented Runtime code and all sources added during the goal. Use only
`pwsh ./tools/buk.ps1` for repository operations. This skill grants no additional
publication authority and does not launch an executor.
