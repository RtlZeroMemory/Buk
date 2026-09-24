# CORE-GENERICS-002 — implied interface prerequisites

The finite mission is REC-6BF-04: an established `T: Strong` assumption supplies
the prerequisites declared by Strong when proving a direct generic requirement
or a conditional conformance. Self, interface arguments and prerequisite subjects
retain exact substitution. Cycles cannot manufacture unrelated evidence, and
application caches cannot borrow another declaration's assumptions.

Specialization owns the bounded assumption expansion and existing nominal
candidate selection. Binding supplies semantic substitution; HIR, MIR and
Projection use their existing structural substitution owners. Source-free
concrete conformance selection keeps its empty assumption context. The existing
protocol-only expansion is replaced by the same shared traversal.

The profile is `semantic-generics-interfaces`, with actual native and projection
checks. Finite acceptance covers direct/transitive implication; exact and nested
interface arguments; argument subjects; cyclic non-proof and bounded changing
instances; sibling cache order; independent HIR/MIR and projected conformance
mutations; and a conditional adapter executed from source and after source
deletion. Existing specialization ambiguity and conformance-shape restrictions
remain controls. Ordinary parameterized marker interfaces and argument-bearing
conditional prerequisites remain outside the admitted source subset; tests use
the existing consuming-method generic-interface form where needed.

The initial two-case run `0c271f5d` reproduced SEM095 for Strong while the unrelated
control rejected correctly. After Binding repair, `79ee7c84` passed all four
original/caller-scope checks. `4a935123` preserved four failed exploratory cases:
two used unsupported interface/conformance forms, and two exposed exact-only
inherent matching. Revised admitted fixtures and typed-owner repairs passed six
checks in `8d21d5af`. Native/source-deleted adapter run `91c6e47b` passed its one
case with exit 42 in both executions. Run `99f83fcd` passes all 12 later boundary
checks, including the source-deleted consumer that lacks the stronger assumption,
cyclic non-proof, changing-instance work exhaustion, sibling order, nested
arguments, argument subjects and projected owner mutations. The combined
prerequisite/specialization/generic-inherent run `3d643972` passes 61 checks with
zero skips. Failed builds did not execute tests or issue receipts.

The producer exports Strong, its Gate prerequisite and a conditional Adapter.
The consumer's generic Bridge requires Strong and invokes a separate generic
Readable function on Adapter. Both source and imported declarations return 42;
after deleting producer and consumer source, replacing Bridge's Strong assumption
with Gate rejects with SEM095. This exercises imported implication before concrete
instantiation, not just an already-specialized exported executable.

HIR/MIR mutations remove Strong's prerequisite while retaining the dependent
inherent implementation. Projection mutations remove the conformance assumption
or move it to the other owner parameter. Unmodified controls are admitted first.
No candidate-prerequisite grammar is widened: argument-bearing conditional
conformances still reject under SEM113, so their nested candidate substitutions
are not claimed as newly admitted behavior.

No terminal clearance, publication, broader conditional syntax, structural
conformance, full Std modernization, Linux execution or fresh-process compiler
qualification is claimed by this in-progress inventory.

The first terminal candidate passed 1629 full-suite tests (`bc53ba1f`), 110 HIR,
207 MIR and 30 LLVM checks with zero skips, plus native exit 42. Its final diff
check rejected an extra blank line at the end of the prior process publication
inventory. No receipt was issued. The whitespace correction and this failure
record require a refreshed reviewed identity and a fresh terminal run; the failed
candidate is not publication authority.

The corrected candidate passed its fresh semantic-generics-interfaces S3:
1629 full tests (`5ef51c84`), 110 HIR (`1eab4c92`), 207 MIR (`f8b986b4`),
30 LLVM (`d1e75ad7`), zero skips, native exit 42 and the final diff check.
Three independent reviewers retained clearance on the corrected identity.
Receipt publication produced `1a7efff2e563d1aac6b95a92ca2882b98c015a76`,
verified at origin/main. The bounded CORE-GENERICS-002 outcome is published.
