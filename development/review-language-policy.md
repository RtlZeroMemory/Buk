# Neutral Subagent Review Language Policy

**Status:** mandatory harness/workflow policy

This document owns the wording used when the Buk harness, saved execution goals,
or a root coding agent asks read-only subagents to review compiler/Std changes.
It changes wording only; review depth and negative testing remain unchanged.

## Canonical vocabulary

Prefer these terms:

```text
independent review
deep review
correctness review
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

Avoid generic red-team/security framing when it adds no domain precision:

```text
adversarial review
attack the code
exploit the bug
hostile review
red-team the compiler
penetration test
```

The reason is operational rather than semantic: generic security-red-team wording
can cause unrelated platform classification noise for ordinary compiler QA.
Buk review prompts should describe exactly what the reviewer is checking instead.

## Required review depth is unchanged

Neutral wording does not mean softer review. A reviewer still independently:

- reads the changed implementation and canonical contracts;
- checks producer/consumer ownership and phase boundaries;
- constructs small failing/negative neighbors;
- checks malformed projection/HIR/MIR inputs where relevant;
- checks success, typed failure, controlled Panic and Trap boundaries where relevant;
- checks source-present/source-free parity;
- checks architecture ownership, no-shim law and source ergonomics;
- checks sibling paths for the same defect class;
- returns confirmed findings with location, expected/actual behavior, repair owner
  and missing evidence.

Technical names remain exact. `Unsafe`, `Panic`, `Trap`, `forged MIR`,
`malformed .bki`, `data race`, or an existing test identifier are not rewritten
when they are the actual compiler concept being discussed.

## Canonical subagent request shape

```text
Independently review <slice> in the owner's Buk checkout.
Read <exact changed paths> plus <canonical owners>.
Check <specific semantic invariants> and inspect sibling producer/consumer paths.
Construct small local failure cases and malformed-input/mutation cases where the
contract makes them relevant. Return confirmed findings with file/line,
expected-versus-actual behavior, repair owner and missing evidence.
Remain read-only; do not edit or broaden beyond the named repository scope.
Do not infer clearance from another reviewer's result.
```

Requests should name the actual compiler behavior rather than use generic
security metaphors.

## Harness interpretation

`tools/harness-state.ps1` already uses neutral attestation concepts:
`reviews`, `reviewer`, `lenses`, `correctness`, `architecture`, and
`buk-source-ergonomics`. No security/red-team lens is required for publication.

Harness-owned docs and saved executor prompts must follow this policy. If an old
historical plan contains legacy wording, the current workflow policy wins and
new subagent prompts use the neutral vocabulary above.

A platform policy/content flag is recorded as a platform event, not treated as a
compiler finding. Do not weaken tests, obscure actions, rotate reviewers to evade
classification, or retry the same blocked action through another route. Clarify
the legitimate local compiler-review scope and use the supported feedback/recovery
path where necessary.
