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

Writer.Write and StringBuilder.Append stream a format expression directly. No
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
