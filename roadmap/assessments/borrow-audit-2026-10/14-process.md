# 14. Process

Filled from W6 (bottlenecks, D3) and the plan's wave design. Binding for [BORROW-FOUNDATION-001](../../slices/BORROW-FOUNDATION-001.md);
the durable rules move into `development/orchestration.md`, `development/slice-review-policy.md` and
`development/agent-workflow.md` by CONTRACT C-5.

## 1. Principles

- **Design first per mechanism.** A NEW mechanism has a design note (at most 60 lines: invariant in one sentence,
  owning functions, data flow, inputs from other members, risks, kill plan, evidence plan), a ruling, and its
  contract and catalog rows before any writer touches checker code (CO-R155 generalized; the contract's §7
  checklist).
- **Reviewers get the spec.** Every review surface names the contract sections and catalog rows it checks; "spec
  alignment" means alignment with `compiler/borrow-contract.md`, not with the writer's design note; the reviewer
  probes against the lattice axes and runs BP-R233 sets, as the sprint's xhigh reviewers did, and reports with the
  summary-line format the Muse reviewer addendum fixed.
- **FIXED has one definition** (sprint spec §5): E-A and E-B green, the member's lattice slice green in both library
  modes with the `wrong-contract` judge, the seeded proof firing, MIR090 silent, BP-R233 sets rerun.
- **The second P1 of one class ends route fixes.** The member returns QUESTION with data; the architect re-designs
  (W6's first-ranked bottleneck: six rounds of widening lists before "not a name list" was ruled).
- **One writer per owner module per wave.** Members own disjoint files within each half of a wave (the sprint spec §4's file table; wave 2 runs as 2a and 2b); an edit
  across the line is a QUESTION; the integration writer merges in dependency order after each wave.
- **The architect decides ambiguities and journals them**; medium writers execute task cards with no design work;
  what a card does not say is a QUESTION with a recommendation, applied after about 20 minutes without a ruling
  when reversible (the CLOSEOUT-002 rule).

## 2. Wave size and cap

Cap 6 writers + 2 reviewers live (owner). Wave 1 three to four writers (CONTRACT, CATALOG, GENERATOR, GATES rules);
wave 2a three (VIEWED-STORAGE, VERIFIERS X-2/X-4/X-5) then wave 2b three (PROVENANCE, VERIFIERS X-1/X-3); wave 3 four to six (RESIDUALS one design at a time per owner
file, GATES splits); wave 4 two. Concurrency is sized to the quota's 5-hour window, not the quota to the sprint:
W6 measured four quota-driven mode switches and 31 rotations in 48 hours. Writers run at medium with fully specified
cards (CO-R155); reviewers at xhigh (CO-R2). A writer above about 200k context gets a fresh successor for a new
card (CO-R163); never rotate mid-card; verify before every push (two UNVERIFIED pushes happened at rotation gates).

## 3. Review policy and the recheck rule

Tiers by the policy: C for borrow semantics, verifiers, projection and `language/`; A for tests, roadmap,
assessments and proven measurement tools. Every member with a code change gets one member review at xhigh on the
member head before merge; rechecks are delta-scoped and resume the same reviewer; a rejection-only fix round with no
P1 and no mode disagreement merges at FIXED (CO-R58). Blocking on a P2 or P3 alone costs a round and a recheck
(eight of 25 blocks in CLOSEOUT-002 carried no P1): a `check`-style pre-review gate catches whitespace, pins and
records before the reviewer. The final review has three surfaces per wave that touches semantics (soundness against
the contract; verification and trust; evidence and harness).

## 4. Task cards versus the architect

A card carries: id, title, member, owner role, dependencies; files and functions; the invariant in provenance
form; the design or its note; acceptance cells (program, expected verdict, modes, library modes, twin); evidence
commands (the E-A/E-B/E-C sets by name plus the card's specifics); stop conditions; size, tier and surface. The
architect owns: invariant changes, new facts and `.bki` steps, precision-versus-soundness trades, the per-wave
floors of the gates, the merge order, the wave run and the golden re-capture, the rulings journal (one line per
ruling in a decisions summary, full text in the journal, grepped by id).

## 5. Evidence cadence

One wave run (`test -Affected`, shadow-assert) after each wave's merges, in a quiet window; goldens re-captured and
classified per wave (never carried: 466 known reds through three runs of 66-80 min was the audit's second-ranked
bottleneck); the ledger in both modes after every census step; the full matrix snapshot against the Stage-0 tree
at waves 2 and 4; the pre-check (full suite, snapshot, soak, parity, re-triage, harness-test) once before the final
review; S3 once; `land -Rebase`. The harness figures used for planning are the measured ones (full suite 37-38 min
at S3; a loaded `test -Affected` 66-80 min; matrix sample 4-5 min; parity 40 min; soak 22 min).

## 6. What this removes from CLOSEOUT-002's process

Route-by-route fixes past the second P1; the deferred golden re-capture; mid-card rotations and limit changes;
parallel edits of one owner file (`MirSummaryScheduler.fs`, `MirRelationInference.fs`, `BorrowIssue.fs` had
conflicts in 2-3 merge rows each and five interaction defects arrived through clean auto-merges); blocking on P3s;
member heavy runs cut by CO-R5 are restored as E-B (the member's lattice slice and matrix sample before FIXED,
since the audit found the integrated full run caught zero wrong code); Claude token accounting per member (the
coordinator records `get_usage` before and after each batch, since CLOSEOUT-002's tokens could not be apportioned).
