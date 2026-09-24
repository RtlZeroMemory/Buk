# Abstraction composition amendments and delivery gates

**Accepted:** owner direction of 2026-09-08, following the supplied PRO review
of design snapshot `873d01ad90125fcf0a91180b53e92a309a923131`.
**Reconciled against:** local base `d2b9a230fa054e93e36ad7d5763cb1f73d830132`,
with a separate executor actively changing CORE-CONST-001. These are accepted
design decisions and finite acceptance, not implementation or test evidence.
[The roadmap](roadmap.md) remains the sole execution queue.

## Decisions and scope

| Decision | Disposition | Unique purpose / owner |
| --- | --- | --- |
| Consuming `From[S]` | Accept breaking protocol amendment | Transfer an existing owner into a new value/error domain; [failure](../language/failure.md). |
| Checked implicit conversion eligibility | Accept | Prevent automatic failure propagation from introducing Panic/Trap, suspension or allocation; same selected nominal conversion owner. |
| Explicit > exact inherent > default fulfillment | Accept, complete implementation | Make defaults genuine fallbacks and expose changed dispatch selection; [interfaces](../language/generics-interfaces.md), [evolution](../language/evolution.md). |
| Expected callable context through ordinary source | Complete existing design | Remove redundant locals/annotations without inventing ownership; [callables](../language/callables.md). |
| Owned callable storage and advanced erasure eligibility | Cement existing boundary and finite completion | Separate static abstraction, environment ownership, storage and runtime dispatch; same callable/interface/ABI owners. |
| Per-operation `Error = E` on Map and Collect | Accept bounded experiment with admission gate | Select a deliberate error domain once; preserve strict defaults and the single Iterator. Production admission requires the evidence below. |

KEEP: Look/Change/Take, principal inference, nominal conformance, one Iterator,
finite relations, separate failure/Result/Panic/Trap, explicit storage, Discharge,
StorageReclaim, static/opaque/erased distinctions and the existing meta route.
Each preserves authority, ownership, execution or representation that source
must not silently change. COLLAPSE: redundant callable annotations and canonical
error-forwarding plumbing after their corresponding admission. DELETE on
replacement: observing From, default-first fulfillment, duplicate adapter
bridges and obsolete tests/examples. No compatibility protocol, universal
callback wrapper, common-error search or second dispatcher is authorized.

## Placement around the active executor

The original in-flight const publication is now complete through `52634454`.
The four subsequent repairs and compiler refactor are also published. The owner
now schedules five product groups as [eight substantial slices](history/post-refactor-slices.md),
with one fresh worker per publication under [the live roadmap](roadmap.md).
Do not restart published process/borrow/generic repairs or splice a protocol
migration into an already settled candidate. Live state controls the active goal.

The remaining current program is:

1. CORE-CONST-001 and INDEX, then CORE-INFERENCE-001 A/B from the
   [local inference amendment](history/expression-local-inference-plan.md), then existing
   Writer/WriteAll and caller-buffer Copy.
2. **CORE-CONFORMANCE-001:** bounded fulfillment and dispatch evolution.
3. **CORE-NUMERIC-001, part A:** consuming From and implicit eligibility across
   owned errors and scalar conversions; publish the complete protocol with CONFORMANCE in S04.
4. **CORE-INFERENCE-002:** delayed integer defaulting, then
   **CORE-NUMERIC-001, part B:** the finite numeric matrix/native bridges.
5. **CORE-CLOSURE-002:** existing direct contracts/Discharge forwarding plus
   full contextual integration at these boundaries, reusing CORE-INFERENCE-001.
6. Existing STORAGE and SCRATCH outcomes, then the exhaustive STD-MODERN-001.

The inserted conformance outcome stabilizes the selected nominal operation
before conversion and callable policy matrices depend on it. From moves before
numeric breadth so primitive and generic conversion contracts migrate once.
Delayed defaulting follows that contract and precedes the matrix; it changes
literal timing/checked widths, never conversion eligibility or fixed typed values.
If an IO repair actually requires consuming conversion, pull only that complete
prerequisite forward under the existing dependency rule; these changes do not
otherwise delay the independent IO outcomes.

