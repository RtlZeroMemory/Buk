# BORROW-FIX-G3 (G3a) backlog

- Closure sibling of the SEM170 fallthrough fix: `let f: func(take h: Handle) = |take h| { };` is still infrastructure HIR046; share one fallthrough helper between function and closure completion (BodyBinding ~2420). Report: review-a-rules.md F1
- Uncovered shapes the walk closes (now MIR055, wrong code on base): union wrapping Box[T], Box[T] of a tuple holding H2, Shared[Box[T]], source-free library Wrap[T] (Box and Shared), fixed-array payload; probes in F:\Buk-worktrees\borrow-fix-g3-scratch\rev-a\r1, r5 and rev-c\p5. Add as known-failure MIR055 cases. Reports: review-a-rules.md F2, review-c-tests.md F2
- Generic `@cleanup` owner (`G[U]`) in Box[T]/Shared[T]: MIR055 unless something else specializes its Close (an unrelated `use g = G[i32]` makes it compile); needs cleanup specialization demand for implicit discharges (MIR materialization) or the BF-G3 ruling; add a known-failure case and the control (rev-b\p1\c, p1\g, p3\l). Report: review-b-code.md F1
- `dischargeLosesObligation` re-derives the cleanup edge relation; move it beside MirFacts.requiresCleanup over OwnershipObligations.cleanupShape (opaque `representation :: storedMembers`, inline opaque, erased/callable arms) so the backend shares it. Report: review-b-code.md F2
- `None -> false` for a type known only through the boundary catalog (application/constructor templates) while `isMustDrop` reads boundaryDefinition; walk boundaryDefinition instead. Report: review-b-code.md F3
- The WC-09 known-failure cases' expected IDs (SEM166/SEM165) are a guess; under BF-G3 option (3) they become the bound diagnostic at the call. Report: review-c-tests.md F3
- Box[Box[T]] and fixed arrays never reach the walk's nested arms (SEM150, SEM166/SEM217 first). Report: review-c-tests.md F4
- Remaining G3 findings for G3b: IE-35 and FR-27 (with-update transfer: multi-field aggregate retirement), IE-13 and non-generic IE-37 (MIR disposition of owned temporaries). See HANDOFF.md.
