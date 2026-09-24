# Final-source compiler and Stdlib modernization plan

> **Historical.** This document predates decisions D5 (Std numeric literals)
> and D9 (explicit platform IO) and is superseded by the Std architecture and
> de-shimming program (decisions SB1–SB15 in the
> [decision log](../../development/decision-log.md)) and the slice specs in
> [slices/](../slices/README.md). It is kept for its acceptance history only.

**Accepted product scope:** owner instructions of 2026-09-07 extend the original
feature program beyond its former five-outcome stop. The 2026-09-08
[refactor-first handoff](../compiler-modularization/reconciliation.md) deferred its
remaining implementation until after CORE-ARCH-001, now published. The current
[eight-slice queue](post-refactor-slices.md) resumes these outcomes with one fresh
worker per substantial publication. This plan gives finite acceptance;
[the roadmap](../roadmap.md) alone owns scheduling. Nothing here promotes an
implementation or executable evidence state.

The 2026-09-08 [composition amendments](../abstraction-composition-plan.md) add
CORE-CONFORMANCE-001, make consuming From/implicit eligibility the first
CORE-NUMERIC-001 stage, and extend admitted callable context acceptance.
They precede final modernization. The prior const slice has now published;
[the 52634454 reconciliation](strategic-reconciliation-52634454.md) adds confirmed
handle, report-output, associated-scope and index-admission repairs before further
expansion. Its urgency does not change the accepted composition dependencies.
Absent Iterator/owned advanced-erasure delivery retains separate consumer gates.
The accepted [local inference amendment](expression-local-inference-plan.md)
adds CORE-INFERENCE-001 after INDEX and before IO, then CORE-INFERENCE-002 after
consuming From and before the finite numeric matrix. Both precede final Std
clearance. The native repairs are published; the five strategic groups remain.

## Mission and boundaries

Finish the existing correctness and streaming-IO outcomes, complete the bounded
constant/index/conversion/callable/storage improvements below, then modernize
the entire implemented Stdlib into final clean Buk. Use
[Buk Stdlib code standards](../../development/buk-stdlib-code-standards.md) and
[the general source standard](../../development/buk-code-standards.md).

The owner authorizes these concrete design directions and their necessary
compiler-owner changes. Before an implementation slice, reconcile its precise
grammar/topic/Std/diagnostic/projection owners together, record the finite
contract, and implement it. Resolve ordinary details autonomously within these
bounds; a reviewed contract sub-publication does not complete an implementation
outcome. Preserve unrelated freezes and the restricted-if human gate (the
latter superseded by decision D3 in the
[decision log](../../development/decision-log.md)).

Do not add a universal cast, new stack collection, implicit allocator, generic
TryFrom framework without a consumer, standalone lambda inference, bound method
values, general meta execution or float execution. Specify future float
conversion behavior before those types are admitted, without implementing them
in this goal. Full future Runtime/Channel/Beacon breadth remains separate;
already implemented Runtime source and its existing API mismatches are included.

The earlier five outcomes retain their acceptance in
[the reconciliation](strategic-reconciliation-6bf09679.md). New package probes
at the same base reproduced index-expression rejection and primitive From
protocol inconsistency; shorter inline Thread discharge source compiled/linked.
These observations are compilation evidence only, not native verification.

## CORE-CONST-001: semantic constants and numeric-policy admission

**Owners:** `language/grammar.md`, `language/types.md`, the existing const/meta
semantic owner; existing SourceSyntax parser plus Semantics Binding/ConstantBinding,
DeclarationCompletion, TypeSyntaxBinding, TypeDefinitions and Meta,
the existing HIR/projection/layout/backend and diagnostic owners. Use one ordinary
const evaluator; do not create a second preprocessor, parser or evaluation route.
This is the first bounded delivery of product-plan task 7.1's same ordinary
evaluator. Later const/meta/derive work reuses and extends this owner; it does not
start another evaluator or claim general meta complete from this subset.
**Profile:** semantic-generics-interfaces with triggered layout/native/projection
and harness evidence. Current S01 pairs remaining CONST with full INDEX.

