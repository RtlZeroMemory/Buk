# HASH-001: 64-bit hashing in Buk

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | C (replaces a compiler-known semantic support type) |
| Depends on | SCALAR-001 (landed; `u64`), DERIVE-001 (`Hash` derive should target the new protocol); CAPSULE-PRIVATE-DISPATCH-001 and IMPORT-ONCE-001 (landed) (capacity rule, SB15) (cross-lane, see the roadmap table) |
| Unblocks | HASHMAP-001 |
| Decisions | P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Replace the opaque 32-bit `HashState` policy with a 64-bit hasher protocol whose
default implementation is ordinary Buk code.

## Scope

- `interface Hasher { func Write(change self, bytes: Span[u8]); func WriteU64(change self, value: u64); func Finish(self): u64; }`
  (adjust to the Std standard).
- `Hash` becomes `func Hash[H](self, change hasher: H) requires H: Hasher`, or the
  gate's chosen shape. Keep `Hash requires Self: Eq`.
- A default hasher in Buk (SipHash-1-3 with a per-process random seed obtained
  from the platform, or a documented deterministic seed for reproducible builds).
  Decide in the gate and state HashDoS posture.
- Remove the compiler-known `HashState.Seed`/`Mix` identities
  (`semantic-support-types`). Enum intrinsic Hash (S15) is re-expressed against
  the new protocol.
- Update derived `Hash` (DERIVE-001) and all Kernel conformances, including
  the Box/List `Hash` conformances of D17 (declared in Std.Kernel by its
  placement amendment); their hash numbers carry no stability promise.
- Add `Hash` conformances for every ordinary integer (i8 through u64, isize,
  usize), `bool` and `Rune`. None exists today; SCALAR-001 deferred them here
  (decision SC8) so they target the new protocol directly.

## Acceptance

- Equal values hash equally across all admitted types.
- Hashing is stable within a process.
- The seed policy is documented and tested.
- Performance of hashing a 1 KiB buffer is measured.

## Tests

Native tests; a corpus run case; S15 enum hash tests migrated.

## Documents and ledgers to update

`language/types.md` (Hash section), `std/collections.md`,
`status/compiler-primitives.json`, `status/stdlib-capabilities.json`.
