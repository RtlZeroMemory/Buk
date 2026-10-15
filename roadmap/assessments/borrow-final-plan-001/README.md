# Deep audit assessment — the borrow checker at `2d5e2a3b`

Dated audit, 13 October 2026. Baseline `origin/main`
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20` (PERF-IDENTITY-001, PR77).
PERF-PARALLEL-001 had not landed. Method: eleven read-only audit surfaces
opening every cited body, then six independent skeptic roles with executed
probes. Verdicts live in the [Claims Register](claims-register.md); claim IDs
below refer to it. This assessment audits the code at the baseline; it is not
a qualification and claims no new support.

## Architecture and owner map

One chain owns borrow checking (C01). HIR produces no body-derived borrow
contract (`HirRelations.fs:7-10`, decision BA6). Per function,
`MirBorrow.deriveBoundaryLoans` (`MirBorrow.fs:345-410`) runs:
`BorrowRecovery`/`BorrowAffine` fact preparation → `BorrowIssue.collectLoans`
(loans) → `BorrowForwarding.forwardLoans` (re-issue through carriers) →
`BorrowExports.verifyBoundaryExports` (read-only authentication of exits and
declared contracts) → `BorrowTokenReach` → `BorrowSolve.solveAccesses`, which
freezes exactly one `Relations.RelationInput` and calls `Relations.solve`
once (`BorrowSolve.fs:114,387-431`). Creators are separated: places/affine
(`BorrowPlaces`, `BorrowAffine`), loans (`BorrowIssue`), accesses/kills
(`BorrowAccesses` — "the solver can only see what this module generates"),
shared claims (`BorrowSolve.collectSharedClaims`), boundary contracts
(`MirSummaryScheduler` + `MirRelationInference`, SCC least fixed points).
No loan fact crosses to LLVM; the verdict is a MIR-admission input, and after
SemanticGeneric, Production trusts admitted transforms (VC1, C23).

`OriginId` is degenerate (always the `LoanId`, e.g. `BorrowIssue.fs:1027`);
nothing groups by origin in production. Unknown places, indices and overlaps
fail closed (`BorrowPlaces.fs:276-282`; `Relations.fs:401`).

## The solver, as the code computes it

Liveness is NLL: `forward(issue) ∩ backward(uses) − kills` over CFG points
(`Relations.fs:676-678`). Reservations are forward-reach two-phase loans
(`:693-749`); shared strong claims are a must-analysis intersected at joins
(`:872-930`); crossing/suspension demands are checked against type facts and
a resume policy (`:985-1023`). Admission caps points/edges/facts and a
`charge` work fuse throws `BND001` (`:416-479`, C08). The loan-pair loop is
O(L²·W) with charge by popcount — inexact but jointly bounded (C09); solver
work is invisible to `mirWork` (C10).

Raw-contract probes executed a duplicate-id crash (C04, unreachable through
the current producer), write-through authorization without an authority-
liveness term (C05, production reach unresolved), and two undocumented
conventions that production in fact honours (C06, C07). The
large backing/region/generation/mark subsystem (`Relations.fs:1205-1422`)
and `DisjointPlaces` are production-dead — hard-wired empty at the only
production solve (C02, C03). They are exercised only by raw unit tests. Any
reader who assumes generation invalidation is load-bearing will be wrong;
scratch's end is guarded by scope-end/move accesses instead.

## Places, disjointness, boundaries

Fixed-array element places and affine/range proofs exist and fail closed;
span element disjointness is never place-proven, only partition-proven
(`BorrowCalls.fs:423`). `GetDisjointMut` separation is loan-pair based: all K
children carry the parent place plus an O(K²) `DisjointLoans` clique
(`BorrowIssue.fs:1190-1200`), and its one runtime enforcement point is the
canonical Std wrapper's value checks (`lib/Std.Kernel/src/kernel.buk:50-81`)
— the LLVM emitter branches to success unconditionally once the canonical
form is admitted. Declared `Disjoint` is authenticated per return when a
body exists (MIR061); source-free, it is producer-trusted by documented
design (C22).

Boundary summaries are canonical defaults and may-join least fixed points,
not principal summaries: refinement requires equal atom count and same shape
(C12). Flow-insensitive origin joins, refined per return only when recovery
succeeds, are the precision ceiling behind several verified false
rejections. Mixed authority on one opaque public path is a designed
Unsupported (SEM410), not a bug (C13).

## Exits and hard interactions

Sound today: panic/failure CFG edges with planned defer/`use` unwind points,
return/fail export authentication, scratch-holder exit rejection,
structured-child reservations, stored-closure capture loans. Audited fears
that did not survive: the shared-claim wrong-backing false accept (C19,
refuted — no backing-only Shared view form exists) and the
cancellation-write race as constructed (C20, pre-rejected at the call).
Real residuals: claim identity is per-local last-store-wins
(`BorrowSolve.fs:250-337`); the resume policy is a hardcoded same-thread
constant whose safety rests on a Std worker cap the compiler never reads
(C21); cancellation executions have no borrow points (uniformity gap);
field-carrier reassignment has no kill and rests on reaching-definition
recovery (`BorrowAccesses.fs:1841-1891,530-543`); pending-Operation
containment (BA15) is unenforced but latent on the value model — no
genuinely pending Operation is constructible (K4).

## Verifier and trust base

Trust is conveyed by opaque wrapper types plus two per-user/per-process
cryptographic envelopes; there is no publisher root (C23). Production
verifies SemanticGeneric and trusts later transforms; Paranoid re-verifies;
Shadow records. S3 runs `shadow-assert`, so Production/Paranoid divergence
is a suite property, not a per-compilation guarantee. HIR summary checkers
are handwritten mirrors of their producer; projection encode/decode is one
codec. Exactly trusted code: the three admission owners (HIR, MIR,
projection), Production's post-SemanticGeneric transforms, the authority
roots (`FfiBindgen` DPAPI/HMAC, the ephemeral RSA host key, the library
cache `reseal` path), and the platform. Hostile code inside the compiler
process is outside the threat model (tests themselves extract private
payloads by reflection). Source-free parity is demonstrated per feature
(~64 `.bki`-only native cases with source deletion); no whole-corpus
source-vs-source-free diagnostic parity oracle exists.

## Diagnostics and explainability

Witnesses degrade at every hop: `BorrowConflict` drops loan identity and all
but the first carrier; rendering names only the place root (no field path);
every unwitnessed conflict in a function is suppressed once the function has
any witnessed conflict (`BorrowSolve.fs:236`, `when conflicts.Count = 0`); reservation conflicts may surface only as the
coarse MIR061 string. Ordering is source-keyed and deterministic modulo
solver tie order. No borrow diagnostic carries a machine-applicable fix;
the service DTO drops the related-span labels the CLI JSON keeps; `explain
borrow` sees Borrows only (C24). Two advice defects were executed: SEM354's
prescribed repair does not repair its own corpus case (C25), and SEM202's
note silently chooses one of two compiling semantics (C26). SEM349 omits
the later-use span its repair must move.

## Performance state (audit baseline only)

Recorded at other commits and not re-measured here: PERF-VERIFY-001 chained
8000 = 12.4s vs ≤3s target (`measured-short`); PERF-IDENTITY-001 chained
8000 7.449s, chained-generic-8000 `BND001`-class failures; the queued
RELATION-BUDGET-CAPACITY-001 reports ~92s to refusal on chained-generic
4000. Code-derived: per-loan BFS liveness, O(L²·W) pairs, O(A·L) accesses,
quadratic diagnostic tails (`BorrowSolve.fs:152,172`), whole-pipeline
re-solve per verification demand with failing functions never cached, and a
duplicate explain route that re-materializes and re-solves. Which phase
owns the 92s is unresolved (C11); one maximal single solve measured <1s.
All performance numbers in this assessment must be refreshed after
PERF-PARALLEL-001 lands (BORROW-BASELINE-001).

## Tests and qualification state

Recomputed at HEAD: 4,885 corpus cases (1,084 borrow-named: 576 run /
508 fail / 0 check); borrow-matrix store 3,151 `.buk` files (3,076 cases) with 10 live
known-failure marks (9 false-rejection, 1 wrong-diagnostic, 0 wrong-code);
83 raw solver tests; 64 `.bki`-only native cases; three independent oracle
styles (hand headers, the matrix verdict model, direct IR construction) —
the strongest structural property found. Gaps: verdict oracles are
exit/stdout only (no sanitizer anywhere; the documented H-08 early-free
shape passes); DenseParity's seeded inputs empty 17 solver fields; the
matrix tooling permits `wrong-code` known-failure marks that no automated
rule forbids (unused at HEAD) (C27); pending-Abandon, stable escaping
closures, generator boundaries, Linux native, compiler mutation testing and
any scheduled broad matrix run are empty cells. BORROW-QUALIFICATION-001's
dated evidence (no single green full suite, no authentic S3) stands as
history; its frozen residual count (41) overstates the live store (10).
MEMORY-SAFETY-003's code is on main with no authentic S3 receipt of its own
(C29).

## Specification drift (both directions)

Code ahead of text: callable identity is the completed EL1 reading while
`borrowing.md:152-153` still says spelling-based; BA13 is implemented but
logged queued and unstated in language docs (C18); five BP-* rules are
implemented and mentioned in no language doc. Text ahead of code: BA11
ratified but unimplemented and slice-less (C17); BA15 ratified but
pin-only; Arena/Pool, quoted closures, Clone-backing, ExclusivePartition
publication, SIMD operations and Select N-Any are written in present tense
without shipped owners. `borrowing.md:51-55` "finished solver" wording
overclaims path sensitivity (C28). The EDGE-RECLAIM ledger leak row is
stale (C30).

## Top findings, ordered

1. The audit's red teams reproduced no production accepted-unsound program.
   One queued stub the audit missed is a suspected one (C33, added at review
   consolidation): its scratch escape already violates the contract and must
   be fixed; oracle execution records runtime evidence, not permission to defer.
   The raw-contract defects (C04, C05), whose production reach is refuted or
   unresolved, are fixed as contract hardening.
2. A whole solver subsystem is dead weight that misleads readers (C02, C03).
3. Budgets crash (session routes) or exit 2 unlocated (build) instead of
   diagnosing the user (C08); solver cost is unmetered (C10).
4. Verified false rejections are individually small and already owned
   (C14, C15, C17); the structural ceiling is boundary summaries (C12).
5. Diagnostics lose the facts an agent needs, and two pieces of advice are
   wrong or semantics-selecting (C24–C26).
6. Test gates cannot see an early free, 17 solver fields, or a future
   wrong-code mark (C27) — oracles must precede riskier solver change.
7. Thirteen queued stubs end borrow or ownership programs in internal errors
   (C34, added at review consolidation); the accepted plan makes "no internal
   errors" an exit gate.

## Consolidation addendum (13 October 2026)

The Claude, GPT Astra and Codex reviews of PR 79 were consolidated into the
[accepted plan](../../borrow-final-plan.md) (§9 there maps every finding).
Corrections to this assessment:

- **C22 and FN7.** The proposed consumer-side `Disjoint` place check would refuse
  valid same-parent partitions. SplitBoth publishes both results from the same
  `holder` with `disjoint(result.Left, result.Right)` (GPT Astra, P1; the
  existing field-sensitive overlap test passes). Producer trust stays.
- **C33 and C34** record lane-C stubs the audit surfaces did not open. One is a
  suspected accepted-unsound row (SCRATCH-CLAIM-CONTAINER-ESCAPE-001), and
  thirteen are internal-error rows. The proposal's disposition matrix omitted
  most of them.
- **Line drift**, verified by an independent read-back of every citation:
  - the C05 emit is `BorrowAccesses.fs:1891`;
  - `semanticFix` is `SemanticServices.fs:51-53`;
  - the SEM354 note is `src/Buk.Compiler/MirSourceDiagnostics.fs:141-147`;
  - C21's alternative policy is constructed by one raw test
    (`BorrowRelationTests.fs:2674`), never in `src/`.
- **FN4 nuance.** `GenerationBoundLoan`'s one dedicated conflict is with
  `ResetAccess`, which no current producer mints. The deletion is unaffected.
- **Probes.** The raw solver probes (C04, C05, C06/C07, C09) are now a runnable
  script in [probes.md](probes.md). They were re-executed on the PR head
  `052b3e1d` with outputs identical to the audit's.
