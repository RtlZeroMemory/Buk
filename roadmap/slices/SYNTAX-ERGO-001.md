# SYNTAX-ERGO-001: value `if`, value blocks, discard, fallible `Main`

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | none (follows PRELUDE-RESULT-001 in lane L1, for lane order only) |
| Unblocks | cleaner Std/dogfood; removes `Ignore()` and helper-function workarounds |
| Decisions | D3, D7, D-2026-10-07-12, D-2026-10-07-15, D-2026-10-07-18, D-2026-10-07-24 |
| Profile | stdlib-core |
| Status | landed (PR67, bundle SYNTAX-ERGO-001) |

## Goal

Ordinary value selection and discarding no longer needs workaround helpers.

## Why now

Implemented code is full of workarounds:
- `func Ignore() {}` (Rift, plus 30 test programs);
- `CollectAddItem` returning `true` only so a match arm can perform a side effect
  (`CollectAddItem` in `lib/Std.Kernel/src/kernel.buk`);
- `let ignored = …`;
- nested match pyramids.

Every line written before this lands must be migrated later.

## Scope

1. **`if` expression**:
   - `let x = if c { a } else { b };`, with an `else if` chain.
   - Both branches must produce the same type, and `Never` joins.
   - `else` is mandatory in value position.
   - `is` bindings in the condition are visible only in the then-branch.
2. **Tail expressions in value-position blocks.** A block that is a branch of a
   value `if` or a `match` arm body in value position may end with an expression
   without a semicolon; that expression is the block's value. Statement-position
   blocks still reject tail expressions (no general tail-valued blocks).
3. **Discard statement** `_ = expression;`. It is rejected unless the value's
   type is proven free of MustDrop obligations, with a diagnostic naming the
   obligation. It is allowed for Copy and obligation-free values. Generic `T`
   follows the ratified BF-G3 model: an unbounded `T` admits only arguments
   without cleanup obligations and may be discarded; `requires T: MustDrop`
   is rejected; a Look `T` stays borrowed (GC4). (Amended by PR67 review
   finding P6: the earlier "unknown T is rejected" wording contradicted BF-G3.)
4. **`{}` as a Unit arm** in `match` and `catch` arms (verify the current
   admission; admit it where missing).
5. **Fallible `Main`** (D7): `export func Main(): i32 fails E` and
   `export func Main() fails E`.
   - Success: the `i32` form exits with the returned status; the Unit form
     exits with status 0.
   - An escaped failure runs all of `Main`'s registered `use`/`defer` cleanup
     as it leaves `Main` (the ordinary controlled-exit order), then startup
     writes `error: <failure type name>` and a newline to stderr, or uses the
     canonical DisplayFormat conformance and ErrorOutput sink under D18 below.
   - Startup owns the escaped failure value. If its type is obligation-free,
     nothing more happens. If it is MustDrop, startup discharges it exactly once
     through its type's `@cleanup` role, after the stderr line and before exit.
     A `Main` whose failure type is MustDrop without a `@cleanup` role is
     rejected at its declaration; the diagnostic names the failure type and
     suggests catching and discharging the failure inside `Main`.
   - The process exits with status 1.
   - Panic and Trap are unchanged.
   - D18: select actual `Std.Kernel.Format.DisplayFormat.Display` through
     ordinary nominal conformance, generic instantiation and verified calls.
     Use `Std.Platform.ErrorOutput.Standard` from the already declared graph;
     neither manifests nor source imports are added by startup. A selected
     conformance without Platform is a located Main diagnostic suggesting the
     dependency or handling the failure in Main. Without the canonical
     protocol/conformance, type-name reporting needs no Platform. Write the
     prefix, Display with Look on the original error, and a newline on success.
     Do not buffer, allocate or sanitize user output. Typed sink failure stops
     the attempt and disposes its error normally, without recursion or retry.
     Arm original cleanup before formatting so Panic uses ordinary cleanup;
     Trap remains fatal without cleanup. Discharge the escaped error once after
     normal/write-failure reporting and exit 1.
6. Migrate first-party Buk:
   - remove `Ignore()`, `let ignored =`, `CollectAddItem`-style helpers;
   - convert Rift's match pyramid to `is not`;
   - adopt `if` expressions where clearer.

   The canonical-fix rewrites in `language/source-ergonomics.md` §2.1 stay
   valid.

## Out of scope

`if let`, `while let`, `let else` and guard statements (still rejected; `is not`
covers early exit). Ternary operators. A general tail-valued block.

## Design notes and known code sites

- **Parser:** `src/Buk.SourceSyntax/Syntax.fs`, the expression layer (`parseCore`).
  Today `let v = if …` produces cascading `SYN019`/`SYN013`.
