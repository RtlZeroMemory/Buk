# Incremental Compilation

This document owns invalidation identities, reuse, lifetimes, hashing,
telemetry, and clean/warm equivalence.

PublicContractIdentity covers canonical public semantics in .bki and controls
dependent binding/projection fan-out.

Principal local inference remains the default. Deliberate public ceilings pin
intentional guarantees, not every inferred fact. Preserved normalized contracts
preserve PublicContractHash; actual widening appears in API diff. Unrelated
conformances cannot perturb a principal solution. Implementation, generic,
const-executable and codegen consumers still invalidate on their own edges.

`PublicContractHash` is its stable cache-boundary form. Snapshot-local
PublicContractIdentity, TypeId, BodyId, ConformanceId, and other dense handles
are never serialized as reusable identity. Stable `PackageKey`, `ModulePathKey`,
`DefPathKey`, `TypeShapeKey`, `ConformanceKey`, and `BodyContentKey`, plus
RelationSummaryHash, GenericCapsuleHash, MetaExecutableHash, TargetOverlayHash,
ToolingHash, and NativeClosureHash, key cross-snapshot products. Reuse verifies
the stable payload and rehydrates fresh current-snapshot handles.

BodyImplementationIdentity covers a canonical body/private template. It changes
for implementation edits even when public contract does not.

An exported constant's value is part of the public contract, so changing it
changes PublicContractHash. A private constant is implementation: when its
value reaches only an exported generic's body, a change alters that generic's
GenericCapsuleHash and BodyImplementationIdentity and invalidates the
dependent instances, not PublicContractHash by itself.

CodegenIdentity covers concrete MIR, selectively imported body identities,
target, ABI, profile, runtime policy, optimizer inputs, and LLVM/toolchain.
For FFI it also covers the selected C classifier, consumed treaty/lowering
facts, link identity, and debug instrumentation policy.

A runtime-private edit with unchanged public contract does not semantically rebuild
dependents. Only codegen units recording the imported body become stale.

An exported compile-time-executed body edit changes its executable companion identity and
invalidates executions that consume it; equal output cuts off downstream work.

All reuse follows query edges. Equal canonical result fingerprint stops invalidation. Warm
and clean answers must match for identical declared inputs. .bki hashing
excludes comments, local spans, timestamps, machine paths, unordered order, and
private evidence.

Lifetimes are snapshot (sources/context/public summaries), body query
(typed body/HIR/generic MIR), pass (CFG/proofs/scratch), and codegen unit
(concrete MIR/plans/LLVM/object). Cache entries name backing generation;
eviction permits reclamation.

Evaluation-query lifetime owns scratch/transient values; snapshot/package owns
verified executables and semantic-view summaries; expansion-closure owns
receipts, generated inputs, and origin DAGs; content-addressed artifacts persist
only through build-graph references.

Parallelism may use file/body/module/call-graph/codegen-unit partitions but
preserves deterministic output/diagnostics. Generic MIR is canonicalized once;
instances key on body and type/value arguments.

Instance identity also includes normalized constructors/holes, associated
bindings, sealed specialization, iterator/adapters/error merge, callable
kind/capture/execution, ItemRelation, Collect target/error/storage, fallible
Take disposition, selected nominal
satisfaction for omitted `using` arguments, and auto-bound conformance-member identity.
The caller body identity, not the callee instance, owns the selected lexical
place and inserted ordinary argument. Meta
invocation, executable, result, provenance, artifact, and dynamic-view
dependencies are separate cutoff channels.

Shared codegen identity includes control-block storage provider,
atomicity/crossing mode, counter width/overflow policy, payload cleanup, and
runtime primitive policy.

Header/include/options, Clang/tool, target ABI, Raw model/source, treaty,
wrapper receipt, export, header, logical native dependency, target resolution,
ordered LinkPlan, runtime package plan, and artifact/SDK identities are separate
channels.
A treaty change invalidates affected wrappers; an unobserved header declaration
does not. Tool/target/classifier changes cannot reuse stale Raw or ABI plans.

Typed metadata definition/value/attachment identity invalidates only exact
semantic-view readers and affected public projection. Private unobserved
metadata cuts off; metadata never creates a runtime-code dependency by itself.

Unicode/globalization input, schema/generator/result identities invalidate only
observing operations. Format expressions key typed segments, formatter/sink,
captures, locale absence/presence, and materialization storage. Vector plans
key logical type/lanes/mode, proof generation, target/data layout, baseline/
permitted features, optimizer policy, and variant/fallback graph. Runtime CPU
observations never enter build caches.

