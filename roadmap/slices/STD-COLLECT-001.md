# STD-COLLECT-001: FromIterator and Collect (SB2)

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B (C when the ownership checker needs a repair, which OD6 expects to be likely) |
| Depends on | GENERIC-IFACE-001 (generic interfaces with ordinary methods; cross-lane, see the roadmap table); STD-KERNEL-001 (landed module structure) |
| Unblocks | DECL-CONTAINERS-001 (no Kernel→Memory cycle once List is declared in Std.Memory), MIGRATE-HEAP-001 |
| Decisions | OD6 (owner ruling, 2026-09-25, amendment 5: the use/Take contract and verified residual and destination cleanup), OG1, SB2, SK1, IT5, SB15, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Kernel never allocates (SB2). `Iterator.Collect[C](take self, in storage)`
requires `C: FromIterator[Self.Item]`; `FromIterator[T]` is declared in Kernel,
and List implements it in Std.Memory. Kernel's `Collect` stops naming `List`.
Today's Kernel `Collect` is `change self` and returns `List[Self.Item]`; this
slice moves it to SB2's `take self` under the ownership contract below.

## Why now

STD-KERNEL-001 split this part out under W4 (decision SK1): `FromIterator[T]`
is a generic interface, which the compiler did not admit (SEM108, then HIR022).
GENERIC-IFACE-001 admits generic interfaces. This slice then lands SB2 before
DECL-CONTAINERS-001 declares List in Std.Memory, where Kernel's current
`CollectIntoList` would become a Kernel→Memory cycle.

## Scope

- **`FromIterator[T]` in the root module `Std.Kernel`,** next to the Iterator
  protocol. Recommended shape (SK1): a builder whose loop is owned once by
  Kernel, so every destination implements three small members and the generic
  part stays a thin shell (SB15):

  ```buk
  export interface FromIterator[T]
  {
      func StartCollect[D](using discharge: D, in storage: Allocator): Self fails AllocError
          requires D: Discharge[T];
      func ReserveNext(change self) fails AllocError;
      func AddNext(change self, take item: T);
  }
  ```

  `ReserveNext` guarantees room for one item before `Next` runs, so `AddNext`
  cannot fail and a taken item is never stranded. The destination owns its
  discharge policy: it receives it at construction (`StartCollect`), as List
  captures it today.
- **`Collect`:** `func Collect[C, Error, D](take self, using discharge: D, in storage: Allocator): C fails Error`
  with `requires C: FromIterator[Self.Item], D: Discharge[Self.Item], Error: From[Self.Error], Error: From[AllocError]`.
  The failure contract keeps today's form until ERROR-COMPOSE-001 replaces it
  (IT5: `Self.Error | AllocError`). The loop is a Kernel helper, as
  `CollectIntoList` is today; `CollectIntoList`, `CollectStep` and
  `CollectAddItem` are replaced by it.
- **List's conformance in `Std.Memory.Collections`** (or wherever List's
  declaration lands; before DECL-CONTAINERS-001 it is a conformance of the
  builtin head). Other first-party collections with an obvious item type may
  conform in the same slice.
- **Migrate every first-party caller (SB7).** `Collect(in: storage)` without an
  expected type no longer infers List; callers write `let values: List[T] = …`
  or `Collect[List[_]](…)`. Today's callers: `tests/Buk.Tests/IteratorTests.fs`,
  `tests/Buk.Tests/NativeConcurrencyTests.fs`,
  `tests/corpus/run/iterator-map-filter-collect.buk`,
  `tests/fixtures/native-spine/s18-o2/iterator-filter-map-fold`.

## Decided contract: ownership of the source and the partial destination (OD6)

