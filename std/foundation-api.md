# Foundation API Reference

This document owns the minimum signature-level Foundation surface. Detailed
semantics remain in the linked Std topic owners; implementations do not add
aliases or hidden defaults. Async declarations below describe AT1
accepted target design; their implementation/evidence status remains in the
capability ledgers. [Runtime machinery](runtime-machinery.md) owns transitions.
Optional zero provider counts explicitly disable a capability; they do not
select an ambient allocator, pool or backend.

```rust
// Structural Eq and Ord: case-wise equality; order by case, then payload, so
// None < Some(x) and Ok(x) < Err(e). Requirements are synthesized (T: Eq, E: Eq).
// Hash for Option and Result comes with HASH-001.
@derive(Eq, Ord)
export union Option[T] { None, Some(T) }
@derive(Eq, Ord)
export union Result[T,E] { Ok(T), Err(E) }
export struct Rejected[T,E] { Value: T; Error: E; }

// Accepted consuming protocol; implementation migrates all existing consumers
// together. Implicit failure-conversion eligibility is stricter than this slot
// ceiling and is owned by language/failure.md.
export interface From[S]
{
    func From(take value: S): Self [pure, noalloc];
}

@default_noop export interface Discharge[T]
{
    func Discharge(take value: T) [noalloc, no_panic, no_trap];
}

// Discharge[T] is the single semantic fallback capability used by containers,
// runtime owners, selection, and erased storage. The compiler synthesizes its
// no-op provider only when T carries no MustDrop/resource obligation.

// Compiler-known hidden-address place capabilities. Safe source has no field
// constructor and can obtain them only from authenticated place operations.
export view struct View[T]
{
    export unsafe func FromRaw(pointer: Ptr[T]): View[T];
}
@move_only
export view struct MutView[T]
{
    export unsafe func FromRaw(pointer: MutPtr[T]): MutView[T];
    export func Get(self): T requires T: Copy;
    // Set requires an obligation-free payload; it reclaims the old storage.
    export func Set(self, take value: T);
    // Replace transfers the old payload to its caller for explicit disposition.
    export func Replace(self, take value: T): T;
}

// FromRaw is the one raw-to-safe reconstruction family. It is unsafe and
// compiler-known; it creates no ownership or retention and succeeds only with
// provenance, live backing, extent, initialization, alignment, and matching
// Look/Change authority.

export view struct Span[T]
{
    export unsafe func FromRaw(pointer: Ptr[T], count: usize): Span[T];
    export func Count(self): usize;
    export func GetChecked(self, index: usize): Option[View[T]];
    export func Iter(self): opaque Iterator;
}

@move_only
export view struct MutableSpan[T]
{
    export unsafe func FromRaw(pointer: MutPtr[T], count: usize): MutableSpan[T];
    export func Count(self): usize;
    export func GetChecked(self, index: usize): Option[View[T]];
    export func GetMutChecked(self, index: usize): Option[MutView[T]];
    export func SplitAtMut(self, index: usize): (MutableSpan[T], MutableSpan[T]);
    export func AsSpan(self): Span[T];
    export func Iter(self): opaque Iterator;
    export func Mut(change self): opaque Iterator;
}

// Designed Kernel protocol (decision SB12). Today Allocator is a compiler
// builtin interface; ALLOC-PROTOCOL-001 declares this shape in Std.Kernel.
export interface Allocator
{
    func Allocate(self, layout: Layout): Allocation fails AllocError;
    func Resize(self, change allocation: Allocation, layout: Layout) fails AllocError;
    func Reclaim(self, take allocation: Allocation);
}

@move_only
@must_drop
export struct Arena
{
    export func Create(capacity: usize, in storage: Allocator): Arena fails AllocError;
    export func Allocator(self): opaque Allocator;
    export func Child(change self): Arena fails AllocError;
    export func Mark(change self): ArenaMark;
    export func Rewind(change self, take mark: ArenaMark);
    export func Reset(change self);
    @cleanup export func Drop(take self);
}

export view struct StringView
{
    export func ByteLength(self): usize;
    export func AsBytes(self): Span[u8];
    export func FromBytes(bytes: Span[u8]): StringView fails Utf8Error;
    export unsafe func FromTrustedUtf8(bytes: Span[u8]): StringView;
    export func SliceBytes(self, start: usize, end: usize): StringView fails TextBoundaryError;
    export func ToOwned(self, in storage: Allocator): String fails AllocError;
    export func Runes(self): opaque Iterator;
    export func RuneIndices(self): opaque Iterator;
    export func Graphemes(self): opaque Iterator;
    export func GraphemeIndices(self): opaque Iterator;
    export func StartsWith(self, prefix: StringView): bool;
    export func Contains(self, needle: StringView): bool;
}

export struct String
{
    export func ByteLength(self): usize;
    export func AsView(self): StringView;
    export func AsBytes(self): Span[u8];
    export func Clone(self, in storage: Allocator): String fails AllocError;
    export func Format[T](value: T, in storage: Allocator): String fails AllocError requires T: DisplayFormat;
    export func StartsWith(self, prefix: StringView): bool [pure, noalloc];
    export func Contains(self, needle: StringView): bool [pure, noalloc];
}

export view struct Grapheme { export func Text(self): StringView; }
export struct OwnedBytes
{
    export func Count(self): usize;
    export func AsSpan(self): Span[u8];
}
export opaque AsciiFoldedString;
export opaque UnicodeCaselessString;

export struct StringBuilder
{
    export func Create(capacity: usize, in storage: Allocator): StringBuilder fails AllocError;
    export func ByteLength(self): usize;
    export func AsView(self): StringView;
    export func Append(change self, text: StringView) fails AllocError;
    export func AppendFormat[T](change self, value: T) fails AllocError requires T: DisplayFormat;
    export func AppendRune(change self, rune: Rune) fails AllocError;
    export func Build(take self): String [noalloc];
    export func Abandon(take self);
}

export struct ByteBuilder
{
    export func Create(capacity: usize, in storage: Allocator): ByteBuilder fails AllocError;
    export func AsSpan(self): Span[u8];
    export func Append(change self, bytes: Span[u8]) fails AllocError;
    export func Build(take self): OwnedBytes [noalloc];
    export func Abandon(take self);
}

export interface SimdLane { }

export struct Simd[T, const N: usize] requires T: SimdLane
{
    export func Splat(value: T): Simd[T,N] [pure, noalloc];
    export func Load(source: Span[T]): Simd[T,N] fails BoundsError;
    export func LoadPartial(source: Span[T], fill: T): Simd[T,N] [pure, noalloc];
    export func Store(self, change into: MutableSpan[T]) fails BoundsError;
    export func StorePartial(self, change into: MutableSpan[T]) [noalloc];
    export func Gather(source: Span[T], indices: Simd[usize,N]): Simd[T,N] fails BoundsError;
    export func Scatter(self, indices: Simd[usize,N], change into: MutableSpan[T])
        fails BoundsError;
}

export struct Mask[const N: usize]
{
    export func Any(self): bool [pure, noalloc];
    export func All(self): bool [pure, noalloc];
    export func Select[T](self, whenTrue: Simd[T,N], whenFalse: Simd[T,N]): Simd[T,N] [pure, noalloc] requires T: SimdLane;
}

export interface Comparator[T]
{
    func Compare(self, left: T, right: T): Ordering [pure, noalloc];
}

// A text sink has one write operation; names never overload. Convenience
// writers are free functions over the sink until interface defaults on
// shared Kernel interfaces are admitted, then they become TextWriter defaults.
export interface TextWriter
{
    type Error;
    func Write(change self, text: StringView) fails Self.Error;
}
export func WriteRune[W](change writer: W, rune: Rune) fails W.Error requires W: TextWriter;
export interface DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter; }
// Interpolation retains ordinary typed fields and their backing. Static
// presentations are selected by the compiler, with no runtime format parsing.
export struct FormatValue[T] requires T: Copy, T: DisplayFormat { Value: T; }
export struct FormatPair[A,B] requires A: Copy, B: Copy, A: DisplayFormat, B: DisplayFormat
{ First: A; Second: B; }
// FormatSpecValue and its ordinary scalar Render implementations use the finite
// style/precision/radix domain specified by std/formatting.md.
export interface Debug { func Debug[W](self, change writer: W) fails W.Error requires W: TextWriter; }

// Radix presentations of every type that converts losslessly to u64:
// lowercase digits, no prefix, padding or sign, "0" for zero.
export opaque HexText;
export opaque BinaryText;
export func Hex[T](take value: T): HexText requires u64: From[T];
export func Binary[T](take value: T): BinaryText requires u64: From[T];

export opaque DisplayWidthProfile;
export struct Display
{
    export func Width(text: StringView, profile: DisplayWidthProfile): usize [pure, noalloc];
}
export struct Terminal { export func WidthProfile(self): DisplayWidthProfile; }

export struct Ascii
{
    export func EqualsIgnoreCase(left: StringView, right: StringView): bool [pure, noalloc];
    export func CompareIgnoreCase(left: StringView, right: StringView): Ordering [pure, noalloc];
    export func StartsWithIgnoreCase(text: StringView, prefix: StringView): bool [pure, noalloc];
    export func ContainsIgnoreCase(text: StringView, needle: StringView): bool [pure, noalloc];
    export func CanonicalIgnoreCase(text: StringView, in storage: Allocator): AsciiFoldedString fails AllocError;
}

export struct Unicode
{
    export func EqualsNormalized(left: StringView, right: StringView,
        form: NormalizationForm): bool [pure, noalloc];
    export func EqualsCaseFolded(left: StringView, right: StringView): bool [pure, noalloc];
    export func CompareCaseFolded(left: StringView, right: StringView): Ordering [pure, noalloc];
    export func ContainsCaseFolded(text: StringView, needle: StringView): bool [pure, noalloc];
    export func EqualsCaseless(left: StringView, right: StringView): bool [pure, noalloc];
    export func Normalize(text: StringView, form: NormalizationForm,
        in storage: Allocator): String fails AllocError;
    export func Normalize(text: StringView, form: NormalizationForm,
        change into: StringBuilder) fails AllocError;
    export func CaseFold(text: StringView, in storage: Allocator): String fails AllocError;
    export func CaseFold(text: StringView, change into: StringBuilder) fails AllocError;
    export func CanonicalCaseless(text: StringView, in storage: Allocator): UnicodeCaselessString fails AllocError;
}

export enum CollationStrength { Primary, Secondary, Tertiary, Identical }
export struct Locale { export func Parse(tag: StringView): Locale fails LocaleError; }
export struct Collator
{
    export func Create(locale: Locale, strength: CollationStrength,
        in storage: Allocator): Collator fails GlobalizationError;
    export func Compare(self, left: StringView, right: StringView): Ordering [pure, noalloc];
}
export struct Globalization
{
    export func ToUpper(text: StringView, locale: Locale, in storage: Allocator): String fails GlobalizationError;
    export func Format[T,W](value: T, locale: Locale, change into: W) fails W.Error
        requires W: TextWriter;
    export func ParseDecimal(text: StringView, locale: Locale): Decimal fails GlobalizationError;
    export func FormatDateTime[W](value: ZonedDateTime, locale: Locale,
        style: DateTimeStyle, change into: W) fails W.Error
        requires W: TextWriter;
}
export enum DateTimeStyle { Short, Medium, Long, Full }

export struct List[T]
{
    export func Create(capacity: usize, in storage: Allocator,
        using discharge: Discharge[T]): List[T] fails AllocError;
    export func Count(self): usize;
    export func Capacity(self): usize;
    export func IsEmpty(self): bool;
    export func GetChecked(self, index: usize): Option[View[T]];
    export func Set(change self, index: usize, take value: T): T fails Rejected[T,BoundsError];
    export func Add(change self, take value: T) fails Rejected[T,AllocError];
    export func AddReserved(change self, take value: T);
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Remove(change self, index: usize): Option[T];
    export func Drain(change self, func change consumer(take T) [no_panic, no_trap]);
    @cleanup export func DischargeRemaining(take self);
    export func Iter(self): opaque Iterator;
    export func Mut(change self): opaque Iterator;
    export func IntoIter(take self): opaque Iterator;
    export func AsSpan(self): Span[T];
    export func AsMutableSpan(change self): MutableSpan[T];
}

// These cleanup roles activate only for semantic payload obligations.
// Storage-only List/Box instances use StorageReclaim and require no use.

@move_only
export struct Box[T]
{
    export func Create(take value: T, in storage: Allocator,
        using discharge: Discharge[T]): Box[T] fails AllocError;
    export func Get(self): View[T];
    export func GetMut(change self): MutView[T];
    export func IntoInner(take self): T;
    @cleanup export func Release(take self);
}
export struct CallableBox
{
    // F is inferred from the expected Box[erased <callable>] target. It fixes
    // invocation kind, execution ceiling, failure, and argument/result types.
    export func Erase[F](take callable: F, in storage: Allocator,
        using callableDischarge: Discharge[F]): Box[erased F] fails AllocError;
}

export enum CancellationReason { Requested, ParentFailed, DeadlineElapsed, FrameBudget }
export opaque PanicReport: i32
{
    // Re-originates a contained Panic in the caller with this same report.
    export func Resume(take self): Never;
}
export union CancellationOutcome[T]
{
    Completed(T),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
export view struct IoAuthority { }
export view struct Executor { }
export enum OperationStartError { Disabled, Capacity, RecordTooLarge, DirectionBusy, Closed, Unsupported }

@move_only
@must_drop
export struct Operation[T]
{
    export func Cancel(change self);
    export func CancelAndDrain(take self): CancellationOutcome[T] suspends;
    export func Await(take self): T suspends;
    @cleanup export func Abandon(take self);
}

@move_only
@must_drop
export struct IoBuffer
{
    export func Register(capacity: usize, using io: IoAuthority,
        in storage: Allocator): IoBuffer fails AllocError;
    export func AsMutableSpan(change self): MutableSpan[u8];
    @cleanup export func Unregister(take self);
}
// Shared shapes for split-phase starts that consume an IoBuffer. Each provider
// slice declares its concrete Begin* entries with these; starts that consume no
// buffer (accept, connect) use `fails OperationStartError` like BeginReceive.
export union IoStart[R]
{
    Started(Operation[IoCompletion[R]]),
    Rejected { Buffer: IoBuffer, Error: OperationStartError },
}
export struct IoCompletion[R] { Buffer: IoBuffer; Result: R; }
// Some(n) is an exact documented transferred prefix; None means unknown.
// Byte-count requests use IoCompletion[Result[usize, IoTransferError[E]]].
export struct IoTransferError[E] { Cause: E; Progress: Option[usize]; }

export opaque Instant
{
    export func FromUnix(seconds: i64, nanoseconds: u32): Instant fails TimeError;
    export func ParseIso(text: StringView): Instant fails TimeParseError;
    export func Add(self, duration: Duration): Instant fails TimeError;
    export func Subtract(self, duration: Duration): Instant fails TimeError;
    export func Since(self, earlier: Instant): Duration fails TimeError;
}
export opaque Duration
{
    export func Seconds(value: i64): Duration;
    export func Minutes(value: i64): Duration fails TimeError;
    export func Hours(value: i64): Duration fails TimeError;
}
export opaque LocalDate
{
    export func Create(year: i32, month: u8, day: u8): LocalDate fails TimeError;
    export func ParseIso(text: StringView): LocalDate fails TimeParseError;
    export func Add(self, period: Period, adjustment: DateAdjustment): LocalDate fails TimeError;
}
export opaque LocalTime
{
    export func ParseIso(text: StringView): LocalTime fails TimeParseError;
}
export opaque LocalDateTime
{
    export func Create(year: i32, month: u8, day: u8, hour: u8, minute: u8): LocalDateTime fails TimeError;
    export func AtOffset(self, offset: Offset): OffsetDateTime;
    export func ParseIso(text: StringView): LocalDateTime fails TimeParseError;
    export func Add(self, period: Period, adjustment: DateAdjustment): LocalDateTime fails TimeError;
}
export opaque Offset
{
    export func CreateSeconds(seconds: i32): Offset fails TimeError;
    export func ParseIso(text: StringView): Offset fails TimeParseError;
}
export opaque OffsetDateTime
{
    export func ParseIso(text: StringView): OffsetDateTime fails TimeParseError;
    export func Instant(self): Instant;
}
export opaque Period
{
    export func Create(years: i64 = 0, months: i64 = 0, weeks: i64 = 0,
        days: i64 = 0, hours: i64 = 0, minutes: i64 = 0,
        seconds: i64 = 0, nanoseconds: i64 = 0): Period;
    export func Years(value: i64): Period;
    export func Months(value: i64): Period;
    export func Weeks(value: i64): Period;
    export func Days(value: i64): Period;
    export func Hours(value: i64): Period;
    export func Minutes(value: i64): Period;
    export func Seconds(value: i64): Period;
    export func Nanoseconds(value: i64): Period;
}
export opaque Interval
{
    export func Create(start: Instant, end: Instant): Interval fails TimeError;
}

export enum DateAdjustment { Reject, Clamp }

export opaque TimeZoneId
{
    export func Parse(text: StringView): TimeZoneId fails TimeParseError;
}
export opaque TimeZoneDatabaseIdentity;
@move_only
export struct TimeZoneDatabase
{
    export func Identity(self): TimeZoneDatabaseIdentity;
    export func Get(self, id: TimeZoneId): Option[TimeZone]
        [pure, noalloc, backing(self)];
}
export view struct TimeZone
{
    export func Id(self): TimeZoneId;
    export func DatabaseIdentity(self): TimeZoneDatabaseIdentity;
    export func At(self, instant: Instant): ZonedDateTime [pure, noalloc];
    export func Map(self, local: LocalDateTime): ZoneMapping
        [pure, noalloc, backing(self)];
    export func AddCalendar(self, zoned: ZonedDateTime, period: Period,
        adjustment: DateAdjustment, resolver: ZoneResolver): ZonedDateTime fails ZoneResolveError;
}
export view struct ZoneInterval
{
    export func Start(self): Instant;
    export func End(self): Instant;
    export func Offset(self): Offset;
    export func Abbreviation(self): Option[StringView];
}
export opaque ZonedDateTime
{
    export func Instant(self): Instant;
    export func ZoneId(self): TimeZoneId;
    export func Offset(self): Offset;
    export func DatabaseIdentity(self): TimeZoneDatabaseIdentity;
}
export union ZoneMapping
{
    Unique(ZonedDateTime),
    Ambiguous { ZonedDateTime Earlier, ZonedDateTime Later },
    Skipped {
        LocalDateTime Local,
        ZoneInterval Before,
        ZoneInterval After,
    },
}
export enum AmbiguousTimePolicy { Reject, Earlier, Later }
export enum SkippedTimePolicy { Reject, ShiftForward, ShiftBackward }
export struct ZoneResolver
{
    Ambiguous: AmbiguousTimePolicy;
    Skipped: SkippedTimePolicy;
    export func Resolve(self, mapping: ZoneMapping): ZonedDateTime fails ZoneResolveError;
    export const Strict: ZoneResolver;
    export const Lenient: ZoneResolver;
}
export interface Clock { func Now(self): Instant [uses(WallClockRead)]; }
export struct SystemClock { export func Now(self): Instant [uses(WallClockRead)]; }
export conform SystemClock to Clock;
export interface MonotonicClock
{
    type Domain;
    func Now(self): MonotonicInstant[Self.Domain] [uses(MonotonicClockRead)];
    func After(self, duration: Duration): Deadline[Self.Domain]
        [uses(MonotonicClockRead)];
}
export opaque MonotonicInstant[C]
{
    export func Compare(self, other: MonotonicInstant[C]): Ordering [pure, noalloc];
    export func Since(self, earlier: MonotonicInstant[C]): Duration fails TimeError;
}
export opaque Deadline[C]
{
    export func Earliest(self, other: Deadline[C]): Deadline[C] [pure, noalloc];
    export func Compare(self, other: Deadline[C]): Ordering [pure, noalloc];
    export func HasElapsed(self, now: MonotonicInstant[C]): bool [pure, noalloc];
}
@move_only
export struct FakeClock
{
    export func Create(start: Instant): FakeClock;
    export func Now(self): Instant [uses(WallClockRead)];
    export func Advance(change self, duration: Duration) fails TimeError;
}
export conform FakeClock to Clock;
@move_only
export struct FakeMonotonicClock[C]
{
    export func Advance(change self, duration: Duration) fails TimeError;
}
export struct FakeMonotonic
{
    export type Body[C,R,E] =
        scoped must_drop func take(Runtime[C], change FakeMonotonicClock[C]): R fails E suspends;
    @generative(C)
    export func Run[C,R,E](config: RuntimeConfig,
        take body: Body[C,R,E], rootBytes: Option[usize] = .None,
        using bodyDischarge: Discharge[Body[C,R,E]],
        in storage: Allocator): R fails RuntimeRunError[E] suspends;
}
export conform[C] FakeMonotonicClock[C] to MonotonicClock
{
    type Domain = C;
    func Now(self): MonotonicInstant[C] [uses(MonotonicClockRead)];
    func After(self, duration: Duration): Deadline[C]
        [uses(MonotonicClockRead)];
}
export struct SystemTimeZones
{
    export func Load(in storage: Allocator): TimeZoneDatabase
        fails TimeZoneLoadError [uses(FileSystem, Environment)];
}
export struct PinnedTimeZones
{
    export func Load(in storage: Allocator): TimeZoneDatabase
        fails TimeZoneLoadError;
}
export struct SystemTimeZone
{
    export func Detect(in storage: Allocator): TimeZoneId
        fails TimeZoneDetectError [uses(Environment)];
}
```

