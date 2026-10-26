# Zaken engineering design: moves, drops, must-finish, errors and task crossing

ID prefix: **ANL**. Status: design for review. Nothing here is implemented, and
no number in this document is a measurement. Budgets are labelled **D**, **E**
or **U** as in [../12-performance.md](../12-performance.md).

This document specifies four S6 analyses and one transform over MIR
([05-mir](05-mir.md)):
- initialization and moves (`analysis::moves`), and drop elaboration
  (`analysis::drops`);
- must-finish obligations (`analysis::musfinish`);
- error-set flow and `try` completeness (`analysis::errors`);
- task crossing (`analysis::tasks`).

The borrow checker (`analysis::borrow`) is specified in
[06-borrowck](06-borrowck.md) (prefix BCK). No analysis here reads or
recomputes a loan; scope regions are BCK's (D-69).

## 1. Purpose and scope

Each analysis is the **sole producer** of one fact type of
[00-architecture](00-architecture.md) §5 and the sole reporter of its
diagnostics:

| Analysis | Fact | Diagnostics |
| --- | --- | --- |
| `moves` | `MoveFacts`: initialization state at every point, move sites, drop points with their state | ZK0150–ZK0153 |
| `drops` | Elaborated MIR (phase `Elaborated`) | none (it runs only on clean bodies) |
| `musfinish` | `FinishFacts`: must-finish obligations and where they are discharged | ZK0420, ZK0423 |
| `errors` | `ErrorFacts`: error sets on every failure edge, catch coverage, the propagated set | ZK0416, ZK0417, ZK0418, ZK0419, ZK0421 |
| `tasks` | `TaskFacts`: values crossing into tasks (`local`, `Shareable`) | ZK0143 |

Scope regions (what a child task may borrow, ZK0140–ZK0142) are a borrow-checker
rule, reported by BCK ([06-borrowck](06-borrowck.md) R27; D-56, D-69).

**Non-goals:**
- Loans, conflicts, view dependencies and the scope region's conflict rules
  (BCK). Task escape (`Task` outliving its scope) is a BCK loan error: the
  `Spawn` row makes the handle a view of the scope state ([05-mir](05-mir.md)
  §7.9).
- Typing. Error sets of expressions, residual sets of partial catches,
  `defer` being `fails Never`, the `take () => void` type of `s.Spawn`'s
  argument, and `Shareable` bounds on Std signatures (`Channel.Send`) are S4
  facts ([04-types-hir](04-types-hir.md)).
- Path-sensitive reasoning beyond discriminant switches. A value moved under
  `if c` and used under a second `if c` is rejected, as in Rust (FAIL-ANL-6).
- Whole-program facts. Every analysis is per function, reads only its body,
  catalog rows, signatures and type properties (INV-X-5).
- Cancellation mechanics (masking counters, flags): [10-runtime](10-runtime.md).
  This document fixes only where cleanup is masked and which `catch` arms may
  receive `Cancelled`.

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_mir::analysis::moves` | Move paths, the two initialization dataflows, move checks | 1 reviewer |
| `zaken_mir::analysis::drops` | Drop elaboration, drop flags, open drops | **3 reviewers** (drops are soundness core, 00 §10) |
| `zaken_mir::analysis::musfinish` | Obligations, ZK0420, ZK0423 | 1 reviewer |
| `zaken_mir::analysis::errors` | Set flow, catch coverage, ZK0416–ZK0419, ZK0421 | 1 reviewer |
| `zaken_mir::analysis::tasks` | Crossing checks | 1 reviewer |
| `zaken_mir::analysis::dataflow` | The shared bitset dataflow engine (gen/kill, edge effects, RPO worklist) | 1 reviewer |

One writer per owner module per wave (00 §10).

## 3. Interfaces

### 3.1 Functions

```rust
// zaken_mir::analysis — each takes the Built body and read-only inputs, returns its fact and its diagnostics
pub fn moves(b: &MirBody, cat: &Catalog, props: &dyn PropsReader) -> (MoveFacts, Diags);
pub fn musfinish(b: &MirBody, cat: &Catalog, props: &dyn PropsReader, mv: &MoveFacts) -> (FinishFacts, Diags);
pub fn errors(b: &MirBody, cat: &Catalog, sigs: &dyn SigReader, props: &dyn PropsReader, mv: &MoveFacts) -> (ErrorFacts, Diags);
pub fn tasks(b: &MirBody, cat: &Catalog, props: &dyn PropsReader) -> (TaskFacts, Diags);
pub fn elaborate(b: &MirBody, mv: &MoveFacts, props: &dyn PropsReader) -> MirBody;   // Built -> Elaborated

pub struct Diags(Vec<Diagnostic>);   // zaken_diag model; sorted by (location, code) before return
```

### 3.2 Per-function schedule (S6)

```text
lower (S5) ─► moves ─┬─► borrow (BCK, reads MoveFacts; scope regions)
                     ├─► musfinish (reads MoveFacts)
                     ├─► errors (reads MoveFacts for attempt carriers, §7.4)
                     └─► tasks
              all clean ─► elaborate ─► S8 / S9 and the interpreter's run mode
```

- Within one function, the analyses run in this order on one thread; across
  functions, everything is parallel (00 §3).
- Every analysis runs even when an earlier one reported diagnostics, so one
  build reports every independent error. Only `elaborate` requires a clean
  body.
- The interpreter's oracle mode runs on **Built** MIR with dynamic drop flags
  ([../11-compiler.md](../11-compiler.md) §11.7), so it never trusts
  `elaborate`.

### 3.3 Facts produced

```rust
pub struct MoveFacts {
    pub paths: MovePathTable,                      // §4.1
    pub entry: BlockBits,                          // per block: (maybe_init, maybe_uninit) bitsets at entry
    pub drops: Vec<DropFact>,                      // one per Drop statement, in statement order
    pub moves: Vec<MoveSite>,                      // (location, path), sorted
}
pub struct DropFact { pub at: Location, pub path: MovePathId, pub state: InitState, pub cause: DropCause }
pub enum InitState { Init, Uninit, Maybe, Partial }   // Partial: some descendant path is maybe-uninit

pub struct FinishFacts { pub obligations: Vec<Obligation> }
pub struct Obligation { pub path: MovePathId, pub ty: TypeId, pub discharged_at: Range<u32> } // discharge sites

