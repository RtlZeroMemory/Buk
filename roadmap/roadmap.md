# Buk Roadmap

This document owns vertical implementation order. The design state of every
capability is recorded separately in [project state](../status/project-state.json).
Accepted later work remains designed and reserved. The product plan's sprints
are thematic groups, not a competing execution schedule.

## Current execution order — reconciled 2026-09-07

Inspected `origin/main`: `bbfa2ad7540dfce9259dfd5e6cbdb01becc75d43`.
[The reconciliation](strategic-reconciliation-2026-09-07.md) records the 21
published slices, checked receipt/review/TRX evidence, reproduced defects and
finite next-slice acceptance. The final recorded Windows suite passes 1,289
with zero skips, plus 97 HIR / 136 MIR / 30 LLVM checks and native smoke exit 42.
These are checkpoint counts, not general language or runtime qualification.

**Completed acceptance:** CORE-BASELINE-001, HARN-SYNC-001, CORE-RESOURCE-002 and
CORE-EXPLAIN-001. Reuse their publications; do not schedule their old recovery
steps again. Closures, query bounds, sequential IO, artifacts and runtime remain
partial. The new P1 findings below qualify the historical ownership/borrow
validation claims; this documentation does not repair or promote capabilities.

The next big lane is **CORE-SAFETY-001**, delivered as two independently complete
publications: first branch-local MustDrop disposition, then whole Change-store
borrow retention. Both precede new IO/write/copy surface. They use different
checks inside existing owners and do not justify a general compiler rewrite.

Branch-local disposition was entered after strategic publication `a4c695bf`;
REC-0701 packaged successfully before compiler edits. The implementation now
checks owning pattern obligations before Binding/HIR discard branch-local state
and before MIR joins or loop redeclarations can erase it. Availability remains
an intersection. Field-store cleanup expansion preserves existing transfers;
fresh conditional subjects receive explicit empty-case retirement proofs.
The bounded acceptance inventory is:

| Interaction | Executable evidence in the existing test owners |
| --- | --- |
| Match/tuple/guard/conditional/loop/catch owners; controlled exits and outgoing errors | `branch-local MustDrop payload requires disposition` and `branch-local MustDrop payload preserves explicit disposition` in SemanticTests |
| Copy/borrowed payloads and direct/helper Panic timing | `Copy and borrowed pattern payloads need no owning disposition` and `growing List Add protects an active pattern owner on Panic` |
| Independent IR rejection | `HIR rejects a discarded owning match payload`, `HIR failure transport must disarm the outgoing cleanup`, and `MIR rejects a branch-local owner lost at a join` (branch/backedge, both block orders) |
| Native values and cleanup timing | `owning pattern joins preserve multiple empty cases`, `empty case field update transfers one resource payload`, and eight `pattern branch and loop cleanup has an exact native trace` cases |
| Returned Thread work | `Thread rejected Work cleans captured resource without invoking body`: allocation/start rejection returns a live capture, body count stays zero, explicit disposal cleans once; existing invocation and successful-start neighbors remain |
| Generic capsule reconstruction | `real bound package projects and compiles source-free through stable contracts` includes Boolean/integer instances of the owning-match body |

Focused Windows evidence includes 43/43 and a later 57/57 passing runs with no
skips; failed intermediate runs remain retained. Terminal publication uses
`semantic-panic-trap` and its exact review/receipt identity. Generic source-free
compilation is in the same test process followed by native execution; this does
not establish fresh-process compiler or Linux qualification. Fresh conditional
subjects whose unmatched cases still own resources retain MIR rejection; no
new source diagnostic for every such temporary is claimed. Existing Copy-field
assignment from a `use` owner can still report SEM171; the cleanup trace checks
the field directly and does not claim that separate storage restriction repaired.
No new API, IR family or hidden cleanup policy was added. The next checkpoint
after verified publication is whole Change-store borrow retention.

Branch-local disposition published as `b4976dcb`, with remote identity verified:
1,353/1,353 Windows tests, 101 HIR, 140 MIR, 30 LLVM checks and native smoke.
The first terminal attempt failed its stale theory-name mapping; the corrected
independently reviewed attestation completed the required profile and receipt.

