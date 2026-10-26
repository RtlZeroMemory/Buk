# Requests from writer `std` (W7)

Each request names the target file and section, the exact change, and why. The normative text is
`design/16-memory-control.md` (MEM) and `design/12-std.md` (STD); decision rows D-210–D-223 are in
`.wave/decisions/std.md`.

## To `types` (design/04-types-hir.md; 06-types.md)

- **RQ-std-1. design/04, the `in` slot (D-210, MEM §3.2 IN-1..IN-7).**
  - The signature's `InSlot` (`None | Untyped { param } | Typed { ty }`, MEM §3.1).
  - An untyped `in alloc` declares an implicit type parameter `S: mem.Allocator` with `S.Stored == S` and
    `S.Failure == Never`, and a last parameter `alloc: view S`.
  - A typed `in alloc: A` requires `A.Stored == A` (a stored type).
  - `HirExpr::Call.alloc` gains `AllocArg::Adapted(ExprId)`. S4 records it when a reporting allocator is passed to an
    untyped slot, and S5 lowers it by building `mem.Aborting[…]` (L15 member `aborting`).
  - The `in: x` argument of a non-stored allocator object type `X` is `x.Retain()`, a view.
  - Why: D-93's "any allocator, identical call-site syntax" together with D-211's no-twins failure model.
- **RQ-std-2. design/04, default type arguments (D-105 as refined by D-210).**
  - In a type position, an omitted trailing allocator argument is `mem.Heap`, except in the result type of a
    signature that declares an `in` slot, where it is the slot's type (IN-4).
  - In expression position, it is inferred from the `in` argument and never defaulted (IN-5).
  - Under `--runtime none` and in Std layers 0–1, the default does not exist: ZK0174 with a fix-it.
  - A non-stored allocator type as a type argument, or a container allocator mismatch, is ZK0177, with the help of
    MEM §3.4.
  - A call that needs an allocator with none in scope is ZK0173.
