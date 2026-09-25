# STD-COLLECT-001: FromIterator and Collect (SB2)

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B (C if the residual-disposition gate needs a compiler change) |
| Depends on | GENERIC-IFACE-001 (generic interfaces with ordinary methods; cross-lane, see the roadmap table); STD-KERNEL-001 (landed module structure) |
| Unblocks | DECL-CONTAINERS-001 (no Kernel→Memory cycle once List is declared in Std.Memory), MIGRATE-HEAP-001 |
| Decisions | SB2, SK1, IT5, SB15, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Kernel never allocates (SB2). `Iterator.Collect[C](take self, in storage)`
requires `C: FromIterator[Self.Item]`; `FromIterator[T]` is declared in Kernel,
and List implements it in Std.Memory. Kernel's `Collect` stops naming `List`.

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

## Design gate: residual-source disposition under `take self`

SB2's `take self` must satisfy the fallible-Take law
([ownership](../../language/ownership.md), [constitution](../../language/constitution.md)):
every fallible operation that takes an owner has a verified Returned,
Transferred, Discharged or Committed disposition for it on every failure edge.
A `Collect(take self) fails Error` whose body lets the source fail mid-way has no
disposition for the taken source on that edge; the prototype in STD-KERNEL-001
was rejected with `SEM174 fallible Take owner 'self' has no Returned,
Transferred, Discharged, or Committed disposition on this failure edge`.

- **Recommended:** a residual-source policy, `using residual: R` with
  `R: Discharge[Self]`, which [iteration](../../language/iteration.md) already
  anticipates ("discharge policies for both partial target and residual
  source"). `@default_noop` supplies the zero-state witness for every
  obligation-free source, so ordinary sources need nothing at the call site.
  A MustDrop source needs an explicit policy in lexical scope, and it can no
  longer be `use`-bound at the call, because `Collect` takes it: the
  NativeConcurrencyTests case `use source = Resources.Create(…); use values = await source.Collect(in: storage);`
  becomes a plain binding plus a `Discharge[Resources]` policy, and its
  close-count assertions must stay identical.
- Alternative: return the source in the failure data (`Rejected`-style). It
  changes Collect's failure type away from IT5's `Self.Error | AllocError`, so
  it conflicts with SB2 and IT5.
- Alternative: keep `change self` (the source stays with the caller, exhausted
  by the fused contract IT9). It avoids the policy but reverses SB2's owner
  ratified `take self`, so it needs the owner.

The slice records the choice in the decision log with its rationale.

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
- Failure paths: the source fails after some items (partial destination is
  discharged, residual source disposed per the gate); `ReserveNext` fails with
  AllocError (no item is lost or double-discharged); both in corpus or focused
  native tests with observable counts.
- Every migrated caller produces the same values and exit codes as before.
- Numeric-policy session imports recorded before and after (SB15).

## Tests

Corpus `run/iterators/collect-*.buk` (List, user destination, empty source,
failure after items, MustDrop items with a policy) and
`fail/iterators/collect-*.buk` (no FromIterator conformance for the target,
naming the interface application; MustDrop source without a residual policy);
the existing IteratorTests and NativeConcurrencyTests cases, migrated.

## Std use

Kernel's `Collect` default stops naming List; `CollectIntoList` is deleted.

## Adoption list

None.

## Documents and ledgers to update

`std/collections.md` (`Collect` and `FromIterator`), `language/iteration.md`
(the Collect target rule and the residual-source policy), `std/package-architecture.md`
(migration table row), `status/stdlib-capabilities.json`.

## Flagship use

None required; bsum does not collect today.
