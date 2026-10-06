# INFER-CALL-ANCHOR-001: a literal argument adopts the type a sibling argument fixes

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (three independent semantic, architecture and observable-evidence reviews) |
| Depends on | none; preceding CALLABLE-RESULT-BACKING-001 landed as PR61 at `3ea58608` |
| Unblocks | generic span and array algorithms called with a literal seed, floor or default (`Largest(values.AsSpan(), 0)` over `List[i64]`) without a typed `let` |
| Decisions | LA1 (owner ruling, 2026-09-26), CORE-INFERENCE-001 with the delayed integer defaulting amendment ([local inference](../../language/inference.md)), P2, OG1 |
| Profile | stdlib-core |
| Status | implementation candidate; current delivery slice; blocked at the two-round review cap; publication pending |

## Goal

A bare integer literal passed to a generic call takes the type that another
argument fixes for the same type parameter, whatever form that argument has:
a typed local, a selected call's result, or a structural position such as `T`
inside `Span[T]`, `[T; N]` or a nominal application. Argument order never
matters. This is the rule [local inference](../../language/inference.md)
already states (whole-call evidence; defaults only after available anchors
have propagated); the compiler implements it for some argument forms only.

## Reproduction

```buk
module Main;

func Pick[T](values: Span[T], seed: T): T requires T: Copy { return seed; }
func PickFixed[T](values: [T; 3], seed: T): T requires T: Copy { return seed; }
func Same[T](left: T, right: T): T requires T: Copy { return right; }

export func Main(): i32
{
    let data: [i64; 3] = [1, 2, 3];
    let items = data.AsSpan();
    let big: i64 = 1;
    let a = Same(big, 40);                         // accepted today: T = i64
    let b = Pick(items, 40);                       // accepted today: T = i64
    let c = Pick(data.AsSpan(), 40);               // SEM019 today
    let d = Pick(seed: 40, values: data.AsSpan()); // SEM019 today
    let e = PickFixed(data, 40);                   // SEM019 today
    if a + b + c + d + e == 200 { return 42; }
    return 1;
}
```

On dispatch base `3ea58608`, `c` and `d` report SEM019 "argument 1 to 'Pick' has the wrong type:
expected 'Span[i32]', found 'Span[i64]'", and `e` reports the same with
`[i32; 3]` and `[i64; 3]`. The literal defaulted to i32 before the anchor was
applied, and the diagnostic blames the span, not the literal. Under LA1 every
line solves `T = i64` and the program exits 42.

## Likely owner

The region equations and the default batch in
`src/Buk.Semantics/Binding/ExpressionInference.fs`, and argument-to-parameter
matching in `FunctionApplications.fs`. A typed local anchors; a member call's
result and a native `[T; N]` shape do not reach the equations before the
default batch. Trace which argument forms contribute evidence before the batch
and make every independently typed argument contribute through the one
structural matcher. Do not add a special case per argument form, and do not
retry defaults.

## Acceptance

| Case | Expected |
| --- | --- |
| The reproduction | builds and exits 42 (corpus `run`) |
| `Pick(data.AsSpan(), 40)` and the named, reversed-order form | `T = i64`; accepted |
| `PickFixed(data, 40)` with `data: [i64; 3]` and a `[T; 3]` parameter | `T = i64`; accepted |
| A nominal application from a call result: `Wrap[T](value: Option[T], fallback: T)` called as `Wrap(Find(), 0)` where `Find(): Option[u64]` | `T = u64`; accepted |
| A callback made ready by the anchor: `Fold[T](values: Span[T], seed: T, func step(acc: T, item: T): T)` called as `Fold(data.AsSpan(), 0, \|acc, item\| acc + item)` | `T = i64`; accepted, exits with the i64 sum |
| `Pick(bytes.AsSpan(), 300)` with `bytes: [u8; 4]` | the u8 literal range diagnostic, located at `300` (corpus `fail`) |
| `Pick(data.AsSpan(), seed)` with `seed: i32` | exact type conflict (SEM019): a typed value never retypes |
| Two anchors that disagree (`Same(big, small)` with `big: i64`, `small: i32`) | exact type conflict at the second anchor, unchanged |
| No anchor at all (`Same(1, 2)`) | `T = i32`, unchanged |
| A failing call where the literal did default first (any remaining unsupported form) | the diagnostic names the defaulted literal (for example "T defaulted to i32 from `40`"), not only the anchored argument |

