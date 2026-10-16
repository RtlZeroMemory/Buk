# BORROW-PRECISION-001 OWNERSHIP member: completion matrix

Member of [BORROW-PRECISION-001](../../../slices/BORROW-PRECISION-001.md) (Sprint 4). Branch
`slice/borrow-precision-ownership-001`, base `ffe430cce` (soundness bundle tip, BP-R94 fast track).
Design note: [ownership-design.md](ownership-design.md). Verdict moves are reported against
`ffe430cce` (BP-R38).

| # | Task item | Evidence | State |
| --- | --- | --- | --- |
| O0.1 | BB1, BB2, BB3 decision-log status set to ratified (BP-R94 item 1) with the rationale | `development/decision-log.md` (BB1 and BB3 also name the member that implemented them) | done |
| E1 | EMPTY-CASE: match guard refines its arm on the guard's true edge (binder and HIR twins) | run cell `c10-evidence-limit-match-guard` 42; twins `c10-empty-case-guard-other-place`, `-guard-change` SEM203 | done |
| E2 | EMPTY-CASE: a loop or block that does not store, move or change the root keeps the facts | run cells `...-intervening-loop`, `...-intervening-block`, `c10-empty-case-loop-break-keeps`, `-loop-look-callable` 42 | done |
| E3 | EMPTY-CASE: complement form (false edge of an irrefutable `is` of a two-case union proves the other case; binder, HIR and the MIR case-test edge, BP-R103) | run cell `...-complement` 42 (uses `.Some(_)`: an unused generic payload binding through `change self` is MIR022, census row `internal-error/generic-payload-projection-change-receiver-MIR022`, owner TOTAL-VERIFY, BP-R112) | done |
| E4 | EMPTY-CASE fail twins stay SEM203 | `c10-empty-case-{loop-store-end,loop-store-break,loop-store-continue,loop-change,block-store,guard-other-place,guard-change,complement-three-case,complement-refutable,complement-no-divergence}` | done |
| E5 | EMPTY-CASE binder/HIR agreement and MIR agreement | corpus run cells verify in HIR and MIR (no HIR044/MIR057); forged-HIR theory `ClosureContextTests` "empty case evidence through a loop and a complement is re-derived in HIR verification" (loop and complement forms; the evidence removed is HIR044) | done |
| E6 | EMPTY-CASE: SEM203 advice names the new forms; `lang.algebraic-core` blocker removed | `SemanticExplanations`/diagnostic text, `status/language-capabilities.json` (evidence `PRECISION.empty-case-evidence-forms-corpus`), `compiler/hir.md` | done |
| F1 | FALLIBLE-TAKE (BB1): `Reclaimed of TypeId`; binder derivation for the `_ = parameter;` discard | `discard-take-parameter-before-failure` run 42; twins `discard-after-failure`, `discard-field`, `discard-mustdrop` | done |
| F2 | FALLIBLE-TAKE: HIR mirror derivation and validity; forged `Reclaimed` refused (HIR049) | `MustDropUseTests` Reclaimed published/re-derived and HIR forgeries | done |
| F3 | FALLIBLE-TAKE: MIR validity (MIR057 reads `Reclaimed`); join (d) never MIR057 | `fallible-take-join-d-commit-in-expression` run 42 (MIR reads checked-operation operands; Committed(Count)) | done |
| F4 | FALLIBLE-TAKE: substitution, imports, `.bki` codec `k:`, source-free twin | `MustDropUseTests` imported Reclaimed theory and the source-free test. **Format step:** the codec gains tag `k:` (`ReclaimedContract`); the projection cohort is left at `projection-20` on this branch for the integration's one cohort step (BP-R103) | done (cohort step: integration) |
| F5 | FALLIBLE-TAKE: generative-carrier predicate counts `Reclaimed` as destroyed | `SemanticOperations`, `BorrowForwarding` (false) | done |
| F6 | FALLIBLE-TAKE: mixed paths run 42; `fallible-take-let-move-unreclaimed` unchanged; join (c) `r4` admitted | `discard-take-parameter-mixed-paths`, `fallible-take-join-c-discard-without-failure-edge` run 42 | done |
| F7 | FALLIBLE-TAKE: constructor-result and handed-back-owner idioms with unsafe twins | `fallible-take-use-{handed-back-owner,handed-back-owner-mutex,constructor-result-owner}` run 42, `reclaimed-forwarded`, `use-hand-back-forwarded`; twins `use-hand-back-{fallible-callee,local-change,let,late}` SEM174 | done |
| F8 | FALLIBLE-TAKE census rows adjudicated | `ownership-census.py` (REPAIR, review pending); `fallible-take-sound-false-rejections` and `BP-R61/mutable-alias-retention` noted: they need the owner-location analysis, recommended NEW | done |
| G1 | GENERIC-PANIC (BB3): gp01/gp02 SEM095 at the call (source, capsule, source-free), never MIR055 | `fail/generics/generic-panic-edge-unbounded-{pass,drop}`; source-free `MustDropUseTests` | done (held on `ffe430cce`; pinned) |
| G2 | GENERIC-PANIC: `requires T: MustDrop` panic-free transfer runs 42; root across a Panic edge SEM170 at the definition | `run/generics/generic-panic-edge-permitted-transfer`, `fail/generics/generic-panic-edge-permitted-panic` | done |
| G3 | GENERIC-PANIC: generic Set/span/place overwrite keeps the located diagnostic | existing SEM203/SEM149 cells | done |
| G4 | GENERIC-PANIC census rows adjudicated | `internal/GENERIC-PANIC-EDGE-001` REPAIR | done |
| P1–P4 | PARTIAL-MOVE (BB2) | not started on this branch; ejected under BP-R103: its rows stay programme-owned and open | open (ejected) |
| X1 | Every flip: unsafe twin rejected, native 42 and under `poison-quarantine-v1`, same verdict source-free | see Evidence | see Evidence |
| X2 | Focused selections in both modes; corpus slices; borrow-matrix sample; `Slice=architecture`; `check` | see Evidence | see Evidence |
| X3 | Census re-pin (BP-R77) by recorded script; `BorrowBaselineLedgerTests` | `ownership-census.py ffe430cce` (idempotent); ledger 92/92 `.buk/test-results/49cdc51072c04327b32b8c8daa6db8cd/*.trx` | done |
| X4 | Docs: ownership rows, member specs, decision rows | `language/ownership.md`, `constitution.md`, `compiler/diagnostics.md`, `compiler/hir.md`, three member specs, roadmap rows | done |

## Evidence

EVIDENCE-PLACEHOLDER
