# STD-REWRITE-PLAN-001: cement the Std rewrite plan

| Field | Value |
| --- | --- |
| Lane | S (documents only) |
| Minimum review tier | C (the harness computes the floor from the paths; the decision log and canonical planning documents are among them) |
| Depends on | the owner's instruction of 15 October 2026 to merge and cement the plan now, and to start the rewrite only after the Final Borrow Checker programme (FN1), and of 22 October 2026 to start it after BORROW-CLOSEOUT-002 (CLOSEOUT-NEXT2) |
| Unblocks | STD-REWRITE-OWNERS-001 (E0b), the readiness phase and STD-CORE-001, all after BORROW-QUALIFY-001 (E0) and BORROW-CLOSEOUT-002 (CLOSEOUT-NEXT2) |
| Decisions | SR1–SR39 (v3: SR35–SR39 and their amendments of SR8, SR12, SR14, SR23, SR27, SR32, SR33, SR34); coordinator ruling BP-R67 (scope split, docs profile, landed-slice reconciliation) |
| Profile | docs |
| Status | active (cementing; implementation starts after BORROW-CLOSEOUT-002, CLOSEOUT-NEXT2) |

## Goal

The Std rewrite becomes the cemented plan on origin/main:
- one plan, eight sprint specs and the readiness specs;
- the SR decisions with their current statuses, and the staged source profile;
- a roadmap row, a lane S head and a CONTEXT pointer that name the plan.

The plan is reconciled with everything that landed since its 7 October draft:
ERA1, the compiler performance programme and the Final Borrow Checker plan.
No implementation starts before BORROW-QUALIFY-001 has landed (owner, 15
October 2026). Applying the SR text to the design owners, the standards, the
review policy, the remaining lane tables, the async specs, the ledgers and the skills is
[STD-REWRITE-OWNERS-001](STD-REWRITE-OWNERS-001.md), the first slice at the
rewrite's start (ruling BP-R67).

## Scope

1. **Decisions.**
   - `development/decision-log.md` records SR1–SR39. SR38 is ratified
     (owner-agreed position relayed by the coordinator, 15 October 2026,
     ruling BP-R67); SR35 stays proposed (ruling BP-R69); every other entry stays proposed. Each entry a sprint
     implements is ratified before that sprint's M1; public-semantics entries
     need explicit owner ratification, with no 48-hour default.
     [STD-REWRITE-RATIFY-001](STD-REWRITE-RATIFY-001.md) later recorded the
     owner's ratification of SR1–SR39, SR35 included, on 15 October 2026
     (coordinator ruling BP-R76).
   - SR17's implementation cell names INTERP-002 and records the entry as a
     proposed amendment of IB1 (ratified with SR17 on 15 October 2026).
   - A rejected or amended entry later changes the plan and the specs in the
     slice that records the disposition.
2. **Plan and specs.**
   - `roadmap/stdlib-rewrite-plan.md`.
   - The eight sprint specs: STD-CORE-001, STD-MEMORY-001, STD-SYSTEM-001,
     STD-TEXT-001, STD-COLLECTIONS-001, STD-PLATFORM-002, STD-DATA-001 and
     STD-QUALIFY-001.
   - The new readiness specs: OPAQUE-BOUNDS-001, MODULE-ALIAS-001,
     VIEW-PLACES-001, OWNER-INDEX-001, PANIC-REPORT-001, SEALED-INTERFACE-001, INLINE-CAPSULE-001, CONST-TABLE-001,
     STD-HARNESS-001, RAWCELL-001, OWNER-FACTS-001, REJECTED-PROPAGATION-001,
     FFI-VARIADIC-001, TEST-POINTS-001, EXIT-CLEANUP-001 and PLACE-LOAN-001;
     the readiness specs split from landed slices, DERIVE-002 and INTERP-002;
     the E2 fallback stubs DEFAULT-PARAM-001, NAMED-PAYLOAD-001 and
     CLOSURE-ASSIGN-001; the stub CORE-CLONE-BACKING-001; and the
     stub STD-REWRITE-OWNERS-001.
   - The staged [source profile](../std-rewrite-source-profile.md) (SR26).
