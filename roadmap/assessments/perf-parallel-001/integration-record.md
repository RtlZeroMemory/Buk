# PERF-PARALLEL-001 integration record

Sprint 5 integrates the worker budget, parallel front end and MIR, and stable native partitions
under the [sprint spec](../../slices/PERF-PARALLEL-001.md) and
[compiler performance plan](../../compiler-performance-plan.md).

## Setup (12 October 2026)

COORD-S5 verified a clean main checkout and fetched base
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`, the PR77 merge. The integration branch is
`slice/perf-parallel-001`; separate member worktrees start at that base. The owner reviews and
merges the final PR. Implementation, member reviews, integration checks, S3 and GT5 remain
pending.

The initial `slice-pr` attempt was refused because the new branch had no commits relative to
main. This setup record establishes the draft PR's first reviewable commit. No compiler build,
test, gate or capability qualification is claimed by it.

## BUDGET integration (13 October 2026)

The coordinator authorized exactly `e7e674b1eca02add64abb01ad9d612e47649ef80`,
tree `3137d9d93654a4dc6b46269c773d094fca785f99`, after the same independent
reviewer's third report cleared both BUDGET findings. INT merged it with
`--no-ff` at `9e1dd3f8b76c31df3b7d66932a3a6ec544fee1fb`, tree
`4b1d70739db4128e2f8d7721b03cc96a7090d19a`. Its parents are setup
`9b1bb567970fc4370e96de159835c9493a062298` and that exact reviewed member.
There were no conflicts. The coordinator named this merge as the other members'
single rebase target; subsequent record commits do not replace that target.

Fresh qualification ran in this integration worktree on the frozen merge tree.
All 331 reviewed production/compiler/Std/registration hashes matched; the current
Release test assembly and source manifests are recorded under `.buk/int-g1/`.
All tracked files stayed unchanged until each harness and heavy wrapper completed.
The completed Release build reported zero warnings and errors. Fresh grants used
the private `.buk/int-g1/private-numeric/cache` and `keys`, prepared 20 libraries,
and passed after one grant pass.

| Selection | Executed / passed | Actual TRX run directory |
| --- | --- | --- |
| `Slice=workers\|Slice=query\|Slice=architecture\|FullyQualifiedName~FactProducerGate\|Slice=cli` | 563 / 563 | `762d08c7ade74af9830ba7f89062d286` |
| `Category=Native\|Category=PerfParity\|Category=IncrementalParity` | 1,579 / 1,579 | `73e20564933d4de9a4102234859f7e61` |
| `Category=Corpus` | 4,819 / 4,819 | `bc680248490f49ef8266700817ac8131` |

Every selection had zero failures and skips. API coverage includes WorkerBudget (37),
WorkerFlightResolution (40), Query (92), recorder (2), configuration (6), emission (4),
worker architecture (1), CompilerCli (129), CompileHost (18), RequestInput (16)
and FactProducer (28).
The native/parity run executed the original controlling goldens without recapture.
The corpus executed all 4,791 cases in sixteen shards, CorpusHeader (27) and one
CompileHost case. These counts describe executions, not disjoint suite totals.
Actual summaries and the accepted execution logs are preserved in `.buk/int-g1/`;
each TRX names this worktree's own Release assembly.

API and native/parity selections used heavy Slots1 with `DOTNET_PROCESSOR_COUNT`
removed and `MSBUILDDISABLENODEREUSE=1`, preserving real explicit jobs 1/2/8 probes.
Grants, corpus and numeric policy used ordinary heavy slots and processor count 2.
Production verification was selected by absent `BUK_VERIFY`.

Fresh strict numeric policy passed: 39 sources, zero violations, all 40 target
qualifications passing, Production mirWork exactly **5,344,379**, distinct
**1,019,595**. The report is
`.buk/int-g1/private-numeric/production-strict.json`; its source identities and
SHA256 are retained in the integration evidence manifest. Target qualification
does not claim Linux native execution. The first-merge checkpoint `check` passed
truth, format, build reuse, architecture and its 33 executed gates, ten tracked
locks, scalars and diff-check. Its completed log is
`.buk/int-g1/budget-merge-check.log`; the final frozen-record check is retained
separately as `budget-merge-check-final.log`.

This qualifies the BUDGET merge. Other members, the combined jobs/fresh/incremental
matrix, metadata/native golden consolidation, the one authorized full pre-check,
final Tier C reviews, S3 and GT5 remain open. INT has changed no production code
outside the reviewed BUDGET merge and has run no full suite or S3.

## Integration preparation

The original Sprint4 S3 TRX has 11,067 passing rows. Source-class aggregation must
include dotted method names that appear under additional raw TRX class-name
buckets: IncrementalParity has **30 rows / 643.998 test-seconds**, BodyReuse has
**22 / 390.465**. The former main-bucket summaries (25 / 580.848 and18 / 378.166)
are incomplete class totals. Original raw names and intervals remain preserved in
`.buk/int-g1/s3-tail-original-pricing.json` with the authentic TRX SHA256.

The two 50k facts already overlap in separate classes (469.683 and 458.083 seconds);
each complete dependent edit/revert sequence stays intact. The sealed MIR parity
fact covers 515 rows in 363.378 seconds. S5-R12/R64 authorize splitting independent
script/package/MIR groups into distinct default collections through their shared
owning helpers, retaining every assertion and proving discovery and actual TRX
overlap. No timing gain or S3 wall result is inferred from these historical prices
or the focused integration selections.

S5-R64 assigns INT the request-boundary `ParentHasConsole` snapshot and
ChildProcess launch repair. The first merge itself contains neither integration-only
repair. S3 partitioning remains pending.

## Console transport checkpoint (13 October 2026)

CONSOLE-CHILD-PROCESS1 is implemented at the existing owners: BuildRequest captures
Windows console association once (non-Windows and missing DLL/entry point default
to false), CompileHost carries the serving parent's snapshot, and ChildProcess
uses its inverse for CreateNoWindow. Streams/environment/error/cancellation remain
with the same launcher. No client flag, phase process read, product key input,
new production owner or language primitive is added.

The genuine failing-before regression is TRX `029f595553da46e79728cfa127b9352c`:
the detached row passed and the captured-associated row failed because the original
launcher still forced CreateNoWindow=true. The completed current focus is
**23/23**, zero skips, TRX `7725551f116f41b1beec19b70f636f1f`, with a clean
test rebuild. It exercises both flags, unchanged redirected streams/working
directory/environment/closed stdin, unavailable API guards, unrelated exception
propagation and both host snapshot values against conflicting client input.

Three actual Windows process observations additionally cover an associated hidden
console parent with redirected output, a detached parent, and detachment after
capture. The isolated observer invokes the same compiled BuildRequest/ChildProcess
owners and obtains exact internal result properties without widening production
visibility. A hidden console shell establishes genuine association; every child
stays hidden or inherits that hidden console, drains both pipes and sees empty
stdin. The late-detachment row pins the unchanged request snapshot and launch
flag, current changed parent association and no popup; it does not assume an
unpromised child association after external parent detachment. Raw observations
are retained under `.buk/test-artifacts/console-observation-*/observed.json`.

Failed formatter/parser attempts and invalid fixture runs remain preserved:
native apphost passed to a managed loader (`16e08a62`), inaccessible internal
record properties (`bc8bb1bd`), and requested-associated PowerShell that was
actually detached (`94176165`, 21/23). These are not passing Windows evidence.
The hidden-shell fixture fixes the precondition without changing the console
producer/launch policy or weakening their controlling assertions.

Current qualification on this settled console source completed:

- Fresh private grants prepared 20 libraries in one pass. Strict Production numeric
  policy passed all 40 target qualifications with zero violations and exact
  mirWork **5,344,379**, distinct **1,019,595**. Report
  `.buk/int-g1/console-private/production-strict.json`, SHA256
  `f94ae3fbd3c36c7206ecd195c545e0a77641776ff627a85a5c545c60b6ad7793`.
- Current owning/neighbor selection passed **646/646**, no skips. It includes
  `Slice=workers|Slice=query|Slice=architecture|FullyQualifiedName~FactProducerGate|Slice=cli`
  and NativeExecution, NativeIo and NativeWriteFailure classes. Actual class census
  includes RequestInput (21), CompileHost (20), CompilerCli (129), NativeExecution
  (43), NativeIo (10), NativeWriteFailure (23), Query (92), WorkerBudget (37),
  WorkerFlightResolution (40), configuration (6), emission (4), recorder (2) and
  FactProducer (28). TRX `b924693f02d44b3e96a430041c7e0f0b`; accepted log and
  complete class summary are `console-neighbors.log` and
  `console-neighbors-summary.json` under `.buk/int-g1/`. Explicit jobs used heavy
  Slots1 with the processor cap removed. All tracked files stayed frozen until
  harness acceptance and wrapper completion.
- The completed checkpoint `check` passed truth, format, build reuse, architecture
  and its **33/33** executed gates, ten tracked locks, scalars and diff-check.
  TRX `7bcfb326ff4b4a8680cba13f41d1311f`, log `console-check-final.log`.
  The final frozen-record recheck and source/test/assembly identities are retained
  separately in the console handoff manifest.

This is console owning/neighbor qualification, including native error, cleanup,
handle and host cancellation/recovery coverage. The earlier whole native/corpus
qualification stays explicitly versioned to the first BUDGET merge; it is not
claimed as a rerun on console source. No full suite, S3, golden recapture, timing
gain or S3 class split has run. The coordinator directs writer rotation at this
complete console checkpoint, before the larger S3 mechanism.
