# PERF-IDENTITY-001 member MIRID: completion matrix

Member MIRID of [PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md): T4.5
(function-local MIR identities; per-function work capture). The `MirFunction` stable
key is SYMBOLS' (R3). Branch `slice/perf-identity-001-mirid`, base `68061041`. Tier C;
review surface: MIR model identities and work accounting (pre-review after M1, R4).
Binding: spec T4.5, plan §4.3, §5, §10.1, §10.5, journal rulings R0-R17, the packet,
the coordinator's Phase A constraints (C1-C4 below). mirWork base 5,925,947
(`numeric-policy -Strict`, Production).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Design note (Phase A, read only, at `68061041`)

### Facts read

Allocation of MIR identities after HIR (file:line at `68061041`):

| Kind | Where | Scope today |
| --- | --- | --- |
| LocalId (HIR locals) | binder `SemanticContext.addLocal` (`NextLocal`, `SemanticContext.fs` 287-290) | package-wide (FRONT's) |
| LocalId (MIR temporaries, guard copies) | `MirLowering.lowerProgram` `localContext`/`allocateLocal` 5615-5630 (frontier `reserveLocalsThrough` over every body, template and application local); used by `lowerFunction` (344; 594, 1048, 1114, 1156, 1213, 1533, 2387, ...; `renameGuardCopy` 584-602) | package-wide |
| LocalId (retained lowering) | `lowerBody` 5838-5884: a hit requires `FirstLocal` = next frontier and replays `LocalCount` allocations | package-wide coupling |
| LocalId (application snapshot copies) | `lowerProgram` 6228-6232 (`templateSnapshots` 5972-5985) | package-wide |
| LocalId (discovered applications) | `MirMaterialization.concreteFunctionApplication` 1684-1694 (comment relies on "the global LocalId frontier"); instantiation frontier `MirTransforms` 1171-1187 | package-wide |
| LocalId sentinels | `Provenance` 425 (-1), `BorrowIssue` 48 (-2), `MirContracts` 1881-1882 (-1); `MirContracts` 107-140 rejects negative source ids | constants, unaffected (start stays ≥ 1) |
| LocalId (LLVM cleanup thunk) | `LlvmCallables` 262 `LocalId.create (FieldId.value field)` in an isolated per-thunk table | per thunk, unaffected |
| BlockId | `MirLowering.createBlock` 544-551 (`drafts.Count`, from 0); `MirTransforms` 3035-3097 (max + 1); `prunePanicExits` 817-822 leaves gaps | **already per function** |
| PointId | `MirFacts` 479-486, 636, `withPlannedPoints` 658-674 | **already per function** |
| LoanId / OriginId | `state.NextLoan` reset per function (`MirBorrow` 338-363, `BorrowRecovery` 320-326); allocated in `BorrowIssue`, `BorrowForwarding`, `BorrowAccesses`, `BorrowRecovery` | **already per function** |
| SharedClaimId / BackingId | per `Relations.solve` (`BorrowSolve` 219-229) | per solve |

Cross-function links (helper audit; all multi-function tables carry `FunctionId`):
closures (`MirClosedThunk`; closure bodies use fresh parameters, `BodyBinding`
3489-3532), `closureCaptureParameters` (`Map<FunctionId, Set<LocalId>>`), callback
recovery graphs (`Dictionary<FunctionId, _>`), defer thunks (`MirDeferredThunk`, by
argument position), async plans and LLVM async tables (`(FunctionId, LocalId)`,
`(FunctionId, BlockId)`), `PointOrigins` (`FunctionId * BlockId * int`), cleanup
authority, reclaim plans: **safe** under function-local locals. Real risks:

- R-a: three template→instance local maps fall back to the raw id when unmapped
  (`MirMaterialization` 2574-2575 `Option.defaultValue localId`; `BorrowModel`
  498-518 `boundaryLoanProgram`; `BorrowDiagnostics.sourceOrigins` 93). Safe today only
  because ids are package-unique; with function-local ids an unmapped template local
  silently names an instance local.
- R-b: instance blocks keep template `BlockId`s and diagnostics locate instance
  `(block, index)` against template source rows (`BorrowDiagnostics` 95-113) — unchanged
  because blocks are not renumbered (C1).
- R-c: later-phase conflicts are located against SemanticGeneric source maps sealed by
  `MirAuthority` 1186-1192 (source tables and `ApplicationLocals` equal across phases):
  renumbering must happen at lowering, before the seal.
- R-d: `BlockId` values reach the async ABI digest (`RuntimePlan` 1314-1315, `LogicalState
  of BlockId`) and from there `__buk_async_abi_`/companion symbols and library anchors:
  blocks are not touched (C1). The digest's frame fields strip `LocalId`
  (`frameRoleIdentity` 1268-1272: `RetainedLocal _ -> "retained"`); frame field order
  follows parameter/declaration list order and `LocalId` rank.
- Order uses keyed by `LocalId` within one function (`RuntimePlan` 1100, 1350;
  `LlvmFunctions` 370-371; `MirAsync` 325, 455, 618, 658, 703, 729; `Relations` 512):
  preserved by a **rank-preserving** renumbering. Alloca and block emission follow list
  order (`LlvmFunctions` 137, 486-503). LLVM value names (`local_N`, `bbN`, ...) reach
  only `.ll` text (no debug info), never object bytes.
- Diagnostic text with local numbers: internal verifier messages MIR032 (`retired local
  N`), MIR052 (`local #N`), MIR055 (`owner N`, `local#N:name`)
  (`MirFlowVerification` 492, 2655, 3582; `MirAsync` 1994; `BorrowSolve` 92). Corpus
  expectations are IDs and positions only; `CorpusTests.internalIdentities` already
  rejects user diagnostics that show `#N`; unit tests assert only the `MIR052 local #`
  prefix (`AsyncExecutionTests` 1020/1241/1272, `BorrowRelationTests` 3072/3081). The
  full-diagnostics comparison (parent vs head, message text included) is the proof
  (C4); any user-visible change becomes a QUESTION.
- `MirIdentityRename` (`MirLowering.fs` 23, private) already renames every local in an
  instruction/terminator for guard copies (`renameBlocks` 575-581): the one existing
  local-renaming owner.

Work (helper audit, coordinator correction): mir-work is all unit charges
(`checkWork: unit -> unit` from `CompilerSession.checkMirWork`/`CompilationHost` /
`PackageCompilation`, `executor.CheckWork`); crossing `MaxMirWork` is the latched
`CompilationCapacity {Key = innermost query name; Limit; Maximum; Observed}`
(`QueryExecutor.CheckCapacity`, first crossing of any limit); the MIR061 variants are
per-analysis local counters, deterministic per function. `QueryExecutor.CaptureWork`
(nests; observes all work) / `ReplayWork` (unit runs clamp at the same first unit) are
the one trace owner (`WorkCharge` lists); no caller in `Buk.Mir`. No per-function
attribution exists. **Defect**: retained `LoweredBodies` hits replay only local
allocations, not the `checkWork` charges `lowerFunction` made (patterns:
`patternVariants`/`childVariants` 1335/1352, `PatternCoverage.reachable` 2356), so a
retained candidate with a pattern-bearing body charges less mir-work than recomputation
(R11 violation; the existing QueryTests case has no patterns).

### Owning mechanisms (proposed)

1. **Function-local LocalIds, owned by MIR lowering** (FRONT keeps the binder's
   package-wide HIR locals; FRONT2 may make them body-local later, which turns step (b)
   into the identity). Per lowered function F (body or template):
   - (a) one per-function allocator `MirLocalNumbering` (new, `MirModel.fs`, MIRID's
     region): numbering starts at 1 (binder convention; sentinels stay negative);
   - (b) F's HIR locals (`Hir.bodyLocals` ∪ parameters ∪ pattern locals) get ranks
     1..h in ascending HIR id order; temporaries and guard copies get h+1.. in
     allocation order. This is exactly today's relative order (HIR locals < temporaries,
     temporaries in allocation order), so every `LocalId`-ordered use inside F keeps its
     order and objects stay byte-identical. The order depends only on F's own HIR body
     (binder order within one body).
   - Implementation: allocate temporaries function-locally from h+1 and map HIR locals
     through F's rank table, applied once at the end of `lowerFunction` through the
     existing `MirIdentityRename` walker (made the single local-renaming owner; extended
     to parameters, await plans, closure sites and the source tables). Price against an
     at-source variant (map at each HIR-local read in lowering) and keep the cheaper
     exact one.
   - Program tables built from HIR in `lowerProgram` (`sourceLocals`,
     `sourcePatternLocals`, `sourceLocalOrigins`, `templateSnapshots`) go through F's
     map. Application locals (`MirFunctionApplication.LocalIds`, `ApplicationLocals`):
     template side through the template's map; copy side ranked within the application
     (HIR copy ids ascending, then snapshot copies in order), so an instance's numbering
     equals today's relative order. `concreteFunctionApplication` numbers its copies
     1..n in list order (its allocations were monotone in that order).
   - Deleted: `lowerProgram`'s package-wide `localContext` frontier and
     `reserveLocalsThrough` use, `LoweredBody.FirstLocal`/`LocalCount` and the
     allocation-replay loop, the `lowering-replayed-locals` counter, the instantiation
     and materialization frontier advances (`MirTransforms` 1171-1187,
     `MirMaterialization` 1684-1694) and their "global LocalId frontier" comment;
     MIR no longer advances `Context.NextLocal`.
   - Blocks, points, loans: **done by construction** (C1); not renumbered, not densified
     (`prunePanicExits` gaps stay: the async ABI digest reads `BlockId` values).
