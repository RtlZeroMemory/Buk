# OWNERSHIP closeout designs: PARTIAL-MOVE (BB2) and general disposition tracking (BB1 NEW)

BP-R167, BP-R173. The coordination directory is read-only for members, so this design lives on the member branch.

## A. PARTIAL-MOVE-RECLAIM-001 (BB2, ratified BP-R94)

**Rule.** A move of a storage field out of an owner `o` (an owned local, or a `take` parameter) whose other fields own storage is admitted when `o` is a plain struct, with no `@cleanup` routine, no MustDrop root and not sealed. The two spellings are `o.F is P` with `take` bindings and `let x = take o.F;`, nested to any depth (`o.B.C`). From the move on, `o` is *split*:
- a read, borrow, change or move of a remaining field is admitted;
- a use of the moved field is SEM117 (use after move);
- a whole use of `o` is a new error that names the moved field: read, `take`, a borrow, `change`, `use`, a return, or a second split of the same field.
On every exit the remaining storage fields are reclaimed exactly once: normal end, `return`, `break`/`continue`, a failure edge and a panic edge.

**Mechanism: one owner, the binder's split, with no new HIR or MIR facts.**
1. **Binder (BodyBinding).** At the move, the binder rewrites the owner into a whole-owner destructure. It already admits `o is S { F: P, G: take g }` (run/recursive-storage/destructure-node-take-next):
   - the `is` spelling binds as `o is S { F: P, G1: take $g1, ... }`;
   - the `let` spelling binds as an irrefutable split, `$g1 = take o.G1` for each remaining field and `x = take o.F`, after which `o` is retired whole (`Available = false`, as a whole move);
   - the hidden locals `$gi` are ordinary owned locals in the current scope, and a `bodyState.Splits: Map<LocalId, Map<FieldId, LocalId>>` sends a later `o.Gi` to `$gi`.
   HIR and MIR see only today's forms: a whole move of `o`, owned locals, and their scope-exit cleanup. Their verifiers (HIR ownership, MIR cleanup plan, MIR057, the drop-flag rules) check the result unchanged. No fact crosses a `.bki`: the split is body-local.
2. **On the false edge of `is`,** `o` stays whole, since the destructure moves nothing when the pattern does not match. That is today's semantics of a whole-owner pattern.
3. **Joins.** A split on one path is a whole move of `o` on that path. Today's moved-on-some-paths rule decides (SEM169/SEM117 on a later use), and today's drop flags reclaim `o` whole on the other path.
4. **Loops.** A split of an owner declared outside the loop is a move in a loop, SEM123 as today.
5. **`defer` and `use` (F1 lesson).** A pending `defer` that captures `o`, and a `use` armed over `o` or a field of it, keep today's rule: moving a captured or armed local is rejected (the defer-alias rules, SEM-ArmedUses). The split therefore never runs under an exit action that still reads `o`. The `$gi` are ordinary locals: an action registered later that captures `$gi` follows the ordinary rules.
6. **A `take` parameter of a fallible function.** The split moves the owner into locals. Today's walk calls that path incomplete (SEM174) unless the fields are disposed of before every failure edge, which is part B.

**Unsafe twins (fail pins):**
- use of the moved field after the split;
- whole read, take, return or `change` of `o` after the split;
- a split in one branch, then a whole use after the join;
- a split inside a loop;
- a split of a `@cleanup` or MustDrop owner (SEM207 as today);
- a split under a pending `defer` that reads `o`;
- a second split of the same field.

**Valid cells:** the spec example (both spellings in one cell), a nested `o.B.C` split, an early `return`, `break`/`continue` and a panic path. Each must run 42 natively and in an oracle build, and each counts reclaims with a counter.

## B. General disposition tracking (BB1 NEW; `fallible-take-sound-false-rejections`, ten shapes)

**Rule.** The owner walk (FunctionSummaries.analyzeTake, its HirCallContracts twin and the MIR re-derivation) becomes path-sensitive. It tracks *carriers*: locals whose value holds the owner, put there by a move into an aggregate, a hands-back call result or a closure capture.

**Carrier sites (the shapes):**
- A move into `let h = <aggregate | hands-back call | closure>` makes `h` the carrier (ThenCommit, FailViaLocal, UseCleanup, ClosureInvoke).
- A carrier, or a hands-back call value, reaching a disposition site disposes of the owner:

  | Site | Disposition | Shapes |
  | --- | --- | --- |
  | `take h` into a non-hands-back callee | the callee's disposition | ThenCommit, WrapThenCommit |
  | a propagated failure payload | Returned | FailViaLocal, FailWrap |
  | `use h` | Discharged by the cleanup of `h`'s type | UseCleanup |
  | invoking the carrier closure | its capture's invocation disposition | ClosureInvoke |
  | a store into a parameter-reached place | ReturnedSite, as a parameter-reached insertion is today | ChangeParam |

- Positions matter. A failure edge reached while a carrier is live, and not disposed of on that edge, marks the path incomplete (SEM174). StoreThenReturn's store comes after its last failure edge, so it is complete.

**Callee consumption facts** (ChangeLocalConsume, ThunkIntoResultCallee).
- A new per-function summary, `TakeConsumption` per Take parameter: `Consumed` (disposed of on every path, never stored where it outlives the call) or `MayRetain`. It is derived by the same walk for every function, fallible or not.
- `MayRetain` replaces the call-site retention guess for `change` arguments (Count consumes `l`), and stays conservative for write-authority arguments (BP-R61 stays rejected).
- It also replaces the result-type hands-back gate when the result cannot hold the parameter (Run consumes `f`).
- It is projected into the `.bki`, which joins the integration's one format step with `k:`, and it is re-derived by HIR and MIR (HIR049/MIR057 refuse a forged `Consumed`).
- It is verified source-free.

**Unsafe twins that must stay rejected:**
- every `fail/control/fallible-take-*` pin;
- the BP-R61 retention pins;
- a failure edge between carrier creation and disposal;
- a carrier stored into a local container;
- a callee that keeps the parameter in a `change` argument (`MayRetain`);
- a forged `.bki` `Consumed`.

**Order.** A, then B; each part has its own commit, evidence and READY.