At `52634454`, module/local, nominal/uniform generic-owner scalars, associated
initializers, repeat normalization and compiler-qualified numeric policy are
published. The report/scope/index-admission repairs subsequently published, followed by
`b53f2ebc` with named fixed-array extents, SmallList capacities and declaration
completion. Remaining static positions and broad acceptance are still open.
After the published refactor, complete the frozen constant surface required by
Std: module/local constants and legal inherent/associated constant owners, named
references, dependency-ordered finite evaluation, typed checked integer
expressions, relevant enum/default/attribute/array/repeat/const-argument positions,
and exported/source-free use. Reconcile the grammar with the metaprogramming
owner's already-designed public/local constant contexts. Runtime-dependent local
values do not become constants merely because their declaration is local.

Acceptance:

- Real Std values (native status/masks, EOF/counts, buffer extents and tag/layout
  values) work through named constants with exact type/target semantics.
- Distinguish value references from generic applications and ordinary indexing;
  array length stays one normalized compile-time usize. Repeat still evaluates
  the element once even for zero length and keeps the structural Copy rule.
- Reject cycles, nonconstant/effectful/stage-unstable values, overflow, invalid
  widths and work-limit excess at the owning phase. No partial successful cache.
- Public constant dependency/hash changes invalidate the correct consumers;
  source-free consumers reproduce values, dimensions and diagnostics.
- Preserve and extend the published numeric-policy diagnostic through the existing lexer/parser/compiler
  service and `tools/buk.ps1` route, without a second language scanner. Cover
  every numeric spelling, enum/attribute/default/array position and interpolation
  expression, while excluding comments/string text. Permit literals only inside
  valid named const initializers; malformed/unsupported syntax cannot pass clean.
- Discover all Std manifest source roots and target variants. A strict mode
  checks the entire current inventory. Add focused positive/negative policy and
  harness tests; final STD-MODERN-001 S3 must execute this mode and retain its
  result. Interim inventory reports debt, never a false strict pass. Migration
  cannot increase existing literal debt; new numeric uses require semantic
  constants. If an earlier urgent Std repair needs a currently unsupported const
  position, pull that complete minimal const prerequisite before the repair.
  Existing unmigrated uses remain explicit debt until the final sweep. No
  suppressions or mutable allowlist.

## CORE-INDEX-001: ordinary checked index expressions

**Owners:** existing Syntax expression parser, Binding classification/place
paths, HIR/MIR and LLVM index lowering. **Profile:** semantic-panic-trap.

Admit `values[index + step]` through ordinary expressions, including both the
local-array and general receiver paths. Cover reads and current Change/place
consumers, calls, parentheses, field receivers and nested indexes. Keep contextual
usize and exact wrong-type diagnostics. Evaluate receiver/index once in source
order; index-expression failure/overflow precedes access, bounds failure follows
controlled Panic with cleanup. Constant-invalid indices reject; proven valid
access may remove the check. Preserve generic bracket disambiguation, no direct
Take holes and obligation-aware replacement. Require source-free generic and
native order/cleanup cases. No new index protocol or release-only unchecked mode.

## CORE-INFERENCE-001/002: expression-local completion

The [inference plan](expression-local-inference-plan.md) owns paired acceptance:
all-argument expected flow, expression/block callback outputs and chains,
selected nominal constructors and explicit nominal match anchors use one bounded
local mechanism. Preserve source-order ownership and native error identity.
Current literal commitments survive CORE-INFERENCE-001; CORE-INFERENCE-002
separately delays integer defaults, preserving exact fixed types and checked
intermediate widths. No new solver, later-statement search or implicit policy.

## CORE-CONFORMANCE-001: fulfillment and dispatch evolution

Complete explicit > one fully compatible inherent > default selection, mismatch
diagnostics, bounded default bodies and producer-resolved dispatch identity/API
diff under [the composition plan](../abstraction-composition-plan.md). Use the
existing nominal/specialization/projection owners and semantic-generics-interfaces
with triggered native/source-free lanes. This precedes conversion/callable
migration; it does not add structural conformance, general associated inference,
wrapper generation, overload ranking or consumer-side member discovery.

