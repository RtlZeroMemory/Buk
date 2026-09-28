# Borrow checker re-review, September 2026 (BORROW-RE-REVIEW-001)

The one review of the whole borrow checker after the relaxed borrow sprint
(decisions BA5, BA7): story 1 and story 2 of
[BORROW-STORY-001](../slices/BORROW-STORY-001.md) and the close-out, from
`pre-borrow-sprint` (`2101495c`) to `4a212765`. It is the compensating control
for one-round, medium-effort slice reviews, so it assumes they missed things
and looks for them with programs. It changes no compiler, Std, test or tool
code. Compiler and library: `4a212765` (Release build of this slice's
worktree, bukc identity `456918bcef88af46`). Written by Claude Opus 5.5 (the
Claude MAX re-review session) on 28 September 2026.

**How the evidence was made.**
- Every finding below was compiled and run on `4a212765`. Every P1 was run
  again by the lead from one directory, and attributed on the audit compiler
  (`076f5c1b`) and the end of story 1 (`9d2d934c`); regressions were bisected
  over the per-slice builds of the sprint's worktrees.
- The programs are in
  [borrow-re-review-2026-09-probes/](borrow-re-review-2026-09-probes/) (62
  files, borrow-matrix case format, file names prefixed with the finding ID;
  each header states the CORRECT verdict, not today's):

  ```powershell
  pwsh ./tools/borrow-matrix.ps1 run -Path roadmap/assessments/borrow-re-review-2026-09-probes
  ```

  On `4a212765`: 30 wrong code, 11 internal errors, 16 false rejections, 2
  wrong diagnostics, 3 ok (two controls of RR-13 and the RR-30a wording case).
  Like the backlog's probes they stay outside `tests/borrow-matrix/` until the
  fix round turns each fixed probe into a corpus case.
- About 560 further programs sit in the re-review's scratch directory
  (`F:\Buk-worktrees\borrow-re-review-001-scratch\`, by surface: `a1-scope`,
  `a2-downgrade`, `a3-args`, `a4-summaries`, `a5-retention`, `a6-classes`,
  `a7-rulings`, `c1-summaries`, `c2-structure`, `c3-accesses`, the lead's
  `reach*`, `fstore*`, `iter`, `mut`, `verify`), each with its run directories.
- Surfaces were split over ten medium-effort agents on Opus 5.5 (seven probe
  agents and three `buk-reviewer` code reviewers, one surface each); the lead
  worked at maximum effort, re-ran every claimed P1, and wrote this report.
  Section 8 lists what no one could verify.

## 1. Verdict

**Not yet.** The strict gates should return after the fix round, as BA5 and
BA7 plan, but the fix round is larger than
[BORROW-FIX-ROUND-001](../slices/BORROW-FIX-ROUND-001.md) says: the
re-review found **12 new wrong-code classes** (30 programs, all run), on top
of the 13 open wrong-code items the backlog already lists. Six of the new
classes, or spellings of them, are regressions introduced by sprint slices;
the others are pre-existing and the audit missed them.

What the sprint did well, and what holds: the audit's 26 holes stay fixed in
every spelling the matrix stores (655 programs: 595 ok, 58 unsupported, the 2
marked known failures), and 7,400 generated programs (`triples -Twins` and a
1,500-program sample) gave no wrong code, no internal error and no twin
mismatch; relation contracts and access summaries have one
producer (MIR) and the HIR inference is gone; argument authority is one rule;
the OD2b downgrade is one algorithm; functions are reviewable; the seven
cross-check hole classes (deferred uses, `await` and cancellation,
Shared/Weak/guards, iterators, temporal identity, invalidation, recursion)
held in about 80 programs, with no new wrong code.

**Top risks.**
1. **Ownership transfer outside argument passing is incomplete.** Four of
   the new P1 classes are moves the checker does not see: a field or element
   store (`c.V = h.V`) is not a transfer at all (RR-01, double reclaim and
   downgrade laundering); an `is` binding of a token field neither moves nor
   borrows (RR-02); a Take operand of a compiler-owned operation
   (`List.Add(take x)`, `FromList(take l)`) and a Take capture record only a
   read (RR-04, use after free); `Shared.Create(take x)` drops the loans `x`
   carries (RR-05). The binder, not the MIR solver, owns most of these, and
   the audit's rule table (D1) had no row for stores as transfers.
2. **The sprint's relaxations turned fail-closed rejections into wrong
   code.** S1a's lent-argument passing (RR-06, safe code exits 7), S3's
   deletion of the binder downgrade without a full MIR replacement (RR-03's
   element form), M4 (RR-09's dead frame), M7 (RR-01g, RR-05c), R1 (RR-12).
   Each slice replaced a rejection by an admission and nothing compared the
   newly accepted programs.
3. **The gates would not catch a regression of the fixes.** The BA3 scanner
   misses catch-alls that compile (`| _other -> ()`, one-line matches, partial
   tuple wildcards) and mis-keys arms (RR-32). A mutant that drops a split
   half's exclusive parent loan survives the S3 sample's fixed core (RR-38).
4. **Structured children escape their scope through helpers** (RR-09),
   beside the known WC-08, WC-10, WC-11: the child relation to the join is
   still not a boundary fact.
5. **Summary production fails as internal errors on valid generic code**
   (RR-13 to RR-15): the budget ceiling of BA6 decision 2 does not cover what
   inference derives, and applications keep an unspecified contract.

**Recommendation for the fix round** (section 7): run it under BA5 as
planned, in the parallel groups of section 7, with one added guardrail: a
slice that turns any rejection into an acceptance lists the newly accepted
programs of a `borrow-matrix.ps1 snapshot`/`compare` over the store, the
backlog probes and this report's probes, and its reviewer justifies each.
Every one of the six sprint regressions would have been visible that way.
Restore the strict harness after the fix round, with this report's probes in
the S3 sample's fixed core and the BA3 scanner fixed (G8).

## 2. Findings

Severity: **P1** wrong code (accepted, runs wrong; exit code shown), **P2**
internal or infrastructure error, **P3** false rejection or misleading
diagnostic. "Introduced": the first sprint build that shows it, or
"pre-existing" when the audit compiler `076f5c1b` already shows it. Owner
lines are at `4a212765`; for findings an agent traced they are the agent's
reading, checked by the lead where the table cites a line. The complete
programs are the probe files; section 2.1 gives the minimal P1 programs
inline. The table is ranked by severity; RR-43 to RR-45 were numbered last
and sit with the P3 findings.

| ID | Sev | Program (minimal; probe files) | Observed → expected | Owning file and function | Introduced | Fix sketch |
| --- | --- | --- | --- | --- | --- | --- |
| RR-01 | P1 | `func F(h: HT, change c: HT) { c.V = h.V; }` with `V: OwnedArray[i32]` (rr01c); `c.V = h.V` from a `var`/`let` holder (rr01b, rr01d), a Change parameter left unrestored; `arr[0] = h.Span`, `c.Slot = h.Slot`, `c.Span = h.Span` of a Look holder (rr01e, f, h = WC-16) | accepted, exit 103 (the system allocator's balance check traps at exit: a double reclaim or a leak; rr01d reclaims the holder at a block end and then reads the moved array) or exit 7 (write through a Look holder) → SEM207/SEM124/SEM117; even the legal partial move out of a `take` parameter `c.V = h.V` (rr01a) runs wrong (exit 103) | `Binding/BodyBinding.fs`: the `AssignmentStatement` (:9371, RHS bound at :9383) and `FieldAssignmentStatement` (:9490, RHS at :9569) arms bind the value with plain `bindExpression`, never through `bindOrdinaryTransfer` (:8708), the binder's one transfer rule (SEM207 authority, `StorageBinding.transferOwner`, SEM124); inside it, a non-Copy, non-MustDrop field operand returns `Ok value` without retiring (:8824, WC-12's root). MIR: `TokenReach` stores list only `MirStoreLocal`/`MirSnapshotLocal` | pre-existing; the store into a Change parameter (rr01g) since **M7** (SEM351 before) | route every store's value (local, field, element, aggregate-literal field) through `bindOrdinaryTransfer`; a field operand either retires its whole-owner field root or is SEM124 until place analysis; add field and element stores to `BorrowTokenReach.body`'s stores; see RR-39 for a MIR verifier |
| RR-02 | P1 | `let h = OH { O: .Some(a.AsMutableSpan()) }; if h.O is .Some(x) { let r = x.AsSpan(); if h.O is .Some(y) { W(y); } return ReadS(r); }` (rr02a; `var` holder rr02b; after the binding, `Eat(take h)` in A2's a2-81) | accepted, exit 7 → SEM117 or SEM202 | `BodyBinding.fs` `IsExpression` arm (about :8069) has no owner rule, unlike `MatchExpression` (SEM207 "consuming aggregate match requires an owned local subject"); `BorrowTokenReach.body`'s `moves` treats every pattern binding as a move; MIR issues no loan or move between the two bindings | pre-existing (codified as PP-15 by S3) | decide the `is` semantics once (section 4, PP-15): a binding of a non-Copy payload out of a place that is not an owned local subject borrows it (loan on the subject place: shared under `let`/Look, exclusive under `var`/Change), as `match` requires; `moves` only with the binder's retirement |
| RR-03 | P1 | `view struct HV { Slot: MutView[P]; } func F(h: HV) { var s = h.Slot; Inc(change s.X); }` (rr03a); `MutView[[u8; 4]]` with `Inc(change s[0])` (rr03b) | accepted, exit 7 → SEM202 (the same alias with `s.X = 7` is SEM202) | `Mir/BorrowTokenReach.fs` `writeUse` matches only a `MirPass` whose passed value is a token, and `storeUse` only a field store at a MutView local: a Change pass of a place that projects through a downgraded MutView is no write use; `MirFixedArrayGetMutChecked`/`AsMutableSpan` on such a referent neither | field form pre-existing; element form (rr03b) since **S3** (SEM202 on 076, M5, S2: the deleted binder `SharedDowngrade` covered it) | a Change or Take pass (and the exclusive fixed-array operations) of any place projected through a MutView takes that MutView's reach; RR-22's SEM122 relaxation must wait for this |
| RR-04 | P1 | `let s = list.AsSpan(); var arr = OwnedArray[u8].FromList(take list); W(arr.AsMutableSpan()); Head(s)` (rr04a); `outer.Add(take inner)`, `AddReserved`, `SmallList.Add`/`Set`/`IntoIter` (rr04b to d); a Take capture `let g = [take l] \|\| Scribble(take l); g(); ReadS(v)` (rr04e) | accepted, exit 7 (a use after free in rr04e) → SEM202 (the ordinary-call controls `Into(take list)`, `Scribble(take l)` are SEM202) | `Mir/BorrowAccesses.fs`: `takeAccess` (:686) is applied only in `addArgumentAccesses`; `addValueAccesses` has no `MirPass(_, Take, …)` arm (operands fall to the `\| _ ->` at :1173 and are read), the list and SmallList terminators record only the receiver write (:1212-1216), Box creation none (:1223, WC-19), and the `MirClosedThunk` arm (:1164) adds no move for Take captures | pre-existing | one operand-passing classifier for Take (arguments, intrinsic operands, terminator operands, captures, structured-child captures) that produces the move access; fixed together with WC-19's split of loans OF the value (a conflict) from loans it CARRIES (a BA1 transfer), so `Shared.Create(take control)` in Std.Runtime stays admitted |
| RR-05 | P1 | `l.AddReserved(a.AsSpan()); use s = Shared[List[Span[u8]]].Create(take l); a[0] = 7; ReadL(s.Get())` (rr05a); the source reclaimed while the Shared holds its view (rr05b, reads freed memory); a Holder retained through an inferred `change self` method (rr05c) | accepted, exit 7 (rr05b: exit 42 after a use after free) → SEM202; the Box and user-function routes are SEM202 | `Mir/BorrowCalls.fs` `ownerCreation` → `BorrowForwarding.propagateCarriers`/`forwardRetentions`: the carrier set of the moved local is not forwarded to the Shared result (Box goes through `BorrowRecovery.resolveAllocation`) | pre-existing; rr05c since **M7** (SEM351 before) | compose the taken value's carried loans onto the owner result at every owner creation (BA1's one definition), sharing RR-04's classifier |
| RR-06 | P1 | `var a: [u8; 4] = [42; 4]; var c: scoped func change() = \|\| { a[0] = 7; }; return F(a, Call(change c), 0);` with `F(x: [u8; 4], n: u8, k: u8)` reading `x[0]` (rr06a, safe code); `let m = a.AsMutableSpan(); F(a, W(m), 0)` (rr06b) | accepted, exit 7 → SEM202 (M5 rejects; evaluation order gives 42). The writer must not be the last argument | since S1a, `MirLowering.bodyPassing` lends every borrow-capable Look argument (`MirParameterPassing.undetermined`) for local callees without stated relations and for every application; `lowerExpressionsWithLending.keepLentPlace` keeps the place because the syntactic `mayWriteRoot` misses aliases; `BorrowArguments.lentFacts` and `BorrowAccesses.readArguments` read the final by-value contract, so the fact is a SharedCopyRead taken "at evaluation" and the caller read is placed at the call; codegen loads the kept place at the call | **S1a** (`3ebacc43`; SEM202 on M5) | as `compiler/borrow-solver.md` designs it: P2 emits the snapshot and P4 elides it only when the contract names the parameter by address; or keep the place only when no later argument can write its root through any alias (the loan-aware check, not `mayWriteRoot`) |
| RR-07 | P1 | `let m = a.AsMutableSpan(); return G(change a, W(m), 0);` with G reading `x[0]` (rr07a); a lent Look by address (rr07b: the callee sees the write at entry, exit 21), an erased pack, a Look OwnedArray, a closure writer during a Change reservation | accepted, exit 7 / 21 → SEM125 or SEM202 (the last-argument form `G(change a, W(m))` is SEM125) | `Mir/BorrowArguments.fs` `carriedFacts` looks only at the argument value (`captureDependencies`, `valuePlaces`), not through sequencing temporaries as `transientFacts`/`createdFacts` do; the solver models no reservation from a place's evaluation to call entry | pre-existing | a Change argument and a kept Look place reserve from their evaluation to call entry in the solver (BR-60), so a carried loan used by a later sequenced argument conflicts; keep a shared carried loan that is used up before entry admitted (FR-08) |
| RR-08 | P1 | `var s = a.AsMutableSpan(); return F(s, s.SplitAtMut(1));` where F writes through `s` and reads through the first half (rr08) | accepted, exit 7 (two exclusive MutViews of `a[0]` in the callee) → SEM125; halves bound to locals first, and inline `GetDisjointMut`, are SEM125 | `Mir/BorrowCalls.fs` `compilerKnownLoan` (:196-271) has no `MirMutableSpanSplitAt` arm, so `BorrowArguments.createdFacts` gets no created borrow | pre-existing | add the split to the one exclusive-operator classifier (RR-36) that `compilerKnownLoan` reads |
| RR-09 | P1 | `func Helper(change scope: ThreadScope[i32], change seen: i32) fails i32 { let local = 42; match scope.Spawn(\|\| Store(change seen, local)) {…}; }` called from a Scope body (rr09a); the helper's child Change-captures the helper's `change value`, and the body writes `value` after the helper (rr09b) | accepted, exit 0 (the child reads a dead frame; 42 expected, SEM351) and exit 42 by luck in a data race (SEM202) | `Mir/BorrowAccesses.fs` `addStructuredChildReservations` holds the child's captures only inside the spawning function; `ThreadScope.Spawn`'s `change self` has no relation that makes the work's loans outlive the call | dead frame since **M4** (MIR061 fail-closed on 076, SEM202 on B4/M3/M6, MIR061 on R1); the race pre-existing | state the retention of the work in the scope (`[backed_by(self, work)]`, BA8) on the Thread and Runtime `Spawn`, so the child's captures are carried by the scope handle until the join: a helper-local capture then escapes (SEM351) and the body's later write conflicts (SEM202). The same fact would close WC-08 (a sketch; not prototyped) |
| RR-10 | P1 | `func Mk(s: Span[u8]): func(): u8 { return [copy s] \|\| ReadS(s); }` then `let f = Mk(a.AsSpan()); a[0] = 7; f()` (rr10); a struct holding such a closure, a Take token parameter returned as `func take()` | accepted, exit 7 → SEM202 (the local, List-retained and `Wrap(\|\| …)` forms are rejected) | `Mir/MirRelationInference.fs`: result sources do not follow `BorrowIssue.captureDependencies` (a `SnapshotPlace`, a Take of a parameter) into a returned `MirClosedThunk` | pre-existing | a returned closure's result relation includes every parameter whose value (or snapshot) its environment carries (BA1/BA2) |
| RR-11 | P1 | in `Make(): func take(): u32`, `scratch … as temp { var values = List[u32].Create(4, in: temp); …; let f: func take(): u32 = [take values] \|\| Head(values.AsSpan()); return f; }` then call `f()` after reusing the scratch (rr11) | accepted, exit `0xC0000005` (access violation) → SEM329 or SEM351 | no MIR fact ties scratch-allocated storage to its region: `BorrowCalls.compilerKnownLoan` has no `MirScratchAllocator` arm, `BorrowTokenReach` reads it as `Fresh`; the binder's SEM329 (`BodyBinding.fs` :9468, :9649, :9740) covers only `let`/`var` initialization, field assignment and return | pre-existing | a backing loan of the scratch owner for every value allocated `in:` a scratch allocator, from the one compiler-known backing mechanism; then retire SEM329's syntactic arms (one owner) |
| RR-12 | P1 | in a Scope body, `let inner: scoped func take(): i32 = \|\| values[0] + 1; scope.Spawn([take inner, change seen] \|\| Store(change seen, inner())); values[0] = 6;` (rr12) | accepted, exit 7 → SEM202 | structured reservation of a Look capture carried by a taken closure (`addStructuredChildReservations`, the WC-11 family) | **R1** (`5ec50f22`; SEM202 on B4, M3, M6; HIR058 on 076) | with WC-11 (G1): the child's reservation covers the loans its captured closures carry until the join |
| RR-13 | P2 | a recursive `Rot(x: Span[u8], y: Span[u8], n: i32): R` rotating a loan through 6 view-struct fields (rr13a); 5 fields (rr13b) and 6 fields with two extra unused `i32` parameters (rr13c) accept; a 7-field rotation `Walk(q: Q, change keep: Holder, arr: Span[u8], n: i32)` with a Change parameter that can carry a borrow (rr13d) | rr13a: bukc exit 5, `MIR061 forwarded relation cannot weaken its source loan`; rr13d: `MIR062 relation contract … was not produced` → accept 42; the verdict depends on the parameter count | `Mir/MirSummaryScheduler.fs` budget `members * sources + 1` (:1328) is not the lattice height; on exhaustion `ceiling` (:434) is not an upper bound of what inference derives, so `BorrowExports.weakensSource` (:370-375) fires as an invariant before the Explicit SEM358 branch; with a borrow-capable Change parameter `ceiling`/`completedReading` returns an error and `produceWithBudget` makes the state Unavailable (MIR062). BA6 decision 2's conservative ceiling is not realised | rr13a since S1a (HIR053 before); rr13d **S1a** (it built on 076 and 9d2d934c) | a ceiling that bounds every inferable fact (field paths, BackedBy, a Change parameter's retention) and a budget from the component's lattice height; a test that reaches exhaustion (TG-12) |
| RR-14 | P2 | `func Get[T](change slot: T): T requires T: Copy { return slot; }` at `T = Span[u8]` (rr14; the source-free twin too) | MIR061 → accept 42 | P3c completion (`MirSummaryScheduler.applicationRelations`/`completedReading`, :348-430) reads a Change source as an exclusive borrow while the instance forwards the shared loan; `BorrowExports.weakensSource` (:255-280) | **B3** (`3d690cd4`; ok on 076 and B2) | the completion describes the forwarded dependency of a Copy value of parameter type (BA1) |
| RR-15 | P2 | `Swap[T](change slot: T, v: T): T requires T: Copy` at Span (rr15a); a generic `Pull[I](change it: I)` returning `await I.Next(change it)` over a user iterator whose items borrow (rr15b); a generic `Submit[C]` returning an `Operation[Span[u8]]` (rr15c); `FirstItem[I](change it: I): Option[I.Item]` over an iterator of `Span[u8]` (rr15d) | MIR061 / MIR062 "inference failed" → accept 42 (the invalid twins are MIR062 instead of SEM202) | applications keep `RelationDescriptor.unspecified` (`Hir/HirLowering.fs:611`); `MirSummaryScheduler.applicationContract` (:1167-1176) swallows `applicationRelations`' error with `Result.defaultValue application.Relations`; the state table covers bodies and templates only; `relations Unspecified = []` (`BoundaryRelations.fs:384`) is independence to any other reader | since S1a (HIR053 or SEM351 before) | the unspecified case becomes Unavailable, as `borrow-solver.md` (649-651) specifies, with a named error; applications get a state |
| RR-16 | P2 | `interface Sink { func Put(self, change l: List[u8]); }` with one conformance, no call (rr16); any List or OwnedArray parameter, Look or Change | bukc exit 2, `HIR022 … unclassified interface metadata` → accept 42 | `Hir/HirCallContracts.fs` the `None, None -> "unclassified interface metadata"` fallback (about :3625) | pre-existing | classify storage-owner parameters in interface metadata (the IFACE-BORROW-RESULT-001 fallback with a new trigger); it also blocks the retention-into-Change-collection SEM356 attack |
| RR-17 | P2 | `@must_drop struct Handle { Bytes: [u8; 4]; func Head(self): Span[u8] {…} @cleanup func Close(take self) {} }`, `func Peek(): Span[u8] { use h = Handle {…}; return h.Head(); }` (rr17); `return strong.Get()` of a `use` Shared | bukc exit 2, `HIR047 active cleanup owner escapes return` → SEM351 (the field-path spelling is SEM351) | `Hir/HirOwnershipVerification.fs` `verifyCleanupStatements` `HirReturn` arm; no located rejection for a method-call view of a `use` owner earlier | pre-existing | the MIR escape check (SEM351) sees the method result's relation to the `use` owner; HIR047 stays an invariant |
| RR-18 | P2 | `sel[0] = 7` where `sel: [MutView[u8]; 2]` comes from `GetDisjointMut` (rr18a); `c.V = hs[0].V` from a Look array of structs (rr18b) | bukc exit 2, `HIR004 malformed statement` → a located diagnostic | binder element/field assignment lowering (the RR-01 arms) produces a statement HIR rejects | pre-existing | with RR-01 |
| RR-19 | P3 | `var h = Holder { Last: z.AsSpan() }; h.Last = a.AsSpan(); Head(h.Last)` with `a` older than `h` (rr19a, rr19b) | SEM351 → accept 42 | `BorrowIssue.collectLoans` issues loans only at local stores (:1307-1312: `MirStoreField` reaches `\| _ -> ()`); `BorrowForwarding.unretained` keeps "a local's field store's older rule" | pre-existing | a field store issues for `LoanCarrier.at (local, path)` like a whole store |
| RR-20 | P3 | `interface IntoSpan { func Into(take self): Span[u8] [backed_by(result, self)]; }` (rr20) | SEM355 → accept (the body-bearing method and a `take` parameter in a slot work) | `Binding/DeclarationCompletion.fs` (about :2497-2506): the slot's source list adds the receiver only for Look and Change | pre-existing | add the Take receiver to the slot's sources (BA1); independent of the PP-13 default |
| RR-21 | P3 | `var cur = own.AsMutableSpan(); W(cur); cur = h.Span; ReadS(cur.AsSpan())` (rr21) | SEM202 → accept (the write precedes the downgraded store) | `Base/TokenReach.fs` `solve` is flow-insensitive | **M8** (accepted through M7) | fail-closed by design; make the downgrade flow-sensitive per store when capacity allows (precision) |
| RR-22 | P3 | `func F(mv: MutView[P]) { Inc(change mv.X); }` (rr22) while `mv.X = 7` is admitted | SEM122 → accept | `ArgumentBinding.mutableLocal` checks only the root local | pre-existing | relax for a directly held MutView **only after RR-03**, or the relaxation opens RR-03's hole for the Look-holder shapes it rejects today |
| RR-23 | P3 | `var m = a.AsMutableSpan(); let r = m.AsSpan(); m = b.AsMutableSpan(); W(m); ReadS(r)` (rr23) | SEM202 → accept (the backings do not overlap) | reborrow roots stay at the token local through a whole store (`BorrowIssue`/`BorrowPlaces`); the token analogue of FR-07 | pre-existing | a whole store of a token local ends the reborrow's root dependency on the local |
| RR-24 | P3 | `use h = Handle { Value: 40 }; var x: i32 = 0; x = h.Value;` (rr24) | SEM171 → accept | `BodyBinding.fs` :9460/:9637 `armedLocals value` is syntactic and ignores a Copy value | pre-existing | ignore Copy values in the `use`-escape check |
| RR-25 | P3 | a helper without `fails E` (or with another failure type) spawning a non-failing closure into a `change scope` (rr25) | SEM039 "work contract differs" → accept | `ConcurrencyBinding.structuredSpawn` takes the closure's failure type from the enclosing function | pre-existing | infer the literal's failure type from the expected work type |
| RR-26 | P3 | `var i: usize = 1; Two(change a[i], change a[i + 1])` (rr26; the parameter and loop forms are admitted) | SEM125 → accept | `BorrowAffine`: no affine value for a straight-line `var` with a constant initializer | pre-existing | precision |
| RR-27 | P3 | `i32.From(h.X)` with `h` a Change parameter (rr27) | SEM124 "field transfer requires Phase 3 place analysis" → accept | `ArgumentBinding.fs:214-217`: a bare Copy field for a Take parameter | pre-existing | a Copy field is copied, not transferred |
| RR-28 | P3 | `defer { out = buffer[0]; }` with a constant in-bounds index (rr28), a `@cleanup` reading `self.Slots[0]` | SEM168, naming no operation → accept | the panic-free rule treats every fixed-array index as may-panic | B2 ruling (MIR048/MIR054 ICE before) | section 4, B2 |
| RR-29 | P3 | `func Step[T](old: T, change next: T) {}` and `func Update[T](change state: T) { Step(state, change state); }` with no instance (rr29) | SEM125 at the template; the note never suggests `requires T: Copy`, which makes it build | `BorrowArguments.checker`/`lentAuthority` read the template's Copy bound | S2; BA9(14) says the opposite | section 4, S2 (PP-16): keep the behaviour, change the ruling's text, add the hint |
| RR-30 | P3 | a discarded `List` call result (rr30a): "**Box** result requires an owning binding", no `let _` hint; `let l2 = l` of a List says "Box assignment"; `Pick(take arr, arr)` is SEM117 (rr30b; SEM125 on 076, DQ-14 regressed by S2); SEM168 names no operation; M1's affine cases report 27 to 58 SEM202 at the function header naming `arr`, never `i` | misleading diagnostics | `BodyBinding.fs` :9691-9694 (`isBox` arm); DQ-01, DQ-02, DQ-14 owners | pre-existing (rr30b since S2) | G7 |
| RR-31 | P3 | `for x in hs { let t = x.Span; t.Count() }` (rr31) | SEM206 → accept; with FR-13 there is no way to read `Count()` of a token field inside such a loop | binder alias of a token field of a View item | pre-existing | minor |
| RR-43 | P3 | `interface HasView { func View(self): Span[u8]; func First(self): Span[u8] { return self.View(); } }`, no conformance, no call (rr43a); a default body `func Of(self, a: [u8; 4]): Span[u8] { return a.AsSpan(); }` (rr43b) | SEM356 "'First' does not refine the relations or accesses of its interface method" → accept 42 (stating the relation works) | `MirSummaryScheduler`: an unstated default body is compared against an empty contract instead of its EL1 reading (slot adoption, or the defaults leg of `refinementViolations`) | **S1a** (built on 076 and 9d2d934c; rr43b was HIR022) | the default body's contract is the slot's EL1 reading, as for any bodyless slot |
| RR-44 | P3 | a store entry forged with the user's own cache key: the generic `Pick`'s relation narrowed consistently in its declaration and capsule (A4's `hand/h3`, F1) | the capsule fails closed, but as a user diagnostic in the consumer: `main.buk:1:1 SEM358 this return in a closure borrows from a source outside …` → an invalid imported fact (BA6 decision 9) | capsule re-verification reports through the consumer's diagnostics (the DQ-07 family) | – | report a capsule that breaks its published contract as an invalid import naming the package |
| RR-45 | P3 | `let v = IdS(Call(\|\| b.Bytes.AsSpan())); let item: u8 = ReadS(v);` with `Call[T](f: scoped func(): T): T` and `IdS(s: Span[u8]): Span[u8]` (rr45, a matrix program; every `gcall`×`idfn` case whose value is read before the write) | SEM354 "a borrowed result in 'Main' outlives its computed argument" → accept 42; `let v = Call(\|\| b.Bytes.AsSpan())` is accepted | the result of a callable call whose value borrows its temporary closure's environment is read as borrowing the temporary, not the captured place (the SEM354 computed-argument check) | pre-existing | the environment's captures, not the closure value, are the result's sources (BR-19); the pairwise set's one `gcall`×`idfn` case expects SEM202 and gets SEM354, a wrong diagnostic, which the S3 sample does not gate (section 6.5) |
| RR-32 | struct. | inject `\| _other -> ()`, `\| other -> …` (used), a one-line match, `\| MirGoto _, _ ->`, `\| (_) ->`, `\| _ as k ->` into a core producer | the BA3 gate passes; FS1182 does not flag `_`-names | `tests/Buk.Tests/FactProducerGateTests.fs` `catchAll` (:63), `siblingIdentifiers` (:82-104), `enclosing` (:69-78: `let mutable` becomes the key `mutable`, so four `MirRelationInference` functions share one key; `BorrowAccesses.fs:1169` is keyed to the wrong function), per-name `ratchet` (:215-238: a compensating swap passes); no duplicate-traversal detection | S5 | match any lower-case or `_`-prefixed binding arm, mid-line arms and partial tuple wildcards; key by definition line or full nesting path; self-tests for each; a traversal-duplicate check (CS-27) |
| RR-33 | struct. | `a.GetChecked(Idx())` under a live exclusive view | no read access (masked by the view's own loan: 18 against 19 diagnostics) | `BorrowAccesses.fs:1062-1067` `readPlaces` `\| _ -> []` (CS-01); four producers of the fixed-array element place answer four ways (`BorrowAffine.argumentElementPlace` :567 every element; `BorrowCalls.compilerKnownLoanSource` :287 the whole source; `readPlaces` none; `MirSummaryScheduler.places` :841 the parent) | pre-existing | one element-place function (the conservative range projection) |
| RR-34 | struct. | allowlist reasons | `crossingDemands` (`BorrowAccesses.fs:872`, `\| _ -> ()`) filed as a delegation; stale line references; fail-open arms: `compilerKnownLoan` (about 100 operators, CS-25), `writeUse` (`AsPointer`, DOC-05), `BorrowAccesses.fs:1185` (not counted by the gate), `BorrowSolve.fs:216-228` `retainedSource` (a fresh backing claim), `addArgumentAccesses` :774 and :778 (deliberate) | `FactProducerGateAllowlist.fs` | S5 | state each arm's real reason; RR-04 and RR-36 empty the reachable ones |
| RR-35 | struct. | gate scope | `MirCleanupVerification` (60 catch-alls, 5 oversized functions), `MirValueVerification` (62, 2), `MirTransforms` (49, 15), `MirContracts` (37, 18), `MirCallContracts` (29, 10), `Provenance` (13, 4), `MirAuthority` (9, 3), `MirMaterialization` (5, 14) are unscanned; the size rule skips `BodyBinding`, `ClosureBinding`, `ArgumentBinding`, `HirBorrowedFacts`, `MirModel` | `FactProducerGateTests.fs` :191-212, :330-338 | S5 | widen the lists with ratchets (G8) |
| RR-36 | struct. | the exclusive-operator classification | four copies: `compilerKnownLoan`, `BorrowTokenReach.writeUse`, `MirOperation.unaryChangesReceiver`/`binaryReceiverChange`, `addValueAccesses` :1110-1158. They disagree: `SplitAt` (RR-08), `AsPointer`, `MirSpanNext` | the four files | pre-existing | one total classifier (with CS-25's operator-loan classifier) |
| RR-37 | struct. | the SCC fixed point | `current <- relations` (:1248-1251) replaces the iterate instead of joining it; `adoptSlot` (:275-290) is not monotone; termination rests on the budget, whose branch is RR-13 | `MirSummaryScheduler.fs` | S1a | join each step's result with the iterate |
| RR-38 | test | mutant m3: `BorrowIssue.partitionParents` without the ExclusiveLoan parent | the S3 sample's fixed core (270 programs) reports no wrong code (one internal error); `let (h, t) = s.SplitAtMut(2); let v = s.AsSpan(); W(h); ReadS(v)` then exits 7 | `tests/borrow-matrix` | – | add the split-source reborrow case; keep a mutation suite (section 6.4) |
| RR-39 | struct. | RR-01's duplicated owners | no MIR verifier rejects a storage owner copied into two carriers by a field store (only `let` has MIR056) | `MirFlowVerification`/`MirCleanupVerification` | pre-existing | a MIR ownership invariant as a second line (defence in depth, not the owner) |
| RR-40 | docs | `compiler/borrow-solver.md` "a later argument that writes, changes or moves a lent place is SEM125" (false: RR-07); :635-636 "BorrowCalls.callable still reads a local summary only when it is non-empty" (stale); the P2/P4 snapshot design versus S1a's kept places (RR-06) | – | `compiler/borrow-solver.md` | – | G8 |
| RR-41 | docs | BA9(14) says templates are checked per instance; the implementation checks the template (RR-29); BA9's list (and PP-15) rest on RR-02's false premise | – | `development/decision-log.md` BA9 | – | amend with the rulings of section 4 |
| RR-42 | docs | `op.Abandon()` of an Operation holding a span, then a write, is accepted (A6 a6-async-15), while `language/async-execution.md` says Abandon transfers pending loans to runtime containment and never releases them; not observable with today's value Operation; accepted since M4 (MIR027 before). A view of the suspending function's own local held across its own `await` is SEM349 (a6-async-08): intended "raw frame view" rule or a false rejection? | – | MIR async accesses; `language/async-execution.md` | M4 | owner ruling; a latent-case corpus pin |

### 2.1 The P1 programs

The helpers are `W` (writes 7 through a `MutableSpan` in an `unsafe` block),
`ReadS`/`Head` (read element 0 through a `Span`) and, for RR-09, the backlog's
`Store`/`Ignore`/`Consume`/`Discard`, as in the probe files.

RR-01 (rr01c, `deps: Std.Kernel, Std.Memory`):
```buk
struct HL { L: List[i32]; }
func F(h: HL, change c: HL) { c.L = h.L; }          // moves out of a Look parameter
export func Main(in storage: Allocator): i32
{
    let h = HL { L: List[i32].Create(2) catch { _ => trap, } };
    var c = HL { L: List[i32].Create(2) catch { _ => trap, } };
    F(h, change c);
    return 42;                                       // exits 103: the balance check traps
}
```

RR-02 (rr02a):
```buk
struct OH { O: Option[MutableSpan[u8]]; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let h = OH { O: Option[MutableSpan[u8]].Some(a.AsMutableSpan()) };
    if h.O is .Some(x) {
        let r = x.AsSpan();
        if h.O is .Some(y) { W(y); }                  // a second exclusive token of a
        return i32.From(ReadS(r));                   // exits 7
    }
    return 1;
}
```

RR-03 (rr03b):
```buk
view struct HA { Slot: MutView[[u8; 4]]; }
func Inc(change x: u8) { x = 7; }
func F(h: HA) { var s = h.Slot; Inc(change s[0]); }  // h is Look: a shared downgrade
```

RR-04 (rr04a, `deps: Std.Kernel, Std.Memory`):
```buk
var list = List[u8].Create(4) catch { _ => trap, };
list.Add(42) catch { _ => trap, };
let s = list.AsSpan();
var arr = OwnedArray[u8].FromList(take list);        // no move access
W(arr.AsMutableSpan());
return i32.From(Head(s));                            // exits 7
```

RR-05 (rr05a):
```buk
var a: [u8; 4] = [42; 4];
var l = List[Span[u8]].Create(1) catch { _ => trap, };
l.AddReserved(a.AsSpan());                           // l carries a's loan
use s = Shared[List[Span[u8]]].Create(take l) catch { _ => trap, };
a[0] = 7;                                            // not a conflict today
return ReadL(s.Get());                               // exits 7
```

RR-06 (rr06a, no `unsafe` anywhere):
```buk
func Call(change f: scoped func change()): u8 { f(); return 0; }
func F(x: [u8; 4], n: u8, k: u8): i32 { return i32.From(x[0]) + i32.From(n) + i32.From(k); }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    var c: scoped func change() = || { a[0] = 7; };
    return F(a, Call(change c), 0);                  // exits 7; evaluation order gives 42
}
```

RR-07 (rr07a):
```buk
func G(change x: [u8; 4], n: u8, k: u8): i32 { return i32.From(x[0]) + i32.From(n) + i32.From(k); }
export func Main(): i32 { var a: [u8; 4] = [42; 4]; let m = a.AsMutableSpan(); return G(change a, W(m), 0); }  // exits 7
```

RR-08 (rr08, no `unsafe`):
```buk
struct P { X: u8; }
func F(s: MutableSpan[P], take halves: (MutableSpan[P], MutableSpan[P])): i32
{
    let (h, t) = halves;
    let p = match s.GetMutChecked(0) { .Some(p) => p, .None => trap, };
    p.X = 7;
    let q = match h.GetMutChecked(0) { .Some(q) => q, .None => trap, };
    let r: u8 = q.X;
    return i32.From(r);                              // exits 7
}
export func Main(): i32 { var a: [P; 4] = [P { X: 42 }; 4]; var s = a.AsMutableSpan(); return F(s, s.SplitAtMut(1)); }
```

RR-09 (rr09a; the body calls `Helper(change scope, change seen); let junk = Clobber(7);`):
```buk
func Helper(change scope: ThreadScope[i32], change seen: i32) fails i32
{
    let local = 42;
    match scope.Spawn(|| Store(change seen, local)) {   // the child outlives Helper's frame
        .Started => Ignore(),
        .NotStarted(failure) => Discard(take failure.Work),
        .Capacity(failure) => Discard(take failure.Work),
    };
}
```

RR-10 (rr10):
```buk
func Mk(s: Span[u8]): func(): u8 { return [copy s] || ReadS(s); }
// Main: var a: [u8; 4] = [42; 4]; let f = Mk(a.AsSpan()); a[0] = 7; return i32.From(f());   exits 7
```

RR-11 (rr11): the program is quoted in the table; it crashes with an access
violation after `Reuse()` overwrites the scratch region.

RR-12 (rr12): quoted in the table.

### 2.2 Counts

| Class | New in this review | Of which sprint regressions |
| --- | --- | --- |
| P1 wrong code | 12 classes (RR-01 to RR-12), 30 programs | RR-03 element form (S3), RR-06 (S1a), RR-09 dead frame (M4), RR-12 (R1), RR-01g and RR-05c (M7) |
| P2 internal error | 6 (RR-13 to RR-18) | RR-14 (B3), RR-13's Change-parameter form (S1a); RR-13's first form and RR-15 were other internal errors or false rejections before S1a |
| P3 | 16 (RR-19 to RR-31, RR-43 to RR-45) | RR-21 (M8), RR-30b (S2), RR-43 (S1a) |
| Structural and tests | 8 (RR-32 to RR-39) | – |
| Docs | 3 (RR-40 to RR-42) | – |

The backlog's open wrong code (WC-07 to WC-19, except WC-14, which no
spelling reached, and WC-15, which was not rerun) was confirmed on
`4a212765` (section 5).

## 3. D1 regrade (rows whose status changed)

The audit's statuses on `076f5c1b` against `4a212765`. Evidence: the matrix
store (every hole-tagged program ok), the backlog probes, this report's
probes and the agents' runs.

| ID | Rule (short) | Audit | Now | Why |
| --- | --- | --- | --- | --- |
| BR-04 | affine facts only while their index locals are unchanged | contradicted (H-09) | implemented | M1 (one affine owner); H-09 programs ok |
| BR-11 | an exclusive view writes its source, narrowed | partial (H-11) | implemented | M1 |
| BR-12 | `(change s)[a..b]` reborrows `s` | contradicted (H-11) | implemented | M1 |
| BR-13 | a partition keeps its source borrowed | contradicted (H-01, H-02) | partial | M1 fixed H-01/H-02; an inline `SplitAtMut` argument creates no fact (RR-08); the fixed core does not pin the split-source reborrow (RR-38) |
| BR-15 | a lent Look argument is lent from its evaluation | twice | partial | one rule (S2, `ArgumentAuthority`); but a kept place is not protected from alias writes of later arguments (RR-06, S1a regression; RR-07) |
| BR-16 | a view passed by `take` keeps its loans | missing | partial | BA1 (M4); `Shared.Create(take x)` drops carried loans (RR-05); a returned closure drops its parameter's (RR-10) |
| BR-17 | a capture loans its place wherever the closure goes | contradicted (H-05) | partial | M3, R2, R8; open: WC-10, WC-11, RR-04e (Take captures are no move), RR-12 |
| BR-18 | capture inference Look/Change/Take | contradicted (H-15) | implemented | B2 (one capture walker) |
| BR-24 | a Look parameter's ownership is never transferred | contradicted (H-12) | contradicted | H-12 fixed by B1; a field store transfers it (RR-01) |
| BR-32 | `take`, StorageReclaim and SharedRelease move the place | implemented | contradicted | a Take operand of a compiler-owned operation and a Take capture record only a read (RR-04, WC-19) |
| BR-34 | a call applies its callee's access summary | contradicted (H-06/07/08) | implemented | M2, M6, S1b (mode-based, verified or explicit everywhere) |
| BR-37 | a defer or cleanup reading a view uses its loan | partial | implemented | B2; A6's defer and `use` cleanup programs held |
| BR-42 | loans follow values into carriers | contradicted (H-02) | partial | M1; open: WC-13, RR-05, RR-01's store half |
| BR-44 | declaration kill only when every carrier root is redeclared | contradicted (H-03) | implemented | M1; A6's loop redeclaration programs held |
| BR-53 | disjointness only from compiler witnesses | contradicted (H-09) | implemented | M1 |
| BR-54 | a call conflicts only where its summary overlaps | partial (H-25) | implemented | S1b; PP-11's by-address case is a ruling, not a hole (A3 a3-63/64 are SEM202) |
| BR-60 | a Change argument reserves before later arguments | twice | contradicted | one producer (MIR); but a later sequenced argument writes the reserved place through an alias before entry (RR-07) |
| BR-66 | a source list is an upper bound | twice | implemented | S1a: MIR is the only producer; HIR inference deleted |
| BR-67 | a body infers its narrowest summary | twice (H-18) | implemented | S1a; P2 residue RR-13 to RR-15 (fail closed) |
| BR-68 | a pinned relation is an assertion the body refines | twice | implemented | S1a (P6 agreement) |
| BR-70 | missing facts are never independence | contradicted (H-10) | implemented | B3; latent: the `Unspecified` application contract reads as `[]` (RR-15) |
| BR-73 | no implementation exceeds a stated access ceiling | partial (under-count, H-06) | partial | the under-count is gone (S1b); a generic type's inherent member exceeding its slot's ceiling is admitted (C1 b07, the access leg of WC-07) |
| BR-75 | returns and failures never carry local backing | contradicted (H-04) | partial | M4; scratch storage escapes by capture (RR-11) |
| BR-80 | a directly held token passed by Look lends exclusive authority | twice | implemented | S2/S3: one rule and one reach algorithm |
| BR-82 | write tokens are MoveOnly, never Copy | contradicted (H-17) | implemented | B1 |
| BR-85 | loops | partial (H-03) | implemented | M1 |
| BR-88 | closures | contradicted (H-05, H-15) | contradicted | H-05/H-15 fixed; open: WC-08, WC-10, WC-11, RR-04e, RR-09, RR-10, RR-12 |
| BR-89 | generics | contradicted (H-10, H-14, H-17, H-21) | partial | the audit's holes fixed; open: WC-09 (obligations), RR-14/RR-15 (fail closed) |
| BR-90 | `is` and match arms: authority from the scrutinee | partial | contradicted | RR-02: `is` and `match` disagree, and `is` aliases |
| BR-92 | `.bki` verdicts equal source verdicts | contradicted (H-07) | implemented | M2, S1a; source-free twins of RR-03, RR-14, the o3 and m8 `sf-` cases give the source verdict; A4's forged-`.bki` results are in section 3.1 |
| BR-93 | `defer`/`use`: SEM155, captures are loans | partial (H-15, H-16) | implemented | B2 (the ownership.md text is DOC-01) |

Unchanged status with a changed reason: BR-52 (partial: closure literals now
count, BA2; RR-08 is the new gap), BR-72 (partial: WC-07, IE-23, FR-15,
FR-16), BR-81 (partial: one algorithm, TokenReach; RR-03 and RR-01's token
forms), BR-20 (partial: the `.Disjoint` preset the audit flagged no longer
exists; the open part is WC-07).

**Totals on `4a212765`:** 70 rules: implemented 42, twice 4 (BR-01, BR-02,
BR-21, BR-87, not re-verified in detail), partial 18, contradicted 5
(BR-24, BR-32, BR-60, BR-88, BR-90), missing 1 (BR-83, VIEW-WRITE-001). The
audit had 25, 10, 17, 16 and 2. **The rule table needs a row the audit did
not have:** "a store of a place value (a `let`, an assignment, a field or
element store, an aggregate-literal field, an `is` binding) transfers the
value or borrows it; it never copies a non-Copy value", with the binder as
its owner. RR-01, RR-02 and WC-12 violate it.

### 3.1 `.bki` and build identity (surface 3)

A4 ran 91 source-free and single-package programs through the matrix runner
and hand builds with their own cache directories (`a4-summaries\hand`,
commands and outputs in its `NOTES.md`).
- **Cold, warm and fresh builds** give identical diagnostics. Switching a
  library's body v1, v2, v1 on one warm cache never reused a stale summary.
- **Source-deleted imports cannot be built today.** There is no way to hand a
  consumer a library's `.bki` without its source: `bukc package` refuses a
  library (PKG001, only executables), and a library with an empty `src` is
  PRJ012. The only route is a persistent store entry.
- **Forged store entries**, made with the case's own DPAPI cache key and
  recomputed section hashes, manifest references and public contract hash:
  - an entry edited without a new MAC, or without the public hash, is
    rejected (authentication, BKI308) and rebuilt from source: correct verdict;
  - a capsule (generic) whose access summary is forged fails closed (MIR062
    "published access contract of capsule template … does not cover its
    body"; BKI229 when only the declaration or only the capsule is edited);
  - a capsule whose relation is narrowed consistently fails closed, but as a
    user diagnostic in the consumer (RR-44);
  - a **non-generic** export whose access summary is forged (`c:p0/Items` to
    `c:p0/Count`) is served and the consumer runs wrong (exit 7). This is the
    documented producer-trust boundary of BA6 ("native-only imports keep the
    documented producer-trust boundary"): a non-generic export ships no body,
    and forging it needs the user's own key. Not a finding; the boundary
    should stay written where `.bki` trust is described.
- There is no Copy flag in `.bki` type rows (Copy is derived from the
  fields), so the audit's "mark a write token Copy" forgery has no target.
- Source-free verdicts equal the source verdicts in every pair A4, A2 (the
  `sf` cases of RR-03), C1 (RR-14) and the store's o3/m8 cases ran, except
  where both fail with the same internal error (IE-29 for a generic over
  `I.Item`).

## 4. Rulings

For each coordinator ruling: keep or change, and why. **Owner** marks the
ones that change public semantics and need the owner's ratification before
the fix round implements them. The false-rejection evidence is A7's 76
programs (`a7-rulings`), each ruling's valid programs run on main and on the
audit compiler.

| Ruling | Verdict | Reason and evidence |
| --- | --- | --- |
| B2 (H-16): a fixed-array index in a defer or cleanup is not panic-free (SEM168); defer callables must be `noalloc`, `no_panic`/`no_trap` | **change** (Owner: a relaxation of a public rule) | sound, and it replaced internal errors (MIR048/MIR054 on the audit compiler), but it rejects the most ordinary defer, `defer { out = buffer[0]; }` with a constant in-bounds index, and a cleanup reading `self.Slots[0]` (RR-28). A constant index below the array's length cannot panic; the effect table should say so, and SEM168 should name the offending operation. Runtime indices stay SEM168 |
| M1 (a to e): split halves reborrow their source span; the reborrow ends at a whole store or scope end; `(change s)[a..b]` reborrows `s`; a loan's affine index is dropped when its index may change between creation and use; a local ever passed or captured by `change` gets no affine value | keep; improve the diagnostic | sound; H-01/H-02/H-09/H-11 stay fixed. The pair loops of A7 (`Advance(change i)` after the pair's use) are rejected with 27 to 58 SEM202 at the function header that never name `i` (RR-30). Narrowing "ever passed by change" to "changed between the loan's creation and use" (PP-01) is a precision follow-up |
| M2, M6: a verified-empty summary applies; an unavailable one uses the parameter modes; a by-value Look argument is a caller read checked against live exclusive loans; only a by-address lent place defers to the callee; a write through a Look write token is a Change | keep the rules; **fix RR-06 and RR-07** | the rules are sound, but "a by-value Look argument is a caller read" was implemented as a read AT THE CALL, not at evaluation, and S1a then kept places by address for most calls (RR-06). The read belongs to the argument's evaluation point. PP-11 (a verified-empty summary admits a by-address Look under a live exclusive loan): keep, because the summary is verified (A3's a3-63/64 are rejected where the result view outlives the write) |
| M3: a closure created in the arguments gives SEM125 (S2 unified the carried form); a closure captures the whole variable; a `using` witness that cannot lend makes no loan | keep; improve the diagnostic; **Owner: PP-02** | sound (m3-05, the true overlap, ran wrong before the sprint). `Apply(change s.Values, \|x\| x * s.Scale)` is now SEM125 and was accepted before; the note says "pass disjoint places" when the places ARE disjoint. Field-precise capture (PP-02) is the real fix and is a language question for the owner; common in `self.Items`/`self.Scale` code |
| B4: SmallList Copy iff its payload is; View, Span and raw pointers Copy at the projection; `[T; 0]` Copy; the conservative union of disagreeing effect lists | keep | SmallList has inline capacity and no heap fallback (`std/collections.md`), so the rule is sound; `[List[u8]; 0]` passed twice builds. A7's protect case (`let dup = tokens; let keep = tokens;` on `SmallList[MutableSpan[u8], 2]`) holds only through IE-05's MIR032 |
| M4 (BA1): `backed_by(result, p)` is the only transfer spelling; a func-take environment as a transfer source is held back (SEM357) | keep; FR-06 stays queued | – |
| M7 (BA8): bodies are inferred; bodyless slots and callable types retain nothing unless stated (SEM356/SEM359); unverifiable boundaries are conservative; raw pointers carry no loans into collections; `backed_by(self, x)` ranges over whole inputs | keep; improve SEM356/SEM359 notes (name the retained input and the `[backed_by(self, …)]` spelling); fix RR-01g and RR-05c | the no-retention default is the right one for writer-like interfaces; the stated forms work (A5, A7). Two M7 regressions are real wrong code: a store into a Change parameter now admits a downgraded token (RR-01g) and a method-retained holder moved into a Shared loses its loan (RR-05c). The whole-input rule rejects storing `p.A` while the source behind `p.B` is written (A5 a5-87, accepted before M7): acceptable precision loss (PP-09) |
| M7 question: should `From[S]`-style slots and `take self` get BA1 transfer authority in their default reading? (PP-13) | **change** (Owner) | today a `From[Span[u8]]` view wrapper is SEM356 and cannot be fixed by the user, because Std's `From` slot states nothing; a `take self` slot cannot even state `[backed_by(result, self)]` (RR-20, a bug to fix regardless). Recommended default: a Take input (a `take self` receiver included) whose type can carry borrows, and a result type that can hold them, reads as a BA1 transfer source (EL1's rule for lending Look inputs, applied to Take). It is conservative for callers (the result keeps the argument's dependencies), removes a false-rejection class, and keeps EL1's annotation requirement when several exclusive sources exist |
| M8 (OD2b): three-way token classification; a closure's Look capture of a token is exclusive; a closure reading `h.M` captures `h` by Look; a `let` alias of a value read from under a Look non-token parameter is a shared downgrade (flow-insensitive) | keep; record RR-21 | sound; A2's 80 programs found no hole in these rules themselves (RR-03 is a missing write form, not a rule). Flow-insensitivity rejects `W(cur)` before `cur = h.Span` (RR-21, since M8) |
| S1 (BA6): P2 simplified (`undetermined` passing for local callees with unstated relations); contract states in a side table; **P5 mode-based**, deviating from D1; the corrected Std contracts; SEM359 at the statement; an undescribed template result completed per application by EL1; an underivable `.Forwarded` is SEM356 | keep P5 and the side table; **change P2's passing** (RR-06); fix the completion (RR-14, RR-15) | mode-based P5 is the right trade: a published ceiling that depends on private callee bodies would make a private edit a public API change. Users can state `[access look p]` on a helper to narrow it (BA9(16)), which the SEM202/SEM201 note should suggest. `undetermined` passing is where RR-06 comes from: the design said P2 emits snapshots and P4 elides them only for parameters the contract names, and the implementation kept places without that proof. The completion fails as internal errors on valid code (RR-14 since B3, RR-15) instead of describing the forwarded dependency |
| S2: carried loans give SEM125 at the call; a Take of a computed value moves only its own authority; a non-retiring Copy Take is a read; D1 decision 8's relaxations; SEM125 locations | keep | sound; A3's 51 held programs cover them. DQ-14 regressed (`Pick(take arr, arr)` is SEM117, was SEM125) |
| S2 / BA9(14): a template's Look-before-Change is checked per instance (PP-16) | **change the ruling's text** (Owner) | the implementation does NOT check per instance: it rejects the template itself, with no instance, and a library capsule fails to build (RR-29). That is the better rule (no post-instantiation errors surfacing in a consumer's code); ratify it, and add `requires T: Copy` to the SEM125 note |
| S3: a Look pass or capture of a downgraded token is SEM202 whatever the summary (PP-03); a `let` of a borrowed root is an alias; a `let` holder of a token is shared in generic instances; a let-move of a token is a move access; `GetDisjointMut` outside Std.Kernel needs a mutable receiver; `AsPointer` of a downgraded token is the unsafe block's obligation | keep, except **change** `GetDisjointMut` (FR-29) | PP-03 is the type-level rule of OD2b and should stay (the note should suggest a `Span` parameter and `.AsSpan()`, not "pass the write token itself"). The `GetDisjointMut` receiver rule forces a `var m = s` rebind that is already accepted: admit a directly held token (VIEW-WRITE-001 or earlier). `AsPointer` (DOC-05): keep, and write it down |
| S3: a pattern move out of an immutable `let` holder keeps full authority (PP-15) | **change** (Owner) | the premise is false: the `is` binding does not retire the field (RR-02, wrong code in `let`, `var` and `take` holders), and the `match` spelling is SEM207. Recommended: an `is` or `match` binding of a non-Copy payload out of a place that is not an owned local subject borrows it (shared under `let`/Look, exclusive under `var`/Change); a move out needs `match take subject` (control-patterns.md, which today is SEM118 on a local: A7) |
| R8 / BA9(10): inferred Look captures are borrows; only `[copy x]` snapshots | keep; add a hint | A7: closures are checked by liveness, so a per-iteration predicate, a counter read after its last call, and a dead getter all build. The rejected cases (a predicate hoisted above a loop that updates its input) are the ones Rust rejects too; the SEM202 note should suggest `[copy x]` or creating the closure inside the loop |
| R5 / BA9(7, 8): `Box[MustDrop]` is SEM166 and cannot be disposed of; `Shared[MustDrop]` without an exact `@cleanup` is SEM165; a MustDrop tuple `let` is SEM166; `take p with {…}` moving more than one non-Copy field is SEM118 | keep Box/Shared/tuple; **change** the with-update limit (Owner) | the Box and Shared rules closed a silent obligation loss (A7 r5-02 was accepted before); BOX-TAKE-PAYLOAD-001 must land in the fix round (G3), and the SEM165 text for `use b = Box[File]` should point to it. The with-update limit blocks the builder pattern (`take r with { Retries: 40 }` on a struct with two List fields) while the equivalent `match` rebuild is accepted: a with-update that replaces some fields and moves all the others is one transfer and should be admitted (FR-27) |
| R6 / BA9(9): SEM149 for discarded storage aggregates, including a storage-free case of a storage-holding union | keep; fix the message | `let _ = …` builds and reclaims; the message says "Box" for a List (RR-30) and gives no `let _` hint |
| S1b / BA9(17): mode-based access summaries and the changed admission order | keep | see S1 above; A7 s1b-05 (a read-only forwarder of a Look `MutableSpan`) is rejected since M6 (PP-06) |
| S5: ratchet allowlists instead of empty lists; the total operator-loan classifier deferred | keep the ratchet, **fix the scanner first** | a ratchet only works if the scanner sees the arms; today it misses compiling forms (RR-32), so the allowlist cannot back BA3's claim |
| CS-18: two type-parameter sets | fix (G8) | the classification really differs (a conformance parameter's computed Take reads NoBorrow, `takeAccess` returns no access); the materialized instances are checked again (`MirAdmission.boundaryConflicts`), and no program reached a wrong verdict |

**Owner decisions needed before the fix round implements them:** PP-15 (the
`is`/`match` binding rule, RR-02), PP-13 (the Take default reading), BA9(14)
(ratify the template check), B2 (constant in-bounds indices panic-free), R5's
with-update limit (FR-27), PP-02 (field-precise capture; can wait), and the
async questions of RR-42. RR-01's valid neighbour (a partial move out of a
`take` parameter by a field store, rr01a) needs no decision: it becomes a
located SEM124 until place analysis, which is fail-closed and consistent with
the other field transfers.

## 5. Backlog triage

Every probe of [borrow-backlog-2026-09.md](borrow-backlog-2026-09.md) was
rerun on `4a212765`: 46 ok, 10 wrong code, 18 false rejections, 28 internal
errors, 1 unsupported; **all 94 probes shared with the close-out's
`f6db3b2d` run give the identical outcome** (S5 and the close-out changed no
verdict), and the nine `fx` probes stay wrong code as recorded. (The
backlog's "47 ok" is a count slip: its counts add up to 104 of 103.)

| Items | Triage | Evidence and change |
| --- | --- | --- |
| WC-07, WC-08, WC-09, WC-10, WC-11, WC-12, WC-13 | confirmed | probes rerun (s1a-p19, fx01 to fx09). WC-07: no runtime exploit through Std's `Iterator` either (a generic conformance is SEM100, the concrete one SEM356; lead's `iter/`). WC-12 has RR-01's root (move it from G3 to G4) |
| WC-14 | deferred (not reached) | no agent could build the Runtime Scope race: a `ScopeSpawn` result cannot be held (SEM166/SEM171), suspending Runtime work is HIR058 by design |
| WC-15 | deferred (not rerun) | on the R3 branch's probes |
| WC-16 | confirmed; root found | rr01h exits 7; it is RR-01 (binder) plus TokenReach's missing field stores |
| WC-17, WC-18 | confirmed | A1: heap corruption (`-1073740940`), exit 103 |
| WC-19 | confirmed; widened | the store's known-failure mark; it is one instance of RR-04 |
| IE-05, IE-09, IE-14, IE-31, IE-33, IE-40 | confirmed | new shapes: `let dup = tokens; let keep = tokens` (IE-05), `[take h]` of a Look holder (IE-09), a second `is` on a retired local (IE-14, MIR032), `Box[List[Span[u8]]]` (IE-40) |
| IE-29 | confirmed | a source-free generic over `I.Item` is MIR019 (A4 a4-42) |
| IE-39 | not reproduced in one spelling | `func Mk(): func take(): i32 { return \|\| 42; }` builds (A1); the R2b probe was not rerun |
| other IE items | confirmed by the probe rerun, or deferred where the backlog says "not rerun" | – |
| FR-05, FR-13, FR-24, FR-28, FR-29 | confirmed | A5, A2, A1, A7 |
| FR-27 | confirmed; ruling change proposed | section 4, R5 |
| DQ-01, DQ-02, DQ-07, DQ-17 | confirmed | many duplicate SEM202 at function headers (A2, A6, A7) |
| DQ-14 | confirmed; a regression | `Pick(take arr, arr)` was SEM125 on the audit compiler, SEM117 since S2 |
| PP-03, PP-09, PP-11 | confirmed as sound | section 4 |
| PP-13 | answered | section 4 (change) |
| PP-15 | **refuted** | its premise is false: RR-02 |
| PP-16 | **refuted** | the implementation checks the template, not the instance: RR-29 |
| CS-01 | confirmed, not reachable | RR-33 |
| CS-15, CS-17, CS-18, CS-19, CS-25, CS-26, CS-27 | confirmed | C2: the `canCarryBorrow` copies are identical today (drift risk only); CS-17's HIR027 table lacks the by-address leg (MIR says Shared, HIR says CopyRead for a Copy Look by address beside a Change in a capsule); CS-19's `callAuthority` walks no fixed-array element and no nested pass; CS-27 is RR-32 |
| CS-10 | confirmed | `Projection.statedAssociated` still admits an underived `ForwardedRelation`; the conformance leg of BKI225 now exists |
| DOC-05, DOC-11 | confirmed | DOC-11's `BorrowCalls.callable` sentence is RR-40 |
| TG-12 | confirmed | no test reaches budget exhaustion (RR-13) |

**Fix round membership.** Everything in the backlog's FIX ROUND section stays
in, regrouped in section 7. Additions from the backlog outside that section:
none. The new P1 and P2 findings (RR-01 to RR-18) all go in. A P3 finding
goes in only where its group already edits the code, or where it is a sprint
regression: RR-20, RR-27 and RR-31 (G6), RR-22 (G9, after RR-03), RR-24
(G4), RR-25 (G1), RR-43 (G2b, an S1a regression), and RR-29, RR-30 and RR-44
as diagnostics (G7). RR-19, RR-21, RR-23, RR-26, RR-28 and RR-45 are queued
(section 7.3).

## 6. Structure

### 6.1 One owner per fact

True now: relation contracts and access summaries (MIR only; HIR inference
deleted), argument authority (`Buk.Base.ArgumentAuthority`, MIR's
`BorrowArguments` the only user SEM125; HIR027 an invariant on capsules),
the OD2b reach (`Buk.Base.TokenReach` with the MIR and HIR adapters), the
capture-demand walker (B2), the ownership catalog and effect table (B4), and
one canonical MIR traversal (S5).

Still more than one producer:
- the Take move (RR-04): only `addArgumentAccesses` knows it;
- the exclusive-operator classification (RR-36, four copies that disagree);
- the fixed-array element place (RR-33, four producers, four answers);
- the scratch backing: the binder's SEM329 arms, and nothing in MIR (RR-11);
- the store transfer rule: `bindOrdinaryTransfer` for some stores, none for
  assignments (RR-01);
- `canCarryBorrow` (five copies) and `needsCarrierGuard` (two), identical
  today (CS-15); HIR027's lent-authority table without the by-address leg
  (CS-17); `MirFlowVerification.callAuthority`'s own place walk (CS-19);
- BR-21's two borrowed-local producers (`HirBorrowedFacts`,
  `MirCleanupVerification.borrowedLocals`).

### 6.2 Fail-open arms after S5

The reachable fail-open defaults are the RR-04 Take operand arm
(`addValueAccesses` :1173 and the list and SmallList terminators), the
`MirClosedThunk` arm for Take captures, `compilerKnownLoan`'s missing
`SplitAt`/`ScratchAllocator`/`FromList`/`IntoIter`/`PointerTake` arms
(RR-08, RR-11), `TokenReach.writeUse` (RR-03) and the `MirStoreField` arm of
`collectLoans` (RR-19, fail-closed). Unreachable today: `readPlaces`
(RR-33), `changedRootsAfterTerminator` (safe: only calls change integer
roots), `BorrowSolve.retainedSource`. C2 sampled 25 of the 182 allowlisted
core arms; the rest of the sample was conservative or a delegation.

### 6.3 Sizes and the split

No `Borrow*`/`MirBorrow` function is over 150 lines (top level) or 60
(nested), by the gate and by an independent span count; the closest are
`BorrowSolve.solveBoundaryLoans` (143) and `BorrowRecovery.graphFor` (142).
The riskiest oversized functions elsewhere: `MirFlowVerification.verifyFunction`
(3,024 lines, nested `simulate` 1,782), `MirRelationInference.inferFrom`
(1,239), `HirOwnershipVerification.ownershipExpressionCoreWithFacts` (549),
`MirSummaryScheduler.witnessedAccesses` (335). S4's identity claim holds for
verdicts (the per-entry access order is preserved); the snapshot did not
cover span ends, work-budget and MIR061 limit paths, or the first-problem
ordering of the split recovery steps, so it is no evidence for those.

### 6.4 Would the gates catch a regression?

**The BA3 gate: no** (RR-32). **The S3 sample:** six mutants of
`4a212765`, each a one-line suppression of a fixed rule, were built and run
against the sample's fixed core (the 270 programs of the hand-written
directories and the hole-tagged audit programs; `mut/` in the scratch
directory):

| Mutant | The edit | Fixed core (270 programs) | Verdict |
| --- | --- | --- | --- |
| m1 | `BorrowAccesses`: a callee summary's Change access applied as a read (H-06/H-07) | 29 wrong code | killed |
| m2 | `BorrowIssue`: a closure's Change capture issues a shared loan (H-05) | 4 wrong code | killed, thinly |
| m3 | `BorrowIssue.partitionParents`: a split child without its exclusive parent loan (H-01) | 0 wrong code, 1 internal error | **survived**; not an equivalent mutant: `let (h, t) = s.SplitAtMut(2); let v = s.AsSpan(); W(h); ReadS(v)` exits 7 under it and is SEM202 on main (RR-38) |
| m4 | `TokenReach`: a token read through a Look holder is direct (OD2b) | 12 wrong code | killed |
| m5 | `ArgumentAuthority.conflicts`: no two arguments ever conflict (SEM125) | 4 wrong code, 4 wrong diagnostics | killed, thinly |
| m6 | `BorrowRecovery.transferredArguments`: no BA1 transfer dependencies (H-04) | 39 wrong code | killed |

Five of six are killed; m2 and m5 only by four programs each, so a partial
regression of either rule could pass. The corpus was not run against the
mutants and may kill more (section 8).

Missing mutation tests: a Take move (RR-04 shows none exists to mutate), a
store transfer (RR-01), the split-source reborrow (RR-38), the argument
evaluation window (RR-06/RR-07), a structured child's reservation until the
join (WC-11), and the summary budget ceiling (RR-13). The matrix spec's
mutation tests (BORROW-MATRIX-001 part 2, "not done here") should become a
small script of such mutants run on demand, as here.

### 6.5 The matrix

Runs on `4a212765` (run directories under this slice's `.buk/rr/`):

| Run | Cases | Result |
| --- | --- | --- |
| the store (`run -Path tests/borrow-matrix`) | 655 | 595 ok, 58 unsupported, 2 known failures (WC-19, LNK006) |
| `-Selection triples -Twins` (seed 1) | 5,900 (4,436 twins; 477 combinations skipped with reasons) | 5,862 ok, 30 false rejections, 8 wrong diagnostics, **0 wrong code, 0 internal errors, 0 twin mismatches**; 107 minutes on 6 workers |
| `-Selection sample:1500 -Seed 20260928` | 1,500 | 1,490 ok, 4 false rejections, 6 wrong diagnostics, 0 wrong code, 0 internal errors |

All 48 non-ok generated cases are one family, `C=gcall K=idfn` (RR-45,
pre-existing).

- **The rewrites.** The generator's eight metamorphic rewrites (let-bind,
  reorder, block, closure, generic, helper, library, parenthesize) state their
  preconditions in `Get-Rewrites`, and each precondition keeps the program
  equivalent under today's rules (the closure rewrite is limited to accesses
  that already cover all of `b`, which R8's whole-variable capture requires;
  the generic rewrite relies on BA1). The library rewrite is the source-free
  twin. No twin disagreed with its base in 5,900 cases.
- **What the dimensions cannot express.** The six dimensions have no carrier
  for a field or element store into a holder, an `is` binding, a Take into a
  compiler-owned mutator or owner (`List.Add(take x)`, `Shared.Create(take
  x)`), a write in a non-last argument, a structured child spawned through a
  helper, or scratch storage. That is why 7,400 generated programs found none
  of RR-01, RR-02, RR-04 to RR-07, RR-09 or RR-11. New values: K `fieldstore`,
  `elemstore`, `isbind`, `ownertake`; W `midarg`; C `scratch`; a B value for
  a helper that receives the scope.
- **What the S3 sample gates.** `classify` fails on internal errors, wrong
  code and tool errors only, so a new false rejection or wrong diagnostic
  (RR-45, and every precision regression of section 4) passes the gate
  silently. That is a deliberate choice; it means the sample protects
  soundness, not precision.
- **Would the sample catch a regression of each hole?** Every audit hole has
  at least one hole-tagged program in the fixed core, but H-02, H-03, H-13,
  H-16, H-18, H-19 and H-21 to H-24 have exactly one each, and the
  mutants of section 6.4 show two rules (m2, m5) killed by four programs and
  one (m3) not killed at all. The fix round should add each fixed probe of
  this report to the fixed core, and a second spelling to each single-pin
  hole.

## 7. The fix plan

The groups extend [BORROW-FIX-ROUND-001](../slices/BORROW-FIX-ROUND-001.md)'s
G1 to G8 with this report's findings, and split two of them so that each
group owns its files. Every group runs as a BA5 slice (one writer, one review
round, the corpus, the matrix, a fast-forward push) with the guardrail of
section 1: a before/after `snapshot`/`compare` over the store, the backlog
probes and this report's probes, whose newly accepted programs the reviewer
justifies. Each fixed probe becomes a corpus case with its verdict.

### 7.1 P1 groups (run first, in parallel)

| Group | Findings | Files it touches | Depends on | Size |
| --- | --- | --- | --- | --- |
| **G4 stores and bindings (binder)** | RR-01 (store transfer), RR-02 (the binder half: the `is` rule, after the owner's PP-15 ruling), WC-12 (moved here from G3: same function), RR-18, RR-24; and the backlog's G4 (IE-05, IE-06, IE-09, IE-10, IE-14, IE-32, IE-33, WC-13) | `Binding/BodyBinding.fs` (assignment arms, `IsExpression`, `bindOrdinaryTransfer`), `StorageBinding.fs`, `PlaceBinding.fs`, `ArgumentBinding.fs`, `MirLowering.transferOwnedLocal` | PP-15 ruling for RR-02 only | large (split RR-01 + WC-12 first, then the rest) |
| **G9 downgrade (TokenReach)** | RR-03 (the S3 regression first), RR-01's TokenReach half (field and element stores in `stores`), RR-02's `moves` half (a move only with the binder's retirement), WC-16's MIR half; then RR-22 | `Mir/BorrowTokenReach.fs`, `Base/TokenReach.fs`, `Hir/HirTokenReach.fs`, `ArgumentBinding.mutableLocal` (RR-22 last) | none; RR-22 after RR-03 | medium |
| **G10 moves and owner creation (MIR accesses)** | RR-04 (one Take classifier for arguments, intrinsic and terminator operands, captures), WC-19 (moved here from G3: the same classifier with the loans-of versus loans-carried split), RR-05, RR-08 (the `SplitAt` arm), RR-11 (scratch backing), RR-33 (`readPlaces`), RR-36 (one exclusive-operator classifier; with CS-25 if capacity allows) | `Mir/BorrowAccesses.fs` (`addValueAccesses`, `addTerminatorAccesses`, `takeAccess`, `readPlaces`), `Mir/BorrowCalls.fs` (`compilerKnownLoan`, `ownerCreation`), `Mir/BorrowForwarding.fs` (`propagateCarriers`), `Mir/BorrowIssue.fs` (scratch backing), `BodyBinding.fs` SEM329 arms (removed once MIR owns scratch) | none | large |
| **G11 argument evaluation** | RR-06 (the S1a regression first), RR-07 | `Mir/MirLowering.fs` (`bodyPassing`, `lowerExpressionsWithLending`, `keepLentPlace`, `mayWriteRoot`), `Mir/MirParameterPassing.fs` (`undetermined`), `Mir/BorrowArguments.fs` (`carriedFacts`, `lentFacts`), `BorrowAccesses.readArguments`, `BorrowSolve` (a reservation from evaluation to entry) | none | medium |
| **G1 structured children and closure captures** | the backlog's G1 (R2b, WC-08, WC-10, WC-11, WC-14, WC-17, WC-18, IE-31, IE-39, IE-40's MIR062, FR-28, DQ-04, DQ-20, CS-24), RR-09 (the Spawn retention fact, which also closes WC-08), RR-12, RR-25 | `Mir/BorrowAccesses.fs` (`addStructuredChildReservations`, `addCallAccesses` for closure literals), `Mir/BorrowIssue.fs` (capture loans), `MirLowering` Scope forms, `LlvmConcurrency`, `lib/Std.Thread` and `lib/Std.Runtime` `Spawn` signatures, `ConcurrencyBinding.structuredSpawn` | the Take-capture move comes from G10's classifier (G1 rebases on it; the `MirClosedThunk` arm is G10's) | large: split G1a (reservations: R2b, WC-10, WC-11, WC-14, RR-12), G1b (the Spawn retention: WC-08, RR-09) and G1c (codegen: WC-17, WC-18, CS-24) |
| **G2a relation inference** | the backlog's G2 inference part: R3 re-applied by hand (its branch is based on S1a and edits the files S4 split; its 45 corpus cases and the reviews' fixes carry over), WC-15, IE-17 to IE-20, FR-14, FR-25; and RR-10 | `Mir/MirRelationInference.fs`, `Mir/BorrowRecovery.fs`, `Mir/BorrowForwarding.fs` (its recovery side; coordinate with G10's `propagateCarriers`) | none | large |
| **G2b summary scheduler** | RR-13 (budget and ceiling), RR-14, RR-15 (applications Unavailable), RR-43 (default bodies, an S1a regression), WC-07, IE-23 and C1's access leg (generic-type members in `refinementViolations`), RR-37 (join), CS-10 | `Mir/MirSummaryScheduler.fs`, `Mir/BorrowExports.fs` (`weakensSource`, `verifyResultContract`), `Hir/HirLowering.fs:611`, `Projection.fs` (`statedAssociated`) | none | medium |

Collisions: G4 and G9 meet only in RR-02 (the binder rule and `moves`): G9
makes `moves` require retirement evidence, which is correct under either
PP-15 outcome. G10 and G1 both edit `BorrowAccesses.fs` and `BorrowIssue.fs`
in different functions; G10 lands first or they split the file by function.
G10 and G2a both touch `BorrowForwarding.fs` (`propagateCarriers` against
recovery). G11 and G10 both touch `BorrowAccesses.fs` (`readArguments`
against `addValueAccesses`).

### 7.2 P2 groups

| Group | Findings | Files | Size |
| --- | --- | --- | --- |
| G3 ownership obligations | the backlog's G3 without WC-12 and WC-19: WC-09 (the generic Box/Shared bypass, wrong code), BOX-TAKE-PAYLOAD-001, IE-12, IE-13, IE-35, IE-36, IE-37, FR-27 (after the owner's ruling) | `OwnershipObligations`, instantiation checks, the Box and Shared intrinsics | medium |
| G5 MIR materialization and backend | the backlog's G5 (IE-04, IE-16, IE-34, IE-38, IE-40's MIR019) | `MirMaterialization`, MIR value verification, `LlvmValues` | small |
| G6 binder and HIR surface | the backlog's G6 (OOS-02, IE-11, FR-11, FR-12, FR-13), RR-16 (HIR022), RR-17 (HIR047), RR-20 (the `take self` slot source), RR-27, RR-31 | `Syntax.splitEffects`, `DeclarationCompletion.fs`, `HirCallContracts.fs`, `HirOwnershipVerification.fs`, member resolution | medium |

### 7.3 After the P1 and P2 groups

- G7 diagnostics: the backlog's G7, RR-30, RR-44, and the hints of section 4 (R8's
  `[copy x]`, M3's whole-variable note, S1b's mode note, SEM125's Copy bound,
  SEM168's operation, SEM356/SEM359's retained input, PP-03's `.AsSpan()`).
- G8 structure, docs and tests: RR-32 (the BA3 scanner, **before** the
  strict gates return), RR-34, RR-35, RR-38 (the split-source case and the
  mutant script), RR-39, RR-40 to RR-42, CS-25 to CS-28, CS-15, CS-17,
  CS-18, CS-19; this report's probes into the S3 sample's fixed core as
  their fixes land.
- Queued as specs (not the fix round): RR-19, RR-21, RR-23, RR-26, RR-45, RR-28 and
  the owner's B2 ruling, PP-02, PP-13's default (after the ruling), FR-29
  (VIEW-WRITE-001).

**Decisions the owner must make first:** PP-15 (before G4's RR-02 part),
PP-13 (before RR-20's neighbour default; RR-20 itself needs none), BA9(14)
wording, B2, FR-27, and RR-42's async questions. Everything else in 7.1 and
7.2 implements existing rules.

## 8. What could not be verified

- **WC-14** (the Runtime Scope's `MirScopeSpawn` captures): no spelling
  reached it (a `ScopeSpawn` result cannot be held, SEM166/SEM171; suspending
  Runtime work is HIR058 by design; the IE-31 shape is HIR046). It stays a
  read-only suspect. **WC-15** and the R3 and R2b branches' own probes were not
  rerun.
- **Source-deleted imports** cannot be built with today's tools (section
  3.1). **Foreign declarations** (RawFfi authority, C types only) were not
  probed, so the "conservative foreign imports" leg of BA8 is read only.
- **In-process versus `bukc`**: every host calls the same scheduler with one
  budget (C1, by reading); the in-process engine was not run against the same
  programs.
- **The corpus and the full suite were not run**: this slice changes no code,
  and main's full suite passed on `66aab7b5`. The mutation tests ran only the
  S3 sample's fixed core, not the corpus: a mutant that survives it (m3) might
  be caught by a corpus case.
- **Coverage limits**: C2 sampled 25 of the 182 allowlisted core arms; S4's
  moved functions were not diffed one by one; the "twice" rows BR-01, BR-02,
  BR-21 and BR-87 were not re-verified in detail; RR-09's fix sketch (the
  Spawn retention fact) was reasoned, not prototyped; RR-13's exact failing
  ceiling fact and RR-15's swallowed error were not localized (`bukc emit mir`
  prints only terminators in CodegenReady form).
- **The cross-model review.** GPT Astra reviewed the same main in parallel
  (`re-review-astra`); this report did not read it, so the two stay
  independent. The coordinator merges them.
- **Line numbers** are on `4a212765` and move with every edit.
- **Process notes.** Two agents broke the scratch rules in small ways: C2
  deleted two of its own new scratch files; C3 left an untracked file
  `tests/borrow-matrix/o3/t.txt` in this slice's worktree. The lead's runner
  also left untracked run directories,
  `roadmap/assessments/borrow-re-review-2026-09-probes-run-1/` and `-run-2/`,
  there, and a generator call from Git Bash whose `F:/` output path was
  mangled wrote the pairwise set of seed 1 into an untracked `F/` directory
  at the worktree root. None of them is committed, and none was deleted (the
  brief forbids deleting); the lead removed one empty directory it had
  created by mistake a moment before.
