# 04 - External research: memory-safety models for Zaken (decision report)

Written 2026-10-26 for the Zaken design proposal. Scope: borrow checking without explicit lifetime
annotations, learnable like Go/Zig, fast incremental builds, predictable for AI agents.

**Evidence tags.** `[V n]` = verified in a source opened this session (numbered list in section 6);
`[R]` = recalled, unverified; `[I]` = interpretation by this report; `[S]` = speculation / design
proposal not tested anywhere. Buk facts cite local files (`language/borrowing.md`,
`.buk/orchestration/borrow-audit-2026-10/10-diagnosis.md`, here "the audit").

## 0. Decision in one paragraph

Recommend **M-B (value semantics + second-class parameter borrows + non-escapable declared views)
with M-C runtime-checked handles as the designated escape**. The deciding property is not
expressiveness but **where a function's borrow contract comes from**: in M-B it is computed from the
signature alone (with elision defaults), so editing a body can never change what callers may do, every
body can be checked in parallel against signatures, and an agent can read a call's borrowing effect
from the declaration. Every surveyed system designed for separate compilation (Rust, Swift, Mojo,
Cyclone, Safe C++) keeps boundary facts signature-local; the only precedents for body-inferred
boundaries are Buk itself, Lobster (whole-program specialization) and Ante (inferred `Mutate`
effects, no published soundness argument), and Rust's one deliberate
exception (auto-trait leakage through `impl Trait`) is documented by its own RFC as a "silent breaking
change" [V 8]. The price is real: no general first-class references, one dependency set per view value
(no multi-lifetime structs), self-referential values and graphs move to indices/handles, and several
Rust idioms (stored `&mut`, long-lived borrowed iterators in owned structs) become runtime-checked or
are rewritten. The standard library must ship arenas, slot maps with generational keys, `Rc`/`Arc`,
`Cell`/`RefCell`/`Mutex`, span splitting, disjoint index access and a lending iteration protocol.

## 1. Landscape matrix

Columns: **Ann** = annotations a typical user writes; **1st** = references are first-class values;
**Struct** = references storable in structs; **Ret** = references returnable; **Boundary** = where a
callee's borrow contract comes from; **Basis** = soundness basis; **Cx** = implementation complexity;
**Inc** = incremental impact; **Diag** = diagnostic quality; **Mat** = maturity.

| System | Ann | 1st | Struct | Ret | Boundary | Basis | Cx | Inc | Diag | Mat |
|---|---|---|---|---|---|---|---|---|---|---|
| Rust NLL | named lifetimes when elision fails (2+ ref inputs, structs with refs) [V 6] | yes | yes, `S<'a>` | yes | signature (elision rules 1-3) [V 6]; body never read except auto-trait leakage [V 8] | RustBelt (Iris/Coq) [V 41]; λRust calculus [R]; Oxide syntactic proof [V 42] | high | signature-local per body (`mir_borrowck` query per MIR body [V 9]) | good but lifetime-jargon heavy [R] | stable since 2018 [R] |
| Rust Polonius alpha | same as NLL | yes | yes | yes | signature | a-mir-formality model planned as oracle [V 1] | higher (subset+CFG reachability) [V 1] | same; 10-20% cost budget, worst 2-3x on borrow-heavy crates [V 1, V 3] | "same imprecision as NLL" where it still rejects [V 2] | nightly default Aug 2026, stabilization targeted end 2026 [V 3, V 4] |
| Buk (current) | none in bodies; fact lists on bodyless decls (`[relation result = .SharedFrom(self)]`) | yes | yes (`Span[T]` fields, no params) | yes | **inferred from body**, projected to `.bki` (`language/borrowing.md` "Boundary relation algebra") | none formal; audit: 22 accepted-wrong-code defects, no independent verifier (audit RC4) | very high (12 atoms, 14 questions, 2-3 producers each; audit RC1) | body edit can change dependents' facts | facts named in algebra terms (`SEM351`, `SEM358`) | experimental |
| Hylo (Val) | parameter conventions `let`/`inout`/`sink`/`set` [V 26] | no (second-class) [V 24] | only "an object may capture a projection at its initialization", released when the holder dies [V 26] | via subscripts that `yield` (coroutine projection) [V 25] | signature conventions | MVS papers (implementation, not a published borrow-soundness proof found) [V 24] | low-medium | signature-local [I] | simple, but unfamiliar `yield` [I] | research, "may not be fully implemented" [V 25] |
| Swift 6.x | `borrowing`/`consuming`/`inout` [V 23]; `@_lifetime` on `~Escapable` results [V 16] | nonescapable values only (`Span`) [V 14, V 15] | only inside `~Escapable` types [V 14] | only with lifetime dependency [V 14, V 16] | signature (`@_lifetime` + single-parameter defaults) "enforced both in the body ... and at each call site" [V 16] | none published found [I] | medium (OSSA-based, [R]) | signature-local | good; experimental gaps (conditional `var` deps) [V 20] | `Span` shipped in 6.2 [V 15]; `@_lifetime` still experimental, LSG "wary of formalizing" [V 18]; pitch #3 Feb 2026 [V 17] |
| Mojo | `ref[origin]` on ref args/returns; origins inferred from args [V 27] | yes (`Pointer`, `Span` carry origin params) | yes, with origin parameter | yes, `-> ref[self]`, unions `ref[a, b]` [V 27] | signature | none published found [I] | medium-high | signature-local | n/a | 1.0 beta [R] |
| Vale | none | yes (generational refs) | yes | yes | runtime check per deref (≈4-6 instr) [V 28] | none: "no formal proof" [V 29] | low static, runtime checks | trivially local | runtime fault | prototype; regions part 1 only [V 29] |
| Austral | explicit regions `&[T, R]` [V 30] | yes | not addressed [V 30] | via region generics | signature | linear types; ~600 LOC checker [V 30] | very low | local | simple | small research language |
| Lobster | none; ~95% RC ops removed [V 34] | n/a (RC) | yes | yes | **inferred, functions specialized by ownership** [V 34] | none | low-medium | whole-program [I] | n/a | niche production |
| Koka / Perceus | none | n/a (RC + reuse, FBIP) | yes | yes | not needed (precise RC) | proved sound and garbage-free in a linear resource calculus [V 35] | medium | local | n/a | research-production |
| Second-class values / reachability types | qualifiers mostly inferred | no / yes (qualifiers) | no / yes | no / yes | signature | proven sound (Scala'17 builds on a "proven to be sound" extension [V 32]); reachability: Coq proofs [V 33] | low / high | local | n/a | research |
| Cyclone | defaults; ~6% of port changes were region annotations [V 36] | yes | yes | yes, but default return region is heap: "fails for functions like strcpy" [V 36] | **signature; "prototypes for functions are never inferred"** [V 36] | type-and-effects system [V 36] | medium-high | intraprocedural, "permits separate compilation" [V 36] | n/a | discontinued [R] |
| SPARK | none beyond contracts [V 37] | access types restricted | limited | via borrow/observe scopes [V 37] | signature | GNATprove alias analysis [V 37] | medium | local | proof-oriented | industrial |
| Carbon | TBD | goal "largely match Rust's" [V 38] | TBD | TBD | TBD | "not yet detailed" [V 38] | TBD | TBD | TBD | design only |
| Safe C++ (Circle) | `/a` lifetime params, elision [V 39] | yes (`T^`) | yes | yes | "Callers rely only on declarations, not function bodies" [V 39] | NLL-style on MIR [V 39] | high | local | n/a | abandoned 2025 ("Profiles won the argument") [V 40] |
| Inko | `ref`/`mut` borrows | partly | not stated [V 44] | not stated | runtime borrow count checked at drop, panics if non-zero [V 44] | none | low | local | deterministic panic at drop | small production |
| Ante | mostly none; `Mutate 'p` effects inferred from bodies [V 45] | yes, "places" | yes | yes | **inferred effects, optional annotations** [V 45] | informal argument only [V 45, V 46] | medium | body-dependent [I] | n/a | design + compiler in progress [V 45] |

Three readings of the matrix [I]:
1. **Annotation burden and boundary inference are separate axes.** Rust, Swift and Mojo all reach "most
   signatures say nothing" through *signature-only defaults*, not by reading bodies. Cyclone stated the
   reason in 2002: inference is intraprocedural and "prototypes for functions are never inferred"
   because that "permits separate compilation" [V 36].
2. **The systems that avoid lifetime syntax entirely either restrict references (Hylo, second-class
   values, Swift `~Escapable`) or pay at run time (Vale, Inko, Lobster, Koka).** None of the
   lifetime-free static systems lets a reference be stored in an ordinary (escapable) struct.
3. **Body-inferred boundaries appear only in Buk, Lobster and Ante**; none of the three has a published
   soundness argument, and Lobster is whole-program by construction.

## 2. The candidate models

### M-A "inferred first-class borrows" (Buk-like, Polonius-grade bodies)

- References/views are ordinary values; structs may hold them without lifetime parameters.
- Bodies: location-sensitive loan analysis (Polonius-alpha class: subset + CFG reachability [V 1]).
- Boundaries: the body's escaping facts are normalized into a finite relation algebra
  (`SharedFrom`, `BackedBy`, `InvalidatedBy`, `GenerationBound`, `NoSuspendWhileLive`, ...) and
  projected into the interface file. Bodyless declarations state fact lists.
- Callers read the callee's *inferred* facts; recursion needs an SCC fixed point.
- What is **inherent** to M-A (not an implementation accident): (a) a body edit can change a public
  contract; (b) the algebra must name every escaping shape any body can produce, so it grows with
  expressiveness (audit: five atoms in four weeks; nine fail-closed expressiveness limits, H4 verdict);
  (c) the semantics live at the boundary while body constructs need their own normative table (audit
  RC6). What is **not** inherent: the audit's RC1 (several producers per question), RC2 (shape lists
  instead of a provenance catalog), RC4 (no independent verifier) and RC7 (process). Any model can
  suffer those; M-B shrinks the surface on which they can occur but does not abolish them [I].

