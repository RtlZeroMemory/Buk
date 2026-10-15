# ABI-INTEXT-001: C ABI integer extension for narrow scalars

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; SCALAR-001 |
| Unblocks | Linux native FFI claims (LINUX-LANE-001 evidence for narrow C scalars); FFI-VARIADIC-001 (variadic promotion reuses the integer-extension record) |
| Decisions | SC5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Every C AbiPlan records the integer extension that the target ABI requires for
scalars narrower than 32 bits, in parameters and in returns, and LLVM applies it.
Clang's `signext`/`zeroext` placement is the reference.

## Why now

SCALAR-001 admits `i8` and `i16` directly in C signatures and bridges them to
`C.SChar`/`C.Short` (decision SC5). On SysV x86-64 the caller must sign- or
zero-extend a narrow argument, and a function must extend its narrow return
value. Clang emits `i8 noundef signext` and relies on it (`movl %edi, %eax`).

Buk applies only `byval`/`align` attributes today
(`LlvmDeclarations.foreignParameterAttributes`, `LlvmCallables`). A Buk `i8` -1
passed to a clang-compiled `int f(int8_t)` on Linux can therefore arrive as 255.
The same gap already existed for `u8`, `u16`, `C.SChar`, `C.UChar`, `C.Short`,
`C.UShort` and `C.Bool`.

Windows x64 is not affected (MS x64 extends only `bool`). The ledgers claim no
Linux native FFI.

## Scope

- `Buk.Codegen.Abi` (CAbiClassifier) records extension (sign, zero or none) for
  each foreign parameter and return, per target, as `compiler/abi-layout.md`
  "Foreign and runtime planning" requires.
- `LlvmDeclarations`/`LlvmCallables` apply `signext`/`zeroext` to imported
  declarations, call sites and exported definitions from that record only; no
  second classifier.
- Exported Buk functions extend narrow returns and do not rely on callers
  extending narrow arguments beyond what the ABI guarantees.

## Acceptance

- A native FFI test with widening C callees (`int widen_i8(int8_t)`,
  `unsigned widen_u16(uint16_t)`, `int widen_bool(bool)`) and a C caller of Buk
  exports returning `i8` and `u16`. It passes on Windows x64 and on the Linux
  lane, including at -O2.
- ABI plan tests pin the recorded extension per target.

## Documents and ledgers to update

`compiler/abi-layout.md`, `language/c-abi.md` if wording changes,
`status/language-capabilities.json` (`lang.complete-integers` blocker).
