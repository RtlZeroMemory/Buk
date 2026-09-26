# MEMORY-SAFETY-001: borrow and ownership soundness umbrella

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, MIR lowering, boundary relations, ownership semantics) |
| Depends on | none (VIEW-SELF-COPY-001 landed) |
| Unblocks | RELATION-SOURCE-001 and the rest of lane C (SCOPE-EXIT-LOAN-001 next); `Std.IO.Buffered` growth, span writes and split helpers; BYTES-001 |
| Decisions | MS1 (umbrella, drop rule and round cap; its "first and alone" order was superseded by SQ2, and the slice ran in wave 3 in parallel with other lanes), MS2 (lent-argument sequencing); MS-C1, MS-VW1 and MS-EC1 (decided under the owner's delegation, 2026-09-26); the owner rulings of 2026-09-25: OG1 (general rule), OD1 and OC4 (sequencing), OD2 (view writes), OD2a (B) with OD2b (exclusive referent authority of directly held write tokens), OD3 (interface result relations), OC3 (callable result contracts), OC8 (LineReader growth target), OD9 (wave order); P1, DG1, VS1–VS6 |
| Profile | stdlib-core |
| Status | landed (items 1–9 and 11); item 10, VIEW-WRITE-001, dropped (MS3) |

## Goal

Buk's borrow and ownership guarantees hold for every shape listed below. No
wrong code, no dangling view, no internal compiler error and no false rejection.
One worker closes the whole set as one slice, with one S3 run and one landing.

## Why now

The borrow and ownership core has three wrong-code defects (items 1, 3 and 4),
six internal-error or false-rejection defects (items 2, 5, 6, 7, 8 and 9), one
missing capability that Std needs (item 10, safe element writes) and one
unsound reading of incomplete callable result contracts (item 11, added by the
owner's amendment 7 of 25 September 2026). Wave 2
(25 September 2026) found all of them except item 6. VIEW-SELF-COPY-001's
reviews found most of them, and STDIN-001 and CAPSULE-PRIVATE-DISPATCH-001
found the rest. FLAGSHIP-001 filed item 6 on 24 September. Several share owners: the loan
solver, MIR argument sequencing and boundary relation contracts. Fixing them as
separate slices would reopen the same files ten times, and one fix could hide
another's defect (VS4 showed this). The owner directed on 25 September 2026
that they land together (decision MS1). MS1 first scheduled the slice alone; the
owner then re-enabled parallel waves (SQ2), and it ran in wave 3 in parallel
with other lanes.

## Work items

Each item keeps its own spec, which stays the detailed owner of that item's
problem, regression and acceptance. Those specs say "Umbrella:
MEMORY-SAFETY-001 (item N); lands only as part of it", and they are no longer
separate lane items. The milestones are commit groups in this order. Run the
focused tests after each group.

| Milestone | Item | Spec | Defect class |
| --- | --- | --- | --- |
| M1 loan lifetime across loops | 1 | [LOOP-LOAN-KILL-001](LOOP-LOAN-KILL-001.md) | wrong code: a loan killed on the backedge |
| M1 | 2 | [LOOP-CATCH-LOAN-001](LOOP-CATCH-LOAN-001.md) | false SEM202: a `catch`/`attempt` join keeps a dead loan (same solver area) |
| M2 escape | 3 | [LOCAL-ESCAPE-001](LOCAL-ESCAPE-001.md) | wrong code: a returned view of a local dangles |
| M3 sequencing | 4 | [SEQUENCED-LEND-001](SEQUENCED-LEND-001.md) | wrong code: a dangling view through Copy sequencing (design decided by MS2) |
| M4 temporaries and forwarding | 5 | [LENT-TEMPORARY-001](LENT-TEMPORARY-001.md) | MIR061/HIR058 internal errors on computed lent arguments |
| M4 | 6 | [FOR-FIELD-FORWARD-001](FOR-FIELD-FORWARD-001.md) | MIR061 internal error forwarding a loop item's field |
| M5 boundary relation contracts | 7 | [SPLIT-RELATION-001](SPLIT-RELATION-001.md) | HIR022 on returning a `SplitAtMut` half |
| M5 | 8 | [IFACE-BORROW-RESULT-001](IFACE-BORROW-RESULT-001.md) | HIR022 on an interface method whose result borrows |
| M5 | 11 | [CALLABLE-BORROW-CONTRACT-001](CALLABLE-BORROW-CONTRACT-001.md) | callable result contracts: the SharedBorrow fallback loses exclusive authority, and the indirect-call ABI is not separated from the result contract (OC3) |
| M6 owner replacement | 9 | [OWNER-REPLACE-001](OWNER-REPLACE-001.md) | SEM203/SEM149 false rejections and a MIR032 internal error |
| M7 element writes through views | 10 | [VIEW-WRITE-001](VIEW-WRITE-001.md) | no safe write through `MutView`/`MutableSpan` elements |

Order rationale:
- M1 comes before M4 because a lent temporary is sound only once loop loans
  are.
- M2 and M3 settle what may back a returned view before M4 and M5 extend who
  may lend. Item 11 sits in M5 because it is a boundary relation contract, like
  items 7 and 8, and its erased-slot cases use item 8's slot facts.
- M6 and M7 are the ownership-mutation features that Std needs (LineReader
  growth, span writes). They come last, on a sound loan core.

## Scope

- Everything in the eleven constituent specs' Scope sections. Each fix goes to
  its owner, and each regression is the first test and must fail before the
  fix.
- **The owner's general rule (OG1).** No parallel compiler paths, special-case
  Std intrinsics, hidden ownership workarounds or weakened verifiers. A gap in
  an owner is repaired in that owner.
- SEQUENCED-LEND-001 implements the MS2 rule as ratified and amended by OD1:
  the relation-driven passing owner decides lending during argument
  sequencing, no hidden snapshot backs a returned borrow, overlapping
  conflicting accesses are rejected, and unrelated arguments and valid
  single-Change operations are admitted.
- VIEW-WRITE-001's write spelling is decided (OD2): checked
  `span[index] = value` with single evaluation of compound destinations, and
  the `MutView` methods `Get` (Copy payloads only), `Set` (obligation-free old
  values only) and `Replace`. OD2a is ratified as (B) with OD2b: a directly
  held write token passed by Look lends exclusive referent authority (it never
  permits replacing or consuming the caller's token); shared access through a
  containing value cannot regain write authority on any route; conflicts are
  tracked by overlapping backing; reborrows live through returned views and
  suspension; disjoint exclusive views stay usable; span element writes need
  no Change/`var`; mutable-subview methods follow the same distinction. Item
  10 updates every semantic owner and the shared compiler mechanisms.
- IFACE-BORROW-RESULT-001 follows OD3: reject missing or insufficient facts at
  the declaration, check conformance refinement, suggest annotations and never
  insert a guessed source.
- CALLABLE-BORROW-CONTRACT-001 follows OC3: separate the indirect-call ABI from
  result contracts, keep exclusive authority and all backing, and reject an
  incomplete contract that cannot be handled soundly.
- One shared regression corpus: `tests/corpus/run/memory-safety/` and
  `tests/corpus/fail/memory-safety/`, one file per shape. The file name starts
  with the item's slug, for example `loop-loan-kill-named-local.buk`. Existing
  cases under `tests/corpus/*/views/` stay where they are.
- Migrate first-party code that a fix makes expressible (SB7): the
  FOR-FIELD-FORWARD-001 workaround in `dogfood/bsum/src/output.buk`, and the
  OWNER-REPLACE-001 adoption item below.

## Out of scope

- Diagnostic wording beyond what each item needs (DIAG-003).
- Builtin relation facts in source (RELATION-SOURCE-001, next in lane C).
- New relation syntax, or relations inferred for interface slots.

## Acceptance

The union of the constituent acceptances. The list below is an index. Each
constituent spec's own Acceptance section is authoritative; where the two
differ, the constituent wins and the index is corrected.

1. LOOP-LOAN-KILL-001: the regression is rejected with a user diagnostic
   naming `local` and `first`, and the call-result shape is rejected too.
   Loops that reborrow within one iteration still build.
2. LOOP-CATCH-LOAN-001: the `catch` loop builds and exits 42, and the
   `attempt` form builds.
   Keeping `next` alive into the next iteration is still SEM202.
3. LOCAL-ESCAPE-001: the regression and its neighbours give user diagnostics
   (SEM351). Views of parameters, lent receivers, static data and owned heap
   storage still build.
4. SEQUENCED-LEND-001: the regression and its neighbours exit 42, including a
   single-Change operation that returns a borrow of its argument. A later
   argument that writes, moves or invalidates the lent place is rejected
   (SEM125 family, OD1). Copy sequencing of arguments that are not lent is
   unchanged.
5. LENT-TEMPORARY-001: regressions 0–3 build and run or give located user
   diagnostics. The loop rebinding case is rejected. The async case keeps the
   lent place in the frame.
6. FOR-FIELD-FORWARD-001: the program and its neighbours exit 42, the
   negative case has a located diagnostic, and the bsum workaround is removed.
7. SPLIT-RELATION-001: the program exits 42 from source and source-free. Using
   `bytes` while `spare` is live is SEM202. A split half of a local is rejected.
8. IFACE-BORROW-RESULT-001: a slot without facts, or with insufficient facts,
   gives one user diagnostic at the slot that suggests annotations and offers
   no machine-applicable fix. A conformance member that does not refine its
   slot is rejected at the member. A slot with facts works through direct, bounded, erased and
   capsule routes on both paths, and a conflicting use of the borrowed source
   while the result is live is SEM202 on every route.
9. OWNER-REPLACE-001: the three growth shapes build and exit 42 from source
   and source-free. `@must_drop` replacement and a live span across the
   replacement are rejected. No MIR032.
10. VIEW-WRITE-001 (dropped by MS3; not part of this landing): the program exits 42 with `slot.Set(value)` (`slot` a Look
    parameter) and with `bytes[index] = value` through a Look-held span. Compound assignment evaluates its destination once.
    `Get` is Copy-only, `Set` rejects an obligation-bearing payload and names
    `Replace`, and `Replace` returns the old owner. Writes through
    `Span`/`View` are rejected. A constant out-of-range index is a
    compile-time error only where the extent is statically known (fixed
    arrays); otherwise an out-of-range index Panics at run time.
11. CALLABLE-BORROW-CONTRACT-001: an exclusive result through an incomplete
    callable contract keeps exclusive authority (a conflicting use is SEM202);
    the environment, nested-result and consuming-escape cases behave as its
    matrix says, from source and source-free; an incomplete contract with no
    sound reading is rejected with a user diagnostic.

Across the whole slice:
- No existing corpus, native, package or dogfood test changes behaviour except
  where an item's acceptance says so.
- None of the listed shapes produces `internal compiler error` or
  `infrastructure:` text (DG1).
- Tests are contract-focused (OG1): every constituent covers positive,
  negative, boundary and failure cases, source-free routes wherever a
  projected contract is involved, and actual native execution wherever
  behavior is claimed. Compilation alone proves no runtime or cleanup claim.

## Tests

- Corpus run and fail cases in the shared directory, for every shape and
  neighbour the constituent specs list.
- Package tests for source-free routes (items 4, 7, 8, 9, 10 and 11).
- The focused tests to run after each milestone: the new `memory-safety`
  corpus cases so far, `tests/corpus/*/views/`, and the borrow-relation and
  view native tests (`BorrowRelationNative`, `ViewSelfCopy` and similar;
  `pwsh ./tools/buk.ps1 test -Affected` lists them).
- Add a `development/test-affinity.json` rule for every new F# test file.

## Review cadence and round cap (MS1)

- A tier-C pre-review after M1–M2 (a design and owner check of the loan-solver
  changes). It also confirms the drop-closure edges of item 11.
- Three reviewers on the full candidate, on distinct surfaces: loan solver and
  escape (M1–M3); MIR lowering, temporaries and ownership (M4, M6, M7); boundary
  relations and projection (M5: items 7, 8 and 11).
- Owner-directed exception to W4: the whole slice gets at most two full review
  rounds. A constituent that is not clear after round two is dropped from the
  landing candidate, its commits are reverted or left out, and it stays queued
  as its own spec at the head of lane C. The rest lands. There is never a third
  round.
- A drop is closed under soundness dependencies: dropping an item also drops
  every item whose fix is sound only with it. The known edges:
  - item 1 (loop loans) → item 5 (lent temporaries; LENT-TEMPORARY-001 depends
    on it);
  - item 1 (loop loans) → items 4, 7, 8 and 11 (each can return or forward a
    borrowed result into a carrier that survives a loop backedge);
  - item 3 (local escape) → item 5 (its escape cases) and item 7 (the split
    half of a local);
  - item 4 (lent-argument sequencing) → item 5 (what may lend) and item 8
    (interface slots that lend `self` next to other arguments, such as
    `value.TailFrom(skip)` through a bound: without item 4, item 8 would make
    the Copy-snapshot dangling view reachable on routes that fail today);
  - item 3 (local escape) → item 8 as well, unless the round-one review
    confirms that item 8's refinement check alone rejects a conformance member
    that returns a view of its own local;
  - item 3 (local escape) → item 11 (a closure result backed by an environment
    that does not survive);
  - item 4 (lent-argument sequencing) → item 11 (calls through callable values
    lend Look arguments by reference next to other arguments);
  - item 8 (interface slot facts) → item 11 (its erased-slot cases).

  The pre-review after M1–M2 confirms or extends this list. The umbrella
  records any new edge before round one.
- For a dropped spec:
  - remove its "Umbrella:" line and keep its Status `queued`;
  - put it back at the head of the lane C rows (roadmap, README), in item
    order;
  - update CONTEXT.md and `nextGoal` when the lane head changes.

  The umbrella is then marked landed, and its Status names the dropped items.

## Std use

`Std.IO.Buffered` may return its spare suffix from a helper (item 7), an
optional cleanup named in that spec. Its compaction keeps `OwnedArray.Set`
because item 10 was dropped (MS3).

## Adoption list

- `Std.IO.Buffered.LineReader` grows to the longest line: `TooLong` disappears
  and `Create` keeps `in storage` (OWNER-REPLACE-001, decision SI3b). The owner
  ruled that the fixed-capacity reader is the landed bounded stage, not the
  final design, and that the growing reader is the target (OC8). This changes
  the Std public API: update `std/platform-io.md` and the adoption entry in
  ERROR-COMPOSE-001 (`LineError[E]` loses `TooLong`).

## Documents and ledgers to update

`language/borrowing.md`, `language/ownership.md`, `language/callables.md`,
`language/arrays.md`, `compiler/mir.md`,
`compiler/borrow-solver.md`, `compiler/projection-interface.md`,
`std/platform-io.md`, and the ledgers the constituents name
(`status/language-capabilities.json` `lang.borrow-core` and
`lang.generics-static-interfaces`; `status/stdlib-capabilities.json` for the
LineReader change). Mark every constituent spec `Status: landed` (a dropped
one follows the round-cap rule above), and update the lane C rows.

## Flagship use

The FOR-FIELD-FORWARD-001 workaround in bsum's `WriteTable`
(`dogfood/bsum/src/output.buk`) is removed. bsum may read standard input by
lines through the growing LineReader.

## Landing notes

- Items 1–9 and 11 landed; item 10 (VIEW-WRITE-001) was dropped after round two
  and is queued again with its open findings (decision MS3). An external writer
  implemented M1–M7 and two review rounds of repairs; the wave-3 orchestrator's
  lane writers integrated the result, ran the tier-C integration review and
  applied the drop.
- MS3 also reverted the FunctionSummaries element-place change: without the
  rest of the access-summary repair it admitted a Change call inside an element
  assignment's index (exit 230 where the base rejected the program). The base
  behaviour of that owner is back, so a Change argument whose callee writes an
  element still does not conflict with a live loan of its place. That
  pre-existing gap and its complete repair belong to MEMORY-SAFETY-002.
- Forwarded to MEMORY-SAFETY-002 (MS3), with their reproductions in the round-2
  reports under `.buk/reviews/memory-safety-001/`: the complete access-summary
  repair (loans r2 F1; the three removed Change-argument live-loan fail cases are
  its acceptance rows); the closure that writes an outer carrier through a
  `change` capture across a loop backedge (loans r2 F2, P1); MIR032 on a
  conditionally moved `SplitAtMut` half and the binder's missing use-after-move
  check for MoveOnly write tokens (loans r2 F3); HIR053 on forwarding an
  exclusive result through a Change pass or from two exclusive-capable sources,
  including stated relations (boundaries r2 F1); MIR061 on passing a live view
  beside a Change of its place (boundaries r2 F2); MIR032 on a use after a moved
  or pattern-retired owned local (ownership r2 N4); MIR062 on a returned
  closure-mutated `var` carrier (loans r2, pre-existing); and the P3 remainders:
  the loop-loan-kill fail cases do not pin the names `local` and `first`, the
  same-authority solver test has no third-loan cell, the four borrow-source
  predicates and the inline SEM355 block (boundaries r2 F3), and the SEQUENCED
  wording cases (boundaries r2 F4).
- Decisions recorded with this slice: MS-C1 (two Change sources through an
  incomplete callable contract are SEM357), MS-VW1 (unproven generic direct
  assignment is rejected; its `Set` and span-write halves left with item 10;
  the generic cleanup model moves to GENERIC-PANIC-EDGE-001), MS-EC1 (erased
  dispatch stays Look-only; exclusive erased results move to
  ERASED-CHANGE-DISPATCH-001) and MS3 (the round-2 drop).
- SEM356 is classified by HIR admission, where body relations are inferred,
  and presented by the compiler on every build route.
- Follow-ups filed for defects found during integration that reproduce before
  this slice and fall outside its eleven items: RELATION-INFER-REASSIGN-001
  (MIR062 in relation inference over reassigned views), SCOPE-EXIT-LOAN-001
  (block and loop scope exits end no loans; carrier reassignment keeps old
  loans), VIEW-TOKEN-EDGE-001 (internal errors and unresolved member calls on
  view-token edge shapes, and HIR re-verification of the shared downgrade),
  ARGUMENT-LITERAL-LOAN-001 (an exclusive borrow created inside a call
  argument's struct literal is not checked against a live exclusive loan),
  ERASED-CHANGE-DISPATCH-001, and the duplicated SEM202 reports under DIAG-003
  item 23.
- SEM125 for a lent argument changed by the same call is located at the call
  and names the lent place; MIR values carry no argument origins, so it does
  not point at the later argument.
- A directly held write token passed by Look is an exclusive-capable source
  (OD2b): a boundary relation may state `.ExclusiveFrom(token)`, inference
  gives it exclusive origin, and an incomplete callable contract with it as the
  only exclusive-capable source reads exclusive from it (MS-C1).
