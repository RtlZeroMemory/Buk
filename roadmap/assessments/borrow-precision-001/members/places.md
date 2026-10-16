# BORROW-PRECISION-001 member PLACES: completion matrix and record

Member specs: [FIELD-STORE-LOAN-001](../../../slices/FIELD-STORE-LOAN-001.md), then
[BORROW-PRECISION-SURVIVORS-001](../../../slices/BORROW-PRECISION-SURVIVORS-001.md).
Base `ffe430cce`. Verdict moves are reported against that base (BP-R38). Design note:
[places-design.md](places-design.md). Census update: [places-census.py](places-census.py)
(BP-R77). Rulings: BP-R96 (ie40 to RESIDUALS), BP-R110 (S2 and S3 killed; holder-live text), BP-R115 (the BP-R53 x-field pair).

| Id | Item | Disposition | Evidence |
| --- | --- | --- | --- |
| F1 | Field-store loans: a view stored into a local holder's field keeps its loans on the field place; the `rejectEscapingStores` local-holder arm rejects only stores through a parameter's write token | done | `BorrowForwarding.rejectEscapingStores`; see "F1 mechanism" |
| F2 | `g4b2b4-field-store-product-valid` -> `run/borrow-precision/`, exit 42 | done | native 42, oracle 42 |
| F3 | `g4b2b4-field-store-token-valid` -> run, exit 42 | done | native 42, oracle 42 |
| F4 | `carrier-change-rearranges-field` -> run, exit 42 | done | native 42, oracle 42 |
| F5 | `box-take-assign-field-valid` -> run, exit 42 | done | native 42, oracle 42 |
| F6 | `field-carrier-source-still-live` -> SEM202 @ 14:5 (`a[0] = 7`) | done | corpus pin |
| F7 | `carrier-change-rearranges-field-live` -> SEM202 @ 17:5 | done | corpus pin |
| F8 | census probes rr19a, rr19b -> exit 42 | done | native and oracle 42; corpus pins `run/borrow-precision/field-store-view-{local-var,fresh}` |
| F9 | matrix rows `box-take/assign-field-valid`, `g4b2b4/field-store-{product,token}-valid` | done | known-failure marks removed (accept 42); `g1c/ie40-*` moved to RESIDUALS (BP-R96) |
| F10 | negatives: `fail/box-take/assign-field-write` SEM202 @ 16:5 (C14); `g4b2b4-field-store-product-holder-live` SEM202 @ 9:212 (see "Deviations"); `g4b2b4-field-store-token-holder-live` SEM117 unchanged | done | corpus pins; matrix `box-take/assign-field-write` expects SEM202 |
| F11 | holder-escape cases stay SEM351 | done | 8 new SEM351 pins (returned, Change, Change field, nested field returned, captured, failed, list parameter, through a local held token) |
| F12 | BP-R115: census rows `integration-observation/BP-R53/x-field-loop-view-SEM351` and `BP-R55/x-field-wrong-diagnostic` (owner moved to PLACES) | done | `bp-r53-x-field-read-first` runs 89 (5 + 42 + 42) natively and under the oracle (base SEM351 @ 23:9); `bp-r53-x-field` is SEM202 @ 20:9 at the reallocating `list.Add(7)` (base SEM351 @ 22:9); the 6-line `h.S = list.AsSpan(); return Head(h.S);` runs 42 (base SEM351); pinned by BorrowBaselineLedgerTests "BP-R22 census probes" |
| S1 | Survivor 1 (rr21): per-definition token reach | done | rr21 exit 7 (derivation below); 4 SEM202 negatives |
| S2 | Survivor 2: parametric type-mention reading | killed (BP-R110) | NEW-scale; see "Survivor 2" |
| S3 | Survivor 3: call-result span of an indexed element's field | killed (BP-R110) | REPAIR in lowering; see "Survivor 3" |
| E1 | every newly accepted program runs natively and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1` | done | see "Evidence" |
| E2 | focused selections in Production and `BUK_VERIFY=shadow-assert` | open | |
| E3 | corpus and the borrow-matrix sample; verdict moves against `ffe430cce` | open | |
| E4 | job-count parity on the moved cases | open | |
| E5 | census rows adjudicated; BP-R77 re-pin by script; `BorrowBaselineLedgerTests` | open | |
| E6 | `Slice=architecture`, `check` | open | |

## F1 mechanism

`BorrowIssue.collectLoans` already issued a field store's loans on the carrier
`owner.Root + path`, and `MirStoreRecovery` already treats a field store as a reaching
definition that an overwrite of the field cuts. Only `BorrowForwarding.rejectEscapingStores`
sent every field store into a non-parameter local to `rejectUnretainedStore`, which rejected it
(`storesDirectBorrow` / `storesCarriedLoan`) as an escape. The arm now returns no escaping
store for a local holder unless the written place goes through a parameter's write token
(`throughParameterToken`, unchanged). The `writtenParameter` arm (a local that views a
parameter's storage) is unchanged.

Soundness argument. The loans stay issued on the holder's field place, so the solve keeps
them live while the field (or a read of the whole holder) is live; a conflicting write while it
is live is SEM202 (field-carrier-source-still-live, branch, whole copy, loop, MutableSpan read
pins). A holder that leaves the function carries its loans into the existing checks, as a whole
local store does: a return (returned-boundary authentication), a Change parameter store
(whole or field, `rejectEscapingStores` writable arms), a retention (`out.Add(take h)`), a
capture and a failure value all stay SEM351 (8 pins). A store through a local aggregate's or a
local's write token into a parameter stays SEM351 (`throughParameterToken`). The three PR69
unsafe programs stay rejected. The C33/BP-R89-R92 probe sets are rerun on both compilers
(see "Evidence").

## S1 mechanism

`TokenReach.reachAt` (Buk.Base) reads a use's own `UniqueHolder` locals through the values
`definitions` gives; the definitions' values use the flow-insensitive facts, and a merge keeps
the strongest shared source. `BorrowTokenReach.firstSharedWrite` asks it per use location, with
`MirBorrow` supplying `BorrowRecovery.storesReaching`: Some only when the reaching walk is exact,
has no mutation, no unknown or entry value, and only whole stores; otherwise the local keeps
its flow-insensitive fact (a Change pass, a field store, a parameter's entry value). Escapes
(`TokenReach.escape`, `handOff`, `lentStore`) are unchanged.

The per-definition reading refines the flow-insensitive fact and never coarsens it: it is
used only when every reaching value is one of the local's recorded `TokenReachBody.Stores`.
A value the body omits (a Copy store, whose destination is fresh storage) keeps the local's own
fact. Without that rule the reading took `var b = a` (a Copy array copied from a Look
parameter) as the parameter's lent token and rejected `run/memory-safety/g9-copy-array-snapshot-projected-change-valid`
with SEM202 (found by the 17:50 corpus and matrix runs on `5dc39de36`; base runs 7). Fixed in
`TokenReach.reachAtUse`; pins: that case (7 natively and under the oracle) and
`run/borrow-precision/token-reach-copy-definition-fresh` (7).

HIR (`HirTokenReach`, which checks only imported generic bodies, HIR086) defers a local stored
whole more than once to MIR, whose `BorrowTokenReach` runs on every checked instance.

Soundness argument. A write through `cur` at point p needs the token `cur` holds at p. With an
exact reaching walk, that token is one of the values the reaching whole stores put there, so the
write is shared exactly when one of those values is; each value's own reach is the
flow-insensitive over-approximation. Branch joins and loop back edges reach the use through the
walk (pins `token-reach-write-after-branch-join`, `-loop-back-edge`), and a copy of another
local's downgraded value stays shared (`token-reach-copy-of-old-definition`).

rr21's value is 7, worked out by hand: `Main` makes `a` and `b` `[42; 4]` and
`h.Span = a.AsMutableSpan()`. In `F`, `W(cur)` writes 7 into `own[0]`, that is `b[0]`; then
`cur = h.Span` and `ReadS(cur.AsSpan())` returns `a[0] = 42`. `Main` returns
`42 - 42 + b[0] = 7`. Had the write not happened, `b[0]` would be 42 and the exit 42.
BP-R110 item 1, discriminating variants (`.buk/places/rr21v`, candidate, native and oracle
equal): writing 5 instead of 7 exits 5; returning `r` alone exits 42 (the read sees `a[0]`
untouched); returning `a[0] + b[0] - 42` exits 7. So 7 is `b[0]` after the write, not a
corrupted constant: F1's corrupted-42 signature would change `a[0]` or `r`, and both read 42.
`token-reach-redirected-to-direct` is 7 the same way (`r = a[0] = 42`, `W` writes `b[0] = 7`).

## Survivor 2 (killed, BP-R110)

NEW-scale: symbolic-template inference with type parameters as relation carriers. Narrowing the
application contract at P3c by type mention breaks P7 for a template that forwards to a coarse
callee: a callable parameter `f: func(take A, take B): (B, A)` has an EL1 reading that backs
the whole result by both inputs, so the instance body infers a whole-result relation that the
narrowed contract does not admit (the FR1 per-case split failed P7 the same way). The JOINS gate
observation O4 (`fail/borrow-joins/generic-transfer-mixed`, `Id[T](take v: T): T` over a
visible Pair) is single-parameter, so the type-mention reading does not help it. The rows stay
programme-owned and open.

## Survivor 3 (killed, BP-R110)

REPAIR in the lowering of Look arguments. MIR lowers `Items(arr[i].L)` into
`local4 = MirField(MirInvokeSuccess(checked MirFixedArrayIndex), L)`, an immutable copy, and
lends `local4` by address (`MirLowering`, the PassByAddress spill branch; the LLVM success slot
of a checked index holds a loaded element). A relation-only (`placeLoan`) or export-only
acceptance would return a span into that copy: the FR25 wrong-code trap, so such a fix is
forbidden. The repair lends the element place (a View-typed checked index read through
ViewRead), as the in-place `arr[i].L.A.AsSpan()` form does. The row stays programme-owned and
open.

## Deviations

- `g4b2b4-field-store-product-holder-live` (and its mirror `fail/memory-safety/g4b2b3-field-store-product-holder-live`, matrix `g4b2b3/field-store-product-holder-live`, SEM202 @ 12:212): the spec says it keeps SEM351. It is SEM202 at
  `W(h.Span)` (9:212) now: the verdict is preserved and the located conflict is the new
  mechanism's answer (the aggregate stored into `o.In` carries `h.Span`'s loan). Accepted by
  BP-R110 item 2; pinned in both modes.
- `tests/borrow-matrix/g4b/s7-product-holder-overwritten-live` (expected SEM351 on base, for parity
  with its direct twin) is SEM202 at `h.Span = b.AsMutableSpan()` (10:155) while `c`, which
  reborrows `h.Span`, is live: the same class as the item above (verdict kept, located conflict).
  Its expectation is SEM202 now.

## Evidence

Probe runner `.buk/places/run.sh` (single module, Std deps from the header, grants from PRJ032;
native run and `BUK_RUNTIME_ORACLE=poison-quarantine-v1` when accepted).

Newly accepted programs (candidate; all rejected on `ffe430cce`):

| Program | Native | Oracle |
| --- | --- | --- |
| run/borrow-precision/g4b2b4-field-store-product-valid | 42 | 42 |
| run/borrow-precision/g4b2b4-field-store-token-valid | 42 | 42 |
| run/borrow-precision/carrier-change-rearranges-field | 42 | 42 |
| run/borrow-precision/box-take-assign-field-valid | 42 | 42 |
| rr19a, rr19b (and their corpus pins) | 42 | 42 |
| run/borrow-precision/field-store-overwrite-ends-loan, -sibling-field-live, -loop-read-before-write, -through-local-held-token | 42 | 42 |
| rr21 / run/borrow-precision/token-reach-per-definition | 7 | 7 |
| run/borrow-precision/token-reach-redirected-to-direct | 7 | 7 |
