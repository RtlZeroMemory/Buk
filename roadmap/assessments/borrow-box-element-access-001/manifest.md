# Box place access manifest

Base: `01708438570c44188594bab95bc748b27fd626f0` (PR51). Preserve the fresh
Release compiler and exact-input snapshots under `.buk/reviews/borrow-box-element-access-001/`.

Invariant: non-consuming Get observes a Box held in a checked element or field
place under shared authority. It neither transfers the Box nor gains reclaim
rights. Copy of a Span descriptor retains payload backing and the necessary
Box owner dependency. Unknown facts are never independence.

Base first refusal: fixed-box-element-get.buk reaches SEM039. Index
binding produces View[Box[Span[u8]]], while BodyBinding.viewedStorageOwner
recognizes only collection reads and StorageBinding.tryGeneralUnary omits Box.
The supported route must read the borrowed Box place and reuse BoundBoxGet,
HirBoxGet, MirBoxGet and the existing backend pointer extraction. Local Get
already uses this operation contract. Trace admission and borrow forwarding
before deciding whether another consumer needs repair.

Finite outcomes:

- Generic fixed-array identity reads 42; native instrumentation proves live
  payload/referent backing and exactly one final release per allocation.
- Last-use backing reuse accepts; live backing write/drop and live owner drop
  reject. Two elements/branch selections observe distinct 42 and 7.
- Local Get and a field containing a fixed array use the existing shared
  operation. Direct Box fields retain their independent SEM150 admission
  restriction. Immutable holders and
  Get on writable payloads do not acquire write authority; local GetMut remains
  the writable control.
- Element ownership extraction and IntoInner through a borrowed projection
  reject; ordinary whole-array transfer and final reclaim execute.
- A published generic producer is consumed with its source removed. Payload
  read accepts and a live backing mutation rejects in the consumer. Producer
  rejection does not count as consumer evidence.
- Ordinary fresh Box receivers reuse MirLowering's existing statement-local
  materializer. Their payload can be read within that statement; keeping the
  view past it rejects SEM354. Native counters distinguish statement reclaim
  from final array-owner reclaim.
- Independent HIR/MIR invariant fixtures are needed only if such an invariant
  changes; unchanged verifiers retain their existing targeted checks.

Contracts: language/arrays.md checked places and movement; language/borrowing.md
shared views, Copy dependencies and NLL; language/ownership.md storage reclaim;
std/memory-storage.md Box; BA1 and BF-G10R2 in development/decision-log.md.

Exclusions: Look/Change Box parameters, direct generic Box arguments, direct
element Take, consuming Box iteration, nested owners in Box payloads, new
alias precision or relations. Preserve PR51's relation/cleanup/alias/typed-edge
repairs. No spelling census, broad framework, new primitive or verifier bypass.

Review boundary completion: fresh MustDrop owners observed through Get (including
computed containing arrays) retain SEM166. Held MustDrop element places remain
borrowed; the held-element seed proves admission only. A concrete Take Box
observer reads before IntoInner transfers its payload into use. Computed array
backing is registered in the existing statement scope: an immediate payload
read accepts, while an explicit copied Span kept across scope expiry rejects
SEM202 with the ordinary checked-place witness. Native counters prove exactly
one statement-time Box reclaim, with referent backing still live.
