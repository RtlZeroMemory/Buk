# S20 CORE-OPAQUE-AGGREGATE-001 acceptance

S20 implements sealed aggregate authority and inline opaque projection for
defining-module APIs and source-deleted consumers. The implementation keeps
physical layout private; it does not claim named static opaque storage,
serialization breadth, fresh-process distribution or Linux native execution.

## Scope and owners

- `TypeDefinitions`, `BodyBinding`, `PlaceBinding` and construction/pattern
  binding own sealed construction, Look, Change and Take authority.
- `ProjectionDeclarations`, projection encoding/decoding and generic capsule
  verification own authenticated opaque construction, field, receiver-mode and
  operation facts.
- HIR/MIR authority, value and flow verification consume the exact owner,
  field, receiver mode and operation tuple.
- Existing layout, backing, cleanup and native owners remain authoritative for
  their existing contracts; S20 adds no parallel lifecycle or backend route.

## Acceptance matrix

| Contract | Evidence | Disposition |
| --- | --- | --- |
| Sealed struct and union defining-module construction/Look/Take | `ProjectionExecutionTests.sealed public shape and opaque whole-value transport survive source-free projection` | Accepted for the exercised scalar, generic struct and generic union forms |
| External sealed construction, Change, Take and nested field refusal | 20 source-present and source-deleted negative cases, including noncopy case-payload extraction, plus positive external sealed struct/union Look patterns and root whole-value match bindings | Accepted for the exercised forms; the borrowed-owner case retains source `SEM202` and source-free `MIR061` because source-free diagnostic rendering is a separate compiler diagnostic-owner concern, not a BKI boundary-fact claim |
| Inline opaque whole-value transport and owner APIs | Hidden/MoveHidden/DropHidden/Explicit/Represented source-deleted consumer; `MoveHidden.Read` observes the moved owner | Accepted for the exercised forms |
| View/MutView owner field access and backing transport | Called `BorrowPublic`/`ReadPublic`/`UpdatePublic` and `ReadHiddenView`/`UpdateHiddenView` APIs receive derived source-deleted views; mutation is read back through the owner | Accepted for the exercised `Public` and `Hidden` paths; arbitrary fabricated views remain refused |
| Generic sealed-union executable transport | `MakeGenericChoice` and `ConsumeGenericChoice` through source deletion, with external consuming-pattern refusal; a separate move-only sealed union permits external Copy payload Look through source deletion, its admitted Main MIR row has no `AccessTake`, and explicit payload Take reports `SEM190` | Accepted for the exercised generic owner and external Copy payload paths |
| Foreign generic capsule authority | Signed, rehashed foreign module bodies with direct sealed-union construction, a consuming case pattern or a called spoofed private helper under an applied sealed type fail generic capsule admission; the owner factory, owner consumer and original foreign caller load | Accepted for the exercised generic sum construction, consuming-pattern and helper-spoof paths |
| Private inline opaque representation | Two signed bundles change only the hidden field type; public declaration fields remain empty, public contract/API identity stays stable, and target identity changes. A sealed public field change changes API identity | Accepted for the exercised inline representation and sealed contrast |
| MIR operation authority | A known-valid Look-only opaque row admits the original body; changing an expression call or invoke terminator argument to a Change field pass with that row intact fails `MIR018`. An owner function returning an opaque field `MutView[i32]` records Change, while the same body with an authenticated Look-only row fails `MIR018`. An owner function extracting a move-only opaque field carries Take; a Look-only body row rejects a retiring field transfer with `MIR018`. An unchanged Look-only sealed union row rejects a forged retiring case payload with `MIR190`; the source-deleted generic owner consumer still executes | Accepted for the exercised direct receiver expression, invoke, mutable field view, retiring field and generic case paths |
| Imported represented-opaque View/MutView refusal | Type-correct View and MutView read neighbors report `SEM039` in both source-present and source-deleted consumers | Accepted; the shared member-binding owner now blocks external opaque payload fields |
| Native lifecycle observation | Inline opaque cleanup traces observe scope success, typed failure and controlled Panic; a two-resource opaque owner closes both nested resources once, with staged failure and Panic cleaning only acquired resources in order | Accepted for these finite Windows native paths; unsupported partial-owner construction is refused by `SEM173` |
| Fatal `Trap` boundary | Native process oracle rejects cleanup on `Trap` | Accepted for the exercised inline opaque path under the existing no-cleanup rule |
| Validated-header/parser consumer | Published package build, source deletion, `compilePublishedSourceFree`, link and exit-42 execution validate `[40,2]`, reject `[40,3]`, read sealed public data and call a hidden-owner API | Accepted for same-process Windows source-free transport; fresh-process distribution remains open |
| Baseline/O2 parity | The same source-free header, authority, view and opaque consumer returns 42 under baseline and admitted O2 | Accepted for the exercised native semantics and layout; no O3/size or Linux claim |
| HARNESS-DEV-LOOP-001 | Content-verified Release reuse, bounded ordinary test selection, timed commands, strict receipt integrity and regression fixture | Published S20 retains the bounded delivered outcome: frozen docs/test gates pass, while warm and representative Semantics body gates miss and transfer to COMPILER-PERF-001. Timing misses remain misses, never passes. |

