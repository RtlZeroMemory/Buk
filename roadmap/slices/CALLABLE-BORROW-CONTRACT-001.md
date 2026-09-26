# CALLABLE-BORROW-CONTRACT-001: result-borrow contracts of callable values keep exact authority

| Field | Value |
| --- | --- |
| Lane | C (inside MEMORY-SAFETY-001) |
| Minimum review tier | C (boundary relation contracts, borrow solver, callable identity, projection) |
| Depends on | none across lanes (MEMORY-SAFETY-001 M5; after SEQUENCED-LEND-001 in M3) |
| Unblocks | callable values that return views of mutable arguments or of their environment, and erased interface slots that return shared views (exclusive erased results: ERASED-CHANGE-DISPATCH-001); the resource/lending consumers that build on callable result relations |
| Decisions | OC3 (owner ruling, 2026-09-25, amendment 7), MS-C1, MS-EC1, VS2, VS3, OG1, DG1, P1 |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 11); lands only as part of it.

## Goal

A call through a callable value or an erased interface slot whose result can
carry a borrow is checked against a result contract that keeps the exact
authority (shared or exclusive) and every relevant backing source, including
the callable's environment and nested borrowed paths of the result. When the
contract is incomplete and the caller cannot handle it soundly, the program is
rejected with a user diagnostic. The indirect-call ABI (how arguments are
passed) no longer stands in for the result contract.

## Why now

The owner kept VS2 and VS3 on 25 September 2026 but required precise borrow and
authority wording (OC3, amendment 7):
- VS2 decides the indirect-call ABI: a callable value or erased slot passes
  every Look parameter whose own storage can back a view by reference. That is
  an ABI rule, not a statement about what the result borrows.
- VS3 decides how a caller reads a callable contract that states no ownership
  or borrow fact about its result: the result shares a borrow of the
  environment (unless invoked with `take`) and of every Look or Change argument
  that can be a borrow source. That fallback always produces a `SharedBorrow`.
  A result that is an exclusive view of a Change argument (a `MutableSpan[u8]`
  derived from `change buffer`) is then tracked as a shared loan, so a second
  shared use of `buffer` while the exclusive view is live is not rejected.
  The fallback alone is therefore no evidence that every mutable-result shape
  is sound.

