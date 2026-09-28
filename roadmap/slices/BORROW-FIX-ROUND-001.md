# BORROW-FIX-ROUND-001: the one fix round after the borrow re-review

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow checker, ownership, codegen) |
| Depends on | [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md) (its findings are added here); [BORROW-STORY-001](BORROW-STORY-001.md) story 2 (complete at `66aab7b5`) |
| Unblocks | the return of the strict harness (BA5, BA7); [BORROW-MATRIX-001](BORROW-MATRIX-001.md)'s S3 sample as a gate |
| Decisions | BA2, BA3, BA4, BA5, BA7, BA9, OD2b |
| Profile | stdlib-core |
| Status | queued (after the re-review) |

## Goal

Fix every wrong-code and internal-error item the borrow program left open,
and the P1 and P2 findings of the re-review, in one round of parallel BA5
slices, one per group below, so that the strict harness can return with a
clean borrow matrix.

## Why now

BA5 and BA7 end with "one fix round follows under this process; the strict
harness then returns". Story 2 landed with two fix slices deferred (R3 and
R2b, stopped under the usage cap on 28 September) and a set of known wrong
code that no landed slice owns. The items are listed with repros, probes and
sources in the [borrow backlog](../assessments/borrow-backlog-2026-09.md)
(section "FIX ROUND"); this spec groups them by owner module so that the
groups can run in parallel without file collisions.

## Scope

Each group is one slice (or one writer's sequence of slices) owning the
listed modules. Wrong code first; each item's probe in
`roadmap/assessments/borrow-backlog-2026-09-probes/` becomes a corpus case
with the correct verdict.

| Group | Owner modules | Items (backlog IDs) |
| --- | --- | --- |
| G1 structured children and closure captures | `BorrowAccesses` (structured reservations, call accesses), `BorrowIssue` (capture loans), `MirLowering` Scope forms, `LlvmConcurrency` | Resume R2b (`slice/scope-spawn-capture-002` at `da4dce9b`): capture access at the call (WC-10; also S5's Scope-body Change capture with an outer span used after the scope, probes fx04 and fx05), the child's reservation of the captured variable and not only the span's carried loan, `MirScopeSpawn` capture access (WC-14), the structured shared reservation until the join (WC-11), duplicate SEM202. Also: WC-08 (P1: a Scope child capturing a body-local reads a dead frame; the rule is that a child's captures outlive the join, so a body-local capture is SEM351 unless the body joins before its scope end), WC-17, WC-18, IE-31, IE-39, IE-40 (MIR062 on a `Scope[Span[u8]]` body that fails), FR-28, DQ-04, DQ-20, CS-24 |
| G2 relation inference and view sources | `MirRelationInference`, `BorrowRecovery`, `BorrowForwarding`, P6 refinement | Resume R3 (`slice/relation-ice-001` at `156237fc`) and fix its blocking findings first: WC-15 (a Change pass or capture is an in-place write into the whole local; relation sources join per local; else restore the fail-closed guard) and the MIR061 regression on a closure storing an exclusive reborrow of one capture into another. Then IE-17, IE-18, IE-19, IE-20, FR-14; WC-07 and IE-23 (SEM356 for inherent members of generic conformances, MIR027 with `.Forwarded`); FR-25 (the view source through an element index, beside IE-19) |
| G3 ownership obligations | `OwnershipObligations`/`cleanupShape`, obligation checks at instantiation, the Box and Shared intrinsics | WC-19 (wrong code: `Box.Create(take h)` under a live loan of `h`; separate loans OF `h`, a conflict, from loans `h` CARRIES, a BA1 transfer, because a naive call access falsely rejects Std.Runtime `Shared.Create(take control)`; matrix case `tests/borrow-matrix/s5/box-create-take-live-span.buk`, marked known-failure until then); WC-09 (wrong code: generic `Box[T]`/`Shared[T]` with a MustDrop `T` lose the obligation; move the SEM166/SEM165 checks to the obligation owner at instantiation); [BOX-TAKE-PAYLOAD-001](BOX-TAKE-PAYLOAD-001.md) (FR-26: `Box[MustDrop]` cannot be disposed of); WC-12 (a field moved into an aggregate literal, double reclaim); IE-12, IE-13, IE-35, IE-36, IE-37; FR-27 |
| G4 let moves, aliases and pattern bindings | binder `BodyState`/`PlaceBinding`, `MirLowering.transferOwnedLocal`, `retireClosureCaptures`, `is` bindings, TokenReach field stores | WC-13 (an owned array moved into an `Option` payload drops a live view's loan), WC-16 (a downgraded token laundered through a field store); IE-05 (SEM117 after a `let` move), IE-06 (match-selected token fields), IE-09, IE-10, IE-14, IE-32, IE-33 |
| G5 MIR materialization and backend | `MirMaterialization`, MIR value verification, `LlvmValues` | IE-04 (MIR057 on a generic element store through `change x: [T; 4]`), IE-40 (MIR019 on `Box[List[u8]].Create`), IE-34, IE-38, IE-16 |
| G6 parser and binder surface | `Syntax.splitEffects`, closure-literal ceilings, member resolution | OOS-02 (the parser gap: `[access …]` after a result type does not parse), IE-11, FR-11, FR-12, FR-13 |
| G7 diagnostics | `MirSourceDiagnostics`, message texts | DQ-01 (duplicate SEM202), DQ-02, DQ-03, DQ-14 to DQ-19 |
| G8 structure, docs and tests | per item | CS-25 (the total operator-loan classifier, about 112 operators, that empties S5's 182-entry core ratchet allowlist; then the other-producer ratchet: 219 arms, 26 oversized functions), CS-15 (the `canCarryBorrow`/`needsCarrierGuard` copies), CS-26 to CS-28 and the other CS, DOC and TG items of the backlog; none blocks the gates, so this group takes what capacity allows |

Group collisions: G1 and G2 both touch `BorrowIssue` (capture loans vs view
sources); G3 and G4 both touch the binder's move tracking (aggregate literal
fields vs `let` moves). Such pairs land in sequence, or split the file
ownership in their briefs.

Re-review findings: each P1 or P2 finding of BORROW-RE-REVIEW-001 is added
to the group that owns its module (a new group if none does), with its
report reference. A finding that reverses a BA9 ruling changes the decision
log row in the same slice.

## Acceptance

- Every WC and IE item of the groups G1 to G6 gives its correct verdict, or
  a located diagnostic where the item says so; no `internal compiler error`
  or `infrastructure:` text.
- The backlog probes of the fixed items move into `tests/corpus/` with their
  verdicts; `pwsh ./tools/borrow-matrix.ps1 run` over the whole store and
  over `roadmap/assessments/borrow-backlog-2026-09-probes` adds no internal
  error or wrong code, and the probes of fixed items are ok.
- The corpus and the borrow smoke set pass after every landing; the full
  suite passes after the last one.
- Every P1 and P2 finding of the re-review is fixed or has a ruling.
