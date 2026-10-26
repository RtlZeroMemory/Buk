# Requests from writer `process`

| # | Target | Change | Why |
| --- | --- | --- | --- |
| P-1 | `compiler` (design/00 §9, M0 row) | "The workspace of §2, `zaken_base`, `zaken_diag`, budgets and the repository check command; the `cargo check` gates measured (D-197); the benchmark harness skeleton; the corpus runner" → "The workspace of §2; the four M0 exit gates of 14 §4.2 (D-271): the synthetic-graph benchmark (D-166), the `cargo check` gates (D-197), the corpus harness (X-3) and the budget and ID checker (X-4)" | R14-1: 00 §9 must match 14 §4.2 |
| P-2 | census owner (research/09:255; 19 if it repeats it) | "parity with Rust within about 0.03% of functions" → "about the same annotation burden as Rust (one sample; not a precise figure)" | R15-3 over-precision; KW-21 |
| P-3 | coordinator (presentation.html) | The deck still shows prefix array spellings (46 checker errors) and the ffi-8 claims; correct only those (D-280) | X-7, KW-5 |
| P-4 | coordinator (fact anchor) | The host no-op 177.7 ms is `gate.md` lines **124**, 189 and 313 (`grep -n "Host bsum unchanged" gate.md` → 124); reader-b's "123" is off by one. 12-performance.md:43 cites (189, 313): add 124 | Protocol step 1 |
| P-5 | coordinator (research/05, 06, 07 Zaken blocks) | Mark the historical candidate-design blocks `// corpus: parse` or allowlist them with a reason; research/05 now carries an erratum saying they are not current Zaken | X-3 strict; KW-6 |
