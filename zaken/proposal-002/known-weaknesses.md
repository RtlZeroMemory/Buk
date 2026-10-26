# Known weaknesses

Status: tracked debt of the design candidate, 27 October 2026, pre-M0.

This page lists what is known to be weak, unproven or not yet done, so nobody
has to infer it from silence. Each item has an owner (a subsystem of
[design/14-process](design/14-process.md) §4.4, the coordinator, or the owner)
and the gate that closes it. An item whose gate is reached while it is still
open fails that gate (16 §16.5). Items are closed by deleting their row in the
change that closes them, citing the evidence; the reason stays in the decision
log.

Authority: the decision record wins over this page (D-101). A row here never
decides a design question; it points at the document that does.

## Before M0 (X-6 entry)

| ID | Weakness | Owner | Gate |
| --- | --- | --- | --- |
| KW-1 | The R10-1 fresh-agent test (a writer given only design/00 and 05 declares the MIR types and passes TEST-A2 without inventing a name) has not been run | Coordinator | X-6 item 5; result recorded in [design/13-testing](design/13-testing.md) §7.14 |
| KW-2 | The first full read of design/03 and 15-edge-cases.md ([reviews/fix-cycle/reader-a-design03-and-edge-cases.md](reviews/fix-cycle/reader-a-design03-and-edge-cases.md)) returned 5 P1 findings in design/03 and 1 in 15; their fixes are in the types and memory writers' matrices and are not yet re-reviewed | TYP (design/03), MEM (15) | X-6 item 3 |
| KW-3 | Cross-writer requests not yet applied: compiler C-5, C-6, C-7; meta requests 1–5 and 8; ffi-5; the 12-performance rows of R8-3, R8-4, R8-5; the D-99 check text in design/04 §7.10 | Coordinator | X-1 pass; X-6 item 1 |
| KW-4 | FFI amendments A1–A16 are routed to the owning writers, not all landed | Coordinator | X-1 pass |
| KW-5 | The deck repeats withdrawn claims (`invalidated_by`, "Miri (no FFI)") and still uses prefix array spellings in its Zaken code; its upkeep is frozen (16 §16.2) | Coordinator | X-1 pass: corrected where it repeats a withdrawn claim; `zaken_check.py` reports zero deck errors |
| KW-6 | Zaken code blocks in research/05, 06 and 07 carry no corpus markers; research reports are historical, but `--strict` flags them | Coordinator | G0-3 (M0 exit): marked `parse` or excluded by an allowlist with a reason |

## Before or at a later milestone

| ID | Weakness | Owner | Gate |
| --- | --- | --- | --- |
| KW-7 | **Runtime performance is the thinnest-reviewed dimension (R9).** One more dedicated review pass over design/09 and design/10 is scheduled | CG, RT | M2 entry |
| KW-8 | **The borrowing census is not replicated.** Its scripts are committed (research/09); the D-Q2 verification audit is pending (D-120) | BCK, MEM | Before M2 (pre-M2 audit) |
| KW-9 | **Soundness is unproven.** The view model rests on the M1 and M3 lattice and oracle gates until the M7 proof | BCK, INT, TEST | M1, M3, M7 |
| KW-10 | **D-194** (overflow traps deferred inside a pure loop) awaits owner ratification | Owner | Before M2 native code for checked loops |
| KW-11 | **Capacity is an assumption.** The writer counts (3, 4, 5) are **U**, and the plan fits only if the compiler is written at close to Buk's measured rate (design/14 §4.1) | Coordinator | Every milestone exit: writer-weeks spent against the plan in the milestone record |
| KW-12 | **The line estimates are order of magnitude.** The F#-to-Rust ratio of 1.0–1.5 is an assumption (18 §18.3.2) | Coordinator | M2 exit: crate sizes measured against 18 §18.3.1 |
| KW-13 | NEW-ffi-3: retention that ends at a call other than a release function (sqlite `SQLITE_STATIC`) cannot be expressed | FFI | M7 schema freeze (`zaken.bind.v1` stays without it unless a fixture or flagship needs it) |
| KW-14 | NEW-ffi-4: a C child handle cannot live in an owned struct beside its parent, so a server cannot cache prepared statements beside an owned database | FFI, BCK | M4 flagship friction logs; added before 1.0 only if a flagship or fixture records the need |
| KW-15 | NEW-ffi-6: teardown by a final callback (`uv_close`, sqlite `xDestroy`) has no quiescence value in 1.0; such registrations stay raw | FFI | M5 exit: a `final` quiescence value only with an F2 cell for it |
| KW-16 | NEW-meta-8: enum derivers bind payload fields to names, so their case arms are checked at materialization, not at the quote | INT | M4 derive corpus: every Std deriver over the enum-shape matrix |
| KW-17 | NEW-concurrency-3: `Within(d, () => conn.Read(change buf))` is rejected, because a `() => T` lambda cannot mutate a capture; the coercion rule is open | TYP, RT | M2 type-checker freeze |
| KW-18 | **The safe FFI generator may not ship.** It ships in 1.0 only if fixtures F1–F3 pass at M4 (D-98, D-242); otherwise 1.0 has the raw layer only | FFI | M4 (DEL-FFI-M4-3) |
| KW-19 | **Panic runs no cleanup** (D-136). State whose existence is a file (sentinel lock files, temporaries) can be left behind; Std answers with OS locks, safe writers and `OnPanic` | RT, STD | M4 `runtime/panic` corpus |
| KW-20 | **No dual-language prototype.** research/08 §A.6 asked for a time-boxed Rust/Go prototype; Rust is the owner's decision, so only D-291's crate-split fallback remains (NEW-RS08-3) | DRV | M0 gate G0-2 |
| KW-21 | The "0.03%" annotation-parity figure in research/09 is over-precise; the supported claim is "about the same burden as Rust" | Census owner (request) | X-1 pass |
