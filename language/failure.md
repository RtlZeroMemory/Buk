# Buk Typed Failure

This document owns typed failure control, propagation, fail, catch, attempt,
try, Result data, Option absence, Fault, and separation from other exits.

    export func Load(path: Path): Config fails LoadError
    {
        ...
    }

The success type is Config and the failure type is LoadError. A function
returning Result[Config,LoadError] has no failure edge; it succeeds with data.

Public, bodyless, interface, foreign, trusted, and unsafe boundaries spell E,
which may be a spelled failure set. A private body-bearing function, closure or
private generator may write bare `fails`; it infers the normalized failure set
of its escaping failures (IT4,
[ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md)). Bare `fails`
on a public (including public but not exported), exported, bodyless, interface,
trusted, foreign or unsafe boundary is SEM412.

The accepted consuming conversion protocol is:

```buk
export interface From[S]
{
    func From(take value: S): Self [pure, noalloc];
}
```

This 2026-09-08 [composition amendment](../roadmap/abstraction-composition-plan.md)
supersedes the observing From contract; [S04](../roadmap/history/s04-conformance-conversion-acceptance.md) migrates the complete
protocol and its consumers together. A named non-Copy source transfers with
explicit `take`. A proven-Copy source may satisfy Take without retiring its
binding; explicit `take` still retires that binding. A compiler-owned failure
value transfers through propagation without additional caller syntax. Moving
an error preserves its storage/backing and resource obligations; it does not
clone payloads, extend their backing, or discharge them implicitly.
A failure payload that borrows states its relation facts on the `failure` place
like a result does (decision FR1, [borrowing](borrowing.md)).

