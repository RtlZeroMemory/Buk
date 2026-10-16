# DERIVE-002: Debug and Clone derives

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001), plan §4; DERIVE-001 (landed in ERA1: `From`, `Eq`, `Hash`, `Ord`, row `lang.derive`); TEXT-DEBUG-001 (the `Debug` interface and OD7 escaping); [CORE-CLONE-BACKING-001](CORE-CLONE-BACKING-001.md) for the Clone half only (the Debug half does not wait) |
| Unblocks | STD-CORE-001 M5 and every later sprint of the [Std rewrite plan](../stdlib-rewrite-plan.md) (derived Debug and Clone in Std); STD-TEXT-001 M3 (the Debug derive); STD-COLLECTIONS-001 (Debug, Clone) |
| Decisions | D4 (amended by SR17: Debug and Clone join the compiler-known stage); D-2026-10-07-13 (DERIVE-001's design gate, unchanged); RS5 (structural recursion); the prerequisite rule of `language/derivation.md` (Clone backing acceptance), unamended |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (readiness slice of the Std rewrite plan; split from the v3 draft's extension of DERIVE-001, which landed first, coordinator ruling BP-R67) |

## Goal

`@derive(Debug, Clone)` joins the landed `@derive(From, Eq, Hash, Ord)` through
the same compiler-known derive stage (`language/derivation.md`,
`language/source-ergonomics.md` §7). Moving the landed `Hash` derive to the
Hasher protocol of SR13 and adding `@derive(Key)` are STD-CORE-001 M3's.

## Why now

The rewrite's Kernel unions, test fixtures, temporal values and collections
need Debug and Clone without hand-written conformances.

## Scope

- **`Debug`**: field-wise and case-wise presentation through the Kernel `Debug`
  interface with TEXT-DEBUG-001's format and OD7 escaping. Every field or
  payload must conform to `Debug`.
- **`Clone`**, after CORE-CLONE-BACKING-001 has landed (`language/derivation.md`
  makes it a prerequisite of Clone derivation, and no decision amends that):
  field-wise `Clone(self, in storage: Allocator): Self fails AllocError`; a Copy
  field is copied. The derive targets the one `Clone` declaration that exists
  when it lands: `Std.Memory`'s today, the `Std.Kernel` one after STD-CORE-001
  M3 moves the protocol (M3 then re-points the synthesizer). It follows
  [Clone backing](../../language/derivation.md#clone-backing-acceptance) as
  CORE-CLONE-BACKING-001 implements it: a view of external data is copied and
  keeps its backing; an internal view into a cloned contiguous sibling is
  reconstructed where that slice admits it; every other internal reference
  rejects with the field and the missing proof. A partial allocation failure
  releases only the newly created state.
- **Not here: `Hash` over Hasher and `@derive(Key)`.** STD-CORE-001 M3 is
  their sole owner, because M3 deletes `HashState` (coordinator ruling
  BP-R71). This slice builds on M3's Key derive where it needs keys.
- **Landing split.** If CORE-CLONE-BACKING-001's design gate has not converged
  when bundle (f) is ready, bundle (f) lands this slice's Debug half without
  its Clone half (W4, OR5); the Clone half follows with CORE-CLONE-BACKING-001.
- Generated conformances stay ordinary declarations for HIR, MIR and
  projection, as DERIVE-001 established: in `.bki` as hand-written ones would
  be, explainable, with no extra authority.
- Recursive types follow RS5: derives are structural recursion, with the
  depth DERIVE-001 and RECURSIVE-STORAGE-001 evidence (800 levels, K49);
  constant-stack derives stay with RECURSIVE-TRAVERSAL-001.

## Out of scope

The Clone backing rule itself (CORE-CLONE-BACKING-001), `FormatWith`,
serialization derives (Era 2, META-JSON-001), user-defined derives
(META-DERIVE-001), and anything DERIVE-001 delivered.

## Acceptance

1. `Debug` output of nested structs, unions and escaped text matches
   TEXT-DEBUG-001's format exactly.
2. A field or payload without `Debug` is rejected, naming the field path.
3. `Clone` of a struct of owners clones each field into the given storage.
4. A type with an internal reference that CORE-CLONE-BACKING-001 does not
   reconstruct is rejected naming the field and the missing proof, including
   an empty or zero-sized internal view, a relocation-sensitive inline
   self-reference, an unproven pool reference and a dependency cycle
   (`language/derivation.md`).
5. An allocation failure midway leaves the original intact and leaks nothing
   (FailingAllocator once STD-MEMORY-001 M1 exists, a corpus fixture before).
6. Recursive types (`Box[Tree]`, mutually recursive pairs) derive Debug and
   Clone; requirement synthesis terminates.
7. Source-free: a derived Debug or Clone conformance in a library is usable by
   a consumer with source deleted. Explain output lists the conformances.
8. A generic type derives Debug and Clone with the conditional requirements
    `T: Debug` and `T: Clone`; an instantiation whose argument lacks them is
    rejected at the use, naming the requirement.

## Tests

Corpus run cases (Debug tables, Clone of nested owners, recursive types), fail cases (non-Debug field, internal reference, vacuous
derive per D-2026-10-07-13), FI rows for Clone, SF cases.

## Std use

STD-CORE-001 M5 derives Debug for Kernel unions and fixtures; STD-TEXT-001 M3
relies on the Debug derive; STD-COLLECTIONS-001 derives Debug and Clone; keys come from STD-CORE-001 M3's
`@derive(Key)`.

## Adoption list

Hand-written Debug and Clone conformances written before this slice are listed
here by the slices that write them.

## Documents and ledgers to update

`language/derivation.md` (the admitted derives), `language/source-ergonomics.md`
§7, `status/language-capabilities.json` (row `lang.derive`, with evidence
tests when this slice lands).

## Flagship use

bsum's report and error types derive Debug.
