# G2a hand-off 3 (2026-10-01, finisher 2; stopped on a permission denial)

Done by finisher 2 (branch commit after cd7ab072):
- Ruling 1: `lib/Std.Thread/src/thread.buk` `Spawn` states `[backed_by(result, work)]`. Std `.bki`
  section compare (`bki-f2base/bki` vs `bki-f3c5/bki`, compiler copy `f3-bukc-c5`): NO differing
  section in any Std package (Std.Runtime unchanged).
- Ruling 3: the 8 IE-17 matrix cases carry `known-failure: internal-error MIR062` marks routed to G5
  (generic Std application result facts not completed when inference reads them). Not fixed.
- Corpus headers: `relations/` subset run (`f3-rel-corpus.log`): 26 failures, 15 fixed by headers
  (12 duplicate SEM202 at one position: both diagnostics pinned with positions; cb-b02/cb-q4 pinned
  SEM351 with a comment; cl-g1 header directive `today:` reworded). NOT yet rerun.
- BLOCKED: 11 corpus files cannot pass (the corpus has no known-failure form) and have marked matrix
  twins: run/relations/{subview-of-span-of-spans, shared-get-inferred-relation,
  shared-get-stated-relation, g2a-bl-i10a-subview-span-of-spans, g2a-bl-ri06-direct-shared,
  g2a-bl-i13-field-of-elem-asspan, g2a-cb-q3-closure-change-mutspan-return-valid,
  g2a-cb-e02-exclusive-closure-reborrow-valid}.buk and fail/relations/{retained-field-narrowed-keeps-retained-loan,
  subview-of-span-of-spans-keeps-loan, g2a-sg-i01d-shared-get-inferred-twin}.buk. Moving them out of
  the worktree (`mv` to scratch) was DENIED by the permission system ("Irreversible Local
  Destruction"). Needs a coordinator/owner decision: drop them from the slice (someone with permission
  removes them) or another form.
- Remaining after that: rerun relations subset, then steps 4-5 below unchanged.

# G2a / BORROW-FIX-G2A hand-off 2 (2026-10-01, finisher 1 -> finisher 2)

Worktree `F:\Buk-worktrees\borrow-fix-g2a`, local branch head = the commit carrying this file, pushed
to the remote branch `slice/borrow-fix-g2a-r2` (the old remote `slice/borrow-fix-g2a` is untouched).
Base origin/main `2e06e46e`. The build is green (`buk.ps1 build`, incl. tests; `format` applied).
Nothing reviewed. No corpus / smoke / ArchitectureGate / full matrix store run on the final build yet.