Whole Change-store retention is now entered on that publication. Its mission is
to reject call-only borrowed backing stored through whole receivers or named
Change parameters using the existing MIR boundary-loan carrier check. The finite
inventory covers direct/nested/aliased and repeated-array selections, failure
after mutation, conflicting parent Change, independent replacements, scalar
writes and local holders ending before parent reuse. Acceptance includes source
rejection before execution, independent malformed-MIR rejection, native positive
values and same-process published-capsule parity. No new relation syntax, Reader
wrapper, IR family or broader runtime/platform qualification is in scope.
The selected profile remains `semantic-panic-trap`; three independent reviews
and receipt-bound publication precede the next closure admission/context slice.

REC-0702 reproduced on `b4976dcb`: the added receiver-replacement row failed
while the 12 existing Reader storage cases passed. The repair selects actual
Change parameter IDs (including receivers) in `verifyBoundaryLoans`, sharing the
existing field-store carrier predicate. Reaching-store inspection resolves each
alias at its assignment point, retaining snapshots and all predecessor paths
while allowing an unconditional overwrite with independent backing. Invocation
propagation also covers direct and nested Change-captured callbacks. It selects
sources from actual typed body places, preserving scalar reads without trusting
a potentially stale access summary. This reuses the existing carrier fixed point
and canonical value-child traversal; no second flow framework was added.

| Interaction | Finite evidence |
| --- | --- |
| Whole receiver/named parameter, nested/aliased/repeated and returned aggregate backing, failure after store, conflicting parent Change | Expanded `Reader destination cannot be retained in mutable field storage` |
| Independent backing, scalar writes, local-holder last use, snapshot before/after overwrite, both/one branch, zero-iteration loop and post-loop replacement | Same source matrix; valid native results distinguish two-element independent backing from a one-element destination |
| Direct/nested callback mutation, uninvoked construction, independent/scalar capture use | Same matrix; actual pipeline reproduced the helper-mediated escape before its repair |
| Independent malformed IR | `compiler borrowed field stores follow selected result paths`: whole borrowed/independent products at SemanticGeneric and CodegenReady; `callback retention checks actual body despite a stale narrow access summary` |
| Published Reader dispatch | `whole Change retention agrees through published Reader capsules`: scalar callback preserves independent backing and returns 42; direct/callback normal/failing retention rejects before linking |

Current Windows BorrowCore/MIR evidence passes 252/252 with no skips; earlier
failed probe/fixture runs remain retained. The package route compiles and links
before archiving; packaging alone does not establish execution. Published-capsule compilation occurs in the same test
process; it does not establish fresh-process or Linux qualification. Rejection
remains the existing MIR061 verification/infrastructure classification, not a
new source diagnostic. Partial writes, unresolved mutation/capture mappings and
cyclic resolution retain conservative carrier evidence. General precision
across unknown mutation and direct projection of a borrowed aggregate call
before immutable materialization is not expanded. No capability state promotion
or runtime completion is claimed. The next checkpoint after the selected
review/receipt publication is CORE-CLOSURE-001.

