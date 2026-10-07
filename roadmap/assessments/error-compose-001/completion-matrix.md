# ERROR-COMPOSE-001 bundle completion matrix (PR70)

Writer generation 1: Claude Opus 5.5 (medium) under the 2026-10-07 Claude
takeover; rotated at ~640k tokens (handoff in the ignored
`.buk/rotation/handoff-g2.md`). Base PR65 `4972dbcc`; Sol handoff `7b3d6a77`;
PR66 merged at `1137cd92`. Historical failures and failed hypotheses stay in
the [handoff](consolidation-handoff-2026-10-07.md), the [manifest](README.md)
and the [execution inventory](execution-evidence-2026-10-07.md).

Dispositions: `open`, `implemented-unverified`, `done` (executed evidence),
`invalid-input`, `obsolete-oracle`, `dependency(<PR/owner>)`,
`out-of-scope(<reason>, <spec>)`. TRX paths are under `.buk/test-results/`.

## Handoff items

| ID | Subject | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| C01 | Direct Map/Filter/Collect SEM095 | done | corpus `iterator-direct-pipeline` in run 60/65 (c10-focused) and IteratorTests | Root causes: substituted concrete `i32: MustDrop` available rows became MustDrop roots (DeclarationCompletion.unpermittedObligationArgument now filters concrete subjects); HIR/MIR prerequisite proofs rejected MustDrop rows unlike TypeNormalization (HirTypes, MirFacts now admit them). Failed hypothesis (Sol): speculative Copy/MustDrop bounds. |
| C02 | Bare private `fails` + rejection matrix | done | `failure-set-bare-fails*.buk` (2 run, 9 fail) in 72/79 run (c02-focused; 7 failures = BlockClosure SEM410 migration debt) | Parser `InferredFailure`; fixed-point pre-pass in Binding.fs (`InferredFailureRoundLimit`, SEM413); SEM412 matrix; closures publish sets (dead SEM128 removed, oracle replaced). Trusted-boundary negative not in corpus (needs authority). |
| C03 | Generic duplicate typed arms / residual collapse | done | run b86bbfbf: 34/34 (`FullyQualifiedName~FailureSetTests\|(Category=Corpus&DisplayName~failure-set)`): `fail/failure-set-generic-duplicate-arms` (SEM415 @ 12:9), `run/failure-set-generic-duplicate-arms` (42), `run/failure-set-generic-collapse-move-only` (42), FailureSetTests `source-deleted capsules keep explicit arm selections for duplicate checks` (native 42, source-free 42, source-free SEM415 at the consumer call), `HIR re-proves each typed arm selection from its pattern` (HIR087) | Arm-level `Selection` on Bound/HIR arms, projected as the generic-IR `match-arm` key (cohort stays `generic-ir-9`, new in this PR). SEM415 in DeclarationCompletion (source templates, at the arm) and ImportedGenericHir (capsules, at the consumer call). Failed hypothesis then fix: the collapse case first hit MIR056 because MirMaterialization kept the set owner's `MirRetireLocal` after the member projection became the whole owner; collapsed-set retirement markers are now dropped (EC3). Rejected alternative: pattern-level selection variant (50 sites). |
| C04 | Set shape inference/unification | done (inference); set-valued member lowering split to C21 | run ef35eb14 394/403 (`FullyQualifiedName~FailureSetTests\|(Category=Corpus&DisplayName~failure-set)\|FullyQualifiedName~IteratorTests\|FullyQualifiedName~Inference\|(Category=Corpus&DisplayName~infer)\|(Category=Corpus&DisplayName~callable)`); the 9 failures are SEM410 migration debt (C19). New: `run/failure-set-inference` (reordered sets, Never remainder; 42), `fail/failure-set-inference-ambiguous` (SEM083), FailureSetTests `set shape inference agrees with explicit normalization in any member order` | Owners: `ExpressionInference.inferEquations` (set case: shared members by identity, one open member takes the remainder, requested as a canonical set; empty remainder is Never evidence like an infallible callable) and `containsInferenceType` (traverses sets); `TypeNormalization.failureSetShape` for `matchShape`; BodyBinding callable-address check admits a set with an open member. Two open members stay explicit. Found while testing: set-valued instantiation of a set member is broken in MIR (C21). |
| C21 | Set-valued generic member instantiation (MirFailureSetCast/Test) | done (no inventory row: IR operation, coordinator ruling on condition 5) | run c14c7f7c 47/47 (`FullyQualifiedName~FailureSetTests\|(Category=Corpus&DisplayName~failure-set)|FullyQualifiedName~failure-set casts`): `run/failure-set-member-set-valued` (regressions: `Forward[B \| Third]` was MIR021, typed/residual arm with `E = B \| Third` was native exit 3; tag order B\|Third -> A\|B\|Third differs; nested `Result[i32, E \| A]`; inferred set-valued E), `run/failure-set-member-ownership` (five cleanup-bearing tickets close exactly once: widen E = set/single/Never, residual narrowing, typed arm over whole E, collapse), FailureSetTests `set-valued members move each cleanup-bearing payload exactly once from source and source-free` (native 42 and source-free 42), MirVerifierTests `failure-set casts and membership tests reject malformed shapes` (MIR084 non-nesting cast, MIR085 repeated/empty members, MIR086 unselected narrowing and test admitting a non-target member, stale member-case payload MIR020). Broader run af32ab2a 365/389: 20 SEM410-only debt, 3 SEM410-induced, derive-recursive-box (PR69). | Owners: `MirModel` (`MirFailureSetCast`, `MirFailureSetTest` unary operators, classification as BoxIntoInner/fresh owner), `MirLowering.lowerFailureConversionWithRetirement` (identity-only set conversion), `MirMaterialization` value rewrite (`failureSetMembers`, SumCase/CaseTest/CasePayload/Transfer cases) and `castRetiredOwners` in `materializeFunctionsWithWork` block mapping (compose with PR68's MaterializationSelection there), `MirValueVerification` (MIR084/085), `MirCleanupVerification.invalidFailureSetNarrowing` + `MirContracts.verifyProgramMetadata` (MIR086), flow/cleanup/relation/transform sites beside BoxIntoInner, `LlvmPrimitives` tag map. Failed hypotheses: first materialization kept the payload transfer wrapper (MIR056), then lost the move for non-consuming payloads (MIR056); both fixed at the Transfer rewrite. Limitation: narrowing a borrowed non-Copy subject is not produced by current lowering and is not admitted. |
| C05 | Nested Result member arms, attempt, closure matrix | done | run 512a3ff2 64/64 (`FullyQualifiedName~FailureSetTests\|(Category=Corpus&DisplayName~failure-set)\|FullyQualifiedName~PatternCoverage\|(Category=Corpus&DisplayName~exhaust)`): `run/failure-set-result-member-arms` (attempt into `Result[i32, A \| B]`, `.Err(error: A)` arms, callable parameter `fails A \| B` caught with member arms), `run/failure-set-result-partial-reentry` (typed arm + residual binding arm; `try` re-entry into `A \| B \| Third`), `fail/failure-set-result-missing-member` (SEM065), `fail/failure-set-result-non-member-arm` (SEM386), FailureSetTests `a missing set member is named as a type-ascribed arm`, `source-deleted Result set arms select members in a consumer and a capsule` (native 25, source-free 25; capsule `Classify[E]` over `Result[i32, E \| A]`) | Fixed: SEM065 rendered the synthetic `.Member1(_)` case; PatternCoverage now renders failure-set member cases as `error: Type`. Closure bare-`fails` inference evidence is C02. |
| C06 | Owned failure cleanup, ABI/authority | open | — | |
| C07 | Stable identity/projection/layout completeness | partial | MemberResolutionTests + ProjectionFormatTests 94/94 | Fixed: emit runs scalar budget first (BKI160 instead of exception); conformance parameter keys symbolic (`StableKey.isConformanceParameter`) for BKI504. Remaining matrix (associated/const/witness params, malformed) open. |
| C08 | Missing-member fix, explain, dependency audit | open | — | |
| C09 | Failure API diff and presentation | open | — | |
| C10 | Adapter error algebra + adoption | done (Kernel), dependency(PR67) for LineReader/flagship | IteratorTests (file pipeline FileError\|ParseError\|AllocError with member arms == wrapper, native and source-deleted) in 60/65 run | MergeFailure fill deleted; explicit selections no longer bind (3 negatives). Docs updated (failure.md set rules, iteration.md strict merge and gated selection removed, generators.md, generics-interfaces.md, grammar.md `failure_type`/`typed_pattern`, Std standards IT4, stdlib ledger blocker). |
| C11 | Recursive/mutual derive, GR1 | dependency(PR69 nested SEM150) | `derive-recursive-box` fails SEM150 (expected until PR69) | Test-local Box conformances removed; uses published Kernel ones. GR1 open. |
| C12 | Six Box/List Eq/Hash/Ord | done (Kernel placement, coordinator ruling) | `derive-container-comparison` run, 2 fail negatives, ComparisonTests source-deleted consumer; 175/180 run (c12-focused) | Projection publishes builtin-template-head conformances under SEM414 predicate; MIR element index admits View of Copy. Hash output not observed (no HashState Eq); numeric mir work 4,516,524 → 4,740,732 (+4.96%). K6 conditions verified by gen 2: (1) decision-log D17 placement amendment; (2) DECL-CONTAINERS-001 adoption entry, HASH-001 adoption note, std.hash ledger blocker and package-architecture Kernel tier wording; (3) SB15 thin shells in `lib/Std.Kernel/src/kernel.buk:109-167`; (4) ComparisonTests `published Kernel Box and List comparisons execute with all sources deleted` (consumer package, no test-local conformances) plus negatives `fail/derive-container-missing-element-eq`, `fail/derive-container-scalar-hash`. |
| C13 | Empty/zero-case derive matrix | done (zero-case, vacuous From, generic producer); dependency(PR67 D15) fieldless native | run ec05656b 3/3: `fail/derive-zero-case-union` (4x SEM382 @ 11:2), `fail/derive-from-vacuous`, ComparisonTests `vacuous derive selectors get one diagnostic each and a selector-removal fix` (zero-case CAN014 removes the whole attribute and the repaired source binds; mixed `@derive(Eq, From)` keeps `@derive(Eq)`; generic `@derive(From)` producer has no diagnostic) | Fieldless struct Eq/Hash/Ord native and source-free wait for PR67 empty-product construction. |
| C14 | Box authority matrix + old ban negatives | done | 9 `fail/box-parameter/*`, `box-parameter-generic-interface`, BoxParameterTests exact IDs, rr16 negatives migrated to runs (175/180 run) | |
| C15 | Execution final contract matrix | partial | `suspending-call-without-await` rewritten (old oracle obsolete under EXEC-ERGO) | Default/SCC/published-ceiling matrix open. |
| C16 | PR66 memory integration | done | 72/72 focused (failure-set + memory-safety-003), g3c 40/40 | MirInitializeLocal in captureFailure and set dispatch. |
| C17 | PR69/PR67/PR68 integration | dependency(PR69, PR67, PR68) | — | |
| C18 | Std.Sync / lib markers | done | strict numeric policy over lib compliant (grants PASS) | CAN019 via `bukc facts check`; Linux sources via numeric-policy diagnostics. |
| C19 | Whole-repository try/await migration | dependency(after 69/67/68) | corpus survey 3631/3889: 251 marker failures, 7 non-marker (fixed) | Tools in `.buk/rotation/tools`. |
| C20 | Docs/ledgers/status closeout | dependency(all landed) | — | Decision log: D17 placement amendment, BH1 (proposed). |

## Member acceptance obligations

| Spec | Obligation | Disposition |
| --- | --- | --- |
| DERIVE-001 | From per eligible case + propagation; duplicate rejection | done (pre-merge Sol evidence; derive corpus passed in c12 run) |
| DERIVE-001 | Generic requires synthesis; missing field; Hash/Ord without Eq | implemented-unverified (corpus present, passed in c12 run) |
| DERIVE-001 | Empty types | dependency(PR67 D15) |
| DERIVE-001 | Vacuous derive (From, zero-case union) | done (C13 run ec05656b) |
| DERIVE-001 | Recursive Box/List + mutual | dependency(PR69) |
| DERIVE-001 | Source-free; explain | source-free done; explain open (C08) |
| ERROR-COMPOSE-001 | Normalization, injection, boundary conversion | done except generic duplicate arm (C03) |
| ERROR-COMPOSE-001 | Source-free sets + API diff | source-free done; API diff open (C09) |
| ERROR-COMPOSE-001 | Partial catch + match over Result | done (C05 run 512a3ff2) |
| ERROR-COMPOSE-001 | Bare `fails` | done (C02) |
| ERROR-COMPOSE-001 | Pipeline example | done (IteratorTests file pipeline) |
| ERROR-COMPOSE-001 | Adapter signatures; selections removed | done (C10) |
| TRY-MARKER-001 | Marker, nesting, Result re-entry, redundancy, closure | done (Sol TryMarkerTests) |
| TRY-MARKER-001 | Imported failing functions require try; value if | open / dependency(PR67) |
| TRY-MARKER-001 | Whole migration | dependency (C19) |
| EXEC-ERGO-001 | Direct pipeline without await | done (C01) |
| EXEC-ERGO-001 | Suspending / unresolved generic still awaits; warning/fix; source-free | done (ExecutionErgonomicsTests, rewritten negative); matrix rest C15 |

## Integration log

- K1: PR66 `5b05b3e5` merged at `1137cd92` (MirLowering captureFailure → MirInitializeLocal; HIR single patternHasTake; typed member arm binding origin).
- Coordinator rulings: D17 conformances in Std.Kernel; SEM414 single ownership predicate for declaration and publication; BH1 recorded as a proposed decision with outermost-nominal-head argument ownership.
