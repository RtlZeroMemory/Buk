# Disposition matrix: writer `reconcile-a`

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| D-99 check (types' unfinished §7.10) | Accepted-fixed | design/04 §7.10 (NA-1..5, NP-1..4, worked example), §4.2 `AllocArg`; D-300 | D-164, D-215 rules restated; corpus reject ZK0171, ZK0172 | — |
| Own-code tables (types' unfinished) | Accepted-modified | design/04 §11.1 (ZK0300, ZK0330, ZK0340–ZK0342); design/01 §11.1 (ZK0755, ZK0756); design/03 §11.1 (+ZK0264) | ZK0350–ZK0352 were never used in any text; withdrawn for ZK0171/ZK0172 (D-300) | — |
| REQ-meta-1 | Accepted-fixed | design/03 §4.6 item 2, `EvalResult.unsafe_reached`, `V` payload | D-174, D-176 text verbatim | — |
| REQ-meta-2 | Accepted-fixed | design/03 §3.1 (`gen_output`, `gen_decls`), §3.2, §4.1 (`constructed`, `DeclKind`, rule 3 bounds pending), §4.3 (order inside S3, ZK0631, ZK0651, `api` for generated items), `EvalPurpose::Construct`; design/00 §5 row | D-173, D-178; `ModuleDecls` is now a view (D-302) | — |
| REQ-meta-3 | Accepted-fixed | design/03 §4.1 rule 4 (`@register(r)`, ZK0661), §4.7 `collect` payload and sub-hash table, hashing rule 6, `H`/`shape_hash`, INV-RES-20 scope, DEL-RES-M5-1 | D-175, D-177 | M5 |
| REQ-meta-4 | Accepted-fixed | design/01 §4.2 `Eval` reads, `GenOutput`/`GenDecls` rows, `collect` in `ModuleInterface`, REQ-DRV-E13b | D-175, D-177 | M5 |
| REQ-meta-5 | Accepted-fixed | design/04 §4.2 `Quote` type, §7.11 (quote checking, ZK0656/ZK0657, ZK0627, constructed `TypeDef`) | D-170, D-172; corpus reject ZK0627 | M4 |
| REQ-meta-8 | Accepted-fixed | 09 §9.5 `[comptime] steps` and budget text; §9.7 roots and ZK0623; 12 §12.5 comptime rows | D-179; R8 budget input labelled E | M5 |
| REQ-ffi-5 | Accepted-fixed | 09 §9.5 manifest (`pkg`, `pc_paths`) and native-link paragraph | D-239; flag allowlist and lock | M4 |
| 06 edge rows (D-155..D-160, D-105, D-220) | Accepted-fixed | 06 §6.8 (eight rows) | — | — |
| 09 §9.4 `@register` | Accepted-fixed | 09 §9.4 `collect` row and "registration is an S3 fact" bullet; `inline` after bodies (D-200) | D-177 | — |
| D-151 journal overlay | Accepted-fixed | design/01 §7.7 row | ≈ 3 MB is **E** | — |
| REQ-compiler-C-5 | Accepted-fixed | design/01 §4.2 (`ModuleInterface` S3, `ModuleBodies` S6b, `ZkiFile`, `BodyMir` reader calls, `Instance` `props_read`, `Link` = `LinkKey`), §2 owner table per 00 §2 | D-200, D-205, D-302 | — |
| REQ-compiler-C-6 | Accepted-fixed | design/03 §4.4 `TypeProps.cancel_case`; §4.3 odd-tag check; §3.2 `ModuleBodies` source | `interior` was already present; D-207, D-301 | M2 |
| REQ-compiler-C-7 | Accepted-fixed | design/04 §4.2 `HirLambda.env_alloc`, §7.7 boxed environments | D-201, D-222 | M3 |
| R8-3 (12 rows) | Accepted-fixed | 12 §12.5 persistence table and T6 derivation | design/01 §7.5 rows, **E** | M0/M2 |
| R8-4 (12 rows) | Accepted-fixed | 12 §12.5 T4, T6, T7, T8, T10 per platform; 09 §7.4 instance partitions per file | D-165, D-202, D-303, D-304 | M4 |
| R8-5 (12 summary) | Accepted-fixed | 12 §12.5 M0 benchmark summary | D-166 | M0 exit |
| D-179 rows | Accepted-fixed | 12 §12.5 compile-time clean-build table | design/08 §7.14 arithmetic, **E** | M5 |
| REQ-types (12 §12.4 coherence, E13, generics) | Accepted-fixed | 12 §12.4 Generics row (D-156, D-157), §12.6 E13/E13b | coherence row was already correct | — |
| REQ-types (09 §7.1, §7.2, §7.4) | Accepted-fixed | 09 §7.1 budgets (D-156, cites 04 §7.4.1), §7.2 type-function results, §4 `Space` | R5-3; D-157 | M2 |
| REQ-types (00 §5, §3) | Accepted-fixed (verified) | already applied by the compiler writer; 00 §5 `GenDecls` row added | — | — |
| REQ-types (05 `FailHandling`) | Accepted-fixed (verified) | applied by the compiler writer | — | — |
| REQ-memory-M1 | Accepted-fixed | design/03 §4.3: `ParamDep.source: ParamIdx`, `DepSource::FnValue` deleted, `DepVia::BorrowedAlloc`, `WriteBack.checked_at_caller`, rule G closure (D-112), user view sources borrow (D-111) | (a), (b), (e), (g) were already present | — |
| REQ-memory-M2 | Deferred-with-gate | design/04 §7.7 states D-110's capture rule; 03-language is not mine (RA-5) | — | coordinator reroute (RA-5) |
| REQ-memory-M5 | Accepted-fixed | design/09 §7.3 result placement and `const` placement | D-115, D-195, D-113 | M2 |
| REQ-memory-M6 | Accepted-fixed | 12 §12.7 allocator-handle row | price list of design/16 §6.2 | — |
| REQ-std-1 | Accepted-fixed | design/04 §4.1 item 6, `AllocArg::Adapted`; design/03 `InSlot` in `AllocParam` | D-210 | M2 |
| REQ-std-2 | Accepted-fixed | design/04 §4.1 item 5 (ZK0173, ZK0174, ZK0177) | D-105, D-210 | M2 |
| REQ-std-3 | Accepted-fixed | design/04 §7.5 "projections" row | projections admitted; `Never` leaves the set | M2 |
| REQ-std-4 | Accepted-fixed | design/04 §7.10 | ZK0171/ZK0172 kept (D-300) | M2 |
| REQ-std-5 | Accepted-fixed | design/04 §7.7 (ZK0133) | D-222 | M3 |
| REQ-std-6 | Accepted-fixed | 06 §6.8 float row; design/04 §11.1 ZK0300 | D-220 | M4 |
| REQ-std-16 | Accepted-fixed | design/09 §7.3 `in` row | D-104, D-210 | M2 |
| REQ-std-17 | Accepted-modified | design/09 §7.8 row B7 (already the fresh-allocation row) gains the inlined fast path's `!alias.scope`/`!noalias` metadata | D-212 contract; no new row | M4 |
| REQ-std-18 | Accepted-fixed | design/09 §7.9 cites 16 §7.1 as the joint golden | MEM text is the expected IR | M4 |
| REQ-std-19 | Accepted-fixed | design/09 §7.3 rule 7 | D-222 | M3 |
| REQ-std-20 | Accepted-fixed | design/00 §5 `AllocSites` row | INV-MEM-10 | — |
| REQ-std-21 | Accepted-fixed (verified) | design/00 §8 row already present | — | — |
| REQ-std-22 | Accepted-fixed | design/05a §4.8.4 (I13 `allocates`, I14 27 `LaneOp`, I23 48, D-221 units) | 12-std §3.3 rows | — |
| REQ-std-23 | Accepted-fixed | 12 §12.7 rows (handles, `AnyAlloc`, adaptation, `SharedArena`, task scratch) | design/16 §6.2 labels copied | — |
| REQ-std-43 | Accepted-fixed | design/09 §7.9 `Squares` typed slot | D-305 | M4 |
| REQ-concurrency-R-C1, R-C2 | Accepted-fixed (verified) | applied by the compiler writer | — | — |
| REQ-concurrency-R-D1 item 4 | Accepted-fixed | 12 §12.7 "Runtime-checked alternatives" row citing design/10 §7.15 | — | — |
| design/05 size | Accepted-fixed | §4.8 moved to design/05a-mir-catalog.md (rows moved, not copied; same ID space); stub in 05; 00 §8 row | 05: 1,163 lines; 05a: 364 | — |
| Consistency pass | Accepted-fixed | "Open items" → "Resolved contradictions" in 05, 09, 04 and the 00 template (D-89); depth-limit wording (04 §7.9, 09 §7.1); `RootOptions`; crate paths in 01 §2 | checker: 0 errors in these files except D-300..D-305 (not merged) | — |
