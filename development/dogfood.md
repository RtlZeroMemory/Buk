# Dogfood

This document owns application dogfood purpose, start gate, flagship sequence,
evidence, and feedback.

The F# compiler is not language dogfood. A separate real Buk application from
scratch proves public language, Std, package, build, diagnostics, and tools.

## Flagship sequence

**Rift is Buk's Phase 5 flagship dogfood application.** It is rebuilt from
scratch in Buk as a deterministic file/directory comparison CLI. Any previous
Rift implementation, behavior contract, or corpus may be consulted only as a
product/behavior reference; source is not ported, translated, treated as a
compiler oracle, or preserved through compatibility paths. Buk source, tests,
and package structure start cleanly from the frozen Buk surface.

Rift starts when modules/packages, strings/views, lists/maps, typed failure,
args, paths/files, formatting, JSON, and testing are usable through public
product APIs. It must not begin through compiler-source adoption or private
compiler hooks.

The first bounded Rift slice should naturally pressure filesystem traversal,
CLI/config parsing, bytes/text and hostile paths, collections, deterministic
ordering and diff algorithms, formatting, serialization/JSON, explicit storage,
resource handling, and black-box executable behavior. Do not force unrelated
features into Rift merely to exercise them. Its stable process contract is `0`
for equal inputs, `1` for valid differing inputs, and `2` for usage or
operational failure; deterministic output is suitable for byte-exact golden
corpora where the platform permits it.

Rift uses no private compiler API. It builds only through normal Buk package,
projection, Std, and tooling surfaces. Its checked black-box corpus is standing
regression pressure on language ergonomics, compiler correctness, package
boundaries, diagnostics, and Std behavior rather than a special compiler test
route.

After later milestones land, Rift may adopt networking, async, bounded
parallelism, or native integration only where they improve the real tool. Such
additions pressure the same public owners and are not prerequisites for the
Phase 5 Rift gate.

**Bombaster is the later systems stress dogfood, not the first dogfood and not
an alpha blocker.** It begins only after the relevant async, C/FFI, concurrency,
allocation/storage, SIMD/performance, and platform capabilities are mature
enough to exercise honestly. Rift asks whether ordinary native Buk is pleasant
and reliable; Bombaster later attacks Buk as a high-performance systems
platform.

Evidence includes clean declared-input build, black-box tests, invalid-input
diagnostics, package/interface reuse, explicit allocator/runtime where needed,
supported-platform behavior, size/performance baseline, and recorded
public-surface friction.

Dogfood findings repair canonical owners. They never justify application-only
recognizers, hidden intrinsics, duplicate APIs, alternate pipelines, or
compatibility shims.

Dogfood does not prove every feature, broad platform parity, ecosystem
maturity, peak performance, or compiler architecture by itself. It proves a
real application can use the public product without private knowledge.
