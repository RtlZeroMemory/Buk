# CARRIED-LOAN-CONTAINERS-001: containers and Change inputs keep the loans of the values they hold

| Field | Value |
| --- | --- |
| Lane | M (borrow story slice M7, [BORROW-STORY-001](BORROW-STORY-001.md)) |
| Minimum review tier | C (borrow and ownership); BA5 sprint process |
| Depends on | M3 ([ARGUMENT-CLOSURE-LOAN-001](ARGUMENT-CLOSURE-LOAN-001.md)), M4 ([TAKE-VIEW-RETURN-LOAN-001](TAKE-VIEW-RETURN-LOAN-001.md): the one BA1 transfer definition in `BoundaryRelations`) |
| Decisions | BA1, BA2, BA3, BA5, BA8 (retention, from the coordinator's ruling below); the coordinator's using-witness ruling (below) |
| Profile | stdlib-core |
| Status | done (M7, BA5 sprint) |

## Goal

Created by the coordinator from M3's review (`.buk/reviews/borrow-m3/`: rules
F1 remainder, N1; code F1 remainder). All three items are wrong code (P1) on
`origin/main` c963d9f4; there is no audit hole ID.

1. **Payloads keep their loans.** A closure or view held in a `Box`, `Shared`,
   `Weak` or `Atomic` payload keeps its capture or view loans for as long as the
   owner (or a claim to it) lives. Today `Box[func(): u8]`, `Box[Span[u8]]`,
   `Shared[…]` and a `Weak` downgraded from it drop the loan and the program
   runs with the overwritten value (exit 7).
2. **Change inputs retain transferred values.** Storing a borrow-carrying value
   through a mutator transfers its dependencies into the container:
   `l.AddReserved(|| a[0])`, `l.AddReserved(a.AsSpan())`, `List.Add`,
   `SmallList.Add`/`Set`, `OwnedArray.Set`, and user or Std functions with a
   Change input and a Take input (`StringMap.Add`). After the call the
   container carries those loans, so a conflicting write while it lives is
   SEM202. (`Insert` and `Push` do not exist on the compiler's containers; user
   methods of those names are covered by the general rule.)
3. **The using-witness ruling.** Std must keep building when item 1 follows
   `Shared` payloads: M3 saw `Std.Runtime` `Channel.Create` fail with SEM351
   and suspected the discharge closure's capture of its `using` witness.

## Rulings and choices

- **Coordinator ruling (item 3).** Capturing a `using` witness to call a static
  interface member creates no loan when the witness type cannot lend
  (`BorrowClassifier.Lends` false): it is captured by copy like any
  non-lending Copy value. **Finding:** the discharge closure
  `|take value| D.Discharge(take value)` captures nothing (a static member call
  through a type parameter binds as `BoundInterfaceCall` with no witness value),
  so the ruling needed no code. M3's SEM351 came from `Channel.Create`'s raw ring
  pointer (`slots.StablePointer()`), whose loan of the local owned array reached
  the returned `Shared[ChannelControl]` once Shared payloads were followed. Raw
  pointer loans are the unsafe code's obligation beyond the carriers that can
  hold a raw pointer (fields, fixed arrays, an owned array), so collections,
  owners and claims do not carry them (`MirFacts.borrowReachableTypes`,
  `BorrowCollectedLoans.RawPointerLoans`). The ring pointer is stable internal
  backing (layer E).
- **Item 1: one payload list.** Borrow-carrying and callable-holding types
  follow the same held payloads (`MirFacts.heldPayloads`: tuples, views,
  List, SmallList and its iterator, OwnedArray, Box, Shared, Weak, Atomic); HIR's
  relation types follow the same list. A single-value owner's creation
  (`Box.Create`, `Shared.Create`) is a compiler-owned transfer contract
  (`MirBorrow.ownerCreation`: `backed_by(result, payload)`, BA1), and a
  collection's creation (`List.Create(capacity)`) owns fresh storage.
