# RECURSIVE-STORAGE-001: recursive types through separately allocated storage

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (language semantics, ownership and StorageReclaim, LLVM cleanup emission, derived conformances) |
| Depends on | Nested storage reclaim from [EDGE-RECLAIM-001](EDGE-RECLAIM-001.md) (decision BP-NESTED-STORAGE; ERA1 integration, landing with PR69). [DERIVE-001](DERIVE-001.md) (ERA1 integration, landing with PR70). The Std.Kernel `Eq`, `Hash` and `Ord` conformances of `Box` and `List` (decision D17; ERA1 integration, landing with PR70). The ERA1 integration must-fixes A16, A17, A20 and A21; see [Prerequisites](#prerequisites). |
| Unblocks | Owned trees, linked lists, syntax trees and document values in user code, Std and the flagship; the recursive acceptance of [DERIVE-001](DERIVE-001.md); `Eq` and `Ord` for Std.Kernel's `Option` and `Result`; [RECURSIVE-TRAVERSAL-001](RECURSIVE-TRAVERSAL-001.md); [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md) |
| Decisions | RS1–RS9 (accepted by the coordinator under owner delegation, 8 October 2026). Supersedes in part BF-G10R2 and the clause "recursive storage stays SEM150" of BP-NESTED-STORAGE. Builds on BF-G3, BA12, GR1, D17 (ERA1 integration, landing with PR70) and OD2. |
| Profile | stdlib-core |
| Status | landed (implemented 8 October 2026 under the coordinator-approved amendments K42, K46, K49 and K49b, see [Implementation amendments](#implementation-amendments); integrated with the ERA1 wave). Designed 8 October 2026; design review rounds 1 and 2 applied, zero extents ruled an edge. |

## Goal

A type can own values of its own type through separately allocated storage:

```buk
struct Node { Value: i32; Next: Option[Box[Node]]; }
struct Tree { Label: i32; Children: List[Tree]; }
union Expr { Literal(i64), Add(Box[Expr], Box[Expr]), Call(List[Expr]) }
union Json { Null, Number(i64), Array(List[Json]), Object(List[Member]) }
struct Member { Key: List[u8]; Value: Json; }
@derive(Eq, Ord) union Chain[T] { Nil, Cons(T, Box[Chain[T]]) }
```

These types become legal. Their storage is reclaimed by a finite, compiler-owned
plan. The plan frees every allocation exactly once on every exit path, and it
never overflows the native stack on list-shaped data. Derived `Eq`, `Hash` and
`Ord` work for recursive and mutually recursive types. Std.Kernel's `Option` and
`Result` gain `Eq` and `Ord`, so the most common recursive shape,
`Option[Box[Self]]`, can derive them. Shapes that cannot be sound today are
rejected with a located diagnostic that says why.

Today every such type is SEM150 in `TypeDefinitions.storageProblems`, because
the backend cleanup plan must be acyclic: `LayoutPlanning.cleanupPlan` raises
LLVM003 "recursive value cleanup graph", and `LlvmCleanup` expands nested
reclaim inline. So Buk cannot express a linked list or an owned tree.

## Implementation amendments

The coordinator approved these amendments during implementation (8 October
2026). The contract sections below are updated in place; the
[decision log](../../development/decision-log.md) RS rows carry the same text,
and the [completion matrix](../assessments/recursive-storage-001/completion-matrix.md)
records the cells and runs.

- **K42: a third template position (RS2, section 2).** Probe
  `bounded-template-async-frame` showed that a bounded async template could hold
  a `Tree[T]` local across an `await`, where cancellation reclaims the frame
  implicitly (and the instantiated form reached LLVM003). In a function or
  conformance template with a MustDrop-permitted parameter, the owned bindings
  available at a suspension point (an `await`, and every `await for` step), the
  awaited call's arguments and an `await for` step's iterator are SEM150 when
  their storage reaches an obligation, one report per suspension naming every
  held value. A value consumed or moved before the suspension stays admitted
  (`bounded-template-async-consumed`). An operand evaluated before an await in
  an enclosing call or construction is already SEM173 or SEM166. A Panic edge
  needs no position: MP1 forbids an unregistered MustDrop owner across a Panic
  edge, and `use` needs an exact `@cleanup`, which a storage-recursive
  application over `T` never has. Generator `yield` does not exist yet. The
  `await for` iterator hold is implemented but has no source trigger: a generic
  type cannot conform to the Kernel `Iterator` (SEM096, SEM100), so no iterator
  can own a `Tree[T]`; the parameter-held form is `bounded-template-await-for`.
- **K46: callables are no root; MustDrop element disposal is policy-only (RS2,
  section 2).** A callable member is not an RS2 root. A repeatable callable is
  obligation-free (SEM227). A `func take` value that can reach a recursive node
  is either an admitted unbounded type argument (BF-G3's value proof) or rejected
  where it is stored in a field, case payload or element (SEM321), so it is
  obligation-free too. Before CALLABLE-ENV-DROP-001
  no callable environment is reclaimed, so the reclaim routine treats a callable
  member as a no-op (the K39 environment leak, which that slice fixes); the
  closure-environment row of the evidence plan is recorded as
  dependency(CALLABLE-ENV-DROP-001), never as passed. Boundary note: when
  CALLABLE-ENV-DROP-001 lands, its `must_drop` callables become MustDrop roots,
  which BF-G3 already bars from unbounded parameters (SEM095), and unmarked
  callable members get environment reclaim through the callable descriptor.
  Erased interface owners stay roots. Route (B): the element storage of a
  MustDrop payload is never reclaimed implicitly; the collection's captured
  Discharge policy consumes each element (`CleanupDependencyPlan.MustDropTypes`),
  so composed MustDrop templates no longer reach the cut, and a zero policy word
  traps (fail closed). The two callable-field fail cells were deleted; their run
  successors are `callable-field-node`, `owned-callable-field-node`,
  `unbounded-template-copy-callable`, `unbounded-template-copy-closure` and
  `composed-template-policy-discharge`, and the `closure-boundary-*` fail cells
  pin the rejections. At the ERA1 integration with CALLABLE-ENV-DROP-001 (which
  retired SEM321), `closure-boundary-node-field`, `-case-payload` and
  `-list-element` became run cells (the storage-class environment is reclaimed
  through the descriptor), with `storage-callable-field-node`; a `must_drop`
  callable member is a MustDrop root (`obligation-must-drop-callable`, SEM150).
- **K49 and K49b: the derive depth guarantee is N = 150 for nodes of up to 128
  bytes (RS5, section 7).** K49 first lowered N from 1,000 to 800, from
  measurements with small nodes: an `Option[Box[Node]]` list compares to 1,500
  levels and overflows at 1,750; the mutual Forest/Tree pair compares to 890 and
  overflows at 900; Hash over a List-children chain completes at 2,000. Review s1
  then measured 128-byte nodes, the size bound the guarantee names: the list
  passes 500 and overflows at 800, the mutual pair passes 350 and overflows at
  400 (flat `i64` padding; probes `pl*` and `pm*` of review s1). With nested
  padding structs (`.buk/impl-probes/thr-pl-*` and `thr-pm-*`) the list passes
  750 and overflows at 800, the mutual pair passes 400 and overflows at 450.
  Derived Look methods copy both operands into every frame, so stack use per
  level grows with node size. K49b sets the normative N to 150 levels, mutual
  pairs included, at least 2.5x below the lowest measured overflow, pinned by
  the 128-byte cells `derive-depth-150-padded` and
  `derive-mutual-depth-150-padded`. `derive-depth-800`, `derive-mutual-depth-800`
  and `derive-depth-1000` stay as small-node cells of current behaviour, not of
  the guarantee. No DERIVE-DEPTH-001 is filed:
  [RECURSIVE-TRAVERSAL-001](RECURSIVE-TRAVERSAL-001.md) gains the deep cells and
  the frame-size note; until it lands, deep structures use explicit loops.
- **Source-free reconstruction (RS6, section 6).** No ledger hook is added to
  source-free import reconstruction. A growing producer template is SEM080 at
  the producer, and a consumer that grows through imported templates is judged
  by its own binder ledger (CapsuleDispatchTests "a consumer growing through
  imported templates is refused source-free in bounded time").
- **SEM080 precedence (RS8, section 8).** SEM080 suppresses SEM044 for a growing
  application: GR1 refuses it, so no materialized inline cycle remains to report
  (`fail/generics/recursion-growing-type-field`, `growing-mutual-inline`). An
  unbounded declaration parameter is no SEM150 root, so `derive-growing-recipe`
  is SEM080 alone (PR69 A11 had pinned SEM150 too).
- **Remaining-element operations (RS7, section 9).** SmallList has a source
  `DischargeRemaining` only for a MustDrop payload, whose policy is never the
  no-op, so the RS7 SmallList cases are its implicit discharge at scope end, a
  dropped SmallList iterator and `SmallList.Clear`.
- **OwnedArray initializers cannot fail.** An OwnedArray initializer admits no
  `try` (SEM127), so the partial-initialization failure row of the evidence plan
  is the backing allocation failure; the Panic row stays.
- **Blocked routine lookup.** Asking for the routine of a blocked component
  fails closed with the backend limit `LLVM003 reclaim routine requested for an
  obligation-carrying recursive component` instead of an assertion.
- **A21 spelling (appendix R5).** The moving spelling of a Box payload taken
  from a field of a taken struct is `if node.Next is .Some(take b)` when the
  struct's other fields own no storage (a field leaves only with its
  single-field owner); the non-moving `is .Some(b)` binds a BA10 field alias,
  which `Box.IntoInner` rejects with SEM207. A node with another
  storage-owning field splits on the field spelling since
  PARTIAL-MOVE-RECLAIM-001 (BORROW-CLOSEOUT-002 C6; ERA1 final review s5-F5c
  closed): its other fields stay usable as `node.Data` and are reclaimed once,
  and `node` is not usable whole afterwards (SEM422). The whole-owner pattern
  `if node is Node { Data: take d, Next: .Some(take b) }` stays the other
  spelling (cells `run/recursive-storage/is-take-field-storage-sibling`,
  `run/recursive-storage/destructure-node-take-next`).
- **Ledger disposition.** DERIVE-001's row landed in the ERA1 integration as
  `lang.derive` (its spec named it `lang.compiler-known-derive`); the recursive
  derive evidence stays bound to `lang.recursive-storage`, where this slice
  recorded it.
- **Report order (RS2, RS3, RS8).** SEM150 and SEM417 follow the binder's one
  diagnostic order: the package source path of the file, then the source
  offset, not the declared module name (ModulePackageTests "recursive storage
  reports follow the package source path order" uses module names that sort
  the other way). Sections 2, 3 and 8 say so.
- **Contained requests (RS2, review F4.2, ruling K54).** An inferred type
  requests every application it contains. An inferred type such as the tuple
  result `(Tree[Handle], i32)` of a generic call contained an application
  adopted earlier without a request, so no SEM150 was reported. The binder now
  records the request on every contained application at an inferred site (a
  call). Cell `obligation-inferred-pattern-application` reported nothing before.
  Written type syntax requests only the application it names, because each
  nested application is requested at its own syntax. So a written type is one
  request of each application in it: `Option[Box[Tree[Handle]]]` and
  `Wrap[Wrap[Tree[Handle]]]` report once, at `Tree`, not at every enclosing
  head (cells `obligation-written-nested-application` and
  `obligation-written-nested-wrapper`). Each normalization site records
  whether it is written or inferred
  (`DeclarationCompletion.NormalizationSite`, `recordTypeRequests`). A pattern
  binding takes its type from its scrutinee, whose expression is the request;
  it is never a request of its own.
- **Unconstructible Branch (review F4.4).** `bounded-template-explicit-disposal`
  builds no `Branch`: in the bounded template a `Branch` needs
  `Box[Tree[T]].Create` (SEM150, `obligation-template-box-create`); outside it
  needs a concrete `Tree[Handle]` (SEM150) or an unbounded template applied to a
  Handle (SEM095). So no admitted program builds one, which is the fail-closed
  argument the cell pins; `Consume`'s Branch arm is checked and instantiated.
- **Element disposal sites (K46 (B)).** The panicking OwnedArray initializer's
  prefix cleanup is the fourth element disposal site and follows the same rule
  as the implicit element drop, the remaining-element operations and the
  AddReserved overflow edge: a MustDrop payload only through its policy, whose
  zero word traps (`LlvmCleanup.requirePolicyWord`).
- **Backend evidence (item 5).** (a) and (d) are BackendTests; (b), the inline
  cycle forced into `cleanupPlan`, is a test over forged MIR, because the MIR
  value-cycle verifier and SEM044 stop every admitted inline cycle earlier. (c),
  a blocked component reaching the cut, is replaced by "forged recursive cleanup
  plans fail admission before emission" (LLVM001): admission replans and
  compares, so no admitted plan reaches the cut, and the emitter's LLVM003 stays
  an unreachable backstop.
- **GR1 guard (item 4).** The guard compiles the P10 mutual pair, through Box
  and inline, template-only and instantiated, in a child `bukc`. Its source-free
  form runs `bukc build` in a child process: the consumer is compiled only
  against its dependency's published interface (the source-free import
  reconstruction), with the dependency compiled from source in that build; a
  deleted-source consumer compile exists only in process, which the guard
  forbids.
- **Source-free cells (item 3).** `generic-producer` compares and hashes a
  `Chain[Tag]` union (hash values wait for HASH-001); the deep balanced oracle
  stays in RuntimeCancellationTests, in source, because a source-free consumer
  cannot carry the oracle's trusted allocator. `two-package-crossing` runs both
  directions, `consumer-obligation` asserts the SEM150 location, and
  `option-result` compares `Option[Key]` with the producer of `Key` deleted.

## Contract

Decision rows RS1–RS9 in the
[decision log](../../development/decision-log.md) carry the rationale. This
section is the normative summary that the language documents receive.

### 1. Which recursive shapes are legal (RS1)

**Edges of the type graph:**
- **Storage edge:** the payload edge of a separately allocated storage owner,
  that is `Box[T]`, `List[T]` and `OwnedArray[T]`.
- **Inline edge:** every other containment:
  - struct fields, union case payload fields and tuple elements;
  - the element of `[T; N]` and of `SmallList[T, N]`, whatever the extent:
    nonzero, zero, dependent or unknown;
  - the representation of an opaque type, inline or not.

  A zero extent (`[T; 0]` or `SmallList[T, 0]`) counts as an edge too, although
  neither can hold a value. Every existing owner already treats it so: the HIR
  and MIR value-cycle verifiers, the `LayoutPlan` layout dependencies and
  `cleanupChildren` give every fixed array and every SmallList payload an edge
  whatever its extent. One edge function for the binder and those owners keeps
  them in agreement, and a zero-length recursive member has no use. So
  `struct Node { Items: [Node; 0]; }` and
  `struct Node { Items: SmallList[Node, 0]; }` are SEM044, and
  `struct Pair { Items: [Box[Pair]; 0]; V: i32; }` is storage-recursive (and
  inhabited, section 3). `SmallList` never spills to separate storage, so it is
  never a storage edge.

**Storage-recursive types.** A type is *storage-recursive* when it is a member
of a strongly-connected component (SCC) of the type graph that contains at
least one storage edge. Membership is the rule. A type that merely reaches such
a component is not storage-recursive:
- `struct App { Count: i32; Root: Tree; }` is ordinary;
- `@must_drop struct Doc { File: Handle; Root: Tree; }` is ordinary;
- each of these follows the existing rules unchanged.

A storage-recursive type is legal, subject to sections 2 and 3. These are all
legal:
- `Option[Box[Node]]`;
- `[Option[Box[Node]]; 2]`;
- `SmallList[Box[Node], 4]`;
- `List[Node]` and `OwnedArray[Node]`;
- a field through an opaque wrapper (`opaque Kids[T]: List[T];` with
  `struct Tree { Children: Kids[Tree]; }`);
- mutual recursion (`Forest { Trees: List[Tree] }` with
  `Tree { Sub: Option[Box[Forest]] }`);
- generic recursion (`Chain[T]`).

**Inline-only cycles.** An SCC whose cycles all consist of inline edges alone
has no finite size. This is **SEM044** "recursive value layout". It is reported
at each member declaration (struct, union or template) in the current package;
applications in the component add no report of their own. Two cases change:
- SEM044 now covers fixed arrays and SmallList of every extent. Today
  `struct Node { Items: [Node; 2]; }` and
  `struct Node { Items: SmallList[Node, 2]; }` get a misleading SEM150, and
  `[Node; 0]` is an infrastructure HIR012 (probe `zarr`).
- Types that only reach an inline-recursive component are no longer reported
  again.

The message names the inline member and suggests `Box`, `List` or `OwnedArray`
for it.

**Claims.** Recursion through `Shared[T]` or `Weak[T]` claims is not storage
recursion. It is already admitted: claims are MustDrop roots that need explicit
release, and an exact `@cleanup` cuts the graph. This slice does not change it.

### 2. Recursive storage must be obligation-free (RS2, fail closed)

No member of a storage-recursive SCC may reach an *obligation root*. A violation
is **SEM150**, whose meaning narrows to "recursive storage that carries a cleanup
obligation".

**Obligation roots:**
- a type with the MustDrop root flag (`@must_drop`), or one that owns an exact
  `@cleanup` target;
- a `Shared[T]` or `Weak[T]` claim;
- *(amended by K46: a callable member is no root.)* A repeatable callable is
  obligation-free (SEM227), and a `func take` value that could carry an
  obligation is rejected where it is stored in a field, case payload or element
  (SEM321) or carries BF-G3's value proof as an unbounded argument;
- an erased interface owner (the `ErasedInterfaceType` kind), such as an
  erased callable box: its reclaim runs the stored capture-discharge thunk.
  Non-owning capabilities are not roots, even where the classifier groups
  them with erased interfaces: the builtin `Allocator`
  (`BuiltinOwnership.ErasedInterface`) is an ordinary member wherever a type
  can hold it;
- a MustDrop-permitted type parameter (`requires T: MustDrop`, decision BF-G3)
  in the template rule below;
- a missing definition, or an exhausted walk: fail closed.

**RS2 is a reachability question.** The walk starts at each SCC member and
follows inline edges and storage payload edges, so it also looks inside types
outside the SCC. A `List[Handle]` field is therefore a root path. Its defaults
differ from the existing `classifyType`, which turns back edges, generic
parameters and missing definitions alike into `UnknownObligation`:
- a cycle back edge (to a type already on the walk) contributes nothing;
- the declaration's own type parameters count as unbounded, so they are not
  roots (concrete applications are checked separately, below);
- an erased interface owner is a root, although `classifyType` calls it
  `NoDispositionObligation`;
- "unknown" means only a missing definition or an exhausted walk, and only
  those fail closed.

**Classifying an erased-interface owner inside a recursive node:** it is
always a root, because its reclaim runs the stored capture-discharge thunk.
*Amended by K46:* the design first made every callable member a root as well.
Implementation showed that a stored callable is obligation-free by the existing
rules (SEM227 for repeatable callables, SEM321 for a stored ownership-bearing
environment), so callables are ordinary members. Until
CALLABLE-ENV-DROP-001 lands, no callable environment
is reclaimed, and the reclaim routine treats a callable member as a no-op; when
it lands, its `must_drop` callables become MustDrop roots and unmarked callables
get environment reclaim through the descriptor.

**Where SEM150 is reported:**
- **Declarations** (template declarations included): at each declaration whose
  own member introduces the root, independently of type arguments, naming that
  member and the path to the root. For example: "type
  'Node' owns storage recursively and carries a cleanup obligation through field
  'File' (Handle); recursive storage must be obligation-free".
- **Concrete applications**, for example `Tree[Handle]`, or `Wrapper[Handle]`
  where `Wrapper[T]` holds a `Tree[T]`. One report for each source syntax in
  the current package that requests the application. This includes
  applications of imported templates, whose definitions have synthetic origins.
  The order is deterministic: the package source path of the file, then source
  offset (implementation amendment). The rules are:
  - An application inferred without written syntax is reported at the
    expression or binding whose type requested it. Examples are a pattern
    binding, a call result and a lambda parameter.
  - An application that exists only because another application was
    materialized inherits that application's request syntax.
  - The template's own declaration is never the location. Today the binder
    copies the template `Origin` into materialized applications; the request
    syntax replaces it for local templates too.
- **Function and conformance templates with a MustDrop-permitted parameter `T`:**
  SEM150 is reported where a storage-recursive application over `T` could be
  reclaimed implicitly. That means:
  - **Type syntax that names a collection payload:** wherever a `List`,
    `OwnedArray` or `SmallList` type appears whose payload reaches the
    application, directly (`List[Tree[T]]`) or through further containment
    (`List[Wrapper[T]]`, `List[Box[Tree[T]]]`). In a template these
    containers are not MustDrop owners, so their reclaim is implicit.
  - **Owner construction sites:** at each `Box.Create`, `List.Create`,
    `OwnedArray.Create` or `SmallList.Create` whose payload reaches the
    application. Their failure paths discharge the payload.
  - **Suspension points** (amendment K42): at each `await` and each
    `await for` step where an owned binding, an argument of the awaited call or
    the `await for` iterator holds such an application, because a cancellation
    reclaims the frame implicitly. One report per suspension names every held
    value; a value consumed before the suspension is admitted. A Panic edge
    needs no position (MP1, and `use` needs an exact `@cleanup`).

  Every other position is still admitted:
  - a local or parameter of type `Tree[T]` is a MustDrop root in the template,
    which SEM166, SEM167 and SEM170 dispose of explicitly;
  - receiving and dismantling a `Box[Tree[T]]` with `IntoInner`;
  - conformance heads, including the `T: MustDrop` permission rows that the
    derive generator adds;
  - Look-only derived methods.
- **Templates over unbounded parameters:** always admitted. Under BF-G3,
  callers pass only obligation-free arguments to them.
- **Type-declaration parameters:** treated as unbounded. Generic structs and
  unions are checked at their concrete applications.

**Why fail closed.** StorageReclaim discharges no semantic obligation. A
recursive structure that holds resources would need an explicit discharge
design of its own:
- evidence that a captured policy stays valid for every reachable node;
- Panic and cancellation coverage of partially dismantled structures;
- a stack model for user cleanup code that runs once per node.

None of these exists yet. Admitting obligation-carrying recursion now would
make compiler-generated reclaim run user code once per node, which is hidden
recursive resource destruction. [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md)
owns admitting it. Until then, a resource held by a recursive structure lives in
a non-recursive owner, such as a `List[File]` indexed from the nodes, or in a
holder that only reaches the recursive part (`Doc` above).

**Fail-closed backend.** An obligation-carrying storage-recursive SCC can still
reach codegen inside a bounded template's instance. For example, `F[Handle]`
holds a `Tree[Handle]` that it dismantles explicitly. BA12 forbids errors after
instantiation, so such types are admitted. Codegen handles them like this:
- `LayoutPlanning.cleanupPlan` marks the SCC *blocked*. It plans no reclaim
  routine for it, and its depth admission still terminates.
- Any reclaim or discharge emission that reaches an owner of a blocked SCC
  raises LLVM003 "obligation-carrying recursive cleanup graph" at that cut.
  The cut applies at the root of each wrapper (`reclaimValue`,
  `dischargeOwnedValue`, `reclaimOwnedValue`) as well as at child owners. Every
  cycle of the SCC passes through an owner, so any expansion from a member
  reaches the cut within the component's inline weight, which depth admission
  bounds. It never exhausts the EmissionWork budget and never recurses through
  the compiler's own stack.
- Looking up a reclaim routine for a blocked component fails closed with
  LLVM003 as well; the cut never asks for one.
- Route (B), amendment K46: a collection never reclaims the element storage of
  a MustDrop payload; its captured Discharge policy consumes each element, and a
  zero policy word traps.

**Why that LLVM003 is unreachable for programs the binder admits:**
- every concrete obligation-carrying application requested by source is SEM150;
- in bounded templates, the implicit reclaims the binder admits are of
  collection payloads and of payloads on owner-construction failure paths, and
  the template rule above reports both;
- BF-G3 rejects an implicit Box or Shared reclaim of a payload without an exact
  `@cleanup`;
- MP1 forbids implicit Panic cleanup of unregistered owners;
- in a bounded template, a Take capture of a `Tree[T]` is a MustDrop root
  without an exact cleanup, so the existing MustDrop rules reject leaving it to
  an implicit discharge (fail cell `bounded-template-capture`, SEM321);
- a `Tree[T]` held across a suspension point is SEM150 by the third template
  position (amendment K42; fail cells `bounded-template-async-frame`,
  `-instantiated`, `-local`, `-argument` and `bounded-template-await-for`).

The positive cell `bounded-template-explicit-disposal` and the backend unit
test pin this. If that cell ever reaches the LLVM003, a binder route has been
missed. Report it as BLOCKED; never widen the backend.

### 3. Recursive types must have a finite value (RS3)

A storage-recursive declaration that has no finite value is **SEM417**. Such a
type cannot be constructed in safe Buk, for example:
- `struct Node { Next: Box[Node]; }`;
- `struct Pair { Items: [Box[Pair]; 2]; }`;
- `struct Stream[T] { Head: T; Tail: Box[Stream[T]]; }`;
- `struct Wrap[T] { V: T; }` together with `struct Node { Next: Wrap[Box[Node]]; }`.

SEM417 was the next free code at design time. If another lane has taken it, use
the next free code and update this spec. The message names the cycle's members
and suggests `Option[Box[...]]` or a collection.

**The inhabitation rules, applied at declarations only:**
- Each declaration's own type parameters are assumed inhabited.
- Applications of templates inside a declaration (`Wrap[Box[Node]]`) are
  evaluated under substitution. The pass evaluates only the applications that
  the binder's application worklist interned, so it never substitutes on its
  own and terminates on growing applications such as `Chain[Holder[T]]`. The
  RS6 GR1 ledger bounds that set (section 6). An application already reported
  as SEM080 counts as inhabited.
- struct and tuple: inhabited when every member is;
- union: inhabited when some case has every payload field inhabited (a case
  without payload counts);
- `Box[T]`, `Shared[T]` and `Weak[T]`: inhabited exactly when `T` is;
- `[T; N]` with N > 0, or with a dependent N: inhabited when `T` is;
- `List`, `OwnedArray`, `SmallList` and `[T; 0]`: always inhabited. So
  `struct Pair { Items: [Box[Pair]; 0]; V: i32; }` is storage-recursive
  (section 1) but inhabited, and gets no SEM417;
- `Never` and zero-case unions: uninhabited;
- every other type is inhabited: scalars, views, spans, pointers, callables,
  enums, opaque, imported and Std nominal types.

**When SEM417 is reported.** It is reported for an SCC exactly when the least
fixed point of these rules marks a member uninhabited but the greatest fixed
point marks it inhabited. In other words, the cycle itself is the cause. A
member that is uninhabited for reasons outside the cycle keeps its current
meaning and gets no SEM417, for example
`struct N { A: Never; Next: Option[Box[N]]; }`.

SEM417 is reported once per SCC, at its first member declaration in (module
path, source offset) order. Applications are never rechecked, so `Tree[Never]`
is not reported after instantiation (BA12).

### 4. StorageReclaim of recursive owners (RS4)

`StorageReclaim` of an owner reclaims the backing of every storage owner it
transitively owns. Nested owners are reclaimed this way under
BP-NESTED-STORAGE (ERA1 integration, landing with PR69); recursive owners now
are too. For a storage-recursive SCC,
the reclaim is one finite, symbolic, compiler-owned *reclaim routine*. It
iterates over the data instead of expanding the type graph inline, and it keeps
every existing `StorageReclaim` property:
- Direct, infallible, noalloc, no_panic and no_trap;
- it runs no user code and discharges no semantic obligation (section 2
  guarantees there is none);
- it releases each backing allocation exactly once, through the allocator
  captured in that owner;
- the order in which allocations are released is unspecified, and safe code
  cannot observe it.

**Cost.** Reclaim walks every node, so its cost is linear in the number of owned
allocations. That holds even when a provider's per-allocation reclaim is a no-op,
as with grouped Arena backing or Scratch, because one structure may mix
providers. "Direct, infallible and noalloc do not imply nonblocking or bounded
recursive cost" ([ownership](../../language/ownership.md)) already covers this.

**What "hidden" means.** The [constitution](../../language/constitution.md)
says that fixed or bounded inline storage "never acquires … hidden recursive
resource destruction", and [arrays](../../language/arrays.md) says StorageReclaim
"never recursively discharges elements". Both still hold word for word:
- Inline storage cannot be recursive (SEM044).
- A recursive reclaim destroys no resource. It releases bytes that the program
  allocated explicitly with a visible `in:` destination, through the policy
  captured at that allocation.
- The storage edges are spelled in the type declaration, and the cost is
  linear.
- A recursive reclaim never runs code and never discharges an obligation, and
  section 2 guarantees there is none.

**Stack model (normative):**
- **Visit order.** Within one node, the routine visits recursive owners in a
  depth-first pre-order over the node's inline representation. Members come in
  declaration order: struct fields and the fields of the active union case.
  The elements of a fixed array, SmallList, List or OwnedArray are visited in
  index order, at that member's position.
- **Occupied owner.** An owner of the node's SCC is *occupied* when it is in
  the active union case and is either:
  - a `Box` with a payload, or
  - a `List` or `OwnedArray` whose remaining count, counted from its cursor, is
    greater than 0.

  An allocated but empty collection, whether reserved or drained, is not
  occupied. Its backing is reclaimed on the spot, with no recursion.
- **Iteration and recursion.** The routine follows the last occupied owner in
  that visit order iteratively, in constant native stack. Every other occupied
  owner is reclaimed through bounded native recursion.
- **What this costs in stack.** The native stack used is proportional to the
  largest number of non-last occupied owners on any root-to-leaf path.
  Constant-stack cases include:
  - singly linked lists and cons lists;
  - degenerate binary trees in either direction;
  - chains whose nodes also hold empty child collections;
  - trees whose deep branch is the last child.
- **Stack exhaustion** remains environmental fatal exhaustion
  ([memory](../../language/memory-allocation.md)), as for any deep recursion.
  A program that holds adversarially deep non-tail structures dismantles them
  explicitly before scope exit, for example by moving children out with
  `IntoInner` in a loop.
- **Room for improvement.** An implementation may use less stack, for example
  with pointer-reversing reclaim. It may never use more.
- **Callable members (ERA1 integration, K46 with CALLABLE-ENV-DROP-001).** The
  model above counts recursive owners only. An unmarked callable member is a
  storage leaf whose environment the routine reclaims through the callable's
  cleanup word, which re-enters the reclaim routine for a node the environment
  captured. That reclaim is bounded native recursion per nesting level of
  callables (a callable whose environment holds a node whose callable member
  holds another), outside the iterative last-owner path: the ERA1 final review
  measured a stack overflow at about 8,000 nested levels (7,000 runs). It is
  environmental fatal exhaustion, as above, and a recorded limitation;
  [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md) item 6 owns a
  constant-stack reclaim through callable environments.

### 5. Ownership, borrowing and exits (RS1, no new rules)

Recursive owners follow the ordinary ownership, borrowing and pattern rules:
- `IntoInner` moves the payload out and reclaims only that `Box`'s backing.
- Assignment to an occupied owned place reclaims the old subtree once.
- `MutView.Set` and `Replace` follow OD2.
- Views into a recursive structure carry the relation of their source place.
- Every exit path reclaims through the same routine:
  - typed failure, Panic, cancellation, `break` and `continue`;
  - Box allocation failure;
  - OwnedArray partial initialization;
  - the last `Shared` release;
  - callable environments, once CALLABLE-ENV-DROP-001
    reclaims them (amendment K46; until then no environment is reclaimed);
  - async frames.

The relation catalog, MIR fact fixpoints, projection and crossing facts
terminate on cycles. Step 5 audits the walkers that do not scale on dense SCCs.

Three surfaces that iterative code over recursive structures would need are
accepted design in [borrowing](../../language/borrowing.md) and
[control patterns](../../language/control-patterns.md), but are not implemented
(appendix R6 and R8):
- views from pattern bindings of borrowed places outliving the arm;
- view patterns that bind non-Copy payloads;
- loop-carried cursor views.

[RECURSIVE-TRAVERSAL-001](RECURSIVE-TRAVERSAL-001.md) owns them (verdict NEW).
The acceptance tests here traverse with recursive functions over Look
parameters, which already pass the middle end (appendix P5).

### 6. Generics, growth and source-free use (RS1, RS6)

**Generic recursive types.** They are checked at the declaration (sections 1
and 3) and at concrete applications (section 2). Every concrete instantiation
gets its reclaim routine in the codegen unit that needs it, including
instantiation from a capsule in a source-free consumer. Routines have private
linkage, so two units' routines for the same component never collide.

**Projection.** Nominal types are referenced by stable key, so recursive types
and their derived conformances project and import unchanged.

**GR1 (RS6).** A type whose recursive members instantiate one of its own
templates with strictly growing arguments is SEM080. That applies through
storage edges too: `Chain[T] { Next: Option[Box[Chain[Holder[T]]]] }` is SEM080
today (appendix P8). *Mutual* growth currently hangs the compiler (P10), even
when the templates are only declared and never instantiated. Two examples:
- `A[T]` holds `B[Holder[T]]`, which holds `A[T]` (through `Box` or inline);
- the same pair declared but never instantiated.

**The repair:**
- Extend the existing GR1 owner, `InstantiationGrowth`, from function
  instances to type applications.
- Record, for each interned application, the application that demanded it, the
  request site and the size, in the binder's application worklist. Source-free
  import reconstruction needs no hook of its own (implementation amendment): a
  growing producer template is SEM080 at the producer, and a consumer that grows
  through imported templates is judged by its own binder ledger.
- Report SEM080 when `tryGrowingAncestor` finds a same-template ancestor with
  strictly smaller arguments.
- Remove the `Set.singleton applicationTemplate` seed of the
  `ExpandingValueLayout` check, and delete that check once it is dead, so that
  GR1 has one owner.

### 7. Derived Eq, Hash and Ord (RS5)

Recursive and mutually recursive targets derive `Eq`, `Hash` and `Ord` as
ordinary structural code:
- **Requirements.** `CompilerDerivation.synthesizeRequirements` already computes
  the least fixed point that [derivation](../../language/derivation.md) calls
  "the ordinary finite symbolic proof". `Chain[T]` derives `requires T: Eq`,
  and `struct Node { Children: List[Node]; }` derives no requirement.
- **No interaction with RS2.** Derived methods only Look, so section 2's
  template rule never fires on them.
- **The recursive step** comes from the Std.Kernel conformances of `Box` and
  `List` (D17; ERA1 integration, landing with PR70).

**Depth (normative).** Derived comparison and hashing are ordinary recursive
calls. The native stack therefore grows with the compared depth, at one or two
frames per level. Derived Look methods take their aggregate operands by value,
so a frame holds copies of both nodes (appendix P12).
- **The claim (amended by K49, then K49b).** Derived `Eq`, `Hash` and `Ord` are
  safe to a depth of **N = 150** levels on the default 1 MiB main thread, under
  the default build profile, for nodes of up to 128 bytes, mutually recursive
  types included. Implementations may do better. The cells
  `derive-depth-150-padded` and `derive-mutual-depth-150-padded` pin it with
  128-byte nodes; `derive-depth-800`, `derive-mutual-depth-800` and
  `derive-depth-1000` pin current small-node behaviour, not the guarantee.
  Deeper structures use explicit loops until RECURSIVE-TRAVERSAL-001 lands.
- **Measurement.** The thresholds were measured by binary search outside the
  suite. The design first claimed N = 1,000. With small nodes an
  `Option[Box[Node]]` list compares to 1,500 levels and overflows at 1,750, the
  mutual Forest/Tree pair to 890 and overflows at 900, and Hash over a
  List-children chain completes at 2,000, so K49 set N = 800. With 128-byte
  nodes the list passes 500 and overflows at 800 and the mutual pair passes 350
  and overflows at 400 (flat padding), or 750 / 800 and 400 / 450 (nested
  padding structs), so K49b set N = 150, at least 2.5x below the lowest
  overflow.

Constant-stack derived comparison of list spines is NEW work. It needs the
traversal surface of section 5, and a compiler-owned compare would break
derivation.md's rule that generated items are ordinary checked code with no
privileged route. RECURSIVE-TRAVERSAL-001 owns it.

**Hash waits for HASH-001.** Section 10 gives `Option` and `Result` `Eq` and
`Ord`, but not `Hash`. Scalars have no `Hash` either, and `HashState` is opaque,
so source can run a derived `Hash` but cannot compare its result. HASH-001 owns
`Hash` for scalars, `Option` and `Result`, and hash value assertions. So:
- `Eq` and `Ord` cells use the natural shapes, `Option[Box[Self]]` lists and
  `List[Tree]` trees, with value assertions;
- `Hash` cells use leaves that have `Hash` today (enums, which have intrinsic
  `Eq` and `Hash`; `@derive(Ord)` adds `Ord`) and no `Option` field, and they
  assert only that hashing completes over the whole structure.

### 8. Diagnostics (RS8)

| Code | Meaning after this slice | Location and multiplicity |
| --- | --- | --- |
| SEM044 | inline-only cycle (now including fixed-array and SmallList elements of every extent, zero included) | each member declaration of the inline-recursive SCC in the current package; applications and types that only reach it are not reported |
| SEM150 | storage-recursive SCC that carries an obligation root | each declaration whose member introduces a root; each requesting syntax of a concrete or template application (section 2) |
| SEM417 | storage-recursive SCC without a finite value | once per SCC, at its first member declaration by (package source path, offset) |

**Precedence:** SEM044 suppresses SEM150 and SEM417 for the same SCC. SEM150
and SEM417 are independent: an SCC that is both obligation-carrying and
uninhabited gets both, each at its own location. SEM080 suppresses SEM044 for a
growing application, because GR1 refuses it and no materialized inline cycle
remains (implementation amendment, review F5). All reports are ordered by
the package source path, then source offset.

### 9. Remaining-element storage (RS7)

Some operations dispose of a collection's remaining elements without a dispatch
policy, because the payload is obligation-free:
- `DischargeRemaining` on `List` and `OwnedArray`
  (`MirListDischargeRemaining`); SmallList has a source `DischargeRemaining`
  only for a MustDrop payload, whose policy is never the no-op, so for
  SmallList the operations are its implicit discharge and that of a dropped
  SmallList iterator (`MirSmallListDischargeRemaining`);
- `SmallList.Clear`.

When the payload owns storage, these reclaim each remaining element's storage
before clearing the count. This is StorageReclaim, not semantic discharge, and
it goes through the reclaim routine where one applies. "Remaining" means the
range from the cursor, so a partially consumed List reclaims only its live
elements. The `MirListAddReserved` overflow Panic edge reclaims a
storage-bearing payload the same way.

Today every one of these operations leaks (appendix R7, R9). The dispatch-word
fast path skips the element loop when the policy is the no-op.

### 10. Option and Result comparisons in Std.Kernel (RS9)

Std.Kernel's `Option[T]` and `Result[T, E]` gain `Eq` and `Ord` through the
existing compiler-known derive, applied to their declarations:

```buk
@derive(Eq, Ord)
export union Option[T] { None, Some(T) }
@derive(Eq, Ord)
export union Result[T,E] { Ok(T), Err(E) }
```

- **Meaning.** These are the ordinary structural derives:
  - equality is case-wise;
  - order is by case index, then payload, so `None < Some(x)` and
    `Ok(x) < Err(e)`;
  - payloads compare through their own `Eq` and `Ord` conformances, under
    Look. Like every derived Look method, the generated methods take their
    aggregate operands by value (appendix P12).

  Requirement synthesis gives `requires T: Eq` (and `E: Eq` for `Result`), and
  `Ord` likewise. Comparing an `Option[T]` whose `T` lacks `Eq` is rejected at
  the use, as for any conditional conformance.
- **Why the derive and not hand-written conformances.**
  - It is the one structural owner the language already has.
  - The Kernel is both the head owner and the interface owner, so coherence
    holds.
  - Probe P17 confirms that the derive builds and runs inside a Kernel copy.
- **SB15.** A derived conformance of a two-case union is a single `match` per
  instance. No non-generic core exists to extract, so it is already the thin
  shell SB15 asks for. Record the numeric-policy session imports before and
  after, as SB15 requires.
- **Hash** for `Option`, `Result` and the scalars waits for HASH-001. Its
  spec owns adding `Hash` to these derives, or the matching conformances.
- **Lane S package slot.** This slice edits `lib/Std.Kernel`, so while it runs
  it takes lane S's slot for that package (rule in the
  [slices README](README.md)).

## Alternatives considered

| Alternative | Verdict |
| --- | --- |
| Keep SEM150 for all recursive storage | Rejected: Buk cannot express trees, lists or syntax trees, which the owner asked for. |
| Rust-style drop glue: an inline recursive drop per type, recursing natively once per node | Rejected. Every node costs a stack frame, so dropping a long linked list overflows the stack (Rust's known failure). |
| Swift `indirect` annotations, with ARC release recursion | Rejected. Buk already marks the indirection by naming `Box`, `List` or `OwnedArray`, and Buk has no reference counting on owners. ARC release recursion also overflows on long chains. |
| Zig and Odin: no automatic reclaim; the user frees each node | Rejected for obligation-free storage. Every other Buk owner is reclaimed automatically, and making recursive owners the exception would leak by default. Explicit teardown stays available. |
| Constant native stack for every shape (pointer reversal, or threading pending work through the memory of dying nodes) | Deferred. The contract permits it as an improvement. A general version must handle Box, List and Option slots, wide static fan-out such as tries, mutual recursion and tag-bit budgets, and that cost is not justified before a measured need. |
| Statically chosen tail (always the last declared slot) | Rejected: a left-degenerate binary tree, for example from descending sorted inserts, would recurse once per node. Choosing the last occupied slot at run time costs nothing more. |
| Admit obligation-carrying recursion now, relying on exact `@cleanup` cuts and captured `Discharge` policies | Rejected for this slice: there is no evidence for policy validity across nodes, Panic coverage or a stack model for user cleanup. Deferred to RECURSIVE-RESOURCE-001. |
| Admit uninhabited recursive types, as Rust does | Rejected: safe Buk cannot construct them, and they almost always mean a missing `Option`. SEM417 can be relaxed later. |
| A compiler-owned or tail-call-guaranteed iterative derive | Rejected. derivation.md requires generated items to be ordinary checked code, and Buk does not guarantee tail calls, because Panic-propagation checks follow each call. |
| Plan-time LLVM003 for every obligation-carrying SCC in a unit's types | Rejected: an obligation-carrying SCC can appear in a bounded template's instance that only dismantles it explicitly, and BA12 admits that. Blocking at the reclaim cut fails closed without rejecting it. |

## Design by owner, in order of work

**REPAIR-versus-NEW verdict:**
- **REPAIR of existing owners:**
  - semantic classification in `TypeDefinitions`;
  - the obligation classifier in `OwnershipObligations`;
  - the cleanup plan in `LayoutPlanning`;
  - cleanup emission in `LlvmCleanup`;
  - the GR1 ledger in `InstantiationGrowth`;
  - the remaining-element reclaim (RS7).
- **Std addition (RS9):** `Eq` and `Ord` for `Option` and `Result` in
  Std.Kernel, through the existing derive.
- **NEW:**
  - a backend construct, the per-SCC reclaim routine: an emitted private
    function that elaborates the existing StorageReclaim primitive;
  - one shared, iterative SCC helper in `Buk.Base`, into which the existing
    Tarjan implementation moves.

**Inventory:** no new primitive, no new MIR operation and no new source syntax.
`status/compiler-primitives.json` does not change. The routine is an internal
elaboration that source, HIR and MIR cannot forge, like `buk_callable_cleanup_N`.

### Step 0: prerequisites and corpus first

1. Merge the latest ERA1 integration head. Confirm that A16, A17, A20 and A21
   are in by running appendix repros R1–R5, R10 and R11. If any still fails, report
   BLOCKED to the coordinator. Do not work around it. Their regression cells
   live on the integration branch; do not count them again here.
2. Write the corpus cases of the [acceptance matrix](#acceptance-matrix) first.
   **Exception:** the `growing-mutual*` cases wait until Step 3 lands, because
   they hang the compiler today and the corpus runner has no compile timeout.

### Step 1: one SCC helper (`src/Buk.Base`)

- Move the iterative Tarjan of `MirSummaryScheduler.components` into a new
  `Buk.Base` module. Make it generic over the node type, with its successor
  function supplied by the caller. Keep its documented order: each component
  after every component it reaches, members sorted.
- Migrate `MirSummaryScheduler` to the new module. Migrate the component
  condensation of `Execution.fs` too, if it computes the same membership;
  otherwise record why not.
- Add the file to `Buk.Base.fsproj` and to `status/compiler-architecture.json`.
- This is the only SCC algorithm. It must never recurse once per node.

### Step 2: semantic classification (`TypeDefinitions.fs`, `Binding.fs`, `BindingModel.fs`, `OwnershipObligations.fs`, `SemanticTypeGraph.fs`)

- **Graph and components.** Build one type graph with the section 1 edges,
  each edge labelled storage or inline, and take its components with the Step 1
  helper. Replace `valueLayoutCycles` and `storageOwnershipCycles`, along with
  their use of `typesReachingCycles`. Both compute types that *reach* cycles
  (appendix P13), which is the wrong set here. Classify each component:
  - inline-recursive, meaning a cycle survives once storage edges are removed:
    SEM044;
  - storage-recursive: RS2 and RS3 apply;
  - otherwise, nothing.
- **Obligation walk with a witness.** Give `OwnershipObligations` one variant of
  its classification walk:
  - a mode that also descends into storage payloads;
  - it answers section 2's reachability question with section 2's defaults: a
    cycle back edge contributes nothing, the declaration's own parameters are
    unbounded and not roots, an `ErasedInterfaceType` owner is a root (a
    `CallableType` is not, amendment K46), `Allocator` is not, and "unknown" is
    only a missing definition or an exhausted walk;
  - it returns the first member path to a root, using the root set of
    section 2;
  - it keeps the existing node and edge limits, and exhaustion counts as a
    root.

  The existing `classifyType` keeps its own defaults (back edges, generic
  parameters and missing definitions are `UnknownObligation`) as the
  non-descending mode; the RS2 mode must not inherit them, or it would reject
  every recursive and every generic type. No second walker: `requiresCleanup`
  stays the MustDrop question and is not used for RS2.
- **Request syntax for applications.**
  - Add the list of requesting syntax ranges to `TypeApplicationDraft`. The
    binder sets one entry per source request (written or inferred).
    `TypeSyntaxBinding` already reports SEM080 at that point.
  - A consequence application inherits the request syntax of the application
    that demanded it.
  - Report SEM150 there, whether the definition's origin is local or
    synthetic. Never report at the copied template `Origin`.
- **Template rule.** Implement the two template positions of section 2:
  collection payload syntax, and owner construction sites. Both locate at the
  syntax or expression.
- **Inhabitation (SEM417).** One worklist pass computes both fixed points of
  section 3 over the declaration definitions and the applications the binder's
  worklist interned (never substituting on its own; an application reported as
  SEM080 counts as inhabited). Report the members where they disagree. No
  recursion.
- **Precedence and order** follow section 8.
- Delete the stale comment above `storageOwnershipCycles` ("Until recursive
  reclaim exists").

### Step 3: GR1 for type applications (`InstantiationGrowth.fs`, `DeclarationCompletion.fs`, `Binding.fs`, `ImportedGenericHir.fs` or the import reconstruction)

This is section 6's repair.
- Record type applications in the GR1 ledger with their demanding application,
  site and size.
- Make the application worklist (`Binding.fs`, the
  `while applicationIndex < applications.Count` loop) and the source-free
  reconstruction (`closeRepresentationIn` → `substituteIn`) consult that one
  ledger.
- Remove both `Set.singleton` seeds.
- Delete the `ExpandingValueLayout` branch of `TypeNormalization.fs` (around
  lines 841–843) and its failure variant. Once the seeds are gone, nothing
  puts template IDs into `cursor.Active` (every other caller passes
  `Set.empty`), so the branch is dead (greenfield).

Confirm the hang's owner first with a stack dump of P10 in its template-only
form. Then land the F# guard test of the evidence plan before enabling the
`growing-mutual*` corpus cases.

### Step 4: cleanup plan (`src/Buk.Codegen/LayoutPlan.fs`, `CodegenModel.fs`, `AbiPlan.fs`)

- **Replace the acyclicity requirement in `cleanupPlan`** with components from
  the Step 1 helper over the existing `cleanupChildren` graph.
- **Depth admission (≤ 512) runs over the condensation.** A storage-recursive
  component weighs as much as its longest inline path once its
  owner-to-payload edges are removed. That is the depth its routine body
  expands inline.
- **An inline-only cycle** found here raises `CleanupPlanFailure` "LLVM003
  inline recursive cleanup graph". It is unreachable for admitted programs
  because the binder's section 1 edges agree with `cleanupChildren`: both give
  every fixed-array element and every SmallList payload an edge whatever its
  extent, zero included, so every inline cycle of the cleanup graph is SEM044
  (or ABI003) first. Keep that agreement: never drop an edge on one side only.
- **Blocked components (section 2):**
  - Propagate obligation roots upward with `propagateCleanupFacts`, starting
    from the cleanup targets, the `MustDropRoot` types, `MirShared`/`MirWeak`,
    and the callable and erased-interface types.
  - A storage-recursive component that intersects them is blocked.
  - No routine is planned for a blocked component.
- **Publish `CleanupDependencyPlan.Recursive`:**
  - `Components`: a list of `{ Id; Members; Owners; Blocked }`;
  - `OwnerComponent`: a `Map<TypeId, int>`.

  `Owners` are the component's Box, List and OwnedArray members, in
  deterministic order. Assign `Id` deterministically, by component order of the
  Step 1 helper over sorted roots, so that IR and names are reproducible (HS3).
- **Invariants.** Assert them at construction time in `cleanupPlan`:
  - components are disjoint;
  - every listed owner belongs to its component;
  - every unblocked component is obligation-free.

  Codegen admission replans and compares, so a deterministic plan is covered.
  No separate admission verifier exists or is added.
- **Keep** the `StorageTypes`/`DischargeTypes` propagation; it is already
  cycle-safe.

### Step 5: walker audit (MIR and binder)

The probes covered SCCs of one or two types only. The walkers below enumerate
simple paths through the type graph, so they terminate but grow exponentially
on dense SCCs; `stableOwnerPaths` would surface that as a spurious MIR061
work-limit error. Memoize each one, or turn it into a component-aware fixpoint
over the Step 1 components:
- `MirFlowVerification.loses` and `retirable` (around lines 688–760);
- `BorrowRecovery.stableOwnerPaths` (around lines 870–920);
- `TypeDefinitions.isConcrete` and `isClosedGenericArgument` (around lines
  1026–1114).

The AST-scale acceptance case pins the result. Grep for any other `let rec` over
a `TypeId` that enters storage payloads with a per-path visiting set, and audit
it the same way.

### Step 6: reclaim routine and cut (`src/Buk.Backend.Llvm/LlvmCleanup.fs`, `LlvmLowering.fs`, `LlvmState.fs`)

**One owner-body reader.** Factor the Box and List/OwnedArray owner bodies,
meaning backing, count, cursor, provider and context, into one reader driven by
`unit.Layout.StorageOwners`. That means `BackingPointerIndex`, `CountIndex`,
`CursorIndex`, `ProviderWordIndex` and `ContextWordIndex`. Use it from the
existing inline `reclaimOwner`, whose indices 1u, 3u, 4u and 5u are hard-coded
today, and from the routine. Never hard-code word indices.

**The cut.**
- Make `reclaimValue`, `dischargeOwnedValue` and `reclaimOwnedValue` treat a
  child type that is an owner of a recursive component specially:
  - **unblocked component:** store the owner value to an entry-block `alloca`,
    then call `buk_reclaim_recursive_<id>(i32 ownerIndex, ptr owner)`;
  - **blocked component:** raise LLVM003 "obligation-carrying recursive cleanup
    graph".
- Apply the cut at each wrapper's root value as well as at its child owners, so
  an expansion from any member reaches it within the component's inline
  weight. Looking up a routine for a blocked component fails closed with
  LLVM003 (implementation amendment).
- Every caller passes through these three wrappers:
  - `MirStorageReclaim` (`LlvmFunctions.fs`, `LlvmAsyncFunctions.fs`);
  - Box allocation failure (`LlvmTerminators.fs`);
  - OwnedArray partial initialization (`LlvmTerminators.fs`);
  - the last `Shared` release (`LlvmPrimitives.fs`);
  - callable environments (`LlvmCallables.fs`);
  - concurrency (`LlvmConcurrency.fs`).

**The routine.**
- One routine per component per LLVM module, created lazily.
- Cache it in a new `HelperCaches` entry keyed by component Id; nothing is
  cached per emission site today.
- Private linkage, a fresh builder and a fresh function state.
- Pseudocode:

  ```text
  cur, curKind = copy of *owner, ownerIndex   // allocas sized for the largest owner of the component
  loop:
    pendingKind = none
    switch curKind:
      Box[X]:              if backing null: goto next
                           visit X at backing                    // pre-order; see offer
                           allocatorReclaim(provider, context, backing)
      List[X], OwnedArray[X]:
                           if backing null: goto next
                           for i in [cursor, cursor + count): visit X at backing[i]
                           allocatorReclaim(provider, context, backing)
    next:
    if pendingKind == none: return
    cur, curKind = pending, pendingKind; goto loop

  offer(kind, slot):                         // each owner of the component, in pre-order, active case only
    if not occupied(kind, slot):             // Box: backing null; List/OwnedArray: count == 0
      if slot.backing != null: allocatorReclaim(slot.provider, slot.context, slot.backing)   // empty collection: leaf
      return
    if pendingKind != none: call buk_reclaim_recursive_<id>(pendingKind, &pending)          // non-last: bounded recursion
    pending, pendingKind = copy of slot, kind                                               // the last occupied owner becomes the tail
  ```

**Visiting a node.** The visit reuses the `reclaimValueWith` expansion with
routine-specific `requiresChild`/`dischargeChild`:
- members of the component that are not owners are expanded inline, active
  union case only: the node itself, `Option[Box[Node]]`, tuples, arrays and
  SmallLists inside the cycle;
- owners of the component call `offer`;
- all other storage, such as a `List[u8]` field, is reclaimed inline as it is
  today. It cannot reach the component again, or it would be a member.

Inside the routine, assert that every visited member is obligation-free. Plan
admission already guarantees it.

**The global `dischargeElement` bypass stays as it is.** It lets a
storage-bearing payload skip the dispatch word. For obligation-carrying
payloads it is dead at run time, because the policy discharge loop clears the
count first (probes `mdstore`, `listconn2`). RECURSIVE-RESOURCE-001 owns any
change to it. Add no global assertion.

**Emission work.** The module-wide `EmissionWork` budget counts each routine
body once. Deep nesting now costs a call per cut instead of an expansion per
level.

### Step 7: remaining-element storage (RS7: `LlvmCleanup.dischargeList`, `dischargeSmallList`, `LlvmPrimitives`, `LlvmTerminators`)

- When the payload is in `StorageTypes` and the dispatch word is zero, iterate
  the remaining elements `[cursor, cursor + count)`. Reclaim each one through
  `reclaimOwnedValue`, so that the cut and blocked components are honored and
  a struct payload is reclaimed completely (the owner reader covers only the
  owner words), then clear the count.
- Apply the same change to `SmallList.Clear`, the SmallList iterator and the
  `MirListAddReserved` overflow Panic edge.
- The policy dispatch path does not change.

### Step 8: Std.Kernel Option and Result (RS9: `lib/Std.Kernel/src/kernel.buk`)

- **Before editing `kernel.buk`,** record the "before" numeric-policy session
  imports (SB15).
- Add `@derive(Eq, Ord)` to the `Option` and `Result` declarations (section 10).
  If the Kernel derive is refused on the merged head, fall back to explicit
  conditional conformances with the same meaning, and say so in the completion
  matrix. Probe P17 builds and runs the derive.
- Follow the [Std standards](../../development/buk-stdlib-code-standards.md)
  and the Buk Stdlib skill. The change adds no numeric literal.
- Then run, in this order:
  1. `pwsh ./tools/buk.ps1 locks -Apply`, because a Std source change changes
     the identity recorded in the tracked dogfood and fixture locks;
  2. `pwsh ./tools/buk.ps1 grants`, which also runs the strict numeric policy;
  3. record the "after" numeric-policy session imports beside the "before"
     numbers (SB15).
- Add the Kernel comparison cells of the matrix.

### Step 9: derives

- Restore `tests/corpus/run/derive-recursive-box.buk`, which the PR70 remainder
  removed after the ERA1 integration. Use the content in
  [Appendix B](#appendix-b-restored-derive-recursive-box). It is extended to
  exercise `Hash`.
- Add the derive cells of the matrix.
- No generator change is expected. If requirement synthesis needs one, keep it
  within `CompilerDerivation` and `Binding`, and keep its least-fixed-point
  shape.

### Step 10: evidence, documents and ledgers

Follow the [evidence plan](#evidence-plan) and the
[documents list](#documents-and-ledgers-to-update). Then:
1. run `format` and `check`;
2. run `test -Affected`;
3. ask the coordinator before any full-suite run.

## Known traps

1. **Prerequisites.** A16 (MIR043), A17 (MIR046), A20 (the closure-field SEM321
   bypass) and A21 (HIR054) belong to the integration branch. Without A16, no
   recursive union can be matched or derived. See [Prerequisites](#prerequisites).
2. **SEM174 is the law.** In `func Push(take head: Option[Box[Node]], …) fails AllocError`,
   with `return .Some(try Box[Node].Create(take Node { …, Next: head }));`, `head`
   is lost on the failure edge. That is correct: Box.Create consumes its payload
   on failure. Tests push infallibly (`catch { _ => panic, }`) or keep the head
   on failure explicitly.
3. **No iterative traversal yet** (section 5). Traverse in tests with recursive
   functions over Look parameters. Keep recursive *traversal* depth in tests at
   or below N = 150 (K49b); the reclaim-depth tests need no traversal.
4. **Mutual growth hangs** (P10), even for templates that are only declared.
   Land Step 3 and its guard test before any `growing-mutual*` corpus case.
5. **No F# recursion over the type graph** in new code: components,
   inhabitation, the obligation walk and depth weighting all use worklists.
   Cleanup emission recursion stays bounded by the condensation depth.
6. **Membership, not reach.** `typesReachingCycles` returns every type that
   reaches a cycle. Using it for RS2 or RS3 would reject `App`, `Doc` and
   `Holder` (P13).
7. **Template origins.** Materialized applications copy the template `Origin`.
   Locate application diagnostics at the request syntax only (probe `opq`).
8. **Pinned tests to update after the ERA1 integration:**
   - `tests/corpus/fail/borrow-precision/recursive-{box,list,array-box}-storage.buk`
     (see the retirement list under the matrix);
   - the `ThreadCrossingTests` case "recursive Box source is rejected before
     Thread crossing classification": its `Node { Next: Box[Node]; }` becomes
     SEM417;
   - the SEM150 references in `QueryTests` and `SemanticFoundationTests`, which
     test non-recursive shapes: rerun them;
   - the `BackendTests` LLVM003 diamond emission budget test, which is
     unrelated and must stay green.
9. **Leak and double-free detection.** The native runtime exits 103
   (storage_leaked) on a leak, so every run case detects leaks. Double frees
   need the oracle.
10. **Oracle allocator.** The exactly-once oracle returns null from
    `HeapReAlloc`, so collections in oracle tests reserve their capacity up
    front: `Create(capacity)`, then `AddReserved`, or `Reserve`, then
    `AddReserved`.
11. **Stack size.** The Windows main thread has a 1 MiB stack, and Buk sets no
    stack reserve. The deep cases therefore test the real default.
12. **Derive leaves** (section 7): `Option` fields and scalars work under `Eq`
    and `Ord` (after Step 8), but not under `Hash` until HASH-001. `Hash` cells
    use enum leaves and no `Option` field.

## Prerequisites

The coordinator assigned these to the ERA1 integration writer as wave
must-fixes. Each one gets its regression cell on the integration branch; this
slice does not count those cells again.

| Item | Defect | Repro |
| --- | --- | --- |
| A16 | MIR043 on a `match` that binds a storage-bearing payload of a borrowed union; it also blocks derived `Eq` through `Option[Box[...]]` | R1, R2, R3, R11 |
| A17 | MIR046 on a fallible constructor inside a `take` argument aggregate | R4 |
| A20 | a struct field initializer holding an obligation-carrying closure environment bypasses SEM321 and leaks (exit 103) | R10 |
| A21 | HIR054 for `IntoInner` after `is` on a taken field, a non-recursive shape | R5 |

## Acceptance matrix

Every corpus run case expects exit 42 and fails on a leak (exit 103). Paths are
under `tests/corpus/` after the ERA1 integration. Deep corpus cases use the real
allocator. Their node sizes:
- a linked `Node` is 40 bytes, a 48-byte allocation;
- a binary node is 72 bytes, an 80-byte allocation.

### Admitted shapes (run)

| Case | Shape and check |
| --- | --- |
| `run/recursive-storage/linked-option-box.buk` | `Node { Value: i32; Next: Option[Box[Node]] }`: build 1,000 nodes in a loop, sum through recursive Look calls, drop at scope end |
| `run/recursive-storage/cons-union-box.buk` | `union Chain { Nil, Cons(i32, Box[Chain]) }`: build it, then match on a borrowed chain |
| `run/recursive-storage/tree-list-children.buk` | `Tree { Label; Children: List[Tree] }`: three levels, sum, drop |
| `run/recursive-storage/tree-ownedarray-children.buk` | the same through `OwnedArray[Tree]` |
| `run/recursive-storage/array-of-option-box.buk` | `Node { Kids: [Option[Box[Node]]; 2] }` |
| `run/recursive-storage/smalllist-of-box.buk` | `Node { Kids: SmallList[Box[Node], 4] }` |
| `run/recursive-storage/opaque-wrapper.buk` | `opaque Kids[T]: List[T];` with `struct Tree { Children: Kids[Tree]; }` (no diagnostic at `Kids`) |
| `run/recursive-storage/mutual-forest.buk` | `Forest { Trees: List[Tree] }` and `Tree { Value; Sub: Option[Box[Forest]] }` |
| `run/recursive-storage/generic-tree.buk` | `Tree[T] { Value: T; Kids: List[Tree[T]] }` at `i32`, and at a struct that holds a `List[u8]` |
| `run/recursive-storage/nested-generic.buk` | `Tree[Chain[i32]]`: two recursive components in one unit, both reclaimed |
| `run/recursive-storage/nested-nonrecursive-storage.buk` | a node with a `List[u8]` field as well as recursion: the inner storage is reclaimed once |
| `run/recursive-storage/view-carrier-node.buk` | `Node { Name: StringView; Next: Option[Box[Node]] }` (a relation carrier) |
| `run/recursive-storage/pop-into-inner.buk` | pop the head in a loop with `let next = node.Next; match next { … b.IntoInner() … }` until the list is empty |
| `run/recursive-storage/replace-subtree.buk` | `node.Next = .Some(...)` over an occupied subtree reclaims the old subtree once |
| `run/recursive-storage/scratch-list.buk` | a recursive list allocated entirely `in:` a Scratch block and dropped inside it |
| `run/recursive-storage/mixed-scratch-system.buk` | System head nodes holding Scratch tail nodes, dropped before the block ends: each provider reclaims its own allocations |

Boundary twins that must stay accepted:

| Case | Shape |
| --- | --- |
| `run/recursive-storage/reaches-tree.buk` | `struct App { Count: i32; Root: Tree; }` |
| `run/recursive-storage/obligation-outside-cycle.buk` | `@must_drop struct Holder { H: Handle; T: Tree; @cleanup … }` bound with `use`; its cleanup runs once, and the Tree is reclaimed once |
| `run/recursive-storage/list-of-holders-policy.buk` | `List[Holder]` with a `Discharge[Holder]` policy, abandoned: the policy runs once per element and every Tree is reclaimed once |
| `run/recursive-storage/storage-mustdrop-policy.buk` | the probe `mdstore`: `List[Holder]` whose `@must_drop` Holder owns a `List[u8]`, with a policy, then `DischargeRemaining` (a regression for Step 6) |
| `run/recursive-storage/unbounded-template.buk` | a template over an unbounded `T` that stores `List[Tree[T]]`, instantiated at `i32` |
| `run/recursive-storage/bounded-template-explicit-disposal.buk` | `func Make[T](take t: T): i32 requires T: MustDrop` builds `Tree[T].Leaf(take t)` (the `Tree` of Appendix B) without creating an owner; a recursive `Consume[T]` dismantles it, taking any `Branch` apart with `IntoInner`; called with a `Handle`, whose cleanup runs once (pins section 2's fail-closed argument) |
| `run/recursive-storage/derive-bounded-head.buk` | a derived conformance on `Chain[T]` with its `T: MustDrop` permission row, used at an enum |
| `run/recursive-storage/zero-extent-box-array.buk` | `struct Pair { Items: [Box[Pair]; 0]; V: i32; }`: storage-recursive through the zero-extent edge, inhabited because `[T; 0]` always is, so no SEM417; built, read and dropped through the reclaim routine (today LLVM003 at ConsumerVerification, probe `zbox`) |
| `run/recursive-storage/escape-union.buk` | `union Chain { End, Next(Box[Chain]) }` (inhabited through `End`) |
| `run/recursive-storage/uninhabited-generic-argument.buk` | `Tree[Never]` used as a type somewhere: no SEM417 (BA12) |

### Stack model (run)

| Case | Shape and check |
| --- | --- |
| `run/recursive-storage/deep-linked-list-drop.buk` | 1,000,000-node singly linked list built by head insertion, dropped at scope end |
| `run/recursive-storage/deep-cons-list-drop.buk` | 1,000,000-node `Chain` cons list |
| `run/recursive-storage/deep-left-chain-drop.buk` | binary `Node { Value; Left: Option[Box[Node]]; Right: Option[Box[Node]] }`, 1,000,000 levels through `Left` only |
| `run/recursive-storage/deep-right-chain-drop.buk` | the same through `Right` only |
| `run/recursive-storage/deep-chain-empty-kids.buk` | 1,000,000-node chain through `Next: Option[Box[Node]]`, where every node also has `Kids: List[Node]` created with capacity 4 and left empty (an empty collection is not occupied) |
| `run/recursive-storage/deep-inactive-case.buk` | `union Node { End, Fork(Box[Node], Box[Node]), Step(Box[Node]) }`, 1,000,000 `Step` levels (only the active case's owners count) |
| `run/recursive-storage/deep-last-child-drop.buk` | 100,000-level tree whose deep child is the last `List` element at every level |
| `run/recursive-storage/bounded-non-tail-drop.buk` | caterpillar whose spine runs through the *first* child, with a leaf as the last child, 1,000 levels: bounded recursion within the model |
| `run/recursive-storage/deep-list-in-loop.buk` | each loop iteration builds a 10,000-node list; `break` and `continue` exits reclaim every list |

### Remaining-element storage (run)

| Case | Shape |
| --- | --- |
| `run/recursive-storage/list-of-list-discharge-remaining.buk` | `List[List[u8]].DischargeRemaining()` (exit 103 today) |
| `run/recursive-storage/ownedarray-of-list-discharge-remaining.buk` | `OwnedArray[List[u8]]` |
| `run/recursive-storage/smalllist-of-list-discharge-remaining.buk` | `SmallList[List[u8], 2]` |
| `run/recursive-storage/smalllist-iterator-discharge-remaining.buk` | a partially consumed SmallList iterator, discharged |
| `run/recursive-storage/smalllist-clear.buk` | the probe `slclear`: `SmallList[List[u8], 2]`, `Add`, then `Clear()` (exit 103 today) |
| `run/recursive-storage/partial-list-discharge-remaining.buk` | a List consumed past its first element (cursor > 0), then discharged: no leak. Leak detection only; the exactly-once claim is the oracle row of the same name (evidence item 2) |
| `run/recursive-storage/list-tree-discharge-remaining.buk` | `List[Tree].DischargeRemaining()` reclaims the element subtrees |
| `run/recursive-storage/add-overflow-panic.buk` | `AddReserved` past capacity on a `List[List[u8]]` under a controlled Panic: no leak. Leak detection only; the exactly-once claim is the oracle row of the same name (evidence item 2) |

### Derives (run)

`Eq` and `Ord` cells use the natural shapes with value assertions. `Hash` cells
use `@derive(Ord) enum Tag { A, B, C }` leaves (intrinsic `Eq` and `Hash`) and
no `Option` field, and assert only that hashing completes; HASH-001 owns hash
values and `Hash` for scalars, `Option` and `Result`.

| Case | Expected values |
| --- | --- |
| `run/recursive-storage/derive-option-list.buk` | `@derive(Eq, Ord) struct Node { Value: i32; Next: Option[Box[Node]]; }`, built as 3-node lists. Equal lists: `==`, and `Compare` gives `Equal`. Lists differing only at the last node: `!=`, and `Less`/`Greater` follow the values. Prefix order: `[1, 2]` is `Less` than `[1, 2, 3]`, because `None < Some` |
| `run/recursive-storage/derive-list-tree.buk` | `@derive(Eq, Ord) struct Tree { Label: i32; Children: List[Tree]; }`. Equal 3-level trees: `==` and `Equal`. Trees that differ only in the deepest node's label: `!=`, ordered by that label. Prefix order: a node with children `[x]` is `Less` than the same node with `[x, y]` |
| `run/recursive-storage/derive-mutual.buk` | mutually recursive `@derive(Eq, Ord) struct Forest { Trees: List[Tree]; }` and `@derive(Eq, Ord) struct Tree { Label: i32; Sub: Option[Box[Forest]]; }`: the same equal, deepest-difference and prefix assertions |
| `run/recursive-storage/derive-generic-option.buk` | `@derive(Eq, Ord) struct Chain[T] { Head: T; Tail: Option[Box[Chain[T]]]; }` at `i32` and at a derived struct key: lexicographic order and the prefix rule |
| `run/derive-recursive-box.buk` | Appendix B, the one explicit-union cell: `Tree[Tag]` through `Box` with `Eq`, `Hash` and `Ord`. Equal trees are `==`; differing leaves are `!=`; `Leaf < Branch` by case order; `Hash` completes on both |
| `run/recursive-storage/derive-hash-completes.buk` | `@derive(Eq, Hash, Ord) struct HTree { Label: Tag; Children: List[HTree]; }` and its mutual twin: `Hash` completes on equal and on unequal 3-level trees (HASH-001 owns value assertions) |
| `run/recursive-storage/derive-depth-150-padded.buk` | (K49b, normative) two 150-node lists of 128-byte nodes: the same equal, last-difference and 149-node prefix assertions |
| `run/recursive-storage/derive-mutual-depth-150-padded.buk` | (K49b, normative) the mutual pair nested 150 levels with a 128-byte Tree and a 120-byte Forest, and a 150-node 128-byte `HTree` chain whose `Hash` completes |
| `run/recursive-storage/derive-depth-800.buk` | (K49, small nodes, current behaviour, not normative) two 800-node `Node` lists (the `Option[Box[Node]]` shape): equal, so `==` and `Equal`. A pair differing at the last node: `!=`, and `Less` where the last value is lower. A 799-node prefix is `Less` than the 800-node list |
| `run/recursive-storage/derive-mutual-depth-800.buk` | (K49, small nodes, current behaviour, not normative) the mutual pair nested 800 levels: the same equal, last-difference and prefix assertions. An 800-node `HTree` chain: `Hash` completes |
| `run/recursive-storage/derive-depth-1000.buk` | the list cell at 1,000 levels: current behaviour above the guarantee, not the guarantee |

### Option and Result comparisons (run and fail)

| Case | Expected values |
| --- | --- |
| `run/std-kernel/option-eq-ord.buk` | `Option[i32]`: `None == None`; `None < Some(0)`; `Some(1) < Some(2)`; `Some(1) == Some(1)`; `Compare` returns `Less`, `Equal` and `Greater` as expected |
| `run/std-kernel/result-eq-ord.buk` | `Result[i32, bool]`: `Ok(5) < Err(false)` by case order; `Ok(1) < Ok(2)`; `Err(false) < Err(true)`; `Ok(5) == Ok(5)`; `Ok(5) != Err(false)` |
| `run/std-kernel/option-result-generic.buk` | a generic `func Smaller[T](left: T, right: T): bool requires T: Ord` over `Option[Key]`, `Option[Option[i32]]` and `Result[Key, i32]`, where `Key` is a derived struct |
| `run/std-kernel/option-move-only-payload.buk` | `Option[Key]` with a `@move_only` derived `Key`: comparison observes through Look and leaves both owners usable |
| `fail/std-kernel/option-without-eq.buk` | `==` on `Option[NoEq]`, where `NoEq` has no `Eq`: a located rejection at the comparison. The implementer pins the exact code: the one an unsatisfied conditional conformance gives today, for example on `Box[NoEq]` |
| `fail/std-kernel/option-hash-unavailable.buk` | `@derive(Hash)` on a struct with an `Option[i32]` field: a located rejection, because `Option` has no `Hash` yet. The implementer pins the exact code and position. It pins the documented `Hash` limit; HASH-001 flips it to a run cell |

The source-free Option and Result cell is evidence item 3 (ComparisonTests).

### AST scale (native, F#)

Six mutually recursive types form **one SCC** and derive `Eq`, with several
`Box` and `List` edges each and no `Option`. The dense component is what
stresses the path-enumerating walkers of Step 5. One construction:

```buk
@derive(Eq) union Expr { Name(u32), Call(Box[Expr], List[Expr]), Lambda(List[Pattern], Box[Block]), Typed(Box[Expr], Box[Type]) }
@derive(Eq) union Stmt { Let(Pattern, Expr), Do(Expr), Nested(Block) }
@derive(Eq) union Decl { Func(u32, List[Pattern], Type, Block), Alias(u32, Type) }
@derive(Eq) union Type { Named(u32), Apply(Box[Type], List[Type]), Fn(List[Type], Box[Type]), Typeof(Box[Expr]) }
@derive(Eq) union Pattern { Bind(u32), Tuple(List[Pattern]), Annot(Box[Pattern], Box[Type]), Guard(Box[Expr]) }
@derive(Eq) struct Block { Stmts: List[Stmt]; Decls: List[Decl]; Result: Box[Expr]; }
```

The back edges `Type.Typeof(Box[Expr])` and `Pattern.Guard(Box[Expr])` put
`Type` and `Pattern` in the component of `Expr`, `Stmt`, `Decl` and `Block`;
without them the SCCs would be {Expr, Stmt, Decl, Block}, {Type} and
{Pattern}. The test asserts one component: the IR holds exactly one
`buk_reclaim_recursive_` routine.

An F# test in an existing native test file (`BackendTests.fs`, for example)
does the following:
- builds the program and runs it: it constructs two equal ASTs and one unequal
  AST, compares them and drops them, and must exit 42;
- asserts a compile wall time under 120 s;
- asserts that the `mir-work` the query statistics report is at most twice the
  value measured when the slice lands, recorded in the test.

### Rejections (fail)

| Case | Expectation |
| --- | --- |
| `fail/recursive-storage/inline-array.buk` | `struct Node { Items: [Node; 2]; }`: SEM044 at the declaration |
| `fail/recursive-storage/inline-smalllist.buk` | `struct Node { Items: SmallList[Node, 2]; }`: SEM044 |
| `fail/recursive-storage/inline-zero-extent-array.buk` | `struct Node { Items: [Node; 0]; V: i32; }`: SEM044 (a zero extent counts as an edge; today an infrastructure HIR012, probe `zarr`) |
| `fail/recursive-storage/inline-zero-extent-smalllist.buk` | `struct Node { Items: SmallList[Node, 0]; V: i32; }`: SEM044 (today SEM150, probe `zsl`) |
| `fail/recursive-storage/inline-dependent-extent.buk` | `struct Node[const N: usize] { Items: [Node[N]; N]; }`: SEM044 (a dependent extent counts as an edge) |
| `fail/recursive-storage/inline-opaque.buk` | `opaque Bad: Node;` with `struct Node { B: Bad; }`: SEM044 |
| `fail/recursive-storage/inline-mutual-field.buk` | `A { B: B }`, `B { A: Option[A] }`: SEM044 at both, and no report at a type `C { A: A }` that only reaches them |
| `fail/recursive-storage/no-finite-value-box.buk` | `struct Node { Next: Box[Node]; }`: SEM417 |
| `fail/recursive-storage/no-finite-value-array.buk` | `struct Pair { Items: [Box[Pair]; 2]; }`: SEM417 |
| `fail/recursive-storage/no-finite-value-generic.buk` | `struct Stream[T] { Head: T; Tail: Box[Stream[T]]; }`: SEM417 at the declaration |
| `fail/recursive-storage/no-finite-value-wrapper.buk` | `struct Wrap[T] { V: T; }` and `struct Node { Next: Wrap[Box[Node]]; }`: SEM417 at `Node` |
| `fail/recursive-storage/no-finite-value-mutual.buk` | `A { B: Box[B] }`, `B { A: Box[A] }`: one SEM417, at `A`, the first member by offset |
| `fail/recursive-storage/obligation-field.buk` | a `@must_drop` Handle field in a `Node` with `Option[Box[Node]]`: SEM150 at `Node`, naming the field |
| `fail/recursive-storage/obligation-shared-field.buk` | `Node { Label: Shared[i32]; Kids: List[Node] }`: SEM150 |
| ~~`fail/recursive-storage/obligation-callable-field.buk`~~, ~~`obligation-copy-callable-field.buk`~~ | deleted by K46 (a callable is no root); the run cells `callable-field-node` and `owned-callable-field-node` replace them, and `closure-boundary-node-field`, `-case-payload` and `-list-element` pinned SEM321 for an ownership-bearing environment stored in a node (run cells since the ERA1 merge of CALLABLE-ENV-DROP-001, which reclaims that environment) |
| `fail/recursive-storage/obligation-list-of-resource.buk` | `Node { Files: List[Handle]; Kids: List[Node] }`: SEM150 (through a storage payload outside the cycle) |
| `fail/recursive-storage/obligation-concrete-application.buk` | generic `Tree[T]`, with a concrete `Tree[Handle]` field in another type: SEM150 at that type syntax |
| `fail/recursive-storage/obligation-inherited-application.buk` | `Wrapper[T] { T2: Tree[T] }` used as `Wrapper[Handle]`: SEM150 at the `Wrapper[Handle]` syntax |
| `fail/recursive-storage/obligation-inferred-application.buk` | a `Tree[Handle]` reached only through an inferred binding: SEM150 at that binding |
| `fail/recursive-storage/obligation-two-requests.buk` | `Tree[Handle]` requested at two syntaxes in two modules: two SEM150s, ordered by package source path (the order itself is pinned by ModulePackageTests) |
| `fail/recursive-storage/obligation-template-container.buk` | `func F[T](take v: T) requires T: MustDrop` that names `List[Tree[T]]`, then `List[Wrapper[T]]`, `List[Box[Tree[T]]]`, `OwnedArray[Tree[T]]` and `SmallList[Tree[T], 2]`: one SEM150 at each |
| `fail/recursive-storage/obligation-template-box-create.buk` | `Box[Tree[T]].Create(...)` in that template: SEM150 at the construction |
| `fail/recursive-storage/bounded-template-capture.buk` | in `func F[T](take t: T) requires T: MustDrop`, a closure that takes a `Tree[T]` and is then dropped without being called: a located rejection at the capture or the drop, never LLVM003. The implementer pins the exact code (section 2) |
| `fail/recursive-storage/bounded-template-async-frame.buk` | a bounded async template that holds a `Tree[T]` local across `await` with no explicit disposal on the cancellation path: SEM150 at the await (K42), never LLVM003 |
| `fail/recursive-storage/precedence-inline-obligation.buk` | an inline-recursive SCC that also holds a Handle: SEM044 only |
| `fail/recursive-storage/precedence-obligation-uninhabited.buk` | `struct Node { H: Handle; Next: Box[Node]; }`: SEM150 and SEM417 |
| `fail/recursive-storage/growing-through-box.buk` | `Chain[T] { Next: Option[Box[Chain[Holder[T]]]] }`: SEM080 (pins today's behavior) |
| `fail/recursive-storage/growing-mutual.buk` | `A[T] { Next: Option[Box[B[Holder[T]]]] }`, `B[T] { Next: Option[Box[A[T]]] }`, instantiated: SEM080 (hangs today) |
| `fail/recursive-storage/growing-mutual-template-only.buk` | the same, never instantiated: SEM080 (hangs today) |
| `fail/recursive-storage/growing-mutual-inline.buk` | the inline form: SEM080 at the growing application, plus SEM044 if the inline cycle is also reported, as `fail/generics/recursion-growing-type-field.buk` reports both. The implementer pins the exact set |
| `fail/derive-growing-recipe.buk` | unchanged: SEM080 |

Cells added during implementation (the completion matrix gives each one's
state): the K42 cells `bounded-template-async-frame-instantiated`,
`-async-local`, `-async-argument`, `-async-operand`, `-async-let`,
`bounded-template-await-for`, `bounded-conformance-async-frame` and the run twin
`bounded-template-async-consumed`; the K46 cells listed above and
`closure-boundary-mustdrop-template`, `-mustdrop-capture` and
`-erased-argument`; the review cells `obligation-weak-field`,
`obligation-erased-field`, `allocator-member`,
`obligation-generic-wrapper-once`, `obligation-template-own-member`,
`modules-obligation-two-requests` (a package case), `dense-scc-stable-owner`
and `deep-stable-source-loan`; and the PR69 A11 successors
`generic-wrapper-cycle` and `recursive-template-applications`.

Three old cases under `fail/borrow-precision/` are retired:
- `recursive-box-storage` becomes `no-finite-value-box`;
- `recursive-array-box-storage` becomes `no-finite-value-array`, with its
  inhabited twin `array-of-option-box`;
- `recursive-list-storage` becomes `tree-list-children`.

### Message texts (F#)

One F# assertion in `SemanticFoundationTests.fs` checks the message text of
SEM044, SEM150 and SEM417:
- SEM044 names the inline member;
- SEM150 names the member and the root;
- SEM417 names the cycle members.

Corpus headers check only the code and position.

## Evidence plan

1. **Corpus.** The matrix above, run with `test -Filter` on the new
   directories, then with `test -Affected`.
2. **Exactly-once native oracles** in `tests/Buk.Tests/RuntimeCancellationTests.fs`.
   This is an existing file, so no test-affinity rule is needed. Allocation
   tags and the 32-entry table limit the shapes to small instances.
   - **Theory "recursive storage reclaims every allocation exactly once".**
     - Shapes: linked list, tree with List children, mutual forest, generic
       tree.
     - Exits: normal, typed failure part-way through construction, controlled
       Panic part-way, `break` and `continue`.
     - Each row asserts one free per tag, `duplicate_frees() == 0` and
       `allocation_errors() == 0`.
   - **Rows for the cut's callers**, each naming its exit source:
     - Box allocation failure with a recursive payload: the oracle returns null
       at its 32-entry limit, and the payload subtree is freed once;
     - OwnedArray partial initialization: backing allocation failure, and an
       initializer that panics part-way, so the subtrees already built are
       freed once (an initializer cannot fail: it admits no `try`, SEM127);
     - the last `Shared[Tree]` release;
     - a closure environment that takes a Tree and is then dropped:
       dependency(CALLABLE-ENV-DROP-001) under K39 and K46, never claimed as
       passed;
     - an async frame holding a recursive value across `await`, both on normal
       completion and on typed failure;
     - `Replace` on a recursive field, and `MutView.Set` through `GetMut()` on
       a Box payload (OD2): each old subtree freed once.
   - **RS7 rows** (corpus twins detect leaks only, because corpus cases use the
     real allocator):
     - `partial-list-discharge-remaining`: a reserved List consumed past its
       first element (cursor > 0), then discharged; only the live elements'
       storage is freed, each exactly once;
     - `add-overflow-panic`: `AddReserved` past capacity on a
       `List[List[u8]]` under a controlled Panic; the payload's storage is
       freed exactly once.
   - **Cancellation.** A case in the style of "cancellation reclaims
     resource-bearing list owners": a recursive owner live in a cancelled
     runtime scope is reclaimed once.
   - **Deep counting oracle.** A new constant beside `allocationOracle`:
     - It provides 96 MiB of static bump backing, a 16-byte-slot liveness
       bitmap (about 768 KiB), and counters for allocations, frees, unknown
       frees and double frees.
     - **N = 1,000,000** for the linked list (48-byte allocations, about
       46 MiB) and the left chain (80-byte allocations, about 76 MiB).
     - Each must end with frees == allocations and no unknown or double frees.
     - Lists in oracle tests reserve their capacity up front (trap 10).
3. **Source-free** (`tests/Buk.Tests/ComparisonTests.fs`, beside "fieldless
   derived Eq Hash and Ord execute with producer source deleted"):
   - **Generic producer.** It exports `Chain[T]`, derived `Eq`, `Hash` and
     `Ord`, and a generic builder. The consumer deletes the producer source,
     then instantiates `Chain[Tag]`, compares, hashes and drops. It must exit
     42 in both paths, with the deep oracle balanced.
   - **Two-package value crossing.** A non-generic producer function returns a
     `Tree` that the consumer drops. The consumer builds a `Tree` that a
     producer function consumes. Both units' routines must agree.
   - **Rejection.** In a third cell, a consumer's `Tree[Handle]` is SEM150 at
     the consumer's syntax.
   - **Option and Result.** In a fourth cell, a source-free consumer of
     Std.Kernel compares `Option[i32]`, `Option[Key]` and `Result[i32, bool]`
     with `==` and `Compare` (`None < Some`, `Ok < Err`), with the producer
     source of `Key` deleted. It pins the projection of derived conformances on
     Kernel-declared heads.
4. **GR1 guard** (`tests/Buk.Tests/CapsuleDispatchTests.fs`, which already owns
   the growing-instantiation tests).
   - **What it compiles.** P10 in the Box form and the inline form, each both
     template-only and instantiated.
   - **The guard.** The test compiles in a child `bukc` process and kills it at
     a wall-clock limit of 30–60 s, failing the test. There is no in-process
     option: `WaitAsync` on an in-process build only stops waiting while the
     build thread keeps running, and `grow-noinst` reached about 12 GB in 40 s,
     which would exhaust the shared xUnit host instead of failing one test.
   - **Expected result:** SEM080.
   - **A source-free variant:** the growing templates are imported from a
     deleted-source producer.
   - Keep the corpus files too.
5. **Backend unit tests** in `BackendTests.fs`:
   - the IR has one `buk_reclaim_recursive_` function per component per module
     (count them in a two-component program), and its names are stable across
     two compilations;
   - an inline-only cycle forced into `cleanupPlan` is "LLVM003 inline recursive
     cleanup graph";
   - a forced blocked component that reaches a cut is "LLVM003
     obligation-carrying recursive cleanup graph", with no emission-budget
     exhaustion;
   - depth admission weighs a component by its longest inline path.
6. **Semantic unit tests** in `SemanticFoundationTests.fs`:
   - the two inhabitation fixed points: mutual cases, union escapes, `List`
     escapes, the `Wrap` substitution, and the `Never` field;
   - the message texts above.
7. **Thread crossing** (`ThreadCrossingTests.fs`): the uninhabited Node is now
   SEM417, and an inhabited recursive Node crosses into `Spawn` and runs.
8. **Borrow matrix.** No borrow-matrix rows are added: no borrow rule changes,
   and the matrix's SEM150 marks concern non-recursive shapes that the ERA1
   integration retires (landing with PR69).
9. **Ledgers and evidence claims.** Every new evidence ID needs one
   `evidenceClaims` entry in the S3 attestation, with exact TRX test names.
   - Corpus entries use the shard theory names the S3 TRX reports
     (`Buk.Tests.CorpusTests<n>.corpus case(path: "<relative path>")`). Read
     them from that run; never guess the shard.
   - F# entries use the theory names, including their InlineData values.

   | Evidence ID | Tests |
   | --- | --- |
   | `RECURSIVESTORAGE001.admitted-shapes-corpus` | admitted shapes, boundary twins and stack-model corpus cases |
   | `RECURSIVESTORAGE001.rejections-corpus` | the fail cases, and the message-text test |
   | `RECURSIVESTORAGE001.exactly-once-exits-windows` | the exactly-once theory, the cut-caller rows, the RS7 oracle rows and the cancellation case |
   | `RECURSIVESTORAGE001.deep-constant-stack-windows` | the deep counting oracle and the deep corpus cases |
   | `RECURSIVESTORAGE001.source-free-derived-windows` | the four ComparisonTests cells |
   | `RECURSIVESTORAGE001.remaining-storage-corpus` | the RS7 corpus cells, including the two leak-only twins of the RS7 oracle rows |
   | `RECURSIVESTORAGE001.mutual-growth-sem080-windows` | the CapsuleDispatchTests guard test |
   | `RECURSIVESTORAGE001.ast-scale-native` | the AST-scale test |
   | `RECURSIVESTORAGE001.derive-depth-native` | the derive cells |
   | `RECURSIVESTORAGE001.option-result-compare-corpus` | the Option and Result comparison cells, including the `Hash`-limit fail cell, bound to the `std.kernel` row of `status/stdlib-capabilities.json` |
   | `RECURSIVESTORAGE001.classification-fixed-points` | the SemanticFoundationTests fixed-point and member-only cycle tests, and the two ThreadCrossingTests cases (added at implementation) |
   | `RECURSIVESTORAGE001.reclaim-routines-backend` | the BackendTests routine-count, forged-plan and emission-limit tests (added at implementation) |

   Plus one `state:implemented` claim for the new `lang.recursive-storage` row.
10. **Performance.**
   - The SCC pass is O(V+E) and replaces a topological sort.
   - MIR work does not change, except where Step 5 lowers it, so the mir-work
     numeric policy does not move.
   - Report the native size of `bsum` before and after; no change is expected,
     because bsum has no recursive types.

## Documents and ledgers to update

Normative text only: no ticket IDs or dates in `language/`.

- **`language/types.md`:** a new "Recursive types" section covering:
  - storage and inline edges, zero, dependent and opaque extents;
  - membership;
  - the legal shapes;
  - the obligation-free rule;
  - the finite-value rule;
  - SEM044, SEM150 and SEM417, and their precedence;
  - generic recursion and GR1.
- **`language/ownership.md`:**
  - The StorageReclaim of recursive owners (section 4): exactly once; no code
    and no obligations; order unspecified; linear cost.
  - At line 234, replace "StorageReclaim never recursively destroys or
    discharges elements." with "StorageReclaim never performs semantic
    discharge or resource cleanup of elements; reclaiming the backing of nested
    and recursive owned storage is storage reclaim, not element destruction."
- **`language/iteration.md`:** at line 192, replace "or hidden recursive element
  destruction is introduced" with "or hidden recursive semantic discharge or
  resource cleanup of elements is introduced; storage reclaim of nested and
  recursive owned backing still applies".
- **`language/memory-allocation.md`:**
  - the stack model of section 4, beside the call-stack paragraph;
  - the explicit-teardown idiom;
  - the derived-comparison depth N of section 7;
  - the linear reclaim cost even for grouped backing.
- **`language/arrays.md`:** one sentence saying that inline recursion through
  `[T; N]` or `SmallList[T, N]`, of any extent including zero, has no finite
  size. The sentence
  "StorageReclaim releases only backing bytes" stays.
- **`language/derivation.md`:** recursive derives, covering least-fixed-point
  requirement synthesis, the structural recursion depth N, and leaves without
  `Option`.
- **`language/generics-interfaces.md`:**
  - After "Generic structs and unions are not restricted: … the ones checked."
    (around lines 87–89), add: "One exception: a concrete application of a
    storage-recursive template whose cycle carries a cleanup obligation is
    rejected at the syntax that requests it (SEM150). No admitted reclaim plan
    exists for it, just as GR1's SEM080 rejects an application without a finite
    instantiation."
  - The MustDrop-permitted template rule of section 2.
  - GR1 covering type applications and mutual growth.
- **`language/constitution.md`:** **no change.** Section 4 explains why the
  inline sentence still holds.
- **`std/package-architecture.md`:** the Kernel tier lists the derived
  `Eq` and `Ord` conformances of `Option` and `Result` next to those of `Box`
  and `List`.
- **`std/foundation-api.md`:** show `@derive(Eq, Ord)` on `Option` and `Result`,
  and say that `Hash` comes with HASH-001.
- **`status/stdlib-capabilities.json`:** the `std.kernel` row gains
  `RECURSIVESTORAGE001.option-result-compare-corpus`.
- **`std/memory-storage.md`:**
  - StorageReclaim reclaims nested and recursive owned backing, at linear cost,
    including grouped backing;
  - the remaining-element storage rule (RS7).
- **`compiler/abi-layout.md`:** at line 17, replace "It rejects recursive
  shapes" with "It rejects recursive unsized (inline) shapes". Also describe the
  cleanup plan's components and blocked components.
- **`compiler/mir.md`:** the StorageReclaim paragraph covers recursive owners
  through per-component routines.
- **`compiler/llvm-backend.md`:** the reclaim routines, the cut, the routine
  cache and the blocked-component LLVM003.
- **`compiler/diagnostics.md`:** section 8's table.
- **`status/language-capabilities.json`:**
  - **New row `lang.recursive-storage`:**
    - state `implemented`, phase 2, owner `Buk.Semantics.Binding`;
    - dependsOn `lang.storage-reclaim-system-allocation`,
      `lang.generics-static-interfaces` and `lang.mustdrop-use-static-cleanup`;
    - the evidence IDs above;
    - blockers:
      - "RECURSIVE-RESOURCE-001: obligation-carrying recursive storage is SEM150";
      - "RECURSIVE-TRAVERSAL-001: derived Eq/Hash/Ord recurse to depth N = 150 for nodes up to 128 bytes (K49b); no iterative traversal surface";
      - "non-tail reclaim uses bounded native recursion (RS4)".
  - **Recursive derive evidence:** add it to `lang.compiler-known-derive`, the
    row that DERIVE-001's documents list names, if that row exists after the
    ERA1 integration. Otherwise bind it to `lang.recursive-storage` only, and
    say so in the completion matrix. In that case the completion matrix also
    records, for the owner, that DERIVE-001's promised
    `lang.compiler-known-derive` ledger row is still missing (at design time it
    existed neither on main nor on the integration); this slice does not create
    it.
  - **`lang.storage-reclaim-system-allocation`:** gains
    `RECURSIVESTORAGE001.remaining-storage-corpus`.
- **`status/compiler-architecture.json`:** the new `Buk.Base` SCC module, and
  any other new file.
- **`development/decision-log.md`:**
  - the BP-NESTED-STORAGE and BF-G10R2 rows get a note that RS1 and RS2
    supersede them;
  - the RS rows' final status after implementation.
- **[DERIVE-001](DERIVE-001.md):** a note that its recursive acceptance is
  delivered here.
- **`CONTEXT.md`:** the lane C row, if the coordinator queues this slice there.

## Flagship use

The coordinator acknowledged P3 in principle (8 October 2026):
1. Check `dogfood/bsum`, `dogfood/Rift` and `dogfood/Weave` for a natural
   recursive structure, for example a tree of sections, nested scopes or an
   expression AST.
2. If one is natural, adopt it: convert it to recursive owned storage, with
   derived `Eq`/`Ord` where they apply.
3. Otherwise the waiver "no natural use in flagship/dogfood" stands. Record it
   in the completion matrix with what was checked: each program, and the
   candidate structures considered.

bsum's summaries are flat today.

## Non-goals and follow-ups

- **Obligation-carrying recursion.** Resources, `@cleanup` types, Shared
  claims, callables (Copy included), fallible `Finish` and MustDrop-permitted payloads inside
  recursive storage. Owner: [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md)
  (NEW).
- **Iterative traversal and constant-stack derived comparison.** The iterative
  traversal surface, constant-stack derived comparison of list spines, and the
  `for item in outer.IntoIter()` SEM164 finding. Owner:
  [RECURSIVE-TRAVERSAL-001](RECURSIVE-TRAVERSAL-001.md) (NEW).
- **`Hash` for scalars, `Option` and `Result`, and hash value assertions.**
  Owner: HASH-001. `Eq` and `Ord` for `Option` and `Result` are in scope
  (section 10).
- **Constant-stack reclaim of non-tail shapes**, by pointer reversal. The
  contract allows it as an implementation improvement; not filed.
- **A mixed Arena/System cell** waits for ARENA-001. The Scratch cells cover
  grouped providers until then.
- **`explain storage` reporting of recursive plans.** `explain` is not
  connected for source packages (SVC007).

## Appendix A: probe findings (8 October 2026, integration head 21136a26)

SEM150 was disabled locally to probe the phases behind it; nothing was
committed. Design review round 1 added the probes `mdstore`, `slclear`, `reach`,
`opq`, `r5`, `grow-noinst` (s2), and `listconn2` and `closurefield` (s1).
Round 2 added `zarr`, `zsl`, `zbox` and `cbcopy` (s2).

**Pre-existing defects** (none recursion-specific unless stated):

- **R1** (MIR043, A16):
  `union Chain { Nil, Cons(i32, Box[i32]) } func Length(chain: Chain): i32 { return match chain { .Nil => 0, .Cons(_, rest) => 1, }; }`
  gives "internal compiler error: MIR043 storage ownership differs across
  control-flow join". `.Cons(_, _)` passes, and so does
  `if chain is .Cons(_, rest)`.
- **R2** (MIR043): R1 with a `Holder { Item: Box[i32] }` payload.
- **R3** (MIR043): `@derive(Eq) union U { A(i32), B(Box[i32]) }` compared with
  `==` fails at build. The struct form runs 42.
- **R4** (MIR046):
  `list.Add(take Leaf { Value: 10, Children: try List[i32].Create(0) }) catch { _ => trap, }`
  gives "owned invoke result lacks an immediate disposition".
- **R5** (HIR054, A21): with the non-recursive
  `struct Leaf { Value: i32; } struct Node { Value: i32; Next: Option[Box[Leaf]]; }`,
  the body `if node.Next is .Some(b) { let inner = b.IntoInner(); return inner.Value; }`
  in `Pop(take node: Node)` gives "infrastructure: HIR054 invalid
  Box.IntoInner". The move-then-match idiom runs 42. *Corrected by A21
  (coordinator-approved):* `is .Some(b)` on a field of a taken struct binds a
  BA10 field alias, so `b.IntoInner()` is now SEM207 "Box.IntoInner cannot
  take a Box through a view" instead of HIR054. The moving spelling is
  `if node.Next is .Some(take b)`, or a field transfer followed by a match.
- **R6** (traversal):
  - `if node.Next is .Some(b) { found = .Some(b.Get()); }` with `found`
    declared outside gives SEM202, because the view borrows the binding;
  - `cursor.Next is .Some(next)` with `cursor: View[Node]` gives SEM206
    "non-Copy View field cannot bind an owning pattern";
  - `let next = cursor.Next;` gives SEM206.
- **R7** (leak): a one-element `List[List[u8]]`, then `DischargeRemaining()`,
  exits 103. Without the call it exits 42.
- **R8** (SEM019): passing a `MutView[Node]` from `b.GetMut()` to
  `change node: Node` gives "expected 'Node', found 'MutView[Node]'".
- **R9** (leak): probe `slclear`, a `SmallList[List[u8], 2]` with `Add` then
  `Clear()`, exits 103. The `MirListAddReserved` overflow edge skips
  storage-bearing payloads when the dispatch word is 0 (reading of
  `LlvmTerminators`).
- **R10** (A20): a struct field initializer whose closure takes ownership of a
  `List` with a policy gives exit 103. The coordinator reproduced it on main.
  It builds `struct Holder { W: Work; Id: i32; }`, with
  `type Work = func take(): i32`, as `Holder { W: [take items] || Consume(take items), … }`.
  The direct `let f: Work = …` is SEM321.
- **R11** (MIR043, A16): with P17's Kernel, the non-recursive
  `@derive(Eq, Ord) struct Node { V: i32; Next: Option[Box[Leaf]]; }` compared
  with `==` is the same internal MIR043 at build, because the derived `Option`
  `Eq` binds a `Box` payload from a borrowed scrutinee.

**Phase probes** (SEM150 disabled unless stated):

- **P1.** These pass HIR, MIR and borrow verification, and all stop at
  `ConsumerVerification` "LLVM003 recursive value cleanup graph":
  - a linked list;
  - a List tree;
  - a mutual forest;
  - generic `Tree[T]`;
  - a view-carrying Node;
  - Look recursion with `is` and `b.Get()`.
- **P5.** Recursive Look traversal
  (`if node.Next is .Some(b) { return node.Value + Sum(b.Get()); }`) reaches
  only LLVM003.
- **P8.** `Chain[T] { Next: Option[Box[Chain[Holder[T]]]] }` is SEM080
  "generic application has expanding recursive value layout".
- **P9.** `Node { Value: i32; Next: Option[Shared[Node]]; }` is admitted today.
- **P10.** `struct Holder[T] { V: T; } struct A[T] { Value: T; Next: Option[Box[B[Holder[T]]]]; } struct B[T] { Value: T; Next: Option[Box[A[T]]]; }`
  hangs past 120 s and grows past 1 GB. This happens with SEM150 on, in the
  inline variant, and without any instantiation (`grow-noinst`, about 12 GB at
  40 s).
- **P11.** `[Node; 2]` and `SmallList[Node, 2]` inside `Node` report SEM150,
  not SEM044.
- **P12.** In the IR of nested derived `Eq`/`Ord`/`Hash` over `Box` and `List`
  (probe `frames`, default profile), derived methods take aggregate operands by
  value. Each frame allocates a local copy of both operands, so stack use per
  level grows with node size.
- **P13** (SEM150 on). `struct App { Count: i32; Root: Tree; }` gets SEM150 today:
  `typesReachingCycles` returns types that reach a cycle (`reach`). A local
  `opaque Kids[T]: List[T]` is reported at its own declaration through the
  copied template origin (`opq`).
- **P14.** A bounded template can create and dismantle a `Box[Wrap[T]]`
  (`bounded-box`, with the SEM166 `let` aside). Box-of-bounded-payload rules
  therefore do not cover payloads that only contain `T`. This is why section 2
  adds the owner-construction rule.
- **P15.** Std.Kernel declares `Eq`, `Hash` and `Ord` only for scalars
  (`Eq`/`Ord`), `Box` and `List`; `Option` and `Result` have none today, which
  section 10 fixes. A `@derive(Eq, Hash, Ord)` enum conflicts with its intrinsic
  `Eq`/`Hash` (SEM384 at the user), so only `@derive(Ord)` is used on enums.
- **P16.** `explain storage|ownership` on a source package is infrastructure
  SVC007.
- **P17.** A copy of Std.Kernel with `@derive(Eq, Ord)` on `Option` and `Result`
  builds. A consumer that compares `Option[i32]` (`None < Some`), `Result[i32,
  bool]` (`Ok < Err`) and `Option[Key]` with a derived `Key` runs 42.
- **P18** (today's binary, design review round 2). Zero extents already count as edges in every existing
  owner (the HIR and MIR value-cycle verifiers, the `LayoutPlan` layout
  dependencies and `cleanupChildren`):
  - `struct Node { Items: [Node; 0]; V: i32; }` is infrastructure "HIR012
    cyclic type definition" (`zarr`);
  - `SmallList[Node, 0]` is SEM150 (`zsl`);
  - `[Box[Pair]; 0]` reaches LLVM003 at ConsumerVerification (`zbox`).

  Section 1 therefore counts a zero extent as an edge. Callable fields are
  plain value types in the binder and in codegen (`cbcopy`).

## Appendix B: restored derive-recursive-box

This file existed on the integration branch before the PR70 remainder removed
it. It is extended here to exercise `Hash`:

```buk
// corpus: run
// deps: Std.Kernel
// expect-exit: 42
// RECURSIVE-STORAGE-001 (restores the DERIVE-001 recursive cell): a generic
// tree through Box derives Eq, Hash and Ord by the least fixed point (T: Eq).
module Main;
import Std.Kernel.{Eq, Hash, HashState, Ord, Ordering};

@derive(Ord)
enum Tag { A, B }

@derive(Eq, Hash, Ord)
union Tree[T] { Leaf(T), Branch(Box[Tree[T]]) }

export func Main(in storage: Allocator): i32
{
    let leaf: Tree[Tag] = .Leaf(Tag.B);
    let left: Tree[Tag] = .Branch(Box[Tree[Tag]].Create(.Leaf(Tag.A)) catch { _ => trap, });
    let same: Tree[Tag] = .Branch(Box[Tree[Tag]].Create(.Leaf(Tag.A)) catch { _ => trap, });
    let right: Tree[Tag] = .Branch(Box[Tree[Tag]].Create(.Leaf(Tag.B)) catch { _ => trap, });
    if left != same or not (left < right) or not (leaf < left) { return 1; }
    if left.Compare(same) != Ordering.Equal { return 2; }
    _ = left.Hash(HashState.Seed(7));
    _ = right.Hash(HashState.Seed(7));
    return 42;
}
```
