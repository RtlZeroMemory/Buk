# Temporal Semantics

This document owns Buk temporal values, zones, clocks, deadlines, machine
formatting, persistence, and their data identities. There is no catch-all
`DateTime`, ambient current zone, global `Now`, or implicit local-time
interpretation. A value's nominal type states what it represents.

## Exact and civil values

`Instant` is one point on a Unix/POSIX-like global timeline. Its canonical
representation is signed epoch seconds plus normalized nanoseconds,
`0 <= nanos < 1_000_000_000`; implementations retain at least signed i64
seconds rather than narrowing the whole value to an i64 nanosecond count. Leap
seconds are not separately represented. Parsing `23:59:60` fails
`UnsupportedLeapSecond`.

`Duration` is signed exact elapsed seconds plus normalized nanoseconds.
`Duration.Hours(24)` is exactly 86,400 seconds. Exact arithmetic uses the
checked `Instant.Add`, `Instant.Subtract`, and `Instant.Since` methods.
Instant and Duration implement Eq/Hash/Ord.

`LocalDate` is an ISO/proleptic-Gregorian civil date. `LocalTime` is a civil
time of day. `LocalDateTime` is their product. None contains an offset, zone,
Instant, current-machine interpretation, or arbitrary CalendarSystem.
LocalDate, LocalTime, and LocalDateTime implement field Eq/Hash/Ord.

`Offset` is a fixed UTC displacement in whole seconds from `-18:00:00` through
`+18:00:00`, not a named zone. `OffsetDateTime` is LocalDateTime plus Offset,
identifies an Instant, and preserves its supplied offset. Its Eq/Hash law uses
local fields plus offset; two values at the same Instant can remain unequal.
Timeline comparison is explicitly `left.Instant()` versus `right.Instant()`;
OffsetDateTime has no natural Ord.

`Period` contains calendar-relative years, months, weeks, days, hours, minutes,
seconds, and nanoseconds. Structural Eq/Hash compares components; Period has no
Ord and is never implicitly converted to Duration. `Period.Days(1)` is not
universally `Duration.Hours(24)`.

Calendar arithmetic requires `DateAdjustment.Reject` or `.Clamp`. LocalDate
accepts date components only; LocalDateTime accepts all Period components.
Application order is years, months, weeks/days, then hours/minutes/seconds/
nanoseconds, with checked overflow and the one named adjustment policy.
There is no hidden month-end rule. `2024-02-29 + Period.Years(1)` rejects under
.Reject and becomes `2025-02-28` under .Clamp. ZonedDateTime has no `+ Period`;
explicit `zone.AddCalendar(zoned, period, adjustment:, resolver:)` checks that
zone/database identity matches before remapping civil time. Exact movement uses
`zoned.Instant().Add(duration)`.

`Interval.Create(start,end)` creates a half-open global interval `[start,end)`.
Equal endpoints form an empty interval; reversed endpoints fail. Adjacent
intervals do not overlap.

```rust
let exact = instant.Add(Duration.Hours(24));
let next = date.Add(Period.Months(1), adjustment: .Clamp);
let window = Interval.Create(start, end);
```

LocalDateTime cannot implicitly become Instant. Diagnostics require one of:

```rust
let instant = clock.Now();
let local = LocalDateTime.Create(
    year: 2026,
    month: 8,
    day: 25,
    hour: 14,
    minute: 30,
);
let fixed = local.AtOffset(offset);
let mapping = zone.Map(local);
```

## Zones and TZDB

`TimeZoneId` is a nominal canonical IANA-style identifier. Parsing validates
syntax, not membership; abbreviations such as CST/IST/EST are display labels,
not authoritative IDs.

`TimeZoneDatabaseIdentity` contains database family (initially IANA), version,
content hash, and generator/schema identity. `TimeZoneDatabase` owns immutable,
validated rule data through automatic StorageReclaim rather than MustDrop.
`Get(id)` returns Option. A returned TimeZone and its
ZoneInterval views are backed by that database. Once loaded, `At` and `Map`
perform no OS, network, package, or global-state reads.

