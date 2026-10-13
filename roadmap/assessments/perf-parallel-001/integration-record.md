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

S5-R64 also assigns INT the request-boundary `ParentHasConsole` snapshot and
ChildProcess launch repair. Both integration-only repairs are pending; no console
behavior change or test partitioning is claimed by the first merge.
