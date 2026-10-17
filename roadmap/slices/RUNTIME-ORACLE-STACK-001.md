# RUNTIME-ORACLE-STACK-001: a stack-scope memory-error oracle

| Field | Value |
| --- | --- |
| Lane | H |
| Owner | lane C/H (backend instrumentation and the test oracle) |
| Minimum review tier | C (LLVM lowering and an evidence oracle) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Unblocks | runtime evidence for stack use-after-scope, which the heap oracle cannot see |
| Decisions | ruling BP-R121 (follow-up of BORROW-WITNESS-001 WITNESS, 16 October 2026) |
| Profile | stdlib-core |
| Status | queued (follow-up stub); scheduled after BORROW-QUALIFY-001 and before the first sprint of the [Std rewrite plan](../stdlib-rewrite-plan.md) |

## Goal

A memory-error oracle mode that catches a read of a local's stack storage after the local's scope
has ended, as `poison-quarantine-v1` (BORROW-BASELINE-001 T1.4) catches a read of freed heap
storage.

## Why

The T1.4 oracle works inside the runtime allocator: freed heap blocks are poisoned and kept in
quarantine. A dangling read of a stack slot never reaches the allocator, so the oracle passes it.

The trigger is already met. Two finds of the Final Borrow Checker programme are dangling stack
reads that the heap oracle could not see:
- n9 and its three siblings (BORROW-CORE-001 TOTAL-MIR);
- the block-storage reader of ruling BP-R107.

Both were proven by value-tagged storage instead, by hand.

## Design (outline)

- An LLVM lowering mode, selected like the heap oracle mode and recorded in the codegen identity.
- At each local's scope end the lowering emits `llvm.lifetime.end` and then stores a poison pattern
  into the slot.
- Stack coloring (slot reuse across disjoint lifetimes) is disabled in this mode, so a poisoned
  slot is not handed to a later local.
- A read check traps on a load that observes the poison pattern.

## Out of scope

- Heap behaviour (T1.4 owns it).
- Any verdict change: the oracle only executes programs the checker accepted.
