# Disposition matrix: writer `compiler`

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| R10-1 | Accepted-fixed | design/05 §3.4, §4.0–§4.10; 00 §5 | Every MIR type in Rust form; `MirOp`/`BinOp`/`UnOp`/`CastOp`/`Terminator` complete; reader traits with signatures; typed `OpRow` columns (no "from rv", no "result: sig"); scratch name check over 00+05 finds no undefined type; REQ-MIR-12, DEL-MIR-M1-3 run the human test | Literal fresh-agent run: DEL-MIR-M1-3 (before M0 closes) |
| R10-2 | Accepted-fixed | 00 §5 | Registry with producer, consumers, key, persistence per row; `props_digest` producer S4 `check`; needs-drop flip in instances covered by `props_read` (D-205); catalog dangling reading fixed (05 §4.8.1 `First`/`Clear` example) | — |
| R10-3 | Accepted-fixed | 05 §1, INV-MIR-8, §7.1, §7.5.1, §7.14 | Elaboration is a rebuild; partial-enum worked example with exactly-once drops; 07 text by request C-2 | — |
| R10-4 | Accepted-fixed | 00 §2; 11 §11.1, §11.8; D-197 | 13 libraries + 3 binaries incl. `gen_catalog`, `xtask`, `zaken_lattice`; driver split; N per edited crate; gates | M0 (DEL-MIR-M0-2) |
| R10-5 | Accepted-fixed | 00 §4; 05 §1; 11 §11.2 | Desugar lists deleted; point to 04 §7.6 | — |
| R10-6 | Deferred-with-gate | request C-11 (design/13 owns traces and seeded classes) | 09 §10.1 adds destructor-trace differential and seeded misattributions | M2 TEST-S1 run |
| R10-7 | Accepted-fixed | 00 §5.1 | Subsystem-pair table. `FactValue::Span`: Rejected-with-evidence, 11-diagnostics:133-135 "rendered as `"line:col"`" for facts inside the diagnostic's function. Tag distinctness: S3 + S8 (05 §7.3, D-207); catch dispatch priced (⌈log₂(k+1)⌉ compares) | — |
| R10-8 | Deferred-with-gate | not done | Line-estimate buckets not written | Successor; R10 rating |
| R10-9 | Accepted-fixed | 09 §7.6, §7.7, §7.8, §7.11, §7.15; 05 §1 | Four passes each justified (D-193); INV-CG-16..25; two-tier inlining; debug info INV-CG-25/REQ-CG-17; two goldens | M2 (DEL-CG-M2-4) |
| R9-1 | Accepted-fixed | 09 §7.3; 12 §12.7; D-190 | Register pair; instruction-level table; SRet threshold one word | M2 mixed-backend |
| R9-2 | Accepted-fixed | 09 §7.11 joint price table; 12 §12.7 | Checks before/after elision on one loop | M2/M4 REQ-CG-8 |
| R9-4 | Accepted-fixed | 09 REQ-CG-8, REQ-CG-9 | Executable ratio gates with regression policy | M2, M4 |
| R9-5 | Accepted-fixed | 09 REQ-CG-16, §7.6 | Size report by type/allocator; ZK0804; "small" = 16/64 statements; dead strip | M4 |
| R9-7 | Accepted-fixed | 09 §7.5, §7.6, §10.2; 12; D-191, D-192, D-198 | LLVM from M2; profiles; PGO M6; BOLT rule; eight-domain suite with bands, refs, milestones; gate from M2 | M2 |
| R9-8 | Accepted-fixed | 09 §7.8 (B1–B15), INV-CG-15, REQ-CG-18 | Each row cites its 06 rule or states "not a view rule"; `nocapture` removed from dependency sources | M2 |
| R9-9 | Accepted-modified | 09 INV-CG-24, §7.9 | Cold by construction for failure/panic/trap/exhaustion; growth paths cold by Std shape and PGO, not a new attribute; devirtualization; SIMD and 1.0 limits | M4 |
| R9-10 | Accepted-fixed | 12 §12.8 | Per-domain expectation table with two stated losses | Domain gates |
| R15-4 | Accepted-fixed | 12 (all numbers) | D/E/U on Zaken targets; cited figures carry sources | — |
| M-6 | Accepted-fixed | 12 §12.7; 09 REQ-CG-15; D-199 | Size rows | M2, M4 |
| R8-6 | Accepted-fixed | 09 §7.5, §4.1; 12 T4 = U; T7 single decomposition (01 §7.8, 09 REQ-CG-2) | Shoot-out criteria SO-1..5; D-196 suffixes; FAIL-CG-4 per flavour | M2 |
| R8-7 | Accepted-fixed | 09 §4 `LinkKey`, §7.14, INV-CG-26, §7.15 | Linker identity and flags keyed; temp-then-rename; PDB/DWARF per platform | M4 |
| R8-8 | Accepted-fixed | 00 §2 "where it bites" | Per-site mitigation; ≤ 3 s gate | M0 |
| A6 | Accepted-fixed | 05 §4.8.3 | Casts and `RawAddr` safe; `unsafe_only` column | — |
| A13 | Accepted-fixed | 09 §1, §7.3, §7.6, §7.14, §7.16 | Four targets; shims; `check_record`; C bitcode; link order, rpath; callbacks with counter prologue/epilogue | M4/M5 |
| F7 | Accepted-fixed | 09 §7.3 rule 7; D-201 | `{code, envVtable, inline: word[4]}` | M3 |
| F9 | Accepted-fixed | 05 §4.9; 00 §3 S6b; D-200 | Encoding and DEL-MIR-M2-5 | M2 |
| F10 | Accepted-fixed | 09 §1, §12; 12 §12.3; 00 §7 | M4 prototype and REQ-CG-12 deleted | — |
| F12 | Accepted-fixed | 12 §12.4 | "present only" wording | — |
| F14 | Accepted-fixed | 09 REQ-CG-6; 12 §12.5 | Aligned with 13; objects from M4 | — |
| F16 | Accepted-fixed | 05 §9 | Each intrinsic delivered once | — |
| F17 | Accepted-fixed | 09 throughout | Four targets | — |
| P3 (mine) | Accepted-fixed | 00 (`Additive`, `zaken_sema::props`/`coherence`); 05 (`FailHandling` names, `LangItemTable`); 09 (`analysis::drops` cited to 07 §2; open items closed; status line) | `ir` kept as the module name; 14 asked to follow (C-3) | — |
| NEW-RS08-1 | Accepted-fixed | 11 §11.1 F# row | Cites gate.md:217-218, 228 | — |
| NEW-RS08-2 | Accepted-fixed | 11 §11.1 F# row | `Buk.Client.fsproj:7` | — |
| NEW-RS08-3 | Accepted-fixed | 11 §11.1, §11.8 | D-291 fallback | M0 |
| NEW-RS08-4 | Accepted-fixed | 11 Go row; 12 lever 7 | 9.3–13.5× | — |
| NEW-RS08-6 | Accepted-fixed | 11 OCaml and Zig rows | Dated/withdrawn | — |
| NEW-RS08-7 | Accepted-fixed | 12 §12.1 | 1.63 s cold vs 10.66 s edit | — |
| NEW-RS08-facts | Accepted-fixed | 12 §12.1; 11 §11.10; 00 §7 | Anchors 189/313, 135/136/228, 139, 21× | 18/14 via C-13 |
| NEW-compiler-1 | Accepted-fixed | 09 §7.3 row 1, B6 | Old row put `nocapture` on dependency sources: a miscompile | M2 attribute test |
| NEW-compiler-2 | Accepted-fixed | 09 §7.4; D-202 | Hash-bucketed package partitions made PE/Mach-O E1 re-emit many partitions | M4 E1 |
| NEW-compiler-3 | Accepted-fixed | 09 §4, §7.1; D-205 | Instance key lacked props read | M3 E5b |
| NEW-compiler-4 | Accepted-fixed | 05 §4.1 | `Proj::Range` broke the 8-byte budget; budget now 12 | — |
| NEW-compiler-5 | Accepted-modified | 09 INV-CG-20 | `std/core/unchecked` has no UB-on-overflow row; stated as wrapping | — |
| R8-3, R8-4, R8-5 rows in 12 | Deferred-with-gate | 12 §12.5 note | Awaiting the types writer's requests | Types writer |
| REQ-concurrency-R-C1 | Accepted-fixed | 05 §7.9, §4.8.3 `Spawn` row, `Role` enum, §4.8.5 `Scope` row, INV-MIR-10, FAIL-MIR-2, §9–§12 | Lowering block, claim-slot and scope-state-order text as requested (D-130, D-132, D-135, D-290) | M3 (DEL-MIR-M3-1) |
| REQ-concurrency-R-C2 | Accepted-fixed | 09 §7.16 (C9 trace emission, C10 prologue/epilogue with `callbackDepth`) | D-144, D-145 | M4/M5 |
| REQ-ffi-4 | Accepted-fixed | 09 §7.6 (one shim definition, `available_externally`), §7.14 rpath closure | D-236, D-239 | M4 |
| RQ-meta-14 | Accepted-fixed | 12 §12.4 (comptime budgets row; collectors keyed by `collect` sub-hashes) | D-179, labelled E | M5 |