### M-B "value semantics + second-class borrows + declared views"

Rules (proposal, [S] where not cited):
1. **Modes.** Parameters are `look` (default, shared), `change` (exclusive), `take` (consume), with
   visible `change`/`take` at call sites (Buk's existing modes). A parameter borrow is *second-class*:
   the parameter binding cannot be stored or returned as such (Hylo [V 24], Hoare's preferred design
   [R] relayed by [V 31]).
2. **Views.** A small set of *view types* (`Span[T]`, `MutSpan[T]`, `StrView`, collection iterators,
   user `view struct`s, closures that capture views) are first-class *inside bodies* but
   **non-escapable**: they can live in locals, be passed, be stored in other view types, never in an
   ordinary struct, global, escaping closure or detached task (Swift SE-0446 rules [V 14]).
3. **Dependency form.** A function may return a view only through a dependency on parameters:
   `-> V from(a)` (scoped borrow of `a`, shared if `a` is `look`, exclusive if `change`) or
   `-> V like(v)` (the result inherits view `v`'s dependencies). These are Swift's `borrow`/`&` and
   `copy` scopes [V 16]; unions `from(a, b)` follow Mojo `ref[a, b]` [V 27].
4. **Elision (signature-only).** (E1) a method returning a view defaults to `from(self)` (Rust rule 3
   [V 6]; Swift `borrow self` default for getters and parameterless methods [V 17]); (E2) a free
   function with exactly one `look`/`change` parameter defaults to `from(it)` (Rust rule 2 [V 6]; Swift
   single-parameter default [V 16]); (E3) a view result of the same type as its sole view parameter
   defaults to `like(it)` (Swift same-type rule, marked unimplemented there [V 16]); (E4) otherwise the
   signature must say `from(...)`; (E5) a `take` parameter is never a dependency source (Swift
   discussion: borrow dependence on `consuming` "should be illegal" [V 17]).
5. **One dependency set per view value.** A view struct has no lifetime parameters; all of its fields
   share the value's single dependency set (the shape of Swift's non-escapable values [I from V 14,
   V 16]).
6. **Bodies.** Each view value carries a flow-sensitive set of loans on places (Oxide's "provenances"
   [V 42]; Matsakis' origins-as-sets-of-loans [V 10]). A loan conflicts with an access to an
   overlapping place while a value holding it is live. At a `return`, the result's loans must be
   covered by the declared `from`/`like` sources. No region variables, no outlives constraints, no
   variance, nothing inferred across a call.
7. **Projections.** Accessors may `yield` a view for the duration of the caller's use (Hylo subscripts
   [V 25]), the mechanism for get-or-insert and entry APIs without returning a stored reference.
8. **Unsafe.** Library code may create views from raw pointers under `unsafe` with a stated source,
   like `Span.init(_unchecked:count:)` annotated `@lifetime(borrow pointer)` [V 17].

### M-C "M-B + runtime-checked handles" (hybrid)

M-B plus first-class, **escapable**, runtime-checked non-owning references for what the static rules
cannot express: generational handles into arenas/slot maps (version check per access; slotmap keys
"stay invalid" after removal [V 47]; Vale's check costs ≈4-6 instructions, 10.84% total overhead
without regions on one benchmark [V 28]); dynamically checked exclusivity cells (Swift enforces
exclusivity dynamically for class properties, globals and escaping captures [V 22]); and `Rc`/`Arc`.
A pure-Vale variant (every non-owning reference generational, regions to elide checks) is noted but not
recommended: its static elision story is a prototype with no proof [V 29].

### 2.1 Hard cases

Syntax is Buk-flavoured Zaken pseudo-code. "Writes" = what the programmer writes; "Infers" = what the
compiler derives; "Verdict" = accept/reject; "Diag" = the diagnostic when rejected; "Alt" = recommended
safe alternative. M-C is listed only where it differs from M-B. Every M-B verdict is a design claim
**[S]** until the prototype in section 4 runs it; M-A verdicts describe the intended Buk behaviour
(the audit shows the implementation does not yet meet it). Where an M-A row says "as M-B", the verdict
and rewrite are the same, but every M-A rejection diagnostic cites an inferred fact; when that fact
comes from a callee body, the reason is located in a function the user did not edit (section 3.2).

Two refinements of the M-B elision rule fall out of the cases and are part of the proposal [S]:
- **E2a** a *mutable* view result can only come from a `change` parameter; if exactly one exists, it
  is the default source.
- **E2b** a *shared* view result defaults to the sole parameter whose type can hold storage (not a
  plain-copy scalar); with exactly one view parameter and nothing else, the default is `like(it)`.

### H1a - return one of two borrowed parameters (`Longer`)

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `func Longer(a: Str, b: Str) -> StrView { if a.Len > b.Len { a.View } else { b.View } }` | `SharedFrom(result, a, b)` from both returns, projected to the interface | accept | - . Hazard: change the body to return `a.View` only and the contract silently narrows; add a cached global and it silently changes kind. |
| M-B | same, plus `-> StrView from(a, b)` (E4: two candidates, no default; Rust also refuses to elide here [V 6]; Mojo spells it `ref[a, b]` [V 27]) | nothing; body checked: each return's loans within `{a, b}` | accept | Without `from`: "error Z0101: `Longer` returns a view, but `a` and `b` could both back it. Write `from(a)`, `from(b)` or `from(a, b)`." Quick fix inserts `from(a, b)`. Hylo alternative: a subscript that yields the longer argument [V 25]. |

### H1b - get-or-insert returning a reference (NLL problem case #3)

NLL rejects this because the returned borrow's region must extend into the caller, so it is still
live in the `None` arm [V 5]. Polonius alpha accepts `get_mut_or_default` [V 3].

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `func GetOrInsert(change m: Map[K, V], key: K) -> MutView[V] { match m.GetMut(key) { Some(v) => return v, None => {} } m.Insert(key, V.Default()); return m.GetMut(key).Unwrap() }` | Polonius-class body analysis; `ExclusiveBorrow(result, m)` | accept | - |
| M-B | same body; signature elides to `from(m)` (E2a) | per-value loan sets: the first `GetMut` loan is held only by the matched temporary and `v`, dead on the `None` path; the return's loans are within `{m}` | accept [S] (no region variable exists that could be forced live, so the NLL failure mode cannot arise [I]) | Preferred API: `m.Entry(key).OrInsertDefault()`, an accessor that `yield`s the slot (Hylo-style projection [V 25]). |

### H2 - a struct holding a view, returned from a function

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `struct Parser { toks: Span[Token], pos: i32 }`; `func NewParser(toks: Span[Token]) -> Parser` | `BackedBy(result.toks, toks)`; any struct that later stores a `Parser` inherits the dependency transitively, in `.bki` | accept (also when stored in further structs) | - |
| M-B | `view struct Parser { toks: Span[Token], pos: i32 }`; `func NewParser(toks: Span[Token]) -> Parser` (E2b: `like(toks)`); iterator: `func Iter(self) -> ListIter[T]` (E1: `from(self)`) | nothing beyond the defaults | accept | Storing it in a non-view struct: "error Z0110: `Compiler` stores a `Parser`, which is a view of `toks`. Mark `Compiler` as `view struct`, or keep `toks: List[Token]` and `pos: i32` and create the `Parser` where you use it." Swift rule: a nonescapable value lives only inside another nonescapable type [V 14]; Hylo: an object "may capture a projection at its initialization" and releases it when it dies [V 26]. |
| M-C | as M-B, or an ordinary `struct` holding `Handle[TokenBuf]` + `pos` | generation check per access | accept | stale handle: deterministic trap or `None` |

Returning a `Parser` over a local token list is rejected in every model: "error Z0111: returns a view of
`toks`, which is destroyed at the end of `Parse`. Return the owner (`ParsedFile { toks: List[Token] }`)
and create the `Parser` at the use site."

### H3 - mutate a collection while iterating it

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| all | `for x in list.Iter() { if x > 0 { list.Add(x) } }` | iterator holds a shared loan on `list`; `Add` needs `change list` | reject | "error Z0120: `list.Add` needs exclusive access to `list`, but the loop's iterator (line N) is still reading it. Collect first (`let extra = list.Filter(...).ToList(); list.Extend(take extra)`), loop by index, or use `list.RetainWhere`." |
| all | `var i = 0; while i < list.Count { if list[i] > 0 { list.Add(list[i]) } i += 1 }` | no view held across `Add`; bounds-checked indexing | accept | - |

In M-A the reason "is still reading" comes from the iterator's *inferred* contract when `Iter` is user
code, so the error can appear or disappear when that body changes [I]. Ante's alternative (allow it when
the element type is "shape-stable", flag `Vec` as unstable [V 45, V 46]) is not recommended: it adds a
third axis (stability) for a modest gain and has only an informal argument.

