# Buk long-term design and product improvements plan

**Date:** 2026-09-05  
**Status:** ratified by the project owner on 2026-09-05; canonical topic owners carry accepted contracts. Ratification is not implementation evidence.  
**Product focus:** native infrastructure and data-processing tools, selected by the project owner.  
**Planning scale:** several release increments; sprints below group work by theme. The roadmap alone owns execution order.  
**Purpose:** define the design choices and executable evidence that could justify an excellent Buk product. A “9/10” rating remains a human judgment, not a machine state or a promised result.

## 1. Product contract and relationship to existing work

Ratified product statement:

> Buk is a memory-safe native language with predictable resource costs and contracts that people and tools can reason about locally.

The design objective is **minimum total reasoning burden for the capability a program actually requires**. Total burden includes writing, reading, diagnosing, verifying, operating, and changing the program. Source length alone is insufficient. Explicit authority remains valuable; repeated compiler ceremony is a defect to investigate.

The first product audience builds parsers, indexers, filesystem tools, asset/data pipelines, and bounded concurrent workers. The product must make that work pleasant through public packages, without private compiler knowledge. The initial proving targets are the existing Windows x64 host and an independently completed Linux x64 lane. Other accepted targets remain scheduled by the canonical target policy; this plan makes no new support claim.

Phase 8 remains active. The [reconciliation at 6bf09679](history/strategic-reconciliation-6bf09679.md) verifies the five newer publications and records a distinct returned-borrow/store gap, native process ownership defects and incomplete implication of interface prerequisites. The subsequent repairs and named-extents checkpoint have published through `b53f2ebc`. The owner now places [compiler modularization and maintainer documentation](compiler-modularization/plan.md) before remaining feature work. After that refactor, the accepted product program delivers Writer/WriteAll plus caller-buffer Copy, completes the bounded constant/index/conversion/callable/storage work in [the modernization plan](history/stdlib-modernization-plan.md), and finishes with an exhaustive modernization of the implemented Stdlib under [its code standards](../development/buk-stdlib-code-standards.md); earlier baseline, resource, explanation, plain whole-store and closure-admission acceptance must not be replayed. [The roadmap](roadmap.md) alone owns live execution order. Direct sequential IO requires its actual compiler contracts, while higher-order products need the relevant closure matrix. [The advanced-concurrency completion plan](advanced-concurrency-production-completion-plan.md) retains every unfinished synchronization, runtime, packaging and Beacon obligation. This plan owns product rationale and acceptance; canonical topic documents own exact semantics. Its thematic sprint numbers are not a competing schedule.

