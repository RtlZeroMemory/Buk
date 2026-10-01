# Review (b) code: G4B2A / BORROW-FIX-G4B2A
Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate: base 05a787af, head b27391d7, patch 62d69c2c...fcd, tree 79b3d365.
Verdict: blocked (F1).

F1 [blocking] FactProducerGateTests red: new catch-all arms in BorrowAccesses.fs `moves` (`| _ -> []`), `stableBackingMoves` (`| _ -> []`) and
`movedBackings` (`| _ -> None`) are not allowlisted ("movedBackings/moves/stableBackingMoves: 1 sites, not allowlisted"); all three are fail-closed.
F2 [non-blocking] The new BorrowRecovery `| _ -> fallback |> Option.map List.singleton` arms (resolve, resolveAllocation) are fail-closed: an unfollowed
shape still returns None, which triggers the movedBackings fallback. FactProducerGate does not police BorrowRecovery.fs. Six base wrong-code probes fixed.
F3 [non-blocking] Unrecorded lost acceptance: `var h = H { A: take arr }; var g = G { I: take h }; return Head(v);` (same class as n9).
F4 [non-blocking] BorrowAccesses.fs ~1569-1575 comment: an owner creation's aggregate payload in a terminator argument is no longer a stable move
(Box[H].Create(H { A: take arr })); unverifiable at runtime because Box[H]/Box[OwnedArray] hit MIR019 on base and candidate.
F5 [non-blocking] movedBackings recomputes stableBackingMoves per function (acceptable); the fallback ignores program order (sound, imprecise);
`List.contains value stableMoves` compares MirValues structurally (correct only because an equal second transfer would be a double move); storesReaching
returns a 5-tuple with adjacent bools, a record is recommended; the exact vs unknown||uninitialized split is correct.
Evidence: probes under F:\Buk-worktrees\borrow-fix-g4b2a-scratch\probes-code, probes-code2; worktrees rev-code-wt, rev-code-base (left in scratch).