### H4 - closures capturing borrows

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| all, immediate | `list.ForEach(func(x) { sum += x })` with `ForEach(f: func(T))` non-escaping by default | closure captures `change sum`; closure is a view | accept (SE-0446: nonescaping closures may capture nonescapable values [V 14]) | - |
| M-A, stored | `struct Window { onClick: func() }`; `w.onClick = func() { counter += 1 }` | `BackedBy(w, counter)` if the algebra can name a closure environment; Buk today cannot for some forms (audit H4: "no fact may name a `func take` environment") | accept or fail-closed, shape-dependent | - |
| M-B, stored | same | closure captures a view, so it is a view; `Window` is not | reject | "error Z0130: this closure borrows `counter`, so it cannot be stored in `Window`. Capture an owned value (`take`), share `Rc[Cell[i32]]`, or make `Window` a `view struct` that lives inside `counter`'s scope." |
| M-B, escaping | `func MakeCounter() -> func() -> i32 { var n = 0; return func() take n { n += 1; n } }` | captures by move: escapable | accept | Returning a closure that borrows a parameter is a view return: `-> func() -> i32 from(a)`. |
| M-C | `Rc[Cell[i32]]` capture | runtime RC | accept | Swift checks escaping captures' exclusivity dynamically [V 22] |

### H5 - borrows across `await` and by spawned tasks

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `async func Sum(data: Span[i32]) -> i32 { let part = data.Slice(0, 10); await Tick(); part.Sum() }` | Buk atom `NoSuspendWhileLive(place)` and `CrossingRequirement` inferred from the body (`language/borrowing.md`) | accept; adding an `await` to the body can change the published contract [I] | - |
| M-B, structured | same | the pending call is a view `like(data)`; the caller's `await Sum(arr.View)` keeps `arr` shared-borrowed until it completes | accept, **if** async frames never move after first suspension [S] (Rust needs `Pin` for this [R]) | - |
| M-B, local owner | `let v = local.View; await X(); use(v)` | owner and view are both in the frame | accept under the same immovable-frame rule [S] | - |
| all, detached | `spawn { Use(data) }` | detached task may outlive `data` | reject | "error Z0140: a detached task may outlive `data`. Move an owned copy (`take data.ToList()`), share an `Arc`, or spawn inside `scope { s.Spawn(...) }`." `thread::scope` is the precedent: scoped threads "can borrow non-'static data" because all are joined [V 12]. Transfer of non-`Sendable` state between tasks follows region isolation (SE-0414 [V 21]) or a Send/Sync analogue. |

