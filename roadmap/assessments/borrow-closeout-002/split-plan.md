# BORROW-CLOSEOUT-002: CO-R4 split cut list (proposal)

CO-INT's proposal for ruling CO-R4: split the borrow-checker files over about 3,000 lines once, after the last
code merge and before the pre-check, one file per owned mechanism, by pure moves. Whether the split runs in this
landing is decided at freeze by budget (CO-R32 (5)); the default is to carry this list to phase 2.

Line numbers are those of integration head `f0782055e` (after wave 2). They move with every later merge, so the
split commit re-derives each cut from the named first and last definitions, not from the numbers.

## Rules of the split

- Pure moves: no logic, no renaming, no reordering inside a mutually recursive group (`let rec ... and ...`).
- A `private` definition used across a new file boundary becomes `internal`. That is the only edit allowed on
  moved text; the commit lists each one.
- Every new file gets the maintainer header (`What this file is / What it does / Why and how`), its place in
  `src/Buk.Mir/Buk.Mir.fsproj` (immediately before the remaining file, in dependency order) and its
  `status/compiler-architecture.json` entry.
- Verification: build, `format -Check`, `architecture`, then `test -Affected` under shadow-assert. The MIR
  dumps and parity goldens must not move (a pure move changes no verdict and no fact).

## Per file

### BorrowRecovery.fs (4,014 lines): five files

| New file | Lines | First .. last definition | Owned mechanism |
| --- | --- | --- | --- |
| `BorrowSourceExpansion.fs` | 24-441 | `SourceExpansion` .. `expandLoanSources` | loan-source expansion along forwarded relations (reborrows, capture guards, owned-storage sources) |
| `BorrowRecovery.fs` (kept) | 442-997 | `graphEnvironments` .. `carrierReaches` | recovery graphs and facts, point changes, reaching stores (also through moves and entries) |
| `BorrowStableOwners.fs` | 998-1395 | `chargeOwnerPaths` .. `stableOwnerSources` | stable owner paths, point repetition, payload types at a selection |
| `BorrowValueReads.fs` | 1396-2686 | `RecoveryStep` .. `exceedRecoveryWork` | the recovery's state types and its non-recursive reads: element storage, call arguments, backing, derived-write sites, callback-origin types |
| `BorrowValueRecovery.fs` | 2687-4014 | `recoverValues` .. `recoverAllocationBacking` | the mutually recursive value recovery (one `let rec ... and` group, kept whole) and the public entry points |

### MirContracts.fs (3,983 lines): four files

| New file | Lines | First .. last definition | Owned mechanism |
| --- | --- | --- | --- |
| `MirContractSnapshots.fs` | 63-1149 | `SourceRows` .. `invalidGenericMetadata` | source rows, snapshot and generic-metadata verification |
| `MirContractBoundaries.fs` | 1150-2259 | `effectiveMethodRelations` .. `hiddenMetadata` | conformance and interface targets, boundary paths and descriptors, access, source and cleanup-role metadata, hidden metadata |
| `MirContractInterfaces.fs` | 2260-3426 | `invalidInterfaceMetadata` .. (last definition before `structuralMetadata`) | interface metadata verification |
| `MirContracts.fs` (kept) | 3427-3983 | `structuralMetadata` .. `verifyProgramMetadata` | structural metadata, type shapes, entry reports and the program-level entry point |

### BorrowIssue.fs (3,646 lines): four files

| New file | Lines | First .. last definition | Owned mechanism |
| --- | --- | --- | --- |
| `BorrowCaptureIssue.fs` | 38-1111 | `CaptureDependency` .. `callRetentions` | capture dependencies and authority, closure token stores, viewed places and aliases, call retentions |
| `BorrowIssue.fs` (kept) | 1112-2275 | `CopiedDescriptor` .. `addReturnedDisjointLoans` | the loan-issue context, authority, partition and capture loans, token reborrows, compiler-known loans |
| `BorrowResultIssue.fs` | 2276-2796 | `copiedDescriptor` .. `issueCallResultLoans` | copied descriptors and call-result loans (result source backing, backing leaves) |
| `BorrowScratchIssue.fs` | 2797-3646 | `scratchAllocatorOwners` .. `carriesImportedLoan` | scratch backing owners and exit checks, stored and callback-stored loans, element stores, `collectLoans` |

