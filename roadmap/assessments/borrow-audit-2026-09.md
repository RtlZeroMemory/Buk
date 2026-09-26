# Borrow checker audit, September 2026 (BORROW-AUDIT-001)

Stage 1 of the borrow-checker program (decision BM1). The audit reads the
borrow checker's rules, maps where each is implemented, and tests the result
with programs that were compiled and run. It changes no code. Compiler and
library: `076f5c1b` (MEMORY-SAFETY-002 on `origin/main`); the documents are on
`aefe316c` (WAVE3-CLOSE-001), which changed no code. Written by Claude Opus 5.5
in an owner-run session on 26 September 2026.

## 1. Summary

- **D1:** 70 rules. 25 implemented, 10 implemented more than once by
  producers that can disagree, 17 partial, 16 contradicted by the code, 2
  missing (BR-16, a view passed by `take` keeps its loans; BR-83, element writes
  through views).
- **D5:** 26 holes, all run: **13 P1** (wrong code), **8 P2** (internal
  errors), **5 P3**. Eleven of the thirteen P1s are new: a `var` alias of a
  split half carries no loan (H-02), the nested-loop declaration kill ends a
  live loan (H-03), closure-literal arguments escape SEM125 (H-05), access
  summaries miss nested passes and imported empty summaries are trusted (H-06,
  H-07), calls through callable values apply no Change (H-08), affine index
  facts go stale (H-09), generic callable results lose their borrows (H-10),
  exclusive subslices alias (H-11), `take … with` transfers a Look parameter
  (H-12), and a view struct may hold MustDrop elements (H-13, static). The two
  queued P1s (SPLIT-SOURCE-WRITE-001, TAKE-VIEW-RETURN-LOAN-001) reproduce in
  every context tried: 26 of the 287 generated matrix cases are these two.
- **Top structural problems:**
  1. Facts have several producers that disagree: relation summaries are
     inferred by HIR (published to `.bki`) and again by MIR (verified one way,
     skipped when empty); argument authority (SEM125) is implemented four
     times; the OD2b downgrade exists only in the binder.
  2. Fact producers fall through catch-alls: 249 `| _ ->` arms in
     `MirBorrow.fs` alone; nine run-confirmed holes sit in arms or orderings
     that return "no loan" or "no access" for a form nobody listed.
  3. Mechanisms live as nested closures inside four 622-995-line functions
     (`solveAccesses`, `verifyBoundaryExports`, `collectLoans`,
     `forwardLoans`) and one 10,386-line binder function, so a reviewer cannot
     trace one rule to one place.
- **D7:** 40 cross-layer concepts: 4 shared, 8 adapter drift, 28
  reimplemented (23 of the 36 drifted or reimplemented ones are verifiers
  that should share definitions), about 180 implementations. Riskiest: write-token authority and the downgrade only
  in the binder; the binder's Copy-bound gate treating write tokens as Copy;
  relation facts published by one algorithm and authenticated by another. The
  147/14 `Set.empty` count is right, but those arguments fill a discarded
  parameter; the empty bound really enters at 5 roots and reaches 62 sites.
- **D8:** wave 1, five bundles: the queued P1 pair with its extensions; the
  call-access P1s; the argument, transfer and generic-callable P1s; lane G's
  Copy-bound P1; the matrix generator. Wave 2: REVIEW-TIERS-001, the S3 matrix
  gate, EDGE-RECLAIM-001. Wave 3: BORROW-SPLIT-001 parts A-C, solo (rank-1
  compile-time fix inside part C). Wave 4: BORROW-OWNERS-001…007. Wave 5: the
  paused features and loan certificates.
- **Owner decisions before wave 1:** ratify BA1; confirm MIR as the one
  producer of relation and access summaries; allow five parallel bundles; the
  performance slice's placement; the S3 matrix sample. Proposed decisions:
  BA1-BA4 (section 8.4).

## 2. Method and evidence

- **Reading.** The language owners (borrowing, ownership, callables, the view
  parts of types and arrays, control patterns, failure, generics), the
  borrow-solver design, the decision rows named by the brief, and the wave-3
  slice specs and reports. The code was read through eight scoped explorations
  (loan issue, forwarding, accesses and conflicts, relation producers, binder
  checks, HIR checks, and two D7 censuses), each classifying the catch-all arms
  it met; their claims are marked "read" throughout, and every one that the
  holes depend on was then tested by a program.
- **Probes.** 213 hand-written programs, 18 two-package (source-free)
  programs, and 287 programs from a seeded generator (section 6), built with
  the worktree's Release `bukc` into scratch packages with scratch caches, and
  run when accepted. Each carries an expected outcome from the D1 rules; a
  classifier sorted the results. The probe files stay in the session's scratch
  directory; the programs that establish each hole are printed in section 7.
- **Claims of the brief, checked.**

| Claim | Measured |
| --- | --- |
| `BodyBinding.prepareDefinition` is one 10,357-line function | 10,386 lines (`BodyBinding.fs` 37-10423); the spec now says about 10,400 |
| four `MirBorrow` functions are 580-946 lines | `solveAccesses` 995, `verifyBoundaryExports` 815, `collectLoans` 783, `forwardLoans` 622 |
| `MirBorrow.fs` has 236 `| _ ->` arms | 249 plain and 11 guarded |
| the named files total about 30k lines | 29,554 |
| about 8 of 10 wave-3 bugs were a form one walker missed | consistent: 9 of the 13 P1s here are the same shape (sections 4.3 and 7) |
| 147 `Set.empty` proven-bounds sites in 14 files | 147 in 14 by text; semantically a discarded parameter (section 9.1) |
| `verifyBoundaryExports` builds its maps per function in each of five verifications | yes (section 5.7) |

## 3. D1: the rule table

Status: **implemented**; **twice** (implemented more than once, by producers
that can disagree); **partial**; **contradicted** (the code does something the
rule forbids: a run hole, or a read defect that fails closed); **missing**.
Owners: B = `language/borrowing.md`, O = `language/ownership.md`, C =
`language/callables.md`, CP = `language/control-patterns.md`, S =
`compiler/borrow-solver.md`, DL = the decision log. Tests use the corpus
abbreviations fms/rms/cms (fail/run/check `memory-safety`), frel/rrel (`relations`),
fv/rv (`views`), fpe (`panic-edge`), fgen/rgen (`generics`), fdiag
(`diagnostics`), all under `tests/corpus/`; F# tests are IDs from the index in
section 3.10. Holes are section 7's.

### 3.1 Place algebra

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-01 | A place is a local root plus a projection path; different roots never overlap; aliasing across roots is carried only by loans | B "Places are field-sensitive"; S "Canonical baseline inputs" | `Relations.placeOverlapsWith` :259; seven value-to-place extractions (D7 9.2) | rms/shared-pointer-carriers, fms/loop-loan-kill-named-local, B5, B15 | twice |
| BR-02 | A place overlaps every place under it | B; S `place_overlap` | `Relations.fs` 259-346; 13 prefix copies (D7) | fms/argument-literal-loan-change-and-view, fv/look-argument-nested-part-changed, B5 | twice |
| BR-03 | Distinct fields are disjoint; payload places of distinct cases are disjoint under the proven case | B "Disjointness", "Discriminant-sensitive places" | `Relations.fs` 259-346; case refinement only in the solver | rms/access-summary-disjoint-field, H1, B10 | partial |
| BR-04 | Distinct constant indices and separated checked ranges are disjoint; an affine fact holds only while its index locals are unchanged | B "Disjointness"; S layer C | `MirDisjointness`; `MirBorrow.affineValueFor` 202, `collectAffineFacts` 339 | B1, B5, M3, P5 (no corpus) | contradicted (H-09) |
| BR-05 | An unproven index overlaps the whole array | S layer C | `MirBorrow.solveAccesses` 4708-4723 (the arm at 4723 gives a non-affine root index no read access, read); a read of `a[i]` with `i` from a call while a `GetMutChecked(0)` view is live is still SEM202 (run; the message says "changed" for a read) | B1; audit probe `br05-nonaffine-index-read` | implemented (4723 stays a read-only suspect for other shapes) |
| BR-06 | A field projected through `View`/`MutView` keeps the view's authority over the referent | B (View/MutView paragraph) | `MirBorrow.place` 1109-1110 (whole carrier, conservative) | X2, X3, U7 | implemented |
| BR-07 | A span's loan covers its element region; prefix, suffix and slice narrow it | B; arrays.md | `recoverBorrowValues` 1907-1912 (narrowing dropped, conservative) | fms/loop-loan-kill-narrowed-alias, N12, R2, R3 | partial |

### 3.2 Loan creation

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-10 | A compiler-known view operation loans its source, shared or exclusive, plus backing | B 7-25; S "Store recovery" | `MirBorrow.compilerKnownLoan` 1184-1286, `collectLoans` 2950-2995 (Box.Get lacks Backing; ScopeSpawn, scratch, PointerTake issue none, read) | fms/argument-literal-loan-exclusive-and-shared, rms/scope-exit-view-inside-block, N7, N8 | implemented |
| BR-11 | Creating an exclusive view writes its source, narrowed like its loan | S "One authority" | `solveAccesses` 4804-4815 | fms/sequenced-lend-change-exclusive-view-live-loan, C4, R1 | partial (H-11) |
| BR-12 | An exclusive subslice `(change s)[a..b]` is an exclusive reborrow of `s`'s referent | `language/arrays.md` 426-430 ("An exclusive result requires explicit Change use and ordinary MutableSpan authority") | `recoverBorrowValues` 1907 (no reborrow) | R1, R4, R5 (no corpus) | contradicted (H-11) |
| BR-13 | A partition (`SplitAtMut`, `GetDisjointMut`, `Next`) splits the source's exclusive loan into disjoint children that keep the source borrowed while any child lives | B 219-223; S "Partitions" | `collectLoans` 2592-2948 | rms/split-half-return, fms/split-half-source-conflict, N1, N2, N14 | contradicted (H-01, H-02) |
| BR-14 | A borrowing call's result carries one loan per listed source, with the atom's authority, until its last use (RE1) | B 100-109; S 46-54 | `collectLoans` 3015-3127 | fv/callable-result-borrow-blocks-mutation, frel/exclusive-any-source-unreturned-conflict, N10, N16 | implemented |
| BR-15 | A Look argument named as a relation source is lent by reference from its evaluation (MS2) | O 21-36; DL MS2 | binder `ArgumentBinding`; `MirBorrow` 3380-3446; `MirParameterPassing` | fms/sequenced-lend-earlier-change, rms/lent-temporary-copy-receiver, N13 | twice |
| BR-16 | A view passed by `take` keeps its loans: a result that can hold it carries them | B "Duplication and surviving backing" (transitive sources); no boundary atom | none | none (adjacent: fms/argument-literal-loan-take) | missing (BA1; H-04) |
| BR-17 | A closure capture loans the captured place (Look shared, Change exclusive; Take moves) until the closure's last use, wherever the closure is | C 37-38, 54-63 | `collectLoans` 2502-2523 (directly stored thunks only); `forwardLoans` 5208-5224 | fms/loop-loan-kill-closure-change-capture, fms/callable-borrow-contract-capture-conflict, C1, T1 | contradicted (H-05) |
| BR-18 | Capture inference: a read is Look, a visible change (element writes, `change a[i]` included) is Change, a visible `take` is Take | C "Principal capture inference" | `ClosureBinding.captureDemands` 386-528, `deferCaptureModes` 1223-1335 | fpe/implicit-take-capture-across-call, K2, L1, C2 | contradicted (H-15, fails closed) |
| BR-19 | A callable result that borrows its environment continues the capture loans through its last use | S 314-316; C 364-368 | `forwardLoans` 5269-5280 | fms/callable-borrow-contract-look-environment-escape, rrel/el1-callable-environment, S1, S2, C3 | implemented |
| BR-20 | Iterator items follow their ItemRelation preset | B 275-285; S "Iterator relation presets" | `compilerKnownLoan` (span iterators); `HirRelations.normalizeAssociatedRelations` 1515 (slot `Disjoint` adopted unproven, read) | fms/for-field-forward-conflict, N3, N4, N9 | partial |
| BR-21 | A pattern binding of a borrowed subject borrows the subject's place and is scoped to its arm or branch | CP "View pattern"; DL SE1 | `HirBorrowedFacts` and `MirCleanupVerification.borrowedLocals` (two producers); scope ends in `MirLowering` | fms/scope-exit-match-arm-binding, rms/scope-exit-negated-is-binding, Q1, X4 | twice (Look payload copied, S "Scope ends") |
| BR-22 | Box, Shared, builder and string views borrow their owner | B "Iteration and forwarding", "Suspension…" | `compilerKnownLoan` 1186-1211 | rv/string-literal-argument-static-backing, X1, W1, B8 (no corpus case for Box, Shared or builder views) | implemented |
| BR-24 | A Look parameter's or borrowed binding's ownership is never transferred (`take`, `take … with`, consuming match) | O 57-63; DL GC4 | `ArgumentBinding` 218-229, `StorageBinding` 345; missing in `transferOwner`/`transferStorageLocal` | fgen/move-look-parameter-take-argument, fgen/copy-bound-take-look-parameter, U5, Q2 | contradicted (H-12) |

### 3.3 Access kinds

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-30 | A load or Look of a place reads it | B | `solveAccesses` 4704-4733 | fms/split-half-look-token-read-conflict, rrel/shared-any-source-paths, B11 | implemented |
| BR-31 | Assignment, field and element stores and a callee's Change summary write the projected place | B; S layer B | `solveAccesses` 4546-4562, 4879-4891 | fv/look-receiver-view-blocks-mutation, rms/access-summary-disjoint-field, R2, X2 | implemented |
| BR-32 | `take`, StorageReclaim and SharedRelease move the place | O; S | `solveAccesses` 4737, 4872; summary Take | fms/sequenced-lend-later-take, fms/owner-replace-live-span, B4, W1 | implemented |
| BR-33 | Growth, reset, rewind, release and callee `InvalidatedBy` events invalidate backing; an undeclared event is SEM353 | B "Backing…" | `solveAccesses` 4744-4792 and event accesses; Invalidate and Retain never inferred (FS) | fdiag/reset-invalidates-live-borrow, fms/sequenced-lend-change-list-add-live-loan, N7, B12 | partial |
| BR-34 | A call applies its callee's access summary on each argument place; without one, its parameter modes; for direct, interface and callable calls alike | B 175-197; S layer B | producer `FunctionSummaries.inferAccessSummary` 855-1105; consumer `solveAccesses` 4513-4605 | fms/sequenced-lend-change-index-call-live-loan, frel/el1-slot-self-method-change-conflict, M1, C4 | contradicted (H-06, H-07, H-08) |
| BR-35 | `MirStorageDead` is a scope end that conflicts with every live loan of the local | DL SE1; S "Scope ends" | `MirLowering`; `solveAccesses` 4447-4472, 4866-4871 | fms/scope-exit-if-block, fms/scope-exit-continue, rms/scope-exit-view-inside-block, V1 | partial (documented gaps; H-23) |
| BR-36 | A value live across `await` needs its NoSuspend and crossing proofs (SEM349, SEM350) | B 327-332 | `solveAccesses` 4654-4702; `MirAsync` | fdiag/lock-guard-across-await, Y1, Y2, T3 | implemented |
| BR-37 | A deferred action or cleanup that reads a view uses its loan | no owner text (O 133-138 defines `defer` but not its loans); implementation rule | `solveAccesses` 4346 (cleanup actions are not uses, read) | none | partial |

### 3.4 Loan end and kill

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-40 | A loan ends at its carrier's last reachable use | B 42-50 | `Relations.fs` 605-609 | rms/argument-literal-loan-after-last-use, B2, N12, E1 | implemented |
| BR-41 | A whole store kills the loans whose carriers are all that local | S "Overwrite kill" | `solveAccesses` 4291-4320 | fms/overwrite-kill-one-path, rms/scope-exit-carrier-reassign, B10 | implemented |
| BR-42 | Loans follow values into carriers along reaching stores (alias, move, aggregate, `var`) | S "Forwarding follows reaching stores" | `forwardLoans` 5165-5266 | fms/loop-loan-kill-forwarded-alias, rv/callable-forwarded-view, N10, U2 | contradicted (H-02) |
| BR-43 | A loan issued in a loop stands for every iteration; backedges keep loans needed later | B 50-55; S | `collectLoans` kills; `Relations` | fms/loop-loan-kill-named-local, fms/overwrite-kill-loop-carried, B2 | implemented |
| BR-44 | A redeclaration on a cycle kills a loan only when every carrier root is redeclared on that cycle | S "Declaration kill" | `solveAccesses` 4356-4398 (weaker) | rms/loop-loan-kill-within-iteration, fms/loop-loan-kill-outer-mutable-alias | contradicted (H-03) |
| BR-45 | Invocation completion ends a reborrow unless returned backing carries it | B 63-64 | point accesses at calls | rms/sequenced-lend-single-change-result, rms/split-half-return, E1, B20 | implemented |
| BR-46 | `catch`, `attempt` and value `match`/`if` joins stored into a carrier issue their operands' loans at the join | S "Joins" | `recoverBorrowValues` 1931-1958; `collectLoans` 2991, 3070 | rms/loop-catch-loan-dead-join, fms/loop-catch-loan-live-result, B3 | implemented |

