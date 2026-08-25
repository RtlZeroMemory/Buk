# Greenfield Engineering Rules

This document owns replacement, deletion, one-owner, and no-placeholder law.

Git history is the archive.

When B replaces A, delete A in the same change. Replacement is incomplete while
the superseded owner remains reachable.

Do not retain replaced production code under names suggesting superseded,
transitional, deprecated, temporary, fallback, shim, or versioned variants. Do
not keep alternate pipelines, dead feature flags, or commented-out
implementations.

Remove owner-only tests, configuration, docs, schemas, diagnostics, dependency
edges, flags, adapters, and status rows with the behavior. A translation layer
requires active-goal authorization naming the external consumer, exact surface,
evidence, owner, and bounded removal condition; it is never speculative.

Production has one parser, semantic owner, HIR path, MIR, borrow solver,
projector, query executor, typed compile-time evaluator, semantic-view schema,
generated-input admission route, LLVM backend, package loader, and diagnostic model.
Unsupported shapes are diagnostics/blockers, never alternate-route success.

Every architecture replacement reports:

    ADDED OWNER
    DELETED OWNER(S)
    DELETED TESTS / CONFIG / DOCS
    SEARCH PROOF OF ZERO STALE OWNER REFERENCES

Do not merge empty future interfaces, one-implementation factories, unused
configuration, semantic TODO/FIXME placeholders, fake unsupported success,
proof-only execution routes, duplicate schemas, or inactive architecture
switches.

If work exposes a wrong causal owner, repair the smallest coherent final owner
and delete the obsolete route. Unrelated debt remains separate.