| Priority | Next complete publication or lane | Dependency and acceptance |
| --- | --- | --- |
| 3 | **CORE-IO-001: generic inherent conformance prerequisite — active, publication pending** | Exact owner/application identity, scoped conditional prerequisites and exported Reader-adapter execution. Independent review and the matching terminal receipt must settle this slice; this session stops after publication. |
| 4 | **CORE-IO-001: Writer, WriteAll and caller-buffer Copy** | Existing Reader/ReadUpTo/ReadExact plus repaired relevant ownership/borrow contracts. Short writes, zero progress, partial effects, owned errors, finalization, sentinels and published-package execution. [IO inventory](core-io-001.md). |
| 5 | Sequential product completion: path/startup owner-view; Copy Iterator Collect; resource/lending materialization; Rift/Weave cleanup | Tasks 2.1–2.5. Paths may interleave when independent; no implicit owned Args.Current. Higher-order work needs relevant closure evidence, resource materialization its ownership matrix. |
| 6 | Source-free distribution: persisted artifact/trust/import, upgrade and fresh-process qualification | Tasks 6.1–6.4. Stable public identity and finite actual decode/authentication work. No scheduler dependency; same-process tests alone do not close this lane. |
| 7 | **CORE-QUERY-001** missing request bounds, then measured incremental/tooling improvement | Tasks 5.1–5.4 and 3.3/3.5. Bounds required by an earlier consumer move before that consumer. Do not make whole-engine optimization a prerequisite for sequential Std. |
| 8 | Native synchronization, structured runtime, Channel/waiters, Beacon | Accepted concurrency inventory and real dependencies. Keep Once Panic retry, pre-entry capture cleanup, runtime containment and Windows/Linux evidence explicit. |
| 9 | Restricted-if readability experiment | Task 3.4 still requires real human evidence before source admission. Absence blocks this experiment only. |
| 10 | One ordinary const evaluator, computed extents, eligible From, full typed JSON and meta/Smart FFI | Frozen Phase-8 order and tasks 7.1–7.3. No special array evaluator or premature serialization protocol. |
| 11 | Remaining open/generative, temporal, SIMD, parallel, LTO/PGO breadth | Task 7.4 and each capability's frozen prerequisites; a real workload and matching target evidence. |
| 12 | Independent product/human/AI qualification and release | Tasks 8.1–8.5. Build the corpus as tools arrive; retain unsupported tasks, missing targets and human evidence honestly. |

Choose the earliest unfinished eligible publication. A genuine external block
permits another independent lane without erasing its blocker. Source diagnosis,
malformed IR refusal, native execution and source-free parity are different
claims. Do not delay direct IO for full scheduler or closure completion.

The [saved executor goal](autonomous-product-execution-goal.md) runs the authorized
implement/review/S3/commit/non-force-push loop without routine continuation
questions. One writer and at least three independent read-only reviewer reports
are mandatory. Use the [neutral review policy](../development/review-language-policy.md),
inspect equivalent control/storage spellings and exercise returned work as well
as successful starts. Root runs tests. No new harness or weaker receipt gate is
needed for these findings.

### Principal closure lane

Admission/context and collector repair published as `0ea71e27`, with clean remote
equality: 1,423/1,423 Windows tests, 102 HIR, 145 MIR, 30 LLVM checks and native
exit 42. The first terminal candidate exposed generic callback failure-slot
inference regressions; the corrected, independently rereviewed candidate passed
its new complete profile. The bounded generic inherent-member conformance
implementation and its separate exported Reader adapter evidence are recorded in
the [IO inventory](core-io-001.md). Its matching receipt owns publication; this
session stops there without entering Writer/WriteAll/Copy.

Whole Change retention published as `26140de7`, with clean remote equality:
1,385/1,385 Windows tests, 101 HIR, 145 MIR, 30 LLVM checks and native exit 42.
CORE-CLOSURE-001 admission/context and collector repair is entered on that base.
The shared callback binder owns capture availability, closure-local name/arity
admission and failure-context isolation; HIR's existing child traversal owns
package-fact recursion. No source grammar or callable representation is added.

| Interaction | Binary acceptance for this slice |
| --- | --- |
| Retired explicit captures and inferred neighbors | SEM117 at construction; available sources and unused uncaptured retired locals remain valid; HIR independently rejects retired inputs |
| Closure-local names and arity | SEM011 for duplicate parameters/capture collisions and SEM227 for arity mismatch, including nonempty source parameters under an empty contract; outer/nested shadowing remains valid |
| Expected failure contract | Expression/block and qualified/contextual sum failures under an outer catch execute identically; expected failure context remains local. Existing block callback cases preserve the outer Take owner after handling failure |
| Callable and resource-initializer projection | Reproduce generic child discovery and source-free impact; preserve collector-specific type, field, target and interface facts through the canonical child owner |

Selected terminal profile remains `semantic-panic-trap`, after three independent
reviews including Buk-source ergonomics and projection/evidence boundaries.
Full closure freeze, pre-entry cleanup, retained crossing, fresh-process compiler,
Linux and runtime completion are outside this bounded repair. Next checkpoint is
the generic owner-argument prerequisite needed by the scheduled Writer/Copy lane.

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
