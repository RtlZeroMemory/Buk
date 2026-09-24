# SYNTAX-ERGO-001: value `if`, value blocks, discard, fallible `Main`

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | none (MODULES-001 recommended first for lane order only) |
| Unblocks | cleaner Std/dogfood; removes `Ignore()` and helper-function workarounds |
| Decisions | D3, D7 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Ordinary value selection and discarding no longer needs workaround helpers.

## Why now

Implemented code is full of workarounds:
- `func Ignore() {}` (Rift, plus 30 test programs);
- `CollectAddItem` returning `true` only so a match arm can perform a side effect
  (`lib/Std.Kernel/src/kernel.buk:383-402`);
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
3. **Discard statement** `_ = expression;`. It is rejected when the value carries a
   MustDrop obligation, with a diagnostic naming the obligation. It is allowed for
   Copy and obligation-free values.
4. **`{}` as a Unit arm** in `match` and `catch` arms (verify the current
   admission; admit it where missing).
5. **Fallible `Main`** (D7): `export func Main(): i32 fails E` and
   `export func Main() fails E`.
   - An escaped failure runs all registered cleanup and writes one line to
     stderr: `error: <failure type name>`. After TEXT-001 it uses `Format`, if the
     failure type conforms.
   - The process exits with status 1.
   - Panic and Trap are unchanged.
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

- Value `if` typing:
  - mismatched branch types are rejected with expected and found types;
  - a missing `else` in value position is rejected;
  - a `Never` branch joins.
- Tail expressions:
  - accepted in value-position `if` branches and match-arm blocks;
  - rejected in statement blocks and function bodies (the existing
    explicit-return rule stays).
- Discard:
  - `_ = f();` works for Copy results;
  - rejected for MustDrop results;
  - side effects run exactly once.
- Fallible `Main`:
  - an escaped failure gives exit status 1 and the stderr line;
  - `use`/`defer` cleanup runs before exit (observable via stdout ordering);
  - success returns the `i32` status.
- Borrowing and ownership inside value branches behave like `match`: moves in one
  branch retire the binding on join, and loans end correctly.

## Tests

Corpus run/fail cases for each item, plus existing HIR/MIR verifier coverage for
the new shapes. Update `development/buk-code-standards.md` examples.

## Documents and ledgers to update

- `language/grammar.md` (productions), `language/control-patterns.md`,
  `language/syntax.md`;
- `language/source-ergonomics.md` §2 and §10 (remove value-if from the rejected
  list);
- `language/normal-buk.md`, `AI.md`, `development/buk-code-standards.md`;
- `status/language-capabilities.json` (row `lang.value-control`).

## Flagship use

Use value `if`, `_ =` and fallible `Main` in the flagship and in Rift/Weave.
