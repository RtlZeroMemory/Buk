# BORROW-CLOSEOUT-002 C10 completion matrix (harness and evidence design)

Writer C10-1, branch `slice/borrow-closeout-002-c10-001`, base `3cf422e1c`. Rulings applied: CO-R10
(content-anchored Markdown pins), CO-R14 (closure-keyed case pins), CO-R15 (no prompt-gated
actions), CO-R16 (oracle and generator findings), CO-R19 (concurrent self-test; records), CO-R21
(stop at T7, READY).

| Task | Disposition | Owning change | Evidence |
| --- | --- | --- | --- |
| T1 pin-from-working-bytes guard | done | `tools/borrow-matrix.ps1` `Get-UncommittedFormInputs` (census refuses a hashed input whose working bytes differ from git's stored form); ledger `BorrowBaselineLedger.uncommittedForm` over every `sourceFiles` and test-method pin | `BorrowBaselineLedgerTests.pins from working bytes outside their committed form are refused` (CRLF twin refused, LF twin admitted; fails before the fix: base census admitted CRLF bytes) |
| T2 census-pinned docs vs docs profile | done (CO-R10) | Markdown `sourceFiles` pins carry `anchors` (line SHA-256 + advisory line); `truth` checks them build-free (`Get-CensusAnchorErrors`, `tools/buk.ps1`); ledger checks anchors resolve and equal the cited rows; census.json and whole-file (sha256) pins are test inputs for docs/foundation (`Get-CensusPinnedPaths`, `Assert-ProfileCoversChanges`); migration/re-pin `roadmap/assessments/borrow-closeout-002/census-anchor-repin.py` | `content anchors admit unrelated document edits and refuse cited line edits`; `injected reconciliation faults are refused` (anchor-drift, anchor-loss, uncited-anchor, markdown-whole-file-pin, source-drift); harness self-test `Test-CensusAnchorDetection` and the census-pin cases of `Test-DocsProfileFixture` |
| T3 harness-self-test in stdlib-core | done (CO-R19) | `development/agent-workflow-profiles.json` (all three building profiles); `$script:ConcurrentProfileSteps` runs it as an isolated child concurrently with `tests` (fixture repositories; its one real test run reads the verified build and leaves no record evidence) | `harness-test` PASS (twice); `profile-step -Step harness-self-test` route is the existing child route |
| T4 evidence-claims preflight | done | `identity` lists `truthClaims`; `validate` calls `Assert-TruthClaimsMapped` before the slot | harness self-test cases: unmapped, mapped to no test, mapped twice |
| T5 replay collection versioning | done (CO-R14) | case `inputSha256` keys on the `deps` Std closure (`Get-CaseLibraryPackages`, `Get-CaseLibraryInput`; fail closed to the whole tree); projection also emits `wholeInputSha256`, which the ledger and the replay consumer admit (`BorrowBaselineLedger.observedInput`), so no re-capture is needed now; the global library identity check is gone | `projected Std closures are the loader's package graph and the prelude loads none`; `case pins change only with their own Std closure`; BorrowBaselineLedger+Replay 101/102 then the 1 fixed and rerun (TRX `.buk/test-results/c3ff059d074b4a63a9f8d15706520598/`) under shadow-assert |
| T6 integration-census-repin Theory ids | done | `roadmap/assessments/borrow-core-001/integration-census-repin.py` (`method_body` strips the Theory argument list; dotted display names); skips anchored pins; a change of `tools/borrow-matrix.ps1` explains input drift | probe: every census test-method case resolves except `solver-evidence/raw/C06-{coincident,after}`, whose method was renamed in 2ec551874 (record for CO-INT) |
| T7 FUZZ L2 + generator L1-L3 | partial; rest to C10b | generator families `elemprov` (L1 exchange + CO-R16(b) two-allocator provenance), `changesource` (L3 CRS1), `reclaimtake` (L2) in `tools/generate-borrow-matrix.ps1`; bki-relation Reclaimed twin with forged declaration dispositions (`FuzzBki.reclaimTwinWith`, `reclaimVariant`; `FuzzTests.ReclaimTwin`, also in the soak) | 72 + 24 family cases all `ok` under the oracle (no wrong-code); `bki-relation Reclaimed twin ...` passes. Not done: a recorded soak and a rerun of the borrow-program fuzz controls (new families change the draws) |
| T8 probe memory ceiling | done (applied by the coordinator) | `.buk/c10/machine-memory-ceiling.patch` | probe: a 1 GB child killed at a 0.5 GB ceiling (exit 137); exit codes pass through |

## Records for CO-INT
- Named limit (T5.6 table): the poison-quarantine oracle detects writes to retired heap or region
  memory (guards and the quarantine sweep); a READ of retired memory prints no violation line and is
  detected only through value divergence (the poison pattern changes the exit). Scratch-region ends
  are instrumented (`buk_oracle_region_end_v1`). Matrix and fuzz classify an accepted exit other than
  the expected one as wrong-code.
- Census cases `solver-evidence/raw/C06-coincident` and `C06-after` name a method renamed in 2ec551874.
- End-of-merges commands (integration root, after the last merge):
  `python roadmap/assessments/borrow-closeout-002/census-anchor-repin.py --apply`, then
  `python roadmap/assessments/borrow-core-001/integration-census-repin.py <base> --apply`, then the
  ledger run (`test -Filter "FullyQualifiedName~BorrowBaselineLedgerTests|FullyQualifiedName~BorrowBaselineReplayTests"`).
  No replay re-capture is needed (whole-library keys stay admitted while lib/ is unchanged; a lib/ edit
  makes affected observations stale as before).
- This branch carries a migrated census.json (anchors + closure-keyed case pins); re-run the two
  scripts after merging.
