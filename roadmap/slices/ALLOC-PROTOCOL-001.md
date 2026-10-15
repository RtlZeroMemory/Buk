# ALLOC-PROTOCOL-001: allocators are implementable Kernel protocols

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (allocator ABI, capability representation, authenticated identities) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; DECL-VIEWS-001 (`@builtin_representation`); RAWCELL-001 (provider state behind a Look `self`, and the by-address passing its counting test provider needs); readiness phase of the [Std rewrite plan](../stdlib-rewrite-plan.md) (plan §4) |
| Unblocks | STD-MEMORY-001 M1 (System, Arena, FixedStorage, Pool and the test allocators as Std conformances); OWNER-FACTS-001 (capability construction from a provider) |
| Decisions | SR9 (settles this slice's design and RAWSTORAGE-001's gate); SR12; SB11 phase 1, SB12, SB13 (amended by SR9); P5 |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (readiness slice of the Std rewrite plan; design settled by SR9, ratified by the owner on 15 October 2026) |

## Goal

Any ordinary Buk type can be an allocator. Kernel declares the implementable
protocol `AllocatorProvider`; `Allocator` stays the capability type that
signatures name (`in storage: Allocator`), so no call site changes:

```buk
export interface AllocatorProvider
{
    func Allocate(self, layout: Layout): Allocation fails AllocError;
    func Resize(self, change allocation: Allocation, layout: Layout) fails AllocError;
    func Reclaim(self, take allocation: Allocation);
}
```

The compiler builds an `Allocator` capability from any conformance through
generated C-ABI adapter thunks, so the runtime, thread and scratch consumers
keep their ABI.

## Why now

System, Arena, FixedStorage, Pool and the test allocators must be Std
conformances (SB11), not compiler families. Today:
- `Allocator` is a method-less builtin interface (`InterfaceBinding.fs`) and the
  capability is a builtin 16-byte type (`AbiPlan.fs`, `LlvmTypes.fs`);
- the provider table is C-shaped: it authenticates the provider and context
  words and `ProviderWord`, and its entries are `Allocate(ctx, bytes, align) →
  ptr`, `Resize → ptr` and `Reclaim → i1` (`LlvmStorage.fs`);
- the only providers are System and Scratch;
- `AllocError` is a builtin i32 (`Builtins.fs`).

A Buk protocol returning `Allocation` and failing `AllocError` does not fit that
table, and a bare interface cannot be a parameter type
(`language/generics-interfaces.md`). The verifiers found that the first plan
claimed both "the ABI is kept" and "built from any conformance". SR9 resolves
it with adapter thunks.

## Design (SR9)

1. **Names.** `AllocatorProvider` is the protocol. `Allocator` is the
   capability: an authenticated Kernel declaration with
   `@builtin_representation(allocator)`. Signatures keep `in storage:
   Allocator`; `in: value` accepts any `AllocatorProvider` conformance or an
   existing capability.
2. **Capability construction.** For each conformance used as a capability, the
   compiler generates C-ABI adapter thunks and one provider table. The table is
   extended: Allocate and Resize report usable bytes through an out-parameter
   and return an error code; Reclaim cannot fail. A Panic or Trap cannot cross
   a thunk: `Allocate`, `Resize` and `Reclaim` are declared `no_panic`/`no_trap`
   in the interface, and the conformance is checked against that. `Reclaim`
   also runs inside StorageReclaim and OWNER-FACTS-001's release, whose contract
   is no_panic and no_trap.
3. **Unforgeability.** The capability's data word and table are minted only by
   capability construction (and by startup and `bukc test` for System, SR12).
   HIR, MIR and projection verifiers reject a forged capability.
4. **Kernel types.**
   - `AllocError` is `enum: i32 { Exhausted, TooLarge }`, so every `fails
     AllocError` layout is unchanged.
   - `Layout` has `Of[T]()`, a checked `ArrayOf[T](count): Layout fails
     AllocError` (`TooLarge` on overflow) and `Create(bytes, alignment)`, which
     panics on an alignment that is not a power of two (a caller bug).
   - `Allocation` is a MoveOnly owner of an address, its layout and its usable
     byte count. Its drop rule is design gate G1 below.
5. **Provider state.** `Allocate`, `Resize` and `Reclaim` take a Look `self`.
   A provider mutates its state only through RawCell (RAWCELL-001) or atomics,
   never by writing through `self`.
