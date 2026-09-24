# STD-ARCH-001: Std architecture and de-shimming program (records)

| Field | Value |
| --- | --- |
| Lane | S (documentation, specs and ledgers only) |
| Minimum review tier | C (`std/` and `language/` documents, `status/compiler-primitives.json`) |
| Depends on | TEXT-001, MODULES-001 (their review residuals are folded in) |
| Unblocks | STD-KERNEL-001, lane M, and the ordering of lanes G, C, S and H below |
| Decisions | SB1–SB15 (recorded here), SB6a (proposed correction from review), T4 (figure corrected) |
| Profile | stdlib-core |
| Status | landed |

## Goal

Record the owner-approved Std modernization and de-shimming program (decisions
SB1–SB15) and make the documents, specs, lanes and ledgers agree with it. No
compiler, `lib/` source or test changes.

## Scope

- Decision log: SB1–SB15 with rationale and implementing slices; decision T4's
  measurement figures corrected to the TEXT-001 tables.
- `std/package-architecture.md` rewritten to SB3, SB4 and SB14, with a table of
  today's differences and their owning slices.
- `std/foundation-api.md`: byte views are `Span[u8]` (no `ByteSpan` type), the
  `Std.Thread` declarations match the package (no `Thread` type), the `ToOwned`
  protocol shape, and `CString.ToOwned` against `NativePathArg.Copy`. The same
  `ByteSpan` spelling is corrected where other `std/` and `language/`
  documents used it.
- `roadmap/stdlib-modernization-plan.md` and `roadmap/stdlib-milestones.md`
  moved to `roadmap/history/` (both predate D5 and D9), with inbound links
  updated.
- Spec alignments: STRING-001 (ByteLength, SliceBytes, immutable String,
  StringBuilder appends), HASHMAP-001 (`Add` fails on a duplicate, `Set`
  replaces), INTERP-001 (`String.Format` is the only materializer), TEST-001
  (`Expect.Equal`).
- New specs: DECL-VIEWS-001 (replaces the working name STD-BUILTIN-DECL-001),
  DECL-CONTAINERS-001, ALLOC-PROTOCOL-001, STD-KERNEL-001, STD-SYS-001,
  STD-PLATFORM-001, SYSTEM-ALLOC-001, STD-TIME-001, STD-RUNTIME-001,
  MIGRATE-HEAP-002, STD-LINT-001, RELATION-SOURCE-001, DEBUG-INFO-001, and
  for the previously unowned gaps UNICODE-001, BYTES-001, CELL-001, QUEUE-001
  and STDIN-001.
- Lanes: the new lane M (Std system layer); the L1, G, C, S and H orders; the
  cross-lane rows; CONTEXT.md; the slice template's "Std use" and "Adoption
  list" sections (SB8).
- Process text: the SB7 migration rule and idiom gate in
  `development/agent-workflow.md`; SB6, SB8 and SB15 in both buk-stdlib skills.
- Ledgers: `std.memory` is implemented, not validated, until Arena exists;
  honest Runtime evidence; designed rows for parse, hash, json and testing;
  the SB13 `deShim` dispositions in `status/compiler-primitives.json`; the
  VIEW-SELF-COPY-001 blocker on `lang.borrow-core`; the project's next goals.
- Small spec edits: a MODULES-003 regression for generic interface methods
  declared in a non-primary module, the `Range` import in VIEW-SELF-COPY-001's
  regression, COMPILER-CACHE-001's import-once part first.

## Out of scope

Implementing any of the recorded decisions.

## Acceptance

- `truth` passes (ledgers and Markdown links).
- The primitive inventory test passes with the new `deShim` blocks.
- Every lane order in the roadmap agrees with the slice README, CONTEXT.md and
  each spec's "Depends on" field.

## Tests

`CompilerPrimitiveInventoryTests`; `truth`.

## Std use

None (records only).

## Adoption list

None.

## Documents and ledgers to update

Listed in Scope.

## Flagship use

None.
