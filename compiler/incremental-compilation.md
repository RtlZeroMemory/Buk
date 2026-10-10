# Incremental Compilation

This document owns invalidation identities, reuse, lifetimes, hashing,
telemetry, and clean/warm equivalence.

Session measurement separates `consumer-imports` from `source-binding` within
the existing `BindModule` query. The former measures the actual import provider
once inside its lazy preparation; later reads do not count as preparation. The
provider has separate work accounting, so query exclusive time alone cannot
identify source binding cost. These spans are diagnostic accounting and do not
change query identity, authority capture, admission or work replay.
Nested import spans identify current library environment/staging, dependency
production/replay, admission, source demand selection, target overlays, wire
closure/merge, type catalog construction, declaration rehydration and generic
inventory. Candidate sessions pass their own diagnostic executor to the same
provider, so an edit records its own preparation while keeping the provider's
original work policy.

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

Authority scope has a separate `Buk.Project.AuthorityScope` owner. Signed v5
records bind every current requester and its downward dependency closure by full
source, while application/intermediate source outside those closures is excluded.
All graph locations/edges, complete manifests, native facts and build environment
remain bound. Compilation/memo keys continue to use the full snapshot identity:
an application edit can retain the grant and unchanged dependency product while
its executable recompiles. Current captured grants/receipts still bracket reuse.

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
Every source edit still rebuilds the whole root package: there is no
module-granular reuse below the package. An unchanged executable root can reuse
its authenticated physical compilation product as described below. The scaling
harness can interleave a preserved baseline compiler with the candidate; it
checks complete artifact filename sets and bytes, canonical `.bki` section
content, model output and cache hit/miss counts in every round.

`measure -Trace` and `scale -Trace -SessionEdits` profile the compiler process
for their existing native or retained-session requests. Profiled samples are
diagnostic only. The harness records the command and private cache environment,
requires nonempty NetTrace plus completed Speedscope output, and streams the
conversion check without retaining its event graph. Failed invocations and
conversion checks retain their fresh report and failure envelope. Request records
contain durations rather than start timestamps, so whole-session profile totals
cannot be presented as an edited-request-only attribution.

