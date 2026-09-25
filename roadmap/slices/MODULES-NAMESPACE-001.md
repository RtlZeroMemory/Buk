# MODULES-NAMESPACE-001: per-module namespaces and strict import visibility

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | MODULES-002 (landed; part A of the W4 split); FACTS-MODULES-001 (lane order; bundled into this slice in wave 3) |
| Unblocks | FLAGSHIP-001 (module-private helpers with the same name in different modules, bsum pain point 18); packages whose modules import different dependency declarations under one name |
| Decisions | OC7 and OC5 (owner rulings, 2026-09-25, amendment 8), OG1, M7 (part 1), M8, M9, M10, MD6, M11, CP4 |
| Profile | stdlib-core |
| Status | landed (bundled with FACTS-MODULES-001; decisions MN1-MN9: per-module namespaces, strict import visibility by identity, the one import owner, the published host without names and projected module lists) |

## Goal

Every member module gets its own top-level namespace, and a source name
resolves only through its module's own declarations, that module's imports and
the prelude. This also closes a visibility leak: today a module can name, and
call, any loaded dependency declaration, including another package's private
function.

## Owner ruling (OC7, OC5)

On 25 September 2026 the owner kept M9 as the current bounded rule and
M8/M10/MD6 as the target, and required (amendment 8):
- **Complete this slice.** The temporary collision restriction (M9, SEM371)
  prevents one miscompile, two imports of one name binding to the last one. It
  does not close the existing loaded-declaration visibility leak: a module can
  still name, and call, a dependency declaration that no import of that module
  resolved, including another package's private function reached through a
  capsule. Only strict import visibility (M10) closes it.
- **Transitive semantic identities stay separate from source-visible names.**
  A program loads its whole dependency closure (CP4), and a capsule, contract
  or conformance may reach declarations of any package in it. Those
  declarations are identities in the catalog: they are instantiated, dispatched
  and verified by identity, and they confer no source name. Name resolution
  never consults the loaded set.

## Why now

MODULES-002 was split after two review rounds (decision M11). Its per-module
design worked for package declarations. Round 2 found two defects in the
per-module import model, and both need a design fix with fresh reviews:

- An imported name could bind to a same-named declaration reached only through
  an imported signature, so ill-typed programs ran.
- Pattern qualifiers were compared by spelling.

The full implementation is reference material, not merged: commit
`811186458aaf20c5807fe5a936e400845acc2958`, kept on the local branch
`backup/modules-002-full` of the coordinator's clone. The acceptance below
restates every repro from its six review reports, so the spec does not depend
on them.

## Scope

- **Per-module top-level namespaces (M8).**
  - Resolution is keyed by (module, name), and the binder's name tables are
    views per member module. SEM366 is removed.
  - Two modules may declare the same name. A name bound twice in one module is
    SEM370 and names both files.
  - A dependency import conflicts only with the importing module's own
    declaration.
  - Every lower table keyed by name keys by declaring module or identity:
    - alias and module-constant module records;
    - alias normalization;
    - the HIR duplicate-type-name check;
    - projected and target-layout type pairing;
    - entry `Main` selection and canonical-fix interface pairing;
    - C exports.
  - bsum pain point 18: `FirstArgument` becomes private in each module.
- **Strict import visibility (M10).**
  - A dependency declaration enters a module's name view only through the
    declaration keys that the module's own imports resolved.
  - A declaration reached through a signature or a capsule stays in the catalog
    by identity only. It is not nameable (SEM373) and conflicts with nothing.
  - SEM373 suggests an import only for a direct dependency's module.
  - The prelude (`Option`, `Never`) is exempt from SEM364 and SEM373.
  - Pattern qualifiers (`x is Kind.Case`, `x is Type { … }`) resolve through
    the module view and compare type identity with the scrutinee.
