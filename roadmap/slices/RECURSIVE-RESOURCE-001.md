# RECURSIVE-RESOURCE-001: recursive storage that carries cleanup obligations

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership, cleanup, Panic paths, LLVM cleanup emission) |
| Depends on | [RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md) |
| Unblocks | recursive structures that hold resources (`File`, `Socket`), `Shared` claims, closures or `@cleanup` types; MustDrop-permitted generic recursion in collections and owner construction |
| Decisions | RS2 (the restriction this relaxes); BF-G3; MP1 |
| Verdict | **NEW.** No mechanism exists for discharging obligation-carrying recursive storage. RS2 rejects it fail-closed, and the backend blocks it at the reclaim cut. |
| Profile | stdlib-core |
| Status | proposed by the RECURSIVE-STORAGE-001 design (8 October 2026); not yet specified for implementation |

## Goal

Decide and implement how a storage-recursive type whose members carry a cleanup
obligation is disposed of. Explicit disposition must stay explicit:
StorageReclaim must never acquire hidden recursive resource destruction, as the
[constitution](../../language/constitution.md) requires.

## Why

RECURSIVE-STORAGE-001 admits only obligation-free recursive storage (RS2,
SEM150). A tree whose nodes hold a `Shared` label, a file handle or a closure is
rejected today.

## Questions the design must answer

1. **Disposal paths.** Which paths can a MustDrop recursive value take, and how
   does each cover every node without compiler-generated recursion through user
   code? The candidates are:
   - explicit consumption;
   - `use` of an exact `@cleanup`;
   - a captured `Discharge` policy in `List` or `OwnedArray`;
   - the exact-`@cleanup` discharge of a `Box` payload, which BF-G3 keeps.
2. **The storage-bearing payload bypass.** In
   `LlvmCleanup.dischargeElement`, a storage-bearing payload skips the dispatch
   word. Today that path is dead at run time for obligation-carrying payloads,
   because the policy loop clears the count first. Must the bypass change so
   that the user's exact cleanup or policy is the only discharge for an
   obligation-carrying recursive payload, and the plan can stop blocking it?
3. **Panic and cancellation coverage** of partially dismantled recursive
   structures.
4. **The stack model of recursive user cleanup**, and the explicit iterative
   teardown idiom. [RECURSIVE-TRAVERSAL-001](RECURSIVE-TRAVERSAL-001.md) may
   supply the loop surface.
5. **The template rules.** Lifting RS2's rules for MustDrop-permitted
   parameters, which today cover collection payload positions and owner
   construction sites.
6. **Callables and erased callable boxes.** Since the ERA1 integration (K46
   with CALLABLE-ENV-DROP-001), unmarked callable members of recursive nodes
   are storage leaves and only `must_drop` ones are roots (decision CE10). The
   remaining work is a constant-stack reclaim through callable environments:
   today the routine reclaims a callable member's environment by bounded native
   recursion per nesting level, which overflows at about 8,000 nested levels
   (the stack-model limitation in
   [RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md)). Erased interface owners
   stay roots (RS2).