Required policy remains [agent workflow](../development/agent-workflow.md), [validation](../development/validation-policy.md), [goal authoring](history/goal-authoring.md), [F# standards](../development/fsharp-code-standards.md), [Buk source standards](../development/buk-code-standards.md), and [AI guidance](../AI.md). One writer edits; reviewers remain read-only. Every production Buk/API increment receives an explicit Buk-source ergonomics review.

### How to read examples

- **Frozen target:** already owned by a language/Std document; the example does not claim current compiler support.
- **Ratified amendment:** accepted target semantics, with implementation and any stated evidence gate still required.
- **Application sketch:** helper/type names illustrate a real application boundary; the sprint must turn it into a complete checked fixture before advertising it.
- **Existing API composition:** uses public declarations found in the current tree; snippets are not claimed to have been compiled during preparation of this document.

All complete examples promoted into user guidance must compile through the normal package and source-free routes. A design fragment must never be used as evidence that an API exists.

## 2. Ratified decisions

The owner's 2026-09-08 [composition amendments](abstraction-composition-plan.md)
refine LT02/LT05/LT06: consuming From with checked implicit eligibility, predictable
conformance fulfillment and dispatch evolution, expected callable construction,
precise erasure boundaries, and an evidence-gated Map/Collect Error-target
experiment. The live roadmap places required protocol repairs before numeric
breadth/final Std migration and absent Iterator/owned-erasure work at its actual
consumer gate. The amendments neither interrupt the active const publication
nor promote implementation evidence.

| ID | Decision | Classification | Principal owner |
| --- | --- | --- | --- |
| LT01 | Optimize total reasoning burden while retaining visible authority and cost | Product/evolution amendment | [Constitution](../language/constitution.md), [evolution](../language/evolution.md) |
| LT02 | Keep principal local inference and optional deliberate public ceilings; make contract changes explainable | Enforce existing design | [Source ergonomics](../language/source-ergonomics.md), [evolution](../language/evolution.md) |
| LT03 | Complete normal control/numeric/array semantics; evaluate one restricted `if` expression | Existing contracts plus bounded syntax amendment | [Control](../language/control-patterns.md), [grammar](../language/grammar.md), [arrays](../language/arrays.md) |
| LT04 | Keep storage reclamation separate from semantic cleanup; capture resource policy once | Enforce existing design | [Ownership](../language/ownership.md), [memory](../language/memory-allocation.md) |
| LT05 | Complete owner/view, sink, and Iterator composition before adding convenience families | Enforce/reconcile existing design | [Platform IO](../std/platform-io.md), [iteration](../language/iteration.md), [formatting](../std/formatting.md) |
| LT06 | Deliver the existing bounded From derive early within the admitted meta sequence; retain deterministic error composition | Existing design; sequencing recommendation | [Derivation](../language/derivation.md), [failure](../language/failure.md) |
| LT07 | Locks acquire through Look, capture explicit stable storage and Discharge, and return rejected ownership | Lock-construction amendment plus existing safety law | [Synchronization](../std/synchronization.md), [ownership](../language/ownership.md) |
| LT08 | Give humans, CLI, editors, and agents one truthful contract/repair service | Existing architecture plus service-contract extension | [Services](../compiler/services-tooling.md), [diagnostics](../compiler/diagnostics.md) |
| LT09 | Bound compiler work and measure small-edit latency | Existing architecture plus resource-budget policy | [Queries](../compiler/query-engine.md), [incrementality](../compiler/incremental-compilation.md) |
| DIST-001 (formerly LT10) | Distribute source-free libraries through the existing package route and explicit persistent producer trust | Previously unspecified artifact/trust amendment | [Packages](../language/modules-packages.md), [projection](../compiler/projection-interface.md) |
| LT11 | Complete one real structured-concurrency product before broader runtime power | Sharpen existing acceptance | [Runtime](../std/runtime-async.md), [async](../language/async-execution.md) |
| LT12 | Measure independent human/AI task outcomes and realistic product performance | Evidence-method amendment | [Dogfood](../development/dogfood.md), [benchmarking](../optimization/benchmarking.md) |

All LT01–LT12 commitments and dependency gates are accepted. LT03 ratifies evaluation of the restricted-if candidate; source admission remains conditional on the readability gate in the control owner. No capability state advances from this ratification alone.

Superseded 2026-09-24: these LT01–LT12 identifiers are not
[decision log](../development/decision-log.md) IDs. Decision-log D3 withdraws the
restricted-if readability gate, D9 makes explicit platform authority a designed
refinement rather than a prerequisite, and this plan's source-free distribution
item is tracked as DIST-001 (parked by P7).

## 3. Design choices, code, and rationale

### LT01–LT02: Local reasoning and stable public meaning

Keep Look as the ordinary mode, explicit `change` and `take`, one forwarded StorageDestination, nominal conformance, and principal local generic inference. Do not introduce global candidate search, implicit Clone, ownership transfer without explicit consuming intent, or mandatory public modifier stacks.

The ratified [closure authority amendment](principal-closure-authority-inference-freeze.md)
infers closure capture and contextual parameter modes from one principal result.
Actual mutation/transfer use sites retain `change`/`take`; no authority is
silently strengthened to satisfy escape or crossing. Explicit lists remain for
intentional pinning and Copy snapshots. This is accepted design, not a claim
that the current parser/binder already implements it.

**Frozen target, application sketch:** `ReadHeader`, `ReadPayload`, and `Assemble` below belong to one decode domain; each allocating helper declares the same forwarded storage role.

```buk
export func Decode(
    Span[u8] bytes,
    in: Allocator storage,
): Document fails DecodeError
{
    let header = ReadHeader(bytes);
    let payload = ReadPayload(bytes, header);
    return Assemble(take payload);
}

let document = Decode(bytes, in: arena);
```

The caller chooses storage once. Internal ownership materialization forwards that choice, and same-domain failure propagates without forwarding catches. `take payload` is meaningful authority, not removable verbosity. An auxiliary scratch allocator remains an ordinary explicit value; it never becomes a candidate merely because it is named `scratch` or is nearby.

Public facts are normalized into `.bki`. A body edit that preserves the published contract preserves `PublicContractHash`; an edit that changes inferred public borrowing, failure, allocation, execution, or crossing is a real API change and must be reported. Private implementation changes still invalidate code/executable consumers that actually depend on them. This is not a guarantee that every private edit avoids every rebuild.

**Frozen target, deliberate boundary:**

```buk
export func CountRecords(Span[Record] records): usize [noalloc]
{
    var count: usize = 0;
    for record in records
    {
        if record.Selected { count = count + 1; }
    }
    return count;
}
```

The ceiling is justified when downstream users require it. Ordinary helpers omit it. Adding allocating behavior must produce a diagnostic at the original cause with the violated ceiling attached; the compiler must not compensate by weakening the contract or generating distant cascades.

**Acceptance:** terse/explicit and source/source-free normalized equality; unaffected inference after declaration reordering or unrelated conformances; genuine ambiguity requests only missing information; changed guarantees appear in API diff; a contract-preserving private edit cuts off semantic dependents. Owner locations: `src/Buk.Semantics/Binding.fs`, `Execution.fs`, `ProjectionContracts.fs`, `ProjectionApiDiff.fs`, and `src/Buk.Compiler/CompilerSession.fs`.

**Why this improves the product:** ordinary edits become predictable, and both humans and agents can determine consequences from local contracts.

### LT03: Finish ordinary syntax, then consider one Boolean value expression

Complete `not`, short-circuit `and`/`or`, `is` dominance, signed-width negation, nominal Eq/Ord operator dispatch, and normalized const array expressions under their current owners. These are baseline obligations, independent of new sugar. Named/computed array extents depend on CORE-CONST-001, the first bounded delivery of task 7.1's same canonical evaluator; task 1.3 completes the earlier operators and literal-extent behavior without introducing an array-only evaluator.

**Frozen target:**

```buk
if arguments.Get(1) is .Some(mode)
    and arguments.GetPath(2) is .Some(left)
    and arguments.GetPath(3) is .Some(right)
{
    return RunMode(mode, left, right);
}
return Usage();
```

Each successful binding reaches later `and` operands and the success block. It never escapes through `or`, negation, a failure branch, or beyond the `if`. Short-circuiting applies to side effects, failure, and ownership transfer as well as Boolean values.

**Ratified experiment: restricted `if` expression, pending its admission gate.**

```buk
let label = if equal { "equal" } else { "different" };
let policy: ParsePolicy = if strict { .Strict } else { .Lenient };
let limit = if small { 16 } else if medium { 64 } else { 256 };
```

Recommended exact contract:

1. In value position, `if` requires `else` and every value branch contains exactly one expression, with no terminating semicolon or preceding statement list.
2. `else if` is recursive conditional expression syntax. Conditions and branch expressions use the existing expression grammar.
3. The condition executes once; only the selected branch executes. Branches use the existing match join for types, Never, ownership, loans, failure, effects, and execution. Expected-type `.Case` works under that same rule.
4. No new implicit value conversion or failure-conversion rule is introduced; existing single-direct-From typed-failure propagation remains unchanged. There is no common-base search, anonymous failure union, new ownership rule, or runtime mechanism.
5. Existing statement `if` remains statement control. General blocks do not acquire tail values; multi-statement function bodies retain explicit return. Empty statement blocks are not value branches.
6. The completed conditional is a primary expression and follows ordinary postfix/`catch` precedence. After the final closing brace, a postfix operation or outer catch applies to the complete `if`/`else if` chain. A catch inside a braced branch remains local to that branch. Parentheses remain available for grouping, without an if-specific requirement.
7. The syntax lowers through existing verified join machinery and retains a source origin for diagnostics; no extra MIR execution family is created.

**Admission experiment:** compare three real value-selection sites in Rift/data-processing source against equivalent Boolean matches. Use unfamiliar readers, include an ownership/failure case, record comprehension errors and time, and retain the result even if it rejects the proposal. Adoption requires a clear readability benefit without worse semantic comprehension. After adoption, canonical style prefers conditional expressions for Boolean value selection and match for algebraic partitioning; existing Boolean-match advice is reconciled. Equivalent user code does not acquire subjective compiler warnings.

**Acceptance:** condition/branch event traces, one Never arm, target typing, `take` in one/both branches, partial initialization cleanup, invalid borrowed escape, explicit await, existing direct-From failure propagation, postfix/outer-catch scope across an else-if chain, malformed/missing else recovery, formatter idempotence, and source-free contract equality. Reject `if c { let x = F(); x } else { G() }` in value position. No `then`, `?:`, new guard family, or general tail-expression migration accompanies this amendment.

**Why:** elementary operations become dependable; the optional sugar is assessed for human value without expanding general control semantics.

### LT04–LT05: Quiet ownership storage and composable Std

Keep the semantic collection split: `[T; N]` is exact inline length; SmallList is bounded inline/no-spill; OwnedArray is fixed runtime length; List owns growth; Span/MutableSpan expose borrowed access. Exact N appears in a public algorithm only when the algorithm requires it. Never repair collection usability by silently spilling, cloning, or adding recursive destruction.

**Frozen target:**

```buk
const HeaderBytes: usize = 16;
let header: [u8; HeaderBytes] = [0; HeaderBytes];
let workspace: [u8; HeaderBytes * 2] = [0; HeaderBytes * 2];

for record in records.Mut()
{
    Normalize(change record);
}
```

Const type and value extents share the canonical evaluator/normalization owner. The named/computed examples above become executable fixtures in CORE-CONST-001, task 7.1's early bounded delivery of that same evaluator. Zero-sized and large extents must not generate work proportional to meaningless physical storage; evaluate repeated expressions once, including zero count, and preserve logical place distinctions.

Storage-only owners need no `use`. Resource collections capture the existing `Discharge[T]` once; only obligation-free payloads receive the existing authenticated no-op default. Insertion failure preserves the original taken owner in its declared outcome or follows an explicitly selected discharge policy. An ergonomic wrapper cannot discard `Rejected.Value` merely to simplify an error signature.

**Frozen target, path composition:**

```buk
let path = Path.FromText(configPath, in: storage);
use file = File.OpenRead(path.AsView());
```

`FromText` reports embedded NUL and allocation failure under the existing `PathFromTextError`; it does not normalize separators, case, dots, or symlinks. The native-string route preserves POSIX non-UTF-8 bytes and Windows unpaired surrogates. AsView owns no new storage and cannot outlive or survive invalidation of its owner. Standard consumers accept the borrowed view when they do not need ownership. Retire `OpenOwned` if AsView makes it semantically redundant.

**Existing API composition for Rift's fixed output:**

```buk
output.Write("{\"equal\":");
equal.Display(change output);
output.Write("}\n");
```

No owned JSON document is needed. This preserves the current lack of atomic-output guarantees; it must still propagate real sink failures. For arbitrary structured values, settle one naming family:

```buk
// Frozen normal-source naming; illustrative until complete contracts land.
Json.Write(value, change sink, limits: limits);
let text = Json.Serialize(value, limits: limits, in: storage);
```

Choose these names over the conflicting Serialize/SerializeToString examples in the serialization owner. Before publishing signatures, that owner must state sink error propagation, depth/input/output limits, escaping, partial writes, and owned-materialization allocation failure. Direct output cannot require a DOM or hidden intermediate String. Typed formatting likewise writes to sinks; materialization uses explicit storage. A general serializer is a later vertical slice, not a prerequisite for fixing Rift's Boolean output.

**Frozen target, first useful lazy chain:**

```buk
let ids: List[u64] = records.Iter()
    .Filter(|record| record.Selected)
    .Map(|record| record.Id)
    .Collect(in: storage);
```

The first adapter slice delivers Map, Filter, MapError, and target-typed List collection with ordinary Copy items. Subsequent complete slices admit owned/resource payloads and additional targets. The final Iterator capability cannot be called complete until its frozen residual/discharge and lending cases are covered. Do not ship stub adapter families. Construction remains static/noalloc; actual callback allocation has its own explicit storage/capture contract. An enclosing destination does not automatically become a callback's destination parameter.

Preserve strict MergeFailure and CollectError when no output error is explicitly
selected. The accepted ITER-ERROR-001 experiment now measures per-operation
`Map[Error = E]` and `Collect[Target, Error = E]` against a real loop and the
current explicit MapError/catch form. Its full admission gate is in
[the composition plan](abstraction-composition-plan.md). Settle Map and Collect
together during task 2.3 before resource/lending expansion; no common-error
search, pipeline-wide context, Result unwrapping or hidden ownership loss is
admitted. Failed experiment evidence retains the strict surface.

**Why:** application code expresses data movement and transformation directly, while ownership policy remains visible at the points that actually select it.

### LT06: Small derives with ordinary ownership semantics

**Frozen target, application-domain example:**

```buk
@derive(From)
union ImportError
{
    File(FileError),
    Parse(ParseError),
    Allocation(AllocError),
}
```

Use the existing derive stage, typed evaluator, and generated-declaration admission route. This is the first practical derive slice after its dependencies are admitted; provider expressions and package-wide expansion are not prerequisites. The accepted Meta delivery plan retains later inspection, transforms and build actions.

Each generated conversion must be legal ordinary Buk, Direct, pure, infallible,
noalloc, no_panic, no_trap and coherent. The accepted consuming From protocol
takes and wraps the entire payload, including owned non-Copy/resource values
whose ordinary construction, backing and disposition proofs succeed. Duplicate
eligible normalized source types diagnose both cases. Zero/multiple-payload
cases do not invent conversions. No Copy requirement, clone or lifetime
extension repairs an invalid construction. The complete protocol migration is
CORE-NUMERIC-001's first sub-publication, before numeric breadth and this later
derive stage; no observing compatibility contract remains.

Reconcile obsolete JSON derive examples with the existing `(Decl, typed options) -> Code` architecture. Do not add a bespoke wrapper syntax or a second generator implementation to get the first derive working.

**Acceptance:** Copy and legal owned/resource payload wrapping; invalid backing
and disposition rejection; duplicate source types; generic coherence; source-
free generated conformance use; generated diagnostics pointing to the case/derive;
equivalent user derive when that facet becomes available.

**Why:** removes real error-domain boilerplate without hiding failure policy or building a conversion graph.

### LT07: Shared lock access, explicit backing, one payload policy

The existing Look-receiver synchronization contract is mandatory: observation of a lock permits authenticated synchronized access to its protected payload. `change T` belongs to the protected callback, not to exclusive borrowing of the entire shared lock owner.

**Ratified constructor amendment, contract fragment:**

```buk
export func Create(
    take T value,
    using Discharge[T] payloadDischarge,
    in: Allocator storage,
): MutexCreate[T];
```

Apply the same ownership/storage rule to RwLock and to Once's eventual payload. Reuse the existing Box/container discharge mechanism rather than add a special automatic-destructor rule for lock names. Capture stable backing and payload policy once. An implicit no-op is permitted only when obligation-freedom is stable for every payload the mutable/once slot admits. Callable or other environment-dependent payloads require an explicit policy at construction: a proof about an initial capture-free value cannot authorize a later replacement that owns resources. Apply this captured-policy rule consistently at the existing ownership owner; do not invent a lock-specific cleanup checker.

Preserve MutexCreate/RwLockCreate's Created/NotCreated ownership-returning shape. Use one shared synchronization-construction error domain, recommended `LockCreateError { Allocation(AllocError), Native(i32) }`, in their rejection payloads. A rejected creation returns the original T exactly once; no partial lock/backing survives. Once has no initial T to return: its constructor can use typed `fails LockCreateError`. It captures Discharge[T] before any GetOrInit attempt, independently of initialization success; that policy governs every later Ready value, including after failed attempts and retries. Exact signatures and names reconcile the topic and foundation owners atomically.

**Frozen access intent, application sketch:**

```buk
func Increment(Shared[Mutex[Counter]] shared)
{
    shared.Get().WithLock(
        |change Counter counter| { counter.Value += 1; },
    );
}
```

The caller needs neither unsafe nor exclusive authority to the whole Shared owner. RwLock allows simultaneous shared readers. Crossing derives from the payload, allocator backing/provider, and native lock plan; an integer handle versus raw-pointer representation cannot accidentally determine whether the safe wrapper synchronizes.

Release explicitly invokes the captured payload discharge once before reclaiming stable backing, respecting native lock lifetime. IntoInner transfers T and never discharges it. Write guards retain the poison-state backing required to authenticate Panic poisoning before unlock; successful/typed-failure release stays healthy. Failed repair stays poisoned. Read-only Panic does not poison merely for observation.

**Acceptance:** shared-worker acquisition; simultaneous read access; forbidden protected-view escape; native/allocation failure injection at every construction point; no process-heap fallback; same-callable-type capture-free-to-resource replacement; unknown future Once payloads; failed initialization/retry; payload disposition counters; poison truth table; release on every controlled exit; source-free equality; provider lifetime/crossing rejection. Uninterruptible native resource cleanup does not become permitted inside a callback declared nonblocking.

**Why:** the API expresses actual synchronized authority and satisfies the same storage/resource promises as ordinary owners.

### LT08: One compiler contract and repair interface for all clients

Extend the existing ServiceModel/SemanticServices/CanonicalFixes owners. Do not add an AI-specific analyzer, parser, or semantic cache. The service should expose actual supported forms and declarations from the active compiler/cohort; a feature in a future design document must never be returned as an available API.

A repair contract must bind source file identities, fingerprints, the snapshot, the diagnostic cause, required preconditions, replacement edits, and the expected public-contract effect. Reuse existing structured facts. Version changes at the service boundary must be explicit; no parallel V1/V2 production semantics remain after migration.

**Proposed presentation of an existing borrowing fact:**

```text
Cannot grow values while row is still used.
row is backed by values; Grow may replace that backing.
Last conflicting use: Write(row), at line 24.

Equivalent edit: none established.
Choices requiring program intent:
  finish using row before growing values;
  or create an independent owned copy in explicitly selected storage.
```

An agent must not receive Clone, unsafe, Shared, erasure, relaxed ceilings, or changed error policy as a proven equivalent repair. Those may be explicit alternatives with semantic/cost consequences. Machine-applicable edits require established equivalence and preconditions.

Application protocol: analyze the canonical snapshot; select an applicable equivalent edit; reject stale/overlapping edits; stage replacements; apply atomically at the supported edit scope; recheck through the same compiler; report remaining diagnostics and contract changes. Begin with single-file transactions. Add grouped multi-file edits only when a real fix needs them, with interruption recovery and no partial application claim.

Complete the product adapters for check, explain, fixes, formatter, editor navigation, and tests. Current semantic “test” reports that only check compilation must be named and described honestly; a test product command must execute declared test cases and report failed assertions. Ratification of exact CLI spelling belongs to the service owner; the repository harness stays `pwsh ./tools/buk.ps1 ...` and gains only required forwarding operations in the same entry point.

**Acceptance:** root-cause diagnostics with suppressed cascades; capacity/cancellation/invariant distinctions; stale and overlap rejection; idempotent fixes; zero changes for invalid transactions; CLI/editor equivalence; explicit unsupported results; exact file/span identity for multi-file packages; real failing tests produce failed results.

**Why:** agents use compiler knowledge instead of guessing syntax or turning semantic choices into accidental repairs. Humans receive the same explanations.

### LT09: Bound work and make small edits cheap

Extend QueryRecord and the existing semantic/emission owners with work counts, durations, recomputation/cutoff causes, instance counts, emitted bytes, and retained generations. Do not create a telemetry service or another graph.

Use cumulative request budgets for syntax depth/size, imported/decompressed bytes, generic instantiations, const/meta execution, and MIR/LLVM emission. Capacity is a typed outcome at the existing service boundary, distinct from source invalidity and broken invariants. User-controlled input must not cause stack overflow or uncontrolled host allocation before the relevant budget check. Cancellation is cooperative at bounded work intervals and must suppress stale results.

**Example behavior target:**

```text
Edit: body of private ParseByte helper.
Recomputed: its body analysis and affected native implementation.
Reused: unchanged public contract and semantic dependents.
Reason: normalized public facts unchanged.
```

Do not freeze arbitrary millisecond claims without a workload and hardware. Sprint 0 records baselines and the benchmark procedure; Sprint 5 locks release budgets per corpus before optimization. Correctness requirements such as warm/cold equality, deterministic facts, bounded input rejection, and released obsolete snapshots are unconditional.

**Why:** the edit/check/repair cycle remains usable as language power and package count grow.

### DIST-001 (formerly LT10): Source-free libraries that survive a fresh process

Extend the existing deterministic ZIP packaging writer and canonical loader/resolver. Executable packaging retains its current product meaning. Library transport contains an authenticated inventory of the existing package/semantic/native identities; that inventory is not another package manifest or resolution authority.

Required library contents: buk.toml; exact resolution identities; required logical `.bki` sections and generic companions; selected target/native link inputs and runtime payloads; explicitly declared files and licenses. Include compile-time executable companions only after that capability is implemented and requested. Exclude undeclared source, caches, signing secrets, and host-absolute paths.

Persist explicit trusted public-key pins at the existing projection trust boundary and reuse the current signature/cohort checks. Producer signing authority stays outside the artifact and repository, protected by the admitted host account/storage boundary. A hash does not grant producer trust. Producer trust does not grant RawFfi or native execution authority. Unknown or removed authority fails closed for a fresh build. No registry, online certificate service, or automatic network trust discovery is required for this slice.

**Required process-level demonstration:**

```text
Process A: build producer, package library, record identity, exit.
Make producer source unavailable.
Process B: explicitly admit producer public key;
           resolve the artifact offline using the locked package route;
           compile a generic + borrowing + native consumer; run it.
Repeat in a clean environment with the declared SDK/native inputs.
```

Deleting source inside one process is insufficient because the present alpha signing authority is process-local. Native artifact identity, linker inputs, companion closure, package version/target/cohort, declared-file inventory, and archive inventory authentication must agree before import.

**Acceptance:** fresh-process success; tampered inventory/section/native bytes; wrong key/cohort/target; unknown/removed trust; missing companion; zip bomb; symlink/reparse traversal; case/prefix collisions; interrupted atomic output; undeclared-file exclusion; exact offline locked identity. Source-free support makes no promise of arbitrary compiler-version binary portability.

**Why:** `.bki` becomes a usable distribution feature with a concrete trust model instead of remaining a same-session capability demonstration.

### LT11: Structured concurrency with observable boundedness

Keep Direct/Selectable/Suspending inference and explicit `await`. Ordinary operations return semantic values. Operation remains started split-phase ownership; Scope/Child remains concurrent computation; Select/DrainSet retains loser responsibility. No general Future ecosystem or hidden runtime is introduced.

**Frozen target, application sketch:**

```buk
func ReadHeader(change Reader reader, change Buffer buffer): Header fails ReadError
{
    let count = await reader.Read(change buffer);
    return DecodeHeader(buffer, count);
}
```

The fixture's Reader/Buffer/Header and failure conversions must be fully declared at implementation. The point is ordinary sequential control with explicit suspension. A wrapper returning Operation is justified only when the caller actually needs pending ownership.

Channel and runtime synchronization must bind the existing Runtime[C] domain. Preserve the canonical `runtime:` capability and Channel's tuple-return endpoint surface. Exact signatures come from one reconciled topic owner; no endpoint wrapper/helper is invented by this plan. Resolve stale foundation timeout signatures in favor of the topic rule: deadline expiry is explicit policy data, cancellation is structured control, and typed failure remains a separate channel.

Cancellation request does not release buffers, messages, permits, borrowed backing, or frames before terminal drain. An uninterruptible external activity can remain a live obligation; tests must not manufacture terminal cancellation. Select may reveal a winner while DrainSet retains a nonterminal loser.

Boundedness includes waiting: an empty/full queue or unavailable permit must remain pending across arbitrarily many logical scheduler turns with a fixed admitted frame/waiter bound, not recursive retries or accumulating continuations. Synchronous native contention must not block a runtime worker.

**Acceptance:** capacity-one channels, duplicate/immediate/delayed completion, cancellation before/after enqueue/dequeue/observation, last-sender/receiver-close races, body/child failure and Panic, frame exhaustion, retained loser backing, bounded storage under prolonged waiting, and exact terminal disposition. Use fake monotonic time and deterministic schedule exploration alongside actual platform execution.

**Why:** application authors can rely on containment and resource bounds without understanding internal scheduler mechanics.

### LT12: Product and human/AI evidence

Rift proves native paths, file errors, deterministic output, and useful memory bounds. Beacon proves bounded concurrent manifests with configurable capacity/workers, cancellation, file cleanup, and stable output. Weave's unnecessary advanced machinery should become focused compiler fixtures; product code retains HKT, specialization, or Shared/Weak only for a demonstrated application requirement.

Build a held-out task corpus around useful changes: add a format, diagnose malformed input, repair a borrow error, introduce bounded concurrency, change storage policy, consume a library artifact, and upgrade a dependency. A correct result must pass externally specified behavior and ownership/cost constraints and be understandable to an independent reviewer.

The primary AI measure is time to an accepted maintainable patch under a fixed budget, scored with every failed trial retained as specified in section 5. Also report success rate, compilation/repair attempts, human correction time, unnecessary ownership machinery, unsafe/capability changes, and runtime/build regressions. Report token/cost figures as operational data, not language quality. Track first-use and learned-use sessions separately, so familiarity and training-data advantages are visible.

Use multiple models and randomized task variants, then human participants with recorded experience. Fixed model/tool versions and complete result denominators are required. A task failure or timeout must not disappear from the latency analysis. Reviewers judge patches blind to the producing language/model where practical. Reference implementations and hidden tests must be authored independently of the candidate changes; peer AI agreement is not a correctness oracle.

**Why:** the project can establish an actual productivity advantage and detect designs that merely look concise in curated examples.

## 4. Dependency plan and atomic work

The IDs below are plan-local work references, not new goals, capability IDs, or status vocabulary. Each execution task must be a complete vertical increment with its own focused checks. Rows that reference an existing multi-step completion sequence are scheduling envelopes: their existing bounded tasks remain authoritative, and the row cannot be executed or closed as one giant task. No future projects/directories are scaffolded until their first implementation task needs them.

### Sprint 0 — Reconcile the contract and establish the baseline

**Goal:** one truthful current support map and an executable seed corpus. This strengthens the active work rather than restarting completed phases.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 0.1 Ratify and reconcile decisions | Constitution/evolution/source-ergonomics; synchronization, runtime, serialization, foundation and package owners. Record accepted amendments and deletion consequences in their existing owners; leave rejected experiments unimplemented. | Owner ratification | No conflicting normative signature/name/status for touched concepts; draft examples retain support labels until admitted. |
| 0.2 Reproduce audit boundaries | Existing SyntaxBindingTests, CheckedArithmeticTests, NativeTests, MemoryBorrowTests, RuntimeOperationTests and RuntimeScopeTests. Capture small input/output/event expectations. | None; read-only reproduction can precede 0.1 | `and`, const-repeat and i64 cases documented; AddReserved exact exit; sequencing/guard/resource hypotheses reproduced or rejected with reason before fixes. |
| 0.3 Bind support claims to examples | Existing capability ledgers, workflow profiles, `tools/buk.ps1`, README and SourceErgonomicsPolicyTests. Reuse existing test IDs/receipts; do not create a second truth ledger. | 0.2 | Supported examples run; designed-only entries cannot be advertised as executable. Historical receipts remain explicitly tied to their checkpoint. |
| 0.4 Record product/build baseline | Existing benchmarking/dogfood owners and TestHelpers/NativeTests. Define corpus seeds, workload sizes, hardware/toolchain identity, warm/cold protocol and stored results under `.buk/`. | 0.2 | Repeatable Rift baseline; initial data-transform/borrow/packaging tasks classified by available support; missing features count as missing. |

**Demo:** a reader can discover the working product, run one public example, and see precise unsupported examples with their intended owners. No semantic promotion follows from documentation alone.

### Sprint 1 — Correctness at ownership and control boundaries

**Goal:** the core obeys evaluation order and exact exit/disposition rules.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 1.1 Repair reservation Panic | Binding/Hir, Mir and Backend existing checked-operation path; replace NativeTests' nonzero-exit assertion. | 0.2 | Capacity violation enters controlled Panic; hand-authored caller use/defer trace and incoming payload disposition match the contract. |
| 1.2 Settle expression sequencing | `src/Buk.Mir/Mir.fs`, MirTransforms and Backend; shared expression-list owner for arrays/tuples/products/calls. | 0.2 | Side-effecting operand followed by checked/fallible operation matches explicit temporary sequencing; value snapshots and cleanup order remain correct. If hypothesis is false, retain regression without speculative rewrite. |
| 1.3 Complete elementary operators | Syntax, Binding, SignatureBinding, Hir/Mir and Projection owners; extend SyntaxBindingTests/CheckedArithmeticTests. | 1.1, 1.2 where affected | Signed-width negation including minimum overflow; short-circuit/dominance; canonical Eq/Ord calls; literal extents in type and repeat positions; negative neighbors and source-free equivalents. Named/computed const extents are delivered by CORE-CONST-001 as the early bounded portion of task 7.1. Deliver each operation as a complete vertical subcommit. |
| 1.4 Close partial/resource operations | OwnershipObligations, Mir, Backend; existing native/borrow tests. | 1.1–1.3 | Zero-sized/zero-capacity cases; failure during construction; rejected insertion ownership; controlled cleanup exactly once; no resource loss through replacement or residual iteration. |
| 1.5 Bound pathological emission | Codegen layout, MirTransforms and Backend; bounded native-array/generic fixtures. | 0.2, 1.2 | Large/zero-sized repeat probes terminate within declared work/memory policy; evaluate-once semantics preserved; no massive hostile test run in ordinary CI. |

**Demo:** a native event-trace corpus passes success, typed failure and Panic paths, and intentionally fatal Trap cases remain fatal. Optimized/unoptimized parity supplements independent expectations; it does not replace them.

### Sprint 2 — Complete everyday data processing

**Goal:** a public-only sequential tool can read native paths, transform records, and emit results with ordinary Buk source.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 2.1 Owner/view paths | Std.Platform Windows/Linux, borrowing/projection owners as needed; NativeTests/FfiTests. | 1.3; LT05 | Path/OsString constructors and AsView; owned executable path composes with Process.Command; hostile native representation and lifetime tests; redundant owned overload retired atomically. |
| 2.2 Streaming output and short IO | Std.Memory, Std.Platform, Std.Json; NativeTests and Rift. | 1.4, 2.1 | Direct Boolean output with zero owned intermediate; short reads/writes handled by shared algorithms; fault/partial-output behavior specified; bounded buffers. |
| 2.3 Minimal lazy materialization | Std.Kernel/Memory, existing nominal/generic/borrow owners and tests. | 1.3, 1.4; consuming From before the Error-target experiment | Publish real Map/Filter/MapError and inferred List Collect with Copy values, source-free and no construction allocation/lost facts; then settle ITER-ERROR-001's complete paired-program Map/Collect experiment before broader expansion. |
| 2.4 Resource/lending materialization | Same owners; MemoryBorrowTests, NativeTests, ProjectionTests. | 2.3 including its experiment decision | Owned/resource items, incoming rejected values, partial target and residual source use explicit captured policies; the admitted Error-target form preserves the actual target error and obligations; lending violations diagnose; preserved order/counts; no hidden clone. |
| 2.5 Honest dogfood cleanup | Rift and Weave sources; standing NativeTests black-box corpora. | 2.1–2.4 as needed | Duplicate-edge input handled; Grow accurately represents storage; unnecessary Shared/Weak/phantom generic uses moved into focused tests; real product behavior unchanged or explicitly improved. |

**Demo:** a native record-selection/reporting workflow uses owned paths, views, one storage destination, direct output, and a real lazy chain. The same operation has a readable loop reference and identical behavior.

### Sprint 3 — Predictable contracts, diagnostics, and limited source improvements

**Goal:** ordinary edits have precise consequences and users receive useful repairs.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 3.1 Inference/API stability matrix | Binding, Execution, ProjectionContracts/ApiDiff, Query; ProjectionTests/QueryTests. | 1.3 | Contract-preserving edits cut off; real public widening is reported; explicit/terse and source-free parity; unrelated changes do not alter principal inference. |
| 3.2 Root causes and source identity | Diagnostics, ServiceModel, SemanticServices; existing syntax/semantic/borrow tests. | 0.3, 1.3 | One diagnostic per independent root cause, with derivative cascades suppressed and useful related spans; multi-file coordinates; capacity/cancel/invariant distinct from malformed source; no successful status hiding failed diagnostics. |
| 3.3 Safe single-file repairs | CanonicalFixes, Service and Program, with editor integration through that same service boundary; existing fingerprinted-fix tests. | 3.1, 3.2 | Stale/overlap rejection, idempotence, atomic supported edit scope, canonical recheck; behavior-changing choices never auto-marked equivalent. |
| 3.4 Conditional-expression admission | Source/control/grammar owners and three real source comparisons; implement in Syntax→Binding→HIR/MIR→projection/tooling only if LT03 admission succeeds. | 1.3, 2.5; LT03 gate | Complete selected-branch/ownership/failure tests, formatter recovery, source maps and new canonical advice; no general block-tail or alternative ternary path. A rejected experiment closes with evidence and zero syntax change. |
| 3.5 Real product tooling | Program/Service/CompilerSession and existing source syntax/formatter/editor boundary; harness forwarding only where required. | 3.2, 3.3 | New project→check→format→navigate→run tests uses one service; declared failing test runs and fails; unsupported capabilities described precisely. |

**Demo:** introduce a borrow error and a public-contract change, inspect explanations, apply an equivalent repair, and verify both native behavior and `.bki` impact. A fresh user can distinguish a compilation check from an executed test.

### Sprint 4 — Finish synchronization and structured runtime containment

**Goal:** complete the existing advanced-concurrency obligations with honest shared mutation and bounded pending work.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 4.1 Lock construction and shared access | Std.Sync, Std.Sys.Sync.* target sources, Concurrency/Ownership/FFI and Codegen owners as needed. | 1.4; ratified LT07 | Explicit stable storage/discharge capture, rejected value returned, shared Mutex and concurrent RwLock readers, lifetime/crossing/source-free evidence. |
| 4.2 Poison and nested cleanup | Same owners plus runtime/native test fixtures. | 4.1 | Exact poison table; Release discharges once; IntoInner zero discharges; Once Empty/Ready/failure/retry states; value-dependent payload replacement cannot invalidate captured policy; guard Panic visible after containment. |
| 4.3 Runtime completion/containment | Std.Runtime, MirAsync, RuntimePlan and Backend; RuntimeOperation/Scope/Async tests. | 1.4, 4.2 and existing runtime prerequisites | Scope/Child, Operation/ExternalCompleter, Select/DrainSet, BlockingExecutor and supervision each receive complete bounded vertical tasks; cancel request distinct from terminal drain; no stub counted complete. |
| 4.4 Channel and waiting | Std.Runtime/Concurrency/RuntimePlan; existing tests. | 4.3 | Frozen runtime-domain plus tuple surface; capacity-one races; every message delivered/returned/discharged once; sustained waiting keeps storage/frame count bounded. |
| 4.5 Beacon | `dogfood/Beacon` created with its first real implementation; NativeTests and target platform lane. | 2.1, 2.2, 4.3, 4.4 | Deterministic directory manifest at capacities 1 and larger; multiple worker counts; cancellation and errors release handles; matching Windows/Linux product evidence when each lane is admitted. |

**Demo:** Beacon completes and cancels under sustained bounded pressure. A deliberately nonterminal external loser remains owned and diagnosable rather than being falsely reported as safely reclaimed.

### Sprint 5 — Compiler work bounds and fast feedback

**Current scheduling override:** [PERF-DEV-001](history/development-throughput-plan.md)
pulls forward the bounded phase accounting and measured compiler improvements
after S11/test-suite integration and before S12. The table below remains the
full LT09 program. Deliver only the complete accounting/invalidation/trust
prerequisites required by the selected improvement; full explain/LSP, Meta and
all persistent caching are not advance requirements for useful throughput work.

**Goal:** keep the compiler responsive on realistic projects and hostile bounded inputs.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 5.1 Query/work accounting | Query, SemanticContext and CompilerSession; QueryTests. | 0.4, 3.1 | Existing query records explain recomputation/cutoff, work, duration and retained generations; no new telemetry owner. |
| 5.2 Cumulative capacity/cancellation | Syntax, projection decode, Hkt/Specialization, evaluator when admitted, Mir/Backend, ServiceModel. | 1.5, 3.2, 5.1 | Typed budget exhaustion before excessive allocation/recursion; responsive cancellation; stale output suppressed; limits bind to request/toolchain and are reproducible. |
| 5.3 Freeze release performance budgets | Benchmarking owner and existing validation profile evidence, not wall-clock asserts in ordinary unit tests. | 5.1, 5.2 | Preserve the unoptimized baseline; record corpus/hardware budgets and noise policy before optimization or candidate measurement. Budget selection cannot use the candidate result. |
| 5.4 Fix measured bottlenecks and qualify | Existing query/projection/specialization/LLVM owners and benchmark corpus. | 5.3 | Cold/warm/body/public/docs edit and memory results meet the frozen budgets; each optimization names a measured bottleneck and preserves independent correctness traces; regressions investigated rather than silently moving thresholds. |

**Demo:** explain precisely why a small private edit rebuilds particular work, compare cold/warm results, cancel a costly request, and show bounded retained memory after repeated edits.

This sprint can interleave with Sprint 4 once its explicit dependencies hold; it does not authorize a second concurrent writer.

The current priority above supersedes waiting for Runtime/Sprint 4 to finish.
Retain one integration writer and distinguish compiler latency, suite throughput
and generated-program performance in every claim.

### Sprint 6 — Distributable source-free product

**Goal:** a different process/machine can consume an explicitly trusted library without its source.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 6.1 Settle artifact and trust contract | Packages/projection owners, Std native closure mirrors, Project/Projection/Service models. | Ratified DIST-001 (formerly LT10); 3.1 | One authenticated inventory, exact companion/native closure and trust separation; no new resolver or ambient authority. |
| 6.2 Implement packaging/import | `src/Buk.Project/Project.fs`, Projection/Encoding, `src/Buk.Compiler/Service.fs`, FfiBindgen and Program. | 6.1, 5.2 | Atomic deterministic archives; bounded hostile import; declared files/licenses only; producer-key/cohort/native authorization checks. |
| 6.3 Fresh-process source-free demonstration | ProjectionTests, FfiTests, NativeTests and TestHelpers; one real consumer fixture. | 6.2 | Producer exits, source unavailable, explicit key pin installed, consumer builds offline locked and runs; clean environment reproduces result. |
| 6.4 Upgrade and failure recovery | Same owners; README/product guide and API-diff service. | 3.5, 6.3 | Contract-breaking upgrade explained; stale/removed trust and missing native input fail cleanly; interrupted packaging leaves prior valid output intact. |

**Demo:** ship a small generic parser library with a borrowed result contract and a native dependency, then consume it in a fresh environment. This work is already an active advanced-concurrency blocker and may run earlier wherever its dependencies permit.

### Sprint 7 — Useful derives and evidence-gated advanced power

**Goal:** deliver advanced capabilities in the frozen dependency order with a concrete source or runtime benefit.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 7.1 Ordinary const and From derive | Existing meta/derive/evaluation owners; planned Buk.Semantics.Meta is created only with the admitted first implementation; normal generated input route. | Existing Phase-8 meta admission, Sprint 1 stability; LT06 | Reuse and extend the one ordinary evaluator first delivered by CORE-CONST-001, including its named/computed array extents in type and repeat positions; then deliver eligible From generation with its declared semantic-view prerequisites, ownership/coherence negatives, source-free use and origin diagnostics. No array-only evaluator or hard-coded second derive route. |
| 7.2 Typed serialization to real sinks | Std.Json, formatting/serialization/derive owners; source/native tests. | 2.2, 7.1 and required derive/view support | Actual records serialized with bounded limits and no mandatory DOM; exact sink/alloc/error contracts; escaped/control/Unicode hostile corpus. |
| 7.3 Remaining accepted meta/FFI breadth | Existing meta freeze, Ffi treaty/service owners and source-free companions. | Frozen prerequisites, 5.2, 6.3 | Derive/user parity, declared authority/inputs, exact invalidation, no generated-source bypass; a useful binding/provider workload proves need. |
| 7.4 Later language/Std/optimizer breadth | Existing open-sum/generative, temporal, SIMD, parallel, LTO/PGO owners in roadmap order. | Each existing prerequisite and a named product workload | Complete vertical target evidence; scalar/reference equivalence and measured speed/memory where claimed; no capability promotion based on reserved design. |

**Demo:** a record importer loses mechanical error/serialization boilerplate while keeping the same ownership, failure, source-free, and output contract. HKT/specialization already implemented remain available; no forced migration or deletion of their semantic power is proposed.

### Sprint 8 — Independent product and human/AI qualification

**Goal:** establish that the finished product improves real work and remains maintainable across changes.

| Task | Locations and concrete output | Dependencies | Acceptance/check |
| --- | --- | --- | --- |
| 8.1 Public/held-out task corpus | Existing dogfood/benchmarking owners; checked task specifications and hidden independent assertions when this task begins. | 2.5, 3.5; concurrent tasks also require 4.5; artifact tasks require 6.4 | Freeze task budgets, latency scoring, failed/timeout treatment, paired task weighting and denominators before runs; equal behavior/quality/cost constraints; representative task mix; no task chosen only because Buk uniquely recognizes it. |
| 8.2 Human pilot | Benchmarking procedure and retained anonymized results; 12 engineers minimum for the pilot, stratified by prior Rust/systems experience. | 8.1 | Randomized/counterbalanced tasks, first-use versus learned-use separated, all failures/timeouts retained. Pilot calibrates a larger study; it alone cannot establish broad superiority. |
| 8.3 Multi-model agent evaluation | Same corpus/service; at least 3 available models and 3 independent trials per task/language with fixed budgets. | 8.1, LT08 complete | Correct accepted patches, review time, unsafe/cost/semantic changes, repairs and failures recorded; held-out tests and independent reviewers; model/tool versions pinned. |
| 8.4 Product release exercise | Existing target/package/test/docs workflows and receipt policy. | 4.5, 5.4, 6.4; advertised derive breadth requires Sprint 7 | Fresh installation/build/debug/upgrade; target-specific corpus green; no open confirmed critical/high correctness finding in advertised surface; stable compatibility/cohort story. |
| 8.5 Publish bounded comparative evidence | Benchmarking and current product report owners. | 8.2–8.4 | Scope, denominators, uncertainty, costs and nonclaims published; no synthetic average that hides correctness or unsupported tasks. |

**Demo:** independent developers and agents complete useful changes, their patches survive hidden tests and review, and the product can be distributed and upgraded outside its development workspace.

## 5. Harness and acceptance details

### Independent correctness evidence

Use ordinary xUnit/BCL helpers in the existing test project. Expected outcomes come from the language contract and independently specified values/traces, not a second production compiler or a copy of the lowering algorithm. BigInteger is appropriate for expected bounded-integer arithmetic. Finite runtime protocol models belong only to tests.

**Frozen semantics, sequencing probe:**

```buk
func Mark(change i32 value): i32
{
    value = 42;
    return 1;
}

export func Main(): i32
{
    var value = 0;
    let items: [i32; 2] = [Mark(change value), value + 1];
    return items[1]; // required result: 43
}
```

Compare to explicit temporaries, but also assert 43 independently. Apply the same idea to tuple/product construction and function arguments. The earlier audit traced a possible misordering; native reproduction is required before calling this an observed miscompile.

| Boundary | Required outcome observations |
| --- | --- |
| Arithmetic/bounds/reservation | Success value; controlled Panic cleanup; exact event order; no Trap substitution. |
| Fallible Take and construction | Returned/Transferred/Discharged/Committed on every admitted failure edge; partial initialization and rejected payload preserved exactly once. |
| Locks | Healthy after success/typed failure; poisoned after exclusive Panic; read-only Panic distinction; failed repair retains poison; unlock and payload counts. |
| Runtime | Cancellation request versus drain; immediate/duplicate/delayed completion; continued retention by nonterminal loser; no worker blocking by native waits. |
| Source-free boundary | Same normalized contracts and execution across fresh processes; hostile signatures/relations/native closure rejected. |
| Compiler lifecycle | Warm=cold semantic result; canceled/stale snapshot never published; exhausted budgets are typed outcomes; obsolete snapshots released. |

Do not apply an exit kind to operations that cannot have that exit. Trap intentionally has no in-domain cleanup/continuation promise. Cancellation tests use fake time and deterministic schedules, supplemented by real target tests. Every repaired defect gets the smallest runnable regression. Fault injection selects actual allocation/native-init/completion boundaries instead of adding production test hooks with alternate semantics.

Differential axes are optimized/unoptimized, explicit/terse source, source/source-free, and real target lanes. These can share a bug, so they supplement independent expected results. Mutation probes deliberately omit cleanup, change short-circuit order, accept stale identity, or misclassify Panic; the corresponding tests must fail for the intended reason. Run bounded mutations for changed invariants, not a new whole-repo mutation framework on every edit.

### Product and performance criteria

The following are proposed qualification targets, not current results or ordinary wall-clock unit assertions:

| Dimension | Required evidence and target |
| --- | --- |
| Correctness | Every supported reference/negative/hostile case passes; zero open confirmed critical/high soundness, miscompile, or resource-loss findings in the advertised surface. Absence of findings is not a proof of universal soundness. |
| Ordinary source | Zero confirmed avoidable-ceremony findings in settled Rift/Beacon/importer source; every retained explicit relation, clone, erasure, discharge or Operation has a concrete capability reason. |
| Compiler feedback | Sprint 5 freezes corpus-specific p50/p95, memory, cancellation and edit-invalidation budgets from measured hardware. Candidate runs must meet those budgets under the recorded noise policy; no post-result threshold movement. |
| Runtime behavior | Realistic small/large/binary/pathological inputs; peak memory and allocations explained; bounded-worker results invariant where determinism is promised. No general speed claim based on startup or four-byte files. |
| Human/AI productivity | Target at least 20% lower median capped completion score, defined below, on the chosen domain against a maintained Rust baseline, with no lower task success or worse reviewed safety/quality. Report timeouts and failures, uncertainty, and per-task results; if evidence cannot distinguish improvement from noise, make no superiority claim. |
| Distribution | Clean fresh-process/machine source-free generic+borrow+native consumer builds offline locked; install/debug/upgrade/rollback exercise completes through public tools. |
| Maintainability | Repeat qualification after a material dependency/API/compiler change; later contributors can understand and modify code without reproducing the original author's hidden assumptions. |

Choose and freeze a representative task mix before comparison: initially 24 public tasks and at least 12 held-out variants across parsing, filesystem IO, transformations, failure repair, concurrency, and package evolution. This is an experiment size, not a statistical guarantee. Comparative samples must be enlarged when uncertainty is too large. Match semantics and resource constraints, use competent reference implementations, and expose familiarity/model/tooling differences. A language with weaker correctness or hidden resource work cannot win by finishing faster.

For each task, freeze one wall-clock budget B shared by the compared languages. A successful trial scores elapsed time through independent acceptance, including its review/correction cycle. Every failed, abandoned, disqualified or timed-out trial scores B; this is a declared penalty, not an assertion that the task completed. Compute the median over all trial scores with equal total weight per task and matched trial counts. Report human and agent cohorts separately, along with success fractions, per-task paired differences, uncapped successful times and uncertainty clustered by task/participant. Do not pool successful trials alone, pool different cohorts to manufacture a win, or increase a budget after seeing a candidate's result.

### Existing harness routing

All repository operations use `pwsh ./tools/buk.ps1 ...`. Implement missing command forwarding in that script when its feature needs it; do not invoke the compiler through an alternate build/test route.

Existing focused examples include:

```powershell
pwsh ./tools/buk.ps1 test -Filter 'Category=SourceErgonomics'
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~CheckedArithmetic'
pwsh ./tools/buk.ps1 test -Filter 'Category=Dogfood'
pwsh ./tools/buk.ps1 truth
```

The test command verifies current build input/toolchain/output identity and rebuilds stale Release binaries. Fresh TRX evidence must contain executed passing tests; empty/all-skipped filters cannot pass. Filter names/categories are verified against the then-current declarations; planned tests are not assumed to exist.

Each execution goal selects one existing appropriate root profile. Extend that profile's declared conditional evidence only where a new obligation requires it. After fixes, read-only review, targeted rereview, and truth reconciliation settle the tracked input, root runs exactly one selected S3. Receipts retain exact tracked content/toolchain/platform/external-input identity. Benchmark experiments follow their separate measured protocol; they are not repeated broad towers for reassurance.

The owner has authorized implementation and per-slice review/validation/commit/push through the [autonomous executor goal](autonomous-product-execution-goal.md), saved for the owner to start. Publication requires a reviewed receipt; design acceptance never authorizes unsupported capability promotion.

## 6. Dependency and scheduling crosswalk

| Existing roadmap work | This plan's contribution |
| --- | --- |
| Active ADV-CONC-003 compiler hardening | Sprints 0–1, contract diagnostics in 3, and bounded-work evidence in 5. |
| Active Std/Thread/synchronization/runtime closure | Sprint 4; preserve every unfinished accepted obligation. |
| Active package/source-free-library blocker | Sprint 6; run as soon as its trust/service dependencies hold. |
| Rift/Weave realism and Beacon | Sprint 2.5 and 4.5; no extra flagship just to exercise an API. |
| Future semantic meta/derive | Sprint 7.1–7.3 within the frozen authority/evaluator order. |
| Open sums, generative domains, temporal, SIMD, parallelism, LTO/PGO | Sprint 7.4 preserves existing prerequisites and reserves design while requiring real vertical evidence. |
| Long-term product qualification | Sprint 8 uses the existing validation/report owners. |

Sprints 2 and 3 may interleave after their core dependencies; measured compiler work may interleave with runtime completion. Packaging is not forced to wait for unrelated concurrency implementation. Read-only design/review work can proceed independently; production edits remain with one writer. No calendar date overrides an unmet semantic dependency.

## 7. Deletion decisions and non-goals

| Concept | Disposition | Unique capability retained or reason to remove |
| --- | --- | --- |
| Visible change/take; one forwarded storage role | KEEP | Exposes authority and ownership storage selection. |
| Typed failure, Result data, Panic, Trap, cancellation | KEEP | Distinct control/ownership/containment behavior. |
| One Iterator; fixed/bounded/growable storage split | KEEP | Preserves lending/execution and real storage-shape semantics. |
| Nominal generics, opaque/erased distinction, HKT, specialization, typed meta | KEEP | Each remains available for its distinct abstraction/authority need; no feature parade requirement. |
| Redundant owned/view consumers and immediate output materialization | COLLAPSED when equivalent | Borrowed views and direct sinks express the same operation without extra ownership. |
| Repeated direct From bodies eligible for derive | COLLAPSED after derive admission | Generated ordinary conformances preserve exact conversion identity and ownership. |
| Weave-only phantom abstraction and redundant weak claims | DELETED from product source when no unique requirement exists | Focused compiler fixtures retain the feature evidence. |
| Competing JSON naming/derive mirrors, obsolete Boolean-selection advice after LT03 admission | DELETED/reconciled atomically | One canonical source/API owner remains. |
| AI-only semantic analyzer, alternate interpreter/compiler route, second package resolver | DELETED from consideration | Existing owners supply the necessary authority. |

No implicit global allocator, resource destructor, Clone, unsafe repair, hidden
async runtime, detach, universal failure punctuation, second Iterator or
speculative DI/framework layer is introduced. The owner has separately
accepted [generator iterators](generator-iterators-plan.md) as future source
for the existing protocol, gated by opaque/ownership/import and real adapter
equivalence. Broader associated inference and alternate control families still
require separate design and evidence. The explicit
Iterator Error target has its own ITER-ERROR-001 gate and never widens strict
default merging. A package registry or online trust infrastructure is outside
the first library-distribution slice.

## 8. Risks, resolution, and adoption procedure

**Inference hides complexity:** preserve the normal source model, but require explanations and exact API diffs. Do not fix unpredictability by making every public function repeat all inferred facts.

**A finite relation model rejects useful safe programs:** maintain positive examples involving conditional returned views, reborrowing, disjoint partitions, retained callbacks and lazy adapters. Minimize each false rejection and repair the canonical solver/contract owner when expressible. A genuinely unrepresentable public contract triggers an explicit design review; neither unsafe nor Clone is an automatic answer.

**Runtime cancellation cannot force external termination:** keep pending responsibility visible and retained. Boundedness applies to owned state, not a promise that an uncooperative foreign activity eventually finishes.

**Explicit cleanup becomes ordinary-source noise:** capture the existing policy once and forward it through the existing capability mechanism. Do not widen no-op synthesis to resource-bearing values or create per-container policy aliases.

**More features increase compile cost:** budgets and adversarial instance/emission cases are part of the feature's acceptance. Optimize a measured owner; do not create extra backends/caches or relax verification as a shortcut.

**Tests share implementation assumptions:** independent expected traces, mutation evidence, fresh-process artifact tests and external task review are mandatory complements to internal verifier parity.

**Numeric productivity targets encourage gaming:** freeze workload/quality criteria and denominators before runs; report all failures, timeout policy and uncertainty; retain negative results. A 9/10 aspiration never upgrades capability state.

**Long-term work becomes one unreviewable goal:** schedule the next bounded vertical task through the existing goal-authoring process. This document is a program of work, not authorization to execute its entire backlog in one turn or one S3.

**Execution procedure after ratification:**

1. LT01–LT12 are accepted in their canonical owners. Preserve LT03's experiment gate and implementation/evidence separation.
2. Update grammar, source doctrine, topic/foundation mirrors, projection/API-change policy, diagnostics/formatter expectations, examples and roadmap dependencies together for accepted amendments. Preserve source implementation status separately.
3. Author the first bounded execution goal from Sprint 0/1 within the active completion context, naming final owners, profile, negative evidence and deletion search. Keep the unconfirmed audit hypotheses explicitly unconfirmed until tested.
4. Implement and review one vertical increment at a time. When a source amendment lands, migrate its first-party users and delete the replaced route in the same settled change; do not retain compatibility branches.
5. If an experiment rejects a proposal, close it with evidence and leave current source untouched. If a shipped increment regresses, revert the complete unpublished increment to the preceding coherent state; do not restore a parallel legacy route. Published changes follow the explicit cohort/API migration policy.
6. Qualify the resulting product against Sprint 8. Report the exact useful domain, targets, evidence and limitations. Expansion into other markets follows new product evidence rather than the numerical rating goal.

The ratified commitments are local reasoning, precise cost/ownership, useful ordinary composition, bounded compilation/runtime behavior, real distribution, and independent user evidence. Their implementation remains accountable to the existing semantic owners and executable receipts.

## 14 September 2026 gap assessment

The owner's fifteen-proposal reassessment is recorded in
[the disposition and acceptance matrix](history/fable-design-reassessment-2026-09-14.md).
It extends LT03 with built-in bits, range values/slicing and surviving pattern
bindings; LT05 with callable result-contract completion and consumer-bound
Foundation work; and LT11 with bounded homogeneous selection after containment.
Validated aggregate construction authority precedes typed parsing/serialization
breadth. Nominal arithmetic accompanies its real scalar/temporal consumer.

LT02 keeps inferred public contracts and optional deliberate pins, with
baseline-linked API drift and complete failure-site tooling under LT08.
LT04 retains explicit resource policy: neither an automatic cleanup tier nor a
unique-cleanup resource default is accepted. LT03's restricted-if human comparison
is still required. Explicit platform authority is completed without deleting
effect facts or granting ambient/test-package privileges. (Superseded: the
human comparison is withdrawn by decision-log D3, and platform authority is no
longer a prerequisite under D9.)

[The roadmap](roadmap.md) now places these amendments in dependency order.
The sprint numbers above remain thematic groupings, not dispatch instructions.
No new feature state or independent review clearance follows from this document.

## Name-first declaration follow-up

The owner accepted [CORE-DECLARATIONS-001](history/name-first-declarations-plan.md)
on 14 September: name-first named value slots, preserving semantic roles,
inferred types/modes and use-site labels. This is a LT01/LT03 source-consistency
amendment, superseding the earlier choice to retain type-first parameters and
fields as the final target. A dedicated S12 migrates grammar and the whole
active source/tooling/reference inventory after S11. Callable/result-relation
and resource/lending work moves to S13. Existing product acceptance is retained.

## N1–N12 follow-up

[The corrected follow-up](history/claude-follow-up-reassessment-2026-09-14.md) extends
LT01/LT04 with exact transitive Clone/backing and rebase-or-reject derivation;
LT05 with proved retained mutable partitions, finite disjoint access, sealed and
hidden opaque aggregates, named static opaque storage and the existing Pool
road. LT03 gains finite enum/flags behavior; LT02/LT08 retain real coherence checks
and only proof-qualified equivalent repairs. Consuming names communicate actual
semantics without a whitelist. [The roadmap](roadmap.md) alone sequences work;
derived Clone does not block partition iteration and accepted design advances
no evidence state.
