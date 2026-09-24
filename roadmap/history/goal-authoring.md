# Goal Authoring

This document owns execution-goal structure, vertical acceptance, budgets,
review, deletion, and stop conditions.

Every worker and reviewer prompt applies
[specification alignment and strategic fixes](../../development/agent-workflow.md#specification-alignment-and-strategic-fixes)
and the [required test scenario matrix](../../development/testing-strategy.md#required-scenario-matrix).
Name unresolved semantic decisions instead of guessing, require the complete
shared owner repair, and give every reviewer the individual `spec-alignment`,
`strategic-maintainability` and `test-adequacy` obligations. Acceptance includes
negative injection, boundaries, failure transitions and relevant cross-system
interactions with meaningful assertions; successful compilation is not a runtime
or resource-safety oracle. Use existing acceptance records and review schema.

A goal states once:

1. one concrete mission;
2. exact base/current context;
3. final production owner;
4. owned scope and tempting non-scope;
5. falsifiable vertical acceptance criteria;
6. Safety / Projection Impact when triggered;
7. one profile, focused loop, conditional triggers, and one root gate;
8. review lenses;
9. added/deleted owner list;
10. completion/blocked/pivot rules;
11. evidence and nonclaims for handoff.

Any goal that adds, generates, or materially changes repository-owned Buk,
Std, Runtime, dogfood, examples, or a public Buk API names
[Buk source code standards](../../development/buk-code-standards.md) as required context and
includes a settled **Buk-source ergonomics** review lens. The goal does not
prescribe ceremonial implementations merely to prove features; first-party Buk
must use the paved low-ceremony composition and retain a power-road mechanism
only for its unique semantic capability.

Std goals additionally name [Buk Stdlib standards](../../development/buk-stdlib-code-standards.md)
and the [Stdlib skill](../../.agents/skills/buk-stdlib/SKILL.md). Every reviewer applies
both source standards, with exact per-reviewer acknowledgements enforced by the
harness. Numeric literals are confined to meaningful named const initializers;
missing const admission is a compiler prerequisite, not a permanent waiver.
An entire-Std modernization goal must include all manifest source roots, target
variants and generated production source, zero strict numeric-policy violations,
and a final coverage/integration gate beyond earlier touched-file cleanup.

Do not author "implement union parser." Author "implement tag-only closed union
end to end" with syntax, semantics, HIR, MIR, projection, diagnostics,
ABI/layout, LLVM/native behavior, and negative evidence. Payloads and patterns
are later complete capabilities.

Criteria are binary: exact diagnostic, deterministic .bki fact, native exit,
or zero stale references. Avoid percentages and placeholder architecture.

For source-bearing Std/dogfood goals, acceptance also includes readability by a
fresh Buk user: same-domain failure must not acquire forwarding catches,
ordinary suspension must not acquire a Future-like `Operation` wrapper,
borrowing must not grow unnecessary explicit relation/cloning ceremony, closure
scaffolding must not repeat principal capture/parameter authority, and
storage/resource/erasure mechanisms must remain limited to the ownership or
runtime semantics that actually require them.

## Cross-system pressure-test law

A feature is not vertically complete merely because its isolated syntax/API and
happy path work. Before publication, the goal inventories every already-admitted
semantic axis the feature can materially trigger and either tests that
interaction or records why it is structurally impossible/not applicable.
Relevant axes include:

```text
Look / Change / Take and Copy/move retirement
typed failure, Panic/Trap and fallible-Take disposition
MustDrop / cleanup / Discharge / StorageReclaim
allocation and StorageDestination forwarding
borrow/backing/invalidation/generation/access summaries
Direct / Selectable / Suspending execution and crossing
Iterator ownership/lending/residual semantics
capabilities/effects and unsafe/FFI boundaries
projection, source-free reconstruction and API diff
query identity/invalidation and structured explanation/repair
```

This is a bounded interaction matrix, not a demand for a Cartesian test
explosion. Test only interactions reachable through the feature's contract, but
prefer seam-crossing compositions that exercise multiple subsystem boundaries
over many redundant same-layer examples. A public or generic feature normally
needs source-free parity; an ownership/resource feature normally needs success,
typed-failure and Panic/controlled-exit traces; a suspending feature normally
needs retained-loan, cancellation/drain and crossing negatives; generated code
must pass ordinary admission rather than generator-only assertions.

The goal's reviewers challenge the interaction inventory. A missing relevant
axis is a correctness finding, not optional polish. This law operationalizes the
language evolution semantic-complexity budget: new power must compose through
existing owners instead of creating a parallel semantic universe.

Budget only stage runs, specialists/recovery, performance/size, or context when
it prevents waste. A budget never silently narrows acceptance.

If a wrong owner blocks completion, repair the smallest coherent final owner
and delete the obsolete route. Unrelated debt becomes follow-up.

Complete only when criteria, confirmed review, deletion proof, machine truth,
and selected validation are green. Blocked means a specific external authority,
dependency, or unresolved design decision remains after safe alternatives.

Goals use the canonical delivery states from `status/project-state.json` and
record executable evidence separately; they do not invent proposal/evidence
state machines.

Every proposed syntax or semantic concept must answer the evolution owner's
unique-capability, existing-composition, compiler-cost, deletion, semantic-
complexity-budget, and owner questions. If deletion changes only spelling
length, reject/delete it unless measured ergonomics justify sugar. Goals reuse
existing parser, semantic, IR, query, projection, evaluator, relation, backend
and explanation owners and include the stale owner/search deletion proof; they
do not create a second minimality or AI-specific repair process.

## Review-language rule

Execution and reviewer prompts follow
[Neutral Subagent Review Language Policy](../../development/review-language-policy.md). They name
the concrete compiler invariant, changed paths, expected behavior, negative or
malformed-input cases, ownership/resource transitions, architecture boundary,
performance bound, and stop condition. This keeps reviewer tasks precise while
avoiding generic security metaphors that add no value to ordinary compiler QA.

The wording rule never weakens negative evidence. Reviewer requests still ask
for failing neighbors, malformed inputs, ownership edge cases, sibling paths and
phase-verifier mutations where relevant. Existing technical identifiers such as
`Unsafe`, `Panic`, `Trap`, malformed projection input, forged MIR, or an exact
test name remain unchanged when they are the actual subject.

## Sustained execution

An explicitly authorized long-running `/goal` may contain many bounded vertical
slices. Each slice keeps the fields and binary acceptance above, at least three
independent read-only reviewers, one selected terminal S3 and one verified
commit/push. The outer goal continues immediately with the earliest eligible
roadmap obligation. It does not become one unpublished megaslice or stop for
routine permission after each commit. The
[saved product executor goal](../autonomous-product-execution-goal.md)
is the concrete entry point; the roadmap owns priority, canonical design owners
own semantics, and workflow/validation own publication mechanics.

Acceptance distinguishes implemented, executed, target-supported and product
qualified. A blocked human experiment or external dependency retains its exact
obligation while independent eligible work continues. Stop the outer goal only
when its objective is met, the user stops it, or no authorized unblocked work
remains. Preserve checkpoints across compaction; never manufacture evidence to
turn a budget or platform stop into completion.

Use the [scoped compiler-review request and block classification](../../development/agent-workflow.md)
when authoring execution and reviewer prompts. State the local subject, allowed
actions, expected behavior, bounded evidence and stop condition. Preserve
technical names and required negative/verifier tests. Precise task description
is not a safety bypass and cannot guarantee classification. An explicit later
"finish the current slice, then stop" replaces the outer continuation rule.
