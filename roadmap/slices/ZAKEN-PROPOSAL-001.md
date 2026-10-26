# ZAKEN-PROPOSAL-001: Zaken, a clean-break simple derivative of Buk (design proposal)

| Field | Value |
| --- | --- |
| Lane | Cross-lane (documents only; no Buk source, compiler or Std change) |
| Minimum review tier | B (harness computed from paths) |
| Depends on | Nothing landed; reads `language/`, `compiler/`, `std/`, `status/`, `roadmap/` as evidence |
| Unblocks | An owner decision: adopt, amend or reject the Zaken direction |
| Decisions | Proposed decision ZAKEN-001, stated in [10-migration-roadmap.md section 6](../../zaken/10-migration-roadmap.md); to be filed in [decision log](../../development/decision-log.md) on owner instruction; ratification is owner-only (irreversible public semantics) |
| Profile | foundation (`zaken/` Markdown and `zaken/presentation.html` are not docs-eligible paths) |
| Status | proposed (draft PR; do not land without owner ratification) |

## Goal

State, with evidence, what a simpler successor to Buk should be: Go/Zig-level
simplicity, a borrow checker with no user lifetimes, errors as first-class
citizens, Jai-level metaprogramming, Go-easy structured concurrency, a
batteries-included standard library, native performance, and tooling designed
for AI agents first. Buk itself is not changed.

## Why now

The owner judges Buk overdone: too much taken from Rust, too big a language,
tedious compiler development. The diagnosis in
[01-diagnosis.md](../../zaken/01-diagnosis.md) tests that judgement against the
repository's own numbers (compiler size, verification phases, S3 times,
borrow programme history, Std gaps, dogfood pain points).

## Scope

- `zaken/README.md` and `zaken/01-*.md` … `zaken/10-*.md`: diagnosis,
  principles, language, errors, metaprogramming, concurrency, standard
  library, compiler and tooling, comparison, migration and roadmap.
- `zaken/presentation.html`: one self-contained HTML presentation with code
  comparisons (Buk, Zaken, Rust, Zig, Go, C).
- This spec.

## Out of scope

- Any change to Buk semantics, compiler code, `lib/`, `tests/` or ledgers.
- A Zaken compiler, prototype or transpiler (a later slice, if ratified).
- Claiming any Zaken behavior as implemented or evidenced.

## Design notes and known code sites

Evidence owners read: [constitution](../../language/constitution.md),
[ownership](../../language/ownership.md), [borrowing](../../language/borrowing.md),
[failure](../../language/failure.md), [metaprogramming](../../language/metaprogramming.md),
[compiler architecture ledger](../../status/compiler-architecture.json),
[performance plan](../compiler-performance-plan.md),
[bsum pain points](../../dogfood/bsum/PAIN-POINTS.md).

## Acceptance

- Every claim about Buk cites a repository path an author opened.
- The keep / strip / defer matrix covers every major Buk mechanism.
- Metaprogramming is specified to at least Jai parity, with Buk Meta V2 and
  Zig `comptime` as the other reference points.
- `pwsh ./tools/buk.ps1 truth` passes (links and anchors).
- The HTML presentation opens standalone (no network, no build).

## Tests

None. This is a design proposal; no behavior changes. Verification is `truth`,
`git diff --check`, and opening the HTML file.

## Std use

None. The Zaken standard library is designed, not implemented.

## Adoption list

Empty.

## Documents and ledgers to update

None beyond scope. Ledgers are evidence of Buk today and stay untouched.

## Flagship use

`dogfood/bsum` is used as evidence (its pain points), not modified.
