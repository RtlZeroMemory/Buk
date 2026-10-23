# BORROW-CLOSEOUT-002: the borrow close-out sprint (every item deferred by the Sprints 3-5 landing)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | CLOSEOUT-NEXT1 (owner instruction, 21 October 2026); CLOSEOUT-NEXT2 (owner, 22 October 2026: it precedes the Std rewrite); CLOSEOUT-NEXT3 (owner, 23 October 2026: member C11); rulings BP-R242, BP-R221, BP-R230, BP-R235, BP-R222, BP-R252, BP-R255, BP-R238e |
| Status | specified; next in the Delivery order (BORROW-QUALIFY-001 code landed at `819d2461c`, gates open); the Std rewrite starts after it (CLOSEOUT-NEXT2) |

Member stubs: [BORROW-ELEMENT-BACKING-001](BORROW-ELEMENT-BACKING-001.md) (C1),
[BORROW-TEMPLATE-DEFERRED-PATHS-001](BORROW-TEMPLATE-DEFERRED-PATHS-001.md) (C2),
[BORROW-TEMPLATE-PART-FLOW-001](BORROW-TEMPLATE-PART-FLOW-001.md) (C3),
[BORROW-TOKEN-OVERWRITE-001](BORROW-TOKEN-OVERWRITE-001.md) (C4),
[BORROW-CALLABLE-RETENTION-001](BORROW-CALLABLE-RETENTION-001.md) (C5),
[BORROW-TOKEN-REFERENT-RETENTION-001](BORROW-TOKEN-REFERENT-RETENTION-001.md) (C7, C8),
[BORROW-DIAG-REPORT-SPANS-001](BORROW-DIAG-REPORT-SPANS-001.md) (C9) and
[BORROW-REPLAY-VERSIONED-001](BORROW-REPLAY-VERSIONED-001.md) (C10); C11 absorbs
[BINDER-PARALLEL-REPLAY-001](BINDER-PARALLEL-REPLAY-001.md), [CLOSURE-ENV-CONSTRAINTS-001](CLOSURE-ENV-CONSTRAINTS-001.md),
[OPAQUE-VIEW-TAKE-STORE-001](OPAQUE-VIEW-TAKE-STORE-001.md) and [MATCH-BORROWED-MOVE-OUT-001](MATCH-BORROWED-MOVE-OUT-001.md). The design notes named
`closeout/designs/*.md` below are the programme's coordination notes; the sprint copies them into its
assessment folder at its start.

Status: specified 2026-10-21 by the Final Borrow Checker coordinator at the owner's instruction ("document
all deferred items well for the next slice after we land this one, so it is one big sprint: close out").
Next in the Delivery order after BORROW-QUALIFY-001 lands (decision row CLOSEOUT-NEXT1); the Std rewrite,
STD-REWRITE-OWNERS-001 first, starts after it (CLOSEOUT-NEXT2, owner 2026-10-22). Up to 6 writers (owner, 2026-10-21).

## Goal
Close every precision, diagnostic and harness row that the Sprints 3-5 landing carried as a documented
residual (rule 0.9 of the 2026-10-21 coordinator prompt). Each row today is fail-closed: a sound program is
rejected or a diagnostic is coarse; NO row is accepted wrong code, and no programme-owned row is an internal error
(those were closed before landing). C11 adds the four pre-existing, fail-closed internal errors the programme found
outside its own code (CLOSEOUT-NEXT3), so the Std rewrite starts on a compiler with no known internal error. The sprint lands as one integration (orchestration.md default).

