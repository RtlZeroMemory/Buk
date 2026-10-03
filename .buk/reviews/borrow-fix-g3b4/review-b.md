# Review BORROW-FIX-G3B4 (b) code
Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate head 01ad1a95, base 8f05349f. Probes: F:\Buk-worktrees\borrow-fix-g3b4-scratch\rev-b-1.
Verdict: clear.

- F1 [major, non-blocking]: the rebuild evaluates Copy replacements before non-Copy ones regardless of field order (probe b). Unstated in the spec; record it or keep field order.
- F2 [minor]: types.md sentence understates the rule (any non-Copy replacement of an exact-cleanup owner is SEM118; the owner's own @cleanup body admits the rebuild).
- F3 [minor]: the final SEM118 message also fires for non-cleanup ViewStruct/Opaque owners; the rebuild checks run before transfer(), so a Look-only operand gets them before its real transfer error.
- F4 [minor, tests]: may-panic case header wording; no positive all-replaced non-cleanup case; no rebuild-in-@cleanup case; no evaluation-order case.
- Checked: one owner (ConstructionBinding shapes; admission reuses consumesCompleteOwner, transferPrecedesExit, canImplicitlyRetire, applicationExpressionLocals); no HIR/MIR route; dead `tree` parameter removed; no new catch-all arm; BodyBinding.fs not in the size-ceiling set (arm grows ~75 lines); FS1182 clean; no reflection.
