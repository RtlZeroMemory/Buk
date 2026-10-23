# BORROW-CLOSEOUT-002 C10b completion matrix (harness and evidence, part 2)

Writer C10b-1, branch `slice/borrow-closeout-002-c10b-001`, base `3cf422e1c`, MERGE-BASE integration
`854a229e9` (contains C10 part 1, `1a34f459a`). Rulings applied: CO-R15, CO-R16(b), CO-R56, CO-R57,
CO-R64 (extension point only), CO-R80 (GO on the plan; exits covered; Production identity over exes,
objects and LLVM text in both build modes; forged Disjoint only if exact; SEM075 forms). No member
review (CO-R57): this record is part of final review surface 3 (integration/harness).

| Item | Disposition | Owning change | Evidence |
| --- | --- | --- | --- |
| 1a OwnedArray initializer seeds (CO-R16 b) | done | `tools/generate-borrow-matrix.ps1` family `elemprovarray` (the `elemprov` shapes with an OwnedArray container whose initializer allocates each element; W picks the callback's and the array's allocators; C1's `u-oa-*` / `v-oa-*` probes) | PENDING |
| 1b recorded soaks | PENDING | `fuzz -Target borrow-program -Seed 1 -Cases 500 -Seconds 5400`, `fuzz -Target bki-relation -Seed 1 -Cases 20000 -Seconds 1800` (the gate-table budgets of the 2026-10-17 records) | PENDING |
| 1c fuzz controls rerun | PENDING | `tests/fuzz/controls/controls.json` | PENDING |
| 2 stack-lifetime oracle | PENDING | see "Stack-lifetime oracle" | PENDING |
| 3 BKI253 extension | PENDING | see "BKI253" | PENDING |
| 4 FUZZ L2 Reclaimed | PENDING | C10-1 (`FuzzBki.reclaimTwinWith`, `FuzzTests.ReclaimTwin`, in the soak) | PENDING |
| 5 `fails A \| B [noalloc]` (SEM075) | PENDING | see "Failure-set effect lists" | PENDING |
| 6 package-dir census cases | PENDING | see "Census package cases" | PENDING |