## Rules that carry over (binding)
- Soundness first; never less permissive for implementation ease; fail closed; deterministic verdicts; one
  production owner per mechanism; no shims; a regression that fails before each fix plus its unsafe twin;
  oracle builds (`BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the BUILD environment) for every runtime claim.
- **Process rule from 2026-10-21 (BP-R233):** a fix that replaces or relaxes a check must rerun every earlier
  reviewer probe set of its area plus the cross product of its axes before it is reported FIXED.
- **Design rule from 2026-10-21 (BP-R236):** rules about open (generic) values are stated as provenance
  invariants, never as shape lists; each member design names its invariant in one sentence.
- Members whose change can move many verdicts run the full borrow-matrix snapshot against the landed tree.
- **Scope rule (owner, 2026-10-22; CLOSEOUT-NEXT2, BP-R267):** today's `lib/` Std is replaced by the rewrite
  after this sprint. A row whose cause lives only in today's Std source is carried to the rewrite or dropped with
  a one-line record, not fixed; compiler, borrow and language roots are fixed here. Std must still build and the
  corpus and dogfood gates must pass.

## Members (one per owner area; designs exist unless noted)
Census row keys are the live census (`roadmap/assessments/borrow-baseline-001/census.json`); the final list
is re-derived from the landing's re-triage (FINAL-INT appends it below at commit time).

### C1. Element backing EB(C) (stub BORROW-ELEMENT-BACKING-001; owner EXITS/RELATIONS area)
- **What.** A container place's element backing (the join of every value that can reach an element:
  construction, retentions, writes through derived tokens/spans, the caller's element backing at a boundary)
  tracked apart from the container's own allocation backing; Replace results, `Set`'s retired value and FN2
  prior payloads of allocation-backed types read EB, not the container backing.
- **Rows.** precision/element-backing-container-upper-bound (pv r01..r21, a02, a03, a04, c02; nv n01..n06);
  precision/is-bound-payload-reborrow-backing (var-holder-box-get-is: located SEM351 since BP-R232);
  lifts BP-R178's FN2 restriction for allocation-backed payloads (only after a1 and the q/w probes are
  rejected through EB).
- **Why deferred.** NEW (BP-R230): a new body fact; T2.12c's stated reading is the container backing.
- **Design.** roadmap/assessments/borrow-precision-001/members/element-backing-design.md.
- **Unsafe twins (must stay rejected).** bp-r211-* (12 forms), bp-r179 q01..q10/w03..w05, a1/fn2-a1-change,
  eb3/eb4, n05*, bp-r117b-rev-a1; the reviewer's rev-exits-1 h/e/f/b/c sets.
- **Watch / performance.** BP-R238's per-query derived-write join memo (EXITS-W8) left pathological inputs about 4x
  slower than main (N=15 field stores through one token 27 s vs 7.4 s; 10 closures 28 s); a cross-query memo is
  unsafe today (it depends on ReportsCall and ReadPoint). EB(C) should replace the repeated joins; keep the scaling
  rows as regressions.
  rev-exits r2: the 30M derived-write budget fires late on long bodies (N=50 128 s, N=300 637 s under load); charge it on
  joined inputs before the walk or scale it to body size; the capacity edge is ~10 closures capturing one token (valid
  programs main accepts); add an N=50 refusal row.

### C2. Mixed template contracts: own facts plus deferred open paths (stub BORROW-TEMPLATE-DEFERRED-PATHS-001; owner CLOSEOUT-B area)
- **What.** A `.bki` contract form that publishes a template's own result facts while deferring named open
  paths to each application (EL1), so a template that today is wholly undescribed (BP-R236 part 2, BP-R236a)
  keeps its precise facts.
- **Rows.** false-rejection/source-free-undescribed-template-own-backing (source-free valid Pair twin
  SEM358 at the consumer); false-rejection/slot-box-option-open-item-sem351 (boxopt-storage); callable-only
  results holding an open type (BP-R236a: Map/Filter-like user templates); the BP-R236 invariant becomes a
  checked contract property at assembly (the "backstop").
- **Why deferred.** NEW (BP-R235): a new contract form; the format change needs a projection-cohort step.
- **Design.** closeout/designs/open-template-provenance.md (BP-R236, R236a) plus a new ≤60-line design.
- **Unsafe twins.** open-element-{opt,result,user-enum,struct,tuple,pair}-*, pe/pt/pc/pn, sf-open-element-*.
- **Test adequacy (rev-closeout-b r4).** Pin the reviewer's `lendh-mutate` (lending spans collected through a
  helper) and the default-body application probes `dl1`/`dl2` as corpus cases with their twins; and close the two
  internal errors that review found outside the landing's scope if BP-R257 left them as rows (CMP001 binder replay
  on a template returning `Span[I.Item]`, HIR023 on a scoped closure capturing `I.Item`).
- Also (rev-final-ice r1 P3-1): BP-R257e unites an input's retention sources per root, not per path, so a borrow of
  `h.A` also names what only `h.B` retains (f2-mutB SEM202, fail-closed); match the retention target path against the
  borrowed path. The closure-capture route of the same rule is blocked by CLOSURE-ENV-CONSTRAINTS-001 (HIR023).
- Also (MERGE 72, FINAL-FIX tw-r2): an opaque over a holder of a MutView passed by take into a slot that stores
  through it is SEM351 at the callee (sound). It needs a retention target at a token path inside an opaque Take input.
  Row precision/opaque-holder-mutview-take-slot-SEM351.

### C3. Template part flow (PLACES S2; stub BORROW-TEMPLATE-PART-FLOW-001; owner PLACES area)
- **Rows.** precision parametric-tuple-swap-part-coarse, parametric-tuple-swap-fresh-part-coarse,
  parametric-method-part-coarse (SEM202).
- **Why deferred.** NEW (BP-R222): a new value-flow pass over template bodies; EL1's coarse reading is
  today's contract. **Design.** closeout/designs/places-survivors.md (S2). Twins: parametric-*-outlived.

### C4. Token overwrite (BA16b / rr23; stub BORROW-TOKEN-OVERWRITE-001; owner RESIDUALS area)
- **Rows.** qualification-historical rr23-token-var-reassigned-*; plan-disposition "overwritten-carrier /
  reassignment survivors (rr23/PP-04)". **Why.** NEW. **Design.** closeout/designs/ba16-token-overwrite.md.

### C4b. Flow-sensitive element writes (RESIDUALS area)
- **Rows.** BP-R252's guard is flow-insensitive: a span parameter whose elements the body writes anywhere is unresolved
  for every element read, so a read BEFORE the write (n6c-valid) is rejected (SEM351). Repair precisely (rev-residuals r7): join
  the dependencies of every value stored into the storage in the body to the element read, as recoverDerivedWrites
  does for locals (no flow sensitivity needed), with the BP-R252 twins and the r7 q1-q10 probes kept rejected.
  Also exempt a Replace/Swap's own write from the read of its moved-out value (BP-R255: r5-replace-spare-used-before
  lost its BP-R231 precision under the flow-insensitive guard). Pin rev-residuals r7's q6 (closure) and q8 (loop back
  edge) as fail cases.
- Also (BP-R264 follow-up, MERGE 70): the budget-exhaustion ceiling still drops the whole contract for a mixed
  Change+Look signature and holds no retention, so an exhausted retaining body is always rejected at its store
  (fail-closed). Repair with one rule: every ceiling is the plain conservative reading, as FINAL-FIX-3 now does for
  no-return bodies. Row residual/budget-ceiling-mixed-change-look-drops-contract; evidence
  [budget-probe.log](../assessments/borrow-final-integration-001/evidence/m70/budget-probe.log).
- Also (MERGE 72, FINAL-FIX): the fail-exit landing of a moved Take input is order-dependent when several
  derived-write joins replay one entry at the empty prefix (`key` at StringMap[Span[u8]].Add lands at [] or Value.Key).
  Make it one landing per entry. Row precision/fail-exit-moved-take-input-landing-order.

### C5. Callable retention and transfer facts (new stub BORROW-CALLABLE-RETENTION-001; owner RESIDUALS/JOINS)
- **Rows.** backlog/FR-05 (a closure storing its Take input into a Change-captured list: SEM359),
  backlog/FR-06 (a consumed callable environment as a transfer source: SEM357); IE-40 (callable failure
  facts; the KILL-clause residual).
- **Why deferred.** NEW (BP-R221): callable types state no retention, transfer or failure facts today.
- Also: a callable's result is read as backed by its frame-local environment, so a closure that only borrows
  the caller's span (`|| Id(s)`) and is invoked straight into a retaining call is SEM351 (rev-exits-bpr256 r1 F2,
  z10; its let form z10b and field store z11 were SEM351 before BP-R256): precise environment backing for
  callable results.
- **Needs** a ≤60-line design: callable type relation syntax (language/callables.md), coercion rules
  (BP-R224's readingless-callable rule stays the fail-closed default), `.bki` projection.

### C6. Ownership precision (OWNERSHIP area)
- **Rows.** false-rejection/BB2/partial-move-reclaim (PARTIAL-MOVE: binder split, SEM422 reserved; WIP
  f63e60871 on slice/borrow-precision-ownership-001, never merged); false-rejection/BB1/fallible-take-sound-
  false-rejections (general disposition tracking: TakeConsumption summary, projected, HIR049/MIR057 refuse a
  forged Consumed); false-rejection/keep3-aggregate-token-retention-sem174 (BP-R200).
- **Also (BP-R261a/b, NEW):** one classification of a generic policy-discharged `List[T]` (T: MustDrop) across
  disposition (since BP-R257g an incoming Take parameter needs disposition, so it is discharged only by transfer),
  `use` (false-rejection/generic-use-policy-discharged-list-SEM164: refused because ruling A reads it as not MustDrop)
  and visible take (diagnostic/generic-return-take-list-without-visible-take-SEM120: `return a;` accepted, sound, but
  the concrete MustDrop twin requires `take`); fix SEM170's suspension advice with it (rev-final-s2 r2 N3).
- **Design.** closeout/designs/ownership-partial-move-and-disposition.md (BP-R181).

### C7. Joins class D (JOINS area)
- **Rows.** joins class D and B0-above (widen X to the ancestor if sound); rr29 if it did not close before
  the landing (its condition: consumer capsule instances are borrow-checked). **Design.** closeout/designs/joins-d-b0.md.

### C8. Nested-token referent retention (CLOSEOUT-C area)
- **Rows.** z1, z2, z4 (carried dated by BP-R194). **Design.** closeout/designs/token-residuals.md.

### C9. Explain and diagnostics quality (WITNESS/DIAG/EXPLAIN area)
- **Rows.** EXPLAIN E13; DIAG tv4 unlocated SEM358, diagnostic/sf-default-body-application-unlocated,
  IO-1/2, D3-6 shape 2, backlog/DQ-14 (SEM117 vs SEM125); BorrowDiagnosticTests "scratch escape retained
  through a write token" no longer names the token and call (BP-R211); g4b2b3 SEM202 located at the whole
  `Main` (rev-residuals r4 P3-1); BP-R232's located SEM351 without a payload note.
- Also: the `defer` SEM202 primary span lands on the borrow statement instead of the reset (DIAG IO-4
  bare-block statement location; rev-final-s2 F3); BP-R232's SEM351 says "escapes" where nothing escapes (a11);
  BP-R144 per-arm forged-input pins (F8); ergonomics: a borrowed failure payload needs four facts, no
  `.SharedFrom`-style shorthand for failures (F11).
- Also (rev-final-s2 r2 N1-N3): `compiler/diagnostics.md:140` cites journal ids beside decision ids (FR1/FAIL-EXIT1
  suffice); SEM358 under an empty failure set says "outside the function's stated failure relation" where nothing was
  stated (name the owned-payload ceiling); SEM170's suspension advice for a generic `take a: List[T]` suggests
  `use retained = take a;`, which hits the C6 generic-use SEM164 false rejection (fix the advice with the C6 row).
- Also (rev-final-s2 r3): the BorrowedResultEscape SEM351 text (MirSourceDiagnostics.fs, DIAG-003 item 10) names the
  allocator when a heap-owned local's backing resolves to it ("'t' in 'Fill' escapes into 'l', which outlives
  'storage'"); name the owner local or fall back to "outlives what it borrows from"
  (diagnostic/sem351-heap-local-names-allocator-as-source).
- **Why deferred.** Diagnostic quality only (no verdict change).

### C10. Harness and evidence design (H area)
- BorrowBaselineReplayConsumerTests: a library-versioned replay collection, so a Std edit does not force a
  re-capture (BP-R234a); `integration-census-repin.py` misreads Theory variant ids as missing methods;
  `machine.ps1`: a per-run memory ceiling for probe compiles (the 45 GB blowup of 2026-10-21) instead of
  writers' `timeout` discipline.
- A stack-lifetime oracle: the runtime oracle is heap-only (T5.6 named limit), so a dangling STACK view (the
  BP-R248 copy-local span found by PLACES-W4 on 2026-10-21, a main miscompile) is invisible to oracle builds and the
  matrix; add a stack-poison mode (poison dead frames' locals) or an LLVM-level escape check for tests.
- BKI253 (the FN7 capsule cross-check) extended from result facts to retention, FR1 failure facts, forged Disjoint
  and deferred-template contracts, so each is refused as the producer's diagnostic (owner decision 9; BP-R244).
- FUZZ L2 (Reclaimed in the bki-relation target, declarations section) and the borrow-program generator parts of
  FUZZ L1-L3 (`tools/generate-borrow-matrix.ps1`): named gaps of the 2026-10-21 qualification (T5.6); L1/L3
  bki-relation parts landed test-only (PriorBackedBy, FN2/CRS1 exchange twin).
- The [dated record](../assessments/borrow-qualify-001/README.md)'s header still reads "skeleton, not a
  qualification" with all nine exit gates open; this sprint owns updating that header and the gate states from
  executed evidence (T5.6; rev-docs-1 F1).
- The census pins `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md` as `sourceFiles`
  (hashes and line numbers), so BORROW-PROGRAMME-CLOSEOUT-DOCS-001 left them unchanged: the PRECISION Status still
  reads "queued" and the plan's start sentence and sprint graph predate the landing. Update both and re-pin the
  census through its owning script in the same change, with the ledger run as evidence.
- Adjacent, lane L1 (not borrow): `fails A | B [noalloc]` parses the annotation list as generic arguments of
  the last member (SEM075; rev-residuals r2 P3-1).

### C11. Pre-rewrite internal errors (CLOSEOUT-NEXT3; owners lane C, G and L2)
- **What.** Four internal errors the programme found and proved pre-existing on main `6560eba58` (BP-R257 (c)). Each
  fails closed, with no wrong code, on a path the Std rewrite uses heavily. Each stub keeps its goal, its evidence and
  its done-when; this member owns them.
  - [BINDER-PARALLEL-REPLAY-001](BINDER-PARALLEL-REPLAY-001.md): CMP001 when a parallel body merge replays a type the
    target already holds (`BinderNodes.mergeTask`/`replayCore`); `BUK_JOBS=1` binds. Row
    `internal-error/binder-parallel-replay-duplicate-type`.
  - [CLOSURE-ENV-CONSTRAINTS-001](CLOSURE-ENV-CONSTRAINTS-001.md): HIR023 when a closure in a generic body captures
    an associated-type value (`ClosureBinding.environmentHeader` builds `Constraints = []`). Row
    `internal-error/closure-env-associated-constraint-HIR023`. C2's closure-capture route waits on it.
  - [OPAQUE-VIEW-TAKE-STORE-001](OPAQUE-VIEW-TAKE-STORE-001.md): MIR056 on a store through a taken opaque view.
    Row `internal-error/opaque-mutview-take-store-MIR056`.
  - [MATCH-BORROWED-MOVE-OUT-001](MATCH-BORROWED-MOVE-OUT-001.md): MIR032 instead of a located binder diagnostic
    (SEM207) for a match that moves a non-Copy payload out of a Look scrutinee. Row
    `internal-error/gi02-match-move-out-of-look-MIR032`.
- **Done when.** Each stub's done-when holds: valid probes compile and run 42 natively and in an oracle build, and
  invalid probes give the located diagnostic. Each probe becomes a regression that fails before its fix. The four
  census rows move from unassigned to C11 by script and close on executed anchors. Exit gate 2 counts them.
- **Why here.** They are not borrow defects, but the rewrite would hit each one. The sprint is the last gate before
  the rewrite, and the fixes are small and independent, so they start in the first wave.

## Acceptance
Every row above closed by script with executed evidence on the integrated tree, or re-argued as a residual
with a written REPAIR-versus-NEW verdict that the sprint's final reviewers accept; no new internal error;
full matrix snapshot with every move documented; S3 under the strict harness.

## Review plan
Tier C final review, at least three distinct surfaces (soundness of C1/C2/C5/C6 and C11; diagnostics C9 with the
buk-source-ergonomics lens; integration/harness C10). Member reviews for C1, C2, C5 (soundness-critical).

## Failure / split criteria
A member whose design is refuted twice stops with data and is re-designed by the coordinator (2026-10-21
lesson: three shape-list attempts on one invariant). A member not converged at the sprint freeze is ejected
under OR5 and its rows stay open and owned.

## Census list at landing
Filled from the PRECHECK re-triage of BORROW-FINAL-INTEGRATION-001: every open applicable census row the landing
carries, with its key, member (C1-C10; C11 for the four rows above), verdict and reason.

Re-triage of the final commit `6b12fb819` (anchor `final-int-retriage-6b12fb819`, evidence
`roadmap/assessments/borrow-final-integration-001/evidence/retriage-6b12fb819/`): 47 residual rows carried here (45
applicable rows from the re-triage, the non-census plan-disposition row of C4 (surface 3 r4 P3-2) and the surface 2 r3
C9 row), plus 138
programme-owned open rows (none reproduces a soundness or internal-error defect; their keys and states are in the census and
in that directory's retriage-report.json) and 208 unassigned rows the programme does not own. Verdicts are the rows' mechanism verdicts.

| Key | Member | Verdict | State | Reason |
| --- | --- | --- | --- | --- |
| `residual/token-allocator-or-look-claim-retained` | - | NEW | open | Executed by CLOSEOUT-C (closeout-c-record.md): q4, q5 and r4 run 42 natively and in a poison-quarantine oracle build, in source-path and published-art… |
| `residual/token-inside-aggregate-callee-store` | - | NEW | open | Executed by CLOSEOUT-C (closeout-c-record.md): i3, j1, j2, x11, x8, n1, n3, n4, n5 and z6 run 42 natively and in a poison-quarantine oracle build: the… |
| `residual/token-referent-buffer-backing` | - | NEW | open | Executed by CLOSEOUT-C (closeout-c-record.md): r3b runs 42 natively and in a poison-quarantine oracle build, both library modes: Peek2 never writes a,… |
| `precision/collect-into-list-template-iterator-backing` | C1 | NEW | open | NEW (BP-R268): since the CLOSEOUT-B merge c989e1308 (BP-R196 open-element template backing, CRS1 backing-only call retentions) the generic Std.Kernel … |
| `precision/element-backing-container-upper-bound` | C1 | NEW | reproduces (fail-closed) | BP-R230: element backing EB(C) is a new tracked body fact; T2.12c reads the container backing, an upper bound that rejects exchanged-out values valid … |
| `precision/is-bound-payload-reborrow-backing` | C1 | NEW | reproduces (fail-closed) | BP-R232: acceptance of the `is`-bound payload reborrow needs element or payload backing (new fact); today a located SEM351 (was MIR061). Carried to BO… |
| `residual/derived-write-scan-uncharged-capacity` | C1 | NEW | open | rev-final-s4 r2 F5: BorrowRecovery.parameterElementsWritten's derivedWriteSites scan and the reaches, elementStorage and rawOrigin walks are not charg… |
| `residual/bki253-extension-non-result-facts` | C10 | NEW | open | FN7, BP-R244: BKI253 cross-checks a capsule contract against its body for result facts only. A re-signed contract that drops a retention atom or an FR… |
| `false-rejection/concrete-look-source-stated-retention-read-as-access` | C2 | NEW | reproduces (fail-closed) | BP-R236i condition 3: a concrete Build(value: Resource ..) retaining value through the slot's stated backed_by(out, self) and returning out is rejecte… |
| `false-rejection/source-free-undescribed-template-own-backing` | C2 | NEW | open | BP-R235/BP-R236: a precompiled generic function whose result has its own facts and holds an open-typed element with no nameable source publishes no co… |
| `precision/opaque-holder-mutview-take-slot-SEM351` | C2 | NEW | reproduces (fail-closed) | NEW (MERGE 72, FINAL-FIX tw-r2): an opaque over Holder { M: MutView[Pair] } passed by take into an interface slot whose implementation stores a storag… |
| `residual/export-check-skips-non-explicit-backing` | C2 | NEW | open | BP-R236h fact 3 (defence in depth): BorrowExports.verifyResultContract skips the comparison for a non-Explicit result that can carry no borrow, so an … |
| `residual/stated-retention-look-source-read-as-access` | C2 | NEW | open | BP-R236h fact 2 (defence in depth): an interface slot's stated backed_by(out, self) on a Look source reads as an access borrow (MirRelationInference r… |
| `residual/trusted-stub-trap-body-plain-reading` | C2 | NEW | open | BP-R269 (rev-fix-36): MirSummaryScheduler.hasReturnExit treats a @trusted primitive stub whose source body only traps (Std.Runtime Scope.Spawn: `trap;… |
| `precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk` | C3 | NEW | reproduces (fail-closed) | BP-R222 (correction of BP-R221 for PLACES S2): a per-part value-flow pass over template bodies is a new mechanism; EL1's coarse reading of a template … |
| `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk` | C3 | NEW | reproduces (fail-closed) | BP-R222 (correction of BP-R221 for PLACES S2): a per-part value-flow pass over template bodies is a new mechanism; EL1's coarse reading of a template … |
| `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk` | C3 | NEW | reproduces (fail-closed) | BP-R222 (correction of BP-R221 for PLACES S2): a per-part value-flow pass over template bodies is a new mechanism; EL1's coarse reading of a template … |
| `plan-disposition/Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04)` | C4 | NEW | open | BA16b (BP-R167), BP-R221: overwriting a whole write-token local transfers its view restrictions to the carriers of its loans; a dependency transfer at the overwrite is a new solver fact. Today SEM202 (non-census provenance row; case rr23-token-var-reassigned-old-reborrow) |
| `precision/fail-exit-moved-take-input-landing-order` | C4b | NEW | open | NEW (MERGE 72, FINAL-FIX BP-R262c): the fail-exit inference landing of a moved Take input is order-dependent: when several derived-write joins replay … |
| `residual/budget-ceiling-mixed-change-look-drops-contract` | C4b | NEW | open | NEW (BP-R264 follow-up): the budget-exhaustion ceiling still drops the whole contract for a mixed Change+Look signature and holds no retention, so an … |
| `backlog/FR-05` | C5 | NEW | reproduces (fail-closed) | BP-R221: a closure that stores its Take input into a list it captures by Change retains into its environment, and a callable type states no retention,… |
| `backlog/FR-06` | C5 | NEW | reproduces (fail-closed) | BP-R221: a consumed `func take` environment is not read as a transfer source, because callers cannot follow a closure's captures into its result, so t… |
| `backlog/IE-40` | C5 | NEW | executed, not judged fixed | BP-R221: a closure failing with a borrow needs failure facts on callable types (decision FR1 covers functions and interface methods only); the borrowe… |
| `live-matrix-mark/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk` | C5 | NEW | executed, not judged fixed | BP-R221: a closure failing with a borrow needs failure facts on callable types (decision FR1 covers functions and interface methods only); the borrowe… |
| `qualification-residual/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk` | C5 | NEW | executed, not judged fixed | BP-R221: a closure failing with a borrow needs failure facts on callable types (decision FR1 covers functions and interface methods only); the borrowe… |
| `diagnostic/generic-return-take-list-without-visible-take-SEM120` | C6 | NEW | reproduces (fail-closed) | BP-R261b: NEW. BF-G3 ruling A reads a generic List[T] with T in MustDrop scope as policy-discharged (not MustDrop), so `use` (SEM164) and the MustDrop… |
| `false-rejection/BB1/fallible-take-sound-false-rejections` | C6 | NEW | reproduces (fail-closed) | Carried to BORROW-CLOSEOUT-002 C6 (rev-final-s3 r2 N4): the ten sound shapes need the general owner-location analysis (TakeConsumption summary, projec… |
| `false-rejection/BB2/partial-move-reclaim` | C6 | NEW | reproduces (fail-closed) | BP-R103/BP-R141: moving a field out of a taken owner whose other fields own storage needs path-sensitive carriers (PARTIAL-MOVE), a new mechanism; tod… |
| `false-rejection/free-function-generic-cleanup-lend-SEM095` | C6 | NEW | reproduces (fail-closed) | rev-final-fix-5 r1 (FINAL-FIX-5 member review, non-blocking): a free function taking Cell[T] whose @cleanup Close has a generic requires T: Lend is re… |
| `false-rejection/generic-use-policy-discharged-list-SEM164` | C6 | NEW | reproduces (fail-closed) | BP-R261a: NEW. BF-G3 ruling A reads a generic List[T] with T in MustDrop scope as policy-discharged (not MustDrop), so `use` (SEM164) and the MustDrop… |
| `false-rejection/keep3-aggregate-token-retention-sem174` | C6 | NEW | reproduces (fail-closed) | BP-R200: a write token inside a taken aggregate is not visible to the callee, so Keep3's store is rejected fail-closed (SEM174); general disposition t… |
| `residual/joins-class-d-retention-into-token-referent` | C7 | NEW | reproduces (fail-closed) | FN3 class D (BP-R114 left it open; JOINS design joins-d-b0.md): a callee storing through a write token held inside a Take or Look input needs a retent… |
| `backlog/DQ-14` | C9 | NEW | open | DQ-14: SEM117 versus SEM125 for one aliasing shape (the code chosen depends on the stage that finds it). Diagnostic quality only (the verdict is right… |
| `diagnostic/bp-r144-per-arm-forged-input-pins` | C9 | NEW | open | BP-R144: the unlocated suspension-conflict arms (ContextRequirement to UnprovenCrossingRequirement; NoSuspend, RetainedSharedBacking and ClosureEnviro… |
| `diagnostic/bp-r211-retention-token-and-call-unnamed` | C9 | NEW | open | BP-R211: since the derived-write join, the SEM351 report on scratch-claim-container-token-claim-call no longer names the write token and the Move call… |
| `diagnostic/bp-r232-reborrow-escape-wording` | C9 | NEW | open | BP-R232: the located SEM351 at an unpreserved backing loan says the payload escapes into storage, a result or a failure, though nothing escapes (a11, … |
| `diagnostic/bp-r255-replace-span-payload-escape-wording` | C9 | NEW | open | BP-R255: four replace-span-payload pins report SEM351 "escapes through this return" where the stated-contract SEM358 named the missing fact. The verdi… |
| `diagnostic/d3-6-prj032-attribution-shape-2` | C9 | NEW | open | DIAG D3-6 shape 2: a genuine located binder error is not kept beside PRJ032 for canonical Std packages. Diagnostic quality only (the verdict is right)… |
| `diagnostic/defer-reset-primary-span` | C9 | NEW | open | Final-review surface 2 F3: an invalidation inside a bare block's `defer` puts the SEM202 primary span (and the borrow span) on `let borrowed = Borrow(… |
| `diagnostic/g4b2b3-fail-change-param-aggregate-unlocated` | C9 | NEW | open | Re-described (final-review surface 2 F6e): the SEM202 is located at the `F(change h) catch` expression, not at the conflicting call `W(e.Span)` on tha… |
| `diagnostic/io-1-inline-call-origins` | C9 | NEW | open | DIAG IO-1/IO-A: per-value origins of inline calls and BA13 panic-free operations need an origin record; the original columns of the BA13 relabelled fi… |
| `diagnostic/j-renderer-pins-removed` | C9 | NEW | open | BP-R192 removed DIAG's joins-o1/o5/o6 fail copies and their three renderer Theory rows (J-1, J-5, J-6) when JOINS stage 2 admitted o5/o6; the renderer… |
| `diagnostic/sf-default-body-application-unlocated` | C9 | NEW | open | Re-adjudicated (final-review surface 2 F6a): the source-free application of an imported default body reports SEM358 without the generic-function ancho… |
| `diagnostic/sem351-heap-local-names-allocator-as-source` | C9 | NEW | open | rev-final-s2 r3: the BorrowedResultEscape SEM351 text names the allocator ('storage') as what a heap-owned local's store outlives (bp-r271-closure-heap-span-escape, its direct-store probe); main said the generic "outlives what it borrows from". Name the owner local or fall back to the generic text |
| `diagnostic/thread-scope-spawn-loan-origin-unnamed` | C9 | NEW | open | BP-R268: the four Thread Scope SplitAtMut conflict cells stay a located SEM202, but no longer name "the borrow taken by the call to 'Spawn'": WITNESS … |
| `residual/explain-e13-pricing` | C9 | NEW | open | EXPLAIN E13 (BP-R141): the timed like-route N>=5 window (fresh versus build-then-explain) needs the quiet gate protocol; its counters are done (E8: eq… |
| `residual/std-runtime-scope-spawn-contract-revisit` | Std note | NEW | open | BP-R269 (rev-fix-36), pre-existing: Std.Runtime Scope.Spawn[T,W](change self, take work) relies on today's Runtime model (a non-suspending child compl… |
