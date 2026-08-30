# Inference-First Buk Source Standard

**Status:** mandatory amendment to `development/buk-code-standards.md` until the
main owner is reconciled by the active implementation goal.

First-party Buk follows one review rule:

> **If the compiler can prove it uniquely, do not make the programmer repeat it.**

This applies to Std, Runtime, dogfood, tests/examples, generated Buk, and later
self-hosted compiler code.

## Required style

Prefer:

```buk
func Read(change Buffer buffer): usize fails ReadError
{
    return await source.Read(change buffer);
}
```

over a body-colored declaration. Keep `await`; omit the inferred execution
class.

Prefer declaration-shaped higher-order parameters:

```buk
func Visit(
    Span[Node] nodes,
    func visitor(Node node),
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
- Result type annotations inferable from `attempt`;
- `try take`;
- `attempt`/`try` used only to emulate ordinary failure propagation;
- aliases/helpers whose only purpose is hiding source ceremony.

The reviewer asks first whether inference or the API is wrong. Do not normalize
compiler-facing syntax into Buk style.

## Power-road exception

Explicit source is correct when it conveys a semantic choice that the body does
not uniquely determine: bodyless/interface/foreign contracts, erased/first-class
callable identity, unusual independent callable ownership/invocation modes,
intentional public ceilings, or a boundary whose guarantee is deliberately
stronger/different than the current body.

Such cases remain rare and should look rare.
