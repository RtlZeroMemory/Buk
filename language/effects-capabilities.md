# Buk Effects and Capabilities

This document owns effect facts, explicit authority, using resolution,
allocation/execution facts, and projection-first contracts.

Effects record observable authority such as filesystem, console, network,
clock, process, foreign calls, synchronization, allocation, suspension, and
panic/trap potential.

Body-bearing code normally relies on projection:

export func ReadConfig(path: Path, in storage: Allocator): Config fails ConfigError
{
    let bytes = File.ReadAll(path, in: storage);
    return Config.Parse(bytes);
}

Bodyless and audited boundaries publish ceilings:

    interface Writer
    {
        func Write(change self, bytes: Span[u8]) fails WriteError
            [uses(Io), noalloc];
    }

An implementation, default, closure, or specialization cannot exceed a
declared ceiling.

An audited safe platform wrapper may publish a semantic effect such as Thread
while its exact implementation performs Ffi. Such translation requires resolved
authority over the complete underlying operation set, is preserved source-free,
and cannot be selected by package or function spelling. Unaccounted Ffi remains
visible and ordinary packages cannot self-grant an adapter.

A capability is nominal unforgeable authority. It is MoveOnly unless proven
otherwise, created only by its owner, and passed through parameters, fields, or
using bindings. It cannot live in ambient mutable global state.

    export func Load(
        path: Path,
        using files: FileSystem,
    ): Config fails LoadError
    {
        ...
    }

`using` marks an ordinary explicit parameter whose argument may be omitted.
For each omitted slot, the binder considers only visible lexical bindings
introduced by enclosing `using` parameters, applies ordinary same-name
shadowing, and retains candidates that directly satisfy the required nominal
type/interface and constraints and are live and passable under ordinary
Look/Change/Take and borrow rules at the call. Unavailable bindings are removed
before cardinality. Exactly one candidate is inserted as an ordinary call
argument. Zero typed candidates diagnose a missing argument/capability; typed
candidates with none available diagnose the required ownership disposition;
multiple available different-name candidates diagnose ambiguity. An explicit
ordinary argument such as `files: sandbox` wins. The sole exception to the
zero-candidate diagnostic is a nominal interface carrying the verified
`@default_noop` contract: after lexical selection, the binder may insert its
real typed zero-state default witness when the exact payload is obligation-free.
This is declarative interface semantics projected through `.bki`, not global
provider search, name recognition, or a nullable/raw no-op representation.
Callable eligibility is value-specific: the binder verifies the exact closed
environment, treats Look/Change captures as borrows, recursively checks Take
captures as owners, and rechecks that proof across cached specializations.

Imports, module declarations, globals/statics, fields, the prelude, runtime or
thread-local state, factories, conversions, member projections, and recursively
satisfiable values are never candidates. Direct nominal interface satisfaction
is allowed; multi-hop lookup is not. There is no graph or cycle to
solve, dynamic injection, ambient service, hidden dispatch, or call-site
`using` syntax. Allocator and FaultContext refine this same lexical rule in
[memory](memory-allocation.md) and [failure](failure.md).

Allocation and backing are distinct: an allocating call may return a scalar
with no backing; a noalloc call may return a borrowed view. Execution
Direct/Suspending/Selectable facts remain orthogonal to failure and effects.

.bki groups requirements, effects, allocation, backing, execution, crossing,
failure, and safety. Tooling explains the introducing operation, satisfying
capability, propagation, selected storage, and boundary ceiling.

Callable/iterator facts join source, capture, and body facts. Using selection
is complete during ordinary call binding; HIR receives the resolved argument
and no implicit search survives into later stages.

Crossing facts have one meaning:

| Fact | Meaning |
| --- | --- |
| Send | ownership may transfer to another execution context |
| Share | immutable observation may coexist across contexts |
| Sync | safe synchronized shared mutation; implies Share |
| ThreadLocal | value has native OS-thread affinity |
| NoSuspend | value cannot remain live across a suspension point |
| NoSend | movement is forbidden even if fields otherwise qualify |

