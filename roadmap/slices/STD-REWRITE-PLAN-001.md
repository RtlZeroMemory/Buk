# STD-REWRITE-PLAN-001: cement the Std rewrite plan

| Field | Value |
| --- | --- |
| Lane | S (documents only) |
| Minimum review tier | C (the harness computes the floor from the paths; standards, review policy and agent configuration are among them) |
| Depends on | the owner's ratification of the agreed SR decisions, after Claude's draft and GPT Astra's review |
| Unblocks | the readiness phase and STD-CORE-001; every slice of the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Decisions | SR1–SR39 (v3: SR35–SR39 and their amendments of SR8, SR12, SR14, SR23, SR27, SR32, SR33, SR34) |
| Profile | foundation |
| Status | proposed (draft under review) |

## Goal

The Std rewrite becomes the cemented, executable plan on origin/main:
- one plan, eight sprint specs and the new readiness specs;
- ratified decisions and the source profile;
- design owners, roadmap tables and dependency rows that agree with them.

No implementation starts before this slice lands.

## Scope

1. **Decisions.**
   - `development/decision-log.md` records SR1–SR39 with the owner's
     disposition: ratified, amended or rejected.
   - A rejected or amended entry changes the plan and the specs in the same
     slice.
2. **Plan and specs.**
   - `roadmap/stdlib-rewrite-plan.md`.
   - The eight sprint specs: STD-CORE-001, STD-MEMORY-001, STD-SYSTEM-001,
     STD-TEXT-001, STD-COLLECTIONS-001, STD-PLATFORM-002, STD-DATA-001 and
     STD-QUALIFY-001.
   - The new readiness specs: OPAQUE-BOUNDS-001, MODULE-ALIAS-001,
     VIEW-PLACES-001, OWNER-INDEX-001, PANIC-REPORT-001, SEALED-INTERFACE-001, INLINE-CAPSULE-001, CONST-TABLE-001,
     STD-HARNESS-001, RAWCELL-001, OWNER-FACTS-001, REJECTED-PROPAGATION-001,
     FFI-VARIADIC-001, TEST-POINTS-001, EXIT-CLEANUP-001 and PLACE-LOAN-001.
3. **Existing readiness specs.** Each one's scope, header rows and consumers
   change as plan §4 says:
   - ALLOC-PROTOCOL-001 takes SR9's design (AllocatorProvider, adapter thunks,
     the extended provider table, `AllocError` as an i32 enum, Layout,
     Allocation).
   - DECL-VIEWS-001 takes the declaration-keyed member table and the implicit
     Kernel dependency, and keeps the fixed-array surface compiler-owned.
   - INTERP-001 takes SR17's design (FormatSource, the spec rules, FormatWith,
     Print, `String.Format`) and SR35's hole read of Copy views.
   - DERIVE-001 gains Debug and Clone, and its Hash derive targets the Hasher
     protocol.
   - STD-LINT-001 becomes a ratchet with per-sprint exemption lists.
   - RELATION-SOURCE-001's acceptance is re-scoped to a raw-pointer-backed
     type.
   - SYNTAX-ERGO-001 lists the E2 items it delivers. An item it does not
     deliver gets the readiness row plan §4 names.
   - FLOAT-001 gains exact `ToBits`/`FromBits`.
   - DEFAULT-SELF-REPR-001 loses its lane-order clause after
     ALLOC-PROTOCOL-001, which would otherwise form a cycle with the R1
     order; the roadmap's lane G order follows plan §4.
   - Every other readiness spec in plan §4 gets its Unblocks and Depends-on
     rows updated to name the consuming milestone, and its Profile row says
     advanced-concurrency once E6 has landed (SR3).
4. **Design owners.** The target text of each ratified SR entry is applied to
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
5. **Code standard.** The "Std rewrite source profile" section of
   `development/buk-stdlib-code-standards.md` (SR26). The harness's
   standard-hash acknowledgement picks up the new hash.
6. **Review policy.** `development/slice-review-policy.md` generalizes the AT8
   sprint rules (required pre-review, per-milestone W4, landable boundaries)
   from async sprints to every planned sprint (SR1).
7. **Roadmap.**
   - The Delivery order gains the entry gate, the readiness phase and the
     sprints.
   - The lane tables move the absorbed specs, record the readiness rows in
     their lanes, and move the rewrite's lane M paths to lane S for the
     program (plan §4).
   - `roadmap/finishing-map.md` records the era moves of plan §11.
   - `roadmap/slices/README.md` and `CONTEXT.md` (the lanes table) follow.
   - `truth` keeps passing.
8. **Absorbed specs.** Each gets a header line naming its owning sprint and
   milestone (plan §11). Their files stay for their acceptance history.
9. **Async specs.** Only the edits plan §6 lists (SR28):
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
10. **Ledgers of design.**
    - No edit to `status/compiler-primitives.json`: it is a build input that
      the foundation profile cannot validate, and its inventory test requires
      every family's identities to exist in code. Each implementing slice
      updates the existing rows' removal owners (the eight bridges; View,
      MutView and Atomic) and adds its new primitives' rows.
    - `status/language-capabilities.json`: the stale TUPLE-LET-OWNER-001
      blocker.
    - No capability `state` changes: this slice claims design only.
11. **Agent guidance.** `.agents/skills/buk-stdlib` and
    `.claude/skills/buk-stdlib` point to the plan and the source profile.

## Out of scope

Any implementation, or any change to `lib/`, `src/`, `tests/` or `tools/`.

## Acceptance

1. `validate -Profile foundation` passes: doctor, truth, harness self-test and
   diff-check.
2. The plan, specs, decisions, owners, roadmap, README and CONTEXT name the
   same sprints, milestones, readiness rows, predecessors and dispositions. An
   independent cross-check finds no contradiction.
3. Every absorbed spec points to its owner, and no queued spec duplicates a
   sprint's scope.
4. The async specs differ from origin/main only in the edits Scope item 9
   lists.
5. Every new spec has the required sections (plan §3 for sprints; the
   readiness template for readiness specs).
6. The tier-C review covers three surfaces: plan and decisions; sprint specs;
   readiness specs and design owners.

## Documents and ledgers to update

As listed in Scope.
