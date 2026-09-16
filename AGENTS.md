# Buk Agent Guide

This file contains global working rules and references. Keep slice assignments,
model choices, commit history and progress in the roadmap, execution contract
and status files; do not duplicate their bookkeeping here.

## Read the current authorities

- Read [project state](status/project-state.json), [compiler architecture](status/compiler-architecture.json),
  the relevant [language](status/language-capabilities.json)/[Std](status/stdlib-capabilities.json)
  ledger and [roadmap](roadmap/roadmap.md) before choosing or expanding work.
- Read the assigned acceptance criteria and canonical language/Std owners.
  Accepted design, implemented behavior and executed evidence are distinct.
- Follow [agent workflow](development/agent-workflow.md),
  [testing strategy](development/testing-strategy.md),
  [validation policy](development/validation-policy.md) and the active
  [execution contract](roadmap/autonomous-product-execution-goal.md).

## Apply the standards

- Compiler F#: [F# standards](development/fsharp-code-standards.md), including
  maintainer documentation, dependency order, semantic ID ownership and FS1182.
- Repository-owned Buk, including generated code, tests and API design:
  [Buk source standards](development/buk-code-standards.md).
- Std source/API work also requires [Std standards](development/buk-stdlib-code-standards.md)
  and the [Buk Stdlib skill](.agents/skills/buk-stdlib/SKILL.md).
- Read the relevant semantic owner, including [arrays](language/arrays.md) for
  fixed/bounded storage and [source ergonomics](language/source-ergonomics.md)
  for first-party composition. Preserve explicit authority, backing and cleanup.
- Follow [greenfield law](development/greenfield-rules.md): one production owner,
  remove replacements, no compatibility paths or parallel parser/binder/IR routes.

## Fix owners and resolve ambiguity

Follow [specification alignment and strategic fixes](development/agent-workflow.md#specification-alignment-and-strategic-fixes).
Trace the failing invariant through its producers, consumers and sibling paths;
repair the smallest complete owning mechanism. Do not add a shim, special-case
intrinsic, duplicated algorithm or weaker verifier to bypass a compiler gap.
New primitives need an irreducible semantic/platform reason and the existing
[primitive inventory](status/compiler-primitives.json) and verification evidence.

Research ambiguous requirements against canonical sources before implementing.
If a material semantic choice remains unresolved or conflicts with the spec,
ask the coordinator/owner before dependent work; continue independent work.
Never treat an assumed interpretation or a passing implementation-shaped test
as design authority. Routine choices within a settled contract remain autonomous.

## Execute and publish through the harness

- Use `pwsh ./tools/buk.ps1 ...` as the repository command entry point.
- One assigned integration writer runs tracked edits, builds, tests, formatting
  and publication. Authorized helpers stage private proposals under ignored
  `.buk/` paths with exclusive ownership and base hashes.
- Group coherent implementation before focused checks. After repeated/migrating
  failures, trace the phase facts and change the hypothesis; do not patch blindly.
- Follow [three-review policy](development/slice-review-policy.md) and
  [review language policy](development/review-language-policy.md). Every reviewer
  checks specification alignment, strategic maintainability and test adequacy
  within its surface. Tests cover the contract's behavioral/negative/boundary
  matrix and interactions; compilation alone proves no runtime or cleanup claim.
  Consolidate, verify and fix findings with regressions and final rechecks.
- Use the configured strict review gate, exact standard/report hashes, matching
  terminal S3 and harness publication to `origin/main`. Failed or missing
  evidence is never clearance; reconcile truth only from actual results.
