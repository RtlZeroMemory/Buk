# Standard Library Milestones

This document owns Std delivery order under [the charter](../std/charter.md).

Kernel: Unit/Never/Option/Result, numeric/bits, Eq/Hash/Ord/conversions,
compiler-known native `[T; N]` fixed arrays, spans/views, pure algorithms,
iterators, and noalloc formatting. Native fixed arrays use inline storage,
checked access, and the canonical `[]` type/literal syntax; `Array[T,N]` is not
an implementation staging alias. No allocation or host capability.

Memory foundation: Allocator/System, Arena/children/reset/mark, bounded
`scratch CAP { ... }`, fixed storage, compiler-owned StorageReclaim,
buffers/OwnedArray, SmallList, String/builders, List/StringMap, projection, and
invalidation. SmallList is inline bounded count/capacity with no allocator or
fallback. OwnedArray is runtime-length fixed ownership with explicit/lexical
storage and no growth. Storage ownership alone never makes a value MustDrop;
semantic payload obligations follow the one Discharge law. Box appears only for
a real consumer.

Platform foundation: Path/OsString/C strings, args/environment, files/dirs/
console, monotonic time, structured Process, safe handles. Materializers name
in:/into:.

Collection/text breadth: maps/sets/queues/deque/priority/bitset, one
`Discharge[T]` fallback for resource payloads, view algorithms,
iterators/adapters, Unicode scalar/grapheme/width, explicit normalization/case,
resource discharge, Pool/Handle. Contiguous algorithms prefer Span/MutableSpan
when exact compile-time N is not semantic so `[T; N]`, SmallList, OwnedArray,
and List share one implementation.
Text closure includes ByteLength/no indexing, once-validated StringView,
Direct/Never Rune/Grapheme indices, zero-copy consuming builders, ordinal/
Ascii/Unicode comparison tiers, typed direct-sink formatting, UnicodeData
generation/explain, and native path round-trip. Optional Buk.Globalization
follows only with explicit Locale/Collator/data identity and no ambient state.

Serialization/testing: fixed model, strict JSON field-policy derives, streaming/owned JSON,
generated test discovery, generic expectations, goldens/properties/fuzz/
benchmarks, with no reflection runtime.

Phase 5 flagship dogfood is **Rift**, rebuilt from scratch in Buk once
modules/text/collections/failure/args/path/file/format/JSON/tests work publicly.
It is a deterministic file/directory comparison CLI that deliberately pressures
filesystem traversal, native path identity, bytes/text/views, fixed/bounded and
growable collection choice, collections and ordering, typed failure, explicit
storage/resources, formatting, JSON, process contracts, deterministic algorithms,
and black-box goldens through ordinary public APIs. Earlier Rift source is not
ported; prior behavior/corpus may serve only as product reference. Rift findings
repair canonical language/compiler/Std owners and never justify app-specific
intrinsics or compatibility routes.

Bombaster is later systems stress dogfood after the relevant async, C/FFI,
concurrency, SIMD/performance, and platform capabilities are implemented; it is
not a Phase 5 gate.

Initial async core: RuntimeHost, Scope/Child, Operation/ExternalCompleter,
cancellation/drain, IoBuffer, Deadline, BlockingExecutor, and Select/DrainSet.
Supervisor/services, channels, runtime mutex, semaphore, signal, native-thread
integration, lock-order analysis, and parallel iteration remain later breadth.

Broader terminal/network/async IO/formats/first-party packages are demand-driven
vertical additions preserving the DAG and charter.

Temporal closure adds exact/civil/offset/period/interval values, explicit clocks
and monotonic domains, then optional pinned TZDB/zone mapping/replay and explicit
Globalization presentation. Concurrency closure adds native Thread.Scope/Join,
blocking Std.Sync locks/Once/atomics, suspending Runtime mutex/channel endpoints/
semaphore/signal, cancellation ownership, fake time, and explicit
ParallelExecutor only with solver/compiler evidence.
