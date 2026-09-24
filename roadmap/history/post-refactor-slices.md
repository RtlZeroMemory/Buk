# Post-refactor publication slices

**Authorized sequence, 9 September 2026.** Compiler baseline: `64e8614923fe23a92f89d15e39a8858af23ef13c`; the preparation publication and earlier completed slices are later descendants. Use the actual clean origin/main at dispatch. Read the [shared worker/dispatch contract](../autonomous-product-execution-goal.md) and only the assigned slice plus its semantic owners. This document owns concrete task acceptance; [roadmap](../roadmap.md) owns relative scheduling. It does not redefine frozen semantics.

| Task slice | Strategic group | Ordered outcomes | Root profile |
| --- | --- | --- | --- |
| S01 | 1. Ordinary source | Remaining CORE-CONST-001 → full CORE-INDEX-001, including the HIR state investigation | semantic-generics-interfaces, with index/ownership/Panic/native/projection obligations |
| S02 | 1. Ordinary source | CORE-INFERENCE-001 A → B | semantic-generics-interfaces |
| S03 | 2. Streaming IO | CORE-IO-002 → CORE-IO-003 | stdlib-core |
| S04 | 3. Conformance/numeric | CORE-CONFORMANCE-001 → CORE-NUMERIC-001 A | semantic-generics-interfaces |
| S05 | 3. Conformance/numeric | CORE-INFERENCE-002 → CORE-NUMERIC-001 B | semantic-generics-interfaces |
| S06 | 4. Direct callables | CORE-CLOSURE-002 | advanced-concurrency |
| S07 | 5. Storage/Std | CORE-STORAGE-001 → CORE-SCRATCH-001 | semantic-storage-reclaim |
| S08 | 5. Storage/Std | Entire implemented STD-MODERN-001 and strict integration | stdlib-core |

Each row is one fresh task and one substantial publication. S05 used gpt-5.6-sol/high. The current owner override assigns S06 gpt-6-astra/low and S07-S08 gpt-5.6-sol/medium. A/B labels within a semantic outcome describe implementation order, not extra tasks or gates. This schedule supersedes older constituent/package-by-package publication wording in the accepted amendment plans for this authorized queue. Keep every constituent's acceptance and triggered profile obligations. One root receipt never excuses a missing required lane. No routine intermediate reviews, full towers, commits or pushes per helper or milestone. If a real dependency requires a separate complete repair publication, report that reason to the coordinator; do not invent extra slices merely because files, time or context grew.

All criteria below are required for the assigned slice, with honest target qualification. Work through compactions until the whole row is done; a buildable partial stage is not completion. The common stop point is verified publication and handoff to the coordinator. No worker starts another row.

## S01 — Complete constants and ordinary checked indexing

**Goal:** finish the frozen bounded constant surface needed by implemented Std and ordinary expression/place indexing end to end. Resolve the suspected HIR index ownership-state gap with a reproducer and root-cause repair if confirmed. Stop after this combined publication.

**Read:** [const checkpoint](core-const-001.md), [published extents](core-const-type-extents.md), [index admission](core-index-admission.md), constant/index sections of [Std modernization](../stdlib-modernization-plan.md), [metaprogramming](../../language/metaprogramming.md), [arrays](../../language/arrays.md), grammar/types and ownership/cleanup owners. Existing repair evidence in [the reconciliation](strategic-reconciliation-64e8614.md) is reusable; do not replay it.

**Implementation order and owners:**

