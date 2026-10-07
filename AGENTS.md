# Buk Agent Guide

Start with [CONTEXT.md](CONTEXT.md): the current lanes, the slice workflow and
the rules that bite. This file holds the durable working rules. Slice
assignments live in [roadmap/roadmap.md](roadmap/roadmap.md) and
[roadmap/slices/](roadmap/slices/README.md); decisions live in the
[decision log](development/decision-log.md). Do not duplicate their bookkeeping
here.

## Read before you change anything

- The slice spec you are assigned, and the canonical owners it names.
- The relevant [language](status/language-capabilities.json) and
  [Std](status/stdlib-capabilities.json) ledgers, plus
  [compiler architecture](status/compiler-architecture.json) for compiler work.
  Accepted design, implemented behavior and executed evidence are distinct.
- Standards:
  - compiler F#: [F# standards](development/fsharp-code-standards.md) (maintainer
    headers, dependency order, semantic ID ownership, FS1182);
  - repository Buk: [Buk source standards](development/buk-code-standards.md);
  - Std: also [Std standards](development/buk-stdlib-code-standards.md) and the
    [Buk Stdlib skill](.agents/skills/buk-stdlib/SKILL.md);
  - semantics: the owner documents, including [arrays](language/arrays.md) and
    [source ergonomics](language/source-ergonomics.md). Preserve explicit
    authority, backing and cleanup.
- [Greenfield law](development/greenfield-rules.md): one production owner; remove
  replacements; no compatibility paths or parallel parser/binder/IR routes.

## Fix owners and resolve ambiguity

Follow [specification alignment and strategic fixes](development/agent-workflow.md#specification-alignment-and-strategic-fixes).
- Trace the failing invariant through its producers, consumers and sibling paths.
- Repair the smallest complete owning mechanism.
- Never add a shim, a special-case intrinsic, a duplicated algorithm or a weaker
  verifier to get around a compiler gap.
- New primitives need an irreducible semantic or platform reason, an entry in the
  [primitive inventory](status/compiler-primitives.json), and verification
  evidence.

If a requirement is ambiguous:
- Research it against the canonical sources first.
- If a material semantic choice is still open, add a `proposed` entry with a
  recommended default to the [decision log](development/decision-log.md). It
  auto-ratifies after 48 hours without objection, except that a choice fixing
  irreversible public semantics waits for explicit owner ratification.
- Continue independent work meanwhile.
- Routine choices within a settled contract are yours to make.

## Execute and publish through the harness

> **Strict publication restored (BA5, BA7, BA18):** PR60 merged
> [BORROW-QUALIFICATION-001](roadmap/slices/BORROW-QUALIFICATION-001.md) at
> `6ba26cab`; the borrow fix-round exception has ended. Every new slice uses
> tiered reviews, authentic S3 profiles/receipts and `land -Rebase`. Qualification
> itself used the final exception's one full suite and one review round; its
> dated assessment records the exact supported scope and deferred facilities.

- `pwsh ./tools/buk.ps1 <command>` is the only repository entry point
  (`pwsh ./tools/buk.ps1 help` lists commands).
- One writer per slice worktree, created with `slice-start`. `origin/main` is the
  integration point, reached through `land` (branch) or `publish` (main
  checkout).
- Group coherent implementation before focused checks (`test -Affected`,
  `-Filter`, corpus). After repeated or migrating failures, trace the phase facts
  and change the hypothesis; do not patch blindly.
- Reviews follow the risk-tiered [slice review policy](development/slice-review-policy.md)
  and the [review language policy](development/review-language-policy.md). Every
  reviewer checks specification alignment, strategic maintainability and test
  adequacy within its surface. Tests must cover the contract's behavioral,
  negative and boundary matrix. Compilation alone proves no runtime or cleanup
  claim.
- RT1: A/B need one final reviewer, without mandatory preliminary review. C
  needs three independent reviewers on distinct attestation `surface` entries.
  The harness computes the highest path/mixed-owner floor; coordinators may
  raise it, never lower it. Critical semantics and publication gates stay C.
- Publication needs the matching S3 receipt: exact review/standard hashes and a
  tiered review report. Failed or missing evidence is never clearance. Reconcile
  truth only from actual results.
