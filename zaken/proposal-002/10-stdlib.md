# 10. The standard library

**Decision.** The standard library carries the power that the language core
leaves out. It ships with the toolchain, is written in Zaken, and stands on a
fixed budget of compiler intrinsics. Each public name has exactly one owner. It
is organized in layers, so freestanding code gets the lower layers and hosted
programs get everything.

The goal is that a CLI tool, an HTTP service, a data-processing job or a game
tool needs no third-party package for its basics:
- collections, text, formatting and parsing;
- files, processes and time;
- networking with TLS and HTTP;
- JSON, CSV and TOML;
- hashing and cryptographic primitives;
- compression;
- logging;
- testing, benchmarking and fuzzing;
- command-line parsing.

Status: Zaken proposal. Buk's Std is 9,167 lines and mostly Windows-only
(research/03 §5). Buk's Std rewrite plan (SR1–SR39,
`roadmap/stdlib-rewrite-plan.md`) is ratified but not started, and its best
rules are carried over here.

## 10.1 What belongs where

| Layer | Belongs here | Examples |
| --- | --- | --- |
| **Language** | Only what needs syntax or a whole-program rule | Modes, views, `fails`/`try`/`catch`, `scope`/`spawn`, `const`, `quote`, interfaces, generics |
| **Compiler intrinsics** (≤ 25, each with an irreducible reason) | What cannot be written in Zaken, even with `unsafe` | Overflow-checked arithmetic, atomics and fences, raw memory and volatile access, SIMD lane operations, bit operations, stack switch for tasks, stack-probe metadata, CPU-feature query, reflection queries, trap |
| **Std written in Zaken** | Everything else | Allocators, `List`, `Map`, `String`, `Shared`, the scheduler, the I/O poller, `Mutex`, channels, JSON, HTTP, formatting |

Intrinsics are resolved by declared identity in Std (`@intrinsic(.AddChecked)`),
never by method spelling. Buk dispatched some methods by name
(`Binding/BodyBinding.fs:5139,5848,7064`), which let a user's method named `Nullable`
be hijacked (September analysis §0). Adding a container or a method never
touches the compiler.

## 10.2 Layout

```
std/core        no allocation, no OS: Option, Result, Ordering, interfaces (Eq, Hash, Ordered, Display,
                Iterator, Cursor, Error, Drop, Copy, Clone), integer and float methods, ranges, slices,
                str (UTF-8 validated views), simd.Vec[T, N], bit operations, panic, assert
std/mem         Allocator, Heap, Arena, Scratch, Pool[T] + Handle[T], Box[T], Shared[T] (non-atomic
                count, local), AtomicShared[T] (atomic count, Shareable), Weak[T], Atomic[T] (an atomic
                scalar), Cell[T], RefCell[T], raw memory helpers (unsafe)
std/collections List, Map (SwissTable), Set, OrderedMap (B-tree), Deque, PriorityQueue, BitSet,
                SecondaryMap, sort (pdqsort, stable merge), search
std/text        String, Builder, Unicode (case, normalization, segmentation), Words, Lines, Split,
                utf16, ascii
std/fmt         Debug, formatting plans ($"…"; Display lives in std/core), number formatting (Ryu), parsing (Eisel–Lemire
                for floats, integers with radix)
std/io          Reader, Writer, buffered I/O, Out, Err, In
std/fs          paths, files, directories, metadata, walking, watching, temporary files
std/os          process, environment, arguments, signals, platform submodules (os/linux, os/windows)
std/time        Instant, Duration, clocks, calendar dates, time zones (tzdb embedded)
std/task        the scheduler, Scope helpers, Within, Shield, Blocking, Channel[T], Select, Mutex[T],
                RwLock[T], WaitGroup, timers, task-local storage
std/net         TCP, UDP, DNS, IP addresses, TLS (TLS 1.3), http (client and server, HTTP/1.1, HTTP/2),
                url
std/encoding    json (reflection-derived Serialize/Deserialize), csv, toml, base64, hex, varint
std/crypto      SHA-2, SHA-3, BLAKE3, HMAC, HKDF, AEAD (AES-GCM, ChaCha20-Poly1305), X25519,
                Ed25519, secure random; constant-time helpers
std/compress    deflate/gzip, zstd
std/hash        foldhash (default Map hasher), SipHash (DoS-resistant option), CRC32, xxhash
std/math        integer and float math, big integers, rational numbers, statistics, linear algebra
                over Simd
std/regex       compile-time or run-time compiled regular expressions (RE2-style, linear time)
std/log         structured logging, levels, sinks; tracing spans; metrics counters
std/test        assertions, snapshot (golden) tests, property testing with reproducible seeds,
                fuzzing harness, benchmarks, leak-checking allocator
std/cli         argument parsing derived from a struct (@derive(cli.Args))
std/meta        reflection types, quote, derive helpers, build graph (std/build)
std/ffi         C types, CStr, callbacks, the CImport build action
```

