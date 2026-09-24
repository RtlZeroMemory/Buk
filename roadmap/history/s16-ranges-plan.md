# S16 ranges, iteration, slicing and structural literals

**Goal:** `CORE-RANGE-001` with atomic `STD-STRUCTURAL-LITERALS-001`.
**Base:** `901e4408a9d4d2ddb7c7e4000f31446c13d136e1`.

This file is the canonical acceptance matrix for S16. Design, implemented
behavior and executed evidence remain distinct until the listed checks run on
the settled candidate.

| Surface | Required contract | Required evidence |
| --- | --- | --- |
| Values | `start..end` and `start..=last`; canonical authenticated `Range[T]` / `RangeInclusive[T]`; i32/i64/u8/u16/u32/usize; once-only left-to-right endpoints; delayed inference; reversed values empty; Copy follows T | Parser/binding positives and negative grouping/type/domain cases; endpoint side effects; field/value tests; HIR/MIR and source-deleted native consumer |
| Cardinality | Pure `Contains`, `IsEmpty`, `TryLength`; no overflow/wrap; unrepresentable inclusive length is `None` | Signed cross-zero, min/max, equal/reversed and full-domain boundary tables |
| Iteration | Separate reusable value and iterator state; Item=T, Error=Never; direct `for`; repeated exhaustion; inclusive maximum termination | Explicit `Iter` and direct-loop native/source-free tests, empty/huge sampled boundaries and independent iterators |
| Composition | `Rev` and positive-usize `StepBy`; zero controlled Panic; ordinary order-sensitive composition; no stride arithmetic overflow | stride 0/1/large/usize-Max, reverse twice, `StepBy.Rev` versus `Rev.StepBy`, cleanup at Panic |
| Slicing | `[start..end]`, `[..end]`, `[start..]`, `[..]`; usize bounds; once-only source/Count/bounds; invalid bounds Panic; no inclusive slices/open standalone ranges | Fixed array, Span/MutableSpan, List/OwnedArray/SmallList empty/full/interior/end and invalid matrix; ordering/drop witnesses |
| Authority | Shared default, explicit Change for exclusive MutableSpan; precise backing/region/invalidation; no allocation/copy/implicit exclusivity/partition proof | mutation/growth/removal/release conflicts, nested/generic/returned/source-free views, NLL reuse, overlap rejection, split-sibling preservation, HIR/MIR hostile facts |
| Structural zero | Literal zero only as typed canonical usize range Start; open slices need no exemption; all other numeric rules unchanged | semantic-span policy positives; fake/unresolved/i32/non-Start/end/stride/index and protocol/status/mask/capacity/offset negatives; stale/rehashed/mismatched evidence rejection |
| Transport | Projection/import preserve public types, generic/default bodies and authority; malformed artifacts reach semantic verification | emit/load hostile cases plus source-deleted same-process native consumer; no fresh-process or Linux-native claim unless separately executed |
| Consumers | Migrate only real range/slice consumers. Windows/ChunksMut require settled API/tail/width laws; SplitMut remains later | production behavior checks when admitted, otherwise one named follow-up recording the missing owner decision |

## Named follow-up: Windows / ChunksMut

`language/iteration.md` records that shared Windows retains StableShared and
ChunksMut can follow exclusive partition iteration, but it does not settle
chunk width, zero-width windows, short-tail remainder, or the public method
surface. This S16 assignment does not invent those laws. Track
`FOLLOWUP-RANGE-WINDOWS-CHUNKSMUT` until an owner decision or a later canonical
amendment names the API. SplitMut remains separately gated.

Publication requires three independent final-candidate reviews with the mandated
lenses, zero unresolved confirmed in-scope findings, matching strict
`stdlib-core` S3 evidence and harness publication. S15's contradictory review
record must receive reviewer-owned dispositions or an explicit owner decision;
S16 implementation does not silently clear it.