1. Reuse source Parser and `Binding/ConstantBinding.fs`, `DeclarationCompletion.fs`, `TypeSyntaxBinding.fs`, `TypeDefinitions.fs`, `InterfaceBinding.fs`/`ConformanceBinding.fs`, and `Meta.fs`. Finish required enum/attribute/default/const-argument positions, exact associated selection and dependent defaults/values after substitution. Preserve normalized type/value identity through existing projection/import owners. The already published scalar/module/local/inherent, scalar associated initializers, repeat counts, named fixed extents and SmallList capacities are regression anchors.
2. Route the packing-attribute numeric operand through the ordinary typed const path; then apply the existing positive power-of-two rule. Trace other admitted numeric static positions rather than fixing only this visible string parser. Keep one evaluator, exact type/target checks, declaration lexical scope, dependency completion and diagnostic provenance.
3. Extend `PlaceBinding` and the existing expression/parser route for ordinary indices and applicable nested/general receivers and element stores. BodyBinding retains ordered state/declaration demands. Update HIR expression/ownership facts and verifiers, MIR lowering/materialization/borrow/value/flow verification, projection generic closure and LLVM primitive lowering together as required. No opaque admission bypass or backend syntax/type recovery.
4. At `HirSmallListSet` in `HirOwnershipVerification.fs`, test an index that consumes an owner and a later value/use that tries to reuse it. Independently mutate typed HIR, and add a source neighbor. The current helper restarts from pre-index availability. Confirm or disprove the suspected gap before changing it; if confirmed, pass the resulting state through the shared helper and inspect every caller, including ListAdd/ListAddReserved. Document the invariant, not a special-case patch.

**Binary acceptance:**

- Every already-admitted numeric static position required by implemented Std accepts meaningful typed named constants through the same evaluator. Required dependent/generic values and defaults normalize after exact substitution; associated selection works in ordinary and required-const contexts. Equivalent values share normalized identities; changed exported values/dimensions invalidate dependents. An acceptance inventory names the admitted positions/types and any later general Meta features explicitly.
- Invalid width/target, overflow (including intermediate arithmetic), negative/invalid dimensions, packing constraints, missing/ambiguous dependencies, cycles and exhausted/cancelled work reject deterministically without a successful partial cache or artifact. Invalid defaults do not become valid because an override exists. No host-width truncation or unconditional evaluation of a short-circuited branch.
- Local, field, nested and applicable general receiver indexing accepts `values[index + step]`, parentheses and calls. Generic argument brackets remain unambiguous. Index type is exact usize; signed or unrelated nominal types do not slip through. Statically invalid indices reject; dynamic failure is controlled bounds Panic with correct cleanup.
- Receiver then index evaluate once in source order. Failure or checked-arithmetic overflow precedes memory access. Temporary backing, returned views, alias overlap and Change element stores obey ordinary lifetime/authority rules. Reject direct Take holes and silent destruction of resource elements. Zero/exact-last/one-past and large indices have independent expected results.
- Source, independently malformed HIR/MIR, source-present and source-deleted generic consumers agree. Record same-process versus fresh-process and actual OS accurately. Retain checked StringView branch-before-load regressions and prove the ownership-state investigation with recorded tests or a concrete disproof.
- Touched production Buk uses the source/Std standards and semantic constants; update meaningful consumers that demonstrate the new forms. Leave full Std sweep for S08. Report mode remains until that sweep; no numeric-policy weakening.

**Review focus:** semantic/const identity and failure caches; index lifetime/evaluation/native guards and independent verifier checks; projection/evidence/maintainer comprehension plus source ergonomics. Run focused checks on coherent changes, then one semantic-generics-interfaces terminal S3 carrying all required index/Panic/ownership/native obligations. No full CTFE, derive/expand, new widths, delayed literal defaulting, inference rewrite, Iterator or Runtime breadth.

## S02 — One local inference path for calls and construction

**Goal:** complete both parts of CORE-INFERENCE-001 using one bounded expected-type/equation mechanism. S01 is published first. Preserve current literal commitments; S05 owns delayed integer defaulting.

**Read:** [inference plan](expression-local-inference-plan.md), [language inference](../../language/inference.md), [closure freeze](../principal-closure-authority-inference-freeze.md), [source ergonomics](../../language/source-ergonomics.md). Main owners are `Binding/ExpressionInference.fs`, `ArgumentBinding.fs`, `ClosureBinding.fs`, `ConstructionBinding.fs`, `PatternBinding.fs`; BodyBinding sequences real evaluation and ownership once. Use existing normalized HIR/MIR/projection and explanation/query owners.

