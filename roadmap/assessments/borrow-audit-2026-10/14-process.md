# 14. Process

Filled from W6 (bottlenecks, D3) and the plan's serial design (FOUNDATION-9, owner-decided 2026-10-26; amended
with BORROW-FINISH-PLAN-001). Binding for [BORROW-FOUNDATION-001](../../slices/BORROW-FOUNDATION-001.md);
the durable rules move into `development/orchestration.md`, `development/slice-review-policy.md` and
`development/agent-workflow.md` by CONTRACT C-5.

## 1. Principles

- **Serial, batched landings.** One writer lands one bounded-context batch at a time (one commit per card,
  one review and one S3 per batch; core Ls and Stage-0 merges solo; sprint spec §4) before the next starts;
  Stage 0 lands once from its integration branch. The only parallelism kept: a reviewer-run
  on the previous landed batch, and background measurement runs at full machine power.
- **Design first per mechanism.** A NEW mechanism has a design note (at most 60 lines: invariant in one sentence,
  owning functions, data flow, inputs from other members, risks, kill plan, evidence plan), a ruling, and its
  contract and catalog rows before any writer touches checker code (CO-R155 generalized; the contract's §7
  checklist).
- **Reviewers get the spec.** Every review surface names the contract sections and catalog rows it checks; "spec
  alignment" means alignment with `compiler/borrow-contract.md`, not with the writer's design note; the reviewer
  probes against the lattice axes and runs BP-R233 sets, as the sprint's xhigh reviewers did, and reports with the
  summary-line format the Muse reviewer addendum fixed.
- **FIXED has one definition** (sprint spec §5): E-A and E-B green, the card's lattice slice green in both library
  modes with the `wrong-contract` judge, the seeded proof firing, MIR090 silent, BP-R233 sets rerun. Only a P1
  blocks FIXED (§3).
- **The second P1 of one class ends route fixes.** The member returns QUESTION with data; the architect re-designs
  (W6's first-ranked bottleneck: six rounds of widening lists before "not a name list" was ruled).
- **One writer holds the owner files, in card order.** The sprint spec §4 names each step's file sequence; an
  edit outside the card's named files is a QUESTION.
- **The architect decides ambiguities and journals them**; the writer-run executes the task card with no design
  work; what a card does not say is a QUESTION with a recommendation. A QUESTION blocks the serial chain until
  ruled; there is no timed auto-apply.

## 2. Runs, briefs and rotation

One fresh writer-run per batch (batches are sized by the sprint budget; ~200k-400k context guide, CO-R163);
never rotate mid-batch; rotate only between batches (the repo rule is about 650k, OR3); verify before every push (two
UNVERIFIED pushes happened at rotation gates). One binding brief per role plus the batch's task cards, nothing else —
W6 measured 31 rotations, 47 handoffs and four limit changes in CLOSEOUT-002, each re-reading oversized
briefs. Core cards (K-1, V-1..V-3, X-2, X-1) get the strongest available writer or the architect writes them;
other cards run fully specified (CO-R155). Reviewers at the highest effort (CO-R2) until GENERATOR lands.
Never switch execution mode mid-sprint; size the queue to the quota window instead of hitting it (four
quota-driven mode switches in CLOSEOUT-002). Costs are counted in writer-runs, reviewer-runs and compute
minutes (sprint spec §10), never in calendar units.

## 3. Review policy and the recheck rule

Tiers by the policy: C for borrow semantics, verifiers, projection and `language/`; A for tests, roadmap,
assessments and proven measurement tools. Every batch with a code change gets one review at the highest effort
on the batch head before landing (each card's cells reviewed per commit inside it); rechecks are delta-scoped and resume the same reviewer-run. **Blocking: a P1
(wrong code, internal error, mode disagreement) blocks; P2 and P3 land with the batch and open a follow-up
card** (eight of 25 blocks in CLOSEOUT-002 carried no P1; CO-R58's rejection-only rule generalized). The
`check` hygiene pre-gate (whitespace, pins, records) is green before any reviewer sees a batch. Stage 0, T and
the final qualification get three surfaces (soundness against the contract; verification and trust; evidence
and harness).

## 4. Task cards versus the architect

A card carries: id, title, member, owner role, dependencies; files and functions; the invariant in provenance
form; the design or its note; acceptance cells (program, expected verdict, modes, library modes, twin); evidence
commands (the E-A/E-B/E-C sets by name plus the card's specifics); stop conditions; size, tier and surface. The
architect owns: invariant changes, new facts and `.bki` steps, precision-versus-soundness trades, the
per-checkpoint floors of the gates, the serial order, the checkpoint runs and the golden re-capture, the
rulings journal (one line per ruling in a decisions summary, full text in the journal, grepped by id).

## 5. Evidence cadence

Per card: E-A. Per batch: E-B, review, `validate`, `land -Rebase` — one S3 per landing (≈37-38
compute-minutes at full power), never queued behind another member of this sprint. This is the grouping's
whole point: an S card's fixed landing cost used to exceed its writing cost many times over. At each §4 checkpoint: `test -Affected`
(Production; shadow-assert at S3 only), goldens re-captured and classified by `buk.ps1 goldens` in the same
checkpoint (never carried: 466 known reds through three runs of 66-80 min was the audit's second-ranked
bottleneck); the ledger in both modes after every census step; the full matrix snapshot against the Stage-0
tree at S4-close and S10; the full pre-check (full suite, snapshot, soak, parity, re-triage, harness-test)
only at the S0 and T freezes. The harness figures used for planning are the measured ones (full suite 37-38
compute-minutes at S3; matrix sample 4-5; parity 40; soak 22). No run of this sprint uses an external
processor cap.

## 6. What this removes from CLOSEOUT-002's process

Route-by-route fixes past the second P1; the deferred golden re-capture; mid-card rotations and limit changes;
parallel edits of one owner file (`MirSummaryScheduler.fs`, `MirRelationInference.fs`, `BorrowIssue.fs` had
conflicts in 2-3 merge rows each and five interaction defects arrived through clean auto-merges); blocking on
P3s; the integration branch and its writer (19.5% of writer time in CLOSEOUT-002); member heavy runs cut by
CO-R5 are restored as E-B (the card's lattice slice and matrix sample before FIXED, since the audit found the
integrated full run caught zero wrong code); per-batch run records replace per-member token accounting (the
coordinator records writer-runs and reviewer-runs per batch and per card inside it, since CLOSEOUT-002's tokens could not be apportioned).
