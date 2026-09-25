# OWNER-RULINGS-001: record and apply the owner's rulings on the wave-2 decision list

| Field | Value |
| --- | --- |
| Lane | none (coordinator documentation slice) |
| Minimum review tier | C (language and Std owner documents change) |
| Depends on | WAVE2-CLOSE-001 (landed) |
| Unblocks | MEMORY-SAFETY-001 and every slice whose spec a ruling changed: they now implement the ruled design |
| Decisions | OG1, OD1–OD10, OC1–OC13 (recorded by this slice) |
| Profile | docs |
| Status | landed |

## Goal

The owner's rulings of 25 September 2026 on the wave-2 decision list (open
choices D1–D10, delegated choices C1–C13, eleven required amendments) are
recorded in the decision log, and every canonical owner document and slice
specification they affect states the ruled design before any dependent
implementation starts. Accepted design, implemented behavior and executed
evidence stay separate: this slice changes no code, no ledger and no evidence.

## Why now

The owner directed: "Update the canonical owner documents and slice
specifications before dependent implementation." MEMORY-SAFETY-001 runs first
in the next wave and implements five of the rulings (OD1, OD2, OD3, OC3, OC4).

## Scope

Documentation only, within the docs-eligible paths:

- `development/decision-log.md`: a new section with one row per ruling (OG1
  for the owner's general rule, OD1–OD10 for D1–D10, OC1–OC13 for C1–C13;
  new IDs because D1–D12 already name the 2026-09-24 decisions), and the
  status of every affected earlier entry updated.
- The slice specs each ruling names.
- The canonical owner documents, stating the accepted rules as semantics.
- The roadmap's wave note, CONTEXT.md and the agent workflow (process
  rulings).

## Out of scope

- `status/*.json` (no capability or evidence claim changes), `.claude/`,
  `tools/`, `src/`, `tests/`, `lib/`, `dogfood/`.
- The agent permission configuration (OD10 leaves it to the owner).
- CP6: not on the owner's list (C5 covered CP4 and CP5 only); it stays
  "decided under the owner's delegation" and is open for the owner.

## What changed, per ruling

| Ruling | Amendment | Decision-log row | Specs | Owner documents |
| --- | --- | --- | --- | --- |
| D1 (a) | 1 | OD1; MS2 and VS5 amended | SEQUENCED-LEND-001 (design, full matrix), MEMORY-SAFETY-001 | `language/ownership.md` |
| D2 (a) | 2 | OD2 | VIEW-WRITE-001 (decided design, matrix), MEMORY-SAFETY-001 | `language/arrays.md`, `language/borrowing.md` |
| D3 (a) | 3 | OD3 | IFACE-BORROW-RESULT-001, MEMORY-SAFETY-001 | `language/borrowing.md` |
| D4 (a) | 4 | OD4 | COMPILER-CACHE-001 (trust model, key storage, lifecycle, matrix; gate closed) | `compiler/incremental-compilation.md`, `compiler/projection-interface.md` |
| D5 (a) | none | OD5 | GENERIC-IFACE-001 (gate closed) | `language/generics-interfaces.md` |
| D6 (a), corrected | 5 | OD6; SK1 annotated | STD-COLLECT-001 (use/Take contract, failure matrix) | `language/iteration.md`, `std/collections.md` |
| D7 (a) | 6 | OD7 | TEXT-DEBUG-001 (exact escaping, round-trip tests) | `std/formatting.md` |
| D8 (a) | 6 | OD8; F4 annotated | PRELUDE-RESULT-001 | `language/modules-packages.md` |
| D9 (a) | 11 | OD9; MS1 annotated | MEMORY-SAFETY-001 | `roadmap/roadmap.md`, `CONTEXT.md` |
| D10 narrow (a) | 11 | OD10 | none | `development/agent-workflow.md`, `CONTEXT.md` |
| C1 | none | OC1; PR1 ratified | PRELUDE-RESULT-001 | none |
| C2 | none | OC2; SP1–SP3 ratified | none | none |
| C3 | 7 | OC3; VS2 and VS3 amended | new CALLABLE-BORROW-CONTRACT-001 (MEMORY-SAFETY-001 item 11, M5) | `language/callables.md`, `language/ownership.md` |
| C4 | 1 | OC4; VS5 amended | SEQUENCED-LEND-001 | `language/ownership.md` |
| C5 | 8 | OC5; CP4 and CP5 amended | MODULES-NAMESPACE-001 | `language/generics-interfaces.md`, `language/modules-packages.md` |
| C6 | none | OC6; CP3 ratified | none | none |
| C7 | 8 | OC7; M9, M8, M10 and MD6 amended | MODULES-NAMESPACE-001 (the leak regression, identity-without-name cases) | `language/modules-packages.md` |
| C8 | 9 | OC8; SI1–SI6 ratified, SI3 and SI3b amended | OWNER-REPLACE-001, MEMORY-SAFETY-001 | `std/platform-io.md` |
| C9 | none | OC9; SK2 ratified | none | none |
| C10 | 9 | OC10; F2 annotated | TEXT-CONST-001 (hash acceptance corrected) | `compiler/incremental-compilation.md` |
| C11 | 10 | OC11; F3 annotated | GRANT-SCOPE-001 | `compiler/services-tooling.md` |
| C12 | 10 | OC12; CC1 amended | COMPILER-CACHE-001 | `compiler/projection-interface.md` |
| C13 | 11 | OC13; SB6a ratified | none | `roadmap/roadmap.md` |
| General rule | all | OG1 | MEMORY-SAFETY-001 and every spec above cites it | none |

Readings approved by the coordinator where the ruling left a detail open:
- OD2: `Get()` only for Copy payloads; `Set` only for obligation-free old
  values; `Replace(take value): T` for obligation-bearing payloads.
- OD7: the fixed escape list that consults no Unicode tables.
- CP6 is not covered by C5 and stays open for the owner.

Readings the writer made while fixing round-1 review findings (listed for the
owner):
- OD2: compile-time bounds diagnostics need an extent fixed by the type,
  never an optimizer proof. The receiver mode of `Set` and `Replace` is not
  decided here: review found that the canonical documents disagree on whether
  passing a write token by Look is an exclusive reborrow, so it is the
  proposed entry OD2a (recommended: Look receiver with that rule), which waits
  for the owner before VIEW-WRITE-001 implements it.
- OD1/OC4: the conflict rule is independent of argument order (an earlier
  `change` of the lent place conflicts too).
- OC3: the environment dependency of an incomplete callable contract carries
  the invocation's authority (exclusive for a Change invocation).
- OD6: `language/ownership.md` states that a callee's cleanup registration of
  its taken owner is a verified Discharged disposition, which the ruling's
  "existing cleanup/Discharge mechanisms" relies on; how one generic body
  selects the mechanism is a design gate inside STD-COLLECT-001 whose public
  choice waits for owner ratification.
- MEMORY-SAFETY-001 item 11 was placed in M5 by the coordinator; the MS1 row
  records the extension.

## Acceptance

- Every D1–D10 and C1–C13 ruling and every amendment has a decision-log row
  and is reflected in its implementing spec and owner document.
- Normative documents state semantics only: no ticket IDs, dates or delivery
  claims were added to `language/`, `std/` or `compiler/` text beyond the
  existing ones, and no text claims that an accepted rule is implemented.
- `pwsh ./tools/buk.ps1 truth` passes; `validate -Profile docs` passes.

## Tests

None beyond `truth` and `diff-check` (documentation only).

## Documents and ledgers to update

Listed above. No ledger changes.

## Flagship use

None.
