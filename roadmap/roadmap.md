# Buk Roadmap

CORE-ARCH-001 follows the [parallel execution plan](compiler-modularization/parallel-execution-plan.md).
The user authorizes private implementation workers under ignored
`.buk/parallel-refactor/`; root remains the sole tracked integration writer
and harness publisher. R02–R11 ordering governs integration and qualification,
while independent private implementation may overlap. Formal reviewers remain
independent and read-only. Group coherent owner migrations before focused checks;
retain exactly the A/B/C publication gates and keep supervision off.

## Remaining execution schedule — 9 September 2026

Exactly three large implementation/publication batches govern this refactor. A and B are published; C remains. This supersedes
all older per-sub-slice schedules and publication-checkpoint suggestions below;
historical receipts remain evidence for their actual published trees.

- **A — Frontend and HIR:** preserve the uncommitted AtomicBinding work; complete
  all remaining R02 families, direct declaration demands, prepared body/initializer
  runners, summaries and Binding orchestration; delete BodyBindingServices. Close
  R02 before R03 schema/facts/lowering/normalization, independent verifiers and
  opaque VerifiedHir admission. Include these scheduling edits in A.
- **B — MIR, projection and compiler services:** R04 raw workers/materialization/
  borrow, R05 verification and opaque admission, R06 projection identity/source
  graph/bundle/trust/capsule/rehydration, then R07 imported adapters and host services.
- **C — Codegen, LLVM and final settlement:** R08 layout/ABI/runtime/link planning
  and native input admission; R09 LLVM module/function decomposition; R10 removal
  of backend semantic recovery with producer/verifier/consumer changes together;
  R11 all architecture/documentation obligations, empty header ratchet and current
  subset qualification. Publish, then stop without deferred feature work.

R00/R01 and R02a1/R02a2 are closed. R02–R11 are internal architecture milestones,
not individual release units. Work directly in the saved F:\Buk checkout with one
writer. Never reset, clean, autostash or replay applied extraction scripts.
Implement the WHOLE batch, then obtain at least three independent read-only reports
collectively covering required correctness/architecture/evidence/ergonomics and
maintainer-documentation lenses. Fix confirmed findings; obtain only targeted
rereview. Run one matching terminal S3 with actual triggered obligations, commit
and non-force push through the existing harness, then continue to the next batch.
No routine preview review, full-suite/verifier/native tower, S3, commit or push per
helper, file, owner or stage. Builds and focused existing regressions maintain
buildability internally; full towers belong at the batch terminal gate. Repair
failed checks; never skip or relabel them. Do not alter executable harness validation
semantics to reduce cycles. No LOC/time/token threshold creates another batch.
### Current Batch C milestone

Batch A (R02/R03) published as `a907fb78c3b71cf4ee3ee3fc7362f715e3b20109` after
three independent clear final reports and matching semantic-core S3: 2059 full-suite,
157 HIR, 221 MIR and 30 LLVM tests passed with zero skips; native exit 42.
Batch B (R04-R07) published as `e7132311cbb70f14993937644cd9f361a41e02ed` after
three independent clear rereviews and matching semantic-core S3: 2065 full-suite,
161 HIR, 227 MIR and 30 LLVM tests passed with zero skips; native exit 42.
Batch C's Codegen/LLVM owners and physical admission contracts are integrated.
The solution builds cleanly; architecture and its mutation self-tests pass.
Whole-C independent reviews, terminal S3 and publication remain required.
See the final integration evidence in the compiler-modularization C qualification
record. No deferred feature is admitted; stop after C publishes.

### Historical Batch A internal implementation progress

MemberBinding also owns pair-guarded cleanup matching, generic owner candidate
inference and explicit-argument completion, partial static selection, lazy owned-header
index construction and opaque/erased packing checks. Driver-owned declaration, cache,
application and resource-demand sequencing remains in place.

MemberBinding now owns direct failure conversion selection over existing interface,
conformance and signature facts. Identity skips candidate scans; explicit conformance
methods suppress inherent fallback before contract filtering; local/imported candidates
retain order and identity deduplication. Build and 243 focused semantic/failure tests
passed with zero skips; repository truth passed. This is internal Batch A progress.


AtomicBinding is preserved from the handoff. PatternBinding now owns scalar,
tuple, product and case shape admission plus ordered child facts and binding
presence. The driver retains declaration/view demands and eager child recursion;
pattern ownership completion remains to move. ExpressionInference owns the
existing selected-function contextual inference and open-generic containment,
using live catalog/application facts and caller-adopted constructor identity
advances. No whole-call inference feature is added. Builds passed with zero
warnings/errors; 26 pattern/tuple and 237 HKT/inference/closure regressions passed
with zero skips. These are focused internal checks, not whole-batch clearance.
R02 and R03 remain incomplete; no Batch A review/S3/publication has run.
ArgumentBinding now owns selected-call label/role layout, local passing checks,
scoped/Copy/field-owner demand facts, successful pass/retirement construction and
the private per-call access table with overlap and implicit-candidate selection.
ConstructionBinding owns known sum/product admission and completion, tuple shape
checks and fixed-array/repeat admission and completion. The driver retains all
ordered value, declaration, Copy, transfer and identity demands. The combined
change builds with zero warnings/errors; 472 existing semantic foundation,
MustDrop, resource construction and contextual callback regressions passed with
zero skips. This is internal Batch A evidence, not terminal clearance.
PlaceBinding now owns shared local/field mutability and Look-root facts,
whole-owner field preparation, view-field traversal facts, Copy-view construction,
fixed-array index admission and typed field/index construction. PatternBinding
also owns owner-child preparation, cleanup eligibility and pending owner/parameter
exit facts and diagnostics. The driver retains ordered declaration and Copy
queries, including unconditional cleanup demand for owner-pattern leaves.
Builds and truth checks passed; 431 place/memory/ownership regressions and then
141 pattern/MustDrop regressions passed with zero skips. These remain internal
Batch A checks; source-level checked method families and the larger body/HIR
closure are still open.
FailureBinding now owns Result shape completion, failure-local transfer/disarm,
consuming Result retirement, failure/catch/attempt/try expression construction and
CAN001 forwarding-catch recognition. BodyState owns catch-local registration and
availability/cleanup joins. The driver preserves declaration/Copy/conversion
queries, ownership-consistency demand order and ID allocation. The combined
build and truth check passed; 414 focused resource, failure, ownership and
forwarding-diagnostic tests passed with zero skips. Remaining source failure
admission and selected conversion/member work stay open within Batch A.


This document owns live implementation order. Capability states/evidence remain
in [project state](../status/project-state.json) and the existing ledgers. The
product plan groups themes; it is not a competing execution schedule.

## Current execution order — amended 2026-09-08

Inspected clean origin/main: `b53f2ebc5b5e53ed1afef57ead526a8e9847bf3f`.
[The refactor handoff reconciliation](compiler-modularization/reconciliation.md)
records the published named-extents slice, current source delta and retained evidence.
**CORE-ARCH-001 is now first:** execute [the compiler modularization plan](compiler-modularization/plan.md)
R00–R11, including maintainer documentation, then stop for the owner’s feature-goal discussion.
Constants/indexing are unfinished and are not prerequisites for this refactor.
[The earlier 52634454 reconciliation](strategic-reconciliation-52634454.md) records the
published const/policy sequence, verified receipt artifacts, 331 fresh focused
tests and four reproduced defects. Its repair acceptance supplements the
[original outcome acceptance](strategic-reconciliation-6bf09679.md) and
[final-source compiler and Stdlib plan](stdlib-modernization-plan.md).

