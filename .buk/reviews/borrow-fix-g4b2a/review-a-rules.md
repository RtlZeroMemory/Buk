# Review (a) rules and soundness: G4B2A / BORROW-FIX-G4B2A
Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate: base 05a787af, HEAD b27391d7, patch 62d69c2c...fcd, tree 79b3d365.
Probes: F:\Buk-worktrees\borrow-fix-g4b2a-scratch\review-a-probes\ (v3 to v6).
Verdict: blocked (two WC-13 shapes still wrong code; both also accepted on the base).

F1 [blocking, wrong code] A change capture of a holder is not followed: `var h = H { A: take arr }; var set: scoped func change() = || { h.A = Make(in: storage); }; set(); return Head(v);`
(v5\c3b) and the Option respelling `o = .None` in a closure (v5\c3j) are accepted on candidate and base. Neither the capture nor the invoke is an owner access
of h, so movedBackings is never consulted. Neighbours: c3e (drop after set) SEM202, c3f SEM202, c3i SEM202, c3g (last use before set) accepted.
F2 [blocking, wrong code] A store through a MutView (`item.A = arr` with item a MutView of hs[0]) is exempt as a stable backing move, but storesReaching on the
real owner hs never sees it: m1 (replace hs[0].A), m2 (drop hs), m4 (item.A replaced) accepted on candidate and base; m3 (owner alive) accepted correctly.
The comment at BorrowAccesses.fs:966 overclaims.
F3 [non-blocking, pre-existing ICEs, base too] v3\p12 MIR056 (`let b = h.A; h.A = Make(); DropA(take b)`); v5\c3d MIR061 (closure calling Create with a
lambda, then a later Create); v6\b1-b5 MIR019 (Box[OwnedArray]/Box[H].Create(take ...), likely BOX-TAKE-PAYLOAD-001).
Checked with no finding: var holder reassigned wholesale, nested H2{Inner: H}, tuple, generic G[OwnedArray] and G[Option[OwnedArray]], Option[H] set to
.None, match-arm construction, Change-parameter holder, overwrite in a loop, take captures: all SEM202 on the candidate; generic holder with live view
accepted; the call-result fallback in resolve is sound (an array reaches a call only by an argument Take or a take capture, both MoveAccess); the move
sets of stableBackingMoves and resolve agree; `exact`/uninitialized keeps `unknown` for every other caller.