**Visible propagation.** Ratified change
([decision D1](../development/decision-log.md#language-decisions)): every
expression whose typed failure propagates out of the current function or
closure body is marked with the prefix `try`. `try` has one meaning: a failure
may leave here. Its operand is either a failing call, an expression containing
failing calls (one `try` covers every failing call in its operand), or a
`Result` value (the existing re-entry form below). A failing call that is
neither handled by `catch`, materialized by `attempt`, nor covered by `try` is
rejected (SEM416) with a machine-applicable fix (CAN019). `try await op` awaits and then
propagates. It obeys these edge rules
([decision D12](../development/decision-log.md#language-decisions)):

- `try` covers the failure edges of the calls in its operand. It re-enters a
  `Result` only when its operand has no failure edge that an inner `try` has not
  already covered. For
  `f(): Result[A, E1] fails E2`, `try f()` propagates E2 and yields the
  `Result[A, E1]` value; `try (try f())` also re-enters E1.
- A `try` whose operand has no failure edge and is not a `Result` value is
  redundant and receives a canonical-fix warning that removes it.
- A `try` inside a closure body propagates to that closure's own callable
  failure contract, never to the enclosing function. The enclosing function
  observes the failure only where it calls the closure.
- A `for` loop whose iterator's `Next` can fail is marked `try for` (or
  `try await for`). The marker covers only the loop's own `Next` edges; body
  calls need their own marker ([iteration](iteration.md),
  [decision EI-TRY-FOR](../development/decision-log.md#2026-10-08-era1-integration-001-integration-decisions)).

The remaining marker gates are settled by
[D-2026-10-07-13](../development/decision-log.md#2026-10-07-worker-c-derive-and-propagation-gates-d-2026-10-07-13).
Explicit `fail` marks the edge it originates, including in catch arms; calls
computing its operand still need their own try/catch/attempt coverage. A selected
call contract proven `fails Never` at body checking has no marker obligation.
Redundancy is judged from the visible selected contract while checking the
body/template. An unresolved generic failure parameter is potentially failing;
substituting Never later introduces no new redundancy warning.

An unmarked failing call outside a catch or attempt is rejected (SEM416, decision
EI-SEM416) with the machine-applicable fix CAN019 where a `try` can propagate the
failure; the marker is implemented (`lang.try-marker`).

A marked call's failure propagates by identity or exactly one visible
direct From[E1] for E2 whose selected safe conversion is Direct, infallible,
pure, noalloc, no_panic and no_trap. These are checked eligibility facts of the
exact nominal implementation, including generic substitution and authenticated
source-free use. Pure/noalloc and absence of typed failure alone do not prove
no_panic/no_trap. An otherwise valid explicitly called From can lack implicit
eligibility and retains its ordinary callable contract.
There is no chaining, Into search, logging, IO or allocation.
Adding a public From is a semantic API addition; removal or weakened eligibility
is breaking, including loss of proved no_panic/no_trap while its declared
pure/noalloc interface ceiling remains unchanged. An exported nongeneric body
does not project an internal selected edge, while a downstream-instantiated
generic capsule closes over every private
edge it consumed. Same-contract conversion-body edits change implementation
identity, and query invalidation follows the exact selected edge.

**Failure sets** (IT1–IT3). The failure type `A | B` is a set of member
types, n-ary by flattening. Normalization flattens nested sets, drops `Never`,
removes duplicates by type identity and orders members canonically by stable
type identity; a singleton is its member and an all-`Never` set is `Never`.
Generic members normalize at instantiation, in source templates, capsules and
source-free consumers alike. There is no source constructor for a set value;
`attempt` materializes a set into `Result[T, A | B]`. `.bki` projects the
canonical member order, and adding or removing a member of a public signature
is an API break.

A failure `E` propagates into any set containing `E`. A set converts into a
nominal `E` only when every member converts by identity, `Never` or exactly one
eligible direct `From` as above; a missing member is diagnosed by name with a
fix that adds a derived `From` case. A set converts into another set only when
it is a subset. No chain or `Into` search is followed.

`catch` and `match` arms select members by type with a type-ascribed arm
(`error: ParseError => ...`), and exhaustiveness is checked over the members.
A partial `catch` narrows the set: the unhandled members keep propagating and
need `try`. A type-ascribed arm for a non-member is SEM386; an arm that an
earlier arm already covers is SEM062. When an instantiation normalizes two
explicit type-ascribed arms to one member, the later arm is SEM415, reported at
the arm for a source template and at the consumer call for a source-free
capsule. The compiler's generated forwarding arms for the residual members of
a partial `catch` select nothing; they may become unreachable after
normalization without a diagnostic. The originating stage is not tracked: use
`MapError` or a wrapper error.

Fail originates failure and has Never type. Catch handles one expression's
native failure before ambient conversion:

    let config = Load(path) catch
    {
        .NotFound => Config.Default(),
        error     => fail error,
    };

The handler arms are match arms over the failure value: they cover it with the
[match coverage rules](control-patterns.md#coverage),
nested cases included, so a wrapped failure such as
`.Reader(.Unavailable)` needs no fallback once every nested case has an arm.
The success value and the arm results form one result join under
[delayed integer defaulting](inference.md#delayed-integer-defaulting--separate-semantic-amendment):
`Count() catch { _ => 0, }` with a `usize` result types the `0` as `usize`, an
arm of another type is one conflict with the success type, and a call whose
type argument is solved only from an integer literal takes a typed arm's type
before the literal defaults. An arm that calls a `Never` function anchors
nothing; it is not yet accepted as a value of the success type. A catch whose
handler arms all diverge (`panic`, `fail`, `trap`) keeps the success value as it
is, including an owned or MustDrop success type such as `List[u32]` or a
`@must_drop` struct.

Attempt materializes a native edge:

    let stored: Result[Config, LoadError] = attempt Load(path);

The materialized value is always the canonical Buk.Std.Kernel `Result`
application, selected by authenticated identity whatever the spelling `Result`
means in scope (PRELUDE-RESULT-001). A user declaration named `Result` changes
only what that name means in annotations; assigning an `attempt` value to it is
a type mismatch that names both declarations. A package graph without the
canonical `Result` cannot use `attempt` (SEM132).

Try re-enters control from Result data and obeys Copy/Take:

    let config = try stored;

`try` itself consumes a non-Copy Result container; a Copy Result remains
available. The obsolete `try take` spelling is rejected.

Result is data for fields, messages, batches, child outcomes, and delayed
handling. Option is presence/absence and never joins failure propagation.

Postfix call/member/index operators bind first, then unary operators, product,
sum, comparison, equality, logical `and`, logical `or`, `catch`, and assignment.
`catch` handles exactly its left expression; parentheses select a wider one.
Iterator exhaustion is `Option.None`, never failure. Adapter errors compose
as failure sets under [iteration](iteration.md); `MapError` is the only
adapter-level error mapping.

Reusable packages expose small typed failures. Applications may use an
explicit bounded FaultContext with one Wrap operation. It owns storage and an
exhaustion policy. Propagation never creates context or allocates a Fault.

Cancellation, panic, trap, process exit, and foreign unwind are separate.
Catch and attempt intercept none of them.

Panic is the safe-language invariant failure and controlled containment exit.
It runs every statically known armed `use` cleanup and `defer` in every exiting
safe frame through compiler/runtime-owned Panic continuations, then either terminates the program or becomes
`Panicked(PanicReport)` at an explicit containment boundary. Bounds/overflow, violated `AddReserved` or
scratch-capacity invariants, poisoned access, and recursive Once initialization
Panic rather than masquerading as typed failure.
Panic is not a source exception/catch system. An implementation may use an
explicit hidden internal control result or target-native unwind mechanics only
when they implement identical cleanup semantics. Verified `no_panic` calls may
erase the internal Panic continuation, and no Panic crosses a C boundary.
The terminal expression `panic` originates this continuation; startup is the
baseline containment boundary and maps an uncontained Panic to process status.

Trap is abrupt low-level fatal termination for violated unsafe contracts,
unrecoverable runtime/compiler invariants, or explicit fatal termination. It
runs no cleanup in the trapped frame and normally terminates its declared
domain/process. An in-process Scope, thread, lock, or runtime cannot convert a
Trap into a continuing observable result. Only a genuinely isolated outer
domain, such as a parent observing a terminated process, may report it.
The terminal expression `trap` originates this fatal exit.

A failed use initializer arms nothing. Once armed, typed failure is controlled
exit and runs static LIFO cleanup. Panic is also a controlled cleanup exit. A
consuming finalizer transfers ownership at successful call entry after argument
evaluation; the callee owns it on success, typed failure, cancellation, and
Panic. Before entry the caller retains it. Trap offers no recovery path on
which ownership can be returned. Retry returns ownership explicitly.

.bki and explain tools publish the origin, propagation path, selected direct
conversion, catch/attempt/try boundaries, and final type.

FFI treaties map status, sentinel, null, out, errno, and GetLastError into
ordinary typed failure while stating ownership and initialization on every
edge. Foreign call plus required immediate error capture is one ordered
boundary operation. Cleanup, helpers, allocation, callbacks, and instrumentation
cannot clobber the source before capture.

## Why ordinary propagation is implicit

An enclosing failure contract names the semantic domain. An uncaught fallible
call propagates through the existing identity/Never/one-direct-From rule;
catch and attempt expose handling or conversion-to-data boundaries.
Repeating a propagation marker at every same-domain call adds no new decision.
Option remains optional data and never acquires an automatic failure meaning.

The visibility obligation belongs to the
[semantic failure-site service](../compiler/services-tooling.md#failure-sites-and-public-contract-drift):
humans and tools can inspect every propagation destination and conversion.
Its current partial implementation is not a claim of complete editor coverage.
No extra source token or forwarding catch is required to compensate.

## Future generator failure boundary

[Generator iterators](generators.md), CORE-GENERATOR-001, retain this failure
algebra. Their written fails E describes Iterator.Error on deferred Next; the
inline factory itself is infallible. Ordinary unhandled fail terminates that
generator. `yield next expression;` instead forwards an operand's typed failure
as one failed Next and resumes after the statement later, with outer scopes
still live. Expression-local catches run before that boundary; an enclosing
body catch does not receive an error already forwarded by it. Existing
Never/identity/one direct From eligibility applies; Panic/Trap/cancellation are
not typed outcomes. ITER-ERROR-001 local selection is unchanged, including the
prohibition on enclosing fails/expected-result selection. No implementation
or universal error-union inference is admitted here.
