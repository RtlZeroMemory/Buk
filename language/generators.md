# Generator iterators

Status: accepted future design, CORE-GENERATOR-001; not implemented or qualified.
The owner requested this amendment on 2026-09-16 to reduce custom iterator and
adapter boilerplate. It supersedes the earlier generator exclusion, without
changing the one [Iterator protocol](iteration.md). The implementation sequence,
test matrix and prospective Std source are in the
[generator plan](../roadmap/generator-iterators-plan.md).

## Declaration and construction

```buk
func Pair(first: i32, second: i32) yields i32
{
    yield first;
    yield second;
}
```

`yields T` replaces `: Return` on a body-bearing function declaration. Named free,
inherent and interface-default functions use the same declaration owner.
Source conformance-method generators are outside the first lane; this does not
exclude the compiler-generated Iterator conformance for a generator result.
A generator requires a block body; `extern`, `meta`, declaration-only and
expression-bodied generators reject. `return expression` rejects. Nested
ordinary functions do not inherit the enclosing generator's yield target.
There is no anonymous generator, generator callable type, yield-from, send
channel, AsyncIterator, LendingIterator, heap Generator object or Pin API.

A call constructs a fresh value with a declaration-scoped static opaque
representation implementing Iterator. Its associated Item is T. Its associated
Error is the written `fails E`, or Never when omitted. Each declaration and
ordinary generic application has a stable producer-owned representation
identity; calls have separate state, never a singleton. Factory callable values
have the ordinary callable type returning that opaque value.
This first-class road requires ordinary callable opaque-result identity and
projection qualification, including retaining the producer identity through an
inferred named function value; it is not permission to spell opaque in currently
unsupported callable-type positions or a new generator callable type.
Application identity includes the existing callable/captured-capability
representation dependencies, not merely printed type arguments; different
verified capture layouts cannot alias through a cached opaque application.

Argument evaluation is eager, once, in ordinary source order. Successful entry
captures values/policies and transfers explicit Take ownership. Look/Change
captures retain the ordinary loans in the returned carrier. The factory itself
is Direct, infallible and allocation-free: no body statement executes until
Next. Effects/failures of caller argument expressions remain at the call site;
failure before entry leaves ownership with the caller under ordinary rules.
Earlier eager Take arguments are staged under the ordinary caller-side call
disposition plan until successful entry: a later failing argument or policy
expression cannot strand them in an unconstructed generator. Named caller
owners remain caller-owned; owned temporaries retain their ordinary explicit
failure cleanup/transfer obligations. No Take capture commits early.
No partial frame can escape. Frame initialization introduces no fallible user
operation. If construction needs allocation or other work, write an ordinary
factory around the generator and keep its contract explicit.

`fails E`, the execution clause and effect/relation facts on the generator
declaration describe generated Next, not construction. `requires` constrains
the declaration/application, including capture and cleanup admission. Public
facts use the existing Next result contract (`Option[T]`, including
`result.Some`); references to source parameters denote their captured places.
Binding must distinguish both contracts structurally, not reinterpret an
ordinary factory failure slot late in lowering. Tooling shows both contracts.
Execution spelling follows the existing body-bearing ceiling/redundancy rules;
generator syntax is no exemption for `suspends always` where those rules reject
it.

The finite frame is stored inline and follows ordinary moves/backing rules.
There is no hidden allocation, boxing or virtual dispatch. An infinite layout
or unrepresentable retained backing rejects; the compiler cannot silently add
heap indirection. Explicit caller-chosen owning storage remains ordinary Buk.

## Yield and completion

| Statement/outcome | Current Next | State for a later Next |
| --- | --- | --- |
| `yield value;` | Some(value), evaluated once | Resume after statement |
| `yield next expr;`, expr produces Some(value) | Some(value) | Resume after statement |
| `yield next expr;`, expr produces None | None | Resume after statement |
| `yield next expr;`, expr has typed failure | That error, using the existing eligible conversion | Resume after statement |
| `return;` or body fallthrough | None | Done; all later calls return None |
| Unhandled ordinary `fail error` | Typed failure after terminal cleanup | Done; all later calls return None |

`yield` is a statement, not a value expression. A named non-Copy or unproven
generic item requires `yield take item;`; temporaries and proven Copy values
follow ordinary transfer rules. The frame no longer owns a transferred item.
`yield .None` means an item whose own type has that case, when valid; it is not
iterator termination sugar.

