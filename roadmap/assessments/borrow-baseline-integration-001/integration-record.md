# BORROW-BASELINE-INTEGRATION-001 integration record

Writer: designated INT developer, gpt-6.1-sol / xhigh, dispatched 13 October
2026. One writer owns the reserved integration worktree. The
[specification](../../slices/BORROW-BASELINE-INTEGRATION-001.md) records BR8's
provisional entry override. The [matrix](completion-matrix.md) owns acceptance
disposition; the [journal](journal.md) owns events.

## Initial identity and boundaries

| Fact | Exact identity / disposition |
| --- | --- |
| Branch | `slice/borrow-baseline-integration-001` |
| Initial fetched provisional base commit | `f542889c50698bcf42873b74bb2dd5ba39918eeb` |
| Initial actual Git tree | `c01502c169d941a9742deec307f39015dfa36c8f` |
| Initial checkout | clean; reserved through coordinator harness setup |
| Clean tracked specification boundary | commit `4ed844647356000f0019ff97749812846bc46d55`, actual tree `6f44892abd96c19a8b844b1a717fc04e2c162d91` |
| Authoritative performance base | pending verified landing and root authorization |
| Independent reviews / attestation / S3 | absent; pending final settled candidate |
| PR | absent; root has not authorized creation |

Commit SHA, actual Git tree SHA and harness identity triple are distinct.
No current compiler/assembly/driver identity is inferred before a leased
execution. No later rebuilt binary supplies a missing historical image tuple.

## Member integration provenance

| Order / member | Original frozen head | Original actual tree | Merge commit / parents / tree | Status |
| --- | --- | --- | --- | --- |
| 1 SOLVER | `a269bfef0f9746bfd4e259628bbfe70f8805d3e8` | `0e5fbf48f151f52f5ed3b90a7523b93c6b44aee4` | `c7492db382988fee81b27b00af3b7eeb887b428e`; parents `4ed844647356000f0019ff97749812846bc46d55` and `a269bfef0f9746bfd4e259628bbfe70f8805d3e8`; actual tree `7240efa3eee5fef8edd7a359760c0b86c7afcb3d` | separate no-ff; no textual conflict; build/interaction pending root lease |
| CENSUS | not authorized | not authorized | none | active member; preserve sole schema |
| ORACLE | not authorized | not authorized | none | active member; shared consumer patch joins here |
| CONTRACT | not authorized | not authorized | none | active member; captures/truth/proposals pending |
| MEASUREMENTS | not authorized | not authorized | none | active member; BR24 local SOLVER no-ff dependency |

No other merge is authorized. After each merge, a root lease authorizes build
and counted interactions before another member can merge. Member branches
remain frozen; corrections belong to this integration branch.

## Owning-mechanism decisions

| ID | Owner / fact | Integration decision and remaining evidence |
| --- | --- | --- |
| INT01 | CENSUS discovery, schema and validation | Adopt its settled `buk.borrow-baseline-census.v1` contract. Do not duplicate the ledger or parser. Join exact immutable SOLVER records after CENSUS merge; retain all source rows, open gaps and original execution pins. |
| INT02 | BorrowSolve RelationInput production owner | BR14 permits the frozen mechanical extraction only. `solveAccesses` consumes it once under its original scheduling/solver order. No new primitive or second producer; inspect shared performance producers after landing. |
| INT03 | Test project and affinity registration | SOLVER's narrow member registration enables its tests. Preserved its `BorrowBaselineProductionTests.fs` compile entry after DenseParity and exact `Category=BorrowBaselineExperiment` affinity. Reconcile later additions once; do not claim an unregistered owner executable. SOLVER adds no production file; the existing BorrowSolve architecture owner stays registered. |
| INT04 | SOLVER historical and new evidence | Preserve original assessment bytes and pre/post execution tuples. The source tree being integrated is not the tree that executed the member tests. Original failed/non-qualifying attempts remain retained. |
| INT05 | C05 / C20 reachability | Retain unresolved full unsafe predicates. A live carrier in finite C05 candidates does not prove all-producer unreachability. C20's generated cancellation plan does not establish a live child/reachable unsafe cancellation. |
| INT06 | New C20 callable-local sibling | Record the actual CodegenReady MIR051 as a new internal-error census obligation; no verdict fix or blanket expected-ICE mark. This is distinct from unsupported direct-field source and the original C20 predicate. |
| INT07 | ORACLE request and consumers | Adopt the sole immutable BuildRequest reader and physical/cache policy. Stage the exact consumer-seam patch from its owner; do not introduce a backend environment reader or allocator. |
| INT08 | T1.10 public decisions | Publish exactly Reclaimed disposition, remainder-reclaim rule and generic-Panic design gate as proposed. Explicit owner ratification is required; no auto-ratification or semantic implementation. |
| INT09 | Combined truth and advancement | Evidence-backed canonical repairs are INT-owned. Lane C, CONTEXT lane table and project nextGoal wait for actual sprint completion; no source edit or provisional pass promotes capability truth. |
| INT10 | Measurements dependency | Preserve MEASUREMENTS's BR24 local SOLVER merge separately from INT's own first SOLVER merge. Shared ancestry does not erase either member's original provenance. |

