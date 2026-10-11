# PERF-VERIFY-001 member CONFREF: completion matrix

Member CONFREF (decision CONFREF1, owner-ratified 2026-10-11, rulings R61, R65,
R66) of the Sprint 3 integration wave of
[PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md), on branch
`slice/perf-verify-001-confref`, base `9896ec5d` (the integration tip). Tier C
(language semantics). Numbers are member evidence on a shared machine.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note

**Owner of the defect.** `RelationDescriptor.refines` (`src/Buk.Base/BoundaryRelations.fs`)
dropped a result `BackedBy` source that is neither a transfer nor lent ("allocation
backing is not compared; every contract admits it implicitly"), while a caller's
loans (`RelationDescriptor.lending`, `BorrowIssue` call loans) keep exactly those
sources as `BackingLoan`s. So a member that backs its result by a Change or Look
input refined a slot that states nothing, and a call through the slot (SemanticGeneric)
and the same call resolved to the member (Instantiated, Primitive) issued different
loans: R50(a), R52.

**One rule, one owner.** `refinesWith comparesBacking` is the one refinement;
`refines` (callable coercions, SEM359, unchanged) and `refinesConformance`
(allocation backing compared; only a transfer from a Take input whose type holds no
view is not compared, since it issues no loan) are its two modes. Every
conformance-versus-slot check uses `refinesConformance`:

| Check | Where | Diagnostic |
| --- | --- | --- |
| P6 member and default-body refinement | `MirSummaryScheduler.refinesContract` (members, defaults, P3b) | SEM356, new internal `ContractMismatch.BackingMismatch` (member, backed result path, input) |
| P3b associated-relation normalization | `MirSummaryScheduler.associatedRelations` (`matches`, `derive`) | SEM356 `UndeterminedAssociatedRelation` when nothing holds |
| Verifier conformance invariant | `MirContracts.invalidConformanceTarget` (stated slots, as before) | MIR invariant |
| Imported `.bki` conformance | `ProjectionConformanceVerify` member check | BKI202 `relations=False` |

**Inference (R65 B).** A forwarded or sealed-inferred associated relation that no
preset states (an item backed by the iterator's allocation without a borrow)
normalizes to the exact relation unapplied from the members, after today's derive
and the unique preset, verified by the same strict `matches` (iteration.md: "unique
normalized relation"). No new syntax.

**Inference scope (failed hypothesis kept).** A first fallback derived the exact
relation from *any* member; it accepted `ie23-nongeneric-control`,
`ie23-generic-forwarded-borrowing-next`, `fail/relations/forwarded-relation-underivable`
and matrix `sf-generic-conformance-forwarded-in-lib` /
`sf-imported-generic-struct-forwarded` (decided SEM356 rejections: a borrowing member
does not authenticate a forwarded relation). The fallback is restricted to members
independent but for allocation backing (`backedOnly`: every relation is a result
`BackedBy` from non-transfer inputs), exactly the class whose backing the old rule
dropped; all five stay rejected.

**Migrations (SB7, R65 A, R66).** Std.Kernel `Iterator.Collect` states
`[backed_by(result, storage)]`. The seven corpus `Source.Claim` cases and their seven
matrix mirrors gain an associated relation (`relation ClaimRelation = .Independent;`,
the slot applies it, the conformance states `.Forwarded`), which normalizes to the
member's exact `backed_by(result, self.State)`. A first migration stated
`[backed_by(result, self)]` on the slot (failed hypothesis kept): whole-receiver
backing is coarser than the member's field backing, and the three run cases whose
claim leaves the owner (`g10-interface-claim-returned-valid`,
`g10b-interface-claim-outer-valid`, `hir004-scratch-use-catch-interface-claim-valid`)
became SEM351 (the parent compiler rejects that spelling identically). The two
Iterator cases (`g10b-collect-shared-claim-valid`, `g3c-default-collect-fail-path-closes`,
and mirrors) need no source change (inference). Comments that documented G10B's
implicit rule are rewritten.

## Pricing (uncommitted instrumentation at `9896ec5d`)

Strict member leg only, `test -Filter "Category=Corpus|Category=BorrowMatrixSample"`:
4766 rows, 12 failed, all violators (9 corpus rows, 3 matrix shards naming 9 matrix
cases); Std 0 member violators (`grants`: 20 packages prepared); dogfood bsum, Rift,
Weave 0 (`grants -Manifest`). The strict defaults leg (R65) then added one Std
violator, `Iterator.Collect` (R66).

| Class | Cases | Migration |
| --- | --- | --- |
| A: plain slot states nothing, member returns `self.State.Retain()` | corpus run: g10-interface-claim-returned-valid, g10-interface-retained-claim-valid, g10-interface-scratch-claim-inside-valid, g10b-interface-claim-outer-valid, borrow-fix-g6a/hir004-scratch-use-catch-interface-claim-valid; fail (SEM351 kept): g10-scratch-claim-direct-escape, g10b-interface-scratch-claim-escapes; their 7 matrix mirrors | the Source interface gains an associated `relation ClaimRelation = .Independent;`, its Claim slot applies it and each conformance forwards it (`.Forwarded`); the first hypothesis, the slot stating `[backed_by(result, self)]`, failed (three run cases became SEM351; see the design note) |
| B: empty `conform Resources to Iterator;`, Next backs `result.Some.State` by `self.State` | g10b-collect-shared-claim-valid, g3c-default-collect-fail-path-closes; 2 matrix mirrors | none: exact relation inferred |
| C: Std default body allocates its result in `in storage` | Std.Kernel `Iterator.Collect` | slot states `[backed_by(result, storage)]` (R66) |

## Matrix

Head `a55cb050` (implementation) unless noted. Base `9896ec5d` runs used the throwaway
worktree `perf-s3-confref-exp` (removed).

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| Find the owner and price | done | pricing above; `IMPLEMENTED CONFREF price` | rulings R65, R66 |
| One refinement with a backing mode | done | `BorrowRelationTests.conformance refinement compares allocation backing that callable refinement admits` (in the run below) | `refinesWith`; `refines` (SEM359) and `refinesConformance` |
| P6 members and defaults (SEM356, `BackingMismatch`) | done | corpus `fail/relations/confref-slot-unstated-backing` (SEM356 @ 17:5, member), `confref-independent-item-backing` (@ 21:5, member), `confref-default-unstated-backing` (@ 11:5, default body); message names member, backed path, input and "the interface contract is declared here" | |
| Failing-before | done | at base all three fail cases compile (`expected compilation to fail, but it succeeded`), and the hostile test fails with `forged member allocation backing was admitted: Ok ()`: 4 failed of 5 (the run control passes at both) | |
| Correctly declared conformance accepted | done | corpus `run/relations/confref-slot-states-backing` (exit 42); migrated run cases (below) | |
| P3b normalization strict, backing-only exact fallback | done | `g10b-collect-shared-claim-valid`, `g3c-default-collect-fail-path-closes` and mirrors accepted unchanged; `ie23-*`, `forwarded-relation-underivable`, `sf-*-forwarded-*` keep SEM356 | failed first hypothesis in the design note |
| Verifier invariant strict | done | `MirContracts.invalidConformanceTarget` uses `refinesConformance`; whole corpus and matrix sample green | its empty-slot carve-out (Map's default Owned fact) is unchanged; P6 and BKI202 enforce CONFREF1 for Independent slots |
| Imported `.bki` (BKI202) strict, hostile forged conformance | done | `ProjectionFormatTests.projected conformance rejects member allocation backing its slot does not state`: valid projection admitted; forged member contract with `BackedBy(result <- self.Inner)` rejected `BKI202 ... for 'Read' ... relations=False ... accesses=True` | |
| Migration class A (14 files) | done | corpus and matrix sample green; full-diagnostics comparison: only line moves | forwarded associated relation |
| Migration class B (inference) | done | as above, no source change | |
| Migration class C (Std `Iterator.Collect`) | done | `grants` (20 Std packages prepared, strict numeric policy compliant); `bukc explain api` base vs head Kernel (parent compiler): one changed declaration, `Iterator`, `Collect` gains `relations[BackedBy(result <- storage)]` | R66 |
| Std parity goldens (R66) | done | `#decided-delta` files `confref1-over-t1-11` (25 keys), `-t1-7` (2), `-t2-1` (34), `-t3-13` (41: 14 Kernel payloads, 27 wire `closure` keys); only `Buk.Std.Kernel`/`Buk.Std.Platform` `.bki` payloads and wire closures move, no object, executable, LLVM text, selection or diagnostic; source-driven only: the parent compiler on the same Std sources reproduces all 323 PerfParity and 456 ImportFacts/WireClosure captured keys byte for byte; pinned by `NativeOutputParityTests.CONFREF1 deltas replace only the Kernel and Platform interface payloads` | |
| t3-3 (ReclaimPlanParity) | done | `confref1-over-t3-3` replaces the three migrated run cases (source changed); chain applied by `PrimitiveParity.goldenChain` | |
| t3-7 (DenseParity) | done (unchanged) | fails identically at base and head (`alias-write-live-closure`, pending INT's R58(3) re-capture); captured goldens base vs head: 200 of 200 entries equal | not CONFREF's |
| Whole corpus and borrow-matrix sample | done | `test -Filter "Category=Corpus|Category=BorrowMatrixSample"`: 4770 executed, 4770 passed (TRX `96c4d029...`) | |
| Projection, architecture, gates, parity, relation tests | done | `Slice=projection|Slice=architecture|FactProducerGate|PrimitiveInventory|Category=PerfParity|ImportFacts|WireClosure|BorrowRelationTests`: 1054 executed, 1053 passed, 1 failed = the base t3-7 failure above (TRX `bebca0e2...`) | |
| Std grants, dogfood builds | done | `grants` pass at head (strict numeric policy compliant); `grants -Manifest dogfood/{bsum,Rift,Weave}/buk.toml` pass at `c78b009b` | the Kernel source change makes seven tracked locks stale; regenerated with `locks -Apply` (source identities only) |
| Full-diagnostics comparison against `9896ec5d` | done | INT's tool (`run-dump.ps1`, `compare.py`) in throwaway worktrees: corpus 4734 in both, 2 changed, 4 only after (the new cases); matrix sample 3005 in both, 2 changed. All four changes are the migrated fail cases `g10-scratch-claim-direct-escape`, `g10b-interface-scratch-claim-escapes` (corpus and matrix): SEM351 unchanged, primary and related spans move by +5 lines (the migration's added lines) | only source-driven moves |
| mirWork base and head | done | numeric policy strict: 7,165,127 (base `9896ec5d`) to 7,161,527 (head), -3,600; distinct 1,301,765 to 1,301,525 | |
| Docs | done | `language/borrowing.md` (refinement and joins), `language/iteration.md`, `language/generics-interfaces.md`, `std/collections.md` | |
| Decision-log CONFREF1 row | done | ratified and implemented text | AWAIT's branch carries the proposed row; the integration writer keeps this one |
| Ledgers | done | `lang.borrow-core` evidence `CONFREF1.conformance-backing-refinement-corpus`, `CONFREF1.backing-only-associated-inference`, `CONFREF1.hostile-imported-member-backing`; `std.kernel` `CONFREF1.collect-states-storage-backing` | |
| `check` | done | `pwsh ./tools/buk.ps1 check` passes at `c78b009b`; PerfParity/ImportFacts/WireClosure rerun after the lock regeneration: 504 executed, 503 passed, 1 failed = base t3-7 | |
| Callable coercions (SEM359) keep implicit backing | out-of-scope(owner follow-up; CONFREF1 covers conformances, R65) | | a callable value's contract and a directly resolved target could be unordered the same way |
| BorrowRecovery's G10B interface-slot backing recovery | out-of-scope(DENSE region; conservative) | | still load-bearing for exempt transfers (a Take input whose type holds no view is never compared; FINAL-CONFREF F1): comment reworded at integration, pinned by `fail/relations/confref-exempt-transfer-escape` (probe p7, SEM351) |
| Instantiated seam removal | integration-only(R61: after CONFREF and APPFACTS1 merge) | | not touched |
