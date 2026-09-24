# SCALAR-001: complete integer set, character and byte literals

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | none |
| Unblocks | HASH-001 (64-bit hashing), FLOAT-001, RAWSTORAGE-001, STRING-001 (`Rune`), TEXT-001 (u64 formatting), PARSE-001, Std HANDLE/size/time types |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | landed |

## Goal

The admitted integer set is `i8 i16 i32 i64 u8 u16 u32 u64 isize usize`.
`i128`/`u128` are optional here and may split out as SCALAR-002. Buk also gets
`Rune` plus character literals, and byte literals.

## Why now

Only `i32 i64 u8 u16 u32 usize` exist (`tryOrdinaryInteger` in
`src/Buk.Semantics/Binding/BodyBinding.fs`; the
`scalar-types` family in `status/compiler-primitives.json`). As a result:
- there is no `u64`, so hashing is an opaque `i32`;
- Windows `HANDLE` is typed `i64`;
- atomics decrement by adding `usize::MAX`;
- `'A'` is spelled `const FirstNodeLetter: u16 = 65`.

## Scope

- New builtin scalar identities, each through every phase: syntax, binding, HIR,
  MIR, ABI, LLVM, projection.
- Target-typed literals with range checking (hex/binary for full-width values).
- Checked arithmetic (overflow panics) and existing named wrapping/saturating
  operations.
- Comparison and bit operations (S15 operators), plus `Eq`/`Ord`/`Hash`
  conformances in `lib/Std.Kernel`.
- Conversion tables across the full set, following `language/types.md`:
  - exact widening is `From`;
  - every other ordered pair is `TryFrom` with `NumericConversionError.OutOfRange`;
  - every pair admits `Truncate`;
  - no conversion chains.

  Generate the Kernel conformance blocks with a checked-in generator script only
  if hand-writing them is error-prone (under DERIVE-001's rules, prefer compiler
  derivation later). Otherwise write them by hand once.
- C bridges: exact `C.*` mappings for the new widths (`C.LongLong ↔ i64`,
  `C.ULongLong ↔ u64`, `C.Short ↔ i16`…) per target.
- `Rune`: a Unicode scalar value (u32 representation; surrogates and
  >0x10FFFF invalid).
  - `'A'` is a Rune literal with the escapes `\n \t \\ \' \u{…}`.
  - `b'A'` is a `u8` literal (ASCII only).
  - `Rune.TryFrom(u32)`, `u32.From(Rune)`.
- `Atomic[u64]` / `Atomic[i64]` if the atomic family admits width-generic
  operations; otherwise list as follow-up.
- Update `status/compiler-primitives.json` identities and the hostile-evidence
  mapping (`CompilerPrimitiveInventoryTests` checks it).

## Out of scope

Floats (FLOAT-001), formatting (TEXT-001), 128-bit if split out.

## Design notes and known code sites

- Builtins: `src/Buk.Semantics/Builtins.fs` and the `BuiltinTypes` record in
  `src/Buk.Semantics/SemanticContext.fs`.
- Numeric admission: `tryOrdinaryInteger` in `BodyBinding.fs`, `src/Buk.Compiler/NumericPolicy*.fs`
  (literal tokens), the constant evaluator (`language/types.md` "checks each
  integer operation at its bound width").
- ABI: `src/Buk.Codegen/AbiPlan.fs`, `LayoutPlan.fs`. LLVM:
  `src/Buk.Backend.Llvm/LlvmTypes.fs`, `LlvmPrimitives.fs`.
- Projection encoding of scalar identities: `src/Buk.Semantics/Projection/ProjectionEncoding.fs`.

## Acceptance

- Each new width: literal bounds (max and min accepted; max+1 rejected with
  expected and found width), overflow panics for `+ - *`, division by zero and
  `MIN / -1` panics, wrapping operations, shifts at width boundaries.
- Conversions: every pair behaves as specified and `TryFrom` fails exactly at
  the boundaries.
- Rune: invalid scalar literals are rejected; `TryFrom` rejects surrogates;
  escapes work.
- FFI: a C function taking `unsigned long long` round-trips `u64::MAX`.
- Source-free generic use of the new types through `.bki`.

## Tests

Corpus run and fail cases for each width; native conversion matrix tests (table
driven); FFI round trip.

## Documents and ledgers to update

`language/types.md` (implemented subset), `language/c-abi.md`,
`status/language-capabilities.json` (new row `lang.complete-integers`),
`status/compiler-primitives.json`.

## Outcome

- Implemented as scoped, under decisions SC1-SC8 in the
  [decision log](../../development/decision-log.md).
- `isize↔C.SSize` replaces the former `i64↔C.SSize` bridge.
- `Atomic[T]` admits every ordinary integer.
- Deferred:
  - literal patterns beyond i32 go to
    [SCALAR-PATTERN-001](SCALAR-PATTERN-001.md);
  - integer `Hash` conformances go to [HASH-001](HASH-001.md);
  - i128/u128 go to [SCALAR-002](SCALAR-002.md), which is parked;
  - SysV C-call integer extension for narrow scalars goes to
    [ABI-INTEXT-001](ABI-INTEXT-001.md). This gap predates the slice for u8,
    u16 and the narrow C scalars; Windows x64 is not affected.
- The atomic decrement in `lib/Std.Runtime` still adds `usize` maximum,
  because `Atomic[T]` has no `FetchSub`. That operation belongs with the
  atomic family, not this slice.
- The flagship (`dogfood/bsum`) is not yet present. The Weave dogfood now
  spells its node letter and edge arrow as byte literals.

## Flagship use

Byte and char literals in parsing code; `u64` sizes and hashes.
