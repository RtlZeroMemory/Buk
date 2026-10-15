# PANIC-REPORT-001: panics carry a static reason and a source location

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (syntax and failure semantics; MIR; ABI and LLVM; projection; authenticated Kernel declarations) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; E3 [TEXT-CONST-001](TEXT-CONST-001.md) (text-constant operands); the `advanced-concurrency` profile as [ASYNC-PROTOCOL-001](ASYNC-PROTOCOL-001.md) M1 leaves it (E6; SR3) |
| Unblocks | STD-CORE-001 M3 (`StaticText` reasons for `Option.Expect` and `Result.Expect`; built-in reasons for checked Kernel operations); the Panic entries of STD-CORE-001 M1's test report (Scope 9); [ASYNC-FRAMES-001](ASYNC-FRAMES-001.md) (the root report on the authenticated `PanicReport`); [ASYNC-SCOPES-001](ASYNC-SCOPES-001.md) (`PanicReport.Resume` keeps the descriptor); RAWCELL-001 (CacheCell's static recursion reason); TEST-POINTS-001 (`StaticText` point names); PANIC-LOCATION-001 |
| Decisions | SR16; SR3; F2 and OC10 (text constants); AT5 (`Resume` stays with ASYNC-SCOPES-001); SK2 (authenticated declarations in the Kernel root); BA4 (one panic-kind table); SB7; SB8; P3 |
| Profile | advanced-concurrency |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)); v2, reduced to reasons |

## Goal

A Panic carries a static reason and the source location it was raised at:

```buk
let first = match names.Get(0)
{
    .None => panic "names is never empty",
    .Some(value) => value,
};
let config = loaded.Expect("config is loaded before Run");   // STD-CORE-001 M3
```

An uncontained Panic writes one line to standard error, then exits with
status 101:

```text
panic: names is never empty at Buk.Example/src/main.buk:14:15
```

Every containment boundary exposes the same `PanicReport`, with `Reason()` and
`Location()`: thread roots, structured scopes, runtime children, the runtime
root and the test runner. Nothing allocates, unwinds or formats at the panic
site.

## Why now

- STD-CORE-001 M3 declares `Option.Expect(take self, reason: StaticText)` and
  `Result.Expect` (SR15). Every Std caller-bug path is a Panic, and today the
  process only exits 101.
- **The Panic carries nothing.** The `panic` primary has no operand
  (`PanicExpression of TextRange` in `Syntax.fs`, then `BoundPanic`, `HirPanic`
  and the `MirPanic` terminator). Function exits carry only a Panic tag
  (`AbiPlan` `FunctionExits`: `PanicTag`, `TagBits`; the `buk_exit_<id>`
  structs of `LlvmTypes.declareExitTypes`). Suspending completions carry a byte
  code (`AsyncCompletionPlan.Panic`).
- **Startup is silent on Panic.** `LlvmStartup.emit` maps Main's Panic tag to
  `PanicExitCode = 101` and writes nothing. Startup already owns one stderr
  route: `StartupFailurePlan` (`reportTypeName`, `StartupFailurePlan.Sink` =
  `WindowsErrorSink`/`PosixErrorSink`) writes fallible Main's `error: <type>`
  line through GetStdHandle/WriteFile and write(2) (`language/modules-packages.md`).
- **Reports are placeholders.**
  - `PanicReport` is `export opaque PanicReport: i32 { }` in
    `lib/Std.Kernel/src/kernel.buk`.
  - It is not an authenticated identity. `NativeThreadPlan.structuredOutcomeShape`
    and `RuntimePlan` (`RuntimeScopeSpawnPlan.PanicReportType`) take whatever
    type an outcome's Panicked field has.
  - `LlvmConcurrency` builds a null report at four containment points: the
    structured body, thread work, structured child and runtime scope work.
  - `RuntimePrograms.runtimeHostProgram` builds `RuntimeRunError.Panicked` from
    the constant 1.
- **No thread-local storage.** Windows links with `/nodefaultlib
  /entry:mainCRTStartup` against kernel32 and shell32 only (`LinkPlan`,
  `CompilationHost`), and the backend uses no TLS. A thread-local "current
  panic" slot therefore has no CRT TLS directory to rely on.