## CORE-NUMERIC-001: coherent exact, checked and truncating conversion

**Owners:** `language/types.md`, `language/generics-interfaces.md`, failure and
FFI owners; existing builtin identities, Binding, projection, ABI and LLVM
conversion owners; Kernel From and affected native wrappers.
**Profile:** semantic-generics-interfaces with triggered native/FFI evidence.

First deliver the complete consuming From protocol and checked implicit
eligibility stage specified in [the composition plan](../abstraction-composition-plan.md), published with CONFORMANCE in S04.
This includes owned/resource error payloads, Kernel and primitive identities,
all conversion producer/consumer/verifier routes, source-free contracts and the
changed implicit Panic/Trap expectation. Complete CORE-INFERENCE-002 next; then
deliver the finite numeric matrix below using the same selected identities. The same named outcome owns both
parts; do not count the protocol repair alone as numeric completion or create
an observing compatibility form. Later derives reuse their existing stage.

Freeze and implement the finite matrix for currently admitted ordinary integer
types and native scalar bridges needed by implemented Std. Numeric `Target.From`
is exact for the entire source domain, pure/noalloc/infallible; value-dependent
exactness uses `Target.TryFrom(value) fails NumericConversionError` with an
OutOfRange case for this integer subset. `attempt` materializes Result data.
Integer `Truncate` computes destination-width modulo bits with destination
signedness. No implicit conversion in ordinary arguments/assignments.

Direct primitive From calls and nominal `From[S]` constrained calls must share
the selected conversion identity and source-free truth. Preserve the one direct
eligible failure-conversion law; no chaining/search or counterfeit conformance.
Test minima/maxima, destination boundaries and neighbors, negative-to-unsigned,
equal-width signedness, target-width usize, operand evaluation once, failure
cleanup, constrained use and invalidation. Native C identities remain exact;
check negative/error sentinels before converting counts. Replace the Windows
status-array reinterpretation helpers with the equivalent named conversion,
and supply the exact target-aware C.SSize bridge needed by Linux.

Record future float rules for finite/integral/range/exactness, signed zero,
NaN/infinity and explicit rounding in the numeric owner. This neither adds those
ordinary types nor certifies float execution. Pointer reinterpretation and
opaque/domain construction remain separate semantic operations.

## CORE-CLOSURE-002: direct callable contracts and policy forwarding

**Owners:** callable/grammar/source-ergonomics owners and closure freeze;
existing Binding/HIR/MIR/projection/trusted primitive/LLVM owners; Std.Thread
and matching implemented Runtime adapters. **Profile:** advanced-concurrency
for the Thread boundary, with actual native/ownership/source-free execution.

First document the current first-class unmarked/scoped/escaping distinction
across aliases, locals, parameters and stored values; declaration-shaped callback
parameters remain scoped by default. Do not turn removal of `scoped` into an
unreviewed contract change. Preserve current identity unless a precise amendment
is necessary for this boundary; no blanket default flip or inferred escaping.

Require `Run(change action)` for an existing callable passed to a Change slot;
keep contextual fresh lambdas and the callable's ordinary `action()` receiver
behavior. Test mutable/nonmutable bindings, live loans, explicit mode conflicts,
repeated invocation and source-free contracts. Invocation kind, outer parameter
mode and payload modes stay distinct; declaration-shaped shorthand couples the
first two deliberately. Keep actual consuming uses explicit.

Use verified inline expected-context lambdas immediately. Replace the structured
scope's Discharge-to-callback adapter with the existing selected Discharge
capability through the authenticated primitive owner. Prove custom/default
selection, exact rejected body, one discharge before start failure, no second
discharge after acceptance, cleanup ceilings and source-free projection. Delete
ThreadScopeBodyDischarge and the displaced adapter path; do not hide it elsewhere.

