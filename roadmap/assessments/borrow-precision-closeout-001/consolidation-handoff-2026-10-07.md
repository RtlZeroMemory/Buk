# Borrow precision: incomplete interim consolidation handoff

Human workflow change relayed by the coordinator on 7 October 2026: freeze the
remaining work, open an incomplete draft PR now, let Astra integrate it, and let
one new Sol 6.1 XHIGH session complete the combined implementation, reviews and
validation. This interim integration has no final review or S3 clearance.
Implementation stopped after the last completed invocation below. No new checks
were started for this handoff. All three read-only reviewer agents are completed;
no build, test or other writer remains active in this worktree.

## Identity, integration and authority

- Worktree: `F:/Buk-worktrees/borrow-precision-closeout-001`.
- Branch: `slice/borrow-precision-closeout-001`; original base
  `0cbfa430f99d99785c2aa35963a9ba7008d99e4f` (PR63).
- Implementation checkpoint: `556a41dccd1a7f9c6c7944561681e0744756f65d`;
  preserved ref `codex/borrow-precision-before-main-20261007` points there.
- Main being merged: PR66 MEMORY-SAFETY-003,
  `5b05b3e56f74cf82538adcd1763d7945bb3edd65`, upstream tree
  `be09896f232508f969762b0a873aac8005858c00`.
  The final handoff commit completes this already resolved merge with both
  parents. No rebase or later sibling integration is performed for the handoff.
- PR66's 7779 passing tests, three reviews and receipt belong to PR66, not this
  combined candidate. PR64 linkage and PR65 review tiers are included through
  this main merge. Only Astra lands or merges the interim PR.
- Full access is now available. The old unapplied retention proposal and dated
  approval failures are superseded; do not apply that stale patch over these
  owning repairs. The dated permissions log remains historical evidence.
- Use only this worktree's `pwsh ./tools/buk.ps1` for repository execution.
  Process-local heavy-run variables are `DOTNET_PROCESSOR_COUNT=1`,
  `DOTNET_DefaultStackSize=2000000`, `COMPlus_DefaultStackSize=2000000`.
  Freeze build/test inputs during every invocation; do not change global settings.

## Implemented and exercised, within the stated focused scope

The implementation is preserved, not declared complete. The existing
[focused evidence](focused-evidence-2026-10-07.md) records earlier results and
invalid-input reconciliations; its dates are not retroactive clearance.

