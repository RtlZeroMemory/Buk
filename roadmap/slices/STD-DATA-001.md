# STD-DATA-001: Sprint 7, serialization, JSON, civil time, randomness and testing breadth

| Field | Value |
| --- | --- |
| Lane | S, with lane L1 compiler owners coordinated (the `@bench` attribute and the `bukc test` flags of M5) and lane F (bsum) |
| Sprint | 7 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | STD-TEXT-001, STD-COLLECTIONS-001 and STD-PLATFORM-002, each landed in full (plan §5: Sprints 4, 5 and 6); STD-SYSTEM-001 transitively, for the Std.Time core of its M2. Readiness rows of plan §4: MODULE-ALIAS-001 (M2: `import Std.Json;` binds `Json`) and PLACE-LOAN-001 (M2's JSON writer value), both landed before STD-TEXT-001 M1. |
| Unblocks | STD-QUALIFY-001 (plan §5). Outside the program, META-JSON-001's JSON-001 prerequisite (Era 2). No async sprint waits for this sprint (plan §6). |
| Decisions | SR3, SR5, SR13, SR16, SR17, SR19, SR21, SR25, SR26, SR30, SR31, SR32, SR33, SR34; SB7, SB8, SB15; BF-G3; P3, P6; D5. Naming of `Json.Write`, `Json.Serialize` and `Json.Deserialize`: [serialization](../../std/serialization-json.md). |
| Profile | advanced-concurrency |
| Status | proposed |

## Goal

- Values serialize through one format-independent, pull-based data model
  (SR30). Std owns the conformances of its Kernel, Memory and Time values.
- JSON is a production validating reader and streaming writer with explicit
  limits, the `Json.*` entry points and an optional document. JSON-001 is
  absorbed in full: union tagging, defaults, short writes and truncation
  included.
- Std.Time gains the civil calendar and ISO 8601 text over the Time core.
- `Buk.Std.Random` gives seeded and entropy-seeded generators with unbiased
  sampling (SR5).
- Std.Testing gains its breadth (SR25): strategies and shrinking over Kernel,
  Memory and collection types, a first-difference `Expect.Equal`, and
  `Std.Testing.Host` with golden files and benchmarks. `Expect.Approx` comes
  from STD-TEXT-001 M4, which owns float values.

The toy `Std.Json` is deleted. Handwritten conformances are the interim until
META-JSON-001's derives (Era 2), with no API change.

## Entry criteria

- **Predecessors.** STD-TEXT-001, STD-COLLECTIONS-001 and STD-PLATFORM-002
  have landed every milestone. Through them this sprint uses:
  - float text and parsing (STD-TEXT-001 M4), `$"…"`, `FormatWith`, the `iso`
    spec rule and `IsoFormat` (STD-TEXT-001 M3 over INTERP-002, SR17), and
    `Utf8Writer` (`writer.AsText()`);
  - the collections, their `FromIterator` and Debug conformances, `Key` and
    `HashSeed` (STD-COLLECTIONS-001);
  - files, directories, environment and console (STD-PLATFORM-002 M3–M4);
  - the Time core: Instant, Duration, TimeError, the clocks and fakes
    (STD-SYSTEM-001 M2);
  - `Std.Sys.Entropy` (STD-MEMORY-001), `MultiplyWide` (STD-CORE-001), the
    sealed `Integer` and `IntegerRange[T]` (SEALED-INTERFACE-001, declared by
    STD-CORE-001 M3), `StaticText` (PANIC-REPORT-001), failure sets (E2 or
    ERROR-COMPOSE-001), `try` on `Rejected` (REJECTED-PROPAGATION-001), test
    points (TEST-POINTS-001) and STD-HARNESS-001's baselines and lanes.
- **Lanes.** Plan §4 phase S7 runs this sprint beside ASYNC-WORKERS-001
  (lane M). This sprint does not edit `lib/Std.Runtime` or
  `std/runtime-async.md`. Where both touch one file, the later lander rebases.
- **Entry probes.** Each runs on the base before production edits. A failing
  probe stops its milestone with the exact blocker recorded, and the owning
  readiness work is pulled forward (plan §13). No Std workaround is written.

| Probe | Milestone | Must hold on the base |
| --- | --- | --- |
| P1 | M1 | A generic tuple-head conformance declared by the interface owner, `conform[A, B] (A, B) to Serialize requires A: Serialize, B: Serialize`, is admitted, dispatches and projects source-free (F33; STD-CORE-001 M3's tuple Hash is the precedent) |
| P2 | M1 | A const-generic structural head, `conform[T, const N: usize] [T; N] to Serialize requires T: Serialize`, is admitted and dispatches source-free |
| P3 | M1 | An interface member with a static generic signature and a failure set over an associated type, `func Deserialize[D](change deserializer: D, in storage: Allocator): Self fails D.Error \| AllocError requires D: Deserializer;`, is admitted and dispatches through a capsule |
| P4 | M1 | `let names: [StaticText; 2] = ["X", "Y"];` admits, and `names.AsSpan()` passes as `Span[StaticText]` |
| P5 | M2 | The JSONTestSuite `test_parsing` files (MIT licence) are vendored under `tests/fixtures/json/JSONTestSuite/` with the upstream revision and licence recorded beside them |
| P6 | M3 | A local type that conforms to `IsoFormat` admits `{value:iso}`, and a type that does not is rejected at the placeholder |
| P7 | M4 | `u64.MultiplyWide`, the bound members of `IntegerRange[T]` and `Std.Sys.Entropy` work on both lanes; the entropy extern is a TEST-POINTS-001 seam |
| P8 | M5 | STD-CORE-001 M1's Arbitrary core: generation receives `in storage: Allocator`; seeds are recorded and replayed; shrinking works on the recorded choice sequence, or, if the core chose per-strategy shrinkers, no strategy member returns an `opaque` result from a bodyless interface slot (F33). The M5 pre-review reconciles the core's final shape with the table in M5 |
| P9 | M5 | String conforms to `FromIterator[Rune]` (STD-TEXT-001); if it does not, M5 adds that conformance in Std.Memory, the head owner |

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: the JSON reader and writer cursors (BO8).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO8 | Field-store loans (FIELD-STORE-LOAN-001) | BORROW-PRECISION-001 | A view-holding struct, iterator or cursor is built whole, never by storing a view into a field of a local holder. |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

### M1. Std.Serialization (SR30)

Owners: new `lib/Std.Serialization`; `std/serialization-json.md`;
`std/package-architecture.md`; `std/foundation-api.md`.

**Signature table** (module `Std.Serialization`):

```buk
export interface Serialize
{
    func Serialize[S](self, change serializer: S) fails S.Error
        requires S: Serializer;
}

export interface Serializer
{
    type Error;
    func WriteBool(change self, value: bool) fails Self.Error;
    func WriteI64(change self, value: i64) fails Self.Error;
    func WriteU64(change self, value: u64) fails Self.Error;
    func WriteF32(change self, value: f32) fails Self.Error;
    func WriteF64(change self, value: f64) fails Self.Error;
    func WriteText(change self, value: StringView) fails Self.Error;
    func WriteBytes(change self, value: Span[u8]) fails Self.Error;
    func WriteNone(change self) fails Self.Error;
    func WriteSome(change self) fails Self.Error;
    func WriteSequenceStart(change self, count: Option[usize]) fails Self.Error;
    func WriteMapStart(change self, count: Option[usize]) fails Self.Error;
    func WriteStructStart(change self, name: StaticText, fieldCount: usize) fails Self.Error;
    func WriteField(change self, name: StaticText) fails Self.Error;
    func WriteUnitVariant(change self, typeName: StaticText, variant: StaticText,
        index: u32) fails Self.Error;
    func WriteVariant(change self, typeName: StaticText, variant: StaticText,
        index: u32) fails Self.Error;
    func WriteEnd(change self) fails Self.Error;
    func Reject(change self, reason: StaticText): Self.Error;
}

export interface Deserialize
{
    func Deserialize[D](change deserializer: D, in storage: Allocator): Self
        fails D.Error | AllocError
        requires D: Deserializer;
}

export interface Deserializer
{
    type Error;
    func ReadBool(change self): bool fails Self.Error;
    func ReadI64(change self): i64 fails Self.Error;
    func ReadU64(change self): u64 fails Self.Error;
    func ReadF32(change self): f32 fails Self.Error;
    func ReadF64(change self): f64 fails Self.Error;
    func ReadTextView(change self): TextToken fails Self.Error;
    func ReadText[W](change self, change into: W) fails Self.Error | W.Error
        requires W: TextWriter;
    func ReadBytes[W](change self, change into: W) fails Self.Error | W.Error
        requires W: Writer;
    func ReadOption(change self): bool fails Self.Error;
    func ReadSequenceStart(change self): Option[usize] fails Self.Error;
    func NextElement(change self): bool fails Self.Error;
    func ReadMapStart(change self): Option[usize] fails Self.Error;
    func NextEntry(change self): bool fails Self.Error;
    func ReadStructStart(change self, name: StaticText) fails Self.Error;
    func NextField(change self, names: Span[StaticText]): FieldToken fails Self.Error;
    func ReadVariant(change self, typeName: StaticText, names: Span[StaticText]): VariantToken
        fails Self.Error;
    func ReadEnd(change self) fails Self.Error;
    func SkipValue(change self) fails Self.Error;
    func Reject(change self, rejection: Rejection): Self.Error;
}

export union TextToken { Borrowed(StringView), Escaped { MaximumBytes: usize } }
export union FieldToken { Field(usize), Unknown, End }
export union VariantToken { Unit(usize), Payload(usize) }

export union Rejection
{
    OutOfRange,
    UnknownField,
    DuplicateField,
    MissingField { Name: StaticText },
    UnknownVariant,
    InvalidLength { Expected: usize },
    DuplicateKey,
    TagNotFirst,
    InvalidValue { Expected: StaticText },
}

export enum DataKind { Bool, Integer, Float, Text, Bytes, Option, Sequence, Map, Struct, Variant }
```

`Writer` is Std.IO's byte sink and `TextWriter` is Kernel's text sink.
`ReadTextView`'s result borrows the deserializer by the default bodyless
reading (EL1); no fact is stated.

**Conformances** (declared in Std.Serialization, the interface owner):

| Type | Serialize | Deserialize | Data form |
| --- | --- | --- | --- |
| `bool` | yes | yes | Bool |
| `i8` … `i64`, `isize` | yes | yes | I64; a narrower target rejects `OutOfRange` |
| `u8` … `u64`, `usize` | yes | yes | U64; same rule |
| `f32`, `f64` | yes | yes | F32, F64 |
| `Rune` | yes | yes | Text of exactly one scalar, else `InvalidValue` |
| `Ordering` | yes | yes | unit variants `Less`, `Equal`, `Greater` |
| `StringView` | yes | no (sceptic 42) | Text |
| `Span[T]` | yes | no | Sequence |
| `Option[T]` | yes | yes | None, or Some then the value |
| `Result[T, E]` | yes | yes | payload variants `Ok`, `Err` |
| tuples of arity 2 to 4 | yes | yes | Sequence of that length, else `InvalidLength` |
| `[T; N]` | yes | when `T: Copy` | Sequence of N, else `InvalidLength` |
| `String` | yes | yes | Text |
| `OwnedBytes` | yes | yes | Bytes |
| `Box[T]` | yes | yes | the payload's form |
| `List`, `OwnedArray`, `Deque` | yes | yes | Sequence |
| `SmallList[T, N]` | yes | yes | Sequence of at most N; more rejects `InvalidLength { Expected: N }` (its `Add` fails `CapacityError`) |
| `HashSet`, `OrderedSet` | yes | yes | Sequence; a repeated element rejects `DuplicateKey` |
| `HashMap`, `OrderedMap` | yes | yes | Map; `K: Serialize`/`Deserialize` (API F9); a repeated key rejects `DuplicateKey` |
| `Instant`, `Duration` | no | no | only through the codecs below |
| `OsString`, `Path`, `Shared`, `Weak`, `Pool`, `PriorityQueue`, `BitSet` | no | no | no data form (SR30; identity or unspecified order) |

**Time core codecs** (module `Std.Serialization.Time`):

```buk
export struct UnixInstantCodec
{
    export func Write[S](value: Instant, change serializer: S) fails S.Error
        requires S: Serializer;
    export func Read[D](change deserializer: D): Instant fails D.Error
        requires D: Deserializer;
}
export struct DurationCodec
{
    export func Write[S](value: Duration, change serializer: S) fails S.Error
        requires S: Serializer;
    export func Read[D](change deserializer: D): Duration fails D.Error
        requires D: Deserializer;
}
```

**Design.**

1. **Package.** `Buk.Std.Serialization` is in the Memory tier, after Std.Time
   (SR5, SR30). It depends on Std.Kernel (implicit), Std.IO, Std.Memory and
   Std.Time. Modules:
   - `Std.Serialization`: the protocols, tokens, `Rejection` and `DataKind`;
   - `Std.Serialization.Kernel`, `Std.Serialization.Memory` and
     `Std.Serialization.Time`: the conformances and codecs, by owner of the
     serialized type;
   - `Std.Serialization.Arrays`: the one unsafe core module (item 6).
2. **The call grammar.** A Serialize body describes one value as one of:
   - a scalar call;
   - `WriteNone`, or `WriteSome` followed by one value;
   - `WriteSequenceStart`, the elements, `WriteEnd`;
   - `WriteMapStart`, then a key value and an entry value per entry,
     `WriteEnd`;
   - `WriteStructStart`, then `WriteField` and a value per field, `WriteEnd`;
   - `WriteUnitVariant`; or `WriteVariant`, one payload value, `WriteEnd`.

   A serializer may rely on this grammar. A call sequence outside it is a
   programming error in the conformance, and a serializer that tracks its
   state panics with a static reason (SR16). `Reject` is how a conformance
   reports a value it cannot represent; the serializer turns the static reason
   into its own error.
3. **The pull cursor.** The type drives the deserializer; there is no visitor
   and no double dispatch (SR30 amends serialization-json.md's "visitor").
   - Each `Read*` consumes one value or one structure marker. A token of
     another kind fails with the deserializer's type-mismatch error.
   - `ReadTextView` returns `Borrowed(view)` when the text needs no decoding,
     and consumes it. It returns `Escaped { MaximumBytes }` when decoding is
     needed and leaves the cursor on the text; the next call must be
     `ReadText` or `SkipValue`. `MaximumBytes` bounds the decoded length, so a
     caller reserves once.
   - `ReadOption` returns false after consuming an encoded None, and true when
     a value follows.
   - `NextElement`, `NextEntry` and `NextField` return false, or `End`, after
     consuming the end of their structure. After `NextEntry` returns true, the
     key is read, then the value.
   - `NextField` matches the next member name against `names` and returns its
     index. `Unknown` leaves the cursor on that member's value; the
     conformance calls `SkipValue` or rejects.
   - `ReadVariant` returns `Unit(index)`, or `Payload(index)`, after which the
     payload is read and `ReadEnd` closes the variant. An unknown variant name
     fails with the deserializer's own error.
   - `Reject` builds the deserializer's error for a rejection. Its position is
     the start of the most recently read token.
   - Calls out of order (`NextField` without `ReadStructStart`, `ReadEnd`
     without a payload variant) are programming errors and panic.
   - **Promise** (sceptic 42): owned results with no intermediate allocation.
     There is no promise that a deserialized value borrows its input; a
     generic deserializer cannot express that relation.
4. **Policies** ([serialization](../../std/serialization-json.md); JSON-001
   absorbed).
   - **Fields.** By default an unknown field rejects (`UnknownField`), a
     repeated field rejects (`DuplicateField`), a missing required field
     rejects (`MissingField { Name }`), and an absent Option field becomes
     None. A conformance may instead skip unknown fields (`SkipValue`) or give
     a field a declared default. Each choice is written in the conformance and
     stated in its doc comment.
   - **Renames** are explicit: the wire name is the `StaticText` the
     conformance writes and matches.
   - **Union tagging** is explicit per union, and nothing buffers:
     - External (the native form): `WriteUnitVariant`, or `WriteVariant`,
       payload, `WriteEnd`.
     - Adjacent: a struct whose first field is the tag text and whose second
       field is the payload.
     - Internal: a struct whose first field is the tag text, followed by the
       payload's fields.
     - Adjacent and internal reading require the tag before the payload.
       Otherwise the read rejects with `TagNotFirst`; buffering would need a
       document (sceptic 42).
     - Untagged unions are out of scope.
   - **Duplicates.** Duplicate rejection is the field policy of Deserialize
     only. A format's reader and document accept duplicate member names
     (SR30).
5. **Conformance rules.**
   - **Element types.** Container conformances leave `T`, `K` and `V`
     unbounded beyond Serialize or Deserialize, so they admit only
     obligation-free elements (BF-G3). A data-model value carries no semantic
     resource, and the default no-op Discharge is synthesized.
   - **Insertion** uses the terse form: `try values.Add(take item);` (SR31).
     Maps and sets use `Add`, whose duplicate outcome becomes
     `Reject(.DuplicateKey)`. Collect is not used, because its map builder has
     Set semantics.
   - **Count hints.** A hint from `ReadSequenceStart` or `ReadMapStart`
     reserves at most `CautiousReservationBytes` (1 MiB) of elements; growth
     covers the rest. A hostile count cannot force a large allocation.
   - **Integers** narrow through checked `TryFrom` and reject `OutOfRange` at
     the number. **Floats** are written as given. A format that cannot
     represent a non-finite value fails; JSON does.
   - **Text.** String reads `ReadTextView`. `Borrowed` becomes
     `view.ToOwned(in: storage)`; `Escaped { MaximumBytes }` becomes a
     StringBuilder reserved to `MaximumBytes` and filled by `ReadText`. Either
     path makes exactly one allocation.
   - **Option** (API H3). The model has both None and Some markers. A format
     that cannot tell `Some(None)` from `None` fails at write time and does
     not collapse the value silently; JSON does this, its documented limit.
   - **HashMap and HashSet** write in iteration order, which is not a
     contract (SR13). Deterministic output uses OrderedMap or sorts first.
6. **Fixed arrays.** `[T; N]` serializes for every `T: Serialize`. It
   deserializes for `T: Deserialize + Copy` in `Std.Serialization.Arrays`,
   the package's one module under `[unsafe] modules`. The core reads N
   elements into inline `[Uninit[T].Create(); N]` (SR9) and returns the array
   only after the N-th write. A failure needs no cleanup, because Copy
   elements own nothing. The invariant (slots `0..count` are written) is
   stated beside each unsafe block.
7. **Time core codecs.** Instant and Duration have two plausible data forms
   each, so they get no conformance; a conformance names a codec (temporal.md;
   serialization-json.md: temporal codecs are nominal and explicit;
   consistency #32).
   - `UnixInstantCodec`: struct `Instant` with fields `Seconds` (I64) and
     `Nanoseconds` (U64, below 10^9, else `InvalidValue`).
   - `DurationCodec`: struct `Duration` with the same two fields, nanoseconds
     normalized (temporal.md).
   - M3 adds `IsoInstantCodec`. Codecs are plain types with static members, so
     Era 2's field attribute can name one. A `Codec[T]` interface is left to
     META-JSON-001, which has the first generic consumer.
8. **Paved call site** (SR33). A handwritten conformance with the default
   field policy; the same text is the doc-test of `Deserialize`:

   ```buk
   conform Point to Deserialize
   {
       func Deserialize[D](change deserializer: D, in storage: Allocator): Point
           fails D.Error | AllocError
           requires D: Deserializer
       {
           let names: [StaticText; 2] = ["X", "Y"];
           var x: Option[i64] = .None;
           var y: Option[i64] = .None;
           try deserializer.ReadStructStart("Point");
           loop
           {
               match try deserializer.NextField(names.AsSpan())
               {
                   .Field(0) => {
                       if x.IsSome() { fail deserializer.Reject(.DuplicateField); }
                       x = .Some(try i64.Deserialize(change deserializer, in: storage));
                   },
                   .Field(_) => {
                       if y.IsSome() { fail deserializer.Reject(.DuplicateField); }
                       y = .Some(try i64.Deserialize(change deserializer, in: storage));
                   },
                   .Unknown => fail deserializer.Reject(.UnknownField),
                   .End => { break; },
               }
           }
           let xValue = match x
           {
               .Some(value) => value,
               .None => fail deserializer.Reject(.MissingField { Name: "X" }),
           };
           let yValue = match y
           {
               .Some(value) => value,
               .None => fail deserializer.Reject(.MissingField { Name: "Y" }),
           };
           return Point { X: xValue, Y: yValue };
       }
   }
   ```

   The Serialize side writes `WriteStructStart("Point", 2)`, then `WriteField`
   and the value for each field, then `WriteEnd`.

**Compiler work.** None planned. Probes P1–P4 cover what the conformances
need. A failure goes to lane G or L2 as a readiness row.

**Deletes.** No Std code (a new package). In `std/serialization-json.md`, the
"Deserializer/visitor constructs values" sentence is replaced (SR30).

**Migration.** None; the package is new. bsum's report types gain
conformances (Flagship use).

**Landable.** Yes. At the boundary Std.Serialization is the one owner of the
data model and of Std's conformances. No format exists yet; the conformances
are tested through the recording serializer and scripted deserializer of the
package's test overlay.

### M2. JSON

Owners: `lib/Std.Json` (rewritten), `tests/fixtures/json/`,
`std/serialization-json.md`, `tests/Buk.Tests/NativeStdTests.fs`.

**Signature table** (module `Std.Json`, used as `import Std.Json;` (MODULE-ALIAS-001)):

```buk
export func Write[T, W](
    value: T,
    change writer: W,
    limits: JsonLimits = JsonLimits.Standard,
    layout: JsonLayout = JsonLayout.Compact,
) fails JsonError | W.Error
    requires T: Serialize, W: TextWriter;

export func Serialize[T](
    value: T,
    limits: JsonLimits = JsonLimits.Standard,
    layout: JsonLayout = JsonLayout.Compact,
    in storage: Allocator,
): String fails JsonError | AllocError
    requires T: Serialize;

// Input takes any byte source (SR38): OwnedBytes, a ByteBuilder, a Span[u8].
export func Deserialize[T, B](
    input: B,
    limits: JsonLimits = JsonLimits.Standard,
    in storage: Allocator,
): T fails JsonError | AllocError
    requires T: Deserialize, B: SpanSource[u8];

export func Parse[B](
    input: B,
    limits: JsonLimits = JsonLimits.Standard,
    in storage: Allocator,
): JsonDocument fails JsonError | AllocError
    requires B: SpanSource[u8];

export struct JsonLimits
{
    MaximumInputBytes: usize = StandardInputBytes;
    MaximumDepth: u32 = StandardDepth;
    MaximumStringBytes: usize = StandardStringBytes;
    MaximumNameBytes: usize = StandardNameBytes;
    MaximumNumberBytes: usize = StandardNumberBytes;
    MaximumValues: usize = StandardValues;
    MaximumOutputBytes: usize = StandardOutputBytes;

    export const Standard: JsonLimits;              // JsonLimits {}, every field at its default
    export const Trusted: JsonLimits;               // the Trusted column of the limits table
}

export union JsonLayout { Compact, Indented(u8) }

export struct JsonError { Kind: JsonErrorKind; Index: usize; }
export union JsonErrorKind
{
    EndOfInput,
    InvalidCharacter,
    InvalidUtf8,
    InvalidEscape,
    LoneSurrogate,
    Limit(JsonLimit),
    TypeMismatch { Expected: DataKind, Found: JsonTokenKind },
    OutOfRange,
    KeyNotText,
    UnknownField,
    DuplicateField,
    MissingField { Name: StaticText },
    UnknownVariant,
    InvalidLength { Expected: usize },
    DuplicateKey,
    TagNotFirst,
    InvalidValue { Expected: StaticText },
    NonFiniteNumber,
    AmbiguousOption,
    Unrepresentable { Reason: StaticText },
}
export enum JsonLimit { Input, Depth, String, Name, Number, Values, Output }
export enum JsonTokenKind { Null, Bool, Number, String, Array, Object }

@move_only
export opaque JsonReader
{
    export func Create(input: Span[u8], limits: JsonLimits = JsonLimits.Standard): JsonReader
        fails JsonError;
    export func PeekKind(change self): JsonTokenKind fails JsonError;
    export func Finish(take self) fails JsonError;
}
export conform JsonReader to Deserializer;          // type Error = JsonError

@move_only
export opaque JsonWriter[W]
{
    export func Create(change writer: W, limits: JsonLimits = JsonLimits.Standard,
        layout: JsonLayout = JsonLayout.Compact): JsonWriter[W]
        requires W: TextWriter;
    export func Finish(take self) requires W: TextWriter;
}
export conform[W] JsonWriter[W] to Serializer requires W: TextWriter;
                                                    // type Error = JsonError | W.Error

export opaque JsonDocument
{
    export func Root(self): JsonValue;
}
export union JsonValue
{
    Null,
    Bool(bool),
    Number(StringView),
    String(StringView),
    Array(JsonArray),
    Object(JsonObject),
}
export opaque JsonArray
{
    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Iter(self): opaque Iterator[Item = JsonValue];
}
export opaque JsonObject
{
    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Get(self, name: StringView): Option[JsonValue];
    export func Iter(self): opaque Iterator[Item = JsonMember];
}
export view struct JsonMember { Name: StringView; Value: JsonValue; }

export conform JsonDocument to Serialize;
export conform JsonValue to Serialize;
```

JsonError and its kinds conform to Eq, Debug and DisplayFormat. The display
text names the kind and the byte index.

**Design.**

1. **Package.** `Buk.Std.Json` stays in the Memory tier. It depends on
   Std.Kernel, Std.Memory and Std.Serialization. Modules: `Std.Json` (entry
   points, limits, layout, errors), `Std.Json.Reader`, `Std.Json.Writer`,
   `Std.Json.Document`, and the internal cores `Std.Json.Scan` (SWAR scanning
   and the number grammar) and `Std.Json.Escape`. The reader works over spans
   only (sceptic 42); streaming over suspending readers is out of scope.
2. **Limits** (named policy values, never unbounded; serialization-json.md).

   | Field | Standard | Trusted | Checked by |
   | --- | --- | --- | --- |
   | `MaximumInputBytes` | 64 MiB | 1 GiB | `JsonReader.Create` |
   | `MaximumDepth` | 128 | 1,024 | reader and writer |
   | `MaximumStringBytes` (raw token) | 16 MiB | 1 GiB | reader |
   | `MaximumNameBytes` (raw member name) | 4 KiB | 64 KiB | reader |
   | `MaximumNumberBytes` | 1 KiB | 64 KiB | reader |
   | `MaximumValues` (every value in the document) | 4,194,304 | 2^30 | reader |
   | `MaximumOutputBytes` | 64 MiB | 1 GiB | writer |

   - Each value is a named constant (D5). The owner may retune the values at
     the pre-review; the table is the default.
   - serialization-json.md's "collection/member count" is enforced as the
     document's total value count. That count bounds every collection and
     member count without a counter per open level.
   - `MaximumDepth` above `DepthCapacity` (4,096, the inline bit stack) is a
     caller bug: `Create` panics.
   - A limit failure is `Limit(kind)`, with the index of the token that
     crossed it. Every writer error, a limit or another kind, carries the
     count of bytes already written as its index.
3. **Reader** (a validating pull parser).
   - **Structure.** One forward pass. An inline bit stack of `DepthCapacity`
     bits records array or object per open level, and a small state machine
     records what may come next. There is no recursion: `SkipValue` and
     `Json.Parse` handle any depth within the limit in constant native stack.
     Deserialize conformances do recurse, one frame per data level, which
     `MaximumDepth` bounds.
   - **Strings.** The end is found with SWAR on 8-byte words. The mask flags
     `"`, `\` and bytes below 0x20: the has-zero-byte test on `word ^
     broadcast('"')` and on `word ^ broadcast('\')`, or'd with the has-less
     test for 0x20. The lowest flagged byte is exact (technical review,
     confirmed). The tail of fewer than 8 bytes is a byte loop.
     - Escapes are validated on the scan: one of `" \ / b f n r t`, or `u`
       with four hex digits. A high surrogate must be followed by an escaped
       low surrogate.
     - An escaped lone surrogate fails `LoneSurrogate` at the escape. This is
       the one chosen behavior for those `i_` files (technical #36). Unicode
       is never replaced silently.
     - An unescaped byte below 0x20 fails `InvalidCharacter`.
     - The raw token is validated once with the Kernel UTF-8 core
       (`StringView.FromBytes`), which also yields its view. Invalid input
       fails `InvalidUtf8` at the first invalid byte. Skipped strings are
       validated too. Outside strings only grammar bytes are admitted, so
       the reader needs no whole-input pass and no unsafe code.
   - **Numbers** are validated against the RFC 8259 grammar
     `-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?` and kept as text.
     - `ReadI64` and `ReadU64` accept only the integer form. A fraction or
       exponent fails `TypeMismatch { Expected: .Integer, Found: .Number }`.
       The text is converted with the Kernel parser; a value outside the
       target fails `OutOfRange`.
     - `ReadF64` and `ReadF32` use the correctly rounded float parsers
       (STD-TEXT-001 M4, SR19). A result that rounds to infinity fails
       `OutOfRange`: JSON has no infinities, and the writer could not
       reproduce one.
   - **Literals** `true`, `false` and `null` compare exactly. Whitespace is
     space, tab, LF and CR. A byte-order mark is `InvalidCharacter` at index
     0, which is recorded for the `i_` files that start with one.
   - **The root** is any value (RFC 8259). `Finish` admits only trailing
     whitespace; anything else fails `InvalidCharacter` at its index.
   - **Truncated input** fails `EndOfInput` with the input length as the
     index.
   - **Key position.** After `NextEntry`, only `ReadTextView`, `ReadText` and
     `SkipValue` are admitted for the key; any other read fails `KeyNotText`.
   - **Member names.** `NextField` compares an unescaped name with each
     candidate (Kernel byte equality). An escaped name is compared by
     streaming decode against each candidate, with no buffer and no
     allocation.
   - **Allocation.** None. The reader borrows its input.
4. **Writer** (a streaming Serializer over a borrowed TextWriter, which
   replaces serialization-json.md's "state machine over `into:` storage";
   consistency #32).
   - It borrows its sink exclusively for its lifetime, as `Utf8Writer` does
     (SR17).
   - **Separators.** The same bit stack holds the open kinds; a flag for the
     current level says whether a separator is due. Map entries alternate key
     and value. A key must be `WriteText`; anything else fails `KeyNotText`
     (API F9).
   - **Escaping.** Strings escape `"`, `\` and bytes below 0x20. They use
     `\b \f \n \r \t` where they exist and `\u00XX` (lowercase hex)
     otherwise. DEL, `/` and non-ASCII scalars are written as they are. The
     run between escapes is found with the reader's SWAR mask: one core in
     `Std.Json.Scan`.
   - **Numbers.** Integers use Kernel Display. Floats use the shortest
     round-trip Display (FB5; STD-TEXT-001 M4), whose forms (`1e+16`,
     `1.5e-7`, `100`) are valid JSON. A non-finite value fails
     `NonFiniteNumber`.
   - **Option.** `WriteSome` sets a pending flag; a `WriteNone` while the flag
     is set fails `AmbiguousOption`. JSON writes None as `null` and Some as
     the bare value, so `Option[Option[T]]` cannot round-trip (API H3,
     documented limit).
   - **Variants.** A unit variant is `"Name"`. A payload variant is
     `{"Name":payload}`.
   - **Layout.** `Compact` writes no whitespace. `Indented(n)` writes a
     newline and n spaces per level before each element and member, `": "`
     after names, and `[]` or `{}` for empty structures. Output is
     byte-stable for a given value and layout.
   - **Reject** gives `Unrepresentable { Reason }`.
   - **Finish** panics when a structure is open or no value was written; the
     conformance is wrong. `Json.Write` calls it.
   - **Allocation.** None.
5. **Entry points.**
   - `Json.Write` creates a JsonWriter over the sink and serializes once. A
     sink error passes through unchanged as `W.Error`.
     - Byte sinks are reached through `writer.AsText()` (SR17), whose
       `WriteAll` loop handles short writes. A sink that accepts fewer bytes
       per call still receives the complete output.
     - A failed write may leave an emitted prefix. Output is not atomic, and
       success never hides a truncation (serialization-json.md).
   - `Json.Serialize` writes into a private StringBuilder and fails
     `JsonError | AllocError`.
   - `Json.Deserialize` creates a reader, calls `T.Deserialize`, then
     `Finish`.
   - `Json.Parse` builds the document iteratively.
6. **Document.**
   - `JsonDocument` is storage-only (SR18). It holds one flat node array and
     one text buffer. Each node stores its kind, its text range or child count,
     and the index of the node after its subtree.
   - Iteration and `Get` walk the array; skipping a subtree is constant time.
     Dropping a document never recurses.
   - The text buffer holds every decoded string and every number's text. It is
     reserved once from the input length; the node array grows geometrically.
   - Duplicate member names are kept in order (SR30). `Get(name)` returns the
     first; `Iter` yields all members.
   - The document is not the substrate of serialization.
   - `Serialize` writes the document back. Number text is written verbatim.
7. **Untrusted maps.** Deserializing untrusted JSON into a HashMap relies on
   per-map seeds (SR13). They defeat precomputed collision sets, not adaptive
   attackers who observe timing; `MaximumValues` bounds the total work. The
   doc comment of `Json.Deserialize` states this threat model (technical #15).
8. **SIMD.** A gap to SIMD parsers is expected and recorded, not a defect
   (technical #66). The scanning cores keep a shape that a SIMD
   specialization can replace.
9. **Unsafe.** None. If a recorded benchmark shows that checked word reads
   are slower than unchecked ones (SR10), `Std.Json.Scan` joins
   `[unsafe] modules` with the bound named beside each read.
10. **JSONTestSuite runner.** A native F# test, with its
    `development/test-affinity.json` rule, builds one Buk checker program and
    runs it over every vendored file. The checker parses through JsonReader
    and through `Json.Parse` and prints `accept` or the error kind. The test
    compares each outcome with `tests/fixtures/json/JSONTestSuite/expected.tsv`:
    `y_` must accept, `n_` must reject, and each `i_` line records the chosen
    outcome. Changing an `i_` outcome is a reviewed edit of that file.

**Compiler work.** None.

**Deletes.**
- `lib/Std.Json/src/json.buk`: `Document`, `IsBoolean`, `IsNull`,
  `BooleanText`, `BooleanObject`, `AppendName`, `HexDigit` and their eight
  constants (`DecimalDigitRadix` … `BooleanObjectOverheadBytes`).
- The json-tool case of `NativeStdTests` "Std Json and Testing compile and
  execute through public packages". The test is deleted whole if earlier
  sprints already removed its other cases.
- The `std.json` ledger blocker text.

**Migration.** Only the deleted F# case used the toy package. Rift writes its
two fixed documents as literal text, which needs no serializer and stays.

**Landable.** Yes. At the boundary Std.Json is the one JSON owner, and the
toy is gone.

### M3. Civil time and ISO 8601

Owners: `lib/Std.Time` (new modules `Std.Time.Civil`, internal
`Std.Time.Calendar` and `Std.Time.Iso`; the Instant declaration in the root
module), `lib/Std.Serialization` (temporal conformances), `std/temporal.md`,
`std/formatting.md`, `std/foundation-api.md`.

**Signature table** (module `Std.Time.Civil` unless noted):

```buk
export enum Month
{
    January, February, March, April, May, June,
    July, August, September, October, November, December,
    export func Number(self): u8;                          // January is 1
    export func FromNumber(value: u8): Option[Month];
}
export enum Weekday
{
    Monday, Tuesday, Wednesday, Thursday, Friday, Saturday, Sunday,
    export func Number(self): u8;                          // Monday is 1 (ISO)
}
export enum DateAdjustment { Reject, Clamp }

export opaque LocalDate
{
    export func Create(year: i32, month: u8, day: u8): LocalDate fails TimeError;
    export func ParseIso(text: StringView): LocalDate fails TimeParseError;
    export func Year(self): i32;
    export func Month(self): Month;
    export func Day(self): u8;
    export func DayOfYear(self): u16;
    export func Weekday(self): Weekday;
    export func Add(self, period: Period, adjustment: DateAdjustment): LocalDate fails TimeError;
    export func DaysSince(self, earlier: LocalDate): i64;
    export func AtTime(self, time: LocalTime): LocalDateTime;
    export func IsLeapYear(year: i32): bool;
    export func DaysInMonth(year: i32, month: Month): u8;
    export const Minimum: LocalDate;                       // -999999999-01-01
    export const Maximum: LocalDate;                       // +999999999-12-31
}
export opaque LocalTime
{
    export func Create(hour: u8, minute: u8, second: u8 = 0, nanosecond: u32 = 0): LocalTime
        fails TimeError;
    export func ParseIso(text: StringView): LocalTime fails TimeParseError;
    export func Hour(self): u8;
    export func Minute(self): u8;
    export func Second(self): u8;
    export func Nanosecond(self): u32;
    export const Midnight: LocalTime;
}
export opaque LocalDateTime
{
    export func Create(year: i32, month: u8, day: u8, hour: u8, minute: u8,
        second: u8 = 0, nanosecond: u32 = 0): LocalDateTime fails TimeError;
    export func ParseIso(text: StringView): LocalDateTime fails TimeParseError;
    export func Date(self): LocalDate;
    export func Time(self): LocalTime;
    export func Add(self, period: Period, adjustment: DateAdjustment): LocalDateTime
        fails TimeError;
    export func AtOffset(self, offset: Offset): OffsetDateTime;
}
export opaque Offset
{
    export func FromSeconds(seconds: i32): Offset fails TimeError;        // SR39: From* converts a representation
    export func ParseIso(text: StringView): Offset fails TimeParseError;
    export func TotalSeconds(self): i32;
    export const Utc: Offset;
}
export opaque OffsetDateTime
{
    export func FromInstant(instant: Instant, offset: Offset): OffsetDateTime fails TimeError;
    export func ParseIso(text: StringView): OffsetDateTime fails TimeParseError;
    export func Local(self): LocalDateTime;
    export func Offset(self): Offset;
    export func Instant(self): Instant;
}
export opaque Period
{
    export func Create(years: i64 = 0, months: i64 = 0, weeks: i64 = 0, days: i64 = 0,
        hours: i64 = 0, minutes: i64 = 0, seconds: i64 = 0, nanoseconds: i64 = 0): Period;
    export func Years(value: i64): Period;
    export func Months(value: i64): Period;
    export func Weeks(value: i64): Period;
    export func Days(value: i64): Period;
    export func Hours(value: i64): Period;
    export func Minutes(value: i64): Period;
    export func Seconds(value: i64): Period;
    export func Nanoseconds(value: i64): Period;
    export func Parts(self): PeriodParts;
}
export struct PeriodParts
{
    Years: i64; Months: i64; Weeks: i64; Days: i64;
    Hours: i64; Minutes: i64; Seconds: i64; Nanoseconds: i64;
}
export opaque Interval                                     // half-open [start, end)
{
    export func Create(start: Instant, end: Instant): Interval fails TimeError;
    export func ParseIso(text: StringView): Interval fails TimeParseError;
    export func Start(self): Instant;
    export func End(self): Instant;
    export func IsEmpty(self): bool;
    export func Contains(self, instant: Instant): bool;
    export func Overlaps(self, other: Interval): bool;
}

export struct TimeParseError { Kind: TimeParseErrorKind; Index: usize; }
export enum TimeParseErrorKind
{
    EndOfInput, InvalidCharacter, InvalidField, OutOfRange, UnsupportedLeapSecond,
}

// Root module Std.Time: the core's Instant declaration (STD-SYSTEM-001 M2) gains
export opaque Instant
{
    export func ParseIso(text: StringView): Instant fails TimeParseError;
}

// Std.Serialization.Time:
export struct IsoInstantCodec
{
    export func Write[S](value: Instant, change serializer: S) fails S.Error
        requires S: Serializer;
    export func Read[D](change deserializer: D): Instant fails D.Error
        requires D: Deserializer;
}
```

Conformances:
- LocalDate, LocalTime, LocalDateTime, Offset, OffsetDateTime, Interval and
  Instant: DisplayFormat, Debug, FormatWith and Kernel's `IsoFormat`
  (INTERP-002 declares both interfaces; a `{value:iso}` hole renders through
  `FormatWith`). Each writes the one canonical ISO text.
- Eq and Hash on every value. Ord on LocalDate, LocalTime, LocalDateTime and
  Offset. OffsetDateTime, Interval and Period have no Ord, and
  OffsetDateTime's Eq compares local fields plus offset (temporal.md). Month
  and Weekday derive Eq, Hash, Ord and Debug.
- Std.Serialization: LocalDate, LocalTime, LocalDateTime, Offset and
  OffsetDateTime are Text in ISO form; Period is struct `Period` with the
  eight PeriodParts fields, each optional with default 0; Month, Weekday and
  DateAdjustment are unit variants. Interval, like Instant, has no conformance;
  a conformance writes its two Instants through a codec.

TimeError is the core's `{ OutOfRange, InvalidComponent }` (STD-SYSTEM-001
M2). The civil types reuse both: an out-of-range field (month 13, February 30,
hour 24, an offset beyond ±18:00, a time component given to `LocalDate.Add`)
is `InvalidComponent`, and leaving the civil or Instant range is
`OutOfRange`. M3 adds the two civil cases the core lacks, before the
package's first stable release: `NonexistentDate` (a period lands on a day
that does not exist under `DateAdjustment.Reject`) and `ReversedInterval`.

**Design.**

1. **Range** (technical #21).
   - Civil values cover years −999,999,999 through 999,999,999 (`MinimumYear`
     and `MaximumYear`). The year fits Foundation's `year: i32`, and every
     LocalDateTime at every offset in ±18:00 is a representable Instant. So
     `AtOffset` and `OffsetDateTime.Instant` are total, as Foundation
     declares them.
   - An Instant (i64 seconds) can lie far outside the civil range.
     `OffsetDateTime.FromInstant` therefore fails `OutOfRange` there.
   - Instant's ISO text is still total: it uses the internal calendar core,
     which covers every Instant (year up to 12 digits).
   - A construction, addition or parse outside the civil range fails.
2. **Calendar core** (`Std.Time.Calendar`, internal, non-generic).
   - `DaysFromCivil(year: i64, month: u8, day: u8): i64` and
     `CivilFromDays(days: i64)` follow Neri–Schneider (Software: Practice
     and Experience, 2022; arXiv:2102.06959). The 64-bit variant is used,
     with the century step through `MultiplyWide`. Its validity interval,
     shifted to non-negative days, covers the whole Instant range and so the
     civil range.
   - Weekday is `(days + 3)` floor-modulo 7 from Monday. Day of year and
     leap years follow the proleptic Gregorian rule.
   - The cost is O(1) with no hardware divide in the O2 IR (STR).
3. **Representations.**
   - LocalDate stores days since 1970-01-01 (i64). LocalTime stores
     nanoseconds since midnight (u64). LocalDateTime pairs them. Offset
     stores seconds (i32, ±64,800). OffsetDateTime pairs a LocalDateTime and
     an Offset. Period stores its eight components.
   - Field accessors compute from the stored form.
   - Eq, Hash and Ord over the stored form equal the field laws temporal.md
     states.
4. **Calendar arithmetic** (temporal.md).
   - `Add` applies years, then months, then weeks and days, then hours,
     minutes, seconds and nanoseconds, with checked overflow.
   - `DateAdjustment` applies once, after the year and month step, when the
     day does not exist: `Reject` fails `NonexistentDate`; `Clamp` uses the
     month's last day.
   - `LocalDate.Add` with a nonzero time component fails
     `InvalidComponent`.
   - Period never converts to Duration.
   - **Interval** (temporal.md) is half-open. Equal endpoints make an empty
     interval, and reversed endpoints fail `ReversedInterval`. `Contains(t)`
     is `start ≤ t < end`. `Overlaps` is `a.start < b.end and b.start <
     a.end`, so adjacent intervals and empty intervals overlap nothing. Its
     ISO form is the ISO 8601 interval `start/end`, both Instants written as
     Instant text; a reversed pair parses to `InvalidField` at the second
     Instant.
5. **ISO 8601 grammar** (strict, no locale; RFC 3339 compatible apart from
   the expanded years):

   | Part | Form |
   | --- | --- |
   | year | `0000`–`9999` as four digits; above 9999, `+` and at least five digits with no leading zero; below 0, `-` and at least four digits (`-0000` is rejected) |
   | date | year `-` MM `-` DD |
   | time | hh `:` mm `:` ss, with an optional `.` and 1–9 digits |
   | offset | `Z`, or `+`/`-` hh `:` mm, with an optional `:` ss |
   | LocalDateTime | date `T` time |
   | OffsetDateTime | LocalDateTime then offset |
   | Instant | as OffsetDateTime, with any offset; written with `Z` |
   | Interval | Instant `/` Instant |

   - **Formatting** writes the fraction with the fewest digits that keep the
     value exact, and none when it is zero. It writes `Z` for a zero offset
     and adds `:ss` only when the offset has seconds.
   - **Rejected input:**
     - `t`, `z`, a space separator and `,` fractions are `InvalidCharacter`;
     - `24:00` and `-00:00` are `InvalidField` (`-00:00` means an unknown
       offset in RFC 3339, and Buk infers none);
     - seconds `60` are `UnsupportedLeapSecond`;
     - a month, day or offset out of range is `InvalidField` at the field;
     - a year outside the type's range is `OutOfRange` at the year:
       `LocalDate` uses the civil range, and `Instant.ParseIso` the Instant
       range, so every Instant's text parses back;
     - trailing text is `InvalidCharacter`.
   - **Format specs.** Display, Debug and `{value:iso}` write the same text,
     so `{date}` and `{date:iso}` agree. Fill, alignment and width work
     through the generic padding (SR17). Precision is not admitted on `iso`,
     because precision needs a numeric scalar (SR17).
   - **Allocation and errors.** Formatting writes once from a fixed stack
     buffer, and parsing reads the view; neither allocates.
     `TimeParseError { Kind, Index }` has the shared error shape (SR19).
     `OutOfRange` means what it means in `NumberParseError`. `EndOfInput` is
     the one end-of-input word (API E6; STD-TEXT-001 item 11), with the input
     length as Index, and `InvalidCharacter` names the first byte that cannot
     continue the grammar. JsonErrorKind uses the same three words.
   - **Period** has no ISO form in this sprint: ISO 8601 durations cannot
     carry a nanoseconds component whose sign differs from the seconds
     component, and Period's equality is per component.
6. **Temporal codecs** (consistency #32).
   - Each civil value has one data form fixed by its nominal type: ISO text,
     which infers no zone and keeps the supplied offset.
   - Period serializes its parts.
   - Instant serializes only through `UnixInstantCodec` (M1) or
     `IsoInstantCodec`, a choice the conformance writes.
   - Loaded zones do not exist in this sprint (Era 4).
   - Reading ISO text accepts `Borrowed` directly. `Escaped` is decoded into
     a stack buffer of `MaximumIsoTextBytes` (64); longer text rejects
     `InvalidValue`. Neither path allocates.
7. **Time zones** and TZDB are out of scope (Era 4).

**Compiler work.** None.

**Deletes.** Nothing in `lib/`. Foundation's temporal block is updated: civil
members, the year range, `PeriodParts`.

**Migration.** None in `lib/`; the civil types are new. The Instant
declaration gains `ParseIso` and its ISO conformances. The core's derived
Debug of Instant (STD-SYSTEM-001 M2) is replaced by the ISO text, and every
expected output that changes moves by a checked-in script in the same change
(plan §7).

**Landable.** Yes. At the boundary Std.Time owns every temporal value and its
ISO text, and Std.Serialization owns the temporal data forms.

### M4. Std.Random (SR5)

Owners: new `lib/Std.Random` (it depends on Kernel, Std.IO for `IoError`, and
Std.Sys for Entropy), `std/foundation-api.md`, `std/package-architecture.md`.

**Signature table** (module `Std.Random`):

```buk
export interface RandomSource
{
    func NextU64(change self): u64;

    func NextU32(change self): u32;
    func NextBool(change self): bool;
    func NextBelow(change self, bound: u64): u64;
    func NextInRange[R, T](change self, range: R): T requires R: IntegerRange[T];
    func NextF64(change self): f64;
    func NextF32(change self): f32;
    func Fill(change self, bytes: MutableSpan[u8]);
    func Shuffle[S, T](change self, change items: S) requires S: MutableSpanSource[T];
}

@move_only
export struct Xoshiro256
{
    export func FromSeed(seed: u64): Xoshiro256;
    export func FromEntropy(): Xoshiro256 fails IoError;
    export func Jump(change self);
    export func Fork(change self): Xoshiro256;
}
export conform Xoshiro256 to RandomSource;
```

Every member after `NextU64` has a default body in RandomSource
(IFACE-GENERIC-DEFAULT-001).

**Design.**

1. **Package.** `Buk.Std.Random` sits in the tier after Sys, beside Std.Time
   (SR5, plan §2). It depends on Std.Kernel and Std.Sys. It has no unsafe
   module.
2. **Xoshiro256** is xoshiro256** (Blackman and Vigna, 2018).
   - State is four u64 words. `NextU64` is the reference step.
   - **Seeding.** `FromSeed` expands one u64 into the four words with
     SplitMix64. SplitMix64's mixer is a bijection on distinct counter
     values, so at most one word is zero and the state is never all zero.
   - **Entropy.** `FromEntropy` fills 32 bytes from `Std.Sys.Entropy` and
     fails `IoError` with kind `Unavailable` when entropy is absent (SR21).
     An all-zero fill, probability 2^-256, is replaced by `FromSeed(0)`'s
     state. On Linux it may block at early boot until the kernel pool is
     ready, which differs from ProcessSeed's non-blocking contract (SR11), and
     the doc comment says so.
   - **Streams.** `Jump` advances the state by 2^128 steps with the reference
     jump polynomial. `Fork` returns a generator that continues the current
     sequence and moves `self` 2^128 steps ahead, so the two streams do not
     overlap within 2^128 draws. The type is MoveOnly, so a stream is never
     duplicated by accident.
   - It is not cryptographic. The doc comment says so and names
     `Std.Sys.Entropy` for secrets.
3. **Sampling** (default members, thin generic shells over u64 cores, SB15).
   - **Words.** `NextU32` takes the high 32 bits; `NextBool` the top bit.
   - **NextBelow** (technical #43) panics on a zero bound. Otherwise it uses
     Lemire's nearly divisionless method ("Fast Random Integer Generation in
     an Interval", ACM TOMACS 2019):
     1. `product = x.MultiplyWide(bound)`;
     2. if `product.Low < bound`, compute `threshold = (0 - bound) % bound`
        and redraw while `product.Low < threshold`;
     3. return `product.High`.

     The modulo runs only on the rejection path.
   - **NextInRange** maps the range through the bound members of the sealed
     `IntegerRange[T]` (STD-CORE-001 M3) into an offset space of u64. An empty
     range panics. A range that spans the whole of T draws its bits directly;
     every other range adds `NextBelow(count)` to its start with wrapping
     conversion.
   - **Floats.** `NextF64` is `(NextU64() >> 11)` times 2^-53, and `NextF32`
     is `(NextU64() >> 40)` times 2^-24. Both lie in [0, 1) at full
     resolution.
   - **Fill** writes little-endian words and takes the tail from one more
     word.
   - **Shuffle** is Fisher–Yates (Durstenfeld) from the end. It makes n − 1
     draws and swaps through the span's `Swap`. It reaches every owner that
     conforms to `MutableSpanSource[T]` (SR32), so `random.Shuffle(change
     list)` needs no `.AsMutableSpan()`.
4. **Algorithms once.** Std.Testing keeps its own internal SplitMix64
   (SR25). It sits in the Kernel tier and cannot depend on Std.Random. The
   two copies are about six lines each; the duplicate is recorded here as
   the accepted exception, since a Kernel export would put a generator in
   Kernel's public surface.

**Compiler work.** None.

**Deletes.** Local pseudo-random helpers in Std tests and `bench/std/` that
earlier sprints put on this sprint's adoption list.

**Migration.** Those helpers move to `Xoshiro256.FromSeed` with their recorded
seeds. Generated inputs change, so recorded expectations are regenerated in
the same change.

**Landable.** Yes. Std.Random is the one generator owner.

### M5. Testing breadth (SR25)

Owners: `lib/Std.Testing` (breadth module `Std.Testing.Generate`; `Expect`),
new `lib/Std.Testing.Host`, the `bukc test` driver and runner generator of
STD-CORE-001 M1, `src/Buk.Semantics/Binding/DeclarationContracts.fs`
(`functionAttributeProblems`, the function attribute vocabulary),
`std/testing.md`, `language/syntax.md` (F31).

**Signature table.**

```buk
// Std.Testing, module Std.Testing.Generate (Kernel tier), used as
// `import Std.Testing.Generate;`
export func Integers[T](): opaque Arbitrary[T] requires T: Integer;
export func IntegersIn[R, T](range: R): opaque Arbitrary[T] requires R: IntegerRange[T];
export func Booleans(): opaque Arbitrary[bool];
export func Runes(class: RuneClass = RuneClass.Any): opaque Arbitrary[Rune];
export func Floats64(class: FloatClass = FloatClass.Finite): opaque Arbitrary[f64];
export func Floats32(class: FloatClass = FloatClass.Finite): opaque Arbitrary[f32];
export func Options[G, T](inner: G): opaque Arbitrary[Option[T]]
    requires G: Arbitrary[T];
export func Pairs[GA, GB, A, B](first: GA, second: GB): opaque Arbitrary[(A, B)]
    requires GA: Arbitrary[A], GB: Arbitrary[B];
export func Triples[GA, GB, GC, A, B, C](first: GA, second: GB, third: GC):
    opaque Arbitrary[(A, B, C)]
    requires GA: Arbitrary[A], GB: Arbitrary[B], GC: Arbitrary[C];
export func Collection[C, G, T](element: G, counts: Range[usize] = DefaultCounts):
    opaque Arbitrary[C]
    requires G: Arbitrary[T], C: FromIterator[T];
export func Map[G, T, U](source: G, func mapping(take T): U): opaque Arbitrary[U]
    requires G: Arbitrary[T];
export enum RuneClass { Ascii, Any }
export enum FloatClass { Finite, Any }

// Std.Testing.Host, module Std.Testing.Host.Golden, used as Golden:
export struct GoldenNormalization { LineEndings: bool = true; PackageRoot: bool = false; }
export func Expect(name: StringView, actual: StringView,
    normalization: GoldenNormalization = GoldenNormalization {},
    in storage: Allocator) fails TestError | IoError | AllocError;

// Std.Testing.Host, module Std.Testing.Host.Bench:
@move_only
export opaque Bencher
{
    export func Measure[R, E](change self, func change body(): R fails E) fails E;
    export func Observe[T](value: T);
}
```

`Arbitrary[T]` is the core's strategy interface (STD-CORE-001 M1, renamed
from v1's `Generator`; API H6). Its members are the core's; this table adds
strategies only.

`@bench` admits `func Name(change bencher: Bencher) fails E`, optionally with
one `in storage: Allocator`, in a module under the manifest's `[test] root`.

**Design.**

1. **Where breadth lives.** Std.Testing is in the Kernel tier and cannot name
   Memory or collection types. Coherence lets only the interface owner or the
   head owner declare a conformance (language/generics-interfaces.md,
   package ownership), so no third package could add them. Breadth is
   therefore built over Kernel protocols those types already implement:
   - `Collection[C]` generates any `C: FromIterator[T]`: List (STD-COLLECT-001),
     Deque, HashSet, OrderedSet, PriorityQueue and BitSet, and HashMap and
     OrderedMap with `T = (K, V)` from `Pairs` (STD-COLLECTIONS-001 M4). A
     fixed-capacity owner such as SmallList is reached through `Map` over a
     bounded `Collection` of List.
   - String is `Collection` with `C = String` over `Runes()`, through
     `FromIterator[Rune]` (P9).
   - User types use `Map` over these strategies.

   No Std.Testing.Host change and no SR amendment is needed.
2. **Strategies and their edges.** Each strategy draws from the core's
   recorded choice sequence, so a seed replays the same values on both lanes.
   Each listed edge value appears within the strategy's first 256 draws for
   the fixed test seed.

   | Strategy | Domain | Edge values | Shrinks toward |
   | --- | --- | --- | --- |
   | `Integers[T]` | all of T | 0, 1, −1, the minimum and maximum, their neighbours, 2^k − 1, 2^k and 2^k + 1 at the type's boundaries | 0 |
   | `IntegersIn` | the range (empty panics) | both ends and their neighbours | the start |
   | `Booleans` | both | — | false |
   | `Runes` | ASCII, or every scalar | U+0000, U+007F, U+0080, U+07FF, U+0800, U+D7FF, U+E000, U+FFFD, U+FFFF, U+10000, U+10FFFF, U+0301, U+200D | the class's lowest scalar |
   | `Floats64`, `Floats32` | finite, or every value | ±0, ±1, the smallest subnormal, the smallest normal, the largest finite, epsilon; with `Any` also ±infinity and NaN | 0.0 |
   | `Options` | None or the inner value | None | None |
   | `Pairs`, `Triples` | the product | — | each component |
   | `Collection` | `counts` elements, then collected | the empty collection, and one element | fewer elements, then smaller elements |
   | `Map` | the image of the source | — | the source's minimum |

   Generated HashMaps use per-map seeds. Replay reproduces their contents,
   not their iteration order (SR13).
3. **Shrinking** runs in the core's driver over the choice sequence. It
   deletes blocks of draws and lowers individual draws, so composite
   strategies shrink without per-type code and without Clone. If P8 found
   per-strategy shrinkers, M5 writes them to the same "shrinks toward"
   column. A failure reports the seed, the replay command (`bukc test
   --filter <test> --seed <seed>`) and the minimal counterexample in Debug
   form.
4. **`Expect.Equal`** reports the first difference (API H6; no `Expect.Text`
   or `Expect.Bytes`).
   - On failure it compares the two Debug renderings (OD7) and reports the
     byte offset of the first difference with a bounded window of each
     rendering around it. This works for text and bytes and for every other
     Debug type.
   - Renderings are captured in windows of `DebugCaptureBytes` (8 KiB). When
     the first window matches, the comparison re-renders with the window
     advanced. A sink that has captured its window fails with a private stop
     error, so each pass ends early.
   - The cost is linear in the difference offset for ordinary values, and
     only the failure path pays it.
5. **`Expect.Approx`** is STD-TEXT-001 M4's (one owner; the rename table maps
   `Expect.FloatApprox` to it). This sprint's strategies use its rule:
   - It passes when `|expected − actual| ≤ tolerance × max(1, |expected|)`.
     One tolerance covers absolute closeness near zero and relative closeness
     elsewhere.
   - NaN never passes. An infinity passes only against the same infinity. A
     negative or NaN tolerance panics as a caller bug.
   - f32 values widen losslessly through `f64.From`.
6. **Golden files** (`Std.Testing.Host.Golden`).
   - The file is `<test root>/golden/<name>`. A name has ASCII letters,
     digits, `-`, `_`, `.` and `/` separators, never `..`; another name
     panics.
   - `bukc test` sets two environment variables in every runner process:
     `BUK_TEST_ROOT` (the absolute `[test] root`) and `BUK_TEST_GOLDEN`
     (`compare` or `update`). `Golden.Expect` reads them through
     `Environment.Get` (SR22). They are a documented contract between the
     driver and Std.Testing.Host; a test does not set them.
   - **Compare mode** reads the file as bytes (`Files.ReadAll`), normalizes
     both sides (CR LF to LF; the package root path to `<root>` with `/`
     separators), compares the bytes and fails `TestError` with the first
     difference (item 4). A golden file that is not UTF-8 simply differs, so
     Utf8Error is not in the failure set.
     A missing file fails `TestError` and names the update command.
     Ordinary runs never write.
   - **Update mode** writes `<name>.tmp`, then `Files.Rename`s it over the
     golden file, and only when the content differs.
   - `bukc test --update-golden` hashes every file under `<test root>/golden/`
     before and after the run, then lists each created or changed file
     (testing.md: "Update is an explicit command that lists every file").
7. **Benchmarks** (`Std.Testing.Host.Bench`).
   - **`@bench`** is a compiler-known structural attribute beside `@test`. It
     is discovered by the same mechanism until META-DISCOVERY-001.
     Misplacement and a wrong signature diagnose with dedicated IDs.
   - **Running.** Benchmarks run only under `bukc test --bench`, which runs
     no `@test`. The runner is built with the `o2` profile and contains each
     benchmark through the existing `test-containment` primitive (STD-CORE-001
     M1).
   - **Measure.** `Bencher.Measure` warms up for `WarmupNanoseconds` (100 ms).
     It then sizes the iterations per sample to about `SampleNanoseconds`
     (10 ms) and takes `SampleCount` (50) samples on `SystemMonotonicClock`.
     Every result passes to `Observe`.
   - **Observe** keeps a value alive against the optimizer through a new
     compiler-owned barrier: Kernel's trusted `Observe[T](value: View[T])`,
     lowered to an empty inline-assembly use of the whole value's memory, so
     neither SROA nor DSE removes the computation of any byte. It is in-sprint
     compiler work under SR2's rule, with an inventory entry and an STR test
     over a multi-field aggregate.
   - **Report.** The runner prints a table and, with `--json <path>`, writes
     `buk.bench-report.v1` through `Json.Write`: benchmark identity, samples,
     iterations per sample, minimum, median, p95, maximum and mean nanoseconds
     per iteration, warm-up, clock, build profile, target triple and compiler
     identity.
   - Benchmarks are MEAS only, never a gate (P6). "One timing is not a
     conclusion" (testing.md).
8. **Package.** `Buk.Std.Testing.Host` is in the last tier (plan §2). It
   depends on Std.Kernel, Std.Testing, Std.Memory, Std.Time, Std.Platform and
   Std.Json, and only test overlays may name it. STD-CORE-001's Std lint rule
   for Std.Testing covers it.
9. **Names.** No public name `Generator` exists in Std.Testing (API H6), and
   `Expect.Text`, `Expect.Bytes` and `Expect.FloatApprox` do not exist.

**Compiler work** (lane L1 coordinated):
- the `bench` entry in `DeclarationContracts.functionAttributeProblems`, with
  admission and signature checks beside `@test`'s;
- discovery and runner generation for `@bench` in STD-CORE-001 M1's runner
  generator;
- the driver flags `--bench`, `--update-golden` and `--json <path>` for
  benchmarks, and the golden environment and hashing of item 6;
- new F# driver tests, each with its `development/test-affinity.json` rule.

`test-containment` already exists (STD-CORE-001 M1) and is not introduced
here.

**Deletes.** Any `Generator` name, `Expect.Text` or `Expect.Bytes` left from
drafts. Std.Testing's own fixed-seed loops that the strategies replace.

**Migration.** Tests in `lib/` that build random inputs by hand move to the
strategies through the checked-in migration script of this milestone. Corpus
headers are not edited by hand.

**Landable.** Yes. Std.Testing is the one property, expectation and strategy
owner; Std.Testing.Host is the one golden and benchmark owner.

## Out of scope

- Serialization derives and metadata-based test discovery (META-JSON-001,
  META-DISCOVERY-001; Era 2), and a `Codec[T]` interface (META-JSON-001).
- Untagged unions, which need buffering; a JsonDocument field inside a typed
  value, which needs a self-describing peek in the generic protocol.
- Binary formats other than the data model; JSON Schema; JSON over
  suspending readers (the runtime's adapters later, through the same
  Iterator protocol).
- Time zones, TZDB and human date formatting (Era 4, Globalization); ISO
  8601 durations, week dates and ordinal dates.
- Cryptographic randomness beyond `Std.Sys.Entropy`; other generators.
- Fuzzing with coverage feedback.
- `Expect.Panics` and containment, which are STD-CORE-001 M1's.

## Acceptance

1. [M1] Every conformance in the M1 table round-trips through the recording
   serializer and scripted deserializer: integer boundaries of every width,
   floats bit for bit, nested containers, tuples, fixed arrays, `Option`
   (including `Option[Option[T]]`), `Result`, Box and every collection.
2. [M1] Narrowing rejects with `OutOfRange` at the number. A Rune text with
   zero or two scalars rejects with `InvalidValue`. A tuple or array of the
   wrong length rejects with `InvalidLength`.
3. [M1] Field policy: unknown, duplicate and missing fields reject with
   `UnknownField`, `DuplicateField` and `MissingField { Name }`. An absent
   Option field is None. A declared default applies. A skip-unknown
   conformance skips.
4. [M1] External, adjacent and internal tagging round-trip. A tag after the
   payload rejects with `TagNotFirst`. No conformance buffers.
5. [M1] A counted MustDrop fixture with a handwritten Deserialize is disposed
   exactly once on every failure edge, with failure injected at each read.
6. [M1] Instant and Duration have no Serialize or Deserialize conformance.
   `UnixInstantCodec` and `DurationCodec` round-trip the extreme values. OsString
   and Path have no conformance.
7. [M1] Probes P1–P4 pass and stay as regressions.
8. [M2] JSONTestSuite with `JsonLimits.Standard`, through JsonReader (with
   `SkipValue` over the whole document) and through `Json.Parse`:
   - every `y_` file parses;
   - every `n_` file rejects;
   - every `i_` file's outcome equals the checked-in outcome manifest;
   - no file is skipped (technical #36).
9. [M2] `Json.Parse` keeps duplicate member names in order. `Json.Deserialize`
   rejects a duplicate field with `DuplicateField`, and a duplicate map key
   with `DuplicateKey`, at the second name.
10. [M2] Each JsonLimits field rejects at its value plus one, with
    `Limit(kind)` and the index of the offending token. Nesting 10^6 deep
    rejects through JsonReader and `Json.Parse` on a thread with a 64 KiB
    stack. `MaximumDepth` above `DepthCapacity` panics at `Create`.
11. [M2] Every proper prefix of a `y_` document that ends before the root
    value's last byte rejects with `EndOfInput` at the prefix length.
12. [M2] Writer output for every fixture equals its expected bytes, compact
    and indented. It is accepted by the reader and is stable. Non-finite
    floats fail `NonFiniteNumber`, non-text keys `KeyNotText` and `Some(None)`
    `AmbiguousOption`.
13. [M2] A byte sink that accepts 1 to k bytes per call, reached through
    `AsText()`, receives output identical to an unrestricted sink. A sink
    that fails after n bytes makes `Json.Write` fail with that sink error
    unchanged, and the sink holds a prefix of the full output.
14. [M2] Every conformance that has both Serialize and Deserialize round-trips
    through `Json.Write` and `Json.Deserialize` with generated values
    (Serialize-only views, and `Some(None)`, which JSON rejects by design, are
    excluded). Finite floats round-trip bit
    for bit, integers at every boundary.
15. [M2] FailingAllocator at each allocation of `Json.Deserialize`,
    `Json.Serialize` and `Json.Parse` gives `AllocError`, a balanced
    CountingAllocator and no partial result.
16. [M2] Mutated documents never Panic, and every error index lies within
    the input.
17. [M2] The toy Std.Json is gone, and its stale-reference search is empty.
18. [M3] Days and civil fields round-trip over the EXH domain. The calendar
    core agrees with the reference algorithm. Values outside years
    −999,999,999 to 999,999,999 fail.
19. [M3] Every Instant, including the smallest and largest the core
    represents, formats as ISO and parses back to itself.
20. [M3] The ISO grammar matrix holds with exact kinds and indices.
    `23:59:60` fails `UnsupportedLeapSecond`; `-00:00` and `24:00` fail
    `InvalidField`.
21. [M3] `2024-02-29 + Period.Years(1)` fails `NonexistentDate` under `Reject` and
    gives `2025-02-28` under `Clamp`, and likewise for January 31 plus one
    month. The application order and the overflow at the range ends follow
    temporal.md. An Interval with equal endpoints is empty, reversed endpoints
    fail `ReversedInterval`, and adjacent intervals do not overlap.
22. [M3] `{value}`, `{value:iso}` and Debug write the same text for every civil
    type and Instant. `iso` on a type without `IsoFormat` is a compile error.
    ISO formatting and parsing allocate nothing.
23. [M3] Civil values serialize as ISO text and Period as its parts; Instant
    serializes through either codec. All round-trip through JSON.
24. [M4] Xoshiro256, the SplitMix64 expansion and `Jump` match the reference
    vectors, and `FromSeed` is identical on both lanes.
25. [M4] `NextBelow` is exact at the edge bounds and panics on zero.
    `NextInRange` covers inclusive, exclusive and full-width ranges and panics
    on an empty one. `NextF64` and `NextF32` lie in [0, 1) at 53- and 24-bit
    resolution.
26. [M4] `Shuffle` and `NextBelow` pass the uniformity tests on the recorded
    seeds.
27. [M4] `FromEntropy` works on both lanes. Entropy removed at its seam fails
    `IoError` with kind `Unavailable`.
28. [M5] Each strategy keeps its domain, shows its edge values and replays
    identically on both lanes from one seed. Shrinking reaches the documented
    minimum for seeded failing properties.
29. [M5] `Expect.Equal` reports the first difference for text, bytes and a
    value whose Debug text exceeds the capture window.
30. [M5] Golden comparisons never write without `--update-golden`. Update
    writes, and the runner lists every changed file. Normalization holds.
31. [M5] `@bench` functions run only under `--bench`, misuse diagnoses with
    its IDs, and the report validates against `buk.bench-report.v1`.
    `Observe` keeps a benched pure call in the O2 IR.
32. [all] Std.Serialization, Std.Json, Std.Time, Std.Random, Std.Testing and
    Std.Testing.Host pass their source-free fixtures (SF). Every export has a
    doc comment whose example runs as a doc-test.
33. [all] bsum lands its uses (Flagship use), each with golden coverage on
    both lanes.

## Test plan

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT | every M1 conformance through the recording serializer and scripted deserializer (Acc 1–2) | both |
| T2 | UNIT + FI | field and tag policies; counted MustDrop fixture with failure at each read (Acc 3–5) | both |
| T3 | COR check + COR fail | P1–P4 regressions; a TextToken view used after the next read is rejected | both |
| T4 | UNIT | the three codecs at extreme values (Acc 6) | both |
| T5 | EXH | JSONTestSuite `y_`, `n_` and `i_` through JsonReader and `Json.Parse` (Acc 8) | both |
| T6 | UNIT + STR | each limit at its value and plus one; 10^6 nesting on a 64 KiB stack (Acc 10) | both |
| T7 | EXH | the truncation matrix (Acc 11). S3 sample; the full sweep is a recorded qualification run | both |
| T8 | UNIT | writer expected-byte fixtures, escaping of 0x00–0x7F and sampled scalars, layouts, writer errors (Acc 12) | both |
| T9 | FI | short-write and failing sinks (Acc 13) | both |
| T10 | FI | FailingAllocator at every allocation index (Acc 15) | both |
| T11 | PROP | generated values through JSON; mutated documents (Acc 14, 16) | both |
| T12 | STR | one allocation per unescaped String field; zero allocations in JsonReader, JsonWriter and `Json.Write`; the string-scan word loop's O2 IR | both |
| T13 | EXH | days ↔ civil over ±10^6 days around the epoch and the first and last 10^5 days of the civil range; Instant extremes (Acc 18–19). S3 sample; the full sweep is a recorded qualification run | both |
| T14 | DIF + PROP | the calendar core against Hinnant's `days_from_civil` and `civil_from_days` ("chrono-Compatible Low-Level Date Algorithms") over random days of the Instant range | both |
| T15 | UNIT | the ISO grammar matrix per type (Acc 20) | both |
| T16 | UNIT | calendar arithmetic, Weekday on known dates, DaysSince, FromInstant at extreme offsets, the Interval rules (Acc 21) | both |
| T17 | UNIT + COR fail | format specs and `iso` rejection (Acc 22); temporal data forms through JSON (Acc 23) | both |
| T18 | STR | ISO formatting and parsing allocate nothing; no hardware divide in the calendar core's O2 IR | both |
| T19 | DIF | xoshiro256**, SplitMix64 and `Jump` against vendored reference vectors (Acc 24) | both |
| T20 | UNIT + ISO | `NextBelow` edge bounds with scripted sources; zero bound and empty range panic in a child process; float ranges (Acc 25) | both |
| T21 | EXH | Fisher–Yates permutation frequencies for n ≤ 5; `NextBelow` uniformity for small bounds (chi-square) (Acc 26). S3 sample; the full sweep is a recorded qualification run | both |
| T22 | NAT + FI | `FromEntropy` on both lanes; entropy removed at its TEST-POINTS-001 seam in a `runtime-test` build (Acc 27) | both |
| T23 | STR | `NextU64`'s O2 IR has no call and no allocation; `NextBelow`'s modulo is only on the rejection path | both |
| T24 | UNIT | strategy domains, edges and replay; shrinking minima (Acc 28) | both |
| T25 | UNIT | `Expect.Equal` first difference (Acc 29) | both |
| T26 | UNIT + NAT | golden compare, normalization, missing file, update and listing; golden hashes unchanged after ordinary runs (Acc 30) | both |
| T27 | UNIT + COR fail + STR | `@bench` admission, misuse and selection; report schema; `Observe` IR (Acc 31) | both |
| T28 | UNIT | F# driver tests for `--bench`, `--update-golden` and the bench report path | Windows |
| T29 | SF | every package of Acc 32 through `.bki` only, with hostile summaries rejected | both |
| T30 | COR | corpus cases under `tests/corpus/{run,fail,test}/std/{serialization,json,time,random,testing}/` for every language-visible contract above | both |
| T31 | COR + UNIT | bsum's uses and golden files (Flagship use) | both |
| T32 | UNIT | stale-reference search for every deleted name (Greenfield) | Windows |
| T33 | MEAS | JSON, Random and civil rows (Performance evidence) | Windows, Linux |

## Review surfaces

1. **Serialization model and JSON** (M1, M2). Spec alignment with SR30,
   serialization-json.md and JSON-001's acceptance. Ownership and failure
   edges of the protocols, partial construction, tagging and field policies,
   limits and denial-of-service resistance, error positions, and the
   no-buffering and no-borrowed-result promises. Strategic maintainability:
   the protocols' readiness for META-JSON-001 derives without API change, one
   scanning core, no unsafe. Test adequacy: JSONTestSuite, the truncation and
   limit matrices, short-write and allocation-failure rows, SF.
2. **Time and randomness** (M3, M4). Spec alignment with temporal.md, SR5,
   SR17 and SR19. The calendar core and its validity interval, the ISO
   grammar and its rejections, calendar arithmetic and adjustment, temporal
   codecs, xoshiro256** seeding and streams, Lemire, Fisher–Yates and float
   sampling. Strategic maintainability: the non-generic cores, the stated
   range, no Period ISO fiction. Test adequacy: EXH, DIF and vector rows,
   statistical rows, STR rows.
3. **Testing tools and evidence** (M5, plus the sprint's test plan). Spec
   alignment with SR25 and testing.md. Strategy breadth over Kernel protocols,
   shrinking, Expect changes, the golden contract and its environment
   variables, `@bench` compiler work, `Observe`, the report schema.
   Strategic maintainability: no new primitive, one discovery mechanism,
   tier placement. Test adequacy across every milestone: each export's
   behavioral, negative and boundary rows, MustDrop fixtures, FI and STR
   rows, the flagship goldens.

## Greenfield

- **Adds:** Std.Serialization; the production Std.Json; the civil calendar
  and ISO text in Std.Time; Std.Random; Std.Testing's strategies and
  `Expect.Approx`; Std.Testing.Host with Golden and Bench; the `@bench`
  attribute and driver flags.
- **Deletes:**
  - Std: the toy Std.Json symbols listed in M2; hand-written random helpers
    on this sprint's adoption list; any `Generator`, `Expect.Text` or
    `Expect.Bytes` name.
  - Tests: the json-tool case of `NativeStdTests` (M2).
  - Compiler: nothing; no compiler twin exists for these packages.
  - Documents: serialization-json.md's visitor sentence and its "state
    machine over `into:` storage" wording; testing.md's `Expect.FloatApprox`.
- **Stale references that must reach zero** (outside `roadmap/history/` and
  the decision log):
  - code: `BooleanObject`, `IsBoolean`, `BooleanText`, `Std.Json.{Document`,
    `ExpectEqual`, `Expect.Text`, `Expect.Bytes`, `interface Generator`;
  - documents: `Expect.FloatApprox`, `BeginSequence`, `BeginMap`,
    `BeginStruct`, `BeginVariant`, `Deserializer/visitor`, `LT05`,
    `JsonWriter[W: TextWriter]`.

## Identity and ledger delta

| Item | Change | Evidence |
| --- | --- | --- |
| Authenticated identities, trusted roles, primitive families | none added, none removed | — |
| `@test` discovery entry (STD-CORE-001 M1) | records `@bench` as its second attribute | T27 |
| `test-containment` | reused by `--bench`; unchanged | T27 |
| Packages | new: `Buk.Std.Serialization`, `Buk.Std.Random`, `Buk.Std.Testing.Host`; changed: `Buk.Std.Json`, `Buk.Std.Time`, `Buk.Std.Testing` | SF rows |
| Grants | the harness's `grants` issues the new graph's grants; bsum re-locks (`locks -Apply`) and is re-granted when its dependencies change | T31 |
| `[unsafe] modules` | `Std.Serialization.Arrays` (inline Uninit for Copy elements); `Std.Json.Scan` only after the SR10 benchmark of M2 item 9 | review |
| `std.serialization` | new row; `implemented` after M1 | T1–T4, T29 |
| `std.json` | `designed-implement-later` to `implemented` after M2; the blocker text is replaced | T5–T12, T29 |
| `std.temporal` (the row STD-SYSTEM-001 M2 splits from `std.temporal-globalization`) | `implementation-active` to `implemented` after M3, which completes it; zones, TZDB and globalization stay in `std.temporal-globalization` (Era 4) | T13–T18 |
| `std.random` | new row; `implemented` after M4 | T19–T23 |
| `std.testing` | gains the breadth, golden and bench evidence after M5; its state follows STD-CORE-001's row | T24–T28 |
| language test-attribute row (STD-CORE-001 M1) | records `@bench` | T27 |
| `status/compiler-architecture.json` | only if a new F# file is added for the driver | — |

Promotion to `validated` waits for STD-QUALIFY-001's parity and documentation
evidence. Every state change names its passing tests in the receipt's
`evidenceClaims`.

## Performance evidence

**STR gates** (deterministic, SR3):
- JSON: one allocation per unescaped String field; zero allocations in
  JsonReader, JsonWriter and `Json.Write`; `Json.Parse`'s allocation count
  pinned per fixture; the O2 IR of the string-scan loop
  (`Std.Json.Scan`, the word loop) loads one 8-byte word per iteration with no
  per-byte bounds check.
- Time: ISO formatting and parsing allocate nothing; the calendar core has no
  hardware divide at O2.
- Random: `NextU64` has no call and no allocation at O2; `NextBelow` divides
  only on its rejection path; `Shuffle` allocates nothing.

**MEAS rows** (recorded against STD-HARNESS-001's pinned baselines, never
gates; P6):

| Component | Workload | Baseline (plan §10) |
| --- | --- | --- |
| JSON | `Json.Parse` of twitter.json, canada.json and citm_catalog.json; typed `Json.Deserialize` of canada.json; `Json.Write` of each parsed document | `serde_json` (`Value` and typed) |
| Random | `NextU64`, `NextBelow` over small and large bounds, `Shuffle` of 10^6 elements | Rust `rand` (`SmallRng` is xoshiro256++) |
| Civil dates | 10^7 days ↔ civil conversions; ISO format and parse | none (plan §10) |

The rows run through STD-HARNESS-001's `bench` command over its pinned
`bench/` programs and corpora, with their sources and hashes recorded. The
coordinator records each run as a manual qualification run by committing its
`report.md` under `roadmap/assessments/meas/` (STD-HARNESS-001). The sprint
also records compile time (bsum warm and cold, Std cold) and suite time
through the same command.

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass.

## Flagship use

Each landing carries its bsum change (P3). The uses below are proposed to lane
F at the pre-review; lane F may substitute an equivalent real use.

| Milestone | bsum change |
| --- | --- |
| M1 | The report types (per-input row, total, `--count-by` group row) conform to Serialize. A bsum unit test checks the call sequence with a small recording serializer in bsum's test overlay. |
| M2 | `bsum --json` writes the same report as one JSON document through `Json.Write`: a `files` array, a `total` object and, with `--count-by`, a `groups` array in ascending key order (SR13). Wire names are the lowercase column headings, an explicit rename. A file name is written as its lossy display text, an explicit choice, since Path has no conformance (SR23, SR30). |
| M3 | A CSV or TSV column whose non-empty values all parse as ISO dates or date-times reports its earliest and latest values. OffsetDateTime values compare by Instant. |
| M4 | `bsum --sample=<n> [--seed=<u64>]` prints n data rows chosen uniformly by reservoir sampling (Vitter's Algorithm R through `NextBelow`). It is seeded from entropy unless `--seed` is given, and the tests always give a seed. |
| M5 | bsum's tests gain property tests for field splitting and summary merging, and golden files for its table and JSON output. The F# black-box test stays. |

`dogfood/bsum/README.md` documents the options. Each pain point that an owner
here closes is deleted with its migration.

## Adoption list

- **Created by this sprint:**
  - handwritten Serialize and Deserialize conformances in bsum and in test
    fixtures, including their `[StaticText; N]` field tables and handwritten
    tag policies; owner META-JSON-001, whose derives replace the production
    ones and keep Std's own conformances as oracles;
  - `@bench` discovery beside `@test`; owner META-DISCOVERY-001.
- **Removed by this sprint:** every entry that earlier sprints put on
  STD-DATA-001's list, in particular local pseudo-random helpers in Std tests
  and `bench/std/` inputs (M4), and fixed-text JSON writers in first-party
  code (M2). STD-QUALIFY-001's audit checks the list is empty.
- **Not stand-ins:** Rift's literal JSON text (fixed documents need no
  serializer); the Expect.Equal capture windows (an implementation, not a
  missing feature).

## Exit and stop conditions

- **Landable boundaries:** after each milestone. W4 applies per milestone (two
  final review rounds; twelve hours). A tripped milestone lands the finished
  milestones before it and splits its remainder into a follow-up spec.
- **Stops:**
  - A failing entry probe stops its milestone before production edits; the
    blocker goes to its owner.
  - An `n_` file that parses, or a `y_` file that rejects, stops M2. No test
    file is skipped.
  - If the pull cursor cannot express a union variant without allocation or
    buffering, M1 stops and records the protocol blocker before the model
    changes.
  - A calendar-core mismatch at either end of the range stops M3.
  - A reference-vector mismatch stops M4.
  - Session imports above 85% of the limit stop the sprint (plan §13).
  - After two similar failures, trace the facts and change the hypothesis
    (plan §7).
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- **Std owners:**
  - `std/serialization-json.md`: the pull model and SR30's amendment, the
    protocols, policies and call sequences, the codecs, JsonLimits fields and
    named values, JsonError, the writer wording, the document;
  - `std/temporal.md`: the civil range, the ISO grammar, the temporal data
    forms, no Period ISO;
  - `std/testing.md`: strategies, `Expect.Approx`, the first-difference report,
    the golden contract and environment variables, `@bench` and the report;
  - `std/formatting.md`: the `iso` conformers;
  - `std/foundation-api.md`: the Serialization, Json, civil Time, Random and
    Testing signatures;
  - `std/package-architecture.md`: Std.Serialization, Std.Random and
    Std.Testing.Host in the graph.
- **Language:** `language/syntax.md`, `bench` in the structural attribute
  vocabulary (F31).
- **Tooling:** `compiler/services-tooling.md` for the `bukc test` flags;
  `development/test-affinity.json` for the new F# tests.
- **Roadmap:** JSON-001's header line (absorbed; done at M2's landing);
  `roadmap/finishing-map.md` (JSON in Std breadth, delivered in Era 1);
  `dogfood/bsum/README.md` and `PAIN-POINTS.md`.
- **Status:** `status/stdlib-capabilities.json` as in the delta table;
  `status/language-capabilities.json` for `@bench`.
