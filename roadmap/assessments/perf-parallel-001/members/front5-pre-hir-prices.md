# FRONT5 prices before retained HIR products

13 October 2026 (Asia/Tbilisi). Frozen compiler/source checkpoint
`b0fd16281abd6163ba19656581f37fae1477f5da`, tree
`4845dc6f39d26f1f5cba7f22c9b2e4a59747fabc`. The exact R28 walker has no new
production invocation. HIR products, fine dependency repair, native payload
repair and parallel binding remain unimplemented at this price point.

The assigned harness ran `scale -Sizes 50000 -Repeat 5 -ViaHost
-OrdinaryBuilds -SkipRust` through the existing two-slot heavy wrapper with
processor count 2, no verification override and private stores/keys. Current
grants passed and prepared 20 Std packages before the frozen run. No source,
test or tracked input changed during measurement.

## Validity and scope

The discarded round-0 warmup has 11 rows. All 55 measured rows (five per
scenario) are valid. All 110 recorded runtime checks match their full expected
stdout/stderr and exit code. Generated-program expectations come from the
canonical `scale.json` base or its actual round-indexed edit recipe; bsum
expectations stay with each recorded case. The generated fixture has 49,641
lines, 201 files and the ordinary 50k generator/seed 1.

These are candidate-only indications on a shared machine. No interleaved A/B,
speedup, regression attribution, cold front-end or sprint-gate clearance is
claimed. The host warms within the run; later rows named `cold` can serve
physical products and are not evidence of a fresh parse-through-HIR compile.
`phaseSplitExact=false`; the inclusive spans below overlap. CPU is the existing
`NativeBuild.reportBuild` interval; whole-host process CPU is unavailable in
these client-served samples.

## Private-edit prices

Each entry is a median over five valid rounds. Allocations are bytes measured
by the existing phase owner, not an estimate of retained heap.

| Program | Request wall ms (min–max) | CPU ms | Managed bytes | Bodies bound/replayed |
| --- | ---: | ---: | ---: | ---: |
| bsum | 763.0141 (682.2272–840.0945) | 625.0000 | 464,669,424 | 45 / 0 |
| 50k | 25,723.3941 (21,609.9160–25,970.3314) | 27,203.1250 | 12,776,503,800 | 1 / 4,215 |

| Phase | bsum inclusive ms | bsum bytes | 50k inclusive ms | 50k bytes |
| --- | ---: | ---: | ---: | ---: |
| Parse | 0.5712 | 1,553,664 | 85.7275 | 81,601,176 |
| Import preparation | 30.0437 | 27,262,424 | 28.2792 | 23,232,712 |
| Bind/replay | 58.7567 | 64,854,176 | 1,742.5816 | 1,251,413,592 |
| HIR lower | 17.6880 | 16,227,512 | 413.3789 | 296,741,632 |
| HIR verify | 25.0077 | 30,087,544 | 807.0401 | 791,673,328 |

Every 50k edit demands 4,216 bodies, binds 1 and replays 4,215. MIR family
counters are separately 1 function lowered and 389 verified, including 388
transient. Every bsum edit binds all 45, lowers 82 MIR functions and verifies
125, including 72 transient. These counters do not establish HIR-body products.

## Provenance and failures

The compiler directory comes from this worktree's actual
`.buk/compiler/ready-to-run.json`: input identity
`acd1de5208071f15c23c8c4d37f8076854023988ca25e44c66a48bea26e63e70`.
Raw results, partial results (66 rows including warmup), frozen recipes/inputs,
per-invocation evidence and output hashes remain in
`.buk/front5-g4/pre-hir-prices`. The derived complete min/median/max and
allocation/counter summary is `.buk/front5-g4/pre-hir-summary.json`.
Scripts and grants/run logs are beside it; no owned host remains after the run.

The first invocation completed grants but refused `-Workloads scale,bsum`
because the external PowerShell call passed one string. No timing sample was
produced by that invocation; the corrected run used the exact default workloads.
The first summary tried an unavailable whole-host CPU field; it was corrected
to the actual reported interval. The next summary incorrectly expected the
generated runtime check to carry inline expected fields; it was corrected to
read the existing frozen round recipe. Both summary failures are analysis
errors, not failed runtime oracles, and no value was replaced with zero.