```rust
export interface Reader { type Error; func Read(change self, change into: MutableSpan[u8]): usize fails Self.Error; }
export interface Writer { type Error; func Write(change self, bytes: Span[u8]): usize fails Self.Error; }

export view struct Args
{
    export func Current(): Args;
    export func Get(self, index: usize): Option[OsStringView];
    export func ToOwned(self, in storage: Allocator): OwnedArgs fails AllocError;
}

export view struct OsStringView
{
    export func ToText(self): StringView fails NativeTextError;
    export func ToOwned(self, in storage: Allocator): OsString fails AllocError;
}

@move_only
export struct OsString
{
    export func AsView(self): OsStringView;
}
@move_only
export struct OwnedArgs
{
    export func Count(self): usize;
    export func Get(self, index: usize): Option[OsStringView];
}
export union PathFromTextError
{
    Allocation(AllocError),
    EmbeddedNul,
}
@move_only
export struct Path
{
    export func FromText(value: StringView, in storage: Allocator): Path fails PathFromTextError;
    export func FromOsString(value: OsStringView, in storage: Allocator): Path fails AllocError;
    export func AsView(self): PathView;
}

export view struct PathView
{
    export func ToText(self): StringView fails NativeTextError;
    export func ToOwned(self, in storage: Allocator): Path fails AllocError;
}

@move_only
export opaque CString
{
    export func ToOwned(value: StringView, in storage: Allocator): CString fails CStringError;
    export func AsCStr(self): CStr;
}

@move_only
export opaque NativePathArg
{
    export func Copy(value: PathView, in storage: Allocator): NativePathArg fails AllocError;
    export unsafe func AsPointer(self): Ptr[C.Void];
}

@move_only
@must_drop
export struct File
{
    export func OpenRead(path: PathView): File fails OpenError;
    export func OpenWrite(path: PathView): FileWriter fails OpenError;
    export func OpenAppend(path: PathView): FileWriter fails OpenError;
    export func ReadAll(path: PathView, in storage: Allocator): OwnedBytes fails ReadAllError;
    export func Read(change self, change into: MutableSpan[u8]): usize fails ReadError;
    @cleanup export func Close(take self);
    export func DuplicateHandle(self): File fails DuplicateError;
}

@move_only
@must_drop
export struct FileWriter
{
    export func Write(change self, bytes: Span[u8]): usize fails WriteError;
    export func Finish(take self) fails FinishError;
    @cleanup export func Abandon(take self);
}

export union FileFinishError
{
    Flush(i32),
    Close(i32),
    FlushAndClose(i32, i32),
}

export union FileOperationError[E]
{
    Operation(E),
    OperationAndFinish(E, FileFinishError),
}

export enum ScopePolicy { FailFast, CollectAll }
export enum SpawnLimit { Slots, Regions, TaskBytes }
export union SpawnRejected { Capacity(SpawnLimit), Closed }
export struct ChildCancelled { Reason: CancellationReason; }
export union ChildOutcome[T,E]
{
    Completed(T),
    Failed(E),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
export union ScopeEvent[E]
{
    DeferredCompleted { Index: usize },
    DeferredFailed { Index: usize, Error: E },
    DeferredCancelled { Index: usize, Reason: CancellationReason },
    DeferredPanicked { Index: usize, Report: PanicReport },
}
export type ChildWork[T,E] = scoped must_drop func take(): T fails E suspends;
@move_only
@must_drop
export union ScopeSpawn[T,E]
{
    Started(Child[T,E]),
    Capacity { Work: ChildWork[T,E], Limit: SpawnLimit },
    Closed { Work: ChildWork[T,E] },
}
@move_only
@must_drop
export struct ScopeOutcome[E]
{
    export func IntoEvents(take self): opaque Iterator;
    @cleanup export func Discharge(take self);
}
@move_only
@must_drop
export struct Scope[E] requires E: Send
{
    export func Create(executor: Executor, policy: ScopePolicy, capacity: usize,
        in storage: Allocator, using eventDischarge: Discharge[ScopeEvent[E]]): Scope[E] fails AllocError;
    export func Spawn[T](change self, take work: ChildWork[T,E],
        using childDischarge: Discharge[T]): ScopeSpawn[T,E];
    export func SpawnBudgeted[T](change self, bytes: usize, take work: ChildWork[T,E],
        using childDischarge: Discharge[T]): ScopeSpawn[T,E];
    // Disposes of rejected Work by its ordinary cleanup, then fails.
    export func SpawnRequired[T](change self, take work: ChildWork[T,E],
        using childDischarge: Discharge[T]): Child[T,E] fails SpawnRejected requires T: Send;
    export func Next(change self): Option[ScopeEvent[E]] suspends;
    export func TryNext(change self): Option[ScopeEvent[E]];
    export func BeginNext(change self): Operation[Option[ScopeEvent[E]]] fails OperationStartError;
    export func Finish(take self): ScopeOutcome[E] suspends;
    @cleanup export func Abandon(take self);
}

// Discharge providers are synthesized only for obligation-free event and child
// payloads.

@move_only
@must_drop
export struct Child[T,E]
{
    export func Index(self): usize;
    // Request-only; acts through the retained record, never the index.
    export func Cancel(change self);
    export func Join(take self): ChildOutcome[T,E] suspends;
    // Completed -> T; Failed(e) -> fail e; Cancelled -> fail ChildCancelled;
    // Panicked(report) -> report.Resume().
    export func JoinValue(take self): T fails E | ChildCancelled suspends;
    @cleanup export func DeferToScope(take self);
}

// Homogeneous children with typed outcomes in completion order (AT6).
export struct ChildResult[T,E] { Index: usize; Outcome: ChildOutcome[T,E]; }
@move_only
@must_drop
export union ChildSetSpawn[T,E]
{
    Started { Index: usize },
    Capacity { Work: ChildWork[T,E], Limit: SpawnLimit },
    Closed { Work: ChildWork[T,E] },
}
@move_only
@must_drop
export struct ChildSetOutcome[T,E]
{
    export func IntoOutcomes(take self): opaque Iterator;
    @cleanup export func Discharge(take self);
}
@move_only
@must_drop
export struct ChildSet[T,E] requires T: Send, E: Send
{
    export func Create(executor: Executor, policy: ScopePolicy, capacity: usize,
        in storage: Allocator,
        using outcomeDischarge: Discharge[ChildOutcome[T,E]]): ChildSet[T,E] fails AllocError;
    export func Spawn(change self, take work: ChildWork[T,E]): ChildSetSpawn[T,E];
    export func SpawnBudgeted(change self, bytes: usize, take work: ChildWork[T,E]): ChildSetSpawn[T,E];
    export func SpawnRequired(change self, take work: ChildWork[T,E]) fails SpawnRejected;
    export func Next(change self): Option[ChildResult[T,E]] suspends;
    export func TryNext(change self): Option[ChildResult[T,E]];
    export func BeginNext(change self): Operation[Option[ChildResult[T,E]]] fails OperationStartError;
    export func Cancel(change self);
    export func Finish(take self): ChildSetOutcome[T,E] suspends;
    @cleanup export func Abandon(take self);
}

@must_drop
export union BlockingSubmit[R,E]
{
    Submitted(Operation[Result[R,E]]),
    Capacity { Work: must_drop func take(): R fails E },
    Disabled { Work: must_drop func take(): R fails E },
}
export union SubmitRejected { Capacity, Disabled }
export view struct BlockingExecutor[C]
{
    export func Run[R,E](self, must_drop func take work(): R fails E,
        using workDischarge: Discharge[must_drop func take(): R fails E],
        using resultDischarge: Discharge[Result[R,E]]): BlockingSubmit[R,E];
    // Disposes of rejected Work by its ordinary cleanup, then fails.
    export func RunRequired[R,E](self, must_drop func take work(): R fails E,
        using workDischarge: Discharge[must_drop func take(): R fails E],
        using resultDischarge: Discharge[Result[R,E]]): Operation[Result[R,E]] fails SubmitRejected
        requires R: Send, E: Send;
}

export enum RuntimeFileProvider { Disabled, Blocking, WindowsOverlapped, LinuxIoUring }
// Count continuation regions of Bytes bytes each (section 2 of the machinery).
export struct TaskPool { Bytes: usize; Count: usize; }
export opaque RuntimeConfig
{
    // One to MaxTaskPools pools with strictly increasing Bytes; Create copies them.
    export const MaxTaskPools: usize = 8;
    export func Create(workers: usize, taskPools: Span[TaskPool],
        workerStackBytes: usize = 0,
        operationCapacity: usize = 0, operationBytes: usize = 0,
        handleCapacity: usize = 0,
        blockingWorkers: usize = 0, blockingStackBytes: usize = 0,
        blockingCapacity: usize = 0, fileProvider: RuntimeFileProvider = .Disabled,
        uringTickets: usize = 0, uringStackBytes: usize = 0): RuntimeConfig fails RuntimeConfigError;
}
export enum RuntimeConfigField
{
    Workers, TaskPools, WorkerStackBytes,
    OperationCapacity, OperationBytes, HandleCapacity,
    BlockingWorkers, BlockingStackBytes, BlockingCapacity,
    FileProvider, UringTickets, UringStackBytes,
}
export enum RuntimeConfigProblem { Zero, Unsupported, Alignment, Inconsistent, StackBelowTargetMinimum }
export struct RuntimeConfigError { Field: RuntimeConfigField; Problem: RuntimeConfigProblem; }
export enum RuntimeBackend { WindowsIocp, LinuxEpoll, LinuxIoUring, DarwinKqueue, Blocking }
export enum RuntimeCapability { SocketEvents, OverlappedFiles, IoUringFiles, BlockingWorkers, MonotonicClock }
export union RuntimeStartError
{
    Allocation(AllocError),
    Platform { Backend: RuntimeBackend, Code: i32 },
    Unsupported { Capability: RuntimeCapability },
}
export opaque IoOpenError;
export opaque ReadAllError;
export union RuntimeRunError[E]
{
    Start(RuntimeStartError),
    Body(E),
    Cancelled(CancellationReason),
    Capacity(RuntimeCapacityError),
    Panicked(PanicReport),
}
export enum RuntimeCapacityError
{
    RegionsExhausted,
    TaskTooLarge,
    RootBudget,
}
export view struct RuntimeMonotonicClock[C] { }
export conform[C] RuntimeMonotonicClock[C] to MonotonicClock
{
    type Domain = C;
    func Now(self): MonotonicInstant[C] [uses(MonotonicClockRead)];
    func After(self, duration: Duration): Deadline[C]
        [uses(MonotonicClockRead)];
}
// Executor, IoAuthority and Operation also retain their host's generative
// backing relation even when C is absent from the nominal type spelling.
// Shield masks task cancellation observation; WithDeadline requests it.
// Both invoke their committed action once, including an already-due deadline.
// Checkpoint is the cheap cooperation point; Yield always yields.

export view struct Runtime[C]
{
    export func Yield(self) suspends always;
    export func Checkpoint(self) suspends always;
    export func Monotonic(self): RuntimeMonotonicClock[C];
    export func Io(self): IoAuthority;
    export func Local(self): Executor;
    export func Workers(self): Executor;
    export func Blocking(self): BlockingExecutor[C];
    export func Shield[R,E](self, must_drop func take action(): R fails E suspends,
        using outcomeDischarge: Discharge[Result[R,E]]): R fails E suspends always;
    export func WithDeadline[R,E](self, deadline: Deadline[C],
        must_drop func take action(): R fails E suspends,
        using outcomeDischarge: Discharge[Result[R,E]]): R fails E suspends always;
}
export type RuntimeHostBody[C,R,E] =
    scoped must_drop func take(Runtime[C]): R fails E suspends;
export struct RuntimeHost
{
    @generative(C)
    export func Run[C,R,E](config: RuntimeConfig,
        take body: RuntimeHostBody[C,R,E], rootBytes: Option[usize] = .None,
        using bodyDischarge: Discharge[RuntimeHostBody[C,R,E]],
        in storage: Allocator): R fails RuntimeRunError[E];
}
export struct SystemIo
{
    export func Open(): IoAuthority fails IoOpenError [uses(Io, Environment)];
}
export struct FakeIo { export func Create(): IoAuthority; }
export union DeadlineOutcome[T] { Completed(T), DeadlineElapsed }

export union TrySend[T]
{
    Sent,
    Full(T),
    Closed(T),
}
export union SendUntil[T]
{
    Sent,
    DeadlineElapsed(T),
}

export struct Channel
{
    export func Create[T,C](capacity: usize, using runtime: Runtime[C],
        in storage: Allocator, using discharge: Discharge[T]): (Sender[T,C], Receiver[T,C]) fails AllocError;
}

export union SelectOutcome[A,B]
{
    First(A),
    Second(B),
    DeadlineElapsed,
}
export union LoserOutcome[T]
{
    Completed(T),
    Unclaimed(Operation[T]),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
@move_only
@must_drop
export struct DrainSet[A,B]
{
    export func Finish(take self): (Option[LoserOutcome[A]], Option[LoserOutcome[B]]) suspends;
    export func DeferTo[E](take self, change scope: Scope[E]) requires E: Send;
    @cleanup export func DeferToRuntime(take self);
}
// Select.Any and its winner and drain types are declared by ASYNC-WAITABLES-001
// with `start: usize = 0` (AT7) and section 11's source-index order.
export struct Select
{
    export func Two[A,B,C](take first: Operation[A], take second: Operation[B],
        deadline: Deadline[C], start: usize = 0, using runtime: Runtime[C],
        using firstDischarge: Discharge[A], using secondDischarge: Discharge[B]): SelectResult[A,B] suspends;
    export func TwoAndDrain[A,B,C](take first: Operation[A], take second: Operation[B],
        deadline: Deadline[C], start: usize = 0, using runtime: Runtime[C],
        using firstDischarge: Discharge[A], using secondDischarge: Discharge[B]): SelectAndDrainResult[A,B] suspends;
}
export struct SelectResult[A,B] { Outcome: SelectOutcome[A,B]; Draining: DrainSet[A,B]; }
export struct SelectAndDrainResult[A,B]
{
    Outcome: SelectOutcome[A,B];
    First: Option[LoserOutcome[A]];
    Second: Option[LoserOutcome[B]];
}

@move_only
@must_drop
export struct Sender[T,C]
{
    export func Retain(self): Sender[T,C] [noalloc];
    export func Send(self, take item: T) fails SendError[T] suspends;
    export func SendUntil(self, take item: T, deadline: Deadline[C]): SendUntil[T]
        fails SendError[T] suspends;
    export func TrySend(self, take item: T): TrySend[T];
    export func SendBlocking(self, take item: T) fails SendError[T] [Blocking];
    @cleanup export func Close(take self);
}

@move_only
@must_drop
export struct Receiver[T,C]
{
    export func Receive(self): Option[T] fails ReceiveError suspends;
    export func ReceiveUntil(self, deadline: Deadline[C]): DeadlineOutcome[Option[T]] fails ReceiveError suspends;
    export func BeginReceive(self): Operation[Result[Option[T],ReceiveError]] fails OperationStartError;
    export func Drain(change self, func change consumer(take T) [no_panic, no_trap]);
    export func Finish(take self);
    @cleanup export func Abandon(take self);
}

export union ServiceEvent[E]
{
    Completed,
    Failed(E),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
export type ServiceWork[E] = must_drop func take() fails E suspends;
export union ServiceStart[E]
{
    Started(ServiceHandle[E]),
    Capacity { Work: ServiceWork[E], Limit: SpawnLimit },
    Closed { Work: ServiceWork[E] },
}
@move_only
@must_drop
export struct Supervisor
{
    export func Create(executor: Executor, capacity: usize,
        in storage: Allocator): Supervisor fails AllocError;
    export func Start[E](change self, take service: ServiceWork[E],
        using eventDischarge: Discharge[ServiceEvent[E]]): ServiceStart[E];
    export func StartBudgeted[E](change self, bytes: usize, take service: ServiceWork[E],
        using eventDischarge: Discharge[ServiceEvent[E]]): ServiceStart[E];
    // Disposes of rejected Work by its ordinary cleanup, then fails.
    export func StartRequired[E](change self, take service: ServiceWork[E],
        using eventDischarge: Discharge[ServiceEvent[E]]): ServiceHandle[E] fails SpawnRejected
        requires E: Send;
    export func Finish(take self) suspends;
    @cleanup export func Abandon(take self);
}
@move_only
@must_drop
export struct ServiceHandle[E]
{
    export func Stop(take self): ServiceEvent[E] suspends;
    @cleanup export func Abandon(take self);
}

@move_only
@must_drop
export struct Shared[T]
{
    export func Create(take value: T, in storage: Allocator,
        using payloadDischarge: Discharge[T]): Shared[T] fails AllocError;
    export func Get(self): View[T];
    export func Retain(self): Shared[T] [noalloc];
    export func Downgrade(self): Weak[T] [noalloc];
    @cleanup export func Release(take self);
}

@move_only
@must_drop
export struct Weak[T]
{
    export func Upgrade(self): Option[Shared[T]] [noalloc];
    @cleanup export func Release(take self);
}

export union ThreadOutcome[T,E]
{
    Completed(T),
    Failed(E),
    Panicked(PanicReport),
}
export union ThreadStartError
{
    Allocation(AllocError),
    Platform(i32),
}
@move_only
@must_drop
export opaque ThreadHandle[T,E]
{
    export func Join(take self): ThreadOutcome[T,E] [noalloc, no_panic, no_trap];
}
@move_only
@must_drop
export struct ThreadStartFailure[T,E] { Work: scoped must_drop func take(): T fails E; Error: ThreadStartError; }
@move_only
@must_drop
export union ThreadSpawn[T,E]
{
    Started(ThreadHandle[T,E]),
    NotStarted(ThreadStartFailure[T,E]),
}

// Spawn and Scope are functions of the module Std.Thread; there is no Thread type.
export func Spawn[T,E](must_drop func take work(): T fails E, in storage: Allocator): ThreadSpawn[T,E];
export func Scope[E](
    capacity: usize,
    must_drop func take body(change ThreadScope[E]) fails E,
    using bodyDischarge: Discharge[scoped must_drop func take(change ThreadScope[E]) fails E],
    in storage: Allocator,
): ThreadScopeOutcome[E] fails AllocError;

@move_only
@must_drop
export struct ScopedStartFailure[E] { Work: scoped must_drop func take() fails E; Error: ThreadStartError; }
@move_only
@must_drop
export struct ScopedCapacityFailure[E] { Work: scoped must_drop func take() fails E; }
@move_only
@must_drop
export union ScopedSpawn[E]
{
    Started,
    NotStarted(ScopedStartFailure[E]),
    Capacity(ScopedCapacityFailure[E]),
}
export union ThreadScopeEvent[E]
{
    Body(ThreadOutcome[Unit,E]),
    Child(ThreadScopeChildEvent[E]),
    StartRejected(ThreadScopeStartRejected),
}
@move_only
@must_drop
export struct ThreadScopeChildEvent[E] { Index: usize; Outcome: ThreadOutcome[Unit,E]; }
export struct ThreadScopeStartRejected { Index: usize; Error: ThreadStartError; }
@move_only
@must_drop
export opaque ThreadScopeOutcome[E]
{
    export func IntoEvents(take self): List[ThreadScopeEvent[E]];
}
export view struct ThreadScope[E]
{
    export func Spawn(change self, must_drop func take work() fails E): ScopedSpawn[E];
}
```

