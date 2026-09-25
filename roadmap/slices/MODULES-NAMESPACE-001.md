# MODULES-NAMESPACE-001: per-module namespaces and strict import visibility

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | MODULES-002 |
| Unblocks | FLAGSHIP-001 (module-private helpers with the same name in different modules, bsum pain point 18); packages whose modules import different dependency declarations under one name |
| Decisions | M7 (part 1), M8, M9, M10, MD6, M11 |
| Profile | stdlib-core |
| Status | queued (correctness first: it closes a visibility leak) |

## Goal

Every member module gets its own top-level namespace, and a source name
resolves only through its module's own declarations, that module's imports and
the prelude. This also closes a visibility leak: today a module can name, and
call, any loaded dependency declaration, including another package's private
function.

## Why now

MODULES-002 was split after two review rounds (decision M11). Its per-module
design worked for package declarations. Round 2 found two defects in the
per-module import model, and both need a design fix with fresh reviews:

- An imported name could bind to a same-named declaration reached only through
  an imported signature, so ill-typed programs ran.
- Pattern qualifiers were compared by spelling.

The full implementation is on the local branch `backup/modules-002-full`
(reference material, not merged). Its review reports are
`.buk/reviews/modules-002/r*-r1.md` and `r*-r2.md` in the MODULES-002 worktree.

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

- Every repro in the MODULES-002 review reports becomes a test with the stated
  outcome.
  - Round 1:
    - cross-kind leaks p1, p2, p3, p5 and p19;
    - the alias/struct miscompile p17;
    - the dependency-type key collision.
  - Round 2:
    - a named import against a same-named declaration reached through a
      signature, for types, generic types and interfaces, in one package and
      across two packages;
    - the inverse library case;
    - pattern qualifiers q16, q22, q29, q11 and q17;
    - prelude `Option` beside a sibling module's explicit import;
    - a transitive-only SEM373 suggestion;
    - published-host parity for SEM211, SEM367 and SEM371 file names.
  - The CAPSULE-PRIVATE-DISPATCH-001 handoff: a dependency's private function
    reached through a capsule is not callable, and a same-named local
    declaration does not conflict with it.
- `run/modules-same-private-name`: two modules each declare a private function,
  constant, type, alias, enum and interface of the same names, and both are
  used.
- Same-named exported declarations in two modules of a library project under
  distinct `<package>/<module>` keys. Each is importable by module path from a
  source consumer and a source-free consumer, including two modules of one
  consumer importing different ones.
- Two modules importing `MonotonicNow` from `Std.Platform` and from
  `Std.Runtime` each call their own. This replaces
  `fail/modules-dependency-same-name`.

## Documents and ledgers to update

- `language/modules-packages.md`
- `status/language-capabilities.json`: the `lang.multi-file-packages` blocker
- `development/decision-log.md`: M7 part (1) superseded; M9's rule relaxed
- `dogfood/bsum/PAIN-POINTS.md`: row 18
- `roadmap/slices/DIAG-003.md`: item 20
