# 9. Modules, packages and the build system

**Decision.** Each unit has one job:
- **A module is a directory.** It is the unit of namespace, visibility,
  interface and compilation.
- **A package is a directory tree with a `zaken.toml`.** It is the unit of
  naming, versioning, coherence and distribution.
- **A declaration is the unit of invalidation.**

Applications, libraries and workspaces are not separate kinds; they are all
packages. Imports between modules form an acyclic graph. Dependencies resolve
by minimal version selection, and a content-hash lock makes builds
reproducible. Cargo-style features do not exist. Build logic is declarative,
with a sandboxed Zaken escape hatch. A module's interface file is a function of
its exported signatures alone.

Status: Zaken proposal. Research basis: [research/07-ext-modules-build.md](research/07-ext-modules-build.md), plus Buk's own state in [research/03-buk-std-modules-tooling.md](research/03-buk-std-modules-tooling.md).

## 9.1 What goes wrong elsewhere, and why

| Problem | System | Cause | Zaken's answer |
| --- | --- | --- | --- |
| The crate is the unit of compilation, coherence, macros, features and versions at once, so big crates compile serially and small crates pay for the orphan rule | Rust | language + tooling | Separate units: modules compile in parallel, coherence is per package |
| Cargo feature unification ("the union of all features") and mutually exclusive features | Cargo | tooling + ecosystem | No features; root-owned options that may not change any exported signature (§9.5) |
| `build.rs` and procedural macros run arbitrary unsandboxed code, and proc-macro expansion is not cached | Rust | language + tooling | Sandboxed `build.zk` in the compile-time interpreter; generators instead of proc macros ([08](08-metaprogramming.md)) |
| Monomorphization repeated in every crate that uses an instance | Rust | language + tooling | Instances deduplicated across the whole build ([12](12-performance.md) §12.3) |
| Auto-trait leakage: a body edit silently changes `Send`/`Sync` of an `impl Trait` | Rust | language | No opaque result types; no fact inferred from bodies ([06](06-types.md) §6.6) |
| `mod` declarations duplicate the file tree; visibility has many forms (`pub(crate)`, `pub(super)`, `pub(in path)`) | Rust | language (historical) | No `mod`; two visibility levels plus the `internal/` directory rule |
| `/v2` import paths for major versions | Go | tooling | Major versions are aliases in the manifest; imports do not change |
| `go.mod` and `go.work`, two workspace concepts | Go | tooling | One manifest kind; a workspace is the root package |
| A private edit changes `.swiftmodule`, so dependents rebuild | Swift | tooling + layout | Separate interface sections for `api` and `layout` (§9.4) |
| C++20 modules need dependency scanning; about 4% of popular libraries are done | C++ | late retrofit | Modules from day one; the file system is the module tree |
| Body-inferred public facts make interface files change on body edits | **Buk** | language | Interfaces come from declared signatures only |
| One file per module, cycles inside packages, three visibility levels, ten-plus identity channels per interface | **Buk** | language + tooling | Directory modules, no inter-module cycles, two levels, one hashed `api` section per exported item |

## 9.2 Modules and imports

```
acme/                           # a package (and its workspace)
├── zaken.toml
├── zaken.lock
├── main.zk                     # root module: `export func Main` makes it an executable
├── cmd/
│   └── acme-admin/main.zk      # a second executable, "acme-admin"
├── server/                     # module acme/server
│   ├── server.zk
│   ├── routing.zk
│   ├── routing_test.zk         # in-module tests: they see private names
│   └── http/                   # module acme/server/http (a separate module)
│       ├── request.zk
│       ├── socket.linux.zk     # target files, chosen by suffix
│       └── socket.windows.zk
├── internal/
│   └── pool/                   # importable only from inside acme/
├── libs/
│   └── wire/                   # a member package with its own manifest
│       ├── zaken.toml
│       └── codec/codec.zk
└── tests/e2e/e2e_test.zk       # black-box tests in their own module
```