In-process library reuse is implemented by `LibraryCompilationMemo`. It keys
one compiled dependency library by its own identity (`OwnIdentity`: manifest and
source bytes, dependency aliases, resolved native inputs, target triple, profile
and toolchain, but not its dependencies' identities) plus compiler build and
projection cohort, full target, the root profile/toolchain read by dependent
compilation, the root-scoped RawFfi, trusted and canonical-Std grant scopes,
request limits and aggregate-work mode, and its **transitive dependency
closure** (decision ECUT1): for each member, in the closure's load order (direct
dependencies in declaration order, then breadth first, which also fixes the
imported catalogs' allocation order), its alias, package, authority scope and
the **interface vector** of the image this build admitted for it. The vector
(`Projection.interfaceVector`) holds five channel hashes: `PublicContract` (the
manifest's public contract), `Implementation` (every section's actual bytes and
the manifest without its `Authority` and `Signature`, so re-signing changes
nothing), `Companion` (`relations/*`, `native/*`), `Codegen` (`targets/*`) and
`Tooling` (`tooling/*`). Version 1 binds every channel, so a dependency is bound
by its whole produced image; a dependency edit that leaves that image unchanged
(a private, non-generic body edit) recompiles only that dependency, every
dependent and the root object hit, and the build relinks. An edit that shifts
source offsets inside a capsule (closure names carry offsets until ID1) changes
the image and misses. A dependency's sources reach only failure diagnostics,
which are never retained, and equal content under one projection signer gives
equal bytes (PKCS#1 v1.5 signatures are deterministic), so a replayed trace
names the same admission identities a recompilation would. Paths and grant
evidence receipts are excluded because neither reaches the emitted bundle or
object; an absent or different grant changes the key, and grant/receipt content
identities bracket key derivation and compilation so a concurrent authority
change fails closed rather than being retained. The value is the
producer-verified `.bki` bytes, object bytes and ordered request-work trace. A
hit replays that trace, so budgets, capacity outcomes and statistics equal
recompilation. Every build still materializes its
own staged files, and consumers identify their exact bytes through the ordinary
admission owner. Only successes are retained, so a failed library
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
The library memo also owns a successful-admission LRU with the same entry
limit and a total retained input-byte limit of 128 MiB. Each new work attaches
that cache before admitting dependencies. An exact identity may share its
immutable admission across requests; each consumer still receives a fresh
handle, applies its current authority and target checks and allocates current
semantic IDs. No request, consumer observation set or query callback is
retained. Admission failures remain request-local. Eviction or an image larger
than the retention limit causes ordinary admission, without changing its
outcome. The byte limit measures input images, not the heap occupied by decoded
facts. Capacity zero and diagnostic verification disable this process sharing.
Current imported-byte charging precedes both request and process lookups.
The same library memo owns one replaceable successful source-free closure/merge
receipt. Its guard covers ordered exact admitted images by reference, expected
cohorts, ordered required keys, both member-demand sets, actual positive and
negative catalog membership and current authenticated keys. It retains stable
wire facts and ordered relation/generic load recipes, including every earlier
closure round and duplicate load. A hit executes those original projection loads
on current consumers and reconstructs current generic-authority handles in their
original order. Overlay validation, source selection, work charging and fresh
semantic preparation remain outside the receipt. Failures never replace a
successful receipt. Capacity zero and diagnostic verification disable it.
Its separate retention caps are 128 MiB of distinct admitted input images,
32,768 load-recipe entries and 1,048,576 wire-table/definition rows and generic
HIR nodes. Crossing a retention cap runs the ordinary solver without publishing;
these are retention bounds, not solver budgets or decoded heap-byte estimates.
`bukc measure native` reports `import-admission-hit`, `-shared-hit` and `-miss` spans.
Projection trust remains the per-process ephemeral signer, so the memo itself
cannot outlive its process; cross-process reuse goes through the persistent
store below. The process creates its one signer lazily (PERF-PRODUCTS-001
T2.2), on the first seal, reseal or admission of a bundle it signs; a process
whose requests seal nothing never generates the key.

The library memo's role `import-facts` (PERF-PRODUCTS-001 T2.1) retains the
per-bundle import facts of exact admissions: for one admission and one target
triple, the verified target overlay (the triple's target section decoded and
checked against fixed-array realization, the public ABI type keys, the pointer
width and the async ABI set of every projected and capsule-private suspending
function) and the bundle sections that computation read. The key binds the
admission identity, the compiler build, the triple and the expected cohort, the
only inputs the computation reads; a miss computes on a fresh handle of the
shared admission, and hit and miss both replay its observation into the
consumer's own observation set, so a consumer observes exactly what it would
have computed. The observation is opaque and carries the admission identity;
replay accepts it only into a handle of the same admission. The target admission check, authority, grants, the merge of the
root's dependency overlays, catalog rehydration and preparation, declaration
preparation, the generic inventory and the wire receipt stay per compile, in
their existing order. The products, import-facts and selection-index tables are separate
instances of one single-flight LRU (`SingleFlightLru`) under the memo's entry
limit: concurrent requests for one key compute once, only successes are
published, and failures, exceptions and cancelled waits retain nothing.
Capacity zero and diagnostic verification disable the role; a bundle verified
outside admission has no admission identity and computes per compile, on the
consumer's own handle.
The role also retains each admission's selection indexes (templates, opaque
representations, represented declarations, applications by key and template,
members and cleanups by owner, fixed arrays), keyed by admission identity and
compiler build, which every closure round of every consumer reads instead of
rebuilding them. `bukc measure native` reports `import-facts-hit`, `-miss` and
`-wait` and `import-index-hit`, `-miss` and `-wait` spans.

The persistent package store (COMPILER-CACHE-001, decisions OD4 and PC1–PC5,
extended by CP1) is implemented by the same `LibraryArtifactStore` owner.
It is the second tier of the memo: an in-memory miss looks the
key up in the store before compiling, and a fresh compilation is published to
it. One per-user local key authenticates it. The key is an HMAC-SHA256 secret,
protected with current-user DPAPI on Windows and kept in a user-only file (mode
0600, in a mode-0700 directory under the user's configuration directory) on
Linux. A group- or world-accessible, foreign-owned or non-plain key or
directory is refused with a repair message. macOS (login Keychain) and other
hosts have no admitted store, so the cache is off there. Each entry is one file
whose HMAC binds the cache schema, role, key identifier and complete compilation
key (which keeps full source identity, OC11) to the receipt, native-object bytes
and request-work trace. A library receipt holds exact producer-verified `.bki`
bytes; an executable receipt holds only CodegenIdentity; ordinary object emission never renders LLVM text.
An interface and an object from different entries can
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

**Prepared Std** (PERF-PRODUCTS-001 T2.4). Library keys hold no root identity:
the root profile and toolchain read by dependent compilation equal every
package's own in one load, and grant scopes name only a package and its granted
rows. `bukc prepare [--profile <p>] <buk.toml>...` compiles each named library
package and its dependency closure through the ordinary dependency route, in one
process and memo, and writes no output; the attached store publishes every
compiled library. It reads authority fresh and reports ordinary diagnostics
(PRJ032 without the package's own grant; PRP001 for a non-library manifest).
`pwsh ./tools/buk.ps1 grants`, after the lib grants pass, runs it over every
`lib/*` manifest for the host target and the `baseline` profile, so a new
application's first build is served Std from the user's store when its grant
scopes equal the lib roots' (every consumer still admits the entries and applies
its own authority). `scale`'s `std` workload measures that first build
(`prepared`) separately from an empty store.

The current store is `%LOCALAPPDATA%\Buk\cache\package-v4` (Linux:
`$XDG_CACHE_HOME/buk`), overridable with `BUK_CACHE_DIR`; `BUK_CACHE_KEY_DIR`
overrides the key directory. `BUK_CACHE_MAX_BYTES` caps its size (default
2 GiB, least recently used whole entries evicted; `0` turns it off).
`bukc cache clean [--rotate-key]` removes every entry, every unheld per-output
lock file and optionally the key;
while another build holds the store's lock file for the whole wait (10 s) it
removes nothing and fails with "in use by another build".
An index file beside the entries (PERF-PRODUCTS-001 T2.6) keeps the accounting
eviction needs: an append-only journal, authenticated by the same key (each
record's HMAC chains the previous record's), of added, touched (hit) and removed
entries with the running total bytes and live count. Every publication, hit and
eviction updates it under the store's exclusive lock file, so a publication
under the cap reads the last record and appends one, and no publication or hit
enumerates the store directory. Eviction reads the journal once and retires
whole entries least recently used first (by journal sequence) until the store
fits its cap, never the entry just published, appending a removal record for
each. A hit appends its touch only while the entry is still present, and a
touch never revives a removed entry. After every publication and hit, a sweep
runs when the journal holds more than four records per live entry (plus 4,096)
or its header's sweep time is an hour old (or in the future): one enumeration
removes stale temporary files of interrupted writers and reconciles the journal
with the listing (known entries keep their recency, entry files the journal does
not know enter as least recent, records of missing files drop), and eviction
then restores the cap. A missing, foreign, malformed or unauthentic index is
rebuilt by the same sweep (recency from the entries' access times). So an entry
file published outside the journal escapes the cap for at most one sweep
interval. The index is accounting only: entries are still authenticated and
admitted on every hit. The store directory carries the protocol version
(`package-v4` since the index, PERF-PRODUCTS-001 ruling R39), so compilers of an
older protocol, which publish without index records, never share it.
Only the bukc host attaches the store. In-process hosts and aggregate sessions
(the numeric policy, PC4) do not use it. `bukc measure native` reports
`library-store-lookup`, `-hit`, `-miss`, `-rejected`, `-disabled`, `-admit` and
`-publish` spans and reason counters; executable receipts use the corresponding
`executable-*` names. Library receipts are bounded at 16 MiB, executable receipts
at 1 KiB, completed-link receipts at 64 KiB, objects at 256 MiB and work traces at 4 MiB. Exact encoded UTF-8 and
length-prefix sizes are checked before encoding allocates a receipt. The version-4 store reads no prior schema or directory. Historical LLVM texts are not
retained or serialized in ordinary compilation receipts.

Executable reuse is physical reuse under exact compiler, package, source,
transitive closure (interface vectors of the admitted imports and authority
scopes), target, profile, toolchain, grant-scope, work-limit and CodegenIdentity
inputs: the executable key is the library key derivation over the root plus
CodegenIdentity. It is enabled only when the CLI has attached an enabled
persistent store and the request is not aggregate work. Every build still
loads and admits dependencies and brackets compilation or reuse with authority-input
checks. An unchanged physical hit replaces import preparation only when every
direct and transitive admitted manifest and section's expected hash and actual
bytes match, excluding ephemeral re-signing. A miss prepares imports under the
current consumer's authority and target inside captured compilation work.
Grant and generated-receipt images are captured once with request bounds;
keys, binding, import admission and diagnostic coverage use that same authenticated
graph. A grant that disappears and returns during a request cannot mix an
ungranted key with granted compilation. Only a successful ordinary compilation produces a receipt. A hit replays
its ordered request-work trace and writes fresh staged object bytes; the link
then follows the completed-link rule below.

A completed-link receipt (decision XR1, PERF-PRODUCTS-001 T2.5) lets an
unchanged build skip link-plan verification, the linker process and runtime
payload copies. It applies only when executable reuse applies (an attached
enabled store, no aggregate work, no diagnostic verification) and the link plan
is closed (`LinkPlan.closed`: every file the plan names is an explicit,
identified plan input, which is the msvc plan with `/nodefaultlib`; a clang
driver plan on Linux also reads the driver's own implicit inputs, so Linux
always links). On every route the linker starts without the `LINK` and
`_LINK_` variables, which would add arguments and `@response` files that no
plan verification or lease observes (decision LK1b), so the verified canonical
arguments are everything it is told. Dependency admission, the authority brackets and the physical
compile or executable-store hit run first, exactly as without it, and the
objects and interfaces are published by the same write-if-changed step. The
plan is then created with the link's lease, and its receipt key binds the
compiler identity, the executable key, the target, the linker path and its
recorded and current leased identities, every argument, each linked object's
path and SHA-256, the system and SDK libraries with their identities, every
native input with its recorded and current identity, the native order, every
runtime payload with its recorded and current source identity, the output path
and the complete environment the linker is launched with (ruling R16). The key
binds what the plan and the link scope's leases bind and what the linker is
told; it does not observe files the linker might read on its own beyond them,
which is why only closed plans use it. The store entry
(role `link`, file prefix `link-`, bounded at 64 KiB) holds the executable's
SHA-256 and each payload destination with its SHA-256, authenticated like every
entry; it certifies outputs only and never makes a bundle or object trusted. On
a hit whose executable and payloads still hash equal, the build returns the
same result the full route returns; a miss, a rejected entry or a changed or
missing output links, copies payloads and then publishes the receipt. One
per-output lock (`locks/<SHA-256 of the canonical output path>.lock` under the
store, exclusive; ruling R39) spans the object writes, the receipt check, the
link, the payload copies and the publication, so a concurrent build of the same
output waits, without a bound but cancellable (ruling R44; the OS releases a
dead holder's lock), and a receipt records only its own link. Only a lock file
that cannot be created at all leaves the build linking without a receipt
(`link-store-output-lock-unavailable`). Every lock attempt opens the file under
the store's index lock, under which sweeps (lock files unheld for a sweep
interval) and `cache clean` (every unheld lock file) delete them. Counters
`link-store-hit`, `-miss`, `-outputs-changed`, `-rejected:<reason>`,
`-open-plan`, `-output-lock-unavailable` and `-publish-failed:<reason>` and spans `link-store-lookup`,
`link-receipt-key` and `link-store-publish` record the disposition.

The receipt contains no reusable dense semantic handles. Returned Bound, HIR,
MIR and LLVM inspection values share one lazy ordinary compilation of captured
immutable sources, admitted import images, authority and diagnostic formatting,
under fresh request accounting. Inspection never rereads a subsequently edited
source file or extends the original request's work trace. LLVM inspection then
re-emits the captured sealed Codegen plan, symbol map and async anchors through
the same native owner. Only managed strings escape that scope; lazy values
retain no native context, module, target machine or temporary path. `BUK_LLVM_VERIFY_EACH=1`
bypasses both in-memory and persistent compilation reuse, so diagnostic
verification always executes. Corrupt receipts, role/key substitutions, failed
compilations, cancellation and capacity outcomes are never accepted as hits.

Before executable receipts, a store-warm bsum build still compiled the root,
emitted LLVM and linked. WARM-BUILD-001 removed repeated verification (capsule
outcomes kept per admission, sealed MIR verified once, body-level borrow
catalogs derived once, the CodegenReady fingerprint taken by its only reader)
and runs bukc with tiered PGO off. Measured on a shared development machine
(interleaved runs on scratch caches, medians), bsum builds warm in 5.5 s instead
of 8.8 s and cold in 9.3 s instead of 17.7 s; managed allocation fell from
3.6 GiB to 1.6 GiB warm and from 11.5 GiB to 3.7 GiB cold. The rest of the warm
floor in that experiment was mostly JIT warm-up: a ReadyToRun bukc with tiered PGO off measured
4.8 s median (4.1 s best), which
[R2R-BUILD-001](../roadmap/slices/R2R-BUILD-001.md) delivers.

The user compiler publisher landed with COMPILE-SCALE-002 for Windows.
Its ordinary development build remains IL; a separate SDK ReadyToRun publish
reuses unchanged assembly images behind exact IL, outgoing reference-catalog, toolchain,
pack and publisher guards. R2R preserves module MVIDs, so physical compilation
keys also bind the actual loaded compiler/FSharp images; authority identities
continue to bind the unchanged IL contract.
The [frozen Windows comparison](../roadmap/assessments/compiler-performance-r2r-2026-10-05.md)
measures JIT/R2R bsum private edits at 4.047/2.508 s and unchanged builds at
1.011/0.729 s, with strict native/BKI parity. The leaf compiler edit recrosses
one image; a Semantics edit recrosses its five-image affected catalog closure.
No-op publication recrosses none. GC tuning is not retained. Linux execution is
unqualified ([COMPILE-SCALE-003](../roadmap/slices/COMPILE-SCALE-003.md)). The older warm figures above
describe their historical experiment, not this installed image.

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
