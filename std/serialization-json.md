# Standard Library Serialization and JSON

This document owns the serialization data model, derive contract, JSON
streaming/owned layers, storage, and failure behavior.

The fixed model covers bool, signed/unsigned/float, string/bytes, Option,
sequences/maps, structs, enum/union variants. Serialize describes a value to a
Serializer sink; Deserializer/visitor constructs values. No intermediate DOM
or reflection is required.

    Json.Serialize(config, into: writer);
    let text = Json.SerializeToString(config, in: arena);
    let config = Json.Deserialize[Config](input, in: arena);

Sink/source determine effects/failure; constructed ownership determines
allocation. Base interfaces are Direct. Suspending streaming uses Runtime
adapters over the same Iterator protocol, not a second colored stream interface.

Derived contracts default to errors for unknown/duplicate fields and missing
required fields. Absent Option becomes None. Union tagging, renames, and
defaults are explicit. Opaque representation does not serialize
automatically. Derive uses no runtime reflection.

JsonReader is a borrowed cursor validating structure, escapes, UTF-8, numbers,
and depth without a DOM. Token views borrow input. JsonWriter owns a state
machine over into: storage; capacity failure is typed.

An optional owned JSON tree names in: and deterministic object-member order. It
is not generic serialization's substrate.

Numbers retain source text until requested conversion. Strings offer raw view,
decoded in:, and direct into:. Unicode is never normalized silently.

Errors distinguish syntax, UTF-8/escape, depth/size, schema, field policy,
unsupported type, capacity, allocation, and source/sink failure. Public
projection includes storage, effects, backing, execution, schema identity,
strictness, and conversions.

Every entry point accepts explicit `JsonLimits` covering depth, token/string/
number bytes, collection/member count, and total produced bytes. Defaults are
named policy values, never hidden unbounded behavior.

The JSON derive is an ordinary derive-compatible
`meta func Json(TypeView target, JsonOptions options): DeclSet` using public
typed generation. Rename/tag/unknown/default policies
are typed options; output is inspectable ordinary Buk with no runtime reflection.

```buk
export struct JsonOptions
{
    RenamePolicy Rename = .None;
    UnknownFieldPolicy UnknownFields = .Reject;
    UnionTagPolicy Tag = .External;
    DefaultFieldPolicy Defaults = .RequireExplicit;
}

export meta func Json(
    TypeView target,
    JsonOptions options = JsonOptions {},
): DeclSet;

@attribute(targets: [.Field])
export struct Field
{
    Option[StringView] Rename = .None;
    bool Ignore = false;
    bool UseDefault = false;
}

@attribute(targets: [.Variant])
export struct Variant
{
    Option[StringView] Rename = .None;
}

@derive(Json)
export struct User
{
    @Json.Field(Rename: .Some("user_name"))
    String Name;

    @Json.Field(Ignore: true)
    u64 InternalId;
}
```

`Json.Field` and `Json.Variant` are ordinary nonrepeatable typed metadata. The
derive reads them through the same public semantic-view API available to user
derives. Wrong targets, names, argument types, or unstable values reject;
attaching them emits no runtime reflection data.

String JSON is validated Unicode text. OsString/Path have no default JSON
fiction: callers select an explicit target-independent round-trip or named
lossy display policy. Windows WTF-8-compatible storage and POSIX native bytes
never enter String serialization implicitly.

Temporal codecs are nominal and explicit. Instant uses epoch seconds+nanos or
canonical UTC ISO; LocalDateTime carries no inferred zone; OffsetDateTime
preserves its supplied offset. Loaded TimeZone handles never serialize.
Durable ZonedDateTime schemas preserve Instant, TimeZoneId, resolved Offset,
and TimeZoneDatabaseIdentity for structural replay without reinterpretation.
Rule-membership validation additionally requires the exact matching TZDB or
authenticated schema evidence; identity metadata alone is not rule data.
Future civil intent instead stores LocalDateTime, TimeZoneId, and ZoneResolver.
There is no generic DateTime/timestamp inference.
