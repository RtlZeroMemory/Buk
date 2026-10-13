# Retained probe evidence (BORROW-FINAL-PLAN-001)

These are the decisive Phase-1/2 executions, retained so the owner and reviewers
can replay them:
- **Raw solver probes** (C04, C05, C06/C07, C09) run as the script below with
  `dotnet fsi` against the worktree's Release `Buk.Mir.dll`, after
  `pwsh ./tools/buk.ps1 build`.
- **Diagnostic probes** (C25, C26) ran with the worktree `bukc` on copies of the
  named corpus files (K6).

BORROW-BASELINE-001 T1.8 promotes them to in-tree regressions.

## Runnable raw-solver script

Save the script as `.buk/probes/borrow-raw.fsx` in a worktree (it references the
build output by a path relative to that folder), then run:

```powershell
pwsh ./tools/buk.ps1 build
dotnet fsi .buk/probes/borrow-raw.fsx
```

```fsharp
#r "../../src/Buk.Compiler/bin/Release/net10.0/win-x64/Buk.Mir.dll"
#r "../../src/Buk.Compiler/bin/Release/net10.0/win-x64/Buk.Base.dll"
open Buk.Base
open Buk.Mir

let pt = PointId.create
let ln = LoanId.create
let og = OriginId.create
let pl root = { Root = LocalId.create root; Projections = [] }
let issue id org place kind at = { Loan = ln id; Origin = og org; Place = place; Kind = kind; Point = pt at }

let baseInput =
    { Points = []; Edges = []; Loans = []; LoanUses = []; LoanKills = []
      ChangeReservations = []; Accesses = []; DisjointPlaces = []; AffineFacts = []
      DisjointLoans = []; SameAuthorityLoans = []; SharedStrongClaims = []
      SharedLoanBackings = []; SharedBackingReleases = []; LoanCarriers = []
      CrossingEvidence = []; CrossingDemands = []
      SuspensionResumePolicy = SameExecutionContextSameNativeThread; SuspensionDemands = []
      Backings = []; PlaceBackings = []; Invalidations = []; RegionChildren = []
      Marks = []; BackingsAfterMarks = []; Rewinds = []; SyntheticPoints = Set.empty }

let run name (input: RelationInput) =
    try
        let sol = Relations.solve input
        printfn "%s OK errors=%A" name sol.Errors
    with ex ->
        printfn "%s THREW %s: %s" name (ex.GetType().FullName) ex.Message

let chain n = [ for i in 0 .. n - 2 -> pt i, pt (i + 1) ]

// T1a duplicate loan id + access
run "T1a dup-loan+access"
    { baseInput with
        Points = [ pt 0; pt 1 ]; Edges = chain 2
        Loans = [ issue 1 1 (pl 1) SharedLoan 0; issue 1 2 (pl 1) ExclusiveLoan 0 ]
        Accesses = [ { Point = pt 1; Place = pl 1; Kind = ReadAccess } ] }

// T1b duplicate across Loans + ChangeReservations + access
run "T1b dup-loan-vs-reservation+access"
    { baseInput with
        Points = [ pt 0; pt 1 ]; Edges = chain 2
        Loans = [ issue 1 1 (pl 1) SharedLoan 0 ]
        ChangeReservations = [ { Loan = ln 1; Place = pl 1; ReservedAt = pt 0; ActivatedAt = Some(pt 1); CompletedAt = None } ]
        Accesses = [ { Point = pt 1; Place = pl 1; Kind = ReadAccess } ] }

// T1c control: duplicate, no access
run "T1c dup-no-access"
    { baseInput with
        Points = [ pt 0; pt 1 ]; Edges = chain 2
        Loans = [ issue 1 1 (pl 1) SharedLoan 0; issue 1 2 (pl 1) ExclusiveLoan 0 ] }

// T4a reservation use at ReservedAt (pre-activation)
run "T4a reservation-use-at-reserve"
    { baseInput with
        Points = [ pt 0; pt 1 ]; Edges = chain 2
        ChangeReservations = [ { Loan = ln 5; Place = pl 1; ReservedAt = pt 0; ActivatedAt = Some(pt 1); CompletedAt = None } ]
        LoanUses = [ (ln 5, pt 0) ] }

// T4b reservation use AT its kill point (asymmetry vs ordinary loans?)
run "T4b reservation-use-at-kill"
    { baseInput with
        Points = [ pt 0; pt 1; pt 2 ]; Edges = chain 3
        ChangeReservations = [ { Loan = ln 5; Place = pl 1; ReservedAt = pt 0; ActivatedAt = Some(pt 1); CompletedAt = None } ]
        LoanUses = [ ln 5, pt 1 ]
        LoanKills = [ ln 5, pt 1 ] }

// T3 use-at-kill + write-at-kill (ordinary loan)
run "T3 use-at-kill+write-at-kill"
    { baseInput with
        Points = [ pt 0; pt 1 ]; Edges = chain 2
        Loans = [ issue 7 7 (pl 1) SharedLoan 0 ]
        LoanUses = [ ln 7, pt 1 ]
        LoanKills = [ ln 7, pt 1 ]
        Accesses = [ { Point = pt 1; Place = pl 1; Kind = WriteAccess } ] }

// T3b use AFTER kill (control: must be DeadLoanUse)
run "T3b use-after-kill"
    { baseInput with
        Points = [ pt 0; pt 1; pt 2 ]; Edges = chain 3
        Loans = [ issue 7 7 (pl 1) SharedLoan 0 ]
        LoanUses = [ ln 7, pt 2 ]
        LoanKills = [ ln 7, pt 1 ] }

// T2 write-through authorized by dead same-authority alias (S2 9.4 shape)
// loan1 live at 1 (use at 2), loan2 dead at 1 (use only at 0), carrier belongs to loan2
run "T2 writethrough-dead-alias"
    { baseInput with
        Points = [ pt 0; pt 1; pt 2 ]; Edges = chain 3
        Loans = [ issue 1 1 (pl 1) ExclusiveLoan 0; issue 2 2 (pl 1) ExclusiveLoan 0 ]
        LoanUses = [ ln 1, pt 2; ln 2, pt 0 ]
        SameAuthorityLoans = [ ln 1, ln 2 ]
        LoanCarriers = [ ln 2, pl 9 ]
        Accesses = [ { Point = pt 1; Place = pl 1; Kind = WriteThroughAccess(pl 9) } ] }

// T2b authority killed AT the write point but used there (production kill-at-point shape)
run "T2b writethrough-authority-killed-at-point+use"
    { baseInput with
        Points = [ pt 0; pt 1; pt 2 ]; Edges = chain 3
        Loans = [ issue 1 1 (pl 1) ExclusiveLoan 0; issue 2 2 (pl 1) ExclusiveLoan 0 ]
        LoanUses = [ ln 1, pt 2; ln 2, pt 1 ]
        LoanKills = [ ln 2, pt 1 ]
        SameAuthorityLoans = [ ln 1, ln 2 ]
        LoanCarriers = [ ln 2, pl 9 ]
        Accesses = [ { Point = pt 1; Place = pl 1; Kind = WriteThroughAccess(pl 9) } ] }

// T2c control: authority is the live loan itself w/ use at point (intended authorization)
run "T2c writethrough-live-self"
    { baseInput with
        Points = [ pt 0; pt 1; pt 2 ]; Edges = chain 3
        Loans = [ issue 1 1 (pl 1) ExclusiveLoan 0 ]
        LoanUses = [ ln 1, pt 1 ]
        LoanCarriers = [ ln 1, pl 9 ]
        Accesses = [ { Point = pt 1; Place = pl 1; Kind = WriteThroughAccess(pl 9) } ] }

// C09: charge vs traffic at the admission ceiling. Linear CFG, P = 32768 points
// (W = 512 words), L = 64 shared loans on one root, each live at one point.
let c09 =
    let p = 32768
    let l = 64
    { baseInput with
        Points = [ for i in 0 .. p - 1 -> pt i ]; Edges = chain p
        Loans = [ for k in 0 .. l - 1 -> issue (100 + k) (100 + k) (pl 1) SharedLoan (k * 512) ]
        LoanUses = [ for k in 0 .. l - 1 -> ln (100 + k), pt (k * 512) ] }
let sw = System.Diagnostics.Stopwatch.StartNew()
let c09sol = Relations.solve c09
sw.Stop()
printfn "C09 P=32768 L=64 errors=%d WorklistOperations=%d budget=8388608 wallMs=%d"
    c09sol.Errors.Length c09sol.Telemetry.WorklistOperations sw.ElapsedMilliseconds
```

