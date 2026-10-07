# Borrow backlog, September 2026 (BORROW-CLOSEOUT-001)

One deduplicated list of everything the borrow program (BM1) left open: the
non-blocking findings of every story-1 and story-2 writer and reviewer
(`.buk/reviews/borrow-story-001/backlog-*.md`), the backlog items in the
coordinator's landing log and rulings, and the deferred work of the two
fix slices that did not land (R3 and R2b). It is an input to the two
re-review prompts (BORROW-RE-REVIEW-001) and to the one fix round after it
([BORROW-FIX-ROUND-001](../slices/BORROW-FIX-ROUND-001.md)). It changes no
code.

Compiler: `f6db3b2d` (story 2 through S4, BORROW-SPLIT-002); story 2 completed with S5 at `66aab7b5`. The prep ran
every probe on `9d2d934c` (story 1) and `3ebacc43` (S1a); this refresh reran
all of them, plus nine new probes (`fx01` to `fx09`), on a fresh Release
build of `f6db3b2d`. S5 (BORROW-OWNERS-007, `66aab7b5`) landed afterwards;
its findings are added from its commit and backlog (WC-19, IE-40, CS-25 to
CS-28, TG-26), not from a rerun of the probes. Written by Claude Opus 5.5 on 27 and 28 September
2026, in a sprint-mode docs slice (BA5/BA7): no reviewers.

## How to read and rerun it