Remove numeric opaque namespace carriers such as Thread when a module owns the
operations. Repair trusted module identity/admission and consumer imports in the
same slice; keep genuine representation-hiding/resource opaque types. Prefer
declaration-shaped callback parameters. Retained repeated-contract aliases need
an independent semantic/readability justification, not modifier concealment.

Reuse CORE-INFERENCE-001 for full expected callable context through aliases,
return positions and ordinary generic substitution at these callable boundaries;
avoid compiler-only typed intermediate locals. Include missing/conflicting
context, repeatable versus one-shot captures and source-free native cases.
Owned CallableBox and advanced/Suspending interface erasure remain explicitly
scheduled in CORE-ERASURE-001 under [the composition plan](../abstraction-composition-plan.md),
before their first dependent consumer. Do not turn their absence into a blocker
for modernizing already implemented source or silently claim them from this
bounded closure outcome.

## CORE-STORAGE-001: allocation, native footprint and pointer contracts

**Owners:** memory/effects/failure/arrays/unsafe-FFI owners, existing allocation
analysis, MIR storage plans, codegen/layout, LLVM and explanation/service owners.
**Profile:** semantic-panic-trap with native/LLVM and applicable projection lanes.

Cement: inline storage is within its owner, not a physical native-stack promise;
scoped and NoSuspend keep separate meanings. `noalloc` permits inline local/block
reservation and compiler storage, forbids allocator Allocate/Resize operations
even through Scratch/Arena, and permits ordinary noalloc reclaim. Add no Stack[T]
or noheap family. Verify positive inline/closure and negative allocator/unknown
foreign cases, generic/projected parity and introducing-operation explanations.

Native-stack exhaustion is environmental fatal exhaustion without controlled
Panic cleanup guarantees. Checked bounds/arithmetic/capacity remain Panic. Add a
target-specific footprint explanation for known locals, temporary environments
and ABI storage, explicitly distinct from final machine-frame bytes and total
call-stack depth; recursion/foreign unknowns remain marked unknown. Repeated
bounded lexical work must not accumulate native-stack storage per iteration.
Check loop/nested callback and FFI temporaries structurally and with bounded
native workloads, large locals, and admitted suspension-frame placement. No
hidden heap fallback, segmented stack or claimed recoverable stack overflow.

Specify existing raw Offset in element units, its address/provenance obligations,
one-past construction versus dereference, zero-size pointees and preserved
authority/extent. It grants no checked-index/Panic promise. Verify legitimate
source/IR/native cases and invalid reconstruction negatives through current
owners; do not add a second pointer library.

## CORE-SCRATCH-001: explicit bounded lexical storage

**Prerequisites:** constant admission and storage guarantees above.
**Owners:** memory/grammar/Std memory contracts, existing Syntax/Binding,
allocation/backing/cleanup/IR/layout and LLVM owners.
**Profile:** semantic-storage-reclaim with triggered Panic/native/borrow lanes.

Complete the frozen compile-time-capacity, lexical, no-fallback, nonescaping,
non-suspending region with an explicit handle:

```rust
// Accepted direction; reconcile the grammar owner before implementing.
scratch TemporaryCapacity as temp {
    BuildTemporaryData(in: temp);
}
```

`temp` is an ordinary explicit allocator. It never overrides the enclosing
StorageDestination; omitted `in:` still follows the existing unique destination.
Capacity is usable bytes, alignment padding consumes it, metadata is separately
accounted. Zero capacity is legal. Support exact admitted typed alignments;
unsupported layout fails explicitly. Use one monotonic cursor: individual
reclamation does not replenish capacity, block exit resets the region. Resize
reuses sufficient backing or consumes another region allocation, with no external
fallback. Capacity exhaustion follows Panic. Controlled exits discharge armed
resources before invalidating backing; reclaim never destroys resources itself.
Nested regions have distinct identities. No potentially suspending operation
while active; Direct specialization is admissible.