```rust
module Std.Sync;

export union InnerState[T] { Healthy(T), Poisoned(T) }
export union LockCreateError { Allocation(AllocError), Native(i32) }
export struct MutexStartFailure[T] { Value: T; Error: LockCreateError; }
export union MutexCreate[T] { Created(Mutex[T]), NotCreated(MutexStartFailure[T]) }
export struct RwLockStartFailure[T] { Value: T; Error: LockCreateError; }
export union RwLockCreate[T] { Created(RwLock[T]), NotCreated(RwLockStartFailure[T]) }

@move_only
@must_drop
export struct Mutex[T]
{
    export func Create(take value: T, using payloadDischarge: Discharge[T],
        in storage: Allocator): MutexCreate[T];
    export func WithLock[R,E](self,
        must_drop func take action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func Lock(self): MutexGuard[T] [uses(Thread), Blocking];
    export func Repair[R,E](self,
        must_drop func take action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func IntoInner(take self): InnerState[T];
    @cleanup export func Release(take self);
}
@move_only
@must_drop
export struct RwLock[T]
{
    export func Create(take value: T, using payloadDischarge: Discharge[T],
        in storage: Allocator): RwLockCreate[T];
    export func WithRead[R,E](self, must_drop func take action(T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func WithWrite[R,E](self,
        must_drop func take action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func ReadLock(self): ReadGuard[T] [uses(Thread), Blocking];
    export func WriteLock(self): WriteGuard[T] [uses(Thread), Blocking];
    export func Repair[R,E](self,
        must_drop func take action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func IntoInner(take self): InnerState[T];
    @cleanup export func Release(take self);
}
@move_only
@must_drop
@no_send
@no_suspend
export struct MutexGuard[T]
{
    export func Value(change self): MutView[T];
    @cleanup export func Release(take self);
}
@move_only
@must_drop
@no_send
@no_suspend
export struct ReadGuard[T] { export func Value(self): View[T]; @cleanup export func Release(take self); }
@move_only
@must_drop
@no_send
@no_suspend
export struct WriteGuard[T] { export func Value(change self): MutView[T]; @cleanup export func Release(take self); }
@move_only
@must_drop
export struct Once[T]
{
    export func Create(using payloadDischarge: Discharge[T],
        in storage: Allocator): Once[T] fails LockCreateError;
    export func GetOrInit[E](self, must_drop func take init(): T fails E): View[T] fails E [uses(Thread), Blocking];
    @cleanup export func Release(take self);
}

export enum LoadOrder { Relaxed, Acquire, SeqCst }
export enum StoreOrder { Relaxed, Release, SeqCst }
export enum RmwOrder { Relaxed, Acquire, Release, AcqRel, SeqCst }
export enum CompareFailureOrder { Relaxed, Acquire, SeqCst }
export interface AtomicValue { }
export interface AtomicInteger requires Self: AtomicValue { }
export union CompareExchange[T] { Exchanged { T Previous }, Mismatch { T Current } }
export union WeakCompareExchange[T]
{
    Exchanged { T Previous },
    Mismatch { T Current },
    Spurious { T Current },
}
@move_only
export struct Atomic[T] requires T: AtomicValue
{
    export func Create(value: T): Atomic[T];
    export func Load(self, order: LoadOrder): T [uses(Thread), Blocking];
    export func Store(self, value: T, order: StoreOrder) [uses(Thread), Blocking];
    export func Exchange(self, value: T, order: RmwOrder): T
        [uses(Thread), Blocking];
    export func FetchAdd(self, value: T, order: RmwOrder): T
        [uses(Thread), Blocking] requires T: AtomicInteger;
    export func CompareExchange(self, expected: T, desired: T,
        success: RmwOrder, failure: CompareFailureOrder): CompareExchange[T] [uses(Thread), Blocking];
    export func CompareExchangeWeak(self, expected: T, desired: T,
        success: RmwOrder, failure: CompareFailureOrder): WeakCompareExchange[T] [uses(Thread), Blocking];
    export const IsAlwaysLockFree: bool;
}
```

