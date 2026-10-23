# CLOSEOUT-C design: token-referent retention precision (BP-R167, BP-R173, BP-R176)

Worktree `F:/Buk-worktrees/borrow-closeout-c-001`, branch `slice/borrow-closeout-c-001`. Owners touched:
`BorrowIssue.writeTokenRetentions` (caller retention into token referents), `BorrowCalls.retainingCalls`
(threads the applied access summary; consumers in BorrowIssue/BorrowRecovery only destructure one more
element), `BorrowForwarding.tokenStore`/`incomingDependencies` (callee admission, row 3 only).

## Rows 1 and 2: the callee write fact (q4, q5, r4; r3b)
- Rule: a write-token argument whose callee cannot write through it keeps nothing in its referent.
  "Cannot write" = the call's applied access summary (`appliedAccessSummary`) exists and has no access
  of kind Change/Take/Invalidate/Retain on the token parameter's root (any path).
- Why sound: the summary is the Verified body summary or an Explicit ceiling the body (or, for slots
  and callable types, every implementation) must refine. Its producer (MirSummaryScheduler
  `witnessedAccesses`) records any write, Take or invalidation through a Look token, every Look pass
  or capture of it (`passKind`: a Look token pass is a Change), deferred-thunk captures, local copies
  of the token (`aliases`) and callable calls' contract accesses as a Change of the token's root.
  No store can reach the referent without one of those. BorrowAccesses already relies on the same
  fact for access conflicts (a Look-only summary is a ReadAccess of the lent token).
- Fail closed: no summary (foreign, runtime-link, a slot or callable type without a stated summary,
  a container mutator) or a closure's captured token (environment retention) keeps the old rule.
- Facts: no new fact; the access summary already crosses `.bki` (projected, authenticated). So the
  source-free pair needs no projection change: matrix dir pair (lib exports the unwritten-token callee
  and the writing twin), run in source-path and published-artifact modes.
- r3b closes by the same fact (Peek2 never writes `a`). A variant whose callee does move an element
  out of the scratch-buffered span into `a` stays rejected: BP-R82's per-allocation "own buffer only"
  fact is not implementable soundly from region-named loans (BP-R82 argument), and is not needed by
  the row's program. Pinned as the precision limit with its unsafe twin.
- Limit kept: a Look pass of the token to a callee that only reads (`Count(slot)`) is still a Change
  in the caller's own summary (summary transitivity is PP-05), so that wrapper stays rejected.
- Twins that must stay rejected: token-scratch-allocator, token-look-claim, token-two-token-swap,
  direct Replace, a write through a let copy, a deferred write, a two-level Look pass (h1-h9 probes).

## BP-R176 (found while hunting): a token-holding literal aggregate source (main miscompile)
- `K(slot, take Pair { T: w2, L: take scratchList })` with K moving `p.L` into `slot`: accepted on
  main and FINAL-INT, oracle poison read. The caller kept only ReferentBacking of a token-holding
  input (forwarded from its place; a literal has none) and never its non-token parts' backing.
- Fix: `keeps` returns a list; a token-holding aggregate (not itself a token) also keeps
  AllocationBacking from its value when it can hold backing. Named aggregates were already covered
  (ReferentBacking forwards from every carrier of the place; the let-bound twin was SEM329).

## Row 3: tokens held inside Take aggregates (i3, the BP-R85/89-92 "-outer" twins)
- Callee: a store through a token at a plain product path P (struct/tuple fields only, the only
  token prefix, no nested token, BP-R92 holders excluded) of a Take parameter whose P (or a prefix)
  the body never rebinds (no store at or above P, no Change/Take pass or capture of a prefix) is
  `CallerRetained`, like a top-level token. Sources read through such a held token are covered.
- Caller: `writeTokenRetentions` adds, for every Take argument, its held tokens at plain paths as
  targets (named through the argument place or the literal's field operand; unnamed: rejected
  with a located diagnostic, never MIR061), keeping every other input (as above) and the holder's
  own other leaves (non-token leaves by `keeps`, sibling tokens by ReferentBacking).
- Nested-token shapes (z1, z2, z4: a token whose referent holds tokens) stay fail-closed under
  BP-R92; re-admitting them needs retention into a referent of a referent, decided after row 3.
- Unsafe twins that must stay rejected: every C33 `scratch-claim-container-token-aggregate-*`
  scratch pin (i1, j1, j2, n1, n3, n4, n5, x8, x11, z6) and the rebinding probes (r1, r2).

## Evidence
Focused corpus/matrix selections in both modes; native + oracle builds of every valid twin
(BP-R139); source-free pairs in both library modes; heavy corpus under shadow-assert; full matrix
snapshot compare (BP-R157); `check`; census rows closed by
`roadmap/assessments/borrow-closeout-001/closeout-c-census.py`.
