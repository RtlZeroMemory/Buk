# PLACE-LOAN-001: lending a whole place as a view

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow relations, a new loan-minting core, projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; DECL-VIEWS-001 (`View` and `MutView` are Kernel declarations with a declaration-keyed member table); RELATION-SOURCE-001 (relation facts written in source); E1's borrow facts (MEMORY-SAFETY-003). Borrow outcomes: write-token retention at calls and the scratch-escape rule (BORROW-CORE-001, its C33 work). It takes from BORROW-QUALIFY-001's assessment whether place lending is qualified; if it is not, this slice builds it under its own Tier-C gate (plan §4). |
| Unblocks | STD-TEXT-001 M1 (the Utf8Writer step: `writer.AsText()` holds the exclusive loan of its byte writer); STD-DATA-001 M2 (a JSON writer value that holds its text sink) |
| Decisions | the plan §4 row of the [Std rewrite plan](../stdlib-rewrite-plan.md); SR5 and SR17 (Utf8Writer in Std.IO); `language/borrowing.md` (only compiler or trusted-Std place operations mint views); this slice's design gate, a `proposed` entry that adds Kernel vocabulary; its recommended default is approved by the owner, 2026-10-15 (plan §4) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3) |
| Status | proposed (readiness slice of the Std rewrite plan) |

## Goal

Std code can lend a whole place, of any type, as a view with the right loan:

```buk
@move_only export opaque Utf8Writer[W]: MutView[W] requires W: Writer + MustDrop { }   // nothing is buffered

// a Writer default member (Std.IO)
func AsText(change self): Utf8Writer[Self] [borrows(result, self)]
{
    return Utf8Writer[Self].Over(MutView[Self].Of(change self));   // a private constructor
}
```

The view carries an exclusive loan of the place for as long as the result
lives, exactly as a span narrowing does today.

## Why now

- `language/borrowing.md`: only compiler or trusted-Std place operations
  construct views. Std code today mints them from raw pointers
  (`MutView.FromRaw`, unsafe) or through the span and container loan cores.
  A generic `change` parameter offers neither, so a value that holds "the
  writer I was created from" cannot be written without unsafe code and a
  hand-asserted relation.
- An escaping Change capture is not implemented (`language/callables.md`), so
  a closure cannot stand in either.
- STD-TEXT-001 M1's `Utf8Writer` and STD-DATA-001's JSON writer value both
  need it. Without this slice, STD-TEXT-001 lands M1 without Utf8Writer
  (its fallback boundary), and STD-PLATFORM-002 cannot start, because its
  byte writers print through `AsText()`.

## Design gate

| # | Choice | Options | Recommended default |
| --- | --- | --- | --- |
| G1 | Spelling | (a) Kernel trusted members `MutView.Of(change place: T): MutView[T]` and `View.Of(place: T): View[T]`; (b) a language operator for lending a place | (a). It reuses the declaration-keyed member table and the relation algebra, adds no syntax, and reads as an ordinary call. |
| G2 | What may be lent | (a) any place a `change` or Look binding names (a local, a parameter, a field path); (b) parameters only | (a). Field paths keep their field-sensitive loans, as narrowing does. |

## Scope

1. **Members.** Kernel declares, bodyless and trusted through DECL-VIEWS-001's
   member table:
   - on `MutView[T]`: `Of(change place: T): MutView[T] [noalloc, borrows(result, place)]`;
   - on `View[T]`: `Of(place: T): View[T] [noalloc, borrows(result, place)]`.

   They are static members of the generic views, so no method-level parameter
   shadows the type's `T`.
2. **Loans.** The result carries an exclusive (MutView) or shared (View) loan
   of exactly the argument place, with field sensitivity. It is the same loan
   a span narrowing mints today (`MirModel`'s loan table and `Relations.fs`
   owners); no new relation atom is added.
3. **Boundaries.** A function that returns a lent view states
   `borrows(result, param)`, which RELATION-SOURCE-001 makes expressible; the
   relation projects and is verified source-free like every other relation.
4. **Verification.** HIR and MIR verifiers reject a forged lend: a view minted
   without the loan, or a loan wider than the argument place.

## Out of scope

- Escaping Change captures in closures.
- Lending through erased dispatch.
- Any change to raw `FromRaw` construction.

## Acceptance

1. `Utf8Writer` as in the Goal compiles in a test package; writes through it
   reach the original writer, and the writer cannot be used while the
   Utf8Writer lives (COR fail: overlapping use).
2. Lending a field path leaves sibling fields usable (field-sensitive loan).
3. A function returning a lent view without `borrows(result, …)` is rejected;
   with it, a caller's later conflicting use is rejected.
4. Source-free: a consumer of a package that exports `AsText`-style members
   gets the same loans and diagnostics from the `.bki` alone; a hostile bundle
   that drops the relation is rejected.
5. No allocation and no code beyond taking an address (STR).
6. While a `View.Of(place)` shared loan is live, a write to the place or a
   `MutView.Of(change place)` of it is SEM202; two shared loans coexist.
7. `MutView.Of(change place)` of a `let` place is rejected (it is not a
   `change`-able place), and lending a temporary (a call result or literal)
   through either member is rejected with the place diagnostic.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR run, COR fail | acceptance 1–3 | both |
| T2 | SF | acceptance 4 | both |
| T3 | STR | acceptance 5 | both |
| T4 | UNIT | forged lends rejected by HIR and MIR verification | both |
| T5 | COR fail | acceptance 6 and 7: the shared-loan conflict, the `let` place and the temporary | both |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

STD-TEXT-001 M1 (`Utf8Writer`, `Writer.AsText()`); STD-DATA-001 M2 (the JSON
writer value).

## Adoption list

None. No Std stand-in exists; STD-TEXT-001's fallback boundary records the
missing step if this slice is late.

## Documents and ledgers to update

`language/borrowing.md` (lending a whole place), `std/foundation-api.md`
(`View.Of`, `MutView.Of`), `compiler/borrow-solver.md`,
`compiler/projection-interface.md`, `status/language-capabilities.json`
(evidence; no state change), and `status/compiler-primitives.json`: the two
new trusted loan-minting members, as rows of DECL-VIEWS-001's member table and
the primitive inventory, each with its irreducible reason and the hostile
evidence of T4.

## Flagship use

None directly; bsum prints to files through `AsText()` from STD-PLATFORM-002
on.