- **Binder:** `src/Buk.Semantics/Binding/BodyBinding.fs` (`bindExpressionCore`).
  Value `if` should reuse the existing `match` join/typing path.
- **Lowering and verification:**
  - HIR/MIR lowering of `if` already exists for statements. The value form needs
    a result place, which can mirror how `match` values lower.
  - Verifiers: add value-if to HIR expression verification and MIR flow as the
    same shape as match.
- **Fallible Main:** startup lowering (`LlvmStartup.fs`, `Buk.Codegen` runtime
  plan) currently maps an uncontained Panic to process status. Add the typed
  failure edge at the same boundary.

## Acceptance

The canonical cases come from `language/control-patterns.md` ("Conditional
expressions and value blocks") plus the D7 rules above.

- Value `if` typing:
  - mismatched branch types are rejected with expected and found types;
  - a missing `else` in value position is rejected, and so is a malformed
    `else` (no block after it);
  - a `Never` branch joins;
  - contextual expected types reach every branch: `.Case` in a branch resolves
    against the expected type (`let x: Option[i32] = if c { .None } else { .Some(1) };`),
    and without outer context the branches anchor exactly as match arms do.
- Evaluation:
  - the condition is evaluated once and only the selected branch runs,
    including along an `else if` chain (observable side-effect traces);
  - a failing call inside a branch propagates through the single direct `From`
    exactly as in a match arm, with no new conversion;
  - `await` in the condition and in a branch of a suspending body behaves as
    in a match subject and arm, including loans held across the suspension.
- Postfix and `catch` scope:
  - a postfix member call or an outer `catch` after the final brace of an
    `if`/`else if`/`else` chain applies to the whole chain;
  - a `catch` inside one branch stays local to that branch.
- Tail expressions:
  - accepted in value-position `if` branches and match-arm blocks;
  - rejected in statement blocks and function bodies (the existing
    explicit-return rule stays).
- Discard:
  - `_ = f();` works for Copy results;
  - rejected for MustDrop results;
  - accepted for an unbounded generic `T` and rejected for `requires T:
    MustDrop` (BF-G3);
  - side effects run exactly once.
- Fallible `Main`:
  - an escaped failure gives exit status 1 and the stderr line;
  - `use`/`defer` cleanup runs before exit (observable via stdout ordering);
  - success returns the `i32` status; a Unit `Main() fails E` exits with 0;
  - an escaped MustDrop failure with a `@cleanup` role is discharged exactly
    once, after `Main`'s own cleanup and the stderr line (native trace of the
    cleanup count and order);
  - `Main` declaring a MustDrop failure type without a `@cleanup` role is
    rejected at the declaration.
- Borrowing and ownership inside value branches behave like `match`: moves in one
  branch retire the binding on join, partial Take cleanup runs on every exit,
  loans end correctly and an escaping loan is rejected.
- Source-free contract equality: a public function written with value `if` has
  the same projected contract and public hash as its `match` equivalent, and a
  source-deleted consumer of it builds and runs.
- Formatter idempotence for the new forms is checked when FORMAT-001's formatter
  exists; until then it is a recorded obligation of FORMAT-001.

## Tests

Corpus run/fail cases for each item, plus existing HIR/MIR verifier coverage for
the new shapes. Update `development/buk-code-standards.md` examples.

## Documents and ledgers to update

- `language/grammar.md` (productions), `language/control-patterns.md`,
  `language/syntax.md`;
- `language/modules-packages.md` (executable entry: the fallible `Main` rules
  above);
- `language/source-ergonomics.md` §2 and §10 (remove value-if from the rejected
  list);
- `language/normal-buk.md`, `AI.md`, `development/buk-code-standards.md`;
- `status/language-capabilities.json`: add a new row `lang.value-control`
  (implemented with evidence tests when this slice lands).

## Flagship use

Use value `if`, `_ =` and arm blocks where they clarify the flagship and
Rift/Weave. D-2026-10-07-24 preserves each application's explicit Main catches,
stderr policy and chosen exit mappings. Catching and reporting inside Main is
ordinary Buk; do not add an artificial `fails E` declaration to a fully handled
Main. Qualify actual escaping fallible Main with the dedicated native startup
matrix, including D7/D18 success, failure, formatting and cleanup behavior.

Flagship feedback (FLAGSHIP-001, bsum pain point 12), for this slice's design
gate: bsum needed statement-position block arms such as
`.Err(error) => { Report(error); failed = true; },` and
`.Help => { return .Help; },`. D3 admits value-position blocks and `{}` Unit
arms; decide whether a statement-position arm may be a statement block (it
would remove bsum's sequence of `is` tests in `Parse` and `Summarize`), and
record the answer in the decision log.
