# DIVERGING-CATCH-001: a `catch` whose handler arms all diverge, over an owned success type

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (failure lowering, HIR/MIR ownership provenance) |
| Depends on | none |
| Unblocks | `Make() catch { _ => panic, }` over `List`, `Box` and MustDrop types; NEVER-VALUE-001's MustDrop catch arm |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | landed |

## Goal

A `catch` whose handler arms all diverge (`panic`, `fail`, `trap`) builds and
runs for every success type, including storage types and MustDrop types. It
never reaches an internal verifier error.

## Why now

The MATCH-LITERAL-JOIN-001 review found two failures of this idiom. Both
reproduce on main before that bundle:

```buk
func Give(): List[u32] fails AllocError { … }
let values = Give() catch { _ => panic, };
// infrastructure: ConsumerVerification "HIR003 malformed expression HirCatch"
// (the same for List[u32].Create(4) catch { _ => panic, })

@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } }
func MakeF(flag: bool): Cell fails E { … }
use c = MakeF(flag) catch { _ => panic, };
// internal compiler error: MIR025 invalid parameters
```

The same idiom over a union success type builds. This is a common way to handle
an allocation failure, so it is a correctness item (P1).

## Scope

- The HIR shape of a catch with only diverging handler arms, and its MIR
  lowering, at their owners: the success value keeps its ownership provenance
  (storage and MustDrop), and the handler blocks end in their own terminators.
- No second catch lowering path.

## Acceptance

- Corpus `run` cases: a `List` and a MustDrop success type with a `panic`
  handler, both on the success path (exit 42) and on the failure path (exit
  101).
- A source-free capsule with the same body runs natively.

## Landed

Landed as the head of one bundle with
[NEVER-STATEMENT-001](NEVER-STATEMENT-001.md),
[NEVER-VALUE-001](NEVER-VALUE-001.md) and
[NEVER-COERCE-001](NEVER-COERCE-001.md) (decisions MJ4, OA1).

- **Root.** MIR match and catch lowering declared their join result local before
  lowering the arms. When no arm reaches the join (every handler arm diverges),
  the local was never stored, and a MustDrop result local with no store is
  refused by the MustDrop provenance check (`MIR025`). Lowering now takes the
  declaration back when no arm reaches the join, so a result that no path
  produces has no owner; the success value keeps its own provenance. There is
  one catch lowering and one match lowering, as before.
- The `List` form (`HIR003 malformed expression HirCatch`) no longer reproduced
  on the bundle's base; it is pinned by the `List` cases below.
- **Corpus** (`tests/corpus/run/diverging-catch/`): `List` success not taken
  (42) and taken (101); MustDrop success not taken (42, into `use`, `return`, a
  `take` argument and a generic `T`, with `panic`, `trap` and `fail`+`panic`
  arms) and taken (101); a handler match whose arms all diverge beside one that
  produces a value; a `Never` arm into a MustDrop result, not taken (42) and
  taken (101); a `Never` arm over a `List` success type (42, 101); a nested
  catch into a MustDrop result (42, 101); a `Never`-success operand with a
  panicking handler, where neither side reaches the join (101); and a catch
  whose operand diverges while evaluated with an all-diverging handler and no
  expected type, which keeps its success type.
- The binder's storage-owner join check (SEM152) and the catch join treat a
  converted `Never` value as diverging, the predicate HIR's box join uses.
- **Source-free:** `PatternCoverageNativeTests` "Never conversions and
  diverging catches survive a source-deleted import" runs capsules with a
  `panic` arm and a `Never` arm into a MustDrop `Cell`, natively.
