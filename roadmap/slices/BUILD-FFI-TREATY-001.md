# BUILD-FFI-TREATY-001: builds never authenticate a native dependency's FFI treaty

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (trust boundary) |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | a sound FFI treaty contract on the build route |
| Decisions | none yet; **owner item** if it is a trust gap |
| Profile | foundation |
| Status | queued (bug stub; possible trust gap, reported to the owner as a priority) |

## Goal

A package whose native dependency declares an invalid FFI treaty is refused on every route, or
the slice proves that authority grants or admission already authenticate treaties on the build
route and records where.

## Problem

Found by PERF-IDENTITY-001 member DRIVER (ruling R51). `TreatyVerifier.authenticateModule` runs
only on the session route (facts, explain); no build path reads a `NativeTreaty` resource, so a
package whose native dependency declares an invalid treaty builds and links while facts and
explain fail. PERF-IDENTITY-001 kept the behavior as an explicit driver role input (identical
outputs).

## Scope

1. First establish whether authority grants or `.bki` admission authenticate the treaty
   elsewhere on the build route. If they do, record the owner, add a hostile build test and close.
2. If they do not, it is a trust gap (like PERF-VERIFY-001's SCRATCH-CLAIM-CONTAINER-ESCAPE-001):
   report it to the owner as a priority, then authenticate the treaty in the one driver
   (a single-site change since T4.7 item 6), with a hostile build case refused and a valid one
   built.