```rust
module Std.Runtime;

export struct RuntimeMutexStartFailure[T] { Value: T; Std.SyncError: .LockCreateError; }
export union RuntimeMutexCreate[T,C]
{
    Created(Mutex[T,C]),
    NotCreated(RuntimeMutexStartFailure[T]),
}
export union SyncError { ZeroMaximum, InitialAboveMaximum, Allocation(AllocError), Native(i32) }

@move_only
@must_drop
export struct Mutex[T,C]
{
    export func Create(take value: T, using runtime: Runtime[C],
        using payloadDischarge: Discharge[T], in storage: Allocator): RuntimeMutexCreate[T,C];
    export func WithLock[R,E](self,
        must_drop func take action(change T): R fails E [nonblocking]): R fails E suspends;
    export func WithLockUntil[R,E](self, deadline: Deadline[C],
        must_drop func take action(change T): R fails E [nonblocking]): DeadlineOutcome[R] fails E suspends;
    export func Repair[R,E](self,
        must_drop func take action(change T): R fails E [nonblocking]): R fails E suspends;
    export func IntoInner(take self): Std.Sync.InnerState[T];
    @cleanup export func Release(take self);
}
@move_only
@must_drop
export struct Semaphore[C]
{
    export func Create(initial: usize, maximum: usize, using runtime: Runtime[C],
        in storage: Allocator): Semaphore[C] fails SyncError;
    export func Acquire(self): Permit[C] suspends;
    export func AcquireUntil(self, deadline: Deadline[C]): DeadlineOutcome[Permit[C]] suspends;
    export func BeginAcquire(self): Operation[Permit[C]] fails OperationStartError;
    @cleanup export func Release(take self);
}
@move_only
@must_drop export struct Permit[C] { @cleanup export func Release(take self); }
@move_only
@must_drop
export struct ManualResetSignal[C]
{
    export func Create(initiallySet: bool, using runtime: Runtime[C],
        in storage: Allocator): ManualResetSignal[C] fails AllocError;
    export func Set(self);
    export func Reset(self);
    export func Wait(self) suspends;
    export func WaitUntil(self, deadline: Deadline[C]): DeadlineOutcome[Unit] suspends;
    export func BeginWait(self): Operation[Unit] fails OperationStartError;
    @cleanup export func Release(take self);
}

export interface ParallelSumValue { }
export interface ParallelUnorderedSumValue { }
@move_only
@must_drop
export struct ParallelExecutor[C]
{
    export func Create(workers: usize, capacity: usize, using runtime: Runtime[C],
        in storage: Allocator): ParallelExecutor[C] fails AllocError;
    export func ForEach[I](self, take iterator: I,
        func action(take I.Item) [nonblocking, no_panic, no_trap],
        using itemDischarge: Discharge[I.Item]) suspends
        requires I: Iterator[Error = Never];
    export func SumOrdered[I,T](self, take iterator: I): T suspends
        requires I: Iterator[Item = T, Error = Never], T: ParallelSumValue;
    export func SumUnordered[I,T](self, take iterator: I): T suspends
        requires I: Iterator[Item = T, Error = Never],
              T: ParallelUnorderedSumValue;
    @cleanup export func Release(take self);
}
```

