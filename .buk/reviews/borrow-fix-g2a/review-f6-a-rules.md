# G2a review (a) rules and soundness, B1-B3 follow-up (finisher 5; one foreground reviewer)
Reviewer: claude-opus-5-5 / buk-reviewer. Diff 132437a1..962d8b16 (src/Buk.Mir/MirRelationInference.fs), base main 03a74854.
Probes: F:\Buk-worktrees\borrow-fix-g2a-scratch\rev-f6-a\p1-p4 (38 probes; outputs out-*).
Verdict: CLEAR for the diff.

F1 [major, pre-existing on base, outside the diff] generic getter returning its callable parameter's result
(`func Get[T](x: T, f: func(x: T): Span[u8]): Span[u8] { return f(x); }`, `Get(a.AsSpan(), HeadS)`): internal
MIR062 "invalid inferred relation summary" (inferred result borrows p0 and p1, the callable) on cand and base.
Probes p4/e01, e03, e04, p3/d04. Recorded as matrix known-failure g2a/generic-callable-get-span-valid (routed to G5).
F2 [minor, pre-existing] `return GetB(h).X;` (W view struct result) false SEM351 without any Shift; same on base.
Probes p2/v01, v02.

Checked without finding:
- B3: a01 (let of a field after Shift: pre-pass), a03 (Prefix of a getter: derivedFrom), a04 (two-level getter),
  a07/a08 (whole copy before/after Shift), a09 (Shift in a loop), a10, a12 (swap), a13 (nested struct),
  a15 (second view field), d01/d02 (product stored in place; facts-only source), d05 (branch), d06 (reassign then
  Shift): SEM202 on cand, exit-7 wrong code on base. a05/a06/a14: internal MIR027/MIR062 on base, SEM202 now.
- Code: the pre-pass origin/callOrigin narrowing is only seeded and unioned, so the wide source reaches the
  upper bound; inPlaceSource reading facts tables before they fill is harmless (incomplete locals; facts loops
  rerun to fixpoint with union joins); whole-store sources equal to an in-place source are only widened (RE1).
- B1: MirFunctionAddress / MirInterfaceMethodAddress are static, environment-free values; owned is right (c02 SEM202).
- B2: nested view structs, struct-wrapped view structs, two-field view struct capturing only T reject SEM202
  (b01, b03, b04; wrong code on base); a view struct without a carrying field stays one source; Change and
  MutableSpan view-struct captures are rejected earlier (SEM227, b02, b05).
Limitations: no source spelling of an interface-method function value (SEM015), so B1 for it is by reading.
