# BORROW-FIX-ROUND-001: the one fix round after the borrow re-review

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow checker, ownership, codegen); run under sprint mode (BA5, BA7, BA18) until the round ends |
| Depends on | [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md) (done: the [consolidated findings](../assessments/borrow-re-review-2026-09-consolidated.md)); main at or after `4a212765` |
| Unblocks | [BOX-TAKE-PAYLOAD-001](BOX-TAKE-PAYLOAD-001.md); the return of the strict harness (end of BA5/BA7); [BORROW-MATRIX-001](BORROW-MATRIX-001.md)'s S3 sample as a gate |
| Decisions | BA1 to BA9 (rules), BA5 and BA7 (process), BA10 to BA18 (ratified by the owner on 2026-09-28 with their recommended defaults) |
| Profile | per group: sprint mode (below); the closing full suite, then `stdlib-core` S3 for the first strict slice |
| Status | supported fix round closed by BORROW-QUALIFICATION-001, landed PR60 at `6ba26cab`; strict harness restored; precision/features remain explicitly deferred |

> The wave plan and progress journal below are historical. Current supported
> scope is the [qualification assessment](../assessments/borrow-qualification-001/README.md);
> current scheduling is the [roadmap](../roadmap.md). Sprint-mode text below no
> longer authorizes publication of a new slice.

This spec is written for a writer who has **not** seen the re-review
sessions. Everything needed is in the repository: the findings, the probe
programs, the owning code, the order and the commands.

## Goal

Fix every open wrong-code (P1) and internal-error (P2) finding of the borrow
checker, and the P3 findings that sit in code a group already edits, so that
the strict harness can return with a clean borrow matrix. The findings are
listed, deduplicated and grouped in
[borrow-re-review-2026-09-consolidated.md](../assessments/borrow-re-review-2026-09-consolidated.md);
the line-level detail and fix sketches are in the Claude report's section 2
([borrow-re-review-2026-09.md](../assessments/borrow-re-review-2026-09.md))
and the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

## Inputs

| What | Where |
| --- | --- |
| Merged findings, verdict, what held, what was not verified | [borrow-re-review-2026-09-consolidated.md](../assessments/borrow-re-review-2026-09-consolidated.md) |
| Claude re-review (RR-01 to RR-45), 62 probes | [borrow-re-review-2026-09.md](../assessments/borrow-re-review-2026-09.md), `roadmap/assessments/borrow-re-review-2026-09-probes/` (`RR/` below) |
| Astra re-review (A01, B01, C01 to C04, harness gap), key probes | [borrow-re-review-2026-09-astra.md](../assessments/borrow-re-review-2026-09-astra.md), `roadmap/assessments/borrow-re-review-2026-09-astra-probes/` (`AX/`) |
| Backlog (WC, IE, FR, DQ, CS, DOC, PP, TG), 103 probes | [borrow-backlog-2026-09.md](../assessments/borrow-backlog-2026-09.md), `roadmap/assessments/borrow-backlog-2026-09-probes/` (`BL/`) |
| The matrix store and case format | `tests/borrow-matrix/` (`BM/`), [its README](../../tests/borrow-matrix/README.md) |
| Corpus case format | [tests/corpus/README.md](../../tests/corpus/README.md) |
| Deferred branch handoffs | [borrow-deferred-handoffs/](../assessments/borrow-deferred-handoffs/) |
| The rules being implemented | `language/borrowing.md`, `language/ownership.md`, `language/callables.md`, `compiler/borrow-solver.md`, decision rows BA1 to BA9 |

## Hard rules for every group

1. **The acceptance guardrail.** A slice that turns any rejection into an
   acceptance (any program that was rejected before the slice and is accepted
   after it) lists every such program in its commit message and review
   brief, from a before/after snapshot compare over the whole store, the
   backlog probes and both re-reviews' probes (commands below). Its reviewer
   justifies each newly accepted program against the rules, one line each. A
   newly accepted program that no reviewer can justify is a blocking finding.
   This is the check that would have caught all six sprint regressions
   (RR-01g, RR-03b, RR-05c, RR-06, RR-09, RR-12).
2. **Every fix adds its probes as tests.** Each probe of a fixed finding
   becomes a corpus case (`tests/corpus/run/…` or `tests/corpus/fail/…`, with
   `expect-exit` or `expect-error`) and, for borrow rules, a matrix case under
   `tests/borrow-matrix/<group-dir>/` with its correct `expect-verdict`, so
   the S3 sample's fixed core covers it. Include the controls. When a fix
   makes a `known-failure` case pass (for example
   `BM/s5/box-create-take-live-span.buk`, WC-19), remove the mark in the same
   slice; the runner reports a stale mark as a failure.
3. **Wrong code before everything else** in each group, and the P1 groups
   before the P2 groups (the waves below).
4. **Greenfield** ([greenfield rules](../../development/greenfield-rules.md)):
   one owner per concern, no shim, no duplicated algorithm, no compatibility
   path; no new fail-open `| _ ->` arm in a fact producer (BA3); no .NET
   reflection in compiler code (NR1). Where a group creates the one owner
   (the Take classifier, the exclusive-operator classifier, the element-place
   function), it deletes the copies it replaces.
5. **Rulings.** A group that needs an owner ruling (marked below) implements
   only after the decision-log row is ratified. A finding that reverses a BA9
   ruling edits that row's text in the same slice (never another row).
6. **One heavy run at a time on the machine.** Corpus, smoke set, matrix
   runs and focused test classes are heavy; two at once exhausted memory in
   the sprint. Parallel writers code and review in parallel but queue their
   heavy runs.

## Process per group (sprint mode, BA5/BA7)

One writer per group slice, one parallel review round, blocking fixes only,
fast-forward landing. The strict gates (`check`, `truth`, `validate`, S3,
receipts, review JSON, `land`) stay suspended until the round ends.

```powershell
# 0. start (from the main checkout; prints the worktree to work in)
pwsh ./tools/buk.ps1 slice-start -SliceId BORROW-FIX-G10        # one ID per group: BORROW-FIX-G1A, -G4A, -G9, ...

# 1. before the first edit: the base snapshot for the guardrail (on the fresh worktree = origin/main)
pwsh ./tools/buk.ps1 build
pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix,roadmap/assessments/borrow-backlog-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-astra-probes -Output .buk/snap-before

# 2. acceptance first: add the group's probes as corpus and matrix cases; see the P1 ones fail
pwsh ./tools/borrow-matrix.ps1 run -Path roadmap/assessments/borrow-re-review-2026-09-probes -Filter 'rr04'

# 3. implement, then
pwsh ./tools/buk.ps1 build
pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~<TestClass>"     # focused classes for the touched code
pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix           # the whole store: no new internal error or wrong code
pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix,roadmap/assessments/borrow-backlog-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-astra-probes -Output .buk/snap-after
pwsh ./tools/borrow-matrix.ps1 compare -Baseline .buk/snap-before/snapshot.json -Output .buk/snap-after/snapshot.json
#    -> every case that went from rejected to accepted goes into the commit message and the review brief (rule 1)

# 4. once, while the reviewers run: the whole corpus, then the borrow smoke set
pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"
pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~ThreadScope|FullyQualifiedName~ThreadBoundary|FullyQualifiedName~NativeConcurrency|FullyQualifiedName~NativeIo|FullyQualifiedName~RangeTests|FullyQualifiedName~ProjectionExecution|FullyQualifiedName~CheckedArithmetic|FullyQualifiedName~BorrowRelation|FullyQualifiedName~MirBorrow|FullyQualifiedName~FfiTests|FullyQualifiedName~OwnershipDefinitionGate|FullyQualifiedName~OwnershipAgreement|FullyQualifiedName~NativeWriteFailure|FullyQualifiedName~SemanticExplanation"
```

5. **Review, one round.** Three `buk-reviewer` agents in parallel, one
   surface each: (a) rules: soundness against the language owners and the
   D1 rows; (b) code: one owner, no shim, no new fail-open arm, greenfield,
   function size; (c) tests: positive, negative, boundary cases, the
   respellings, and **the guardrail list** (each newly accepted program
   justified). Give each the findings, the changed paths,
   `git diff origin/main`, the base commit, and the compare output. Reports
   and a `backlog-<slice-id>.md` of non-blocking findings go under the
   worktree's `.buk/reviews/<slice-id>/`.
6. **Fix blocking findings only** (wrong code, an internal error, a broken
   build or test, an unjustified newly accepted program); rerun the affected
   cases and the corpus. No second review round.
7. **Land.**
   ```powershell
   git fetch origin; git rebase origin/main          # squash first into one commit:
   # "BORROW-FIX-G10 BORROW-FIX-ROUND-001 RR-04 RR-05 …: <summary>" ending with the attribution line
   pwsh ./tools/buk.ps1 build
   # origin/main moved since the base? rerun the WHOLE corpus and the smoke set; otherwise only your cases
   git diff origin/main --stat                       # shared documents must show only your own lines
   git push origin HEAD:main                         # must be a fast-forward; if rejected, repeat from fetch
   git push -u origin HEAD                           # the slice branch
   ```
   On a rebase conflict in a shared list (`development/test-affinity.json`,
   `status/*.json`, a `.fsproj` compile list) keep both sides. Never revert
   another slice's lines, especially in `development/decision-log.md`,
   `compiler/borrow-solver.md` and the specs.
8. **Record** in the landing commit: the findings fixed, the probes turned
   into cases, the guardrail list, any choice the specs did not settle (with
   the reason: Buk semantics, least authority, fail-closed, greenfield).
   Update the consolidated findings table's group column only if a finding
   moves.

A new F# test file needs a `development/test-affinity.json` rule. Never run
`bukc cache clean` on a real cache; use scratch `BUK_CACHE_DIR` and
`BUK_CACHE_KEY_DIR` for probes.

## Waves

The groups are split so that parallel groups own different files. Where two
groups in one wave touch the same file, they edit different functions and
land one after the other; the later one rebases and reruns the whole corpus.
Heavy runs stay one at a time (hard rule 6), so three writers at once is the
practical limit.

