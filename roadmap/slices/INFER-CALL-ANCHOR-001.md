# INFER-CALL-ANCHOR-001: a literal argument adopts the type a sibling argument fixes

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (three independent semantic, architecture and observable-evidence reviews) |
| Depends on | INFER-MATCH-TUPLE-JOIN-001 landed as PR62 at `50b43756`; preceding CALLABLE-RESULT-BACKING-001 landed as PR61 at `3ea58608` |
| Unblocks | generic span and array algorithms called with a literal seed, floor or default (`Largest(values.AsSpan(), 0)` over `List[i64]`) without a typed `let` |
| Decisions | LA1 (owner ruling, 2026-09-26), CORE-INFERENCE-001 with the delayed integer defaulting amendment ([local inference](../../language/inference.md)), P2, OG1 |
| Profile | stdlib-core |
| Status | landed as PR63 at `0cbfa430` on 7 October 2026, including the directly owner-authorized inline-array contract; dated expanded-candidate evidence below retains its original scope |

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

## Historical W4 partition (6 October 2026)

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
queue correction stay in the first part. On 6 October, the same three reviewers
confirmed only the exact W4 partition and surviving analysis on the split tree
with current standards. The subsequent S3 attempt exposed the nested tuple/match
dependency below; those partition reports alone grant no publication clearance.

No bsum seed binding exists solely for this defect. Delivery is this partial
call-anchor part -> INFER-ARRAY-DISCOVERY-001 -> CALLABLE-THUNK-LINK-001 ->
REVIEW-TIERS-001 -> reconciled MEMORY-SAFETY-003 and the existing precision queue.
Linkage, mutable-view writes, associated-family inversion, callback-cycle solving,
literal widening and new failure/execution inference remain outside both the
retained part and the bounded array repair.

## Landed prerequisite integration (7 October 2026)

The pre-integration checkpoint `399688f2796e1f042dbbf43400b5e213800a162f`
is preserved at `codex/infer-call-anchor-001-pre-pr62`, with every original
report and failed S3 artifact retained. The attempted S3 on that checkpoint
failed all eight unchanged NativeIoReadExactTests with nested tuple/match
SEM019 conflicts between i32 defaults and independently fixed usize results;
it produced no authentic receipt. This was recorded as S3-MATCH-TUPLE-001,
not relabeled as an accepted negative or repaired by an IO special case.

[INFER-MATCH-TUPLE-JOIN-001](INFER-MATCH-TUPLE-JOIN-001.md) then landed as
PR62 at `50b4375647f18ff64430af253fa19b8e911b78fa`, retaining partial component
facts before defaults and one shared Copy-view adapter at the existing owners.
Decision D-2026-10-07-03 authorizes the bounded rebase and one targeted integration
recheck by the same three reviewers. It supersedes the dependency hold without
resetting any review counter or authorizing a broad restart.

The rebase retains PR62's structural tuple evidence, producer classification and
shared adapter, alongside this slice's selected-result discovery and existing
typed-array equations. It introduces no inline list/repeat discovery or repeated
child-reuse repair. Combined focused checks, exact-tree targeted reports and one
authentic final stdlib-core receipt are still required. Their new evidence belongs
under `.buk/reviews/infer-call-anchor-001/pr62-integration/`; all older evidence
keeps its original identity. This paragraph records the partial integration
checkpoint; the direct owner scope change below supersedes its publication boundary.

The partial combined focused check passed238/238 with zero skips (`focused.log`, actual
TRX `6a0a3b6615d54e2181f671651653d41b`): all twelve retained call-anchor cases,
all nine new PR62 tuple/match cases and existing match corpus controls, eight
unchanged ReadExact and eight unchanged ReadUpTo native tests, 53 closure-context
controls, original inference/fact/default controls, source-free and edited-anchor
parity, six cumulative inference work/cancellation controls, and selected native
branch/MustDrop and memoized capacity neighbors. No integration source repair or
new regression was necessary. This clears the original eight failures in the
combined focused execution; reviewers and terminal S3 must still clear the final
candidate before publication.

## Owner-authorized inline arrays (7 October 2026)

After the partial integration's focused238/238 run, exact-tree clear reviews and
Full build, but before grants or terminal S3, the owner explicitly instructed:
"Do the inline array discovery here (i grant permission) and notice this in PR
description." This supersedes the W4 separate-delivery boundary. The
[array spec](INFER-ARRAY-DISCOVERY-001.md) remains the acceptance/history owner
and is absorbed into this same worktree and PR. Checkpoint
`dd1b4feaa72a8d82b0c94a0702ef71def100c5c9` is preserved at
`codex/infer-call-anchor-001-pre-inline`; its reports remain partial-scope
evidence and are never relabelled as expanded-candidate clearance.

ExpressionInference now discovers list and repeat array shapes through the
existing structural equation owner. Region-local slots retain independently
concrete child facts under the exact immutable type/runtime-shadow/constant scope and
inference domain. Successful contextual array summaries additionally require
the same expected type and integer-default eligibility. Only unresolved children
are revisited; unsuccessful/contextual child facts do not become independent
anchors. The catalog interns only closed array types. A fixed element may anchor
bind-only siblings; ordinary binding still validates every child and exact extent.

Repeat extents share DeclarationCompletion's isolated typed-constant initializer
and ConstantBinding/Meta normalization, under the current cumulative body
constant budget. Earlier lexical constants in fresh callbacks retain normalized
scalar facts, including an inner constant with a different value from its outer
namesake. Runtime parameter, pattern and local names mask outer constants
even when their types match. PatternBinding owns the shared source-name fold;
ClosureBinding threads immutable scope facts without allocating runtime locals.
Discovery evaluates no runtime operand and discharges no ownership or cleanup.
Actual integer-default source spans accompany inference facts and SEM083/SEM019
conflicts; a typed i32 value supplies no invented default origin.

The eleven preserved assessment bodies are promoted to permanent run/fail corpus
with their intended native42 and located SEM006/SEM019 outcomes. The original
assessment files and evidence.json retain their historical bytes and identities.
Additional controls cover bind-only siblings, u8 boundaries, empty lists, zero
repeats and source-order effects, equal-typed constant shadows, exact construction
failures, actual default provenance, source-free list/repeat application, edited
anchors and cumulative list/repeat work/cancellation at depth20. No work limit,
constant evaluator, primitive or value binder is added.

Expanded-candidate evidence belongs under
`.buk/reviews/infer-call-anchor-001/inline-array/`. The same three reviewers must
clear the final committed tree, followed by a real Full build, grants and one
authentic stdlib-core receipt. The PR description must record the direct owner
authorization and absorbed array scope. Delivery then continues with
CALLABLE-THUNK-LINK-001, REVIEW-TIERS-001 and the existing reconciled memory-safety
remainder; no separate inline-array worker is required. Linkage, associated-family
inversion, mutable-view writes, literal widening and new failure/execution
inference remain outside this change.
