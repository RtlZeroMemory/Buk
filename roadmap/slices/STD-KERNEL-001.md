# STD-KERNEL-001: Kernel and Memory structure

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | TEXT-001 (landed) |
| Unblocks | TEXT-DEBUG-001 and the rest of lane S (smaller modules to change); DECL-CONTAINERS-001 (no Kernel→Memory cycle once List is declared in Std.Memory) |
| Decisions | SB2, SB5, SB14, D5, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Std.Kernel and Std.Memory get the structure SB2, SB5 and SB14 describe, with
behavior unchanged. This slice is structure-only: every program that builds
today builds and runs identically afterwards.

## Why now

Kernel is one 1,817-line module and Memory one module. About half of Kernel is
154 conformance blocks, many repeating one pattern per width pair. Kernel's
`Iterator.Collect` builds a `List` (`CollectIntoList`). List is a compiler
builtin today, but once DECL-CONTAINERS-001 declares it in Std.Memory that
becomes a Kernel→Memory cycle, which would also block MIGRATE-HEAP-001.
Every later lane-S slice edits these files, so the structure should be settled
first.

## Scope

- **Module split.** Split Kernel and Memory into modules by concern. Canonical
  declarations that the compiler authenticates by identity (the
  semantic-support types, protocols and atomic vocabulary listed in
  `status/compiler-primitives.json`) stay in the root modules `Std.Kernel` and
  `Std.Memory`, because their identity names the module. Memory's modules
  follow SB14 (`Std.Memory.Allocators`, `Std.Memory.Collections`,
  `Std.Memory.Text`, `Std.Memory.Storage`) as far as their content exists.
  Imports name the owning module; no re-exports.
- **Generated scalars (SB5).** A checked-in generator produces the Eq, Ord,
  From, TryFrom and C-bridge conformance families into the generated module
  `Std.Kernel.Scalars`. The generator lives under `tools/` or `lib/` (the
  slice decides) and is run by a harness command; the generated file carries a
  header naming the generator. `truth` checks freshness (SB5); STD-LINT-001
  owns that check, and until it lands a focused test compares the file with the
  generator output.
- **FromIterator and Collect (SB2).** `FromIterator[T]` is declared in Kernel.
  `Iterator.Collect[C](take self, in storage)` requires `C: FromIterator[Self.Item]`,
  and List implements `FromIterator` in Std.Memory. The failure contract keeps
  today's form until ERROR-COMPOSE-001 (IT5) replaces it. Migrate every
  first-party caller (SB7).
- **Text output buffers.** `RuneText` uses its own
  `[u8; Utf8MaximumSequenceBytes]` buffer instead of borrowing
  `IntegerTextCapacity`, so each core names the capacity it needs.
- **D5 sweep and dead code.** Remove literals that D5 now exempts from named
  constants where the constant adds nothing, and delete unused private
  declarations.

## Out of scope

Any public API change other than `Collect`'s destination bound and receiver;
StringView methods (DECL-VIEWS-001).

## Acceptance

- The full suite passes; corpus and native outputs are unchanged.
- The numeric-policy qualification of `lib/` passes, and its session imports do
  not grow (record before and after).
- Regenerating `Std.Kernel.Scalars` produces no diff.
- `Collect` into List works from Kernel without Kernel importing Memory; a user
  collection implementing `FromIterator` is a valid `Collect` target.

## Tests

Existing suites; a corpus case collecting into a user `FromIterator` type; the
generator freshness test.

## Std use

This slice is Std use: it restructures Kernel and Memory.

## Adoption list

None.

## Documents and ledgers to update

`std/package-architecture.md` (the module table if it changes),
`std/collections.md` (`Collect` and `FromIterator`), `status/stdlib-capabilities.json`.

## Flagship use

None.