- Every `.zk` file in a directory belongs to that directory's module. Files have
  no module header.
- Subdirectories are separate modules. Nesting implies nothing about
  dependency.
- **Imports are per file and qualified:**
  - `import std/fs` brings in the qualifier `fs`; `import acme/server/http as h`
    aliases it.
  - An unused import is an error.
  - There are no wildcards and no re-exports. Facades use exported aliases
    (`export type Request = http.Request`), which are declared interface
    entries.
- **The Std prelude** (`Option`, `Result`, `List`, `Map`, `String`, `Shared`,
  `Mutex`, the interfaces `Eq`, `Hash`, `Ordered`, `Display`, `Iterator`,
  `Cursor` and `Error`) is available without an import. Everything else is
  imported.
- **Imports between modules must be acyclic.** Inside a module, declarations may
  refer to each other in any order and cyclically. Two mutually dependent
  things belong in one directory.
- **There are no relative imports.** A module is named from its package root,
  so moving a file inside its directory never changes an import.

**Why directories and not files (Buk) or separate interface files (OCaml,
Carbon).** With directories, a module can be split into files freely, with no
import lines between them. The interface unit is coarse enough to amortize
reading interfaces and fine enough for parallelism. An explicit interface is
still produced, mechanically, from exported signatures, so nobody writes a
second file. Buk's one file per module produced many tiny interfaces and
allowed cycles inside packages, which made a whole package one strongly
connected component for checking.

## 9.3 Visibility

