# Refactor handoff reconciliation — b53f2ebc

**Decision, 8 September 2026:** begin CORE-ARCH-001 before finishing constants
and indexing. The previous executor published its bounded named-extents slice
and stopped. The [saved goal](../autonomous-product-execution-goal.md) now covers
the comprehensive compiler refactor and maintainer documentation, R00–R11.
It stops there. The remaining product groups retain their relative order in
[the roadmap](../roadmap.md); none is silently included or marked complete.

## Published input and evidence

The clean checkout and fetched origin/main were both
`b53f2ebc5b5e53ed1afef57ead526a8e9847bf3f`. The publication's parent is
`9966a17772f9fba6418ccd1a9872da8a491419d1` and tree is
`6e92d6a42a086e1c0b46cf2859b37d13372528ff`.

The retained `semantic-generics-interfaces` receipt has content digest
`adbb9a309544b6e47cc234bdd063101728ffaba53ff71b9a714ab23632358e6e`
and receipt SHA256
`938221ec14b560dfad29b5532880f027985aa9835a6c8ddc7fe08f828fe9ba99`.
It lives under `.buk/receipts/semantic-generics-interfaces/`, named by the parent
and content digest. Its tree/parent, four TRX hashes and counts, attestation and
three actual reviewer reports were independently inspected during this handoff.
The terminal interval was 2026-09-08 16:23:42–16:33:33 UTC.

| Retained executed evidence | Result |
| --- | --- |
| Full suite | 2,038 passed, zero skips/failures |
| HIR / MIR / LLVM lanes | 148 / 221 / 30 passed, zero skips/failures |
| Windows native spine | Passed; the runner enforces exit 42 |
| Independent publication reports | Three; recorded report hashes match |

Verifier lanes overlap the full suite; do not add their counts together.
There was no Linux-native terminal step. Named-extent source-deleted consumers
remain bounded same-process evidence, not fresh-process distribution support.
This is retained compiler evidence, not a new test run or receipt for this
documentation change.

The associated numeric-policy report remains **report mode, noncompliant**:
518 violations in 30 files, 5/38 target qualifications passed, 33 diagnostic
failures and 27 unqualified sources. Windows accounts for 3/19 qualifications
and Linux 2/19; target compilation is not native execution. The refactor preserves
these limits and both governed profile modes. STD-MODERN-001 still owns the
later complete migration, zero violations and strict integration.

All four REC-5263 repairs are published: native authority `a80fbf0`, report-output
integrity `bc23236`, associated lexical scope `510e3fce` and index admission
`9966a177`. The latest slice adds declaration completion and named fixed-array
extents/SmallList capacities. Full constant positions, associated-value selection,
dependent defaults/generic values and ordinary indexing remain unfinished.
No capability state or evidence ID is promoted by this handoff.

## Source reconciliation and authority

The earlier plan inspected a working tree based at bc232367, including unpublished
work. It was not a clean checkout export. Of its 59 compiled files, 53 are
byte-identical to b53f2ebc; six changed:

| File in its existing assembly | Earlier / current physical lines | Required adjustment |
| --- | ---: | --- |
| Semantics/Binding.fs | 23,421 / 24,253 | Demand completion, initializer stack shape, actual body/application discovery and late cleanup |
| SourceSyntax/Syntax.fs | 2,972 / 3,031 | Ordinary expression syntax retained in type/generic extent positions |
| Semantics/SemanticTypeGraph.fs | 205 / 269 | Reuse completed containment suffixes under the existing work bound |
| Semantics/Concurrency.fs | 724 / 772 | Reuse completed crossing results; no failed result publication |
| Semantics/FfiBinding.fs | 115 / 115 | Preserve published resolved authority behavior |
| Semantics/FfiHeader.fs | 181 / 185 | Preserve published authority/header checks |

[source-inventory.json](source-inventory.json) records current hashes, counts and
the exact eight project compile lists. [source-anchor-map.json](source-anchor-map.json)
provides old/current hashes, alignment blocks and current declaration anchors.
Component source ranges are historical location aids. Follow current named symbols
and callers; never restore archived source or infer that an edited range is
equivalent merely because its line count matches.

