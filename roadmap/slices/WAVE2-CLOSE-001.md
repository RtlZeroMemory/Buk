# WAVE2-CLOSE-001: wave-2 close-out audit of the slice selector

| Field | Value |
| --- | --- |
| Lane | none (documentation slice of the wave-2 coordinator) |
| Minimum review tier | A |
| Depends on | every wave-2 code slice (all landed; base `origin/main` 93049ae) |
| Unblocks | the next wave: MEMORY-SAFETY-001 first and alone, then the other lanes |
| Decisions | MS1, MS2 (recorded here); W4, P1, DG1 |
| Profile | foundation (the `status/project-state.json` `nextGoal` edit rules out the docs profile) |
| Status | landed |

## Goal

The next session picks its work from the slice selector: the roadmap lane rows
and cross-lane table, the lane table in `roadmap/slices/README.md`, CONTEXT.md's
lane table and `status/project-state.json` `nextGoal`. After this slice, every
queued slice is in the selector, and every spec filed in wave 2 exists on main.
Everything moved to a later slice (W4 splits, adoption lists, carry-overs) is
written in the spec that now owns it.

## Scope

- Audit spec existence in both directions, lane placement, carry-overs, the
  cross-lane table and the decision log. Fix what is wrong in the owning
  document.
- New specs: IFACE-BORROW-RESULT-001, a late correctness bug with no owner,
  and MEMORY-SAFETY-001, the umbrella that consolidates lane C's borrow and
  ownership items (owner direction, decision MS1).
