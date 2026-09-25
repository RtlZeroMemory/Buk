# Claude handoff: final async design candidate

Worktree: `F:\Buk-worktrees\async-thread-freeze-001`

Branch: `slice/async-thread-freeze-001`

Read CONTEXT.md and AGENTS.md, then review the complete branch diff against
origin/main. The owner stopped Codex's publication reviews and asked Claude to
re-review. Nothing from this branch has landed on origin/main.

Start with `std/runtime-machinery.md` (the detailed final candidate),
`roadmap/async-threading-machinery-proposal-plan.md` (ordered implementation and
qualification gates), and `roadmap/async-threading-machinery-review-notes.md`
(F01–F10 dispositions and three observations saved when reviews were stopped).
Check the reconciled language, Std/Foundation, MIR/projection and slice specs,
not only the new machinery document. Resolve those three observations first.

Compared with the prior Claude repair draft, Codex removed wrapping KEYVER,
readiness-tick and signal-epoch correctness dependencies; added real native
event retirement; chose one operation metadata gate and pre-reserved cancel
rights; corrected IOCP success publication; made io_uring use one explicitly
provisioned pump; and reconciled typed root reservation, lossless Select,
reusable Scope slots, service outcomes, clocks and public admission errors.

Verify correctness and completeness independently. In particular, trace ownership
through cross-object gates, cancellation during every submission phase, late
Defer, queued/terminal reclamation, cohort reuse and Direct-start behavior.
Check public signature consistency and that source-free facts preserve the same
proofs. Repair remaining gaps at their unique owner; keep one production route.

This is accepted target architecture under the owner's delegation, not an
implementation claim. A0 must still check in final protocol models, weak-memory
litmus and mutation tests before dependent production implementation. Native
Windows/Linux/Darwin evidence remains exact-target/provider work. Do not advance
capability states or manufacture review/evidence receipts. Report remaining
material decisions and whether the repaired candidate is ready to land.
