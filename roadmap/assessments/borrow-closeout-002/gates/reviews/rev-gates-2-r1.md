# Review: BORROW-CLOSEOUT-002 gate batch 2 — qualification gate evidence, batch 2 (CRS1 ×5, FR1 ×4, FR-04, BP-R254)

- **Reviewer:** rev-gates-2, `claude-opus-5-5`, buk-reviewer. The addendum asks for `(xhigh)`; I can't confirm my effort level myself, see Limitations.
- **Candidate:**
  - base=`f4344de2bf37b4a23768273dacbdea87fbc8fedc` (integration head).
  - `batch-2.md` and `batch-2-executed.json` were added at `160127ce6`. Both are byte-identical at the head; batch 3 only adds files.
  - digest (trackedContentDigest)=`b2369b23ed8aac613517fad2a2ab851d1b30e9923428e30fef610c73de5a41f2`
  - tree (treeIdentity)=`bd9f7bfce76ed579560336d60d3ba80b6baef84d`
- **Worktree:** `F:/Buk-worktrees/rev-gates-2`, detached at `f4344de2b`. I left it in place and changed no tracked file (`git status` is empty).
- **Lenses:** spec-alignment, strategic-maintainability, test-adequacy, correctness/soundness.
- **SHA-256 of the standards at the candidate:**
  - `development/fsharp-code-standards.md`: `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d`
  - `development/buk-code-standards.md`: `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23`
  - `development/slice-review-policy.md`: `0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995`
- **Scope checked:**
  - `gates/batch-2.md`, `gates/batch.py`, `gates/evidence/batch-2-executed.json`.
  - The census rows for all 11 keys.
  - Every case file each row cites.
  - In `language/borrowing.md`: "Retention into Change inputs" and the FR1 item of "Boundary relation algebra".
  - Decision-log rows CRS1, FR1, FAIL-EXIT1, STORE-ESCAPE1, PLAIN-RETENTION1.
  - Journal rulings BP-R101, BP-R221 and BP-R254.
  - Code: `MirSummaryScheduler.symbolicTypes`, `MirFacts.retentionHolderTypes`, `Std.Kernel` `Iterator.Collect`/`CollectStep`, and the BKI223 importer test.

**Verdict: clear**

## Per-row verdicts (oracle = `BUK_RUNTIME_ORACLE=poison-quarantine-v1` build; native = build without it)

