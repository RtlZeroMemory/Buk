# G2a review (a) rules and soundness (round 1, finisher 4)
Reviewer: claude-opus-5-5 / buk-reviewer. Candidate head 7547f1f5, base 03a74854, tree 31ae7fc7.
Probes: F:\Buk-worktrees\borrow-fix-g2a-scratch\rev-a-opus55\ (39 probes, cand f5-cand3 vs base f5-base03a7).
Verdict: BLOCKED.

Items confirmed: (1) ri02 x2 (FR-14); (2) the four r3-* acceptances; (3) five closure-store shapes now
admitted with backed_by(destination, borrowed) (caller probes q01-q04 rejected); (4) seven read-only
closure shapes: upper-bound retention, sound; (5) Hidden(change holder) reducible (q06 real-view variant:
SEM202 on cand, WRONG CODE exit 7 on base; q07 valid twin 42); (6) S03 SEM351->SEM356; (7) Once.GetOrInit
p0.Ready -> p0 (bogus base path; wider, sound).

F1 [blocking, pre-existing on base] WC-15 wrong code when a changed plain-struct local is read through a
callee: extendSource (MirRelationInference ~639-649) projects in-place (retained) sources by the callee's
boundary path, used in joinedCallOrigins.boundaryOrigins (~1061-1073) and projectFacts from callFacts
(~1453-1470). Repro rev-a-opus55\pk22n: `struct H { A: W; B: W; } func Shift(change h: H) { h.B = h.A; }
func GetBX(h: H): Span[u8] { return h.B.X; } func F(hp: H): Span[u8] { var h = hp; Shift(change h);
return GetBX(h); }` -> SharedFrom(p0.B.X), value is hp.A.X. q22, q23, q26, s02, s03 exit 7 on cand and base.
Fix: keep in-place sources unprojected through joinedOrigin/callFacts (as localRead does).
F2 [blocking, regression] closure capturing a view-struct parameter by copy -> internal MIR061 "forwarded
relation cannot weaken its source loan" (closureFacts publishes the view struct whole; BorrowExports
375-380). Repro rev-a-opus55\pk17n `func Mk(v: V): func(): u8 { return [copy v] || Len(v.S); }`.
r17v/r18 valid: ICE on cand, 42 on base; r17 invalid: ICE on cand, wrong code on base. Fix: a captured
view-struct input stands for its view fields (inPlaceSources) in closureFacts.
F3 [minor, not G2a] `return arr[0].A` on a local array of view structs: MIR062 on both (FR-25/G5).
