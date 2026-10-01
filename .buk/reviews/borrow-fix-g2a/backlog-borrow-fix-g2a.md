# G2a backlog (non-blocking; one line each)

- Exact closure retention: `cl-g1-closure-scalar-field-valid` is a new fail-closed false rejection (type-gated capture flows publish a retention of `data` into `stats`); `cb-e02`, `cb-q3`, `cb-b02`, `cb-q4` stay SEM351 in the closure body's own store of one Change capture into another (base was SEM351 too). Source: HANDOFF.md.
- IE-17 remainder (8 matrix cases, internal MIR062 on base too): the result of a generic Std application (span range index, `Shared.Get`) has no completed result facts when inference reads it (`callFacts` returns None). Routed to G5. Cases: bl-i10a, r3-subview-of-span-of-spans(+keeps-loan), r3-retained-field-narrowed-keeps-retained-loan, bl-ri06, r3-shared-get-inferred/stated-relation, sg-i01d. Source: HANDOFF.md.
- FR-25 (bl-i13): SEM124 comes from the binder (PlaceBinding.fs), not BorrowIssue; routed to G5. Source: HANDOFF.md.
- IE-40 (g1c marks): closure failure cannot state a relation to captures; not local-value inference; to the coordinator. Source: HANDOFF.md.
- BA11 (after the round): interface slots reading Take callable inputs as transfers; the three ba11-* probes are correctly rejected today through the caller's transfer reading. Source: HANDOFF.md.
- Duplicate SEM202 at one position (a named loan and an anonymous one on the same place) in the WC-15 / RR-10 / cl-g4 fail cases; correct verdict, noisy report. Source: f3-rel-corpus.log.
- namedPath is a third type-path walker beside boundaryType/publicPath; unify with a stop policy. Source: review-f5-b-code.md F1.
- operandOrigin is not the single owner: `origin` and DerivedView repeat its arms. Source: review-f5-b-code.md F2.
- Exact closure retention: capture flows publish upper-bound retentions (7 SemanticExplanation shapes; caller false rejections rev-c-opus/p1/caller-*). Source: review-f5-b-code.md F3, review-f5-c-tests.md F3.
- storedValues/storeCounts/wholeStores computed three times. Source: review-f5-b-code.md F4.
- Deferred store into a Change parameter case (rev-b-opus-probes/p11). Source: review-f5-b-code.md.
- `return arr[0].A` on a local array of view structs: MIR062 on base and cand (FR-25/G5). Source: review-f5-a-rules.md F3.
- Pin Hidden exactly; hidden-valid neighbour; rr10i/rr10k respellings; -neighbour names for rewritten files; exclusive WC-15 case through inference. Source: review-f5-c-tests.md F6.
- Generic getter returning its callable parameter's result (`Get[T](x: T, f: func(x: T): Span[u8])`): internal MIR062 on base and cand; matrix known-failure g2a/generic-callable-get-span-valid; to G5. Source: review-f6-a-rules.md F1.
- `return GetB(h).X;` on a view-struct getter result: false SEM351 on base and cand. Source: review-f6-a-rules.md F2.
- In-place sources are recognised by a function-wide membership test (inPlaceSource), so a whole-store source equal to one also stays unnarrowed (wider, RE1); tagging origins as in-place would be exact. Source: finisher 5 (B3 design).
- G10R2 generic/source-free closure probes (`F:\Buk-worktrees\borrow-fix-g10r2-scratch\review-rules-sol\probes3\generic-closure-*.buk`, `sf-closure-*`): MIR061 scratch backing / MIR019, to G10B / G5. Source: HANDOFF.md.