**Order:** A selects callee/argument mapping, gathers independent type evidence across the whole expression, propagates expected fields/tuples/aliases/returns/nested calls, and resolves ready callbacks with known inputs/output equations. B reuses the same mechanism for selected nominal products/cases/factories and explicit solved match-arm anchors. No second solver or callback-specific replay of ownership binding.

**Binary acceptance:**

- Value-before-callback and reversed named callback-before-value calls select identical declarations/substitutions. Their actual argument/capture effects retain each source order. Replace the old named-order rejection with complete positive/conflict/ownership regressions, not merely a removed diagnostic.
- Expression/block callbacks infer outputs from known inputs; a two-callback chain propagates outputs to inputs in either named order. Nested callback returns stay local. Missing/cyclic inputs, conflicting results and unanchored alternatives reject with useful source reasons.
- Expected field/tuple/return-alias/nested-call context avoids artificial helper locals. Only a selected nominal constructor/factory or an explicit solved match arm anchors its family/type. Equivalent arm order gives the same principal result; conflicts reject. Unqualified cases do not search globally for a family. Separate unanchored bindings may still need annotations.
- Explicit type/capture pins, source-order Take/borrow conflicts, failed argument construction, MustDrop pre-entry cleanup, native failure identity, exact Never and Direct/Suspending distinctions remain intact. Do not bind values twice to discover types.
- Paired explicit/inferred programs agree in normalized identity, source-free behavior and native outcomes. Explanations identify actual evidence origin. Bounded deterministic work and cancellation cover nested/wide calls and callback chains; partial failure never publishes success. A fresh adequately budgeted request succeeds after a cancelled attempt where the source is valid.

**Gate/non-goals:** one semantic-generics-interfaces S3 with triggered ownership/Panic/projection/native/query obligations; three independent reports cover equations/termination, order/authority/cleanup, and projection/source ergonomics. No cross-statement inference, open-ended constraint/associated search, ownership escalation, common-error search or literal retargeting.

## S03 — Real synchronous byte streaming

**Goal:** deliver Writer/WriteAll and caller-buffer Reader-to-Writer Copy as one usable IO outcome, then stop.

**Read:** IO acceptance in [6bf09679 reconciliation](strategic-reconciliation-6bf09679.md), [platform IO](../../std/platform-io.md), source/Std standards and Std skill. Use `lib/Std.IO`, `Std.Platform`, both `Std.Sys.Console` target routes and the existing `Std.Sys.Files` readers. Repair compiler owners only for reproduced prerequisites. Full defaults/From are not artificial dependencies: explicit nominal conformance and deliberate side-specific failures suffice.

**Order:** count-returning byte Writer and Output integration → WriteAll short-progress loop → Copy with caller-owned nonempty buffer → real binary File-to-Output and generic imported consumers. Existing Unit-returning Output.Write/WriteBytes are not already the Writer contract.

**Binary acceptance:**

- Scripted independent byte/call oracles cover short writes, empty input/no native call, nonempty zero progress as typed failure, invalid overcount as invariant Panic, and later failure after an observable prefix. Original Copy/MoveOnly/MustDrop associated-error payloads survive with correct ownership and call-only backing.
- Copy validates its buffer before IO, drains each positive read fully before another read, treats zero read as EOF and returns the exact success total. Side-specific errors preserve original payload; a failed native call never fabricates a known transferred-byte count. Checked totals and controlled exits obey cleanup.
- Native binary file/stdout bytes match an independent fixture; source-present and source-deleted generic adapters agree. Qualify both existing target source routes and record actual Windows/Linux native evidence separately. No hidden allocation/scratch, new wrapper family or writable-file dependency.

**Gate:** stdlib-core with actual native/FFI/projection/ownership obligations; three reports cover byte/progress oracles, error/borrow/cleanup semantics and API/source ergonomics/evidence. All new Std numeric values use meaningful constants.

