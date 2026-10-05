# BORROW-EVIDENCE-001

Implement the bounded evidence assignment from the owner-authorized sequential
borrow completion contract, based on main `57c69dd8975c842788823fd19bf70d53260432e1`.
One writer, three independent reviewers, one PR; the orchestrator merges.

## Frozen implementation manifest

1. **Artifact execution.** Current two-file cases create a source-path dependency;
   they do not remove producer source. Keep source-present coverage, add a
   published-artifact mode using authenticated SourceFreeCompilationHost import.
   Owners: `tools/borrow-matrix.ps1`, `BorrowMatrixToolTests.fs`, compiler service
   publication/import and native link owners. Observe generic carried relations,
   callable contracts, view reads, escape/overlap and missing-bound rejection.
   Producer failures remain producer-stage results. CALLABLE-THUNK-LINK-001 stays.
2. **Evidence enforcement.** Ordinary run omits wrong-code from its default
   failure classes; the local ladder skips missing comparison evidence and treats
   differences as clearance. The runner owns classification and comparison;
   qualification must bind exact inputs, mode and compiler identities and require
   complete reviewed dispositions. Compiler-free controls cover incorrect exits,
   internal/tool failures, stale marks, missing evidence/IDs and twin disagreement.
3. **Finite generation.** Add K fieldstore/elemstore/isbind/ownertake, W midarg,
   C scratch and B scopehelper only in independently modelled combinations.
   Owners: generator and canonical borrowing/ownership/arrays/callables contracts.
   Enumerate a bounded positive/negative/last-use set before executing it, plus
   split-source reborrow and RR38 second spellings. Preserve explicit exclusions.
   Reuse narrow admission/mutation fixtures for the ten named omission controls;
   no production mutation switches or language extensions.
4. **Request identity.** Both runner engines memoize grant package names by case
   kind and declared header dependencies. Distinct native roots with no header
   dependencies collide. Reproduce exact PR51 Box/List in both orders and PR50's
   nine roots once before repair. Trace SemanticOperations/FfiBindgen; fix the
   complete cache identity at its actual owner, retain wrong-request rejection,
   and execute one bounded parallel control. Do not reduce global concurrency.

Canonical scope: G8 in [BORROW-FIX-ROUND-001](BORROW-FIX-ROUND-001.md),
[matrix format](../../tests/borrow-matrix/README.md),
[borrowing](../../language/borrowing.md), [ownership](../../language/ownership.md),
[arrays](../../language/arrays.md), [callables](../../language/callables.md),
[source ergonomics](../../language/source-ergonomics.md).

Excluded: public mixed-authority opaque algebra; Box parameter/direct-field,
generic/nested-storage restrictions; failure relations, generic Send and item
precision. Historical ce01/i01 HIR027 and i18/no-Std CMP001 keep their diagnostic/
qualification owners. No full suite, qualification triples or restoration of
ordinary S3 publication is claimed. Every tracked file stays frozen during runs.