Require exact/one-over capacity including padding, zero-size/zero-capacity,
growth/reclaim, repeated entry, nested routing, owner/view/callable escape
rejections, suspension negatives, generic helpers, cleanup on normal/failure/
Panic exits and source-free consumers. A region cannot be certified from a
successful allocation alone.

## STD-MODERN-001: exhaustive final Stdlib modernization

Apply the completed local inference amendments across the final inventory. Keep
meaningful local type/generic/parameter/capture assertions; no per-annotation
comment is required and normalized equality alone does not justify erasing intent.
Compiler-only relay locals and modifier aliases still require removal after their
prerequisites land. Every numeric use remains a meaningful named const with a
fixed declaration type; inference introduces no numeric-policy exception.

Enter after the preceding fixes and compiler capabilities are available. This
outcome is mandatory and substantial. S08 uses dependency-ordered package stages
inside one complete reviewed publication. Earlier touched-file cleanup does not
complete it. The current scoped queue supersedes older per-package gates.

In particular, finish the conformance-selection amendment and both consuming
From/eligibility and numeric-coherence parts before final package clearance.
Review old error wrappers, explicit dispatch intent and callable annotations
against those admitted contracts. The separate future Iterator experiment and
owned/advanced erasure gates apply when their APIs are delivered; this inventory
does not require implementing absent future Std surfaces.

At entry inventory every Std manifest and production source, its public APIs,
generated sources and target variants. Save a compact tracked coverage table in
this plan (or its maintained completion section), with file, package/target,
changed-or-inspected-clear disposition, per-source content hash and immutable
prior batch receipt reference. Final prospective tree identity lives in the
normal ignored attestation/receipt, never inside a tracked file hashed into that
same tree. A blocker is unfinished, never a clear disposition. Rediscover the
inventory at final settlement and after additions/renames.

Baseline shared packages: Std.Kernel, Memory, IO, Json, Testing, Thread, Sync,
Runtime. Paired Windows/Linux sources: Std.Platform, Sys.Arguments, Console,
Environment, Files, Process, Scheduling, Sync.Mutex, Sync.RwLock, Threading, Time.
These 19 roots/30 files are the current minimum, not exclusions for later files.

Modernize in dependency-ordered batches: Kernel/Memory; all Sys variants;
IO/Platform/Json; implemented Thread/Sync/Runtime; Testing and affected public
examples, generators, tests and dogfood consumers. Adjust batch boundaries only
for actual dependencies. Assess every file without forcing cosmetic edits to an
already clear implementation. Preserve genuine state-restoring/translation
catches, resource policies, opaque identity, split-phase operations and FFI.

Every numeric literal outside a valid named const initializer must disappear.
All fixed numbers, including zero/one, extents, tags, defaults and ABI values,
use meaningful role-named typed constants. No Zero/One catalog, renamed digits,
numeric wrapper helpers, suppression, cast workaround or newly hidden literal
table. The strict compiler-backed policy check must report zero over the entire
rediscovered Std source set, not only changed files. Record its executed result
in the final terminal receipt and make it a permanent required gate after the
migration closes.

The implemented harness route is `pwsh ./tools/buk.ps1 numeric-policy`; add
`-Strict` for acceptance or use `-Check -Output <report.json>` to revalidate a
saved report's inputs. The latter proves freshness, not compilation execution.
Interim `semantic-generics-interfaces` and `stdlib-core` profiles record report
mode. Final integration settles both `numericPolicyMode` fields to `strict`
before the selected S3. A published strict profile cannot later be removed or
downgraded through another selected profile. Current debt and failed target
qualifications remain in [the const checkpoint](core-const-001.md).

Every reviewer applies both source standards; the independent ergonomics report
checks actual semantic simplifications rather than regex counts. Remove redundant
closure annotations/aliases/adapters, solved relations/constraints, forwarding
failure/storage ceremony and unnecessary unsafe conversion. Repair an exposed
compiler prerequisite and revisit all sibling patterns; do not use "the compiler
requires it" as an accepted final excuse. Reopen affected previous batches if a
late compiler change invalidates their assumptions or evidence.