Scope and ChildSet are MoveOnly/MustDrop; Abandon is Direct, infallible
containment cleanup that requests cancellation and transfers drain to the
runtime owner. A callback invoked at most once is a `must_drop func take` parameter that
the callee registers for ordinary cleanup at entry; an exit that skips the
invocation runs that cleanup, and no Discharge parameter is added for it. The
required adapters (`SpawnRequired`, `StartRequired`, `RunRequired`) dispose of
rejected Work the same way. Scope, ChildSet and the generic adapters state the
Send bound of decision BF-G1C2's ruling on the outcome types they spawn with
(`requires E: Send`), delivered by GENERIC-SEND-BOUND-001. Shared
views are backed by a live strong claim. Std.Sync and Std.Runtime locks are
distinct MoveOnly/MustDrop synchronized payload owners; local construction is
unconstrained and crossing derives only from payload/runtime facts. Neither
erases backing or affinity. Guards are MoveOnly/MustDrop/NoSend/NoSuspend by
compiler-owned facts.
Operation is likewise MoveOnly/MustDrop: Await or CancelAndDrain consumes it;
Abandon transfers terminal completion plus every loan to runtime containment.
`Operation[Result[T,E]]` permanently represents completion data containing
outcome data; `try` is the explicit conversion from Result data to typed failure
control and owns any required Result consumption.