- **Capsules have no positions.** Rehydrated generic capsule bodies carry none
  (`ProjectionRehydration` uses `SyntheticOrigin.range`), except unsafe-site
  evidence.

## Design gate

The owner ratifies G1. G2 and G3 are compiler-internal: the coordinator
decides them at the pre-implementation review, and the result is recorded in
`compiler/abi-layout.md` and `compiler/projection-interface.md`.

**G1. Reasons, `StaticText` and output (public semantics).**

- **Operand.** `panic` takes an optional operand of type `StaticText`:
  - a string literal: `panic "index out of range"`;
  - a text constant (TEXT-CONST-001): `panic Reasons.NotLoaded`;
  - a `StaticText` value: a parameter, local, field or call result.

  Bare `panic` stays valid, with the built-in reason `explicit panic`. A
  `StringView` value, a `String`, a format expression or any other type is
  rejected.
- **`StaticText`** is a Kernel type. A value is minted only from a string
  literal or a text-constant use in a position whose expected type is
  `StaticText` (target typing), or copied from another `StaticText`. It is
  Copy, Send and Share. `AsView(self): StringView` returns a view with static
  backing. A `StringView` never converts to `StaticText`. Other slices use it
  for compile-time names too: TEST-POINTS-001's point names and
  STD-DATA-001's field tables. Text comparison goes through `AsView()`;
  `StaticText` itself conforms to no comparison interface in this slice.
- **Where a location comes from.** This is the semantic choice:

  | Option | Report | Location of `panic reason` when `reason` is a parameter |
  | --- | --- | --- |
  | (S1) `StaticText` is text only; the report pairs a site descriptor with a reason | two words | the `panic` expression (inside `Expect`) |
  | **(S2) Recommended.** A `StaticText` value is the address of a static descriptor that holds the text and the place it was written. A literal, constant, bare or built-in reason gets a descriptor at the panic site; `panic reason` reports `reason`'s own descriptor | one word | where the reason text was written: for `opt.Expect("…")`, the caller's argument |
  | (S3) `StaticText` parameters are compile-time parameters, with one instantiation per text | one word | the `panic` expression |

  S3 is rejected: it monomorphizes hidden code per text, and a callable value
  cannot carry such a parameter.

  Under S2, SR16's "a static descriptor per panic site" holds for literal,
  constant, bare and built-in reasons. A panic that forwards a `StaticText`
  reports the descriptor of the place where that text was written. S2 is not
  `@caller_location`: a bounds check inside a callee still reports the
  callee's site, and PANIC-LOCATION-001 owns attributing such panics to
  callers. Std.Testing's `TestError` location is unaffected; until
  PANIC-LOCATION-001, a test's name stands in for the call site (SR16).
- **Built-in reasons.** The table is closed and keyed by `PrimitiveEffect`
  (`Effects.fs`; BA4: the one panic-kind table):

  | `PrimitiveEffect` | Operation | Reason |
  | --- | --- | --- |
  | `CheckedArithmetic` | overflow of `+`, `-`, `*`, unary `-`, compound assignment, and `MIN / -1` | `integer overflow` |
  | `CheckedArithmetic` | `/` or `%` by zero | `division by zero` |
  | `CheckedArithmetic` | shift count at least the width | `shift count out of range` |
  | `CheckedIndex` | index outside the receiver | `index out of bounds` |
  | `CheckedIndex` | invalid slice bounds | `slice range out of bounds` |
  | `CheckedCapacity` | `AddReserved` beyond the reservation | `reserved capacity exceeded` |
  | `CheckedStep` | zero range step | `zero range step` |
  | `ClaimCount` | Shared or Weak count overflow, at the `Retain` or `Upgrade` | `shared claim count overflow` |
  | `ScratchExhaustion` | scratch storage exhausted, at the `scratch` block | `scratch capacity exceeded` |
  | (bare `panic`) | | `explicit panic` |

- **Printed form.** The line is `panic: <reason> at <file>:<line>:<column>`,
  then LF on both targets.
  - `<file>` is the package name, `/`, and the file's path relative to the
    manifest directory, with `/` separators: `Buk.Std.Memory/src/text.buk`. No
    absolute path is ever stored, so artifacts stay machine-independent.
  - `<line>` and `<column>` are 1-based, exactly as the compiler's diagnostics
    report the position (`Text.lineAndColumn`).
  - The reason is written as is.