**Extended, official packages** are not shipped in the toolchain but
maintained alongside it: `sqlite` (binding), `postgres`, `gpu` (Vulkan
bindings), `image`, `audio`, `protobuf`, `grpc`. They are versioned
independently so the toolchain stays small.

## 10.3 Rules the library follows

1. **One owner per public name.** No re-exports. A linter rejects two
   declarations of the same concept. This rule comes from Buk's Std rewrite
   plan.
2. **Generic code is a thin shell over a non-generic core.** `List[T].Push` calls
   one non-generic growth routine with element size and alignment. This keeps
   instantiation cheap, which is a build-speed rule ([12](12-performance.md)), and
   comes from Buk's SB15.
3. **Every hot path names its algorithm and a baseline.** Std's implementations
   must match a named Rust or C baseline within 10% on the benchmark suite, or
   carry a written exception:

   | Area | Algorithm |
   | --- | --- |
   | Unstable sort | pdqsort |
   | Hash map | SwissTable |
   | Default hasher | foldhash |
   | Float formatting and parsing | Ryu and Eisel–Lemire |
   | Locks | Futex-based |
   | Ordered map | B-tree |
   | Regular expressions | A linear-time engine |

4. **A naming grammar, checked by lint.** This matters for agents
   ([13-agent-tooling](13-agent-tooling.md) AF-D4):

   | Purpose | Spellings |
   | --- | --- |
   | Constructors | `New`, `WithCapacity`, `From` |
   | Size | `Len`, never `Count` or `Size` |
   | Access | `Get` and `GetMut`, returning `?view T` and `?change T` |
   | Fallible variants | The `Try` prefix: `TryPush`, `TryNew` |
   | Lossy conversions | Verbs: `Truncate`, `Lossy` |
   | Boolean queries | `Is` or `Has`: `IsEmpty`, `HasPrefix` |
   | Iteration | Methods return iterators: `Items`, `Keys`, `Values` |

5. **Every exported item has a documentation example that is compiled and run
   as a test.** Documentation cannot describe an API that does not exist (AF-D3).
6. **Windows, Linux and macOS behave the same.** Any platform difference is
   written into the documentation of the function. Platform-only APIs live in
   `std/os/<platform>`.
7. **Errors are specific.** Each module defines its own error enums with
   `Cancelled` cases where operations block ([05-errors](05-errors.md) §5.8).
   There is no catch-all error type.
8. **Allocation is explicit.** Functions that allocate take `in alloc`, and
   `std/core` never allocates.

## 10.4 Where the library compensates for the smaller language