- **One import owner (MD6).**
  - `DependencyImports` builds the import path ownership table (SEM211, SEM367,
    the fallback for dependency modules without exports) and selects
    declarations. Builds and the published source-free host both use it.
  - The host API drops its out-of-band `names` parameter. Its roughly 140 test
    call sites are migrated by script, with the migration as its own commit.
- **Per-module dependency-import namespaces (absorbs the relaxation of M9).**
  - Once imported names enter a module's view only through that module's
    import keys, two modules may import different dependency declarations under
    one name.
  - SEM371 is removed. A name imported twice into one module stays SEM370.

## Out of scope

Aliased module imports, qualified paths, workspaces.

## Acceptance

Each case below becomes a corpus case or a `ModulePackageTests` case with the
stated outcome. Packages are written as `file: source`; `A`, `B`, `Main` are
member modules unless a package name is given.

Per-module namespaces (M8):

- `run/modules-same-private-name`: two modules each declare a private
  function, constant, type, alias, enum and interface of the same names, and
  both sets are used (exit 42).
- Cross-kind names never stand in for each other:
  - `Main` declares `struct Helper`, and `A` has a private
    `func Helper(): i32 { return 42; }`. Calling `Helper()` in `Main` is
    rejected with SEM017.
  - `Main` does `import B.{Foo}`, where `Foo` is an internal struct of `B`, and
    `A` has a private `func Foo()`. Calling `Foo()` in `Main` is rejected.
  - `Main` declares `func Limit()`, and `A` has a private `const Limit`. Using
    `Limit` as a value in `Main` is SEM015.
  - `Main` declares `func Crate()`, and `A` has a private `struct Crate`.
    `func Keep(c: Crate): Crate` in `Main` is rejected.
  - `Main` declares `struct Shape`, and `A` has a private `interface Shape`.
    `requires T: Shape` in `Main` is rejected.
- Former miscompile and false rejection:
  - `A` has `internal struct Other { a: i32; internal func Get(self): i32 { return self.a; } }`
    and a private `type Pair = Other;`. `B` has
    `struct Pair { a: i32; func Get(self): i32 { return self.a + 100; } }` and
    returns `Pair { a: 1 }.Get()` to `Main`. The program exits 101.
  - `A` has a private `type Cell = i64;`, and `B` has `struct Cell { value: i32; }`
    with a conformance. `B` constructs and uses its `Cell`, and the program
    builds.
- A name bound twice in one module is SEM370 naming both files:
  - an own declaration plus an import of that name;
  - imports of it from two package modules;
  - an import from a package module plus one from a dependency module.
- An unimported use of a name declared privately by `A` and internally by `B`
  is SEM363 suggesting `import B.{Helper};`.
- Pattern qualifiers resolve by identity:
  - `Main` declares `enum Kind { Second, First }` and imports only
    `Mem.{Classify}`, which returns `Mem.Kind`. `Classify(1) is Kind.First` is
    rejected.
  - The same holds for a product pattern `MakeBuilder() is Builder { Total: 1 }`
    against `Main`'s own `struct Builder`.
  - The same holds in one package: `Main`'s private `enum Color` against
    `Parts.Paint`'s `internal enum Color` returned by `Pick()`.
  - `is Kind.Second` with `Kind` never imported is SEM373.
  - `is Color.Red`, where `Main` never imports `Parts.Paint.Color`, is SEM363.
- `@export(.C)` of one name in two modules is SEM372 naming both files (this is
  SEM366 while one namespace remains).
- Every lower table keyed by name:
  - Two library modules export same-named structs of different layouts, generic
    functions, generic types and interfaces with conformances.
  - A consumer importing each module's declarations, both from source and
    source-free, gets the right runtime values.
  - The bki carries distinct `<package>/<module>` keys.
  - Canonical fixes pair two same-named interfaces by module.

Strict import visibility (M10):

