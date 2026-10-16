# MODULE-ALIAS-001: `import A.B;` binds the module's last segment

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (module resolution is language semantics) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; MODULES-NAMESPACE-001 (landed) |
| Unblocks | The paved qualified spellings of every Std sprint (`Files.ReadText`, `Json.Parse`, `Expect.Equal`, `Unicode.Graphemes`, `Environment.Get`) |
| Decisions | SR37; SR33 (paved qualified spellings); M10 and OD8 (resolution, shadowing) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

```buk
import Std.Files;                    // binds Files
import Std.Json;                     // binds Json
import Std.Collections.{HashMap};    // names, as today

let text = try Files.ReadText("config.json", in: arena);
let config = try Json.Deserialize[Config](text.AsBytes(), in: arena);
```

## Why now

- SR33 makes qualified module calls the paved form for module functions
  (`Files`, `Json`, `Expect`, `Unicode`, `Ascii`). Today each needs
  `import Std.Files as Files;`, which repeats the segment it binds.
- A name-less import of a module is SEM361 today. That diagnostic exists for
  same-package imports, which must list names.

## Design (SR37)

1. **Binding.** `import P.M;` with no name list and no `as`, where `P.M` names an
   exported module of a direct dependency, binds the last path segment `M` as a
   module alias in the importing module. It is exactly `import P.M as M;`.
2. **Same package.** An import of a module of the same package without a name
   list stays SEM361. Modules of one package see each other through name lists.
3. **Collisions.** These are located errors that name both sources:
   - two aliases with the same spelling;
   - an alias equal to a module-level declaration or an imported name.

   The fix is `as`.
4. **Resolution order is unchanged.** Local scope, current module, explicit
   imports including aliases, qualified paths, prelude (M10).

## Scope

The resolver change, its diagnostics, projection of nothing new (aliases are
module-local), corpus cases, `language/modules-packages.md` and the
`import_decl` note in `language/grammar.md`.

## Out of scope

Wildcard imports, re-exports (SB3) and nested module aliasing.

## Acceptance

1. `import Std.Json;` lets `Json.Parse(…)` resolve, from source and source-free.
2. The collision cases and the same-package case are rejected with located
   diagnostics.
3. `import X.Json as Json;` and `import X.Json;` in one module report one
   collision.
4. `import P.M;` is rejected with a located diagnostic when `M` is not an
   exported module of `P`, and when `P` is not a direct dependency of the
   importing package.
5. A module alias that has the same name as a prelude name shadows the
   prelude name in that module (Design 4: explicit imports, aliases included,
   resolve before the prelude; `language/modules-packages.md`). It is not a
   collision: a run case imports a module whose last segment is `Result` and
   resolves `Result.…` to the module, while another module of the same package
   still sees the prelude `Result`.

## Tests

COR run and fail cases for acceptance 1–5; one SF case.

## Std use

Every sprint's paved examples write `import Std.Files;`, `import Std.Json;` and
`import Std.Testing.{Expect}` instead of the `as` forms.

## Adoption list

None. Before this slice lands, examples spell `import Std.Files as Files;`.

## Documents and ledgers to update

`language/modules-packages.md`, `language/grammar.md`,
`status/language-capabilities.json` (evidence).

## Flagship use

bsum's imports drop their `as` clauses.
