# Round 3: semantics review of the final rule table (design/06 R1–R27, chapter 04)

Reviewer: claude-opus-5-5, `buk-reviewer` (read-only, independent). Candidate: HEAD `0a6bd5983`.
Disposition: **P1 F1–F7 fixed by D-90** (rule rows R2, R6, R13, R23, R24, R26; the SIG mode producer and conformance
check in design/03; `Arena.New` in design/12). P2 and P3 findings are **open**, carried to the reconciliation pass
after the external review ([../review-notes.md](../review-notes.md), "Round 3"). The report is reproduced as delivered.

Verdict as delivered: **blocked; not ready for the M1 gate as written.** There are six rule-level P1 holes. Each fix
amends an existing row (R2, R8, R13, R23, R24, R27) or a SIG/Std clause, so the rule count stays at 27 of 30.

## P1: unsound or contradictory

**F1. Conformance does not constrain the dependency, mode or W1 flows.** Location: 06:149–154 (R6–R11) and
design/03-resolve-interfaces.md:308–339. No document requires an `extend T: I` member to match the interface member's
`DepSpec`, `like(self)` or `WriteBack`. Generic and `any I` callers check against the interface signature, while the
implementation is checked against its own.
- Counterexample 1: `extend List[[]u8]: Writer { func Write(change self, b: []u8) { self.Push(b) … } }`. Here
  `List[[]u8]` mentions `[]u8`, so the implementation has a W1 flow, but the interface's `Self` does not. Then
  `{ let t = List[u8]…; Emit(change sink, t.Items()) }; Use(sink[0])` dangles, where
  `Emit(change out: any Writer, b: []u8)`.
- Counterexample 2: an interface static `func Make(s: str): Self` gets a G-only dependency, which is empty.
  `extend str: Make { func Make(s: str): str { return s } }` then gives `F[str](tmp)`, which returns a view of `tmp`
  that the caller sees with no dependency.
- Fix (SIG): the implementation's `DepSpec` must be ⊑ the interface's (inherit ⊑ borrow, sources ⊆), its W1 flows
  must be ⊆ the interface's with `Self` opaque, and parameter modes must be equal. **Fixed (D-90, R6, ZK0116).**

**F2. There is no once-call rule for lambdas that move out of a capture.** Location: R8 06:151 and R24 06:167; the
examples are at 03-language.md:446 and 07-concurrency.md:117.
- `s.Spawn(() => Handle(take conn) …)` moves `conn` out of the environment. R8 says a call only borrows the function
  value, so `let f = take () => Consume(take s); f(); f()` double-moves `s` and drops it twice.
- §7.6 (06:472) says lambda bodies borrow their environment. Under that reading, R21 rejects the showcase accept loop
  instead. Either the rules are unsound or the doc's own canonical example is rejected.
- Fix: amend R24 so that a lambda that moves a capture is consumed by its call, and make `spawn` and `Scope.Spawn`
  consume the lambda. **Fixed differently (D-90, R24):** a lambda body borrows its environment, so R21 forbids moving
  a capture out, except in a spawn body, which receives its environment by `take` and runs exactly once. That keeps
  the accept loop and needs no new function type.

**F3. `(A) => R` is unconditionally Copy, but a lambda may own non-Copy captures.** Location: R2 06:145, R24 06:167
and 04:113.
- `let f = () => Use(take s, v)` moves `s: String` and copies `v: str`. Not every capture is owned, so it does not
  fit `take (A) => R`; it gets the Copy type `(A) => R`. `let g = f` then gives a double drop.
- The same applies to a move-captured `change` view, giving two live holders of one exclusive loan. R16 then excludes
  the loan in both of them, and INV-BCK-3 breaks.
- Fix (R2): a lambda value is Copy only if every capture is Copy and no capture is a `change` view; otherwise it is
  move-only. **Fixed (D-90, R2).**

**F4. A W3 store covered by a loan on the cell's own owner.** Location: R13 06:156 and §7.5 step 5 06:450–455.
```
view struct Node { val: int; next: Cell[?view Node] }
var a = Node{val: 1, next: Cell.New(none)}
{ let r = view a; r.next.Set(r) }   // stored {L(a)} is covered by holds[r] = {L(a)}
let b = take a                       // L is dead and a holds nothing, so the move is accepted
Print(b.next.Get()!.val)             // reads a's dead slot
```
- `Set` is a look-self store, so no holder absorbs the stored loans.
- Fix: a W3 store also adds the stored loans to the base holders behind the receiver, as W2 does. `a` then holds
  `L(a)`, and moving it conflicts. H23 still passes, because arena nodes live behind a Deref. **Fixed (D-90, R13).**

