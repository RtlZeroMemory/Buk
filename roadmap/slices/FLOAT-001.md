# FLOAT-001: `f32` and `f64`

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | SCALAR-001 (landed) |
| Unblocks | PARSE-001 (float parse/format), JSON numbers, temporal durations, the data-processing product focus |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | implementation active; focused Windows evidence recorded; integration/review/S3 pending |

## Goal

IEEE-754 binary32 and binary64 values with literals, arithmetic, comparisons and
checked conversions. This follows `language/types.md`, whose float rules are
currently "design-only".

## Scope

- Literals:
  - decimal with fraction and/or exponent (`1.5`, `2e-3`, `1_000.25`);
  - target-typed to `f32`/`f64`;
  - unconstrained float literals default to `f64`, deferred like the integer
    default.
- Arithmetic `+ - * / %` (IEEE semantics, no panic) and unary minus.
- Comparisons use IEEE semantics. Floats implement neither `Eq` nor `Ord`
  (existing doctrine). `Float.TotalCompare` provides a total order;
  `IsNaN`/`IsInfinite`/`IsFinite`.
- Conversions:
  - int→float is `From` where exact for the whole source range (e.g.
    `i32→f64`), otherwise named rounding operations;
  - float→int is `TryFrom`, rejecting NaN, infinity, fractional and out-of-range
    input;
  - explicit `Round`, `Floor`, `Ceil` and `Trunc` are separate operations;
  - `f32↔f64`: `From` for widening; narrowing is a named rounding operation.
- Named math operations: `Sqrt`, `Abs`, `Min`, `Max` (NaN rules stated),
  `MulAdd`. Transcendentals are out of scope (a later Std slice through LLVM
  intrinsics).
- ABI: `C.Float`/`C.Double` bridges; target calling conventions (xmm registers
  on Windows x64 and SysV).
- Constant evaluation: admit float `const` folding only if it matches runtime
  IEEE bit-exactly (same rounding mode). Otherwise reject floats in `const` for
  now and record the follow-up.

## Out of scope

Parsing (PARSE-001), SIMD, fast-math flags. Static float formatting is delivered
with the paired INTERP-001 implementation, under decision IB1.

## Design notes and known code sites

- Same identity/ABI/LLVM sites as SCALAR-001.
- LLVM: `fadd`/`fsub`/`fmul`/`fdiv`/`frem`, `fcmp` with ordered and unordered
  predicates chosen to match the documented `==`/`<` semantics
  (`==` is false for NaN; `!=` is true for NaN).
- The numeric-literal policy tool must recognize float tokens.

## Acceptance

- NaN comparisons.
- Signed zero preserved.
- Overflow to infinity (no panic).
- `TryFrom` rejects NaN, infinity, fractional and out-of-range input exactly at
  the boundaries.
- Rounding operations follow their stated direction.
- FFI round trip of `double`.
- Constants follow whichever rule the design gate decides.

## Tests

Corpus run cases, including NaN/zero edge tables; a native conversion matrix; an
FFI test.

## Documents and ledgers to update

`language/types.md` (normative float section), `language/c-abi.md`,
`status/language-capabilities.json` (row `lang.floats`).

## Flagship use

Aggregation and statistics in the flagship.

D-2026-10-07-23 selects the separately exercised
[bsum statistics example](../../dogfood/bsum/examples/statistics.buk), composed
with the current internal aggregation source. Exact counts are combined before
explicit `f64.RoundFrom` conversion and division; two-place output reports total
input bytes per nonblank data line, including terminators and blank-line bytes.
Zero data lines print `n/a` before dividing. This finite adoption adds no
production CLI switch, table column, public package or exported internal API.
