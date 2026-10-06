# Borrow checker re-review, consolidated (September 2026)

The one merged view of the two independent re-reviews of the borrow checker
after the relaxed borrow sprint (decisions BA5, BA7), both on main
`4a212765` (the same compiler code as `66aab7b5`, where the full suite passed
4869/4869):

- the **Claude re-review** (Claude Opus 5.5, the Claude MAX session):
  [borrow-re-review-2026-09.md](borrow-re-review-2026-09.md), with 62 probes
  in [borrow-re-review-2026-09-probes/](borrow-re-review-2026-09-probes/);
- the **GPT Astra re-review**:
  [borrow-re-review-2026-09-astra.md](borrow-re-review-2026-09-astra.md), with
  its key programs in
  [borrow-re-review-2026-09-astra-probes/](borrow-re-review-2026-09-astra-probes/);
- the **coordinator's light verification**: 10 of the Claude P1 probes
  (rr01a, rr02a, rr03b, rr04b, rr05a, rr06a, rr08, rr09a, rr10, rr12) run with
  `pwsh ./tools/borrow-matrix.ps1 run` on a Release build of `66aab7b5` (bukc
  identity `2b8033162175f9b7`): **all 10 reproduce as wrong code** (rr01a exit
  103, rr09a exit 0 from a dead-frame read, the other eight exit 7). The
  coordinator's report was local (`F:/Buk-worktrees/coord-verify-opus-run1/report.md`);
  its result is recorded here in full.

It also dedupes both against the open items of the
[borrow backlog](borrow-backlog-2026-09.md) (WC, IE, FR, DQ, CS, DOC, PP, TG
IDs). The executable plan that follows from it is
[BORROW-FIX-ROUND-001](../slices/BORROW-FIX-ROUND-001.md); the owner decisions
it needs are rows BA10 to BA18 (all ratified by the owner on 2026-09-28) of the
[decision log](../../development/decision-log.md). Written by Claude Opus 5.5
on 28 September 2026 (BORROW-RE-REVIEW-001, docs only, sprint mode).

**Probe path key.** `RR/` = `roadmap/assessments/borrow-re-review-2026-09-probes/`,
`AX/` = `roadmap/assessments/borrow-re-review-2026-09-astra-probes/`, `BL/` =
`roadmap/assessments/borrow-backlog-2026-09-probes/`, `BM/` =
`tests/borrow-matrix/`. A probe name is a file-name prefix. Every probe header
states the correct verdict, not today's, and runs with
`pwsh ./tools/borrow-matrix.ps1 run -Path <file or directory>`.

**Verified-by key.** **O**: compiled and run by the Claude re-review on
`4a212765` (every O P1 re-run by its lead). **A**: compiled (and run where
accepted) by Astra on `4a212765`. **C**: re-run by the coordinator on
`66aab7b5`. **B**: reproduced by the backlog on `f6db3b2d` and re-run by the
Claude re-review on `4a212765`. **R**: read only, or not re-run (the reason is
given).

**Group key.** The fix-round groups G1 to G11 of
[BORROW-FIX-ROUND-001](../slices/BORROW-FIX-ROUND-001.md). "Q" = queued
outside the fix round (a later spec or a precision proposal).

**Status key.** The status column tracks the current fix round. A finding is
fixed only after its cases pass on landed `main`; review or a local checkpoint
does not close it. The verification columns and overall verdict below preserve
the original re-review evidence. Current group progress is in the fix-round
[execution status](../slices/BORROW-FIX-ROUND-001.md#execution-status).

## 1. Overall verdict

**Not ready for the strict gates yet.** Both reviews agree that the sprint
held what it set out to fix (the audit's 26 holes stay fixed in every stored
spelling, one producer per fact for relations, access summaries, argument
authority and the downgrade), but the Claude re-review found **12 new
wrong-code classes** (RR-01 to RR-12, 30 programs), six of them sprint
regressions, on top of the backlog's 13 open wrong-code items. Astra found no
new wrong-code root cause; its P1 (A01) is a smaller program for the known
WC-10, and its most useful new finding (C01) is the same defect as RR-43,
found independently. The coordinator's re-run confirms 10 of the 12 new
classes on the final sprint build.

Open wrong code after deduplication: the 12 new classes plus the backlog's
13 open items (WC-07 to WC-19), where WC-16 and WC-19 are instances of RR-01
and RR-04, WC-12 shares RR-01's root, WC-08 is closed by RR-09's fact, and
WC-14 was not reached. Internal errors on valid code: 6 new (RR-13 to RR-18), B01
widening IE-04, and 27 open backlog IE items. The fix round is larger than
the backlog's G1 to G8 and gains three groups (G9 TokenReach, G10 MIR moves
and owner creation, G11 argument evaluation).

The strict harness returns only after the fix round, with the process
guardrail both reviews' evidence argues for: **a slice that turns any
rejection into an acceptance lists the newly accepted programs from a
before/after matrix snapshot, and its reviewer justifies each one** (every one
of the six sprint regressions would have shown up there).

