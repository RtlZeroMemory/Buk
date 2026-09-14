# Foundation API Reference

This document owns the minimum signature-level Foundation surface. Detailed
semantics remain in the linked Std topic owners; implementations do not add
aliases or hidden defaults.

```buk
export union Option[T] { None, Some(T) }
export union Result[T,E] { Ok(T), Err(E) }
export struct Rejected[T,E] { T Value; E Error; }

// Accepted consuming protocol; implementation migrates all existing consumers
// together. Implicit failure-conversion eligibility is stricter than this slot
// ceiling and is owned by language/failure.md.
export interface From[S]
{
    func From(take S value): Self [pure, noalloc];
}

@default_noop export interface Discharge[T]
{
    func Discharge(take T value) [noalloc, no_panic, no_trap];
}

// Discharge[T] is the single semantic fallback capability used by containers,
// runtime owners, selection, and erased storage. The compiler synthesizes its
// no-op provider only when T carries no MustDrop/resource obligation.

// Compiler-known hidden-address place capabilities. Safe source has no field
// constructor and can obtain them only from authenticated place operations.
export view struct View[T]
{
    export unsafe func FromRaw(Ptr[T] pointer): View[T];
}
@move_only
export view struct MutView[T]
{
    export unsafe func FromRaw(MutPtr[T] pointer): MutView[T];
}

// FromRaw is the one raw-to-safe reconstruction family. It is unsafe and
// compiler-known; it creates no ownership or retention and succeeds only with
// provenance, live backing, extent, initialization, alignment, and matching
// Look/Change authority.

export view struct Span[T]
{
    export unsafe func FromRaw(Ptr[T] pointer, usize count): Span[T];
    export func Count(self): usize;
    export func GetChecked(self, usize index): Option[View[T]];
    export func Iter(self): opaque Iterator;
}

@move_only
export view struct MutableSpan[T]
{
    export unsafe func FromRaw(MutPtr[T] pointer, usize count): MutableSpan[T];
    export func Count(self): usize;
    export func GetChecked(self, usize index): Option[View[T]];
    export func GetMutChecked(change self, usize index): Option[MutView[T]];
    export func AsSpan(self): Span[T];
    export func Iter(self): opaque Iterator;
    export func Mut(change self): opaque Iterator;
}

export interface Allocator
{
    func Allocate(self, Layout layout): Allocation fails AllocError;
    func Resize(self, change Allocation allocation, Layout layout) fails AllocError;
    func Free(self, take Allocation allocation);
}

@move_only
@must_drop
export struct Arena
{
    export func Create(usize capacity, in: Allocator storage): Arena fails AllocError;
    export func Allocator(self): opaque Allocator;
    export func Child(change self): Arena fails AllocError;
    export func Mark(change self): ArenaMark;
    export func Rewind(change self, take ArenaMark mark);
    export func Reset(change self);
    @cleanup export func Drop(take self);
}

export view struct StringView
{
    export func ByteLength(self): usize;
    export func AsBytes(self): ByteSpan;
    export func FromBytes(ByteSpan bytes): StringView fails Utf8Error;
    export unsafe func FromUtf8Unchecked(ByteSpan bytes): StringView;
    export func SliceBytes(self, usize start, usize end): StringView fails TextBoundaryError;
    export func ToOwned(self, in: Allocator storage): String fails AllocError;
    export func Runes(self): opaque Iterator;
    export func RuneIndices(self): opaque Iterator;
    export func Graphemes(self): opaque Iterator;
    export func GraphemeIndices(self): opaque Iterator;
    export func StartsWith(self, StringView prefix): bool;
    export func Contains(self, StringView needle): bool;
}

export struct String
{
    export func ByteLength(self): usize;
    export func AsView(self): StringView;
    export func AsBytes(self): ByteSpan;
    export func Clone(self, in: Allocator storage): String fails AllocError;
    export func Format(FormatExpr value, in: Allocator storage): String fails AllocError;
    export func StartsWith(self, StringView prefix): bool [pure, noalloc];
    export func Contains(self, StringView needle): bool [pure, noalloc];
}

export view struct Grapheme { export func Text(self): StringView; }
export struct OwnedBytes
{
    export func Count(self): usize;
    export func AsSpan(self): ByteSpan;
}
export opaque AsciiFoldedString;
export opaque UnicodeCaselessString;

export struct StringBuilder
{
    export func Create(usize capacity, in: Allocator storage): StringBuilder fails AllocError;
    export func ByteLength(self): usize;
    export func AsView(self): StringView;
    export func Append(change self, StringView text) fails AllocError;
    export func AppendFormat(change self, FormatExpr value) fails AllocError;
    export func AppendRune(change self, Rune rune) fails AllocError;
    export func Build(take self): String [noalloc];
    export func Abandon(take self);
}

export struct ByteBuilder
{
    export func Create(usize capacity, in: Allocator storage): ByteBuilder fails AllocError;
    export func AsSpan(self): ByteSpan;
    export func Append(change self, ByteSpan bytes) fails AllocError;
    export func Build(take self): OwnedBytes [noalloc];
    export func Abandon(take self);
}

export interface SimdLane { }

export struct Simd[T, const N: usize] requires T: SimdLane
{
    export func Splat(T value): Simd[T,N] [pure, noalloc];
    export func Load(Span[T] source): Simd[T,N] fails BoundsError;
    export func LoadPartial(Span[T] source, T fill): Simd[T,N] [pure, noalloc];
    export func Store(self, change MutableSpan[T] into) fails BoundsError;
    export func StorePartial(self, change MutableSpan[T] into) [noalloc];
    export func Gather(Span[T] source, Simd[usize,N] indices): Simd[T,N] fails BoundsError;
    export func Scatter(self, Simd[usize,N] indices, change MutableSpan[T] into)
        fails BoundsError;
}

export struct Mask[const N: usize]
{
    export func Any(self): bool [pure, noalloc];
    export func All(self): bool [pure, noalloc];
    export func Select[T](self, Simd[T,N] whenTrue, Simd[T,N] whenFalse): Simd[T,N] [pure, noalloc] requires T: SimdLane;
}

export interface Comparator[T]
{
    func Compare(self, T left, T right): Ordering [pure, noalloc];
}

export interface TextWriter
{
    type Error;
    func Write(change self, StringView text) fails Self.Error;
    func Write(change self, FormatExpr value) fails Self.Error;
}
export opaque FormatExpr;
export opaque FormatSpec;
export interface Formatter[T]
{
    func Write[W](T value, FormatSpec spec, change W into) fails W.Error
        requires W: TextWriter;
}
export interface DisplayFormat { func Display[W](self, change W writer) fails W.Error requires W: TextWriter; }
export interface Debug { func Debug[W](self, change W writer) fails W.Error requires W: TextWriter; }

export opaque DisplayWidthProfile;
export struct Display
{
    export func Width(StringView text, DisplayWidthProfile profile): usize [pure, noalloc];
}
export struct Terminal { export func WidthProfile(self): DisplayWidthProfile; }

export struct Ascii
{
    export func EqualsIgnoreCase(StringView left, StringView right): bool [pure, noalloc];
    export func CompareIgnoreCase(StringView left, StringView right): Ordering [pure, noalloc];
    export func StartsWithIgnoreCase(StringView text, StringView prefix): bool [pure, noalloc];
    export func ContainsIgnoreCase(StringView text, StringView needle): bool [pure, noalloc];
    export func CanonicalIgnoreCase(StringView text, in: Allocator storage): AsciiFoldedString fails AllocError;
}

export struct Unicode
{
    export func EqualsNormalized(StringView left, StringView right,
        NormalizationForm form): bool [pure, noalloc];
    export func EqualsCaseFolded(StringView left, StringView right): bool [pure, noalloc];
    export func CompareCaseFolded(StringView left, StringView right): Ordering [pure, noalloc];
    export func ContainsCaseFolded(StringView text, StringView needle): bool [pure, noalloc];
    export func EqualsCaseless(StringView left, StringView right): bool [pure, noalloc];
    export func Normalize(StringView text, NormalizationForm form,
        in: Allocator storage): String fails AllocError;
    export func Normalize(StringView text, NormalizationForm form,
        change StringBuilder into) fails AllocError;
    export func CaseFold(StringView text, in: Allocator storage): String fails AllocError;
    export func CaseFold(StringView text, change StringBuilder into) fails AllocError;
    export func CanonicalCaseless(StringView text, in: Allocator storage): UnicodeCaselessString fails AllocError;
}

export enum CollationStrength { Primary, Secondary, Tertiary, Identical }
export struct Locale { export func Parse(StringView tag): Locale fails LocaleError; }
export struct Collator
{
    export func Create(Locale locale, CollationStrength strength,
        in: Allocator storage): Collator fails GlobalizationError;
    export func Compare(self, StringView left, StringView right): Ordering [pure, noalloc];
}
export struct Globalization
{
    export func ToUpper(StringView text, Locale locale, in: Allocator storage): String fails GlobalizationError;
    export func Format[T,W](T value, Locale locale, change W into) fails W.Error
        requires W: TextWriter;
    export func ParseDecimal(StringView text, Locale locale): Decimal fails GlobalizationError;
    export func FormatDateTime[W](ZonedDateTime value, Locale locale,
        DateTimeStyle style, change W into) fails W.Error
        requires W: TextWriter;
}
export enum DateTimeStyle { Short, Medium, Long, Full }

export struct List[T]
{
    export func Create(usize capacity, in: Allocator storage,
        using Discharge[T] discharge): List[T] fails AllocError;
    export func Count(self): usize;
    export func Capacity(self): usize;
    export func IsEmpty(self): bool;
    export func GetChecked(self, usize index): Option[View[T]];
    export func Set(change self, usize index, take T value): T fails Rejected[T,BoundsError];
    export func Add(change self, take T value) fails Rejected[T,AllocError];
    export func AddReserved(change self, take T value);
    export func Reserve(change self, usize additional) fails AllocError;
    export func Remove(change self, usize index): Option[T];
    export func Drain(change self, func take consumer(T) [no_panic, no_trap]);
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
    export func Create(take T value, in: Allocator storage,
        using Discharge[T] discharge): Box[T] fails AllocError;
    export func Get(self): View[T];
    export func GetMut(change self): MutView[T];
    export func IntoInner(take self): T;
    @cleanup export func Release(take self);
}
export struct CallableBox
{
    // F is inferred from the expected Box[erased <callable>] target. It fixes
    // invocation kind, execution ceiling, failure, and argument/result types.
    export func Erase[F](take F callable, in: Allocator storage,
        using Discharge[F] callableDischarge): Box[erased F] fails AllocError;
}

export enum CancellationReason { Requested, ParentFailed, DeadlineElapsed }
export opaque PanicReport: i32 { }
export union CancellationOutcome[T]
{
    Completed(T),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
export view struct IoAuthority { }
export view struct Executor { }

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
    export func Register(usize capacity, using IoAuthority io,
        in: Allocator storage): IoBuffer fails AllocError;
    export func AsMutableSpan(change self): MutableByteSpan;
    @cleanup export func Unregister(take self);
}

export opaque Instant
{
    export func FromUnix(i64 seconds, u32 nanoseconds): Instant fails TimeError;
    export func ParseIso(StringView text): Instant fails TimeParseError;
    export func Add(self, Duration duration): Instant fails TimeError;
    export func Subtract(self, Duration duration): Instant fails TimeError;
    export func Since(self, Instant earlier): Duration fails TimeError;
}
export opaque Duration
{
    export func Seconds(i64 value): Duration;
    export func Minutes(i64 value): Duration fails TimeError;
    export func Hours(i64 value): Duration fails TimeError;
}
export opaque LocalDate
{
    export func Create(i32 year, u8 month, u8 day): LocalDate fails TimeError;
    export func ParseIso(StringView text): LocalDate fails TimeParseError;
    export func Add(self, Period period, DateAdjustment adjustment): LocalDate fails TimeError;
}
export opaque LocalTime
{
    export func ParseIso(StringView text): LocalTime fails TimeParseError;
}
export opaque LocalDateTime
{
    export func Create(i32 year, u8 month, u8 day, u8 hour, u8 minute): LocalDateTime fails TimeError;
    export func AtOffset(self, Offset offset): OffsetDateTime;
    export func ParseIso(StringView text): LocalDateTime fails TimeParseError;
    export func Add(self, Period period, DateAdjustment adjustment): LocalDateTime fails TimeError;
}
export opaque Offset
{
    export func CreateSeconds(i32 seconds): Offset fails TimeError;
    export func ParseIso(StringView text): Offset fails TimeParseError;
}
export opaque OffsetDateTime
{
    export func ParseIso(StringView text): OffsetDateTime fails TimeParseError;
    export func Instant(self): Instant;
}
export opaque Period
{
    export func Create(i64 years = 0, i64 months = 0, i64 weeks = 0,
        i64 days = 0, i64 hours = 0, i64 minutes = 0,
        i64 seconds = 0, i64 nanoseconds = 0): Period;
    export func Years(i64 value): Period;
    export func Months(i64 value): Period;
    export func Weeks(i64 value): Period;
    export func Days(i64 value): Period;
    export func Hours(i64 value): Period;
    export func Minutes(i64 value): Period;
    export func Seconds(i64 value): Period;
    export func Nanoseconds(i64 value): Period;
}
export opaque Interval
{
    export func Create(Instant start, Instant end): Interval fails TimeError;
}

export enum DateAdjustment { Reject, Clamp }

export opaque TimeZoneId
{
    export func Parse(StringView text): TimeZoneId fails TimeParseError;
}
export opaque TimeZoneDatabaseIdentity;
@move_only
export struct TimeZoneDatabase
{
    export func Identity(self): TimeZoneDatabaseIdentity;
    export func Get(self, TimeZoneId id): Option[TimeZone]
        [pure, noalloc, backing(self)];
}
export view struct TimeZone
{
    export func Id(self): TimeZoneId;
    export func DatabaseIdentity(self): TimeZoneDatabaseIdentity;
    export func At(self, Instant instant): ZonedDateTime [pure, noalloc];
    export func Map(self, LocalDateTime local): ZoneMapping
        [pure, noalloc, backing(self)];
    export func AddCalendar(self, ZonedDateTime zoned, Period period,
        DateAdjustment adjustment, ZoneResolver resolver): ZonedDateTime fails ZoneResolveError;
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
    AmbiguousTimePolicy Ambiguous;
    SkippedTimePolicy Skipped;
    export func Resolve(self, ZoneMapping mapping): ZonedDateTime fails ZoneResolveError;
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
    func After(self, Duration duration): Deadline[Self.Domain]
        [uses(MonotonicClockRead)];
}
export opaque MonotonicInstant[C]
{
    export func Compare(self, MonotonicInstant[C] other): Ordering [pure, noalloc];
    export func Since(self, MonotonicInstant[C] earlier): Duration fails TimeError;
}
export opaque Deadline[C]
{
    export func Earliest(self, Deadline[C] other): Deadline[C] [pure, noalloc];
    export func Compare(self, Deadline[C] other): Ordering [pure, noalloc];
    export func HasElapsed(self, MonotonicInstant[C] now): bool [pure, noalloc];
}
@move_only
export struct FakeClock
{
    export func Create(Instant start): FakeClock;
    export func Now(self): Instant [uses(WallClockRead)];
    export func Advance(change self, Duration duration) fails TimeError;
}
export conform FakeClock to Clock;
@move_only
export struct FakeMonotonicClock[C]
{
    export func Advance(change self, Duration duration) fails TimeError;
}
export struct FakeMonotonic
{
    export type Body[C,R,E] =
        scoped func take(Runtime[C], change FakeMonotonicClock[C]): R fails E suspends;
    @generative(C)
    export func Run[C,R,E](RuntimeConfig config,
        take Body[C,R,E] body, using Discharge[Body[C,R,E]] bodyDischarge,
        in: Allocator storage): R fails RuntimeRunError[E] suspends;
}
export conform[C] FakeMonotonicClock[C] to MonotonicClock
{
    type Domain = C;
    func Now(self): MonotonicInstant[C] [uses(MonotonicClockRead)];
    func After(self, Duration duration): Deadline[C]
        [uses(MonotonicClockRead)];
}
export struct SystemTimeZones
{
    export func Load(in: Allocator storage): TimeZoneDatabase
        fails TimeZoneLoadError [uses(FileSystem, Environment)];
}
export struct PinnedTimeZones
{
    export func Load(in: Allocator storage): TimeZoneDatabase
        fails TimeZoneLoadError;
}
export struct SystemTimeZone
{
    export func Detect(in: Allocator storage): TimeZoneId
        fails TimeZoneDetectError [uses(Environment)];
}
```

