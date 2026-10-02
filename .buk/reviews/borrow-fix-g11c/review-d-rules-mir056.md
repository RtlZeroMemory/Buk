# G11C review (d) rules: the MIR056 final-operand sequencing fix (e04ce69d..77e1875b)

Reviewer: Opus 5.5 (claude-opus-5-5) / buk-reviewer, medium. Candidate 77e1875b, base 03a74854.
Probes: `F:\Buk-worktrees\borrow-fix-g11c-scratch\review-d\` (46 programs, base and candidate).

Verdict: CLEAR (two minor findings).

- F1 (minor): the `snapshotValue` comment still said final operands only fill the carrier gap. Fixed (comment).
- F2 (minor): no case pinned a final operand that propagates a failure after a carrier, a bare place, a Copy view,
  or evaluation order. Added `carrier-final-{propagates-failure,propagates-ok,change-pass,look-place,copy-view,order}`.
- Checked: no verifier changed; order and single evaluation kept (p14 12/12, s25 6/6, p16 49/49); carrier vs final
  operand conflicts detected (p01..p05, p08, p19..p21, s32b, s33: base wrong code or unsound 42 -> SEM202); no new false
  rejection or internal error (p06, p07, p09, p10, p13, p22, s27, s28, s29b, s32, s33b, s38, v2, v3 all 42).
- Newly accepted confirmed: `excl-catch-result-control`, `excl-catch-subslice-control` (false SEM125 on base),
  `i22-nested-subslice` (MIR061 -> 42; overlaps G2a, which lists i22), p17 (catch-wrapped final operand on an unrelated
  array, false SEM125 on base).
- Lost acceptances confirmed correct: `excl-later-read`, `excl-two-subslice-change` (base 84, wrong code),
  `list-excl-read-change` (change pass beside a live exclusive view).
- Side note (pre-existing): SEM202 says "is changed here" for a plain read.
