# SMART-FFI-001: treaty-driven safe wrappers through ordinary Meta

| Field | Value |
| --- | --- |
| Lane | M |
| Era / milestone | Era 4 / M5 |
| Minimum review tier | C |
| Depends on | META-BUILD-001; FFI-SYMBOL-LINK-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 4; prerequisite-gated |

## Goal and scope

Complete the existing Clang semantic Raw import and versioned treaty/evidence consumer
through declared build inputs. Generate safe wrappers as ordinary Code using exact FFI
semantic handles. Keep compiler privilege limited to existing
import/ABI/link/admission owners; library wrapper policy must be reproducible by
users. Reject missing or contradictory ownership, invalidator, callback/quiescence or
failure facts rather than guessing.

## Canonical owners

- [compiler/ffi-bindgen.md](../../compiler/ffi-bindgen.md)
- [language/unsafe-ffi.md](../../language/unsafe-ffi.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Use a native C fixture for ownership on success and each failure, initialized outputs,
borrowed-return invalidation, cleanup pairing, synchronous and retained callbacks,
Panic containment and exact target ABI. Inspect generated wrappers and compare a
handwritten wrapper oracle. Missing/stale/contradictory treaty selectors and
unauthorized module grants reject. A changed symbol/ABI/evidence or native dependency
invalidates exact consumers; unobserved header changes cut off. Source-free packaged
native closure and ordinary borrow/projection checks must agree.

## Replacement and non-goals

No regex C parser, wrapper-only intrinsic, second frontend or invented unsafe grant.

## Validation and completion

Before coding, map the acceptance above to behavioral, negative, boundary,
ownership/cleanup and source-free cases using the canonical owners. Freeze performance
workloads/budgets before collecting candidate samples; retain raw input/configuration
hashes and output measurements. Compile-only results never prove runtime, cleanup or
zero-cost claims. A blocked prerequisite is repaired at its owner or recorded
explicitly; do not add a shim or reduce a contract.

Use one slice worktree and the harness. Focused checks precede three independent
tier-C reviews on language/behavior, compiler/trust and consumers/evidence. Fix and
recheck confirmed findings, validate `stdlib-core`, then land with the matching
receipt. Update only evidenced capability states and architecture ownership; remaining
milestone scope stays designed. No path remains permanently duplicated after its
replacement is admitted. This spec authorizes no interruption of an active slice; the
roadmap owns dispatch.
