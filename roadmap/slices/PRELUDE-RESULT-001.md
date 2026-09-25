# PRELUDE-RESULT-001: `Result` in the prelude, next to `Option`

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (public name resolution) |
| Depends on | none across lanes (follows TEXT-CONST-001 in lane L1) |
| Unblocks | SYNTAX-ERGO-001 (lane order only); FLAGSHIP-001 (bsum drops its `Result` import, pain point 16) |
| Decisions | F4 (ratified by the owner, 2026-09-25), PR1, SB7 |
| Profile | stdlib-core |
| Status | queued |

The owner ratified F4 on 25 September 2026. The design constraints below were
settled by the wave-2 coordinator under the owner's delegation, and this spec is
their record. The identity rule for `attempt` is decision
[PR1](../../development/decision-log.md#2026-09-25-wave-2-owner-decisions-and-delegation).

## Goal

`Result` is visible in every module without an import, through the same
mechanism and with the same shadowing rules as `Option`. `attempt f()` compiles
without `import Std.Kernel.{Result};`.

## Why now

`attempt` without the import is rejected with `SEM132 attempt requires an
ordinary Result[success,failure] union application`, which does not mention the
import (bsum PAIN-POINTS #16). The language already specifies the behavior
this slice implements: `language/modules-packages.md` ("The prelude is
intentionally small") lists Unit, Never, Option, Result, Span and StringView.
The implementation lags that text for `Result`.

## Scope

- **Research first.** Establish how `Option` becomes prelude-visible today: the
  builtin and authenticated identities in `src/Buk.Semantics/Builtins.fs`
  (`BuiltinProtocolIdentity`, `AuthenticatedTypeIdentity`), the name tables in
  `DeclarationCompletion` and the resolution order in
  `language/modules-packages.md` (local scope, current module, explicit imports,
  qualified paths, prelude). Record in the landing report the exact rule for
  when the prelude is available (for example, only in a graph that contains
  Buk.Std.Kernel) and what an explicit import of `Option` does today.
- **Prelude `Result`.** `Result` joins `Option` through that one mechanism. It
  gets no second prelude path and no special case for `Result`.
- **Shadowing.** It is identical to `Option`'s. A `Result` declared in the
  current module, or imported explicitly from another package, takes precedence
  over the prelude by the ordinary resolution order, and it is not an ambiguity.
- **Explicit import.** `import Std.Kernel.{Result};` behaves exactly like an
  explicit import of `Option` does today. If an explicit import of a prelude
  identity is redundant but accepted, first-party code follows one idiom: the
  slice decides whether the canonical form omits prelude names, applies that
  rule to `Option` and `Result` alike, and migrates `lib/`, `dogfood/` and
  `tests/` (SB7). It does not keep two spellings for one idiom.
- **`attempt` uses the canonical identity (decision PR1).** Today `attempt`
  asks for a generic application by the *name* `Result` in scope
  (`bodyRequestNamedGenericApplication` in
  `src/Buk.Semantics/Binding/BodyBinding.fs`). After this slice `attempt`
  always materializes the authenticated Std.Kernel `Result`
  (`AuthenticatedTypeIdentity.ResultType`) through the authenticated
  application path, whatever the spelling `Result` means in scope. A
  user-declared `Result` changes only what the name means in type annotations.
  The name-based request at the `attempt` site is deleted (one owner). SEM132
  then fires only in a graph where the canonical `Result` is unavailable.
- **Diagnostic wording.** The SEM132 message for a shadowed, non-Std or
  unavailable `Result` stays with [DIAG-003](DIAG-003.md) item 19. This slice
  changes when SEM132 fires, not its wording.

## Out of scope

- Adding any other name to the prelude. The prelude stays intentionally small.
- The SEM132 wording (DIAG-003 item 19).
- Changes to `Result`'s shape, its methods or `try`/`catch` semantics.

## Design notes and known code sites

- `src/Buk.Semantics/Builtins.fs`: `BuiltinProtocolIdentity.Result` and
  `AuthenticatedTypeIdentity.ResultType` already exist next to `Option`.
- `src/Buk.Semantics/Binding/DeclarationCompletion.fs`:
  `requestNamedGenericApplication` (by name) and
  `requestAuthenticatedApplication` (by identity, currently unary only). A
  binary authenticated request for `Result` replaces the named request at the
  `attempt` site rather than adding a parallel path.
- Projection: a source-free consumer resolves the prelude through the same
  authenticated identities. No `.bki` format change is expected. If one is
  needed, the projection owner documents it.

## Acceptance

- `attempt f()` in a module with no `Result` import compiles and runs, and its
  value matches as `.Ok`/`.Err` with `Result[T, E]` written in an annotation
  without an import.
- A module that declares its own `Result` type uses it by that name, and
  `attempt f()` in that module still yields the canonical Std.Kernel `Result`:
  the value matches with `.Ok`/`.Err` and runs. Assigning it to a binding
  annotated with the user `Result` type is a type mismatch that names both
  identities.
- A module that imports a user `Result` from another package by name uses
  that type by the name, and `attempt f()` in it still yields the canonical
  Std.Kernel `Result`.
- A module that explicitly imports `Std.Kernel.{Result}` behaves exactly like
  one that relies on the prelude, and like an explicit `Option` import.
- A source-free consumer uses prelude `Result` (a signature and `attempt`)
  against a dependency consumed from its `.bki`.
- An exported generic function whose body uses `attempt` without a `Result`
  import, instantiated by a source-free consumer that declares its own
  `Result`, yields the canonical Std.Kernel `Result` (PR1 holds through capsule
  instantiation).
- No first-party module still carries an import that the chosen idiom rule
  makes non-canonical.

## Tests

- Corpus run cases: attempt without an import, `Result` in an annotation
  without an import, explicit import, and a module with a user `Result`
  alongside `attempt`.
- Corpus fail cases: the type mismatch between a user `Result` and the
  canonical one, and a graph without Std.Kernel where the prelude is unavailable
  (if the research shows that case is reachable).
- F# tests: the source-free consumer, the imported user `Result` from another
  package, and the source-free generic `attempt` instantiation.

## Std use

Std modules that import `Result` only to spell it follow the idiom rule above,
and the slice migrates them. Std.Kernel, which declares `Result`, is unchanged.

## Adoption list

Empty.

## Documents and ledgers to update

- `language/modules-packages.md` (the prelude paragraph: exact availability and
  the shadowing rule, stated once for all prelude names).
- `language/failure.md` (`attempt` materializes the canonical `Result`).
- `status/language-capabilities.json`: the row that owns name resolution or
  typed failure, with executed evidence.
- `development/decision-log.md` F4: name this slice as landed.
- `roadmap/slices/DIAG-003.md` item 19: narrow it to the cases where SEM132
  still fires.
- `dogfood/bsum/PAIN-POINTS.md` row 16.

## Flagship use

bsum drops `import Std.Kernel.{Result};` from `src/main.buk` (PAIN-POINTS #16).
