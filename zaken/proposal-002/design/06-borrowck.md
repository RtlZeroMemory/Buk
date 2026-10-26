# Zaken engineering design: the borrow checker (BCK)

Status: design for review. Nothing here is implemented, and no number in it
is a measurement. The rules come from [../04-memory.md](../04-memory.md)
§4.3–4.6 and §4.11, with the scope rules of
[../07-concurrency.md](../07-concurrency.md) §7.2 and §7.6. This document
states them as one numbered table, the Zaken-0 construct table, and specifies
the analysis that enforces them. **The table is normative** (D-Q1): where a
chapter's wording differs, the table governs. The gaps found while writing it
are listed under §12 and are all decided (D-28, D-47–D-56, D-65, D-69).

## 1. Purpose and scope

The borrow checker decides, for one MIR function at a time, whether every view
in it is used only while the storage it refers to is alive and not accessed in
a conflicting way. It decides this from the function's MIR, the operation
catalog and the **signatures** of its callees, and nothing else (INV-X-5).

In scope:
1. The view-semantics rule table R1–R27 (§4.1), the Zaken-0 construct table.
   Phase 1 freezes it. Its budget is 30 rows ([../review-notes.md](../review-notes.md),
   "Rule budget").
2. The loan analysis over MIR: loans, loan sets carried by values, places,
   liveness, conflicts, the call-site rules E/G/F/W, the return check,
   two-phase `change` arguments and the reborrowing of exclusive views.
3. The diagnostics ZK0114, ZK0120–ZK0122, ZK0125–ZK0129, ZK0140–ZK0142 and
   ZK0180 (D-69),
   with their JSON `facts`, and the exact `from(...)` fix-it.
