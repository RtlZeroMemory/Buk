# BORROW-FIX-G3B4 backlog (non-blocking review findings)

- (b) F3: the last rebuild SEM118 text names exact-cleanup owners but also fires for a non-cleanup ViewStruct/Opaque owner that ownerProduct refuses; give it a cause-specific message. review-b.md
- (b) F4 / (a) F3: no case for a rebuild inside the owner's own @cleanup body (allowRootCleanup admits it). review-b.md
- (b) size: the WithUpdateExpression(Take) arm in BodyBinding grew by about 80 lines (not an allowlisted function); move the rebuild admission into a helper when BodyBinding is split. review-b.md
- (a) F1: a generic rebuild with a may-panic non-Copy replacement instantiated with a MustDrop T is MIR055 (base SEM118); same class as IE-12 (base reaches MIR055 without with-update, p3e); fix with BF-G3. Marked known-failure case g3b4/fr27-generic-may-panic-mustdrop. review-a.md
- (a) F3 (e): SEM202 for a closure/span reading the source covers the whole function (location quality). review-a.md
- (c) F4: retirement of a replaced List is not observable at runtime beyond the storage-balance exit check (mainCRTStartup exit 102 on unbalanced system storage, per review a). review-c.md
- (c) F5: `}func Make` on one line in w03-keep-field-closes-once.buk and its twin. review-c.md
- G8: a with-update binding form for non-Copy replacements (HIR rejects a storage-owner temporary as a match subject, so replacements from the first non-Copy one on run after the destructure: reading the source there is SEM118, a transfer followed by an exit there is SEM173). Coordinator ruling 2026-10-03.
- fr27-loop-carried-update: loop-carried with-update is SEM123 by the general loop-retire rule (the base rejects the carrier form in a loop too); G8 or a loop-retire slice. HANDOFF.md
