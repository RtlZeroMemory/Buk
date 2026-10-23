# C1 design: element backing EB(C) (BORROW-ELEMENT-BACKING-001)
Base `3cf422e1c`. Rulings BP-R178, R185, R211, R217, R230, R232, R238(a,d,e), R268; CO-R1..R8.

**Invariant (BP-R236 style).** A value read or moved out of an element of a container C is backed
by what provably reached C's element storage (its construction elements, every retention into C,
every write through a token or view derived from C, and at a boundary the caller's backing of the
argument it was given), never by the allocator that backs C's buffer; a path into C's elements the
recovery cannot follow falls back to C's whole backing.
Premise: no List/SmallList/OwnedArray operation exposes or uses its buffer allocator for an element
(the MirList* operations are AddReserved/Reserve/views/iteration; no allocator accessor exists).
**Root cause (two upper bounds).** The read side already asks for an element (`recoverPayloadRead`
pushes the container with `RangeProjection :: selection`). (1) The compiler-owned creation contract
(`BorrowCalls.ownerCreation`/`storageOwnerBacking`) states `BackedBy(result, storage)` on the whole
result, so an element selection of `List.Create(n, in: temp)` reaches `temp`. (2) BP-R179's
viewed-backing follow (`recoverValue`, compiler-known loan arm, `FollowsViewedBacking`) pushes the
view's operand with the EMPTY selection, so a token reached through a view struct, tuple, capture or
view argument (pv r10, a02-a04, c02, nv n01-n06) reads the whole container.

**Owning functions and data flow** (all in `BorrowRecovery.fs`/`BorrowCalls.fs`, < ~150 lines, no
reorganization, CO-R4; a perf memo larger than that goes in a new file).
- Producer (EB is what these compute on C at an element selection; no new stored fact): reaching
  definitions/stores (`recoverLoadedLocal`), own-body retentions (`recoverCallRetentions`, BP-R160a),
  the BP-R211 join (`recoverDerivedWrites`/`joinDerivedWrites`/`derivedWriteSites`), and construction
  elements (an OwnedArray initializer's results: see the BLOCKED finding below, fixed first).
- Change A: `recoverTransfers` does not follow an owner creation's StorageDestination argument
  (`MirBoxCreate`/`MirSystemBoxAllocate` of a List, SmallList or OwnedArray) for a selection that
  starts inside the result's elements. Precondition checked at GO: every unsafe twin is rejected by
  its own retention/write/initializer arm, not by this fallback (u-r01s, u-oa-* probes).
- Change B: the viewed-backing follow pushes the operand with the view's own selection: element
  views (list/array/span `AsSpan`/`AsMutableSpan`, span `Get*Checked` tokens, iteration items,
  sub-slices) select the operand's elements; every other view keeps `[]`.
- FN2 (`MirRelationInference` FN2 `tokens`, BP-R178 filter): allocation-backed payloads admitted only
  after a1, fn2-a1-change and q/w are rejected through EB (callers read the prior payload through
  `priorPayloadArguments` -> `recoverPayloadRead`, i.e. at an element selection).
- Fail closed (unchanged): unresolved element storage, untracked derived views
  (`tokenMayWriteLocal`), unknown/incoming stores, work exhaustion (located capacity refusal).
**Boundary / `.bki`.** No new atom. `backed_by(result, token)` reaches the caller's token argument,
which Change B follows at an element selection. `backed_by(result, xs)` on a container parameter stays
the whole container (documented upper bound); `ElementBackedBy` only if a twin needs it (none planned).
**Other rows.** is-bound reborrow: give `forwardedSources`' weaken check a sibling that keeps the
payload's backing (EB of the holder); 2 h box, else NEW record. collect-into-list: the cause is the
template contract reading, not `lib/`; contract needed from C2: EL1 (own facts + deferred open paths)
lets CollectIntoList publish `BackedBy(result, storage)` with `I.Item` deferred: route to C2, fallback
carry with record. Uncharged scans + perf: charge `derivedWriteSites` and the `reaches`/
`elementStorage`/`rawOrigin` walks to `JoinWork` before walking; memoize `derivedWriteSites` per
(function, local) if shown independent of `ReportsCall`/`ReadPoint` (the walk stays per query);
keep N=15/N=8 rows, add N=50; mirWork exact.

**Twins (stay rejected).** bp-r211-* (12), bp-r238-{b3,e2,e8,f1,h1,h2}, bp-r179 q/w/a04/c02 pins,
bp-r117b-rev-a1, fn2-a1-change, bp-r202-n05*, new `u-r01-elem-temp`, `u-r01s-list-storage-elem-temp`,
`u-oa-init-temp`, `u-oa-storage-init-temp`, element-temp form of each regenerated pv shape.
**KILL.** Two failed approaches stop the row with data; any accepted unsafe twin reverts to the
container upper bound and reports BLOCKED; early REPAIR-vs-NEW for rows that do not fit the box.

**Evidence.** pv/nv probes 42 natively and in oracle builds; twins located; BP-R233 rerun of the
bp-r179/r202/r211/r238 sets plus {List, OwnedArray, SmallList, fixed array} x {direct, view struct,
tuple, closure, view argument, generic, FN2 helper} x {element storage, element temp}; focused once
under shadow-assert; borrow-matrix sample once before READY.