The callable contract already carries normalized relations and an access
summary (the callable identity holds the same boundary facts as a function,
and empty relations are no independence proof), while
[callables](../../language/callables.md#borrowed-callable-results) still says
that those fields are missing. The documentation and the remaining consumers
must match what exists.

## Problem and regressions

Each regression must fail before the fix (build or wrong result) and pass after
it. They are written against the current surface; the exact spelling of an
explicit callable result relation follows `language/callables.md`.

1. **Exclusive result through an incomplete contract.** A callable of type
   `func(change MutableSpan[u8]): MutableSpan[u8]` with no result facts is
   invoked as `let tail = pick(change bytes);`, and then `bytes` is read while
   `tail` is still used. The read must be SEM202; today the fallback's shared
   loan admits it.
2. **Nested borrowed result.** A callable returning `Option[Span[u8]]` or a
   `view struct` with a `Span[u8]` field, with no result facts: the borrow on
   the nested path must be tracked from the environment and the arguments, as
   for a top-level view.
3. **Environment backing.** A closure that captures `values` by Look and
   returns a view of it: the result is backed by the environment and its
   invocation loan, so moving or changing `values` while the result is live is
   SEM202, and returning the result past the closure's environment is rejected.
4. **Consuming-callable escape.** A callable invoked with `take` (a consuming
   invocation) that returns a view into its own environment: rejected, because
   the invocation destroys the environment. A `take` invocation whose result
   borrows only an argument that outlives the call builds.
5. **Erased slot (MS-EC1, decided under the owner's delegation on 26 September
   2026).** An erased Look slot with complete shared result facts keeps its
   exact backing across dispatch. A slot whose exclusive result needs Change
   authority is rejected at declaration or erasure. Erased Change dispatch is
   a later language feature, [ERASED-CHANGE-DISPATCH-001](ERASED-CHANGE-DISPATCH-001.md) in lane G, not part
   of this soundness slice.

## Scope

- **Separate ABI from contract.** The passing owner decides only by-value or
  by-reference passing at dynamic boundaries (VS2). Result-borrow facts come
  only from the callable's normalized relations, never from the passing plan.
- **Exact facts when stated.** A callable contract that states result facts is
  applied exactly: `ExclusiveBorrow` stays exclusive, `BackedBy` keeps every
  source, nested result paths keep their own facts. These facts survive
  aliases, expected types, closure conversion, generic specialization,
  projection, erasure, HIR/MIR verification and source-free import.
- **Incomplete contracts.** For a contract that states no result fact:
  - the caller preserves sufficient exact facts: the fallback sources carry the
    authority of their argument mode, so a Change argument that can be a borrow
    source yields at least an exclusive dependency and a Look argument a shared
    one; the environment is a dependency with the authority of the invocation
    (shared for a Look invocation, exclusive for a Change invocation, none for
    a `take` invocation, whose result cannot borrow the environment it
    destroys); and nested borrow paths of the result are included;
  - where the finite relation algebra has no sound reading (for example an
    exclusive result that could come from either of two Change arguments,
    which needs alternative exclusive sources; borrowing.md forbids reading
    two conjunctive `ExclusiveBorrow` facts as alternatives), the call or the
    coercion that produces the incomplete contract is rejected with a user
    diagnostic that asks for explicit result facts. The slice's design check
    decides, per shape, whether the conservative reading is sound or the shape
    is rejected, and records each rejected shape in the decision log as a
    `proposed` entry under the decision rules (public semantics: owner
    ratification before the rejection becomes permanent).
  The fallback remains the caller's reading of an incomplete contract; it never
  adds facts to the callable's identity.
- **Environments and consuming escapes.** A result borrowed from an
  environment is backed by the surviving environment and its invocation loan.
  A `take` invocation cannot return a view into the environment it destroys.
  Captures never acquire Take, Copy, Clone, Retain or Shared to make a result
  escape.
- **Documentation.** Reconcile `language/callables.md` with the implemented
  callable contract fields (done as accepted design by OWNER-RULINGS-001; this
  slice confirms it against what lands) and state the indirect-call rules
  precisely.
- One owner reads callable contracts for HIR relation inference, MIR relation
  inference and the borrow solver today; it stays the only one. No second
  reading path, no special case for Std callables, no weakened verifier (OG1).

## Out of scope

- Principal inference of complete callable contracts from bodies and expected
  context beyond what the soundness cases need, and the remaining consumer
  matrix of callable result relations (`lang.callable-result-relations`); this
  slice owns the soundness core, and any part it completes is recorded there.
- Relation syntax changes; builtin relation facts in source
  (RELATION-SOURCE-001).
- The ABI of callable values (VS2 is unchanged).

## Acceptance

| Case | Expected |
| --- | --- |
| Regression 1: exclusive result of a Change argument through a contract without result facts, then a read of the source while the result is live | SEM202 (corpus `fail`) |
| Same callable with an explicit exclusive result fact | same SEM202; with the conflicting read removed, exits 42 natively |
| Regression 1's callable with the incomplete contract, `bytes` used only after `tail`'s last use | builds, exits 42 natively (the sound single-source reading is admitted, not over-rejected) |
| A Change-invoked closure that captures a buffer by `change` and returns a `MutableSpan` of it through an incomplete contract; the callable is invoked again, or the capture's place used, while the result is live | SEM202; the valid use exits 42 |
| Look argument, incomplete contract, result read after a later shared read of the source | builds, exits 42 |
| Look argument, incomplete contract, source changed or moved while the result is live | SEM202 |
| Regression 2: nested borrowed result (`Option[Span[u8]]`, view struct field) through an incomplete contract | the nested borrow is tracked: conflicting use is SEM202; valid use exits 42 |
| Regression 3: closure result borrowed from a Look capture; capture's place changed or moved while the result is live | SEM202 |
| Closure result borrowed from the environment returned out of the scope that owns the environment | rejected with a user diagnostic |
| Regression 4: `take` invocation returning a view of its own environment | rejected with a user diagnostic |
| `take` invocation whose result borrows only a Look argument that outlives the call | builds, exits 42 |
| An exclusive result that could come from either of two Change arguments, incomplete contract | rejected at the coercion or call with SEM357, which asks for explicit result relations (MS-C1); a single-source incomplete contract keeps exclusive authority |
| Coercion of a function with complete facts to a callable type with fewer facts, then a call that relies on the dropped facts | rejected, or the caller reads the target type's contract only (never the source function's facts) |
| Erased interface slot with a shared result borrowed through its Look receiver | exact backing facts survive the erased call; native source and source-free runs succeed, and a use after invalidating the backing is SEM202 |
| Erased interface slot whose exclusive result contract needs Change authority | rejected at declaration or erasure with a located SEM193 or SEM201 from source and source-free; no internal compiler error and no admission with shared facts |
| The run rows through a library that exports the callable type and a function taking it, consumed source-free | same results (package tests) |
| The run rows through a generic that receives the callable (bounded and capsule routes) | same results |
| A callable with a non-borrowing result (`usize`) | unchanged |

- No existing corpus, native, package or dogfood test changes behaviour except
  where a row above says so.
- None of these cases produces `internal compiler error` or `infrastructure:`
  text (DG1).

## Tests

Corpus cases in `tests/corpus/{run,fail}/memory-safety/`, file names starting
with `callable-borrow-contract-`; package tests for the source-free, capsule
and cross-package rows; native execution for every run row. Hostile projection:
a `.bki` callable type whose result relation was rewritten from exclusive to
shared, or whose sources were dropped, is rejected by the verifier.

## Std use

None directly.

## Adoption list

None.

## Documents and ledgers to update

`language/callables.md` (confirm the reconciled text), `language/borrowing.md`
if a rule sentence changes, `compiler/projection-interface.md` (callable result
relations in projection), `status/language-capabilities.json`
(`lang.borrow-core`; `lang.callable-result-relations` blockers, which name the
older CORE-CALLABLE-RELATION-001 label for the same owner), with executed
evidence only.

## Flagship use

None directly.
