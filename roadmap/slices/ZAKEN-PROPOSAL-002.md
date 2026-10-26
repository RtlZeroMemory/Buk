# ZAKEN-PROPOSAL-002: Zaken, a simpler memory-safe successor to Buk (independent design proposal)

| Field | Value |
| --- | --- |
| Lane | Cross-lane (documents only; no Buk source, compiler, Std, test or ledger change) |
| Minimum review tier | Computed by the harness from paths; the proposal itself was reviewed adversarially (see `zaken/proposal-002/README.md`, "How this proposal was made") |
| Depends on | Nothing; reads `language/`, `compiler/`, `std/`, `status/`, `roadmap/`, `src/`, `lib/`, `dogfood/` and the October 2026 borrow audit as evidence |
| Relation to other work | Independent of [PR #87](https://github.com/RtlZeroMemory/Buk/pull/87) (ZAKEN-PROPOSAL-001). Written without reading it; its differences are listed in `zaken/proposal-002/14-comparison.md` §6 |
| Unblocks | An owner decision: adopt, amend or reject the Zaken direction and the pre-implementation prototypes in `zaken/proposal-002/16-roadmap.md` |
| Decisions | None filed. The proposal names the decisions it asks the owner to make (`zaken/proposal-002/17-open-questions.md`); none is ratified by this slice |
| Status | proposed (draft PR; not for landing until the owner reviews it) |

## Goal

Determine, with evidence, what of Buk should survive into a simpler language
(Zaken). Then specify that language in enough detail to judge whether it is
coherent and buildable. It must be memory-safe without lifetime annotations and
fast to compile, with first-class errors, Go-easy concurrency, accessible
metaprogramming, a large standard library and agent-first tooling. Deliver it as
a written proposal and a self-contained HTML presentation. Buk itself is not
changed.

## Scope

- `zaken/proposal-002/README.md`: the executive summary, the reading guide and
  how the proposal was made.
- `zaken/proposal-002/01-*.md` … `17-*.md`: sections B–R of the owner's brief.
- `zaken/proposal-002/research/`: the research reports the proposal cites.
- `zaken/proposal-002/presentation.html`: one self-contained HTML presentation
  that works offline.
- This spec.

## Out of scope

- Any change to Buk semantics, the compiler, `lib/`, `tests/` or the ledgers.
- A Zaken compiler or a production prototype. The roadmap names the
  validation prototypes that must come first.
- Claiming any Zaken behavior as implemented or measured.

## Acceptance

- Every claim about Buk cites a repository path; every external claim cites a
  source or is marked as recalled.
- Every code block is labelled: Buk as it compiles today, cemented Buk design,
  another language, or Zaken proposal.
- Every simplification lists what users lose and what replaces it.
- The open questions name the experiment that would settle each one.
- The HTML presentation opens standalone (no network, no build).

## Tests

None. This is a design proposal. Verification is link checking, `git diff --check` and opening the HTML file.