## 2. Merged findings

Severity: **P1** wrong code (accepted, runs wrong), **P2** internal or
infrastructure error on a valid or invalid program, **P3** false rejection or
misleading diagnostic, **S** structure, test or tooling, **D** docs or ruling.
Owner lines are at `4a212765` and move with edits; the Claude report's table
(section 2) has the line-level detail and the fix sketches.

### 2.1 P1: wrong code

| ID (aliases) | Program in one line | Verified | Probe | Owning file / function | Group | Status |
| --- | --- | --- | --- | --- | --- | --- |
| RR-01 (WC-16, WC-12 root, RR-39) | a field or element store is no transfer: `c.V = h.V` copies an owned field out of a Look, `var`, `let` or `take` holder; `c.Span = h.Span` launders a downgraded token | O; C (rr01a exit 103) | `RR/rr01a` to `rr01h` | `Binding/BodyBinding.fs` `AssignmentStatement`/`FieldAssignmentStatement` arms bind the RHS without `bindOrdinaryTransfer`; `Mir/BorrowTokenReach.fs` stores list only `MirStoreLocal`/`MirSnapshotLocal` | G4a (binder), G9 (TokenReach half) | fixed: G4a `2c62dbd8` with G9 `c30188a0`; combined cases pass on main (87/87) |
| RR-02 (PP-15 refuted) | `if h.O is .Some(x)` twice on a `let` holder of an `Option[MutableSpan]` gives two exclusive tokens | O; C (rr02a exit 7) | `RR/rr02a` to `rr02c` | `BodyBinding.fs` `IsExpression` arm has no owner rule (unlike `match`, SEM207); `BorrowTokenReach.body` `moves` treats every pattern binding as a move | G4b (after BA10), G9 (`moves` half) | fixed: G9 landed `c30188a0` (`moves` half); G4b part 1 landed the binder half (BA10's shared form; a `take` binding out of a holder's field is SEM207). BA10's exclusive form under a `var` or Change holder is G4B2 |
| RR-03 | `var s = h.Slot; Inc(change s[0])` through a Look holder of a `MutView` writes | O; C (rr03b exit 7) | `RR/rr03a`, `rr03b` | `Mir/BorrowTokenReach.fs` `writeUse`/`storeUse` miss a Change pass of a place projected through a downgraded `MutView`; element form is an S3 regression | G9 | fixed: `c30188a0`, G9 cases pass on main (26/26) |
| RR-04 (WC-19) | a Take operand of a compiler-owned operation (`List.Add(take x)`, `OwnedArray.FromList(take l)`, SmallList, `Box.Create(take h)`) or a Take capture records only a read | O; C (rr04b exit 7) | `RR/rr04a` to `rr04e`; `BM/s5/box-create-take-live-span.buk` (known-failure) | `Mir/BorrowAccesses.fs` `takeAccess` used only by `addArgumentAccesses`; `addValueAccesses`, list/SmallList terminators, Box creation, the `MirClosedThunk` arm | G10 | fixed (G10, landed in this commit); g10 cases pass |
| RR-05 | `Shared.Create(take l)` drops the loans `l` carries | O; C (rr05a exit 7) | `RR/rr05a` to `rr05c` | `Mir/BorrowCalls.fs` `ownerCreation` → `BorrowForwarding.propagateCarriers`/`forwardRetentions`; rr05c since M7 | G10 | fixed (G10, landed in this commit); g10 cases pass |
| RR-06 | a kept Look argument place is written through an alias by a later argument (`F(a, Call(change c), 0)`, no `unsafe`) | O; C (rr06a exit 7) | `RR/rr06a`, `rr06b` | `Mir/MirLowering.fs` `bodyPassing`/`keepLentPlace`/`mayWriteRoot`, `Mir/MirParameterPassing.fs` `undetermined`; S1a regression | G11 | fixed (G11; respelling RR-06c, a Change of a projection of the root, now copy-sequenced) |
| RR-07 | a Change or lent Look argument is written through an alias by a later sequenced argument before entry | O only (not re-run by the coordinator) | `RR/rr07a`, `rr07b` | `Mir/BorrowArguments.fs` `carriedFacts`; no reservation from evaluation to entry in `BorrowSolve` | G11 | fixed (G11; with the alias-free last-argument BR-60 form; a slice-view respelling is a marked case) |
| RR-08 | `F(s, s.SplitAtMut(1))` gives two exclusive views of one element | O; C (exit 7) | `RR/rr08` | `Mir/BorrowCalls.fs` `compilerKnownLoan` has no `MirMutableSpanSplitAt` arm | G10 | fixed (G10, landed in this commit); g10 cases pass |
| RR-09 (WC-08 same fact) | a helper spawns a child capturing its own local into a `change scope: ThreadScope`; the child reads a dead frame | O; C (rr09a exit 0) | `RR/rr09a`, `rr09b`; `BL/fx01`, `fx02` (WC-08) | `BorrowAccesses.addStructuredChildReservations`; `Spawn` states no retention of the work in the scope; dead frame since M4 | G1b | fixed |
| RR-10 | a returned `[copy s]` closure drops its parameter's loan | O; C (exit 7) | `RR/rr10` | `Mir/MirRelationInference.fs` result sources do not follow `captureDependencies` into a returned `MirClosedThunk` | G2a | fixed |
| RR-11 | a scratch-allocated list captured by a returned `func take` closure is read after the scratch is reused | O only (not re-run by the coordinator) | `RR/rr11` (access violation) | no MIR fact ties scratch storage to its region (`BorrowCalls.compilerKnownLoan`, `BorrowTokenReach`); binder SEM329 arms in `BodyBinding.fs` | G10 | partly fixed (G10, landed in this commit): the MIR scratch-backing rule rejects the probe and the view-holding owners; owners that hold no view through retention, failure payloads and slot or callable calls fixed (G10B, landed in this commit); Change-parameter stores of backed owners, StringMap key backing, captured scratch allocators and the retirement of the binder's SEM329 arms are G10B2 |
| RR-46 | MIR lists call arguments in evaluation order (an `in` destination is evaluated last) but the borrow readers indexed them by parameter: with a leading `in storage` parameter, `First(in storage, s)` related its result to the wrong argument, so `a[0] = 7` under the live result was accepted | found and fixed in G10 (exit 7 on main `d2a40d33`) | `tests/borrow-matrix/g10/g10-leading-destination-result-borrow` (reject), `g10-leading-destination-computed-argument-valid` (42) | `Mir/BorrowCalls.fs` `callable` and the interface readings (`parameterOrdered`); `BorrowAccesses.addArgumentAccesses` | G10 | found and fixed in G10 (landed in this commit); the argument rule's evaluation order for such calls is G11's |
| RR-12 | a Look closure taken into a Scope child; the body writes the captured array | O; C (exit 7) | `RR/rr12` | `addStructuredChildReservations` (WC-11 family); R1 regression | G1a | fixed |
| WC-10 (AX-A01) | a closure literal passed as an argument issues no capture access: `Run(\|\| { x = 7; })` beside a live Look closure of `x` | B; A (smaller repro, exit 7) | `BL/fx04`, `fx05`; `AX/a01-*` (controls `a01-p42`, `a01-p10` reject) | `BorrowAccesses.addCallAccesses`, `BorrowIssue.issueCaptureDependencies`; WIP on R2b | G1a | fixed |
| WC-11 | a structured child's shared reservation ends at the place's last body use, not at the join | B | `BL/fx06`, `fx07` | `addStructuredChildReservations`; WIP on R2b | G1a | fixed |
| WC-14 | the Runtime Scope form (`MirScopeSpawn`) gives its captures no access at the spawn | R (no spelling reached it on main; R2b's reviewer reproduced it on the branch) | R2b branch probes | `BorrowAccesses` (`MirBinary(_, MirScopeSpawn, thunk)` is not a call) | G1a | fixed |
| WC-17, WC-18 | two `Handle(take scope.Spawn(…))` crash; a generic `Consume[E](take outcome: ThreadScopeOutcome[E])` traps | O (heap corruption, exit 103) | R2b and R8 branch probes | structured-child codegen (`LlvmConcurrency`), generic `ThreadScopeOutcome` cleanup | G1c, G5B | fixed (G5B: the generic fallible Take MIR057 rest) |
| WC-15 | moving a value between fields of a local by a Change pass, capture or `defer` loses the real source's loan | R (on the R3 branch's review probes; not re-run) | R3 worktree probes | `MirRelationInference` (sources join per local) | G2a | fixed |
| WC-07 | a generic conformance's inherent `Next` states a borrow while the slot says `.Independent`: admitted | B | `BL/s1a-p19` | `MirSummaryScheduler.refinementViolations` looks up only owned bodies and templates | G2b | fixed (G2B1: a binding target that is an application is checked as its template under the application's contract; SEM356) |
| WC-09 | a generic `Box[T]`/`Shared[T]` with a MustDrop `T` loses the obligation | B | `BL/fx03` | `OwnershipObligations` at instantiation | G3 | fixed (G3a, fail-closed): a Box/Shared discharge that reaches a MustDrop root without an exact cleanup is MIR055 (known-failure, pending the generic MustDrop model BF-G3); a payload with cleanup is closed by the discharge |
| WC-12 | a field moved into an aggregate literal (`Keep(Outer { B: o.B, N: 2 })`) double-reclaims | B | `BL/fx08` | binder aggregate-literal fields (RR-01's root) | G4a | fixed: `2c62dbd8`; G4a/G9 cases pass on main (87/87) |
| WC-13 | an owned array moved into an `Option` payload drops a live view's loan | B | `BL/fx09` | loans follow a moved owner (D-3 follow-up), `MirLowering.transferOwnedLocal` | G4b, G4B2A, G4B2C, G4B2B1, G4B2B2 | fixed (G4b: union case payload, `fx09`; G4B2A: struct fields, stores, temporaries, Change passes, closure captures and MutView stores, the 13 g4b cases and `tests/borrow-matrix/g4b2a`; G4B2B1: an explicit `IntoIter` local and the hidden iterator of `for x in take arr`, `g4b2a/i2`; G4B2B2: transitive iterator chains, a Next that moves a non-Copy element out under a live view, the List backing, `tests/borrow-matrix/g4b2b2`) |

### 2.2 P2: internal errors

| ID (aliases) | Program in one line | Verified | Probe | Owning file / function | Group | Status |
| --- | --- | --- | --- | --- | --- | --- |
| RR-13 (TG-12) | a recursive rotation through 6 view-struct fields: MIR061; with a borrow-capable Change parameter: MIR062 (budget exhaustion) | O | `RR/rr13a` to `rr13d` | `Mir/MirSummaryScheduler.fs` budget (`members * sources + 1`) and `ceiling`; `BorrowExports.weakensSource` | G2b | fixed (rr13d budget: G2B2) |
| RR-14 | `Get[T](change slot: T): T requires T: Copy` at `Span[u8]`: MIR061 | O | `RR/rr14` | P3c completion (`applicationRelations`/`completedReading`); B3 regression | G2b | fixed for a builtin view or span (G2B2; a Copy view struct stays marked) |
| RR-15 | generic applications keep `RelationDescriptor.unspecified` read as `[]`: MIR061/MIR062 | O | `RR/rr15a` to `rr15d` | `Hir/HirLowering.fs` (about :611), `MirSummaryScheduler.applicationContract`, `BoundaryRelations.relations Unspecified` | G2b | rr15a fixed (G2B2); rr15b, rr15d open (marked) |
| RR-16 | an interface slot with a `List` or `OwnedArray` parameter: HIR022 | O | `RR/rr16` | `Hir/HirCallContracts.fs` "unclassified interface metadata" fallback | G6A | fixed: G6A (only Box must be taken; List/OwnedArray lent) |
| RR-17 | returning a method-call view of a `use` owner: HIR047 | O | `RR/rr17` | `Hir/HirOwnershipVerification.fs` `verifyCleanupStatements` | G6A | fixed: G6A (SEM351); G6C: a returned Retain/Downgrade/Upgrade claim of a `use` owner is accepted (fresh claim; the owner's cleanup runs once) |
| RR-18 | `sel[0] = 7` on `[MutView[u8]; 2]`; `c.V = hs[0].V`: HIR004 | O | `RR/rr18a`, `rr18b` | binder element/field assignment (the RR-01 arms) | G4a | fixed: `2c62dbd8`; G4a/G9 cases pass on main (87/87) |
| IE-04 (AX-B01) | a Copy-bounded generic field or element overwrite (`h.V = v` with `T: Copy`): MIR057 | B; A (field, element, generic Span setter, source-free) | `BL/i11a`; `AX/b01-*` (control `b01-p43` accepts) | `MirFlowVerification.verifyFunction`/`retirable` via `MirFacts.summaryDispositionCopy`, which uses `CopyBounds.concrete` and drops the template's `T: Copy` | G5 | fixed: G5 (`retirable` reads the checked context's Copy bound); G5C (a generic Take of a Copy-bounded value on a failure edge needs no disposition row) |
| IE-05, IE-06, IE-09, IE-10, IE-14, IE-32, IE-33 | let moves, match-selected token fields, `[take t]` of a Look `t`, expression-bodied closures moving a Change capture, `is` on a borrowed owner or in a loop, generic let aliases, let owners of fields | B (new shapes by O) | `BL/i03a`, `vt01`, `vt02b`, `vt03`, `i01`, `ce01`, `ib01`, `il01` | binder `BodyState`/`PlaceBinding`, `MirLowering.transferOwnedLocal` | G4a (IE-33), G4b (IE-14 `il01`), G4B2 (rest) | partial: assigned IE-33 aggregate/tuple forms fixed in `2c62dbd8` and pass on main; IE-14's `il01` fixed by G4b part 1 (SEM123); IE-05, IE-06, IE-09, IE-10, IE-14's `ib01`, IE-32 and the IE-33 rest need G4B2 |
| IE-12, IE-13, IE-35, IE-36, IE-37 | MustDrop through panicking generics, inline takes, with-update, generic lets, owned temporaries | B | `BL/gp01`, `gp02`, `md01`, `md02` | `OwnershipObligations`, MIR disposition | G3 | IE-12 non-generic twin fixed (G3a: SEM170); IE-12 and IE-36 pending BF-G3 (marked); IE-35 fixed (G3B4: SEM118); IE-13, IE-37 open (G3b) |
| IE-16, IE-34, IE-38, IE-40 (MIR019) | provenance classification; nested element field Take; a closure in a `match` guard (LLVM002); `Box[List[u8]].Create` | B / R | `BL/rr01-raw-reconstruction` (IE-16) | `MirMaterialization`, `LlvmValues.addressOf`, HIR ownership | G5, G5B | IE-38 fixed: G5, and G5B (the `for`-element-over-Span respelling); IE-34 fixed on main before G5; IE-16 fixed: G5B (located SEM397) |
| IE-17, IE-18, IE-19, IE-20 | relation inference: MIR062/MIR061 on narrowing, tuple results, nested subslices; SEM019 | B (fixed on the unlanded R3 branch) | `BL/ri01`, `ri05`, `ri06`, `ri08`, `i10a`, `i10c`, `i22`, `i24`, `vt09*`, `ra02b` | `MirRelationInference`, `BorrowRecovery`, `BorrowForwarding`, `CallableContract.admits` | G2a | fixed (the IE-17 rest, generic Std applications: G2B2) |
| IE-23 | a generic conformance with `.Forwarded` and a borrowing inherent `Next`: MIR027 | B | `BL/s1a-p18` | P3b/P6 over generic conformances | G2b | fixed (G2B1: SEM356 at the member, also source-free) |
| IE-11 | a `no_panic` closure literal ceiling: HIR079 | B | `BL/i06a` | closure-literal ceilings | G6A | fixed: G6A (SEM309) |
| IE-29 | a source-free generic over `I.Item`: MIR019 | O (A4 a4-42) | Claude scratch only | generic projection over associated types | Q | queued outside this round |
| IE-31, IE-39, IE-40 (MIR062) | Runtime `Scope.Spawn` with a change-passed capture: HIR058; `Wrap(take f: func take()): func take()`: HIR026; a failing `Scope[Span[u8]]` body: MIR062 | R / O (IE-39 not reproduced in one spelling) | branch probes | HIR structured captures, HIR callable signatures, structured-body relations | G1c | IE-31, IE-39 fixed (G1C2); IE-40 open (G2a) |

### 2.3 P3: false rejections and misleading diagnostics

| ID (aliases) | Summary | Verified | Probe | Owner | Group | Status |
| --- | --- | --- | --- | --- | --- | --- |
| RR-43 (AX-C01) | an unannotated interface default body that forwards a borrow (`func Again(self): Span[i32] { return self.Get(); }`), even unused: SEM356; stating the relation works | O; A (independent) | `RR/rr43a`, `rr43b`; `AX/c01-*` (controls `c01-p48`, `c01-p49` accept) | the default body is compared against an empty slot contract: `MirSummaryScheduler.refinementViolations` (defaults leg) or slot completion in `DeclarationCompletion` (EL1 completion runs only for `DeclarationOnly`); S1a regression | G2b | fixed (G2B1: EL1 completes a slot with a default body too, decision RE3 amended; a result built over Self keeps its stated facts) |
| FR-03 (AX-C04, DQ-07) | a failure payload that transfers a borrow, e.g. `StringMap[Span[u8]].Add(…)` whose failure returns the value: SEM351 at 1:1 "in a closure" | B; A | `BL/f03`; `AX/c04-p51` | failure-payload relations: `BorrowExports.authenticateFailure` | G2b (P3, after the P2 items); moved out of G2B3 to a follow-up slice (coordinator ruling; marked `g2b3/fr03-*`) | open |
| AX-C02 (DQ-07, DQ-15 family) | a source-free (`.bki`-only) instance's SEM125 has range 0/0 and names "a closure" | A (in-process `.bki`-only driver) | `AX/c02-token-twice-source-free/` | `MirSourceDiagnostics.ruleDiagnosticsWith`; template origin through `MirMaterialization` | G7 | open |
| AX-C03 | SEM125 always advises "evaluate the argument in a separate statement", also where the loan is already let-bound and hoisting cannot help | A | `AX/c03-p22`, `c03-p23` | `MirSourceDiagnostics` (ArgumentBorrowConflict), `BorrowArguments` facts | G7 | partly fixed (G7a, landed in this commit: the advice says a hoisted view stays live and names `requires T: Copy`); conditional advice in G7b |
| RR-19 | a view field store into an older holder: SEM351 | O | `RR/rr19a`, `rr19b` | `BorrowIssue.collectLoans` (`MirStoreField`) | Q | queued outside this round |
| RR-20 | a `take self` slot cannot state `[backed_by(result, self)]`: SEM355 | O | `RR/rr20` | `DeclarationCompletion.fs` slot sources (Look and Change only) | G6 | fixed (G6B) |
| RR-21 | flow-insensitive downgrade rejects a write before a downgraded store (M8) | O | `RR/rr21` | `Base/TokenReach.fs` `solve` | Q | queued outside this round |
| RR-22 | `Inc(change mv.X)` on a `MutView` parameter: SEM122 | O | `RR/rr22` | `ArgumentBinding.mutableLocal`; only after RR-03 | G9 (last) | fixed: `c30188a0`, G9 cases pass on main (26/26) |
| RR-23 | a reborrow of a token local stays rooted through a whole store | O | `RR/rr23` | `BorrowIssue`/`BorrowPlaces` | Q | queued outside this round |
| RR-24 | a Copy read out of a `use` owner: SEM171 | O | `RR/rr24` | `BodyBinding.fs` `armedLocals` | G4a | fixed: `2c62dbd8`; G4a/G9 cases pass on main (87/87) |
| RR-25 | a helper spawning into a `change scope` without the same `fails E`: SEM039 | O | `RR/rr25` | `ConcurrencyBinding.structuredSpawn` | G1b | fixed |
| RR-26 | straight-line `var i` pair `Two(change a[i], change a[i + 1])`: SEM125 | O | `RR/rr26` | `BorrowAffine` | Q | queued outside this round |
| RR-27 | `i32.From(h.X)` on a Change parameter: SEM124 | O | `RR/rr27` | `ArgumentBinding.fs` (about :214) | G6 | fixed (G6B) |
| RR-28 (B2) | `defer { out = buffer[0]; }` with a constant in-bounds index: SEM168 | O | `RR/rr28` | effect table (panic-free rule) | Q (after BA13) | open |
| RR-29 (PP-16 refuted) | the template itself is checked for Look-before-Change; BA9(14) says per instance | O | `RR/rr29` | `BorrowArguments.checker`/`lentAuthority`; the ruling text | D (BA12); hint in G7 | open |
| RR-30 (DQ-01, DQ-02, DQ-14) | "Box" wording for a List; `Pick(take arr, arr)` SEM117 (DQ-14, S2 regression); SEM168 names no operation; affine SEM202 floods at the header | O | `RR/rr30a`, `rr30b` | `BodyBinding.fs` `isBox` arm; DQ owners | G7 | partly fixed (G7a, landed in this commit: rr30a SEM149 names the owner's type and an admitted spelling; one SEM202 per source conflict); DQ-14 (rr30b), SEM168 naming and the header anchors in G7b |
| RR-31 | `for x in hs { let t = x.Span; t.Count() }`: SEM206 | O | `RR/rr31` | binder alias of a token field of a View item | G6 | open |
| RR-44 | a forged capsule relation fails closed as a user SEM358 at the consumer's `main.buk:1:1` | O | Claude scratch (`a4-summaries/hand/h3`) | capsule re-verification reporting | G7 | open |
| RR-45 | `IdS(Call(\|\| b.Bytes.AsSpan()))`: SEM354 (the only non-ok family of 7,400 generated programs) | O | `RR/rr45` | SEM354 computed-argument check | Q | queued outside this round |
| FR-11, FR-12, FR-13, OOS-02 | `Eat(take a.AsSpan()[0..2])`; grouped receivers; `state.Bytes.AsMutableSpan()` on a Change parameter; `[access …]` after a result type does not parse | B | `BL/f18`, `f19a` | `Syntax.splitEffects`, member resolution | G6 | fixed (G6B) |
| FR-14, FR-25 | in-place narrowing in a loop returned: SEM351; a view through an element index: located SEM124 | B | `BL/ri02` | `MirRelationInference`, `BorrowRecovery` | G2a | FR-14 fixed; FR-25 (binder SEM124) to G5 |
| FR-15, FR-16 | an opaque view wrapper returned by a conformance member; a union coerced to a callable type | B | backlog rows | refinement (P6) | G2b (capacity); G2B3 | fixed |
| FR-27 | `take p with {…}` moving two or more non-Copy fields: SEM118 | O (A7) | Claude scratch (`a7-rulings`) | with-update transfer (binder) | G3 (after BA14) | fixed (G3B4: destructure-and-rebuild shape) |
| FR-28, DQ-04, DQ-20 | a Look capture of an outer span through a Scope body: SEM202 at the body closure; Scope conflicts name `scope`; the closure-literal SEM202 text is generic | B | backlog rows | structured children | G1a | open |
| DQ-01 to DQ-03, DQ-14 to DQ-19 | duplicate SEM202, header anchors, read-conflict wording, generic-instance names, SharedTokenWrite wording and anchors | B | `BL/dg01`, `d06` | `MirSourceDiagnostics` | G7 | partly fixed (G7a, landed in this commit): DQ-01, DQ-03, DQ-19 and DQ-16 (read wording, SharedTokenWrite text) fixed; DQ-02, DQ-14, DQ-15, DQ-17, DQ-18 in G7b |
| AX-D5 | Astra's precision proposal for BA9(6): a let-move of a token need not move its referent's loans (`let n = m;` then only read `r`) | A (SEM202 today, as ruled) | `AX/d5-p16` | a semantic change | Q (BA16) | open |
| AX-D6 (PP-02) | field-precise closure capture (`h.M` captured, `h.N` changed): SEM202 | A (as ruled) | `AX/d6-p04` | a semantic change | Q (BA17) | open |

### 2.4 Structure, tests and tooling

| ID (aliases) | Summary | Verified | Owner | Group | Status |
| --- | --- | --- | --- | --- | --- |
| RR-32 (CS-27) | the BA3 scanner misses compiling catch-alls (`\| _other -> ()`, one-line matches, partial tuple wildcards) and mis-keys arms | O (injection) | `tests/Buk.Tests/FactProducerGateTests.fs` | G8 (before the strict gates return) | fixed (G8A; the CS-27 duplicate-traversal check is backlog) |
| RR-33 (CS-01) | four producers of the fixed-array element place answer four ways; `readPlaces \| _ -> []` | O | `BorrowAccesses`, `BorrowAffine`, `BorrowCalls`, `MirSummaryScheduler` | G10 | fixed (G10, landed in this commit): one element-place function; BorrowRecovery residual implemented in this PR, [evidence](borrow-owner-integrity-001/README.md) |
| RR-34 | allowlist reasons stale or wrong; reachable fail-open arms (`compilerKnownLoan`, `writeUse`) | O | `FactProducerGateAllowlist.fs` | G8 (after G9/G10 empty the reachable arms) | reasons fixed (G8A); the "open:" arms remain for G9/G10 |
| RR-35 | the gate does not scan `MirCleanupVerification`, `MirValueVerification`, `MirTransforms`, `MirContracts`, `MirCallContracts`, `Provenance`, `MirAuthority`, `MirMaterialization`; size rule skips five binder files | O | `FactProducerGateTests.fs` | G8 | fixed (G8A) |
| RR-36 (CS-25) | four copies of the exclusive-operator classification disagree (`SplitAt`, `AsPointer`, `MirSpanNext`) | O | `compilerKnownLoan`, `BorrowTokenReach.writeUse`, `MirOperation`, `addValueAccesses` | G10 | fixed (G10, landed in this commit): one exclusive-operator classifier; unary place handling now reads the total classifier in this PR, [evidence](borrow-owner-integrity-001/README.md) |
| RR-37 | the SCC fixed point replaces instead of joining the iterate; `adoptSlot` not monotone | O | `MirSummaryScheduler.fs` | G2b | open |
| RR-38 | mutant m3 (split child without its exclusive parent loan) survives the S3 sample's fixed core; no mutation script | O | `tests/borrow-matrix` | G8 | open |
| RR-39 | no MIR verifier rejects one storage owner copied into two carriers by a field store | O | `MirFlowVerification`/`MirCleanupVerification` | G8 (defence in depth, after G4a) | implemented in this PR: [BORROW-OWNER-INTEGRITY-001](borrow-owner-integrity-001/README.md), independent MIR056 plus separate MIR032 availability |
| AX-H1 | the matrix's "source-free" `main.buk` + `lib.buk` cases build through a source-path dependency, never `.bki`-only | A (read `New-CasePackage`, `Invoke-MatrixCaseSteps`) | `tools/borrow-matrix.ps1` | G8 | open |
| matrix dimensions | the generator cannot express a field or element store, an `is` binding, a Take into a compiler-owned operation, a write in a non-last argument, a helper receiving a scope, or scratch storage; that is why 7,400 programs found none of the new P1s | O | `tools/borrow-matrix.ps1` generator | G8 | open |
| CS-15, CS-17, CS-18, CS-19, CS-26, CS-28, other CS | duplicated predicates (`canCarryBorrow`), the lent-authority table twice, two type-parameter sets, MIR033's own place walk, duplicate traversals | B; O (C2) | per item | G8 | finite [reconciliation](borrow-owner-integrity-001/README.md): shared carrier guard/lent table and cleanup traversals implemented in this PR; residual CS-15/18/19/26/28 owned by [BORROW-STRUCTURE-FOLLOWUP-001](../slices/BORROW-STRUCTURE-FOLLOWUP-001.md); other CS open |
| TG items, DOC items | as the backlog lists them | B | per item | G8 | open |

### 2.5 Docs and rulings

| ID | Summary | Group | Status |
| --- | --- | --- | --- |
| RR-40 (DOC-02, DOC-11) | `compiler/borrow-solver.md` claims a later writing argument is SEM125 (false: RR-07), a stale `BorrowCalls.callable` sentence, and the P2/P4 snapshot design versus S1a's kept places (RR-06) | G8 (with G11) | open |
| RR-41 | BA9(14) says per instance; the code checks the template; BA9 and PP-15 rest on RR-02's false premise | decision rows BA10, BA12 | BA10/BA12 ratified; G7 wording pending |
| RR-42 | `op.Abandon()` of an Operation holding a span, then a write, is accepted (since M4) while `language/async-execution.md` says Abandon keeps pending loans; a view of the suspending function's own local across its own `await` is SEM349 | decision row BA15; a latent-case corpus pin in G8 | BA15 ratified; G8 pin pending |

### 2.6 Astra ID map

| Astra | Consolidated | Note |
| --- | --- | --- |
| A01 | WC-10 | a smaller repro; argument-pair checking cannot fix it (one explicit argument; the conflicting loan predates the call) |
| B01 | IE-04 | widened from arrays to fields, a generic Span setter and the source-free setter; root in `summaryDispositionCopy` |
| C01 | RR-43 | same defect found independently; Astra's diagnosis (slot never completed because EL1 completion runs only for `DeclarationOnly`) complements the Claude one |
| C02 | new P3, DQ-07/DQ-15 family | needs a `.bki`-only build to show |
| C03 | new P3 | diagnostic advice |
| C04 | FR-03 (DQ-07 location) | moved into the fix round (G2b) because a StringMap of views is ordinary code |
| harness gap | AX-H1 | new; tooling |
| decisions 1-4, 7-10 | agree with the rulings | no change |
| decision 5 | BA16 (ratified: keep) | precision proposal on BA9(6) |
| decision 6 | BA17 (ratified: keep) | precision proposal (PP-02) |

## 3. What held

Both reviews, independently:
- **The audit's 26 holes stay fixed** in every stored spelling: the store
  (`pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix`, 655
  programs) gives 595 ok, 58 unsupported, 2 marked known failures (WC-19,
  LNK006), 0 new wrong code or internal errors (O).
- **Generated programs**: `-Selection triples -Twins` (5,900 cases, 4,436
  twins) and a 1,500-program sample gave no wrong code, no internal error and
  no twin mismatch; every non-ok generated case is the RR-45 family (O). Astra
  stopped its pairs run after 28 outcomes (not a pass).
- **One producer per fact**: relation contracts and access summaries (MIR
  only), argument authority (`Buk.Base.ArgumentAuthority`), the OD2b reach
  (`Buk.Base.TokenReach`), the capture-demand walker, the ownership catalog
  and effect table, one MIR traversal (O).
- **The rulings** of BA9 are sound except where section 2.5 and the proposed
  rows BA10 to BA17 say otherwise; Astra agrees with its decisions 1 to 4 and
  7 to 10 (copy sequencing, SEM125 for one call's conflicts, all-mode
  rejection of downgraded tokens, no retention by bodyless slots, BA1 Take
  transfers, Look captures borrow, transitive MustDrop).
- **Areas probed with no new finding**: deferred uses, `await` and
  cancellation, Shared/Weak/guards, iterators, temporal identity,
  invalidation, recursion (about 80 Claude programs); Copy sequencing,
  captures, OD2b, one-call authority, retention, recursive relations, indices
  and split backing, defer, Box/Shared/Weak/List retention, Thread and Runtime
  Scope positives, a concrete forwarded iterator relation (Astra's
  `targeted-*`, `closures`, `boundaries-run`, `defaults` runs).
- **Build identity**: cold, warm and fresh builds give identical diagnostics;
  forged store entries fail closed except the documented producer-trust
  boundary for non-generic exports (O, section 3.1 of the Claude report).
- **Function size**: no `Borrow*`/`MirBorrow` function over 150 lines (O).

## 4. What was not verified

- **RR-07 and RR-11** were run by the Claude re-review only; the coordinator
  did not re-run them. **WC-14** had no reachable spelling on main; **WC-15**
  and the R3 and R2b branch probes were not re-run; **IE-39** did not
  reproduce in one spelling.
- **Source-deleted imports** cannot be built with today's tools (`bukc
  package` refuses a library); Astra's in-process `.bki`-only driver is the
  only such evidence (C02 and three consumers), and the matrix's source-free
  cases do not prove `.bki`-only behaviour (AX-H1).
- **Neither review ran the corpus or the full suite**; main's full suite
  passed 4869/4869 on `66aab7b5`. Mutants ran only against the S3 sample's
  fixed core, not the corpus.
- **Coverage limits**: C2 sampled 25 of 182 allowlisted arms; S4's moved
  functions were not diffed one by one; the "twice" D1 rows BR-01, BR-02,
  BR-21, BR-87 were not re-verified; RR-09's fix sketch (a Spawn retention
  fact) is reasoned, not prototyped; RR-13's failing ceiling fact and RR-15's
  swallowed error are not localized; foreign declarations were not probed;
  the in-process engine was not run against the same programs; Astra ran no
  triples, no forged-projection campaign, no budget exhaustion and no
  multi-target run, and its Scope coverage is limited to outer captures.
- **Local-only evidence**: the Claude re-review's ~560 further programs
  (`F:/Buk-worktrees/borrow-re-review-001-scratch/`), Astra's full evidence
  directory, the coordinator's run directory and the deferred branches'
  `.buk/reviews/` handoffs are on the reviewing machine only. The handoffs are
  copied into [borrow-deferred-handoffs/](borrow-deferred-handoffs/).