They project structurally with explicit negative facts winning. Shared/Weak
movement requires Send; cross-context Shared.Get requires T: Share;
synchronized mutation uses a Sync payload such as Mutex/RwLock. MutCell and
unsynchronized CacheCell are NoSend and not Share/Sync. Closures and pending
operations join captured owners, loans, and runtime policy.

`Shared[T]: Send` only when T's ownership/final cleanup may transfer and the
control-block provider is cross-context safe. `Shared[T]: Share` requires
`T: Share`; Weak uses the same rules because Upgrade can create a strong claim.
Synchronized wrappers derive crossing only through their published constraints.
ThreadLocal, NoSend, and NoSuspend are distinct. NoSend forbids relocation but
does not forbid local suspension when the executor preserves the execution
context. ThreadLocal may cross suspension only with a same-native-thread resume
guarantee; pinning alone does not permit a NoSuspend guard across await. Scoped child crossing may be relation-proven even when a
borrow is not independently Send. Ordinary code cannot assert crossing through
unsafe conformance declarations; trusted Platform/FFI evidence is the sole nonstructural source.

Meta execution is Direct and capability-bounded. It receives declared content,
modeled target facts, semantic views, and bounded compiler scratch—never
ambient filesystem, environment, clock, randomness, network, process, FFI, or
runtime handles. Every observed input becomes a query dependency.

Extern calls intrinsically carry Ffi and no-unwind. Allocation/cost is
conservatively unknown unless exact audited evidence strengthens it; an unknown
extern cannot satisfy a `noalloc` ceiling. Raw declaration/call authority is a
separate resolved-graph permission that `unsafe` never supplies. Blocking is
orthogonal to Direct/Suspending and is nonblocking, blocking, or conservatively
unknown. Asynchronous completion does not prove nonblocking submission.
Blocking/unknown submit entries execute only through an explicit BlockingExecutor
or selected audited provider pump. The verified runtime-only LeafLock exception
permits bounded metadata contention, never application-controlled waits, user
callbacks, nested gates or syscalls while held; public Std.Sync remains Blocking.
[Runtime machinery](../std/runtime-machinery.md) owns that narrow protocol.
Foreign-thread callbacks use normal affinity and Send/Share/Sync crossing.
Unsafe never suppresses an effect, capability, allocation, or crossing fact.

FormatExpr joins capture effects/backing and the chosen sink failure; it owns no
allocation by itself. String.Format and builder growth publish storage/
allocation. Ordinary comparison/formatting/parsing has no locale capability or
ambient environment read; Globalization receives Locale explicitly.

Clock.Now and MonotonicClock.Now are separate explicit effects. Pure code has
neither an ambient wall clock nor an ambient timeout source. Native thread and
Std.Sync blocking operations project Thread/Blocking; Runtime synchronization
projects suspension only while waiting and never hides a BlockingExecutor.

## Platform authority completion

Explicit OS authority is a designed refinement of platform access, not a
prerequisite for Std platform or Runtime IO work
([decision D9](../development/decision-log.md#language-decisions)). Until it is
implemented, Std platform operations are reached through explicit calls and no
hidden service. Under the refinement, authority values permit operations;
inferred effects describe operations that may occur. Both remain projected and
checked. No capability keyword or uses/effect family is removed by it.

Use one authenticated platform root at executable entry and least-authority
values passed as ordinary arguments or existing lexical using parameters.
Extraction from the root is explicit; a nested using-parameter boundary supplies
ordinary lexical forwarding. There is no new local using binding, member-path
candidate search, ambient context or call-site using syntax. Existing handle
authority is accounted for rather than repeatedly requested without a purpose.

Implementing the refinement migrates the actual Platform APIs and their
Windows/Linux/root/foreign authority evidence atomically. Resolved-graph FFI
permission and audited effect translation remain necessary. Withholding a named
capability alone is not a sandbox for untrusted native code or code holding
other handles.
Test doubles use ordinary nominal interfaces and authorized factories; test
package kind does not unlock private constructors.