| Mechanism | Implementation and observed evidence |
| --- | --- |
| Point-sensitive stores, targets and callback provenance | Shared `MirStoreRecovery`, `BorrowRecovery`, `BorrowForwarding`, `BorrowIssue`, `MirRelationInference` recover actual producers, selected fields/elements, callback completion edges and reassignment cuts. Earlier 261/261 preceded later edits. PR66 integration now recognizes `MirInitializeLocal` across occurrence inventory, store recovery, retention and closure forwarding. |
| Indexed token authority and scalar arguments | Held-token/index source precision, affine facts, consumed scalar-returning nested calls and argument authority were repaired at their owners, with positive/negative corpus and MIR coverage in the checkpoint. W05's old SEM202 headers were migrated to observed SEM125 without changing source. Broad post-merge coverage is still pending. |
| Nested storage and extraction cleanup | Bound/HIR/MIR extraction summaries distinguish authenticated `Discharged` from `Transferred` and `EnvironmentDischarged`. Four native Box/FromList return/failure cases and four source-free equivalents passed before integration; exact metadata and counters are in `RuntimeCancellationTests`. Pattern origins and scope cleanup retain PR66's mechanisms. |
| Claims and allocation backing | Strong/weak allocation backing is separate from payload access loans. Claim matrix and native expiry/mutation passed before integration; scalar Downgrade has exact producer/projected/imported Bound/HIR/MIR evidence. Source-free Upgrade and stronger lifetime counters remain gaps below. |
| EL1 catalog groundwork | `SemanticIdentity` contains typed transient rewrite maps; `SemanticTypeCatalog.completeIdentities` completes and merges structural identities, contracts and member IDs; shared borrowed-view descriptions cover real builtin applications. Six catalog tests passed. This pass is UNWIRED and does not implement EL1 acceptance. |
| Merge: fresh projection | `BorrowIssue.resultArguments` deduplicates relation visits to the same evaluated argument root. Previously duplicated KeepP loans caused SEM202 during fresh aggregate projection; the focused native fresh-projection case then passed. Distinct evaluated operands remain distinct. |
| Merge: indexed assignment | Removed `ElementViewStores`' timeless `carrierReaches` shortcut and its dead inventory. A future `c[0] = h.Span` loan had propagated backward into its RHS read. Canonical temporal store recovery now admits the existing HIR086/MIR legal row. |
| Merge: generic Copy descriptors | Extracted one `MirRelationCatalog.inPlaceSources`/`boundaryTypeAt` owner for body inference and P3c. Completion no longer keeps a shared Copy view struct's aggregate slot beside its carried fields. The artifact-only Get/Swap test passes source/native and source-free/native (85), retaining its backing-write and non-Copy negatives. Scalar-only roots, transfers and writable/unresolved ceilings are preserved. |
| Merge: closure argument guards | The same literal capture guard was both created and carried by a compiler argument temporary. `LiteralCaptureLoans` distinguishes direct literal guards from copied prior closure guards. `BorrowArguments` removes only a physically issued temporary guard already represented by the exact created source/authority. Three native fresh/stored/repeated closure cases return 7; prior+fresh aggregate guards still reject. Referent/backing loans and `ArgumentAuthority.conflicts` remain intact. |
| Merge: Replace payload and terminal writes | Payload observation recovery runs before `ProducersOnly`; both inference readers use the actual old payload, guarded by the shared relation-bearing predicate, then convert its result mode. `valueCompletions` reuses authenticated CFG successor/exit edges for retention, callback stores and forwarding. Payload writes in both instruction and terminator roots are collected. Forged return and branch exchanges of local backing reject the specific `MIR061 borrowed result cannot escape into Change storage`. Concrete Change-slot exchange returns old backing (42), permits unrelated new-backing mutation after last use, and rejects old-backing mutation (SEM202). |

## Implemented but not fully verified

| Item | Reproducer/filter and expected result | Current limitation and owner |
| --- | --- | --- |
| Combined PR66 semantic merge | Re-run the finite 291-row interaction selection retained in run `d16f4d14db2d40dfb7fe5f5a4008826d`, then targeted affected checks. All supported cells must pass and invalid authority/cleanup cells must still reject. | All four original merge failures were repaired and targeted afterward; that complete 291 selection has NOT been rerun on the final handoff. Shared F#/binder/HIR/MIR owners are listed above. |
| New literal-versus-copy classification | `FullyQualifiedName~copied prior closure` must reject, and `FullyQualifiedName~fresh and stored closure capture` must return 7. | Both were exercised after the marker change. The negative currently allows SEM125 or earlier SEM202 rather than pinning one diagnostic. Broader closure/capture controls and final review are still required; do not exclude all closure temporaries or all CaptureLoans. |
| New corpus and older controls | `tests/corpus/run/borrow-precision/closure-write-token-one-capture.buk` expects 7; `exchange-old-payload-backing.buk` expects 42. Preserve scope-body/structured-scope and two-closure view-versus-Change negatives, consumed-inner-closure and Copy snapshot positives. | The exchange and existing Copy snapshot corpus rows ran. The new closure row and most intended older controls did NOT match the final display-name filter because parameter display names are truncated. Do not count a filter's intended rows as executed evidence. |
| Old-payload inference through all boundaries | `FullyQualifiedName~concrete view exchange`, existing generic Replace source-free owner-cleanup case, and nearest source-free borrowed-payload counterpart. | Concrete source/native plus hostile terminal admission passed. New concrete borrowed-payload inference has no added source-free test yet. `MirRelationInference`, `BorrowRecovery`, P3/P6 and projected contracts must stay consistent. |
| Normalization budget preservation | `FullyQualifiedName~constant-sensitive applications` expects its established 3 requests and 218/219 boundary behavior. | It passed after removing duplicate parameter substitution from P3c. Wider summary suite last ran before that final adjustment; no limits were raised or budget bypass added. |
| Formatting/checks at final snapshot | `format -Check`, `check`, required affected selection and authentic final profile. | Last successful format preceded the final Pair fixture edit and two new corpus files. No final check or format verification was run. Latest incremental Release build had zero warnings/errors; no final-commit `build -Full`. |