`Select` accepts owned Operations. Two exposes a typed winner and
DrainSet[A,B]; Finish returns each loser outcome, including live Unclaimed
Operations. Only pending completion losers are cancel-requested. DeferTo and
DeferToRuntime transfer observation and discharge to authenticated containment.
TwoAndDrain returns winner plus loser data after drain. Any uses positive static
N and inline source-indexed loser storage. `start` rotates the scan without
renumbering results. No Select allocation/rejection path exists. Deadline is monotonic, domain-typed, and combines by earliest matching
domain. BlockingExecutor requires explicit provisioned capacity, uninvoked Work
discharge and result/error discharge. See [Runtime](runtime-async.md).

Collections expose Create/Count/Capacity/GetChecked/Add/Set/Remove/Reserve and
the Iterator trio defined in [collections](collections.md). Text, byte cursors,
formatting, JSON, paths, process, and time signatures are owned by their topic
documents and use the same failure/storage conventions.

## Raw C and external completion substrate

```rust
export opaque Ptr[T];
export opaque MutPtr[T];
export opaque NullablePtr[T];
export opaque NullableMutPtr[T];

export struct Out[T] { export func Create(): Out[T]; export unsafe func Take(take self): T; }
export struct OutPtr[T]
{
    export func Create(): OutPtr[T];
    export unsafe func Take(take self): Ptr[T];
}
export struct Uninit[T]
{
    export func Create(): Uninit[T];
    export unsafe func AssumeInit(take self): T;
}
@move_only
@must_drop
export struct Registration { @cleanup export func Unregister(take self); }
@move_only
@must_drop
export struct ExternalCompleter[T]
{
    export func Complete(take self, take value: T);
    export func AbandonAfterDrain(take self, reason: CancellationReason);
}
export struct ExternalCompletion
{
    export func Create[T,C](using runtime: Runtime[C],
        using resultDischarge: Discharge[T]): (Operation[T], ExternalCompleter[T]) fails OperationStartError;
}
```

