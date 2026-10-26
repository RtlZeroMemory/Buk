# Zaken engineering design: the borrow checker (BCK)

Status: design for review. Nothing here is implemented, and no number in it
is a measurement. The rules come from [../04-memory.md](../04-memory.md)
§4.3–4.6 and §4.11, with the scope rules of
[../07-concurrency.md](../07-concurrency.md) §7.2 and §7.6. This document
states them as one numbered table, the Zaken-0 construct table, and specifies
the analysis that enforces them. **The table is normative** (D-Q1, D-101):
where a chapter's wording differs, the table governs. Every gap found while
writing it, and every finding of the review-and-fix cycle, is closed by a row
amendment (§12): D-28, D-47–D-56, D-65, D-69, D-90, D-110–D-120 and D-292. The
table still has 27 rows.

## 1. Purpose and scope

The borrow checker decides, for one MIR function at a time, whether every view
in it is used only while the storage it refers to is alive and not accessed in
a conflicting way. It decides this from the function's MIR, the operation
catalog and the **signatures** of its callees, and nothing else (INV-X-5).

In scope:
1. The view-semantics rule table R1–R27 (§4.1), the Zaken-0 construct table.
   Phase 1 freezes it. Its budget is 30 rows ([../review-notes.md](../review-notes.md),
   "Rule budget"); the recount is in §4.1.
2. The loan analysis over MIR: loans, loan sets carried by values, places,
   liveness, conflicts, the call-site rules E/G/F/W, the return check,
   two-phase `change` arguments and the reborrowing of exclusive views.
3. The diagnostics ZK0114, ZK0120–ZK0122, ZK0125–ZK0129, ZK0140–ZK0142 and
   ZK0180 (D-69), with their JSON `facts`, and the exact `from(...)` fix-it.
   The type-checker codes this table names (ZK0110–ZK0113, ZK0115–ZK0117,
   ZK0130–ZK0133, ZK0170) are registered from here too.
