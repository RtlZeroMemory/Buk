# STD-QUALIFY-001: Sprint 8, integration, parity, performance report and audit

| Field | Value |
| --- | --- |
| Lane | S, with lane F (bsum) and lane H (documentation gates, measurement scripts) coordinated |
| Sprint | 8 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | STD-CORE-001, STD-MEMORY-001, STD-SYSTEM-001, STD-TEXT-001, STD-COLLECTIONS-001, STD-PLATFORM-002 and STD-DATA-001 (plan §5: Sprints 1–7, every milestone landed); readiness: FORMAT-001, then DOC-LINT-001 (M4; plan §4) |
| Unblocks | the Std rows of the Era 1 finish line. Nothing in the async chain: STD-RUNTIME-001 builds on the final Std but does not wait for this sprint (plan §6). |
| Decisions | SR1, SR3, SR25, SR26, SR28, SR33, SR34; SB7, SB8, SB9, SB13, SB15; P3, P6; D8 (through DOC-LINT-001) |
| Profile | advanced-concurrency |
| Status | proposed |

## Goal

The rewrite is proven, documented and closed. This sprint adds no Std feature.
- bsum meets every Era 1 finish-line criterion that Std or the flagship owns,
  on the final Std and on both lanes. Every earlier sprint landed its own
  flagship use (P3); this sprint completes the criteria and defers no flagship
  work (consistency #18).
- Every platform-tagged contract has evidence on both lanes, the
  platform-neutral corpus behaves identically on both, and every Std package
  has source-free parity with hostile summaries rejected.
- One dated performance report records every plan §10 row on both lanes. The
  full exhaustive and stress sweeps run as recorded manual qualification runs.
  Nothing in the report is a gate (P6).
- Std documentation is checked: DOC-LINT-001 is green over the owners, and
  every Std export outside Std.Runtime has a doc comment with a doc-tested
  example.
- Ledgers and the primitive inventory agree with receipts. The SB9 substrate
  budget is reported at `4972dbcc` and at the closeout. Adoption lists,
  stale references and absorbed specs are audited and closed.

## Entry criteria

- **Predecessors.** Sprints 1–7 have landed every milestone. A milestone that
  W4 split has landed its follow-up, or the closeout names the follow-up and
  its owner; nothing is hidden.
- **Readiness.** FORMAT-001, then DOC-LINT-001, land before M4 (plan §4). M1,
  M2, M3 and the audit parts of M5 do not wait for them (plan §4, "when a row
  is late").
- **Harness.** STD-HARNESS-001's pinned baselines and the digest-pinned,
  non-root Linux lane exist.
- **Flagship.** Lane F agrees M1's scope at the pre-review.
- **Lanes.** Plan §4 phase S8 runs this sprint beside async Sprint 6, then
  async Sprint 8 (lane M). This sprint edits nothing under `lib/Std.Runtime`, and its documentation
  rule excludes Std.Runtime, which the async sprints own (SR28, consistency
  #39).
- **Inventories on the base,** recorded in the pre-review before any edit:

| ID | Inventory | Source |
| --- | --- | --- |
| I1 | each Std lint rule's remaining ratchet exemptions, with the owning slice of each (SR3) | STD-LINT-001's exemption lists |
| I2 | every adoption-list entry in the eight sprint specs and the readiness specs, with its state | the specs' Adoption list sections (SB8) |
| I3 | every absorbed spec of plan §11, with its header line and status | `roadmap/slices/` |
| I4 | the union of the stale-reference targets in each sprint's Greenfield section, plus every old name of the plan §11 rename table | the eight sprint specs; plan §11 |
| I5 | every platform-tagged native test and corpus case on both lanes, and the platform-neutral corpus | `tests/` |
| I6 | the substrate counts at `4972dbcc` (M5 item 3) | the M5 script |

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: the whole qualified scope, audited in M5 (BO11).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

No milestone adds or changes public Std API, so no milestone has a signature
table. SR33's first deliverable is instead each milestone's criteria or
report table, reviewed at the pre-review or at the start of the milestone's
review.

### M1. Flagship completion

Owners: `dogfood/bsum` (with lane F), `dogfood/bsum/README.md`,
`dogfood/bsum/PAIN-POINTS.md`, `roadmap/finishing-map.md` (the Era 1 finish
line), `tests/Buk.Tests` (the bsum black-box test).

**Criteria table** (first deliverable). The rows are the Era 1 finish line of
the [finishing map](../finishing-map.md) and the feature list of
[FLAGSHIP-001](FLAGSHIP-001.md).

| Criterion | Owner | Evidence this milestone records | Std-owned |
| --- | --- | --- | --- |
| Multi-file program | MODULES-001 (done) | bsum's modules on the final Std | no |
| Reads files and standard input | STD-PLATFORM-002 M3–M4 | golden runs over files, `-` and piped stdin on both lanes | yes |
| No `const One = 1` | D5 (done) | the numeric policy over `dogfood/` | no |
| Formatted output (width, alignment) | STD-TEXT-001 M3 over INTERP-002 | aligned tables through `$"…"` specs; no hand-written padding helper remains | yes |
| Splits lines and fields | STD-CORE-001 M4 | the scanner uses the Kernel line and split cores where they fit; pain point 9 closed | yes |
| Parses numbers, including floats | STD-CORE-001 M4, STD-TEXT-001 M4 | numeric columns with count, sum, min, max and mean; a malformed number is diagnosed | yes |
| Groups with a HashMap | STD-COLLECTIONS-001 M1 | `--count-by` golden runs | yes |
| Has Buk unit tests | STD-CORE-001 M1, STD-DATA-001 M5 | bsum's `[test]` overlay runs in S3 on both lanes | yes |
| Prints JSON | STD-DATA-001 M2 | `--json` golden runs | yes |
| No hand-written `From` blocks | DERIVE-001, ERROR-COMPOSE-001 | no `conform … to From` in bsum | no (language) |
| No `Ignore()` helpers | SYNTAX-ERGO-001 | no such helper in bsum; zero canonical-fix findings in `dogfood/` (SB7 idiom gate) | no (language) |
| No `await` in synchronous code | EXEC-ERGO-001 | no such `await` in bsum | no (language) |
| Builds in under 5 s warm | compiler performance (COMPILE-SCALE-003, WARM-BUILD-002) | bsum's cold and warm builds on the final Std, recorded (MEAS) | no |
| At least 5K lines | FLAGSHIP-001 (lane F) | the line count, recorded; never padded | no |
| Fails with readable diagnostics | each owner of an error domain | golden stderr and exit status for every error path | yes |

**Design.**

1. **Verification.** Each Std-owned row is marked met in the finish-line table
   with its evidence (test names and the receipt). A row owned elsewhere
   records its current state and owner; this sprint neither claims nor works
   it.
2. **Golden matrix.** Every option and every error path of bsum has an
   end-to-end case on both lanes with exact stdout, stderr and exit status. The
   cases run through the existing black-box test
   (`NativeDogfoodTests` "bsum summarizes csv, tsv and log files with aligned
   golden tables") and bsum's golden files (STD-DATA-001 M5). Two paths that
   bsum's README calls unexercised get cases here:
   - a console write failure, injected at the console write seam
     (TEST-POINTS-001) in a `runtime-test` build;
   - an allocation failure, injected at the OS heap seam in the same kind of
     build.
3. **Pain points.** Each [pain point](../../dogfood/bsum/PAIN-POINTS.md) whose
   owner has landed was closed by that owner, which migrated bsum and deleted
   the entry. This milestone closes any entry still open, in the same way. The
   file then lists only entries whose owner lies outside the rewrite, each with
   a live owner (for example the grant and build-time entries).
4. **Completion only.** Work here is flagship-side: deleting a workaround
   whose owner landed, finishing a row's tests, updating the README stage
   table and the build-time log. A criterion that needs a missing Std feature
   is a defect of the owning sprint, repaired there with a regression, or a
   follow-up spec. It is never a Std change inside this sprint.

**Compiler work.** None.

**Deletes.** Remaining bsum workarounds whose owners landed; closed
PAIN-POINTS entries.

**Migration.** None.

**Landable.** Yes. At the boundary the finish-line table shows each Std row
met with evidence, and bsum's README and PAIN-POINTS agree with it.

### M2. Cross-target and source-free parity

Owners: `tests/Buk.Tests` (pairing and source-free tests), `tests/corpus`,
`development/test-affinity.json`.

**Parity table** (first deliverable): every Std package of plan §2, with its
platform-tagged contracts and its source-free fixture.

**Design.**

1. **Platform pairing.** A new F# test, `PlatformPairingTests`, reads the
   test metadata: xUnit `Platform` traits, corpus platform headers and
   platform-tagged `@test` cases (I5). Each platform-tagged contract needs a
   test on each admitted lane (plan §9), or an entry in
   `tests/platform-exceptions.json` that names the decision-log entry stating
   the typed failure (SB4). The test fails on an unpaired contract.
   - It is deterministic and stays in the suite, so later drift fails S3.
   - Its own HAR fixture seeds an unpaired test that it must refuse.
2. **Platform-neutral behavior.** A corpus `run` case without a platform
   header has one set of exact expectations, used on both lanes. A corpus
   header check (the `CorpusHeaderTests` owner) rejects a target-specific
   expectation on such a case. The S3 runs of both lanes are therefore the
   output comparison; no separate diff job is needed.
3. **Source-free parity** (SF).
   - For every Std package, one fixture program consumes it through `.bki`
     only and matches its source build: stdout, stderr and exit status.
   - The whole final graph is checked once more through bsum's source-free
     build.
   - Per package, a hostile summary (a tampered identity), a stale one (a
     mismatched hash) and a malformed one (a broken encoding) reject with
     their authenticity diagnostics.
   - Std.Runtime is included as it stands. A failure there goes to the async
     owner (SR28) and does not change Runtime here.
4. **Failures.** A pairing gap or a parity difference is a correctness defect.
   It is repaired in its owning package with a failing-before regression
   before the closeout (Exit and stop conditions).

**Compiler work.** None.

**Deletes.** None.

**Migration.** None.

**Landable.** Yes. At the boundary the pairing test and the source-free
fixtures are in the suite and pass on both lanes.

### M3. Performance report

Owners: `roadmap/assessments/std-performance-<date>/`; the `bench/` programs
and baselines of STD-HARNESS-001 (used, not changed).

**Report table** (first deliverable): every plan §10 component with its
workload, baseline and lanes, plus each sprint's own MEAS rows.

**Design.**

1. **Method.**
   - Each row runs through STD-HARNESS-001's `bench` command: `bukc measure
     native` at `o2` on both lanes, with interleaved repetitions and the noise
     policy that command fixes.
   - Each run's `buk.meas-report.v1` records the host, the Linux image digest,
     the kernel and glibc versions, the toolchains, the compiler identity, the
     candidate identity and the input hashes. The coordinator commits its
     `report.md` under `roadmap/assessments/meas/` with the JSON's SHA-256
     (STD-HARNESS-001).
   - The dated assessment links those reports and adds the analysis.
2. **Rows.** Every component of plan §10: unstable and stable sort, binary
   search, byte search, UTF-8, integer text, float text, hashing, HashMap,
   OrderedMap, Deque and PriorityQueue, List, Arena, System, the locks, Shared
   and Weak, civil dates, Unicode, JSON and Random. Each row has the ratio to
   its baseline with its spread. A row that cannot run, for example a missing
   baseline, states why.
3. **Histories.** Compile time (bsum warm and cold, Std cold) and suite time
   (S3 per lane, corpus shards) per sprint, from each sprint's records, plus
   the final values from the `bench` command's compile-time and receipt
   options.
4. **Capsules and imports** (SB15). Capsule size per Std package and session
   imports against the limit for the final graph. Above 85% of the limit stops
   the sprint (plan §13); session imports are deterministic, so this stop is
   not a wall-clock gate.
5. **Qualification runs.** Every row that a sprint marked "S3 sample; the
   full sweep is a recorded qualification run" runs in full on the final tree.
   The coordinator runs them manually on both lanes (SR3; never nightly). The
   report records each command, seed, duration and outcome. A failure is a
   correctness defect (Exit and stop conditions).
6. **Analysis.** A component slower than its baseline gets a short
   hypothesis and a follow-up spec. Expected gaps are noted as expected, not
   as defects; SWAR scanning trails SIMD libraries until SIMD (technical #66).
   The report claims nothing its data does not show.
7. **Not a gate** (P6). Wall-clock numbers stop and gate nothing. The landing
   holds only documents and raw data. It validates with the `docs` profile
   when every changed path is docs-eligible, and with `foundation` otherwise
   (validation policy).

**Compiler work.** None.

**Deletes.** None.

**Migration.** None.

**Landable.** Yes, as documents.

### M4. Checked documentation

Owners: `std/*.md`, `lib/` (doc comments only), STD-LINT-001's exemption
lists, `language/normal-buk.md`, `AI.md`, `.claude/skills/buk-stdlib` and
`.agents/skills/buk-stdlib`.

**Entry.** FORMAT-001, then DOC-LINT-001, have landed. DOC-LINT-001 keeps its
own scope: the `doc-lint` command, the D8 identifier and date gate for
`language/*.md`, `language/glossary.md` and the A10 contradiction fixes
(consistency #13). This milestone consumes the gate and does not re-specify
it.

**Documentation table** (first deliverable): each `std/*.md` owner, with its
normative statements marked implemented (with evidence) or designed (with the
owning slice).

**Design.**

1. **Owner reconciliation.**
   - Every `buk designed` block in `std/*.md` whose API has landed becomes a
     checked block that compiles against `lib/`.
   - Every normative statement is either implemented, with evidence, or
     marked designed with its owning slice: an Era 2 or later owner, the async
     sprints, or a follow-up spec.
   - The table goes into the closeout assessment.
2. **The strict documentation rule.**
   - Std lint's doc-comment rule (STD-LINT-001) loses its phased exemption
     list for every Std package except Std.Runtime.
   - Std.Runtime's entries stay in the list, keyed to STD-RUNTIME-001 as
     their removing slice, as the ratchet requires (SR28, consistency #39).
     No async spec is edited.
   - Every export has a doc comment with an example that `bukc test` builds and
     runs as a doc-test (SR25, SR26; charter law 11).
3. **Ratchet closure** (SR3).
   - Every other Std lint rule's exemption list is empty, except Std.Runtime's
     entries, keyed to STD-RUNTIME-001 the same way.
   - Export coverage (STD-LINT-001 part 4) has no uncovered export outside
     Std.Runtime.
4. **Guides.**
   - `language/normal-buk.md`, `AI.md` and both `buk-stdlib` skills show the
     final Std idioms: `Print` with `$"…"`, `try` on fallible insertion,
     `Files`, `Json`, the strategies, the forwarding interfaces.
   - They name the Std rewrite source profile.
   - They contain no old name of the plan §11 rename table (I4).
   - Their `buk` blocks pass doc-lint where DOC-LINT-001 covers them (`AI.md`
     is in its scope).

**Compiler work.** None.

**Deletes.** Stale guide text; the emptied exemption entries (STD-LINT-001
makes a stale entry fail, so the lists cannot keep dead lines).

**Migration.** None beyond doc comments.

**Landable.** Yes. At the boundary every Std package except Std.Runtime is
under the strict rules, and the owners agree with `lib/`.

### M5. Ledgers and audit

Owners: `status/*.json`, `roadmap/roadmap.md`, `roadmap/finishing-map.md`,
`roadmap/slices/README.md`, `CONTEXT.md`, the absorbed specs' headers,
`roadmap/assessments/std-rewrite-closeout-<date>/`, and one measurement
script under `tools/`.

**Audit table** (first deliverable): I1–I6 with their target state.

**Design.**

1. **Capability ledgers.**
   - Each Std row's state agrees with its evidence. A state changes only with
     passing tests named in this sprint's receipt (`evidenceClaims`).
   - A row becomes `validated` only when its receipt names passing evidence on
     both lanes (M2), source-free parity (M2) and the strict documentation
     rule (M4). Otherwise it stays `implemented`, with the missing evidence
     listed as blockers.
   - Each blocker text that names an absorbed spec is rewritten to the
     delivering milestone, or removed.
2. **Primitive inventory** (SB13).
   - Every identity that Sprints 1–7 removed is gone from
     `status/compiler-primitives.json`, together with its family's entries.
   - Each remaining `bootstrap-temporary` identity names its removal owner,
     for example the eight trusted runtime bridges and STD-RUNTIME-001.
   - Each new primitive of the program has its row with hostile evidence:
     RawCell, RawStorage, inline Uninit, the process cells, test containment
     and test points.
3. **The SB9 substrate budget.**
   - A checked-in measurement script under `tools/` (tier A, never a gate)
     counts, at a given commit:
     - the authenticated identities and families of
       `status/compiler-primitives.json` (104 identities in 11 families at
       `4972dbcc`);
     - the cases of `MirUnaryOperator` and `MirBinaryOperator` (69 and 44 at
       `4972dbcc`) and the storage terminators (six, plus
       `MirCheckedRefCount`);
     - the lines of the binder spelling tables in `StorageBinding`,
       `BodyBinding` (the view and container arms), `PlaceBinding`,
       `RangeBinding` and `AtomicBinding` (about 2,500 at `4972dbcc`, plan
       §1);
     - the LLVM lowering arms for containers, ranges, hashing and the System
       provider in `LlvmPrimitives`, `LlvmStorage` and `LlvmTerminators`;
     - the trusted roles (eight runtime bridges and seven lock roles at
       `4972dbcc`).
   - Counting goes by match arm and symbol, never by line range (plan §7).
   - The script runs at `4972dbcc` and at the closeout commit. Reviewers rerun
     it, and the closeout reports both columns.
4. **Adoption-list audit** (SB8).
   - Each entry of I2 is closed, its migration landed, or transferred to a
     named Era 2 or later owner: META-JSON-001, META-DISCOVERY-001,
     CORE-GENERATOR-001, META-DERIVE-001, CORE-ERASURE-001, or the Meta slice
     that STD-TEXT-001's adoption list names for the generated tables.
   - A transferred entry appears in its owner's spec.
   - A search of `lib/`, `dogfood/` and `tests/` finds no stand-in marker
     (`TODO`, `FIXME`, "stand-in"); stand-ins carry none (SB8).
5. **Greenfield audit.**
   - Every target of I4 has zero hits outside `roadmap/history/`,
     `roadmap/assessments/` and the decision log.
   - The old names of the plan §11 rename table have zero hits in `lib/`,
     `dogfood/`, `tests/`, `std/`, `language/`, `AI.md` and the skills.
   - The search list is checked in beside the script, so reviewers rerun it.
6. **Absorbed specs** (SR1; consistency #30). One rule applies to every spec
   of plan §11.
   - It keeps its header line naming its owning sprint and milestone; its
     acceptance stayed an input that was never lowered.
   - Its status becomes `done`, with the delivering milestone and the landing
     commit, when that milestone delivered it.
   - It becomes `superseded` only where a ratified decision replaced its
     design, and the status names that decision. Examples: QUEUE-001's `Queue`
     (SR27), ATOMIC-SUB-001's `Decrement` (SR4), DECL-CONTAINERS-001's
     declare-first step (SR9), STD-FOUNDATION-POLISH-001's `AppendFormat`
     (SR17).
   - Readiness specs carry their landed status.
   - No spec of plan §11 stays open.
7. **Bookkeeping.**
   - `roadmap/roadmap.md`: the Delivery order closes the rewrite.
   - `roadmap/finishing-map.md`: the Era 1 rows met with evidence, and the Std
     breadth and de-shimming tracks.
   - `CONTEXT.md`, `roadmap/slices/README.md` and
     `status/project-state.json` (`nextGoal` per lane) agree; `truth` passes.
8. **Closeout assessment** under
   `roadmap/assessments/std-rewrite-closeout-<date>/`. It records:
   - what was delivered, per sprint and milestone;
   - what was measured (a link to M3);
   - what was deferred, with owners;
   - the substrate budget, the adoption transfers and the nonclaims.

**Compiler work.** None.

**Deletes.** Open statuses of absorbed specs; stale ledger blocker text.

**Migration.** None.

**Landable.** Yes. If DOC-LINT-001 is late, the audits (items 3–6) land first.
The `validated` promotions of item 1 wait for M4.

## Out of scope

- New Std features or public API changes. A missing feature found here is a
  defect of its owning sprint or a follow-up spec.
- Fixing a measured performance gap, unless it is a correctness defect; a gap
  gets a follow-up spec with a hypothesis.
- DOC-LINT-001's own scope: the `doc-lint` command, the D8 gate, the glossary
  and the A10 fixes.
- Std.Runtime's documentation, lint and behavior (the async sprints; SR28).
- Era 1 criteria owned elsewhere: build speed (compiler performance) and the
  flagship's size (FLAGSHIP-001).
- Work of the Era 2 and later owners.

## Acceptance

1. [M1] Every Std-owned row of the criteria table is met by bsum on both
   lanes, each with named passing tests in the receipt. Every other row
   records its current state and owner.
2. [M1] Every bsum option and error path, including the console-write and
   allocation failures, has an end-to-end case with exact stdout, stderr and
   exit status on both lanes.
3. [M1] PAIN-POINTS.md has no entry whose owner landed; every remaining entry
   names a live owner outside the rewrite.
4. [M1] bsum's build-time log has a row for the final Std, cold and warm. The
   "under 5 s warm" row records that measurement against its owner and claims
   nothing.
5. [M2] `PlatformPairingTests` passes on the final tree and refuses its
   seeded unpaired fixture (HAR).
6. [M2] No platform-neutral corpus case carries a target-specific
   expectation, and the whole corpus passes on both lanes.
7. [M2] Every Std package passes its source-free fixture with output equal
   to its source build. A hostile, a stale and a malformed summary of each
   reject with their diagnostics.
8. [M3] The performance report exists with every plan §10 row on both lanes
   (or the stated reason a row could not run), method, host, identities, raw
   data, the compile-time and suite-time histories and the SB15 report.
9. [M3] Every full EXH and stress sweep of Sprints 1–7 ran on the final tree
   and is recorded with its command, seed and outcome. All passed.
10. [M3] No measurement is used as a gate. Each gap has a hypothesis and a
    follow-up spec, and no claim exceeds the data.
11. [M4] `doc-lint` passes over its scope. Every `buk designed` block left in
    `std/` names an owning slice that has not landed.
12. [M4] The Std lint documentation rule passes with no exemption outside
    Std.Runtime. Every such export's example runs as a doc-test on both lanes.
13. [M4] Every Std lint rule's exemption list is empty apart from Std.Runtime
    entries keyed to STD-RUNTIME-001. Export coverage has no uncovered export
    outside Std.Runtime.
14. [M4] `language/normal-buk.md`, `AI.md` and both `buk-stdlib` skills
    contain no old name of the plan §11 rename table and name the source
    profile.
15. [M5] Ledger states and the primitive inventory agree with the receipts.
    Every promotion is named in this sprint's `evidenceClaims`, and no row is
    `validated` without both-lane, source-free and documentation evidence.
16. [M5] The substrate script reproduces every count at `4972dbcc` and at the
    closeout commit when a reviewer reruns it, and the closeout reports both.
17. [M5] Every adoption-list entry is closed or transferred to a named owner
    whose spec lists it. The stand-in marker search finds nothing.
18. [M5] The greenfield search finds zero stale references.
19. [M5] Every absorbed spec has status `done` or `superseded` under the one
    rule, and none is open. The roadmap, finishing map, README, CONTEXT and
    project state agree, and `truth` passes.
20. [M5] The closeout assessment exists.
21. [M5] The audit finds all four must-pass regressions of plan §7.4 (C6, the
    C6 twin, C8 and n9) as corpus cases with their stated outcomes, each
    naming the program it was ported from.

## Test plan

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR + UNIT | bsum's features and its `[test]` overlay on the final Std (Acc 1) | both |
| T2 | ISO + FI | bsum end-to-end goldens for every option and error path; console-write and allocation failures at TEST-POINTS-001 seams (Acc 2) | both |
| T3 | UNIT + HAR | `PlatformPairingTests`, with its seeded unpaired fixture (Acc 5) | both (the HAR fixture on Windows) |
| T4 | COR | the full corpus on both lanes; the header check for target-specific expectations (Acc 6) | both |
| T5 | SF | one `.bki`-only fixture per Std package; hostile, stale and malformed summaries; bsum's source-free build (Acc 7) | both |
| T6 | MEAS | every plan §10 row and each sprint's MEAS rows (Acc 8) | Windows, Linux |
| T7 | EXH + STR | every full sweep that Sprints 1–7 marked for qualification, run manually and recorded (Acc 9). S3 runs only the samples; the full sweep is a recorded qualification run | both |
| T8 | LINT | `doc-lint` over its scope (Acc 11) | Windows |
| T9 | LINT + DOC | the strict documentation rule, doc-tests and export coverage per package (Acc 12–13) | both |
| T10 | HAR | an undocumented export and an uncovered export seeded outside Std.Runtime are refused | Windows |
| T11 | UNIT | ledger and primitive-inventory states against the receipt (`truth` and the inventory test) (Acc 15) | Windows |
| T12 | UNIT | the substrate script at two commits, rerun by a reviewer (Acc 16) | Windows |
| T13 | LINT | the adoption, stand-in and greenfield searches; each seeded stale reference is found (Acc 17–18) | Windows |
| T14 | LINT | `truth` over the roadmap, finishing map, CONTEXT, README and project state (Acc 19) | Windows |
| T15 | LINT | the must-pass regression audit: four corpus cases with their outcomes (21) | Windows |

## Review surfaces

1. **Product evidence** (M1, M2). Spec alignment with the finishing map,
   FLAGSHIP-001, P3 and SB4. The flagship criteria and their evidence, the
   golden matrix, the pain-point reconciliation, platform pairing and
   source-free parity. Strategic maintainability: the pairing test and the
   corpus header check keep parity from drifting. Test adequacy: every option
   and error path, every package's source-free fixture, the hostile summaries.
2. **Measurement and claims** (M3, M5 item 3). Spec alignment with P6, SR3,
   SB9 and SB15. The performance report's method, data and analysis, the
   qualification runs, the substrate script and its counting rules.
   Strategic maintainability: a reproducible method and script. Test
   adequacy: every §10 row and every qualification sweep is present, and no
   claim exceeds its data.
3. **Documentation, ledgers and audit** (M4, M5 items 1, 2 and 4–8). Spec
   alignment with SR1, SR25, SR26, SR28, SB8, SB13 and D8. Owner
   reconciliation, the strict rule and the ratchet closure (gate
   configuration, hence tier C), the guides, ledger and inventory states, and
   the adoption, greenfield and absorbed-spec audits. Strategic
   maintainability: one rule for absorbed specs; Runtime's remaining entries
   kept in one place, keyed to their owner. Test adequacy: the HAR rows and
   the reproducible searches.

## Greenfield

- **Adds:** `PlatformPairingTests` and `tests/platform-exceptions.json`; the
  substrate script and its search list under `tools/`; the performance report;
  the closeout assessment.
- **Deletes:** the absorbed specs' open statuses; emptied ratchet exemption
  entries; stale guide text; remaining bsum workarounds and PAIN-POINTS
  entries whose owners landed. No compiler code (the sprints deleted theirs).
- **Stale references that must reach zero:** the union I4 of every sprint's
  targets and the plan §11 old names, outside `roadmap/history/`,
  `roadmap/assessments/` and the decision log (M5 item 5).

## Identity and ledger delta

| Item | Change | Evidence |
| --- | --- | --- |
| Authenticated identities, trusted roles, grants | none added; none removed here (the sprints removed theirs) | T11 |
| `status/compiler-primitives.json` | final classifications: removed identities gone; each remaining `bootstrap-temporary` identity names its removal owner; each new program primitive present with hostile evidence | T11 |
| `status/stdlib-capabilities.json` | rows promoted to `validated` only under M5 item 1; blocker texts rewritten from absorbed specs to delivering milestones | T3–T5, T9, T11 |
| `status/language-capabilities.json` | rows the sprints touched are checked against their evidence; no new row | T11 |
| `status/project-state.json` | `nextGoal` per lane after the rewrite | T14 |
| Std lint exemption lists | empty except Std.Runtime entries, keyed to STD-RUNTIME-001 | T9, T10 |

## Performance evidence

- **STR gates.** No new gate. Every STR row of Sprints 1–7 runs in this
  sprint's S3 as before.
- **MEAS rows.** All of them, in the M3 report, against STD-HARNESS-001's
  baselines. They are recorded and never gate (P6).
- **Records.** Compile time (bsum warm and cold, Std cold), suite time and
  session imports for the final graph, with the per-sprint histories.

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass.

## Flagship use

This sprint completes the Era 1 flagship criteria on the final Std (M1). It
defers no flagship work: each of Sprints 1–7 landed its own bsum use in the
same publication (P3, consistency #18). The bsum changes here are completion
only: the golden matrix, the two newly exercised error paths, the remaining
pain-point closures, the README stage table and the build-time log row.

## Adoption list

- **Created by this sprint:** none.
- **Closed or transferred by this sprint:** every remaining entry of every
  sprint and readiness spec (M5 item 4), each to its named owner.

## Exit and stop conditions

- **Landable boundaries:** after each milestone. M3 lands as documents. M5's
  audits may land before M4 when DOC-LINT-001 is late, and its `validated`
  promotions follow M4. W4 applies per milestone.
- **Stops:**
  - A correctness defect found in any milestone (a pairing gap, a parity
    difference, a failed qualification sweep, a wrong ledger state) stops the
    sprint. It is repaired in its owning package with a failing-before
    regression before the closeout; this sprint does not work around it.
  - Session imports above 85% of the limit stop the sprint (plan §13).
  - A performance gap does not stop the sprint; it gets a follow-up spec.
  - After two similar failures, trace the facts and change the hypothesis
    (plan §7).
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- **Roadmap:** `roadmap/roadmap.md`, `roadmap/finishing-map.md`,
  `roadmap/slices/README.md`, the absorbed specs' headers,
  `roadmap/assessments/std-performance-<date>/` and
  `roadmap/assessments/std-rewrite-closeout-<date>/`; `CONTEXT.md`.
- **Std and guides:** `std/*.md`, `language/normal-buk.md`, `AI.md`,
  `.claude/skills/buk-stdlib`, `.agents/skills/buk-stdlib`.
- **Flagship:** `dogfood/bsum/README.md`, `dogfood/bsum/PAIN-POINTS.md`,
  FLAGSHIP-001's stage table.
- **Async:** none. The async specs change only through STD-REWRITE-OWNERS-001
  (SR28); Std.Runtime's remaining lint entries name STD-RUNTIME-001 inside
  STD-LINT-001's exemption lists.
- **Tests:** `development/test-affinity.json` for `PlatformPairingTests`.
- **Status:** every `status/*.json` ledger the evidence supports.
