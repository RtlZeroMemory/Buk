# UNSAFE-CAPSULE-CALL-001: calling an `unsafe` generic function

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | Std and user libraries that export `unsafe` generic functions |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | queued |

## Goal

A caller can call an `unsafe` generic function from inside a reasoned `unsafe`
block, whether the function is local or exported by a dependency.

## Why now

Found by MODULES-002 while writing an unsafe-site regression. It fails the same
way for a single-module library, and a MODULES-002 reviewer reproduced it with a
local `unsafe` generic function called in a single-module executable, so it is
independent of multi-module packages and of capsules.

## Problem and regression

Library `ulib` (single module):

```
module ULib.B;

export unsafe func ReadAt[T](pointer: Ptr[i32], marker: T): i32 [noalloc, no_panic, no_trap]
{
    unsafe "the caller proves one initialized aligned readable element"
    {
        let value = View.FromRaw(pointer);
        return value;
    }
}
```

Executable depending on it:

```
module Main;

import ULib.B.{ReadAt};

func First(values: Span[i32]): i32
{
    unsafe "the span proves one initialized aligned readable element"
    {
        return ReadAt(values.AsPointer(), true);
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

`bukc build` fails with
`infrastructure: ConsumerVerification "HIR080 unsafe call evidence does not match its target"`.
The call must build and run (exit 42), from source and source-free consumers
and with the generic function declared locally, and a call outside an `unsafe`
block must keep its existing source diagnostic.

## Scope

- Find where the unsafe-call evidence of a generic application and its target
  disagree (the evidence's target identity versus the application's identity,
  for a local generic and for an imported capsule) and repair that owner.
- Native tests for a local caller and for source and source-free consumers, and
  the negative neighbor.

## Acceptance

- The consumer above builds and exits 42, from source and source-free; the same
  with `ReadAt` declared in the executable itself.
- The generic declared in a non-primary module of the library (`ULib.B` beside
  a primary `ULib.A`): the consumer instantiation verifies, and the projected
  capsule's unsafe evidence names `ULib.B` (decision MD7; MODULES-002 could
  assert only the in-package half).
- A call outside an `unsafe` block keeps its source diagnostic.

## Documents and ledgers to update

`status/language-capabilities.json` (the unsafe-FFI capability evidence), and
`language/unsafe-ffi.md` only if the contract text changes.
