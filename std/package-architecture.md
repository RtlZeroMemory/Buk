# Standard Library Package Architecture

This document owns the physical Std graph: which packages exist, which may
depend on which, and how a package is laid out across targets. Public API law is
in [the charter](charter.md). The rules follow decisions SB3, SB4 and SB14 in the
[decision log](../development/decision-log.md#2026-09-24-std-architecture-and-de-shimming-program-std-arch-001).

The compiler owns machine concepts and proofs. Std owns every data structure and
every policy.

## Dependency chain

```text
Kernel
  -> Sys ABI base          Std.Sys.Win32, Std.Sys.Posix
  -> Sys concerns          Std.Sys.Files, Std.Sys.Console, Std.Sys.Process, ...
  -> Memory tier           Std.Memory, Std.Json
  -> Platform tier         Std.Platform, Std.IO, Std.IO.Buffered, Std.Sync, Std.Thread
  -> Runtime               Std.Runtime
  -> Testing               Std.Testing (test targets only)
```

A package may depend only on packages in its own tier or earlier tiers, and the
graph is acyclic. Within a tier, the dependency edges are declared in the
manifests and form a DAG. A package declares every dependency whose types it
uses: Platform, Sync, Thread and Runtime declare Memory when their data uses
owned storage, text or collections.

Imports name the module that declares the item. A package never re-exports
another package's declarations, so every public name has exactly one owning
module.

Physical package names (`Buk.Std.*`) are build boundaries. Public module paths
use `Std.*`.

## Tiers

**Kernel** holds the language-adjacent vocabulary: Unit, Never, Option, Result,
Rejected, Ordering and ranges; scalar conformances; the Eq, Hash, Ord, From,
TryFrom, Discharge and Iterator protocols; the conditional Eq, Hash and Ord
conformances of the builtin Box and List heads, which have no package head
owner yet, so the interface owner declares them (D17 placement amendment in the
[decision log](../development/decision-log.md); DECL-CONTAINERS-001 moves them
to Std.Memory once it owns those heads); the derived conditional Eq and Ord
conformances of Option and Result (`@derive(Eq, Ord)` on their declarations,
decision RS9; their Hash waits for HASH-001); `FromIterator`; the Allocator
protocol with `Layout`, `Allocation` and `AllocError` (SB12; System, Arena and
Pool are Memory conformances of it); text output
(`TextWriter`, `DisplayFormat`); and the declarations of the builtin views
(StringView, Span, MutableSpan) with all their methods. The compiler supplies a
builtin view's representation (`@builtin_representation(...)`), and Kernel owns
its declaration and API (SB1). Kernel never allocates and has no host
capability: a materializing operation such as `Iterator.Collect` requires
`C: FromIterator[Self.Item]`, and the destination type, declared in a later
tier, owns the construction (SB2). Scalar conformance families are generated
into the module `Std.Kernel.Scalars` from a checked-in generator (SB5). The
module layout groups the package by concern:

| Module | Owns |
| --- | --- |
| `Std.Kernel` | Declarations that the compiler authenticates by their canonical identity (see [compiler primitives](../status/compiler-primitives.json)), which never move out of the root module, and the Iterator protocol together with the adapters and Collect helpers its default bodies construct |
| `Std.Kernel.Scalars` | The generated Eq, Ord, From, TryFrom and C-bridge conformance families (`pwsh ./tools/buk.ps1 scalars -Apply` regenerates it from `tools/generate-scalars.ps1`) |
| `Std.Kernel.Text` | Text-view comparison and the Unicode scalar values a Rune holds |
| `Std.Kernel.Format` | Text output: `TextWriter`, `DisplayFormat`, `WriteRune`, the scalar Display conformances and the radix presentations |
| `Std.Kernel.Functions` | Small generic and scalar helper functions |

**Sys ABI base** (`Std.Sys.Win32`, `Std.Sys.Posix`) declares each foreign
function once, with exact C types, together with the constants and layouts it
needs. These are the only Std packages whose modules may export an `extern`.
They contain no policy and no safe wrappers.

**Sys concern packages** (`Std.Sys.Files`, `Std.Sys.Console`,
`Std.Sys.Process`, `Std.Sys.Environment`, `Std.Sys.Arguments`, `Std.Sys.Time`,
`Std.Sys.Threading`, `Std.Sys.Scheduling`, `Std.Sys.Sync.Mutex`,
`Std.Sys.Sync.RwLock`) adapt the ABI base to one concern: raw handles, status
translation and minimal trusted mechanics. They import their externs from the
ABI base and keep them internal. They expose no application policy.

**Memory tier.** `Std.Memory` owns the storage families (System, Arena,
fixed storage), the allocation-aware protocols (Clone, ToOwned), owned text and
builders, collections, formatting materialization and bounded Fault storage.
`Scratch` and StorageReclaim stay compiler-owned. The module layout groups the
package by concern (SB14):

| Module | Owns |
| --- | --- |
| `Std.Memory` | Declarations that the compiler authenticates by their canonical identity (see [compiler primitives](../status/compiler-primitives.json)), which never move out of the root module, and the allocation-aware protocols `Clone` and `ToOwned` |
| `Std.Memory.Allocators` | System, Arena, Pool and fixed allocators |
| `Std.Memory.Collections` | List, OwnedArray, SmallList, HashMap, Deque and the other collections |
| `Std.Memory.Text` | String, StringBuilder, ByteBuilder and owned bytes |
| `Std.Memory.Storage` | Raw storage and layout helpers used by collection implementations |

`Std.Json` belongs to the Memory tier: it needs owned storage and text, but no
host capability.

**Platform tier.** `Std.Platform` owns safe Path, OsString and CString, files
and directories, console, environment and process, and host clock and zone
providers. Its OsString and Path reuse the Memory text owners; they do not
re-implement text storage over `List[u16]` (SB14). `Std.IO` owns the byte
Reader and Writer protocols and streaming composition over caller buffers; it
depends on nothing, so every consumer of the protocols imports only them.
`Std.IO.Buffered` (decision SI5) owns buffered readers and writers that own
allocated storage, such as `LineReader`; it depends on Std.IO, Std.Kernel and
Std.Memory, and Std.Platform does not depend on it. `Std.Sync` owns blocking
synchronization and atomics vocabulary, and `Std.Thread` owns native threads.
The Platform tier does not schedule work.

**Runtime** owns Scope and Child, Operation and completion, Supervisor and
services, IoBuffer, bounded channels and suspending synchronization, deadlines
and Select, BlockingExecutor, and completion drivers. It never duplicates
`Std.Sync`.

**Testing** is test-target-only and may depend on every other tier.

## Shared first (SB4)

A package is a set of shared modules plus the smallest per-target files that
the target difference requires. Target-specific files are listed per target in
the manifest (`[source.targets."<triple>"] paths = [...]`); everything else is
shared. Logic that does not depend on the target lives once, in a shared module.

Target behavior parity is part of each API's contract. A program observes the
same results on every supported target, including the time epoch, `YieldThread`
and `Close` behavior. A target that cannot provide a behavior reports it through
the API's typed failure; it does not silently differ.

## Authority

Sys owns C scalar identities, raw pointer and ABI declarations and trusted
mechanics. Generated `Bindings.*.Raw` modules stay exact and policy-free. Their
generation receipt and the audited Sys and Platform wrapper modules carry exact
resolved RawFfi authority; ordinary application modules are denied it by
default, even inside unsafe blocks. Platform or first-party domain packages own
safe treaty-backed wrappers, and Runtime owns only callback completion and
scheduling adaptation. No layer duplicates a native wrapper or hides dynamic
cleanup behind a domain API.

## Optional packages

Independently versioned or non-universal first-party packages use `Buk.*`.
Promotion into Std requires universal value, stable semantics, a place in this
graph, docs, projection facts and charter conformance.

The optional independently versioned Buk.Globalization package publishes the
`Std.Globalization` module. It consumes explicit Unicode and globalization data
but is not a dependency of Kernel, String, collections, deterministic parsing
and formatting, or ordinary application startup. Locale is always passed as
data.

The optional independently versioned Buk.Time.Zones package publishes
`Std.Time.Zones` with pinned IANA data through `PinnedTimeZones.Load`.
Zone-free programs do not depend on it. TZDB family, version, content and
generator identity are explicit; Platform system providers remain separate
effectful deployment inputs.

## Mechanical checks

Build checks and the Std lint enforce: the dependency chain and acyclicity; no
allocation or host capability in Kernel; no exported `extern` outside the Sys
ABI base; no public fields on guard or resource types; freshness of generated
modules; test-only Testing; and a unique owning module for every public name.
Doc code blocks are checked against `lib/` or marked as design-only.

## Current layout and migration

The chain above is the ratified target. The packages under `lib/` do not all
match it yet; each difference has an owning slice:

| Difference today | Owning slice |
| --- | --- |
| No `Std.Sys.Win32`/`Std.Sys.Posix`; each `Std.Sys.*` package except Arguments declares its own externs, and all of them are exported | [STD-SYS-001](../roadmap/slices/STD-SYS-001.md) |
| Platform, Sync, Thread and Runtime do not declare Memory; Platform's OsString and Path store `List[u16]` or `List[u8]` directly | [STD-PLATFORM-001](../roadmap/slices/STD-PLATFORM-001.md) |
| Kernel's `Collect` names `List`; `FromIterator` does not exist yet (it needs generic interfaces) | [STD-COLLECT-001](../roadmap/slices/STD-COLLECT-001.md), after [GENERIC-IFACE-001](../roadmap/slices/GENERIC-IFACE-001.md) |
| StringView, Span and MutableSpan methods come from the compiler, and free text helpers stand in for methods | [DECL-VIEWS-001](../roadmap/slices/DECL-VIEWS-001.md) |
| System, Arena and the allocator protocol are compiler-owned or absent | [ALLOC-PROTOCOL-001](../roadmap/slices/ALLOC-PROTOCOL-001.md), [SYSTEM-ALLOC-001](../roadmap/slices/SYSTEM-ALLOC-001.md), [ARENA-001](../roadmap/slices/ARENA-001.md) |
| Container builtins (List, OwnedArray, Box, SmallList, Shared, Weak) | [DECL-CONTAINERS-001](../roadmap/slices/DECL-CONTAINERS-001.md), [MIGRATE-HEAP-001](../roadmap/slices/MIGRATE-HEAP-001.md), [MIGRATE-HEAP-002](../roadmap/slices/MIGRATE-HEAP-002.md) |
| A Runtime placeholder on the public surface (`BlockingExecutor`); guard and scope types with public fields | [STD-PLATFORM-001](../roadmap/slices/STD-PLATFORM-001.md) (removal), [STD-RUNTIME-001](../roadmap/slices/STD-RUNTIME-001.md) (implementation) |
| Std.Testing is an ordinary package; test-target-only use is not enforced | [TEST-001](../roadmap/slices/TEST-001.md) (runner), [STD-LINT-001](../roadmap/slices/STD-LINT-001.md) (check) |
| No mechanical enforcement of this document | [STD-LINT-001](../roadmap/slices/STD-LINT-001.md), [DOC-LINT-001](../roadmap/slices/DOC-LINT-001.md) |

Delivery staging does not delete designed breadth. Shared and Weak follow core
ownership. Channels, runtime synchronization, native threading, lock-order
analysis, Supervisor and services, and parallel iteration follow the async
spine. TZDB and globalization, grapheme breadth, SIMD and semantic vector
planning remain designed later packages or features with their present API
identities. Finite enum and flags identities and allocation-free contiguous
split and disjoint primitives belong to Kernel or compiler-owned admission;
allocating collections and Pool/Handle belong to Memory, and Memory
conveniences forward to the one view algorithm.
