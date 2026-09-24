# Batch C integration evidence

**Final status:** C and the subsequent unused-binding cleanup are published. The final publication record at the end supersedes earlier pending gates; failed attempts remain historical evidence.

This records R08-R11 implementation and qualification for compiler maintainers.
Batch A published `a907fb78c3b71cf4ee3ee3fc7362f715e3b20109`; Batch B published
`e7132311cbb70f14993937644cd9f361a41e02ed`. C is the last publication batch;
its independent reviews and terminal semantic-core receipt remain required.

## Final owners and admission

Codegen now owns layout, C scalar widths and foreign call pieces, cleanup dependency
facts, allocator call shapes, native-thread callback/structured carriers, and
runtime physical programs. Its independent runtime verifier and exact replan
comparison authenticate these facts. `Codegen.fsi` hides `VerifiedCodegenUnit`;
`BackendApi` admits raw public input once, then `LlvmModule` and `LlvmLowering`
accept only the admitted value. Accessing its immutable facts does not revalidate.
The four new downstream/same-compilation Codegen and LinkPlan probes use successful
public-access controls before checking each inaccessible constructor.

LLVM's twenty mapped files replace `Backend.fs`. Function/terminator builders
receive current function and block state explicitly. Physical-plan lookups replace
semantic scalar classification and structured field/case recovery. LLVM still
realizes native types, checks target-data agreement and enforces its existing
16384-step actual cleanup-emission bound. Codegen's dependency analysis retains
its distinct-edge graph and depth bound; a compact shared graph cannot bypass the
separate native expansion bound.

`CompilationHost` owns VS/compiler-runtime/SDK discovery and immutable file/hash
observations. `LinkPlan` validates ordered resolved inputs and constructs its
hidden token; the host revalidates immediately before native launch. Repeated SDK
library occurrences remain repeated. Linux retains symbolic library order and
no longer performs unused Windows discovery. New SDK hash capture can report
`LNK011` before launch when captured bytes cannot be observed. This is an explicit
native-input boundary correction, not a new target or toolchain search policy.
F# requires the raw `LinkPlan` record beside its same-named module, in the matching
signature and implementation; shared input records remain in `LinkPlanModel`.

`LlvmModule` scopes context, module, target machine and temporary object directory.
A primary Error/exception survives a secondary disposal failure; cleanup failure
on success propagates into native-owner classification. LLVM verification, target,
object IO and invariant categories remain distinct. Cancellation, OOM and unknown
exceptions propagate. Managed scope tests do not prove recovery from a native
process abort or measure native handle counts.

## Retained source and architecture

All retained production files received owner-specific maintainer overviews and
local invariant explanations where needed. The documentation ratchet is empty.
The historical source inventory and its pinned hash remain unchanged; the final
module map and live architecture ledger account for actual compiled owners.
There are still eight production assemblies and one parser/binder/HIR/MIR/backend/
package route. No compatibility implementation or future project was introduced.

The existing harness now rejects finite live-code references to displaced
BodyBindingServices/MirCore owners, backend scalar recovery, displaced structured
shape helpers and raw/readmission routes in the two admitted LLVM entry owners.
Its 21 negative mutations and positive comments/literals/longer-name neighbors
exercise these named rules. Masked syntax checks are not F# name resolution;
compiler signatures and independent review cover aliases, inferred types and
semantic ownership. Validation profiles and publication semantics are unchanged.

## Integration repairs and observed limits

Compiler feedback required explicit types at extracted recursive/record boundaries,
a current-function parameter for terminator emission, and placing async branch
closures after instruction lowering in their current block. An eagerly evaluated
partial application of recursive `runtimePhysicalType` caused a stack overflow;
eta expansion restores the actual physical argument before recursion. The aborted
TRX remains failed evidence, not a passing check.

New structured fixtures initially used a raw compiler session without imported
package facts and an async Main without RuntimeHost. Native structured planning
now uses the existing authenticated source-free compiler over the build's published
interfaces. Its positive and mutated-plan checks pass. Investigation of the proposed
direct Runtime Scope positive fixture found an existing HIR boundary mismatch:
closed work has a struct environment, while Scope.Spawn verification requires a
Direct callable type. The fixture preserves `HIR058` rejection. No verifier was
weakened and no positive Runtime Scope carrier execution is claimed.

The repeated cleanup-failure regression emits a separate valid Main unit after
each failure, checking that unrelated contexts remain usable. The first fixture
used module Unrelated despite the existing entry-module policy; it was corrected
to a separate Main compilation rather than changing that policy.

## Qualification record

Focused builds and test results are recorded here as they settle. The first broad
new-boundary run passed 14/16, and the next passed 17/19, both with zero skips;
the remaining fixture failures are described above. These are failed runs and do
not substitute for the final focused result or terminal S3.

No performance improvement, general cancellation completeness, fresh-process
consumer equivalence or Linux native execution is inferred from Windows results.
Existing query work/recursion limits and conservative refusals remain. Std numeric
report debt and incomplete runtime features retain their existing capability state;
CORE-CONST-001, CORE-INDEX-001 and STD-MODERN-001 do not start in this goal.
The repaired four-case selection passed with zero skips after a clean Release
build (48.07 seconds), TRX directory
`.buk/test-results/47e9e0fecc6f41ac8f01732cf9daad9f/`.
The broader BackendTests/FfiTests/AsyncExecutionTests/RuntimeScopeTests/inventory
union then passed 280 of 281 cases with zero skips in 6 minutes 58 seconds after
a clean Release build (50.39 seconds), TRX directory
`.buk/test-results/73229feb53e94443a71809bb2b881ad8/`. Its only failure was an
architecture test still reading deleted Backend.fs. That reader now checks all
current LLVM source files for the same four retired scheduler spellings; its
focused retry is required below. Passing cases include native controlled exits,
FFI/async behavior, imported structured facts and the opaque admission probes.
The harness architecture/self-test and repository truth checks also passed.