### H6 - graphs and cycles (doubly linked list, AST with parent links, ECS)

No static lifetime-free system surveyed stores cyclic references in ordinary structs; Rust also needs
`Rc`/`Weak`, arenas or `unsafe` here [R]; SPARK supports singly linked lists and trees but not doubly
linked lists (search snippet of an AdaCore page, [R]).

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `struct Node { parent: Option[View[Node]], kids: List[Node] }` | a backing cycle through the node's own storage | reject [I] | as M-B |
| M-B | same | `View` is not storable in non-view `Node` | reject | "error Z0150: `Node.parent` would store a view in an ordinary struct. Store `parent: Option[NodeId]` and keep nodes in an `Arena[Node]` or `SlotMap[Node]`." |
| M-B, arena-scoped | `view struct Expr { left: ArenaRef[Expr], parent: Cell[Option[ArenaRef[Expr]]] }`, all `like(arena)` | one dependency set: the arena | accept [S] (the Rust `&'arena` + `Cell` pattern, [R]) | arena cannot be reset while any `Expr` lives (H9) |
| M-C | `struct Node { parent: Option[Handle[Node]] }` in a `SlotMap[Node]`; ECS entities as generational ids, systems take `MutSpan` views of component arrays | version check per access (slotmap keys "stay invalid" after removal [V 47]) | accept | stale handle: `None` or trap |

### H7 - self-referential value (owns a buffer and a view into it)

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `struct Doc { text: String, first: StrView }` | backing to a sibling field that moves with the value | reject [I] | as M-B |
| M-B | same | `StrView` not storable in non-view `Doc` | reject | "error Z0160: `Doc.first` views `Doc.text`; a value cannot store a view of itself. Store `first: Range` and add `func First(self) -> StrView { self.text.Slice(self.first) }` (defaults to `from(self)`)." |
| M-C | `Rc[String]` + range, or a handle | - | accept | - |

### H8 - disjoint mutable borrows

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| all, fields in a body | `let a = &change p.x; let b = &change p.y; a += b` | place-based loans on `p.x`, `p.y`; disjoint | accept (Hylo: a mutable projection makes only the projected object inaccessible [V 26]) | - |
| M-A, via methods | `p.XMut()` and `p.YMut()` both live | per-field facts (`backed_by(result, self.State)` granularity, `language/borrowing.md`) | accept, but refactoring `XMut` to touch `y` breaks callers | - |
| M-B, via methods | same; both elide to `from(self)` | each holds an exclusive loan on all of `p` | reject | "error Z0170: `XMut` and `YMut` each borrow all of `p` exclusively (their signatures say `from(self)`). Access the fields directly or call `p.SplitXY()`, which returns both." Matsakis' view types (`&mut {successful} Self`) would fix this but are an exploratory sketch [V 11]; not adopted. |
| M-B, split | `let (l, r) = s.SplitAtMut(mid)` returning a pair of `MutSpan from(s)` | both produced by one exclusive access to `s`; no access to `s` while either lives | accept (library `unsafe`, RustBelt-style obligation [V 41]) | - |
| M-B, two indices | `match list.GetDisjointMut(i, j) { Some((a, b)) => ..., None => ... }` | runtime check `i != j` and bounds | accept (Rust ships `get_disjoint_mut` [V 13]; its exact signature [R]) | or `list.Swap(i, j)` |

