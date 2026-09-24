# Inference-First Buk Source Standard

**Status:** mandatory amendment to `development/buk-code-standards.md` until the
main owner is reconciled by the active implementation goal.

First-party Buk follows one review rule:

> **If the compiler can prove it uniquely, do not make the programmer repeat it.**

This applies to Std, Runtime, dogfood, tests/examples, generated Buk, and later
self-hosted compiler code. Repetition means mechanical transcription, not an
intentional type/generic/parameter/capture assertion. The canonical
[source standard](../../development/buk-code-standards.md) and [local inference owner](../../language/inference.md)
preserve meaningful pins without requiring a comment on each one. Equal current
inference is insufficient reason for a reviewer or automatic repair to erase one.

## Required style

Prefer:

```buk
func Read(change buffer: Buffer): usize fails ReadError
{
    return await source.Read(change buffer);
}
```

over a body-colored declaration. Keep `await`; omit the inferred execution
class.

Prefer declaration-shaped higher-order parameters:

```buk
func Visit(
    nodes: Span[Node],
    func visitor(node: Node),
)
```

and use a trailing callable fact only when it is a real caller requirement:

```buk
func WithLock[R,E](
    change self,
    func callback(change T): R fails E [nonblocking],
): R fails E
```

Do not write:

```buk
change scoped nonblocking func change(change T): R fails E callback
```

unless a genuinely different power-road first-class callable type is required.
Do not hide an ugly ordinary signature behind a one-use alias.

Body-bearing `@cleanup` implementations do not repeat
`[noalloc, no_panic, no_trap]`; cleanup eligibility is inferred and verified.
Simple body-bearing functions do not repeat `[noalloc]` or other exact facts
merely to narrate the implementation. Explicit ceilings require a real API or
boundary reason.

### Closure authority is inferred; authority use stays visible

Normal closures omit capture lists and closure-parameter authority when the body
and expected callable contract have one principal solution.

Prefer the following designed closure-spelling fragment. `values` is a
MutableSpan; helper definitions, fallible Scope/Spawn handling and outcome
disposition are omitted in both comparison forms:

```buk
let (left, right) = values.SplitAtMut(mid);

Thread.Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(|| Sort(change left));
        scope.Spawn(|| Sort(change right));
    },
    in: arena,
);
```

over:

```buk
[change left, change right] |change scope|
{
    scope.Spawn([change left] || Sort(change left));
    scope.Spawn([change right] || Sort(change right));
}
```

The first form is not weaker. Binding must normalize it to the same Change/Look/
Take capture and parameter facts before verified HIR/MIR.

Keep `change` and `take` at real call/use sites:

```buk
Sort(change left);
Run(take state);
```

Those are meaningful authority operations. Capture-list or closure-parameter
modifiers that merely repeat the same uniquely inferred fact are ceremony.

Explicit capture lists remain the power road for deliberate semantics:

```buk
[value] |x| Read(value, x)
[change state] |x| Update(change state, x)
[take owner] || Store(take owner)
[copy snapshot] || Observe(snapshot)
[] || Constant()
```

Never make an escaping/concurrent closure legal by silently escalating Look to
Take/Copy/Clone/Retain/Shared. If an inferred borrow cannot escape, require the
programmer to express the real ownership/snapshot choice.

Failure style is similarly inference-first:

```buk
let value = Fallible();
```

when the failure domain already propagates. Use `attempt` only when failure must
become Result data. Use `try outcome`, never `try take outcome`; `try` owns the
consuming Result-to-failure transition.

A short `attempt` -> work -> `try` sequence is acceptable only when the work must
run after success and typed failure but not Panic. Mutex poisoning is the
canonical example. If a direct call gives the correct failure-path state, the
round trip is a review finding.

## Review checklist

A review of first-party Buk must challenge:

- body-bearing `suspends always`;
- body-bearing `suspends` that merely restates inferred execution;
- repeated exact effect/failure/relation facts already proven by the body;
- explicit `scoped` on ordinary callback parameters;
- prefix adjective stacks around callable parameters;
- `func change` used merely because the callback argument itself is `change`;
- explicit closure capture modes/list when body + expected callable contract have one principal result;
- `|change parameter|` / `|take parameter|` that only repeats a contextual expected callback parameter mode;
- nested closures that force outer capture repetition instead of propagating their inferred demand;
- any compiler behavior that silently escalates an inferred borrow into ownership/snapshot semantics;
- Result type annotations inferable from `attempt`;
- `try take`;
- `attempt`/`try` used only to emulate ordinary failure propagation;
- aliases/helpers whose only purpose is hiding source ceremony.

The reviewer asks first whether inference or the API is wrong. Do not normalize
compiler-facing syntax into Buk style.

## Power-road exception

Explicit source is correct when it conveys a semantic choice that the body does
not uniquely determine: bodyless/interface/foreign contracts, erased/first-class
callable identity, explicit Copy snapshots, deliberate early ownership capture,
unusual independent callable ownership/invocation modes, intentional public
ceilings, or a boundary whose guarantee is deliberately stronger/different than
the current body.

Such cases remain rare and should look rare.

The normative closure-authority details are frozen in
`roadmap/principal-closure-authority-inference-freeze.md`.
