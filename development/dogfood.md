# Dogfood

This document owns application dogfood purpose, start gate, flagship sequence,
evidence, and feedback.

The F# compiler is not language dogfood. A separate real Buk application from
scratch proves public language, Std, package, build, diagnostics, and tools.
All first-party dogfood follows [Buk source code standards](buk-code-standards.md):
it is a readability/ergonomics test as much as a capability test. Dogfood must
not become a feature parade whose source is dominated by mechanisms an ordinary
user should not need.

## bsum, the Era-1 flagship

[bsum](../dogfood/bsum/README.md) is the live flagship
([FLAGSHIP-001](../roadmap/slices/FLAGSHIP-001.md)): a streaming CSV/TSV/log
summary tool that grows with every Era-1 feature slice. Decision P3 makes each
feature slice land a real use in it in the same publication. Its stage table and
build-time log live in its README; every friction point met while writing it
is indexed with its owning slice or decision in
[PAIN-POINTS.md](../dogfood/bsum/PAIN-POINTS.md). A slice that fixes an entry
migrates the bsum workaround and deletes the entry in the same publication.
Its black-box test builds it from source and source-free and pins exact
stdout, stderr and exit status.

Rift and Weave below remain regression dogfood for the semantic core.

## Flagship sequence

The ratified first product domain is native infrastructure/data processing.
Rift proves sequential paths, IO, deterministic output and useful memory bounds.
Beacon proves bounded concurrent manifests with configurable capacity/workers,
cancellation and file cleanup. Remove Weave's phantom abstractions or redundant
Shared/Weak claims from application code when no real requirement needs them;
retain their semantic evidence as focused compiler fixtures. Product source
must not be required to demonstrate every advanced capability.

Qualification follows [benchmarking](../optimization/benchmarking.md). A 9/10
aspiration is not a capability state; independent behavior/review and usable
distribution are required. Follow the current [roadmap](../roadmap/roadmap.md)
for execution rather than restarting historical flagships below.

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
CLI/config parsing, bytes/text and difficult paths, collections, deterministic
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

Rift's settled source is also reviewed for negative usability signals:
forwarding-catch noise, per-function error wrappers, explicit relation syntax in
ordinary code, cloning/materialization only to satisfy borrowing, Operation used
as a default async wrapper, allocator plumbing after storage capture,
unnecessary erasure/boxing, `use` ceremony for storage-only values, or repeated
closure capture/parameter authority that the compiler can infer uniquely. Such
patterns repair canonical language/Std owners before they become examples users
copy.

After later milestones land, Rift may adopt networking, async, bounded
parallelism, or native integration only where they improve the real tool. Such
additions pressure the same public owners and are not prerequisites for the
Phase 5 Rift gate.

### Beacon concurrency ergonomics gate

Beacon is the primary application-level proof for structured-concurrency source
quality. Its normal partitioned-concurrency code must use principal closure
authority inference from
[`principal-closure-authority-inference-freeze.md`](../roadmap/principal-closure-authority-inference-freeze.md).

The designed Beacon/Thread/Runtime closure-spelling target is below. `entries`
is a MutableSpan; the complete dogfood must supply helper definitions, fallible
Scope/Spawn handling and outcome disposition omitted from this fragment:

```buk
let (left, right) = entries.SplitAtMut(mid);

Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(|| Process(change left));
        scope.Spawn(|| Process(change right));
    },
    in: arena,
);
```

not a transcription-heavy form that repeats `change` in outer capture lists,
closure parameters and child capture lists.

Dogfood must still prove the exact normalized semantics: both halves are Change
captures, the scope parameter is Change from its expected callback contract, and
Disjoint/backing/crossing proof remains mandatory. Less source ceremony is not
permission to weaken the relation solver.

An explicit capture list is acceptable only when Beacon intentionally selects a
real semantic choice such as early Take ownership, a Copy snapshot, or a pinned
capture set. If Beacon needs repeated capture modifiers solely to satisfy the
current compiler, record that as a language/compiler ergonomics defect and fix
the canonical owner before treating the source as settled dogfood.

As a readability pressure test, compare representative scoped-concurrency
snippets with idiomatic Rust `std::thread::scope`/equivalent structured code.
Buk intentionally keeps visible `change`/`take` at real authority-use sites; it
should not be noisier because the same authority is redundantly restated in
closure scaffolding.

**Bombaster is the later systems stress dogfood, not the first dogfood and not
an alpha blocker.** It begins only after the relevant async, C/FFI, concurrency,
allocation/storage, SIMD/performance, and platform capabilities are mature
enough to exercise honestly. Rift asks whether ordinary native Buk is pleasant
and reliable; Bombaster later pressures Buk as a high-performance systems
platform.

Evidence includes clean declared-input build, black-box tests, invalid-input
diagnostics, package/interface reuse, explicit allocator/runtime where needed,
supported-platform behavior, size/performance baseline, and recorded
public-surface friction. Ergonomic friction includes code that is legal and
sound but exposes a power-road mechanism without unique domain value.

Dogfood findings repair canonical owners. They never justify application-only
recognizers, hidden intrinsics, duplicate APIs, alternate pipelines, or
compatibility shims.

Dogfood does not prove every feature, broad platform parity, ecosystem
maturity, peak performance, or compiler architecture by itself. It proves a
real application can use the public product without private knowledge and with
the low-ceremony source style Buk promises.
