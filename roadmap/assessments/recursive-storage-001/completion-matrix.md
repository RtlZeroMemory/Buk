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
- **At e4458013 (merged integration c0104ffa, the final evidence before READY)**, one selection of the
  slice's corpus directories and F# tests (`.buk/impl-probes/focused-filter.txt`: the corpus filter below
  plus RuntimeCancellationTests, ComparisonTests, CapsuleDispatchTests, BackendTests,
  SemanticFoundationTests and ThreadCrossingTests on their recursive-storage names, and
  SummaryProductionTests): 1,234 of 1,283 passed (TRX `5ed833f2…/…19_32_18`). Of the 49 failures, 47
  involve the integration-only SEM416; CapsuleDispatchTests "growing instantiation through a library
  generic is a located diagnostic on both paths" is the known integration-side failure; and
  `derive-option-list` failed on its header (a wrapped comment line read as the directive
  `structurally:`), fixed at 552b562b and rerun green (TRX `3e38d9f4…`). `check` then found
  `BorrowRecovery.stableOwnerSources/resolve` over the 60-line ceiling of FactProducerGateTests (the
  Step 5 growth cut had grown it); the load case moved into `resolveLoad`, with no behaviour change. X1 passes with the merged
  compiler: ComparisonTests `two-package-crossing` and the other three source-free cells pass (TRX
  `edeba5e1…`).
- At 7d2b07b9 (merged integration bca74555),
  `test -Filter "Category=Corpus&(DisplayName~recursive-storage|DisplayName~derive|DisplayName~recursion-growing|DisplayName~store-reclaim|DisplayName~borrow|DisplayName~std-kernel)"`:
  1,137 of 1,185 passed. 47 failures involve the integration-only SEM416 (try markers not yet
  migrated in those cells); the other one was `modules-obligation-two-requests` (column 30 to 31, fixed).
- At 313a0391, the new F# evidence (filters on RuntimeCancellationTests, ComparisonTests,
  CapsuleDispatchTests, BackendTests and SemanticFoundationTests): all pass except ComparisonTests
  `two-package-crossing`, which is the integration bug X1 below.
- Integration-only failures seen in focused runs, each reproduced with a compiler built without this
  slice's changes: SEM416 cases; SemanticFoundationTests "non-Copy aggregate retirement" (2 SEM207 cases)
  and "ordinary lookalike support types" (DisplayFormat/TextWriter lack a lookalike entry); four BackendTests
  SEM416 cases and the Linux link order case; CapsuleDispatchTests "growing instantiation through a library
  generic is a located diagnostic on both paths" (constant growth rendering, fails identically at bca74555).

Integration-side findings (reported, not fixed here):
- **X1** (resolved by the integration): a library's derived Eq over a generic derived union (Kernel
  `Option[i32]` or a user `MyOpt[T]`), called from another package, panicked (exit 101) with the bca74555
  base compiler. After merging c0104ffa (which carries A27, EI-PUBLISHED-PANIC) the ComparisonTests
  `two-package-crossing` cell passes (`.buk/impl-probes/pkgs/xpkg*`).
- **F5, A26 family**: p4, p4n and p4nr (`.buk/impl-probes/p4-classification.txt`), forwarded under A26.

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

Step 8:
- `@derive(Eq, Ord)` on `Option` and `Result` in `lib/Std.Kernel/src/kernel.buk`; `locks -Apply` and
  `grants` ran.
