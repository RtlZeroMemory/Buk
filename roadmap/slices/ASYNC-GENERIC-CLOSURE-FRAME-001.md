# ASYNC-GENERIC-CLOSURE-FRAME-001: a closure type in a generic payload held across an await

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (async frames, MIR verification) |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | generic async code that keeps a closure-typed payload across an await |
| Decisions | none yet |
| Profile | foundation |
| Status | implemented (fixed in MirAsync.primitive) on the TOTAL-MIR member branch of [BORROW-CORE-001](BORROW-CORE-001.md); lands with that sprint ([member matrix](../assessments/borrow-core-001/members/total-mir.md)) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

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

### Second reproduction (PERF-IDENTITY-001, MIRID review r1 F2)

Two closures in a generic Suspending function, one of them created between the two awaits,
stop Production at the same codegen check, `internal compiler error: CGN004 verified frame
closure site names no closure` (`RuntimePlan.fs`), at `68061041` and on the PERF-IDENTITY-001
integration branch: the defect predates that sprint's function-local numbering. No closure-typed
generic payload is involved, so the broken fact is the frame closure site of a closure created
after a suspension in an instantiated template, not only the substituted payload type. The
program is valid; the intended result is exit 28:

```buk
// corpus: run
// deps: Std.Kernel, Std.Runtime
// expect-exit: 28
// PERF-IDENTITY-001 T4.5: locals are numbered per function, so the outer and inner Suspending
// functions, the closures and the defer thunk share local numbers; a frame, capture or cleanup
// table keyed by the local alone would mix them across the two awaits.
module Main;
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost};
type Work = func(): i32;
func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; }
func Step[C](runtime: Runtime[C], weight: i32): i32
{
    var total = weight + 3;
    let first: Work = [copy weight] || weight + 1;
    defer { total = 0; }
    await runtime.Yield();
    let second: Work = [copy weight] || weight * 2;
    await runtime.Yield();
    return first() + second() + total;
}
func Outer[C](runtime: Runtime[C], weight: i32): i32
{
    let doubled = weight + weight;
    let half = await Step(runtime, doubled - weight);
    return half;
}
export func Main(in storage: Allocator): i32
{
    return RuntimeHost.Run(Config(), |runtime| await Outer(runtime, 6), in: storage) catch { _ => 0, };
}
```

## Second repro (PERF-IDENTITY-001)

PERF-IDENTITY-001 member MIRID (review r1 F2 collision runs) found a second shape, at `68061041`
and on the integration branch: two closures in a generic Suspending function, the second created
between two awaits, stop at `CGN004 verified frame closure site names no closure`
(`RuntimePlan.fs` ~1139), an infrastructure failure of a valid program (expected exit 28):

```buk
module Main;
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost};
type Work = func(): i32;
func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; }
func Step[C](runtime: Runtime[C], weight: i32): i32
{
    var total = weight + 3;
    let first: Work = [copy weight] || weight + 1;
    defer { total = 0; }
    await runtime.Yield();
    let second: Work = [copy weight] || weight * 2;
    await runtime.Yield();
    return first() + second() + total;
}
func Outer[C](runtime: Runtime[C], weight: i32): i32
{
    let doubled = weight + weight;
    let half = await Step(runtime, doubled - weight);
    return half;
}
export func Main(in storage: Allocator): i32
{
    return RuntimeHost.Run(Config(), |runtime| await Outer(runtime, 6), in: storage) catch { _ => 0, };
}
```

Both repros hold closures across an await in a generic Suspending function; the slice traces
whether they share one owner (the frame closure-site fact) before fixing either.

## Scope

- Reproduce with a corpus case (the probe shape), then trace the frame fact the
  specialization writes and the one `MIR051` checks; fix their one owner (no special case
  for closures).
- Decide whether the program is valid (a closure held by value across an await under the
  execution rules); if it is not, the rejection is a located user diagnostic at the
  template or the application, per BA12.
- Regression in `tests/corpus/` and the borrow-matrix mirror.
