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

Executed evidence: pending coordinator host GO. Current implementation is not
READY; C05/C20 adjudication and post-performance refresh remain open.
