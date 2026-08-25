# F# Compiler Code Standards

This document owns F# style, dependencies, error modeling, mutation, and
anti-overengineering rules.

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
