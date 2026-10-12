# BUILD-SYNTAX-CAPACITY-001: builds never check the package-wide syntax-characters capacity

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (capacity, build outcomes) |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | one capacity contract on every route |
| Decisions | none yet (an outcome change; an owner row if programs the base built are refused) |
| Profile | foundation |
| Status | queued (bug stub) |

## Goal

The package-wide `syntax-characters` capacity bounds every route that parses a package, not only
the session route: a build of a package over the limit reports the same capacity outcome the
session route reports.

## Problem

Found by PERF-IDENTITY-001 member DRIVER (ruling R51). `CompilerSession.Parse` checks the
package-wide `syntax-characters` capacity; builds check only the per-file source-byte limit, so a
package the session route refuses for its total size builds. PERF-IDENTITY-001 kept both
behaviors as explicit inputs of the one driver (identical outputs, plan §5); fixing it changes a
build outcome, so it is its own slice.

## Scope

- Decide the one limit and its owner in the driver (a single-site change since T4.7 item 6).
- A case just over the limit refused identically on the build, host and session routes; just
  under, accepted on all three.
- List every program whose outcome changes (expected: none in the corpus).