## Fresh evidence

The exact candidate identity is supplied by the harness identity and final
review reports. This record does not duplicate a mutable tree/content digest.
Historical S19 evidence is retained separately and is not reused as S20
semantic evidence.

Fresh Windows checkpoint tests, all zero failed and zero skipped:

- SemanticCore and Projection combined with the MIR operation mutation tests:
  1504/1504, TRX SHA256 `384c8dac66ec249bbef8e72788493637320ea2016757a263f47eb478c92f4c07`.
- ProjectionConcurrency and NativeConcurrency classes: 20/20, TRX SHA256
  `d2432e488492bcd130d556abd5031f99dda3c8472cb8722c76209f508b1cbcb0`.
- The harness self-test and `-WithCompiler` fixture passed, including real
  numeric-policy receipt/publication checks and rejection of a corrupted
  downstream copied runtime assembly. The borrowed sealed case-pattern test
  failed at its assertion under a compiling guard mutation, then passed after
  restoration.

Harness benchmark recipe and raw logs are in ignored
`.buk/product-workers/HARNESS-DEV-LOOP-001/benchmark.json` and sibling probe
files. The old-route medians were 4.154s warm, 54.722s docs edit, 55.025s
test edit and 51.710s for a behavior-changing Semantics body edit. The new-route
medians measured before the final candidate were 3.806s warm, 3.777s docs,
20.187s test and 52.801s Semantics body. The later settled-code medians were
4.428s warm, 4.429s docs and 18.768s test; a compiler-leaf edit took 22.509s.
Frozen gates are 4.6s, 27.36s,
38.52s and 25.85s respectively. The body target is unmet; changed F# reference
bytes currently require downstream compilation. Final candidate and terminal
times remain pending, and these earlier probes are performance evidence only.

Two bounded follow-ups did not close the body gap: a single-process full-chain
rebuild had a 50.945s median, and `NoOptimizationData=true` still changed the
Semantics reference hash and rebuilt its dependents in 55.591s. Both experimental
changes were removed. Deeper F# reference-consumption analysis is required
before downstream compilation can be skipped safely.

After adding implicit ancestor MSBuild inputs, the matched warm median rose to
5.204s; docs and test medians remained 4.497s and 22.877s. One bounded
deduplication of ancestor discovery lowered warm to 4.741/4.626/4.664s
(median 4.664s), still above the frozen 4.6s gate. These later results
supersede the earlier warm pass. The compiler-body and warm gates remain unmet.
The owner accepts this bounded S20/harness delivery and transfers those
performance targets to the separate
[COMPILER-PERF-001 worktree slice](../compiler-rebuild-performance-plan.md). This does
not turn either miss into a pass or weaken the correctness, input-integrity,
review or strict S3 requirements for S20. The retained verification record
confirms the strict terminal receipt and publication; the timing misses remain
transferred rather than passed.

Release build had zero warnings and errors. Formatter check and `git diff
--check` passed. The retained verification record confirms three independent
clear reports, 15/15 receipt steps, 2787/2787 executed/passed TRX cases, strict
terminal/native exit-42 evidence and publication at
`99bc432fbd53643eab2ea106cf905bff56297432`. Its Windows/same-process scope,
fresh-process/Linux/layout/static-opaque nonclaims and transferred warm/body
timing misses remain unchanged.

## Explicit nonclaims

S20 does not claim stable physical layout, arbitrary fabricated View or MutView
values, named static opaque storage, Clone/derive breadth, serialization,
Linux native execution, fresh-process artifact distribution, full parser/LSP
products, implicit cleanup of a partially constructed opaque owner, or general
failure/Panic lifecycle parity beyond the exercised finite cases. Existing
lifecycle and backing suites remain the authorities for their already-published
bounded contracts.

## Publication authority

S19 is recorded as published at `e08d0bccbe499299947bf8959db13f160ff828ad`.
S20 is recorded as published at
`99bc432fbd53643eab2ea106cf905bff56297432` by the retained verification record
`.buk/product-workers/S20-SOL-HIGH/publication-verification-20260923.json`.
The coordinator may dispatch the owner-authorized BKI worktree and performance
worktree after verified handoff; BKI-CONTRACT-001 remains a new implementation
slice and is not implied by S20 publication.
