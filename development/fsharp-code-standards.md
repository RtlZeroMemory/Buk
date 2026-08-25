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

Keep source diagnostics, unsupported input, malformed artifact, cancellation,
infrastructure, and invariant defects distinct. Do not broadly catch
exceptions into success/user diagnostics.

F# file order is dependency order; cycles are design defects. Lower projects
never import higher stages. Shared helpers remain small and domain-neutral.

Avoid deep OO, abstract factories, runtime DI/service locator, interface per
implementation, single-product builders, unproven SRTP, active-pattern mazes,
computation-expression/operator DSLs, point-free obscurity, reflection
semantics, and speculative frameworks.

Baseline tooling is warnings-as-errors, dotnet format, deterministic builds,
project-DAG checks, useful dead-code checks, and no blanket analyzer disable.
Add no formatter dependency without demonstrated need.

A checked `.fs` fixture proves the repository format command formats F#. If
dotnet format cannot satisfy the pinned style, that one command may use one
pinned F# formatter; editors and adapters do not define another path.

Start readable. Profile before structs, ValueOption, aggressive inline,
pooling, unsafe, SIMD, or custom memory. A hotspot receives the smallest
targeted change and benchmark evidence.
