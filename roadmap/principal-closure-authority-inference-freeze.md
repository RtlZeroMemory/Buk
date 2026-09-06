# Principal Closure Authority Inference Freeze

**Status:** design-frozen Normal-Buk amendment

**Ratified:** 2026-09-06

**Applies to:** all closures, higher-order APIs, structured concurrency, retained
callbacks, Std, dogfood, generated Buk, projection/source-free generic capsules,
canonical fixes, and future self-hosted Buk.

This amendment refines source spelling only. It does not weaken Look / Change /
Take, capture backing, crossing, Send/Share/Sync, MustDrop, StorageReclaim,
Discharge, callable invocation kinds, structured concurrency, or the one
borrow/concurrency relation solver.

The governing law is:

> **Authority is explicit where the program actually changes or transfers it;
> closure scaffolding does not repeat an authority fact the compiler can prove
> uniquely from the closure body and expected callable contract.**

Equivalently:

> **Infer the principal closure capture/parameter authority. Never infer a more
> powerful capture merely to make an escape or concurrency boundary type-check.**

This is an extension of [Inference-First Normal Buk](inference-first-normal-buk-freeze.md)
and the canonical callable semantics in
[`language/callables.md`](../language/callables.md).

## 1. Why this amendment exists

The current compiler already contains most of the semantic analysis needed for
this design. At the ratification checkpoint, closure syntax lowers an omitted
capture/parameter modifier to `Look` immediately. Binding later walks a closure
body, computes free-variable capture demand, and already joins those demands in
the useful order `Take > Change > Look`; however, it deliberately rejects every
inferred non-Look result with `SEM015 ... requires an explicit change capture`.

That creates transcription noise such as the following closure-spelling
fragment. Here `documents` is a MutableSpan; application helper definitions,
fallible Scope/Spawn handling and outcome disposition are omitted in both forms:

```buk
let (left, right) = documents.SplitAtMut(middle);

let outcome = Thread.Scope(
    capacity: 2,
    [change left, change right, query] |change scope|
    {
        scope.Spawn(
            [change left, query] ||
                Sort(change left, query),
        );

        scope.Spawn(
            [change right, query] ||
                Sort(change right, query),
        );
    },
    in: storage,
);
```

The semantically meaningful authority uses are already visible in:

```buk
Sort(change left, query)
Sort(change right, query)
```

The repeated capture-list `change` and contextual `|change scope|` add no new
choice. Final Normal Buk therefore writes:

```buk
let (left, right) = documents.SplitAtMut(middle);

let outcome = Thread.Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(
            || Sort(change left, query),
        );

        scope.Spawn(
            || Sort(change right, query),
        );
    },
    in: storage,
);
```

The normalized semantic result is still exactly:

```text
scope       = Change parameter
outer left  = Change capture
outer right = Change capture
outer query = Look capture
child 1 left/query  = Change/Look capture
child 2 right/query = Change/Look capture
Disjoint(left, right) must still be authenticated for concurrent mutation
```

No safety fact disappeared. Only duplicate spelling disappeared.

## 2. Visible authority remains a Buk invariant

This amendment does **not** infer away ordinary call-site authority.

Normal source keeps:

```buk
Sort(change left, query);
Consume(take owner);
Send(take message);
```

and does not canonicalize them to:

```buk
Sort(left, query);
Consume(owner);
Send(message);
```

A call/use site is where an existing binding grants exclusive authority or
transfers ownership. That is domain-relevant source information and remains
visible.

A closure capture list is different: it describes how an environment must be
formed so the already-written body can perform those visible operations. When
that environment mode has one principal solution, repeating it is compiler
ceremony.

## 3. Closure parameter authority is contextual

Buk closures are target-typed today: binding requires an expected callable
contract. Therefore an omitted closure-parameter modifier adopts the unique
source-facing parameter authority required by that expected contract.

If an API requires:

```buk
scoped func take(change ThreadScope[E]) fails E
```

then:

```buk
|scope|
{
    scope.Spawn(...);
}
```

binds `scope` as a Change parameter. Writing `|change scope|` is legal power-road
source when deliberately pinning the contract, but is redundant Normal Buk when
it merely repeats the expected callable mode.

An explicitly written closure parameter modifier remains a constraint. If it is
incompatible with the expected callable contract, binding rejects rather than
silently changing it.

This rule is local and principal. If a future language feature admits a closure
without an expected callable contract, that future feature must either derive one
principal parameter mode from the body or require explicit source; it may not
introduce overload search or global guessing.