The absent Map/Collect implementation and full owned/advanced erasure do not
become prerequisites for modernizing already implemented Std. After the saved
program, product task 2.3 delivers the minimal Iterator surface, then
**ITER-ERROR-001** settles the Map/Collect experiment before task 2.4 widens
resource/lending materialization. **CORE-ERASURE-001** delivers the owned
callable boundary and fixed runtime-interface contracts before the first stored
callback/erased-interface Runtime or library consumer that needs them. Select
that gate from actual representation/execution prerequisites; it does not block
unrelated native paths, IO, artifact qualification or synchronization.

These later gates remain outside the saved modernization goal. If a source
requiring either is added during that goal, finish its minimal complete
prerequisite before claiming that source modernized. Later new Std APIs get
their own standards review; an absent future API does not reopen completed
whole-implemented-Std coverage.

## CORE-CONFORMANCE-001: predictable fulfillment and evolution

The previous canonical document said default-first. Current Binding already
tries explicit/inherent candidates before fallback in bounded paths, but filters
out mismatches, and the capability ledger still leaves default bodies open.
This slice reconciles and completes behavior; changing the prose proves no
compiler support.

Use existing Binding/SignatureBinding, HIR/MIR, Specialization,
ProjectionContracts/Projection/ProjectionApiDiff and semantic-service owners.
Select semantic-generics-interfaces with triggered projection/native lanes.
Complete bounded ordinary default bodies needed by the acceptance, including
ordinary generic substitution, without pulling in general associated inference.

- Explicit slot implementations win and incompatible explicit bodies diagnose.
- Otherwise inspect accessible target-owned same-named inherent declarations
  at the producer conformance site. Exactly one fully compatible member wins.
  Multiple compatible members diagnose; a nonempty candidate set with no
  compatible member diagnoses its mismatches instead of falling back.
- Only an empty accessible inherent candidate set permits the interface default.
  Unrelated functions/extensions and inaccessible foreign members cannot change
  selection. Specialization still selects the nominal conformance first.
- Check the complete normalized callable contract, not names/signatures alone.
- Project the selected slot/target identity and explicit/inherent/default kind
  through the existing conformance record. Current MemberBindings already stores
  exact target pairs; derive kind from authenticated facts or complete that same
  representation. Do not introduce another dispatch metadata system.
- API diff reports old/new target and fulfillment kind separately from a body
  edit to the same target. Selection changes are API-relevant, without claiming
  algorithmic inequivalence or automatic source breakage.
- Preserve deliberate explicit conformance bodies. Equal current callable
  contracts do not authorize a fix that removes an intentional dispatch choice.

Acceptance: distinct inherent/default results through direct, generic and
admitted erased calls; explicit overrides; no-member default; incompatible
authority/failure/effect/execution/backing neighbors; ambiguity; addition of a
default preserving inherent selection; addition of an inherent changing and
reporting a former default; same-target body change; source-deleted consumers
using producer mapping; invalid target/kind/contract/specialization metadata.
Do not require advanced erasure to prove ordinary slot selection.

## CORE-NUMERIC-001 part A: consuming conversion foundation

The canonical target is:

```rust
export interface From[S]
{
    func From(take S value): Self [pure, noalloc];
}

conform ImportError to From[ParseError]
{
    func From(take ParseError error): ImportError
    {
        return .Parse(take error);
    }
}
```

This fragment illustrates accepted semantics, not a compiled fixture.
The failure owner defines eligibility separately: implicit propagation needs
one selected safe Direct/infallible/pure/noalloc/no_panic/no_trap conversion.
An otherwise legal explicit From call may still have Panic/Trap behavior; its
contract does not become eligible merely by omitting typed failure.

Migrate Kernel, Builtins/primitive identities, Binding, Hir conversion checks,
Mir failure transport, ABI/backend, projection/capsules and all extant
conformances/fixtures together. Binding and Hir currently require Look for From,
and Mir constructs a Look pass: replacing only the Kernel declaration is not a
complete change. Historical tests deliberately admit a panicking implicit
conversion; replace that expectation with rejection while retaining explicit
call behavior. Select semantic-typed-failure or semantic-generics-interfaces
with required ownership/Panic/projection/native lanes covering the whole slice.