## Missing functionality and evidence, with actionable reproducers

These are unfinished requirements, not merely tests needing a new oracle.
The [six-group manifest](manifest.json) retains 74 `pending-reconciliation`
finding rows with empty evidence arrays and eight umbrella requirements. Its
PR63 base and old mechanism descriptions are a historical census. Reconcile
EVERY row from actual outcomes, including already fixed, invalid input, obsolete
oracle, PR66 dependency and design-gated dispositions. Do not blanket-defer it.

| Outstanding item | Reproducer/required behavior | Owning mechanism, diagnosis and next discriminating work |
| --- | --- | --- |
| Six-group census and surviving precision cells | Manifest exact probe paths cover propagation, overwrite lifetime, f09/FR08 scalar calls, i13/FR25 tokens/holders/affine aliases, nested storage/temporary Box/product loops, DIAG-003/BA13/full EL1. Supported cases must admit with actual values/cleanup; invalid neighbors must reject. | Preserve checkpoint repairs but finish the finite outcome matrix. In particular inspect `g2c`, `g10b2b`, `g4b2b4`, `g4b2b5`, `g4b2c` and W05 rows and roadmap probes. Existing old descriptions are not proof of surviving defects or of closure. |
| EL1 initial source/import barriers | `fail/relations/el1-callable-identity-invariant-position`, equivalent `List[func(A): Span[u8]]` spellings, recursive `struct S { cb: func(S): Span[u8] }`, source-free equivalents. Expected one completed TypeId/public identity and no declaration-order cycle. | `SemanticTypeCatalog.completeIdentities` is not called. Register authenticated completed source nominal/template definitions, close declaration applications, then migrate source/import state before bodies and imported capsule decoding. Normal request/lookup funnels still intern raw contracts. Do not force declarations while interning, add equality aliases, fabricate definitions, or use a second binder. |
| EL1 typed migration coverage | Catalog tests cover structural parents, member IDs, unknown/missing readings and alias selection; actual bound/HIR/imported bodies and tables must also be rewritten. | Finish `SemanticIdentity`'s exhaustive Bound/HIR maps and owner migrations: TypeDefinitions results/templates/apps; TypeSyntax aliases; FunctionSignatures; DeclarationIndex/scopes; FunctionApplications headers/index/dedup; TypeNormalization slots/rules; interfaces/conformances; constants/results/frames; DeclarationContracts/cleanup; concurrency shape tables; DeclarationCompletionState and immutable Binding snapshots. Preserve the same captured state instance, traversal budgets/growth history, FunctionId/BodyId/LocalId ownership and sealed HIR authority. Reuse ClosureBinding's existing statement/expression mapper through BoundFlow and ImportedGenericHir's existing reconstruction owner. |
| EL1 member recipe gap | Tuple/application identities registered by IR adapters without source definitions must retain authentic FieldId/CaseId recipes when parents merge. | Completion's member maps currently rely on definitions; `registerTupleIdentity` and application recipes need exact owner-provided pairing. Never create empty synthetic semantic definitions as identity evidence. |
| EL1 future generic construction | Generic `func(x: T, s: Span[u8]): Span[u8]` with T=Span must equal the concrete type, including invariant arrays/containers and source-free generic callers; associated selections and dependent extents must use authoritative normalization. | An end-only barrier is insufficient: body-first `S[T]` instances can compare raw callable IDs before normalization returns. Recommended design is a pure virtual substitution graph adapter over a generic version of the ONE BorrowClassifier, using completed template borrowed views, real associated selection/constant normalization and existing work/growth bounds. Do not allocate fake TypeIds, activate Reconstruction as a shortcut, turn unknown into independent, or normalize constant-bearing shapes twice. `G[T] -> G[Box[T]]` must spend/reject through existing limits. This adapter is NOT implemented. |
| RE6 mutable callable adoption | `fail/relations/el1-callable-mutable-local-not-adopted` and named/closure body initialization should adopt the authoritative body contract; assigning a different contract must be a type mismatch. Missing reading still yields SEM357. | BodyBinding.adoptsKnownBody excludes mutable locals; NoopEvidence only avoids a SEM357 symptom. Adopt actual body-derived canonical type identity and migrate producer references from P3 named/closure contracts. No mutable-local special-case bypass. |
| SB7 migration | Remove callable relation annotations made redundant by actual EL1 from lib/dogfood/tests and remove the corresponding callables.md limitation paragraph. | NOT done. Only do it after real canonical identity/adoption works. Apply the Buk Stdlib skill/standards before Std edits. The current annotation stand-ins are preserved rather than claiming migration. |
| Callback completion behavior/counters | Five distinct-reference success/failure/caught-failure/Panic rows should observe 11/23/42 appropriately, preserve the chosen source through later descriptor replacement, and free each carrier once. | Earlier preliminary E1–E3 reported weak Count-only or equal-value oracles. Some positive transitive/field repairs now pass, but complete native allocation/cleanup edge matrix remains. Owners: canonical CallbackStoredView provenance, BorrowRecovery callback exits, BorrowIssue, BorrowForwarding, RuntimeCancellation allocation oracle. Include mutation negatives and preallocated replacement so a new allocation's Panic cannot invalidate an assumed restore. |
| Nested extraction loop/Panic cells | `RuntimeCancellationTests` consumed storage tests cover Box IntoInner/OwnedArray FromList return/failure. Add two iterations: first continue, second typed failure caught, payload reads before exit, exactly two semantic cleanups and one free per carrier, referent live during reads, zero duplicate/unknown releases. Add controlled Panic and zero/two-element FromList boundaries. | NOT implemented. Reuse existing allocationOracle and cleanup owners; do not infer cleanup from compilation. Existing source-free exported helper summaries/counters are valid narrower evidence. |
| Hostile Discharged self-certification | Starting from MustDropUseTests extraction seeds, delete/retarget the actual payload cleanup registration and remove Panic cleanup while advertised Discharged stays intact; require the intended HIR/MIR rejection. | Earlier exact Bound/HIR/MIR summary transport exists, but this registration/Panic hostile matrix is incomplete. Keep `Discharged`, `Transferred`, and `EnvironmentDischarged` distinct and authenticate cleanup targets/substitution through producer and imports. |
| Weak/Upgrade public/native boundaries | Source-free Upgrade must publish Option.Some backing from Parameter0 with exact projected hash/Bound/HIR/reachable MIR agreement; expired/upgraded-last-strong/weak-last-free order must satisfy native counters with zero errors. Also local scratch Upgrade escape SEM351 versus caller allocator positive, source and imported. | Scalar Downgrade source-free and native Weak expiry/mutation passed. Upgrade has no equivalent exact public import proof and the stronger free-order/counter matrix is incomplete. Owners: MirRelationInference/BorrowRecovery/MirCallContracts/claim lowering and shared backing/claim owners. Weak carries allocation backing without retaining strong payload access authority. |
| Bounded recursive point readers | Stress existing inference/recovery depth/work limits with recursive allocation/payload graphs; exhaustion must fail closed through the genuine owner budget. | Recursive allocationFactsAt wrappers share a caller checkWork that some callers supply as ignore. Audit/repair actual charging if necessary; no new limit increase or invented empty facts. This remains unresolved analysis, not a proven passing claim. |
| Index admission/evaluation integration cells | Extend HIR058/MIR073 hostile index fixture to direct Span/MutableSpan receivers, forging wrong result token type/index. Compound direct-index RHS callback rebinds the receiver: expect SEM202; index-only mutation twin remains valid and evaluates receiver/index once. | Existing hostile fixed-array fixture and PR66 compound-index native cases are retained. The direct-span sibling cells requested by targeted review are NOT added. Relevant owners: BodyBinding.bindPlace, HIR expression admission, MirValueVerification, materialized receiver/argument snapshots. |
| Final truth and publication | Correct stale PR65 memory-candidate wording to actual PR66 landing while preserving dated failed/pre-S3 history; reconcile ledgers, owner links and manifest evidence. Obtain combined reviews, final full build, grants, check and authentic stdlib-core receipt. | None of these final gates was completed. No review.json clearance or S3 receipt exists for this candidate. A draft PR is authorized before them only by the new human interim workflow. |

