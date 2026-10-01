# BORROW-FIX-G10R2 review checkpoint

Worktree: `F:/Buk-worktrees/borrow-fix-g10r2`; branch: `slice/borrow-fix-g10r2`.
Base: `7c2aa451142a2d59f4aa5c0bd40d6a92d5421529`. This checkpoint follows
`705cc47d9a3e27762b4ae85f91aa74dc818a1b23`; its exact head is the commit
containing this handoff. All three reviews are CLEAR; root authorized fast-forward
publication after the final unchanged-source and main-base checks.

The nested-storage Box admission repair remains intact. The follow-up completes
CompilerSession.Diagnostics through the existing completed-HIR/MIR pipeline
after Typecheck succeeds. Typecheck errors return first, avoiding the existing
Bind -> Diagnostics error-path cycle. Imported HIR user diagnostics localize
at HirBody; MIR diagnostics already localize at mirFailure. Infrastructure,
cancellation and capacity remain failures. No parallel checker, classifier,
type admission or verifier change was added by this follow-up.

Before compiler edits: three new same-package corpus controls passed. The true
dependency-capsule Box regression failed with build SEM150 at5:117 but an outer
semanticReport UserDiagnostics error; two scalar/recursive controls passed.
Pre-edit TRX: `.buk/test-results/972bc817210f415195b402b1ce5452d1/`.

Final bounded evidence:

- Build succeeded with zero warnings/errors; format subsequently changed zero files.
- QueryTests + SemanticExplanationTests + three ordinary corpus controls:143/143,
  TRX `.buk/test-results/edbbc319bbca48dfaf606fe1e644c628/`.
- Capsule parity theory covers ownedarray, scalar and recursive-scalar consumers
  in single and composite source packages. Rejection ID/range/file agrees exactly;
  valid controls execute with exit42. Query dependency/work-limit/source-first
  tests also pass.
- The three corpus controls reran3/3 after pinning package SEM150 to main.buk6:117,
  TRX `.buk/test-results/9a713b8ea76e43ddae4abfe4e0527189/`.
- Final29-case snapshot: `F:/Buk-worktrees/borrow-fix-g10r2-scratch/snap-diagnostics-final/snapshot.json`.
  Official compare reports29/29 equal to snap-candidate-3. Against copied base
  snap-base-final, the same15 classified differences remain:14 internal errors
  become located SEM150; one SEM356 nested storage-view payload becomes SEM150.
  No new/lost acceptances or unexplained differences. Full compare log is
  `.buk/reviews/borrow-fix-g10r2/compare-diagnostics-final.log`.

Prior core29/29 matrix and43/43 focused evidence remains documented in
`.buk/reviews/borrow-fix-g10r2/REVIEW-BRIEF.md`, together with full owner trace.
Three ordinary package corpus controls are distinct from the genuine matrix
dependency-capsule fixtures used by QueryTests. G11B's similarly named fixture
is a same-package MIR diagnostic-parity case; no other worktree was edited or run.

Three fresh independent reviews cleared their bounded surfaces. Rules added28
independent probes:8 internal errors became SEM150, with no acceptance changes.
Four actual tuple/variant negative and scalar controls were retained permanently;
their focused corpus run passed4/4 at dfccd429. Their bounded official comparison
(`compare-actual.log`) exits1 for two MIR019 -> SEM150 migrations; scalar records
are unchanged. These admission controls do not claim payload discharge support.

Executed final ladder (exact provenance is retained, not relabeled):

- Root full corpus at stamped c4b9d723:2093/2093, zero skipped/failed,36m50s.
  Log: `F:/Buk-worktrees/coord-20261001/g10r2-c4b9d723-corpus.log`;
  TRX: `F:/Buk-worktrees/sprint-fullsuite/.buk/test-results/9ad7ba57c3dc4f99a986d45e09735cd0/`.
  The four later corpus additions passed separately; no single2097-case run is claimed.
- Full store at dfccd429:1380 cases,1266 ok,58 unsupported,56 known-failure,
  zero internal/tool/stale/wrong-code. Records: scratch `store-final/results.json`.
- Shared snapshot at dfccd429:1564 records. Official comparison against
  `F:/Buk-worktrees/coord-20261001/snap-6cc38af9/snapshot.json` exits1:
  33 new G10R2 cases plus one existing closure-in-both-packages LNK006 internal
  differing only in scratch paths/truncation. Common-case acceptance and diagnostic
  semantics are unchanged. Full records: `compare-shared-final.log`.
  Narrow-to-full comparisons also exit1 for1535/1560 one-sided additions; their
  overlapping29/4 records are unchanged. These are not PASS bounded comparisons.
- Initial c4b9d723 smoke:1387/1388, exposing a stale raw-HIR negative fixture.
  Failed log: `F:/Buk-worktrees/coord-20261001/g10r2-c4b9d723-smoke-gates.log`;
  TRX: `F:/Buk-worktrees/sprint-fullsuite/.buk/test-results/d6ac1784dd234188bd7f0354a606c873/`.
  Production base and candidate both accept the complete MoveOnly Token source;
  MustDrop controls both reject. The fixture now explicitly removes exactly two
  concrete Wrapper/Choice applications and definitions, preserves MIR055/MIR016,
  and first admits the same source with complete facts. HIR verification permits
  this intended recipe-only fixture. No production guard or assertion weakening.
- Final full build at df4f5a961cddcb51a26c7651f5623eb8e49ea9c5:zero warnings/errors;
  format passed. Final combined smoke and ArchitectureGate:1388/1388, zero skipped
  or failed,3m51s. TRX: `.buk/test-results/c7e6e3e119d944aab1d0b9db28d60acd/`.

Production source is unchanged from c4b9d723. All4122 recorded compiler/library/
tool/corpus/matrix/probe input hashes from dfccd429 remain equal after the final
build. All eight DLL fingerprints changed on the full rebuild: generated assembly
informational versions now name df4f5a9. Earlier snapshot DLL hashes and head
metadata are preserved. Scratch `final-attestation.json` and
`assemblies-final-comparison.json` record these facts; metadata restamping is not
claimed as byte-identical assembly evidence.

Three pre-existing unchanged generic closure-result MIR061 probes remain outside
G10R2: scratch `review-rules-sol/probes3/generic-closure-scalar.buk`,
`probes3/sf-closure-owner/` and `probes3/sf-closure-scalar/`. Route these to this
round's G2a RR-10 producer/carrier audit, with G5 if inference is complete and the
remaining gap is materialization/backing resolution. No G10R2 production expansion.

All three reviews are CLEAR, including final evidence and provenance. Root's final
document check cleared publication; G10R2 is landed in this commit. No marks were
removed;56 known failures remain in the store.

The writer ends with a clean buildable checkpoint and no active worker-started
processes. No deletions, process stops, downloads or permission changes.