- Run cases execute natively; none produces `internal compiler error` or
  `infrastructure:` text (DG1).
- Add the cases to the corpus under `run/inference/` and `fail/inference/`.

## Documents and ledgers to update

`language/inference.md` already carries the rule. Add the LA1 example there
(a structural anchor, `T` inside `Span[T]` or `[T; N]`, and a selected call's
result anchor a sibling literal in any argument order; `Pick(bytes.AsSpan(), 300)`
is the u8 literal range diagnostic; a typed `i32` seed stays a conflict). A
further unsupported form the implementation finds must be listed as an
explicit exclusion. The inference ledger row's evidence gains
the new corpus cases.

## Flagship use

`dogfood/bsum` may drop typed `let` bindings that exist only to anchor a
literal seed, if it has any.

## Implementation and executed scope (6 October 2026)

The retained dispatch-base compiler confirms exactly the three reproduction
failures above; the named span local and bare-T controls already worked.
ExpressionInference now matches fixed arrays with the same normalized extent
and descends their element type, including arrays inside nominal applications.
BodyBinding's declaration-only discovery reads existing StorageBinding and
PlaceBinding unary-result contracts and the existing fixed-array index shape.
Array literals propagate independently typed element evidence before defaults.
Selected member calls share receiver evidence with contract selection and the
call's receiver slot, so a receiver chain does not repeatedly expand its tree.
Declared function/member results and
nominal applications continue through the same structural equation owner.
No AsSpan spelling branch, new primitive, default retry or alternate binder
was added. The canonical interner and ordinary source-order argument binder
retain semantic identity, authority, cleanup and evaluation ownership.

The equation result retains a conflicting candidate for fixed-value argument
context. Ordinary binding reports SEM019 with the exact expected/found types;
discovery records no successful inference fact for that candidate. Literal,
callback, explicit-application and expected-result conflicts retain their
existing inference rejection. Unknown callback cycles remain unsupported.

Permanent native/diagnostic cases live under `tests/corpus/`:

| Case | Executed outcome |
| --- | --- |
| `run/inference/call-anchor-reproduction.buk` | exact five-call reproduction exits 42 |
| `run/inference/call-anchor-structural-results.buk` | literal-first Span/array signatures, Option[u64] selected results in both orders, nested nominal/array boundary, u8 255 boundary and unanchored i32 default exit 42 |
| `run/inference/call-anchor-discovery-neighbors.buk` | indexed and inline-array anchors in both orders, twelve-step declared member chains with/without ordinary arguments, and index/element effects executing once exit 42 |
| `run/inference/call-anchor-fold.buk` | forward and named callback-before-anchor folds both compute i64 sum 42; uses authenticated Std.Kernel Option for Span iteration |
| `run/inference/call-anchor-evaluation-order.buk` | four argument effects run once in source order, producing 1234, and exits 42 |
| `fail/inference/call-anchor-range.buk` | SEM006 at literal 300, line 9 column 41 |
| `fail/inference/call-anchor-fixed-conflict.buk` | typed i32 seed remains SEM019, at the existing call diagnostic range |
| `fail/inference/call-anchor-two-fixed-conflicts.buk` | conflicting typed values remain an exact SEM019 rejection |
| `fail/inference/call-anchor-fixed-array-length.buk` | different fixed extents remain SEM019 |
| `fail/inference/call-anchor-indexed-range.buk` | indexed u8 anchor reports SEM006 at 300, line 10 column 29 |
| `fail/inference/call-anchor-literal-range.buk` | typed u8 array element reports SEM006 at sibling 300, line 10 column 28 |
| `fail/inference/call-anchor-indexed-conflict.buk` and `call-anchor-literal-conflict.buk` | typed i32 seeds remain exact SEM019 conflicts, line 11 column 17 |
| `fail/inference/call-anchor-nested-range.buk` | nested nominal/fixed-array u8 result reports SEM006 at 300, line 11 column 30 |