4. The hard-case corpus (H1–H23 from 04 §4.11, H24 for decision D-36, and the
   reviewers' counterexamples) and the
   soundness plan: the Zaken-0 calculus, the generated lattice and the dynamic
   oracle.

Non-goals:
- **Type properties.** Kind, Copy-ness, `local`, needs-drop, must-finish and
  `@interior` are produced by `zaken_sema::sig::props` and the pure function
  `zaken_sema::props::instance_props`, whose results `zaken_mir::mono` caches
  (00 §5). BCK reads them.
- **Selecting a signature's dependency.** E1–E4, G and the W1 flow sets are
  computed from signature text by `zaken_sema::sig` (RES). BCK enforces them
  in bodies and applies them at call sites.
- **Moves, initialization and drop elaboration.** These belong to
  `analysis::moves` (ANL). BCK reads `MoveFacts` and the elaborated drops.
- **Must-finish, `try` and task crossing.** `local` and `Shareable` belong to
  ANL (07-analyses). The rule table still states R27's `Shareable` clause,
  because Zaken-0 must, and names ANL as its checker.
- **Runtime checks.** The counted arena handles, `RefCell` flags and
  generational handles are Std code ([12-std](12-std.md)).
- **The dynamic oracle's implementation.** See [08-interp-meta](08-interp-meta.md).
  This document fixes what the oracle must prove about BCK and why the two are
  independent.

## 2. Owner

- Crate `zaken_mir`, module tree `zaken_mir::analysis::borrow`:
  - `places.rs`: the place trie and the overlap test;
  - `loans.rs`: the loan table and loan creation;
  - `holders.rs`: holder selection and loan sets;
  - `liveness.rs`: use- and drop-liveness;
  - `tier1.rs`: the location-insensitive pass;
  - `tier2.rs`: the location-sensitive pass;
  - `calls.rs`: the E/G/F/W call-site rules and W3;
  - `exits.rs`: the return check and the W1 exit check;
  - `scopes.rs`: scope tokens and spawn rules;
  - `diag.rs`: diagnostics, `facts` and the fix-it;
  - `rules.rs`: the rule table as data (`RuleId` R1–R27), generated from
    `rules.toml` like the catalog.
- The diagnostic codes are registered in `zaken_diag` (DIAG). Their text and
  `explain` entries are owned here.
- Review tier: **three reviewers** (00 §10, soundness core). A change to the
  rule table is a design amendment to this document first, at the same tier.

## 3. Interfaces

```rust
// zaken_mir::analysis::borrow
pub fn check_function(cx: &BorrowCx<'_>) -> BorrowOutput;

pub struct BorrowCx<'a> {
    pub body: &'a mir::Body,                // after drop elaboration
    pub catalog: &'a catalog::Catalog,      // OpRow per operation
    pub moves: &'a MoveFacts,               // ANL: init, moves, drop points
    pub sigs: &'a dyn SigLookup,            // callee Signature by DeclId or instance
    pub props: &'a dyn PropsLookup,         // TypeProps / InstanceProps
    pub budget: &'a zaken_base::Budget,
    pub counters: &'a zaken_base::Counters, // "bck.functions", "bck.tier2", "bck.loans"
}

pub struct BorrowOutput { pub facts: LoanFacts, pub diags: Vec<zaken_diag::Diagnostic> }

/// Constructed only inside analysis::borrow (INV-X-3).
pub struct LoanFacts {
    loans: IndexVec<LoanId, Loan>,
    conflicts: Vec<Conflict>,
    computed_deps: Option<ComputedDeps>,  // the body's real return/exit dependency (fix-it, tools)
    tier: Tier,                           // which pass decided the verdict
}

/// Tool query (`zaken query loans-at`): re-runs tier 2 on one function. Same producer.
pub fn loans_at(cx: &BorrowCx<'_>, at: mir::Location) -> Vec<LiveLoanReport>;
```

**Facts read** (00 §5):

| Fact | Producer | What BCK uses |
| --- | --- | --- |
| `Signature` | S3 `sig` | parameter modes; `DepSpec` (R6–R9); `WriteBack` sets (R11); `Passing` (R10); `from` spans for the fix-it |
| `TypeProps`, `InstanceProps` | S3 `sig::props`; `zaken_sema::props::instance_props` (cached by S8 `mono`) | kind, Copy, `has_user_drop`, `may_dangle`, `interior` (R13), `local` |
| `OpRow` | catalog | operand reads, writes, moves, the loans an operation creates and their kind |
| `MoveFacts` | S6 `moves` | maybe-initialized locals at drops; drop points; partial-move state |
| `mir::Body` | S5 `lower` | places, scopes and source scopes, call argument modes, lambdas, `spawn` and scope markers |

The signature-side contract, produced by RES and consumed here:

```rust
// zaken_sema::sig (owned by RES; listed here because BCK depends on its exact meaning)
pub enum DepSpec {
    NotView,                                   // result is not a view kind
    Deps { rule: DepRule, deps: SmallVec<[ParamDep; 2]> },  // E1/E2/E3/declared, plus G entries
    Static,                                    // from()
    Missing,                                   // E4 without from(...): BCK emits ZK0114 with the fix
}
pub enum DepRule { E1, E2, E3, Declared, GOnly }
pub struct ParamDep { pub source: DepSource, pub mode: DepMode, pub via: DepVia }
pub enum DepSource { Param(ParamIdx), FnValue }          // FnValue: rule F
pub enum DepMode { Borrow(LoanKind), Inherit }
pub enum DepVia { Default, FromClause, RuleG, RuleF, Like }
pub struct WriteBack { pub into: ParamIdx, pub flows: SmallVec<[ParamDep; 2]> }   // W1, per change parameter
pub enum Passing { ByValue, ByRef }                       // R10
```

## 4. Data structures

### 4.1 The Zaken-0 construct table (`rules.toml`)

#### Rules

"Checked by" names the single producer of the verdict: SIG (`zaken_sema::sig`,
S3), TYP (body type checking, S4), BCK (this document, S6), ANL (07-analyses,
S6), RT (Std runtime check). Lattice axes are those of §10.2.

| ID | Rule | Governs | Checked by | Lattice axes |
| --- | --- | --- | --- | --- |
| R1 | **Kinds are declared.** Every type has one kind: scalar, owned or view. A type not marked `view` may contain no view-kind field or payload. A `view struct` or `view enum` may hold views, Copy data and owned values (D-36). All its view fields share one dependency set, and its owned fields are dropped with it. `[N]T` has `T`'s kind. A generic instance is a view kind if any type argument is one. | struct, enum, `view struct`, `view enum`, arrays, instances | SIG (ZK0110) | holder, backing |
| R2 | **Copy-ness.** Scalars are Copy. Owned types move unless `@derive(Copy)`. `str`, `[]T`, `view T` and `view any I` are Copy. A function value is Copy only if every capture is Copy and no capture is a `change` view; any other function value is move-only, and a `(A) => R` parameter receives it by look (R8). A view struct or enum is Copy only if every field is Copy and every view is shared. Anything containing a `change` view, a `change` function or an owned non-Copy field is move-only and may not derive Copy. A generic instance is Copy only if the generic is declared Copy and every argument is Copy (OI-1). | every type | SIG (ZK0111); ANL use-after-move | producer, holder |
| R3 | **Static views.** Only literals, `const` items and `embed` results have the types `static str`, `static []T`, `static view T`. Nothing converts into them. A static view is Copy, has an empty loan set and counts as owned for containment. | literals, `const`, `embed`, owned fields | TYP (ZK0112) | backing=static, static-in-owned |
| R4 | **Containment.** A view-kind value lives only in locals, parameters, other views, `Cell`/`RefCell` (R13) and scope children (R27). It never enters an owned struct, a global, a `take` function value or a position bounded by `T: Owned`: escaping generics, `Mutex`, `RwLock`, `Shared`, `AtomicShared` (D-71), `Channel`, `Box[any I]`, `fails` payloads. | fields, globals, bounds | TYP (ZK0113, ZK0130) | holder |
| R5 | **Sources.** A dependency source is a view-kind parameter, an owned parameter passed by look or `change`, a function-typed parameter, or a scalar receiver whose method returns a view. A scalar is otherwise never a source, the `in` allocator never is, and a `take` parameter is one only in inherit mode. | parameters, `from(...)` | SIG (ZK0115) | backing=parameter, passing |
| R6 | **Default dependency (E1–E4).** When the declared result type is a view kind regardless of type arguments, the first match decides. E1: a method depends on `self`. E2: a changeable result with exactly one `change` parameter depends on it. E3: a read-only result with exactly one source depends on it. E4: otherwise `from(...)` is required, and `from()` means static. An `extend T: I` member must match its interface member: equal parameter modes, a dependency covered by the interface's (its sources a subset, inherit only where the interface inherits) and W1 flows (R11) a subset of the interface's with `Self` opaque. | function results, conformances | SIG (ZK0116 for a conformance mismatch); BCK computes the E4 fix (ZK0114) | producer=method/helper, route |
| R7 | **Rule G.** If the result type mentions a type parameter `T`, the result also inherits the sources of every argument whose type mentions `T`. If the result is a view kind only through type parameters, G alone gives the dependency and no `from` is needed. | generic functions | SIG; BCK at calls | producer=generic instance, route=generic |
| R8 | **Rule F.** A call through a function value depends on every source-capable argument (mode by R9), inherits the value's captures, and borrows the function value itself. That borrow is shared for `(A) => R` and `take (A) => R`, and exclusive for `change (A) => R` (OI-2). | calls of function values, lambda bodies | BCK | producer=call through function value, holder=lambda |
| R9 | **Mode.** A dependency is **inherit** only when the source is a view-kind `take` parameter, when R7 or R8 gives it, or when the source's type is a shared view (`str`, `[]T`, `view T`, `view any I`, or a view struct or enum whose view fields are all shared and which owns no non-Copy field) and the result contains no `change` view. `like(self)` declares inherit, and the body is checked against it. Every other dependency is **borrow**: shared for look, exclusive for `change`. That includes anything reached through a `change` view (a reborrow), and anything taken out of an owned value, including an owned field of a view struct (D-36, OI-12). | every dependency | SIG (mode); BCK (enforcement) | producer, holder |
| R10 | **Passing follows the signature.** A look parameter that is a borrow-mode dependency (R6–R9) or a borrow-mode W1 flow (R11), including a Copy receiver, is passed by reference. Every other look parameter is passed by value or by reference according to its size and Copy-ness, never according to the body (OI-3). | parameter passing | SIG (`Passing`); BCK assumes it | passing=by-value Copy receiver |
| R11 | **W1, callee.** A view may flow into a `change` parameter only from an argument whose type the parameter's declared type mentions, or that instantiates a type parameter the parameter's type mentions. At every exit, a `change` parameter holds only its entry sources and the dependencies of such arguments (mode by R9). | `change` parameters | SIG (flow sets); BCK (ZK0127) | holder=`change` param written by callee |
| R12 | **W2, caller.** After a call, the holders behind each `change` argument absorb the dependency of every argument that R11 lets flow into it. These are the places it borrows, not the temporary reborrow. An owned look argument contributes a borrow of its place; a view argument contributes its loans. | call sites | BCK (ZK0121, ZK0120) | holder=list, `change` param |
| R13 | **W3, interior mutability.** Only `Cell` and `RefCell`, declared `@interior` and `local`, may hold a view-kind `T`. Every store into one (a setter whose parameter mentions `T`, or a write through a guard) checks that the stored value's loans are covered by the container's own loans: the same or an enclosing place, with the same or a stronger kind (OI-4). The store also adds the stored loans to the holders behind the receiver, as R12 does, so moving or dropping the container's owner conflicts with them. | `Cell`, `RefCell`, guards | TYP (`T: Owned` on the others, ZK0113); BCK (ZK0128) | interior mutability with view `T` |
| R14 | **Loan creation.** A look or `change` access to a place creates a shared or exclusive loan on that place. Such accesses are argument passing, slicing, `change p`, a borrow-mode call dependency, closure capture and `spawn`. A shared access through a shared view copies that view's loans instead of making a new one. A view built from views takes their loans. The loan of a `change` call argument becomes active only when the call executes (two-phase, OI-5). | borrows, calls | BCK | producer=slice |
| R15 | **Loans are transitive.** A loan on place `p` also carries every loan held by `p`'s value. | nested views | BCK | holder=list, view struct |
| R16 | **Access through a view.** Reading or writing through view `v` is an access to `v`'s target place and to every place in `v`'s loan set, and it is a use of `v`. It conflicts with live loans except those `v` itself holds. | dereference, field and index through views | BCK (ZK0120) | conflict-op |
| R17 | **Liveness.** A loan is live at a point exactly when some value that holds it may still be used on some path from that point. Liveness is non-lexical. A drop is a use only under R23. | all loans | BCK | exit |
| R18 | **Conflict.** An access conflicts with a live loan on an overlapping place when either side is exclusive, or when the access moves or drops the place. Distinct fields are disjoint, distinct enum variants are disjoint, and index projections always overlap. A drop does not reach through a view's dereference. | every access | BCK (ZK0120, ZK0121, ZK0180) | conflict-op, backing |
| R19 | **Exclusive views.** A `change` view, and any value containing one, is move-only. Passing it to a call reborrows it for the call, and a value derived from it borrows it. Only Std `unsafe` code may return several disjoint exclusive views from one call. Those results conflict only with their source. | `change T`, `change []T`, view structs with `change` fields | BCK; ANL (moves) | producer=split, view-struct method over `change` field |
| R20 | **Look downgrades.** A `change` view reached through a look access is read-only. | field access through look | BCK (ZK0122) | route |
| R21 | **No moving out through a borrow.** No value moves out of a place reached through a look or `change` access, including look and `change` parameters. `Replace`, `Swap` and `Take` are the alternatives. | `take p.f`, `return p.f` | ANL `moves` (ZK0151, D-86) | conflict-op=move |
| R22 | **The return check.** At each `return`, the result's loans must be covered by the declared or defaulted dependency, in its mode. Loans of the function's own locals are never covered. A function that builds its returned view inside `unsafe` must declare `from(...)` explicitly. | `return`, lambda results | BCK (ZK0125, ZK0126) | exit=return |
| R23 | **Drop-check.** Drops and `defer` run in one reverse declaration order. Dropping a view-kind value whose type has a user `Drop` uses its loans, unless Std declares that `Drop` `@may_dangle` inside `unsafe` with a reason. `@may_dangle` exempts only type arguments whose drop glue uses no loans (`instance_props` computes `drop_uses_loans`); an instance with such an argument is drop-live as if the exemption were absent. A `take self` method drops the remaining fields without running `Drop`, and may destructure `self` (`let {a, b} = take self`, D-64). No other partial move out of a `Drop` type is allowed. | drops, `defer`, `Drop` | BCK (ZK0129); ANL (ZK0152) | drop=view kind with user `Drop`, exit |
| R24 | **Lambdas.** A lambda's kind is the union of its captures' kinds. A look, `change` or `take` capture creates the matching loan or move. A lambda body receives its environment by look (by `change` for a `change` lambda), so R21 forbids moving a capture out of it, except in a spawn body (the operand of `spawn`, or the lambda passed to `Scope.Spawn`), which receives its environment by `take` and runs exactly once. A lambda that mutates a capture has type `change (A) => R`, which is move-only and called with `change` access. One that captures a `local` value has a `local` function type, which never coerces to a non-`local` one. Only lambdas whose captures are all owned fit `take (A) => R`, which is the only function type that may be stored. A `(A) => R` parameter accepts every non-mutating lambda (OI-6). | lambdas, function types | TYP (ZK0130, ZK0131, ZK0132); BCK (capture loans) | holder=lambda, producer=lambda |
| R25 | **`any I`.** `view any I` is Copy and dispatches only look methods. `change any I` is move-only and dispatches every method. A bare `any I` means `view any I`, except as the type of a `change` parameter (OI-7). An erased value borrows the value it was made from. `Box[any I]` requires an owned concrete type. | interface values | TYP (ZK0131); BCK (loans) | dynamic values |
| R26 | **Allocators and arenas.** The `in` allocator is never a source, and containers keep counted handles: a `Reset` or a scratch exit that meets a nonzero count aborts (RT). `arena.New(look self)` returns a `view T` that borrows the arena (E1), so `Reset(change self)` conflicts with live arena views. An arena element type must be `NoDrop`: no drop glue at all, meaning no user `Drop` anywhere in it and no field that needs dropping. It may be a view kind; R7 makes the result hold the argument's loans and R13 covers its `Cell` stores (OI-8, D-54). | `in`, `Arena`, `mem.Scratch` | BCK (ZK0180); TYP (ZK0170); RT (abort) | backing=arena |
| R27 | **Scopes and tasks.** A child spawned in a `scope` may borrow only places whose owner is declared outside that `scope` expression, and a lambda's own locals count as inside. The scope holds the child's loans until its join, which precedes the block's drops on every exit. A `spawn` inside a lambda refers to the scope enclosing the lambda. `Task[T, E]` borrows its scope and cannot outlive it. `Scope.Spawn` takes only a `take` lambda that `fails Never`. Spawn arguments and captures must be `Shareable`. | `scope`, `spawn`, `Task`, `Scope` | BCK (ZK0140, ZK0141, ZK0142); ANL (ZK0143); TYP | holder=task, scope=locals inside the scope block |

**27 rules; budget 30.** Must-finish propagation through `?T` and `Result`
(N8) is a type property and an ANL analysis, not a view rule. It appears in
§10.1 with ANL as its owner.

#### Rule examples

Statements on one line are separated with `;`. A block end drops its locals.
`s`, `tmp` and `text` are `String`s; `list` is a `List[str]`.

| ID | Accepted | Rejected (code) |
| --- | --- | --- |
| R1 | `view struct GridLayouter { cells: []Cell; rows: List[Row]; cursor: int }` | `struct Compiler { parser: Parser }` (ZK0110) |
| R2 | `let a = word; let b = word` with `word: str` | `@derive(Copy) view struct W { out: change []byte }`, or `@derive(Copy)` on `GridLayouter` (owned `rows`) (ZK0111) |
| R3 | `struct Op { name: static str }; Op{name: "add"}` | `Op{name: line.AsStr()}` (ZK0112) |
| R4 | `var out = List[str].New(); out.Push(w)` | `let m = Mutex[str].New(s.AsStr())` (ZK0113) |
| R5 | `func Bytes(self): []u8` on a Copy `B` | `func F(n: int): str from(n)` (ZK0115) |
| R6 | `func Longer(a: str, b: str): str from(a, b)` | the same without `from` (ZK0114, fix `from(a, b)`) |
| R7 | `let b = Wrap(s.AsStr()); Use(b)` | `var b = Wrap("x"); { let t = String.From("y"); b = Wrap(t.AsStr()) }; Use(b)` (ZK0121) |
| R8 | `let f = take () => s.AsStr(); let v = f(); Print(v)` | N4: `var v = ""; { let f = Mk(); v = f() }; Print(v)` (ZK0121) |
| R9 | `let t = toks.Next()!; let u = toks.Next(); Use(t)` (Tokens over `str`) | F2: `let e = list.Get(0)!; list.Clear(); Use(e)` (ZK0120) |
| R10 | F5: `let v = b.Bytes(); Use(v)` | `func Bytes(self): []u8 { let c = self; return c.d[..] }` (ZK0126) |
| R11 | `func Stash2(change dst: List[str], x: str) { dst.Push(x) }` | `func Stash(change dst: List[str], s: String) { dst.Push(s.AsStr()) }` (ZK0127) |
| R12 | N2: `out.Write(buf); buf.Clear()` | H18: `{ let tmp = String.From("x"); Stash2(change list, tmp.AsStr()) }; Print(list[0])` (ZK0121) |
| R13 | H23: `n.next.Set(m)` with `m = arena.New(…)` | `let c = Cell.New("lit"); { let s = String.From("x"); c.Set(s.AsStr()) }; c.Get()` (ZK0128) |
| R14 | `list.Push(list.Len())` | `let r = change x; Print(x); Use(r)` (ZK0120) |
| R15 | `let v = xs.Get(0)!; Use(v); text.Clear()` (`xs` built from `text`) | `let v = xs.Get(0)!; text.Clear(); Use(v)` (ZK0120) |
| R16 | `let r = change buf[..]; r[0] = 1` | `let r = change buf[..]; let p = r[0..2]; r[0] = 1; Use(p)` (ZK0120) |
| R17 | H1b `GetOrInsert` (04 §4.4) | `let p = m.Get(k)!; m.Insert(k2, 1); Use(p)` (ZK0120) |
| R18 | H8a: `let a = change pt.x; let b = change pt.y; Use(a, b)` | `let a = change v[i]; let b = change v[j]; Use(a, b)` (ZK0120) |
| R19 | H8c: `let (a, b) = span.SplitAt(k); a[0] = b[0]` | F1a: `let a = w.Get(); let b = w.Get(); Use(a)` (ZK0120) |
| R20 | `func Peek(self): []byte { return self.out }` | H13: `func Poke(self) { self.out[0] = 1 }` (ZK0122) |
| R21 | `let old = p.name.Take()` (`name: ?String`) | `let n = take p.name` with `change p: Person` (ZK0151) |
| R22 | `Index.Get` returning `self.words[i].AsStr()` (E1) | `func First(a: str, b: str): str from(a) { return b }` (ZK0125, fix `from(a, b)`) |
| R23 | `var xs = List[str].New(); let s = String.From("x"); xs.Push(s.AsStr())` (`List` drop is `@may_dangle`) | H22: a user-`Drop` view struct `g` declared before its source `s`, holding `s.AsStr()` (ZK0129) |
| R24 | `names.SortBy((n) => n.Len())` | `bus.On((e) => { count += 1 })` (ZK0130) |
| R25 | `func Log(change out: any Writer, line: str)` | N6: `let w: any Writer = file; let w2 = w; w.Write(b)` (ZK0131) |
| R26 | H23 arena graph through `Cell[?view Node]` | H9: `let n = arena.New(Node{}); arena.Reset(); Visit(n)` (ZK0180); N7 (ZK0170) |
| R27 | H5b: `let buf = …; scope { spawn Fill(change buf) }` | F8: `scope { let buf = …; spawn Use(change buf) }` (ZK0141); N3 (ZK0140) |

### 4.2 Analysis data structures

All per-function data lives in one `zaken_base::Arena` that is dropped when
the function's check ends. IDs are `u32` newtypes. Nothing in the hot path
allocates per statement (REQ-BCK-6).

```rust
pub struct LoanId(u32);
pub struct HolderId(u32);       // a MIR local that can carry loans
pub struct PointId(u32);        // a statement index in reverse postorder (RPO) numbering
pub struct TrieNodeId(u32);

pub enum LoanKind { Shared, Exclusive, Source, Region }
// Source: the synthetic entry loan Src(p) of a parameter. It never conflicts; return and exit checks use it.
// Region: the scope token's own loan, held by Task values (R27).

pub struct Loan {
    pub place: mir::PlaceId,     // MIR-interned place: base local plus a projection list
    pub kind: LoanKind,
    pub origin: LoanOrigin,
    pub at: mir::Location,
    pub two_phase: bool,         // a change argument reserved until its call (R14)
}

pub enum LoanOrigin {
    Borrow,                                    // `look`/`change` access, slicing, `change p`
    CallDep { callee: CalleeRef, param: ParamIdx, via: DepVia },   // R6–R9
    WriteBack { callee: CalleeRef, into: ParamIdx, from: ParamIdx }, // R12
    Capture { lambda: mir::LambdaId, index: u16 },                  // R24
    FnValue { call: mir::Location },                                 // R8
    Spawn { scope: mir::ScopeId },                                   // R27
    Param(ParamIdx),                                                 // Src(p)
    ScopeToken(mir::ScopeId),                                        // R27
}
```

**Loan sets.** `LoanSet = ChunkedBitSet<LoanId>`. Chunks of 2,048 bits are
either all zeros, all ones or mixed, and each mixed chunk is a boxed array
inside the function arena. Functions with fewer than 128 loans use a fixed
two-word inline set. Loans are numbered in RPO order of their creating
statement, so a function's loans are dense from 0.

**Holders.** A holder is a MIR local whose type can carry loans: a view kind,
a type mentioning a type parameter, an `@interior` container of a view `T`, a
function type, `Task`, or a scope token. There is **one loan set per holder**,
not per field. Owned structs hold no views (R1), and the fields of a view
struct share one dependency set (04 §4.5), so this loses no precision the
rules grant. Locals of scalar or owned non-generic types are not holders; they
are only places.

**Places.** MIR interns places as `(base: Local, proj: ProjListId)`, with
projections `Field(FieldIdx)`, `Variant(VariantIdx)`, `Deref`, `Index` and
`Subslice` (owned by 05-mir). BCK adds a **place trie** per function:

```rust
struct TrieNode {
    key: ProjKey,                 // Field(i) | Variant(i) | Deref | AnyIndex
    parent: TrieNodeId,
    first_child: TrieNodeId,
    next_sibling: TrieNodeId,
    loans: SmallVec<[LoanId; 2]>, // loans whose place ends at this node
    deref_of_view: bool,          // this Deref goes through a view (drops stop here, R18)
}
```

`Index` and `Subslice` share the key `AnyIndex`, so all index projections
overlap (R18). The query `overlapping(q)` returns the loans at every ancestor
of `q`'s node, which are prefixes, plus every loan in `q`'s subtree. Siblings
with different `Field` or `Variant` keys are disjoint. The query costs
O(depth(q) + loans found). `drop_overlapping(q)` is the same query, except
that the subtree walk does not descend below a node with `deref_of_view`.

**Liveness.** `LiveSets` holds, per block, the live-in sets over holders as a
`BitSet<HolderId>`, in two flavours. **Use-live** means a later read may
happen. **Drop-live** means only a later drop that uses the holder's loans may
happen (R23); that is the case when the type has a user `Drop` without
`@may_dangle`. Liveness inside a block is recomputed by one backward scan when
needed.

**Holds.** Tier 1 keeps `may: IndexVec<HolderId, LoanSet>` and
`must: IndexVec<HolderId, LoanSet>` for the whole function. Tier 2 keeps,
per block entry, a `HoldMap`: a sorted vector of `(HolderId, LoanSet)` with
empty sets omitted.

**Scope tokens.** Each `scope` expression in MIR has a token local `t_s`. It
is a holder, live from `ScopeEnter` to `ScopeJoin` on every edge, and its
storage ends right after the join.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-BCK-1 | The rule table has at most 30 rows. Every BCK diagnostic carries exactly one `RuleId`, and every rule has at least one accepted and one rejected corpus case. | Repository check counts `rules.toml`; the corpus runner maps codes to rules |
| INV-BCK-2 | **Tier 1 over-approximates tier 2.** Every conflict, return error and exit error that tier 2 reports, tier 1 also reports. | Debug mode runs both passes on the whole corpus and lattice and compares them |
| INV-BCK-3 | **Exclusive uniqueness.** At every point, if two holders both hold an exclusive loan `L` and both are live, then one of them also holds a live reborrow loan on a place rooted at the other, or both came from one Std `unsafe` multi-result call (R19). | Debug assertion in tier 2 over the corpus and lattice |
| INV-BCK-4 | BCK reads callee **signatures** only, never another body (INV-X-5). Lambda bodies are checked with their enclosing function. | Query-dependency instrumentation |
| INV-BCK-5 | No match on `MirOp`. Transfer functions are driven by `OpRow` fields. No catch-all arm appears over `mir::StatementKind` or `TerminatorKind` (INV-X-4). | The source lint |
| INV-BCK-6 | Deterministic: loans are numbered in RPO order, diagnostics are sorted by (span, code), and no hash-map iteration reaches output (INV-X-1). | Double-run and randomized-thread tests |
| INV-BCK-7 | `Source` loans never conflict. `Region` loans conflict only with the token's storage end. | Unit tests on the transfer table |
| INV-BCK-8 | Every program BCK accepts, in the corpus and the lattice, runs with the verdict `Clean`, or its expected `Abort`, under the oracle ([08](08-interp-meta.md) §7.4; the oracle's sensitivity is INV-INT-3). | The oracle harness (TEST) |
| INV-BCK-9 | For an accepted function, the `ComputedDeps` of its returns and `change`-parameter exits are covered by its `DepSpec` and `WriteBack`. | Debug mode over the corpus |
| INV-BCK-10 | The `from(...)` fix-it is exact and verified: re-checking the function with it applied removes ZK0114 or ZK0125 and adds no diagnostic in that function. Applying it twice changes nothing. | The fix-it harness (AF-C3) |
| INV-BCK-11 | BCK never reads a kind or property it computed itself. Every type property comes from `PropsLookup`. | Architecture test (INV-X-3) |
| INV-BCK-12 | BCK output is a function of (MIR hash, the signature `api` hashes read, the property hashes read, the catalog version). | Key-completeness test (INV-X-2) |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-BCK-1 | Every case in §10.1 gets its stated verdict and code. | 100% of `tests/corpus/borrow/hard/` |
| REQ-BCK-2 | No unsound acceptance in the lattice. | 0 oracle violations among accepted lattice programs at M1 (toy IR) and M3 (real MIR) |
| REQ-BCK-3 | No unexplained false rejection. Every lattice cell whose expectation is "accept" and which BCK rejects is a bug, or a loss listed in 04 §4.9. | 0 unexplained cells |
| REQ-BCK-4 | Speed. Tier 1 runs in ≤ 1 µs per MIR statement on average, and tier 2 in ≤ 10 µs per statement for the functions where it runs. | Benchmark harness, generated 100K-line programs |
| REQ-BCK-5 | Tier 2 runs on ≤ 5% of the functions of an accepted program. | `bck.tier2 / bck.functions` counters, E-suite |
| REQ-BCK-6 | Memory. Peak transient memory is ≤ 64 bytes per MIR statement plus 1 bit per (loan × point) for the loan-liveness matrix, with no per-statement heap allocation. | Allocation counters |
| REQ-BCK-7 | The 10,000-statement pathology fixture ([../12-performance.md](../12-performance.md) §12.6) checks in ≤ 20 ms on one core. | Benchmark fixture |
| REQ-BCK-8 | Every BCK diagnostic carries `facts` with `place`, `loanKind`, `conflict`, `loanCreatedBy` and `loanLiveUntil`, plus `rule`, where the fields apply. | JSON schema test over the compile-fail corpus |
| REQ-BCK-9 | ZK0114 and ZK0125 carry a machine-applicable `from(...)` fix whenever no loan of a local reaches the return. | The fix-it harness |
| REQ-BCK-10 | Incremental behaviour. An E2 edit re-runs BCK on one function. An E6 edit to a `from` clause re-runs BCK only on bodies whose read-set holds that signature. | E2/E6 work-count invariants |

**Derivation of REQ-BCK-4.** T1 asks for ≥ 50K lines/s per core for the whole
front end, which is 20 µs per line. MIR for typical code has about 2–3
statements per line. Giving BCK at most 10% of the front-end budget leaves
2 µs per line, or ≤ 1 µs per statement on average. Tier 2 may cost ten times
that, because REQ-BCK-5 bounds how often it runs. The 10,000-statement fixture
has at most a few thousand loans. Its loan-liveness matrix is about 10⁴ × 3·10³
bits, roughly 3.75 MB, and the scans are word-parallel, so 20 ms is the bound.

## 7. Algorithms

### 7.1 Setup (one linear pass)

1. Number the points in RPO. Build the place trie from every place that a
   catalog row marks as borrowed, written, moved or dropped.
2. Select the holders (§4.2).
3. Create `Src(p)` (kind `Source`, place `p`) for every source-capable
   parameter (R5). The entry holds of `p` are `{Src(p)}`.
4. Walk the statements in RPO and **create the loans** from the catalog rows:
   - a `Borrow { kind, place }` row gives one loan, two-phase when it is a
     `change` argument;
   - a call gives the loans of §7.5;
   - a capture gives one loan per look or `change` capture;
   - a `Spawn` gives the spawn loans;
   - a `ScopeEnter` gives a `Region` loan for each `Task` produced in that
     scope.
   A shared access through a shared view (R14) creates no loan; its result
   copies the view's holds.

The cost is O(statements + places · depth).

### 7.2 Transfer functions

The rows below are the semantics of each catalog effect class. The catalog
row of an operation lists its effect classes, and BCK has no per-operation
code (INV-BCK-5).

| Effect class | Holds update | Access checked (§7.4) |
| --- | --- | --- |
| `Assign(dst, rvalue)` to a whole holder | `holds[dst] := loans(rvalue)`: a strong update in tier 2, a union in tier 1 | reads of the operands |
| `Assign` to a projection of a holder (`dst.f = v`, `dst[i] = v`, `*dst = v`) | `holds[base(dst)] ∪= loans(v)`, a weak update; through a view, also into the holders of the places in that view's loan set (assignment through a view behaves like R12 inside the body) | exclusive access to `dst` (R16) |
| `Borrow(kind, p)` | the new value holds `{L} ∪ holds[base(p)]` (R15) | shared or exclusive access to `p`, deferred for a two-phase loan |
| `Copy(p)`, `Move(p)` | the destination takes `holds[base(p)]` | read of `p`; for `Move`, a move of `p` (R18), and R21 if `p` has a `Deref` or is a look/`change` parameter |
| `Call` | §7.5 | the argument accesses, then activation of the two-phase loans |
| `Drop(p)`, `StorageDead(p)` | none | drop of `p` through `drop_overlapping` (R18) |
| `Capture(lambda, mode, p)` | the lambda value holds the capture loans and the captured value's holds | access to `p` in the capture mode |
| `Spawn(scope, call)` | `holds[t_s] ∪= loans of the call's arguments and captures`; the resulting `Task` holds `{Region(t_s)}` | R27 owner check (§7.7) |
| `ScopeJoin(t_s)` | none (a use of `t_s`) | none |
| `Return(v)` | none | the return check (§7.6) |

### 7.3 Liveness

Use- and drop-liveness are a standard backward gen/kill dataflow over holders,
O(blocks · holders / 64) per iteration, and converge in loop-nesting depth
plus two iterations over the RPO. A call's argument temporaries die at the
call unless the call's result holds their loans, because those loans then live
in the result's holder (R17). `ScopeJoin` is a use of `t_s` on every exit
edge, because MIR lowering places the join on every exit before the block's
drops (05-mir, RT).

### 7.4 Tier 1: location-insensitive (the fast path)

Tier 1 is the Polonius "location-insensitive" idea without region variables.
1. **May-holds.** Solve the subset constraints of §7.2 flow-insensitively: an
   assignment `dst := v` gives `may[dst] ⊇ loans(v)`. The worklist runs over
   holders, with each `LoanSet` union counted as one step. The cost is
   O(constraints · loans / 64) per pass. The constraint graph is acyclic
   except across loops, so it usually converges in two passes.
2. **Must-holds.** For a holder with exactly one definition, `must = may`. For
   every other holder, `must = ∅`. This is sound, because a must-hold is held
   wherever the holder is live and defined.
3. **Loan liveness.** `live(L) = ⋃ { live(h) | L ∈ may[h] }`, as a bitset over
   points. It is computed per holder with one OR of the holder's live points
   into each loan it may hold. The cost is O(holders · loans-held · points /
   64), which is the matrix that REQ-BCK-6 budgets.
4. **Checks.** For each access at point `x` to place `q`, take
   `overlapping(q)` (or `drop_overlapping`). Each loan `L` in it that is
   live at `x` and conflicts by R18 is reported, unless `L ∈ must[v]` for the
   view `v` that the access goes through (R16). Run the return and exit checks
   of §7.6 with `may` sets.
5. **Verdict.** No report means accept, and BCK is done. Any report means BCK
   runs tier 2 on this function. Only tier-2 reports become diagnostics. By
   INV-BCK-2, a tier-1 acceptance is a tier-2 acceptance.

The exclusion in step 4 uses `must`, never `may`. Excluding loans from the
larger set could hide a conflict and break INV-BCK-2. This is the one place
where a careless tier 1 would be unsound.

### 7.5 Call-site rules (R6–R12)

For a call `dst = f(a₁ … aₙ)` with signature `S`:
1. **Arguments.**
   - A look argument passed by reference (R10) is a shared access to its
     place.
   - A `change` argument creates a reserved exclusive loan `Rᵢ` on its place.
   - A `take` argument is a move.
2. **Activation (two-phase).** At the call point every `Rᵢ` activates, and an
   exclusive access to each `change` place is checked against the loans live
   **at the call**. Between creation and activation, `Rᵢ` acts as a shared
   loan. Only the loan that the `change` marker of this argument creates is
   two-phase. A named `change` view passed on is reborrowed at the call
   (R19).
3. **The result.** For each `ParamDep { source, mode }` in `S.dep`:
   - `Borrow(k)` from an argument `aᵢ` makes the result hold `aᵢ`'s argument
     loan. For a `change` parameter that is `Rᵢ`. For a look parameter it is a
     fresh shared `CallDep` loan on `aᵢ`'s place. The result also holds
     `holds[aᵢ]`, by R15.
   - `Inherit` makes the result hold `holds[aᵢ]`.
   - `FnValue` (R8) makes the result hold a fresh `FnValue` loan on the callee
     local, shared or exclusive by its function kind, plus `holds[f]`.
4. **W2.** For each `WriteBack { into: c, flows }` and each flow `(aⱼ, mode)`,
   BCK computes the holders behind `c`:
   - the base holder of `c`'s argument place;
   - when that argument is itself a view value, the base holders of the places
     of its exclusive loans, recursively.

   Each of these holders absorbs the flow: for `Borrow`, a fresh shared
   `WriteBack` loan on `aⱼ`'s place plus `holds[aⱼ]`; for `Inherit`,
   `holds[aⱼ]`. So `Fill(change arr[..], tmp.AsStr())` makes the holder `arr`
   depend on `tmp` (F3d).
5. **W3.** If the callee is a method of an `@interior` type and a parameter
   mentions its `T`, BCK checks `covered(holds[aⱼ], holds[base(receiver)])`.
   Here `covered(A, B)` holds when every `a ∈ A` is in `B`, or some `b ∈ B`
   has `place(b)` a prefix of `place(a)` and `kind(b) ⊒ kind(a)`, where
   Exclusive ⊒ Shared and `Src(p)` is covered by `Src(p)`. A failure is
   ZK0128. A write through a guard of such a container is checked the same
   way, against the container that the guard's loan names.
6. **Generic calls.** The rule-G entries are already in `S.dep` as `Inherit`
   (SIG). BCK does not look at type arguments.

### 7.6 The return check and the W1 exit check (R11, R22)

At `Return(v)`, every `a ∈ holds[v]` must be covered by the dependency:
- `Src(p)` is covered by any entry for `p`;
- a `Shared` or `Exclusive` loan on a place rooted at a parameter `p` (by
  reference, or through `p`'s `Deref`) is covered by `Borrow(k)` for `p` with
  `k ⊒ kind(a)`. An `Inherit` entry does not cover it;
- a loan rooted at a non-parameter local is never covered (ZK0126);
- with `DepSpec::Static`, only an empty set passes.

At every exit, for each `change` parameter `c`, `holds[c]` must be covered by
`{Src(c)}` plus `WriteBack(c).flows`, checked the same way (ZK0127). Lambda
bodies use R8 as their dependency: every source-capable parameter, plus
`Borrow` of the environment.

**Computed dependencies** (`ComputedDeps`). For each return, BCK collects the
parameters whose `Src`, or whose rooted loans, occur in `holds[v]`. Their
union over every return is the dependency the body really has.

### 7.7 Scopes (R27)

At a `Spawn` in scope `s`, every loan the child receives is checked first. Its
place's base local must be declared outside `s`'s source scope, otherwise
ZK0141. A lambda's parameters and locals have source scopes inside every
scope that encloses the lambda's definition. Then the loans are absorbed into
`t_s`. Because `t_s` stays use-live until `ScopeJoin`, a `change` loan given
to one child conflicts with every other access until the join (ZK0140, which
renders ZK0120's facts with the scope as holder). A lambda that contains a
`spawn` is treated, when it is created, as spawning with all its captures, so
its captures' loans join `t_s` at that point. `StorageDead(t_s)` after the
join conflicts with a live `Region` loan, that is a `Task` used after its
scope (ZK0142).

### 7.8 Tier 2: location-sensitive (the specification pass)

Tier 2 is a forward dataflow whose state is a `HoldMap`. It uses the
transfers of §7.2 with strong updates for whole-holder assignments, and union
at joins. The lattice is finite (holders × loans) and the transfers are
monotone, so it converges. For loops it takes at most loop depth + 2 passes in
RPO, and each pass costs O(statements + Σ|changed sets| / 64).

Then:
- a loan `L` is live at `x` iff some holder `h` is use-live, or drop-live, at
  `x` with `L ∈ holds_x(h)`;
- the exclusion in R16 uses `holds_x(v)` exactly;
- the checks of §7.4 step 4 and §7.6 run with the exact sets.

Tier 2 is the executable form of the rule table. Its reports are the
diagnostics. Tier 1 exists only to skip tier 2 on the many functions where
nothing conflicts.

### 7.9 Reborrowing exclusive views

`change *r`, `change r[..]`, and any value derived through a `change` view
(R9, R19), creates a loan on a place under `r`'s `Deref`, together with
`holds[r]`. While that loan is live:
- reading or writing `r` itself is an access to `r`, which overlaps `r.*`, so
  it conflicts;
- moving `r` conflicts (R18), because a move reaches through the `Deref`.

Dropping `r` does not conflict, because a drop stops at a view's `Deref`. The
reborrowed view still points at the original target, which is alive. Passing
`r` to a `change` parameter reborrows it for the call, and the reborrow dies
when the call returns unless the result keeps it (E2/E1). This is what makes
F1 fail: each `w.Get()` takes a fresh exclusive loan on `w`, and the first is
still held by `a`.

### 7.10 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| NLL regions with outlives constraints | They need region variables and variance. NLL problem case #3 then needs Polonius anyway. Values carrying loan sets have neither problem (04 §4.4). |
| Full Polonius in datalog | It is location-sensitive everywhere, and its cost was the reason rustc delayed it for years. The tiered design keeps the fast path. |
| A union default for E4 | It is sound but silent, and it reports at the caller, far from the cause (04 §4.3). |
| Boundary facts inferred from bodies (Buk, M-A) | That is a body edit changing callers, Buk's main cost. It is excluded by D1. |
| One loan set per field | It buys precision the rules do not grant (one dependency set per view value) at a large memory cost. |
| Untyped write-back | It is unsound, or it freezes every buffer passed to `Write` (review N2). |

### 7.11 Diagnostics

#### 7.11.1 Codes

| Code | Meaning | Rule | Producer |
| --- | --- | --- | --- |
| ZK0110 | An owned type holds a view-kind field or payload | R1, R4 | SIG |
| ZK0111 | `@derive(Copy)` on a type with a `change` view or `change` function | R2 | SIG |
| ZK0112 | A non-static value where a `static` view is required | R3 | TYP |
| ZK0113 | A view kind where `T: Owned` is required | R4, R13 | TYP |
| ZK0114 | The dependency of a view result needs `from(...)` (E4); the fix gives the exact set | R6 | BCK (SIG marks `Missing`) |
| ZK0115 | `from(...)` names a parameter that cannot be a source | R5 | SIG |
| ZK0120 | An access conflicts with a live loan | R14–R19 | BCK |
| ZK0121 | A place is moved or dropped while a live value borrows it | R12, R18 | BCK |
| ZK0122 | A write or `change` access through a read-only view | R20 | BCK |
| ZK0123 | Retired (D-86): a move out through a borrow is ZK0151, reported by `moves` (07) | R21 | — |
| ZK0152 | A partial move out of a type with `Drop` (owned by ANL's moves block, D-69) | R23 | ANL |
| ZK0125 | The returned view is not covered by the dependency; the fix gives the exact `from(...)` | R22 | BCK |
| ZK0126 | The returned view borrows a local of the function | R22 | BCK |
| ZK0127 | A `change` parameter holds, at exit, a view that W1 does not allow | R11 | BCK |
| ZK0128 | A stored view is not covered by the interior container's loans | R13 | BCK |
| ZK0129 | A source is dropped while a user `Drop` of a view still needs it (drop-check, D-69) | R23 | BCK |
| ZK0130 | A borrowing lambda where an owned function type is required | R4, R24 | TYP |
| ZK0131 | A `change` method or `change` function used through a read-only value (`view any I`, `(A) => R`) | R24, R25 | TYP |
| ZK0132 | A `local` function type coerced to a non-`local` one | R24 | TYP |
| ZK0140 | A child task's loan conflicts within the scope region | R27 | BCK |
| ZK0141 | A child task borrows a place whose owner is declared inside the scope | R27 | BCK |
| ZK0142 | A `Task` is used after its scope's join | R27 | BCK |
| ZK0143 | A `local` value crosses a task boundary | R27 | ANL |
| ZK0170 | An arena element type has a user `Drop` | R26 | TYP |
| ZK0180 | Exclusive access to an allocator while its views are live | R26, R18 | BCK |

**ZK0180 is a rendering of ZK0120**, with the same `facts` and the same rule
check. BCK emits it instead of ZK0120 when the conflicting place's type
conforms to the `Allocator` lang item, because the help text differs: copy the
node out, or finish before the reset. ZK0140 relates to ZK0120 in the same
way, for loans held by a scope token. The class count is unchanged.

#### 7.11.2 `facts` fields

| Field | Values |
| --- | --- |
| `place` | the conflicting place, rendered (`list`, `w.out`, `arena`) |
| `loanKind` | `shared`, `change` (exclusive), `region` |
| `conflict` | `read`, `write`, `change`, `move`, `drop`, `store`, `return`, `exit`, `spawn` |
| `loanCreatedBy` | `borrow`, `slice`, `call:<Callee>(<param>)`, `write-back:<Callee>(<into>←<from>)`, `capture:<lambda>`, `fn-value-call`, `for-iterator`, `spawn`, `reborrow` |
| `loanLiveUntil` | `line:col` of the last use that keeps the loan live on the reported path |
| `holder` | the live value that holds the loan |
| `rule` | `R1`–`R27` |
| `dependency` | for ZK0114/0125/0127: the declared and the computed sets |

The secondary spans are the loan's creation, the holder's binding and the
last use. They are taken from the tier-2 path that witnesses liveness: the
first path in RPO from the access to a use of the holder.

#### 7.11.3 Example renderings

```
error[ZK0120]: `list.Clear()` needs exclusive access to `list`, but `e` still borrows it   [R9]
  --> src/a.zk:3:5
2 |     let e = list.Get(0)!          -- `list.Get` borrows `list` (E1, owned receiver)
3 |     list.Clear()
  |     ^^^^^^^^^^^^ exclusive access here
4 |     Use(e)                        -- `e` is used here
  = help: copy the element first: `let e = String.From(list.Get(0)!)`, or use `e` before the clear
```

```
error[ZK0121]: `tmp` is dropped while `list` still depends on it                          [R12]
  --> src/b.zk:4:5
3 |     Stash2(change list, tmp.AsStr())  -- `Stash2` may store its `x` into `dst` (W1: `List[str]` mentions `str`)
4 | }
  | ^ `tmp` dropped here
5 | Print(list[0])                        -- `list` is used here
```

```
error[ZK0125]: the result of `First` may view `b`, but its dependency is `from(a)`        [R22]
  --> src/c.zk:1:41
  = fix (machine-applicable): from(a, b)
```

```
error[ZK0127]: `Stash` stores a view of `s` into `dst`, but `List[str]` does not mention `String`   [R11]
  --> src/d.zk:2:14
  = help: take a `str` parameter (`func Stash(change dst: List[str], s: str)`), or store an owned copy (`List[String]`)
```

```
error[ZK0128]: `c` cannot hold a view of `s`: `c` was created from static storage           [R13]
  --> src/e.zk:2:39
  = help: `Cell[T]` is invariant; store a `String`, or create the cell from a view that outlives `s`
```

```
error[ZK0141]: the child task borrows `buf`, which is declared inside the `scope`          [R27]
  --> src/f.zk:3:26
  = help: declare `buf` before the `scope`, or move it into the child with `take buf`
```

```
error[ZK0129]: `s` is dropped while `g` still needs it: `Guard`'s `Drop` reads its view   [R23]
  --> src/g.zk:6:1
  = help: declare `s` before `g`, so that `g` is dropped first
```

#### 7.11.4 The exact `from(...)` fix-it

1. Run tier 2 on the body against the **union** of all sources. This is
   internal and never reported, and it is the M-A union default, used only to
   compute the fix.
2. Collect `ComputedDeps` (§7.6) over every return.
   - If any return holds a loan rooted at a local, there is no fix, and the
     diagnostic is ZK0126.
   - If every return holds only an empty set, the fix is `from()`.
   - Otherwise the fix is `from(p₁, …, pₖ)`, with parameters in declaration
     order. The modes follow from R9 and are never written.
3. **Verify.** Re-run BCK on this one function with the amended signature. The
   fix is emitted as machine-applicable only if the diagnostic disappears and
   no new diagnostic appears in the function. Otherwise it goes to
   `alternatives` (INV-BCK-10).
4. Callers re-check through the ordinary E6 invalidation. A caller that the
   wider dependency now rejects gets its own diagnostic. That is the honest
   cost of the fix, and it is shown in the `alternatives` text.

While ZK0114 is unresolved, callers are checked with the union dependency, so
one missing `from` produces one error, not a cascade.

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-BCK-1 | BCK accepts a program that violates memory safety: a missing loan, a wrong mode, a wrong overlap or a wrong exclusion | wrong code | The oracle on corpus and lattice (INV-BCK-8); INV-BCK-3 assertions | Stop the line, and add a regression in the same change. A second defect of the same class means a rule-table amendment, not a route fix (00 §10). |
| FAIL-BCK-2 | Tier 1 hides a conflict that tier 2 would report, for example an R16 exclusion taken from `may` | wrong code | INV-BCK-2 comparison in debug mode | Fix tier 1. Tier 2 is the specification. |
| FAIL-BCK-3 | A catalog row declares the wrong loans or effects, and BCK believes it | wrong code | The oracle's catalog observer (08 INV-INT-4) | Fix the row (05-mir); regression |
| FAIL-BCK-4 | BCK rejects a program the rules accept | false rejection | Must-accept corpus; lattice expectations; flagship friction log | Fix, or record the case as a 04 §4.9 loss through an amendment |
| FAIL-BCK-5 | A route fix: a special case for one Std function or one syntactic shape is added instead of a rule (Buk's audit RC1/RC2) | false rejection or wrong code over time | Review checklist; every diagnostic carries one `RuleId` (INV-BCK-1) | Reject the change, and write a design amendment |
| FAIL-BCK-6 | Unexpected MIR shape, for example a new projection or effect class | internal error | Fuzzing of MIR shapes; exhaustive effect-class tables | Regression in the same change (INV-X-7) |
| FAIL-BCK-7 | Tier 2 is too slow on huge functions, or tier 2 runs too often | performance cliff | REQ-BCK-4/5/7 counters on the E-suite and the pathology fixtures | Sparse sets, a better tier-1 `must`, or a better holder choice. Never a rejection for size. |
| FAIL-BCK-8 | The `from(...)` fix-it is wrong or not idempotent | false rejection (an agent loop) | The fix-it harness (INV-BCK-10) | The fix is demoted to `alternatives` until repaired |
| FAIL-BCK-9 | Diagnostic order or text varies between runs | internal (determinism) | Double-run test (INV-BCK-6) | Fix the iteration order |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-BCK-M0-1 | M0 | This rule table as a first draft, and `rules.toml` with R1–R27 | The repository check counts ≤ 30 rows |
| DEL-BCK-M0-2 | M0 | ZK01xx codes registered in `zaken_diag`, with `explain` stubs | The code-budget check passes |
| DEL-BCK-M1-1 | M1 | The Zaken-0 rule table **frozen** (§12 is closed by D-28, D-47–D-56 and D-69), after the third semantics review (review-notes, "Round 3") | Owner ratification; ≤ 30 rows |
| DEL-BCK-M1-2 | M1 | A prototype checker (tiers 1 and 2) over the toy IR, with the same module split as §2 | §10.1 verdicts at 100%; INV-BCK-2 and INV-BCK-3 hold |
| DEL-BCK-M1-3 | M1 | `lattice/expect.toml`, and a lattice run under the toy oracle | 0 unsound acceptances; every false rejection triaged |
| DEL-BCK-M2-1 | M2 | Place trie, loan table and liveness on real MIR types; the `DepSpec`/`WriteBack` contract agreed with RES | Unit tests; RES and BCK reviewers both sign |
| DEL-BCK-M3-1 | M3 | Full BCK on real MIR (tiers 1 and 2, calls, exits, scopes) | REQ-BCK-1 to REQ-BCK-5 |
| DEL-BCK-M3-2 | M3 | Diagnostics with `facts`, and the verified `from` fix-it | REQ-BCK-8 and REQ-BCK-9; the fix-it harness is green |
| DEL-BCK-M3-3 | M3 | The lattice and the oracle on real MIR | REQ-BCK-2 at M3; T1–T3 met with BCK included |
| DEL-BCK-M4-1 | M4 | Std layer 1 checked; every `@may_dangle` and `@interior` in Std audited with a reason | Oracle runs Std's tests clean |
| DEL-BCK-M4-2 | M4 | Flagship 1 borrow-friction log, with each entry naming a rule | No entry older than two milestones |
| DEL-BCK-M5-1 | M5 | `loans-at` query; BCK over generated code (`.zaken/gen`) | Query tests; derive and splice corpus |
| DEL-BCK-M6-1 | M6 | Daemon incremental BCK and editor latency | T11 met with BCK in the path |
| DEL-BCK-M7-1 | M7 | Lean mechanization of Zaken-0 with every formal rule citing its row | Proof checked in CI; the table is frozen for the edition |

## 10. Tests

### 10.1 Hard cases and counterexamples

Every row is one corpus file under `tests/corpus/borrow/hard/` with a header
expectation (`// expect: error ZK0120 @ L:C` or `// expect: run 0`). "Abort"
means the run must abort with the named runtime check, and the oracle must
report no violation.

| Case | Program (short) | Verdict | Rules | File |
| --- | --- | --- | --- | --- |
| H1a | `Longer(a, b)` returning either | accept with `from(a, b)`; ZK0114 with fix without it | R6 | `h01a-longer.zk` |
| H1b | `GetOrInsert` (NLL #3) | accept | R17 | `h01b-get-or-insert.zk` |
| H2 | struct holding a view, returned | accept as `view struct`; ZK0110 as owned | R1, R4 | `h02-view-struct.zk` |
| H3 | `for x in list { list.Push(x) }` | ZK0120; index loop accepted | R14, R18 | `h03-iter-mutate.zk` |
| H4a | `ForEach` with a borrowing lambda | accept | R24 | `h04a-foreach.zk` |
| H4b | stored callback capturing a local | ZK0130; accepted with `take` or `Shared[Cell[T]]` | R4, R24 | `h04b-callback.zk` |
| H5a | view held across a blocking call | accept | R17 | `h05a-blocking.zk` |
| H5b | child borrowing a parent local | accept in `scope`; ZK0130 through `s.Spawn` | R27 | `h05b-scope-borrow.zk` |
| H6 | graph with parent views | ZK0110; `Pool`/`Handle` and arena views accepted | R1, R26 | `h06-graph.zk` |
| H7 | self-referential value | ZK0110; range plus accessor accepted | R1 | `h07-selfref.zk` |
| H8a | two `change` borrows of distinct fields | accept | R18 | `h08a-fields.zk` |
| H8b | same through two `change self` methods | ZK0120; `SplitXY` accepted | R6, R18 | `h08b-methods.zk` |
| H8c | `SplitAt`, `GetDisjointMut(i, j)` | accept | R19 | `h08c-split.zk` |
| H9 | arena view used after `Reset` | ZK0180 | R26 | `h09-arena-reset.zk` |
| H9b | arena-backed list escaping a scratch scope | abort | R26 | `h09b-scratch.zk` |
| H10a | `Map.Get`, `List.GetMut`, entry API | accept | R6 | `h10a-get.zk` |
| H10b | slice-iterator items kept after the loop | accept | R9 (`like(self)`) | `h10b-iter-keep.zk` |
| H10c | line-reader items kept after the next call | ZK0120; `ToOwnedList` accepted | R6 (E1), R18 | `h10c-cursor.zk` |
| H11 | C pointer turned into a view | accept only in `unsafe` with explicit `from(owner)` | R22 | `h11-ffi.zk` |
| H12 | `Shared[Cell[int]]`, `Mutex[T]` guard | accept; `RefCell` conflict panics | R13 | `h12-cells.zk` |
| H13 | write to a `change` field through look `self` | ZK0122 | R20 | `h13-downgrade.zk` |
| H14 | two results of one call used together | accept | R19 | `h14-disjoint.zk` |
| H15 | `Words(text)` builds and returns `List[str]` | accept; the result depends on `text` | R6, R9, R11 | `h15-words.zk` |
| H16 | `change` field returned twice via a view struct | ZK0120 | R9, R19 | `h16-twice.zk` |
| H17 | `List[str].Get`, then `Clear` | ZK0120 | R9, R15 | `h17-get-clear.zk` |
| H18 | `Stash2(change list, tmp.AsStr())`, `tmp` dropped | ZK0121 | R12 | `h18-stash.zk` |
| H19 | `Wrap[T](take x: T): Box[T]`, `T = str` | accept | R7 | `h19-wrap.zk` |
| H20 | Copy receiver returning a view of itself | accept | R10 | `h20-copy-recv.zk` |
| H21 | child borrows a local declared inside `scope` | ZK0141 | R27 | `h21-scope-inner.zk` |
| H22 | user `Drop` on a view; source dropped first | ZK0129 | R23 | `h22-dropck.zk` |
| H23 | arena graph mutated through `Cell` fields | accept | R13, R26 | `h23-arena-cell.zk` |
| H24 | `GridLayouter` (D-36) owns `rows: List[Row]` and views `cells: []Cell`; `let r = g.Row(0); Use(r)` | accept. `var r = …; { let g = Layout(cells); r = g.Row(0) }; Use(r)` is ZK0121, because `Row(self, i): view Row` borrows `g` (E1, R9). A view taken from `cells` with `like(self)` outlives `g`. | R1, R2, R9, R18 | `h24-view-struct-owns.zk` |
| F1a | `let a = w.Get(); let b = w.Get(); Use(a)` | ZK0120 | R9, R19 | `f1a-view-struct-get.zk` |
| F1b | `let p = w.Peek(); w.out[0] = 9; Use(p)` | ZK0120 | R9, R16 | `f1b-view-struct-peek.zk` |
| F2 | `let s = list.Get(0)!; list.Clear(); Use(s)` | ZK0120 | R9, R15 | `f2-list-get.zk` |
| F3a | `Stash(change dst, s: String)` body | ZK0127 | R11 | `f3a-stash-callee.zk` |
| F3b | `Stash2(change dst, s: str)` body | accept | R11 | `f3b-stash2.zk` |
| F3c | `Stash2(change list, tmp.AsStr())`, drop `tmp`, `Print(list[0])` | ZK0121 | R12 | `f3c-stash2-caller.zk` |
| F3d | `Fill(change arr[..], tmp.AsStr())`, `arr: [4]str`, drop `tmp`, use `arr` | ZK0121 (`arr` absorbs) | R12 | `f3d-fill.zk` |
| F3e | `Cell.New("lit")` then `c.Set(s.AsStr())` in an inner block | ZK0128 | R13 | `f3e-cell.zk` |
| N2a | `out.Write(buf)` (`change out: any Writer`), then `buf.Clear()` | accept | R11, R25 | `n2a-write.zk` |
| N2b | parser fed lines from a `Cursor` while the reader advances | accept | R11 | `n2b-parse-lines.zk` |
| F4a | `Wrap[str]` result used, and used after its source drops | accept; ZK0121 | R7 | `f4a-wrap.zk` |
| F4b | `Skip(take self, n: int): Tokens` on a view struct | accept (inherit) | R5, R9 | `f4b-skip.zk` |
| F5 | `@derive(Copy) struct B` with `Bytes(self): []u8` | accept (by reference) | R10 | `f5-copy-bytes.zk` |
| F6 | `arena.New` nodes linked by `Cell[?view Node]` | accept | R13, R26 | `f6-arena-graph.zk` |
| F7a | `Reset` while an arena view is live | ZK0180 | R26 | `f7a-reset-view.zk` |
| F7b | `Reset` while a list holds a counted handle | abort | R26 | `f7b-reset-count.zk` |
| F8a | `scope { let buf = …; spawn Use(change buf) }` | ZK0141 | R27 | `f8a-scope-local.zk` |
| F8b | `spawn` inside a lambda borrowing the lambda's local, then an outer local | ZK0141; accept | R27 | `f8b-spawn-lambda.zk` |
| N3a | `let f = () => { n += 1 }; scope { spawn () => f(); spawn () => f() }` | ZK0140 | R24, R27 | `n3a-fnmut-spawn.zk` |
| N3b | spawning a lambda that captures a `Shared` | ZK0143 | R24, R27 | `n3b-local-spawn.zk` |
| N4 | `Mk()` returns `take () => s.AsStr()`; `v = f()`; drop `f`; `Print(v)` | ZK0121 | R8 | `n4-fn-capture.zk` |
| N6 | `let w: any Writer = file; let w2 = w; w.Write(…); w2.Write(…)` | ZK0131 | R25 | `n6-any-alias.zk` |
| N7 | `arena.New(T{})` with a user `Drop` on `T` | ZK0170 | R26 | `n7-arena-drop.zk` |
| N8 | `attempt FileWriter.Create(p)` consumed by `match take` | accept (owner: ANL) | — | `n8-result-finish.zk` |
| N9 | `struct S { a: [4]str }`; `let a: [4]u8` copied | ZK0110; accept | R1, R2 | `n9-array-kind.zk` |

### 10.2 The generated lattice

The generator belongs to TEST ([13-testing](13-testing.md)). This document
fixes its axes and its expectations.

| Axis | Values |
| --- | --- |
| backing | local, parameter, arena, static |
| producer | slice, method, lambda, split, generic instance, view-struct method over a `change` field, call through a function value |
| holder | local, view struct, view struct with owned fields (D-36), list, lambda, task, `change` parameter written by the callee, interior cell |
| route | direct, helper, interface (`any I`), generic |
| conflict-op | none, read, write, move, drop, reset or clear |
| timing | the conflict before the last use of the view, or after it |
| exit | return, failure, cancellation, scope end |
| passing | by-value Copy receiver, by reference |
| scope | locals declared outside the scope block, inside it |
| drop | no user `Drop`, view kind with a user `Drop`, `@may_dangle` |
| interior | none, `Cell`/`RefCell` with a view `T` |
| dynamic | none, `view any I`, `change any I` |
| static | none, static view in an owned struct |

**Enumeration.**
- The full product over the core axes backing × producer × holder ×
  conflict-op × timing × exit is 4 × 7 × 8 × 6 × 2 × 4 = 10,752 cells.
- A 3-wise covering array over all 13 axes adds about 3,000 cells. It comes
  from a fixed seed, so it is deterministic.
- Each cell is a program of 30–80 lines built from per-axis templates.

**Expected verdicts** come from `lattice/expect.toml`, a declarative table
written from the rule table and reviewed with it. It is never generated from
BCK. It gives, per (producer, holder, route) combination, the dependency mode
(borrow or inherit) and the protected place, and per conflict-op the conflict
class:
- a cell is expected to be rejected when the conflict-op hits the protected
  place before the last use;
- it is expected to be accepted otherwise;
- an expected "abort" marks R26's dynamic cells.

A disagreement between BCK and `expect.toml` is triaged against the oracle:
- **BCK accepts, the oracle sees a violation**: a soundness bug.
- **BCK accepts, the oracle is silent, the expectation says reject**: the
  expectation or the template is wrong. Every template dereferences its view at
  the last use, so silence is meaningful.
- **BCK rejects, the expectation says accept**: a false rejection, or a §4.9
  loss to be recorded.

### 10.3 Corpus families and benchmarks

- **Families.** These directories live under `tests/corpus/borrow/`:
  `kinds/` (R1–R4), `boundary/` (R5–R10), `writeback/` (R11–R13), `body/`
  (R14–R22), `drop/` (R23), `lambda/` (R24), `dyn/` (R25), `arena/` (R26),
  `scope/` (R27), `hard/` (§10.1) and `fixit/` (§7.11.4).
- **Benchmarks** ([../12-performance.md](../12-performance.md) §12.6):
  - E2 means one BCK function run;
  - E6 means BCK runs only on readers of the edited signature;
  - E5b means BCK runs on bodies that read the flipped property;
  - the 10,000-statement fixture and deep generic chains give REQ-BCK-7.

### 10.4 Soundness plan

**1. Zaken-0.** Zaken-0 is a calculus of:
- owned values, scalars and the three modes;
- one view type with a dependency set;
- `from` and `like`;
- view structs with `change` and shared fields;
- the three function types with captures;
- `Cell`;
- `scope`/`spawn`/`Task`;
- drops with and without `@may_dangle`.

Its typing judgment has the form `Σ; Γ ⊢ e : τ ⊣ Γ'`. Here `Σ` holds the
signatures with their `DepSpec` and `WriteBack`, and `Γ` maps each variable to
its type, its init state and its loan set. Its operational semantics is a
small-step machine with an explicit store of allocations and tagged pointers.
R1–R27 are the informal statement of its rules. Each rule of the formal system
cites the row it formalizes, and a rule the formal system needs that has no
row is a table amendment. **Progress and preservation** are stated over that
machine:
- a well-typed program never reads freed or uninitialized storage;
- it never writes through a frozen tag;
- it never races.

The mechanized proof in Lean is a 1.0 requirement (M7), not a precondition
for the compiler.

**2. The generated lattice** (§10.2) runs at M1 on the toy IR and at M3 on
real MIR.

**3. The dynamic oracle** ([08-interp-meta](08-interp-meta.md) §7.4–7.5) runs
every accepted corpus and lattice program. **Independence argument:**
- **It shares only the IR.** The oracle reads MIR taken **before** drop
  elaboration and keeps its own dynamic drop flags. So it never consumes
  `MoveFacts` or the elaborated drops that BCK reads.
- **It reads no BCK fact and no loan.** It reads no `LoanFacts`, `DepSpec`
  verdicts or kind properties. It observes memory: allocations, tags in a
  Tree Borrows tree per allocation, accesses and frees. The architecture test
  INV-INT-2 forbids `zaken_interp` from importing `zaken_mir::analysis::*`.
- **It uses a different algorithm.** BCK reasons over all paths with static
  loan sets. The oracle checks one concrete execution's provenance.
- **The catalog is a subject of the oracle, not a shared assumption.** BCK
  trusts each `OpRow`'s declared loans. The oracle checks every executed
  operation's observed reads, writes, retags and frees against that row
  (INV-INT-4), so a wrong row is found instead of being believed by both.
- **What they still share** is the parser, the type checker, HIR→MIR lowering
  and layouts (one producer, `zaken_sema::layout`, D-56). A lowering bug that
  both see is the remaining blind spot. It is
  covered by differential testing of the interpreter against native code
  ([../11-compiler.md](../11-compiler.md) §11.7) and by MIR-level unit tests in
  05-mir.

## 11. Review checklist

- [ ] The change names its `DEL`, `INV` and `REQ` IDs, and every new diagnostic
      names one rule.
- [ ] No new rule row without a design amendment, and the count stays ≤ 30.
- [ ] No special case for a named Std function or type. Std behaviour enters
      only through signatures, `@interior`, `@may_dangle` and catalog rows.
- [ ] The transfer is driven by catalog effect classes. No `MirOp` match and no
      catch-all arm.
- [ ] Tier 1's R16 exclusion uses `must`, never `may` (INV-BCK-2).
- [ ] Any new place projection has an overlap row and a drop-reach row.
- [ ] Every new or changed rule has accepted and rejected corpus cases, and the
      lattice cells it touches are re-run under the oracle.
- [ ] No body of another function is read.
- [ ] Allocation and time counters are unchanged or improved on the E-suite.

## 12. Open items

Every item is closed by a decision in
[../17-open-questions.md](../17-open-questions.md); the decided rule is the one
in the table above.

| # | Closed by |
| --- | --- |
| OI-1 | D-48 |
| OI-2, OI-3 | D-49 |
| OI-4 | D-50 |
| OI-5 | D-52 |
| OI-6 | D-51 |
| OI-7 | D-53 |
| OI-8 | D-54 (`T: NoDrop`) |
| OI-9 | D-47; 03 §3.6 now summarizes this table |
| OI-10 | D-28; review-notes N5 corrected |
| OI-11 | D-56, D-69; 00 §5 lists scope regions under BCK |
| OI-12 | D-47 |

The original analysis of each item:

| # | Issue | Source | Proposed rule (now decided) |
| --- | --- | --- | --- |
| OI-1 | Read literally, the 04 §4.3 kind table makes `List[str]` Copy: it is a view kind, and views are "Copy unless … `change`". That would double-free. | 04 §4.3 | R2: an instance is Copy only if the generic is declared Copy and its arguments are Copy. View kind is a containment property, separate from Copy-ness. |
| OI-2 | Rule F says "inherits the sources of its arguments". For a `(String) => str` whose body returns a view of its owned look parameter, inherit-only loses the borrow of a temporary argument, which dangles. | 04 §4.3 F | R8: a function-value call depends on every source-capable argument with the R9 mode. An owned look argument is borrowed, and is passed by reference. |
| OI-3 | "A parameter that can be a dependency source is passed by reference" would pass every `str` by reference. | 04 §4.3 | R10: only borrow-mode sources are passed by reference. Inherit-mode sources do not refer to the parameter's own storage. |
| OI-4 | W3 says the stored loans must be a "subset" of the container's. Taken literally, H23 fails, because each `arena.New` creates a distinct loan on `arena`. | 04 §4.3 W3, §4.11 H23 | R13: "covered": the same loan, or a loan on the same or an enclosing place with the same or a stronger kind. This is sound because every access that conflicts with the covered loan conflicts with the covering one. |
| OI-5 | Two-phase `change` arguments are not in 04. They change acceptance (`list.Push(list.Len())`). | assignment; 04 silent | R14: a `change` argument's loan activates at the call. This is sound because the reserved loan permits only shared access before activation, and every access at activation is checked. |
| OI-6 | 04 §4.5 says "passing a lambda to a parameter of type `(A) => R` accepts anything". Accepting a mutating lambda into a Copy `(A) => R` reintroduces N3 through a parameter. It is also unstated whether `take (A) => R` may mutate its own captures. | 04 §4.5 vs N3 | R24: a `(A) => R` parameter accepts every non-mutating lambda, and a mutating one needs `change (A) => R`. In 1.0 a `take` lambda may not mutate its captures, and mutable owned state goes through `Cell`. |
| OI-7 | N6 writes `let w: any Writer`, but 04 defines only `view any I` and `change any I`. | 04 §4.5, N6 | R25: a bare `any I` is `view any I`, except as the type of a `change` parameter, where it is `change any I`. |
| OI-8 | "Arena `T` may not have a user `Drop`" has no bound spelling. | 04 §4.6, N7 | The type property `has_user_drop` (SIG), used as the bound `T: NoDrop` on `Arena.New` (spelling decided by D-54). |
| OI-9 | 03-language §3.6 rule 2 says "a view never depends on a `take` parameter", and rule 5 says "kind decides meaning". Both predate the S-F1/S-F4 fixes, and 04 §4.3 supersedes them. | 03 §3.6 | Follow 04 (R5, R9). 03 §3.6 needs a textual update by its owner. |
| OI-10 | review-notes N5 says a view `T` is allowed in `Mutex` and `RwLock`. 04 W3, 07 §7.6 and this assignment allow only `Cell` and `RefCell`. | review-notes N5 | Follow 04 (R13). The review-notes row needs correction. |
| OI-12 | After D-36, the mode of `from(self)` on a view struct cannot be read from the signature alone when the struct owns fields: the method may return a view of a view field (inherit) or of an owned field (borrow). | 04 §4.3, §4.5 (D-36) | R9: for a view struct that owns a non-Copy field, the default mode is borrow, which is always sound. A method that returns only views of its view fields writes `like(self)` to get inherit, and the body is checked against it. Structs without owned fields keep the 04 rule unchanged. |
| OI-11 | Fact registry: ANL owns "task crossing (`local`, `Shareable`, scope region)", but the scope region is a loan rule. | 00 §5 | BCK owns the scope-region loans and the owner-outside check (ZK0140–0142). ANL keeps `local` and `Shareable` (ZK0143). 00 §5's row should say "`local`, `Shareable`" only. |
