# BORROW-FIX-G3B2 backlog

- Split to G3b-3: statement-scoped reclaim (s06, v05, st01-st07) and IE-35/FR-27 with-update multi-field retirement (HANDOFF.md).
- The residual-cleanup admission in BodyBinding.patternTemporaryProblem mirrors MirLowering's `remaining`/`cleanupCases` conditions by hand (exact cleanup, case field types); one shared fact owner would keep them from diverging. (implementer)
- A union cannot declare @cleanup (SYN043); md13's file name predates that finding, its header says so. (implementer)
- Review (b) F1 / (a) F2: binder `residualCleanup` restates MIR's `validCaseFieldCleanup`/`remaining`; move the field predicate into one owner both sides call. (.buk/reviews/borrow-fix-g3b2/review-b-code.md, review-a-rules.md)
- Review (b) F2: pre-existing MIR055 internal error on `Make(take v) is not .Wanted(_)` / `match Make(take v) { _ => 42 }` with `Choice[T]` in a generic body: binder `isMustDrop` treats an unconstrained T as not MustDrop (generics lane). (review-b-code.md; probes review-b-opus1\p5, p7)
- Review (b) F3: `exactCleanup` maps a cleanup-resolution `Error` to "no exact cleanup" while `completeOwnerPattern` maps it to "has cleanup"; pick one direction. (review-b-code.md)
- Review (a) F3 / (c): BooleanTests "transitive MustDrop residual fields" no longer exercises MIR055; MIR055 coverage remains in MirVerifierTests and MustDropUseTests; it asserts the ID only, not the location. (review-a-rules.md)
- Review (c) F3: md13 ID shared by two files (md13-is-exact-cleanup-union-temp holds a struct); md13-is-struct-temp-refutable-binding has no corpus twin. (review-c-tests.md)
- Review (c) F4 / lander probe m07: pre-existing internal error `use c = Plain(); return match c { _ => 42, };` gives HIR047 "active cleanup owner escapes return" (ConsumerVerification) on base and candidate. (review-c-tests.md; lander-probes2\m07)
- Review (c) F1/F2 remainder: `let b = Plain() is Cell { Value: 42 };` (SEM166) and while-is / `and`-chain Close counts are not pinned as cases. (review-c-tests.md)