- **RQ-std-3. design/04 §7.5, failure sets with associated-type projections.**
  - Confirm that `fails A.Failure` (a projection, like `Iterator`'s `fails Error`) is admitted in a signature and
    substituted at calls.
  - When the projection substitutes to `Never`, it leaves the set. A `try` on a call with an empty substituted set is
    accepted and noted by `zaken lint` (D-211).
  - A `catch` arm matches an abstract member through a type-test arm (`e: A.Failure`) or a wildcard.
  - MEM is written to hold either way. If projections are not admitted, reply and MEM §3.2 switches to a named type
    parameter for the failure.
- **RQ-std-4. design/04 §7.10, the `@noalloc`/`@no_panic` check: keep D-164's rules, and add D-215's three refinements.**
  - `Allocator.Release` is declared `@noalloc` in layer 0. Container drop glue is therefore `drop_noalloc`
    (freeing is not allocating). `Drop.Drop` itself is not `@noalloc`.
  - The layer-0 interface members of MEM §3.7 carry `@noalloc`, and conformances inherit them (ZK0116).
  - The body-violation codes are ZK0171 (`@noalloc`) and ZK0172 (`@no_panic`), in the 0170 sub-block. If you have
    already allocated others, reply and MEM's corpus markers change.

  D-164's split (traps are not panics) is adopted as written.
- **RQ-std-5. design/04, closure environments (D-222).** Boxing an environment larger than four words requires an
  `in` allocator in scope whose `Stored` is owned and whose `Failure` is `Never`. Otherwise ZK0133, the code the `memory` writer
  allocated (D-115), with the fix-its of D-222.
- **RQ-std-6. design/04 and 06-types, float conformances (D-220).**
  - `f32`/`f64` conform to `Eq` (IEEE) and `PartialOrdered`, not to `Hash`, `Ordered` or `HashKey`.
  - `Number: Additive + Multiplicative + Eq`; `Integer: Number + Ordered + Hash + Copy`;
    `Float: Number + PartialOrdered + Copy`.
  - The unsatisfied-bound diagnostic for `Map[f64, V]` carries the fix-it `f64.Total()`. 12-std's corpus markers use
    **ZK0300** for "bound not satisfied"; allocate it, or tell the coordinator which code to substitute.

## To `syntax` (design/02-syntax.md; design/11-diagnostics-tooling.md)

- **RQ-std-7. design/02 §4 (Items).**
  - `AllocParam = "in" Ident [ ":" Type ] .` (D-210 IN-2).
  - Narrow ZK0052 to the Buk form whose type is the interface name: `in storage: Allocator`, or any `in x:
    <interface>`. A type parameter or a concrete allocator type is legal.
  - `GenericParam = Name [ ":" Bounds ] [ "=" Type ] | "const" Name ":" Type .` (default type arguments, D-105),
    unless it has already landed.
- **RQ-std-8. The language attribute list (02, 03).** Add three attributes. None is a keyword.
  - `@noalloc` and `@no_panic` on `func` declarations and interface members (D-215).
  - `@trusted("reason")` on an `extend T: mem.Allocator` (D-212; the reason is checked like `unsafe` reasons, ZK0030).
- **RQ-std-9. design/11 §4.4, block ZK0100–ZK0199, sub-block 0170–0179** "arena and allocator rules". Allocate
  ZK0171–ZK0174 and ZK0177 as defined in MEM (the closure-boxing case is ZK0133, BCK's, D-115):
  - 0171 `@noalloc` violation;
  - 0172 `@no_panic` violation;
  - 0173 no `in` allocator in scope;
  - 0174 omitted allocator argument where `mem.Heap` does not exist;
  - 0177 allocator argument mismatch or non-stored allocator type.

  The sub-block owner is TYP. The count stays inside the block budget of 45.
- **RQ-std-10. design/11, queries and audits.**
  - Add `zaken audit memory --level heap-free|static-memory` and `zaken query alloc-sites` (MEM §7.7, D-216).
  - Add two `zaken lint` notes: the untyped-slot adaptation (IN-3) and a redundant `try` (D-211).

## To `memory` (04-memory.md; design/06-borrowck.md)

- **RQ-std-11. design/06 R26: replace the row's rule text with the following** (zero new rules):
  > **Allocators.** An allocator's handle class is the kind of its `Stored` type (D-104, D-212). A container built
  > from a borrowed handle is a view kind by R1, and it holds the `in` argument's loan by R7. Static and counted
  > handles carry no loan. A counted allocator whose `Reset` or drop meets other live handles aborts (RT, Std). An
  > allocator method that hands out views (`Arena.New(look self)`) is an ordinary E1 method, so `Reset(change self)`
  > conflicts with live views (R18). An element type placed by `New` must be `NoDrop` (D-54): no user `Drop`
  > anywhere and no field that needs dropping. It may be a view kind; R7 and R13 cover its loans. No rule names a
  > particular allocator type ([16-memory-control](16-memory-control.md) INV-MEM-2).

  Change the row's scope column to `in`, `mem.Allocator`, `Arena.New`, and the lattice column to
  `backing=allocator class`.
- **RQ-std-12. design/06 R5.** Replace "the `in` allocator never is" with "the `in` allocator is one only through R7,
  when the result mentions the slot's type" (MEM IN-6).
- **RQ-std-13. The H9b row in design/06 and 04 §4.11.** "Arena-backed list escaping a scratch scope: runtime abort"
  becomes "a container built with `in: scratch` escaping the scratch's frame: ZK0125 (return) or ZK0113 (into an
  owned place)". `Scratch` is borrowed-class (D-213). F7b (a counted handle meeting `Reset`) stays an abort.
- **RQ-std-14. 04-memory §4.6.**
  - Replace the paragraph "The `in` parameter carries an allocator view …" (the atomic counted-handle bullets) and
    "Default heap".
  - The replacement: one paragraph pointing to [design/16](design/16-memory-control.md) §3.2–§3.6, saying that the
    `in` slot is typed, handles are static, counted or borrowed by declaration, containers take `A`, Main's untyped
    slot receives `mem.Heap`, and exhaustion follows the allocator's `Failure` (no `Try…` APIs).
  - Delete "`mem.AllocHandle`, obtained with `alloc.Retain()`": a type that stores an allocator stores its `A` (a
    type parameter).
  - The scratch bullet becomes a compile-time rule (RQ-std-13).
  - Also 04:481: "Bounded allocators report `AllocError` through explicit `Try…` APIs" becomes "an allocator whose
    `Failure` is `mem.OutOfMemory` reports exhaustion through the same APIs (D-211)".
- **RQ-std-15. 04-memory §4.7, row "Arena handle count".** "Increment and decrement, non-atomic unless shared;
  abort at scratch scope exit" becomes "counted handles only: one increment and one decrement per container lifetime,
  atomic only for `Shareable` allocators (`SharedArena`); borrowed handles are checked statically; static ones cost
  nothing". This resolves R1-6 (04:432 versus :489) per D-104, priced in MEM §6.2.

## To `compiler` (design/09-codegen.md; design/05-mir.md; design/00-architecture.md; 12-performance.md)

- **RQ-std-16. design/09 §7.3 ABI table, row "Allocator (`in alloc`)".** Replace "The allocator view's two words"
  with: "a view of the slot's type `A`: no argument when `A` is zero-size (a static handle; its address is never
  observable), one word otherwise (counted: the handle's address; borrowed: the view)". This is D-210, D-104 and
  MEM §6.2. The two-word form was a forced vtable, which R11-9(b) rejects.
- **RQ-std-17. design/09, the borrow-facts table (R9-8).** Add a row: "a pointer returned by a conforming
  `Allocator.Allocate` is fresh (MEM §3.1 contract item 1). `noalias` on the return of an outlined call; for an
  inlined fast path, `!alias.scope`/`!noalias` metadata separating the returned block from the allocator's state."
  The proving rule is the `@trusted` Allocator contract.
- **RQ-std-18. design/09, the worked examples (R10-9).** Add the bump loop of MEM §7.1 as a golden, written jointly
  with that section: `Arena.New` of a 16-byte `NoDrop` value in a loop lowers to add, compare and branch, with the
  cursor in a register and the slow path `cold`. MEM's text is the expected IR; adjust it there by request if 09's
  pass list changes it.
- **RQ-std-19. design/09 §7.x (D-61 representation).** A boxed environment stores an `AnyAlloc` (two words) for its
  release, or a static handle (zero words) when the allocator type is known at creation (D-222).
- **RQ-std-20. design/00 §5 fact registry.** Add a row: "Allocation sites per instance (site, allocator type,
  operation): producer `zaken_mir::mono` (S8); readers `zaken audit memory`, `zaken query alloc-sites`"
  (MEM §3.8, INV-MEM-10).
