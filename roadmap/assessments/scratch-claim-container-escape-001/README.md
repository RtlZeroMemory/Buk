# SCRATCH-CLAIM-CONTAINER-ESCAPE-001 record (C33)

Slice [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](../../slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md), split out
of [BORROW-CORE-001](../../slices/BORROW-CORE-001.md) T2.12 as the earliest landable fix (plan §8:
a demonstrated accepted-unsound reproduction). Branch `slice/scratch-claim-container-escape-001`,
base `ef13ad251` plus the Sprint 1 integration tip `4db75f56d` (merge `63c0cb476`). Coordinator
rulings BP-R16, BP-R19, BP-R21.

**Interim deviation (BP-R19).** Every build of this slice so far ran with `NuGetAudit=false` set for
that command only (the pinned runtime pack 10.0.11 fails restore on NU1902/NU1903 until
BUILD-RUNTIME-PATCH-001 lands). No such build is final evidence; the final evidence reruns after
BUILD-RUNTIME-PATCH-001 reaches this branch through main.

## The reproduction

Before the fix both probes were accepted. Sprint 1 T1.4 recorded original c3's ordinary run crashing
(`0xC0000005`) and c1's oracle run exiting 125 with the violation marker; this slice reproduced c3's
crash and c1's ordinary exit 42 on its own build. Accepting either breaks
`language/memory-allocation.md`: scratch storage cannot escape, including through retention into a
longer-lived container.

## The owner and the fix

Localization (hand probes, reproducible from the corpus cases below):
- a claim retained in the same body and stored into a List returned from the scratch block was
  already SEM351 (`g10-scratch-claim-direct-escape`, `g10b-retain-claim-escapes`);
- the same claim reached through a call (`source.One()`, whose inferred contract is a non-transfer
  `BackedBy(result, [self])`) was accepted: the scratch-backing recovery followed only transfers and
  undescribed results;
- c3 and c1 cross a helper with two Change inputs (`Step(change source, change items)`;
  Std.Kernel's `CollectStep[I](change iterator, change items)` for c1). No contract can state that
  flow (a Change input is never a retention source), and the callee did not reject it because a
  retained claim lends nothing of its source.

Under BA8 as ratified ("a value moved between two Change inputs is not retention and stays an escape
in the callee"), allocation backing is a dependency (ruling BP-R21). Two repairs of that one owner:
1. `BorrowRecovery` (`backedArguments`, `BorrowCalls.resultBackingSources`): the scratch-backing
   recovery follows a call result into each argument whose allocations it lives in (non-transfer
   `BackedBy` result sources); the borrow recovery is unchanged.
2. `BorrowForwarding.storesIncomingDependency` (was `storesIncomingCallable`): a value stored into a
   Change input that carries another Change input's allocation backing (a claim retained from it, an
   owner moved out of it) is a callee escape, SEM351 at the store, as a callable from another
   parameter already was.

The conformance half (ruling BP-R21 C) already holds under CONFREF1: a member keeping self's
allocation backing does not refine a slot stating `ItemRelation = .Independent` (SEM356, P6;
BKI202 for imports). `scratch-claim-container-independent-item` pins it on the c1 shape; an inferred
associated relation normalizes to the member's exact backing (CONFREF1), so the specialized
`CollectStep` sees it and repair 2 rejects the store.

## Verdict changes

Every flip below is the gate-4 exception of ruling BP-R21: the soundness reproduction (c3's crash,
c1's oracle catch) plus ratified BA8 and CONFREF1. Each flipped source stays as a SEM351
regression, located at the user's call (ruling BP-R24): a store inside a dependency's generic body
is reported at the call that instantiates it, with a note naming the body
(`Std.Kernel.CollectStep`). Proposed decision CB1 would restore each original shape.

| Case (before → after path) | Before | After | Unsafe twin | Census row |
| --- | --- | --- | --- | --- |
| C33 c1: `fail/memory-safety/scratch-claim-container-collect` | accepted; oracle 125 | SEM351 at the Collect call | (itself) | `claim/C33/c1` closed |
| C33 c3: `fail/memory-safety/scratch-claim-container-loop` | accepted; native crash | SEM351 at Step's store | (itself) | `claim/C33/c3` closed |
| `run/memory-safety/g10b-collect-shared-claim-valid` → `fail/memory-safety/g10b-collect-shared-claim-change-helper` | exit 42 | SEM351 at the Collect call | `scratch-claim-container-collect` | `residual/CB1/g10b-collect-shared-claim-change-helper` |
| `run/memory-safety/g10b-loop-shared-claim-valid` → `fail/memory-safety/g10b-loop-shared-claim-change-helper` | exit 42 | SEM351 at Step's store | `scratch-claim-container-loop` | `residual/CB1/g10b-loop-shared-claim-change-helper` |
| `run/memory-safety/g3c-default-collect-fail-path-closes` → `fail/memory-safety/g3c-default-collect-claim-change-helper` | exit 41 | SEM351 at the Collect call | `scratch-claim-container-collect` | `residual/CB1/g3c-default-collect-claim-change-helper` |
| `run/relations/confref-collect-forwarded-item-field` → `fail/relations/confref-collect-forwarded-item-field-change-helper` | exit 42 | SEM351 at the Collect call | `scratch-claim-container-collect` (same store, inferred relation) | `residual/CB1/confref-collect-forwarded-item-field-change-helper` |
| borrow-matrix mirrors `g10b/g10b-{collect,loop}-shared-claim-change-helper`, `g3c/default-collect-claim-change-helper` | accept | reject SEM351 | as above | as above |

Coverage kept: `run/memory-safety/collect-fail-path-closes-valid` (and its `g3c` mirror) drives the
same Collect → CollectIntoList → CollectStep path and Collect's discharge of a collected item on the
iterator's failure path (exit 41, natively and under the corpus oracle), with items that keep no
backing of the iterator (a raw counter pointer). It replaces the removed perf-parity rows; each
fixture's `#c33-replaced` note records the old and new values. ModeParity keeps the R69 case in its
rejected form. Coverage lost until CB1: an accepted Collect over a conformance that forwards its
member's relation (R69's run form).

## Infrastructure note

On this branch's base, the seven `run/recursive-storage/deep-*` corpus cases (1,000,000 allocations
each) time out after two minutes in the corpus runner, also when run alone. The corpus runner now
builds every run case under the poison-and-quarantine oracle (Sprint 1 integration); the same
program built without it runs in under five seconds. This slice changes no code generation; the
row belongs to Sprint 1's integration.

