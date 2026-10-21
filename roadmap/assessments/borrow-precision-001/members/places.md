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
| F13 | matrix `evidence/direct-local-field-store` (unsupported, SEM351 on base; census row `qualification-residual/...direct-local-field-store.buk`) is the F1 class | done | accepts 42 natively and in an oracle build; expectation `accept 42`; row adjudicated REPAIR by FIELD-STORE-LOAN-001 with the F1 twins |
| R1 | Review rev-places-r1 F1 [P2] (BP-R163): HIR086 decided a write through a reassigned local Direct (`Some []`, a vacuous reading) | done | `TokenReach.reachOmitting` leaves each leaf that reads a reassigned local out by name and HIR decides the other leaves (decision TOKEN-REACH-DEFER1; round 3, rev-places-r2 R1: per leaf, so a downgraded sibling match arm stays HIR086, pinned by two new agreement rows); `TokenReach.reachAtUse` treats an empty definition list as no reading; borrow-solver.md firewall and both headers amended; `SharedDowngradeTests` "HIR086 defers reassigned-local writes and MIR decides them" (HIR admits both, MIR SEM202 / admitted), the copy agreement row (HIR086 and SEM202), and "consumer MIR rejects a capsule writing through a downgraded reassigned local" |
| R2 | Review P3-1: definitions matched to stores by value, not location | carried (REPAIR) | Matching by location needs a store point in `TokenReachStore`, which HIR has no notion of, and a definition-point lookup through `MirBorrow.definitionsAt`; no source program reaches two equal stored values with different retirement evidence into one local (destructuring targets are fresh pattern locals; reviewer found none). Row stays owned by BORROW-PRECISION-SURVIVORS-001, open |
| R3 | Review P3-2 headers, P3-3 parity wording | done | `TokenReach.fs` names `reachAt`; both headers state the deferral; E4 says verdict and diagnostic parity |
| S1 | Survivor 1 (rr21): per-definition token reach | done | rr21 exit 7 (derivation below); 4 SEM202 negatives |
| S2 | Survivor 2: parametric type-mention reading | killed (BP-R110) | NEW-scale; see "Survivor 2" |
| S3 | Survivor 3: call-result span of an indexed element's field (c6x) and the method form (c6w) | done (PLACES-W4, BP-R221/BP-R243) | both run 42 native + oracle; twins SEM202 / SEM351; see "Survivor 3" |
| S4 | BP-R248 soundness: a Look pass of a Copy indexed element lent a copy in the callee frame (dangling stack span) | done (PLACES-W4) | stack witnesses 31/7 on main 6560eba58 -> 42; census `soundness/look-indexed-element-copy-dangling-stack`; see "Survivor 3" |
| E1 | every newly accepted program runs natively and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1` | done | see "Evidence" |
| E2 | focused selections in Production and `BUK_VERIFY=shadow-assert` | done | 2526/2526 each on `ff32bb0e0` (see "Evidence"); ledger reruns after the F13 census update |
| E3 | corpus and the borrow-matrix sample; verdict moves against `ffe430cce` | done | 5061/5061 under `BUK_VERIFY=shadow-assert` (BP-R142); snapshot diff: 9 moves, 4 new, 2 text-only, all explained (see "Verdict moves") |
| E4 | job-count parity on the moved cases | done | verdict and diagnostic parity: all 38 moved and new cases give the same exit code and SEM/MIR/HIR diagnostic lines under BUK_JOBS 1, 2 and 8 (`.buk/places/parity.sh`, `.buk/places/parity-out.txt`); artifacts are not compared |
| E5 | census rows adjudicated; BP-R77 re-pin by script; `BorrowBaselineLedgerTests` | done | `places-census.py ffe430cce` idempotent; ledger tests in both modes (see "Evidence") |
| E6 | `Slice=architecture`, `check` | done | architecture 192/192; `check` at READY |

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

BP-R129: the census row `internal/generic-take-identity-view-struct-MIR061` (JOINS g5-shared;
`BorrowExports.weakensSource` on `Id[T](take v)` over a view struct, a fail-closed internal error,
no wrong code) belongs to this survivor-2 family, related to O4. It is added by the JOINS branch,
not this one; it stays programme-owned and open (owner BORROW-PRECISION-SURVIVORS-001, killed as
NEW-scale under BP-R110), and the integration writer keeps that owner when it merges both rows.

## Survivor 3 (repaired by PLACES-W4; BP-R221, BP-R243, BP-R248)

Earlier (BP-R110): MIR lowered `Items(arr[i].L)` into an immutable copy of
`MirField(MirInvokeSuccess(checked MirFixedArrayIndex), L)` and lent the copy; a relation- or
export-only acceptance would return a span into it (FR25), so the repair had to lend the element
place. A Copy element read `arr[i]` is typed as the element (BodyBinding, the success slot holds a
loaded copy), and MIR lowering cannot create a `View[B]` type, so the repair starts in the binder
(BP-R243; ownership.md: a lent Look argument "is then a loan, not a copy").

One rule, the place form of the in-place `arr[i].L.A.AsSpan()`:
- `PlaceBinding.lookElementPlace` (applied to every Look argument and receiver in
  `BodyBinding.bindArgumentCore`): a field/index chain over a Copy element of a fixed array rooted
  at a local is bound with each index typed `View[element]`, as `bindPlace false` binds it.
- `MirLowering`: the HirPass lowering records that element view; `lowerOperands.addressable`
  accepts a field or view read of a recorded view, so no copy is spilled and no observed temporary
  is stored. A value that is not lent still reads its value by Copy sequencing.
- `BorrowCalls.valueBoundaryAt` (call-result loans) and `MirRelationInference.callBoundaryOrigins`
  map a lent element view onto the whole array (since BP-R253 through the one owner
  `MirFacts.lentArgumentStorage`, below).
- BP-R248 root cause: `MirFacts.elementAddressLocals` admitted any immutable local initialized
  from a checked index, including a Copy copy, so placeLoan and the export scan mapped a view of a
  copy onto the array. It now admits only element views (View/MutView index results).

Accepted-unsound on main 6560eba58 (and FINAL-INT 3cfb7c21d), each fixed; native exits, the
witness calls `Clobber` (fills its own stack frame with 7) after `Elem` returns:
| Case | main 6560eba58 | candidate |
| --- | --- | --- |
| `look-indexed-element-stack-witness` (`ItemsB(arr[i])`) | accepted, exit 31 | 42 |
| `look-indexed-element-receiver-stack-witness` (`arr[i].ItemsM()`) | accepted, exit 7 | 42 |
| `look-indexed-element-generic-stack-witness` (`ItemsT[B](arr[i])`) | accepted, exit 7 | 42 |
| `fail/look-indexed-element-copy-local-escape` (`let b = arr[i]; return ItemsB(b);`) | accepted, exit 7 | SEM351 |
Base LLVM of `ItemsB(arr[i])`: `store %invoke_success, ptr %local_4` then `call ItemsB(ptr %local_4)`;
candidate: `call ItemsB(ptr %invoke_success)`, the `array_element_address`. The heap oracle cannot
see a stack span; the oracle builds exit as natively.

S3 cells (native and oracle build):
| Case | Base (7f9415bae) | Candidate |
| --- | --- | --- |
| `run/call-result-span-of-indexed-element-field` (c6x, was fail/) | SEM351 | 42 |
| `run/call-result-span-of-indexed-element-method` (c6w) | SEM351 | 42 |
| `run/call-result-span-of-constant-indexed-element-field` | SEM351 | 42 |
| `run/call-result-span-of-nested-indexed-element-field` (`arr[i].M[j].L`) | SEM351 | 42 |
| `run/look-indexed-element-copy-local-use` (non-escaping copy) | 42 | 42 |
| `run/look-indexed-element-then-change-array` / `look-field-then-change-owner` | 42 / 42 | 42 / 42 |
| `fail/call-result-span-of-indexed-element-write-live` | accepted (span of a copy) | SEM202 @ 15:5 |
| `fail/call-result-span-of-indexed-element-local-array` | SEM351 | SEM351 @ 12:5 |
| `fail/look-indexed-element-match-binding-escape` | SEM351 | SEM351 |
| `fail/change-indexed-element-result-span` (`ItemsC(change arr[i])`) | SEM351 | SEM351 (sound limitation, unchanged) |
A MustDrop element (`[R; 2]`, `@must_drop R`) is non-Copy: `lookElementPlace` does not apply; the
probe is SEM166 on both (unrelated temporary rule). A published source-free `ItemsB` reads the same
call relation through its interface, which the change does not touch (argued, not executed).
Probes: `.buk/w4/p/`, runner `.buk/w4/run.sh`.

Evidence (PLACES-W4): focused selection `BorrowBaselineLedgerTests`, `FactProducerGateTests` and the corpus slices
`borrow-precision`, `borrow-places`, `memory-safety`, `arrays` under `BUK_VERIFY=shadow-assert`: 2724/2725, TRX
`.buk/test-results/3498754d33f14b17945f9fc0e7d1225f/k3nig_NULLPTRXDE_2026-10-21_18_10_15_net10.0.trx`. The 1 is
`fail/borrow-precision/r5-replace-spare-used-before`, which compiles on FINAL-INT 3cfb7c21d too (BP-R231, re-pinned
by FINAL-INT at its CLOSEOUT-B merge; not this change). No existing pin in these slices moved. Two intermediate
candidates are not the landed rule: one retyped handle and non-Copy elements (`View[View[T]]`, 54 failures), and
one resolved checked accessors in the call-result boundary (r5 path); `lookElementPlace` applies only to a Copy
aggregate element and the boundary resolves only shared element views. The ledger and gate tests also ran in
Production on 6ccb58383: 121/121 (TRX `.buk/test-results/52a7f06377fa4bf58301fbf62f5e8fd2/k3nig_NULLPTRXDE_2026-10-21_18_18_28_net10.0.trx`).
Each newly accepted S3 cell also runs with `Clobber` after the call (scratch probes `.buk/w4/p/w*.buk`): c6x,
the method form, the constant and the nested index all exit 42 natively and in the oracle build, so the span
reads the array, not a dead frame. The inferred generic `Pick(arr[0])` pin runs 42 (T = B). Probes rerun
with a cache keyed by the compiler hash (BP-R249), `.buk/w4/probes-final.txt`. Census: `places-census.py 7f9415bae`
(idempotent).

### BP-R253 (PLACES-W5): the store sink, one owner for the lent place

Review rev-places-s3 r1 F1 (P1): after BP-R248 lent the element view, a view of an indexed element
stored into a `change` parameter escaped a dead frame. `h.S = ItemsB(arr[i])` and its siblings were
accepted at 429b6980c and exited 7 after `Clobber`, also under shadow-assert; main 6560eba58 rejected
them (SEM351). BorrowForwarding's store retention read the stored argument's place with `place`, which
names no place for the element view (`MirField`/`MirViewRead` over a View-typed `MirInvokeSuccess` or
`MirBinary(MirFixedArrayIndex)`), so neither `storesIncomingBorrow` nor `storesDirectBorrow` fired.
Before BP-R248 the argument was a spilled copy local, which `place` named.

The repair adds one owner, `MirFacts.lentArgumentStorage`, for "the place a lent Look argument
names". For a field or view-read chain over a shared element view, directly or through an
element-address local, or a Look pass of one, it names the outermost array. The index is not
evaluated, so an unknown index names the whole array. Its helpers are `isElementAddress` (the one
element-address predicate, which `elementAddressLocals` now uses) and `elementStorage` (the array
an element lives in). Every consumer reads it, and the hand-written copies are deleted (F4):
- `BorrowCalls.lentElementPlace` (the call-result boundary): its element walk and the
  `elementViewIndex`/`throughElementViewLocals` helpers are deleted.
- `MirRelationInference.callBoundaryOrigins` reads `lentArgumentStorage`. Its local `elementStorage`
  and the `lentElementView` helper are deleted, and `placeLoan` reads `MirFacts.elementStorage`.
- `BorrowForwarding.storedPlace` serves `unretained.storedPlaces`, the non-borrow-carrying argument
  of `storesBorrowedResult`, and the entry-origin input reads of `incomingDependencies` and
  `inputRead`.

Audit of every consumer of an argument's place (`place [] arg` and kin):
| Consumer | Verdict |
| --- | --- |
| `BorrowCalls.valueBoundaryAt` (`lentElementPlace`) | owner: the boundary place is now the array root `{arr; []}` rather than `{arr; [Range(0, max)]}`, the place `callBoundaryOrigins` already named; behaviour-neutral (c1, c3, t1, a7, a8 and `call-result-span-of-indexed-element-write-live` unchanged) |
| `MirRelationInference.callBoundaryOrigins` | owner |
| `MirRelationInference.placeLoan` (in-place views) | `MirFacts.elementStorage`, the same algebra |
| `BorrowForwarding.unretained.storedPlaces` (incoming and carried loans) | owner (`storedPlace`) |
| `BorrowForwarding.storesBorrowedResult` (an owner argument of a borrowing call) | owner: the F1 sink |
| `BorrowForwarding.incomingDependencies` (an entry-origin callable or allocation-backed input) | owner |
| `BorrowForwarding.inputRead` (an entry-origin view read through a compiler-known loan) | owner |
| `BorrowForwarding.storesDirectBorrow` (`place [] operand` of a compiler-known loan) | outside the mapping's domain: its operand is the view operand of an in-place compiler-known loan (`arr[i].L.A.AsSpan()`), not a lent Look argument; an unnamed operand is an escape (fails closed: s11 SEM351) |
| `BorrowForwarding.forwardingSource` (`BorrowAffine.argumentPlace`) | separate, index-precise element place of a Change or checked access, not a lent view; unchanged |
| `BorrowForwarding` retiring transfers (`place [] value` of a `MirTransfer`) | not an argument |
| Closure captures (`captureDependencies`, `capturedTogether`) | captures name environment locals (MirClosureEnvironments), never an element-view value; unchanged. Probe c9 (`let f: func(): Span[i32] = \|\| ItemsB(arr[i]); h.S = f();`, `arr` a Look parameter): SEM351 in both modes |
| Token stores (`tokenStore`, `ownTokenReferent`, `uncoveredSource`) | read destination places of writes; the values stored through a token go through `unretained`, so through `storedPlace`. Probe k1 (`slot.Set(take Holder { S: ItemsB(arr[i]) })`, `slot: MutView[Holder]`): SEM351 "escapes into 'slot'" in both modes |
| `MirLowering.elementPlace` | not the same mapping: it decides at draft time what to lend, paired with the HIR, where no blocks or checked predecessors exist yet; the owner reads the form it produces; unchanged |
| `BorrowTokenReach.elementView` | reach classification of element reads (also `GetChecked`/`GetMutChecked`), not a place; unchanged |
| `BorrowRecovery.elementStorage` | storage recovery for spans, iterators and pointer offsets with its cache; a different question; unchanged |
| `BorrowExports.backedByLocal` | `elementAddressLocals`, now built on `isElementAddress` |

New pins, each failing before:
- Store-sink twins (fail, census row `soundness/look-indexed-element-store-sink`):
  - `look-indexed-element-store-change-field` (s1);
  - `look-indexed-element-store-change-field-local-array` (t3w);
  - `look-indexed-element-store-change-span` (s8);
  - `look-indexed-element-store-receiver` (s3).
  Each is SEM351, located; at 429b6980c they were accepted with exit 7 after `Clobber`.
- Closed main miscompiles (F2), with `Clobber` witnesses, on the stack row:
  - run, 42: `look-indexed-element-field-array-stack-witness` (e2),
    `look-indexed-element-generic-array-stack-witness` (e5) and
    `look-indexed-element-generic-array-method-stack-witness` (e6);
  - fail: `look-indexed-array-row-copy-escape` (n3, SEM351) and `look-span-element-call-result-span`
    (v1, SEM354).
  Main 6560eba58 exits 7 on each.
- The real aliasing pins: `look-indexed-element-change-array-aliasing` (a1) and
  `look-field-change-owner-aliasing` (a1b). The callee writes `arr[0]` (`b`) and then reads the Look
  `l`: 42. They are case references of the store-sink row because the owner also sets the
  boundary place of a lent element passed next to a `change` of its array.

Precision note (F3, carried to CLOSEOUT-002; sound): e7, a generic element with `requires T: Copy`,
is SEM354, while e5 without the bound runs 42. `lookElementPlace` asks `lendsStorage`, which a Copy
type parameter fails, so the pass stays a copy. Main accepted e7 as wrong code (exit 7). n2, the
in-place `arr[i].M[j].L.A.AsSpan()`, is SEM354 while the call form runs 42; for spans, the in-place
`s[i].L.A.AsSpan()` runs 42 while the call form is SEM354.

Evidence (PLACES-W5, compiler c19e1ca60):
- Probes ran one at a time through the light wrapper, with a cache keyed by the compiler hash
  (BP-R249). The runner is `.buk/w5/run.sh`; results are in `.buk/w5/results-w5.txt` and
  `.buk/w5/results-w5-shadow.txt`.
- The reviewer's full set (54 probes) was rerun in Production. Against rev-places-s3's candidate
  run, only s1, s3, s4, s5, s6, s7, s8, t3w and t3 moved, each to SEM351, as main has them. t3 is
  t3w without `Clobber`: it ran 42 by frame luck. Every other verdict and exit is unchanged.
- The PLACES-W4 witnesses (28) were rerun in Production, all unchanged.
- The F1 set, the F2 pins and the stack witnesses (21 probes) were rerun under shadow-assert,
  each with the same verdict.
- Focused selection: the reviewer's corpus filter plus `borrow-places`, `memory-safety`,
  `BorrowBaselineLedgerTests` and `FactProducerGateTests` (`.buk/w5/filter.txt`), 3583 tests:
  - under `BUK_VERIFY=shadow-assert`: 3580/3583, TRX
    `.buk/test-results/750b0dc4e78940b5934a67578539cf26/k3nig_NULLPTRXDE_2026-10-21_20_17_16_net10.0.trx`;
  - in Production: 3580/3583, TRX
    `.buk/test-results/2be25ea600a549ac92594c15c383e5be/k3nig_NULLPTRXDE_2026-10-21_20_27_37_net10.0.trx`.
- The three failures in both runs are FINAL-INT's own, not this change, and none involves an
  element view:
  - `run/borrow-precision/r5-replace-spare-used-before` (BP-R231);
  - `run/recursive-storage/derive-generic-option` (red from 277b3d507, CLOSEOUT-B BP-R219);
  - `fail/memory-safety/collect-lending-spans-source-mutate`, pinned red by FINAL-INT 257640784
    (CLOSEOUT-B FIXED-4).
- Census: `places-census.py 2159655cd`; a second run changes nothing. The script keeps a row the
  integration re-adjudicated after this member's run: BP-R133 re-owned
  `integration-observation/BP-R53/x-field-loop-view-SEM351` to PLACES with the gap
  `owning-repair-PLACES`, so its mechanism stays FINAL-INT's.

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

| matrix evidence/direct-local-field-store | 42 | 42 |

Oracle columns come from real oracle builds (BP-R139): `run.sh` rebuilds with
`BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the build client's environment into `out-oracle`,
and the instrumented executables differ from the plain ones; the matrix snapshot builds with
`runtimeInstrumentation: poison-quarantine-v1`.

