# PERF-IDENTITY-001 member DIAG: completion matrix

Member DIAG of the Sprint 4 integration wave (generation 1). Branch
`slice/perf-identity-001-diag`, base `68061041`. Tasks: T4.11(g) (host child processes
without a console), T4.4 (decision DS1: canonical diagnostic selection), T4.11(f) (the NR1
architecture gate beyond the reflection API). Tier C; review surfaces: diagnostics selection
and test migration; harness gate code; host spawn options.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Design note (Step 0)

### T4.11(g): host child processes without a console

- Owner: `ChildProcess.run` (`src/Buk.Compiler/ChildProcess.fs`), the one spawn owner of every
  redirected tool and measured-program start (linker `NativeBuild` ~675, measured program
  `NativeBuild` ~1165, Clang `FfiBindgen` ~1133). Survey of `ProcessStartInfo`/`Process.Start`
  in `src/`: the only other starts are the client's (`ClientRoute.runOneShot`, inherited
  streams; `HostLaunch`, `DETACHED_PROCESS`), both unchanged; `RequestInputTests` already
  refuses `Process.Start` outside `ChildProcess.fs` (client excluded).
- Change: the option setting of `run` moves into `ChildProcess.prepare request info`
  (internal): `UseShellExecute=false`, the three redirections, **`CreateNoWindow=true`**,
  working directory, environment block, request-PATH resolution. `run` = `prepare` +
  start/drain/wait (unchanged). The one-shot route gets the same flag, so host and one-shot
  children start alike (one route); every child already has redirected output streams and an
  empty closed stdin, so it never needed a console. .NET on Linux ignores `CreateNoWindow` (no
  console concept); the file header says so.
- Test (unit, `RequestInputTests.fs`, existing affinity rule): `prepare` sets
  `CreateNoWindow`, `UseShellExecute=false` and the redirections.
- Pricing (R13, indicative): `scale -Workloads bsum -ViaHost`, N >= 5, interleaved with the
  parent compiler built in the throwaway worktree `F:/Buk-worktrees/perf-s4-diag-exp`
  (`68061041`); `link-execute` and the private-edit total, medians and ranges. Acceptance: host
  `link-execute` within the one-shot band (about 46 ms against about 335 ms).

### T4.4 (DS1): canonical diagnostic selection

Findings (read-only survey; line numbers at `68061041`): no MIR selection uses source position;
the only positional sort is `Diagnostics.order` at presentation, over the witnesses of the one
function the selection already picked.

- **Function order (`MirVerification.verifyScopedWithStructures`).** `effectiveFunctions` is
  `body.Functions` (HIR body order: declared functions in header order, each followed by its
  closures, then witnesses, entry wrappers, cleanups, scalar members) `@ templates @
  applications` (materialization queue order). Selections over it: `cleanupFlowProblem`
  (~1059, `List.tryPick`), the reported problem (~1191, first `SourceViolation`, else first),
  `invalidTransferPlacement` (`MirCleanupVerification` ~1238, `List.tryFind`), MIR059
  (`MirContracts.verifyProgramMetadata` ~3807, `List.find`). Dense FunctionIds and source order
  disagree today (a type method above a free function, conformance methods, closures, generic
  instances), and the list order changes with reuse and parallel binding.
- **New owner `MirDiagnosticOrder`** (new file in `Buk.Mir` before its first user; fsproj and
  `status/compiler-architecture.json` in the same commit): explicit key records and
  comparators, no reflection.
  - `FunctionKey = { Origin: int option; StableKey: string }` from `body.FunctionOrigins`
    (every source body and template has one, `MirLowering` ~6195; a materialized application
    takes its template's origin through `FunctionApplications`). Package-space `Start` order
    equals (ordinal relative path, file-relative offset) order exactly, because
    `PackageSources.create` places members at consecutive bases in ordinal relative-path order;
    after SYNTAX's T4.2 ranges are rebased into package space on retrieval (plan §10.5), so this
    is already the post-T4.2 order. Functions without an origin sort after, by stable key.
  - `PointKey = { BlockPosition: int; Index: int; Rule: string }`: block source position = the
    block's first instruction's `SourcePoints` origin, else the function's origin start
    (§10.5 T4.4); then instruction index; then the rule's diagnostic ID by an exhaustive match.
  - Selection keeps today's class precedence (a `SourceViolation` dominates an
    `InvariantViolation`, documented rationale) and takes the minimum `FunctionKey` within it.
