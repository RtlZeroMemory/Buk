# Final diagnostics classification

Final combined checkpoint `3911f37b6b758a1119f2cba6339da3b63260a0ec`
(last source `1d272814e6937378d53aaf2165600dde8fa0d764`) was dumped in the
owned detached INT-g6 experiment. The complete selection passed 4,824/4,824,
zero skipped, TRX `.buk/int/g6-diag-head.trx`; 348.2 s test-command wall.
Raw final dumps, helper patch, logs, summary and instrumentation provenance are
preserved under `.buk/int/g6-diag-*` in the assigned integration worktree.

| Set | Common with 68061041 | Changed | Head-only | Differences from 11252dda |
| --- | ---: | ---: | ---: | ---: |
| Corpus | 4,756 | 45 | 35 | 0 across 4,791 |
| Matrix (seed efbff990) | 3,005 | 48 | 0 | 0 |
| Dogfood | 3 | 0 | 0 | 0 |
| Std | 20 | 0 | 0 | 0 |

The final common-case change list exactly equals phase 1 and DIAG's DS1 list
([integration record section 11](integration-record.md#11-full-diagnostics-comparison-phase1-baseline-versus-base-packet-once-4)).
Outcome, diagnostic IDs, positions, messages, related spans and notes were
compared; package outcomes were compared separately because the corpus/matrix
comparator does not enumerate packages. All 23 package outcomes are `ok`.
There are zero new phase-2 differences, missing files or unclassified changes.

Baseline dumps were reused only after matching their exact tracked-input corpus
discovery against 68061041 and their corpus/matrix hashes against the independent
DIAG baseline. Matrix coverage is 3,005 with the same pinned seed; package coverage
is all three dogfood and twenty Std manifests. The baseline corpus/matrix run had
4,788 passes and a package-copy helper failure; the corrected package helper's
separate 1/1 passing run supersedes only that helper, never the historical failed
result. `.buk/int/g6-diag-provenance.json` records logs, TRXs, input and dump hashes.

## The 35 head-only phase-1 cases

These are added regression inputs, not accepted/rejected flips of a common input.
Every final dump matches its corpus mode; the test run checked the header's
diagnostic position/ID or runtime oracle. There were no corpus additions in phase 2.

| Case | Mode | Build outcome / diagnostic IDs | Classification |
| --- | --- | --- | --- |
| check/binder-facts/bare-fails-callee-gains-member.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/conformance-added.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/constant-value-change.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/default-noop-payload.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/effects-callee-gains-allocation.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/execution-callee-gains-await.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/exits-callee-gains-panic.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/instance-arguments-change.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| check/binder-facts/take-callee-gains-failure-edge.buk | check | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/bare-fails-callee-gains-member.buk | fail | SEM127 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/conformance-added.buk | fail | SEM095 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/constant-value-change.buk | fail | SEM391 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/default-noop-payload.buk | fail | SEM144 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/effects-callee-gains-allocation.buk | fail | SEM309 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/entry-failure-cleanup.buk | fail | SEM138 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/execution-callee-gains-await.buk | fail | SEM230, SEM230 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/exits-callee-gains-panic.buk | fail | SEM309 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/instance-arguments-change.buk | fail | SEM415 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-facts/take-callee-gains-failure-edge.buk | fail | SEM174 | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| fail/binder-overlay/requester-bare-duplicate-arms.buk | fail | SEM415, SEM415 | FRONT R63/R83 speculative-round/closure-environment repair; expected diagnostic or runtime neighbor |
| fail/binder-overlay/requester-bare-polymorphic-recursion.buk | fail | SEM385 | FRONT R63/R83 speculative-round/closure-environment repair; expected diagnostic or runtime neighbor |
| fail/binder-overlay/requester-explicit-duplicate-arms.buk | fail | SEM415, SEM415 | FRONT R63/R83 speculative-round/closure-environment repair; expected diagnostic or runtime neighbor |
| fail/binder-overlay/requester-explicit-polymorphic-recursion.buk | fail | SEM385 | FRONT R63/R83 speculative-round/closure-environment repair; expected diagnostic or runtime neighbor |
| fail/diagnostics/ds1-irreducible-return-loop-before-tail.buk | fail | SEM410 | DIAG DS1 first-error selection regression |
| fail/diagnostics/ds1-shared-write-loop-before-tail.buk | fail | SEM202 | DIAG DS1 first-error selection regression |
| run/binder-facts/entry-failure-cleanup.buk | run | ok | FRONT cross-body fact before/after oracle; expected semantic acceptance/rejection, not a common-case delta |
| run/binder-overlay/inference-round-closure-environment.buk | run | ok | FRONT R63/R83 speculative-round/closure-environment repair; expected diagnostic or runtime neighbor |
| run/generated-names/bare-fails-capturing-closure.buk | run | ok | SYNTAX ID1 stable generated declaration/name and range regression |
| run/generated-names/bare-fails-capturing-closures-two-functions.buk | run | ok | SYNTAX ID1 stable generated declaration/name and range regression |
| run/generated-names/closure-in-index-expression.buk | run | ok | SYNTAX ID1 stable generated declaration/name and range regression |
| run/generated-names/closure-in-index-place.buk | run | ok | SYNTAX ID1 stable generated declaration/name and range regression |
| run/mir-identity/async-generic-defer-closures-two-awaits.buk | run | ok | MIRID local-identity/work replay and native cleanup regression |
| run/mir-identity/generic-use-cleanup-guarded-alternatives.buk | run | ok | MIRID local-identity/work replay and native cleanup regression |
| run/mir-identity/library-generic-instances.buk | run | ok | MIRID local-identity/work replay and native cleanup regression |
| run/views/erased-two-interfaces-one-inherent-method.buk | run | ok | R85 F1 distinct erased-interface dispatch identity; runtime neighbor |