| Removed or simplified in the language | What the library provides | Lost, if anything |
| --- | --- | --- |
| References in owned structs; lifetimes | `Pool[T]` + generational `Handle[T]`, `Arena`, `SecondaryMap`, `Shared`/`Weak` | Static proof that a handle is live; it becomes a runtime check |
| Async/await, futures, executors | `std/task`: scheduler, scopes, channels, `Select`, timers, `Within`, `Shield` | Tasks smaller than one page ([07](07-concurrency.md) §7.8) |
| Buk's inferred effect system (`uses(Io)`, `noalloc`) | `in alloc` in signatures; Std I/O types passed as values; `zaken query effects` derives call-graph facts as a tool ([13](13-agent-tooling.md)) | Compiler-enforced "this function does no I/O" |
| Higher-kinded types | Iterator adapters, `Option`/`Result` methods, concrete combinators | Abstracting over container constructors |
| Specialization | Type functions in the owning package ([08](08-metaprogramming.md) §8.4) | Open, third-party specialization |
| Generators (`yield`) | Iterator structs, `iter.FromFn((state) => …)` | Writing an iterator as a straight-line function with `yield` (no generators in 1.0, D-Q14) |
| Operator overloading beyond Std interfaces | `Add`, `Mul`, `Index` and similar interfaces for numeric, SIMD and matrix types | Custom operator symbols |
| Exceptions and `recover` | `attempt`, `Result` utilities, `log` with error-return traces | In-process recovery from bugs |
| Buk's compiler-known containers | All containers are library code | — |

## 10.5 SIMD without SIMD syntax

```zaken
// Zaken proposal
import std/core/simd

const Lanes = build.Target.SimdLanes(f32)      // 4 (SSE2), 8 (AVX2) or 16 (AVX-512)
type F32x = simd.Vec[f32, Lanes]

export func Dot(a: []f32, b: []f32): f32 {
    assert(a.Len() == b.Len())
    var acc = F32x.Splat(0)
    var i = 0
    for i + Lanes <= a.Len() {
        acc = acc.MulAdd(F32x.Load(a[i..]), F32x.Load(b[i..]))   // fused multiply-add when available
        i += Lanes
    }
    var total = acc.ReduceSum()
    for i < a.Len() { total += a[i] * b[i]; i += 1 }
    return total
}

// Explicit per-target code where the portable form is not enough
export func Sum(xs: []f32): f32 {
    const if build.Target.Has(.Avx512f) { return simd.x86.Sum512(xs) } else { return SumPortable(xs) }
}
```

- `simd.Vec[T, N]` is a Std generic type over one intrinsic family: lane-wise
  arithmetic, compare, select, shuffle, load and store, and reduce. LLVM lowers
  it to the target's vector instructions.
- `const if` on `build.Target` chooses per-target paths at compile time.
  Runtime dispatch on CPU features is an ordinary `if` on
  `cpu.Has(.Avx2)`.
- Platform intrinsics (`simd.x86`, `simd.arm`) are exposed as ordinary Std
  functions over the same family.
- What a language-level SIMD syntax would add is mostly spelling. Operators
  already work through Std interfaces (`a * b + c` on vectors).

## 10.6 Testing, benchmarking and fuzzing in Std

```zaken
// Zaken proposal
test "words are counted case-insensitively" {
    let counts = CountWords("A a b")
    expect.Eq(counts.Get("a")!, 2)
}

test "round trip" {
    prop.Check((s: String) => expect.Eq(Decode(Encode(s)), s))   // property test; seed printed on failure
}

@bench
func DotProduct4K(change b: test.Bench) {
    let xs = test.RandomF32(4096)
    b.Run(() => { _ = Dot(xs, xs) })
}
```

- `test` blocks are collected by the compiler. They are a language feature
  because test discovery must not depend on a reflection registry.
- `zaken test` runs tests in parallel. Each test gets a leak-checking
  allocator.
- Tests report as JSON lines ([13](13-agent-tooling.md) AF-T4).
- Snapshot tests store expected output in `testdata/` and update it with
  `--update`.
- Fuzzing uses the same harness with coverage feedback.
- A test that expects a panic runs in a subprocess, because panics abort.

## 10.7 Sequencing and size

Std is built in the order real programs need it, not by layer
([16-roadmap](16-roadmap.md)):
1. core, mem, collections, text, fmt, io, fs, os, test. Enough for bsum-class
   command-line tools.
2. task, time, net (TCP), log, cli, encoding/json. Enough for services.
3. TLS, http, crypto, compress, regex, math, time zones.
4. The extended packages.

The estimated size of the first three steps is 80–120K lines of Zaken. That is
an estimate from Go's and Zig's standard libraries for similar coverage, not a
measurement. It is roughly the effort Buk spent on its borrow programme.
