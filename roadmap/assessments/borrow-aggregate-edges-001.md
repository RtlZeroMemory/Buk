# BORROW-AGGREGATE-EDGES-001 evidence

Implemented in this PR on base `1d20226dfbb4e2c145d0767c886f178c5ac16ac0`;
qualification and merge remain separate. The [slice](../slices/BORROW-AGGREGATE-EDGES-001.md)
owns nested collection relation boundaries and fresh token projection retirement.

Opaque collection summaries retain every backing origin at the valid public
prefix. Precise initializer product/sum paths remain internal; independent
HIR/MIR validators still reject fabricated collection members. The distinct-origin
`Envelope.Values` control retains both `Parameter0` and `Parameter1`; its
short-lived inner-origin escape still rejects with SEM329.

Fresh token projection uses existing complete-product pattern binding, owner
retirement, statement temporaries and automatic reclaim. Canonical semantic
cleanup shapes include fixed arrays and contextual Copy; MustDrop stays explicit.
Loan and retirement consumers share the existing exact projection-store proof
and current immutable facts. Return spilling precedes temporary teardown. The
export owner preserves the actual loan source, so the unchanged computed-temporary
view guard still reports SEM354 rather than losing that witness behind its spill.

## Original programs and observable outcomes

- Original q5 SHA256: `f0d9663aa5c4a6b8e25b3b3e732b8ea41ecc5c184469dadc47cb927121d71bb8`.
  Raw original SYN030 at 9:28 is a reference. Semicolon-only body modernization:
  MIR027 → SEM202 at 20:5. Valid consuming control executes 42.
- Original q6 SHA256: `b78c67dfdd8a628e02695a9e8cbec237d048c6040455f09bedabf60a2a2b87b3`.
  MIR027 → SEM202 at 19:5. Valid consuming control executes 42.
- Original h1 SHA256: `3c5df345a0813e23568db3b9289acfb88c5570bb48abc6af88cad9898eb28d88`.
  Body unchanged, Std dependency header supplied: MIR046 → executes 42.

All 16 assigned source-path cases classify `ok`. Native neighbors assert real
first-byte mutation and exactly one unselected List free before the next
statement. Nested product/sum counters assert values and three backing frees
on consumption, three on controlled typed failure, and six allocations overall.
All three frozen native packages execute 42 and fail internally on the preserved
base. Existing counter C source/object and frozen Std inputs match before/after.

The published-artifact consumer executes 42 with producer source unavailable
and import reached. Producer/consumer input hashes are respectively
`89ee16d711be6015be84f4aa5654d29c13004887f4f9c4f302a09bb112da2b97`
and `b0dd6e54eacf8e009afc210f91bbc716b94b1e9705ace88be0e46c2f1674b4e4`.
Actual artifact/object identities are retained in its execution record.

## Executed checks and identity

Final execution tree: `11d5a138005304f9867f7514dbc1e026448aee0e`;
patch: `62c47236b31d1acf412c73965f518c9b138965fff25b1aa10dc724d7e4e105b7`.
This evidence document and its slice link are documentary additions afterward;
no production, test, oracle or execution input changed after that tree.

- `pwsh ./tools/buk.ps1 check`: truth, formatting, architecture inventory,
  33 architecture/fact-producer tests, tracked locks, scalars and default
  complete base-to-candidate diff check pass.
- `pwsh ./tools/buk.ps1 test -Filter 'Category=Corpus|Category=BorrowCore|Category=AggregateEdges|FullyQualifiedName~SummaryProductionTests|FullyQualifiedName~MirVerifierTests|FullyQualifiedName~HirVerifierTests|FullyQualifiedName~BorrowStructureTests'`:
  4,268 executed, all passed, no skips. Includes the whole corpus, unchanged
  computed-temporary guard, native counter rows and independent path controls.
- Whole snapshot: 3,248 exact inputs = canonical qualification 3,232 + 16
  promotions, with eight workers and no generated selection. Original base
  captures remain intact; their 3,237 + 7 + 4 union records each component's
  real compiler/engine identity.
- Strict `compare -Qualification` passes: store 3,064 / 45 changes;
  assigned 16 / 11; native 3 / 3; genuine artifact 1 / 1. Store/assigned
  records are exact subsets of the completed whole execution with parent hashes.
- Ordinary whole comparison is complete, with zero input/oracle/mode problems
  and all 48 differences reviewed. Its no-difference equality policy returns
  false deliberately. Strict whole judgement refuses exactly 32 preserved
  historical oracle classes; unchanged i18 has its explicit qualification owner.
  This is not whole qualification clearance.

Three independent GPT-6.1 Sol XHIGH reviews are clear: settled semantics;
producer/consumer ownership, architecture and standards; observable outcomes
and exact execution evidence. Each applies spec-alignment,
strategic-maintainability and test-adequacy with all required standards hashes.
No allowlist grew; four affected allowlisted function spans match base and
relation inference shrinks. No compiler primitive or verifier exception was added.

Local evidence root: `.buk/reviews/borrow-aggregate-edges-001/`. It retains
original inputs/provenance, every base component, final snapshots, exact approved
dispositions, comparison reports, historical refusals, native/artifact records,
TRX/logs, execution identity and reviewer reports/attestation. Earlier failed
intermediate checks remain visible; only corrected final results give clearance.

