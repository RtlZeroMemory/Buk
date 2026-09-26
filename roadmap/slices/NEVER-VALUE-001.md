# NEVER-VALUE-001: a call returning `Never` is a value of any type

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (type semantics, HIR typing of diverging values) |
| Depends on | DIVERGING-CATCH-001 (the MustDrop catch-arm root) |
| Unblocks | value `match` and `catch` arms that call a diverging helper; SYNTAX-ERGO-001's value `if` branches |
| Decisions | P1 (correctness bugs first), MJ4 (proposed design) |
| Profile | stdlib-core |
| Status | landed |

## Goal

A call whose result type is `Never` diverges, so it can stand wherever a value of
any type is expected, exactly as `panic` and `fail` already do in match arms
("Never arms do not select an arbitrary result",
[inference](../../language/inference.md#expected-structure-and-anchored-matches)).

## Why now

Found by the MATCH-LITERAL-JOIN-001 review. `panic`, `fail` and `trap` arms are
retyped to the match result, but a `Never`-returning call keeps the type
`Never`, so every value position rejects it.

## Problem and regression

With `import Std.Kernel.{Never};` and `func Stop(): Never { panic; }`:

- `match mode { .C => Stop(), .A => 0, .B => delimiters, }` (`delimiters: usize`)
  is SEM064 "match arms must have the same result type", first or last arm alike;
- `Pass(42, true) catch { _ => Stop(), }` is SEM130 "expected 'i32', found
  'Never'";
- `let x: i32 = Stop();` is expected to build.

All three must build and run; the match takes `usize`.

## Scope

- One owner for adapting a diverging value to its expected or joined type (the
  binder, with an explicit HIR form or typing rule the HIR verifier admits), not
  a per-construct retyping of call nodes.
- Match arms, catch arms, `let` with a type, arguments and returns.

## Acceptance

- The three regressions above build and exit as specified (corpus `run`).
- A `Never` call never anchors a match or catch join (MATCH-LITERAL-JOIN-001
  already filters it from the anchor; this slice makes the arm typecheck).

## Carried from the MATCH-LITERAL-JOIN-001 bundle

This spec and [NEVER-COERCE-001](NEVER-COERCE-001.md) were implemented inside the
MATCH-LITERAL-JOIN-001 bundle (MJ5) and dropped together before it landed. They
share one conversion form, a match with no arms over the Never value (MJ4), so
the two land together. The final review of the bundle's implementation
(`.buk/reviews/match-literal-join-001/a3-never.md` on that branch) blocked on
two defects. Both are acceptance items here:

- A Never catch arm into a MustDrop result (`use c = MakeF(flag) catch { _ =>
  Stop(), };`) reached the internal `MIR025 invalid parameters`. The root is
  older: `catch { _ => panic, }` into a MustDrop type is MIR025 on main, which
  [DIVERGING-CATCH-001](DIVERGING-CATCH-001.md) fixes in MIR catch lowering. Add a corpus `run` pair: not taken (42) and
  taken (101).
- A library generic whose body is `match v {}` over its own opaque-over-Never
  type failed consumer verification (HIR086): the zero-arm check read only
  `OpaqueOwnedTypes`, not the opaque visibility that imported capsule bodies
  get. Add a cross-package or source-deleted capsule test.

What stays on main from the bundle: a Never call anchors no match or catch join
(MJ1, `fail/match-join/never-call-arm-anchors-nothing.buk` pins the current
SEM064/SEM130), and match and catch discovery skip `panic`, `fail` and `trap`
arms.

## Landed

Landed in the [DIVERGING-CATCH-001](DIVERGING-CATCH-001.md) bundle, with
[NEVER-COERCE-001](NEVER-COERCE-001.md), under MJ4.

- A `Never` value converts to its expected or joined type through the binder's
  one conversion (`coerceNever`): a match with no arms over the value, typed as
  the target. Match and catch arms, and a handled call whose success type is
  `Never`, use it; a `Never` call anchors no join (MJ1).
- The final-round blockers of the earlier bundle are fixed: a `Never` catch arm
  into a MustDrop result (the DIVERGING-CATCH-001 root) and a library generic
  `match v {}` over its own opaque-over-Never type (OA1, see NEVER-COERCE-001).
- **Corpus:** `run/match-join/never-call-arms-are-bottom.buk`,
  `run/match-join/never-call-arm-panics-when-taken.buk`,
  `run/never/never-success-catch-joins-handler.buk`,
  `run/never/never-arm-beside-resource-transfer.buk` and the
  `run/diverging-catch/never-arm-into-must-drop*.buk` pair; the old SEM064/SEM130
  pin `fail/match-join/never-call-arm-anchors-nothing.buk` is replaced.