- **RQ-std-21. design/00 §8.** Add the subsystem row `[16-memory-control](16-memory-control.md) | Allocation, the
  allocator roster, the `in` slot, stack-first containers, the zero-heap audit | MEM`, as the coordinator assigned to
  you.
- **RQ-std-22. design/05 §4.8.4, the intrinsic catalog.**
  - Enumerate I14's `LaneOp` exactly as 12-std §3.3 now lists it (27 members).
  - Mark I13 `HeapOp` Allocate/Resize as the only operations with "allocates", which the `@noalloc` check reads
    (D-215).
  - Adopt the counting units of D-221 for the "Selector members" column. Memory orderings are a modifier, not
    multiplied.
- **RQ-std-23. 12-performance.md, the accepted-cost table.** Add the price list of MEM §6.2: static, counted
  `local`, counted `Shareable`, borrowed, `AnyAlloc`, untyped-slot adaptation, the `in` argument and task scratch,
  with their labels. Also add the R9-3 row for `SharedArena` contention (REQ-MEM-24).

## To `concurrency` (design/10-runtime.md; 05-errors.md; 07-concurrency.md)

- **RQ-std-24. design/10:112 and the L20 signature.** `RuntimeStart` becomes
  `func Start[E: Error, R: Allocator](kind: EntryKind, name: str, take root: R, body: (str[], view R) => int fails E): int`.
  The driver-generated entry thunk (`.zaken/gen/entry.zk`) builds `root`: `mem.Heap.Over(mem.Page.Os())` for a `Main`
  with an `in` slot, or `mem.Never{}` for a `Main` without one (D-214, MEM §3.6). The test thunk passes a fresh
  `mem.Test`.
