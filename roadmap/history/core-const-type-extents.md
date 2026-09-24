# CORE-CONST-001 — declaration completion and named type extents

All four REC-5263 prerequisite repairs are published through
`9966a17772f9fba6418ccd1a9872da8a491419d1`. This constituent implements ordinary
constant expressions in fixed-array type extents and SmallList capacities under
`semantic-generics-interfaces`. The remaining CONST static positions and full
INDEX outcome remain unfinished. This constituent published as `b53f2ebc5b5e53ed1afef57ead526a8e9847bf3f` and the executor stopped. The owner now chooses [compiler refactoring](../compiler-modularization/plan.md) before the remaining CONST/INDEX acceptance.

## Contract and implementation

Native array syntax is only `[T; N]`. Source TypeSyntax and token-based generic
arguments retain the ordinary expression AST and use the same expression parser.
Type extents and SmallList capacities bind through the existing ordinary constant
initializer and Meta evaluator, require exact usize, and reuse normalized array
and application identities. No preprocessor or second evaluator is introduced.

Module, imported, inherent and generic-owner scalar constants retain declaration
scope. An owner's own named capacity can determine its fields without confusing
its registered identity with an unfinished nominal shape. Body annotations and
explicit type arguments use sequential lexical constant scope; runtime names mask
outer constants, and aliases retain their declaration scope.

Nominal, signature, interface and extern declarations register identities before
completion. Completion caches success or source diagnostics and bounds active
cycles/depth. Completed shape lookup and body queries share the declaration owner;
allocation-capable callbacks synchronize the semantic context. Ordinary constant
initializers use the ordinary body binder. Body/service construction returns a
runner before recursive evaluation, preserving the existing 128/129 depth boundary
without enlarging the stack or lowering the admitted depth.

Speculative body discovery is deleted. Actual body requests feed the growing
application worklists. Post-body definition snapshots supply field access summaries
and durable scoped-storage validation. Generic closure-environment exemptions use
actual allocated/imported template identities. Application materialization retains
declaration root flags; eager mutation of those flags is deleted. Existing ownership
and crossing queries follow payloads, while HIR validates current empty-case evidence.

Containment discovers completed shapes on demand. Query-local reverse edges permit
completed suffix reuse and cycle classification; the binder commits returned node
results only if completion emitted no diagnostics. Existing finite node, edge and
cumulative work limits remain. Crossing queries likewise use their bounded canonical
owner and preserve diagnostic failures. Static whole-module graph checks remain.

Static owner calls preserve resolver diagnostics, including wrong constant types,
overflow and dependency cycles. A successful type resolution without a usable owner
still reports the existing sum-construction diagnostic.

Generated collection cleanup uses one idempotent owner at both declaration and
body demand. Its bodies enter the final function set after actual application
work. Rejected applications likewise complete before their fields are queried.
Registered applications take precedence over imported shape placeholders, so
builtin ownership facts come from canonical materialization.

Declaration inputs share one immutable record of existing values and collections
across recursive resolution. This reduces generated F# call-frame captures while
preserving the existing 256-level type-admission boundary and 257-level rejection.

## Executed evidence

All cited runs executed with zero skips. Run IDs name local `.buk/test-results`
artifacts; these focused runs do not substitute for the terminal receipt.

- The unchanged four arithmetic/non-arithmetic constant depth-boundary checks pass:
  `c877bdba24e0458aa5be11b4a7fb24d0`.
- The module/local shadowing matrix covers parameter, result, field, own capacity,
  alias, local, generic array argument, SmallList and arithmetic-expression extents.
  Ghost module-capacity applications were reproduced before speculative discovery
  was removed (`d3380aefa682413881395317f618ef0b`).
- Body-only generic fields retain their access summary:
  `9aae01bb5cb848489903d5819d4d01ad`, 42 focused checks.
- Body-only durable scoped storage rejects; actual generic closure environments
  remain admitted: `091695311b12418ebf660aee08417dc4`, 532 checks.
- Named capacities execute through own fields, array returns, explicit generic
  array arguments and indexing with native exit 42:
  `7c8c760dee90450fbc5807d86930f7ec`.
- Matched named/literal generic-owner cases use `Holder[T].Capacity` in the
  open field and `Holder[i32].Capacity` in the concrete consumer annotation.
  Both build and execute with native exit 42:
  `dd8f582580434e069d2db43c43343094`, two executed, zero skips.
