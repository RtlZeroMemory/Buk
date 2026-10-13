# Retained probe evidence (BORROW-FINAL-PLAN-001)

The decisive Phase-1/2 executions, retained so the owner and reviewers can
re-run them. Raw solver probes were run with `dotnet fsi` against the
worktree-built `Buk.Mir.dll` (S2/K1, after a clean
`pwsh ./tools/buk.ps1 build`); diagnostic probes with the worktree `bukc`
on copies of the named corpus files (K6). Inputs below are the exact shapes
reported; Sprint 0 promotes them to in-tree regressions.

## C04 — duplicate LoanId crash (raw)

Input: points 0→1; two `LoanIssue`s with `LoanId 1` (origins 1/2, Shared
and Exclusive), no uses/kills. Observed verbatim:

```text
dup-no-access OK errors=[DuplicateLoan LoanId 1]
dup-with-access THREW System.Collections.Generic.KeyNotFoundException:
  The given key 'LoanId 1' was not present in the dictionary.
```

K1 extension: duplicate across `Loans` and `ChangeReservations` throws
identically. Root: `Relations.fs:1141` reads `kinds[loan]` before the
`isLive` guard; duplicates are excluded from `kinds` (`:636-681`) but stay
in `orderedLoans` (`:766`).

## C05 — write-through dead-alias authorization (raw)

Input: exclusive loans 1 and 2 on one root place, issued at 0; loan 1 used
at 2 (live at 1), loan 2 used only at 0 (dead at 1);
`LoanCarriers=[(2, carrier)]`; `SameAuthorityLoans=[(1,2)]`;
`WriteThroughAccess carrier` at 1. Observed `errors=[]`. Control without
`SameAuthorityLoans`: `ConflictingLoans` + `ConflictingAccess`. K1 also
ran the authority-used-and-killed-at-the-write-point variant: `errors=[]`.
Production reach is UNRESOLVED (Sprint 0 experiment): the sole emitter
(`BorrowAccesses.fs:1887`) is gated on a use at the point (`:1866`).

## C06/C07 — coincident points (raw)

Shared loan issued 0, use at 1, kill at 1, write at 1: `errors=[]`. Use
strictly after kill: `DeadLoanUse`. Reservation used at its reserve point:
`errors=[]`; used at its kill point: `ActivationWithoutReservation` +
`DeadLoanUse`.

## C09 — charge vs traffic at the admission ceiling (executed, K5)

Linear CFG, P=32768 (W=512), L=64 single-point loans (P·L = 2,097,152 =
`maxFacts`, admitted). Pair phase: 2016 pairs × 3 × 512 ≈ 3.1M word-ops
charged ≈2k. Whole-solve `WorklistOperations` measured 4,293,728 (51% of
the 8,388,608 budget); wall time 433ms including fsi JIT. A second family
measured work 4.29M→5.25M while pair word-ops grew 3.1M→50M. Conclusion
recorded in C09: local undercount exact, joint bound ≈2×10⁸ word-ops
exists, one maximal solve is sub-second (so the ~92s report is
whole-program accumulation, unattributed — C11).

## C25 — SEM354 advice refuted (executed, K6)

Corpus `fail/box-element-access/temporary-outlives-statement.buk` renders
SEM202 + SEM354; SEM354's note: "bind the argument to a local first, then
borrow from that local". Note-literal repair (`let arg = a.AsSpan(); let
payload = Make(arg).Get();`) still exits 1 with SEM202+SEM354. Working
repair (`let box = Make(a.AsSpan()); let payload = box.Get();`) exits 0.

## C26 — SEM202 advice selects a semantics (executed, K6)

Corpus `fail/borrow-fix-g2b1/default-result-change-after.buk`: repair A
(end use first: `let v = Read(s); Bump(change h); return v;`) exits 0 and
returns **42**; repair B (re-borrow: `Bump(change h); let s = h.Again();
return Read(s);`) exits 0 and returns **7**. The note prescribes A's shape
only.

## Corpus batches executed (K2/K3/K4)

- Full corpus category in the worktree: 4,819 passed / 0 failed (K2).
- 83 targeted corpus cases for the precision census + 5 `bukc facts check`
  probes: no stale pin (K3). SEM410 probes: branch mix accepted with no
  diagnostics; MutableSpan-result mixes stop at SEM207 (K3 §5).
- 8-case batch (edge-reclaim exact shapes, latent-abandon, BA13 defer,
  BA11 pin): 8 passed (K4), including both `run/edge-reclaim/` cases under
  the storage-balance trap (C30) and `constant-index-defer` exit 42 (C18).

## Counts (recomputed at `2d5e2a3b`, K3/coordinator)

Corpus 4,885 `.buk` (run 2,255 / fail 2,613 / check 17); borrow-named
1,084 (576/508/0); borrow-matrix store 3,151 programs; live known-failure
marks 10 (9 false-rejection, 1 wrong-diagnostic, 0 wrong-code).
