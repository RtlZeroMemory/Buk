# BORROW-TYPED-EDGES-001 architecture review

Reviewer: independent GPT-6.1 Sol architecture/standards reviewer. Read-only review of the frozen working diff against `14654d0b5e67caa56f877444ff30302c48983989`; no builds, tests or compiler probes executed by this reviewer. Applied ponytail's existing-owner/root-cause review guidance.

Confirmed blockers: none found within the assigned surface. Optional improvements: none required.

## Specification alignment

The moved `CallableContract.satisfies` in `src/Buk.Semantics/SemanticModel.fs:1689` retains the existing binder contract: modes/types, invocation, scoped/escaping, unsafe obligation, effects/blocking, execution, allocation, panic/trap, runtime entry, completed EL1/RE3 relations and access summaries. HIR/MIR now use that same owner, including the previously missing MIR effect conjunct. `argumentAdmits` preserves bidirectional outer Change-slot admission and the existing scope exception specified by `language/callables.md:40`. HIR/MIR separately inspect underlying local/field/MutView slot types rather than trusting the retyped passed expression.

`ClosureBinding.refineValue` changes consumer expression contracts and recursively normalizes result-producing match/catch/transfer handoffs; it leaves declared direct/interface/callable signatures intact. Bounded-interface HIR/MIR result admission uses the complete predicate. LLVM rebuilding is gated by semantic callable kinds and remains elementwise within the existing callable ABI owner, with the MIR admission boundary supplying contract legitimacy.

Authenticated Never arms retain their type, are admitted by HIR, and lower to evaluation plus an unreachable terminator without storing a nonexistent join payload. This agrees with `language/types.md` and `language/control-patterns.md`. Runtime callback context comes from the authenticated Scope application; live thunk failure inference remains separate. Existing signature, Direct execution, sendability, capture and concrete outcome checks remain in place.

## Strategic maintainability

There is one callable compatibility owner and one result-handoff normalizer; the superseded ClosureBinding and verifier algorithms are removed. No general conversion framework, compatibility route, primitive, production reflection, cache change or contextual Copy/MustDrop-policy change was introduced. Generic/interface result substitution remains owned by existing phase catalogs. No oversized-function or exception allowance grows; the changed fact-producer allowlist removes the deleted partial successor walker.

`MirMaterialization.fs:3167` computes entry reachability only when specialization collapses a failure edge. It uses total `MirTerminator.blockSuccessors`, preserving all reachable sibling edges and their original block IDs. Removing unreachable conversion chains does not relax `MirInvokeSuccess`/`MirInvokeFailure` producer lookup and dominance checks (`MirValueVerification.fs:2394`, `:2420`), which remain independently enforced.

## Test adequacy and evidence limit

Inspected focused HIR/MIR malformed callable-result/effect/interface controls and valid siblings; bidirectional field/MutView Change controls; existing malformed invoke target/shared-target/wrong-edge controls; semantic Never orders/trap/mismatch/borrowed neighbor; native callback selection, real catch, Scope body/error/terminal cleanup, and MapError zero/one/many/real-failure counters. Artifact-only callable/generic consumers use the existing source-removal and compilePublishedSourceFree owner, including a missing-bound consumer rejection. These distinguish the repaired invariants from mere compilation or constant exit success.

The manifest reports 156 focused tests passing and the isolated baseline missing-effect experiment; I did not independently execute those runs. Final evidence supplied by the writer: combined run 5,899/5,900 passed, with the sole stale Never-match SEM064 expectation corrected in the test header and its focused replacement passing 1/1 (the separate SEM130 catch expectation remains). Matrix store: 2,903 records, 2,806 ok, 54 unsupported, 43 known failures, no error-class records. Snapshot comparison: 3,087 records, 14 intended changes, 3,073 identical. Final truth, format, architecture (including 46 self-test rejections), locks (10 current), scalar and diff checks pass. Production is unchanged since the inspection; this documentary evidence update does not constitute another source-review round. Final candidate tree identity awaits report/document finalization.

Standards applied: `development/fsharp-code-standards.md` SHA-256 `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`; `development/buk-code-standards.md` `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`; `development/greenfield-rules.md` `6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d`; `development/review-language-policy.md` `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953`. Production Std is unchanged, so the Std-authoring skill is not applicable.