The [main plan](plan.md) owns scope/order; the [module map](compiler-module-map.json)
owns final physical paths and compile order. For the changed declaration/body
cycle, [declaration-completion.md](declaration-completion.md) overrides older
frontend range dispositions and recursion descriptions. The component audits
remain binding for their unaffected algorithms. The existing
`status/compiler-architecture.json` continues to describe actual owners until
each extraction is implemented. The target map is not a second live ledger.

## The declaration boundary that must change in the plan

Named extents can demand constants, which use the ordinary expression binder,
which can demand declaration completion again. An after-the-fact worklist or
an initializer knot confined entirely inside BodyBinding cannot express all
the published paths without changing their behavior.

Create the concrete **DeclarationCompletion** owner after the semantic family
helpers and before BodyBinding. It sequences recursive declaration demand over
the real owners' prepare/finish contracts. Its one permitted reverse-edge
parameter binds an ordinary constant initializer. Binding closes that local
recursion using BodyBinding's prepared runner; DeclarationCompletion never
imports BodyBinding. This is one typed function parameter for actual recursion,
not a replacement BodyBindingServices record or second evaluator.

R01 extracts the shared type kernel and declaration state/preparation owners,
then moves demand orchestration into DeclarationCompletion using the current
initializer runner. R02 extracts remaining family algorithms, moves the ordinary
body driver, and deletes BodyBindingServices. The precise buildable substeps,
request/result ownership and context synchronization are specified in the linked
declaration plan. Empty future family files are never created to obtain the
eventual compile order early.

Preserve these current invariants during the relevant moves:

- Identity registration and representation completion are distinct. Unknown,
  active, failed and complete declarations retain separate cached outcomes.
- Initializer preparation returns before recursive execution. The current
  `prepareBodyBinding` and `runPreparedDefinition` split protects the existing
  128-admitted/129-rejected constant-depth boundary.
- One shared immutable declaration input reference keeps recursive frames small;
  the existing 256-admitted/257-rejected type-depth boundary must survive.
- Shape/type/ownership queries may allocate. Merge body context into the demand
  owner before entry and merge the latest context back on both success and failure.
- Constants retain lexical module/import, generic owner, Self, constraint and
  runtime-name masking behavior. Diagnostics retain their classification/precedence.
- Real demand feeds the growing application/body worklist. Summaries consume
  post-body snapshots, generated cleanup is idempotent and late-demanded, and
  canonical registered applications take precedence over imported placeholders.
- Preserve the absence of speculative body discovery and eager root-flag mutation.
  Containment/crossing reuse completed suffixes within existing work limits and
  publish successful cache facts only after diagnostic-free completion.

These are preservation requirements learned from published fixes, not newly
reproduced defects in b53f2ebc. Do not expand accepted source syntax or raise
limits to make structural extraction pass.

## Maintainer documentation and economical verification

The user requires an explanation of **what the file/module is, what it does,
and why/how it works**, plus local comments for difficult or ambiguous code.
The [F# standard](../../development/fsharp-code-standards.md) now owns that rule;
the workflow includes it in the existing three-reviewer set. Comments explain
ownership, invariants, phase assumptions and failure behavior for the maintainer.
They do not narrate obvious assignments or substitute for clear types/names.

R00 extends the existing architecture checker with a small header-presence
ratchet. Only byte-unchanged files from this 59-file baseline can temporarily
await documentation; new/moved/edited files comply immediately. R11 documents
all retained files/modules too and empties the ratchet. The existing architecture
ledger holds that state. Mechanical presence checking does not claim to judge
prose quality; independent reviewers check the explanations against actual code.

This handoff changes prose/planning/status only and uses **foundation** once
settled. It does not rebuild the unchanged compiler. Actual extraction slices
use focused existing checks during editing, three independent reviews, targeted
rereview after fixes, then one matching S3 and receipt-authorized publication.
Do not run a full tower per helper/file, repeat the unchanged baseline tower,
invent tests mirroring moves, or weaken required compiler/profile checks.
Reuse historical comparisons only while their inputs remain applicable.

After R11, stop and report the remaining CONST → INDEX → local inference work
as the next product group. A new feature goal will be discussed separately.
