# Review G3a (b) code
Reviewer: claude-opus-5-5/buk-reviewer (agent a4cce9b16749ab381). Candidate da3e1721 on 00f81d0e. Verdict: clear (code surface); Fantomas check clean; FactProducerGate checked statically (gated run queued past its timeout).
Probes: F:\Buk-worktrees\borrow-fix-g3-scratch\rev-b\p1..p3.

- F1 [major, non-blocking] A generic `@cleanup` owner `G[U]` in Box[T]/Shared[T] is MIR055 (p1/c, p1/g) unless an unrelated `use g = G[i32]` specializes its Close (p3/l accepted): exactCleanupOwners and the backend's cleanup targets share the "cleanup functions present in MIR" source, and nothing demands the specialization for an implicit discharge. Base most likely skipped Close silently; candidate fails closed. Fix the comment and BF-G3 text; owner: specialization demand or GENERIC-PANIC-EDGE-001.
- F2 [minor] `dischargeLosesObligation` re-derives the cleanup edge relation instead of walking OwnershipObligations.cleanupShape (diverges on opaque members and erased/callable arms); move it to MirFacts.
- F3 [minor] `None -> false` for types only in the boundary catalog, while isMustDrop reads boundaryDefinition; fail-open in principle, not reached by probes.
- Checked: new `| _ ->` is over MirTypeKind (not a guarded union), conservative; walker ~31 lines; BodyBinding fallthrough decision correct; Option[H2] SEM166, [H2;1] SEM217, Box[Box[T]] SEM150, List[T] SEM105.
