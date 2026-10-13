# RAW-RECONSTRUCTION-DIAG-001: raw view and span reconstruction failures are source diagnostics

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | writing raw reconstruction code without internal compiler errors |
| Decisions | DG1 (user errors are user diagnostics) |
| Profile | stdlib-core |
| Status | queued |

> **Final Borrow Checker plan (accepted 13 October 2026):** member DIAG of [BORROW-WITNESS-001](BORROW-WITNESS-001.md) (Sprint 3). It renders on the witnesses of that sprint's T3.1; the acceptance below is unchanged.

## Goal

A `View.FromRaw`, `MutView.FromRaw`, `Span.FromRaw` or `MutableSpan.FromRaw`
whose pointer facts do not prove provenance, backing, initialization,
alignment, change access or extent is rejected with a located source
diagnostic, not an internal compiler error.

## Why now

Found by MODULES-002 while writing an unsafe-site regression. The MIR provenance
check (`src/Buk.Mir/Provenance.fs`, `MIR083 raw reconstruction is missing …`)
is the right owner of the rule, but its rejection surfaces as
`internal compiler error: MIR083 raw reconstruction is missing extent`, which
says the program triggered a compiler bug.

## Problem and regression

```
module Main;

func First(values: Span[i32]): i32
{
    unsafe "the span names its first initialized aligned element"
    {
        let value = View.FromRaw(values.AsPointer());
        return value;
    }
}

func Run(in storage: Allocator): i32 fails AllocError
{
    var values = List[i32].Create(1);
    values.AddReserved(42);
    return First(values.AsSpan());
}

export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
}
```

`bukc build` exits 5 with the internal compiler error above. The span may be
empty, so the extent is not proved and rejecting the program is correct; the
rejection must be a user diagnostic at the `View.FromRaw` call that names the
missing proof, with exit 1.

## Scope

- Map every MIR083 raw-reconstruction rejection to a source diagnostic at the
  reconstruction site through the owner that maps MIR rejections to source
  (`MirSourceDiagnostics`), keeping the rule where it is.
- Corpus fail cases for each missing proof (provenance, backing,
  initialization, alignment, change access, extent) and a run case where the
  extent is proved.

## Acceptance

- The program above is rejected with exit 1 and one located diagnostic at
  `View.FromRaw`, naming the missing extent proof; no internal compiler error.
- One corpus fail case per missing proof, each with exactly one diagnostic.
- A run case where a nonempty extent is proved builds and runs.

## Documents and ledgers to update

`compiler/diagnostics.md` or the owning diagnostics catalogue if MIR-sourced
codes are listed there; `status/language-capabilities.json` evidence for the
unsafe-FFI capability.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and on `f6db3b2d` (after story 2): the repro is MIR083 (probe rr01; backlog IE-16). See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
