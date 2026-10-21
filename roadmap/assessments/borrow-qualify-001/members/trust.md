# BORROW-QUALIFY-001 member TRUST: completion matrix

Member writer TRUST-W1, worktree `borrow-qualify-trust-001`, base origin/main `6383be76b`
(BP-R116). Tasks: T5.4 (trusted-base inventory) and the optional T5.6 record skeleton.
States: `open`, `done` (evidence named), `pending later sprint` (added as data at MERGE-BASE).

| Row | Item | State | Evidence / disposition |
| --- | --- | --- | --- |
| T5.4-1 | Inventory document under `compiler/` | done | `compiler/trusted-base.md`; linked from `compiler/architecture.md` |
| T5.4-2 | Admission owners: HIR, MIR, projection | done | inventory §1 (HirVerification, MirAdmission incl. borrow solver, ProjectionBundle/ImportAdmission) |
| T5.4-3 | Production post-SemanticGeneric transforms (VC1) | done | inventory §2 (instantiate, specialize, primitive, ready chain, P6, planning, LLVM) |
| T5.4-4 | Authority roots: FfiBindgen DPAPI/HMAC, ephemeral RSA host key, library-cache `reseal` | done | inventory §4 (FfiBindgen protect/verify, createEphemeral, reseal, LibraryCacheKey, host channel) |
| T5.4-5 | Platform | done | inventory §6 (SDK 10.0.303, runtime 10.0.13, FSharp.Core 10.1.301, LLVM 20.1.2, linker, OS) |
| T5.4-6 | Production / Paranoid / Shadow contract | done | inventory §7 (VerificationPolicy, HirContractCheck, skippedCheck, VerificationShadow, CORPUS1) |
| T5.4-7 | `MirCallContracts` re-solve disposition (FN6, VERIFY-CONSOLIDATE-001 item 4, MIR half) | done | ACCEPT (BP-R118): inventory §1 subsection; FN6 row appended; VERIFY-CONSOLIDATE-001 item 4 status |
| T5.4-8 | Production-only trusts justified, or named follow-up stubs | done | inventory §8: all justified; the empty-slot class is the every-mode note of §2, owned by VERIFIER-CONFORMANCE-EMPTY-SLOT-001 (pending in §10); no new stub |
| T5.4-9 | Inventory reviewed against `Get-ReviewTier` C paths; note per owner missing | done | inventory §9; script `evidence/trusted-base-tier-check.ps1` over `evidence/trusted-base-paths.txt`: 97 paths, 82 C, 15 B, each B with a note (r1 F4 added the solver, verifiers, parser and binder elaboration owners) |
| T5.4-10 | Later-sprint trusted facts (PriorBackedBy, Reclaimed, CRS1, joins A/B/B0, T2.12b, relation meter; FR1 `failure:<atom>`, BKI253, BKI255 and the MIR063 role seal, rev-final-s3 F3) | done (data; counts at the pre-check) | inventory §10, filled on the integrated tree by BORROW-FINAL-INTEGRATION-001; the FR1, BKI253, BKI255 and MIR063 rows by CLOSEOUT-TRUST (forgery F16-F19, parity L7-L10) |
| T5.4-11 | Architecture/ledger links (`compiler/architecture.md` pointer) and `check` | done | `check` passed on 1fe370e03 (truth, links, format, build reuse, architecture gates, locks, diff-check) |
| T5.6-1 | Record skeleton: exit-gate table (plan §2, all `open`) | done | `README.md` gate table, gates 1-9 `open` |
| T5.6-2 | Named limits: T1.4 oracle heap-only (n9), MustDrop-walk exhaustion bound, async-carrier probe coverage | done | `README.md` named limits (n9 heap-only oracle, BP-R83 P3-5, BP-R101 async-carrier probes, parity scope) |
| T5.6-3 | Plan §4 Std facilities by name (readiness table, `open`) | done | `README.md` Std-rewrite readiness rows and deferred facilities, all `open` |
| R1 | Review trust-r1 F1-F7 | done | F1 semantic-fidelity section and narrowed HIR row; F2 §10 TOTAL-VERIFY rows; F3 every-mode empty-slot note; F4 paths regenerated; F5 audit wording and consumers; F6 host wording; F7 RUNTIME-ORACLE-STACK-001 pending (README and §10) |
