# GENERIC-EFFECT-001: instantiation-aware effect facts

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; IFACE-GENERIC-DEFAULT-001 (lane order only) |
| Unblocks | STD-CORE-001 M4 (`noalloc` through generic writers); INTERP-002 (allocation-free `Print`); ASYNC-FRAMES-001; Rift's move to `DisplayFormat` (FLAGSHIP-001, IB3) |
| Decisions | GE1, D2, DG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A caller of a body-bearing generic function gets the effect facts of the
concrete instantiation (decision GE1): `Send[Total]` is `noalloc` when
`Total.Put` is. A user's declared effect ceiling that is exceeded is reported
as a user diagnostic, never as an internal verifier failure.

## Why now

Found by TEXT-001. `equal.Display(change output)` inside a `[noalloc]`
function fails the build with an infrastructure error, even though every
concrete callee is `noalloc`. Minimal repro (no Std):

```buk
interface Sink { func Put(change self, value: i32); }
struct Total { Sum: i32; }
conform Total to Sink { func Put(change self, value: i32) { self.Sum = self.Sum + value; } }
func Send[W](change sink: W) requires W: Sink { W.Put(change sink, 42); }
export func Main(): i32 [noalloc]
{
    var total = Total { Sum: 0 };
    Send(change total);
    return total.Sum;
}
```

Today this ends in `HIR051 ... exceeds declared effect ceiling`: an interface
call counts as `noalloc` only when its slot declares it, and the binder never
checks the user's declared ceiling here, so HIR verification is the first to
see it.

## Scope

1. **Diagnostic first.** A declared effect ceiling (`noalloc`, `pure`,
   `no_panic`, `no_trap`, non-blocking) that a body exceeds is a binder
   diagnostic (exit code 1). It names the offending call, and for a call
   through a bound it names the slot whose ceiling is missing. This follows
   DG1: user-caused rejections are user diagnostics. HIR051 stays an internal
   invariant.
2. **GE1.** Callers of a body-bearing generic function use the effect facts
   computed for its concrete instantiation, as D2 does for execution:
   - a call through an unresolved bound still uses the slot's published
     ceiling; interface slots, bodyless declarations and exported signatures
     keep publishing ceilings;
   - source-free consumers compute the same facts from the capsule at
     instantiation;
   - instantiation facts are caller-side and never change a body's published
     contract (`language/evolution.md`).
3. **One owner.** The binder (`FunctionSummaries.effectSafeCore`), HIR
   (`HirCallContracts.effectBodySafeCore`) and MIR
   (`MirContracts.effectFunctionSafe`) hold three copies of the effect-safety
   walk. Consolidate them into one owner shared by the three phases. Reuse
   EXEC-ERGO-001's instantiation-selection logic where possible.

## Out of scope

New effect domains; changing slot ceilings in Std interfaces.

## Acceptance

- The repro above builds and runs as `noalloc` (from source and source-free).
- The same program with a `Put` that allocates is rejected with the new user
  diagnostic, naming `Send` and `Sink.Put`.
- A call through an unresolved bound inside a generic body that declares
  `noalloc` is rejected with the diagnostic, which names the slot.
- `pure`, `no_panic` and `no_trap` behave the same way (one case each).
- No HIR051/MIR059 infrastructure failure is reachable from user source in
  these cases.

## Tests

Corpus run and fail cases (`tests/corpus/run/interfaces/`,
`tests/corpus/fail/interfaces/`), with the repro as the first regression.
Also a source-free case.

## Documents and ledgers to update

`language/effects-capabilities.md` (instantiation facts),
`compiler/diagnostics.md`, `status/language-capabilities.json`,
`status/compiler-architecture.json` if files move.

## Flagship use

Rift reports through `equal.Display(change output)` inside its `[noalloc]`
report path (see FLAGSHIP-001).

## Adoption list

D-2026-10-07-22 retains `dogfood/Rift/src/main.buk` `Report`'s direct
`Output.Write` sequence until this slice supplies concrete generic effect
facts. Its `[noalloc]` contract and the three `NativeDogfoodTests`
`Rift reports directly without allocation and preserves sink failure` cases
(`true`, `false`, `closed`) remain unchanged. INTERP-001 does not own this
effect inference migration. Literal-only `WriteUsage` and
`ReportOperationalFailure` may remain direct writes; uniform spelling is not
an adoption requirement.