- **Retention spelling.** `backed_by(self, value)`: `BackedBy` with a Change
  input as its target, interpreted once (`BoundarySignature.isRetentionTarget`,
  `isRetentionSource`, `RelationDescriptor.retentions`), beside M4's transfer
  definition. It names whole inputs; its sources are Take inputs and Look
  inputs that are not write tokens; it lends nothing (`lending` drops it); a
  stated retention is an upper bound in refinement, and an unstated slot or
  callable contract reads none (`satisfies`). Validation rejects any other form.
- **NativeWriteFailure (M4 regression).** A view of a Take input's own storage
  has no inferred origin (`InferredBorrowOrigin.deriveStorageView`), so it is the
  consumed-storage escape (SEM351) and no longer an inferred transfer; a view
  the Take input carries is a transfer, which the `From` slot does not state
  (SEM356). The test pins both user diagnostics instead of an infrastructure
  failure.
- **Coordinator ruling (item 2), replacing the writer's first choice.** A
  blanket signature rule ("every Change input retains every Take and Copy-Look
  input of the call") is sound but rejects ordinary code
  (`writer.Write(buf.AsSpan()); buf[0] = 1; writer.Flush()`, every I/O,
  formatting and hashing call with a Change sink and a view). Retention follows
  the contract states of `compiler/borrow-solver.md` instead:
  1. **Body-bearing functions:** retention into a Change parameter is a
     relation fact inferred from the body. As built: HIR relation inference is
     today's publisher of body relations (borrow-solver.md, "Today"; BA6 moves it
     to MIR), so `HirRelations.inferRetentions` infers it for the published
     contract and MIR verifies every store against it
     (`MirBorrow.rejectUnretainedStore`, SEM351), as MIR re-checks result
     relations. A Change
     parameter retains an input's dependencies only when the body stores that
     input, or a value derived from it, into the parameter's reachable storage.
     It is one new relation direction (input to Change parameter), defined once
     in `BoundaryRelations` beside M4's BA1 transfer definition and reusing its
     composition. The caller issues the retained loans onto the container.
  2. **Bodyless interface slots and callable types:** the default reading is no
     retention. That is sound because implementations and callable values must
     refine the slot or type contract (SEM356 for a conformance, SEM359 for a
     callable conversion): an implementation that stores an input into a
     Change parameter needs a slot that states the retention. The stated
     spelling reuses the relation syntax when it can express "parameter backed
     by input" (`backed_by(self, x)`), which it does (Retention spelling above).
  3. **Bodyless boundaries that cannot be verified** (FFI and runtime-link
     externs, native-only imports without a capsule): conservative. As built:
     foreign and runtime-link imports are conservative
     (`BoundarySignature.conservativeRetentions`); a source-free import's
     published relations are its producer's inferred contract (the documented
     producer-trust boundary), read like any stated one. A Change
     parameter retains its Take and borrow-carrying Look inputs unless a stated
     contract says otherwise (BA1: unknown is not independence).
  4. **Containers:** Std containers have bodies or capsules and get retention
     from rule 1. The compiler-intrinsic mutators (`List.AddReserved`/`Add`,
     `SmallList.Add`/`Set`, `OwnedArray.Set`) carry the same fact as their
     compiler-owned contract (the value retained by the receiver), expressed in
     the same atom, so inference through a body that calls them composes.
     `l.AddReserved(a.AsSpan())` then a write to `a` while `l` lives is SEM202;
     `writer.Write(buf.AsSpan())` then a write to `buf` builds.
- **Kept from the first choice.** A value moved between two Change inputs is not
  retention (its sources are Take and Look inputs): `Swap(change x, change y)`
  stays SEM351 in the callee. A borrow of an input's own storage (a view of a
  Look array parameter), or a view of a Look write token's referent, stored into
  a Change parameter stays SEM351.
- **Erased interface values.** An erased value exists only as a scoped Look
  argument (SEM180 for a local, SEM193 for dispatch that could call a closure,
  SEM194 for an unstable value); its packed local's loans are already checked
  (the guard case passes today). No erased owner exists to follow.
- **Atomic.** `Atomic[T]` admits only integers today, so no payload can carry a
  loan; it joins the payload list for completeness, with no program to test.

## Acceptance

