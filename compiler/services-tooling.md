# Compiler Services and Tooling

This document owns the compiler service and adapter boundary for CLI, editor,
formatter, docs, debugging, explain, maps, and tests.

Buk.Compiler assembles workspace, query, check, build, projection, maps,
formatting, and debug-information services. Results are snapshot-bound typed
contracts. Console/protocol rendering remains adapter-owned.

CLI parses arguments and renders. LSP translates requests. Formatter consumes
lossless syntax/trivia. Docs consume projection. Debug consumes compiler maps
and a real native debugger. Explain/maps render compiler facts. Conformance
calls services directly. No adapter owns a parser, loader, binder, semantic
cache, or artifact truth.

Supported-form/API discovery reports only the active compiler/cohort surface.
Reserved design examples never become available APIs by document lookup.
Compilation checks and execution of declared tests are separate results;
the test command must execute assertions and report failures truthfully.

Canonical repairs bind snapshot, exact file identities/fingerprints, diagnostic
cause, preconditions, replacements and expected public-contract effect.
Separate proven equivalent edits from choices requiring program intent.
Begin with single-file atomic application: reject stale/overlapping edits,
stage replacements, apply at the stated scope, then recheck through the same
service. Invalid transactions change no file. Multi-file transactions are
admitted only for a real fix, with interruption recovery and exact scope.
No AI-specific analyzer, parser, cache or repair semantics is introduced.

## Unified semantic explanation contract

`buk explain` is one compiler-service product surface over canonical semantic
facts, not a family of unrelated command implementations. Subjects select a
view over one snapshot-bound explanation model. The model may include, when
relevant:

```text
ownership / Look-Change-Take
failure and fallible-Take disposition
allocation / storage / StorageReclaim
borrowing / backing / invalidation / access
execution / suspension / crossing / blocking
Iterator protocol selection and ItemRelation
capability/effect authority
conformance / specialization
FFI / native link / ABI-layout evidence
meta / derive / generated provenance
query/rebuild cause and public-contract change
```

Every explanation has the same conceptual shape:

1. **subject** — stable source/declaration/expression identity in the current
   snapshot;
2. **normalized truth** — the semantic facts actually consumed by later stages
   and projected where public;
3. **cause/witness** — the smallest source operation, selected contract or
   authenticated boundary that introduced the relevant fact;
4. **consequence** — why the program is accepted/rejected or why an API/rebuild
   consequence follows;
5. **minimum repair** — only when a machine-proven semantics-preserving repair
   exists, with preconditions and expected public-contract effect;
6. **unsupported/unknown reason** — explicit when the active cohort cannot prove
   a stronger answer.

Human CLI rendering, structured JSON/protocol output, LSP hover/actions and
coding-agent consumption use this same result. An adapter may filter or format
fields but cannot recompute semantic truth or invent a different repair. Stable
public facts use `.bki` identities; compiler-private LoanId/OriginId/CFG/query
implementation details remain outside the ordinary model except in an explicit
expert debug view.

The initial paved command vocabulary is:

    buk explain ownership
    buk explain failure
    buk explain storage
    buk explain borrow
    buk explain execution
    buk explain iterator
    buk explain effects
    buk explain api

Existing specialist subjects such as specialization, optimization, FFI, link,
meta/derive, Unicode, temporal and concurrency remain views over the same
service contract as they land. Command spelling is adapter policy; the typed
explanation result and semantic facts are canonical. `buk explain api` reports
the normalized public contract, its origin/ceiling, source-free identity and the
API-diff consequence of the current candidate where available.

Planned surfaces include:

    buk check
    buk build
    buk emit hir|mir|llvm|asm
    buk explain ownership|failure|storage|borrow|execution|iterator|effects|api
    buk explain specialization|optimization
    buk expand [--derive]
    buk explain meta|derive
    buk bindgen
    buk explain ffi <symbol-or-wrapper>
    buk explain link
    buk unsafe-map [--json]
    buk layout <type>
    buk emit c-header
    buk explain unicode
    buk format
    buk doc
    buk test