ZoneInterval is a half-open Instant interval with one Offset and optional
display abbreviation. Local mapping preserves all information:

```rust
union ZoneMapping
{
    Unique(ZonedDateTime),
    Ambiguous { ZonedDateTime Earlier, ZonedDateTime Later },
    Skipped {
        LocalDateTime Local,
        ZoneInterval Before,
        ZoneInterval After,
    },
}
```

Ambiguous values are ordered by Instant. `ZoneResolver` has
`AmbiguousTimePolicy { Reject, Earlier, Later }` and
`SkippedTimePolicy { Reject, ShiftForward, ShiftBackward }`. Strict is
Reject/Reject; Lenient is Earlier/ShiftForward. Shift policies add/subtract the
gap duration from the requested local value rather than snapping to an edge.

```rust
let zone = match zones.Get(TimeZoneId.Parse("Europe/Vienna"))
{
    .Some(value) => value,
    .None => fail .UnknownTimeZone,
};

match zone.Map(local)
{
    .Unique(value) => Use(value),
    .Ambiguous { Earlier, Later } => Choose(Earlier, Later),
    .Skipped { Before, After, .. } => fail .LocalTimeDoesNotExist,
}
```

ZonedDateTime is a self-contained resolved value whose Eq/Hash identity
includes Instant, TimeZoneId, resolved Offset, and TimeZoneDatabaseIdentity. It
does not retain a database loan and never reinterprets itself under newer data.
It has no natural Ord; compare `.Instant()` for timeline order. Accessors also
expose ZoneId, resolved Offset, and DatabaseIdentity without consulting data.

Future civil intent remains LocalDateTime + TimeZoneId + ZoneResolver until an
explicit scheduling boundary resolves it against a chosen database. It is not
prematurely frozen as ZonedDateTime.

Pinned IANA data is an optional independently included `Buk.Time.Zones`
physical package publishing `Std.Time.Zones`; `PinnedTimeZones.Load(in: storage)`
acquires its deterministic embedded database. Zone-free programs carry no TZDB
payload. `SystemTimeZones.Load()` and `SystemTimeZone.Detect()` are explicit,
effectful, deployment-dependent Platform providers and are never defaults.

## Clocks and deadlines

`Clock` is an effectful wall-clock capability returning Instant. SystemClock
may jump because of clock correction and is never used for elapsed time or
timeouts. FakeClock is explicit mutable test state; tests advance it without
global monkeypatching or sleep.

Monotonic time is a separate nominal domain:

```rust
interface MonotonicClock
{
    type Domain;
    func Now(self): MonotonicInstant[Self.Domain];
}
```

Runtime deadlines use active monotonic time excluding machine suspend, with
no early expiry and no portable bound on late scheduling. Windows uses
QueryUnbiasedInterruptTimePrecise (the explicitly qualified older alternative
is QueryUnbiasedInterruptTime), Linux CLOCK_MONOTONIC, and Darwin
mach_absolute_time. Native wait rounding is upward and expiry rechecks the
semantic clock. [Runtime machinery](runtime-machinery.md) owns one-shot
deadline settlement, shielding and the embedded per-task timer.

MonotonicInstant[C] compares/subtracts only within the same C, has no wall/civil
conversion, and is not durable data. Deadline[C] uses that domain. Domain is
normally inferred. `RuntimeHost.Run` is the production scoped generative
factory. `FakeMonotonic.Run` is its deterministic testing counterpart: each
dynamic invocation introduces a fresh compiler-owned C, passes its sole fake
timeline plus the matching Runtime[C] into a nonescaping callback, and rejects C in the callback result,
failure, stored state, or escaping capture. Repeated and concurrent invocations
therefore share neither type authority nor mutable global state. The fake
implements MonotonicClock with Domain=C and may advance but never move backward.

