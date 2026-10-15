# STD-TEXT-001: Sprint 4, text and number text

| Field | Value |
| --- | --- |
| Lane | S (compiler owners coordinated with lanes L2 and C as named) |
| Sprint | 4 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | STD-MEMORY-001 (hard predecessor of the whole sprint, plan §5); readiness rows [PLACE-LOAN-001](PLACE-LOAN-001.md) before M1 (or M1 lands at its fallback boundary), [OWNER-INDEX-001](OWNER-INDEX-001.md) before M1 (it lands in S1), [INTERP-002](INTERP-002.md) before M3 (FLOAT-001 and INTERP-001 landed in ERA1), and [CONST-TABLE-001](CONST-TABLE-001.md), through STD-CORE-001 M4, for M2 and M4 (plan §4) |
| Unblocks | STD-PLATFORM-002 (with STD-SYSTEM-001); STD-DATA-001 (with STD-COLLECTIONS-001 and STD-PLATFORM-002); STD-QUALIFY-001 (plan §5). No async sprint takes anything from this sprint (plan §6). |
| Decisions | SR3, SR5, SR7, SR10, SR17, SR18, SR19, SR21, SR25, SR26, SR31, SR32, SR33, SR34; SB1, SB2, SB5, SB7, SB8, SB14, SB15; T1–T4 (SR17 amends T1, T2 and T3); OD7; D4; D5; IT4; P3; P6 |
| Profile | advanced-concurrency |
| Status | proposed |

This sprint absorbs STRING-001, UNICODE-001, BYTES-001 and the float half of
PARSE-001 (plan §11). Their acceptance rows are inputs to the acceptance below
(mapped there) and are never lowered.

It does not depend on STD-SYSTEM-001. The temporal `iso` conformances belong to
STD-DATA-001 M3 and the random floats to STD-DATA-001 M4.

## Goal

Text and number text are final, fast and honest about allocation.
- **One sink vocabulary** (SR17). `Write` writes and `Print` formats, on every
  sink. String reaches every StringView algorithm through `TextSource` (SR32).
  The byte cursors and the Std.IO protocols are final, and any byte writer
  prints through `writer.AsText()`.
- **`Buk.Std.Unicode`** owns versioned Unicode data and every algorithm that
  needs it (SR7).
- **Formatting breadth.** Every Kernel and Memory type formats through `$"…"`
  with statically checked specs, padding counted in Unicode scalars, and Debug.
- **Float text** (SR19). `f32` and `f64` print the shortest round trip or exact
  digits, and parse correctly rounded.

## Entry criteria

### Predecessors and readiness rows