- A named import binds to the declaration it names, not to a same-named
  declaration reached through a signature.
  - Library `g2` has `G2.A`: `export struct Point { value: i32; }` and
    `G2.B`: `export struct Point { value: i32; }` with
    `export func Scaled(p: Point): i32 { return p.value * 10; }`.
  - The consumer `import G2.A.{Point}; import G2.B.{Scaled};` calling
    `Scaled(Point { value: 4 })` is rejected (SEM019). A field set that exists
    only in `G2.B.Point` is rejected under `import G2.A.{Point}`.
  - The same holds for an interface and a generic type (`G.A`/`G.B` each
    exporting `interface Measure` and `struct Crate[T]`, with `G.B` exporting
    `Total[M] requires M: Measure` and `Open(c: Crate[i32])`).
  - The same holds across two packages (`ga.GA.Point` against `gb.GB.Point`
    with `Scaled`).
  - A consumer library whose `Mid.A` returns `Geo.A.Point` while `Mid.B` uses
    `Geo.B` functions builds.
- The leak with M9 still in force (the regression that must fail on the base
  compiler): a consumer that imports only `Lib.{UseHidden}` names `Hidden()`,
  `Lib`'s private function reached through `UseHidden`'s capsule, and today it
  compiles and runs. It must be SEM373. The same holds for a transitive
  package's exported declaration that the consumer never imported and cannot
  import (not a direct dependency): not nameable, and SEM373 says the package
  must be added.
- Identities stay usable without names: the consumer that cannot name
  `Hidden` still instantiates `UseHidden[i32]` and gets its value, from source
  and source-free (native execution), and a sealed bound's private
  conformance still dispatches (CP5).
- A loaded but unimported dependency declaration is not nameable:
  - `Mem` exports `Builder` and `Render2[T]` whose body uses `Builder`.
  - `import Mem.{Render2}` plus `Builder { Total: 1 }` is SEM373 suggesting
    `import Mem.{Builder};`.
  - With `import Mem.{Render2, Builder}` it builds (exit 42).
  - Importing only `Render2` and never naming `Builder` builds (this needs
    CAPSULE-PRIVATE-DISPATCH-001).
- A dependency's private function reached through a capsule
  (`func Hidden(): i32` behind `export func UseHidden[T]`) is not callable
  (SEM373). A same-named local `func Hidden()` builds, with no SEM187 or
  SEM188.
- A type reached only through an imported signature does not conflict with a
  same-named local declaration.
- SEM373's suggestion names a module only for a direct dependency. For a
  transitive-only declaration it says the package must be added.
- The prelude needs no import: `Option` used in `Main` while `Lib.X` imports
  `Std.Kernel.{Option}` explicitly builds (no SEM364).

One import owner (MD6):

- The published source-free host and a build agree:
  - a consumer declaring its own module `Model.A` while a dependency exports
    `Model.A` is SEM367;
  - `import Model.P.{Hidden}` of a private declaration is SEM212, not SEM211;
  - a name imported twice into one module is SEM370, with member file names.
- No `names` argument remains in the host API. The migration keeps every
  assertion.

Per-module dependency-import namespaces (relaxes M9):

- Two modules importing `MonotonicNow` from `Std.Platform` and from
  `Std.Runtime` each call their own. This replaces
  `fail/modules-dependency-same-name`.
- Two local packages `p` and `q` each export `Helper` (40 and 2). `Main`
  imports `P.{Helper}` and `App.Other` imports `Q.{Helper}`, and the program
  exits 42, from source and source-free.

Out of this slice: C-symbol agreement with a dependency's externs is owned by
[FFI-SYMBOL-LINK-001](FFI-SYMBOL-LINK-001.md).

## Documents and ledgers to update

- `language/modules-packages.md`
- `status/language-capabilities.json`: the `lang.multi-file-packages` blocker
- `development/decision-log.md`: M7 part (1) superseded; M9's rule relaxed;
  MD5's note that two C exports of one name across modules are SEM366 (they
  become SEM372)
- `dogfood/bsum/PAIN-POINTS.md`: row 18
- `roadmap/slices/DIAG-003.md`: item 20
