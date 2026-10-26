# R10-1 fresh-agent test: result and findings

**Run (2026-10-27).** A fresh Opus 5.5 agent at medium effort read **only** design/00, design/05 and design/05a.
From them it declared the MIR data types and reader traits in Rust, in [r10-1/fresh_mir_lib.rs](r10-1/fresh_mir_lib.rs)
(872 lines). `cargo check` passed on the first run.

**Verdict: PASS.** No name was invented. 25 opaque placeholders stand for types those documents define elsewhere, all
of them cited from 05 §4.0.

## Not fully declarable

| ID | Gap | Fix |
| --- | --- | --- |
| R101-1 | `InterpOps` and `CodegenOps` give a full signature for one method only (`int_add`). The other per-row methods are not all named; the arithmetic rows name none. | 05a: a naming rule, method = snake_case of the operation name, so every name derives mechanically from its row; or list them. |
| R101-2 | `MirOp::index()` is named but has no signature. | 05 §3.1: give `fn index(self) -> u16`. |

## Contradictions the run found (residues for the fixer)

| ID | Finding |
| --- | --- |
| R101-3 | 05a's preamble says `Place` is defined in 05 §4.1–§4.7, but 05 has `PlaceId`/`PlaceData` and no `Place`. |
| R101-4 | 05a I13 refers to an `allocates` flag on `HeapOp`, which no `OpRow` column holds. |
| R101-5 | The TOML columns `name`, `interp`, `codegen` and `reason` have no `OpRow` field. |
| R101-6 | `interp` "storage" appears on two rows, and "control flow" on four, which contradicts "one required method per row". |
| R101-7 | `ResultRule::Int` lists `PtrToInt`, while the Casts section says every cast result is `Declared`. |
| R101-8 | 05 §4.0 calls every ID a `u32` newtype, but `ParamIdx(u16)` and `MirHash(Hash128)` are in the same block. |
| R101-9 | 05 §3.4 says "the three traits" and declares four. |
| R101-10 | REQ-MIR-12 and DEL-MIR-M1-3 say "only 00 and 05"; the catalog now lives in 05a. |
| R101-11 | `Role::Cond` is used for `Switch.on`; `Goto` has an R `Cond` with no operand; `BoolNot` lists reads A and B although it is unary. |
