# BORROW-FIX-G3B2 backlog

- Split to G3b-3: statement-scoped reclaim (s06, v05, st01-st07) and IE-35/FR-27 with-update multi-field retirement (HANDOFF.md).
- The residual-cleanup admission in BodyBinding.patternTemporaryProblem mirrors MirLowering's `remaining`/`cleanupCases` conditions by hand (exact cleanup, case field types); one shared fact owner would keep them from diverging. (implementer)
- A union cannot declare @cleanup (SYN043); md13's file name predates that finding, its header says so. (implementer)
