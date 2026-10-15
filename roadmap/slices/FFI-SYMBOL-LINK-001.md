# FFI-SYMBOL-LINK-001: C-symbol agreement with dependencies and module-attribute admission

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; nothing else |
| Unblocks | FFI-bearing packages whose externs share a C symbol with a dependency's; reliable `@link` keys; FFI-VARIADIC-001 (symbol agreement compares the variadic marker) |
| Decisions | MD5, DG1 (user errors are user diagnostics) |
| Profile | stdlib-core |
| Status | queued |

## Goal

The C-symbol namespace rule (MD5) covers the symbols a package declares
together with the externs it imports from its dependencies, and module
attributes are admitted only when they mean something.

## Why now

A MODULES-002 reviewer found two pre-existing gaps. MODULES-002 made both
reachable in more places, because any module may now declare externs.

1. A local extern and a dependency's extern with the same C symbol but
   different signatures crash the compiler. For example, `@extern_name(GetCurrentProcessId) export extern unsafe func Pid2(): i64;`
   next to an imported `Dep.N.{GetCurrentProcessId}` returning `C.UInt` fails
   with
   `infrastructure: ConsumerVerification "LLVM002 invariant ... ABI011 conflicting declarations for foreign symbol"`
   (`src/Buk.Backend.Llvm/LlvmDeclarations.fs`), in multi-module and
   single-module packages alike. SEM372 compares only the package's own
   declarations.
2. `@link(<key>)` naming a native key the manifest does not declare, and
   unknown module attributes such as `@bogus`, are accepted silently, although
   `language/unsafe-ffi.md` says `@link(name)` resolves one declared
   package-local logical native dependency.

## Scope

- Extend the binder's C-symbol check (SEM372) to compare local externs and C
  exports with the imported raw FFI functions the package's code declares.
- Reject a module attribute other than the admitted ones, and an `@link` key
  that the manifest's native dependencies do not declare, each with a located
  diagnostic in the module's file.
- Corpus fail cases for both, and a run case where a local extern agrees with
  a dependency's extern of the same symbol.

## Acceptance

- The local-versus-dependency conflict above gives one located diagnostic
  (SEM372, naming the local file and the dependency module), exit 1, and no
  internal compiler error.
- An agreeing local and dependency extern of one symbol builds and runs.
- `@link(missing)` and `@bogus` on a member module are rejected in that
  module's file; `@link(<declared key>)` still builds.
- `verify-ffi-treaties` verifies a treaty for an extern declared in a
  non-primary module (the MODULES-002 treaty path has no dedicated test yet).
- When a C export sorts first in a symbol group, two later externs with
  different `@link` keys are still compared on native key and rejected with
  SEM372 "native key". Today the SEM372 loop in `Binding.fs` compares every
  declaration with the first one only, and it checks native keys only when
  that first declaration is an extern. Compare native keys against the first
  extern of the group. This was a MODULES-002 reviewer's last minor finding.
  Its impact is low, because the symbol is defined locally and both externs
  bind to that definition. Regression: an export in `a.buk`, then
  `@link(system)` and `@link(other)` externs of the same symbol in `b.buk` and
  `c.buk`, with both native keys declared in the manifest.

## Documents and ledgers to update

`language/unsafe-ffi.md` (the admitted module attributes and the cross-package
C-symbol rule), `language/modules-packages.md` (C symbols), and decision MD5's
scope note.