| Wave | Groups (parallel) | Landing order in the wave | Why this order |
| --- | --- | --- | --- |
| 1 (P1) | **G9** TokenReach, **G4a** binder stores, **G10** MIR moves and owner creation | G9, G4a, G10 | disjoint files (G10 leaves the binder's SEM329 arms to its last step, after G4a lands); G10 is large and must land before wave 2, which edits `BorrowAccesses` after it |
| 2 (P1) | **G11** argument evaluation, **G1a** structured reservations and capture accesses (resumes R2b), **G2a** relation inference (resumes R3); **G4b** binder bindings (BA10 ratified) | G11, G1a, G2a, G4b | G11 and G1a share `BorrowAccesses.fs` and `MirLowering.fs` in different functions; G2a shares `BorrowForwarding.fs` with G10 (landed); G4b shares `MirLowering.transferOwnedLocal` |
| 3 (P1 rest, P2) | **G1b** the Spawn retention fact, **G2b** summary scheduler, **G5** MIR materialization and backend | G1b, G2b, G5 | G1b after G1a (same reservation code); G2b after G2a (R3 edits a line of `MirSummaryScheduler` and the callers of `BorrowExports`) |
| 4 (P2) | **G1c** structured-child codegen, **G3** ownership obligations, **G6** binder and HIR surface | G1c, G3, G6 | G6 after G2b if RR-43's fix lands in `DeclarationCompletion.fs`; G3's FR-27 after G4b (binder with-update) and BA14 |
| after the waves | [BOX-TAKE-PAYLOAD-001](BOX-TAKE-PAYLOAD-001.md) | – | shares G3's files (Box intrinsics, obligations) |
| 5 | **G7** diagnostics, **G8** structure, tests, tooling and docs | G8's scanner part first | G8's scanner fix (RR-32) must land before the strict gates return; G7 last because every earlier group moves diagnostics |

BA10 and BA14 were ratified on 2026-09-28, so G4b runs in wave 2 and G3's FR-27 part is unblocked.
BA11 and BA13 (relaxations) are ratified but stay queued until after this round, which fixes soundness first; BA16 and BA17 keep the current rules, so they need no work.

### Execution status

Started on 2026-09-28 from `4e176612`. A group is fixed only after its
regressions pass on the landed `main` commit. Full-suite checkpoints run
after every two implementation landings and at each wave boundary; a failure
holds further landings. Two implementation groups landed under the Astra
orchestrator: G9 at `c30188a0` and G4a at `2c62dbd8` (implementation workers
Astra HIGH, then GPT-6 Luna XHIGH). RR-01, WC-12, RR-18 and RR-24 joined RR-03
and RR-22 as fixed on their stored probes; G4a's assigned IE-33
aggregate/tuple forms pass, and the remaining binding forms and RR-02 need
G4b.

On 2026-09-30 a Claude orchestrator took over and re-verified `main` at
`b52324b3`: the full suite passed 4,990/4,990, the store was green (682 ok,
58 unsupported, 2 marked), and the stored probes of G9 and G4a gave their
verdicts. Two independent read-only reviews of the landed diffs both said
**reopen**: G4a had relaxed the binder's SEM207 for a write token held by a
Look parameter in every consumer of the shared transfer rule (returns,
arguments, aggregate, tuple and case payloads), which was wrong code outside
the stored set and absent from its guardrail list; G9 left a field store
through a reassigned `MutView` parameter unchecked and made a non-retiring
`is` binding of a non-Copy field payload an internal error. The repair slice
G4a2 landed at `752dcf6b`. Three follow-up slices were added: G9B, G10B and
G4B2 (specified after G11 below). Lesson added to the process: for every
diagnostic arm a slice relaxes, probe every consumer of that arm, not only the
finding's shape.

By 2026-10-01 the Claude orchestrator had landed (in order) G4a2
`752dcf6b`, G4b part 1 `97e8287d`, G9B `5fd8945d`, G10 `3d4abbeb` (Astra's
branch plus four finishers), G4BR `05a787af`, G10R `d9c5fc20`, G11
`54432484`, G4B2A `c1e2b386`, G1c `b586f639`, G1a `cf007385` and G4B2C
`6517b267`. Repairs and follow-ups added on the way: G4BR (a red full suite
from G4b), G10R (four full-suite regressions from G10), and the follow-ups
G11B, G4B2D, G1C2 and the G4B2 split (G4B2A, G4B2C landed; G4B2B open), each
with a row below. The rest of the round is handed to a GPT Sol orchestrator;
the hand-off prompt and the per-slice notes are local to the original machine
(`C:/Users/k3nig/buk-wt/coord/borrow/`), and every open item has a line in a
slice backlog.

| Wave | Group / slice | Status | Landed commit / evidence |
| --- | --- | --- | --- |
| 1 (repair) | G10R2 / BORROW-FIX-G10R2 | landed in this commit. Source/type admission replaces nested Box storage internals with located SEM150; completed diagnostic queries agree with build admission. Verifiers unchanged. Full corpus2093/2093 at c4b9d723 plus later focused4/4; final smoke/ArchitectureGate1388/1388; store1380 with no unexpected failures. Shared compare has33 added cases and one unchanged path-only internal; no acceptance differences | exact commits, hashes, official comparison verdicts and remaining G2a/G5 closure routing in [retained handoff](../assessments/borrow-deferred-handoffs/borrow-fix-g10r2-HANDOFF.md); original reproductions under `F:/Buk-worktrees/coord-20261001/verify-g10-g10r-g11/` and `verify-g10r-current-main/` |
| 1 | G9 / BORROW-FIX-G9 | landed; three Luna XHIGH reviews clear; corpus 1,465/1,465, smoke/verifier 1,274/1,274, architecture 11/11, group cases 26/26; stored matrix 621 ok, 58 unsupported, 2 marked exceptions; final format unchanged | `c30188a0`; separate clean main checkout: 26/26 G9 cases, compiler `721a89d3`, source changes false; evidence below |
| 1 | G4a / BORROW-FIX-G4A | landed; one three-review round and both blockers repaired; affected gate 187/187, corpus 1,527/1,527, smoke/verifiers 1,316/1,316; STORE 742 (682 OK, 58 unsupported, 2 marked known failures); all 79 differences in 1,795-case comparison classified, zero new internals | `2c62dbd8`; separate clean main checkout rebuilt successfully, G4a/G9 cases 87/87; first FullSuite pending |
| 1 (repair) | G4a2 / BORROW-FIX-G4A2 | landed in this commit; repairs the two verifications' REOPEN of G4a and G9: a Look holder's write token leaves only into an assignment's place store (every value destination is SEM207 again, no MIR056), the stored holder is a borrowed binding, `take` on a local or Copy assignment is SEM118, self-assignment is one binder rule, and a field store through a MutView parameter is a TokenReach write use; one three-review round (one clear, two blocked, blockers repaired); 103 matrix cases (17 with known-failure marks) and 86 corpus cases; corpus 1,612/1,612, smoke set 1,201/1,201, architecture gate 11/11, store 767 ok, 58 unsupported, 13 marked (before the review's ten cases; the group directory then 86 ok, 17 marked); 1,908-case comparison against main `b52324b3`: four changed diagnostics (rejected before and after), no newly accepted program in the compared store | evidence under `F:/Buk-worktrees/borrow-fix-g4a2/.buk/reviews/borrow-fix-g4a2/`; open: the source-ordered binder flag's residual (loop, sibling branch, Change pass, match-arm result; seven known-failure marks) goes to BORROW-FIX-G9B, ten MIR056 forms (known-failure marks) to G4b |
| 1 | G10 / BORROW-FIX-G10 | landed in this commit (four finishers after Astra); RR-04/WC-19, RR-05, RR-08, RR-33, RR-36 fixed, RR-11 partly (rest G10B), RR-46 found and fixed; one three-review round plus one targeted rules review, all blockers repaired (B1a, B1b, U1, U2, B3, B4, review d F1/F2); on base `5fd8945d`: corpus 1,868/1,868, smoke set with gates 1,332/1,333 (the one failure is main's BooleanTests SEM207, for G4BR), stored matrix 1,130 (1,023 ok, 58 unsupported, 49 marked known failures, 0 wrong code, 0 unmarked internal, 0 stale); compare over 2,460 programs: 203 differ, all classified (45 accepted to rejected, 4 internal to rejected, 5 internal to accepted, 1 rejected to accepted, 1 internal text, 2 diagnostic count, 145 text only) | landed in this commit; evidence in the commit message |
| 1 (repair) | G10R / BORROW-FIX-G10R | landed in this commit. Repairs the four full-suite failures G10 caused: a `for` loop over `take` of a `use` List with `break` (MIR032: `MirTransforms.addReclaims` reclaims at a scope end only when nothing reads the local again before it is re-declared), `OwnedArray.Create` with an allocating initializer closure (MIR061: `BorrowIssue.carrierFor` resolves the initializer's path in the element type), and a consuming `From[String]` conformance (false SEM356: ruling B4 extended, a Take transfer from an input whose type can hold no view carries only allocation backing and is not compared; one predicate, `BorrowClassifier.HoldsNoView`, follows fields, cases, elements, payloads and opaque representations; callables, erased values and type parameters hold one). One three-review round (rules blocked on F1, containers of views read as holding none, an internal MIR061 instead of SEM356; code and tests clear), repaired at the owner. 17 g10r matrix cases (1 marked known-failure, G10B) and 7 corpus cases; corpus 1,922/1,922, smoke set with all additions 1,362/1,362 (NativeGenericTests, ResidualExitNativeTests, ResidualConstructionNativeTests pass), architecture gate 11/11, store 1,193: 1,083 ok, 58 unsupported, 52 marked, 0 stale; comparison over 2,562 programs against main `05a787af`: 7 differ (the 6 g10r programs now accepted, one path-only LNK006 text), 15 new cases classified against the base compiler | evidence under `F:/Buk-worktrees/borrow-fix-g10r/.buk/reviews/borrow-fix-g10r/`; open for G10B: the source-free `From[String]` consumer fails with BKI202 (`ProjectionConformanceVerify` compares every transfer; fail-closed), the `for` lowering's StorageDead before the iterator cleanup |
| 2 | G11 / BORROW-FIX-G11 | landed in this commit (implementer plus one finisher); RR-06 (with RR-06c, a Change of a projection of a Look argument's root, now copy-sequenced: 7 -> 42) and RR-07 (with the alias-free last-argument BR-60 form) fixed by argument windows: SemanticGeneric-only markers `MirReserveArgument`/`MirReleaseArgument` (no existing MIR form reserves an arbitrary place) and one carrier-less shared loan per reserved place in `BorrowAccesses.addArgumentWindows`; a window also reserves the source of a non-Copy view formed at the consumer and the places inside aggregate, pack and closure-capture operands. One three-review round (rules blocked: aggregate-wrapped view; tests blocked: corpus diagnostic counts and a slice-view respelling; code clear), the first two repaired, the slice view stored as a marked case. 49 matrix cases (1 known-failure mark) and 48 corpus cases; on the rebased build: corpus 1,970/1,970, smoke set with gates 1,508/1,508, store 1,242: 1,131 ok, 58 unsupported, 53 marked, 0 stale; 2,644-case comparison against base `05a787af`: 55 differences, all classified (G11 cases and probes accepted to rejected, rr06c 7 -> 42, one internal with path-only text, new cases), no lost acceptance | landed in this commit; evidence under `F:/Buk-worktrees/borrow-fix-g11/.buk/reviews/borrow-fix-g11/`; open: a checked span slice in an argument carries no loan (marked case `g11/slice-view-later-change-by-name`), duplicate SEM202 per window conflict, backlog in `backlog-borrow-fix-g11.md` |
| 2 | G1a / BORROW-FIX-G1A | landed in this commit (implementer plus one finisher; R2b resumed). WC-10 (a closure literal's Look/Change captures access their places where the literal is evaluated: argument, wrapper, nested call and `MirScopeSpawn`), WC-11 (a structured shared loan lasts until the join), WC-14 (Runtime Scope captures) and R2b review a F1 (a Look/Change capture reserves the captured place and the carried loan's place) fixed; RR-12, fx06, s03 and s04 still rejected; one SEM202 per structured loan at its first conflict. One three-review round (rules and tests clear; code blocked on the 150-line function gate, repaired). 14 g1a matrix cases and 29 corpus cases (20 fail, 9 run); on the rebased build (after G1c): corpus 2,030/2,030, smoke set with all additions 1,362/1,362, architecture and fact-producer gates 11/11, store 1,300: 1,191 ok, 58 unsupported, 51 marked, 0 stale; 1,484-case comparison against main `b586f639` with its own compiler: 14 differ, 13 accepted to rejected (the findings' probes and cases), 1 internal with path-only text; no newly accepted program | landed in this commit; evidence under `F:/Buk-worktrees/borrow-fix-g1a/.buk/reviews/borrow-fix-g1a/`; open: FR-28, DQ-04, DQ-20 (backlog `backlog-borrow-fix-g1a.md`) |
| 2 (follow-up) | G9B / BORROW-FIX-G9B | landed in this commit. The TokenReach escape use (a result, a failure value, a Take pass and a Change pass of a carrier of a caller-owned token are SEM202), carriers of a copy stored out of a Change parameter, the owned field-store move (ruling), the whole-body borrowed binding; G4a2's binder flag deleted and its seven marks removed. One three-review round (rules blocked on F1, a wrong-code regression, and F2, an internal error; code and tests clear), both repaired, then one targeted rules review of the repair (its base-parity finding F-A, a wrapped Change token, repaired too). 88 matrix cases (2 with known-failure marks, MIR056, G4B2) and 93 corpus cases; on the rebased build: corpus 1,812/1,812, smoke set 1,168/1,168, architecture gate 11/11, store 1,070: 967 ok, 58 unsupported, 45 marked, 0 stale; 2,344-case comparison against main `97e8287d`: 137 differences, all classified; newly accepted one program (`g4a2/store-immutable-holder-span-constructor-carries-downgrade`, with its respelling `g9b/valid-let-span-field-store`); one lost acceptance of a safe program (SEM123, a token field store out of a Take holder inside a loop) | evidence under `F:/Buk-worktrees/borrow-fix-g9b/.buk/reviews/borrow-fix-g9b/`; open: a store into the same Change parameter duplicates its token (`t.Other = t.Span`, base parity, needs a slice or ruling), a Change-parameter carrier used only inside the body, the source-violation-first order does not reach MIR056, no source-free case for the HIR twin; two valid probes (`rr15a`, `vt03`) moved from an internal error to a false rejection that the internal error had hidden |
| 2 (follow-up) | G4B2 / BORROW-FIX-G4B2 | split: G4B2A and G4B2C landed; G4B2B open (below) | — |
| 2 (follow-up) | G4B2B / BORROW-FIX-G4B2B | queued. Wrong code first: `g4b2a/i2` (an explicit `IntoIter` local dropped before a live view is read); then give back the three ruled lost acceptances (`g4a2/valid-{change,owned,take}-span-take-argument-product`) with precise lending of a token inside an aggregate; the MIR056 forms, BA10's exclusive form (`x1`, `x2`), the `match`-arm take, MIR032 `r5 t1 t4 z11`, false SEM207 `r9 t2`, view members through a binding, `vt03`, IE-05, IE-06, IE-09, IE-10, `ib01`, IE-32, the IE-33 rest, the generic List field-let | — |
| 2 (follow-up) | G4B2B1 / BORROW-FIX-G4B2B1 | landed in this commit (implementer plus lander; census S1 of WC-13). An explicit `IntoIter` local and the hidden iterator of `for x in take arr` carry the array's backing: every non-read access of the iterator root (move, overwrite, Change pass, write, the loop-exit storage reclaim, scope end) is also an access of each array moved into it, except at the moving store and at a compiler-known `Next` (`addIteratorBackingAccesses` in BorrowAccesses). `g4b2a/i2` delivered; `g4b2a/i1` was real wrong code (the hidden iterator is reclaimed at the loop exit) and now rejects; FfiTests `iteration-keeps-storage` reads inside the loop. One three-review round, all clear. 26 g4b2b1 matrix cases (3 marked for G4B2B-2: the List twin, a MustDrop element observed through a view after `Next`, an explicit IntoIter local consumed by `for`, one hop only) and 23 corpus cases; corpus plus smoke set plus gates 3,877/3,878 (the one failure a two-diagnostic header, fixed and rerun 23/23), store 1,804: 1,662 ok, 58 unsupported, 84 marked, 0 internal; comparison against main `6dc0cfae` (1,963 programs) and the base supplement: newly accepted none, lost acceptances none, 14 wrong-code programs now SEM202 (`g4b2a/i1`, `g4b2a/i2`, 12 g4b2b1), 1 text only | evidence and backlog under `F:/Buk-worktrees/borrow-fix-g4b2b1/.buk/reviews/borrow-fix-g4b2b1/`; open for G4B2B-2: transitive iterator chains, MustDrop elements behind a live view, the List backing |
| 2 (follow-up) | G4B2B2 / BORROW-FIX-G4B2B2 | landed in this commit (implementer plus lander; part 1 of G4B2B-2, wrong code). In BorrowAccesses: an iterator root's backings are closed over the roots they name (inner iterators, and the temporary the MustDrop lowering moves the array into before `IntoIter`), a reached backing keeping the root's store point (`iteratorBackings`); a `Next` whose element is not disposition-Copy (MustDrop, owner, unbounded `T`) is a move of every backing, so a view of the array read after it is SEM202, and only a copying `Next` keeps the write exemption (`iteratorSteps`, `movingStepAccesses`); a List moved into a consuming iterator is a stable backing move (a SmallList is not). The three g4b2b1 marks are removed. One three-review round, all clear (non-blocking findings in the backlog, among them a pre-existing use after free through `it.AsSpan()` on a partly consumed iterator, another owner). 16 g4b2b2 matrix cases and 19 corpus mirrors (4 from the lander's consumer probes and the review); results in the commit message | evidence and backlog under `F:/Buk-worktrees/borrow-fix-g4b2b2/.buk/reviews/borrow-fix-g4b2b2/`; open: part 2 (G4B2B2B below) |
| 2 (follow-up) | G4B2B2B / BORROW-FIX-G4B2B2B | landed in this commit: the use after free of a partly consumed List/OwnedArray consuming iterator (G4B2B2 review-a F1: AsSpan, AsMutableSpan, GetChecked, GetMutChecked, Mut, Set, StablePointer, `for x in it`, AddReserved, Reserve, Capacity ignored the cursor) fixed in the backend: the live window is backing[cursor..cursor+count] (LlvmStorage helpers; interim rule in `language/iteration.md` until the opaque iterator type); 25 cases (`tests/borrow-matrix/g4b2b2b`, corpus `borrow-fix-g4b2b2b`), 23 wrong on the base. Still queued (next slice): (a) MIR056 let/tuple/is bindings (`MirCleanupVerification.invalidTransferPlacement`, `hasRawOwnerConstituent`), (b) aggregate literals and arguments (`g4b/s*`, `g9b/dup-take-*`, the three ruled take-argument-product acceptances), BA10 `x1`/`x2` SEM122 (PlaceBinding), MIR061 `PutView(change ts[k], ...)` | — |
| 2 (follow-up) | G4B2B3 / BORROW-FIX-G4B2B3 | landed in this commit (implementer, lander, finisher). Items (a) and (b) of the G4B2B2B row: a held write token read in place into a let/tuple/`is`/aggregate binding is lent, not a raw owner (MIR056 gone: 11 g4a2 marks, `g4b/s*`, `g9b/dup-take-*`); OD2b exclusive reborrows per in-place token component of a stored product, case or fixed array (`BorrowIssue.heldTokenComponents`, exhaustive); an aggregate argument that is a result-relation source lends its tokens to the whole call result, nested calls included; an aggregate component lending a token is an exclusive created argument fact (SEM125 beside a Change of its holder); a call result borrowing a source keeps that source's held-token reborrows; a call's own retention is no loan its arguments carry in; Take/Change passes of a token carrier are escapes again (only a failure value keeps hand-off). The three ruled take-argument-product acceptances are back (42). Cases: `tests/borrow-matrix/g4b2b3` (31), corpus `borrow-fix-g4b2b3` and `memory-safety/g4b2b3-*`. One review round (three reviewers, blockers (a) F1 and (b) F1 fixed) plus one focused rules+code re-review (clear). Open: G4B2B4 | — |
| 2 (follow-up) | G4B2B4 / BORROW-FIX-G4B2B4 | landed in this commit (implementer, lander; the fixed part only). A non-Copy field projection initializing a `let`/`var` is the BF-G4A field transfer whatever storage it owns (`g4br/x1` and the union/struct field lets: complete-owner move, write-token reborrow or located SEM124; a later holder use is SEM117); `let s = h` of a move-only local retires `h` (later use SEM117, was internal MIR032); a write-token field of a fresh call result (`Keep(Holder { Span: h.Span }).Span`) moves out of the temporary and carries the result's held-token reborrows (holder-live twins SEM202, was MIR056); an argument temporary is followed to its stored value, so `Two(Holder { Span: Mk(change b) }, change b)` and its nested form are SEM125 (both WRONG CODE on the base). Cases: `tests/borrow-matrix/g4b2b4` (60, 11 marked for G4B2B5), corpus `run/borrow-fix-g4b2b4` (16) and `fail/borrow-fix-g4b2b4` (33). Newly accepted (base internal): `g4br/x1`, union-field-var-match-take, union-field-let-reassigned, struct-field-let, keep-span-let/aggregate/assign (reviewer (a) confirmed). One lost acceptance: `let s = h` in a loop with `h` reassigned before the backedge is SEM123 (as `Own(take h); h = ...` already was). One review round (three reviewers; blocker (c) F1, a wrong case expectation, fixed). Open: G4B2B5 | — |
| 2 (follow-up) | G4B2B5 / BORROW-FIX-G4B2B5 | landed in this commit (implementers 1–2, lander 1, finisher 2). **BA10 implemented**: an `is`/`match` binding of a non-Copy payload out of a var/Change holder's field is a payload-typed exclusive alias (a MutView-backed binding read as the payload place); `x1`/`x2` and the g4b2b4 BA10 cases accepted; `match`/`is` on an alias match in place (the MIR032 is gone), field steps and member calls through an alias, Look/Change arguments, `take`/`let`/`var` of an alias SEM207, a span read through an alias may outlive the alias (its scope end ends only the view unless its slot is captured or retained). MIR061 `PutView(change ts[k], …)` fixed (4 cases); fresh call-result components materialized exactly (false SEM351 `fresh-span-*` gone; `getter-result-field-let-write-read` SEM351 → SEM202); whole-holder aliases (`var s = h`, `var s = o.In`) reborrow every declared token, including tuple and fixed-array fields (wrong code on base: `whole-alias-*`, `w02`–`w04`, `t-base`). Cases: `tests/borrow-matrix/g4b2b5/` (+ corpus mirrors `borrow-fix-g4b2b5`). Known limitations: `whole-alias-reassigned-valid` lost acceptance (false SEM125, marked); `whole-alias-fixed-array-holder` (WRONG CODE on base, still: the checked-index element read does not carry the whole-holder loan; marked); BA10-mandated new rejections of base-accepted programs (holder or alias read while an exclusive alias or sub-binding is live, `let u = a` of an alias, a second alias while a span through the first is live), pinned by `ba10-alias-match-binding-alias-look` and `ba10-alias-holder-look-while-alias-live`. Follow-ups: a binding the arm only reads could be a shared alias; whole assignment to an alias (SEM024, fail closed) and mutating member calls through an alias (`a.Set`, `x.Add`, z5/z6 false SEM202); `BodyState.finishLoop` path-sensitive availability (loop `let s = h`); the four false SEM351 marks (AddReserved/field-store); alias-formation diagnostics anchored at column 1; backlog `.buk/reviews/borrow-fix-g4b2b5/backlog-borrow-fix-g4b2b5.md` | — |
| 2 (follow-up) | G11B / BORROW-FIX-G11B | landed in this commit. A borrowed Copy checked result gets an operand carrier, so a checked slice (direct, named, last argument, nested, element of an array of spans, match arm, generic, source-free, callable, interface) keeps its source loan across a later Change of the root; the `g11/slice-view-later-change-by-name` mark is removed. Forwarded carrier selections fall back to the loan's whole place when the selected place has no type (List GetDisjointMut MIR061). 60 matrix cases + corpus mirrors; corpus 2,155/2,155; smoke + ArchitectureGate 1,369/1,369; store 1,440 = 1,325 ok / 58 unsupported / 57 marked / 0 wrong / 0 stale; compare: 22 unsafe acceptances to reject, 1 correct diagnostic-count change, none newly accepted. Open: the exclusive `(change m)[..]` subslice respelling (2 marked cases, pre-existing) | — |
| 2 (follow-up) | G11C / BORROW-FIX-G11C | landed in this commit (Claude writer plus one Claude finisher). A borrowed MoveOnly call result without a cleanup obligation (an exclusive `(change m)[..]` subslice, or a Holder, view struct, Option or tuple holding one) in a non-last argument moves into a carrier local (`MirLowering.snapshotValue`), so its loan stays live through later arguments; the carrier's loans are the argument's created facts, not carried ones (`BorrowArguments.carriedFacts`); after a carrier the final operand is sequenced too, so the carrier's transfer follows every operand that can exit (MIR056). The two marked exclusive-slice cases are fixed (`g11b/exclusive-slice-later-change` SEM202; `g11b/exclusive-slice-list-later-change` and `g11c/list-selected-reuse-after` are safe, accept 42: Touch's body accesses nothing). Reviews: three in round 1 (all blocked; wrong code for Option/tuple/union results, an aggregate self-conflict, a view-struct leak, missing cases: all fixed), one rules review of the MIR056 fix (clear). 71 matrix cases + corpus mirrors; on the build rebased on `00f81d0e`: corpus 2,454/2,455 (the one failure, `carried-loan-loop-add-then-write` with span-less SEM202, passed on a focused rerun with the same binary), smoke + ArchitectureGate 1,369/1,369, store (on the `63ddeb94` rebase) 1,699 = 1,570 ok / 58 unsupported / 71 marked / 0 stale; compare against `00f81d0e` over 1,943 programs: 28 unsafe acceptances now SEM202 (including `excl-later-read`, `excl-two-subslice-change`, `list-excl-read-change`), newly accepted `excl-catch-result-control` and `excl-catch-subslice-control` (false SEM125 on the base), nothing else | evidence under `F:/Buk-worktrees/borrow-fix-g11c/.buk/reviews/borrow-fix-g11c/`; open: duplicate SEM202 per site after G2a, diagnostic wording (backlog `backlog-borrow-fix-g11c.md`) |
| 2 (follow-up) | G4B2D / BORROW-FIX-G4B2D | landed in this commit (Sol implementer plus one Claude finisher). A held write token's reborrow loan follows the token moved out of its carrier: `BorrowForwarding` reissues each held-token loan (`HeldTokenLoans`) at the destination store with its ancestral source, a same-authority pair and a kill at the store's replay, for whole and field stores (element views normalized to the indexed owner); a store through an element view is invisible to the reaching-store walk, so `reachesLoad` fails closed on it. `g4b2c/i2i`, `i2j`, `i2k` fixed and unmarked. One three-review round (all three blocked; rules and code on one wrong-code regression, an element store then a copy of the owner, repaired at the owner; tests on an overwrite pair that pinned a false SEM351, reshaped). 53 matrix cases and 53 corpus mirrors, plus the coordinator's GetDisjointMut probe as a marked case for G11C (`g11c/list-selected-reuse-after`, base parity, a different owner); on the rebased build (after G11B): corpus 2,208/2,208, smoke set with all additions plus the gates 1,369/1,369, store 1,494: 1,381 ok, 58 unsupported, 55 marked, 0 stale, 0 internal; comparison over 1,678 programs against main `8f8132d5` with its own compiler (the same classes as against `2e06e46e` before the rebase): newly accepted none; wrong code now SEM202: 3 marked cases and 15 new live cases; ruled lost acceptance `g4b2d-guards/loop-backedge-finite-count-conservative` (BF-G4B2D-LOOP; definite-kill and break neighbours accepted); `g4b2c/i2c` SEM202 -> SEM125 (still rejected, the call-authority owner reports the conflict); 4 rejected cases gain the moved carrier's SEM202; 5 text-only, 1 path-only LNK006 | evidence under `F:/Buk-worktrees/borrow-fix-g4b2d/.buk/reviews/borrow-fix-g4b2d/`; open: numeric loop precision, G7 overwrite precision, MIR056 move-out chains, a false SEM351 (backlog `backlog-borrow-fix-g4b2d.md`) |
| 2 (follow-up) | G4B2A / BORROW-FIX-G4B2A | landed in this commit. The WC-13 rest: an owned array's move keeps its backing (its loans follow it) only into a stored local or field, or a product, case, opaque-pack or consuming-iterator component stored there, whose root is a local no closure captures, written directly (not through a MutView); every other move moves the backing where it happens; a call result resolves to the local it is stored in; an owner access that does not resolve reaches every stably moved array (fail-closed). The 13 marked g4b cases are fixed, plus new wrong code: a callee replacing the field through `change h` (n4), a Change pass then a drop (n11), a closure capture (c1, c2) and a store through a MutView (m1, m2). One three-review round (rules blocked on the closure and MutView shapes, code blocked on the fact-producer gate; tests clear), all repaired. 24 g4b2a matrix cases (1 marked: `i2`, an explicit `IntoIter` dropped, base-parity wrong code, G4B2C) and 23 corpus mirrors; on the rebased build (after G10R and G11): corpus 1,993/1,993, smoke set with all additions plus FactProducerGate and the architecture gate 1,368/1,368, store 1,266: 1,167 ok, 58 unsupported, 41 marked, 0 stale; comparison against main `05a787af`: newly accepted none; lost acceptances (fail-closed; `n9` by the coordinator's ruling): `n9` (move into a call argument), `c3` (captured holder), `m3` (MutView store), `n14` (holder moved into an outer holder), each with a valid neighbour | evidence under `F:/Buk-worktrees/borrow-fix-g4b2a/.buk/reviews/borrow-fix-g4b2a/`; open for G4B2C: items 2-5 (`s9`, F-B, the one-body duplicate, `g4br/y1`) and `g4b2a/i2`; precision and diagnostic follow-ups in the backlog |
| 2 (follow-up) | G4B2C / BORROW-FIX-G4B2C | landed in this commit (writer plus one finisher). The token second-writer family: a Take or Change pass of a write token is both a write and an escape use (`g4br/y1`); a held token stored into a field, or into an array element (the indexed owner carries the loan), is an exclusive reborrow of its source until the holder's last use (the one-body duplicate); a store of a lent or carried token into a Change parameter's own storage is SEM202 (F-B, `t.Other = t.Span`; a store overwriting the place it reads excluded); an aggregate around a token read in place from a held field, handed on by a Take or Change pass or a failure value, is SEM202 fail-closed (`s9`; a result stays relation-carried). One three-review round (rules blocked on the element store and on a reborrow that does not follow a move out of its carrier, both base parity; code blocked on the fact-producer gate; tests clear): the gate and the element store repaired, the move-out chain marked (`i2i`, `i2j`, `i2k`, base parity). 47 g4b2c matrix cases (4 marked) and 35 corpus cases; on the rebased build (after G1a): corpus 2,065/2,065, smoke set with all additions plus FactProducerGate and the architecture gate 1,368/1,368, store 1,347: 1,233 ok, 58 unsupported, 56 marked, 0 stale, 0 internal; comparison over 1,531 programs (`tests/borrow-matrix` and the three probe directories) against main `cf007385`, the same classification as before the rebase on `c1e2b386` (2,780 programs with the memory-safety corpus; 19 new cases against the base compiler): newly accepted none; 46 wrong-code programs now SEM202; lost acceptances 3 safe programs plus their corpus twins (`g4a2/valid-{change,owned,take}-span-take-argument-product`, fail-closed by the coordinator's ruling, marked for G4B2B); 5 SEM351 to SEM202 (i3c, i3g, `g9b/esc-take-span-store-change-field-holder`, twins); 2 text only | evidence under `F:/Buk-worktrees/borrow-fix-g4b2c/.buk/reviews/borrow-fix-g4b2c/`; open: `g4b2a/i2` (not delivered), the reborrow move-out chain, F-B through a MutView field's referent, aggregate failure values stop at MIR056; backlog in `backlog-borrow-fix-g4b2c.md` |
| 2 | G2a / BORROW-FIX-G2A | landed in this commit (R3 resumed; implementer plus five finishers). WC-15 (a Change pass, capture or `defer` writes into the whole local; in-place sources are never narrowed by a read path, a callee boundary path or a copy), RR-10 (a returned or stored closure carries its captures' loans; a captured view struct stands for its view fields), IE-18, IE-19, IE-20, the IE-17 part reached by local-value inference and FR-14 fixed; FR-25, the IE-17 rest (generic Std applications) and a generic callable getter (MIR062, base parity) marked for G5. One three-review round (rules and tests blocked: an internal MIR062 for a static function value argument, an internal MIR061 for a captured view struct, WC-15 wrong code through a callee path; code clear), all three repaired, then one rules review of the repair (clear). Std relation compare: only `Std.Sync` `Once.GetOrInit` changes (borrows `p0` whole instead of a bogus path; wider). 135 g2a matrix cases (19 marked known failures) and their corpus twins; corpus 2,325/2,325, smoke set with all additions plus the gates 1,369/1,369, store 1,629: 1,497 ok, 58 unsupported, 74 marked, 0 stale, 0 internal, 0 wrong code; comparison over 1,813 programs against main `03a74854` (shared base plus a base-compiler supplement of the g2a directory): 148 differ, all classified; newly accepted 7 (ri02 x2, four R3 valid controls, the valid callback-store caller); lost acceptances 5, marked (`cl-g1` and four callback-store callers: exact closure retention, backlog) | landed in this commit; evidence under `F:/Buk-worktrees/borrow-fix-g2a-f5/.buk/reviews/borrow-fix-g2a/`; open: exact closure retention (backlog), FR-25 and the IE-17 rest and IE-40 (G5), duplicate SEM202 (G7) |
| 2 | G4b / BORROW-FIX-G4B | part 1 landed in this commit; rest G4B2. Landed: BA10's shared form for `is`/`match` on a holder's field (a `take` binding out of a field is SEM207), the G9 MIR056 regression, owned-local `is` retirement, IE-14 `il01` (SEM123), the loan of a view projected from a holder's field (new finding), WC-13 for a union case payload (`fx09`), read-only view members (Count, Capacity, AsSpan, Iter), the nested token reborrow under a `var` holder. One three-review round (rules clear; code and tests blocked, blockers repaired; lending a held token into an aggregate was withdrawn). 137 matrix cases (31 with known-failure marks) and 106 corpus cases; corpus 1,719/1,719, smoke set with BindingHir 1,201/1,201, architecture gate 11/11, store 874 ok, 58 unsupported, 50 marked, 0 stale; 2,163-case comparison against main `752dcf6b`: 155 changed records and 13 new cases, all classified, no unexplained difference; newly accepted 23 programs (11 rejected before, 12 internal errors before), accepted before and rejected now 20 | evidence under `F:/Buk-worktrees/borrow-fix-g4b/.buk/reviews/borrow-fix-g4b/`; open for G4B2, wrong code first: the WC-13 rest (13 marked cases: struct fields, stores, temporaries), a token aggregate in a call argument (`s9`), G4A2's ten MIR056 forms and the withdrawn aggregate token lending, BA10's exclusive form (`x1`, `x2`), the view members still rejected, IE-05, IE-06, IE-09, IE-10, IE-14 `ib01`, IE-32 and the IE-33 rest |
| 2 (repair) | G4BR / BORROW-FIX-G4BR | landed in this commit. Repairs the red `BooleanTests` case that G4b part 1 caused: an `is` pattern with a `take` binding over a direct field of an owned local is the complete-owner field transfer (BF-G4A) followed by a match of the moved value, and it retires the holder (SEM117 afterwards, SEM123 in a loop), when the field retires implicitly (no MustDrop or unproven generic part), carries no view or write token, and leaves nothing to drop where the pattern does not match; every other `take` pattern over a field stays SEM207, including a `match` arm. G4b's `a7` is a run case again; `q4` and `q7` (write-token fields) stay SEM207. One three-review round, blocked on five findings (a catch-all arm in a fact producer, MIR013 on an unmatched non-Copy residue, two exclusive tokens through a Change parameter's token, MIR056, MIR055), all repaired by narrowing. 49 g4br matrix cases (1 marked known-failure `x1`, 1 pre-existing wrong code marked `y1`), 47 corpus mirrors; on the rebased build (after G10): corpus 1,915/1,915, smoke set with BooleanTests and BindingHir 1,308/1,308 (BooleanTests 86/86), architecture gate 11/11, store 1,070 ok, 58 unsupported, 51 marked, 0 stale; comparison against main `5fd8945d`: 49 changed records, newly accepted 11 programs (g4b `a7`; g4br `a1`–`a4`, `a7`–`a10`, `e8`, `f1`) with their corpus mirrors, the rest same-verdict diagnostic changes (SEM207 to SEM117/SEM123/SEM202) or paths only | evidence under `F:/Buk-worktrees/borrow-fix-g4br/.buk/reviews/borrow-fix-g4br/`; open for G4B2: a `match` arm that takes out of a field, the narrowed shapes (token, generic, drop-needing residue), the MIR056 of `let s = h.Field` for a union field (`g4br/x1`), and the pre-existing tuple-take token wrong code (`g4br/y1`) |
| 3 | G1b / BORROW-FIX-G1B | landed in this commit (writer plus one finisher). RR-09 (rr09a dead frame, rr09b race), WC-08 (fx01, fx02) and RR-25 fixed, plus the by-value parameter-slot class (a child Look-capturing a helper's or the body's by-value span or array crashed 0xC0000005). Rule `BorrowAccesses.rejectEscapingChildBorrows` over the fact `MirFacts.structuredScopeBodies`: a Std.Thread child may borrow only Look/Change captures (or a capture's incoming borrow) of the Scope body that starts it on its own scope parameter, else SEM351; scope bodies are followed only through locals stored once and read once. RR-25: the work literal binds against the expected work contract's failure type. Runtime Scope not covered (direct work completes inside Spawn; verified by `runtime-v-*`). The stated `[backed_by(self, work)]` on Spawn was tried and reverted; Std unchanged. One three-review round (rules blocked: flow-insensitive body fact and Take-capture slot, both repaired; code blocked on the Take-capture slot, repaired; tests clear). 60 g1b matrix cases (2 marked HIR058, G1C2) and 58 corpus mirrors; two G1a cases and their twins respelled or reheadered (SEM202 to SEM351); ThreadBoundary/ThreadScope F# tests moved to body spawns or SEM351. On the rebased build (63ddeb94): corpus 2,383/2,383, smoke set with all additions plus RuntimeScope and FactProducerGate 1,396/1,396, architecture gate 11/11, store 1,689: 1,555 ok, 58 unsupported, 76 marked, 0 stale; comparison over 1,738 programs against main 63ddeb94 (g1b cases against its compiler): 42 differ, newly accepted 3 (RR-25: `rr25-n-copy-capture-no-fails`, `rr25-n-helper-parent-backed-no-fails`, `rv-rr25-helper-other-fails`, children that borrow nothing), lost acceptances fail-closed (helper parameter borrows by ruling; `rv-lost-*` inner-body/Apply spawns; Take/copy body captures), 7 SEM202/SEM039 to SEM351, 1 path-only internal text | evidence under `F:/Buk-worktrees/borrow-fix-g1b/.buk/reviews/borrow-fix-g1b/`; open: scope retention of helper parameters (BA8), precise inner-body/Apply spawns, by-value body captures, HIR058 generic helpers (G1C2), Runtime retention when its scheduler suspends; backlog `backlog-borrow-fix-g1b.md` |
| 3 | G2b / BORROW-FIX-G2B | split: G2B1, G2B2 and G2B3 landed (below); the rest queued (RR-15b, RR-15d, a Copy view struct under RR-14/RR-15a, FR-03 (follow-up slice, coordinator ruling), exact closure retention, RR-37, CS-10, TG-12) | — |
| 3 | G2C / BORROW-FIX-G2C | landed in this commit (implementer plus finisher). Exact closure retention and q01: a closure literal's capture flows are its thunk's retention contract (`MirRelationInference.closureFlows`; Change captures and Look write tokens keep the upper bound, no contract keeps the full bound), an uninvoked closure in an unread local adds no flows (`uncalledClosures`), a whole store of a closure carrier ends its capture loans (`CaptureLoans`, `addStoreKills`). cb-e02, cb-q3, cb-b02, cb-q4: a closure's view of one view capture stored into another capture is issued as a loan at each invocation in the creator (`BorrowRecovery.callbackStores`/`callbackStoredViews`, `BorrowIssue.issueCallbackStoredViews`, `creatorNamesView` gates the closure-body exemption); a parameter destination or a re-pointed source capture fails closed (SEM351, accepted by the coordinator). 47 g2c matrix cases (8 marked) and 41 corpus twins; 4 g2a marks removed, 4 non-closure marks reworded. One three-review round (all blocked; repaired: two wrong-code/MIR061 holes of the creator side, the fact-producer gate, corpus SEM202 counts, SemanticExplanationTests) | evidence under `F:/Buk-worktrees/borrow-fix-g2c/.buk/reviews/borrow-fix-g2c/`; open: field and owner-capture destinations, re-pointed sources (fail closed, marked), a callable moved between Change parameters (wrong code on base too, marked) (backlog `backlog-borrow-fix-g2c.md`) |
| 3 (follow-up) | G2C2 / BORROW-FIX-G2C2 | landed in this commit (implementer plus lander). Two G2c closure wrong-code holes, both fail closed with SEM351: (1) a callable a Change parameter supplied, stored into another writable parameter with no retention naming it (directly, swapped, through a local aggregate, a retaining callee argument, a branch or a loop) is a callee escape, as a view is (`BorrowForwarding.storesIncomingCallable`; coordinator ruling: a plain swap is SEM351 too, a safe swap would need Change parameters as retention sources); Take and Look callables stay retention sources; (2) a closure invoked by its creator that stores a captured local view or a Change-parameter value into a Change capture naming a writable parameter is checked at the invocation as a direct store (`BorrowForwarding.rejectInvokedCaptureStores` over `BorrowRecovery.callbackStoredCaptures`, a sibling of `callbackStoredViews` over the one `callbackStores` enumeration); a recursive or unnamed origin fails closed. `g2c/carrier-overwrite-change-parameter` mark removed. One three-review round (rules blocked on three base-parity wrong-code holes, marked for G2C3 by the coordinator; code and tests clear). 36 g2c2 matrix cases (4 marked, G2C3) and 33 corpus twins; ladder: tests (corpus, smoke set with all additions, gates) 5,022/5,022, store 2,615: 2,507 ok, 54 unsupported, 54 marked (the lander's 9 review cases then ran 5 ok, 4 marked, and their 5 twins match); compare against the `ba7db8da` snapshot: 8 changed, all G2c's (same outcome on the G2c compiler), 15 base wrong-code programs now SEM351 (13 g2c2 plus `carrier-overwrite-change-parameter` and the lander's `capture-change-param-partial`, against the base compiler), newly accepted none | evidence and backlog under `F:/Buk-worktrees/borrow-fix-g2c2/.buk/reviews/borrow-fix-g2c2/`; open: G2C3 (closure stores through a retaining callee: recoverValues must follow call retentions; a callee-returned view stored into a Change parameter) |
| 3 (follow-up) | G2C3 / BORROW-FIX-G2C3 | landed in this commit (implementer and lander). Four wrong-code holes G2c2's rules reviewer found on main, all now SEM351 as the equivalent direct store: (1) a closure's recovery (`BorrowRecovery.callbackStores`, the creator's view of a closure's Change captures) follows the call retentions of the closure's body (`recoverCallRetentions` over the one `BorrowCalls.retainingCalls` reader that `BorrowIssue.callRetentions` now shares), so `Set(change out, lv[0..1])`, `Store(change f, g)` and `Reset(change f, take g)` inside a closure reach `rejectInvokedCaptureStores` as the direct stores do; (2) a borrowing call's result stored directly into a writable parameter (`out = Slice(lv)`) is checked like the same result held in a local (`BorrowForwarding.storesBorrowedResult`: a view argument's referent as a stored value, an owner argument's storage as a view of it). Cases: 13 in `tests/borrow-matrix/g2c3` (2 marked: the closure respelling `out = Slice(lv)` inside a closure, wrong code on base and still open, G2C4 candidate; an internal error on base for `out = Slice(out)`), the four g2c2 marks removed; corpus twins 9 fail and 6 run (`g2c3-*`). Newly accepted programs: none. | — |
| 3 (follow-up) | G2C4 / BORROW-FIX-G2C4 | landed in this commit (implementer and lander). The closure wrong code G2C3 left and one internal error: (1) a closure storing a borrowing call's result into a capture of its creator's Change parameter (`[change out, lv] \|\| { out = Slice(lv); }`, the owner form `out = View(local)`) is SEM351 as the direct store: in a closure body's graph a borrowing call's result is reported, and `BorrowRecovery.callbackStores` names it through the arguments it borrows (`BorrowCalls.resultBorrowSources`, now also `storesBorrowedResult`'s list): a view argument's own origins, an owner argument unnamed (fail closed); a closure's view of a captured owner's storage stored into another capture is SEM351 in the closure, as the compiler-known view already was (review a F1: it read freed stack when the capture was a creator local); (2) `out = Slice(out)` no longer fails with MIR061: source expansion does not take the other kinds of the same borrow as its upstream (`sameBorrow`), and a loan of a view-descriptor or StringView parameter's whole referent stored back into it is not an escape (`ownReferent`). Cases: 29 in `tests/borrow-matrix/g2c4` (2 marked false rejections: a reslice through a local, SEM202; a view-struct field, SEM351), the two g2c3 marks removed; corpus twins 18 fail and 11 run (`g2c4-*`). Newly accepted: in-place reslices of a Change Span or MutableSpan parameter (direct, chained, in a loop, read after, in a closure, in a closure loop) and a closure's local copy of a retained Look capture's reslice; newly rejected (accepted on base): a closure storing a borrowing call's view of a captured owner into a creator local. | — |
| 3 | G2B3 / BORROW-FIX-G2B3 | landed in this commit (implementer plus lander). FR-15 (an opaque type is one borrowed path in the EL1 classifier, `BorrowClassifier.create`: bodyless readings name the opaque root, coordinator ruling), FR-16 (`MirRelationInference.boundaryTypeAt` resolves a multi-field case's `[case; field]` path), G2a backlog `return arr[0].A` (relation inference paths stop at a fixed array; base MIR062/MIR027), the G2a marked generic callable getter (a template's call through `func(x: T)` is undetermined, P3c completes it per application; mark removed), G2a backlog `return GetB(h).X` (`BorrowForwarding.returnedProjection`: a returned field or case payload of a borrowed call result is a direct return, still authenticated against the result relation). FR-03/AX-C04 stay fail-closed SEM351 with known-failure marks (follow-up slice); RR-15b/RR-15d stay marked. 28 g2b3 matrix cases (2 marked FR-03) and 27 corpus mirrors; newly accepted 12 finding programs plus the early-return respelling of the returned projection (reviewer (a) confirmed). Std `.bki` sections unchanged (20 packages, only the manifest signature). One three-review round, all clear. Ladder on the `f29b6cb2` rebase: tests 4,720/4,725 (the 5 failures were write-while-held headers missing the duplicated SEM202 that G7 removes: pinned, rerun green), store 2,373: 2,255 ok, 54 unsupported, 64 marked; compare against snap-f29b6cb2: 3 changed (audit probes ra01 and ra03, `g2a/generic-callable-get-span-valid`, all newly accepted finding programs), 28 new cases against the base compiler; on the `ada89f07` rebase (after G4B2B3): tests 4,769/4,769, store 2,404: 2,310 ok, 54 unsupported, 40 marked; compare against snap-f29b6cb2: the same 3 plus 32 G4B2B3 changes in its own directories (g4a2, g4b, g4b2c, g9b); tests step again on the `5322b5ad` rebase (after G3B4): 4,810/4,810 | evidence and backlog under `F:/Buk-worktrees/borrow-fix-g2b3/.buk/reviews/borrow-fix-g2b3/`; open: FR-03 follow-up, the opaque rule's text in borrowing.md, one boundary-path walker, a pre-existing MIR062 for a mixed opaque body (`backlog-borrow-fix-g2b3.md`) |
| 3 (admission follow-up) | BORROW-OPAQUE-ADMISSION-001 | implemented in this PR. G2B3's exact mixed opaque read/write bodies now reject at Make's return with located Unsupported SEM410, using fully resolved mixed origins on one public path. Historical accept-42/SEM202 expectations remain explicit; no mixed-authority normal form is ratified. Representable opaque shared/exclusive and field-visible neighbors preserve actual backing reads and live-loan refusals; source-deleted shared artifact consumption executes 43. Six exact records change internal MIR062 to SEM410; no gained/lost acceptance. Final combined checks 6,095/6,095, matrix 2,965 = 2,868 ok / 56 unsupported / 41 known, all error/stale classes zero; three independent reviews | [current assessment](../assessments/borrow-opaque-admission-001/README.md); public mixed-result support remains a separate unratified extension; ce01/i01, i18/no-Std and callable thunk LNK006 retain their separate completion owners |
| 3 | G2B2 / BORROW-FIX-G2B2 | landed in this commit (implementer, two finishers, lander). The IE-17 rest: relation inference reads `Shared.Get` as a transparent storage view and an awaited or checked result through `MirAwait`/`MirInvokeSuccess` facts (8 g2a marks removed, neighbours respelled); RR-14 and RR-15a for a builtin view or span: `MirSummaryScheduler.copyForwarded` reads a Change input of a `T: Copy` template type whose substituted type lends shared (`MirRelationInference.lendsShared`) as a shared source of a read-only result (a writable result and a Copy view struct keep the exclusive reading); RR-13d: the pass budget is places x places + 1 (`latticePaths`). Std: `Iterator.Collect` default gains `BackedBy(result, storage)` (the Kernel capsules embedding it, and Platform's declaration reference). Newly accepted: `shared-get-take-owner-escapes` (access-summary rule, reviewer (a) confirmed) plus the finding programs. One three-review round (rules clear; code and tests blocked on a stale allowlist entry and a Copy view-struct MIR062 regression, both repaired). 28 g2b2 matrix cases (6 marked: RR-15b/d, two view-struct respellings, a HIR047) and 21 corpus mirrors (plus 8 respelled g2a twins); on the build rebased on `42c641c5` (after G3B2): tests step (corpus, smoke set with all additions, gates) 4,503/4,503, store 2,151: 2,017 ok, 54 unsupported, 80 marked, 0 stale; compare against the `c14fd224` snapshot: 17 changed (10 newly accepted finding programs, 3 internal to SEM202, 2 internal text, 2 G3B2 md08/md11 internal to SEM166), 28 new g2b2 cases against the `c14fd224` compiler (17 internal or SEM351 to the expected verdict, 11 equal) and G3B2's 34; tests step again on the rebase on `7b430cd3` (after G4B2B2B): 4,528/4,528 | evidence under `F:/Buk-worktrees/borrow-fix-g2b2/.buk/reviews/borrow-fix-g2b2/`; open: RR-15b, RR-15d, the view-struct respellings, HIR047 before SEM351 (backlog `backlog-borrow-fix-g2b2.md`) |
| 3 | G2B1 / BORROW-FIX-G2B1 | landed in this commit. WC-07 and IE-23: a conformance binding whose target is an application of an owned template (a generic conformance) is checked as the template under the application's contract by `refinementViolations` (members, access ceiling and underived legs; SEM356 at the template, also source-free); one `applicationMember` record serves P3b, the verifier's map and P6. RR-43/AX-C01: the EL1 default reading also completes an interface slot with a default body (RE3 amended under the owner's delegation; borrowing.md and generics-interfaces.md updated), except a result type built over Self, which keeps its stated facts (demanding it mid-completion cycles, SEM325). Std `.bki` semantic sections unchanged. One three-review round (rules clear; code blocked on a SEM325 regression of an adapter default, repaired by the over-Self rule; tests blocked on consumer and source-free cases, added). 48 g2b1 matrix cases and 39 corpus mirrors; corpus, smoke set with all additions and the gates 3,892/3,893 before the S04 test-data update (NativeCallableTests S04 pinned the empty default-body slot; respelled to an incompatible stated slot); store 1,827: 1,687 ok, 58 unsupported, 82 marked, 0 stale; comparison against main `6dc0cfae`: 8 changed (p18 internal to SEM356, p19 wrong code to SEM356, 4 newly accepted RR-43/AX-C01 probes, `g10r-default-impl-take-span-write` SEM356 to SEM202 at the real conflict, one path-only internal text) plus 48 new cases classified against the base compiler | evidence under `F:/Buk-worktrees/borrow-fix-g2b1/.buk/reviews/borrow-fix-g2b1/`; open: lazy EL1 classification of over-Self results, the location of SEM356 for an imported template (backlog `backlog-borrow-fix-g2b1.md`) |
| 3 | G5 / BORROW-FIX-G5 | landed in this commit (implementer plus lander; first part). The g11c view-struct leak (wrong code, exit 103): the backend value reclaim (`LlvmCleanup.reclaimValueWith`) reclaims the owned members of a view struct like a struct's (borrowed members are skipped by the same filter); IE-38: `LlvmValues.isPlace`/`addressOf` address a case payload (a guard closure capturing a payload binding); IE-04 (AX-B01): `MirFlowVerification.retirable` reads the checked context's Copy bound, so a `T: Copy` generic field or element overwrite is accepted (the Take-failure policy keeps the summary reading). Lander probes of every reclaim consumer (local, nested field, union payload, tuple, Option, taken into a call, returned, reassigned, member taken): each frees once (base 103). One three-review round (rules clear, code clear, tests blocked on a mislabelled case comment, fixed; a `for`-element IE-38 respelling marked for G5B). 12 g5 matrix cases (1 known-failure) and 13 corpus twins; tests step (corpus, smoke set with all additions, gates) 4,091/4,091; store 2,007: 1,862 ok, 58 unsupported, 87 marked, 0 stale; compare against main `38582dcc`: 6 changed (4 IE-04 audit probes internal MIR057 to accepted 42, the 2 g3b1 view-struct cases 103 to 40), plus 12 new cases | evidence under `F:/Buk-worktrees/borrow-fix-g5/.buk/reviews/borrow-fix-g5/`; open: G5B |
| 4 (follow-up) | G5B / BORROW-FIX-G5B | landed in this commit (implementer plus lander). WC-18 rest (MIR057): `MirMaterialization.substituteFunction` maps an owner-selected storage cleanup to the substituted owner's own cleanup, and `MirCallContracts.cleanupDispositionsByLocal` reads an expanded intrinsic cleanup as its owner cleanup's discharge; IE-16: `Provenance` reports a missing raw-reconstruction proof as the located rule `RawReconstructionUnproven`, rendered as SEM397 (RAW-RECONSTRUCTION-DIAG-001; backing, initialization and change access are unreachable from source); MIR061 x3: a Look parameter has no scratch owners (`BorrowIssue.scratchAllocatorOwners`); HIR056/MIR072: `OwnedArray.FromList` admits a non-retiring Take pass of a temporary only (never of a local), and its result is an owned temporary (`MirLowering.materializeOwnedTemporary`), which also fixes the base leak of an unbound FromList result (exit 103); IE-38 `for` element: `LlvmValues.addressOf` spills a lent payload view. One three-review round (rules blocked on the FromList temporary leak, fixed; code clear; tests blocked on evidence, ProjectionHostileTests run). 17 g5b matrix cases, 5 marks removed, 16 corpus twins; store and compare vs `9e152418`: rr01 internal to SEM397, g10b-sf-closure-owner internal to SEM150, 4 newly accepted (g10b closure scalar x2, g1c WC-18, g5 IE-38), the rest are other lanes' | evidence under `F:/Buk-worktrees/borrow-fix-g5b/.buk/reviews/borrow-fix-g5b/`; open: G5C, backlog `backlog-borrow-fix-g5b.md` |
| 4 (follow-up) | G5C / BORROW-FIX-G5C | landed in this commit (implementer and lander). IE-04 rest: a `requires T: Copy` bound counts as Copy in the published Take-failure disposition rows (coordinator decision under the owner's delegation, consistent with GC4), through one predicate `OwnershipObligations.takeFailureDispositionIndices` asked by the binder (FunctionSummaries), HIR (HirCallContracts), MIR (MirCallContracts, MirContracts, MirFlowVerification, MirMaterialization) and the projection verifiers, each under the Copy rows of the function templates and conformances in scope; interface-method rows stay abstract. 13 g5c matrix cases (4 source-free), 9 corpus twins; Std .bki semantic sections unchanged (20 packages). One review round (clear) | evidence under `F:/Buk-worktrees/borrow-fix-g5c/.buk/reviews/borrow-fix-g5c/`; backlog `backlog-borrow-fix-g5c.md` (forged-bundle parameter-key scope, interface-method bounds, decision row) |
| 3 (follow-up) | G10B / BORROW-FIX-G10B | landed in this commit (three writers plus one finisher). The RR-11 rest for owners that hold no view: the scratch allocation-backing recovery (`BorrowRecovery.recoverAllocationBacking`) follows allocation-backed owners (`AllocationBackedTypes`), callables' captures, Retain/Downgrade/Upgrade claims to their source's allocation, failure payloads, and the caller default for a call whose contract states no result fact (interface slot, callable type, template application); container mutator retention (`BorrowIssue.callRetentions`) keeps allocation-backed values; the source-free `From[String]`/`From[List[u8]]` BKI202 (G10R open item) fixed by one projected `HoldsNoView` walk (`BorrowClassifier.mayHoldViewOver`). The borrow recovery, forwarding, exports and raw-pointer loans keep the view gate (`canCarryView`): an owned claim borrows nothing of its source (finisher repair of a false SEM125 in `Iterator.Collect` over a Shared claim, `NativeConcurrencyTests`). One three-review round (rules and code blocked on dropped closure-capture loans, tests on base-parity escapes; repaired or marked for G10B2) plus one rules/code review of the finisher repair (clear). 56 g10b matrix cases (11 with known-failure marks, mostly G10B2) and corpus mirrors; compare against main `6dc0cfae` (1,963 programs, g10b against its compiler): 15 wrong code now rejected (SEM202/SEM351), 1 internal now SEM351, 3 internal BKI202 now accepted (valid source-free `From` conformances), 1 path-only LNK006; no other difference. Rebased on `53fbc018` (then `fca91ab2`, tooling only): tests step 3,961/3,961, store 1,908: 1,759 ok, 58 unsupported, 91 marked, 0 wrong code; compare against the `53fbc018` snapshot (2,036 programs): 5 changed, all of the classes above (3 g10 wrong code now rejected, `g10r-sf-from-take-string` newly accepted, the LNK006 path text), plus the 56 new g10b cases | evidence under `F:/Buk-worktrees/borrow-fix-g10b-f4/.buk/reviews/borrow-fix-g10b/`; open: G10B2 |
| 3 (follow-up) | G10B2 / BORROW-FIX-G10B2 | landed in this commit (implementer plus lander). Five of the seven items fixed: a helper storing a scratch-allocated owner into a Change parameter (`g10-rr11b-scratch-helper-store-change-param` and its source-free twin, SEM351: retention inference holders include `AllocationBackedTypes`, `MirSummaryScheduler`; `BorrowForwarding` counts a retained Take argument consumed when `callRetentions` recorded its retention, checks allocation-backed escaping stores, and rejects a Change parameter carrying a local allocator's backing loan), the StringMap scratch key (SEM202, by inference: Std `StringMap.Add` now publishes `backed\|r\|p0,p1`, was `backed\|r\|p1`; no other Std relation changed), a closure capturing the scratch allocator (SEM351: `undescribedBacking` follows the invoked callable; a recovered scratch allocator backs the carrier), a Retain of a raw-pointer-holding claim (SEM351: the backing recovery reads the whole loaded value). One three-review round (rules and code clear, tests blocked on missing temporary-result consumers: added). 22 g10b2 matrix cases (1 marked lost acceptance, G10B2B) and 25 corpus mirrors; six memory-safety corpus headers pin a duplicated SEM202 (G7). Compare against the `11704fc5` snapshot: 5 wrong code now rejected, 6 diagnostic count (duplicated SEM202), 10 new cases; new cases against the base compiler: 10 wrong code there, now rejected | evidence under `F:/Buk-worktrees/borrow-fix-g10b2/.buk/reviews/borrow-fix-g10b2/`; open: G10B2B |
| 3 (follow-up) | G10B2B / BORROW-FIX-G10B2B | landed in this commit (implementer, lander, finisher). An allocator input is a retention source: `MirRelationInference.inferRetentions` gives a Change parameter that stores an owner allocated in it a `BackedBy` retention of the allocator, `BorrowIssue.callRetentions` issues a scratch allocator argument's backing into the target, and `BorrowForwarding.parameterAllocationBacking` is narrowed to retained allocators (`g10b-param-allocator-store-change-param`, wrong code, now SEM202; a helper retaining its own scratch allocator through a callee, SEM351, base wrong code). An allocator lends no view: `MirRelationInference.allocatorBacking` makes an allocator input only a backing source of a result (base MIR061 for a scratch caller of `Fill(change out, in storage): Option[Span]`, now 42 inside the block and SEM202 outside; an outer `LineReader` grown in a scratch block, base use after free, now SEM202). A Shared Downgrade / Weak Upgrade keeps only its operand's backing facts (`g10b-downgrade-weak-outer-valid`, MIR062, now accepted). Std .bki: only `Std.IO.Buffered` (`ReadLine` retains its allocator in self, its line is also backed by it; private `PrepareSpace` likewise); `growth-allocation-retry` keeps its reader inside the scratch block. One review round (rules and tests blocked, both repaired; a rules/code review of the repairs clear). Open (backlog `backlog-borrow-fix-g10b2b.md`): the SEM329 binder cases, flow-sensitive allocation carriers (`g10b2-overwritten-in-block-valid`) | evidence under `F:/Buk-worktrees/borrow-fix-g10b2b/.buk/reviews/borrow-fix-g10b2b/` |
| 4 | G1c / BORROW-FIX-G1C | landed in this commit. WC-17 (structured-child capture storage sized from every nested start), WC-18 (an intrinsic cleanup of a storage owner keeps it live for its reclaim) and CS-24 (fail closed) fixed; 8 corpus cases, 20 matrix cases. Open with marks: IE-31 and IE-39 (G1c follow-up), IE-40 (now SEM351, G2a), a generic fallible Take List MIR057 (G5), a new MIR046 (unassigned); see the slice backlog | — |
| 4 (follow-up) | G1C2 / BORROW-FIX-G1C2 | landed in this commit (implementer plus lander). IE-31 (4 programs) and IE-39 (2) fixed, and the two g1b generic-helper HIR058 marks. Callable coercion retypes (call, callable-call, invoke success and projected-field results) admitted by HIR and MIR only through `callableTypeSatisfies`, LLVM rebuilds layout-identical callables; a `change`-passed callable slot is invariant (language/callables.md, SEM019; closes base wrong code for locals); Thread and Runtime Scope children prove Send (SEM297, proposed BF-G1C2; lost acceptance `g1b/generic-helper-n-parent-backed`); suspending Runtime Scope.Spawn work SEM231; an indexed write is a Panic edge (SEM170). One three-review round (rules blocked: Change write-back; code blocked: per-iteration alloca, MIR018 checked against the field type; both repaired; tests clear). 33 g1c2 matrix cases (5 marked: match arms HIR017, bounded interface HIR024, `catch` MIR013, Runtime struct failure HIR058, all same on base) and 30 corpus mirrors. Ladder on 9b4c9c4e: tests 3,989/3,990 (the one failure, an invocation widening through `change`, is the ruled rejection; test respelled, focused rerun green), store 1,790 ok, 58 unsupported, 88 marked; comparison against main 11704fc5: 8 differ (2 newly accepted, 6 internal errors to located rejections), 28 new cases. Still open: the MIR046 on `1 + Drain(take Events(take Scope(...)), x)` (marked) | backlog `backlog-borrow-fix-g1c2.md` |
| 4 | G3 / BORROW-FIX-G3 | G3a landed in this commit: WC-09 fail-closed (a Box reclaim or Shared payload discharge that reaches a MustDrop root without an exact cleanup is MIR055, known-failure pending the proposed generic MustDrop model BF-G3; a payload with cleanup is closed by the discharge, shown by observable cases); a Unit body falling through with an unconsumed MustDrop `take` parameter is SEM170, not HIR046. IE-12 and IE-36 stay marked, pending BF-G3. 20 matrix cases + 11 corpus twins; corpus 2,466/2,466; smoke + FactProducerGate 1,369/1,369; ArchitectureGate 11/11; store 1,779 = 1,639 ok / 58 unsupported / 82 marked / 0 wrong / 0 stale; compare against 0b8d48bd: no pre-existing case changed (one LNK006 path-text difference), the g3 base supplement differs in 8 cases (2 HIR046 to SEM170, 6 accepted with a lost obligation to MIR055), none newly accepted. Open for G3b: IE-13, IE-35, IE-37, FR-27 (HANDOFF in `.buk/reviews/borrow-fix-g3/`) | — |
| 4 (follow-up) | G3B1 / BORROW-FIX-G3B1 | landed in this commit. IE-13, non-generic IE-37, g1c and g11c MIR046 and a02 MIR052: the flow verifier counts checked-operation and snapshot dispositions (`MirTerminator.values` replaces its duplicate; an unclaimable snapshot fails closed, MIR015); an owned non-Copy temporary that a Look argument, a Copy field read, a List count read or a Shared read observes is stored in a hidden scoped local only where the consumer's result can hold no view (no implicit lifetime extension: `View(Mk())` kept stays SEM354); the right operand of `and`/`or` scopes its hidden locals; an awaited Take of a temporary moves out of a hidden local (rollback place). New binder rule SEM166: a MustDrop temporary observed by a field read, a Look argument or a Shared read (md09 newly rejected: accepted on base with a lost obligation). 37 matrix cases + 35 corpus twins and neighbours; compare against snap-11704fc5: md01 and g1c/mir046 internal to accepted 42, md02 internal to SEM166, the rest are G1C2's. Open for G3b-2 (known failures): md08 and md11 (`is`/match on a MustDrop temporary, MIR055; u02 wrong code on base), s06 and v05 (statement-scoped reclaim); g11c-viewstruct wrong code goes to G5; see `.buk/reviews/borrow-fix-g3b1/` | — |
| 4 (follow-up) | G3B2 / BORROW-FIX-G3B2 | landed in this commit (implementer plus lander). md08 and md11 fixed, with u04 and md13: a MustDrop temporary as an `is`/`match` subject is SEM166 unless its patterns discharge it on every path (`BodyBinding.patternTemporaryProblem`: an `is` on a sum without exact cleanup whose cases other than the one taken by irrefutable payload patterns hold only exact-cleanup MustDrop payloads, MIR's residual-pattern cleanup, the selected-case exemption for a @must_drop sum only on a negated test; otherwise every pattern consumes the complete owner, irrefutably for `is`); a closure body falling through with an unconsumed MustDrop `take` parameter is SEM170, not HIR046 (one helper with functions). u02 was not wrong code (residual Close observed once). One three-review round (rules blocked on false rejections of structural payloads taken by `is .Some(p)` and for loops over such items: repaired; code and tests clear). 34 g3b2 matrix cases (5 marked for G3b-3) and 20 corpus twins and neighbours, including catch arms and a match on a take parameter. Ladder on 9e152418: tests 4,111/4,111, store 1,893 ok / 58 unsupported / 91 marked; compare against snap-38582dcc: md08 and md11 internal to SEM166, the rest G5's; new cases against the base compiler: md13, u04, cl01 internal to SEM166/SEM170; none newly accepted | backlog `backlog-borrow-fix-g3b2.md` |
| 4 (follow-up) | G3B3 / BORROW-FIX-G3B3 | landed in this commit (implementer plus lander). Statement-scoped reclaim of observed temporaries (ownership.md: a computed non-Copy argument lends within its call statement; no lifetime extension): every expression statement (let, assignment, field assignment, expression statement, return, `use`) and every if/while condition is a statement frame whose hidden temporaries end where it completes; every Look argument of an owned temporary (also through a field chain) and List/SmallList `AsSpan` of a temporary receiver are stored; a view kept past its statement is SEM354 at the lending call (`return View(Mk())` SEM351 -> SEM354), the partition keyed by an explicit statement-temporary test (`MirValue.isProducedInPlace`, loan issued on it in its statement). s06, v05, st01, st02, st05, st06, st07 fixed (internal -> 42); new g3b3 cases a01-a13 (accept 42), x01-x06 (SEM354), a14 marked (MIR056: a MustDrop return spill from a temporary with an active defer, internal MIR046 on base). One three-review round (tests blocked on a `use` initializer with a temporary, internal MIR025, fixed: the cleanup registers before the frame ends; the return spill leaves its temporaries to the exit reclaim; ladder caught SEM202 -> SEM354 relabels of moved payload owners, fixed by the explicit marker). Backlog in `.buk/reviews/borrow-fix-g3b3/`. | — |
| 4 (follow-up) | G3C / BORROW-FIX-G3C | landed in this commit (implementer plus four landers). BF-G3 (ratified): a generic parameter admits a cleanup carrier only under `requires T: MustDrop`; an unbounded parameter receives none (SEM095 at the selecting call, with the argument and conforming type named). Ruling (A): a template is checked once against its bound (a MustDrop-bounded T must be consumed on every path; an unbounded T has no obligation). Ruling (B): the associated types of an unbounded parameter's constraints count. IE-12, IE-36 and the wc09 internals become located SEM095; the old wc09 Box/Shared cleanup controls are rejected; the IE-37 template rule is dropped and lowering reclaims a discarded owned temporary in its statement frame (discards run). Std bounds: Std.IO ReadUpTo/WriteAll/Copy/ReadExact, Std.IO.Buffered LineReader.ReadLine/ReadSpace, Std.Kernel Iterator.Map/MapError + MapIterator/MapErrorIterator conformances + InvokeMapTransform/InvokeMapErrorConvert, Std.Thread Spawn/ThreadHandle.Join, dogfood bsum SummarizeReader. Open: Channel with MustDrop payloads (SEM095 without a location, G7 plus a Std slice), MapError over MustDrop items (MIR034, base parity, marked), associated-type precision. Backlog in `.buk/reviews/borrow-fix-g3c/`. | — |
| 4 (follow-up) | G3B4 / BORROW-FIX-G3B4 | landed in this commit (implementer plus lander). With-update has two shapes in `ConstructionBinding`: the carrier (unchanged) and a destructure-and-rebuild `match` (BA14). w03 (base: Close ran on the retired source and the result) and IE-35 w03p (HIR046) are a located SEM118: an exact-cleanup owner keeps one carrier field. FR-27: plain-struct multi-moves, replaced non-Copy fields and all-replaced updates are accepted; a replaced field whose old value needs an explicit disposition (MustDrop, Shared) is SEM118 (was HIR046). Replacements run in source order; from the first non-Copy replacement on, reading the source is SEM118 and a transfer followed by an exit is SEM173 (types.md). An explicit `take` of a `match` result (also the rebuild `match` of a with-update) binds as the value (fixes MIR032 on `return take match/with`). 42 g3b4 matrix cases (1 marked: loop-carried SEM123; the generic cases carry `requires T: MustDrop` after G3C) with corpus twins. Review d (delta): pre-existing MIR032 on a MustDrop field of a Look parameter as a match-arm result goes to the fix round; backlog `backlog-borrow-fix-g3b4.md` | — |
| 4 (follow-up) | SMALL1 / BORROW-FIX-SMALL1 | landed in this commit (implementer plus finisher). Three small items. (1) G5C backlog F1/F3: the projection verifiers re-derive Take-failure rows per declaration under its own Copy bound plus the bounds of the conformances that bind it as a member (`ProjectionTypeIndex.declarationCopyBound`); interface methods stay abstract (`CopyBounds.concrete`, one allowlisted site); forged-row test in `GenericCopyBoundTests`. (2) The G3B4 review-d MIR032: a non-Copy field projection as a match or catch arm result follows the ordinary transfer rules (`BodyBinding.bindArmResult`): out of a Look root SEM207, out of a Change root or a sibling-carrying owner SEM124, and a transfer that would retire a single-field owner inside an arm is SEM124 with the owner's state restored; write-token field projections stay the arm's value (reborrow, or the shared downgrade TokenReach follows), as on base. Lost acceptance by design: a Look parameter's move-only field observed through arms (base copied a move-only value) is SEM207. (3) `let d = take t with {...}` under `requires T: MustDrop` is SEM166 (BF-G3; pinned with the concrete twin and the accepted direct return). 35 small1 matrix cases (3 marked: write-token arm results returned or let-bound stay MIR032 at base parity, IE-06/G4) with 30 corpus twins; tests 4,953/4,953; store 2,433 ok, 54 unsupported, 54 marked. Backlog `backlog-borrow-fix-small1.md` (includes the pre-existing BKI229 refusal of an honest fallible generic capsule) | — |
| 4 | G6 / BORROW-FIX-G6 | queued | — |
| 4 | G6B / BORROW-FIX-G6B | landed in this commit (implementer plus lander; G6-2 binder/surface false rejections). OOS-02 (`[access …]` after a result or failure type), FR-11 (`take x[a..b]` passes the fresh slice view; `take x[i]` stays SEM124), RR-27 (an unmarked Copy field to a Take parameter is a copy; non-Copy stays SEM124), FR-12 (`for … in take (x)`), FR-13 (List/OwnedArray field `AsMutableSpan`/`Mut` on mutable general receivers; `PlaceBinding.mutableReceiver` refuses a receiver that crosses a shared View: base internal HIR058/HIR041 become located SEM202, no valid program lost) and RR-20 (a `take self` slot has the receiver as a transfer source, BA1; the default reading adds `BackedBy(result, self)`) fixed. The MIR027 conformance relation leg now skips contracts P3 did not produce (Unavailable), as P6 refinement does, so the export check reports the located SEM351 (rr20 take-self and take-param own storage; base SEM355 and internal MIR027). One three-review round, all clear, no blocker. Deferred: RR-31 and FR-25 (G5), MutableSpan element assignment (feature slice). Corpus and smoke in the ladder; g6b cases 33/33 | landed in this commit |
| 4 | G6A / BORROW-FIX-G6A | landed in this commit (implementer plus lander; G6-1 HIR internal errors). RR-16 (an interface slot lends a List or OwnedArray by Look or Change; only a Box parameter must be taken, SEM149/SEM153: one HIR helper for HIR022 and HIR025, MIR `IsMirBox`), RR-17 (HIR047 asks ownership only: a call or unary result of a `use` owner is fresh, its view escape is the borrow check's SEM351/SEM202), IE-11 (a closure literal carries its callable type's no_panic/no_trap/noalloc ceilings, SEM309; a declared `noalloc` function that allocates is a located SEM309, once per function: @cleanup/defer stay SEM168, conformances SEM191), the HIR004 `use … catch` initializer and the m07 MIR025 match subject fixed; G2B2's `shared-get-local-owner-escapes` and G10B's `upgrade-claim-escapes` marks removed (SEM351). One three-review round (code blocked: duplicate SEM309, repaired; rules and tests clear). 35 g6a matrix cases (1 marked for G6C) and 34 corpus mirrors. Ladder on 01dccd8c: tests 4,494/4,494, store 2,022 ok / 54 unsupported / 82 marked; compare against snap-42c641c5: i06a internal to SEM309, rr17 and g10b internal to SEM351, rr16 newly accepted (confirmed) | backlog `backlog-borrow-fix-g6a.md` |
| 4 (follow-up) | G6C / BORROW-FIX-G6C | landed in this commit (implementer plus lander). m2 HIR022 (IE-21) already accepted on base, pinned (two spellings). MIR056: lowering stores a non-retiring transfer of a value produced in place as the value itself (`transferOwnedLocal`), so `return shared.Retain()` / `Downgrade()` / `weak.Upgrade()` / `return MakeH(..)` under a `use` owner (m7 weak-outlives-shared) accept with one cleanup of the owner; MIR056's verifier is unchanged. MIR052: the "escapes into storage" check reads `heldPlaces` (each held constituent at its own type; calls and refcount claims hold fresh values), stricter for owners nested in aggregates and no longer refusing Copy projections (`Handle { N: h.N }`). HIR047: a match result holds its subject only through a binding arm. HIR051: a conformance's own stricter noalloc is SEM309 (`slotCeilingViolations` is SEM191's one predicate). 16 base internals newly accepted plus g6a `upgrade-use-weak-returned-valid` and g3b3 a14 (marks removed); confirmed with cleanup-counting probes. 37 g6c matrix cases, 37 corpus mirrors. One three-review round (code blocked on a stale size-ceiling row: removed; rules and tests clear) | backlog `backlog-borrow-fix-g6c.md` |
| 5 | G8 / BORROW-FIX-G8 | queued; scanner before G7 | — |
| 5 | G8A / BORROW-FIX-G8A (part a) | landed in this commit (implementer and lander). Tests only, no compiler change. RR-32: the BA3 scanner (`FactProducerGateTests.FactProducerScan`) flags `_`, any lower-case or `_`-prefixed binding, tuples of those with guards, aliases or parentheses, partial tuple wildcards, or-patterns ending in a wildcard, mid-line arms (one-line `match`, `function`) and arms whose arrow is on a later line; it reads patterns at the bar's bracket depth (nested or-patterns) and keys each arm by its nesting path (`outer/inner`), with a positive and a negative self-test per form. RR-35: the eight unscanned MIR files are scanned and the size rule covers every scanned producer outside the Borrow* modules. RR-34: every entry of `FactProducerGateAllowlist.fs` was read and carries a true category; "open:" entries (absent, leaves, accepts, successors) are reachable fail-open defaults kept only for the ratchet and are backlog. 694 catch-all sites in 504 path entries and 134 oversized functions are allowlisted; no compiler site was changed. | — |
| 5 | G7A / BORROW-FIX-G7 (part a) | landed in this commit (implementer plus lander). Diagnostics only, no verdict change. One SEM202 per source conflict (DQ-01, DQ-19): `MirSourceDiagnostics.conflictKey` groups by function, conflict-point start and borrowed place, so several MIR accesses of one operation, several items borrowing the place and generic instances report once; the witness is the live view the user must end (a non-read access first, then a loan with a later use, then a named item other than the place, then loan rank), and identical rendered rule reports collapse. DQ-03/DQ-16: a read conflict says "is read here", a move "is moved here"; the SharedTokenWrite text names write authority reached only through shared access. RR-30 (rr30a): SEM149 names the storage owner's type and advises spellings the binder admits. Astra C03 / RR-29 hint: the SEM125 advice says a hoisted view stays live and names `requires T: Copy`. 319 corpus fail headers swept to one positioned SEM202 per conflict (header lines only). Cases: g7 dg01, d06 (matrix and corpus), rr30a fail/run pair, c03 pair; message pins in `BorrowRelationNativeTests` and `BindingHirTests`. One two-review round (rules and code blocked on the witness order and the SEM149 advice: repaired). Ladder on the 560cd93d rebase: tests 5,038/5,038, store 2,514 ok / 54 unsupported / 58 marked; compare against snap-560cd93d: 719 changed, every one rejected before and after with the same non-SEM202 IDs and exit (323 message, position or explain only; the rest fewer SEM202 reports, never zero); newly accepted none; no internal error. The lander corrected the sweep's header positions, which were taken before the duplicate header lines were removed, and swept the G2C2, G2C3 and box-take fail cases that landed meanwhile; tests on the be15bbc3 rebase 5,104/5,104 | backlog `backlog-borrow-fix-g7.md` |
| 5 | G7B / BORROW-DIAGNOSTICS-001 | implemented in this PR: authentic generic/source-free origins; located SEM095 requirements; operation/effect SEM168; typed SEM356/SEM359 mismatches and source names; conditional SEM125 hoist/Copy/capture advice; SEM202 wording, live witnesses and distinct unnamed roots; ce01/i01 source admission now located SEM207 with the HIR invariant retained. RR30b preserves settled SEM117 retirement, a current control and valid neighbor; its old SEM125 oracle remains historical. No retirement timing or ordinary verdict changes. | [Exact evidence and three reviews](../assessments/borrow-diagnostics-001/README.md). Strict store/focused/artifact comparisons pass; whole qualification remains uncleared for 32 historical disagreements and i18/no-Std. Unassigned G7 backlog items (PP-03, R8/S1b suggestions, SEM019/control-pattern/cascade/await labels) remain open; this bounded PR does not close all G7. |
| 5 (new) | G12 / BORROW-FIX-G12 | landed in this commit (implementer plus lander). Closure environments (BF-G12): a callable value holding a frame-local closure environment may not outlive its frame, SEM351 (new rule `FrameEnvironmentEscape`). `BorrowIssue.closureCaptureDependencies` yields a `FrameEnvironment` dependency for a capturing closure literal of callable type, issued as a carrier loan on a sentinel place that nothing accesses and no relation authenticates; the return export, every `fail` exit and a writable store reject it. No spelling gives a closure environment stable storage today (`CallableBox` is not implemented). Wrong code on the base, now rejected: returned closures (let, copy, branch, struct, tuple, Option, nested, generic Take, MustDrop capture, async, Box), stores into Change and List parameters and through retaining callees, `fail`, and a capturing closure built in a Thread Scope body and taken into a child (its environment lives in the body frame, which returns before the join). OwnedArray reclaim: `LlvmCleanup.reclaimStorageBacking` reads the provider and context words from `unit.Layout.StorageOwners` (OwnedArray used Box's words; base exit 103, now 42). One three-review round, all clear; the lander repaired the fact-producer gate (catch-all attribution and nested-function size). 23 g12 matrix cases and 23 corpus twins; RR-10 run twins respelled through a callable parameter; four memory-safety Thread Scope cases respelled with the child capturing the place directly. Compare against the `e5a1d202` snapshot: 26 changed (8 accepted to SEM351, all wrong code on the base: 7 RR-10 returned closures and `g1a/rr12-write-after-scope-valid`; 13 rejected to SEM351; 5 text only), plus the 23 new cases; newly accepted none; no internal error. Std `.bki` semantic sections unchanged | evidence and backlog under `F:/Buk-worktrees/borrow-fix-g12/.buk/reviews/borrow-fix-g12/`; open: exact closure retention through an unrelated callable result (base parity), the rule's text in callables.md, relayed RR-10 negative twins (`backlog-borrow-fix-g12.md`) |
| after wave 5 | BOX-TAKE-PAYLOAD-001 | landed in this commit (implementer plus two landers). `Box[T].IntoInner(take self): T` through binder/HIR/MIR/LLVM: the Box binding is consumed, its backing reclaimed once, the payload a fresh owner; a MustDrop Box returned straight from `Box.Create(..) catch` keeps its backing (base MIR032). Payload loans (BA1) in every consumer: let, var, assignment, return, tuple and view-struct aggregates, generic `Unwrap[T]` (base internal MIR061; BorrowClassifier.Carries makes a moved owner a transfer source of what it holds) and an interface slot through a generic caller; the loan recovery follows payload-preserving operations (IntoInner, Shared.Retain, FromList), which also fixes main's Shared.Retain write-while-live wrong code (exit 7, now SEM202). Two review rounds (round 1: two blockers, repaired by lander 2; focused re-review clear). 53 box-take matrix cases (4 marked: temporary receiver SEM207, Box[List] SEM150, local view-struct field store SEM351, computed argument SEM354) and corpus twins. Ladder: tests 5,089/5,089, store 2,576 ok / 54 unsupported / 60 marked, compare against snap-560cd93d: 4 changed (G2C3's g2c2 cases), new cases only otherwise; newly accepted only the box-take run cases (base SEM105) | backlog `backlog-box-take-payload-001.md` |
| after wave 5 | W05 / BORROW-FIX-W05 | landed in this commit (writer). The last known wrong code (G4B2B5 review (a) w05): after `var s = h` the checked element read `s.A[0]` of a fixed-array token field did not keep the whole-holder reborrow of `h.A` live to its consumer, so `W2(s.A[0], h.A[0])` passed one token twice (exit 14). `BorrowAccesses.useCarriers` now chains the loans derived from a held-token reborrow's carrier (as for an ordinary loan); other carrier guards keep their rule. Fixed (base wrong code, now SEM202): call pair, write through the holder while the element argument is live, affine index, alias of alias, field-path holder, `var x = h.A`, Change pass, tuple holder, alias redeclared in a loop, a non-zero index; the g4b2b5 known-failure mark removed. Newly accepted: none. Newly rejected: distinct constant elements `W2(s.A[0], h.A[1])` (base accepted; swapped order already SEM202), pinned known-failure (follow-up: per-element held-token reborrows). Cases: 19 in `tests/borrow-matrix/w05` plus 15 corpus mirrors; g9-rr02b expects two more SEM202 (same verdict) | reviews (a) and (b) clear; backlog `backlog-borrow-fix-w05.md` |
| after wave 5 | DEFER-ALIAS / BORROW-FIX-DEFER-ALIAS | landed in this commit (writer). The G4B2B5 regressions an independent verification found: F1 (MAJOR) a `defer` writing through a BA10 alias was an internal HIR004 (Change capture of the immutable alias local); a field or element write through a directly held write token is now a Look capture of the token (OD2b; one capture-demand walker for defers and closures), so the write is accepted and a holder write while it is pending is SEM202. F2 a defer reading through the alias was a spurious SEM125 at column 1: a source pattern binding is no MIR argument temporary any more, so its use carries its loans instead of re-evaluating its initializer. F3 (IntoInner of a taken Box inside a fallible function, SEM351 at the caller) is not a failure-edge escape (it fails with no `fail` on the path); pinned as a marked case. 24 matrix cases (`tests/borrow-matrix/defer-alias`, 2 known-failure: F3 and the pre-existing HIR004 of a defer writing through a token field of a `let` local) and 22 corpus mirrors; newly accepted: 12 defer/closure programs through an alias or a directly held MutView (base: HIR004, SEM125 or SEM015). Ladder at the candidate: tests 5282/5282, store ok 2736 (+54 unsupported, 56 known-failure), compare 0 unexplained (3 changes from W05). | — |

G9 execution evidence is retained locally in
`F:/Buk-worktrees/borrow-fix-round-001-coord-20260928/g9-main-root-verification.json`
and `g9-main-cases-20260928/results.json` (26 `ok`, every other class zero).
The candidate ladder, full comparison, three review reports and non-blocking
backlog are under `F:/Buk-worktrees/borrow-fix-g9/.buk/reviews/borrow-fix-g9/`.
The full comparison records 20 accepted-to-rejected corrections, three
individually justified RR22 representations becoming accepted, and one
unchanged pre-existing LNK006 failure with generated-path text variation;
there are no new internal outcomes.

G4a's fresh main proof is retained locally in
`F:/Buk-worktrees/borrow-fix-round-001-coord-20260928/g4a-main-root-verification.json`
(87 `ok`, every other class zero; compiler `8de63e54`, no compiler source
changes). An initial integration run accidentally used a pre-review binary;
it is preserved separately and is not current-compiler evidence. The rebuilt
run verifies both cleanup negatives and the two fixtures whose blank-line
trailing spaces were removed before publication. The full comparison,
three review reports, repair dispositions and nonblocking backlog are under
`F:/Buk-worktrees/borrow-fix-g4a/.buk/reviews/borrow-fix-g4a/`. All 17 newly
accepted representations retain their individual rule justifications;
the 79 differences include four additional cleanup rejections. RR-11's
baseline runtime variation and the existing LNK006 path variation remain
classified separately from corrections.

After wave 5 and BOX-TAKE-PAYLOAD-001, the final full suite, triples with
twins and assessment probes must pass before the closeout ends BA5/BA7/BA18
and restores the strict harness.

## Groups

Sizes: small (under a day of one writer), medium (one to two days), large
(split into the listed parts, each one slice).

### G1 structured children and closure captures (three slices)

**G1a reservations and capture accesses (wave 2, large, P1).**
- Findings: WC-10 (with Astra's smaller repro A01), WC-11, WC-14, RR-12;
  FR-28, DQ-04, DQ-20.
- Start: resume R2b (`slice/scope-spawn-capture-002`, see
  [Deferred branches](#deferred-branches)): it already makes a closure
  literal's captures call accesses and keeps a structured child's shared
  reservation until the join. Finish its open items: reserve the captured
  place as well as its carried loan (for Look and Change); give
  `MirScopeSpawn` capture accesses at the spawn (WC-14); dedupe the SEM202
  flood (one diagnostic per structured shared loan). RR-12: the child's
  reservation covers the loans its captured closures carry until the join.
  A01's point: a closure literal's Change capture must conflict with loans
  that were live before the call, not only with the other arguments.
- Files: `src/Buk.Mir/BorrowAccesses.fs` (`addCallAccesses`,
  `addStructuredChildReservations`), `src/Buk.Mir/BorrowIssue.fs` (capture
  loans), `compiler/borrow-solver.md` (concurrency paragraph). The
  `MirClosedThunk` Take-capture arm belongs to G10: rebase on it.
- Collisions: G11 (`BorrowAccesses.readArguments`, `MirLowering`), G10
  (landed before).
- Cases: `BL/fx04` to `fx07`, `RR/rr12`, `AX/a01-*` (with the controls
  `a01-p42`, `a01-p10`), R2b's corpus cases and its reviewers' c03, c05, c08,
  c16, s03, s04, s18 (in its handoff), a Runtime Scope fail case, a pinned
  field-granularity case.
- Acceptance: every listed probe gives its header's verdict; one SEM202 per
  conflict on the split case; the guardrail list is empty or justified.

**G1b the Spawn retention fact (wave 3, medium, P1).**
- Findings: RR-09 (the dead frame and the race), WC-08, RR-25.
- Fix: state the retention of the work in the scope (`[backed_by(self,
  work)]`, BA8) on `Std.Thread` and `Std.Runtime` `Spawn`, so the child's
  captures are carried by the scope handle until the join: a helper-local
  capture then escapes (SEM351) and the body's later write conflicts
  (SEM202). This is reasoned, not prototyped: prove it on `RR/rr09a`,
  `rr09b`, `BL/fx01`, `fx02` first; if the fact cannot express it, the
  fallback is a MIR rule in `addStructuredChildReservations` that a
  structured child's captures outlive the function that spawns it (SEM351
  for a local of a function that does not own the scope). RR-25: infer the
  closure literal's failure type from the expected work type
  (`ConcurrencyBinding.structuredSpawn`).
- Files: `lib/Std.Thread/` and `lib/Std.Runtime/` (the `Spawn` signatures),
  `src/Buk.Mir/BorrowAccesses.fs`, `src/Buk.Semantics/Binding/ConcurrencyBinding.fs`.
  A Std signature change: compare the Std `.bki` sections and list every
  changed published relation in the commit.
- Acceptance: `RR/rr09a` SEM351, `rr09b` SEM202, `fx01`/`fx02` rejected,
  `rr25` accepted with 42; the `ThreadScope*` and `RuntimeScope*` test
  classes pass.

**G1c structured-child codegen (wave 4, medium, P1 and P2).**
- Findings: WC-17 (two `Handle(take scope.Spawn(…))` crash), WC-18 (a
  generic `Consume[E](take outcome: ThreadScopeOutcome[E])` traps), CS-24
  (the retained `Thread.Spawn` callback passes captures by value), IE-31,
  IE-39, IE-40's MIR062.
- Files: `src/Buk.Backend.Llvm/LlvmConcurrency.fs`, the generic
  `ThreadScopeOutcome` cleanup, HIR structured captures and callable
  signatures.
- Cases: the R2b and R8 reviewer programs named in the backlog rows; write
  fresh minimal programs where they are local-only.

### G2 relation inference and summaries (two slices)

**G2a relation inference (wave 2, large, P1).**
- Findings: WC-15, IE-17, IE-18, IE-19, IE-20, FR-14, FR-25, RR-10.
- Start: resume R3 (`slice/relation-ice-001`, see
  [Deferred branches](#deferred-branches)). It is based on `3ebacc43`, before
  S4 split the files it edits: re-apply it by hand on current main rather
  than rebasing blindly; its 45 corpus cases and the review fixes carry over.
  Fix its blocking findings first: (1) a Change pass or capture is an
  in-place write into the whole local (relation sources join per local), or
  restore the old fail-closed guard for those forms if Std breaks; (2) the
  MIR061 on a closure storing an exclusive reborrow of one capture into
  another (`BorrowRecovery` callback-store recovery; fail closed with SEM351
  otherwise); (3) formatting. RR-10: a returned closure's result relation
  includes every parameter whose value (or snapshot) its environment carries.
- Files: `src/Buk.Mir/MirRelationInference.fs`, `BorrowRecovery.fs`,
  `BorrowForwarding.fs` (recovery side), `CallableContract.admits`,
  `compiler/borrow-solver.md` ("Local values in inference").
- Cases: `BL/ri01`, `ri02`, `ri05`, `ri06`, `ri08`, `i10a`, `i10c`, `i22`,
  `i24`, `vt09*`, `ra02b`, `RR/rr10`, R3's 45 corpus cases and the review
  twins named in its handoff.
- Acceptance: the probes' verdicts; the Std `.bki` section compare lists
  every changed Std relation in the commit.

**G2b summary scheduler (wave 3, medium, P2 then P3).**
- Findings: RR-13 (budget and ceiling; also TG-12), RR-14, RR-15, RR-43 (=
  Astra C01), WC-07 (P1), IE-23, RR-37, CS-10; then FR-03 (= Astra C04, the
  failure-payload relation) and, if capacity allows, FR-15, FR-16.
- Fix: a ceiling that bounds every inferable fact and a budget from the
  component's lattice height, with a test that reaches exhaustion; the P3c
  completion describes the forwarded dependency of a Copy value of parameter
  type; an application's unspecified contract becomes Unavailable with a
  named error (never `[]`); a default body is checked against the slot's
  completed (EL1) contract, not an empty one; the SCC step joins with the
  iterate; generic conformances in `refinementViolations`; failure payloads
  keep transferred dependencies.
- Files: `src/Buk.Mir/MirSummaryScheduler.fs`, `BorrowExports.fs`
  (`weakensSource`, `verifyResultContract`, `authenticateFailure`),
  `src/Buk.Semantics/Hir/HirLowering.fs` (about :611), `Projection.fs`
  (`statedAssociated`), possibly `DeclarationCompletion.fs` for RR-43 (then
  G6 lands after G2b).
- Cases: `RR/rr13a` to `rr13d`, `rr14`, `rr15a` to `rr15d`, `rr43a`,
  `rr43b`, `AX/c01-*` (controls included), `BL/s1a-p18`, `s1a-p19`,
  `BL/f03`, `AX/c04-p51`.
- Acceptance: no MIR061/MIR062 on the valid probes; the invalid twins give
  SEM202/SEM356, never an internal error.

### G3 ownership obligations (wave 4, medium, P1 and P2)

- Findings: WC-09 (P1: generic `Box[T]`/`Shared[T]` with a MustDrop `T`),
  IE-12, IE-13, IE-35, IE-36, IE-37; FR-27 (BA14 ratified).
- Files: `OwnershipObligations`/`cleanupShape`, the obligation checks at
  instantiation, the Box and Shared intrinsics, the binder's with-update
  (after G4b).
- Cases: `BL/fx03`, `gp01`, `gp02`, `md01`, `md02`; the R5 probes named in
  the backlog rows.
- Then [BOX-TAKE-PAYLOAD-001](BOX-TAKE-PAYLOAD-001.md) as its own slice (the
  roadmap's next step after the round).

### G4 stores and bindings in the binder (two slices)

**G4a stores (wave 1, large, P1).**
- Findings: RR-01's binder half (with WC-16's binder half), WC-12, RR-18,
  RR-24, IE-33.
- Fix: route every store's value (local, field, element, aggregate-literal
  field) through `bindOrdinaryTransfer`, the binder's one transfer rule; a
  non-Copy field operand either retires its whole-owner field root or is a
  located SEM124 until place analysis. The original `RR/rr01a` has only one
  non-Copy field: reuse the existing whole-owner proof, retire its root and
  preserve its expected exit 42. A separate multi-owner partial move remains
  a located SEM124. This execution decision supersedes the planned blanket
  SEM124 fallback; the candidate's retirement and cleanup require review.
  Ignore Copy
  values in the `use`-escape check (RR-24).
- Files: `src/Buk.Semantics/Binding/BodyBinding.fs` (`AssignmentStatement`,
  `FieldAssignmentStatement`, `bindOrdinaryTransfer`, `armedLocals`),
  `StorageBinding.fs`, `PlaceBinding.fs`.
- Cases: `RR/rr01a` to `rr01h`, `rr18a`, `rr18b`, `rr24`, `BL/fx08`.
- Acceptance: no probe runs wrong; original `rr01a` exits 42 after whole-owner
  retirement and its unproven partial-move sibling gets SEM124; `rr18*` a
  located diagnostic, no HIR004.

**G4b bindings (wave 2, BA10 ratified; medium, P1 and P2).**
- Findings: RR-02's binder half (the `is` rule of BA10), WC-13, IE-05,
  IE-06, IE-09, IE-10, IE-14, IE-32.
- Files: `BodyBinding.fs` (`IsExpression`), `PlaceBinding.fs`,
  `src/Buk.Mir/MirLowering.fs` (`transferOwnedLocal`, `retireClosureCaptures`).
- Cases: `RR/rr02a` to `rr02c`, `BL/fx09`, `i03a`, `vt01`, `vt02b`, `vt03`,
  `i01`, `ce01`, `ib01`, `il01`.

### G5 MIR materialization and backend (wave 3, small, P2)

- Findings: IE-04 widened by Astra's B01 (a Copy-bounded generic field or
  element overwrite is MIR057: `MirFacts.summaryDispositionCopy` uses
  `CopyBounds.concrete`, so `MirFlowVerification.retirable` drops the
  template's `T: Copy` proof; separate the overwrite's contextual Copy proof
  from the Take-failure summary policy, do not weaken the verifier), IE-16,
  IE-34, IE-38, IE-40's MIR019.
- Files: `src/Buk.Mir/MirFacts.fs`, `MirFlowVerification.fs`,
  `MirMaterialization.fs`, MIR value verification,
  `src/Buk.Backend.Llvm/LlvmValues.fs` (`addressOf` for `MirCasePayload`).
- Cases: `BL/i11a`, `AX/b01-*` (the positive stores AND the negative
  retention twin: Astra showed the negative case alone hides the invariant),
  `BL/rr01-raw-reconstruction`.

### G6 binder and HIR surface (wave 4, medium, P2 and P3)

- Findings: RR-16 (HIR022 on an interface slot with a List parameter),
  RR-17 (HIR047), OOS-02, IE-11, FR-11, FR-12, FR-13, RR-20, RR-27, RR-31.
- Files: `Syntax.splitEffects`, `DeclarationCompletion.fs` (RR-20: add the
  Take receiver to the slot's sources), `src/Buk.Semantics/Hir/HirCallContracts.fs`,
  `HirOwnershipVerification.fs`, `ArgumentBinding.fs`, member resolution.
- Cases: `RR/rr16`, `rr17`, `rr20`, `rr27`, `rr31`, `BL/f18`, `f19a`,
  `i06a`.

### G7 diagnostics (wave 5, medium, P3)

- Findings: DQ-01 to DQ-03, DQ-14 to DQ-19, RR-30, RR-44, Astra C02 (the
  zero-range source-free SEM125: carry the template identity and
  instantiation origin), Astra C03 (offer hoisting only when it ends a
  transient access), and the hints of the Claude report's section 4: R8's
  `[copy x]`, M3's whole-variable note, S1b's `[access look p]` note,
  SEM125's `requires T: Copy` (RR-29), SEM168 naming the operation,
  SEM356/SEM359 naming the retained input, PP-03's `.AsSpan()`.
- Files: `src/Buk.Compiler/MirSourceDiagnostics.fs`, message texts,
  `MirMaterialization` origin propagation.
- Cases: `RR/rr30a`, `rr30b`, `AX/c02-token-twice-source-free/`,
  `AX/c03-*`, `BL/dg01`, `d06`, position-pinned corpus cases.

### G8 structure, tests, tooling and docs (wave 5; the scanner part may start any time; medium)

- **Before the strict gates return:** RR-32 (the BA3 scanner in
  `tests/Buk.Tests/FactProducerGateTests.fs` must match any lower-case or
  `_`-prefixed binding arm, mid-line arms and partial tuple wildcards, key
  arms by definition line or full nesting path, with a self-test per form);
  RR-34 (true reasons in `FactProducerGateAllowlist.fs`); RR-35 (scan the
  unscanned MIR files with ratchets); RR-38 (the split-source reborrow
  matrix case, a second spelling for each single-pin audit hole, and a small
  on-demand mutant script with the Claude report's six mutants plus a Take
  move, a store transfer, the argument evaluation window and a child's
  reservation).
- **Tooling:** Astra's harness gap AX-H1: a `.bki`-only mode for the
  matrix's `main.buk` + `lib.buk` cases (build the library, hide its source,
  compile the consumer from the `.bki` only; Astra's driver is sketched in
  the [astra probes README](../assessments/borrow-re-review-2026-09-astra-probes/README.md));
  new generator values K `fieldstore`, `elemstore`, `isbind`, `ownertake`,
  W `midarg`, C `scratch`, and a B value for a helper that receives the
  scope. `tools/` changes are tier C after the round.
  [BORROW-EVIDENCE-001](BORROW-EVIDENCE-001.md) implements this bounded tooling
  surface in this PR; its [evidence](../assessments/borrow-evidence-001/README.md)
  keeps whole-scope qualification blocked on historical probe mismatches while
  reporting exact store/artifact/generator/native-root scopes separately.
- **Structure:** RR-39 (a MIR ownership verifier for a storage owner copied
  into two carriers, after G4a), CS-15, CS-17, CS-18, CS-19, CS-26 to CS-28
  and the other CS items.
  [BORROW-OWNER-INTEGRITY-001](BORROW-OWNER-INTEGRITY-001.md) implements RR-39
  and the finite RR-33/RR-36/classifier repair in this PR. Its
  [reconciliation](../assessments/borrow-owner-integrity-001/README.md) records
  exact checks and preserved qualification limits;
  [BORROW-STRUCTURE-FOLLOWUP-001](BORROW-STRUCTURE-FOLLOWUP-001.md) owns the
  bounded CS-15/18/19/26/28 reconciliation, implemented in its PR with
  [owner dispositions and evidence](../assessments/borrow-structure-followup-001/README.md).
  Other CS rows remain open.
- **Docs:** RR-40 (`compiler/borrow-solver.md`), DOC items, a latent-case
  corpus pin for RR-42 after BA15.
- **Tests:** add every fixed probe of both re-reviews to the S3 sample's fixed
  core (hard rule 2 does this per group; G8 checks it is complete), TG items.

### G9 downgrade reach, TokenReach (wave 1, medium, P1)

- Findings: RR-03 (the S3 regression first), RR-01's TokenReach half (field
  and element stores in `stores`; WC-16's MIR half), RR-02's `moves` half (a
  pattern binding is a move only with the binder's retirement evidence,
  correct under either BA10 outcome); then RR-22 (SEM122 relaxation for a
  directly held `MutView`, only after RR-03 is fixed).
- Files: `src/Buk.Mir/BorrowTokenReach.fs` (`writeUse`, `storeUse`,
  `stores`, `moves`), `src/Buk.Base/TokenReach.fs`,
  `src/Buk.Semantics/Hir/HirTokenReach.fs`, `ArgumentBinding.mutableLocal` (RR-22,
  last).
- Collisions: RR-01 with G4a (the binder half; different files).
- Cases: `RR/rr03a`, `rr03b`, `rr01e`, `rr01f`, `rr01h`, `rr22`; the
  `SharedDowngrade` tests (TG-25 lists the missing write forms).
- Acceptance: `rr03*` SEM202; the flow-insensitive precision (RR-21) stays
  as is.

### G10 moves and owner creation in MIR accesses (wave 1, large, P1)

- Findings: RR-04 and WC-19 (one Take classifier), RR-05, RR-08, RR-11, RR-33,
  RR-36 (with CS-25 if capacity allows).
- Fix: one operand-passing classifier for Take (arguments, intrinsic
  operands, terminator operands, captures, structured-child captures) that
  produces the move access, split into loans OF the value (a conflict) and
  loans it CARRIES (a BA1 transfer), so Std.Runtime's
  `Shared.Create(take control)` stays admitted; compose the taken value's
  carried loans onto the owner result at every owner creation (RR-05); one
  total exclusive-operator classifier read by `compilerKnownLoan`,
  `BorrowTokenReach.writeUse`, `MirOperation` and `addValueAccesses`, with
  `SplitAt` (RR-08); a backing loan of the scratch owner for every value
  allocated `in:` a scratch allocator (RR-11), then, as the last step after
  G4a has landed, retire the binder's syntactic SEM329 arms in
  `BodyBinding.fs` (one owner); one element-place function (RR-33).
- Files: `src/Buk.Mir/BorrowAccesses.fs` (`addValueAccesses`,
  `addTerminatorAccesses`, `takeAccess`, `readPlaces`, the `MirClosedThunk`
  arm), `BorrowCalls.fs` (`compilerKnownLoan`, `ownerCreation`),
  `BorrowForwarding.fs` (`propagateCarriers`), `BorrowIssue.fs` (scratch
  backing), `MirOperation` (`src/Buk.Mir/MirModel.fs`), `BodyBinding.fs` SEM329 arms (last).
- Cases: `RR/rr04a` to `rr04e`, `rr05a` to `rr05c`, `rr08`, `rr11`,
  `BM/s5/box-create-take-live-span.buk` (remove its `known-failure` mark).
- Acceptance: every probe rejected as its header says; `Shared.Create(take
  control)` in Std.Runtime still builds; the `NativeConcurrency` and
  `ThreadScope` classes pass.

### G11 argument evaluation (wave 2, medium, P1)

- Findings: RR-06 (the S1a regression first), RR-07; RR-40's argument
  sentences in `compiler/borrow-solver.md`.
- Fix: either as `compiler/borrow-solver.md` designs it (P2 emits the
  snapshot and P4 elides it only when the contract names the parameter by
  address) or keep a lent place only when no later argument can write its
  root through any alias (a loan-aware check, not the syntactic
  `mayWriteRoot`); a Change argument and a kept Look place reserve from their
  evaluation to call entry in the solver (BR-60), while a shared carried
  loan used up before entry stays admitted (FR-08).
- Files: `src/Buk.Mir/MirLowering.fs` (`bodyPassing`,
  `lowerExpressionsWithLending`, `keepLentPlace`, `mayWriteRoot`),
  `MirParameterPassing.fs` (`undetermined`), `BorrowArguments.fs`
  (`carriedFacts`, `lentFacts`), `BorrowAccesses.readArguments`,
  `BorrowSolve.fs`.
- Cases: `RR/rr06a`, `rr06b`, `rr07a`, `rr07b`; Astra's `p01` to `p03`
  sequencing controls stay as they are (in the Astra report).
- Acceptance: `rr06*` and `rr07*` rejected or evaluate to 42 as their headers
  say; no change to the copy-sequencing controls.

### Follow-up slices added during the round (2026-09-30)

**G10R2 source admission for nested Box storage (repair, P2).**
- Why: independent verification of the exact G10R boundary found a default
  interface identity method taking and returning `Box[OwnedArray[u8]]` that
  changes from SEM356 on `05a787af` to internal MIR019 on `d9c5fc20`; the
  same internal error remains on `6cc38af9`. An ordinary identity of that
  type was already MIR019 on the parent, so G10R exposed the existing type
  admission gap by correctly removing the view-free transfer rejection.
- Fix the source/type admission and payload-ownership owner, preserving the
  settled view-free transfer rule and the MIR type verifier. Do not restore
  a false SEM356 or relax MIR019. Trace `MirContracts.invalidTypeShape`,
  `MirFacts.storageReachableTypes` and semantic type admission; use the
  existing Box payload contract and coordinate with G5 and
  [BOX-TAKE-PAYLOAD-001](BOX-TAKE-PAYLOAD-001.md). A semantic choice still
  required after that trace follows the round's delegated decision process.
- Cases: the default identity, ordinary identity, invoked default transfer,
  nested storage payloads and their scalar/view neighbours, including
  generic and source-free forms. Every supported form must compile and run
  correctly; a currently unsupported form needs a located source diagnostic,
  never an internal error. Add corpus and matrix cases before compiler edits.
- Diagnostic-query completion uses the existing completed-HIR/MIR admission spine so
  `facts check` preserves build diagnostic IDs and member-file positions;
  genuine source-free Box payload and valid scalar/recursive controls evidence
  that parity, separately from same-package corpus controls.
- Landing order: this repair precedes G11B and G4B2D. Run the full per-group
  ladder and three independent reviews; the original rejection-to-internal
  probe must pass its justified expectation on the final build.

**G9B the escape use of a downgraded token (wave 2, small to medium, P1).**
- Why: G4a2 closed `x.Span = h.Span; return x;` (h a Look holder) with a
  binder flag (the destination's root local becomes a borrowed binding), which
  follows source order. Seven `known-failure` cases in
  `tests/borrow-matrix/g4a2/` show what it misses: a store late in a loop body
  before a Take of the holder in the next iteration, a sibling-branch reset,
  a Change pass of the holder, `change self`, a match-arm result. Three are
  accepted and exit 7.
- Fix: the exact rule in the one owner, TokenReach: a return, a Take pass and
  a Change pass of a value that holds a LookParameter-downgraded non-Copy
  token is an escape use (SEM202), in `BorrowTokenReach` and `HirTokenReach`
  (capsules). Then delete the binder flag (one owner) if every case it
  rejects is rejected by the new use; keep SEM207 only as the ownership rule
  for value destinations.
- Also (ruling, 2026-09-30): `x.Span = t.Span` out of a Take (or owned
  `var`/`let`) holder duplicates a MoveOnly token, and both copies then write
  (the same on main before G4a2; probe `review-a-1\p11` in G4a2's scratch).
  A field store of a MoveOnly token out of an owned holder is a move: it
  retires the source under BF-G4A's complete-owner rule or is a located
  SEM124, exactly like any other non-Copy field. Only a Look-rooted source
  yields a downgraded copy.
- Files: `src/Buk.Mir/BorrowTokenReach.fs`, `src/Buk.Base/TokenReach.fs`,
  `src/Buk.Semantics/Hir/HirTokenReach.fs`, `BodyBinding.fs`
  (`bindOrdinaryTransferInto`, the Borrowed mark).
- Start: G4a2's backlog (`backlog-borrow-fix-g4a2.md`, copied to
  `.buk/reviews/borrow-story-001/` on the original machine) names the
  functions and probes.
- Acceptance: the seven marked cases give their verdicts and lose their
  marks; every G4a2 and G9 case keeps its verdict (a changed diagnostic ID
  between SEM207 and SEM202 is listed).

**G4B2 the rest of the bindings group (wave 2, medium, P2).**
- Findings: IE-05 (`i03a`, `vt01`), IE-06 (`vt02b`, `vt03`), IE-09 (`i01`),
  IE-10 (`ce01`), IE-14 (`ib01`), IE-32, the IE-33 rest, the generic List
  field-let, `match` on a bare Look parameter (SEM207), and whatever G4b's
  first part records in its backlog (the exclusive binding under `var` or
  Change, if it lands as marked cases).
- Files: as G4b. Lands after G4b's first part.

**G10B allocation backing through retention (wave 3, medium, P1).**
- Why: RR-11 is only partly fixed by G10. The MIR scratch-backing rule tracks
  an allocation's backing through direct stores, whole transfers, captures
  and returns, but recovery, forwarding and retention are gated on
  borrow-capable types, so `outer.Add(take scratchList)` with `outer`
  declared outside the scratch is accepted (the `known-failure` case
  `g10-rr11b`; the same before the round), and the binder's syntactic SEM329
  arms had to stay (two producers of SEM329).
- Fix: carry allocation backing through retention, recovery and forwarding
  for owner types that are not borrow-capable; then retire the binder's
  SEM329 arms in `BodyBinding.fs` (one owner). Every composite and field
  store of a scratch-backed value out of its scratch stays rejected (the
  cases G10 restored).
- Files: `src/Buk.Mir/BorrowForwarding.fs`, `BorrowRecovery.fs`,
  `BorrowIssue.fs`, `MirRelationInference.fs` (the type gates G10's backlog
  names), `BodyBinding.fs` (last). After G2a, which edits the same files.

### Queued outside the round

RR-19, RR-21, RR-23, RR-26, RR-45 (precision or wording); RR-28 after BA13;
PP-02/Astra decision 6 (BA17); Astra decision 5 (BA16); PP-13's default
reading (BA11; RR-20 itself is in G6); FR-04 to FR-10; FR-29
([VIEW-WRITE-001](VIEW-WRITE-001.md)); IE-29; the other PP items. Each gets
its own spec when it is scheduled.

## Deferred branches

Both were stopped under the usage cap on 28 September 2026 and never landed.
Their handoffs are copied into the repository because the originals are in
ignored `.buk/reviews/` folders on the original machine.

| Branch | Head | Handoff | Resume in |
| --- | --- | --- | --- |
| `slice/relation-ice-001` (R3 RELATION-ICE-001) | `156237fc`, based on `3ebacc43` | [relation-ice-001-HANDOFF.md](../assessments/borrow-deferred-handoffs/relation-ice-001-HANDOFF.md) (original: `F:/Buk-worktrees/relation-ice-001/.buk/reviews/relation-ice-001/HANDOFF.md`, with its three review reports) | G2a |
| `slice/scope-spawn-capture-002` (R2b SCOPE-SPAWN-CAPTURE-002) | `da4dce9b` (the handoff names its earlier WIP commit `02bdd46a`), based on `596cb0a0` | [scope-spawn-capture-002-HANDOFF.md](../assessments/borrow-deferred-handoffs/scope-spawn-capture-002-HANDOFF.md) (original: `F:/Buk-worktrees/scope-spawn-capture-001/.buk/reviews/scope-spawn-capture-002/HANDOFF.md`, with its three review reports) | G1a |

To resume: `git fetch origin <branch>`, start the group's slice with
`slice-start`, and bring the branch's changes over (`git cherry-pick` or by
hand, since both predate S4's file split); keep the branch's corpus cases.
Do not push to the old branches.

## Closing the round

1. After the last group lands: the full suite once
   (`pwsh ./tools/buk.ps1 test`, about 8 minutes, alone on the machine), the
   whole store and all four probe directories with
   `pwsh ./tools/borrow-matrix.ps1 run -Path …`, and
   `pwsh ./tools/borrow-matrix.ps1 run -Selection triples -Twins` (several
   hours; on demand) with no wrong code, no internal error and no twin
   mismatch.
2. Close the findings in the consolidated table (group column: "fixed in
   `<sha>`"), the backlog's covered-by column, and the D1 rows the Claude
   report regraded.
3. **The strict harness returns** (end of BA5/BA7): every later slice runs
   `pwsh ./tools/buk.ps1 check`, reviews by tier
   ([slice review policy](../../development/slice-review-policy.md): tier C =
   three reviewers for borrow, projection, ABI, LLVM, unsafe Std and
   `tools/`), `pwsh ./tools/buk.ps1 validate -Profile stdlib-core
   -ReviewReport .buk/reviews/<slice>/review.json` (the S3 profile, holding
   the S3 slot; `docs` profile for docs-only slices), and
   `pwsh ./tools/buk.ps1 land -Rebase -Receipt <receipt.json>`. The BA3 gate
   and the S3 matrix sample (`test -Filter "Category=BorrowMatrixSample"`)
   are part of S3. Update `CONTEXT.md`'s banner and the roadmap in that
   docs slice.

## Acceptance

- Every P1 and P2 finding of the consolidated table (groups G1 to G11) gives
  its correct verdict or a located diagnostic where its group says so; no
  `internal compiler error` or `infrastructure:` text on any probe.
- Every fixed probe is a corpus case and a matrix case; no stale
  `known-failure` mark.
- Every landing's guardrail list is in its commit message, each entry
  justified by its reviewer.
- The corpus and the borrow smoke set pass after every landing; the full
  suite passes after the last one; `borrow-matrix.ps1 run` over the store
  and the four probe directories shows no wrong code and no internal error.
- The BA3 scanner catches the RR-32 forms before the strict gates return.
- The owner rulings this round needs (BA10 for G4b, BA14 for G3) are ratified;
  BA11 and BA13 stay queued until after the round.