Output, re-executed on 13 October 2026 on the PR 79 head `052b3e1d` (whose
compiler sources equal `2d5e2a3b`). It is identical to the audit's K1/K5
records:

```text
T1a dup-loan+access THREW System.Collections.Generic.KeyNotFoundException: The given key 'LoanId 1' was not present in the dictionary.
T1b dup-loan-vs-reservation+access THREW System.Collections.Generic.KeyNotFoundException: The given key 'LoanId 1' was not present in the dictionary.
T1c dup-no-access OK errors=[DuplicateLoan LoanId 1]
T4a reservation-use-at-reserve OK errors=[]
T4b reservation-use-at-kill OK errors=[ActivationWithoutReservation LoanId 5; DeadLoanUse (LoanId 5, PointId 1)]
T3 use-at-kill+write-at-kill OK errors=[]
T3b use-after-kill OK errors=[DeadLoanUse (LoanId 7, PointId 2)]
T2 writethrough-dead-alias OK errors=[]
T2b writethrough-authority-killed-at-point+use OK errors=[]
T2c writethrough-live-self OK errors=[]
C09 P=32768 L=64 errors=0 WorklistOperations=4293728 budget=8388608 wallMs=364
```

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
Production reach is UNRESOLVED (BORROW-BASELINE-001 T1.8 experiment): the sole emitter
(`BorrowAccesses.fs:1891`) is gated on a use at the point (`:1866`).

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
1,084 (576/508/0); borrow-matrix store 3,151 `.buk` files (3,076 cases); live known-failure
marks 10 (9 false-rejection, 1 wrong-diagnostic, 0 wrong-code).
