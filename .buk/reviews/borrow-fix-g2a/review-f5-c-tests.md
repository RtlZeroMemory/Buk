# G2a review (c) tests and evidence (round 1, finisher 4)
Reviewer: claude-opus-5-5 / buk-reviewer. Candidate head 7547f1f5, base 03a74854, tree 31ae7fc7.
Runs and probes: F:\Buk-worktrees\borrow-fix-g2a-scratch\rev-c-opus\.
Verdict: BLOCKED.

F1 [blocker, regression] tests/corpus/{run,fail}/memory-safety/generic-callable-result-wrapper.buk:
internal "MIR062 relation contract of function#193 was not produced" on cand (base: 42 / SEM202).
Shape `func Apply[T](f: func(s: T): T, s: T): T { return f(s); } func G(s: Span[u8]): Span[u8]
{ return Apply(Id, s); }`. Also internal on f4-cand2 (8dee9068, hand-off 4 state) and f5-cand1, so it
predates finisher 4 (callable-only path likely). No matrix twin exists.
F2 [blocker, regression] RR-10 view-struct capture `func Mk(h: H): func(): u8 { return [copy h] ||
ReadS(h.V); }` -> internal MIR061 (base: wrong code for the invalid form, 42 for the valid twin and the
precision twin). Probes rev-c-opus/p1/rr10l-capture-struct.buk, p2/rr10l-valid.buk,
p3/rr10n-twoparam-struct-precision.buk. Same as review (a) F2.
F3 [major] caller-side false rejections of the 7 read-only closure shapes are unrecorded: base accepts
rev-c-opus/p1/caller-{scalar,uninvoked,alias-overwritten,index-independent}.buk, cand SEM202. Add as
matrix known-failure false-rejection SEM202 cases (+ a corpus neighbour) and list in the commit.
F4 [major] corpus twins missing for rr10e, rr10f(+valid), rr10g, the four ie17-* matrix cases.
F5 [major] FR-14 loop form has no rejected neighbour: add rev-c-opus/p5/{loop-keeps-loan,
loop-other-source}.buk (cand SEM202, base SEM351).
F6 [minor] pin Hidden exactly ([ExclusiveBorrow(result, [param0.Item])]) and add rev-c-opus/p1/
hidden-valid.buk; add rr10i/rr10k respellings; renamed neighbour files could carry -neighbour names;
no exclusive WC-15 case reaches inference; duplicate SEM202 frozen into ~10 headers.
Checked: 16 known-failure marks match, none stale; backlog probe copies identical; callback-store caller
probes and twins exact; allowlist ratchet only shrinks; S03 pinned (SEM356, 'Write').