## Confirmed failures, fixed hypotheses and remaining risks

The earlier merged 291 selection failed four rows; later targeted work repaired
each. No claim is made that all combined tests are now green. In particular:

- Get/Swap's whole-slot SEM202 came from P3c keeping `source :: fields`, not
  abstract T body inference or a need to weaken source authority. Merely changing
  Change to Shared did not remove the storage source. The selected-entry reader
  fix alone did not solve it. Keep copied-result widening; narrow authentic inputs.
- Fresh projection's SEM202 was duplicate issues for one evaluated result
  argument, not initialize-versus-overwrite sequencing or a missing scope kill.
- Indexed assignment's future loan leaked backward through ElementViewStores.
  Use temporal recovery; no location-based SameAuthority exception.
- Closure SEM125 was a Created + Carried duplicate of one literal guard (trace:
  s Local23, loan2, issuePoint4, argument temp38). Transient passes cannot explain
  same-argument conflict. Distinct copied prior guards must remain independent.
- Replace's producer-only short-circuit and missing terminal write collection
  were actual owner gaps. Do not forward its result to the descriptor address or
  new incoming payload. The hostile test initially searched raw.Types for a Span
  application that is represented by raw.TypeApplications; it now uses its real
  argument recipe, without fabricated materialization.
- The new Swap test initially used Look MutView retention and correctly got
  SEM351. `language/borrowing.md` requires a Change target (lines 206–221);
  widening retention to Look tokens would be a semantic change, not this fix.