Runs (TRX counted with `trx-summary`):

| Run | Commit | Result | TRX |
| --- | --- | --- | --- |
| focused, Production | `ff32bb0e0` | 2526/2526 (BorrowBaselineLedgerTests, corpus borrow-precision, memory-safety, token-reach) | `.buk/test-results/10421310475e44ee915ddf80400c6c4b/k3nig_NULLPTRXDE_2026-10-16_21_48_36_net10.0.trx` |
| focused, shadow-assert | `ff32bb0e0` | 2526/2526 | `.buk/test-results/94bcd6d4e6ac4dacabc9c481ea73ebaf/k3nig_NULLPTRXDE_2026-10-16_22_19_04_net10.0.trx` |
| `Slice=architecture` | `ff32bb0e0` | 192/192 | `.buk/test-results/dbe631fa7f97473c93b3d7589d876f05/k3nig_NULLPTRXDE_2026-10-16_22_33_25_net10.0.trx` |
| corpus + borrow-matrix sample, shadow-assert (BP-R142) | `ff32bb0e0` | 5061/5061 (CorpusTests0-15, BorrowMatrixSampleShard0-3) | `.buk/test-results/7d49f92598cd4b758b81579cf4a35912/k3nig_NULLPTRXDE_2026-10-17_00_31_12_net10.0.trx` |
| BorrowBaselineLedgerTests, Production (after F13) | F13 commit | 92/92 | `.buk/test-results/e30253d6dbbf45c5ad554eb5827c8ae5/k3nig_NULLPTRXDE_2026-10-17_03_23_47_net10.0.trx` |
| BorrowBaselineLedgerTests, shadow-assert (after F13) | F13 commit | 92/92 | `.buk/test-results/5985a85842d64637b8faefe7c3894853/k3nig_NULLPTRXDE_2026-10-17_03_56_35_net10.0.trx` |
| matrix case evidence/direct-local-field-store, shadow-assert (after F13) | F13 commit | ok 1 | `.buk/borrow-matrix/20261016-230207/report.md` |
| FIX R1-R3 focused, Production (SharedDowngradeTests, ledger, corpus borrow-precision, memory-safety, token-reach) | FIX commit | 2585/2585 | `.buk/test-results/fe2f34bcc60142889cc0c6b66448ba6f/k3nig_NULLPTRXDE_2026-10-17_06_41_45_net10.0.trx` |
| FIX R1-R3 focused, shadow-assert | FIX commit | 2585/2585 | `.buk/test-results/6dff9b58925c49d087953a16ee41a6c6/k3nig_NULLPTRXDE_2026-10-17_07_02_24_net10.0.trx` |
| FIX R1-R3 matrix `places/` source-free cases, shadow-assert | FIX commit | ok 4 | `.buk/borrow-matrix/20261017-031926` |
| FIX round 3 (rev-places-r2 R1) focused, Production | round-3 commit | 2587/2587 | `.buk/test-results/2f054977b7894661a1a5ca66554a9ba4/k3nig_NULLPTRXDE_2026-10-17_11_35_41_net10.0.trx` |
| FIX round 3 focused, shadow-assert | round-3 commit | 2587/2587 | `.buk/test-results/9e5e72f064e54261827d30c0fa44ecf8/k3nig_NULLPTRXDE_2026-10-17_12_03_47_net10.0.trx` |
| matrix snapshot, shadow-assert | `ff32bb0e0` | 3186 cases | `.buk/places/snap-cand5/snapshot.json` against `.buk/places/snap-base/snapshot.json` (`ffe430cce`) |

