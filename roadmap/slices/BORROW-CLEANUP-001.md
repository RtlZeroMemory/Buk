# BORROW-CLEANUP-001: borrowed storage and cancellation ownership

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Parent | [BORROW-FIX-ROUND-001](BORROW-FIX-ROUND-001.md), G4 bindings |
| Status | implemented in this PR; owner review/merge pending, no automatic landing |
| Base | `9b15c9dc5f7655daeb11007c2eaa299cfd072c07` |

Final backing belongs to its owner exactly once. Change lends the caller's
slot: replacement reclaims the old value, while the caller retains final
ownership of the replacement on return and cancellation. Untaken pattern
bindings borrow storage and held write tokens; they neither reclaim backing
nor transfer exclusive tokens.

The canonical contracts are [ownership](../../language/ownership.md),
[borrowing](../../language/borrowing.md),
[async execution](../../language/async-execution.md), BA1/BA10 and BF-G4A in
the [decision log](../../development/decision-log.md). The implementation
owners are PatternBinding/BodyBinding, MirCleanupVerification,
MirTransforms, MirFlowVerification, MirAsync and LlvmAsyncFunctions.

Acceptance requires counter-based normal and forced-cancellation replacement
tests; genuine callee-owned local/Take storage and semantic cleanup controls;
borrowed List/OwnedArray observations with nested/generic and controlled-exit
neighbors; located SEM207 for g4b r5/t1/t4; exit 42 for g4b z11 and ib01;
malformed mixed borrowed/owned MIR rejection; no weakened transfer verifier.
The three oversized functions bindCondition, primitiveWithWork and addReclaims
must shrink or hold relative to this base.

The base build and whole store/probe snapshot precede compiler edits. Final
evidence includes one whole corpus, borrow smoke plus RuntimeCancellation,
MirAsync, MirVerifier and BindingHir, architecture/fact-producer gates, store,
candidate snapshot and classified comparison. Three independent reviews cover
semantics, architecture and observable evidence. The owner's supplied Sol PR
contract authorizes one PR through slice-pr and requires stopping before merge.

Excluded: small1 match-result MIR032, INTERNAL1 c03/u02/u03 alias joins,
BA10 read-only precision, whole-slot mutation through aliases, new failure
relations, nested Box payload support and diagnostic redesign. Their existing
failure marks remain visible; this slice does not close their findings.

Executed evidence and the three clear independent reports are in the
[slice assessment](../assessments/borrow-cleanup-001/README.md). The native
oracle confirmed the base's duplicate replacement release (exit 71) and the
repair's exact backing/cleanup counts. Final tests passed 5164/5164 with no
skips; store 2879 has 2769 ok, 54 unsupported and 56 preserved known failures;
the 3063-case comparison has 88 classified differences and no lost acceptance
or new internal error. Format and diff checks passed.

Native evidence reaches the pre-invocation Yield cancellation and pending
callers. The callee's pending-Yield plan has MIR coverage only. Published
generic package coverage has source available; no artifact-only claim is made.