```buk
export interface Reader { type Error; func Read(change self, change MutableByteSpan into): usize fails Self.Error; }
export interface Writer { type Error; func Write(change self, ByteSpan bytes): usize fails Self.Error; }

export view struct Args
{
    export func Current(): Args;
    export func Get(self, usize index): Option[OsStringView];
    export func ToOwned(self, in: Allocator storage): OwnedArgs fails AllocError;
}

export view struct OsStringView
{
    export func ToText(self): StringView fails NativeTextError;
    export func ToOwned(self, in: Allocator storage): OsString fails AllocError;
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
    export func Get(self, usize index): Option[OsStringView];
}
export union PathFromTextError
{
    Allocation(AllocError),
    EmbeddedNul,
}
@move_only
export struct Path
{
    export func FromText(StringView value, in: Allocator storage): Path fails PathFromTextError;
    export func FromOsString(OsStringView value, in: Allocator storage): Path fails AllocError;
    export func AsView(self): PathView;
}

export view struct PathView
{
    export func ToText(self): StringView fails NativeTextError;
    export func ToOwned(self, in: Allocator storage): Path fails AllocError;
}

export struct CString
{
    export func Copy(StringView text, in: Allocator storage): CString fails CStringError;
    export func AsCStr(self): CStr;
}

@move_only
export struct NativePathArg
{
    export func Copy(PathView path, in: Allocator storage): NativePathArg fails NativePathError;
    export unsafe func AsPointer(self): Ptr[C.Void];
}

@move_only
@must_drop
export struct File
{
    export func OpenRead(PathView path): File fails OpenError;
    export func OpenWrite(PathView path): FileWriter fails OpenError;
    export func OpenAppend(PathView path): FileWriter fails OpenError;
    export func ReadAll(PathView path, in: Allocator storage): OwnedBytes fails ReadAllError;
    export func Read(change self, change MutableByteSpan into): usize fails ReadError;
    @cleanup export func Close(take self);
    export func DuplicateHandle(self): File fails DuplicateError;
}

@move_only
@must_drop
export struct FileWriter
{
    export func Write(change self, ByteSpan bytes): usize fails WriteError;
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
export union ChildOutcome[T,E]
{
    Completed(T),
    Failed(E),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
export union ScopeEvent[E]
{
    Observed { usize Index },
    DeferredCompleted { usize Index },
    DeferredFailed { usize Index, E Error },
    DeferredCancelled { usize Index, CancellationReason Reason },
    DeferredPanicked { usize Index, PanicReport Report },
}
export type ChildWork[T,E] = scoped func take(): T fails E suspends;
@move_only
@must_drop
export union ScopeSpawn[T,E]
{
    Started(Child[T,E]),
    Capacity { ChildWork[T,E] Work },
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
export struct Scope[E]
{
    export func Create(Executor executor, ScopePolicy policy, usize capacity,
        in: Allocator storage, using Discharge[ScopeEvent[E]] eventDischarge): Scope[E] fails AllocError;
    export func Spawn[T](change self, take ChildWork[T,E] work,
        using Discharge[T] childDischarge): ScopeSpawn[T,E];
    export func Finish(take self): ScopeOutcome[E] suspends;
    @cleanup export func Abandon(take self);
}

// Discharge providers are synthesized only for obligation-free event and child
// payloads.

@move_only
@must_drop
export struct Child[T,E]
{
    export func Join(take self): ChildOutcome[T,E] suspends;
    @cleanup export func DeferToScope(take self);
}

@must_drop
export union BlockingSubmit[R,E]
{
    Submitted(Operation[Result[R,E]]),
    Capacity { func take(): R fails E Work },
}
export view struct BlockingExecutor[C]
{
    export func Run[R,E](self, func take work(): R fails E,
        using Discharge[Result[R,E]] resultDischarge): BlockingSubmit[R,E];
}

export opaque RuntimeConfig
{
    export func Create(usize workers, usize queueCapacity,
        usize frameCapacity, usize frameBytes): RuntimeConfig fails RuntimeConfigError;
}
export enum RuntimeConfigError
{
    ZeroWorkers,
    ZeroQueueCapacity,
    ZeroFrameCapacity,
    ZeroFrameBytes,
    UnsupportedWorkerCount,
    UnsupportedQueueCapacity,
    UnsupportedFrameCapacity,
    UnsupportedFrameBytes,
    QueueBelowFrameCapacity,
}
export opaque IoOpenError;
export opaque ReadAllError;
export union RuntimeRunError[E]
{
    Start(AllocError),
    Body(E),
    Capacity(RuntimeCapacityError),
    Panicked(i32),
}
export enum RuntimeCapacityError
{
    FrameSlotsExhausted,
    FrameTooLarge,
}
export view struct RuntimeMonotonicClock[C] { }
export conform[C] RuntimeMonotonicClock[C] to MonotonicClock
{
    type Domain = C;
    func Now(self): MonotonicInstant[C] [uses(MonotonicClockRead)];
    func After(self, Duration duration): Deadline[C]
        [uses(MonotonicClockRead)];
}
export view struct Runtime[C]
{
    export func Yield(self);
    export func Monotonic(self): RuntimeMonotonicClock[C];
    export func Io(self): IoAuthority;
    export func Workers(self): Executor;
    export func Blocking(self): BlockingExecutor[C];
}
export type RuntimeHostBody[C,R,E] =
    scoped func take(Runtime[C]): R fails E suspends;
export struct RuntimeHost
{
    @generative(C)
    export func Run[C,R,E](RuntimeConfig config,
        take RuntimeHostBody[C,R,E] body,
        using Discharge[RuntimeHostBody[C,R,E]] bodyDischarge,
        in: Allocator storage): R fails RuntimeRunError[E];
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
    export func Create[T,C](usize capacity, using Runtime[C] runtime,
        in: Allocator storage, using Discharge[T] discharge): (Sender[T,C], Receiver[T,C]) fails AllocError;
}

export union SelectOutcome[A,B]
{
    First(A),
    Second(B),
    DeadlineElapsed,
}
@move_only
@must_drop
export struct DrainSet
{
    export func Finish(take self) suspends;
    export func DeferTo[E](take self, change Scope[E] scope);
    @cleanup export func DeferToRuntime(take self);
}
export struct Select
{
    export func Two[A,B,C](take Operation[A] first, take Operation[B] second,
        Deadline[C] deadline, using Runtime[C] runtime,
        in: Allocator storage, using Discharge[A] firstDischarge,
        using Discharge[B] secondDischarge): SelectResult[A,B] suspends;
    export func TwoAndDrain[A,B,C](take Operation[A] first, take Operation[B] second,
        Deadline[C] deadline, using Runtime[C] runtime,
        in: Allocator storage, using Discharge[A] firstDischarge,
        using Discharge[B] secondDischarge): SelectAndDrainResult[A,B] suspends;
}
export union SelectResult[A,B]
{
    Selected { SelectOutcome[A,B] Outcome, DrainSet Draining },
    AllocationRejected {
        Operation[A] First,
        Operation[B] Second,
        AllocError Error,
    },
}
export union SelectAndDrainResult[A,B]
{
    Selected(SelectOutcome[A,B]),
    AllocationRejected {
        Operation[A] First,
        Operation[B] Second,
        AllocError Error,
    },
}

@move_only
@must_drop
export struct Sender[T,C]
{
    export func Retain(self): Sender[T,C] [noalloc];
    export func Send(self, take T item) fails SendError[T] suspends;
    export func SendUntil(self, take T item, Deadline[C] deadline): SendUntil[T]
        fails SendError[T] suspends;
    export func TrySend(self, take T item): TrySend[T];
    export func SendBlocking(self, take T item) fails SendError[T] [Blocking];
    @cleanup export func Close(take self);
}

@move_only
@must_drop
export struct Receiver[T,C]
{
    export func Receive(self): Option[T] fails ReceiveError suspends;
    export func ReceiveUntil(self, Deadline[C] deadline): DeadlineOutcome[Option[T]] fails ReceiveError suspends;
    export func BeginReceive(self): Operation[Result[Option[T],ReceiveError]];
    export func Drain(change self, func change consumer(take T) [no_panic, no_trap]);
    export func Finish(take self);
    @cleanup export func Abandon(take self);
}

export struct Supervisor
{
    export func Start[E](change self, func take service() fails E suspends): ServiceHandle[E];
}

@move_only
@must_drop
export struct ServiceHandle[E]
{
    export func Stop(take self) fails E suspends;
    @cleanup export func Abandon(take self);
}

@move_only
@must_drop
export struct Shared[T]
{
    export func Create(take T value, in: Allocator storage,
        using Discharge[T] payloadDischarge): Shared[T] fails AllocError;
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
@must_drop
export union ThreadSpawn[T,E]
{
    Started(ThreadHandle[T,E]),
    NotStarted { func take(): T fails E Work, ThreadStartError Error },
}
@must_drop
export union ScopedSpawn[E]
{
    Started,
    NotStarted { scoped func take() fails E Work, ThreadStartError Error },
    Capacity { scoped func take() fails E Work },
}
export union ThreadScopeEvent[E]
{
    Body(ThreadOutcome[Unit,E]),
    Child { usize Index, ThreadOutcome[Unit,E] Outcome },
    StartRejected { usize Index, ThreadStartError Error },
}
@move_only
@must_drop
export struct ThreadScopeOutcome[E]
{
    export func IntoEvents(take self): opaque Iterator;
}
@move_only
@must_drop
export struct ThreadHandle[T,E]
{
    export func Join(take self): ThreadOutcome[T,E] [uses(Thread), Blocking];
}
export struct Thread
{
    export func Spawn[T,E](
        func take work(): T fails E,
        in: Allocator storage,
    ): ThreadSpawn[T,E] [uses(Thread)];
    export type ScopeBody[E] = scoped func take(change ThreadScope[E]) fails E;
    export func Scope[E](usize capacity,
        take ScopeBody[E] body, using Discharge[ScopeBody[E]] bodyDischarge,
        in: Allocator storage): ThreadScopeOutcome[E]
        fails AllocError [uses(Thread), Blocking];
}
export view struct ThreadScope[E]
{
    export func Spawn(change self, func take work() fails E): ScopedSpawn[E];
}
```

