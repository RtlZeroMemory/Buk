# CORE-INDEX-001 — source type and place admission

This document records the earlier bounded prerequisite. The later S01
[acceptance inventory](s01-const-index-acceptance.md) covers ordinary expression,
nested/general receiver and element-store implementation, plus the executed HIR
ownership-state investigation. The local/field-only limits below are historical.

This bounded prerequisite repairs REC-5263-04 after associated lexical-scope
publication `510e3fce0592809a8e34c9434d0a1bb4b8bac27c`. Use the
semantic-panic-trap profile with independent source, verifier and native checks.

The existing direct fixed-array producer must require an exact usize index and
an admitted element-place receiver before constructing BoundFixedArrayIndex.
Contextual typing alone does not validate the resulting type. Keep independent
HIR/MIR verification; malformed source must produce a binding diagnostic instead
of an infrastructure failure. Reuse one producer for local and general receivers.

The current place subset is a local or a field chain rooted in a local. Reject
unmaterialized array values at this admission boundary. Temporary materialization,
ordinary index expressions and nested element-place expansion remain part of
the full CORE-INDEX-001 outcome; this prerequisite does not redefine their final
semantics or introduce implicit ownership transfer/resource destruction.

Cover named bool/i32 and typed constants, local/field/value receiver neighbors,
valid usize reads, constant bounds and runtime Panic. Preserve the current
source evaluation and cleanup contract for admitted places.

The duplicate local-only producer is deleted. The remaining producer requires
exact usize after contextual binding and a local/field-rooted receiver, otherwise
reporting binding SEM218. Constant out-of-bounds values still report SEM219.
Copy results and non-Copy View results retain their existing meaning. HIR and
both MIR phases independently reject forged wrong-type and value-receiver nodes;
their checks are unchanged.

The initial 16 Windows cases reproduced 12 HIR058 infrastructure failures and
four passing usize neighbors in `cc8a9dab0c0a4fe58152b5b0b36bd382`.
The repaired admission/bounds filter passed all 18 cases in
`6c1c9c2c1306423e8c772b56d4b2de03`. Expanded run
`21e47fbe29b742d3a6c4978cd6fa19d6` passed 23 cases; its non-Copy fixture stopped
at existing SEM214 literal admission before indexing. Giving that fixture its
required explicit array type and adding verifier mutations produced eight
passing place-family/verifier cases in `aabcb5df94bc4822aaa7c647322b958a`.

The existing native resource fixture checks exact RIDU bytes on success and
bounds Panic for local and field reads: array acquisition R, index initialization
I, defer D, resource cleanup U. Acquisition is explicitly staged in preceding
let statements. These markers do not claim future Make()[Index()] evaluation.
The published generic repeat-count fixture now uses a named usize index after
source deletion and fresh generic instantiation in the same compiler process;
fresh-process distribution is not claimed.

Linux passed all 28 bounded cases with zero skips in
`83b146d46412479a9636ea5afabfab8e`, including the native resource fixture and
source-deleted generic consumer, using image
`sha256:127b8c8043080d7ba32f01ec8c50c16d89a5586c1cb8562154e78ccebc405e31`.
The harness completed host restore and authority restoration successfully.

Publication requires final independent review and the matching semantic-panic-trap
S3 receipt. Full CONST, INDEX expression/materialization breadth, inference and
whole-Std modernization remain separate unfinished outcomes. Existing 518 Std
numeric violations are not changed or qualified as compliance by this repair.
