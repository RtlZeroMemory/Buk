# FN7 hardening (BP-R170), CLOSEOUT-TRUST, worktree borrow-closeout-trust-001

Trust root: the producer signature (process signer, or the store reseal). A key holder can ship any
native code, so a native-only contract stays as trusted as that code. Full re-verification is DIST-001.

## 1. Capsule cross-check (BKI253)
- Existing path: a capsule template reaches the consumer as HIR (ImportedGenericHir), is lowered,
  and its published contract is Explicit there. The export check (BorrowExports.verifyResultContract)
  re-infers the template's result relations from that MIR and requires the declared ones to cover
  them (statedCovers). That is the re-derivation; no new pipeline.
- Measured before the fix (generic twin `Pick[T]`, re-signed contract that drops the exclusive
  and/or backing source over `right`): refused, but as SEM358 with no file. That is the source
  program's diagnostic, which owner decision 9 (borrow-solver.md) forbids for a producer's fact.
- Fix: P6 at SemanticGeneric admission, before the borrow verifier
  (MirSummaryScheduler.capsuleContractProblem, beside P6's capsule access check): re-infer each
  imported Explicit template under its own and its slot reading; if no reading covers, BKI253
  "published relation contract of capsule template <declaration key> omits a fact its body
  produces". A reading inference cannot describe is left to the verifier (still fails closed).
  (A first attempt relabelled the export check's SEM358; the g10b/total-verify subset snapshot
  showed it turned genuine source-free cases into internal errors, so it was replaced.)
- Weaker = an inferred exclusive, shared, backing or prior fact the declaration does not cover
  (statedCovers, RE1 upper bounds). A stronger contract (extra invalidation) stays admitted.
- Regression: TrustBoundaryTests "a re-signed capsule contract weaker than its body ...": three
  weakened contracts, each with the consumer and the violation; the twin runs 42 source-free and
  its violation stays SEM202; the stronger contract is admitted and runs 42.
- Route: FuzzBki.reseal now cascades a renamed relation through content-addressed capsules
  (decoded, relation lists renamed, re-encoded, renamed, references rewritten).

## 2. Contract-to-body binding (already bound; argument plus test)
- In the `.bki`: each declaration names its relation sections by content hash and its native
  symbol (CodeSymbol); the manifest signs every section hash; a capsule declaration must agree with
  its executable definition (BKI229). So one signature cannot cover a contract moved to another
  function: swapped under the original signature is BKI302, re-signed by another signer BKI404.
- `.bki` to objects: one producer run emits both; the store authenticates interface and objects as
  one HMAC unit ("an interface or object from another validly signed entry never pairs with this
  one", LibraryArtifactCacheTests). No route pairs a `.bki` with objects of another build.
- No per-function digest is added: it would bind nothing the signature does not already bind,
  and a key holder can sign any digest.
- Test: TrustBoundaryTests "a relation contract swapped onto another function ..." (Pick/PickView).

## 3. F3s structural Disjoint rows (trusted signer, SplitBoth twin)
- Measured: past-arity is BKI223 (validateSignature); unknown field and empty field reached the
  consumer as MIR061; a whole parameter root (empty path) reached the borrow check (a spurious SEM202).
- Fix: Projection.disjointPlaceMismatch at import (SourceFreeDependencies, beside BKI223): each
  Disjoint place is result-rooted, has a non-empty path of non-empty names that exists in the
  declared result type (ProjectionIndexVerify.validResultPlacePaths, shared with the parameter
  path walk) and is the target of an exclusive fact in the same contract. Refusal: BKI255 with the
  declaration key.

## 4. Allocator-role row
- Measured: the MIR063 seal did not cover parameter roles; the gap pin still admitted the relabel.
- Fix: EventEffectAuthority.ParameterRoles, sealed at capture from the lowered (verified HIR) body,
  extended by afterInstantiation, checked for every function and template: relabel is MIR063.
- The pin becomes the refusal test with its admitted twin; the census row is closed by script.

## 5. Residual statement
trusted-base.md and FN7's row: "a party holding the producer signing key can ship arbitrary native
code; borrow contracts are as trusted as that code", plus what 1-3 now guarantee.

Evidence: focused (both modes), corpus (shadow-assert), full matrix snapshot, parity sample, check.
