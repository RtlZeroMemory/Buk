# GENERIC-CATCH-ARGUMENT-001: a `catch` expression as an argument inside a generic body

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | natural writer helpers in the flagship (`WriteRune(change writer, Rune.TryFrom(code) catch { … })`) and in Std generic shells |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | landed (bundled with GENERIC-CONFORMANCE-DEFAULT-001) |

## Goal

Inside a generic function body, a call to a generic function may take a
`catch` expression as an argument. Today the program binds, then fails HIR
verification with an infrastructure error that has no source location.

## Why now

Found by FLAGSHIP-001 (bsum stage 0), writing a native argument name through a
generic `TextWriter`. The workaround (bind the `catch` result to a `let` first)
is in `dogfood/bsum/src/output.buk` and must be removed when this lands.

## Problem and regression

Only Std.Kernel and Std.Platform are needed. The program must exit 42 and print
`x`; today `bukc build` reports
`infrastructure: ConsumerVerification "HIR025 invalid generic function application metadata"`.
The same failure happens with `catch { _ => 7, }` instead of `panic`, and with
`Std.Kernel.Format.WriteRune` as the generic callee. Binding the argument first
(`let checked = Check(value) catch { _ => panic, }; Take(change writer, checked);`)
builds and runs, and so does the same call inside a non-generic body.

```buk
module Main;

import Std.Kernel.Format.{TextWriter};
import Std.Platform.{ConsoleError, Output};

union Bad { Value }

func Check(value: u32): u32 fails Bad
{
    if value == 0 { fail .Value; }
    return value;
}

func Take[W](change writer: W, value: u32) fails W.Error requires W: TextWriter
{
    W.Write(change writer, "x");
}

func Inner[W](change writer: W, value: u32) fails W.Error requires W: TextWriter
{
    Take(change writer, Check(value) catch { _ => panic, });
}

func Run(): i32 fails ConsoleError
{
    var output = Output.Standard;
    Inner(change output, 65);
    return 42;
}

export func Main(): i32
{
    return Run() catch { _ => 1, };
}
```

## Scope

- Find the phase that records generic function application metadata for the
  call whose argument is a `catch` expression (the argument's failure edge is
  lowered into a separate control region inside the generic body) and repair
  it at its owner, so HIR025 holds for every instantiation.
- Check sibling argument forms that also introduce control regions: `attempt`,
  a `match` expression argument, and a nested generic call whose own argument is
  a `catch`.

## Acceptance

- The program above builds and runs (corpus `run` case).
- Corpus cases for the sibling forms above, inside generic bodies, with a
  generic and a non-generic callee.
- The bsum workaround in `dogfood/bsum/src/output.buk` is removed and
  `bsum summarizes csv, tsv and log files with aligned golden tables` still passes.

## Flagship use

bsum writes each native argument code unit through
`WriteRune(change writer, Rune.TryFrom(u32.From(unit)) catch { _ => panic, })`.

## Landed

- **Owner.** A function application renames every local of its template
  body. The binder collected those locals with its own expression walk, which
  did not descend through argument passes and transfers, so a `catch`,
  `attempt` or `match` argument's locals were missing from the application
  while HIR verification (which collects them through every operand) expected
  them: HIR025. `BoundFlow.expressionChildren` is now the one structural child
  view of a bound expression, the application-locals walk recurses through it,
  and the HIR body-locals walk recurses through `HirExpression.children`. The
  same call in a non-generic body never had an application, which is why it
  built. The sibling demand collectors of the same module (calls, interface
  calls, drain targets) recurse through the same view, so a generic call
  nested under a callable call, `List.Create` or `Reserve` inside a generic
  body is requested too (it failed with the same HIR025).
- **Corpus** (`tests/corpus/run/generics/`): the spec program
  (`catch-argument-generic-callee`), a non-generic callee with both the
  success and the handler value (`catch-argument-non-generic-callee`), a
  nested generic call whose argument is a `catch`
  (`catch-argument-nested-generic-call`), `attempt` and `match` arguments with
  a generic and a non-generic callee (`attempt-argument`, `match-argument`),
  and `Std.Kernel.Format.WriteRune` as the generic callee
  (`catch-argument-write-rune`). All six failed with HIR025 before the fix.
  Review round 1 added `catch-argument-expression-forms` (a struct literal, a
  fixed array, a field receiver, an `is` subject, an interface call through a
  bound and a nested handler, on both the success and the handler path) and
  `generic-call-under-callable-and-list-operations`. Negative neighbor:
  `fail/generics/catch-argument-handler-type` (SEM130 at the argument).
- **Flagship.** `WriteName` in `dogfood/bsum/src/output.buk` writes each code
  unit through `WriteRune(change writer, Rune.TryFrom(u32.From(unit)) catch
  { _ => panic, })`; pain point #1 is closed and the golden-table test passes.