The C namespace supplies target-modeled scalars from the
[C ABI](../language/c-abi.md). Raw pointer access, Out take, Uninit assumption,
adoption, detach, volatile, and unaligned access remain trusted/unsafe.
Registration exists only when unregister is honest canonical cleanup.
Pointer opaques are compiler primitive identities; AbiPlan supplies target
pointer/address-space representation, never an integer backing declaration.
ExternalCompleter is a MoveOnly one-shot obligation tied to its Operation and
must reach exactly one Complete or proved-terminal AbandonAfterDrain transition.

## Finite values and borrowing completion targets

The [N1–N12 matrix](../roadmap/history/claude-follow-up-reassessment-2026-09-14.md)
records future acceptance, not additional implemented APIs. The canonical
[enum/flags contract](../language/types.md#finite-scalar-enums) supplies nominal
Eq/Hash, const Cases/Count and validated explicit representations. Its conversion
lane extends the existing NumericConversionError contract atomically.

[GetDisjointMut and Pool/Handle](collections.md#checked-disjoint-access) own the
finite index/handle access and graph API. Contiguous Mut moves to
[ExclusivePartition](../language/iteration.md#exclusive-partition-iteration)
only with persistent source-free authority proof; reusable-buffer producers
remain lending. [Clone backing](../language/borrowing.md#duplication-and-surviving-backing)
retains external dependencies, including in owning containers. These requirements
do not imply a new Iterator family, resource default or hidden allocation.

## Spelling notes

- **Bytes.** There is no `ByteSpan` type. Byte views are `Span[u8]` and
  `MutableSpan[u8]`; "byte span" in prose means `Span[u8]`.
- **ToOwned.** `ToOwned` is the Std.Memory protocol
  `interface ToOwned { type Owned; func ToOwned(self, in storage: Allocator): Self.Owned fails AllocError; }`.
  A view detaches through its conformance (`view.ToOwned(in: arena)`), and the
  owner type is its `Owned`. Today's implementations are static owner functions
  (`String.ToOwned(view)`, `Path.ToOwned(view)`, `OsString.ToOwned(view)`) because
  a builtin view's methods cannot yet be declared in Std. They are stand-ins on
  the adoption list of [DECL-VIEWS-001](../roadmap/slices/DECL-VIEWS-001.md) (String)
  and [STD-PLATFORM-001](../roadmap/slices/STD-PLATFORM-001.md) (Path and OsString).
- **CString and NativePathArg.** `CString.ToOwned(value, in: storage)` is the
  one text-to-C-string conversion. It is a static owner function, not the
  `ToOwned` protocol, because it fails with `CStringError` (embedded NUL) as well
  as allocation. `NativePathArg.Copy(value, in: storage)` is the separately named
  target-native path adapter ([platform IO](platform-io.md)).
- **Threads.** `Spawn` and `Scope` are functions of the module `Std.Thread`;
  there is no `Thread` type. The `uses(Thread)` and `Blocking` annotations in the
  synchronization declarations name the designed capability-scoped authority
  (D9) and the blocking effect. They are not source syntax of the implemented
  packages.
- **Opaque owners.** Owners whose representation is private (`CString`,
  `NativePathArg`, `ThreadHandle`, `ThreadScopeOutcome`) are `opaque`.
  `ThreadScope` still exposes its fields in `lib/`; making guard and scope types
  opaque is [STD-PLATFORM-001](../roadmap/slices/STD-PLATFORM-001.md) work (SB6).

## Foundation convenience amendments

STD-FOUNDATION-POLISH-001 is designed, not implemented by these declarations.
Use one List.Create with a named default empty capacity, preserving explicit
capacity calls; do not add WithCapacity. Empty construction captures selected
storage and payload Discharge without allocation, and later growth uses them.
Keep the declared failure/ownership contract honest for both empty and reserved
construction.

Span.SplitAt(mid) returns shared prefix/suffix with the existing source backing,
including empty halves at zero and Count. MutableSpan.SplitAtMut keeps its
distinct exclusive/disjoint contract; an immutable Split alias is not added.

Option.Map consumes owned payloads when necessary and preserves the callable's
failure/execution/backing and unused-environment disposition. No new resource
default is inferred. Initial UnwrapOr is Copy-payload-only; a broader eager
non-Copy fallback API requires proved disposition of the unused fallback.
No implicit Clone, Option failure conversion or lazy/eager ambiguity is allowed.

A Rejected product is ordinary ownership-carrying data. A Take pattern transfers
Value and Error according to their actual types; Look inspection keeps both
backed by the rejected owner. Documentation must show both inspection and
transfer, never drop a residual resource-bearing Error.

StringBuilder.Append is text append; AppendFormat is the distinct formatting
operation in the designed API. This fixes the reference's duplicate-name promise
without adding general overload search. Implemented Std.Memory currently supplies
text Append; formatted append still needs its consumer's executable evidence.

Rejected ownership transfer can be shown with this application fragment:

```rust
// rejected has an already known Rejected[T, E] type.
// HandleRejected is the application's consumer of both owned fields.
match take rejected
{
    Rejected { Value: take value, Error: take error } =>
        HandleRejected(take value, take error),
}
```

For observation, match the owner without whole-subject Take and omit payload
Take bindings. This keeps non-Copy fields borrowed from the rejected owner.
The fragment is not a new helper API or an executable acceptance claim.
