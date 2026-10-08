# ERROR-COMPOSE-001 implementation and acceptance manifest

Worker C implements DERIVE-001, ERROR-COMPOSE-001, TRY-MARKER-001 and
EXEC-ERGO-001 in `slice/error-compose-001`, starting at
`4972dbcc5f7c74685849201647009906e4d4f860`. This manifest records obligations,
not executed evidence. Final integration and S3 await the coordinator's release
after memory/borrow closeout and workers A and B.

| Member | Semantic owners | Compiler owners | Required acceptance |
| --- | --- | --- | --- |
| DERIVE-001 | `language/derivation.md`, `language/types.md`, `language/generics-interfaces.md`, `language/source-ergonomics.md` | declaration generation, ordinary conformance admission/completion, requirement normalization, projection | consuming unary From; normalized duplicate rejection; empty/vacuous cases; structural Eq/Hash/Ord and missing field/Eq diagnostics; generic and recursive requirements; native outcomes; source-deleted consumer; explain |
| ERROR-COMPOSE-001 | `language/failure.md`, `language/iteration.md`, `language/grammar.md`, `compiler/projection-interface.md` | type catalog/normalization, failure conversion/capture, pattern coverage, HIR/MIR/ABI and projection | canonical flatten/deduplicate/Never/singleton normalization, including generic substitution; exact injection/subset/per-member direct From; partial catches/type arms; private inference and public refusal; API diff; owned cleanup and source-free/native pipeline |
| TRY-MARKER-001 | `language/failure.md`, `language/callables.md`, `language/grammar.md` | parser, body failure scope, closure scope, canonical fixes | missing marker/fix; nested-call coverage; two-step Result re-entry; redundancy timing; explicit fail; Never; closure boundary; catch/attempt/await/value-control interactions; imported calls; syntax-aware embedded-source migration |
| EXEC-ERGO-001 | `language/async-execution.md`, `language/iteration.md`, `language/evolution.md` | execution selection and summaries, canonical fixes, source-free contracts | concrete Direct calls/pipeline; unresolved and Suspending rejection; generic instances; redundant await warning/fix; stable published ceiling; native/source-free parity |

The final coordinated migration covers `lib/`, `dogfood/`, fixtures, corpus and
Buk programs embedded in F# after incorporating the actual preceding landings.
Negative assertions retain their original subject. No failure-root borrow
algebra, async runtime, general Meta, collection redesign or successor Stdlib
work is included.

Review surfaces are language semantics/interactions, compiler owners and phase
contracts, and behavioral/migration/native/source-free evidence. Three
independent Sol 6.1 XHIGH reviewers precede publication. Executed commands,
results, findings, identities and genuine S3 receipt references will be added
as they exist; no capability is promoted from this manifest alone.

## Focused execution

- Harness Release build: passed, zero warnings/errors (7 October 2026).
- `test -Filter 'Category=Corpus&DisplayName~derive-from'`: four executed,
  four passed, zero skipped. Native unary conversion/propagation and generic
  wrapping, normalized duplicate aliases, and vacuous-case location are covered.
  TRX: `.buk/test-results/7fc2bac999a5460db29e6f2d9a4f0b6d/k3nig_NULLPTRXDE_2026-10-07_15_04_13_net10.0.trx`.
- An initial filter using FullyQualifiedName selected zero cases and was rejected
  by the harness; it supplies no test evidence.
- The first marker/derive focused run executed 21 cases: all ten dedicated marker
  contracts passed; eleven dependency-backed cases failed because Kernel.Format
  still contained unmarked TextWriter calls. Its actual TRX is
  `.buk/test-results/0c62d7330d6a4eb0a69ff993f2463f3b/k3nig_NULLPTRXDE_2026-10-07_15_59_12_net10.0.trx`.
  The failed cases provide no native or source-free clearance.

Empty struct construction awaits worker A's grammar-context repair. D15 keeps
scalar Hash outside this bundle. D17 adds six ordinary conditional Box/List
Eq/Hash/Ord wrappers to Std.Memory, after recursive ordinary-conformance proof;
their final acceptance must use the published package and deleted source.

D19 adds ordinary Look/Change Box parameter admission across binder, interface,
HIR and MIR owners. The borrow worker retains nested-storage ownership; its
group-5 integration remains required. Existing parameter-ban negatives will be
migrated only after the bounded authority/cleanup/native/source-free matrix is
executed. Other SEM149/SEM153 owners retain their checks.

- Phase regression: 31 executed, 28 passed, three failed (TRX
  `.buk/test-results/008471f3531e40f48f7d7dd02c8c9808/k3nig_NULLPTRXDE_2026-10-07_16_24_25_net10.0.trx`).
  Structural derive native acceptance passed after retaining prerequisite
  producer metadata through MIR instantiation. Failures identified imported
  constraints omitted from prerequisite checking, a remaining Box parameter
  ban in MIR flow admission, and an invalid marker fixture annotation.
- Smallest invalidated recheck: three executed, two passed, one failed (TRX
  `.buk/test-results/fb95c97d4836429681852b73e53a74ba/k3nig_NULLPTRXDE_2026-10-07_16_28_28_net10.0.trx`).
  Derived generic protocol native and source-deleted import acceptance passed,
  as did direct shared-read/Change Box native execution. The marker fixture
  failed erased-interface admission before reaching its intended rule.