- P3c's added parameter list originally normalized a dependent type twice,
  changing the established budget count from 3 to 4. Reusing the already
  substituted parameters restored the original budget behavior; limits unchanged.
- The prior+fresh fixture initially called `pair.Left()`/`pair.Right()` and hit
  unrelated SEM105 member resolution. It now uses the ordinary `Call(pair.Left)`
  path and passes its borrow-negative assertion. No field-call facility was added.
- `g10b2-overwritten-in-block-valid` is invalid because a second allocation can
  Panic before independent backing is restored; `g2c/capture-view-store-transitive-valid`
  retains a callee-local array/Change input into caller storage. Preserve their
  exact SEM351 negatives and preallocated/local descriptor counterparts.

## Dependencies, overlap and excluded facilities

Coordinator D19 assigns bounded Box Look/Change parameter admission to the C
derives/error-composition writer in `F:/Buk-worktrees/error-compose-001`.
Our SEM150/provenance prerequisites are preserved, but do not independently
remove TypeDefinitions SEM149, InterfaceBinding SEM153 or HIR Box parameter
Take gates. Integrate C's logical mechanism, retaining both owners' evidence.

Likely overlap is Binding/BodyBinding/BoundFlow, TypeDefinitions/Normalization/
interfaces/imports, SemanticModel/Identity/Catalog, HIR admission/contracts,
MIR store/fact/borrow/cleanup/relation owners, LLVM callables and shared tests,
plus status/roadmap documents. PR66's `MirInitializeLocal`, storage-activation
MAY freshness, separate definite-assignment intersections, pattern origins,
exact payload Take/Replace and shared/direct token authority must survive.

Genuinely excluded facilities remain public failure-root algebra (f03/c04),
generic Send, opaque associated ItemRelation (RR15), stable escaping closure
environments, pending runtime containment and frozen Phase-8 BORROW-FINISH.
RR45 computed callable-result backing landed in PR61; linkage landed PR64.
These exclusions do NOT defer full settled EL1, ordinary supported storage
precision or concrete source-free contract evidence.

## Executions and preserved evidence

All paths below are in this retained worktree; test logs are ignored, not copied
into passing receipts. Earlier failures and executions remain intact.