```rust
union FakeTimeTestError
{
    Config(RuntimeConfigError),
    Runtime(RuntimeRunError[TimeError]),
}

func TestFakeTime(in storage: Allocator) fails FakeTimeTestError
{
    let pools = [TaskPool { Bytes: 2048, Count: 16 }];
    let config = RuntimeConfig.Create(
        workers: 1,
        taskPools: pools.AsSpan(),
    ) catch { error => fail .Config(error), };
    await FakeMonotonic.Run(
        config,
        |runtime, change monotonic|
        {
            let deadline = runtime.Monotonic().After(Duration.Seconds(5));
            monotonic.Advance(Duration.Seconds(5));
            Assert(deadline.HasElapsed(runtime.Monotonic().Now()));
        },
        in: storage,
    ) catch { error => fail .Runtime(error), };
}
```

Run and its callback are Selectable: suspending runtime synchronization tests
remain inside the clock domain, while an all-Direct body specializes away its
await and scheduler machinery.

All runtime, task, mutex, channel, semaphore, select, socket, and operation
timeouts use monotonic Deadline. A duration overload captures a deadline at
operation start; `*Until` accepts a matching Deadline. Wall-clock correction
cannot affect it.

```rust
let deadline = runtime.Monotonic().After(Duration.Seconds(5));
await receiver.ReceiveUntil(deadline: deadline);
```

Timeout/DeadlineElapsed, cancellation, typed operation failure, success, and
Panic and Trap remain distinct. Cancellation races retain the ordinary terminal-drain
and ownership rules. Lock timing diagnostics also use monotonic time and are
observations only.

## Parsing, formatting, and persistence

`ParseIso` is strict typed failure with TimeParseError and no locale. Machine
formatting is deterministic, direct-to-sink, and compiler-checks the `iso`
specifier. Foundation has no general dynamic temporal-pattern language.
Strict RFC3339 is a separately named codec and rejects unsupported year/offset
precision rather than rounding.

```rust
let instant = Instant.ParseIso(text);
writer.Write($"{instant:iso}");
let owned = String.Format($"{instant:iso}", in: arena);
```

Human presentation uses explicit Globalization data:

```rust
Globalization.FormatDateTime(
    zoned,
    locale: german,
    style: .Long,
    into: change writer,
);
```

It formats the stored resolution and does not re-resolve or consult an ambient
locale/zone.

Persistence is type-directed:

- Instant stores epoch seconds+nanos or exact canonical UTC text.
- LocalDateTime stores no zone and deserialization infers none.
- OffsetDateTime preserves its supplied offset.
- loaded TimeZone handles are not serializable.
- durable ZonedDateTime stores Instant, TimeZoneId, resolved Offset, and
  TimeZoneDatabaseIdentity for structural replay without reinterpretation.
  Proving zone-rule membership additionally requires the exact matching
  database or schema-carried authenticated resolution evidence; identity
  metadata alone is not the rule table.
- future intent stores LocalDateTime, TimeZoneId, and ZoneResolver.

Database adapters use Instant for exact events, OffsetDateTime when source
offset matters, local+zone+resolver for future appointments, and ZonedDateTime
for resolved zoned values. There is no generic database DateTime/timestamp
inference.

## Compiler and evidence

HIR/MIR retain nominal temporal construction, exact/calendar arithmetic,
zone mapping/resolution, clock reads, deadline domains, timeout races, typed
formatting, and persistence schemas until verified lowering. They never erase
all temporal values into generic timestamps early.

Queries key TZDB family/version/content/generator, temporal schema, runtime
monotonic domain and scheduler policy, and observed Globalization identity.
Current clock readings are never cache keys. `.bki` projects public clock
effects, deadline-domain relations, resolver/adjustment policy, comparison law,
wire contract, and exact data dependencies without private representation.

Tests cover pre-epoch/nanosecond round trips, leap-second rejection, Jan 31 and
leap-year adjustment, unique/ambiguous/skipped mappings, TZDB replay/version
change, host-provider variance, wall-clock jumps, mixed monotonic domains,
fake-time timeout/cancellation races, and locale/zone independence.
