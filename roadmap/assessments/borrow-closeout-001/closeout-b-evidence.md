# CLOSEOUT-B evidence (W2)

Compiler: this branch on FINAL-INT 6765b2112 (main 6560eba58). Probe runs: `.buk/cb/run.sh` (one-module
package, native build, then a `BUK_RUNTIME_ORACLE=poison-quarantine-v1` build run), Production (`BUK_VERIFY`
unset) and `BUK_VERIFY=shadow-assert`. Native and oracle columns are exit codes; `-` means rejected.

## BP-R196: open-element template backing (design: designs/closeout-b-open-element-backing.md)

| Case | Production | shadow-assert | Before (rule off / base) |
| --- | --- | --- | --- |
| fail/borrow-closeout/open-element-template-scratch-escape | SEM351 @ return | SEM351 | accepted, native 42, oracle 125 (rule off) |
| run/borrow-closeout/open-element-template-storage | 42 / oracle 42 | 42 / 42 | 42 / 42 |
| fail/borrow-closeout/collect-scratch-claims-escape | SEM351 @ return | SEM351 | main: HIR054 |
| run/borrow-closeout/collect-storage-claims | 42 / 42 | 42 / 42 | main: HIR054 |
| borrow-core-001/probes/p17u, p17w | SEM351 | SEM351 | FINAL-INT: SEM351 (closure environment) |
| borrow-closeout-001/probes/p17 wrong-code pair | SEM351 | SEM351 | 9d4f8c57f: accepted, oracle 125 |
| borrow-core-001/probes/p17 (state in storage) | 42 / 42 | internal (row internal/p17-map-collect-captured-claim-shadow-instantiated, open) | same |

BP-R191 Collect false rejections, each SEM358 at Std.Kernel.CollectIntoList on FINAL-INT 6765b2112, now run
natively and in an oracle build in both modes: collect-fail-path-closes-valid (41), collect-claim-retaining-
resources-discharge (42), g10b-collect-shared-claim-valid (42), g3c-default-collect-fail-path-closes (41),
crs1-collect-async-carrier-valid (42), confref-collect-forwarded-item-field (42); NativeConcurrency
"Iterator Collect discharges each materialized resource" passes in the focused selection.

## Shared.Retain receiver backing

| Case | Production | shadow-assert | main 6560eba58 |
| --- | --- | --- | --- |
| run/borrow-closeout/shared-retain-claim-past-receiver | 42 / 42 | 42 / 42 | SEM351 |
| probes/shared-retain-receiver-backing-sem351 | 42 / 42 | 42 / 42 | SEM351 |
| fail/borrow-closeout/shared-retain-claim-scratch-escape | SEM351 @ return | SEM351 | SEM351 |

## Focused selections

Recorded in the member report (TRX paths, counts per mode).