Scratch: `F:\Buk-worktrees\borrow-fix-g2a-scratch\` (`s2e06\base-bukc\bukc.exe` = base compiler;
`s2e06\base-run\report.md` = base run of the 86 prep cases; `s2e06\base-snap-g2a\` = base snapshot of
`tests/borrow-matrix/g2a`; shared base snapshot `F:\Buk-worktrees\coord-20261001\snap-2e06e46e\snapshot.json`).
My runs are the `f2-*` folders. LESSON: the matrix uses the worktree's bukc directly: never rebuild while a
gated run is queued or running (my `f2-g2a-run1` was tainted that way); pass `-Bukc <copy>` for long runs.

## Done in this round (all in the branch)

1. SEM356 blocker, coordinator option (a), `MirRelationInference.fs`: new `callableOnly` (CallableTypes
   but not StringView/RelationTypes/AllocationBackedTypes). (i) `factsCore`: a callable-only value WITH an
   origin (an input or part of one) carries no facts; closure literals still carry captures
   (`closureFacts`). (ii) `localFacts` drops a written callable-only parameter's entry fact. (iii) end of
   `inferFrom`: a callable-only result with no facts gives `Some []` (states no fact, as before RR-10),
   because an inferred `Owned result` does not refine a slot that states none. Std.Kernel builds again.
   Parameter ORIGINS are kept (removing them changed Std.Thread `Spawn`, see open item 1).
2. BA11 gap probes: `return take f`, `Wrap(take f)` into a struct, `Map` with a view-capturing closure:
   all three are correctly rejected (SEM202) on BOTH base and candidate (the caller's transfer reading
   keeps the loan). No soundness gap found; kept as regression cases
   `tests/borrow-matrix/g2a/ba11-*.buk` and `tests/corpus/fail/relations/g2a-{take-callable-forwarded,
   take-callable-into-struct,map-closure-captures-view}.buk` (positions set from candidate output).
3. `BorrowRecovery.fs`: IE-19 (`evaluated` peeler: a MutableSpanSlice operand reached through
   pass/transfer/checked predecessor that is a compiler-known view is the same borrow) - fixes bl-i22,
   r3-nested-exclusive-subslice x2. FR-14 (`recoverLoadedLocal`: an explicit `Some _, _ -> ()` arm for a
   visited-cycle revisit; `None, _` keeps recording) - fixes bl-ri02, r3-narrow-var-in-loop.
   Callback-store arm (`recoverCallbackStores`): R3's `callerView` ported; otherwise `setRule
   BorrowedResultEscape` at the mutation point (SEM351), never a bare MIR061.
4. WC-15 regressions fixed in inference: `inPlaceSources` (a view-struct input as an in-place source
   stands for its view fields; forwarding the whole would trip "MIR061 forwarded relation cannot weaken
   its source loan", wc15-n03 pair); Change-write flows only for places whose type can carry
   (`change self.Value.Poisoned`); `localRead` derives whole and in-place facts through the read
   (`joinedMode value`), like `joinedOrigin` (fixes "MIR062 overlapping exclusive results lack Disjoint" in
   Std.Sync Mutex.Lock / RwLock.ReadLock / WriteLock).
5. MIR027 on bl-i24 and r3-retained-var-returned-by-field x2: now ok (nothing to route).
6. Routed with `known-failure` marks: bl-i13 FR-25 (SEM124 comes from the binder, PlaceBinding.fs:322,
   not BorrowIssue -> G5); cb-e02/cb-q3/cb-b02/cb-q4 (SEM351 in the closure body's own store of one
   Change capture into another: exact closure retention, G2a backlog; base was SEM351 too);
   cl-g1-closure-scalar-field-valid (NEW false rejection vs base: type-gated capture flows publish a
   retention of `data` into `stats`; exact closure retention, backlog) - its corpus twin was rewritten to
   test the type gate with a struct holding no view (still accepted). IE-40 (g1c) marks re-worded:
   closure failure cannot state a relation to captures, not local-value inference -> coordinator.
7. `compiler/borrow-solver.md`: "Local aliases in inference" rewritten as "Local values in inference (G2a)".

## Matrix state (g2a, 97 cases; f2 runs on the near-final build)

ok 83, known-failure 6, internal 8. The 8 internals were ALSO internal on base (IE-17 shapes, MIR062):
bl-i10a, r3-subview-of-span-of-spans(+keeps-loan), r3-retained-field-narrowed-keeps-retained-loan
(fn "not produced"), bl-ri06, r3-shared-get-inferred/stated-relation, sg-i01d. Diagnosis of
r3-subview-of-span-of-spans: the return is a CALL (`first[1..]`, a generic Std application) whose
contract has no result facts, so `callFacts` returns None (`undescribedIndependent` false for a Span);
locals 19-22/34 are origin-incomplete because `joinedOrigin` has no MirSpanGetChecked / MirViewRead arm.
The shared-get ones (`owner.Get()` on Shared) are probably the same call-reading shape. Decide: fix
(the callee is a template application; reading it needs its completed EL1 contract) or mark them
known-failure "IE-17 remainder: generic application result facts (G5)".

## Open, in order

1. Std `.bki` compare (scripts: `f2-bki-hash.sh`, R3's `bki-extract.py` / `bki-sections.py` in
   `F:\Buk-worktrees\relation-ice-001-scratch\`; base = `bki-f2base\bki`, last candidate = `bki-f2c4\bki`):
   ONLY Std.Thread differs: `Spawn[T,E](func take work, in storage): ThreadSpawn[T,E]` loses
   `backed|o|p0` (BackedBy(result, work)). Must be restored or justified (a public Std relation; likely
   the callable-only rule (iii) or (i) on a compiler-generated retained-callback-start body:
   `MirRetainedCallbackStart(_, work)` is read through `sourceFacts`; debug which). Re-run the compare after.
2. The 8 IE-17 internals above.
3. Corpus: set every g2a corpus header from candidate output after checking each is correct (matrix
   headers are hypotheses; `expect-error` is an exact multiset with positions; README tests/corpus).
   Run `test -Filter "FullyQualifiedName~CorpusTests&DisplayName~relations/"` first.
4. Ladder on the final build: whole corpus (background, with the reviews); smoke set incl. all
   writer-note additions; ArchitectureGate; `borrow-matrix.ps1 run -Path tests/borrow-matrix` (0 stale
   marks); format; after snapshot (scope of snap-2e06e46e) + `compare`, classify every difference
   (newly accepted listed + justified; cl-g1 is a known new false rejection).
5. One review round (three foreground buk-reviewer agents), blocking fixes, land per the writer notes
   (squash; `git push origin HEAD:main` alone; never force). Commit message must list: option (a)
   (public semantics: a callable-only input's environment is not a result source; BA11 queued), the
   BA11 probes (no gap found), routed items (FR-25 -> G5, IE-40 -> coordinator, G10R2 generic/source-free
   closure probes MIR061 scratch backing / MIR019 -> G10B/G5), the cl-g1 precision loss, changed Std
   relations. Update only the G2a row of the Execution status table and G2a findings' rows.

## Backlog (to `.buk/reviews/borrow-fix-g2a/backlog-borrow-fix-g2a.md` at review time)

- Exact closure retention (cl-g1 false rejection; cb-e02/q3/b02/q4 SEM351).
- BA11 (after the round): interface slots reading Take callable inputs as transfers; the three ba11-*
  probes are correct today through the caller's transfer reading.
- G10R2 generic/source-free closure probes (`F:\Buk-worktrees\borrow-fix-g10r2-scratch\review-rules-sol\
  probes3\generic-closure-*.buk`, `sf-closure-*`): MIR061 scratch backing / MIR019 -> G10B / G5.
