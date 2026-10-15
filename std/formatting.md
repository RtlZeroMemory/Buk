# Formatting

This document owns interpolation, typed formatter selection, direct sinks,
owned materialization, allocation/failure, and the locale boundary.

`$"user {user.Id} connected"` is a compiler-checked formatting expression,
not String and not stable ABI. It carries literal segments, typed placeholders,
format specs, and ordinary shared capture facts. It cannot escape borrowed
captures or cross await merely because it resembles text.

Static interpolation is parsed/type-checked at compile time. Every placeholder
resolves one typed formatter; invalid specifier, unsupported type,
width/precision mismatch, and missing formatter point to the placeholder.
There is no runtime parser, reflection, or stringly formatter dispatch.

`Output.WriteFormat`, `ErrorOutput.WriteFormat` and `StringBuilder.AppendFormat`
stream a format expression directly. `TextWriter` retains exactly one
`Write(StringView)` member; generic sinks consume a format expression through
`value.Display(change writer)`. No
temporary String or formatting-owned allocation occurs. Sink failure remains
the writer error; builder growth uses captured storage. A formatter writes to
the supplied sink and cannot return an unrelated error.

```buk
output.WriteFormat($"user {user.Id} connected");
builder.AppendFormat($"count = {count}");

let message = String.Format(
    $"user {user.Id} connected",
    in: arena,
);
```

String.Format is the one explicit owned materializer and names storage. Direct
writer/builder methods are canonical; there is no parallel Format.Write alias.
Machine formatting/parsing is deterministic and locale-independent. Width and
precision are machine-format concepts, never terminal display cells.

Debug is the developer-facing presentation. It writes `StringView` and
`String` in double quotes and `Rune` in single quotes; integers and bool write
their Display text. Debug text of a string or Rune, read back as a Buk
literal, yields the same value byte for byte; Debug makes no round-trip claim
for any other type. Escaping is deterministic and consults no Unicode data
tables, so each scalar has exactly one written form on every toolchain:

1. U+005C is always written `\\`.
2. In a string, U+0022 is written `\"` and U+0027 literally; in a Rune,
   U+0027 is written `\'` and U+0022 literally.
3. U+0000 is `\0`, U+0009 `\t`, U+000A `\n` and U+000D `\r`.
4. These scalars are written `\u{h}`, with `h` the scalar value in lowercase
   hexadecimal without leading zeros: the other C0 controls U+0001–U+0008,
   U+000B, U+000C and U+000E–U+001F; DEL U+007F; the C1 controls
   U+0080–U+009F; and the invisible and bidirectional format scalars U+00AD,
   U+061C, U+180E, U+200B–U+200F, U+2028–U+202E, U+2060–U+2064,
   U+2066–U+206F, U+FEFF and U+FFF9–U+FFFB.
5. Every other scalar is written literally.

DisplayFormat and Debug are typed presentations to TextWriter. Interpolation
uses the ordinary authenticated `FormatValue`, `FormatPair` and
`FormatSpecValue` generic products. Their fields preserve source types and
ordinary transitive backing. Default presentation uses the hole type's nominal
DisplayFormat conformance, including user conformances. Copy values are captured
by value; other values are captured as a readonly `View[T]` of their exact
source type. Computed values use ordinary tracked local materialization; a fresh
MustDrop value must first receive an explicit disposition such as `use`.
`take` and `change` markers are not interpolation capture syntax.

Every hole is evaluated exactly once, from left to right, before the first
writer call. A named source's shared loan starts when its hole is evaluated,
so a later hole cannot mutate or move it. Copies and stored aliases of the
format product retain its backing. A later hole failure writes nothing and
cleans earlier temporary owners. A sink failure may leave a written prefix,
stops subsequent displays and still cleans all temporary owners. Neither
interpolation nor passing it to a writer promotes the backing lifetime.

Static presentation uses `<`, `>` or `^` followed by a decimal minimum width.
Width counts Unicode scalar values, including the sign, rather than UTF-8
bytes or terminal cells. Padding consists of spaces; odd center padding puts
the extra space after the text. Bool, Rune, StringView, every integer width and
both float widths admit width. Unsigned integers admit `x` and `b` for lowercase
hexadecimal and binary digits without prefixes. Signed integers require an
explicit unsigned conversion for those presentations.

