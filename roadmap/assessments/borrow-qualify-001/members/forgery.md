# BORROW-QUALIFY-001 member FORGERY: completion matrix (T5.2, T5.3)

Branch `slice/borrow-qualify-forgery-001`, base origin/main `6383be76b`. Writer FORGERY-W1.
Design note: [forgery-design.md](forgery-design.md). States: `open`, `done` (evidence named),
`pending later sprint` (added as data at MERGE-BASE).

## T5.2 Forgery breadth

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| F1 | Scope: every family in `status/compiler-primitives.json` (11 families, 112 identities) is treated as borrow-relevant; none excluded | open | |
| F2 | Governance: a forgery dimension (`hir-`, `mir-`, `projection-forgery-denial`) is evidenced only per identity (theory rows enumerated from the inventory catalogs); family-wide claims are refused for those dimensions | open | |
| F3 | HIR forgery, per identity, all 112 rows, through `Hir.verify`/`verifyLibrary` | open | |
| F4 | MIR forgery, per identity, all 112 rows, through `Pipeline.tryAdmit*Unchecked` with a genuine `id` twin admitted in the same row | open | |
| F5 | Descriptor (`.bki`) forgery, per identity, all 112 rows; each row names its invariant and its genuine twin emits and loads | open | |
| F6 | Vacuous evidence found: `MIR-BUILTIN-OWNER-FORGERY` asserts `isError` on `tryAdmitUnchecked`, which always returns MIR064; replaced by an admitting-twin MIR probe | open | |
| F7 | Borrow-fact `.bki` mutation matrix on a genuine library: each mutation names its structural or authentication invariant and is refused; the genuine twin runs 42 natively (source and source-free) and still rejects its violating consumer | open | |
| F8 | FN7 producer-trust boundary recorded: a well-formed change of a producer-trusted conclusion under the trusted signer is not consumer-detectable | open | |
| F9 | Cannot-forge rows: each sent as QUESTION with its argument; count published | open | |
| F10 | Published counts: families without evidence (must be 0), cannot-forge rows | open | |
| F11 | Pending later sprint: `PriorBackedBy` (RELATIONS) relation atom row | pending later sprint | |
| F12 | Pending later sprint: `Reclaimed of TypeId` (OWNERSHIP) relation atom row | pending later sprint | |
| F13 | Pending later sprint: CRS1 Change-source `backed_by` (RESIDUALS): forged Change-source backed_by refused by the importer | pending later sprint | |
| F14 | Pending later sprint: FN3 stage-2 joins A, B, B0 (JOINS, BP-R114) descriptor rows | pending later sprint | |
| F15 | Pending later sprint: T2.12b refinement/export backing rule (EXITS) descriptor row | pending later sprint | |

## T5.3 `Disjoint` evidence (FN7)

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| D1 | Positive: source-deleted SplitBoth library, `disjoint(result.Left, result.Right)`, consumer accepted source-free and runs 42 (native, and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`) | open | |
| D2 | Negative: overlapping-result producer refused by `BorrowExports.disjointAuthenticated` (MIR061) when the library is built | open | |
| D3 | `language/borrowing.md` trust-boundary text cites D1 and D2 | open | |

## Evidence plan rows

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| E1 | Focused selection (new class + governance + touched classes), Production and `BUK_VERIFY=shadow-assert`, TRX counted | open | |
| E2 | `Slice=architecture` | open | |
| E3 | `pwsh ./tools/buk.ps1 check` | open | |
| E4 | test-affinity rule for the new test file | open | |
