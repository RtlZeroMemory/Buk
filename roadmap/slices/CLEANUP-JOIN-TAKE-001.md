# CLEANUP-JOIN-TAKE-001: two `use` owners taken in different orders on two branches

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership and cleanup semantics; the harness computes the floor from the changed paths) |
| Depends on | PERF-REDUNDANT-001 landed |
| Unblocks | nothing; internal compiler error on a valid program |
| Decisions | none new; the language owner below decides validity |
| Profile | stdlib-core |
| Status | implemented (fixed in MirLowering) on the TOTAL-MIR member branch of [BORROW-CORE-001](BORROW-CORE-001.md); lands with that sprint ([member matrix](../assessments/borrow-core-001/members/total-mir.md)) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

A function that registers two `use` owners and transfers both by `take` on each
branch of an `if`, in a different order per branch, must compile. Today the
compiler stops with an internal error in MIR cleanup verification.

## Reproduction

```buk
module Main;

@must_drop struct Token { Value: i32; @cleanup func Close(take self) { return; } }

func Consume(take first: Token, take second: Token)
{
    use x = take first;
    use y = take second;
}

func Flag(): bool { return true; }

export func Main(): i32
{
    use a = Token { Value: 40 };
    use b = Token { Value: 2 };
    if Flag() { Consume(take a, take b); } else { Consume(take b, take a); }
    return 42;
}
```

`bukc build` of this program (one executable package, no dependencies) exits 5
with the same text on the base compiler (`8c1767cb`, whose compiler sources
equal `5ee3fece`) and on the PERF-REDUNDANT-001 integration head:

```text
internal compiler error: MIR049 cleanup run exceeds active stack in bb3: requested [CleanupId 4; CleanupId 3], active []
```

The first step of the slice is to establish the trigger: whether the same
transfer order on both branches, or a single branch, already fails (MIRA found
the shape while writing a review regression; see its member matrix notes).

## Language owner

[Ownership](../../language/ownership.md) decides validity: `use` arms after
acquisition; a `take` disarms the registration on that CFG path; argument
evaluation happens first; before call entry every controlled exit leaves
ownership with the caller, after entry the callee owns the value on every exit;
`use` and `defer` share one compile-time registration stack that runs in reverse
order on controlled exits. Both branches disarm both registrations, so the
program is valid and no cleanup of `a` or `b` runs in `Main`; each token's
`Close` runs once, inside `Consume`, in reverse registration order (`y` before
`x`).

## Owner and scope

Cleanup lowering: the per-path cleanup stack MIR lowering emits for the call's
pre-entry exits and at the `if` join (`MirLowering` cleanup runs, the join rule
the [borrow audit](../assessments/borrow-audit-2026-09.md) lists for
`MirTransforms` and `MirCleanupVerification`). Trace which producer emits the
run `[4; 3]` against an empty active stack in `bb3`, and repair the owner; never
weaken MIR049.

## Acceptance

- The reproduction compiles and runs with exit 42; a corpus case under
  `tests/corpus/run/` pins it, with output that shows each `Close` runs once,
  in `Consume`, `y` before `x`, on both branches (both flag values).
- If the owner analysis finds the program invalid under the language owner
  above, the program instead gets that owner's specified diagnostic, pinned as a
  `tests/corpus/fail/` case, and the language document is cited in the slice
  record; an internal error is never an acceptable outcome.
- Variants: the same shape with a typed failure (`fails E`) on `Consume`, and
  with three owners, behave by the same rule.
- MIR049 and MirCleanupVerification are unchanged in strength.