The owner's [composition amendments](abstraction-composition-plan.md) preserve
the active const slice and independent IO outcomes, insert bounded conformance
fulfillment before conversion/callable work, and migrate consuming From before
numeric breadth and final Std cleanup. They have landed as accepted design;
their unfinished compiler/API implementation remains in the order below.
The accepted [expression-local inference amendment](expression-local-inference-plan.md)
adds whole-call/contextual output and selected-constructor completion to group 1,
then delayed integer defaulting between conversion protocol and numeric breadth
in group 3. All four confirmed repair groups have now published; do not repeat them. Design acceptance
does not promote machine capability state or implementation evidence.

The latest published **semantic-generics-interfaces** checkpoint (`b53f2ebc`)
passed **2,038 tests, 148 HIR, 221 MIR, 30 LLVM and Windows native exit 42**, zero
skips. Receipt, TRX and review hashes were independently checked. This remains
bounded evidence; numeric policy retains 518 violations and only 5/38 target
qualifications in report mode. The refactor preserves these open obligations.

**Completed:** prior baseline/resource/explanation and clean-sync acceptance;
CORE-SAFETY-001's branch-local MustDrop (`b4976dc`) and plain whole Change-store
retention (`26140de7`); closure admission/context/collector repair (`0ea71e27`);
bounded generic inherent conformances and scoped prerequisites (`6bf09679`).
The returned-borrow/store repair (`873d01ad`), startup ownership (`d502cb8a`)
and scoped implication (`1a7efff2`) also published. Do not replay them. The later native close-authority repair (`a80fbf0`) is also published.

### Active refactor program

The [saved executor goal](autonomous-product-execution-goal.md) covers one
comprehensive architecture program with exactly three remaining publication batches above:
R00 enforcement → R01 semantic kernel/declaration completion → R02 body/summaries
→ R03 HIR → R04 raw MIR/borrow → R05 MIR admission → R06 projection/trust
→ R07 imports/host → R08 Codegen plans → R09 LLVM state/families
→ R10 native ownership closure → R11 qualification/documentation closure.
The plan specifies exact moves, dependencies, deletion, profiles and acceptance.
R00 enforcement published as `888bf8e44ea1f43fefba3a5a37632b207f18caa9` after
three independent clear reviews and foundation S3. R01a shared source/import
catalog and normalization published as `71ed381038e44b28e5e775b4bb61747214d51d3e`
after three clear reviews and matching S3. R01b1 declaration admission/completion state published `69ca1f33` after three clear
reviews, inventory-path rereview and matching S3 (2039 full-suite tests, zero skips).
R01b2 constant/interface/signature preparation published `6a864bc2` after three clear
reviews and matching S3 (2039 full-suite tests, zero skips). R01b3 header and
declaration-contract preparation published `e673d69b` after three reviews, an owner-ledger
repair/rereview and matching S3. R01b4 conformance/alias/type-name preparation published
`6359dd4a` after three clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b5 type contract and constraint preparation published `d90d6750` after three clear
reviews and matching S3 (2039 full-suite tests, zero skips).
R01b6 materialization and relation-path preparation published `ad9cc1cd` after three
reviews, prescribed-owner repair/rereview and matching S3 (2039 full-suite tests, zero skips).
R01b7 function-application preparation published `cca2334e` after three clear reviews
and matching S3 (2039 full-suite tests, zero skips).
R01b8 default-witness and cleanup-contract preparation published `c849f0df` after three clear
reviews and matching S3 (2039 full-suite tests, zero skips).
R01b9 imported-header preparation published `6bb07fb6` after three reviews,
banner/formatting repair and rereview, and matching S3 (2039 tests, zero skips).
R01b10 type-obligation preparation published `7cd893aa` after three clear reviews
and matching S3 (2039 full-suite tests, zero skips).
R01b11 conformance-pattern preparation published `b1e52c64` after three clear reviews
and matching S3 (2039 full-suite tests, zero skips).
R01b12 conformance-parent validation published `7f65ecde` after three clear reviews
and matching S3 (2039 full-suite tests, zero skips).
R01b13 attribute and trusted-contract validation published `b6e36a33` after three
clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b14 final type checks published `49faaf47` after three clear reviews and
matching S3 (2039 full-suite tests, zero skips).
R01b15 signature storage and C-export checks published `58fff0b4` after three
clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b16 concrete containment state published `a0e8b13a` after three clear reviews
and matching S3 (2039 full-suite tests, zero skips).
R01b17 generative graph and contract checks published `51cdb8ed` after three clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b18 cleanup indexes and disposition-copy facts published `937b03c2` after three clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b19 signature and live declaration facts published `acbd66f4` after three clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b20 function-application admission facts published `8964a458` after three clear reviews and matching S3 (2039 full-suite tests, zero skips).
R01b21 source type requests and crossing facts published `f13938a7` after three clear reviews and matching S3 (2039 full-suite tests, zero skips). R01b22 source registration ownership published `92bc2c70` after three clear reviews and matching S3 (2039 full-suite tests, zero skips). R01c concrete declaration completion published `49c5701d6d9cb3dba30028ed4c7ee3251736e1ed` after three clear reviews and matching S3 (2039 full-suite tests, zero skips), closing R01. R02a1 body state and finite flow facts published `67091e5a` after three clear reviews and matching semantic-core S3 (2039 full-suite tests, zero skips). R02a2 typed numeric expression ownership published `ee9c9431a75c2079954b2d01a7083077afd86851` after three clear reviews and matching semantic-core S3 (2039 full-suite tests, zero skips). At that earlier checkpoint R02a3 atomic source admission was active;
R02–R11 were then open. The current Batch A milestone above supersedes that implementation status. No product capability is promoted.

### Deferred product groups after the refactor

These groups preserve their accepted relative order for the next goal discussion.
The four REC-5263 repairs and bounded named extents already published. Resume only
unfinished acceptance; do not replay completed constituents.

| Slice | Existing roadmap outcomes | Observable result |
| --- | --- | --- |
| 1. Ordinary source foundations | CORE-CONST-001 → CORE-INDEX-001 → CORE-INFERENCE-001 A → B | Named capacities and checked indices, then whole-call/ready-callback context, selected nominal construction and anchored matches work through one local inference path. |
| 2. End-to-end synchronous streaming IO | CORE-IO-002 → CORE-IO-003 | Writer/WriteAll and caller-buffer Copy connect real files to Output with correct short operations, partial effects and owned failures. |
| 3. Interface fulfillment and numeric coherence | CORE-CONFORMANCE-001 → CORE-NUMERIC-001 A → CORE-INFERENCE-002 → CORE-NUMERIC-001 B | Predictable nominal selection, consuming From/implicit eligibility, exact anchored integer defaulting, then the finite conversion/native matrix. |
| 4. Direct callable contracts and ergonomics | CORE-CLOSURE-002 | Expected callable context composes through ordinary source; structured Thread boundaries use selected Discharge directly and eliminate displaced aliases/adapters/namespace carriers. |
| 5. Explicit storage and complete Std modernization | CORE-STORAGE-001 → CORE-SCRATCH-001 → STD-MODERN-001 | Honest allocation/footprint contracts, explicit bounded Scratch, then a complete source/API sweep and strict whole-Std integration. |