- Record MS1, and MS2 (SEQUENCED-LEND-001's design gate).
- Touch only documentation, plus the `nextGoal` line of
  `status/project-state.json` that `truth` checks against the lane rows.

## Out of scope

Code, tests, tools, other status ledgers, and the ASYNC-* lane rows (the owner's
async design, which landed separately).

## Acceptance (audit findings)

1. **Spec existence in both directions.**
   - [x] Every slice ID named in the roadmap lane rows, the cross-lane table,
     `roadmap/slices/README.md`, CONTEXT.md and the specs' Depends on,
     Unblocks and Adoption fields has a spec file, with these exceptions:
     - DIST-001, BKI-INFERENCE-001, COMPILER-PERF-001 and
       CORE-PLATFORM-AUTHORITY-001 are parked or frozen items that the
       "Parked and frozen" table owns;
     - DIAG-001 and STD-BUILTIN-DECL-001 are history (landed in the
       reconciliation; a former working name);
     - BORROW-FINISH-001, CORE-NAMED-OPAQUE-001 and CORE-RANGE-001 are
       capability or plan IDs (`roadmap/borrow-checker-finishing.md`,
       `status/language-capabilities.json`, `language/grammar.md`), not slice
       IDs.
   - [x] Two dangling future-slice names were corrected rather than filed,
     because neither was filed in wave 2. DERIVE-002 in DERIVE-001 became "a
     later derive slice (not yet filed)". PARSE-002 in PARSE-001 became "a
     follow-up spec".
   - [x] Every spec that has not landed is in exactly one lane row, or in the
     "Parked and frozen" table (SCALAR-002), or is an Era item that the "Eras"
     section lists (ATOMIC-SUB-001), or is an item of MEMORY-SAFETY-001 (its ten
     constituents). ASYNC-THREAD-FREEZE-001's status said "completed design
     freeze" without "landed". It now says `landed (…)`.
   - [x] No live reference names MODULES-004 or IMPORT-VISIBILITY-001. No
     other file names either of them at all.
2. **Wave-2 specs present and placed.**
   - [x] L1, L2, S, M, G and H match the coordinator's order, and so does C up
     to the MS1 change: FACTS-MODULES-001 → MODULES-NAMESPACE-001 →
     TEXT-CONST-001 → PRELUDE-RESULT-001; MATCH-LITERAL-JOIN-001 →
     NESTED-EXHAUSTIVE-001 → PATTERN-ALTERNATIVE-001; TEXT-DEBUG-001 →
     STD-COLLECT-001 → STRING-001; FILE-ERROR-KIND-001 → STD-SYS-001;
     GENERIC-CATCH-ARGUMENT-001 → GENERIC-CONFORMANCE-DEFAULT-001 →
     UNSAFE-CAPSULE-CALL-001 → BKI-ENCODING-001 → GENERIC-IFACE-001 →
     DECL-VIEWS-001; HARNESS-GRANTS-001 → HARNESS-BUILD-ISOLATION-001 →
     HARNESS-TRAIN-002 → NIGHTLY-001. HIR-MATCH-COVERAGE-001 follows
     VERIFY-CONSOLIDATE-001, and FFI-SYMBOL-LINK-001 is present.
   - [x] Owner direction (MS1): lane C now starts with MEMORY-SAFETY-001, which
     replaces the eight separate soundness items at its head. Then come
     COMPILER-CACHE-001 → GRANT-SCOPE-001 → DIAG-003 → … → BINDER-SPLIT-001,
     then DEBUG-INFO-001.
   - [x] The roadmap, the README lane table, CONTEXT.md and `nextGoal` agree on
     the first slice of each lane: L1 FACTS-MODULES-001, L2
     MATCH-LITERAL-JOIN-001, S TEXT-DEBUG-001, M FILE-ERROR-KIND-001, C
     MEMORY-SAFETY-001, G GENERIC-CATCH-ARGUMENT-001, H HARNESS-GRANTS-001, F
     FLAGSHIP-001.
3. **New spec IFACE-BORROW-RESULT-001.**
   - [x] Written, with a tier-C correctness scope under DG1 and acceptance on
     the source and source-free paths.
   - [x] Placement: the coordinator first asked for lane G after
     GENERIC-CONFORMANCE-DEFAULT-001. Under MS1 it is item 8 (M5) of
     MEMORY-SAFETY-001 instead, next to SPLIT-RELATION-001, because both have
     the same owner (boundary relation contracts).
   - [x] Probed on 93049ae. Without relation facts, the one-package program and
     the library-and-consumer program both fail with
     `infrastructure: HIR022 … unclassified interface metadata`. With
     `[relation result = .SharedFrom(self)]` the cross-package program builds
     and exits 42 through a direct call and through a bound. The spec states
     both halves: a user diagnostic when the facts are missing, and working
     routes when they are present.
   - [x] DIAG-003 item 22 is now a pointer to it.
   - [x] Triage of the other finding in the same review (SEM105 on
     `holder.Tail()` of an imported `Holder[T]`): the members were not
     exported. With `export func`, the borrowing and the non-borrowing member
     both work across packages, generic or not. The only defect is the
     wording, which is DIAG-003 item 24 (the same package reports SEM363).
     IMPORTED-STATIC-MEMBER-001 is unchanged.
4. **Carry-overs in their owning specs.**
   - [x] FFI-SYMBOL-LINK-001: added an acceptance item. When a C export sorts
     first, later externs are still compared on native key.
   - [x] OWNER-REPLACE-001: the adoption item (LineReader grows, `TooLong`
     disappears, `Create` keeps `in storage`) was already present. The
     umbrella repeats it.
   - [x] TEXT-DEBUG-001: the `FormattedText.Text(self)` adoption item was
     already present.
   - [x] ERROR-COMPOSE-001: the `LineError[E]` stand-in was already present.
   - [x] DECL-CONTAINERS-001: the List API completeness note was already
     present.
   - [x] STD-PLATFORM-001: reopening descriptors 0–2 was already present.
     STD-SYS-001: added the extern signature differences across Sys packages
     (`ReadFile`, `read`), from STDIN-001's review.
   - [x] DIST-001: the transitive bundle closure (CP2, CP4) is in its "Parked
     and frozen" row, which is its owner while it is parked. It has no spec
     file.
   - [x] COMPILER-CACHE-001: both open items and the landed IMPORT-ONCE-001
     prerequisite were already present.
   - [x] LINUX-LANE-001: the grants route and both prerequisites were already
     present.
   - [x] HARNESS-GRANTS-001: both scope items were already present.
   - [x] SEQUENCED-LEND-001: the design gate is now recorded as decided (MS2),
     with the VIEW-SELF-COPY-001 writer's recommendation.
   - [x] GENERIC-CONFORMANCE-DEFAULT-001 does not duplicate
     DEFAULT-WITNESS-IDENTITY-001 (BKI217 identity), DEFAULT-SELF-REPR-001
     (SEM019 representation) or IFACE-GENERIC-DEFAULT-001 (method-generic
     defaults). It now has an "Out of scope" section that says so.
5. **Cross-lane table versus Depends on and Unblocks.**
   - [x] Landed prerequisites now say "(landed)" in FLOAT-001, INTERP-001,
     HASH-001, RAWSTORAGE-001, PARSE-001, STRING-001, TEXT-DEBUG-001,
     TEST-001, BYTES-001, STD-SYS-001, QUERY-DRIVER-001, TRY-MARKER-001,
     FACTS-MODULES-001, MODULES-NAMESPACE-001, DECL-VIEWS-001,
     BKI-ENCODING-001, RELATION-SOURCE-001, VERIFY-CONSOLIDATE-001 and
     HARNESS-GRANTS-001.
   - [x] Missing reverse edges were added to Unblocks: UNICODE-001 →
     NATIVE-TEXT-001, VERIFY-CONSOLIDATE-001 → QUERY-DRIVER-001,
     FACTS-MODULES-001 and HARNESS-GRANTS-001 → LINUX-LANE-001.
   - [x] The capacity-rule row now says plainly that it no longer gates the
     listed Std slices. The measurements stay as history.
   - [x] New row: every lane's next-wave first slice (lane F included) waits
     for MEMORY-SAFETY-001 (MS1). The Depends on fields of those lane heads say
     so: MATCH-LITERAL-JOIN-001, TEXT-DEBUG-001, FILE-ERROR-KIND-001,
     GENERIC-CATCH-ARGUMENT-001, HARNESS-GRANTS-001, FACTS-MODULES-001 and
     FLAGSHIP-001. CONTEXT.md states the next-wave rule.
   - [x] BYTES-001 depends on VIEW-WRITE-001 (inside MEMORY-SAFETY-001), the
     reverse of VIEW-WRITE-001's Unblocks edge.
6. **CONTEXT.md.**
   - [x] The lane table matches the roadmap (lane C: MEMORY-SAFETY-001).
   - [x] "Missing today" says that literal patterns of every width and Rune,
     and standard input, landed in wave 2. The remaining gaps are unchanged.
   - [x] The docs profile was already described. The merge train now says that
     it exists, has not yet run on real slices, and that `land -Rebase` stays
     the default.
   - [x] Rules that bite: a test-affinity rule for every new F# test file, and
     `harness-test` before `validate`. The SB15 line no longer says that the
     capacity rule gates Std slices.
7. **Roadmap wave-2 outcome note.**
   - [x] "Landed in wave 2 (25 September 2026)" lists the ten slices with their
     commits, the W4 splits, the wrong-code specs (now MEMORY-SAFETY-001), the
     separately landed async design (AT1), and the next-wave rule.
8. **Decision log.**
   - [x] All the wave-2 decisions are present: HD1, PR1, SP1–SP3, CC1–CC3,
     CP3–CP6, SI1–SI6 (with SI3b), VS1–VS6, M8–M11, MD5–MD7, SK1–SK2 and
     HT1–HT5.
   - [x] Added the section "2026-09-25 wave-2 close-out" with MS1 (ratified by
     the owner) and MS2 (decided under the owner's delegation).

## Tests

`pwsh ./tools/buk.ps1 truth`, then `validate -Profile foundation` (doctor,
truth, harness self-test, diff-check).

## Documents and ledgers to update

`roadmap/roadmap.md`, `roadmap/slices/README.md`, CONTEXT.md,
`development/decision-log.md`, the specs named above, and
`status/project-state.json` (`nextGoal` only).

## Flagship use

None.
