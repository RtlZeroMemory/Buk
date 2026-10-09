# RECURSIVE-STORAGE-001 completion matrix

Working record of the implementation writer. Each cell of the
[acceptance matrix](../../slices/RECURSIVE-STORAGE-001.md#acceptance-matrix) gets
a state that is backed by a run. A run cell expects exit 42. A leak exits 103.

State legend:
- **pass**: the cell or test passed in the final focused harness run below, unless
  another run is named.
- **blocked(X)**: the cell is written but cannot pass until X lands.
- **dependency(X)**: the behaviour belongs to slice X and is never claimed here.

## Final evidence

**Final focused run** at 9be7b44a (ruling K54; merged integration c0104ffa; the commit after it
changes this matrix only), TRX `.buk/test-results/88bb425560564849bd352f653122c451/…20_55_11`:
1,424 of 1,475 passed, the two new K54 cells included. The 51 failures are exactly those of the
run at 91889393 (TRX `4b3fdbd9…`, 1,422 of 1,473). The selection
(`.buk/impl-probes/focused-filter4.txt`) is every corpus case whose path contains
`recursive-storage`, `derive`, `recursion-growing`, `store-reclaim`, `borrow` or
`std-kernel`, `generics` or `modules`, plus the slice's F# tests: RuntimeCancellationTests, ComparisonTests,
CapsuleDispatchTests, BackendTests, SemanticFoundationTests, ThreadCrossingTests and
ModulePackageTests on their recursive-storage names, SummaryProductionTests and
FactProducerGateTests. Every test of the slice passes. The failures are all integration-side
and each also fails without this slice:
- 50 corpus cases whose try markers are not migrated yet (SEM416; the 47 of the earlier runs plus
  three `run/generics` cases the widened selection adds; the coordinator enforces them on the
  combined tree, review s3-N7; none reports SEM150);
- CapsuleDispatchTests "growing instantiation through a library generic is a located
  diagnostic on both paths" (integration A28, the constant-growth SEM325 rendering).

Integration-side failures outside this selection, from earlier runs: SemanticFoundationTests
"non-Copy aggregate retirement" (2 SEM207 cases) and "ordinary lookalike support types", and the
BackendTests Linux link order case.

`evidenceClaims` are generated from the final TRX by `.buk/impl-probes/evidence_claims.py` into
`.buk/reviews/recursive-storage-001/evidence-claims.json`. The corpus shard classes follow the
ordered case list, so the claims must be regenerated from the S3 TRX; the script exits 1 when a
named test is missing or did not pass.

Earlier runs, for the record: at 91889393 (TRX `4b3fdbd9…`) 1,422 of 1,473; at 883d634a (TRX `50376167…`) 1,263 of 1,311; at e4458013 (TRX
`5ed833f2…`) 1,234 of 1,283, where `derive-option-list` failed on its header (a wrapped comment
line read as the directive `structurally:`, fixed at 552b562b); X1 confirmed fixed at e4458013
(TRX `edeba5e1…`).

Integration-side findings (reported, not fixed here):
- **X1** (resolved by the integration): a library's derived Eq over a generic derived union,
  called from another package, panicked (exit 101) with the bca74555 base compiler. With c0104ffa
  (A27, EI-PUBLISHED-PANIC) the `two-package-crossing` cell passes.
- **F5, A26 family**: p4, p4n and p4nr (`.buk/impl-probes/p4-classification.txt`), forwarded
  under A26; no cell of this slice needs it.

## Prerequisites (Step 0)

On the merged integration head 24ca951d: R1, R2, R3 and R4 run 42; R5 (A21) is resolved by the
moving spelling `if node.Next is .Some(take b)` (decision RS-A21); R10 (A20) landed as SEM321; R11
runs 42 after Step 8. A25 landed at bca74555 (merged at b5171950). A26 stays open; building nodes
in place (`head = .Some(take node)` after `Box[Node].Create(...)`) avoids it, so no cell depends on
it.

## Admitted shapes and boundary twins (run)

All pass: linked-option-box, cons-union-box, tree-list-children, tree-ownedarray-children,
array-of-option-box, smalllist-of-box, opaque-wrapper, mutual-forest, generic-tree,
nested-generic, nested-nonrecursive-storage, view-carrier-node, pop-into-inner, replace-subtree,
scratch-list, mixed-scratch-system, generic-wrapper-cycle and recursive-template-applications;
the boundary twins reaches-tree, obligation-outside-cycle (cleanup counted once through a
Shared[Flag] counter), list-of-holders-policy, storage-mustdrop-policy, unbounded-template,
bounded-template-explicit-disposal, bounded-template-async-consumed (K42 twin),
derive-bounded-head, zero-extent-box-array, escape-union and uninhabited-generic-argument; and
the K46 run successors callable-field-node, owned-callable-field-node,
unbounded-template-copy-callable, unbounded-template-copy-closure and
composed-template-policy-discharge.

Notes:
- pop-into-inner did not finish its check in 120 s before the borrow-recovery growth cut
  (`.buk/impl-probes/growth-cut-before.txt`); replace-subtree was HIR004 before the Step 5 retire
  walk.
- generic-wrapper-cycle and recursive-template-applications replace PR69 A11's
  `fail/borrow-precision/a11-*` cells (merge b5171950).
- bounded-template-explicit-disposal builds no `Branch` (review F4.4). A `Branch` needs
  `Box[Tree[T]].Create` in the bounded template (SEM150, obligation-template-box-create), a
  concrete `Tree[Handle]` outside it (SEM150), or an unbounded template applied to a Handle
  (SEM095), so no admitted program builds one; that is the fail-closed argument the cell pins.
  `Consume`'s Branch arm is checked and instantiated. Recorded in the spec amendments.

## Stack model (run)

All nine pass in the harness: deep-linked-list-drop, deep-cons-list-drop,
deep-left-chain-drop, deep-right-chain-drop, deep-chain-empty-kids (1,000,000 levels each;
`Kids` follows `Next`, so the cell would overflow under the defect it targets),
deep-inactive-case (1,000,000 `Step` levels), deep-last-child-drop (100,000 levels),
bounded-non-tail-drop (1,000 levels) and deep-list-in-loop (10,000-node lists with `continue`
and `break` exits). Each builds its structure in place in a loop.

## Remaining-element storage (run, Step 7)

All pass. Every cell exited 103 (leak) on the build before RS7 (`.buk/impl-probes/rs7-before.txt`)
except the boundary twin smalllist-of-list-discharge-remaining:
list-of-list-discharge-remaining, ownedarray-of-list-discharge-remaining,
smalllist-iterator-discharge-remaining (exit 103 with the b5171950 compiler,
`.buk/impl-probes/smalllist-iterator-before.txt`; fixed by the SmallList iterator storage edge),
smalllist-clear, partial-list-discharge-remaining and add-overflow-panic (leak-only twins of the
oracle rows; add-overflow-panic exits 101 with a balanced teardown) and
list-tree-discharge-remaining.

SmallList has a source `DischargeRemaining` only for MustDrop payloads
(`DeclarationCompletion.completeCollectionCleanup`), whose policy is never the no-op, so the
SmallList cells use the implicit discharge at scope end (spec amendment).

K46 (B) element disposal: a MustDrop payload is disposed only through its captured policy, and a
zero policy word traps (`LlvmCleanup.requirePolicyWord`), at all four element disposal sites: the
implicit element drop, the remaining-element operations, the AddReserved overflow edge (now
through the shared `requirePolicyWord`, review s2-N3) and the panicking OwnedArray initializer's
prefix (review s2-N2). The binder's SEM227 makes the trap unreachable from admitted source.
Review s3-M2 (optional): no native or forged-unit test pins the trap at site 4. It is unreachable
from source (SEM227), and a forged unit cannot reach emission either: `Abi.admit` replans the unit
from its MIR and compares, the check that refuses the forged cleanup plans with LLVM001, and a
forged CodegenReady body is MIR064 (`tryAdmitCodegenReadyUnchecked` checks the authenticated
fingerprint). Pinning it would need a test-only route past admission, which the greenfield rules
forbid. The site shares `requirePolicyWord` with sites 1–3.

## Derives (run, Step 9) and Option/Result (Step 8)

Step 8: `@derive(Eq, Ord)` on `Option` and `Result` in `lib/Std.Kernel/src/kernel.buk`;
`locks -Apply` and `grants` ran. SB15 numeric-policy mirWork (MaxMirWork 10,000,000): base
bca74555 9,757,663, after Step 8 9,948,205 (+190,542, all from the Kernel derives); on the
integration at c0104ffa, base 9,441,660 and merged e4458013 9,632,202 (the same +190,542);
importedBytes 13,500,167 to 13,730,481; strict, 0 violations; no limit raised
(`.buk/impl-probes/numeric-policy-*.json`). R11 runs 42.

| Cell | State |
| --- | --- |
| run/std-kernel/option-eq-ord, result-eq-ord, option-result-generic, option-move-only-payload | pass |
| fail/std-kernel/option-without-eq | pass: SEM105 at the comparison, as `==` on `Box[NoEq]` gives |
| fail/std-kernel/option-hash-unavailable | pass: SEM384 at the derive; the payload is `Tag` (intrinsic Hash), so Option is the only cause |
| run/derive-recursive-box (Appendix B, with Hash) | pass |
| derive-option-list, derive-list-tree, derive-mutual, derive-generic-option, derive-hash-completes | pass |
| derive-depth-150-padded, derive-mutual-depth-150-padded | pass: RS5's normative guarantee under K49b (128-byte nodes; the mutual cell also hashes a 128-byte `HTree` chain) |
| derive-depth-800, derive-mutual-depth-800, derive-depth-1000 | pass: small-node current behaviour, not normative |

Derive overflow thresholds (1 MiB main thread, default profile; exit 0xC0000005 or
STATUS_STACK_OVERFLOW past the guard page):

| Shape | Node sizes | Passes | Overflows | Probes |
| --- | --- | --- | --- | --- |
| `Option[Box[Node]]` list, Eq and Compare | Node 40 bytes | 1,500 | 1,750 | `.buk/impl-probes/thr-*.buk` (K49) |
| mutual Forest/Tree pair | small | 890 | 900 | same (K49) |
| Hash over a List-children chain | small | 2,000 | not reached | same (K49) |
| list, flat padding (11 `i64` fields) | Node 128 bytes | 500 | 800 | review s1 `pl*` (rs-impl-s1 scratchpad) |
| mutual pair, flat padding | Tree 128, Forest 120 bytes | 350 | 400 | review s1 `pm*` |
| list, nested padding struct (`Pad88`) | Node 128 bytes | 750 | 800 | `.buk/impl-probes/thr-pl-*.buk` |
| mutual pair and HTree chain, nested padding | Tree 128, Forest 120, HTree 128 bytes | 400 | 450 | `.buk/impl-probes/thr-pm-*.buk` |

Ruling K49b sets the normative N to 150 levels for nodes of up to 128 bytes, mutual pairs
included, at least 2.5x below the lowest overflow (400). Frames copy both operands (appendix
P12), so stack per level grows with node size. RECURSIVE-TRAVERSAL-001 owns non-recursive
derived traversal, the deeper cells and the by-reference measurement.

The AST-scale program builds in about 6 s with one routine; its cold check costs 165,465 MIR work
(BackendTests pins at most twice that).

## Rejections (fail)

All pass, each with the codes and positions in its header:
- SEM044: inline-array, inline-smalllist, inline-zero-extent-array, inline-zero-extent-smalllist,
  inline-dependent-extent, inline-opaque (at both members), inline-mutual-field (A and B; Holder
  only reaches them), precedence-inline-obligation.
- SEM417: no-finite-value-box, -array, -generic, -wrapper, -mutual; precedence-obligation-uninhabited
  (SEM150 and SEM417).
- SEM150 at declarations: obligation-field, obligation-shared-field, obligation-weak-field (root
  `Claim`, "a Shared or Weak claim"), obligation-list-of-resource,
  obligation-generic-wrapper-once (SEM150 once at Node, the A11 property),
  obligation-template-own-member (once at the declaration).
- SEM150 at requests: obligation-concrete-application, obligation-inherited-application,
  obligation-inferred-application, obligation-inferred-pattern-application (new, review F4.2; see
  below), obligation-two-requests, modules-obligation-two-requests (a package case: src/alpha.buk
  3:31 and src/zeta.buk 3:31), obligation-written-nested-application and
  obligation-written-nested-wrapper (ruling K54: exactly one SEM150, at the `Tree` head of a
  written `Option[Box[Tree[Handle]]]` and `Wrap[Wrap[Tree[Handle]]]`; three each at b415dbe4).
- SEM150 in bounded templates: obligation-template-container (five positions),
  obligation-template-box-create, and the K42 suspension cells bounded-template-async-frame (at the
  await; admitted before K42), -async-frame-instantiated (LLVM003 before K42), -async-local,
  -async-argument, bounded-template-await-for and bounded-conformance-async-frame (22:22).
- Existing rules: bounded-template-capture (SEM321), bounded-template-async-operand (SEM173),
  bounded-template-async-let (SEM166: a `let` of `Tree[T]` cannot exist in the template).
- Boundaries that are not RS2: obligation-erased-field (SEM180 alone: source cannot store an
  erased owner), allocator-member (SEM148 alone: Allocator is no root).
- K46 closure boundary: closure-boundary-node-field, -case-payload, -list-element (SEM321; run
  cells since the ERA1 merge of CALLABLE-ENV-DROP-001, which retired SEM321 and reclaims the
  environment), -mustdrop-template, -mustdrop-capture (SEM166), -erased-argument (SEM193).
- Growth: growing-through-box (SEM080), growing-mutual, -template-only, -inline (SEM080 alone, no
  hang), derive-growing-recipe (SEM080 alone).
- Borrowing: dense-scc-stable-owner (SEM202 for ten mutually recursive types; MIR061 internal
  error before the memoized walk), deep-stable-source-loan (SEM202 at the holder moves).

Review F4.2 disposition: a pattern binding takes its type from its scrutinee, whose expression is
the request, so it is never a request of its own. The new cell found that an application
contained in an inferred tuple (the result `(Tree[Handle], i32)` of a generic call) was not
reported at all. An inferred type now requests every application it contains, and the cell
reports SEM150 at the scrutinee call and at the `Consume` call (nothing before the fix, probes
`patbind*`).

Ruling K54 (reviews s1-M1 and s2-W1): the first form of that fix walked written types too, so one
written nested type reported SEM150 at every enclosing head. Each normalization site now records
whether its type is written or inferred (`DeclarationCompletion.NormalizationSite`). A written site
requests only the application it names, and an inferred site (a call, an instantiated arm or
body) requests every application its type contains (`recordTypeRequests`). The two
`obligation-written-nested-*` cells failed first (3 reports each) and pass with one; the F4.2 cell
keeps 18:24 and 18:68, and every other request cell keeps its count and position.

Report order: SEM150 and SEM417 follow the binder's package source path order, not the declared
module name. ModulePackageTests "recursive storage reports follow the package source path order"
pins it with module names and offsets that sort the other way (review s3-N6; spec amendment).

Changed and retired:
- K46: `obligation-callable-field` and `obligation-copy-callable-field` are deleted (a callable is
  no RS2 root); their successors are listed under admitted shapes.
- SemanticFoundationTests "value cycle classification reports mutual cycles at their members only"
  and ThreadCrossingTests "uninhabited recursive Box node is rejected before Thread crossing
  classification" plus "inhabited recursive Box node crosses into Spawn and runs" replace the two
  pre-RS tests (review s3-F1).
- BackendTests "diamond cleanup emission is globally bounded" expects the error to start with
  `LLVM003 value cleanup emission exceeds` (BackendLimitFailure), not `LLVM002 invariant`.
- `fail/generics/recursion-growing-type-field` expects SEM080 alone.
- The three `fail/borrow-precision/recursive-*-storage` cases are deleted, replaced by
  `no-finite-value-box`, `no-finite-value-array` and `tree-list-children`.

## Step 5: walker audit

- Binder `canImplicitlyRetire`, `HirTypes.canImplicitlyRetireWithFacts`, MIR `retirable` and
  `dischargeLosesObligation`: one shared-visited walk (`GraphComponents.allReachable`); a back
  edge adds nothing.
- `BorrowRecovery.recoverLoadedLocal` and `stableOwnerSources`: a definition cycle through a
  recursive type extends the selection on every turn; `growthCycle` cuts it where it returns (the
  load is its own origin). Found by pop-into-inner. The load case lives in `resolveLoad`, which
  keeps `resolve` within the FactProducerGateTests size ceiling.
- `BorrowRecovery.stableOwnerPaths`: memoized per body and acyclic through
  `BorrowModel.StableOwnerGraph` (review s2-F1); dense-scc-stable-owner pins it, and the AST-scale
  BackendTests test (one routine, MIR work within twice 165,465) passes.
- `TypeDefinitions.isConcrete` and `isClosedGenericArgument` follow only application arguments,
  tuple elements, callable contracts and const/array dependencies, never nominal fields;
  unchanged.

## K42 (third RS2 template position)

Implemented, and recorded in spec section 2 and decision RS2: owned bindings available at an
`await` or an `await for` step, the awaited call's arguments and an `await for` step's iterator,
in a function or conformance template with a MustDrop-permitted parameter; one SEM150 per
suspension names every held value. Operands evaluated before an await are SEM173 or SEM166.
Panic edges need no position (MP1, and `use` needs an exact `@cleanup`). Generators do not exist
yet. The `await for` iterator hold has no source trigger: a generic type cannot conform to the
Kernel Iterator (probe git1: SEM096, SEM100); the parameter-held form is
`bounded-template-await-for`. SemanticFoundationTests "recursive storage diagnostics state their
rule" pins the held-value message.

## Evidence-plan items

| Item | State |
| --- | --- |
| 1 corpus | pass (final run) |
| 2 RuntimeCancellationTests | pass: exactly-once theory (4 shapes x normal, failure, Panic, break, continue); cut callers (Box allocation failure, OwnedArray backing failure, OwnedArray initializer Panic, last Shared release, MutView.Set, MutView.Replace); RS7 rows (partial-list, add-overflow-panic); async frame normal, failure and cancellation; deep counting oracle at 1,000,000 (list, left chain) |
| 2 closure environment row | done by CALLABLE-ENV-DROP-001 in the ERA1 integration (CE1; K39 and K46 fixed, FR1 E2): `run/recursive-storage/storage-callable-field-node` (I2) passed in the final full runs. Before CE: probe k39 (a closure that takes a Node, dropped uninvoked in a callee) exited 103; k39b (invoked) 42; k46a and k46h (a List-capturing closure through an unbounded template) 103 |
| 2 OwnedArray initializer failure | an initializer cannot fail (SEM127: no try inside it); the failure row is the backing allocation failure (spec amendment) |
| 3 ComparisonTests source-free | pass: generic-producer (derived Eq, Hash and Ord `Chain[Tag]` union: compare, hash to completion, drop; hash values wait for HASH-001), two-package-crossing (both directions: the consumer drops producer-built Nodes and the producer consumes a consumer-built Node), consumer-obligation (exactly one SEM150, at the consumer's `Tree[Handle]`), option-result (`Option[i32]`, `Option[Key]` with Key's producer deleted, `Result[i32, bool]`). The balanced deep oracle stays in RuntimeCancellationTests, in source (spec amendment) |
| 4 CapsuleDispatchTests GR1 guard | pass: the P10 mutual pair through Box and inline, template-only and instantiated, each in a child `bukc` killed after 60 s; the source-free form runs `bukc build` in a child process, the consumer compiled only against the library's published interface (spec amendment) |
| 5 BackendTests | pass: (a) one stable routine per component; (b) an inline-only cycle forced into `cleanupPlan` over forged MIR is "LLVM003 inline recursive cleanup graph", and the same cycle through a Box is one component cut at the Box; (c) replaced by "forged recursive cleanup plans fail admission before emission" (LLVM001; the cut is unreachable after admission, spec amendment); (d) depth admission weighs a component by its longest inline path (12 of 18 members: 500 wrappers admitted, 501 refused); AST scale |
| 6 SemanticFoundationTests | pass: fixed points (mutual, union escape and its uninhabited twin, List escape, Wrap substitution, Never outside the cycle) and the SEM044, SEM150, K42 and SEM417 texts |
| 7 ThreadCrossingTests | pass |
| 9 evidenceClaims | generated from the final TRX (see Final evidence) |
| 10 bsum size | `bukc build --locked dogfood/bsum/buk.toml` (default profile) with the integration compiler at c0104ffa (before) and the merged compiler at e4458013 (after): `Buk.Bsum.exe` is 237,568 bytes both times, and the two binaries are byte-identical (bsum has no recursive type and compares no Option or Result) |

Source-free import reconstruction (review s2-F4): no ledger hook is added there. A growing
producer template is SEM080 at the producer, and a consumer that grows through imported templates
is judged by its own binder ledger (probes gwt, gwi, gpi and gpinline; the CapsuleDispatchTests
source-free guard). The spec records the exemption.

## Rulings

- **K42 (coordinator, 8 October 2026).** Option A: the third template position.
- **K46 (coordinator, 8 October 2026).** A callable is no RS2 root. Route (B): a MustDrop
  collection element is disposed only through its captured policy, and a zero policy word traps.
- **K49 (coordinator, 8 October 2026).** RS5's derive depth guarantee is 800 levels (small nodes).
- **K49b (coordinator, 8 October 2026, replacing K49's figure).** N = 150 levels for nodes of up
  to 128 bytes, mutual pairs included; the 800 and 1,000 cells stay as non-normative small-node
  cells.
- **K54 (coordinator, 8 October 2026).** The contained-request walk applies only to inferred
  types; a written type gives one report per written syntax of the application, at the syntax
  that names it (above).
- **A21.** The moving spelling is coordinator-approved (decision RS-A21, spec appendix R5).

## Reviews

- Early reviews (impl-early-s1, s2, s3): all findings resolved; the READY rechecks confirm F1–F7
  of s3, F1–F5 and the RISK of s2, and F1–F4 of s1.
- READY rechecks (impl-ready-s1, s2, s3): s2 clear. Round 2 addresses s1-N1 (K49b and the 128-byte
  cells), s1-N2 (the `types.md` callable sentence), s2-N1 and s3-N2 (backend items (b), (c) and
  (d)), s2-N2 and s2-N3 (the fourth K46 site and the shared policy-word trap), s3-N1 (the P10
  mutual guard and the child-process source-free guard), s3-N3 (the source-free cells), s3-N4
  (K49b's margin), s3-N5 (this matrix), s3-N6 (the report-order test) and F4.2 and F4.4 (above).
  s3-N7 is the coordinator's, on the combined tree.
- Round-2 rechecks (impl-ready2-s1, s2, s3) at b415dbe4: all three clear. The final fix addresses
  s1-M1 and s2-W1 (ruling K54), the s1 nit (the implementation-status phrase in `types.md`'s
  normative text; the ledger blocker keeps that fact) and records s3-M2 (above). s3-M3 is the
  recorded source-free amendment.

## Ledgers and documents (Step 10)

- `status/language-capabilities.json`: new row `lang.recursive-storage` (implemented, phase 2) with
  the ten planned evidence IDs and two added at implementation (`classification-fixed-points`,
  `reclaim-routines-backend`); `lang.storage-reclaim-system-allocation` gains
  `RECURSIVESTORAGE001.remaining-storage-corpus`. `status/stdlib-capabilities.json` `std.kernel`
  gains `RECURSIVESTORAGE001.option-result-compare-corpus`.
- **`lang.compiler-known-derive` disposition.** The row that DERIVE-001's documents list promises
  exists neither on main nor after the ERA1 integration (c0104ffa), so the recursive derive
  evidence (`RECURSIVESTORAGE001.derive-depth-native`) binds to `lang.recursive-storage` only. For
  the owner: DERIVE-001's promised `lang.compiler-known-derive` ledger row is still missing; this
  slice does not create it (note added to DERIVE-001).
- Language: types (Recursive types), ownership (StorageReclaim of recursive owners and the
  line-234 sentence), iteration (line 192), memory-allocation (Recursive storage and the native
  stack), arrays, derivation (Recursive targets, N = 150 under K49b), generics-interfaces (the
  SEM150 exception, the template positions including K42, GR1 over type applications).
  Constitution unchanged (spec section 4).
- Std: package-architecture (Kernel tier), foundation-api (`@derive(Eq, Ord)` on Option and
  Result), memory-storage (nested and recursive reclaim, RS7). Compiler: abi-layout (recursive
  unsized shapes, the cleanup plan's components), mir (StorageReclaim), llvm-backend (Storage
  reclaim emission), diagnostics (Recursive types table).
- Decision log: RS1–RS9 statuses (implemented), RS-A21, BP-NESTED-STORAGE and BF-G10R2
  supersession notes, K49b in RS5, the report order in RS2 and RS3. Spec: status landed,
  Implementation amendments, appendix R5. RECURSIVE-TRAVERSAL-001: the K49 and K49b acceptance
  additions and the frame-size note. DERIVE-001: delivery note. Roadmap and slices README lane C
  rows, CONTEXT.md lane C row.

## Flagship (P3)

Waiver: no natural use in flagship or dogfood. Checked at e4458013:
- **bsum** (`dogfood/bsum`, five modules): `Summary`, `Scanner`, `FileRow`, `Widths` and the CLI
  unions (`Command`, `UsageProblem`, `Flag`, `RowName`) are flat; rows are a flat
  `List[FileRow]`. The candidates considered were a tree of sections (bsum summarizes flat
  line/field statistics and has no nesting) and a recursive command model (the CLI has one level
  of options). Neither is natural.
- **Rift** (`dogfood/Rift`): directory comparison already recurses through the file system
  (`CompareDirectories` over `Directory.Open` entries) and streams; the candidate was an
  in-memory directory tree compared with a derived `Eq`. It would materialize both trees, need
  sorted children to compare structurally, and replace a streaming comparison that needs
  neither, so it is not natural.
- **Weave** (`dogfood/Weave`): a fixed graph of eight nodes with edges in fixed arrays and a
  generic `Frontier` over policies. The graph is cyclic, so it is indexed, not owned; the
  candidate was an owned spanning tree of the traversal, which the program does not need.