### H9 - arena allocation, views invalidated by reset

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `let n = a.Alloc(Node{...}); a.Reset(); Use(n)` | `InvalidatedBy(n, a.Reset)` / `GenerationBound` atoms | reject | as M-B |
| M-B | same; `Alloc(look self, take v: T) -> ArenaRef[T]` (elides `from(self)`), `Reset(change self)` | `n` holds a shared loan on `a`; `Reset` needs exclusive | reject | "error Z0180: `a.Reset()` frees everything allocated in `a`, but `n` (allocated at line N) is used at line M. Finish using `n` first, or copy it out (`n.ToOwned()`)." Many `Alloc`s coexist because `Alloc` only reads `self` (interior mutability inside the unsafe arena). |
| M-C | `GenArena[T]` handles survive `Reset` and fail their check | generation bump on reset | accept; stale access traps | for long-lived caches. Vale's regions freeze data to elide checks, prototype only [V 29]. |

### H10 - generic container access, entry API, lending iterators

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `func Get(self, i: i32) -> View[T]`, `GetMut(change self, i)`, `Entry`, `Next` | per-implementation facts; associated relation descriptors in the protocol (`language/borrowing.md`) | accept | - |
| M-B | same signatures, defaults `from(self)`; protocol `Iterator { type Item; func Next(change self) -> Option[Item] dep }` where a conformance states `dep` = `from(self)` (lending) or `like(self)` (items outlive the next call) | nothing; the dependency is in the conformance declaration | accept for both kinds; lending is checked like H1b | `windows.ToList()` on a lending iterator: "error Z0190: items of `WindowsMut` borrow the iterator, so they cannot outlive the next `Next` call. Copy each item (`.Map(x => x.ToOwned())`)." Swift's `Span` has no borrowing iterator yet ("future work") [V 15]; Polonius alpha unblocks a filtering lending iterator [V 1]. |

### H11 - FFI pointer returned from C

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| M-A | `extern func c_name(h: *Ctx) -> *u8` | foreign boundaries conservative: "every Change input retains every Take and Look input" (`language/borrowing.md`) | raw pointer accepted, unchecked | - |
| M-B | same; to get a view: `unsafe { StrView.FromCStr(p) from(ctx) }` | the stated source is trusted | accept in `unsafe` only | Outside `unsafe`: "error Z0200: a raw pointer has no tracked owner. Copy it (`String.FromCStr(p)`), or state its owner in an `unsafe` block." Precedents: Swift `Span.init(_unchecked:count:)` annotated `@lifetime(borrow pointer)` [V 17]; Mojo untracked origins for memory the checker does not track [V 27]. Owned C buffers become linear resources with a cleanup (Buk `@cleanup`). |

### H12 - shared ownership and interior mutability

| | Writes | Infers | Verdict | Diag / Alt |
|---|---|---|---|---|
| all | `let s = Rc.New(Cell.New(0)); let t = s.Clone(); t.Value.Set(1)` | RC at run time; `Cell` copies in and out, never hands out a view | accept | - |
| M-B | `rc.Get() -> View[T] from(self)` (a view of *this* `Rc` handle); `ref.BorrowMut() -> Guard[T] from(self)`; `m.Lock() -> Guard[T] from(self)` | guards are views: cannot be stored in ordinary structs or cross a detached spawn | accept; `RefCell` conflicts trap at run time | "error Z0210: `Guard` from `m.Lock()` cannot be moved into a detached task." Inko checks borrow counts at drop and panics if non-zero [V 44]; Ante types `Rc 'p t` statically with places [V 45] (not adopted). Cycles leak; provide `Weak`. |

### 2.2 Verdict table

A = accept, R = reject with a fixed-form alternative, A* = accept only under a stated rule or a
runtime check, A? = accepted or fail-closed depending on the shape.

| Case | M-A | M-B | M-C |
|---|---|---|---|
| H1a `Longer` | A (contract inferred) | A with `from(a, b)` | = M-B |
| H1b get-or-insert | A | A (E2a default) | = M-B |
| H2 view in struct, returned | A, storable anywhere | A as `view struct`; R in ordinary struct | A via handle |
| H3 mutate while iterating | R | R (index loop A) | = M-B |
| H4 immediate closure | A | A | A |
| H4 stored callback | A? | R unless owned capture or `view struct` | A via `Rc[Cell]` |
| H4 escaping closure | A (if owned captures) | A (owned) / A with `from` | A |
| H5 structured await | A (contract may shift) | A* (immovable frames) | A* |
| H5 detached spawn with borrow | R | R | A via `Arc` |
| H6 graph with back-pointers | R | R (A* arena-scoped views) | A via generational handles |
| H7 self-referential | R | R (range + accessor) | A via `Rc` + range |
| H8 fields in body | A | A | A |
| H8 fields via methods | A (body-coupled) | R (`SplitXY` A) | = M-B |
| H8 `SplitAtMut` / two indices | A | A / A* (runtime `i != j`) | = M-B |
| H9 arena reset | R | R | A* (generation check) |
| H10 get / entry / lending | A | A (conformance states dependency) | = M-B |
| H11 FFI pointer | A* (raw, unchecked) | A* (`unsafe` + source) | = M-B |
| H12 Rc/Cell/RefCell/Mutex | A | A* (RefCell runtime) | A* |

M-A accepts three cases M-B rejects (stored callbacks, method-level field disjointness, views in
ordinary structs). Each M-B rejection has a mechanical rewrite that a diagnostic can name, and none of
the three is a soundness gap.

## 3. Modularity and incremental builds

### 3.1 The two regimes

- **Signature-local (Rust, Swift, Mojo, Cyclone, Safe C++, M-B).** Checking body `f` reads its own
  MIR and the signatures of its callees. Rust's entry point is a per-body query (`mir_borrowck` [V 9]);
  Safe C++, built on the same design, says "callers rely only on declarations, not function bodies"
  [V 39]; Swift's `@_lifetime` is "enforced both in the body of the function and at each call site"
  [V 16]; Cyclone keeps inference intraprocedural and never infers prototypes, which "permits separate
  compilation" [V 36]. (Rust checks closures together with their parent body [R]; that is still one
  item.)