2. **Fail closed first (C3)**, as its own commit before the renumbering: the three
   unmapped-local fallbacks become invariant failures (`invalidOp` naming function and
   local), with a test that injects an application mapping missing one template local.
3. **Per-function work segments on the Query.fs owner.** A `MirWork` capability replaces
   the bare `checkWork` at the MIR admission entry points (internally the threaded
   `checkWork: unit -> unit` is unchanged): `Check`, `CheckVerify`,
   `Capture: (unit -> 'T) -> 'T * WorkCharge list` (= `executor.CaptureWork`) and
   `Replay: WorkCharge list -> unit` (= `executor.ReplayWork` + raise on capacity). A
   phase product carries `MirWorkTrace = MirWorkSegment list` (owner `Function of
   FunctionId` — SYMBOLS' stable key once merged — or `Program of phase * label`;
   charges = `WorkCharge list`), in canonical order = today's serial processing order
   of that phase. Traces live beside the admitted phase products (MirAdmission), not in
   `MirProgram`, so they never enter a fingerprint. Serial Sprint 4 captures by
   observation (charges still reach the request as today), so totals and the first
   crossing are identical by construction; the merge property Sprint 5 needs (replaying
   the segments in canonical order reproduces totals and crossing) is proved by test.
   Sprint 5 swaps observation for a detached recorder of the same `WorkCharge` format
   (Query.fs owner; the executor is single-threaded).
   - Segments wired here: lowering per body/template (+ `Program` segments for the
     body-wide lazies `materializedApplicationsWithWork` 6595 and `semanticPlannedUses`
     6605 when forced at a fixed point; if a lazy is forced conditionally inside a
     function today, it stays in that function's segment and is listed for MIRQ);
     transforms per function where the transform maps functions (instantiate,
     specialize, primitive, codegen-ready), program-wide parts as `Program` segments.
   - Retained lowering hit replays the body's captured segment (`Replay`): closes the
     defect (failing-before regression).
   - Contract inference per SCC: `dependency(SCC)`; phase 1 records the scheduler call as
     one `Program` segment; SCC (or INT) wraps each component with the same `Capture`.
   - Verification per function: the loop is in `MirVerification`
     (`verifyScopedWithStructures` 1051-1193, DIAG's selection region): I need one
     segment hook around `verifyFunction` (QUESTION Q2); program-wide verification
     (materialization 187-240, `invalidInterfaceMetadata`, the lazy shared
     `BoundaryLoans`) is a `Program` segment where its forcing point is fixed.

### Contracts with other members

- SYMBOLS: adds `MirFunction.StableKey`; I touch no `MirFunction` field. Segment owner
  keys switch from `FunctionId` to the stable key at integration (INT).
- DRIVER: the MIR entry points take `MirWork` instead of the bare `checkWork` closures
  (call sites: `CompilerSession` 150-154, `CompilationHost` 210-222, `PackageCompilation`
  591-610, `SourceFreeCompilation` 443, `CompilationDriver`). Q1.
- DIAG: `MirVerification` per-function segment hook (Q2); message texts unchanged.
- SCC: per-SCC segments via `MirWork.Capture` (dependency(SCC), integration).
- FRONT/FRONT2: HIR locals stay package-wide; nothing asked.
- MIRQ: consumes per-function lowering/transform segments and the program-segment list.
- AUDIT: comparator over MIR identities is integration-only.

### Tests (new file `MirLocalNumberingTests.fs`, `Slice=mir`, affinity rule)

- Dense and rank-preserving: every function's locals lie in 1..n, HIR locals before
  temporaries, ascending HIR order kept; reflective completeness check (every `LocalId`
  reachable in a `MirFunction` belongs to its numbering).
- Stability: inserting an unrelated function before another leaves the other's
  `MirFunction` structurally equal (modulo `FunctionId`/`BodyId`, which SYMBOLS/FRONT own).
- No cross-function collision: native runs of programs where two functions share local
  numbers through closure capture, async frames (await across both), defer/cleanup
  thunks and generic instances (expected stdout/exit).
- Fail-closed maps (C3): unmapped template local is an invariant failure (three owners).
- MIR dump goldens: recomputing diff (below).
- Capacity: a program near `MaxMirWork`: same `CompilationCapacity` (Key, Limit, Maximum,
  Observed) at parent and head for maxima total-1, total, total+1 and a midpoint; replay
  of the concatenated segments in a fresh request reproduces it.
- Segments sum and concatenate to the phase's request trace for bsum, Std.Kernel and a
  corpus sample (sequence equality, not only totals).
- Retained lowering with a pattern-bearing body: candidate mir-work = recompute
  (fails at the parent).

### Pricing and evidence plan

- mirWork: `numeric-policy -Strict` at parent and head: **identical** (any change is a
  defect).
- Time (indicative, R13): 50k one-shot CLI (`BUK_HOST=0`) A/B interleaved N ≥ 5 at parent
  and head; `scale` allocation column; the renumbering pass and the capture overhead
  priced separately (uncommitted instrumentation).
- Goldens (R8): existing sealed-MIR goldens (t1-4, t1-5, t1-6, t3-2, t3-3, t3-7, t3-fp1
  and their overlays) move by renumbering only. Proof: an experiment worktree at the
  parent applies the head's renumbering as a post-pass to the parent's MIR and recomputes
  every golden; equality with the head's values (counts by golden and phase) shows the
  delta is renumbering only. Q3 decides how the member branch keeps those tests green.
- READY evidence: whole corpus, `Category=BorrowMatrixSample`, MIR verifier, hostile and
  native suites, `PerfParity`, `Slice=architecture`, FactProducerGate, full-diagnostics
  comparison parent vs head (messages included), `check`.

### Risks

- A local site missed by the renumbering names another local (wrong code): mitigated by
  one renaming owner, the reflective completeness test, the MIR verifiers, and C3's
  fail-closed maps.
- Order-dependent output: rank preservation; object parity goldens (t1-7, t1-11, t2-1).
- Retained proof caches compare structurally (`MirBorrow` certificates): more hits after
  stabilization; exactness rests on their existing full-input comparison.
- Tests pinning `.ll` text or raw local numbers: migrate with a listed delta.

### Questions sent at Step 0

- Q1 (DRIVER call sites): the `MirWork` capability changes ~6 call-site lines in
  DRIVER files; recommend MIRID edits them minimally (DRIVER restructures around them),
  else integration-only.
- Q2 (DIAG region): one segment hook around `verifyFunction` in
  `verifyScopedWithStructures`; recommend MIRID adds the hook (no selection change).
- Q3 (goldens on the member branch): recommend MIRID adds overlay goldens
  `t4-5-over-<golden>.json` computed by the recomputing experiment and chains them in
  the existing parity tests (`goldenChain`), leaving committed goldens untouched; INT
  re-captures once (R8).

## Matrix

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T4.5-L | LocalIds numbered per function at lowering (dense from 1, rank-preserving) | implemented-unverified | WIP commit (g1 rotation): `MirLowering.LocalNumbering` + `MirIdentityRename`; MIR009 local uniqueness per function (`MirVerification` localIds keyed by function). Focused QueryTests/MirIdentity/ApplicationFacts/MirVerifierTests/MirBorrowTests 331/332 then MirVerifierTests 214/214 after the R60 MIR055 text update. Corpus 4,778/4,784 (TRX `5a539787.../...17_07_59...trx`): 4 LNK006 linker crashes/OOM and 1 0xC0000142 (environment hypothesis), 1 runtime exit 102 vs 42 (`run/memory-safety/view-write-field-change-set.buk`, possible wrong code, to triage) | design item 1 |
| T4.5-L-app | Application/instance locals numbered per instance; materialization frontier removed | open | | |
| T4.5-L-del | Package-wide MIR local frontier, retained-lowering allocation replay and its counter deleted | implemented-unverified | WIP commit: `localContext`/`reserveLocalsThrough`/`allocateLocal` frontier, `LoweredBody.FirstLocal`/`LocalCount`, replay loop, `lowering-replayed-locals`, materialization `addLocal` frontier deleted | greenfield |
| T4.5-B | BlockIds per function | done-by-construction (to confirm by test) | `MirLowering` 544-551, `MirTransforms` 3035-3097 at `68061041` | C1: not renumbered |
| T4.5-P | PointIds per function | done-by-construction (to confirm by test) | `MirFacts` 479-486, 636, 658-674 | C1 |
| T4.5-Ln | LoanIds per function | done-by-construction (to confirm by test) | `MirBorrow` 338-363, `BorrowRecovery` 320-326 | C1 |
| T4.5-C3 | Three unmapped-local fallbacks fail closed, with test, before renumbering | done | `1d4e0a70`; `MirLocalNumberingTests` 3 facts + ApplicationFacts: 5/5 passed (TRX `83b02acf...`); whole corpus 4,784/4,784 at `1d4e0a70` (TRX `b15a7bb3...16_34_39`, harness evidence not issued because inputs changed during the run; rerun for evidence) | C3 |
| T4.5-X | Cross-function tables listed and keyed by (function, local) | open | audit list above | to be confirmed by the collision tests |
| T4.5-W | Per-function work segments on Query.fs capture/replay | open (code drafted, uncommitted) | `MirWork.fs`, admission wiring, R53 hook, R57 `ReplayWorkOrRaise` drafted in `.buk/rotation/` (handoff-g2) | design item 3; R52, R53, R57 |
| T4.5-W-scc | Per-SCC inference segments | dependency(SCC) | | |
| T4.5-W-ver | Per-function verification segments | open (Q2) | | |
| T4.5-W-def | Retained-lowering hit replays captured work (defect) | open | | failing-before regression |
| T4.5-W-cap | Capacity crossing identical near `MaxMirWork` | open | | |
| T4.5-W-sum | Segments merge to request trace (bsum, Std.Kernel, corpus sample) | open | | |
| T4.5-I1 | Diagnostics unchanged (IDs, positions, order, message text) | open | | full-diagnostics comparison; C4 |
| T4.5-I2 | `.bki` bytes, objects, executables unchanged | open | | PerfParity object goldens |
| T4.5-I3 | MIR dumps / StructuralFingerprint change by renumbering only | open | | recomputing diff; Q3 |
| T4.5-M | mirWork parent = head | open | parent `68061041`: 5,925,947 (`.buk/perf/np-parent.json`, `numeric-policy -Strict`) | base 5,925,947 |
| T4.5-T | Time and allocation deltas (indicative) | open | | |
| T4.5-K | KILL: none; two failed approaches to one invariant stop that item | n/a | | |
| T4.5-E | READY evidence set and `check` | open | | |
