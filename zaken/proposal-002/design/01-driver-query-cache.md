# Zaken engineering design: driver, query engine and cache (DRV)

The demand-driven query engine over the stage keys of
[00-architecture](00-architecture.md) §3, the one persisted on-disk graph
shared by the CLI and the daemon, the work pool, counters and `--timings`, the
command set, and the build-speed invariants E0–E13 as requirements.

Status: design for review. Nothing here is implemented or measured. Every
number is a target and names what it is derived from. Normative inputs:
[../11-compiler.md](../11-compiler.md) §11.6, [../12-performance.md](../12-performance.md),
[../09-modules-build.md](../09-modules-build.md) §9.4, §9.8, §9.9,
[../08-metaprogramming.md](../08-metaprogramming.md) §8.10,
[../13-agent-tooling.md](../13-agent-tooling.md) AF-T1, AF-T2, AF-T8, AF-C9.

## 1. Purpose and scope

The driver decides **what to compute** and **whether a stored result is still
valid**. It never decides what a program means. Every semantic answer it
serves, from a body check to a `zaken query loans-at`, is computed by the
owning crate's provider function; the driver records what that function read,
stores the result under a key built from those reads, and reuses it while the
reads are unchanged.

**In scope:**
1. The query engine: keys, demand, read-set recording, red-green verification
   with early cutoff, push invalidation, cancellation.
2. The persisted graph and product store: layout, format, atomicity, locking,
   eviction, the read-only toolchain layer for precompiled Std.
3. Determinism (INV-X-1) and key completeness (INV-X-2) by construction and
   by test.
4. `zaken_base::pool`, the one work pool.
5. Work counters, allocation counting, `--timings`.
6. The CLI: command set, global flags, exit codes, forwarding to a daemon.
7. The daemon: process model, file watching, memory bounds (T15).
8. The relink-only edit path (T7, T8).
9. The edit-scenario invariants E0–E13 as gated requirements.

**Non-goals:**
- Any semantic rule (00 §2). The driver contains no type, borrow or
  resolution logic; a review that finds one rejects the change.
- The content of diagnostics, queries, LSP, MCP, outline, test events and
  `api diff`. Their formats belong to [11-diagnostics-tooling](11-diagnostics-tooling.md);
  the driver hosts and schedules them.
- Code generation, partitioning and linker invocation ([09-codegen](09-codegen.md));
  the driver only schedules them and caches their outputs.
- In-place binary patching (D-Q25; not in 1.0).
- A remote cache service. The store format permits one (keys are hermetic);
  building it is post-1.0.
- Package fetching protocol and registry ([12-std](12-std.md) and 14-process
  own the registry at M7); the driver owns only lock checking and the
  `vendor`, `tree`, `audit` commands over resolved inputs.

## 2. Owner

| Module | Contents |
| --- | --- |
| `zaken_base::pool` | Work-stealing pool, priorities, cancellation tokens, perturbation mode |
| `zaken_base::counters` | `Counters` struct (per session), allocation counting hooks |
| `zaken_base::hash` | `Fingerprint`, `StableId`, BLAKE3 helpers (shared with all crates) |
| `zaken_driver::engine` | Query kinds, graph, demand, red-green, push invalidation, cancellation |
| `zaken_driver::db` | Implementations of each crate's provider trait over the engine (read recording) |
| `zaken_driver::store` | Persisted graph format, blob store, locking, eviction |
| `zaken_driver::inputs` | File scanning, racy-stat handling, manifest/lock/options/toolchain inputs |
| `zaken_driver::timings` | Stage timing, critical path, `--timings` rendering |
| `zaken_cli` (binary crate) | Argument parsing, commands, exit codes, output selection (00 §2) |
| `zaken_server::daemon` | Daemon process, local socket, CLI forwarding, file watching, the memory policy of §7.7 (00 §2) |

Commands and servers live outside the driver (00 §2, D-197):
`zaken_tools::{query, outline, api_diff}`, `zaken_server::{lsp, mcp}` and
`zaken_testkit::test_runner`, specified by DIAG. One writer per module per
wave; `engine` and `store` changes need a reviewer who runs the INV-DRV tests.

## 3. Interfaces

### 3.1 Engine API

```rust
pub struct Session { /* engine, store handle, pool, counters, config, cancel token */ }

impl Session {
    pub fn open(root: &Path, cfg: SessionConfig) -> Result<Session, InfraError>;
    pub fn set_inputs(&mut self, changes: InputChanges) -> Revision;   // daemon: from the watcher; CLI: from a scan
    pub fn demand<Q: Query>(&self, key: Q::Key) -> Result<Arc<Q::Value>, Cancelled>;
    pub fn demand_all<Q: Query>(&self, keys: &[Q::Key]) -> Result<Vec<Arc<Q::Value>>, Cancelled>; // parallel, input order
    pub fn persist(&mut self) -> Result<(), InfraError>;              // atomic; see §7.5
    pub fn counters(&self) -> &Counters;
}

pub trait Query: 'static {
    const KIND: QueryKind;
    type Key: StableKey;              // has a StableId independent of session-local u32 ids
    type Value: Product;              // Product: Send + Sync + fingerprint() + encode/decode
    const PERSIST: Persist;           // Always | Never | Lru (see §4.2)
    fn execute(db: &DbCtx<'_>, key: &Self::Key) -> Result<Self::Value, Cancelled>;
}

pub struct SessionConfig {
    pub jobs: NonZeroUsize, pub target: TargetTriple, pub mode: BuildMode, // debug | release | small
    pub options: OptionAssignments,   // (package, option) → value; set only by the root manifest (D-152)
    pub format: OutputFormat, pub timings: TimingsMode,
    pub memory_limit: Option<u64>, pub cache_dir: Option<PathBuf>, pub perturb_seed: Option<u64>,
}
```

### 3.2 Provider traits

`zaken_sema`, `zaken_mir`, `zaken_interp` and `zaken_codegen` cannot depend on
the driver (00 §2). Each defines its own input trait, and `zaken_driver::db`
implements it over the engine. Every method call on these traits is a
recorded read.

```rust
// defined in zaken_sema::db
pub trait SemaDb: Sync {
    fn parse(&self, file: FileId) -> Arc<SyntaxTree>;           // only `index` (S2) calls this
    fn item_syntax(&self, item: ItemId) -> ItemSyntaxRef;       // S3 and S4 read items through this firewall (§4.2)
    fn module_files(&self, m: ModuleId) -> Arc<[FileId]>;
    fn decl_table(&self, m: ModuleId) -> Arc<DeclTable>;
    fn signature(&self, item: ItemId) -> Arc<Signature>;
    fn type_props(&self, ty: TypeId) -> TypeProps;
    fn conformance(&self, ty: TypeId, iface: IfaceId) -> ConformanceAnswer; // Present(..) | Absent
    fn imported_item(&self, ext: ExtItemId) -> Arc<ZkiItem>;              // per item, not per module
    fn option(&self, pkg: PackageKey, name: Symbol) -> OptionValue;       // the caller's own package only (D-152); a tainted read
    fn eval(&self, key: EvalKey) -> Arc<EvalResult>;
    fn check_cancelled(&self) -> Result<(), Cancelled>;
}
// zaken_mir::db::MirDb, zaken_interp::db::InterpDb, zaken_codegen::db::CodegenDb: same pattern
```

Providers are pure functions of what they read: no file system, environment,
clock, randomness or global state (INV-X-8). The only file-system reader in
the compiler is `zaken_driver::inputs`.

### 3.3 Facts

The driver produces no semantic fact. It produces and owns: the dependency
graph, query fingerprints, revision stamps, counters, timings, and the
`impact` answer (the reverse dependency cone of a set of inputs), which is
graph structure, not semantics.

## 4. Data structures

### 4.1 Identities and hashes

- `Fingerprint(u128)`: BLAKE3, truncated. Used for product hashes and input
  hashes in graph records. Producers' wider content hashes (03's `Hash256`)
  are truncated when recorded; the full hash stays inside the product.
  Collision probability is negligible at the counts involved (a program has
  under 10⁸ products).