3. **Existing readiness specs.** Each one's scope, header rows and consumers
   change as plan §4 says:
   - ALLOC-PROTOCOL-001 takes SR9's design (AllocatorProvider, adapter thunks,
     the extended provider table, `AllocError` as an i32 enum, Layout,
     Allocation).
   - DECL-VIEWS-001 takes the declaration-keyed member table and the implicit
     Kernel dependency, and keeps the fixed-array surface compiler-owned.
   - INTERP-001, DERIVE-001 and FLOAT-001 landed in ERA1 and keep their
     landed text. SR17's design (FormatSource, the spec rules, FormatWith,
     Print) and SR35's hole read of Copy views go to INTERP-002, a greenfield
     migration from INTERP-001's IB1 surface. Debug and Clone, and the Hash
     derive's move to the Hasher protocol, go to DERIVE-002. FLOAT-001's
     `ToBits`/`FromBits` landed with it.
   - STD-LINT-001 becomes a ratchet with per-sprint exemption lists.
   - RELATION-SOURCE-001's acceptance is re-scoped to a raw-pointer-backed
     type.
   - SYNTAX-ERGO-001 landed without default parameter values, named union
     payloads and assignment as a closure body; those get the readiness rows
     plan §4 names (DEFAULT-PARAM-001, CLOSURE-ASSIGN-001).
   - DEFAULT-SELF-REPR-001 loses its lane-order clause after
     ALLOC-PROTOCOL-001, which would otherwise form a cycle with the R1
     order; the roadmap's lane G order follows plan §4.
   - Every other readiness spec in plan §4 gets its Unblocks and Depends-on
     rows updated to name the consuming milestone, and its Profile row says
     advanced-concurrency once E6 has landed (SR3).
4. **Roadmap and CONTEXT.** The roadmap's Std rewrite row and lane S row, and
   the CONTEXT pointer, name the cemented plan and its start condition; the
   lane G row is re-ordered now to plan §4 (entry items E4 and E5, then the
   readiness members after E0 and E0b, with DECL-CONTAINERS-001 removed as
   absorbed), keeping its head (coordinator ruling BP-R70). The borrow
   programme's rows do not change. The lane heads that need a `status/` edit,
   the other lane tables, the finishing map and the absorbed specs' header
   lines are STD-REWRITE-OWNERS-001's.
5. **Text that names the cementing slice.** Specs that said "the cementing
   slice" for work now in STD-REWRITE-OWNERS-001 name that slice.

## Out of scope

Any implementation; any change to `lib/`, `src/`, `tests/`, `tools/`,
`status/`, `.claude/` or `.agents/`; the code standards, the review policy and
the validation policy; the design owners in `std/` and `language/`; the async
specs. All of these except implementation are STD-REWRITE-OWNERS-001's.

## Acceptance

1. `validate -Profile docs` passes: truth and diff-check, with every changed
   path docs-eligible.
2. The plan, specs, decisions, roadmap and CONTEXT name the same sprints,
   milestones, readiness rows, predecessors and dispositions. An independent
   cross-check finds no contradiction.
3. The plan describes the landed ERA1 surfaces (DERIVE-001, FLOAT-001,
   INTERP-001, failure sets, recursive storage, `must_drop` callables) as its
   starting point, never as queued work.
4. The plan names E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) as
   entry items, and for each borrow outcome it relies on names the owning
   borrow sprint and the rule if it is missing; no borrow outcome that is not
   on origin/main is stated as landed.
5. Every new spec has the required sections (plan §3 for sprints; the
   readiness template for readiness specs; stubs mark their design gate open).
6. The tier-C review covers three surfaces: plan and decisions; sprint specs;
   readiness specs.

## Documents and ledgers to update

As listed in Scope.