4. The hard-case corpus (§10.1: H1–H24, the reviewers' counterexamples and
   the review-and-fix cycle's cells) and the soundness plan: the Zaken-0
   calculus, the generated lattice and the dynamic oracle. §10.1 and §10.5
   are the M1 input list.

Non-goals:
- **Type properties.** Kind, Copy-ness, `local`, needs-drop, must-finish,
  `@interior`, `drop_uses_loans` and the allocator handle class are produced
  by `zaken_sema::sig::props` and the pure function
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
- **Runtime checks.** The counted allocator handles, `RefCell` flags and
  generational handles are Std code ([12-std](12-std.md),
  [16-memory-control](16-memory-control.md)).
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
    pub body: &'a MirBody,                // after drop elaboration
    pub catalog: &'a catalog::Catalog,      // OpRow per operation
    pub moves: &'a MoveFacts,               // ANL: init, moves, drop points
    pub sigs: &'a dyn SigReader,            // callee Signature by DeclId or instance
    pub props: &'a dyn PropsReader,         // TypeProps / InstanceProps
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
pub fn loans_at(cx: &BorrowCx<'_>, at: Location) -> Vec<LiveLoanReport>;
```

**Facts read** (00 §5):

| Fact | Producer | What BCK uses |
| --- | --- | --- |
| `Signature` | S3 `sig` | parameter modes; `DepSpec` (R6–R9); `WriteBack` sets (R11); `Passing` (R10); `from` spans for the fix-it |
| `TypeProps`, `InstanceProps` | S3 `sig::props`; `zaken_sema::props::instance_props` (cached by S8 `mono`) | kind, Copy, `has_user_drop`, `drop_uses_loans` (R23), `may_dangle`, `interior` (R13), `local`, the allocator handle class (R26) |
| `OpRow` | catalog | operand reads, writes, moves, the loans an operation creates and their kind |
| `MoveFacts` | S6 `moves` | maybe-initialized locals at drops; drop points; partial-move state |
| `MirBody` | S5 `lower` | places, scopes and source scopes, call argument modes, lambdas, `spawn` and scope markers |

The signature-side contract, produced by RES and consumed here. It states the
rules of §4.1 exactly; design/03 restates it (request to the `types` writer,
`.wave/requests/memory.md`):

```rust
// zaken_sema::sig (owned by RES; listed here because BCK depends on its exact meaning)
pub enum DepSpec {
    NotView,                                   // result is not a view kind for any argument choice
    Deps { rule: DepRule, deps: SmallVec<[ParamDep; 2]> },  // E1/E2/E3/declared members, plus G members
    Static,                                    // from()
    Missing,                                   // E4 without from(...): BCK emits ZK0114 with the fix (SIG for a bodiless item, D-167)
}
pub enum DepRule { E1, E2, E3, Declared, GOnly }
pub struct ParamDep { pub source: ParamIdx, pub mode: DepMode, pub via: DepVia }
pub enum DepMode { Borrow(LoanKind), Inherit }
pub enum DepVia { Default, FromClause, RuleG, Like, BorrowedAlloc }   // a parameter selected two ways has two entries
pub struct WriteBack { pub into: ParamIdx, pub flows: SmallVec<[ParamDep; 2]>, pub checked_at_caller: bool }
// W1, per change parameter; `checked_at_caller` for an @interior look parameter (R11, R13)
pub enum Passing { ByValue, ByRef }                       // R10
```

Rule F (R8) has no signature entry: it is a call-site rule over the function
type. D-110 removed the former `DepSource::FnValue`, because a call through a
function value no longer borrows the value.

## 4. Data structures

### 4.1 The Zaken-0 construct table (`rules.toml`)

#### Rules

"Checked by" names the single producer of the verdict: SIG (`zaken_sema::sig`,
S3), TYP (body type checking, S4), BCK (this document, S6), ANL (07-analyses,
S6), RT (Std runtime check). Lattice axes are those of §10.2. "Deciding cases"
are the §10.1 and §10.5 corpus cases whose verdicts this row fixes; each row
has at least one accepted and one rejected case (INV-BCK-1).

| ID | Rule | Governs | Checked by | Lattice axes | Deciding cases |
| --- | --- | --- | --- | --- | --- |
| R1 | **Kinds are declared.** Every type has one kind: scalar, owned or view. A type not marked `view` may contain no view-kind field or payload. A `view struct` or `view enum` may hold views, Copy data and owned values (D-36). All its view fields share one dependency set, and its owned fields are dropped with it. `T[N]` has `T`'s kind. A generic instance is a view kind if any type argument is one. So a container whose allocator argument is a borrowed handle, such as `List[str, mem.Borrowed[mem.FixedBuffer]]` (D-104; the handle type is the allocator's `Stored`, D-212, [16-memory-control](16-memory-control.md) §3.3), is a view kind, and R2 and R4 apply to it. | struct, enum, `view struct`, `view enum`, arrays, instances | SIG (ZK0110) | holder, backing, allocator | H2, H6, H7, N9, A2 |
| R2 | **Copy-ness.** Scalars are Copy. `str`, `T[]`, `view T`, `view any I` and static views are Copy. A declared type (`struct`, `enum`, `view struct`, `view enum`) is Copy only if it declares `@derive(Copy)`. The derive is rejected unless every field is Copy, every view is shared and the type has no `Drop` (D-118). A function value is Copy only if every capture is Copy and no capture is a `change` view; any other function value is move-only, and a `(A) => R` parameter receives it by look (R8). A generic instance is Copy only if the generic is declared Copy and every argument is Copy (OI-1, D-48). Anything containing a `change` view or a `change` function is move-only. | every type | SIG (ZK0111); ANL use-after-move | producer, holder | N9, F5, F3f, R2 examples |
| R3 | **Static views and constants.** Only literals, `const` items and `embed` results have the types `static str`, `static T[]` and `static view T`. Nothing converts into them. A static view is Copy, has an empty loan set and counts as owned for containment. A `const` item denotes one place in static memory; naming it is a look access to that place, never a fresh copy. Its type must be `Shareable` (ZK0117) and must not need drop (D-55). A `const` whose type has an `@interior` part is placed in writable static memory and never marked `readonly` (D-60); any other `const` is read-only (D-113). So `const C = Cell[int].New(0)` is rejected, because `Cell` is `local`, while `StaticCell`, `Atomic` and `Mutex` constants are allowed. | literals, `const`, `embed`, owned fields | TYP (ZK0112, ZK0117) | backing=static, static-in-owned | R3 examples, P15, NR2 |
| R4 | **Containment.** A view-kind value lives only in locals, parameters, other views, `Cell`/`RefCell` (R13) and scope children (R27). It never enters an owned struct, a global, a `take` function value or a position bounded by `T: Owned`: escaping generics, `Mutex`, `RwLock`, `Shared`, `AtomicShared` (D-71), `Channel`, `Box[any I]`, `fails` payloads, and the erased allocator `mem.AnyAlloc`, which therefore holds only static and counted handles (D-104). | fields, globals, bounds | TYP (ZK0113, ZK0130) | holder, allocator | H4b, R4 examples, A2, A3 |
| R5 | **Sources.** A dependency source is a view-kind parameter, an owned parameter passed by look or `change`, a function-typed parameter, a scalar receiver whose method returns a view, or an `in` parameter whose allocator has the **borrowed** handle class (D-292). Every dependency on a borrowed `in` parameter is a shared **borrow**, whichever rule selects it, so the result holds a loan on the allocator place the caller named. An `in` parameter of the static or counted class is never a source. An untyped or generic `in alloc` (D-210) is a source only through rule G, when the result's type mentions its allocator type, and at a call the dependency is kept only when the instance's class is borrowed (a type property). A scalar is otherwise never a source, and a `take` parameter is one only in inherit mode. | parameters, `from(...)` | SIG (ZK0115) | backing=parameter, passing, allocator | R5 examples, F5, A1, A4 |
| R6 | **Default dependency (E1–E4).** E1–E4 apply only when the declared result is a view kind for every choice of the function's type arguments (`str`, `?view T`, a `view struct`, a concrete `List[str]`). A result that is a view kind only through type parameters (`T`, `?T`, `List[R]`) gets rule G alone (R7), so `Pop(change self): ?T` and `Identity[T](x: T): T` take no E1 or E3 dependency (NEW-R03-1). The first match decides. E1: a method depends on `self`. E2: a changeable result with exactly one `change` parameter depends on it. E3: a read-only result with exactly one source depends on it. E4: otherwise `from(...)` is required, and `from()` means static. An `extend T: I` member must match its interface member: equal parameter modes, a dependency covered by the interface's (its sources a subset, inherit only where the interface inherits) and W1 flows (R11) a subset of the interface's with `Self` opaque. | function results, conformances | SIG (ZK0116 for a conformance mismatch); BCK computes the E4 fix (ZK0114) | producer=method/helper, route | H1a, H10a, F1c, P17 |
| R7 | **Rule G.** Let P be the type parameters that the result type mentions (R11 defines "mentions"). P is closed under function types: a type parameter X joins P when a function-typed parameter mentions X in a parameter position and a member of P in its result (D-112). The result inherits the sources of every argument whose type mentions a member of the closed P. A function-typed argument contributes its loans, which are its captures' loans (R8). G only adds inherit members: it never changes the mode of a member that E1–E3 or `from(...)` selected, and a parameter selected both ways carries both entries (NEW-R03-2). So `List[String].Get(0)` borrows the list (E1, R9) and also inherits from it (G). If the result is a view kind only through type parameters, G alone gives the dependency and no `from` is needed. A body that needs more, such as a borrow of a closed-over argument, is ZK0125 with the exact `from(...)` fix. | generic functions | SIG; BCK at calls | producer=generic instance, route=generic | H19, F4a, MW2a, MW2b, MW2c, R7 examples |
| R8 | **Rule F.** A call through a function value depends on every source-capable argument, with the R9 mode: an owned look argument is borrowed and passed by reference (OI-2). It also inherits the function value's loans, which are its captures' loans. It does **not** borrow the function value: by R22 a lambda's result and its `change`-parameter exits never hold a loan on the lambda's own environment, so a result may outlive the value it came from (D-110). W1 and W2 apply as at a named call, with the flows computed from the function type's own parameter types (R11, R12). A call through `stash: (change List[str], str) => void` therefore makes `list` absorb the `str` argument's dependency (MW1). | calls of function values, lambda bodies | BCK | producer=call through function value, holder=lambda | N4, MW1, L1, L2, R8 examples |
| R9 | **Mode.** R9 sets the mode of each member that E1–E3 or `from(...)` selects; rule G's members are inherit (R7). A member is **inherit** when the source is a view-kind `take` parameter; when the signature writes `like(self)` for `self`; or when the source's type is a builtin shared view and the result contains no `change` view. The builtin shared views are `str`, `T[]`, `view T`, `view any I`, static views, non-`change` function types, and `?`, tuples and arrays of these. Every other member is **borrow**: shared for look, exclusive for `change`. That includes:<br>- every user `view struct` or `view enum` source, whatever its fields (D-111, which supersedes the structural default of D-47, so adding a field never changes a method's mode);<br>- a source reached through a `change` field (a reborrow);<br>- every owned value, including `List[str]`;<br>- a borrowed `in` allocator (R5).<br>Explicit `from(self)` is borrow. `like(self)` declares inherit, and the body is checked against it: only views copied out of shared view fields satisfy it (F14). | every dependency | SIG (mode); BCK (enforcement) | producer, holder | F2, H17, H24, F1a, F4b, H10b, P14, NR1, G1 |
| R10 | **Passing follows the signature.** A look parameter that is a borrow-mode dependency (R6–R9) or a borrow-mode W1 flow (R11), including a Copy receiver, is passed by reference. Every other look parameter is passed by value or by reference according to its size and Copy-ness, never according to the body (OI-3). | parameter passing | SIG (`Passing`); BCK assumes it | passing=by-value Copy receiver | H20, F5, R10 examples |
| R11 | **W1, callee.** A type τ *mentions* σ when σ is τ or a component of τ, transitively. The components of a type are its generic arguments, the element type of `T[N]`, `T[]` and the pointer forms, the target of `view T` and `change T`, the payload of `?T`, the parameter and result types of a function type, and, for a `view struct` or `view enum` and its instances, the declared types of its fields (D-112, F16). So `change byte[]` mentions `byte`, not `byte[]`. A view may flow into a `change` parameter only from an argument whose type the parameter's declared type mentions, or whose type mentions a type parameter that the parameter's declared type mentions (NEW-R03-16). The same flows exist into a look parameter whose type has an `@interior` part that may hold a view, such as `n: view Node` with `next: Cell[?view Node]`. Such a flow is checked at the caller by R13's coverage, not absorbed (F13). At every exit, a `change` parameter holds only its entry sources and the dependencies of such arguments (mode by R9). | `change` parameters, `@interior` look parameters | SIG (flow sets); BCK (ZK0127) | holder=`change` param written by callee | F3a, F3b, N2a, P13, P16, R11 examples |
| R12 | **W2, caller.** After a call, named or through a function value (R8), the holders behind each `change` argument absorb the dependency of every argument that R11 lets flow into it. These are the places it borrows, not the temporary reborrow. An owned look argument contributes a borrow of its place; a view argument contributes its loans. | call sites | BCK (ZK0121, ZK0120) | holder=list, `change` param | H18, F3c, F3d, MW1, N2a |
| R13 | **W3, interior mutability and guards.** Only `Cell` and `RefCell`, declared `@interior` and `local`, may hold a view-kind `T`. Every store into one is checked at the caller: a setter whose parameter mentions `T`, a write through a guard, or a flow into an `@interior` look parameter (R11). The stored value's loans must be covered by the container's own loans: the same or an enclosing place, with the same or a stronger kind (OI-4). The store also adds the stored loans to the holders behind the receiver, as R12 does, so moving or dropping the container's owner conflicts with them.<br>**Guards (D-116).** `RefCell.Borrow`, `RefCell.BorrowChange`, `Mutex.Lock`, `RwLock.Read` and `RwLock.Write` return Std `view struct`s with a user `Drop` (`RefView`, `RefChange`, `MutexGuard`, `ReadGuard`, `WriteGuard`), which borrow the container (E1). Every view taken through a guard borrows the **guard place** (R9's default for view structs), so no view of the protected value outlives the guard. A guard's view fields are private, and no guard member is `like(self)`: that is an obligation of the guard's `unsafe` construction, audited by DEL-BCK-M4-1. | `Cell`, `RefCell`, guards | TYP (`T: Owned` on the others, ZK0113); BCK (ZK0128) | interior mutability with view `T` | H12, H23, F3e, F4c, F6, P13, G1, G2, G3 |
| R14 | **Loan creation and calls.** A look or `change` access to a place creates a shared or exclusive loan on that place. Such accesses are argument passing, slicing, `change p`, a borrow-mode call dependency, closure capture and `spawn`. A shared access through a shared view copies that view's loans instead of making a new one. A view built from views takes their loans. Arguments are evaluated left to right, receiver first (D-290). The loan of a `change` argument is reserved while the other arguments are evaluated, permitting only shared access, and activates when the call executes (two-phase, OI-5, D-52). Every argument's loans stay live through activation and the call. Activation therefore conflicts with a loan that another argument holds, as in `AppendAll(change xs, xs.AsSlice())` and `list.RetainWhere((x) => list.Len() > 0)` (F8). Two `change` arguments on overlapping places conflict, as in `Swap(change x, change x)`; disjoint fields do not (R18). | borrows, calls | BCK | producer=slice | R14 examples, P8a, P8b, MW5b |
| R15 | **Loans are transitive.** A loan on place `p` also carries every loan held by `p`'s value. | nested views | BCK | holder=list, view struct | H17, R15 examples |
| R16 | **Access through a view.** Reading or writing through view `v` is an access to `v`'s target place and to every place in `v`'s loan set, and it is a use of `v`. It conflicts with live loans except those `v` itself holds. That exclusion applies only to accesses below a `Deref` of `v`: an access to `v`'s own inline storage, such as an owned field of a view struct (D-36), is checked against every live loan, `v`'s own included (F9). | dereference, field and index through views | BCK (ZK0120) | conflict-op | F1b, P9, R16 examples |
| R17 | **Liveness.** A loan is live at a point exactly when some value that holds it may still be used on some path from that point. Liveness is non-lexical. A drop is a use only under R23. | all loans | BCK | exit | H1b, H5a, R17 examples |
| R18 | **Conflict.** An access conflicts with a live loan on an overlapping place when either side is exclusive, or when the access moves or drops the place. Distinct fields are disjoint, distinct enum variants are disjoint, and index projections always overlap. A drop does not reach through a view's dereference. | every access | BCK (ZK0120, ZK0121, ZK0180) | conflict-op, backing | H3, H8a, H8b, R18 examples |
| R19 | **Exclusive views.** A `change` view, and any value containing one, is move-only. Passing it to a call reborrows it for the call, and a value derived from it borrows it. Exclusive views of disjoint fields may be returned together by any body (`SplitXY`, 04 §4.9 C2). Only Std `unsafe` code may return several exclusive views that a safe body cannot build, because index projections overlap (`SplitAt`, `GetDisjointMut`). The results of one call conflict only with their source. Shared results of one call never conflict with each other. | `change T`, `change T[]`, view structs with `change` fields | BCK; ANL (moves) | producer=split, view-struct method over `change` field | H8c, H14, H16, F1a |
| R20 | **Look downgrades.** A `change` view reached through a look access is read-only. | field access through look | BCK (ZK0122) | route | H13, R20 examples |
| R21 | **No moving out through a borrow.** No value moves out of a place reached through a look or `change` access, including look and `change` parameters. `Replace`, `Swap` and `Take` are the alternatives. | `take p.f`, `return p.f` | ANL `moves` (ZK0151, D-86) | conflict-op=move | F2c, P12, R21 examples |
| R22 | **The return check.** At each `return`, the result's loans must be covered by the declared or defaulted dependency, in its mode. Loans of the function's own locals are never covered. A function that builds its returned view inside `unsafe` must declare `from(...)` explicitly. A lambda body is checked the same way, against its parameters (each in its R9 mode) and its environment taken as `like(self)`. The loans of its look captures, and what they hold, are covered. A loan on the environment's own storage is never covered: a by-value capture, or anything reached through a `change` capture, is ZK0126 (D-110). | `return`, lambda results | BCK (ZK0125, ZK0126) | exit=return | H11, N4, L1, L2, MW2b, R22 examples |
| R23 | **Drop-check.** Drops and `defer` run in one reverse declaration order. Dropping a value whose drop glue uses loans uses its loans. `drop_uses_loans(T)`, computed by `instance_props`, holds when `T` has a user `Drop` that is not `@may_dangle`, or when any field, payload, element or type argument has drop glue that uses loans, transitively. A `Wrap` with no `Drop` of its own around a `Guard` is therefore drop-live (R1-3). `@may_dangle` (Std only, inside `unsafe` with a reason) exempts only type arguments whose drop glue uses no loans. A `take self` method declared in the type's own module drops the remaining fields without running `Drop`, may destructure `self` (`let {a, b} = take self`, D-64) and discharges must-finish. A `take self` method declared elsewhere runs `Drop` at its end (D-117). Destructuring moves the fields in declaration order, so a view field's loan on a sibling owned field (a self-loan, D-36) conflicts with that field's move (R18). No other partial move out of a `Drop` type is allowed. | drops, `defer`, `Drop` | BCK (ZK0129); ANL (ZK0152) | drop=view kind with user `Drop`, exit | H22, MW3a, MW3b, MW3c, F5b, NR8, R23 examples |
| R24 | **Lambdas.** A lambda's kind is the union of its captures' kinds. A look, `change` or `take` capture creates the matching loan or move. A Copy value is captured by copy, unless the body mutates it (a `change` capture) or takes a borrow-mode view of it (a look capture), so `() => b.Bytes()` views `b` (D-110). A lambda body receives its environment by look (by `change` for a `change` lambda) and is checked against it by R22, so R21 forbids moving a capture out of it. The exception is a spawn body (the operand of `spawn`, or the lambda passed to `Scope.Spawn`), which receives its environment by `take` and runs exactly once. A lambda that mutates a capture has type `change (A) => R`, which is move-only and called with `change` access. A lambda that captures a `local` value, or contains a `spawn` (R27), has a `local` function type, which never coerces to a non-`local` one (spelling `local (A) => R`, [02-syntax](02-syntax.md) §4.4 `FuncType`). Only lambdas whose captures are all owned fit `take (A) => R`, the only function type that may be stored. A `take (A) => R` environment above four words is boxed in the `in` allocator in scope, which must be of the static or counted class with `Failure = Never`. Otherwise the lambda is rejected (ZK0133, D-222), so no lambda allocates silently, and a borrowing lambda never allocates (D-96). A `(A) => R` parameter accepts every non-mutating lambda (OI-6), and so does a `change (A) => R` parameter, because exclusive call access is stronger than look access (D-168: `task.Within` takes `f: change () => T fails E`). | lambdas, function types | TYP (ZK0130–ZK0133); BCK (capture loans) | holder=lambda, producer=lambda | H4a, H4b, N3a, N3b, L3, S2, S3, E15-1 |
| R25 | **`any I`.** `view any I` is Copy and dispatches only look methods. `change any I` is move-only and dispatches every method. A bare `any I` means `view any I`, except as the type of a `change` parameter (OI-7). An erased value borrows the value it was made from. `Box[any I]` requires an owned concrete type. | interface values | TYP (ZK0131); BCK (loans) | dynamic values | N2a, N6, NR6, R25 examples |
| R26 | **Allocators and arenas.** Every allocator type has one handle class, the kind of its `Stored` type (D-104, D-212).<br>- **Static** (a zero-size owned Copy handle: `Heap`, `Page`, `GeneralPurpose`): no rule.<br>- **Counted** (an owned non-Copy handle: `Arena`, `SharedArena`, `Slab`): a container keeps the handle. The count is atomic if the allocator is `Shareable` (`SharedArena`) and non-atomic if it is `local`. A `Reset` or a drop of the allocator that meets a nonzero count aborts (RT).<br>- **Borrowed** (a view handle: `Scratch[N]`, `FixedBuffer`, `Bump`, `task.Scratch()`): the `in` parameter is a borrow-mode source (R5), so a container built over it is a view kind (R1) that borrows the allocator place. R4 keeps it out of owned values, globals and `mem.AnyAlloc`, and R2 makes it move-only. A `Reset(change self)` or a drop of the allocator while the container lives is ZK0180 or ZK0121, at compile time and at no run-time cost.<br>`arena.New(look self)` returns a `view T` that borrows the arena (E1), so `Reset(change self)` conflicts with live arena views. An arena element type must be `NoDrop`: no drop glue at all, meaning no user `Drop` anywhere in it and no field that needs dropping. It may be a view kind; R7 makes the result hold the argument's loans, and R13 covers its `Cell` stores (OI-8, D-54, D-114).<br>The allocator names above are examples. The rule reads only the class, a type property, and no rule names a particular allocator type ([16-memory-control](16-memory-control.md) INV-MEM-2). | `in`, `mem.Allocator`, `Arena.New` | BCK (ZK0180, ZK0121); TYP (ZK0113, ZK0170); RT and Std (abort) | backing=allocator class, backing=arena, allocator | H9, H9b, H23, F6, F7a, F7b, N7, NR7, A1–A6 |
| R27 | **Scopes and tasks.** A child spawned in a `scope` may borrow only places whose owner is declared outside that `scope` expression, and a lambda's own locals count as inside. The scope state is declared first inside the block, so its join follows the drops of the locals declared inside and precedes the drops of every place declared outside (D-135). The scope token holds the children's loans until the join. A `spawn` inside a lambda refers to the scope enclosing the lambda, and such a lambda captures the scope token: it holds `Region(t_s)`, so it is a `local` view, which can neither be stored as `take (A) => R` nor used after the join (F10). The `Scope` handle and `Task[T, E]` hold `Region(t_s)` and cannot outlive the scope. Both are `@local` (D-132), so neither may be in a spawn's environment (ZK0143); a child that needs children opens a nested `scope`. A `Task` also holds the dependency of its spawned call's result, computed at the spawn as for a direct call. A `Region` loan is carried only by a value whose type is or contains `Task`, `Scope` or a lambda that holds the token, so `Wait`'s result takes the call's dependency and not `Region` (F11). `Scope.Spawn` takes only a `take` lambda that `fails Never`. Spawn arguments and captures must be `Shareable`. | `scope`, `spawn`, `Task`, `Scope` | BCK (ZK0140, ZK0141, ZK0142); ANL (ZK0143); TYP | holder=task, scope=locals inside the scope block | H5b, H21, F8a, F8b, N3a, N3b, P10, P11, NR10 |

**Recount (R1-7): 27 rules; budget 30.** Every amendment of the review-and-fix
cycle edits an existing row; none adds one. Removed text: the function-value
borrow of R8 (D-110), the structural view-struct default of R9 (D-111) and the
`FnValue` loan origin of §4.2. The count is reproducible with
`python tools/zaken_check.py`, which counts the rows whose ID cell is followed
by a bold rule name. Must-finish propagation through `?T` and `Result` (N8) is
a type property and an ANL analysis, not a view rule. It appears in §10.1 with
ANL as its owner.

#### Rule examples

Statements on one line are separated with `;`. A block end drops its locals.
`s`, `tmp` and `text` are `String`s; `list` is a `List[str]`. The case IDs are
those of §10.1.

| ID | Accepted | Rejected (code) |
| --- | --- | --- |
| R1 | `view struct GridLayouter { cells: Cell[]; rows: List[Row]; cursor: int }` | `struct Compiler { parser: Parser }`; A2: `struct Index { words: List[str, mem.Borrowed[mem.FixedBuffer]] }` (ZK0110) |
| R2 | `let a = word; let b = word` with `word: str`; `@derive(Copy) view struct Span { text: str; at: int }` | `@derive(Copy) view struct W { out: change byte[] }`, or `@derive(Copy)` on `GridLayouter` (owned `rows`) (ZK0111) |
| R3 | `struct Op { name: static str }; Op{name: "add"}`; `const Hits = Atomic[int].New(0)` | `Op{name: line.AsStr()}` (ZK0112); P15: `const Counter = Cell[int].New(0)` (ZK0117) |
| R4 | `var out = List[str].New(); out.Push(w)` | `let m = Mutex[str].New(s.AsStr())` (ZK0113); A3: erasing a borrowed handle into `mem.AnyAlloc` (ZK0113) |
| R5 | `func Bytes(self): u8[]` on a Copy `B`; A1: `Words(text, in: buffer)` | `func F(n: int): str from(n)` (ZK0115) |
| R6 | `func Longer(a: str, b: str): str from(a, b)`; P17: `Pop(change self): ?T` takes rule G alone | the same `Longer` without `from` (ZK0114, fix `from(a, b)`) |
| R7 | `let b = Wrap(s.AsStr()); Use(b)`; MW2a: `MapEach` derives its dependency | `var b = Wrap("x"); { let t = String.From("y"); b = Wrap(t.AsStr()) }; Use(b)` (ZK0121) |
| R8 | `let f = () => s.AsStr(); let v = f(); Print(v)` (`v` inherits the capture's loan on `s`) | MW1: `{ let tmp = String.From("x"); stash(change list, tmp.AsStr()) }; Print(list[0])` (ZK0121); N4 (ZK0126) |
| R9 | `let t = toks.Next()!; let u = toks.Next(); Use(t)` (Tokens over `str`; it passes only because `Next` carries `like(self)` from `Iterator`); F4b: `Skip(take self, n: int): Tokens` inherits through the `take` rule | F2: `let e = list.Get(0)!; list.Clear(); Use(e)` (ZK0120); NR1: a default `Peek(self)` kept across `Advance` (ZK0120) |
| R10 | F5: `let v = b.Bytes(); Use(v)` | `func Bytes(self): u8[] { let c = self; return c.d[..] }` (ZK0126) |
| R11 | `func Stash2(change dst: List[str], x: str) { dst.Push(x) }`; P16: `Lexer.Emit(change self, t: str)` with `toks: List[str]` | `func Stash(change dst: List[str], s: String) { dst.Push(s.AsStr()) }` (ZK0127) |
| R12 | N2a: `out.Write(buf); buf.Clear()` | H18: `{ let tmp = String.From("x"); Stash2(change list, tmp.AsStr()) }; Print(list[0])` (ZK0121) |
| R13 | H23: `n.next.Set(m)` with `m = arena.New(…)`; P13: `Link(a, b)` over two arena nodes | `let c = Cell.New("lit"); { let s = String.From("x"); c.Set(s.AsStr()) }; c.Get()` (ZK0128); G1: a `RefView` view kept after its guard (ZK0121) |
| R14 | `list.Push(list.Len())`; `Swap(change p.a, change p.b)` | `let r = change x; Print(x); Use(r)` (ZK0120); P8a: `AppendAll(change xs, xs.AsSlice())` (ZK0120); MW5b: `Swap(change x, change x)` (ZK0120) |
| R15 | `let v = xs.Get(0)!; Use(v); text.Clear()` (`xs` built from `text`) | `let v = xs.Get(0)!; text.Clear(); Use(v)` (ZK0120) |
| R16 | `let r = change buf[..]; r[0] = 1` | `let r = change buf[..]; let p = r[0..2]; r[0] = 1; Use(p)` (ZK0120); P9: `s.v = s.own.AsStr(); s.own.Clear(); Print(s.v)` (ZK0120) |
| R17 | H1b `GetOrInsert` (04 §4.4) | `let p = m.Get(k)!; m.Insert(k2, 1); Use(p)` (ZK0120) |
| R18 | H8a: `let a = change pt.x; let b = change pt.y; Use(a, b)` | `let a = change v[i]; let b = change v[j]; Use(a, b)` (ZK0120) |
| R19 | H8c: `let (a, b) = span.SplitAt(k); a[0] = b[0]` | F1a: `let a = w.Get(); let b = w.Get(); Use(a)` (ZK0120) |
| R20 | `func Peek(self): byte[] { return self.out }` | H13: `func Poke(self) { self.out[0] = 1 }` (ZK0122) |
| R21 | `let old = p.name.Take()` (`name: ?String`); `for t in take tasks { try t.Wait() }` | `let n = take p.name` with `change p: Person` (ZK0151); P12: `for t in tasks { try t.Wait() }` (ZK0151) |
| R22 | `Index.Get` returning `self.words[i].AsStr()` (E1); L1: `MapIter.Next` returning `self.f(take x)` | `func First(a: str, b: str): str from(a) { return b }` (ZK0125, fix `from(a, b)`); N4: `take () => s.AsStr()` with `s` moved in (ZK0126) |
| R23 | `var xs = List[str].New(); let s = String.From("x"); xs.Push(s.AsStr())` (`List` drop is `@may_dangle`) | H22: a user-`Drop` view struct `g` declared before its source `s`, holding `s.AsStr()` (ZK0129); MW3a: the same inside a `Wrap` with no `Drop` (ZK0129) |
| R24 | `names.SortBy((n) => n.Len())`; L3: `() => b.Bytes()` captures `b` by look | `bus.On((e) => { count += 1 })` (ZK0130); S2: a `take` lambda with five words of captures and no `in` in scope (ZK0133) |
| R25 | `func Log(change out: any Writer, line: str)` | N6: `let w: any Writer = file; let w2 = w; w.Write(b)` (ZK0131) |
| R26 | H23 arena graph through `Cell[?view Node]`; A1: a list built in the caller's `FixedBuffer` | H9: `let n = arena.New(Node{}); arena.Reset(); Visit(n)` (ZK0180); A4: `buffer.Reset()` while a list over it lives (ZK0180); N7 (ZK0170) |
| R27 | H5b: `let buf = …; scope { spawn Fill(change buf) }`; P11: a `Wait` result used after the scope | F8: `scope { let buf = …; spawn Use(change buf) }` (ZK0141); N3 (ZK0140); P10: a stored lambda that contains `spawn` (ZK0130) |

### 4.2 Analysis data structures

All per-function data lives in one `zaken_base::Arena` that is dropped when
the function's check ends. IDs are `u32` newtypes. Nothing in the hot path
allocates per statement (REQ-BCK-6).

```rust
pub struct LoanId(u32);
pub struct HolderId(u32);       // a MIR local that can carry loans
pub struct PointId(u32);        // a statement index in reverse postorder (RPO) numbering
pub struct TrieNodeId(u32);

pub enum LoanClass { Shared, Exclusive, Source, Region }   // 05-mir owns LoanKind { Shared, Exclusive }
// Source: the synthetic entry loan Src(p) of a parameter. It never conflicts; return and exit checks use it.
// Region: the scope token's own loan, held by Task, Scope and spawn-containing lambda values (R27).

pub struct Loan {
    pub place: mir::PlaceId,     // MIR-interned place: base local plus a projection list
    pub class: LoanClass,
    pub origin: LoanOrigin,
    pub at: Location,
    pub two_phase: bool,         // a change argument reserved until its call (R14)
}

pub enum LoanOrigin {
    Borrow,                                    // `look`/`change` access, slicing, `change p`
    CallDep { callee: CalleeRef, param: ParamIdx, via: DepVia },   // R5–R9 (a borrowed `in`: via BorrowedAlloc)
    WriteBack { callee: CalleeRef, into: ParamIdx, from: ParamIdx }, // R12 (named or function-value call)
    Capture { lambda: LambdaId, index: u16 },                  // R24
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

**Holders.** A holder is a MIR local whose type can carry loans: a view kind
(including a container over a borrowed allocator handle), a type mentioning a
type parameter, an `@interior` container of a view `T`, a function type,
`Task`, `Scope`, or a scope token. There is **one loan set per holder**, not
per field. Owned structs hold no views (R1), and the fields of a view struct
share one dependency set (04 §4.5), so this loses no precision the rules
grant. Locals of scalar or owned non-generic types are not holders; they are
only places.

**Places.** MIR interns places as `(base: Local, proj: ProjListId)`, with
projections `Field(FieldIdx)`, `Variant(CaseIdx)`, `Deref`, `Index` and
`Range` (owned by 05-mir). BCK adds a **place trie** per function:

```rust
struct TrieNode {
    key: ProjKey,                 // Field(i) | Variant(i) | Deref | AnyIndex
    parent: TrieNodeId,
    first_child: TrieNodeId,
    next_sibling: TrieNodeId,
    loans: SmallVec<[LoanId; 2]>, // loans whose place ends at this node
    deref_of_view: bool,          // this Deref goes through a view (drops stop here, R18; R16's exclusion starts here)
}
```

`Index` and `Range` share the key `AnyIndex`, so all index projections
overlap (R18). The query `overlapping(q)` returns the loans at every ancestor
of `q`'s node, which are prefixes, plus every loan in `q`'s subtree. Siblings
with different `Field` or `Variant` keys are disjoint. The query costs
O(depth(q) + loans found). `drop_overlapping(q)` is the same query, except
that the subtree walk does not descend below a node with `deref_of_view`.

**Liveness.** `LiveSets` holds, per block, the live-in sets over holders as a
`BitSet<HolderId>`, in two flavours. **Use-live** means a later read may
happen. **Drop-live** means only a later drop that uses the holder's loans may
happen (R23); that is the case when `drop_uses_loans` holds for the holder's
type, at any containment depth. Liveness inside a block is recomputed by one
backward scan when needed.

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
| INV-BCK-1 | The rule table has at most 30 rows. Every BCK diagnostic carries exactly one `RuleId`, and every rule has at least one accepted and one rejected corpus case, named in its "Deciding cases" cell. | Repository check counts `rules.toml`; the corpus runner maps codes to rules |
| INV-BCK-2 | **Tier 1 over-approximates tier 2.** Every conflict, return error and exit error that tier 2 reports, tier 1 also reports. | Debug mode runs both passes on the whole corpus and lattice and compares them |
| INV-BCK-3 | **Exclusive uniqueness of use.** Two holders may both hold an exclusive loan `L`, because one set per holder over-approximates: after `Replace(change w.out, take x)`, `w` and the returned old view both hold `L`, and after a call through a `change` lambda its result inherits the lambda's capture loans. The invariant is on accesses. At every access that `L` authorizes through holder `h`, no other holder of `L` is used to access `L`'s place between `h`'s creation and its last use, unless it holds a reborrow rooted at `h`, or both came from one Std `unsafe` multi-result call (R19). | Debug assertion in tier 2 over the corpus and lattice; the oracle's Tree Borrows tags check the same property dynamically |
| INV-BCK-4 | BCK reads callee **signatures** only, never another body (INV-X-5). Lambda bodies are checked with their enclosing function. | Query-dependency instrumentation |
| INV-BCK-5 | No match on `MirOp`. Transfer functions are driven by `OpRow` fields. No catch-all arm appears over `mir::StatementKind` or `TerminatorKind` (INV-X-4). | The source lint |
| INV-BCK-6 | Deterministic: loans are numbered in RPO order, diagnostics are sorted by (span, code), and no hash-map iteration reaches output (INV-X-1). | Double-run and randomized-thread tests |
| INV-BCK-7 | `Source` loans never conflict. `Region` loans conflict only with the token's storage end. | Unit tests on the transfer table |
| INV-BCK-8 | Every program BCK accepts, in the corpus and the lattice, runs with the verdict `Clean`, or its expected `Abort`, under the oracle ([08](08-interp-meta.md) §7.4; the oracle's sensitivity is INV-INT-3). | The oracle harness (TEST) |
| INV-BCK-9 | For an accepted function, the `ComputedDeps` of its returns and `change`-parameter exits are covered by its `DepSpec` and `WriteBack`. | Debug mode over the corpus |
| INV-BCK-10 | The `from(...)` fix-it is exact and verified: re-checking the function with it applied removes ZK0114 or ZK0125 and adds no diagnostic in that function. Applying it twice changes nothing. | The fix-it harness (AF-C3) |
| INV-BCK-11 | BCK never reads a kind or property it computed itself. Every type property comes from `PropsReader`. | Architecture test (INV-X-3) |
| INV-BCK-12 | BCK output is a function of (MIR hash, the signature `api` hashes read, the property hashes read, the catalog version). | Key-completeness test (INV-X-2) |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-BCK-1 | Every case in §10.1 and §10.5 gets its stated verdict and code. | 100% of `tests/corpus/borrow/hard/` |
| REQ-BCK-2 | No unsound acceptance in the lattice. | 0 oracle violations among accepted lattice programs at M1 (toy IR) and M3 (real MIR) |
| REQ-BCK-3 | No unexplained false rejection. Every lattice cell whose expectation is "accept" and which BCK rejects is a bug, or a loss listed in 04 §4.9. | 0 unexplained cells |
| REQ-BCK-4 | Speed (targets, E). Tier 1 runs in ≤ 1 µs per MIR statement on average, and tier 2 in ≤ 10 µs per statement for the functions where it runs. | Benchmark harness, generated 100K-line programs |
| REQ-BCK-5 | Tier 2 runs on ≤ 5% of the functions of an accepted program (target, E). | `bck.tier2 / bck.functions` counters, E-suite |
| REQ-BCK-6 | Memory (target, D). Peak transient memory is ≤ 64 bytes per MIR statement plus 1 bit per (loan × point) for the loan-liveness matrix, with no per-statement heap allocation. | Allocation counters |
| REQ-BCK-7 | The 10,000-statement pathology fixture ([../12-performance.md](../12-performance.md) §12.6) checks in ≤ 20 ms on one core (target, D). | Benchmark fixture |
| REQ-BCK-8 | Every BCK diagnostic carries `facts` with `place`, `loanKind`, `conflict`, `loanCreatedBy` and `loanLiveUntil`, plus `rule`, where the fields apply. | JSON schema test over the compile-fail corpus |
| REQ-BCK-9 | ZK0114 and ZK0125 carry a machine-applicable `from(...)` fix whenever no loan of a local reaches the return. | The fix-it harness |
| REQ-BCK-10 | Incremental behaviour. An E2 edit re-runs BCK on one function. An E6 edit to a `from` clause re-runs BCK only on bodies whose read-set holds that signature. | E2/E6 work-count invariants |

**Derivation of REQ-BCK-4 (D from the T1 target, E for the shares).** T1 asks
for ≥ 50K lines/s per core for the whole front end, which is 20 µs per line.
MIR for typical code has about 2–3 statements per line (E). Giving BCK at most
10% of the front-end budget leaves 2 µs per line, or ≤ 1 µs per statement on
average. Tier 2 may cost ten times that, because REQ-BCK-5 bounds how often it
runs. The 10,000-statement fixture has at most a few thousand loans. Its
loan-liveness matrix is about 10⁴ × 3·10³ bits, roughly 3.75 MB, and the scans
are word-parallel, so 20 ms is the bound.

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
   - a `ScopeEnter` gives a `Region` loan for each `Task`, `Scope` handle and
     spawn-containing lambda produced in that scope.
   A shared access through a shared view (R14) creates no loan; its result
   copies the view's holds.

The cost is O(statements + places · depth).

### 7.2 Transfer functions

The rows below are the semantics of each catalog effect class. The catalog
row of an operation lists its effect classes, and BCK has no per-operation
code (INV-BCK-5).

| Effect class | Holds update | Access checked (§7.4) |
| --- | --- | --- |
| `Assign(dst, rvalue)` to a whole holder | `holds[dst] := loans(rvalue)`: a strong update in tier 2, a union in tier 1. A `Region` loan is dropped when `dst`'s type does not carry one (R27). | reads of the operands |
| `Assign` to a projection of a holder (`dst.f = v`, `dst[i] = v`, `*dst = v`) | `holds[base(dst)] ∪= loans(v)`, a weak update; through a view, also into the holders of the places in that view's loan set (assignment through a view behaves like R12 inside the body) | exclusive access to `dst` (R16) |
| `Borrow(kind, p)` | the new value holds `{L} ∪ holds[base(p)]` (R15) | shared or exclusive access to `p`, deferred for a two-phase loan |
| `Copy(p)`, `Move(p)` | the destination takes `holds[base(p)]` | read of `p`; for `Move`, a move of `p` (R18), and R21 if `p` has a `Deref` or is a look/`change` parameter |
| `Call` | §7.5 | the argument accesses, then activation of the two-phase loans |
| `Drop(p)`, `StorageDead(p)` | none | drop of `p` through `drop_overlapping` (R18) |
| `Capture(lambda, mode, p)` | the lambda value holds the capture loans and the captured value's holds | access to `p` in the capture mode |
| `Spawn(scope, call)` | `holds[t_s] ∪= loans of the call's arguments and captures`; the resulting `Task` holds `{Region(t_s)}` plus the spawned call's result dependency (R27) | R27 owner check (§7.7) |
| `ScopeJoin(t_s)` | none (a use of `t_s`) | none |
| `Return(v)` | none | the return check (§7.6) |

### 7.3 Liveness

Use- and drop-liveness are a standard backward gen/kill dataflow over holders,
O(blocks · holders / 64) per iteration, and converge in loop-nesting depth
plus two iterations over the RPO. **A call's argument temporaries are live
through the call's activation and execution** (R14, F8). After the call they
die, unless the result or a W2 absorber holds their loans, because those loans
then live in that holder (R17). `ScopeJoin` is a use of `t_s` on every exit
edge, because MIR lowering places the join on every exit after the drops of
the scope's own locals and before the outer drops (D-135; 05-mir, RT).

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
   live at `x` and conflicts by R18 is reported, unless the access lies below
   a `Deref` of the view `v` that it goes through and `L ∈ must[v]` (R16).
   Run the return and exit checks of §7.6 with `may` sets.
5. **Verdict.** No report means accept, and BCK is done. Any report means BCK
   runs tier 2 on this function. Only tier-2 reports become diagnostics. By
   INV-BCK-2, a tier-1 acceptance is a tier-2 acceptance.

The exclusion in step 4 uses `must`, never `may`, and only below a `Deref`.
Excluding loans from the larger set, or for an access to the view's own
inline fields (F9), could hide a conflict and break INV-BCK-2. These are the
two places where a careless tier 1 would be unsound.

### 7.5 Call-site rules (R5–R14)

For a call `dst = f(a₁ … aₙ)`, named with signature `S` or through a function
value whose type gives the modes and the W1 flows:
1. **Arguments**, evaluated left to right with the receiver first (D-290).
   - A look argument passed by reference (R10) is a shared access to its
     place.
   - A `change` argument creates a reserved exclusive loan `Rᵢ` on its place.
   - A `take` argument is a move.
2. **Activation (two-phase).** At the call point every `Rᵢ` activates, and an
   exclusive access to each `change` place is checked against the loans live
   **at the call**. Those include every other argument's loans, since the
   argument temporaries are live through the call (§7.3), and the other
   reserved loans `Rⱼ`, so two `change` arguments on overlapping places
   conflict. Between creation and activation, `Rᵢ` acts as a shared loan.
   Only the loan that the `change` marker of this argument creates is
   two-phase. A named `change` view passed on is reborrowed at the call
   (R19).
3. **The result.** For each `ParamDep { source, mode }` in `S.dep`:
   - `Borrow(k)` from an argument `aᵢ` makes the result hold `aᵢ`'s argument
     loan. For a `change` parameter that is `Rᵢ`. For a look parameter it is a
     fresh shared `CallDep` loan on `aᵢ`'s place. The result also holds
     `holds[aᵢ]`, by R15.
   - `Inherit` makes the result hold `holds[aᵢ]`.
   - A dependency on an `in` parameter is kept only when the argument's
     allocator type has the borrowed class (`PropsReader`). It is then a
     shared `CallDep` loan on the allocator place the argument names (R5,
     D-292).
   - For a call through a function value `f` (R8), the result holds the R9
     dependency of every source-capable argument, plus `holds[f]`. No loan on
     `f` is created.
4. **W2.** For each `WriteBack { into: c, flows }` and each flow `(aⱼ, mode)`,
   BCK computes the holders behind `c`:
   - the base holder of `c`'s argument place;
   - when that argument is itself a view value, the base holders of the places
     of its exclusive loans, recursively.

   Each of these holders absorbs the flow: for `Borrow`, a fresh shared
   `WriteBack` loan on `aⱼ`'s place plus `holds[aⱼ]`; for `Inherit`,
   `holds[aⱼ]`. So `Fill(change arr[..], tmp.AsStr())` makes the holder `arr`
   depend on `tmp` (F3d). The same applies to a call through a function value,
   whose flows come from its type (R8, R11): see the worked example below.
5. **W3.** If the callee is a method of an `@interior` type and a parameter
   mentions its `T`, or the callee has a `WriteBack` with
   `checked_at_caller` (a flow into an `@interior` look parameter, R11), BCK
   checks `covered(holds[aⱼ], holds[base(receiver)])`, with the receiver being
   the `@interior` argument. Here `covered(A, B)` holds when every `a ∈ A` is
   in `B`, or some `b ∈ B` has `place(b)` a prefix of `place(a)` and
   `kind(b) ⊒ kind(a)`, where Exclusive ⊒ Shared and `Src(p)` is covered by
   `Src(p)`. A failure is ZK0128. A write through a guard of such a container
   is checked the same way, against the container that the guard's loan
   names. The stored loans are then absorbed as in step 4 (R13).
6. **Generic calls.** The rule-G entries are already in `S.dep` as `Inherit`
   (SIG), after the closure of R7. BCK does not look at type arguments, except
   for the allocator class in step 3.

**Worked example: R1-1, W2 at a call through a function value.**

```zaken
// corpus: reject ZK0121
// MW1 (R8, R11, R12; backlog R1-1): a view of a dying `tmp` stored through a function value
func Demo(in alloc) {
    var list = List[str].New()
    let stash: (change List[str], str) => void = (dst, x) => dst.Push(x)
    {
        let tmp = String.From("x")
        stash(change list, tmp.AsStr())      // the call stores a view of `tmp` into `list`
    }                                        // ZK0121: `tmp` dropped while `list` depends on it
    io.Print($"{list[0]}
")
}
```

Line by line, under the amended R8:
1. `stash` has the function type `(change List[str], str) => void`. Its first
   parameter's type `List[str]` mentions `str` (R11), so the type has one W1
   flow: parameter 2 into parameter 1. The lambda body is checked against
   that flow, and `dst.Push(x)` respects it.
2. `tmp.AsStr()` borrows `tmp` (E1, borrow mode, R9), giving a shared loan
   `L` on `tmp` held by the argument temporary.
3. `change list` reserves `R₁` on `list`. Activation finds no conflicting live
   loan.
4. W2 (R12, §7.5 step 4) makes the holder `list` absorb the flow, so `list`
   now holds `L`. The call result is `void`, so nothing else holds it.
5. At the block end, `StorageDead(tmp)` overlaps `L`. `list` is use-live,
   because `Print(list[0])` follows, so `L` is live, and the drop conflicts:
   ZK0121, with `loanCreatedBy = write-back:stash(dst←x)`.

Before the amendment, rule F computed only the call's result, which is
`void`, so `list` absorbed nothing and the program was accepted with a
dangling view.

### 7.6 The return check and the W1 exit check (R11, R22)

At `Return(v)`, every `a ∈ holds[v]` must be covered by the dependency:
- `Src(p)` is covered by any entry for `p`;
- a `Shared` or `Exclusive` loan on a place rooted at a parameter `p` (by
  reference, or through `p`'s `Deref`) is covered by `Borrow(k)` for `p` with
  `k ⊒ kind(a)`. An `Inherit` entry does not cover it;
- a loan rooted at a non-parameter local is never covered (ZK0126);
- with `DepSpec::Static`, only an empty set passes.

At every exit, for each `change` parameter `c`, `holds[c]` must be covered by
`{Src(c)}` plus `WriteBack(c).flows`, checked the same way (ZK0127).

**Lambda bodies (R22, D-110).** A lambda is checked with its enclosing
function (INV-BCK-4), so its capture loans are real loans of that function.
Its environment `env` is treated as a `like(self)` parameter. Each loan in a
lambda result, or in a `change` parameter at the lambda's exit, must be either:
- in `holds[env]`, which holds the look captures' loans and what they hold,
  copied through their shared view fields; or
- from a source-capable lambda parameter, in its R9 mode.

A loan rooted at `env` itself, whether a by-value capture or anything reached
through a `change` capture (a reborrow of `env`), is never covered (ZK0126).
So the result of a call through the lambda never depends on the lambda's
storage, and rule F needs no borrow of the function value.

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
renders ZK0120's facts with the scope as holder).

A lambda that contains a `spawn` is treated, when it is created, as spawning
with all its captures, so its captures' loans join `t_s` at that point. It
also holds `Region(t_s)` (F10). Its type is therefore a `local` view kind: a
`take` marker on it is ZK0130, and a use after the join is ZK0142. The
`Scope` handle of `scope s { … }` holds `Region(t_s)` in the same way.

A `Task` holds `Region(t_s)` and the dependency of its spawned call's result,
computed by §7.5 step 3 as if the call were direct (F11). `Wait(take self)`
returns the child's value. By rule G its result inherits the task's holds,
and the assignment drops the `Region` loan, because the result type does not
carry one (§7.2). `StorageDead(t_s)` after the join conflicts with a live
`Region` loan, that is a `Task`, a `Scope` handle or a spawn-containing
lambda used after its scope (ZK0142).

### 7.8 Tier 2: location-sensitive (the specification pass)

Tier 2 is a forward dataflow whose state is a `HoldMap`. It uses the
transfers of §7.2 with strong updates for whole-holder assignments, and union
at joins. The lattice is finite (holders × loans) and the transfers are
monotone, so it converges. For loops it takes at most loop depth + 2 passes in
RPO, and each pass costs O(statements + Σ|changed sets| / 64).

Then:
- a loan `L` is live at `x` iff some holder `h` is use-live, or drop-live, at
  `x` with `L ∈ holds_x(h)`;
- the exclusion in R16 uses `holds_x(v)` exactly, below a `Deref` of `v` only;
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
| A call through a function value borrows the value (the R8 text before D-110) | Every lazy adapter on `Iterator` becomes unwritable. `MapIter.Next(change self): ?U like(self)` returns `self.f(x)`, which would hold a loan rooted at `self`, and `like(self)` cannot cover it (§10.1 L1). A result built from a temporary lambda would also borrow the temporary. Rust's rule, that a closure never returns a borrow of its own state, needs no such loan. |
| A structural default mode for view structs (D-47's rule before D-111) | Adding a private owned field flipped every method's default from inherit to borrow, which is a boundary fact read from a declaration's private part (R2-5). Borrow by default with `like(self)` to inherit is Rust's elision: `fn peek(&self) -> &str` borrows `self`. |

### 7.11 Diagnostics

#### 7.11.1 Codes

| Code | Meaning | Rule | Producer |
| --- | --- | --- | --- |
| ZK0110 | An owned type holds a view-kind field or payload | R1, R4 | SIG |
| ZK0111 | `@derive(Copy)` on a type with a `change` view, a `change` function, a non-Copy field or a `Drop` | R2 | SIG |
| ZK0112 | A non-static value where a `static` view is required | R3 | TYP |
| ZK0113 | A view kind where `T: Owned` is required, including a borrowed allocator handle erased into `mem.AnyAlloc` | R4, R13, R26 | TYP |
| ZK0114 | The dependency of a view result needs `from(...)` (E4); the fix gives the exact set | R6 | BCK (SIG marks `Missing`; SIG reports it, without a fix, only for a bodiless item, D-167) |
| ZK0115 | `from(...)` names a parameter that cannot be a source | R5 | SIG |
| ZK0116 | A conformance member's modes, dependency or W1 flows exceed its interface member's (D-90) | R6 | SIG |
| ZK0117 | A `const` whose type is not `Shareable` (D-113) | R3 | TYP |
| ZK0120 | An access conflicts with a live loan | R14–R19 | BCK |
| ZK0121 | A place is moved or dropped while a live value borrows it | R12, R18 | BCK |
| ZK0122 | A write or `change` access through a read-only view | R20 | BCK |
| ZK0123 | Retired (D-86): a move out through a borrow is ZK0151, reported by `moves` (07) | R21 | — |
| ZK0152 | A partial move out of a type with `Drop` (owned by ANL's moves block, D-69) | R23 | ANL |
| ZK0125 | The returned view is not covered by the dependency; the fix gives the exact `from(...)` | R22 | BCK |
| ZK0126 | The returned view borrows a local of the function, or a lambda's own environment | R22 | BCK |
| ZK0127 | A `change` parameter holds, at exit, a view that W1 does not allow | R11 | BCK |
| ZK0128 | A stored view is not covered by the interior container's loans | R13 | BCK |
| ZK0129 | A source is dropped while drop glue that uses loans still needs it (drop-check, D-69) | R23 | BCK |
| ZK0130 | A borrowing lambda where an owned function type is required | R4, R24 | TYP |
| ZK0131 | A `change` method or `change` function used through a read-only value (`view any I`, `(A) => R`) | R24, R25 | TYP |
| ZK0132 | A `local` function type coerced to a non-`local` one | R24 | TYP |
| ZK0133 | A `take` lambda's environment exceeds the inline words, and no static- or counted-class `in` allocator with `Failure = Never` is in scope (D-222) | R24 | TYP |
| ZK0140 | A child task's loan conflicts within the scope region | R27 | BCK |
| ZK0141 | A child task borrows a place whose owner is declared inside the scope | R27 | BCK |
| ZK0142 | A `Task`, a `Scope` handle or a spawn-containing lambda is used after its scope's join | R27 | BCK |
| ZK0143 | A `local` value crosses a task boundary | R27 | ANL |
| ZK0170 | An arena element type has drop glue (`NoDrop` fails) | R26 | TYP |
| ZK0180 | Exclusive access to an allocator while its views, or containers over its borrowed handle, are live | R26, R18 | BCK |

**ZK0180 is a rendering of ZK0120**, with the same `facts` and the same rule
check. BCK emits it instead of ZK0120 when the conflicting place's type
conforms to the `Allocator` lang item, because the help text differs: copy the
node out, or finish before the reset. ZK0140 relates to ZK0120 in the same
way, for loans held by a scope token. ZK0117 and ZK0133 are new; their
registration in design/11 §4.4 is a request to the `syntax and tooling` writer.

#### 7.11.2 `facts` fields

| Field | Values |
| --- | --- |
| `place` | the conflicting place, rendered (`list`, `w.out`, `arena`) |
| `loanKind` | `shared`, `change` (exclusive), `region` |
| `conflict` | `read`, `write`, `change`, `move`, `drop`, `store`, `return`, `exit`, `spawn` |
| `loanCreatedBy` | `borrow`, `slice`, `call:<Callee>(<param>)`, `write-back:<Callee>(<into>←<from>)`, `capture:<lambda>`, `for-iterator`, `spawn`, `reborrow`, `alloc:<Callee>(in)` |
| `loanLiveUntil` | `line:col` of the last use that keeps the loan live on the reported path |
| `holder` | the live value that holds the loan |
| `rule` | `R1`–`R27` |
| `dependency` | for ZK0114/0125/0127: the declared and the computed sets |

The secondary spans are the loan's creation, the holder's binding and the
last use. They are taken from the tier-2 path that witnesses liveness: the
first path in RPO from the access to a use of the holder.

#### 7.11.3 Example renderings

```text
error[ZK0120]: `list.Clear()` needs exclusive access to `list`, but `e` still borrows it   [R9]
  --> src/a.zk:3:5
2 |     let e = list.Get(0)!          -- `list.Get` borrows `list` (E1, owned receiver)
3 |     list.Clear()
  |     ^^^^^^^^^^^^ exclusive access here
4 |     Use(e)                        -- `e` is used here
  = help: copy the element first: `let e = String.From(list.Get(0)!)`, or use `e` before the clear
```

```text
error[ZK0121]: `tmp` is dropped while `list` still depends on it                          [R12]
  --> src/b.zk:4:5
3 |     Stash2(change list, tmp.AsStr())  -- `Stash2` may store its `x` into `dst` (W1: `List[str]` mentions `str`)
4 | }
  | ^ `tmp` dropped here
5 | Print(list[0])                        -- `list` is used here
```

```text
error[ZK0125]: the result of `First` may view `b`, but its dependency is `from(a)`        [R22]
  --> src/c.zk:1:41
  = fix (machine-applicable): from(a, b)
```

```text
error[ZK0127]: `Stash` stores a view of `s` into `dst`, but `List[str]` does not mention `String`   [R11]
  --> src/d.zk:2:14
  = help: take a `str` parameter (`func Stash(change dst: List[str], s: str)`), or store an owned copy (`List[String]`)
```

```text
error[ZK0128]: `c` cannot hold a view of `s`: `c` was created from static storage           [R13]
  --> src/e.zk:2:39
  = help: `Cell[T]` is invariant; store a `String`, or create the cell from a view that outlives `s`
```

```text
error[ZK0141]: the child task borrows `buf`, which is declared inside the `scope`          [R27]
  --> src/f.zk:3:26
  = help: declare `buf` before the `scope`, or move it into the child with `take buf`
```

```text
error[ZK0129]: `s` is dropped while `w` still needs it: `Wrap`'s drop glue runs `Guard.Drop`, which reads its view   [R23]
  --> src/g.zk:6:1
  = help: declare `s` before `w`, so that `w` is dropped first
```

```text
error[ZK0126]: the lambda returns a view of its own capture `s`                           [R22]
  --> src/h.zk:3:23
  = help: capture `s` by look (declare it outside and let the lambda borrow it), or return an owned `String`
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
     order. The modes follow from R9 and are never written. A `self` that
     needs only inherit gets `like(self)` instead.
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
| FAIL-BCK-2 | Tier 1 hides a conflict that tier 2 would report, for example an R16 exclusion taken from `may` or applied above a `Deref` | wrong code | INV-BCK-2 comparison in debug mode | Fix tier 1. Tier 2 is the specification. |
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
| DEL-BCK-M1-1 | M1 | The Zaken-0 rule table **frozen** (§12 is closed by D-28, D-47–D-56, D-69, D-90, D-110–D-120 and D-292), after the third semantics review (review-notes, "Round 3") | Owner ratification; ≤ 30 rows |
| DEL-BCK-M1-2 | M1 | A prototype checker (tiers 1 and 2) over the toy IR, with the same module split as §2 | §10.1 and §10.5 verdicts at 100%; INV-BCK-2 and INV-BCK-3 hold |
| DEL-BCK-M1-3 | M1 | `lattice/expect.toml`, and a lattice run under the toy oracle | 0 unsound acceptances; every false rejection triaged |
| DEL-BCK-M2-1 | M2 | Place trie, loan table and liveness on real MIR types; the `DepSpec`/`WriteBack` contract agreed with RES | Unit tests; RES and BCK reviewers both sign |
| DEL-BCK-M3-1 | M3 | Full BCK on real MIR (tiers 1 and 2, calls, exits, scopes) | REQ-BCK-1 to REQ-BCK-5 |
| DEL-BCK-M3-2 | M3 | Diagnostics with `facts`, and the verified `from` fix-it | REQ-BCK-8 and REQ-BCK-9; the fix-it harness is green |
| DEL-BCK-M3-3 | M3 | The lattice and the oracle on real MIR | REQ-BCK-2 at M3; T1–T3 met with BCK included |
| DEL-BCK-M3-4 | M3 | The `loans-at` query (11 owns the query set; round3-consistency F13) | Query tests |
| DEL-BCK-M4-1 | M4 | Std layer 1 checked; every `@may_dangle`, `@interior` and guard type in Std audited with a reason (a guard has private view fields and no `like(self)` member, R13) | Oracle runs Std's tests clean |
| DEL-BCK-M4-2 | M4 | Flagship 1 borrow-friction log, with each entry naming a rule, and the counts of `from(...)` and `like(...)` clauses per 1,000 lines (R2-5) | No entry older than two milestones |
| DEL-BCK-M5-1 | M5 | BCK over generated code (`.zaken/gen`) | Derive and splice corpus |
| DEL-BCK-M6-1 | M6 | Daemon incremental BCK and editor latency | T11 met with BCK in the path |
| DEL-BCK-M7-1 | M7 | Lean mechanization of Zaken-0 with every formal rule citing its row | Proof checked in CI; the table is frozen for the edition |

## 10. Tests

### 10.1 Hard cases and counterexamples (the M1 input list)

Every row is one corpus file under `tests/corpus/borrow/hard/`, with the
header expectation of [13-testing](13-testing.md) §4.1
(`// expect-error: ZK0120 @ L:C`, or a run expectation). "Abort" means the run
must abort with the named runtime check, and the oracle must report no
violation.

This table and §10.5 are the **M1 lattice and oracle input list** (R1-8). They
contain every hard case and every counterexample of the semantics reviews
(round 3 F1–F16 and their test-adequacy list), the backlog's R1-1..R1-5
programs, and the cycle's new cells. The Muse Wonder review's own program
texts (MW-4..MW-8, MW-28) were not available to this writer, so the backlog's
named programs stand in for them. Once the coordinator supplies the texts, any
program that differs gets its own row (request in `.wave/requests/memory.md`).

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
| H9b | list over a `Scratch[N]` returned from the function that owns the scratch | ZK0126 at compile time (borrowed class, D-213); the counted-arena form is F7b (abort) | R4, R26 | `h09b-scratch.zk` |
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
| H24 | `GridLayouter` (D-36) owns `rows: List[Row]` and views `cells: Cell[]`; `let r = g.Row(0); Use(r)` | accept. `var r = …; { let g = Layout(cells); r = g.Row(0) }; Use(r)` is ZK0121, because `Row(self, i): view Row` borrows `g` (E1, R9). A view taken from `cells` with `like(self)` outlives `g`. | R1, R2, R9, R18 | `h24-view-struct-owns.zk` |
| F1a | `let a = w.Get(); let b = w.Get(); Use(a)` | ZK0120 | R9, R19 | `f1a-view-struct-get.zk` |
| F1b | `let p = w.Peek(); w.out[0] = 9; Use(p)` | ZK0120 | R9, R16 | `f1b-view-struct-peek.zk` |
| F1c | `extend List[u8[]]: Writer` storing its argument in `Write` (round 3 F1) | ZK0116 | R6 | `f1c-conformance.zk` |
| F2 | `let s = list.Get(0)!; list.Clear(); Use(s)` | ZK0120 | R9, R15 | `f2-list-get.zk` |
| F2c | `let f = take () => Consume(take s); f()` (round 3 F2: a non-spawn lambda moves a capture out) | ZK0151 | R21, R24 | `f2c-once-move.zk` |
| F3a | `Stash(change dst, s: String)` body | ZK0127 | R11 | `f3a-stash-callee.zk` |
| F3b | `Stash2(change dst, s: str)` body | accept | R11 | `f3b-stash2.zk` |
| F3c | `Stash2(change list, tmp.AsStr())`, drop `tmp`, `Print(list[0])` | ZK0121 | R12 | `f3c-stash2-caller.zk` |
| F3d | `Fill(change arr[..], tmp.AsStr())`, `arr: str[4]`, drop `tmp`, use `arr` | ZK0121 (`arr` absorbs) | R12 | `f3d-fill.zk` |
| F3e | `Cell.New("lit")` then `c.Set(s.AsStr())` in an inner block | ZK0128 | R13 | `f3e-cell.zk` |
| F3f | `let f = () => Use(take s, v); let g = f; f()` (round 3 F3: a lambda with an owned capture) | ZK0150 (`f` moved into `g`) | R2 | `f3f-copy-lambda.zk` |
| F4c | `{ let r = view a; r.next.Set(r) }; let b = take a` (round 3 F4, NR3) | ZK0121 | R13 | `f4c-self-cell.zk` |
| F5b | `xs.Push(Guard{v: s.AsStr()})` into `List[Guard]` in an inner block, `s` dropped there (round 3 F5) | ZK0129 | R23 | `f5b-may-dangle-arg.zk` |
| N2a | `out.Write(buf)` (`change out: any Writer`), then `buf.Clear()` | accept | R11, R25 | `n2a-write.zk` |
| N2b | parser fed lines from a `Cursor` while the reader advances | accept | R11 | `n2b-parse-lines.zk` |
| F4a | `Wrap[str]` result used, and used after its source drops | accept; ZK0121 | R7 | `f4a-wrap.zk` |
| F4b | `Skip(take self, n: int): Tokens` on a view struct | accept (inherit through the `take` rule) | R5, R9 | `f4b-skip.zk` |
| F5 | `@derive(Copy) struct B` with `Bytes(self): u8[]` | accept (by reference) | R10 | `f5-copy-bytes.zk` |
| F6 | `arena.New` nodes linked by `Cell[?view Node]` | accept | R13, R26 | `f6-arena-graph.zk` |
| F7a | `Reset` while an arena view is live | ZK0180 | R26 | `f7a-reset-view.zk` |
| F7b | `Reset` of a counted `Arena` while a list holds its handle | abort | R26 | `f7b-reset-count.zk` |
| F8a | `scope { let buf = …; spawn Use(change buf) }` | ZK0141 | R27 | `f8a-scope-local.zk` |
| F8b | `spawn` inside a lambda borrowing the lambda's local, then an outer local | ZK0141; accept | R27 | `f8b-spawn-lambda.zk` |
| N3a | `let f = () => { n += 1 }; scope { spawn () => f(); spawn () => f() }` | ZK0140 | R24, R27 | `n3a-fnmut-spawn.zk` |
| N3b | spawning a lambda that captures a `Shared` | ZK0143 | R24, R27 | `n3b-local-spawn.zk` |
| N4 | `Mk()` returns `take () => s.AsStr()` with `s` moved into the lambda | ZK0126 in `Mk`'s lambda (D-110; it was ZK0121 at the use) | R22, R8 | `n4-fn-capture.zk` |
| N6 | `let w: any Writer = file; let w2 = w; w.Write(…); w2.Write(…)` | ZK0131 | R25 | `n6-any-alias.zk` |
| N7 | `arena.New(T{})` with a user `Drop` on `T` | ZK0170 | R26 | `n7-arena-drop.zk` |
| N8 | `attempt FileWriter.Create(p)` consumed by `match take` | accept (owner: ANL) | — | `n8-result-finish.zk` |
| N9 | `struct S { a: str[4] }`; `let a: u8[4]` copied | ZK0110; accept | R1, R2 | `n9-array-kind.zk` |
| MW1 | `stash(change list, tmp.AsStr())` through a function value; `tmp` dropped; `Print(list[0])` (§7.5) | ZK0121 | R8, R11, R12 | `mw1-fnvalue-writeback.zk` |
| MW2a | `MapEach[T, R, E](items: T[], f: (T) => R fails E, in alloc): List[R]` with `out.Push(try f(x))`; `let ws = MapEach(names, (s) => s.Trim())` kept | accept: G closes `R` over `f` to `T`, so the result inherits `items` and `f` | R7, R8 | `mw2a-mapeach.zk` |
| MW2b | `func Apply[T](f: (str) => T, x: str): T { return f(x) }` | ZK0125, fix `from(x)`; accepted with it | R7, R22 | `mw2b-apply-from.zk` |
| MW2c | `var out = ""; { let s = String.From("k"); out = Apply((x) => s.AsStr(), "x") }; Print(out)` with the fixed `Apply` | ZK0121: `out` inherits the capture's loan on `s` | R7, R8 | `mw2c-apply-capture.zk` |
| MW3a | `view struct Wrap { g: Guard }` with no `Drop`, `Guard.Drop` reading `g.v`; `var w = …; { let s = …; w = Wrap{g: Guard{v: s.AsStr()}} }` | ZK0129 (depth 1) | R23 | `mw3a-drop-depth1.zk` |
| MW3b | the same through `view struct Outer { w: Wrap }` | ZK0129 (depth 2) | R23 | `mw3b-drop-depth2.zk` |
| MW3c | the same through `List[Outer]` (`List` is `@may_dangle`; the exemption does not apply) | ZK0129 (depth 3) | R23 | `mw3c-drop-depth3.zk` |
| MW5a | `var v: ?view int = none; { let g = lock.Read(); v = g.Value() }; Use(v)` | ZK0121: the view borrows the guard place | R9, R13 | `mw5a-guard-place.zk` |
| MW5b | `Swap(change x, change x)`; `Swap(change p.a, change p.b)` | ZK0120; accept | R14, R18 | `mw5b-sibling-change.zk` |
| MW5c | `view struct Lexer { toks: List[str] }`, `Emit(change self, t: str) { self.toks.Push(t) }` | accept (mentions through fields, F16) | R11 | `mw5c-mentions.zk` |
| MW5d | `p.v = p.own.AsStr(); let {own, v} = take p; Print(v)` (NR8) | ZK0121 | R23, R18 | `mw5d-destructure.zk` |
| P8a | `AppendAll(change xs, xs.AsSlice())` | ZK0120 | R14 | `p8a-activation-slice.zk` |
| P8b | `list.RetainWhere((x) => list.Len() > 0)` | ZK0120 | R14 | `p8b-activation-lambda.zk` |
| P9 | `view struct S { own: String; v: str }`; `s.v = s.own.AsStr(); s.own.Clear(); Print(s.v)` | ZK0120 | R16 | `p9-inline-owned.zk` |
| P10 | `scope { cbs.Push(take () => { spawn Work() }) }; cbs[0]()` | ZK0130 | R24, R27 | `p10-spawn-lambda.zk` |
| P11 | `let w = try scope { let t = spawn Longest(names); try t.Wait() }; Print(w)` | accept: `w` borrows `names`, not the region | R7, R27 | `p11-wait-result.zk` |
| P12 | `for t in tasks { try t.Wait() }`; `for t in take tasks { try t.Wait() }` (07's examples, fixed by the `concurrency` writer) | ZK0151; accept | R21 | `p12-wait-take.zk` |
| P13 | `func Link(n: view Node, m: view Node) { n.next.Set(m) }` over two arena nodes; over an arena node and a stack node | accept; ZK0128 | R11, R13 | `p13-interior-param.zk` |
| P14 | `view struct F { name: str; regs: u64[16] }`, `func Regs(self): u64[] { return self.regs[..] }`; the same with `like(self)` | accept (borrow by default, D-111); ZK0125 | R9 | `p14-explicit-mode.zk` |
| P15 | `const Counter = Cell[int].New(0)`, set from two spawns | ZK0117 | R3 | `p15-const-cell.zk` |
| P16 | = MW5c | accept | R11 | — |
| P17 | `List[String].Pop()` result kept after `list.Clear()`; `Identity("x")` | accept (rule G alone, NEW-R03-1) | R6, R7 | `p17-g-only.zk` |
| G1 | `{ let g = cell.Borrow(); r = g.Value() }; Use(r)` | ZK0121 | R13 | `g1-refview.zk` |
| G2 | `{ var g = try m.Lock(); w = g.ValueMut() }; w += 1` | ZK0121 | R13 | `g2-mutex-guard.zk` |
| G3 | `let g = cell.Borrow(); let moved = take cell; Use(g.Value())` | ZK0121: the guard borrows the cell | R13, R18 | `g3-guard-container.zk` |
| L1 | `MapIter.Next(change self): ?U like(self)` returning `self.f(take x)` (§10.5) | accept | R8, R22 | `l1-map-adapter.zk` |
| L2 | = N4 | ZK0126 | R22 | — |
| L3 | `@derive(Copy) struct B` with `Bytes(self): u8[]`; `let f = () => b.Bytes(); Use(f())` | accept: `b` is captured by look | R24, R10 | `l3-copy-capture-view.zk` |
| A1 | `Words(text, in: buffer)` builds a `List[str, mem.Borrowed[mem.FixedBuffer]]` in the caller's buffer and returns it (04 §4.6) | accept: the result depends on `text` and borrows `buffer` (D-292) | R5, R26 | `a1-borrowed-return.zk` |
| A2 | the same list stored in `struct Index { words: List[str, mem.Borrowed[mem.FixedBuffer]] }` | ZK0110 | R1, R4 | `a2-borrowed-owned.zk` |
| A3 | `mem.AnyAlloc.From(fixed.Retain())` over a `FixedBuffer` (16 §3.5) | ZK0113 | R4, R26 | `a3-anyalloc.zk` |
| A4 | `var l = List[int].New(in: buffer); buffer.Reset(); l.Push(1)` | ZK0180 | R26 | `a4-borrowed-reset.zk` |
| A5 | `List[int].New(in: arena)` with a `local` `Arena`, then `arena.Reset()`; the same over `SharedArena` across two tasks | abort; abort (the count is atomic) | R26 | `a5-counted.zk` |
| A6 | `func Sum(change xs: List[int])` given a `List[int, mem.Arena]` | ZK0177 (D-105, 16 §3.4); accepted as `Sum[A](change xs: List[int, A])` or with a slice | R26 | `a6-allocator-instance.zk` |
| S1 | the zero-heap `Main` of 04 §4.6 | accept; `zaken audit memory --level heap-free` reports no heap (D-216) | R24, R26 | `s1-zero-heap.zk` |
| S2 | a `take` lambda capturing five words, with no `in` allocator in scope | ZK0133 | R24 | `s2-env-no-alloc.zk` |
| S3 | a borrowing lambda capturing a `u8[4096]` by look | accept; no allocation | R24 | `s3-borrow-lambda.zk` |
| E15-1 | the event bus of 15 §15.1 with `local take (Event) => void` and with `AtomicShared[Atomic[int]]` | accept; ZK0132 for a `local` lambda into a non-`local` field | R24 | `e15-1-bus.zk` |

### 10.2 The generated lattice

The generator belongs to TEST ([13-testing](13-testing.md)). This document
fixes its axes and its expectations.

| Axis | Values |
| --- | --- |
| backing | local, parameter, arena, static, borrowed allocator (D-104) |
| producer | slice, method, lambda, split, generic instance, view-struct method over a `change` field, call through a function value |
| holder | local, view struct, view struct with owned fields (D-36), list, lambda, task, `change` parameter written by the callee, interior cell |
| route | direct, helper, interface (`any I`), generic |
| conflict-op | none, read, write, move, drop, reset or clear |
| timing | the conflict before the last use of the view, or after it |
| exit | return, failure, cancellation, scope end |
| passing | by-value Copy receiver, by reference |
| scope | locals declared outside the scope block, inside it |
| drop | no user `Drop`, view kind with a user `Drop`, a `Drop` reached through drop glue at depth 1–3, `@may_dangle` |
| interior | none, `Cell`/`RefCell` with a view `T`, a guard |
| dynamic | none, `view any I`, `change any I` |
| static | none, static view in an owned struct |
| allocator | static, counted `local`, counted `Shareable`, borrowed |

**Enumeration.**
- The full product over the core axes backing × producer × holder ×
  conflict-op × timing × exit is 5 × 7 × 8 × 6 × 2 × 4 = 13,440 cells.
- A 3-wise covering array over all 14 axes adds about 3,000 cells (E). It comes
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
- an expected "abort" marks R26's counted cells.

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
  `scope/` (R27), `hard/` (§10.1, §10.5) and `fixit/` (§7.11.4).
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
- the three function types with captures, and lambda environments checked as
  `like(self)`;
- `Cell` and the guard shape;
- `scope`/`spawn`/`Task`;
- drops with and without `@may_dangle`, and drop glue at depth;
- the three allocator handle classes.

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

### 10.5 Adversarial programs for the newest rules

The fix backlog asks for one adversarial program for each of the newest rules
(its Section 18 closing paragraph). Each program below is a corpus case
(`tests/corpus/borrow/hard/nr*.zk`) whose first line is its verdict.

```zaken
// corpus: reject ZK0120
// NR1 (D-36, D-47, D-111): a view struct that owns a field. The default borrows; `like(self)` inherits.
view struct Lexer {
    text: str
    pos: int
    seen: List[int]                                    // owned (D-36): it no longer flips any mode

    func Peek(self): ?str {                            // default: borrows the lexer
        return if self.pos < self.text.Len() { self.text[self.pos..self.text.Len()] } else { none }
    }
    func PeekText(self): ?str like(self) {             // inherit: a view of `text` only
        return if self.pos < self.text.Len() { self.text[self.pos..self.text.Len()] } else { none }
    }
    func Advance(change self) { self.pos += 1 }
}
func Demo(change lx: Lexer) {
    let a = lx.PeekText()!                             // inherits `text`'s loans: survives Advance
    let b = lx.Peek()!                                 // borrows `lx`
    lx.Advance()                                       // ZK0120: `b` still borrows `lx`
    Use(a, b)
}
func Use(a: str, b: str) {}                            // a sink: each argument is a use
```

```zaken
// corpus: reject ZK0112
// NR2 (D-29): only literals, `const` items and `embed` results are static
struct Op {
    name: static str
    arity: int
}
func Builtin(): Op { return Op{name: "add", arity: 2} }    // accepted: a literal
func Named(line: str): Op {
    return Op{name: line.Trim(), arity: 0}                  // ZK0112: `line` is not static storage
}
```

```zaken
// corpus: reject ZK0121
// NR3 (D-50, round 3 F4): a cell store covered by its own owner's loan is added to the owner's holders
view struct Node {
    val: int
    next: Cell[?view Node]
}
func Demo() {
    var a = Node{val: 1, next: Cell.New(none)}
    { let r = view a; r.next.Set(r) }                  // R13: covered; the stored loan joins `a`'s holds
    let b = take a                                     // ZK0121: `a` is moved while it holds a loan on itself
    io.Print($"{b.next.Get()!.val}
")
}
```

```zaken
// corpus: reject ZK0120
// NR4 (D-52, D-290, round 3 F8): every argument's loans are live at activation
func AppendAll(change dst: List[int], src: int[]) {
    for x in src { dst.Push(x) }
}
func Demo(change xs: List[int]) {
    xs.Push(xs.Len())                                  // accepted: Len's shared access ends before activation
    AppendAll(change xs, xs.AsSlice())                 // ZK0120: the slice argument still borrows `xs`
}
```

```zaken
// corpus: accept
// NR5 and L1 (D-49, D-110): a lazy adapter returns `f`'s result under `like(self)`.
// `f` takes its argument by `take`, as Rust's `FnMut(Item) -> B` does, because `x` is a local of `Next`.
view struct MapIter[I: Iterator, U] {
    inner: I
    f: (take I.Item) => U
}
extend[I: Iterator, U] MapIter[I, U]: Iterator {
    type Item = U
    type Error = I.Error
    func Next(change self): ?U fails I.Error like(self) {
        if try self.inner.Next() is .Some(x) {
            return self.f(take x)                      // R8: inherits f's captures; no loan on `self.f`
        }
        return none
    }
}
```

```zaken
// corpus: reject ZK0126
// NR5b and N4 (D-110): a lambda may not return a view of its own environment
func Mk(in alloc): take () => str {
    let s = String.From("x")
    return take () => s.AsStr()                        // ZK0126: `s` was moved into the environment
}
```

```zaken
// corpus: reject ZK0131
// NR6 (D-53): a bare `any I` parameter is `view any I`, which dispatches look methods only
func Log(out: any io.Writer, line: str) fails io.IoError {
    try out.WriteAll(line.Bytes())                     // ZK0131: `WriteAll` takes `change self`
}
func LogFixed(change out: any io.Writer, line: str) fails io.IoError {
    try out.WriteAll(line.Bytes())                     // accepted: `change any Writer`
}
```

```zaken
// corpus: reject ZK0170
// NR7 (D-54, D-90): an arena element needs no drop glue at any depth
view struct Guard { v: str }
extend Guard: Drop {
    func Drop(take self) { io.Print($"{self.v}\n") }
}
view struct Wrap { g: Guard }                          // no `Drop` of its own, but drop glue through `g`
func Demo(arena: mem.Arena) {
    let w = arena.New(Wrap{g: Guard{v: "x"}})          // ZK0170: `Wrap` is not `NoDrop`
}
```

```zaken
// corpus: reject ZK0121
// NR8 (D-64, D-36): destructuring moves each field; a sibling's self-loan conflicts with the move
view struct Pair {
    own: String
    v: str
}
func Demo(in alloc) {
    var p = Pair{own: String.From("abc"), v: ""}
    p.v = p.own.AsStr()                                // `p` now holds a loan on `p.own`
    let {own, v} = take p                              // ZK0121: `p.own` moves while `v` borrows it
    io.Print($"{v}
")
}
```

```zaken
// corpus: reject ZK0126
// NR9 (D-58): compile-time code is borrow-checked like any body before it runs;
// only the evaluator's run-time loan tracking is off, and `zaken test --oracle` restores it
func Prefix(): u8[] {
    var buf = u8[4]{1, 2, 3, 4}
    return buf[0..2]                                   // ZK0126: the result views the local `buf`
}
const P = Prefix()
```

```zaken
// corpus: reject ZK0143
// NR10 (D-Q18, D-132): a view of a `local` value never crosses to a child task
func Demo() {
    let hits = Cell[int].New(0)                        // `Cell` is `local`
    scope {
        spawn () => hits.Set(hits.Get() + 1)           // ZK0143: the capture is a view of a `local` value
    }
    let shared = Atomic[int].New(0)                    // `Atomic` is `Shareable`
    scope {
        spawn () => { _ = shared.Add(1, .Relaxed) }    // accepted
    }
}
```

NR9's dynamic half has no static verdict. An aliasing violation inside
`unsafe` code that runs at compile time is not detected by the fast
evaluator (D-58). The same function under `zaken test --oracle` is reported by
Tree Borrows ([15-ffi-unsafe](15-ffi-unsafe.md) §7.14), and the oracle corpus
carries that case (`oracle/seeded/comptime-alias.zk`, 13-testing).

## 11. Review checklist

- [ ] The change names its `DEL`, `INV` and `REQ` IDs, and every new diagnostic
      names one rule.
- [ ] No new rule row without a design amendment, and the count stays ≤ 30.
- [ ] No special case for a named Std function or type. Std behaviour enters
      only through signatures, `@interior`, `@may_dangle`, the allocator handle
      class and catalog rows.
- [ ] The transfer is driven by catalog effect classes. No `MirOp` match and no
      catch-all arm.
- [ ] Tier 1's R16 exclusion uses `must`, never `may`, and only below a
      `Deref` (INV-BCK-2).
- [ ] Any new place projection has an overlap row and a drop-reach row.
- [ ] Every new or changed rule has accepted and rejected corpus cases, named
      in its "Deciding cases" cell, and the lattice cells it touches are re-run
      under the oracle.
- [ ] No body of another function is read.
- [ ] Allocation and time counters are unchanged or improved on the E-suite.

## 12. Items closed into the table

Every item is closed by a decision in
[../17-open-questions.md](../17-open-questions.md), and the decided rule is the
one in the table above (D-89: the design documents carry no open items). Each
row below names its disposition: **fixed** in a row (with the corpus cases
that decide it), **accepted as a risk** (with the gate that would expose it),
or **scheduled** (with its gate).

| # | Issue | Disposition | Row and decision | Deciding cases | Gate |
| --- | --- | --- | --- | --- | --- |
| OI-1 | Read literally, the 04 §4.3 kind table made `List[str]` Copy, which would double-free | fixed | R2; D-48, D-118 | N9, F3f | M1 lattice (producer=generic instance) |
| OI-2 | Inherit-only rule F lost the borrow of a temporary owned argument | fixed | R8: owned look arguments are borrowed; D-49. D-110 removed the function-value borrow that was added with it | MW2b, N4, L1 | M1 oracle |
| OI-3 | "A source parameter is passed by reference" would pass every `str` by reference | fixed | R10; D-49 | H20, F5 | M2 ABI corpus |
| OI-4 | W3's "subset" rejected H23, because each `arena.New` is a distinct loan | fixed | R13 "covered"; D-50 | H23, F6, P13 | M1 lattice (interior) |
| OI-5 | Two-phase `change` arguments were missing from 04 | fixed | R14; D-52; F8 completed it (D-119) | R14 examples, P8a, P8b | M1 lattice (conflict-op) |
| OI-6 | A mutating lambda into a Copy `(A) => R` reintroduced N3 | fixed | R24; D-51 | N3a, H4a | M1 lattice (holder=lambda) |
| OI-7 | `let w: any Writer` used an undefined mode | fixed | R25; D-53 | N6, NR6 | M1 lattice (dynamic) |
| OI-8 | "Arena `T` may not have a user `Drop`" had no bound spelling | fixed | R26 `T: NoDrop`; D-54, D-90 | N7, NR7 | M1 lattice (backing=arena) |
| OI-9 | 03 §3.6 said a view never depends on a `take` parameter | fixed | 03 §3.6 now summarizes this table (round3-consistency P3); R5, R9 | F4b | — (closed) |
| OI-10 | review-notes N5 allowed a view `T` in `Mutex` and `RwLock` | fixed | R13; D-28; review-notes corrected | R4 examples | — (closed) |
| OI-11 | The fact registry gave the scope region to ANL | fixed | BCK owns ZK0140–ZK0142, ANL ZK0143; D-56, D-69 | H21, N3b | M3 scope corpus |
| OI-12 | After D-36, `from(self)`'s mode depended on the struct's private fields | fixed | R9: borrow by default for every view struct, `like(self)` to inherit; D-47, D-111 | H24, P14, NR1 | M4 friction log counts `like` per 1,000 lines (DEL-BCK-M4-2) |

The original analysis of each item:

| # | Issue | Source | Proposed rule (now decided) |
| --- | --- | --- | --- |
| OI-1 | Read literally, the 04 §4.3 kind table makes `List[str]` Copy: it is a view kind, and views are "Copy unless … `change`". That would double-free. | 04 §4.3 | R2: an instance is Copy only if the generic is declared Copy and its arguments are Copy. View kind is a containment property, separate from Copy-ness. |
| OI-2 | Rule F said "inherits the sources of its arguments". For a `(String) => str` whose body returns a view of its owned look parameter, inherit-only loses the borrow of a temporary argument, which dangles. | 04 §4.3 F | R8: a function-value call depends on every source-capable argument with the R9 mode. An owned look argument is borrowed, and is passed by reference. |
| OI-3 | "A parameter that can be a dependency source is passed by reference" would pass every `str` by reference. | 04 §4.3 | R10: only borrow-mode sources are passed by reference. Inherit-mode sources do not refer to the parameter's own storage. |
| OI-4 | W3 says the stored loans must be a "subset" of the container's. Taken literally, H23 fails, because each `arena.New` creates a distinct loan on `arena`. | 04 §4.3 W3, §4.11 H23 | R13: "covered": the same loan, or a loan on the same or an enclosing place with the same or a stronger kind. This is sound because every access that conflicts with the covered loan conflicts with the covering one. |
| OI-5 | Two-phase `change` arguments are not in 04. They change acceptance (`list.Push(list.Len())`). | assignment; 04 silent | R14: a `change` argument's loan activates at the call. This is sound because the reserved loan permits only shared access before activation, and every access at activation is checked against every argument's live loans. |
| OI-6 | 04 §4.5 says "passing a lambda to a parameter of type `(A) => R` accepts anything". Accepting a mutating lambda into a Copy `(A) => R` reintroduces N3 through a parameter. It is also unstated whether `take (A) => R` may mutate its own captures. | 04 §4.5 vs N3 | R24: a `(A) => R` parameter accepts every non-mutating lambda, and a mutating one needs `change (A) => R`. In 1.0 a `take` lambda may not mutate its captures, and mutable owned state goes through `Cell`. |
| OI-7 | N6 writes `let w: any Writer`, but 04 defines only `view any I` and `change any I`. | 04 §4.5, N6 | R25: a bare `any I` is `view any I`, except as the type of a `change` parameter, where it is `change any I`. |
| OI-8 | "Arena `T` may not have a user `Drop`" has no bound spelling. | 04 §4.6, N7 | The type property "no drop glue" (SIG), used as the bound `T: NoDrop` on `Arena.New` (spelling decided by D-54, tightened by D-90). |
| OI-9 | 03-language §3.6 rule 2 said "a view never depends on a `take` parameter", and rule 5 said "kind decides meaning". Both predated the S-F1/S-F4 fixes. | 03 §3.6 | Follow 04 (R5, R9). 03 §3.6 has been updated by its owner. |
| OI-10 | review-notes N5 said a view `T` is allowed in `Mutex` and `RwLock`. 04 W3, 07 §7.6 and this table allow only `Cell` and `RefCell`. | review-notes N5 | Follow 04 (R13). |
| OI-11 | Fact registry: ANL owned "task crossing (`local`, `Shareable`, scope region)", but the scope region is a loan rule. | 00 §5 | BCK owns the scope-region loans and the owner-outside check (ZK0140–0142). ANL keeps `local` and `Shareable` (ZK0143). |
| OI-12 | After D-36, the mode of `from(self)` on a view struct cannot be read from the signature alone when the struct owns fields: the method may return a view of a view field (inherit) or of an owned field (borrow). | 04 §4.3, §4.5 (D-36) | R9 (D-111): every view struct source borrows by default, which is always sound and never depends on the fields. A method that returns only views of its view fields writes `like(self)` to inherit, and the body is checked against it. |