## S04 — Stable nominal dispatch and consuming From

**Goal:** complete CORE-CONFORMANCE-001 and CORE-NUMERIC-001 part A together, so the selected conversion protocol is stable before numeric/defaulting expansion.

**Read:** [composition amendments](../abstraction-composition-plan.md), conformance/numeric sections of [modernization](../stdlib-modernization-plan.md), language generics/interfaces, failure, evolution and callables. Use Binding ConformanceBinding/ConformanceDeclarations/DeclarationCompletion/InterfaceBinding/MemberBinding and Specialization; HIR/MIR call/ownership/failure contracts; ProjectionConformanceVerify/Contracts/ApiDiff/GenericVerify/Bundle/Rehydration; Kernel, ABI/native consumers.

**Order:** nominal fulfillment and bounded defaults → producer-selected identity/kind and API evolution → consume From parameter and all dependent boundaries atomically → migrate real scalar/error users. Current Look tests are old protocol constraints, not the final target.

**Binary acceptance:**

- Explicit witness wins. Otherwise a unique exact compatible accessible inherent method wins. Ambiguity or a nonempty incompatible accessible set diagnoses; a default is chosen only from a genuinely empty set. Exact substituted signature, modes, failure/execution/effects and receiver rules are checked. Conditional/default bodies remain bounded by the accepted contract.
- Export/import carries the producer-selected target and fulfillment kind. Downstream code cannot silently reselect after a dependency change. API diff distinguishes selection changes from same-target implementation-body changes; generic source-free dispatch has native parity.
- From consumes the source consistently through Kernel identities, binding, independently checked HIR/MIR, failure transport, projection and native lowering. Owned error/resource payload moves exactly once. Borrowed destination backing cannot outlive a consumed source. No inserted Clone, Retain, allocation or dropped cleanup obligation.
- Implicit conversion admits only the selected safe Direct, infallible, pure, noalloc, no_panic, no_trap operation. Explicit conversion retains ordinary effects/failure behavior. Reject ambiguous or ineligible implicit candidates without silently finding another chain; identity conversion remains direct.

**Gate/non-goals:** one semantic-generics-interfaces S3 with ownership/Panic/native/FFI/projection obligations; three reports check selection/evolution, conversion resource/effect behavior, and source ergonomics/architecture/evidence. No structural conformance, conversion chains, new integer-defaulting rule or floating execution. Mark NUMERIC A fulfilled separately; NUMERIC as a whole still awaits S05.

## S05 — Exact integer inference and native conversions

**Goal:** complete CORE-INFERENCE-002, then CORE-NUMERIC-001 B against the consuming protocol from S04.

**Read:** delayed-defaulting section of [inference plan](expression-local-inference-plan.md), numeric section of [modernization](../stdlib-modernization-plan.md), language inference/types/metaprogramming/unsafe-ffi. Extend existing ExpressionInference/NumericBinding/Meta and builtin/conversion/ABI/native owners. Reuse S02's equations, never a separate literal solver.

**Binary acceptance:**

- Merge equality classes before defaults, use exact local concrete/expected anchors, and default the remaining integer classes simultaneously and deterministically. A fixed local/const/parameter never retargets. Equivalent evidence order is stable; conflicts and out-of-range literals diagnose without implicit widening or common-type search.
- Preserve the canonical paired examples: `Same(0, |item| item)` succeeds; the unanchored `Pick(0, |item| byte, 0)` conflict remains after simultaneous defaults; explicit/expected u8 anchoring succeeds. `[0, byte]` anchors to u8; `[256, byte]` rejects. `[250 + 10, byte]` uses checked u8 runtime arithmetic and Panics; required `const Sum: u8 = 250 + 10` rejects overflow. Every intermediate uses the resolved width, not wider arithmetic followed by a cast.
- Complete the admitted integer exact From, checked TryFrom and destination-width Truncate matrix, nominal parity, signedness/boundary neighbors, usize target width and native count/error-sentinel bridges. Migrate Linux console SignedCount's temporary-array/unsafe representation workaround through the proper conversion owner. Follow actual callers and retain error interpretation before converting native signed counts.
- Explicit and inferred references agree in typed IR, public identity, generic source-free results and native checked behavior. Controlled overflow cleans up exactly once. Target-specific/source-only evidence is distinguished from actual native execution.

