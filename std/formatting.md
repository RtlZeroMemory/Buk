# Formatting

This document owns interpolation, typed formatter selection, direct sinks,
owned materialization, allocation/failure, and the locale boundary.

`$"user {user.Id} connected"` is a compiler-checked formatting expression,
not String and not stable ABI. It carries literal segments, typed placeholders,
format specs, and ordinary Look/Change/Take capture facts. It cannot escape borrowed
captures or cross await merely because it resembles text.

Static interpolation is parsed/type-checked at compile time. Every placeholder
resolves one typed formatter; invalid specifier, unsupported type,
width/precision mismatch, and missing formatter point to the placeholder.
There is no runtime parser, reflection, or stringly formatter dispatch.

Writer.Write and StringBuilder.Append stream a format expression directly
(the exact sink spelling for a format expression is still to be decided,
because `TextWriter` has a single `Write(StringView)` member and names never
overload). No
temporary String or formatting-owned allocation occurs. Sink failure remains
the writer error; builder growth uses captured storage. A formatter writes to
the supplied sink and cannot return an unrelated error.

```buk
writer.Write($"user {user.Id} connected");
builder.Append($"count = {count}");

let message = String.Format(
    $"user {user.Id} connected",
    in: arena,
);
```

String.Format is the one explicit owned materializer and names storage. Direct
writer/builder methods are canonical; there is no parallel Format.Write alias.
Machine formatting/parsing is deterministic and locale-independent. Width and
precision are machine-format concepts, never terminal display cells.

DisplayFormat and Debug are typed presentations to TextWriter. Formatter selection,
format pack, sink, allocation, capture backing, and sink error remain semantic
HIR/MIR facts until direct-sink lowering; interpolation is never lowered to
eager concatenation or String.Format unless materialization is requested.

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

The direct-sink core exists without interpolation:

- `TextWriter` (Std.Kernel) has exactly one member,
  `Write(change self, text: StringView) fails Self.Error`. `Output`,
  `ErrorOutput` and `StringBuilder` implement it; a builder's sink error is
  `AllocError` and its growth uses the storage captured at `Create`.
- `WriteRune(change writer, rune)` writes one scalar value as a single UTF-8
  write. There is no byte writer, because a lone byte can be invalid text.
- `DisplayFormat.Display[W](self, change writer: W)` is implemented for bool,
  StringView, Rune and every integer width (i8, i16, i32, i64, isize, u8,
  u16, u32, u64, usize). Integers are decimal, with a leading `-` only for
  negative values and no padding. The text is built by non-generic code in a
  fixed stack buffer owned by the thin generic `Display` member and written
  once.
- `Hex(value)` and `Binary(value)` accept any `T` with `u64: From[T]` (the
  unsigned widths) and display lowercase digits with no prefix, padding or
  sign. A signed value chooses its meaning explicitly first, for example
  `Hex(u32.Truncate(value))` for its bit pattern.
- `Output.WriteLine` and `ErrorOutput.WriteLine` append one line feed.

Formatting never allocates; only the sink's own error escapes. Owned `String`
does not yet implement `DisplayFormat` (write `text.AsView()`). The console
routes (`Write`, `WriteLine`) are usable inside a declared `noalloc` body, but
a generic writer call (`value.Display(change output)`, `WriteRune`) is not
yet: the concrete writer's `noalloc` fact does not reach the caller, and such a
body currently fails the build with an internal verifier error instead of a
diagnostic. Format expressions, format specs and `Debug` are not implemented.