Metrics include clean/warm no-op, body/public edit, .bki fan-out, per-query
invalidation/recompute/cutoff, project load, editor p50/p95, instances,
MIR/LLVM bytes, codegen hits, retained generations, and rebuild causes.
Thresholds require a corpus, environment, and noise model.

Preserve the unoptimized baseline and freeze corpus/hardware/noise and release
budgets before candidate optimization or measurement. Measure private/public/
docs edits, p50/p95, cancellation and retained generations. Investigate failed
budgets rather than moving thresholds after seeing results; ordinary unit
tests do not assert fragile wall-clock performance.

The compile-time scaling corpus (COMPILE-SCALE-001, decisions CS1–CS3) is
`pwsh ./tools/buk.ps1 scale`. It uses seed-driven generated Buk programs of
1k–50k lines with equivalent Rust crates, plus bsum. Every program checks its
own output. The command measures cold, warm and one-module-edit builds with
private caches, and `cargo build`/`cargo check` alongside. `bukc measure native`
splits the package compile into `sf-*` phase spans. The baseline, the gap to
Rust and the ranked fixes are in the
[2026-09-26 assessment](../roadmap/assessments/compile-scale-2026-09-26.md), and
the proposed budgets CB1–CB7 are in the
[slice spec](../roadmap/slices/COMPILE-SCALE-001.md#follow-up-proposed-budgets-for-the-owners-ruling).
Today every edit rebuilds the whole root package: there is no module-granular
reuse below the package, so a one-module edit costs a full warm build.

In-process library reuse is implemented by `LibraryCompilationMemo`. It keys
one compiled dependency library by its snapshot identity (manifest and source
bytes, dependency identities, resolved native inputs, target triple, profile
and toolchain) plus what that identity omits: compiler build and projection
cohort, full target, the root profile/toolchain read by dependent compilation,
the root-scoped RawFfi, trusted and canonical-Std grant scopes, request limits
and aggregate-work mode, and each direct dependency's key. Paths and grant
evidence receipts are excluded because neither reaches the emitted bundle or
object; an absent or different grant changes the key, and grant/receipt content
identities bracket key derivation and compilation so a concurrent authority
change fails closed rather than being retained. The value is the
producer-verified `.bki` bytes, object bytes and ordered request-work trace. A
hit replays that trace, so budgets, capacity outcomes and statistics equal
recompilation. Every build still materializes its
own staged files, and consumers admit bundles through the ordinary
authenticate/verify route. Only successes are retained, so a failed library
compiles again on every request and carries its own package source, with PRJ032
replacing a cascade caused by a missing grant. Successes live in a bounded LRU
(`BUK_LIBRARY_CACHE_ENTRIES`, default 64; `0` or an invalid value disables it)
where concurrent requests for one key compile it once. `bukc measure native`
reports `library-cache-key`, `-hit`, `-miss`, `-wait` and `-disabled` spans.
Within one compilation session (one `CompilationWork`), `ImportAdmission`
admits each imported bundle once. The session keys admissions by admission
identity (image bytes, trust key, package and cohort; see the projection
interface), serves an identical identity to every later consumer as a new
handle, admits changed bytes afresh and reports a rejected identity's first
rejection to its later consumers without admitting it again. An aggregate
session charges `imported-bytes` once per distinct admission identity through
distinct request-work charges. The memo's traces record those charges, and
replay applies the same once-per-identity rule, so a session's charged bytes
equal the sum of its distinct bundles whatever the memo already held.
`bukc measure native` reports `import-admission-hit` and `-miss` spans.
Projection trust remains the per-process ephemeral signer, so the memo itself
cannot outlive its process; cross-process reuse goes through the persistent
store below.

The persistent library store (COMPILER-CACHE-001, decisions OD4 and PC1–PC5)
is implemented. It is the second tier of the memo: an in-memory miss looks the
key up in the store before compiling, and a fresh compilation is published to
it. One per-user local key authenticates it. The key is an HMAC-SHA256 secret,
protected with current-user DPAPI on Windows and kept in a user-only file (mode
0600, in a mode-0700 directory under the user's configuration directory) on
Linux. A group- or world-accessible, foreign-owned or non-plain key or
directory is refused with a repair message. macOS (login Keychain) and other
hosts have no admitted store, so the cache is off there. Each entry is one file
whose HMAC binds the cache schema, the key identifier and the complete library
key (the in-process key above, which keeps full source identity, OC11) to the
exact producer-verified `.bki` bytes, the native-object bytes and the
request-work trace. An interface and an object from different entries can
therefore never be paired, and an entry renamed to another key is rejected.
Entries are published by atomic rename from a private temporary file in the
store directory and read once with bounds into a private array. A missing key
is generated once. A key store that cannot be used (no location, an unreadable,
malformed or refused key) disables the store for the build and never falls back
to unsigned entries; an unusable key is never replaced.

On a hit, the cached bundle, signed by the process that produced it, is
re-signed with this process's ephemeral projection signer. Only the manifest's
authority and signature change; every section and the public contract stay the
same. The bundle then passes the producer's ordinary authenticate/verify
admission. The memo retains, and the build materializes, exactly the admitted
image bytes, and each consumer then applies its own target and authority checks
(OC12). The producer likewise retains exactly the image it verified (the file is
read once, so a change during verification cannot be retained). A corrupt,
truncated, substituted, foreign-key or rotated-key entry, or one whose bundle
fails admission, is rejected with a recorded reason and rebuilt. The authority
bracket around a compilation fails closed, so a library compiled while grants
changed is neither retained nor published.

The store is `%LOCALAPPDATA%\Buk\cache\library-v1` (Linux:
`$XDG_CACHE_HOME/buk`), overridable with `BUK_CACHE_DIR`; `BUK_CACHE_KEY_DIR`
overrides the key directory. `BUK_CACHE_MAX_BYTES` caps its size (default
2 GiB, least recently used whole entries evicted; `0` turns it off).
`bukc cache clean [--rotate-key]` removes every entry and optionally the key.
Only the bukc host attaches the store. In-process hosts and aggregate sessions
(the numeric policy, PC4) do not use it. `bukc measure native` reports
`library-store-lookup`, `-hit`, `-miss`, `-rejected`, `-disabled`, `-admit` and
`-publish` spans and reason counters.

With the store warm, bsum's build is the root package compile, LLVM emission
and linking. WARM-BUILD-001 removed repeated verification from it (capsule
outcomes kept per admission, sealed MIR verified once, body-level borrow
catalogs derived once, the CodegenReady fingerprint taken by its only reader)
and runs bukc with tiered PGO off. Measured on a shared development machine
(interleaved runs on scratch caches, medians), bsum builds warm in 5.5 s instead
of 8.8 s and cold in 9.3 s instead of 17.7 s; managed allocation fell from
3.6 GiB to 1.6 GiB warm and from 11.5 GiB to 3.7 GiB cold. The rest of the warm
floor is mostly JIT warm-up: a ReadyToRun bukc with tiered PGO off measured
4.8 s median (4.1 s best), which
[R2R-BUILD-001](../roadmap/slices/R2R-BUILD-001.md) delivers.

A per-user key is not a security boundary against arbitrary code running as the
same user, which can read or use the key. Cache trust is separate from
distribution trust: the cache key is an HMAC secret, never a projection
signer, and a hit's staged bundle is signed only by the ephemeral key of the
process that used it. A hit therefore never makes an artifact distributable and
never satisfies a producer pin.

Tests edit private/public/docs-only inputs, prove cutoff, rehydrate an unchanged
product into new snapshot IDs, reject cross-snapshot dense-ID mixing, and prove
that tooling-only companion changes leave PublicContractHash unchanged.

Fine-grained identities separate TZDB bytes/generator, temporal schema,
monotonic/runtime policy, threading platform, target atomic plan, crossing
contract, lock summary, and parallel plan. A public crossing, resolver,
deadline-domain, atomic requirement, channel transfer, or reduction-policy
change invalidates dependents and is API-diff relevant; a private topology or
lock-representation edit that preserves projected facts cuts off normally.

## Meta request dependencies

The [Meta owner](meta-evaluation.md) separates executable/input identity,
semantic output, public contract, provenance and artifacts. A body-only change
can invalidate compile-time consumers without changing PublicContractHash.
Dynamic reads include negative index membership, delegated access, target,
features/profile, declared file bytes/membership and logical caller sites.
Equal Type identity never implies equal access. Cached results and failures
revalidate those inputs and current work/output limits. A destination-only edit
does not rerun evaluation; changed origins update tooling independently of
equal semantic output. Projected handles rehydrate under the current snapshot
and authority; stored process-local IDs are never reused as live entities.
