# Disposition matrix: writer `process`

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| R14-1 | Accepted-fixed | design/14 §4.2 (X-6 entry, G0-1..G0-4), §4.3 DRV/MIR/TEST rows; 16 Phase 0; D-270, D-271 | Each gate is an existing DEL with a failing condition; LLVM → M2, clang → M3, LSP/MCP → M6 | — |
| R14-2 | Accepted-fixed | design/14 §4.3 (FFI, MEM rows; CG per C-3; RT C10 at M4), §4.4 (D-197 crates, ffi-1, R-P1, types, RQ-meta-12, 05a), §7.2; 16 §16.2; D-272 | No default tier; Tier 3 names borrowck, FFI generator, bridge, `cimport`, `unsafe_ops`, `std/ffi` | — |
| R14-3 | Accepted-fixed | design/14 §7.5.2; 17 §17.1; D-274 | D-Q1 ordered rejection list (">30 rules" answer) with worked H23 instance; D-Q4 F1 worked on flagship 2 | — |
| R14-4 | Accepted-fixed | design/14 §7.5.1; 16 §16.2; D-275 | One iteration (≤ 25%), then a lever per gate (15 rows) | — |
| R14-5 | Accepted-fixed | design/14 §4.1; 16 intro, §16.4; README; design/13 §7.2 corpus budget; D-273 | Writer counts (U), writer-weeks 138–193 (E) cross-checked with Buk rates; "cheaper" restated in writer-weeks (calendar is longer); corpus bounded by suite time, 186 extracted cases (D). The 18,954-line figure could not be reproduced (design/ is 17,449 lines, chapters 7,701) | — |
| R14-6 | Accepted-fixed | design/14 §7.6 evidence budget, §7.11, §7.12 ceremony audit (20 artifacts); 18 §18.2.3; 01 §1.1; README; D-276 | 6,029 files; 41% binaries; text 5.57M ≈ 21×; every "36×" in my files replaced | — |
| R14-7 | Accepted-fixed | 16 Phases 5–6; 18 §18.3.3; design/14 §4.3 STD; README; D-218, D-219, D-280 | Cuts adopted; freeze at k+1 entry (layer 1 at M5 entry); deck frozen | — |
| R10-8 | Accepted-fixed | 18 §18.3.1–§18.3.2 | Buk per project (sums to 259,305); buckets compiler/runtime/Std/C++ bridge; ratio 1.0–1.5 (U); order of magnitude | KW-12: M2 crate sizes |
| R10-6 | Accepted-fixed | design/13 §7.5, §7.5.1, §7.11; D-279 | Trace format, three seeded classes, independent oracle writer | — |
| R15-1 | Accepted-fixed | 17 preamble, §17.1 (all four fields, D-Q3/D-Q5/D-Q6 fallbacks), §17.2–§17.3 (85 rows labelled), §17.4; D-270, D-278 | `grep -c "decided; verification at M"` = 86 (85 rows + preamble) | — |
| R15-3 | Accepted-fixed | 18 §18.1 rows 45 and 51, §18.4 (G1–G22, honesty notes, both directions) | noalloc/no_panic (D-99/D-164/D-215), `@no_suspend`, 0.03%, no Try twins kept (D-211), panic without cleanup (D-136), 18:51 vs D-66, miscounts | 0.03% text: request P-2 |
| R15-4 | Accepted-fixed | 16 (labels line, every estimate E/U), README status, 02 §2.4 (D column) | Buk numbers marked as cited measurements | — |
| R15-5 | Accepted-fixed | known-weaknesses.md (KW-1..KW-21), linked from README, 16 §16.5, 17 §17.4 | Backlog items checked against matrices: R1-5, M-1, M-5 fixed elsewhere, so not listed | — |
| X-6 | Accepted-fixed | design/14 §4.2; 17 preamble; 16 Phase 0; D-270 | Six criteria | — |
| ffi-1 (4 rows) | Accepted-fixed | design/14 §4.3 FFI row, §4.4 rows, M4 exit; 16 Phases 2b/3; design/13 §7.2, TEST-LF | — | — |
| ffi-8 (README part) | Accepted-fixed | README "What makes it powerful" | Withdrawn claim replaced with the audit/debug/oracle/sanitizer wording and the D-98 scope | Deck part: P-3 |
| C-3 | Accepted-fixed | design/14 §4.3 CG/MIR/TEST rows, §4.4 | — | — |
| C-4 | Accepted-fixed | 16 Phases 2a, 3 | — | — |
| C-11 | Accepted-fixed | design/13 §2, §7.8 (object/link from M4, `--gate`, `--checks off`), §7.11, §7.14 | — | — |
| C-13 | Accepted-fixed | 18 §18.2.3; design/14 §7.11 | — | — |
| R-P1 | Accepted-fixed | design/14 §4.4 | Lattice tables and `std/task/rt/*` rows | — |
| R-X1 | Accepted-fixed | design/13 §7.3.1 L4/L5, O-1 closed | — | — |
| R-D1 (1, 3, 5) | Accepted-fixed | README; 18 row 45 and G3; 16 Phase 1 | Items 2 and 4 target 14-comparison and 12, not mine | — |
| RQ-meta-9 | Accepted-fixed | design/13 §7.2, §7.8 (E5a, E11, E13b, comptime load) | — | — |
| RQ-meta-12 | Accepted-fixed | 16 Phases 1, 2b, 3, 4; design/14 §4.2–§4.4 | — | — |
| RQ-std-32, -33, -34, -35 | Accepted-fixed | design/14 §4.2 M4 and standing checks; 18 G7, G8; 16 Phases 3–6 | — | — |
| RQ-std-39 | Accepted-modified | 02 §2.4 | Comparison column says there is no like-for-like count; 139 selectors (D-320, coordinator) | — |
| RQ-std-41 | Accepted-fixed | README design list | — | — |
| types → process | Accepted-fixed | design/14 §4.2 (G0-1), §4.3 DRV, §4.4 props/layout/coherence | — | — |
| RA-3 (coordinator) | Accepted-fixed | design/14 §4.4 `design/05a` row, Tier 3 | — | — |
| Item 8 (01) | Accepted-modified | 01 §1.1 | File counts 113/48; "non-merge"; the perf figures were not in 01, so a gate row was added with anchors verified: 177.7 ms is gate.md:**124**, 189, 313 (reader-b's 123 is off by one, P-4); GB as two rows; +27% per 217–218 | — |
| Item 9 (02) | Accepted-fixed | 02 intro, §2.2, §2.4, §2.5 | OD-7/D-96/D-95 stated; rank 4 and the zero-cost row no longer contradict D-94; 36/52/41 keywords (D-256), 139/25, 59/20, 27/30 | — |
| Item 11 (research 03/05/08) | Accepted-fixed | errata blocks at the top of research/03, 05, 08 (and 02 for 36×) | NEW-RS03-1..6, NEW-RS05-1..5, NEW-RS08-1..7 | — |
| NEW-process-1 | Accepted-fixed | design/14 §4.5; D-277 | Defect ID `D-17` collided with decision IDs (checker error) | — |
| NEW-process-2 | Accepted-fixed | design/13 §4.1, §4.3 | `[]str` in the header example; `REQ-STD-n` undefined-ID hit | — |
| NEW-process-3 | Accepted-fixed | design/13 §7.5, DEL-TEST-M4-1, -M6-1 | Differential backends contradicted D-191 (Cranelift M4, LLVM M6) | — |
| NEW-process-4 | Accepted-fixed | design/14 §7.7; design/13 TEST-A5; 02 | Keyword budget read ≤ 40 against the owner's 36 | — |
| NEW-process-5 | Accepted-fixed | 16 §16.1 D6 | "Model B; derive and module splices only" contradicted D-95 | — |
| NEW-process-6 | Deferred-with-gate | request P-5 | Research/05–07 Zaken blocks unmarked | G0-3 |