Completion requires complete source/API coverage, zero unresolved standard
findings, zero unexplained obsolete alternatives, migrated consumers, required
source-free/native and triggered FFI/borrow/runtime checks, and reviewed S3 plus
verified publication of the complete S08 slice. Use one final integration gate on
the settled complete source; reuse unchanged evidence rather than rerunning all
historical towers. Windows/Linux source coverage is exhaustive. Report actual
execution qualification separately; unavailable target execution stays open and
cannot become a passing native claim. If required acceptance is blocked, preserve
that exact gap and continue other eligible work; do not mark the outer goal
complete while a required modernization outcome remains unfinished.

### S08 settled production-source coverage

The strict report inventory identity is `c2efe30cbb12182a262c83cf5e2dae336cf3f3ad94d53c12f1b537da2fe9d24d`: 30 sources, zero violations and 38/38 passing Windows/Linux source-target qualifications. `KEEP` means the source remains its sole greenfield owner after full self-review; unchanged files were still compiler-qualified. The immutable entry reference is the S07 receipt `.buk/receipts/semantic-storage-reclaim/e41251059037ffb3f3a46630b93beea18f01b9f1-65b1428c5e13101d8e6bab15f5b5a9f640fc7eef25bb4980f5582fad730920f7.json` (SHA256 `e8c7eed1298e8cc4e145ec83552e805be26c91ce1a79eea784526373a7ec9f43`).

