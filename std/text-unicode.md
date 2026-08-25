# Standard Library Text and Unicode

This document owns valid UTF-8 text, builders, Rune/Grapheme iteration,
ordinal/ASCII/Unicode algorithms, display separation, and Unicode data identity.
[Formatting](formatting.md) and [globalization](globalization.md) have separate
owners; [platform IO](platform-io.md) owns Path/OsString/C strings.

## Text domains and invariants

```text
ByteSpan / MutableByteSpan   arbitrary bytes
StringView                   borrowed valid UTF-8
String                       owned immutable valid UTF-8
StringBuilder                mutable valid-UTF-8 construction
ByteBuilder                  arbitrary byte construction
Rune                         one Unicode scalar
Grapheme                     borrowed extended grapheme view
```

Text exposes `ByteLength`, never `Length`. Rune count, grapheme count, and
display width are explicit O(n)/policy-bearing operations. String text has no
integer indexing; byte algorithms use `text.AsBytes()[index]`.

`StringView.FromBytes(bytes): StringView fails Utf8Error` validates one
complete range exactly once and projects `backing(bytes)`. It rejects invalid
leaders/continuations, overlong forms, surrogates, truncation, and values above
U+10FFFF. Later StringView operations trust valid UTF-8 and do not revalidate.

```buk
let text = StringView.FromBytes(bytes);
let trusted = unsafe "decoder already validated this complete byte range as UTF-8"
{
    StringView.FromUtf8Unchecked(bytes)
};
```

`SliceBytes(start,end)` uses a half-open byte range and fails TextBoundaryError
unless range and both scalar boundaries are valid. Proved boundaries erase
checks. No scalar/grapheme-index slicing syntax exists.

String is immutable. Safe StringBuilder append accepts valid text, Rune, or a
typed formatting expression, never arbitrary unvalidated bytes. A builder
captures growth storage; AsView borrows it and mutation/growth/Build/cleanup/
reset/rewind invalidate the view.

`Build(take self): String` consumes StringBuilder and transfers the same
buffer/storage identity: Direct, noalloc, no copy, cleanup disarmed, builder
unusable afterward. A live view blocks Build. ByteBuilder.Build transfers the
same way into immutable OwnedBytes, removing mutation authority without a copy.
Retaining the builder while snapshotting is explicit copying:

```buk
let snapshot = builder.AsView().ToOwned(in: persistent);
let text = builder.Build();
```

String.Clone copies owned text into independent storage. StringView.ToOwned
copies a borrow into a String. Neither is Build.

## Rune and Grapheme

Rune literals contain exactly one Unicode scalar; multi-scalar graphemes,
surrogates, and out-of-range values reject. Byte literals remain distinct and
there is no implicit Rune/integer conversion.

Runes and RuneIndices use the unified Iterator with `Error = Never` and Direct
execution. RuneIndices offsets are source byte offsets. Grapheme is a borrowed
noalloc view; Graphemes and GraphemeIndices are likewise Direct/infallible, with
item backing equal to source text. GraphemeIndices yields byte start/end plus
the Grapheme.

```buk
for rune in text.Runes() { Process(rune); }
for (offset, rune) in text.RuneIndices() { AddToken(offset, rune); }
for grapheme in text.Graphemes() { Render(grapheme); }
for (start, end, grapheme) in text.GraphemeIndices()
{
    editor.AddCluster(start, end, grapheme);
}
```

Empty text, combining sequences, emoji ZWJ, and regional indicators follow the
selected UnicodeDataIdentity. ASCII decoding is a table-free fast path; SIMD
may locate ASCII runs without changing iterator boundaries/order/backing.

## Comparison hierarchy

Ordinary String/StringView Eq, Hash, Ord, StartsWith, and Contains are permanent
ordinal UTF-8 byte operations. Byte-different canonically equivalent strings
are unequal; Hash uses the same bytes; ordering is lexicographic. They never
normalize, fold case, collate, consult locale, or accept a StringComparison
policy.

ASCII-defined protocols use pure/noalloc/SIMD-friendly `Ascii.*` algorithms:
EqualsIgnoreCase, CompareIgnoreCase, StartsWithIgnoreCase, and
ContainsIgnoreCase. They fold only ASCII `A-Z` to `a-z`; every other UTF-8 byte
is compared unchanged and ordinally. Protocols whose domain is strictly ASCII
validate that separately.

Locale-independent Unicode owns EqualsNormalized, Normalize,
EqualsCaseFolded, CompareCaseFolded, ContainsCaseFolded, CaseFold,
EqualsCaseless, and CanonicalCaseless. Normalization and folding remain distinct;
EqualsCaseless alone owns the Unicode-standard canonical caseless sequence.

One-off comparisons are noalloc streaming/multi-pass algorithms and may be
slower on adversarial combining sequences. Materialized Normalize, CaseFold,
and CanonicalCaseless name `in:` storage or write `into:` StringBuilder and may
fail allocation. Repeated persistent identity should use an explicitly
materialized semantic key such as UnicodeCaselessString or AsciiFoldedString,
whose ordinary Eq/Hash/Ord share its canonical bytes.
`Ascii.CanonicalIgnoreCase` materializes AsciiFoldedString by applying that
exact ASCII-only fold.

```buk
if actual == expected { UseMachineIdentity(); }
if Ascii.EqualsIgnoreCase(name, "content-type") { UseHeader(); }
if Unicode.EqualsCaseless(left, right) { UseCaselessMatch(); }
let key = Unicode.CanonicalCaseless(username, in: persistent);

let normalized = Unicode.Normalize(text, form: .NFC, in: arena);
Unicode.Normalize(text, form: .NFC, into: change builder);
```

String construction never normalizes. Ordinary parsing/formatting and machine
interpolation remain deterministic. No CurrentCulture, InvariantCulture,
thread culture, process locale, host user setting, or globalization package can
alter core behavior.

## Display and Unicode data

Display width is explicit terminal policy, distinct from byte/Rune/Grapheme
counts and linguistic collation:

```buk
let width = Display.Width(text, profile: terminal.WidthProfile());
```

The toolchain/Std ships one UnicodeDataIdentity containing Unicode version,
emoji version, input hashes, generator schema/executable, and result identity.
No permanent language rule fixes a version. `buk explain unicode` reports it.

Unicode tables are deterministic typed-meta dogfood over declared, hashed,
offline inputs. Generated data/source maps and receipts are inspectable; normal
compilation has no network access. Query dependencies observe exact tables so a
data update invalidates Unicode consumers, not unrelated compiler work.

SIMD may accelerate UTF-8 validation, ordinal comparison/search/hash, ASCII
classification, newline/JSON/identifier scanning, and Rune ASCII runs. ISA
availability never changes text, Unicode, comparison, or locale semantics.