pub struct ErrorFacts {
    pub edges: Vec<(CallId, ErrorSetId)>,           // the set carried on each failure edge
    pub catches: Vec<CatchFact>,                  // per CatchInfo: members reaching each arm, residual set
    pub propagated: ErrorSetId,                     // union of what reaches Fail
}
pub struct TaskFacts { pub spawns: Vec<SpawnFact> }
pub struct SpawnFact { pub site: Location, pub crossing: Range<u32> } // range into a side vector; borrowed places are in LoanFacts
```

Each fact type's constructor is private to its producer module (INV-X-3).
`MoveFacts` is read by BCK, `musfinish`, `errors` and `elaborate`; the others
are read by diagnostics and tools (`zaken query`).

### 3.4 Facts read

| Fact | Producer | Used for |
| --- | --- | --- |
| MIR body, `MirSpans` | S5 ([05-mir](05-mir.md)) | Everything; spans only for diagnostics |
| `OpRow` columns `reads`, `writes`, `moves`, `consumes`, `absorbs`, `crosses`, `may_fail` | catalog | Every transfer function; no analysis matches on operation names (INV-X-4) |
| `Signature` (error sets, modes) | S3 | ZK0418, ZK0416, call effects |
| `TypeProps` (needs-drop, has user `Drop`, must-finish, `local`, `cancel_case`, `propagates_must_finish`) and `InstanceProps` | S3 / the props function ([05-mir](05-mir.md) §12 item 1) | Drop needs, obligations, crossing |

## 4. Data structures

### 4.1 Move paths

```rust
pub struct MovePathTable {
    pub paths: IdxVec<MovePathId, MovePath>,      // ≤ one per distinct moved, dropped or assigned place prefix
    pub by_place: IdxVec<PlaceId, Option<MovePathId>>,
}
pub struct MovePath {
    pub place: PlaceId,
    pub parent: Option<MovePathId>,
    pub first_child: Option<MovePathId>,
    pub next_sibling: Option<MovePathId>,
    pub kind: PathKind,                            // Local | Field | VariantField(case) | ConstElem
}
```

A move path exists for every place that appears as a `Move` operand, a `Drop`
target or an assignment destination, plus all its prefixes. Projections
through `Deref`, `DerefRaw`, `Index` and `Range` never form move paths: moving
out of them is an error (ZK0151, ZK0153), and assigning through them is a
write, not an initialization. Two kinds of path exist because of a type,
whether or not the body names them: the must-finish payload paths of §7.3,
and the `VariantField(Err)` path of the result local of every `attempt` whose
set is cancel-carrying (the carrier path of §7.4). So a result that is never
matched still has its `Err` path in the table. Such a **referent place** is initialized by
definition, so the overwrite drop of its old value needs no move path to be
checked: `musfinish` checks it by type (§7.3, D-137). A path's subtree is
contiguous in a pre-order numbering, so "the path and all its descendants" is
a bit range.

### 4.2 Dataflow engine

```rust
pub trait GenKill {                                // implemented by each analysis
    fn stmt_effect(&self, s: StmtLoc, state: &mut BitSet);
    fn term_effect(&self, b: BlockId, edge: EdgeKind, state: &mut BitSet);   // edge-specific effects
}
pub enum EdgeKind { Normal(BlockId), Fail(BlockId), Switch { target: BlockId, value: Option<u128> } }
pub fn forward_union<A: GenKill>(b: &MirBody, a: &A, entry: BitSet) -> BlockBits;
```

States are dense `u64` bitsets when the path count is ≤ 4,096 and chunked
sparse bitsets above it. Per-block entry states are stored; states inside a
block are recomputed on demand (tools, diagnostics). The worklist visits
blocks in reverse post-order; on the reducible CFGs lowering produces
(INV-MIR-15) a union lattice converges in at most d + 2 passes, where d is the
loop-nesting depth.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-ANL-1 | **Soundness of initialization.** If `moves` reports no diagnostic, no execution of the body reads, borrows or moves a place that is uninitialized at that point. | Oracle on every accepted corpus and lattice program (reads of uninitialized emulated memory are oracle failures) |
| INV-ANL-2 | **Exactly-once drop.** After elaboration, every owned value is dropped exactly once on every path that does not abort, and never after it was moved or consumed. | Oracle: the destructor trace of Elaborated MIR equals that of Built MIR run with dynamic flags; double drop or leak of a non-`Shared` value is an oracle failure |
| INV-ANL-3 | **One reverse order.** Drops and defers run in the reverse of declaration order, with no exception: the task-scope state `_s` is an ordinary local, declared first in its scope, so its join follows the drops of the scope's inner locals and precedes the drops of everything declared outside it (D-135). Elaboration never reorders statements. | Drop lattice axis (exit × holder × nesting); verifier phase rule; `drops/scope-guard` corpus |
| INV-ANL-4 | **Masked cleanup.** Every cleanup run that still contains a drop or defer after elaboration is bracketed by `CancelMask`/`CancelUnmask`, and no cleanup run contains a failure edge. | 05 verifier (INV-MIR-7); runtime corpus case: a blocking call inside a `Drop` during cancellation completes |
| INV-ANL-5 | **`take self` does not re-run `Drop`.** In a `take self` method declared on type `T` in `T`'s own module (`SelfParam { destructured: true }`, D-117), the end of `self` is a field-wise drop of the remaining fields; `T.Drop` is never called on `self` from inside such a method. | Corpus: a type with a `Drop` that counts calls and a `Finish(take self)`; the oracle counts 0 `Drop` calls after `Finish`, and 1 after an outside module's `Forget(take self)` |
| INV-ANL-6 | **No partial move out of a `Drop` type** except from a destructured `self` (INV-ANL-5); no move out through a view; no move out of a dynamically indexed element. | Corpus compile-fail families ZK0151–ZK0153; lattice "move site" axis |
| INV-ANL-7 | **Must-finish completeness.** If `musfinish` reports nothing, no value whose type is must-finish is dropped on a normal exit (scope end, return, break, continue, overwrite, discard) while initialized, including an overwrite through a view, a pointer or an index (D-137). | Oracle in must-finish mode: a normal-cause drop of a must-finish value is a failure; `finish/overwrite-through-view` corpus |
| INV-ANL-8 | **Error-set soundness.** If `errors` reports nothing, every value reaching `Fail` belongs to the function's declared set, and every catch dispatch is exhaustive over the set reaching it (the residual propagates through a marked `try`). | Error lattice (set × handler × path) under the interpreter; ZK0418 corpus |
| INV-ANL-9 | **Cancellation is never swallowed silently.** An accepted wildcard or member-type arm that can receive a cancel-carrying member either has every `Cancelled` case it can receive named by an earlier arm, or leaves only by re-raising the bound value unchanged, propagating another call's failure, or diverging. The `Err` payload of an `attempt` result over a cancel-carrying set is never dropped on a normal exit while it may be initialized; it is re-raised, moved out into such an arm, or moved as a whole into another place (D-138). | ZK0419 corpus (`errors/retry-loop`); error lattice axis "handler = wildcard / type arm / `attempt`, path = cancelled" |
| INV-ANL-10 | **No `local` crossing.** Every operand listed in a catalog row's `crosses` column has a non-`local` type (for views, a non-`local` referent) when `tasks` reports nothing. | Concurrency corpus; lattice "crossing type" axis; the oracle in multi-task mode checks that no `local`-typed allocation is touched from two tasks |
| INV-ANL-11 | **Retired: moved to BCK.** "A child borrows only places whose owner is declared outside its scope" (H21) is a borrow-checker rule, [06-borrowck](06-borrowck.md) R27 and ZK0141 (D-56, D-69). | — |
| INV-ANL-12 | **Catalog-only semantics.** Transfer functions read `OpRow` columns; no analysis names an `OpCode`, `Rvalue` variant or `IntrinsicId`. | INV-X-4 lint |
| INV-ANL-13 | **Determinism.** Facts and diagnostics are identical across runs and thread counts; diagnostics are sorted by (location, code). | INV-X-1 double-run and randomized-thread tests |
| INV-ANL-14 | **Generic bodies are analysed once.** No analysis runs per instance. A generic type parameter is treated as: may need drop, never must-finish, `local` unless bounded `Shareable`, possibly cancel-carrying when it is an error-set member. | Architecture test (S6 keys contain no type arguments); work counters (E4 re-analyses one body) |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-ANL-1 | The four analyses plus elaboration, excluding BCK, process ≥ 250K source lines/s per core. **E**: T1 allows 50K lines/s/core for the whole front end; this document's share is 20% of that time (moves 10%, errors + musfinish + tasks 5%, elaboration 5%). | Benchmark suite, `--timings` stage S6 per analysis |
| REQ-ANL-2 | Per-function memory of the moves analysis ≤ 2 × blocks × ⌈paths / 64⌉ × 8 bytes plus O(paths); no allocation per statement. | Allocation counters; the 10,000-statement pathology (≈ 1.5 MB at 2,000 blocks and 3,000 paths) |
| REQ-ANL-3 | Every diagnostic carries a primary span, the related spans (move site, the arm, the scope), and a machine-applicable fix where §7 lists one. | Fix-it tests (11 §11.7): applying the fix removes the diagnostic, adds none, and is idempotent |
| REQ-ANL-4 | E2 (private body edit): exactly one body re-analysed; E4: one generic body re-analysed, independent of its instance count. | Work-count invariants (12 §12.5) |
| REQ-ANL-5 | ZK0416 has a false-positive rate of 0 on the corpus (AF-L6 in 13-agent-tooling). | Corpus statistics |
| REQ-ANL-6 | Elaboration adds ≤ 1 drop-flag local per move path that is maybe-initialized at some drop, and none otherwise. | Corpus statistics; flag counter |
| REQ-ANL-7 | Each analysis is ≤ 1,500 lines per file and its functions ≤ 200 lines (INV-X-9). | Repository check |

## 7. Algorithms

### 7.1 `moves`: initialization and moves

**Inputs:** Built MIR, catalog, props. **Output:** `MoveFacts`; diagnostics
ZK0150–ZK0153.

#### 7.1.1 Effects

Two forward dataflows over move-path bitsets, both with union at joins:
**MaybeInit** and **MaybeUninit**. The entry state initializes parameters
(including `self` and the environment of a lambda) and leaves every other path
uninitialized. Transfer functions, driven only by catalog columns:

| Event | MaybeInit | MaybeUninit |
| --- | --- | --- |
| A write of place `p` by `Assign`, `Aggregate` destination or a call's `dest` (`writes` column) | gen subtree(p) | kill subtree(p) |
| A `moves` or `consumes` role on place `p` (`UseMove`, `Drop`, `Return`, `Fail`, take-mode arguments, `Spawn` env) | kill subtree(p) | gen subtree(p) |
| `StorageLive(l)`, `StorageDead(l)` | kill subtree(l) | gen subtree(l) |
| `Call` normal edge | gen subtree(dest) | kill subtree(dest) |
| `Call` failure edge | gen subtree(err local); **dest stays uninitialized** | kill subtree(err local) |
| Take-mode arguments of a `Call` | killed on **both** edges: the callee owns them even when it fails (05 §5.12) | |
| `Switch` on `Discriminant(p)`, edge to case `c` | kill the `VariantField` paths of every other case of `p` | gen them |

The last row is the only path-sensitive effect. It is what lets `match take`
on `?T` or `Result` discharge its contents (§7.3) and what keeps the payload
paths of inactive cases out of drops.

#### 7.1.2 Checks

For each statement or terminator, in order, against the state before it:

| Code | Rule | Fix |
| --- | --- | --- |
| ZK0150 | A read (`reads` role, `Borrow`, `Slice`, `Len`, `Discriminant`), a move, or a write to a **proper descendant** of a place `p` where `p`, any prefix of `p` or any descendant of `p` is maybe-uninitialized. Notes name the move sites (found by a backward search, run only on the error path) and "moved in a previous iteration" when the site is reached through a back edge. | If the type conforms to `Clone`: insert `.Clone()` at the move site (machine-applicable); otherwise none |
| ZK0151 | A `Move` whose place contains `Deref` or `DerefRaw` (moving out through a view or pointer, 04 §4.4) | `Replace`, `Swap` or `Take` named in the help; not machine-applicable |
| ZK0152 | A `Move` of a place `q` where a proper prefix of `q` has a type with a user `Drop` (`TypeProps.has_drop_impl`), unless that prefix is a destructured `self` | none |
| ZK0153 | A `Move` whose place contains `Index` or `Range` on a local fixed array | `Replace`/`Swap` in the help |

A read of a place that was **never** initialized on some path and never moved
(no `MoveSite` reaches it) cannot come from accepted source: Zaken bindings
require initializers. It is an internal error (INV-X-7), reported with the
body's MIR dump, not a user diagnostic.

Copy types never become uninitialized by a `UseCopy`; a take-mode argument of
a Copy type is a copy (04 §4.2).

#### 7.1.3 Complexity

O((statements + edges) × ⌈P / 64⌉ × (d + 2)) words of work for P move paths
and loop depth d. **Rejected:** a per-variable liveness scan (Go-style "used
after move" checking). It cannot express field-sensitive partial moves, and
elaboration would need the dataflow anyway.

#### 7.1.4 `take self` and destructured owners

04 §4.4 states two rules that interact: a `take self` method "ends by dropping
the remaining fields; `Drop` does not run again", and "partial moves out of a
type that has `Drop` are forbidden". A `Finish(take self)` that hands a field
to its caller (`return self.buffer`) needs both. This design resolves the
interaction with one rule:

> **Destructured self (D-64, D-117).** In a method with `take self` declared on
> `T` **in `T`'s own module** (in `T`'s body or in an `extend T` of that
> module), `self` is a destructured owner: partial moves out of `self` are
> allowed even if `T` has a user `Drop`, the end of `self` is a field-wise drop
> of the fields still initialized, and the method discharges a must-finish
> obligation. `T.Drop` is never called on it. Everywhere else, including a
> `take self` method in an `extend T` of another module and a `take x: T`
> parameter of another function, `self` is an ordinary owner: the full drop
> glue (`T.Drop`) runs at its end, ZK0152 applies, and a must-finish `T` that
> reaches that end on a normal exit is ZK0420. So an outside
> `func Forget(take self) {}` neither skips a guard's unlock nor a writer's
> flush.

Drop glue for a type with a user `Drop` is therefore just "call
`T.Drop(take self)`": the field drops happen inside `Drop`'s own body, by the
same rule. Lowering marks the parameter (`LocalKind::SelfParam { destructured:
true }`, [05-mir](05-mir.md) §4.1) only when the method's module is `T`'s
defining module, a declaration fact; `moves` exempts it from ZK0152;
`elaborate` emits the field-wise drop (§7.2).

### 7.2 `drops`: elaboration

**Inputs:** a clean Built body, `MoveFacts`, props. **Output:** the same body in
phase `Elaborated` ([05-mir](05-mir.md) INV-MIR-8).

For each `Drop { place, cause }` in statement order, with move path m and its
`DropFact.state`:

| State | Result |
| --- | --- |
| `Uninit` | deleted |
| `Init` | `Drop` (unconditional) |
| `Maybe`, no descendant ever moved | `DropIf { flag(m) }` |
| `Partial` (some descendant maybe-uninitialized) | **open drop**: struct and tuple → elaborate each field path in reverse declaration order; enum → `Switch` on `Discriminant` and elaborate the active case's fields; constant-indexed array elements → per element. Unmoved descendants are dropped whole. |
| `self` destructured, any state | open drop, field-wise; never `T.Drop` |

**Drop flags.** A `DropFlag` local per move path that is `Maybe` or `Partial`
at some drop. It is set to `false` at the path's `StorageLive` (or entry), to
`true` at each write of the path or an ancestor, and to `false` at each move of
the path or an ancestor. Flags are bool locals written by ordinary `Assign`
statements; code generation needs no special support. Paths that are never
`Maybe` get no flag (REQ-ANL-6).

**Order and masking.** Elaboration rebuilds the body through the `BodyBuilder`
([05-mir](05-mir.md) §7.1), adding blocks for open enum drops, `DropFlag`
locals and flag writes (worked example: 05 §7.5.1); it never reorders drops, so INV-ANL-3 carries over from lowering.
The `CancelMask`/`CancelUnmask` brackets placed by lowering stay; a bracket
whose run lost every drop and defer is deleted here for non-generic bodies,
and by S8 for instances ([05-mir](05-mir.md) INV-MIR-16). Cancellation is
therefore masked during every drop and defer, as 04 §4.2 and 07 §7.5 require.

**Generic bodies.** A drop of a value of type parameter `T` stays a `Drop` (or
`DropIf`); S8 turns it into nothing when the instance's `T` does not need drop.

Complexity: one forward pass, O(statements + Σ open-drop sizes). Open drops are
bounded by the type's field tree, which S3 caps (no recursive inline types).

**Rejected:** elaboration before the analyses (as an input to BCK). The
oracle needs pre-elaboration MIR with dynamic flags to stay independent of
this transform (11 §11.7), and BCK only needs the `DropFact` states.

### 7.3 `musfinish`: must-finish obligations

**Inputs:** Built MIR, props, `MoveFacts`. **Output:** `FinishFacts`;
diagnostics ZK0420, ZK0423.

**Which values carry an obligation.** A type is must-finish if it is declared
`@must_finish`, or it is an instance of a generic whose `TypeProps` has
`propagates_must_finish` (exactly the lang items `Option` and `Result`, set by
S3) with a must-finish argument (04 §4.5, 00 §5 `InstanceProps`). For each
local, the props function gives the set of **must-finish move paths** in its
type:
- the place itself **only if its type is declared `@must_finish`**;
- its fields whose types are declared `@must_finish`;
- for an `Option`/`Result` instance, **only the `VariantField` paths** of the
  must-finish payloads, never the root. The root of a `?FileWriter` carries no
  obligation of its own: after `match take opt { .Some(w) => …; none => {} }`
  the payload path is moved in the `Some` arm and killed by the inactive-case
  edge effect in the `none` arm, so nothing remains even though `opt` itself
  was never moved as a whole.

**Rule ZK0420.** At every `Drop` whose cause is normal (`ScopeEnd`, `Return`,
`Break`, `Continue`, `Overwrite`, `Discard`), report ZK0420 if either:
- any must-finish path under the dropped place is maybe-initialized in
  `MoveFacts`; or
- **(referent overwrite, D-137)** the dropped place contains a `Deref`,
  `DerefRaw`, `Index` or `Range` projection and its **type** has a must-finish
  path. Such a place has no move path (§4.1), and it is initialized by
  definition, so the type alone decides. This is the `Overwrite` drop that
  lowering emits for `*p = v`, `w = next` on a `change` parameter, and
  `ws[i] = w` on an array.

Drops with cause `Failure` are abandonment: the type's `Drop` runs, and that
is the intended behaviour (04 §4.2).

```zaken
// corpus: reject ZK0420
// The old writer behind the view is dropped by the overwrite without Finish: its buffer is lost
func Replace(change w: FileWriter, take next: FileWriter) {
    w = next
}
```

```zaken
// corpus: accept
// The fix the help names: take the old value out, then finish it
func Replace(change w: FileWriter, take next: FileWriter) fails io.IoError {
    let old = mem.Replace(change w, take next)
    try old.Finish()
}
```

What discharges an obligation, all through ordinary move facts:
- passing the value to a `take self` method (`Finish`) or any `take`
  parameter: the argument is moved, and the obligation moves to the callee.
  Only a destructured `self` (§7.1.4: a `take self` method of `T`'s own module)
  ends it without `Drop`; any other callee carries it to its own exits
  (D-117);
- `return` of the value, moving it into a field of another value, or `Spawn`
  moving it into a task (it is then the child's obligation);
- `match take` on an `Option`/`Result` holding it: the payload is moved into
  the arm's binding, which carries the obligation onward, and the inactive-case
  edge effect (§7.1.1) makes the `none`/`Err` path carry nothing.
  `attempt FileWriter.Create(p)` therefore works with an exhaustive
  `match take` (04 §4.5).

**Exception inside `Drop`.** In the body of a type's `Drop.Drop(take self)`,
the field-wise drops of the destructured `self` are abandonment by
definition, so their cause is treated as `Failure`. A must-finish field of a
must-finish type is otherwise finished in the outer type's `Finish`, where
the rule applies normally.

**ZK0422 (not this analysis): no must-finish generic arguments.** A generic
body cannot prove it reaches `Finish` (04 §4.9), so a must-finish type may
appear as a type argument only of a `propagates_must_finish` generic. This is
a type well-formedness rule with one pure implementation
(`props::check_must_finish_args`), reported by the type checker (D-87): S3 for
declarations (field types, signatures, aliases), and S4 for bodies at the end
of inference, when every instance is resolved ([04-types-hir](04-types-hir.md)
§7.4 item 4). `musfinish` does not report it.

`List[FileWriter]`, `F[FileWriter](w)` and `Task[FileWriter, E]` are rejected;
`?FileWriter` and `Result[FileWriter, E]` are accepted.

**Lambda environments.** 04 §4.5 lists the holders of a must-finish value:
locals, parameters and fields of must-finish types. A lambda environment is
not one of them: an ordinary or `take` lambda receives its environment by look
([05-mir](05-mir.md) §7.10), so its body can never move the value to `Finish`,
and dropping the lambda would drop the value silently. `musfinish` therefore
reports **ZK0423** for a `Closure` whose `Move` capture has a must-finish type,
**except** for a spawn entry: its body receives the environment by `take` and
runs exactly once, so the obligation moves into the child body, where the
ordinary rule applies (and a cancelled child drops it on its failure path,
15 §15.2 S9). A lambda that only borrows a must-finish value is unaffected.

**Fixes.** ZK0420: insert `try v.Finish()` before the scope end when the
enclosing function's set admits `Finish`'s set (machine-applicable), else
help text naming `catch`. For a referent overwrite, replace `p = v` with `let
old = mem.Replace(change p, take v)` and `try old.Finish()` under the same
condition. ZK0423: none; the help names finishing the value before the lambda,
or passing it to a `spawn` (04 §4.9).

Complexity: O(drops × must-finish paths per drop) bit tests, reading
`MoveFacts` only.

### 7.4 `errors`: error-set flow and `try` completeness

**Inputs:** Built MIR (including `CatchInfo`), signatures, props. **Output:**
`ErrorFacts`; diagnostics ZK0416–ZK0419, ZK0421.

**Division of labour with S4** (an interface requirement on
[04-types-hir](04-types-hir.md), [05-mir](05-mir.md) §3.3). S4 types every
expression, including the residual set of a partial catch, and records the
handling form of every call. S4 reports **no** failure-handling diagnostic.
Lowering always produces a well-formed CFG (an unmarked call propagates as if
`try` were present, tagged `TryMarker::Missing`). `errors` is the single
reporter of the codes below.

**Set representation.** An `ErrorSetId` interns a sorted vector of member
`TypeId`s. A type-parameter member `E` is one symbolic member; `S ⊆ D` holds
for a symbolic member iff the same parameter is a member of `D` (as in Swift's
typed throws). Subset and difference are merges of sorted vectors.

**Checks.**

| Code | Rule | Fix |
| --- | --- | --- |
| ZK0416 | A `Call` with `TryMarker::Missing` whose callee set is not `Never` | insert `try` (machine-applicable); alternatives `catch`, `attempt` |
| ZK0417 | A catch arm whose pattern meets no member still reaching it: for arms in order, `remaining` starts at the call's set; a member leaves `remaining` when an unguarded wildcard or member-type arm covers it, or when unguarded case arms have covered all its cases | delete the arm (machine-applicable) |
| ZK0418 | An `ErrWiden { to: D }` or `ErrInject` into `_err` whose operand set is not a subset of `D`, the function's declared set; the note lists the missing members | add the members to `fails` (machine-applicable), or wrap in `catch` |
| ZK0419 | A wildcard or member-type arm (guarded or not) that can receive a **cancel-carrying** member whose `Cancelled` case is not named by an earlier arm, and whose region has a **swallowing exit** (below) | insert, before the arm, an arm that names the `Cancelled` case and re-raises the value (machine-applicable; the exact text is 05 §5.9's) |
| ZK0421 | A `DiscardTemp` local (an implicit discard of a non-`void` value) | prefix `_ =` (machine-applicable) |

**Cancel-carrying members.** A member type is cancel-carrying if its
`TypeProps.cancel_case` is set (the case the error enum marks `@cancellation`;
the compiler never finds it by name, D-59), or it is a type
parameter (its instance may be one; INV-ANL-14).

**Swallowing exits (ZK0419).** The arm region is the set of blocks reachable
from `CatchArm.entry` before control reaches the catch's join block or leaves
the function. A forward pass over the region tracks the **carriers**: the arm
binding and every local assigned from a carrier by `UseMove`, `ErrWiden` or
`ErrInject`. An exit of the region is:
- **allowed** if it is a failure exit whose `_err` was assigned from a carrier
  (the value re-raised unchanged, possibly widened);
- **allowed** if it is the failure edge of a call made inside the arm (another
  failure propagates; the task stays failing, and cancellation is
  level-triggered, 05 §5.8);
- **allowed** if it diverges (a call returning `Never`, `Unreachable`, an
  infinite loop);
- **swallowing** otherwise: the arm produces a value, `return`s, `break`s,
  `continue`s, or `fail`s with a different value (wrapping `e` in a new error
  hides the `Cancelled` case from every later handler).

**Wrapping is a swallow; naming is not (R3-5, D-138).** `e => fail .Read(cause:
e)` over a set that can carry `Cancelled` is ZK0419: the new value's case is not
a cancellation case, so every outer handler, and the claim of a scope (07
§7.4), sees an ordinary failure. An arm that **names** the `Cancelled` case
before the wildcard may do anything, including mapping it to the outer type's
own `@cancellation` case or returning an exit code: naming is the deliberate
act, and the level-triggered flag still fails the task's next blocking call.
05 §5.8 has the accepted and rejected pair.

**`attempt` carriers (R3-2, D-138).** `attempt call` turns the outcome into a
`Result` local, and cancellation can then leave through data instead of an arm.
For an `attempt` whose set is cancel-carrying, the `VariantField(Err)` move path
of the result local is a **carrier path**; `moves` creates it from the type
(§4.1), so it exists even when the result is never matched, as in
`FetchForever` below. `errors` reads `MoveFacts` and
reports ZK0419 at every normal-cause `Drop` (scope end, overwrite, discard,
`break`, `continue`, `return`) of a place under which a carrier path is
maybe-initialized. The path is discharged:
- by `try r` (re-raise);
- by a `match` or `is` arm that moves the payload out: the arm's binding is
  then an arm carrier, and the region rule above applies to it, so an arm
  `.Err(.Cancelled) => …` before `.Err(e) => …` passes;
- by the discriminant edge into `.Ok` (the edge effect of §7.1.1 kills the
  `Err` path);
- by moving the whole result into another place: a container, a field, a call
  argument, a return value. The receiver now holds the data. ZK0419 is per
  function, so the obligation does not travel; this is the documented limit,
  and it is what lets `results.Push(attempt t.Wait())` collect every outcome
  (07 §7.4).

```zaken
// corpus: reject ZK0419
// Never terminates under cancellation: every retry fails at once with Cancelled, and the
// Err payload is dropped at the end of each iteration
func FetchForever(u: Url, in alloc): Page {
    for {
        let r = attempt http.Get(u)
        if r is .Ok(page) { return page }
    }
}
```

```zaken
// corpus: accept
// Terminates under cancellation: the Cancelled case is named and re-raised; Sleep is a second
// cancellation point
func FetchWithRetry(u: Url, in alloc): Page fails net.HttpError | task.Cancelled {
    var delay = 100.Millis()
    for {
        match attempt http.Get(u) {
            .Ok(page) => return page
            .Err(.Cancelled) => fail net.HttpError.Cancelled      // named: the guarded arm below cannot receive it
            .Err(e) if e.IsTransient() => {
                try time.Sleep(delay)
                delay = delay * 2
            }
            .Err(e) => fail e
        }
    }
}
```

**Masked bodies are exempt.** A `Drop.Drop` body and a `defer` block always
run with cancellation masked: every call of drop glue and every `defer` run is
bracketed (contract C7 of [10-runtime](10-runtime.md)), so no blocking call
there can fail with a `Cancelled` case. ZK0419 does not apply inside them, so a
`Drop` that ignores a close error (`_ = attempt fs.Remove(self.tempPath)`) is
accepted. A function such a body calls is checked normally.

Complexity: O(arm region size) per arm; O(catch arms × members) for coverage;
O(normal-cause drops × carrier paths) bit tests for `attempt` carriers.

**Facts for tools.** `ErrorFacts.edges` gives `zaken query` the set on every
failure edge; `catches` gives the members reaching each arm and the residual
set; `propagated` is the union of sets reaching `Fail`, which tools compare
with the declared set to suggest narrowing a signature (a tool hint, never a
build input).

### 7.5 `tasks`: task crossing

**Inputs:** Built MIR (with `SpawnInfo`), catalog, props.
**Output:** `TaskFacts`; diagnostic ZK0143.

The scope-region semantics are carried by MIR, not by this analysis:
- `Spawn` **absorbs** the environment's loans into the scope state `_s`, so a
  child's borrows stay live until the join. A `change` borrow given to one
  child excludes all other access until the scope ends; BCK reports the
  conflict (ZK0140 in [../15-edge-cases.md](../15-edge-cases.md)).
- `Spawn` gives the `Task` a shared loan of `_s`, so a `Task[T, E]` is a view
  of its scope; using it after the scope (or storing it in an owned value) is
  a BCK error.

The owner-outside check (H21, ZK0141) and `Task` escape (ZK0142) are BCK
rules too ([06-borrowck](06-borrowck.md) R27 and §7.7; D-69). `tasks` adds
the one check loans cannot express.

**ZK0143: a `local` value crosses into a task.** For every operation whose
catalog row has a non-empty `crosses` column (`Spawn`, `SpawnOwned`), each
crossing operand's type τ is decomposed into the components that cross:
- for an environment tuple, each field;
- for an owned component, τ itself;
- for a view component (`view T`, `T[]`, `str`, a view struct), its referent
  types (07 §7.6: "a look borrow across tasks requires the type to be
  non-`local`");
- for a function value, its function type, which is `local` iff a capture is
  `local` (04 §4.5).

A component is rejected if `InstanceProps.local` is set, or if it is a type
parameter without a `Shareable` bound. The note names the path to the `local`
part (for example `Session.cache: Cell[int]`), computed by the props function's
explanation query. Help: move the inner value instead (07 §7.6's `Cell[int]`
loss), or use `Mutex`/`AtomicShared` (D-71). Not machine-applicable.

`s.Spawn(f)` through a scope handle: S4 has already required `f: take () =>
void` (owned captures, `fails Never`, 03 §3.11); `tasks` checks only that its
function type is not `local` (the same ZK0143 rule on `SpawnOwned`'s `crosses`
role).

**`task.Blocking`, `task.WithStack` and `task.Enter`** also run a function on
another thread or task, but they are Std calls, not catalog operations (D-133).
Their crossing check is S4's: the parameter's written function type is
non-`local`, so a lambda with a `local` capture, or a view of a `local` value,
fails the coercion (R24, ZK0132). The rule is the same as ZK0143's
decomposition, and `tasks` does not repeat it.

`Task[T, E]` and the `Scope` handle are `@local` (D-132): a `Task` or a scope
handle among a spawn's crossing operands is ZK0143.

Complexity: O(spawn sites × crossing components).

**Freestanding mode.** S4 rejects `scope` and `spawn`; no crossing row occurs.

### 7.6 Diagnostic codes

Codes are registered in the diagnostic catalogue of
[11-diagnostics-tooling](11-diagnostics-tooling.md), which owns their text and
the ≤ 250 budget. This document introduces six codes, uses six from
[../05-errors.md](../05-errors.md) §5.9, and lists [09-codegen](09-codegen.md)'s
one new code so the census of S6–S8 codes is in one place:

| Code | Owner analysis | Status |
| --- | --- | --- |
| ZK0150 use of a moved value | `moves` | new |
| ZK0151 move out through a view or pointer | `moves` | new |
| ZK0152 partial move out of a type with `Drop` | `moves` | new |
| ZK0153 move out of a dynamically indexed element | `moves` | new |
| ZK0143 a `local` value crosses into a task | `tasks` | new (ZK0140–ZK0142 are BCK's, D-69) |
| ZK0416–ZK0419, ZK0421 | `errors` | from 05 §5.9 |
| ZK0420 | `musfinish` | from 05 §5.9 |
| ZK0422 a must-finish type as a generic argument | TYP: S3 (declarations), S4 (bodies) (D-87); allocated in ANL's block | new |
| ZK0423 a must-finish value captured by a non-spawn lambda | `musfinish` | new |
| ZK0801 instantiation depth exceeded | `mono` ([09-codegen](09-codegen.md) §7.1) | new, listed here for the code census |

### 7.7 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| One combined "ownership" analysis computing moves, loans and obligations | Two producers would share state; Buk's audit traced 10 of 22 wrong-code defects to producers that disagreed (11 §11.3). Separate analyses read one `MoveFacts`. |
| Error-set checks in S4 only | ZK0419 needs path facts (the arm's exits); splitting the codes between S4 and S6 would give failure handling two reporters |
| A dedicated scope-region rule in BCK | The `absorbs` column expresses it with ordinary liveness; one fewer rule in BCK's ≤ 30-rule table |
| Rejecting every wildcard arm on a cancel-carrying set | Forces `.Cancelled` arms where the arm already re-raises; 05 §5.8 asks only that cancellation is not swallowed |
| Must-finish checked by a type rule alone | Whether a value reaches `Finish` is a flow fact; only the generic-argument half is a type rule (ZK0422, reported by TYP) |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-ANL-1 | wrong code | `moves` misses a use after move (a transfer function ignores a `moves` role) | Oracle (read of a moved emulated allocation) | Fix the transfer function; a lattice cell for the operation; a second defect of the class triggers a design amendment (00 §10) |
| FAIL-ANL-2 | wrong code | Elaboration drops twice or leaks (flag set on the wrong edge, open drop of the wrong case) | Oracle destructor-trace comparison (INV-ANL-2) | Fix; 3-reviewer change |
| FAIL-ANL-3 | wrong code | A child task outlives an owner it borrows (H21 hole) | Oracle in multi-task mode; scope lattice | Fix BCK's R27 check (06, D-69); check `LoanFacts` transitivity |
| FAIL-ANL-4 | wrong code | A `local` value crosses (props computed `local` wrong, or a component kind missed) | Oracle multi-task mode; crossing lattice | Fix the props function (S3/RES) or the decomposition here |
| FAIL-ANL-5 | internal error | Read of a never-initialized place | §7.1.2 | Regression test in the same change (INV-X-7); the lowering bug is fixed |
| FAIL-ANL-6 | false rejection | Path-insensitive moves (`if c { take x }` … `if not c { Use(x) }`) | Corpus; ZAB friction reports | Accepted limitation (as Rust); the diagnostic suggests restructuring |
| FAIL-ANL-7 | false rejection | ZK0419 on a generic catch whose `E` is never cancel-carrying | Corpus | Re-raise with `fail e`; documented in the diagnostic's help |
| FAIL-ANL-8 | false rejection | ZK0420 on a must-finish value finished through a helper that takes it by `change` | Corpus | By design: only `take` discharges; the help names it |
| FAIL-ANL-9 | performance cliff | Move-path explosion on wide structs or long constant-indexed arrays | P counter per body; pathology fixtures | Chunked sparse bitsets; arrays beyond 64 constant-indexed elements collapse to one path (moves of individual elements are then ZK0153) |
| FAIL-ANL-10 | performance cliff | ZK0419 region walks repeated per arm on deeply nested catches | Counter of blocks visited per catch | Memoize region membership per catch |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-ANL-M0-1 | M0 | Module skeletons; the dataflow engine API; size budgets wired into the repository check | Repository check passes on the skeleton |
| DEL-ANL-M1-1 | M1 | The Zaken-0 rule-table rows for moves, drops (with defers and the scope state in reverse order, D-135), must-finish (with the referent overwrite, D-137), cancellation masking, `attempt` carriers (D-138) and task crossing | Rows reviewed against 04 §4.2, §4.4, §4.5, 05 §5.8, 07 §7.2/§7.6; the toy-IR prototype implements them and passes H5b, H21, H22 |
| DEL-ANL-M2-1 | M2 | `dataflow`, `moves` with ZK0150–ZK0153 | Moves corpus and lattice cells pass; INV-ANL-1 under the oracle |
| DEL-ANL-M2-2 | M2 | `drops` (elaboration, flags, open drops, destructured self) | INV-ANL-2, 3, 5 under the oracle on the M2 corpus; REQ-ANL-6 |
| DEL-ANL-M3-1 | M3 | `musfinish` with ZK0420 (including referent overwrites) and ZK0423 | INV-ANL-7 under the oracle; `attempt` + `match take` corpus accepted; `List[FileWriter]` rejected; the two `Replace` cases of §7.3 |
| DEL-ANL-M3-2 | M3 | `errors` with ZK0416–ZK0419 (including `attempt` carriers and wrapping), ZK0421 | `lattice/expect-errors.toml` met (set × handler × path × route); REQ-ANL-5; fix-it tests; the retry-loop pair of §7.4 and the wrapping pair of 05 §5.8 |
| DEL-ANL-M3-3 | M3 | `tasks` with ZK0143 | `lattice/expect-tasks.toml` met; concurrency corpus (07 §7.3 patterns 1–8 accepted, the view-`Wait` case rejected; 15 §15.1 rejections) |
| DEL-ANL-M3-4 | M3 | Performance: REQ-ANL-1, 2, 4 | Gated at the 2b exit with T1–T3 |
| DEL-ANL-M4-1 | M4 | Masked cleanup connected to the Std runtime; elaborated MIR consumed by Cranelift | INV-ANL-4 runtime case passes natively; differential test interpreter vs native on the drop lattice |
| DEL-ANL-M5-1 | M5 | Analyses run on generated declarations exactly as on source | Reflection/derive corpus: diagnostics point into `.zaken/gen` files with origin spans |
| DEL-ANL-M6-1 | M6 | `zaken query` access to `MoveFacts`, `FinishFacts`, `ErrorFacts`, `TaskFacts` | LSP/MCP queries answer "why is this moved", "what can this call fail with", "what crosses here" from stored facts without re-running analyses |
| DEL-ANL-M7-1 | M7 | Alignment with the mechanized Zaken-0 proof | Each INV-ANL is either a theorem of the proof or recorded as a tested assumption |

## 10. Tests

- **Corpus families:** `corpus/moves/*` (one case per ZK0150–ZK0153 rule plus
  accepted near-misses), `corpus/drops/*` (order, flags, open drops, enums,
  destructured self, defers, the scope state in reverse order with a lock
  guard declared inside the scope, D-135), `corpus/finish/*` (ZK0420 per
  normal cause, referent overwrites, discharge forms, `?T`/`Result`, ZK0422
  per position), `corpus/errors/*` (ZK0416–ZK0419, ZK0421; partial catch;
  generic `E`; `attempt` carriers; wrapping), `corpus/tasks/*` (the eight
  patterns of 07 §7.3; ZK0143 per component kind, including `Task` and
  `Scope`; H5b; H21 and ZK0141–ZK0142 are in BCK's `scope/` family).
- **The scope-guard case** (R4-7). A `Mutex` guard declared inside a scope is
  dropped before the join, so a child that locks the same mutex proceeds:

  ```zaken
  // corpus: accept
  // expected drop trace: `g` released, then the join; the child then locks and increments
  func GuardInsideScope(m: Mutex[int]) fails LockError {
      try scope {
          var g = try m.Lock()
          g.value += 1
          spawn () => { var h = try m.Lock(); h.value += 1 }
      }                                    // inner drops (g), then the join (D-135)
  }
  ```

- **Expectation tables (round-3 F8).** ANL owns three of the five lattice
  tables of [13-testing](13-testing.md) §3.3; each is declarative and never
  generated from the checker:
  - **`lattice/expect-errors.toml`** (TEST-L2): per (set, handler, path,
    route) the expected verdict (accept or the code), the propagated set and,
    for a cancellation path, whether the task ends cancelled;
  - **`lattice/expect-moves.toml`** (TEST-L3): per cell the verdict, the
    expected drop trace (order and count, INV-ANL-2/3) and the must-finish
    discharge;
  - **`lattice/expect-tasks.toml`** (TEST-L4, with BCK for R27): per (crossing
    type, capture mode, owner placement, exit) the verdict (ZK0143, ZK0141 or
    accept) and, for an accepted cell, the scope's result under collect-all.

  The axes TEST adds are **accepted**: the route axis of L2 (direct, helper,
  lambda, generic instantiated with `Never`, `try for`, interface method),
  because ZK0419 and ZK0416 must hold on every route; and the exit axis of
  L4, with the values normal, child failure consumed, child failure
  unconsumed, early exit (`return`, `break`), parent cancellation and
  explicit `Cancel`, because they decide the claim (D-130). TEST-L5's table,
  `lattice/expect-cancel.toml`, is RT's with ANL ([10-runtime](10-runtime.md)
  §10).
- **Lattice axes** (generated by 13-testing):
  - moves: value kind (Copy, owned, `Drop` type, enum) × move site (local,
    field, variant field, constant element, dynamic element, through a view)
    × control shape (straight, branch, loop, match) × later use;
  - drops: exit (fall-through, return, break, continue, failure,
    cancellation) × holder (local, field, defer, task-scope state) × nesting
    (0–3);
  - must-finish: holder (local, `?T`, `Result`, field of a must-finish type,
    generic argument, lambda `Move` capture, spawn capture, referent of a
    `change` view or an index) × discharge (`Finish`, `take`, `return`,
    `match take`, `mem.Replace` then `Finish`, none) × exit;
  - errors: set (one member, several, generic `E`, cancel-carrying) × handler
    (`try`, full catch, partial catch, wildcard, member-type arm, wrapping
    arm, named `Cancelled` arm, `attempt` with its result dropped, matched or
    moved) × path (success, failure, cancellation) × route (TEST);
  - tasks: crossing type (owned, view, function value, `local`, generic with
    and without `Shareable`, `Task`, `Scope`) × capture mode × exit (TEST); the
    inside/outside owner axis is BCK's, 06 §10.2.
- **Oracle:** every accepted program runs on Built MIR under the provenance
  oracle, in must-finish mode and multi-task mode; INV-ANL-1, 2, 7 and 10
  are checked there.
- **Benchmarks:** E2 and E4 work counts (REQ-ANL-4); the 10,000-statement
  function and a struct with 1,000 fields (FAIL-ANL-9).

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. Does every transfer function read catalog columns, with no match on
   operations and no catch-all arm?
3. Is the fact constructed only in its producer module, and does no analysis
   recompute another's fact (it reads `MoveFacts`)?
4. Do the call effects distinguish the normal and failure edges (dest
   initialized only on the normal edge; take arguments moved on both)?
5. Does elaboration preserve order, keep masks around non-empty cleanup runs,
   and never call `T.Drop` on a destructured `self`?
6. For a new diagnostic: is it registered with DIAG, does it carry related
   spans and a fix where one exists, and does a fix-it test cover it?
7. Generic bodies: is a type parameter treated per INV-ANL-14?
8. Are diagnostics sorted and facts free of hash-map order (INV-X-1)?
9. Was the oracle corpus rerun for any change to `moves` or `drops`?

## 12. Open items

1. **Closed (D-64, D-117).** `take self` and partial moves: a `take self`
   method of the type's own module may destructure `self` without running
   `Drop`, the one permitted way to move fields out of a `Drop` type; 04 §4.4
   states it.
2. **Closed (D-59).** The cancellation case is marked `@cancellation` and
   stored as `TypeProps.cancel_case`; ZK0419 and cancellation points read it.
3. **Closed (D-63).** `analysis::errors` is the only reporter of ZK0416–ZK0419
   and ZK0421; body checking records how each call's failure is handled and
   reports nothing.
4. **Closed (D-69).** Scope-region diagnostics ZK0140–ZK0142 belong to BCK;
   `tasks` reports only ZK0143.
5. **Closed (D-87).** ZK0422 (a must-finish generic argument) is reported by
   the type checker, S3 for declarations and S4 for bodies, through one pure
   function; `musfinish` reports ZK0420 and ZK0423 only.
