# ASYNC-GENERIC-CLOSURE-FRAME-001: a closure type in a generic payload held across an await

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (async frames, MIR verification) |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | generic async code that keeps a closure-typed payload across an await |
| Decisions | none yet |
| Profile | foundation |
| Status | queued (bug stub) |

## Goal

A generic function that holds `Box1[T]` across an await, applied with `T` set to a closure
type, either compiles or is rejected with a user diagnostic; it never fails a verifier.

## Problem

The PERF-VERIFY-001 early review of AWAIT (probe s16, "closure in generic box
application") found an internal verifier failure, `MIR051`, at Primitive: a template
`Keep[C, T]` holds a `Box1[T]` across an await and is applied with `T` a closure type. The
failure exists at the sprint base (`efbff990`) and on the candidate, so PERF-VERIFY-001 did
not cause it (ruling R63, F7). The frame-layout or crossing classification of the
substituted closure type disagrees with what Primitive's verifier expects.

Outcome on the PERF-VERIFY-001 candidate (FINAL-FACTS F2): Paranoid stops at Primitive's
verifier (`internal compiler error: MIR051 ...`, exit 5). Production skips that verifier (VC1)
and codegen's runtime plan finds the same broken fact: `internal compiler error: CGN004
verified frame closure site names no closure`, exit 5 (before the fix it threw
`InvalidOperationException`, reported as `CMP001`, exit 2). The test
`ModeParityTests."a closure in a generic payload across an await is an internal compiler error
in both policies"` pins both outcomes; this slice replaces it with a corpus case.

## Scope

- Reproduce with a corpus case (the probe shape), then trace the frame fact the
  specialization writes and the one `MIR051` checks; fix their one owner (no special case
  for closures).
- Decide whether the program is valid (a closure held by value across an await under the
  execution rules); if it is not, the rejection is a located user diagnostic at the
  template or the application, per BA12.
- Regression in `tests/corpus/` and the borrow-matrix mirror.
