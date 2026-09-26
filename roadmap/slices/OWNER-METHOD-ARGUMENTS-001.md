# OWNER-METHOD-ARGUMENTS-001: explicit method arguments on a generic type's method

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B (binder) |
| Depends on | MEMBER-RESOLUTION-002 (landed) |
| Unblocks | writing a method's own type arguments on an application (`c.Pick[bool](true)`) |
| Decisions | MR3; P1, DG1 |
| Profile | stdlib-core |
| Status | queued (found by the MEMBER-RESOLUTION-002 reviews; pre-existing on origin/main 1479a428) |

## Goal

An explicit method type argument on a template method binds the method's own
parameter, never the owner's.

## Reproduction

```
module Main;
struct Crate[T] { item: T; func Pick[V](self, v: V): i32 { return 42; } }
export func Main(): i32
{
    let c = Crate[i32] { item: 1 };
    return c.Pick[bool](true);
}
```

It reports "SEM019 argument 1 to 'Pick' has the wrong type: expected
'Crate[bool]', found 'Crate[i32]'": the written argument is matched against the
template's first generic parameter, the owner's `T`. `c.Pick(true)` (inferred)
runs. The owner is the explicit-argument route for owner methods
(`resolveOwnedGenericApplication` / `resolvePartialOwnedFunctionExpression` in
`DeclarationCompletion.fs`): owner arguments come from the receiver and only
the remaining method parameters take written arguments.

## Tests

Corpus run cases for the method form and a receiverless static form
(`Crate[i32].Make[bool](true)`), and a fail case for a wrong arity (SEM076).
