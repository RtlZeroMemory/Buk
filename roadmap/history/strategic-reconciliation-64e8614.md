# Post-refactor reconciliation — 9 September 2026

## Decision

Resume product work. CORE-ARCH-001 is complete through Batch C `95206bae059c236103fbb5d47a10673789085343` and the unused-binding cleanup `64e8614923fe23a92f89d15e39a8858af23ef13c`. Local HEAD and fetched origin/main matched the latter commit during this reconciliation; the checkout was clean. The five accepted product groups keep their dependency order. The [eight publication slices](post-refactor-slices.md) give each substantial delivery a fresh Astra Light task. The [dispatch contract](../autonomous-product-execution-goal.md) replaces the former executor's cross-slice loop.

The refactor changes where features belong. It does not finish constants, indexing, inference, IO, callable or storage semantics. No feature capability is promoted by this documentation publication. No compiler speedup or future delivery-time improvement has been measured.

## Retained evidence

| Publication | Verified scope | Retained terminal evidence |
| --- | --- | --- |
| A `a907fb78c3b71cf4ee3ee3fc7362f715e3b20109` | R02 frontend/body and R03 HIR | Published checkpoint: 2,059 full-suite, 157 HIR, 221 MIR, 30 LLVM; native 42 |
| B `e7132311cbb70f14993937644cd9f361a41e02ed` | R04–R07 MIR, projection, imports/services | Published checkpoint: 2,065 full-suite, 161 HIR, 227 MIR, 30 LLVM; native 42 |
| C `95206bae059c236103fbb5d47a10673789085343` | R08–R11 Codegen, LLVM, physical admission, documentation/qualification | Independently rechecked: 2,080 full-suite, 165 HIR, 231 MIR, 39 LLVM; native 42 |
| Cleanup `64e8614923fe23a92f89d15e39a8858af23ef13c` | Unused bindings and FS1182 enforcement | Independently rechecked: 2,080 full-suite, 165 HIR, 231 MIR, 39 LLVM; native 42 |

All listed checkpoint counts passed with zero skips. This reconciliation independently parsed the eight C/cleanup TRXs and matched their report hashes, the six independent review report hashes, and both attestation hashes. It did not rerun the compiler tower. Earlier failed/intermediate attempts in [C qualification](../compiler-modularization/c-qualification.md) remain historical evidence, not successful receipts.

Retained local artifacts under `.buk/receipts/semantic-core/`:

- C: `e7132311cbb70f14993937644cd9f361a41e02ed-48f273ae6e619fefd44ea2c144a54d776c581198d108fd710236c744eca551f1.json`, prospective tree `493b1b35393e19326fde4aedd54bb3f7b490b32c`.
- Cleanup: `95206bae059c236103fbb5d47a10673789085343-a0fb3b916c9bad1bf98eabbaac9be84be4420ef28b3166173a191bf8b4e88825.json`, prospective tree `6f18bfa123a167f2e53ed40fb4cb2063c1a02ee8`.
- Final attestations: `.buk/reviews/batch-c-final-review.json` and `.buk/reviews/cleanup-attestation.json`. Receipt names use the prepublication base and candidate digest, not the resulting commit. Ignored local evidence is not promised to exist in a fresh clone.

The architecture now has eight production assemblies, 158 F# implementation files, six signatures, fourteen implementation groups and no documentation exemptions. Verified admission is represented by actual opaque HIR, MIR, projection-bundle and native-input boundaries. The historical source inventory remains pinned to its original baseline; feature work updates current owners/order without regenerating that historical inventory. File counts are observations, not limits on justified feature changes.

The IDE's twenty unused HIR context aliases were removed. FS1182 is now enabled with warnings treated as errors. This checks unused bindings, not whole-program API reachability. The inherited checked StringView load-before-bounds defect was repaired in C and has native and LLVM regressions in the retained terminal evidence.

## Code findings and open acceptance

These are source/test inspections of the exact base above. The distinction between a designed restriction and a verified defect matters.

