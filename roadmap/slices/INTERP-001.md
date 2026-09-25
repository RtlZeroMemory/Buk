# INTERP-001: typed `$"…"` interpolation

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | TEXT-001 (landed; the `Format` sink protocol), CAPSULE-PRIVATE-DISPATCH-001 (landed; `String.Format` is a Std.Memory generic that formats through a private StringBuilder), FLOAT-001 for float specifiers |
| Unblocks | readable output, test messages, logging |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`$"count={count} ratio={ratio:.2}"` is a typed formatting expression, as
specified by `language/syntax.md` and `language/grammar.md`. It is not an owned
string and involves no runtime format parsing.

## Scope

- Lexer and parser for interpolated literals: segments, escaped braces
  `{{ }}`, embedded expressions, static specifiers (width, precision, alignment,
  radix) per the grammar owner.
- Binder: each hole requires `Format` (TEXT-001) and a supported specifier.
  Specifiers are validated statically.
- Lowering: an interpolation used as a sink argument (`output.Write($"…")`)
  lowers to a sequence of sink writes, with no allocation. `String.Format($"…",
  in: storage)` is the one owned materializer and names its storage
  ([formatting](../../std/formatting.md)); there is no `ToString` and no
  eager-concatenation route.
- The numeric policy treats literals inside holes as code (existing rule).

- Sink spelling: names never overload (SEM090), and `TextWriter` has exactly
  one member, `Write(StringView)` (TEXT-001). Writing a format expression
  therefore needs either a distinct name or a lowering of
  `writer.Write($"…")` into a sequence of `Write`/`Display` calls. Decide
  which in the design gate, and update `std/formatting.md` and
  `std/foundation-api.md` accordingly (the `FormatExpr` members there are
  design, not API).

## Out of scope

Runtime format strings; localization (globalization lane).

## Acceptance

- Holes of every Std `Format` type.
- An unknown specifier is rejected at compile time.
- A non-Format hole is rejected naming the type.
- Brace escapes work.
- Interpolation passed to a sink performs no allocation (verify with the noalloc
  fact or an allocation-counting test allocator).

## Tests

Corpus run cases with expected stdout; fail cases.

## Std use

Std messages that are assembled today by consecutive `Write` calls (for example
Rift-style reports and test failure text in Std.Testing) move to interpolation.

## Adoption list

Stand-ins for formatted output written before this slice (sequences of `Write`
calls standing in for one interpolation) are listed here by the slices that
write them.

## Documents and ledgers to update

`std/formatting.md`, `language/syntax.md` (the implemented note),
`status/stdlib-capabilities.json`.

## Flagship use

All flagship output uses interpolation.
