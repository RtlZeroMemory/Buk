# Globalization

This document owns explicit locale-aware human linguistic behavior. It is an
optional independently versioned first-party package publishing the
`Std.Globalization` module; Kernel/String do not depend on it.

Locale is immutable explicit data. Locale.Parse is deterministic and never
reads host defaults. There is no CurrentCulture, ThreadCulture, ProcessLocale,
or InvariantCulture. Ordinary String comparison, hashing, sorting, parsing,
formatting, and interpolation cannot be changed by globalization state.

Collation uses an explicit Collator configured with Locale,
CollationStrength (Primary, Secondary, Tertiary, Identical), and only precisely
modeled options such as numeric ordering, punctuation, or normalization policy.
It materializes configuration in named storage; Compare is pure/noalloc after
creation and deterministic for its globalization data identity. Its backing is
automatic StorageReclaim, not a semantic MustDrop obligation.

```buk
let collator = Collator.Create(
    locale: Locale.Parse("sv-SE"),
    strength: .Tertiary,
    in: arena,
);
names.SortBy(|left, right| collator.Compare(left, right));
```

Locale casing differs from Unicode case folding:

```buk
let upper = Globalization.ToUpper(
    text,
    locale: Locale.Parse("tr-TR"),
    in: arena,
);
```

Machine formatting and Decimal.Parse use fixed Buk syntax. Human presentation
and parsing name locale explicitly:

```buk
Globalization.Format(amount, locale: french, into: change writer);
let amount = Globalization.ParseDecimal(input, locale: french);
```

Temporal human presentation also requires a resolved value and explicit
locale:

```buk
Globalization.FormatDateTime(
    zoned,
    locale: Locale.Parse("de-AT"),
    style: .Long,
    into: change writer,
);
```

It formats ZonedDateTime's stored Instant/zone/offset/TZDB resolution and never
re-resolves through current data or consults a host zone.

Linguistic search may use Collator explicitly; ordinary String methods never
take a comparison enum. A generic Comparator[T] is acceptable for algorithms,
but persistent alternate String identity normally belongs in a canonical key
type rather than hidden HashMap comparer state.

GlobalizationDataIdentity records locale/collation versions, tailoring/input
hashes, generator schema/result, and the UnicodeDataIdentity it consumes.
Generation is declared/offline/deterministic and changes are explicit package
identity. Temporal presentation additionally records the consumed
TimeZoneDatabaseIdentity. Display width remains a separate terminal-profile
policy.