`NativeGenericTests.call anchors execute with producer sources unavailable`
executes 42 with sources present and after both packages' sources are deleted,
with a fresh u8 array application through imported generic headers.
`CompilerCliTests.edited structural call anchors agree in fresh and retained sessions`
checks successful i64 typing/codegen and identical located SEM006 after the u8
anchor edit. Existing ExpressionInference and numeric-inference tests cover
Take-before-borrow rejection, cancellation/work bounds, missing callback inputs,
canonical equality classes and the simultaneous independent default conflict.

Focused evidence: `focused-r3.log` has 126 passing tests and one Fold fixture
setup failure (missing authenticated Option); `fold-check.log` passes the
corrected native Fold case. Both are retained in ignored
`.buk/reviews/infer-call-anchor-001/`, with the earlier failed probes preserved.
These are focused Windows results with DOTNET_PROCESSOR_COUNT=1, not a full
suite or new cleanup/platform qualification.

The initial three independent reviews found two missing discovery forms, repeated
receiver discovery, two masked test conditions and a stale delivery number.
Their original reports and the writer's independent confirmations are preserved.
The correction stays at the discovery/shape owners. The nested tests now match
`Boxed[Option[T]]` and `Boxed[[T; 3]]` against selected typed results; the i32
default control completes an unannotated `Same(1, 2)` initializer before a
separate i32 consumer. The permanent receiver-chain case fails with the original
candidate's unchanged 1,000,000-work capacity limit and executes 42 after repair.

`review-focused.log` records 210 passes out of 215, with five new negative-fixture
header setup failures. After header correction, `review-corpus-corrected.log`
records 13 passes out of 14 and one expected-position header mismatch;
`review-indexed-range-corrected.log` passes the corrected last case. Together
the settled focused matrix has 201 non-corpus tests and all 14 corpus scenarios
passing, zero skipped. Earlier failed/setup logs remain evidence, not clearance.
The final three independent reports
and authentic stdlib-core receipt govern publication; this slice is not landed.

The final scoped reviews of candidate `d17b5aa7` (tree
`bb6c62320cee8477d005c57112fb4d51c3e207fa`) close the original indexed/list-array,
member-chain, nested/default-test and queue findings, but leave two exact blockers:

- `Pick([big; 3], 40)` with `big: i64` still rejects SEM019 at `big`, expected
  i32/found i64, while `Pick[i64]([big; 3], 40)` executes 42. Repeat-array syntax
  is a remaining unsupported discovery boundary. LA1 still requires the i64
  solution; the current diagnostic also lacks the required defaulted-literal
  provenance. ExpressionInference and DeclarationCompletion's existing normalized
  extent query own the repair.
- Twenty nested singleton array literals around a typed i64 leaf, passed to
  `Use[T](value: T): i32`, exhaust the unchanged 1,000,000 inference-work limit.
  The equivalent value through typed locals is accepted. The new array-literal
  discovery join repeats already-known children after its initial pass;
  ExpressionInference owns reuse of their immutable evidence.

The writer independently reproduced both final blockers through the harness.
`semantics-r2.md`, `architecture-r2.md` and `observables-r2.md` preserve the final
reports and exact controls; architecture A2 and observables OBS-04 are the same
root cause. Their independent focused runs pass 102, 97 and 29 tests respectively,
including all 14 corpus cases. Passing the enumerated matrix does not clear these
counterexamples. The assignment and W4 two-round cap require a bounded follow-up
or split before further review; no final S3, clear attestation or PR publication
was attempted. The blocked handoff and all raw evidence remain in ignored storage.

No bsum seed binding exists solely for this defect, so no flagship edit was
needed. Linkage/LNK006 remains CALLABLE-THUNK-LINK-001, followed by
REVIEW-TIERS-001 and the reconciled MEMORY-SAFETY-003 remainder. Mutable-view
writes, associated-family inversion, callback-cycle solving, literal widening,
new failure/execution inference and later borrow precision are excluded.
