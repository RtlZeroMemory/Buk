# Disposition matrix: coordinator rows

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| X-1 | Accepted-fixed | `tools/zaken_check.py`: ID definitions unique, references resolve, decision IDs resolve, prose links resolve. The baseline was run before any writer started (`.wave/check-baseline.txt`, 99 errors) and the check was re-run after every merge. | The final `pwsh ./tools/zaken.ps1 check` output is quoted in the fix report §7 | — |
| X-2 | Accepted-fixed | D-101 (authority order); README states it (process writer); every writer's brief applied it | D-101 row; README | — |
| X-3 | Accepted-fixed | Every Zaken block carries a `// corpus:` marker; `tools/extract_corpus.py` writes numbered cases and `corpus/INDEX.md` | The case count is in the fix report §7; `check` fails on an unmarked block or a stale corpus | Executing the verdicts: M0 parse level, M2 semantic level |
| X-4 | Accepted-fixed | The budget recount in `tools/zaken_check.py` (keywords from design/02 `Kw*`, intrinsic and lang-item identities from design/12, view rules from design/06); the selector and member counts in design/12 §3.5 (139 selectors, D-320; 59 members) | `budgets:` line of `check` | — |
| X-5 | Accepted-fixed | D-97..D-100 (OD-1..OD-4) are recorded as provisional, with alternatives and costs; D-92..D-94 (OD-5..OD-7) are recorded as owner-ratified on day one | 17 §17.5 | Owner ratification |
| X-6 | Accepted-fixed | The M0 entry criteria are in 16-roadmap and design/14 (process writer). The design/03 and 15-edge-cases full reads were done by an independent reader (`reviews/fix-cycle/reader-a-design03-and-edge-cases.md`). The R10-1 fresh-agent test was run literally (result in design/13 and the fix report). | Reader A report; fresh-agent record | Re-review and owner go |
| X-7 | Accepted-fixed | Respelling by every writer in its own files; the deck by the presentation update; foreign quotes allowlisted in `tools/respell-allowlist.d/` | `check --strict` reports zero X-7 findings | — |
| X-8 | Accepted-fixed | The repository cutover to RtlZeroMemory/Zaken (MIG-1..6) | The fix report §7 (hashes, clean-clone check) | — |
| OD-5 | Accepted-fixed | D-92 (owner-ratified) and D-103 (grammar details); design/02 §4.4.1 (D-250, D-251) | The X-7 check; design/02 composition table | — |
| OD-6 | Accepted-fixed | D-93 (owner-ratified), D-104, D-105, D-292, D-210..D-216; design/16 | design/16 §3–§7, including the three same-parser programs | M4 flagship and allocator benchmarks |
| OD-7 | Accepted-fixed | D-94 (owner-ratified), D-190..D-199; design/09; 12-performance | The design/09 worked examples (goldens); D-198 benchmark suite | M1/M2 benchmark gates |
| M-2 | Accepted-fixed | Covered as R11-7 by the `std` writer: D-220 (numeric edge semantics, design/12) | std matrix row R11-7 | — |
| M-3 | Accepted-fixed | Covered as R1-5 by the `memory` writer: D-116 (normative guard types, design/06) | memory matrix row R1-5 | — |
| NEW-coord-1 | Accepted-fixed | Owner amendment "metaprogramming as powerful as Jai, beyond Zig comptime, easy to use": D-95, D-106 and the meta writer's D-170..D-183; 08 and design/08 rewritten | 08 §8 API ladder and comparison table, with the losses named | M4/M5 meta corpus |
| NEW-coord-2 | Accepted-fixed | Owner amendment "stack as first-class as heap; zero-heap programs": D-96 plus D-115, D-140..D-142, D-195, D-203, D-210..D-216 and D-222 | design/16 zero-heap program and audit; D-195 result placement | M4 freestanding and zero-heap flagships |
| NEW-coord-3 | Accepted-fixed | D-290: evaluation order (M-5) decided before the writers started, so the examples could be audited against it | 17 §17.5 | — |
| NEW-coord-4 | Accepted-fixed | D-291: the D-Q5 fallback is structural, never a language switch (NEW-RS08-3) | 17 §17.5 | M0 `cargo check` measurement |
| NEW-coord-5 | Accepted-fixed | D-292: a borrowed allocator is a dependency source (NEW-R03-6); D-293: C10 at M4 (request ffi-2) | 17 §17.5 | M2 / M4 |
| NEW-coord-6 | Accepted-modified | concurrency R-D2: R4-4 is met by the signature crossing rule rather than a catalogued operation, because a catalogue row would need a 21st lang item | The concurrency matrix and requests | — |
| NEW-coord-7 | Accepted-fixed | D-257 (lint-class ZK0803/ZK0804) is accepted over D-203's word "warning", so AF-C7's "no warnings" holds | D-257 row | — |
