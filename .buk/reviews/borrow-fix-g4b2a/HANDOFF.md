# HANDOFF: G4B2A / BORROW-FIX-G4B2A (closed by the finisher)

Item 1 (the WC-13 rest) landed with this slice; see the "G4B2A" row of the Execution status table in
roadmap/slices/BORROW-FIX-ROUND-001.md, the reviews (review-a-rules.md, review-b-code.md, review-c-tests.md) and
backlog-borrow-fix-g4b2a.md in this directory.

Items 2-5 moved to G4B2C (coordinator, 2026-10-01). The first writer's notes on them, still valid:
- s9 `Keep(Holder { Span: h.Span })`: MirPass(Take, MirProduct[Span: MirField(load h, Span)]) issues no loan; options: issue the
  held-token reborrow for recovered in-place token reads (G4B2B), or TokenReach treats a Take pass (or, for a Change-parameter
  holder, any escape) of an aggregate that reads a held write token in place as SEM202. Probes: F:\Buk-worktrees\borrow-fix-g4b2a-scratch\s9v\.
- g4br/y1: BorrowTokenReach.writeUse classifies any pass of a write-token value as TokenUse.Write; a Take or Change pass of a token
  should be both a Write and an Escape use (HirTokenReach twin too).
- Item 4 (`x.Span = c.Span; W(c.Span); W(x.Span);`): issue issueHeldTokenReborrow for a MirStoreField whose value lendsHeldWriteToken
  and whose root is not a Look parameter (carrier RetainedInto {local; field path}); keep g9 rr01e/f/h valid.
- Item 3 F-B (`t.Other = t.Span` into the same Change parameter): a place store into a LentHolder local of a lent or carried value is
  an escape use (SEM202) in TokenReach.solve.
- New for G4B2C: tests/borrow-matrix/g4b2a/i2 (an explicit `arr.IntoIter()` local dropped before the view is read; base parity).
