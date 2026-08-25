# Standard Library Testing

This document owns Buk-facing tests, expectations, goldens, properties, fuzz,
and benchmarks. Compiler validation scheduling is in
[development testing](../development/testing-strategy.md).

Tests are ordinary typed functions with generated discovery:

    @test
    func ParserAcceptsHeader() fails TestError
    {
        let header = Parser.ParseHeader(b"BUK1\x00\x01");
        Expect.Equal(.Buk, header.Kind);
    }

There is no reflection or hidden global registration. Direct and Suspending
tests use explicit runner policy/runtime scope.

The small Expect surface covers booleans, Equal/NotEqual with Eq+Debug,
Some/None, typed failure, explicit panic-boundary tests, bytes/text, and
diagnostics. Expectation failure is structured test failure, not process abort.

Primitive floats use `Expect.FloatApprox` or explicit total-bit/total-order
checks and do not gain Eq for test convenience. Generated discovery uses the
same typed meta/derive queries, receipts, provenance, and expansion inspection.

Table/case identity appears in deterministic output.

Golden comparison is read-only normally. Update is an explicit command that
lists every file. Normalization such as newline/path placeholders is declared.

Property tests record/replay seeds and shrink deterministically under explicit
resource/storage limits. Fuzz targets record corpus, seed, timeout, memory,
sanitizer/toolchain, and distinguish crash/trap/hang/invalid state.

Benchmarks separate setup/measure/teardown and record warmup, iterations, clock,
platform, build identity, and distribution. One timing is not a conclusion.

Std.Testing is test-target-only. Tests obey ordinary use, failure, storage,
capability, and async rules. Root test Arena/Runtime exist only when explicitly
requested, never as ambient language services.

Unicode fixtures bind UnicodeDataIdentity and cover invalid admission,
boundaries, empty/combining/ZWJ/regional graphemes, Rune offsets, ordinal/hash
laws, ASCII/Unicode caseless algorithms, and native path round trips.
Globalization fixtures bind explicit locale/data and attack Turkish I plus
ambient machine/process/thread influence. SIMD fixtures compare scalar and
portable results, tails, bounds, float/overflow, split/scalar fallback, and
hardware-exercised ISA.

Temporal fixtures cover pre-epoch/nanosecond round trips, leap-second
rejection, month/leap adjustment, unique/ambiguous/skipped mappings, TZDB
version replay, host-provider variance, wall-clock jumps, mixed monotonic
domains, and FakeClock/FakeMonotonicClock without sleeps.
Each `FakeMonotonic.Run` invocation receives one fresh scoped Runtime/domain and
its controlling fake clock. Tests cover
repeat and concurrent invocation plus rejection of returned, stored, or
captured domain-bearing values.

Concurrency fixtures cover scoped arena reads/disjoint writes, forgotten Join,
worker failure/Panic and fatal-Trap domain behavior, guard escape/await/poison/
repair, lock cycles, cancellation
races for locks/channels/permits, MustDrop message preservation, invalid atomic
orders/strength, volatile separation, data-race adversaries, and explicit
parallel execution/reduction order.
