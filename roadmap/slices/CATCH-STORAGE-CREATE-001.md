# CATCH-STORAGE-CREATE-001: `catch` over a storage `Create`

| Field | Value |
| --- | --- |
| Lane | G (bundled with GENERIC-CATCH-ARGUMENT-001; filed in lane C) |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | handling allocation failure where a container is created (`List[T].Create(n) catch { … }`), as the SPLIT-RELATION-001 program does |
| Decisions | P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | landed (bundled with GENERIC-CATCH-ARGUMENT-001) |

## Goal

A `catch` whose handled expression is a storage creation (`List[T].Create`,
and any other creation lowered to a boxed create with a captured allocation
failure) builds and runs. Today the program binds and then fails HIR
verification with an infrastructure error that has no source location.

## Why now

Found by the GENERIC-CATCH-ARGUMENT-001 reviewers (surface 1, finding F3). It
is not generic-specific and reproduces on the base of that slice. The
SPLIT-RELATION-001 spec program uses the same shape.

## Problem and regression

The program must exit 42; today `bukc build` reports
`infrastructure: ConsumerVerification "HIR003 malformed expression HirCatch
({ Kind = HirBoxCreate …`. The same happens with `in: temp` inside a
`scratch` block.

```buk
module Main;

export func Main(in storage: Allocator): i32
{
    var values = List[u32].Create(1) catch { _ => panic, };
    return 42;
}
```

## Scope

- Find why HIR verification rejects `HirCatch` over `HirBoxCreate(_, HirCapture, …)`:
  either the binder's capture edge for a storage creation under `catch`, or
  the verifier's admission of that edge. Repair the owner so every storage
  creation with a captured failure verifies under `catch`, `attempt` and
  `try`.
- A shape that is genuinely outside the language gets a located user
  diagnostic (DG1), never an infrastructure error.

## Acceptance

- The program above exits 42 (corpus `run` case), and so does the same
  creation under `attempt` and inside a `scratch` block with `in: temp`.
- The handler path runs when the allocation fails (an allocator that refuses,
  if the test Std offers one; otherwise a native test with a failing
  allocator).

## Flagship use

Compiler-only; SPLIT-RELATION-001's program is the first consumer.

## Landed

- **Owner.** The binder admits a Box-valued `catch` only when its handler
  stops, and a Box-valued `match` only when every arm stops (SEM152): a
  handler that stops yields no second owner, so the creation keeps its
  provenance. HIR verification rejected every Box-valued `catch` and `match`
  (the Box result type guard of `HirCatch` and `HirMatch`), so the binder's
  admitted shape failed with HIR003. HIR now admits a Box-valued join whose
  other arms all stop (`boxJoinAdmitted`), which contains the binder's shape
  (the binder additionally requires a match arm to be a `fail`, `panic` or
  `trap` root) and is sound for any stopping arm, since no second owner reaches
  the join; nothing is special to List.
- **Corpus.** `tests/corpus/run/failure/catch-storage-create` (List and Box
  creations under `catch`, and the handler path through an allocation the
  allocator refuses, failing outward); `attempt-storage-create` and
  `attempt-storage-result` (`attempt` over a creation and over a call that
  returns a List); `catch-std-container-create` (a Std container with an
  `in storage:` destination); `catch-storage-create-scratch` (List and Box
  creations in a scratch allocator with `in: temp`);
  `fail/failure/catch-storage-create-value-handler`
  (SEM152 for a handler that yields a second owner).
- **Not covered here.** A scratch allocator that runs out of capacity panics
  (`language/failure.md`), so the handler path uses an oversized request on
  the ordinary allocator. Binding the List payload of the `attempt` Result in
  a match arm (`.Ok(values)`) fails with MIR043; that match-lowering defect
  belongs to the match slice (BOX-PAYLOAD-BINDING-001), and the corpus uses
  `.Ok(_)` until it lands.