| Level | Spelling | Visible to |
| --- | --- | --- |
| Module-private | default | All files of the same module |
| Exported | `export` | Any module allowed to import this one |
| Package-internal | a module under an `internal/` directory | Modules under the parent of `internal/` (Go's rule, enforced by the compiler) |

The language has one keyword and one directory rule. File-private visibility,
Buk's `internal` keyword and Rust's `pub(…)` forms are left out: each would add
a hidden second interface per module with its own invalidation channel.

## 9.4 Interface files (`.zki`)

Each module compiles to a canonical interface file. It contains no spans, paths
or timestamps, and is sorted. It has separately hashed sections:

| Section | Contents | What depends on its hash |
| --- | --- | --- |
| `api` | Exported names and complete signatures: types, modes, parameter names (named arguments make them API), view dependencies, error sets, interfaces, constant types, and constant values as separate entries produced after the module's bodies. Per exported type: its kind, `@local`, needs-drop and must-finish (computed from structure where not declared). One entry per present (type, interface) conformance; a lookup that finds none is recorded in the reader's read set. An exported alias hashes its text plus its target's `api` hash. | Type checking of importers, **per imported item** |
| `layout` | Size, alignment and offsets of exported types with private fields; enum tags | Code generation of importers only (they re-emit, never re-check) |
| `inline` | Typed IR of exported generic bodies, and of the private generic helpers, interface default methods and type functions they reach | Instantiation in importers that use those items (per item) |
| `comptime` | Typed IR of exported functions callable at compile time, hashed per item | Only the compile-time evaluations that called that item |
| `tooling` | Documentation, spans | The editor only; never a build input |

**What this buys:**
- **A body edit to a non-generic function changes no section except its own
  `comptime` entry.** That entry re-runs only the compile-time evaluations that
  called the function; when there are none, dependents do nothing, and only
  that function's object and the link step re-run.
- **Type-definition facts live in `api`.** A private field edit that flips an
  exported type's needs-drop (or kind, or `local`) changes `api`, not just
  `layout`, so importers re-check exactly the items that use the type.
- Small functions the compiler chooses to inline across modules in release
  builds are handled by release-mode code generation, not by the interface.
- **An exported signature edit invalidates only the importers that use that
  item.**
- **Every function body can be checked in parallel.** The `api` sections come
  from one fast pass over signatures in module-graph order, before any body is
  checked. Only that cheap pass follows the module graph.

**Relation to Buk's `.bki`.**
- Kept: one sectioned, content-addressed interface with separate identities
  (contract, layout, code, tooling), early cutoff, and full verification of
  imported interfaces.
- Dropped: the ten borrow-relation kinds, access summaries, execution classes
  and inferred effects, since none exists in Zaken.
- Generic bodies travel as typed IR to be instantiated by the importer, not as
  re-verified MIR.
- Authority grants and the signing machinery are gone (§9.6).

Buk's projection code is about 32K lines, 12% of its compiler. Zaken's
interface writer and reader should be a small fraction of that, because the
interface is the declared signatures.

## 9.5 Packages, manifest and dependencies

```toml
# zaken.toml
[package]
name    = "acme"                        # import root; globally unique when published
version = "1.4.0"
zaken   = "2027"                        # language edition (semantics change only at edition boundaries)
# targets = [...]                       # optional; the default is the four 1.0 targets

[dependencies]
json   = { url = "https://pkgs.zaken.dev/json", version = "2.3.1" }   # a minimum version
json1  = { url = "https://pkgs.zaken.dev/json", version = "1.9.0" }   # another major: a separate alias
wire   = { path = "libs/wire" }                                       # local member
sqlite = { url = "https://pkgs.zaken.dev/sqlite", version = "0.8.0", lazy = true }

[unsafe]
allow = ["sqlite"]                      # packages allowed to contain unsafe or extern code

[options]                               # typed options; only the root package may set them
log_level = { type = "enum", values = ["off", "error", "info", "debug"], default = "info" }

[native]                                # declarative native inputs
c_sources = ["native/*.c"]
link      = ["sqlite3"]
embed     = ["assets/**"]               # roots readable by compile-time embed()
```

That is the whole format. There are no features, `build-dependencies`,
`dev-dependencies`, per-target dependency tables or profile sprawl:
- Test-only dependencies are ordinary dependencies used only from `*_test.zk`
  files, and `lazy` keeps them from being fetched otherwise.
- Build modes are three fixed ones: `debug`, `release` and `small`.
- `[unsafe] allow` names dependencies only. The root package's own `unsafe`
  code is always allowed, and `zaken audit` lists it (§9.6).
- `targets = [...]` in `[package]` lists the targets the package supports. The
  default is the four 1.0 targets (x86_64 Windows, x86_64 and aarch64 Linux,
  aarch64 macOS). Target files and every `const if` arm are checked against
  this list (D-46, D-Q11).

**Resolution: minimal version selection.** Each package states minimum versions.
The build uses, for each package and major version, the highest minimum
reachable from the root. Go's MVS is linear-time, deterministic and changes
versions only when a developer asks. `replace` exists only in the root
manifest.

**Lock and integrity.** `zaken.lock` records, for each resolved package:
- its version;
- the content hash of its source tree, which is the source of truth (Zig's
  rule; the URL is only a mirror);
- the hashes of its native inputs.

A hash mismatch is an error. The default registry keeps a transparent checksum
log, as Go's sumdb does. `zaken vendor` copies sources into `vendor/` by hash,
for builds without network access.

**Configuration without features:**
1. **Target files** by suffix (`*.linux.zk`, `*.windows.zk`, `*.posix.zk`). A
   module's exported interface must be identical on every target the package
   supports, and the compiler checks this. Platform-only APIs live in
   platform-named modules such as `std/os/linux`.
2. **Typed options**, readable in code as compile-time constants
   (`build.Options.LogLevel`).
   - Only the root package sets options, so conflicting requests cannot arise.
   - **An option may not affect any exported signature, constant or layout.**
     Options change bodies only. A value derived from `build.Target` may
     affect them, but only in platform-named modules (D-46).
3. **Optional functionality is a separate module or package.** With lazy
   dependencies and module granularity, unused parts are never fetched or
   compiled.

Freestanding and hosted builds differ by target, not by feature. `std/core` is
available everywhere and `std/os` only on hosted targets.

## 9.6 Unsafe code, foreign code and trust

Buk guards raw FFI and canonical Std names with authority grants: one file per
build graph, signed per machine with DPAPI. Programs needed `bukc authority
grant` after edits until decision F3, and the harness `grants` step took 88 s
(research/03 §3). Zaken replaces this with declared manifest facts:
- **Std ships with the toolchain** and owns compiler-known names by identity, so
  it needs no grant.
- **`[unsafe] allow` lists the dependencies that may contain `unsafe` or
  `extern` code.** A dependency that adds unsafe code in an update fails the
  build until the root allows it. The change shows in the lock-file diff, which
  is the review point.
- `zaken audit` lists every `unsafe` block with its reason, per package.

**Integrity comes from content hashes**, plus an optional signature on
published artifacts. This answers "did this code change without anyone
noticing" with tools people already review. A per-machine signing ceremony
does not answer it any better.

## 9.7 Build programs

Most packages need only the manifest. The escape hatch is `build.zk`,
described in [08-metaprogramming](08-metaprogramming.md) §8.7. It is written in
Zaken and runs in the compile-time interpreter, not as a compiled host binary.
It has no network access and may read only its declared inputs. It returns a
cached build graph instead of doing the work itself. A package with a
`build.zk` is flagged in `zaken tree` and in the registry.

## 9.8 Monorepos and large projects

- One root manifest, one lock and one cache.
- `zaken build ./...`, `zaken test ./server/...` and `zaken affected --since
  <rev>` use the module graph and per-item `api` hashes to list exactly the
  modules whose results can change.
- The cache is keyed by content, so switching branches reuses everything that
  matches.
- An optional remote cache is safe because inputs are hermetic. Native actions
  (`[native]` sources, `CImport`) hash the C toolchain and the include roots
  into their keys, or are excluded from the remote cache.

## 9.9 The toolchain is one command

| Command | Purpose |
| --- | --- |
| `zaken check` | Parse, resolve, type-check and borrow-check; no code generation |
| `zaken build` / `zaken run` | Debug build, using the fast backend; `--release` uses LLVM |
| `zaken test` | Runs `test` blocks and `*_test.zk` files; structured output ([13-agent-tooling](13-agent-tooling.md)) |
| `zaken fmt` | The formatter, with no options |
| `zaken fix` | Applies machine-applicable fixes |
| `zaken expand` | Shows generated code |
| `zaken explain ZKnnnn` | Explains a diagnostic |
| `zaken query` | Asks the compiler a semantic question ([13](13-agent-tooling.md)) |
| `zaken api diff` | Compares exported interfaces between two revisions |
| `zaken tree`, `zaken vendor`, `zaken audit` | Dependencies and trust |
| `zaken lsp`, `zaken mcp` | Editor and agent servers sharing the compiler's cache |
| `zaken lint` | Lint findings in the separate `ZL` code namespace (D-68) |
| `zaken doc` | Generates documentation from `///` comments and exported interfaces |
| `zaken affected --since <rev>` | Lists the modules whose results can change (§9.8) |
| `zaken watch` | Keeps the query graph resident and re-checks on every save |
| `zaken run --interp` | Runs through the MIR interpreter instead of native code |
| `zaken build --runtime none` | Builds without the task runtime, for freestanding targets |

## 9.10 Deliberately excluded

| Excluded | Reason |
| --- | --- |
| Feature flags and `cfg` on arbitrary items | Unification and API variance (§9.1) |
| Re-exports and wildcard imports | Second names for one entity; transitive interface hashes |
| Cycles between modules | They destroy separate checking and parallelism |
| A separate workspace file | One manifest kind is enough |
| A SAT-solving version resolver | MVS is linear and reproducible |
| Compiled build scripts with ambient access | Unsafe and uncacheable |
| Authority grants | Replaced by `[unsafe] allow`, lock diffs and `audit` |
| A second visibility keyword | `internal/` expresses it structurally |