**F5. `@may_dangle` ignores droppable type arguments.** Location: R23 06:166 and 04:311–314.
- `var xs = List[Guard].New(); { let s = String.From("x"); xs.Push(Guard{v: s.AsStr()}) }` is accepted, where `Guard`
  is a view struct whose user `Drop` reads `v`.
- `List`'s Drop is `@may_dangle`, so `xs` is not drop-live. `s` drops first, and `xs`'s drop later runs `Guard.Drop`
  on a dangling view.
- Fix: `may_dangle` exempts only type arguments with no drop glue that uses loans, as in Rust's PhantomData rule.
  Compute this in `instance_props`. **Fixed (D-90, R23).**

**F6. `Arena.New[T: Owned + NoDrop]` contradicts H23 and F6.** Location: design/12-std.md:475 vs 06:740/755 and R26
06:169.
- `Node` contains a `Cell[?view Node]`, so it is a view kind (R1). `T: Owned` rejects `arena.New(Node{…})`, so the
  accepted hard cases cannot be written.
- R26 says only "no user Drop", which disagrees with the Std signature.
- Fix: drop the `Owned` bound. R7 keeps `holds[v]` on the result, and R13 covers `Set`. `NoDrop` must also mean "no
  drop glue", not only "no user `Drop`", because a field with a user `Drop` (F5) reintroduces N7. 04:505 still says
  "Arena plus views (`change Node`)", which is stale (P3). **Fixed (D-90, D-54, R26, design/12).**

**F7. The mode producer contradicts R9.** Location: design/03-resolve-interfaces.md:326–329 vs R9 06:152.
- RES makes a view struct inherit when "its view fields are all shared". It omits D-47's "owns no non-Copy field".
- RES requires "the result is a shared view" where R9 says "contains no `change` view". Under RES,
  `Words(): List[str]` gets borrow mode, against 04:338.
- RES owns `DepMode`, so an implementation built from it makes H24's `g.Row(0)` inherit, and the row then dangles
  after `g` drops.
- Fix: copy R9 verbatim into RES. **Fixed (D-90, design/03).**

## P2: gaps and wrong rejections (open)

**F8. Two-phase activation does not say that the other arguments' loans are live.** Location: R14 06:157, §7.3
06:384–386 and §7.5 06:426–431.
- "Temporaries die at the call", combined with "checked against loans live at the call", admits
  `list.Extend(list.Items())` and `list.RetainWhere((x) => list.Len() > 0)`. In both, the callee mutates the list
  while the argument reads it.
- Fix: state that the loans of the other arguments are live at activation, and add both cases to the corpus as
  rejected.

**F9. The R16 self-exclusion can be read as covering a view struct's inline owned fields.** Location: R16 06:159 and
§7.4 step 4 06:405–408.
- With D-36: `s.v = s.own.AsStr(); s.own.Push(long); Print(s.v)`. If "the access goes through s" excludes
  `L ∈ holds[s]`, this is a use-after-free.
- Fix: the exclusion applies only to accesses below a Deref of `v`.

**F10. A lambda containing `spawn` is not a view of its scope.** Location: R27 06:170 and §7.7 06:487–489.
- `cbs.Push(take () => { spawn Work() })` inside `scope`, then `cbs[0]()` after the scope ends. The lambda has no
  captures, so it fits `take` and can be stored, and it spawns into a dead scope.
- Fix: such a lambda holds `Region(t_s)` (as `Task` does), so it cannot be `take` and dies before the join. State the
  same for the `Scope` handle; today only 10-runtime:545 says it is a view.

**F11. Views can never leave a scope through `Wait`.** Location: R27 and §7.2 06:376.
- Under G, the result of `Wait` inherits `holds[task]`, which is `{Region}`. So
  `try scope { let a = spawn Longest(l); Longer(try a.Wait(), …) }` is always ZK0142.
- Fix: `Task` holds the spawned call's result dependency, and the result of `Wait` takes that dependency, not
  `Region`.