## 4. Omitted capture lists infer the capture set and principal authority

When a closure has no capture list, binding discovers its free variables and
computes one capture demand per free variable from the already-bound body.

The semantic demands are:

```text
Look   ordinary observation / Look passing / shared borrowed use
Change exclusive mutation / Change passing / mutable borrowed use
Take   explicit ownership-consuming or ownership-transferring use
```

The principal result is:

```text
only Look demands                 -> Look capture
any Change and no Take demand     -> Change capture
an admissible consuming demand    -> Take capture
```

A Take demand may dominate ordinary reads because the closure owns the captured
value. It does not magically make an otherwise invalid mutable owned environment
legal: if body uses require a combination the callable/environment model cannot
represent, binding diagnoses rather than guessing.

The callable invocation kind remains independently inferred/checked. A
repeatable `func` cannot acquire a Take environment merely because body analysis
finds a consuming use; the diagnostic asks for a one-shot context or an explicit
refactor.

Change inference still requires the original binding to be mutable and the
expected callable invocation kind to permit mutable environment access.

## 5. Nested closures propagate capture demand outward

Capture inference is transitive through nested closed thunks.

For:

```buk
|scope|
{
    scope.Spawn(|| Sort(change left, query));
    scope.Spawn(|| Sort(change right, query));
}
```

child closure analysis first determines:

```text
child 1: left=Change, query=Look
child 2: right=Change, query=Look
```

Those child environment requirements are then uses of the enclosing closure's
free variables, so the enclosing closure derives:

```text
left=Change, right=Change, query=Look
```

This is required for structured concurrency, iterator adapters, nested callbacks,
provider expressions that reuse callable capture machinery, and generated Buk.
It must not require the programmer to repeat an outer capture list solely because
the direct use occurs in an inner closure.

## 6. Explicit capture lists are the power road

An explicit capture list pins the capture set and authority instead of requesting
normal inference.

Final meanings are:

```buk
[value]          // explicit Look capture
[change state]   // explicit Change capture
[take owner]     // explicit ownership capture
[copy snapshot]  // explicit Copy snapshot; `copy` is contextual in capture lists
[]               // explicitly capture nothing
```

The existing grammar already reserved `copy` in capture syntax while the current
lexer/parser does not implement it. This amendment resolves that drift in favor
of the grammar: `copy` is a contextual capture modifier, not a globally reserved
identifier keyword.

`copy` is admitted only for a proven-Copy value and means a snapshot at closure
construction. It is never inferred when snapshot-vs-borrow could change program
observation.

An explicit list is justified when the programmer intentionally wants to:

- pin/audit the exact capture set;
- force a borrow mode as an API/readability constraint;
- transfer ownership even though the body itself does not contain a consuming
  use;
- request snapshot semantics with `copy`;
- make a durable/escaping ownership choice that the compiler must not invent.

First-party Normal Buk omits the list when every capture has one principal
solution and no capture-set pinning is intentional.

## 7. No hidden escalation to satisfy escape or crossing

The compiler must never repair an invalid inferred borrow by silently choosing a
stronger semantic operation.

Specifically, an escaping/durable/concurrent boundary may **not** cause:

```text
Look   -> Take
Look   -> Copy
Look   -> Clone
Look   -> Retain
Look   -> Shared
Change -> Take
```

merely because the stronger form would make the program legal.

For a nonescaping/scoped closure, inferred Look/Change captures are admitted only
when the ordinary backing/lifetime/concurrency solver proves them valid.

For an escaping closure, inferred borrowed captures remain borrowed and fail if
the escape is not legal. The programmer must express the real choice, for
example:

```buk
[take owner] || Use(owner)
[copy threshold] || Check(threshold)
```

For retention, first create a named owner with an ordinary `Retain` call, then
capture that name with `[take retained]`. Capture lists contain names, not
initializer expressions. Likewise create/clone/detach an owner through the
corresponding normal Buk API when its unique semantics are needed.
No hidden duplication or ownership transfer is introduced.

### 7.1 Inferred Take requires visible consuming intent

Omitting a capture list may infer Take only when the closure body itself contains
an authenticated ownership-consuming demand, normally an explicit `take` use.

Thus this is canonical when the callable context is one-shot and escaping
storage/crossing is otherwise valid:

```buk
Thread.Spawn(
    || Run(take state),
    in: threadStorage,
);
```