| Finding | Evidence at this base | Action |
| --- | --- | --- |
| Suspected HIR availability-state loss | `Hir/HirOwnershipVerification.fs`, `HirSmallListSet`: receiver/index checks feed `Result.bind (fun _ -> arguments [ value ])`; `arguments` starts from the enclosing pre-index availability set | S01 must reproduce with consuming-index/value-reuse typed HIR and a source neighbor. If confirmed, preserve post-index state through the shared checker and examine ListAdd/ListAddReserved siblings. This is not yet an executed reproduction or a proven source-level unsoundness. |
| Numeric static admission remains partial | `Binding/TypeDefinitions.fs` parses packing using raw text/Int32.TryParse; generic const declarations reject in DeclarationIndex; a dependent-associated-default regression explicitly rejects | S01 extends the existing ordinary binder/Meta route for the bounded required static surface; no second evaluator or general CTFE. |
| Index syntax and places remain restricted | `Binding/PlaceBinding.fs` accepts one Integer/Identifier index token and local/field roots; BodyBinding assignment is field-oriented | S01 supplies full expression/place/evaluation/cleanup acceptance, preserving exact usize and no Take holes. |
| Named callback order changes admission | `GenericCallbackContextTests` intentionally rejects callback-before-value named order; BodyBinding uses already-bound argument-prefix types | S02 implements bounded type discovery separate from ordered execution, with equivalent-type and distinct source-order trace oracles. |
| Writer/Copy are absent | `Std.IO` currently has Reader/ReadUpTo/ReadExact; Output's Unit-returning write is not count-returning Writer | S03 implements short-write/progress/error and real binary consumer outcomes. |
| Fulfillment and From still use the earlier contract | ConformanceBinding loses incompatible-candidate distinction before choosing default; MemberBinding requires Look From and Kernel declares observing From | S04 implements the accepted nominal-selection and consuming-conversion contracts together. Do not describe these as already delivered. |
| Native conversion and callable source debt remain | Linux console SignedCount uses array/unsafe representation plumbing; ThreadScopeBody/Discharge aliases and adapter remain; RuntimeScope tests retain HIR058 for a struct-backed callable | S05 supplies the finite native conversion matrix; S06 removes supported callable/context/Discharge restrictions and displaced ceremony at their actual owners. |
| Std standards adoption is not compliance | Last qualified report: 518 numeric violations, 30 files, 19 roots, 5/38 target qualifications, report mode | S08 rediscovers the complete inventory, modernizes every implemented source/variant and enforces strict integration. Earlier slices modernize touched production code. Counts must be refreshed, not treated as allowlists. |

## Why this order

S01 constants/indexing closes ordinary value/place foundations before S02 expands local type discovery. IO then has usable buffer/index/callback syntax without awaiting unrelated conformance defaults. S04 settles selected dispatch and consuming From before S05 changes literal defaulting and completes numeric/native conversions. S06 can use those stable contracts for direct callable boundaries. S07 supplies honest storage/Scratch behavior before S08 rewrites all existing Std source once against the resulting compiler.

Pairs within a slice share a concrete acceptance boundary; internal milestones are not helper-sized publications. Eight deliveries across five groups avoid both the former many tiny refactor gates and one unbounded language-wide worker context. No new semantic capability IDs are introduced. Dependency order and existing binary criteria remain; only publication/task scheduling changes.

The reconciliation used three independent read-only source/evidence analyses: constants/index/inference; architecture/receipts; and IO/conformance/callable/storage/Std ordering. Their analysis is preparation, not implementation clearance for future workers. Each settled feature slice still needs its own independent review and matching S3.

## Limits and later work

These Windows terminal receipts do not add Linux native or fresh-process source-free qualification. Source-deleted same-process tests retain their bounded meaning. General query/cancellation bounds, full Runtime/Channel/Beacon, owned or advanced erasure, tooling completeness and measured optimization remain open. The restricted-if human-evidence gate is unchanged. After S08, stop this authorized queue; later path/OsString, writable-file Finish, Iterator/target-error experiment, artifact/trust/fresh-process, query and Runtime work follows the roadmap when separately selected.