```buk
module Std.Sync;

export union InnerState[T] { Healthy(T), Poisoned(T) }
export union LockCreateError { Allocation(AllocError), Native(i32) }
export struct MutexStartFailure[T] { T Value; LockCreateError Error; }
export union MutexCreate[T] { Created(Mutex[T]), NotCreated(MutexStartFailure[T]) }
export struct RwLockStartFailure[T] { T Value; LockCreateError Error; }
export union RwLockCreate[T] { Created(RwLock[T]), NotCreated(RwLockStartFailure[T]) }

@move_only
@must_drop
export struct Mutex[T]
{
    export func Create(take T value, using Discharge[T] payloadDischarge,
        in: Allocator storage): MutexCreate[T];
    export func WithLock[R,E](self,
        func action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func Lock(self): MutexGuard[T] [uses(Thread), Blocking];
    export func Repair[R,E](self,
        func action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func IntoInner(take self): InnerState[T];
    @cleanup export func Release(take self);
}
@move_only
@must_drop
export struct RwLock[T]
{
    export func Create(take T value, using Discharge[T] payloadDischarge,
        in: Allocator storage): RwLockCreate[T];
    export func WithRead[R,E](self, func action(T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func WithWrite[R,E](self,
        func action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
    export func ReadLock(self): ReadGuard[T] [uses(Thread), Blocking];
    export func WriteLock(self): WriteGuard[T] [uses(Thread), Blocking];
    export func Repair[R,E](self,
        func action(change T): R fails E [nonblocking]): R fails E [uses(Thread), Blocking];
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
    export func Create(using Discharge[T] payloadDischarge,
        in: Allocator storage): Once[T] fails LockCreateError;
    export func GetOrInit[E](self, func init(): T fails E): View[T] fails E [uses(Thread), Blocking];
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
    export func Create(T value): Atomic[T];
    export func Load(self, LoadOrder order): T [uses(Thread), Blocking];
    export func Store(self, T value, StoreOrder order) [uses(Thread), Blocking];
    export func Exchange(self, T value, RmwOrder order): T
        [uses(Thread), Blocking];
    export func FetchAdd(self, T value, RmwOrder order): T
        [uses(Thread), Blocking] requires T: AtomicInteger;
    export func CompareExchange(self, T expected, T desired,
        RmwOrder success, CompareFailureOrder failure): CompareExchange[T] [uses(Thread), Blocking];
    export func CompareExchangeWeak(self, T expected, T desired,
        RmwOrder success, CompareFailureOrder failure): WeakCompareExchange[T] [uses(Thread), Blocking];
    export const IsAlwaysLockFree: bool;
}
```

