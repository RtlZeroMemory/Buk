# Incremental Compilation

This document owns invalidation identities, reuse, lifetimes, hashing,
telemetry, and clean/warm equivalence.

Session measurement separates `consumer-imports` from `source-binding` within
the driver's `Bind` query. The former measures the actual import provider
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
Physical compiles measure each driver phase under its route's span names:
`sf-parse`, `sf-bind`, `sf-hir-lower`, `sf-hir-verify`, `sf-mir-*` and
`source-free-abi-plan` for roots, dependent libraries and source-free
consumers; `leaf-parse`, `leaf-bind`, `leaf-hir-lower`, `leaf-hir-verify`,
`leaf-mir-*` and `leaf-abi-plan` for libraries without dependencies (ruling
R22). A root parses once: its import selection reads the driver's parsed tree.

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
preserves deterministic output/diagnostics. The delivered routes are body binding,
MIR stages and native partitions (see the Sprint 5 boundary below). Generic MIR is canonicalized once;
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
dependent and the root object hit, and the build relinks. An edit that only
shifts source offsets cuts off too: closure and defer names and capsule unsafe
positions are offset-free (decision ID1). A dependency's sources reach only failure diagnostics,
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
(`BUK_LIBRARY_CACHE_ENTRIES`, default 64; `0` or an invalid value disables it;
a process input read once at startup, so a compile host keeps the value of the
environment it started in and ignores later requests' values) where concurrent requests for one key compile it once. `bukc measure native`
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
rebuilding them. The indexes also hold the identity facts every round used to
recompute over the whole bundle (PERF-VERIFY-001 T3.13): the declarations by
key, the capsule-bearing declarations by key text, the symbolic identity claims
in claim order with the keys they already disagree on, the identities the
bundle occupies and its generic parameter keys. Each is a function of the
admitted bundle alone; a round merges the selected capsules' private part into
them in the order the full computation would see it. A round verifies its
selected conformances against one `ConformanceVerificationContext` (the
scalar declaration budget, application and array indexes, constant parameters
and terms, associated type slots, built once), and a closure computes each
capsule's public keys once per capsule hash. Every round still verifies every
selected conformance: a conformance's verdict depends on the whole selection,
in both directions, so no verdict is carried to a later round.
`bukc measure native` reports `import-facts-hit`, `-miss` and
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

Native physical reuse additionally requires a complete loaded-image observation.
One root-owned ToolchainFileLease spans dependency/root emission, global cleanup
admission, object/root receipt publication and linking; nested memo, driver Emit
and session ObjectFile consumers borrow its status. Link inputs use that same
scope. Refusal keeps semantic preparation and demand/work accounting, emits fresh
native objects, and serves/publishes no retained native artifact or link receipt.
File hashes alone cannot certify a same-provider export rebind, so the witness
also binds typed IAT and delay-module slot relations (S5-R63/R71). Native
partition objects are cached per partition under a read-complete sliced
identity (`buk.native-leaf.v2`); the root receipt keeps its complete-input key.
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
compiled library, and a library a compile host serves from its memory is
published to a request store that lacks its entry, so host and one-shot leave
the same store contents (PERF-PRODUCTS-001 R53). It reads authority fresh and reports ordinary diagnostics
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
Only bukc command-line requests use the store, one-shot or served by the compile
host. Each request selects it from its own environment (`BUK_CACHE_DIR`,
`BUK_CACHE_KEY_DIR`, `BUK_CACHE_MAX_BYTES` and the platform locations), and a
disabled store's reason is printed once per request in human mode. In-process hosts and aggregate sessions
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
CodegenIdentity. It is enabled only when the request's persistent store is
enabled (a command-line request) and the request is not aggregate work. Every
build still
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
missing output links, copies payloads and then publishes the receipt. The
linker runs the verified plan relocated to the build's private staging
directory: it reads build-private copies of the linked objects and writes a
build-private executable, which is then copied into place (written only when
its bytes change). The receipt records that staged executable's SHA-256 and,
for each payload, the identity of the leased source the build copied, so a
receipt records only the build's own link whatever any other writer does to
the outputs (a store-disabled build, a build with another store, another
compiler or any other process); a later overwrite shows as
`link-store-outputs-changed` (PERF-PRODUCTS-001 R53). The linked bytes do not
depend on the output or object paths (the msvc plan links `/Brepro` without
debug information; the parity goldens, captured from direct links, still hold).
One per-output lock (`locks/<SHA-256 of the canonical output path>.lock` under
the store, exclusive; ruling R39) spans the object writes, the receipt check,
the link, the payload copies and the publication, so a concurrent build of the
same output sharing the store waits, without a bound but cancellable (ruling
R44; the OS releases a dead holder's lock). Only a lock file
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
retain no native context, module, target machine or temporary path. The request's
verification policy (`BUK_VERIFY`, decision VC1) is a field of every library and executable key,
so a Paranoid build never reuses a Production product; its own products are memoized and stored
under Paranoid-keyed entries. Per-function MIR query products recompute under
Paranoid and compare reused products under Shadow; the old reuse-fact and
certificate owners are deleted. Corrupt receipts, role/key substitutions, failed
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
Native physical identities additionally bind the fixed resolver's actual image
closure, import target RVAs and delay-module slot relations through one live
observation and the same held file lease. Current checks precede physical hits,
work replay and publication. A late refusal suppresses native query retention and
dependent physical ancestors through existing cacheability, retaining independent
semantic products. Physical authority is exactly the observed identity; the
interim unconditional refusal (S5-R75) was removed after the complete Windows
startup, hostile and all-consumer qualification (S5-R79).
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

## Request inputs

Every command runs as one `BuildRequest`: its arguments, absolute working
directory, complete environment snapshot, output and error writers, warning sink,
cancellation token and whether the user's persistent store applies. The one-shot
CLI builds it from its own process at entry; the compile host builds it from the
client's request. A process block can hold one name twice under the platform
comparer (Windows `Path` and `PATH`, from MSYS, Cygwin or Python); the snapshot
then keeps, for each distinct name, the value the OS lookup returns (the first
entry in the block) under the ordinally first spelling, so it never depends on
enumeration order (PERF-PRODUCTS-001 R55). `BuildRequest.fs` is the only compiler code that reads the
process environment, current directory, console or temporary path (an
architecture test pins this). Below the entry the request is passed explicitly:
`CompilationWork.Request`, `CompilerSession.Request`, request-first driver entries
and explicit parameters derived from it (for example the backend's verify-each
flag). No build reads ambient process state, so a cache sees every input it reads.

- Path arguments (each command's manifest, root or input, both `explain api`
  manifests, `--out`, `--build-out`, `--report`, `--edit-source`) are joined to the
  request directory at entry without normalization; member, module, dependency,
  target, profile and package names stay as written, and so does
  `numeric-policy verify-inputs`' report path (its text is the report's capacity
  key; its reader opens it against the request directory). A Windows
  drive-relative argument (`D:x`) depends on a per-drive directory no environment
  block carries: the one-shot CLI resolves it as before, and the compile host
  refuses a request that contains one (the client runs such a command one-shot).
- The temporary directory is the platform rule `Path.GetTempPath` applies
  (Windows `TMP`, `TEMP`, `USERPROFILE`, then the Windows directory; Linux
  `TMPDIR`, else `/tmp/`) over the request's environment and directory.
- Child processes (the linker, Clang, a measured executable) receive
  exactly the request's environment and, unless the caller names another, its
  directory. A bare program name is searched as the platform searches it with
  the request's directory and `PATH`; a name found nowhere fails with
  `Process.Start`'s own message. Every child reads an empty, closed standard
  input on both routes (a host has none, and a measured program's result must
  not depend on the route). A cancelled request (its host client disconnected)
  ends the wait, kills the child's process tree and fails as cancelled, so a
  program that never ends cannot hold the host (PERF-PRODUCTS-001 R55).
- Linker discovery reads the request's directory and `PATH`; the Linux `which
  clang` memo is keyed by both and retains no failure. The MSVC static runtime
  pair is looked up on every link (a bounded walk of the Visual Studio layout),
  never kept for the process.
- Below the entry every path is absolute: a path is completed against the request
  directory (`Path.GetFullPath(path, request.WorkingDirectory)`) or, where no
  request is in scope, normalized by `AbsolutePath.normalize`, which refuses a
  relative path. The architecture test also bans single-argument
  `Path.GetFullPath`, `Environment.ExpandEnvironmentVariables` and `Process.Start`
  outside `ChildProcess` (ruling R46).

## Compile host

`bukc host [--pipe <name>] [--idle-timeout <seconds>] [--heap-ceiling <bytes>]`
serves bukc commands for one user from one long-lived compiler process (decision
HOST1). Each request runs through the same `Program.execute` as the one-shot CLI,
as its own `BuildRequest`, so its stdout, stderr, exit code and output files equal
the one-shot command run in the client's directory with the client's environment.
What survives between requests is what a one-shot process would recompute
identically: `LibraryCompilationMemo.shared` (successful library and executable
products, admissions, the wire closure), the toolchain file leases and the
content-keyed authority-fact cache. Authority, grants and target checks run fresh
in every request (OC12); failures, cancellations and capacity outcomes are never
retained, and neither is a time-dependent observation (a toolset found or not
found). Toolchain file leases keep records only for toolchain and SDK files; a
link drops its objects', native inputs' and payloads' records when it ends. A
persistent store is remembered per configuration, which includes the content of
the cache key file, so a key another process rotates selects a new store on the
next request (ruling R46).

- **Pipe.** The default name is `buk-<user SID (Windows) or effective uid
  (Linux)>-<identity>`, where the identity is the first 16 lowercase hex digits of
  SHA-256 over the exact bytes of `ready-to-run.json` in the host executable's
  directory (`AppContext.BaseDirectory`; the host starts only under its self-contained
  apphost), or,
  without that file, over UTF-8 lines
  `<file name>:<lowercase hex SHA-256 of the file>\n` for the directory's top-level
  `*.dll` and `*.json` files (ordinal, case-sensitive extensions) and the host
  executable (`bukc-host` or `bukc-host.exe`), in ordinal file-name order
  (decision R5, rulings R23 and R31). The pipe is created `CurrentUserOnly`, so
  only the creating user can connect and a client can check the server's owner;
  its first instance is also `FirstPipeInstance`, so a pre-existing pipe of that
  name (a second host or a squatter) makes `bukc host` exit 2. A host on one
  machine cannot be tested against another user's client; the ACL test checks
  that the pipe's access rules name only the current user.
- **Framing.** One request per connection. A frame is a 4-byte little-endian
  unsigned length `N` (1 to 16,777,216) followed by `N` bytes of UTF-8 JSON (one
  object, no BOM). The client sends exactly one frame,
  `{"argv":[...],"cwd":"<absolute>","env":{"NAME":"value",...}}`: `argv`
  excludes the program name, `cwd` is fully qualified and `env` is the client's
  whole environment block (names unique under the platform comparer); nothing
  else is sent (no standard input). Each member appears once, and every string
  must be valid UTF-16: an `argv`, `cwd` or environment name or value with an
  unpaired surrogate (legal in Windows command lines, environments and file
  names) cannot pass through a JSON string exactly, so the client runs such a
  command one-shot and the host refuses it. The host answers with zero or more
  `{"stream":"stdout"|"stderr","data":"<base64>"}` frames in write order, then
  exactly one `{"exit":<int32>}`, and closes. `data` is base64 of the UTF-16LE
  code units the command wrote (exact for every string, unpaired surrogates
  included; ruling R46), at most 1,048,576 code units per frame and never split
  inside a surrogate pair; the client decodes it and writes the text through its
  console writers, so the bytes equal a one-shot process in the same console. A
  malformed request (invalid UTF-8 or JSON, a repeated or unknown member, text
  that is not valid UTF-16, a name repeated under the platform comparer), a
  request whose `argv` holds a Windows drive-relative path (`D:x`, ruling R27)
  and a request for `host` itself are refused: the host writes
  `bukc host: refused request: <reason>` to its own standard error and closes
  the connection without an exit frame (R30 as amended by PERF-PRODUCTS-001
  R55). A connection that ends before its exit frame, refused or failed, is a
  host failure; the client then runs the command one-shot (ruling R22) and never
  prints a refusal as the command's result.
- **Scheduling.** The host runs one request at a time in arrival order; requests
  for other workspaces queue. A client that disconnects (or sends anything after
  its request) cancels its request; a cancelled request that is still queued never
  runs. A client must send its request within 10 seconds of connecting.
- **Lifecycle.** At startup the host makes its image directory its current
  directory, so it holds no client's directory open. It exits 0 after
  `--idle-timeout` seconds (default 600) with no running or waiting request,
  counted from the end of its last request or from startup; after a request that leaves the managed
  heap (`GC.GetTotalMemory`) above `--heap-ceiling` bytes (default 4 GiB); and
  after `cache clean`, which also drops its memory (ruling R28). Queued requests
  are served before it exits; the next client starts a new host. A request that
  ends in an unhandled exception closes its connection without an exit frame,
  drops the queued connections the same way (their clients run one-shot) and the
  host rethrows the exception. `BUK_LIBRARY_CACHE_ENTRIES` is read from the host's
  own start environment (ruling R28). The runtime configuration stays workstation
  GC; the client starts the host with `DOTNET_gcServer=1` unless the user set
  the variable (ruling R8, decision SGC1).
- **Client.** `bukc` (NativeAOT) removes its own control variables, `BUK_HOST`
  and `BUK_CLIENT_ROUTE_FILE`, from its environment before it snapshots the
  request, so the forwarded request and its one-shot child see the same
  environment and a link receipt keyed by the linker's environment does not
  depend on the route (PERF-PRODUCTS-001 R56). Only a host it starts gets that
  environment plus `DOTNET_gcServer=1` unless the user set the variable
  (`ClientRoute.hostStartEnvironment`); the compiler reads no `DOTNET_`
  variable, so the request inputs stay equal (decision SGC1; PERF-VERIFY-001
  T3.16(b) reverted the one-shot part of PERF-PRODUCTS-001 R47). It runs one-shot (one
  `bukc-host` process with its own standard streams) for `BUK_HOST=0`, the `host`
  command, a drive-relative argument, text a JSON string cannot carry, an
  environment name repeated under the platform comparer, an IL image without
  `BUK_HOST=1`, an unreachable host and a host that ends or refuses before the
  exit frame. On Windows the one-shot child runs in a job object with
  kill-on-close that the client holds, so killing only the client also ends the
  compiler and the processes it started; on Linux the child is not bound to the
  client (R55). When `BUK_CLIENT_ROUTE_FILE` names a file, the client writes the
  route it took there, `host <pipe>` or `one-shot <reason>` (`BUK_HOST=0`,
  `host-command`, `drive-relative`, `untransportable-text`,
  `repeated-environment-name`, `il-image`, `no-host`, `host-ended`): a documented
  diagnostic for tests and `scale -ViaHost`, which nothing else reads (R56).
- **Native diagnostics.** Text that native code writes to the process's own
  standard error (LLVM's `errs()`, for example the failure text of Paranoid's
  per-pass verification, `BUK_VERIFY=paranoid`) goes to the host's stderr, not to the request's
  frames. It appears only in that diagnostic mode; run a command one-shot to see
  it.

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

## Sprint 4 retained query boundary

PERF-IDENTITY-001 retains successful Internal Body/MIR/driver products on one
typed workspace executor. Complete query limits and measurement mode separate
workspaces; session products additionally bind snapshot, ImportScope and
verification policy. A current authority capture/check still precedes reuse.
The physical compilation store and query backing share the existing completion
owner: an explicit whole-root physical hit preserves one prior ordinary
semantic generation plus current reaches, while ordinary compilation replaces
that generation and outer failure releases it. Consecutive cached snapshots do
not accumulate generations.

Repair candidates use CompilerSession.WithCandidate and release their parent
after all callbacks. Equal complete limits use an independent Nested accounting
scope; unequal limits use a fresh executor. Each scope counts unique Demand
identities, including cached child traces, without treating work replay as new
evaluation/depth attempts. Candidate-only Internal products sweep at outer
completion. [Query engine](query-engine.md) owns the detailed lifetime contract.

The frozen whole-closure import bottom layer was not wired. Its unused ImportLayer
API was deleted under R114; active Imports and authenticated preparation remain.
Body HIR granularity, fine lookup-answer dependencies, stable MIR translation,
substitution products, instance reuse and cross-target receipt dedup are priced
in [PERF-PARALLEL-001](../roadmap/slices/PERF-PARALLEL-001.md). Explain-borrow has
a separate [second-carry slice](../roadmap/slices/EXPLAIN-BORROW-QUERY-001.md).

## Sprint 5 parallel and partitioned boundary

PERF-PARALLEL-001 adds parallel execution without changing any product. Every
result (diagnostics, `.bki` bytes, objects, executables, work counters and
capacity outcomes) is identical for every job count and between fresh and
incremental builds; jobs never enter a key or an output (JOBS1).

- **One worker budget.** `Buk.Base.WorkerBudget.shared` is the process-wide
  counting ceiling (logical CPUs). A request chooses its width from
  `bukc build --jobs`, then `BUK_JOBS`, then the default (logical CPUs for the
  CLI and the compile host, 1 for in-process tests), clamped to the ceiling.
  Concurrent requests of one compile host share the ceiling. Waits surrender the
  waiter's permit; `Map` returns results in canonical input order.
- **Work capture and replay.** Workers never touch the request's
  `QueryExecutor`. Each worker task records into its own `QueryWorkRecorder`; the
  canonical caller replays the captured charges through
  `QueryExecutor.ReplayWorkOrRaise` in canonical order, so the first capacity
  crossing, terminal work and diagnostics (DS1) equal the serial execution.
  Production numeric-policy mirWork stays 5,344,379.
- **Bodies.** Ordinary bodies of a frozen declaration layer bind on private
  worker forks and merge in header order through the one replay/commit owner;
  a failed body stops later merges. Retained `Body` products keep their Sprint 4
  keys and replay rules.
- **MIR.** Contract components, Production verification, instantiation, and the
  primitive and codegen-ready stages dispatch per function or component through
  `MirWork.mapCanonical` and `MirWorkSpeculation.map`; speculation is accepted only
  when it wrote nothing and otherwise reruns serially in canonical order.
- **Native partitions.** Objects are emitted per stable partition in parallel
  and cached per partition (see [LLVM backend](llvm-backend.md#emission-plan-and-native-partitions));
  a one-body edit re-emits one partition and the link consumes the ordered set.
- **Imports.** The frozen whole-closure import bottom layer is wired: the
  memo's bounded single-flight `Layers` role holds the consumer import layer
  keyed by the ordered admitted closure, cohort, target, compiler and root
  authority, and binding shares its immutable lower stores
  (`BindingImports.TypeLayer`), detaching on first write.
- **Identity transport.** Stable function keys (STABLE-FUNCTION-TRANSPORT1),
  source coordinates for retained inputs (SOURCE-COORDINATE-TRANSPORT1), the
  immutable `HirIdentityCatalog` and `HirIdentityRewrite` walker
  (HIR-IDENTITY-CATALOG1) and MIR value/metadata translation
  (MIR-VALUE-TRANSLATION1, MIR-METADATA-TRANSPORT1) let `MirLowered` products
  survive identity shifts (MIR-LOWERED-TRANSPORT1). Unmapped or unsupported
  references refuse reuse and recompute.

Still conservative after Sprint 5: HIR remains package-wide; Body validity binds
the complete declaration layer (no fine lookup answers); MIR contract and
verification products still miss on dense/range shifts and shared-catalog
verification stays transient; substitution, per-instance products and keyed
work receipts are not implemented. The compile host's retained heap still grows
after cycle 10 of the 50-cycle workload. These remainders are priced with owners
in the [sprint record](../roadmap/assessments/perf-parallel-001/README.md).