- **Probes.** Every item marked **Y** or **N** was compiled and run on
  `f6db3b2d`. The programs are in
  [borrow-backlog-2026-09-probes/](borrow-backlog-2026-09-probes/) (103 files,
  borrow-matrix case format; the file name prefix is the item's probe name;
  each header states the correct verdict, not today's):

  ```powershell
  pwsh ./tools/borrow-matrix.ps1 run -Path roadmap/assessments/borrow-backlog-2026-09-probes
  ```

  On `f6db3b2d`: 47 ok, 10 wrong code (WC-07 and the nine `fx` probes),
  18 false rejections, 28 internal errors, 1 unsupported. They are
  deliberately outside `tests/borrow-matrix/`: BORROW-MATRIX-003 puts every
  stored program outside `audit/` into the S3 sample, and most of these still
  fail. The fix round moves each fixed probe into the corpus (TG-16).
- **Repro column.** **Y**: reproduces on `f6db3b2d`. **N**: fixed (the probe
  gives the right outcome). **P**: pinned by a committed corpus case (for a
  fixed item, the case that proves the fix; not rerun separately, the corpus
  passes on main). **-**: not a program (code, docs or process), or not rerun
  (the reason is given).
- **Covered by.** The story-2 slice that fixed it (S1a, S1b, S2, S3, S4, S5,
  S5a; the parallel fix slices R2, R5, R5b, R6, R8), a queued spec that owns
  it, or its group in the fix round (G1 to G8, see the next section). "none"
  means nothing owns it yet.
- **Classes.** The seven classes of the close-out brief, plus CODE STRUCTURE
  (one owner, BA3 wildcard arms, function size, duplicates) and TEST GAP.

## Whole-matrix baseline

`pwsh ./tools/borrow-matrix.ps1 run` over the whole store: on `9d2d934c` and
`3ebacc43`, 649 programs (`audit`, `m6`, `m7`, `m8`, `t1`): **590 ok, 58
unsupported, 1 internal error (OOS-01, LNK006), 0 wrong code**. Story 2 added
the hand-written `o3` programs and put every program outside `audit/` into
the S3 sample (S5a). The landed story-2 slices each report the audit set at
460 ok, 58 unsupported, 0 internal errors, 0 wrong code, and the hand-written
set at 134 of 136 (t1 LNK006, marked `known-failure`, and
`m7/i1-erased-arg-let-bound-span`, whose header expected SEM202 where S2's
D-1 gives SEM125; re-pinned to SEM125 in this slice and rerun: ok). The 58
unsupported programs are outside the oracle (syntax the audit guessed,
`List.Add` needing `Rejected`, `SEM124 field transfer requires Phase 3 place
analysis`); none is an internal error.

## Counts

| Class | Items | State on `f6db3b2d` | Open |
| --- | --- | --- | --- |
| WRONG CODE | 19 | 6 fixed (WC-01, WC-02, WC-04, WC-05 and WC-06 by story 2, WC-03 before); WC-07 to WC-13 reproduce (10 probes); WC-19 is pinned by a known-failure matrix case; WC-14 to WC-18 not rerun (probes of other slices, or on the R3 and R2b branches) | 13, all in the fix round |
| INTERNAL ERROR | 41 | 14 fixed (IE-01, IE-02a, IE-02b, IE-03, IE-07, IE-08 and IE-15 by story 2); 15 reproduce; IE-29, IE-30 and IE-31 to IE-40 not rerun (probes of other slices) | 27 |
| FALSE REJECTION | 29 | 7 fixed (FR-01 and FR-02 by S2); 14 reproduce, 3 pinned; FR-23 points to IE-17; FR-24 to FR-29 not separate programs or not rerun | 21 |
| DIAGNOSTIC QUALITY | 20 | 2 fixed (DQ-06 by S2) | 18 |
| DOCS | 14 | 1 done, 1 covered | 12 |
| PRECISION PROPOSAL | 18 | deferred by rule | 18 |
| OUT OF BORROW SCOPE | 10 | 3 run, all reproduce | 10 |
| CODE STRUCTURE | 28 | CS-02 fixed by S4; CS-13 superseded by S1a; CS-01, CS-14 and CS-21 partly fixed by S5 | 26 in the fix round |
| TEST GAP | 26 | TG-17 fixed by S5a | 25 |

## FIX ROUND (after the re-review)

The one fix round of BA5/BA7 ([BORROW-FIX-ROUND-001](../slices/BORROW-FIX-ROUND-001.md))
takes the items below, grouped by owner module so that parallel writers do
not collide. The re-review's findings are added to the same groups. Wrong
code comes first in every group.

**Deferred slices (work on a branch, not on main):**
- **R3 RELATION-ICE-001** (`slice/relation-ice-001` at `156237fc`, HANDOFF in
  its worktree under `.buk/reviews/relation-ice-001/`). It fixes IE-17 (ten
  shapes), IE-18, IE-19 (runs, exit 42) and IE-20 (SEM019), and three base
  wrong-code programs (now SEM202). Its review was **blocked**, and the
  blocking wrong-code finding is **not on main**, because the branch did not
  land: (1) its choice (1) (MIR inference joins every value a local can hold;
  the "Change pass or second store blocks an exclusive result" guard is
  removed) loses the real source's loan when a value moves between fields of
  a local through a Change pass, capture or defer (exit 7). The ruling: a
  Change pass or capture is an in-place write into the whole local (relation
  sources join per local); if that breaks Std or is not cheap, restore the old
  fail-closed guard for those forms. (2) A MIR061 regression on a closure
  storing an exclusive reborrow of one capture into another (base SEM351), to
  fix in `BorrowRecovery`. (3) Formatting.
- **R2b SCOPE-SPAWN-CAPTURE-002** (`slice/scope-spawn-capture-002` at
  `da4dce9b`, HANDOFF in the scope-spawn-capture-001 worktree under
  `.buk/reviews/scope-spawn-capture-002/`). The WIP makes a closure literal's
  captures call accesses (`addCallAccesses`, WC-10) and keeps a structured
  child's shared reservation until the join (WC-11). Open: the capture access
  at the call is not complete; a child's reservation guards only the span's
  carried loan, not the captured variable (the body can reassign the span,
  and it crashes); `MirScopeSpawn` captures get no access at the spawn
  (WC-14, exit 6); duplicate SEM202 (21 on the split case, DQ-01).

**Groups:**

| Group | Owner modules | Items |
| --- | --- | --- |
| G1 structured children and closure captures | `BorrowAccesses` (structured reservations, call accesses), `BorrowIssue` (capture loans), `MirLowering` Scope forms, `LlvmConcurrency` | R2b; WC-08 (the body-local Scope child dead frame, P1), WC-10, WC-11, WC-14, WC-17, WC-18; IE-31, IE-39, IE-40 (MIR062); FR-28; DQ-04, DQ-20; CS-24 |
| G2 relation inference and view sources | `MirRelationInference`, `BorrowRecovery`, `BorrowForwarding`, P6 refinement | R3 with its blocking finding; WC-15 (its parameter form is wrong code on main); IE-17, IE-18, IE-19, IE-20; WC-07 and IE-23 (generic conformance refinement); FR-25 (IE-03's view source through an element index, beside IE-19); FR-14, FR-15, FR-16 |
| G3 ownership obligations | `OwnershipObligations`/`cleanupShape`, obligation checks at instantiation, the Box and Shared intrinsics | WC-09 (the generic `Box[T]`/`Shared[T]` MustDrop bypass, wrong code); [BOX-TAKE-PAYLOAD-001](../slices/BOX-TAKE-PAYLOAD-001.md) (FR-26, `Box[MustDrop]` cannot be disposed of); WC-19 (`Box.Create(take h)` under a live loan of `h`: separate loans of `h` from loans `h` carries, BA1), WC-12 (a field moved into an aggregate literal); IE-12, IE-13, IE-35, IE-36, IE-37; FR-27 |
| G4 let moves, aliases and pattern bindings | binder `BodyState`/`PlaceBinding` use-after-move, `MirLowering.transferOwnedLocal`, `retireClosureCaptures`, `is` bindings | IE-05, IE-06 residue, IE-09, IE-10, IE-14, IE-32, IE-33; WC-13 (an owned array moved into an `Option` payload drops a live view's loan), WC-16 (a downgraded token laundered through a field store) |
| G5 MIR materialization and backend | `MirMaterialization`, MIR value verification, `LlvmValues` | IE-04, IE-34, IE-38, IE-16, IE-40 (MIR019) |
| G6 parser and binder surface | `Syntax.splitEffects`, closure-literal ceilings, member resolution | OOS-02 (the parser gap for `[access …]` after a result type), IE-11, FR-11, FR-12, FR-13 |
| G7 diagnostics | `MirSourceDiagnostics`, message texts | DQ-01 (duplicate SEM202), DQ-02, DQ-03, DQ-14 to DQ-19 |
| G8 structure, docs and tests | per item | CS-03 to CS-12, CS-15 to CS-28 (CS-25: the total operator-loan classifier that empties S5's core ratchet list); DOC items; TG items (none blocks the gates) |

The false rejections FR-03 to FR-10 and the feature specs (VIEW-WRITE-001,
EDGE-RECLAIM-001's SEM151 part, CALLABLE-IDENTITY-EL1-001) stay queued
outside the fix round unless the re-review raises them.

## WRONG CODE

| ID | Repro (one line) | Repro | Owner (likely) | Covered by | Source |
| --- | --- | --- | --- | --- | --- |
| WC-01 | A borrowed write token moved into another local and written under a live shared view: `let v = a.AsSpan(); let n = m; W(n); use v` exits 7; also through a closure, `GetMutChecked` and a struct | P (fixed; S3 corpus cases) | MIR `readValuePlaces` treats a retiring transfer as a read (BorrowAccesses) | fixed by S3 `4c585e24` (D-3) | m8 a F2; S3 prep |
| WC-02 | The OD2b downgrade is bypassed: `let s = h.Slot; s.X = 7` through a Look view struct holding a `MutView`; a token taken from a shared `Span` element (`g(match xs.GetChecked(0) {…})`); a generic `let h = Holder[T] { V: t }; g(h.V)`; all exit 7 (and `h.Slot.X = 7` is MIR057) | P (fixed; S3 corpus cases) | binder downgrade check (fail-open `\| _ -> false` misses `match`); TokenReach | fixed by S3 (TokenReach) | S3 prep; m8 HANDOFF |
| WC-03 | Fixed: a Take capture of a borrow-carrying callable into a Thread Scope child kept no loan (`scope.Spawn([take inner] \|\| inner()); value = 5;`) | N (w05: SEM202 at the write) | structured reservation | - | r1 review a F2 |
| WC-04 | `@must_drop struct Handle`; `let b = Box[Handle].Create(Handle { Value: 42 }) catch {…}; return 42;` builds and runs: no SEM166 at the `let`, and `Close` never runs | N (i15: SEM166) | OwnershipObligations/cleanupShape of `Box` (no layer follows a Box payload's obligation); B4 kept it as is | fixed by R5 `e12d1d92`; residue WC-09, FR-26 | b4 HANDOFF; status B4 |
| WC-05 | `struct Box2 { V: List[u32]; }`, `Keep(take b: Box2)` called as `Keep(Box2 { V: list })` exits 103 (`storage_leaked`); a plain `List` is reclaimed | N (er02: exit 42) | MIR primitive transform reclaim insertion | fixed by R6 `0928f2f7` | EDGE-RECLAIM-001 |
| WC-06 | A Look write token passed twice to one call in a generic body (`Forward[T](w, call)` with `let second = w; call(w, second)`, T = `MutableSpan`): two exclusive authorities alias in the callee; runs 42, should be SEM125 (D-1 stricter rule) | P (fixed; S2 corpus cases) | ArgumentAuthority | fixed by S2 `bc64d331` (D-1) | S2 prep D-1 |
| WC-07 | `conform[T] Cursor[T] to Iterator` whose inherent `Next` states `borrows(result.Some, self)` while the slot's `ItemRelation = .Independent`: admitted without SEM356 (base 9d2d934c: SEM356). No runtime exploit found (EL1 is conservative) | Y (s1a-p19) | MIR P6 `refinementViolations` looks targets up only in owned bodies and templates | fix round G2 | S1a review rules F3 |
| WC-08 | P1: a Thread Scope child Look- or Change-captures a local declared inside the Scope body; the body returns before the join, so the child reads or writes a dead frame (runs gave 131, 0, 127 instead of 47; 42 on this run). Expected SEM351 unless the body joins before its scope end | Y (fx01, fx02) | structured-child capture relation proof | fix round G1 | R8 review a F2, c F1; log 2026-09-28 P1 |
| WC-09 | A generic `Box[T]` or `Shared[T]` with a MustDrop `T` (a struct holding a `@cleanup` type through `MakeShared[T]`, `let b = Box[T].Create(…)`) compiles and silently loses the inner obligation (no `Close` in MIR): the SEM166/SEM165 checks run in the binder, not at instantiation | Y (fx03) | obligation owner at instantiation (`OwnershipObligations`) | fix round G3 | R5 review a F2, b F1, c F2; R5b review a F4 |
| WC-10 | A closure literal passed as a call argument issues no capture access or loan at the call, so its Change capture misses a loan that is live after the call: a Thread Scope body writing `values` with a span of it read after Scope, and a Change-passed closure, both exit 6 | Y (fx04, fx05) | `BorrowAccesses.addCallAccesses`, capture issuing | R2b (WIP); fix round G1 | R2 review a F1, c F1; S5 review c F1 (`cbs-span-live-after-scope-reject`: the same hole, probes fx04 and fx05) |
| WC-11 | A structured child's shared reservation ends at the captured place's last use in the body, not at the join: a body-local span captured by a child, then `values[0] = 5` in the body, exits 6; a Look child and a Change child of the same root exit 8 | Y (fx06, fx07) | structured reservation (`BorrowAccesses`) | R2b (WIP); fix round G1 | R2 writer |
| WC-12 | A field moved into an aggregate literal (`Keep(Outer { B: o.B, N: 2 })`, `Box2 { V: o.B.V }`) is not a move in the binder: double reclaim, exit 103; `let x = Outer { B: o.B … }` is MIR056 (IE-33) | Y (fx08) | binder aggregate-literal fields | fix round G3 | R6 review a F2 |
| WC-13 | An owned array moved into an `Option` payload does not carry a live view's loans: `let v = arr.AsSpan(); let o = Option.Some(take arr); DropO(take o); Head(v)` reads freed memory (exit 42 by chance, 7 before); pre-existing | Y (fx09) | loans follow a moved owner (D-3 follow-up) | fix round G4 | S3 finisher 3, review a F4 |
| WC-14 | The Runtime Scope form (`MirScopeSpawn`, Std.Runtime) is unchecked: its captures get no access at the spawn, and the structured reservation has no `MirScopeSpawn` arm (exit 6 in R2b's probe) | - (R2b's probe did not compile on main: SEM166/SEM231 spelling) | `BorrowAccesses` structured reservation | R2b (WIP); fix round G1 | R2 writer; R2b HANDOFF |
| WC-15 | Moving a value between fields of a local through a Change pass, capture or `defer` loses the real source's loan (exit 7); the parameter form is wrong code on main too (the local form is MIR062 on main, wrong code on the R3 branch) | - (R3 review probes, not rerun) | `MirRelationInference` (relation sources join per local) | R3 (blocking finding); fix round G2 | R3 review; log 2026-09-28 R3 |
| WC-16 | A downgraded token laundered through a field store into a `var` holder (`c.Span = h.Span; W(c.Span)`) writes, exit 7 (pre-existing) | - (S3 round-1 probe, not rerun after S3's fixes) | TokenReach field stores | fix round G4 | S3 review round 1 b F3 |
| WC-17 | Two `Handle(take scope.Spawn(…))` calls crash at run time | - (R2b probe) | structured children, codegen | fix round G1 | R2b HANDOFF |
| WC-18 | A generic `func Consume[E](take outcome: ThreadScopeOutcome[E]) { use events = outcome.IntoEvents(); }` traps (exit 103); the non-generic copy works | - (R8 probe probes-n/b.buk) | generic instantiation of `ThreadScopeOutcome` cleanup | fix round G1 | R8 review c F5 |
| WC-19 | `Box.Create(take h)` (and `SystemBoxAllocate` without an initializer plan) under a live loan OF `h` is accepted, exit 42 (base too). The fix must separate loans of `h` (a conflict) from loans `h` CARRIES (a BA1 transfer into the box): adding call accesses on the creation's arguments naively false-rejects Std.Runtime `Shared.Create(take control)` (runtime.buk:1228) and turns 7 async audit cases into SEM202 | P (`tests/borrow-matrix/s5/box-create-take-live-span.buk`, marked `known-failure: wrong-code`) | `BorrowAccesses.addCallAccesses` for creation Takes, BA1 carried-loan rule | fix round G3 | S5 review a |

Fixed before this list (checked by the matrix or a probe on `3ebacc43`): the
M2 and M6 element-field and Look-token write summaries (m6 programs), the M6
and M8 token forwarding (m8 programs), the M3 container-mutator and payload
loans (m7 programs, w16), the B2 `m-mspan-generic-write-closure-after` cell
(M4), and M6's evaluation-order wrong code.

## INTERNAL ERROR

| ID | Repro (one line) | Repro | Owner (likely) | Covered by | Source |
| --- | --- | --- | --- | --- | --- |
| IE-01 | `struct H { A: [u8; 4]; }`, `Bump(change h.A[1])` gives MIR002 call argument passing mode mismatch (also with `[P; 4]`); `Bump(change a[0].Y)` with a Bump that may panic gives MIR002 | N (i07a, i07b, i12b: exit 42) | MirParameterPassing / MirLowering element-of-field place passing | fixed by R5 | b2 code; m2 writer; m6 writer |
| IE-02a | HIR027 "field Take requires place analysis": `F(change a); Id(i32.From(a[0].X))`; `arr[0] = P {…}; i32.From(arr[0].X)`; `Outer(Bump(change a[0].X))` | N (i11b, i21, i12a: exit 42) | HIR ownership verification of a field read of an element | fixed by S2 | m2 writer; m4 review c; S2 prep |
| IE-02b | HIR027 on `struct HV { Slot: MutView[P]; }`, `var h = HV { Slot: slot }; F(change h)` with `h.Slot.X = 42` (the `view struct` spelling works) | N (i23: exit 42) | same as IE-02a (plain struct holding a token) | fixed by S2/S3 | S3 prep backlog |
| IE-03 | `a[1].Z.AsSpan()` on `var a: [Q; 2]` gives infrastructure HIR058 invalid fixed-array span construction | N as an internal error (i13 is now a located SEM124; see FR-25) | HIR fixed-array span construction for a field-of-element place | R5 (honest diagnostic); fix round G2 | m6 writer |
| IE-04 | `func Inner[T](change x: [T; 4], y: T) requires T: Copy { x[0] = y; }` gives MIR057 invalid field store (was HIR058 in M2's report) | Y (i11a) | MIR materialized generic element store | fix round G5 | m2 writer (generic H-06) |
| IE-05 | `let t = Token {…}; let u = t; return t.Value;` with `@move_only Token`, and `var span = a.AsMutableSpan(); let s = span; span.Count()`: MIR032 use of retired local instead of SEM117 | Y (i03a, vt01) | binder use-after-move for `let` moves of MoveOnly values (BodyState / PlaceBinding) | fix round G4 | b1 writer; VIEW-TOKEN-EDGE-001 rows 1 and MS3 |
| IE-06 | MIR032 "borrowed non-Copy parameter cannot transfer ownership": a Look `T` or token rebound to a local (`let y = x; g(y)`, `func F(s: MutableSpan[P]) { let t = s; W(t); }`); a token field of a Look holder selected by `match` (vt02b); a `MutView` field of a `View[Holder]` selected by `match` (vt03, was MIR018) | Y (vt02b, vt03); the let-alias shapes are fixed (S3 D-4, corpus) | MirLowering `transferOwnedLocal` retires a let-bound Look parameter | S3 (let alias); fix round G4 (match-selected fields) | m8 a F3; m6 writer; VIEW-TOKEN-EDGE-001 rows 2 and 3 |
| IE-07 | Generic `let second = w; call(w, second)` with T = `MutableSpan[P]` gives MIR015 unresolved or invalid Copy snapshot | P (fixed; S3 corpus case) | MIR materialization of a Copy snapshot | fixed by S3 | S2 prep |
| IE-08 | HIR048 invalid storage transfer placement: `let pair = (1, Token {…}); let (a, b) = pair;`; `let (a, b) = p` of a Look tuple then `take a`; `take p with { B: 2 }` leaving a non-Copy field; `func G[T](t: (T, i32)) { let (v, n) = t; }`; `let p = (a.AsMutableSpan(), 1); let (s, n) = p;` | N (tl01, i03c, i16, i23b: exit 42; i03b: SEM207) | tuple-pattern binding transfers vs HIR048 admission | fixed by R5; residue IE-32, IE-33 | b1 a F5 and writer; m8 b; S3 prep |
| IE-09 | `func F(t: Token): i32 { let f: scoped func take(): i32 = [take t] \|\| t.Value; … }` (Look `t`) gives HIR027 instead of SEM207; the same for `try r` and a non-aggregate consuming match of a borrowed binding (not rerun: needs `Result`) | Y (i01) | route `retireClosureCaptures`, `FailureBinding.retireResult` and `retire` through `BodyState.transferAuthority` | fix round G4 | b1 a F1, b F1 |
| IE-10 | An expression-bodied closure that moves a Change capture (`[change held] \|\| Drop(take held)`) gives HIR027 requires restoration before return | Y (ce01) | closure binding `ClosureExpressionBody` misses `validateChangeRestoredAtEnd` | spec CLOSURE-EXPR-CHANGE-EXIT-001; fix round G4 | spec |
| IE-11 | `var f: scoped no_panic func change() = \|\| { count = count + 1; };` gives HIR079 invalid callable closure; a `[noalloc]` function that allocates gives HIR051 (not rerun) | Y (i06a) | binder closure-literal ceiling admission (needs a SEM309-style diagnostic) | fix round G6 | b2 tests F1 |
| IE-12 | `func Pass[T](flag: bool, take value: T): T { if flag { panic; } return value; }` with a MustDrop argument, and `func Drop[T](take x: T) { }` with one: MIR055 | Y (gp01, gp02) | design gate (unbounded `T` and cleanup) | spec GENERIC-PANIC-EDGE-001; fix round G3 | spec; b4 |
| IE-13 | `Eat(take Make(false))` with a may-panic MustDrop `Make`: MIR046; `Plain().Value` of a MustDrop temporary: MIR046 | Y (md01, md02) | MIR disposition of MustDrop invoke results | spec MUSTDROP-INLINE-TAKE-ARG-001; fix round G3 | spec |
| IE-14 | `if held is .Full(values)` on a Look `Holder` subject: MIR032; `if held is .Full(take values)` inside a loop over an outer owned binding: MIR032 use of retired local | Y (ib01, il01) | binder `is` owner checks | specs IS-BORROWED-OWNER-001, IS-LOOP-RETIRE-001; fix round G4 | specs |
| IE-15 | `t = (Fallible(Size(values)) + Count(take values)) catch { _ => 7, };` with `take values: List[u32]`: MIR043 storage ownership differs across join | N (er03: exit 42) | failure-edge reclaim | fixed by R6 | spec |
| IE-16 | `View.FromRaw(values.AsPointer())` without extent facts: MIR083 (unsafe provenance, borrow-adjacent) | Y (rr01) | MIR Provenance diagnostic classification | spec RAW-RECONSTRUCTION-DIAG-001 | spec |
| IE-17 | MIR062 "relation contract … was not produced" (was "inference failed" on `9d2d934c`): `var tail = param; tail = tail[1..]; return tail;`; `var chosen = left; if pick { chosen = right; } return chosen;`; `var s = a; …; s = b; return s;`; `Direct(owner: Shared[Cell]): View[Cell] [relation result = .SharedFrom(owner)] { return owner.Get(); }`; a sub-view of a span of spans; a `var` view struct retained by `Keep(change h, a)` then `return h.View`; forwarding an exclusive result through a Change pass (`Fwd(change m) = First(change m)`, was HIR053) | Y (ri01, ri05, ri06, ri08, i10a, i24, vt09 x2); fixed on the unlanded R3 branch | MirRelationInference (MIR is the sole producer since S1a) | R3 (deferred); fix round G2 | spec; b3 a; m1 a; S1a review F1; VIEW-TOKEN-EDGE-001 MS3 |
| IE-18 | `func Halves(v: MutableSpan[u8]): (MutableSpan[u8], MutableSpan[u8]) { return v.SplitAtMut(2); }`: MIR061 forwarded relation cannot weaken its source loan (was HIR053 "overlapping exclusive results lack Disjoint") | Y (i10c); fixed on the R3 branch | BorrowForwarding / tuple result relations | R3 (deferred); fix round G2 | m1 a |
| IE-19 | `let s = (change (change values)[0..3])[1..2];`: MIR061 invalid compiler-known view source | Y (i22); fixed on the R3 branch | BorrowRecovery view source of a nested subslice | R3 (deferred); fix round G2 | r1 a F3, b F4 |
| IE-20 | Generic `UseShared[T](pick: func(change left: Buffer): (T, u8) [relation result = .SharedFrom(left)])` called from an `.ExclusiveFrom` forwarder with T = `MutableSpan[u8]`: MIR006 malformed value | Y (ra02b); SEM019 on the R3 branch | `CallableContract.admits` over an unknown result shape (`sharedOnWritable` returns None) | R3 (deferred); fix round G2 | RAS-001 review a r2 F1 |
| IE-21 | Fixed: HIR022 for an interface member with an access clause called from a generic body | N (i11c, unit-result spelling; the `i32` result spelling hits OOS-02) | - | - | m2 writer, a F3 |
| IE-22 | Fixed: MIR018 for a Copy-bounded field read through a view of a generic struct (`FirstA[T]`) | N (i08) | - | - | b3 c F1 |
| IE-23 | `conform[T] Cursor[T] to Iterator { … relation ItemRelation = .Forwarded; }` with an inherent borrowing `Next`: MIR027 invalid interface or conformance identity | Y (s1a-p18) | MIR P3b/P6 over generic conformances | fix round G2 | S1a review rules F3 |
| IE-24 | Fixed: MIR046 for an owned `List[func]` result passed directly by take (catch spelling) | N (i19) | - | - | m3 rules N2 |
| IE-25 | Fixed: MIR054 and HIR051 for a span prefix or callable call in `@cleanup` (now SEM168) | N (i05) | - | - | b2 rules F1 (B4) |
| IE-26 | Fixed: MIR061 on a live view beside a Change of its place (now SEM202; S2 makes it SEM125) | N (vt10) | - | - | VIEW-TOKEN-EDGE-001 MS3; b3 (M3) |
| IE-27 | Fixed: MIR032 on a conditionally moved `SplitAtMut` half (now SEM117) and on a use after a pattern-retired local | N (vt08, vt11) | - | - | VIEW-TOKEN-EDGE-001 MS3 |
| IE-28 | Fixed by S1a: HIR053 for `[relation result = .SharedFrom(left)]` over a body returning a writable view (now SEM358 at the return); MIR062 on a view-struct field narrowed in place and on a returned `var` a closure mutates | N (ra05, ri03, ri07) | - | - | RAS-002; RELATION-INFER-REASSIGN-001 |
| IE-29 | MIR019 for a library exporting a generic over `I.Item` of `Std.Kernel.Iterator` (source-free) | - (not rerun; two-package probe in borrow-m8-scratch/review-b-1/src/sf6) | generic projection over associated types | none | m8 b (outside surface) |
| IE-30 | The fail-closed MIR061 "partition result alias does not reach its partition" for an alias of a partition that recorded no children (generic `GetDisjointMut` with a dependent length) | - (no program found) | BorrowRecovery partitions | none | m1 b F8 |
| IE-31 | Runtime `Scope.Spawn` with the parent passing a captured local by `change`: HIR058; a captured view with the array passed by `change`: HIR046; a `func change` closure in a struct field passed by `change`: HIR010 (two programs) | - (S5 prep probes) | HIR ownership of structured captures | fix round G1 | S5 prep |
| IE-32 | MIR032 on a D-4 generic `let y = x` alias with a cleanup-bearing `T := OwnedArray[i32]`, and on a generic Look tuple instantiated with a non-Copy `T` | - (S3 review a e03, e06, p11b; R5 review a F1) | `MirLowering.transferOwnedLocal` (let owners) | fix round G4 | S3 review a F3; R5 review a F1 |
| IE-33 | MIR056 on `let t = s.P` (a tuple field) and on `let x = Outer { B: o.B … }` | - (R5, R6 probes) | let owners of fields | fix round G4 | R5 review b F4; R6 review a F2 |
| IE-34 | HIR027 "field Take requires place analysis" on `i32.From(a[0].Y.X)` (a field of a field of an element; the binder has no SEM124 on that path) | - (R5 probe) | HIR ownership verification of nested element fields | fix round G5 | R5 review a |
| IE-35 | HIR046 on a `take` parameter with every field replaced by `take p with {…}`; the old `use` value is still closed | - (R5 probe) | with-update transfers | fix round G3 | R5 review a F3 |
| IE-36 | MIR055 on a generic `let x = v` of a MustDrop `T` | - (R5 probe) | generic MustDrop obligations | fix round G3 | R5 review c F3 |
| IE-37 | MIR046 on `Keep(MakeL()) + 22` (an owned call result passed by take inside a binary expression), on Look-passed aggregate temporaries and temporary field projections, and on a discarded generic `T` or `Wrap[T]` (`Pass(take v);`); MIR052 on an awaited take of an aggregate temporary | - (R6 probes) | MIR disposition of owned temporaries | spec MUSTDROP-INLINE-TAKE-ARG-001; fix round G3 | R6 review a F3, b F4, c F6 |
| IE-38 | LLVM002 when a closure in a `match` guard captures a payload binding (`LlvmValues.addressOf` has no `MirCasePayload` case) | - (R8 probes p30, p31) | `LlvmValues` | fix round G5 | R8 review a F3 |
| IE-39 | HIR026 "invalid call signature" for a function returning `func take()` | - (R2b probe) | HIR callable signatures | fix round G1 | R2b HANDOFF |
| IE-40 | MIR062 on a `Scope[Span[u8]]` body that fails with `fail a.AsSpan()`; MIR019 on `Box[List[u8]].Create` (base too) | - (S5 review probes) | relation contract of structured bodies; MIR materialization of nested storage payloads | fix round G1 (MIR062), G5 (MIR019) | S5 review a |

## FALSE REJECTION

| ID | Repro (one line) | Repro | Owner (likely) | Covered by | Source |
| --- | --- | --- | --- | --- | --- |
| FR-01 | A Take of an inline view counts as a change of its array: `let v = a.AsSpan(); Eat(a.AsSpan()); use v`; `Push(change l, a.AsSpan())` twice; `Keep(a.AsSpan(), take a.AsSpan())`: SEM202 | N (f20: exit 42) | `BorrowAccesses.addArgumentAccesses` maps a Take of a computed argument to a MoveAccess | fixed by S2 (D-2) | m7 finisher; m4 review b; S2 prep |
| FR-02 | `Keep(change hs[1], a.AsSpan())` (retention into an element Change argument) gives SEM202 "'a' is changed here" at the call | N (f02: exit 42) | retention carriers vs the checked-index argument; likely the same root as FR-01 | fixed by S2 | m7 finisher |
| FR-03 | A failure payload that transfers a Take: `func Fl(take s: MutableSpan[u8]): i32 fails MutableSpan[u8] { fail s; }` is SEM351; `StringMap[Span[u8]].Add` is SEM351 at 1:1 | Y (f03); P (carried-loan-std-stringmap-add-failure-payload) | failure-payload arm of `verifyBoundaryExports`; no failure relation slot | none | m4 review c F4; m7 writer |
| FR-04 | An element read through a Look view or list, stored into a Change parameter (`for x in src { l.AddReserved(x); }`): SEM351 instead of retention | P (carried-loan-look-list-element-stored, carried-loan-look-view-of-views-element-stored) | retention of Look inputs | none | m7 finisher |
| FR-05 | Retention into a closure's environment (a closure storing its Take input into a list it captures by Change): SEM359 | P (carried-loan-closure-environment-retains) | capture-aware recovery at callable calls | none | m7 writer |
| FR-06 | A consumed `func take` environment as a transfer source: SEM357 | P (take-transfer-callable-environment) | capture-aware recovery (BA2 closure lane) | none | m4 writer; m7 |
| FR-07 | `var f: scoped func(): u8 = \|\| a[0]; f = \|\| 7; a[0] = 35; f()`: SEM202 (the whole store of `f` does not end the old capture loan; the view analogue builds) | Y (f08) | loan kill on a whole store of a callable local | none | m3 tests F8 |
| FR-08 | `let v = a.AsSpan(); Run(change a, ReadS(v))` with ReadS returning `u8`: SEM202 (a carried loan a nested call consumed is still counted) | Y (f09: now SEM125 at the call, still a false rejection) | carried-argument loan rule | none (S2 moved it to SEM125) | m3 tests F2 |
| FR-09 | `Eat(Whole(a))` (a borrowing result nested as a Take argument): SEM351 | Y (f12) | BorrowExports / argument transfer | none | S2 prep |
| FR-10 | `func Keep[T](take x: T, flag: bool): T fails Oops requires T: Copy`: SEM174 | Y (f13) | take-failure summaries use `CopyBounds.concrete` (publisher, `MirFacts.summaryDispositionCopy`, projection verifier together) | none | b4 rules F2 |
| FR-11 | `Eat(take a.AsSpan()[0..2])`: SEM124 indexed elements cannot be taken out of their owner | Y (f18) | binder take of an indexed temporary | none | t1 a F2 |
| FR-12 | `for v in take (values)` and `(a).IntoIter()`: SEM105 (a grouped receiver is read as raw syntax) | Y (f19a) | binder consuming-receiver dispatch | none | b1 a F2 |
| FR-13 | `state.Bytes.AsMutableSpan()` on an `OwnedArray` field of a Change parameter: SEM105; `holder.Span.Count()` through a `MutView[Holder]` receiver | Y (vt04) | member resolution on a field receiver | spec VIEW-TOKEN-EDGE-001 row 4 | spec; m4 writer |
| FR-14 | In-place narrowing in a loop, returned: `while i < 2 { tail = tail[1..]; … } return tail;`: SEM351 | Y (ri02) | MirRelationInference joins | spec RELATION-INFER-REASSIGN-001 | spec |
| FR-15 | A represented opaque view wrapper (`opaque W: Span[u8]`) returned by a conformance member of a slot returning `W`: SEM356 | Y (ra01) | EL1 reading of opaque results | spec RELATION-ANY-SOURCE-002 | spec |
| FR-16 | `union Found { Miss, Hit(Span[u8], i32) }` returned by a function coerced to `func(Span[u8], Span[u8]): Found`: SEM359 | Y (ra03) | coercion check vs inferred `Hit.Item1` | spec RELATION-ANY-SOURCE-002 | spec |
| FR-17 | View writes are not implemented: `slot.Set(v)` (SEM039), `span[i] = v` through a Look or `let` token (SEM202 "indexed mutation requires mutable backing"), `values[i]` on a `Span` (SEM079), `slot.Get()` (SEM105) | Y (vw01 to vw05) | feature | spec VIEW-WRITE-001 | spec |
| FR-18 | Fixed: an interface slot with `[backed_by(result, s)]` beside `change self` was SEM355 | N (f11) | - | - | m4 review a F3 |
| FR-19 | Fixed by S1a: retention through a pattern binding (`if opt is .Some(v) { l.AddReserved(v); }`) | N (f05) | - | - | m7 writer |
| FR-20 | Fixed: reassigning a container ends its retained loan | N (f07) | - | - | m7 tests F3 |
| FR-21 | Fixed in this spelling: a Thread Scope child capturing a local `var f: scoped func change()` | N (f14) | - | - | r1 a F3 |
| FR-22 | Fixed: an array of view structs borrowing a local passed to an empty callee (was SEM202 at the declaration) | N (vt05) | - | - | VIEW-TOKEN-EDGE-001 row 5 |
| FR-23 | A `var` written in place by a retention call and returned by field: see IE-17 (MIR062) | - | - | - | S1a review F1 |
| FR-24 | EL1 readings do not follow container payloads: a bodyless slot returning `Box[Span[u8]]` reads as holding no borrow, so a borrowing implementation is refused at conformance (fail-closed) | - (not rerun) | EL1 catalog (`BorrowTypeView`) | none | m7 writer |
| FR-25 | A view through an element index is a located SEM124 known false rejection: `a[i].Z.AsSpan()`, `a[i].AsSpan()`, `.Iter()` and `.AsMutableSpan()` (was HIR058, IE-03) | Y (i13) | MIR view source through `ViewRead(address)` (`BorrowIssue`, beside R3's IE-19) | fix round G2 | R5 follow-up 2 |
| FR-26 | `Box[MustDrop]` can be created and returned but never discharged: `use` is SEM165, `let` SEM166, a discard SEM167, and `IntoInner` does not exist (SEM105) | - (R5b probes) | Box intrinsic | [BOX-TAKE-PAYLOAD-001](../slices/BOX-TAKE-PAYLOAD-001.md); fix round G3 | R5 ruling 1; R5b review c F3 |
| FR-27 | `take p with {…}` moving two or more non-Copy fields, or replacing a non-Copy field, is SEM118 (R5 ruling 4); a match-based decomposition is the proposal | - | with-update transfers | fix round G3 | R5 review a F3 |
| FR-28 | A Look capture of an outer `MutableSpan` through a Thread Scope body is SEM202 at the body closure, though nothing changes the array (a false positive, or the wrong diagnostic for a crossing refusal) | - (R8 probe scope-look-mutable-span.buk) | structured-child capture | fix round G1 | R8 review c F5 |
| FR-29 | `GetDisjointMut` outside Std.Kernel needs a mutable receiver place, so a `let` token or a Look token parameter is a located SEM202 (S3 finisher 3 choice 2); relaxing it for directly held tokens under OD2b | - | binder mutability rule | spec VIEW-WRITE-001 | log S3 finisher 3 choices |

## DIAGNOSTIC QUALITY

| ID | Repro (one line) | Repro | Owner (likely) | Covered by | Source |
| --- | --- | --- | --- | --- | --- |
| DQ-01 | Duplicate SEM202 for one write (H-22): `let p = a.AsMutableSpan(); a[0] = 7; use p` reports 3; a closure returning a captured span 4; a retained list 2; the Thread Scope same-half row 38; M1's fail cases pin up to 55 | Y (dg01, i20, w16); P | MirSourceDiagnostics grouping (one report per write) | spec DIAG-003 #23 | m1; m3 F6; m4; m7; m8; r1; b2 |
| DQ-02 | SEM202 anchored at the function header (H-23): `W(match m.GetMutChecked(0) {…})`, view-of-view and partition-guard conflicts, generic-guard-move-lock-while-live | P | MirSourceDiagnostics positions | spec DIAG-003 | m1 a F4; m6 writer; r1 c F1 |
| DQ-03 | A read conflict says "'a' is changed here" (`let x = a[0];` under a live exclusive view) | Y (d06) | `MirSourceDiagnostics.conflictVerb` ignores the access kind | none | m6 a F4; r1 writer; m8 F7 |
| DQ-04 | A Thread Scope child conflict names the body closure's parameter ("'scope' is changed here while 'a' …") | P (structured-child cases) | capture diagnostics | none | m4 writer; r1 |
| DQ-05 | SEM351 names only the function ("a borrowed value in 'Leak' escapes …"), not the escaping local, the store or the source | Y (vt06) | SEM351 message | spec DIAG-003 #10; VIEW-TOKEN-EDGE-001 row 6 | spec |
| DQ-06 | A carried-loan SEM202 inside a `return` is located at the statement, not the call | N (argument diagnostics are located at the call) | BorrowArguments location | fixed by S2 (D-5) | m3 tests F5 |
| DQ-07 | Source-free SharedTokenWrite at `main.buk:1:1` naming "a closure"; StringMap SEM351 at 1:1 "in a closure" | P | capsule instance origins | S3 for the first (capsule downgrade tests); none for the second | m8 c F2; m7 writer |
| DQ-08 | SEM359 now sits at the statement or argument holding the coercion (19:28 became 20:5); argument and closure positions unpinned | P | per-value MIR origin | none | S1a backlog |
| DQ-09 | SEM359/SEM356 wording speaks of result relations for a retention mismatch, and never says a callable type is uninhabitable (RE5) | - | message text | spec RELATION-ANY-SOURCE-002 | m7 rules F9; RAS-001 r2 F3 |
| DQ-10 | `BodylessReading.hints` proposes `.ExclusiveFrom(p)` for a Take candidate; the fixing spelling is `backed_by(result, p)` | - | BodylessReading hints | none | m4 writer |
| DQ-11 | A closure capturing a Look token and returning a `SplitAtMut` half is SEM015 plus two SEM357 (located, fail-closed; the spec expected SEM202 or SEM359, and HIR079 is gone) | Y (ra04) | closure capture authority | spec RELATION-ANY-SOURCE-002 | spec |
| DQ-12 | SEM168 reported twice for a nested defer | - (not rerun) | defer check | none | b2 rules F5 |
| DQ-13 | Fixed: `Two(Pass(take Ex(change a)), View(a))` gave SEM351; now one located SEM125 | N (d12) | - | - | m4 review a F4 |
| DQ-14 | `Pick(take buffer, buffer)` and `Pick(take buffer, take buffer)` report SEM117 "binding buffer was retired" instead of SEM125; no case pins it | - | argument evaluation order vs retirement | fix round G7 | S2 review a F2 |
| DQ-15 | A generic-instance source local is not mapped back: `m8/g-generic-container-element-downgrade` lost its "'xs' is declared here" related span; `audit/b7/lt03-take-with-look-param-token` keeps only its SEM207 (MIR does not run after a binder error) | P (matrix messages) | capsule instance origins | fix round G7 | S3 finisher |
| DQ-16 | The SharedTokenWrite message says "cannot lend a mutable view or span" also for a field store through a downgraded `MutView` (`x.X = 7`); a read under a live exclusive view says "the borrowed place is changed here" | P (shared-downgrade-look-option-mutview-write, owned-array-move-live-mutspan-read) | message text | fix round G7 | S3 finisher |
| DQ-17 | A SharedTokenWrite at an invoke terminator whose call yields a value (a match-arm call) falls back to the function declaration (`shared-downgrade-match-binding-write` pins @ 9:1) | P | terminator source points | fix round G7 | S3 finisher 3 |
| DQ-18 | A `defer` SEM201 is located at the function; a `MirStoreField` synthesized root type | - | MIR access origins | fix round G7 | S1b review code F4 |
| DQ-19 | A `func change` local capture gives 15 duplicate SEM202 (6 at the function header); R2b's split case 21 (see DQ-01) | - (S5 prep, R2b probes) | `MirSourceDiagnostics` grouping | fix round G7 | S5 prep; R2b |
| DQ-20 | The SEM202 text of R2's closure-literal rule is generic; it should name the carrier | - | message text | fix round G1 | R2 review a F3 |

## DOCS

| ID | Item | State | Covered by | Source |
| --- | --- | --- | --- | --- |
| DOC-01 | `language/ownership.md` (defer, line 133) does not say a defer action must be `noalloc`; the implementation and SEM168 require it | open | none | b2 rules F4 |
| DOC-02 | `compiler/borrow-solver.md` still names `conflictingArgumentAuthority` in `forwardLoans` (line 827), and "One call's arguments" does not list closure capture loans as created borrows (BA2) | open (S2 rewrote the owner but not this text; S2 review b F6) | fix round G8 | m3 rules N3 |
| DOC-03 | ARGUMENT-CLOSURE-LOAN-001's "same verdict in all three spellings" row reads as the SEM125/SEM202 split | done in this slice (the spec's Closed by line) | - | m3 tests F4 |
| DOC-04 | Stale file headers: HirSourceDiagnostics, HirVerification (CallableRelationMismatch, HIR060), HirRelations' module name, MirAdmission (S1a); OwnershipObligations, SemanticModel, HirModel, MirModel (B4) | open | S4/S5 may touch | S1a code F3; b4 code F7 |
| DOC-05 | The OD2b escape `AsPointer` of a downgraded token yields a writable pointer (exit 7): ruled the unsafe block's obligation (S3 D-6); state it where unsafe obligations are documented | open (ruling recorded, text not written) | none | S3 prep D-6 |
| DOC-06 | Before the re-review: `git diff pre-borrow-sprint..main -- development/decision-log.md compiler/borrow-solver.md` for accidental reverts (D1's rebase once reverted BA1/BA2) | open (process) | coordinator | status ruling |
| DOC-07 | "One write-token test per layer" is overstated; see CS-03 | open | none | m8 b F3 |
| DOC-08 | `tests/borrow-matrix/README.md`: state that the take, idfn and generic carrier expectations assume BA1; mark H-22/H-23 snapshot-only | open | S5a may touch the README | t1 a F4, c F3 |
| DOC-09 | D1 design nits (a-N1 to a-N7, b-F2 to b-F7, c-F3 to c-F6): consumed by the story-2 implementation of BA6 | covered | S1a, S1b, S2 (landed) | d1 backlog |
| DOC-10 | `language/types.md` and `language/borrowing.md` still say "Look access gives at most a shared downgrade" without the directly-held distinction (OD2b) | open | spec VIEW-WRITE-001 | spec |
| DOC-11 | `compiler/borrow-solver.md`'s "Consumers unchanged" bullet misdescribes `BorrowCalls.callable`; the diagnostics.md SEM356 row should say a default-body access excess is SEM201 | open | fix round G8 | S1b review rules F5, code F3 |
| DOC-12 | SEM149 for a discarded storage-holding aggregate (R6) needs an ownership.md sentence; decision BA9 records the ruling, including `Holder.Empty;` of a union holding storage in another case | open | fix round G8 | R6 review a F4 |
| DOC-13 | `std/memory-storage.md` still describes the `Discharge[T]` fallback beside `IntoInner`; align it when the intrinsic lands | open | [BOX-TAKE-PAYLOAD-001](../slices/BOX-TAKE-PAYLOAD-001.md) | R5b review c F3 |
| DOC-14 | Story-2 stale headers and comments: `MirSourceDiagnostics.fs` header, the `HirVerification.fs` identity `invariant` alias, the `BorrowAffine.fs` header (it owns the argument-place walk), the MirLowering `HirClosedThunk` comment "Every Look capture is lent" | open | fix round G8 | S1b code F4; S2 b F6; R8 b F2 |

## PRECISION PROPOSAL (explicitly deferred)

| ID | Proposal | Today (sound) | Source |
| --- | --- | --- | --- |
| PP-01 | Per-pair creation-epoch affine indices: `a = Get(i); b = Get(i + 1); i = i + 2; use a, b` | SEM202 | m1 c F3 |
| PP-02 | Field-precise closure capture (`Run(change h.Values, \|\| h.Other…)`) | SEM125; closures capture whole variables (language question) | m3 writer |
| PP-03 | A summary-aware Look pass of a downgraded token to a read-only callee | SEM202 regardless of the summary | S3 D-2 |
| PP-04 | Loans follow a let-moved token instead of a move access | move access (condition in S3 D-3) | S3 D-3 |
| PP-05 | Transitive access narrowing (a published ceiling that reads private callee bodies) | mode-based, local reasoning | S1 ruling 3 |
| PP-06 | A read-only forwarder of a Look token summarized as a read | summarized as Change | m6 a F3 |
| PP-07 | An exact HIR classification of mutating operators for `MirLowering.mayWriteRoot` | any other use of the kept root snapshots the argument | m6 writer |
| PP-08 | Template contracts: `Forward[T](change value: T): T.Item` gives SEM202 on a later use of its result; `inferContract` maps any template failure to an undescribed result | EL1 completion of an undescribed result | S1a writer; S1a review F6 |
| PP-09 | Retention precision: a field overwrite publishes `backed_by(destination, borrowed)`; path-narrowed `backed_by(self.Items, value)`; a budget-exhausted ceiling carries no retention | upper bound | m7 finisher; S1a review F5 |
| PP-10 | An exclusive subslice kept past its span's scope, like the relaxed partitions | SEM202 | m1 a F1 |
| PP-11 | A verified-empty summary admits a Look pass by address under a live exclusive loan (BR-54); the by-value case is a caller read since M6 | by-address follows BR-54 (owner may want a ruling) | m2 c F6; ruling 2026-09-27 |
| PP-12 | `withFieldPaths` alternatives of one atom are separate authorities and conflict with each other (latent after R1) | latent | r1 writer |
| PP-13 | Interface default readings: should a slot with a `take` parameter (`From[S]`) or a `take self` receiver get BA1 transfer authority? | no transfer authority (possible false rejection of useful conversions) | m4 writer; M7 ruling; RE-REVIEW question |
| PP-14 | A transient created borrow: `Use(change values, Poke(values.AsMutableSpan()))` builds (the view ends before call entry, so no aliasing); model transient created facts or document the difference | admitted, sound | S2 review a F4 |
| PP-15 | A pattern move out of an immutable `let` holder (`let h = OH { O: .Some(span) }; if h.O is .Some(x) { W(x); }`) keeps full authority (binder parity); if a field-rooted pattern should downgrade like a field read, `BorrowTokenReach.moves`/`HirTokenReach` is the one place (RE-REVIEW question) | full authority (a move out of an owned holder) | S3 finisher 3 |
| PP-16 | An uninstantiated template with a type-parameter Look before a Change of the same place is checked per instance (BA9 item 14); should the template reading of an unbounded `T` fail closed instead? (RE-REVIEW question: confirm capsule instances are checked) | per instance | S2 finisher |
| PP-17 | Closure environment reads count against callable access ceilings, so a capturing closure cannot satisfy one | counted | S1b review rules, code (noticed 3) |
| PP-18 | Retiring a `let` copy of a generic Look parameter records Change (SEM201 on `[access look x] { let y = x; }`): document it or skip source-local aliases in `MirRetireLocal` | Change | S1b review code F5, tests F6 |

## OUT OF BORROW SCOPE

| ID | Repro or item | Repro | Owner | Source |
| --- | --- | --- | --- | --- |
| OOS-01 | A closure literal in both a library and its consumer: LNK006 duplicate symbol `buk_callable_1` (each package numbers thunks from 1) | Y (matrix t1/closure-in-both-packages) | LLVM symbol naming of thunks; [CALLABLE-THUNK-LINK-001](../slices/CALLABLE-THUNK-LINK-001.md), scheduled after the round, BOX-TAKE-PAYLOAD-001, strict harness restoration and INFER-CALL-ANCHOR-001 | t1; m5 a F2 |
| OOS-02 | `func F(change p: [u8; 4]): i32 [access look p] {…}`: SEM010 unknown type `i32` (an access clause after a result type does not parse; `[borrows(…)]` does) | - (seen while writing i11c) | parser (`Syntax.splitEffects` does not list `access`; fix round G6) | S1 backlog |
| OOS-03 | `OwnedArray[StringView]` in a package without Std: CMP001 `LlvmTypes.sizeOf` KeyNotFound | Y (i18) | LlvmTypes | m8 b |
| OOS-04 | SEM124 "field transfer requires Phase 3 place analysis" in 12 of the 58 unsupported audit programs | Y (matrix) | place analysis | matrix |
| OOS-05 | Tooling: a third copy of the PRJ032 grant parser in the runner; the generator deletes `-OutputDirectory` unguarded; multi-line failure text breaks report bullets; snapshot text not path-normalized; explain records SVC007 for most cases | - | tools/borrow-matrix.ps1, generate-borrow-matrix.ps1 | t1 b F7, F8; m5 c F4 |
| OOS-06 | Tooling evidence: rerun compile-scale interleaved with `-Repeat >= 3`; make verify_move.py indentation-tolerant with coverage and duplicate checks | - | tools | m5 c F1, F2 |
| OOS-07 | Process: writers sharing one scratchpad overwrote each other's probe scripts; keep probe tools in a per-slice directory | - | brief | b3 process |
| OOS-08 | The S3 sample's CPU cost (about 14 CPU-minutes) is not measured | - | S5a | t2 |
| OOS-09 | Matrix tooling (S5a): an abandoned in-process compile that hangs inside a library compilation holds `LibraryCompilationMemo`'s gate without a limit; `ChildProcess.run` waits for the linker without a limit; the outcome shape and the "outside audit/" predicate are built in several places; untested cells | - | tools/borrow-matrix.ps1; compiler process helpers | S5a review a, b, c |
| OOS-10 | Matrix evidence (S4): `compare` does not normalize the run directory in `failure`; the snapshot omits span end, category, stage and bukc exit; 216 of 244 explained cases are SVC007, so the explain comparison is nominal | - | tools/borrow-matrix.ps1 | S4 review c F1 to F3 |

## CODE STRUCTURE (one owner, BA3, size, duplicates)

| ID | Item | Covered by | Source |
| --- | --- | --- | --- |
| CS-01 | BA3 wildcard arms in fact producers: the capture walker's `\| _ -> children ()`, `BoundFlow.changedReceiver`'s trailing arm, the cleanup walkers' `\| _ -> true`, drain/exit walkers, `expressionEffect`/`valueEffect` `\| _ -> None`, `ProjectionTypeIndex.declaredShape`, `ownerCreation`'s `\| _ -> Look`. **Fail-open:** terminator `readPlaces` records no read for a non-affine index (m6 b F4); a re-review should check it for a missed read conflict | S5 `66aab7b5` in part: explicit arms in the core producers, the directCall fail-open arm fixed, and the BA3 gate with ratchet allowlists; the rest is CS-25 | b2 code F3; b4; m6 b F4; m7 b F6 |
| CS-02 | Functions over BA3's 150 lines: `BorrowArguments.checker` (233), `verifyBoundaryLoans` (219), `expandLoanSources` (196), `solveAccesses`, `recoverBorrowValues`, `collectLoans`, `forwardLoans`, `verifyBoundaryExports`, `issueStoredLoans` (about 265), `inferRetentions` (about 148), `rewriteCapturedLocals`' nested `rewrite` (about 105) | fixed by S4 `f6db3b2d` (BORROW-SPLIT-002) | m5 b F1; m7 b F7; b2 code F4 |
| CS-03 | Write-token predicate copies: `MirParameterPassing.writeToken`, `MirMaterialization.lookWriteToken`, `FunctionSummaries.exclusiveView`, `SourceFreeDependencies.writeToken`, `ProjectionTypeIndex.writeTokenKey`, `BorrowClassifier.WriteToken`, `DeclarationCompletion.isWriteToken`, `HirModel.writeToken`, `MirFacts.fs` (about line 817) | none (S3 unifies reach, not the predicate) | m6 b F2; m8 a F4, b F2, F3 |
| CS-04 | About 11 sites compute the receiver-offset argument index by hand instead of `BoundarySignature.argumentIndex` | none | m4 a F5, b F3; m7 b F6 |
| CS-05 | Affine duplicates: `affineScope` builds its own successor map and settles to a fixed point, computed twice per function; two reachability walks for "a store between creation and use"; `addAffine` repeats `affineValueFor`; `instructionChangedRoots` repeats `planChangedRoots`; fixed-array index projection in four places; two cycle policies over the snapshot graph | S4 (partly) | m1 b F1, F2, F5, F6, F9; m6 b F4, F5; m3 code F2 |
| CS-06 | Ownership and cleanup duplicates: `DrainSafe` = `ExitSafe(true, true)`; the imported cleanup predicate three times; storage-owner kind lists; the ScratchAllocator panic seed; `cleanupShape`'s Box case; `builtinObligation` placeholder; `LlvmCleanup` discarded Set parameters; `hasUncheckedOperation`'s own `MirNegate` arm; the remaining `CopyBounds.concrete` sites; `isMustDrop`'s fifth fixed-array adapter; three MIR retirement classifications | none | b4 code F5, F6; b1 b F5; S3 prep |
| CS-07 | Per-call passing: `readArguments` applies `ofSignature` to every boundary kind and rebuilds the rule per call; per-boundary passing should come from the owner in the call tuple | none | m6 b F3; m8 HANDOFF |
| CS-08 | Dead code and placement: `BorrowModel.BorrowForwardingState`; `BoundaryLoanProgram.ViewTypes`/`BorrowTypes` beside the catalog's; unused opens and inline `locationOf` copies; the dead `\| BackedBy _ -> true` arm; misplaced doc comments (MirBorrow `boundaryArgument`/`boundaryPlace`, `readValuePlaces`, `MirParameterPassing.fs` 96-99, FunctionSummaries about 913); `RelationDescriptor.transfers` returns every root; `CaptureDependency` placement; orphans of the HirRelations deletion (`HirTypes.mayCarryRelationWithFacts`, `HirTypeFacts.RelationTypes`) | S4/S5 (partly) | m5 b F4, F5, F6; m7 b F6; m4 b F4, F5; m2 b F2; m3 code F4; m8 b F5; S1a code F2 |
| CS-09 | NR1 (no reflection): `BorrowExports.fs` (about line 370) interpolates union lists in a rewritten arm | none | S1a code F5 |
| CS-10 | `refinementViolations`' fall-through arms end in invariants instead of located SEM356/SEM359; BKI225 lacks the conformance legs; `statedAssociated` accepts an underived ForwardedRelation | none | S1a code F4, F6 |
| CS-11 | `ProjectionIndexVerify` passes no undetermined parameters for interface methods; `ProjectionGenericVerify` gates differently; `associatedSlotKeys` belongs outside `invalidDefinitionAccess` | none | m8 a F5, b F4 |
| CS-12 | The source-lending predicate `sourceLends` is repeated (8 uses in DeclarationCompletion, TypeSyntaxBinding and SignatureBinding) and disagrees with `BorrowClassifier.Lends` on field-less structs and plain enums | spec RELATION-ANY-SOURCE-002 | RAS-001 review a F3 |
| CS-13 | Superseded by S1a (check they are gone): HIR/MIR `transferred`/`exclusiveAdmitted` copies, the HIR retention readers, the two HIR payload catalogs, `MirParameterPassing.borrowClassifier`'s `isParameter = fun _ -> false`, the third return walker in HirRelations and the shared SEM359 `ResizeArray` | S1a (landed; check they are gone in the re-review) | m4 b F2; m7 b F4, F5; b3 a F2; RAS-002 |
| CS-14 | An agreement test for receiver-change classification across the binder, HIR and MIR lists; `inferWithCatalog` equals `inferWithWork` on a materialized generic body | S5 in part (gates); the agreement tests remain (fix round G8) | m5 c F5, F6 |
| CS-15 | One owner for `canCarryBorrow` (private copies in BorrowForwarding, BorrowExports, BorrowRecovery, nested copies in BorrowIssue, BorrowPlaces) and `needsCarrierGuard` (BorrowIssue, BorrowForwarding) | fix round G8 (S5 did not collapse them either) | S4 review a F1, b F3 |
| CS-16 | The facade boundary: `BorrowSolve.solveAccesses` runs `generateAccesses` itself and `GeneratedAccesses` exposes the mutable `AccessPass`; hoist `structuredSharedLoanUses` into generation | fix round G8 | S4 review b F2 |
| CS-17 | The lent-authority table exists twice: `BorrowArguments.lentAuthority` and an inline match in `HirOwnershipVerification` (HIR027) | fix round G8 | S2 review b F3; R5b review b2 |
| CS-18 | Two type-parameter sets: `MirFacts.genericParameterTypes` vs `MirSummaryScheduler.typeParameters` (also conformance, interface, method, Self); a computed Take of a conformance-parameter value can classify NoBorrow instead of MoveAccess (check for soundness in the re-review) | fix round G8 | S2 review b F4 |
| CS-19 | MIR033 keeps its own place walk (the root of the erased-pack divergence; move `MirFlowVerification.callAuthority` onto `BorrowAffine.argumentPlace`); `MirFlowVerification` keeps a second, narrower `mutablePlace` | fix round G8 | S2 review b; S2 finisher |
| CS-20 | `ownsNestedStorage` duplicates `requiresOwnedDisposition true` (BA4 owner); fold the two SEM149 arms into one typed message | fix round G8 | R6 review b F1, F2 |
| CS-21 | Structure found by S5's prep: instruction and terminator traversals copied in about seven modules; call resolution twice (`BorrowCalls`, `MirRelationInference`); `HirExpression.children` ends in `\| _ -> []` | S5 `66aab7b5` (canonical `MirInstruction.values`/`MirTerminator.values`, total `BorrowForms` call classifiers); the remaining copies are CS-26 | S5 prep |
| CS-22 | The tuple move drops the binder's transfer node (the disarm is None for tuples); the `TupleBindingStatement` arm is about 80 lines | fix round G8 | R5 review b F3, F6 |
| CS-23 | The members check uses `Some method'.Relations` as a marker value (make it a predicate); the access side lacks the receiver-as-first-parameter conversion | fix round G8 | S1b review rules F4, code F2 |
| CS-24 | The retained `Thread.Spawn` callback (`LlvmConcurrency` about line 890) passes captures by value and ignores `ParameterPassing`; safe only through SEM227; fail closed on a by-address capture | fix round G1 | R8 review b F3 |
| CS-25 | The BA3 ratchet allowlists of S5 (`tests/Buk.Tests/FactProducerGateAllowlist.fs`): 182 core-producer catch-all arms (precision recognizers, delegations, hand-written operator lists) wait for a total operator-loan classifier (about 112 operators) plus passing and capture classifiers at the remaining `MirPass` arms, which empties the core list; the other-producer list holds 219 arms and 26 oversized functions (`MirRelationInference.inferFrom`, `MirFlowVerification.verifyFunction`, `MirSummaryScheduler` `witnessedAccesses`/`produceWithBudget`/`refinementViolations`, HirOwnershipVerification, FunctionSummaries) | fix round G8 | S5 writer |
| CS-26 | Remaining duplicate traversals after S5: `MirFlowVerification` (three, drifted: misses CheckedBinary/CheckedRefCount operands), `Provenance` (two), `MirCleanupVerification`, `MirTransforms`, `MirMaterialization` (ignores the initializer plan) | fix round G8 | S5 review b |
| CS-27 | The BA3 scanner misses named catch-alls (`other ->` arms) and one-line matches, and counts per function name | fix round G8 | S5 review b, c |
| CS-28 | `MirRetireLocal` records no MIR MoveAccess (unreachable from source today: SEM118) | fix round G8 | S5 review a |

## TEST GAP

| ID | Missing cells | Covered by | Source |
| --- | --- | --- | --- |
| TG-01 | B1: `Own((take t))` SEM118; Shared/Weak Release, List IntoIter/DischargeRemaining, SmallList IntoIter of a Look parameter, `fail e` of a borrowed binding; `ungroupPlace` branches; a dependent-length MustDrop array in a view struct; `copy-bound-token-holder`'s latent SEM202; `@ line:col` positions; Atomic/Out/Uninit MoveOnly and a transitive Copy bound | none | b1 |
| TG-02 | B2: the defer SEM154 conflict; defer respellings (Take capture with cleanup transfer, `take` of a field, a callable lacking only `noalloc`, atomic Store then take) | none | b2 |
| TG-03 | B3: H-10 respellings (Option result, view struct argument, typed callable local, two-argument `Pick[T]`) | none | b3 c F2 |
| TG-04 | B4: a verifier-level cleanup body with a runtime index; OwnershipAgreement cells (distinct TypeIds, Box, a positive-length Copy array, the projection adapter); `Dup(SmallList[Handle, 2])`, `Dup(Span[Handle])` twice, `@cleanup` with `<<` or SplitAtMut, ProcessArgument `no_trap` | none | b4 tests |
| TG-05 | M1: source-free H-01 to H-11; affine cells for defer and suspension captures; a subslice of a split half; `i` changed inside a loop between creations; backing replacement of the indexed span | none | m1 a F3, c F5 |
| TG-06 | M2: an index-nested pass, a Take pass nested in an argument, a callable type with a stated access summary; run twins; H-25 narrowing against an exclusive view; the instruction-form `MirCallableCall` arm is unreached | none | m2 c |
| TG-07 | M3: iterator adapters capturing, a nested closure literal, a struct returned by `Wrap(\|\| …)`, a closure local in a struct literal, a generic `Cell[func]`, a fixed array of closures, a let-bound Option argument, `catch`, a `change self` method | none | m3 rules N4, tests F7 |
| TG-08 | M4: run twins (Option-returning Take callee, interface slot with a Take parameter, view-field transfer, downgrade through a transfer, the `.bki` forms) | none | m4 review c F2 |
| TG-09 | M6: unit tests for the reject direction of `AccessSummary.admits` and FunctionSummaries' Take/Invalidate to Change on a Look token | none | m6 c F5 |
| TG-10 | M8: position pins of the four generic-container cases; missing neighbours (associated-type write-visible, MutView token through a generic or closure, generic method with a Look self container, token as the second generic parameter); an F# source-free test | S3 (partly, capsule tests) | m8 c F5, F6, F3 |
| TG-11 | R1: Look capture read before Join (accepted), Change capture read before Join (rejected), fixed-array subslice variants | none | r1 c F2 |
| TG-12 | S1a: per-row MIR061/MIR062 pins in MirBorrowTests and BorrowRelationNativeTests; empty and wider forgeries; a component-convergence fact that discriminates the least fixed point; SEM359 position pins; `produceWithBudget`'s Unavailable branches | none | S1a tests F2 to F8 |
| TG-13 | D1: the pending-argument matrix (lend-capable or handle, addressable or not, last or not, later nested Change/Take); evaluation-order cases (`Observe(buffer, Bump(change buffer.Start))`, `Pick(v, Consume(take v))`); a specialization broader than its template | S2 (partly) | d1 a-tests |
| TG-14 | T1: selftest coverage of DG1 detection; exclusive carriers for 21 skipped pairs; the notCovered dimensions; narrow the H-05 expectations now that M3 settled the split; `var ov` for the Option carrier | S5a (partly) | t1 |
| TG-15 | TAKE-CALLABLE-RESULT-001: pin `Apply[T](f: scoped func take(): T)` as SEM207 at 3:53 (fixed, unpinned) | none | this slice |
| TG-16 | The 94 probes of this list: each fixed probe becomes a corpus case in the fix round | none | this slice |
| TG-17 | The m6, m7 and m8 matrix programs carry no `hole:` directive, so the S3 sample did not run them | fixed by S5a `1b855497` | m8 c F3 |
| TG-18 | S1b: `places` through let/var/temps and alias chains (unit), closure SEM359 access, capsule access MIR062, a BKI225 stated ceiling published otherwise, var multi-store, default-body SEM201 | none | S1b reviews |
| TG-19 | S2: the capsule token-twice test asserts only the ID (no D-5 location, no generic-callable capsule variant); unit-table cells (carried/carried, the same-argument branch, a transient fact); pin `buffer.Grow(Len(buffer.Bytes.AsMutableSpan()))`; `Ordered(change value, Keep(take value))` (SEM125); BindingHirTests' misnamed `rejected` | none | S2 review c F6 to F9, M5 |
| TG-20 | R5 and R5b: loops, `var`, Change and borrowed sources, a Box element, a wildcard, a take-parameter with-update, a `var` MutView change, a 2-D element, an OOB index, List-holding observable cleanup; a `let` of a Weak from `Downgrade` (SEM166); `use` of `Box[Holder]` (SEM165); an observable `Close` in weak-must-drop-with-cleanup; R5b's part-2 `[copy x]` cells | none | R5 review c; R5b review a F2, c, c2 |
| TG-21 | R6: the SEM149 fail case lacks fixed-array, generic, catch/match discard, storage-free discard and zero-length array lines; the MIR043 test should also admit at Primitive; the storage balance counter can mask a leak plus a double reclaim | none | R6 review c F2, F3, F5 |
| TG-22 | R8: the middle-capture respelling of the first-written fail case; a suspending closure reading Look captures after an `await`; separate before-fix coverage of the ABI and lowering halves | none | R8 review c F2, a F4 |
| TG-23 | S5a: no compiler-free test runs `plan` and pins caseSeconds, stopAfterTimeouts and regressionCases; classify selftests for a known-failure mark of another class; timeout cells on the command line | none | S5a review b F5, c F1, F2, F4 |
| TG-24 | S4 evidence: no snapshot case reaches the internal MIR061 guards (work limits, callback store rejections, partition alias, weaken-source, proof-domain guards); a later split's identity snapshot should include the corpus relations and diagnostics folders | none | S4 review c F4, F5 |
| TG-25 | S3: SharedDowngradeTests covers 4 of about 9 write forms (field store, Join, GetMutChecked and others missing) | none | S3 review round 1 b F4, c F3 |
| TG-26 | S5: no case fails if the ScopeCall arm of `BorrowCalls.directCall` is reverted; run counterparts for several prep fail cases; duplicate SEM202 pinned twice in nine cases; a selftest for the `known-failure: wrong-code <none>` mark | none | S5 review c; S5 writer |

## Queued borrow specs against what landed

Mapped by this slice on `3ebacc43` and refreshed on `f6db3b2d`; the spec files carry the same verdicts.

| Spec | Verdict | Remainder |
| --- | --- | --- |
| MEMORY-SAFETY-003 | PARTLY FIXED | its members' remainders below |
| VIEW-WRITE-001 | OPEN | the whole feature (FR-17, FR-29, DOC-10); the OD2b write-token lending pieces it needed landed (M6, M8, S3) |
| VIEW-TOKEN-EDGE-001 | PARTLY FIXED | rows 1 to 4 and 6 (IE-05, IE-06's match-selected fields, FR-13, DQ-05), IE-17's forwarding shape; row 5, H-19, three MS3 shapes, IE-06's let alias (S3 D-4) and the hostile-HIR item (S3) are fixed |
| RELATION-INFER-REASSIGN-001 | PARTLY FIXED | IE-17 and FR-14 (fixed on the unlanded R3 branch; fix round G2); H-18 (B3), the view-struct field and closure-mutated carrier (S1a) and the local SEM351 are fixed |
| EDGE-RECLAIM-001 | PARTLY FIXED | part 1 (R6) fixed WC-05 and IE-15; SEM151 on nested storage `let`s is open |
| GENERIC-PANIC-EDGE-001 | OPEN | IE-12 (design gate) |
| CLOSURE-EXPR-CHANGE-EXIT-001 | OPEN | IE-10 and its test and helper items |
| RELATION-ANY-SOURCE-002 | PARTLY FIXED | FR-15, FR-16, IE-20, CS-12, DQ-09, DQ-11, the overlapping-source identity, the forged-set and panic-edge tests; the RE5 closure literal and the pinned-relation authority mismatch are fixed |
| CALLABLE-IDENTITY-EL1-001 | OPEN | the whole feature (`el1-callable-identity-invariant-position` and `el1-callable-mutable-local-not-adopted` still pin today's identity) |
| TAKE-CALLABLE-RESULT-001 | FIXED | one located SEM207; the pin is TG-15 |
| MUSTDROP-INLINE-TAKE-ARG-001, IS-BORROWED-OWNER-001, IS-LOOP-RETIRE-001, RAW-RECONSTRUCTION-DIAG-001 | OPEN | IE-13 and IE-37, IE-14, IE-16 |
| TUPLE-LET-OWNER-001 | FIXED | IE-08 by R5 (`e12d1d92`); the residue is IE-32 and IE-33 |
| DIAG-003 (borrow items) | OPEN | DQ-01, DQ-02, DQ-05 |
| RELATION-SOURCE-001, ERASED-CHANGE-DISPATCH-001, VERIFY-CONSOLIDATE-001 | OPEN | features and design gates the story did not touch |
| Story-1 members (SPLIT-SOURCE-WRITE-001, DECLARATION-KILL-001, AFFINE-INDEX-FACT-001, CALL-ACCESS-001, ARGUMENT-CLOSURE-LOAN-001, TAKE-VIEW-RETURN-LOAN-001, LOOK-TRANSFER-WITH-001, BORROW-OWNERS-004/005/006, GENERIC-CALLABLE-RESULT-001, COPY-BOUND-VIEW-READ-001) | FIXED | statuses closed with "Closed by" lines; their residues are listed above |
| BORROW-SPLIT-001, BORROW-MATRIX-001 | FIXED | the fine split landed as S4 (BORROW-SPLIT-002), the follow-ups as S5a (BORROW-MATRIX-003) |
| Story 2 (BORROW-OWNERS-001, 002, 003, 007, BORROW-SPLIT-002, BORROW-STORY-001) | FIXED | S1a, S1b, S2, S3, S4, S5; the rulings are decision BA9 |
| BORROW-OWNERS-007 | FIXED | S5 `66aab7b5`; the residue is CS-25 to CS-28, WC-19, IE-40, TG-26 |
| BOX-TAKE-PAYLOAD-001 (new) | QUEUED | FR-26, DOC-13 |
| BORROW-FIX-ROUND-001 (new) | QUEUED | the FIX ROUND section above |

## OOS-01 landed closure — 7 October 2026

The OOS-01 table and historical store counts above retain their dated
observations. PR64, `a1a919b331962a90eff071c353288645aec45b84`, repaired
private callable-helper linkage under the explicitly delegated D07 no-rerun
publication exception; no passing S3 receipt is claimed. The orchestrator's
[actual landed-main result](callable-thunk-link-001/landed-main-results.json)
records `sourceChanges=false`, the original permanent two-package case `ok`,
compile exit 0 and native exit 42. OOS-01 is closed. Other residuals and
qualification limits keep their existing dispositions.