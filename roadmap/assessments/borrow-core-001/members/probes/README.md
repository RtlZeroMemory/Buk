# TOTAL-MIR probes: BP-R117 (b), reverted fail-closed

BP-R117 (b) (`ddea82ea2`) relaxed `BorrowRecovery.forwardedSources`. When a reborrow
inherited a shared or exclusive loan of an overlapping place, the relaxation dropped the
upstream backing loan that had no backing sibling. REV-TOTAL-MIR P1-1 showed that this
accepts a use-after-free. The overlapping lending loan guards in-place conflicts. It does
not guard the allocation backing that travels with an owned result moved into
longer-lived storage.

`bp-r117b-rev-a1-scratch-old-into-outer.buk` shows the escape: the old scratch `Box`,
returned through a helper's `Replace`, is added to an outer `List`. With the relaxation
it was accepted: native 42, and 127 in an oracle build (a poisoned freed read).

The coordinator ordered a fix. Its preferred repair forwarded the covered backing loan
through the inherited-source fold instead of dropping it. That did not close a1: it was
still accepted with oracle 127, both on this branch and on the integration tree
`3d2c8af0c` with the patch applied. The relaxation is therefore reverted (the FIX order's
fallback). Every shape below is MIR061 again: fail-closed, as on `ffe430cce`.

The census row `internal/list-span-box-token-call-MIR061` stays open as a REPAIR. A
sound acceptance needs the call result to carry the backing of the token's referent: a
Replace-result backing rule at the call boundary, which is EXITS T2.12c's mechanism
extended to call results.

These files are probes, not corpus cases: the corpus cannot pin an internal error.

| Probe | With BP-R117 (b) | After the revert (this branch) |
| --- | --- | --- |
| `bp-r117b-rev-a1-scratch-old-into-outer.buk` | accepted, native 42, oracle 127 (wrong code) | MIR061 |
| `bp-r117b-rev-a1c-scratch-old-local-list-valid.buk` (valid twin) | 42, oracle 42 | MIR061 |
| `bp-r117b-list-span-token-call-result-reborrow.buk` | 42, oracle 42 | MIR061 |
| `bp-r117b-list-span-token-exchange-bound.buk` | 42, oracle 42 | MIR061 |
| `bp-r117b-list-span-token-call-scratch-escape.buk` | SEM329 | MIR061 |
| `bp-r117b-list-span-token-call-result-reserve.buk` | SEM202 | MIR061 |

Run any probe with a single-module package (`// deps:` names the packages), built
natively and with `BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the build environment
(BP-R139).
