# F# Compiler Code Standards

This document owns F# style, dependencies, error modeling, mutation, and
anti-overengineering rules.

## Strategic compiler repairs

Apply [specification alignment and strategic fixes](agent-workflow.md#specification-alignment-and-strategic-fixes)
before choosing a repair. Research an ambiguous contract and obtain a decision
for unresolved semantic choices; do not encode a convenient guess as a default.
Repair the producer/consumer invariant at its shared owner across sibling paths,
including imported and specialized forms. Preserve phase admission and ID owners.

A missing language mechanism does not justify a one-off compiler intrinsic,
spelling-based branch, shim, duplicate route, fabricated summary or permissive
verifier. Use ordinary source and existing mechanisms when sufficient. A genuinely
irreducible primitive needs its canonical inventory rationale, narrow owner and
positive/hostile verification. Remove replaced workarounds in the same change.
Prefer the smallest complete owner fix over an unrelated architecture rewrite.

Reviewers must trace the repair and its spec-derived regressions; readable code
and green tests do not clear a misplaced mechanism or semantic drift. Test code
follows [the scenario matrix and assertion rules](testing-strategy.md#required-scenario-matrix):
exercise negative injections, boundaries, failures and interacting contracts,
and assert exact outcomes/side effects. A compile-only success is insufficient
for behavior, ownership, cleanup or native claims.

## Maintainer documentation

Write compiler source for the maintainer who must understand and change it.
Every production compiler `.fs` and `.fsi` file has a short overview before its
namespace or first declaration, with these three explicit labels:

```fsharp
// What this file is:
// The MIR phase-admission boundary.
// What it does:
// Runs the required checks around raw transforms and constructs admitted phase values.
// Why and how:
// Keeping constructors here prevents a transform from certifying its own output.
// The initial generic value witnesses trusted lowering; full generic verification
// still runs at instantiation. Raw workers cannot construct accepted phase values.
```

The example describes the refactor target; comments in actual source describe
what that source implements now. Explain responsibility, main inputs/outputs,
the reason for the boundary, and the essential mechanism or state lifetime.
Use natural, specific prose. A filename paraphrase, empty heading, generic
"handles compiler logic", or a copied paragraph is not documentation.

Each top-level module also has an overview answering the same three questions.
For a file containing one main module, its file overview can serve both when
it explicitly identifies that module. Additional modules need their own short
overviews immediately above their declarations. Signature files explain the
exposed contract and hidden construction rights. Use ordinary `//` comments
for file banners; use `///` on declarations where generated API documentation
is useful. Do not leave unattached XML documentation above a namespace.

Document advanced, ambiguous or difficult code near the relevant function or
block. Explain what it establishes, why the obvious alternative is wrong, and
how the algorithm preserves the invariant. In particular cover recursive
completion and fixed points, work/cycle bounds, semantic ID fork/merge, branch
and cleanup joins, authority/verification transitions, identity normalization,
FFI/layout assumptions and native lifetimes. Name the input facts and lifetime
of mutable state. Add a small concrete example when it clarifies a subtle case.
Keep simple self-explanatory code uncluttered; prefer documenting a subtle
invariant once at its owner over narrating every statement or copying it into
all callers. Do not disguise confusing names or abstractions with more prose.

Comments change with the implementation. They must not claim stronger proof,
broader feature support, constant complexity, platform coverage or completed
future behavior than the code/evidence establishes. References to canonical
design owners supplement the local explanation; they do not replace it.

During CORE-ARCH-001, every new, moved or edited compiler source file complies
in its settling slice. The final sweep covers retained files/modules and their
difficult code too. R00 adds the cheap header-presence ratchet to the existing
architecture check: only byte-unchanged baseline files may temporarily await
documentation; that initial set can only shrink and must be empty at R11.
Independent reviewers assess accuracy and usefulness, including module and
complex-code comments; a regex cannot establish those properties. Use the
existing review set and exact standard-hash attestation, not another review
round or a comment-density quota.

Prefer DUs, records, modules, explicit functions, typed IDs, arrays,
ResizeArray, Dictionary, HashSet, queues/worklists, measured bitsets, total
matches, small pure helpers, explicit state machines, and local mutation.

Use classes/interfaces only for a real multi-owner runtime/tool boundary or
required framework integration. IDs hide raw integers and their owning table
defines lifetime.

DUs model phases/cases; records carry facts/results. Arrays suit dense indexed
snapshots; ResizeArray builds then freezes; dictionaries/sets suit sparse
state. Worklists, fixed points, union-find, builders, arenas, pools, and caches
should use readable mutation rather than clever recursion/combinators.

Prefer domain representations such as QueryGraph, MirCfg, and BorrowRelations
over one generic mega-graph.

Keep package/entry policy outside general binding. The binder may implement a
tiny active language surface, but it binds modules, declarations, signatures,
types, and bodies before an entry-point owner selects and validates `Main`.
Semantic IDs are allocated by owning context tables and builtins are retrieved
by named context facts; binder code never assigns numeric ID meaning. Exhaustive
matches do not add catch-all source diagnostics for impossible compiler states.

Keep source diagnostics, unsupported input, malformed artifact, cancellation,
capacity, infrastructure, and invariant defects distinct. Expected outcomes
use typed DUs/results. Exceptions are reserved for broken invariants or
unavoidable host/framework/tool failures classified at their owner boundary.
Do not broadly catch exceptions into user diagnostics or use
`failwith`/`failwithf` for user-controlled invalid source.

F# file order is dependency order; cycles are design defects. Lower projects
never import higher stages. Shared helpers remain small and domain-neutral.
Production source lives under `src/`, tests under `tests/`, fixtures under
`tests/fixtures/`, and local validation/cache/receipts under `.buk/`; create a
directory only when it has real owned content. Project files list every F#
compile item explicitly in semantic dependency order: no wildcards, `module
rec`, or `AutoOpen` semantic magic without a documented irreducible reason.
Prefer namespaces plus modules, DUs, and records over class hierarchies.

Avoid deep OO, abstract factories, runtime DI/service locator, interface per
implementation, single-product builders, unproven SRTP, active-pattern mazes,
computation-expression/operator DSLs, point-free obscurity, reflection
semantics, and speculative frameworks.

Baseline tooling is warnings-as-errors, deterministic builds,
project-DAG checks, useful dead-code checks, and no blanket analyzer disable.
The pinned repository-local Fantomas 7.0.6 tool formats F# because .NET SDK
10.0.303 `dotnet format` reports that F# projects are unsupported. Add no
second formatter dependency.

A checked `.fs` fixture proves the repository format command formats F#.
Editors and adapters do not define another path.

Start readable. Profile before structs, ValueOption, aggressive inline,
pooling, unsafe, SIMD, or custom memory. A hotspot receives the smallest
targeted change and benchmark evidence.

Use BCL/FSharp.Core by default. Do not add DI, logging, parser/graph/CLI/
serialization/mocking frameworks, source-generator architecture, or F# DSL
helpers without a concrete active-goal need. System.Text.Json is sufficient for
small host JSON. LLVMSharp is confined to Buk.Backend.Llvm.

Begin with one ordinary xUnit test project and centrally pinned stable versions;
do not add FsUnit, FluentAssertions, mocking, or snapshot frameworks. Goldens
are checked files with small explicit comparison helpers. Split test projects
only after measured ownership/build pressure.

NS-001 must add the first checked `.fs` formatting fixture and prove
`tools/buk.ps1 format -Check` over the real implementation workspace. Admit a
second formatter only if that fixture proves dotnet format insufficient; this
foundation creates no fake formatter project.
