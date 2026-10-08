# RECURSIVE-STORAGE-001 completion matrix

Working record of the implementation writer. Each cell of the
[acceptance matrix](../../slices/RECURSIVE-STORAGE-001.md#acceptance-matrix) gets
a state that is backed by a run. A run cell expects exit 42. A leak exits 103.

State legend:
- **pass**: the cell ran green on the named commit, in a focused harness corpus run
  or, where marked "probe", through `bukc build` and the native executable.
- **fail**: the cell ran and failed; the reason is given.
- **blocked(X)**: the cell is written but cannot pass until X lands. X is either an
  integration must-fix or a dependency slice.
- **todo**: the cell is not written yet.

Last focused runs, all on branch `slice/recursive-storage-001`:
- At c5e0e6d7 (merged integration bca74555),
  `test -Filter "(CorpusTests&(recursive-storage|derive-growing|recursion-growing|store-reclaim|borrow-precision))|HirVerifierTests|MirVerifierTests|MirBorrowTests"`:
  504 of 522 passed. The 18 failures are 17 integration-only SEM416 cases (the try
  marker migration has not reached `run/borrow-precision/*` and eight
  `MirVerifierTests` sources) and `linked-option-box` (A26 shape, since rewritten).
- After that run: the stack-model cells, the rewritten `linked-option-box` and the
  K42 cells ran as probes (see their rows).

## Prerequisites (Step 0)

On the merged integration head 24ca951d:
- R1, R2, R3 and R4 run 42.
- R5 (A21) is resolved by the language rule: the moving spelling is
  `if node.Next is .Some(take b)` (coordinator-approved correction of appendix R5).
- R10 (A20): A20 landed (SEM321), so this slice uses it.
- R11 waits for Step 8 (the Option derive).

Integration must-fixes assigned to the integration writer:
- **A25** (landed at bca74555, merged at b5171950): `x = F(take x)` in a loop.
  `.buk/impl-probes/loop1` now runs 42.
- **A26** (open): reassigning a variable from an allocator-backed call result in a
  loop (`head = Push(take head, i)`) is SEM202. It also fails for non-recursive
  types (`.buk/impl-probes/nonrec`). Building nodes in place in the loop
  (`head = .Some(take node)` after `Box[Node].Create(...)`) is not affected, so no
  cell of this slice depends on A26 any more.

## Admitted shapes (run)

| Cell | State |
| --- | --- |
| linked-option-box | pass (probe, 5f7d2cc4+): builds in place; the `Push` call form is A26 |
| cons-union-box | pass |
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
| pop-into-inner | pass (c5e0e6d7). Drains a list taken by value. Before the borrow-recovery growth cut its check did not finish in 120 s (`.buk/impl-probes/growth-cut-before.txt`) |
| replace-subtree | pass (c5e0e6d7). Was HIR004 before the Step 5 retire walk |
| scratch-list | pass |
| mixed-scratch-system | pass |
| generic-wrapper-cycle | pass (c5e0e6d7). Replaces PR69 A11's `fail/borrow-precision/a11-generic-wrapper-recursive-storage` |
| recursive-template-applications | pass (c5e0e6d7). Replaces A11's `a11-recursive-template-storage` |

## Boundary twins (run)

| Cell | State |
| --- | --- |
| reaches-tree | pass |
| obligation-outside-cycle | pass (cleanup counted once through a Shared[Flag] counter) |
| list-of-holders-policy | pass |
| storage-mustdrop-policy | pass |
| unbounded-template | pass |
| bounded-template-explicit-disposal | pass |
| bounded-template-async-consumed (K42 twin) | pass (probe, c5e0e6d7): Tree[T] consumed before the await, a Look parameter across an await, a non-template passing Tree[i32] to an awaited call; the handle is closed once |
| derive-bounded-head | pass |
| zero-extent-box-array | pass |
| escape-union | pass |
| uninhabited-generic-argument | pass |

## Stack model (run)

All nine build their structure in place in a loop (no A26 shape) and pass as
probes after c5e0e6d7: deep-linked-list-drop, deep-cons-list-drop,
deep-left-chain-drop, deep-right-chain-drop, deep-chain-empty-kids (1,000,000
levels each), deep-inactive-case (1,000,000 `Step` levels), deep-last-child-drop
(100,000 levels), bounded-non-tail-drop (1,000 levels) and deep-list-in-loop
(10,000-node lists with `continue` and `break` exits).

## Remaining-element storage (run, Step 7)

Every cell below exited 103 (leak) on the build before RS7
(`.buk/impl-probes/rs7-before.txt`), except the boundary twin.

| Cell | State |
| --- | --- |
| list-of-list-discharge-remaining | pass |
| ownedarray-of-list-discharge-remaining | pass |
| smalllist-of-list-discharge-remaining | pass (boundary twin; passed before RS7) |
| smalllist-iterator-discharge-remaining | pass. A partially consumed iterator, dropped: fixed by the SmallList iterator storage edge (MirFacts.storageMembers, LayoutPlan.cleanupChildren, reclaimValueWith) |
| smalllist-clear | pass |
| partial-list-discharge-remaining | pass (leak-only twin of the oracle row) |
| list-tree-discharge-remaining | pass |
| add-overflow-panic | pass: exit 101, the teardown balance check passes (leak-only twin of the oracle row) |

Disposition: SmallList has no source `DischargeRemaining` for an obligation-free
payload. The method exists only for MustDrop payloads
(`DeclarationCompletion.completeCollectionCleanup`), whose policy is never the
no-op, so the SmallList cells use the implicit discharge at scope end.

## Derives (run, Step 9) and Option/Result (Step 8)

Step 8 started (uncommitted at rotation, then committed as WIP):
- `@derive(Eq, Ord)` on `Option` and `Result` in `lib/Std.Kernel/src/kernel.buk`; probe
  `.buk/impl-probes/opt1` (None < Some, Some(1) < Some(2), Ok < Err, Compare) runs 42.
- `locks -Apply` regenerated the dogfood (bsum, Rift, Weave) and four s18-o2 fixture locks;
  `grants` passed (strict numeric policy compliant, 39 sources, 0 violations).
- SB15 numeric-policy session numbers (`.buk/impl-probes/numeric-policy-{before,after}.json`):
  before mirWork 9,757,663 and importedBytes 13,500,167; after mirWork 9,948,205
  (+190,542) and importedBytes 13,730,481 (+230,314). importedBytes is 10.7% of
  MaxImportedBytes (128 MiB). mirWork is 99.5% of MaxMirWork (10,000,000) if the policy
  run is one query request: report to the coordinator (pre-existing 97.6%).
- The six Option/Result cells and R11 are todo.

Step 9 todo. The AST-scale program (`.buk/impl-probes/ast.buk`, six-type SCC with derived
`Eq`) builds in about 5 s and exits 42 as a probe; its F# test is todo.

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
| obligation-inferred-application | pass |
| obligation-two-requests | pass (two syntaxes in one module) |
| modules-obligation-two-requests (package case, review F4.1) | written, not run: SEM150 at src/alpha.buk:3:30 and src/zeta.buk:3:30 |
| obligation-weak-field (F7) | probe: SEM150 at 7:1; message said "a Shared claim", renamed root `Claim` ("a Shared or Weak claim"), unbuilt |
| obligation-erased-field (F7) | probe: SEM180 at 8:21 alone; source cannot store an erased owner |
| allocator-member (F7) | probe: SEM148 alone (Allocator is not a root) |
| obligation-generic-wrapper-once (F7, A11 property) | probe: SEM150 once at Node (10:1) |
| obligation-template-own-member (F7) | FAIL (probe): SEM150 at the declaration 7:1 AND again at `Tree[i32]` 8:18; spec says once at the declaration. Open defect |
| bounded-template-async-let (F4.3) | probe: SEM166 at 17:5 (a `let` of Tree[T] cannot exist in the template) |
| bounded-conformance-async-frame (F7, K42 in a conformance) | FAIL (probe): SEM108, generic interfaces are outside the admitted subset; rewrite with a non-generic interface |
| obligation-template-container (5 positions) | pass |
| obligation-template-box-create | pass |
| bounded-template-capture | pass (SEM321 at the binding) |
| bounded-template-async-frame | pass (probe): SEM150 at the await; admitted before K42 |
| bounded-template-async-frame-instantiated | pass (probe): SEM150 at Hold's await and at Start's await; LLVM003 before K42 |
| bounded-template-async-local | pass (probe): an owned pattern binding held across an await; admitted before K42 |
| bounded-template-async-argument | pass (probe): a Tree[T] argument of an awaited call |
| bounded-template-async-operand | pass (probe): SEM173, the existing rule, covers an operand evaluated before an await |
| bounded-template-await-for | pass (probe): a parameter held across `await for` steps |
| precedence-inline-obligation, precedence-obligation-uninhabited | pass |
| growing-through-box | pass (SEM080 @ 7:1) |
| growing-mutual, -template-only, -inline | pass (SEM080 alone; no hang) |
| derive-growing-recipe | pass (c5e0e6d7): SEM080 alone (A11 had pinned SEM150 too) |

Changed and retired:
- `fail/generics/recursion-growing-type-field` expects SEM080 alone.
- The three `fail/borrow-precision/recursive-*-storage` cases are deleted, replaced
  by `no-finite-value-box`, `no-finite-value-array` and `tree-list-children`.
- PR69 A11's two `fail/borrow-precision/a11-*` cells became the run cells
  `generic-wrapper-cycle` and `recursive-template-applications` (merge b5171950).

## Step 5: walker audit

- Binder `canImplicitlyRetire`, `HirTypes.canImplicitlyRetireWithFacts`, MIR
  `retirable` and `dischargeLosesObligation`: one shared-visited walk
  (`GraphComponents.allReachable`); a back edge adds nothing.
- `BorrowRecovery.recoverLoadedLocal` and `stableOwnerSources.resolve`: a
  definition cycle through a recursive type extends the selection on every turn.
  `growthCycle` cuts it where it returns (the load is its own origin, as for
  unknown reaching definitions). Found by pop-into-inner, which ran to the MIR work
  limit before.
- `TypeDefinitions.isConcrete` and `isClosedGenericArgument`: they follow only
  application arguments, tuple elements, callable contracts and const/array
  dependencies, never nominal fields, so a recursive declaration adds no path;
  unchanged.
- `BorrowRecovery.stableOwnerPaths`: enumerates simple paths to OwnedArray owners,
  bounded by the MIR work limit. The AST-scale F# test pins whether a dense
  component reaches that limit (todo).

## K42 (third RS2 template position)

Implemented: owned bindings available at an `await` or an `await for` step, the
awaited call's arguments and an `await for` step's iterator, in a function or
conformance template with a MustDrop-permitted parameter. One SEM150 per
suspension names every held value. Operands evaluated before an await in an
enclosing call or construction are already SEM173 or SEM166. Generator `yield`
does not exist yet (CORE-GENERATOR-001 is design only). Panic edges need no
position: MP1 forbids an unregistered MustDrop owner across a Panic edge, and
`use` needs an exact `@cleanup`, which a storage-recursive application over `T`
never has. Spec §2 and decision-log amendments are todo (Step 10).

## Evidence-plan items

Not started:
- F# oracles: RuntimeCancellationTests exactly-once and the deep counting oracle.
- ComparisonTests source-free.
- CapsuleDispatchTests GR1 guard. Probes gwt, gwi, gpi and gpinline (a consumer
  template growing through templates imported from another package) report SEM080
  through the consumer's ledger. A producer with a growing template is itself SEM080,
  so the source-free variant uses a consumer that grows through imported templates.
- BackendTests routine count, forced inline cycle, forced blocked cut, depth weight.
- SemanticFoundationTests fixed points and message texts.
- ThreadCrossingTests.
- AST scale.
- Ledgers and documents.

The closure-environment cut-caller row may depend on K39, which is
dependency(CALLABLE-ENV-DROP-001), as briefed.

## Rulings

- **K42 (coordinator, 8 October 2026).** Option A is approved; implemented as
  above.
- **A21.** The moving spelling is coordinator-approved. Spec appendix R5 still needs
  that correction (Step 10).

## Early review batch 1 (impl-early-s3.md) at rotation

- F1 migrated, unbuilt: SemanticFoundationTests value-cycle test renamed "value cycle
  classification reports mutual cycles at their members only" (SEM044 at A and B only);
  ThreadCrossingTests "uninhabited recursive Box node is rejected before Thread crossing
  classification" (SEM417, no SEM150) and new "inhabited recursive Box node crosses into
  Spawn and runs".
- F2 done: deep-chain-empty-kids declares `Kids` after `Next` (not rerun).
- F3 pending: pre-fix evidence for smalllist-iterator-discharge-remaining (observed 103 on
  the b5171950 build, not recorded in a file).
- F4: 4.1 package case written; 4.2 disposition: a pattern binding never first requests an
  application (probe pat1: reports land on the calls); 4.3 cell written; 4.4 disposition: a
  Branch cannot be built at a Handle instance (Box.Create in the template is SEM150, a
  concrete Tree[Handle] is SEM150).
- F5 pending (Step 10 text). F6 done (comments cite RS1/Step 5, unbuilt). F7 cells written
  (see Rejections).

## Flagship (P3)

Not checked yet.