```buk
module Std.Runtime;

export struct RuntimeMutexStartFailure[T] { T Value; Std.Sync.LockCreateError Error; }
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
    export func Create(take T value, using Runtime[C] runtime,
        using Discharge[T] payloadDischarge, in: Allocator storage): RuntimeMutexCreate[T,C];
    export func WithLock[R,E](self,
        func action(change T): R fails E [nonblocking]): R fails E suspends;
    export func WithLockUntil[R,E](self, Deadline[C] deadline,
        func action(change T): R fails E [nonblocking]): DeadlineOutcome[R] fails E suspends;
    export func Repair[R,E](self,
        func action(change T): R fails E [nonblocking]): R fails E suspends;
    export func IntoInner(take self): Std.Sync.InnerState[T];
    @cleanup export func Release(take self);
}
@move_only
@must_drop
export struct Semaphore[C]
{
    export func Create(usize initial, usize maximum, using Runtime[C] runtime,
        in: Allocator storage): Semaphore[C] fails SyncError;
    export func Acquire(self): Permit[C] suspends;
    export func AcquireUntil(self, Deadline[C] deadline): DeadlineOutcome[Permit[C]] suspends;
    @cleanup export func Release(take self);
}
@move_only
@must_drop export struct Permit[C] { @cleanup export func Release(take self); }
@move_only
@must_drop
export struct ManualResetSignal[C]
{
    export func Create(bool initiallySet, using Runtime[C] runtime,
        in: Allocator storage): ManualResetSignal[C] fails AllocError;
    export func Set(self);
    export func Reset(self);
    export func Wait(self) suspends;
    export func WaitUntil(self, Deadline[C] deadline): DeadlineOutcome[Unit] suspends;
    @cleanup export func Release(take self);
}

export interface ParallelSumValue { }
export interface ParallelUnorderedSumValue { }
@move_only
@must_drop
export struct ParallelExecutor[C]
{
    export func Create(usize workers, usize capacity, using Runtime[C] runtime,
        in: Allocator storage): ParallelExecutor[C] fails AllocError;
    export func ForEach[I](self, take I iterator,
        func action(take I.Item) [nonblocking, no_panic, no_trap],
        using Discharge[I.Item] itemDischarge) suspends
        requires I: Iterator[Error = Never];
    export func SumOrdered[I,T](self, take I iterator): T suspends
        requires I: Iterator[Item = T, Error = Never], T: ParallelSumValue;
    export func SumUnordered[I,T](self, take I iterator): T suspends
        requires I: Iterator[Item = T, Error = Never],
              T: ParallelUnorderedSumValue;
    @cleanup export func Release(take self);
}
```

