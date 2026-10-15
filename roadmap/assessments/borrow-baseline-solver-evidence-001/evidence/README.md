# Provisional executed evidence

`focus-results.json` and `experiments-results.json` are portable anchor inputs.
They bind the exact harness command, actual execution commit/tree, loaded
compiler/test/driver bytes, pre/post image/input snapshots, authentic TRX and
result counts. Referenced public artifacts are SHA-256 pinned; private paths
are supplemental provenance only. `consumer-records.json` in the parent
directory supplies the CENSUS observation schema and row links.

The 146/146 focus at c019911a qualifies raw assertions and DenseParity,
including the ordinary new-golden replay. The eight-experiment 8/8 replay at
4432c81e qualifies the complete production facts. These are different test
assembly/tree tuples; neither is repinned to a later documentation commit.
Compiler and driver bytes happened to stay equal; the assembly changed.

`phases/` contains verbatim retained sections of the actual experiment output:
source, admission, ready status/error, complete boundary facts and relevant
function summaries/instructions/plans. The manifest separately pins original
full-output and retained-excerpt bytes. Every required atomic value was checked
for truncation during execution. Default-truncated large HIR/MIR contexts are
excluded; they cannot support a reachability conclusion.

`history/` retains earlier authentic failed/repaired output and capture. Their
original source/image identities were not saved and remain unavailable. Those
results are non-qualifying. All evidence here is provisional; post-performance
replay, final review, affected tests and S3 remain integration obligations.
