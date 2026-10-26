# Disposition matrix: writer `types` (W3)

Files owned: `06-types.md`, `design/03-resolve-interfaces.md`, `design/04-types-hir.md`, `09-modules-build.md`,
`design/01-driver-query-cache.md`. D-ID range D-150–D-169.

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| NEW-R03-1 | Accepted-fixed | design/03 §4.3 steps 1–5 (`ResultKind`) | `Stack.Pop` GOnly / `Top` E1+G, corpus reject ZK0120 | — |
| NEW-R03-2 | Accepted-fixed | design/03 §4.3 "Mode per entry" | G entries independent; both entries kept; request to memory (R9 wording) | — |
| NEW-R03-3 | Accepted-fixed | design/03 §4.4 `PropBit::AllArgs`, indexing rule | Copy = `AllArgs(type params)` (D-48) | — |
| NEW-R03-4 | Accepted-fixed | design/03 §4.7 TypeEnc v2 (D-162) | tags 0x07, 0x1A, 0x23–0x28, abi byte; integer codes; REQ-RES-8 collision test | — |
| NEW-R03-5 | Accepted-modified | design/03 §4.1 registrations, §4.7 kind 6 `collect`, INV-RES-20 | container/key/hash done; exact payload = RQ-meta-3 (not yet merged) | M5 collector corpus |
| NEW-R03-6 | Accepted-fixed | design/03 §4.3 `AllocParam{ty,class}`, steps 2–3, `Words` example (D-292) | corpus accept | — |
| NEW-R03-7 | Accepted-fixed | design/03 §4.3 `GenericParam::Type.default`, ZK0212 | D-105 | — |
| NEW-R03-8 | Accepted-fixed | design/03 §4.2 rule 7; TypeEnc 0x18 nesting | D-103 | — |
| NEW-R03-9 | Accepted-fixed | design/03 `FnAttrs`, `DeclaredProps`, `Bound::NoDrop`, ZK0116 facts | — | — |
| NEW-R03-10 | Accepted-fixed | design/03 adopts 06 names; `Passing` in api; D-167; design/04 §7.8 | — | — |
| NEW-R03-11 | Accepted-fixed | design/03 INV-RES-5 (per-entry taint bit, no `V`) | D-46, A7 | — |
| NEW-R03-12 | Accepted-fixed | design/03 §4.6 item 2 (two bits per evaluation; layout = Target) | request to meta; RQ-meta-1 to reconcile | — |
| NEW-R03-13 | Accepted-fixed | design/03 §4.6 item 3, INV-RES-18 (D-150) | `api` pure S3 | — |
| NEW-R03-14 | Accepted-fixed | design/03 §3.1 read surface, `props_hash`, `N` entries, `P` props, hash rule 4 | — | — |
| NEW-R03-15 | Accepted-modified | design/03 §4.3 `ModuleDecls` order | RQ-meta-2 (`GenDecls`, D-178) may rename; not merged | M5 |
| NEW-R03-16 | Accepted-fixed | design/03 W1 write-backs (deep test) | `Extend` example | — |
| NEW-R03-17 | Accepted-fixed | design/03 §4.2 rule 3 | — | — |
| NEW-R03-18 | Accepted-fixed | design/03 respell, §12 renamed, Hash128 rule, NFC, ConstEnc, wildcard bucket, REQ labels, 16/64 limits | 00 paths by request | — |
| R5-1 | Accepted-fixed | design/03 §4.4 rule 9, ZK0222; 06 §6.3 example (D-158) | corpus reject ZK0222 | — |
| R5-2 | Accepted-fixed | design/04 §7.4 promise + §7.4.1 table IW-1..7; 06 §6.2 (D-157) | Buk generics-interfaces.md:66-73 | 09 cites by request |
| R5-3 | Accepted-modified | design/03 §4.4 rule 7 (instance key includes type-fn evals) | residual only; 09:235 by request | — |
| R5-4 | Accepted-fixed | 06 §6.4, design/04 §7.4 item 9 (D-155) | parity claim deleted; post-1.0 sketch | 14-comparison claim: not mine |
| R5-5 | Accepted-fixed | design/04 §7.4 item 8 (D-156), design/03 §4.4 rule 8, §4.5 item 6 | ZK0340 reject; fan24 budget case; 8000-chain accepted | mono budget in 09 by request |
| R5-6 | Accepted-fixed | 06 §6.6 HKT row (D-100) | Std sizing by request | M4 |
| R5-7 | Accepted-fixed | design/03 §4.7 `api diff` + `N` entries; design/04 §7.3 (D-160) | `Area` corpus reject ZK0330 | M6 |
| R7-1 | Accepted-fixed | 09 §9.5 option 2 + Cargo counterexample; design/01 `OptionAssignments`, `option(pkg,name)` (D-152) | — | — |
| R7-2 | Accepted-fixed | 09 §9.5 MVS table (D-161) | — | — |
| R7-3 | Accepted-fixed | design/03 §4.2 rule 9; 09 §9.2 (D-154) | worked case | — |
| R7-4 | Accepted-fixed | design/01 §4.4 scope; 09 §9.8 (D-153) | — | — |
| R7-5 | Accepted-fixed | design/03 §4.2 rule 8, worked case (D-154) | per (target, config) | — |
| R8-1 | Accepted-fixed | design/03 §4.6 (D-150); design/01 §7.12 trace, E14; 09 §9.4 | 3-module trace | M3 gate |
| R8-2 | Accepted-modified | design/01 `Eval` row, E5a (i)(ii); design/03 `shape_hash`, `H`, INV-RES-19 | RQ-meta-4 not merged | M3 |
| R8-3 | Accepted-fixed | design/01 §7.5 journal + budget table, REQ-DRV-P1/P11 (D-151) | Buk gate.md:123,186-193 | M0 |
| R8-4 | Accepted-modified | design/01 REQ-DRV-P1, E10; D-165 | 09-codegen/12 by request | M4 |
| R8-5 | Accepted-fixed | design/01 §7.13, DEL-DRV-M0-3 (D-166) | — | M0 exit |
| R4-3 | Accepted-fixed | design/03 §4.4 rule 4 (D-159/D-132) | corpus reject ZK0143 | — |
| M-1 | Accepted-fixed | design/01 §4.4 trust table (D-153) | — | — |
| OD-4 | Accepted-fixed | 06 §6.6 (D-100) | — | — |
| A1 | Accepted-fixed | 06 §6.1; design/04 `CScalar` | — | — |
| A7 | Accepted-fixed | design/03 §4.6, INV-RES-5 (D-163) | — | — |
| A9 | Accepted-fixed | 09 §9.5 manifest | — | — |
| D-99 check | Deferred-with-gate | D-164 in decisions only; design/04 §7.10 NOT written (dangling refs in 03/04) | — | successor, before M4 |
| F1 | Accepted-fixed (verified) | design/04 §7.5 R7 row, `HirStmt::ImplicitDiscard` | already fixed | — |
| F9 (01 half) | Accepted-fixed | design/01 `ModuleApi`/`ModuleBodies` rows | — | — |
| F12 | Accepted-fixed (mine) | design/03 §4.5 item 5 already correct; 12 by request | — | — |
| F13 | Accepted-fixed | design/01 command table | — | — |
| F14 | Accepted-fixed | design/01 E7/E8/E11 M5, E10 M3, DEL rows | — | — |
| P3 (mine) | Accepted-fixed | 01 §12 "if the owner accepts"; 04 Quote M4; 04 D-66 ZK0030 | — | — |
| REQ-concurrency-R-T1 | Accepted-fixed | design/03 §4.4 rule 4 | — | — |
| REQ-concurrency-R-T2 | Accepted-fixed | design/04 §7.6 item 16, §7.7, C6 (D-168 answers R-T2.3: yes) | — | — |
| REQ-meta-1..5, 8 | Deferred-with-gate | not applied (budget) | — | successor |
| REQ-ffi-5 | Deferred-with-gate | not applied (budget) | — | successor |
| REQ-compiler-C-5 | Deferred-with-gate | not applied (types writer past the 300K budget); design/01 `ModuleBodies` row exists (after S5) and needs D-200's post-S6 placement and keys | — | successor |
| REQ-compiler-C-6 | Deferred-with-gate | not applied; design/03 §4.4 `TypeProps` and the D-205 tag-distinctness check | — | successor |
| REQ-compiler-C-7 | Deferred-with-gate | not applied; design/04 `HirLambda` boxing allocator (D-201) | — | successor |
| 12-performance rows (R8-3/R8-4/R8-5) | Deferred-with-gate | not applied; exact row text is in `.wave/requests/types.md` (first bullet) | — | successor |