- SB15 numeric-policy mirWork (MaxMirWork 10,000,000), measured on this machine: base bca74555
  9,757,663; HEAD before Step 8 9,757,663 (the slice's compiler work adds 0); after Step 8 9,948,205
  (+190,542, all from the Kernel derives); 7d2b07b9 9,948,205. importedBytes 13,500,167 to 13,730,481.
  Reported to the coordinator; no limit raised (`.buk/impl-probes/numeric-policy-*.json`).
- Rebased on the integration at c0104ffa: base 9,441,660, merged e4458013 9,632,202 (+190,542, the same
  Kernel-derive delta); importedBytes 13,500,167 to 13,730,481; strict, 0 violations, compliant.
- R11 (A16): the non-recursive `@derive(Eq, Ord) struct Node { V: i32; Next: Option[Box[Leaf]]; }`
  compared with `==` runs 42 (probe r11).

| Cell | State |
| --- | --- |
| run/std-kernel/option-eq-ord, result-eq-ord, option-result-generic, option-move-only-payload | pass (probe, 7d2b07b9) |
| fail/std-kernel/option-without-eq | pass: SEM105 at the comparison, as `==` on `Box[NoEq]` gives |
| fail/std-kernel/option-hash-unavailable | pass: SEM384 at the derive; the payload is `Tag` (intrinsic Hash), so Option is the only cause |
| run/derive-recursive-box (Appendix B, with Hash) | pass |
| derive-option-list, derive-list-tree, derive-mutual, derive-generic-option, derive-hash-completes | pass |
| derive-depth-800 (list), derive-mutual-depth-800 | pass: RS5's guarantee as amended by K49 |
| derive-depth-1000 (list) | pass: current behaviour above the guarantee, not the guarantee |

Derive overflow thresholds (K49; 1 MiB main thread, exit 0xC0000005 past the guard page; probes
`.buk/impl-probes/thr-*.buk`): Option-list Eq and Compare pass 1,500 and crash at 1,750; the mutual
Forest/Tree pair passes 890 and crashes at 900; Hash over a List-children chain passes 2,000.
RECURSIVE-TRAVERSAL-001 owns non-recursive derived traversal and the deeper cells.

The AST-scale program builds in about 6 s with one routine; its cold check costs 165,465 MIR work
(BackendTests pins at most twice that).

## Rejections (fail)

| Cell | State |
| --- | --- |
| inline-array, inline-smalllist, inline-zero-extent-array, inline-zero-extent-smalllist | pass |
| inline-dependent-extent | pass |
| inline-opaque (SEM044 at both members) | pass |
| inline-mutual-field (A and B; Holder only reaches them) | pass |
| no-finite-value-box, -array, -generic, -wrapper, -mutual | pass |
| obligation-field, -shared-field, -list-of-resource | pass |
| obligation-concrete-application, -inherited-application | pass |
| obligation-inferred-application | pass |
| obligation-two-requests | pass (two syntaxes in one module) |
| modules-obligation-two-requests (package case, review F4.1) | pass: SEM150 at src/alpha.buk:3:31 and src/zeta.buk:3:31, ordered by module path |
| obligation-weak-field (F7) | probe: SEM150 at 7:1; message said "a Shared claim", renamed root `Claim` ("a Shared or Weak claim"), unbuilt |
| obligation-erased-field (F7) | probe: SEM180 at 8:21 alone; source cannot store an erased owner |
| allocator-member (F7) | probe: SEM148 alone (Allocator is not a root) |
| obligation-generic-wrapper-once (F7, A11 property) | probe: SEM150 once at Node (10:1) |
| obligation-template-own-member (F7) | pass: SEM150 once at the declaration (TypeDefinitions judges applications after every declaration, across components) |
| bounded-template-async-let (F4.3) | probe: SEM166 at 17:5 (a `let` of Tree[T] cannot exist in the template) |
| bounded-conformance-async-frame (F7, K42 in a conformance) | pass: a non-generic suspending interface; SEM150 at the await (22:22) |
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
| closure-boundary-node-field, -case-payload, -list-element (K46 claim (ii)) | pass: SEM321 |
| closure-boundary-mustdrop-template, -mustdrop-capture | pass: SEM166 |
| closure-boundary-erased-argument | pass: SEM193 (an erased owner cannot be forwarded as an unbounded argument) |
| dense-scc-stable-owner (s2-F1) | pass: SEM202 for ten mutually recursive types (MIR061 internal error before the memoized walk) |
| deep-stable-source-loan (Step 5) | pass: SEM202 at the holder moves |
| bounded-template-async-let (F4.3) | pass (probe): SEM166 at 17:5 |
| obligation-weak-field, obligation-erased-field, allocator-member, obligation-generic-wrapper-once (F7) | pass (probe): SEM150 at 7:1; SEM180 alone; SEM148 alone; SEM150 once at Node |

Changed and retired:
- K46: `obligation-callable-field` and `obligation-copy-callable-field` are deleted (a callable is no
  RS2 root). Their run successors are `callable-field-node` and `owned-callable-field-node`, with
  `unbounded-template-copy-callable` and `unbounded-template-copy-closure` (probes b1 and b3, LLVM003
  before K46) and `composed-template-policy-discharge` (probe h4, LLVM003 before K46 (B); the Handle is
  closed once).
- `SemanticFoundationTests` "value cycle classification reports mutual cycles at their members only"
  (SEM044 at A and B, none at Outer) and `ThreadCrossingTests` "uninhabited recursive Box node is rejected
  before Thread crossing classification" (SEM417, no SEM150) plus "inhabited recursive Box node crosses
  into Spawn and runs" replace the two pre-RS tests (review s3-F1); all pass.
- `BackendTests` "exponential cleanup emission" expects the error to start with `LLVM003 value cleanup
  emission exceeds` (BackendLimitFailure), not `LLVM002 invariant`.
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
The `await for` iterator hold is implemented (Binding.fs argumentHolds) but has no source trigger yet: a
generic type cannot conform to the Kernel Iterator (probe git1: SEM096, SEM100), so no iterator can own a
Tree[T]. The parameter-held form is `bounded-template-await-for`. The held-value message is pinned by
SemanticFoundationTests "recursive storage diagnostics state their rule".

## Evidence-plan items

| Item | State |
| --- | --- |
| 1 corpus | focused run above; the whole corpus runs in `test -Affected` |
| 2 RuntimeCancellationTests | pass: exactly-once theory (4 shapes x normal, failure, Panic, break, continue); cut callers (Box allocation failure, OwnedArray backing failure, OwnedArray initializer Panic, last Shared release, MutView.Set, MutView.Replace); RS7 rows (partial-list, add-overflow-panic); async frame normal, failure and cancellation; deep counting oracle at 1,000,000 (list, left chain) |
| 2 closure environment row | dependency(CALLABLE-ENV-DROP-001), K39: probe k39 (a closure that takes a Node, dropped uninvoked in a callee) exits 103; k39b (invoked) exits 42. k46a and k46h (a List-capturing closure through an unbounded template, recursive or not) exit 103. Never marked passed |
| 2 OwnedArray initializer failure | an initializer cannot fail (SEM127: no try inside it); the failure row is the backing allocation failure |
| 3 ComparisonTests source-free | pass (e4458013): generic producer, two-package crossing, consumer Tree[Handle] SEM150, Option/Result |
| 4 CapsuleDispatchTests GR1 guard | pass: Box and inline growth, template-only and instantiated, child compiler killed after 60 s; source-free consumer growth |
| 5 BackendTests | pass: one stable routine per component; forged recursive plans fail admission (LLVM001), so the LLVM003 cut is a backstop no admitted plan reaches; AST scale (one routine, under 120 s, MIR work within twice 165,465) |
| 6 SemanticFoundationTests | pass: fixed points (mutual, union escape and its uninhabited twin, List escape, Wrap substitution, Never outside the cycle) and the SEM044, SEM150, K42 and SEM417 texts |
| 7 ThreadCrossingTests | pass (see Changed and retired) |
| 9 evidenceClaims | generated from the e4458013 TRX by `.buk/impl-probes/evidence_claims.py` into `.buk/reviews/recursive-storage-001/evidence-claims.json`; the corpus shard class names must be regenerated from the S3 TRX (the shards follow the ordered case list), which the script does |
| 10 bsum size | `bukc build --locked dogfood/bsum/buk.toml` (default profile) with the integration compiler at c0104ffa (before) and the merged compiler at e4458013 (after): `Buk.Bsum.exe` is 237,568 bytes both times, and the two binaries are byte-identical (bsum has no recursive type and compares no Option or Result) |

Source-free import reconstruction (review s2-F4): no ledger hook is added there. A growing producer
template is SEM080 at the producer, and a consumer that grows through imported templates is judged by its
own binder ledger (probes gwt, gwi, gpi and gpinline; the CapsuleDispatchTests source-free guard). The spec
records the exemption at Step 10.

## Rulings

- **K42 (coordinator, 8 October 2026).** Option A is approved; implemented as
  above.
- **K46 (coordinator, 8 October 2026).** A callable is no RS2 root (repeatable callables are
  obligation-free, an ownership-bearing closure never reaches recursive storage, and no environment is
  reclaimed before CALLABLE-ENV-DROP-001). Route (B): a MustDrop collection element is disposed only
  through its captured policy, and a zero policy word traps.
- **K49 (coordinator, 8 October 2026).** RS5's derive depth guarantee is 800 levels.
- **A21.** The moving spelling is coordinator-approved. Spec appendix R5 still needs
  that correction (Step 10).

## Early reviews (impl-early-s1, s2 and s3)

- s3: F1 migrated and passing; F2 done (`Kids` after `Next`); F3: the cell exits 103 with the b5171950
  compiler (`.buk/impl-probes/smalllist-iterator-before.txt`); F4.1 package case passes; F4.2 and F4.4
  dispositions above (spec text at Step 10); F4.3 cell; F5 spec text at Step 10; F6 done; F7 cells pass.
- s2: F1 memoized acyclic stable owner walk and the dense-SCC cell. RISK: an unresolved argument-window
  source holds every moved stable backing (fail-closed); a loan on a deeper node across a pop loop cannot
  be formed in source (pattern-binding views do not outlive their arm, SEM351 and SEM117;
  RECURSIVE-TRAVERSAL-001). F2: Step 4 owner-membership invariant, Step 6 obligation-free routine
  assertion, LLVM003 through BackendLimitFailure. F3: header corrected and the `visiting` parameter
  removed. F4: exemption above. F5: A26 family.
- s1: F1 and F2 per K46; F3 as s2-F2; F4 package case.

## Ledgers and documents (Step 10)

- `status/language-capabilities.json`: new row `lang.recursive-storage` (implemented, phase 2) with the
  ten planned evidence IDs and two added at implementation (`classification-fixed-points`,
  `reclaim-routines-backend`); `lang.storage-reclaim-system-allocation` gains
  `RECURSIVESTORAGE001.remaining-storage-corpus`. `status/stdlib-capabilities.json` `std.kernel` gains
  `RECURSIVESTORAGE001.option-result-compare-corpus`.
- **`lang.compiler-known-derive` disposition.** The row that DERIVE-001's documents list promises exists
  neither on main nor after the ERA1 integration (c0104ffa), so the recursive derive evidence
  (`RECURSIVESTORAGE001.derive-depth-native`) binds to `lang.recursive-storage` only. For the owner:
  DERIVE-001's promised `lang.compiler-known-derive` ledger row is still missing; this slice does not
  create it (note added to DERIVE-001).
- Language: types (Recursive types), ownership (StorageReclaim of recursive owners and the line-234
  sentence), iteration (line 192), memory-allocation (Recursive storage and the native stack), arrays,
  derivation (Recursive targets, N = 800), generics-interfaces (the SEM150 exception, the template
  positions including K42, GR1 over type applications). Constitution unchanged (spec section 4).
- Std: package-architecture (Kernel tier), foundation-api (`@derive(Eq, Ord)` on Option and Result),
  memory-storage (nested and recursive reclaim, RS7). Compiler: abi-layout (recursive unsized shapes, the
  cleanup plan's components), mir (StorageReclaim), llvm-backend (Storage reclaim emission), diagnostics
  (Recursive types table).
- Decision log: RS1–RS9 statuses (implemented), RS-A21, BP-NESTED-STORAGE and BF-G10R2 supersession
  notes. Spec: status landed, Implementation amendments (K42, K46, K49 and the rest), appendix R5.
  RECURSIVE-TRAVERSAL-001: the K49 acceptance additions and the frame-size note. DERIVE-001: delivery
  note. Roadmap and slices README lane C rows, CONTEXT.md lane C row.

## Flagship (P3)

Waiver: no natural use in flagship or dogfood. Checked at e4458013:
- **bsum** (`dogfood/bsum`, five modules): `Summary`, `Scanner`, `FileRow`, `Widths` and the CLI unions
  (`Command`, `UsageProblem`, `Flag`, `RowName`) are flat; rows are a flat `List[FileRow]`. The candidates
  considered were a tree of sections (bsum summarizes flat line/field statistics and has no nesting) and a
  recursive command model (the CLI has one level of options). Neither is natural.
- **Rift** (`dogfood/Rift`): directory comparison already recurses through the file system
  (`CompareDirectories` over `Directory.Open` entries) and streams; the candidate was an in-memory directory
  tree compared with a derived `Eq`. It would materialize both trees, need sorted children to compare
  structurally, and replace a streaming comparison that needs neither, so it is not natural.
- **Weave** (`dogfood/Weave`): a fixed graph of eight nodes with edges in fixed arrays and a generic
  `Frontier` over policies. The graph is cyclic, so it is indexed, not owned; the candidate was an owned
  spanning tree of the traversal, which the program does not need.
