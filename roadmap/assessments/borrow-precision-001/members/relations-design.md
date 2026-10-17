# RELATIONS design note

**Owners.** T4.1: the slot reading at the conformance (`MirSummaryScheduler.refinementViolations`,
`refinesContract`, `MirContracts.invalidConformanceTarget`) and the slot completion in
`DeclarationCompletion`; `BodylessReading.read` (BoundaryRelations) already maps a lone Take
transfer to `BackedBy`. A generic or Self-typed slot (`From[T]`) is never read, so the reading
must be evaluated at the instantiated slot, by the P6 and verifier conformance checks and by every
caller through the slot, with one function so that source-free callers agree. FN2: a new
`BoundaryRelation` case (Buk.Base), a `.bki` atom kind with a cohort advance (Projection),
inference in `MirRelationInference.payloadObservation` (MirViewReplace split from MirViewRead)
with an entry-lineage proof, caller issue of the prior payload's loans only, identical-atom
refinement. RELATION-ANY-SOURCE-002: the opaque reading in the classifier, one RE5 validator in
`BodylessReading`, one `sourceLends` predicate, overlap folding in `RelationDescriptor.create`,
and the ra02b route: `MirFlowVerification.verifyFunction` keeps the one MIR006 owner (BP-R93);
the located diagnostic is produced before it, never a second MIR006 check.

**Data flow.** Slot descriptor (binder) -> MIR interface method relations -> P6 refinement and the
verifier -> caller application (`BorrowCalls`) -> `.bki` projection. Each reading change is made
once in Buk.Base so source and source-free consumers read the same function.

**Contracts from other members.** PLACES edits field-store loans (BorrowIssue); FN2's caller issue
touches the call relations. I send a QUESTION before editing a shared function in BorrowIssue,
BorrowForwarding or Relations. JOINS (T4.3) owns boundary joins; FN2 joins no summaries.

**Risks.** (1) Admitting a member's `BackedBy` to a slot that generic callers read as independent
is unsound: admission and caller reading must be the same function. (2) FN2 lineage: fail closed on
any unknown rebinding. (3) The cohort advance touches projection compatibility tests. (4) The
opaque reading failed twice before (BorrowRepresented withdrawn); keep representation paths at the
opaque root.

**KILL plan.** If BA11 needs relaxed `refines` shape rules, stop T4.1 and record the
counter-program. If FN2's lineage proof fails in two approaches, stop with data; SEM202 stays
(C16, sound). Two failed opaque approaches stop RA-1.

**Evidence plan.** Corpus run/fail pairs per flip and twin; `.bki`-only native cases in
BorrowRelationNativeTests; raw descriptor tests in BorrowRelationTests; hostile descriptor tests;
matrix sample with BP-R38 moves; native and oracle runs; both verification modes.