Corpus cases `tests/corpus/{fail,run}/memory-safety/carried-loan-*.buk`; the
matrix programs `tests/borrow-matrix/m7/`.

| Case | Today (c963d9f4) | Expected |
| --- | --- | --- |
| Box closure, Box span, Box struct-of-closure, Box call result | exit 7 | SEM202 |
| Shared closure, Shared span, Weak from Shared | exit 7 | SEM202 |
| Box closure after its last use | 49 | 49 |
| erased argument, let-bound view beside `change a` | SEM202 | SEM202 (guard) |
| `List.AddReserved`/`Add` of a closure, a view, a let-bound view, a taken closure | exit 7 | SEM202 |
| `SmallList.Add`/`Set`, `OwnedArray.Set` of a view | exit 7 | SEM202 |
| user Change + Take function, `change self` method, generic `Push[T]`, field receiver, list of struct-of-closure, list of lists | exit 7 | SEM202 |
| user Change + Look Copy view (stored, or its prefix stored) | exit 7 | SEM202 |
| `change self` method storing its Take view in a field | SEM351 in the callee (false) | SEM202 at the caller; the last-use twin 42 |
| Change sink that could hold a view but never stores it; Change list + Take view never stored; generic call through a slot stating no retention | 42 | 42 |
| conformance storing its Take input into `self` on a slot stating no retention | SEM351 | SEM356 |
| function retaining its Take view converted to a callable type stating no retention | accepted | SEM359 |
| closure storing its Take view into a list it captures by Change, coerced to a callable type | accepted | SEM359 (retention into an environment is not stated) |
| Box or Shared returned by a call that takes the view (`Wrap(take s): Box[Span[u8]]`) | exit 7 | SEM202; the last-use twin 42 |
| slot stating `backed_by(self, s)`: a generic call through it; the valid twin; an implementation retaining nothing | exit 7 / 42 / 42 | SEM202 / 42 / 42 |
| Std `StringMap.Add` of a view | SEM351 at 1:1 (false) | SEM202 |
| callee stores a view of a Look array parameter | exit 42 by chance | SEM351 |
| callee stores a shared view of a Look write token | exit 7 | SEM351 |
| two Change views swapped | SEM351 | SEM351 (guard) |
| list last use before the write; other place; scalar payload; write before the store; list consumed before the write; shared read with a Look capture; Change u8 beside a Take view | 42 | 42 |
| `StringMap.Add` with the write after the last use | SEM351 (false) | SEM351 for now: its failure payload carries the Take value and failures have no relation slot (backlog) |
| `Channel.Create` run; the witness closure in a Shared payload and returned | 42 | 42 |
| Review regressions ("Today" is the reviewed candidate c66d87b4 for these rows): a view of a retaining list then an add or a consume; `Box.Get` then consuming the Box | exit 7 / MIR061 | SEM202; the last-use twins 42 |
| A function filling a local list from its Take or Look view and returning it | MIR062 | SEM202 at the caller's write; the read-before-write twin and a SmallList 42 |
| Callee reaching its Change parameter through a local list (`l = tmp`, `Move(change l, take tmp)`), by an indexed store (`cells[0] = s`, `h.Items[0] = s`), in a loop, on one branch, or on an array-element argument (`change hs[1]`) | exit 7 | SEM202; the last-use twins 42 |
| The same indexed store in a conformance or a function coerced to a callable type | exit 7 | SEM356 / SEM359 |
| A retaining list passed through `Pass(take k)` | exit 7 | SEM202 |
| Invalid stated forms: a Change or write-token source, a Look target, a path target, a Look receiver on a slot | HIR022 infrastructure | SEM201 |
| A stated `backed_by(l, s)` on a plain function; the same with a body storing nothing | exit 7 / 42 | SEM202 / 42 |
| A view of a Look list's own storage, an element read through a Look list or view of views, or a Take view stored through a Look MutView | exit 7 or 42 | SEM351 (the element reads are fail-closed; backlog) |

- No case produces `internal compiler error` or `infrastructure:` text.
- `borrow-matrix run` (the whole audit set) adds no internal error or wrong
  code compared with `origin/main`.
