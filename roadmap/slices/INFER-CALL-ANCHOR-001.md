# INFER-CALL-ANCHOR-001: a literal argument adopts the type a sibling argument fixes

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B (an implementation gap inside a settled inference contract; the harness floor applies if it is higher) |
| Depends on | INFER-MATCH-TUPLE-JOIN-001; CALLABLE-RESULT-BACKING-001 landed at `3ea58608` |
| Unblocks | generic span and array algorithms called with a literal seed, floor or default (`Largest(values.AsSpan(), 0)` over `List[i64]`) without a typed `let` |
| Decisions | LA1 (owner ruling, 2026-09-26), CORE-INFERENCE-001 with the delayed integer defaulting amendment ([local inference](../../language/inference.md)), P2, OG1 |
| Profile | stdlib-core |
| Status | held at `399688f2796e1f042dbbf43400b5e213800a162f` pending INFER-MATCH-TUPLE-JOIN-001; no PR or S3 receipt |

The preserved candidate's W4 extraction leaves INFER-ARRAY-DISCOVERY-001 as a
required successor before thunk linkage. Its unchanged specification remains in
the held parent branch at the commit above; neither work is completed by the
tuple-join prerequisite. Original discovery and acceptance below retain their
existing scope.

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

Today `c` and `d` report SEM019 "argument 1 to 'Pick' has the wrong type:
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