- **Within a function** (explicit comparator where an analysis holds several candidates):
  `Relations` `finalErrors` sorted by an explicit `RelationErrorKey` record (case ordinal by
  exhaustive match, then the numeric payload IDs) instead of `Seq.sortBy string`;
  `BorrowSolve` orders errors, witnesses and the MIR052 demand by `PointKey` through its
  `pointIds` map (also replacing `structuredReports`' `minBy PointId.value`); candidates
  chosen today by `Blocks`/list order or by last write (`MirCleanupVerification` pre-scan
  last-wins, flow post-passes, `BorrowTokenReach.firstSharedWrite`, `RecoveryProblem.setRule`
  last-rule-wins, `BorrowExports` return choice) take the minimum `PointKey`. Early-exit
  worklists (flow fixpoint FIFO, cleanup `drain`, MIR055 `Set<LocalId>` order): QUESTION Q2.
- **SEM080 / SEM385 (R16).** No dense ID is involved: the report is the first growing cycle the
  binder's application worklist detects; roots are appended in binding order (bare-`fails`
  inference rounds, free functions, type methods, interface defaults, conformances; closures
  inline), walked breadth-first in body syntax order, one report per cycle (`claimReport`).
  That is scheduling order. A positional re-sort would change single-error programs (a mutual
  cycle entered from another root reports another site), which DS1 forbids. QUESTION Q3. MIR
  has no growth diagnostic (`MirMaterialization` presumes GR1; the global `mir-work` budget
  names no instance).
- Docs: `compiler/diagnostics.md` gets the selection rule; `compiler/mir.md` one line.
- Tests (new `DiagnosticSelectionTests.fs`, `Slice=mir`, `Category=DiagnosticSelection`, own
  affinity rule): (1) two failing functions whose dense IDs and source order disagree (a type
  method declared above a failing free function; a closure case); (2) inserting a declaration
  earlier leaves the reported error unchanged (comparator); (3) a multi-file package whose
  primary file sorts after another member; (4) one function with two problems whose point
  order differs from discovery order; (5) the `Relations` key on `PointId 9` against
  `PointId 10` (the string order inverts them). Each fails at the parent. Corpus expectations
  change only where DS1 changes them.
- Evidence: whole corpus at parent and head (changed fail expectations counted against the 2%
  KILL: 2,597 fail cases at base, so more than 51 stops the task), full-diagnostics comparison
  (Sprint 3's uncommitted `BUK_DIAG_DUMP` patch and `compare.py`; parent dump from the
  experiment worktree), borrow-matrix sample, `Slice=architecture`, `PerfParity`, mirWork at
  parent and head (selection only; expected unchanged).

### T4.11(f): the NR1 gate beyond the reflection API

- Owner: `Test-Architecture` in `tools/buk.ps1` (`# NR1`), self-tests in
  `Test-ArchitectureSelfTest`. `Get-ArchitectureCode` gains `-KeepLiterals` (comments masked,
  literal text kept); a format-specifier match counts only where the fully masked code is blank
  (inside a literal), so comments never count.
- Patterns: (a) `%A` with flags and width (`%+A`, `%-10A`, interpolated `%A{x}`), per-file
  **exact** counts in `$script:ReflectionFormatDebt` (more is refused as NR1; fewer is refused
  until the list shrinks, so it is shrink-only): 25 occurrences on 20 lines in 14 files at
  `68061041`; (b) `%O`: banned (0 uses); (c) `GetType()`: banned outside the existing
  reflection debt list (`StructuralFingerprint.fs`, 1 use); (d) `string`/`sprintf` as a sort,
  dedupe, group or extremum key (`sortBy string`, `distinctBy string`, ...): banned; the one use
  (`Relations.fs` ~1417) goes with T4.4. Self-test cases per pattern (a rejected addition; an
  accepted comment and plain literal) and the stale-allowlist refusal.
- Residual (QUESTION Q4): `string x` or `x.ToString()` on a union value elsewhere is not
  decidable syntactically. Known sites: `StableIdentity.fs` ~460 (`List.map string` over passing
  modes, inside an identity), `Hir.fs` ~126, `SignatureBinding.fs` ~492, `RuntimePlan.fs`
  ~1520, `SemanticExplanations.fs` ~214/~285, `BorrowDiagnostics.fs` ~40,
  `HirCallContracts.fs` ~2006.
- Docs: the NR1 bullet of `development/fsharp-code-standards.md` (the validation policy does
  not describe the gate).

### Contracts with other members

- SYMBOLS: `FunctionKey.StableKey` reads `MirFunction`'s stable key (QUESTION Q1).
- MIRID: renumbers points and blocks; DIAG's keys use source positions and indexes, never IDs.
- PATH: the `BorrowExports` return choice is in PATH's region (part of Q2).
- FRONT / MIRQ: the R16 outcome (Q3).
- AUDIT: rows the coordinator forwards join the T4.4 table.