Scope is MoveOnly/MustDrop; Abandon is Direct, infallible containment cleanup
that requests cancellation and transfers drain to the runtime owner. Shared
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

`Select` accepts a fixed set of Operation/channel alternatives plus explicit
storage. `Two` exposes a ready typed source-tagged winner together with a
MustDrop DrainSet that owns every undrained loser and retained loan. Finish
waits for terminal drain; DeferTo/DeferToRuntime transfers that obligation to
authenticated containment. `TwoAndDrain` is the explicit strict convenience
that drains before returning. `Deadline` is monotonic, domain-typed, and
combines by earliest matching-domain value.
`BlockingExecutor.Run` requires a
bounded executor, take callable, result/failure types, and explicit drain policy.

Collections expose Create/Count/Capacity/GetChecked/Add/Set/Remove/Reserve and
the Iterator trio defined in [collections](collections.md). Text, byte cursors,
formatting, JSON, paths, process, and time signatures are owned by their topic
documents and use the same failure/storage conventions.

## Raw C and external completion substrate

```buk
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
    export func Complete(take self, take T value);
    export func AbandonAfterDrain(take self, CancellationReason reason);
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

The [N1–N12 matrix](../roadmap/claude-follow-up-reassessment-2026-09-14.md)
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

```buk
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