- **Inferred boundary facts (Buk, M-A; also Lobster's ownership specialization [V 34] and Ante's
  inferred `Mutate` effects [V 45]).** Checking a caller needs the callee's *derived* facts, so
  callees must be analyzed first, recursion needs an SCC fixed point (audit RC5: the designed fixed
  point does not exist yet), and every derived fact enters the interface (`.bki`).

### 3.2 Consequences, quantified

Let `f` be edited and `R(f)` its reverse-dependency set (transitive callers, across packages).

| Consequence | Signature-local | Inferred boundary facts |
|---|---|---|
| Borrow re-check after a body-only edit | `{f}` | `{f}` plus every caller whose facts change, transitively; worst case all of `R(f)`. Early cutoff (Buk has it, PERF-PRODUCTS-001) limits this to edits that do change facts, but it cannot predict which edits those are before running the inference. |
| Interface file churn | changes only on signature edits | any fact change rewrites `.bki` and rebuilds downstream packages |
| Parallelism | after signatures resolve, every body is independent: critical path ≈ 1 body | callee-first order: critical path ≈ the longest chain of fact dependencies (call-graph depth plus SCC iterations) |
| Recursion | no special case | SCC fixed point; order-sensitive if the analysis is not monotone |
| API stability | a contract changes only when the visible signature does | a private refactor (caching, interning, adding an `await`, touching one more field) can change a public contract with no diff in the signature |
| Agent predictability | the effect of a call is readable from its declaration | the agent must run the compiler (`facts`/`explain`) to learn what a call borrows, and diagnostics in a caller cite reasons located in another body |
| Separate compilation via interface files | interface = signatures | interface = signatures + inferred facts; source-free consumers trust the producer's inference ("producer-trust boundary", `language/borrowing.md`) |

Rust's one deliberate exception confirms the cost: auto traits (`Send`/`Sync`) "leak through an
abstract return type", so the compiler must "typecheck the function body to determine which OIBITs
apply", and removing an impl by editing the body is a "silent breaking change" [V 8]. The Rust 2024
edition then made return-position `impl Trait` capture all in-scope generic parameters by default and
added `use<..>` to state the captures explicitly [V 7], a move toward *declared* boundary facts [I].

The audit's own data show the boundary in action: "editing a body can change a public contract", and
the `PutS` contract on main names only `z` while the body writes `x` (audit RC1 run evidence) — a wrong
boundary fact that every verify mode reproduced because all re-derivations re-run the one producer
(RC4). Under signature-local checking the same producer error would have been a **body** rejection
or a missing check inside one function, not a wrong public contract consumed by others [I].

### 3.3 A middle option, and why it is weaker

**M-A' (inferred within a package, declared at exported boundaries).** Exported functions must state
or default their dependencies from the signature; private functions keep inferred facts. This fixes
`.bki` churn and cross-package API stability, keeps intra-package incremental cost and agent
predictability problems, and still needs the full relation algebra and the SCC fixed point inside the
package [I]. It is the right fallback only if the owner insists on first-class references in ordinary
structs.

## 4. Soundness: what each candidate reduces to

No claim below is a soundness result for Zaken; each names the basis to reduce to and the evidence that
would build confidence.

### M-A
- **Basis.** Oxide gives "the first syntactic proof of type safety for borrow checking" with lifetimes
  as approximations of provenances [V 42]; RustBelt verifies the type system and the extension
  obligations of unsafe libraries in Iris/Coq [V 41]. Neither covers *inferred* boundary facts: both
  assume declared signatures. The inferred algebra (12 atoms, failure relations, retention) would need
  its own metatheory: each atom's meaning as a predicate on heaps, plus a proof that inference produces
  a fact implied by the body (soundness of inference) and that callers' use is sound given the fact.
- **Confidence builders.** (1) An independent re-derivation that shares no code with inference (the
  audit's MIR090 direction, RC4); (2) the escape-lattice generator the audit says is missing (backing x
  producer x multiplicity x holder x route x exit x contract state, RC3) with a memory-error oracle;
  (3) a formal model used as an oracle, as Rust plans with a-mir-formality for Polonius [V 1].
- **Risk.** Twelve atoms times every body construct is the surface on which 22 accepted-wrong-code
  defects were found by humans, none by a test layer (audit summary).

### M-B
- **Basis.** (a) Second-class values: Osvald and Rompf model scope-based lifetimes with second-class
  values on a Scala extension "proven to be sound" [V 32]; the original OOPSLA 2016 calculus [R].
  (b) Mutable value semantics: Racordon et al. argue MVS gives "local reasoning with a simple type
  system" [V 24]; this session found implementation papers, not a borrow-soundness proof (the JOT
  preprint link returned 404). (c) Swift non-escapable values and lifetime dependencies: shipped and
  documented [V 14, V 16], **no formal proof found**; the LSG calls the current form provisional [V 18].
  (d) In-body loan sets: Oxide's provenance-based judgment [V 42] is the closest formal match to rule 6.
  (e) Unsafe library views (`SplitAtMut`, arenas, `RefCell`) discharge RustBelt-style obligations [V 41].
  If Zaken lowers exclusive views to LLVM `noalias`, its aliasing model must be stated; Tree Borrows is
  the most developed candidate (PLDI 2025, formal proofs of the optimizations it allows) [V 43].
- **Proof plan [S].** A core calculus "Zaken-0": owned values, three modes, one view type with a
  dependency set, `from`/`like`, `yield` accessors, `take`. Mechanize progress/preservation (Oxide
  style) in Rocq or Lean; the size is closer to Oxide than to RustBelt because there are no lifetime
  variables, no variance and no outlives constraints [I].
