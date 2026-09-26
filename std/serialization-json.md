# Standard Library Serialization and JSON

This document owns the serialization data model, derive contract, JSON
streaming/owned layers, storage, and failure behavior.

The fixed model covers bool, signed/unsigned/float, string/bytes, Option,
sequences/maps, structs, enum/union variants. Serialize describes a value to a
Serializer sink; Deserializer/visitor constructs values. No intermediate DOM
or reflection is required.

    Json.Write(config, change writer, limits: limits);
    let text = Json.Serialize(config, limits: limits, in: arena);
    let config: Config = Json.Deserialize(input, limits: limits, in: arena);

These are the designed source family with an explicitly supplied JsonLimits
value. Write streams one value and returns Unit; Serialize materializes one
owned String; Deserialize constructs the requested semantic type. Write uses
no owned intermediate or mandatory DOM. A failed write may leave an emitted
prefix; atomic output and rollback are not implied. Short writes are handled
by the shared sink algorithms and cannot silently truncate successful output.

The serialization slice must admit complete generic/error signatures with
distinct encoding/decoding/limit and exact source/sink failure contracts before
these become executable API examples. No second naming family is reserved.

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

Serialization interfaces select ordinary default generators with
`@Meta.DerivedBy`; user alternatives declare `@Meta.Derives(Serialize)` or
`@Meta.Derives(Deserialize)`. Generators receive `Decl` plus typed options and
return declaration `Code`. There is no compiler-only JSON derive route.

```rust
export struct JsonOptions
{
    Rename: RenamePolicy = .None;
    UnknownFields: UnknownFieldPolicy = .Reject;
    Tag: UnionTagPolicy = .External;
    Defaults: DefaultFieldPolicy = .RequireExplicit;
}

@Meta.Derives(Serialize)
export func DeriveSerialize(target: Decl, options: JsonOptions = JsonOptions {}): Code;

@attribute(targets: [.Field])
export struct Field
{
    Rename: Option[StringView] = .None;
    Ignore: bool = false;
    UseDefault: bool = false;
}

@attribute(targets: [.Variant])
export struct Variant { Rename: Option[StringView] = .None; }

@derive(Serialize, Deserialize)
export struct User
{
    @Json.Field(Rename: .Some("user_name"))
    Name: String;
    @Json.Field(Ignore: true, UseDefault: true)
    InternalId: u64 = 0;
}
```

`Json.Field` and `Json.Variant` are ordinary nonrepeatable typed metadata.
Their wrong target, unknown/duplicate argument, wrong type or unstable value
rejects. An ignored deserialization field still needs an explicit valid default
or construction policy; omission cannot leave uninitialized state. Generators
use the public reflection/Code API and ordinary admission, produce no runtime
reflection and preserve source/sink failure and partial-construction cleanup.
[JSON-001](../roadmap/slices/JSON-001.md) delivers the handwritten runtime
protocol and independent oracle; [META-JSON-001](../roadmap/slices/META-JSON-001.md)
adds user-implementable derives in Era 2. These remain designed APIs until their
generic/error signatures and executed evidence land.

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
