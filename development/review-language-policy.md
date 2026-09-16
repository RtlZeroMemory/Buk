# Neutral Subagent Review Language Policy

**Status:** mandatory harness/workflow policy

This document owns the wording used when the Buk harness, saved execution goals,
or a root coding agent asks read-only subagents to review compiler/Std changes.
It changes wording only; review depth and negative testing remain unchanged.

## Canonical vocabulary

Use concrete compiler-QA terms such as:

```text
independent review
deep review
semantic consistency review
architecture review
source-ergonomics review
negative-path review
robustness review
failure-mode analysis
malformed-input test
mutation test
invalid-state test
edge-case test
sibling-path inspection
```

Reviewer prompts should describe the exact compiler invariant, malformed input,
ownership failure, phase mutation, resource bound, API contract, or source-
ergonomics question being checked. Broad labels that do not add compiler-specific
precision should be omitted from the prompt.

The harness attestation lens currently named `correctness` is an internal schema
label. A subagent request does not need to call itself a "correctness reviewer".
A semantic-consistency reviewer may truthfully populate that lens when its report
actually checks the required semantic behavior.

## Required review depth is unchanged

Neutral wording does not mean softer review. A reviewer still independently:

- reads the changed implementation and canonical contracts;
- checks producer/consumer ownership and phase boundaries;
- constructs small failing and negative neighbors;
- checks malformed projection/HIR/MIR inputs where relevant;
- checks success, typed failure, controlled Panic and Trap boundaries where relevant;
- checks source-present/source-free parity;
- checks architecture ownership, the no-shim law and source ergonomics;
- checks sibling paths for the same defect class;
- returns confirmed findings with location, expected/actual behavior, repair owner
  and missing evidence.

Technical names remain exact when they are the actual compiler concept being
discussed. Do not rename real language/IR/test identifiers merely to change the
reviewer's prose.

## Canonical subagent request shape

```text
Independently review <slice> in the owner's Buk checkout.
Read <exact changed paths> plus <canonical owners>.
Check <specific semantic invariants> and inspect sibling producer/consumer paths.
Construct small local failure cases and malformed-input/mutation cases where the
contract makes them relevant. Return confirmed findings with file/line,
expected-versus-actual behavior, repair owner and missing evidence.
Remain read-only; do not edit or broaden beyond the named repository scope.
Apply both Buk source and Stdlib code standards within the assigned lens, plus
F# standards when triggered; acknowledge their exact paths/hashes and application.
Independently check specification alignment and strategic maintainability: cite
canonical contracts/decisions, question unsupported assumptions, trace the shared
repair owner and reject shims or intrinsics that bypass an ordinary mechanism.
Independently inspect the specification-derived test matrix, missing failure/
boundary interactions and assertions that could pass for the wrong reason.
Include all three required individual lenses and evidence in your report.
Do not infer clearance from another reviewer's result.
```

## Harness interpretation

`tools/harness-state.ps1` uses attestation concepts such as `reviews`, `reviewer`,
`lenses`, `correctness`, `architecture`, and `buk-source-ergonomics`. Those lens
names are machine schema, not required subagent task titles.

The `spec-alignment`, `strategic-maintainability` and `test-adequacy` lenses are mandatory for
every reviewer, as defined by [slice review policy](slice-review-policy.md).
Other required lenses are collective across the settled review set. Do not permanently
bind one reviewer identity to one lens. A semantic/architecture reviewer may
cover both machine lenses when that is the actual work performed, while separate
product and evidence/fresh-reader reviewers provide independent perspectives.

Harness-owned docs and saved executor prompts must follow this policy. Historical
plans do not authorize older wording in newly generated subagent requests; the
current workflow vocabulary wins.

A platform content-policy event is recorded as a platform event, not treated as
a compiler finding. Do not weaken tests, obscure actions, or manufacture a clear
review. If a local reviewer is unavailable, use another real independent reviewer
source only when it genuinely performs the missing review; otherwise publication
remains blocked.