| Production source | SHA256 | Disposition |
| --- | --- | --- |
| `lib/Std.IO/src/io.buk` | `9ecf0cf96674e81fba073e10388450d5a40f3984ce92e7d1ed115f5c2e99b04e` | KEEP |
| `lib/Std.Json/src/json.buk` | `07e7ef91769375b1f3c0898bfbc5b04a58029f5446010d4bc1aa08644717c3eb` | KEEP |
| `lib/Std.Kernel/src/kernel.buk` | `2c8f74bfe5813e9592bd20ecaeefdf4a25f7e3e451b64d8aff12f084c895d06c` | KEEP |
| `lib/Std.Memory/src/memory.buk` | `d9db41f8a70f1c5c6c6fbb698ebbf6b808e9b51661e18b4c290a590c760f1852` | KEEP |
| `lib/Std.Platform/src/linux.buk` | `b498d7e6094e2e48a37f1abb2c6e699e0def9e2ec649e57ca1645a1c14255fba` | KEEP |
| `lib/Std.Platform/src/windows.buk` | `cadd68a329730ab200aab2dc8cefdca1ae535516d3f8c2dc17c7ad310521e16e` | KEEP |
| `lib/Std.Runtime/src/runtime.buk` | `8c090af5fb07c8e23760e3b75721cbd72161d551bdc1fa5b0e5b171ece2a8d6c` | KEEP |
| `lib/Std.Sync/src/sync.buk` | `f7fec668db98867da7d0fee27227ce753c7bf2f1062b7855817d352a4781928f` | KEEP |
| `lib/Std.Sys.Arguments/src/linux.buk` | `b8b114face152688fa636080b40b8134e37cdeeaa82115565d3122d2fa7afda0` | KEEP |
| `lib/Std.Sys.Arguments/src/windows.buk` | `ffad2703ff232a3ff835af1023794be75d81eb8058be4f2e9a985226bc60f906` | KEEP |
| `lib/Std.Sys.Console/src/linux.buk` | `7fd936453fee8cb3a87aa1982b88a171353152df95d2b5c36a23c31fc889d0fc` | KEEP |
| `lib/Std.Sys.Console/src/windows.buk` | `7363a0aee1578211572108a0a4bb5e4710ee431c9928711d6c31d020fb0cb253` | KEEP |
| `lib/Std.Sys.Environment/src/linux.buk` | `9720e3fb05514902295878f6c5b2222d0685f6a259822bb8e1a36c7daa0f34a8` | KEEP |
| `lib/Std.Sys.Environment/src/windows.buk` | `a3b6f0d76d5e109b0aef72862e619c60bfd968564d514655a7004397b58949bc` | KEEP |
| `lib/Std.Sys.Files/src/linux.buk` | `fdd307481e68677d6d6fa295661ad4102a191b181df4eaad123c5014363bb6e8` | KEEP |
| `lib/Std.Sys.Files/src/windows.buk` | `17bb5392fbc16f3388540651923fee2d5eed09a3fac9f6a41d2f985e6276738b` | KEEP |
| `lib/Std.Sys.Process/src/linux.buk` | `c612830553cbc11cbe9dc06ca76eeafde7246af42d2e6697c3cc1dcd6f655c71` | KEEP |
| `lib/Std.Sys.Process/src/windows.buk` | `6631c5bdaca70e82aadc17be4096af62910275ef61dbf7bc3ca590cb17d7f2ab` | KEEP |
| `lib/Std.Sys.Scheduling/src/linux.buk` | `356aa5222483c83d6f5ed4fac2dfcb845edd13e19779740b08210317217f0161` | KEEP |
| `lib/Std.Sys.Scheduling/src/windows.buk` | `59ea84059397c83f0dc5dffeef8d87bfdb2c36052f3b973ec7ca27c6e051e03f` | KEEP |
| `lib/Std.Sys.Sync.Mutex/src/linux.buk` | `7fd7698a1c5a665597e1508dfcab272ab2808cbc1ef665e3477933a6c3b864b8` | KEEP |
| `lib/Std.Sys.Sync.Mutex/src/windows.buk` | `b59e0969e6a5a862f52b9ec0a26387cbc2981cf946eea13ff409b8df2c1f8eda` | KEEP |
| `lib/Std.Sys.Sync.RwLock/src/linux.buk` | `1caef0bbea6c3e8deacf08365743ec8b7bec2089d9203282c469427efc9db300` | KEEP |
| `lib/Std.Sys.Sync.RwLock/src/windows.buk` | `566c13c1737e0fabde48e88a6163332790f5cedebbf4c9d9c75f170f110aa3e3` | KEEP |
| `lib/Std.Sys.Threading/src/linux.buk` | `9176802cd5d81eb5f635b79c2ec147908a7cf78e88813f9f24eaaa7172e799ca` | KEEP |
| `lib/Std.Sys.Threading/src/windows.buk` | `071f290b2fdb2dcd68534f28bc53b10e1be12ddbc5771ff987c00313d14851db` | KEEP |
| `lib/Std.Sys.Time/src/linux.buk` | `ba38c9606339ce65206038e7663ca06bfda7d48e4261dae23f561ea2b2a0072b` | KEEP |
| `lib/Std.Sys.Time/src/windows.buk` | `717382dc5d9720f8e7068492e600e7e1506eb7156b4b92bed3d8fae30eb38e34` | KEEP |
| `lib/Std.Testing/src/testing.buk` | `b7324bbaf8761f7035b01b3db5ec5e576ede90bbec2462e3f3b18d345ea17814` | KEEP |
| `lib/Std.Thread/src/thread.buk` | `12e2c0cd59b4b3db86a8be1f18d358e7546f856a83f6c8a69663aea7efc6ff71` | KEEP |

## Future generator-based Iterator modernization

The owner accepted [CORE-GENERATOR-001](../generator-iterators-plan.md) on
2026-09-16. After ordinary generic/static opaque results and the complete
generator ownership/import lane qualify, replace eligible handwritten adapter
state/conformance boilerplate with the [prospective source](../generator-iterators-plan.md#prospective-source-after-modernization).
Preserve exact callback modes, local Error selection, retryable failure and
nonfused None, capture cleanup, resource/lending/partition relations and native
behavior. Copy examples are not evidence for resource items. Collect remains
an ordinary terminal with its reservation/failure ordering. Remove replaced
structs/helpers in the migration, not through compatibility aliases. Broader
Std subsystems, algorithms, collections and OS integration still get their
separate concrete roadmap once their language dependencies mature.
