# DOC-LINT-001: parser-checked documentation and a clean normative spec

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (normative language documents) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; FORMAT-001 (reuses its parser entry) |
| Unblocks | STD-QUALIFY-001 M4 (checked documentation); trustworthy specification examples |
| Decisions | D8, SB9 |
| Profile | foundation |
| Status | queued |

## Goal

Every ```` ```buk ```` block in `language/`, `std/` and `compiler/` either parses
with the real parser or is explicitly marked as designed-but-unadmitted syntax.
Normative documents contain semantics only.

## Scope

- `buk.ps1 doc-lint`: extract fenced `buk` blocks and parse each with the
  production parser. A block may carry an info-string marker `buk designed`
  (future syntax) or `buk rejected` (an example of rejected source, which must
  fail to parse or bind). Run it in S3 for `language/`, `std/`, `compiler/`,
  `AI.md` and `development/buk-code-standards.md`.
- Code blocks in `std/*.md` must also compile against `lib/` (bind with the
  Std packages in scope), unless marked `buk designed` (SB9).
- Mechanical cleanup:
  - move ticket IDs, dates, slice numbers and evidence prose out of `language/*.md`
    into `roadmap/history/` rationale notes, leaving a link at most;
  - add `language/glossary.md` with one meaning per term (authority, projection,
    admission, materialize, discharge, …).
- Fix the contradictions listed in the 2026-09-24 assessment §3 (A10) that the
  reconciliation did not already fix.

## Acceptance

- `doc-lint` is green.
- No ticket, slice or decision identifiers and no dates remain in
  `language/*.md` outside links. The check matches at least:
  - `S\d\d` (publication slice numbers);
  - `[A-Z]+(-[A-Z]+)*-\d{3}` (capability ticket and slice IDs such as
    `CORE-RANGE-001` or `SYNTAX-ERGO-001`);
  - `\bD\d+\b` (decision references);
  - ISO dates.

  A match inside a Markdown link's text or target is allowed, so a normative
  document may keep one link to its decision-log entry whose text is, for
  example, "decision D3". The check reports every other match with file and
  line, and a seeded violation of each pattern fails it.
- The glossary exists and is linked from the constitution.

## Documents and ledgers to update

`language/*`, `std/*`, `development/validation-policy.md`.
