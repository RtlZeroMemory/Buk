# 00. Orientation (Phase 0)

Written 2026-10-25 by the Fable 5.1 lead auditor (Claude Desktop Code session on `F:/Buk`), after reading the
repository rules, the CLOSEOUT-002 spec, the coordinator handoff of 2026-10-25, `decisions-summary.md`
(CO-R1..CO-R176), the BORROW-AUDIT-001 summary, the Final Borrow Checker plan §2-§3, the solver design's module map,
the integration record's merge rows and wave-8 block, the C1 unification design, the C12 verifier design and the
rev-c1-5 report (#20-#22). Audit prompt: `fable-audit-prompt.md` in this directory.

## Identities

| Item | Value |
| --- | --- |
| Plan slice | `BORROW-FINISH-PLAN-001`, worktree `F:/Buk-worktrees/borrow-finish-plan-001`, branch `slice/borrow-finish-plan-001`, base origin/main `3cf422e1c` (started 2026-10-25) |
| Integration head | `c02c84907`, `slice/borrow-closeout-002-integration-001` (30 merges; none of #17-#22's fixes) |
| C1 head | `11692067a` (#10, #16-#22 fixed; two open rows: `repair/local-callee-access-in-relation-phase`, `repair/viewed-storage-one-owner`) |
| C12 head | `53972e580` (MirResultOrigins, MIR090; step 1 green, unseeded fire on #15; 9 Std shadow alarms untriaged) |
| C78 head | `23701a3e0` (phase 3 stage A WIP, UNBUILT; accepts u-z1 wrong code mid-flight: never merge as is) |
| Audit worktrees (detached, read-only tracked files, built by me) | `F:/Buk-worktrees/audit-int` = `c02c84907`; `F:/Buk-worktrees/audit-c1` = `11692067a`; the plan worktree doubles as main `3cf422e1c` |

## What I understand so far

1. **The checker.** MIR-side borrow checking in `src/Buk.Mir/` (Borrow* modules, `MirRelationInference`,
   `MirSummaryScheduler` P4-P6, the verifiers), with HIR-side ownership and take-retention facts in
   `src/Buk.Semantics/`. Boundary facts: SharedBorrow, ExclusiveBorrow, BackedBy (backing vs transfer), Owned,
   PriorBackedBy (FN2), retention into Change inputs (BA8), Disjoint/GenerationBound, FR1 failure relations, B2 take
   retention, access summaries. Callers read unstated slots by a caller default (EL1, CONFREF1-U on the C2 branch).
2. **The state.** The plan's nine exit gates are all `open` (qualify record). CLOSEOUT-002 found 22 accepted-wrong-code
   defects in about 48 hours of reviews; 18 by the 06:45 handoff, #19-#22 after. The last seven (#16-#22) are one class:
   MirRelationInference's element scanner answered "which storage does this view or token view" with a narrower model
   than BorrowIssue.valueViews. The scanner is at fsproj slot 27, BorrowIssue at 28, so today they cannot share code;
   the C1 design `c1-viewed-storage-unify.md` proposes `BorrowViewedStorage.fs` before slot 27. CO-R176 made that
   in-sprint.
3. **The repeated structural finding.** BORROW-AUDIT-001 (26 Sept) named "facts have several producers that disagree"
   as problem 1 and planned BORROW-OWNERS-* (one producer per fact) as story 2. The module map in
   `compiler/borrow-solver.md` still lists as *deferred* "MirRelationInference and MirFlowVerification using
   BorrowPlaces instead of their own place walks". So the one-owner goal reached the Borrow* split but stopped at the
   inference/verification boundary. Hypothesis H1 looks confirmed in outline; W3 must measure it. (Corrected after
   W2: the deferral's stated reason, fsproj order, is stale on main; `BorrowPlaces` precedes `MirRelationInference`
   and is already called there; the real obstacle is `BorrowIssue` compiling after `MirRelationInference`.)
4. **Testing.** Corpus pins, a generated matrix (`tools/borrow-matrix.ps1`; the S3 sample), BP-R233 probe-set reruns,
   a heap-only runtime oracle, C10b's stack oracle (`poisonDeadFrames`), shadow-assert, the census ledger, goldens and
   the new MIR090 verifier (C12). Every one of #16-#22 was found by an xhigh reviewer writing adversarial probes, not by
   a test layer. W5 and W4 must say why.
5. **Process cost.** 37 review reports in two days; 10 CO-INT generations, 8 C1 generations, 9 C11 generations;
   rotations at 200-500k; the wave-8 full run 1 h 6 m with 580 reds, 113 new, all bisected by hand; a 466-golden
   re-capture pending; two FactProducerGate ratchets. W6 measures.

## Open questions I carry into Phase 1
- Is `MirOperation.valueClassification` (MirModel.fs:1530, read at 14 sites in 9 files) complete enough to seed a
  declarative operation catalog, and what do the per-analysis match arms add beyond it? (W7)
- How many borrow questions have two or more producers today, after CLOSEOUT-002's shared predicates
  (`callerDefaultSource`, `callWrites`, `constructedParts`)? (W3)
- Can MIR090 (C12) be the gate that makes the #16-#22 class detectable without a reviewer? It covers result and
  retention sinks; does it see an element write into a returned local array? (W5, W4)
- Did any defect class recur after its "one owner" fix (convergence)? (W4)
- Where is time really going: reviews, merges, rotations, or the harness? (W6)

## Work split (Phase 1, seven Fable subagents at high effort, concurrent)
W1 semantics (A1-A5), W2 architecture (B1, B3), W3 fact ownership (B2), W4 defects (B4, C2 + `defects.csv`),
W5 testing (C1, C3), W6 process (D1-D3), W7 operation catalog (E1 seed). Briefs: `findings/_brief-common.md` plus
each agent's charter. Outputs: `findings/w<n>-*.md`.

## Probing arrangement (my reading of §1 "Executing probes" and §4 "own detached worktree")
Seven concurrent `dotnet build`s would thrash the one shared machine (machine.ps1 serializes four light slots) and
cost about an hour of wall clock each. I build three compilers once, in the background, through machine.ps1 with
private caches: the plan worktree (main), `audit-int` and `audit-c1`. Subagents never build or test; they compile
probe programs with the built `bukc-host.exe` through `probes/probe.ps1` (per-agent tags, caches and packages
under `<worktree>/.buk/audit/`, affinity 0xFFF0, BelowNormal), natively and with the poison-quarantine oracle in
the probe's build environment, and record program, command and exit codes. Member and review worktrees stay
read-only, exactly as §1 requires.

## Opus budget plan (§1 Budget; all-models weekly at 83%, stop at 98%)
Reserve the §6.4 docs reviewer first (Opus buk-reviewer, xhigh, one surface: about 3-4%). The remaining ~11% goes
to the Phase 3 re-check in this order, two reviewers at a time with `get_usage` between batches: O1 semantics and
O3 diagnosis (an error there propagates into every task card), then O2 architecture, then O4 executability. Each is
scoped to named documents with a probe cap. Fallback, fixed now: a surface the budget cannot cover runs on a Fable
reviewer at high effort and is recorded as a deviation in `20-reconciliation.md`. The delta recheck runs only if
the budget allows.

## Two constraints for §5's decision
- The integration head `c02c84907` carries none of the #17-#22 fixes (they are on `11692067a`). Any "land the
  integration as a stabilization step" option must either merge C1 first or state that main keeps #17-#22.
- `F:/Buk` is not a writable place; the plan worktree is the only one I edit.

## Decision: where the draft normative spec lives (tier and budget)
`tools/harness-state.ps1:959` classifies `^language/|^std/` as tier C and every other lowercase `.md` outside the
named `development/` policies as tier A (`:985`); `compiler/*.md`, `roadmap/**`, `development/decision-log.md` and
`CONTEXT.md` are A. A tier-C docs slice would need three Opus reviewers at xhigh (about 10% of the shared weekly
limit, which stands at 83%). So this slice writes the draft checker contract as `compiler/borrow-contract.md`
(the audit prompt §6.2 allows `compiler/` for the checker contract), the catalogs beside it, and the proposed
decision rows in the decision log, and does NOT edit `language/*.md`. The `language/` changes the contract implies
are the sprint's first docs task, reviewed at tier C when it lands. Compilers for probing: main and integration
built by reuse at 10:38-10:42, C1 built at 10:4x (`probes/build-*.done`).
