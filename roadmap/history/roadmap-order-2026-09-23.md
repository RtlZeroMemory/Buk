# Roadmap current order as of 23 September 2026 (superseded)

Superseded on 24 September 2026 by the lane-based order in [roadmap.md](../roadmap.md). Preserved verbatim for history; links are relative to `roadmap/` and were adjusted by one level.

This document owns live implementation order. Capability states and evidence remain in [project state](../../status/project-state.json) and the language/Std ledgers; the product plan groups themes without creating a competing schedule.


The owner-approved [17 September design reconciliation](critical-design-reconciliation-2026-09-17.md)
repairs S12 documentation corruption at the next safe integration boundary and
sharpens existing derive, contract-explanation, provider and lifecycle acceptance.
It adds no new language primitive, does not admit restricted-if, and does not
reorder the active S14/finite-scalars/ranges queue. Parser-backed documentation
examples belong to the formatter/source-service qualification lane.

The [23 September .bki reconciliation](bki-contract-reconciliation-2026-09-23.md)
keeps the finite contract architecture and records the integrated disposition of
two repaired boundary-check defects. S20 is now published at `99bc432fbd53643eab2ea106cf905bff56297432`
under the retained verification record in
`.buk/product-workers/S20-SOL-HIGH/publication-verification-20260923.json`;
its warm/body timing misses remain transferred to COMPILER-PERF-001 and are not
passes. BKI-CONTRACT-001 is the current integrated candidate with focused
133/133 evidence; strict `stdlib-core` S3 and harness publication remain
pending. After publication the next required work is D10 and
BKI-INFERENCE-001. Every implementation slice is reviewed in its own managed
worktree/branch; its branch-ready commit integrates later through the sole main
publisher. A separate [COMPILER-PERF-001 worktree slice](../compiler-rebuild-performance-plan.md)
may run alongside BKI-CONTRACT-001 without blocking that order. Broader
lifecycle requirements stay with their existing consumer lanes.

## Current execution order — 23 September 2026

S01-S11 are published; their acceptance inventories and receipts retain their
bounded evidence. The test-suite integration is pushed at `6b72836`; the
[reconciliation](strategic-reconciliation-6b72836.md) records two green saved
2,517-case suites and that merge's missing terminal receipt. PERF-DEV-001
compiler throughput remains published history:
[acceptance](perf-dev-001-acceptance.md). S12 name-first declarations are
published at `f5330a9`: [acceptance](s12-name-first-acceptance.md).
[Reconciliation](strategic-reconciliation-f5330a9.md) verifies both receipts.
S14 is published at `42e8a135`. S15 is published at
`b64b89038d7a0a79527d0049810c759c10562be3`. S16 is published at
`1404c79a596ea6d04e092a5b5420a57a6bb26f72` and S17's O2/profile/toolchain
closure is published at `44413ab3d2feb5bf98ef54d1c46b08a33568f114`. S18's
baseline/O2 measurement history is published. S19's O3/size/default
qualification is published at `e08d0bccbe499299947bf8959db13f160ff828ad`;
baseline remains the default and Linux native is not claimed. S20 is the
published sealed/opaque bounded delivery at
`99bc432fbd53643eab2ea106cf905bff56297432`; see [S20 acceptance](s20-sealed-opaque-acceptance.md)
and its retained verification record.
See [S18 inventory](s18-o2-measurement-inventory.md) and
[S19 acceptance](s19-o3-size-default-acceptance.md).
 S11 delivered Copy-item Iterator Map/Filter/MapError/List Collect and admitted
 ITER-ERROR-001 local Error selection; see
 [S11 acceptance](s11-iterator-collect-acceptance.md). The
 [current execution contract](../autonomous-product-execution-goal.md) governs
 owner-authorized dispatch; the completed S20 Sol task is historical, and the
 coordinator launches each eligible successor after verified handoff. S13 onward
 requires [three independent deep reviews](../../development/slice-review-policy.md)
 and strict publication. S12 remains exempt; GPT Pro Web stays deferred.

