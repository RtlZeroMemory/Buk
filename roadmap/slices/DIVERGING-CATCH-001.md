# DIVERGING-CATCH-001: a `catch` whose handler arms all diverge, over an owned success type

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (failure lowering, HIR/MIR ownership provenance) |
| Depends on | none |
| Unblocks | `Make() catch { _ => panic, }` over `List`, `Box` and MustDrop types; NEVER-VALUE-001's MustDrop catch arm |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | queued |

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
