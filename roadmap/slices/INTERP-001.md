# INTERP-001: typed `$"…"` interpolation

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | TEXT-001 (landed; the `Format` sink protocol), CAPSULE-PRIVATE-DISPATCH-001 (landed; `String.Format` is a Std.Memory generic that formats through a private StringBuilder), FLOAT-001 for float specifiers |
| Unblocks | readable output, test messages, logging |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | implementation active; focused Windows evidence recorded; integration/review/S3 pending |

## Goal

`$"count={count} ratio={ratio:.2}"` is a typed formatting expression, as
specified by `language/syntax.md` and `language/grammar.md`. It is not an owned
string and involves no runtime format parsing.

## Scope

- Lexer and parser for interpolated literals: segments, escaped braces
  `{{ }}`, embedded expressions, static specifiers (width, precision, alignment,
  radix) per the grammar owner.
- Binder: each hole requires nominal `DisplayFormat` and a supported specifier.
  Specifiers are validated statically.
- Lowering: `output.WriteFormat($"…")` uses typed ordinary products and
  formatter dispatch to stream sink writes, with no formatting allocation. `String.Format($"…",
  in: storage)` is the one owned materializer and names its storage
  ([formatting](../../std/formatting.md)); there is no `ToString` and no
  eager-concatenation route.
- The numeric policy treats literals inside holes as code (existing rule).

- Sink spelling: names never overload (SEM090), and `TextWriter` has exactly
  one member, `Write(StringView)` (TEXT-001). Decision IB1 selects distinct
  `WriteFormat` and `AppendFormat` names; `std/formatting.md` and
  `std/foundation-api.md` describe the ordinary generic products and sinks.

## Out of scope

Runtime format strings; localization (globalization lane).

## Acceptance

- Holes of every admitted Std `DisplayFormat` type and nominal user conformers.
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

bsum and Weave assembled output use interpolation. Decision IB3 retains
Rift's existing direct noalloc report until GENERIC-EFFECT-001 supplies concrete
generic effect facts; its three native report tests remain unchanged. Literal
output and Std.Testing's existing Expect/ExpectEqual need no spelling migration.