| # | Row | Valid refs (native / oracle) | Listed twins re-executed | My extra unsafe variants (all rejected at the unsafe step) | Verdict |
|---|---|---|---|---|---|
| 1 | `residual/CRS1/g10b-collect-shared-claim-change-helper` | g10b-collect 42/42; collect-claim-retaining-resources-discharge 42/42; crs1-async-valid 42/42 | c1 SEM351@65:9 (`return take items` out of scratch); async SEM351@68:9 | **Control** p1: c1 without its escape is accepted 42/42, so c1 is rejected because of the escape.<br>Helper `Move`, list outside the region: p2 SEM329@41:5 (region exit).<br>Same, returned: p3 SEM351@46:9.<br>Fail exit: p4 SEM329@47:5.<br>Generic `PullOne[I]`: p5 SEM329@50:5.<br>Closure capture: p6 SEM329@41:5.<br>Source-free, both library modes: sf-p9 SEM329@16:5.<br>View into a Change or Look holder's Shared contents: u1/u2 SEM351@17:5 in the callee.<br>View of a Change source's storage (STORE-ESCAPE1), direct and generic: p7 SEM351@8:5, p8 SEM351@12:5.<br>**Sound neighbour** u4: the retained claim outlives its source, 42/42. | **accept** |
| 2 | `residual/CRS1/g10b-loop-shared-claim-change-helper` | g10b-loop 42/42; async-valid 42/42 | c3 SEM351@84:9 (by diff: the same program, scratch Shared, list returned); async SEM351@68:9 | p2, p4, p5, p6 (the Step/loop shapes, as above) | **accept** |
| 3 | `residual/CRS1/g3c-default-collect-claim-change-helper` | g3c 41/41 (failure path); async-valid 42/42 | c1, async (as row 1) | p4 (fail exit). The existing `scratch-claim-container-failure-caught` (SEM351@72:5) and `-failure-propagated` (SEM351@68:22) are rejected in my family run. | **accept** (F3) |
| 4 | `residual/CRS1/confref-collect-forwarded-item-field-change-helper` | confref 42/42; async-valid 42/42 | c1, async (as row 1) | p10 = the exact confref program (stated `backed_by(result.Some.State, self.State)`, `.Forwarded`) with a scratch Shared and a returned list: SEM351@60:9.<br>p11 = stated `Next` pulled by hand into an outer list: SEM329@57:5. | **accept** (F3) |
| 5 | `residual/CRS1/claim-change-to-change-store` | claim-change-to-change-store 42/42; async-valid 42/42 | change-shared-helper SEM351@66:9; async SEM351@68:9 | p3 = the exact `Move` program in scratch: SEM351@46:9.<br>p2 SEM329@41:5.<br>`sf-crs1-change-retention` pair: twin SEM351@16:5 in both modes; valid 42 in both modes, 42 native. | **accept** (F3) |
| 6–9 | FR1 rows (`live-matrix-mark` and `qualification-residual` × `fr03-c04-p51-stringmap-failure-payload`, `fr03-failure-payload-take`) | 15 refs: 13 at 42/42, 2 (g4b2d) at 9/9 | All 31 rejected at the batch's exact ID and position (the write, fail, try or escape step; positions spot-checked in the files) | `attempt` route: q1 SEM202@11:5, with control q1v 42/42.<br>Caught payload stored into an outer list: q2 SEM202@12:5.<br>Scratch payload kept past its region: q3 SEM202+SEM329@12:5.<br>Generic `G[T]` taking its argument: q4 SEM202@13:5.<br>Struct payload through `try`: q5 SEM202@15:5.<br>Frame-local struct payload: q6 SEM351@7:60, at the `fail`.<br>Failure set, two levels of `try`: q7 SEM202@17:5.<br>Source-free inferred `try` fact, both modes: sf-q8 SEM202@12:5.<br>Interface slot stating an owned payload while the impl borrows: q9 SEM356@13:5.<br>Callable failing with a borrow (IE-40): q10 SEM351@10:55. | **accept** ×4 (F5) |
| 10 | `backlog/FR-04` | 6 `run/` refs 42/42; sf-copy-elements-valid 42/42 (also 42 published-artifact) | All 7 rejected at the step (SEM202 scope, write or mutable-view; SEM351 callee-local and own-storage; generic; source-free both modes) | Scratch-backed source: r1 SEM202+SEM329@14:5.<br>Fail exit: r2 SEM202@19:5.<br>Unstated interface slot: r3 SEM356@13:5.<br>Closure: r4 SEM202@9:5.<br>Owned-element inner view, direct and generic: r5 SEM351@10:29, r6 SEM351@9:29.<br>View of views through a `Span` input: r7 SEM202@16:5. | **accept** (F2) |
| 11 | `false-rejection/bp-r254-generic-member-scalar-retention-SEM356` | stores-scalar 42/42; stores-span-valid 42/42 | span-scratch SEM202+SEM329@31:5; fixed-array-span-inferred-scratch SEM202+SEM329@20:5 | Unstated slot, impl stores a fixed array of spans: s1 SEM356@14:5.<br>Template storing `[T;1]` into a scratch-bound frontier: s2 SEM351@10:5.<br>Template storing bare `T`: s2b SEM202+SEM329@18:5.<br>Template `AddReserved` of `[T;1]`: s5/s6 SEM351 in `Keep`.<br>Source-free, both modes: sf-s9/sf-s9w SEM351 at the call.<br>**Plain-data controls:** s2c (u8 instance) 42/42; s4 (`[u8;2]` through a higher-kinded slot) 42/42. | **accept** (F6) |

**Contract-repair conditions (BP-R101 for CRS1, BP-R221 for FR-04, BP-R254) all hold:**
1. Every newly accepted program runs natively and under the oracle with the same exit (38 native = oracle).
2. The source-free pairs agree in both library modes.
3. The importer refuses a forged Change-source `backed_by` naming a write token, the target itself or a path (BKI223); the test passed.
4. Every C33/CB1 unsafe set stays rejected: 65/65 at their header ID and position.
5. Closure-capture and async-carrier variants were probed.
6. `Iterator.Collect` states `[backed_by(result, storage, self)]` (`lib/Std.Kernel/src/kernel.buk:242`).

## Findings

No new program is accepted unsoundly. All findings are P3.

### F1 [P3; would be P2 without this report's execution] The batch's executed evidence has no native run and no registered tree identity
- **Where:**
  - `roadmap/assessments/borrow-closeout-002/gates/evidence/batch-2-executed.json:2`
  - `gates/batch.py` (`summarize`)
  - `tools/borrow-matrix.ps1:616`
- **Expected** (ledger rule: the program runs natively and in an oracle build; the census `evidenceAnchors` carry sourceCommit/tree/compilerSha256) **vs actual:**
  - Every safety argument says "42 natively and in oracle builds" (e.g. `batch-2.md:23`).
  - But `borrow-matrix.ps1` sets the oracle variable for every case unconditionally, so the snapshot behind `batch-2-executed.json` contains oracle runs only.
  - Its anchor, "CO-INT batch-2 snapshot (tree: C11 merge, …)", is not a registered `evidenceAnchors` entry and names no hash.
