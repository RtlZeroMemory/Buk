# VIEW-TOKEN-EDGE-001: view and write-token edge shapes that fail internally

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR lowering, borrow solver, member binding) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | ordinary code over view structs and write tokens without workarounds |
| Decisions | DG1, P1, OD2b |
| Profile | stdlib-core |
| Status | queued |

## Goal

Each shape below builds and runs, or gets a located user diagnostic; none
reaches an internal compiler error.

## Why now

Found by the MEMORY-SAFETY-001 integration review and repairs; each reproduces on
`origin/main` before that slice and is outside its eleven items.

| Shape | Today |
| --- | --- |
| `let s = span; span[0] = 1;` with `span` a `MutableSpan` local | internal MIR032 (should be a use-after-move diagnostic on the second `span`) |
| `let s = match flag { true => holder.Span, false => holder.Span, };` with a Look `holder` | internal MIR032 |
| a `MutView` field of a `View[Holder]` selected in a `match` | internal MIR018 |
| `state.Bytes.AsMutableSpan()` on a field of a `change` parameter; `holder.Span.Count()` through a `MutView[Holder]` receiver | SEM105 (a member call on a field receiver is not resolved); `Std.IO.Buffered` works around the first with helpers taking the array by `change` |
| an array of view structs that borrows a local, passed to an empty callee | SEM202 located at the function declaration |
| SEM351 for a conditional reassignment, a loop, a match join, a closure and a `change` out-parameter | the message does not name the escaping local |

The same review found a verification gap on the new write routes: HIR admits a
write through any local token, so the OD2b shared downgrade is enforced only by
the binder (`compiler/borrow-solver.md`, verification firewall). Record the
downgrade on HIR locals and reject a forged HIR write through a downgraded token.

## Acceptance

- One corpus case per row with its exact outcome; no `internal compiler error`
  or `infrastructure:` text.
- `Std.IO.Buffered` calls `AsMutableSpan()` on its field directly once the
  member call resolves (SB7).
- A hostile HIR body that writes through a token read out of a Look container is
  rejected by HIR verification.

## Forwarded from MEMORY-SAFETY-001 (MS3)

Umbrella: [MEMORY-SAFETY-003](MEMORY-SAFETY-003.md) (member 2). Reproductions are
in the MEMORY-SAFETY-001 round-2 reports:
- MIR032 on a conditionally moved `SplitAtMut` half, and the binder's missing
  use-after-move check for MoveOnly write tokens (loans r2 F3): a located
  use-after-move diagnostic;
- HIR053 on forwarding an exclusive result through a Change pass, or from two
  exclusive-capable sources including stated relations (boundaries r2 F1);
- MIR061 on passing a live view beside a Change of its place (boundaries r2 F2);
- MIR032 on a use after a moved or pattern-retired owned local (ownership r2 N4).

## Added by BORROW-AUDIT-001

H-19 of the [audit](../assessments/borrow-audit-2026-09.md): `func Dup(s: MutableSpan[u8]): MutableSpan[u8] { return (s); }`
stops with MIR032; without the parentheses it is SEM207. `PlaceBinding` 27-40
does not look through a grouped expression. Expected: SEM207.

The H-19 item runs as [BORROW-STORY-001](BORROW-STORY-001.md) slice B1; the rest stays in MEMORY-SAFETY-003.
