# FFI-VARIADIC-001: exact C variadic declarations and calls

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (declaration syntax and C ABI, LLVM call lowering, projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; ABI-INTEXT-001 (the AbiPlan integer-extension record, which variadic promotion reuses); FFI-SYMBOL-LINK-001 (C-symbol agreement, which must compare the variadic marker); BKI-ENCODING-001 (entry gate E4: the encoding of the new FFI field); ASYNC-PROTOCOL-001 M1 (entry gate E6: the Linux lane that the SysV evidence needs) |
| Unblocks | STD-SYSTEM-001 M1 (`syscall` for futex in `Std.Sys.Wait`); STD-PLATFORM-002 M1 (`openat` with a mode, `ioctl` with `TIOCGWINSZ`, `fcntl` with `F_DUPFD_CLOEXEC`); TEST-POINTS-001 (seams over variadic externs) |
| Decisions | SR2, SR3, SR6; SC5; MD2, MD5; D5; SB7, SB8; this slice's design gate, a `proposed` entry that amends `language/c-abi.md`; its recommended default is approved by the owner, 2026-10-15 (plan §4) |
| Profile | advanced-concurrency, available once ASYNC-PROTOCOL-001 M1 has landed (SR3); its Linux lane runs the SysV cases |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

A C variadic function is declared exactly, with a trailing `...`, and is called
with integer and pointer arguments after C's default argument promotions. The
call is an LLVM variadic call, so the target's variadic convention holds:
- on SysV x86-64 the caller sets `%al` to an upper bound of the vector
  registers used;
- on Windows x64 variadic integer and pointer arguments use the same registers
  and stack slots as fixed ones, inside the caller's 32-byte home area.

Float, aggregate and vector variadic arguments stay refused.

## Why now

The Std ABI base holds exact C declarations, one per symbol (SR6). Four
functions the rewrite needs are variadic in their C prototypes:

| Function | C prototype | Consumer |
| --- | --- | --- |
| `syscall` | `long syscall(long number, ...)` | STD-SYSTEM-001 M1: futex wait and wake; glibc exports no futex function |
| `openat` | `int openat(int dirfd, const char *path, int flags, ... /* mode_t mode */)` | STD-PLATFORM-002 M1 |
| `ioctl` | `int ioctl(int fd, unsigned long request, ...)` | STD-PLATFORM-002 M1 (`TIOCGWINSZ`) |
| `fcntl` | `int fcntl(int fd, int cmd, ... /* arg */)` | STD-PLATFORM-002 M1 (`F_DUPFD_CLOEXEC`) |

Today:
- `language/c-abi.md` says variadics fail closed.
- `FfiBindgen.declaration` (`src/Buk.Compiler/FfiBindgen.fs`) raises
  "variadic function ... is unsupported" for a Clang `FunctionDecl` with
  `variadic` set.
- No extern can be declared variadic, because the parameter grammar has no
  marker.

A fixed-arity declaration is not exact. It works on glibc x86-64 only by
accident: `syscall` and `ioctl` are assembly stubs that ignore `%al`, and
`openat` reads `mode` only under `O_CREAT` or `O_TMPFILE`.
`lib/Std.Sys.Files/src/linux.buk` already declares `open` with a fixed third
parameter.

This is the sceptic review's item 4 and the technical review's item 9 on the
v1 drafts.

## Design gate

Four choices are open. The slice records them as one `proposed` decision with
the recommended defaults below. They amend `language/c-abi.md`, so the owner
ratifies them before implementation starts.

| # | Choice | Options | Recommended default |
| --- | --- | --- | --- |
| G1 | Declaration marker | (a) a trailing `...` in the extern's parameter list; (b) a `@variadic` attribute | (a). The marker sits where C writes it, the declaration reads as the prototype, bindgen emits it directly and projection shows it in the signature. With an attribute, a parameter list that looks complete sits beside call sites that pass more arguments. |
| G2 | Narrow integer arguments (`i8`, `u8`, `i16`, `u16`, `C.Char`, `C.SChar`, `C.UChar`, `C.Short`, `C.UShort`, `C.Bool`, and `C.WChar` where it has 16 bits) | (a) apply C's default argument promotions: the value passes as a C `int`, sign- or zero-extended by its own signedness; (b) refuse them, so the caller converts first | (a). The promotion is part of the C calling contract and is lossless. The AbiPlan records it, as ABI-INTEXT-001 records the extension of narrow fixed parameters. Refusal would add conversions that no C caller writes. |
| G3 | An integer literal whose type comes only from the `i32` default ([types](../../language/types.md)) | (a) refuse it with a diagnostic that asks for a typed value; (b) admit it as `i32`, as C admits `int` | (a). A variadic slot has no expected type. An `int` where the callee reads a `long` or a pointer is the classic C variadic bug: a literal `0` meant as a null pointer leaves the upper half of the register undefined. Named constants and typed values are already the Std idiom (D5). |
| G4 | `C.Float` and `C.Double` arguments | (a) refuse in this slice; (b) admit now, promoting `C.Float` to `C.Double` | (a). Float values execute since FLOAT-001 landed in ERA1, but no consumer of this slice (`syscall`, `openat`, `ioctl`, `fcntl`) passes one, so admission would ship untested by any Std use. The slice that admits them adds the promotion, the `%al` vector count and the Windows x64 duplication into integer registers, with native evidence. |

Under every option, aggregates (structs, unions and fixed arrays by value) and
the `Out`, `OutPtr` and `Uninit` pointer kinds are refused in variadic
position. A variadic callee declares no layout or initialization contract, so
nothing could justify the facts those kinds carry.

## Scope

1. **Syntax** (`src/Buk.SourceSyntax/Syntax.fs`).
   - A new `Ellipsis` token kind for three adjacent dots. The lexer keeps `..`
     and `..=` unchanged.
   - `parseFunction` accepts `...` as the last item of a parameter list, after
     at least one parameter, and records a new `FunctionSyntax.Variadic` field.
     A `...` anywhere else, a second `...` and a `...` with no fixed parameter
     are SYN diagnostics.
   - `language/grammar.md` gains, for extern functions only:
     `variadic_parameters = "(", parameter, { ",", parameter }, ",", "...", ")" ;`
2. **Declarations** (`src/Buk.Semantics/Binding/DeclarationContracts.fs`,
   `src/Buk.Semantics/Binding/FunctionSignatures.fs`,
   `src/Buk.Semantics/SemanticModel.fs`).
   - `DeclarationContracts.externHeaderProblems` admits `...` only on an
     `extern` declaration with the `.C` convention. A `...` on a body-bearing or
     non-extern function, and a variadic `@callconv(.WinApi)` extern, are
     located SEM diagnostics. C function-pointer types
     (`extern("c") unsafe func(...)`) gain no variadic form.
   - `FunctionSignatures.externHeader` sets a new `Variadic` field of
     `ImportedFfiBoundary`. The one field reaches HIR, MIR
     (`MirImportedFunction.Ffi`), the AbiPlan and projection; no second flag
     exists anywhere.
   - Declaring a variadic extern needs the same exact-module RawFfi authority
     as any extern (MD2). Nothing new is granted.
3. **Calls** (`src/Buk.Semantics/Binding/ArgumentBinding.fs`, the call driver in
   `src/Buk.Semantics/Binding/BodyBinding.fs`, `src/Buk.Semantics/Ffi.fs`).
   - `ArgumentBinding.layout` fills the fixed parameters as today. For a
     variadic target, the positional arguments after them form the variadic
     tail instead of SEM018 "too many arguments". A label on a tail argument is
     SEM141. Fewer arguments than fixed parameters stays SEM018.
   - Each tail argument binds without an expected type, as a Look value passed
     by copy. One new function beside `Ffi.classify` (named here
     `Ffi.variadicArgument`) admits its type and gives its promoted type:

     | Argument type | Passed as | Extension |
     | --- | --- | --- |
     | `C.Int`, `C.UInt`, `i32`, `u32`, `C.Long`, `C.ULong`, `C.LongLong`, `C.ULongLong`, `i64`, `u64`, `C.Size`, `C.SSize`; `C.WChar` where it has 32 bits (Linux) | itself | none |
     | `i8`, `i16`, `C.SChar`, `C.Short`; `C.Char`, which is signed on both admitted targets | C `int` | sign |
     | `u8`, `u16`, `C.UChar`, `C.UShort`, `C.Bool`; `C.WChar` where it has 16 bits (Windows) | C `int` | zero |
     | `Ptr[T]`, `MutPtr[T]`, `NullablePtr[T]`, `NullableMutPtr[T]`, C function pointers | itself | none |
     | a `@repr(transparent)` type whose field has one of the rows above | its field's row | its field's |
     | `C.Float`, `C.Double` | refused (G4) | — |
     | aggregates, fixed arrays, `Out[T]`, `OutPtr[T]`, `Uninit[T]`, and every type that is not CAbiSafe | refused | — |

     `isize` and `usize` are not CAbiSafe ([C ABI](../../language/c-abi.md)),
     so a caller converts them to `C.SSize` or `C.Size` through the SC5
     bridges, as for a fixed parameter.
   - A refusal is a located SEM diagnostic that names the argument position and
     the first refused type path, as SEM247 does for a fixed parameter. An
     integer literal whose type would come only from the `i32` default is
     refused (G3).
   - The call stays an `ffi_call` unsafe site. Its unsafe block, reason and
     `unsafe-map` reporting are unchanged.
4. **HIR and MIR verification**
   (`src/Buk.Semantics/Hir/HirExpressionVerification.fs`, the HIR026 call arm;
   `src/Buk.Mir/MirValueVerification.fs`, the MIR003 `MirCall` arm).
   - A call may carry more arguments than its target has parameters only when
     the target's `ImportedFfiBoundary.Variadic` is set. Each tail argument is
     a Look pass at its own position, not retired, of an admitted variadic
     type. Anything else stays HIR026 or MIR003.
   - The MIR consumers that pair arguments with parameters (borrow argument
     collection, call contracts, `MirParameterPassing`) treat a tail argument as
     a by-value Look read of a Copy C value. A pointer argument carries no
     relation fact, as for any raw pointer passed to C.
5. **ABI planning** (`src/Buk.Codegen/AbiPlan.fs` `AbiPlanning.plan`,
   `src/Buk.Codegen/CodegenModel.fs`).
   - `PlannedForeignFunction` gains `Variadic`.
   - The plan records one entry per argument type that appears in a variadic
     tail: the promoted C scalar, its `Ffi.classify` classification and the
     ABI-INTEXT-001 extension. The backend reads only this record; it never
     classifies.
   - A C export (`@export(.C)`) is never variadic.
6. **LLVM** (`src/Buk.Backend.Llvm/LlvmDeclarations.fs` `declareFunctions`;
   `src/Buk.Backend.Llvm/LlvmCallables.fs` `emit`, the `MirCall` arm).
   - A variadic import is declared with an LLVM function type whose `isVarArg`
     flag is set and whose parameters are the fixed ones.
   - A call passes the fixed arguments as today, then each tail argument in its
     promoted type. A narrow argument is converted to `i32` by `sext` or `zext`
     according to the recorded extension, as Clang emits for the same C call.
   - LLVM's variadic call lowering then applies the target convention of the
     Goal. The compiler adds no target-specific code for `%al` or home slots.
   - The ABI011 symbol-reuse check in `declareFunctions` compares LLVM function
     types, which include the variadic flag. SEM372 (item 7) reports a
     disagreement first, so ABI011 stays an internal invariant.
7. **C-symbol agreement** (the SEM372 check in
   `src/Buk.Semantics/Binding/Binding.fs` that FFI-SYMBOL-LINK-001 extends to
   dependency externs). The variadic marker is part of the compared signature:
   a variadic and a fixed declaration of one C symbol, in one package or across
   a dependency, is SEM372 naming both declarations.
8. **Projection** (`src/Buk.Semantics/Projection/ProjectionEncoding.fs`, the
   FFI boundary encoder and decoder; `ProjectionBundle.fs`, the FFI
   verification).
   - The `Variadic` field is encoded in the FFI boundary in the BKI-ENCODING-001
     format. It is part of the declaration's public contract, so adding or
     removing `...` changes PublicContractHash.
   - `ProjectionApiDiff.semanticDiff` compares no FFI boundary fact today. It
     gains the variadic flag in the function signature it compares, so adding
     or removing `...` is reported as a signature change.
   - Bundle verification rejects a variadic flag on a declaration without an
     FFI boundary, on a WinApi boundary or on a declaration with no fixed
     parameter.
   - A source-free consumer admits and refuses calls from the projected
     contract alone, with the same diagnostics.
9. **Bindgen** (`src/Buk.Compiler/FfiBindgen.fs`, `FfiBindgen.declaration`). A
   Clang `FunctionDecl` with `variadic` set emits
   `export extern unsafe func name(fixed parameters, ...): Result;` when every
   fixed parameter is supported. A function with a `va_list` parameter stays
   unsupported, so `vprintf`-style functions still fail closed.

## Out of scope

- Float variadic arguments (G4). A later slice admits them, with a consumer.
- Aggregates, vectors and `long double` in variadic position.
- Variadic Buk functions, `va_list` and `va_arg`. Buk defines and exports
  nothing variadic.
- Variadic C function-pointer types and variadic callbacks.
- FfiTreaty facts over a variadic tail. A treaty still describes the fixed
  parameters.
- Darwin and ARM64 evidence. LLVM's variadic lowering serves those targets
  once they are admitted (plan §9); this slice claims nothing for them.

## Acceptance

1. **Syntax.** `...` parses only as the last parameter-list item after at
   least one fixed parameter. Misplaced and repeated `...`, and `...` alone,
   are SYN diagnostics. Every existing file in `lib/`, `dogfood/` and
   `tests/corpus/` lexes to the same token sequence as before.
2. **Declarations.** A variadic extern binds. `...` on a body-bearing or
   non-extern function, and on a `@callconv(.WinApi)` extern, is a located SEM
   diagnostic.
3. **Admitted calls.** A C fixture function reads each variadic argument with
   `va_arg` at its promoted C type and returns a checksum of the exact bits it
   read. Calls from Buk with every admitted row of Scope item 3 return the
   expected checksum on both lanes, including:
   - `i8` -1 read as `int` -1, and `u8` 255 read as `int` 255;
   - a `C.Bool` true, obtained from the fixture, read as `int` 1;
   - `i64` 2^40 + 3 and `u64` 2^64 − 1 intact;
   - a pointer and a C function pointer that round-trip;
   - a `@repr(transparent)` wrapper over `C.Int`;
   - more variadic arguments than argument registers (more than six on SysV,
     more than four on Windows x64), so some pass on the stack.
4. **Refusals.** Each refused kind is a located SEM diagnostic naming the
   position and the refused type: `C.Double`, `C.Float`, a struct by value, a
   fixed array, `Out[T]`, `OutPtr[T]`, `Uninit[T]`, a type that is not
   CAbiSafe (for example `StringView`), `isize`, an integer literal with only
   the `i32` default, and a labeled tail argument. Too few arguments is
   SEM018.
5. **Call shape.** The call site uses the variadic LLVM function type and
   passes narrow arguments as `i32` after `sext` or `zext`. On the Linux lane,
   assembly produced from that IR by the pinned toolchain sets `%al` before
   the call.
6. **glibc on the Linux lane.**
   - `syscall(SYS_gettid)` equals `gettid()`.
   - `syscall(SYS_futex, word, FUTEX_WAKE_PRIVATE, WakeOne, NoTimeout,
     NoSecondWord, NoValue)` on a word with no waiter returns 0, with every
     variadic argument a typed `C.Long` constant or a typed pointer (G3: no
     bare literal in variadic position; `WakeOne: C.Long = 1`,
     `NoValue: C.Long = 0`, and `NoTimeout` and `NoSecondWord` null pointers of
     the declared pointer types).
   - `openat(AT_FDCWD, path, O_CREAT | O_WRONLY | O_CLOEXEC, mode)` creates a
     file whose permission bits equal `mode` masked by the process umask.
   - `fcntl(fd, F_DUPFD_CLOEXEC, MinimumDescriptor)` with
     `MinimumDescriptor: C.Int = 10` returns a descriptor of at least 10 with
     `FD_CLOEXEC` set.
   - `ioctl(fd, TIOCGWINSZ, pointer)` on a regular file fails with `ENOTTY`.
7. **Symbol agreement.** A variadic and a fixed declaration of one C symbol is
   SEM372, both within one package and against a dependency's extern. No
   ABI011 internal error arises.
8. **Source-free parity and hostile bundles.**
   - A consumer of a package that exports a variadic extern makes the
     acceptance 3 calls against source and against the `.bki` alone, with
     identical LLVM IR for the calls and the same acceptance 4 diagnostics.
   - Verification rejects, with exact BKI diagnostics, a bundle whose variadic
     flag sits on a non-FFI declaration, on a WinApi extern or on a
     declaration with no fixed parameter.
   - API diff reports adding `...` to an exported extern as a signature change.
9. **Bindgen.** `int sum(int count, ...);` generates the variadic declaration
   and builds. `int vsum(int count, va_list arguments);` is still refused.
10. **Owner text.** `language/c-abi.md` no longer says that variadics fail
    closed. It states the admitted argument rows, the promotions and the
    refusals.
11. **Std use.** `lib/Std.Sys.Files/src/linux.buk` declares `open` exactly and
    passes the mode as a variadic `u32`. The existing Linux file tests pass
    unchanged.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT | lexer and parser: the `Ellipsis` token, its legal position, SYN diagnostics, and token-sequence equality over `lib/`, `dogfood/` and `tests/corpus/` (acceptance 1) | both |
| T2 | COR fail | `tests/corpus/fail/ffi/variadic-*.buk`: the SEM diagnostics of acceptance 2 and 4 | both |
| T3 | NAT | C fixture checksums for every admitted row, including stack-passed arguments (acceptance 3) | both |
| T4 | DIF | the same fixture calls made from a clang-compiled C caller and from Buk return equal checksums | both |
| T5 | STR | variadic call shape in LLVM IR; `%al` setup in the Linux assembly (acceptance 5) | both (assembly check: Linux) |
| T6 | NAT | glibc `syscall`, `openat`, `fcntl` and `ioctl` rows (acceptance 6) | Linux |
| T7 | COR fail + UNIT | SEM372 for variadic against fixed declarations, local and across a dependency (acceptance 7) | both |
| T8 | SF | source-present against `.bki`-only consumer IR and diagnostics; hostile bundles; API diff (acceptance 8) | both |
| T9 | UNIT | bindgen variadic and `va_list` headers (acceptance 9) | both |
| T10 | NAT | the existing Linux file tests after the `open` migration (acceptance 11) | Linux |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

- **STD-SYSTEM-001 M1** declares `syscall(number: C.Long, ...): C.Long` in
  `Buk.Std.Sys.Posix` and calls futex through it in `Std.Sys.Wait`. glibc's x86_64
  `syscall` is an assembly stub (`syscall.S`) that reads six register-sized
  arguments, so the exact call passes `C.Long` values and pointers, never a C
  `int`.
- **STD-PLATFORM-002 M1** declares `openat`, `ioctl` and `fcntl` exactly. It
  passes the mode as `C.UInt` (`mode_t`), the `TIOCGWINSZ` argument as a
  `MutPtr` to the target's window-size layout and the `F_DUPFD_CLOEXEC`
  minimum as `C.Int`.

## Adoption list

`lib/Std.Sys.Files/src/linux.buk` declares `open(path: Ptr[C.Char], options:
i32, mode: u32): i32`, a fixed-arity stand-in for this feature. This slice
declares `open(path: Ptr[C.Char], options: i32, ...): i32` and migrates its
two call sites to pass `mode` as a variadic `u32`. STD-PLATFORM-002 later
deletes the package, and its replacement uses `openat`.

## Documents and ledgers to update

- `language/c-abi.md`: the amendment of G1–G4.
- `language/grammar.md`: the variadic parameter production.
- `language/unsafe-ffi.md`: raw foreign declarations with `...` and their
  calls.
- `compiler/abi-layout.md` ("Foreign and runtime planning"): variadic call
  planning and the promotion record.
- `compiler/ffi-bindgen.md`: variadic imports; `va_list` stays unsupported.
- `compiler/diagnostics.md`: the new SYN, SEM and BKI identities.
- `development/decision-log.md`: the gate's entry and its disposition.
- `status/language-capabilities.json`: new evidence rows on `lang.c-ffi-core`
  (the row stays `validated`; no state changes).
- `development/test-affinity.json`: rules for the new test files.

## Flagship use

None directly: `dogfood/bsum` declares no C function. It first relies on this
slice through Std.Sync's futex locks after STD-SYSTEM-001.
