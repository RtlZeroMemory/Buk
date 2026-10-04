# HANDOFF BORROW-FIX-G4B2B5 (finisher 2, 2026-10-04)

Squashed on origin/main 5ae17dfc as one commit, pushed as `slice/borrow-fix-g4b2b5-land` (the coordinator pushes main).
Scratch `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch`; base compiler `F:\Buk-worktrees\coord-20261002\compiler-ba7db8da\bukc.exe`;
baseline for the final ladder `F:\Buk-worktrees\coord-20261002\snap-560cd93d\snapshot.json`.

Finisher 2 did: BA10 kept (match on an alias observed in place: MirLowering HirMatch + binder no longer retires a matched
alias; MIR032 gone); a view local's scope end is exempt only when its slot is not captured or retained
(BorrowAccesses.reborrowedViewOnly; z8 valid twin accepted, closure captures still SEM202); field-path whole-holder
reborrows via shared MirFacts.heldPlace (w02); SEM024 alias whole-assignment message; header counts of 12 fail cases +
getter-result-field (SEM351 -> SEM202); 24 new matrix cases + corpus mirrors; rr15b/rr15d marks (MIR061 -> false SEM202),
rr15b-pull-item mark removed; retentionTargetPlace takes its own-place function (rebase conflict with G2C3).

Evidence: focused classes 436/437 then FactProducerGate fixed (6/6); matrix g4b2b5/g4b2b4/g4b/g4br/small1/g2b3 ok 374 +
20 known-failure (before the F1 fix); ladder at 74ffe275: tests 5118/5118 (evidence voided by an edit during the run),
store 3 stale marks (fixed since); final ladder: see the report. Reviews: round 1 (3, blocked, fixed by lander 1 +
finisher 2), focused review `review-focused-finisher2.md` (F1 fixed). Backlog: `backlog-borrow-fix-g4b2b5.md`.
