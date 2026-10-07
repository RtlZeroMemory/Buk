# Independent-package callable linkage — 7 October 2026

This candidate repairs implementation-helper linkage at the existing LLVM
owners. Its base is PR63, `0cbfa430f99d99785c2aa35963a9ba7008d99e4f`,
which already delivered call-anchor inference and the directly owner-authorized
inline-array contract. PR61/PR62 and their dated evidence remain integrated.
OOS-01 is closed by the orchestrator's landed-main execution recorded below.
This record does not close the historical whole borrow qualification.

## Ownership interpretation

[Projection](../../../compiler/projection-interface.md) owns public native
symbols, consumed by `LlvmDeclarations` within the module lifetime owned by
`LlvmModule`. [Callable ABI](../../../compiler/abi-layout.md) transports invocation,
environment and cleanup addresses. Ordinary/async invocation adapters, closure
initializers, environment cleanup and erased dispatch helpers in `LlvmCallables`
are referenced within their module or by these pointers. The native-thread and
structured-child wrappers in `LlvmConcurrency` likewise pass their addresses to
the thread-start boundary. All use existing LLVM private linkage; the already
private async named-function adapter is unchanged. No external importer names a
helper. Published wrappers, imported functions, runtime/FFI symbols and async ABI
anchors retain their existing linkage and projection-owned identity.

This is a settled internal ownership choice, not a new public semantic decision.
Names and per-module ordinals remain deterministic. There is no new mangler,
primitive, cache, salt, cross-compilation counter, admission exception or borrow
rule. Pointer relocation in the defining object preserves cross-package calls.

## Finite scenario matrix

| Requirement and canonical owner | Scenario and assertion | Evidence |
| --- | --- | --- |
| Package-local helpers, slice spec | Original library and consumer closures with overlapping ordinal 1; genuine linker result and native exit 42 | Exact-base and repaired single-case matrix runs |
| Callables and ABI invocation | Two separately compiled libraries plus consumer, identical declaration order, body results 11/17/14, named-function adapters 111/117/114; returned adapter descriptors invoke in the consumer | `NativeCallableTests.independent packages keep callable bodies adapters and cleanup local`, both theory rows |
| MustDrop and callable cleanup | Each package owns its own count and marker cells; invocation, uninvoked return and uninvoked typed failure each yield count 1 and package marker 11/17/14 | Same native executable exercises all three paths |
| Source-free projection/native transport | Delete both producer source files and the old consumer source; compile using only two `.bki` inputs; assert four distinct imported native functions; link the new consumer object with producer objects and execute | `sourceFree: True` theory row |
| Local dispatch boundary | Distinct named functions and captured closure bodies invoke their own targets | `run/callable-helper-dispatch.buk` corpus case |
| Admission, authority and ABI neighbors | Existing callable execution, source-free projection, stale layout rejection, authenticated cleanup-plan and thread capture cleanup tests | Focused neighbor run and terminal profile |
| Supported store scope | Execute the existing whole program store once; retain other unsupported/known outcomes and classify changes | Store report, recorded below |

The counter cells are native test observers. `MutPtr` explicitly describes their
writable authority; callers prove two initialized aligned cells stay live through
each Run call. No raw FFI authority or extra counter package is introduced, and
no observer pointer escapes. The public test wrappers are unsafe because those caller
preconditions are explicit. Count updates saturate at 2, making any missing or
repeated cleanup observable without an overflow path. Distinct marker writes
detect cleanup dispatch to a different package's body. This is observation of
executed cleanup, not a claim that compiler borrowing proves raw-pointer use.

Panic/Trap, malformed cleanup plans, authority and layout rejection remain covered
by existing tests. The repair introduces no new source admission rule. Dedicated
multi-package async/erased/thread collision tests and Linux native execution are
not claimed by the new direct-callable fixture. Existing sibling execution tests
exercise their private pointers; broader facilities remain under their owners.

## Executed evidence

All execution uses this worktree's harness/build, with process-local
`DOTNET_PROCESSOR_COUNT=1`, `DOTNET_DefaultStackSize=2000000` and
`COMPlus_DefaultStackSize=2000000` (hexadecimal 32 MiB). No global setting,
profile, timeout or work limit changed. Native execution is Windows x64 MSVC.

- Exact base: `pwsh ./tools/buk.ps1 build`, then
  `pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix/t1/closure-in-both-packages -Output .buk/borrow-matrix/callable-thunk-base -Jobs 1`.
  `results.json` records base commit, `sourceChanges=false`, build-assembly
  hashes, bukc exit 2 and `LNK006 duplicate symbol: buk_callable_1`.
- Repaired original: the same command with output
  `.buk/borrow-matrix/callable-thunk-repaired-marked` records bukc exit 0,
  accepted native exit 42. Its runner exit 1 correctly reports the now-stale
  known-failure mark. Only after observing that outcome was the mark removed.
- New regression: `.buk/reviews/callable-thunk-link-001/focused-new.json`
  attests 2/2 executed, zero skipped, including source-deleted import and all
  three cleanup paths. The first fixture attempts rejected read-only `Ptr`
  writes and unsupported module-alias call spelling; those failed TRX files
  remain under `.buk/test-results/`. The final fixture uses `MutPtr` and ordinary
  exact imports. A build compiled successfully but refused its stamp when a
  test input changed during compilation; the subsequent undisturbed build passed.