- The next recheck executed four cases: three passed, one failed (TRX
  `.buk/test-results/d19d90bf40bf4ad49e8d973ccf2027d9/k3nig_NULLPTRXDE_2026-10-07_16_34_55_net10.0.trx`).
  It passed the valid generic Selectable marker repair/fingerprint contract,
  derived generic source-deleted/native acceptance and direct Box native case.
  The ordinary Box protocol probe used `Equal` instead of canonical `Equals`;
  its failure provides no protocol-observation evidence.

- Ordinary non-Copy Box Eq/Ord observation passed natively (one executed,
  one passed), including independent allocations and owner use after comparison.
  TRX: `.buk/test-results/fcb55164fc2949f39745f131724ac2ff/k3nig_NULLPTRXDE_2026-10-07_16_36_45_net10.0.trx`.
- Execution/source-free/Box recheck executed six cases: five passed, one failed.
  The four execution contracts, including a source-deleted generic library and
  consumer-owned Direct conformance, passed; source-deleted generic Box Look,
  interface use and returned View also passed. The cleanup fixture hit a live
  assignment borrow before its intended counter observation.
  TRX: `.buk/test-results/e585287ba2c1496db341f9095052cca2/k3nig_NULLPTRXDE_2026-10-07_17_21_12_net10.0.trx`.
- Expanded execution recheck executed 36 cases: 31 passed, five failed. The Box
  caller-cleanup counter now passes natively. Four failures are blocked at
  missing `try` markers in Std.Sync before their runtime subjects; one exposed
  the missing redundant-await fix on builtin fixed-array iteration.
  TRX: `.buk/test-results/9a182538531a47ebb020b1af3f41c30f/k3nig_NULLPTRXDE_2026-10-07_17_31_37_net10.0.trx`.

- Execution/pipeline recheck executed six cases: one passed, five failed. The
  builtin redundant-await fix passed; four execution cases exposed missing
  stable identity for standalone source packages, and the pipeline exposed
  unresolved generic item cleanup admission.
  TRX: `.buk/test-results/44a0579a87c241d3bd3b7de281ab1833/k3nig_NULLPTRXDE_2026-10-07_17_53_32_net10.0.trx`.
- Execution and failure-set normalization recheck executed seven cases: six
  passed, one failed. All four execution cases passed after the identity repair;
  flattening, ordering, Never elimination and deduplication passed. The remaining
  generic test asserted the wrong body collection and was corrected to inspect
  the concrete call's failure type.
  TRX: `.buk/test-results/51461ca4f94a45128553b5844729b495/k3nig_NULLPTRXDE_2026-10-07_18_08_11_net10.0.trx`.
- Failure-set conversion recheck executed twelve cases: seven passed, five
  failed. Execution and scalar injection passed. Generic collapse failed HIR
  signature checking; source-free preparation requested a nominal owner for a
  structural set; native per-member conversion lacked a final dominating tag
  test. The missing-member fixture used a reserved type name. These failures
  provide no native or source-free failure-set clearance.
  TRX: `.buk/test-results/98dea1c2a0fe45a3a7243a0272e37cb5/k3nig_NULLPTRXDE_2026-10-07_18_29_31_net10.0.trx`.
- Owning-phase recheck executed twelve cases: eleven passed, one failed. Native
  per-member direct conversion and generic singleton collapse now pass. The
  source-deleted case stopped during library projection at target layout
  coverage for a structural set; it did not delete sources or execute its
  published consumer.
  TRX: `.buk/test-results/5141a59445c3480392fa405e0bbc73dd/k3nig_NULLPTRXDE_2026-10-07_18_38_21_net10.0.trx`.
- Handling recheck executed fifteen cases: eleven passed, four failed. Every
  semantic case, including typed member coverage and capture merging, passed.
  The generic source-deleted case built and executed 42, deleted library and
  consumer source, then compiled and executed its published consumer as 42.
  Four native corpus cases stopped while binding Std.Kernel because captured
  generic failures reached a type without a stable declaring owner.
  TRX: `.buk/test-results/b9b13d3bcee349a283ef23a9f87edcc2/k3nig_NULLPTRXDE_2026-10-07_18_52_48_net10.0.trx`.
- Stable-owner recheck executed fifteen cases: thirteen passed, two failed.
  Native conversion and generic collapse passed again, as did source-deleted
  execution. The two new native fixtures failed at the misspelled builtin
  `Bool`; neither had executed its intended handler/capture behavior.
  TRX: `.buk/test-results/a10733bb8d9c4d6fb7fa86d628b89ead/k3nig_NULLPTRXDE_2026-10-07_19_03_21_net10.0.trx`.

Projection cohort 19 shares positional generic conformance-head identity through
the semantic catalog's structural walker. The former projection-only head
walker is removed. Generic head bytes change with that cohort; actual generic
parameters retain keys under their declaring conformance and member owners.
Generic IR cohort 9 records flat failure-set boundary conversion plans.

- Final focused handling run executed eighteen cases: eighteen passed, zero
  failed or skipped. It includes native typed handlers, merged captures,
  partial-catch forwarding, boundary conversion, generic collapse and actual
  source-deleted generic execution. The incremental Release build and user
  compiler publication succeeded with zero warnings/errors.
  TRX: `.buk/test-results/9342bed05d78420e852402d407c9c3ea/k3nig_NULLPTRXDE_2026-10-07_19_09_02_net10.0.trx`.

The human subsequently requested an incomplete draft PR and consolidation
handoff. Implementation is frozen; final review and S3 have not run. The
[consolidation handoff](consolidation-handoff-2026-10-07.md) records missing
functionality, confirmed failures, dependencies and retained evidence. This
bundle is not complete or cleared for final publication.