| Identity | SHA256 |
| --- | --- |
| Preserved base compiler assemblies | `971e2fc8f4a8d4e937c60bab4ae992ee87ab1dfbb9db5585eab787265acd1075` |
| Candidate compiler assemblies | `d0286d722716e2c742150b953028c11ac3ef5f7b26fcdc01065804b003f7f2d5` |
| Exact final whole inputs | `b2455f1ad38f378205e86ab9e8db19a03ffb90423a0abd70df83f2e809051cd0` |
| Final whole snapshot | `74d78590d178fba2ba4757f5f46d1f97061c93f6a563afcd8ca3553920ff17b6` |
| Reviewed whole dispositions | `46c5ad54c9b39de43f1424f1f3d4036018947d8ead232cf0007383e803d11072` |

## Every changed whole verdict

Source bytes and oracles are unchanged for every row. Exact before/after
verdict hashes and per-ID reasons remain in the approved dispositions.

| Case ID | Before → after |
| --- | --- |
| `roadmap/assessments/borrow-backlog-2026-09-probes/ri04-narrow-local-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vt06-sem351-conditional-reassign.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr17-return-method-view-of-use-owner.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/aggregate-edges/artifact` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/copybound-sibling.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/distinct-origins-valid.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/fixedarray-sibling.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/fresh-escape.buk` | internal → SEM351 / ok |
| `tests/borrow-matrix/aggregate-edges/h1.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/prefix-valid.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/q5-valid.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/q5.buk` | internal → SEM202 / ok |
| `tests/borrow-matrix/aggregate-edges/q6-valid.buk` | internal → executes 42 / ok |
| `tests/borrow-matrix/aggregate-edges/q6.buk` | internal → SEM202 / ok |
| `tests/borrow-matrix/box-take/span-payload-return-local.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10/g10-rr11-scratch-shared-escape-return.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10/g10-scratch-claim-direct-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10/g10b-interface-scratch-claim-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-callable-param-claim-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-closure-captured-scratch-allocator-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-downgrade-weak-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-generic-id-claim-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-local-callable-claim-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-raw-pointer-claim-retain-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-retain-claim-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-sf-generic-id-claim-escapes` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b/g10b-upgrade-claim-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b2/g10b2-closure-nested-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b2/g10b2-closure-struct-field-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g10b2b/g10b2b-downgrade-local-scratch-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g11b/escape-simple.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g11b/escape-stored.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2a/r3-double-store-local-view-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2a/r3-double-store-take-storage-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2a/r3-narrow-local-view-in-place-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2b2/shared-get-local-owner-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2b3/fr16-ra03-union-direct-local-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2b3/getter-result-case-payload-local-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g2c/capture-view-store-field-valid.buk` | SEM351 / known-failure → same SEM351 / known-failure; actual source witness |
| `tests/borrow-matrix/g2c/capture-view-store-field.buk` | SEM351 / known-failure → same SEM351 / known-failure; actual source witness |
| `tests/borrow-matrix/g6a/rr17-aggregate-method-view-of-use-owner.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g6a/rr17-call-arg-method-view.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g6a/rr17-call-of-use-owner-view.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g6a/rr17-match-arm-method-view.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g6a/rr17-return-method-view-of-use-owner.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g6a/shared-get-use-owner-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/g6c/retain-claim-view-escapes.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |
| `tests/borrow-matrix/relation-completion/list-owner-escape.buk` | SEM351 / ok → same SEM351 / ok; actual source witness |

The three separately identified native records and published-artifact record
each change from internal to executes 42 / ok; their mode/input identities
and exact verdict hashes remain in their own strict comparisons.

## Retained historical refusals and handoff

All 33 records below retain unchanged exact verdict hashes and old oracles:
25 false rejections, seven diagnostic mismatches and one internal. They stay
with BORROW-QUALIFICATION-001; this slice gives no clearance for them.

| Case ID | Retained class |
| --- | --- |
| `roadmap/assessments/borrow-backlog-2026-09-probes/er01-nested-storage-let.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/f03-failure-payload-take.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/f09-carried-loan-consumed-by-nested-call.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/f18-take-range-slice-temporary.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/fx03-generic-box-mustdrop.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-backlog-2026-09-probes/fx06-scope-child-body-view-body-write.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-backlog-2026-09-probes/i13-field-of-elem-asspan.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/i18-llvm-ownedarray-stringview-nostd.buk` | internal-error |
| `roadmap/assessments/borrow-backlog-2026-09-probes/md02-mustdrop-temp-field.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/ra02b-generic-shared-on-writable.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vt03-mutview-field-of-view-match.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vt04-owned-array-field-asmutablespan.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vw01-slot-set.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vw02-span-index-write-look.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vw03-let-token-write.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vw04-span-read-index.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/vw05-slot-get.buk` | false-rejection |
| `roadmap/assessments/borrow-backlog-2026-09-probes/w05-thread-scope-take-capture-callable.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-re-review-2026-09-astra-probes/c04-p51-stringmap-failure-payload.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr11-scratch-escape-take-capture.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr12-look-closure-taken-into-child.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr15b-generic-iterator-pull.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr15d-generic-iterator-first-item.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr19a-view-field-store-local-var.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr19b-view-field-store-fresh.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr21-token-reach-flow-insensitive.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr23-token-var-reassigned-old-reborrow.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr26-affine-var-pair-change.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr28-defer-constant-index.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr29-template-look-before-change.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr30b-take-then-look-sem117.buk` | wrong-diagnostic |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr31-view-item-token-field-alias.buk` | false-rejection |
| `roadmap/assessments/borrow-re-review-2026-09-probes/rr45-generic-callable-result-nested-argument.buk` | false-rejection |

After merge, qualification must refresh its compiler/build identity, canonical
store/whole scope including these 16 permanent promotions, native/artifact
evidence, source-witness verdict dispositions and final qualification receipts.
The full suite and generated triples remain qualification-owned. i18 layout,
LNK006 and the slice's other exclusions remain separate. No worker merge.