- `StableId(u128)`: the persistent identity of a key, a fingerprint of its
  *path*, never of a session-local index. Examples: a function's
  `(package, module path, item name path, disambiguator)`; a file's path
  relative to its package root; an instance's `(body StableId, normalized type
  arguments)`.
- Session-local `u32` ids (`FileId`, `ItemId`, `QueryId`) index arrays in
  memory; a table maps them to `StableId`s when loading and persisting.
- `Revision(u64)`: increments on every input change in a session.

### 4.2 Query kinds and keys

These are the keys of 00 §3, refined to the granularity at which reads are
recorded. "Key" is what identifies the query; the *validity* of its stored
value is decided by its recorded reads (§7.2).

| Kind | Stage | Key | Reads (typical) | Persist |
| --- | --- | --- | --- | --- |
| `SourceText` | input | file path | — (input: content fingerprint) | metadata only |
| `ModuleFiles` | input | module path | directory listing, target suffix filter | always |
| `Manifest`, `Lockfile`, `PackageOptions`, `Toolchain`, `Target` | input | package / singleton; `PackageOptions` is per package, its values set only by the root manifest (D-152) | — | always |
| `EmbeddedBytes` | input | path under a declared `embed` root (09 §9.5) | — (content fingerprint) | metadata only |
| `NativeInput`, `CToolchain` | input | `[native]` source or header path; the C toolchain identity and include roots (09 §9.8) | — | metadata only |
| `Parse` | S1 | file | `SourceText` | never (reparse is cheaper than decode; REQ-SYN-5) |
| `ItemSyntax` | S1→S4 | item (`StableId`) | `ModuleIndex` (which file holds the item), `Parse` of that file; value = the item's subtree handle; **fingerprint = `semantic_hash` of the item** ([02-syntax](02-syntax.md) §3.3) | never (fingerprint and traces persist) |
| `ItemHeaders` | S1→S2 | file | `Parse`; value = per-item `header_hash` list ([02-syntax](02-syntax.md) §3.3) | always |
| `ModuleIndex` | S2 | module | `ModuleFiles`, `ItemHeaders` of each file; fingerprint = `module_header_hash` | always |
| `ItemHeader` | S1→S3 | item | `ItemHeaders` of its file; **fingerprint = the item's `header_hash`**, so a body edit backdates it | never (fingerprint persists) |
| `Signature` | S3 | item | `ItemHeader` (never `ItemSyntax`), `ModuleIndex`, imported items, `TypeProps`, `Eval` (upstream-only) | always |
| `TypeProps` | S3 | type | type definition, field types' props | always |
| `Conformance` | S3 | (type, interface) | coherence index of the owning packages | always |
| `Layout` | S3 | type (and instance, cached by S9) | type definition, target; produced by `zaken_sema::layout` (D-56) | always |
| `GenOutput` | S3 | `Splice(M, i)` or `Construct(decl)` | the site's `Eval` result hash; value = the materialized declarations or members (03 §4.3, D-178) | always |
| `GenDecls` | S3 | (module, target) | `ItemHeaders` of the module, the `GenOutput`s of its splices and constructed declarations, evaluator version; value = the generated-declaration layer (D-178) | always |
| `ModuleInterface` | S3 | module | signatures, `ConstDef`s, signature-grade evaluations, `GenDecls`; value = the `api`, `layout`, `collect` and `tooling` sections. **Reads no body of the module** (03 INV-RES-2, INV-RES-18, D-150, D-200) | always |
| `ModuleBodies` | S6b | module | checked `BodyMir` (after S6) of the module's generic and exported non-generic items and their private closures; value = the `inline` and `comptime` sections, encoded by `zaken_mir::zki_body` (05 §4.9, D-200) | always |
| `ZkiFile` | assembly | module | `ModuleInterface`, `ModuleBodies`; value = the `.zki` file. Assembly is byte concatenation in a fixed order (03 §4.7), not a semantic step; importers never read it whole | always |
| `ImportedItem` | S3/S7/S8 | external item | one entry of the dependency's `ModuleInterface` (S3, S4 readers) or `ModuleBodies` (S7, S8 readers) | always |
| `GenericRecursion` | after S4 | module | `generic_uses` of the module's generic bodies, upstream `inline` summaries, visible conformances; value = ZK0340 diagnostics (04 §7.4 item 8, D-156). Gates no body | always |
| `BodyHir` | S4 | function | `ItemSyntax` of the function (never `Parse` directly), every signature, conformance, type property and item read | never (transient) |
| `BodyMir` | S5 | function | `BodyHir`, and the `SigReader`/`PropsReader` calls that lowering records (05 §3.4, D-200) | always (checked MIR, after S6) |
| `BodyFacts` | S6 | function | `BodyMir`, callee signatures, and the digest of the type properties the body read (`props_digest`, carried from HIR; 00 §3) | diagnostics always; facts LRU in memory only |
| `Eval` | S7 | `EvalKey` | callee closure MIR hashes; reflection answers with their hashes: shapes (all members, private included; 03 `H` entry or local `TypeDef.shape_hash`, never the `api` hash, D-175), resolved field types, layouts per target as (type, target, layout hash), type properties, attribute lists, conformance answers (present or absent), module declaration lists, signatures read; the `collect` sub-hashes of the demanding package's closure and its package-set hash (D-177); options `(package, name)` and target read; `EmbeddedBytes` read; constants read; evaluator version (08 §4.6) | always |
| `Instance` | S8 | (body, type args, `props_read`) | body MIR hash, `layout` and `comptime` hashes read, `InstanceProps`, and the props hash of each type argument the instance read (`props_read`, D-205: needs-drop can flip without a layout change) | never (recomputed, cheap) |
| `PartitionPlan` | S9 | module | member item hashes; placement by item hash ([09-codegen](09-codegen.md)) | always |
| `PartitionObject` | S9 | partition | members' instance fingerprints, options read | always (blob) |
| `LineTable` | S9 | file | `Parse` positions of the file's functions | always (blob) |
| `Link` | S10 | `LinkKey` (09 §4: linker identity, argument hash, inputs in link order, target, output kind) | object fingerprints, line tables, link inputs | always (output file) |
| `ModuleDiagnostics` | tools | module | all diagnostic-producing queries of the module | always |
| `TestPlan` | tools | package | `test` blocks and `*_test.zk` items | always |

Two properties of this table carry the build-speed design:
- **Bodies are keyed by what they read.** `BodyHir`'s recorded reads are
  per item (`Signature`, `ImportedItem`), per (type, interface) pair present
  or absent (`Conformance`) and per type property (`TypeProps`), as 11 §11.6
  requires. A body that never read item X is untouched when X changes.
- **No position enters a semantic or code key** (INV-X-6). `Parse` is keyed
  by file content, so it changes on every edit of its file. Two per-file and
  per-item firewalls stop that: `ItemHeaders` (fingerprint: the header
  hashes) and `ItemSyntax` (fingerprint: the item's `semantic_hash`). Both
  re-execute when `Parse` changes and are backdated when their hash is equal
  (§7.2), so `Signature` and `BodyHir`, which read only them, stay green.
  Walk-through: in E1 a line inserted above a function changes `Parse`;
  `ItemHeaders` and every `ItemSyntax` of the file re-execute, all are
  backdated, and no body re-checks. In E10 `ModuleFiles` changes; `ModuleIndex`
  re-executes and is backdated (its fingerprint is order- and file-name-free);
  each moved item's `ItemSyntax` re-executes against the new file and is
  backdated. Positions reach only `LineTable` and diagnostic rendering
  through token-relative spans.
- `DeclTable.body_hash` (03 §4.1) is a stored copy for tools; it is **not**
  the dependency a body reads, because `ModuleIndex`'s fingerprint
  (`module_header_hash`) excludes bodies.
- **`Persist::Never`** means the *value* is not stored. The node's
  fingerprint and traces always are, so in E0 a file is not re-parsed even if
  it holds a syntax error: its `ModuleDiagnostics` are reused.

### 4.3 Graph records

```rust
struct Node {
    key: QueryKey,                 // (kind, StableId)
    fingerprint: Fingerprint,      // of the current value
    changed_at: Revision,          // last revision the value actually changed
    verified_at: Revision,         // last revision it was proven current
    durability: Durability,        // Volatile (project sources) | Stable (dependencies) | Frozen (toolchain Std)
    traces: SmallVec<[TraceId; 2]>,// up to 4 remembered traces, most recent first
    value: ValueRef,               // in-memory slot, blob hash, or none
}
struct Trace {                     // one execution's reads, in the order they happened
    deps: Range<u32>,              // into a shared edge array of (QueryId, observed: u64)
    output: Fingerprint,           // the value fingerprint this trace produced
    last_used: Generation,
}
```

Remembered traces are Shake's *constructive traces* (Mokhov, Mitchell,
Peyton Jones, "Build Systems à la Carte", 2018): when the current trace fails
verification, an older trace whose observed fingerprints all match today's
inputs is reused with its stored output. This is what makes a branch switch
back (E9) cheap without a separate action cache.

### 4.4 The persisted store

```
<package root>/.zaken/
├── cache/
│   ├── LOCK                         # exclusive writer lock (OS file lock)
│   ├── daemon.json                  # live daemon endpoint and pid, if any
│   └── v<schema>-<toolchain hash>/  # a toolchain change starts a new, empty layer
│       ├── <target>-<mode>/
│       │   ├── graph.zkg            # nodes, traces, edges, stable-id table (zero-copy readable)
│       │   └── files.idx            # path, size, mtime_ns, file id, content fingerprint
│       └── blobs/<2 hex>/<30 hex>   # content-addressed products (zki, MIR, eval, objects, line tables)
├── gen/<content hash>/…zk           # generated sources (08 §8.8), written by the INT owner
└── out/<target>-<mode>/<program>    # linked executables
<toolchain>/cache/                    # read-only Frozen layer: precompiled Std graph and blobs
```

- **Format.** `graph.zkg` is little-endian, versioned, with a header (magic
  `ZKG1`, schema version, toolchain hash, target, mode, generation counter),
  then fixed-width node records, the edge array (`u32` dep index plus a 64-bit
  observed fingerprint), traces, and the `StableId` table, each section with
  an xxh3 checksum. It is memory-mapped and read without decoding.
- **Blobs** are named by the BLAKE3 of their content, written to a temporary
  name and renamed, so a write is idempotent and atomic. Each blob begins
  with a 16-byte header (kind, codec version, xxh3 of the payload).
- **Two layers.** Lookups consult the project layer, then the toolchain's
  Frozen layer. Std's `.zki`, checked MIR and objects come from the Frozen
  layer, so a program never recompiles Std (00 §11 rule 5, T14).
- **Hermetic keys.** Native actions (`[native]` C sources, `CImport`) include
  the C toolchain's identity and include roots in their keys (09 §9.8).
- **Scope (D-153, R7-4).** `blobs/` is **machine-global**: `ZAKEN_CACHE`, else
  `%LOCALAPPDATA%\zaken\cache`, `$XDG_CACHE_HOME/zaken` or
  `~/Library/Caches/zaken`; `--cache-dir` or `ZAKEN_CACHE_DIR` overrides it per
  workspace. The graph, journal, `files.idx`, `gen/` and `out/` stay under the
  package root, because `StableId`s are root-relative. Blob eviction is LRU by
  recorded use generation under one cap (default 20 GiB, `ZAKEN_CACHE_MAX`,
  **U**); a root whose graph names an evicted blob re-executes that node.

**Trust model (M-1).**

| Question | Answer |
| --- | --- |
| Who writes | Only the `zaken` binary; blobs by temp-and-rename, the graph under `cache/LOCK` |
| Trust domain | The user's own: the store has user-only permissions, so a writer can already run code as the user; local poisoning is out of scope, as for Go's `GOCACHE` |
| Integrity | Every blob is named by its BLAKE3 and carries an xxh3 header checksum, checked on every decode; `.zki` section hashes are checked on open (03 §4.7); `--verify-cache` re-hashes every blob fully |
| On mismatch | Delete the blob, re-execute its node, log ZK0902; never use it (INV-DRV-7) |
| Std | The read-only Frozen layer is verified against the hash list shipped with the toolchain; a mismatch is a hard error |
| Signing | None locally. A remote cache (post-1.0) accepts only signed entries for Stable and Frozen durability |

### 4.5 Counters

`Counters` is a struct of `AtomicU64` fields owned by the `Session` and
reached through `DbCtx`; it is not global (INV-X-8). The fields are the
gates of §6:

| Counter | Counts |
| --- | --- |
| `files_statted`, `files_hashed` | Input scanning |
| `files_parsed` | S1 executions |
| `modules_indexed` | S2 executions |
| `signatures_resolved`, `zki_written` | S3 executions |
| `bodies_checked` | S4 executions (the "bodies re-checked" of E0–E13) |
| `bodies_lowered`, `bodies_analyzed` | S5, S6 executions |
| `evals_run`, `eval_steps` | S7 executions and interpreter steps |
| `instances_made` | S8 executions |
| `objects_emitted`, `functions_emitted` | S9 partitions and the functions in them |
| `linetables_emitted`, `links_run` | Line tables; S10 |
| `queries_verified_green`, `queries_executed`, `queries_backdated` | Engine: reuse, execution, early cutoff |
| `nodes_visited` | Nodes touched by push invalidation and verification (the "no work proportional to the program" gate) |
| `blobs_read`, `blobs_written`, `bytes_read`, `bytes_written` | Store traffic |
| `bytes_allocated`, `allocations`, `peak_rss` | Counting allocator (the `zaken` binary installs it; it observes, never influences products) |

### 4.6 The command set

One binary (AF-T1). The assignment list of 00 is extended by the commands
other chapters require; each is marked with its source.

| Command | Does | Demands | Milestone |
| --- | --- | --- | --- |
| `zaken check [paths]` | Parse, resolve, type-check, borrow-check; no code | `ModuleDiagnostics` of the selected modules | M2 |
| `zaken build [--release\|--small] [--target t] [--runtime none] [-o path]` | Debug build (Cranelift) or release (LLVM); `--runtime none` is freestanding (07 §7.10) | `Link` | M4 (release M6) |
| `zaken run [--interp] [-- args]` | Build and run; `--interp` runs `Main` on the MIR interpreter (16 Phase 2a) | `Link` or interpreted `BodyMir` closure | M2 (`--interp`), M4 |
| `zaken test [filter] [--seed n] [--update-snapshots] [--live]` | Build and run tests; JSON-lines events (DIAG §4.12) | `TestPlan`, test binaries | M2 (interp), M4 |
| `zaken fmt [--check] [paths]` | Format (02-syntax §4.8) | `Parse` | M2 |
| `zaken fix [--codes c] [paths]` | Apply machine-applicable fixes to a fixpoint (≤ 8 rounds), then format touched files | `ModuleDiagnostics` | M2 |
| `zaken lint` | Advice outside the compiler (AF-C7, AF-D4): Std naming grammar, style | lint providers | M4 (13 AF-T1) |
| `zaken doc [item]` | Documentation generated from `.zki` `tooling` sections and compiled examples (AF-D1) | `ModuleInterface` | M6 (13 AF-T1) |
| `zaken explain ZKnnnn` | The explain entry (DIAG §4.7) | none (static database) | M0 |
| `zaken expand <item> [--json]` | Generated code, origins and the chosen `const if` arms (08 §8.8) | `Eval`, generator outputs | M4 (basic derive, D-57) |
| `zaken query <op> …` | DIAG §4.8 operations | per op | M2 (first ops); `loans-at` and `can-fail` M3 (11 owns the query set; round3 F13) |
| `zaken outline <module>` | Exported interface (DIAG §4.11) | `ModuleInterface` | M2 |
| `zaken api diff <old> <new>` | Interface diff with witnesses (DIAG §4.13) | `ModuleInterface` at two revisions | M6 |
| `zaken tree`, `zaken vendor`, `zaken audit` | Dependency tree, `vendor/` by hash, `unsafe` listing per package (09 §9.5, §9.6) | `Lockfile`, `ModuleIndex` | M4 |
| `zaken affected --since <rev>` | Modules and tests whose results can change (09 §9.8) | reverse cone over `api` hashes | M4 (09 §9.8) |
| `zaken watch [cmd]` | Daemon in the foreground, re-running `check`/`build`/`test` on change (11 §11.6) | as `cmd` | M6 |
| `zaken lsp`, `zaken mcp` | Editor and agent servers over the same engine (DIAG §4.9, §4.10) | per request | M6 |

**Global flags:** `--format human|json`, `--timings[=json]`, `--jobs n`,
`--offline`, `--locked`, `--color auto|always|never`, `--no-daemon`,
`--cache-dir path`, `--verify-cache`.

**Exit codes** are defined once in DIAG §4.5 (AF-C9): 0 success, 1 user error
(diagnostics, failing tests, bad command line), 2 infrastructure, 3 capacity,
4 internal error, 130 cancelled. `zaken run` returns the program's own exit
code once the program has started (a panic in it gives 101, 05 §5.11), and the
JSON output marks which side produced the code.

### 4.7 The daemon

- **One engine per package root.** `zaken lsp`, `zaken mcp` and `zaken watch`
  each start an engine, or, when `daemon.json` names a live daemon for the
  root, act as a thin proxy to it, so an editor and an agent share one graph.
- **The lock decides.** Whoever holds `cache/LOCK` is the only writer of the
  store. A daemon holds it for its lifetime.
- **CLI forwarding.** A CLI command that finds the lock held by a live daemon
  sends its request (argv, working directory, `ZAKEN_*` environment) over the
  local socket (a Unix socket, or a named pipe `\\.\pipe\zaken-<root hash>` on
  Windows) as JSON-RPC 2.0, and streams back diagnostics and results.
  Executables still run in the CLI's own process (`run`, `test`), so standard
  input and output belong to the user's terminal. `--no-daemon` waits for the
  lock instead.
- **The daemon is never required** (11 §11.6). Without one, the CLI takes the
  lock, loads the graph, runs, persists and exits: the CLI is a cold daemon,
  and both run the same engine, so "is this stale" has one producer.
- **Equivalence.** For the same inputs, the daemon and the CLI produce
  identical diagnostics, `.zki` files and objects; executables may differ only
  in link order metadata (11 §11.6). Tested by INV-DRV-6.
- **Watching.** OS notifications (ReadDirectoryChangesW, inotify, FSEvents)
  feed `set_inputs`; a full stat sweep runs every 60 s and after a
  notification overflow, so a missed event costs latency, never correctness.
- **Cancellation.** A new input revision cancels in-flight work for older
  revisions at the next `check_cancelled` point (each provider calls it at
  least once per statement batch, ≤ 1 ms of work). Cancelled executions
  record nothing and persist nothing.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-DRV-1 | **Determinism (INV-X-1).** Diagnostics, `.zki`, MIR blobs and objects are byte-identical across runs, thread counts (1, 2, 8, `jobs`), pool perturbation seeds and CLI versus daemon. Results of parallel work are collected in key order; diagnostics are sorted by (file path, primary start, code, message) before output; no hash-map iteration order reaches a product. | Double-run test on the benchmark suite; randomized `--jobs` and `perturb_seed`; a lint forbidding iteration over `HashMap`/`HashSet` in product-building modules |
| INV-DRV-2 | **Key completeness (INV-X-2), positive direction.** Mutating any recorded read of a product changes that product's verification outcome (it re-executes or a different trace is chosen). | Key-completeness test: for sampled products, perturb each recorded input and assert re-execution |
| INV-DRV-3 | **Key completeness, negative direction.** Changing anything not recorded (environment variables other than inputs, wall-clock time, thread count, working directory, cache location, file timestamps alone) changes no product fingerprint. | Same harness with the non-inputs perturbed; `ZAKEN_TEST_CLOCK` skew |
| INV-DRV-4 | **Reuse is sound.** A product reused green is byte-identical to recomputing it from scratch. | Shadow mode (`--verify-cache=shadow`): re-execute a random 5% of green products and compare fingerprints; run in CI-equivalent repository checks and at every S3-equivalent gate |
| INV-DRV-5 | **Providers are pure.** The providers of S1–S9 touch no file system, environment, clock, randomness or socket; they receive bytes and return values. S10 (`zaken_codegen::link`) is the one provider with an external effect: it runs the linker over blob paths the driver hands it and writes the executable to the path the driver names; its key covers every input it passes. | Architecture test: in `zaken_syntax`, `zaken_sema`, `zaken_mir`, `zaken_interp` and `zaken_codegen` (except `link`), no use of `std::fs`, `std::env`, `std::net`, `std::process`, `SystemTime` or random sources. In `zaken_driver`, only `inputs`, `store`, `daemon`, `cli` and the servers may use them, and `inputs` is the only reader of source, manifest, embed and native inputs. |
| INV-DRV-6 | **One graph, one answer.** The CLI and the daemon produce identical products for identical inputs, and a CLI run forwarded to a daemon prints the same bytes as one run alone. | Equivalence test over the E-scenarios |
| INV-DRV-7 | **Crash safety.** After a kill at any point, the next command either reuses a consistent graph or discards it; it never reuses a torn product. | Kill-injection test at every write step |
| INV-DRV-8 | **No body reads another body (INV-X-5).** The only edges from a body query to another body's query go to `Eval` or `BodyMir` of a compile-time-evaluated callee. | Query-dependency instrumentation over the corpus |
| INV-DRV-9 | **Counters are exact (INV-X-11).** Every stage execution increments its counter once; a cached reuse increments none. | Unit tests per stage; E-scenario tests |
| INV-DRV-10 | **Cancelled work leaves no trace.** No node, trace or blob is recorded for a cancelled execution. | Cancellation fuzz in the daemon test |
| INV-DRV-11 | **The driver has no semantic rule.** `zaken_driver` matches on no `HirExpr`, `MirOp`, `TypeKind` or `Decl`. | Architecture test |

## 6. Requirements

### 6.1 Functional

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-DRV-1 | Every stage of 00 §3 runs as queries of §4.2 with recorded reads | Query-kind coverage test |
| REQ-DRV-2 | Early cutoff at every level: an unchanged output stops invalidation | `queries_backdated` > 0 in E1, E3, E11 tests and the dependents' counters are 0 |
| REQ-DRV-3 | One persisted graph shared by `check`, `build`, `test` and the daemon | `check` after `build` executes 0 S1–S6 queries |
| REQ-DRV-4 | Branch switching reuses remembered traces | E9 |
| REQ-DRV-5 | The command set of §4.6 with its flags and exit codes | CLI conformance tests per command |
| REQ-DRV-6 | `--timings` prints a per-stage table (wall, CPU, executions, cache hits) and the critical path; `--timings=json` emits `zaken.timings.v1` | Golden structure test |
| REQ-DRV-7 | Cache size stays under a cap (default 8 GiB per root, `ZAKEN_CACHE_MAX`), enforced after the command's output is printed | Eviction test (§7.6) |

### 6.2 Edit-scenario invariants (gates)

12 §12.5 states invariants for E0–E3 and E6; the others below are **derived**
from 09 §9.4 (interface sections), 08 §8.10 (evaluation keys) and 11 §11.6
(read-set keys), and labelled so. "Re-checked" means `bodies_checked`;
"emitted" means `objects_emitted`. All scenarios also require: **no phase
does work proportional to the program when the edit is local**, measured as
`nodes_visited` ≤ 4 × (size of the affected cone) + `files_statted`, and
`files_statted` is the one permitted O(files) cost.

| ID | Edit | Invariant | Source | Gate |
| --- | --- | --- | --- | --- |
| REQ-DRV-E0 | Nothing | 0 re-checked, 0 emitted, 0 links, 0 files parsed | 12 | M2 |
| REQ-DRV-E1 | Whitespace or a comment anywhere (including inside a body), or a line inserted above a function | 1 file parsed; 0 re-checked. Code objects, per target (D-62): on ELF 0 emitted and ≤ 1 line table per edited file; on PE/COFF and Mach-O, where line tables live in code objects, emitted ≤ the partitions holding that file's functions. In debug builds 1 link. | 12; INV-SYN-4; D-62 | M2 (check), M4 (emit) |
| REQ-DRV-E2 | Private function body | 1 re-checked; 1 emitted (the partition holding it); 0 dependents re-checked; 1 link | 12 | M2 (check), M4 (emit) |
| REQ-DRV-E3 | Exported non-generic body | As E2, plus exactly the `Eval`s whose trace read that function's `comptime` hash | 12; 09 §9.4 | M2 |
| REQ-DRV-E3b | Exported body that importers evaluate at compile time | Those evaluations re-run; when their outputs are unchanged, 0 importer bodies re-checked | derived, 08 §8.10 | M3 |
| REQ-DRV-E4 | Exported generic body | 1 re-checked; instances of that body re-made; 0 importer bodies re-checked; emitted ≤ partitions holding those instances | derived, 09 §9.4 `inline` | M3 |
| REQ-DRV-E4b | Private generic helper or type function reached from an exported generic | As E4 for the instances whose `inline` closure includes the helper; type-function results re-evaluated per cached `(function, T)` key | derived, 09 §9.4, 08 §8.4 | M3 |
| REQ-DRV-E5a | Private field added, layout only | Importers: 0 re-checked, re-emit only partitions that read that `layout` hash. Defining module: re-checked ≤ bodies that read the type's field list. **Required sub-scenarios (R8-2):** (i) *stale `Eq`*: a `@derive(Eq)` type gains a private field; its derive re-runs (its trace recorded the shape hash) and the new derived body compares the field; (ii) *stale `meta.SizeOf`*: a `const S = meta.SizeOf[T]()` re-evaluates (its trace recorded `Layout(T, target)`) and its readers re-check iff the value changed | derived, 09 §9.4 `layout`; 03 INV-RES-19 | M3 (check), M4 (emit) |
| REQ-DRV-E5b | Private field that flips `local`, needs-drop or must-finish | Re-checked ≤ bodies that read that type's `TypeProps` | derived, 09 §9.4 `api` | M3 |
| REQ-DRV-E6 | Exported signature | Re-checked ≤ bodies that read the item | 12 | M3 |
| REQ-DRV-E6b | Target of an exported type alias | Re-checked ≤ bodies that read the alias (its `api` hash includes the target's) | derived, 09 §9.4 | M3 |
| REQ-DRV-E6c | Conformance `extend T: I` added or removed | Re-checked ≤ bodies whose trace looked up (T, I), present or absent | derived, 11 §11.6 | M3 |
| REQ-DRV-E7 | Option `p.o` toggled | Re-run only queries whose trace read `(p, o)`; 0 others; 0 `api` changes (D-152, D-46) | derived, 08 §8.10 | M5 (13 §7.8) |
| REQ-DRV-E8 | Dependency bumped | Re-checked ≤ bodies that read an imported item whose `api` hash changed | derived, 09 §9.4 | M5 (13 §7.8) |
| REQ-DRV-E9 | Branch switch A→B→A | The second A build re-checks 0 bodies and emits 0 objects, provided eviction did not run | derived, §4.3 traces | M4 |
| REQ-DRV-E10 | File renamed within its module | 0 re-checked, 0 emitted (keys hold no file identity: `ModuleIndex` and `ItemSyntax` are backdated, §4.2); line tables of that file and diagnostics re-rendered; on PE/COFF and Mach-O objects as E1 for that file (D-62, D-165) | derived, INV-X-6; module = directory (09 §9.2) | M3 (13 §7.8; emit half M4) |
| REQ-DRV-E11 | Generator body | The generator runs once per annotated declaration; outputs identical to before stop invalidation | derived, 08 §8.10 | M5 (13 §7.8) |
| REQ-DRV-E12 | Embedded asset | The `const` that read it re-runs; dependents only if its value changed | derived, 08 §8.10 | M5 |
| REQ-DRV-E13 | `@register(R)` declaration added to an upstream module (D-106) | Only that module's `collect` section changes; only `Eval`s that recorded that (module, R) sub-hash re-run; unchanged output stops invalidation (03 INV-RES-20) | derived, D-106 | M5 |
| REQ-DRV-E13b | Registration added for `R` in a package of some closures (D-177) | Only collections of `R` whose scope (the demanding package's closure) contains it re-run; an unchanged output stops invalidation (08 §7.15) | derived, D-177 | M5 |
| REQ-DRV-E14 | Private body behind a body-graded constant (the R8-1 chain, §7.12) | 1 re-checked; the constant's `Eval` re-runs; 0 `api` hashes change in any module; importer bodies re-checked ≤ those that recorded the constant's `Eval`, and 0 if its value is unchanged | derived, D-150 | M3 |

### 6.3 Performance

| ID | Requirement | Measure (derivation) |
| --- | --- | --- |
| REQ-DRV-P1 | No-op `zaken build` on a 100K-line program ≤ 50 ms CLI on Linux and macOS, ≤ 70 ms on Windows (T6, per platform, D-165) | Benchmark. **Derived from the §7.5 budget rows** (all **E**): process start 5 ms (Windows 10); lock, map snapshot and replay ≤ 2 MiB of journal 4 ms; parallel stat of ≈ 1,000 files 15 ms (Windows 25); root verification with an empty dirty set 2 ms; output check 1 ms; persistence 0 ms (0 bytes). Sum 27 ms (Windows 42), leaving 23 ms (28) of margin |
| REQ-DRV-P2 | `zaken check`, 100K lines, cold ≤ 0.5 s on 8 cores (T3) | Benchmark; engine overhead ≤ 5% of total CPU |
| REQ-DRV-P3 | Private-function edit to runnable binary ≤ 500 ms p50 via the daemon (T7); ≤ 1 s from a cold CLI process (T8) | §7.8 budget |
| REQ-DRV-P4 | Exported signature edit used by k modules ≤ 0.3 s + 20 ms·k (T9) | Benchmark |
| REQ-DRV-P5 | One-function edit in a 1M-line program via the daemon ≤ 300 ms (T10) | Requires push invalidation (§7.3) |
| REQ-DRV-P6 | Std import overhead ≤ 20 ms (T14) | Frozen layer lookups only; 0 Std queries executed |
| REQ-DRV-P7 | Daemon memory ≤ 1 GiB at 100K lines; RSS growth ≤ 5% from edit cycle 10 to cycle 100 (T15) | 100-cycle soak test (§7.7) |
| REQ-DRV-P8 | Engine overhead per query ≤ 2 µs for verification and ≤ 5 µs plus value encode for execution bookkeeping | Micro-benchmark |
| REQ-DRV-P9 | Allocation per scenario within its recorded budget; > 10% growth fails the gate (00 §7) | Benchmark harness allocation counters |
| REQ-DRV-P10 | Graph size on disk ≤ 64 bytes per node plus 12 bytes per edge | Store statistics |
| REQ-DRV-P11 | Persistence per command class within the §7.5 table: no-op 0 bytes; private body edit ≤ 64 KiB of journal; journal replay ≤ 4 ms on load | Counters `bytes_written`, `journal_bytes`; the M0 benchmark (§7.13) |

## 7. Algorithms

### 7.1 Demand

```
demand(key):
  n = node(key)                          # created empty if new
  if n.verified_at == rev: return value(n)
  if n.maybe_dirty == false and n.verified_at >= last_input_rev_for(n.durability):
      n.verified_at = rev; return value(n)          # untouched by push invalidation (§7.3)
  if try_green(n): return value(n)
  return execute(n)
