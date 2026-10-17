# BORROW-QUALIFY-001 member FORGERY: completion matrix (T5.2, T5.3)

Branch `slice/borrow-qualify-forgery-001`, base origin/main `6383be76b`. Writers FORGERY-W1, W2, W3.
Design note: [forgery-design.md](forgery-design.md). States: `open`, `done` (evidence named),
`pending later sprint` (added as data at MERGE-BASE).

## T5.2 Forgery breadth

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| F1 | Scope: every family in `status/compiler-primitives.json` (11 families, 112 identities) is treated as borrow-relevant; none excluded | done | `PrimitiveForgery.rows` enumerates the five identity catalogs (112 rows); each theory runs every row (BP-R120 (1)) |
| F2 | Governance: a forgery dimension (`hir-`, `mir-`, `projection-forgery-denial`) is evidenced only per identity (theory rows enumerated from the inventory catalogs); family-wide claims are refused for those dimensions | done | `PrimitiveIdentityEvidenceAttribute` (TestHelpers.fs); CompilerPrimitiveInventoryTests reflects each theory's `Identities` rows as per-identity evidence and requires every identity of every family to have its own row in all three forgery dimensions (families without per-identity forgery evidence: **0**). Recorded deviation (W3, reversible): the older family-wide forgery claims stay as additional evidence instead of being refused, because removing their attributes edits shared test files other members own, and the per-identity requirement already makes a family-wide claim insufficient on its own |
| F3 | HIR forgery, per identity, all 112 rows, through `Hir.verify`/`verifyLibrary` | done | `HIR refuses a forged primitive identity whose genuine twin verifies`, 112 rows: builtin types HIR011 duplicate type identity (declared by module Main, so only the identity is wrong); Allocator HIR011; authenticated types and protocols HIR055 (verifyLibrary and extendPrimitiveAuthority); trusted markers HIR055/HIR080/HIR081 |
| F4 | MIR forgery, per identity, all 112 rows, through `Pipeline.tryAdmit*Unchecked` with a genuine `id` twin admitted in the same row | done | `MIR refuses a forged primitive identity whose genuine twin is admitted`, 112 rows through `tryAdmitSemanticGenericUnchecked` with the `id` twin admitted first: builtin types the located MIR019 text; Allocator MIR063; authenticated types, protocols and trusted markers MIR063 |
| F5 | Descriptor (`.bki`) forgery, per identity, all 112 rows; each row names its invariant and its genuine twin emits and loads | done | `a projected descriptor refuses a forged primitive identity whose genuine twin emits`, 112 rows: builtin type keys BKI201 (reserved); protocol keys (buk.protocol and canonical Std interfaces) BKI201 declaration outside its module identity; authenticated types BKI201 invalid typed declaration shape (MoveOnlyRoot flipped on the canonically projected type); trusted markers "invalid callable contract" |
| F6 | Vacuous evidence found: `MIR-BUILTIN-OWNER-FORGERY` asserts `isError` on `tryAdmitUnchecked`, which always returns MIR064; replaced by an admitting-twin MIR probe | done | MIR-BUILTIN-OWNER-FORGERY (`MIR verifier rejects forged Box aliases and composites`) now asserts the located MIR019 for all 47 builtin ids (5387175c0, BP-R130 (b)); no longer vacuous. Per-identity MIR rows added (F4) |
| F7 | Borrow-fact `.bki` mutation matrix on a genuine library: each mutation names its structural or authentication invariant and is refused; the genuine twin runs 42 natively (source and source-free) and still rejects its violating consumer | done | The genuine native library is SplitBoth (D1): source build 42, oracle build 42, source-free consumer 42, violating consumer SEM202 source-free. The descriptor mutation rows of F5 name their invariants; their genuine twin is the fixture input, which emits |
| F8 | FN7 producer-trust boundary recorded: a well-formed change of a producer-trusted conclusion under the trusted signer is not consumer-detectable | done | language/borrowing.md, "Disjointness and partitions": a well-formed change of a published conclusion under the trusted signer is not consumer-detectable (FN7 producer trust) |
| F9 | Cannot-forge rows: each sent as QUESTION with its argument; count published | done | 0 cannot-forge rows (BP-R120 (2): builtin protocols forged through their resolved identity, and the protocol key in descriptors); no decision-log row needed |
| F10 | Published counts: families without evidence (must be 0), cannot-forge rows | done | families without evidence: 0; cannot-forge rows: 0 |
| F11 | Pending later sprint: `PriorBackedBy` (RELATIONS) relation atom row | pending later sprint | |
| F12 | Pending later sprint: `Reclaimed of TypeId` (OWNERSHIP) relation atom row | pending later sprint | |
| F13 | Pending later sprint: CRS1 Change-source `backed_by` (RESIDUALS): forged Change-source backed_by refused by the importer | pending later sprint | |
| F14 | Pending later sprint: FN3 stage-2 joins A, B, B0 (JOINS, BP-R114) descriptor rows | pending later sprint | |
| F15 | Pending later sprint: T2.12b refinement/export backing rule (EXITS) descriptor row | pending later sprint | |

