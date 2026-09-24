# TRY-MARKER-001: visible failure propagation with `try`

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | SYNTAX-ERGO-001 (lane order), DIAG-002 (fix-it infrastructure helps) |
| Unblocks | readable failure paths; failure-site tooling becomes optional polish |
| Decisions | D1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Every point where typed failure can leave the current function is visible in the
source. Buk already marks mutation (`change`), transfer (`take`) and suspension
(`await`). Failure propagation becomes the fourth visible effect.

## Semantics (normative after this slice)

- `try <expression>` propagates any typed failure produced while evaluating the
  operand, using the existing single direct `From` conversion rule. The operand
  may be:
  - a call with a failure edge;
  - an expression containing such calls (one `try` covers every failing call in
    its operand, as in Swift);
  - a `Result` value, which is the existing meaning of `try`.
- A failing call whose failure is neither handled (`catch`), materialized
  (`attempt`) nor covered by an enclosing `try` is rejected. The diagnostic has a
  machine-applicable fix that inserts `try`.
- `catch` and `attempt` are unchanged and need no `try`.
- Precedence:
  - `try` is a prefix operator binding like unary operators;
  - `try f() catch { … }` means `try (f() catch { … })`, and a failure newly
    raised inside the catch arms propagates;
  - `try await op` awaits and then propagates;
  - `await try` is rejected as meaningless.
- Resolve both of these in the design gate and state the results in
  `language/failure.md`:
  - whether `try` is required for `fail` inside `catch` arms (recommended:
    not required; `fail` is itself explicit);
  - whether generic callees with `fails Never` require it (they must not).

## Scope

Parser, binder rule and diagnostic with a fix-it, `bukc fix` (or the existing
canonical-fix service) applying fixes to a package. Migrate all first-party Buk:
- `lib/`, `dogfood/` and `tests/fixtures/`;
- corpus files;
- Buk sources embedded in F# test strings. Write a one-off migration script and
  commit its output; do not keep a dual mode.

Land the rule as an error in the same publication (greenfield: no permanent
warning mode).

## Out of scope

`?` punctuation. Option propagation (Option is data and never joins failure).

## Design notes and known code sites

- **Propagation eligibility** lives in the binder's call typing
  (`src/Buk.Semantics/Binding/BodyBinding.fs`, call paths) and in function
  summaries (`FunctionSummaries.fs`).
- **Fix-its:** `src/Buk.Compiler/CanonicalFixes.fs` hosts canonical fixes. Reuse
  it, but note it recompiles the whole program per candidate
  (`CanonicalFixes.fs:439,509`). Batch the fixes.
- **Embedded test sources:** 1,800+ Buk programs are embedded in F# test strings.
  Migrate them by parsing each embedded program with the compiler's parser,
  applying the fixes and writing the result back. Never use a regex over F#.

## Acceptance

- Missing `try` is rejected, and the fix-it inserts it at the right place.
- One `try` covers nested calls.
- `try` on a `Result` still consumes non-Copy results (existing rule).
- `try` inside a `catch` arm, `try await`, and `try` in a value `if` all behave
  as specified.
- A private helper with inferred failure type still works.
- Source-free consumers: `.bki` needs no change, because `try` is call-site only.
  Verify that imported failing functions require `try` too.

## Tests

- Corpus fail cases (missing `try`, `await try`) and run cases.
- A migration check that every embedded test program still parses.

## Documents and ledgers to update

- `language/failure.md` (normative rewrite of the propagation paragraph);
- `language/constitution.md` (visible failure edges);
- `language/syntax.md`, `language/grammar.md`;
- `AI.md`, `language/normal-buk.md`, `development/buk-code-standards.md`.

## Flagship use

The whole flagship is migrated in the same publication.
