# BORROW-WITNESS-001 member DIAG: completion matrix

Member DIAG of [BORROW-WITNESS-001](../../../slices/BORROW-WITNESS-001.md) (Sprint 3). Base
`ffe430cce`. Scope: [DIAG-003](../../../slices/DIAG-003.md) minus items 7, 8 (WITNESS T3.5,
T3.1), 12 (Sprint 4 T4.5) and the discharged 17, 19-22, 24, 26;
[DIAG-INLINE-ORIGIN-001](../../../slices/DIAG-INLINE-ORIGIN-001.md),
[PLANNED-SITE-ORIGIN-001](../../../slices/PLANNED-SITE-ORIGIN-001.md) and
[RAW-RECONSTRUCTION-DIAG-001](../../../slices/RAW-RECONSTRUCTION-DIAG-001.md). Design note:
[diag-design.md](diag-design.md).

States: `open`, `done` (evidence named), `carried` (REPAIR/NEW verdict, owner), `obsolete`.

| Row | Item | State | Evidence / disposition |
| --- | --- | --- | --- |
| D3-1 | DIAG-003 1: semantics after syntax errors | implemented | `Binding.bindModuleCore` binds a recovered tree (`BindingModel.recoverableTree`: declarations whose range holds no syntax diagnostic or missing token) and keeps its semantic diagnostics minus `dependsOnBrokenRegion` (unlocated, or naming a dropped declaration); probe syn1: SYN019+SYN013 then SEM022 in an unrelated function. the PRJ032 pin shows it (`an ungranted package keeps its located syntax errors beside the grant command`); a corpus case is still to add |
| D3-2 | DIAG-003 2: `bukc explain <code>` (top 30, SEM202, SEM349) | implemented | `DiagnosticExplanations.fs` (30 codes: corpus top 30 incl. SEM202, SEM349), `explain <code>` route matched before subjects (BP-R95), `DiagnosticExplanationTests` compiles every example (reports its code) and fix (builds): 30/30 pass |
| D3-3 | DIAG-003 3: root diagnostic source carried in the failure | open | BP-R100: last, one mechanical commit with a recorded idempotent rewrite script; `Helpers.userDiagnostics` accepts only the new shape; delete the re-read helpers; keep `Fixes = []` |
| D3-4 | DIAG-003 4: SVC011 structural HIR fingerprint | implemented | `StructuralFingerprint.ofValueExcluding` + `Hir.rangeInsensitiveFingerprint` (TextRange excluded) replace `Hir.dump` in SVC011; unit test in StructuralFingerprintTests. Repair tests not yet run |
| D3-5 | DIAG-003 5: builtin qualifier vs generic parameter (D11) | implemented | `BodyBinding.unshadowedQualifier`: a generic parameter (the body substitution) shadows a builtin qualifier; probe d11 reproduced SEM019 (C.Size resolved to the builtin). Regression pending |
| D3-6 | DIAG-003 6: PRJ032 attribution, both shapes | partial | PRJ032 only when the replaced cascade is non-empty (`FfiBindgen.explainCapturedAuthority`), CompilerCliTests pin updated. Shape 2 (keep a genuine located binder error beside PRJ032 for canonical-only requests) carried: REPAIR, needs a binder-attributed authority-dependence fact; a located/unlocated split is wrong (probe: Std.Kernel SEM108 cascade is located) |
| D3-9 | DIAG-003 9: SEM350 names the value and the crossing fact | implemented | `UnprovenCrossingRequirement of CrossingFact`, SourceLocal = crossing place (BorrowSolve rules); probe sem350 names `value` and `send`. Rendering test in BorrowDiagnosticTests |
| D3-10 | DIAG-003 10: SEM351 names value, store/exit and source; retention decision | implemented | `BorrowedResultEscape of BorrowEscapeWitness` (value, destination: place/return/failure/unnamed); `rejectUnretainedStore` and exports name the source. Decision: `holder.Saved = Borrow(source)` is a new loan of a Look input, not retention (borrowing.md: retention moves existing dependencies, lends nothing), so no relation admits it; the advice says so. Probe sem351field pending rebuild |
| D3-11 | DIAG-003 11: SEM352 names the owner and the failing call | implemented | `MirFlowVerification.unresolvedOwner` names the owner; SEM352 is unreachable from source (binder SEM173 first, NativeExecutionTests/ThreadCrossingTests), so the rendering is pinned on a located violation |
| D3-13 | DIAG-003 13: source-free imported-place MIR061 parity | open | historical GetMut shape removed from ProjectionExecutionTests; reconstruct with/without-source parity test. Reduced bp-r44 probe -> TM-35 (BP-R104) |
| D3-14 | DIAG-003 14: MIR062 relation-inference failures classified | implemented | classification table in compiler/diagnostics.md (MIR062 sites invariant; stated contract -> SEM358) |
| D3-15 | DIAG-003 15: MIR061 `RecoveryProblem.set` sites classified | implemented | classification table in compiler/diagnostics.md; "forwarded relation cannot weaken its source loan" invariant (BP-R104, TM-35) |
| D3-16 | DIAG-003 16: capture SEM202 names the closure or child | open | |
| D3-18 | DIAG-003 18: SEM095 located at the inferred call | implemented | already at the call (13:16); message now names the requirement with the call's arguments (`'Hex' requires 'u64: From[i32]' with T = i32`); hex corpus headers tightened to @ line:col |
| D3-23 | DIAG-003 23 + H-22 (DQ-01): one SEM202 per write | open | |
| D3-25 | DIAG-003 25: SEM325 cascade after SEM385 | open | |
| D3-H23 | DIAG-003 audit H-23 (DQ-02): loop-backedge view at the function header | open | |
| D3-W | DIAG-003 acceptance: every user-caused MIR rule reports witness spans | open | |
| IO-1 | DIAG-INLINE-ORIGIN 1-2: per-value origins of inline calls / panic-free ops | open | |
| IO-4 | DIAG-INLINE-ORIGIN 4: function-start fallbacks (A14 reproducer fixture) | open | |
| IO-A | DIAG-INLINE-ORIGIN acceptance: relabelled fixtures restored, no new MIR | open | |
| PS-1 | PLANNED-SITE-ORIGIN: y13, y16, y14, g10 report the scope exit | open | |
| RR-1 | RAW-RECONSTRUCTION: repro is one located SEM397, exit 1 | done | `fail/borrow-fix-g5b/ie16-raw-view-missing-extent` is the spec repro (exit 1, one SEM397 at View.FromRaw); probe rawrepro confirms on this branch |
| RR-2 | RAW-RECONSTRUCTION: one fail case per missing proof (6) | done | provenance, backing, alignment, extent cases exist (g5b); initialization and change access are unreachable from source: the HIR verifier asserts all four proof classes or none, derived facts are initialized, and the binder requires a MutPtr (SEM312, new case `raw-mutview-from-shared-pointer`) |
| RR-3 | RAW-RECONSTRUCTION: run case with proved extent | done | `run/borrow-fix-g5b/raw-span-proven-extent` |
| C-1 | census `internal/RAW-RECONSTRUCTION-DIAG-001` | open | |
| C-2 | census `internal/DIAG-003/item13` | open | |
| C-3 | census shared stub rows (TOTAL / DIAG / PRECISION) | done | BP-R95: DIAG owns only C-1, C-2; the other 12 go to TOTAL-MIR, TOTAL-VERIFY, OWNERSHIP, RELATIONS |
| J-1 | joins-gate O1: SEM201 prints the RelationDescriptorError record | implemented | `RelationDescriptorError.describe` + `SignatureBinding.describeErrors`; specimen copied to `fail/diagnostics/joins-o1-stated-pair-conflict` |
| J-5 | joins-gate O5: SEM359 names "the captured environment" for a named function | open | specimen `fail/diagnostics/joins-o5-named-function-coercion` |
| J-6 | joins-gate O6: SEM410 names an `internal func` "a closure" | implemented | `functionNameIn` accepts `internal`; specimen `fail/diagnostics-joins-o6-internal-producer` |
| E-1 | determinism: BUK_JOBS 1/2/8, fresh vs incremental | open | |
| E-2 | focused selections, Production and shadow-assert | partial | rotation run on the final diag-w1 commit: Production DiagnosticExplanations + CompilerCliTests 162/162 (after fixing the SEM202/SEM168/SEM354 entries and the PRJ032 pin), shadow-assert 415/415 (TRX `.buk/test-results/fa27a1c63adf4647965d383d50e25a2c`: DiagnosticExplanations, StructuralFingerprint, BorrowDiagnostic, CompilerCli, SemanticExplanation, DiagnosticSelection, MirBorrow), corpus fail/diagnostics, fail/text, borrow-fix-g5b 64/64 (TRX `50b443a2956741f7ba3652f864adba6a`). Wider corpus slices and the matrix sample not yet run |
| E-3 | corpus slices + borrow-matrix sample (BP-R38 moves) | open | |
| E-4 | `Slice=architecture`, `check` | open | |
| E-5 | docs: `compiler/diagnostics.md`, `compiler/services-tooling.md`, ledgers | open | |