- **Output path.** The panic line extends the existing `StartupFailurePlan`
  sink: one stderr route for both the failure report and the panic line, with
  the same EINTR retry rule. No second sink is added. Startup writes the line
  with one unbuffered write to standard error through that sink, then exits
  101.
  - The sink is `WindowsErrorSink` (`GetStdHandle(STD_ERROR_HANDLE)` and
    `WriteFile`) or `PosixErrorSink` (`write(2)`, retried only on EINTR).
  - The line is assembled in a fixed frame buffer, `PanicMessageCapacity` =
    1,024 bytes. That is below the 4 KiB stack-probe threshold, so no
    `__chkstk` is needed.
  - A longer line is cut inside the reason at a UTF-8 boundary and marked
    `...`, so the location always survives.
  - A failed write is ignored, and the status is still 101.

**G2. Transport (compiler-internal).**

| Option | Verdict |
| --- | --- |
| **(T1) Recommended.** The Panic exit carries the descriptor address. For a function that may panic, the exit tag becomes a pointer-sized word: 0 is success, 1 is failure, and any other value is the descriptor address (descriptors are 8-aligned, never 0 or 1). | Every Panic edge forwards the callee's word, and callable, erased and suspending completions carry it the same way. Containment reads it. No global or per-thread state, no CRT dependency, the same on both targets. Functions without a Panic path keep their exits. |
| (T1b) A descriptor field beside today's tag | Taken only if T1's wider tag changes the named hot loops' IR (STR) or their return lowering. |
| (T2) A per-thread "current panic" slot | Needs implicit TLS (`_tls_used`/`_tls_index`, normally from the CRT, absent under `/nodefaultlib`), or `TlsAlloc` with a startup-allocated index (a process-global startup fact SR11 avoids), plus a separate Linux `__thread` path. That is two target mechanisms and hidden state, and runtime tasks change lanes between activations. Rejected. |
| (T3) A process-global last-panic cell | Threads race on it. Rejected. |

The exit layout is part of the ABI digest. Artifacts built with the old layout
are rejected by cohort identity; there is no compatibility path.

**G3. Descriptors of capsule bodies (compiler-internal).**

| Option | Verdict |
| --- | --- |
| **(P1) Recommended.** The producer owns the descriptors of every body it publishes as a capsule: generic bodies, and inline capsules once INLINE-CAPSULE-001 lands. | Each such body has one read-only descriptor table. Its symbol derives from the body's stable key, with no position in the name. A deterministic traversal numbers the descriptor sites: every `panic`, every operation whose `PrimitiveEffect` may panic, and every `StaticText` minting site. The capsule records only the site count. A consumer's instantiation references `table[ordinal]`. A line move changes the producer's table bytes, but not the capsule or consumer objects, so the query cutoff holds. |
| (P2) Every capsule node carries its own site record | Self-contained, but any line move above a generic body changes its capsule identity and rebuilds every consumer instantiation. |

Rehydration checks the recorded site count against the rehydrated body, and a
mismatch is rejected with a BKI code.

## Scope

1. **Syntax.** `Syntax.fs`: `PanicExpression` gains an optional operand. After
   `panic`, a token that can start a postfix expression begins the operand.
   `;`, `,`, `}` and other tokens leave the panic bare, so every existing use
   parses unchanged. Grammar: `primary = … | "panic", [ postfix ] | "trap" ;`.