### Risks

- Within-function changes move first errors in multi-problem functions; the 2% KILL is counted
  on the whole corpus before any expectation is edited.
- `CreateNoWindow` also applies to the measured program (`NativeBuild` ~1165): the corpus run
  cases and the native suites are the evidence that no program needs a console.

## Matrix

| Row | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| T4.11(g) spawn owner sets `CreateNoWindow` | done | `abbfb5e1`: `ChildProcess.prepare` sets it for every `run` child | |
| T4.11(g) every `ProcessStartInfo` in `src/` goes through the owner | done | grep at `c0d63a65`: compiler spawns `FfiBindgen` ~1133, `NativeBuild` ~675 (linker, start built ~123) and ~1165 (measured program) all call `ChildProcess.run`; the only other starts are the client's one-shot child (`ClientRoute.runOneShot`, shares the user's console by design) and the host launch (`HostLaunch`, `DETACHED_PROCESS`, unchanged per spec) | |
| T4.11(g) unit test: spawn options set no console | done | `RequestInputTests` "a child process starts without a console and with redirected streams"; `FullyQualifiedName~RequestInputTests` 16/16 passed at `abbfb5e1` (the test cannot compile at the parent: `prepare` is new) | |
| T4.11(g) A/B host `link-execute` within the one-shot band | done (indicative, under load) | `scale -Workloads bsum -ViaHost -OrdinaryBuilds`, base `68061041` (experiment worktree) interleaved with head `abbfb5e1`, N=5 each (base r1 failed: another member's host served the base image; replaced by r6), plus head one-shot N=3 in the same window. Host `link-execute` medians (ranges): private-edit base 608.3 (555.0-1038.2) -> head 88.5 (69.0-276.5) ms; cold 551.6 -> 109.6; dependency-warm 610.6 -> 96.9; missing-output 612.5 -> 102.8; public-dependent 673.6 -> 95.1. Head one-shot private-edit `link-execute` 80.4 (72.9-151.3) ms: host is within the one-shot band. Host private-edit total 1445.6 -> 921.2 ms median. Nine writers shared the machine: indicative only | raw in `.buk/perf/ab-g/` (ignored) |
| T4.11(g) Linux: flag inert | done | `ChildProcess.fs` header: .NET ignores `CreateNoWindow` on Linux | |
| T4.4 first failing function by (path, offset, stable key) | implemented-unverified (WIP, unbuilt) | `MirDiagnosticOrder.sortFunctions` at `MirVerification` problem selection | stable key interim per R32/R37: `stableKey` returns "", list order on equal origins; INT swaps in SYMBOLS' `MirFunction.StableKey` text |
| T4.4 explicit within-function comparator | implemented-unverified (WIP, unbuilt) | R33/R42: `RecoveryProblem.setRule` min by PointKey (ties: last wins as before); `BorrowSolve` errors/witnesses sorted by PointKey, structured first conflict minBy PointKey; `BorrowTokenReach.firstSharedWrite` min over per-block firsts; `BorrowExports.irreducibleWitness` returns sorted; flow post-passes rerun in point order only on failure. Early-exit worklists left (R33) | MIR048-050 pre-scan, MIR059, transfer placement, cleanupFlowProblem: invariant-only text (R60), unchanged |
| T4.4 `Relations` explicit key record | implemented-unverified (WIP) | `RelationErrorKey` {Point; Error}, `RelationError.compare` | |
| T4.4 SEM080/SEM385 site selection (R16) | done | R34: no dense ID; today's order recorded canonical in `compiler/diagnostics.md`; test "instantiation growth is reported at one site whatever body enters the cycle": the site is line 4 (`Pong`'s call of `Ping`) when only `Main` requests, when a type member requests `Pong` first and when a free function does; passes at `c0d63a65` | observed: the reported site is the request inside the cycle that crosses the limit, independent of the entering body |
| T4.4 INVARIANT single-error programs unchanged | open | | full-diagnostics comparison |
| T4.4 INVARIANT multi-error changes listed (old and new first error) | open | | |
| T4.4 KILL more than 2% of fail expectations change | open | | 2,597 fail cases at base |
| T4.4 TEST reverse-ID multi-error fixture | done | `DiagnosticSelectionTests` "the first failing function is the first in source order, not in ID order" (type method declared first, numbered after the free function) and "a member file that sorts first reports first" (`src/a.buk` before `src/main.buk`); `c0d63a65` 6/6 passed (`FullyQualifiedName~DiagnosticSelectionTests`); fail-before at `68061041` (copy of the four behavioral tests in a detached worktree): 4 of 4 failed (reported at 462 = `Late`; member file reported `main.buk`; facts label `function FunctionId 1`) | log `.buk/diag-logs/failbefore-68061041.log` (ignored) |
| T4.4 ACCEPTANCE renumbering does not change the reported error | done | "inserting a declaration earlier leaves the reported error unchanged" (adds a free function and a type with a method before the fixture): passes at `c0d63a65`, fails at `68061041` | |
| T4.4 corpus expectations updated only under DS1 | open | | |
| T4.4 mirWork unchanged | open | | parent 5,925,947 |
| T4.11(f) `%A` shrink-only allowlist | open | 25 occurrences, 20 lines, 14 files at `68061041` | |
| T4.11(f) `%O`, `GetType()`, `string` sort keys | open | | |
| T4.11(f) union `ToString`/`string` residual | open | | Q4 |
| T4.11(f) self-test cases (`harness-test`) | done (architecture part) | `profile-step -Step architecture` runs `Test-Architecture` and `Test-ArchitectureSelfTest`: PASS, 61 rejection cases, at `c0d63a65`. Full `harness-test` twice stopped by machine resource failures in unrelated cases (git read-tree 0xC000009A; train case git reset 0xC000012D), infrastructure (R70) | |
| READY `Slice=architecture`, `PerfParity`, corpus, borrow-matrix sample, `check` | open | | |
| R35/H1 StableIdentity passing-mode names | done | `StableIdentity.passingModeName`; `ReflectionTextTests` "callable identities name passing modes as before" (every case, byte-identical to `string mode`) passed at `c0d63a65` | byte-identical; no key change |
| R60/H3 SignatureBinding access kind text | done | `SignatureBinding.accessKindName`; `ReflectionTextTests` "access contract errors name the access kind as before" (all 5 cases) passed at `c0d63a65` | byte-identical |
| R68/H9 TypeDisplay relation fallback | implemented-unverified (WIP) | uses the existing explicit owner `StableIdentity.relationAtom` (ProjectionPresentation.describeRelation already renders through it via ProjectionEncoding), not a move to Buk.Base | listed fallback text change; confirm with full-diagnostics comparison |
| R68/F2 facts borrow function labels | done | `BorrowDiagnostics` emits `function {FunctionId.value}`; `SemanticOperations` replaces the whole label line; test "borrow facts name functions by their source name" passes at `c0d63a65`, fails at `68061041` (label `function FunctionId 1`) | defect fix (DRIVER file, approved). `explain borrow` prints the same labels: `function FunctionId 1` becomes `function 1` (still a dense number: follow-up with F1/F3, explain-borrow is MIRQ's CARRIED query) |
| R60/E4 SEM150 per-syntax choice | implemented-unverified (WIP) | `TypeDefinitions.recursiveTypeProblems` iterates applications sorted by displayed type (stable) | confirm no corpus change |
| R60/F1, F3 | out-of-scope(follow-up: facts concurrency `local#`/`function#` text needs a local-name map; facts output only, R68) | | |
| R60 D1-D5, H2, H5-H7 (not ruled) | out-of-scope(follow-up: fallback render texts D1-D3, synthetic local names `<for:{offset}>` D4 and `$catch{LocalId}` D5, low debt H2/H5-H7; recorded for AUDIT's follow-up list) | | |
| R69 async ABI digest reflective `string` uses | done | named rows of `$script:ReflectiveTextDebt` in `tools/buk.ps1` (`RuntimePlan.fs` 3 rows: body parameter modes, passing, program text; `RuntimePrograms.fs` 6 rows: the three program texts and their block texts); each row's code must still exist; self-test cases "architecture NR1 stale text debt", "architecture NR1 unknown text debt" and a passing fixture row; `profile-step -Step architecture` PASS (61 rejection cases) at `c0d63a65` | follow-up by INT (R69) |
| R62/D17 BKI211, BKI239 | skipped-ruling(R60: invariant-only; BKI211 is a projection VerificationFailed, BKI239 an inconsistent-.bki admission failure; no test or user path) | | |
| T4.11(f) gate code | implemented-unverified (WIP) | `tools/buk.ps1`: `-KeepLiterals`, `$script:ReflectionFormatDebt` (25 uses, 13 files), `Get-ReflectiveFormatCount`, checks in `Test-Architecture`, self-test cases | run `harness-test` and `Slice=architecture` |

