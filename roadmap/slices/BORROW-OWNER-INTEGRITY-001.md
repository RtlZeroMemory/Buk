# BORROW-OWNER-INTEGRITY-001

Bounded owner-authorized repair of RR-39 and the residual RR-33/RR-36
ownership/access classifiers. Base: `844ff93f507c192d6fff60a7740bec57b486254d`.

## Admission invariant and initial reproduction

A named non-Copy owner stored into an owning carrier must transfer and retire
its source in evaluation order. A borrowed alias never gains reclaim authority;
Copy payload reads and supported aggregate reconstruction remain legal.
Cleanup and backing reclaim are separate obligations (language/ownership.md,
language/borrowing.md and language/arrays.md).

Valid SemanticGeneric seed:

```buk
module Main;
struct Holder { V: OwnedArray[i32]; }
func Set(change h: Holder, take incoming: OwnedArray[i32]) {
    h.V = take incoming;
}
export func Main(): i32 { return 42; }
```

One mutation replaces the `MirStoreField` RHS
`MirTransfer(true, None, MirLoadLocal incoming)` with its raw load. The exact
built base admits the seed **and** mutation. The source remains available
while the field acquires the same storage. Expected: seed admitted, mutation
rejected for missing owner transfer; illegal retirement rejected independently.
Verified base evidence: `.buk/reviews/borrow-owner-integrity-001/rr39-base-verified.log`
(both seed admission and the raw mutation are explicitly checked). The original
`rr39-base.log` failed to compile its probe and is not evidence of the defect.

## Owning mechanism and finite sites

Binding/StorageBinding produces ordinary transfers; MirCleanupVerification
authenticates placement and aggregate retirement, MirFlowVerification checks
availability and source retirement, and borrow admission independently checks
referent authority/backing. MirFacts supplies immutable type/Copy facts. Repair
these existing consumers, preserving their admitted-phase and receipt boundary.

| Site | Intended change |
| --- | --- |
| MirCleanupVerification raw owner constituents | Reuse its existing classification for field/aggregate owning stores and related handoffs; extract policy out of the oversized coordinator |
| MirLowering.sequenceValue constructor operands | Transfer freshly materialized result carriers through transferOwnedLocal after sequencing Product/Sum/FixedArray children |
| MirLowering.HirTryResult / failure conversion | Bind the active payload through existing pattern extraction/retirement; encode From argument retirement in MirPass before primitive rewriting |
| BorrowRecovery.recoverAggregate array projection | Use BorrowPlaces.elementProjection with the current function's affine eligibility |
| BorrowPlaces.placeWith unary pass-through | Read the existing total MirOperation classifier; keep FromList an ownership/backing conversion |
| BorrowAccesses / BorrowTokenReach exclusive consumers | Confirm they already share MirOperation, preserve their separate access/token consumers |
| BorrowIssue / BorrowForwarding carrier guard | Remove the identical policy copy at the shared place owner |
| HIR / MIR lent argument authority | Share the phase-neutral table in ArgumentAuthority with each phase's Copy/write-token facts |

CS-15/17/18/19/26/28 are reconciliation leads, not authorization for an
unbounded structural sweep. The evidence report records current-main completion
or a concrete remaining owner per row. No partial-move, nested-storage, Send,
failure-relation or public opaque-algebra feature is added.

## Evidence and completion

Use narrow malformed-MIR pairs and real native payload/cleanup/free controls.
Three independent reviewers cover semantics, architecture and observed outcomes,
each including specification alignment, maintainability and test adequacy.
Freeze tracked files during execution. One final combined corpus/borrow-smoke/
architecture/changed-owner batch, store, whole historical snapshot and exact
comparisons. Whole qualification remains uncleared for the historical 32
expectation disagreements; preserve assigned diagnostics/qualification owners
and CALLABLE-THUNK-LINK-001. No full suite/triples, main push or merge.

Implemented in this PR. The [assessment](../assessments/borrow-owner-integrity-001/README.md)
records exact execution, three independent reviews and finite CS reconciliation.
Remaining structural work belongs to [BORROW-STRUCTURE-FOLLOWUP-001](BORROW-STRUCTURE-FOLLOWUP-001.md);
this assignment does not claim those rows or whole-core qualification complete.