| Run / invocation | Actual result |
| --- | --- |
| Pre-merge checkpoint history in focused-evidence | 261/261; native extraction 4/4; source-free extraction 4/4 plus adjacent cells in a 7/8 run; claim matrix 138/139 then corrected negative 1/1; catalog 6/6. These precede the final merge. |
| `d16f4d14db2d40dfb7fe5f5a4008826d` | Initial semantic merge 287/291, four failures above. |
| Temporary solver-trace build | Failed eight F# errors from using nonexistent MirFunction.Name; corrected to FunctionId. This build failure is not passing evidence. Temporary production tracing was later removed. |
| `d0bb74bc07654df4b454c91669bf483d` | 43/47; automatic full Release rebuild passed zero warnings/errors, same four failures. |
| `0098716d31aa40218e3a2714d52fa96e` | 45/47 after duplicate argument and future-loan fixes; descriptor and closure remained. |
| `8d30644ecc0445baa4eb62004949b285` | 47/48; Get/Swap source/source-free/native and hostile view typing passed, closure SEM125 remained. Incremental Release build zero warnings/errors. |
| `49c430a1cd1b419b8c8a4c438b42f19a` | 79/84: five failures were two missing-Span-recipe hostile fixtures, two Look-retention Swap fixtures and the 4-versus-3 constant budget regression. Three native closure rows passed. |
| `b863665b3f0c40f49fa1506f5adaf3e9` | 8/9: terminal hostile return+branch, native concrete Swap positive/negative, constant budget and three native closures passed; new Pair fixture failed SEM105 before borrowing. |
| `81c080a65e97424dbe1c0b0e5d3f40ff` (last invocation) | 3/3: prior+fresh closure borrow-negative, `run/memory-safety/closure-copy-capture-snapshot.buk`, `run/borrow-precision/exchange-old-payload-backing.buk`. Most intended display-name controls did not match. Latest build was tests project incremental, zero warnings/errors; R2R reused. |

The last three exact test commands (with the process-local variables above):

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~artifact-only Copy descriptor|FullyQualifiedName~HIR086 and MIR agree|FullyQualifiedName~fresh and stored closure capture|FullyQualifiedName~MIR view exchange|FullyQualifiedName~terminal view exchange|FullyQualifiedName~concrete view exchange|FullyQualifiedName~SummaryProductionTests'
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~terminal view exchange|FullyQualifiedName~concrete view exchange|FullyQualifiedName~constant-sensitive applications|FullyQualifiedName~copied prior closure|FullyQualifiedName~fresh and stored closure capture'
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~copied prior closure|DisplayName~scope-body-captures-view-and-change-source|DisplayName~structured-callback-scope-view-and-change-source|DisplayName~two-closures-capture-view-and-change-source|DisplayName~argument-closure-consumed-by-inner-call|DisplayName~closure-copy-capture-snapshot|DisplayName~closure-write-token-one-capture|DisplayName~exchange-old-payload-backing'
```

Preserve these absolute ignored evidence locations:

- `F:/Buk-worktrees/borrow-precision-closeout-001/.buk/test-results/<run-id>/`
  (TRX for each run above; inspect actual rows and counts).
- `F:/Buk-worktrees/borrow-precision-closeout-001/.buk/merge-trace-global.txt`
  (four original merge diagnoses).
- `F:/Buk-worktrees/borrow-precision-closeout-001/.buk/merge-argument-trace.txt`
  (actual Created/Carried closure guard identity).
- `F:/Buk-worktrees/borrow-precision-closeout-001/.buk/reviews/borrow-precision-closeout-001/tests-evidence-preliminary-2026-10-07.md`
  (pre-556a41dc working tree, PR63 base, run 540715d1 259/261; E1–E5; no final identity attestation).

Reviewer sessions `/root/correctness_review`, `/root/architecture_review` and
`/root/tests_evidence_review` performed targeted read-only merge analysis of
556a41dc plus the then-uncommitted PR66 merge/repairs. Their final comments
identified the P3c root source, terminal Replace gaps and duplicate literal
guard, and requested the boundary cells listed above. Later changes resolved
the StringView predicate drift at shared `carriesRelations` and strengthened
literal/copy guard classification. These are useful analyses, not final reports
covering the frozen handoff commit. No reviewer executed tests or granted
clearance. No final three-surface review, `check`, final Full build, grants or
authentic combined-candidate stdlib-core S3 was run.
