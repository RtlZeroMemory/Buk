# TUPLE-LET-OWNER-001: destructuring a tuple that holds a move-only element

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | tuple results and tuple bindings over `@move_only` and MustDrop values |
| Decisions | P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

## Goal

A tuple binding `let (a, b) = pair;` over a tuple with a `@move_only` element
moves each element into its binding (retiring `pair`) and builds. Today the
program binds and then fails HIR verification with an infrastructure error
that has no source location.

## Why now

Found by the GENERIC-CATCH-ARGUMENT-001 reviewers (added scope, surface A,
round 2). It reproduces on the base 4c4171e7.

## Problem and regression

The program must exit 42; today `bukc build` reports
`infrastructure: ConsumerVerification "HIR048 invalid storage transfer placement"`.

```buk
module Main;

@move_only struct Token { V: i32; }

export func Main(): i32
{
    let pair = (1, Token { V: 42 });
    let (a, b) = pair;
    return b.V;
}
```

## Scope

- Find why the tuple binding's element transfers are placed where HIR's
  storage-transfer placement check (HIR048) rejects them: the tuple-pattern
  binding in the binder or the HIR048 admission. Repair the owner so every
  element of a tuple binding transfers in a verified placement, for Copy,
  `@move_only` and MustDrop elements.
- A shape outside the language gets a located user diagnostic (DG1).

## Acceptance

- The program above exits 42 (corpus `run` case), and so do a tuple with two
  `@move_only` elements and a tuple returned from a function and destructured.
- A use of `pair` after the binding is SEM117 at the use; a MustDrop element
  follows its `use` provenance rule with a located diagnostic.

## Flagship use

Compiler-only.
