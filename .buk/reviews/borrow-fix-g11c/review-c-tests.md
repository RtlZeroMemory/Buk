# G11C review (c) tests and evidence, round 1 (on 37ecbcb5)

Reviewer: buk-reviewer (Opus 5.5, medium). Recorded by the finisher from the writer's HANDOFF summary; the
reviewer's full text was not saved by the writer. Probes: `F:\Buk-worktrees\borrow-fix-g11c-scratch\review-c\`.

Verdict: BLOCKED.

- F1 (blocking): Holder and Option results were not covered (wrong code). Fixed with item 1; cases
  `carrier-{th,to,tt,tv,lh,lo,lt,lv}-{change,control}`.
- F2: callable-result and interface-result carrier cases missing. Added: `excl-callable-result-{change,control}`,
  `excl-interface-result-{change,control}`, `excl-interface-generic-result-change`.
- F3: item 2's headers said the Touch summary is "a read (BA9 item 17)". Reworded: Touch's body accesses nothing,
  so its summary is empty; the reading neighbours `list-excl-read-change` and `list-selected-reuse-read` are SEM202.
- F4: missing controls. Added `excl-{match-arm,match-value,inner-call,three-middle,generic-callee,element-array}-control`,
  `excl-later-read-control`; corpus mirror of the direct Take `excl-take-later-change`; two-subslice
  `excl-two-subslice-{change,control}` (the change form is newly SEM202, base 84).
- F5 (minor): the SEM202 text names the callee rather than the carrier. Backlog.
