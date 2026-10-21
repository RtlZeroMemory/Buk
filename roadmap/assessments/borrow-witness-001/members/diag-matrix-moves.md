# DIAG full borrow-matrix moves (BP-R157)

Candidate `.buk/diag/snap-cand4` (DIAG head with item 3 fixes, `BUK_VERIFY=shadow-assert`) against the base snapshot
`F:/Buk-worktrees/borrow-precision-places-001/.buk/places/snap-base` (ffe430cce compiler). Generated from both
`snapshot.json` files; `borrow-matrix.ps1 compare`: 3182 cases, 468 differences.

No verdict, outcome, stage, class or known-failure moves: every difference is in the `diagnostics` field only.
No diagnostic ID disappears from any case.

| Cause | Cases |
| --- | --- |
| text/related (items 10, 16, 23 notes) | 331 |
| item 23: one SEM202 per borrow | 71 |
| positions (IO-4/PS-1 block-statement locations, item 23 report point) | 64 |
| item 1: semantic diagnostics after syntax errors | 2 |

| Case | Class | Cause | Diagnostics before | after |
| --- | --- | --- | --- | --- |
| `tests/borrow-matrix/aggregate-edges/fresh-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/aliases/holder-write-live-closure.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/aliases/two-live-closures.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/b1/a04-option-payload.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/a08b-closure-capture-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/a12b-match-arm-write.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/a19-catch-handler-write.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/a20-is-binding-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/a23-interface-view.buk` | unsupported | item 1: semantic diagnostics after syntax errors | 6 | 7 |
| `tests/borrow-matrix/audit/b2/s05-split-then-change-call.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/s07-split-in-loop.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/s08-split-half-in-struct.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/t01-take-inline-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/t02-take-statement-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/t04-take-generic-identity.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b2/t05-take-into-struct.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b3/s03b-mutablespan-iter-next-source-write.buk` | unsupported | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b3/s04b-getmutchecked-source-write.buk` | unsupported | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b4/p06-value-is-binding-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b4/p07-match-guard-binding-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b4/p08-match-arm-binding-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b4/s03c-mutablespan-iter-next-source-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b4/s04c-getmutchecked-source-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/ct02-attempt-result-view-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/ct03-failure-payload-borrows-arg.buk` | unsupported | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/ct04-failure-payload-borrows-arg-expr.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e01-return-local-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e02-return-local-view-in-option.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e03-return-local-view-via-take-identity.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e04-return-local-view-via-generic-take.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e05-fail-local-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e06-return-local-view-closure-result.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e07-return-local-view-via-struct-take.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/e08-store-local-view-in-change-param.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/lp03-view-carried-in-struct-across-backedge.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b5/lp04-view-carried-in-option-across-backedge.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b6/ai01-affine-index-reassigned.buk` | ok | item 23: one SEM202 per borrow | 8 | 1 |
| `tests/borrow-matrix/audit/b6/ai02-single-store-var-changed-by-call.buk` | ok | item 23: one SEM202 per borrow | 8 | 1 |
| `tests/borrow-matrix/audit/b6/dg02-mutview-array-in-look-container-asmutablespan.buk` | unsupported | item 1: semantic diagnostics after syntax errors | 2 | 3 |
| `tests/borrow-matrix/audit/b6/dk01-nested-loop-declaration-kill.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b6/gr02-generic-callable-result-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b6/sp02-var-alias-of-split-half.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b6/sp03-var-alias-of-callable-call-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b7/cb01-copy-bound-mutablespan-duplicate.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b7/cb02-copy-bound-mutview-pair.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b7/cb03-copy-bound-struct-of-token.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b7/gr05-generic-callable-result-sourcefree-shape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b7/ms01b-two-overlapping-exclusive-slices.buk` | ok | item 23: one SEM202 per borrow | 13 | 1 |
| `tests/borrow-matrix/audit/b7/ms02b-exclusive-slice-then-source-read.buk` | ok | item 23: one SEM202 per borrow | 5 | 1 |
| `tests/borrow-matrix/audit/b7/ms03-exclusive-slice-then-array-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/b8/ai04-affine-loop-index.buk` | ok | item 23: one SEM202 per borrow | 8 | 1 |
| `tests/borrow-matrix/audit/b8/ai05-affine-closure-changed-index.buk` | ok | item 23: one SEM202 per borrow | 8 | 1 |
| `tests/borrow-matrix/audit/b8/ms04-exclusive-slice-and-split.buk` | ok | item 23: one SEM202 per borrow | 25 | 2 |
| `tests/borrow-matrix/audit/b8/ms05-exclusive-slice-in-helper.buk` | ok | item 23: one SEM202 per borrow | 13 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-alias-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-closure-assign-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-assign-if-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-assign-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-bump-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-change-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-method-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-take-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-direct-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-field-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-generic-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-idfn-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-loopcarry-change-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-loopcarry-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-closure-varbranch-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-fnexcl-closure-method-while-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-fnexcl-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-fnexcl-idfn-change-match-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-fnview-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-fnview-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-fnview-option-write-while-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-iface-closure-bump-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-iface-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-iface-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-method-closure-method-closure-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-method-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-method-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-methodx-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-bump-closure-after.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-change-catch-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-change-closure-after.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-change-match-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-method-closure-after.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-read-closure-after.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-take-catch-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-take-match-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-direct-write-closure-after.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/mall/m-mspan-generic-write-closure-after.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/audit/mall/m-slice-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-slice-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-closure-take-catch-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-direct-change-catch-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-direct-change-match-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-direct-take-catch-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-direct-take-match-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-option-change-closure-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-span-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-alias-read-while-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-alias-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-direct-assign-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-direct-change-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-direct-method-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-direct-read-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-direct-take-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-direct-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-generic-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-idfn-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-split-option-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/mall/m-take-closure-write-plain-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/p0/known-split-source-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/audit/sf1/split-helper` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-element-access/backing-drop-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-element-access/backing-write-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-element-access/two-sources-left-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-element-access/two-sources-right-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-take/assign-field-valid.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-take/assign-field-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-take/shared-retain-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/box-take/span-payload-return-local.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/cleanup/n33-var-holder-is-overwrite-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/closure-copy-holder-write-then-call.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/closure-holder-write-then-call.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/early-return-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/holder-read-while-pending.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/loop-body-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/nested-scope-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/read-after-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/defer-alias/write-after-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/artifacts/escape` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/artifacts/missing-bound` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/artifacts/producer-rejection` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/child-reservation-after-start.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/direct-local-field-store.buk` | unsupported | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/h02-second.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/h03-second.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/evidence/h22-second.buk` | ok | item 23: one SEM202 per borrow | 8 | 1 |
| `tests/borrow-matrix/evidence/rr38-split-source-reborrow.buk` | ok | item 23: one SEM202 per borrow | 3 | 2 |
| `tests/borrow-matrix/g10/g10-rr05a-shared-create-list-retained-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10/g10-rr05b-shared-create-then-reclaim-source.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10/g10-rr05c-shared-create-method-retained-holder.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10/g10-rr11b-scratch-list-retained-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10/g10-scratch-helper-owner-escape-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10/g10-stable-owner-union-payload-take.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 3 | 3 |
| `tests/borrow-matrix/g10b/g10b-add-outer-loop.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-box-holder-closure-list-realloc.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-box-in-box-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-helper-wrap-store-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-nested-scratch-add-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-ownedarray-set-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-param-allocator-store-change-param.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-sf-wrap-store-outer` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-shared-closure-inline-span-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-shared-holder-closure-view-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-smalllist-add-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/g10b-stringmap-scratch-key-outer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-closure-outer-holder.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-allocator-unstored.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-buffer-unstored.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-direct-scratch.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-generic.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-look-claim.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-look-unstored.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-referent-unstored.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-scratch-allocator.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b/scratch-claim-container-token-two-token-swap.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-helper-store-outer-local-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-overwritten-after-block-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-temp-aggregate-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-temp-case-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-temp-change-param-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-temp-direct-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-temp-let-result-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2/g10b2-temp-tuple-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2b/g10b2b-fill-span-scratch-outer-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2b/g10b2b-param-allocator-forwarded-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2b/g10b2b-param-allocator-read-after-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10b2b/g10b2b-readline-scratch-outer-reader-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10r/g10r-from-take-ownedarray-of-span.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10r/g10r-iface-take-list-of-span.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10r/g10r-iface-take-ownedarray-of-span.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10r/g10r-sf-from-take-span` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10r2/default-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g10r2/nested-view-transfer.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g11/rr06-kept-look-field-place-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr06-kept-look-last-alias-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr06-kept-look-match-argument-write.buk` | ok | item 23: one SEM202 per borrow | 5 | 1 |
| `tests/borrow-matrix/g11/rr06-kept-look-method-receiver-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr06-kept-look-nested-call-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr06a-kept-look-argument-closure-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr06b-kept-look-argument-token-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-change-argument-closure-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-change-argument-last-alias-write-after-sequenced.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-change-argument-last-alias-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-change-argument-match-argument-write.buk` | ok | item 23: one SEM202 per borrow | 5 | 1 |
| `tests/borrow-matrix/g11/rr07-change-argument-method-receiver-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-erased-pack-closure-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-lent-look-closure-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07-lent-look-last-alias-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07a-change-argument-alias-write-before-entry.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/rr07b-lent-look-alias-write-before-entry.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/view-in-struct-later-alias-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/view-in-tuple-later-alias-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/view-later-alias-read.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11/view-later-alias-write.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11b/array-slice-match-change.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g11b/closure-later-change.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11b/closure-stored-slice-change.buk` | ok | item 23: one SEM202 per borrow | 3 | 1 |
| `tests/borrow-matrix/g11b/escape-simple.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g11b/escape-stored.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g11b/match-later-change.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g11b/source-free-match-change` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g11b/stored-slice-match-change.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g11b/struct-slice-match-change.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g11b/union-slice-match-change.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g11c/carrier-final-copy-view.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11c/excl-let-later-read.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g11c/excl-two-subslice-change.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g11c/list-excl-nested-write-change.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g11c/list-excl-read-change.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g11c/list-excl-write-change.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g12/relayed-closure-write-while-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g1a/fx06-scope-child-body-view-body-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g1a/fx07-scope-two-children-same-root.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1a/r2b-a-f1-look-capture-carrier-reassigned.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1a/rr12-look-closure-taken-into-child.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1a/rr12-write-after-scope-valid.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1a/wc14-runtime-scope-change-capture-view-live.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/fx01-body-local-look-capture.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/fx02-body-local-change-capture.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/helper-forward-span-of-helper-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/helper-forward-span-of-parent-array.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/helper-span-write-before-join.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/loop-body-local-look-capture.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/named-work-body-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/nested-inner-body-local-on-outer-scope.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rr09a-helper-local-look-capture.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rr09a-n-helper-parent-backed.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rr09b-helper-change-param-body-write.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rr09b-read-after-helper-before-join.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rr25-helper-local-look-capture-no-fails.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-copy-capture-child-look-c.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-copy-capture-child-look.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-inner-block-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-local-field.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-take-array-child-look-b.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-take-array-child-look.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-body-take-span-child-look.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-branch-body-applied-on-outer.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-carrier-reassigned-body-capture.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-closure-apply-on-outer-only.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-helper-take-span-param.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-lost-apply-closure-run-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-lost-nested-direct-run-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-nested-direct-inner-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/rv-reassigned-body-applied-on-outer.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/scope-closure-outside-scope.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/take-span-of-body-local.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1b/wc-helper-span-param-slot-look.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g1c/ie31-change-callable-field-capture-read.buk` | ok | item 23: one SEM202 per borrow | 5 | 1 |
| `tests/borrow-matrix/g1c/ie40-scope-fail-span-escape.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/ba11-map-closure-captures-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/ba11-take-callable-forwarded.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/ba11-take-callable-into-struct.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/cb-b02-exclusive-closure-change-capture.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/r3-double-store-local-view-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/r3-double-store-take-storage-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/r3-narrow-local-view-in-place-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/r3-nested-exclusive-subslice-keeps-loan.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/r3-split-halves-tuple-keeps-loan.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/r3-subview-of-span-of-spans-keeps-loan.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-copy-after-change-pass.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-q22-getter-after-change-pass.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-q23-getter-after-change-pass-change-param.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-q24-direct-after-change-pass.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-q26-getter-after-closure-capture.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-result-field-after-change-pass.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-s02-getter-after-change-pass-into-aggregate.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2a/wc15-s03-getter-after-change-pass-via-let.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/concrete-application-conformance-independent.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/default-body-forwards-independent-slot.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/default-result-case-payload.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/default-result-closure-capture.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/default-result-return-local.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/sf-generic-independent-borrowing-next` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/sf-imported-generic-struct-independent` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/wc07-generic-independent-borrowing-next.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b1/wc07-nongeneric-control.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b2/rr15b-generic-iterator-pull.buk` | known-failure | item 23: one SEM202 per borrow | 3 | 1 |
| `tests/borrow-matrix/g2b2/rr15b-pull-item-kept-across-write.buk` | ok | item 23: one SEM202 per borrow | 4 | 2 |
| `tests/borrow-matrix/g2b2/rr15d-generic-iterator-first-item.buk` | known-failure | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g2b2/shared-get-local-owner-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b2/span-of-spans-checked-suffix-kept-across-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/fr15-ra01-opaque-slot-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/fr16-ra03-union-callable-write-while-held.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/fr16-ra03-union-direct-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/generic-callable-get-span-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/getter-result-case-payload-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/getter-result-field-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/getter-result-field-nested-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/return-array-element-view-field-local-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2b3/return-array-element-view-field-write-while-held.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-computed-conflict.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-escape-param.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-field.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-param-destination-callee.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-param-destination-local.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-param-destination.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-param-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-recaptured-conflict.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/capture-view-store-second-call-conflict.buk` | ok | item 23: one SEM202 per borrow | 5 | 4 |
| `tests/borrow-matrix/g2c/capture-view-store-transitive-conflict.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-assigned-kept.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-captured-kept.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-change-parameter.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-copy-kept.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-not-reached.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-one-branch.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c/carrier-overwrite-payload-kept.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-call-argument.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-conditional.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-loop.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-payload-conflict.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-return-conflict.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-swap.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-through-aggregate.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-change-through-closure.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-closure-helper-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-closure-helper-take.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/callable-look-conflict.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c2/callable-take-conflict.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g2c2/capture-change-param-partial.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-change-param-whole.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-copy-local.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-helper-store-local-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-look-local-loop.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-look-local-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-look-local-via-run.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-look-local-whole.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-scope-body.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/capture-scope-child.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c2/result-relation-store-local-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c3/capture-helper-local-destination-conflict.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c3/result-relation-call-argument.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c3/result-relation-closure-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c3/result-relation-let-local-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/apply-implicit-capture.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/case-payload.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/chained-call.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/closure-local-destination-owner.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/closure-owner-inner-scope.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/closure-owner-look-param.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/closure-owner-write-after.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/closure-view-owner.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/loop-self-reslice-local.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/nested-closure.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/self-and-capture.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g2c4/two-sources.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4a/rr01g-field-store-token-into-change-param.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4a/rr24-copy-view-cannot-outlive-use-owner.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g4a2/w5-change-mutview-param-reassigned-field-store.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/a10-var-field-is-overwrite-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/a9-var-field-is-eat-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/d2-change-is-overwrite-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/n6-take-param-field-overwrite.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/n7-let-field-eat-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/r4-nested-token-twice-both-live.buk` | ok | item 23: one SEM202 per borrow | 4 | 1 |
| `tests/borrow-matrix/g4b/r6-nested-token-overwrite-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/s5-case-interleaved.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/s7-product-holder-overwritten-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/v4-view-overwrite-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/v9-elem-overwrite-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/w3-view-whole-assign-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/w4-view-eat-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/w5-view-overwrite-inside-see.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/y13-option-is-take-read.buk` | ok | item 23: one SEM202 per borrow | 3 | 2 |
| `tests/borrow-matrix/g4b/y14-option-in-struct-drop-read.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 2 | 2 |
| `tests/borrow-matrix/g4b/y16-option-conditional-store-drop-read.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 2 | 2 |
| `tests/borrow-matrix/g4b/y6-option-match-take-drop-read.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 2 | 2 |
| `tests/borrow-matrix/g4b/yw02-option-moved-on-drop.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g4b/yx02-struct-moved-on-drop.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g4b/z13-declared-view-span-then-overwrite.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/z8-span-escapes-then-overwrite.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b/z9-span-live-overwrite-inside.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b1/for-take-holder-field-then-read.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/g4b2b2/mustdrop-intoiter-chain-next-then-read.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g4b2b2/mustdrop-next-discarded-then-read.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g4b2b2/mustdrop-while-body-read-before-next.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g4b2b2/mustdrop-while-next-view-after-drain.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g4b2b2b/list-intoiter-view-before-next-read-after.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/g4b2b3/carrier-local-change-result-kept.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b3/fail-change-param-aggregate.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b3/field-store-product-holder-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b3/token-local-shared-result-kept.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/ba10-var-holder-read-while-bound.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/ba10-var-holder-write-while-bound.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/capture-holder-write-before-run.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/capture-run-then-holder-valid.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/field-store-product-holder-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/field-store-product-valid.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/field-store-token-valid.buk` | known-failure | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b4/fresh-span-array-source-returned.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-case-same-payload-twice.buk` | ok | item 23: one SEM202 per borrow | 4 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-holder-look-while-alias-live.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-holder-move-while-bound.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-is-nested-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-match-guard-holder-change.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-match-holder-write-while-bound.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-method-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-nested-same-holder.buk` | ok | item 23: one SEM202 per borrow | 4 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-span-outlives-alias-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/ba10-alias-tuple-holder-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4b2b5/whole-alias-union-holder.buk` | ok | item 23: one SEM202 per borrow | 4 | 2 |
| `tests/borrow-matrix/g4b2d-guards/consumer-failure-token-reject.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g4br/e6-take-while-field-borrowed.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g5b/look-param-allocator-scratch-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/rr17-aggregate-method-view-of-use-owner.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/rr17-call-arg-method-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/rr17-call-of-use-owner-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/rr17-fail-method-view-of-use-owner.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/rr17-match-arm-method-view.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/rr17-return-method-view-of-use-owner.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6a/shared-get-use-owner-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6b/rr20-take-param-own-storage.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6b/rr20-take-self-caller-backing-rejected.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6b/rr20-take-self-own-storage.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g6c/retain-claim-view-escapes.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g9/rr02b-is-binding-twice-var-holder.buk` | ok | item 23: one SEM202 per borrow | 7 | 1 |
| `tests/borrow-matrix/g9/rr02c-is-binding-twice-callee.buk` | ok | item 23: one SEM202 per borrow | 4 | 1 |
| `tests/borrow-matrix/g9b/esc-change-mutview-store-field-direct.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g9b/esc-change-self-store-field.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g9b/esc-change-span-store-field-direct.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g9b/esc-change-span-store-nested-field.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g9b/esc-change-token-local-assign.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/g9b/esc-take-span-capture-scoped-closure.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m6/i1-field-of-element-nested-array.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/m6/i2-look-mutview-field-write.buk` | ok | item 23: one SEM202 per borrow | 7 | 2 |
| `tests/borrow-matrix/m6/i3-lent-look-same-field.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/m7/i1-shared-closure.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i1-shared-span.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i1-weak-closure.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i2-callee-stores-look-param-borrow.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i2-callee-stores-token-reborrow.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i2-closure-environment-retains.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i2-list-of-list-nested.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i2-std-stringmap-add-span-valid.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m7/i2-user-swap-change.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m8/c-closure-created-before-view.buk` | ok | item 23: one SEM202 per borrow | 2 | 1 |
| `tests/borrow-matrix/m8/c-closure-downgraded-token.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/m8/g-generic-container-closure-downgrade.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/qualification/stringview-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/relation-completion/exclusive-not-copy.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/relation-completion/list-identity-write.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/relation-completion/list-owner-escape.buk` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
| `tests/borrow-matrix/structure-followup/live-pair-loan.buk` | ok | positions (IO-4/PS-1 block-statement locations, item 23 report point) | 1 | 1 |
| `tests/borrow-matrix/typed-edges/published-missing-bound` | ok | text/related (items 10, 16, 23 notes) | 1 | 1 |
