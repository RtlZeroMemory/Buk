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
- **Imports between modules must be acyclic** in every (target,
  configuration) build; the error names the configurations (D-154). Inside a
  module, declarations may refer to each other in any order and cyclically.
  Two mutually dependent things belong in one directory.
- **Test modules.** A directory holding only `*_test.zk` files (`tests/e2e/`
  above) is a test module: it may import anything, including modules that
  import the module under test, and nothing may import it. This is Go's
  `package foo_test`. An in-module test file may not import a module that
  imports its own module (design/03 §4.2 rule 9).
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
| `api` | Exported names and complete signatures: types, modes, parameter names (named arguments make them API), view dependencies, error sets, interfaces, constant types and grades, the values of **signature-grade** constants only, and member-name entries. Per exported type: its kind, `@local`, needs-drop and must-finish (computed from structure where not declared). One entry per present (type, interface) conformance; a lookup that finds none is recorded in the reader's read set. An exported alias hashes its text plus its target's `api` hash. **Produced before any body of the module is checked** (D-150). | Type checking of importers, **per imported item** |
| `layout` | Size, alignment and offsets of exported types with private fields; enum tags; full shapes for reflection with each type's shape hash, kept out of the interface hash (D-175) | Code generation of importers, and evaluations that reflected on the type |
| `collect` | One entry per `@register(R)` or `@register(r)` declaration, source-written or constructed, never a splice output: the registry type, the registrant (which must be exported, ZK0661), its kind and the payload constant `r`; one sub-hash per registry type (D-106, D-177) | Only the collections of that registry whose scope, the dependency closure of the demanding package, contains the module |
| `inline` | Typed IR of exported generic bodies, and of the private generic helpers, interface default methods and type functions they reach; produced after the module's bodies are checked (`ModuleBodies`, D-200), like `comptime` | Instantiation in importers that use those items (per item) |
| `comptime` | Typed IR of exported functions callable at compile time, hashed per item | Only the compile-time evaluations that called that item |
| `tooling` | Documentation, spans | The editor only; never a build input |

**What this buys:**
- **A body edit to a non-generic function changes no `api`, `layout` or
  `collect` entry in any module.** It changes the `comptime` entries whose
  closure contains the function, so only the compile-time evaluations that
  read them re-run, and importer bodies re-check only where such an
  evaluation's value changed. A constant computed by a same-module function is
  *body-graded*: its value never enters `api`, and using it in a signature is
  an error (ZK0251, D-150), so no chain from one module's bodies to another's
  signatures can form. The traced case is
  [design/01](design/01-driver-query-cache.md) §7.12.
- **A registration is an S3 fact.** `@register` is indexed with the syntax
  and resolved at S3, so adding one changes only its module's `collect`
  section, never an `api` hash; a registrant's body edit changes nothing in
  it; and only the `meta.Collect[R]` evaluations whose scope contains the
  module re-run (E13b).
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

[options]                               # this package's own typed options (D-152)
log_level = { type = "enum", values = ["off", "error", "info", "debug"], default = "info" }

[options.json]                          # root only: values for a dependency's declared options
max_depth = 128

[native]                                # declarative native inputs
c_sources  = ["native/*.c"]
c_flags    = ["-DNDEBUG"]
link       = [{ name = "sqlite3", kind = "dynamic" },   # kind = "dynamic" | "static"; optional path
              { pkg = "libpng" }]       # resolved by the driver's built-in .pc reader (D-239)
pc_paths   = ["C:/sdk/lib/pkgconfig"]   # directories searched for .pc files
link_paths = ["C:/sdk/lib"]             # root only; absolute paths allowed here and hashed into the lock
frameworks = ["CoreFoundation"]         # macOS
embed      = ["assets/**"]              # roots readable by compile-time embed()

[comptime]
steps = 200_000_000                     # clean-build budget of compile-time steps for this package (D-179)