2. **Kernel declarations.** These go in the root module (SK2). They are
   authenticated in `Builtins.fs` (`AuthenticatedTypeIdentity`) and listed
   under `semantic-support-types` in `status/compiler-primitives.json`:

   ```buk
   // Static text and where it was written; minted only by the compiler.
   export opaque StaticText: usize
   {
       @trusted(static-text-view)
       export func AsView(self): StringView [pure, noalloc, no_panic, no_trap];
   }

   export struct SourceLocation { File: StringView; Line: u32; Column: u32; }

   // A contained or uncontained Panic; minted only by containment.
   export opaque PanicReport: usize
   {
       @trusted(panic-report-reason)
       export func Reason(self): StringView [pure, noalloc, no_panic, no_trap];
       @trusted(panic-report-location)
       export func Location(self): SourceLocation [pure, noalloc, no_panic, no_trap];
   }
   ```

   The role names are this spec's proposal; the inventory row fixes them.

   - Both opaque types hold a descriptor address. A scalar representation keeps
     them Copy, Send and Share; a raw pointer would make them NoSend, and
     `ThreadOutcome.Panicked` crosses threads.
   - The members are authenticated trusted members with fixed result facts:
     every view they return has static backing and never borrows the report.
   - A new irreducible inventory family, `panic-descriptors`, records the
     roles: descriptor emission, `StaticText` minting, report minting at
     containment, and the three members. Its hostile evidence covers the
     dimensions `irreducible` requires.
   - `PanicReport` and `StaticText` are not prelude names (SR8's list is
     unchanged).
3. **Binder.**
   - `BoundPanic` records its reason: literal, text constant, `StaticText`
     value, or bare. Its type stays `Never`.
   - A string literal or text-constant use whose expected type is `StaticText`
     binds as a `StaticText` minting at that range.
   - A new binder code reports any other operand or argument: "panic reason must
     be static text: a string literal, a text constant or a StaticText value".
     For a `StringView` local bound to a literal, a note suggests declaring it
     `StaticText` or passing the literal.
4. **HIR.**
   - `HirPanic` carries the reason, and a `StaticText` minting node carries its
     text and range.
   - `HirExpressionVerification` rejects a minting node without a literal or
     constant source.
   - Bodies record their descriptor sites in deterministic order (G3).
5. **MIR.**
   - Every `MirPanic` names its report source: a descriptor site of this
     function, or a forwarded report value. The forwarded value comes from a
     callee's Panic edge, a `StaticText` operand, or an existing report (the
     form ASYNC-SCOPES-001's `Resume` uses).
   - The invoke Panic edges (`MirInvokePanic`, `MirInvokeFailurePanic`, the
     interface and callable forms, and `MirInitializationPlan.Panic`) expose the
     callee's report to their Panic block. The value survives the panic-free
     cleanup blocks that `MirTransforms` inserts.
   - Every compiler-inserted Panic edge creates its site where the edge is
     lowered: `MirCheckedBinary`, `MirCheckedRefCount`, the index, slice and
     `AddReserved` checks, and the scratch-capacity edge in `LlvmTerminators`.
   - MIR verification rejects a Panic exit without a report source, and a
     forged report value.
6. **ABI and LLVM.**
   - `AbiPlan` and `LlvmTypes.declareExitTypes` take G2's layout, for function,
     callable and erased exits.
   - Suspending completions store the report beside their success and failure
     destinations.
   - Descriptors are emitted as read-only constants
     `{ Reason: StringView; File: StringView; Line: u32; Column: u32 }`, 40
     bytes on x64. Reason and file bytes are shared within an object. Only
     sites that exist emit one.
   - `LlvmStartup.emit` prints and exits per G1. It prints before the existing
     teardown, so a later storage-balance trap cannot hide the message.
7. **Containment and the pinned report type.**
   - `LlvmConcurrency`'s four containment points and
     `RuntimePrograms.runtimeHostProgram` fill the real descriptor, replacing
     null and the constant 1.
   - `NativeThreadPlan.structuredOutcomeShape` and `RuntimePlan` check each
     Panicked field against the authenticated `PanicReport`, instead of taking
     the field's type.
   - Coordination: ASYNC-FRAMES-001 rebuilds the runtime host on this report
     (its acceptance 23, "the same nominal `PanicReport`"), and keeps the
     descriptor when it replaces `runtimeHostProgram`. ASYNC-SCOPES-001's
     `PanicReport.Resume(take self): Never` re-originates a Panic with the same
     descriptor through MIR's forwarded-report form; it needs only its
     authenticated role (AT5).
8. **Projection.**
   - Capsule bodies follow G3.
   - `StaticText`, `SourceLocation` and `PanicReport` in signatures project as
     the Kernel identities.
   - A consumer mints `StaticText` for its own arguments in its own object.
   - A forged descriptor table count, a forged minting node, or a capsule that
     constructs a report is rejected with a BKI code.
