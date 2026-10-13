# Solver evidence provisional checkpoint

Member [specification](../../slices/BORROW-BASELINE-SOLVER-EVIDENCE-001.md).
Base `f542889c50698bcf42873b74bb2dd5ba39918eeb`; phase **provisional**.
This record claims no post-performance baseline, final review or S3 clearance.

The [completion matrix](completion-matrix.md) distinguishes implementation
from new execution. [Every-field matrix](every-field-matrix.md) owns seed
semantics. [Probe/consumer contract](probe-contract.md) binds evidence to the
CENSUS format. [Production experiments](experiments.md) state their classification
criteria and preserve attempts, including failed or rejected attempts.

DenseParity preserves `t3-7.json` and `t4-4.json` byte-for-byte, retaining their
historical random input algorithm under `historicalRelationInput`. The new
`borrow-baseline-live.json` golden is a T1.5 seed-contract addition, not a claim
that new inputs differ only by DS1 ordering. A recorded capture delta will name
its exact tree/assembly and algorithm hash after focused execution.

The sole production change, authorized BR14, extracts BorrowSolve's existing
RelationInput construction for evidence inspection. It preserves the same
fields, producer stages, conditional solve, ordering and solver. No primitive,
admission relaxation, alternate solver route or verdict fix is added.

Under exclusive host lease L1, the settled combined DenseParity/BorrowRelation/
experiment focus passed **146/146** at execution commit
`c019911a14750484416b92df562d95cf7e0e9693`, actual tree
`4af6fda2ba279050f2bd61710d1dd2b9e71a6562`. It establishes the exact raw
contracts, all 1,900 live-field sensitivities, and the preserved historical
goldens. The phase formatter's default nested `%A` print budget omitted the
input tuple; that run's phase text does not establish production reachability.

The formatter now prints every one of 27 input and six solution fields,
individual list rows with counts, and complete relevant function summaries,
instructions and cancellation plans. Required values assert no `...` truncation.
The eight changed experiments passed **8/8** at commit
`4432c81ef5384dcbf377bd33061b83c3a4ee4aff`, actual tree
`16b2fc66bd2ba308d4608427e13ba4513494f657`. Before/after source and loaded-image
hashes matched on both runs. [Retained evidence](evidence/) includes authentic
TRX, image/input snapshots, logs and complete phase excerpts; original and
excerpt hashes are explicit. Earlier failures/capture have no saved original
image tuple and remain non-qualifying [history](evidence/history/index.json).

C05's candidate writes have a live matching carrier loan; they do not produce
the requested dead-authority predicate. C20's static field cancellation plan
and write-bearing cleanup are produced, but no live structured child or
reachable cancellation execution is established. Both questions remain
**unresolved**, with no all-producer unreachability proof. The callable-field
materialized-local sibling independently reaches SemanticGeneric then reports
the actual CodegenReady invariant **MIR051**; this is an internal-error
observation, not evidence for the unsupported direct-field call.

Member `pwsh ./tools/buk.ps1 check` **passed** at documentation/evidence
checkpoint `b87ce39d`: truth, formatting, architecture, 33/33 harness
architecture-gate tests, ten tracked locks, scalars and diff. Its authentic
log/TRX and checked identity are retained in the consumer packet. A local
evidence `.gitattributes` preserves authentic line-ending bytes through Git.
INT owns final affected tests, post-performance re-anchoring, review, S3 and
publication; no member ready PR or final baseline is claimed.