## Evidence and impact ledger

No INT build, test, format, check, benchmark or native execution has occurred.
The root has supplied no heavy host GO to INT. The authorized no-ff merge
preserves all 62 SOLVER paths unchanged. A source-only comparison against its
frozen head reports no differences under `src/`, `tests/` or
`development/test-affinity.json`. This is source inspection, not executed
semantic parity or independent review.

SOLVER's [assessment](../borrow-baseline-solver-evidence-001/README.md),
[matrix](../borrow-baseline-solver-evidence-001/completion-matrix.md),
[consumer records](../borrow-baseline-solver-evidence-001/consumer-records.json)
and [retained evidence](../borrow-baseline-solver-evidence-001/evidence/README.md)
remain byte-preserved member inputs. Compiler-free SHA-256 inspection of the
two public anchor files after merge matched their original consumer pins:

| Original execution | Actual tree | Count / scope | Public anchor SHA-256 |
| --- | --- | --- | --- |
| `c019911a14750484416b92df562d95cf7e0e9693` | `4af6fda2ba279050f2bd61710d1dd2b9e71a6562` | 146/146 settled raw/DenseParity/experiment focus; original phase formatter was incomplete | `0dd7d0ebd70e164f352b68884523c209d20dee507cdec3c3a4524b2da8a14b4c` (`focus-results.json`) |
| `4432c81ef5384dcbf377bd33061b83c3a4ee4aff` | `16b2fc66bd2ba308d4608427e13ba4513494f657` | 8/8 changed experiments with complete field/summary/plan recording | `0c7a8aa28d46c34141b16bcfe054e93d6149abe55a6d9b5297b672e942f1b1b3` (`experiments-results.json`) |

The two executions have distinct assembly hashes and original before/after
tuples. The original member check executed at commit
`b87ce39d0561070b41511adab4d882d34142ec3c`, actual tree
`36c240212de78e60d8673e0a393d6bd8236147e1`, with 33/33 architecture-gate tests
and ten tracked locks. It is not a check on this integration tree. Earlier
failed/non-qualifying results remain in the original evidence history.

The pending first INT lease requests, in this worktree only:

```powershell
pwsh ./tools/buk.ps1 build
pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~DenseParityTests|FullyQualifiedName~BorrowRelationTests|Category=BorrowBaselineExperiment"
```

After build and before test, record the committed source/actual tree and actual
loaded compiler/test/driver image bytes; repeat the same source/image snapshot
after test and bind authentic TRX/log counts/hashes. The selection's original
member count was 146; the actual INT count must be read from its own TRX.
Capture variables stay unset. No benchmark/time-gate claim, full rebuild,
processor cap or additional member merge is included in this lease request.

Current performance path intersections are preparation analysis. Actual landed
diff/reviews/assessment, all impacted owner inputs, compiler/cache identity,
source/method pins, snapshot routes and measurements remain to reconcile.
Final gate numbers, review clearance and receipt are absent.
