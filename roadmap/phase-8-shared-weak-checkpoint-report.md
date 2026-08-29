# Phase 8 Shared/Weak checkpoint closure

The Phase 8 checkpoint through Shared/Weak is validated. HKT constructor
abstraction, sealed specialization, BORROW-FINISH-001, and explicit local
Shared/Weak ownership are settled; later Phase 8 slices are not activated.

## Delivered surface

HKT constructor parameters, constructor conformances, associated constructor
families, principal local inference, and sealed nominal specialization preserve
their exact identities through source-free projection and select one strict
most-specific conformance before MIR execution.

BORROW-FINISH-001 retains the single static borrow model and adds public
`Disjoint`, inferred and projected AccessSummary, edge/path-sensitive loans,
bounded index/range separation, discriminant strong updates, stable Box backing,
and raw-pointer provenance continuity. It adds no runtime borrow state.

`Shared[T]` and `Weak[T]` are compiler-known MustDrop claims. `Shared.Create`
captures the selected StorageDestination provider and context. Retain,
Downgrade, and Upgrade use checked atomic acquisition; final strong release
cleans the payload and releases the implicit weak claim; final weak release
frees the control block through the captured allocator. `Shared.Get` exposes
only an immutable View, and the finished borrow checker prevents final release
while that View is live.

The ABI owner publishes one exact control-block plan per payload. LLVM verifies
the plan, uses sequentially consistent acquisition/CAS, and lowers allocation to
Windows Heap APIs or the Linux libc `malloc`/`realloc`/`free` ABI. The compiler
service still admits native package build/run only for Windows x64.

## Adversarial review

Round 1 attacked ownership and aliasing. It found and fixed a missing move event
for final Shared release, then confirmed immutable-only access, explicit claim
consumption, double-release rejection, retained-sibling liveness, weak expiry,
and MustDrop payload cleanup.

Round 2 attacked MIR, cleanup edges, atomics, allocation, and layout. It made
all three refcount acquisitions checked Panic edges with armed cleanup, moved
control-block layout into the ABI plan, and added rejection for malformed,
missing, or duplicate plans.

Round 3 attacked projection, source-free consumers, platform branches, machine
truth, and Buk-source ergonomics. It added a source-free Shared-to-Weak chain and
a Linux-target libc LLVM check exercised in Docker. Rift dogfoods HKT,
specialization, finished borrowing, and Shared/Weak without forwarding catches,
relation ceremony, runtime borrow counters, implicit sharing, mutable Shared
access, or explicit cleanup where ordinary `use` suffices.

The review confirms Shared/Weak is still necessary after the borrow finish:
static loans govern temporary access, while Shared/Weak provides explicit
long-lived multiple ownership and weak cycle breaking.

## Evidence and nonclaims

Windows evidence includes native Shared/Weak lifecycle cases and native Rift.
Linux Docker evidence exercises platform-neutral semantics plus the Linux libc
LLVM allocation branch. Native Linux Rift is not claimed because the current
compiler service, Std.Sys surface, runtime identifier, and linker admission are
still Windows x64; a future Linux target must land as one complete vertical
lane.

Broader channels, synchronization, native threads, lock ordering, and
Send/Share/Sync/ThreadLocal cross-context admission remain designed and are not
started by this checkpoint. Type lambdas were not added because HKT dogfood did
not require them. No general meta, Smart FFI, open sums, generative domains,
globalization, SIMD, parallel iteration, or LTO/PGO work is included.