| Gate | Needed by | What this sprint uses |
| --- | --- | --- |
| STD-MEMORY-001 (landed) | M1 | The Buk `List` with `AddSpan` (one memcpy) under String, StringBuilder, ByteBuilder and OwnedBytes (its List milestone, plan §5). `CountingAllocator`, `FailingAllocator` and the leak-check build (SR12). `IoError`, `IoErrorKind` and `NativeErrorCode` in Std.IO (SR21). REJECTED-PROPAGATION-001 (SR31). |
| STD-CORE-001 (landed before STD-MEMORY-001) | M1 | `TextSource`, `SpanSource[T]` and `MutableSpanSource[T]` with their forwarding defaults (SR32). The `TextWriter` defaults `WriteRune` and `WriteLine`. `StringView.FromBytes` with `Utf8Error`; `IsRuneBoundary`, `RuneCount` and `Find`. The sealed `Integer`. `Key`, `OrderedKey` and `Hasher`. The integer text core and `NumberParseError`. Std.Testing with `Expect`, Arbitrary and `bukc test` overlays (SR25). Std lint with the generated-file freshness rule (STD-LINT-001). The `Clone` and `ToOwned` protocols, which M3 moves into the `Std.Kernel` root. |
| FLOAT-001 (landed in ERA1) | M3 (static checks over float operands), M4 | `f32`, `f64`, literals, arithmetic, `IsNaN`, `IsInfinite`, `IsFinite`, `Abs` and the exact `f32 → f64` widening |
| INTERP-002 (SR17 over INTERP-001's landed IB1 surface) | M3 | Each `$"…"` is a compiler-generated anonymous type conforming to Kernel `FormatSource { WriteTo[W](self, change writer: W) }`. `FormatWith`, `FormatSpec` and `IsoFormat`. The static spec checks. The placeholder route: `?` goes to Debug, a type with `FormatWith` gets the spec, and any other `DisplayFormat` type gets generic fill, alignment and width. The TextWriter defaults `Print` and `PrintLine`. `String.Format`. |

### Compiler mechanisms this sprint consumes

The sprint consumes three compiler mechanisms. Each now has its plan §4 row
(SR2) and lands before its first consumer. Until it lands, the affected step
stops and the gap is repaired at its owner. Std never works around one.

| Need | First consumer here | Why Std cannot express it today | Proposed row |
| --- | --- | --- | --- |
| **Constant tables.** `const Name: [T; N] = [...]` for admitted scalar `T`. The evaluator does not charge one step per literal element; the table is emitted as one read-only global; a runtime index reads it without a stack copy. | M2 (Unicode tables), M4 (Ryu and Eisel–Lemire tables). STD-CORE-001 M4 needs the same mechanism for its digit-pair and White_Space tables. | Constants admit only integer, bool and Rune values (`ConstantBinding.evaluateScalar` through `Meta.isScalarConstantType`). D5 forbids anonymous numeric tables. META-MEMORY-001 (Era 2) later extends the same owner to aggregates and computed tables. | CONST-TABLE-001 [L1], before STD-CORE-001 M4 |
| **Whole-place exclusive loan.** A compiler-owned loan-minting core lends a `change` place of any type as `MutView[T]`, with `borrows(result, place)` projected source-free. | M1, the Utf8Writer step only | Only compiler or trusted-Std place operations mint views (`language/borrowing.md`). Std code mints them only from raw pointers (`MirViewFromRaw`) or through the span and container loan cores, and a generic `change` parameter offers neither. An escaping Change capture is not implemented (`language/callables.md`). | PLACE-LOAN-001 [C] (`MutView.Of`), before M1's Utf8Writer step |
| **Exact float bit conversions.** `f64.ToBits(self): u64`, `f64.FromBits(bits: u64): f64`, and the `f32`/`u32` pair. | M4 | Ryu, Dragon4 and the parsers decompose and assemble IEEE fields. FLOAT-001 landed them in ERA1. | landed |

### Entry probes

Each probe runs on the base before its milestone's production edits. A failing
probe stops that milestone with the exact blocker recorded (plan §7.1).

| Milestone | Probe | Requires or records |
| --- | --- | --- |
| M1 | Every spelling M1 deletes, in `lib/`, `dogfood/`, `tests/corpus/` and F# sources with embedded Buk | records counts and the migration file list |
| M1 | The byte loops `AppendText` and `AppendBytes` in `Std.Text` | records whether STD-MEMORY-001 already replaced them with `AddSpan` |
| M1 | The free `Std.Kernel.Format.WriteRune` | records whether STD-CORE-001 M4 deleted it with the `TextWriter.WriteRune` default; otherwise M1 deletes it |
| M1 | A String receiver reaches `Split`, `StartsWith`, `Contains`, `Find`, `Lines` and `Trim` through `TextSource`, without `.AsView()` | required |
| M1 | `Integer` exposes its byte width and its bit-pattern conversions to and from `u64` | records them. If absent, M1 adds the members to `tools/generate-scalars.ps1` under STD-CORE-001's naming. |
| M1 | STD-MEMORY-001's List core gives its owner module reserve-and-commit access to uninitialized spare capacity | records it. If absent, M1 adds it to the List core (one storage path). |
| M1 | PLACE-LOAN-001 | landed, or M1 lands at its fallback boundary before Utf8Writer |
| M2 | CONST-TABLE-001 compiles a 100,000-entry table in one module | required; records the compile time |
| M2 | The pinned inputs under `tools/unicode/<version>/`, their SHA-256 manifest and the Unicode license | required. Normal builds have no network access. |
| M3 | Every INTERP-002 item in the readiness table, and the static rule table of M3 | required. A missing item is repaired in INTERP-002's owner. |
| M3 | DERIVE-002's Debug derive on structs, unions and enums | required |
| M4 | FLOAT-001 with the bit conversions (landed); CONST-TABLE-001; `MultiplyWide`; the Windows `_fltused` provider (SR10) | required |
| M4 | The glibc version on the Linux lane (≥ 2.34, SR24) and the Windows build (≥ 19041, Windows 10 2004) | recorded; the DIF rows against the C library assert them |

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: M1 Utf8Writer and the builders (BO3); text and Unicode iterators (BO6, BO8).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO3 | Write-token retention at calls: each MutView argument's referent conservatively retains every other argument | BORROW-CORE-001 (its C33 work, SCRATCH-CLAIM-CONTAINER-ESCAPE-001) | The rule is conservative and sound: a scratch-backed value is never written through a token into longer-lived storage. `slot.Replace(take next)` with heap values stays valid. |
| BO6 | Generic forwarding of associated item relations (RR15) | BORROW-PRECISION-001 T4.2 (REPAIR or NEW) | Adapters and iterators over borrowed items stay within the qualified scope; NEW rows keep their design gate. |
| BO8 | Field-store loans (FIELD-STORE-LOAN-001) | BORROW-PRECISION-001 | A view-holding struct, iterator or cursor is built whole, never by storing a view into a field of a local holder. |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

### M1. Owned text, bytes and the sink vocabulary

Owners: `lib/Std.Memory` (`Std.Text`); `lib/Std.IO` (root module);
`lib/Std.Kernel` (`Std.Kernel.Format`, only for the free `WriteRune`);
`tools/migrate-std-text-001.ps1`.

**Signature table.**

```buk
// Std.Text. Std.Memory gains a dependency on Std.IO (Kernel tier).
@move_only export opaque String: List[u8]
{
    export func FromBytes(take bytes: OwnedBytes): String fails Rejected[OwnedBytes, Utf8Error];
    // Builders of a String are String statics: Kernel's TextSource cannot allocate (SR39).
    export func ReplaceAll(text: StringView, pattern: StringView, replacement: StringView,
        in storage: Allocator): String fails AllocError;
    export func Join[I, S](items: I, separator: StringView, in storage: Allocator): String
        fails I.Error | AllocError requires I: Iterator[Item = S], S: TextSource;
    export func ByteLength(self): usize;
    export func IsEmpty(self): bool;
    export func AsView(self): StringView;
    export func AsBytes(self): Span[u8];
    export func Clone(self, in storage: Allocator): String fails AllocError;
}
conform String to TextSource;                            // AsView autobinds
conform String to Clone;                                 // Clone autobinds
conform String to FromIterator[Rune];                    // runes.Collect[String](in:)
conform StringView to ToOwned { type Owned = String; }   // view.ToOwned(in:)

@move_only export opaque StringBuilder: List[u8]
{
    export func Create(in storage: Allocator): StringBuilder;                         // no allocation (SR39)
    export func WithCapacity(byteLength: usize, in storage: Allocator): StringBuilder fails AllocError;
    export func ByteLength(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func AsView(self): StringView;
    export func Write(change self, text: StringView) fails AllocError;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Clear(change self);
    export func Truncate(change self, byteLength: usize) fails TextBoundaryError;
    export func Build(take self): String [noalloc];
}
// Write autobinds; WriteRune, WriteLine, Print and PrintLine are TextWriter defaults.
conform StringBuilder to TextWriter { type Error = AllocError; }
conform StringBuilder to TextSource;

// Std.Bytes (SR37).
@move_only export opaque ByteBuilder: List[u8]
{
    export func Create(in storage: Allocator): ByteBuilder;                           // no allocation (SR39)
    export func WithCapacity(byteLength: usize, in storage: Allocator): ByteBuilder fails AllocError;
    export func ByteLength(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func AsSpan(self): Span[u8];
    export func AsMutableSpan(change self): MutableSpan[u8];
    export func Write(change self, bytes: Span[u8]): usize fails AllocError;
    export func WriteByte(change self, value: u8) fails AllocError;
    export func WriteInteger[T](change self, value: T, order: ByteOrder) fails AllocError
        requires T: Integer;
    export func SpareCapacity(change self, minimum: usize): MutableSpan[Uninit[u8]] fails AllocError;
    export unsafe func CommitSpare(change self, count: usize);
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Clear(change self);
    export func Truncate(change self, byteLength: usize);                            // no-op past ByteLength
    export func Build(take self): OwnedBytes [noalloc];
}
// Write autobinds; WriteAll and AsText are Writer defaults.
conform ByteBuilder to Writer { type Error = AllocError; }
conform ByteBuilder to SpanSource[u8];                   // builder[i], builder[a..b] (SR36)
conform ByteBuilder to MutableSpanSource[u8];

@move_only export opaque OwnedBytes: List[u8]
{
    export func ByteLength(self): usize;
    export func IsEmpty(self): bool;
    export func AsSpan(self): Span[u8];
}
conform OwnedBytes to SpanSource[u8];
conform OwnedBytes to Clone;
conform OwnedBytes to Eq;
conform OwnedBytes to Ord;
conform OwnedBytes to Hash;

// Paved qualified spelling (SR33): a namespace type with static members.
export struct Ascii
{
    export func EqualsIgnoreCase(left: StringView, right: StringView): bool [pure, noalloc];
    export func CompareIgnoreCase(left: StringView, right: StringView): Ordering [pure, noalloc];
    export func StartsWithIgnoreCase(text: StringView, prefix: StringView): bool [pure, noalloc];
    export func ContainsIgnoreCase(text: StringView, needle: StringView): bool [pure, noalloc];
    export func CanonicalIgnoreCase(text: StringView, in storage: Allocator): AsciiFoldedString
        fails AllocError;
}
@move_only export opaque AsciiFoldedString: String
{
    export func AsView(self): StringView;
}
conform AsciiFoldedString to TextSource;
conform AsciiFoldedString to Eq;
conform AsciiFoldedString to Ord;
conform AsciiFoldedString to Hash;
conform AsciiFoldedString to Key { type Lookup = StringView; }
conform AsciiFoldedString to OrderedKey;
conform AsciiFoldedString to DisplayFormat;
conform AsciiFoldedString to Debug;

// Std.IO: Kernel tier, depends only on Std.Kernel.
export interface Reader
{
    type Error;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails Self.Error;

    // Default members; they were free functions.
    func ReadUpTo(change self, change buffer: MutableSpan[u8]): usize fails Self.Error { … }
    func ReadExact(change self, change buffer: MutableSpan[u8]) fails ReadExactError[Self.Error] { … }
}

export interface Writer
{
    type Error;
    func Write(change self, bytes: Span[u8]): usize fails Self.Error;

    // Default members; WriteAll was a free function.
    func WriteAll(change self, bytes: Span[u8]) fails WriteAllError[Self.Error] { … }
    func AsText(change self): Utf8Writer[Self] [borrows(result, self)] { … }
}

export union WriteAllError[E] { Writer(E), NoProgress }               // unchanged
export union ReadExactError[E] { Reader(E), UnexpectedEof(usize) }    // unchanged (SR34)
export union CopyError[R, W] { Reader(R), Writer(W), InvalidBuffer, NoProgress }   // unchanged
export func Copy[R, W](change input: R, change output: W, change buffer: MutableSpan[u8]): usize
    fails CopyError[R.Error, W.Error] requires R: Reader + MustDrop, W: Writer + MustDrop;

// No public constructor: AsText is the one route. It holds the writer's Change loan.
@move_only export opaque Utf8Writer[W]: MutView[W] requires W: Writer + MustDrop { }
conform[W] Utf8Writer[W] to TextWriter requires W: Writer
{
    type Error = WriteAllError[W.Error];
}

export enum ByteOrder { Little, Big }
export struct EndOfInput { }

// A Copy view cursor: copying it saves the position.
export opaque ByteReader: ReadCursor
{
    export func Create(bytes: Span[u8]): ByteReader;
    export func Position(self): usize;
    export func Remaining(self): usize;
    export func Peek(self): Option[u8];
    export func ReadByte(change self): u8 fails EndOfInput;
    export func ReadSpan(change self, count: usize): Span[u8] fails EndOfInput;
    export func ReadInteger[T](change self, order: ByteOrder): T fails EndOfInput requires T: Integer;
}
conform ByteReader to Reader { type Error = Never; }

// A fixed-capacity cursor that holds the exclusive loan of its caller's span.
@move_only export opaque ByteWriter: WriteCursor
{
    export func Create(take target: MutableSpan[u8]): ByteWriter;
    export func Position(self): usize;
    export func Remaining(self): usize;
    export func Written(self): Span[u8];
    export func Write(change self, bytes: Span[u8]): usize fails CapacityError;
    export func WriteByte(change self, value: u8) fails CapacityError;
    export func WriteInteger[T](change self, value: T, order: ByteOrder) fails CapacityError
        requires T: Integer;
}
conform ByteWriter to Writer { type Error = CapacityError; }   // Write autobinds
```

`ReadCursor` (a view struct holding a `Span[u8]` and an offset) and
`WriteCursor` (a view struct holding a `MutableSpan[u8]` and an offset) are
private representations.

String's `Eq`, `Ord`, `Hash`, `Key` and `OrderedKey` conformances are not this
sprint's. STD-MEMORY-001 or STD-COLLECTIONS-001 owns them, because
STD-COLLECTIONS-001 does not depend on this sprint (plan §5). Both sprints edit
`Std.Text`; the later lander rebases. String's DisplayFormat and Debug
are unchanged (TEXT-001, TEXT-DEBUG-001); its `FormatWith` arrives in M3.

**Design.**
1. **String.** It is immutable valid UTF-8 in the Std List.
   - `AsView` wraps the bytes with `StringView.FromTrustedUtf8`. The reason
     names the invariant: String and builder bytes are only appended from whole
     valid text and truncated at scalar boundaries. `Std.Text` is listed
     under the manifest's `[unsafe] modules`, also for
     `ByteBuilder.CommitSpare`. No other module of this sprint needs unsafe
     code.
   - String keeps no forwarding members. `TextSource`'s defaults reach every
     StringView algorithm, with the view's relation facts (SR32). Foundation's
     `String.StartsWith` and `Contains` survive as those defaults.
   - `Clone` and `view.ToOwned(in:)` create a List of the exact length and copy
     with one `AddSpan`: one allocation, one memcpy, none for empty text.
   - `FromBytes` validates once with STD-CORE-001's `StringView.FromBytes`
     core. On success it moves the OwnedBytes' List into the String with no
     copy. On failure it returns the same bytes in `Rejected`, so
     `try String.FromBytes(take bytes)` propagates `Utf8Error` (SR31). The
     name is the one StringView uses for the same validation.
   - `FromIterator[Rune]` follows STD-COLLECT-001's builder: it reserves the
     `SizeHint` lower bound in bytes, encodes each Rune with Kernel's encoder
     into a four-byte stack buffer, and appends it. Collect's own contract
     covers allocation failure and the residual.
2. **`String.ReplaceAll`** is the allocating text replacement. It lives on
   String because Kernel cannot name String (sceptic #35). The name avoids
   Kernel's `Replace(change place, take value)` (SR15): one public name per
   operation.
   - Matches are non-overlapping, left to right: `"aaa"` with `"aa"` → `"b"`
     gives `"ba"`.
   - It runs STD-CORE-001's `Find` (Two-Way) twice: one pass counts matches and
     computes the exact length with checked arithmetic, the other copies the
     segments in bulk. That is O(n) with exactly one allocation, and none for
     an empty result.
   - An empty pattern is a caller bug: Panic with a static reason (SR16).
     Length overflow fails `AllocError.TooLarge`.
3. **StringBuilder.**
   - `Write` is one `AddSpan` of the text's bytes. Growth follows List's policy.
     On allocation failure the builder is unchanged.
   - `Truncate(byteLength)` keeps the first `byteLength` bytes. It fails
     `TextBoundaryError`, leaving the builder unchanged, when `byteLength` is
     past `ByteLength` or is not a scalar boundary (the `SliceBytes` rule).
   - `Build` moves the List into the String: Direct, noalloc, no copy. A live
     `AsView` blocks `Write`, `Truncate`, `Clear` and `Build`.
   - It is storage-only and never MustDrop; there is no `Abandon` (SR18).
4. **ByteBuilder.** BYTES-001's `OwnedBuffer` is folded into it, so there is
   one growable byte owner (charter law 1; API A6).
   - `Write` appends every byte with one `AddSpan` and returns `bytes.Count()`.
   - `WriteInteger` encodes into a stack buffer of `MaximumIntegerBytes` (8)
     through a non-generic core, then appends with one `AddSpan`.
   - `AsMutableSpan` edits written bytes in place, for example to patch a length
     prefix.
   - `SpareCapacity(minimum)` reserves at least `minimum` bytes past `Count`
     and lends the uninitialized spare region as `MutableSpan[Uninit[u8]]`
     (inline `Uninit`, SR9). `CommitSpare(count)` then appends the first
     `count` spare bytes without a copy. It is unsafe because the caller
     asserts that those bytes were written; a `count` past the spare region
     panics. A read loop therefore fills the builder directly, with no zero
     fill and no staging buffer (STD-PLATFORM-002's `ReadAll` and process
     output). Both members use the spare-capacity access of STD-MEMORY-001's
     List core. If that core lacks one, it is added there, never as a second
     storage path.
   - `Truncate(count)` panics when `count` is past `Count`, as span slicing
     does.
   - `Build` moves the List into OwnedBytes with no copy.
5. **OwnedBytes** is immutable. `Eq`, `Ord` and `Hash` run over `Span[u8]`, so
   equality takes the `bcmp` path and ordering the `memcmp` path (SR10).
6. **Ascii** (UNICODE-001's ASCII scope). `Ascii` is in Std.Memory because
   `CanonicalIgnoreCase` keeps its Foundation spelling (SR34) and allocates
   (SB2).
   - The fold maps only 0x41–0x5A to 0x61–0x7A. Every other byte, including
     every byte of a non-ASCII scalar, compares unchanged.
   - `EqualsIgnoreCase` and `CompareIgnoreCase` fold eight bytes per step with a
     SWAR mask, then compare. `StartsWithIgnoreCase` applies `EqualsIgnoreCase`
     to the prefix.
   - `ContainsIgnoreCase` prefilters candidate starts with Kernel `IndexOfAny`
     on the needle's first byte in both cases, then compares folded bytes. It
     is O(n·m) in the worst case; the documented use is protocol tokens.
   - `CanonicalIgnoreCase` folds while it copies: one allocation.
   - `AsciiFoldedString` stores the folded text. Its `Hash` and its `HashLookup`
     of an unfolded `StringView` emit the same hasher calls: the length, then the
     folded bytes in fixed `FoldChunkBytes` chunks. `EqualsLookup` is
     `EqualsIgnoreCase` and `CompareLookup` is `CompareIgnoreCase`. A borrowed
     query therefore finds its folded key without allocating.
   - No ASCII case-conversion transform is added (API E3). Foundation designs
     none, and the one case-conversion spelling stays Globalization's.
7. **Std.IO protocols.**
   - `ReadUpTo`, `ReadExact` and `WriteAll` keep their bodies and contracts
     (`std/platform-io.md`) and become default members. A conformance may
     override them (IFACE-GENERIC-DEFAULT-001).
   - `Copy` stays a module function: it spans two protocols.
   - The error unions keep their spellings. `ReadExactError.UnexpectedEof` is
     the one remaining second end-of-input word: SR34 keeps it, and SR21 places
     the concept in ReadExact. Renaming it to `EndOfInput` needs a §11 row; that
     is an open question for the owner.
8. **Utf8Writer** (SR17; API A7).
   - `writer.AsText()` lends the writer's Change place through PLACE-LOAN-001.
     The adapter holds that loan until its last use, so the writer cannot be
     used while the adapter lives.
   - Its `Write(text)` is one `WriteAll(text.AsBytes())` on the held writer. The
     sink receives whole UTF-8 sequences per text write; nothing is buffered.
   - Its error is `WriteAllError[W.Error]`. `Print`, `PrintLine`, `WriteRune`
     and `WriteLine` come from the TextWriter defaults.
   - Paved form: `try report.AsText().PrintLine($"{name}: {count}");`.
9. **ByteReader** is a Copy cursor over a `Span[u8]`.
   - A failed read moves nothing.
   - `ReadSpan` returns a view backed by the source span, not by the cursor.
   - `ReadInteger` reads `T`'s byte width and assembles the value in a
     non-generic core over `u64`. It converts to `T` through `Integer`'s
     bit-pattern conversion.
   - The `Reader` conformance copies `min(Remaining, buffer.Count())` bytes with
     one `CopyFrom` and returns 0 at the end.
10. **ByteWriter** is a fixed-capacity cursor over a caller `MutableSpan[u8]`
    (API A6).
    - `Write` is all-or-nothing. It fails `CapacityError` and writes nothing
      when the bytes do not fit; otherwise it copies with one `CopyFrom` and
      returns the count. Writer's contract allows both outcomes.
    - `Written` is the written prefix.
    - Together with `AsText`, it formats into a fixed stack buffer with no
      allocation.
11. **Error vocabulary** (SR19; API E6).
    - `EndOfInput` is the one end-of-input word for cursors. Float parsing
      uses STD-CORE-001's `NumberParseErrorKind` (M4).
    - `CapacityError` is Kernel's.
    - `ReadExactError.UnexpectedEof` keeps its spelling (item 7).

**Compiler work.** None. PLACE-LOAN-001 is its own row.

**Deletes.** By symbol, each wherever the M1 inventory probe finds it:
- `Std.Text`:
  - the byte loops `AppendText` and `AppendBytes`;
  - `String.ToOwned` (the static);
  - String's inherent `StartsWith` and `Contains`;
  - `StringBuilder.Append`;
  - `ByteBuilder.Append`, `AppendByte` and `AppendText`;
  - the forwarding body of `conform StringBuilder to TextWriter`.
- `Std.Kernel.Format`: the free `WriteRune`, unless STD-CORE-001 M4 deleted it.
- `Std.IO`: the free functions `ReadUpTo`, `ReadExact` and `WriteAll`.
- Foundation design text:
  - `StringBuilder.AppendRune` and `Abandon` (`AppendFormat`, landed as code by
    INTERP-001, is deleted by INTERP-002 before M3);
  - `ByteBuilder.Abandon`;
  - memory-storage.md's `OwnedBuffer`;
  - the ByteReader and ByteWriter interfaces;
  - the ToOwned stand-in spelling note.
- Tests pinning old spellings are migrated, never deleted: their behavior is
  unchanged.

**Migration.** `tools/migrate-std-text-001.ps1 -Milestone M1` is a checked-in,
idempotent script. Reviewers rerun it on the milestone base and compare. It
covers `lib/`, `dogfood/`, `tests/corpus/` (including `// deps` headers) and an
explicit list of F# test sources with embedded Buk. After it runs, the build
passes, the `bukc fix` idiom gate is clean, and every Greenfield search returns
zero. STD-QUALIFY-001's greenfield audit deletes the script.

| Old | New |
| --- | --- |
| `builder.Append(text)` (StringBuilder) | `builder.Write(text)` |
| `bytes.Append(span)`, `bytes.AppendByte(b)` (ByteBuilder) | `bytes.Write(span)`, `bytes.WriteByte(b)` |
| `bytes.AppendText(text)` | `bytes.Write(text.AsBytes())` when the caller fails `AllocError` (Std.Json); `bytes.AsText().Write(text)` when it composes `WriteAllError` |
| `WriteRune(change writer, rune)` | `writer.WriteRune(rune)` |
| `String.ToOwned(view)` | `view.ToOwned()` (storage forwarded) or `view.ToOwned(in: storage)` |
| `ReadUpTo(change reader, change buffer)` | `reader.ReadUpTo(change buffer)` (Rift) |
| `ReadExact(change reader, change buffer)` | `reader.ReadExact(change buffer)` |
| `WriteAll(change writer, bytes)` | `writer.WriteAll(bytes)` |

Plan §11 lists each of these rows, including the `OwnedBuffer` fold (a designed
type, never implemented).

**Landable.** Yes. At the boundary:
- each text and byte operation has one owner;
- no deleted spelling remains;
- String, the builders, the cursors and Std.IO meet the acceptance rows marked
  [M1].

Fallback boundary (W4): everything except Utf8Writer and `Writer.AsText`, which
land with PLACE-LOAN-001.

### M2. Std.Unicode

Owners:
- new `lib/Std.Unicode` (package `Buk.Std.Unicode`, Memory tier; it depends on
  Std.Kernel and Std.Memory);
- `tools/generate-unicode.ps1` and `tools/unicode/<version>/` (the pinned
  inputs, their SHA-256 manifest and the Unicode license);
- the registration of the generated tables with Std lint's freshness rule;
- `src/Buk.Compiler/SemanticOperations.fs` for `bukc explain unicode`.

**Signature table.**

```buk
// Std.Unicode (root module)
export enum NormalizationForm { NFC, NFD, NFKC, NFKD }
export enum DisplayWidthProfile { Narrow, Wide }

export struct UnicodeDataIdentity
{
    VersionMajor: u8;
    VersionMinor: u8;
    VersionUpdate: u8;
    InputsDigest: [u64; 4];      // SHA-256 of the sorted input manifest
    GeneratorDigest: [u64; 4];   // SHA-256 of tools/generate-unicode.ps1
    TablesDigest: [u64; 4];      // SHA-256 of the generated modules
}

export opaque Grapheme: StringView
{
    export func Text(self): StringView;
}
export opaque NormalizedText: NormalizedSource;      // Copy view
export opaque CaseFoldedText: StringView;            // Copy view
export opaque PaddedText: PaddedSource;              // Copy view
@move_only export opaque UnicodeCaselessString: String
{
    export func AsView(self): StringView;
}

// Paved qualified spelling (SR33): a namespace type with static members.
export struct Unicode
{
    export func DataIdentity(): UnicodeDataIdentity [pure, noalloc];

    export func Graphemes(text: StringView): opaque Iterator[Item = Grapheme];
    export func GraphemeIndices(text: StringView): opaque Iterator[Item = (usize, usize, Grapheme)];

    export func Normalized(text: StringView, form: NormalizationForm): NormalizedText [pure, noalloc];
    export func Normalize(text: StringView, form: NormalizationForm, in storage: Allocator): String
        fails AllocError;
    export func IsNormalized(text: StringView, form: NormalizationForm): bool [pure, noalloc];
    export func EqualsNormalized(left: StringView, right: StringView, form: NormalizationForm): bool
        [pure, noalloc];

    export func CaseFolded(text: StringView): CaseFoldedText [pure, noalloc];
    export func CaseFold(text: StringView, in storage: Allocator): String fails AllocError;
    export func EqualsCaseFolded(left: StringView, right: StringView): bool [pure, noalloc];
    export func CompareCaseFolded(left: StringView, right: StringView): Ordering [pure, noalloc];
    export func ContainsCaseFolded(text: StringView, needle: StringView): bool [pure, noalloc];
    export func EqualsCaseless(left: StringView, right: StringView): bool [pure, noalloc];
    export func CanonicalCaseless(text: StringView, in storage: Allocator): UnicodeCaselessString
        fails AllocError;

    export func IsAlphabetic(rune: Rune): bool [pure, noalloc];
    export func IsNumeric(rune: Rune): bool [pure, noalloc];
    export func IsWhiteSpace(rune: Rune): bool [pure, noalloc];

    export func DisplayWidth(text: StringView, profile: DisplayWidthProfile): usize [pure, noalloc];
    export func Padded(text: StringView, cells: usize, profile: DisplayWidthProfile): PaddedText
        [pure, noalloc];
}

conform NormalizedText to DisplayFormat;
conform CaseFoldedText to DisplayFormat;
conform PaddedText to DisplayFormat;
conform UnicodeCaselessString to TextSource;
conform UnicodeCaselessString to Eq;
conform UnicodeCaselessString to Ord;
conform UnicodeCaselessString to Hash;
conform UnicodeCaselessString to Key { type Lookup = StringView; }
conform UnicodeCaselessString to OrderedKey;
conform UnicodeCaselessString to DisplayFormat;
conform UnicodeCaselessString to Debug;

// Exported constants (projected): VersionMajor, VersionMinor, VersionUpdate,
// and the twelve digest words, generated with the tables.
```

The graphemes, normalized views and folded views are Direct, noalloc and
infallible (`Error = Never`). Their items and output are backed by the source
text, with the `.StableShared` item relation of `StringView.Split`.
`NormalizedSource` and `PaddedSource` are private view structs holding the text
and the form, or the text, the cell count and the profile.

**Design.**
1. **Modules.**
   - `Std.Unicode` (root): the namespace and the public types.
   - `Std.Unicode.Tables`: generated, internal.
   - `Std.Unicode.Segmentation`, `Normalization`, `Case`, `Properties` and
     `Width`: the algorithm cores, all safe Buk.
   - StringView keeps only data-free members (SR7). Graphemes and the width
     move from StringView and `Display` to `Unicode.*`.
2. **Inputs** (tech #6). Under `tools/unicode/<version>/`:
   - `UnicodeData.txt`, `CaseFolding.txt`, `DerivedNormalizationProps.txt`,
     `CompositionExclusions.txt`;
   - `DerivedCoreProperties.txt` (`Indic_Conjunct_Break` for GB9c,
     `Alphabetic`, `Default_Ignorable_Code_Point`);
   - `PropList.txt` (`White_Space`);
   - `auxiliary/GraphemeBreakProperty.txt`;
   - `emoji/emoji-data.txt` (`Extended_Pictographic`, `Emoji_Presentation`);
   - `EastAsianWidth.txt`.

   The conformance files `auxiliary/GraphemeBreakTest.txt` and
   `NormalizationTest.txt` are pinned with them. The version is the latest
   Unicode release when M2 starts; it must be at least 15.1, which adds GB9c.
   `inputs.sha256` lists every file. `LICENSE` holds the Unicode license.
3. **Generator and tables** (plan §10: multi-stage tables).
   - `tools/generate-unicode.ps1` runs offline over the pinned files only. Its
     output is deterministic: sorted, LF line endings, with a header line
     naming the generator and the version.
   - **Property lookup** is a three-stage trie:
     - stage 1 is indexed by `scalar >> 8` and gives a block index;
     - stage 2 holds deduplicated 256-entry blocks of record indices;
     - stage 3 holds the distinct packed property records.
   - A record holds: General_Category; Grapheme_Cluster_Break;
     Indic_Conjunct_Break; Extended_Pictographic; Emoji_Presentation;
     East_Asian_Width; Alphabetic; White_Space; Default_Ignorable_Code_Point;
     the canonical combining class; the four quick-check values; and the
     offsets into the mapping tables.
   - **Mapping tables:**
     - full canonical and compatibility decompositions, precomputed
       recursively, as ranges of one scalar table;
     - composition pairs as a sorted key table searched by binary search,
       built without the Full_Composition_Exclusion pairs;
     - full case folding (statuses C and F) as ranges of the scalar table.
   - Hangul syllables are decomposed and composed by the algorithm in UAX #15,
     not by tables.
   - Every table dimension, bit position and Hangul constant is a generated
     named constant (D5). A lookup is three loads.
   - The generated modules use CONST-TABLE-001's constant tables.
   - The freshness rule fails a stale module: a changed input byte, a changed
     generator or an edited table.
4. **Segmentation** (UAX #29 extended grapheme clusters).
   - A streaming state machine over decoded scalars applies GB3–GB13 and
     GB999. Its state is the previous break property, the emoji-sequence flag
     (GB11), the regional-indicator parity (GB12, GB13) and the
     Indic_Conjunct_Break state (GB9c). O(n), no allocation.
   - **ASCII fast path** (tech #7). An ASCII byte is a one-byte cluster when
     the next byte is also ASCII (and the pair is not CR LF) or the text ends.
     Otherwise the state machine decides, because a following Extend, ZWJ or
     SpacingMark joins the ASCII base (GB9, GB9a).
5. **Normalization** (UAX #15).
   - **Streaming.** The decomposition of each segment (a starter and its
     following non-starters) goes into a stack buffer of `SegmentScalars`
     scalars. Canonical ordering is a stable insertion sort by combining class.
     Composition follows UAX #15 with Full_Composition_Exclusion and the
     algorithmic Hangul rules.
   - **Over-long runs.** A run of more non-starters than `SegmentScalars` takes
     a multi-pass path. It re-decodes the run from the source once per distinct
     combining class, in ascending order. For the composed forms, a first pass
     settles the composed starter and a second writes the uncombined marks.
     That is O(run × distinct classes), never allocates, and is documented as
     slower on adversarial combining sequences.
   - **`Normalized`** writes through a stack chunk. **`Normalize`**
     materializes. On a quick-check Yes it copies the text with one allocation
     and one memcpy; otherwise it writes into a StringBuilder sized to the
     input.
   - **`IsNormalized`** (tech #46) runs the UAX #15 quick check: the `*_QC`
     properties plus a non-decreasing canonical combining class. A Maybe result
     falls back to a streaming comparison with the normalized form, through a
     comparing sink.
   - **`EqualsNormalized`** (tech #47) streams the canonical (NFC, NFD) or
     compatibility (NFKC, NFKD) decompositions of both inputs and compares
     them, because the composed forms are equal exactly when the
     decompositions are.
6. **Case** (full case folding, statuses C and F).
   - Turkic `T` mappings are excluded by default. Locale-specific folding
     belongs to Globalization.
   - `CaseFolded` streams and `CaseFold` materializes; ASCII-only text takes a
     byte fast path.
   - `EqualsCaseFolded` and `CompareCaseFolded` compare the two folded scalar
     streams; Compare orders by scalar value.
   - `ContainsCaseFolded` is true exactly when the folding of the needle is a
     substring of the folding of the text. A match may begin inside the folding
     of one scalar (`ß` folds to `ss`). It is naive over folded positions:
     O(n·m), no allocation.
   - `EqualsCaseless` is the canonical caseless match of D145,
     NFD(toCasefold(NFD(X))), run as a streaming pipeline over both inputs.
   - `CanonicalCaseless` materializes that pipeline into `UnicodeCaselessString`.
     Its `Hash` and `HashLookup` stream the canonical caseless form in
     `FoldChunkBytes` chunks, and `EqualsLookup` is `EqualsCaseless`, so a
     borrowed query never allocates.
7. **Properties.**
   - `IsAlphabetic` is DerivedCoreProperties `Alphabetic`.
   - `IsNumeric` is General_Category Nd, Nl or No (tech #45; Rust's
     `char::is_numeric`).
   - `IsWhiteSpace` is PropList `White_Space`. It must equal Kernel's
     25-scalar `Trim` set; a test checks every scalar.
   - The General_Category enum is not exported; no consumer needs it yet.
8. **Width** (tech #48; API E1).
   - `DisplayWidth` sums widths per extended grapheme cluster:
     - the base scalar's East Asian width, with Ambiguous resolved by the
       profile (`Narrow` 1, `Wide` 2);
     - 2 for an emoji-presentation base, a base followed by U+FE0F, an emoji
       ZWJ sequence, or a regional-indicator pair;
     - 0 for Mn, Me and `Default_Ignorable_Code_Point`, and for Cc controls.
   - The fixtures name the reference they follow: Rust `unicode-width`, its
     `width` and `width_cjk`, at the same Unicode version. Each difference is
     listed in the fixture with its reason.
   - Width is terminal policy, never a formatting width (`std/formatting.md`):
     a `$"…"` width counts scalars, not cells.
   - `Padded(text, cells, profile)` is the terminal-column form. Its Display
     writes the text, then spaces until the text fills `cells` display cells,
     and never truncates. A CJK or emoji name column then aligns with no
     padding helper in the caller, through a plain `Display` call or inside
     `$"…"`.
   - STD-PLATFORM-002's `Terminal.WidthProfile()` returns
     `DisplayWidthProfile`.
9. **Data identity.**
   - `UnicodeDataIdentity` is built from exported generated constants, so
     `.bki` projects them. A data change therefore changes Std.Unicode's
     interface identity and invalidates its consumers, not unrelated work.
   - Fixtures record the identity they ran against (`std/testing.md`).

**Compiler work.** `bukc explain unicode <buk.toml>` prints the version and the
digests from the projected constants of the Std.Unicode package resolved in that
graph. It reports their absence when the graph has none. The owner is the
explain dispatch in `src/Buk.Compiler/SemanticOperations.fs`; it reads
projected constants and adds no new route.

**Deletes.** No code: StringView never implemented graphemes. Foundation design
text:
- `StringView.Graphemes` and `GraphemeIndices`;
- the `Display` struct;
- the overloaded `Unicode.Normalize(…, change into:)` and
  `CaseFold(…, change into:)`;
- `DisplayWidthProfile` as an opaque type.

**Migration.** None in code. text-unicode.md's examples move to the `Unicode.*`
spellings.

**Landable.** Yes. At the boundary:
- Std.Unicode is the only owner of Unicode data;
- the tables are fresh;
- the acceptance rows marked [M2] hold.

Fallback boundary (W4): items 1–4, 7, 8 and 9 (tables, identity, segmentation,
properties, width) first; normalization and case next.

### M3. Formatting breadth over INTERP-002

Owners:
- `tools/generate-scalars.ps1` and the generated `Std.Kernel.Scalars` (integer
  `FormatWith` shells);
- STD-CORE-001's integer text core in `lib/Std.Kernel` (the spec-aware entry);
- `Std.Kernel.Format` (`FormatWith` for Rune, bool and StringView; the deletion
  of Hex and Binary);
- `Std.Text` (`FormatWith` for String);
- the Debug sweep in the Kernel, Std.IO and Std.Memory modules;
- corpus cases under `tests/corpus/{run,fail}/std/kernel/format-*.buk` (plan
  §8 layout).

**Signature table.**

```buk
// Used from INTERP-002 (declared there, not here):
//   interface FormatSource { func WriteTo[W](self, change writer: W) fails W.Error requires W: TextWriter; }
//   interface FormatWith { func FormatWith[W](self, spec: FormatSpec, change writer: W) fails W.Error requires W: TextWriter; }
//   FormatSpec: a Copy value exposing fill, alignment, sign, alternate (#), zero (0), width, precision and kind
//   interface IsoFormat; TextWriter.Print[F] and PrintLine[F] for F: FormatSource; String.Format[F](format: F, in storage)

// Std.Kernel.Scalars (generated), for i8, i16, i32, i64, isize, u8, u16, u32, u64 and usize:
conform i32 to FormatWith
{
    func FormatWith[W](self, spec: FormatSpec, change writer: W) fails W.Error requires W: TextWriter;
}
// Std.Kernel.Format:
conform Rune to FormatWith { … }
conform bool to FormatWith { … }
conform StringView to FormatWith { … }
// Std.Text:
conform String to FormatWith { … }
// Debug conformances: the sweep table below.

// Deleted from Std.Kernel.Format:
//   export opaque HexText; export opaque BinaryText;
//   export func Hex[T](take value: T): HexText requires u64: From[T];
//   export func Binary[T](take value: T): BinaryText requires u64: From[T];
//   and their DisplayFormat conformances.
```

**Design.**
1. **Spec rules.** This table is both the static rule set that INTERP-002's
   checker applies (SR17's fixed rules, keyed on scalar kinds) and the runtime
   contract of every `FormatWith` conformance. They match exactly; the entry
   probe checks this.

   | Spec feature | Integer scalars | `f32`, `f64` (M4) | every other type: Rune, bool, text, user types | `?` (Debug) |
   | --- | --- | --- | --- | --- |
   | fill, alignment `<` `>` `^`, width | yes | yes | yes | yes |
   | sign `+` | decimal only | yes | no | no |
   | `#` | with `x`, `X`, `b`, `o` only | no | no | no |
   | `0` | yes | yes | no | no |
   | `.precision` | no | yes | no | no |
   | `x`, `X`, `b`, `o` | yes | no | no | — |
   | `e`, `E` | no | yes | no | — |
   | `f` | no | yes | no | — |
   | `g` (and `.Ng`, N significant digits) | no | yes | no | — |
   | `iso` | no | no | only for `IsoFormat` types (STD-DATA-001 M3) | — |

   Each rejection diagnoses at its placeholder with INTERP-002's diagnostic.
   `FormatWith` called directly with a spec its rule rejects panics with a
   static reason; the compiler never produces such a spec.
2. **Integers.** The text is `[sign][prefix][zeros][digits]`. It is built by
   STD-CORE-001's one non-generic integer text core, extended with a
   spec-aware entry; there is no second integer formatter.
   - **Decimal.** `-` for negative values. With `+`, a `+` for non-negative
     values.
   - **`x`, `X`, `b`, `o`.** Lowercase hexadecimal, uppercase hexadecimal,
     binary and octal. A negative signed value prints its two's-complement bit
     pattern at its own width (`{-1i8:x}` is `ff`). This amends T1's
     unsigned-only rule; T1 itself named it as the compatible later choice. It
     is a proposed decision for owner ratification (Rust, C#, Java). Unsigned
     output equals T1's `Hex`/`Binary` text.
   - **`#`.** Adds `0x` (for `x` and `X`), `0b` or `0o`.
   - **`0`.** Inserts zeros after the sign and prefix up to the width, and
     ignores fill and alignment: `{255:#06x}` is `0x00ff`.
   - **Otherwise** the field pads with the fill, right-aligned by default.
3. **Rune, bool, StringView and String.** One pass. The length in scalars is
   1 for a Rune, 4 or 5 for bool, and `RuneCount` for text. These types are
   left-aligned by default.
4. **Padding** is counted in Unicode scalars, never bytes or display cells
   (Rust's width semantics; `std/formatting.md`).
   - A multi-byte fill Rune counts as one.
   - Center alignment puts ⌊pad/2⌋ fill scalars before the text and the rest
     after it.
   - Fill and zeros are written in chunks from a fixed stack buffer, so a
     width of 10^6 neither allocates nor grows the stack.
   - INTERP-002's generic route for other `DisplayFormat` types and for Debug
     uses the same fill core.
5. **Debug sweep.** Every exported type in this table that has no Debug at
   entry gets one. A plain struct, union or enum uses DERIVE-002's Debug derive; an
   opaque owner or container has a hand-written conformance. Element Debug
   follows TEXT-DEBUG-001's forms and OD7's escaping.

   | Family | Types | Form |
   | --- | --- | --- |
   | Kernel values and errors | Option, Result, Rejected, Ordering, SearchResult, Bound, Reversed, Range, RangeInclusive, AllocError, CapacityError, DisjointIndexError, NumericConversionError, Utf8Error, TextBoundaryError, NumberParseError and its kind | derived |
   | Kernel views | `Span[T]`, `MutableSpan[T]` | `[a, b]` |
   | Kernel views | `View[T]`, `MutView[T]` | the target's Debug |
   | tuples | the arities STD-CORE-001's tuple Hash covers | `(a, b)` |
   | Std.IO | IoError, IoErrorKind, NativeErrorCode, WriteAllError, ReadExactError, CopyError, ByteOrder, EndOfInput | derived |
   | Std.Memory sequences | List, OwnedArray, SmallList, OwnedBytes, ByteBuilder | `[a, b]` |
   | Std.Memory boxes | `Box[T]`, `Shared[T]` | the payload's Debug |
   | Std.Memory text | String (TEXT-DEBUG-001), StringBuilder, AsciiFoldedString, UnicodeCaselessString | quoted text (OD7) |
   | Std.Memory other | `Handle[T]`, BoundsError and the remaining error types | derived |
   | no Debug | atomics and cells (observation has an effect), Weak, Pool, allocators, Arena, RawStorage, iterators, callables, capabilities | — |

   The collections of STD-COLLECTIONS-001 get Debug in that sprint.
6. **Hex and Binary** become the `x` and `b` specs. Their wrappers are deleted;
   this amends T1 and T2 (SR17). T2's admission of user types through
   `u64: From[T]` ends: such a caller writes `{u64.From(meters):x}`. An
   `Octal` wrapper must not exist; the entry probe confirms it.
7. **The logger example** from `std/formatting.md` becomes a corpus case
   (API E5). A user function is generic over `F: FormatSource`:
   `logger.Write(.Info, $"accepted connection {peer}")`. The case runs from
   source and from a library consumed through `.bki` only. Queued logging
   stores `String.Format(…, in: logQueue)`. Storing the format value itself
   past the life of `peer` is rejected by ordinary relations.

**Compiler work.** None; INTERP-002 owns the compiler half.

**Deletes.**
- `HexText`, `BinaryText`, `Hex`, `Binary` and their DisplayFormat
  conformances in `Std.Kernel.Format`.
- Foundation's `Formatter[T]`, `HexText`, `BinaryText`, `Hex` and `Binary`.
- The radix lines in formatting.md's implemented subset.
- Corpus cases that pin wrapper behavior:
  - `tests/corpus/fail/text/hex-text-is-module-owned.buk` is deleted;
  - `hex-rejects-signed.buk` and `hex-rejects-non-integer.buk` become cases of
    the static rule matrix;
  - `tests/corpus/run/text/display-radix-unsigned.buk` and
    `hex-user-conversion.buk` become spec cases.

**Migration.** `tools/migrate-std-text-001.ps1 -Milestone M3` rewrites
`Hex(e).Display(change w)` to `w.Print($"{e:x}")`, and `Binary` likewise. It
covers about 20 corpus files (`tests/corpus/run/io-lines/*`, `text/*`) and the
embedded source in `tests/Buk.Tests/NativeIoTests.fs`. The `lib/` stand-ins on
INTERP-002's adoption list (runs of `Write` calls that form one message) move
to `Print`.

**Landable.** Yes. At the boundary:
- no wrapper remains;
- every listed type formats;
- the acceptance rows marked [M3] hold.

Float specs pass the static checks. Float output already exists: INTERP-001
landed it in `Std.Kernel.FloatText` and the `f32`/`f64` `DisplayFormat` and
`StaticFormatValue` conformances (decision FB5). M3 keeps that output byte for
byte; M4 takes over its owner.

### M4. Float text

**Starting point.** Float text is not new in this milestone. INTERP-001
landed `Std.Kernel.FloatText` (`lib/Std.Kernel/src/float-text.buk`: an exact
1,280-bit shortest and precision renderer with the Shortest, Fixed, Scientific
and General styles) and the `f32`/`f64` `DisplayFormat` and
`StaticFormatValue` conformances in `format.buk`, under decision FB5. They are
the single float output owner. M4 builds on them: it may replace their digit
cores (Ryu for shortest output) and restructure or move them (into
`Std.Kernel.Floats`, or Std.Text), but whatever it moves it deletes at the old
symbol in the same milestone, after a DIF run of the new code against the
landed output. It never adds a second float formatter beside them.

Owners:
- `lib/Std.Kernel`: the landed `Std.Kernel.FloatText` and the float
  conformances of `format.buk` (above); new internal `Std.Kernel.Floats`, the generated
  `Std.Kernel.FloatTables`, the generated `f32`/`f64` shells in
  `Std.Kernel.Scalars`, and `Iterator.Sum` in the root module;
- `tools/generate-float-tables.ps1`;
- `tools/generate-float-oracle.ps1` and `tests/data/float/` (test oracles);
- `lib/Std.Testing` (`Expect.Approx`).

**Signature table.**

```buk
// Std.Kernel.Scalars (generated shells over the Std.Kernel.Floats cores):
conform f32 to DisplayFormat;
conform f64 to DisplayFormat;
conform f32 to Debug;
conform f64 to Debug;
conform f32 to FormatWith;
conform f64 to FormatWith;
// The static Parse member that STD-CORE-001 M4 gives every integer head:
//   f32.Parse(text: StringView): f32 fails NumberParseError
//   f64.Parse(text: StringView): f64 fails NumberParseError

// Std.Kernel: f32 and f64 conform to the exported sealed Summable that
// STD-CORE-001 M5 declares for Iterator.Sum.

// Std.Testing, a member of the Expect namespace:
export func Approx(expected: f64, actual: f64, tolerance: f64) fails TestError;
```

**Design.**
1. **Fields.** Every core works on `ToBits`/`FromBits` patterns, through
   non-generic cores over `u64` with an `f32`/`f64` format descriptor.
   - Clinger's powers of ten are built from exact `u64` bit constants, so no
     float constant is needed whatever FLOAT-001 decided about float
     constants.
   - Every threshold and bias is a named constant (D5).
2. **Shortest output** (Ryu; Adams, PLDI 2018) for `f64` and `f32`, with
   `MultiplyWide` for the 128-bit products.
   - **Display rule** (FB5, landed and decided; SR19 adopts it). With
     shortest digits d₁…dₖ and decimal exponent x (value = d₁.d₂…dₖ × 10^x,
     not Ryu's last-digit exponent), Display writes plain notation when
     −4 ≤ x < 16 and scientific notation otherwise.
   - **Chosen forms** (exactly the landed output):
     - The exponent keeps an explicit sign and has no padding: `1e+16`,
       `1.5e-7`.
     - An integral value has no fraction: `100`.
     - `g` and `.Ng` follow C `%g`: N significant digits (default 6, zero
       normalized to 1), scientific when the exponent of the value rounded to
       N digits is below −4 or at least N, plain otherwise; trailing zeros are
       removed.
     - Non-finite values are written as the landed renderer writes them
       (`inf`, `-inf`, `nan`).
   - The ECMAScript window (−6 ≤ x < 21, `1e21`) of the 7 October draft is not
     adopted. Changing the output is a proposed amendment of FB5 and SR19
     that needs explicit owner ratification.
   - **Debug equals Display.** Every non-NaN value round-trips through Parse.
   - **Buffer.** The text is built in a `ShortestTextBytes` (32) stack buffer.
     The width is known before the first write, so padding needs one pass.
3. **Exact output** (Dragon4; Steele and White 1990) for `{x:.p}`, `{x:e}`
   with precision, and `{x:E}` with precision.
   - It uses a fixed big integer of 40 32-bit limbs (1,280 bits, Rust's
     `Big32x40`).
   - Rounding is to nearest, ties to even, on the exact binary value.
   - Significant digits go into a `MaximumExactDigits` (1,024) stack buffer:
     no `f64` has more than 767 significant decimal digits. Leading and
     trailing zeros are counted, not stored.
   - Any static precision works with no cap and no allocation; digits past the
     exact expansion are zeros.
   - **Fast path.** An integral value below 2^53 skips Dragon4: the integer's
     digits, then zeros.
4. **Float specs** (the M3 table).
   - **Sign.** `+` writes `+` for non-negative values, including `+0` and
     `+inf`.
   - **`0`.** Zeros after the sign, for finite values. A non-finite value pads
     with the fill.
   - **Exponent forms** (as landed). `e` and `E` without precision use C's
     default precision of 6 with a signed exponent (`1.500000e+0`,
     `1.500000E+0`). With `.p` they write p mantissa fraction digits
     (`{1.25:.2e}` is `1.25e+0`).
   - **Fixed precision.** `.p` alone writes fixed notation with p fraction
     digits; `.0` writes no point.
   - **Alignment.** Numbers are right-aligned by default.
5. **Parsing** (SR19).
   - **Grammar:**
     `[+|-] ( digits [ "." [digits] ] | "." digits ) [ (e|E) [+|-] digits ]`,
     or `[+|-] ( inf | infinity | nan )` in any case.
     - Digits are ASCII 0–9.
     - There are no `_` separators, no hex floats and no surrounding
       whitespace.
     - The parsed NaN is the canonical quiet NaN with the given sign.
   - **Scan.** Up to 19 significant digits go into a `u64` mantissa w. The
     scan keeps the decimal exponent q, saturating, and a flag set when
     nonzero digits were truncated.
   - **Clinger fast path** (tech #50), only for a mantissa that was not
     truncated:
     - `f64`: mantissa at most 2^53 and |q| at most 22;
     - `f32`: mantissa at most 2^24 and |q| at most 10, evaluated in `f32`
       arithmetic.
   - **Eisel–Lemire** (Lemire 2021; tech #64) uses a generated table of 128-bit
     truncated powers of five for q in [−342, 308]. A truncated mantissa w is
     tried as w and as w + 1, and accepted when both round alike (fast_float).
   - **Big-decimal fallback.** Otherwise the fallback runs over a fixed
     768-digit decimal (Rust `dec2flt`'s slow path). Digits past the 768th fold
     into a sticky flag, which is enough to round every `f64` correctly. No
     allocation for any input length.
   - **Results.** They are correctly rounded. Overflow gives ±infinity
     (`1e999` is `inf`); underflow gives a subnormal or ±0. `-0` parses to
     negative zero.
   - **Errors** use STD-CORE-001's `NumberParseError { Kind, Index }`:
     - `Empty`: the text has no digits (`""`, `"+"`, `"."`), Index 0;
     - `InvalidDigit`: the Index of the first byte that cannot continue a
       number, or `ByteLength` when the text ends inside one (`"1x"` → 1,
       `" 1"` → 0, `"1.2.3"` → 3, `"infx"` → 3, `"1e"` → 2, `"infin"` → 5).
     - Floats never report `OutOfRange`.
6. **Tables.** `tools/generate-float-tables.ps1` computes the Ryu tables (`f64`
   128-bit, `f32` 64-bit multipliers) and the Eisel–Lemire table with exact
   `BigInteger` arithmetic, as named constant tables in
   `Std.Kernel.FloatTables`. Std lint's freshness rule covers them, as it
   covers the Unicode tables.
7. **Sum.**
   - Integer `Sum` keeps STD-CORE-001 M5's checked addition.
   - Float `Sum` starts from the first item: an empty iterator gives `+0.0`, a
     single item gives itself (`-0.0` survives), and the rest adds with IEEE
     addition in iteration order. It has no compensation.
8. **`Expect.Approx`** (plan §11: `Expect.FloatApprox` becomes `Approx`).
   - It passes when |expected − actual| ≤ tolerance × max(1, |expected|). One
     tolerance covers absolute closeness near zero and relative closeness
     elsewhere. This is the contract STD-DATA-001's draft states; the two
     specs keep one definition.
   - An infinity passes only against the same infinity. A NaN on either side
     fails.
   - A negative or NaN tolerance panics with a static reason.
   - The failure message shows all three values through Debug.
   - `f32` callers widen with the exact `f64.From`.
9. **`_fltused`.** A native Windows test program that formats and parses `f64`
   links against the toolset-discovered `_fltused` provider (SR10) and runs.

**Compiler work.** None. The bit conversions landed with FLOAT-001 (see "Needs with no
plan row").

**Deletes.** Every landed `Std.Kernel.FloatText` symbol or float conformance
body that M4 replaces or moves, by symbol, in this milestone; a structural test
finds one float output owner. testing.md's `Expect.FloatApprox` spelling
(plan §11).

**Migration.** Float text exists since INTERP-001 (FB5). M4 keeps its output
byte for byte: a DIF run compares the new code with the landed renderer over
the EXH sample and the oracle before the old symbols are deleted. The
interpolation float corpus (`tests/corpus/run/interpolation/`, including
`notation-thresholds.buk` and `static-presentations.buk`) migrates with the
M3/M4 script; its expected outputs do not change.

**Landable.** Yes. At the boundary:
- one float output owner and one float parser exist;
- the acceptance rows marked [M4] hold.

Fallback boundary (W4): items 1–4 (output) first; items 5–9 next.

## Out of scope

- **Locale and dynamic formatting.**
  - Locale-aware formatting, parsing, collation and Turkic folding
    (`Std.Globalization`).
  - Runtime format strings.
  - Dynamic width and precision.
- **Owned elsewhere.**
  - Temporal `iso` conformances (STD-DATA-001 M3) and random floats
    (STD-DATA-001 M4).
  - UTF-16 and WTF-8 transcoding: STD-CORE-001 M4, under tech #5's round-trip
    contract.
  - WTF-8 concatenation, OsString and Path text, and their `Lossy` display:
    STD-PLATFORM-002.
  - String's `Eq`, `Ord`, `Hash`, `Key` and `OrderedKey`: STD-MEMORY-001 and
    STD-COLLECTIONS-001.
  - IO buffering (STD-PLATFORM-002), the interpolation compiler (INTERP-002)
    and the float types (FLOAT-001).
- **Not now.**
  - Word, sentence and line breaking, bidi, and grapheme-aware editing beyond
    iteration.
  - ASCII case-conversion transforms (API E3).
  - Pretty Debug (`#?`), hex floats and digit separators in parsed numbers.
  - SIMD for UTF-8, ASCII or Unicode. The cores keep a shape that a SIMD
    specialization can replace.
  - Dragonbox, Ryu-printf and Grisu-exact (tech #64: keep the interfaces
    swappable).

## Acceptance

The absorbed acceptance rows are inputs:

| Absorbed spec | Its acceptance row | Here |
| --- | --- | --- |
| STRING-001 | String has the view operations by forwarding | 1 |
| STRING-001 | a live builder `AsView` blocks `Append` and `Build` | 5 |
| STRING-001 | `Build` transfers storage without copying | 5 |
| STRING-001 | UTF-8 boundaries, `SliceBytes`, empty separator, `Lines`, lending iterators | STD-CORE-001 M4 (StringView), reused here through 1 |
| UNICODE-001 | invalid UTF-8 rejected with the right position | STD-CORE-001 M4; row 3 reuses it for owned bytes |
| UNICODE-001 | grapheme boundaries pass the Unicode test data | 15 |
| UNICODE-001 | ASCII and Unicode caseless comparisons follow the laws | 12, 17 |
| BYTES-001 | reads at the exact end, one past it, and of length zero | 8 |
| BYTES-001 | a failed read leaves the cursor unchanged | 8 |
| BYTES-001 | a `ReadSpan` view blocks mutation of the buffer | 8 |
| BYTES-001 | the mutable byte owner (`OwnedBuffer`) | 6, through ByteBuilder |
| PARSE-001 (float half) | correctly rounded parsing on hard cases (halfway, subnormal, 17-digit) | 27 |
| PARSE-001 (float half) | shortest and fixed-precision formatting that round-trips | 25, 26 |

1. [M1] A String receiver reaches `Split`, `StartsWith`, `Contains`, `Find`,
   `Lines` and `Trim` through `TextSource`, with no `.AsView()`. Results and
   borrow relations equal the StringView forms (COR run and fail).
   `runes.Collect[String](in:)` builds the same text as writing each Rune; for
   ASCII input with an exact `SizeHint` it reserves once (STR).
2. [M1] `view.ToOwned(in:)` and `String.Clone` allocate once and copy with one
   `llvm.memcpy`, and empty text allocates nothing (STR). The static
   `String.ToOwned` is gone.
3. [M1] `String.FromBytes(take bytes)` validates once and transfers the
   backing: zero allocations and no memcpy (STR). Invalid bytes fail
   `Rejected[OwnedBytes, Utf8Error]` holding the same bytes. `try` propagates
   `Utf8Error` (SR31).
4. [M1] `String.ReplaceAll`:
   - matches are non-overlapping, left to right, and the result is exact;
   - exactly one allocation, none for an empty result (STR);
   - an empty pattern panics with its static reason (ISO);
   - an allocation failure leaves nothing allocated (FI).
5. [M1] StringBuilder:
   - `Write` and the TextWriter defaults `WriteRune`, `WriteLine`, `Print` and
     `PrintLine` append exactly, with one memcpy per `Write` (STR);
   - an allocation failure leaves the contents unchanged (FI);
   - `Truncate` fails `TextBoundaryError` at a non-boundary and past the end;
   - `Build` is noalloc and transfers the backing (STR);
   - a live `AsView` blocks `Write`, `Truncate`, `Clear` and `Build` (COR fail).
6. [M1] ByteBuilder:
   - `Write` appends every byte and returns its count, or fails with the
     builder unchanged;
   - `WriteByte`, and `WriteInteger` for every width in both orders;
   - `AsMutableSpan` edits in place;
   - `SpareCapacity` then `CommitSpare` appends bytes filled through the spare
     region with no copy (STR), and a `count` past the region panics (ISO);
   - `Truncate` past `Count` panics (ISO);
   - `Build` transfers to OwnedBytes with no copy (STR);
   - a live `AsSpan` or `AsMutableSpan` blocks growth (COR fail).
7. [M1] OwnedBytes: `Count`, `IsEmpty` and `AsSpan`. `Eq`, `Ord` and `Hash`
   are bytewise through the `bcmp`/`memcmp` paths. `Clone` is one memcpy.
8. [M1] ByteReader:
   - reads at the exact end, one past it, and of length zero behave as
     specified, and a failed read leaves `Position` unchanged;
   - `ReadInteger` round-trips with `WriteInteger` for every width in both
     orders (EXH over every `u8` and `u16` value; PROP wider);
   - a span from `ReadSpan` blocks mutation of its source (COR fail);
   - the Reader conformance copies `min(Remaining, count)` bytes.
9. [M1] ByteWriter:
   - writes within capacity;
   - a write that does not fit fails `CapacityError` and writes nothing;
   - `Written` is the written prefix;
   - its target cannot be used while it lives (COR fail);
   - `writer.AsText().Print($"…")` into a fixed stack buffer allocates nothing
     (STR).
10. [M1] Std.IO:
    - `ReadUpTo`, `ReadExact`, `WriteAll` and `AsText` are members of every
      Reader and Writer, including a MustDrop reader;
    - short reads, zero progress, end of input and writer failures keep their
      documented contracts;
    - the free functions are gone, and `Copy` behaves as before.
11. [M1] Utf8Writer:
    - text written through `writer.AsText()` reaches the byte writer as the
      same UTF-8 bytes, with one `WriteAll` per text `Write`;
    - the failure is `WriteAllError[W.Error]`;
    - using the writer while its adapter lives is rejected (COR fail).
12. [M1] Ascii:
    - the four comparisons fold only A–Z (EXH over every byte pair, against
      a byte-by-byte model);
    - `CanonicalIgnoreCase` and `AsciiFoldedString` satisfy the Eq, Ord, Hash
      and Key laws, and a borrowed `StringView` lookup allocates nothing
      (PROP, STR).
13. [M1] Migration complete:
    - every Greenfield search returns zero in `lib/`, `dogfood/`, `tests/` and
      `std/`;
    - the full suite's outcomes are unchanged;
    - Rift, Weave and bsum build and pass.
14. [M2] Data identity:
    - the generated tables are fresh;
    - `UnicodeDataIdentity` names the version and the inputs, generator and
      tables digests;
    - a changed input byte or a hand edit fails the freshness rule (HAR);
    - `bukc explain unicode` prints the identity, and a source-free consumer
      sees the same constants.
15. [M2] Graphemes:
    - `Graphemes` and `GraphemeIndices` pass every line of
      `GraphemeBreakTest.txt`, including GB9c, on both lanes;
    - the ASCII fast path agrees with the state machine (EXH: every ASCII byte
      pair, and every ASCII byte followed by each Extend, ZWJ and SpacingMark
      class representative).
16. [M2] Normalization:
    - every line of `NormalizationTest.txt` passes for `Normalize` and
      `Normalized` in all four forms, including Part 1's identity for every
      scalar the file does not list;
    - `IsNormalized(x, f)` equals `Normalize(x, f) == x` over the same data;
    - `EqualsNormalized` equals a comparison of the materialized forms;
    - runs of 1,000 or more non-starters with mixed classes give the result of
      an allocating reference normalizer in the test overlay, without
      allocating (STR).
17. [M2] Case:
    - `CaseFold` and `CaseFolded` apply the C and F mappings and never T
      (U+0130 folds to `i` followed by U+0307, `ß` to `ss`, U+FB03 to `ffi`);
    - `EqualsCaseFolded`, `CompareCaseFolded` and `ContainsCaseFolded`
      (including a match inside an expansion) agree with the materialized folds
      (PROP);
    - `EqualsCaseless` implements D145 (U+00C5, `A` + U+030A and U+212B are
      caselessly equal);
    - `UnicodeCaselessString` satisfies the Eq, Ord, Hash and Key laws, and a
      borrowed lookup allocates nothing.
18. [M2] Properties:
    - `IsAlphabetic`, `IsNumeric` and `IsWhiteSpace` equal an independent
      reader of the pinned files for every scalar (EXH, DIF);
    - Kernel's `Trim` set equals `White_Space`.
19. [M2] `DisplayWidth` and `Padded`:
    - the fixture matrix for each profile equals the named reference, apart
      from listed differences: CJK, Ambiguous, emoji presentation, VS15 and
      VS16, ZWJ sequences, regional-indicator pairs, combining marks,
      controls and default ignorables;
    - `Padded` fills exactly to the cell count, writes nothing extra when the
      text is already as wide or wider, and never truncates;
    - every Std.Unicode function except the three materializers allocates
      nothing (STR).
20. [M3] Integer specs:
    - every form of the rule table is exact for every width, including the
      minimum and maximum of each, two's-complement radix text of negative
      values, `#` prefixes, `0` after sign and prefix, a multi-byte fill and
      every alignment;
    - padding counts Unicode scalars;
    - Rune, bool, StringView and String pad in one pass;
    - a user DisplayFormat type pads through the generic route (COR run).
21. [M3] The static rule matrix diagnoses each rejected combination at its
    placeholder, including float operands through FLOAT-001's types (COR
    fail).
22. [M3] Every type in the Debug sweep writes its stated form, including
    `{v:?}` with padding, MustDrop payloads and nested containers.
23. [M3] Hex and Binary are deleted:
    - every caller uses `{v:x}` or `{v:b}`, and unsigned output is unchanged;
    - no `Formatter[T]` remains in any owner;
    - T1, T2 and T3 record their SR17 amendment.
24. [M3] The logger example:
    - it compiles and runs from source and source-free (COR, SF);
    - the queued form requires `String.Format`;
    - storing a borrowed format value past its capture is rejected (COR fail).
25. [M4] Shortest output:
    - every finite `f32` Display round-trips through `f32.Parse` and is
      shortest: no string with one digit fewer round-trips (EXH sample in S3;
      the full 2^32 sweep is a recorded qualification run);
    - so do 10^6 random `f64` values and the edge set: subnormals, extremes,
      powers of two and ten, halfway cases, and 2^53 ± k (DIF);
    - the FB5 Display boundaries (x = −5, −4, 15, 16), `-0`, `inf`, `-inf`,
      the landed `nan` and the signed exponent form hold;
    - the landed outputs of `tests/corpus/run/interpolation/static-presentations.buk`
      and `bare-defaults-and-maximum-precision.buk` are preserved byte for
      byte;
    - Debug equals Display.
26. [M4] Exact output:
    - precision and exponent forms equal the exact oracle and the C library's
      `printf` (DIF): glibc, and Windows UCRT from Windows 10 2004, which
      rounds exactly representable ties to even (tech #37);
    - any precision up to 10^4 allocates nothing (STR).
27. [M4] Parsing:
    - correctly rounded on the vendored parse-number corpus subset;
    - equal to the C library's `strtod` on random decimal strings (DIF);
    - the named cases exercise each path: Clinger with the `f64` and `f32`
      bounds, Eisel–Lemire including the w/w+1 fallback, and the big decimal;
    - overflow gives ±infinity and underflow gives a subnormal or ±0;
    - `inf`, `infinity` and `nan` parse in any case, with a sign;
    - the malformed matrix fails `NumberParseError { Kind, Index }` exactly;
    - a 10^4-digit input allocates nothing.
28. [M4] The float `FormatWith` forms (sign, `0`, width, fill, alignment,
    precision, `e`, `E`) match the rule table. A non-finite value is never
    zero-padded.
29. [M4] `Sum` and `Expect.Approx`:
    - float `Sum` gives `+0.0` for an empty iterator, the item itself for one
      item, and left-to-right IEEE sums otherwise; integer `Sum` is unchanged;
    - the `Expect.Approx` matrix holds: NaN, infinities, the inclusive
      boundary near zero and at large magnitudes, and an invalid tolerance
      (ISO).
30. [M4] The Windows `_fltused` link test passes (NAT).
31. [all] Coverage:
    - a source-free consumer uses every new export through `.bki` (SF);
    - every export has a doc comment whose example runs as a doc-test (DOC);
    - every row runs on both lanes with no silent skip.
32. [all] bsum's golden tests cover each landing's flagship change.
33. [all] Ledger rows change only with the evidence tests named in the
    receipt.

## Test plan

Every new F# test file gets its `development/test-affinity.json` rule. Heavy
rows run a fixed S3 sample; the full sweep is a recorded qualification run
(SR3).

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT | String, StringBuilder, ByteBuilder and OwnedBytes members: behavioral, negative and boundary cases (1–7) | both |
| T2 | COR fail | builder views across `Write`, `Truncate`, `Clear` and `Build`; ByteBuilder views across growth; a ByteWriter target used while the writer lives; a ReadSpan source mutated; a writer used while its Utf8Writer lives (5, 6, 8, 9, 11) | both |
| T3 | FI + STR | FailingAllocator on every allocating path; CountingAllocator counts for Clone, ToOwned, FromBytes, Build, ReplaceAll and Create(0); one-memcpy IR for the named write paths (2–6) | both |
| T4 | EXH + PROP | cursor reads and writes at the boundaries; integer round trips (every `u8` and `u16` value, random wider values with recorded seeds) (8, 9) | both |
| T5 | UNIT | Std.IO defaults with scripted readers and writers: short reads, zero progress, errors, a MustDrop reader; Utf8Writer over ByteBuilder, ByteWriter and a failing writer (10, 11) | both |
| T6 | EXH + PROP | Ascii over every byte pair; AsciiFoldedString laws and borrowed lookup (12) | both |
| T7 | ISO | static Panic reasons: empty `ReplaceAll` pattern, `ByteBuilder.Truncate` past `Count`, invalid `Approx` tolerance (4, 6, 29) | both |
| T8 | COR run | one paved call site per new public type (SR26 API shape) | both |
| T9 | SF | M1 types through `.bki`, including hostile summaries | both |
| T10 | EXH | `GraphemeBreakTest.txt` and `NormalizationTest.txt`, every line, including Part 1's identity over every unlisted scalar (15, 16) | both |
| T11 | EXH + DIF | properties and base widths of every scalar against an independent F# reader of the pinned files (18, 19) | both |
| T12 | UNIT + PROP | case folding matrix, comparisons against materialized folds, D145 cases, UnicodeCaselessString laws, the White_Space cross-check (17, 18) | both |
| T13 | UNIT | quick-check Maybe paths, K forms, over-long runs against the allocating reference normalizer (16) | both |
| T14 | UNIT | DisplayWidth fixtures per profile; `Padded` at, below and above the cell count (19) | both |
| T15 | LINT + HAR | Unicode and float table freshness; a stale table is rejected (14) | Windows |
| T16 | STR | Std.Unicode functions allocate nothing; the named ASCII loops load no trie table; Normalize of normalized text is one allocation and one memcpy (16, 19) | both |
| T17 | SF | Std.Unicode and its identity through `.bki`; `bukc explain unicode` (14) | both |
| T18 | COR run | the integer, Rune, bool and text spec matrix; the generic padding route; Debug with padding (20, 22) | both |
| T19 | COR fail | the static rule matrix, including float operands (21) | both |
| T20 | UNIT | Debug sweep forms (22) | both |
| T21 | COR run + SF | the logger example, the queued form, and the rejected stored format value (24) | both |
| T22 | STR | zero allocations for every M3 format path into `Output`; bounded stack for a width of 10^6 (20) | both |
| T23 | EXH | `f32` shortest round trip and minimality: S3 runs every 256th bit pattern plus the edge set; the full 2^32 sweep is a recorded qualification run (25) | both |
| T24 | DIF | `f64` shortest: 10^6 random values (S3; 10^9 in qualification) plus the edge set, through our parser and the C library's `strtod` (25) | both |
| T25 | DIF | exact output against the vendored exact oracle (built with `BigInteger` arithmetic, never the algorithms under test) and the C library's `printf` through P/Invoke: glibc on Linux; `ucrtbase.dll` on Windows only when the host build is at least 19041 (older UCRT rounds ties away from zero), otherwise the vendored oracle alone (26) | both |
| T26 | DIF | parsing against a pinned subset of the parse-number-fxx-test-data corpus (Nigel Tao), stored with its SHA-256 manifest and license; the exact oracle; and the C library's `strtod`. The full corpus is a recorded qualification run (27) | both |
| T27 | UNIT | path coverage through the overlay's `internal` path classifier; the malformed matrix with exact `{ Kind, Index }` (27) | both |
| T28 | UNIT | float Display, Debug and FormatWith forms; Sum; `Expect.Approx` (25, 28, 29) | both |
| T29 | NAT | the `_fltused` link test (30) | Windows |
| T30 | STR | zero allocations for float output at any precision and for a 10^4-digit parse; Ryu and Eisel–Lemire use one 128-bit `MultiplyWide` (26, 27) | both |
| T31 | DOC | every export's doc example (31) | both |
| T32 | COR run | bsum golden tests per landing (32) | both |
| T33 | MEAS | the rows under Performance evidence | Windows, Linux |
| T34 | LINT | numeric policy, `[unsafe] modules`, doc coverage and export coverage for Std.Text, Std.IO, Std.Unicode and the new Kernel modules | both |

## Review surfaces

Each landing is reviewed on all three surfaces, applied to the milestones it
contains. Each reviewer checks specification alignment, strategic
maintainability and test adequacy within the surface.

1. **API, ownership and borrow semantics.**
   - The signature tables against SR17, SR32, SR33 and SR34, the charter and
     the source profile's API rules.
   - Receivers, failure domains (`Rejected`, `EndOfInput`, `CapacityError`,
     `WriteAllError`), relation facts (builder views, cursor loans, the
     Utf8Writer loan, `.StableShared` items) and SR18.
   - The spec rule table and the Debug forms.
   - The completeness and exactness of the migration and rename lists.
   - The flagship and doc examples as paved Buk.
2. **Algorithms, data and conformance evidence.**
   - The Unicode generator, inputs, identity and tables; UAX #29 with GB9c;
     UAX #15 streaming with the multi-pass path; D145; the property and width
     rules.
   - Ryu, Dragon4, Clinger, Eisel–Lemire and the big decimal against their
     references.
   - The oracles' independence, conformance coverage (no skipped line),
     DIF/EXH/PROP design and the S3 samples.
3. **Unsafe, performance, platforms and greenfield.**
   - Every unsafe block in `Std.Text` and its stated invariant;
     `[unsafe] modules`; bulk primitives in place of element loops.
   - The STR gates and the MEAS programs; noalloc facts; the stack bounds of
     every fixed buffer.
   - Both lanes, the C-library DIF lane facts and `_fltused`.
   - Freshness gates and the harness registration; the deletion inventory and
     zero stale references; the ledger and identity delta; compile-time and
     suite-time records.

## Greenfield

- **Adds:**
  - final String (with `FromBytes`, `ReplaceAll` and `FromIterator[Rune]`),
    StringBuilder, ByteBuilder (with spare-capacity filling) and OwnedBytes;
  - `Ascii` and `AsciiFoldedString`;
  - the Std.IO protocol defaults, Utf8Writer, ByteReader, ByteWriter,
    `ByteOrder` and `EndOfInput`;
  - the `Buk.Std.Unicode` package with its generator and pinned inputs,
    including `Unicode.Padded` for terminal columns;
  - `bukc explain unicode`;
  - FormatWith for integers, Rune, bool and text, and the Debug sweep;
  - float Display, Debug, FormatWith and Parse;
  - the float table generator and oracles;
  - float `Sum` and `Expect.Approx`.
- **Deletes:** the M1 and M3 inventories by symbol.
  - Code: `AppendText`, `AppendBytes`, the static `String.ToOwned`, String's
    inherent `StartsWith` and `Contains`, `StringBuilder.Append`,
    `ByteBuilder.Append`, `AppendByte` and `AppendText`, the free `WriteRune`,
    the free `ReadUpTo`, `ReadExact` and `WriteAll`, `HexText`, `BinaryText`,
    `Hex` and `Binary`.
  - Design text: `AppendRune`, builder `Abandon`,
    `OwnedBuffer`, `Formatter[T]`, `Display.Width`, `StringView.Graphemes`
    and the `into:` overloads.
- **Stale references that must reach zero.** Search `lib/`, `dogfood/`,
  `tests/`, `std/` and `language/`:
  - `AppendText`, `AppendBytes`, `AppendByte`, `AppendRune`, `AppendFormat`;
  - `.Append(` in `.buk` sources;
  - `String.ToOwned(`;
  - `HexText`, `BinaryText`, `Hex(`, `Binary(`, `Octal(`;
  - `Formatter[`;
  - `OwnedBuffer`;
  - `Display.Width`, `.Graphemes()` on StringView;
  - `Normalize(` with `into:`, `CaseFold(` with `into:`;
  - `Expect.FloatApprox`;
  - imports of `WriteRune`, `ReadUpTo`, `ReadExact` or `WriteAll` as free
    functions;
  - builder `Abandon`.

## Identity and ledger delta

| Item | Change | Evidence |
| --- | --- | --- |
| Std.Kernel exports `Hex`, `Binary`, `HexText`, `BinaryText` and the free `WriteRune` | deleted from projection; the `.bki` API diff shows the removals | T18, T19, Greenfield searches |
| Std.IO `ReadUpTo`, `ReadExact`, `WriteAll` | re-keyed from module functions to default members of `Reader` and `Writer`; default-witness identity owned by Std.IO (DEFAULT-WITNESS-IDENTITY-001) | T5, T9 |
| Std.IO new exports | `Writer.AsText`, `Utf8Writer`, `ByteReader`, `ByteWriter`, `ByteOrder`, `EndOfInput` | T4, T5, T9 |
| Std.Text exports | adds `String.FromBytes`, `ReplaceAll`, `IsEmpty` and `FromIterator[Rune]`, the builder members (including `SpareCapacity` and the unsafe `CommitSpare`), `Ascii` and `AsciiFoldedString`; deletes the static `ToOwned` and the `Append*` family | T1–T9 |
| `Buk.Std.Unicode` | new Std package. It joins the Std grant set and requests no raw-FFI, trusted-primitive or authenticated-identity authority. Its identity constants are projected. | T10–T17 |
| Kernel conformances | `FormatWith` for integers, Rune, bool and StringView (M3); `f32`/`f64` DisplayFormat, Debug, FormatWith and Parse (M4); the `f32`/`f64` conformances to STD-CORE-001's `Summable`; the generated `FloatTables` | T18–T30 |
| Primitive inventory (`status/compiler-primitives.json`) | none added by this sprint. CONST-TABLE-001 and PLACE-LOAN-001 add their rows. | — |
| Trusted roles and grants | no new role; grants re-issued for the Std graph with Std.Unicode | `grants` |
| `[unsafe] modules` | Std.Memory lists `Std.Text`. Std.IO, Std.Unicode and the new Kernel modules list none. | T34 |
| `std.byte-cursors` | owner Std.Memory → Std.IO; designed-implement-later → implemented [M1], validated at sprint end with both lanes | T4, T9 |
| `std.text-output` | implemented → validated [M3]: both lanes, noalloc, Debug, specs; blockers cleared | T18–T22 |
| `std.unicode` (new row, owner Std.Unicode) | implemented [M2] → validated at sprint end | T10–T17 |
| `std.unicode-text` | blockers re-pointed: UTF-8 admission and Runes to STD-CORE-001 M4, graphemes and caseless matching to `std.unicode` | — |
| `std.parse` | integer half from STD-CORE-001 M4; validated [M4] with the float half | T23–T28 |
| `std.testing` | adds the `Expect.Approx` evidence (row owned by STD-CORE-001 and STD-DATA-001) | T28 |
| `status/language-capabilities.json` | no change. Interpolation and float rows belong to INTERP-002 and FLOAT-001. | — |
| `status/compiler-architecture.json` | no new compiler file | — |

## Performance evidence

**STR gates** (deterministic; SR3):

| Gate | Check | Milestone |
| --- | --- | --- |
| text and byte writes | `StringBuilder.Write`, `ByteBuilder.Write`, `String.Clone` and `view.ToOwned`: the O2 body has one `llvm.memcpy` and no byte loop | M1 |
| transfers | both `Build`s, `String.FromBytes` and `ByteBuilder.CommitSpare`: zero allocations, no memcpy | M1 |
| ReplaceAll | exactly one allocation; the result's `Capacity` equals its `ByteLength` | M1 |
| fixed-buffer printing | `ByteWriter` with `AsText().Print($"…")`: zero allocations; one inner `WriteAll` per text `Write` | M1 |
| accessor inlining | a consumer loop over `String.ByteLength()` and `AsView()` has no call at O2 (INLINE-CAPSULE-001) | M1 |
| Unicode noalloc | every function except `Normalize`, `CaseFold` and `CanonicalCaseless` allocates nothing, including on 1,000-mark runs | M2 |
| Unicode ASCII path | the named ASCII loops in segmentation and width load no trie table | M2 |
| normalized input | `Normalize` of normalized text: one allocation, one memcpy | M2 |
| format paths | integer, Rune, bool and text FormatWith and every Debug conformance into `Output`: zero allocations; a width of 10^6 uses a bounded stack chunk | M3 |
| float paths | Display, FormatWith at any precision up to 10^4, and Parse of a 10^4-digit input: zero allocations | M4 |
| wide multiply | the Ryu and Eisel–Lemire cores use one 128-bit `MultiplyWide` per product, with no software long multiplication | M4 |

**MEAS rows** (plan §10; STD-HARNESS-001's pinned baselines; recorded at O2,
read by the owner, never a gate):

| Row | Program | Baseline |
| --- | --- | --- |
| UTF-8 owned text | `String.FromBytes` over 1 MiB of mixed-script text; `StringBuilder.Write` of 16-byte and 4 KiB pieces | Rust `str::from_utf8`, `String::from_utf8`, `String::push_str` |
| Integer text | `{n}`, `{n:>12}` and `{n:#x}` for random `u64` and `i64` into a StringBuilder | Rust `itoa` |
| Float text, output | Display of random `f64` and `f32`; `{x:.6}`; `{x:e}` | `ryu`; glibc `printf` (Linux) |
| Float text, parsing | `f64.Parse` of shortest strings, 17-digit strings and long mantissas | `fast-float`; glibc `strtod` (Linux) |
| Unicode | `Graphemes` over mixed text (ASCII, CJK, emoji ZWJ, Indic); `Normalize` NFC and NFD; `IsNormalized`; `CaseFold`; `EqualsCaseless`; `DisplayWidth` | ICU4X, `unicode-segmentation` |

**Records** per landing:
- compile time: Std cold build including Std.Unicode, and bsum warm;
- suite time;
- numeric-policy session imports before and after (SB15). Above 85% of the
  limit stops the sprint (plan §13).
- table bytes of Std.Unicode and `Std.Kernel.FloatTables`.

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass.

## Flagship use

Each landing carries its bsum change (P3):
- `dogfood/bsum/` code;
- golden tests in the dogfood test class;
- `README.md` and `PAIN-POINTS.md`.

The stage-3 contract (FLAGSHIP-001: the `--columns` report with count, minimum,
maximum, sum and mean, its diagnostics and exit statuses) is recorded as the
next proposed F-series decision in the M2 landing.

- **M1.**
  - Each table row is assembled in a `StringBuilder` with `Write` and written
    with one console `Write`.
  - `WriteName` uses `writer.WriteRune`.
- **M2.** `bsum --columns [--csv | --tsv] <file>` takes the first line as the
  header naming the columns.
  - It prints one row per column: the name, then the count of non-empty
    fields.
  - The header must be valid UTF-8 (`String.FromBytes`); otherwise it reports
    the file and exits 1.
  - The name column is as wide as the widest name by
    `Unicode.DisplayWidth(name, .Narrow)`. Each row displays
    `Unicode.Padded(name, widest, .Narrow)`, then the count. CJK and emoji
    headers stay aligned with no padding helper in bsum.
  - Field bytes that straddle the 4,096-byte reads collect in a reused
    ByteBuilder. Memory stays bounded by the longest field.
- **M3.**
  - Every bsum message is one `PrintLine($"…")`. A `--columns` row becomes
    `output.PrintLine($"{Unicode.Padded(name, widest, .Narrow)}  {count:>10}")`.
  - The stage-0 table's numeric columns use static right-aligned specs
    (`{counts.Lines:>10}`). `DecimalWidth` and `WriteSpaces` are deleted, so
    no hand-written padding helper remains (STD-QUALIFY-001's formatted-output
    criterion).
  - Pain point 10 closes. A data-dependent width (`{value:>width}` with a
    runtime width) is not designed; it is filed for the owner as a proposed
    decision.
- **M4.** `--columns` adds numeric statistics (STD-QUALIFY-001's
  number-parsing criterion).
  - A column is numeric when its first non-empty data field parses with
    `f64.Parse`.
  - For a numeric column it prints the count of parsed fields, their minimum
    and maximum (FLOAT-001's `Min` and `Max`), their sum (`Sum` over the
    parsed values) and their mean (`{mean:>14.3}`).
  - A later non-empty field of a numeric column that fails to parse is
    diagnosed: bsum reports the first such field per column on stderr with
    its line and the `NumberParseError` kind and index, leaves it out of the
    statistics, and exits 1.
  - Pain point 11's float half closes; group-by waits for STD-COLLECTIONS-001.

## Adoption list

**Stand-ins created:**
- **Generators.**
  - `tools/generate-unicode.ps1` stands in for typed-meta table generation
    over declared, hashed inputs (`std/text-unicode.md`). It goes on the
    adoption list of META-BUILD-001.
  - `tools/generate-float-tables.ps1` stands in for a computed constant table
    and goes on the adoption list of META-MEMORY-001.
- **Literal tables** emitted for CONST-TABLE-001 stand in for computed tables
  (META-MEMORY-001).

**Stand-ins removed:**
- the static `String.ToOwned` (Foundation spelling note; DECL-VIEWS-001's
  adoption list);
- the free `WriteRune` (T3, DEFAULT-WITNESS-IDENTITY-001);
- the `lib/` write sequences on INTERP-002's adoption list (M3);
- bsum pain point 8 (with STD-CORE-001), pain point 10 and the float half of
  pain point 11.

TEXT-DEBUG-001's adoption item (a `FormattedText` value for the formatting
cores) is closed by STD-CORE-001 M4's integer core. M3 extends that core and
adds no second shape.

## Exit and stop conditions

- **Landable boundaries.** After M1, M2, M3 and M4, plus the W4 fallback
  boundaries named in M1, M2 and M4.
  - Each landing is a full slice: tier-C review on the three surfaces, an S3
    receipt and `land -Rebase`.
  - The pre-review after M1 also reviews the signature tables of M2–M4.
- **W4.** After two final review rounds, or 12 hours on one milestone, the
  sprint lands its finished boundary. The rest continues under this spec as
  the next landing.
- **Missing mechanism.** A missing readiness mechanism stops the affected
  milestone or step before production edits, with the blocker recorded:
  CONST-TABLE-001, PLACE-LOAN-001, an INTERP-002 item, or FLOAT-001's bit
  conversions.
  - The repair goes to the owner.
  - Never use a `match`-encoded table, a closure as a borrow carrier, a runtime
    spec parser or a float constant workaround.
- **Unicode conformance.** A failing line of a Unicode conformance file stops
  M2. No line is skipped or special-cased.
- **Float correctness.** A float result that differs from the exact oracle
  stops M4. Trace the algorithm against its reference; never patch an input.
- **Repeated failures.** After two similar failures, trace the facts and
  change the hypothesis (plan §7.11).
- **Capacity.** Session imports above 85% of the limit stop the sprint (plan
  §13).
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- **Std owners.**
  - `std/text-unicode.md`:
    - String, the builders and `TextSource`;
    - `ReplaceAll` and `FromBytes`;
    - Ascii in Std.Memory;
    - the Std.Unicode section: graphemes, `Normalized`/`Normalize`,
      `CaseFolded`/`CaseFold`, caseless matching, properties, width rules,
      profiles and `Padded`, data identity and the generator.
  - `std/formatting.md`:
    - the sink sentence (API A6) and `AsText`;
    - the spec rule table and padding semantics;
    - the radix rule;
    - the float Display and spec forms;
    - the Debug forms;
    - the implemented subset without Hex and Binary.
  - `std/foundation-api.md`:
    - the String, StringBuilder, ByteBuilder and OwnedBytes blocks;
    - Ascii;
    - the Unicode block, `DisplayWidthProfile` and `Grapheme`;
    - Reader and Writer with their defaults, and the cursors;
    - `FormatWith` in place of `Formatter[T]`;
    - the spelling notes and convenience amendments.
  - `std/memory-storage.md`: the byte paragraph, with `OwnedBuffer` folded,
    the cursors in Std.IO, a fixed-capacity ByteWriter and `EndOfInput`; and
    the `ReadToken` example.
  - `std/platform-io.md`: Std.IO's defaults, Utf8Writer and the cursors.
  - `std/package-architecture.md`:
    - Std.Unicode in the Memory tier, with its modules;
    - Std.IO depending only on Kernel;
    - the Std.Memory → Std.IO edge;
    - the Kernel module table (`Floats`, `FloatTables`) and the contents of
      `Std.Text`.
  - `std/testing.md`: `Expect.Approx`, and Unicode fixtures that bind
    UnicodeDataIdentity.
- **Decision log** (proposed entries; public semantics wait for owner
  ratification):
  - the two's-complement radix rule (amends T1);
  - the `OwnedBuffer` fold into ByteBuilder;
  - the float text details within SR19 (no `+` in exponents, integral values
    without a fraction, the Debug-equals-Display rule);
  - the bsum stage-3 contract (next F-series entry);
  - dynamic format widths for the owner;
  - T1, T2 and T3 record their SR17 amendment.
- **Roadmap.**
  - STRING-001, UNICODE-001, BYTES-001 and PARSE-001: status lines naming the
    milestone that delivered each.
  - FLAGSHIP-001's stage table.
  - `dogfood/bsum/README.md` and `PAIN-POINTS.md`.
- **Status.** `status/stdlib-capabilities.json`, as in the delta table.
- **Development.** `development/test-affinity.json` rules for the new F# test
  files (the Unicode data reader and the float DIF tests).
- **Tools.** `tools/unicode/<version>/README.md` (provenance and license).
