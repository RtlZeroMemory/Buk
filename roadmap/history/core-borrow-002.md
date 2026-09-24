# CORE-BORROW-002 — returned and stored backing

This slice implements REC-6BF-01 from [the original acceptance](strategic-reconciliation-6bf09679.md).
The [roadmap](../roadmap.md) owns the remaining outcome order. The selected terminal
profile is `semantic-panic-trap`; its ignored review attestation and receipt own
the settled tree and publication identity.

## Mission and prerequisites

A valid relationship from a returned view to an input does not authorize storing
that input's backing into a different Change parameter. Check the actual stored
value independently, including whole/field stores, branch merges, local aliases,
nested carriers, invoked callbacks and failure after mutation. Pure echo,
independent receiver backing, scalar updates and parent reuse after last use must
remain valid. Invalid programs reject at MIR admission before execution.

The published plain whole-Change repair (`26140de7`) and generic inherent-owner
repair (`6bf09679`) provide the existing boundary and projection prerequisites.
Their unchanged Reader/selected-result tests remain regression evidence, rather
than new outcomes. Strategic publication `c7be4c5d` ratified the expanded goal;
it did not implement this repair.

Semantic owners are [borrowing](../../language/borrowing.md),
[ownership](../../language/ownership.md), [arrays](../../language/arrays.md),
[normal-source ergonomics](../../language/source-ergonomics.md) and the
[closure inference freeze](../principal-closure-authority-inference-freeze.md).
Implementation remains in `Buk.Mir.MirCore.verifyBoundaryLoans`, called by normal
MIR admission and `MirBorrow`; no new relation, public annotation or package route
is introduced. Both [Buk source standards](../../development/buk-code-standards.md)
and [Std standards](../../development/buk-stdlib-code-standards.md) apply to review;
production F# also follows [its standard](../../development/fsharp-code-standards.md).

## Implementation boundary

Reaching-store recovery distinguishes incoming parameter values from unresolved
local values. Selected view-bearing fields retain their incoming origins through
scalar updates and use exact whole/field definitions after strong stores. The
existing compiler-loan carrier checks still handle unresolved origins.

Recovery of statically recovered callback environments follows each matching
Change capture to its exits using the same reaching-store traversal. Each graph
owns its function-local points, predecessors, initializers and callback values.
Synthetic points after terminal expressions include mutations inside a legal
non-panicking return call. Nested callbacks and aliases reuse this traversal;
substitution occurs at the caller's invocation point. Selected paths are filtered
before admitting their origin. Array constants use the callee's initializer map;
foreign nonconstant affine identities widen conservatively.

Lifted capture parameters are distinguished from ordinary function parameters.
Direct/invoke/address, conformance, entry/export and cleanup/cancellation targets
cannot acquire a capture exemption merely because a thunk also names them.
The existing returned relation and access summary do not waive an actual store.

## Finite evidence

| Test | Expected result and independent check |
| --- | --- |
| `returned borrow does not authorize a separate parameter store` | 34 source cases: whole/field/branch/alias/nested/separate sources, ordinary/failing helpers, changed local carriers, invoked/nested callbacks and named indexes. Retaining cases reject with MIR061; pure echo, scalar reads, independent backing, overwritten aliases/fields, uninvoked callbacks and independent selected indexes admit. |
| `returned relation and narrow access summary cannot hide a parameter store` | SemanticGeneric and CodegenReady reject a Saved-field store inserted into valid Echo while its ResultRoot relation and narrow access summary remain. Retarget-only thunk controls admit before the same retaining mutation rejects. |
| `callback return expressions preserve stored parameter origins` | Both phases admit a non-panicking scalar call embedded directly in a callback return, then reject the retaining-store mutation under that expression. |
| `returned and stored backing stay independent through published generic carriers` | Ordinary/fallible helpers execute on Windows before and after deleting both consumer and generic library source. Returned byte is 42; saved independent length is 2; mutable parent reuse and target replacement are observed. Source-deleted whole/field/alias/branch and failure-after-store consumers reject with MIR061 before execution. |
| Existing `Reader destination cannot be retained in mutable field storage` and selected-result tests | Preserve prior whole-store, capture and selected-carrier admission/rejection behavior. |

Root retained the original reproductions and subsequent failed runs under
`.buk/test-results/`. In particular, local aggregate mutation failures were
reproduced in `149d569777504193b33cb26249a113ab`, invoked retention in
`2e3ae74db92b4d68a3d991dff80b7599`, and nested invocation retention in
`c46568e9a65b49698b8284966afc7f07`. Fixture binding/build errors remain failures.
The 34 source cases passed in `af8f1b0c08c84576b29006b90f497605`.
The BorrowCore run `939f972ae9d4422fa6cd6416ef669bc1` passed 160 of 162
checks, including both native consumers; its two new MIR valid controls failed
because their direct target was panic-capable. After giving the test its required
non-panicking/noalloc contract, both controls and hostile rewrites passed in
`1923e364b91049c2b78d6f7f75354ba7`. This records individual executed evidence,
not a passing receipt for a failed run. Three independent read-only reviews and
one selected S3 on the settled candidate gate publication.

## Explicit limits and next outcome

MIR061 remains verification/infrastructure classification, not a new source
diagnostic. Unknown or recursive callback retention remains conservatively
refused; this is not general callback-effect precision. Existing restrictions on
direct borrowed-call aggregate projection before immutable materialization and
compiler-loan stores remain. No dangling memory is executed by negative tests.
Published reconstruction occurs in the same compiler test process, followed by
native Windows execution. Fresh-process artifact trust, Linux execution, retained
crossing, complete closure inference and Runtime remain unqualified here.

Production Std is unchanged. Numeric literal debt and entire-Std modernization
remain open. After this slice's verified publication, CORE-PROCESS-001 owns the
next argv and child-handle lifetime repair; neither process obligation is complete
because this borrow interaction is repaired.
