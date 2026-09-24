# S11 Copy-item Iterator Collect acceptance

S11 implements product task 2.3 Copy-item Iterator adapters and List Collect,
and admits the [ITER-ERROR-001](../abstraction-composition-plan.md#iter-error-001-deliberate-pipeline-error-selection)
local Error-selection experiment, on base `bae6f173bc65a625cfc512e8668d9f09a6cba847`.
Its `stdlib-core` terminal receipt governs publication. Review remains
`deferred-combined`: the writer applies and attests the Buk, Stdlib and F#
source standards; no independent review clearance is claimed.

## Implemented surface

Iterator default methods `Map`, `Filter`, `MapError` and `Collect` are ordinary
Kernel algorithms over adapter structs. Adapters stay lazy: each `Next` pulls
one upstream item and runs at most one callback. Filter walks a rejected prefix
iteratively, so a long skip does not grow the stack. MapError takes a Look
converter and a Take error payload. Collect is a Change receiver that grows a
`List` through the existing `in: Allocator storage` destination; items must be
Copy (SEM206). There is no free `Collect` and no second Iterator family.

Omitted adapter `Error` is MergeFailure of the operation's From sources
(`Never/E`, `E/Never`, `E/E`; otherwise reject). Explicit `Error = E` stays E
even when every contributor is Never. Eligible contributors are Never, identity
E, or one direct consuming From into E. The enclosing `fails` clause, expected
`MapIterator[..., E]` result, and later adapters do not choose E. Duplicate
`Error =` labels are SEM230. Identity From does not synthesize a From
conformance for T. Collect's omitted/explicit Error follows the same From
witnesses for iterator failure and List AllocError. S11 does not introduce a
public `CollectError` type.

## Executed evidence

| Contract | Evidence |
| --- | --- |
| Map omitted Never; Filter skip; Collect mapped Copy items; empty Collect; List target annotation; successive Map then Filter | `Buk.Tests.IteratorTests` native cases in `tests/Buk.Tests/IteratorTests.fs` |
| Filter 100000-item rejected prefix, keep the final `1` | `Filter Collect skips a long rejected prefix` |
| Collect equals an explicit Next loop | `Collect matches an explicit Next loop` |
| MapError owned non-Copy error through Look; equals catch translation | `MapError converts an owned source error through Look`; `MapError matches an explicit catch translation` |
| Omitted MergeFailure reject; ineligible From; omitted Error ignores expected result; explicit E with infallible contributors; identity From; duplicate labels; Collect non-Copy reject | corresponding IteratorTests semantic cases (SEM083/SEM137/SEM095, SEM022, SEM230, SEM206) |
| Native file read/parse/Collect equals an explicit loop; source-present and same-process source-free | `file read parse Collect matches an explicit loop on both source forms` |
| Existing S03–S10 streaming graphs remain source-valid on both admitted targets | `Buk.Tests.NativeIoTests.S03-S10 streaming sources qualify on both admitted targets` |
| Method-generic default dispatch reconstructs `[Self; associated types; method arguments]` and executes i32, bool, and `Through[Owner]` ItemValue independently | `S04 defaults substitute associated slots and method parameters`; isolated `S04 generic default associated prefix substitutes i32`, `... bool`, and `S04 associated slot default ItemValue through owner` |
| Exact default identity, owner prefix, method arguments, missing witness, fulfillment kind, and result type are rejected at Instantiated admission | `Buk.Tests.MirVerifierTests.generic default dispatch authenticates the exact instantiated recipe` |
| Imported source-free completion uses the same default prefix | `S04 generic default associated prefix survives source deletion` |
| Strict numeric policy over the implemented Std inventory | terminal `stdlib-core` numeric-policy step |

Binding still defers a method-generic default as a bare template so unsubstituted
Map Error/From prerequisites do not reopen SEM095. Shared
`resolveAppliedConformanceTarget` reconstructs the producer prefix
`[Self; interface arguments; associated types; method arguments]` for an exact
`DefaultFulfillment` whose `DefaultImplementation` is the selected target.
Associated-constructor reconstruction is refused when MIR has no selected
constructors; Echo and Iterator do not need them. Residual template, name,
suffix, same-signature, and first-application fallbacks are not used.

The terminal `stdlib-core` S3 owns the configured Windows suite, HIR/MIR/LLVM
verification, native smoke, formatting, truth and strict numeric policy.

## ITER-ERROR-001 decision

Admit Map and Collect together. Local labeled selection is a net improvement
over forwarding MapError/catch for identity, Never, and one-edge From pipelines,
while omitted MergeFailure stays strict. MapError/catch remain for enrichment
and role-specific translation. Do not widen labeled Error to every adapter in
this slice.

## Author Buk-source ergonomics check

Applied to Kernel adapters and the file-pipeline fixture:

- CollectIntoList lets AllocError propagate through From; it does not use a
  forwarding `catch { error => fail error }`.
- MapError's catch is the conversion, not a same-domain forward.
- InvokeMapTransform/InvokeFilterPredicate/InvokeMapErrorConvert remain because
  stored callable fields are not admitted as direct Transform invoke (SEM031).
- Numeric literals in Kernel adapters live in `EmptyListCapacity` and
  `SingleAdditionalListSlot`.
- Collect uses the StorageDestination `in:` role; Filter is iterative; no
  `return` in catch arms; no invented Discharge or second Collect API.
- Fixture `Source { }` empty products were replaced with nonempty fields rather
  than teaching `_` as a local type hole or adding global empty-product parsing.

## Limits

Copy items only. MustDrop/resource item Collect, lending iterators, residual
source disposition after failed Collect, and a dedicated Collect insertion-failure
oracle against a failing allocator are S13 or later. Linux native execution is
not claimed by this Windows worker. Source-free tests delete sources in the same
compiler process; they are not fresh-process distribution. Independent combined
review remains deferred. Hostile HIR/MIR/projection checks remain the existing
verifier suites in the terminal receipt.
