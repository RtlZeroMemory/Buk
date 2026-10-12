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
  - `PointKey = { BlockPosition: int; Index: int; Rule: int; Block: int }`: block source position = the
    block's first instruction's `SourcePoints` origin, else the function's origin start
    (§10.5 T4.4); then instruction index; then the rule's rank by an exhaustive match (as built: conflicts at the point before crossings, escapes and contract problems; see the T4.4 rows).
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
| T4.4 first failing function by (path, offset, stable key) | done | `MirDiagnosticOrder.functionKey`/`sortFunctions` at `MirVerification.verifyScopedWithStructures` (source class first, then the least key); tests "the first failing function is the first in source order, not in ID order", "a member file that sorts first reports first" (pass at `a210b9e2`, fail at `68061041`); corpus `generic-guard-across-await` now reports `Cross` (declared first) | stable key interim per R32/R37: `stableKey` returns "", list order on equal origins (marked interim in code); INT swaps in SYMBOLS' `MirFunction.StableKey` text |
| T4.4 explicit within-function comparator | done | `MirPointKey` (block position, index, rule rank, block); R33/R42: `RecoveryProblem.setRule` keeps the least key (ties: the later record, as before); `BorrowSolve.inPointOrder` orders errors and witnesses (stable, solver order breaks ties), structured first conflict min by key; `BorrowTokenReach.firstSharedWrite` min over per-block firsts; `BorrowExports` irreducible witness sorted; flow post-passes rerun in block order only on failure. Early-exit worklists left (R33). Rule rank (`ruleRank`, exhaustive): first build ranked by case name, which picked escapes over conflicts at one point (20 corpus expectation changes); the second by declaration order (21); the kept rank puts conflicts at the point first (write authority, borrow, argument, access), then crossings, escapes, relation and contract problems (6 changes). Test "recovery rules keep the least point and rule rank in either order" | MIR048-050 pre-scan, MIR059, transfer placement, cleanupFlowProblem: invariant-only text (R60), unchanged |
| T4.4 `Relations` explicit key record | done | `RelationErrorKey` {Point; Error}, `RelationError.compare`; `finalErrors` sorts with it (no `sortBy string`); test "relation errors order by point number, not by text" passes at `a210b9e2` | the textual order put `PointId 10` before `PointId 9`; within one point loans compare numerically (function-local) |
| T4.4 SEM080/SEM385 site selection (R16) | done | R34: no dense ID; today's order recorded canonical in `compiler/diagnostics.md`; test "instantiation growth is reported at one site whatever body enters the cycle": the site is line 4 (`Pong`'s call of `Ping`) when only `Main` requests, when a type member requests `Pong` first and when a free function does; passes at `c0d63a65` | observed: the reported site is the request inside the cycle that crosses the limit, independent of the entering body |
| T4.4 INVARIANT single-error programs unchanged | done | every changed selection is a minimum over two or more candidates (functions, rules, solver errors, witnesses), so a single candidate is chosen unchanged; the full-diagnostics comparison changed only programs with several candidates (list below: two functions, two rules, two conflicting loans or witnesses at one point, or two failing points) | |
| T4.4 INVARIANT multi-error changes listed (old and new first error) | done | full-diagnostics comparison (R59 tool) `68061041` vs `a210b9e2`: corpus 4,756 cases, 45 changed outputs; matrix sample 3,005 cases, 48 changed; 0 cases only on one side; list in "DS1 change list" below | dumps and `compare-v3.md` in `.buk/int-diag`, `.buk/diag-logs` (ignored) |
| T4.4 KILL more than 2% of fail expectations change | done (not hit) | 6 of 2,597 corpus fail expectations change (0.23%; limit 51); 45 full outputs change (1.73%) | plus 1 matrix-sample verdict (`g4a2/w5`) |
| T4.4 TEST reverse-ID multi-error fixture | done | `DiagnosticSelectionTests` "the first failing function is the first in source order, not in ID order" (type method declared first, numbered after the free function) and "a member file that sorts first reports first" (`src/a.buk` before `src/main.buk`); `c0d63a65` 6/6 passed (`FullyQualifiedName~DiagnosticSelectionTests`); fail-before at `68061041` (copy of the four behavioral tests in a detached worktree): 4 of 4 failed (reported at 462 = `Late`; member file reported `main.buk`; facts label `function FunctionId 1`) | log `.buk/diag-logs/failbefore-68061041.log` (ignored) |
| T4.4 ACCEPTANCE renumbering does not change the reported error | done | "inserting a declaration earlier leaves the reported error unchanged" (adds a free function and a type with a method before the fixture): passes at `c0d63a65`, fails at `68061041` | |
| T4.4 corpus expectations updated only under DS1 | done | `a210b9e2`: `generic-guard-across-await` SEM349 27:5 -> 20:5 (first failing function); `carrier-change-rearranges-field` and `-live` SEM351 16:5 -> 14:5, `carried-loan-change-to-change-swap` SEM351 10:71 -> 10:64, `copy-environment` SEM354 9:5 -> 9:19 (least point); `g4a2-w5-change-mutview-param-reassigned-field-store` corpus and matrix SEM202 (10:53) -> SEM351 (10:40) (least point). Whole corpus at `a210b9e2`: `Category=Corpus` 4,784/4,784 passed; `Category=BorrowMatrixSample` 4/4 passed | no line moved (header edits keep line numbers) |
| T4.4 mirWork unchanged | done | `numeric-policy -Strict` at `a210b9e2` (after `grants`): mirWork 5,925,947 = parent; distinctMirWork 1,102,345 | keys are built only when a selection compares candidates |
| T4.11(f) `%A` shrink-only allowlist | done | `$script:ReflectionFormatDebt`: 25 uses in 13 files (exact per file; stale and unknown rows refused); live check passes at `c0d63a65` | the `Relations` `string` sort and the `TypeDisplay` `%+A` fallback are gone |
| T4.11(f) `%O`, `GetType()`, `string` sort keys | done | refused by `Test-Architecture` (`%O` anywhere, `GetType()` outside the reflection debt sources, `sortBy`, `sortByDescending`, `distinctBy`, `groupBy`, `countBy`, `minBy`, `maxBy` over `string` or `sprintf`); self-test cases per pattern | |
| T4.11(f) union `ToString`/`string` residual | out-of-scope(R35: needs types; type-aware IL check is a follow-up; known sites forwarded to AUDIT) | R69: the async ABI digest's uses are named rows | |
| T4.11(f) self-test cases (`harness-test`) | done | `harness-test` at `5a4142c3`: PASS harness-self-test, architecture self-test 61 rejection cases (through heavy.ps1). Two earlier runs stopped on machine resource failures in unrelated cases (git read-tree 0xC000009A; train case git reset 0xC000012D): infrastructure (R70) | |
| READY `Slice=architecture`, `PerfParity`, corpus, borrow-matrix sample, `check` | done | at `5a4142c3`: `Category=Corpus` 4,784/4,784; `Category=BorrowMatrixSample` 4/4; one selection of `Slice=architecture`, `PerfParity`, `FactProducerGate`, `PrimitiveInventory` and `DiagnosticSelectionTests`: 225/225; `DiagnosticSelectionTests`, `ReflectionTextTests`, `RequestInputTests`, `MirBorrowTests`: 78/78 (at `a210b9e2`); `check` see the READY event | FactProducerGate first failed on `solveBoundaryLoans` size; fixed by the `inPointOrder` helper (no allowlist change) |
| R35/H1 StableIdentity passing-mode names | done | `StableIdentity.passingModeName`; `ReflectionTextTests` "callable identities name passing modes as before" (every case, byte-identical to `string mode`) passed at `c0d63a65` | byte-identical; no key change |
| R60/H3 SignatureBinding access kind text | done | `SignatureBinding.accessKindName`; `ReflectionTextTests` "access contract errors name the access kind as before" (all 5 cases) passed at `c0d63a65` | byte-identical |
| R68/H9 TypeDisplay relation fallback | done | the fallback renders through the existing explicit owner `StableIdentity.relationAtom` (R68 amended by the coordinator: no Buk.Base move); no corpus output changed (comparison above: no SEM case with a relation fallback text) | fallback text changes from F#'s `%+A` layout to the atom rendering (unreached) |
| R68/F2 facts borrow function labels | done | `BorrowDiagnostics` emits `function {FunctionId.value}`; `SemanticOperations` replaces the whole label line; test "borrow facts name functions by their source name" passes at `c0d63a65`, fails at `68061041` (label `function FunctionId 1`) | defect fix (DRIVER file, approved). `explain borrow` prints the same labels: `function FunctionId 1` becomes `function 1` (still a dense number: follow-up with F1/F3, explain-borrow is MIRQ's CARRIED query) |
| R60/E4 SEM150 per-syntax choice | done | `TypeDefinitions.recursiveTypeProblems` iterates applications sorted by displayed type; the comparison shows no SEM150 case changed | |
| R60/F1, F3 | out-of-scope(follow-up: facts concurrency `local#`/`function#` text needs a local-name map; facts output only, R68) | | |
| R60 D1-D5, H2, H5-H7 (not ruled) | out-of-scope(follow-up: fallback render texts D1-D3, synthetic local names `<for:{offset}>` D4 and `$catch{LocalId}` D5, low debt H2/H5-H7; recorded for AUDIT's follow-up list) | | |
| R69 async ABI digest reflective `string` uses | done | named rows of `$script:ReflectiveTextDebt` in `tools/buk.ps1` (`RuntimePlan.fs` 3 rows: body parameter modes, passing, program text; `RuntimePrograms.fs` 6 rows: the three program texts and their block texts); each row's code must still exist; self-test cases "architecture NR1 stale text debt", "architecture NR1 unknown text debt" and a passing fixture row; `profile-step -Step architecture` PASS (61 rejection cases) at `c0d63a65` | follow-up by INT (R69) |
| R62/D17 BKI211, BKI239 | skipped-ruling(R60: invariant-only; BKI211 is a projection VerificationFailed, BKI239 an inconsistent-.bki admission failure; no test or user path) | | |
| T4.11(f) gate code | done | `tools/buk.ps1`: `Get-ArchitectureCode -KeepLiterals`, `$script:ReflectionFormatDebt`, `$script:ReflectiveTextDebt`, `Get-ReflectiveFormatCount`, checks in `Test-Architecture`; `fsharp-code-standards.md` NR1 bullet | |
| r1 F1 NR1 key forms | done | `Test-ReflectiveTextKey`: bare key, `_.ToString()`, any `string`/`sprintf`/`.ToString` inside a parenthesized key argument or lambda (`sortWith` included; `: string` and `<string>` type annotations excluded, found live in `CompilationHost.fs`), and `map string` / `map (sprintf ...)` followed by `sort`, `sortDescending`, `sortWith`, `distinct` or `Set.of*`; `%` runs count by parity (`"%%%A"` caught, `"%%%%A"` not). Ten new rejection self-tests (architecture self-test 61 -> 71 cases) and passing fixture lines (keyed lambda over a number, `map String.length` then sort, an annotated comparer, a double escape); the standards bullet names exactly these forms and leaves named-helper keys to review | live tree: no new use found |
| r1 F2 block-position key | done | "point keys follow block source position, not block numbering" (loop exit block numbered before the body): fails with the block position reverted (pointKey ignoring positions), passes at head | revert run `.buk/diag-logs/revert3.log` |
| r1 F2 solver witness order | done | "the solver's first witness is the least point" (the corpus `nested-let-array-loop-escape` program): fails with `BorrowSolve.inPointOrder` reverted alone (revert2), passes at head. Diagnostics at different positions are ordered by position downstream, so only the choice among witnesses at one point is observable | the 11 corpus outputs that change with the four sites reverted are all witness choices or the `g9b-esc-loop-span-return` position |
| r1 F2 shared-write and irreducible-return witnesses | done | corpus `fail/diagnostics/ds1-shared-write-loop-before-tail.buk` (SEM202 @ 13:37, the write in the loop) and `ds1-irreducible-return-loop-before-tail.buk` (SEM410 @ 16:21, the return in the loop): both fail with the four selection sites reverted (revert1) and with the block position reverted (revert3), pass at head | |
| r1 F2 SEM150 least displayed application | done | "recursive storage reports the least displayed application at one syntax" (`Pair[Zed, Alpha]` and `Pair[Alpha, Zed]`, one report naming `Tree[Alpha]`): the `Zed, Alpha` case fails with the `TypeDefinitions` sort reverted (revert1) | the other order passes either way (type order already agrees) |
| r1 F2 flow post-pass rerun | out-of-scope(no source program: the only user rule the post-passes record, MIR057 / SEM352, is unreachable from source (`NativeExecutionTests` ~886 pins that); every other post-pass problem is invariant text, so the rerun only orders internal compiler errors; canonical-by-construction per R33) | | comment tightened (r1 F5) |
| r1 F3 interim ties | done | `compiler/diagnostics.md` names both interim exceptions: equal-origin functions keep list order until INT swaps in `MirFunction.StableKey` (R32/R37); SEM150 applications with equal displayed text keep type order | integration row: INT swaps the stable key and decides whether SEM150 ties need a key below the displayed text (a dense ID inside displayed text, R43a `Closure{TypeId}`, orders by that number's text) |
| r1 F4 relation text owner | done | `RelationAtom` (Buk.Base `BoundaryRelations.fs`: `ofPlace`, `ofEvent`, `render`) is the one explicit renderer (R68's original placement: `StableIdentity` is internal to Buk.Semantics and unreachable from MIR and the compiler); `StableIdentity`'s copies are deleted; `StableIdentity.relationHash`, `ProjectionEncoding` (aliases), `TypeDisplay`, `BorrowDiagnostics` (expansion and normalized truth) and `SemanticExplanations` (associated relation contracts) call it. Identity and projection bytes unchanged (same function; `PerfParity` passes). Output change, explain and facts only: `normalized truth` lines and `expansion =` read `shared|o|p0` instead of `SharedBorrow ({ Root = ResultRoot ... })`; associated relation contracts in semantic explanations likewise; test asserts the atom text | |
| r1 F5, F6 | done | flow rerun comment states what the code does; `pointOrder` inner bindings renamed; header line on imported and capsule template origins | no behavior change |
| r1 evidence | done | at the fix commit: focused selection (DiagnosticSelection, ReflectionText, MirBorrow, BorrowRelation, SemanticExplanation, PerfParity, FactProducerGate, `Slice=architecture`, ds1 corpus) 517/517; `Category=Corpus` 4,786/4,786; `harness-test` PASS (71 rejection cases); `check` PASS | |

## DS1 change list

Full-diagnostics comparison of `68061041` against `a210b9e2` (R59 tool; every corpus case and the
seeded borrow-matrix sample). Kinds: `point` (a lesser point of the same rule: earlier statement
or inner expression), `rule` (another rule at a lesser point), `witness` (same ID and position,
another conflicting loan, event or holder at that point; the first change shown as old -> new
message), `related` (the related spans of one diagnostic reordered). Corpus: 11 point, 1 rule,
33 witness.

| Case | Kind | Old -> new |
| --- | --- | --- |
| `fail/borrow-fix-g4b2b1/g4b2b1-for-take-holder-field-then-read.buk` | witness | SEM202[0] 'arr' goes out of scope here while 'v' -> 'arr' is moved here while 'v' |
| `fail/borrow-fix-g4b2b1/g4b2b1-for-take-realloc-then-read.buk` | witness | SEM202[0] 'arr' goes out of scope here while 'v' -> 'arr' is moved here while 'v' |
| `fail/borrow-fix-g4b2b1/g4b2b1-for-take-view-generic-call-then-read.buk` | witness | SEM202[0] 'arr' goes out of scope here while 'v' -> 'arr' is moved here while 'v' |
| `fail/borrow-fix-g4b2b1/g4b2b1-for-take-view-in-struct-then-read.buk` | witness | SEM202[0] 'arr' goes out of scope here while 's' -> 'arr' is moved here while 's' |
| `fail/borrow-fix-g4b2b1/g4b2b1-g4b2a-i1-for-take-then-read.buk` | witness | SEM202[0] 'arr' goes out of scope here while 'v' -> 'arr' is moved here while 'v' |
| `fail/borrow-fix-g4b2b1/g4b2b1-list-for-take-then-read.buk` | witness | SEM202[0] 'list' goes out of scope here while 'v' -> 'list' is moved here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-generic-for-take-view-live.buk` | witness | SEM202[0] 'a' is moved here while 'v' -> 'a' is changed here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-intoiter-for-take-then-read.buk` | witness | SEM202[0] 'arr' goes out of scope here while 'v' -> 'arr' is moved here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-list-mustdrop-for-take-view-in-loop.buk` | witness | SEM202[0] 'list' is moved here while 'v' -> 'list' is changed here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-mustdrop-for-take-view-after-next.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-mustdrop-intoiter-chain-next-then-read.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-mustdrop-next-discarded-then-read.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-mustdrop-while-body-read-before-next.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/borrow-fix-g4b2b2/g4b2b2-mustdrop-while-next-view-after-drain.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/borrow-precision/carrier-change-rearranges-field-live.buk` | point | SEM351 16:5-16:31 -> 14:5-14:30 |
| `fail/borrow-precision/carrier-change-rearranges-field.buk` | point | SEM351 16:5-16:31 -> 14:5-14:30 |
| `fail/borrow-precision/fr25-indexed-element-mutspan-caller-write.buk` | point | SEM202 13:5-13:23 -> 13:5-13:15 |
| `fail/borrow-precision/fr25-indexed-element-span-caller-write.buk` | point | SEM202 14:5-14:20 -> 14:5-14:12 |
| `fail/borrow-precision/fr25-span-of-nested-array-element-write.buk` | point | SEM202 12:5-12:17 -> 12:5-12:9 |
| `fail/borrow-precision/indexed-field-same-source.buk` | point | SEM202 14:5-14:19 -> 14:5-14:11 |
| `fail/borrow-precision/nested-let-array-loop-escape.buk` | witness | SEM202[0] the borrowed place goes out of scope here while 'seen' -> the borrowed place is moved here while 'seen' |
| `fail/box-element-access/backing-drop-live.buk` | witness | SEM202[0] 'a' is moved here while 'payload' -> 'a' is moved here while 'result' |
| `fail/box-element-access/backing-write-live.buk` | witness | SEM202[0] 'a' is changed here while 'payload' -> 'a' is changed here while 'result' |
| `fail/callable-result-backing/copy-environment.buk` | point | SEM354 9:5-9:57 -> 9:19-9:55 |
| `fail/diagnostics/generic-guard-across-await.buk` | point | SEM349 27:5-27:58 -> 20:5-20:42 |
| `fail/memory-safety/affine-index-change-call.buk` | witness | SEM202[1] 'arr' is changed here while 's' -> 'arr' is changed here while 'a' |
| `fail/memory-safety/aggregate-edges-q5.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/memory-safety/aggregate-edges-q6.buk` | witness | SEM202[0] the borrowed place is moved here while 'v' -> the borrowed place is changed here while 'v' |
| `fail/memory-safety/carried-loan-change-to-change-swap.buk` | point | SEM351 10:71-10:77 -> 10:64-10:70 |
| `fail/memory-safety/carried-loan-weak-closure-write.buk` | witness | SEM202[0] 'a' is changed here while 'w' -> 'a' is changed here while 's' |
| `fail/memory-safety/g10-rr11-helper-scratch-escape.buk` | witness | SEM351[0] a closure in 'Make' escapes into storage, a result or a failure that outlives the function, but its captured environment lives in the function's frame -> a borrowed value in 'Make' escapes into storage, a result or a failure that outlives 'ScratchBytes' |
| `fail/memory-safety/g10-rr11-scratch-escape-take-capture.buk` | witness | SEM351[0] a closure in 'Make' escapes into storage, a result or a failure that outlives the function, but its captured environment lives in the function's frame -> a borrowed value in 'Make' escapes into storage, a result or a failure that outlives 'ScratchBytes' |
| `fail/memory-safety/g2c2-callable-change-swap.buk` | point | SEM351 9:81-9:87 -> 9:74-9:80 |
| `fail/memory-safety/g4a2-w5-change-mutview-param-reassigned-field-store.buk` | rule | SEM202@10:53-10:62 -> SEM351@10:40-10:52 |
| `fail/memory-safety/g4b-y14-option-in-struct-drop-read.buk` | witness | SEM202[1] the borrowed place goes out of scope here while 'v' -> the borrowed place is moved here while 'v' |
| `fail/memory-safety/g9-rr02b-is-binding-twice-var-holder.buk` | witness | SEM202[0] 'h' is read here while 'r' -> 'h' is changed here while 'x' |
| `fail/memory-safety/g9b-esc-loop-span-return.buk` | point | SEM202 10:121-10:130 -> 10:82-10:91 |
| `fail/memory-safety/generic-callable-result-struct.buk` | witness | SEM202[0] 'a' is changed here while 'd' -> 'a' is changed here while 'w' |
| `fail/memory-safety/shared-pointer-carriers-owner-read.buk` | witness | SEM202[0] 'holder' is read here while 'second' -> 'holder' is read here while 'first' |
| `fail/memory-safety/split-source-overwrite-overlap-cur-reused.buk` | witness | SEM202[0] 'cur' is changed here (borrowed) -> 'a' is changed here while 'cur' |
| `fail/memory-safety/split-source-overwrite-overlap.buk` | witness | SEM202[0] 'cur' is changed here (borrowed) -> 'a' is changed here while 'cur' |
| `fail/memory-safety/split-source-span-write.buk` | witness | SEM202[5] 'v' is changed here while 'h' -> 'v' is changed here while 's' |
| `fail/relations/g2a-wc15-copy-after-change-pass.buk` | witness | SEM202[0] 'a' is changed here while 'r' -> 'a' is changed here while 'H' |
| `fail/relations/g2a-wc15-q22-getter-after-change-pass.buk` | witness | SEM202[0] 'a' is changed here while 'r' -> 'a' is changed here while 'h' |
| `fail/relations/g2a-wc15-result-field-after-change-pass.buk` | witness | SEM202[0] 'a' is changed here while 'r' -> 'a' is changed here while 'H' |

Matrix sample: 4 point, 1 rule, 3 related, 40 witness (the witness cases repeat the corpus
patterns: `for take` moves reported as the move instead of the scope end, `change` before
`move` at one point, another holder of the same owner).

| Case | Kind | Old -> new |
| --- | --- | --- |
| `generated/pairs/m-split-field-assign-loop-after-generic.buk` | point | SEM202 77:20-77:78 -> 77:20-77:25 |
| `generated/pairs/m-split-varalias-assign-match-after-generic.buk` | related | [3] SEM202 related spans reordered |
| `tests/borrow-matrix/g2b2/rr15b-generic-iterator-pull.buk` | related | [0] SEM202 related spans reordered |
| `tests/borrow-matrix/g2b2/rr15b-pull-item-kept-across-write.buk` | related | [0] SEM202 related spans reordered |
| `tests/borrow-matrix/g2c2/callable-change-swap.buk` | point | SEM351 7:81-7:87 -> 7:74-7:80 |
| `tests/borrow-matrix/g4a2/w5-change-mutview-param-reassigned-field-store.buk` | rule | SEM202@9:53-9:62 -> SEM351@9:40-9:52 |
| `tests/borrow-matrix/g9b/esc-loop-span-return.buk` | point | SEM202 9:121-9:130 -> 9:82-9:91 |
| `tests/borrow-matrix/m7/i2-user-swap-change.buk` | point | SEM351 9:71-9:77 -> 9:64-9:70 |