**Gate/non-goals:** semantic-generics-interfaces S3 with triggered Panic/FFI/projection/native lanes and three independent reports on inference/defaulting, arithmetic/native boundaries and evidence/ergonomics. No new float execution, universal casts, conversion chains or new widths merely to widen this slice.

## S06 — Direct callable contracts without adapter ceremony

**Goal:** complete CORE-CLOSURE-002 for admitted ordinary/Thread/implemented Runtime boundaries, using S02 context and S04 selected Discharge directly.

**Read:** callable section of [modernization](../stdlib-modernization-plan.md), [callables](../../language/callables.md), closure freeze, composition/source-ergonomics owners and existing Thread/Runtime contracts. Use Binding Closure/Argument/Concurrency/Execution, HIR/MIR callable/ownership contracts, NativeThreadPlan and runtime physical plans, LlvmCallables/LlvmConcurrency, Std.Thread and affected implemented Runtime consumers.

**Binary acceptance:**

- Existing callable outer Change is explicit; fresh lambdas obtain parameter/authority context from the expected callable. Aliases, return/generic context and scoped versus escaping meaning compose without relay locals or duplicated authority modifiers. Explicit capture pins remain meaningful and cannot silently escalate ownership.
- Repeatable/one-shot captures, partial argument/pre-entry failure, rejection of a retained body, and successful acceptance each have exact ownership/discharge results. A rejected retained body is discharged once; an accepted body is not discharged twice. Custom/default selected Discharge agrees across source, verified IR, projection and native execution.
- Std.Thread's ThreadScopeBody/Discharge relay and trusted callback adapter are replaced at the authenticated direct Discharge owner. Remove displaced declarations/callers, not just inline their modifier stacks. Remove namespace-only carriers where the accepted module API supplies their role. Preserve genuine opaque handles/resources and useful repeated semantic aliases.
- Resolve the existing struct-backed closed-callable HIR058 restriction for an already-admitted Runtime Scope boundary if it is part of this direct-contract path; preserve the test as a positive/negative ownership pair. Do not broaden this into absent Runtime or advanced/owned/suspending erasure. Any genuinely separate erasure dependency must be identified with the exact consumer gate, not hidden by marking this required boundary complete.
- Real scoped Thread behavior and affected existing Runtime consumers pass native and source-free tests with unchanged containment/crossing/cleanup. Explanations and public docs teach the resulting ordinary source.

**Gate:** advanced-concurrency S3 with actual required native/ownership/projection/runtime checks; three reports collectively cover authority/lifecycle, authenticated producer/verifier/native contracts, and API/source ergonomics/maintainer documentation. No general callable boxing family or Runtime completion claim.

## S07 — Honest storage and bounded explicit Scratch

**Goal:** finish CORE-STORAGE-001 then CORE-SCRATCH-001 through existing allocation/storage owners; prepare the final Std sweep.

**Read:** storage/Scratch sections of [modernization](../stdlib-modernization-plan.md), [memory/storage](../../std/memory-storage.md), language memory-allocation, effects-capabilities, arrays and unsafe-ffi. Use Binding Storage/effect/execution owners, MIR materialization/borrow/cleanup/admission, Codegen layout/ABI/runtime plans, LlvmStorage and existing compiler explanation/service paths.

**Binary acceptance:**

