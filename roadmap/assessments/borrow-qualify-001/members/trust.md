# BORROW-QUALIFY-001 member TRUST: completion matrix

Member writer TRUST-W1, worktree `borrow-qualify-trust-001`, base origin/main `6383be76b`
(BP-R116). Tasks: T5.4 (trusted-base inventory) and the optional T5.6 record skeleton.
States: `open`, `done` (evidence named), `pending later sprint` (added as data at MERGE-BASE).

| Row | Item | State | Evidence / disposition |
| --- | --- | --- | --- |
| T5.4-1 | Inventory document under `compiler/` | open | |
| T5.4-2 | Admission owners: HIR, MIR, projection | open | |
| T5.4-3 | Production post-SemanticGeneric transforms (VC1) | open | |
| T5.4-4 | Authority roots: FfiBindgen DPAPI/HMAC, ephemeral RSA host key, library-cache `reseal` | open | |
| T5.4-5 | Platform | open | |
| T5.4-6 | Production / Paranoid / Shadow contract | open | |
| T5.4-7 | `MirCallContracts` re-solve disposition (FN6, VERIFY-CONSOLIDATE-001 item 4, MIR half) | open | QUESTION to coordinator |
| T5.4-8 | Production-only trusts justified, or named follow-up stubs | open | |
| T5.4-9 | Inventory reviewed against `Get-ReviewTier` C paths; note per owner missing | open | |
| T5.4-10 | Later-sprint trusted facts (PriorBackedBy, Reclaimed, CRS1, joins A/B/B0, T2.12b, relation meter) | pending later sprint | rows in the inventory's later-sprint table |
| T5.4-11 | Architecture/ledger links (`compiler/architecture.md` pointer) and `check` | open | |
| T5.6-1 | Record skeleton: exit-gate table (plan §2, all `open`) | open | |
| T5.6-2 | Named limits: T1.4 oracle heap-only (n9), MustDrop-walk exhaustion bound, async-carrier probe coverage | open | |
| T5.6-3 | Plan §4 Std facilities by name (readiness table, `open`) | open | |
