# W5: how the borrow checker is tested, and why the tests do not find the defects first

Workstream W5 of the borrow audit (2026-10-25), charter C1 and C3 of `fable-audit-prompt.md` §3,
plus the test-side verdicts on H6 and H9. Default tree: origin/main `3cf422e1c`; branch citations
carry a tag (`[int]` = `c02c84907`, `[c1]` = `11692067a`, `[c12]` = `53972e580`, `[c10b]` = the
C10b member worktree). Probes: `probes/W5/` (README with both logs); "run" marks executed claims,
"read" marks read-only claims. Companion: `w5-defects-coverage.md` (the 22-row matrix).

## Summary

1. **Every test layer pins or enumerates something other than the question the 22 defects ask.**
   The corpus pins hand-written programs (2,756 run, 3,170 fail, 18 check; 2,343 under
   `memory-safety`; 1,999 fail cases expect a borrow ID), so it detects regressions of what someone
   already wrote (read: counts in `tests/corpus`). The generated matrix enumerates six axes,
   C14 x K15 x W13 x X7 x U2 x B5 = 191,100 rows before admissibility, but its verdict model is
   *loan overlap on one fixed backing* (`b.Bytes`, a frame-local struct field; SEM202/SEM125/42,
   `tools/generate-borrow-matrix.ps1:15-27,238-249`). It has no exit axis, no backing axis beyond one
   `scratch` creation, no view-producer axis and no producer-multiplicity axis. The 20 identified
   defects are lost or understated facts at a boundary (escape, backing, retention, or a loan dropped
   through a holder or call route; #2 is a reclaim crash); even where the symptom is an unflagged
   overlap (#3, #4), the route is one the admissibility rules exclude (`:301`). They are outside the
   enumerated fragment by construction, not by sampling chance.
2. **Who found them:** 10 by reviewers' adversarial probes, 10 by writers probing their own member,
   0 by a test layer, generator, fuzz soak, S3 run or verifier (`w5-defects-coverage.md`, Totals).
   The heap oracle *would* have diverged on at least four (#1, #9, #18, #19) and three crash outright
   (#2, #8, #14): no generated or pinned program reached those routes, so the oracle had nothing to
   judge. Oracles are consumers of programs; the missing layer is the producer of programs.
3. **The oracle is blind to the #16-#22 witnesses on main and on the integration** (run): a00, a01,
   a10 exit 1 natively and under `poison-quarantine-v1` on `3cf422e1c` and on `c02c84907`, which
   carries C10b's `poisonDeadFrames`; the heap route b04 diverges (42 vs `0xDDDDDDDE`) on both. The
   stack oracle does not help within its named limits: the stale read is intra-frame after inlining
   (CO-R135, `[c10b] members/c10b-matrix.md:49-53`) or the `[1; 4]` slot is optimized away before
   any poison could reach it; the LLVM text was not inspected, so the attribution is a reading, the
   blindness by value is a run.
4. **Modes agree on wrong code** (run): a00, a01, a07, a10 and b04 give identical verdicts and exit
   codes in Production, under `BUK_VERIFY=shadow-assert` and under `BUK_VERIFY=paranoid`, with and
   without the oracle (seven programs x four modes, `probes/W5/run-main.log`; six programs under
   paranoid, `run-c1-paranoid.log`); the C1 compiler `11692067a` rejects all five with located
   SEM351/SEM329 and runs the valid twin 42 (run). shadow-assert re-runs the transform verifiers
   after SemanticGeneric (VC1, CORPUS1); none of them re-derives which storage a token views, so an
   inference understatement passes every mode. H9 is therefore refuted as the mechanism behind
   #16-#22 and confirmed for the narrower claim that real mode disagreements (rev-c11-1 F1 `wc-b5`:
   Production 42, paranoid SEM351, shadow-assert internal error; rev-c5-1 r2 F4 `r22`) are found only
   by reviewers setting `BUK_VERIFY` by hand: `ModeParityTests` pins 53 cases plus bsum against
   Paranoid, and the full scope is environment-gated and not in S3 (`tests/Buk.Tests/ModeParityTests.fs:1-12`).
5. **The architecture gate saw the mechanism of #16/#20/#21 and let it through.**
   `FactProducerGateAllowlist.fs:216,223` lists `elementRootOf/elementRoots` with two catch-alls
   under reason `absent` = "open: an unlisted form answers no fact ... a new form that carries the fact
   would be missed" (`:46`). The ratchet keeps the count from growing; it does not make an open
   producer closed.
6. **The C12 verifier (MIR090) is the first non-human catch, and it does not see the #16-#22 class as
   implemented** (read, `[c12] src/Buk.Mir/MirResultOrigins.fs`): the only `MirViewReplace` site is
   `:614` (`-> eval left`, the replace as a value); `valueEffects` (`:843-860`) stores only for calls
   and scope starts; `callRetentionEffects` (`:779-842`) weak-stores into the *argument place* (the
   token local), never into the storage the token views; `transferInstruction` (`:875-897`) stores only
   on Initialize/Store/Snapshot/StoreField. The design says token/element writes "weak-update the
   referent" (`designs/c12-result-contract-verifier.md` §2) and §6 claims #16-class cover through
   it: designed, not implemented. Structurally, "which place does token `v` refer to" is the question
   with two owners today; a third computation either answers it a third way or stops being
   independent. MIR090 did fire unseeded on #15 (journal:504, 6/6 tests, Shadow only, unmerged).
7. **BP-R233 reruns and twin asymmetry are the two systematic devices that exist, and both live inside
   a reviewer's probe set.** BP-R233 (rerun every earlier probe set after a relaxation) caught one hole
   (`lend-mutate`, borrow-programme journal:1863) and moved four probes at BP-R256 (journal:1921); the
   a01/a02 twin pair (return the other array) *is* the oracle for #20. Neither is run by the harness.
8. **H6 confirmed:** testing finds defects only adversarially because nothing enumerates routes x
   backings x exits x holders x contract forms; the one enumerator and the `borrow-program` fuzz
   target share the overlap model (`tests/fuzz/README.md` target table). The nuance to keep: the
   matrix did enumerate systematically and found the September holes *inside* its fragment; the claim
   is "nothing enumerates escape routes", not "nothing enumerates".
9. **What would have found them:** a second generator family, `escape`, in
   `tools/generate-borrow-matrix.ps1`, whose expected verdict is derived from the construction
   (which storage each view views is known because the generator built it) and checked against
   `bukc explain borrow` output, not acceptance; about 2,000 base cells, minutes at the sample's
   measured pace (3,005 cases in about 240 s, `tests/borrow-matrix/README.md:309`); every one of
   #3, #4, #8, #9, #10, #11, #14, #16-#22 is a cell of it (C3 below).

## C1. What each layer can and cannot detect

Legend for "detects": WC wrong code (accepted unsound), IE internal error, FR false rejection,
MD mode disagreement, CU contract understatement (a published contract narrower than the body).
"Runs where": IL inner loop (`test -Affected`), WR wave run (`test -Affected` shadow-assert on the
integration), S3 (every building profile's `tests` step, shadow-assert, CORPUS1), OD on demand.

| Layer | Enumerates or pins | Detects | Blind to | Runs | Cost | Catch / miss evidence |
| --- | --- | --- | --- | --- | --- | --- |
| Corpus (`tests/corpus`, `CorpusTests.fs`) | 5,944 hand-written cases; run cases build under the heap oracle always (`CorpusTests.fs:525-554` `NativeSupport.oracleRequest`, asserts `poison-quarantine-v1` in the codegen identity) and check exit/stdout; fail cases pin diagnostic ids and positions | WC only where a run case's expected exit discriminates; IE; FR (a run case rejected); CU only via a fail pin | every unwritten route; frame-local stale reads that return the expected byte ("H-08 did", `tests/borrow-matrix/README.md:379-381`); CU where the exit is still 42 | IL (affinity-mapped), WR, S3 (16 shards) | about 13-16 min full | miss: all 22 were on main with the corpus green; `a00-control` (the #16 shape) builds and runs 1 on main (run) |
| Generated borrow matrix (`generate-borrow-matrix.ps1`, `borrow-matrix.ps1`) | 6 axes (C creation 14, K carrier 15, W access 13, X context 7, U order 2, B boundary 5); verdict = overlap model `Get-Expectation` (`:238-249`); 8 metamorphic twins + library twin; store 3,450 programs in 88 dirs; S3 sample = pairwise 184 + `sample:100` (base-commit seed) + 133 hole programs + 131 hand regressions (`README.md:217-233`) | WC vs the overlap model; FR; IE (incl. 360 s case timeout); twin mismatch; every case oracle-overlaid (`borrow-matrix.ps1:616`) | escape/backing/retention: no exit axis, one backing (`b.Bytes`), `scratch`/`fieldstore`/`elemstore`/`midarg`/`scopehelper` admissible only in narrow slices (`:299-305`); no producer multiplicity; no holder/aggregate; no contract-state axis | S3 (4 shards, about 4.5 min), OD full | 3,005 cases in about 240 s | catch: September holes inside the fragment (`audit/` 518 programs). miss: 0 of 22 |
| Fuzz (`tests/fuzz`, `buk.ps1 fuzz`) | `relation` (raw relation inputs; reference checker `FuzzReference.decide` shares no code with `Relations.solve`), `borrow-program` (matrix dimensions C K W X U B + `notCovered` families, oracle run), `bki-relation`; 4 negative controls; suite runs each target at a small fixed budget (`FuzzTests.fs:3-15`), soaks manual (C10b: 500 cases / 5,400 s clean, `[c10b] c10b-matrix.md:19`) | solver verdicts inside the reference fragment (MD-like, solver vs reference); IE; determinism; descriptor admission | the *producers* of relation inputs (inference, recovery): the reference judges a solve given inputs, so an understated input is "correct"; `borrow-program` inherits the overlap model | S3 (small budget), OD soaks | minutes in suite; soak 1.5 h | catch: controls `relation-exclusive-write`, `relation-authority-liveness` detected (`tests/fuzz/README.md` controls table). miss: 0 of 22 |
| BP-R233 probe-set reruns | every earlier reviewer probe set, rerun after a relaxation (borrow-programme `decisions-summary.md:127-136`) | WC that a relaxation re-opens (regression of a known route) | routes no reviewer wrote; not harness-run, not in S3 | per fix round, by the reviewer | 70-140 probes per rerun | catch: `lend-mutate` hole (borrow-programme journal:1863); x9/x2b/x2/x1 at BP-R256 (journal:1921). Nothing on main re-runs them |
| Heap oracle `poison-quarantine-v1` (`CodegenModel.fs:429`, `LlvmStorage.fs:6-11,189-195`) | nothing; judges a run: freed heap holds poison, quarantine, canaries swept at exit | WC that reads freed *heap* (exit `0xDDDDDDDx` or crash) | frame-local stale reads (qualify record "Memory-error oracle is heap-only", `borrow-qualify-001/README.md:48`); intra-frame reuse; any route no program exercises | corpus run cases, matrix cases, reviewer probes; S3 via those | free in builds | catch (run): b04 42 vs `0xDDDDDDDE`. miss (run): a00/a01/a07/a10 native 1 = oracle 1 |
| Stack oracle `LlvmStorage.poisonDeadFrames` (`[int]`, `[c10b]`; not on main) | nothing; poisons escaping entry-block allocas at every `ret` and escaping objects at `llvm.lifetime.end` (`[c10b] c10b-matrix.md:30-39`) | cross-frame dangling stack views by value divergence | intra-frame stale reads (no scope-end marker before inlining; CO-R135); reused slots; no violation line, value divergence only (`:49-53`) | oracle builds on the integration | frames +0 bytes (markers kept, CO-R104) | catch: control `stack-copy-local` detected fresh (`:66-80`). miss (run): a00/a01/a10 still 1 under the integration's oracle |
| shadow-assert (`BUK_VERIFY`, VC1/CORPUS1; `validation-policy.md:256-273`) | reruns the Specialized, Primitive, CodegenReady verifiers, P6 re-derivation (VC1-R) and the Instantiated verifier beside Production's single SemanticGeneric verification; a later-only rejection fails the test | MD between Production and the post-SemanticGeneric checks (a trusted transform that broke a fact) | inference understatement: every verifier consumes the same published contract; P6 re-derivation reuses the same inference | S3 (whole `tests` step), WR; IL uses Production | none beyond CPU | catch (reviewer-run): `wc-b5` internal error under shadow-assert where Production runs 42 (rev-c11-1-r1 F1 `:39-64`); `r22` exit 5 (rev-c5-1-r2 F4 `:71-75`). miss (run): identical verdicts on all seven W5 probes |
| Paranoid / `ModeParityTests` | Production vs Paranoid on 53 pinned corpus cases + bsum: acceptance, ordered diagnostics, object/exe bytes, `.bki` images; full scope by `BUK_MODE_PARITY_SCOPE` (`ModeParityTests.fs:1-12`) | MD on the pinned programs | MD anywhere else; full scope not in S3 | S3 (pinned set), OD full | small | the two known MDs above were on reviewer probes, not pinned cases |
| Source-free parity (`BorrowParitySampleTests`, `borrow-matrix.ps1 parity*`, `:1339-1352`) | source vs `published-artifact` for every stored cross-package pair + base-seeded draws (16 library cells, 32 corpus); ceiling 200 on main, 240 on the branch (PARITY-CEIL2, `[c10b] decision-log.md:1590`) | a source-free acceptance of a source rejection (`.bki` projection drift); negative control fixture | WC accepted on both sides: sf2/sf3/sf5 of rev-c1-5 are wrong code in both library modes | S3 (sampled), OD full | sampled, bounded by the ceiling | the ceiling was raised because members' pairs overflowed it (CO-R34): a cost bound, "not a coverage target" |
| Seeded-defect proofs (C10b method; C12 design §6) | re-introduce a known defect, observe the gate fire, revert (`[c10b] c10b-matrix.md:138-146`; `ht-seeded` precedent) | that a gate detects a *known* class (control validity) | unknown classes; C12's seeds are designed (`[c12] members/c12.md:45-48` "TO FILL") | OD, per member | one run per seed | executed: `stack-copy-local`, hang-timeout seeds (C10b). C12: only the unseeded #15 fire is executed |
| Census + ledger (`borrow-baseline-001/census.json`; `BorrowBaselineLedgerTests`, `BorrowBaselineReplayTests`) | 673 rows, 1,441 cases; `status` open 555 / adjudicated 118; partition unassigned 425 (read, json); compiler-free reconciliation of provenance, marks, pins | drift of claims against evidence (stale pin, lost provenance); never a new compiler defect | everything about the compiler; it records, it does not probe | IL, WR, S3 | wave 8: 45 ledger reds from one re-pin edit of `ModeParityTests.fs` (`[int] README.md:57`) | pure bookkeeping cost in every wave |
| Goldens (`ExplainBorrowGoldenTests` 26 fixtures; parity goldens: ReclaimPlanParity 168, DeferPlanParity 122, Primitive/Specialization/Dense/Wire/ImportFacts/InterfaceRequest rows) | byte-exact outputs of a pinned program set | any output change (a change detector); `explain borrow` goldens can show CU if someone reads the diff | correctness: a golden re-captured on a wrong contract pins the wrong contract | IL, WR, S3 | 466 parent-golden reds carried through waves 5-8 for one re-capture; 80 attributed to one `Kernel.bki` change (CO-R60; `[int] README.md:49-57`) | the single largest red count in every wave run, all attributable noise |
| `FactProducerGateTests` + `FactProducerGateAllowlist.fs` (BA3) | source scan: catch-all arms over guarded IR unions, keyed by nesting path, and 150/60-line function ceilings; exact ratchet allowlist with reasons | a *new* open catch-all; a *grown* function; structural fail-open shapes | an allowlisted open site (reason `absent`, `:46`): the gate reports it is open and keeps it | IL, WR, S3 | 2 ratchets pending at freeze (handoff §6) | miss by design: `elementRootOf/elementRoots` (2, `absent`) is the catch-all behind #21 (rev-c1-5 F2, candidate tree `MirRelationInference.fs:194-203`; on main the `elementRoots` list with its `| _ -> ()` arms is `src/Buk.Mir/MirRelationInference.fs:138-200`) |
| C12 MIR090 (`[c12] MirResultOrigins.fs`, 1,409 lines; `SemanticGeneric-result-contracts`) | an independent forward origin analysis per place; sinks: `MirReturn`/`MirFail` values and Change inputs at exit (retention); coverage rule by prefix and kind (design §3); fsproj order forbids calling inference | CU at result/fail/retention sinks, including through helper chains (callee contracts substituted) | token and element writes into viewed storage (`:614`, `:779-842`, `:843-860`; see Summary 6); imported bodies (VC1); a lowering bug shared with inference (design §2 "honest residual") | Shadow only (CO-R144: Production at zero untriaged alarms and <= 5% mirWork); unmerged | first corpus sweep 2,560 alarms, triaged to 9 Std alarms (handoff C12 row) | catch: unseeded #15 fire naming `parameter[0].A` (journal:504). miss (read): the #16-#22 token-write sink is absent from the code |
| `ContractScheduleTests`, work-count pins | per-component inference work charges | perf regressions of the scheduler | soundness | IL, WR, S3 | re-pinned "by several merges" at the end (handoff §6) | noise in soundness waves |
| Wave runs (`test -Affected` shadow-assert on the integration) | the union of everything above, once per merge wave | whatever the layers detect, plus merge interactions | the same blind spots, now with 1 h 6 m-1 h 20 m latency and 468-580 reds to attribute by hand (`[int] README.md:51-57`) | WR | 1 h+ each, 113 new reds bisected by hand in wave 8 | 0 soundness defects found by a wave run; 2 corpus pins flipped as headers said (wave 6) |

Two observations across the table. First, the only layers that could *produce* an unseen program
are the matrix and the fuzz target, and both ask the overlap question. Every other layer judges a
program somebody wrote: corpus, oracle, shadow-assert, parity, goldens. Second, the layers that run
at S3 are deterministic samples of a fixed store plus a 100-draw rotation of the overlap product;
there is no scheduled run of anything (`validation-policy.md:292`, "The rest of the matrix runs on
demand only; there is no scheduled run"; memory rule "no CI, no nightly").

### The per-defect coverage matrix

`w5-defects-coverage.md` holds the 22 rows (construct, on main, finder, which layer could have
caught it, which did, why the gap). Counts: reviewers 10, writers 10, unknown 2 (#5, #7 not located
by W5's greps), test layers 0. Gap classes over the 20 identified: not enumerated 17 (no
exit/backing/producer/holder/multiplicity axis), wrong level 3 (#12, #13, #15: no independent
contract check existed; C12 covers two of them now and reproduced #15), allowlisted open catch-all 3
(#16, #20, #21, overlapping the first class). "No oracle" is never the primary gap: where the
route was heap-backed the oracle would have diverged, and where it was frame-local a value twin
exists in every reviewer set.

## C3. Coverage: the lattice that exists against the lattice the defects needed

### Today's axes (read: `tools/generate-borrow-matrix.ps1:45-52`)

| Axis | Values | Count |
| --- | --- | --- |
| C creation (loan kind S/X, view of `b.Bytes`) | span, mspan, slice, xslice, split, fnview, method, methodx, fnexcl, iface, take, closure, gcall, scratch | 14 |
| K carrier | direct, alias, varalias, field, option, idfn, generic, closure, varbranch, loopcarry, matchjoin, fieldstore, elemstore, isbind, ownertake | 15 |
| W access | write, read, change, method, bump, assign, take, other, nested, nestedread, callable, closurearg, midarg | 13 |
| X context | plain, if, while, loop, match, catch, closure | 7 |
| U order | after, before | 2 |
| B boundary | same, helper, generic, library, scopehelper | 5 |
| Twins (metamorphic) | let-bind, reorder, block, closure, generic, helper, library, parenthesize; library mode source-path / published-artifact | 8 + 2 |

Product 191,100; the `sample:100` draw and the pairwise set of seed 1 (184 rows) are what S3 sees of
it, plus the fixed core. Admissibility removes whole regions by rule: new carriers only with
`C in span/mspan`, `W in write/read/other`, `B=same` (`:301`); `scratch` only direct, local,
same-function (`:300`); `midarg` only span/mspan direct same (`:302`); `scopehelper` only
write/other (`:304`). The verdict (`:238-249`) is a function of (C kind, W conflicts, X, U, B): an
exclusive loan meets any access, a shared loan meets a write/move/invalidation, carrier used
afterwards means SEM202; `closurearg`/`midarg` SEM125; `bump` is `either`; everything else 42.

What the axes are *about*: one program shape, `var b = B { Bytes: [u8; 4], Count }` in `Main`, a
loan of `b.Bytes` carried some way, an access to `b`, a read of index 0 through the carrier. The
question is liveness overlap between a loan and an access in one frame. There is no value that
escapes a frame; no view is returned, failed, stored into a Change input, iterated out or moved
out; no storage other than the frame-local struct (and one scratch List); no token writes a view
into an aggregate; no contract is stated; no callee writes through a token argument.

### The axes the 22 needed (from the reports and the reviewer addendum's soundness lens)

| Axis | Values the defects used | Defects |
| --- | --- | --- |
| Backing of the escaping value | frame-local array/struct; scratch/`temp` region element or Box; heap `storage` Box; closure capture (by value, by reference); parameter storage reached through a projection | #1 #8 #9 #11 #14 #15 #16-#22 |
| View/token producer | `AsSpan`/`AsMutableSpan` of a local; `SplitAtMut` half; `GetDisjointMut` token; `GetMutChecked` payload; iterator `Mut().Next()` token; helper-returned token with `ExclusiveBorrow` / `BackedBy` / two-source contract; struct field; Option payload; callable invocation without contract; `IntoIter().Next()` move-out | #2 #10 #12 #16 #17 #18 #20 #21 #22 |
| Producer multiplicity | 1; 2 (value `if`, `match`, reassignment, loop) | #20 |
| Holder of the token/view | direct local; struct field (`view struct`); Option payload; fixed-array element; closure environment; nested token (`mv.B`) | #3 #4 #9 #11 #21 |
| Route | same function; helper parameter (Look/Change/Take); generic; interface slot; callable value; source-free (`source-path`, `published-artifact`) | #3 #6 #12 #15 #19 #22 |
| Exit (sink) | return value; `fail` value; store into a Change input (retention); write through a token into a *returned* local aggregate; capture into a returned callable; iterate; move-out; read after a scratch region ends | #1 #8 #9 #10 #13 #14 #16-#22 |
| Contract state | inferred; stated; stated `.Independent`; undescribed callee; callable type stating `backed_by` | #6 #12 #13 #15 |
| Judging mode | Production; shadow-assert; paranoid; native; heap oracle; stack oracle; both library modes | all (as evidence) |

Intersection with today's axes: K `fieldstore`/`elemstore`/`option`/`closure` touch the holder axis
and B touches the route axis, but only as carriers of a loan whose conflict is an overlap. The
exit, backing, producer, multiplicity and contract-state axes have no counterpart.

### A spec-derived `escape` generator (design sketch)

**Where it lives and runs.** A second family in `tools/generate-borrow-matrix.ps1` beside the
overlap family (same `matrix.json`, same runner, same classes, same S3 sample plumbing:
`-Selection escape:pairs`, `escape:sample:<n>`, `escape:full`), so nothing new is owned; the fixed
core gains its hole and regression programs as today. Owner slice: a BORROW-MATRIX-002 row or the
finish plan's testing task.

**Axes and values** (base cells before admissibility): backing 4 {frame array of spans, scratch
List/Box in `temp`, heap Box in `storage`, closure capture} x producer 8 {AsMutableSpan, SplitAtMut
half, GetDisjointMut token, GetMutChecked payload, iterator Next token, helper-returned token
(ExclusiveBorrow / BackedBy / two-source), struct-field holder, Option-payload holder} x
multiplicity 2 {one store, two-path store} x route 4 {same, helper Look/Change/Take parameter,
generic T, library} x exit 5 {return the aggregate, fail with it, store into a Change input, read
after the region ends, move-out} x library mode 2 = 2,560, minus inadmissible combinations
(a heap Box has no "region ends" exit; move-out needs an owned element; and so on), about 1,500-2,000
cells; each with one value twin (return the *other* aggregate, or the sibling that writes nothing)
and the eight metamorphic twins where they preserve the verdict.

**Expected verdict, derived from the spec, not the compiler.** The generator knows by construction
which storage every view views (it chose the backing and the producer) and which exit the value
reaches. The spec's rules decide the cell:
- a frame-local or region-local origin reaching a return, fail or Change-input sink, or read after
  the region ends, is rejected (`borrowing.md` escape rule: SEM351/SEM202/SEM329 as the id set, the
  way `expect-verdict: reject A|B` already allows);
- a parameter origin reaching a sink is accepted only if the published contract names it: the cell's
  expectation is a *contract*, checked against `bukc explain borrow` (the generator writes the
  expected relation list, e.g. `BackedBy(result <- [p0; p1])`), not against acceptance; a run that
  exits 42 with an understated contract is `wrong-contract`, a new class beside `wrong-code`;
- everything else is `accept 42`, with the discriminating values (dead storage holds 1, live 42).
This is the same discipline `Get-Expectation` already applies to overlap (a model stated in the
header, corrections recorded) extended to escape; where a rule is not settled in the owner
documents, the cell is `unmodeled` (BP-R14) and measured, never guessed.

**Oracles per cell.** Compile verdict against the expected class; for accepted cells: native run
(exit 42 vs stale 1), heap oracle build (scratch/heap backings), stack oracle build on trees that
have it (cross-frame variants), `explain borrow` contract comparison, twin asymmetry (the a01/a02
pair), source-free parity (both library modes). Every oracle exists today; only the programs and the
`wrong-contract` judge are new.

**Size and cost.** About 2,000 cells plus twins is the same order as today's full matrix store
(3,450 programs); the S3 sample would add a pairwise set (about 100-200 cases) and a base-seeded
draw of 100, well inside the existing four-shard budget (3,005 cases in about 240 s). The full
family on demand: 10-15 minutes.

**Which of the 22 it would have produced as cells.** #16 (frame array x iterator token x return),
#17 (SplitAtMut), #18 (GetDisjointMut x scratch Box), #19 (helper Change parameter writing through a
token argument x scratch), #20 (multiplicity 2 with its twin), #21 (struct/Option holder), #22
(helper-returned token, BackedBy and two-source), #8 (frame array x helper Look route x store into
Change input), #14 (frame array x return, the degenerate cell), #10 (move-out), #9 (scratch x nested
token holder), #1 (scratch element x read after region), #11 (closure-capture backing), #3/#4 (field
holder x helper route / Change callee store). Not cells of this family: #2 (an owned-element
`IntoIter` crash, a cleanup/reclaim question), #6 and #12 (callable contracts; a contract-state axis
over callable types is a third family), #13 and #15 (retention copy and forwarding depth: the
forwarding-chain axis C12's design §6 proposes, helper depth 1-3 x projection x mode x exit).

### An executable reference model (note)

A precedent exists: `FuzzReference.decide` is an independent liveness checker over relation inputs
that shares no code with `Relations.solve` and is compared on every fuzz case inside its fragment
(`tests/fuzz/README.md`, "The relation reference checker"). It did not help here because the 22
defects are in the *producers* of its inputs: an understated relation input is a valid input.

Feasibility: a reference over the escape generator's own program schema, not arbitrary Buk. Each
cell is a term (backing, producer, holder, route, exit); the spec's transfer rules over that term
language are a few dozen lines (origins of a view = origins of the storage it views; a store through
a token adds the stored value's origins to the viewed storage; a call substitutes the callee's
stated or constructed contract; a sink compares the reaching origins with the frame and the
contract). That interpreter *is* the `Get-Expectation` of the family, so it costs nothing beyond the
generator and stays decidable. A MIR-level reference for arbitrary programs is what C12's
`MirResultOrigins` already is for the result sink (1,409 lines, read); extending it with a viewed
storage map (token place to referent place) would make it the differential oracle for the #16-#22
class, at the price of answering the two-owner question a third time; the honest residual stays
(both read the same lowered MIR, design §2), so the runtime witnesses remain necessary. Value: it is
the only layer that can find an unknown route without a reviewer, and it turns the twin device into
a rule; cost: one generator family plus a `wrong-contract` judge in `borrow-matrix.ps1`, and the
usual store and sample plumbing.

## H6 and H9

**H6 (testing finds defects only adversarially because nothing systematically enumerates routes):
confirmed.** Evidence: finder counts 10/10/0 (`w5-defects-coverage.md`); the enumerated lattice has no
exit, backing, producer, multiplicity or contract-state axis (`generate-borrow-matrix.ps1:45-52`);
the `borrow-program` fuzz target enumerates the same dimensions (`tests/fuzz/README.md`); the S3
rotation draws 100 rows of the overlap product per landing; the gate's allowlist knowingly keeps the
open catch-alls behind #16/#20/#21 (`FactProducerGateAllowlist.fs:216,223`). The two systematic
devices that did work, BP-R233 reruns and twin asymmetry, are reviewer practice, not harness layers.
Nuance: the matrix found September's overlap holes inside its fragment, so the structural gap is the
fragment, not enumeration as a method.

**H9 (multiple verify modes and VC1's single-pass assumptions hide disagreements): partial.**
Refuted as the mechanism of #16-#22: Production, shadow-assert and paranoid accept the witnesses
with identical exits (run, seven programs x four configurations plus six under paranoid); the trust
boundary that failed is the fact producer at
SemanticGeneric, which every mode consumes, not a post-SemanticGeneric transform. Confirmed for the
narrower reading: real disagreements exist (`wc-b5`, `r22`), were found only by reviewers setting
`BUK_VERIFY` by hand, and the harness checks mode parity on 53 pinned cases plus the programs that
happen to be in the suites; and the modes multiply the evidence a claim needs, which invited a false
record (`c11-matrix.md:51` claimed "all 42 in Production, shadow-assert and an oracle build";
rev-c11-1-r1 F1 showed otherwise). The single-pass assumption matters in one precise way: no mode
re-derives the viewed-storage question, so a second answer to it (C12 or the reference above) is the
only kind of "mode" that could disagree with inference.

## Confidence and gaps

Verified by probe (run): the seven W5 programs on main in four configurations (Production and
shadow-assert, each native and oracle), six of them under paranoid on main, six on the integration
in two configurations, and six on the C1 compiler natively (`probes/W5/run-main.log`,
`run-c1-paranoid.log`, `run-int.log`); the a07 SEM202 rejection on the integration is a different
rule (overlap), not the #21 fix; C1 rejects a00/a01/a07/a10 with SEM351 and b04 with SEM329.

Read only: the generator's axes, admissibility and verdict model; the matrix README and S3 sample;
the fuzz README and controls; the validation policy's `tests` step; VC1/CORPUS1; `trusted-base.md`
§2; `ModeParityTests`, `BorrowParityTests`, `FactProducerGateTests` and its allowlist (reason texts);
the census json counts; the C10b matrix (stack oracle, controls, seeded method); the C12 design
§1-§6, `members/c12.md`, and `MirResultOrigins.fs` by function (`evalValue :539-642`,
`callRetentionEffects :779-842`, `valueEffects :843-860`, `transferInstruction :875-897`); the
integration record's wave 6-8 blocks; the review reports named per defect; journal lines by id.

Not checked: #5 and #7 (ids not located); whether
`a07`'s SEM202 on the integration comes from C4b's flow-sensitive element writes or another merged
member; C12's seeded proofs (designed, `c12.md:45-48` "TO FILL"); the borrow-program soak's actual
coverage of its `notCovered` families; whether inlining is the whole reason the stack oracle leaves
a01 at 1 (the LLVM text was not inspected); W4's `defects.csv` alignment (absent at write time).

Next with more time: dump a01's LLVM on the integration to confirm the intra-frame reading;
grep `explain borrow` output on main for the a01 contract to pin the `wrong-contract` class
concretely; write the `escape` family's header model (the dozen rules) and generate its pairwise set
dry, to count admissible cells instead of estimating; check the fuzz soak records for how many
`notCovered` families carry an `unmodeled` verdict that a stale frame-local read would pass.