6. **Scratch** stays compiler-owned (SB13).

Inline `Uninit`, `RawStorage` and the provider families themselves are
STD-MEMORY-001 M1–M3.

**Design gate.**

| # | Choice | Options | Recommended default |
| --- | --- | --- | --- |
| G1 | Dropping an `Allocation` without `Reclaim` | (a) linear: `@must_drop` with no cleanup, so every path must reach `Reclaim` and a drop is rejected; (b) a `@cleanup` that reclaims through a stored capability | (a). An Allocation does not know which provider produced it without storing the capability, and a silent reclaim through a stored capability would hide a leak path behind cleanup. (b) is recorded as the alternative. |

**One candidate with OWNER-FACTS-001** (coordinator ruling BP-R70). This slice
and OWNER-FACTS-001 land as one candidate inside the readiness bundle (c). No
state of origin/main may admit user allocator providers without the provider
backing loan and the `ShareRequired` crossing demand that OWNER-FACTS-001
Scope 4 adds: without them a List built from a local provider could outlive it,
and a List whose provider is not Share could cross into a thread and allocate
concurrently.

## Scope

1. The Kernel declarations above, authenticated by canonical identity; the
   capability type through `@builtin_representation(allocator)`.
2. Capability construction (thunk and table generation) in Codegen and the LLVM
   backend: `AbiPlan.fs`, `LlvmStorage.fs` (the table, its authentication and
   the call paths), `LlvmTypes.fs`.
3. The existing consumers keep their ABI through the extended table:
   `LlvmRuntimePrograms.fs`, `LlvmConcurrency.fs`, `RuntimePlan.fs` and the
   `Main` startup handoff (`LlvmStartup.fs`). Each call site that reads a
   pointer result reads the error code and usable bytes instead.
4. Reclassify `buk.builtin/Allocator` and `buk.builtin/AllocError` (SB13) with
   their evidence; `buk.protocol/Allocator` is replaced by the Kernel protocol
   identity.
5. Migrate every first-party mention of the builtin identities.

## Out of scope

- System, Arena, FixedStorage, Pool and the test allocators (STD-MEMORY-001
  M1–M3).
- RawStorage and inline Uninit (STD-MEMORY-001 M2).
- Scratch.
- Erased dispatch of the protocol (the capability is the erased form).

## Acceptance

1. A user type in an ordinary package conforms to `AllocatorProvider`, is
   passed as `in: provider`, and a List allocated from it grows, is reclaimed,
   and reports the user type's `AllocError` cases.
2. Usable bytes reported by a provider reach the caller; `TooLarge` and
   `Exhausted` both propagate.
3. A conformance whose `Allocate`, `Resize` or `Reclaim` may panic or trap is
   rejected with a located diagnostic.
4. A capability cannot be forged in HIR, MIR or projection (hostile cases),
   and a source-free consumer builds the same capability from an imported
   conformance.
5. Existing System-backed programs, threads, runtime programs and Scratch
   behave identically; their call sites use the extended table.
6. `AllocError`'s layout is unchanged: an FFI-facing `fails AllocError` keeps
   its ABI.
7. Combined with OWNER-FACTS-001 (one candidate): a List backed by a user
   provider that escapes the provider's scope is rejected (COR fail case), and
   a List whose provider is not Share crossing into a thread is rejected (COR
   fail case).
8. Gate G1's chosen rule holds: under (a), dropping an `Allocation` without
   `Reclaim` is rejected (COR fail case).

## Tests

- UNIT and COR run cases with a counting user provider (its counter is an
  atomic or a RawCell).
- COR fail cases for a panicking provider and for a bare `AllocatorProvider`
  parameter.
- SF cases for capability construction from an imported conformance; hostile
  projection cases.
- STR: an allocation through a user provider costs one indirect call, as
  System's does today.

## Std use

STD-MEMORY-001 M1 makes System, the test allocators, Arena, FixedStorage and
Pool conformances.

## Adoption list

None.

## Documents and ledgers to update

`language/memory-allocation.md` (the capability spelling), `std/memory-storage.md`,
`std/foundation-api.md`, `status/compiler-primitives.json`,
`status/stdlib-capabilities.json`.

## Flagship use

None directly; the flagship uses Arena from STD-MEMORY-001 M3.
