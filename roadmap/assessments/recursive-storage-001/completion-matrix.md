# RECURSIVE-STORAGE-001 completion matrix

Working record of the implementation writer. Each cell of the
[acceptance matrix](../../slices/RECURSIVE-STORAGE-001.md#acceptance-matrix) gets
a state that is backed by a run. A run cell expects exit 42. A leak exits 103.

State legend:
- **pass**: the cell ran green in a focused corpus run on the named commit.
- **fail**: the cell ran and failed; the reason is given.
- **blocked(X)**: the cell is written but cannot pass until X lands. X is either an
  integration must-fix or a dependency slice.
- **todo**: the cell is not written yet.
- **written**: the cell is written but has not been run.

Last focused runs, all on branch `slice/recursive-storage-001`:
- After 510308af, `test -Filter "FullyQualifiedName~CorpusTests&DisplayName~recursive-storage"`:
  49 of 51 passed. The two failures were `linked-option-box` (blocked, A26) and a
  header typo in `obligation-inferred-application`, since fixed.
- At 1c8bb405, the section 5 cells ran in a focused run (see that section).

## Prerequisites (Step 0)

On the merged integration head 24ca951d:
- R1, R2, R3 and R4 run 42.
- R5 (A21) is resolved by the language rule: the moving spelling is
  `if node.Next is .Some(take b)`.
- R10 (A20): A20 landed (SEM321), so this slice uses it.
- R11 waits for Step 8 (the Option derive).

New integration must-fixes, which the coordinator has assigned to the integration
writer:
- **A25.** `x = F(take x)` inside a while loop is the MIR032 ICE "use of retired
  local". origin/main gives SEM123 for it instead.
- **A26.** The same idiom with an allocator-backed result is SEM202, "moved while a
  borrow is still live". It also fails for non-recursive types.

## Admitted shapes (run)

| Cell | State |
| --- | --- |
| linked-option-box | blocked(A26): its 1,000-node loop build is SEM202 |
| cons-union-box | pass (built recursively) |
| tree-list-children | pass |
| tree-ownedarray-children | pass |
| array-of-option-box | pass |
| smalllist-of-box | pass |
| opaque-wrapper | pass |
| mutual-forest | pass |
| generic-tree | pass |
| nested-generic | pass |
| nested-nonrecursive-storage | pass |
| view-carrier-node | pass |
| pop-into-inner | written: a `;` fix after the statement match; rerun pending. If its retire/restore loop hits MIR032, it is blocked(A25) |
| replace-subtree | fail: HIR004 "malformed statement". Diagnosis: the three `canImplicitlyRetire` walkers (binder, HIR, MIR) treat a recursive back edge as not retirable. Fix designed (handoff), not applied |
| scratch-list | pass |
| mixed-scratch-system | pass |

## Boundary twins (run)

| Cell | State |
| --- | --- |
| reaches-tree | pass |
| obligation-outside-cycle | pass (cleanup counted once through a Shared[Flag] counter) |
| list-of-holders-policy | pass |
| storage-mustdrop-policy | pass |
| unbounded-template | pass |
| bounded-template-explicit-disposal | pass (Make returns T, not i32; the handle is closed once) |
| derive-bounded-head | pass |
| zero-extent-box-array | pass |
| escape-union | pass |
| uninhabited-generic-argument | pass |

## Stack model (run)

Every cell here needs an iterative head-insertion loop.

| Cell | State |
| --- | --- |
| deep-linked-list-drop | todo, blocked(A25/A26) |
| deep-cons-list-drop | todo, blocked(A25/A26) |
| deep-left-chain-drop | todo, blocked(A25/A26) |
| deep-right-chain-drop | todo, blocked(A25/A26) |
| deep-chain-empty-kids | todo, blocked(A25/A26) |
| deep-inactive-case | todo, blocked(A25/A26) |
| deep-last-child-drop | todo, blocked(A25/A26) |
| bounded-non-tail-drop | todo (1,000 levels; it can be built recursively) |
| deep-list-in-loop | todo, blocked(A25/A26) |

## Remaining-element storage (run, Step 7)

All todo: Step 7 is not implemented. Today `list-of-list-discharge-remaining` and
`smalllist-clear` exit 103.

## Derives (run, Step 9) and Option/Result (Step 8)

All todo. Steps 8 and 9 are not started. The Kernel numeric-policy "before" numbers
are not recorded yet: grants at the base report 39 sources, 0 violations.

## Rejections (fail)

| Cell | State |
| --- | --- |
| inline-array, inline-smalllist, inline-zero-extent-array, inline-zero-extent-smalllist | pass |
| inline-dependent-extent | pass |
| inline-opaque (SEM044 at both members) | pass |
| inline-mutual-field (A and B; Holder only reaches them) | pass |
| no-finite-value-box, -array, -generic, -wrapper, -mutual | pass |
| obligation-field, -shared-field, -callable-field, -copy-callable-field, -list-of-resource | pass |
| obligation-concrete-application, -inherited-application | pass |
| obligation-inferred-application | written: SEM150 at both calls that request Tree[Handle] (14:40, 14:48); positions fixed; rerun pending |
| obligation-two-requests | pass (two syntaxes in one module); the two-module ordering needs an F# test (todo) |
| obligation-template-container (5 positions) | pass |
| obligation-template-box-create | pass |
| bounded-template-capture | pass (SEM321 at the binding) |
| bounded-template-async-frame | todo: ruling K42 (see below). Today the instantiated form reaches the LLVM003 backstop |
| precedence-inline-obligation, precedence-obligation-uninhabited | pass |
| growing-through-box | pass (SEM080 @ 7:1) |
| growing-mutual, -template-only, -inline | pass (SEM080 alone; no hang) |
| derive-growing-recipe | not rerun |

Changed and retired:
- `fail/generics/recursion-growing-type-field` now expects SEM080 alone. GR1 refuses
  the growing application, so no materialized self-loop is left to report as SEM044.
- The three `fail/borrow-precision/recursive-*-storage` cases are deleted. They are
  replaced by `no-finite-value-box`, `no-finite-value-array` and
  `tree-list-children`.

## Evidence-plan items

Not started:
- F# oracles: RuntimeCancellationTests exactly-once and the deep counting oracle.
- ComparisonTests source-free.
- CapsuleDispatchTests GR1 guard.
- BackendTests routine count, forced inline cycle, forced blocked cut and depth weight.
- SemanticFoundationTests fixed points and message texts.
- ThreadCrossingTests.
- AST scale.
- Ledgers and documents.

The closure-environment cut-caller row may depend on K39, which is
dependency(CALLABLE-ENV-DROP-001), as briefed.

## Rulings

- **K42 (coordinator, 8 October 2026).** Option A is approved, and the work is
  pending:
  - RS2 gets a third template position: a value still available at a suspension
    point is SEM150 there.
  - A run twin, where the value is consumed before the await, stays admitted.
  - The amendment goes into the decision log and spec §2.
  - The instantiated form gets its own fail cell.
- **A21.** The moving spelling is coordinator-approved. Spec appendix R5 still needs
  that correction.

## Flagship (P3)

Not checked yet.