```

### 7.2 Red-green with early cutoff

Two mechanisms, stated separately:

1. **Dependency recording.** `execute(n)` runs the provider with a `DbCtx`
   that appends every `demand` it makes, with the fingerprint it observed, to
   a per-execution vector, in order. After the first execution, these reads
   *are* the key's validity condition.
2. **Output comparison.** After execution, the new value's fingerprint is
   compared with the old one. If equal, `changed_at` is not advanced
   (*backdating*), so dependents that observed the old fingerprint stay
   valid: the edit stops here.

```
try_green(n):
  for trace in n.traces (most recent first):
    ok = true
    for (dep, observed) in trace.deps (recorded order):
      if is_input(dep): fp = current_input_fp(dep)
      else:
        if dep.verified_at != rev and not try_green(dep): execute(dep)
        fp = dep.fingerprint
      if low64(fp) != observed: ok = false; break
    if ok:
      if trace != n.traces[0]: load trace.output as value; n.fingerprint = trace.output
      n.verified_at = rev; return true
  return false

execute(n):
  reads, value = provider(n.key) with recording           # may demand other queries
  fp = fingerprint(value)
  if fp == n.fingerprint: counters.queries_backdated += 1   # early cutoff
  else: n.changed_at = rev
  n.fingerprint = fp; n.verified_at = rev
  push trace(reads, fp) to the front of n.traces (keep 4, LRU by Generation)