The kept `BorrowIssue.fs` must come after the files it calls; if `collectLoans` (the entry point) needs the
context helpers, the context moves first and the entry point stays last, so the fsproj order is
CaptureIssue, Issue (context), ResultIssue, ScratchIssue.

### MirFacts.fs (3,624 lines): six files

| New file | Lines | First .. last definition | Owned mechanism |
| --- | --- | --- | --- |
| `MirPointFacts.fs` | 1-894 | `isRoot` .. `withPlannedPoints` | roots, reaching with work, exits by predecessor, planned points |
| `MirFacts.fs` (kept) | 895-1393 | `functionValues` .. `singleFieldRoot` | function values and structures, open template types, ownership representation, copy and cleanup shapes, dominance, mutable places |
| `MirTypeReach.fs` | 1394-2007 | `isViewDescriptor` .. `selectExactConformance` | type reachability (view, allocation-backed, borrow, callable, write-token, retention holders), signatures, exact conformance selection |
| `MirElementFacts.fs` | 2008-2469 | `valueHasCheckedIndex` .. `instructionsWithWork` | checked indexing, element addresses and storage, projection chains, crossing facts |
| `MirInterfaceFacts.fs` | 2470-3091 | `heldPlace` .. `functionNonBlocking` | held places, snapshots, interface slots and contracts, closure captures, structured scope bodies, function safety |
| `MirEffectFacts.fs` | 3092-3624 | `exactConformance` .. `summaryDispositionCopy` | effect facts, direct-take dispositions, type inventory, function targets, copy bounds |

### MirSummaryScheduler.fs (3,321 lines): three files

| New file | Lines | First .. last definition | Owned mechanism |
| --- | --- | --- | --- |
| `MirRelationProgram.fs` | 37-1326 | `mutableLocals` .. `applicationRelations` | the relation program, contract reads, borrow-holding checks, application relations |
| `MirAccessProgram.fs` | 1327-1749 | `WitnessedAccess` .. `AccessProgram` | the witnessed access program |
| `MirSummaryScheduler.fs` (kept) | 1750-3321 | `ComponentContracts` .. `refinementViolations` | component solving, `produce*`, contract and rederivation verification, capsules, refinement |

### Not splittable by pure moves (carry to phase 2 as refactors)

- **MirFlowVerification.fs (3,876 lines).** `verifyWellFormed` (lines 554-3654) is one function of about 3,100
  lines whose nested functions close over its parameters and state. Splitting it means lifting those closures
  into module functions with explicit parameters, which is a logic-bearing refactor, not a move. Only the
  prelude (1-553: flow environment, state, `ownership`) and the tail (3655-3876: `verifyFunction`, digests,
  speculation) could move, which leaves the 3,100-line core in place, so the proposal is to carry the whole file.
- **MirRelationInference.fs (3,656 lines).** `inferFrom` (lines 1097-3494) is one function of about 2,400 lines,
  same situation. The retention-flow part (25-1068: `OperandOrigin` .. `everyReturnReaches`) is a clean pure
  move to `MirRetentionInference.fs` and can run in this landing; the `inferFrom` core is carried.

### Reviewed, not split

- `BorrowForwarding.fs` (2,779) and `BorrowAccesses.fs` (2,653) are under the threshold and each owns one
  mechanism; no cut.

## Cost and risk

About 22 new files (19 if MirRelationInference's core and MirFlowVerification are carried), each with a header,
fsproj line and architecture entry. A pure move changes no verdict; the risk is the private-to-internal
surface and the fsproj order, both caught by the build. Estimated effort: one writer session plus one
`test -Affected` run (a Mir change selects nearly the full suite, about one hour).