[[native.cimport]]                      # header import (design/15 §7.2, A9)
bind    = "bind/sqlite.toml"
module  = "sqlite"                      # safe module; the raw module is sqlite/raw (a platform module, D-163)
headers = ["vendor/sqlite3.h"]
```

`[package] kind = "staticlib" | "dylib"` builds a C-consumable library (D-82).

**Native link inputs (D-239).** `{ pkg = "<name>" }` is resolved by the
driver's built-in `.pc` reader over `pc_paths`, with the flag allowlist `-I`,
`-D`, `-L`, `-l`, `-framework` and `-pthread`; any other flag is an error that
names the `.pc` file (design/15 §7.12). The `.pc` files read, the resolved
flags and the copied closure of non-system shared libraries are hashed into
`zaken.lock`, so `--locked` fails when any of them changes.

**Compile-time budget (D-179).** `[comptime] steps` (default 2×10⁸) bounds the
compile-time steps of every evaluation demanded while this package builds from
an empty cache; a step is one executed MIR statement or terminator.
Exceeding it is ZK0625, which lists the five largest evaluations, and
`zaken tree` and the registry show the package's recorded cold steps beside
it. One evaluation's own budget is 10⁷ steps unless `@budget` raises it
(ZK0624).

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
manifest. The gaps Go leaves are closed by D-161:

| Question | Go | Zaken | Why the difference |
| --- | --- | --- | --- |
| Withdrawn versions | `retract` in a later `go.mod`; still selectable as a minimum | Registry **yank**: still selected when it is a stated minimum, never chosen by `zaken update` or for a new requirement; `--locked` fails on a yanked version in the lock (ZK0755), otherwise a note | Same reproducibility; the lock is the review point, so it must show the yank |
| 0.x versions | `v0` is one unstable line: `v0.8` → `v0.9` may break silently | The compatibility unit of `0.y.z` is `0.y` (Cargo's rule); `0.8` and `0.9` need separate dependency keys | Semver says `0.y` minors break; MVS must not unify them |
| Path dependencies | `replace` with a path, rejected on publish by convention | `zaken publish` rejects any `path` dependency (ZK0756) | A published package must resolve without the author's tree |
| Major versions | `/v2` in import paths | A separate dependency key per major (`json1`, `json`) | Imports never change on an upgrade |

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
2. **Typed options, namespaced per package (D-152).** Each package declares
   its own options in its own `[options]` table, with a type and a default, and
   reads only those (`build.Options.LogLevel` in package `acme` is
   `acme.log_level`).
   - **Only the root sets values**: `[options.<package>]` tables in the root
     manifest, or `--option json.max_depth=128`. An intermediate package can
     neither set nor read a dependency's options.
   - **Diamond rule: one unit.** MVS selects one version per package and
     compatibility line, and that package has exactly one value per option in
     the build, the root's or its default. Two packages that depend on `json`
     get the same `json`; no unification step exists, because no one but the
     root can ask for a value.
   - **An option may not affect any exported signature, constant or layout.**
     Options change bodies only. A value derived from `build.Target` may
     affect them, but only in platform modules (D-46, D-163).

   **The Cargo counterexample, worked.** In Cargo, crate A enables
   `reqwest/rustls-tls` and crate B enables `reqwest/native-tls`; feature
   unification compiles both into B's build, and a mutually exclusive pair
   fails or silently picks one. In Zaken: (a) an additive capability (serde's
   `derive`) is a separate module (`serde/derive`) that A imports and B does
   not, so nothing unifies; (b) a choice of backend is an option of the `http`
   package, `tls = { type = "enum", values = ["native", "rustls"] }`, which
   only the root sets, once; A and B compile against the same `http` `api`
   whatever the value, because the option cannot change it; (c) a library
   that needs rustls-specific API imports the `http/rustls` module directly.
   No configuration of A and B can conflict.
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
It has no network access and may read only its declared inputs. It reads files
only through `embed` under the manifest's roots, and every path it passes to
an action must lie under a declared root (`[native]` sources, headers,
`embed`); any other path is ZK0623. It returns a cached build graph instead
of doing the work itself. A package with a `build.zk` is flagged in
`zaken tree` and in the registry.

## 9.8 Monorepos and large projects

- One root manifest and one lock. Content-addressed products live in one
  machine-global cache shared by every workspace; the query graph stays per
  root (D-153). The cache is in the user's own trust domain: every product is
  checked on read and recomputed on mismatch, and nothing is signed locally
  ([design/01](design/01-driver-query-cache.md) §4.4).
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
