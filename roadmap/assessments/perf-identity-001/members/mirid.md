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
| T4.5-L | LocalIds numbered per function at lowering (dense from 1, rank-preserving) | done | `7cf8703b` (`MirLowering.LocalNumbering` + `MirIdentityRename`, MIR009 per function). `MirLocalNumberingTests` "every function numbers its own locals from one…" and "…do not move when an unrelated function is added before it" pass (MirIdentity 7/7 in TRX `d231bce2…19_59_29`). Rank preservation: `MirRenumberingParityTests` 515/515 rows equal the parent's rank forms (`t4-5.json` captured at `68061041` in the exp worktree, unscoped locals 0). g1 corpus 4,778/4,784: the 6 failures rerun alone 6/6 passed (TRX `92f2b589…17_31_10` 5/5, then 18/18 incl. view-write-field-change-set and relock-while-live); exit 102 is `ProcessArguments.FailureExitCode` (CommandLineToArgvW failed, memory pressure): infrastructure. Whole corpus at `01ad4f52`: 4,784/4,784 (TRX `82496977…`) | |
| T4.5-L-app | Application/instance locals numbered per instance; materialization frontier removed | done | `7cf8703b`: `applicationCopies` ranks copies, `concreteFunctionApplication` numbers `index+1`; covered by the t4-5 rank rows (instances in t1-4/t3-3/t1-6) | |
| T4.5-L-del | Package-wide MIR local frontier, retained-lowering allocation replay and its counter deleted | done | `7cf8703b`: `localContext`/`reserveLocalsThrough`/`allocateLocal` frontier, `LoweredBody.FirstLocal`/`LocalCount`, replay loop, `lowering-replayed-locals`, materialization frontier deleted; QueryTests "retained lowering reuses every unchanged body wherever the package's locals moved" passes | greenfield |
| T4.5-B | BlockIds per function | done-by-construction | `MirLowering.createBlock` (drafts.Count from 0 per function), `MirTransforms` max+1 per function at `68061041`; not renumbered (C1, R36) | async ABI digest reads BlockIds |
| T4.5-P | PointIds per function | done-by-construction | `MirFacts` point ids per body at `68061041` | C1 |
| T4.5-Ln | LoanIds per function | done-by-construction | `NextLoan = 0` per function pipeline (`MirBorrow`, `BorrowRecovery`) at `68061041` | C1 |
| T4.5-C3 | Three unmapped-local fallbacks fail closed, with test, before renumbering | done | `1d4e0a70`; `MirLocalNumberingTests` 3 facts pass | C3 |
| T4.5-X | Cross-function tables keyed by (function, local) | done | audit list in the design note (every multi-function table carries FunctionId); C3 maps fail closed; `MirLocalNumberingTests` shows ≥3 functions sharing local 1 (closure, defer, instance); rank forms of closures/defers/instances (t4-5) and t3-7 borrow conflicts equal the parent; native runs at `01ad4f52`: whole corpus 4,784/4,784 (closure-environment, callable-env-drop, async/await, defer, generic run cases) and `Category=Native` 1,137/1,137 (TRX `1fbd3951…`); 50k program executable byte-identical | |
| T4.5-W | Per-function work segments on Query.fs capture/replay | done | `06324605`: `src/Buk.Mir/MirWork.fs` (`MirWork {Check; CheckVerify; Traces}`, `MirWorkTrace`, `MirWorkSegment`, `FunctionWork`/`ProgramWork`, outermost attribution); single route: `Pipeline.*WithWork` take `MirWork`; R57 `ReplayWorkOrRaise`; driver sites (CompilationDriver, CompilerSession, PackageCompilation, SourceFreeCompilation) pass `MirWork.ofExecutor` | R52, R57 |
| T4.5-W-scc | Per-SCC inference segments | done (INT/MIRQ) | phase 1 records contract inference as one `ProgramWork "contracts"` segment **Final combined disposition:** Contracts(scc) owns the recorded kinded dependency and captured Query work. Equal-contract edit infers 1 component and changed contract 3; exact complete work/fingerprint parity and Production numeric 5,344,379 pass ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | |
| T4.5-W-ver | Per-function verification segments | done | R53 hook `functionSegment` around `verifyFunction` in `verifyScopedWithStructures` (no selection change) | program-wide verification parts stay unsegmented (phase trace only); MIRQ/INT |
| T4.5-W-lazy | Program-wide lazies forced inside a function's verification segment (review r1 F3) | done (INT/MIRQ R95) | Forced inside `verifyFunction` (so charged, under outermost attribution, to the first function that forces them): `BoundaryLoans` (`MirVerification` ~1146, `BorrowModel.boundaryLoanProgram`), `PlannedUses` (~966), `StorageOwnerTypes` (~945), forced from `MirFlowVerification` ~1036 and ~3648. MIRQ contract: before any per-function reuse replays a verification segment, each such product gets its own `ProgramWork` segment opened when it is first forced (or is forced at a fixed point before the per-function loop), so a reused function's segment holds only that function's work and recomputing or replaying another function never charges these products twice or never **Final combined disposition:** The final owner uses transient propagation to the catalog-lifetime scope rather than the phase-1 proposed independent-lazy segment arrangement. Shared-catalog access is never cached as a pure function product; substitution/crossing and use-cleanup/generic-defer tests prove once-only charges and exact fresh/reused work ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | R84 routes it; no code in phase 1 |
| T4.5-W-tr | Transforms segmented per function (review r1 F5) | measured-short (R102/R104) | Delivered: one `ProgramWork` segment per transform (`instantiate`, `specialize`, `primitive`, `codegen-ready`, `MirAdmission`); per-function transform segments need the transforms to run per function, which is MIRQ's query family (T4.8) **Final combined disposition:** The registered ready-chain owner supplies per-function pass products and exact work; built-in codegen-ready is explicitly uncached, specialize/primitive remain typed whole-program transitions and Instances keeps its canonical FIFO worklist. Finer instance/transform products are carried to PERF-PARALLEL-001 T5.8/T5.3 with the P.1 phase costs, not claimed complete ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | design note planned them "where the transform maps functions" |
| T4.5-W-def | Retained-lowering hit replays captured work (defect) | done | `MirWorkTests` "a retained lowering of pattern-bearing bodies charges what recomputing charges" passes at head; the same test at `68061041` (exp worktree, parent API) fails: "fresh lowering charged 5 mir-work, the reused candidate 0" | R11 |
| T4.5-W-cap | Capacity crossing identical near `MaxMirWork` | done | `MirWorkTests` "a capacity crossing in lowering is the same fresh and reused": crossing at lowering units 1, lowered/2, lowered, lowered+1, total: same `QueryCapacity` (Key, Limit, Maximum, Observed = Max+1) fresh and reused | R57; replay clamps at the recorded Maximum (pre-existing executor property) |
| T4.5-W-sum | Segments merge to request trace (bsum, Std.Kernel, corpus sample) | done (INT/MIRQ) | `MirWorkTests` bsum and 6 t1-4 corpus cases: lowering segments concatenate exactly to the phase; Σ segments ≤ phase; Σ phases = request mir-work and verify-work; replaying the phases in a fresh request reproduces them **Final combined disposition:** The aggregate retained comparator, bsum/corpus segment tests and strict numeric-policy now qualify Std.Kernel/library own+replayed trace attribution; the old libraries nonclaim is closed by exact 40 package/target products, 5,344,379 total and 1,019,595 distinct ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | |
| T4.5-I1 | Diagnostics unchanged (IDs, positions, order, message text) | done | Full-diagnostics comparison (`.buk/int-diag` dump hooks, uncommitted): parent `68061041` (exp worktree) vs head `e3d848fb`: corpus 4,756 cases in both, 0 changed; borrow-matrix sample 3,005 cases in both, 0 changed (`compare.py`, message text, related spans and notes included). Both dump runs: corpus 4,784/4,784, matrix sample 4/4 | C4, R36 |
| T4.5-I2 | `.bki` bytes, objects, executables unchanged | done | NativeOutputParity 26 cases: 280/280 object, executable and `.bki` payload hashes equal the parent chain; 40 LLVM texts (raw/optimized of 20 cases) differ (local names) → `t4-5-over-t1-11` | |
| T4.5-I3 | MIR dumps / StructuralFingerprint change by renumbering only | done | `e3d848fb`: rank forms equal at 515 rows; overlays t4-5-over-t1-4 50/50, t3-2 122/122, t3-3 168/168, t1-6 50/50, t1-5 20/20, t3-fp1 410/410, t3-7 20/100 rows changed; inline sealed-phase goldens updated (#decided-delta); PerfParity+parity selection 553/553 (TRX `d231bce2…19_59_29`) | R54; INT re-captures (R8) |
| T4.5-M | mirWork parent = head | done | `numeric-policy -Strict`: parent 5,925,947 (distinct 1,102,345, `.buk/perf/np-parent.json`), head `e3d848fb` 5,925,947 (distinct 1,102,345, `np-head.json`, compliant) | identical |
| T4.5-T | Time and allocation deltas (indicative); renaming pass vs at-source | done (indicative) | `scale -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -BaselineCompiler <parent 68061041 image>` (BUK_HOST=0 one-shot, interleaved, machine shared with other writers): wall median cold 37,561 → 38,109 ms (ranges 36,548-44,949 / 34,873-43,066), warm 35,991 → 34,236 ms, edit 36,999 → 32,865 ms (noise-dominated, no regression signal); gcAllocated median cold 21.03 → 21.16 GB (+0.6%), warm/edit 19.13 → 19.25 GB (+0.6%, the per-function capture lists and the renaming walk). Executable and every `.obj` byte-identical baseline vs candidate; `.bki` files differ only in their signed envelope (payload parity in NativeOutputParity). LLVM texts: 279,022 raw / 279,067 optimized lines differ, 0 after a per-function consistent renaming of value and label names. Renaming pass priced by uncommitted Stopwatch instrumentation on the same 50k program in-process (5 runs): 37 ms median (23-46) of SemanticGeneric lowering+inference 3,266 ms median (1.2%; ~0.1% of the cold build); an at-source mapping saves at most that, so the single `MirIdentityRename` owner is kept | the scale tool stops at the first differing artifact (`program.optimized.ll`, expected local-name change) after all timing rows were recorded |
| R1-F2 | Collision runs (review r1 F2) | done | focused fix run 935/935 (TRX `bfc4759e…`, incl. MirWork, MirIdentity, QueryTests, FactProducerGate, Slice=architecture, MirVerifierTests, PerfParity) and `check` PASS; corpus `run/mir-identity/`: async-generic-defer-closures-two-awaits (28), generic-use-cleanup-guarded-alternatives (38), library-generic-instances (33): 3/3 run | found a pre-existing defect: two closures in a generic Suspending function, one created between two awaits, stop at `CGN004 verified frame closure site names no closure` (`RuntimePlan.fs` ~1139) at `68061041` and here; repro `.buk/mirid-scratch/cgn004-repro.buk`; reported to the coordinator (bug stub by INT) |
| R1-F4 | Nested segment keeps its charges (review r1 F4) | done | `MirWork.segmentWithCharges` always captures; records only the outermost segment; `MirWorkTests` "a nested segment captures its own charges and only the outermost segment is recorded" | |
| R1-F6 | A crossing replay raises (review r1 F6) | done | the capacity test counts replays: a crossing inside the bodies' lowering is the last replay (`crossingBody + 1`) | |
| R1-F7 | Third fail-closed owner tested (review r1 F7) | done | `MirLocalNumberingTests` "the boundary-loan program rejects a template local the application does not map" | |
| R1-F8 | Local allocation owner (review r1 F8) | done | `MirIdentityRename` moved out of `MirLowering` into the new model-layer file `src/Buk.Mir/MirLocals.fs` (compiled right after `MirModel`; one renaming owner, unchanged; placing it inside `MirModel.fs` breaks the FactProducerGate size and catch-all ratchets that scan that file), beside `MirFunctionLocals.next`; `UncheckedMir.Context` and `compiler/mir.md` state `NextLocal` is binder-only; test "a new local of a function comes from that function's own space". `SemanticContext.reserveLocalsThrough` left to INT (coordinator) | |
| T4.5-K | KILL: none; two failed approaches to one invariant stop that item | n/a | | |
| T4.5-E | READY evidence set and `check` | done | at `01ad4f52` (src identical to `e3d848fb`): corpus 4,784/4,784 (TRX `82496977…`), `Category=BorrowMatrixSample` 4/4 (TRX `10126c54…`), focused `Slice=architecture`, FactProducerGate, MirVerifierTests, Hostile, PerfParity, MirWork, MirIdentity, ApplicationFacts, CompilerPrimitiveInventory, QueryTests, VerificationPolicyTests, MirAsyncTests, AsyncExecutionTests: 1,003/1,003 (TRX `6df4eb5d…`), `Category=Native` 1,137/1,137 (TRX `1fbd3951…`), `check` PASS | |
