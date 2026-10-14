# VIEW-TOKEN-EDGE-001: view and write-token edge shapes that fail internally

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR lowering, borrow solver, member binding) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | ordinary code over view structs and write tokens without workarounds |
| Decisions | DG1, P1, OD2b |
| Profile | stdlib-core |
| Status | landed (code on origin/main via PR66; it has no authentic S3 receipt of its own, which BORROW-BASELINE-001 T1.9 records against the later receipts whose trees contained it) |

Current reconciliation: [7 October 2026 member manifest](../assessments/memory-safety-003/manifest.md). Historical tables below retain their dated results; the manifest records the executed candidate outcomes and exact scope.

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

## After the borrow story (BORROW-CLOSEOUT-001)

Re-checked on `3ebacc43` and again on `f6db3b2d` (after story 2); probes in `roadmap/assessments/borrow-backlog-2026-09-probes/`, items in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

| Shape | Now | Verdict |
| --- | --- | --- |
| `let s = span; span…` (MutableSpan local) | MIR032 use of retired local (vt01) | open (IE-05: the binder misses SEM117 for `let` moves of MoveOnly values; a `@move_only` struct does the same) |
| `match` selecting `holder.Span` of a Look holder | a `Span` field runs (vt02); a `MutableSpan` field is MIR032 (vt02b) | partly fixed; the token form is still MIR032 after BORROW-OWNERS-003 (D-4 fixed the `let` alias, not this shape): IE-06, fix round G4 |
| a `MutView` field of a `View[Holder]` selected in a `match` | MIR032 (was MIR018) (vt03) | open (IE-06, fix round G4) |
| member call on a field receiver (`state.Bytes.AsMutableSpan()`) | SEM105 (vt04) | open (FR-13) |
| an array of view structs passed to an empty callee | runs, exit 42 (vt05) | fixed (story 1) |
| SEM351 naming the escaping local | the message names only the function (vt06) | open (DQ-05, DIAG-003) |
| hostile HIR write through a downgraded token | - | fixed by BORROW-OWNERS-003 (S3: HIR capsule adapter of TokenReach, HIR086) |
| MS3: conditionally moved `SplitAtMut` half | SEM117 (vt08) | fixed |
| MS3: forwarding an exclusive result through a Change pass | MIR062 relation contract not produced (was HIR053) (vt09) | open (IE-17; fixed on the unlanded R3 branch; fix round G2) |
| MS3: a live view beside a Change of its place | SEM125 at the call since BORROW-OWNERS-002 (vt10) | fixed (M3, S2) |
| MS3: use after a moved or pattern-retired owned local | pattern-retired: SEM117 (vt11); `let` move: MIR032 (i03a) | partly fixed (IE-05) |
| H-19 `return (s)` | SEM207 | fixed (B1) |
