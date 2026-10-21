# TOTAL-VERIFY handoff, writer 1 (rotation)

- Branch `slice/borrow-core-total-verify-001`, pushed. The base is a merge commit, `bb385b593`, of the Sprint 1
  INT tip `6d694f7a4` (BP-R59). The last code commit is `b8110c29d`; this handoff's commit is HEAD.
- Matrix: [total-verify.md](total-verify.md) (current dispositions). Design: [total-verify-design.md](total-verify-design.md).
- Builds: `$env:NuGetAudit='false'` in each command (BP-R19). Run `pwsh ./tools/buk.ps1 grants` after a rebuild.
- Probe helpers: run bukc-host only with a private `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR` under `.buk/tv/`. The
  ignored `.buk/rotation/handoff-total-verify.md` has the long form, including the scratchpad scripts.

## Status

| Item | State | Evidence |
| --- | --- | --- |
| TV-1 SPAN-INDEX (HIR054) | done 6a2e6038b | corpus run/span-index-shared-field-{get,retain} 42, fail/span-index-shared-field-steal SEM206 |
| TV-2 CLOSURE-RAW (HIR083) | done 6115e26a8 (BP-R62 option B) | GeneratedNameTests (3), corpus fail/closure-raw-view-sem397; stub goal amended |
| TV-2c method closure / capsule round trip | open (small) | not yet tested |
| TV-3 EMPTY-SLOT (MIR027) | done 8d8139842 | MirVerifierTests empty-slot tripwire, BorrowRelationTests one-member-rule, g10b/g10r sf cases accept |
| TV-4 FORWARDED (MIR062) | done 15ecea65e | corpus run/forwarded-lending/* (42, 39), fail/forwarded-lending/* (SEM202, SEM358) |
| TV-5 TEMPLATE (BA12) | done b8110c29d | corpus fail/template-suspension/*, run/template-suspension/* |
| TV-5c planned-uses inputs | done, no dedicated test | relies on the async corpus suites |
| TV-10 v6 | run cell done; fail cells pending | run/memory-safety/scratch-holder-outer-shared 42; v6/v6b SEM351 pending (BP-R66) |
| TV-11 ABI002 | open | see leads |
| TV-12 BKI201 Close | done b8110c29d | matrix tests/borrow-matrix/total-verify/tv12-* accept 42 |
| TV-12b BKI201 Reject | done b8110c29d | matrix total-verify/tv12b-* accept 41; ProjectionHostileTests canonical-order test |
| TV-13 HIR004 | open | probe copied, not reproduced |
| TV-6..9 parity, job counts, numeric policy, check | open | see "Remaining evidence" |

## Open items with leads

- **TV-11 (BP-R28).** Valid twin `.buk/tv/t11-n1-generic-step` (lib+app; the app's scratch block removed)
  still fails with ConsumerVerification "ABI002 layout references an unknown type". The probe sources are in
  `.buk/probes/rev-c33/n1-generic-step` and `n1b-generic-step-export`. A temporary print in
  `LayoutPlan.layoutTypes` (since reverted) showed that the CodegenReady MIR references `TypeId 136`, which has
  no definition, type application or template. Likely cause: the imported generic `StepG[I]`'s
  `List[I.Item]` keeps the associated projection `I.Item` unsubstituted when `I` is a consumer type whose
  Iterator conformance is declared in the consumer. Trace imported-capsule instantiation of associated
  projections (ImportedGenericHir / MirMaterialization). The fix must be accepted (or a located user
  diagnostic), never a weaker consumer verifier. It needs regressions in both modes (sf matrix case under
  `tests/borrow-matrix/total-verify/`).
- **TV-13 (BP-R49).** Probe `.buk/probes/tv13/wt-look.buk`, line 53:
  `use old = slot.Replace(Resource { State: s.Retain() });` (MutView write token, struct-literal argument).
  Expected error: HIR004 malformed statement. Find the binder or lowering owner that emits it; the HIR verifier
  stays unchanged. Add a corpus case of `Put` and a twin that binds the literal first.
- **TV-10.** Add the v6 and v6b fail cells (SEM351 at `return take holder`) on the first tree that contains both
  C33 and this branch (BP-R66). Do not merge C33 before it lands. A local trial merge (aborted) confirmed SEM351
  and showed that the only conflict is `roadmap/assessments/borrow-baseline-oracle-001/README.md`.
  C33 also edits BorrowExports.fs and BorrowCalls.fs, which auto-merged with this branch.

## Verifier and admission rule changes the reviewer must judge (not weakening)

1. HIR `HirSharedGet/Retain/Downgrade` (HirExpressionVerification) verify the operand with `verifyObserved`.
   This is Box.Get's rule: a read through a view whose payload equals the observed type is observed in place,
   and anything else gets full verification. MIR already reads a View as the payload's address. A non-Copy
   value taken out of the view is still SEM206 (corpus steal case).
2. `RelationDescriptor.refinesConformanceMember` (BoundaryRelations.fs) is CONFREF1's one member rule for P6,
   the MIR verifier and BKI202. The verifier no longer skips empty slots, which tightens it: an empty slot now
   admits only the Owned carve-out. Imported members are classified with their imported parameter types;
   previously the types were unknown and every transfer was compared.
3. `ProjectionTypeIndex.projectedMustDropIndexed`: the index verifier admits a `@cleanup` owner that is MustDrop
   by closure, the binder's SEM162 rule. Previously it required the declared MustDropRoot. An unknown key
   carries no cleanup, so the check fails closed. No forged non-MustDrop cleanup-owner test exists yet; add one
   if the reviewer asks.
4. `ProjectionCodec.isCanonicalTakeFailures`: the index and capsule verifiers now check the encoder's ID1b
   order (spelling), replacing a structural sort. Reordered, duplicated and repeated rows are still refused
   (unit test). `OwnershipObligations.canonicalTakeFailureDispositions` restores the semantic order at
   rehydration (ImportedDeclarations x3, ImportedGenericHir).
5. TV-4: an application of an Explicit (source-stated) template carries its template's contract state
   (BorrowModel.boundaryLoanProgram). A violation in the application is the source's SEM358, where it used to
   be the invariant MIR062.

## Recorded flips

- TV-5 (BA12, BP-R13.1): `tests/corpus/fail/template-suspension/unapplied-independent-guard.buk` changed from
  accepted to SEM349 at the template.
- Internal error to accepted or a user diagnostic (T2.13): span probe (42), closure probe (SEM397), q1/q1d
  (42/39), the matrix sf from-take cases (unchanged accept), v-viol (SEM358), TV-12/12b sf (accept).

## Focused test filters used (`pwsh ./tools/buk.ps1 test -Filter …`)

- `FullyQualifiedName~GeneratedNameTests|FullyQualifiedName~FfiTests.Raw`
- `FullyQualifiedName~CorpusTests&DisplayName~raw-view`, `…&DisplayName~span-index`
- `FullyQualifiedName~CorpusTests&(DisplayName~forwarded|DisplayName~relations/|DisplayName~g2b|DisplayName~default)`
- `FullyQualifiedName~empty slot|FullyQualifiedName~one conformance member rule|FullyQualifiedName~conformance refinement compares`
- `FullyQualifiedName~ProjectionHostile|FullyQualifiedName~Conformance|FullyQualifiedName~BorrowRelationTests`
- `FullyQualifiedName~ProjectionHostile|FullyQualifiedName~CorpusTests&DisplayName~template-suspension|FullyQualifiedName~CorpusTests&DisplayName~guard`
- Heavy: `FullyQualifiedName~BorrowMatrixSampleShard` through
  `F:/Buk/.buk/orchestration/2026-10-11/perf-s4/heavy.ps1`; 4/4 passed, but that run predates TV-5/TV-12.
- Probe snapshots: `pwsh ./tools/borrow-matrix.ps1 snapshot -Path <dir> -Output .buk/tv/<dir>`.

## Remaining evidence for READY

Run `format`, then `test -Affected` and `Slice=architecture`. Through the heavy wrapper, run the corpus slices
(HIR/MIR/projection) and the borrow-matrix sample again. Then job-count parity at BUK_JOBS 1, 2 and 8 for
TV-3/4/5, numeric policy (report the mirWork delta with attribution; TV-4/TV-5 may move it), and `check`.

## Half-done

Nothing is uncommitted. No debug prints remain (the LayoutPlan and BorrowExports prints were reverted).