**F12. 07's own examples are rejected.** Location: 07:97 and 07:129 vs design/10-runtime.md:542.
- `for t in tasks { t.Wait() }` and `parts.Map((t) => try t.Wait())` call `Wait(take self)` on views, which R21
  rejects.
- Fix: rewrite them as `for t in take tasks`, or make `Wait` take `change self`.

**F13. R13 has no route through parameters.**
- `func Link(n: view Node, m: view Node) { n.next.Set(m) }` and `func Store[T](c: Cell[T], x: T)` are always ZK0128,
  because `Src(m)` is never covered by `Src(n)`. Arena-graph helpers are the common case.
- Fix: let W1 flows apply to `@interior` look parameters whose type mentions the argument's type, with the coverage
  check at the caller.

**F14. There is no way to request borrow mode on a shared view struct.** Location: R9 06:152.
- `view struct F { name: str; regs: [16]u64 }` counts as shared because `[16]u64` is Copy.
  `func Regs(self): []u64 { return self.regs[..] }` gets ZK0125, and the fix-it `from(self)` is still inherit, so the
  fix never succeeds (INV-BCK-10).
- Fix: an explicit `from(self)` always means borrow, and `like(self)` means inherit.

**F15. `const` of an `@interior` or `local` type.** Location: R3 06:146 and D-55.
- `const C = Cell[int].New(0)` can be named from any child task with no capture, so neither `Shareable` nor `local`
  is ever checked. It is also possibly a write to read-only memory.
- Fix: a `const` requires `T: Shareable` and no `@interior` part. `StaticCell` is the sanctioned route.

**F16. W1 "mentions" is structural, so nominal view structs never mention their field types.**
- `view struct Lexer { toks: List[str] }` with `func Emit(change self, t: str)` is ZK0127.
- Fix: a view struct's or view enum's type mentions the types of its view fields.

## P3: wording (open)

- R6 (06:149) says "regardless of type arguments". `List[str]`, used by H15, then fits neither R6 nor R7. It should
  say "not only through type parameters".
- R9 says "anything reached through a `change` view" borrows. That makes `Tokens.Next(change self)` borrow, against
  R9's own accepted example and 03:206. It should be keyed on `change` fields.
- R21 and ZK0123 (BCK) disagree with D-86 (ZK0151, ANL). *(Fixed with the consistency review's F2.)*
- 04-types-hir:707 assigns the scope-borrow check to `analysis::tasks`, against OI-11 and D-69.
- 04:612 names `Stash` for H18; 06 uses `Stash2`.
- 04:113 says view types are "Copy, unless…", while R2 says "Copy only if…", and R2's rejected example implies
  `@derive(Copy)` is needed. One spelling should be chosen.
- R23 now makes every `take self` method skip `Drop`, not only destructuring (D-64). Confirm this is intended.
- INV-BCK-3 fires on sound code: after `Replace(change w.out, take x)`, both `w` and the old view hold the same
  exclusive loan.
- 04 §4.13's lattice axes lag 06 §10.2.

## Checked with no finding

- The rule count is 27, within the budget of 30.
- These examples follow from the rules as written: R7, R8/N4, R10, R12/H18, the rejected R13 case, R14, R16, R18,
  R19/F1a, R22, R23, R25/N6, R26, R27/H5b, H3, H10b, H24 and F3d.
- W3 coverage with exclusive-versus-shared loans through `change` fields is sound, because the reborrow loan is rooted
  at the container local.
- Ordinary moves and partial moves of a self-referencing view struct are rejected or sound under R15 and R18.
- The F1 and H16 reborrow cases, `change (A) => R` with N3a, and the `Box[any I]` and `T: Owned` containment rows
  hold.

## Test adequacy

These cells are missing from §10.1 and the lattice, and are to be added in the reconciliation pass:
- conformance mismatch;
- once-only moves out of captures;
- Copy lambdas with owned captures;
- self-covered cell stores;
- `may_dangle` with dropping type arguments;
- two-phase activation with a borrowing argument;
- spawn-in-lambda escape;
- views returned through `Wait`.

## Limitations

This is a paper review. Nothing was executed, and no oracle or lattice was run. The reviewer did not audit
19-borrowing-impact.md or 15-edge-cases.md, the ABI of function-value coercion, or the `may_dangle` audits in Std.
F15 depends on `const` semantics (place or value) that the documents do not fix. F2 and F12 turn on readings stated
explicitly in the report.
