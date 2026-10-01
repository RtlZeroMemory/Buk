# G2a hand-off 5 (2026-10-02, finisher 4; stopped at the token budget after the review round)

Branch `slice/borrow-fix-g2a`, rebased onto origin/main 03a74854 (G4B2D; clean). The commit carrying this file
is pushed as the NEW remote branch `slice/borrow-fix-g2a-r4`. Not landed. Scratch: `F:\Buk-worktrees\borrow-fix-g2a-scratch\f5-*`.
Compiler copies: candidate `f5-cand3-bukc` (= head before this hand-off, 7547f1f5), base of 03a74854 `f5-base03a7-bukc`
(built in the scratch worktree `base-8f81-src`, now detached at 03a74854).

## The 16 smoke failures: all fixed (smoke + ArchitectureGate 1369/1369 on 7547f1f5, `f5-smoke2.log`)
1. MIR062 "not produced" x13 (SemanticExplanation x11, MirBorrow x2): `MirRelationInference.extendSource` grew
   in-place source paths without end (`dest.Saved.Saved...`), so the local-fact loop hit its pass limit.
   Fix: new `namedPath` (a path stops at the first name a DEFINED type lacks; undefined types keep the rest, as
   publicPath). Side effect: Std.Sync `Once.GetOrInit` relation p0/["Ready"] (a bogus path) -> p0 whole (wider,
   reviewer (a) confirmed). The SemanticExplanation closure shapes then exposed G2a's capture-flow semantics:
   5 closure-store shapes admitted with backed_by(destination, borrowed) (base MIR061), 7 read-only ones publish
   an upper-bound retention; tests updated with old-outcome comments (coordinator conditions (1),(3),(4)).
2. FactProducerGate: explicit arms (BorrowRecovery top-level `calleeFree`/`callerView`; MirRelationInference
   `deferredCaptures`, `operandOrigin`/`OperandOrigin`, `BorrowForms.passing`/`passingMode`, explicit
   instruction/terminator/DerivedView arms); allowlist removed changed, changesArgument, elementRoot,
   hasCanonicalDisjointOperation, unresolved; shrunk mutable 4->1, storageView 2->1.
3. BorrowRelationNative: `inPlaceSources.leaves` keeps a view struct without carrying fields as one source
   (1213 rejected again as on base). The `Hidden(change holder)` case (1216) is now reducible (ExclusiveBorrow of
   p0; base MIR062): test rewritten with a comment; caller probe rejected (condition (2) met).
4. NativeIoCopy S03 closure case SEM351 -> SEM356 (coordinator accepted; reviewer (a) confirmed).
New cases: corpus run/fail relations g2a-change-param-own-field-roundtrip*, g2a-callback-store-*-caller(-valid),
g2a-hidden-change-result-loan; matrix g2a/smoke-*, g2a/caller-* (9 cases ok on cand3, `f5-new-run`).
Std .bki compare (base03a7 vs cand3, `bki-f5b03` vs `bki-f5c3`): only Std.Sync Once.GetOrInit relation (above).

## Review round (done; reports `review-f5-{a-rules,b-code,c-tests}.md`): a BLOCKED, b clear, c BLOCKED
Blocking, NOT fixed yet:
- B1 (c F1) regression: `tests/corpus/{run,fail}/memory-safety/generic-callable-result-wrapper.buk` ->
  internal MIR062 function#193 (also on f4-cand2 and f5-cand1, so it predates finisher 4; callable-only path or
  the generic application read). Probe `f6-gw2/gw.buk`. Add matrix twins.
- B2 (a F2 = c F2) regression: closure capturing a view-struct parameter by copy -> internal MIR061 "forwarded
  relation cannot weaken its source loan" (`closureFacts` publishes the captured view struct whole; fix: expand
  through `inPlaceSources` like in-place sources). Probes rev-a-opus55\pk17n, rev-c-opus/p1..p3 rr10l/rr10n.
- B3 (a F1) pre-existing wrong code in WC-15: in-place sources are projected by a callee boundary path
  (extendSource via joinedCallOrigins.boundaryOrigins and projectFacts/callFacts). Repro rev-a-opus55\pk22n,
  probes q22 q23 q26 s02 s03 (exit 7 on base and cand). Fix: carry in-place sources unprojected.
Major (should do): c F3 caller false-rejection cases as known-failure + list in commit (condition (3));
c F4 corpus twins for rr10e/rr10f(+valid)/rr10g/ie17-*; c F5 FR-14 loop rejected neighbours (rev-c-opus/p5).

## Ladder state
`f5-ladder.sh` (background, gated) was running at hand-off: smoke done (green); corpus `f5-corpus.log` (in
progress; already shows generic-callable-result-wrapper failing), then base snapshot `f5-snap-base03a7`, after
snapshot `f5-snap-after` (cand3), store run `f5-store`. All on 7547f1f5 compilers; rerun corpus/smoke/store and
the after snapshot + compare against `f5-snap-base03a7` after fixing B1-B3.

