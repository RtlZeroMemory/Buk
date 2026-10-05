# BORROW-EVIDENCE-001 architecture review

Independent review in `F:/Buk-worktrees/borrow-evidence-001`: base `57c69dd8975c842788823fd19bf70d53260432e1`; executed candidate `c1883d5551bbce402862e892cfbbaf051a5ff21d`. Full initial diff/new files reviewed at `432a626f8dea873b5967c45257e9f8e70380b696`; the two owning corrections and their execution were rechecked. No unresolved implementation blockers remain within this surface. Whole-core qualification remains uncleared. The reviewer executed no compiler/tests and modified only this external report.

## Corrected findings

1. The wrong-request fixture formerly used unsupported `package.kind = "application"`, stopping at PRJ006. It now uses executable and passed its exact FfiBindgen unrequested-package InfrastructureFailure assertion.
2. The artifact driver formerly duplicated narrower PATH-only linker discovery. `Service.findLinker` now delegates directly to CompilationHost; the driver captures, fingerprints and reuses that canonical path. The replaced finder is deleted. The existing Windows cwd/PATH/quoted/relative/invalid-entry boundary test and artifact parity passed. The one-line facade preserves its existing header, dependency direction and semantic ID owners; no primitive or public-language decision is introduced.

The preserved pre-facade artifact driver is scratch baseline evidence with its actual source hash and PATH-valid environment disclosed. Production retains one discovery owner.

## Individual review lenses

- **spec-alignment:** the slice/prompt require source isolation and exact request authority. The shared driver removes only fixed lib/app/out children of a runner-created case directory after copying published BKI/object bytes. The consumer has no producer manifest/resolver and invokes compilePublishedPackageSourceFree after removal. That API admits imports through ImportAdmission and existing projection authentication. Direct packages come from public Loader/Abi facts; import semantics are not reconstructed. Producer rejection remains a distinct stage.
- **strategic-maintainability:** deleting the kind/header-dependency grant memo from both engines fixes its complete owner. PRJ032 derives packages from this graph; SemanticOperations reloads this root; FfiBindgen computes scope from immutable snapshot facts and retains selected-minus-available rejection. There is no speculative lock, Jobs reduction, extra authority, weaker checker or stale memo reference. The local ladder delegates judging to the canonical runner and requires actual comparison evidence bound to baseline/candidate hashes. Tool/compiler/mode identities remain distinct.
- **test-adequacy:** fake distinct empty-dependency roots detect the old memo in both orders; the real wrong-request test reaches the authority boundary. Exact native roots observe payload/event/cleanup guards before success. Artifact positives read distinct data as 43; negatives assert consumer origin and producer-stage separation. Snapshot capture alone is not clearance, and historical unexpected classes remain visible under strict qualification.

## Executed evidence inspected

The final TRX `.buk/test-results/cf79b05c7536459ba794a10d0a392d9c/k3nig_NULLPTRXDE_2026-10-06_02_25_03_net10.0.trx`, final-tests.log and finish-executions.log record 5,550 passed/executed, zero failures/skips. TRX entries explicitly pass the wrong-request control, both-root-order grant regression, canonical linker boundary and artifact parity.

Raw artifact parity under `.buk/test-artifacts/borrow-matrix-artifact-engines-b69fbab9548940929c3ae4f0ea7d8272/{in-process,command-line}` and final-artifacts metadata show eight equal records: three consumer accepts with exit 43, three consumer rejections, one producer rejection and named LNK006. Consumer removal/import flags are true; producer rejection flags are false. In-process and R2R CLI digests are separately recorded (`880f825e...` and `24bdefbb...`); verdict parity does not claim interchangeable binary identity. Candidate metadata/driver/runner hashes match the frozen candidate.

Inspected final results and comparison reports: store 2,985 = 2,887 ok / 57 unsupported / 41 known, finite 162 all ok, artifacts 8; each strict exact comparison passes with zero differences. Whole 3,169 observational comparison exits 0 with zero differences. Its strict comparison exits 1 with 32 problems (25 false-rejection, 7 wrong-diagnostic), retaining the three exact unchanged-internal residuals separately. This is no whole-scope clearance.

## Eight exact request-identity dispositions confirmed

Inspected every full before/after record in final-grants/comparison-unreviewed.json. Each before is a grant tool-error naming unrequested packages from other roots; each after is accepted/ok exit 42. Input hash, source-path mode and independently fixed accept 42 oracle match on both sides. All eight proposal before/after hashes exactly match the actual comparison. The identical after verdict hash does not replace distinct case/input identity.

Approved individually under the prefixes `.buk/reviews/borrow-evidence-001/relation-inputs/` and `.buk/reviews/borrow-evidence-001/typed-inputs/`:

| Exact case suffix | Disposition |
| --- | --- |
| relation-inputs/box | Wrong-root grant tool-error to observed payload/reclaim success, exit 42 |
| typed-inputs/typed-callable-catch | Wrong-root grant tool-error to guarded values/invocations/construction, exit 42 |
| typed-inputs/typed-callable-local | Wrong-root grant tool-error to guarded values/invocations, exit 42 |
| typed-inputs/typed-maperror-False-False | Wrong-root grant tool-error to guarded three items/discharges, exit 42 |
| typed-inputs/typed-maperror-False-True | Wrong-root grant tool-error to guarded empty sequence/no events, exit 42 |
| typed-inputs/typed-maperror-True-False | Wrong-root grant tool-error to guarded conversion/failure/discharge, exit 42 |
| typed-inputs/typed-scope-False | Wrong-root grant tool-error to guarded joined result/work/cleanup, exit 42 |
| typed-inputs/typed-scope-True | Wrong-root grant tool-error to guarded joined typed failure/work/cleanup, exit 42 |

Approved proposal SHA256: `ba37289953e62c802f130bcda7ae7306c0931a20f9a37e10bb4b5dcf09f25d68`. Full actual unreviewed-comparison SHA256: `9e322cce5d502dca910deba254e17f69ddde8517a7e00de49cff8d68468eefde`. This is a runner request repair, not a compiler acceptance-rule change. The baseline legacy engine retains all eight exact base DLLs and actual engine/driver identity; added oracle headers preceded execution, and original no-verdict reproductions remain historical evidence. Final plan/log verifies Jobs 8, eleven roots, eleven accepted with exit 42 / ok. The initial strict grant comparison correctly refused only these eight unreviewed changes. The finalized strict comparison now exits 0: complete/qualification/passed are true, with 11 cases, eight reviewed differences and zero problems. Its dispositions SHA256 is exactly the approved value above; grant-dispositions.json is byte-identical to the reviewed proposal. final-grants-compare.log and comparison-status.json retain the actual exit 0. The final architecture profile record also reports passed. Whole qualification remains uncleared.

## Standards acknowledged

Applied F# headers/dependency/ID/failure/owner rules and Buk ergonomics to fixtures/generated source. No Std production/API/numeric-policy change is present; Std domain-constant rules are not exercised.

- `development/fsharp-code-standards.md`: `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`
- `development/greenfield-rules.md`: `6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d`
- `development/buk-code-standards.md`: `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`
- `development/buk-stdlib-code-standards.md`: `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`
- `development/review-language-policy.md`: `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953`