## T5.3 `Disjoint` evidence (FN7)

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| D1 | Positive: source-deleted SplitBoth library, `disjoint(result.Left, result.Right)`, consumer accepted source-free and runs 42 (native, and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`) | done | `DisjointTrustBoundaryTests` "Disjoint positive: a source-deleted SplitBoth library is accepted source-free and runs": source build 42, a build with `BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1"` 42 (BP-R139), source-free consumer 42 after deleting both sources, violating consumer SEM202 source-free |
| D2 | Negative: overlapping-result producer refused by `BorrowExports.disjointAuthenticated` (MIR061) when the library is built | done | "Disjoint negative: an overlapping-result producer is refused when the library is built": GetMutChecked(0) twice, the build fails with MIR061 "declared Disjoint is not produced by distinct exclusive loans" |
| D3 | `language/borrowing.md` trust-boundary text cites D1 and D2 | done | language/borrowing.md "Disjointness and partitions" cites both tests; its census source pin is re-pinned by forgery-census.py |

## Evidence plan rows

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| E1 | Focused selection (new class + governance + touched classes), Production and `BUK_VERIFY=shadow-assert`, TRX counted | done | PrimitiveForgery + CompilerPrimitiveInventoryTests + MirVerifierTests + MirBorrowTests + PrimitiveMemoryTests + BorrowBaselineLedgerTests: 723/723 under `BUK_VERIFY=shadow-assert` (`.buk/test-results/f4f97c7f31554120b9688404f853727e/`) and 723/723 in Production (`.buk/test-results/eb3ed3c512fe40b59e13195e72b61341/`) |
| E2 | `Slice=architecture` | done | `Slice=architecture` 192/192 (`.buk/test-results/eef12f4a2cfd4995a948d850c788506c/`) |
| E3 | `pwsh ./tools/buk.ps1 check` | done | `check` PASS (truth, format, build, architecture, locks, diff-check) |
| E4 | test-affinity rule for the new test file | done | development/test-affinity.json: `PrimitiveForgeryBreadthTests.fs` -> `Category=PrimitiveForgery` |
| E5 | Heavy evidence once under `BUK_VERIFY=shadow-assert` (BP-R142): corpus plus the borrow-matrix sample, zero verdict moves | done | `Category=Corpus|FullyQualifiedName~BorrowMatrixSampleShard` 5013/5013 (`.buk/test-results/808008c0ecf9458993bff18bd9a94289/`); every corpus and sample expectation holds, so no verdict moved |
| E6 | BP-R157: full tests/borrow-matrix snapshot (shadow-assert, poison-quarantine-v1) compared with the 6383be76b base snapshot | done | Candidate snapshot `.buk/w3-snap-cand/snapshot.json` (3182 cases, `BUK_VERIFY=shadow-assert`, `BUK_RUNTIME_ORACLE=poison-quarantine-v1`) against `borrow-core-integration-001/.buk/int2/snap-base/snapshot.json` (6383be76b compiler, 3193 cases; its 11 extra cases are total-verify cases not on this branch): 3182 common, **0 real verdict moves**, 0 text/position moves. The diff script (int2 snapdiff.py, output in forgery-evidence/matrix-snapdiff.txt) lists 2 moves, both base-side infrastructure: g1b/fx02-n-parent-local-change and g1b/runtime-v-body-look-write-after-spawn are `tool-error` in the base ("native object/executable/compiler/driver identity changed during execution") and `accept 42` here, which is their header expectation; INT2 saw the same two. `borrow-matrix.ps1 compare` fails only on the 2 base-only tv4 cases (no candidate record), not on a difference |

## Checkpoint findings (WIP, 2026-10-16)

| Row | Item | State | Evidence |
| --- | --- | --- | --- |
| F6a | Vacuous-site conversion (BP-R122): 36 sites moved from `Result.isError` to `Helpers.rejectedBeforeAuthority`: MirVerifierTests 30, PrimitiveMemoryTests 5, MirBorrowTests 1 | done | first run (Production, TRX `.buk/test-results/71cd6c01fdc14a379b31db6e50e32b31/`): 270/274 passed, 4 tests failed; the per-site diagnosis was not run |
| F6b | BP-R130 classification of the converted sites: 18 pass as converted; MirVerifierTests 6948 was a mis-conversion (valid body) and now asserts MIR064 | done | 5387175c0 |
| F6c | BP-R130 (a): 5 PrimitiveMemoryTests sites assert the exact "MIR064 invalid source map metadata: unauthenticated source map" text | done | 5387175c0 |
| F6d | BP-R130 (b): verifier gap, a MirTypeDefinition carrying a builtin TypeId (10 of 47 slipped through). Fixed: `MirVerification` refuses any of the 47 builtin ids at every phase with the located MIR019 text (definition name, type id, builtin name), the MIR mirror of HIR011; the partial hand list in MirContracts is deleted | done | 5387175c0; the 47 builtin MIR rows of F4; heavy run E5 for zero verdict moves |
| F6e | BP-R130 (c): an allocator parameter's Role relabelled Ordinary is admitted at SG. HIR has no Role rule outside Main and the entry failure reporter, so there is nothing to mirror: REPAIR carry, census row `verifier-gap/allocator-role-relabel` (owner MirContracts, open), pinned by `VerifierGap allocator-role-relabel is accepted at SemanticGeneric` | carried (REPAIR) | forgery-census.py |
| F6f | BP-R130 (d): forged Result TypeApplication FieldIds assert SG MIR022 (Production's admission); the CodegenReady miss is VC1 transform trust, recorded in trusted-base.md at the integration | done | 5387175c0 |
| F6g | BP-R130 (e): the Box holder without a MustDrop/MoveOnly root asserts the CodegenReady fingerprint refusal, named as such (no MirBox at SG) | done | 5387175c0 |
