# FRONT5 generation-1 baseline prices

12 October 2026 (Asia/Tbilisi). Candidate `6defc9613763848d1d4996180c9c58c2c37635ad`
changes only coordinate API visibility and member records from the Sprint 5 base.
The import/binder/HIR/retention mechanisms are unchanged. S5-R14 requests rotation
at this checkpoint before starting the complete import-layer implementation.

These are **N=1, parent-only indications on a shared machine**, not A/B deltas,
isolated savings or gate results. Each run used the existing heavy wrapper's
default two slots, `DOTNET_PROCESSOR_COUNT=2`, `MSBUILDDISABLENODEREUSE=1`, private
stores/keys and `scale -Sizes 50000 -Repeat 1 -OrdinaryBuilds -SkipRust`.
The second run additionally used `-ViaHost`. `phaseSplitExact=false`; phase
columns below are reported inclusive spans and must not be summed as an exact total.

| Route / program / scenario | Wall ms | Import prepare ms | Parse ms | Bind ms | HIR lower ms | HIR verify ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| CLI 50k edit | 34,293.2823 | 941.7293 | 296.7591 | 4,359.7478 | 444.7388 | 983.9042 |
| ViaHost 50k edit | 21,829.3298 | 22.6398 | 80.0120 | 1,669.6192 | 350.8691 | 628.5427 |
| CLI bsum private edit | 3,012.0467 | 848.5016 | 2.8623 | 322.0914 | 62.5497 | 154.7739 |
| ViaHost bsum private edit | 727.1909 | 38.5648 | 0.7845 | 60.4061 | 10.8180 | 20.5747 |

CLI labelled cold: 50k 36,864.4027 ms and bsum 7,477.3147 ms; these include
dependency compilation and are not a prepared-Std gate. ViaHost labelled cold
is a timed request after host warm-up with a physical cache hit and no binding/HIR;
it is not cold front-end acceptance evidence. ViaHost bsum unchanged is
182.3719 ms. Store/startup/host costs are part of the reported wall.

The original generator requested 50,000 lines; its fixture has 49,641 lines,
201 files, 199 feature modules and 2,620 declared functions. Retained 50k edit
counters: 4,216 Body demands, 1 bind, 4,215 replays; 1 file parsed; 1 function
lowered; 389 functions verified, including 388 transient. Retained bsum private
edit: 45 demands/45 binds, 82 functions lowered, 125 verified/72 transient.
These reproduce the priced conservative reuse remainders; they do not isolate
the cost of fine dependencies, HIR admission or touch recording.

Both runs completed successfully; the harness reported valid samples and passed
the fixture output/runtime checks. No new job-count, capacity, full-diagnostics,
pathology, numeric-work or heap-plateau proof is claimed. Generation 1 also ran
`grants` after its build with private stores: 39 sources, zero violations,
compliant after one grant pass; 20 Std packages prepared. The intermediate report
paths printed by grants are absent after pricing, so no persistent numeric-work
JSON is retained for this step and no new exact mirWork claim is made.

Raw evidence in the assigned worktree:

- `.buk/front5-g1/price-base-cli/{results.json,results.partial.json}` and
  `.buk/front5-g1/price-base-cli.log` (heavy slot released at 22:08:41 +04:00).
- `.buk/front5-g1/price-base-host/{results.json,results.partial.json}` and
  `.buk/front5-g1/price-base-host.log` (heavy slot released at 22:16:29 +04:00).
- `.buk/front5-g1/baseline-summary.json`: selected spans, counters and validity.
- Coordinate test TRX `.buk/test-results/a50723b439164c40a125a08eb9b7b422/`
  `k3nig_NULLPTRXDE_2026-10-12_22_02_28_net10.0.trx`, 1/1, no skips;
  `.buk/front5-g1/seam-trx-summary.json` confirms the executed BodyReplayTests row.

No compiler inputs changed during either run. The scale harness stopped its
hosts; a post-run native-process inventory found no FRONT5 compiler/host process.
No KILL approach has been attempted. All remaining rows in the completion matrix
remain open, except the coordinate seam and this baseline-only checkpoint.
