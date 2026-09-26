# SCOPE-EXIT-LOAN-001: loans end at block and loop scope exits

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | sound views of block locals; precise carrier reassignment |
| Decisions | P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-002](MEMORY-SAFETY-002.md); lands only as part of it.

## Goal

A view of a local declared inside a block or a loop body cannot be used after
that block ends, and assigning a new borrow to a carrier ends the loans it held.

## Why now

Found by the MEMORY-SAFETY-001 integration repairs; both reproduce on
`origin/main` before that slice and are outside its eleven items (the borrow
solver models function exits and loop backedges, not block scope exits):

- A view of a local declared inside an `if` block or a loop body, stored in an
  outer variable and read after the block, is accepted. In the loop form with an
  unconditional store it reads the last iteration's bytes. In the language model
  this is a dangling view: the backing local's scope has ended (the same class
  as LOCAL-ESCAPE-001). Today locals are function-lifetime frame slots with no
  LLVM lifetime markers, so it reads stale bytes rather than corrupting memory;
  it becomes memory corruption as soon as lifetime markers or stack-slot reuse
  arrive, so it is a P1 correctness defect.
- `var v = a.Tail(); v = b.Tail();` then changing `a` while `v` is live is a
  false SEM202: overwriting a carrier does not end its old loans.

## Acceptance

- The block and loop forms are rejected with a located user diagnostic naming
  the local and the later use; the same view used inside the block still builds.
- The carrier reassignment runs (exit 42), and a change of `b` while `v` is live
  is still SEM202.
- No shape produces `internal compiler error` text.
