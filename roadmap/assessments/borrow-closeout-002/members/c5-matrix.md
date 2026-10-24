# BORROW-CLOSEOUT-002 member C5: completion matrix

Member C5 (callable environment facts; design `../designs/c5-callable-env-facts.md`, coordinator rulings
CO-R9 and CO-R36). Writers C5-1 and C5-2. Branch `slice/borrow-closeout-002-c5-fix-001` from `f0049194f` on base
`8e75e18f4` (MERGE-BASE of the integration at `f5961acdb`); the fix round of review rev-c5-1 r1 (CO-R49) is
the mergeable unit. Item (b) WIP is parked on `slice/borrow-closeout-002-c5-001` (`6ff927473`). CO-INT applies
the census rows below.

| Row / item | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| (a) local: rev-exits-bpr256 r1 F2 z10, z10b, z11 (BP-R256 exits record) | closed: accepted, runs 42 (oracle); write-while-live twins SEM202 | `BorrowCalls.closureEnvironmentCaptures` (new, one owner), read by `BorrowCalls.valueBoundaryAt` (the environment argument of a call through a callable; replaces `borrowedCapturePlaces`) and `BorrowForwarding.storesBorrowedResult` (a stored or passed call result) | `tests/corpus/run/borrow-closeout-c5/env-backing-*.buk` (9), `tests/corpus/fail/borrow-closeout-c5/env-backing-*.buk` (12) | see (a) local below |
| (a) unknown origin (helper invoking a Look callable parameter) | REPAIR: closed, precise (CO-R49 step 3, the single issue path): a callable retained where the target cannot hold it, with a known creation, keeps its captures (`RetainedDependencies.EnvironmentCaptures`, each loan under its capture mode); an unknown creation keeps the callable's own loans, frame environment included (CO-R36) | callee side unchanged (`BorrowForwarding.storesBorrowedResult`: `backed_by(l, f)` stated or inferred); caller side `BorrowIssue.contractKeeps` (EnvironmentCaptures), issue loop `issueStoredLoansWith` without the frame environment loan; `BorrowForwarding.rejectEscapingStores` checks each capture (`accessEscapes`) | run `tests/corpus/run/borrow-closeout-c5/env-backing-helper-{retains-invocation,pass-through-export,pass-through-parameter,pass-through-stated,stated-retention,inline-literal}.buk` (restored from the interim fail pins); write twins `tests/corpus/fail/borrow-closeout-c5/env-backing-helper-{write-while-live,pass-through-write-while-live}.buk` SEM202 again; `CallableEnvironmentTests` (both paths: Main-local list and helper Fill into a Change parameter, twins SEM202/SEM351) | probes (.buk/rev/all-f1.log vs all-final.log): b04, e01, h03, p11-main-valid accepted, 42 native and oracle; e03, h02, h05, h06, h07, h15, i06, p11-main-write SEM351 -> SEM202; no previously rejected unsound probe accepted; g01/g02 SEM202 |
| soundness/callable-stated-environment-retention-not-carried (CO-R41 interim) | closed fail-closed: refused (SEM311 at the type, BKI223 at import) until (b) | `SignatureBinding` retention rule; `Projection.relationSignatureMismatch` (callable types) | `tests/corpus/fail/borrow-closeout-c5/env-retention-*.buk` (4) | before: oracle exit 7 on integration 395fa68b9; after: SEM311; focused 1027/1027 under shadow-assert (`.buk/test-results/b0e1031d83a34ac8b414366713660287/`); BKI223 path has no forged-bundle test yet |
| rev-c5-1 F2 (by-reference capture storage escape) | REPAIR: closed | `BorrowForwarding.storesBorrowedResult`, its storage arm (`storageEscapes`): a by-reference access to an owner's storage borrows that storage | `tests/corpus/fail/borrow-closeout-c5/fix-capture-storage-{direct,helper-let,helper-inline,generic,struct}.buk` | before: a01/a03/a04 native and oracle 0xC0000005; after: SEM351 |
| soundness/look-owner-storage-view-escape-through-call (rev-c5-1 F4, main defect; NEW census row, owner BORROW-CLOSEOUT-002 C5) | REPAIR: closed for the store exit (same arm as F2). The return exit of the same invariant (rev-c5-1 r2 F2, defect #14: r11, r17, r18, r19 native and oracle 0xC0000005 on main and here) is FIX-1-2's, which shares the predicate `BorrowCalls.lendsFromBorrowLeaf` (CO-R92) | as F2 | `tests/corpus/fail/borrow-closeout-c5/look-owner-storage-view-{direct,generic,struct,helper,heap-owner-call}.buk`; run twin `tests/corpus/run/borrow-closeout-c5/look-owner-storage-view-same-frame.buk` (42 native and oracle) | before (main `8e75e18f4` and f0049194f): a02 accepted, native and oracle 0xC0000005; after: SEM351. The existing rows soundness/look-indexed-element-* (BP-R248, BP-R253) cover Copy elements of an array, not a borrow-capable owner passed by Look and viewed; this is a new class |
| soundness/closure-capture-store-not-applied-at-invocation (defect #11, CO-R70, CO-R92; NEW census row, owner BORROW-CLOSEOUT-002 C5) | REPAIR: closed, precise (step 3 + CO-R92): a closure invoked or handed to a call that may invoke it stores through its captured tokens at the caller; the token's referent keeps each by-reference capture's storage (InputStorage, under the capture's authority) | `BorrowIssue.writeTokenRetentions`: targets are captured tokens and the tokens a captured aggregate holds (`heldInput`, rev-c5-1 r2 F1 q01); `storageModes` adds InputStorage per by-reference owner capture. `BorrowForwarding.unretained` (`creatorStorage`): a view of an owner captured by value (`copy c`) stored between captures is no creator place and escapes (F1 q10/q13); a copied borrow leaf is admitted (decision CENV2) | `tests/corpus/fail/borrow-closeout-c5/closure-token-store-*.buk` (10, including held-token-aggregate, copied-owner, copied-owner-main-block); run twins `tests/corpus/run/borrow-closeout-c5/closure-token-store-{span-capture,held-token-aggregate-outliving,copied-span,copied-owner-read-only}.buk` | before (main and 7f9e7123f): q01, q10, q13 native and oracle 3 (expected 42); after: SEM351; twins v01, v10, v10b 42 native and oracle (.buk/rev/V-v1.log); earlier: closure-local-store-only and c4-helper-invoked native and oracle 3 on main, now SEM351 |
| rev-c5-1 r2 F3 (valid field getters regressed by the F2 arm) | REPAIR: closed for r01/r02; r03 named limit | `BorrowCalls.projectedResultBorrowSources` returns each source path; `BorrowCalls.lendsFromBorrowLeaf` (one predicate): a relation lending from a span or view inside the owner is no storage access (`BorrowForwarding.storesBorrowedResult`). r03 (`FirstOf(x)` returning `x[0]`) has the contract of `View2(x)` (no element path in contracts): fail-closed limit, decision CENV2 (gate-4 exception, soundness reproduction `View2(arr)`); an element path in contracts is a NEW mechanism (relation encoding) | run `tests/corpus/run/borrow-closeout-c5/result-{view-struct-field-getter,plain-struct-span-field-getter}.buk`; limit `tests/corpus/fail/borrow-closeout-c5/result-element-getter-limit.buk` | r01, r02: SEM351 at 7f9e7123f, now 42 native and oracle (as on main); r03: SEM351 (main 42) (.buk/rev/R-f1.log) |
| CO-R92 carried over-rejections (fail-closed, no wrong code) | carried | q15 (a span parameter stored through a captured token in a helper: SEM351 here and on base `8e75e18f4`) and q28 (the same with the token held in a captured aggregate: SEM351, rev-c5-1 r3); v04 (a closure storing a view of its captured aggregate's own array part through the token that aggregate holds, aggregate outliving the list: SEM351, the body refuses a view of a capture stored into that same capture's token) | fail pins `tests/corpus/fail/borrow-closeout-c5/closure-token-store-aggregate-own-part{,-main-block}.buk` (the unsound forms s01, s03) | .buk/rev/S-1.log, .buk/rev/all-f1.log |
| (b) `backed_by(self, x)` on `func change` (backlog/FR-05) | open (CO-R56: in this sprint, after step 3; WIP parked) | | | |
| (c) `backed_by(result\|failure, self)` on `func take` (backlog/FR-06) | open | | | |
| (d) FR1 failure facts on callable types (backlog/IE-40) | open | | | |

## (a) local: callable-value backing at creation

- Invariant: a callable value's environment is backed by the union of what its captures hold. A Look or
  Change capture contributes its place. A by-value borrow leaf (span or view) contributes its own backing.
  Any other by-value capture is owned storage that only the environment backs. Such an environment, or a
  callable whose creating literal is not known, keeps naming the callable value (unchanged behaviour).
- Known creation (CO-R36): the literal itself, or an immutable (`let`) local whose single initializer chain
  reaches a literal. A `var` callable is never resolved, even one that is never reassigned (named precision
  limit; z10 written with `var f` stays SEM351). Neither is a callable read from a field, nor a callable
  passed by `change`.
- Before (base binary): z10 `SEM351 @ 11:91`, z10b `SEM351` (frame environment), z11 `SEM351 @ 12:77`,
  under the same probe text as the pins.
- After, with an oracle build (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`) for each run case:
  - Run 42: z10, z10b, z11, the copied callable local, the captured local view, the by-value view in Main,
    and the CO-R36 companions (reassigned var, change-passed callable, overwritten field callable).
  - SEM202 twins (write while the result lives): z10, z10b, z11, main-view, reassigned var (second
    closure's source), change-passed callable, overwritten field callable.
  - SEM351 twins: local view escape, Look-captured local array, copied array (`[copy arr, copy s]`),
    copied view struct with an owned field, and a reassigned callable.
- Corpus (all cases) under `BUK_VERIFY=shadow-assert`: 5975/5975 passed
  (`.buk/test-results/1ab66651462e4a119ee854f54c1ab23c/k3nig_NULLPTRXDE_2026-10-23_16_36_37_net10.0.trx`). The harness
  issued no evidence stamp because documents (this matrix, `language/callables.md`, the decision log) were edited
  during the run. No compiler or test input changed.
- Language and records: `language/callables.md` "Borrowed callable results" (environment-backed results), decision CENV1.

## Fix round (rev-c5-1 r1, CO-R49, CO-R70)

- F2 and F4 share one invariant: a by-reference access to an owner's storage (a Look or Change argument, or a
  by-reference capture) borrows that storage, not only what the owner holds. A borrow leaf's own slot is never
  what a result points into. A Look parameter's storage is not retained into a Change parameter, so
  `l.AddReserved(View2(x))` in a helper is SEM351, as `x.AsSpan()` and a scalar array already were.
- F1 and F3: `EnvironmentPlace` replaced a callable's loans with shared guard loans on its capture places. That
  dropped the loans the captures carry (F1) and the exclusivity of Change captures (F3). It is removed. A
  callable retained through a helper keeps its own loans (CO-R36: "never simply dropped").
- Defect #11: a closure that stores through a captured token is checked at each invocation through
  `writeTokenRetentions`. That retention named only the loans each capture carries, never a by-reference
  capture's own storage. Until the invocation retains that storage (step 3), the combination is refused.
- F6: the importer's relation/signature check (BKI223) also runs over each selected capsule's private
  declarations (`SourceFreeDependencies`).
- Forged bundle: an end-to-end forged callable relation is refused earlier by BKI201, because the relation is
  part of the callable type's structural key, so BKI223 is defence in depth. The test checks the importer
  predicate on decoded contracts (public types in three modes, and a capsule's private callable type), plus
  an end-to-end control of the unforged bundle:
  `ProjectionHostileTests.an imported callable type stating retention into its environment is refused`.
- F7: `language/callables.md` and CENV1 state what ships. The named limits are a `var` callable, a field, a
  `change` pass, a callable captured by another closure, a returned result, and the helper route. A by-value
  non-leaf capture keeps the callable value as the backing.
- F7 (k12): a local annotation with a closure-literal initializer reports SEM299, not SEM311. The
  binder needs the expected callable type before it reads the annotation's relations. This fails closed and is
  pinned by `env-retention-inline-annotation-write-while-live.buk`.
- F8: `declaredImmutable` now reads the CFG declarations (`BorrowOriginFacts.ImmutableLocals`) instead of
  rescanning blocks. `rejectStoreWhen` was removed together with `environmentEscape`.
- REPAIR versus NEW: F1-F8 and #11 (rejection) are REPAIR. Step 3 (single issue path), (b), (c) and (d) are NEW
  (BP-R221).