- **RQ-std-25. design/10 §7.11, task-local storage.** "allocated from `mem.Heap` on first `Set`" violates D-93.
  Replacement: "allocated from the runtime's task-record arena over `Page` (or the task's own scratch region) on first
  `Set`".
- **RQ-std-26. design/10, every runtime allocation names its source** (INV-MEM-10, D-216):
  - task stacks: `Page` reservations;
  - task records, poller tables and timer wheels: a runtime arena over `Page`;
  - the per-scope slab (design/10:225): the task's scratch region or that arena.

  State the source in each row, so the zero-heap audit can classify runtime reservations.
- **RQ-std-27. design/10 §7.17 (task scratch, D-141).** This request is satisfied by D-141, and MEM §4.2 cites §7.17.
  Remaining change: the `ScratchFrame` row (R-S1) says "`TryAlloc` fails with `mem.AllocError`". Under D-211 there is
  no `TryAlloc`; exhaustion of the scratch reserve aborts (`Failure = Never`). Please drop the clause in 10 §7.17.
- **RQ-std-28. design/10 and 07, `Channel[T, A: Allocator + Shareable = mem.Heap]`** (MEM §3.4). Channel buffers
  name their allocator.
- **RQ-std-29. 05-errors §5.7 (05:231-237, 05:365-405).**
  - Replace "Growth through `in alloc` aborts on exhaustion, whatever the allocator" and the `TryPush`/`TryNew`
    bullets with the D-211 model: the allocator's `Failure` decides. `Heap`, `GeneralPurpose` and arenas over them
    abort, with no `try`. `FixedBuffer`, `FallibleHeap` and `Failing` report `mem.OutOfMemory` through the same APIs.
  - `mem.AllocError` is renamed `mem.OutOfMemory` (a struct with `requested` and `align`).
  - Keep the bsum before/after, with "`AllocError` is gone because heap exhaustion aborts" reworded to "`OutOfMemory`
    appears only where the program chooses a reporting allocator".

## To `ffi` (design/15-ffi-unsafe.md; 20-ffi-unsafe.md)

- **RQ-std-30. design/15 §7.13, the unsafe operation table, U7.** Extend U7 ("Assert `@shareable(\"reason\")` …") to
  "or a conformance to `mem.Allocator`, written `@trusted(\"reason\") extend T: mem.Allocator`". The obligation is MEM
  §3.1's contract (blocks fresh, sized, aligned and non-overlapping). `zaken audit unsafe` lists it. This keeps the
  unsafe set at seven operations (D-91) while closing the hole that a safe allocator could break containers' `unsafe`
  code (NEW-std-1).
- **RQ-std-31. design/15, `bind.toml` facts.** The zero-heap audit (MEM §7.7) reads `malloc`-family facts on imported
  functions. Confirm that the safe generator's `malloc` annotation fact is exported per function into the `.zki`, or
  name the fact the audit should read.

## To `process` (design/14-process.md; 16-roadmap.md; 18-buk-heritage-and-guarantees.md)

- **RQ-std-32. 14 and 16, M4 flagships (D-219, D-223, D-216).** Besides bsum and wordfreq, M4 has:
  - the graph flagship (`Pool`/`Handle`/`Arena` under load: a dependency-graph solver over 10⁶ nodes);
  - the zero-heap flagship (MEM §7.8, `static-memory` audit);
  - the freestanding flagship (`--runtime none`, `core`/`fmt`/`mem`/`collections`).

  Each needs a `FRICTION.md`.
- **RQ-std-33. 14, milestone gates (D-219).** Every milestone exit from M2 runs:
  - `zaken build std --feature-ceiling M<k-1>` with zero violations;
  - the lang-item rename corpus (DEL-STD-M2-2);
  - the same-change migration check.

  The Std freeze schedule: an item published at *k* freezes at the entry of *k*+1, and 1.0 freezes at M7 entry.
- **RQ-std-34. 18, the heritage table.** Add two rows:
  - Buk "no Try twins" (`F:\Buk\std\charter.md:75`): **kept**, enforced by the naming lint, with failure carried by
    the allocator's `Failure` type (D-211).
  - Buk `noalloc`/`no_panic` facts: **kept, as declared and checked** (D-99, D-215), no longer inferred.
