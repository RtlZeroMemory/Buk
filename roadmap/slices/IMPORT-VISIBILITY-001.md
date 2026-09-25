# IMPORT-VISIBILITY-001: a dependency declaration is nameable only where it is imported

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (language semantics: import and name resolution) |
| Depends on | none |
| Unblocks | CP1's rule that a closure-only type stays unnameable; CP4's rule that a transitive dependency confers no names |
| Decisions | CP1, CP4, MODULES-001 design gates |
| Profile | stdlib-core |
| Status | queued |

## Goal

A source name resolves to a dependency declaration only if the using module
imports it. A declaration that the compiler loads only because an imported
generic's closure reaches it stays unnameable. So does any declaration of a
transitive dependency.

## Why now

CAPSULE-PRIVATE-DISPATCH-001 found this gap. `ModuleScope` treats a dependency
name that no module of the package imports as visible, so every declaration in
the selected dependency closure can be named without an import. Two shapes
build today, and both must be rejected:

- **Closure-only type.** Mem exports `Builder` and `Render2`, and `Render2`'s
  body uses `Builder`. A consumer with `import Mem.{Render2};` can write
  `let b = Builder { Total: 1 };`.
- **Transitive declaration.** A consumer that depends only on Mem can call
  Kern's `Poke` unqualified, without depending on or importing Kern, once
  Mem's closure reaches `Poke`. `import Kern.{Poke}` is correctly rejected
  (SEM211).

The same gap existed before capsule sharing: bundles then carried copies of
the reached declarations. It contradicts "each module imports what it uses",
CP1 (visibility governs source names, not instantiation) and CP4 (a transitive
bundle confers no names).

## Scope

- Name resolution admits a dependency declaration only when an import of the
  using module names it, or when it is compiler-owned prelude or builtin surface
  (for example `Option` and `Result`, per F4, and builtin types). The rule is the
  same on the source path and the source-free path.
- A name that resolves only to a non-imported dependency declaration reports an
  unknown-name diagnostic. When the declaration exists and is merely not
  imported, the diagnostic names the import that would bring it into scope.
- Migrate `lib/`, `dogfood/` and `tests/` programs that rely on the gap (SB7).

## Acceptance

- The two shapes above fail with the diagnostic on both paths. The same
  programs with the imports added build and run.
- A consumer still instantiates the imported generic with no import of its
  closure-only types (CAPSULE-PRIVATE-DISPATCH-001's acceptance still passes).
- Corpus cases for the negative and positive shapes, including a multi-module
  package case where only one module imports the name.

## Documents and ledgers to update

- `language/modules-packages.md`
- `language/generics-interfaces.md` if its wording changes
- `status/language-capabilities.json`

## Flagship use

`dogfood/bsum` keeps building with explicit imports.
