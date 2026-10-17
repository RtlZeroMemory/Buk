# PLACES design note (BORROW-PRECISION-001)

Owning functions (anchored at `ffe430cce`):
- `BorrowIssue.collectLoans`: already issues a field store's loans with the carrier
  `owner.Root + path` (`StoredInto`), and records the store in `CarrierOrigins.StoreAt`.
- `BorrowForwarding.rejectEscapingStores`, `| None ->` arm: sends every local-holder
  field store to `rejectUnretainedStore`, whose `storesDirectBorrow`/`storesCarriedLoan`
  reject it as SEM351. F1 narrows this arm to holders that escape.
- `BorrowForwarding.forwardStores`: forwards carried loans into a field store only for
  held tokens or whole stores; F1 extends the field-store forwarding (a view loaded from
  `h.Span` and stored into `o.In.Span` must carry `h.Span`'s loans).
- `MirStoreRecovery.reachingCore`: field stores are already reaching definitions with a
  selection path; an overwrite of the field cuts the walk.
- S1: `BorrowTokenReach` / `TokenReach.solve` and `HirTokenReach`, per definition using
  `MirStoreRecovery.reaching`.
- S2: the template's own contract (P3 on the symbolic body), `BorrowRecovery.recoverCoarseTransfer`.
- S3: `MirRelationInference.placeLoan` (indexed element place of a call argument).

Data flow (F1): issue at the field store (carrier = field place) -> forwarding of carried
loans through field loads/stores -> the solve keeps the loan live while the carrier place
is live -> a later conflicting write is SEM202 at the write. Escapes of the holder go
through the existing returned-boundary, Change-parameter and capture checks.

Contracts needed: none from other members. Shared owners touched: `BorrowForwarding`
(local-holder arm, field forwarding), `BorrowIssue` only if issuance needs a fix,
`BorrowTokenReach` (S1), `MirRelationInference.placeLoan` (S3). Edits stay inside these
functions; QUESTION before any other member's named owner.

Risks:
- PR69 run `6cf9642e` accepted three unsound programs when the rule was dropped alone:
  the forwarding gap (F1) is the expected cause; each negative is pinned first.
- Change calls on the holder (`Shift(change holder)`) may rearrange fields: the existing
  `originReaches` keeps every origin of the root (WC-15).
- S2 needs the symbolic template contract; the withdrawn FR1 split at P3c is not retried.

KILL plan: two failed approaches to one invariant stop that item (plan §8); the item is
reported BLOCKED with data, the others continue. S2 is the most likely kill.

Evidence plan: the matrix rows E1-E6; every move against `ffe430cce` executed natively
and under the oracle, source-free in both modes.
