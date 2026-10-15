# TRY-MARKER-001: visible failure propagation with `try`

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | SYNTAX-ERGO-001 (lane order); the diagnostics slices (DIAG-002 landed, DIAG-003) are helpful, not required (roadmap table) |
| Unblocks | readable failure paths; failure-site tooling becomes optional polish |
| Decisions | D1 |
| Profile | stdlib-core |
| Status | landed (PR70, bundle ERROR-COMPOSE-001, with the [ERA1 integration](ERA1-INTEGRATION-001.md)) |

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
- A `for` loop whose iterator's `Next` can fail is marked `try for`
  (`try await for` for the async form). The marker covers only the loop's own
  `Next` edges, not its body. CAN019 inserts it, and CAN020 removes it over a
  `Next` proven `fails Never` (decision EI-TRY-FOR, decided by the owner on
  8 October 2026, during ERA1-INTEGRATION-001).
- Edge rules stated in `language/failure.md` (decision D12, ratified by the
  owner):
  - `try f()` where `f(): Result[A, E1] fails E2` covers the call's failure
    edge only: it propagates E2 and yields the `Result[A, E1]`. Re-entering the
    Result needs a second `try`: `try (try f())`. `try` re-enters a `Result`
    only when its operand has no failure edge;
  - a `try` whose operand has no failure edge and is not a `Result` is
    redundant and gets a canonical-fix warning that removes it;
  - `try` inside a closure body propagates to the closure's own callable
    failure contract, never to the enclosing function.
- Resolve these in the design gate and state the results in
  `language/failure.md`:
  - whether `try` is required for `fail` inside `catch` arms (recommended:
    not required; `fail` is itself explicit);
  - whether generic callees with `fails Never` require it (they must not);
  - whether redundancy is judged before or after generic substitution
    (recommended: before, on the contract visible at the call site, so a `try`
    over a call whose failure type is a generic parameter is never redundant).

## Scope

Design gate settled by D-2026-10-07-13: explicit fail marks its originating edge,
including in catch arms, while calls computing its operand obey the ordinary
marker rule. A selected contract proven fails Never at body checking needs no
try. Judge redundancy on the visible selected contract at body/template checking;
an unresolved generic failure parameter stays potentially failing and later
Never substitution introduces no new warning. D12's re-entry and closure rules
remain unchanged.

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
  it, but note it recompiles the whole program per candidate (a fresh
  `CompilerSession` per candidate in `authenticatedIteratorRelationFixes` and
  `authenticatedBodyRelationFixes`). Batch the fixes.
- **Embedded test sources:** 1,800+ Buk programs are embedded in F# test strings.
  Migrate them by parsing each embedded program with the compiler's parser,
  applying the fixes and writing the result back. Never use a regex over F#.

## Acceptance

- Missing `try` is rejected, and the fix-it inserts it at the right place.
- One `try` covers nested calls.
- `try` on a `Result` still consumes non-Copy results (existing rule).
- `try` inside a `catch` arm, `try await`, and `try` in a value `if` all behave
  as specified.
- `try f()` on `f(): Result[A, E1] fails E2` propagates only E2 and yields the
  Result; `try (try f())` propagates both; a single `try` never re-enters the
  Result (run cases for each failure and the success path).
- A redundant `try` (no failure edge, not a Result) produces the canonical-fix
  warning, and the fix removes it without changing behavior; a `try` over a
  generic-parameter failure type produces no warning.
- A `try` inside a closure body makes the closure's callable contract fallible;
  the enclosing function needs its own `try` (or `catch`/`attempt`) where it
  calls the closure, and a missing one is rejected.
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
- `AI.md`, `language/normal-buk.md`, `development/buk-code-standards.md`;
- `status/language-capabilities.json`: add a new row (state `implemented` with
  evidence tests when this slice lands). It landed as `lang.try-marker`; this spec
  called it `lang.visible-failure-propagation` at design time (ERA1 final review
  s4-F6). The language
  documents switch from "current source propagates without the marker" to the
  marked form when this row is implemented.

## Flagship use

The whole flagship is migrated in the same publication.
