# C1 phase 2: element backing separated from the buffer, in bodies and at the boundary (design note)

Status: accepted by CO-R68 with binding constraints (loads vs views; one write scanner; importer mirror; pins first) (C1-3, 2026-10-23; CO-R63 3a/3b); builds on [BP-R185's note](../../borrow-precision-001/members/element-backing-design.md).
**Invariant (one sentence).** A loan reaches an element of a container only through a value that
reached that element (a construction value, a retention, a derived write, an allocator a callee
may allocate a stored element in); the backing loan of the container's own buffer stays on the
buffer and reaches no element selection, unless an untracked writer could have put an element there.

## Problem
- **v70 (body).** `xs = List[Span[u8]].Create(1, in: temp)` gets a scratch BackingLoan carried at
  `xs` with an empty path (`BorrowIssue.issueScratchBackingLoans`). `for v in take xs` recovers `v`
  as an element load of `xs` at `[Range]`. `BorrowRecovery.recoverLoadedLocal` reports that load
  as an origin (unknown mutation). The root carrier covers every element path, so `v` (a static
  span) carries `temp`, and `keep.AddReserved(v)` fails with SEM329. Change A
  (`creationBufferAllocator`) removed the same upper bound in the backing recovery only.
- **vB3 / sfB-swaps-ts-valid (boundary).** `SwapS(sp: MutableSpan[T], take e: T, change keep)` stores
  the old element of `sp` into `keep`. A write token is no retention source (SEM201,
  `SignatureBinding`; `inferRetentions` skips tokens), so the callee fails with SEM351.

## Mechanism
1. **Buffer loans are marked.** `issueScratchBackingLoans` records each loan issued for a
   collection creation's storage destination (`BorrowCalls.collectionStorageDestination`) as a
   buffer loan of its carrier local (a new `BufferBackingLoans: Dictionary<LoanId, LocalId>` in the loan state).
2. **Element selections skip them.** When a carried-loan reading selects an element path of
   local C (Range, Index, Affine*), buffer loans of C are excluded, in the one place where a load
   origin becomes its carrier's loans (BorrowIssue carrier reach). Whole-value and buffer accesses
   keep the loan; an element view still borrows `xs`, so it cannot outlive the buffer.
3. **Fail closed.** C's buffer loans cover elements again when C, or a token or view derived from
   C, is passed Change, or as a write token, to a call whose contract is undescribed. They also do
   when C reaches an untracked alias (aggregate store, capture, unknown return path), when its
   stores cannot be recovered, or on budget exhaustion. Recorded per local as a
   `BufferElementsOpen` set computed in the same pass.
4. **Change A folds in.** `creationBufferAllocator` (backing recovery) is replaced by rule 2,
   which gives one owner for both recoveries. ecd3c9474's restriction becomes unnecessary because
   the borrow recovery keeps initializer loans (they are not buffer loans).
5. **Boundary (vB3/sfB; public semantics).** `backed_by(target, token)` with a write-token source
   means "target retains the element backing of the token's referent": `RetainedDependencies.ElementBacking`,
   read at the caller as the referent's element loans under rules 1-3. `inferRetentions` infers it
   for a token whose element is moved out (`MovesElementOut`, Replace) into a Change input.
   SEM201's grammar admits a write-token source. No new `.bki` atom; the projection is unchanged,
   the meaning is extended. This needs a decision-log row and a `language/` update (borrowing contracts).

## Twins (stay rejected, located)
bp-r211-* (12), bp-r238-{b3,e2,e8,f1,h1,h2}, bp-r179 q01-q10/w03-w05, bp-r202-n05*,
bp-r117b-rev-a1, fn2-a1-change-token, every `c1-*-temp` fail pin (F1, F1a-c, F2, N-1, uS*/uB3 temp
twins), u4-swapstated-temp-element, `qualification/stringview-live-backing` (borrow loans, not
buffer), plus new temp-element twins of v70 and vB3/sfB (in both library modes).

## Golden impact (expected)
Flips to run 42: v70, pv r01-r21/a02-a04/c02 and nv n01-n06 where the only blocker is the buffer
bound, vB3, sfB-swaps-ts-valid. Fail pins: no verdict moves; any location move is listed.
Census: the upper-bound row and a new vB3/sfB row become fixed. Before READY: borrow-matrix sample,
BP-R233 (169 probes + sf/sf2, both modes, native + oracle).

## FN2 lift and performance
- **FN2 lift (BP-R178): a NEW mechanism with a case.** The FN2 prior payload reads EB of the slot's
  referent (rule 5's caller reading). Case: the FN2 storage twin runs 42, while a1, fn2-a1-change
  and q/w stay rejected. It is done after (a)/(b), in the same branch.
- **Performance (BP-R238a/e): a record, no case.** Rule 2 is a set lookup per carried loan; the
  ~4x on pathological inputs is the derived-write scans (row c). mirWork stays exact.