9. **Test runner.** Whichever lands second carries the runner case.
   - If STD-CORE-001 M1 is on main when this slice starts, this slice extends
     `buk.test-report.v1`'s Panic entry with `Reason()` and `Location()` and
     adds acceptance 10's runner case.
   - Otherwise STD-CORE-001 M1 builds its `test-containment` on this report and
     lists that case.
10. **Corpus.** `tests/Buk.Tests/CorpusTests.fs` and `tests/corpus/README.md`
    gain `expect-stderr:`, exact and repeatable like `expect-stdout:`. It
    applies to run cases only, and `CorpusHeaderTests` covers its malformed
    spellings.
11. **Std use and flagship use** below.

## Out of scope

- `PanicReport.Resume` (ASYNC-SCOPES-001, AT5) and `ThreadHandle.JoinValue`
  (plan §12).
- `@caller_location` and caller attribution of callee panics
  (PANIC-LOCATION-001).
- Runtime-formatted reasons, a `PanicReport` that owns text, and any allocation
  on a Panic path.
- `DisplayFormat` and `Debug` conformances for `PanicReport` and
  `SourceLocation`. They need integer text, so STD-CORE-001 adds them.
- Console-aware output: the bytes are UTF-8 through `WriteFile`. Console
  rendering belongs to STD-PLATFORM-002. SIGPIPE dispositions are SR24's,
  also STD-PLATFORM-002.
- Trap reporting (`trap` stays silent and fatal).

## Acceptance

1. `panic "…"`, `panic Reasons.X` (a text constant) and bare `panic` exit 101.
   Standard error is exactly `panic: <reason> at <file>:<line>:<column>\n`,
   with the reason literal, the constant's text or `explicit panic`, and the
   location of the `panic` expression. The bytes are the same on both lanes.
2. Each built-in reason in G1's table prints with the location of its
   operation, on both lanes. The cases are overflow, division by zero, shift
   count, index, slice range, `AddReserved` capacity, zero range step and
   scratch capacity. The claim-count reason is checked by its descriptor in a
   unit test, since 2^63 claims cannot be executed.
3. A Panic forwarded through each of these keeps its origin's report: a direct
   call, a generic instantiation, a callable value, an interface call, a
   closure, a suspending call and an `OwnedArray` initializer.
4. Under S2:
   - `func Require(ok: bool, reason: StaticText) { if not ok { panic reason; } }`
     called as `Require(false, "config missing")` reports `config missing` at
     the caller's literal;
   - a `StaticText` returned from a function that chooses among literals
     reports the chosen literal's location;
   - a `StaticText` stored in a struct field and sent to another thread does
     the same;
   - `let names: [StaticText; 2] = ["X", "Y"];` mints both elements, and
     `names.AsSpan()` passes as `Span[StaticText]` (STD-DATA-001's field
     tables rely on this);
   - a text constant from another package, used as `StaticText` (source-free
     too), reports the use site.
5. These are each the new binder code: a `StringView` local passed as
   `StaticText`; `panic` with a `String`, a format expression or a call
   returning `StringView`; `StaticText` from any non-literal source. Source
   cannot construct `StaticText` or `PanicReport` (the existing
   opaque-construction diagnostics).
6. Containment: a child thread (`Std.Thread.Spawn`, then `Join`), a
   `ThreadScope` child, a runtime `Scope.Spawn` child and the runtime host root
   each yield `Panicked(report)`. The report's `Reason()` and `Location()`
   equal what the uncontained Panic prints, and none is the old placeholder.
7. Source-free:
   - a panic inside a generic capsule body from another package reports the
     producer's file and line, through `.bki`-only dependencies as well;
   - moving lines above that body changes no consumer object (P1);
   - a forged site count or minting node is rejected with a BKI code.
8. STR:
   - a function without a Panic path has the same exit type and O2 IR as
     before the slice;
   - in the named loops (a checked-add loop, a bounds-checked span sum and a
     `List` push loop), the O2 loop body gains no instruction; descriptor
     addresses appear only in Panic blocks;
   - no Panic path calls an allocator: the startup print block and the
     containment blocks contain no provider call;
   - descriptors are in a read-only section.
