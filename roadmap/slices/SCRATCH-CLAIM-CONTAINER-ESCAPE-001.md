# SCRATCH-CLAIM-CONTAINER-ESCAPE-001: shared claims stored into an outer list escape `scratch`

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow retention, memory safety) |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | a sound `scratch` region for claims stored into Change containers |
| Decisions | BA8 (enforced for allocation backing, ruling BP-R21); CB1 proposed (owner) |
| Profile | foundation |
| Status | implemented on `slice/scratch-claim-container-escape-001` (split out of BORROW-CORE-001 T2.12, rulings BP-R16, BP-R21, BP-R24); lands after Sprint 1 with its own Tier-C review and S3; [record](../assessments/scratch-claim-container-escape-001/README.md) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member EXITS of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.12). Claim C33 is contract-unsound because scratch storage escapes. [BORROW-BASELINE-001](BORROW-BASELINE-001.md) T1.4 records probes c1/c3 under the memory-error oracle; detection affects the runtime evidence, not the required fix. T2.12 unconditionally requires SEM351, including container-only shapes.

## Goal

A `Shared` claim backed by a `scratch` region never leaves the region inside a value stored
into a container that outlives it: such a program is rejected with SEM351, as the direct
escape is.

## Problem

The PERF-VERIFY-001 final review of CONFREF1 (FINAL-CONFREF r1, X1) found two programs that
the sprint base (`efbff990`) and the candidate both accept:

- probe c1 (below): `Iterator.Collect` into `in storage` over an iterator whose `Next` retains
  the claim of a scratch-backed `Shared`, returned out of the `scratch` block;
- probe c3: the same with a hand-written loop (`List[Resource].Create(0, discharge: policy)`,
  `items.Reserve(1)`, a `Step` that calls `items.AddReserved(take item)`), a scratch variant of
  `tests/corpus/run/memory-safety/g10b-loop-shared-claim-valid.buk`.

The direct escape (`fail/memory-safety/g10-scratch-claim-direct-escape`) and the escape
through a generic `Next` (FINAL-CONFREF probe p6) are SEM351. Suspected: the retention or
backing of a claim stored into a Change container is lost. Not proven at runtime: a native
run returned 42 without a crash, so a use-after-free is suspected, not demonstrated. It is
not caused by PERF-VERIFY-001.

```buk
module Main;
import Std.Kernel.{Discharge, Iterator};

struct State { Value: i32; }

@must_drop struct Resource
{
    State: Shared[State];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap]
    {
        self.State.Release();
        return;
    }
}

enum ResourcePolicy { Active }
conform ResourcePolicy to Discharge[Resource]
{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap]
    {
        value.Close();
        return;
    }
}

struct Resources
{
    Remaining: i32;
    State: Shared[State];
    @cleanup func Close(take self) [noalloc, no_panic, no_trap]
    {
        self.State.Release();
        return;
    }

    func Create(take state: Shared[State]): Resources
    {
        return Resources { Remaining: 2, State: take state };
    }

    func Next(change self): Option[Resource]
    {
        if self.Remaining <= 0 { return .None; }
        self.Remaining = self.Remaining - 1;
        return .Some(Resource { State: self.State.Retain() });
    }
}
conform Resources to Iterator;

func Run(using policy: ResourcePolicy, in storage: Allocator): List[Resource] fails AllocError
{
    scratch 256 as temp
    {
        use state = Shared[State].Create(State { Value: 40 }, in: temp) catch { _ => panic, };
        use source = Resources.Create(take state.Retain());
        use items = try source.Collect(in: storage);
        return take items;
    }
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourcePolicy.Active;
    use items = Run(policy: policy) catch { _ => trap, };
    return 42;
}
```

## Scope

- Owner: borrow retention for carried loans in containers (CARRIED-LOAN-CONTAINERS,
  `BorrowRecovery`), not conformance refinement.
- Trace the claim's backing loan from `Next`'s result through `AddReserved` into the outer
  list; fix the one owner; no special case for `Collect`.
- Regressions: c1 and c3 as corpus fail cases (SEM351) with borrow-matrix mirrors, and a
  valid neighbour that keeps the claim inside the region.

## Outcome

The owner is BA8's callee-escape rule, which did not count allocation backing as a dependency:
c3's `Step` and Std.Kernel's `CollectStep` (c1) moved a claim carrying one Change input's scratch
backing into another Change input. The fix, the four flipped `-valid`/run cases (now SEM351
regressions with unsafe twins and CB1 census residuals), the located diagnostics for dependency
generics, the kept Collect failure-path coverage and control (iii) are in the
[record](../assessments/scratch-claim-container-escape-001/README.md). The Std rewrite carries c1,
c3 and their neighbours as must-pass regressions.
