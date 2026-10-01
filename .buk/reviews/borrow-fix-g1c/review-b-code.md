# Review: BORROW-FIX-G1C (b) code

Reviewer: claude-opus-5-5 (Opus 5.5)/buk-reviewer. Candidate base c1e2b386, head ad44572a.
Verdict: clear. (Condensed by the writer from the reviewer's hand-back.)

- F1 [non-blocking, pre-existing] The storage-owner predicate is computed twice: MirTransforms.primitiveWithWork `boxTypes` (own SemanticTypeGraph walk seeded from body.Types) and MirFacts.storageReachableTypes (seeded from effectiveTypes, used by MirFlowVerification.ownsStorage). The new iff shape depends on both agreeing; divergence would be a verifier ICE, not wrong code. Fix: MirTransforms should call MirFacts.storageReachableTypes.
- F2 [non-blocking, pre-existing] NativeThreadPlan.nativeThreadUses walks structured starts with its own stack loop and terminator list; RuntimePlan.structuredChildStarts reuses the canonical traversals. Backlog: one shared start walker.
- F3 [non-blocking] The panic-continuation shape check does not require a MirStorageReclaim of the owner after the LoadLocal-form cleanup; a dropped reclaim would be a leak (trap 103), not unsoundness.
- F4 [non-blocking] LlvmConcurrency.fs:762 `List.take captures.Length` on ParameterPassing[target] would throw ArgumentException rather than invalidOp if short; verified MIR prevents it.
- Checked: no new fail-open arm (FactProducerGate); the MirFlowVerification change is an exact partition, not a widening; the WC-17 and CS-24 invalidOp guards are unreachable from source (plan and fit check share structuredCaptureEnvironment; Thread.Spawn admits only Take/copied captures, SEM297/SEM227 otherwise; Take maps to PassByValue); LoadLocal and Transfer operands lower identically in LlvmPrimitives; headers accurate; no FS1182.
