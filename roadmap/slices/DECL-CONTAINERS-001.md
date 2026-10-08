# DECL-CONTAINERS-001: builtin containers are declared in Std

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (builtin identity, projection identity, binder dispatch) |
| Depends on | DECL-VIEWS-001 (the declaration mechanism and ledger class); DEFAULT-WITNESS-IDENTITY-001 (lane order); STD-COLLECT-001 (SB2: Kernel's `Collect` must stop naming `List` before List is declared in Std.Memory; cross-lane, see the roadmap table) |
| Unblocks | MIGRATE-HEAP-001, MIGRATE-HEAP-002 (the representation swap causes no API churn) |
| Decisions | SB1, SB11, SB13, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`List[T]`, `OwnedArray[T]`, `Box[T]`, `SmallList[T, N]`, `Shared[T]` and
`Weak[T]` get Std.Memory declarations that own their API, marked
`@builtin_representation(...)` (the DECL-VIEWS-001 mechanism; Std.Memory is
the authenticated owner of the container representations, SB1). Their methods
leave the binder's spelling dispatch. The representation stays compiler-owned
until MIGRATE-HEAP-001 and MIGRATE-HEAP-002 replace it with Buk code.

## Why now

This is SB11 phase 1 for containers. Once the declarations and projected
identities are Std's, the later migrations change only bodies and
representation, never the public surface or `.bki` identities.

## Scope

- Std.Memory declarations for the six container families, with every method
  the binder resolves by spelling today; machine-level members stay trusted
  bodyless declarations.
- Delete the binder's spelling dispatch for these types and its tests.
- Projection identities become the Std declarations'.
- List API completeness (found by STDIN-001): `List` has no element write
  (`Set`/`GetMutChecked`), no `Clear`/`Remove`/truncation, and no
  `AsMutableSpan` on a field receiver (only on locals and parameters). The Std
  declaration of `List` states the complete member set; the missing members
  are added or explicitly deferred with an owner.
- Record in `status/compiler-primitives.json` that the declare-first step is
  done for each identity. The reclassification itself belongs to the
  migrating slices (SB13).

## Out of scope

Replacing any representation (MIGRATE-HEAP-001, MIGRATE-HEAP-002); new
container APIs.

## Acceptance

- Name-hijack regressions as in DECL-VIEWS-001, for container receivers.
- Every existing container operation keeps its behavior and native results.
- A source-free consumer uses containers through the Std bundles.
- Numeric-policy session imports are recorded before and after (SB15). If the
  slice would take the session above 85% of the import limit, it stops and
  waits for the capacity rule's prerequisites (CAPSULE-PRIVATE-DISPATCH-001 and
  IMPORT-ONCE-001, landed).

## Tests

Corpus run and fail cases; source-free native cases; projection hostile cases.

## Std use

None beyond the declarations: Std code already calls these methods.

## Adoption list

- Move the six Box/List Eq/Hash/Ord conformances that Std.Kernel declares
  (D17 placement amendment in the decision log) to Std.Memory once Std.Memory
  becomes the nominal head owner of Box and List.

## Documents and ledgers to update

`std/collections.md`, `std/memory-storage.md`, `compiler/projection-interface.md`,
`status/compiler-primitives.json`.

## Flagship use

None.
