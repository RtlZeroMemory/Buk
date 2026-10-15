# INTERP-001: typed `$"…"` interpolation

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | TEXT-001 (landed; `TextWriter` and `DisplayFormat`); TEXT-DEBUG-001 (`Debug` for `?`); CAPSULE-PRIVATE-DISPATCH-001 (landed); IFACE-GENERIC-DEFAULT-001 (method-generic TextWriter defaults); FLOAT-001 (float specifiers); STD-CORE-001 M4 (the TextWriter defaults and integer text) |
| Unblocks | STD-TEXT-001 M3 (formatting breadth) and every later Std message, test failure text and log line |
| Decisions | SR17 (settles this slice's design); P2; T1, T2 (amended: `Hex`/`Binary` become specs); T3 and D4 as SR17 amends them |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3) |
| Status | queued (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md); design settled by SR17 when ratified) |

## Goal

`$"count={count} ratio={ratio:.2}"` is a typed, zero-cost format value, as
`language/syntax.md` and `language/grammar.md` specify. It is not an owned
string, involves no runtime format parsing, and reaches every sink through one
verb, `Print`.

## Design (SR17)

1. **A format value is a FormatSource.** Each `$"…"` literal has a
   compiler-generated anonymous type that conforms to the Kernel protocol:

   ```buk
   export interface FormatSource
   {
       func WriteTo[W](self, change writer: W) fails W.Error requires W: TextWriter;
   }
   ```

   Its captures follow the ordinary relation rules: a format value borrows what
   its holes read, and cannot outlive them. Because it is a normal generic
   value, user functions accept it (`func Log[F](format: F) requires F:
   FormatSource`), sinks are generic, and nothing is erased or allocated.
2. **One verb per sink.** TextWriter keeps one required member,
   `Write(StringView)`. Kernel defaults add `Print[F](change self, format: F) fails Self.Error` and
   `PrintLine[F](change self, format: F) fails Self.Error` for
   `F: FormatSource` (beside STD-CORE-001's
   `WriteRune` and `WriteLine`). "Write writes, Print formats" holds for every
   sink. `Print` joins the charter's canonical verbs.
3. **One materializer.** `String.Format[F](format: F, in storage: Allocator):
   String fails AllocError` is the only owned route. There is no `ToString` and
   no eager concatenation.
4. **Static spec rules.** A hole is `{expression}` or `{expression:spec}`. The
   binder checks each spec by fixed rules, with no associated constants:
   - a hole reads its operand: a `View[T]` or `MutView[T]` of a Copy `T` is read
     to `T` by the existing implicit Copy read before the rules below apply
     (SR35), so `{count:>6}` works on a destructured view leaf;
   - no spec: the hole's type conforms to `DisplayFormat`;
   - `?`: the type conforms to `Debug`;
   - sign, `#`, `0`, precision and `x X b o e E`: the type is a numeric scalar
     (`e`, `E` and precision need a float; `x X b o` need an integer);
   - `iso`: the type conforms to the `IsoFormat` interface;
   - fill, alignment and width: any `DisplayFormat` type, padding counted in
     Unicode scalars.

   A type that interprets specs itself conforms to `FormatWith`, which replaces
   Foundation's `Formatter[T]`:

   ```buk
   export interface FormatWith
   {
       func FormatWith[W](self, spec: FormatSpec, change writer: W) fails W.Error requires W: TextWriter;
   }
   ```

5. **Radix wrappers.** `Hex(v)` and `Binary(v)` are replaced by the `x` and `b`
   specs (and `o`), amending T1 and T2.

## Scope

1. Lexer and parser for interpolated literals: segments, escaped braces
   `{{ }}`, embedded expressions, specs per the grammar owner.
2. The anonymous FormatSource type per literal: its layout (captured views and
   values), its relation facts, its `WriteTo` body as a sequence of `Write`,
   `Display`, `Debug` or `FormatWith` calls, and its projection when a format
   value crosses a package boundary as a generic argument.
3. Binder checks for every spec rule above, with located diagnostics naming
   the hole and its type.
4. The Kernel declarations: `FormatSource`, `FormatWith`, `FormatSpec`,
   `IsoFormat`, and the `Print`/`PrintLine` TextWriter defaults.
5. `String.Format` in Std.Memory.
6. The numeric policy treats literals inside holes as code (existing rule).

## Out of scope

- FormatWith conformances for every Std type, Debug breadth and the deletion
  of `Hex`/`Binary` call sites: STD-TEXT-001 M3.
- The `iso` conformances of temporal values: STD-DATA-001 M3.
- Runtime format strings; localization.

## Acceptance

1. Holes of every Kernel DisplayFormat type print as their `Display`.
2. Each spec rule rejects a mismatched type at compile time, naming the hole
   and the type; an unknown spec is rejected.
3. Brace escapes work.
4. `writer.Print($"…")` performs no allocation (CountingAllocator or the
   noalloc fact) and lowers to the same writes as hand-written `Write` calls
   (STR).
5. A user function generic over `F: FormatSource` accepts a format value, from
   source and source-free.
6. A format value cannot outlive a borrowed hole (COR fail case).
7. `String.Format` allocates once from its `in:` storage when the size is
   known, and fails `AllocError` without partial output.

## Tests

COR run cases with expected stdout; COR fail cases for every spec rule; SF
cases for a generic user sink; STR rows for zero allocation and write shape.

## Std use

STD-TEXT-001 M3 adds the breadth; Std.Testing failure text and every later Std
message use interpolation.

## Adoption list

Stand-ins for formatted output written before this slice (sequences of `Write`
calls standing in for one interpolation) are listed here by the slices that
write them, and STD-TEXT-001 M3 retires them in Std.

## Documents and ledgers to update

`std/formatting.md`, `std/foundation-api.md` (FormatSource, FormatWith,
Print, the removal of `Formatter[T]` and the `FormatExpr` design text),
`std/charter.md` (`Print` as a canonical verb), `language/syntax.md`,
`language/grammar.md`, `status/stdlib-capabilities.json`.

## Flagship use

bsum's report output moves to interpolation.
