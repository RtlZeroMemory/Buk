> **Copied by BORROW-RE-REVIEW-001 (28 September 2026)** from the ignored file `.buk/reviews/scope-spawn-capture-002/HANDOFF.md` of the local worktree `F:/Buk-worktrees/scope-spawn-capture-001` (which may not exist on another machine). The work itself is on the pushed branch `slice/scope-spawn-capture-002` (head `da4dce9b`, `git fetch origin slice/scope-spawn-capture-002`). Local paths below (scratch directories, reviewer probe folders, snapshots) are on the original machine only; the review reports named here were not copied. Resume instructions: [BORROW-FIX-ROUND-001](../../slices/BORROW-FIX-ROUND-001.md#deferred-branches).

# HANDOFF: R2b SCOPE-SPAWN-CAPTURE-002 (deferred to the post-re-review fix round)

The branch is `slice/scope-spawn-capture-002`, WIP commit 02bdd46a on base origin/main 596cb0a0 (R2).
The worktree is F:\Buk-worktrees\scope-spawn-capture-001. The WIP builds (`buk.ps1 build` green).

## Root causes

1. **A closure literal passed as an argument contributes no capture access at the call.**
   - BorrowIssue issues capture loans only for stored closures (`issueStoredLoans`).
   - BorrowAccesses' `MirClosedThunk` arm adds accesses only for Look-captured write tokens.
   - So a literal's Change capture misses a loan that is live ACROSS the call. Example: the Thread Scope
     body `|scope| { values[0] = 5; }` with `span` read after Scope was accepted and exited 6. Plain
     take/change callables, a Take-captured carrier, and a stored-closure loan live across a literal
     behaved the same way.
2. **A structured child's SHARED reservation dies at the body's last access of the place.**
   - The reservation is `reserve false`: a SharedLoan carried by the captured place, in
     StructuredSharedLoans.
   - Its LoanUses were only the later ACCESSES of an overlapping place. A checked element write
     (`values[0] = 5`) is an exclusive loan issue plus a write through a temp, not an access of
     `values`. A second child's Change capture is a reservation, not an access.
   - So the loan was dead at the conflict. A body-local span captured by a child, then a body write:
     accepted, exit 6. Two children, Look then Change on one root: accepted, exit 8. Adding any later
     read of `values` made both SEM202.
3. **(4) Runtime Scope (MirScopeSpawn) needs no join-lived reservation: direct work completes inside
   Spawn.**
   - Sources: std/runtime-async.md:33-36 and the RuntimeScopeDirectNativeTests `conflictingParent`
     theory, which pins a `change value` join helper as accepted with exit 42.
   - BUT reviewer b (r2b-review-b-opus\r2) found an open hole: its Change captures produce NO access at
     the spawn point. `MirBinary(_, MirScopeSpawn, thunk)` is not a call, and `captureDependencies`
     returns [] because the binary's type is not callable.
   - So `let span = values.AsSpan(); scope.Spawn(|| { values[0] = 5; ... }); First(span)` is accepted
     and exits 6.
   - Fix: give MirScopeSpawn the same capture accesses at its point (Look read, Change write, Take
     move) from `captureDependencies` of the thunk.

## Changed so far (commit 02bdd46a)

- `BorrowAccesses.addClosureCaptureAccesses`, called from `addCallAccesses`: for each argument,
  `captureDependencies` gives CapturedPlace(source, mode) and the call point gets a ReadAccess (Look),
  WriteAccess (Change) or MoveAccess (Take). `CopiedCallablePlace` is handled explicitly; its comment
  needs rewording (review b F4: "accessed per its passing mode").
- Structured shared-loan LoanUses: every later access, every later loan issue, and every
  ReservedAt/ActivatedAt of an overlapping place.
  - An earlier variant (a use at every later point) was sound, but it gave 21-27 duplicate SEM202s
    (per-point ConflictingLoans).
- compiler/borrow-solver.md, concurrency paragraph: reservations last until the join; Runtime Scope;
  closure-literal captures at the call. The Runtime Scope sentence must be corrected once the hole in
  item 3 is fixed.
- Corpus, fail:
  - scope-body-change-capture-view-live-after-scope
  - take-closure-change-capture-view-live-after-call
  - change-closure-change-capture-view-live-after-call
  - take-closure-take-captured-carrier-change-capture
  - closure-literal-change-capture-stored-closure-live
  - scope-child-body-view-body-write-no-later-use (two SEM202 at 25:9)
  - scope-two-children-look-then-change-same-root
  - scope-child-view-body-split, rewritten to split through a `change` helper
- Corpus, run:
  - scope-child-body-view-write-after-scope
  - scope-two-children-look-same-root
  - take-closure-change-capture-view-dead-before-call

## Tests run

- **Whole corpus on the WIP semantics:** 1207 of 1210 passed.
  - scope-child-view-body-split failed; it was then rewritten.
  - 2 cases failed for the environment: the machine ran out of memory (paging file, linker not found).
    Rerun green.
- **Focused corpus rerun (47 cases):** green.
- **Borrow smoke set plus RuntimeScope:** 1036/1036.
- **Full borrow matrix:** NOT completed; stopped at the coordinator's request.

## Probes (all under F:\Buk-worktrees\scope-spawn-capture-001-scratch)

- probes-i (R2 and reviewer holes, 21 files):
  - every expected-fail case gives SEM202 at HEAD;
  - scope-child-view-body-read and scope-child-view-write-after-join still crash at run time
    (0xC0000005, the codegen crash assigned to R8).
- probes-j and probes-k (Runtime Scope):
  - the fail probes are accepted by design (direct work);
  - RuntimeConfig.Create(1,4,4,...) makes RuntimeHost.Run fail (exit 0); use (1,8,8,...).
- r2b-review-a-opus55\cases1..11, r2b-review-b-opus\*, r2b-review-c-opus\cases..cases4: reviewer probes.

## Review round (three reviewers, candidate 02bdd46a)

Full reports are in this directory: review-a-rules.md, review-b-code.md and review-c-tests.md.

### Review a: blocked
- **F1 (blocker, wrong code):** when a Look-captured place carries a loan, the reserve (BorrowAccesses
  ~474-481) reserves only the carried loan's place and never the captured variable itself.
  - Body `var span = values.AsSpan(); spawn(|| First(span)); span = other.AsSpan();` is accepted and
    crashes. Probes: cases11/x04, w02.
  - Fix: reserve the captured place too; do the same for Change.
- F2: diagnostic flood.
- F3: 'scope' naming, and the position at the first spawn.
- F4: crashes from two `Handle(take scope.Spawn(...))` calls (codegen/ownership, cases8 h05/h07).

### Review b: blocked
- F1 (blocker): the MirScopeSpawn capture accesses (item 3 above).
- F2: diagnostic flood.
- F3: the "later loan issues" clause is unproven (probe s8).
- F4: CopiedCallablePlace comment.
- F5: the mode mapping is duplicated with R2's rule (S2 merges it).
- F6: naming.
- F7: missing cells.

### Review c: clear, with majors
- F1: diagnostic flood; restore the direct split case with ONE diagnostic.
- F2: add fail cases c03 (Take move while a span is live; base ran and exited 82), c05/c08, c16,
  s03, s04 and s18 (cases/cases2).
- F3: position and naming.
- F4: per-variable granularity newly rejects the field-disjoint programs c07/s09/s12, consistent
  with callables.md; pin it and add a doc sentence.
- F5: pre-existing ICE "HIR026 invalid call signature" for `Wrap(take f: func take()): func take()`
  (cases2/c15).

## Remaining steps

1. Fix review a F1: reserve the captured place as well as the carried loan's place, for Look and for
   Change.
2. Fix review b F1: give MirScopeSpawn capture accesses at the spawn point (same walker).
3. Stop the duplicate diagnostics:
   - dedupe `(loan, point)` LoanUses;
   - consider reporting one ConflictingLoans per structured shared loan;
   - restore the original direct-split case (origin/main version) with one SEM202;
   - drop the duplicate expect-error line from scope-child-body-view-body-write-no-later-use if the
     dedupe removes it.
4. Re-check whether the "later loan issues" clause is needed (review b F3). If accesses already cover
   checked writes and views, drop it; that also reduces the flood.
5. Add review c's cases: c03, c05, c08, c16, s03, s04, s18, a Runtime Scope fail case, and a pinned
   field-granularity case.
6. Run the build, the new cases, the whole corpus once, the smoke set once and the full borrow matrix.
   Then land "R2b SCOPE-SPAWN-CAPTURE-002 ..." by fast-forward.
7. Coordinate with S2 (BORROW-OWNERS-002), which owns addArgumentAccesses, BorrowArguments and
   ArgumentAuthority. R2's rejectCarriedArgumentLoans clause may be subsumed by the call-site
   accesses; S2 decides.
8. Out of scope (other owners):
   - the child crash with an outer span (R8);
   - the 'scope' naming of Scope-body diagnostics;
   - the HIR026 ICE;
   - the Handle(take scope.Spawn) crashes.