Acceptance:

- Transfer an owned String diagnostic through an application error, preserving
  backing and exactly one owner. Explicit `take` retires a named source;
  proven-Copy inputs can satisfy Take without retiring the caller's binding
  unless explicitly taken. Test direct primitive and nominal constrained calls.
- Move rejected resource/callback payloads intact. Their obligations survive
  wrapping and an empty catch cannot discard them. No cloning, allocation,
  retention or lifetime extension is manufactured.
- Reject stale arena/backing, observing a non-Copy source where transfer is
  required, conversion chains, duplicate/ambiguous edges, unsafe or implicitly
  ineligible conversions. Prove eligibility from the exact selected member,
  including substituted generic and source-free contracts; no unresolved or
  forged eligibility bits and no same-signature counterfeit edge.
- Native failures convert exactly once; native catch/attempt still see the
  callee's original error before ambient conversion. Same-domain propagation
  remains identity. Explicit conversion behavior remains its ordinary contract.
- Public eligibility weakening invalidates the correct consumers even when
  the protocol's declared pure/noalloc ceiling is unchanged. Source-free
  capsules preserve private selected identities, authority and backing.

The later `@derive(From)` stage generates consuming payload-preserving wrappers
through the one ordinary evaluator/semantic-view/generated-admission route.
Migrate any existing generator with the protocol; do not invent a special
generator merely to implement this slice. The reserved derive acceptance gains
owned/resource success, duplicate-source rejection and backing/cleanup proof.
Derived wrappers preserve the entire payload; arbitrary handwritten From does
not promise preservation of all diagnostic information.

## Callable completion and CORE-ERASURE-001

CORE-CLOSURE-002 keeps its existing scope, outer authority, direct Discharge and
module-owner acceptance. Add expected callable propagation through transparent
aliases, return expressions and ordinary generic substitution for the admitted
paths. Fresh lambdas must not need typed intermediate locals solely for the
compiler. Missing/conflicting context diagnoses; no standalone/global inference,
inferred escaping or silent Take/Copy/Clone/Retain/Shared is added.

Owned `CallableBox.Erase` is already designed but absent in the inspected
production surface. CORE-ERASURE-001 implements that existing single operation,
not a family indexed by invocation kind/execution. Its expected result fixes
the callable signature; the concrete environment and selected Discharge prove
cleanup independently. A recurring domain alias is allowed; a one-use modifier
alias or opaque wrapper without a new invariant is not a repair.

The existing factory takes `using Discharge[F]` and fails AllocError. On failed
allocation it discharges the uncommitted value by that selected policy. APIs
promising returned ownership instead return the intact rejected callable; these
are distinct policies, not interchangeable error spellings. After successful
handoff the caller cannot discharge again. Erased value-specific environment
cleanup and the general policy needed by replaceable mutable slots remain
distinct. No new rejected-error family is required for a discharging factory.

The final interface erasure eligibility matrix is owned by
[interfaces](../language/generics-interfaces.md): represented layouts, fixed
slot-relevant associated types/errors, represented same-type Self relationships,
projected backing/retention/cleanup, and fixed admitted execution. Arbitrary
method-generic/HKT operations stay static without an approved runtime strategy.
The current one-method/scoped/Look restriction is an implementation limit, not
the final law. Never silently lift Direct into Suspending.

Deliver complete representations in dependency order: owned Direct callable
construction/cleanup; finite associated-error and lending interface boundaries;
Suspending callable representation only with its actual frame/runtime proof.
Each can be a complete independently published sub-slice. The first consumer
waits only for the sub-slice it needs; the full named gate remains incomplete
until its required matrix is evidenced. Use existing semantic/projection/ABI/
LLVM/service facts; select ownership/storage/projection profiles and actual
advanced-concurrency execution where suspension/crossing is exercised.