Command spelling is adapter policy; queries/facts are canonical.

Expansion services render canonical generated Buk, receipts, exact dependency
reads, authority, budgets, artifacts, and multi-origin source maps. LSP provides
generated-source navigation and expansion lenses. Meta debugging traces the one
typed evaluator through retained query records; adapters never re-execute a
generator to invent another answer.

Formatting is deterministic, syntax-based, trivia-preserving, recovery-safe,
and idempotent. LSP overlays are immutable snapshot inputs with cancellation
and stale suppression. Hover/completion/navigation/actions use CLI-equivalent
semantics.

Ordinary hover/explain renders Look/Change/Take, values changed/taken, each
fallible owner's Returned/Transferred/Discharged/Committed failure disposition,
owned/borrowed result and finite backing/invalidator relation, execution ceiling,
allocation/storage/StorageReclaim, MustDrop cleanup, and crossing/affinity. It
never exposes LoanId, OriginId, RegionId, or PointId outside an explicitly
expert solver-debug view.

Borrow explain renders a lending Iterator's normalized ItemRelation preset and
exact finite expansion, source place, yielded item, backing, invalidator, last
use, conflicting `Next`/Change activation, and generation/reset/rewind witness.
It consumes solver facts and never infers forwarding or provenance from source
spelling.

Go-to-definition prefers current source, dependency source, tooling-companion
mapping, synthesized read-only declaration from the semantic index, generated
origin, or FFI wrapper/raw/treaty chain in that order. Rename stops honestly at
source-unavailable boundaries. LSP hover and ordinary binding load no generic
body or meta capsule merely to display a declaration.

Debug maps bind origins, symbols, lowered functions, locals, types,
ABI/layout, and artifact identity. The adapter never advertises process control
without a working backend.

All tools use the same query engine. Latency comes from reuse/cutoff/focus, not
duplicate compiler paths. Unsupported facts are omitted with an exact reason,
never guessed from spelling or LLVM names.

Each public query is named by `QueryKey<'T>`. The internal cache identity is the
printable name plus the exact result `System.Type`; callers cannot evaluate an
arbitrary string as an unrelated result type. Dependency records keep compact
printable names, while invalidation, cycle detection, cancellation, retry, and
fingerprint cutoff remain properties of the same serial in-memory executor.

Service results crossing snapshots contain stable keys/content hashes and are
rehydrated to current-snapshot handles. Stale dense IDs are never reused. A
rebuild-cause explanation is the query record's actual dependency/cutoff story,
not an adapter reconstruction.

FFI explain combines Raw/generated origins, logical native dependency, selected
target link input, treaty evidence, ownership and
retention witnesses, callback/blocking/thread policy, AbiPlan/LayoutPlan,
symbol/logical-dependency/LinkPlan facts, and unsafe categories. Header and unsafe-map services consume
typed query/projection facts; they never scan source or generated text.
Link explain renders the final deterministic order, transitive origin,
artifact/SDK identity, groups, whole-archive decisions, and runtime payloads
from LinkPlan/RuntimePackagePlan rather than reconstructing flags.

Unicode explain reports data/generator identity. Formatting explain reports
segments, formatter, sink, capture backing, allocation, and explicit locale
absence/presence. Optimization explain reports vector plan/blocker, logical and
physical lowering, proofs, tail, target feature/guard, and fallback. CLI/LSP
never rerun competing analyses.

Temporal explain reports nominal meaning, mapping/resolver, TZDB/schema/data
identity, clock source/domain, timeout versus cancellation, and persistence
choice. `buk explain concurrency <function>` and `buk concurrency-map [--json]`
report capture crossing/backing/join, active locks and abstract order paths,
blocking, suspension hazards, channel/permit ownership, atomic publication,
parallel plan/blocker, and definite/proven/potential/unknown classification from
the canonical query records.
