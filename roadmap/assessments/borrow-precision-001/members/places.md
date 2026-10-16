# BORROW-PRECISION-001 member PLACES: completion matrix

Member specs: [FIELD-STORE-LOAN-001](../../../slices/FIELD-STORE-LOAN-001.md), then
[BORROW-PRECISION-SURVIVORS-001](../../../slices/BORROW-PRECISION-SURVIVORS-001.md).
Base `ffe430cce`. Verdict moves are reported against that base (BP-R38). Design note:
[places-design.md](places-design.md).

| Id | Item | Disposition | Evidence |
| --- | --- | --- | --- |
| F1 | Field-store loans: a view stored into a local holder's field keeps its loans on the field place; `rejectEscapingStores` local-holder arm rejects only escaping holders | open | |
| F2 | `fail/borrow-precision/g4b2b4-field-store-product-valid` -> run 42 | open | |
| F3 | `fail/borrow-precision/g4b2b4-field-store-token-valid` -> run 42 | open | |
| F4 | `fail/borrow-precision/carrier-change-rearranges-field` -> run 42 | open | |
| F5 | `fail/borrow-precision/box-take-assign-field-valid` -> run 42 | open | |
| F6 | `fail/borrow-precision/field-carrier-source-still-live` -> SEM202 at `a[0] = 7` | open | |
| F7 | `fail/borrow-precision/carrier-change-rearranges-field-live` -> SEM202 at the later write | open | |
| F8 | census probes rr19a, rr19b -> exit 42 | open | |
| F9 | matrix rows `box-take/assign-field-valid`, `g4b2b4/field-store-{product,token}-valid`, `g1c/ie40-scope-fail-span-{escape,read-after}` adjudicated | open | |
| F10 | negatives stay rejected: `fail/box-take/assign-field-write` -> SEM202 at the later write (C14); `g4b2b4-field-store-product-holder-live` SEM351, `g4b2b4-field-store-token-holder-live` SEM117 | open | |
| F11 | holder-escape cases stay SEM351: holder returned, stored in a non-local place, captured past its source (new pins) | open | |
| S1 | Survivor 1 (rr21): per-definition token reach; probe exit 7; three negatives (after downgrade, branch join, loop back edge) SEM202 | open | |
| S2 | Survivor 2: parametric transfer readings under the type-mention reading with both carve-outs (C15); three coarse cases -> run 42; outlived twins, `Give2[Holder, Holder]` and the `b4_loop` shape unchanged | open | |
| S3 | Survivor 3: call-result span of an indexed element's field (`placeLoan`); c6x -> run 42, c6w method form -> run 42, c6y unchanged, live-write twin SEM202 | open | |
| E1 | every newly accepted program runs 42 (or 7) natively and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`, and source-free in both modes | open | |
| E2 | focused selections in Production and `BUK_VERIFY=shadow-assert` | open | |
| E3 | borrow corpus slices and the borrow-matrix sample (heavy); every verdict move against `ffe430cce` listed | open | |
| E4 | job-count parity (BUK_JOBS 1, 2, 8) on the moved cases | open | |
| E5 | census rows closed with adjudications; BP-R77 re-pin by script; `BorrowBaselineLedgerTests` | open | |
| E6 | `Slice=architecture`, `check` passing | open | |
