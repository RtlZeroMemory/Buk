# TEST-001: Buk test framework (`@test`, `bukc test`)

| Field | Value |
| --- | --- |
| Lane | S (with a small compiler part) |
| Minimum review tier | C (attribute vocabulary change) |
| Depends on | TEXT-001 (landed; messages), TEXT-DEBUG-001 (`Debug` for failure values; lane order) |
| Unblocks | tests written in Buk for Std and the flagship; less F# test scaffolding |
| Decisions | P2, P5 |
| Profile | stdlib-core |
| Status | queued (design gate on the attribute) |

## Goal

Buk code is tested in Buk: `@test` functions are discovered and run by
`bukc test <buk.toml>`, with readable failure messages. Std.Testing today is 19
lines (`ExpectEqual(i32, i32)`, `Expect(bool)`).

## Design gate (48-hour default)

- **Discovery.** Recommended: add `test` to the compiler-known structural
  attribute vocabulary (`language/syntax.md`), valid on a module-level
  `func Name() fails E` with no parameters. The alternative is waiting for
  user-declared attributes (Meta). The recommendation avoids blocking on Meta.
- **Harness.** Recommended: the compiler generates a test-runner entry for the
  package's `@test` functions in a separate executable. Tests run sequentially in
  one process; a Panic is contained per test through the existing containment
  boundary. If containment is not available per call, run each test as a separate
  process invocation with a `--run-test <name>` argument.

## Scope

- Std.Testing, with the surface of [testing](../../std/testing.md):
  - `Expect.Equal(expected, actual)` and `Expect.NotEqual(expected, actual)`
    (require `Eq` and `Debug`, TEXT-DEBUG-001), `Expect.True(condition)`,
    `Expect.False(condition)`, `Expect.Some(option)`, `Expect.None(option)` and
    `Expect.Fail(message)`. Whether `Expect` is a type with static functions or
    a module is decided in the design gate; the call spelling `Expect.Equal`
    is fixed;
  - the existing `ExpectEqual(i32, i32)` and `Expect(bool)` are deleted and
    their users migrated (greenfield);
  - failure is typed failure (`TestFailure`) carrying file:line of the call
    through a compiler-provided call-site location, if the gate admits it.
- `bukc test <buk.toml> [--filter <substring>] [--json]` prints pass/fail per
  test and exits nonzero on failure.
- The harness `test` command gains nothing new (the corpus runner may call
  `bukc test` for `// corpus: test` files).

## Acceptance

- Discovered tests run.
- A failing expectation reports its message and location.
- A Panic in one test does not stop the others (or is reported as that test's
  failure).
- `--filter` works.
- `@test` on an invalid signature is rejected.

## Tests

Corpus `test` cases; F# tests for discovery and for the runner.

## Std use

Std's own behavior tests (Kernel conversions, text output, collections) can be
written as `@test` functions in Buk; this slice converts at least the Std.Testing
self-tests.

## Adoption list

None yet.

## Documents and ledgers to update

`std/testing.md`, `language/syntax.md` (attribute vocabulary),
`status/stdlib-capabilities.json`.

## Flagship use

Flagship unit tests are written in Buk.

## Meta adoption owner

Era 2 META-DISCOVERY-001 replaces compiler-specific discovery and the temporary
structural marker with ordinary typed Testing.Test metadata and a reflective
runner. The final tests are internal in test-only modules and private marked
tests diagnose, with no privileged access through reflection. It migrates
first-party tests atomically and proves equivalent test
results, Panic containment, filters, JSON and caller locations. This future
replacement does not delay the useful Era 1 framework.