The [fifteen-proposal assessment](fable-design-reassessment-2026-09-14.md),
including its owner-requested [name-first follow-up](name-first-declarations-plan.md),
owns dispositions and links to canonical amended semantics. New designs are
not implementation evidence. This table supersedes older future-order prose,
including the historical eight-slice stop and model settings below.

The [N1–N12 follow-up](claude-follow-up-reassessment-2026-09-14.md) supersedes
P6's spelling, completes finite enum/flags and backing/partition contracts,
and consolidates coherence, repair and consuming-name rules. Its corrected
dependency order is incorporated below. The test refactor preserved S11's
executed case inventory. Do not remerge its historical branch candidate.
PERF-DEV-001 repaired category completeness and qualified the combined candidate
at d178d59, followed by S12 qualification; this does not backdate merge clearance.

| Order | Substantial delivery boundary | Required acceptance / reason |
| --- | --- | --- |
| Published S11 | Copy-item adapters/materialization and error-target experiment | [S11 acceptance](s11-iterator-collect-acceptance.md); author attestation honestly records deferred independent review |
| Integrated | Modular test-suite refactor at 6b72836 | Original merge had no S3; its combined descendants PERF-DEV-001 and S12 have verified receipts. Preserve the original historical limitation |
| Published PERF-DEV-001 | Compiler development throughput | [PERF-DEV-001 acceptance](perf-dev-001-acceptance.md); category completeness repair; measured native/package spans; bounded MSVC CRT discovery and admitted HIR/ABI reuse; author attestation honestly records deferred independent review |
| Published S12 | Atomic name-first declaration migration | [S12 acceptance](s12-name-first-acceptance.md); CORE-DECLARATIONS-001 parser, active Buk/generators/tests/examples, typed-closure annotations; old typed declarations rejected; author attestation honestly records deferred independent review |
| Published S13-CLOSURE | Bounded checked disjoint ownership, typed MIR/native transport, iterator/resource experiments and accepted documentation integration | [Closure inventory](s13-closure-inventory.md); strict `stdlib-core` receipt binds the reviewed candidate, with broader callable/partition/resource, source-deleted/fresh-process, Linux and ZST limits explicit |
| Published S14 | Early-exit pattern bindings with real parser/argument consumer | [S14 scope](s14-early-exit-patterns-plan.md); CORE-PATTERN-EXIT-001 published at 42e8a135 after independent review closure |
| Published S15 | Represented finite enums, flags, and named integer operations | [S15 scope](s15-finite-scalars-plan.md); published at `b64b89038d7a0a79527d0049810c759c10562be3` with HashState remaining opaque and native Mix equality observed only by the test oracle |
| Published S16 | Range values, iteration, slicing and structural Start-zero | S16 acceptance is published at `1404c79a596ea6d04e092a5b5420a57a6bb26f72`; FOLLOWUP-RANGE-WINDOWS-CHUNKSMUT and SplitMut remain later. |
| Published S17 | Ordinary LLVM O2/profile/toolchain closure | Baseline remains default and O2 remains opt-in; O3, size, ISA, LTO/PGO and default selection remain open. |
| Published S18 | Frozen baseline/O2 measurement qualification | [S18 inventory](s18-o2-measurement-inventory.md); five cold repetitions across five applicable consumers, separate compiler/runtime timing, raw/optimized LLVM and assembly/cost evidence, with AddInto/Arena/Unicode explicitly open. |
| Published S19 | O3/size profile qualification and default decision | [S19 acceptance](s19-o3-size-default-acceptance.md); published at `e08d0bccbe499299947bf8959db13f160ff828ad`; baseline remains default and all candidates remain opt-in. |
| Published S20 | Sealed validated aggregates and hidden inline opaque representation with real APIs | [S20 acceptance](s20-sealed-opaque-acceptance.md); published at `99bc432fbd53643eab2ea106cf905bff56297432` with retained 15/15 receipt steps, 2787/2787 TRX execution, three clear reports and bounded Windows/same-process nonclaims. Warm/body timing misses remain transferred to COMPILER-PERF-001 and are not passes. |
| Parallel after S20 publication | COMPILER-PERF-001 compiler rebuild throughput | [Worktree plan](../compiler-rebuild-performance-plan.md); preserve S20's measured warm and Semantics-body timing misses, measure compiler edit loops and Buk compilation time, then integrate the reviewed branch through a sole main publisher and strict S3. This does not displace the BKI-CONTRACT-001 → D10 → BKI-INFERENCE-001 product order. |
| Integrated candidate — strict publication pending | BKI-CONTRACT-001 boundary refinement and projected access-ceiling repair | [Current disposition and finite acceptance](bki-contract-reconciliation-2026-09-23.md#current-integrated-disposition--strict-publication-pending): repaired Disjoint/Owned/NoSuspend and access-ceiling owners, independent finite oracle, semantic-negative admission, malformed-root rejection and source-present/source-deleted generic consumer; no D10 fresh-process or end-to-end invalid-program claim |
| Then | D10 source-free artifact/trust/import and fresh-process product qualification | Existing package/ProjectionTrust/lock contract; producer exit, unavailable source, independently admitted package/producer pin and offline fresh-process native/generic/borrowing consumers. Same-process deletion is insufficient; [qualification](bki-contract-reconciliation-2026-09-23.md#d10--finish-the-existing-distribution-contract) |
| Then, with a design gate for exclusive alternatives | BKI-INFERENCE-001 ordinary lending composition and opaque consumer precision; complete contract/failure-site service | [Inference acceptance](bki-contract-reconciliation-2026-09-23.md#ordinary-inference-and-opaque-api-qualification); reuse final S20 evidence, preserve CORE-BORROW-002 store checks, settle finite one-of-source semantics before implementation. CORE-FAILURE-SITES-001 and D02/D08 retain baseline-linked contract drift and proof-qualified repairs; stable JSON/service first, LSP later |
| After OPT-GEN-001, as their prerequisites permit | Remaining generic/static-opaque capabilities and staged const/Meta/derive | Prioritize language completion over advanced optimization; ordinary static opaque results precede CORE-NAMED-OPAQUE-001, with N2 and import/backing contracts; [Meta stages](../meta-architecture-freeze.md) keep their frozen dependencies. Separate publications; full Meta does not block otherwise-ready Runtime |
| During language completion, after qualified ordinary static opaque results | Generator iterators and one equivalent adapter consumer | [CORE-GENERATOR-001](../generator-iterators-plan.md); yields/yield/yield-next, inline ownership/cleanup, one Iterator, source-free and Direct/suspending proof. Before Iterator modernization and generator-specific optimization; full Meta and named opaque are not blanket prerequisites |
| Then | Native synchronization/Once and explicit platform authority | Finish actual Runtime dependencies; CORE-PLATFORM-AUTHORITY-001 before extending OS/Runtime IO, preserving FFI grants/effects |
| Then | Structured Runtime verticals, Operation/ExternalCompleter, Select/DrainSet, blocking/suspending sync, Channel and Beacon | Existing containment/ownership matrix; STD-SELECT-N-001 after operations/containment and before its N-source consumer |
| Later, after relevant language and consumer qualification | OPT-GEN-002 verified facts into LLVM, then eligible deeper campaigns | [Dispatch gate](../generated-program-performance-plan.md#opt-gen-002--verified-facts-lifetimes-and-branch-evidence); not the immediate successor to OPT-GEN-001. Qualified generic/opaque/import contracts, representative production consumers and measured opportunities; include relevant Meta/derive or Runtime consumers before optimizing their paths |
| At their consumers | Named static opaque storage, Pool/Handle, Clone derivation and remaining Foundation/advanced breadth | CORE-NAMED-OPAQUE-001 after static opaque results/N2 and before stored hidden adapters; STD-POOL-001 after contiguous disjoint/partition support and before graph/ECS breadth; CORE-CLONE-BACKING-001's rebase-or-reject derive gate before Clone generation. Foundation polish and nominal arithmetic remain consumer-led |

OPT-GEN-001 is the bounded ordinary LLVM optimized-build and measurement
slice described by the canonical performance plan; first-party generic
specialization remains a separate language capability and is not implemented
by this milestone.

The owner's performance review is reconciled in the
[claim-by-claim assessment](fable-performance-reassessment-2026-09-16.md) and
[generated-program optimization plan](../generated-program-performance-plan.md).
The ambition is leading measured performance with unchanged safe semantics,
not unmeasured universal superiority. Preserve S14, then finish S15 numeric/flags before ranges. Then deliver only bounded OPT-GEN-001: a correct
ordinary optimized build, its unoptimized baseline and honest measurements.
Return immediately to language completion and eligible product work. Ranges
are a scheduling/corpus milestone, not a prerequisite of LLVM passes.

Generic/static-opaque completion, sealed/hidden representations, package
contracts and staged const/Meta/derive take priority over substantial
Buk-specific optimization. Follow their actual dependencies and qualify real
consumers; this is neither a claim that the language is nearly finished nor a
single language-completion megaslice. Ready Runtime work need not wait for all
Meta. After OPT-GEN-001, qualify affected new feature behavior under both
admitted optimized and unoptimized profiles through the existing focused
acceptance matrix, reusing unchanged evidence rather than doubling every tower.

OPT-GEN-002 no longer follows OPT-GEN-001 automatically. Dispatch it after the
relevant generic/opaque/import contracts and production consumers are qualified,
including staged Meta/derive or Runtime paths where affected. Correct lowering,
layout and lifetime facts required for a feature remain part of that feature;
only the extra optimization campaign is deferred.

Deeper OPT-GEN-003–008 campaigns cover bounded checks, measured ABI choices,
fusion/storage, byte/text vectors, whole-program optimization and Runtime/tail
consumers. Dispatch each substantial publication when its named workload and
proof/ABI/artifact/Runtime prerequisites exist; do not batch them into one
megaslice or wait indefinitely for unspecified pressure. Source-free trust gates
precede optimizer companions/ThinLTO; Runtime correctness precedes frame
coalescing. Native unwind, error registers and TBAA are measured candidates;
`tail`/`checkfree`/new hint syntax are not ratified language additions. The
separate part-by-part Std modernization plan remains deferred as directed.

The owner's [development-throughput plan](development-throughput-plan.md)
and [acceptance](perf-dev-001-acceptance.md) record the measured Windows native
gains. This is bounded D09 compiler-feedback work, not generated-code
SIMD/LTO/PGO or every future incremental feature. S12 is published; retain its
name-first source standard in all later slices.

S12 is the dedicated name-first migration; its [scope and acceptance](name-first-declarations-plan.md)
and [S12 receipt inventory](s12-name-first-acceptance.md) supersede the earlier
S12 callable/resource assignment. That work moves intact to
a fresh S13 task. Do not combine both publications or rewrite S11 mid-slice. Later
publication labels are assigned at dispatch from this order, not invented as
parallel active goals. Pull a reproduced minimal complete correctness dependency
before its consumer. Separate substantial vertical publications remain separate
even when grouped in one table row; never bundle all Runtime completion into one
megaslice or publish every internal helper.

N8/N11/N12 documentation/author-standard corrections apply now without feature
promotion. N4's exact backing rule constrains the first affected S13 consumers;
its Meta/derive reconstruction work remains a later gate. N5/N6 share the
existing split proof and require no derived-Clone or parallel-runtime dependency.
Complete ChunksMut/Windows with actual range consumers; SplitMut needs its
predicate/failure contract. A stopped or external worker alone is not proof of
completion; resumed Luna dispatch still requires the verified handoff above.

Restricted-if D03 keeps the unfamiliar-reader/time/error gate; dogfood examples
do not satisfy it. Prepare that comparison with the control work, and continue
independently eligible lanes while human evidence is unavailable. General
const/meta/derive, typed JSON/Smart FFI, temporal/globalization, SIMD and measured
optimization retain their actual dependencies. Query bounds move before the
specific traversal/import consumer needing them; unrelated full-editor or
optimization breadth does not block sequential product delivery.

No automatic cleanup tier, unique-cleanup resource default, mandatory export
annotation stack, local using declaration, Operation.Map, WithCapacity alias or
general call overload search enters this order.

