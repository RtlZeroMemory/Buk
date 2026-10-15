# FRONT5 shared HIR walker consumption

13 October 2026 (Asia/Tbilisi). FRONT5-g4 consumes the exact source authorized
by S5-R28. This is the raw translation foundation for H1–H4; it does not
implement retained HIR products or alter admission.

## Exact source

`src/Buk.Semantics/Hir/HirIdentityRewrite.fs`, its project/architecture entries
and the complete six-fact `HirIdentityRewriteTests` class are copied verbatim
from MIR5 commit `bbc289efb2caae689d5dbcf1d59014f8ad75dfe5`. The test class stays
in the existing `MirLocalNumberingTests.fs`, covered by its existing narrowing
`Category=MirIdentity` affinity.

Only S5-R10's `BoundRewrite`/`IdentityMapping` visibility, `atomicPlan`, shared
`scalarTerm`, and `SemanticIdentity.scalarTerm` delegation are copied from
`e5cc0dda89cb4a6c1727c7428fe5aa0d4db6b652`. The displaced scalar-term traversal
and its unused leaf wrappers are deleted in that exact diff. No MIR, key,
application-alias, transport or scheduler implementation is copied.

The shared work-stack traversal rewrites raw typed headers, parameters,
expressions, statements, patterns, cleanup/failure/unsafe facts and ranges.
Observing and refusing mappings use the same traversal. `HirVerification`
retains exclusive admitted-value construction. No production call to the new
walker is added at this checkpoint, so ordinary compilation adds no walker work.

## Executed evidence

- Release rebuild: zero warnings and errors; format reports all files unchanged.
- Focus: 67/67, zero skips, TRX `ecf8019e2d194bebb4006764b0ae0d0b`.
  Executed classes are the six shared walker facts, 13 `BodyReplayTests`, and
  48 `ImportFactsTests` rows. The initial filter also named nonexistent classes;
  those names establish no evidence. A corrected owning-neighbor run follows.
- Frozen owning neighbors: 133/133, zero skips, TRX
  `751a2d65ac6345b9817d112c46cb0ac7`. Actual results are `BindingHirTests` 71,
  `BodyReuseParityTests` 23, `HirCallSummaryTests` 9, `HirVerifierTests` 17,
  shared walker 6 and `MirLocalNumberingTests` 7. The filter's nonexistent
  `BinderNodesTests` name proves nothing.
- Check passes: truth, links, format, verified build, architecture, locks,
  scalars and diff. Its architecture rows are 33/33, no skips, TRX
  `aab6ecf659264bb4947f7ade92974bb2`. The final record update receives a final
  checkpoint check before commit; its result stays in `r28-final-check.log`.
- The first corrected neighbor run executed 133/133 with zero skips, but the
  harness refused evidence because this document and the matrix changed during
  execution. That run is not clearance; the frozen selection must be repeated.
- The first `trx-summary` invocation used the positional spelling in CONTEXT
  and was refused by parameter binding. The actual harness requires `-Trx` and
  `-Output`; the corrected command generated the durable summary.

Raw patch, build/format/test logs and the summary remain under
`.buk/front5-g4`. The walker text and copied class were compared with their
named Git source. No whole-member, corpus, numeric or S3 clearance is implied.

## Remaining owning work

Driver HIR follows final binding and executable/library selection. Lowering's
existing body producer reads completed function facts, declared module/key
ownership and unsafe sites. Verification prepares normalized facts once, then
checks ordered program predicates before body ownership. Its context also owns
mutable substitutions, crossing state and the unsynchronized summary oracle.

Retained products therefore require complete stable identity/range translation
and actual kinded fact reads before hit claims. A successful raw walk is neither
an admission witness nor evidence that those dependencies are complete. H1–H4,
fine binder reads, R125 repair and T5.2 remain open.

The coordinator confirmed one shared semantic-to-stable resolver and requested
the actual minimum domains and producer reads before freezing its owner/API
with MIR5's successor. FRONT5 sent Type/Field/Case/Function/Body/Local/Cleanup/
Interface plus BoundFunction's Conformance domain; range mapping stays at
BodyReuse. Existing FunctionKeys, SemanticTypeCatalog and MirTypeKeys remain
key producers. No independent resolver implementation has begun.
