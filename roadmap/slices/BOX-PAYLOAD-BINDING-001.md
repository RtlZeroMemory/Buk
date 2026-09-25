# BOX-PAYLOAD-BINDING-001: an unmoved storage-owning pattern binding is a user diagnostic

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (ownership, pattern semantics) |
| Depends on | none |
| Unblocks | matches over unions and results that carry lists, boxes and owned arrays |
| Decisions | MJ6, DG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A match arm, `catch` arm or `is` condition that binds a storage owner (a `Box`,
`List` or owned array payload) and leaves it unmoved where its scope joins another
path is a located user diagnostic, not an internal `MIR043 storage ownership
differs across control-flow join`.

## Why now

Found by the GENERIC-CATCH-ARGUMENT-001 writer on `b3726b6`:
`match held { .Full(values) => 42, .Empty => 1, }` with `Full(List[u32])` stopped
with the internal MIR043 error (exit 2), as did `match (attempt List.Create(8)) {
.Ok(values) => … }`; `.Ok(_)` built.

## Scope and decision

Storage is not reclaimed at a nested scope's exit before MIR edge cleanup: MIR
admits `StorageReclaim` only from the Primitive phase, and MIR043 requires storage
availability to agree at every join before it. The binder already rejects a
storage `let` in a nested scope (SEM151); the pattern-binding sites lacked the
same check. Decision MJ6 extends SEM151 to pattern bindings at their scope end
(match and catch arms, `is` scopes, nested payloads), located at the binding. A
`_` payload and a binding moved out (`take`, returned) are admitted. Reclaiming
such bindings at scope exit is [EDGE-RECLAIM-001](EDGE-RECLAIM-001.md), which
relaxes this restriction.

## Acceptance

- `tests/corpus/fail/payload-storage/`: an unused arm binding, a binding only
  observed by Look, a nested payload, a catch arm over a failure that carries a
  list, an `is` binding: one SEM151 each at the binding.
- `tests/corpus/run/payload-storage/wildcard-and-moved-bindings.buk`: `_`, a
  binding moved by `take` and a nested binding moved out build and run.

## Landed

Landed inside the [MATCH-LITERAL-JOIN-001](MATCH-LITERAL-JOIN-001.md) bundle by
the owner's directive (MJ5). One pattern-exit validator in the binder
(`validatePatternExit`: the MustDrop SEM170 check and the storage SEM151 check
together) runs wherever a pattern scope joins another path: match and catch arm
exits, `is` scope ends, the edges of `and`, `or` and `not` conditions, and
`break`/`continue`. Return, failure and Panic edges keep the MustDrop check only,
because storage is reclaimed there. `LocalBinding` keeps its source origin so the
diagnostic points at the binding. Corpus adds the `and`, `or`, `break` and
`continue` cells and a run case for moved and returning exits. A MustDrop
payload keeps its own SEM170 rule; a `use`-bound payload is not a pattern case
(arms are expressions).
