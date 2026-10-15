# STD-MEMORY-001: Sprint 2, owned storage in Buk

| Field | Value |
| --- | --- |
| Lane | S (compiler owners coordinated with lanes G and C as each milestone names). For this program the lane M paths `lib/Std.Sys*`, `lib/Std.IO*` and `lib/Std.Thread` pass to lane S; `lib/Std.Runtime` changes only at call sites (plan §4, §6). |
| Sprint | 2 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | STD-CORE-001; readiness rows ALLOC-PROTOCOL-001, RAWCELL-001, ABI-INTEXT-001 and FFI-SYMBOL-LINK-001 (M1); OWNER-FACTS-001 (M1 capability fields, M2 carriers); REJECTED-PROPAGATION-001 (M4); OWNER-INDEX-001 (M4: owners index as their span); GENERIC-SEND-BOUND-001 (M7); DEFAULT-PARAM-001 (M4: default parameter values) |
| Unblocks | STD-SYSTEM-001, STD-TEXT-001, STD-COLLECTIONS-001; ASYNC-FRAMES-001 (allocators and RawStorage); ASYNC-SCOPES-001 (containers) |
| Absorbs | SYSTEM-ALLOC-001 and STD-SYS-001's ABI base, memory, entropy and errors (M1); RAWSTORAGE-001 (M2); ARENA-001 (M3); MIGRATE-HEAP-001 (M4–M5) and MIGRATE-HEAP-002 (M6–M7), with parity on deterministic proxies and STD-HARNESS-001, not NIGHTLY-001; DECL-CONTAINERS-001 (M4–M7: each family is declared and implemented in one milestone, and the separate declare-first step is dropped) |
| Decisions | SR1, SR3, SR6, SR8, SR9, SR11, SR12, SR13, SR14, SR16, SR18, SR21, SR25, SR26, SR27, SR29, SR31, SR32, SR33, SR34; SB1, SB2, SB3, SB4, SB7, SB8, SB11, SB12, SB13, SB14, SB15; P3, P5, P6; D5, D9; BF-G3, MP1; MD2, MD5, SC5; M10, OD8; W4 |
| Profile | advanced-concurrency |
| Status | proposed |

## Goal

Allocation and owned storage are Std code on one compiler storage primitive.
Each compiler twin is deleted in the milestone that replaces it.
- `System`, `Arena`, `FixedStorage` and the test allocators are Buk
  conformances of ALLOC-PROTOCOL-001's `AllocatorProvider`.
- The Sys ABI base and `Buk.Std.Sys` (Memory, Entropy, Errors) exist, and
  Std.IO holds the IoError types.
- The leak oracle survives as the `leak-check` test-build option. Production
  builds count nothing.
- `RawStorage[T]` and inline `Uninit[T]` are the storage substrate.
- Pool/Handle, Box, OwnedArray, List (with stable sort), SmallList, fixed-array
  `IntoIter`, Shared and Weak are Buk, one landable milestone per family.

## Entry criteria

**Predecessor.** STD-CORE-001 has landed, with the plan's R1 rows. This sprint
relies on:
- `bukc test`, `@test`, test overlays and Std.Testing's core (CORE M1, SR25);
- Std lint as a ratchet (STD-LINT-001, before CORE M2);
- the implicit Kernel (DECL-VIEWS-001) and `@prelude` on any module of an
  authenticated package (CORE M2, SR8);
- `@builtin_representation` and DECL-VIEWS-001's declaration-keyed member
  table, and the Kernel views with the bulk primitives `MutableSpan.CopyFrom`
  and `CopyWithin` (CORE M2);
- Kernel atomics with `FetchSub` and `SpinHint()`, and `HashSeed.Fixed`
  (CORE M3);
- `SpanSource[T]`, `MutableSpanSource[T]` and their default members, and the
  unstable span `Sort` (CORE M4, SR32);
- the rows CORE M4 consumed: RELATION-SOURCE-001's source presentations,
  INLINE-CAPSULE-001, GENERIC-PANIC-EDGE-001 and STD-HARNESS-001's `bench/`
  baselines;
- the complete Iterator with `SizeHint`, STD-COLLECT-001's `FromIterator`
  builder, and the `for` rule that classifies a source by Iterator conformance
  and IntoIter obligation (CORE M5, SR14);
- PANIC-REPORT-001's static reasons, the startup write of a Panic line and the
  corpus `expect-stderr:` header.

**Readiness rows.** Each lands before the milestone it gates. A milestone that
can run without its row never waits for it (plan §4).

| Row | Gates | What the milestone uses |
| --- | --- | --- |
| ALLOC-PROTOCOL-001 [G] | M1 | Kernel `AllocatorProvider`, `Layout`, `Allocation` and `AllocError`; the `Allocator` capability built from any conformance by adapter thunks with the extended provider table; the builtin `Allocator` and `AllocError` identities deleted |
| RAWCELL-001 [C] | M1 | aggregates holding Atomic or RawCell pass by address in Look position (the test allocators); `RawCell[T]` (M3: Arena and FixedStorage) |
| ABI-INTEXT-001 [L2] | M1 | narrow C scalar extension for ABI-base declarations |
| FFI-SYMBOL-LINK-001 [C] | M1 | local and imported extern agreement (SEM372 across packages) while the old Sys packages import from the base |
| OWNER-FACTS-001 [C] | M2 | payload carriers, conditional `@cleanup` and the release of raw owners, capability fields and backing, the `unique-owner` and `shared-refcount` roles |
| REJECTED-PROPAGATION-001 [L2] | M4 | `try` converts an obligation-free `Rejected[T, E]` to `E` (SR31) |
| OWNER-INDEX-001 [G] | M4 | owners index and slice as their span: `x[i]`, `x[a..b]` and their writes (SR36) |
| DEFAULT-PARAM-001 [L1] | M4 | default parameter values in the owners' signatures |
| GENERIC-SEND-BOUND-001 [G] | M7 | `requires T: Send` for Shared's crossing in generic code |

**Entry probes.** Each passes on the base before the milestone's first
production edit. A failing probe stops the milestone with the blocker recorded
and pulls the owning row forward (plan §7.1). Each milestone also records, by
symbol, the routes it deletes (Greenfield).

| Probe | Milestone | Requires |
| --- | --- | --- |
| P1.1 | M1 | ALLOC-PROTOCOL-001: a user `AllocatorProvider` passed `in: provider` backs a builtin List that grows and reclaims through it; its `AllocError` reaches the caller; forged capabilities reject in HIR, MIR and projection; `Allocator` and `AllocError` resolve without an import |
| P1.2 | M1 | OWNER-FACTS-001's capability fields (its Scope 4.6): `struct Counting { Inner: Allocator; Live: Atomic[usize]; }` compiles, and a value built from it keeps the inner provider borrowed. The plan schedules OWNER-FACTS-001 before this sprint (phase S1); if only this part is late, M1 lands its first boundary (steps 1–3) and waits |
| P1.3 | M1 | RAWCELL-001: a provider whose state is `Atomic[usize]`, called through its capability with a Look receiver, updates the caller's provider (NAT) |
| P1.4 | M1 | ABI-INTEXT-001's acceptance; a local and a dependency extern of one symbol that disagree give one SEM372 |
| P1.5 | M1 | baseline: every corpus `run` case and native suite passes with today's leak trap; the passing set is recorded for T12 |
| P2.1 | M2 | OWNER-FACTS-001: a generic owner with `@cleanup` is MustDrop exactly when its payload carries an obligation; a raw owner's release runs at StorageReclaim for an obligation-free payload; `unique-owner` and `shared-refcount` reject outside their admitted packages |
| P3.1 | M3 | RAWCELL-001: `RawCell[S]` of a MoveOnly struct `S` holding a List is admitted, and `AsMutPtr` through a Look receiver writes the caller's cell |
| P4.1 | M4 | REJECTED-PROPAGATION-001: `try values.Add(take item);` on a builtin List propagates `AllocError` for obligation-free `T`; a MustDrop rejected owner still needs explicit handling |
| P4.2 | M4 | default parameter values with their decided evaluation rule |
| P4.3 | M4 | the BF-G3 exact-cleanup policy default exists (M4 rule 5), or the owner has ruled that it ends with the builtins |
| P5.1 | M5 | the `for` rule iterates a user List-like type shared (`for x in v`) and consuming (`for x in take v`); SpanSource and MutableSpanSource defaults forward with the view's relation facts |
| P6.1 | M6 | a raw owner whose release is declared without the MustDrop permission is linear for an obligation-carrying payload (it must be consumed; abandoning it rejects) |
| P7.1 | M7 | GENERIC-SEND-BOUND-001: `requires T: Send` is admitted and checked at calls |
| PB.n | M4–M7 | the family's parity baseline on the builtins: corpus outcomes, the O2 IR of its named loops, allocation counts through the leak-check wrapper, MEAS rows |

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: Arena- and Scratch-backed values and builders (BO1); `Box.Create`, `Shared.Create` and List insertion failing `Rejected[T, AllocError]` (BO4, BO5); `Replace(index, take value)` on owners (BO7); container accessors (BO9).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO1 | Scratch and allocation backing cannot escape through Change inputs (BA8; C33, SCRATCH-CLAIM-CONTAINER-ESCAPE-001; SEM351, SEM356) | BORROW-CORE-001 | Not optional (soundness). `Collect` over a claim-retaining iterator stays rejected; such an iterator declares a non-independent ItemRelation. |
| BO4 | One total disposition join for fallible Take | BORROW-CORE-001 (its fallible-join disposition work) | Not optional (it removes false Committed facts). |
| BO5 | Sound fallible-Take shapes re-admitted by FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition | BORROW-PRECISION-001 (its owner row prepared by BORROW-BASELINE-001 T1.10) | Std code avoids ThenCommit, FailViaLocal, ChangeParam, UseCleanup, StoreThenReturn, Keep hand-back, ChangeLocalConsume, ThunkIntoResultCallee and mutable-alias retention. A milestone that cannot avoid one is blocked on FALLIBLE-TAKE-RECLAIM-001 and records it. |
| BO7 | `prior_backed_by(result, slot)` for Replace (FN2, REPLACE-RESULT-BACKING-001) | BORROW-PRECISION-001 | The Replace result keeps today's conservative backing. |
| BO9 | BORROW-PRECISION-SURVIVORS-001, EMPTY-CASE-EVIDENCE-001, PARTIAL-MOVE-RECLAIM-001, GENERIC-PANIC-EDGE-001 | BORROW-PRECISION-001 | The milestone uses the qualified shapes and records the blocker; never a Std workaround (plan §13). |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

Conventions used below:
- **Relation facts** are written with RELATION-SOURCE-001's presentations. The
  bracket facts in the tables show today's spelling (`borrows`, `backed_by`).
- **BF-G3 permission.** Every payload-generic type here declares
  `requires T: MustDrop` at type level (OPAQUE-BOUNDS-001), so every member
  and generic conformance, read-only ones included, admits obligation-carrying
  payloads. Members state only their own additional bounds. Bodies pass every
  payload value on along every edge, the Panic edge included (MP1).
- **Retention** (borrowing.md, BA8). Every member that stores a value states
  it: `backed_by(self, value)` for Add, AddReserved, AddAll, Insert, Set and
  Pool.Add; `backed_by(result, value)` for Box.Create and Shared.Create. The
  bodies store through raw pointers, so the fact is declared, never inferred.
  Acceptance includes a COR fail case per family that mutates the source of a
  stored view.
- **Raw owners** (OWNER-FACTS-001). A type with a `RawStorage`, `Uninit` or
  `[Uninit[T]; N]` field, or a crossing role, is a raw owner. It is MoveOnly
  and declares exactly one `@cleanup`, its release. The release runs at
  StorageReclaim when the payload carries no obligation, and through `use`
  otherwise. A `take self` member of the owner's own module ends `self` without
  the release only inside a reasoned `unsafe` block of the `detach_handle`
  category.
- **Unsafe placement** (SR26). Unsafe code appears only in the modules each
  manifest lists under `[unsafe] modules` (Greenfield table).

### M1. Protocol adoption, the Sys ABI base and System

Owners: `lib/Std.Kernel` (prelude), `lib/Std.IO` (error types), new
`lib/Std.Sys.Win32`, `lib/Std.Sys.Posix` and `lib/Std.Sys`, `lib/Std.Memory`
(System), `lib/Std.Testing` (test allocators). Compiler:
`src/Buk.Backend.Llvm/LlvmStartup.fs`, `LlvmStorage.fs`;
`src/Buk.Codegen/AbiPlan.fs`, `LayoutPlan.fs`; `src/Buk.Semantics/Builtins.fs`;
the `bukc test` driver; `CodegenPolicy.Instrumentation` (shared with
TEST-POINTS-001). Tests: `tests/Buk.Tests/CorpusTests.fs` and the native
suites. Std lint.

**Signature table.**

Kernel. ALLOC-PROTOCOL-001 lands these; M1 relies on exactly this contract,
spelled as that slice lands it.

```buk
@prelude export enum AllocError: i32 { Exhausted, TooLarge }

// Copy. Invariant: Alignment() is a power of two and
// ByteLength() + Alignment() - 1 <= isize.Max.
export struct Layout
{
    export trusted func Of[T](): Layout;
    export func ArrayOf[T](count: usize): Layout fails AllocError;      // TooLarge past the invariant
    export func Create(byteLength: usize, alignment: usize): Layout fails AllocError; // Panic unless alignment is a power of two (C1)
    export func ByteLength(self): usize;
    export func Alignment(self): usize;
}

// Linear (C2): only a provider's Reclaim or IntoRaw consumes it.
@move_only @must_drop export opaque Allocation
{
    export unsafe func FromRaw(address: MutPtr[u8], byteLength: usize, alignment: usize): Allocation;
    export trusted func Empty(alignment: usize): Allocation;   // zero bytes at the aligned sentinel address
    export func ByteLength(self): usize;                         // usable bytes, at least the request
    export func Alignment(self): usize;
    export unsafe func AsMutPtr(self): MutPtr[u8];
    export unsafe func IntoRaw(take self): MutPtr[u8];
}

export interface AllocatorProvider
{
    func Allocate(self, layout: Layout): Allocation fails AllocError [no_panic, no_trap];
    func Resize(self, change allocation: Allocation, layout: Layout) fails AllocError [no_panic, no_trap];
    func Reclaim(self, take allocation: Allocation) [noalloc, no_panic, no_trap];
}

// The two-word capability; Copy; built only by the compiler from a conformance.
@prelude @builtin_representation(allocator) export opaque Allocator
{
    export trusted func Allocate(self, layout: Layout): Allocation fails AllocError [no_panic, no_trap];
    export trusted func Resize(self, change allocation: Allocation, layout: Layout) fails AllocError [no_panic, no_trap];
    export trusted func Reclaim(self, take allocation: Allocation) [noalloc, no_panic, no_trap];
}
```

The protocol rules M1 relies on: Resize keeps the common prefix and the
alignment, and leaves the allocation unchanged on failure. Reclaim and Resize
accept an Allocation whose byte length lies between the request and the
reported usable size. If ALLOC-PROTOCOL-001 lands `Allocation` without
`@must_drop` or without `Empty`, M1 adds them (one attribute; one member-table
entry).

Std.IO (new; the root module `Std.IO`):

```buk
// Closed: adding a kind is a breaking change (SR21).
export enum IoErrorKind
{
    NotFound, PermissionDenied, AlreadyExists, IsADirectory, NotADirectory,
    DirectoryNotEmpty, ReadOnlyFileSystem, StorageFull, FileTooLarge,
    ResourceBusy, CrossesDevices, TooManyLinks, InvalidFilename,
    InvalidInput, InvalidData, TimedOut, WouldBlock, BrokenPipe,
    ConnectionRefused, ConnectionReset, ConnectionAborted, NotConnected,
    AddressInUse, AddressNotAvailable, NetworkUnreachable, HostUnreachable,
    Unavailable, Unsupported, OutOfMemory, Other,
}

// Tagged by the domain that produced the number.
export union NativeErrorCode
{
    Win32(u32),        // GetLastError and Winsock values
    NtStatus(u32),     // the NTSTATUS bit pattern
    Errno(i32),
    AddressInfo(i32),  // a getaddrinfo EAI_* value
}

export struct IoError { Kind: IoErrorKind; Code: NativeErrorCode; }
```