Acceptance: target-typed alias-returned inline lambda and substituted generic
target; repeatable owning versus one-shot consuming captures; explicit Copy
snapshot; borrowed capture escape rejection; allocation rejection; never-invoked
cleanup; exactly-once handoff and replacement; fixed associated error dispatch;
lending invalidation; generic/HKT, unresolved Self/associated/execution and
malformed cleanup/backing refusals; source-free/native parity. Explanations
separate invocation, captures/backing, storage, failure, execution, dispatch and
cleanup. Descriptor size is not captured-environment size or a storage promise.

## ITER-ERROR-001: deliberate pipeline error selection

**S11 settlement (15 September 2026):** admitted for Map and Collect on Copy-item
List materialization. Executable evidence is
[s11-iterator-collect-acceptance.md](history/s11-iterator-collect-acceptance.md).
Resource/lending residual disposition remains S13. Independent combined review
remains deferred. The original gate text follows as the contract that S11
executed.

This was an authorized experiment alongside product task 2.3. Start after real
minimal Map/Filter/MapError/List Collect and consuming From exist. No full
Runtime or general meta is a prerequisite.
Use semantic-generics-interfaces/stdlib-core with triggered ownership,
projection/native lanes through the same Iterator and failure owners.

```rust
// Candidate API: Error must be a real labeled generic parameter.
let records = lines
    .Map[Error = ImportError](ParseRecord)
    .Collect[List[_], Error = ImportError](in: storage);
```

For each operation explicitly selecting E, every contributing failure F must
be Never, exactly E, or have one eligible direct consuming From[F] for E. E stays
the selected published error even when all contributors are Never. Map adapts
source Next and callback failures; Collect adapts iterator and its actual
declared target-construction failure. Do not assume that target failure is always
AllocError: rejected incoming owners must be discharged by the established
materialization policy or retained in the intact declared payload.

Without the label, preserve strict MergeFailure and CollectError/Never
reductions. Do not infer E from enclosing fails, expected result or another
adapter. The choice is local; a later incompatible Map selects its own E or
diagnoses. Do not rewrite a named callback's public signature, unwrap Result
items produced by attempt, or introduce anonymous error trees and flatten them.

Resolve the adaptation before verified HIR/MIR through existing selected
conversion identities. Preserve laziness, source-before-callback order,
invocation counts, failure precedence, backing, partial destination and residual
source disposition. Immediate source/callback construction failures remain
ordinary immediate control; a catch around lazy construction does not cover
future Next calls. MapError and catch remain for role-specific translation,
enrichment, recovery or an ambiguous repeated source type.

Admission requires one complete native file/read/parse/collect program and an
equivalent loop plus the current explicit MapError/catch version, with identical
bytes/items/errors/cleanup, source-free behavior and independently reviewed
readability. Test Copy and owned error payloads, identity/Never cases, explicit E
with infallible contributors, missing/duplicate/ineligible edges, successive
adapter boundaries, construction-time failure, lazy conversion exactly once,
target failure and cleanup. The grammar already has labels, but declaration
defaulting/omission and normalized adapter identity must be specified and tested
before promotion; do not add general dependent-default machinery for this alone.

S11 executed that gate for Copy-item List Collect and admitted Map and Collect
together. Independent combined readability review remains deferred under
`deferred-combined`; the author ergonomics check is recorded in the acceptance.
Do not expand labeled Error to every adapter. Task 2.4 / S13 carries the full
resource/lending residual-disposition matrix.

## Review, handoff and completion

Every implementation uses the existing one-writer, three independent read-only
reviewer, exact-standard-hash, selected-S3 and harness publication loop. Reviews
cover semantic/ownership transitions, dispatch/projection identity, and actual
source ergonomics within all applicable standards. No broadened runtime claim,
new capability evidence or successful test receipt follows from this plan.

The original mixed compiler/design candidate published in `52634454`. For later
strategic edits, inspect the actual writer boundary: a docs-only candidate may
use foundation, but never publish a mixed compiler/harness candidate under that
receipt. The executor must include every changed input in its real reviews
and selected gate before publication. Preserve active/next state from actual
execution, and reread this plan at the next slice boundary.
