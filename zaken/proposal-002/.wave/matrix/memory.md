# Disposition matrix: writer `memory` (W1)

Corpus case IDs are those of design/06 §10.1 and §10.5, and of 04 §4.9 (C1–C11).

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| R1-1 | Accepted-fixed | 06 R8, R12, §7.5 worked example; 04 §4.3 F row; D-119 | MW1 (ZK0121), worked line by line in 06 §7.5 | — |
| R1-2 | Accepted-modified | 06 R7 (G closure), R8, R22, §7.6, §7.10; D-110, D-112 | MW2a accepts `MapEach`; MW2b/MW2c reject `Apply`. Modified: the mode through a function-typed source is inherit, not borrow, because R8 no longer borrows the function value. Under the old R8, `MapIter.Next(change self): ?U like(self)` is ZK0125 (06 §7.10, L1), so no `Iterator` adapter was writable | — |
| R1-3 | Accepted-fixed | 06 R23, §4.2 liveness; 04 §4.4 | MW3a–c (depths 1–3, ZK0129), F5b | — |
| R1-4 | Accepted-modified | 06 R3; 04 §4.3; D-113; ZK0117 | P15 (ZK0117). Modified: `@interior` is allowed in `Shareable` consts, because F15 itself names `StaticCell` (D-37), "the sanctioned route", which needs one | — |
| R1-5 | Accepted-fixed | 06 R9, R11, R13 (guards), R14, R23, R24, R27; D-116, D-119 | MW5a, G1–G3 (guard place); MW5b (sibling `change`); MW5c (mentions); MW5d, NR8 (per field); P10 (spawn lambda Region) | — |
| R1-6 | Accepted-fixed | 04 §4.6 class table, §4.7; 06 R26; D-114 | Atomic iff `Shareable`, with an E price; cost row requested (RQ-M6); A5 | — |
| R1-7 | Accepted-fixed | 06 §4.1 recount | 27/30 (`zaken_check`); every row cites its deciding cases | — |
| R1-8 | Accepted-modified | 06 §10.1, §10.5 | F1–F16 cells, the R1-1..R1-5 programs and the cycle's cells. MW program texts were unavailable (RQ-M10a) | M1 |
| R2-1 | Accepted-fixed | 19 (rewritten); 15 R1; D-120 | Declarations only, ±10–20%; no program or body claim | — |
| R2-2 | Accepted-fixed | 19 §19.2, §19.4; research/09 header amendments | bevy share shown; 9 Std declarations = 6 types; post-D-36 residue 12–17/7,600; 101/117 weakened; separation count reconciled | — |
| R2-3 | Accepted-fixed | 19 §19.4 | GUI, embedded, graph-heavy, caches and observers are "unmeasured", with no grade | — |
| R2-4 | Accepted-fixed | research/09 §6 | Pins, procedure, regexes and parsed-audit spec; D-Q2 verification pending (D-120) | Pre-M2 audit |
| R2-5 | Accepted-fixed | 06 R9; 04 §4.3 `Lexer`; DEL-BCK-M4-2; D-111 | NR1, P14; `like`/`from` per KLOC in the friction logs | M4 friction log |
| R2-6 | Accepted-fixed | 04 §4.9 catalogue | C1–C11, including D-105's costs (C9: ZK0177; one instance per allocator) | — |
| R2-7 | Accepted-fixed | 19 §19.4 "Against Buk"; research/09 | "unmeasured"; the showcase is untracked, and its 24 is a count of type declarations; the sketches are corpus blocks | — |
| F8 | Accepted-fixed | 06 R14, §7.3, §7.5 | P8a, P8b, NR4 | — |
| F9 | Accepted-fixed | 06 R16, §7.4 | P9 | — |
| F10 | Accepted-fixed | 06 R24, R27, §7.7 | P10 (ZK0130), ZK0142 | — |
| F11 | Accepted-fixed | 06 R27, §7.2, §7.7 | P11 | — |
| F12 | Accepted-fixed (owner: `concurrency`) | 06 R21 example | P12; 07 is the concurrency writer's row | — |
| F13 | Accepted-fixed | 06 R11, R13, §7.5 step 5 | P13 | — |
| F14 | Accepted-fixed | 06 R9; D-111 | P14 | — |
| F15 | Accepted-modified | as R1-4 | P15 | — |
| F16 | Accepted-fixed | 06 R11; D-112 | MW5c, P16 | — |
| P3-1 (R6 "regardless of type arguments") | Accepted-fixed | 06 R6 | P17 | — |
| P3-2 (R9 "through a change view") | Accepted-fixed | 06 R9 ("`change` field") | NR1 | — |
| P3-3 (R21/ZK0123) | Accepted-fixed (earlier) | 06 R21 | — | — |
| P3-4 (04-types-hir:707) | Rejected-with-evidence | not mine; the 06 §12 OI-11 row stands: "BCK owns ZK0140–ZK0142" | — | — |
| P3-5 (Stash vs Stash2) | Accepted-fixed | 04 §4.11 H18 | — | — |
| P3-6 (Copy "unless" vs "only if") | Accepted-fixed | 06 R2; 04 §4.3; D-118 | N9 | — |
| P3-7 (take self skips Drop) | Accepted-modified | 06 R23; D-117 | Confirmed, but limited to the type's own module (RQ-M7) | — |
| P3-8 (INV-BCK-3 after Replace) | Accepted-fixed | 06 §5 INV-BCK-3 (stated on accesses) | — | — |
| P3-9 (04 §4.13 axes) | Accepted-fixed | 04 §4.13 cites 06 §10.2 | — | — |
| OI-1..OI-12 | Accepted-fixed | 06 §12, each row with its disposition, cases and gate | — | per row |
| NR1–NR10 (Section 18 re-run) | Accepted-fixed | 06 §10.5 | One program per rule. NR9's dynamic half is the oracle case only | — |
| A16 / REQ-ffi-7 | Accepted-fixed | 04 §4.10 | `u8[*:0]`, `?*change ffi.Void`, `ffi.CBytes`, `FromCStrIn` | — |
| Consistency F13 | Accepted-fixed | 06 DEL-BCK-M3-4 | — | — |
| Consistency P3 (06 corpus header) | Accepted-fixed | 06 §10.1 cites 13 §4.1 | — | — |
| NEW-R03-1 | Accepted-fixed | 06 R6; 04 §4.3 | P17 | — |
| NEW-R03-2 | Accepted-fixed | 06 R7, R9 | `List[String].Get` (R7); F2 stays rejected | — |
| NEW-R03-16 | Accepted-fixed | 06 R11 | — | — |
| D-292 | Accepted-fixed | 06 R5, R26, §7.5; 04 §4.6 | A1, A2 (ZK0110), A3, A4 | — |
| NEW-E15-1 | Accepted-fixed | 15 §15.1 (two corpus blocks); RQ-M3 | E15-1 | — |
| NEW-E15-2 | Accepted-fixed | 15 Normalize | — | — |
| NEW-E15-3 | Accepted-fixed | 15 §15.5 R7 | — | — |
| NEW-E15-4 | Accepted-fixed | 15 (H1–H24, `extern "C" (A) => R`, S4, PR #87 row removed, `byte[]`, `in alloc`, markers, S16/S17) | — | — |
| REQ-concurrency-R-M1 | Accepted-fixed | 06 R27 (D-135, D-132) | — | — |
| REQ-concurrency-R-M2 | Accepted-fixed | 04 §4.1, §4.2 ("non-panic exit") | — | — |
| REQ-concurrency-R-M3 | Accepted-fixed | 04 §4.2 `FileWriter` (safe class, D-139) | — | — |
| REQ-compiler-C-1 | Accepted-fixed | 06 §3, §4.2 names (`SigReader`, `PropsReader`, `MirBody`, `Location`, `Range`, `CaseIdx`, `LambdaId`, `LoanClass`) | — | — |
| NEW-memory-1 | Accepted-fixed | 06 R8, §7.10; D-110 | D-49's function-value borrow made `Iterator` adapters unwritable (L1) | — |
| NEW-memory-2 | Accepted-fixed | 06 R23; D-117 | An outside `take self` method skipped `Drop` and discharged must-finish | — |
| NEW-memory-3 | Accepted-fixed | 19 §19.1; research/09 | Buk `showcase/` is untracked at `3cf422e1c` (`git status`: `?? showcase/`); dogfood is 1,246 lines, not 1,198 | — |
| NEW-memory-4 | Accepted-fixed | 04 §4.6 H9b, 06 H9b; D-114 | `Scratch[N]` is borrowed (D-213), so H9b becomes a compile-time error | — |
| NEW-memory-5 | Accepted-fixed | 15 §15.1 | `Cell` has no `Update`; `mine.Value().Set(…)` | — |
| NEW-memory-6 | Accepted-fixed | 06 R19 | Disjoint-field splits (`SplitXY`) need no `unsafe`; the old text forbade them | — |