## Verdict moves against `ffe430cce` (BP-R38)

Full `tests/borrow-matrix` snapshot of the candidate compiler (BP-R157), diffed with `.buk/places/snapdiff.py` (`.buk/places/moves5.txt`). The F13 commit after the snapshot changes no compiler input; it only turns `evidence/direct-local-field-store`'s expectation from unsupported into `accept 42`, the verdict the snapshot already observed, and the single-case rerun above confirms it. Classes: base and candidate
have the same internal-error (2) and wrong-diagnostic (5) sets; the known-failure set loses the
three F9 marks; no false rejection.

| Case | Base | Candidate | Reason |
| --- | --- | --- | --- |
| box-take/assign-field-valid, g4b2b4/field-store-product-valid, g4b2b4/field-store-token-valid | SEM351 (known failure) | accept 42 | F1 (F9) |
| evidence/direct-local-field-store | SEM351 (unsupported) | accept 42 | F1 (F13) |
| box-take/assign-field-write | SEM351 | SEM202 | F1: the located conflict (F10) |
| g4b2b3/field-store-product-holder-live, g4b2b4/field-store-product-holder-live, g4b/s7-product-holder-overwritten-live | SEM351 | SEM202 | verdict kept, located conflict ("Deviations", BP-R110 item 2) |
| audit/b5/lp03-view-carried-in-struct-across-backedge | SEM351 | SEM202 | verdict kept (expects SEM202 or SEM351): the view carried in a local struct is a field-store loan, conflicting at the back-edge write |
| places/sf-* (4 new source-free cases) | - | as expected | new |

Text-only: `g4a/rr01e` and `g9/rr01e-element-store-downgraded-token` keep SEM202 at the same
position and message; the related label "'arr' is declared here" is gone, since the
per-definition reading attributes the downgraded write token to its definition (`h.Span`), not to
the array local that holds it.

The FIX for rev-places-r1 changes HIR capsule verification only (HIR086 on imported
executable-capsule bodies; source HIR never runs it), so no source verdict moves: the focused
corpus selections and the source-free `places/` matrix cases keep their verdicts, and no heavy
rerun was needed (coordinator FIX order).