SB2's `take self` must satisfy the fallible-Take law
([ownership](../../language/ownership.md), [constitution](../../language/constitution.md)):
every fallible operation that takes an owner has a verified Returned,
Transferred, Discharged or Committed disposition for it on every failure edge;
a callee's cleanup registration of its taken owner (`use retained = take
incoming;`) is a verified Discharged disposition on every exit it covers
(stated in ownership.md by OWNER-RULINGS-001). The STD-KERNEL-001 prototype
was rejected with `SEM174 fallible Take owner 'self' has no Returned,
Transferred, Discharged, or Committed disposition on this failure edge`. The
owner chose option (a) on 25 September 2026, corrected by amendment 5:

- **`use` and Take are compatible.** A source bound with `use` may be passed to
  `Collect(take self)`: ownership.md already says that a Take, return, storage
  or take-self call disarms the caller's cleanup on that path. The earlier
  claim that a MustDrop source "can no longer be `use`-bound at the call" is
  withdrawn. The NativeConcurrencyTests shape
  `use source = Resources.Create(…); use values = await source.Collect(in: storage);`
  (and its failing twin with `FailingResources`) keeps its source text and its
  close-count assertions, apart from the SB7 migration of the target type
  (`Collect[List[_]]` or an annotated binding) that every caller gets.
- **Responsibility moves at call entry.** Before successful call entry
  (argument evaluation, including a failing or panicking argument), the caller
  keeps responsibility and its `use` registration still runs. After entry the
  callee owns the source on success, typed failure, cancellation and Panic.
- **Residual source.** After entry the callee disposes the residual source
  exactly once on every exit, success included (an exhausted source can still
  carry an obligation), through a verified existing mechanism, selected
  statically for the instantiated source type:
  1. an obligation-free source needs nothing (the `@default_noop` zero-state
     witness);
  2. a source with a statically known `@cleanup` is disposed by that cleanup,
     registered by the callee on its taken `self` exactly as
     `use retained = take incoming;` registers a MustDrop Take parameter;
  3. otherwise an explicit residual-source policy (`using residual: R` with
     `R: Discharge[Self]`) in lexical scope.
  A source with none of these is rejected at the call with a diagnostic naming
  the missing disposition.
- **Partial destination.** On every failure edge after construction the callee
  disposes the partial destination exactly once, through the same kinds of
  verified mechanism for the destination type `C`: obligation-free, a
  statically known `@cleanup` of `C`, or an explicit `Discharge[C]` policy. The
  item policy passed to `StartCollect` (`D: Discharge[T]`) lets the destination
  discharge its items, but it alone does not prove that an arbitrary
  destination is disposed: the `FromIterator` contract or the call must
  establish the destination's own disposition. On success the destination is
  Transferred to the caller.
- **Items.** Every item that `Next` yields is transferred into the destination
  before any later failure point (`ReserveNext` runs before `Next`, so
  `AddNext` cannot fail); no item is ever outside both the source and the
  destination, so each item is disposed exactly once, by the destination on
  success or by the destination's disposition on failure.
- **Failure matrix.** The contract is stated and tested for each edge:
  construction failure (`StartCollect` fails: no destination exists; the
  residual source is disposed), reservation failure (`ReserveNext` fails:
  partial destination and residual source disposed; no item was pulled),
  source failure (`Next` fails: both disposed; fused contract IT9), success
  (destination returned; residual source disposed), Panic (in `Next`,
  `AddNext` or a destination member: both disposed through controlled frame
  cleanup) and applicable cancellation (a suspending source cancelled after
  entry: both disposed during the drain; before entry the caller keeps the
  source).
- **Repair owners, not call sites.** If the ownership checker cannot yet
  verify mechanism 2 for a type parameter resolved at instantiation, or the
  destination disposition, the slice repairs the checker; it does not change
  `take self` to `change self`, require a plain binding instead of `use`, or
  add a Collect-specific intrinsic (OG1).
- The alternatives were returning the source in the failure data (which
  changes IT5's `Self.Error | AllocError`) and `Collect(change self)` (which
  reverses SB2); both were not chosen.

### Design gate: how one generic body selects the disposal mechanism

`Collect` is one generic Kernel body; the three mechanisms above are selected
per instantiated source type and per destination type. No bound expresses
"has a `@cleanup`" today, so the selection is a mechanism question, not a
spelling question. Constraints:
- The mechanism is general language machinery that any generic body can use
  (for example a compiler-owned, cleanup-backed witness that satisfies a
  disposal bound, or a verified generic `use` registration of a type
  parameter checked at every instantiation), never a Collect-specific
  intrinsic or a specialization on the source type (P4, OG1).
- The ownership law's disposition for a cleanup registration
  ([ownership](../../language/ownership.md): a callee's registration of its
  taken owner is a verified Discharged disposition) applies unchanged.
- A generic caller (`func F[I](take it: I) … it.Collect(…)`) gets its
  diagnostic at its own call when the mechanism cannot be established from its
  bounds, and its own contract states the bound it needs; a concrete caller
  gets it at the `Collect` call.
- The chosen mechanism and its public spelling (the residual policy parameter,
  the destination's disposition requirement) are recorded in the decision log;
  a choice that fixes public semantics is a `proposed` entry that waits for the
  owner's ratification before it lands.

## Out of scope

Error-set composition (ERROR-COMPOSE-001); opaque adapter results
(OPAQUE-RESULT-001); declaring List in Std (DECL-CONTAINERS-001); fixed-array
destinations (`language/arrays.md` keeps them out of unknown-cardinality Collect).

## Acceptance

- `Collect` into List works from Kernel without Kernel importing Memory; Kernel
  names no List.
- A user collection implementing `FromIterator` is a valid `Collect` target
  (corpus), including one whose `StartCollect` uses its discharge policy for a
  MustDrop item type.
- The OD6 failure matrix, each case with observable counts (a shared counter
  per item, per source and per destination) in native runs:

  | Edge | Source kind | Expected |
  | --- | --- | --- |
  | success | obligation-free | values correct; nothing to dispose |
  | success | `use`-bound source with `@cleanup` (NativeConcurrencyTests shape) | source cleaned once by the callee; the caller's `use` is disarmed (no second close); same close counts as today |
  | construction failure (`StartCollect` fails) | `@cleanup` source | source cleaned once; no destination built |
  | reservation failure (`ReserveNext` fails after k items) | `@cleanup` source, MustDrop items | k items discharged once through the destination's disposition; source cleaned once; no item lost or discharged twice |
  | source failure (`Next` fails after k items) | `@cleanup` source (`FailingResources` shape), MustDrop items | as above; the failure propagates as `Self.Error` |
  | source failure | source with an explicit residual `Discharge[Self]` policy and no `@cleanup` | policy runs once on the residual source |
  | reservation failure on the first `ReserveNext` (k = 0) | `@cleanup` source | empty destination disposed once; source cleaned once |
  | source failure after k items | user destination disposed by its own `@cleanup` | destination cleanup runs once; its items are disposed by it; source cleaned once |
  | source failure after k items | user destination disposed by an explicit `Discharge[C]` policy | the policy runs once on the partial destination; source cleaned once |
  | Panic in `Next` after k items | `@cleanup` source | source and partial destination disposed once each through frame cleanup |
  | Panic in `AddNext`, and Panic in another destination member, after k items | `@cleanup` source, MustDrop items | the item passed to `AddNext` is disposed exactly once, by `AddNext`'s frame cleanup if it was not yet stored, otherwise by the destination's disposition; source and partial destination disposed once each |
  | cancellation of a suspending source after entry | `@cleanup` source | source and partial destination disposed once each |
  | failing argument evaluation before entry | `use`-bound source | the caller's `use` cleans the source; the callee never runs |
  | Panic during argument evaluation before entry | `use`-bound source | the caller's `use` cleans the source during frame cleanup; the callee never runs |
  | MustDrop source with no `@cleanup` and no residual policy | — | rejected at the call, naming the missing disposition |
  | destination type with obligations but no verified disposition | — | rejected, naming the destination |

- Every migrated caller produces the same values and exit codes as before.
- Panic rows are observed through a containment boundary (for example the
  Panicked outcome of a thread scope), with the shared counters read after the
  boundary; the source, each item and the destination each have their own
  counter. The NativeConcurrencyTests source types gain a source close
  counter for this (today `Resources.Close` only releases its state), without
  changing the test's existing assertions.
- The source-free route covers a dependency's `@cleanup` source and a
  dependency's destination type (its own `@cleanup` and a `Discharge[C]`
  policy), with the same counts as from source.
- Numeric-policy session imports recorded before and after (SB15).

## Tests

Corpus `run/iterators/collect-*.buk` (List, user destination, empty source,
failure after items, MustDrop items with a policy) and
`fail/iterators/collect-*.buk` (no FromIterator conformance for the target,
naming the interface application; MustDrop source with neither `@cleanup` nor
a residual policy; destination without a verified disposition); focused
native tests for the failure matrix; the existing IteratorTests and
NativeConcurrencyTests cases, migrated only in their target type, with
identical close counts. A source-free consumer instantiates `Collect` over a
dependency's `@cleanup` source and gets the same counts.

## Std use

Kernel's `Collect` default stops naming List; `CollectIntoList` is deleted.

## Adoption list

None.

## Documents and ledgers to update

`std/collections.md` (`Collect` and `FromIterator`) and `language/iteration.md`
(the ownership contract is stated as accepted design by OWNER-RULINGS-001;
confirm it matches what landed), `std/package-architecture.md`
(migration table row), `status/stdlib-capabilities.json`.

## Flagship use

None required; bsum does not collect today.