### 3.5 Conflicts

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-50 | Shared loans coexist; an exclusive loan conflicts with overlapping reads, writes, moves and invalidations; a shared one with writes, moves and invalidations | B 38-40 | `Relations.fs` 1073-1107 | about 90 SEM202 corpus files; B4, B7, U9 | implemented |
| BR-51 | Two live overlapping loans conflict when either is exclusive, unless disjoint or one authority | S "One authority" | `Relations.fs` 1006-1058; `MirBorrow` 2437-2456 | fms/shared-pointer-carriers-two-spans, B7, P3, T2 | implemented |
| BR-52 | Borrows created in one call's arguments (views and borrowing-call results) and the places the call lends conflict if they overlap and one is exclusive (SEM125) | S "One call's arguments"; O 21-36 | binder `ArgumentBinding.conflictAt` 357; HIR027; MIR033; MIR066 `rejectArgumentBorrows` 3448-3548 | fms/argument-literal-loan-two-created, fms/argument-literal-loan-token-and-view, H1, P2 | partial (closure-literal captures are not listed: BA2; the H-05 hole contradicts BR-17) |
| BR-53 | Disjointness comes only from compiler-owned finite witnesses | B "Disjointness"; S layer C | `MirDisjointness`; `Relations` | rms/argument-literal-loan-disjoint-created, B6, B13 | contradicted (H-09) |
| BR-54 | A call conflicts with a live loan only where its summary's places overlap it | B "Access summaries"; S layer B | `solveAccesses` 4541-4581 | rms/access-summary-disjoint-field, M1, Z4 | partial (H-25) |

### 3.6 Two-phase borrows and reservations

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-60 | A Change argument reserves before later arguments and activates at entry; shared reads may happen meanwhile; writes, moves, invalidations and overlapping reservations conflict | B 57-61; S | binder `ArgumentBinding.conflictAt` (source order); MIR reservations only for checked index temps and structured children (`solveAccesses` 4126-4263, 4426-4432) | rms/sequenced-lend-two-phase-read, fms/sequenced-lend-reservation-nested-change, B11, P1 | twice |
| BR-61 | Failure or cancellation before entry never activates | B 57-61 | by construction (no ordinary MIR reservation) | rms/sequenced-lend-later-failure, P4 | implemented |
| BR-62 | A `change self` receiver reserves; later arguments may read its fields | B | binder | rms/sequenced-lend-two-phase-read | implemented |

### 3.7 Boundary relation facts

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-65 | Boundaries use the closed atom algebra | B 75-98; S | `BoundaryRelations.RelationDescriptor` | frel/exclusive-split-facts-conjunctive, B16, B18 | implemented |
| BR-66 | A source list is an upper bound: callers loan every source; every return stays inside (SEM358) | B 100-109; DL RE1, RE2 | caller `collectLoans` 3015-3127; callee HIR `HirRelations` 1405-1435 and MIR `verifyBoundaryExports` 3613-3712 | frel/any-source-return-outside-set, rrel/exclusive-any-source-paths, N17, B21 | twice |
| BR-67 | A body-bearing declaration infers its narrowest relation summary | B 110; S | HIR `inferRelations` 196-1437 (published); MIR `inferWithWork`, `inferMaterializedRelationsWithWork` | rrel/exclusive-any-source-inferred, N10, B19 | twice (H-18) |
| BR-68 | A pinned relation is an assertion the body must refine | B "Public contract stability" | HIR 1343-1386; MIR 3611-3712 (different coverage rules) | frel/any-source-return-outside-set, rrel/refine-fewer-sources | twice |
| BR-69 | EL1: slots and callable types without facts are read by rules 1-3 per result path (SEM355, SEM357) | B 110-145; DL EL1, EL1a, RE3 | `BodylessReading` over `BorrowClassifier` (three catalogs) | frel/el1-slot-two-exclusive, rrel/el1-union-payload, B23, N18 | partial (adapter drift) |
| BR-70 | Missing facts are never independence | B 128-129; C 294-296 | `CallableContract`; MIR conservative loans for substituted contracts (S 60-64) | fms/callable-borrow-contract-exclusive-fallback, Z1, C4 | contradicted (H-10) |
| BR-71 | An immutable callable local from a named function or closure literal adopts its contract; a `var` one does not (RE6) | C 342-347; DL RE6 | binder `adoptsKnownBody` | rrel/el1-callable-adopts-closure, frel/el1-callable-mutable-local-not-adopted | implemented |
| BR-72 | A supplied contract refines the required one; a shared relation never describes a writable path (SEM356, SEM359) | B "Refinement and joins"; DL RE5 | `CallableContract.admits`; HIR060 | frel/refine-shared-on-writable, rrel/el1-callable-implied-explicit-coerce, B22, C5 | partial (RE5 closure and generic routes, RELATION-ANY-SOURCE-002) |
| BR-73 | An implementation never exceeds a stated access ceiling (SEM201) | B 191-197 | `FunctionSummaries` 1088-1098 | B14, F2, J2 (no corpus) | partial (checked against an under-count, H-06) |
| BR-74 | `Disjoint` facts are authenticated; source-free ones are hostile input | S layer C | `verifyBoundaryExports` 3960-3979 | B6, B18 | partial (no hostile test) |
| BR-75 | Return and failure payloads never carry local backing (SEM351) | S 310-312 | `verifyBoundaryExports` 3865-3930, 3986-4025 | fms/local-escape-nested-call-result, fms/local-escape-failure-payload, N5 | contradicted (H-04 escape) |
| BR-76 | Associated relation descriptors are verified compile-time values | B 147-149; S | `HirRelations.normalizeAssociatedRelations` | B17, N11, F1 (no corpus) | implemented |
| BR-77 | Lent Look parameters are passed by address | O 21-24 | `MirParameterPassing` | rv/look-receiver-view-into-copy-self, U1, N13 | implemented |

### 3.8 Write-token authority (OD2b)

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-80 | A directly held `MutView`/`MutableSpan` passed by Look lends exclusive referent authority, not replacement | DL OD2b; O 9-12 | binder `BodyBinding` 3522; MIR `collectLoans` 2556-2575; HIR027, MIR033, MIR066 accept `f(w, w)` (read) | rms/split-half-look-token, fms/argument-literal-loan-token-and-view, N15, C4 | twice |
| BR-81 | A token reached through Look access to a container is a shared downgrade, through forwarding, generics, callables and `.bki` | DL OD2b; S "Verification firewall" | binder only (`sharedDowngrade` 1404) | fms/split-half-downgraded-token, N15, Z2 | partial |
| BR-82 | Write tokens are MoveOnly and never satisfy `requires T: Copy` | B 23-27 | `DeclarationCompletion.isStructurallyCopy` 3228 (Copy) vs every other adapter | none | contradicted (H-17, fails closed) |
| BR-83 | Element writes through views (`MutView` Get/Set/Replace, `span[i] = v`) | DL OD2, MS-VW1 | none (dropped by MS3) | none | missing (VIEW-WRITE-001) |

### 3.9 Contexts

| ID | Rule | Owner | Implemented at | Tests | Status |
| --- | --- | --- | --- | --- | --- |
| BR-85 | Loops: loop-carried loans, moves in loops, while exits | O 64-69; S | MIR kills and forwarding; binder `finishLoop` | fms/scope-exit-loop-body, fgen/move-in-loop-body, Q4 | partial (H-03) |
| BR-86 | Failure edges: Take dispositions (SEM174, SEM352), catch joins, borrowed failure payloads (SEM351) | O 143-158 | binder SEM174; MFV SEM352; `verifyBoundaryExports` 3986-4025 | fms/local-escape-failure-payload, rrel/any-source-failure-paths, D1, M2 | implemented |
| BR-87 | Panic edges: an uncovered MustDrop owner is not live across a Panic edge (MP1, SEM170); Change places are restored (GC7) | O 125-131; DL MP1, GC7 | seven may-panic lists (D7 9.4) | fpe/take-parameter-across-call, fgen/copy-bound-change-moved-at-panic-edge, D2, K1 | twice (H-24) |
| BR-88 | Closures: every capture and callable rule holds inside and across closures | C | binder, MIR | fgen/copy-bound-closure-change-not-restored, rrel/el1-callable-adopts-closure, C3, S1 | contradicted (H-05, H-15) |
| BR-89 | Generics: GC4 borrowed values (SEM207), the Copy bound, and generic callable results keep their borrows | DL GC4-GC8; O 71-82 | binder GC4; HIR/MIR Copy adapters; EL1 | fgen/copy-bound-look-through-let, fms/argument-literal-loan-generic, G1, G2 | contradicted (H-10, H-14, H-17, H-21) |
| BR-90 | Match arms and `is`: scoped bindings, authority from the scrutinee, `take` patterns only from owned scrutinees | CP | binder patterns; HIR032; SE1 | fms/scope-exit-match-arm-binding, rms/scope-exit-guard-negated-is, Q3, X4 | partial (documented gaps) |
| BR-91 | `await`: loans and backing across suspension; a view returned across `await` keeps its loans | B 327-332; async-execution.md | `solveAccesses` 4654-4702; `MirAsync` (HIR relation inference skips `await for`, read) | rv/suspending-look-parameter-view, rms/lent-temporary-async-frame, A1, A2 | implemented |
| BR-92 | `.bki`: relation, access and Copy facts project and are re-verified; verdicts equal source and source-free | B 474-497; S | projection and import verifiers | N13-N18, C3, C4, G1, G2, Z1-Z6 | contradicted (H-07) |
| BR-93 | `defer` and `use`: defer-held bindings cannot move (SEM155); deferred captures are loans | no owner text for SEM155 or defer captures (O 133-138 defines `defer` only); implementation rule of the binder | `ClosureBinding.deferCaptureModes`; binder SEM155 | fdiag/use-bound-place-reset-while-borrowed, U6, L2, D3 | partial (H-15, H-16) |