These are product-sized groups, not five mandatory giant commits or five new
capability IDs. Each constituent is still a complete reviewed, validated,
committed and pushed vertical publication. A later feature goal will select these groups after refactor review. The current
saved goal stops at R11; the longstanding complete-modernization requirement
remains accepted for subsequent feature work.

Complete CONST and INDEX before shared local inference, then IO can use the
ordinary source forms without typed staging locals. CORE-INFERENCE-001 A supplies
one context/callback mechanism; B reuses it for selected nominal constructors and
match anchors. Preserve existing literal commitments in these constituents:
retargeting earlier literals from later concrete evidence belongs to the explicit
CORE-INFERENCE-002 amendment. Its placement after consuming From settles the
conversion contract first, while preceding the numeric matrix avoids migrating
that matrix and its consumers against an immediately obsolete defaulting rule.
The prerequisite native-handle and reproduced const/index repairs are complete. Existing
IO can use explicit conformance and side-specific failure handling; full defaults
and consuming From are not artificial prerequisites for slice 2. The public
conformance/conversion contract settles before callable and final Std clearance.
Modernize affected Std and consumers in each slice; the exhaustive sweep belongs
after all prerequisite capabilities in slice 5.

### Constituent outcomes and publication profiles

| Order | Slice | Concrete outcome and gate |
| --- | --- | --- |
| 1 | **CORE-BORROW-002** — returned and stored backing | [Bounded implementation and evidence](core-borrow-002.md): incoming origins and callback exits are checked independently of returned relations; pure echo, independent updates and exact last use remain valid. Both MIR admission phases and Windows source-deleted generic Reader consumers are covered. Published `873d01ad` through the semantic-panic-trap receipt. |
| 2 | **CORE-PROCESS-001** — startup and process ownership | [Published child release and startup ownership](core-process-001.md). Startup d502cb8a passed reviewed stdlib-core S3 (1609 tests, 108 HIR, 205 MIR, 30 LLVM, native exit 42); Windows/Linux argument and source-deleted consumer evidence remains bounded to the recorded cases. Existing Sys/Platform/entry owners; native/FFI/projection lanes apply. |
| 3 | **CORE-GENERICS-002** — implied prerequisites | [Published scoped implication](core-generics-002.md), 1a7efff2: exact substitution, bounded cycles, scope/cache isolation and source-deleted adapter parity; reviewed semantic-generics-interfaces S3 passed 1629 tests, 110 HIR, 207 MIR, 30 LLVM and native exit 42. |
| 4a | **Priority repairs** — native handle authority | **CORE-NATIVE-HANDLE-001**: [implemented unsafe Change and consuming Platform repair](core-native-handle-001.md), including Linux reaping authority. Both-source and imported authority checks, Windows exact lifecycle traces and bounded Linux native consumers; published `a80fbf0` through its matching stdlib-core receipt. [REC-5263-01](strategic-reconciliation-52634454.md#rec-5263-01--p1-native-close-functions-destroy-borrowed-handles). |
| 4b | **Priority repairs** — const and index admission | [Report-output protection](core-const-output-protection.md) and [associated lexical scope](core-const-initializer-scope.md) and [CORE-INDEX-001 type/place admission](core-index-admission.md) are published (`bc23236`, `510e3fce`, `9966a177`). Use bounded owner-specific publications and existing profiles; [REC-5263-02 through 04](strategic-reconciliation-52634454.md). These checkpoints do not finish the broader const/index outcomes. |
| 4c | **CORE-CONST-001** — remaining static positions | [Published scalar/policy checkpoint](core-const-001.md). [Named extents and declaration completion](core-const-type-extents.md) published `b53f2ebc`. After the refactor, finish remaining required static positions and full const acceptance. Extend the existing evaluator/checker; new literal-free Std APIs and the final sweep depend on this outcome; semantic-generics-interfaces with triggered lanes. |
| 5 | **CORE-INDEX-001** — ordinary index expressions | Complete expression/place binding, evaluation order, checked access and cleanup across both existing paths; semantic-panic-trap. |
| 5a | **CORE-INFERENCE-001 A** — whole-call and callback context | [Shared expected-flow and ready-callback equations](expression-local-inference-plan.md#core-inference-001-a-one-local-context-and-callback-path): any mapped argument may supply type evidence; preserve runtime/ownership order, native errors, normalized source-free contracts, limits and current literal commitments; semantic-generics-interfaces with triggered lanes. |
| 5b | **CORE-INFERENCE-001 B** — selected construction and match anchors | Reuse A for known nominal products/cases/factories and exact explicit arm anchors. No global case/associated search or policy inference; same owner/profile. Both A and B are required. |
| 6 | **CORE-IO-002** — Writer and WriteAll | Shared byte Writer/WriteAll plus the existing Output byte sink. Prove short writes, no progress, overcount Panic, empty input, partial effects, owned errors and actual output. No wrapper family or hidden buffer; stdlib-core. |
| 7 | **CORE-IO-003** — caller-buffer Copy | Shared Reader-to-Writer Copy, one successful chunk drained before the next read, exact success count and honest side-specific failures. Real File-to-Output binary consumer, source-deleted parity and bounded caller buffer; stdlib-core. |
| 8 | **CORE-CONFORMANCE-001** — fulfillment and dispatch evolution | Explicit > exact compatible inherent > default; mismatches diagnose; bounded default bodies and producer slot identity/kind plus API diff. [Acceptance](abstraction-composition-plan.md); semantic-generics-interfaces with native/projection. |
| 9a | **CORE-NUMERIC-001 A** — consuming conversion contract | Publish consuming From plus exact implicit eligibility across owned errors/scalars; semantic-generics-interfaces with ownership/Panic/native/FFI/projection as triggered. |
| 9b | **CORE-INFERENCE-002** — delayed integer defaulting | [Exact local anchors before i32 defaults](expression-local-inference-plan.md#core-inference-002-delayed-integer-defaulting), including checked intermediate width and runtime Panic versus required-const overflow. Fixed typed values never retype; no widening or float admission; semantic-generics-interfaces with triggered lanes. |
| 9c | **CORE-NUMERIC-001 B** — finite numeric/native coherence | Complete the integer exact/checked/truncating matrix, nominal parity and native bridges after final literal typing. Parts A and B remain required for CORE-NUMERIC-001; same profile with triggered lanes. |
| 10 | **CORE-CLOSURE-002** — direct callable contracts | Settle scope/outer authority, direct Discharge and module ownership; reuse CORE-INFERENCE-001 for full alias/return/generic-context integration at this boundary. Owned/advanced erasure has its later consumer gate; advanced-concurrency for Thread. |
| 11 | **CORE-STORAGE-001** — allocation and native footprint | Define inline/noalloc/stack-exhaustion and Offset contracts, provide footprint explanations and bounded temporary reuse; semantic-panic-trap plus triggered lanes. |
| 12 | **CORE-SCRATCH-001** — explicit lexical storage | Constant capacity with named explicit allocator, precise alignment/reclaim and cleanup, no escape/suspension/fallback; semantic-storage-reclaim plus triggered lanes. |
| 13 | **STD-MODERN-001** — entire implemented Stdlib | Dependency-ordered reviewed package batches, all manifests/source roots/target variants, role-named constants for every numeric use, zero strict numeric violations and unresolved standards findings, then integration closure; stdlib-core with appropriate runtime/native/FFI batch gates. |

The reproduced native-handle P1 and the bounded const/index repairs precede
new consumers. The historical process row covers two
finite obligations of the existing process boundary; it does not admit a new
process orchestration subsystem. The original IO outcomes do not require full Runtime,
all closure inference, or all conditional-conformance shapes. A genuine new
correctness prerequisite belongs before its dependent outcome, never behind a
waiver or ceremonial source workaround. In particular, pull a minimal complete
const or conversion prerequisite forward when an urgent Std repair needs it;
do not add forbidden numeric literals or defer a P1 repair for unrelated const
breadth. Preserve named outcomes if a necessary
complete sub-publication is split out; do not count extra commits as extra
completed product outcomes.

Select from live evidence. If a row has already been published, verify and reuse
its acceptance instead of repeating it. If a platform is unavailable, retain the
missing target evidence and finish independently eligible host work. A failed
available check is a defect to repair, not unavailable evidence. Never mark the
authorized program complete while one of its outcomes lacks its required gate.

### After the deferred feature program

The current refactor goal stops at R11. Once later feature work completes the
modernization/integration boundary, the following accepted sequence remains.
Continue in this order when subsequently authorized: lossless native Path/OsString constructors
and allocation-free AsView; writable files with consuming Finish and file-to-file
Copy; minimal Copy-item Iterator materialization, then **ITER-ERROR-001**'s
complete Map/Collect target-error experiment, then resource/lending support.
The experiment must settle its paired-program/admission gate before widening
task 2.4; it does not block the earlier implemented-Std sweep.
Existing tasks 2.1–2.5 own their semantics. Paths and algorithmic IO have independent
prerequisites; full closure completion is required only where actually exercised.

Source-free artifact/trust/import and fresh-process upgrade qualification follow
stable public identity and actual bounded decoding/authentication. Missing
CORE-QUERY-001 bounds move immediately before a consumer that needs them; measured
optimization and full editor tooling do not block unrelated sequential work.
Then complete native synchronization/Once, structured Runtime, Channel and Beacon
in the accepted concurrency order. **CORE-ERASURE-001** from
[the composition plan](abstraction-composition-plan.md) gates the first owned
stored-callable or advanced erased-interface consumer. Deliver the complete
Direct/storage, associated/lending or Suspending sub-slice that the consumer
actually needs before that consumer; do not block unrelated work on full
erasure/runtime breadth. Keep Linux qualification explicit.

Restricted-if still requires human evidence. Remaining const breadth and From
derive reuse CORE-CONST-001's same evaluator; typed JSON/meta/Smart FFI, advanced
breadth and independent
product qualification retain their frozen dependencies. No absent human cohort
or future runtime feature blocks an unrelated authorized slice.

### Principal closure lane

The bounded repair published in `0ea71e27` is complete within its inventory.
The new generic/borrow findings do not reopen the closure freeze. Broader
pre-entry cleanup, retained crossing and the full matrix remain open.

The [bounded slice inventory](core-closure-001.md) records current implementation
and evidence separately from the full freeze acceptance matrix.

The [freeze](principal-closure-authority-inference-freeze.md) owns semantics;
`Syntax.fs`, `Binding.fs` and existing HIR/MIR/projection/explanation owners own
implementation. Do not merely remove SEM015. Preserve omission versus explicit
`[]`; infer omitted parameter authority from the expected contract, not from a
new global search. Check explicit-mode conflicts and free variables under `[]`.

Infer one normalized capture result through nested closures and projected places
as well as bare locals. Cover field/index mutation and transfer, mutability,
repeatability, capture-time retirement, cleanup and borrowed escape/crossing.
Use existing explicit-capture transitions. No inferred Copy/Clone/Retain/Shared
or stronger ownership solely to satisfy escape is admitted. Explicit `[copy x]`
requires proven Copy and must observably snapshot mutable x; `copy` remains an
ordinary identifier outside its contextual capture role.

Use actual OwnedArray initializer and SmallList.Drain callbacks as native
acceptance; migrate only when the new spelling is executable. Equivalent
explicit/inferred forms must agree in normalized IR, projected generic capsules,
public hashes and native behavior. Explanations expose the real demand origin;
canonical fixes preserve deliberate pinning. Use `semantic-panic-trap` with
required projection/borrow/native lanes; add actual concurrency execution when
claiming concurrency acceptance. A sequential closure slice need not wait for
unfinished runtime APIs, but Beacon requires the full relevant closure matrix.

### Product lanes and work-budget dependencies

Paths/short IO/direct output first use existing public packages and native FFI;
exercise native-string preservation, embedded NUL rejection, owner/view lifetime,
short reads/writes, EOF/zero progress, meaningful finalization and failure cleanup.
Rift's fixed Boolean JSON output can use existing Output.Write/WriteBoolean;
full typed Json.Write/Deserialize and a const evaluator are not prerequisites.
Lazy Copy adapters then materialize via the one `.Collect(...)` boundary and
forwarded StorageDestination. Resource/lending materialization follows with
partial target/residual ownership and invalidation evidence. No second Iterator,
hidden cloning, spill, allocator fallback or recursive resource cleanup.

Each artifact/distribution slice uses the existing resolver, projection writer,
authentication and compiler process routes. Require persisted explicit trust,
finite decode/input limits before allocations, missing/stale/malformed artifact
refusals, and fresh-process native/generic/borrowing consumers after source removal.
Same-process deletion evidence is reusable but insufficient for this boundary.

[The query inventory](core-query-001.md) remains partial. Finish specific missing
MirAsync, recursive-value, authentication/decoding and LLVM checkpoints as a
consumer requires them; callbacks at entry alone do not bound traversal. Preserve
typed capacity/cancellation, sticky failure, exact-bound/one-less tests, midpoint
cancellation and no successful partial cache publication. Record measurement
units precisely; visited checkpoints are not a latency or total allocation bound.
Only then optimize measured dependency/cutoff/retention costs on real workloads.
Keep one query engine and no default unbounded alternate route for accepted
request APIs. Public/library changes still require source-free identity evidence.

### Concurrency continuation

[The completion inventory](advanced-concurrency-production-completion-plan.md)
retains all obligations. Reuse Thread's published native work. Finish native
Mutex/RwLock/Once storage, Discharge, Look access, poison and retry first where
they are runtime dependencies. Then deliver bounded RuntimeHost/Scope/Child
containment and outcome/discharge, real Operation/ExternalCompleter completion,
Select/DrainSet loser ownership, required BlockingExecutor behavior and suspending
sync in their actual dependency order. These are separate vertical publications.

Channel must reach its frozen Runtime[C] + Discharge[T] + tuple-return surface
and real bounded waiters, cancellation/drain and exactly-once ownership outcomes
before Beacon qualifies it. Ordinary wrappers return semantic values through
explicit await; split-phase primitives remain for their unique capability.
Supervisor/ServiceHandle and other inventoried breadth remain open until proved.
Native success, typed failure, Panic containment, cancellation, source-free
consumers and supported Windows/Linux execution are required where triggered.

### Compiler rewrite boundaries

Rewrite only a shared path whose contract fails or whose measured cost breaks
its budget. Preserve the completed expression/operator invariants. The current
queue directs repairs through ownership admission/cleanup, closure normalization,
projection identities, diagnostic/service transactions and query work/lifetimes
as each acceptance boundary requires. Backend consumes verified order, exits,
layout and runtime plans; it never rediscovers semantics from names or shapes.
Follow every caller and sibling producer/consumer before changing representation.
Replace the owner atomically and remove the displaced path and its tests/shims.
Keep the existing assemblies and phase-typed IR. File size alone does not justify
a parser/binder/MIR/backend restart, a file-splitting project or a second cache.

Acceptance combines independently specified values/event traces, hostile
verifiers, source-free contracts and focused target execution. Differential
parity alone can preserve the same bug twice. Each slice publishes its bounded
evidence; later work never waits for one final megaslice commit.

## Publication history (not the current queue)

`CORE-EXPR-001` was published as `0f63ffa83f5d226d0d4b54598b33027e709a8111`
under `semantic-panic-trap`, with three clear independent reviews and 791 passing
Windows tests plus the profile's HIR/MIR/LLVM and native smoke lanes.
The existing Binding/HIR, MIR and LLVM owners preserve source-order operand
values, generic Copy snapshots and logical borrowing places. AddReserved overflow
enters controlled Panic and discharges its incoming resource before caller cleanup;
ordinary Add evaluates its payload before reservation. Focused Windows x64 native
values/traces, hostile HIR/MIR checks and source-free consumers pass. Fresh resource
prefixes without proven exit disposition are rejected; this is not partial-resource
construction closure.

`CORE-NEG-001` was published as `d9f57bebbcac98e3fdbbd9c791ba34ca83f47c03`
under `semantic-panic-trap`, with three clear independent reviews, 805 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes.
The existing Binding/HIR and MIR owners preserve admitted `i32`/`i64` negation
width, observe Copy views and lower to typed checked subtraction. Direct signed
minimum literals require no arithmetic workaround; positive out-of-range and
below-minimum literals remain rejected. Focused native values, minimum-overflow
LIFO cleanup, unsigned rejection, hostile HIR/MIR and source-free parity pass.
This does not admit new numeric widths or peer inference for unary literals.

`CORE-BOOL-001` was published as `bb6c9a4d6b3f2ae65039df379bf2a2dbef0a8fed`
under `semantic-panic-trap`, with three clear independent reviews, 832 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes.
Canonical not/and/or use the existing syntax, Binding/HIR and projection owners
and ordinary MIR branches. Focused Windows x64 evidence covers Boolean values,
skipped/executed effects, typed failure, Panic and resource transfer, nested `is`
dominance in values/If/While/match conditions, Copy views and source-free parity.
Hostile HIR and source checks reject conditional loss of incoming ownership;
parser budgets and conditional-await plan verification pass. This is not actual
suspension evidence. Unary `!` was removed and first-party sources migrated;
Linux source migration does not establish Linux execution.

`CORE-CMP-001` was published as `301d52054b9d79a13a299776bbfceb52e9dba7f5`
under `semantic-panic-trap`, with three clear independent reviews, 883 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes. Authenticated nominal Eq/Ord
use existing interface calls, with Look ownership, one evaluation per operand,
typed-failure/Panic continuation and canonical Ordering tests. Std.Kernel supplies
ordinary Eq/Ord conformances for the admitted i32/i64/u8/u16/u32/usize/bool subset.
Nullary `.Case` expressions use an exact contextual sum type; no receiver or match
subject inference comes from an unrelated result. Native Boolean ordering places
false before true. The shared control owners repair reproduced If/Match/Catch
incoming-Take joins and omit synthetic exits after all-divergent match arms.

Focused Windows x64 evidence passes 135 comparison/Boolean/ownership tests and
49 projection/native-cleanup/dogfood tests. Source-free consumers use real producer
bundles after producer source deletion. Imported conformance keys survive
reprojection, and emission consumes the canonical projection symbol map; the
independent name/numeric-suffix symbol reconstruction was deleted. Exact authority,
contract, member-owner and symbol checks remain active. This is bounded comparison
parity, not completion of library artifact transport/trust or a fresh compiler
process qualification. Derivation, new numeric widths, payload-case inference,
resource-prefix closure, runtime obligations and the restricted-if human gate
remain separate.

`CORE-RESOURCE-001` implements the bounded SmallList/OwnedArray resource Set
replacement/rejection boundary; its publication profile is `semantic-panic-trap`.
Set returns an independent owner. Collection success disarms the incoming cleanup;
rejection retains it until the returned rejected value transfers that owner.
Binding rejects OwnedArray-valued control without the required provenance, matching
HIR. HIR checks exact two-field rejection metadata before inspecting either field.
Projection retains an exported provider's conformance to an imported interface and
its exact interface declaration; consumer selection uses the projected method binding.

The Windows native fixture `owned collections discharge residual resource payloads`
checks 36 Set combinations (two families, replacement/rejection, fresh/armed/nested
incoming values, normal/typed-failure/Panic exits), two armed Add neighbors, a local
generic policy, and six zero-sized resource cases. Twelve armed Set combinations
also compile, link and execute from real bundles after producer and Std source
deletion; invalid and ambiguous imported policies remain source diagnostics.
Five semantic cases check OwnedArray admission and malformed rejection layouts.
These are bounded same-process source-free results, not fresh-process artifact/trust
qualification or Linux evidence. Explicit Discharge policy remains required.
`CORE-RESOURCE-002`, `CORE-EXPLAIN-001` and `CORE-QUERY-001` were delivered together
in `c16057a`, under the [historical exception](#historical-exception--2026-09-06).
Their inventories retain
implemented behavior, focused evidence and remaining acceptance; they are not
three still-unpublished candidates. **CORE-BASELINE-001** was published as
`b7a07098bcbceae9f5f24a96c64c455b7a9b3e0f` under `semantic-panic-trap`,
with three clear independent reviews, 962 passing tests, zero skips,
57 HIR / 89 MIR / 30 LLVM checks and native exit 42. **HARN-SYNC-001** was
published as `38fba5eece37882fc458754f4375e0582b1b0904`, with three clear
independent reviews and foundation S3. **CORE-RESOURCE-002** acceptance was
published as `652be5f9aa2dc1a03f74a143646eb7b5ac7d182a` with three clear
independent inherited-code reviews, 972 passing tests, zero skips, HIR/MIR/LLVM
lanes (62/89/30) and native exit 42 under `semantic-panic-trap`.
**CORE-EXPLAIN-001** acceptance was published as
`cb523f8d3aad14ce8924045c3ee4565ab1445540` under that profile, with three clear
independent reviews, 977 passing tests, zero skips, HIR/MIR/LLVM lanes (62/89/30)
and native exit 42. **CORE-CLOSURE-001** contextual parameters and capture-set
pinning were published as `08b01bc8c17a454174fed154d4465ef92fad4f95`, with
three independent reviews, 993 tests, zero skips, the same verifier lanes and
native exit 42. Principal Change capture was published as `ea9eb770d07f4d12136bf7d981251e1128906d48`
with three independent reviews, 1010 tests, zero skips, the same verifier lanes
and native exit 42. Principal Take and capture/borrowed-owner preservation were
published as `a88784f5ad1b0b66187eff6c7a2e32af4687c85e` with three independent
reviews, 1044 tests, zero skips, the same verifier lanes and native exit 42.
Explicit Copy snapshots were published as `2c79f674667070b1ac26bb29c697e7339202c943`
with three independent reviews, 1059 tests, zero skips, 67 HIR / 93 MIR / 30 LLVM
checks and native exit 42. Source-linked closure authority explanations were
published as `1ef4e121d9e210374ae41e032e41e18c855ece6b` with three independent
reviews, 1065 tests, zero skips, the same verifier lanes and native exit 42.
The observed 80-term binary closure stack failure was repaired and published as
`c5b08419c8628fa2e27cafcbc25c3d6c5abb4587` with three independent reviews,
1067 tests, zero skips, the same verifier lanes and native exit 42. General binder
recursion and request accounting remain incomplete. Generic scoped callback
composition and principal contextual generic typing were published as
`5507937f0c8e6ed2e7a4e7d4d5034408a2c37b65` with three independent reviews,
1086 tests, zero skips, 71 HIR / 93 MIR / 30 LLVM checks and native exit 42.
Retained Thread.Spawn Copy snapshots and the reached parser-progress and lowered-cleanup
disposition repairs were published as `1174497060108f81034402d0af09ee9331920cbc` with
three independent reviews, 1109 tests, zero skips, 71 HIR / 95 MIR / 30 LLVM checks
and native exit 42. Inferred disjoint scoped-child write acceptance and specific
conflict rejection were published as `6987426ee596673a411f155419886ae73f962ee8` with
three independent reviews, 1114 tests, zero skips, the same verifier lanes and native
exit 42. Nested Take and contextual/explicit Take parameter explanations were published as `08f03cc4a1cc0feaae85ba3a0aa64d49e7cfd5ca` with three independent reviews, 1118 tests, zero skips, the same verifier lanes and native exit 42. Expected-contract block callbacks and reached deferred-ownership/invoked-capture verification paths were published as `80253e4e69d3061c2f06df6b31ff700fa2a6fe75` with three independent reviews, 1164 tests, zero skips, 72 HIR / 100 MIR / 30 LLVM checks and native exit 42. Direct Thread.Spawn block result inference and authenticated stopping owned expressions were published as `796c8924e231615e090d1bd219c5592697f4f864` with three independent reviews, 1198 tests, zero skips, 75 HIR / 100 MIR / 30 LLVM checks and native exit 42. Pre-entry capture cleanup transport, broader generic/source-free crossing and the full freeze matrix stay open.
The [CORE-IO-001 inventory](core-io-001.md) records published b1991708 Rift reporting, dd62ff92 associated-error dispatch and 9c3be17 shared ReadUpTo/Rift short reads, plus bounded ReadExact owned-error transport and its Copy-tuple/failure-exit repairs. Generic inherent-member owner arguments now have bounded implementation and exported-adapter evidence, with publication owned by the matching receipt. Write/copy composition, partial-output acceptance and path/startup lifetime reconciliation stay open.
The const evaluator and runtime remain unfinished.

### Historical exception — 2026-09-06

This delivery contains resource construction, canonical explain/repair and
request-accounting changes to the extent recorded in the three slice inventories
below; full acceptance is not established. The affected-suite run executed 303
tests, all passed with zero skipped
(`.buk/test-results/d7aff110d4f645dd991adfe61cfd69af`).

The author and maintainer explicitly waived the unavailable correctness review
and authorized commit/push on 2026-09-06. The same reviewer repeatedly stopped
with a platform content-policy notice; this waiver is not reviewer clearance.
Architecture and product findings were fixed and received targeted review.
The candidate was reconciled by fast-forward and a local rebase onto `origin/main` at `30e60a8`.
Publication uses this explicit maintainer exception to the normal review/receipt
route; no successful product S3 or S3 receipt is claimed. The repository harness
and its default requirements remain unchanged. Earlier hold statements in slice
chronologies describe the status before this exception.

Reconciled-candidate S1 failed: 945 tests executed, 942 passed, three failed,
zero skipped (`.buk/test-results/46e3fdcb31524fa1ad1ae6f507c3abcd`). Release build
had zero warnings/errors; doctor, truth, harness self-tests and format checks
passed. Later S1 architecture/diff steps did not execute after test failure.
The maintainer also explicitly authorized proceeding despite blocking checks;
these failures were recorded without disabling or relabeling them. The later
CORE-BASELINE-001 repair and fresh evidence are recorded in the publication
history above. That historical failing run contained:

- `BackendTests.aggregate layouts reject admitted-range overflow`: expected
  ABI008, received ABI011.
- `MustDropUseTests.conditional and argument-order failure cannot strand Take`:
  one source case was admitted where the test expected rejection.
- `NativeTests.owned collections reclaim nested storage owners`: source 3 failed
  consumer verification with MIR046 (owned invoke result lacks an immediate
  disposition).

See [resource acceptance](core-resource-002.md), [explanation delivery](core-explain-001.md)
and [query accounting](core-query-001.md) for implementation, evidence and remaining
work. Query coverage is still partial across async preparation, recursive value
depth, imported authentication/decoding and LLVM; deferred work remains deferred.

## Phase 0 — design freeze

Freeze callable and pattern grammar, Panic continuation, StorageReclaim,
captured capability representation, fallible-Take disposition, the finite
boundary relation algebra and associated relation descriptors, stable keys,
the logical `.bki` bundle and trust law, Select/DrainSet, `Discharge[T]`, body
execution ceilings, interface boundary forms, scratch spelling, native `[T; N]`
fixed-array syntax/identity plus the SmallList/OwnedArray/List contiguous-family
split, and delivery dependencies. This corpus is the Phase 0 artifact.

The post-Phase-5 normal-source amendment is additionally design-cemented in
[Normal-Source Ergonomics](../language/source-ergonomics.md). It preserves all
semantic power while replacing allocator-specific lexical `using` with a
StorageDestination parameter role, adding finite common relation presentations,
sealed exact Iterator conformance inference, principal local generic application
inference, and an explicit Normal-Buk/AI canonical source doctrine. Phase 5 and
the mandatory Phase 5R gate below are completed historical checkpoints; the
current execution order above governs new work.

## Phase 1 — native spine

Compile a real minimal executable package from `buk.toml` and `src/main.buk`.
The source declares `module Main;` and
`export func Main(): i32 { return 42; }`. It travels through the one package,
source, lossless-syntax, binding, HIR, five-state MIR, ABI, LLVMSharp, object,
link, and run path on one host target. Unsupported manifest/source breadth
diagnoses; no file-to-LLVM shortcut exists. Queries and diagnostics are active.
Identity-like MIR transitions do no fake work.

## Phase 2 — semantic core

Deliver structs/enums/unions, patterns/control, ordinary generics, interfaces,
associated types, nominal conformance, Look/Change/Take, Copy, typed failure,
Panic/Trap, StorageReclaim, Allocator and `in:`/`into:`, MustDrop/use/defer, and
fallible-Take disposition.

Validated: ordinary functions/control, the closed algebraic core,
ordinary generics and named static interfaces, Look/Change/Take with structural
Copy and move retirement, typed failure as a distinct control edge with ordinary
Result data, Panic/Trap as separate fatal continuations, and allocation
destination routing through `using`, `in:`, and `into:` with source-order
evaluation, plus explicit process-root System injection through a compiler-owned
captured Allocator plan, real System heap allocation, and automatic final-owner
StorageReclaim transferred through `take Box[i32]`, plus validated concrete
MustDrop roots and transitivity, exact `@cleanup` roles, `use`, consuming
call-entry disarm, Unit/receivers, a unified static cleanup/defer stack, general
defer thunks, generic cleanup specialization, MustDrop return/product/sum
carrier disposition, authenticated fallible-Take failure edges with exact
Returned, Transferred, Discharged, or Committed outcomes, represented opaque
types, static opaque interface returns, scoped allocation-free erased dispatch,
and the dependency-ready public Buk source for Std.Kernel. Phase 2 is complete.

The allocator-specific lexical `using` surface described above is historical
validated evidence. Phase 5R replaces it atomically with the dedicated
StorageDestination role; future APIs use only the final spelling.

## Phase 3 — borrow core

Deliver NLL places/loans, two-phase Change, backing and invalidators, Arena
generations, boundary relation import/export, associated relation descriptors,
and lending Iterator basics. Add solver strata only when a vertical feature
needs them.

Validated: deterministic place-sensitive NLL and two-phase Change, typed backing
and generation invalidators, authenticated boundary and associated relation
application, exact lending relation normalization, source-linked diagnostics,
`u8`/`usize`, compiler-owned machine-address lowering, address-backed
`View`/`MutView` and `Span`/`MutableSpan`, checked access, stable shared and
exclusive lending iteration, owned consuming List iteration, and the
dependency-ready Std.Memory contracts. Safe source cannot fabricate views or
move through them, and raw HIR/MIR relation and source-map forgeries fail
closed. Phase 3 is complete.

Phase 3 deliberately shipped the correct one-solver foundation rather than
waiting for every precision feature. Its later precision closure is the
Phase-8 `BORROW-FINISH-001` gate described below; that gate extends the same
solver and does not invalidate Phase-3 evidence.

## Phase 4 — projection core

Deliver stable cache-boundary keys, declaration index, relation chunks,
generic capsules closed over private dependencies, target overlays, tooling
companions, hostile decoding, authenticated receipts, source-free dependency
compilation, API diff, and LSP over the compiler service. Projection must carry
native `[T; N]` as canonical element type plus normalized N, never as a nominal
`Array` compatibility declaration, so Phase 5 can consume fixed-array contracts
source-free.

Validated: deterministic independently identified projection sections, stable
semantic keys rehydrated to local IDs, declaration and relation indexes,
authenticated source-free dependency compilation, exact ordinary and Iterator
relation contracts, generic capsules closed over private semantic dependencies,
separate target and tooling companions with lazy loading, hostile decode and
trust/hash/cohort rejection, semantic API diff, deterministic query cutoff,
compiler-service declaration/contract lookup without dependency source, and
canonical native `[T; N]` structural identity, hostile const/layout rejection,
target-neutral symbolic projection, source-free rehydration, ABI planning, and
canonical tooling synthesis. Phase 4 is complete.

Phase 5R extends the validated projection protocol with the StorageDestination
parameter role and source-shorthand origins while preserving fully explicit
normalized semantic truth for source-free consumers. `BORROW-FINISH-001` later
adds normalized `Disjoint(place,place)` relation truth and public callable
AccessSummary without exposing local path/partition/provenance proof state.

## Phase 5 — Std core and Rift dogfood

Deliver native `[T; N]` fixed arrays with canonical `[]` type/literal syntax,
SmallList inline bounded storage, OwnedArray runtime fixed-length ownership,
List growable storage, String/StringView, Span/MutableSpan, remaining core
collections, builders, Path/OsString/CString, formatting/sinks,
files/process/environment/arguments, JSON, testing, Instant/Duration, and
**Rift**, Buk's first public-only flagship dogfood application.

The array/collection implementation follows the frozen taxonomy: `[T; N]` is
inline and allocator-free; SmallList never spills; OwnedArray has one fixed
runtime Count and captures explicit storage; List alone provides general
growth. Inline array/SmallList views participate in owner-relocation backing
checks, and resource elements follow the ordinary MustDrop/Discharge law without
hidden recursive destruction.

Rift is rebuilt from scratch in Buk as a deterministic file/directory comparison
CLI. Earlier Rift source is not ported or treated as compiler truth; prior
behavior contracts/corpora may be used only as product-level reference. Rift
must build and test through public Buk package, Std, projection, diagnostics,
and tooling surfaces with no private compiler API or application-specific
intrinsic. Its purpose is to pressure ordinary native language ergonomics,
filesystem/path/text/collection behavior, typed failure, explicit storage,
serialization/JSON, deterministic algorithms/output, and black-box executable
contracts.

The public Std package graph, source-free consumer route, native collection and
resource behavior, and Rift black-box corpus are complete. The useful-core-alpha
closure and its nonclaims are recorded in
[the Phase 5 closure report](useful-core-alpha-report.md). Phase 5 is complete.

Phase 5 closes against the source surface admitted when its goal began. The
post-Phase-5 ergonomics amendment remains owned by Phase 5R, including migration
of the completed Std and Rift source.

Bombaster remains later high-pressure systems dogfood after the relevant async,
C/FFI, concurrency, SIMD/performance, and platform capabilities exist. It is not
a Phase 5 or useful-core-alpha blocker.

## Phase 5R — Normal-source ergonomics reconciliation

This is a mandatory dependency gate, not optional polish. Its complete execution
plan and acceptance are owned by
[ergonomics-reconciliation.md](ergonomics-reconciliation.md).

After Phase 5 publishes:

1. review the exact finished compiler/Std/Rift implementation;
2. obtain/merge independent implementation review findings under the current review-language policy;
3. implement the design-cemented Normal-Buk amendment vertically;
4. migrate all existing repository Buk source without compatibility paths;
5. reconcile every future-phase design owner/example to the final source model;
6. revalidate source-free `.bki`, native behavior, compiler performance, Std,
   Rift, and the useful-core alpha baseline.

Phase 5R includes:

- dedicated `StorageDestination`, spelled `in: Allocator storage`, with one
  authenticated forwarded destination and no allocator-specific lexical using;
- finite normal relation presentations over the unchanged exact atom algebra;
- sealed exact Iterator conformance inference from one body-bearing `Next`;
- principal local generic call inference with ambiguity falling back to explicit
  arguments;
- objective canonical source diagnostics/structured explain/fix schemas;
- Normal Buk and AI escalation doctrine;
- one collection construction road and the existing Iterator `.Collect(...)`
  materializer;
- migration/cleanup of Std and Rift based on real dogfood findings;
- future Phase-6+ doc/source-example reconciliation.

There is no `for change` syntax, no free Collect alternate, no generator/yield,
no general associated-item inference, no hidden allocator, and no loss of
advanced language power.

The `stdlib-core` receipt records the published Phase-5R checkpoint. It remains
historical evidence for that tracked content, not a validation receipt for the
current inference-first compiler/Std tree. Phase 6 was admitted after that
checkpoint; its current implementation status is recorded below.

## Pre-Async compiler hardening gate

Validated after Phase 5R: ordinary integer arithmetic now reaches the normal
Panic cleanup path; `.bki` semantic trust uses non-derivable asymmetric producer
authority plus structural verification; compiler-known types/protocols/trusted
primitives use canonical semantic identities; generic/custom
StorageDestination survives specialization and source-free import; query keys
are result-typed; and the existing physical assembly DAG has smaller logical
owners. Hostile cleanup, projection, MIR, ABI, zero-sized, native, Rift, and
source-free evidence is bound by the terminal `stdlib-core` receipt.

This gate itself implemented no RuntimeHost, Scope/Child, Operation,
cancellation, async frame, or await lowering. Those capabilities were delivered
separately by Phase 6 after the gate closed.

## Phase 6 — async core

The Phase-6 receipt records a previously published checkpoint. Current tracked
content has production Direct/Suspending/Selectable inference, stackless
Suspending state machines, and an explicit bounded single-worker RuntimeHost.
The remaining Std surface—Scope/Child, Operation/ExternalCompleter,
Select/DrainSet, BlockingExecutor, runtime synchronization, Supervisor, and
ServiceHandle—is not production-complete and is not promoted by the Slice-4
state-machine evidence. Language Async Core is implemented; Std Async Core
remains implementation-active and unvalidated until its canonical containment
surface is settled.

All Phase-6 APIs/examples use the final Normal-Buk source model. Ownership
materialization uses StorageDestination; genuine non-storage lexical
capabilities may still use `using`; suspending Iterator implementations receive
the same sealed Iterator inference; retained buffers/Operations use inferred or
finite-presented relation contracts. Phase 6 must not reintroduce allocator
candidate search, Future/Task coloring, generators, or alternate Iterator
families.

The compiler owns Direct/Suspending/Selectable inference, explicit await and
await-for admission, autonomous HIR execution facts, five-state MIR
specialization, exact cross-suspension liveness, and verified native frame
plans. Direct specialization removes await/frame/runtime machinery. The initial
Windows runtime is explicit, bounded, single-worker, and native; broader worker
topologies and the later concurrency surface remain future work.

## Phase 7 — C/FFI core

Deliver C ABI, native linking, C export/header generation, Clang Raw bindgen,
and the treaty schema/verifier. Smart wrapper automation waits for treaty proof.
Safe ownership-producing wrappers use the final StorageDestination role;
retained foreign borrowing uses the same normalized relation truth/presentation
rules. Source simplification never weakens exact C scalar identity, ABI layout,
unsafe authority, callback retention, or treaty verification.

This phase is validated by the Phase-7 C/FFI Core receipt. The admitted Windows
x64 core, source-free boundary, and native corpus are recorded in
`phase-7-c-ffi-core-report.md`.

## Phase 8+ — advanced power

Implement in dependency order:

1. HKT and constructor interfaces;
2. type lambdas only if dogfood still justifies them;
3. sealed specialization;
4. **`BORROW-FINISH-001` — advanced borrow precision gate**;
5. Shared/Weak;
6. broader channels, synchronization, native threads, atomics and lock-order
   analysis;
7. the frozen semantic-meta vertical from ordinary dual-use const evaluation
   through compiler-known derives/typed metadata, restricted
   `DeriveInput`/`TypeView`, typed quotation and `Declarations`, provider
   expressions, explicit `expand` with `PackageSet` indexed semantic queries,
   logical artifacts, exported/source-free compile-time executables, and Smart
   FFI generation;
8. open sums and generative domains;
9. TZDB/globalization;
10. portable/ISA SIMD and semantic vector planning;
11. parallel iteration;
12. measured LTO/PGO.

### BORROW-FINISH-001

This mandatory Phase-8 gate is frozen in
[Borrow Checker Finishing Story](borrow-checker-finishing.md). It keeps the
validated Phase-3 Polonius-family fixed-point solver and completes it with full
edge/path-sensitive conditional reborrowing; inferred/projected public
AccessSummary; bounded compiler-owned disjointness/partition proofs;
discriminant-sensitive payload places and strong updates; stable internal
backing without `Pin`; and static raw-pointer provenance continuity.

The public relation algebra gains only `Disjoint(place, place)`. AccessSummary
is a separate finite callable contract. No path predicate, partition ID,
provenance ID, solver graph, SMT theorem language, fractional permission syntax,
place-lifetime syntax, or runtime borrow state becomes normal source.

The gate occurs before Shared/Weak/concurrency so later ownership, retained
callbacks, partitioned parallelism, and semantic meta all reuse the one finished
borrow model rather than accumulating feature-specific alias checkers. Runtime
paranoid/sanitizer instrumentation is a separate later design question and is
not part of this zero-runtime-cost static gate.

HKT constructor abstraction, sealed nominal specialization, BORROW-FINISH-001,
and Shared/Weak are validated. The borrow gate has executable edge/path,
partition/range, discriminant, internal-backing, raw-provenance, native, and
source-free hostile evidence. Broader concurrency remains implementation-active
and blocked on production async/runtime execution, the canonical Thread
contract, and Channel's production capability-bound tuple-return implementation.
ADV-CONC-003 supersedes the blocked execution tail of ADV-CONC-002. Its Slice
0-4 repair seal is production-hardening work, not completion of advanced Std
async. Finite effects/Blocking, structural tuples, interface-typed lexical
capabilities, scoped Runtime domain truth, BORROW-FINISH provenance and bounded
affine proofs, stackless state-machine lowering, and the bounded single-worker
RuntimeHost now have executable evidence. The host consumes a verified
backend-independent physical/scheduler plan with authenticated async ABI
identity; `DriveExecution` is retired. Broader worker topology, the canonical
Thread and Channel surfaces, production Runtime containment, and source-free
library artifacts remain incomplete.
Channel is not on its frozen public surface and Beacon is absent. The Linux
Docker compiler build is green, but its test lane is 746/761;
the remaining 24 portability, ABI, and Windows-assumption failures are
nonterminal evidence and do not validate the Linux product lane.
The earlier checkpoint claims and their correction are recorded in
`phase-8-shared-weak-checkpoint-report.md`.

The meta architecture is frozen in
[Semantic Metaprogramming Architecture Freeze](meta-architecture-freeze.md).
There is no public `MetaValue[T]`, root `DeriveView`, broad `ProgramView`,
`DeclSet`, mirrored builder AST, general body/HIR/MIR reflection, or ambient
build-script authority. Ordinary const computation remains ordinary Buk;
provider `expr` is the bounded code-reification road; package expansion is
explicit/indexed/exact-read tracked; all generated declarations re-enter normal
semantic admission.

The post-Phase-5 source doctrine applies throughout: first-order generic calls
use principal local inference where unique; HKT/type-lambda ambiguity remains
explicit; generated Buk follows Normal Buk; compiler/user derives produce
ordinary nominal conformances; future compiler-known derive breadth includes the
design-cemented unambiguous unary-case `@derive(From)` target from real Rift
evidence. No advanced phase may resurrect old allocator `using` teaching or add
parallel failure/relation/Iterator syntax.

Native Spine begins on one host target. Other Tier targets then land as full
vertical lanes; portability and release gates retain the final target matrix.

Detailed owners are [compiler](compiler-milestones.md),
[Std](stdlib-milestones.md),
[tooling/optimization](tooling-optimization-milestones.md), and
[alpha](alpha-closure.md).