Floats admit `.N` or `.Nf` for N fractional digits, `.Ne` for N fractional
digits in scientific notation, and `.Ng` for N significant digits. Bare `f`,
`e` and `g` use precision six; `g` precision zero means one significant digit.
Precision is at most 324. Rounding is nearest-even. `f` and `e` retain requested
trailing zeroes; `g` removes them. Default float Display is the shortest decimal
that round-trips to the same width. Its notation is plain when the decimal
exponent is at least -4 and below 16 (so `100.0` writes `100` and `1e16` writes
`1e+16`), otherwise scientific with an explicit exponent sign and no exponent
padding. `g` follows C `%g` (decision FB5): with P significant digits (default
6, zero meaning 1), the value is scientific when the exponent of the value
rounded to P digits is below -4 or at least P, and plain otherwise; trailing
zeros are removed in both forms. Zero signs are preserved, including
`-0`; non-finite texts are `nan`, `inf` and `-inf`. These are ordinary Buk
formatting routines with fixed caller-owned stack buffers, without a runtime
format parser or host-library text conversion.

Direct `StaticFormatValue.Render` and public `FormatSpecValue` construction use
the same rendering owners and reject every configuration their carrier does
not apply. Alignment is 0 (left), 1 (right) or 2 (center). Unsigned integers
take radix 2, 10 or 16, checked before building trusted UTF-8, with style 0 and
precision 0. Floats take radix 10, styles 0 (shortest), 1 (fixed),
2 (scientific) and 3 (general), and precision at most 324. Signed integers,
`bool`, `Rune` and `StringView` take only style 0, precision 0 and radix 10.
Any other value panics. General precision zero is normalized to one in the
renderer, including direct calls. The interpolation binder encodes static
specifiers with exactly these field values.

Synchronous logging may consume a borrowed format pack before return. Queued or
async logging requires an owned record or explicit String.Format result:

```buk
logger.Write(.Info, $"accepted connection {peer}");
let queued = String.Format($"accepted connection {peer}", in: logQueue);
await logger.Enqueue(take queued);
```

Human-language formatting/parsing belongs to explicit Globalization APIs with
a Locale. A dynamic runtime format-string feature, if ever justified, is a
separately named fallible API and does not change interpolation.

Temporal machine formatting admits compiler-checked `iso` on the matching
nominal temporal types and streams directly to the sink. It is deterministic,
locale-free, and never consults a clock or zone provider. General custom
temporal patterns and runtime pattern parsing are absent from Foundation.

## Implemented subset

The direct-sink core and static interpolation use the same sink protocol:

- `TextWriter` (Std.Kernel) has exactly one member,
  `Write(change self, text: StringView) fails Self.Error`. `Output`,
  `ErrorOutput` and `StringBuilder` implement it; a builder's sink error is
  `AllocError` and its growth uses the storage captured at `Create`.
- `WriteRune(change writer, rune)` writes one scalar value as a single UTF-8
  write. There is no byte writer, because a lone byte can be invalid text.
- `DisplayFormat.Display[W](self, change writer: W)` is implemented for bool,
  StringView, Rune, owned `String` (Std.Memory: a thin shell that writes
  `self.AsView()`) and every integer width (i8, i16, i32, i64, isize, u8,
  u16, u32, u64, usize), f32 and f64. Integers are decimal, with a leading `-` only for
  negative values and no padding. The text is built by non-generic code in a
  fixed stack buffer owned by the thin generic `Display` member and written
  once.
- `Hex(value)` and `Binary(value)` accept any `T` with `u64: From[T]` (the
  unsigned widths) and display lowercase digits with no prefix, padding or
  sign. A signed value chooses its meaning explicitly first, for example
  `Hex(u32.Truncate(value))` for its bit pattern.
- `Output.WriteLine` and `ErrorOutput.WriteLine` append one line feed.

Formatting itself allocates no backing; a sink may allocate, and only its own
error escapes. `String.Format[T]` creates an owned String with the named or
captured allocator and fails with AllocError. The console routes (`Write`,
`WriteLine`) are usable inside a declared `noalloc` body. Generic writer calls
currently use the interface slot's effect contract: TextWriter permits an
allocating sink, so the concrete writer's `noalloc` fact does not propagate
through `Display` or `WriteFormat` to a caller ceiling; SEM309 diagnoses such a
ceiling. Concrete generic effect inference and Rift's retained direct noalloc
report adoption belong to GENERIC-EFFECT-001. Allocation-counting execution
establishes the exercised built-in formatting and cleanup routes; arbitrary
sinks and user formatters retain their own allocation contracts. `Debug`
remains design.
