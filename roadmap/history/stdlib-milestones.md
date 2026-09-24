# Standard Library Milestones

> **Historical.** This document predates decisions D5 (Std numeric literals)
> and D9 (explicit platform IO) and is superseded by the Std architecture and
> de-shimming program (decisions SB1–SB15 in the
> [decision log](../../development/decision-log.md)) and the slice specs in
> [slices/](../slices/README.md). It is kept for its acceptance history only.

This document owns Std delivery order under [the charter](../../std/charter.md).

Kernel: Unit/Never/Option/Result, numeric/bits, Eq/Hash/Ord/conversions,
compiler-known native `[T; N]` fixed arrays, spans/views, pure algorithms,
iterators, and noalloc formatting. Native fixed arrays use inline storage,
checked access, and the canonical `[]` type/literal syntax; `Array[T,N]` is not
an implementation staging alias. No allocation or host capability.

Memory foundation: Allocator/System, Arena/children/reset/mark, bounded
`scratch CAP as storage { ... }`, fixed storage, compiler-owned StorageReclaim,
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

## Post-Phase-5 Std reconciliation

Before Async Core, the mandatory Phase 5R gate migrates the finished Std/Rift
surface to [Normal-Source Ergonomics](../../language/source-ergonomics.md).

Std-specific acceptance includes:

- every ownership-producing boundary migrates from allocator-specific lexical
  `using` to the dedicated StorageDestination role;
- allocator selection is explicit at the first `in:` boundary and owners capture
  policy exactly as before;
- auxiliary allocators never become implicit candidates;
- Clone/ToOwned and owner constructors use the same destination role;
- one canonical `Create` family exists per owner; aliases do not survive without
  distinct semantics;
- Iterator materialization remains `iterator.Collect(...)`; no free Collect
  alternate is added;
- simple Std Iterators use sealed protocol inference where their exact Next body
  proves the contract;
- generic call arguments are omitted only when the principal local rules prove a
  unique instantiation;
- storage-only builders remain ordinary StorageReclaim owners and use `Build`
  for ownership transfer; they do not gain `use`/`Finish` ceremony merely because
  they allocate;
- `AddReserved` remains a power-road noalloc primitive while ordinary `Add` is
  the paved captured-policy operation;
- common Span/collection operations revealed by Rift are implemented as named
  algorithms when that removes hand-written indexing machinery without adding
  language syntax;
- domain APIs prefer nominal algebraic results when the domain is actually
  closed, rather than forcing application code to correlate several Boolean
  predicates;
- no old allocator source route, compatibility constructor, or duplicate
  materializer survives.

Real Rift evidence is classified before changing language syntax: missing
Span/collection algorithms and domain enums are Std work; repeated From wrappers
are reserved for the derive stage; allocator forwarding, Iterator protocol
ceremony, and principal generic arguments are compiler/source work.

Bombaster is later systems stress dogfood after the relevant async, C/FFI,
concurrency, SIMD/performance, and platform capabilities are implemented; it is
not a Phase 5 gate.

After Phase 5R, the implemented language async core and the current Std slice
provide a bounded single-worker RuntimeHost with caller-selected storage and
cooperative runtime yield. Std Async remains implementation-active:
Scope/Child, Operation/ExternalCompleter, cancellation/drain, IoBuffer, Deadline,
BlockingExecutor, Select/DrainSet, Supervisor/services, channels, runtime mutex,
semaphore, signal, native-thread integration, lock-order analysis, and parallel
iteration are not promoted by the state-machine evidence.

Broader terminal/network/async IO/formats/first-party packages are demand-driven
vertical additions preserving the DAG, charter, and Normal-Buk source doctrine.

Temporal closure adds exact/civil/offset/period/interval values, explicit clocks
and monotonic domains, then optional pinned TZDB/zone mapping/replay and explicit
Globalization presentation. Concurrency closure adds native Thread.Scope/Join,
blocking Std.Sync locks/Once/atomics, suspending Runtime mutex/channel endpoints/
semaphore/signal, cancellation ownership, fake time, and explicit
ParallelExecutor only with solver/compiler evidence. Future owner construction
uses StorageDestination; genuine runtime/discharge/capability `using` remains a
separate lexical-capability mechanism.

## September 2026 gap reconciliation

The [proposal disposition matrix](fable-design-reassessment-2026-09-14.md)
adds bits/ranges, callable lending contracts, narrow structural source policy,
validated aggregate and Foundation consumer work. [The live roadmap](../roadmap.md)
alone sequences them. Complete explicit platform authority before new OS/Runtime
IO breadth, and bounded N-way selection only after operation containment.
Do not add automatic resource destruction, resource Discharge defaults,
Operation.Map or constructor aliases. Temporal operator contracts accompany
their first real consumer. No milestone label advances capability evidence.

The [N1–N12 follow-up](claude-follow-up-reassessment-2026-09-14.md) adds
CORE-ENUM-001/strict flags to the numeric lane; retained contiguous mutation and
STD-DISJOINT-001 to S13; STD-POOL-001 to the first graph/list consumer. Sealed
readable aggregates and hidden inline opaque representations precede expanded
validated/serialized APIs. Named static opaque storage follows its ordinary
opaque-result gate. Clone derivation must preserve external backing and rebase
proved internal views or reject. Compiler/Meta proof, not a new storage or
Iterator family, owns these prerequisites. Current consuming-name author checks
retain meaningful Abandon/Discharge/adapter actions.

The owner's [throughput priority](development-throughput-plan.md) now precedes
all this new feature work: finish S11, merge/validate the test refactor, improve
measured compiler feedback, then resume S12/S13 and the Std consumer gates.