`yield next expr` requires an expression with a principal Option[T] success
type. It evaluates one expression once, not an implicit loop or flattening
operation. Its typed-failure edge is a nonterminal step outcome. Existing
expression-local catch handlers run first. If an error still escapes the
operand, the yield-next boundary captures it before an enclosing body catch;
only the existing Never/identity/one eligible direct From conversion into E is
allowed. It does not capture Panic, Trap or cancellation. An operand may not
contain a yield targeting this generator; use separate statements for those
continuations. Nonlocal return/break/continue retain ordinary control meaning
and produce no forwarded outcome if they exit before the operand completes.

Only operand-local exited scopes are cleaned before a forwarded outcome.
Enclosing body scopes/captures remain live. The successor state and ownership
transfers commit before the caller observes any outcome. Thus a failed Next
cannot accidentally re-execute the same callback or conversion on resumption.
`yield next fail take error;` uses the existing Never-valued fail expression,
not a second yield-failure syntax.

Failure while evaluating the operand of plain `yield value` follows ordinary
body handling: a surrounding applicable catch may handle it; an uncaught typed
failure performs terminal cleanup and enters Done. It never inherits
yield-next's nonterminal failure boundary.

Iterator has no general fused guarantee: None reports no next item for that
advancement, and ordinary consumers stop on it, but an explicit subsequent
Next is not prohibited. Nor does a failed Next universally terminate an
iterator. Generator `return` and unhandled fail are terminal; yield-next
explicitly preserves the complete existing adapter behavior. Replacing an
adapter with `for item in source { yield ...; }` is not generally equivalent:
that loop terminates on None and ordinary failure would terminate the frame.

## Execution, errors and authority

Yield is caller-controlled iteration, not async suspension. Await remains
explicit. Generated Next uses ordinary Direct/Selectable/Suspending inference
and ceilings; a suspending implementation still implements the same Iterator.
Direct specialization removes async scheduling/frame machinery, not the
persistent iterator state needed between Next calls. A generator can have a
parked iterator frame and a separately pending Next using the existing async
resume/containment ABI; it does not introduce another scheduler or runtime.

At most one Next owns the frame at a time. Recursive/concurrent advancement,
moving or releasing an in-flight frame rejects. Cancellation drains a pending
child/operation before closing backing or publishing terminal cleanup. No
async destructor is inferred. A surviving containment owner may retain drain
responsibility only through the existing explicit ownership transfer contract.
Controlled Panic follows existing cleanup/containment; Trap does not unwind.

Every yield is a lifetime/parking boundary. Verify captured and live local
loans, NoSuspendWhileLive restrictions, invalidators and storage generations.
Cross-thread Send/Share/ThreadLocal checks arise from actual crossing, not
merely from yielding on one execution context. A borrow into movable frame
storage cannot become a hidden self-reference. A loan of frame storage to the
caller is admitted only if ordinary lending rules prevent conflicting Next,
move, cleanup and release until it ends; live stored self-references still
require an existing representable proof or reject. No hidden pinning/rebasing.

ItemRelation is inferred through the existing sealed Iterator rule from the
generated Next and authenticated state transitions. Project the exact result
backing and normalized relation, including generic dependencies. Do not stamp
Independent or Forwarded onto every generator. Shared/exclusive lending and
fresh exclusive partitioning remain different proofs; a yield alone grants
no Disjoint fact. Filter/MapError preserve source relation only if the whole
body actually does; Map also accounts for callable result relations. Reject
non-principal or unrepresentable contracts rather than weakening them.

The first admission requires error values to be owned or independently stable:
errors cannot borrow movable/resumable frame storage without an independently
designed and projected failure-backing contract. This restriction covers both
terminal and forwarded failures. It does not erase legal external backing.

The standard adapters compose their errors as the normalized
[failure set](failure.md) of their contributors (`Self.Error | CallbackError`,
`Self.Error | AllocError`); `MapError` is the only adapter-level mapping.
Neither enclosing fails nor a later adapter selects an error type. Generator
syntax does not introduce inference for unconstrained Error parameters on
arbitrary functions; a private generator may write bare `fails` (IT4).
Conversion runs only on the corresponding failure.

## Cleanup and abandonment

Reuse [ownership, use, defer and Discharge](ownership.md) and exact callable
environment proofs. No Iterator.Close member, automatic resource destruction,
universal runtime armed flags or separate cleanup engine is introduced.

