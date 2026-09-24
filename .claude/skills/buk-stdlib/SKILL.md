---
name: buk-stdlib
description: Write or review Buk standard-library source and public APIs (lib/Std.*) using the repository's source conventions, numeric-literal policy and evidence rules. Use for any change under lib/, std/*.md or first-party Buk APIs.
---

# Buk Stdlib (Claude Code)

The canonical skill text is `.agents/skills/buk-stdlib/SKILL.md`, shared with
other agents. Read and follow it, and read `development/buk-stdlib-code-standards.md`
and `development/buk-code-standards.md`.

Current rules to remember:
- **New Std capability is written in Buk.** Do not add compiler intrinsics for
  library behavior (P5). If ordinary Buk cannot express something, stop and
  either find the missing language owner or propose a decision-log entry.
- **Numeric literals** 0, 1 and 2 are free. Every other literal in Std source
  lives in a named `const` with a semantic name (D5; enforced strictly by the
  numeric-policy step).
- **Paved road first:** one `Create` family per owner, `in:` at ownership
  boundaries, captured allocators, `use` only for real MustDrop obligations.
  Don't write forwarding `catch`es.
- **Every Std change adds corpus cases** (`buk-corpus` skill). Promote a ledger
  state only with passing evidence.
- **Std program (SB1–SB15).** Follow `std/package-architecture.md` (package
  chain, no re-exports). SB6/SB6a: no exported placeholders (no-op behavior; `@trusted` bridge stubs that the compiler lowers are not placeholders), no exported `extern`
  outside `Std.Sys.Win32`/`Std.Sys.Posix`, no public fields on guard or
  resource types, honest ledger rows. SB8: a stand-in for an unimplemented
  feature goes on the owning slice's adoption list, not in a TODO comment, and
  a feature slice lands its "Std use". SB15: generic Std code is a thin shell
  over non-generic cores; record numeric-policy session imports before and
  after adding generic code, and respect the capacity rule.
- **Platform packages** (`lib/Std.Sys.*`) are review tier C: unsafe/FFI. Every
  `unsafe` block states a specific, checkable reason.
