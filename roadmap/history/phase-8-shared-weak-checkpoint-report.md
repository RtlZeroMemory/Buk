# Phase 8 Shared/Weak checkpoint closure

This report records a previously published checkpoint, not current validation.
HKT constructor abstraction and sealed specialization remain validated.
Subsequent audit found BORROW-FINISH-001 incomplete; Shared/Weak is implemented
but validation-blocked on that gate, and broader concurrency is now
implementation-active.

## Delivered surface

HKT constructor parameters, constructor conformances, associated constructor
families, principal local inference, and sealed nominal specialization preserve
their exact identities through source-free projection and select one strict
most-specific conformance before MIR execution.

The delivered BORROW-FINISH subset retains the single static borrow model and
adds public `Disjoint`, inferred/projected AccessSummary, and hostile contract
checks. Edge-conditioned origin state, dynamic bounded index/range partitions,
discriminant partial-place strong updates, stable internal backing, and static
raw-pointer provenance continuity remain unfinished. No runtime borrow state is
introduced.

`Shared[T]` and `Weak[T]` are compiler-known MustDrop claims. `Shared.Create`
captures the selected StorageDestination provider and context. Retain,
Downgrade, and Upgrade use checked atomic acquisition; final strong release
cleans the payload and releases the implicit weak claim; final weak release
frees the control block through the captured allocator. `Shared.Get` exposes
only an immutable View, and the implemented loan checks prevent final release
while that View is live in the admitted cases.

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
specialization, the delivered borrow subset, and Shared/Weak without forwarding catches,
relation ceremony, runtime borrow counters, implicit sharing, mutable Shared
access, or explicit cleanup where ordinary `use` suffices.

The review confirms Shared/Weak remains necessary alongside the borrow finish:
static loans govern temporary access, while Shared/Weak provides explicit
long-lived multiple ownership and weak cycle breaking.

## Evidence and nonclaims

Windows evidence includes native Shared/Weak lifecycle cases and native Rift.
The checkpoint's Linux Docker evidence exercised platform-neutral semantics
plus the Linux libc LLVM allocation branch, but did not prove the omitted
BORROW-FINISH acceptance classes. At the ADV-CONC-003 starting checkpoint the
Linux Docker compiler build is green, while the test lane is 584/608; the remaining 24
portability, ABI, and Windows-assumption failures are nonterminal evidence and
do not validate the Linux product lane or native Linux Rift.

Broader channels, synchronization, native threads, lock ordering, and
Send/Share/Sync/ThreadLocal cross-context admission are implementation-active
and blocked on the canonical Thread semantics and unfinished prerequisites.
Type lambdas were not added because HKT dogfood did
not require them. No general meta, Smart FFI, open sums, generative domains,
globalization, SIMD, parallel iteration, or LTO/PGO work is included.
