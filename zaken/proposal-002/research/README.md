# Research reports

These eight reports are the evidence base for the proposal. Research agents
(Claude Opus 5.5, medium effort) wrote them on 26 October 2026 under the
coordinator's briefs. They are kept verbatim as inputs, not as normative
text; where the proposal departs from a report, the chapter says so and why.

| Report | Scope |
| --- | --- |
| [01-buk-language.md](01-buk-language.md) | Buk's language as designed and implemented; the feature-interaction matrix |
| [02-buk-compiler-process.md](02-buk-compiler-process.md) | Buk's compiler architecture, performance and development process |
| [03-buk-std-modules-tooling.md](03-buk-std-modules-tooling.md) | Buk's Std, modules, `.bki`, build pipeline and tooling |
| [04-ext-memory.md](04-ext-memory.md) | Memory-safety models without lifetime annotations (decision report) |
| [05-ext-errors-async.md](05-ext-errors-async.md) | Error handling and concurrency (decision report) |
| [06-ext-meta-types.md](06-ext-meta-types.md) | Metaprogramming and type systems (decision report) |
| [07-ext-modules-build.md](07-ext-modules-build.md) | Modules, packages, build systems and build speed (decision report) |
| [08-ext-impl-agentic.md](08-ext-impl-agentic.md) | Compiler implementation language and agent-first requirements (decision report) |

Each report labels its own evidence:
- Buk facts cite `path:line` on `main` at `3cf422e1c`;
- external claims cite a URL opened during the research, or are marked as
  recalled and unverified.

The proposal departs from a report's recommendation in four places:
- **Report 05, concurrency runtime.** The report recommends stackless frames
  with inferred execution classes; the proposal chose stackful tasks.
- **Report 05, private error-set inference.** The report keeps it; the proposal
  drops it.
- **Report 05, the `wrap` sugar.** The report proposes it; the proposal drops it.
- **Report 07, visibility keyword.** The report spells it `pub`; the proposal
  spells it `export`.