- Focused neighbors: `.buk/test-results/efadaaba1c104b72b11dfffc6fba005e/`
  records 119 passed, 2 failed, zero skipped. New theory rows and corpus case
  passed. The failures were `ProjectionExecutionTests.sealed public shape and
  opaque whole-value transport survive source-free projection` (LLVM linker
  out of memory, 0xC000001D) and `NativeCallableTests.Scope keeps concrete error
  context and terminal child cleanup(fallible: False)` (LNK006 linker process
  exit -1073740791). At that time Windows had about 2 GiB free commit space;
  an unrelated SignalRGB process held 19.78 GiB private commit. These actual
  failures are retained. The orchestrator's delegated decision D-2026-10-07-05
  restarted that exact background app through its installed launcher, restoring
  it with 0.22 GiB private commit and about 20 GiB host commit available. No global
  settings or unrelated editor/browser process changed. A single retry of only
  the two failed tests passed 2/2 in
  `.buk/reviews/callable-thunk-link-001/memory-recheck.json`, with no compiler
  change between the failed run and retry. This is focused evidence, not a
  substitute for the final authentic S3.
- Settled store: `pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix -Output .buk/borrow-matrix/callable-thunk-store -Jobs 8`
  executed 3,076 cases once in 4.5 minutes: **2,979 ok, 57 unsupported, 40
  known failures**, zero other classes and zero twin differences. The original
  permanent case is now `ok`, bukc exit 0, native exit 42. All 97 remaining
  store limitations retain their historical class; the only class change among
  the 98 historical store residuals is the original OOS-01 case. The
  [retained store evidence](retained-store-evidence.json) preserves every actual
  remaining limitation, its oracle, diagnostic/failure and historical owner,
  with hashes of the full report and the historical reference. This compares
  residual classification only, not a new exact-base whole-store differential.

The first authentic `stdlib-core` attempt at commit
`0aff360b1f15c723eda8c9b2eb16ce3eec77b169` completed **7,646 passed, one failed,
zero skipped**. Its sole failure was the artifact-engine test's stale expectation
of three accepted cases. Both actual engines record a fourth acceptance: the
original closure case executes native42 with producer source unavailable and
consumer import reached. The other three accepted cases execute native43; the
four expected rejections retain their producer/consumer stages and positions.
The corrected test explicitly requires this exact closure case accepted, four
accepted rows, its native42 versus the others' native43, and all eight classes
`ok`. Engine parity, source removal, import and rejection checks remain. Its
single focused recheck passed **1/1**, zero skipped, in
`.buk/reviews/callable-thunk-link-001/focused-artifact-oracle-r2.json`.

The failed full-run TRX and `final-s3.log`, both engine snapshots and original
round-one reviews remain under `.buk/`. No production input changed after that
S3; the subsequent tracked delta is this evidence record and the test assertions.
The human directly instructed **"Dont rerun S3 for one test oracle"**, message
`01a11519-3910-7472-985e-fea6ef0418a6` in chat
`01a114d2-1002-7942-a386-0d51a603e577` (UUIDv7-derived timestamp
`2026-10-07T06:42:16.976Z`; the app read provides no separate item timestamp).
No second S3 or passing receipt is claimed. The orchestrator owns the explicitly
delegated landing disposition under this no-rerun instruction; the ordinary
all-steps-passed receipt format and subsequent gates remain unchanged.

Historical raw qualification oracle disagreements remain historical; this slice
does not recensus or reclassify them as passing. The dated qualification store
had 3,064 cases; this run's current store has 3,076. No generated triples or
replacement broad baseline census were run.

## Landing disposition

After `land -Rebase`, run from the landed main checkout:

```powershell
$env:DOTNET_PROCESSOR_COUNT='1'
$env:DOTNET_DefaultStackSize='2000000'
$env:COMPlus_DefaultStackSize='2000000'
pwsh ./tools/buk.ps1 build
pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix/t1/closure-in-both-packages -Output .buk/borrow-matrix/callable-thunk-landed -Jobs 1
```

Require `results.json` to name the landed commit and record class `ok`, bukc
exit 0 and native exit 42. Only then disposition OOS-01 as landed closure in
the live backlog/ledger. Dated reports retain their original bytes and limitations.

## Landed acceptance — 7 October 2026

PR64 landed at `a1a919b331962a90eff071c353288645aec45b84` under the
explicitly delegated D07 no-rerun publication exception. Its prior S3 failure
and corrected focused oracle result remain as recorded above; no passing
stdlib-core receipt or second S3 is claimed.

The orchestrator built landed main and executed only the original permanent
`tests/borrow-matrix/t1/closure-in-both-packages` case once. The actual
[landed-main result](landed-main-results.json) names that exact commit,
`sourceChanges=false`, class `ok`, compile exit `0` and native exit `42`.
OOS-01 is therefore closed. The report preserves compiler/assembly hashes,
input identity and observed outcome. This closes that named linkage residual;
dated store counts, unsupported facilities and other borrow findings remain.