- noalloc permits inline/compiler reservation and forbids Allocate/Resize through any allocator. Inline ownership is not a promise of a final machine stack placement. Environmental stack exhaustion retains its specified fatal meaning; no hidden heap fallback or controlled-Panic fiction.
- Explain known target semantic storage/unknown recursive or foreign contributions without claiming exact optimized stack-frame bytes. Repeated bounded lexical loop storage reuses/resets bounded storage instead of accumulating allocations per iteration. Raw Offset uses element units and preserves authority/provenance/extent; one-past formation is distinct from dereference.
- Explicit lexical Scratch uses a typed required-const usable capacity and a named explicit allocator value. It never implicitly overrides StorageDestination, falls back, escapes or crosses suspension. Alignment padding consumes capacity; metadata is accounted separately; monotonic reclaim does not replenish the cursor. Resize follows the frozen reuse/new-region rules.
- Zero/exact/one-over capacity, alignment pressure, repeated allocation, resize/reclaim, nested regions, generic/source-free cases and controlled exits have independent capacity and ownership oracles. Cleanup runs while backing is valid; reject views/owners that would escape and activation across suspension.

**Gate/non-goals:** one semantic-storage-reclaim S3 with triggered allocation/Panic/native/projection obligations; three reports on effect/storage guarantees, lifecycle/alignment/native behavior and explanations/source ergonomics. No new stack collection, implicit allocator or ownership-destruction fallback.

## S08 — Entire implemented Std as final ordinary Buk

**Goal:** complete STD-MODERN-001 across every implemented package and source/target variant, then stop the authorized queue. Earlier touched-file migrations do not satisfy this slice.

**Read:** full [modernization acceptance](../stdlib-modernization-plan.md), both source standards, Std skill, relevant Std/language owners and current capability ledgers. All S01–S07 required outcomes must be published first; a real compiler gap forcing forbidden ceremony is repaired at its owner within this acceptance, not excused.

**Order:** dynamically discover manifests/source roots/generated production sources → Kernel/Memory → all Sys variants → IO/Platform/Json → implemented Thread/Sync/Runtime → Testing/affected consumers → one whole-tree strict integration. These are internal coherent package stages with focused checks, not per-file/package publication gates.

**Binary acceptance:**

- Every discovered source/API is inspected against final conventions and either modernized or explicitly recorded inspected-clear. Inventory contains content hashes and meaningful dispositions, includes additions/renames/generated production sources, and does not use the historical 19/30 counts as an allowlist. Keep prospective self-hashing whole-tree evidence in ignored attestation artifacts and immutable prior receipt references.
- Every Std numeric value is expressed through meaningful typed role-named constants. Numeric literal tokens occur only in meaningful const initializers. No Zero/One catalog, suppression, hiding runtime work in a const, cast workaround, frozen baseline allowance or unfinished target exclusion.
- Same-domain failures propagate directly; ordinary suspension returns semantic values; storage builders use Build; expected callable/type/relation inference removes redundant ceremony; allocation/clone/erasure/resource mechanisms remain only where their unique semantics are needed. Public and internal implementations agree. Document the reason for any deliberate power-road spelling.
- Compiler-backed strict numeric policy actually executes with zero violations and complete source/target qualification. `numeric-policy -Check -Output` only checks report freshness; it does not regenerate or qualify. Change both semantic-generics-interfaces and stdlib-core numericPolicyMode from report to strict only with this real evidence. Keep standard hashes and strict checks enforced in harness publication; never weaken an already strict profile.
- Existing package consumers and generic source-deleted APIs retain semantics after source/API migration. Qualify all supported source targets; record actual Windows/Linux native behavior separately and keep any unavailable required native evidence explicitly open. A failed available test must be repaired, not relabeled unavailable. No remaining required modernization/standards finding can be reported complete.

**Gate:** three independent reports collectively cover cross-package/API correctness, numeric inventory/harness/source-free evidence and full source ergonomics/maintainer clarity. One stdlib-core terminal S3 with actual triggered runtime/native/FFI obligations and strict integration. Entire implemented Runtime source is included; absent future Runtime/Iterator/advanced-erasure APIs are not invented. On verified publication, return final queue outcomes and still-open product lanes to the coordinator; launch nothing further.
