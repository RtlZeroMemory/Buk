# Buk roadmap index

This directory contains different kinds of plans. They are intentionally separate;
do not infer precedence from filename length or historical phase number.

## Planning ownership

1. **[`strategic-finishing-map.md`](strategic-finishing-map.md)** owns the code-truth
   completion lens: what is production-real, bounded, bootstrap-temporary,
   scaffolded or designed-later; approximate whole-vision maturity; the four
   strategic eras; and the rule for selecting the next owner-issued goal after the
   currently authorized CODEX work finishes.
2. **[`roadmap.md`](roadmap.md)** owns precise vertical implementation order,
   dependencies and historical phase evidence. If a strategic era is broad and the
   roadmap names a more specific prerequisite, the roadmap prerequisite wins.
3. **[`buk-long-term-design-improvements-plan.md`](buk-long-term-design-improvements-plan.md)**
   owns the ratified thematic product/design improvement backlog. Its sprint/group
   numbering is not autonomous execution order.
4. **[`principal-closure-authority-inference-freeze.md`](principal-closure-authority-inference-freeze.md)**
   owns the frozen Normal-Buk rule for principal closure capture/parameter
   authority inference. It preserves visible call-site `change`/`take`, removes
   redundant closure scaffolding, forbids hidden ownership/snapshot escalation,
   and is a prerequisite for settled structured-concurrency dogfood such as Beacon.
5. **[`autonomous-product-execution-goal.md`](autonomous-product-execution-goal.md)**
   owns the executor protocol for a currently authorized run: bounded slices,
   review, validation, publication and stop rules. A planning document does not
   silently extend that authorization.
6. Focused plans such as
   [`advanced-concurrency-production-completion-plan.md`](advanced-concurrency-production-completion-plan.md),
   [`borrow-checker-finishing.md`](borrow-checker-finishing.md),
   [`compiler-milestones.md`](compiler-milestones.md) and
   [`tooling-optimization-milestones.md`](tooling-optimization-milestones.md) own
   subsystem detail only within the dependencies above. The Std milestones and
   the Std modernization plan predate decisions D5 and D9 and are historical
   ([`history/stdlib-milestones.md`](history/stdlib-milestones.md),
   [`history/stdlib-modernization-plan.md`](history/stdlib-modernization-plan.md));
   the Std program is the SB decisions in the decision log and the slice specs.
7. `status/*.json` outside this directory remains canonical machine evidence truth.
   Planning percentages never replace `implemented`, `validated`,
   `implementation-active` or `designed-implement-later` capability state.

## Review-language precedence

Roadmap files contain historical checkpoints and may preserve older review/test
wording as historical evidence. New reviewer/subagent requests are governed by
[`development/review-language-policy.md`](../development/review-language-policy.md)
and [`development/agent-workflow.md`](../development/agent-workflow.md), not by
legacy wording embedded in an old milestone description. Generate reviewer tasks
from the current neutral policy and the exact changed paths/invariants only; do
not copy historical prose wholesale into a subagent prompt.

## Current execution boundary

Do **not** replace, reorder or opportunistically extend the currently authorized
CODEX goal and its slices. Let those slices complete under their existing
review/validation/publication rules and stop at the current goal boundary unless
the owner explicitly changes that scope.

The closure-authority inference freeze is design truth immediately, but it is not
implementation evidence. If current authorized work naturally edits closure or
structured-concurrency owners, it must not introduce new examples/APIs that depend
on the old repeated-capture style. Full parser/binder/HIR/MIR/source-free migration
is scheduled as a coherent implementation slice before Beacon or another serious
concurrency dogfood is considered settled.

After the current authorized slices finish, the owner will issue a new explicit
`/goal`. Before writing it, reconcile live `origin/main`, inspect slice receipts
and update the code-truth assessment for obligations they actually closed. Then
select the earliest unfinished eligible work using this default strategic chain:

`semantic closure -> semantic explain/repair -> compiler responsiveness -> ordinary
Std/product road -> baseline code quality -> fresh-process .bki distribution ->
advanced concurrency/runtime -> serious dogfood -> one CTFE/meta stack ->
optimization wave II -> remaining advanced breadth -> release qualification`.

Principal closure authority inference belongs to **semantic closure / source
ergonomics**, not to a later cosmetic pass. It must be production-real before
structured-concurrency dogfood is used as ergonomics evidence.

Independent work may interleave only where `roadmap.md` permits it. Never use this
chain to skip an explicit dependency.

## Interpretation rule

Buk's deep semantic implementation must not be confused with broad product
completion. In particular:

- `std.foundation = validated` means the bounded foundation is real, not that final
  Std breadth is nearly complete;
- async compiler semantics and production runtime completion are separate claims;
- `.bki` semantic/source-free capability and clean-process package distribution are
  separate claims;
- semantic specialization and mature optimization/code-quality are separate claims;
- frozen general Meta/CTFE design is not a production implementation;
- temporary trusted runtime bridges are deletion obligations, not permanent
  conveniences;
- closure-authority inference being frozen does not mean current parser/binder
  support is complete until executable evidence proves the migration.

The strategic objective for the next era is to make existing semantic power fast,
predictable and unobtrusive in ordinary Buk before adding another major semantic
universe without a concrete product blocker.
