# FORMAT-001: land the Buk formatter

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; nothing else |
| Unblocks | DOC-LINT-001; STD-QUALIFY-001 M4 (checked documentation); uniform first-party style, agent edits without style churn |
| Decisions | D8 |
| Profile | stdlib-core |
| Status | queued (existing branch) |

## Goal

The existing formatter work (`codex/tool-format-001` at a314e9d: "Add Buk.Format
production formatter with bukfmt and bukc format", about 4K lines, based on
f5330a9) is rebased onto current `origin/main`, reviewed and landed.

## Scope

- Rebase onto current main. It is based on S12, so the name-first syntax is
  already present. Resolve harness conflicts (`tools/buk.ps1`).
- Format all first-party Buk (`lib/`, `dogfood/`, `tests/fixtures/`,
  `tests/corpus/`) in the same publication. Add a `format -Check` step for Buk
  sources to the harness.
- Idempotence and round-trip tests: format(format(x)) = format(x) and the parse
  tree is unchanged.

## Acceptance

- Idempotent on the whole repository.
- Idempotent on every syntax form admitted before it lands, including value
  `if`, value-position blocks and `_ =` if SYNTAX-ERGO-001 landed first (that
  slice records formatter idempotence as this slice's obligation).
- Comments preserved.
- A syntax-error file is left unchanged with a diagnostic.

## Documents and ledgers to update

`development/buk-code-standards.md` (formatter is authoritative for layout),
`compiler/services-tooling.md`.