- **Confidence builders.** (1) Differential testing of the checker against the calculus' reference
  interpreter on generated programs; (2) the same escape-lattice generator as M-A, with the lattice
  far smaller because the boundary has two dependency kinds rather than twelve atoms; (3) ASan-style
  native runs of every accepted generated program (the audit's heap and stack oracles).

### M-C
- The runtime check itself is trivially sound when it runs (compare a stored generation with the
  slot's) [V 28]. The risk is **check elision**: Vale's regions remove checks with no formal proof
  [V 29]. Recommendation: Zaken never elides a handle check by static reasoning in v1; elision is an
  optimizer pass with its own proof obligation later.
- Handle wrap-around: slotmap documents a spurious match after about 2^31 reuses of one slot as
  "incredibly unlikely" [V 47]; Zaken should choose 64-bit generations or retire exhausted slots.

## 5. Recommendation

### 5.1 Choice

**Adopt M-B as the language model and ship M-C handles in the standard library as the escape hatch.**
Decisive reasons, in order:

1. **Predictability for agents and humans.** A call's borrowing effect is read from the declaration:
   mode keyword at the call site, `from(...)` or an elision rule on the callee. No hidden facts, no
   query tool needed to understand a signature.
2. **Incremental builds.** Body edits never re-check callers, interfaces change only with signatures,
   and all bodies check in parallel (section 3.2). This is the property Rust, Swift, Mojo and Cyclone
   all chose, and the one Buk's model gives up.
3. **Smaller semantic surface.** The boundary vocabulary is three modes plus `from`/`like`, against
   Buk's twelve atoms and growing (audit H4). Fewer questions means fewer producers that can disagree
   (audit RC1), though the one-owner-per-question discipline is still needed.
4. **Familiar, learnable.** Users write what Go/Zig users write (values, slices, indices) plus one
   word, `change`/`take`, at call sites; the `from(...)` form appears only on functions returning
   views from two or more candidates (Rust's own elision handles "most" signatures with the same
   single-input rule [V 6]).

### 5.2 What Zaken programmers lose

- **Views in ordinary structs** (H2, H4 stored callbacks): owned struct fields cannot hold borrows.
  A struct that needs one becomes a `view struct` and inherits non-escapability. (Borretti names
  iterators and the part-whole problem as the serious costs of second-class references [V 31];
  view types answer iterators, not stored long-lived borrows.)
- **Multiple independent lifetimes in one value**: one dependency set per view value (rule 5). A
  `Parser` over tokens that also mutably borrows a symbol table must take the table as a call
  parameter instead.
- **Self-referential values and back-pointers** (H6, H7): rewritten as ranges, indices or handles.
- **Method-level field disjointness** (H8): methods borrow all of `self`; split accessors are the
  workaround until something like view types is designed [V 11].
- **Some precision**: cases Polonius alpha still rejects (linked-list cursor reborrowing [V 3]) will
  likely be rejected too [I]; handles cover them.
- **Runtime cost where M-C is used**: a generation compare per handle access (≈4-6 instructions
  [V 28]), `RefCell` flags, RC traffic.

### 5.3 What the standard library must provide

| Need | Std facility | Case |
|---|---|---|
| contiguous views | `Span[T]`, `MutSpan[T]`, `StrView`; `SplitAt`, `SplitAtMut`, `Chunks`, `Windows` | H2, H8 |
| disjoint element access | `GetDisjointMut(i, j)`, `Swap(i, j)`, `SplitFirstMut` | H8 |
| in-place update without iterator invalidation | `RetainWhere`, `Extend`, `DrainWhere`, index-based mutation helpers | H3 |
| maps | `Entry` with `OrInsert`/`OrInsertDefault` via yielding accessors | H1b, H10 |
| iteration | one `Iterator` protocol whose conformance states `from(self)` (lending) or `like(self)` | H10 |
| region-scoped allocation | `Arena` (views `from(arena)`, `Reset(change)`), arena-scoped `view struct` graphs | H6, H9 |
| identity-based graphs | `SlotMap[T]`/`GenArena[T]` with 64-bit generational `Handle[T]`, `SecondaryMap` | H6, H9, ECS |
| shared ownership | `Rc`, `Weak`, `Arc` | H4, H6, H12 |
| interior mutability | `Cell` (copy in/out), `RefCell` (runtime-checked guard view), `Mutex`/`RwLock` (guard views) | H12 |
| concurrency | `scope { s.Spawn(...) }` for borrowing tasks; detached `Spawn` requires owned, sendable captures | H5 |
| FFI | `unsafe` view constructors with a stated source; owned C buffers as linear resources | H11 |

### 5.4 Migration notes from Buk [I]

- Keep: Look/Change/Take and visible call-site modes; the in-body solver's place model; `.bki`
  (it shrinks to signatures plus `from`/`like`); linear resources and allocator destinations.
- Replace: the inferred boundary algebra with declared/defaulted `from`/`like`; `InvalidatedBy` and
  `GenerationBound` with `change`-mode conflicts on arenas plus Std generational handles;
  `NoSuspendWhileLive` with the frame rule of H5; retention facts with "views live only in views".
- Retire: body-to-contract inference, the SCC fixed point over relations, the nine fail-closed
  expressiveness limits that exist to keep the algebra finite (audit H4).
- Keep from the audit's plan regardless of model: one owner per borrow question, a catalog-driven
  per-operation table, an independent verifier and the escape-lattice generator (RC1-RC4).

### 5.5 Open questions for the adjudicator

1. Is "views only in `view struct`" acceptable for the owner's flagship programs (`bsum`)? A census of
   Buk's `lib/` and `dogfood/` for struct fields of view type would settle it with data.
2. Should E2b's "type can hold storage" test be syntactic (declared scalar list) or type-based?
   Type-based is more ergonomic but makes elision depend on a type's definition [I].
3. Async frame mobility (H5) must be fixed before the frame rule is sound.

## 6. Sources (opened this session unless tagged [R])

1. Rust project goal 2026, "Stabilize and model Polonius Alpha": https://goals.rust-lang.org/2026/polonius.html
2. Rust project goal 2025h2, Polonius: https://goals.rust-lang.org/2025h2/polonius.html
3. Rust blog, "Enabling the next iteration of the borrow checker on nightly" (2026-08-04): https://blog.rust-lang.org/2026/08/04/enabling-polonius-alpha-on-nightly
4. InfoWorld, Rust preps improved borrow checker (2026-08-07): https://infoworld.com/article/4206875/rust-preps-improved-borrow-checker-for-stabilization.html
5. RFC 2094, non-lexical lifetimes: https://github.com/rust-lang/rfcs/blob/master/text/2094-nll.md
6. Rust reference, lifetime elision: https://doc.rust-lang.org/reference/lifetime-elision.html
7. Rust reference, `impl Trait` (capturing, `use<..>`): https://doc.rust-lang.org/reference/types/impl-trait.html
8. RFC 1522, conservative `impl Trait` (auto-trait leakage): https://rust-lang.github.io/rfcs/1522-conservative-impl-trait.html
9. rustc dev guide, borrow check: https://rustc-dev-guide.rust-lang.org/borrow-check.html
10. N. Matsakis, "Borrow checking without lifetimes" (2024-03-04): https://smallcultfollowing.com/babysteps/blog/2024/03/04/borrow-checking-without-lifetimes/
11. N. Matsakis, "View types redux and abstract fields" (2025-02-25): https://smallcultfollowing.com/babysteps/blog/2025/02/25/view-types-redux/
12. Rust std, `thread::scope`: https://doc.rust-lang.org/std/thread/fn.scope.html
13. Rust std, slice methods (lists `get_disjoint_mut`): https://doc.rust-lang.org/std/primitive.slice.html
14. SE-0446, Nonescapable types: https://github.com/swiftlang/swift-evolution/blob/main/proposals/0446-non-escapable.md
15. SE-0447, Span: https://github.com/swiftlang/swift-evolution/blob/main/proposals/0447-span-access-shared-contiguous-storage.md
16. Swift compiler PR 84010, `@_lifetime` documentation: https://github.com/swiftlang/swift/pull/84010/files
17. Swift forums, "[Pitch #3] Compile-time lifetime dependency annotations" (2026-02-25): https://forums.swift.org/t/pitch-3-compile-time-lifetime-dependency-annotations/84968
18. Swift forums, "Experimental support for lifetime dependencies in Swift 6.2 and beyond": https://forums.swift.org/t/experimental-support-for-lifetime-dependencies-in-swift-6-2-and-beyond/78638
19. swift-evolution PR 2750, "Lifetime dependencies" (closed March 2026 as superseded): https://github.com/swiftlang/swift-evolution/pull/2750
20. Swift forums, "Lifetime dependencies and conditionals": https://forums.swift.org/t/lifetime-dependencies-and-conditionals/83594
21. SE-0414, Region-based isolation: https://github.com/swiftlang/swift-evolution/blob/main/proposals/0414-region-based-isolation.md
22. SE-0176, Enforce exclusive access to memory: https://github.com/swiftlang/swift-evolution/blob/main/proposals/0176-enforce-exclusive-access-to-memory.md
23. SE-0377, Parameter ownership modifiers: https://github.com/swiftlang/swift-evolution/blob/main/proposals/0377-parameter-ownership-modifiers.md
24. Racordon, Shabalin, Zheng, Abrahams, Saeta, "Native Implementation of Mutable Value Semantics" (2021): https://arxiv.org/abs/2106.12678
25. Hylo language tour, subscripts: https://docs.hylo-lang.org/language-tour/subscripts
26. Hylo specification: https://github.com/hylo-lang/specification/blob/main/spec.md
27. Mojo manual, origins (lifetimes): https://mojolang.org/docs/manual/values/lifetimes
28. E. Ovadia, "Generational references" (updated 2023-07-09): https://verdagon.dev/blog/generational-references
29. E. Ovadia, "Zero-cost memory safety with Vale regions" (2022-11-14): https://verdagon.dev/blog/zero-cost-memory-safety-regions-overview
30. F. Borretti, "Introducing Austral" (2022-12-28): https://borretti.me/article/introducing-austral
31. F. Borretti, "Second-Class References" (2023-06-12; relays G. Hoare's "The Rust I Wanted Had No Future", whose original 404'd here, [R]): https://borretti.me/article/second-class-references
32. L. Osvald, T. Rompf, "Rust-Like Borrowing with 2nd-Class Values", SCALA'17: https://www.cs.purdue.edu/homes/rompf/papers/osvald-scala17.pdf
33. Wei, Bračevac, Jia, Bao, Rompf, "Polymorphic Reachability Types", POPL 2024: https://www.cs.purdue.edu/homes/rompf/papers/wei-popl24.pdf
34. Lobster, memory management: https://aardappel.github.io/lobster/memory_management.html
35. Reinking, Xie, de Moura, Leijen, "Perceus", PLDI'21 (MSR-TR-2020-42): https://www.microsoft.com/en-us/research/publication/perceus-garbage-free-reference-counting-with-reuse/
36. Grossman, Morrisett, Jim, Hicks, Wang, Cheney, "Region-Based Memory Management in Cyclone", PLDI 2002: https://www.cs.tufts.edu/comp/150BUGS/cyclone-2002.pdf
37. C. Dross, "Using pointers in SPARK" (2019-06-06): https://www.adacore.com/blog/using-pointers-in-spark
38. Carbon, safety design README: https://github.com/carbon-language/carbon-lang/blob/trunk/docs/design/safety/README.md
39. S. Baxter et al., Safe C++ draft D3390: https://safecpp.org/draft.html
40. The Register, "Safe C++ proposal ditched" (2025-09-16): https://theregister.com/2025/09/16/safe_c_proposal_ditched
41. Jung, Jourdan, Krebbers, Dreyer, "RustBelt", POPL 2018: https://plv.mpi-sws.org/rustbelt/popl18/
42. Weiss, Gierczak, Patterson, Ahmed, "Oxide: The Essence of Rust": https://arxiv.org/abs/1903.00982 (authors [R])
43. R. Jung, "Tree Borrows" paper post (PLDI 2025, Villani, Hostert, Dreyer, Jung): https://www.ralfj.de/blog/2025/07/07/tree-borrows-paper.html
44. Inko manual, memory management: https://docs.inko-lang.org/manual/main/getting-started/memory-management
45. Ante blog, "Borrow Checking Zero-Cost Cyclic Mutability" (2026-10-19): https://antelang.org/blog/safe_cyclic_mutability/
46. Ante blog, "Stable, Mutable References" (2025-08-21): https://antelang.org/blog/stable_mutable_refs/
47. slotmap crate documentation: https://docs.rs/slotmap/latest/slotmap/

Local: `F:\Buk\language\borrowing.md` (boundary relation algebra, retention, foreign boundaries);
`F:\Buk\.buk\orchestration\borrow-audit-2026-10\10-diagnosis.md` (RC1-RC7, H1-H12 verdicts).