The source still visibly says `take state`. Binding understands that satisfying
that body requires moving `state` into the closure environment at closure
construction, then consuming the captured owner when the closure runs.

By contrast, this read-only body:

```buk
|| Inspect(state)
```

must not become an ownership-taking closure solely because its destination is
escaping. If the borrow cannot escape, the compiler asks for an explicit
ownership/snapshot decision.

## 8. Copy values and representation optimization

Semantic capture authority and representation optimization are separate.

A proven immutable Copy value captured by Look may be physically embedded by
value when the optimizer/layout planner proves that doing so is observationally
identical to the semantic Look capture. This does not change the source capture
mode and is not a way to legalize an otherwise invalid escape.

A mutable Copy binding has observable snapshot-vs-live behavior. An escaping
snapshot therefore requires explicit `[copy value]`.

No implicit `Clone`, `Retain`, Shared creation, allocation, or boxing is ever an
optimization of capture inference.

## 9. Compiler implementation shape

This amendment should simplify the current pipeline rather than add another
capture solver.

### 9.1 Source syntax must preserve omission

The current parser eagerly converts omitted closure capture/parameter modifiers
to `Look`, losing whether the programmer omitted or explicitly constrained the
mode. Replace that with lossless closure-specific syntax.

The preferred shape is conceptually:

```text
ClosureExpression
    CaptureList: option<CaptureListSyntax>   // None means infer set/modes
    Parameters: ClosureParameterSyntax[]

ClosureParameterSyntax
    Mode: option<PassingMode>                // None means contextual

ClosureCaptureSyntax
    Mode: Look | Change | Take | Copy         // only inside explicit list
```

Exact F# naming is implementation policy. The invariant is not.

`[] || ...` and `|| ...` must remain distinguishable: the former pins an empty
capture set; the latter requests inference.

`copy` should be parsed contextually inside a capture list rather than becoming a
global keyword.

### 9.2 Reuse the existing body demand walk

The current `Binding.bindRepeatedCallback` path already binds the body against a
snapshot of outer locals, walks the bound body, records demanded PassingModes in
a dictionary, and joins demand with Take/Change precedence. Today the helper is
named around shared-capture inference and rejects the first non-Look demand.

Generalize that existing analysis into one principal capture pass. Do not create
a second analysis.

For every inferred capture it must perform the same validations and state
transitions as an equivalent explicit capture:

```text
availability
mutability for Change
callable repeatability/invocation compatibility
borrow/backing legality
crossing legality
Take retirement at closure construction
cleanup/use disarm for Take
callable-environment obligation computation
source origin / explain witness
```

Then rewrite the body to capture-local IDs exactly as the existing Look inference
does.

### 9.3 Parameter inference uses the expected callback contract

`bindRepeatedCallback` already receives source-facing expected closure modes plus
normalized parameter modes/types. If a closure parameter modifier is omitted,
use that unique expected source-facing mode. If an explicit modifier exists,
validate it against the expectation.

Do not infer parameter authority by name or API spelling.

### 9.4 HIR/MIR remain fully explicit

No `InferredCapture` variant survives verified binding.

Bound/HIR/MIR closed thunks contain the exact normalized capture arguments and
PassingModes already used by ownership/borrow/concurrency verification. Generic
capsules/source-free compilation carry that normalized result.

The relation solver sees no shorthand and gains no special Thread/Scope logic.

### 9.5 Canonical fixes and explain

Tooling should be able to explain:

```text
closure captures:
  left  Change  inferred from Sort(change left, ...)
  right Change  inferred through nested child closure
  query Look    inferred from observation

closure parameter:
  scope Change  contextual from Thread.Scope body contract
```

A canonical fix may remove an explicit capture list or closure-parameter modifier
only when rebinding the shorter form produces byte-for-byte equivalent normalized
capture semantics and does not remove intentional capture-set pinning.

Do not issue subjective style diagnostics for an explicit power-road list.
First-party code standards can still treat redundant lists as review findings.

## 10. Projection, hashing, and source-free law

Capture inference is completed before verified HIR/MIR.

Public callable type identity continues to project invocation kind, parameter
modes, effects, execution, failure, safety, crossing, and escape contract. Local
capture names/modes do not become public API merely because source omitted them.

Generic capsules that contain closure construction serialize the normalized
closed-thunk semantics needed for source-free specialization. A source-free
consumer never re-runs source spelling inference and never guesses capture mode.

Changing source from explicit to inferred spelling while producing the same
normalized capture semantics must not change the semantic public contract hash.
Tooling/source-origin companions may record that the fact was inferred.

