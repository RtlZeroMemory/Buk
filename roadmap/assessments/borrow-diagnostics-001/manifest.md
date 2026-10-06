# Frozen diagnostic repair manifest

Base: `08b34f0064101f3393547bc4c1659326fc80aba9`, slice worktree
`F:/Buk-worktrees/borrow-diagnostics-001`. Frozen before compiler edits.

| Invariant / family | Current reproduction leads | Intended outcome and owner |
| --- | --- | --- |
| Generic and artifact-only source identity | RR44; Astra `c02-token-twice-source-free`; m8 generic container downgrade; shared downgrade invoke | User call/argument or authentic template location with instantiation context; BorrowDiagnostics, materialization and original source maps |
| Implicit cleanup and generic obligation | RR30a discarded List; BF-G3 obligation applications | SEM095 at obligation/application site, correct MustDrop permission versus exact cleanup distinction; FunctionApplications/DeclarationCompletion |
| Cleanup/defer effect ceilings | Existing cleanup/defer SEM168 cases and nested defer | Name disallowed operation/effects at operation, deduplicate only same cause; FunctionSummaries/Effects |
| Contract refinement | SEM356/SEM359 result, retention and access cases | Distinguish mismatch and source input/receiver; MirSummaryScheduler, BorrowDiagnostics, MirSourceDiagnostics |
| Argument advice | Astra c03 created/carried pair; generic token-twice and ordinary conflicting arguments | Hoist only a transient access, Copy bound only when applicable; BorrowArguments facts and source renderer |
| Borrow wording and witnesses | BL dg01, d06; existing move/shared-token cases | Pin moved/read/write/shared-token messages; preserve other live witnesses; retain distinct unnamed places; conflict producer and renderer |
| Retirement diagnostic ownership | RR30b take-then-look | Trace source-order retirement without changing timing; preserve historical oracle and add current-contract neighbor |
| Closure source admission | BL ce01 expression Change capture; BL i01 Take capture of Look parameter | Located owning source error before HIR027, expression/block/restored/owned/Copy neighbors; closure binding and exit producer, independent HIR verifier retained |

The whole comparison scope is `tests/borrow-matrix` plus
`borrow-backlog-2026-09-probes`, `borrow-re-review-2026-09-probes`, and
`borrow-re-review-2026-09-astra-probes` under `roadmap/assessments`.
Focused additions are confined to these families. Original historical sources,
oracles and raw records are retained. New inputs receive exact-base supplements.

Excluded: CS-15/18/19/26/28, deferred failure relations, nested storage, View-write
API, affine/item precision, unrelated historical acceptance changes, full-suite
qualification and generated triples. No whole-core qualification is claimed.