- Imported Capacity and local Empty appear in array types in the existing
  source-deleted repeat-count test. The original executable returns 42 before
  producer and consumer sources are deleted; the fresh generic consumer then
  links and returns 42 after deletion:
  `0d0652286fe14a7db991ba2af9278a63`. This is same-process source-free compilation,
  not fresh-process artifact qualification.
- Six constant-failure rows cover all three extent entry points. Five initially
  exposed SEM055 masking (`0b849942d739443a89a23430b506e4a3`); all six pass after
  preserving resolver errors (`6440708fe7d24a33ba8f304eaaa69c16`). That mixed run
  had seven passes and one field-replacement failure, subsequently repaired below.
- Early versus body-only generic field replacement initially differed. A recursive
  root guard incorrectly rejected existing empty-case uses and was reverted
  (`e984ea893db74202b24c276c4cf0ec41`). Removing eager application-root mutation
  passes nine existing/new guarded, unguarded and early/late cases:
  `8e107da5a9f9478b95b556f9000ecd1a`.
- The broader semantic, constant, generic, interface and closure set passes 595
  checks: `27c041568aae4171a78a9bdbcbf415a2`.
- Repeated containment over 1500 shared suffixes exceeded the unchanged work
  ceiling (`52a8097441374459bc2f9b8d793ff8f5`). Completed-node reuse keeps this
  workload below 15000 charged steps. Shared suffix, closed/exiting cycles and
  existing cumulative-ceiling checks pass: `ae561a1f0b4e4fbfa2239057adfbd428`.
- Terminal validation first failed Markdown reference integrity, then exposed
  late collection-cleanup and Rejected completion failures. The failed full run
  `b587c9afbaa9426884eeb03822f4a27b` ended with 1161 passes, 20 failures and a
  host crash; it produced no successful receipt. Cleanup/Rejected repairs pass
  33 focused checks in `4e444d052c724dcea78cd00ef6e2777e` and 46 collection/depth
  checks in `8ba67ef24e5e41f291f4058c34b602b5`.
- A subsequent full run `2b4aeee6e5a546ddbb22b4c9f5347e42` reached 1174 passes
  before an explicit stack overflow. The existing 257-level source type test
  reproduced it. Reducing recursive declaration captures passes both the new
  admitted 256-level neighbor and unchanged 257-level diagnostic test:
  `a7c2499d4ce9487eb8e1c82f791141bf`, two executed checks.
- Full run `e0cd735f7a40479bae48b58920b0a582` completed with 2022 passes and 16
  failures, all existing Std.IO SplitAtMut cases. Imported placeholder ownership
  flags incorrectly elided the required transfer. Canonical application lookup
  repairs all 16 cases in `f7b6ae8c975b4659886f558b82bcad5a`. No verifier check
  was weakened. These failed attempts were superseded by the successful settled terminal recorded below; none is represented as a passing run.

## Limits and publication

An early exact-open-owner cleanup concern has no established admitted initializer:
open-own construction encounters nominal cycle protection, unrelated owners infer
parameters, and retained generated closure bodies are not scalar constants. No
speculative cleanup-precedence change is included. Early conformance lookup can
change diagnostic ordering for an invalid Boolean extent; no admitted usize scalar
expression requiring that lookup is established. This constituent does not expand
Meta evaluation to runtime calls or conditionals to manufacture such a path.

Required remaining constant positions, associated-value selection, dependent values,
general constant parameters and full indexing are not completed by this constituent.
Historical whole-Std numeric debt remains 518 and noncompliant; no modernization or
fresh-process/complete target qualification is claimed.

Publication requires three independent read-only reports covering semantic behavior,
architecture, source ergonomics and evidence; exactly one settled terminal S3; and
receipt-authorized commit plus non-force push to origin/main. Focused review and test
success alone do not authorize publication or complete broad slice 1.

## Published terminal result — 8 September 2026

Published `b53f2ebc` from parent `9966a177`, tree
`6e92d6a42a086e1c0b46cf2859b37d13372528ff`, after three independent reports
and successful semantic-generics-interfaces S3: **2,038 full-suite tests,
148 HIR, 221 MIR, 30 LLVM, zero skips/failures, Windows native exit 42**.
The [refactor reconciliation](../compiler-modularization/reconciliation.md) retains
the exact receipt identity/hash and independent artifact checks. Numeric policy
remains report mode with 518 violations and 5/38 target qualifications; there
is no broad constants/indexing or whole-Std completion claim.