Hostile HIR/MIR/.bki cannot mint a stronger capture mode, lose a backing loan, or
change Take retirement simply because source used inference.

## 11. Required acceptance matrix

Implementation is complete only with executable evidence for all of these.

### Contextual closure parameters

- expected Look parameter + `|x|` -> Look;
- expected Change parameter + `|x|` -> Change;
- expected Take parameter + `|x|` -> Take where the callback contract admits it;
- explicit incompatible parameter modifier rejects;
- source-free expected callable contract makes the same decision.

### Principal captures

- read-only free variable -> inferred Look;
- explicit `change value` use -> inferred Change;
- explicit consuming `take value` use in a one-shot closure -> inferred Take;
- immutable value requiring Change rejects;
- repeatable closure requiring Take rejects;
- callback kind forbidding mutable environment rejects inferred Change;
- nested child closure propagates Look/Change/Take demand outward;
- duplicate/nested demand is deterministic and declaration-order independent.

### Escape and ownership

- scoped Look capture remains accepted when backing proof exists;
- scoped Change capture remains accepted when exclusive proof exists;
- unproven escaping Look/Change capture rejects rather than escalating;
- escaping read-only non-Copy capture does not silently become Take;
- inferred Take is admitted only from visible consuming intent;
- explicit `[take owner]` can deliberately choose ownership even without an
  inner consuming use when the callable contract permits it;
- explicit `[copy value]` snapshots only proven-Copy values;
- mutable Copy escape without `[copy ...]` does not silently snapshot;
- no inferred Clone/Retain/Shared/allocation path exists.

### Concurrency

Acceptance must make this designed closure-spelling fragment compile without
capture repetition in a complete fixture. `values` is a MutableSpan; helper
definitions, fallible Scope/Spawn handling and outcome disposition are omitted:

```buk
let (left, right) = values.SplitAtMut(mid);

let outcome = Thread.Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(|| Sort(change left));
        scope.Spawn(|| Sort(change right));
    },
    in: arena,
);
```

and still rejects:

- the same mutable half captured by two concurrent children;
- overlapping ranges without Disjoint proof;
- owner mutation/reset/rewind/drop while inferred borrowed children are live;
- NoSend/ThreadLocal/raw-pointer crossing that explicit capture would reject.

### Explicit-list power road

- `[value]` pins Look;
- `[change value]` pins Change;
- `[take value]` pins Take;
- `[copy value]` pins Copy snapshot;
- `[]` forbids any free capture;
- adding an unlisted free variable to an explicitly pinned list rejects.

### Normalization

- explicit and inferred equivalent closures produce identical Bound/HIR/MIR
  normalized capture modes;
- source-present and source-free generic specialization agree;
- API diff sees no semantic change for equivalent public contracts;
- hostile phase mutation of an inferred capture mode rejects;
- tooling reports the inference witness without exposing solver-internal IDs.

## 12. First-party and dogfood gate

After implementation, first-party Normal Buk should not routinely contain:

```text
[change x] || F(change x)
[take x]   || F(take x)
[change a, change b] |change scope| ...
```

when omission has one principal result.

Rift/Weave are migrated opportunistically where real closures benefit. Beacon's
bounded-concurrency dogfood has a mandatory ergonomics requirement: partitioned
Thread/Runtime examples must use inferred capture authority and contextual scope
parameters unless an explicit capture list expresses a real ownership/snapshot
choice. If Beacon needs repeated capture modifiers merely to satisfy the
compiler, that is a language/compiler ergonomics defect, not acceptable dogfood
style.

The implementation should also compare the resulting scoped-concurrency source
against idiomatic Rust `std::thread::scope` examples. Buk is allowed to keep
visible call-site `change`/`take`; it should not lose the comparison because it
repeats the same authority in capture scaffolding.

## 13. Non-goals

This amendment does not introduce:

- implicit call-site `change` or `take`;
- hidden Clone, Retain, Shared, allocation, boxing, or erasure;
- global capture/overload search;
- lifetime syntax;
- runtime borrow/capture tracking;
- a second ownership/concurrency solver;
- automatic ownership escalation for escaping closures;
- a new callable invocation kind;
- closure-specific Thread/Runtime semantics;
- compatibility syntax or a second closure parser.

The result is deliberately small: source omits only facts the existing semantic
pipeline can reconstruct uniquely and then normalize back to the same explicit
ownership/borrow/callable truth.