The module map keeps SemanticTypeGraph, SignatureBinding and EntryPoint at their
existing cohesive paths and reconciles the exact compiled order. Its permission
graph removes unused semantic-types edges from HIR/MIR and the host; the host's
actual imports edge is explicit. No semantic dependency or assembly was added.
All 37 primitive admission entries already matched current source exactly, so the
primitive inventory was not rewritten. Historical inventory hashes remain pinned.

The focused scheduler-reader retry passed 1/1 with zero skips after a clean Release
build (47.40 seconds), TRX directory
`.buk/test-results/56db0b0a6de84f21a01e738cc31942e4/`. Together with the 280
unchanged passing cases, this resolves the observed broad-run failure. Independent
whole-C review and the matching terminal S3 still govern publication.

## Independent review and C-LLVM-01 repair

Three independent whole-C reports were completed. Codegen and host/harness/
documentation scopes were clear. LLVM review found C-LLVM-01 in the inherited
checked StringView byte lowering: a load preceded the bounds select, so an empty
view could read null backing instead of returning None. The repair stays in the
existing MirStringGetByteChecked arm. Text and index are evaluated once; only the
in-range branch forms and loads the byte address, and a phi merges Some/None.

The initial new fixture failed binding because it used unavailable i32.From;
`.buk/test-results/82ed74c9606e4239b7926805c6d2d308/` is not native reproduction.
After replacing that conversion with direct u8 comparison, the unchanged lowering
failed all five regression cases in
`.buk/test-results/1a423f25e4574d90869417c9a4d88bc0/`: empty and large-index native
cases exited with access violation (-1073741819), while boundary/valid/UTF-8 cases
exposed the missing guarded branch in rendered LLVM. None was skipped.

After the branch/phi repair, all eight focused cases passed, zero skips, in
`.buk/test-results/2b9d8fe34f024c4e9c7fd6a8609ea651/` after a clean Release build
(41.88 seconds). The set includes empty, exact-length, large-index, valid ASCII
and UTF-8 checks, plus existing UTF-8, receiver-before-index evaluation and byte
iterator neighbors. The IR assertion inspects the general Read function so a
constant caller cannot hide an eager load. Targeted independent LLVM rereview and
the matching terminal S3 remain required; unchanged review scopes are retained.

## Separate diagnostic observation

The owner's IDE investigation identified 20 unused pure context-field aliases
among 43 declarations in HirOwnershipVerification.verifyBody. Root confirmed
that those local names have no later occurrence in the function. This does not
establish that the shared context fields are unused. They remain visible cleanup
debt in the published A owner; this diagnostic observation does not start another
refactor/review cycle or change compiler warning policy. The inspected project
configuration treats enabled warnings as errors but does not enable optional
F# warning 1182. A zero-warning build therefore does not prove absence of unused
locals, and this qualification makes no such claim.

The subsequent owner-requested maintenance cleanup removes these aliases and
other compiler-reported unused bindings throughout the solution. Normal builds
now enable warning 1182 as an error. Required evaluation, ordinal allocation and
work-budget checks remain; this does not claim whole-program API reachability.

## Terminal architecture-order correction

The terminal attempt on tree 22706e9d passed all 2080 full-suite cases with zero
skips in 8 minutes 37 seconds, TRX directory
`.buk/test-results/d9614e06104f4da695a522c342b4643d/`, then failed architecture
validation. The ledger listed imports after host although host depends on imports;
the harness requires dependencies to be declared earlier, beyond graph acyclicity.
The ledger now uses the module map's existing group order, with imports immediately
after projection. Group fields, permissions, source files and compile orders are
unchanged. The failed terminal attempt issued no successful receipt. Targeted
metadata rereview and a complete matching terminal retry remain required.

## Final publication record — reconciled 9 September 2026

Batch C published `95206bae059c236103fbb5d47a10673789085343`. Its final
semantic-core receipt is
`.buk/receipts/semantic-core/e7132311cbb70f14993937644cd9f361a41e02ed-48f273ae6e619fefd44ea2c144a54d776c581198d108fd710236c744eca551f1.json`,
with prospective tree `493b1b35393e19326fde4aedd54bb3f7b490b32c` and final
attestation `.buk/reviews/batch-c-final-review.json`. The targeted LLVM and
architecture-order findings were repaired and cleared before successful S3.

The separate cleanup published `64e8614923fe23a92f89d15e39a8858af23ef13c`.
Its final semantic-core receipt is
`.buk/receipts/semantic-core/95206bae059c236103fbb5d47a10673789085343-a0fb3b916c9bad1bf98eabbaac9be84be4420ef28b3166173a191bf8b4e88825.json`,
with prospective tree `6f18bfa123a167f2e53ed40fb4cb2063c1a02ee8` and
attestation `.buk/reviews/cleanup-attestation.json`. The screenshot's unused
aliases are removed; normal builds enforce FS1182 as an error.

Both final gates passed 2,080 full-suite, 165 HIR, 231 MIR and 39 LLVM checks,
zero skips, and native exit 42. The reconciliation independently matched all
eight referenced TRXs, six review report hashes and both attestation hashes.
No compiler tower was repeated for that documentation reconciliation. These
receipts establish their qualified Windows subset, not new Linux or fresh-process
source-free qualification. R00–R11 are closed; [current product slices](../history/post-refactor-slices.md)
resume the unfinished language/Std acceptance. Earlier pending statements above
refer to their exact historical candidates and do not reopen completed stages.
