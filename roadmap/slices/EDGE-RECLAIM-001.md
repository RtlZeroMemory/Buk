# EDGE-RECLAIM-001: storage owners are reclaimed at nested scope exit

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR phase contract, ownership, async) |
| Depends on | MEMORY-SAFETY-001 (shares MirLowering, MirFlowVerification and MirTransforms) |
| Unblocks | storage `let`s in nested scopes; unmoved storage payload bindings in match, catch and `is` |
| Decisions | MJ6 (the restriction this relaxes) |
| Profile | stdlib-core |
| Status | queued |

## Goal

A storage owner (`Box`, `List`, owned array, and the types built on them) that a
nested scope or a pattern arm leaves unmoved is reclaimed at that scope's exit,
as [ownership](../../language/ownership.md) specifies for `StorageReclaim`.

## Why now

Today MIR admits `StorageReclaim` only from the Primitive phase, and MIR043
requires storage availability to agree at every join before it. The binder
therefore refuses a storage `let` in a nested control scope (SEM151) and, since
BOX-PAYLOAD-BINDING-001, an unmoved storage payload binding at its scope end.

## Scope

- A pre-primitive scope-exit reclaim form, admitted by flow verification and
  consumed (or lowered) by the primitive transform. The scope-end form is
  `MirStorageDead` (MEMORY-SAFETY-002, decision SE1), which MIR lowering already
  emits at every nested scope end, `break` and `continue`; this slice attaches
  the reclaim to it and adds no second scope-exit instruction. Pattern-arm
  scopes are not marked yet and get the same instruction here.
- Borrow and async handling of the new form (suspension, cancellation plans).
- Lift SEM151 for nested `let`s and for match, catch and `is` pattern bindings.
- The failure edge of a `catch` subject: a storage owner (a parameter, a `let`
  or a pattern binding) moved after a failing operation inside the handled
  expression is still owned on the failure edge, so the handler join reaches
  the internal `MIR043 storage ownership differs across control-flow join`
  today, on main as well (found by the MATCH-LITERAL-JOIN-001 review):
  `t = (Fallible(Size(values)) + Count(take values)) catch { _ => 7, };` with
  `take values: List[u32]`. The failure edge reclaims the owner, or the binder
  reports a located diagnostic for every storage owner, never only for pattern
  bindings.
- Storage owners nested in aggregate fields: a struct, tuple or union value
  that holds a `List`, `Box` or owned array is reclaimed field by field at every
  scope end where it is dropped (a `take` parameter, a local or a temporary),
  through the same reclaim insertion in the primitive transform. Today such a
  value leaks at runtime, on main as well (found by the MATCH-LITERAL-JOIN-001
  review): with `struct Box2 { V: List[u32]; }`,
  `func Keep(take b: Box2): i32 { return 42; }` called as
  `Keep(Box2 { V: list })` exits 103 (`storage_leaked`), while a plain `List`
  dropped the same way is reclaimed.
- Migrate any first-party workarounds (SB7).

## Acceptance

- The `tests/corpus/fail/payload-storage/` cases become `run` cases, and a nested
  storage `let` runs, with native execution showing no leak (a counting allocator
  or equivalent).
- The `Box2` repro exits 42 with no leak, and so do the same drop through a
  local, a temporary, a tuple field and a union payload.
- The `catch` subject repro above runs (both the success and the failure path),
  or is one located diagnostic, for a parameter, a `let` and a pattern binding.