## Census rows (for the Sprint 1 census join)

| Row | Kind | Partition | Verdict | Mechanism | Owner | Std impact |
| --- | --- | --- | --- | --- | --- | --- |
| `claim/C33/c1`, `claim/C33/c3`, `claim/C33/read-through-control` | soundness | programme-owned | closed by executed SEM351 regressions | BA8 Change-to-Change allocation backing | this slice | none |
| `residual/CB1/g10b-collect-shared-claim-change-helper` | false-rejection | residual | NEW | a Change input as a retention source for allocation backing | owner decision CB1, then BORROW-PRECISION-001 or the Std rewrite | Collect over claim-retaining iterators is rejected |
| `residual/CB1/g10b-loop-shared-claim-change-helper` | false-rejection | residual | NEW | same | same | none (user helper) |
| `residual/CB1/g3c-default-collect-claim-change-helper` | false-rejection | residual | NEW | same | same | Collect over claim-retaining iterators |
| `residual/CB1/confref-collect-forwarded-item-field-change-helper` | false-rejection | residual | NEW | same | same | Collect over iterators whose ItemRelation forwards the receiver |
| `precision/v11-call-result-backing-loan` | false-rejection | programme-owned | REPAIR | caller-side backing loan of a non-transfer `BackedBy` source loans the source place, not its allocation backing: `return source.One()` (claim in outer storage) is SEM351 "outlives 'source'" | BORROW-PRECISION-001 (CB1 narrowing) | none |
| `internal-error/v6-holder-mir062` | internal-error | programme-owned | REPAIR | MIR062 "relation contract of function was not produced" for a must_drop holder of a call result returned from scratch | TOTAL-VERIFY (TV-10) | none |

## Located diagnostics in dependency generics (ruling BP-R24)

Before, a rule broken inside a dependency's generic body (Std.Kernel's `CollectStep` reached from
`Iterator.Collect`) was reported with no span ("in a closure"): the applications a capsule body
demands for an already-existing key never inherited the consumer call that started the chain.
`ImportedGenericHir` now records each application's first demander (new or existing) and gives an
application without its own anchor the nearest anchored ancestor's call; `MirMaterialization`
stamps the demanding application's anchor on applications it interns. `BorrowDiagnostics` names a
dependency template by its declaration key and `MirSourceDiagnostics` adds the note "the operation
is in the body of 'Std.Kernel.CollectStep', instantiated by this call".

## Control (iii)

`tests/fixtures/runtime-oracle/c1-read.buk` keeps c1's types and iterator but no longer escapes
safely (that is SEM351 now). Its claim leaves the scratch region only through the unsafe native
observer: `oracle_observe` keeps the claim's control address inside the region, and after the region
`oracle_report` reads the payload and performs the escaped claim's release (the strong-count
decrement normal cleanup does). Ordinary: exit 42, stdout `00000028`. Oracle: stdout `dddddddd`,
exit 125 with the violation marker (the quarantine sweep catches the write). A read-only escape is
outside T1.4's stated detection limits: a read alone shows the poison bytes but no marker (exit
`0xdddddddd + 2`), since the oracle detects writes to quarantined memory. `c1-safe.buk` (O22) uses an inline collect loop.

## Proposed decision

CB1 (development/decision-log.md): a Change input as a retention source for allocation backing only,
with the caller-side backing loan narrowed to allocation backing. Owner ratification required; not
implemented.

## Evidence (interim builds, BP-R19)

All runs on this branch's worktree, `NuGetAudit=false` per command; none is final evidence.
- Heavy run at `82a6b2b38` (corpus, borrow-matrix sample, PerfParity, `Slice=architecture`,
  RuntimeOracleTests, ModeParityTests): TRX
  `.buk/test-results/629ed8b83de04cfc9bff0c2cbdbacd4e/k3nig_NULLPTRXDE_2026-10-15_00_37_43_net10.0.trx`,
  5,609 executed, 5,602 passed, 7 failed: the seven `run/recursive-storage/deep-*` timeouts of the
  infrastructure note, unchanged by this slice.
- Focused run at `82a6b2b38` (the Collect/claim corpus cases, the C33 oracle rows, ModeParity):
  97/97.
- Borrow matrix `g3c`, `g10b`, `m7`, `g10` at `ed99ed0be`: 223/223 ok.
- Std grants pass; `grants -Manifest` builds bsum, Rift and Weave.
