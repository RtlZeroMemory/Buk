# BORROW-FOUNDATION-GATES-001: the architecture gates and the per-mechanism file splits (serial S2 rules, S7 splits)

| Field | Value |
| --- | --- |
| Lane | C (the gate tests are evidence-gate code: C by policy); the pure-move splits are C (MIR owners) |
| Minimum review tier | C |
| Depends on | A-1/A-2 rules: Stage 0 landed; the splits: S6 landed |
| Decisions | FOUNDATION-2, FOUNDATION-3; CO-R4 (one split, now per mechanism) |
| Status | A-1 in S2 (as a test that fails today, allowlisted to today's counts); A-2 spread S2-S7, closed in S7; A-3 and A-5 in S7; A-4 at every §4 checkpoint |

## Goal

Make the structural causes measurable and gated: a second producer of a catalogued judgment, an operator-name
arm outside the catalog, an open fail-open arm in a core producer, or an oversized inference function fails
`check`, and the allowlists only shrink, by a floor at each checkpoint. Audit evidence: [w2 §B3](../assessments/borrow-audit-2026-10/findings/w2-architecture.md)
(533 allowlisted catch-all entries, 314 open by the authors' labels, identical before and after 30 merges; the two
`absent` arms behind #16/#20/#21 passed the gate; the gate is syntactic), [w7 §5](../assessments/borrow-audit-2026-10/findings/w7-catalog.md),
[w6 D3](../assessments/borrow-audit-2026-10/findings/w6-process.md) (no gate ever tested "two producers for one question").

## Task cards

### A-1: the one-owner-per-judgment gate (FOUNDATION-2)
| Field | Value |
| --- | --- |
| Member / owner role | GATES / writer |
| Depends on | none (S2; the exception list starts full) |
| Size | M |
| Review tier / surface | C / evidence gates |
| Files and functions | new `tests/Buk.Tests/BorrowOwnershipGateTests.fs` (`Category=ArchitectureGate`, run by `check`), an affinity rule, `tests/Buk.Tests/FactProducerGateAllowlist.fs` (a new ownership section) |

**Invariant.** For every judgment of the contract §1.2 the gate names one owner function; the readers it names
call that owner; a deleted duplicate never reappears; a known duplicate shape outside the owner fails.

**Design.** The test holds a table: judgment, owner (`file:function`), required readers (modules that must call the
owner: for viewed storage `MirRelationInference`, `BorrowIssue`, `BorrowForwarding`, `BorrowAccesses`,
`MirResultOrigins`), denied names (functions deleted by the sprint: `valueViews`, `elementWriteSources`, the
private `elementRootOf` walk, `TransparentBorrow`, `storageView`, `derivedMode`, `elementStorageCore`,
`undescribedIndependent`, `canCarryBorrow`, the second `describesResult`s, the binder `TakeRetention` producer, the
three `ownerStep` triplets), and denied shapes (an operator-constructor arm outside the catalog, K-4's scan; a
`Map.ofList` keyed by a local whose value is a single root inside `MirRelationInference`, the #20 shape; a second
`match` over `MirTypeKind` answering a §6 property outside the type-property catalog). It is a source scan plus
compile-time facts, honest about its limits (it detects reintroductions by name and by the shapes the audit saw,
not every possible second model; MIR090 and the generator are the semantic backstop). The exception list starts
with today's duplicates (W3's table) and must be empty by the S7 checkpoint (A-4's floor).

**Acceptance.** The gate fails on a seeded reintroduction of `valueViews` (G-5a method) and passes on the checkpoint
heads as each owner lands; the exception list is empty on the QUALIFY tree. **Evidence.** `check`. **Stop.** A
required reader that cannot call the owner for fsproj order (QUESTION: the owner's slot moves, never the reader's
model). **Done when.** G10 holds.

### A-2: open fail-open arms in the core producers to zero; the size gate extended
Owner: writer (with each owner member for its file). The 64 open arms in `Borrow*`, `MirBorrow` and
`MirRelationInference` ([w2 B3.1](../assessments/borrow-audit-2026-10/findings/w2-architecture.md); the rows of
`w2-fail-open.csv` in the audit folder) each become an exhaustive match, an explicit fail-closed arm with a
located diagnostic, or a `typeGuarded`/`narrowed` closed arm with its proof in the reason; `undescribedIndependent`
is P-2's; the two Stage-0 ratchets are closed. The 150/60-line gate extends to `MirRelationInference`,
`MirFlowVerification`, `MirFacts`, `MirSummaryScheduler`, `MirContracts` and `MirCallContracts` (today 126 oversized
paths allowlisted), with A-4's floor. Serial assignment (one file group per landing, in order): `BorrowIssue`
arms with V-2, `MirRelationInference` arms with V-3, `BorrowForwarding`/`BorrowAccesses` arms with P-3,
`MirSummaryScheduler` arms with P-1, the remaining `Borrow*`/`MirBorrow` arms as A-2's own closing landing at
S7; the A-4 floor records the open count at each checkpoint so no step ends above it. **Acceptance.**
Allowlist open count for the core producers = 0 on the S7
head; every closure is a pure behavior-preserving change (zero moved verdicts, E-A per file) or a documented
fail-closed tightening with a pin. **Size** L (spread over S2-S7 as assigned above, closed in S7). **Review** C per file owner.

### A-3: `inferFrom` decomposed
Owner: writer (after V-3 and P-1/P-6 land, to avoid double moves). `MirRelationInference.inferFrom` (2,398 lines on
main; four oversized-ratchet rows) is split into functions of at most 150 lines by mechanism (exit facts, retention
flows, failure facts, template completion, the caller-default reading, the per-local origin join) as pure moves:
verified by `git diff --color-moved`, per-function concatenation checks, the full matrix snapshot identity and zero
verdict moves; no logic change in the same commit. **Size** L. **Review** C (pure-move review check).

### A-4: the ratchet must shrink
Owner: the writer, at every §4 checkpoint. The allowlist tests gain per-checkpoint floors (a number per list: catch-all open arms, oversized paths, operator-name arms, ownership exceptions, golden re-captures and moved verdicts — the churn metric of G16) that the writer lowers at each checkpoint to the landed count; a checkpoint that ends above its floor fails `check`. The audit's observation: 314 open arms
survived 30 merges because nothing forced the ratchet down. **Size** S. **Review** A/C.

### A-5: the per-mechanism splits (CO-R4, done per owner, not once at the end)
Owner: writer, after S6 has landed. Pure-move splits of `BorrowRecovery.fs` (origins, store graphs, stable owners,
element backing: the P-5 owner module), `BorrowIssue.fs` (what remains after V-2), `BorrowForwarding.fs`,
`MirFlowVerification.fs` (borrow-side checks apart from ownership flow), `MirFacts.fs` (type properties moved to
K-2's module); each split one commit, one file per owned mechanism with the maintainer header, fsproj order and
architecture-ledger entry; verified as A-3. **Size** L. **Review** C.

## Done when

G10 and G14 hold on the QUALIFY tree: the ownership gate's exception list is empty, the core producers have zero
open arms, every borrow-relevant function is under the ceiling, and the floors are at their final values.