- **What closes the gap now:** this report's native table. 38 native builds with no oracle variable, all exits equal to the oracle exits. One build was rebuilt with `--native-link-evidence`, and its `CodegenIdentity` lacks `|poison-quarantine-v1|` (g10b-collect, native 42). These are tied to treeIdentity `bd9f7bfc…`.
- **Condition:** the closing script must cite this report (native table plus treeIdentity), or register an anchor with full identity plus a native run. If it ingests only `batch-2-executed.json`, the "runs natively" clause stays unevidenced.
- **Owner to fix:** the CO-INT closing script and `batch.py summarize` (add an identity block and a native pass).

### F2 [P3] Row 10 lists two rejected `fail/` cases as valid references
- **Where:** `batch-2.md:313-314`; the census row `backlog/FR-04` `caseRefs`.
- `carried-loan-look-list-element-stored.buk` (SEM202@23:5) and `carried-loan-look-view-of-views-element-stored.buk` (SEM202@22:5) are the write twins.
- **Fix:** move them to `unsafeTwinRefs`, or have `batch.py` split references by outcome.

### F3 [P3] Rows 3, 4 and 5: the listed twins are not the closest neighbours
- **Row 4** (`batch-2.md:61`): its twin is row 1's c1, which lacks the confref shape (stated field relation plus `.Forwarded`).
  - Pin `F:/Buk-worktrees/rev-gates-2/.buk/rev/probes/crs1/p10-confref-forwarded-scratch-return.buk` (SEM351@60:9).
- **Row 5** (`:75`): its twin uses `Step(change s: Shared[State])`, not the valid program's `Move(change source: Resources)`.
  - Pin `F:/Buk-worktrees/rev-gates-2/.buk/rev/probes/crs1/p3-move-helper-return-from-scratch.buk` (SEM351@46:9).
- **Row 3** (`:47-48`): its twins don't exercise the failure path of the valid program.
  - Add `tests/corpus/fail/memory-safety/scratch-claim-container-failure-{caught,propagated}.buk`; both are rejected.

### F4 [P3] The async-carrier twin's description is inaccurate
- **Where:** census `distinction` of `crs1-collect-async-carrier-scratch` (`batch-2.md:20,34,48,62,76`).
- It says "the iterator held across an await". In the twin, `await runtime.Yield()` comes before the scratch block (a region cannot span a suspension, SEM330), so no iterator is held across an await in the unsafe form.
- **Fix:** reword the description, e.g. "c1 inside an async function".

### F5 [P3] FR1 rows: unlisted corpus twins and argument wording
- Three existing corpus twins are not in the rows. All three are rejected and located:
  - `fail/relations/fr1-stated-failure-borrow-write.buk` (SEM202@12:5) is the declared twin of the valid ref `fr1-stated-failure-borrow-valid` (its header, line 3).
  - `fr1-failure-callee-local.buk` (SEM351@9:5).
  - `fr1-stated-contract-omits-failure.buk` (SEM358@9:24).
- **Fix:** add them to the FR1 rows.
- **Wording:** the arguments say "42" for every valid ref, but the two g4b2d refs exit 9, and in the CRS1 argument g3c exits 41.

### F6 [P3, precision, sound] A template storing `[T; N]` into a Change input infers no retention
- **Where:** `src/Buk.Mir/MirSummaryScheduler.fs:122-139` (`symbolicTypes` excludes fixed arrays) together with `MirFacts.retentionHolderTypes`; the row 11 argument at `batch-2.md:342`.
- **What happens:**
  - With a bare `T` (s8, s2b), retention is inferred and the caller's write or region exit is rejected.
  - With `[T;1]`, no retention is inferred, and the instance decides SEM351 in the callee. This fails closed: s2, s5, s6 and sf-s9/sf-s9w are rejected in both modes.
  - But it is a false rejection of valid programs:
    - `F:/Buk-worktrees/rev-gates-2/.buk/rev/probes/bp/s7-template-fixed-array-T-addreserved-valid.buk`: SEM351@7:5.
    - `F:/Buk-worktrees/rev-gates-2/.buk/rev/probes/bp/s2v-generic-elem-fixed-array-outer.buk`: SEM351@10:5.
- **Argument wording:** row 11 says "(or a fixed array) argument … carries no borrow". That is too broad; the code comment's reading ("a fixed array holds what its element holds") is the correct one.
- **Fix:** record a census false-rejection row. The owner is retention inference (the BP-R254 owner).

