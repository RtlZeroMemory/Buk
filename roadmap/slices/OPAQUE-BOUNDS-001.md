# OPAQUE-BOUNDS-001: type-level bounds on opaque declarations

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (declaration syntax and generic semantics; projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; nothing else |
| Unblocks | STD-CORE-001 M3 (`RangeIter[T] requires T: Step`); RAWCELL-001 (`MutCell[T] requires T: Copy`); OWNER-FACTS-001 (the type-level permission of every Std owner); every payload-generic Std owner of the [Std rewrite plan](../stdlib-rewrite-plan.md): containers in STD-MEMORY-001, locks and thread handles in STD-SYSTEM-001, collections in STD-COLLECTIONS-001, buffered readers and writers in STD-PLATFORM-002 |
| Decisions | BF-G3 (the `requires T: MustDrop` permission, ratified); GC5 (an owner's `requires` rows merge into its members); SR29 as the plan amends it |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | proposed (readiness slice of the Std rewrite plan) |

## Goal

An `opaque` declaration admits a `requires` clause, exactly as struct, view
struct, union and enum declarations already do, and GC5 merges it into every
member and every generic conformance of the type:

```buk
export opaque List[T] requires T: MustDrop
{
    export func Count(self): usize;          // admits List[File].Count()
    export func Add(change self, take value: T) fails Rejected[T, AllocError];
}
```

## Why now

- BF-G3, as ratified, makes an unbounded type parameter admit only arguments
  without cleanup obligations, checked from the signature at every call,
  read-only members included (`generics-interfaces.md`;
  `FunctionApplications.unpermittedObligationProblem`). A probe confirms it:
  `Holder[Token].Peek()` with a `@must_drop` Token is SEM095 when `Peek`'s `T`
  lacks the permission.
- Every payload-generic Std type written in Buk (views, Option and Result,
  containers, locks, collections) must therefore give every member the
  permission, or `List[File].Count()` and `Mutex[File].WithLock` are rejected.
- `language/grammar.md` gives struct, view struct, union and enum declarations
  a `requires_clause`, but not `opaque_decl`. Every Std owner is opaque, so the
  permission would have to be repeated on hundreds of members, and a missed
  one is a silent API hole. Three draft tables already write `requires` on an
  `opaque` (RangeIter, MutCell, Utf8Writer).

## Scope

1. **Grammar.** `opaque_decl` gains the optional `requires_clause` after its
   representation type, in `enum_decl`'s position
   (`opaque Utf8Writer[W]: MutView[W] requires W: Writer + MustDrop`;
   `language/grammar.md`).
2. **Semantics.** The type-level rows bind like a struct's: GC5 merges them
   into every member and every generic conformance whose head is the type,
   so the permission and ordinary bounds hold everywhere the type appears.
3. **Projection.** The rows project with the type contract and are verified
   source-free, as struct rows are.

## Out of scope

Any change to BF-G3's meaning, and new bound kinds.

## Acceptance

1. `opaque Box[T] requires T: MustDrop { func Get(self): View[T]; }` admits
   `Box[File].Get()`; without the clause it is SEM095 (regression).
2. A generic conformance of an opaque with type-level rows inherits them.
3. A source-free consumer sees the same rows and diagnostics from the `.bki`;
   a hostile bundle that drops them is rejected.

## Tests

COR run and fail cases for acceptance 1–2; SF and hostile projection cases for
acceptance 3.

## Std use

Every payload-generic Std type declares `requires T: MustDrop` at type level
(SR29 as amended), so every member and conformance admits obligation-carrying
payloads; members that dispose of a payload do so through the captured policy
or by handing it back.

## Adoption list

None.

## Documents and ledgers to update

`language/grammar.md`, `language/generics-interfaces.md`,
`compiler/projection-interface.md`, `status/language-capabilities.json`
(evidence; no state change).

## Flagship use

None directly.