- **RQ-std-35. 16-roadmap (R14-7).** Adopt the 1.0 cuts of D-218: TLS, HTTP/2, zstd encoding, Unicode normalization,
  AES-GCM and X25519 go to extended packages. Use 12-std §9's estimates, in writer-weeks, for capacity.

## To `metaprogramming` (design/08-interp-meta.md)

- **RQ-std-36. design/08 §7.9.** Publish the exact `MetaQuery` op table count. 12-std §3.3 counts 38 selectors (an
  estimate: 31 reflection queries in §7.9's surface table, plus target, option, `embed` and collector queries) until
  you do.
- **RQ-std-37. design/08 §7.3.**
  - Compile-time evaluation allocates through `meta.Arena` (`meta.EvalArena`, D-170; superseded wording, see RQ-std-44).
  - `HeapOp` allocates per call there, so provenance holds per block (INV-MEM-9).
  - `Page.Os()` is refused (ZK0620).

## To the coordinator

- **RQ-std-38. tools/zaken_check.py (X-4, D-221).** Extend the recount:
  - parse the second column of the I-rows and L-rows in design/12-std.md (`^\| (I\d+) \| (\d+) \|` and
    `^\| (L\d+) \| (\d+) \|`);
  - sum them, and compare the sums with the totals table in design/12-std.md §3.5 (rows `| intrinsic selectors |
    N |` and `| lang-item members | N |`);
  - fail on a mismatch, and print "intrinsic selectors N; lang-item members M" in the budget line.
- **RQ-std-39. 02-philosophy.md:132, the budget row.**
  - "Compiler intrinsics | ≤ 25, each with an irreducible reason | 72 unary MIR operators plus spelling dispatch" is
    not in like units.
  - Replace the row: "Compiler intrinsics | ≤ 25 identities (142 operation selectors, counted as in 12-std §3.5) |
    72 unary MIR operators, each one operation, plus spelling dispatch; in like units Buk's count is 72 operations
    against Zaken's 142, and the difference is SIMD, atomics and reflection, which Buk did not have".
  - Alternatively delete the comparison column for this row.
- **RQ-std-40. 03-language.md:350.** "Code that must survive it calls explicit `Try…` APIs that fail with
  `AllocError`" becomes "code that must survive it uses an allocator whose `Failure` is `mem.OutOfMemory`
  (`FixedBuffer`, `FallibleHeap`); the same APIs then report it (D-211)". The owner of 03 is not in this wave's file
  list.
- **RQ-std-41. README.md.** Link [design/16-memory-control](design/16-memory-control.md) in the design-document list,
  as "Memory control (MEM): allocators, the `in` slot, stack-first containers, zero-heap audit".
- **RQ-std-42. 17-open-questions.md §17.5.** Merge D-210–D-223 from `.wave/decisions/std.md`.

## Added after the other writers finished

- **RQ-std-43. To `compiler`, design/09 §7.9 (answers C-12).**
  - Yes: a `view S` of a zero-size allocator is passed as no argument (MEM §6.2).
  - `mem.Bump`'s constructors are `Bump.Over(change buf: u8[])` (also freestanding) and `Bump.Reserve(bytes, page)`
    (hosted).
  - `Bump.Failure` is `mem.OutOfMemory`, so `Squares`'s untyped slot instantiates at
    `S = mem.Aborting[mem.Borrowed[mem.Bump]]` (IN-3, one never-taken branch). Either write that instance in the
    prose, or give `Squares` the typed slot `[A: mem.Allocator](n: int, in alloc: A): List[int] fails A.Failure`
    with `try out.Push(i * i)`.
- **RQ-std-44. To `meta`, design/08 §7.3 and D-170 (answers RQ-meta-7).**
  - `meta.EvalArena` is a static-class allocator (D-104): a zero-size handle naming the evaluation's arena, with
    `Failure = Never`, where exhaustion is the evaluation budget's error.
  - D-214's "compile-time evaluation receives `mem.Heap`" is withdrawn in favour of D-170.
  - The skip attributes live in `std/core/eq` (`eq.Skip`) and `std/core/debug` (`debug.Skip`), as you spelled them.
  - I23 is counted at 51 selectors (**E**). Please publish the generated op table count so 12 §3.3 can drop the E
    label.
