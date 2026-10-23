# C2 design: template contracts with deferred open contents (BORROW-TEMPLATE-DEFERRED-PATHS-001)

**Invariant (BP-R236, as a contract property).** Every value of an open type that can reach a template's
result is either covered by a fact the template's contract states or lies under a deferred-open entry of
that contract, which each application completes from its own body; no contract silently omits it.

**Facts on base `3cf422e1c` (C2-1, light runs, both library modes).** (1) `sf-open-element-pair-valid` and
the slot-box storage probe already run 42 in both modes (later rulings R236f-i closed them): they become
pins, not this mechanism's evidence. (2) The live instance of the source-free row is the SwapSlot cell
(FfiTests BP-R263b): template `SwapSlot[T]` publishes `BackedBy(result,[slot])` (BP-R175), the instance at
`T = OwnedArray[u8]` infers `BackedBy(result,[slot; next])`; cross-package the application inherits
`Explicit` (BorrowModel contractStates) and is compared: SEM358. In-package the same instance is never
compared (BP-R236h fact 3, `residual/export-check-skips-non-explicit-backing`). **Fact to establish first
(one debug build, recorded here):** why `replacingParameter` does not drop `next` at the instance
(over-approximating instance reading -> REPAIR in MirRelationInference; `next` a genuine source -> NEW).
**Ordering:** the export-check skip is closed only after that fact, else in-package SwapSlot turns MIR062.

**Contract form.** One owner, `RelationDescriptor`: a new atom `DeferredOpen of BoundaryPlace` (result-rooted
target) beside the own facts F. Meaning: the values of open types reachable at or under the target are
completed by each application. Vocabulary: `BoundaryPlace.Path` has no element segment, so a target is a
field path (Pair `result.Item`, union payload) or the container holding open elements (Collect: `result`).
If C1's EB(C) adds an element segment, C2 uses it (contract needed from C1; else Collect keys on `result`).
Reduction to today's `ExitInference`: D empty = Described; F empty + `DeferredOpen(result)` = Deferred;
Undescribed unchanged (inference could not describe). Cost: 14 exhaustive matches in 7 files (named, done
once). Bodyless slots and callable types never carry the atom (descriptor validation refuses it there).

**Producer (MirRelationInference.inferFrom).** Part 2's walk records, per unnamed open origin, the result
target it reaches (today one flag, `unnamedOpenOrigin`). Exit = F (facts with named sources) plus
`DeferredOpen(t)` for the maximal such targets; a target that cannot be located defers `result` (today's
behaviour, fail-closed). BP-R236a/e callable-only exits use the same entries (Map/Filter-like user
templates keep their non-open facts). R236g(b) default-body exits (dl1/dl2) defer `result`.

**Application (MirSummaryScheduler.applicationRelations).** Contract = subst(F) plus, under each D target,
the application body's own inferred facts (Verified, the same in source and source-free modes: the
consumer has the capsule body). The application check compares facts outside every D target with subst(F)
exactly (SEM358 for a capsule, MIR062 otherwise) and admits facts under a D target as the completion.

**Generic callers (one consumer mechanism, BorrowRecovery.undescribedBacking / statesResultFact).** A
caller that reads the template, not an application, reads F as exact and applies the caller default
(G10B: backed by every backing-carrying argument, loans by the EL1 reading) to each D target only.

**Backstop (assembly, BorrowExports.verifyResultContract + importer).** For every template contract, local
or imported: part 2's walk (the same one, no second walk) over the template body; each unnamed open origin
must reach a target under some D entry, else refuse (MIR062 for a produced contract, SEM358/BKI for a
published one). Fail-closed reading: a forged D entry added only widens the completion to the application's
own inference (sound); a D entry removed leaves the origin outside F and under no D -> refused at the
consumer. Old cohort `.bki` are refused and rebuilt (existing rule). C10 cross-checks this shape (BKI253).

**Format/cohort step (separate commit, modelled on f6996d853).** Codec tag for `DeferredOpen` in
ProjectionEncoding; `relation-3 -> relation-4`, `projection-21 -> projection-22` (ProjectionContracts.current);
`compiler/projection-interface.md`. The BP-R150 golden re-captures (ImportFacts T2.1, T1.7 Std `.bki`) are
CO-INT's step after the merge.

**Other rows (same owners, smaller).** Look-source stated retention read as backing (+ view loan when the
source can carry one) in MirRelationInference retention origins (R236h fact 2, R236i c3); export check
compares BackedBy extras of non-Explicit allocation-backed results (fact 3, after SwapSlot); trusted trap-only
stubs keep their signature bound (MirSummaryScheduler.hasReturnExit, BP-R269); BP-R257e retention union per
path, not per root; retention target at a token path inside an opaque Take input (opaque-holder row).

**Language/decision.** Public semantics change (published contracts of open templates): rationale under
`designs/`, decision-log row (coordinator under owner delegation), `language/borrowing.md` paragraph.

**Evidence.** Each row: failing regression + unsafe twin; source-free pairs both modes; oracle builds for
42 claims; focused once under shadow-assert; Std contract diff with every move probed; BP-R233 rerun of the
closeout-b, rev-closeout-b and rev-fix-5 pins (corpus `borrow-closeout`, matrix `closeout-b`); borrow-matrix
sample once before READY. KILL: two failed approaches to the per-target walk -> D = {result} only (today's
precision) and the rows needing per-target deferral carried with REPAIR/NEW records.

**Outcome (CO-R31, CO-R37, CO-R40).** The DeferredOpen form above is carried as NEW (no executed false rejection
depends on it; facts in the matrix) and its atom and cohort step were stripped. Landed instead: the SwapSlot
REPAIR, the Look-source retention reading and in-package application check, the open-application deferral, the
mixed-authority application reading (EL1) and the N-2 caller default in inference, with one caller-default
source predicate for inference, recovery and the export check (MirRelationCatalog.callerDefaultSource, CO-R78;
the first round kept a second filter in inference that excluded callables: soundness #12). None changes a documented language rule; each implements G10B/EL1 as stated.
