# W4 inline-array discovery remainder — 6 October 2026

> **Historical assessment.** On 7 October the owner explicitly authorized inline
> array discovery in the same INFER-CALL-ANCHOR-001 PR. The
> [array contract](../../slices/INFER-ARRAY-DISCOVERY-001.md) is absorbed there;
> the split disposition below records 6 October history. Original probe bodies,
> manifests, report hashes and evidence.json remain unchanged. Permanent corpus
> copies now exercise their intended outcomes; expanded-candidate results and
> reviews are recorded separately under the parent's `inline-array` evidence.

This is the preserved unfinished part of
[INFER-CALL-ANCHOR-001](../../slices/INFER-CALL-ANCHOR-001.md), owned by
[INFER-ARRAY-DISCOVERY-001](../../slices/INFER-ARRAY-DISCOVERY-001.md) before
closure linking. LA1 and all intended outcomes remain unchanged. The first PR
extracts the new inline-list discovery branch and its solely dependent hooks;
it does not publish the repeated-child capacity regression or fix either
inline-array mechanism during another review round.

## Source and review identities

- Preserved checkpoint: `92cc556c46c616a78e816488cb1c004a28177e1c`.
- Reviewed implementation: `d17b5aa777a1cf7ba150a78336ebee438be4017e`, tree
  `bb6c62320cee8477d005c57112fb4d51c3e207fa`.
- The original independent reports, probes and failed executions remain at
  `F:/Buk-worktrees/infer-call-anchor-001/.buk/reviews/infer-call-anchor-001/`
  and `.buk/product-workers/infer-call-anchor-001/reviewers/` in that worktree.
- [evidence.json](evidence.json) records every original byte snapshot's SHA256,
  repository blob SHA256, source identity, intended oracle and all six original
  report hashes.
  Historical report identities are not relabelled as split-candidate clearance.

The source bodies were copied byte-for-byte. Repository text attributes normalize
the two original CRLF depth20 inputs to LF; both original and repository hashes
are recorded, and the original bytes remain in the ignored reviewer inputs.
Assessment probes are
outside the executed corpus; their desired native/diagnostic outcomes are future
acceptance, not passing evidence for the split. Their `[package]` manifests make
them concrete inputs for the existing harness. The original mixed fixture keeps
both index/member and literal portions exactly as reviewed. The first PR's
permanent fixture retains only index/member controls; the original literal
range/conflict files are preserved here rather than accepting their current
incorrect diagnostics.

## Findings and inputs

| Probe | Intended outcome and historical fact |
| --- | --- |
| [original mixed fixture](probes/original-mixed-discovery/src/main.buk) | native42 with all original effects and inferred list-array calls; checkpoint snapshot |
| [list-array inferred](probes/list-literal/src/main.buk), [pinned control](probes/list-literal-pinned/src/main.buk) | both native42; original S1 inferred form rejected SEM019 before the added list branch |
| [list literal range](probes/list-literal-range/src/main.buk), [typed conflict](probes/list-literal-conflict/src/main.buk) | exact original SEM006 at300 and fixed SEM019 oracles; moved intact from the corpus for this remainder |
| [repeat inferred](probes/repeat-literal/src/main.buk), [pinned control](probes/repeat-literal-pinned/src/main.buk) | both native42; on reviewed d17b5aa7 the inferred form wrongly reports SEM019 at big, expected i32/found i64, and lacks defaulted-literal provenance; pinned executes42 |
| [nested depth20](probes/nested-list-depth20/src/main.buk) | default-limit admission and native42; added list discovery instead reaches inference-work1000000 at BindModule:entry, compiler exit4 (A2/OBS-04) |
| [hoisted depth20](probes/nested-list-hoisted20/src/main.buk), [explicitly typed depth20](probes/nested-list-typed20/src/main.buk) | same native42 contract; historical hoisted session accepts and explicitly typed native control executes42 |
| [normalized const extent](probes/normalized-const-length/src/main.buk) | native42; existing typed-array const-owner control, not a new const-inference facility |

S1's indexed path and A1's member receiver repetition stay repaired in the
parent. S1's inline list/repeat scope and A2/OBS-04 transfer to the required
remainder, with their original reports/oracles intact. No wrong outcome is
marked correct. Split-candidate admission versus capacity checks and actual
focused tests are recorded separately in the parent's ignored split evidence;
they cannot qualify the missing source-acceptance rule.

On the mechanical split compiler, the exact nested depth20 probe passes semantic
admission (session exit0) at the unchanged work limit; native execution was not
measured for that inferred input. The same explicitly typed control executes
natively with exit42. The preserved inferred list and repeat inputs both reject
SEM019 at1:154 (expected i32/found i64), with defaulted-literal provenance still
missing. These failures remain required acceptance for the follow-up. The
parent's retained-scope focused run passed131/131, including its twelve corpus
cases, with no skips. Actual split logs/samples are the ignored `w4-*` files in
the parent's review directory; no historical result has been promoted to S3.