```

Deps are checked **in recorded order** because a later read may only have
happened because of an earlier value (dynamic dependencies); stopping at the
first mismatch never verifies a read the provider would not make today. This
is the verifying-trace rule of rustc's red-green system and salsa.

### 7.3 Push invalidation

Verification alone walks every node reachable from the demanded roots, which
is proportional to the program. To meet "no work proportional to the program"
and T10:
1. Reverse edges (dependents of each node, from the current traces) are
   built when the graph is loaded and kept incrementally.
2. `set_inputs` marks every changed input's transitive dependents
   `maybe_dirty`, stopping at nodes already marked. Cost: the affected cone.
3. `demand` treats a node that is not `maybe_dirty` and was verified after
   the last relevant input change as current without walking it (§7.1).
4. After the command, `maybe_dirty` flags are cleared on verified nodes.

Durability classes cut the cone further: a change to a project file never
marks Frozen (toolchain Std) or Stable (locked dependency) nodes.

### 7.4 Input detection

- **CLI.** Read `files.idx`; list each module directory (the module file set
  is an input); `stat` every file in parallel. A file whose `(size, mtime_ns,
  file id)` matches is unchanged, except that a file whose mtime is within 2 s
  before the index was written is *racy* and is hashed anyway (git's racy-clean
  rule). Changed files are hashed with BLAKE3. Cost: O(files) stats, O(changed
  bytes) hashing.
- **Daemon.** Notifications give the changed paths; open editor buffers are
  inputs that override disk content (LSP `didChange`).
- **Other inputs:** manifest, lock, options, target, toolchain hash, and
  `embed` roots, each hashed.

### 7.5 Persistence and locking

A whole-graph rewrite per command cannot meet T6: the graph is ≈ 50 MB at
100K lines (§7.7), and writing it at 1 GB/s (**E**) costs ≥ 50 ms before any
fsync, the entire no-op budget. Buk shows the failure mode: its host spent
177.7 ms on an unchanged build, with per-hit store work and 171 MB allocated
per no-op (`F:\Buk\roadmap\assessments\perf-parallel-001\gate.md:123,186-193`).
Zaken therefore persists a **snapshot plus an append-only journal** (D-151):

1. Blobs produced during the command are written as they complete (temporary
   name, then rename; content-addressed, so concurrent identical writes are
   harmless).
2. **Journal.** At the end, the command appends one segment to `graph.zkj`:
   a header (generation, record count), the node records whose `fingerprint`,
   `changed_at` or traces changed, their new trace edges, new `StableId`s, and
   the **pending-dirty set** (nodes marked by push invalidation that the
   command did not verify, so a later command knows they may be stale); then a
   trailer with the segment's xxh3. The trailer is the commit point
   (INV-DRV-7): a torn segment fails its checksum and is ignored, which costs
   recomputation, never correctness. `verified_at` is never persisted: a node
   is current in a new process iff it is outside the pending-dirty set and the
   cone of the changed inputs. **A command that executed nothing appends
   nothing** and does no fsync.
3. **Load.** Map `graph.zkg` (zero-copy) and replay the journal into an
   in-memory overlay indexed by `StableId`. Replay is linear in journal bytes.
4. **Compaction.** When the journal exceeds 2 MiB (the replay limit of the
   load budget below) or 25% of the snapshot, the snapshot is rewritten from
   the overlay to `graph.zkg.tmp`, fsynced, renamed over `graph.zkg`, and the
   journal truncated. It runs after the command's output, at background
   priority, like eviction (§7.6).

**Budget per command class** (100K-line program; ≈ 80K nodes and ≈ 3M edges;
node record 64 B, edge 12 B, REQ-DRV-P10; all **E**; write rate 1 GB/s
buffered, replay 1 GB/s):

| Class | Journal records written | Journal bytes | Blob bytes | Persist ms | Load ms (next command) |
| --- | --- | ---: | ---: | ---: | ---: |
| No-op (E0) | none | 0 | 0 | 0 | ≤ 0.1 map + replay of the existing journal (≤ 2 MiB → ≤ 2 ms) |
| Whitespace (E1) | `SourceText`, `Parse`, `ItemHeaders`, ≈ 30 `ItemHeader`/`ItemSyntax` of the file (new traces, backdated) | ≈ 33 × (64 + 2 × 12) ≈ 3 KiB | ELF: 1 line object ≈ 5 KiB | < 1 | + 0.003 |
| Private body (E2) | E1's records, plus `BodyHir` (≈ 200 reads), `BodyMir`, `BodyFacts`, `Instance`s, 1 `PartitionObject`, `LineTable`, `Link` | ≈ 3 KiB + 200 × 12 + 8 × 64 ≈ 6 KiB; ≤ 64 KiB with 10 instances | MIR ≈ 8 KiB + 1 object ≈ 64 KiB | < 1 | + 0.006 |
| Exported signature, k = 10 readers × 20 bodies (E6) | E2's per body × 200 | ≈ 200 × 3 KiB ≈ 600 KiB | ≈ 200 × 8 KiB + 20 objects × 64 KiB ≈ 2.9 MiB | ≈ 4 | + 0.6 |
| Cold build | the snapshot itself, no journal | 80K × 64 B + 3M × 12 B ≈ 41 MB | all products | ≈ 41 (after output) | ≤ 0.1 |
| Compaction | rewrites the snapshot | ≈ 41 MB | — | ≈ 41 + fsync, background | ≤ 0.1 |

The T6 no-op row is derivable from this table: 0 bytes written and a replay of
at most 2 MiB (≤ 2 ms), which REQ-DRV-P1 sums. Amortized compaction: at
≈ 6 KiB per E2, the 2 MiB limit is reached every ≈ 340 edits, so its 41 ms
cost averages ≈ 0.12 ms per edit.
3. On open, a checksum mismatch or a schema or toolchain mismatch discards the
   graph (the layer directory name already separates toolchains) and logs
   ZK0902 at `--verbose`; the command then runs cold. A blob whose header
   checksum fails on read is deleted and its query re-executed.
4. `cache/LOCK` is an exclusive OS lock taken before reading the graph and held
   until the rename. Read-only commands (`explain`, `fmt --check` without
   cache use) do not take it.

### 7.6 Eviction

- Traces carry a `last_used` generation (one generation per command or daemon
  revision).
- When the store exceeds the cap after a command: drop traces not used in the
  last 32 generations, beyond the first trace of each live node; then
  mark-and-sweep blobs reachable from the remaining traces and node values;
  delete the rest oldest-first until under 80% of the cap. It runs after the
  output is printed, at background priority, bounded to 500 ms per command;
  unfinished work continues next time.
- Executables in `out/` are never evicted; the Frozen layer is read-only.

### 7.7 Daemon memory (T15)

| Held in memory | Policy |
| --- | --- |
| Graph (nodes, edges, traces) | Always; ≈ 50 MB at 100K lines by REQ-DRV-P10 |
| Syntax trees | Open editor files always; others LRU, 64 MB budget (re-parse is cheap) |
| HIR | Never retained: dropped after S5 |
| Checked MIR | LRU, 256 MB budget; persisted anyway |
| Analysis facts (loans, moves) | LRU, 64 MB; recomputed per function on demand for `loans-at` and hovers |
| Diagnostics, signatures, `.zki` | Always (small) |
| Interner | Append-only per session; see below |
| Journal overlay | Always: the records replayed from `graph.zkj` at load plus this session's committed segments, indexed by `StableId` over the mmapped snapshot (§7.5, D-151). It is bounded by the 2 MiB journal limit (about 3 MB in memory, **E**); compaction folds it into `graph.zkg` and empties it |

**Rebase.** The interner and session-local id tables grow with every new
name an edit introduces. When dead entries (not referenced from any live node)
exceed 20% of the interner, or every 500 revisions, the daemon *rebases*:
it persists, drops all in-memory values and id tables, and reloads from the
store (which uses `StableId`s and string contents, so it does not depend on
session ids). A rebase costs about one no-op build (REQ-DRV-P1) and is
counted. This bounds growth between cycle 10 and cycle 100 by construction.

### 7.8 The relink-only edit path (E2, T7, T8)

For a private-body edit with a daemon:

| Step | Work | Budget (p50) |
| --- | --- | --- |
| Detect | Notification; mark the cone dirty | 5 ms |
| S1 | Reparse the one file (incremental in the editor) | 2 ms |
| S2 | `ItemHeaders` unchanged → cutoff for the module index | 1 ms |
| S4–S6 | Check, lower and analyze one body | 15 ms |
| S8 | Re-make the instances of that body's partition members | 10 ms |
| S9 | Emit one partition (Cranelift) | 50 ms |
| S10 | Relink with all other objects from the store (lld-link on Windows, mold or lld on ELF) | ≤ 400 ms |
| Total | | ≤ 500 ms (T7) |

From a cold CLI process the same path adds process start, graph mapping and
the parallel stat (REQ-DRV-P1's 50 ms), within T8's 1 s. These budgets are
allocations of the T7 and T8 targets, not measurements; linking dominates,
which is why D-Q25 (patching) exists.

### 7.9 The work pool

```rust
pub struct Pool { /* N workers with Chase–Lev deques, a global injector per priority */ }
pub enum Priority { Critical, Normal, Background }
impl Pool {
    pub fn new(threads: NonZeroUsize, perturb: Option<u64>) -> Pool;
    pub fn scope<'s, R: Send>(&'s self, f: impl FnOnce(&Scope<'s>) -> R + Send) -> R;
    pub fn map_ordered<T: Sync, R: Send>(&self, items: &[T], grain: usize,
                                         f: impl Fn(&T) -> R + Sync) -> Vec<R>; // results in input order
}
impl<'s> Scope<'s> { pub fn spawn(&self, prio: Priority, cancel: &CancelToken, job: impl FnOnce() + Send + 's); }
```

- Work stealing (crossbeam-deque). Critical work (S3 waves on the module
  graph's critical path, link inputs) is taken first.
- Job records come from a per-worker slab, not one heap allocation per job.
  Small tasks are batched to a grain of ≈ 50 µs of work.
- `perturb` injects seeded random yields and steal orders, for the
  determinism test (INV-DRV-1).
- Default thread count: available parallelism after CPU affinity and cgroup
  quotas.
- Rejected: rayon (no priorities, no cancellation tokens, no perturbation
  hook); a thread per module (oversubscription, poor balance).

### 7.10 Timings

Each query execution records start, end, thread and kind, and stage totals
are aggregated per kind. The critical path is the longest chain of executions
in which each started after its predecessor's end and depended on it.
`--timings` prints:

```
stage          wall ms   cpu ms   executed   reused   backdated
S1 parse           3.1      3.1          1      812           1
S4 check          11.8     11.8          1     9402           0
S9 codegen        47.0     47.0          1      311           0
S10 link         381.2    380.9          1        0           0
critical path: SourceText(src/filter.zk) → Parse → BodyHir(filter.Keep) → … → Link(acme)
```

### 7.12 The R8-1 trace: a body edit behind a constant (REQ-DRV-E14)

Modules `app/a` ← `app/b` ← `app/c` (each imports the previous). In `a`,
`export const Table: u32[256] = Build()` with a private `Build` is body-graded
(D-150; the program is 03 §4.6's example); `b.Checksum`'s body reads
`a.Table[x]`; `c` calls `b.Checksum`. Edit: `Build`'s body.

| Step | Query (§4.2) | Outcome |
| --- | --- | --- |
| 1 | `SourceText(a/build.zk)` → `Parse` | re-executed |
| 2 | `ItemHeaders`, every `ItemHeader` of the file | re-executed, backdated: no header changed |
| 3 | `ModuleIndex(a)`, `Signature(*)`, `ModuleInterface(a)` | green: they read only headers (INV-RES-2) |
| 4 | `ItemSyntax(Build)` → `BodyHir`, `BodyMir`, `BodyFacts(Build)` | re-executed: 1 body re-checked |
| 5 | `ModuleBodies(a)`: the `comptime` `P` row of `Build` and the `K\0Table` initializer entry | changed (closure hash, 03 §4.7 rule 4) |
| 6 | `Eval(Table$init)` | its trace read `Mir(Build)` → re-runs. Value unchanged → backdated; changed → `changed_at` advances |
| 7 | `PartitionObject` holding `Table`'s data and `Build` | re-emitted; `Link` re-runs |
| 8 | `BodyHir(b.Checksum)` | read only `ImportedItem(a: K\0Table)` (the type) → green. Had it used the value at compile time, it would have recorded `Eval(Table$init)` and re-checked only if the value changed |
| 9 | `ModuleInterface(b)`, all of `c` | green: 0 `api` hashes changed anywhere |

Result: one module's work (1 body, 1 evaluation, its partitions) plus the
link. The promise "a body edit stays in its function" is restated exactly:
a non-generic body edit re-checks that body, re-runs the `Eval`s whose trace
read its MIR, re-checks importer bodies only for evaluations whose value
changed, and changes **no** `api` entry in any module (03 INV-RES-18). A
signature use of `a.Table`'s value, which would recreate the chain, is
ZK0251.

### 7.13 The M0 synthetic-graph benchmark (the M0 exit gate, D-166)

At M0 the engine (§7.1–§7.3), the store (§7.5) and the counters run over a
generated workspace with **stub providers**: each stub reads exactly the
queries its real counterpart would (headers, imported items, conformance
pairs, evaluations) and spends a calibrated busy loop proportional to body
size (1 µs per 10 lines, **U**). It measures the driver, not semantics.

| Parameter | Value |
| --- | --- |
| Shapes | wide, chain, diamond with generics, compile-time heavy, one huge module (12 §12.6) |
| Size | 100K lines: 1,000 modules, 10 files each, 10K items; and 1M lines (×10) |
| Fan-out | imports per module: power law, mean 8, maximum 64; reads per body: mean 100, maximum 2,000 |
| Body sizes | log-normal, median 8 lines, maximum 10,000 (the pathology fixture) |
| Edits | E0, E1, E2, E6 with k ∈ {1, 10, 100} readers, E9 (A→B→A) |

**Pass criteria.** Work counts exact: the executed and backdated queries equal
the generator's predicted cone for every edit; `nodes_visited` ≤ 4 × cone +
`files_statted`; E0 writes 0 bytes; E9's return executes 0 body stubs.
Wall time at 100K lines, CLI, cold process, 8 cores (**E**):

| Edit | Linux | macOS | Windows |
| --- | ---: | ---: | ---: |
| E0 | ≤ 30 ms | ≤ 30 ms | ≤ 45 ms |
| E1 | ≤ 35 ms | ≤ 35 ms | ≤ 50 ms |
| E2 (stubs, no codegen) | ≤ 40 ms | ≤ 40 ms | ≤ 55 ms |
| E6, k = 10 | ≤ 60 ms | ≤ 60 ms | ≤ 80 ms |
| E9 return | ≤ 45 ms | ≤ 45 ms | ≤ 60 ms |

Windows rows add 10 ms of process start and 10 ms of stat cost (NTFS), both
**E**. At 1M lines the locality invariant of 13 §7.8 applies (counters
≤ 1.1 × the 100K value + 10). A miss is a written redesign of the engine or
store before M1, never a carry-over.

### 7.14 Rejected designs

| Alternative | Why not |
| --- | --- |
| The `salsa` crate | No stable persistence across processes; generic-heavy code raises the compiler's own `cargo check` time (11 §11.1 budget); the engine here has a fixed set of ≈ 20 query kinds |
| A Bazel-style action graph with per-module actions | Too coarse: the read-set keys are per item and per conformance |
| Separate caches for check, build and the daemon | Two producers of "is this stale" (11 §11.6); Buk's host lesson |
| Exact golden work counts | Brings back Buk's mirWork ceremony (12 §12.5); invariants instead |
| Replaying work traces on cache hits | Buk's cause 11 (11 §11.6); budgets bound inputs instead |

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-DRV-1 | A provider reads an input outside its recorded reads; a stale product is reused | wrong code | INV-DRV-2/4/5 tests; shadow mode | Soundness defect: fix the read path; the regression test mutates that input |
| FAIL-DRV-2 | Over-invalidation: a key reads more than it needs (whole module instead of one item) | performance cliff | E-scenario gates | Narrow the read; add the scenario variant |
| FAIL-DRV-3 | Nondeterministic output (iteration order, parallel collection) | wrong code (reproducibility) | INV-DRV-1 | Fix the ordering; never "sort at the end" a product that encodes order semantics |
| FAIL-DRV-4 | Torn or corrupt store after a crash or disk error | internal error | Checksums; kill-injection test | Discard graph or blob; recompute; ZK0902 at `--verbose` |
| FAIL-DRV-5 | Disk full while persisting | capacity | Write error | Keep the old graph (no rename); exit 3 with ZK0904 |
| FAIL-DRV-6 | Daemon memory growth | performance cliff | T15 soak test | Rebase thresholds; find the leak with the allocation counters |
| FAIL-DRV-7 | Lock contention or a dead daemon holding `daemon.json` | infrastructure | Lock timeout; pid check | Stale `daemon.json` is ignored when its pid is gone; contention waits with a message |
| FAIL-DRV-8 | A missed file-system notification | wrong code (editor staleness) | Periodic sweep; tests that drop events | Sweep every 60 s and on overflow; CLI always scans |
| FAIL-DRV-9 | Racy timestamps (edit within the mtime granularity of the last write) | wrong code | Racy-clean test with a frozen clock | Hash racy files (§7.4) |
| FAIL-DRV-10 | Cancellation records partial results | wrong code | INV-DRV-10 fuzz | Discard all recordings of cancelled executions |
| FAIL-DRV-11 | A panic in a provider | internal error | `catch_unwind` at the query boundary | ZK0900 with the query key and a reproducer command; exit 4; the node is not recorded |
| FAIL-DRV-12 | Push invalidation misses a dependent (a stale reverse edge) | wrong code | Shadow mode; a debug mode that also runs full verification and compares | Rebuild reverse edges on load; fix |

## 9. Deliverables

| ID | Deliverable | Acceptance |
| --- | --- | --- |
| DEL-DRV-M0-1 | `zaken_base::pool`, `counters`, `hash`; CLI skeleton with `explain` and exit codes | Pool unit tests; exit-code tests |
| DEL-DRV-M0-2 | Benchmark harness hooks: counters, allocation counting, `--timings=json` | Harness reads counters from a stub pipeline |
| DEL-DRV-M0-3 | Engine core (demand, recording, red-green, backdating, push invalidation) and the persisted store with journal and compaction (§7.5), over stub providers; the synthetic-graph benchmark (§7.13) | **M0 exit gate (D-166):** §7.13 criteria on all four targets; INV-DRV-1, -2, -7 on the stub pipeline |
| DEL-DRV-M1-1 | The engine of DEL-DRV-M0-3 over the Phase 1 toy pipeline | Unit tests of §7.2 including dynamic dependencies |
| DEL-DRV-M2-1 | Engine over S1–S7; persisted store; locking; `check`, `run --interp`, `fmt`, `fix`, `outline`, first `query` ops, `test` on the interpreter | REQ-DRV-E0..E3 gated (16 Phase 2a); INV-DRV-1, -5, -7, -8 |
| DEL-DRV-M3-1 | Push invalidation; key-completeness and shadow modes; E3b–E6c | REQ-DRV-E3b..E6c gated (Phase 2b); INV-DRV-2/3/4; T3 met |
| DEL-DRV-M4-1 | S8–S10 scheduling; relink path; Frozen Std layer; deriver scheduling; `build`, `run`, `test`, `expand`, `tree`, `vendor`, `audit`, `affected`, `lint` | REQ-DRV-E1, E2, E10 emit halves, E5a emit half, E9; T7 (relink, per platform), T8, T14 (16 Phase 3) |
| DEL-DRV-M5-1 | Module-splice, collector and build-program scheduling | REQ-DRV-E7, E8, E11, E12, E13 (13 §7.8; round3 F14); T6, T9 (Phase 4) |
| DEL-DRV-M6-1 | Daemon, forwarding, watching, memory policy and rebase; `lsp`, `mcp`, `watch`, `api diff`, `doc`, `build --release` | T10, T15; INV-DRV-6, -10 |
| DEL-DRV-M7-1 | Store format frozen for 1.0 with a migration rule (a new schema starts a new layer); remote-cache readiness review | Format documented; hermeticity audit of every native action |

## 10. Tests

- **Engine unit tests:** dynamic dependencies, backdating, multiple traces,
  cancellation, rebase.
- **E-scenario tests:** each row of §6.2 is a scripted edit against the
  benchmark generator's five shapes at 10K and 100K lines, asserting the
  counters. They run in the repository check from their gate milestone on.
- **Determinism:** double run; `--jobs` ∈ {1, 2, 8, max}; three perturbation
  seeds; CLI versus daemon.
- **Key completeness:** positive and negative perturbation (INV-DRV-2/3) on a
  sampled 1% of products per run, fully on the corpus weekly.
- **Shadow mode:** 5% recomputation in the repository check.
- **Crash safety:** kill injection at each persistence step; corrupt-blob
  injection.
- **Daemon:** 100-cycle soak (T15); dropped-notification test; forwarding
  equivalence.
- **Benchmarks:** T3, T6–T10, T14, T15 on the 12 §12.6 suite; pathology
  fixtures for engine overhead (a 10,000-statement function, 8,000-deep
  generic chains).
- **Corpus families:** none specific; every corpus run goes through the
  driver.

## 11. Review checklist

1. Does a provider read anything not through its `Db` trait? Reject.
2. Is every new query kind in §4.2 with its key, reads and persistence policy,
   and covered by the key-completeness harness?
3. Do reads have the narrowest granularity available (item, conformance pair,
   type property) rather than a module or file?
4. Are parallel results collected in key order? Any `HashMap` iteration into
   a product?
5. Do counters increment exactly once per execution and never on reuse?
6. Is anything written to the store outside the temp-and-rename protocol?
7. Does the change add semantic logic to the driver? Move it to its owner.
8. Is the E-scenario gate still green, and is the allocation budget within
   10%?

### 11.1 Diagnostics allocated here (block ZK0750–ZK0799)

| Code | Meaning | Section |
| --- | --- | --- |
| ZK0755 | A yanked version is selected: an error under `--locked`, a note otherwise (D-161) | [09-modules-build](../09-modules-build.md) §9.5 |
| ZK0756 | `zaken publish` of a package with a `path` dependency (D-161) | 09 §9.5 |

Two codes against the block's budget of 20. Manifest and native-input errors
that [15-ffi-unsafe](15-ffi-unsafe.md) reports as "ZK0750 block" are
allocated here when 15 names them.

## 12. Resolved contradictions

1. **00 §3 lists S2's key as "hash of declaration headers".** This document
   implements it as `module_header_hash` over per-item `header_hash`
   (02-syntax §3.3), sorted by kind and name so that file and declaration
   order do not matter. Closed: 00 needs no change.
2. **Closed (00 §1).** 00 §1 now says four host targets (x86_64 Windows,
   x86_64 Linux, aarch64 Linux, aarch64 macOS). The store layout is per
   target and does not depend on the count.
3. **Closed (D-70).** The command set includes `lint`, `doc`, `affected`,
   `watch`, `run --interp` and `build --runtime none`; 09 §9.9 lists them.
4. **Closed (D-67).** S2 and S4 read the position-free hashes of
   [02-syntax](02-syntax.md) §3.3, and stored spans are token-relative; 03 §4.1
   and 04 §3.1 now say so.