9. Output limits:
   - a reason longer than the buffer is cut at a UTF-8 boundary, with `...`
     and the full location;
   - a non-ASCII reason prints byte-exact;
   - a failing write still exits 101 (Linux: standard error is `/dev/full`;
     Windows: standard error is a pipe whose reader has closed).
10. Test runner (Scope 9): a panicking test is reported with its reason and
    location, and the remaining tests still run.
11. MIR verification rejects a Panic exit without a report source, and a forged
    report value (UNIT).

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR (run, ISO) | Acceptance 1: literal, constant and bare reasons; `expect-exit: 101`, exact `expect-stderr` | both |
| T2 | COR (run, ISO) | Acceptance 2: each executable built-in reason and location | both |
| T3 | COR (run, ISO) | Acceptance 3: forwarding through every call form | both |
| T4 | COR (run, ISO) | Acceptance 4: `StaticText` parameter, return, field, cross-thread, array and span, constant | both |
| T5 | COR (fail) | Acceptance 5: each rejected operand or argument, with the exact code | both |
| T6 | NAT | Acceptance 6: thread, structured scope, runtime child and runtime root reports | both |
| T7 | SF (F#) | Acceptance 7: capsule panic sites, line-move cutoff, hostile tables and nodes | both |
| T8 | STR | Acceptance 8: unchanged no-Panic exits and loop bodies at O2; no allocator calls; read-only descriptors | both |
| T9 | ISO (F#) | Acceptance 9: truncation, non-ASCII bytes, failing write | both |
| T10 | UNIT | Acceptance 10, if the runner case falls to this slice | both |
| T11 | UNIT (F#) | Acceptance 11 and the claim-count descriptor of acceptance 2 | both |
| T12 | UNIT (F#) | `expect-stderr` header rules in `CorpusHeaderTests` | Windows |
| T13 | STR | startup declares the stderr sink symbols once, and both the fallible-Main failure report and the panic print use them (no second sink) | both |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

- The bare `panic` sites in `lib/` gain reasons that name the broken invariant,
  for example `lock poisoned`, `recursive Once initialization` and `read count
  exceeds the buffer`. A reason used more than once becomes a text constant.
  The sites are:
  - `Std.IO`: 3;
  - `Std.IO.Buffered`: 4;
  - `Std.Platform` (Windows file): 1;
  - `Std.Sync`: 10;
  - `Std.Runtime`: 2. Std.Runtime is a lane M path, but no lane M writer runs
    in phase R1 (plan §4).
- `development/buk-stdlib-code-standards.md` ("Failure, resources and
  storage"): a Std `panic` states its reason, and a bare `panic` in `lib/` is a
  review finding.
- Adoption list: empty. A Std stand-in written before this lands, such as a
  comment explaining a bare `panic`, is added here and migrated.

## Documents and ledgers to update

- `language/failure.md`: the reason operand, `StaticText`, `PanicReport.Reason`
  and `Location`, the built-in reasons, and the printed form at the startup
  boundary.
- `language/syntax.md` and `language/grammar.md`: the `panic` operand.
- `std/foundation-api.md`: the `PanicReport` block (representation, `Reason`,
  `Location`; `Resume` stays, owned by ASYNC-SCOPES-001), `StaticText` and
  `SourceLocation`.
- `std/package-architecture.md`: the Kernel root list.
- `compiler/abi-layout.md`: G2's exit layout and the descriptor.
- `compiler/projection-interface.md`: G3's descriptor tables.
- `compiler/diagnostics.md`: the new binder code and the BKI codes.
- `status/compiler-primitives.json`: the three identities and the
  `panic-descriptors` family.
- `status/language-capabilities.json`: new evidence on `lang.panic-trap`. Its
  state stays validated.
- `tests/corpus/README.md`: `expect-stderr`.
- `development/buk-stdlib-code-standards.md`: the reason rule.

## Flagship use

bsum's bare panics get reasons:
- `dogfood/bsum/src/main.buk`: the two `.None => panic,` arms after
  `arguments.Get` and `GetPath` become
  `.None => panic "input argument index is in range",`;
- `dogfood/bsum/src/output.buk`: the `Rune.TryFrom(…) catch { _ => panic, }`
  reason names the scalar invariant.

A bsum bug then reports its line instead of a bare 101.
