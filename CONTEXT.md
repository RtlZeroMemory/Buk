# Buk session context

> **Borrow closeout (BA5, BA7, BA18).** PR60 merged
> [BORROW-QUALIFICATION-001](roadmap/slices/BORROW-QUALIFICATION-001.md) at
> `6ba26cab`. Its [dated assessment](roadmap/assessments/borrow-qualification-001/README.md)
> preserves the exact supported scope, failed executions and deferred facilities.
> The strict harness is active: `check`, tiered reviews, authentic `validate`
> S3 receipts and `land -Rebase`. PR61 landed
> [CALLABLE-RESULT-BACKING-001](roadmap/slices/CALLABLE-RESULT-BACKING-001.md)
> at `3ea58608`. PR62 landed
> [INFER-MATCH-TUPLE-JOIN-001](roadmap/slices/INFER-MATCH-TUPLE-JOIN-001.md)
> at `50b43756`. PR63 landed at `0cbfa430`, delivering
> [INFER-CALL-ANCHOR-001](roadmap/slices/INFER-CALL-ANCHOR-001.md),
> including the [inline-array contract](roadmap/slices/INFER-ARRAY-DISCOVERY-001.md)
> absorbed by direct owner authorization on 7 October. PR64 landed thunk linkage
> at `a1a919b3` under delegated D07; the original landed-main case
> compiled and executed 42, closing OOS-01. PR65 landed review tiers at
> `4972dbcc` through the strict harness. The
> [ERA1 integration](roadmap/slices/ERA1-INTEGRATION-001.md) lands PR69, PR67,
> PR68, PR70, RECURSIVE-STORAGE-001 and CALLABLE-ENV-DROP-001 as one candidate
> (owner instruction of 8 October). ERA1 landed at `8c1767cb`.
> **The compiler performance pass** ([plan](roadmap/compiler-performance-plan.md), Sprints 1–5:
> PERF-REDUNDANT-001 → PERF-PRODUCTS-001 → PERF-VERIFY-001 → PERF-IDENTITY-001 →
> PERF-PARALLEL-001) lands through PR #78. Sprint 1, PERF-REDUNDANT-001, landed
> at `423a623d` ([sprint record](roadmap/assessments/perf-redundant-001/README.md); timing gates
> measured under decision GT1). Sprint 2, PERF-PRODUCTS-001, landed
> ([sprint record](roadmap/assessments/perf-products-001/README.md): early cutoff, prepared Std,
> completed-link receipts, the compile host `bukc-host` and its client `bukc`; timing gates
> measured after landing). Sprint 3, PERF-VERIFY-001, landed at `2f25b663`
> ([sprint record](roadmap/assessments/perf-verify-001/README.md): Production verifies MIR once at
> SemanticGeneric with Paranoid and Shadow modes for tests and S3, defer, reclaim and await facts at
> SemanticGeneric, dense analysis state, APPFACTS1 and CONFREF1; gate measured after landing
> under decision GT3, every row met except mirWork, carried to PERF-IDENTITY-001);
> Sprint 4, PERF-IDENTITY-001, lands through owner merge of [PR77](https://github.com/RtlZeroMemory/Buk/pull/77)
> ([sprint record](roadmap/assessments/perf-identity-001/README.md): exact stage-1 body replay,
> MIR query families and priced carries). Final pre-check, three Tier C reviews and S3
> (11,067/11,067) passed on code candidate `a0be1b5c`; GT4 was measured there, and its misses
> (host 50k and bsum edit, M5 pathology, the 50-cycle heap) are carried to PERF-PARALLEL-001
> T5.4/T5.5/T5.7/T5.8. A post-review fix round removed the one-shot MIR family overhead. These
> landed-through texts describe the state after owner merge. Sprint 5, PERF-PARALLEL-001, lands through owner merge of
> [PR #78](https://github.com/RtlZeroMemory/Buk/pull/78) ([sprint record](roadmap/assessments/perf-parallel-001/README.md):
> one worker budget, parallel body binding, MIR by component and function, native emission per stable partition with a
> partition object cache). S3 passed (11,474/11,474) on code candidate `62af509a0`. GT5 was measured there
> ([gate](roadmap/assessments/perf-parallel-001/gate.md)): mirWork stayed exact and a one-body edit re-emits one partition;
> the end-state timing targets, S3 ≤ 16 min and the heap criterion are missed and carried. It is the plan's last sprint;
> its priced remainders are follow-up slices in lane C.
> [BUILD-RUNTIME-PATCH-001](roadmap/slices/BUILD-RUNTIME-PATCH-001.md) landed (lane H: the patched runtime pack).
> **The [Final Borrow Checker plan](roadmap/borrow-final-plan.md) has landed** (Sprints 1-5, decisions FN1–FN7):
> [BORROW-BASELINE-001](roadmap/slices/BORROW-BASELINE-001.md) (census, gate table, memory-error oracle),
> [BORROW-CORE-001](roadmap/slices/BORROW-CORE-001.md) at `6560eba58`, and
> [BORROW-WITNESS-001](roadmap/slices/BORROW-WITNESS-001.md), [BORROW-PRECISION-001](roadmap/slices/BORROW-PRECISION-001.md)
> and [BORROW-QUALIFY-001](roadmap/slices/BORROW-QUALIFY-001.md) at `819d2461c` via
> [PR #85](https://github.com/RtlZeroMemory/Buk/pull/85) (one integration,
> [BORROW-FINAL-INTEGRATION-001](roadmap/slices/BORROW-FINAL-INTEGRATION-001.md); S3 stdlib-core passed). The
> [dated record](roadmap/assessments/borrow-qualify-001/README.md) (all exit gates open; no qualification claimed)
> holds the gates' executed results and the named limits. **Next work: [BORROW-CLOSEOUT-002](roadmap/slices/BORROW-CLOSEOUT-002.md)**, landing as Stage 0 of
> [BORROW-FOUNDATION-001](roadmap/slices/BORROW-FOUNDATION-001.md) (the October 2026 [borrow audit](roadmap/assessments/borrow-audit-2026-10/README.md):
> every one of the sprint's 22 accepted-wrong-code defects is on main today, subject to LANDING L-0 replication; FOUNDATION-1/8/9 owner-decided 2026-10-26, serial execution), the close-out
> sprint for every carried residual; the full Std rewrite follows the cemented [Std rewrite plan](roadmap/stdlib-rewrite-plan.md):
> [STD-REWRITE-OWNERS-001](roadmap/slices/STD-REWRITE-OWNERS-001.md) (documents) is serialized after Stage 0 and Std code starts
> at qualification T; today's `lib/` Std is replaced by it (FOUNDATION-8 as amended, superseding CLOSEOUT-NEXT2). The [roadmap](roadmap/roadmap.md) owns the full order.

Read this first in every session. It is short on purpose. It points to the
owners; it does not replace them.

## What Buk is

A native systems language (no GC, LLVM backend) whose compiler is written in
F# (`src/`, ~168K lines) and whose standard library is written in Buk (`lib/`).

Its core semantics:
- ownership modes: Look / Change / Take, with visible `change`/`take` at call
  sites;
- lifetime-free borrowing (inferred in bodies, finite relation facts at
  boundaries);
- explicit allocator destinations (`in storage: Allocator`, `in: arena`);
- linear resources (`use`, `@cleanup`, fallible `Finish`);
- typed failure (`fails E`, `catch`, `attempt`, `try`);
- inferred execution with explicit `await`;
- one Iterator protocol.

The semantic core is mature. The ordinary-program surface is not. Packages are
multi-module (every `.buk` file under `package.root` is a module). Literal
patterns of every integer width and Rune, and standard input, landed in wave 2.
PR67 landed pattern alternatives, literal text constants, the canonical
prelude `Result`, value `if`, block arms, empty products, discard and fallible
Main. Missing today:
- number parsing (PARSE-001);
- HashMap and Arena;
- a Buk test framework;
- a formatter and an LSP.

FLOAT-001 / INTERP-001 landed IEEE `f32`/`f64`, static float formatting and
typed `$"…"` interpolation (`WriteFormat`, `AppendFormat`, `String.Format` with
named storage); the [acceptance manifest](roadmap/assessments/float-interpolation-001/README.md)
and [completion matrix](roadmap/assessments/float-interpolation-001/completion-matrix.md)
record the finite scope and evidence. Linux native execution is not claimed.
Generic noalloc inference and Rift report adoption stay with
GENERIC-EFFECT-001.

ERROR-COMPOSE-001 (PR70, with DERIVE-001, TRY-MARKER-001 and EXEC-ERGO-001)
landed failure sets (`fails A | B`, bare private `fails`), derived `From`,
`Eq`, `Hash` and `Ord`, the visible `try` marker on every propagating call
(`try for` over a failing iterator) and `await` elision for Direct calls.
RECURSIVE-STORAGE-001 landed cleanup for self-owning types, and
CALLABLE-ENV-DROP-001 landed callable environment reclaim and `must_drop`
callables. The [integration record](roadmap/assessments/era1-integration-001/integration-record.md)
holds the conflict decisions and the bugs the wave fixed.

## Where truth lives

| Question | Owner |
| --- | --- |
| What to work on next | [roadmap/roadmap.md](roadmap/roadmap.md) (Delivery order, then lanes), [roadmap/finishing-map.md](roadmap/finishing-map.md) (big picture) and [roadmap/slices/](roadmap/slices/README.md) (one spec per slice) |
| Has this been decided? | [development/decision-log.md](development/decision-log.md) |
| What the language means | `language/*.md` ([constitution](language/constitution.md) first) |
| Meta architecture and implementation sequence | [language contract](language/metaprogramming.md), [examples](language/meta-examples.md), [Era 2–4 delivery and slices](roadmap/meta-architecture-freeze.md) (accepted design; implementation evidence stays in the ledgers) |
| What is implemented and evidenced | `status/*.json` (capability ledgers, architecture, primitives) |
| How to write Buk | [development/buk-code-standards.md](development/buk-code-standards.md), [AI.md](AI.md); Std also [buk-stdlib-code-standards.md](development/buk-stdlib-code-standards.md) |
| How to write compiler F# | [development/fsharp-code-standards.md](development/fsharp-code-standards.md) |
| How slices are reviewed and landed | [slice review policy](development/slice-review-policy.md), [validation policy](development/validation-policy.md), [agent workflow](development/agent-workflow.md) |
| How to orchestrate parallel writers and integrate a wave | [orchestration](development/orchestration.md) (integration branch by default) |
| Why the order changed on 2026-09-24 | [assessment](roadmap/assessments/buk-critical-analysis-2026-09-24.md) |

## Lanes (catalogue; priority by the Delivery order, SQ1; parallel waves, SQ2)

| Lane | Next slice |
| --- | --- |
| L1: language surface and packages | [MODULES-003](roadmap/slices/MODULES-003.md) (PR67 landed TEXT-CONST-001, PRELUDE-RESULT-001 and SYNTAX-ERGO-001) |
| L2: types and data | [NEVER-VALUE-001](roadmap/slices/NEVER-VALUE-001.md) (PR67 landed PATTERN-ALTERNATIVE-001) |
| S: standard library in Buk | [TEXT-DEBUG-001](roadmap/slices/TEXT-DEBUG-001.md), a readiness row of the [Std rewrite plan](roadmap/stdlib-rewrite-plan.md); the plan's documents slice [STD-REWRITE-OWNERS-001](roadmap/slices/STD-REWRITE-OWNERS-001.md) is serialized after Stage 0 and its code starts at BORROW-FOUNDATION-001's qualification T (FOUNDATION-8 as amended) |
| M: Std system layer (Sys, Platform, IO, Sync, Thread, Runtime) | [FILE-ERROR-KIND-001](roadmap/slices/FILE-ERROR-KIND-001.md) |
| C: compiler core | [BORROW-CLOSEOUT-002](roadmap/slices/BORROW-CLOSEOUT-002.md) landing as Stage 0 of [BORROW-FOUNDATION-001](roadmap/slices/BORROW-FOUNDATION-001.md) (the audit's plan as amended: serial execution, contract, catalog, generator, one owner per judgment, verifier gates, qualification T starts the full Std rewrite, then the carried rows), the borrow close-out sprint (the [Final Borrow Checker plan](roadmap/borrow-final-plan.md), Sprints 1-5, landed; Sprints 3-5 at `819d2461c` via PR #85; [MEMORY-SAFETY-003](roadmap/slices/MEMORY-SAFETY-003.md) landed via PR66) (PR65 review tiers landed; [RECURSIVE-STORAGE-001](roadmap/slices/RECURSIVE-STORAGE-001.md) and [CALLABLE-ENV-DROP-001](roadmap/slices/CALLABLE-ENV-DROP-001.md) landed with the ERA1 wave) |
| G: generics and iterator foundation | [CONST-HEAD-DISPATCH-001](roadmap/slices/CONST-HEAD-DISPATCH-001.md) (PR63 delivered call anchors and inline arrays) |
| H: harness, tests and tooling | [HARNESS-TRAIN-002](roadmap/slices/HARNESS-TRAIN-002.md) ([BUILD-RUNTIME-PATCH-001](roadmap/slices/BUILD-RUNTIME-PATCH-001.md) first, see the delivery order) |
| F: flagship application | [FLAGSHIP-001](roadmap/slices/FLAGSHIP-001.md): `dogfood/bsum` stage 0 landed (file summaries, five modules); friction in [PAIN-POINTS](dogfood/bsum/PAIN-POINTS.md) |

Delivery mode: the Delivery order in the [roadmap](roadmap/roadmap.md) is the
priority order, with the [finishing map](roadmap/finishing-map.md) as the big
picture (decision SQ1). The owner re-enabled parallel work (decision SQ2);
wave 3 and the borrow stories/fix round through PR60 have landed. PR61 landed the RR45 and loaded timeout closeout at `3ea58608`; PR62 landed the nested tuple/match prerequisite at `50b43756`. PR63 landed INFER-CALL-ANCHOR-001 including the owner-authorized inline arrays at `0cbfa430`. PR64 landed CALLABLE-THUNK-LINK-001 at `a1a919b3` under delegated D07 (no passing S3 receipt); its original landed-main case is `ok`, compile0/native42, closing OOS-01. PR65 landed REVIEW-TIERS-001 at `4972dbcc`. The ERA1 integration (ERA1-INTEGRATION-001) lands PR69, PR67, PR68, PR70, RECURSIVE-STORAGE-001 and CALLABLE-ENV-DROP-001 together; MEMORY-SAFETY-003 is current. Subsequent slices use the restored strict gates. The table above names each lane's first
queued slice; the roadmap's Delivery order sets cross-lane priority.
The owner's rulings of 25 September 2026 (OG1,
OD1–OD10, OC1–OC14, OD2b, SQ1, SQ2) and of 26 September 2026 (SX1, LA1,
BM1, RT1, NR1) are reflected in the specs; read the row
for your slice.

Parked: DIST-001 (source-free distribution, formerly "D10"), BKI-INFERENCE-001, SCALAR-002 (i128/u128),
COMPILER-PERF-001 scorecard (see the roadmap's "Parked and frozen" table).

## Slice workflow

Command reference: `pwsh ./tools/buk.ps1 help`.

```powershell
pwsh ./tools/buk.ps1 context                      # where am I, what changed, tier, affected tests
pwsh ./tools/buk.ps1 slice-start -SliceId SCALAR-001  # worktree ../Buk-worktrees/scalar-001, branch slice/scalar-001
# implement in the new worktree
pwsh ./tools/buk.ps1 build                        # verified Release build: reuse, changed projects, or full
pwsh ./tools/buk.ps1 test -Affected               # tests mapped from changed paths
pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"   # file-based corpus (tests/corpus)
pwsh ./tools/buk.ps1 format                       # Fantomas for F#
pwsh ./tools/buk.ps1 check                        # pre-review: truth+links, format -Check, build, architecture, locks, diff --check
pwsh ./tools/buk.ps1 slice-pr                     # push branch + draft PR
# reviews per tier → fixes → final clear reports → review JSON
pwsh ./tools/buk.ps1 identity                     # candidate identity (and patch identity) for the review JSON
pwsh ./tools/buk.ps1 grants                       # Std authority grants for this checkout (-Manifest <buk.toml> for others)
pwsh ./tools/buk.ps1 validate -Profile stdlib-core -ReviewReport .buk/reviews/<slice>/review.json  # waits for the S3 slot
pwsh ./tools/buk.ps1 land -Rebase -Receipt <receipt.json> # rebase with carry-over, fast-forward origin/main
```

- **One root per invocation.** Run a worktree's own `pwsh ./tools/buk.ps1` from
  inside that worktree. The harness refuses to run from any other worktree,
  and test evidence must name this worktree's test assembly
  ([build and test evidence](development/validation-policy.md#build-and-test-evidence)).
- **S3 slot.** `validate` holds the clone's S3 slot, so only one full suite
  runs at a time across all worktrees. `slot` shows the holder, and the slot
  frees when its holder process exits.
- **Rebase carry-over.** `land -Rebase` keeps the reviews when upstream touched
  no slice path. It reruns only the cheap checks when upstream changed only
  inert documents
  ([validation policy](development/validation-policy.md#rebase-carry-over)).
  Otherwise it reruns the full profile inside `land`.
- **Docs-only slices** use `validate -Profile docs`: only truth (ledgers, lane
  tables, agent guides, links, anchors) and diff-check, no build, tests or S3 slot. Every changed
  path must be docs-eligible
  ([docs profile](development/validation-policy.md#docs-profile)); `validate`,
  `land` and `publish` refuse it otherwise. The review tier is unchanged.
- **Harness only.** Agents publish only through the receipt-enforcing harness
  workflow (`pwsh ./tools/buk.ps1 …`: `slice-pr`, `validate`, `land`, `train`,
  `publish` from the main checkout), never with direct publication commands;
  the one direct push is the one the harness prints for your own `slice/<id>`
  branch (OD10).
- **Merge train** (when the coordinator runs one): `train-enqueue -Profile <p>`
  `-ReviewReport <review.json>` queues a reviewed slice; `train` lands the queue
  with one full S3 on the combined tree; a red S3 moves neither main nor the queue (apart from members already ejected). Slices that
  touch `tools/`, the profiles, the validation policy, the code standards or shared
  build definitions land solo ([merge train](development/validation-policy.md#merge-train)).
  The train exists but has not yet run on real slices; `land -Rebase` stays the
  default.

- Review tiers (the harness computes the floor from changed paths):
  - A: docs, tests, roadmap; one reviewer.
  - B: most compiler and Std code, and agent configuration
    (`.claude/settings.json`); one final reviewer, no mandatory pre-review.
  - C: language semantics, projection/ABI/LLVM/borrow, unsafe Std, all of
    publication/evidence gate code; three reviewers on distinct named surfaces.
    Measurement tools and proven non-gate harness edits are A. The review policy
    owns the conservative table and mixed-script proof.
- Split a slice that is not clear after two review rounds or twelve hours.

## Rules that bite

- **Greenfield.** One production owner per concern. Delete what you replace; no
  compatibility shims or parallel routes ([greenfield rules](development/greenfield-rules.md)).
- **Fix owners, not symptoms.** Trace the invariant, repair the owning mechanism,
  and add a regression that fails before the fix.
- **F#.**
  - Every file starts with a `What this file is / What it does / Why and how`
    header.
  - FS1182 (unused bindings) is an error.
  - Format with Fantomas (`buk.ps1 format`).
  - New files go into the fsproj compile order *and*
    `status/compiler-architecture.json`.
- **Buk source.**
  - Name-first declarations: `value: T`, `in storage: Allocator`.
  - Visible `change`/`take`.
  - No invented syntax (`if let`, `?`, …).
  - Std numeric literals other than 0/1/2 need named constants (D5).
  - One module per file; declarations are module-private unless `internal`
    (package-wide) or `export`; each module imports what it uses. Target-only
    files are listed with `[source.targets."<triple>"] paths = [...]`.
- **Std program (SB1–SB15 in the decision log).**
  - The compiler owns machine concepts and proofs; Std owns data structures and
    policy. The package chain is in [package architecture](std/package-architecture.md).
  - A language slice that changes an idiom migrates `lib/`, `dogfood/` and
    `tests/` itself (SB7).
  - A Std stand-in for an unimplemented feature goes on that feature slice's
    adoption list, never in a TODO comment (SB8).
  - Generic Std code is a thin shell over non-generic cores (SB15). The capacity
    rule no longer gates Std slices that add generic code (both halves landed).
- **Truth.** Capability `state` changes need passing evidence tests. Designed is
  not implemented. Never claim what did not run.
- **Tests.**
  - Every language or Std change adds corpus cases (`tests/corpus/`, see its
    README).
  - The full suite takes about 37–38 compute-minutes at full power (measured;
    the corpus runs in sixteen parallel shards). Run it at S3 or as one
    coordinator-authorized pre-check, not in the inner loop.
  - Every new F# test file needs a narrowing `development/test-affinity.json`
    rule. `truth`, and so `check` and every profile, refuses a test file
    without one.
- **Native builds of Std-dependent programs need an authority grant.** Tests grant
  automatically. `pwsh ./tools/buk.ps1 grants` issues the Std grants a checkout
  needs (the numeric-policy step of `validate` fails without them), and
  `grants -Manifest <buk.toml>` does the same for one program: it builds the
  program (`bukc build --locked`) and passes only when that build succeeds, so
  any other diagnostic fails it, named. Re-lock an edited program first
  (`locks -Apply`). By hand:
  `bukc authority grant buk.toml Buk.Std.Kernel …` once per new graph; the
  compiler names the command. An edit of an application's own source keeps its
  grant when the application requests no authority (decision F3); an application
  that declares a builtin protocol name (for example `Option`) still counts as a
  requester (GRANT-SCOPE-001 lists the open cells).
- **Disk.** Test artifacts accumulate under `.buk/test-artifacts`. Run
  `pwsh ./tools/buk.ps1 clean` (dry run) and `clean -Apply` when needed.
- **Parallel lanes share one CPU.** Keep heavy runs focused. `validate` serializes
  full suites through the clone's S3 slot; use one clone (with worktrees) per
  machine.

## Vocabulary you will meet

| Term | Meaning |
| --- | --- |
| `.bki` | The projected public interface of a compiled package; used for source-free imports. |
| S0–S3 | Validation stages: inner loop (S0), `check` checkpoint (S1), conditional lanes (S2), terminal profile run with receipt (S3). |
| Receipt | The JSON produced by S3 that binds candidate identity, results and reviews; `land`/`publish` consume it. |
| Authority / grant | Build-graph permission for raw FFI, trusted primitives and canonical Std semantics; DPAPI-signed per machine. |
| Admission | Code or an artifact accepted by a verifier (not the feature-process sense). |
| Projection | Exporting public facts into `.bki`. |
| Capsule | A generic body shipped inside `.bki` for source-free instantiation. |