### F7 [P3, housekeeping] Two stale waiting markers
- `F:/Buk/.buk/orchestration/borrow-closeout-002/waiting/heavy-n-38736.txt` and `heavy-n-39652.txt` are left over from my two heavy runs, which I stopped while they were still queued.
- I relaunched those runs as light. I did not delete the markers (CO-R15); please clean them up.

## Checked with no finding
- **Writer evidence reproduces:** all 77 cases in the batch match `batch-2-executed.json` exactly in the oracle snapshot, with 0 differences (31 accepted, 46 rejected).
- **Twin genuineness:**
  - c1, c3, change-shared-helper and the FR-04 scope, write and callee-local twins were each compared with their valid program by diff.
  - Rejection positions were opened in the files: the region exit, the `return take items`, the write, the `fail`/`try`, or the store.
- **Spec alignment:**
  - CRS1 matches borrowing.md "Retention into Change inputs" (whole input, allocation backing only, STORE-ESCAPE1 escape half: p7, p8, u1).
  - FR1 and FAIL-EXIT1 match the Boundary relation algebra FR1 item (the stated ceiling is SEM358 at the exit; the frame check runs at every fail exit; callable types state none: q10).
  - FR-04 matches the Look-retention rule (an owned element's own storage is an escape: r5, r6).
  - BP-R254 matches PLAIN-RETENTION1.
- **u3** (a view into a Look holder's Shared contents is rejected even while the holder lives) is rejected by the rule that a store of a view of the callee's own storage is an escape. That is a by-contract rejection, not a defect.

## Evidence (commands and counts)
- **Build:** `pwsh ./tools/buk.ps1 build` (full Release rebuild, 242.6 s, exit 0), then `grants` (PASS). Both ran through `machine.ps1` with a private `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR`.
- **`identity`:** as in the header.
- **Oracle snapshots** (`tools/borrow-matrix.ps1 snapshot`, `BUK_VERIFY=shadow-assert`; the tool forces the oracle):
  - 77 writer cases: 77/77 match.
  - Published-artifact: 12 cases plus 2 reruns, all as expected.
  - CRS1/C33 family: 122 cases, all 122 matching their headers' diagnostic ID, position and exit (65 rejected, 57 accepted).
  - My probes: 48 programs, plus 3 unlisted corpus twins.
    - 36 unsafe variants, all rejected at the unsafe step.
    - 6 valid controls accepted (p1, q1v, s4, sf-p9v, s2c, u4).
    - 3 valid neighbours rejected: u3 (by rule); s2v and s7 (F6).
    - Probe sources are under `F:/Buk-worktrees/rev-gates-2/.buk/rev/probes/`; snapshots are in `F:/Buk-worktrees/rev-gates-2/.buk/rev/snap-*/snapshot.json`.
- **Native:** `F:/Buk-worktrees/rev-gates-2/.buk/rev/native.ps1` (no oracle variable, `BUK_HOST=0`).
  - 38 builds: 31 writer-accepted, sf-crs1-valid, and 6 probe controls. Every native exit equals its oracle exit (42, 41 or 9).
  - One build was confirmed oracle-free through `--native-link-evidence`.
- **Tests:** `test -Filter "FullyQualifiedName~ProjectionHostileTests&(DisplayName~Change-source|DisplayName~failure fact)"`.
  - TRX Counters, which I read myself: total=2, executed=2, passed=2, failed=0.
  - The two tests: CRS1 Change-source BKI223, and the FR1 failure-fact admission.
- **Clean-up:** no `bukc-host` from this worktree is left running.

## Lenses
- **spec-alignment:** each row's argument was checked against the language owner and the decision rows. No ad-hoc shim and no weakened check in the cited mechanisms. The row 11 wording is too broad (F6).
- **strategic-maintainability:** the batch renderer mixes rejected cases into "valid references" (F2) and records no native run or tree identity (F1). The census twin lists miss the closer neighbours that exist or that I built (F3, F5).
- **test-adequacy:** across the four contracts, every backing (scratch, frame local, heap/Shared, closure capture), route (direct, helper, generic, interface slot, callable, source-free in both modes) and exit (return, fail, try, attempt, region end, write) I probed is rejected where unsafe. Cells not covered: see Limitations.

## Limitations
- **Not probed:** `try for` (iterate exit) and async failure exits with a borrowed payload; FR-04 and BP-R254 under suspension.
- **Native runs** used the source-path library mode only. Published-artifact mode ran under the oracle only.
- **F6 provenance:** I did not establish whether the false rejection pre-dates BP-R254 (`95bb35cdc`). I didn't bisect it.
- **Effort:** I can't confirm the effort level I ran at, so I don't claim the addendum's `(xhigh)`.

Final identity addendum: treeIdentity bd9f7bfce76ed579560336d60d3ba80b6baef84d