## Remaining steps
Fix B1-B3 (+ cases), majors above; build; relations corpus subset; whole corpus; smoke set (all additions);
ArchitectureGate; store run 0 stale; format; after snapshot + compare vs f5-snap-base03a7, classify; no second
review round per brief unless the coordinator says otherwise (blocking fixes only); land (squash, rebase, push
main alone, push branch fast-forward or new name); update only the G2a row of the Execution status table.

# G2a hand-off 4 (2026-10-02, finisher 3; stopped at the token budget on a red smoke set)

Branch: local `slice/borrow-fix-g2a`, pushed as the NEW remote branch `slice/borrow-fix-g2a-r3`
(rebased onto origin/main `8f8132d5` (G11B), so `-r2` could not take it as a fast-forward; `-r2` is
untouched at 56165476). Not landed, not reviewed. Scratch: `F:\Buk-worktrees\borrow-fix-g2a-scratch\f4-*`.

Done:
- The 11 corpus files rewritten IN PLACE into passing neighbours (first line names the marked
  matrix twin; all 11 twins exist and carry `known-failure`). `relations/` corpus subset: 158/162 on
  the pre-rebase build, then the 4 remaining fixed (2 rewrites adjusted, duplicate SEM202 pinned on 2);
  not rerun after (headers only).
- Rebased onto 8f8132d5 (clean; G11B's BorrowRecovery/BorrowForwarding NamesPlace change is orthogonal).
- Base compiler of 8f8132d5: worktree `F:\Buk-worktrees\borrow-fix-g2a-scratch\base-8f81-src` (built;
  bukc under `src/Buk.Compiler/bin/Release/net10.0/win-x64`). Base snapshot of the shared scope:
  `f4-snap-base8f81\snapshot.json`.
- NEW FIX (commit "structured child start"): RR-10 made callable-holding types relation-carrying, so a
  trusted `ThreadScope.Spawn` application (`MirStructuredChildStart`, result `ScopedSpawn[E]`) had no fact
  arm -> MIR062 "inference failed" on every scope spawn (13 stored cases: g1a rr12, g1c wc17/wc18,
  backlog f14/fx01/fx02, rr09a/b). `factsComposite`/`sourceFactsComposite` now read it like
  `MirRetainedCallbackStart` (only `work`). Base verdicts restored (fx01/fx02/rr09a/rr09b are accepted
  wrong code on base too; not G2a's).
- After snapshot `f4-snap-after2` + compare `f4-compare2.txt` (74 differ): all g2a/listed probes
  internal or wrong-code -> correct; newly accepted from rejected: ri02 x2 (FR-14),
  r3-exclusive-after-lock-and-double-store, r3-exclusive-after-lock-relock-while-live,
  r3-exclusive-var-narrowed-in-place, r3-narrow-var-in-loop (R3 valid controls; need reviewer (a));
  lost acceptance cl-g1 (known); SEM351->SEM202 on 3 still-rejected cases; t1 LNK006 path noise.
  No (c) left in the matrix scope.
- Store run `f4-store` (tests/borrow-matrix, cand2 copy): 1537 = ok 1408 / unsupported 58 /
  known-failure 71 / 0 internal / 0 wrong / 0 stale. Format clean.

BLOCKING (smoke set + ArchitectureGate, `f4-smoke.log`: 16 failed / 1353 passed; NOT run before on
this branch, so these predate this finisher):
1. `SemanticExplanationTests.returned borrow does not authorize a separate parameter store` x11 and
   `MirBorrowTests.callback return expressions preserve stored parameter origins` x2: "MIR062 relation
   contract of function was not produced" (lost acceptance). Minimal: `f4-p8\w1.buk`:
   `func Save(change destination: Holder, borrowed: Span[u8]): Span[u8] { var local = Holder { Saved:
   borrowed, Count: 0 }; local.Saved = destination.Saved; destination = local; return borrowed; }`.
   Passes with a `usize` result (`f4-p7\v2`) or without `destination = local` (`v1`), so the result
   contract plus the destination retention fails (likely `RelationDescriptor.create` on the combined
   atoms in `MirSummaryScheduler.inferContract`, or result inference None; a Change parameter whose
   in-place sources include its own entry). Base 8f8132d5 accepts it.
2. `FactProducerGateTests`: new catch-alls BorrowRecovery `calleeFree`, `callerView`;
   MirRelationInference `closureFacts` (1), `closureFlows` (3): make the arms explicit; remove the
   now-unused allowlist entries `changed` (2) and `changesArgument` (1).
3. `BorrowRelationNativeTests.boundary return loans import into MIR NLL`: "irreducible view summary
   was admitted".
4. `NativeIoCopyTests.S03 Writer retention rejection agrees through published capsules`: expects SEM351,
   gets SEM356 (probably the callable-only option (a)).

Remaining after the fixes: rebuild; rerun smoke+ArchitectureGate; whole corpus (never run on the final
build); re-snapshot + compare vs `f4-snap-base8f81` if inference changed; one review round; land.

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
