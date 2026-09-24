# SCALAR-002: i128 and u128

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | SCALAR-001 |
| Unblocks | none in Era 1 |
| Decisions | SC8 |
| Profile | stdlib-core |
| Status | parked (no Era-1 consumer; see the roadmap's "Parked and frozen" table) |

## Goal

Admit `i128` and `u128` as ordinary integers with the same contract as the
SCALAR-001 widths: target-typed literals, checked arithmetic, named
operations, comparisons and bit operations, the Kernel `From`/`TryFrom`
matrix, and projection.

## Why parked

No Era-1 program needs 128-bit integers. The 64-bit set from SCALAR-001 covers
sizes, hashes, handles and time. `language/types.md` already lists i128/u128 as
accepted later widths that need their own qualification.

## Scope

- Builtin identities through syntax, binding, HIR, MIR, ABI, LLVM and
  projection. `IntegerConversion.admitted` and `BuiltinTypeIdentity.integerShape`
  are the single width tables to extend.
- Constant forms: every constant today is carried in 64 bits
  (`BoundInt32Constant`, `BoundInt64Constant`, `BoundUnsignedConstant`). This
  slice needs a 128-bit constant representation in bound, HIR and MIR forms, in
  projection contracts (`ScalarConstantContract`) and in the constant
  evaluator. `IntegerLiteral.tryValue` must decode up to 128 bits.
- ABI: the target C ABI classification of `__int128` differs between Windows
  x64 and SysV. Qualify by-value passing and return on each admitted target,
  or restrict 128-bit values from C-safe signatures until qualified.
- Kernel conversions: add the 128-bit rows to the uniform
  `From`/`TryFrom` form (decision SC7) and `Eq`/`Ord` conformances.
- Division and remainder lower to runtime library calls on x64 (`__divti3`,
  `__udivti3` and peers); confirm they link on every admitted target.

## Acceptance

The same per-width matrix as SCALAR-001: literal bounds, overflow and division
panics, wrapping and shift boundaries, the full conversion matrix at the
boundaries, and source-free generic use.

## Documents and ledgers to update

`language/types.md`, `language/c-abi.md`, `status/language-capabilities.json`
(`lang.complete-integers`), `status/compiler-primitives.json`.
