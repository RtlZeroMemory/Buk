# INFER-CALL-ANCHOR-001: a literal argument adopts the type a sibling argument fixes

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (three independent semantic, architecture and observable-evidence reviews) |
| Depends on | none; preceding CALLABLE-RESULT-BACKING-001 landed as PR61 at `3ea58608` |
| Unblocks | generic span and array algorithms called with a literal seed, floor or default (`Largest(values.AsSpan(), 0)` over `List[i64]`) without a typed `let` |
| Decisions | LA1 (owner ruling, 2026-09-26), CORE-INFERENCE-001 with the delayed integer defaulting amendment ([local inference](../../language/inference.md)), P2, OG1 |
| Profile | stdlib-core |
| Status | partial W4 split: retained call-anchor part implemented; partition confirmation and strict publication pending; inline arrays required next |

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

## W4 partition and implemented scope (6 October 2026)

The whole LA1 goal above remains the intended contract. The two completed review
rounds left inline-array discovery unfinished. The orchestrator applied W4:
this first PR publishes the clear call-anchor part, and
[INFER-ARRAY-DISCOVERY-001](INFER-ARRAY-DISCOVERY-001.md) is the required immediate
remainder before closure linking. This is partial delivery, not completion of
all independently typed expression forms. The remaining-default diagnostic row
is owned by the follow-up for inline list/repeat literals.

The retained production mechanism is the existing ExpressionInference equation
owner, now matching fixed arrays with equal normalized extents and descending
their element types, including nested nominal arguments. BodyBinding reads
existing StorageBinding/PlaceBinding unary contracts and the declared fixed-array
index result shape. Member calls share receiver type evidence with contract
selection and slot zero, avoiding the original A1 repeated-receiver expansion.
The canonical interner, monotone worklist, simultaneous integer default batch,
callback readiness and ordinary source-order value/ownership binder remain.
No new primitive, default retry, raised limit, shim or alternate binder exists.

The newly added FixedArrayExpression discovery branch and its solely dependent
FixedArrayShape/FixedArray hooks were removed as a whole. A2/OBS-04 therefore
cannot remain in production behind a narrower scope label. Structural matching
and inference-variable traversal of already typed arrays remain implemented.
Repeat-array discovery was not added, and neither residual array repair is
implemented in this extraction.

A conflicting candidate still supplies fixed-value argument context only.
Ordinary binding reports exact SEM019 and no successful inference fact is
recorded for that candidate. Literal, callback, explicit-application and expected
result conflicts keep the existing inference rejection.

## Retained acceptance and evidence

| Permanent case | Retained outcome |
| --- | --- |
| `run/inference/call-anchor-reproduction.buk` | exact five-call i64 reproduction exits42; selected Span result, reversed named order, typed fixed array, existing local/bare-T controls |
| `run/inference/call-anchor-structural-results.buk` | literal-first typed Span/array, declared Option[u64], genuine Boxed[Option[T]]/Boxed[[T;3]] equations, u8 255 and unanchored i32 default exit42 |
| `run/inference/call-anchor-discovery-neighbors.buk` | indexed anchors in both orders, twelve-step declared member chains with/without arguments and index effect once exit42 |
| `run/inference/call-anchor-fold.buk` | forward and named callback-before-anchor folds compute i64 sum42; authenticated Std.Kernel Option |
| `run/inference/call-anchor-evaluation-order.buk` | four ordinary argument effects run once in source order, producing1234; exits42 |
| `fail/inference/call-anchor-range.buk` | SEM006 at300,9:41 |
| `fail/inference/call-anchor-indexed-range.buk` | SEM006 at300,10:29 |
| `fail/inference/call-anchor-nested-range.buk` | nested typed-array u8 result gives SEM006 at300,11:30 |
| fixed, two-fixed and indexed conflict cases | typed values remain exact SEM019 conflicts |
| `fail/inference/call-anchor-fixed-array-length.buk` | different fixed extents remain SEM019 |

The source-unavailable test executes42 before and after both packages' sources
are deleted, including a fresh u8 generic fixed-array application through imported
headers. The edited-anchor test proves successful i64 typing and fresh/retained
agreement on located SEM006 after changing the anchor to u8. Existing numeric,
callback, ownership and cumulative work/cancellation controls remain.

The retained base compiler confirms exactly the reproduction's three historical
failures. The original reports, executions, fixture setup failures and all
checkpoint identities remain in ignored `.buk/reviews/infer-call-anchor-001/`.
The original mixed native fixture and literal-specific range/conflict bodies,
reviewer list/repeat/pinned inputs and nested depth20/hoisted/typed controls are
preserved with exact identities and intended oracles in the
[array-discovery assessment](../assessments/infer-array-discovery-001/README.md).
Historical fourteen-case composite results bind to d17b5aa7 and do not establish
the extracted twelve-case corpus or final S3 clearance.

After the extraction, the focused retained-scope run passed131/131 tests,
including all twelve permanent call-anchor corpus cases, with no skipped tests.
The identical A2 depth20 input passes semantic admission at the unchanged work
limit (session measurement exit0); this is not a native execution claim. The
preserved explicitly typed depth20 control executes natively with exit42.
The original inferred list and repeat inputs both still reject SEM019 at1:154,
expected i32/found i64, without defaulted-literal provenance. These are failed
source-acceptance outcomes owned by the remainder. Logs and compiler samples
are retained as `w4-focused`, `w4-depth20`, `w4-typed-depth20`, `w4-list` and
`w4-repeat` under the ignored review evidence directory. No new performance
campaign or third broad review round was run.

## Remaining boundary and findings ownership

Inline list/repeat literal anchors are still required by LA1. For example,
`Pick([big,2,3],40)` and `Pick([big;3],40)` with big:i64 may default the sibling
first and reject SEM019 at big (expected i32/found i64). That is a false rejection,
not the intended rule; the missing defaulted-literal provenance also transfers
to INFER-ARRAY-DISCOVERY-001. This first part does not claim those forms accepted.

The original S1 index examples and A1 member repetition are repaired and retained.
S1's list/repeat discovery, and A2/OBS-04's one repeated-child root cause, map to
the follow-up. OBS-01/02/03's real nested equations, separate i32 consumer and
queue correction stay in the first part. The same three reviewers confirm only
the exact W4 partition and surviving analysis, on the split tree with current
standards; no third broad repair/review loop is authorized. A genuinely clear
partition report and authentic stdlib-core receipt are still needed to publish.

No bsum seed binding exists solely for this defect. Delivery is this partial
call-anchor part -> INFER-ARRAY-DISCOVERY-001 -> CALLABLE-THUNK-LINK-001 ->
REVIEW-TIERS-001 -> reconciled MEMORY-SAFETY-003 and the existing precision queue.
Linkage, mutable-view writes, associated-family inversion, callback-cycle solving,
literal widening and new failure/execution inference remain outside both the
retained part and the bounded array repair.
