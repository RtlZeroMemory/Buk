# S12 publication and Luna continuation — 15 September 2026

## Verified publication

Local main, fresh origin/main and the clean checkout resolve to
`f5330a92782c546eb028dcbd69e5c21f0c9dd975`. The S12 writer's handoff says it has
stopped. Its predecessor is PERF-DEV-001
`d178d595a4e105ab0ecd860fdeea38ce397bfb14`.

| Publication | Candidate tree matching the commit | Full suite | HIR / MIR / LLVM | Receipt SHA256 |
| --- | --- | ---: | --- | --- |
| PERF-DEV-001 d178d59 | `487390506b7f927ad46ae05c123b640458f40a4b` | 2,521 | 218 / 275 / 39 | `ef3d722f5f9d375f2c91eff7b13919177a055ae8c83f732e73d6ae8406a30c1c` |
| S12 f5330a9 | `525e62cc38e6ea7ac76f44532bb19371d2a805ec` | 2,528 | 218 / 275 / 39 | `e7e05a57a3c8f1c8b5a742c9a23827e0384c92447ae67f80e9d194d0e97143c3` |

Both receipts record all required steps passed, zero test skips, and
`deferred-combined`. Their retained TRX evidence and report/attestation hashes
were rechecked without rerunning the compiler tower. S12 attestation SHA256:
`543be979a86b690fe8706d03b127b7c5770f30d8ee910ad356e311f26cf39e08`.
Receipt locations remain under `.buk/receipts/stdlib-core/` with their exact
base/content identities; handoffs/acceptance inventories retain commands and
platform details. Native smoke and strict numeric qualification are recorded;
Linux native or fresh-process distribution is not newly inferred.

The original test-suite merge `6b72836` did not itself have S3. Its descendants
PERF-DEV-001 and S12 have real combined-tree qualification; do not backdate the
original merge or keep treating combined qualification as missing.

[Performance acceptance](perf-dev-001-acceptance.md) records bounded Windows
CRT discovery and within-build admitted HIR/ABI reuse. Its exact medians and
the disclosed Iterator 11.5% versus 12% planning threshold remain historical
evidence; this reconciliation does not claim every numeric threshold was
independently exceeded or promote persistent compilation.

[S12 acceptance](s12-name-first-acceptance.md) is now published: name-first
named slots, typed closure annotations and rejection of old named-slot syntax.
No rerun or further name migration is scheduled merely because candidate prose
survived in its commit. Accepted designs remain distinct from implementation.

## Current authority and execution order

The owner has resumed automatic **serial** continuation with a fresh
**gpt-5.6-luna / xhigh** Codex task per substantial slice. This replaces the
earlier Sol/Grok assignments and pause. The worker is a separate session, not
an implementation subagent. Each publishes, reports to the coordinator and
stops. No polling, heartbeat or second writer is introduced.

S13 includes callable result contracts first, then authenticated contiguous
partition/disjoint access, then resource/lending materialization. The previous
blanket wording excluding N1–N12 from S13 conflicted with the explicit N4/N5/N6
backing/partition prerequisites. Those prerequisites are in scope; unrelated
enums/ranges/Pool/Meta additions remain out of scope. The
[S13 task](s13-luna-execution.md) supplies exact acceptance and review surfaces.

The later roadmap remains enums/bits/flags, ranges/slices, early-exit patterns,
sealed/inline opaque aggregates, artifact/trust/fresh-process tooling, native
synchronization/platform authority, and separate structured Runtime verticals.
Assign later slice labels and bounds only on verified completion. A human-gated
experiment or real prerequisite remains gated; proceed with independently
eligible scheduled work rather than weakening its acceptance.

From S13 onward the [three-review policy](../../development/slice-review-policy.md)
is mandatory and the existing harness mode is restored to `strict`. S12 remains
exempt, with no retrospective review claim. GPT Pro Web review is still deferred.
The new policy and this reconciliation join the S13 candidate and its three
reviews/terminal gate; there is no fabricated standalone publication receipt.

Restoring strict mode exposed a harness self-test fixture that inherited the
live policy while expecting deferred evidence. The fixture now selects deferred
mode explicitly in its isolated temporary repository before exercising strict
mode. Production admission is unchanged; the repair joins S13's harness review.

The [completion contract](../autonomous-product-execution-goal.md) owns callbacks,
duplicate prevention, one-writer handoff, task creation and recovery. The
coordinator's ignored dispatch note records task IDs; machine capability states
are promoted only by the worker's actual implementation and evidence.
