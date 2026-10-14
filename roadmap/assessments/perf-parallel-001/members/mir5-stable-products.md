# MIR5 retained identity and read-slice implementation plan

This is the MIR5-g4 owner trace, not an implementation or reuse claim. The
typed walkers and metadata transport have the checkpoint evidence in the
[matrix](mir5.md). Stable product publication remains open.

1. `MirWork.IMirFamilies.Retained` exposes the existing executor decision
   (S5-R33). In-place and unmetered work report false. No identity preparation,
   source conversion, retained read log or retained key is needed in that mode.
2. `QueryExecutor.Evaluate` already accepts `current: T -> bool` to validate
   partially keyed retained body products. S5-R34 approves the narrow forwarding seam:
   is an optional `current` argument on the existing `EvaluateOrRaise` and
   `IMirFamilies.Product`, with unchanged lazy key/fingerprint, work replay,
   transience, cancellation, capacity and cutoff. The forwarding and four adapter
   facts are implemented; actual stable-map/read-slice consumers remain open.
3. A MIR family's key binds the function/component's existing stable identity
   and normalized intrinsic input. Its stored typed product includes every
   external read and its stable owner. The executor's `current` callback must
   validate these reads and complete recommit before any retained work replay.
   There is no independent product table, candidate registry or query executor.
4. Enumerate/rewrite identities through `HirIdentityRewrite.body` and
   `MirIdentityRename` only. Types come from `MirTypeKeys` and
   `SemanticTypeCatalog`; function keys come from `FunctionKeys`. Actual member
   slots under a stable type owner can be typed references (S5-R33), without
   reproducing projection's string spelling. Ambiguous, missing and unsupported
   owners refuse; unchanged raw IDs cannot supply missing identity.
5. A body's identity is scoped by its function owner. Local, cleanup and block
   identities remain scoped to that function; preserve the existing lowering
   numbering. Source endpoints use only `BodyReuse.encode/decode`, with explicit
   current source descriptors. Missing descriptors, another body's positions,
   changed coordinate domains or unsupported sharing refuse before publication.
6. Lowering's read surface includes positive and absent type/application/array,
   field/case, cleanup, function-passing, panic, slot and runtime-host rows;
   unresolved membership; Copy and view/lending callback results; builtins and
   Never. Existing helpers that consume whole tables remain complete dependencies
   until their actual lookup owner can expose a complete slice. A table-wide read
   cannot be replaced by an assumed reachable subset or an unlogged callback.
7. Contracts preserve own-SCC input and completed-callee output roles. Verification
   covers the body-free flow/borrow catalogs, per-function mutable/protected/
   constant/disjoint/projection facts, contract/body reads, physical value sharing
   and shared catalog accesses. R95 Refuse/Propagate/Scope stays in force until
   substitution products replay every catalog row and charge exactly.
8. The existing structural type catalog mutates memo/interner state. Stable key
   preparation must be observational at the owning discarded/lazy boundary;
   it cannot allocate new semantic rows, guess a generic parameter's owner,
   suppress mandatory identity validation or publish an incomplete catalog.
9. Qualification compares translated retained products to independently fresh
   retained products with full fields/hashes, diagnostics, work and admission.
   Cover earlier-body range/local shifts, unrelated declaration/import/structural
   ID shifts, generic/generated/associated/atomic/unsafe cases, missing and
   conflicting owners, sharing, negative reads becoming present and retry/revert.
   Separate actual one-shot driver/raw tests prove empty descriptor maps and no
   product records while preserving native/interface bytes, work and rejection.
10. Parallel work waits for the one reviewed BUDGET integration rebase. S5-R32
    Capture returns Complete or NeedsCanonicalResolution; all captures drain
    before affected closures resolve with fresh private factories in canonical
    root/demand order. The existing Query owner then publishes complete read/work
    receipts. Interrupted prefixes, domain cycle results and partial catalogs
    never become admitted products; acyclic work remains concurrent.
