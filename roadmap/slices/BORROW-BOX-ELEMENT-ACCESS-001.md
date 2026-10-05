# BORROW-BOX-ELEMENT-ACCESS-001: Read Box payloads through checked places

Implement supported non-consuming Box.Get access through field and checked
element places, including a fixed array of Box[Span[u8]] passed through generic
Take identity. Preserve payload backing, receiver authority and exactly one
final reclaim. This completes PR51's payload-access obligation under BA1;
BF-G10R2 restricts owners inside Box payloads, not arrays containing Box.

Owners: StorageBinding's unary operation contract and BodyBinding's borrowed
storage receiver dispatch; PlaceBinding, bound/HIR/MIR place facts, borrow
forwarding/admission and LlvmPrimitives' existing Box.Get implementation are
the affected consumers. Reuse these owners and representations.

Scope and finite expected outcomes are in the
[manifest](../assessments/borrow-box-element-access-001/manifest.md).
Look Box parameters, generic direct Box arguments, element Take, consuming Box
iteration and nested Box payload admission retain their existing restrictions.
No new primitive, second operation route or weakened admission is authorized.

One writer; three independent GPT-6.1 Sol reviews of semantics, architecture
and observed outcomes. Preserve a fresh exact-input base, execute bounded
corpus/smoke/architecture and affected tests, whole matrix and full comparison.
Deliver one completed reviewed PR; the orchestrator reviews and merges.
Status: implemented in this PR; no landed claim. Executed evidence and review
dispositions are in the [assessment](../assessments/borrow-box-element-access-001/README.md).
