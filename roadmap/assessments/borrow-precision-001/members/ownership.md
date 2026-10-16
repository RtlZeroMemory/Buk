# BORROW-PRECISION-001 OWNERSHIP member: completion matrix

Member of [BORROW-PRECISION-001](../../../slices/BORROW-PRECISION-001.md) (Sprint 4). Branch
`slice/borrow-precision-ownership-001`, base `ffe430cce` (soundness bundle tip, BP-R94 fast track).
Design note: [ownership-design.md](ownership-design.md). Verdict moves are reported against
`ffe430cce` (BP-R38).

| # | Task item | Evidence | State |
| --- | --- | --- | --- |
| O0.1 | BB1, BB2, BB3 decision-log status set to ratified (BP-R94 item 1) with the rationale | `development/decision-log.md` | open |
| E1 | EMPTY-CASE: match guard refines its arm on the guard's true edge (binder and HIR twins) | run cell `c10-evidence-limit-match-guard` 42 | open |
| E2 | EMPTY-CASE: a loop or block that does not store, move or change the root keeps the facts | run cells `...-intervening-loop`, `...-intervening-block` 42 | open |
| E3 | EMPTY-CASE: complement form (false edge of an irrefutable `is` test excludes the case; every remaining case fieldless proves empty) | run cell `...-complement` 42 | open |
| E4 | EMPTY-CASE fail twins stay SEM203: loop/block storing the field or moving its root; guard on another place; three-case complement with one excluded | new fail cells | open |
| E5 | EMPTY-CASE binder/HIR agreement (no HIR044 over the corpus; HIR-only unit check) and MIR057 agreement (forged-MIR or native run) | focused tests | open |
| E6 | EMPTY-CASE: SEM203 advice names the new forms; `lang.algebraic-core` blocker removed | ledger, diagnostic text | open |
| F1 | FALLIBLE-TAKE (BB1): `Reclaimed of TypeId` in `TakeFailureDisposition`; binder derivation for the `_ = parameter;` discard | `discard-take-parameter-before-failure` to run 42 | open |
| F2 | FALLIBLE-TAKE: HIR mirror (`HirCallContracts`) derivation and validity; forged `Reclaimed` refused | HIR unit test | open |
| F3 | FALLIBLE-TAKE: MIR validity (MIR057 reads `Reclaimed`); the join (d) commit-in-expression shape is a verified disposition or located diagnostic, never MIR057 | `fallible-join/d/r6` | open |
| F4 | FALLIBLE-TAKE: imports/capsules substitution, `.bki` codec and projection cohort; source-free twin | source-free library test | open |
| F5 | FALLIBLE-TAKE: generative-carrier predicate counts `Reclaimed` as destroyed | SEM309 neighbour | open |
| F6 | FALLIBLE-TAKE: mixed paths (`discard-take-parameter-mixed-paths`) run 42; `fallible-take-let-move-unreclaimed` unchanged; join (c) `r4` admitted | corpus | open |
| F7 | FALLIBLE-TAKE: constructor-result idiom `use x = T.Create(take owner)` (BB1 priority) and handed-back-owner idiom (`use lock = Keep(take incoming)`), with unsafe twins | the three `fallible-take-use-*` pins | open |
| F8 | FALLIBLE-TAKE census rows: `internal/FALLIBLE-TAKE-RECLAIM-001`, `false-rejection/BB1/*`, `integration-observation/BP-R61/mutable-alias-retention`, `fallible-join/c/r4`, `fallible-join/d/r6` adjudicated | census | open |
| G1 | GENERIC-PANIC (BB3): gp01 `Pass[T]` and gp02 `Drop[T]` with a MustDrop argument to unbounded T reach SEM095 at the call (source, capsule, source-free), never MIR055 | corpus fail cells | open |
| G2 | GENERIC-PANIC: `requires T: MustDrop` positive (panic-free disposition) runs 42; permitted root held across Panic edge is MP1's located diagnostic at the definition | corpus run/fail | open |
| G3 | GENERIC-PANIC: generic Set/span/place overwrite of `T` keeps the located diagnostic for every instantiation (choice recorded) | corpus | open |
| G4 | GENERIC-PANIC census rows `internal/GENERIC-PANIC-EDGE-001`, gp01/gp02 qualification residuals, `backlog/IE-12` adjudicated | census | open |
| P1 | PARTIAL-MOVE (BB2): path-sensitive partially-moved owner state in the binder (field and nested projection moves from a taken obligation-free storage aggregate) | `node.Next is .Some(take b)` and `let next = take node.Next;` run 42 | open |
| P2 | PARTIAL-MOVE: HIR and MIR remainder reclaim of exactly the remaining fields on every exit (success, no-match, failure, panic) once each; LLVM field-wise reclaim | native reclaim counters | open |
| P3 | PARTIAL-MOVE fail cells: use of the moved field, use of the whole owner after the move, a second move of the same field; custom/MustDrop cleanup owners stay rejected | corpus | open |
| P4 | PARTIAL-MOVE: `lang.recursive-storage` limitation row removed; RS A21 and `language/ownership.md` state the rule | docs, ledger | open |
| X1 | Every flip: unsafe twin rejected, native 42 and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`, same verdict source-free | per-flip record | open |
| X2 | Focused selections in Production and `BUK_VERIFY=shadow-assert`; corpus slices; borrow-matrix sample; job-count parity where width matters; `Slice=architecture`; `check` | TRX paths | open |
| X3 | Census re-pin (BP-R77) of edited census-pinned files, recorded script; `BorrowBaselineLedgerTests` | census | open |
| X4 | Docs: `language/ownership.md` rows, member specs marked landed, decision rows marked implemented | docs | open |
