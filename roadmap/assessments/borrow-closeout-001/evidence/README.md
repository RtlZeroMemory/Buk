# CENSUS-TRIAGE executed evidence (BORROW-CLOSEOUT-001, BP-R168)

All runs used the compiler built from `9d4f8c57f`, the final-integration head. They ran through
`machine.ps1` with private caches. Raw run directories stay under the worktree's ignored `.buk/triage/`.
`identity.json` pins their SHA-256 hashes.

| Run | Command | Result |
| --- | --- | --- |
| Oracle snapshot, batch 1 | `BUK_VERIFY=shadow-assert`; `tools/borrow-matrix.ps1 snapshot -Path <1137 census case paths and successors> -Output .buk/triage/snap` (in-process engine; every case is built with `poison-quarantine-v1`) | 1137 cases: 518 accepted, 609 rejected, 8 internal, 2 tool errors (malformed `tv16` headers); 0 oracle violations |
| Native runs, batch 1 | `.buk/triage/native_run.py`: `bukc-host build` without the oracle, then the executable runs | 512 accepted file cases ran, and each native exit equals its oracle-build exit; 6 directory cases were not run natively |
| Oracle snapshot, batch 2 | the same snapshot over 145 more cases (CENSUS-TRIAGE probes, corrected audit probes, total-verify pairs, callable-execution, view-write-landing and the WC successor corpus cases), plus 3 pair cases in `-LibraryMode published-artifact` | 2 internal errors (tv19b CMP001, c20 MIR051), 0 oracle violations |
| Native runs, batch 2 | `native_run.py` over the batch 2 snapshot | 42 accepted file cases ran, all exits equal |
| Test-method selection | `BUK_VERIFY=shadow-assert`; `buk.ps1 test -Filter` over DenseParity, BorrowRelation, BorrowBaselineExperiment, BorrowBaselineProduction, GeneratedName, ProjectionExecution, BorrowRelationNative, CallableIdentity and the MirVerifier VerifierGap tests | 310 tests: 307 passed, 3 failed (ProjectionExecution wording drift, DenseParity golden drift, the BA11 source-free test with MIR027) |
| Corpus recheck plus RuntimeOracle | the BA11 corpus cases plus `Category=RuntimeOracle`, in Production and in shadow-assert | 86 tests per mode: 82 passed, 4 failed (the BA11 MIR027 cases). The harness issued no evidence stamp because the triage records were written during the run, so these TRX are informational. |
| Reserve-twin recheck | `buk.ps1 test -Filter 'Category=Corpus&DisplayName~fail/borrow-core/list-span-token-call'` | `list-span-token-call-result-reserve` fails: it is expected to fail compilation, but it compiles |

Files:
- `cases.json`: the compact outcome of each executed case. It records the outcome, exit, oracle marker, IDs and positions, the matrix class, the corpus-header match and the native exit.
- `tests.json`: the TRX outcome of each test.
- `row-cases.json`: the executed successor or probe cases of rows that cite no case themselves.
- `identity.json`: the commit, tree, compiler image hash and raw-input hashes.

To regenerate, run `build-evidence.py <trx...>`, then `classify.py`, then `census-close.py`.