All three are Copy and conform to Eq; IoErrorKind also to Hash. They derive
Debug (DERIVE-002), so tests may fail with them (SR25).
STD-PLATFORM-002 M1 replaces the derived Debug with its text form and adds
DisplayFormat. `OutOfMemory` means the OS reported it; allocator failure is
`AllocError`.

ABI base (M1's symbols; one declaration each; `@callconv(.WinApi)` on every
Windows declaration):

| Module | Declaration | Error channel | Link input |
| --- | --- | --- | --- |
| `Std.Sys.Win32.Memory` | `GetProcessHeap(): NullableMutPtr[C.Void] [noalloc, no_panic, no_trap]` | null result, last-error | `kernel32` |
| | `HeapAlloc(heap: MutPtr[C.Void], flags: C.ULong, byteLength: C.Size): NullableMutPtr[C.Void] [no_panic, no_trap]` | null result; does not set last-error | `kernel32` |
| | `HeapReAlloc(heap: MutPtr[C.Void], flags: C.ULong, block: MutPtr[C.Void], byteLength: C.Size): NullableMutPtr[C.Void] [no_panic, no_trap]` | null result, block unchanged; does not set last-error | `kernel32` |
| | `HeapFree(heap: MutPtr[C.Void], flags: C.ULong, block: MutPtr[C.Void]): C.Int [noalloc, no_panic, no_trap]` | zero result, last-error | `kernel32` |
| `Std.Sys.Win32.Errors` | `GetLastError(): C.ULong [noalloc, no_panic, no_trap]` | the last-error reader | `kernel32` |
| `Std.Sys.Win32.Entropy` | `BCryptGenRandom(algorithm: NullableMutPtr[C.Void], buffer: MutPtr[C.UChar], byteLength: C.ULong, flags: C.ULong): C.Long [noalloc, no_panic, no_trap]` | returned NTSTATUS | `bcrypt` |
| `Std.Sys.Posix.Memory` (POSIX-shared) | `malloc(byteLength: C.Size): NullableMutPtr[C.Void] [no_panic, no_trap]` | null result, errno | `c` |
| | `realloc(block: NullableMutPtr[C.Void], byteLength: C.Size): NullableMutPtr[C.Void] [no_panic, no_trap]` | null result, errno, block unchanged | `c` |
| | `free(block: NullableMutPtr[C.Void]) [noalloc, no_panic, no_trap]` | none | `c` |
| | `posix_memalign(result: OutPtr[C.Void], alignment: C.Size, byteLength: C.Size): C.Int [no_panic, no_trap]` | returned errno | `c` |
| `Std.Sys.Posix.Errors` (linux-gnu) | `__errno_location(): MutPtr[C.Int] [noalloc, no_panic, no_trap]` | the errno reader (Darwin's name: `__error`) | `c` |
| `Std.Sys.Posix.Entropy` (linux-gnu) | `getrandom(buffer: MutPtr[C.Void], byteLength: C.Size, flags: C.UInt): C.SSize [noalloc, no_panic, no_trap]` | -1 and errno | `c` |

Every declaration is `export extern unsafe func`. Constants (named, D5):
`Std.Sys.Win32.Constants` holds `HeapAlignment` (16), `BcryptUseSystemPreferredRng`
(2) and the Win32 and NTSTATUS values the M1 tables name;
`Std.Sys.Posix.Constants` (`src/linux-gnu/`) holds `HeapAlignment` (16) and
the errno values the M1 tables name.

Std.Sys (new package `Buk.Std.Sys`; each module a shared front plus a
per-target `.Native` module):

```buk
module Std.Sys.Memory;
// Preconditions: byteLength > 0; alignment is a power of two; Free and Resize
// receive a block from Allocate or Resize with the same alignment.
export unsafe func Allocate(byteLength: usize, alignment: usize): NullableMutPtr[u8] [no_panic, no_trap];
export unsafe func Resize(block: MutPtr[u8], oldByteLength: usize, newByteLength: usize, alignment: usize): NullableMutPtr[u8] [no_panic, no_trap];
export unsafe func Free(block: MutPtr[u8], alignment: usize) [noalloc, no_panic, no_trap];

module Std.Sys.Entropy;
// Fills every byte from the OS cryptographic generator; blocks until it is seeded.
export func Fill(change bytes: MutableSpan[u8]) fails IoError;

module Std.Sys.Errors;
export func LastError(): NativeErrorCode [noalloc, no_panic, no_trap];   // last-error or errno
export func KindOf(code: NativeErrorCode): IoErrorKind [noalloc, no_panic, no_trap];
export func ToIoError(code: NativeErrorCode): IoError [noalloc, no_panic, no_trap];
```

Std.Memory (root module; the compiler authenticates `System`, so it stays in
the root, SB14):

```buk
// The process-root heap provider (D9). It has no constructor: generated
// startup and the `bukc test` runner create its one value. Zero-sized; Send and Share.
export opaque System { }
conform System to AllocatorProvider;   // bodies forward to Std.Memory' internal heap core
```

Std.Testing (Kernel tier):

```buk
export struct AllocationCounts { Allocations: usize; ByteLength: usize; }
export struct AllocationRequests { Allocate: usize; Resize: usize; Reclaim: usize; }

// Counts what passes to the allocator it wraps. Share when that provider is Share.
export opaque CountingAllocator
{
    export func Create(in storage: Allocator): CountingAllocator;
    export func Live(self): AllocationCounts;
    export func Requests(self): AllocationRequests;
    export func IsBalanced(self): bool;
}
conform CountingAllocator to AllocatorProvider;

export enum FailureMode { Once, Always }

// Request i counts Allocate and Resize calls from zero. Once fails only request
// `failAt`; Always fails it and every later request. Reclaim always forwards.
export opaque FailingAllocator
{
    export func Create(failAt: usize, mode: FailureMode, in storage: Allocator): FailingAllocator;
    export func Requests(self): usize;
}
conform FailingAllocator to AllocatorProvider;
```

`@test` gains its second stage (SR25): `@test func Name(in storage: Allocator)
fails E`.

The `leak-check` build option: a member of `CodegenPolicy.Instrumentation`,
the sorted set of test-build options shared with TEST-POINTS-001's
`runtime-test` (CLI `--leak-check`).

**Design.**

1. **ABI base** (SR6, tech #10).
   - Two packages, `Buk.Std.Sys.Win32` and `Buk.Std.Sys.Posix`. Manifests have no
     target-specific dependencies, so each package lists its declaration files
     under its own target triples and lists an empty root module
     (`src/absent.buk`, a doc comment only) for every other admitted target.
     `Std.Sys` depends on both.
   - Modules are grouped by concern (`.Memory`, `.Errors`, `.Entropy`), plus
     per-target constants and layouts. POSIX-shared declarations (the malloc
     family) live in `src/posix/` and are listed for every admitted POSIX
     target. glibc names (`__errno_location`, `getrandom`) live in
     `src/linux-gnu/`.
   - Each declaration uses the exact C type of its prototype: the SC5-bridged
     scalar where one exists, `C.ULong` or `C.Long` for DWORD, ULONG and
     NTSTATUS, and `Out`/`OutPtr` for out-parameters. Each states audited effect
     facts and one doc line `Error channel: <channel>` from the closed set {none,
     null result, last-error, errno, returned errno, NTSTATUS, HRESULT, EAI}. The
     Std lint rule `abi-error-channel` checks it.
   - One declaration per C symbol across all Std packages. The six old
     `GetLastError` declarations (Std.Sys.Console, Environment, Files, Process,
     Sync.Mutex, Threading) and the four `__errno_location` declarations
     (Console, Files, Process, Scheduling) are replaced by imports from the
     base. All ten are exported today, and no package outside the old Sys set
     imports them (checked at `4972dbcc`); 84 exported externs remain for
     STD-SYSTEM-001 (41) and STD-PLATFORM-002 (43). SEM372
     (FFI-SYMBOL-LINK-001) enforces agreement.
   - `[unsafe] raw_ffi = "audited"`, `raw_ffi_modules` names each declaring
     module (MD2), and `@link(kernel32)`, `@link(bcrypt)` and `@link(c)` bind the
     manifest's native keys (MD5). The base has no policy and no safe wrappers.
2. **Std.Sys core** (SR6). Package `Buk.Std.Sys` depends on Std.IO and both ABI
   bases (Kernel is implicit). Target code exists only in the `.Native` modules
   (`src/windows/<module>.buk`, `src/linux/<module>.buk`). Every module is
   listed under `[unsafe] modules`; the `.Native` modules under
   `raw_ffi_modules`.
   - **Memory.**
     - Windows, alignment ≤ `HeapAlignment` (16, MEMORY_ALLOCATION_ALIGNMENT):
       `HeapAlloc(GetProcessHeap(), 0, n)`, `HeapReAlloc` and `HeapFree`.
       `GetProcessHeap()` is called per operation; it reads the process
       environment block, and a null result is a failed allocation.
     - Windows, alignment above 16: `HeapAlloc(heap, 0, n + alignment)`. The
       block is the raw address rounded up to the next multiple of `alignment`
       strictly above it; the offset lies in [16, alignment] because the raw
       address is 16-aligned. The raw address is stored in the pointer-sized
       word before the block, and Free reads it back.
     - Linux, alignment ≤ 16: `malloc`, `realloc` and `free`. Above 16:
       `posix_memalign`; a nonzero result is the failure, and `result` is then
       untouched.
     - Resize above 16 on both targets allocates a new aligned block, copies
       the common prefix with `MutableSpan.CopyFrom` (one memcpy) and frees the
       old block; neither `realloc` nor `HeapReAlloc` keeps the alignment.
     - A null result, or a nonzero `posix_memalign`, leaves any original block
       valid (tech #16).
   - **Entropy.** `Fill` returns at once for an empty span.
     - Windows: `BCryptGenRandom(null, …, BcryptUseSystemPreferredRng)` in
       chunks of at most `MaximumEntropyChunkBytes` (the ULONG maximum). A
       nonzero NTSTATUS fails with `NtStatus`.
     - Linux: `getrandom(…, 0)` looped over short reads; EINTR retries; any
       other errno fails with `Errno`.
     - It blocks until the OS generator is seeded. Hash seeds use the
       non-blocking ProcessSeed cell (M3) instead.
   - **Errors.** `LastError()` reads `GetLastError` on Windows and errno on
     POSIX. Callers read it immediately after the failing call, before any
     other call. Functions that return their error are read from the result
     (`posix_memalign`: errno; `BCryptGenRandom`: NTSTATUS). `KindOf` uses one
     table per domain per target in `Std.Sys.Errors.Native`. M1's tables hold
     the entries its own calls produce (getrandom: ENOSYS → Unsupported, EINVAL
     → InvalidInput, EFAULT → Other; BCryptGenRandom: STATUS_INVALID_PARAMETER →
     InvalidInput, STATUS_NO_MEMORY → OutOfMemory). Any other code maps to
     Other. STD-PLATFORM-002 M1 completes the tables. The tables are data, with
     one UNIT row per entry.
3. **Std.IO error types.** Shared code only; Std.IO depends on nothing but the
   implicit Kernel.
4. **System** (SR12, D9).
   - Zero-sized and `opaque` with no constructor. Startup and the runner
     produce its value by its authenticated identity and build its capability
     from the `System: AllocatorProvider` provider table. Its capability has
     static backing with a Share provider (OWNER-FACTS-001 Scope 4.2).
   - **Allocate.** Zero bytes return `Allocation.Empty(alignment)` with no OS
     call. Otherwise `Std.Sys.Memory.Allocate`; null maps to `Exhausted`. The
     usable size is the request.
   - **Resize** (tech #16). Resize to zero bytes reclaims the block and returns
     the sentinel; Resize from the sentinel allocates. `realloc` and
     `HeapReAlloc` are never called with zero bytes. A null result maps to
     `Exhausted`, and the original block stays valid.
   - **Reclaim.** Zero bytes do nothing; otherwise `Std.Sys.Memory.Free`. A
     failed `HeapFree` can only mean a corrupted heap; Reclaim is infallible and
     no-trap, so it ignores it.
5. **Startup and the test runner.**
   - `LlvmStartup.emit` accepts `Main(…, in storage: Allocator)` keyed on the
     Kernel `Allocator` declaration and passes the System capability. Its ABI
     stays two words; the context is the address of System's value in the
     startup frame.
   - An executable whose Main declares a storage destination, and whose graph
     lacks `Buk.Std.Memory`, gets one located diagnostic naming the missing
     dependency (SR8).
   - `bukc test` mints System. A test with `in storage: Allocator` receives
     `CountingAllocator.Create(in: system)`'s capability. When the test returns
     (success, typed failure, or a contained Panic), an unbalanced allocator
     fails it with `storage imbalance: <n> allocations, <b> bytes live`. The
     runner adds `Buk.Std.Memory` and `Buk.Std.Testing` as runner-only graph
     nodes. STD-CORE-001 M1's diagnostic for a storage parameter is deleted.
6. **The leak-check build** (SR12, F18, sceptic #8).
   - Startup creates `CountingAllocator.Create(in: system)` in its frame and
     passes the counting capability to Main; that capability has the same
     static backing.
   - After Main returns, on any exit, startup reads `Live()`. If it is not zero,
     startup writes `storage leak: <n> allocations, <b> bytes live` to standard
     error through PANIC-REPORT-001's startup write and exits with status 103
     (`LeakCheckExitStatus`, test builds only, documented beside 101 and 102).
   - The option adds `Buk.Std.Testing` to the graph. The identities startup
     calls (`CountingAllocator`, `Create`, `Live`) are authenticated in the
     Std.Testing root (role `leak-check`).
   - The corpus runner builds every `run` case with the option, and so does
     every native suite that runs a program (`NativeStdTests`,
     `NativeConcurrencyTests` and the rest). Expectations that pinned the old
     trap move to exit 103.
   - Order inside M1: the option lands and the corpus and native suites pass
     under it before the compiler counter and trap are deleted.
7. **Test allocators** (SR12, SR25).
   - State is `Atomic[usize]` counters with Relaxed increments, read after the
     counted work has been joined. A counting wrapper of a Share provider is
     therefore Share, and a leak-check build never changes what may cross
     threads. They need no RawCell.
   - CountingAllocator: a successful Allocate adds (1, bytes) to Live and 1 to
     Requests.Allocate; a successful Resize adjusts Live.ByteLength; Reclaim
     subtracts (1, bytes). Every call increments its Requests counter; a failed
     call changes nothing else.
   - FailingAllocator: one atomic request counter; a failure returns
     `Exhausted` and leaves the allocation unchanged.
8. **Kernel prelude.** `Allocator` and `AllocError` are Kernel prelude names
   (SR8). If ALLOC-PROTOCOL-001 kept the global builtin-name route for them,
   M1 deletes it (`BuiltinTypeIdentity.tryParse` arms) and adds `@prelude`.

**Compiler work.**
- `LlvmStartup.emit`: the storage arm and the leak-check wrapper. Deleted:
  `usesSystemAllocator`, `usesProcessHeap`, `getProcessHeapType`,
  `getProcessHeap`, `systemProvider`, the `allocatorContext` and
  `outstandingAddress` values, and the `storage_balanced`/`storage_leaked`
  blocks.
- `LlvmStorage`: deleted `allocateHeap`, `resizeHeap`, `freeHeap`,
  `incrementSystemOutstanding`, `freeSystemBacking`, `systemAllocatorContext`,
  `emitSystemAllocator`, and the System globals and heap imports in
  `declareStorage`. Kept: the provider-table calls as ALLOC-PROTOCOL-001 leaves
  them, and `emitScratchAllocator`.
- `AbiPlan` and `LayoutPlan`: the `SystemAllocator` plan is deleted.
- `Builtins.fs`: authenticated identities for `System` and the three
  leak-check identities, each with a shape check and an inventory row.
- The `bukc test` driver: System minting and the balance check.
- The Main-storage dependency diagnostic.
- `CodegenPolicy.Instrumentation`: the `leak-check` member, with CLI, codegen
  identity, receipt and cache-key plumbing. Whichever of M1 and TEST-POINTS-001
  lands first builds the set.
- Std lint: the `abi-error-channel` rule; the ratchet entries of the ten
  migrated declarations are removed.

**Deletes.** The compiler System provider, counter and leak trap (above); the
ten duplicate declarations; tests pinning the trap or the counter
(`SC006C.llvm-balance` and its siblings).

**Migration.** A mechanical script, rerunnable in check mode, kept with the
review record:
- adds `Buk.Std.Memory` (`// deps: Std.Memory` in corpus headers, a manifest
  dependency elsewhere) to every package whose Main declares a storage
  destination (about 437 corpus files at `4972dbcc` lack it), and to every
  package that names List, OwnedArray, Box, SmallList, Shared, Weak or String
  without it (about 297 corpus files, overlapping). M4–M7 then change no
  headers;
- adds the Memory dependency to `lib/Std.Platform`, `lib/Std.Sync`,
  `lib/Std.Thread`, `lib/Std.Runtime` (SB14) and `dogfood/bsum`;
- rewrites the ten old declarations into imports from the base, with the type
  adaptations the exact base types need.

**Landable:** yes. At the boundary: System is the only System implementation;
the leak oracle is the leak-check build; every builtin container allocates
through the capability built from Std's System; the ABI base owns every M1
symbol. If M1 trips W4, steps 1–3 (ABI base, Std.Sys core, IoError types) land
first. They change no consumer except the ten imports.

### M2. RawStorage, inline Uninit and raw copies

Owners: `lib/Std.Kernel` (root: `Uninit`), `lib/Std.Memory` (root:
`RawStorage`; new `Std.Memory.Storage`). Compiler: `src/Buk.Semantics`
(`TypeDefinitions`, `TypeSyntaxBinding`, `ForeignExpressionBinding`,
`OwnershipObligations`, `Ffi.fs`, `FfiHeader.fs`, `FfiTreaty.fs`, the
declaration-keyed member table); `src/Buk.Mir` (`MirModel`,
`MirMaterialization`, `MirLowering`, `MirValueVerification`, `MirFacts`,
`MirRelationInference`); `src/Buk.Codegen` (`AbiPlan`, `LayoutPlan`);
`src/Buk.Backend.Llvm` (`LlvmPrimitives`, `LlvmCleanup`, `LlvmTypes`);
projection; `status/compiler-primitives.json`.

**Signature table.**

```buk
// Std.Kernel root. Copy, with T's size and alignment and no validity invariant.
// Every read is unsafe. As a field it carries T's obligation (OWNER-FACTS-001).
@builtin_representation(uninit) export opaque Uninit[T] requires T: MustDrop
{
    export trusted func Create(): Uninit[T];
    export trusted unsafe func Write(change self, take value: T);
    export trusted unsafe func AssumeInit(take self): T;
    export trusted unsafe func AssumeInitView(self): View[T] [borrows(result, self), backed_by(result, self)];
    export trusted unsafe func AssumeInitMut(change self): MutView[T] [borrows(result, self), backed_by(result, self)];
    export trusted unsafe func AsPtr(self): Ptr[T] [backed_by(result, self)];
    export trusted unsafe func AsMutPtr(change self): MutPtr[T] [backed_by(result, self)];
}
// Inline raw storage: `[Uninit[T].Create(); N]`.

// MutPtr[T] members (the compiler-owned raw-pointer family).
unsafe func CopyFrom(self, source: Ptr[T], count: usize);             // memcpy of count elements; no overlap
unsafe func CopyFromOverlapping(self, source: Ptr[T], count: usize);  // memmove of count elements

// Std.Memory root. MoveOnly owner of one allocation of Capacity() slots and its captured capability.
@builtin_representation(raw_storage) @move_only export opaque RawStorage[T]
{
    export trusted func Allocate(capacity: usize, in storage: Allocator): RawStorage[T] fails AllocError;   // SR39: an allocating constructor says so
    export trusted func Capacity(self): usize;                 // usize.Max for a zero-sized T
    export trusted func Resize(change self, capacity: usize) fails AllocError;
    export trusted unsafe func AsPtr(self): Ptr[T] [backed_by(result, self)];
    export trusted unsafe func AsMutPtr(change self): MutPtr[T] [backed_by(result, self)];
}
```

`Std.Memory.Storage` (unsafe typed element operations; every bound and
initialization fact is the caller's):

```buk
export unsafe func WriteAt[T](change storage: RawStorage[T], index: usize, take value: T) requires T: MustDrop;
export unsafe func TakeAt[T](change storage: RawStorage[T], index: usize): T requires T: MustDrop;
export unsafe func ReadAt[T](storage: RawStorage[T], index: usize): T requires T: Copy;
export unsafe func ViewAt[T](storage: RawStorage[T], index: usize): View[T] [borrows(result, storage), backed_by(result, storage)];
export unsafe func MutViewAt[T](change storage: RawStorage[T], index: usize): MutView[T] [borrows(result, storage), backed_by(result, storage)];
export unsafe func AsSpan[T](storage: RawStorage[T], count: usize): Span[T] [borrows(result, storage), backed_by(result, storage)];
export unsafe func AsMutableSpan[T](change storage: RawStorage[T], count: usize): MutableSpan[T] [borrows(result, storage), backed_by(result, storage)];
export unsafe func CopyWithin[T](change storage: RawStorage[T], source: Range[usize], destination: usize) requires T: Copy;
export unsafe func MoveWithin[T](change storage: RawStorage[T], source: Range[usize], destination: usize) requires T: MustDrop;
// Non-generic core (SB15): the growth policy of List, Pool and STD-COLLECTIONS-001's owners.
internal func GrowCapacity(current: usize, required: usize, elementByteLength: usize): usize fails AllocError;
```

**Design.**

1. **Inline Uninit** (SR9, C3).
   - Representation: T's layout, through the `uninit` builtin representation.
     `Create` is an undefined value of that layout; `Write` is a store;
     `AssumeInit` reinterprets the bits as T; `AsPtr` and `AsMutPtr` are the
     address of the receiver's place, which is lent by reference because the
     result names it.
   - Uninit is Copy, so `[Uninit[T].Create(); N]` is a repeat expression of N
     inline slots. An inline Uninit of an address-sensitive T is itself
     address-sensitive (RAWCELL-001 Scope 2.1).
   - Carrier status follows OWNER-FACTS-001's field-position rule: a field of
     type `Uninit[T]` or `[Uninit[T]; N]` makes its owner carry T's obligation
     and makes it a raw owner. A standalone Uninit carries nothing.
   - The old raw-pointer kind is deleted. Uninit is no longer an FFI parameter
     type: an extern signature that names it rejects.
2. **Out and OutPtr stay** (C3). They are FFI out-parameter types whose
   initialization a foreign success treaty can prove (`FfiTreaty.fs`), so
   `Take` after a treaty-proven call needs no unsafe block. Inline Uninit is a
   storage value with no treaty and no pointer representation. The two no
   longer overlap: FFI out-parameters use Out/OutPtr, and storage cores use
   Uninit.
3. **Raw copies** (C4). `CopyFrom` lowers to `llvm.memcpy` and
   `CopyFromOverlapping` to `llvm.memmove`, both of `count × size(T)` bytes.
   They are `raw_pointer_deref` operations. Zero counts access nothing.
   RawStorage keeps `CopyWithin` (Copy duplication) and `MoveWithin` (owner
   relocation), both memmove.
4. **RawStorage** (SR9; RAWSTORAGE-001).
   - Representation: address, capacity in elements, captured capability (four
     words).
   - `Create` computes `Layout.ArrayOf[T](capacity)` (TooLarge on overflow).
     Capacity 0 and a zero-sized T allocate nothing and use the aligned
     sentinel; a zero-sized T reports capacity `usize.Max`.
   - Capacity is the requested count; excess usable bytes are ignored, so
     reclaim reconstructs the exact Allocation (address, capacity × size(T),
     align(T)).
   - `Resize`: an equal capacity is a no-op; 0 reclaims and returns to the
     sentinel; from 0 it allocates; otherwise the provider's Resize. Failure
     leaves contents and capacity unchanged. Resize never touches slots beyond
     moving bytes.
   - StorageReclaim reclaims the allocation through the captured capability
     when capacity and size(T) are both nonzero. It never touches slots.
   - **Carrier and crossing.** As a field it carries T's obligation
     (OWNER-FACTS-001 gate 2 (i)). It is Send exactly when T is Send and Share
     exactly when T is Share, never Sync, because it uniquely owns its slots.
     The captured capability's backing relation applies on top
     (OWNER-FACTS-001 Scope 4). Owners that hold RawStorage therefore cross
     structurally and need no role.
   - **Relations.** RawStorage is the allocation-backed root
     (`MirFacts.allocationBackedTypes`): a view derived from it survives a move
     of its owner and is invalidated by any Change of it, a Resize included.
     `MirFacts.storageReachableTypes` roots at it, and `heldPayloads` of
     `RawStorage[T]` is `[T]`.
   - **No IntoAllocation.** An Allocation never leaves a RawStorage. An owner
     that manages a raw allocation directly (Shared's control block, M7)
     allocates and reclaims through its captured capability.
5. **Typed element operations.** Ordinary unsafe Buk over `AsMutPtr`, `Offset`,
   `Write`, `Take`, `Read` and the reconstruction family, unchecked. Each
   body's reason names the bound and initialization facts its caller asserts;
   each caller's reason names where it established them.
6. **Growth core.** `GrowCapacity` returns max(2·current, required), at least
   the size-class minimum (8 for 1-byte elements, 4 up to 1 KiB, otherwise 1),
   and fails `TooLarge` beyond the Layout invariant.

**Compiler work.**
- Added: the `uninit` and `raw_storage` representations through
  DECL-VIEWS-001's mechanism: layouts (`LayoutPlan`, `AbiPlan`), member-table
  entries, MIR kinds (for example `MirUninit` and `MirRawStorage`), LLVM types
  and lowering. RawStorage's create, resize and reclaim go through the provider
  table. StorageReclaim of `raw_storage` lives in `LlvmCleanup.reclaimValueWith`.
  Also: projection keys with hostile denial; carrier classification in
  `OwnershipObligations.builtinOwnership` through OWNER-FACTS-001's class (the
  three representation adapters agree); the relation roots in `MirFacts` and
  `MirRelationInference`; RAWCELL-001's address-sensitivity predicate extended
  to Uninit.
- Added: `MutPtr.CopyFrom` and `CopyFromOverlapping` in
  `ForeignExpressionBinding`'s pointer member table, their bound, HIR and MIR
  operations, and LLVM memcpy and memmove.
- Deleted, the Uninit raw-pointer kind:
  - `TypeDefinitions`' `BuiltinUninit` arm producing
    `RawPointerType(Uninitialized, …)`, and the `Uninitialized` pointer kind
    and its arms in `Ffi.fs`, `FfiHeader.fs`, `FfiTreaty.fs` and
    `ForeignExpressionBinding` (`createInitializationStorage`, the
    `AssumeInit` arm);
  - `BoundUninitCreate`, `BoundAssumeInit`, `HirUninitCreate`, `HirAssumeInit`,
    `MirUninitCreate` and `MirAssumeInit`, with their loan rows in
    `MirOperation` and verifier arms;
  - `MirMaterialization`'s `Uninit` → `MirRawPointer(Uninitialized, …)` arm and
    the `MirUninitCreate` alloca arm in `LlvmPrimitives`;
  - `OwnershipObligations`' Uninit `MoveOnlyValue` row;
  - the `buk.builtin/Uninit` identity, re-keyed to the Kernel declaration, and
    the F# tests that pin the old kind (`FfiTests`,
    `OwnershipAgreementTests` arms).

**Migration.** No Buk source uses Uninit today (compiler report F33). F# tests
migrate.

**Landable:** yes. RawStorage and inline Uninit are the only storage substrate
added. The builtin containers keep their own storage until their family's
milestone deletes it; no container uses both.

### M3. Allocators and process cells

Owners: `lib/Std.Memory` (`Allocators`; `Collections` for Pool/Handle),
`lib/Std.Kernel` (root: `ProcessSeed`, `FreshIdentity`). Compiler: new
`src/Buk.Backend.Llvm/LlvmProcessCells.fs`; `src/Buk.Semantics/Ffi.fs`
(`TrustedPrimitive`) and `DeclarationContracts.fs` (trusted shapes);
`src/Buk.Codegen/LinkPlan.fs` and `src/Buk.Compiler/CompilationHost.fs` (the
Windows `bcrypt` system library); `src/Buk.Mir/Relations.fs` and
`BorrowSolve.fs` (unproduced Arena inputs); `status/compiler-primitives.json`,
`status/compiler-architecture.json`.

**Signature table.**

```buk
// Std.Memory.
// MoveOnly; storage-only (never MustDrop; needs no use); Send, never Share.
@move_only export opaque Arena
{
    State: RawCell[ArenaState];

    export func Create(in storage: Allocator): Arena;                         // no chunk until first use (SR39)
    export func WithCapacity(byteLength: usize, in storage: Allocator): Arena fails AllocError;
    export func Reset(change self);
}
conform Arena to AllocatorProvider;

// MoveOnly; holds the caller buffer's exclusive loan for its whole life.
@move_only export opaque FixedStorage
{
    Buffer: MutableSpan[u8];
    Region: RawCell[BumpRegion];

    export func Create(take buffer: MutableSpan[u8]): FixedStorage;
    export func Reset(change self);
}
conform FixedStorage to AllocatorProvider;

// Std.Collections. Raw owner; MustDrop exactly when T carries an obligation.
@move_only export opaque Pool[T] requires T: MustDrop
{
    export func Create[D](in storage: Allocator, using discharge: D): Pool[T] requires D: Discharge[T];
    export func WithCapacity[D](capacity: usize, in storage: Allocator, using discharge: D): Pool[T] fails AllocError
        requires D: Discharge[T];
    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Add(change self, take value: T): Handle[T] fails Rejected[T, AllocError];
    export func Get(self, handle: Handle[T]): Option[View[T]] [borrows(result.Some, self), backed_by(result.Some, self)];
    export func GetMut(change self, handle: Handle[T]): Option[MutView[T]] [borrows(result.Some, self), backed_by(result.Some, self)];
    export func Contains(self, handle: Handle[T]): bool;
    export func Remove(change self, handle: Handle[T]): Option[T];
    export func Clear(change self);
    export func GetDisjointMut[const K: usize](change self, handles: [Handle[T]; K]): [MutView[T]; K] fails DisjointHandleError;
    export func Iter(self): opaque Iterator[Item = (Handle[T], View[T])];
    export func Mut(change self): opaque Iterator[Item = (Handle[T], MutView[T])];
    @cleanup export func DischargeRemaining(take self);
}

// Copy; Eq and Hash over (pool identity, index, generation).
export opaque Handle[T] { Pool: u64; Index: u32; Generation: u32; }
export enum DisjointHandleError { InvalidHandle, Duplicate }

// Std.Kernel root: compiler-owned process cells (SR11).
@trusted(process-seed) export func ProcessSeed(): u64 [noalloc, no_panic, no_trap];
@trusted(fresh-identity) export func FreshIdentity(): u64 [noalloc, no_panic];
```

`Mut` uses MutableSpan.Mut's item relation after STD-CORE-001
(`.ExclusiveLend` until the ExclusivePartition gate). The plan's default
parameter row gates M4; if it has not landed by M3, `Arena.Create` and
`Pool.Create` take `capacity: usize` with no default, and M4 adds `= 0`
(source-compatible).

**Design.**

1. **Bump core.** One non-generic internal core in `Std.Memory`
   (SB15), `BumpRegion { Start: usize, Cursor: usize, End: usize }`
   (addresses as integers, so a RawCell of it is Send), shared by Arena and
   FixedStorage:
   - Allocate aligns the cursor's address up, checks the end, and advances.
     Zero bytes return `Allocation.Empty`.
   - The last allocation is the one whose address plus byte length equals the
     cursor.
   - Resize of the last allocation is in place: it grows when the region has
     room and always shrinks. Any other Resize allocates, copies the common
     prefix (one memcpy) and leaves the old space until Reset.
   - Reclaim of the last allocation pops the cursor; any other Reclaim does
     nothing. The usable size is the request.
2. **Arena** (SR12; ARENA-001; plan §10: chunked bump allocation, geometric
   chunks, a large-object path; baseline `bumpalo`).
   - State: `RawCell[ArenaState]`, where `ArenaState` holds the parent
     capability (a capability field, OWNER-FACTS-001), the chunk owners as a
     `List[RawStorage[u8]]` allocated from the parent, and the current
     `BumpRegion`. Providers mutate state only through RawCell (SR9).
   - Chunks: the first is `max(capacity, MinimumChunkBytes)`, created at
     Create when capacity > 0 and at the first allocation otherwise. The next
     regular chunk is `max(2 × previous regular chunk, request + alignment)`.
     If that allocation fails, one retry asks for exactly `request + alignment`
     before failing.
   - Large objects: a request above `LargeObjectFraction` (a quarter) of the
     current chunk gets its own exactly sized chunk (`request + alignment − 1`),
     which does not become current.
   - Any failure is `AllocError` with the arena unchanged.
   - `Reset(change self)` keeps the largest regular chunk, reclaims the others
     through the parent and moves the cursor to its start.
   - Arena declares no cleanup: its fields reclaim the chunks.
   - **Nesting.** `Arena.Create(in: parentArena)` (or `WithCapacity`) takes its chunks
     from the parent. `Mark`, `Rewind`, `Child` and `Allocator()` are deleted
     (SR12, SR34); Arena conforms to `AllocatorProvider` directly.
   - **Invalidation (F10).** The decision is storage-only invalidation through
     borrow facts, and the invalidation acceptance stays. Every owner created
     `in: arena` captures the arena's capability, which is a backing relation on
     the arena (OWNER-FACTS-001 Scope 4). So `Reset(change self)`, a move of the
     arena and its end of scope conflict with every live arena-backed owner and
     every view derived from one, and the borrow solver rejects them. A child
     arena's capability is a backing relation on its parent. No mark, rewind or
     region-generation fact is needed. FN4 already deleted most of those
     unproduced inputs before E0; this milestone deletes only the Arena-specific
     remainder (Compiler work).
   - **Crossing.** RawCell is never Share, so Arena is not Share. It is Send by
     RAWCELL-001's default (a RawCell is Send when its value is); under that
     gate's option (b) it declares `@trusted(unique-owner)` instead. An
     arena-backed owner or capability cannot cross to another context
     (OWNER-FACTS-001 Scope 4.4).
3. **FixedStorage.** The bump rules over the caller's buffer. A full buffer
   fails `Exhausted`; there is no growth; Reset restores the whole buffer. The
   buffer's loan lasts as long as the FixedStorage.
4. **Pool and Handle** (collections.md, "Graphs, lists and handles"; C6).
   - Representation: `Values: RawStorage[T]` and `Slots: RawStorage[PoolSlot]`
     with `PoolSlot { Generation: u32; NextFree: u32 }`, the initialized slot
     count, the live count, the free-list head, the pool identity from
     `FreshIdentity()` and the captured Discharge. The two storages grow
     together through `GrowCapacity`. A failure after the first Resize leaves
     the larger first storage, which is harmless: capacity is the smaller of
     the two.
   - A slot is occupied when its generation is odd. Add takes the free-list
     head or the next new slot and makes its generation odd; Remove makes it
     even and pushes it on the free list.
   - **Retirement.** If Remove's new even generation equals `RetiredGeneration`
     (`u32.Max − 1`), the slot never returns to the free list, so no generation
     wraps and no old handle resurrects.
   - Indexes fit u32; `u32.Max` is the empty free-list sentinel. More than
     `MaximumSlots` (`u32.Max − 1`) slots fail `TooLarge`.
   - A handle resolves when its pool identity matches, its index is below the
     slot count and its generation equals the slot's. A stale or foreign handle
     yields None.
   - `GetDisjointMut` checks every handle in request order (InvalidHandle
     first, then Duplicate) before publishing anything. It then mints through
     Kernel's `MutableSpan.GetDisjointMut` over the value storage, so the
     disjointness facts come from the one trusted core.
   - The cleanup and Clear discharge every occupied value exactly once through
     the captured policy.
   - Pool holds RawStorage, so it crosses structurally (M2).
5. **Process cells** (SR11; tech #62).
   - Each is a compiler-emitted private global in Kernel's object, so there is
     one per process, with a trusted bodyless declaration. Neither costs
     anything at startup.
   - **FreshIdentity.** The cell starts at 1. A Relaxed `FetchAdd(1)` returns
     the previous value. A previous value of 0 (after 2^64 − 1 identities)
     traps, so no identity is zero and none repeats.
   - **ProcessSeed.** A Relaxed load; a nonzero value is returned. Otherwise
     the seed is drawn from non-blocking entropy:
     - Linux: `getrandom(GRND_INSECURE)`; on EINVAL, `GRND_NONBLOCK`; on
       failure, a read of `/dev/urandom`;
     - Windows: `BCryptGenRandom` with the system-preferred RNG.

     If every source fails, the documented weak seed mixes
     `llvm.readcyclecounter`, the cell's address and a stack address with
     SplitMix64's finalizer. A zero seed becomes `ZeroSeedReplacement`. A
     Relaxed compare-exchange from 0 publishes it, and the winner's value is
     returned. The call never blocks and never fails.
   - The cells use their own native imports, as startup does, so Kernel source
     stays free of host calls and gains no Sys dependency. SR11's cells are the
     one exception to SB2's "no host capability", and they are compiler-owned.
   - `HashSeed.Fresh()` is STD-COLLECTIONS-001 M1's (SR13); it folds these two
     cells.

**Compiler work.**
- `LlvmProcessCells.fs` (new; fsproj compile order and
  `compiler-architecture.json`) emits the two globals and the trusted bodies.
  `Ffi.TrustedPrimitive` gains `TrustedProcessSeed` and `TrustedFreshIdentity`,
  `DeclarationContracts` their shape checks, and Kernel's grants the two
  declarations. `LinkPlan` and `CompilationHost` add `bcrypt` to the Windows
  system libraries.
- **Starting tree: post-FN4.** FN4 (ratified 13 October 2026, BORROW-CORE-001
  T2.5) has already deleted the solver inputs `Backings`, `PlaceBackings`,
  `Invalidations`, `RegionChildren`, `Marks`, `BackingsAfterMarks`, `Rewinds`
  and `DisjointPlaces` with their validation, solver sections and test-only
  producers before E0. FN4 keeps `GenerationBoundLoan` and the
  `ResetAccess`/`RewindAccess` kinds; this milestone keeps them too, and
  `Reset(change self)` is the producer FN4 records as missing for
  `ResetAccess`.
- `Relations.fs` deletes only the Arena-specific remainder FN4 leaves, if the
  entry probe finds it still present and unproduced: `ArenaMark`,
  `ArenaRewind`, `MarkId`, `RewindInvalidationLoan`, `RewindRetentionLoan`,
  `InvalidMark`, `DuplicateMark`, `CyclicRegion` and `MultipleRegionParents`.
  Deleting anything FN4 keeps (`GenerationBoundLoan`, `RewindAccess`) is a new
  disposition with its own justification and decision row, not part of this
  milestone.

**Deletes.** Foundation's Arena surface (`Mark`, `Rewind`, `Child`,
`Allocator()`, `@cleanup Drop`, the unconditional `@must_drop`), in the Std
owners. The Arena-only relation inputs.

**Migration.** None in code: Arena, FixedStorage and Pool are new. Owner
documents only.

**Landable:** yes. One allocator owner per family; one identity source;
Arena invalidation has one producer, the backing relation.

### M4. Box and OwnedArray in Buk

Owners: `lib/Std.Memory` (`Collections`; root: the Span `ToOwned`
conformance). Compiler: every owner the deletion list names.

**Rules for every container family (M4–M7).**
1. **One declaration.** The family is declared and implemented in one milestone
   in `Std.Collections` and joins the Std.Memory prelude (SR8). Its
   builtin identity and the global builtin-name route for its name are deleted
   in the same milestone.
2. **Representation.** RawStorage (or inline `[Uninit[T]; N]`), a count, and the
   captured policy as a `noalloc no_panic no_trap func(take T)` value built
   from the `using discharge: D` witness (`|take value| D.Discharge(take value)`,
   the Std.Runtime pattern). `Create` takes `[D]` with
   `requires D: Discharge[T]`. An obligation-free T gets the `@default_noop`
   witness.
3. **Ownership** (SR18; OWNER-FACTS-001). Each family is a raw owner. It is
   MustDrop exactly when T carries an obligation; a storage-only instance
   needs no `use`, and its release runs at StorageReclaim. The release disposes
   each initialized element exactly once through the captured policy, then
   the storage is reclaimed. So `List[String]` frees every String.
4. **Panic guards.** Code that holds elements outside their slots across a
   possible Panic (initializers, comparators, predicates) does so only inside a
   `@move_only @must_drop` guard registered with `use`. The guard's `@cleanup`
   restores or discharges the held elements, and its consuming `Finish` disarms
   it (tech #4). A member that panics on a caller bug after taking a value
   (`Insert` past Count, `AddReserved` without capacity) first discharges that
   value through the policy, so no owner is live across the Panic (MP1).
5. **BF-G3 restated.** Box and Shared keep BF-G3's implicit exact-cleanup
   discharge through their policy slot. For a payload with exactly one exact
   `@cleanup` and no lexical `Discharge`, the default is a compiler-supplied
   policy that runs that cleanup, beside `@default_noop` (P4.3). OWNER-FACTS-001
   owns the default. If the owner instead rules that the implicit discharge
   ends with the builtins, M4 and M7 migrate each such call site to an explicit
   policy by script.
6. **Relations and parity.** Relation facts equal the builtin's on the family's
   corpus (DIF). Allocation backing comes from RawStorage.
7. **Crossing.** Structural from RawStorage and the policy value; Shared and
   Weak through `shared-refcount` (M7).
8. **Deletion recipe.** The binder arms (`StorageBinding`, `BodyBinding`
   static calls), bound, HIR and MIR operators and their loan rows
   (`MirModel.MirOperation`), MIR kinds and `MirFacts` arms, `OwnershipObligations`
   rows, `AbiPlan`/`LayoutPlan` layouts, LLVM arms (`LlvmPrimitives`,
   `LlvmTerminators`, `LlvmCleanup`, `LlvmStorage`, `LlvmTypes`), projection keys
   (`buk.builtin/<Name>`), cleanup-synthesis arms
   (`DeclarationCompletion.completeCollectionCleanup`,
   `StorageBinding.collectionCleanupDemand`), the `for` expansion's remaining
   kind cases, and the tests that pin them. Deletion goes by match arm and
   symbol, never by line range.
9. **Parity gates** (SR3; plan §13). The named loops keep the baseline O2 IR
   shape; allocation counts match the baseline; corpus outcomes are identical
   except that a Panic raised by a Std member reports the member's location
   until PANIC-LOCATION-001. MEAS rows are recorded.

**Signature table.**

```buk
@prelude export opaque Box[T] requires T: MustDrop
{
    Storage: RawStorage[T];    // capacity 1
    Discharge: noalloc no_panic no_trap func(take T);

    export func Create[D](take value: T, in storage: Allocator, using discharge: D): Box[T]
        fails Rejected[T, AllocError] requires D: Discharge[T];
    export func Get(self): View[T] [borrows(result, self), backed_by(result, self)];
    export func GetMut(change self): MutView[T] [borrows(result, self), backed_by(result, self)];
    export func IntoInner(take self): T;
    @cleanup export func Release(take self);
}

@prelude export opaque OwnedArray[T] requires T: MustDrop
{
    Storage: RawStorage[T];
    Count: usize;
    Discharge: noalloc no_panic no_trap func(take T);

    export func Create[D](count: usize, func initialize(usize): T, in storage: Allocator, using discharge: D): OwnedArray[T]
        fails AllocError requires D: Discharge[T];
    export func Replace(change self, index: usize, take value: T): T [backed_by(self, value)];   // panics past Count; array[i] = value stores (SR36)
    export func AsSpan(self): Span[T] [borrows(result, self), backed_by(result, self)];
    export func AsMutableSpan(change self): MutableSpan[T] [borrows(result, self), backed_by(result, self)];
    export func IntoIter(take self): opaque Iterator[Item = T];
    export unsafe func AsPtr(self): Ptr[T] [backed_by(result, self)];
    export unsafe func AsMutPtr(change self): MutPtr[T] [backed_by(result, self)];
    @cleanup export func DischargeRemaining(take self);
}
conform[T] OwnedArray[T] to SpanSource[T];
conform[T] OwnedArray[T] to MutableSpanSource[T];

// Std.Memory root (C7): the copy into an owned array.
conform[T] Span[T] to ToOwned requires T: Copy
{
    type Owned = OwnedArray[T];
    func ToOwned(self, in storage: Allocator): OwnedArray[T] fails AllocError;
}
```

OwnedArray takes Count, IsEmpty, Get, GetMut, Iter, Mut,
GetDisjointMut and the span algorithms from the SpanSource and
MutableSpanSource defaults (SR32). If STD-CORE-001 M4's default set lacks one
of Count, IsEmpty, Get, GetMut, Iter or Mut, OwnedArray declares
it with the same contract. The same rule applies to List and SmallList.

**Design.**
- **Box.** `Create` allocates a one-slot RawStorage. On failure it returns the
  value in `Rejected` (A15), so `try Box.Create(take value)` propagates
  AllocError for an obligation-free payload (SR31). `Get` and `GetMut` are
  `ViewAt(0)` and `MutViewAt(0)`. `IntoInner` takes slot 0 and ends `self`
  without the release (`detach_handle`). Release discharges slot 0 through
  the policy. A zero-sized payload allocates nothing.
- **OwnedArray.** `Create` allocates `count` slots, then registers an
  `InitGuard` with `use` and calls `initialize(i)` once per index in ascending
  order. A Panic in `initialize` discharges the initialized prefix through the
  policy, then reclaims the storage. `Replace` swaps through `TakeAt` and
  `WriteAt` and panics at or past Count; `array[i] = value` stores through
  OWNER-INDEX-001 (SR36). `IntoIter` moves the storage into an internal
  raw-owner iterator whose release discharges the residual. The backing never
  moves, so `AsPtr`/`AsMutPtr` are stable (they replace the builtin's
  `StablePointer`).
- **`span.ToOwned(in:)`** allocates `Count()` slots and copies with one
  `CopyFrom` (C7).
- **`OwnedArray.FromList` is deleted.** The zero-copy whole-owner conversion
  needs a Buk List, so it returns at M5 as `List.IntoOwnedArray` (SR34 table
  row requested).

**Compiler work (deletes).**
- `Builtins.fs`: `BuiltinTypeIdentity.Box` and `.OwnedArray`.
- Semantic kinds `BoxType` and `OwnedArrayType`, templates `BuiltinBox` and
  `BuiltinOwnedArray`, and their `TypeSyntaxBinding` and `TypeDefinitions`
  arms.
- `StorageBinding` arms: Box `Get`, `GetMut`, `IntoInner`; OwnedArray `Count`,
  `IsEmpty`, `AsSpan`, `Iter`, `AsMutableSpan`, `Mut`, `StablePointer`,
  `GetChecked`, `GetMutChecked`, `Set`, `IntoIter`, `DischargeRemaining` (today's names).
- `BodyBinding`: the `Box.Create`, `OwnedArray.Create` and `OwnedArray.FromList`
  static calls (`BoundOwnedArrayFromList`), with the `BoundFlow` and
  `FunctionSummaries` arms.
- HIR and MIR: `MirBoxGet`, `MirBoxGetMut`, `MirBoxIntoInner`,
  `MirOwnedArrayAsPointer` and `MirOwnedArrayFromList` (and the HIR and bound
  twins); the kinds `MirBox` and `MirOwnedArray`; the Box and OwnedArray uses of
  `MirBoxCreate` and `MirSystemBoxAllocate` (the terminators stay for Shared
  until M7); their loan rows.
- `MirFacts` (`allocationBackedTypes`, `heldPayloads`, `storageReachableTypes`)
  and `BorrowSolve.collectSharedClaims`' `isStableBackingType` arms for Box and
  OwnedArray; the `BorrowRecovery` arms.
- `OwnershipObligations.builtinOwnership` rows; `AbiPlan` storage-owner
  layouts for Box and OwnedArray; `LlvmPrimitives`, `LlvmTerminators`
  (`MirSystemBoxAllocate` Box and OwnedArray paths), `LlvmCleanup`
  (`reclaimOwner`, the OwnedArray `dischargeElement` dispatch) and `LlvmTypes`
  arms.
- Projection keys `buk.builtin/Box` and `buk.builtin/OwnedArray`; the
  cleanup-synthesis arms; tests that pin them (including the FromList borrow
  corpus, which M5 re-expresses against `IntoOwnedArray`).

**Migration** (script, check mode):
- `Box.Create` failure sites: a site whose function propagates AllocError gets
  `try` (SR31); a `catch` on the error reads `rejected.Error`; a site with a
  MustDrop payload gets an explicit disposal arm.
- `OwnedArray.FromList(take list)`: `lib/Std.IO.Buffered` builds its zeroed
  buffer with `OwnedArray.Create(count, |index| ClearedByte)`. Corpus cases
  that pin the builtin conversion are deleted here and re-expressed in M5.
- `OwnedArray.StablePointer()` becomes `unsafe AsMutPtr()`: Std.Runtime's ring
  buffer, at its call site only.
- `OwnedArray.Create` keeps its spelling; `using` moves after `in storage` per
  SR33 where a call spells both.

**Landable:** yes. Box and OwnedArray exist once, in Buk. The List-shared
operators (`MirListCount` and the rest) stay for List until M5.

### M5. List, text owners and stable sort

Owners: `lib/Std.Memory` (`Collections`, `Text`, new `Sorting`),
`lib/Std.Thread` (ThreadScopeOutcome's representation), `lib/Std.Runtime`
(call sites). Compiler: the List deletion list, `LlvmConcurrency`,
`NativeThreadPlan`, `RuntimePlan`, `Binding.fs`.

**Signature table.**

```buk
@prelude export opaque List[T] requires T: MustDrop
{
    Storage: RawStorage[T];
    Count: usize;
    Discharge: noalloc no_panic no_trap func(take T);

    export func Create[D](in storage: Allocator, using discharge: D): List[T] requires D: Discharge[T];   // no allocation (SR39)
    export func WithCapacity[D](capacity: usize, in storage: Allocator, using discharge: D): List[T]
        fails AllocError requires D: Discharge[T];
    export unsafe func FromParts(take storage: RawStorage[T], count: usize,
        discharge: noalloc no_panic no_trap func(take T)): List[T];
    export func Capacity(self): usize;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Add(change self, take value: T) fails Rejected[T, AllocError];
    export func AddReserved(change self, take value: T);
    export func AddSpan(change self, items: Span[T]) fails AllocError requires T: Copy;
    export func AddAll[I](change self, take items: I) fails I.Error | AllocError
        requires I: Iterator[Item = T];
    export func Insert(change self, index: usize, take value: T) fails Rejected[T, AllocError];
    export func Replace(change self, index: usize, take value: T): T;     // panics past Count; list[i] = value stores (SR36)
    export func Remove(change self, index: usize): T;
    export func SwapRemove(change self, index: usize): T;
    export func Pop(change self): Option[T];
    export func Truncate(change self, count: usize);
    export func Clear(change self);
    export func RemoveWhere(change self, func remove(item: View[T]): bool);
    export func Drain(change self, func change consumer(take T) [no_panic, no_trap]);
    export func AsSpan(self): Span[T] [borrows(result, self), backed_by(result, self)];
    export func AsMutableSpan(change self): MutableSpan[T] [borrows(result, self), backed_by(result, self)];
    export func IntoIter(take self): opaque Iterator[Item = T];
    export func IntoOwnedArray(take self): OwnedArray[T];
    export func SortStable(change self) fails AllocError requires T: Ord;
    export func SortStableBy(change self, func compare(T, T): Ordering) fails AllocError;
    export func SortStableByKey[K](change self, func key(T): K) fails AllocError requires K: Ord;
    @cleanup export func DischargeRemaining(take self);

    // Package-internal: spare-capacity access for the builders (STD-TEXT-001).
    internal func SpareCapacity(change self, minimum: usize): MutableSpan[Uninit[T]] fails AllocError;
    internal unsafe func CommitSpare(change self, count: usize);
}
conform[T] List[T] to SpanSource[T];           // list[i], list[a..b], and every Span read member (SR32, SR36)
conform[T] List[T] to MutableSpanSource[T];    // list[i] = value, list[i] += 1, Sort, Reverse, ...
conform[T] List[T] to FromIterator[T] requires T: MustDrop;
conform[T] List[T] to Clone requires T: Clone;

// Std.Collections: the span forms, with explicit storage.
export func SortStable[T](change items: MutableSpan[T], in storage: Allocator) fails AllocError requires T: Ord + MustDrop;
export func SortStableBy[T](change items: MutableSpan[T], func compare(T, T): Ordering, in storage: Allocator)
    fails AllocError requires T: MustDrop;
export func SortStableByKey[T, K](change items: MutableSpan[T], func key(T): K, in storage: Allocator)
    fails AllocError requires T: MustDrop, K: Ord;
```

Forwarded, not redeclared: Count, IsEmpty, Get, GetMut, Iter,
Mut, GetDisjointMut, Contains, IndexOf, BinarySearch, the unstable Sort family,
Reverse and the other span algorithms (SR32), under the M4 rule.

**Design.**
1. **Growth** (plan §10; baseline Rust `Vec`). `Reserve` and every growing
   member use `GrowCapacity`, then `RawStorage.Resize`, which stays in place
   when the provider allows. An empty List allocates nothing and still captures
   its storage.
2. **Members.**
   - `Add`: if Count equals Capacity, grow by one through the policy; on
     failure return the value in Rejected, list unchanged. Then `WriteAt` and
     increment. The growth call is out of line, so the steady-state loop is a
     compare, a store and an increment.
   - `AddReserved` discharges the value and panics with
     `reserved capacity exceeded` (the text of PANIC-REPORT-001's built-in
     reason, kept for parity) when Count equals Capacity.
   - `AddSpan` reserves once, then copies once (`CopyFrom`: one memcpy).
   - `AddAll` reserves SizeHint's lower bound once, then adds each item,
     growing by the policy. On failure (`I.Error` or AllocError) the list
     returns to its original Count: the items this call added are discharged
     through the policy, and the residual source is disposed as Collect does
     (its cleanup, or nothing when it is obligation-free). The list is
     unchanged (failure atomicity), and the contract names the added items
     DISCHARGED.
   - `Insert` discharges the value and panics (`index out of bounds`) when
     index exceeds Count. It grows first; on failure it returns the value in
     Rejected. It then shifts the tail with one `MoveWithin` and writes.
   - `Remove` and `SwapRemove` panic (`index out of bounds`) at or past Count
     (C8). Remove shifts with one `MoveWithin`; SwapRemove moves the last
     element into the hole. `Pop` returns None on an empty list.
   - `Replace` swaps and panics at or past Count, as `Remove` does; `list[i] =
     value` stores an obligation-free element through OWNER-INDEX-001 (SR36).
   - `Truncate` and `Clear` discharge the removed elements in ascending index
     order. `Truncate(count)` with count at or past Count does nothing.
   - `RemoveWhere` compacts in place, preserving order. Removed elements are
     discharged through the policy. A `BackshiftGuard` (Rust's
     `BackshiftOnDrop`) closes the gap if `remove` panics, so every element stays
     owned exactly once.
   - `Drain` hands every element to `consumer` in order. Capacity is kept.
   - `IntoIter` moves the storage into an internal raw-owner iterator with an
     exact SizeHint, whose release discharges the residual.
   - `IntoOwnedArray` shrinks the storage to Count when the provider allows (on
     failure it keeps the larger storage) and moves it into an OwnedArray
     without copying elements.
   - `FromParts` is unsafe: slots [0, count) must be initialized and the policy
     must accept every T.
   - `SpareCapacity` reserves at least `minimum` slots past Count and lends
     them as `MutableSpan[Uninit[T]]`. `CommitSpare(count)` appends that many
     spare slots without a copy; a count past the spare region panics.
   - `Clone` (`T: Clone`) clones into a new storage under a guard that
     discharges a partial clone on failure; for a Copy T it is one memcpy.
   - FromIterator: STD-COLLECT-001's builder members, with one reservation from
     SizeHint's lower bound (STD-CORE-001 M5).
3. **Loops.** `for x in list` iterates shared views and `for x in take list`
   consumes through IntoIter, by STD-CORE-001 M5's `for` rule. `list.Sort()`
   and the other span algorithms reach List through MutableSpanSource.
4. **Stable sort** (plan §10; Munro and Wild, "Nearly-Optimal Mergesorts",
   ESA 2018, as in CPython's listsort; baseline Rust `slice::sort`, driftsort).
   - At n ≤ `SmallSortThreshold` (20): insertion sort under an `InsertionHole`
     guard, with no allocation.
   - Otherwise one buffer of ⌈n/2⌉ slots is allocated before any element moves.
     The List members use the captured storage, and the Sorting functions their
     `in storage`. Failure is AllocError with nothing moved.
   - Runs: scan left to right for a non-descending run or a strictly descending
     run (reversed in place, which keeps stability). A run shorter than
     `MinRun` (32) is extended with guarded insertion sort.
   - Merge policy: powersort. Each run boundary gets a node power from the
     midpoints of its two adjacent runs, scaled to n. While the stack top's
     power exceeds the new power, the top runs merge.
   - Merge: copy the shorter run into the buffer, then merge back forward or
     backward. Ties take from the left run. A `MergeGuard` copies any remaining
     buffered elements into the hole if the comparator panics.
   - Every comparison index is bounded by its run limits, and no scan relies on
     a sentinel. A comparator that is not a strict weak order therefore yields
     an unspecified permutation, never an out-of-bounds access (tech #4).
   - Cost: O(n log n) comparisons in the worst case, O(n) on presorted input,
     ⌈n/2⌉ extra slots. The generic body is justified under SR26: its loop
     compares T.
5. **Text owners.** String, StringBuilder, ByteBuilder and OwnedBytes stay
   `opaque` over `List[u8]` and move to the Buk List mechanically, with imports
   added. Their API and the byte-loop helpers `AppendText` and `AppendBytes` are
   STD-TEXT-001 M1's (it records that M5 left them). String joins the
   Std.Memory prelude (SR8); redundant imports of it are removed by OD8's
   canonical fix.
6. **Internal compiler consumers** (F13).
   - `ThreadScopeOutcome[E]`'s representation becomes
     `ThreadScopeEvents[E] { Events: RawStorage[ThreadScopeEvent[E]]; Count:
     usize; Discharge: noalloc no_panic no_trap func(take ThreadScopeEvent[E]) }`.
     It is a Std.Thread raw owner whose release discharges its events; the
     compiler authenticates its shape.
   - `LlvmConcurrency` fills it from the event backing and the event-discharge
     thunk it already emits, instead of the builtin List layout.
     `IntoEvents(take self)` returns `List.FromParts(…)`.
   - `NativeThreadPlan` re-keys its outcome shape to the RawStorage layout.
     STD-SYSTEM-001 M4 owns the rest of Std.Thread.
   - `RuntimePlan` and `NativeThreadPlan` drop their `MirList`,
     `MirListReserve` and `MirSystemListReserve` arms.
   - `Binding.fs` drops the `Rejected[T, AllocError]` pre-request for builtin
     List applications.

**Compiler work (deletes).**
- `BuiltinTypeIdentity.List`, `ListType`, `BuiltinList`.
- The List `StorageBinding` arms and the `BodyBinding` static calls.
- `MirListCount`, `MirListCapacity`, `MirListIsEmpty`, `MirListAsSpan`,
  `MirListAsMutableSpan`, `MirListIntoIter`, `MirListNext`,
  `MirListDischargeRemaining`, `MirListGetChecked` and `MirListAddReserved`,
  with their HIR and bound twins and loan rows.
- The terminators `MirListReserve` and `MirSystemListReserve`, and the
  `List.AddReserved` checked form in `LlvmTerminators`.
- The `MirList` kind with its `MirFacts`, `BorrowSolve.isStableBackingType`
  and `BorrowRecovery` arms.
- `LlvmStorage.listCursor`, `listLiveElements` and `listLiveEnd`; the List
  fields of `StorageOwnerLayout` (`CountIndex`, `CapacityIndex`,
  `DischargeWordIndex`, `CursorIndex`); the List reclaim loop in `LlvmCleanup`.
- The `buk.builtin/List` projection keys, the cleanup-synthesis arms, and the
  tests that pin them.

**Migration** (script, check mode):
- FromList's deleted corpus cases are re-expressed against `IntoOwnedArray`.
- `Reserve(1)` then `AddReserved` single inserts in code this milestone
  touches become `try Add`.
- `String` imports are removed where the prelude makes them redundant.
- Std.Runtime and Std.Thread call sites, without behavior change.

**Landable:** yes. List, the text owners and stable sort have one owner each,
and no compiler code builds a List layout.

### M6. SmallList and fixed-array IntoIter

Owners: `lib/Std.Memory` (`Collections`), `lib/Std.Kernel` (root:
`ArrayIntoIter`). Compiler: the SmallList deletion list, the fixed-array
`IntoIter` arm, `Binding.fs`, `Builtins.fs`.

**Signature table.**

```buk
// Never spills and accepts no allocator (arrays.md, collections.md). Raw owner, so MoveOnly.
@prelude export opaque SmallList[T, const N: usize] requires T: MustDrop
{
    Items: [Uninit[T]; N];
    Count: usize;
    Discharge: noalloc no_panic no_trap func(take T);

    export func Create[D](using discharge: D): SmallList[T, N] requires D: Discharge[T];
    export func Capacity(self): usize;                      // exactly N
    export func Add(change self, take value: T) fails Rejected[T, CapacityError];
    export func Replace(change self, index: usize, take value: T): T;     // panics past Count
    export func Remove(change self, index: usize): T;
    export func SwapRemove(change self, index: usize): T;
    export func Pop(change self): Option[T];
    export func Clear(change self);
    export func Drain(change self, func change consumer(take T) [no_panic, no_trap]);
    export func AsSpan(self): Span[T] [borrows(result, self), backed_by(result, self)];
    export func AsMutableSpan(change self): MutableSpan[T] [borrows(result, self), backed_by(result, self)];
    export func IntoIter(take self): opaque Iterator[Item = T];
    @cleanup export func DischargeRemaining(take self);
}
conform[T, const N: usize] SmallList[T, N] to SpanSource[T];
conform[T, const N: usize] SmallList[T, N] to MutableSpanSource[T];

// Std.Kernel root; internal and authenticated. Only the compiler-owned
// `[T; N].IntoIter(take self)` constructs it.
internal opaque ArrayIntoIter[T, const N: usize] requires T: MustDrop
{
    Items: [Uninit[T]; N];
    Next: usize;
    End: usize;

    @cleanup func DropRemaining(take self);      // drops Items[Next..End]; obligation-free T only
}
// An exhausted ArrayIntoIter (Next == End) ends without its release: the `for`
// expansion detaches it (OWNER-FACTS-001, exhausted raw owners). For an
// obligation-free T an early exit runs DropRemaining; for a T with an
// obligation the residual is linear (arrays.md). Acceptance: a full `for` over
// `take [File; 2]` compiles, and an early exit that abandons a File is
// rejected (COR fail).
conform[T, const N: usize] ArrayIntoIter[T, N] to Iterator;   // Item = T, exact SizeHint
```

**Design.**
- **SmallList.** `Add` on a full list returns the value in
  `Rejected[T, CapacityError]` and never allocates. `Remove`, `SwapRemove` and
  `Pop` follow List (C8 applied for one meaning per name). Views cover only
  `[0, Count)`. `IntoIter` moves the inline array into an internal raw-owner
  iterator that keeps the policy.
- **MoveOnly.** SmallList is a raw owner, which is MoveOnly
  (OWNER-FACTS-001 Scope 1.3). The builtin is Copy when its payload is, so
  copies migrate (Migration). If OWNER-FACTS-001 admits Copy for raw owners
  whose only carriers are inline and whose payload is Copy, SmallList keeps
  Copy, and the migration is dropped.
- **Fixed-array IntoIter.** The member surface of `[T; N]` stays compiler-owned
  (arrays.md; plan §2). `IntoIter` constructs `ArrayIntoIter` by moving the
  array's bits into `Items`, with `Next = 0` and `End = N`. `Next` and the
  release are Buk. For an obligation-free T the release drops the residual,
  which reclaims storage-owning elements. For a T with an obligation the
  iterator has no applicable release (P6.1). It is then linear: a residual is
  exhausted or transferred, and abandoning it rejects. arrays.md already
  requires a resource-bearing residual to be exhausted, transferred, returned
  or explicitly discharged.
- Item relation `.Independent` (arrays.md).

**Compiler work (deletes).**
- `BuiltinTypeIdentity.SmallList` and `.SmallListIterator`; `SmallListType`,
  `SmallListIteratorType`, `BuiltinSmallList` and `BuiltinSmallListIterator`.
- `DeclarationCompletion`'s `SmallListName` resolution and SmallList
  application requests.
- `MirSmallListCreate`, `MirSmallListDischargeRemaining`, `MirSmallListCount`,
  `MirSmallListCapacity`, `MirSmallListClear`, `MirSmallListIntoIter`,
  `MirSmallListAsSpan`, `MirSmallListAsMutableSpan`, `MirSmallListRemove` and
  `MirSmallListDrain`, with their twins and loan rows.
- The terminators `MirSmallListAdd` and `MirSmallListSet`, and the kinds
  `MirSmallList` and `MirSmallListIterator`.
- `MirFixedArrayIntoIter`, replaced by the `ArrayIntoIter` construction.
- `Binding.fs`' `Rejected[T, CapacityError]` pre-request.
- The `CapacityErrorType` and `BoundsErrorType` authentication rows
  (`AuthenticatedTypeIdentity`): no builtin types a failure with them any
  more, and the declarations stay ordinary Std types.
- The SmallList cleanup-synthesis arms (`IteratorCleanup`,
  `iteratorCleanupPayload`), `LlvmCleanup`'s SmallList dispatch, and the
  projection keys.

**Migration** (script, check mode):
- `small.Remove(i)` call sites that used its Option become
  `if i < small.Count() { .Some(small.Remove(i)) } else { .None }`.
- Copies of SmallList values become moves or `Clone` calls, driven by the
  compiler's diagnostics.

**Landable:** yes. No compiler-owned inline collection or SmallListIterator
remains.

### M7. Shared and Weak

Owners: `lib/Std.Memory` (`Collections`), `lib/Std.Runtime` (call sites).
Compiler: the Shared/Weak deletion list, `BorrowSolve.collectSharedClaims`, the
remaining cleanup synthesis.

**Signature table.**

```buk
@prelude @trusted(shared-refcount, T) export opaque Shared[T] requires T: MustDrop
{
    Block: MutPtr[SharedBlock[T]];
    Storage: Allocator;

    export func Create[D](take value: T, in storage: Allocator, using discharge: D): Shared[T]
        fails Rejected[T, AllocError] requires D: Discharge[T];
    export func Get(self): View[T] [borrows(result, self), backed_by(result, self)];
    export func Retain(self): Shared[T] [noalloc];
    export func Downgrade(self): Weak[T] [noalloc];
    @cleanup export func Release(take self);
}

@prelude @trusted(shared-refcount, T) export opaque Weak[T] requires T: MustDrop
{
    Block: MutPtr[SharedBlock[T]];
    Storage: Allocator;

    export func Upgrade(self): Option[Shared[T]] [noalloc];
    @cleanup export func Release(take self);
}

// Internal. Written once into raw memory and never a Buk value afterwards.
struct SharedBlock[T]
{
    Strong: Atomic[usize];
    Weak: Atomic[usize];
    Discharge: noalloc no_panic no_trap func(take T);
    Payload: T;
}
```

**Design** (plan §10; tech #41; baseline Rust `Arc`).
- **Create.** `storage.Allocate(Layout.Of[SharedBlock[T]]())`. On failure the
  value returns in Rejected, as for Box. Otherwise one unsafe `Write` of the
  whole block (Strong 1, Weak 1, the policy, the payload), then the claim
  stores the block pointer and the capability. The strong claims together hold
  one implicit weak reference.
- **Retain.** Relaxed `FetchAdd(1)`. A previous count above `isize.Max` traps
  (Rust's Arc aborts). This replaces the builtin's checked Panic
  (`MirCheckedRefCount`, PANIC-REPORT-001's `ClaimCount` reason), which leaves
  with the builtin.
- **Downgrade.** Relaxed `FetchAdd(1)` on Weak, with the same trap.
- **Release (strong).** A Release `FetchSub(1)`. The claim that sees the
  previous count 1 performs an Acquire load of the count, moves the payload out
  with `MutPtr[T].Take` and discharges it through the block's policy, then
  releases the implicit weak reference. An AcqRel FetchSub is the equivalent
  fallback.
- **Release (weak).** A Release `FetchSub(1)` on Weak. The claim that sees the
  previous count 1 performs an Acquire load, then reclaims the block through
  its captured capability with `Allocation.FromRaw`.
- **Upgrade.** A compare-exchange loop: load Strong (Relaxed); 0 returns None;
  above `isize.Max` traps; otherwise `CompareExchangeWeak(n, n + 1)` with
  Acquire on success and Relaxed on failure, then `Some(Shared)` with the
  Weak's capability.
- **Get.** The payload view, reconstructed from the block pointer. No atomic.
- **Capability per claim.** Each claim stores the capability (two words), so
  every claim carries the backing relation on its provider (OWNER-FACTS-001
  Scope 4). A claim is three words; the builtin's is one. A one-word claim
  needs relation-only capability backing, which OWNER-FACTS-001 does not offer
  (an owner question).
- **Ownership.** A raw owner through its role. `Shared[File]` and `Weak[File]`
  are MustDrop and need `use`; `Shared[String]` releases without `use`, and a
  `use` of it is SEM164 (SR18). BF-G3's last-release exact-cleanup discharge
  follows M4 rule 5.
- **Crossing** (OWNER-FACTS-001 Scope 5; effects-capabilities.md). A claim is
  Send and Share exactly when T is Send and Share, never Sync, and its
  provider's backing relation must permit the crossing. Share needs T: Send
  too, because a claim observed from another context can Retain there and the
  last release may then run there. Inside a generic body,
  GENERIC-SEND-BOUND-001's `requires T: Send` proves the Send half. No bound
  can state Share yet, so generic code moves a `Shared[T]` across threads only
  when T's Share fact is otherwise known (an owner question).
- **Claim facts.** `BorrowSolve.collectSharedClaims` is re-keyed from
  `MirShared` and `MirSharedRetain` to the role-declared `Retain` and
  `Release`. A view from one claim therefore stays valid while another claim of
  the same block lives, as with the builtin. If a fact cannot be expressed
  through the role and RELATION-SOURCE-001's presentations, M7 stops and
  repairs that owner.

**Compiler work (deletes).**
- `BuiltinTypeIdentity.Shared` and `.Weak`; `SharedType`, `WeakType`,
  `BuiltinShared` and `BuiltinWeak`.
- `StorageBinding` arms `Get`, `Retain`, `Downgrade`, `Release` and `Upgrade`.
- `MirSharedGet`, `MirSharedRetain`, `MirSharedDowngrade`, `MirSharedRelease`,
  `MirWeakUpgrade` and `MirWeakRelease`, with their twins and loan rows.
- The terminators `MirCheckedRefCount`, `MirBoxCreate` and
  `MirSystemBoxAllocate` (their last users), and the kinds `MirShared` and
  `MirWeak`.
- `AbiPlan`'s `SharedControlBlocks` plan; `OwnershipObligations`'
  `SharedClaim`; the `LlvmCleanup` shared-release paths.
- The last cleanup-synthesis arm (`ReferenceCleanup`), and with it
  `DeclarationCompletion.completeCollectionCleanup`,
  `StorageBinding.collectionCleanupDemand` and
  `StorageBinding.collectionCleanup`.
- The `buk.builtin/Shared` and `buk.builtin/Weak` projection keys, and tests
  pinning the builtin.
- If no arm remains in `StorageBinding.fs`, the file and its `storage-binding`
  owner row are deleted.

**Migration** (script, check mode):
- `use` bindings of storage-only Shared and Weak claims become `let`, at each
  SEM164 site the compiler reports.
- `Shared.Create` failure sites follow M4's Box rules. Std.Runtime's
  `Shared[SemaphoreControl]`, `Shared[SignalControl]` and
  `Shared[ChannelControl[T]]` call sites get the explicit disposal arm their
  MustDrop payloads need, without behavior change: the payload's own cleanup
  still runs.

**Landable:** yes. No compiler container family remains. CallableBox is out of
scope (CORE-ERASURE-001).

## Out of scope

- `HashSeed.Fresh` and the hash maps, OrderedMap, Deque, PriorityQueue and
  BitSet; String's Eq, Ord, Hash, Key and OrderedKey; Debug for collections:
  STD-COLLECTIONS-001.
- The String and builder APIs, Std.IO's Reader/Writer rewrite and Utf8Writer:
  STD-TEXT-001 M1.
- IoError text, system messages and the complete mapping tables: STD-PLATFORM-002
  M1. Std.Sys Threads, Wait, Clock, NativeLock and System; the rest of
  Std.Thread: STD-SYSTEM-001. The 84 exported externs that remain after M1's
  ten imports: STD-SYSTEM-001 (41 of its 44 at `4972dbcc`) and STD-PLATFORM-002
  (43 of its 50).
- CallableBox (CORE-ERASURE-001); `@caller_location` (PANIC-LOCATION-001);
  ExclusivePartition for `Mut` (CORE-ITER-PARTITION-001).
- A spilling SmallList: arrays.md and collections.md forbid it ("never spills
  when full"; no "heap fallback").
- A Buk-native general-purpose allocator; Scratch, which stays compiler-owned.
- Fault injection into compiler-emitted calls (the process cells): the
  TEST-POINTS-001 seams, placed by STD-SYSTEM-001 M1.
- Std.Runtime internals, beyond call-site migration.

## Acceptance

1. [M1] Main's storage, `bukc test` storage and every builtin container
   allocate through Std's `System`. The compiler System provider, counter and
   leak trap are gone, and the stale search finds none.
2. [M1] System returns correctly aligned memory for alignments 1, 8, 16, 32,
   64 and 4096 and byte lengths 0, 1, 15, 16, 17 and 1 MiB on both targets.
   Resize keeps the common prefix within and across alignment classes, to and
   from zero bytes. Zero-byte requests return the aligned sentinel with no OS
   call. A request the heap cannot satisfy fails `Exhausted` and leaves any
   original block valid. `realloc` and `HeapReAlloc` never receive zero bytes.
3. [M1] A balanced program built with `leak-check` exits normally. A seeded leak
   exits 103 with the documented line. A production build of the same program
   contains no counting code. Every corpus `run` case and native suite passes
   under `leak-check`, with the outcomes recorded at P1.5.
4. [M1] A `@test` with `in storage` receives a counting capability. An
   unbalanced test fails with the imbalance message, and a test whose Panic is
   contained is checked after containment.
5. [M1] CountingAllocator reports exact Live and Requests, and FailingAllocator
   fails exactly the specified requests in both modes and never fails Reclaim.
   A counting wrapper of System lets a value cross to another thread exactly
   when System does.
6. [M1] Each M1 ABI symbol has exactly one declaration across all Std packages,
   its exact prototype, its error-channel line and its link input. The
   `abi-error-channel` rule rejects a seeded extern without a channel.
7. [M1] `Std.Sys.Entropy.Fill` fills spans of 0, 1, 255, 256 and 1 MiB bytes,
   and two fills differ. Chunking at the ULONG bound runs through the internal
   chunk parameter. Failure codes map through the tables, and every table
   entry maps as listed on its target.
8. [M1] IoErrorKind, NativeErrorCode and IoError are Copy, Eq and Debug, and
   IoErrorKind is Hash.
9. [M1] An executable whose Main takes storage without depending on Std.Memory
   is rejected with the located diagnostic. No source constructs `System`, and
   a forged `System` in another package does not authenticate.
10. [M1] `Allocator` and `AllocError` resolve without an import in every
    package.
11. [M2] `Uninit[T]` has T's size and alignment for scalars, aggregates and
    over-aligned types. `[Uninit[T].Create(); N]` is inline and N × size(T)
    bytes. Reading, writing or taking a pointer outside `unsafe` rejects, and
    an extern signature naming Uninit rejects.
12. [M2] `CopyFrom` and `CopyFromOverlapping` emit memcpy and memmove.
    Overlapping copies are correct in both directions, and zero counts access
    nothing.
13. [M2] RawStorage's Create, Capacity, Resize and reclaim behave as specified.
    A failed Resize leaves contents and capacity unchanged. Capacity 0 and a
    zero-sized T never allocate. StorageReclaim runs exactly once on normal
    exit, typed failure and Panic, and never touches slots. A view from
    `Std.Memory.Storage` is invalidated by Resize and by any Change, which the
    borrow checker rejects. Forged RawStorage values reject in HIR, MIR and
    projection.
14. [M2] OWNER-FACTS-001's acceptance 1 and 2: an owner with a
    `RawStorage[T]` or `[Uninit[T]; N]` field and a release requires `use` for a
    File-like payload, needs none for a String payload and frees every string,
    and frees its buffer for an i32 payload. Standalone carriers carry no
    obligation.
15. [M2] A user `Vector[T]` over RawStorage reproduces the builtin List's borrow
    diagnostics on the negative corpus (RELATION-SOURCE-001's acceptance on the
    real primitive) and works source-free through `.bki`.
16. [M3] Arena equals a model under random allocate, resize, reclaim and reset
    sequences. The model covers alignment, chunk doubling, the large-object
    path, in-place Resize and Reclaim of the last allocation, and Reset keeping
    the largest chunk. A first-chunk or next-chunk failure fails AllocError
    with the arena unchanged.
17. [M3] List, String and a nested Arena created `in: arena` work and are
    reclaimed through the arena. Reset, a move or the end of the arena while one
    of them, or a view into one, is live rejects at compile time. A parent
    Reset while a child arena lives rejects. An arena-backed owner cannot cross
    to another thread.
18. [M3] FixedStorage fails `Exhausted` when full, Reset restores the whole
    buffer, and the buffer cannot be used while the FixedStorage lives.
19. [M3] Pool's Add, Get, GetMut, Contains and Remove equal a model. Stale
    handles after reuse and foreign-pool handles yield None. A slot that
    reaches `RetiredGeneration` is never reused. GetDisjointMut rejects invalid
    and duplicate handles without publishing. Resource payloads are discharged
    exactly once on abandonment, Clear and Panic. The linked-list and graph
    examples of collections.md run.
20. [M3] FreshIdentity never returns zero and never repeats in a process, also
    from two threads. ProcessSeed is stable within a process, differs between
    two processes, and never blocks or fails; its fallback chain is present in
    the IR.
21. [M4] Box: Create returns the value in `Rejected` on allocation failure, and
    `try Box.Create(take v)` propagates AllocError for an obligation-free
    payload. Get, GetMut and IntoInner behave as before. Release discharges a
    resource payload exactly once, both through an explicit policy and through
    the exact-cleanup default (or its ruled replacement). `Box[i32]` and
    `Box[List[i32]]` need no `use` and reclaim fully.
22. [M4] OwnedArray: Create calls the initializer once per index in ascending
    order. A Panic in the initializer discharges the initialized prefix once
    and reclaims the backing. Set returns the replaced owner or
    `Rejected[T, BoundsError]`. `span.ToOwned(in:)` copies with one memcpy.
    IntoIter moves each element once and disposes the residual. Each case runs
    with MustDrop and with Copy elements.
23. [M4] Box and OwnedArray parity: corpus outcomes equal the baseline, the
    named loops keep the baseline O2 IR shape, allocation counts are equal, and
    source-free consumers use both through `.bki`.
24. [M5] List equals a model under random sequences of every member, with
    recorded seeds. Growth follows max(2·capacity, required) with minimums
    8/4/1, and Resize stays in place when the provider allows.
25. [M5] Every growing member is failure-atomic under FailingAllocator at every
    request index for n ≤ 64. Add and Insert return the value in Rejected;
    AddSpan and Reserve change nothing; AddAll leaves the list unchanged,
    discharges the items it added and disposes the residual source.
26. [M5] `try values.Add(take item);` propagates AllocError. Remove and
    SwapRemove at or past Count, Insert past Count and AddReserved without
    capacity panic with their reasons. Pop returns None on an empty list.
27. [M5] A counted MustDrop element type (`List[File]`-like) is discharged
    exactly once on Truncate, Clear, RemoveWhere, Drain, abandonment, Panic and
    residual IntoIter. `List[i32]` and `List[List[i32]]` need no `use` and
    reclaim fully.
28. [M5] AddSpan emits one memcpy. RemoveWhere keeps order and leaves every element
    owned once when its predicate panics. AsMutableSpan works on a field
    receiver. `list.Sort()` and the other forwarded algorithms need no
    `.AsSpan()`.
29. [M5] `for x in list` iterates shared views and `for x in take list`
    consumes. `Collect[List[T]]` from an exact source allocates once.
30. [M5] SortStable and SortStableBy equal a stable reference on random,
    sorted, reversed, sawtooth and few-unique inputs. Allocation failure moves
    nothing. A comparator that panics at any position (n ≤ 64) leaves each
    element exactly once. A comparator that is not a strict weak order yields a
    permutation with no out-of-bounds access. The buffer never exceeds ⌈n/2⌉
    slots, and none is allocated for n ≤ 20.
31. [M5] IntoOwnedArray moves elements without copying them, and the
    re-expressed FromList borrow cases keep their outcomes. String,
    StringBuilder, ByteBuilder and OwnedBytes behave as before.
32. [M5] Std.Thread's Scope produces the same ordered event list from the
    compiler-filled storage on both targets. No compiler code builds a List
    layout.
33. [M5] List parity: corpus outcomes equal the baseline, the named loops keep
    the baseline IR shape, and allocation counts are the policy's. They equal
    the builtin's where the first growth is at or above the minimum and are
    never more than the builtin's. Source-free use through `.bki`.
34. [M6] SmallList equals a model. Add on a full list returns the value in
    `Rejected[T, CapacityError]` and never allocates. MustDrop elements are
    discharged exactly once on Clear, abandonment, Panic and residual IntoIter.
    Its size is N × size(T) plus Count and the policy, rounded to alignment.
35. [M6] Fixed-array IntoIter moves each element exactly once. An early drop
    reclaims a storage-only residual, and abandoning a resource-bearing
    residual rejects at compile time.
36. [M6] SmallList and fixed-array parity holds. SmallListIterator, these
    families' cleanup-synthesis arms and the CapacityError and BoundsError
    authentication rows are gone.
37. [M7] Shared and Weak: Create returns the value in Rejected on allocation
    failure. Retain, Downgrade, Upgrade and Release keep exact counts, and
    Upgrade after the final strong Release returns None. The payload is
    discharged exactly once and the block reclaimed exactly once. Storage-only
    claims need no `use`; resource-bearing ones do.
38. [M7] Concurrent Retain, Release, Downgrade and Upgrade from two to eight
    native threads keep the counts exact on both targets.
39. [M7] Retain or Downgrade with a previous count above `isize.Max` traps.
40. [M7] A claim of a concrete payload is Send and Share exactly when the
    payload is Send and Share, and crosses to a native thread then. In a generic
    body, `requires T: Send` proves the Send half and an unbounded T is rejected
    at the spawn (SEM297). An arena-backed claim cannot cross.
41. [M7] The Shared borrow corpus keeps its outcomes.
42. [all] Each milestone's deleted routes are gone; the stale-reference search
    finds none; the primitive inventory and architecture ledgers match.
43. [all] Every export has a doc comment with a doc-tested example and UNIT
    coverage of its behavioral, negative and boundary cases. Std lint passes
    on the touched packages, and unsafe code appears only in the listed
    modules.
44. [all] Session imports stay below 85% of the limit. Compile time and suite
    time are recorded at each landing.
45. [M5] The must-pass regressions of plan §7.4 for List are corpus cases with
    their stated outcomes. Each is ported to this sprint's API, and the port
    keeps the defect's shape:
    - C6 (`c6-list-field-span.buk`): `Elem(arr, i)` returns
      `arr[i].L.AsSpan()` with `L: List[i32]`, the list built by
      `WithCapacity` and `AddReserved`; builds and runs, exit 42.
    - The C6 soundness twin (`c6-list-field-span-mutated.buk`): the same span
      kept live while `Push(change arr[0].L, k)` grows the list; SEM202.
    - n9 (`n9-list-token-for-take.buk`): a MutView token stored with
      `List.AddReserved` and consumed by `for x in take xs`, written with a
      span of a local that dies first; `GetMutChecked` becomes `GetMut`;
      SEM202. BORROW-CORE-001 owns n9 if the soundness integration's triage
      still reproduces it (ruling of 15 October; borrow plan §7); this sprint
      carries it as a must-pass regression either way.
46. [M6] The C8 must-pass regression (`c8-smalllist-set-call-result.buk`) is
    a corpus case ported to the new API with its shape kept: a fallible store
    of a call-result owner into a `SmallList[List[u8], 4]`,
    `try s.Add(Mk(7))` in a function failing `Rejected[List[u8], CapacityError]`
    (`SmallList.Set` and its `BoundsError` are deleted, plan §11), reaching
    both the stored and the rejected path; builds and runs, exit 42.

## Test plan

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT + COR | Kernel prelude names; a user provider backing a List; capability fields; forged capabilities (Acc 1, 10; P1.1–P1.2) | both |
| T2 | NAT + UNIT | `Std.Sys.Memory` per target: alignment classes, the over-aligned header word, Resize across classes (Acc 2) | both |
| T3 | UNIT + FI + STR | System: sentinel, zero-byte rules, exhaustion, no zero-byte realloc (IR check of the call sites) (Acc 2) | both |
| T4 | ISO | `Layout.Create` with a bad alignment panics with its reason (C1) | both |
| T5 | NAT + UNIT | Entropy fill sizes, chunking through the internal parameter, two fills differ (Acc 7) | both |
| T6 | UNIT | every `Std.Sys.Errors` table entry per target; unknown codes; the IoError types (Acc 7, 8) | both |
| T7 | HAR + COR | `leak-check`: a seeded leak exits 103 with the exact line (`expect-stderr`); a balanced program exits normally; no counting IR in a production build (Acc 3) | both |
| T8 | UNIT | the `@test` storage stage: balanced, unbalanced, contained Panic (Acc 4) | both |
| T9 | UNIT + FI | CountingAllocator counts and FailingAllocator modes; crossing parity of a counting wrapper (Acc 5) | both |
| T10 | LINT + HAR | the `abi-error-channel` rule; one declaration per M1 symbol (SEM372) (Acc 6) | Windows |
| T11 | COR fail | Main storage without Std.Memory; constructing or forging System (Acc 9) | both |
| T12 | DIF | the corpus `run` set and native suites under `leak-check` against the P1.5 record (Acc 3) | both |
| T13 | COR + UNIT | inline Uninit layout, repeat arrays, unsafe-only access, Uninit in an extern signature rejected (Acc 11) | both |
| T14 | UNIT + STR | `CopyFrom` and `CopyFromOverlapping`: IR intrinsics, overlap both ways, zero counts (Acc 12) | both |
| T15 | UNIT + FI + COR fail | RawStorage lifecycle, failed Resize, zero cases, exactly-once reclaim, view invalidation, hostile forgery (Acc 13) | both |
| T16 | COR | OWNER-FACTS-001 acceptance 1–2 on the real carriers (Acc 14) | both |
| T17 | COR fail + SF | a user `Vector[T]` over RawStorage: the List borrow diagnostics; `.bki`-only use (Acc 15) | both |
| T18 | PROP + FI | Arena against a model with recorded seeds; chunk failures (Acc 16) | both |
| T19 | COR + COR fail | arena-backed owners; Reset, move and end while live; nested arenas; crossing (Acc 17) | both |
| T20 | UNIT + COR fail | FixedStorage (Acc 18) | both |
| T21 | PROP + UNIT + DOC | Pool against a model; retirement through an internal hook; GetDisjointMut; payload discharge; the linked-list and graph examples (Acc 19) | both |
| T22 | UNIT + NAT + ISO + STR | FreshIdentity from two threads; ProcessSeed across two processes; the fallback chain in IR (Acc 20) | both |
| T23 | UNIT + FI + COR | Box matrix, MustDrop and Copy payloads, the exact-cleanup default, `try` propagation (Acc 21) | both |
| T24 | UNIT + FI + PROP | OwnedArray matrix, initializer Panic, `span.ToOwned`, IntoIter residuals (Acc 22) | both |
| T25 | DIF + STR + SF | Box and OwnedArray parity (Acc 23) | both |
| T26 | PROP | List against a model, every member, recorded seeds (Acc 24) | both |
| T27 | FI + EXH | failure atomicity at every request index, n ≤ 64. S3 sample; full sweep is a recorded qualification run (Acc 25) | both |
| T28 | COR + ISO | `try Add`; the panic reasons of Remove, SwapRemove, Insert and AddReserved; Pop (Acc 26) | both |
| T29 | UNIT | counted MustDrop discharge on every path; storage-only lists reclaim (Acc 27) | both |
| T30 | UNIT + STR + COR | AddSpan memcpy; RemoveWhere under a panicking predicate; field-receiver AsMutableSpan; forwarded Sort (Acc 28) | both |
| T31 | COR + STR | shared and consuming `for`; Collect allocates once (Acc 29) | both |
| T32 | DIF + PROP + FI | stable sort against a reference, five shapes, sizes 0 to 10^6 (S3 sample; full sweep is a recorded qualification run), panicking comparator at every position for n ≤ 64, inconsistent comparator, buffer bound (Acc 30) | both |
| T33 | COR + UNIT | IntoOwnedArray and the re-expressed FromList cases; the text owners (Acc 31) | both |
| T34 | NAT | Scope event lists from compiler-filled storage (Acc 32) | both |
| T35 | DIF + STR + SF | List and text-owner parity (Acc 33) | both |
| T36 | PROP + UNIT | SmallList against a model; capacity failure; discharge; size (Acc 34) | both |
| T37 | UNIT + COR fail | fixed-array IntoIter, storage-only and resource residuals (Acc 35) | both |
| T38 | DIF + STR | SmallList and fixed-array parity (Acc 36) | both |
| T39 | UNIT + COR | Shared and Weak counts, Upgrade after the final release, discharge and reclaim once, `use` rules (Acc 37) | both |
| T40 | NAT | two to eight threads of Retain, Release, Downgrade and Upgrade, recorded seeds. S3 sample; full sweep is a recorded qualification run (Acc 38) | both |
| T41 | ISO | Retain and Downgrade overflow trap, through an internal count hook (Acc 39) | both |
| T42 | COR + COR fail | crossing by T; generic `requires T: Send`; arena-backed claims (Acc 40) | both |
| T43 | DIF | the Shared borrow corpus (Acc 41) | both |
| T44 | MOD | the Shared/Weak count protocol and its mutations in async Sprint 1's explorer, when ASYNC-PROTOCOL-001 M2–M5 has landed; otherwise this row moves to STD-SYSTEM-001 M3 (Acc 38) | both |
| T45 | UNIT | the stale-reference search per milestone; inventory and architecture agreement (Acc 42) | Windows |
| T46 | DOC + LINT | doc examples of every export; Std lint; numeric policy; unsafe placement (Acc 43) | both |
| T47 | MEAS | the rows of Performance evidence; compile time, suite time and session imports (Acc 44) | Windows, Linux |
| T48 | COR | [M5] must-pass regressions C6 (run 42), C6 twin (SEM202) and n9 (SEM202), ported from `roadmap/assessments/era1-integration-001/std-rewrite-regressions/` (45) | both |
| T49 | COR | [M6] must-pass regression C8 ported to `SmallList.Add` (run 42) (46) | both |

Each new F# test file gets its `development/test-affinity.json` rule. Corpus
cases live under `tests/corpus/{run,fail,check,test}/std/memory/<topic>-*.buk`.

## Review surfaces

1. **Storage substrate, unsafe soundness and compiler deletion.** The capability
   adoption, Layout and Allocation use, inline Uninit, RawStorage and
   `Std.Memory.Storage`, the raw copies, the consumption of OWNER-FACTS-001's
   facts (carriers, releases, capability backing, roles), every unsafe block
   and its reason, the relation facts, and the deletion of each family by
   symbol with the identity and ledger delta. It checks spec alignment,
   strategic maintainability (one owner per mechanism at every boundary) and
   test adequacy within the surface.
2. **Allocators, the Sys base and process facilities.** ABI-base exactness
   (prototypes, error channels, link inputs, one declaration per symbol), the
   Std.Sys modules and the IoError types, System on both targets, startup and
   runner minting, the leak-check build, the test allocators, Arena (bump
   core, chunks, large objects, Reset, nesting, backing-relation
   invalidation), FixedStorage, Pool/Handle and the process cells. It checks
   spec alignment, strategic maintainability and test adequacy within the
   surface.
3. **Container semantics, migration and evidence.** Box, OwnedArray, List with
   the text owners and stable sort, SmallList, fixed-array IntoIter, Shared and
   Weak against the signature tables. It covers ownership, discharge exactly
   once, failure atomicity, Panic guards, relation and crossing parity with the
   deleted builtins, the prelude, internal consumers, the migration scripts,
   the DIF and STR gates, MEAS, the MustDrop and Copy matrices and the
   flagship. It checks spec alignment, strategic maintainability and test
   adequacy within the surface.

## Greenfield

**Adds.**
- Std.Kernel: `@prelude` on `Allocator` and `AllocError` (M1); inline `Uninit`
  (M2); `ProcessSeed` and `FreshIdentity` (M3); `ArrayIntoIter` (M6).
- Std.IO: IoErrorKind, NativeErrorCode, IoError (M1).
- `Buk.Std.Sys.Win32`, `Buk.Std.Sys.Posix` and `Buk.Std.Sys` with Memory,
  Entropy and Errors (M1).
- Std.Memory: System (M1); RawStorage and `Std.Memory.Storage` (M2); Arena,
  FixedStorage, Pool and Handle (M3); Box, OwnedArray and the Span ToOwned
  conformance (M4); List and `Std.Collections` (M5); SmallList (M6); Shared
  and Weak (M7).
- Std.Testing: CountingAllocator and FailingAllocator (M1).
- Compiler: the `leak-check` option; the `uninit` and `raw_storage`
  representations; the pointer bulk copies; `LlvmProcessCells.fs`.

**Deletes** (each milestone's list above, consolidated by mechanism):
- the compiler System provider, counter and leak trap (M1);
- the Uninit raw-pointer kind (M2);
- the unproduced Arena relation inputs and Foundation's Arena mark, rewind
  and child surface (M3);
- the Box, OwnedArray, List, SmallList, SmallListIterator, Shared and Weak
  builtins: identities, kinds, binder arms, operators, terminators, loan rows,
  `MirFacts` and borrow arms, layouts, LLVM, projection, cleanup synthesis,
  and the tests that pin them (M4–M7);
- `OwnedArray.FromList` (M4), `OwnedArray.StablePointer` (M4) and the
  `MirFixedArrayIntoIter` route (M6);
- the CapacityError and BoundsError authentication rows (M6);
- the ten duplicate Sys declarations (M1).

**`[unsafe] modules` after the sprint.**

| Package | Modules |
| --- | --- |
| Buk.Std.Kernel | adds the root module (ArrayIntoIter) |
| Buk.Std.Memory | `Std.Memory.Storage`, `Std.Memory`, `Std.Collections`, `Std.Collections`, `Std.Text` |
| Buk.Std.Sys, Buk.Std.Sys.Win32, Buk.Std.Sys.Posix | every module |
| Buk.Std.Thread | the root module (`IntoEvents` calls `List.FromParts`), until STD-SYSTEM-001 M4 |

**Stale references that must reach zero** (grep targets, per milestone):
- M1: `emitSystemAllocator`, `incrementSystemOutstanding`,
  `freeSystemBacking`, `systemAllocatorContext`, `usesSystemAllocator`,
  `storage_leaked`, the `SystemAllocator` layout plan, and any `extern unsafe
  func GetLastError` or `__errno_location` outside the ABI base.
- M2: `RawPointerType(Uninitialized`, `MirUninitCreate`, `HirUninitCreate`,
  `BoundUninitCreate`, `MirAssumeInit`, `buk.builtin/Uninit`.
- M3: `ArenaMark`, `ArenaRewind`, `MarkId`, `RewindInvalidationLoan`,
  `RewindRetentionLoan` (the remainder FN4 leaves; `RegionChildren` is already
  gone with FN4); `Arena.Mark`, `Rewind`, `Child` and `Allocator()` in the
  owners.
- M4: `BuiltinTypeIdentity.Box`, `BuiltinTypeIdentity.OwnedArray`, `BoxType`,
  `OwnedArrayType`, `MirBox`, `MirOwnedArray`, `MirBoxGet`, `MirBoxGetMut`,
  `MirBoxIntoInner`, `MirOwnedArrayAsPointer`, `MirOwnedArrayFromList`,
  `BoundOwnedArrayFromList`, `StablePointer`, `FromList`,
  `buk.builtin/Box`, `buk.builtin/OwnedArray`.
- M5: `BuiltinTypeIdentity.List`, `ListType`, `MirList`, `MirListCount` through
  `MirListAddReserved`, `MirListReserve`, `MirSystemListReserve`,
  `listCursor`, `listLiveElements`, `listLiveEnd`, `CursorIndex`,
  `DischargeWordIndex`, `buk.builtin/List`.
- M6: `BuiltinSmallList`, `SmallListType`, `SmallListIteratorType`,
  `MirSmallList`, `SmallListName`, `MirFixedArrayIntoIter`, `CapacityErrorType`,
  `BoundsErrorType`, `buk.builtin/SmallList`, `buk.builtin/SmallListIterator`.
- M7: `MirShared`, `MirWeak`, `MirCheckedRefCount`, `MirBoxCreate`,
  `MirSystemBoxAllocate`, `SharedControlBlocks`, `SharedClaim`,
  `completeCollectionCleanup`, `collectionCleanupDemand`,
  `buk.builtin/Shared`, `buk.builtin/Weak`.

## Identity and ledger delta

| Milestone | Identity, role or row | Change | Evidence |
| --- | --- | --- | --- |
| M1 | `Buk.Std.Memory/Std.Memory/type/System` | added in a new family `process-root-allocator`, irreducible: the root capability is minted outside source | T11 (lookalike, forged declaration, source construction) |
| M1 | Std.Testing `CountingAllocator`, `Create`, `Live` (role `leak-check`) | added; called only by leak-check startup | T7 |
| M1 | the compiler System provider (the `SystemAllocator` plan; no inventory row of its own) | deleted | T12 |
| M1 | grants | reissued for Std.Kernel, Std.Memory, Std.Testing, Std.Sys and the ABI base (`pwsh ./tools/buk.ps1 grants`) | — |
| M2 | `buk.builtin/Uninit` | replaced by `Buk.Std.Kernel/Std.Kernel/type/Uninit` (class `builtin-declared`, representation `uninit`) | T13 |
| M2 | `Buk.Std.Memory/Std.Memory/type/RawStorage` | added (`builtin-declared`, representation `raw_storage`; permanent substrate, SB13) | T15 hostile cases |
| M2 | the raw-pointer family (`ffi-types`) | verifier rules gain `CopyFrom` and `CopyFromOverlapping` | T14 |
| M3 | `buk.trusted/process-seed`, `buk.trusted/fresh-identity` | added in a new family `process-cells`, irreducible: process-wide state without statics (SR11) | T22 |
| M4 | `buk.builtin/Box`, `buk.builtin/OwnedArray` | deleted; the storage-types disposition closes (its removal slice was MIGRATE-HEAP-001) | T23–T25 |
| M5 | `buk.builtin/List` | deleted | T26–T35 |
| M5 | Std.Thread `ThreadScopeEvents` shape | authenticated (the compiler fills it) | T34 |
| M6 | `buk.builtin/SmallList`, `buk.builtin/SmallListIterator` | deleted | T36–T38 |
| M6 | `Buk.Std.Kernel/Std.Kernel/type/ArrayIntoIter` | added (authenticated; built by `[T; N].IntoIter`) | T37 |
| M6 | the `CapacityError` and `BoundsError` authentication rows | deleted; the declarations stay | T38 |
| M7 | `buk.builtin/Shared`, `buk.builtin/Weak` | deleted | T39–T43 |
| M7 | `shared-refcount` on Shared and Weak | granted | T42 |
| — | `Rejected` authentication | stays (REJECTED-PROPAGATION-001) | — |
| M1 | `lang.system-allocator-capture` | evidence re-pointed from `SC006B.*` (the compiler System) to T2, T3 and T12 | T2, T3, T12 |
| M1 | `lang.storage-reclaim-system-allocation` | `SC006C.llvm-balance` replaced by the leak-check evidence | T7, T12 |
| M1 | `std.testing` | evidence: test allocators, `@test` storage, leak-check | T7–T9 |
| M3 | `std.memory` | the Arena blocker is removed; implemented → validated | T15–T21 and the existing rows |
| M3 | `std.pool-handles` | designed-implement-later → implemented; the blocker narrows to ExclusivePartition `Mut` | T21 |
| M4–M7 | `std.memory` | evidence extended per family | T23–T43 |
| M7 | `lang.shared-weak` | evidence re-pointed to the Buk Shared tests; count overflow is a trap, not a Panic | T39–T43 |
| M3, M7 | `status/compiler-architecture.json` | owner `LlvmProcessCells` added (M3); the `storage-binding` row deleted or restated (M7) | the architecture test |

## Performance evidence

**STR gates** (deterministic; SR3). The O2 IR shape of each named loop equals
the baseline recorded on the builtin before the family's milestone (probe PB.n).
Shape is compared as the normalized opcode sequence of the loop blocks, with
value names, metadata and address constants ignored.

| Family | Named loops | Allocation counts |
| --- | --- | --- |
| System (M1) | allocate and reclaim through the capability: one indirect call each; no counting code in production builds | equal to the P1.5 record for every corpus run case |
| Arena (M3) | the bump fast path: align, compare, add, no call | chunks per the geometric policy |
| Box (M4) | `Get` deref: an address load and the field access, no call | one per Create |
| OwnedArray (M4) | an indexed sum over `AsSpan()`; an `Iter()` loop; `span.ToOwned` as one memcpy | one per Create |
| List (M5) | `Add` in steady state (compare, store, increment; growth out of line); an indexed loop; an `Iter()` loop; `AddSpan` as one memcpy after one reservation; an `IntoIter` loop | the policy's count: equal to the builtin's where the first growth is at or above the minimum, never more |
| Stable sort (M5) | — | one buffer of at most ⌈n/2⌉ slots; none for n ≤ 20 |
| SmallList (M6) | `Add` (compare with N, store); an `Iter()` loop | none |
| Fixed-array IntoIter (M6) | the consuming loop: load, increment, no call | none |
| Shared/Weak (M7) | `Retain` as one monotonic `atomicrmw add` and an overflow branch; `Release` as one release `atomicrmw sub` and a cold last-owner path with an acquire load; `Get` with no atomic | one per Create |

Owner sizes are asserted by layout tests (STR) and reported: RawStorage, List,
OwnedArray, Box, SmallList[u8, 16], Shared, Weak, Pool, Handle, Arena (sceptic
#43). A size change is a reported fact, not a gate.

**MEAS rows** (recorded against plan §10 and STD-HARNESS-001's pinned
baselines at O2 on both lanes; read by the owner, never gates):

| Row | Baseline |
| --- | --- |
| System: malloc/free pairs at 16, 64 and 4,096 bytes; over-aligned allocations | C `malloc` (glibc; UCRT) |
| Arena: small-object bursts; Arena against System | `bumpalo` |
| List: Add of u8, u64 and a 64-byte struct; AddSpan; indexed loop; IntoIter | Rust `Vec` |
| Stable sort: five input shapes at 10^3, 10^5 and 10^6 | Rust `slice::sort` (driftsort) |
| Shared/Weak: Retain and Release, one thread and two | Rust `Arc` |
| Box, OwnedArray, SmallList, Pool | the recorded builtin (no external baseline; Pool alone) |
| compile time (bsum warm, Std cold), suite time, session imports | the previous landing |

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass. The gate is mandatory at every
milestone landing of this sprint: owned storage moves from compiler intrinsics
into generic Buk code that every later package instantiates.

## Flagship use

- **M1.** bsum declares `Buk.Std.Memory` (its Main takes storage, SR8), and its
  native tests build with `leak-check`, so every bsum run checks its storage
  balance.
- **M3.** bsum's `Run` creates one run Arena
  (`Arena.WithCapacity(RowArenaBytes, in: storage)`) and passes it
  `in: arena` to `Summarize`, whose row table it backs. The arena's end
  reclaims the run in one step.
- **M5.** bsum's row table is the Buk List. `SummarizeStandardInputRow` and the
  file loop use `try rows.Add(take row)` (SR31's paved form) instead of relying
  on `AddReserved` under the pre-sized capacity.
- **M2, M4, M6, M7.** No flagship change, an exemption recorded at each landing
  (P3, SR1); M1, M3 and M5 carry the sprint's use. bsum names no raw storage, Box, OwnedArray, SmallList, Shared or Weak.
  These milestones replace representations under unchanged APIs, and bsum's
  leak-checked runs exercise System and List.

## Adoption list

**Creates** (each with the slice that removes it):
- The old Sys packages keep their other exported externs and import
  `GetLastError` and `__errno_location` from the base: STD-SYSTEM-001 M2
  (Threading, Scheduling, Sync.Mutex, Sync.RwLock, Time) and STD-PLATFORM-002
  M1 (Console, Environment, Files, Process, Arguments).
- `Std.Sys.Errors` tables hold only M1's entries; `AddressInfo` maps to Other:
  STD-PLATFORM-002 M1 (tables, NTSTATUS through `RtlNtStatusToDosError`) and M5
  (the resolver table).
- The derived Debug of the IoError types: STD-PLATFORM-002 M1 (its text form).
- `ThreadScopeEvents[E]`, the interim ThreadScopeOutcome representation:
  STD-SYSTEM-001 M4.
- `AppendText` and `AppendBytes` on the Buk List: STD-TEXT-001 M1.
- The heap and entropy calls without TEST-POINTS-001 seams: STD-SYSTEM-001 M1
  places them. M1 places them itself if TEST-POINTS-001 has landed.
- If default parameter values are unavailable at M3, `Arena.Create` and
  `Pool.Create` take `capacity: usize` without the default: M4 adds it
  (source-compatible).

**Removes:**
- the compiler leak trap as the implicit leak oracle (M1, replaced by
  `leak-check`);
- Std.IO.Buffered's zero-filled List plus `OwnedArray.FromList` buffer
  construction (M4);
- Std.Runtime's `OwnedArray.StablePointer` (M4);
- `Reserve(1)` plus `AddReserved` single inserts in the code M5 touches.

## Exit and stop conditions

- **Landable boundaries:** after every milestone, M1 to M7. M1 also has an
  inner boundary after its steps 1–3. Each boundary leaves one owner per
  mechanism; no builtin family ever coexists with its Buk replacement.
- **W4:** a milestone not clear after two final review rounds or twelve hours
  lands at the previous boundary, and the rest becomes the first milestone of
  a follow-up.
- **Stop rules:**
  - A failing entry probe stops its milestone before any production edit; the
    owning row is repaired or pulled forward.
  - A family whose STR gate fails (IR shape or allocation count) stops its
    deletion until the cause is understood. The builtin is never kept beside
    the Buk type. MEAS gaps are findings for the owner, never stops.
  - A relation or claim fact that cannot be written through
    RELATION-SOURCE-001's presentations or OWNER-FACTS-001's facts stops the
    milestone; that owner is repaired. Std never gets a compiler-only fact.
  - A leak-check imbalance or a discharge-count mismatch in any lane stops
    the milestone until it is fixed.
  - Session imports above 85% of the limit stop the sprint (SB15).
  - After two similar failures, the facts are traced and the hypothesis
    changes.
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- `language/generics-interfaces.md` (M7): Shared and Weak are MustDrop exactly
  when their payload carries an obligation (SR18), replacing "Shared[X] and
  Weak[X] are MustDrop ownership claims"; a regression shows `Shared[String]`
  needs no `use` and `Shared[File]` does.

- **Std owners:**
  - `std/memory-storage.md`: System as an opaque root; Arena without mark,
    rewind and child, and with backing-relation invalidation; RawStorage;
    Pool; conditional MustDrop for Box, Shared and Weak (SR18); the examples
    that write `in: System` use the forwarded storage.
  - `std/collections.md`: the List members (C8), `IntoOwnedArray`, SmallList's
    Remove and Pop, Pool's `Add`, MoveOnly SmallList.
  - `std/foundation-api.md`: AllocatorProvider and the capability, Layout,
    Allocation, Arena, List, Box, Shared, Weak, Uninit, the Out/OutPtr note,
    System.
  - `std/package-architecture.md`: the Sys base and `Buk.Std.Sys`, Std.IO's
    error types, Std.Memory's modules (`Storage`, `Sorting`), and the
    migration-table rows closed.
  - `std/testing.md`: the test allocators and the leak-check build.
- **Language owners:**
  - `language/memory-allocation.md`: Arena semantics; System minting.
  - `language/unsafe-ffi.md`: inline Uninit with no initialization invariant,
    the raw copies, and why Out and OutPtr stay.
  - `language/arrays.md`: SmallList's Remove, Pop, SwapRemove and MoveOnly
    status; the fixed-array IntoIter implementer.
  - `language/ownership.md`: the Shared/Weak paragraph (SR18) and the
    BF-G3 restatement, coordinated with OWNER-FACTS-001's edits.
  - `language/borrowing.md`: arena invalidation through backing relations.
  - `language/failure.md`: exit status 103 for leak-check builds.
- **Compiler:** `compiler/mir.md` (the deleted operators, terminators and
  kinds, and the operator-count delta); `compiler/abi-layout.md` (RawStorage,
  Uninit, startup minting, the leak-check option).
- **Status:** `status/compiler-primitives.json`,
  `status/compiler-architecture.json`, `status/stdlib-capabilities.json`
  (`std.memory`, `std.pool-handles`, `std.testing`),
  `status/language-capabilities.json` (`lang.system-allocator-capture`,
  `lang.storage-reclaim-system-allocation`, `lang.shared-weak`).
- **Development:** `development/test-affinity.json`; `tests/corpus/README.md`
  (the `leak-check` option and exit 103).
- **Roadmap:** the absorbed specs' header lines (by STD-REWRITE-OWNERS-001);
  `dogfood/bsum/PAIN-POINTS.md` where a landing closes an entry.
