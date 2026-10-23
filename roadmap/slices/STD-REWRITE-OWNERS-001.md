# STD-REWRITE-OWNERS-001: apply the Std rewrite plan to its owners

| Field | Value |
| --- | --- |
| Lane | S (documents, ledgers and agent guidance) |
| Minimum review tier | C (the code standards, review policy, canonical language and Std owners and agent configuration are among its paths) |
| Depends on | E0 (BORROW-QUALIFY-001: code landed at `819d2461c`, exit gates open in its dated record) and BORROW-CLOSEOUT-002 landed (CLOSEOUT-NEXT2); SR1–SR39 are ratified (owner, 15 October 2026; [STD-REWRITE-RATIFY-001](STD-REWRITE-RATIFY-001.md)); a later amendment waits for its own ratification |
| Unblocks | every other slice of the [Std rewrite plan](../stdlib-rewrite-plan.md) (entry item E0b) |
| Decisions | SR1–SR39 (ratified by the owner on 15 October 2026), with any later amendment as ratified when this slice runs; coordinator ruling BP-R67 (15 October 2026), which split this scope out of STD-REWRITE-PLAN-001 |
| Profile | foundation (it edits the code standards, `status/` and the skills, which the docs profile excludes) |
| Status | queued (stub; first slice of the Std rewrite, after BORROW-CLOSEOUT-002) |

## Goal

STD-REWRITE-PLAN-001 cemented the plan, the sprint and readiness specs, the SR
rows, the roadmap row and the CONTEXT pointer as documents only. This slice
does the rest of the cementing at the rewrite's start: it applies the SR text
ratified by the owner on 15 October 2026 (SR1–SR39), and any later amendment
ratified by then, to the design owners, standards, roadmap tables, async specs,
design ledgers and agent guidance. Doing it then, rather than at the cementing,
keeps owners that are months from implementation free of designed text that
could drift.

## Scope

1. **Design owners.** The target text of each ratified SR entry is applied to
   its owner. Each owner keeps its implementation status unchanged and marks
   the new text designed until its sprint lands:
   - `std/charter.md`: `Print` among the canonical verbs (SR17); the System
     capability rule (SR12);
   - `std/package-architecture.md`: the graph, the implicit Kernel and the
     preludes, the Sys layout, Std.IO's tier, Time, Random, Unicode and
     Serialization, and SR37's public module map;
   - `std/foundation-api.md`: atomics in Kernel, the Allocator substrate,
     locks, builders, Unicode names, formatting, Option/Result members, Key,
     the v3 API shape (SR39), and the renames of SR34;
   - `std/synchronization.md`, `std/memory-storage.md`, `std/collections.md`,
     `std/text-unicode.md`, `std/formatting.md`, `std/platform-io.md`,
     `std/temporal.md`, `std/serialization-json.md`, `std/testing.md`,
     `std/native-threading.md`;
   - `std/runtime-async.md`: only SR20's sentence on the Runtime mutex start
     failure (`AllocError`);
   - `language/` owners only where an SR entry fixes language semantics:
     inline Uninit, RawCell and address-sensitive passing, obligation carriers,
     exit-aware cleanup, Rejected propagation, sealed interfaces, variadic C
     calls, constant tables, place lending, the `for` classification,
     Collect hole targets (SR14, `language/inference.md`), places through views
     (SR35: `language/borrowing.md`, `arrays.md`, `control-patterns.md`), owner
     indexing (SR36: `arrays.md`), module imports and the module map (SR37:
     `modules-packages.md`), parameter sources without conversion (SR38:
     `types.md`), interpolation, the `panic` reason operand and `StaticText` (SR16),
     `MultiplyWide` (SR10), failure sets on exported APIs (SR21's IT4
     amendment), and the `@test`, `@prelude` and `@builtin_representation`
     vocabulary.

2. **Code standard.** The [staged source profile](../std-rewrite-source-profile.md)
   (SR26) moves verbatim into a "Std rewrite source profile" section of
   `development/buk-stdlib-code-standards.md`, and the staged file is deleted.
   The harness's standard-hash acknowledgement picks up the new hash.

3. **Review policy.** `development/slice-review-policy.md` generalizes the AT8
   sprint rules (required pre-review, per-milestone W4, landable boundaries)
   from async sprints to every planned sprint (SR1).

4. **Roadmap and absorbed specs.**
   - The lane tables (lane G was re-ordered by STD-REWRITE-PLAN-001) move the
     absorbed specs, record the readiness rows in their lanes, move the lane S
     head to this plan with its `status/` nextGoal edit, and move the rewrite's
     lane M paths to lane S for the program (plan §4).
   - `roadmap/finishing-map.md` records the era moves of plan §11.
   - `roadmap/slices/README.md` and `CONTEXT.md` (the lanes table) follow.
   - Each absorbed spec gets a header line naming its owning sprint and
     milestone (plan §11). Their files stay for their acceptance history.

5. **Async specs.** Only the edits plan §6 lists (SR28):
   - the "Depends on" and Unblocks rows, and the entry criteria, of
     ASYNC-PROTOCOL-001, ASYNC-FRAMES-001, ASYNC-SCOPES-001,
     ASYNC-WAITABLES-001, ASYNC-WORKERS-001, ASYNC-WINDOWS-001,
     ASYNC-LINUX-001 and STD-RUNTIME-001;
   - ASYNC-WAITABLES-001 M2: the Runtime mutex's `AllocError` start failure
     (SR20);
   - ASYNC-WORKERS-001 M2 and Greenfield: BlockingExecutor is added fresh,
     because STD-SYSTEM-001 M4 deletes the SB6a placeholder;
   - their stale references to absorbed specs (for example ASYNC-FRAMES-001's
     `FetchSub`/`Decrement` line);
   - the test-point text that TEST-POINTS-001 takes over: ASYNC-FRAMES-001
     M3.6 (owners, Selection, Mechanism and Inventory bullets) and
     ASYNC-PROTOCOL-001 M5's probe owner;
   - `roadmap/async-sprint-plan.md`: the §2 table, the STD-PLATFORM-001
     paragraph, and §4's shared-infrastructure bullet, "Test builds"
     paragraph and FI row.

6. **Ledgers of design.**
   - No edit to `status/compiler-primitives.json`: it is a build input that
     the foundation profile cannot validate, and its inventory test requires
     every family's identities to exist in code. Each implementing slice
     updates the existing rows' removal owners (the eight bridges; View,
     MutView and Atomic) and adds its new primitives' rows.
   - `status/language-capabilities.json`: the stale TUPLE-LET-OWNER-001
     blocker.
   - No capability `state` changes: this slice claims design only.

7. **Agent guidance.** `.agents/skills/buk-stdlib` and
   `.claude/skills/buk-stdlib` point to the plan and the source profile.

## Out of scope

Any implementation, or any change to `lib/`, `src/`, `tests/` or `tools/`;
later SR amendments that are not ratified when this slice runs (each sprint's
M1 applies its own once ratified).

## Acceptance

1. `validate -Profile foundation` passes.
2. Every applied owner text names its SR entry, and every entry it applies is
   ratified.
3. The async specs differ from their base only in the edits Scope item 5
   lists.
4. The staged source profile is gone, and the Std code standards contain it
   verbatim.
5. Every absorbed spec points to its owner, and no queued spec duplicates a
   sprint's scope.

## Documents and ledgers to update

As listed in Scope.