The frame has a statically known abandonment plan and, when it owns semantic
obligations, a generated concrete cleanup role reachable through its opaque
contract. Callers use/transfer/consume that owner by ordinary Buk rules; letting
a MustDrop frame fall out of plain scope still rejects. Cleanup is Direct,
infallible, noalloc, no_panic, no_trap, and abandonment-safe. Explicit cleanup
may destroy the whole iterator; normal yielded outcomes do not.

NotStarted already owns Take captures. Body use/defer registrations are not
armed until reached, so they cannot justify cleanup before the first Next.
Every obligation-bearing capture needs a construction-time selected, explicit
`using policy: Discharge[CaptureType]` witness with a unique verified binding to
that capture. Selection uses existing declared using parameters, never ambient
undeclared lookup or a policy guessed from a type's cleanup method. One witness
may cover several same-typed captures only if valid for each exact value; an
ambiguous association rejects. Ordinary obligation-free captures need no
semantic cleanup; a declared default-noop parameter still follows the existing
concrete, value-specific and replacement-stability proof rules. Unknown or
resource-bearing callable environments never inherit a previous no-op proof.

The captured policy itself and any borrowed policy environment must remain
valid for the frame lifetime; its own obligations need an existing finite
complete plan, never recursive policy-for-policy inference. Project provider
identity and bind it to semantic capture slots, not parameter-name conventions.
Shared providers must be reusable for every slot they cover.
Default policies cannot authorize later resource-bearing slot replacements.
Payload-capture cleanup is armed on successful construction in parameter order,
hence runs in reverse order after later body registrations. Policy providers
stay live until every dependent action finishes, even when their parameters
appear after payload parameters. Establish provider cleanup before dependent
payload registrations in the existing static captured-capability dependency
plan; reject a cycle or an unrepresentable dependency, rather than reversing
all parameter slots blindly. This does not reorder argument evaluation or
introduce policy inference. Transferring a capture
into a body use registration or another owner retires its original obligation;
there is no duplicate cleanup. A policy remains bound to a still-owned mutable
slot only when valid for every value that slot admits.

Each parked continuation records exactly the live captures, locals and armed
lexical actions. Body-owned resource locals crossing a yield require a reached
use/defer or other explicit complete abandonment plan; merely promising to
consume them on later resumption is insufficient. Partial initialization,
branches, loops, terminal exits and Panic use the existing static CFG ownership
plans, indexed by continuation state rather than a runtime destructor registry.
If no complete plan exists, reject the application; do not return an opaque
MustDrop value that has no usable consumption or cleanup road.

On exhaustion or unhandled failure, run reached actions once in LIFO order,
discharge residual owned captures by their selected policies, reclaim owned
storage, and enter an empty Done state. A subsequent use cleanup is a no-op.
Forwarded failure/None leaves outer registrations armed. Abandonment before
first Next cleans only captures; abandonment after a yield also cleans reached
body scopes. Already yielded items belong to the caller and are never cleaned
by the frame. Active item/backing loans can delay or reject destruction.

This design does not widen Map's Look callback to consuming Take, automatically
discard Filter's rejected resource items, or solve a missing Discharge policy.
Those remain explicit API/ownership decisions. The prospective examples in the
plan show the existing Copy input-item road, with ordinary specialization
ownership checks and no invented source Copy trait; resource/lending migration
must separately prove every admitted instance and preserve its public contract.

## Compiler and distribution obligations

Complete ordinary static opaque results with associated Item/Error/relation,
generic/default-method application identity, layout/backing/cleanup and
source-free capsules first. A source-level named opaque declaration is needed
only by a real consumer that must name stored representation; it is not a
blanket prerequisite for a declaration-scoped generated result.

Use the existing lossless declaration/parser, binder, typed HIR, MIR ownership,
specialization and projection owners. HIR carries generator origin plus
factory/Next contracts; MIR carries authenticated yield outcome/continuation
and state-indexed liveness/cleanup facts until ordinary lowering. Independently
verify terminal failure versus forwarded failure, exact state transitions and
ownership before erasing them. Async failure-exit lowering cannot silently
serve as nonterminal yield-next failure lowering.

Export stable factory/result/Next identities, associated values, normalized
relations, effects, capture policies, cleanup, layout and required resume-body
capsules through the existing authenticated .bki closure. Consumers do not
rebind source or search for an implementation. Source maps connect generated
state/Next/cleanup to original yields and captures. No adapter-name intrinsic,
parallel IR path, manual state-machine template expansion or weakened verifier
is an acceptable substitute for the owning language mechanism.
