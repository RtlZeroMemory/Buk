# W6: the process (D1-D3, H7/H10/H11)

Written 2026-10-25 by the W6 Fable 5.1 subagent of the borrow audit. Reading and measurement only: no probe was
run. Scripts under `probes/W6/` (`runs.py`, `sessions.py`, `reviews.py`, `merges.py`, run with `python -I`)
computed every table below from the coordination directory `F:/Buk/.buk/orchestration/borrow-closeout-002/`
(cited as `<coord>/...`) and the integration record (`[int]`, worktree `borrow-closeout-002-integration-001`,
`roadmap/assessments/borrow-closeout-002/README.md`). Per-report review data: `w6-rounds.csv` beside this file.

## Summary

Ranked bottlenecks (one number each; details in D2):

1. **The C1 element-backing review-fix loop never converged:** 6 review reports, 6 blocked, 0 clear, 11 P1
   headings, 5 reviewer instances, 8 writer generations, 6 merges of C1 heads, and the class (#16-#22) still
   open at the audit (`<coord>/reviews/rev-c1-*`; CO-R164, CO-R174-176).
2. **Integration noise from the deferred golden re-capture:** 466 known golden reds carried through three wave
   runs of 1 h 6 m to 1 h 20 m each (waves 6-8), so 580 reds had to be attributed by hand, 113 of them by bisect
   (`[int]` README.md:51-57; CO-R60).
3. **Rotations and context limits:** 31 ROTATED events, 7 + 3 checkpoints, 8 runs killed at a quota limit,
   47 handoff files, at least 14 recorded compactions, and four changes of the rotation limit in two days
   (650k -> 500k -> 400k -> "fresh successor above ~200k").
4. **Five sessions, four mode switches**, every one triggered by a quota, a crash or a kill, not by the work:
   Claude medium writers -> Muse xhigh -> Muse high -> Muse medium -> serial Claude medium. One 1 h 20 m wave
   run was lost to the crash and redone; about 7 h of Muse idle followed the 23:29 kill.
5. **Merge interactions:** 13 of 30 merge rows had textual conflicts (9 in checker `.fs` files), and five
   interaction defects arrived through clean auto-merges (MIR057, NextOf MIR062, the described-exit SEM358 pair,
   two `lendsFromBorrowLeaf` definitions, the A1 two-behavior export). None of #16-#22 was merge-induced.
6. **Harness time under load:** the full suite is documented at 13-16 min, was measured at 37-38 min by the
   programme's S3, and ran 66-80 min as `test -Affected` under `shadow-assert` and the 75 % machine cap; a 35 min
   matrix sample was killed by the harness's fixed 20 min blame limit.
7. **Adversarial reviewers, not test layers, found the class:** all of #16-#22 and 26 of the 30 review P1
   headings came from Claude Opus 5.5 xhigh reviewers (4 from Muse xhigh reviewers); at least four of #1-#15
   (#2, #9, #12, #13) were found by writers probing their own area (`journal.md:84, 266, 278, 302`); in the
   records read, no numbered soundness defect is attributed to a wave run, the matrix sample, the ledger or the
   oracle alone (finder of #1, #3-#7, #15 not determined).

Hypotheses: **H7 partial** (confirmed for internal errors and false rejections through clean merges; refuted as
a cause of #16-#22, all pre-existing on main). **H10 partial** (the measurable overhead is large, CO-INT alone is
19.5 % of ended Muse writer hours, but the reviews that are the main cost are also the only effective defect
finder; Claude tokens are unrecorded, so the ratio cannot be computed). **H11 refuted for soundness, partial for
load** (10 of 673 census rows name Std; the Std alarms were precision gaps of the new verifier; the two Std-shaped
internal errors are compiler roots).

D3 in one line: the one recommendation that would have prevented #16-#22, "one producer per borrow question",
was planned (BORROW-AUDIT-001 problem 1, BA4/BA6), built as far as the `Borrow*` modules (BORROW-OWNERS-001..007
all `Status: done`), and explicitly stopped at the inference boundary: `compiler/borrow-solver.md:196-199` still
lists "MirRelationInference and MirFlowVerification using BorrowPlaces instead of their own place walks" as
deferred, and that boundary is where every one of #16-#22 lives.

## D1. The process as it ran

### D1.1 Timeline (GST; sources `<coord>/sessions.md`, `decisions-summary.md`, `journal.md` by id)

| When | Session and mode | What changed | Why |
| --- | --- | --- | --- |
| 2026-10-23 09:45 | Session 1 (Claude Desktop): Claude coordinator; 6 `buk-borrow-writer-medium` writers + xhigh `buk-reviewer`s | wave 1 = CO-INT, C11, C1, C2, C10, C6 (`coordinator-prompt.md:153-165`); reviewers xhigh (CO-R2); rotation 500k/550k (CO-R3, overriding the prompt's 550-650k at `coordinator-prompt.md:277`) | plan |
| 2026-10-23 18:43-18:52 | Session 1 ends: CHECKPOINT of every agent (7 checkpoint handoffs, `checkpoint-list.txt`) | all 15 writer agents retired | Claude weekly limit (`sessions.md`, "RETIRED at the owner's CHECKPOINT (weekly limit)") |
| 19:00-19:01 | Session 2 (T3 Code): interrupted before spawning | - | CO-R45: the CLI account's windows bind the session |
| 19:07 | Session 3 (Claude CLI): same Claude mode; up to 13 writers + 2-3 reviewers | respawn of the six checkpointed writers; late members C4b, C9, C78, C3, C4, C10b start from MERGE-BASE (CO-R44/45) | continue |
| 2026-10-24 00:30-00:50 | 5-hour window exhausted: every live agent stopped with HTTP 429, resumed at 00:50; pacing to ~11 agents (CO-R89, `journal.md:312`) | - | account limit |
| ~08:00 | Coordinator CLI process crashed; 08:18 owner stop; 08:25 129 sprint processes killed, WAVE-RUN 7 void (`journal.md:379-382`) | all Claude agents stopped; uncommitted work committed as WIP, UNBUILT, UNVERIFIED (`journal.md:381`) | crash + Claude weekly 76 % |
| 08:40 -> ~10:10 | Session 4 (Claude Desktop Opus 5.5 xhigh coordinator): Muse writes all code at **xhigh**, Muse member reviews; Claude reviews only the integration (CO-R129; `muse-orchestrator-prompt.md` §0) | 6 Muse writers + 2 reviewers; rotation 400k/450k (CO-R142) | Claude weekly 77 % |
| 12:45 | Muse writers to **high** (CO-R138; first `effort=high` START row in `muse/runs.tsv` at 12:45:15) | - | Muse usage |
| 15:21-18:13 | Muse 5-hour window 60 % -> 81 %: CHECKPOINT all at ~95 %; two writers until the reset (CO-R151, CO-R153) | first mechanically enforced rotation (CO-R149): `machine.ps1` refuses builds over the limit or after a compaction | C1-5 had failed to rotate after a compaction (`journal.md:492`) |
| 18:13 | Muse writers to **medium** with fully specified orders (CO-R154, CO-R155); a session above ~200k gets a fresh successor (CO-R163) | - | usage; mid-order compactions |
| 23:06 | Muse 5-hour quota exhausted: c1, co-int, c78, c12, c11, c3 runs end with 429 and resume after 15 min (`journal.md:568`) | - | quota |
| 23:29 | Every Muse run killed when the coordinator's Claude process exited (`journal.md:572`); 8 runs without END rows | WIP checkpoints pushed (CO-R168) | process exit |
| 2026-10-25 06:45 | Session 4 -> 5 handoff: Muse weekly ~90 %, Claude weekly 80 % (`handoff-coordinator-2026-10-25.md` §2) | resume wave planned after the Muse reset | quota |
| ~07:00 -> | Session 5: **serial Claude**, one Opus medium writer at a time + xhigh Claude reviewers until 98-99 % of the Claude weekly (CO-R169); Muse stays stopped | C1-8, rev-c1-5, CO-INT-9, rev-c3-3 (`tools/agents.txt`); #19 (CO-R171), #20-#22 (CO-R174) found; MIR057 after the C6 merge (CO-R173) | owner |
| 10:22 | This audit starts; the sprint is paused after in-flight work (CO-R176) | - | - |

Sprint wall clock from the first spawn to the handoff: about 45 h; to the audit start about 48.6 h. Soundness
defects found: 22 (#1-#14 by the session-3 end, #15-#18 in session 4, #19-#22 in session 5; `handoff` §4 and
its 11:00 update).

### D1.2 Writers, rotations and handoffs per member (`probes/W6/sessions.py`)

Columns: Claude writer agents of sessions 1-3 (`sessions.md`); Claude ROTATED and CHECKPOINT retirements
(`tools/agents.txt`); Muse writer sessions of session 4 (`muse/registry.md`), those whose last event is
ROTATED or names a compaction; the highest generation number reached; handoff files in the member worktree's
`.buk/rotation/`.

| Member | Claude writers (s1-3) | Claude ROTATED | CHECKPOINT | Muse writers (s4) | Muse ROTATED | Muse compacted (registry) | Max gen | Handoff files |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| CO-INT | 4 | 2 | 1 | 4 | 3 | 0 | 8 (9 with Claude CO-INT-9) | 6 |
| C1 | 4 | 2 | 1 | 3 | 2 | 0 | 7 (8 with C1-8) | 5 |
| C11 | 6 | 3 | 1 | 3 | 2 | 0 | 9 | 6 |
| C6 | 5 | 3 | 1 | 3 | 2 | 1 | 8 | 7 |
| C2 | 3 | 1 | 1 | 3 | 2 | 0 | 6 | 5 |
| C5 | 3 | 1 | 1 | 0 | 0 | 0 | 3 | 3 |
| C78 | 2 | 1 | 0 | 2 | 1 | 0 | 4 (5 planned) | 4 |
| FIX-1 | 3 | 1 | 1 | 1 | 0 | 1 | 4 | 3 |
| C12 | 0 | 0 | 0 | 3 | 2 | 0 | 3 | 2 |
| C9 | 2 | 1 | 0 | 1 | 0 | 0 | 4 | 2 |
| C3 | 1 | 0 | 0 | 2 | 1 | 0 | 3 | 1 |
| C4b | 2 | 1 | 0 | 1 | 0 | 1 | 3 | 1 |
| C10b | 1 | 0 | 0 | 2 | 0 | 0 | 3 | 1 |
| C4 | 1 | 0 | 0 | 1 | 0 | 0 | 2 | 0 |
| C10 | 1 | 0 | 0 | 0 | 0 | 0 | 1 | 1 |
| Total | 38 | 16 | 7 | 29 | 15 | 3 | - | 47 |

Reviewer instances: 16 Claude (sessions 1-3) + 10 Muse (session 4) + 2 Claude (session 5) = 28. Writer instances
over the sprint: 38 + 29 + 2 = 69 for 15 member roles.

Compactions: the registry names 3; `muse/rotation-watch.log` records 8 mechanical ROTATE appends, each with
`compactions=1`, at contexts of 158k-210k; the journal names compaction events for CO-INT-6, C6-7, C11-8, C2-5,
CO-INT-7, C12-2, C78-3, C3-2, C1-6 (twice), C6-8, C78-4 (twice) and C1-5 (`journal.md:492-574`). The sourced
figure is **at least 14 compaction events in 12 Muse sessions**, most of them inside one order.

Rotation-limit history: 550-650k, hard 750k (`coordinator-prompt.md:277`) -> 500k, hard 550k (CO-R3, the same
day) -> 400k, hard 450k (CO-R142) -> mechanical gate at 400k or after any compaction (CO-R149) -> fresh successor
above ~200k for a new order (CO-R163). Four changes in 32 hours.

### D1.3 Muse runs per role (`probes/W6/runs.py` over `muse/runs.tsv`, 133 rows, 71 START / 62 END)

| Role | Runs | Ended hours | 429-limited |
| --- | --- | --- | --- |
| co-int | 9 | 11.65 | 1 |
| c6 | 5 | 8.82 | 0 |
| c11 | 6 | 8.59 | 1 |
| c12 | 5 | 7.90 | 1 |
| c78 | 4 | 4.79 | 1 |
| c1 | 5 | 3.65 | 1 |
| fix-1 | 3 | 3.46 | 0 |
| c2 | 5 | 2.99 | 0 |
| c3 | 5 | 2.76 | 1 |
| c4b, c4, c9, c10b | 1, 2, 1, 3 | 2.20, 1.65, 1.24, 0.01 | 0 |
| 10 reviewer roles (rev-*) | 17 | 8.53 | 1 |
| **Total** | **71** | **68.2** | **7** |

Writer runs 54 = 59.7 h; reviewer runs 17 = 8.5 h; wall clock 10:09 -> 23:29 = 13.3 h, so about 5.1 concurrent
runs on average under the 6 + 2 cap. Effort tags: 16 writer runs `high`, 28 `medium`, 12 reviewer runs `xhigh`
(the first 15 runs carry no tag: xhigh, CO-R129). The hours are **lower bounds**: 8 STARTs have no END (killed
23:29); two launcher hangs wrote late END rows (`journal.md:499`; C1-5 alone ran 4 h 38 m per `journal.md:485`
against c1's 3.65 h total; c10b's 0.01 h omits C10b-2's run to READY). Adding the open STARTs' elapsed time to the
kill gives 101.8 h, but that includes the two hung runs, so the defensible range is 68-100 h of Muse run time.

### D1.4 Review rounds and findings per member (`probes/W6/reviews.py`; full rows in `w6-rounds.csv`)

Severity counts come from the `### F<n> [P<k>]` headings; P1 agrees with every summary line spot-checked; P2/P3
are approximate (grouped headings and table-only reports under-count, re-listed fixed items were excluded).

| Member | Reports | Blocked | Clear | P1 | P2 (approx.) | P3 (approx.) | Reviewer instances | Note |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| C1 | 6 | 6 | 0 | 11 | 7 | 8 | 5 | never cleared; #10, #16-#22 all in this loop |
| C11 | 5 | 4 | 1 | 0 | 9 | 4 | 4 | four blocks on P2 only (mode disagreement, missing pins/records, a red own test) |
| C6 | 5 | 3 | 2 | 4 | 3 | 7 | 4 | 3 P1 introduced by C6 (rev-c6-1), loop P1 (rev-c6-2) |
| FIX-1 | 5 | 3 | 2 | 4 | 2 | 9 | 3 | #14, #15 fixed; closure exemption two rounds |
| gates | 4 | 2 | 2 | 1 | 6 | 9 | 3 | batch-1 P1 became FIX-1 |
| C5 | 3 | 2 | 1 | 6 | 2 | 3 | 1 | #8, #11; same reviewer three rounds |
| C2 | 3 | 2 | 1 | 1 | 2 | 3 | 3 | #12; R2-F1 reclassified (CO-R143) |
| C4 | 3 | 2 | 1 | 1 | 2 | 6 | 2 | r2 blocked on trailing whitespace alone |
| C3 | 2 | 1 | 1 | 2 | 1 | 2 | 2 | F1 C3-caused ICE; F2 = #16 on main |
| C4b | 1 | 0 | 1 | 0 | 0 | 5 | 2 | - |
| **Total** | **37** | **25** | **12** | **30** | **34** | **56** | **28** | - |

By reviewer model: 25 reports by Claude Opus 5.5 xhigh carry 26 P1; 12 reports by Muse xhigh carry 4 P1
(rev-c1-4: #17, #18; rev-c3-2 r1: the C3 ICE and #16). Eight of the 25 blocked verdicts carried no P1 and no
mode disagreement (rev-c11-1/2/3/4, rev-c2-2, rev-c4-2-r2, rev-c6-2-r2, rev-gates-3-r1); CO-R58 later let a
rejection-only fix round merge at FIXED. Finders outside the review reports: #2 (C1 writer, `journal.md:84`), #9
(C78-1, :266), #12 (C2-3, :278), #13 (C4b-1, :302); #15 was confirmed on main during FIX-1's work (:442, CO-R133).
Reports whose P1 was pre-existing on main rather than introduced by the
member: rev-c1-2, rev-c1-3 (F1), rev-c1-4, rev-c1-5, rev-c3-2 (F2), rev-c5-1-r2, rev-fix-1-2-r1, rev-gates-1
(from the reports' own "same on base" statements).

### D1.5 Merges, conflicts, wave runs and re-pins (`probes/W6/merges.py` over `[int]` README.md:14-57)

- 30 merge rows: C1 6, C11 5, C6 5, FIX-1 3, C2 2, C9 2, C3/C4/C4b/C5/C10/C10b/C78 1 each.
- 13 rows name a conflict: `development/decision-log.md` 6 rows; `MirSummaryScheduler.fs` 3 (rows 21, 23, 25);
  `BorrowIssue.fs` 2 (16, 18); `MirRelationInference.fs` 2 (21, 23); `MirFacts.fs` 2 (22, 23);
  `tests/borrow-matrix/README.md` 2; `BorrowCalls.fs`, `BorrowRecovery.fs`, `BorrowExports.fs`,
  `BorrowAccesses.fs`, `BodyState.fs`, four `Projection*.fs`, `SummaryProductionTests.fs`, `ProjectionSupport.fs`,
  `test-affinity.json`, `language/borrowing.md` 1 each; row 3 the census JSON. 8 further rows record clean
  auto-merges of the same checker files.
- Wave runs: waves 1-5 per merge (`test -Affected`, 12,271 to 12,662 tests, 1 to 123 reds); wave 6 12368/12836
  (468 reds, 465 goldens); wave 7 13006/13474 (468 reds, 1 h 20 m, a redo after the crash); wave 8
  13822/14402 (580 reds, 1 h 6 m, narrowing refused at 1,190 changed paths, so a full suite). 466 goldens carried
  from wave 5 onward for the single BP-R150 re-capture (CO-R60); 113 new wave-8 reds all bisected
  (`[int]` README.md:57, `.buk/gates/w8-bisect*.log`).
- Re-pins: 19 mentions in the record; the ContractScheduleTests work counts moved by several merges and are to be
  re-pinned once at the end (`handoff` §6); the CO-R156 re-pin's own edit caused 45 ledger reds in wave 8; the
  invalid WIP census `ad02f2444` broke the re-pin (ledger 23/102) and was redone (`journal.md:603`).
- End-of-merges table `[int]` README.md:123-131: every row (pure-move split, census re-pin, golden re-capture,
  owed decision rows, clean-checkout ledger, dated record) is empty; the pre-check (:134-137) has not run.

### D1.6 Harness run times (three figures for "the full suite")

| Measurement | Time | Source |
| --- | --- | --- |
| Full suite, documented | 13-16 min | `CONTEXT.md` "Tests"; `CLAUDE.md` "Long commands" |
| FullSuite at S3, full power, programme | 37-38 min | `borrow-programme/final-report.md:59` |
| Programme pre-check items | matrix snapshot ~6 min, soak ~22 min, BP-R156 parity 39.5 min (10,116 builds) | `final-report.md:60-61` |
| `test -Affected` shadow-assert, wave 7 (C: `machine.ps1` 75 % cap) | 1 h 20 m | `[int]` README.md:55 |
| `test -Affected -AllowFullSuite` shadow-assert, wave 8 | 1 h 6 m | `[int]` README.md:57 |
| Borrow-matrix sample, C5-3, under load | 34 m 50 s by direct `dotnet test`; `buk.ps1 test`'s fixed 20 min blame limit killed it | `journal.md:372` |
| Perf bisect of a 60 s test miss | load, not code (48.9 s vs 43.4 s A/B) | `journal.md:344`, CO-R109 |

### D1.7 What is and is not measurable about tokens

- **Claude session tokens were not recorded.** `tools/ctx.py` reads the usage of the last assistant message of a
  live subagent transcript (a context size, not a total); `usage.py` prints the account's 5-hour and weekly
  utilization percentages; `last_usage.py` replays `get_usage` results from a coordinator transcript. No per-agent
  or per-member total exists. The only recorded rates: about 1.5 % of the weekly limit per hour with 7 writers
  and 2-3 xhigh reviewers (`journal.md:234`); Claude weekly 77 % at the session-3 end, 80 % at the session-4 end.
- **Muse:** one measured session (rev-c2-2): 138 model calls, 20.5 M input tokens, 55 k output, 26 reminder
  sub-agent calls = 1.26 M input (~6 %); "input context re-sent per call dominates"; CO-INT's WAVE-RUN 7 run made
  about 38 `Start-Sleep` polls of 290 s, each a full-context call (`journal.md:452`). The Muse CLI exposes no
  usage figure (`journal.md:496`); one medium writer cost about 3.5 % of the 5-hour window per hour (CO-R153).
  `musectx.py` measures the prompt size of the last call and infers compactions from a >30 % drop.

## D2. Bottlenecks ranked by cost

| # | Bottleneck | Cost | Cause | Evidence | Alternative that would have avoided it |
| --- | --- | --- | --- | --- | --- |
| 1 | C1 element-backing review-fix loop | 6 rounds, 0 clear; 11 P1 headings; 5 reviewer instances; 8 writer generations; 6 merges of C1 heads; the class still open | Each round fixed the routes the reviewer named (fixed arrays, Drain, Set, SplitAtMut, GetDisjointMut, token-argument calls, aggregates, helper tokens) by enumerating producers; the structural fact, two models of "which storage does this view view", was ruled only at round 4 ("not a name list", CO-R164) and the unification only at round 5 (CO-R174-176) | `reviews/rev-c1-1-r1` .. `rev-c1-5-r1`; `[int]` rows 2, 5, 7, 8, 12, 19; `c1-viewed-storage-unify.md:14-18` [c1] | Unify viewed storage first (the module map's deferred line, `compiler/borrow-solver.md:196-199`, named the obstacle on 2026-09); treat the second P1 of the same class as a stop signal for route fixes |
| 2 | Integration noise: deferred golden re-capture | 466 known reds in every wave run from wave 5; 3 runs of 66-80 min; 580 wave-8 reds, 113 new, every one bisected by CO-INT; one invalid census checkpoint | CO-R60 chose one re-capture at the end; `test -Affected` selected 12.8k-13.5k of ~14.4k tests in waves 6-7 and refused to narrow at 1,190 changed paths in wave 8, so every wave run is nearly the full suite under shadow-assert | `[int]` README.md:49-57; CO-R60; `journal.md:603` | Re-capture goldens per wave (they are attributed by bisect anyway), or a classifier that auto-attributes decided deltas before the run; cap concurrent members so narrowing stays possible |
| 3 | Rotations, compactions and limit changes | 31 ROTATED, 10 CHECKPOINT, 8 kills, 47 handoffs; >= 14 compactions mid-order; 4 limit changes; one merge pushed UNVERIFIED and never built at a rotation gate (`journal.md:497`), one tip pushed UNVERIFIED (`journal.md:498`) | Orders sized for a 500k writer, then a 200k one; compaction thresholds and the rotation rule lived in prompts a compaction could drop (`journal.md:492`); each rotation re-reads the brief, role card and handoff | `sessions.md`; `muse/registry.md`; `rotation-watch.log`; CO-R3, CO-R142, CO-R149, CO-R163 | Fix the writer size first and size orders to it (CO-R155 did this at 18:13 on day 2); never rotate mid-order; verify before push at every stop |
| 4 | Mode switches and account limits | 5 sessions, 4 switches; WAVE-RUN 7 redone (1 h 20 m); 129 processes killed; ~7 h Muse idle after 23:29; 67 Muse order files, templates and two addenda written for the Muse mode; 7 runs 429-limited | Weekly and 5-hour quotas on two accounts and a CLI crash; every switch re-created prompts, launchers and meters | `journal.md:312, 379-383, 568, 572`; CO-R45, CO-R129, CO-R138, CO-R154, CO-R169; `muse/prompts/` (67 files) | Plan the sprint to the quota (one mode, concurrency sized to the 5-hour window), not the quota to the sprint |
| 5 | Merge interactions | 13/30 conflict rows; 5 interaction defects through clean merges; two files with 3 and 2 conflict rows (`MirSummaryScheduler.fs`, `MirRelationInference.fs`); the A1 two-behavior resolution lived in the tree for two merges | Up to 13 members editing `BorrowIssue`, `BorrowExports`, `MirRelationInference` and `MirSummaryScheduler` at once | D1.5; CO-R143, CO-R145, CO-R151, CO-R173; `[int]` rows 18, 23, 25, 28 | One owner per file per wave; merge the members that touch the scheduler and inference serially |
| 6 | Harness time under load | 66-80 min per wave run; 35 min matrix sample killed at a 20 min blame limit; 60 s test misses from load | 75 % machine cap (`machine.ps1` affinity 0xFFF0, governor), shadow-assert, 6 + 2 concurrent agents each building | D1.6 | Run wave runs in a quiet window; make the blame timeout proportional; keep the documented 13-16 min figure honest |
| 7 | Bookkeeping blocks | 8 of 25 blocked verdicts had no P1 and no mode disagreement (whitespace, missing records or pins, a red own test), each costing a fix round and a recheck | The review policy blocks on any P2 | D1.4; CO-R58 | Merge at FIXED for rejection-only rounds (CO-R58 did this from session 3); a `check`-style gate before review for whitespace and pins |

Relative size: CO-INT's 11.65 h is 19.5 % of the 59.7 ended Muse writer hours and the largest single role; the
reviewer roles total 8.5 h (12 %). The Claude side cannot be apportioned (D1.7).

## D3. Why the structural recommendations did not stop the class

The class: #16-#22 are writes through a view or token (iterator token, `SplitAtMut` half, `GetDisjointMut`
token, a call writing through a token argument, a token with several producers, a token inside an aggregate, a
helper-returned token) into a local collection that then escapes; `MirRelationInference`'s element scanner
answered "which storage does this view view" with a narrower model than `BorrowIssue.valueViews`
(`00-orientation.md` item 2; `c1-viewed-storage-unify.md:14-23` [c1]). Every one was pre-existing on main and
found by an xhigh reviewer's adversarial probe (D1.4).

| Recommendation | Source | Planned where | Built | Skipped or worked around | Would it have prevented #16-#22? |
| --- | --- | --- | --- | --- | --- |
| One producer per fact; "facts have several producers that disagree" is problem 1 | BORROW-AUDIT-001 §1 (`borrow-audit-2026-09.md:28-31`), §9.8 ranks 1-5 (:1335-1349); decisions BA4 (`decision-log.md:1231`), BA6 (:1233) | story 2: BORROW-OWNERS-001..007 | all seven slices `Status: done` or `landed` (each spec :11); MIR the sole summary producer (OWNERS-001 S1a/S1b); argument authority once (002); downgrade as a MIR fact (003) | the module map's deferred line: "MirRelationInference and MirFlowVerification using BorrowPlaces instead of their own place walks (which needs BorrowPlaces moved above MirRelationInference in the fsproj)" (`compiler/borrow-solver.md:196-199`); C1's design meets the same obstacle (`BorrowIssue` compiles after `MirRelationInference`, fsproj 36 and 35, [c1] :18) | **Yes.** The class is exactly a second place walk in the inference layer disagreeing with the loan layer's view model |
| Exhaustive classification; no fail-open catch-alls (BA3) | audit §4.3 (:358-385), §10.6 criterion 2 (:1444-1445); BA3 (`decision-log.md:1230`) | OWNERS-007 FactProducerGate with allowlist ratchets | `FactProducerGateTests` (`Category=ArchitectureGate`, run by `check`), `FactProducerGateAllowlist.fs`; re-review RR-32/34/35 fixed (`borrow-re-review-2026-09-consolidated.md:173-177`) | two ratchets open at freeze (`handoff` §6; `[int]` README.md:57 item 7); the gate sees `| _ ->` arms, not a positive name list of producers, which is what the scanner used (CO-R164: "via the operation's loan semantics (not a name list)") | **Partially.** A total classifier existed (`MirOperation.valueClassification`, `00-orientation.md`); the scanner did not consume it, and no gate asks whether two analyses answer one question |
| Split the 622-995-line nested-closure functions; 150-line ceiling | audit §1 problem 3 (:35-37), §5 (:386-566) | BORROW-SPLIT-001 (M5), BORROW-SPLIT-002 (S4) | done (`BORROW-SPLIT-002.md:11`, acceptance met); module map `compiler/borrow-solver.md:157-195` | - | **No** (reviewability, not agreement); but the chosen compile order (inference before `BorrowIssue`) is what now blocks sharing the view model |
| Generated matrix over C x K x W x X x U x B, with verdict and exit-code oracles | audit §6.1-6.3 (:576-653): C names "`SplitAtMut` half, `GetDisjointMut` item, `MutableSpan` iterator item, `GetMutChecked`, closure result, callable-value result"; K names "struct field, `Option` payload, tuple, closure capture"; W names "element write"; B names "helper function, generic helper, library through `.bki`" | BORROW-MATRIX-001 parts 1-2 (T1, T2), `tools/borrow-matrix.ps1`, S3 sample | 3,450 case files under `tests/borrow-matrix/` (main); snapshot 3,299 cases at the programme's pre-check; `SplitAtMut` appears in 50 case files and `GetDisjointMut` in 18 (grep, main; which cells they form is W5's question) | the re-review's "matrix dimensions" row is still **open**: "the generator cannot express a field or element store, an `is` binding, a Take into a compiler-owned operation ... that is why 7,400 programs found none of the new P1s" (`borrow-re-review-2026-09-consolidated.md:182`); RR-38 (mutation script) and AX-H1 (source-free cases never `.bki`-only) open (:179, :181) | **Yes for #16-#18** had the designed C x W x B product been generated; #19-#22 are the designed K and B values. The built generator cannot express the element write that every one of them needs |
| Grammar-aware fuzzing of the corpus (swap statements, move a use after a write, `AsSpan` -> `AsMutableSpan`, wrap in a helper) | audit §6.4 (:654-669) -> FUZZ-001 | Final plan Sprint 2 T2.14 borrow targets; T5.5 soak | soak: `relation` 100,000, `bki-relation` 20,000, `borrow-program` 500 cases clean (`borrow-qualify-001/README.md:31`) | the targets are relation, `.bki` and whole-program generators, not the corpus mutator the audit specified | **Unlikely as built**; the designed mutations (`AsSpan` -> `AsMutableSpan`, wrap in a helper) are the #16-#18 and #22 shapes |
| Nightly ceiling of ~200,000 programs; exit criterion "seven nightly runs pass" | audit §6.1 (:589-590), §10.6 criterion 6 (:1451) | - | never: the validation policy and roadmap assume a nightly job (`development/validation-policy.md:31, 173-175`; `roadmap/roadmap.md:14`) that exists only as the unlanded roadmap item NIGHTLY-001 (`roadmap/roadmap.md:295`); no nightly result is cited in any sprint record; the S3 matrix sample (ceiling 200 -> 240, PARITY-CEIL2, CO-R34) stands in | the exit criterion depended on infrastructure that was only ever planned, and was never re-stated | n/a (never run) |
| Architecture-test gate keeping consolidated definitions single (denylist of definition shapes, bound-argument rule, allowlist ratchet) | audit §9.9 (:1351-1363) | OWNERS-007 | the FactProducerGate's size, catch-all and oversized-function ratchets | the denylist of duplicated definition shapes was not built as a test of "two algorithms for one question"; the duplicated place walks stayed allowlisted by omission | **No**: no gate detects two producers of "viewed storage" |
| Re-review RR-33/RR-36: four producers of the element place; four exclusive-operator classifiers | `borrow-re-review-2026-09-consolidated.md:174, 177` | G10 (BORROW-OWNER-INTEGRITY-001) | fixed: one element-place function, one exclusive-operator classifier (:174, :177 "landed in this commit") | the unification stopped at place and operator classification; the view-storage scan above them kept its own enumeration | **Partially**: the same duplication pattern recurred one layer up within three weeks |
| "Rules about open values are provenance invariants, not shape lists" (BP-R236); rerun every reviewer probe set after a relaxing fix (BP-R233) | programme `final-report.md:63-68`; spec `BORROW-CLOSEOUT-002.md:40-44` | adopted as sprint rules; `test -Affected` per wave (CO-R24) | wave runs executed; BP-R233 reruns in every review | CO-R5 cut "BP-R233 cross-products for diagnostics/harness members"; BP-R236 is a rule in a document, enforced by no check; the C1 fixes were shape lists until CO-R164 | BP-R236 names the failure exactly; nothing enforced it |
| Final plan Sprint 2 "a sound, total core", Sprint 5 "prove it" with nine exit gates | `borrow-final-plan.md:168-244`, §3 invariants (:153-167, "One production owner per mechanism") | BORROW-CORE-001, BORROW-QUALIFY-001 | code landed (PR #85, S3 passed); the dated record is a skeleton with all nine gates `open` (`borrow-qualify-001/README.md:5, 24-34`) | the gates count census rows, parity, soak, scaling and evidence; none measures "one owner per question"; the open gates were carried to CLOSEOUT-002 as its opening work (`final-report.md:47-55`) | **No**: a census of known rows cannot find an unknown class; the invariant in §3 had no test |
| Relaxed process BA5/BA7 (gates suspended, one review round, fast-forward landing), then CLOSEOUT-002's cuts (CO-R5) and merge-at-FIXED (CO-R58) | `decision-log.md:1232, 1234`; CO-R5, CO-R55, CO-R58 | speed | used for stories 1-2; CLOSEOUT-002 cut member full suites, soaks, parity and matrix snapshots beyond freeze | - | **No** (the class predates both), but the cuts removed the member-level layers that exercise the integrated tree |
| Independent result-contract verifier (C12, MIR090), added by the owner mid-sprint | CO-R141, CO-R144; `designs/c12-result-contract-verifier.md` [c12] | member C12 | step 1 green; fires unseeded on #15; Std shadow alarms 78 -> 9 (Sync 6, Thread 3) untriaged; unmerged (`handoff` §4) | Production only if mirWork delta <= 5 % and zero untriaged alarms | **Partially** (W5): it covers result and retention sinks; whether it sees an element write into a returned local array is open |

Reading of the table: the plan had the right diagnosis in September and built most of what it planned. What it
skipped is small and precise: the inference layer's own place walk (named as deferred), the element-write
dimension of the generator (named as open), and any gate on "two producers for one question" (never specified
as a test). Those three gaps are the class.

## Hypotheses

**H7, parallel members touching the same files cause merge-interaction defects: partial.** Confirmed for
internal errors and false rejections: MIR057 on a valid pin after the C6 merge (binder TakeRetention vs the MIR
derivation that C1/C11 facts feed; `[int]` row 28, CO-R173, `journal.md:595`); the NextOf MIR062 introduced by
C2's merge (CO-R151, fixed `journal.md:512`); C2's defect-#12 pins turning SEM358 under C3's per-part narrowing
(`[int]` README.md:57 item 5); two non-identical `lendsFromBorrowLeaf` definitions from FIX-1 and C5 (row 18);
the A1 two-behavior export kept at the C11 merge and unified two merges later (rows 23, 27; CO-R143, CO-R145);
the C4b SummaryProduction ceiling (row 25 bisect). All but one arrived through clean auto-merges, so textual
conflict count (13/30) is the wrong measure. Refuted as a cause of the soundness class: every one of #16-#22 is
recorded as pre-existing on main by its review (`rev-c1-4-r1`: "same on base f928aa9ce"; `rev-c1-5-r1`:
"pre-existing on 64dd4ffab"; `rev-c3-2-r1` F2 "pre-existing on base").

**H10, the process costs more than the engineering: partial.** The measurable overhead is large: CO-INT 11.65 h
= 19.5 % of ended Muse writer hours and 9 generations; 46 MERGE-BASE journal mentions; 47 handoffs; 31 rotations
and 10 checkpoints; 3 wave runs over 1 h each carrying 466 known reds; one 1 h 20 m run redone; 7 429-limited
runs; 5 sessions and 4 mode switches; 67 Muse order files. But the biggest cost item, reviews (37 reports, 28
reviewer instances), is the engineering: all of #16-#22 and 26 of the 30 P1 headings came from Claude xhigh
reviewers, at least four of #1-#15 from writers probing their own area, and none in the records read from a test
layer. The ratio cannot be computed: Claude tokens are unrecorded
(D1.7). What the evidence supports is narrower: the overhead was dominated by quota-driven mode switches and
rotation churn (D2 rows 3-4), which the work did not require, and by a fix strategy (route-by-route) that made
the one hard member consume 6 rounds.

**H11, Std stand-ins and an unstable Std surface feed false requirements into the checker: refuted for
soundness, partial for load.** The census has 673 rows (555 open, 118 adjudicated); 10 name Std in their id,
owner or body, and exactly one is owned by the Std rewrite
(`residual/std-runtime-scope-spawn-contract-revisit`, owner "BORROW-CLOSEOUT-002 Std-rewrite note (Std.Runtime
Scope.Spawn contract)"). The spec's scope rule (`BORROW-CLOSEOUT-002.md:45-48`, BP-R267) carries Std-only causes
and fixes compiler roots; `journal.md` has no row carried under it besides the CO-R63 carve-out. C12's Std alarms
(78 -> 9: Kernel 45, Memory 9, Sync 6, Thread 3 at the baseline) were precision classes of the new verifier
(storage backing, opaque repr, raw-pointer carriers, scope start), fixed in the verifier with "no inference
defect named" (`members/c12.md:14-41` [c12]; `journal.md:535`). The two Std-shaped internal errors
(`bp-r193-thread-join-payload` MIR062 with its ThreadCaptureCleanup twin; the ThreadHandle MIR062) pass at
`96c4bcaea` and fail at `896a9d814`, so they are regressions of the C11 merge on Std-shaped programs, not Std
requirements (`[int]` README.md:57 item 4). None of #16-#22 involves Std code. What Std does cost is load: the
Std rebuild in every probe and golden set (Kernel.bki payload moves drove the wave-5 80 goldens, CO-R60; the
replay consumer "breaks on any Std edit", residual BORROW-REPLAY-VERSIONED-001). Not checked: SB8 adoption lists
and stand-ins in `lib/` (`decision-log.md:726`); no row or review in this sprint cites one.

## Confidence and gaps

- **Verified by script (read, counted):** the run hours (lower bounds), the session, rotation and handoff
  counts, the review verdicts and P1 counts, the merge rows and conflict files, the wave-run figures. P2/P3
  counts are approximate (heading-based). The runs.tsv hours omit the 8 killed runs and under-count two hung
  runs.
- **Read only:** every causal statement in D2 and D3 rests on the journal, the record and the reports as
  written; I did not re-execute any probe or bisect. "Pre-existing on main" for #16-#22 is the reviewers'
  statement, not mine.
- **Not measurable:** Claude tokens per agent, member or session; Muse tokens beyond the one measured session;
  coordinator time; the time writers spent waiting on builds (machine.ps1 slots) versus thinking.
- **Not checked:** whether the 50 `SplitAtMut` and 18 `GetDisjointMut` matrix files form the element-write cells
  (W5); the BA3 catch-all count on main today versus the audit's 249; SB8 stand-ins in `lib/`; whether the C12
  verifier sees the #16-#22 shape; the exact content of the 47 handoffs (only counted).
- **Next with more time:** diff `tools/borrow-matrix.ps1`'s dimension list against audit §6.1 to produce the
  exact missing-cell list; reconstruct per-member wall-clock from writer event timestamps in the journal; sample
  five Muse session logs with `musectx.py` to get a token figure per order size; read the two UNVERIFIED pushes'
  later verification evidence.
