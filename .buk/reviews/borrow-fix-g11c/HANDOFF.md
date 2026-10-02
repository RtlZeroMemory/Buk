# G11C / BORROW-FIX-G11C handoff (closed 2026-10-02)

Landed on main (on 00f81d0e). The writer's open MIR056 internal error was fixed by the finisher: after a carrier,
`MirLowering.lowerOperands` sequences the final operand too, so the carrier's transfer follows every operand that can
exit. Reviews: `review-a-rules.md`, `review-b-code.md`, `review-c-tests.md` (round 1, recorded from the writer's
summary), `review-d-rules-mir056.md` (the finisher's fix, clear). Backlog: `backlog-borrow-fix-g11c.md`.
Evidence: `F:\Buk-worktrees\borrow-fix-g11c-scratch\` (corpus3.log, smoke2.log, store1, snap-main00f, snap-after5).
