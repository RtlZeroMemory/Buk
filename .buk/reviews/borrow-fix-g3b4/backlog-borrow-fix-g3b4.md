# BORROW-FIX-G3B4 backlog (non-blocking review findings)

- (b) F3: the last rebuild SEM118 text names exact-cleanup owners but also fires for a non-cleanup ViewStruct/Opaque owner that ownerProduct refuses; give it a cause-specific message. review-b.md
- (b) F4 / (a) F3: no case for a rebuild inside the owner's own @cleanup body (allowRootCleanup admits it). review-b.md
- (b) size: the WithUpdateExpression(Take) arm in BodyBinding grew by about 80 lines (not an allowlisted function); move the rebuild admission into a helper when BodyBinding is split. review-b.md
- (a) F1: RESOLVED after the rebase onto G3C: with `requires T: MustDrop` the generic may-panic rebuild is SEM170 (as the concrete twin); mark removed. review-a.md, review-d.md
- (d) F1 residue: under `requires T: MustDrop`, `let d = take t with {...}; return d;` is SEM166 (`return take t with` accepts); check whether that rejection is intended. review-d.md
- (d) F3: store p03 (`return take (match b {...})`, 71) and p06d (`take match` choosing between two calls, 162) as further MustDrop `take match` regressions; p18 is stored (generic-take-match-result). review-d.md
- (d) F4 [pre-existing, fix round]: MIR032 internal error when a MustDrop field of a Look parameter is a match-arm result (`return take match f { true => b.H, false => b.H, }`), binder admits, MIR catches; same on main. Probes scratch\rev-d-src\p17_1.buk, p17_2.buk. review-d.md
- (d) lens: record the with-update source-order ruling in the decision log. review-d.md
- (a) F3 (e): SEM202 for a closure/span reading the source covers the whole function (location quality). review-a.md
- (c) F4: retirement of a replaced List is not observable at runtime beyond the storage-balance exit check (mainCRTStartup exit 102 on unbalanced system storage, per review a). review-c.md
- (c) F5: `}func Make` on one line in w03-keep-field-closes-once.buk and its twin. review-c.md
- G8: a with-update binding form for non-Copy replacements (HIR rejects a storage-owner temporary as a match subject, so replacements from the first non-Copy one on run after the destructure: reading the source there is SEM118, a transfer followed by an exit there is SEM173). Coordinator ruling 2026-10-03.
- fr27-loop-carried-update: loop-carried with-update is SEM123 by the general loop-retire rule (the base rejects the carrier form in a loop too); G8 or a loop-retire slice. HANDOFF.md
