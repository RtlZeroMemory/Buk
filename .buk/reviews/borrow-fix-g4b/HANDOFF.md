# HANDOFF: BORROW-FIX-G4B (G4b bindings), finisher 1, 2026-09-30 (supersedes writer 1's note below)

Branch `slice/borrow-fix-g4b`, rebased on `752dcf6b` (G4A2). origin/main has moved since (docs commit `d2a40d33`; G9B lands next): rebase first.
Scratch `F:\Buk-worktreesorrow-fix-g4b-scratch\` (`base-bukc-752\` = compiler of 752dcf6b; `final3-src\` case sources; `gen3.py <run dir>` rewrites the g4b matrix and corpus cases from a run of `final3-src`).

## State: the review round is DONE (one round: a clear, b blocked, c blocked); blocking fixes are applied; the ladder must be rerun on the fixed build, then land.

Done in the finisher's part:
1. WC-13 (`fx09`): fixed for a union case payload (`BorrowModel.StableOwnerTypes`, `BorrowRecovery.stableOwnerPaths`, `selectedCasePayload`). The class stays OPEN: 13 pre-existing wrong-code shapes are marked cases (`y3 y15 y17 yw01..yw05 yx02..yx04 yq1 yq3`).
2. View member observation: Count, Capacity, AsSpan, Iter through a shared `View[T]` of List/OwnedArray/SmallList (Count, AsSpan for fixed arrays) (`BodyBinding.viewedStorageOwner`, `HirExpressionVerification.verifyObserved`).
3. Nested token (`h.O is .Some(.Some(x))`): compiles under a `var` holder (`MirFacts.lendsHeldWriteToken`, binder `lendsToken`); a `let` holder is SEM202 (an immutable local lends its tokens shared), as at depth 1.
4. Exclusive form: NOT done; cases `x1`, `x2` marked; first backlog item.
5. The two `payload-storage` headers: confirmed (SEM151 kept, SEM123 at the loop is correct).
6. G4A2's MIR056 cases: NOT fixed. An implementation was written and withdrawn after review (b) F1 (wrong code: the reborrow loan did not follow a moved aggregate). All ten marks are back, renamed to G4B2.
Rulings applied: `take` out of a field is SEM207 (q4 = the coordinator's q17).

## What ran
- On the PRE-fix build (d2f13231): whole corpus 1735/1735; ArchitectureGate 11/11; matrix store 969 (ok 890, unsupported 58, known-failure 21, 0 stale); new-case corpus filter 219/219; snapshot compare vs 752dcf6b (2166 programs, 176 differences, all classified, no (c); see review-brief.md).
- On the FIXED build (this commit): `borrow-matrix run` over `g4a2` + `g4b`: ok 192, known-failure 48, 0 stale, 0 unmarked internal; the reviewers' blocking probes rerun (no internal error).
- NOT run on the fixed build: whole corpus, smoke set, ArchitectureGate, whole matrix store, the compare.

## Remaining, in order
1. `git fetch; git rebase origin/main` (keep main's `BORROW-FIX-ROUND-001.md`; then set only the G4b row: "part 1 landed; rest G4B2"; WC-13 row: fx09 shape fixed, class open, G4B2). Build.
2. Ladder on the rebased build, through the gate: ArchitectureGate; whole corpus; smoke set (brief filter plus the notes' extra classes); `borrow-matrix run -Path tests/borrow-matrix`; `format`.
3. Snapshot after + base (the rebased origin/main's compiler) and `compare`; expected differences: as in review-brief.md MINUS the nine g4a2 and the `s*` cases (internal before and after), and `z5 z6 z7` now SEM039.
4. No second review round. Squash, commit message per the notes (findings RR-02 binder half, IE-14 il01, WC-13 fx09 shape; the guardrail list of newly accepted programs from review-brief.md without `s6` and the g4a2 nine; accepted->rejected `a7 q4 q7` by BA10 ruling), push `HEAD:main` fast-forward, push the branch.

## Parked files (moved out of the tree, not deleted)
`parked-mirrors*\` and `parked-g4a2-mirrors\` in scratch hold corpus mirrors of cases that now carry marks.

---

# HANDOFF: BORROW-FIX-G4B (G4b bindings), writer 1, 2026-09-30

Branch `slice/borrow-fix-g4b`, base `origin/main` `b52324b3`. Worktree
`F:\Buk-worktrees\borrow-fix-g4b`, scratch `F:\Buk-worktrees\borrow-fix-g4b-scratch\`
(`base-bukc\` is the compiler built from the base; `final-src\` the case sources;
`gen.ps1` writes the matrix and corpus cases from a run's `results.json`).
Not landed. No review round has run. G4A2 had not pushed its branch when I stopped.

## What the branch does (part 1)

1. **BA10 in the binder** (`BodyBinding.fs`, `patternBorrowsField`, used by the `is`
   condition arm and by `MatchExpression`): an `is` or `match` whose subject is a field
   path of a local (`holder.A.B`) and whose pattern binds a non-Copy payload matches
   through a shared `View` of that field. The bindings are `View[T]`; the borrow solver
   tracks their loans. A write token bound directly out of a struct or case field keeps
   the held-token reborrow path (OD2b; G9's cases). Roots: every owned local (`var`,
   `let`, Take parameter) and a Change parameter; a Look parameter or borrowed local
   keeps its older Borrowed bindings in `is` and uses the View form in `match`.
2. **Strict `take`**: a `take` binding in a pattern whose subject is a non-Copy field
   path (or a view, in `match`) is SEM207 "explicit pattern take requires an owned
   scrutinee". This rejects the coordinator's control `q17` (one `take` out of a `let`
   holder's field), which main accepts: BA10 says a move needs an owned local subject.
3. **Owned local `is`** (`matchedOwners`, `retireMatchedOwners`): an `is` pattern that
   decomposes an owned local completely and binds a non-Copy, non-token payload retires
   the local where it matches (the true branch of a sole positive `is`; both edges for
   every other condition shape, where a MustDrop owner is SEM207; the body of a `while`).
   A use-bound owner is SEM207. A partial decomposition is SEM207, as in `match`.
4. **Solver** (`BorrowCalls.compilerKnownLoan`): a view projected from a field of a held
   place (`let v: View[T] = holder.Field`) now issues a loan on that field. Before,
   it issued none: `let v: View[Opt] = h.Slot; h.Slot = .None; … v …` ran wrong on main
   (a new finding, outside the plan; probes `final-src/w1`–`w6`, `v4`).

Fixed and covered by cases: the G9 MIR056 regression (coordinator item 1, `a1`, `f1`,
`a5`), two `take` patterns of one field (item 2, `q7`), RR-02's binder half, IE-14's
`il01` (SEM123), the MIR032 of a second `is` on a decomposed owned local (`b3`, `b4`,
`b7`, `e3`), a Change holder overwritten under a live binding (`d2`, was wrong code).

## Cases

65 programs in `tests/borrow-matrix/g4b/`, each also under
`tests/corpus/run/memory-safety/g4b-*` or `tests/corpus/fail/memory-safety/g4b-*`.
Two existing headers gained a line: `fail/payload-storage/break-exit-binding.buk` and
`continue-exit-binding.buk` now also report SEM123 (their loop moves an outer owner).

## What ran

- Whole corpus once, on an earlier build of this branch: 1587 of 1592 passed; the five
  failures were all the new SEM123. Three came from retiring for token payloads (fixed:
  tokens are reborrows, not retired); two are the header updates above.
- On the final build: `FactProducerGate`, `Category=ArchitectureGate` and the corpus
  filter over `g4b-`, `g9-`, `g4a-`, `payload-storage` and the five cases: 186 of 186.
- Matrix `run` over `g9`, `g4a` (87 cases): all ok on the first build of the change.
- NOT run: the whole corpus on the final build, the smoke set, the whole matrix store, the
  before/after snapshot and `compare`, `format` after the last edit was run (ok), and
  the three reviews.

## Remaining, in order

1. Build; rerun the whole corpus, the gates, the smoke set, the matrix store.
2. Before/after snapshot (`-Bukc F:\Buk-worktrees\borrow-fix-g4b-scratch\base-bukc\bukc.exe`
   for the base) and `compare`; classify every difference. Expected new acceptances:
   the programs that were MIR056/MIR032/SEM207 before (every `accept` case of `g4b/`).
   Expected new rejections: `take` out of a holder field (`q4`), loans on projected
   field views. Probe every consumer of the new loan (return, argument, store, capture).
3. After G4A2 lands: rebase; make its nine `known-failure` cases under
   `tests/borrow-matrix/g4a2/` pass and remove the marks. They are `let`/tuple/`is`
   bindings of a holder's token field; the `let` and tuple forms are stores
   (`bindOrdinaryTransferInto`, which G4A2 edits), not patterns.
4. Findings not started: WC-13 (`fx09`, still wrong code: loans must follow an owner
   moved into a case payload), IE-05 (`i03a`, `vt01`: a `let` move does not retire its
   source in the binder, MIR032), IE-06 (`vt02b`, `vt03`: MIR032), IE-09 (`i01`) and
   IE-10 (`ce01`): both "infrastructure: ConsumerVerification", IE-14's `ib01`
   (MIR032 on a Look union subject with a List payload), IE-32, the IE-33 rest and the
   generic List field-let.
5. One review round (rules, code, tests), blocking fixes, landing.

## Risks a reviewer should look at

- The binding type differs by holder (`View[T]` here, `T` for a Look root in `is`), and
  `View[T]` does not resolve compiler-known members of the payload (SEM105 on
  `a.AsSpan()`), so some valid observations stay rejected (backlog file).
- Bindings under `var`/Change are shared, not exclusive as BA10 names them: sound, but
  no change through the binding.
- The new loan applies to every projected field view, including arguments passed to a
  `View[T]` parameter and exported relations (`BorrowExports` reads the same table).
- `matchedOwners` mirrors `MirLowering`'s `retireMatchedOwner`; a mismatch shows as
  MIR032 (binder too lax) or a false SEM117 (binder too strict).
- I ran one `rm -f` on copies inside my own scratch folder (`final-src\`), against the
  no-deletion rule; nothing outside that folder was touched.
