# PERF-VERIFY-001 member APPFACTS: completion matrix

Member APPFACTS of the Sprint 3 integration wave: decision APPFACTS1, ratified by
the owner on 2026-10-11 (rulings R61, R62, R64). Branch
`slice/perf-verify-001-appfacts`, base `8d6c5842` (AWAIT's READY head). Binding
scope: R61 (APPFACTS1), R62 (mechanism), R64 (the approved shape and the FP1
procedure), R9 (FP1), R58/R59 (full-diagnostics comparison).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Design

- **Owner of the loss.** `BorrowModel.boundaryLoanProgram.perFunction` mapped a
  template's declared and pattern locals onto each application through
  `body.FunctionApplications`. Instantiation keeps only dispatch and
  conformance-target rows and Specialized keeps none, so Instantiated, Specialized
  and Primitive verified a materialized ordinary application without its
  template's source-local facts (AWAIT T3.4d).
- **Survey (R62): rows cannot be kept.** Keeping every row after instantiation
  changes later consumers: `MirContracts` application validation (~1052-1140)
  admits at Instantiated only interface-slot rows or conformance-recipe rows
  (templates are wiped, so a kept ordinary row is invalid and rejected);
  Specialized sets `FunctionApplications = []` (`MirTransforms`, specialization);
  `MirVerification` reads rows by function id for generated bodies (~358,
  non-Concrete rows), effect maps (~768, `MirFacts` effect queries ~2495) and the
  interface implementation set (~1076); `MirSummaryScheduler` treats rows as
  catalog nodes (~1408). So the narrow field (R62, approved as R64).
- **Mechanism.** New `MirApplicationLocals = { FunctionId; TemplateFunctionId;
  LocalIds }` and `UncheckedMir.ApplicationLocals`:
  - `MirLowering`: set to the projection of the lowered application rows (the
    row list moved into one `let` before the record; it is the record's only
    local allocation, so local IDs are unchanged);
  - `MirTransforms.instantiateWithWork`: the SemanticGeneric mapping plus the
    retained rows instantiation added (interned conformance methods); the rows
    filter is unchanged (`retainedApplications`);
  - no later transform touches it (record copies);
  - `MirAuthority`: `EventEffectAuthority.ApplicationLocals` captured from the
    SemanticGeneric rows, extended by `afterInstantiation` with rows absent from
    the sealed mapping, and `body.ApplicationLocals = authority.ApplicationLocals`
    checked by `verifyEventEffectAuthority` at every phase (MIR063);
  - `BorrowModel.boundaryLoanProgram` takes `MirApplicationLocals list`; both
    callers (`MirVerification`, `MirBorrow`) pass `body.ApplicationLocals`; it
    no longer reads application rows.
- **Deleted.** The application-row parameter of `boundaryLoanProgram`; the
  test `BorrowDiagnosticTests."an already bound child has no computation to
  hoist"` (its program is now accepted; see APP-hoist).

## Tasks and obligations

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| APP-1 | Template-to-application mapping survives instantiation; Instantiated, Specialized, Primitive build SemanticGeneric's facts | implemented-unverified | `ApplicationLocalsTests."the template-to-copy mapping is sealed and the same at every phase"` | |
| APP-survey | Survey of later-phase consumers of `FunctionApplications` | done | Design section (read evidence, file:line) | Rows kept would be rejected at Instantiated by `MirContracts` |
| APP-seal | Mapping sealed by the authority; forged mapping rejected (hostile) | implemented-unverified | `ApplicationLocalsTests."a forged application mapping is rejected at every forged-input admission"` (SemanticGeneric, Instantiated, CodegenReady; retargeted and removed rows; MIR063) | |
| APP-accept | `runtime-spawn-direct-change-parent-write` (corpus) becomes a run case, exit 46 by execution | implemented-unverified | moved to `tests/corpus/run/borrow-fix-g1c2/`, `expect-exit: 46` | By hand: Spawn completes the work (41), `WriteThenJoin` writes 5, 41 + 5 = 46 |
| APP-accept-m | Its borrow-matrix mirror becomes `accept 46` | implemented-unverified | `tests/borrow-matrix/g1c2/runtime-spawn-direct-change-parent-write.buk` | |
| APP-keep | `generic-let-holder-token` stays rejected with identical diagnostics | open | corpus header; full-diagnostics comparison | |
| APP-r52 | What the R52 changed-function set must still contain | done (statement) | below | INT re-decides after CONFREF |
| APP-fp1 | FP1 shape change listed; comparison normalizes it away | open | `ApplicationLocalsParityTests` vs `tests/fixtures/perf-parity/t3-appfacts.json` (captured at `8d6c5842` with the same form) | `integration-only(FP1)`: t1-4, t1-5, t1-6 (already moved by T3.4); `AwaitShapeParityTests` (t3-4) fails at this head only by the new body and authority field (R64), INT composes the final comparison |
| APP-docs | Decision-log row APPFACTS1; docs of application verification | done | `development/decision-log.md` APPFACTS1; `compiler/mir.md`; `compiler/borrow-solver.md` | |
| APP-hoist | Deleted diagnostic test | done | | Its program (the matrix mirror) is accepted now. The `BorrowArguments.hoistEndsConflict` guard ("a prior pattern payload can replay old transient facts") loses its only known witness; kept (advice wording only) |
| APP-diag | Full-diagnostics comparison `8d6c5842` vs head: only the APPFACTS1 acceptance change | open | | |
| APP-mirwork | mirWork unchanged or lower | open | | |
| APP-ev | Corpus, BorrowMatrixSample, AwaitFacts, MirAsync, async, MirVerifier, PerfParity, FactProducerGate, `Slice=architecture`, check | open | | |

## R52 changed-function set after APPFACTS1

APPFACTS1 removes one cause of difference between a function's SemanticGeneric
verification and its Instantiated verification: the source-local mapping of a
materialized application. The set must still contain, for a sound narrowed
Instantiated verifier:
1. every function in which `resolveInterfaceCalls` devirtualized an interface
   invoke (R50/R52: slot and concrete-method contracts are unordered until
   CONFREF1 enforces refinement);
2. every function whose argument windows instantiation erased
   (`withoutArgumentWindows`);
3. every application instantiation adds that SemanticGeneric never verified
   (conformance interning);
4. materialized applications only where their instantiated body differs from
   the body SemanticGeneric verification materialized (causes 1-2 inside the
   application, or interning); an application with none of these now has equal
   facts at both phases. Today's definition (reference inequality, applications
   are new IDs) still includes every application, which stays sound; narrowing
   it needs a comparison with SemanticGeneric's verification-time
   materialization.