**Totals:** 70 rules: implemented 25, twice 10, partial 17, contradicted 16,
missing 2. Rule gaps become the proposed decisions BA1 (BR-16) and BA2
(BR-52's list of created borrows); BA3 and BA4 are the structural rules of
sections 5 and 9. Two rules have no owner text at all: BR-37 and BR-93 (what a
`defer` captures, and SEM155); BORROW-OWNERS-004 adds that text to
`language/ownership.md` with its one capture walker.

### 3.10 F# test index

BorrowRelationTests: B1 ``bounded affine disjointness proves only finite checked forms``;
B2 ``NLL ends a shared loan at its last use across a loop``;
B3 ``mutually exclusive branch loans remain exclusive at their join``;
B4 ``backing and invalidation loans preserve distinct access laws``;
B5 ``overlap is field-sensitive but roots overlap every projection``;
B6 ``authenticated Disjoint discharges conservative overlap and forged loan facts fail closed``;
B7 ``same-authority loans coexist but still conflict with accesses``;
B8 ``Shared Get view crosses suspension while its strong claim remains live``;
B10 ``sum payload loans permit dead strong updates and reject live transitions``;
B11 ``two-phase Change permits reads before activation and rejects them after``;
B12 ``live backing rejects arena generation invalidation``;
B13 ``disjoint refinement matches the finite region oracle``;
B14 ``access refinement preserves permission and effect ceilings``;
B15 ``callable environment roots use invocation authority and do not alias a receiver``;
B16 ``finite relation presentations normalize to exact atoms``;
B17 ``associated ItemRelation survives syntax binding HIR and MIR``;
B18 ``function relation contracts bind authority and survive MIR``;
B19 ``Iterator conformance infers exact protocol facts from Next``;
B20 ``reservation conflicts with active exclusive and completion is authenticated``;
B21 ``relation source lists reject lending authority gaps owner lists and split exclusive facts``;
B22 ``source list refinement admits fewer sources and weaker authority only``;
B23 ``bodyless default reading follows EL1 per borrowed result path``.
BorrowRelationNativeTests: N1 ``MutableSpan SplitAtMut creates checked disjoint mutable halves``;
N2 ``MutableSpan GetDisjointMut returns request ordered views``;
N3 ``generic interface specialization applies exclusive ItemRelation``;
N4 ``generic interface applies shared and forwarded ItemRelation``;
N5 ``local escape diagnostics name the backing and locate the exit``;
N7 ``List mutation waits for checked View last use``;
N8 ``MutableSpan checked mutation writes original backing``;
N9 ``MutableSpan Mut advances through disjoint exclusive items``;
N10 ``boundary return loans import into MIR NLL``;
N11 ``associated independent relation crosses native compilation``;
N12 ``Span suffix retains backing until its last use``;
N13 ``source-free consumer lends by-value Look receivers and parameters by address``;
N14 ``source-free owner replacement and OwnedArray split keep their contracts``;
N15 ``source-free write token lends exclusive subviews and keeps shared downgrade``;
N16 ``source-free caller sees result facts across interface and conformance packages``;
N17 ``source-free consumers loan every source of an any-source result``;
N18 ``source-free consumers apply EL1 readings of slots and callable types``.
MirBorrowTests: M1 ``returned relation and narrow access summary cannot hide a parameter store``;
M2 ``outgoing failure preserves unrelated and armed cleanup obligations``;
M3 ``HIR rejects forged overlapping indexed Change operands``.
MirVerifierTests: V1 ``MIR verifier rejects a use after a scope end and a scope end of an unknown local``.
MustDropUseTests: D1 ``fallible Take missing generic and late dispositions diagnose``;
D2 ``growing List Add protects an active pattern owner on Panic``;
D3 ``deferred Take consumes its still-readable use owner at cleanup``.
NativeCallableTests: C1 ``outer Change respects a live callable loan``;
C2 ``implicit closure capture traverses an invoked callable``;
C3 ``source-free callable consumer preserves borrowed environment result relation``;
C4 ``source-free incomplete callable preserves exclusive result authority``;
C5 ``S04 incompatible settled callable contracts cannot fall back to defaults``.
GenericCopyBoundTests: G1 ``bounded library generics instantiate for Copy arguments on both paths``;
G2 ``a move only argument to a Copy bound is refused at the consumer call on both paths``.
SemanticClosureTests: S1 ``one-shot callable cannot publish a borrowed environment result``;
S2 ``repeatable callable can publish a borrowed environment result during invocation``.
ClosureContextTests: K1 ``Change owner must be restored on controlled exits``;
K2 ``explicit and inferred closure sets preserve valid captures``.
BlockClosureTests: L1 ``inferred captures observe source availability only when used``;
L2 ``callback construction preserves an enclosing defer owner``.
BindingHirTests: H1 ``call authority distinguishes disjoint fields``.
MirAsyncTests: A1 ``Look closure across await retains its environment and backing locals``;
A2 ``Take closure across await cannot hide span backing``.
ThreadBoundaryTests: T1 ``Thread Scope rejects parent mutation while a mutable child is live``;
T2 ``Thread Scope rejects overlapping mutable siblings``; ThreadCrossingTests: T3 ``lock guard live across await is rejected``.
BooleanTests: Q1 ``negated pattern borrows a Change parameter``;
Q2 ``HIR rejects explicit take from a borrowed pattern subject``;
Q3 ``view subjects reject explicit pattern takes``;
Q4 ``nested surviving MustDrop pattern owners cannot cross a loop backedge``.
RangeTests: R1 ``exclusive slice of a shared span is rejected``;
R2 ``mutating a fixed array while a shared slice is live is rejected``;
R3 ``lawful reuse after a shared slice loan ends verifies``;
R4 ``exclusive MutableSpan slices verify``; R5 ``native ranges execute composition boundaries and slices``.
NativeCollectionTests: P1 ``indexed mutation reserves its destination while reading the value``;
P2 ``indexed reservations reject overlapping writes and owner retirement``;
P3 ``retained mutable array views reject overlapping independent authority``;
P4 ``reservation kills end active and unactivated branches``;
P5 ``fixed-array indexed places reject immutable overlap take and resource replacement``.
PrimitiveMemoryTests: X1 ``Box views read and mutate the original backing``;
X2 ``nested MutView field mutation writes the original backing``;
X3 ``compiler-known view layouts are address-shaped and non-fabricable``;
X4 ``matching a viewed union lends its payload``.
SemanticExplanationTests: E1 ``MutableSpan reborrow last use controls parent Change``.
SharedWeakTests: W1 ``the final strong claim cannot release under its live View``.
AsyncExecutionTests: Y1 ``NoSuspend value live across await is rejected``;
Y2 ``NoSuspend scalar observations completed before await do not cross suspension``.
ProjectionHostileTests: Z1 ``callable result relations cannot be weakened or dropped in a projected type``;
Z2 ``exclusive callable relation cannot name a Look source that is not a write token``;
Z4 ``projection rejects forged access-summary field paths``.
ProjectionFormatTests: F1 ``bound Iterator relation projects as exact authenticated conformance fact``;
F2 ``projected conformance rejects selected access above its ceiling``.
ProjectionExecutionTests: J2 ``real bound package projects and compiles source-free through stable contracts``.
Others: U1 BackendTests ``ABI plan lends relation-named Look parameters by address``;
U2 NativePublishedReaderTests ``returned and stored backing stay independent through published generic carriers``;
U5 SemanticFoundationTests ``non-Copy aggregate retirement rejects partial borrowed and cleanup-bypassing matches``;
U6 SemanticFoundationTests ``defer admits general safe actions and pins captures``;
U7 NativeExecutionTests ``indexed mutable view field suffix retains Change authority``;
U9 CompilerCliTests ``a borrow conflict renders labelled related spans and exits 1``.

## 4. D2: the producer/consumer map

"Read" means established by reading code; "run" means a program in section 7
showed it. Line numbers are on `076f5c1b`. Abbreviations: MB `MirBorrow.fs`,
MRI `MirRelationInference.fs`, MFV `MirFlowVerification.fs`, HR
`HirRelations.fs`, FS `FunctionSummaries.fs`, BF `BoundFlow.fs`, CB
`ClosureBinding.fs`, AB `ArgumentBinding.fs`, BB `BodyBinding.fs`, BR
`BoundaryRelations.fs`.

### 4.1 Facts, producers and consumers

| Fact | Producer(s) | Consumer(s) | Duplicates and disagreements |
| --- | --- | --- | --- |
| **Access summary** (Look/Change/Take/Invalidate/Retain per public place) | binder `FS.inferAccessSummary` 855-1105 with `BF.changedReceiver` 26-41; a stated ceiling is kept when non-empty (FS 1100-1105). Invalidate and Retain are never inferred | MIR call accesses `MB.solveAccesses` 4541-4581 (a local summary only when non-empty, 728-741; a plain import always, even when empty, 748-753; an interface member when non-empty, 716-725; a callable's summary is computed at 762-784 and never applied); SEM201 at FS 1088-1098; HIR refinement only (`HirCallContracts.fs:3346-3349`); `.bki` | One producer, but a second, independent notion of "what a call changes" lives in MIR: the per-instruction access generation of `solveAccesses` and the changed-roots walk for affine facts (MB 255-338). The summary misses nested and element passes (**run** H-06); an empty imported summary means "no access" while a local one means "use the modes" (**run** H-07); callable calls get neither (**run** H-08) |
| **Loan** (issue, kill) | MIR only: `MB.collectLoans` 2366-3149 (issues only at `MirStoreLocal`/`MirSnapshotLocal`, 2494), `recoverBorrowValues` 1702-2106, `forwardLoans` 5025-5647, structured-child captures 4400-4445, reservations 4126-4263; kills: overwrite 4291-4320, declaration 4356-4398, scope end 4866 | `Relations.solve` via `MB.solveBoundaryLoans` 957-1099; explanations `MB.borrowRelationExplanations` 6067; `MirAdmission.borrowConflictsWithWork` (`explain borrow`) | The binder approximates loans syntactically in its SEM125 and SEM202 place checks. `explain borrow` re-solves with a different `CanonicalDisjointFunctionId` (VERIFY-CONSOLIDATE-001 item 5). Missed issue forms: exclusive subslices (**run** H-11), partitions' parent range (**run** H-01), `var` carriers (**run** H-02), thunks inside aggregates (read, 2555, 2576; not run) |
| **Scope end** (`MirStorageDead`) | MIR lowering only (SE1) | MB 4447-4472, 4866-4871 (a scope-end access); MFV (use after scope end) | One producer. Known gaps: bindings of negated, `or`, guard and value `is` tests (documented); the re-initialization store still catches the loop case, located at the function header (**run** H-23) |
| **Result relation summary** | HIR `HR.inferRelations` 196-1437 (fixpoint 1465-1487; published to `.bki`, `Projection.fs:71-88`); MIR `MRI.inferMaterializedRelationsWithWork` 1206-1500 for specializations with empty relations; the MIR verifier re-infers with `MRI.inferWithWork` (MB 3593-3604) and compares one way (3611-3712), and skips the comparison when the declared summary is empty (3674) | call loans MB 3015-3127; argument conflicts 3490-3511; local-backing checks 3865-3897; HIR caller inference; ABI (`MirParameterPassing`); projection | **Two algorithms.** They disagree on: which locals "change" (MRI 1047-1048 poisons any local stored twice, HR 537-539 only relation-carrying ones; **run** H-18); `BackedBy` (HR 1266 vs MRI 1130-1142); closures (HR one capture, MRI none, 667); interface calls (three readings); `await for` (HR skips it at 1010, 1020, 1218; read); iterators and `FromRaw` (MRI follows `TransparentBorrow`, HR has no case); coverage (HR accepts prefix sources, MB 3618-3632 refuses them for view-struct sources, giving MIR061). A body whose every return is unresolved keeps an empty summary silently (HR 1236-1237). A callable result of type parameter `T` reads as independent (**run** H-10) |
| **Stated relation and EL1 reading** | source relations (binder); `BR.BodylessReading` 990-1115 over `BorrowClassifier.create` (`SemanticModel.fs:889`), one owner evaluated over three catalogs; interface slots store the reading at the declaration (RE3); callable contracts are read at use (`CallableContract.callerRelations`) | the rows above; SEM355 (binder), SEM357 (binder), SEM356/SEM359 (HIR) | One owner, adapter drift in the inputs: `isParameter` is real only in the body binder (**run** H-10) |
| **Copy and obligations** | core `OwnershipObligations.isDispositionCopy` :89, `requiresCleanup` :49, `classifyType` :160; 11 Copy adapters, 6 MustDrop adapters, 9 builtin lists, 4 MoveOnly tables (section 9) | moves and retire (binder, HIR, MIR), SEM095 bound checks, lowering, projection | Adapter drift: write tokens are Copy in the SEM095 gate (**run** H-17); fixed arrays invisible to declaration MustDrop (**run** H-13); empty proven bounds inside verifiers (**run** H-21) |
| **Capture** (closure capture set and mode) | binder `CB.captureDemands` 386-528 (closures), `CB.deferCaptureModes` 1223-1335 (defers), explicit lists (CB 294, 332) | closure environment types (BB 2364); MIR capture loans (MB 2502-2523, directly stored thunks only; structured children 4403-4444); HIR079; MIR value verification | Two walkers. Element writes captured by Look (CB 411-415; **run** H-15); defer walker misses callable calls (**run** H-15); a closure literal argument is not a created borrow in any of the four argument checks (**run** H-05) |
| **Call argument authority** (SEM125) | binder `AB.conflictAt` 357-368 with BB 3509-3551 (user SEM125); HIR027 at `HirOwnershipVerification.fs:498-554`; MIR033 at MFV 382-475 (invariant); MIR066 at MB 3448-3548 (user SEM125) | — (each is a check) | Four implementations. Only the binder treats a Look write token as exclusive (`f(w, w)`, read); none sees closure-literal captures (**run** H-05) |
| **Write-token downgrade** (OD2b) | binder only: `BB.sharedDowngrade` 1404, `sharedContainer` 1426, about 20 use sites; three receiver paths lack the guard (BB 7331, 7357, 7364; read, not reachable in the probes tried) | binder SEM202 | HIR admits writes and splits through any local token (`HirExpressionVerification.fs` 999-1013, 2528-2570, 2940-2958, 3868-3875; `compiler/borrow-solver.md` "Verification firewall"); MIR has no fact |
| **May-panic classification** (MP1, SEM170, SEM168) | seven lists (section 9.4) | binder panic edge, HIR046, MIR panic edges, `no_panic` verification, cleanup safety | Disagree on BitNot (**run** H-24), GetDisjointMut, ScratchAllocator, `a[i]` in `@cleanup` (read) |

### 4.2 Where the layers disagree, and what the user sees

| Disagreement | Surfaces as | Evidence |
| --- | --- | --- |
| binder admits, MIR033/MIR032 rejects | internal MIR032/MIR033 | **run** H-19 (`return (s)`), H-17 |
| binder admits, HIR rejects | HIR058, HIR051, HIR054 (exit 2) | **run** H-15, H-21 |
| HIR declares `Owned` for a `take` source, MIR infers a borrow | MIR062 | **run** H-14 |
| HIR and MIR relation inference differ | MIR062, MIR061 | **run** H-18; read (coverage, `await for`) |
| a `take`-sourced generic signature | MIR027 `BoundaryAuthorityMismatch` | **run** H-14 |
| both layers miss the form | wrong exit code | **run** H-01 to H-12 |
| source vs source-free (`.bki`) | different verdicts | **run** H-07; H-01, H-04, H-05, H-06, H-08, H-10 fail the same way in both |

### 4.3 Fail-open catch-alls in fact producers

The arms were classified by reading. SAFE means unreachable by construction,
failing closed (an error or invariant), or conservative (more loans, more
accesses, a larger place). SUSPECT means the arm returns "no loan", "no
access" or an empty result for a form that can carry or create a borrow.

Counts (plain `| _ ->` plus guarded `| _ when`): MB 249 + 11, BodyBinding
248 + 25, MFV 120, HR 59 + 2, MRI 56 + 3, MirFacts 57, FS 43, BR 32, BF 26,
CB 20. The fact-producer arms reviewed and their verdicts:

| Producer | SAFE (reasons) | SUSPECT arms (file:line, form) | Run evidence |
| --- | --- | --- | --- |
| Loan issue, `MB.collectLoans`, `compilerKnownLoan`, `valueBoundaryAt` | about 45 (kind chosen by type; un-narrowed source; None leading to MIR061 at 3088; handled by another branch) | 1259 `compilerKnownLoan` None: `MirScopeSpawn`, `MirScratchAllocator`, `MirPointerTake`; 1181/800 no resolved call: `MirAwait(MirCall …)`, `MirInvokeSuccess` after `MirTryResult`; 2098/2102 fallback: `MirErasedPack` of a span iterator, packed thunks; 2555, 2576: thunks inside wrappers; 3129: `SmallListAdd`/`BoxCreate` elements get no forwarded loans | H-11 (1907 arm order, not a wildcard); `await` was caught by the suspension check (a borrowing call through `await` gives SEM349), so 1181/2098 were not confirmed |
| Forwarding and recovery, `MB.forwardLoans`, `recoverBorrowValues`, `storesReaching` | about 60 | 5267 with 5227: `var` carriers; 1470: a store containing a callable call is not a definition; 407/415: affine facts kept across a closure's `change` capture; 5449/3169: calls inside `MirAwait` or callable arguments; 708-714, 726: interface calls without an exact conformance; 2038: invoked environments of non-local targets; 5393; 5562-5566: structurally equal calls merged | H-02 (5227), H-09 (407/415) |
| Access generation, `MB.solveAccesses` and changed-roots helpers | 36 (precision features switched off; defaults) | 262, 300: a Change through a pack or view read, or an unknown callee, keeps facts; 4346: cleanup actions are not loan uses; 4444: a Take capture into a structured child is only a read; 4492/4562: a summary path that cannot be projected is dropped; 4620: retained-callback captures that are not passes; 4723: a non-affine root index reads nothing; 4804: `values` skips `MirCallableCall` arguments, `MirAwait`, `MirStructuredCallbackScope`, `MirAtomicOperation`; 4864: `MirCallableInvoke` arguments; 4892: `RetireLocal`, cleanup instructions; 4566: the stable-receiver case drops the receiver write | H-08 (4804, 4864) |
| Relation inference, HR `inferRelations` | 38 (lookups, fail-closed `None`, patterns without bindings) | 828/447: `independent` for views of callee locals and raw-pointer reads; 1010, 1020, 1218, 1415: `HirAwaitFor`; 782: types outside the relation set (type parameters); 396, 917: `await`, `attempt`, `is` results unresolved | H-10 (782) |
| Relation inference, MRI | about 40 | 564: an owned value has no relation (same as HR 828) | — |
| Export checks, MB `verifyBoundaryExports` | about 30 | 3502: results with only InvalidatedBy/RetainedUntil/GenerationBound are never compared with a same-call Change; 3873: a call without a borrow source is "not local"; 3907: a borrow-capable local without an immutable initializer is "not local" (contradicts 3826-3828) | — |
| Access summary, FS `inferAccessSummary` | 6 | 887: `ViewRead`-wrapped and packed places; 991, 993-997: Pass/Take operands that are not places are not walked | H-06 |
| Receiver changes, BF `changedReceiver` 41 | reads and atomics | pointer-unary operations with `RetiresLocal` (unsafe only) | — |
| Capture demands, CB | Break/Continue arms | 415: element targets captured by Look; 493: `StructuredCallbackScope` operands; 658: remapping of `GetDisjointMutChecked`; 1255, 1302, 1417: defers do not capture callable calls, thunks, atomics, List mutators or `await` operands | H-15 |
| HIR borrowed pattern facts, `HirBorrowedFacts.fs` | all 7 (29, 35, 68, 78, 97, 109, 147) | — | — |

Every run-confirmed suspect is a P1 or P2 in section 7. The unconfirmed ones
are the first targets of the BORROW-MATRIX-001 generator (section 6) and of
the exhaustive-match rule in BORROW-OWNERS (section 8).

## 5. D3: the split plan

### 5.1 What the code looks like today (read)

`MirBorrow.verifyBoundaryLoans` (`MirBorrow.fs:5778-5996`) already runs one
function through a fixed pipeline, and the stages already talk through typed
records declared at the top of the file (`BorrowCallFacts`,
`BorrowBoundaryFacts`, `BorrowOriginFacts`, `BorrowRecoveryFacts`,
`BorrowStoreGraph`, `BorrowOwnerPathState`, lines 14-158, plus
`BorrowCollectedLoans` and `BorrowAccessFacts`):

1. `indexFunction`, points and CFG edges (5796-5824);
2. `collectAffineFacts` (339-494);
3. initializer-descriptor check and `collectSharedClaims` (5878-5923);
4. `collectLoans` (2366-3149), which calls `recoverBorrowValues` (1702-2106)
   and `compilerKnownLoan` (1184-1286) at every `MirStoreLocal`/`MirSnapshotLocal`;
5. `forwardLoans` (5025-5647), including `conflictingArgumentAuthority` (5373);
6. `verifyBoundaryExports` (3215-4029);
7. `solveAccesses` (4030-5024), which ends in the `Relations` solve
   (`solveBoundaryLoans`, 957-1099).

So the split is mechanical: the records are the module interfaces. The
problem is that four stage functions hold several mechanisms each, as nested
closures over one scope: `solveAccesses` 995 lines (access generation for every
MIR form, callee summaries, reservations, kills, suspension demands, then the
solve), `verifyBoundaryExports` 815 (argument-borrow conflicts, events,
relation re-inference, return authentication, failure payloads),
`collectLoans` 783 (views, three partition forms, borrowing calls, closure
captures, carrier guards, write-token reborrows) and `forwardLoans` 622
(forwarding, closure environments, argument authority, provenance drops). The
wave-3 bugs sat in exactly these nested closures (section 7).

### 5.2 Target modules

One responsibility each, in F# compile order (each depends only on modules
above it). All stay in `src/Buk.Mir/`; `Relations.fs` (the solver engine) and
`MirDisjointness.fs` stay as they are.

| # | Module | Responsibility | Moves from |
| --- | --- | --- | --- |
| 1 | `BorrowModel` | the fact records and IDs above, `RecoveryProblem`, `BoundaryLoanProgram` | `MirBorrow.fs` 1-160, 5735-5776 |
| 2 | `BorrowPlaces` | the one MIR value-to-place extraction and projection owner: `place`, `appendProjections`, `typeAtPlace`, `selectCarrierPath`, `storedViewPaths`, prefix helpers | 495-509, 1101-1382 |
| 3 | `BorrowCalls` | "what does this call borrow and access": `callable`, `callableValue`, `terminatorCall`, `directCall`, `invokedCall`, `resolvedCall`, `effectiveInterfaceRelations`, `borrowsResult`, `ownsResult`, `staticBoundary`, `boundaryPlace`, `valueBoundaryAt`, `unsupportedBoundary`, event kinds | 687-804, 1170-1183, 2107-2365 |
| 4 | `BorrowAffine` | affine index facts and the changed-roots walk they depend on | 162-494 |
| 5 | `BorrowRecovery` | indexing, points, store graphs, reaching stores, stable owners, `recoverBorrowValues`, `expandLoanSources` | 228-254, 510-686, 805-956, 1383-2106 |
| 6 | `BorrowIssue` | loan issue per source form: compiler-known views, partitions (SplitAt, GetDisjointMut, Next), borrowing-call results, closure captures and carrier guards, write-token reborrows | 1184-1300, `collectLoans` 2366-3149 |
| 7 | `BorrowArguments` | one call's arguments: lent-argument change (MIR066), created-borrow conflicts, argument authority | 3380-3548, 5373-5393 |
| 8 | `BorrowForwarding` | forwarding along reaching stores, closure environments, same-authority pairs | `forwardLoans` 5025-5647 (minus 7) |
| 9 | `BorrowExports` | boundary exports: relation re-inference comparison, return authentication (local backing, forged Disjoint, uncovered loans), failure payloads, event export | `verifyBoundaryExports` 3215-4029 (minus 7) |
| 10 | `BorrowAccesses` | access generation per MIR form, callee summaries, kills (overwrite, declaration, scope end), reservations, suspension demands | `solveAccesses` 4030-4953 |
| 11 | `BorrowSolve` | building the `Relations` input and solving; shared claims | 957-1099, 4954-5024, 5648-5734 |
| 12 | `BorrowDiagnostics` | explanations, witness origins, rejection and location | 6067-6239 |
| 13 | `MirBorrow` (facade) | `verifyBoundaryLoans` and `boundaryConflicts` only | 5778-6066 |

`MirRelationInference.fs` stays a separate module but calls `BorrowPlaces`
instead of its own `place` copy (D7, row A5), and `MirFlowVerification`'s
argument-authority check (MIR033) calls `BorrowArguments` (section 9).

### 5.3 The function-size ceiling: 150 lines

Every top-level function in the thirteen modules is at most 150 lines,
counting its nested functions; a nested function is at most 60 lines. Why 150:

- The functions of `MirBorrow.fs` that each own one mechanism already fit:
  `compilerKnownLoan` 76, `valueBoundaryAt` 122, `graphFor` 132,
  `solveBoundaryLoans` 143, `collectAffineFacts` 155 lines. The four that do
  not (622-995 lines) each hold four to eight mechanisms.
- A reviewer tracing one mechanism against its D1 row needs it on about two
  screens; the wave-3 reviews repeatedly found the missed form inside a
  700-line closure.
- 800 lines, the ceiling BINDER-SPLIT-001 sets for the binder, would leave
  `forwardLoans` and `collectLoans` whole.

The ceiling applies to fact producers and the solver input. Measured with the
same line counter as section 2 (`fsoutline`: extent to the next definition at
the same indentation, trailing blank and comment lines excluded). The gate
that keeps it is an architecture test (section 10.5).

### 5.4 Mechanical steps

Every step is a pure move: no logic, message or ordering change. Each is
proven by identical verdicts: the same diagnostic IDs, positions, messages and
related spans on the whole corpus and on the D4 matrix sample, the same exit
codes of the native subset, and the same `bukc explain borrow` output on the
memory-safety corpus. Step 0 records that baseline as a checked-in verdict
snapshot (BORROW-MATRIX-001 delivers the command), so every later step compares
against it.

| Step | Change | Size | Part |
| --- | --- | --- | --- |
| S0 | Verdict snapshot of corpus + matrix sample + `explain borrow` (from BORROW-MATRIX-001) | small | prerequisite |
| S1 | Move the records to `BorrowModel`, add `status/compiler-architecture.json` rows and the fsproj order | small | A |
| S2 | Extract `BorrowPlaces` | small | A |
| S3 | Extract `BorrowCalls` | small | A |
| S4 | Extract `BorrowAffine` | small | A |
| S5 | Extract `BorrowRecovery` (`recoverBorrowValues` 403 lines is split into its nine ordered recovery arms, 1891-2102, each a function) | medium | A |
| S6 | Extract `BorrowDiagnostics` | small | A |
| S7 | Split `collectLoans` into `BorrowIssue`: one function per source form, dispatched by one match over the stored value | medium | B |
| S8 | Split `forwardLoans` into `BorrowForwarding` and `BorrowArguments` (with `verifyBoundaryExports`' argument part, 3380-3548) | medium | B |
| S9 | Split the rest of `verifyBoundaryExports` into `BorrowExports`, and build `fieldNames`/`caseDefinitions` once (section 5.7) | medium | C |
| S10 | Split `solveAccesses` into `BorrowAccesses` (one function per access family) and `BorrowSolve` | large | C |
| S11 | Facade only in `MirBorrow`; size-ceiling architecture test on; ledger and `compiler/borrow-solver.md` module map | small | C |

Parts A, B and C are three landings of BORROW-SPLIT-001 (one worktree each,
in order, never in parallel with each other or with any slice that edits these
files).

### 5.5 Where `BodyBinding.prepareDefinition`'s borrow-relevant parts go

`prepareDefinition` spans `BodyBinding.fs` 37-10423 (`prepareOrdinary`
165-10391). BINDER-SPLIT-001 owns splitting the binder as a whole; the borrow
program only decides where each borrow concern ends up. Ranges are from the
binder map (read):

| Concern | Lines (approx.) | Destination |
| --- | --- | --- |
| Argument authority, SEM125 (`nestedPassedPlaces` 936, `bindArgumentsWithConstraints` 3231, `bindAll` 3509; `ArgumentBinding.conflictAt` 357) | 936-964, 3231-3586, 7117-7200 | MIR (`BorrowArguments`) becomes the one owner (BORROW-OWNERS-002); the binder keeps argument binding only |
| OD2b shared downgrade (`sharedDowngrade` 1404, `sharedContainer` 1426, 20+ call sites) | 872-875, 1391-1448 and uses | a MIR place fact (BORROW-OWNERS-003); the binder check is deleted once MIR reports the located SEM202 |
| Access-summary facts consumed at calls (`FunctionSummaries.inferAccessSummary`) | `FunctionSummaries.fs` 836-1107 | derived from MIR access generation (BORROW-OWNERS-001) |
| Place mutation and binding mutability (`bindPlace` 2606, Assignment 9462, FieldAssignment 9582) | 2606-2709, 9462-9767 | stays in the binder (name and mutability of bindings, SEM024/SEM122); the element-write authority part follows OD2b above |
| Move, retire, availability (SEM117, `BodyState`) | 1369-1480, 5270-5712, 8611-9017 | stays in the binder: availability drives binding decisions (retire on transfer, Copy demands); MIR032 remains the agreement check |
| Closures and captures (`bindRepeatedCallback` 1978, `inferCaptures` 2221) | 1978-2400 | stays in the binder (the environment type is allocated at 2364); one capture-demand walker for closures and defers (BORROW-OWNERS-004) |
| Patterns, match, `is` | 1497-1873, 8195-8825 | stays (types, cases, cleanup) |
| Loops (`finishLoop`, While 10101, Loop 10176) | 10015-10216 | stays |
| `use`, `defer`, exits | 9141-9869, 10223-10312 | stays; the capture part joins BORROW-OWNERS-004 |
| Panic edge (`panicEdgeDiagnostics` 1572) | 1548-1627, 2724-2751 | stays as a user check, but reads the one may-panic definition (BORROW-OWNERS-006, with VERIFY-CONSOLIDATE-001 item 4) |
| Relation and callable contracts (SEM357, SEM354, adoption) | 857-923, 1221-1276, 7441-7460 | stays: coercion and adoption are type-level; the classifier is the shared `BorrowClassifier` |

### 5.6 Which checks move to MIR, and which stay in the binder

Move to MIR (each gets one MIR producer and one located user diagnostic):
- **argument authority (SEM125)**: four implementations today (binder
  `ArgumentBinding.conflictAt`, HIR027 at `HirOwnershipVerification.fs:498-554`,
  MIR033 at `MirFlowVerification.fs:382-475`, MIR066 at `MirBorrow.fs:3448-3548`).
  All four miss closure-literal captures (H-05), and only the binder counts a
  Look write token as exclusive (`f(w, w)`, D7 row A4). MIR sees every created
  borrow, including captures, after lowering.
- **OD2b downgrade**: binder-only today; HIR admits writes through any token
  (`compiler/borrow-solver.md` "Verification firewall"). As a MIR place fact
  (a token loaded through a Look-derived path) it also covers capsule bodies.
- **access-summary inference**: the binder's walk misses nested passes and
  element passes (H-06); MIR already generates every access for its own solve,
  so the summary becomes the projection of those accesses on parameter roots,
  and SEM201 compares the stated ceiling with it.
- **relation-summary inference**: HIR `inferRelations` (published to `.bki`)
  and MIR `inferWithWork`/`inferMaterializedRelationsWithWork` are two
  algorithms (D2, fact 4). MIR is the one producer, and SEM358 moves with it.

Stay in the binder, because binding needs them before MIR exists: capture-mode
inference (closure environment types), binding mutability, availability and
Copy demands, EL1 readings at declarations and coercions (SEM355, SEM357, RE6
adoption; the reading owner is shared), GC4's SEM207 on generic places (type
facts), and pattern binding. Each of these keeps MIR (or HIR) as an agreement
check that shares the binder's definition rather than re-deriving it.

### 5.7 The rank-1 performance fix inside the split

`verifyBoundaryExports` builds `fieldNames` (3279-3284) and `caseDefinitions`
(3286-3291) over every type definition on every call, and `inferWithWork`
rebuilds the same maps plus two `borrowReachableTypes` passes (`MirRelationInference.fs`
32-36, 90-108) per call. `verifyBoundaryLoans` runs per function in each of the
five MIR verifications (plus `boundaryConflicts` for `explain`), so the maps
are built at least 5·F times over T types: the n^2.1 term of
`compile-scale-2026-09-26.md` rank 1. `BoundaryLoanProgram` is already built
once per program and already hoists `ViewTypes` and `BorrowTypes`
(5759-5761). The fix adds `FieldNames` and `CaseDefinitions` there, passes a
precomputed catalog to `inferWithWork`, and charges the work once. It lands in
step S9, because S9 moves exactly this code; it must be verdict-identical, and
the slice measures it with `pwsh ./tools/buk.ps1 scale` (interleaved base and
candidate, scratch caches). Ranks 3 and 8 touch `MirRelationInference` and
per-function Map building in files the split also moves; they stay in
WARM-BUILD-002 and run after part C, not inside the split (they change data
structures, not just placement). Rank 2 (loan certificates) is
VERIFY-CONSOLIDATE-001 item 1 and needs the split's module boundaries first.

## 6. D4: the test program

The audit built a working prototype of this program in its scratch directory:
a seeded generator for four of the dimensions below, a verdict model, a
classifier, a two-package source-free runner and a pairwise selector. Its
287-case run found H-01 and H-04 in 26 cells, H-14 and H-15 in 13 cells and
H-25/H-26, so the design below is sized from measurements, not guesses.

### 6.1 Dimensions

| Dimension | Values | Count |
| --- | --- | --- |
| C: creation form | `AsSpan`, `AsMutableSpan`, shared slice, exclusive slice `(change s)[a..b]`, `SplitAtMut` half, `GetDisjointMut` item, `MutableSpan` iterator item, `GetMutChecked`, `Box.Get`/`GetMut`, borrowing function (inferred relation), method on `self`, `change self` method, `change`-parameter function, interface slot, generic interface dispatch, `take` identity, closure result, generic callable result, callable-value result, awaited borrowing call | 20 |
| K: carrier | direct, `let` alias, `var` alias, struct field, `Option` payload, tuple, fixed array, identity function, `take` identity, generic `take` identity, closure capture, `var` assigned in a branch, loop-carried `var`, `catch` join, `match` join | 15 |
| W: access to the source | element write, field write, read, `change` call, `change self` method, callable-value `change` call, interface `change` call, method changing another field, whole assignment, `take`, container growth (`List.Add`), scope end of the source, `return` escape, `fail` escape, access to another place (control) | 15 |
| X: context of the access | straight line, `if`, `while`, `for`, `loop`/`break`, `match` arm, `catch` handler, closure body, `defer`, generic body, after `await`, `is`-guarded branch | 12 |
| U: use of the carrier | after the access, before it (control) | 2 |
| B: boundary of the creating or accessing function | same function, helper function, generic helper, library through `.bki` | 4 |

The full product is 20 × 15 × 15 × 12 × 2 × 4 = 432,000 programs; about half
are ill-formed combinations the generator skips (for example a `take` access in
a loop, a `match`-arm access that is not an expression), so about 200,000
remain. That is the nightly ceiling, not the working set.

### 6.2 The generator

`tools/generate-borrow-matrix.ps1`, modelled on `tools/generate-scale.ps1`: a
pure function of `-Seed` and `-Selection`, writing corpus-format files under a
scratch output directory, never into `tests/`. Each dimension value is a
fragment with typed holes (the source place, the view type, the loan kind),
and a combination is emitted only when every fragment's preconditions hold.
Selections:
- `pairs`: a greedy all-pairs covering array over C, K, W, X, U (the prototype
  needed 68 programs for 11 × 9 × 8 × 6 × 2 values; the full dimensions need
  about 330);
- `triples`: the full C × K × W product with the other dimensions chosen pairwise (4,500);
- `slice:<dim>=<value>`: every combination with one value fixed (for a
  fix's own acceptance run);
- `full`.

Each file carries its coordinates (`// matrix: C=… K=… W=… X=… U=… B=…`) and
its expected outcome from the model (6.3). Boundary B=library emits a
two-package case (the corpus runner's package-case form with a sibling
library, as the audit's source-free runner did).

### 6.3 Oracles

1. **Verdict, from D1.** The model gives the loan kind of C and the loan's
   place, the access kind and place of W, and whether the carrier is used after
   the access (U). Reject exactly when an exclusive loan meets any overlapping
   access, or a shared loan meets an overlapping write, move, invalidation or
   scope end, and the carrier is used afterwards (BR-50, BR-40). Cells whose
   verdict depends on a precision feature (disjoint fields under a
   place-sensitive summary, disjoint ranges) accept either verdict (the
   prototype's `either:` class). The expected diagnostic is the D1 row's ID
   (SEM202, SEM125, SEM351, SEM349).
2. **Exit code, for accepted programs.** Every generated program starts from
   known bytes (42), writes known bytes (7) at known indices and returns the
   byte read through the carrier. The model evaluates the same straight-line
   program, so an accepted program that exits differently is wrong code, even
   where the verdict oracle was satisfied. (The prototype's `accept:N`.)
3. **Metamorphic equivalences.** Each of these rewrites keeps the verdict and
   the exit code:
   - bind a temporary to a `let`, or inline a `let` used once (H-05 fails this);
   - reorder two independent arguments (H-05 fails this);
   - wrap statements in a block;
   - move the access into a closure invoked immediately;
   - route a value through a generic identity or wrapper (H-10, H-14 fail this);
   - split the function at the access into a helper with the same parameters;
   - move the helper into a library (`.bki`) (H-07 fails this);
   - parenthesize an operand (H-19 fails this).
   The runner generates each program's rewrites and compares verdicts.
4. **Source versus source-free.** Every B=helper case is also emitted with the
   helper in a library; the two verdicts must be equal.
5. **No internal error, ever.** Exit code 2 or 5, or `internal compiler error`
   or `infrastructure:` text, fails the case whatever its expectation (DG1).

### 6.4 The fuzzing layer

Beyond the matrix, a grammar-aware mutator over the existing corpus (the 261
memory-safety, relation, view and panic-edge cases and the generated cases):
- swap two statements; move a use of a view after a later write; duplicate a
  use;
- replace `AsSpan` with `AsMutableSpan`, a direct call with a callable-value,
  interface or generic call, `let` with `var`;
- wrap a statement in `if`, `while`, a closure or a `catch` handler;
- add or remove a `take`/`change` marker where the parameter mode allows it.

Oracles: oracle 5 for every mutant; oracles 3 and 4 for the rewrites that
preserve meaning. Mutants that change meaning have no expected verdict; they
only hunt internal errors and differences between source and source-free.
This belongs to FUZZ-001 (lane H), which should take the mutator as its first
target.

### 6.5 The cost budget, measured

Measured on this machine (12 hardware threads, other work running; the
numbers are for sizing, not a benchmark):

| Route | Per case |
| --- | --- |
| `bukc` process start (`bukc help`) | 0.15 s |
| authority grant (`bukc authority grant`) | 0.52 s |
| check only (`bukc emit mir`) | 3.11 s |
| `bukc facts borrow` | 3.33 s |
| full native build | 3.13 s |
| build, grant and run, sequential (89 cases in 5 min 3 s; 287 in 20 min 57 s with a second job beside it) | 3.4-4.4 s |
| in-process corpus case (S3 TRX of MEMORY-SAFETY-002, 721 cases, 12 threads) | median 0.73 s, mean 0.85 s of thread time; memory-safety cases median 0.79 s |

Two consequences. From the command line, check-only is not cheaper than a
native build for these small programs: the fixed floor (JIT, Std.Kernel's
public-index re-verification) dominates, which matches ranks 4 and 10 of the
compile-scale assessment. In-process, as the corpus runner does it, a case
costs under a second of thread time, and the suite runs 12 in parallel.

Budget, with in-process check-only verdict cases at about 0.8 s of thread time
and native cases at about 1.5 s:

| Where | What | Cases | Thread time | Wall at 12 threads |
| --- | --- | --- | --- | --- |
| S3 (every landing) | the pairwise set (fixed), plus a rotating slice of 100 chosen by the base commit (deterministic and reproducible) | about 430 check-only + 40 native | about 7 min | about 40 s |
| nightly | the full C × K × W product (4,500, with X, U and B chosen pairwise), the eight metamorphic rewrites of the pairwise set (about 2,600) and source-free twins (about 330) | about 7,500 check-only + 400 native | about 1.8 h | about 10 min |
| weekly or on demand | `full` over the admissible combinations | about 200,000 | about 44 h | about 3.7 h |
| fix acceptance | `slice:` runs for the dimension a fix touches | 200-2,000 | minutes | minutes |

The S3 cost is about 7% of today's ten-minute S3 wall time. The native subset
is chosen so that every creation form and every carrier appears in an accepted
program whose exit code the model predicts.

### 6.6 Coverage of today's tests against D1

Counted by searching the corpus and the F# tests for each rule (section 3
lists up to four tests per rule and the index names them). Today's borrow
tests: 180 memory-safety corpus cases (110 fail, 69 run, 1 check), 47 relation
cases, 25 view cases, and about 400 F# tests in the files of section 3.10.
- **No test at all:** BR-16 (a `take`n view keeps its loans), BR-37 (a deferred
  action's use of a view), BR-82 (write tokens under a Copy bound), BR-83
  (element writes through views, not implemented). BR-05 has one solver
  assertion and BR-74 no hostile `.bki` test.
- **One polarity only:** rejections only for BR-02, BR-05, BR-74, BR-81;
  acceptances only for BR-61 and BR-77.
- **No source-free test:** BR-01 to BR-07, 12, 16, 18, 33, 35-37, 41, 43, 44,
  46, 51, 60, 61, 68, 71, 82, 83, 85-87, 91, 93 (the corpus runner has no
  source-free mode; every source-free test is an F# test).
- **No native-run evidence:** BR-02, 04, 05, 16, 36, 37, 74, 81, 82, 83.
- **No corpus case:** BR-04, 05, 06, 73, 74, 76, and the forms exclusive
  subslice, `GetDisjointMut`, ItemRelation iterators, Box/Shared views and
  `defer`.
- `BorrowRelationNativeTests` ``boundary return loans import into MIR NLL`` is
  one test of about 1,140 lines with dozens of sub-cases; one failure there
  reports as one test.

Each hole of section 7 sits in one of these gaps or in a form no test
combines with the conflicting access (H-01 had corpus cases for the
straight-line shape only).

## 7. D5: the hole list

Every entry below was compiled and, when accepted, run on this machine with
the audit worktree's Release build (`076f5c1b` compiler, no code change since):
`bukc build` into a scratch package whose Std dependencies were copied to the
scratch directory, then the executable. "Exit" is the process exit code.
Expected results come from the D1 rows. Severity: **P1** wrong code (accepted,
and the program observes what the rule forbids, or reads freed memory), **P2**
internal error (exit 2 or 5) on a valid or invalid program, **P3** a valid
program rejected, or a misleading diagnostic. Where an entry lists several
probes, the first is the minimal one shown and the rest are respellings run
the same way. "Owner" is the suspected owning code, from reading (section 4);
none of the fixes was attempted.

The probes live only in the scratch directory, as the brief requires. The
programs of section 7.2 are complete once the two shared helpers they call are
added (they are not repeated in each block):
`func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }`
and the same `ReadX` over `MutableSpan[u8]`. The tables of sections 7.3 and
7.4 give complete functions or fragments; a fragment is marked and says what
to add.

### 7.1 Summary

| ID | Hole | Sev. | Probes run | Owning spec |
| --- | --- | --- | --- | --- |
| H-01 | A split half does not keep its source borrowed | P1 | 1 known + 16 | SPLIT-SOURCE-WRITE-001 (extend) |
| H-02 | A `var` alias of a split half carries no loan | P1 | 2 | SPLIT-SOURCE-WRITE-001 (extend) |
| H-03 | Nested-loop declaration kill ends a live loan | P1 | 1 | DECLARATION-KILL-001 (new) |
| H-04 | A view passed by `take` and returned loses its loans | P1 | 1 known + 20 | TAKE-VIEW-RETURN-LOAN-001 (extend) |
| H-05 | A closure literal argument is not a created borrow (SEM125) | P1 | 3 + 2 metamorphic | ARGUMENT-CLOSURE-LOAN-001 (new) |
| H-06 | Access summaries miss nested and element passes | P1 | 6 | CALL-ACCESS-001 (new) |
| H-07 | An empty imported access summary is trusted as "no access" | P1 | 2 (source vs `.bki`) | CALL-ACCESS-001 (new) |
| H-08 | Calls through callable values apply no Change/Take access | P1 | 4 | CALL-ACCESS-001 (new) |
| H-09 | Affine index facts go stale | P1 | 3 | AFFINE-INDEX-FACT-001 (new) |
| H-10 | A generic callable's result is read as independent | P1 | 4 | GENERIC-CALLABLE-RESULT-001 (new) |
| H-11 | An exclusive subslice is not a reborrow | P1 | 2 | SPLIT-SOURCE-WRITE-001 (extend) |
| H-12 | `take p with {…}` transfers a Look parameter | P1 | 2 | LOOK-TRANSFER-WITH-001 (new) |
| H-13 | A view struct may hold MustDrop elements in a fixed array | P1 (static) | 1 | BORROW-OWNERS-005 (Copy/MustDrop definitions) |
| H-14 | A generic `take` identity of a shared view: internal error | P2 | 13 | TAKE-VIEW-RETURN-LOAN-001 (extend) |
| H-15 | A closure writing an element: HIR058; a defer calling a callable local: HIR051 | P2 | 8 | BORROW-OWNERS-004 (new) |
| H-16 | A `defer` writing a `change` parameter: MIR048 | P2 | 1 | BORROW-OWNERS-004 (new) |
| H-17 | `requires T: Copy` admits write tokens (MIR032/MIR061) | P2 | 2 | BORROW-OWNERS-005 |
| H-18 | A counted `var` makes relation inference fail (MIR062) | P2 | 1 | RELATION-INFER-REASSIGN-001 (extend) |
| H-19 | `return (s)` of a Look token: MIR032 | P2 | 1 | VIEW-TOKEN-EDGE-001 (extend) |
| H-20 | Generic callable routes: MIR062, MIR061 | P2 | 2 | GENERIC-CALLABLE-RESULT-001 (new) |
| H-21 | A Copy-bounded `for` over a span: HIR054 | P2 | 1 | COPY-BOUND-VIEW-READ-001 (extend) |
| H-22 | One conflict reported as 2 to 25 SEM202s | P3 | many | DIAG-003 (extend) |
| H-23 | SEM202 located at the function header | P3 | 1 | DIAG-003 (extend) |
| H-24 | `~x` counted as a Panic edge (false SEM170) | P3 | 1 | BORROW-OWNERS-006 |
| H-25 | An exclusive view of one field conflicts with a method that changes another | P3 | 4 | BORROW-OWNERS-001 |
| H-26 | A taken exclusive call result is reported as escaping (false SEM351) | P3 | 3 | TAKE-VIEW-RETURN-LOAN-001 (extend) |

Totals: **13 P1**, **8 P2**, **5 P3** holes, from 213 hand-written
probes, 18 source-free probes and the 287-case matrix of section 6 (236 as
expected, 26 wrong code, 13 internal errors, 10 false rejections of which 5
were the model's own error: a `let` holder of a `MutableSpan` is a correct
shared downgrade, and a closure capture of the whole receiver is a correct
conflict). Eleven of the thirteen P1 holes are new: nine go to seven new specs
(six bug specs and BORROW-OWNERS-005), and H-02 and H-11 extend
SPLIT-SOURCE-WRITE-001 (section 8).

### 7.2 P1: wrong code

**H-01. A split half does not keep its source borrowed.** Known base: the
SPLIT-SOURCE-WRITE-001 repro exits 9. New respellings:

```buk
module Main;
func Poke(change b: [u8; 4]) { b[0] = 7; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    var v = a.AsMutableSpan();
    let (h, t) = v.SplitAtMut(2);
    Poke(change a);
    let item: u8 = match h.GetChecked(0) { .None => 9, .Some(value) => value, };
    return i32.From(item) + i32.Truncate(t.Count()) - 2;
}
```

Observed: builds, exits 7 (the callee's write is visible through `h`).
Expected: SEM202 at `Poke(change a)`. Also exit 7 or 14: the write inside a
`while` loop, the half stored in a struct, a write between `AsMutableSpan`
and the split (`var s = a.AsMutableSpan(); a[0] = 7; let (h, t) = s.SplitAtMut(2);`,
exit 7 although `s` is live across the write), and in the matrix every access
kind on the half: write, read, `change` call, method, whole assignment, `take`,
through an alias, a closure, `Option`, an identity function and a generic.
Owner: `MirBorrow.collectLoans` 2592-2948, in particular 2628-2633, 2762-2767
and 2864-2869, which delete the source's loans and issue the children only at
the partition point. `GetDisjointMut` and `MutableSpan` iterator items are
correctly rejected (SEM202).

**H-02. A `var` alias of a split half carries no loan.**

```buk
module Main;
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    var s = a.AsMutableSpan();
    let (h, t) = s.SplitAtMut(2);
    var both = h;
    a[0] = 7;
    return i32.From(ReadX(both)) + i32.Truncate(t.Count()) - 2;
}
```

Observed: exit 7. Expected: SEM202 at `a[0] = 7`. Owner: `forwardLoans`
5226-5227 forwards into a `var` carrier only for view structs and unions, and
a recovered partition issues nothing (2596-2597). The same shape over a
callable-call view is rejected.

**H-03. The cyclic-redeclaration kill ends a loan that is still live.**

```buk
module Main;
import Std.Kernel.{Option};
export func Main(): i32
{
    var data: [u8; 4] = [42; 4];
    var saved: Option[MutableSpan[u8]] = .None;
    var i: usize = 0;
    while i < 2
    {
        var j: usize = 0;
        while j < 2
        {
            if i == 0 and j == 0
            {
                var cur = data.AsMutableSpan();
                let (h, t) = cur.SplitAtMut(1);
                saved = .Some(h);
            }
            else
            {
                data[0] = 7;
            }
            j = j + 1;
        }
        i = i + 1;
    }
    return match saved { .None => 1, .Some(h) => i32.From(ReadX(h)), };
}
```

Observed: exit 7. Expected: SEM202 at `data[0] = 7`. Owner: the declaration
kill (`solveAccesses` 4356-4398) requires only some dominating cyclic
declaration per carrier root, weaker than the rule in
`compiler/borrow-solver.md` ("every carrier root … redeclared on that cycle").

**H-04. A view passed by `take` and returned loses its loans.** Known base
(TAKE-VIEW-RETURN-LOAN-001, inline form) exits 7. New respellings, all exit 7:
the statement form, a generic identity, a struct wrapper, both through a
library (`.bki`), and in the matrix 14 cells (every access kind, alias,
closure, `Option`).

```buk
module Main;
func PassG[T](take x: T): T { return x; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let p = PassG(take a.AsMutableSpan());
    a[0] = 7;
    let item: u8 = match p.GetChecked(0) { .None => 9, .Some(value) => value, };
    return i32.From(item);
}
```

The same mechanism lets a view of a local escape:
`func Make(): MutableSpan[u8] { var local: [u8; 4] = [42; 4]; return PassG(take local.AsMutableSpan()); }`
builds and runs (a dangling view; exit 42 only because `Count` lives in the
descriptor). Expected: SEM202, and SEM351 for the escape. Owner: the
`take`-argument route in `collectLoans`/`forwardLoans` and relation inference
(a `take` parameter cannot be a relation source, RE4), so nothing carries the
argument's loans to the result. This is a rule gap as well as a code gap: see
proposed decision BA1.

**H-05. A closure literal argument is not a created borrow.**

```buk
module Main;
func Run(change x: [u8; 4], f: scoped func(): u8): u8
{
    x[0] = 7;
    return f();
}
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let n = Run(change a, || match a.GetChecked(0) { .None => 9, .Some(v) => v, });
    return i32.From(n);
}
```

Observed: exit 7 (the closure observes the write made through the exclusive
`x`); the same from a library. Expected: SEM125 (borrow-solver.md, "One
call's arguments"). Metamorphic evidence: binding the closure to a `let` first
(`let f: scoped func(): u8 = || …; Run(change a, f)`) gives SEM202, and
`Run(|| …, a.AsMutableSpan())` gives SEM202 while
`Run(a.AsMutableSpan(), || …)` is accepted: argument order and a `let` change
the verdict. Owner: all four argument-authority checks (binder
`ArgumentBinding.conflictAt`, HIR027, MIR033, MIR066 `rejectArgumentBorrows`
3448-3548) treat only views and borrowing-call results as created borrows.

**H-06. Access summaries miss nested and element passes.**

```buk
module Main;
func Inner(change x: [u8; 4]): i32 { x[0] = 7; return 0; }
func Outer(n: i32): i32 { return n; }
func F(change p: [u8; 4]): i32 { let k = p[1]; return Outer(Inner(change p)) + i32.From(k) - 42; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let v = a.AsSpan();
    let z = F(change a);
    return i32.From(ReadS(v)) + z;
}
```

Observed: exit 7. Expected: SEM202 at `F(change a)`. Also exit 7: a nested
`change`-self method call (`Outer(p.Poke())`), `Bump(change arr[0])` in the
callee, the same inside a conformance member, a caller in a loop, and through
a library. Owner: `FunctionSummaries.inferAccessSummary` (does not recurse into
a Pass or Take operand that is not a place, 991-997, and drops
`ViewRead`-wrapped places, 887), with `MirBorrow.solveAccesses` 4541-4562,
which uses a non-empty summary instead of the argument's Change access. This
is ACCESS-SUMMARY-COMPLETE-001's gap in a form it did not cover (the `let k =
p[1]` read makes the summary non-empty).

**H-07. An empty imported summary is trusted as "no access".** With
`F(change p: [u8; 4]): i32 { return Outer(Inner(change p)); }`, the program
above is rejected (SEM202) when `F` is in the same package and accepted
(exit 7) when `F` comes from a library. Owner: `MirBorrow.callable` 748-753
uses an imported ordinary function's summary even when it is empty, while a
local empty summary falls back to the parameter modes (728-741).

**H-08. Calls through callable values apply no Change or Take access.**

```buk
module Main;
import Std.Kernel.{Rejected};
func Grow(change l: List[u8]) { l.Add(7) catch { _ => trap, }; }
export func Main(in storage: Allocator): i32
{
    var list = List[u8].Create(1) catch { _ => trap, };
    list.AddReserved(42);
    let g: func(change l: List[u8]) = Grow;
    let v = list.AsSpan();
    g(change list);
    return i32.From(ReadS(v));
}
```

Observed: exit 42 after the list reallocated (a read of freed memory that
happens to still hold 42). Expected: SEM202 at `g(change list)`. Also: a
closure literal `|l| l.Add(7) …`, a callable parameter called inside a helper
that holds its own view, and the library form. Owner: `solveAccesses`
4795-4864 (MirCallableCall and MirCallableInvoke get reads only; the callable's
summary is computed at 762-784 and never applied) and `values` 3150-3169. A
callable called inside another function is caught only through that
function's summary (the `Apply(Grow, change list)` form is rejected).

**H-09. Affine index facts go stale.**

```buk
module Main;
struct P { X: u8; }
func Bump(change n: usize) { n = n + 1; }
export func Main(): i32
{
    var arr: [P; 4] = [P { X: 42 }; 4];
    var i: usize = 0;
    Bump(change i);
    let a = match arr.GetMutChecked(i) { .Some(s) => s, .None => trap, };
    let b = match arr.GetMutChecked(1) { .Some(s) => s, .None => trap, };
    a.X = 7;
    let seen: u8 = b.X;
    return i32.From(seen);
}
```

Observed: exit 7 (two exclusive `MutView`s of `arr[1]`). Expected: SEM202.
Also exit 7: `GetMutChecked(i + 1)` then `i = i + 1; GetMutChecked(i)`, and `i`
changed through a closure's `change` capture. Owner: `affineValueFor` and
`collectAffineFacts` (`MirBorrow.fs` 187-210, 339-494) read a local with one
MIR store as its initializer and never kill a fact when the index local
changes; `MirDisjointness.proveDistinct` then proves `i` and `1` distinct.

**H-10. A generic callable's result is read as independent.**

```buk
module Main;
func Apply[T](f: func(s: T): T, s: T): T { return f(s); }
func Id(s: Span[u8]): Span[u8] { return s; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let v = Apply(Id, a.AsSpan());
    a[0] = 7;
    return i32.From(ReadS(v));
}
```

Observed: exit 7. Expected: SEM202. Also exit 7:
`func Call[T](f: scoped func(): T): T { return f(); }` with `Call(|| a.AsSpan())`,
the same in a loop, and `Apply` from a library. Owner: EL1 reads a callable
whose result is a type parameter as independent because `isParameter` is
`fun _ -> false` outside the body binder (`HirModel.fs:465`,
`MirParameterPassing.fs:90`, `DeclarationCompletion.fs:2458`), and HIR's
relation-type set excludes type parameters (`HirRelations.fs:782`), so the
template infers an empty summary that its applications inherit.

**H-11. An exclusive subslice is not a reborrow.**

```buk
module Main;
import Std.Kernel.{Range};
struct P { X: u8; }
export func Main(): i32
{
    var a: [P; 4] = [P { X: 42 }; 4];
    var ms = a.AsMutableSpan();
    let x = (change ms)[0..3];
    let y = (change ms)[1..4];
    let sx = match x.GetMutChecked(1) { .Some(s) => s, .None => trap, };
    let sy = match y.GetMutChecked(0) { .Some(s) => s, .None => trap, };
    sx.X = 7;
    let seen: u8 = sy.X;
    return i32.From(seen);
}
```

Observed: exit 7 (two live exclusive slices alias `a[1]`). Also accepted: an
exclusive slice live while the source span is read. Expected: SEM202. Owner:
`recoverBorrowValues` takes the narrowing arm (1907-1912) before the
compiler-known arm, so `MirMutableSpanSlice` issues no reborrow of its operand
and no creation write (compare 1216-1222 and 4804-4815). An exclusive slice
beside a split half, and a write to the array, are rejected.

**H-12. `take p with {…}` transfers a Look parameter.**

```buk
module Main;
@move_only struct Token { Value: i32; }
func Own(take t: Token): i32 { return t.Value; }
func Steal(t: Token): i32 { return Own(take t with { Value: 1 }); }
export func Main(): i32 { let t = Token { Value: 41 }; let r = Steal(t); return r + t.Value; }
```

Observed: exit 42 (the callee owned a copy of a `@move_only` value that the
caller still uses). With a `@must_drop` handle the same shape builds, so the
owner is discharged twice. Expected: SEM207 ("a Look parameter's ownership is
never transferred", ownership.md). Owner: `StorageBinding.transferOwner`
(reached from `BodyBinding.fs:5339`) and `BodyState.transferStorageLocal` do not
consult `LookParameters`, unlike `ArgumentBinding.fs:218-223`.

**H-13. A view struct may hold MustDrop elements in a fixed array.**
`view struct V { Items: [Handle; 2]; }` with a `@must_drop` `Handle` builds.
Expected: SEM158. Evidence is compile-only: no program constructing such a
value was written, so the runtime effect (a lost or doubled obligation) is not
shown. Owner: `DeclarationCompletion.fs:2984`'s `findDefinition` has no
fixed-array case (D7).

### 7.3 P2: internal errors

| ID | Program (complete, or a marked fragment) | Observed | Expected | Owner |
| --- | --- | --- | --- | --- |
| H-14 | `func IdG[T](take x: T): T { return x; }` and `export func Main(): i32 { let a: [u8; 4] = [42; 4]; let v = IdG(take a.AsSpan()); return i32.Truncate(v.Count()) + 38; }` (valid) | MIR027 `BoundaryAuthorityMismatch` (exit 5); the same for views from methods, interface slots, closures and functions (9 matrix cells, 3 of them valid) | exit 42 | the `take`-parameter relation route of H-04 |
| H-14 | Fragment: `func Pass(take s: Span[u8]): Span[u8] { return s; }` with `Pass(take a.AsSpan())`, then a write and a read; also a local's view returned through `Pass` or a struct wrapper | MIR062 "declared=[Owned] inferred=[SharedBorrow, BackedBy param 0]" | SEM202 or SEM351 | HIR declares `Owned` for a `take` source; MIR infers a borrow |
| H-15 | The body of `Main(): i32`: `var a: [u8; 4] = [42; 4]; var w: scoped func change() = \|\| { a[0] = 7; }; w(); return i32.From(a[0]);` (valid) | HIR058 "invalid fixed-array index result" (exit 2) | exit 7 | `ClosureBinding.captureDemands` 411-415 captures an element write by Look; the explicit `[change a]` list works |
| H-15 | `func Run(): i32 { var count: i32 = 0; var bump: scoped func change() = \|\| { count = count + 1; }; defer { bump(); } return 42; }` called from `Main` (valid) | HIR051 effect ceiling (exit 2) | exit 42 | `deferCaptureModes` 1223-1335 does not capture callable calls (1255, 1302, 1417) |
| H-16 | `func Run(change a: [u8; 4]): i32 { defer { a[0] = 7; } let v = a.AsSpan(); return i32.From(ReadS(v)); }` with `ReadS` and `Main` returning `Run(change a)` over `[42; 4]` (valid) | MIR048 "invalid deferred thunk" (exit 5) | exit 42 | the defer thunk over a `change` parameter; not traced |
| H-17 | `func Dup[T](x: T): T requires T: Copy { return x; }` with `Dup(m)`, `m` a `MutableSpan`; also a `MutView` pair | MIR032 / MIR061 (exit 5) | SEM095 at the call | `DeclarationCompletion.isStructurallyCopy` :3228 treats write tokens as Copy |
| H-18 | `func Tail(change items: MutableSpan[u8]): MutableSpan[u8] { var i: usize = 0; while i < 2 { i = i + 1; } return (change items)[i..]; }` (valid) | MIR062 "inference failed" (exit 5) | exit 43 | `MirRelationInference` 1047-1048 poisons every local stored twice; HIR counts only relation-carrying ones |
| H-19 | `func Dup(s: MutableSpan[u8]): MutableSpan[u8] { return (s); }` | MIR032 (exit 5) | SEM207 (the unparenthesized form gets it) | `PlaceBinding` 27-40 does not look through parentheses |
| H-20 | `func Make(): Span[u8] { let local: [u8; 4] = [42; 4]; return Call(\|\| local.AsSpan()); }` with H-10's `Call`; and `ApplyG[T](f: func(change x: T), change x: T, v: Span[u8])` called with `Grow` | MIR062; MIR061 (exit 5) | SEM351; SEM202 | the generic callable route of H-10 |
| H-21 | `func Sum[T](s: Span[T], zero: T): T requires T: Copy { var last = zero; for x in s { let y: T = x; last = y; } return last; }` (valid) | HIR054 (exit 2) | exit 42 | the empty-bound Copy wrapper (D7), COPY-BOUND-VIEW-READ-001's shape through `for` |

### 7.4 P3: false rejections and misleading diagnostics

| ID | Program | Observed | Expected | Owner |
| --- | --- | --- | --- | --- |
| H-22 | `let v = a.AsSpan(); a[0] = 7;` then a read of `v` | two SEM202 for one conflict (the element write is also reported as an exclusive borrow); 25 for one loop program (`ai04`) | one SEM202 | DIAG-003 (already lists duplicated SEM202 cases) |
| H-23 | a negated-`is` binding's view kept across a loop backedge | SEM202 at the function header ("the borrowed place is changed here") | SEM202 at the loop scope end, naming the binding | the re-initialization store has no source point; MEMORY-SAFETY-003 remainder (pattern-binding ranges) |
| H-24 | `func Keep(take h: Handle, x: u8): i32 { let y = ~x; use kept = take h; … }` | SEM170 at `~x` | builds (BitNot cannot panic) | the binder's panic list (`BodyBinding.fs:2742-2748`) |
| H-25 | `struct B { Bytes: [u8; 4]; Count: u8; func Bump(change self) { self.Count = self.Count + 1; } }`, `let v = b.Bytes.AsMutableSpan(); b.Bump(); ReadX(v)` | SEM202 ("'v' holds an exclusive borrow of 'b'") | builds (the shared form is accepted; access summaries are place-sensitive) | the exclusive loan or the receiver's Change is not narrowed to the summary path |
| H-26 | `let v = IdX(take ExclOf(change b)); return i32.From(ReadX(v));` with `IdX(take s: MutableSpan[u8])` | SEM351 "escapes into storage" | builds | the `take` route of H-04 treats the transferred loan as escaping |

## 8. D6: follow-up specs and their order

### 8.1 New specs (in `roadmap/slices/`)

| Spec | What it owns | Holes / rules |
| --- | --- | --- |
| [BORROW-MATRIX-001](../slices/BORROW-MATRIX-001.md) | the generator, the verdict and exit-code oracles, the metamorphic and source-free twins, the verdict snapshot, nightly and S3 runs | D4; all BR rows |
| [BORROW-SPLIT-001](../slices/BORROW-SPLIT-001.md) | the mechanical split of `MirBorrow.fs` into thirteen modules in three parts, identical verdicts, the size ceiling, the rank-1 compile-time fix | D3 |
| [BORROW-OWNERS-001](../slices/BORROW-OWNERS-001.md) | access and relation summaries produced once, on MIR | BR-34, BR-54, BR-67, BR-68, BR-73; H-25 |
| [BORROW-OWNERS-002](../slices/BORROW-OWNERS-002.md) | one-call argument authority (SEM125) produced once, on MIR | BR-52, BR-60, BR-80 |
| [BORROW-OWNERS-003](../slices/BORROW-OWNERS-003.md) | the OD2b shared downgrade as a MIR place fact, re-derived in HIR | BR-81 |
| [BORROW-OWNERS-004](../slices/BORROW-OWNERS-004.md) | one capture-demand walker for closures and defers | BR-17, BR-18, BR-93; H-15, H-16 |
| [BORROW-OWNERS-005](../slices/BORROW-OWNERS-005.md) | one definition of Copy, MoveOnly, MustDrop and the builtin ownership tables; bounds always explicit | BR-82, BR-89; H-13, H-17 |
| [BORROW-OWNERS-006](../slices/BORROW-OWNERS-006.md) | one may-panic and one cleanup-safety definition | BR-87; H-24 |
| [BORROW-OWNERS-007](../slices/BORROW-OWNERS-007.md) | exhaustive matches in every fact producer and the architecture gates | D2 section 4.3 |
| [CALL-ACCESS-001](../slices/CALL-ACCESS-001.md) | P1: a call applies its callee's whole access (nested and element passes, imported empty summaries, callable-value calls) | H-06, H-07, H-08 |
| [ARGUMENT-CLOSURE-LOAN-001](../slices/ARGUMENT-CLOSURE-LOAN-001.md) | P1: a closure literal argument is a created borrow | H-05 |
| [AFFINE-INDEX-FACT-001](../slices/AFFINE-INDEX-FACT-001.md) | P1: affine index facts stay valid for their index locals | H-09 |
| [GENERIC-CALLABLE-RESULT-001](../slices/GENERIC-CALLABLE-RESULT-001.md) | P1: a generic callable's result keeps its borrows | H-10, H-20 |
| [LOOK-TRANSFER-WITH-001](../slices/LOOK-TRANSFER-WITH-001.md) | P1: `take … with` of borrowed storage is SEM207 | H-12 |
| [DECLARATION-KILL-001](../slices/DECLARATION-KILL-001.md) | P1: the cyclic-redeclaration kill follows its rule | H-03 |

### 8.2 Additions to existing specs

The audit adds these cases to the owning specs' acceptance (each edit is in
this slice):
- **SPLIT-SOURCE-WRITE-001**: H-01's respellings (a `change` call, a loop, a
  struct carrier, a write between the span and the split, and every matrix
  cell), H-02 (`var` alias of a half) and H-11 (exclusive subslices), which
  share the partition and subview recovery code.
- **TAKE-VIEW-RETURN-LOAN-001**: H-04's respellings (generic identity, struct
  wrapper, `.bki`, the local escape through a generic `take`), H-14 (MIR027
  and MIR062 on `take` identities of shared views, some on valid programs) and
  H-26 (false SEM351), and the rule of proposed decision BA1.
- **RELATION-INFER-REASSIGN-001**: H-18 (a counted `var` makes MIR relation
  inference fail).
- **VIEW-TOKEN-EDGE-001**: H-19 (`return (s)` of a Look token).
- **COPY-BOUND-VIEW-READ-001**: H-21 (the same HIR054 through `for`).
- **DIAG-003**: H-22 (duplicate and exploding SEM202) and H-23 (a SEM202 at the
  function header).

### 8.3 Proposed order

The P1 fixes come first (BM1: they do not wait), the test matrix beside them,
then the split, then the owners, then the paused features. Section 10 turns
this into waves:

1. P1 bundles: SPLIT-SOURCE-WRITE-001 with TAKE-VIEW-RETURN-LOAN-001;
   CALL-ACCESS-001 with DECLARATION-KILL-001 and AFFINE-INDEX-FACT-001;
   ARGUMENT-CLOSURE-LOAN-001 with LOOK-TRANSFER-WITH-001 and
   GENERIC-CALLABLE-RESULT-001; COPY-BOUND-VIEW-READ-001 with
   INFER-CALL-ANCHOR-001 (already queued); BORROW-MATRIX-001 part 1.
2. REVIEW-TIERS-001, EDGE-RECLAIM-001, BORROW-MATRIX-001 part 2 (the S3 gate),
   the verdict snapshot.
3. BORROW-SPLIT-001 parts A, B, C, in order; the consolidated performance
   slice's non-borrow ranks may run beside it.
4. BORROW-OWNERS-001 … 007, in three pairs and a closing sweep.
5. MEMORY-SAFETY-003 (VIEW-WRITE-001, VIEW-TOKEN-EDGE-001,
   RELATION-INFER-REASSIGN-001), CALLABLE-IDENTITY-EL1-001 and
   RELATION-ANY-SOURCE-002 resume; VERIFY-CONSOLIDATE-001 (loan certificates)
   follows the owners.

### 8.4 Proposed decisions

Recorded as `proposed` rows in the decision log. BA1 fixes public semantics
(what a relation can say and what `.bki` carries), so it waits for explicit
owner ratification; BA2 to BA4 auto-ratify after 48 hours without objection.

| ID | Gap | Recommended default |
| --- | --- | --- |
| BA1 | No relation can say that a result carries what a `take` argument carried: a `take` parameter cannot be a source (RE4, SEM201), so a callee that returns a taken view has no contract, and HIR declares `Owned` while MIR infers a borrow (H-04, H-14, H-26) | A `take` parameter whose type can carry a borrow is a **transfer source**. The projected atom is the existing `BackedBy(result, [p])` with `p` a `take` parameter; its source spelling is the existing exact atom `backed_by(result, p)`, and the `.SharedFrom`/`.ExclusiveFrom` presentations keep rejecting `take` sources. At a call, every loan the moved argument carried becomes a loan of the result until the result's last use; the argument's place gets no new loan, because the value moved. Body inference records the atom; EL1 reads a bodyless boundary's `take` parameters of borrow-carrying types as transfer sources of every result path of a compatible type. **It amends** RE1 (caller side: a transfer source is moved, not loaned), RE4 (the exact `backed_by` atom accepts a `take` parameter; presentations still reject it) and EL1 (its source set). |
| BA2 | The "one call's arguments" rule lists views and borrowing-call results as created borrows; closure literals are not mentioned (H-05) | A closure literal (or a thunk built inside an argument) is a created borrow of each captured place, with its capture authority (Look shared, Change exclusive). SEM125 applies as for views. |
| BA3 | Nothing limits the size or the wildcard arms of fact producers, which is where wave 3's bugs hid | In the borrow checker's fact producers (the thirteen `Borrow*` modules, `MirRelationInference`, and the summary and capture producers named by BORROW-OWNERS), a top-level function is at most 150 lines including nested functions, a nested function at most 60, and a match over MIR value, instruction or terminator kinds, or over bound expression kinds, is exhaustive (no `_` arm). An architecture test enforces both, with a shrinking allowlist. |
| BA4 | Consolidated semantic predicates can be copied again | One definition per predicate in the D7 table (Copy, MoveOnly, MustDrop, builtin ownership tables, may-panic, cleanup safety, place prefix and overlap): an architecture test rejects new local definitions of those shapes and Copy/MustDrop calls without an explicit bound argument, with a shrinking allowlist. Verifiers keep their algorithms and call the shared definitions. |

## 9. D7: duplication census beyond the borrow checker

Measured by reading code (two census passes plus spot checks of the claims
below); nothing here was refactored. Classes: **(i)** one shared definition used
by several layers; **(ii)** a shared core fed by separately assembled inputs
("adapter drift"); **(iii)** an independent reimplementation. **V** marks a copy
that is deliberate independent checking (a verifier re-checking its producer,
or re-verification at the `.bki` trust boundary): those should share
definitions and keep their own algorithm.

### 9.1 Copy, MoveOnly, MustDrop and obligations

| Concept | Copies (file:function:line) | Class | An input on which copies disagree |
| --- | --- | --- | --- |
| Copy core | `OwnershipObligations.isDispositionCopy` :89 | (i) | — |
| Copy adapters (11, with 9 kind-to-shape mappings) | `BodyBinding.isCopy` :987 (header constraints); `DeclarationCompletion.isStructurallyCopy` :3228 (SEM095 gate, conformance selection); `FunctionSummaries.dispositionCopyUnder` :1279/:1287; `HirTypes.dispositionCopyUnderWithFacts` :1317 with empty-bound wrappers :1359/:1370 (V); `HirAuthority` :102; `MirLowering` :51; `MirFacts.isDispositionCopyTypeUnder` :180 (V) and its empty-bound form :225; `MirFacts.summaryDispositionCopy` :1033 and `MirMaterialization.dispositionCopyCore` :1864 (textual clones, no bound); `ProjectionTypeIndex` :683-749 (V, trust boundary); `ProjectionDeclarations` :122 | (ii) | `MutView[i32]`, `MutableSpan`, `Atomic`, `Out`, `OutPtr` and `Uninit` are Copy in `isStructurallyCopy` (it reads obligation definitions, `TypeDefinitions.fs:869-870`) and non-Copy everywhere else: **run**, H-17. `SmallList[i32, 4]` is non-Copy in `HirAuthority`/`ProjectionDeclarations`, Copy in `HirTypes`. `View[T]`/`Span[T]`/`Ptr[T]` have no shape in `ProjectionTypeIndex` (non-Copy there) |
| Copy proofs for conformance selection | `Binding.fs:423` vs `ImportedGenericHir.fs:226`, both into `TypeNormalization.fs:1163` | (ii) | `Holder[MutView[i32]]` satisfies `requires T: Copy` only in the source build |
| Builtin Copy-scalar lists (9) | `TypeDefinitions.fs:1207`, `HirTypes.fs:1329`, `HirAuthority.fs:113`, `MirFacts.fs:190/1040`, `MirMaterialization.fs:1867`, `MirLowering.fs:55`, `ProjectionTypeIndex.fs:694`, `ProjectionDeclarations.fs:129` | (iii) | agree today; every new scalar (floats, i128) must be added nine times |
| Copy scalar "can lend" | `SemanticContext.isCopyScalar` :130 feeding `sourceLends` ×3 (`DeclarationCompletion.fs:264, 2195`, `TypeSyntaxBinding.fs:733`) vs `BorrowClassifier.Lends` | (iii) | a field-less struct or plain enum parameter named as a relation source (RELATION-ANY-SOURCE-002 item) |
| MoveOnly tables (4) | `TypeDefinitions.fs:637`, `TypeDefinitions.fs:857-872`, `HirTypes.fs:2220-2290`, `MirMaterialization.fs:1240-1300` | (iii) | the obligation table (857-872) marks write tokens, `Atomic`, `Out`, `OutPtr`, `Uninit` not move-only: the root of H-17 |
| MustDrop / needs cleanup (6 adapters) | core `OwnershipObligations.requiresCleanup` :49 and `classifyType` :160; adapters `DeclarationCompletion.fs:2984`, `BodyBinding.fs:1278/1294`, `HirTypes.fs:1112/1156` (V), `MirFacts.fs:128` (V), `MirLowering.fs:109`, fallback `BodyBinding.fs:849` | (ii) | `view struct V { Items: [Handle; 2] }`: `findDefinition` behind `DeclarationCompletion.fs:2984` has no fixed-array case, the others see the array (**run**, H-13). An unsubstituted `T`: "no cleanup" in four adapters, "cleanup required" in `MirLowering.fs:110-112`, "unknown" in `classifyType`. `Shared[T]`: `classifyType` says obligation, the adapters say no cleanup |
| Take needs a failure disposition (15) | `FunctionSummaries.fs:1303/1393/1441`; `HirCallContracts.fs:132/2144/2213/2951/4459` (V); `MirCallContracts.fs:514/556/596` (V); `MirContracts.fs:2798`; `MirMaterialization.fs:3077`; `ProjectionGenericVerify.fs:1067`, `ProjectionIndexVerify.fs:1851` (V) | (iii) | failure-type exclusions differ (binder none; HIR Box/List/OwnedArray; MIR Allocator/Box/List): `take h: Handle` with `fails List[u8]` gives a binder row HIR does not expect (HIR049) |
| Storage owner sets | `OwnershipObligations.fs:199`, `MirContracts.fs:3380`, `MirTransforms.fs:1818`, `LayoutPlan.fs:765`, `MirFlowVerification.fs:682`; other sets at `MirFlowVerification.fs:348, 2544`, `MirCallContracts.fs:111`, `SemanticOperations.fs:366` | (iii) | `{Box, List}` vs `{Box, List, OwnedArray}` vs `+SmallList`; MIR044 omits OwnedArray |
| Borrowed pattern locals | `HirBorrowedFacts.fs:15` (used by HIR and `MirLowering.fs:158`) vs `MirCleanupVerification.borrowedLocals` :27 | (iii) | a Look parameter `p: Pair[T]`: exempt in `MirLowering`, borrowed in both verifiers; the HIR one ignores Copy bounds |
| "Lends" classifier kind maps | `BorrowClassifier.create` (`SemanticModel.fs:889`) with kind maps `SemanticModel.fs:1708`, `HirModel.fs:426`, `MirParameterPassing.fs:51`; `isParameter` is real only at `BodyBinding.fs:862` and `fun _ -> false` at `DeclarationCompletion.fs:2458`, `HirModel.fs:465`, `MirParameterPassing.fs:90` | (ii) | a callable returning a type parameter `T` inside a template reads as independent in HIR and MIR (**run**, H-10) |

**The 147/14 claim.** `\b(isCopy|dispositionCopy|retirementCopy) Set\.empty`
matches exactly 147 sites in 14 files (confirmed here), 154 with three more
spellings. The claim is right as a count and wrong as semantics: at every one
of those sites the `Set.empty` fills a discarded parameter (`isCopy _ typeId`
at `BodyBinding.fs:987`, `isCopyWithFacts ... (_visiting: Set<TypeId>)` at
`HirOwnershipVerification.fs:184`); it is a leftover visited-set slot. The
bound that matters comes from the adapter: 104 of the 154 sites evaluate under
the real bound, 48 under an empty one, 2 depend on the caller. The empty bound
enters at five roots: `HirTypes.fs:1367` (`dispositionCopyWithFacts`),
`MirFacts.fs:226`, `ProjectionTypeIndex.fs:749`, `FunctionSummaries.fs:1288`
and `:1500` (`[]`). **62 sites** can meet an unsubstituted Copy-bounded `T`
under an empty bound, because HIR verifies templates (`HirTypes.fs:2627`), MIR
verifies SemanticGeneric functions (`MirVerification.fs:186-252`) and capsule
bodies re-enter as templates. They are listed in the census notes; the largest
groups are `HirExpressionVerification` (13 sites, e.g. 996, 1329, 1883, 2264),
`MirValueVerification` (9, e.g. 607, 951, 1332), `HirTypes` (7),
`HirCallContracts` (5), `HirOwnershipVerification` (4), `FunctionSummaries`
(4), and one each in `HirBorrowedFacts`, `MirCleanupVerification` (2),
`MirFlowVerification` (2), `MirCallContracts` (3), `MirContracts`,
`MirBorrow.fs:3197`, `MirMaterialization.fs:3077` and three projection
verifiers. All but two make their check stricter, so the failure mode is an
internal error on valid generics: COPY-BOUND-VIEW-READ-001's HIR054 at
`HirExpressionVerification.fs:1883` (run: H-21 respells it through `for`), its
MIR twin at `MirValueVerification.fs:951`, MIR057 via
`MirFlowVerification.fs:2293`, and HIR049. The correct call sites are the
non-generic ones: every site in `BodyBinding` (48) and `MirLowering` (33)
already uses the real bound, and `MirMaterialization.fs:2209` is guarded by
`application.Concrete`. `FunctionSummaries.fs:1309` can likely raise a
user-facing SEM174 for `take x: T` under `requires T: Copy` (not run).

### 9.2 Place overlap and projection

| Concept | Copies | Class | Disagreeing input |
| --- | --- | --- | --- |
| Boundary-place prefix/cover | 13 local lambdas: `BoundaryRelations.fs:157/163, 269, 449, 608, 871/928, 991`; `DeclarationCompletion.fs:2382`; `HirRelations.fs:1343, 742, 955`; `MirBorrow.fs:3613, 3766` | (iii) | none today |
| MIR place prefix | `Relations.fs:475`, `MirBorrow.fs:495, 3777`, `Provenance.fs:417` | (iii) | none today |
| MIR place overlap | `Relations.placeOverlapsWith` :259 (owner) vs `MirBorrow.selectCarrierPath` :1357 | (iii) | `Range(5,5)` vs `Range(5,10)`; `Index 3` vs an affine range |
| Call-argument authority (SEM125) | binder `ArgumentBinding.fs:146/154/357` + `BodyBinding.fs:936, 3522`; HIR027 `HirOwnershipVerification.fs:498-554` (V); MIR033 `MirFlowVerification.fs:382` (V); MIR066 `MirBorrow.fs:3514-3548` | (iii)/(ii) | `f(w, w)` with a write token `w` passed to two Look parameters: only the binder rejects; all four miss closure-literal captures (**run**, H-05) |
| Value-to-place extraction (7) | `MirBorrow.place` :1101, `MirRelationInference.fs:69`, `MirFlowVerification.fs:383`, `Provenance.rawPath` :96, `ArgumentBinding.localPlace` :128, `BodyBinding.placeName` :937, `HirOwnershipVerification.rootPlace` :498 | (iii) | `v.x` with `v: MutView[S]`: two drop the field, five keep it; `PointerNullable` is transparent only in `MirRelationInference` |
| Boundary path to type (11) | `TypeDefinitions.fs:779`, `DeclarationCompletion.fs:1966, 2347`, `HirTypes.fs:1028` (V), `HirRelations.fs:202, 230`, `MirContracts.fs:1265` (verbatim copy of HirTypes, V), `MirRelationInference.fs:110` (verbatim copy of HirRelations), `:137`, `MirBorrow.appendProjections` :1125, `typeAtPlace` :1322 | (iii) | `result.x` through `View[S]`; a flags-enum case path (falls back to the whole argument, `MirBorrow.fs:4510`) |
| Descriptor root typing | `HirTypes.fs:1074` ≡ `MirContracts.fs:1300`; `HirCallContracts.fs:2459/2475` ≡ `MirContracts.fs:2417/2433` | (iii) V | verbatim; none today |
| Write-token predicate (5) | `BodyBinding.fs:872`, `DeclarationCompletion.fs:196`, `SemanticModel.fs:955`, `HirModel.fs:416`, `MirParameterPassing.fs:99` | (iii) | same kinds today |
| Shared | `BoundaryRelations.hasOverlappingExclusiveWithoutDisjoint` :440, `RelationDescriptor`, `Relations.placeOverlaps` | (i) | — |

### 9.3 Type substitution and normalization

| Concept | Copies | Class | Disagreeing input |
| --- | --- | --- | --- |
| Structural substitution (7) | owner `TypeNormalization.fs:553/647` (also used by imports); `HirTypes.fs:674` (V); `MirMaterialization.fs:644`; local copies `MirLowering.fs:3499`, `MirAuthority.fs:298`, `MirMaterialization.fs:1577`, `HirExpressionVerification.fs:315` | (iii) | a substituted application not interned in advance: the owner interns it, three copies silently return the generic id; associated slots resolved through `Self` in MIR only |
| `fails Never` has no failure edge (9) | `TypeNormalization.fs:675`, `HirTypes.fs:795`, `MirMaterialization.fs:716/1924/3253`, `MirTransforms.fs:115`, `MirAuthority.fs:316`, `MirVerification.fs:863`, `MirFacts.fs:1030` | (iii) | missing in `MirLowering.fs:3527` |
| Conformance matching | core `Specialization.fs:51/75`; `HirTypes.fs:510` own `matchType` (V); `MirFacts.fs:352` via `tryMatchPairs`; `HirTypes.fs:623-659` ≡ `MirFacts.fs:446-481` | (ii), with one V copy | none today |
| Conformance overlap | `TypeNormalization.fs:1270` vs `ProjectionIndexVerify.fs:3284` (V) | (iii) | not compared in depth |
| Normalizer state assembly (6) | `Binding.fs`, `HirTypes.fs:156-290`, `MirMaterialization.fs:53-157`, `ImportedGenericHir.fs:219-307`, `ImportedTypeCatalog.fs:1168`, `ProjectionIndexVerify.fs` | (ii) | `registerCopyProof` only in `Binding.fs` and `ImportedGenericHir.fs:226` |
| Constructor hole filling | `Hkt.apply` (`HirTypes.fs:864`), `MirMaterialization.fs:798-815`, `ProjectionIndexVerify.fs:3257` (V) | (iii) | not compared in depth |
| Key-level substitution at `.bki` | `ProjectionIndexVerify.fs:52, 3246`, `ProjectionTypeIndex.fs:384`, `ProjectionConformanceVerify.fs:343/758/853` | (iii) V | :52 handles applications only |

### 9.4 Relation and effect summaries

| Concept | Copies | Class | Disagreeing input |
| --- | --- | --- | --- |
| Body relation inference | `HirRelations.inferRelations` :196 (published to `.bki`, `Projection.fs:71-88`) vs `MirRelationInference.inferWithWork` :17 and the verifier at `MirBorrow.fs:3593` | (iii), the MIR copy partly V | `return s.Iter()` and `FromRaw` (MIR follows them, HIR has no case); a counted `var` (**run**, H-18); generic callable results (**run**, H-10) |
| Inferred-within-declared coverage | `HirRelations.fs:1343-1386` vs `MirBorrow.fs:3613-3672` (V) vs `BoundaryRelations.refines` :264 | (iii) | a declared `SharedFrom(p)` over a view-struct parameter with inferred source `p.x`: HIR accepts, MIR raises MIR061 |
| Shared | `InferredBorrowOrigin`, `CallableContract.callerRelations`, `BodylessReading`, `instantiateAssociated`, `EffectFacts.within` | (i) | — |
| Primitive may-panic lists (7) | binder `BodyBinding.fs:2742-2748`; HIR046 `HirOwnershipVerification.fs:344-361` (V); `FunctionSummaries.fs:412-440`; `HirCallContracts.fs:564-592` (V); `HirFacts.fs:540-578`; `MirCallContracts.fs:985-1011` (V); MIR panic seed `MirFacts.fs:521-528` | (iii) | BitNot: binder only (**run**, H-24, a false SEM170); GetDisjointMut: binder yes, HIR046 no; ScratchAllocator: missed by both; MIR's `no_panic` verifier accepts `a[i]` that its own seed counts |
| Function may-panic summary (5) | `FunctionSummaries.fs:476`, `HirCallContracts.fs:627` (V), `HirFacts.exitFacts` :450 (drives lowering and the published MayPanic), `MirCallContracts.fs:1358` (V), `MirTransforms.fs:613` | (iii) | an interface slot without `no_panic` whose implementations are all panic-free |
| Cleanup safety, SEM168 (3) | `FunctionSummaries.fs:222`, `HirCallContracts.fs:181` (V), `MirCallContracts.fs:759` (V) | (iii) | `a + b` inside `@cleanup`: binder rejects, HIR accepts, MIR rejects; a runtime `a[i]` passes all three although all three panic seeds count it |
| Drain safety and effects | `FunctionSummaries.fs:490/493/652`, `HirCallContracts.fs:692/1040`, `MirCallContracts.fs:851/1081` | (iii) V | not compared operator by operator |

### 9.5 Cleanup requirements

| Concept | Copies | Class | Disagreeing input |
| --- | --- | --- | --- |
| Transfer precedes exit | `OwnershipObligations.transferPrecedesExit` :38 (used by binder, HIR, MIR) | (i) | — |
| Disposal kind | `OwnershipObligations.classifyType` :160 vs the MustDrop adapters | (iii) | `Shared[T]` |
| Storage-owning set | `MirTransforms.fs:1818/1842` vs `MirContracts.fs:3380` → `MirFlowVerification.fs:694` (V) | (ii) | different type universes (`body.Types` vs `body.Types @ materializedTypes`) |
| Reclaim placement | `MirTransforms.addReclaims` :3026 vs `MirFlowVerification.fs:2294-2302, 2436-2476` (V) | (iii) | two availability dataflows; no diverging input found |
| Cleanup stack | `MirTransforms.fs:2056` (disarm checks the id, block-scoped) vs `MirCleanupVerification.fs:290` (owner, type, field; run-scoped) (V) | (iii) | a disarm whose owner mismatches the stacked entry |
| Join rule at merges | `BodyState.fs:715` (cleanup ids, SEM169), `HirOwnershipVerification.fs:210` (owners, HIR046), `MirTransforms.fs:2050` and `MirCleanupVerification` (stacks, MIR049) (V) | (iii) | the three track different state |

### 9.6 Totals

| Family | (i) shared | (ii) adapter drift | (iii) reimplemented | of (ii)/(iii): V |
| --- | --- | --- | --- | --- |
| Copy, MoveOnly, MustDrop, obligations | 1 | 4 | 6 | 5 |
| Place overlap and projection | 1 | 1 | 7 | 3 |
| Substitution and normalization | 0 | 2 | 5 | 5 |
| Relation and effect summaries | 1 | 0 | 6 | 6 |
| Cleanup requirements | 1 | 1 | 4 | 4 |
| **Total (concept rows)** | **4** | **8** | **28** | **23** |

The 36 drifted or reimplemented concepts have about 180 implementations. Every
V row re-derives an algorithm where it should share a definition.

### 9.7 Riskiest duplicates, ranked by soundness risk

1. **Write-token call authority and the OD2b downgrade exist only in the
   binder** (`BodyBinding.fs:3522`, `ArgumentBinding.fs:357`, `sharedDowngrade`
   :1404). HIR027, MIR033 and MIR066 accept `f(w, w)`, and HIR admits writes
   through any token, so any body the binder did not produce (capsule
   instantiation) is unchecked. All four argument checks miss closure literals
   (**run**, H-05).
2. **The binder's Copy-bound gate treats write tokens as Copy**
   (`DeclarationCompletion.fs:3228` over `TypeDefinitions.fs:869-870`).
   `requires T: Copy` admits `MutableSpan`/`MutView`; only MIR's re-check of
   the materialized application stops it, as an internal error (**run**, H-17).
3. **Relation facts: published by one algorithm, authenticated by another**
   (`HirRelations` vs `MirRelationInference`), with the EL1 `isParameter` drift
   that reads a generic callable result as independent (**run**, H-10) and the
   verifier skipped when the declared summary is empty (`MirBorrow.fs:3674`).
4. **Panic classification (MP1) and cleanup safety (SEM168)**: seven may-panic
   lists and three SEM168 lists disagree (BitNot **run**, H-24;
   GetDisjointMut, ScratchAllocator and `a[i]` in `@cleanup` read only).
5. **MustDrop at declarations cannot see fixed arrays**
   (`DeclarationCompletion.fs:2984`), and an unsubstituted `T` gets three
   MustDrop answers (**run** for the declaration, H-13).

Near misses: the substitution copies that silently fall back to the generic id
(`HirTypes.fs:916-925`, `MirLowering.fs:3561-3573`, `MirAuthority.fs:328`) and
`fails Never` missing in `MirLowering.fs:3527`.

### 9.8 The consolidation program: one definition, many checkers

Ranked by the soundness risk above. Each item defines the fact once in the
lowest layer that has its inputs (`Buk.Base` or `Buk.Semantics`), passes the
proven bounds explicitly, and turns every other copy into a caller; verifiers
keep their traversal and call the shared definition.

| Rank | Consolidation | Slice |
| --- | --- | --- |
| 1 | Argument authority and the OD2b downgrade as MIR facts over one place definition; HIR027/MIR033 call it | BORROW-OWNERS-002, BORROW-OWNERS-003 |
| 2 | One builtin ownership table (Copy scalars, MoveOnly builtins, write tokens, storage owners) and one Copy/MustDrop shape interface per layer catalog, with the bound as a required argument (no empty-bound wrappers) | BORROW-OWNERS-005 |
| 3 | One relation-inference owner (MIR) and one coverage rule; EL1 `isParameter` from the catalog in every layer | BORROW-OWNERS-001 (relations part) |
| 4 | One may-panic definition and one SEM168 list (with VERIFY-CONSOLIDATE-001 item 4) | BORROW-OWNERS-006 |
| 5 | One value-to-place extraction and one boundary-path typing per IR, shared by the verifier twins | BORROW-SPLIT-001 part A (`BorrowPlaces`), then BORROW-OWNERS-005 |
| 6 | One substitution walk (`TypeNormalization`) with the `Never` rule; the local copies call it | a later slice outside the borrow program (lane C, after VERIFY-CONSOLIDATE-001) |

### 9.9 The architecture-test gate

A new architecture test (in the existing architecture check that `check`
runs) keeps consolidated definitions single:
- a denylist of definition shapes outside their owner file: a function that
  pattern-matches builtin type kinds to decide Copy, MoveOnly or MustDrop; a
  literal list of Copy scalars; a may-panic operator list; a place-prefix
  lambda over `BoundaryPath`/`Place`;
- a call-site rule: every call to a Copy/MustDrop predicate passes a named
  bound argument (the test rejects `Set.empty`, `[]` and wrapper functions that
  supply them) outside an allowlist of provably concrete contexts;
- an allowlist ratchet like the header ratchet: today's copies are listed and
  the list can only shrink; each BORROW-OWNERS slice removes its rows.

## 10. D8: the execution plan

What the next coordinator launches, in order. Review tiers follow RT1 (three
reviewers for borrow and ownership, verifiers, `.bki` and harness gates; one
otherwise); until REVIEW-TIERS-001 lands, the harness's path floor applies,
which is C for every compiler slice below. Sizes are agent-hours for one
writer.

### 10.1 Waves

**Wave 1: P1 fixes and the matrix (five bundles in parallel).**

| Bundle | Slices | Files | Tier | Size |
| --- | --- | --- | --- | --- |
| 1A | SPLIT-SOURCE-WRITE-001 with TAKE-VIEW-RETURN-LOAN-001 (with H-02, H-11, H-14, H-26 and BA1) | `MirBorrow.fs` 1702-3149 (recovery, issue), 5025-5647 (forwarding); `MirRelationInference.fs` and `HirRelations.fs` (take sources); `BoundaryRelations.fs` (BA1 atom) | C (3) | large, 14-20 h |
| 1B | CALL-ACCESS-001 with DECLARATION-KILL-001 and AFFINE-INDEX-FACT-001 | `FunctionSummaries.fs` 836-1107; `MirBorrow.fs` 162-494 (affine), 728-784 (callable), 4030-5024 (accesses, kills); `MirDisjointness.fs` | C (3) | large, 12-18 h |
| 1C | ARGUMENT-CLOSURE-LOAN-001 with LOOK-TRANSFER-WITH-001 and GENERIC-CALLABLE-RESULT-001 | `MirBorrow.fs` 3448-3548 (arguments); `StorageBinding.fs`, `BodyState.fs`; `HirModel.fs` 465, `MirParameterPassing.fs` 90, `DeclarationCompletion.fs` 2458, `HirRelations.fs` 782 | C (3) | medium-large, 10-14 h |
| 1D | COPY-BOUND-VIEW-READ-001 with INFER-CALL-ANCHOR-001 (already queued, with H-21) | HIR expression verification, `HirTypes.fs` Copy wrappers | C (3) | medium, 6-10 h |
| 1E | BORROW-MATRIX-001 part 1 (generator, runner directive, verdict snapshot, nightly command; no S3 change) | new `tools/generate-borrow-matrix.ps1`; `tests/Buk.Tests` runner; `development/test-affinity.json` | A (1) under RT1 (tests and measurement tooling); C by today's path floor | medium-large, 10-16 h |

Collisions: 1A, 1B and 1C all edit `MirBorrow.fs`, in disjoint regions (the
line ranges above); the later lander rebases. 1A and 1C both touch
`HirRelations.fs` (take sources at the inference entry vs the relation-type
set at 782); if that proves noisy, move GENERIC-CALLABLE-RESULT-001 to
wave 2. 1D is lane G's and shares no file with 1A-1C except `HirTypes.fs`.
Only one CPU: S3 runs serialize through the slot.

**Wave 2: gates.** REVIEW-TIERS-001 (harness, solo, tier C); then
BORROW-MATRIX-001 part 2 (the S3 sample: harness gate code, solo, tier C,
small, 3-5 h); EDGE-RECLAIM-001 beside them (MIR lowering and transforms, a
small touch of `solveAccesses`' reclaim access; C, medium). Then the verdict
snapshot (step S0) is recorded on the resulting `origin/main`.

**Wave 3: the split, solo in `src/Buk.Mir` borrow files.** BORROW-SPLIT-001
part A (S1-S6, medium, 6-10 h), then part B (S7-S8, medium, 8-12 h), then part
C (S9-S11 with the rank-1 fix, large, 12-18 h). Tier C each (borrow files).
Nothing else edits `MirBorrow.fs`, `MirRelationInference.fs`,
`MirFlowVerification.fs` or `Relations.fs` during the wave. Beside it: lanes
that do not touch these files (for example SYNTAX-ERGO-001,
TEXT-CONST-001 with PRELUDE-RESULT-001), and the performance slice's ranks 4,
5, 7 and 10, which live in other files.

**Wave 4: one owner per fact, three pairs and a sweep.**

| Pair | Slices | Main files | Size |
| --- | --- | --- | --- |
| 4a | BORROW-OWNERS-001 (summaries on MIR) ∥ BORROW-OWNERS-005 (Copy, MustDrop definitions) | 001: `FunctionSummaries`, `HirRelations`, `MirRelationInference`, `BorrowAccesses`, `BorrowExports`, projection; 005: `OwnershipObligations`, `TypeDefinitions`, `DeclarationCompletion` 3228/2984, `HirTypes`, `HirAuthority`, `MirFacts`, `MirMaterialization`, `MirLowering`, projection type index | large (16-24 h) and large (14-20 h) |
| 4b | BORROW-OWNERS-002 (argument authority) ∥ BORROW-OWNERS-004 (capture demands) | 002: `ArgumentBinding`, `BodyBinding` args, `HirOwnershipVerification` 498-554, `MirFlowVerification` 382-475, `BorrowArguments`; 004: `ClosureBinding`, `BodyBinding` closures, `BorrowIssue` captures | medium (8-12 h) each |
| 4c | BORROW-OWNERS-003 (downgrade) ∥ BORROW-OWNERS-006 (may-panic) | 003: `BodyBinding` downgrade, `HirExpressionVerification`, `BorrowIssue`, `BorrowPlaces`; 006: `FunctionSummaries`, `BodyBinding` panic edge, `HirOwnershipVerification`, `HirCallContracts`, `HirFacts`, `MirCallContracts`, `MirFacts` | medium (8-12 h) each |
| 4d | BORROW-OWNERS-007 (exhaustive producers, gates on), solo | every producer module | medium (6-10 h) |

Pairs share only `BodyBinding.fs` and `FunctionSummaries.fs` regions; the
later lander rebases. All tier C.

**Wave 5: the paused features.** MEMORY-SAFETY-003 (VIEW-WRITE-001,
VIEW-TOKEN-EDGE-001 with H-19, RELATION-INFER-REASSIGN-001 with H-18),
CALLABLE-IDENTITY-EL1-001 and RELATION-ANY-SOURCE-002, then
VERIFY-CONSOLIDATE-001 (loan certificates, the compile-time rank 2).

### 10.2 Per slice

| Slice | Goal | Closes | Depends on | Done when | Gate it adds |
| --- | --- | --- | --- | --- | --- |
| SPLIT-SOURCE-WRITE-001 + TAKE-VIEW-RETURN-LOAN-001 | partitions, subslices and taken views keep their loans | BR-12, BR-13, BR-16, BR-42, BR-75; H-01, H-02, H-04, H-11, H-14, H-26 | BA1 ratified | every probe of H-01/H-02/H-04/H-11/H-14/H-26 has its expected outcome as a corpus case, with source-free twins | corpus cases |
| CALL-ACCESS-001 | a call applies its callee's whole access | BR-34, BR-73; H-06, H-07, H-08 | — | as01-as07, cv01-cv06 and the `.bki` twins reject; the in-source and source-free verdicts agree | corpus + F# source-free test |
| DECLARATION-KILL-001 | the cyclic-redeclaration kill follows its rule | BR-44; H-03 | — | the nested-loop program rejects; existing loop-kill cases unchanged | corpus |
| AFFINE-INDEX-FACT-001 | affine facts hold only while their locals are unchanged | BR-04, BR-53; H-09 | — | ai01, ai02, ai05 reject; `ai03` (constants) still runs | corpus |
| ARGUMENT-CLOSURE-LOAN-001 | closure literal arguments are created borrows | BR-17, BR-52; H-05 | BA2 (auto-ratifies) | g07b, g08, both metamorphic twins and the `.bki` form reject | corpus |
| LOOK-TRANSFER-WITH-001 | `take … with` of borrowed storage is SEM207 | BR-24; H-12 | — | lt01, lt04 reject; valid `take … with` of owned locals runs | corpus |
| GENERIC-CALLABLE-RESULT-001 | a generic callable's result keeps its borrows | BR-69, BR-70, BR-89; H-10, H-20 | — | gr01-gr06 and the `.bki` form reject; `cv05` and `gr02` give user diagnostics | corpus + source-free |
| BORROW-MATRIX-001 | generated verdict and exit-code tests, metamorphic and source-free twins, snapshot | all BR rows; D4 | — | part 1: pairwise + triples run on demand and nightly, the snapshot command exists; part 2: the S3 profile runs the pairwise set and a 100-case rotating slice | the S3 matrix sample |
| BORROW-SPLIT-001 | thirteen modules, identical verdicts | D3 | wave 1, wave 2 | the snapshot is identical after each part; no function over 150 lines in the borrow modules | size-ceiling architecture test (part C) |
| BORROW-OWNERS-001 | access and relation summaries produced once, on MIR | BR-34, BR-54, BR-66-BR-68, BR-73; H-25 | split C | `FunctionSummaries.inferAccessSummary` and `HirRelations.inferRelations` deleted; SEM201 and SEM358 from MIR; `.bki` identities unchanged | D2 duplicate-producer check |
| BORROW-OWNERS-002 | argument authority produced once, on MIR | BR-52, BR-60, BR-80 | split C | `ArgumentBinding.conflictAt` deleted; HIR027/MIR033 call the MIR definition; `f(w, w)` rejected in capsules | — |
| BORROW-OWNERS-003 | the OD2b downgrade as a MIR place fact | BR-81 | split C | binder `sharedDowngrade` deleted; a forged HIR write through a downgraded token is rejected | hostile HIR test |
| BORROW-OWNERS-004 | one capture-demand walker | BR-17, BR-18, BR-93; H-15, H-16 | split C | cc01-cc03, dc02, df01 give their expected outcomes | — |
| BORROW-OWNERS-005 | one Copy/MoveOnly/MustDrop definition, explicit bounds | BR-82, BR-89; H-13, H-17 | — (not in split files) | cb01/cb02 are SEM095; md01 is SEM158; no empty-bound wrapper remains | D7 one-definition gate (BA4) |
| BORROW-OWNERS-006 | one may-panic and cleanup-safety definition | BR-87; H-24 | — | pe01 builds; the seven lists are one | extends the BA4 gate |
| BORROW-OWNERS-007 | no wildcard arm over MIR or bound forms in fact producers | D2 4.3 | 001-006 | the architecture test passes with an empty allowlist | BA3 exhaustive-match test |

### 10.3 Where the queued P1 fixes go

- **SPLIT-SOURCE-WRITE-001 and TAKE-VIEW-RETURN-LOAN-001: before the split**
  (wave 1). They are wrong code, BM1 says P1s do not wait, and the split's
  verdict snapshot must not pin known-wrong verdicts as "identical". Their
  code regions are exactly the ones the split moves, so fixing them first
  also means the split moves corrected code once.
- **EDGE-RECLAIM-001: before the split's part C** (wave 2). It is a leak, not
  a borrow hole; it edits MIR lowering and transforms and adds a small reclaim
  access in `solveAccesses`, which part C moves. Landing it first avoids
  rebasing a large move over a semantic change.
- The seven new P1 specs of this audit: before the split, for the same reason
  (wave 1, bundles 1A-1C).

### 10.4 Where the performance slice fits

Rank 1 (`fieldNames`/`caseDefinitions` once) goes **inside** BORROW-SPLIT-001
part C, step S9, because S9 moves exactly that code and the fix is
verdict-identical. Ranks 4, 5, 7 and 10 touch other files and may run as a
performance slice beside the split (wave 3). Ranks 3 and 8 change data
structures in `MirRelationInference`, `MirFlowVerification` and
`MirCleanupVerification`: after part C. Rank 2 (loan certificates) is
VERIFY-CONSOLIDATE-001, after the owners (wave 5). Rank 9 and 11 belong to
QUERY-DRIVER-001 as queued.

### 10.5 Program exit criteria

1. Every D1 row has a matrix dimension value and at least one accepted and one
   rejected case, source and source-free (the coverage report of 6.6 lists no
   rule).
2. No SUSPECT arm of section 4.3 remains: the BA3 architecture test passes
   with an empty allowlist in the fact producers.
3. No top-level function over 150 lines (60 nested) in the borrow modules.
4. No fact has two producers: every "twice" row of D1 and every duplicate of
   section 4.1 is either deleted or a verifier that calls the shared
   definition (the BA4 gate's allowlist is empty for the borrow facts).
5. Zero open P1 in the borrow family, each hole of section 7 pinned by corpus
   cases.
6. The S3 matrix sample and seven consecutive nightly runs (triples,
   metamorphic, source-free) pass with no P1 or P2 finding.

**When the paused features resume:** MEMORY-SAFETY-003 after BORROW-OWNERS-003
(VIEW-WRITE-001 needs the downgrade as a MIR fact) and BORROW-OWNERS-001;
CALLABLE-IDENTITY-EL1-001 and RELATION-ANY-SOURCE-002 after BORROW-OWNERS-001
(one relation producer) and BORROW-OWNERS-005 (one "lends" classifier). They do
not wait for 004, 006 or 007.

### 10.6 Owner decisions needed before wave 1

| Decision | Recommended default |
| --- | --- |
| Ratify BA1 (taken borrow carriers; it changes what relations and `.bki` can say) | ratify as proposed, before bundle 1A starts |
| Confirm that MIR is the one producer of relation and access summaries, and that HIR's `inferRelations` and the binder's `inferAccessSummary` are deleted rather than kept as verifiers (BM1 says "one producer per fact on MIR"; this makes `.bki` publish MIR's inference) | confirm |
| Wave 1 runs five bundles in parallel (wave 3 ran four) | allow five; drop 1C to wave 2 if the machine is busy |
| The performance slice: split into ranks 4/5/7/10 beside the split and ranks 3/8 after it, rank 1 inside it | as proposed; the budgets CB1-CB7 stay a separate ruling |
| The S3 matrix sample (about 40 s wall per S3) | adopt with BORROW-MATRIX-001 part 2 |


## 11. What this audit could not verify

- **Runtime effect of H-13.** Only the declaration was compiled; no program
  constructing a view struct with MustDrop elements was written.
- **Read-only suspects.** The SUSPECT arms of section 4.3 that no probe
  confirmed (thunks inside aggregates, `MirScopeSpawn` captures, `MirAwait`
  wrapping a borrowing call, same-call event conflicts at `MirBorrow.fs:3502`,
  `HirAwaitFor` in relation inference, the three receiver paths without the
  downgrade guard) stay hypotheses. Probes for four of them were attempted and
  failed to compile for reasons unrelated to the borrow checker (closure
  literals need an expected type inside struct literals; `MutView` of an array
  has no `GetMutChecked`; `await for` spelling), and the `await` probe was
  rejected correctly by the suspension check.
- **Test mapping.** The test columns of D1 and section 6.6 come from searching
  test names, headers and bodies; a test that exercises a rule without naming
  its form may be missed.
- **Timing.** The costs in section 6.5 are single measurements on a shared
  machine, not interleaved benchmarks.
- **Line numbers** are on `076f5c1b` and move with every edit.
