# Buk finishing map

This is the default big picture of where Buk is heading (decision SQ1). It
sorts every queued slice and era item into eight tracks and four eras. It
owns the categorization only: the delivery order is owned by the
[roadmap](roadmap.md) (its Delivery order section), decisions by the
[decision log](../development/decision-log.md), and implemented state by
`status/*.json`. The long-term strategy and the maturity estimates stay in
the [strategic finishing map](strategic-finishing-map.md). The tooling
lane (H) is left out of the tracks; its items appear in the delivery order.

When a slice lands, moves or is pulled forward, the slice that does it
updates this page in the same change; a deviation needs only that record.

## Where Buk stands (7 October 2026)

- Wave 1 landed scalars, multi-file packages, text formatting, generic
  interface methods, diagnostics, the harness flow and the bsum flagship.
- Wave 2 landed ten slices and the close-out (literal patterns, view
  soundness, capsule dispatch, import-once, standard input, the merge train,
  the Kernel module split), then the owner's rulings.
- Wave 3 (parallel again, decision SQ2) landed memory-safety fixes
  (MEMORY-SAFETY-001 and -002), per-module namespaces and strict imports,
  generic catch/match arguments and member resolution, literal joins with one
  coverage owner, the `Copy` predicate bound, any-source relations with one
  default reading, fail-closed harness gates, the authenticated build cache,
  compiler hot-path work (bsum warm about 5 s) and a scaling benchmark against
  Rust ([roadmap](roadmap.md#landed-in-wave-3-2526-september-2026)).
- The borrow stories and finite PR48–60 fix round, including BOX-TAKE-PAYLOAD-001,
  have landed. PR60 qualification at `6ba26cab` restores strict publication;
  its dated assessment preserves failed executions and deferred scope.
- PR61 landed [CALLABLE-RESULT-BACKING-001](slices/CALLABLE-RESULT-BACKING-001.md) at `3ea58608`.
- PR62 landed [INFER-MATCH-TUPLE-JOIN-001](slices/INFER-MATCH-TUPLE-JOIN-001.md) at `50b43756`, closing the nested tuple/match prerequisite of the retained call-anchor part.
- Current: INFER-CALL-ANCHOR-001 including INFER-ARRAY-DISCOVERY-001 by direct owner authorization on 7 October,
  then CALLABLE-THUNK-LINK-001, REVIEW-TIERS-001 and the
  existing MEMORY-SAFETY-003 umbrella after reconciling its old findings.
  The roadmap queues later precision groups after removing umbrella overlap.
- After PERF-PARALLEL-001: the accepted [Final Borrow Checker plan](borrow-final-plan.md)
  (five sprints, 13 October 2026) absorbs that remainder and queue; the Std
  rewrite follows on the qualified checker.
- Then the roadmap's Delivery order, by priority, towards the Era 1 finish
  line; independent slices may run in parallel waves (SQ2).

## Eras

| Era | Goal |
| --- | --- |
| Era 1: ordinary programs | a 5K-line flagship that reads files, parses numbers, groups with a HashMap, prints formatted output, has Buk unit tests and builds in under 5 s warm |
| Era 2: product core | generators, Meta M1–M3 (CTFE, reflection/static control, user derives/macros), JSON runtime and derives, Process/Environment/Path, one temporal owner, debug information, Linux parity, source-free distribution before a public preview |
| Era 3: runtime and concurrency | a production async runtime on Windows, Linux and Darwin; Beacon; Meta M4 inspection, transforms and quoted providers |
| Era 4: advanced power | Meta M5 build actions and Smart FFI, named opaque types, open sums, OPT-GEN-002 and later, SIMD, LTO and PGO |

## Tracks

### Soundness and correctness

Borrow, ownership, verifiers, internal errors.

| Where | Slices |
| --- | --- |
| Landed | memory safety (wave 3: [MEMORY-SAFETY-001](slices/MEMORY-SAFETY-001.md), [MEMORY-SAFETY-002](slices/MEMORY-SAFETY-002.md), [RELATION-ANY-SOURCE-001](slices/RELATION-ANY-SOURCE-001.md)), generic crashes and literal joins (wave 3: [GENERIC-CATCH-ARGUMENT-001](slices/GENERIC-CATCH-ARGUMENT-001.md), [GENERIC-CONFORMANCE-DEFAULT-001](slices/GENERIC-CONFORMANCE-DEFAULT-001.md), [MATCH-LITERAL-JOIN-001](slices/MATCH-LITERAL-JOIN-001.md), [NESTED-EXHAUSTIVE-001](slices/NESTED-EXHAUSTIVE-001.md)), view soundness ([VIEW-SELF-COPY-001](slices/VIEW-SELF-COPY-001.md)), scalar coverage re-proof ([SCALAR-PATTERN-001](slices/SCALAR-PATTERN-001.md)), diagnostics ([DIAG-002](slices/DIAG-002.md), [CONFORM-DIAG-001](slices/CONFORM-DIAG-001.md)) |
| Delivery order | [INFER-CALL-ANCHOR-001](slices/INFER-CALL-ANCHOR-001.md) including the authorized [inline-array contract](slices/INFER-ARRAY-DISCOVERY-001.md), [CALLABLE-THUNK-LINK-001](slices/CALLABLE-THUNK-LINK-001.md), [REVIEW-TIERS-001](slices/REVIEW-TIERS-001.md), the reconciled [MEMORY-SAFETY-003](slices/MEMORY-SAFETY-003.md) remainder and the roadmap's later precision queue; [UNSAFE-CAPSULE-CALL-001](slices/UNSAFE-CAPSULE-CALL-001.md) remains a prerequisite of GENERIC-IFACE-001 |
| Era 1 | [CALLABLE-THUNK-LINK-001](slices/CALLABLE-THUNK-LINK-001.md) (OOS-01, scheduled after landed PR61/PR62 and INFER-CALL-ANCHOR-001 including inline arrays; strict harness restored, BOX-TAKE-PAYLOAD-001 landed), [HIR-MATCH-COVERAGE-001](slices/HIR-MATCH-COVERAGE-001.md), [FFI-SYMBOL-LINK-001](slices/FFI-SYMBOL-LINK-001.md), [RAW-RECONSTRUCTION-DIAG-001](slices/RAW-RECONSTRUCTION-DIAG-001.md), [DIAG-003](slices/DIAG-003.md) |
| Era 2 | explain service with failure sites |
| Era 4 | advanced borrow precision (`BORROW-FINISH-001`; `BKI-INFERENCE-001` frozen, P4) |

### Language surface

Syntax, modules, failure, ergonomics.

| Where | Slices |
| --- | --- |
| Landed | [MODULES-NAMESPACE-001](slices/MODULES-NAMESPACE-001.md) with [FACTS-MODULES-001](slices/FACTS-MODULES-001.md) (wave 3), [MODULES-001](slices/MODULES-001.md), [MODULES-002](slices/MODULES-002.md), [SCALAR-001](slices/SCALAR-001.md), [SCALAR-PATTERN-001](slices/SCALAR-PATTERN-001.md) |
| Delivery order | [SYNTAX-ERGO-001](slices/SYNTAX-ERGO-001.md) (step 3); [TEXT-CONST-001](slices/TEXT-CONST-001.md), [PRELUDE-RESULT-001](slices/PRELUDE-RESULT-001.md) (step 4) |
| Era 1 | [DERIVE-001](slices/DERIVE-001.md), [ERROR-COMPOSE-001](slices/ERROR-COMPOSE-001.md), [TRY-MARKER-001](slices/TRY-MARKER-001.md), [FLOAT-001](slices/FLOAT-001.md), [INTERP-001](slices/INTERP-001.md), [PATTERN-ALTERNATIVE-001](slices/PATTERN-ALTERNATIVE-001.md), [EXEC-ERGO-001](slices/EXEC-ERGO-001.md), [LOCK-PORTABLE-001](slices/LOCK-PORTABLE-001.md), [MODULES-003](slices/MODULES-003.md) |
| Era 2 | [Meta M1–M3](meta-architecture-freeze.md): ordinary CTFE, reflection/static control, structural constants, quotes/macros and user derives |
| Era 3 | [Meta M4](meta-architecture-freeze.md): Code inspection, transforms and quoted providers |
| Era 4 | Meta M5 build integration, Smart FFI, open sums and generative domains; [SCALAR-002](slices/SCALAR-002.md) parked |

### Types, generics and interfaces

Generic interfaces, opaque results, generators.

| Where | Slices |
| --- | --- |
| Landed | [IFACE-GENERIC-001](slices/IFACE-GENERIC-001.md), [IFACE-GENERIC-002](slices/IFACE-GENERIC-002.md), [CAPSULE-PRIVATE-DISPATCH-001](slices/CAPSULE-PRIVATE-DISPATCH-001.md), [ITER-DESIGN-001](slices/ITER-DESIGN-001.md) |
| Delivery order | [GENERIC-IFACE-001](slices/GENERIC-IFACE-001.md) (step 5, after its prerequisite UNSAFE-CAPSULE-CALL-001) |
| Era 1 | [IMPORTED-STATIC-MEMBER-001](slices/IMPORTED-STATIC-MEMBER-001.md), [DEFAULT-WITNESS-IDENTITY-001](slices/DEFAULT-WITNESS-IDENTITY-001.md), [DEFAULT-SELF-REPR-001](slices/DEFAULT-SELF-REPR-001.md), [OPAQUE-RESULT-001](slices/OPAQUE-RESULT-001.md), [IFACE-GENERIC-DEFAULT-001](slices/IFACE-GENERIC-DEFAULT-001.md), [GENERIC-EFFECT-001](slices/GENERIC-EFFECT-001.md), [GENERIC-SEND-BOUND-001](slices/GENERIC-SEND-BOUND-001.md) (the Send bound the async adapters need) |
| Era 2 | [CORE-GENERATOR-001](slices/CORE-GENERATOR-001.md) |
| Era 4 | named opaque types (`CORE-NAMED-OPAQUE-001`); HKT and specialization breadth frozen (P4) |

### Std breadth

What programs call: text, collections, parsing, IO.

| Where | Slices |
| --- | --- |
| Landed | [TEXT-001](slices/TEXT-001.md), [STD-KERNEL-001](slices/STD-KERNEL-001.md), [STDIN-001](slices/STDIN-001.md) |
| Delivery order | [STD-COLLECT-001](slices/STD-COLLECT-001.md) (step 5) |
| Era 1 | [TEXT-DEBUG-001](slices/TEXT-DEBUG-001.md), [STRING-001](slices/STRING-001.md), [UNICODE-001](slices/UNICODE-001.md), [PARSE-001](slices/PARSE-001.md), [ITER-TERMINAL-001](slices/ITER-TERMINAL-001.md), [ITER-ADAPT-001](slices/ITER-ADAPT-001.md), [HASH-001](slices/HASH-001.md), [HASHMAP-001](slices/HASHMAP-001.md), [TEST-001](slices/TEST-001.md), [BYTES-001](slices/BYTES-001.md), [QUEUE-001](slices/QUEUE-001.md), [CELL-001](slices/CELL-001.md), [FILE-ERROR-KIND-001](slices/FILE-ERROR-KIND-001.md), [NATIVE-TEXT-001](slices/NATIVE-TEXT-001.md) |
| Era 2 | [STD-TIME-001](slices/STD-TIME-001.md); [JSON-001](slices/JSON-001.md) and [META-JSON-001](slices/META-JSON-001.md); Process, Environment and Path completion |
| Era 4 | TZDB and globalization |

### Std owns its data structures

De-shimming: builtins move from the compiler into Buk (SB11).

| Where | Slices |
| --- | --- |
| Landed | [STD-ARCH-001](slices/STD-ARCH-001.md) (the program, SB1–SB15) |
| Era 1 | phase 1, declare first: [DECL-VIEWS-001](slices/DECL-VIEWS-001.md), [DECL-CONTAINERS-001](slices/DECL-CONTAINERS-001.md); phase 2, substrate: [ALLOC-PROTOCOL-001](slices/ALLOC-PROTOCOL-001.md), [RAWSTORAGE-001](slices/RAWSTORAGE-001.md), [RELATION-SOURCE-001](slices/RELATION-SOURCE-001.md); phase 3, implement in Std: [ARENA-001](slices/ARENA-001.md), [SYSTEM-ALLOC-001](slices/SYSTEM-ALLOC-001.md), [MIGRATE-HEAP-001](slices/MIGRATE-HEAP-001.md), [MIGRATE-HEAP-002](slices/MIGRATE-HEAP-002.md); system layer: [STD-SYS-001](slices/STD-SYS-001.md), [STD-PLATFORM-001](slices/STD-PLATFORM-001.md) |
| Era 3 | retire the trusted runtime bridges ([STD-RUNTIME-001](slices/STD-RUNTIME-001.md)) |
| Era 4 | Pool and fixed allocators |

### Async and concurrency

Execution, runtime, platforms.

| Where | Slices |
| --- | --- |
| Landed | the async compiler core (stackless state machines, execution inference) and the accepted runtime machinery design (decision AT1) |
| Era 3 | the eight-sprint [async sprint plan](async-sprint-plan.md): [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) (Sprint 1, verification foundation; eligible early as a recorded slot-in), [ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) (task core), [ASYNC-SCOPES-001](slices/ASYNC-SCOPES-001.md) (owned pending work), [ASYNC-WAITABLES-001](slices/ASYNC-WAITABLES-001.md) (waiting), [ASYNC-WORKERS-001](slices/ASYNC-WORKERS-001.md) (lanes and portable IO), then [ASYNC-WINDOWS-001](slices/ASYNC-WINDOWS-001.md) and [ASYNC-LINUX-001](slices/ASYNC-LINUX-001.md) in parallel, then [STD-RUNTIME-001](slices/STD-RUNTIME-001.md) (integration and the Beacon dogfood); [ASYNC-DARWIN-001](slices/ASYNC-DARWIN-001.md) waits for a hardware lane; [ATOMIC-SUB-001](slices/ATOMIC-SUB-001.md) |
| Era 4 | parallel iteration |

### Compiler front end and speed

Queries, verifiers, caches, artifacts.

| Where | Slices |
| --- | --- |
| Landed | [IMPORT-ONCE-001](slices/IMPORT-ONCE-001.md) (session imports 73.9% to 9.8%), capsule sharing, the in-process memo, [COMPILER-CACHE-001](slices/COMPILER-CACHE-001.md) (persistent per-user cache; bsum about 17 s to about 9 s warm), [WARM-BUILD-001](slices/WARM-BUILD-001.md) (repeated verification removed, tiered PGO off; warm 8.8 s to 5.5 s, cold 17.7 s to 9.3 s) |
| Delivery order | [BKI-ENCODING-001](slices/BKI-ENCODING-001.md) (step 5) |
| Era 1 | [GRANT-SCOPE-001](slices/GRANT-SCOPE-001.md), [VERIFY-CONSOLIDATE-001](slices/VERIFY-CONSOLIDATE-001.md), [QUERY-DRIVER-001](slices/QUERY-DRIVER-001.md), [HIR-COLLAPSE-001](slices/HIR-COLLAPSE-001.md), [BINDER-SPLIT-001](slices/BINDER-SPLIT-001.md) |
| Era 2 | source-free distribution (`DIST-001`, parked until before a public preview) |

### LLVM code generation and optimization

ABI, debug information, targets, OPT-GEN.

| Where | Slices |
| --- | --- |
| Landed | the native LLVM back end; the ordinary LLVM profiles of OPT-GEN-001 (`baseline`, `o2`, `o3`, `size`, `size-aggressive`); relation-driven parameter passing (VS1) |
| Era 1 | [ABI-INTEXT-001](slices/ABI-INTEXT-001.md) |
| Era 2 | [DEBUG-INFO-001](slices/DEBUG-INFO-001.md); Linux parity |
| Era 3 | the Darwin target ([ASYNC-DARWIN-001](slices/ASYNC-DARWIN-001.md)) |
| Era 4 | gated on named flagship workloads: OPT-GEN-002 (verified facts to LLVM: noalias, lifetimes), 003 (bounds checks, canonical loops), 004 (InternalAbi), 005 (fusion, storage specialization), 006 (byte and text idioms, vector plans), 007 (ThinLTO, PGO), 008 (runtime frames); SIMD. OPT-GEN-002 is the natural first step once MEMORY-SAFETY-001 and RELATION-SOURCE-001 make the relation facts trustworthy. |

### Flagship

The Era 1 proof.

| Where | Slices |
| --- | --- |
| Landed | [FLAGSHIP-001](slices/FLAGSHIP-001.md) stage 0 (`dogfood/bsum`, five modules; pain points #4 and #19 closed) |
| Era 1 | a flagship of at least 5K lines that meets the finish line below |
| Era 3 | Beacon, the concurrency dogfood |

## The Era 1 finish line

| Criterion | State | Closed by |
| --- | --- | --- |
| Multi-file program | done | [MODULES-001](slices/MODULES-001.md) |
| Reads files and standard input | done | Std.IO, [STDIN-001](slices/STDIN-001.md) |
| No `const One = 1` | done | decision D5 |
| Formatted output | done | [TEXT-001](slices/TEXT-001.md), [INTERP-001](slices/INTERP-001.md) (typed interpolation, width, alignment, float presentations) |
| Parses numbers, including floats | open | [PARSE-001](slices/PARSE-001.md) (f32/f64 landed with [FLOAT-001](slices/FLOAT-001.md)) |
| Groups with a HashMap | open | [HASH-001](slices/HASH-001.md), [HASHMAP-001](slices/HASHMAP-001.md) (after [DERIVE-001](slices/DERIVE-001.md), [RAWSTORAGE-001](slices/RAWSTORAGE-001.md)) |
| Has Buk unit tests | open | [TEST-001](slices/TEST-001.md) |
| Builds in under 5 s warm | open | [R2R-BUILD-001](slices/R2R-BUILD-001.md) landed for Windows with [COMPILE-SCALE-002](slices/COMPILE-SCALE-002.md): unchanged/private edit 0.729/2.508 s, forced dependency-warm 2.497 s ([evidence](assessments/compiler-performance-r2r-2026-10-05.md)); Linux execution is unqualified ([COMPILE-SCALE-003](slices/COMPILE-SCALE-003.md)). [COMPILER-CACHE-001](slices/COMPILER-CACHE-001.md) and [WARM-BUILD-001](slices/WARM-BUILD-001.md) landed; [WARM-BUILD-002](slices/WARM-BUILD-002.md) queued in lane C. |
| No hand-written `From` blocks | open | [DERIVE-001](slices/DERIVE-001.md), [ERROR-COMPOSE-001](slices/ERROR-COMPOSE-001.md) |
| No `Ignore()` helpers | open | [SYNTAX-ERGO-001](slices/SYNTAX-ERGO-001.md) |
| No `await` in synchronous code | open | [EXEC-ERGO-001](slices/EXEC-ERGO-001.md) |
| At least 5K lines | open | [FLAGSHIP-001](slices/FLAGSHIP-001.md) grows as each feature lands (P3) |

## Ladders

**Optimization** ([generated-program performance plan](generated-program-performance-plan.md)):
native back end and OPT-GEN-001 profiles (landed) → [ABI-INTEXT-001](slices/ABI-INTEXT-001.md) → [DEBUG-INFO-001](slices/DEBUG-INFO-001.md) → OPT-GEN-002 verified facts → 003 bounds and loops → 004 InternalAbi → 005 fusion → 006 text idioms and vector plans → 007 ThinLTO and PGO → 008 runtime frames → SIMD.
LLVM stays the general optimizer; Buk's own gains come from facts only Buk has.

**Async runtime** ([sprint plan](async-sprint-plan.md)): [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) (1) → [ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) (2) → [ASYNC-SCOPES-001](slices/ASYNC-SCOPES-001.md) (3) → [ASYNC-WAITABLES-001](slices/ASYNC-WAITABLES-001.md) (4) → [ASYNC-WORKERS-001](slices/ASYNC-WORKERS-001.md) (5) → {[ASYNC-WINDOWS-001](slices/ASYNC-WINDOWS-001.md) (6), [ASYNC-LINUX-001](slices/ASYNC-LINUX-001.md) (7)} → [STD-RUNTIME-001](slices/STD-RUNTIME-001.md) (8); [ASYNC-DARWIN-001](slices/ASYNC-DARWIN-001.md) is hardware-gated.

**Std de-shimming** (SB11): declare first ([DECL-VIEWS-001](slices/DECL-VIEWS-001.md), [DECL-CONTAINERS-001](slices/DECL-CONTAINERS-001.md)) → substrate ([ALLOC-PROTOCOL-001](slices/ALLOC-PROTOCOL-001.md), [RAWSTORAGE-001](slices/RAWSTORAGE-001.md), [RELATION-SOURCE-001](slices/RELATION-SOURCE-001.md)) → implement in Std ([HASHMAP-001](slices/HASHMAP-001.md), [QUEUE-001](slices/QUEUE-001.md), [ARENA-001](slices/ARENA-001.md), [SYSTEM-ALLOC-001](slices/SYSTEM-ALLOC-001.md), [MIGRATE-HEAP-001](slices/MIGRATE-HEAP-001.md), [MIGRATE-HEAP-002](slices/MIGRATE-HEAP-002.md)).
