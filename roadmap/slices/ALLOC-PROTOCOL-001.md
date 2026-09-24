# ALLOC-PROTOCOL-001: the Allocator is an implementable Kernel protocol

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (allocator ABI, capability representation, authenticated identities) |
| Depends on | DECL-CONTAINERS-001 (lane order) |
| Unblocks | ARENA-001, SYSTEM-ALLOC-001, Pool/fixed allocators |
| Decisions | SB12, SB11, SB13, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`Allocator` is a protocol declared in Std.Kernel that ordinary Buk types
implement:

```buk
export interface Allocator
{
    func Allocate(self, layout: Layout): Allocation fails AllocError;
    func Resize(self, change allocation: Allocation, layout: Layout) fails AllocError;
    func Reclaim(self, take allocation: Allocation);
}
```

The compiler builds the two-word allocator capability (data pointer and witness
table) from any conformance's witness table. The provider ABI is unchanged.
`AllocError` moves to Kernel as an authenticated Std type. Scratch stays
compiler-owned.

## Why now

Arena, Pool and System must be ordinary Std conformances (SB11 phase 3), not
compiler families. Today `buk.builtin/Allocator` and `buk.builtin/AllocError`
are compiler identities, so no Std type can be an allocator.

## Scope

- Kernel declarations of `Layout`, `Allocation`, `AllocError` and `Allocator`,
  authenticated by canonical identity; `buk.protocol/Allocator` keeps its
  protocol identity and ABI (SB13 permanent substrate).
- Capability construction from any conformance's witness table, and the
  verifier rules that keep the capability unforgeable.
- `AllocError` becomes an authenticated Std type in the semantic-support
  family, and the Kernel declaration of `Allocator` replaces the builtin type
  identity; reclassify `buk.builtin/Allocator` and `buk.builtin/AllocError`
  (SB13) with their evidence. The protocol identity `buk.protocol/Allocator`
  and the capability ABI stay (permanent substrate).
- Migrate every first-party mention of the builtin identities.

## Out of scope

Arena (ARENA-001); System's move to Std (SYSTEM-ALLOC-001); Scratch.

## Acceptance

- A user type in an ordinary package implements `Allocator`, is passed as
  `in: storage`, and a List allocated from it grows, is reclaimed and reports
  `AllocError` from the user type's failure.
- The capability built from a user conformance cannot be forged in HIR, MIR or
  projection (hostile cases).
- Existing System-backed programs behave identically and keep their ABI.

## Tests

Native tests with a counting user allocator; hostile verifier and projection
cases; corpus run cases.

## Std use

Std.Memory's storage policies become conformances of the Kernel protocol.

## Adoption list

None yet.

## Documents and ledgers to update

`std/memory-storage.md`, `std/foundation-api.md`, `language/memory-allocation.md`,
`status/compiler-primitives.json`, `status/stdlib-capabilities.json`.

## Flagship use

None directly; the flagship uses Arena through ARENA-001.
