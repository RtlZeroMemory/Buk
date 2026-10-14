# BORROW-CORE-001 member TOTAL-VERIFY: completion matrix

Member of [BORROW-CORE-001](../../../slices/BORROW-CORE-001.md) task T2.13 (claim C34): five
internal-error census rows. Branch `slice/borrow-core-total-verify-001`, base `ef13ad251`.
Design: [total-verify-design.md](total-verify-design.md). Every row is `open` until an
executed regression closes it; compilation alone proves no runtime claim.

## Re-anchor on `ef13ad251` (census refresh, plan §8)

| Member | Cited site (by function) | Claim on `ef13ad251` |
| --- | --- | --- |
| SPAN-INDEX-VIEW-COPY-001 | `HirExpressionVerification.verifyExpressionWithFacts`, `HirViewRead` arm (HIR054 "invalid Copy read through View") | site present; requires `expression.Type = payload && dispositionCopy payload`; execution pending GO |
| CLOSURE-RAW-VIEW-EVIDENCE-001 | `ForeignExpressionBinding.reconstructionEvidence` (records `header.Name` and the header's `unsafe` proof classes), called by `BodyBinding.bindUnsafeReconstruction`; checked by `HirExpressionVerification.validUnsafeEvidenceWithFacts` against `body.Name` and `body.UnsafeCallerObligation`; thunk named by `ClosureBinding.thunk` (`GeneratedNames.name steps`, `UnsafeCallerObligation = false`) | holds, and wider than the stub: the asserted proof classes also come from the enclosing header, so an `unsafe func` enclosing the closure mismatches twice (name and proof classes). Siblings: `MirContracts` `validUnsafeEvidenceSites` (category and range only), `ProjectionRehydration` (capsule sites) |
| VERIFIER-CONFORMANCE-EMPTY-SLOT-001 | `MirContracts.invalidConformanceTarget` (empty slot skipped: `not (relations expected).IsEmpty && …`; `targetHoldsNoView` builds its own classifier from `MirParameterPassing.borrowClassifier`); P6 `MirSummaryScheduler.refinesContract` (Owned-only carve-out, scheduler classifier); BKI202 `ProjectionConformanceVerify` (`projectedHoldsNoView`); shared leaf `SemanticModel.BorrowClassifier.holdsNoView`, `RelationDescriptor.refinesConformance` (`BoundaryRelations.fs`) | holds; three classifier constructions feed one `holdsNoView` leaf. The g10b/g10r inputs are borrow-matrix sample cases (recorded in `borrow-diagnostics-001/final-verdicts.json`), not `tests/corpus/run/memory-safety/` paths as the census pins say |
| FORWARDED-LENDING-DEFAULT-ICE-001 | MIR062 "inference failed" raised in `BorrowExports.verifyResultContract`; producer `MirRelationInference` / `MirSummaryScheduler` (P3b `associatedRelations`) | report site present; producer failure pending GO execution of the Sprint 1 probes q1, q1d, live-after-write |
| TEMPLATE-SUSPENSION-FACTS-001 | `MirBorrow.collectBoundaryLoans` (clears a template's `AwaitPlan`, R35(2)); `MirTransforms.specializedPlannedUses` and `prepareSpecializationWithWork` (FINAL-FACTS r2 N1) | holds; no ICE row (census `rowKind` template-stage): an acceptance-completeness row |

## Rows

| # | Item | DONE WHEN | Test and acceptance | State |
| --- | --- | --- | --- | --- |
| TV-1a | SPAN-INDEX: reproduce on base | Sprint 1 probe `span-index-shared-field.buk` executed on the merged base; stage and diagnostic recorded | executed probe output | open |
| TV-1b | SPAN-INDEX: binding/HIR agreement | the owner of the disagreement (binding's type of the indexed view read, or HIR's `HirViewRead` rule) repaired; verifier not weakened | corpus run case exit 42; variant through a `Shared` field `Get()` of a direct span element | open |
| TV-1c | SPAN-INDEX: negative twin | a non-Copy read through the same view still rejected with a user diagnostic | corpus compile-fail case | open |
| TV-2a | CLOSURE-RAW: one owner of site naming | the reconstruction site and its proof classes are recorded for the thunk that owns the body (nested closures included); BP-R13: one regression for the name and one for the proof classes inside an `unsafe func` | `GeneratedNameTests` known-defect test becomes build-and-run exit 42 | open |
| TV-2b | CLOSURE-RAW: strict authentication | evidence naming another function (sibling closure / enclosing function) stays refused HIR083 | forged-owner-sibling test | open |
| TV-2c | CLOSURE-RAW: method and source-free boundary | method-owned closure and a capsule round trip keep the site (`ProjectionRehydration`) | existing-GeneratedName-method variant; capsule test if reachable | open |
| TV-3a | EMPTY-SLOT: one holds-no-view classification | P6, the verifier and BKI202 call one function; the three local classifiers are deleted (BP-R13.3) | a test pins that the three routes agree on an empty slot; the hostile .bki projection and forgery tests still reject | open |
| TV-3b | EMPTY-SLOT: verifier compares empty slots | `invalidConformanceTarget` compares an empty slot with the Owned-only carve-out | tripwire: hand-built MIR conformance, empty slot, member `BackedBy(result.Some.State <- self.State)` past P6, rejected MIR027 | open |
| TV-3c | EMPTY-SLOT: no regression | g10b generic-wrapper, g10b list-u8, g10r string stay accepted; producer-import refusal (BKI202) unchanged | borrow-matrix sample; BKI test | open |
| TV-4a | FORWARDED: trace | the summary inference cannot produce for `Again`/`Get` under `.Forwarded` is identified | trace note in design | open |
| TV-4b | FORWARDED: repair owner | relation inference over an applied slot's associated relation repaired (not the MIR062 report) | corpus q1 run 42, q1d run 39 (BP-R13.2; no fallback without a data-backed QUESTION) | open |
| TV-4c | FORWARDED: unsafe twin | live-after-write read rejected | corpus compile-fail SEM202 | open |
| TV-5a | TEMPLATE: classify demands | suspension demands split by dependence on a type parameter | unit/MIR test | open |
| TV-5b | TEMPLATE: check at template | type-independent demands checked on the template body at SemanticGeneric; dependent ones stay on applications | corpus: unapplied (rejected), applied (one diagnostic at template), type-dependent (unchanged) | open (BP-R13.1: recorded flip authorized) |
| TV-5c | TEMPLATE: planned-uses inputs | `specializedPlannedUses` and the frame check read one input | focused MIR test | open |
| TV-5d | TEMPLATE: case list | each flipped case listed as VC1-T does | list in this matrix | open |
| TV-10 | v6 (BP-R22): MIR062 "relation contract of function#278 was not produced": a `@must_drop Holder { Value: source.One() }` built in a scratch block and returned with `take` | trace whether it shares FORWARDED's mechanism; fix at the owner (accepted or a located user diagnostic per the language owners); internal error gone both before and after C33's SEM351 fix | probe copied to ignored `.buk/probes/v6` (sha256 df9b2e41…ce059, deps Std.Kernel); corpus regression for the verdict established on each side of C33 | open |
| TV-11 | BP-R28: a consumer instantiating a library generic (`StepG[I]` with `List[I.Item]`) with a consumer-declared iterator type fails ConsumerVerification "ABI002 layout references an unknown type" in source-path and published-artifact modes | the ABI layout's type set includes the consumer-owned type an instantiation reaches through `I.Item`; the program is accepted, or rejected with a located user diagnostic if the language owners rule it a user error; the consumer verifier is not weakened | probes n1/n1b (copied to ignored `.buk/probes/rev-c33/`); regressions in both modes, plus a test that a hostile layout naming a type that really is unknown is still refused | open |
| TV-12 | BP-R28: a library build that exports a struct with `@cleanup` and no `@must_drop` fails with "BKI201 invalid callable contract: Close" | projection and verification agree on the cleanup member's contract; the export is accepted, or rejected with a located user diagnostic; the projection verifier is not weakened | derived from n1b (its `Resources` carries `@must_drop`; drop that attribute and export it from a library, as in n4); regression for a library build plus a consumer; hostile BKI201 forgery still refused | open |
| TV-6 | Verdict parity | corpus slices of HIR/MIR owners, borrow-matrix sample: no flip outside the rows above | parity runs, counted TRX | open |
| TV-7 | Determinism and work | job-count parity (BUK_JOBS 1, 2, 8) for MIR changes; mirWork delta reported with attribution | parity run; numeric policy | open |
| TV-8 | Census rows | five census rows and TV-10 to TV-12 closed (or the template row's recorded flip) with executed regressions | census refs | open |
| TV-9 | Pre-review | `Slice=architecture`, `test -Affected`, `check` pass | TRX paths | open |

## Rulings received

- BP-R13 (coordinator): (1) TEMPLATE-SUSPENSION's flip is authorized as this member's recorded flip. List every case as VC1-T does. Type-dependent crossings stay per application (R35(2)). Any other verdict change is BLOCKED. (2) FORWARDED: q1 is accepted (42), q1d is accepted (39), and read-after-write is SEM202. (3) EMPTY-SLOT: this member owns the one holds-no-view function. Delete the three local classifiers. The hostile .bki tests must still reject, the matrix sample must stay unchanged, and a test must pin that the three routes agree. (4) TEMPLATE edits stay in `MirBorrow.collectBoundaryLoans` and `MirTransforms.specializedPlannedUses`. Ask before touching MirAsync. CLOSURE-RAW: fix both the name and the proof classes, with one regression each.
- BP-R22 (coordinator): new internal-error row v6, recorded as TV-10. At GO, trace whether it shares FORWARDED-LENDING's mechanism and fix it at its owner either way. C33's fix (SEM351 for scratch escapes through Change→Change helpers) is expected to change its verdict. The internal error must be gone on both sides of that fix.
- BP-R28 (coordinator): TV-11 (ABI002 for a consumer instantiation of a library generic over a consumer iterator, n1/n1b) and TV-12 (BKI201 for an exported struct with `@cleanup` and no `@must_drop`). At GO, fix both at their owners: accepted, or a located user diagnostic if the language owners rule them user errors. Never weaken a projection or consumer verifier.
