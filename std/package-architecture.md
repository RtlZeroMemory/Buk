# Standard Library Package Architecture

This document owns the physical Std graph. Public law is in
[the charter](charter.md).

    Buk.Std.Kernel
      -> Buk.Std.Sys
      -> Buk.Std.Memory
      -> Buk.Std.Platform
      -> Buk.Std.Runtime
      -> Buk.Std.Testing

Later packages may depend on earlier packages; earlier packages never import
later ones. Public modules normally use Std.*; physical project names are build
boundaries.

Kernel contains Unit/Never/Option/Result, numeric/bits and allocation-free
the structural Copy property and Eq/Hash/Ord value interfaces,
spans/views, pure algorithms, iterators, and noalloc formatting. It has no
allocator or host capability.

Sys is the internal target boundary: ABI declarations, syscalls/native
bindings, constants/layouts, raw handles/status, and minimal trusted shims. It
exposes no application policy.

Memory owns Allocator/System/Arena/`scratch CAP as storage { ... }`/fixed storage,
compiler-owned StorageReclaim and captured capability representation, allocation-aware
Clone/ToOwned protocols, buffers/arrays,
owned text/builders, collections/pools, formatting materialization,
serialization infrastructure, and bounded Fault storage.

Platform owns safe Path/OsString/CString, files/directories, console/terminal,
environment/process, host clock/zone providers, native threads, blocking
Std.Sync, network handles, and host capabilities. It does not schedule work.

Runtime owns Scope/Child, Operation/completion, Supervisor/services, IoBuffer,
bounded channels/suspending synchronization, deadlines/select,
BlockingExecutor, and completion drivers. It never duplicates Std.Sync.

Testing is test-target-only and may depend on all lower packages.

Independently versioned or non-universal first-party packages use Buk.*.
Promotion into Std requires universal value, stable semantics, graph fit, docs,
projection facts, and charter conformance.

The optional independently versioned Buk.Globalization package publishes the
`Std.Globalization` module. It consumes explicit Unicode/globalization data but
is not a dependency of Kernel, String, collections, deterministic parsing/
formatting, or ordinary application startup. Locale is always passed as data.

The optional independently versioned Buk.Time.Zones package publishes
`Std.Time.Zones` with pinned IANA data through `PinnedTimeZones.Load`. Zone-free
programs do not depend on it.
TZDB family/version/content/generator identity is explicit; Platform system
providers remain separate effectful deployment inputs.

Build checks enforce the DAG, pure Kernel, policy-free Sys, scheduler-free
Platform, nonduplicate Runtime wrappers, test-only Testing, and unique public
module ownership.

The [N1–N12 completion](../roadmap/history/claude-follow-up-reassessment-2026-09-14.md)
adds no package family. Finite enum/flags identities and allocation-free
contiguous split/disjoint primitives belong to Kernel/compiler-owned admission;
allocating collections and Pool/Handle remain Memory. Memory conveniences
forward the one view algorithm. Disjoint-access API coverage spans these owners
without adding a lower-to-higher dependency. Clone proof uses existing
relations/Meta owners; there is no new runtime protocol or allocator.

Delivery staging does not delete designed breadth. Shared/Weak follows core
ownership; channels, runtime synchronization, native threading, lock-order
analysis, Supervisor/services, and parallel iteration follow the initial async
spine; TZDB/globalization, grapheme breadth, SIMD, and semantic vector planning
remain designed later packages/features with their present API identities.

Sys owns C scalar identities, raw pointer/ABI declarations, and trusted
mechanics. Generated `Bindings.*.Raw` remains exact and policy-free. Its
generation receipt and audited Sys/Platform wrapper modules carry exact
resolved RawFfi authority; ordinary application modules default to denied even
inside unsafe blocks. Platform or first-party domain packages own safe treaty-backed wrappers; Runtime owns
only callback completion/scheduling adaptation. No layer duplicates a native
wrapper or hides dynamic cleanup behind a domain API.
