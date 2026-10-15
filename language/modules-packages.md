# Buk Modules and Packages

This document owns modules, imports, visibility, manifests, package identity,
and coherence.

Source files use .buk, manifests use buk.toml, resolved locks use buk.lock, and
materialized interfaces use .bki.

A package is a module graph: every `.buk` file under the package root is a
member module, with target-specific files selected by the manifest. Each member
file is exactly one module and begins with its declaration:

    module Accounts.Registration;

    import Std.{Arena, List, Path};
    import Accounts.Users.{UserId, UserStore};
    import Std.Json as Json;

Module names are declared and authoritative. The file's path and name never
constrain or derive the module name, and a dotted prefix confers no parent or
child relationship: `Accounts.Users` and `Accounts.Registration` are unrelated
modules that share a spelling. A module's identity is its package identity and
its module name. Module names are unique within a package after target
selection; two selected files that declare the same module name are an error
that names both files. Files selected for different targets may declare the
same module.

Declarations of every member module are collected package-wide before any body
is bound, so modules of one package may import each other in any pattern,
including cycles. Cycles among constant values or among type definitions are
still reported by constant evaluation and layout. Package dependencies form a
DAG.

An executable's `entry` file holds `Main`; its module name is free, and `Main`
by convention. Every other file is an ordinary member module.

Every declaration belongs to the module whose file declares it: conformance
members to their conformance's module, inherent members to their owner type's
module and interface default methods to their interface's module. Projected
identities, module authority and resolved-authority requests use that module.
Raw FFI authority is requested and granted for the exact modules that
`unsafe.raw_ffi_modules` lists, whichever module holds the entry; a module that
declares an `extern` function, or imports a raw FFI function from a dependency
or from another module of its package, needs it. A package-level problem
without a source location is reported against the package manifest.

Every member module has its own top-level namespace. Two modules of one package
may declare the same name at any visibility, and each module binds each
top-level name once: its own declaration of that name, or one import of it.
Declaring a name twice (as the same kind of declaration or two kinds, such as a
type and a function), declaring a name and importing it, or importing one name
twice in one module is an error that names both bindings, their kinds and their
files. A dependency import
conflicts only with a declaration of the module that imports it, so two modules
may import different declarations under one name.

A source name resolves only through the module's own declarations, then the
names that module imports (from other modules of its package, then from
dependency modules), then the prelude. A dependency declaration becomes a source
name in a module only as the exact declaration that one of that module's own
imports names; it is never found by its spelling among the declarations the
program has loaded. A program loads its whole dependency closure, but a
declaration loaded only because a dependency's signature, contract, conformance
or generic body reaches it is a semantic identity, not a source name: it is not
nameable, including another package's private declaration, and it conflicts
with no local declaration. A use of such a name reports how it could become
nameable: an import of the direct dependency module that exports it, or the
package that must be added as a dependency; a declaration its package does not
export can never be named. Pattern qualifiers (`value is Kind.Case`,
`value is Point { ... }`) are source names like any other: the qualifier
resolves in the pattern's module and must name the matched value's type by
identity, never a same-spelled declaration of another module or package. A
generic type's name qualifies a value of any of its applications
(`value is Maybe.Just(x)` for a `Maybe[i32]`), and a type alias qualifies a
value of its target type (`value is K.Second` with `type K = Kind`).
Values the compiler produces for a construct, such as the `Option` of a range
iteration, have the canonical identity of that type, whatever the construct's
module declares under the same name.

Module attributes apply to their own module, and any module may declare
`extern` functions. `@link(name)` associates that module's `extern`
declarations with the manifest's native key; an `extern` function's identity
and RawFfi authority use its declaring module. Within a package, C symbols are
one namespace: every `extern` declaration or C export of one symbol agrees on
its signature and calling convention, and `extern` declarations of one symbol
agree on their native key.

Resolution is exact. Wildcard lookup and suffix matching are not supported.
Local scope, current module, explicit imports, qualified paths, and the small
prelude are searched in that order. Ambiguity is an error. An import path names
exactly one module among the current package's modules and its direct
dependencies' exported modules (modules that export at least one declaration);
a path that names a module of more than one of them is ambiguous. A dependency
module without exports is resolved only when nothing else has its path, so that
importing from it reports its names as internal to that dependency. A package's
interface lists all its member modules, so a source-free consumer resolves the
same import paths as a build. An import of another module of the same package lists the imported
names (`import Accounts.Users.{UserId};`).
This order resolves explicit names only; implicit `using` candidate enumeration
never leaves lexical `using` parameters.

Declarations are module-private by default; because a file is one module, a
private declaration is visible only in its own file. `internal` exposes a
declaration to every module of its package. `export` projects it through .bki
under its module-qualified identity (`<package>/<module>/...`); dependent
packages see only exported declarations. Textual use from another module needs
an explicit named import from its declaring module. Imports are per module: a
dependency name imported by one module is not visible in another.

Accepted Meta identity insertion is an explicit reference, not textual lookup:
an authenticated Func/type/member handle from an authorized module/package index
can refer directly to its declaration without adding a lexical import. The
index and insertion both check ordinary visibility and the handle's attenuated
access. A current-package handle can name an internal declaration, never another
module's private declaration; dependency handles expose only authorized exported
declarations. No spelling becomes visible to subsequent unqualified source.
`Name` insertion still uses ordinary lexical lookup, including its imports. A private or internal violation names both files. Members
declared inside a type (methods and constants) take their own visibility
keyword, relative to the type's module. Fields and cases of an ordinary struct, view
struct, enum, flags enum, or union inherit the containing declaration's
visibility; construction and destructuring follow that same visibility. Buk has
no mixed field/case visibility. A conformance member has no keyword of its
own: it is visible wherever its conformance is, which is every module of the
declaring package, and other packages only for a public conformance (exported
target type and exported or imported interface). Use `opaque` when representation, construction,
or extraction must remain module-owned. Sealed and opaque authority belongs to
the declaring module, not to the whole package. Visibility never implies stable raw
layout, serialization, or export of package-local conformances.

Inherent functions are declared only inside the owning type's declaration and
cannot be added by another package or a reopening block. An interface conformance is
legal when the package owns either the type or interface. Two visible conformances for
the same normalized head are an error.
The exact ownership, alias and overlap rules are consolidated in
[package coherence](generics-interfaces.md#package-ownership-and-coherence).

The manifest owns package name/version, roots, target kind, entry source,
features, dependencies, workspace membership, profile, target policy, and
permitted native dependencies. Package-owned source, native, meta and declared
distribution inputs cannot escape their selected package root. A source
dependency path resolves relative to its declaring manifest and may identify a
sibling package (for example `../model`); that package has its own confinement
root. Package dependencies form a DAG.

```toml
[package]
name = "tool"
version = "1.0.0"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
model = { path = "../model", version = "1.4.2" }

[source.targets."x86_64-pc-windows-msvc"]
paths = ["src/windows.buk"]

[source.targets."x86_64-unknown-linux-gnu"]
paths = ["src/linux.buk"]

[workspace]
members = ["packages/*"]

[meta]
inputs = ["schemas/"]

[native.sqlite]
headers = ["vendor/sqlite/include/sqlite3.h"]
include_roots = ["vendor/sqlite/include"]
defines = []
clang_options = []
language = "c"
clang = "sdk-default"
treaties = ["ffi/sqlite.treaty"]

[native.sqlite.targets."x86_64-pc-windows-msvc"]
order = [{ input = "sqlite" }]
runtime = [
  { id = "sqlite-runtime", path = "vendor/sqlite/win-x64/sqlite3.dll", destination = "sqlite3.dll", loader = "sqlite3.dll" },
]

[native.sqlite.targets."x86_64-pc-windows-msvc".inputs.sqlite]
kind = "import-library"
path = "vendor/sqlite/win-x64/sqlite3.lib"
deployment = "packaged"
loader = "sqlite3.dll"
runtime = "sqlite-runtime"

[native.sqlite.targets."x86_64-unknown-linux-gnu"]
order = [{ input = "sqlite" }]

[native.sqlite.targets."x86_64-unknown-linux-gnu".inputs.sqlite]
kind = "static-archive"
path = "vendor/sqlite/linux-x64/libsqlite3.a"

[native.kernel32.targets."x86_64-pc-windows-msvc"]
order = [{ input = "kernel32" }]

[native.kernel32.targets."x86_64-pc-windows-msvc".inputs.kernel32]
kind = "system-library"
name = "Kernel32.lib"

[native.zlib.targets."x86_64-pc-windows-msvc"]
order = [{ input = "zlib" }]

[native.zlib.targets."x86_64-pc-windows-msvc".inputs.zlib]
kind = "static-archive"
path = "vendor/zlib/win-x64/zlibstatic.lib"

[native.render.targets."aarch64-apple-darwin"]
order = [
  { input = "startup" },
  { input = "render" },
  { input = "core-foundation" },
]

[native.render.targets."aarch64-apple-darwin".inputs.startup]
kind = "object-file"
path = "vendor/render/startup.o"

[native.render.targets."aarch64-apple-darwin".inputs.render]
kind = "dynamic-library"
path = "vendor/render/librender.dylib"
deployment = "external"
loader = "@rpath/librender.dylib"

[native.render.targets."aarch64-apple-darwin".inputs.core-foundation]
kind = "apple-framework"
name = "CoreFoundation"
```

Libraries omit `entry`. `meta.inputs` declares confined compile-time content
roots; exact reads and membership are hashed dependencies. Functions executed
by a source-free consumer use authenticated portable companions. Generated
declarations obey ordinary ownership, visibility and coherence.

Source `$` and attached generators request generation through the fact-completion
DAG. An optional `build.buk` declares tools, logical artifacts and later input
roots through the [Build capability](metaprogramming.md#build-actions). No manifest
pass ordering or compiler recheck loop determines language meaning. Dependency
queries expose only authorized public `.bki` facts. Package, dependency,
workspace, target/profile/feature, input and lock fields have schema-checked
types/defaults; unknown fields reject. These general Meta facilities are design,
not current manifest/parser evidence.

| Field | Type/default |
| --- | --- |
| package.name | required canonical identifier; it may not start with `buk.`, the root reserved for compiler-owned identities (PRJ008, decision MR9) |
| package.version | exact SemVer, default `0.0.0` for unversioned local packages |
| package.kind | `library` (default), `object`, `static-library`, `shared-library`, or `executable` |
| package.root | relative directory, default `src` |
| package.entry | required relative `.buk` path for executable |
| source.targets.triple.paths | non-empty, duplicate-free list of root-confined `.buk` files that belong only to that target; unlisted files are shared by every target; when any target table is present, every selected target must have one |
| dependencies.name | exactly one manifest-relative source `path` (sibling package roots allowed) or package-root-confined `artifact` ZIP, plus optional exact SemVer `version` assertion |
| package.files | exact root-confined declared file paths, default `[]`; no globs or links |
| package.license_files | exact root-confined license file paths, default `[]`; no globs or links |
| workspace.members | stable-ordered root-confined path patterns |
| features | named booleans, false unless selected |
| target/profile | named policy selected by build request |
| meta.inputs | relative declared content roots |
| unsafe.reasons | `review` (default) or `strict` |
| unsafe.raw_ffi | `deny` (default) or `audited`; audited requires resolved-graph authority |
| unsafe.raw_ffi_modules | exact declaring/calling module names, empty by default; no globs |
| native.name.headers/include_roots/treaties | stable-ordered root-confined paths, empty by default |
| native.name.defines/clang_options | stable-ordered typed strings, empty by default |
| native.name.language | `c` (default) or another implemented Clang mode |
| native.name.clang | authenticated tool identity, `sdk-default` by default |
| native.name.targets.triple.inputs.id | exactly one typed native input |
| native.name.targets.triple.order | ordered input/group/whole-archive items |
| native.name.targets.triple.runtime | id, hashed path/artifact, loader identity, package destination |

Each native key defines one package-qualified `NativeDependencyId`. A target
entry's input kind is exactly `system-library`, `static-archive`,
`import-library`, `dynamic-library`, `object-file`, or `apple-framework`.
File kinds use a package-root-confined path or authenticated package artifact;
system libraries/frameworks use `name` and bind to the selected SDK/toolchain
identity. An import library is the Windows linker input; its DLL is a separate
runtime payload. A `.lib` suffix never selects static versus import semantics.
The alpha `apple-framework` kind is system-SDK-only; vendored framework bundles
remain unsupported until they have a verified runtime-bundle policy.
An input uses exactly one of `path`, authenticated `artifact`, or SDK `name`.
The base header/include/define/option/language/Clang/treaty fields apply to every
target; an exact target table may replace an entire field, never merge it
implicitly. Unknown fields reject.

Each non-system `import-library` or `dynamic-library` declares `deployment =
"packaged"` or `"external"` plus its exact loader identity. Packaged inputs also
reference one runtime entry by id. Resolution verifies the import name, SONAME,
or install name; architecture; target; content identity; runtime loader value;
and payload bytes as one pairing. External deployment binds an authenticated
loader identity and makes no packaging claim. Missing or mismatched pairings
fail before LinkPlan/RuntimePackagePlan publication.

`order` is semantic and contains `{ input = "id" }`,
`{ group = ["a", "b"] }`, or `{ whole_archive = "id" }`. Repeated occurrences
are preserved. Groups contain only static archives and require target linker
rescan support; whole-archive accepts only a static archive. Unsupported kinds/policies diagnose rather than dropping
flags. There is no raw linker-argument or ambient search-path field.
For example, cyclic archives use
`order = [{ group = ["codec-a", "codec-b"] }]`, while registration archives
use `order = [{ whole_archive = "registrations" }]`; both names resolve only
within the same target's `inputs` table.

Native requirements expand recursively at each dependency edge: a package emits
its selected `NativeDependencyId`s in canonical identity order while preserving
each dependency's explicit `order` sequence exactly, then expands dependency
packages in canonical PackageIdentity order. TOML table encounter order is
never semantic. Every occurrence is preserved; the initial planner performs no
deduplication. A later normalization requires proof of byte-identical emitted
order and an explain record. Cycles require an explicit archive group.

Product kind derives propagation and cannot be overridden. `library`, `object`,
and `static-library` propagate unresolved link/runtime requirements;
`shared-library` consumes its link closure and propagates its verified output
and transitive runtime requirements; `executable` consumes the final LinkPlan
and RuntimePackagePlan. Consumers do not redeclare a dependency package's
requirement. Missing target entries or product boundaries diagnose.

A shared product creates one target-bound `ProductNativeOutputIdentity` from
package/product identity. It binds the platform link artifact, packaged runtime
payload, verified loader identity, and `RuntimeDestinationIdentity`. `.bki`
projects those symbolic facts; `buk.lock` retains paths, bytes/hashes, SDK, and
toolchain resolution. Downstream LinkPlan/RuntimePackagePlan verification keys
and authenticates this identity like a declared native input.

Runtime destinations are target-normalized output-root-relative paths.
Absolute/parent traversal, separator aliases, target-equivalent case collisions,
and file/directory prefix collisions reject before packaging. The normalized
path is `RuntimeDestinationIdentity`.

`buk.lock` records exact package/content/feature/target resolution and, for
each native dependency, the selected clause, kind, artifact content hash or SDK
member identity, ordered policy, propagation, runtime payload/destination,
verified loader pairing and `RuntimeDestinationIdentity`, resolver schema, and
toolchain target. It is the only dependency identity used
by a reproducible build; no ambient library search may change a build silently.
The selected native graph participates in PackageIdentity, WorkspaceSnapshot,
query/build receipt identity, and package-impact analysis.

`bukc resolve <buk.toml>` rewrites `buk.lock` from the canonical resolved graph.
An ordinary `bukc build` also refreshes the lock after resolution;
`bukc build --locked` rejects a missing (PRJ023) or stale (PRJ024) lock before
compilation, and `bukc resolve --locked` performs only that check, writing
nothing. `bukc measure native` never writes the lock. The
deterministic JSON lock records package versions, manifest/source hashes,
dependency identities, target, profile, and toolchain identity.

`bukc prepare [--profile <p>] <buk.toml>...` compiles the named library
packages and their dependencies through the ordinary dependency route and
publishes them into the user's library store; it writes no outputs, refuses
executable packages (PRP001), and reads authority fresh, so only a later build
whose library keys match (equal profile, toolchain, grant scopes and closure
images) is served from the store. `pwsh ./tools/buk.ps1 grants` prepares every
tracked `lib/` package this way.

`bukc package <buk.toml> --out <archive.zip>` uses the existing packaging writer
and canonical resolver. Executable products contain `buk.toml`, `buk.lock`,
the executable, verified runtime payloads and declared/license files; their
compiler intermediates (`.o`, `.obj`, `.bki`) are excluded. Source-free library
products are a distinct product kind through this same route, with the required
interface and native companions included. This is a ratified artifact contract;
implementation and fresh-process evidence remain incomplete until delivered.

```toml
[dependencies]
codec = { artifact = "vendor/codec.zip", version = "1.2.3" }

[package]
files = ["data/schema.json"]
license_files = ["LICENSE"]
```

Artifact and source path dependencies share package identity, coherence,
resolution, DAG and authority rules. Missing source in a selected source-free
artifact is expected, not a reason to search for source or bypass admission.
The consumer lock binds the exact archive content hash and expected signer,
package, version, target, cohort and resolution identities. Locked/offline
consumption never discovers ambient dependencies or silently changes identity.

A library artifact is a deterministic ZIP for one selected target. Its one
canonical signed UTF-8 `buk.artifact.json` inventory binds format/schema,
library kind, existing package identity/name/version, target/cohort,
PublicContractHash, exact resolution identity, signer fingerprint and sorted
entries `{ path, role, byteLength, sha256 }`. Entries contain buk.toml/buk.lock,
the logical .bki bundle and needed generic/target/native companions, selected
native link/runtime payloads and explicit files/licenses. Compile-time
executables enter only when their capability is implemented and requested.
No caches, signing secret, undeclared source or host-absolute path is included.

The inventory signature covers all its fields except the signature itself,
using the existing projection signing/cohort/trust boundary. The inventory
does not list/hash itself; the consumer lock hashes the final ZIP separately,
avoiding a self-reference. Exact declared files are included once and their
roles authenticated. The inventory transports existing identities; it is not
another package manifest, resolver or authority grant.

Before loading or executing imported content, reject missing/extra entries,
duplicate normalized names, absolute/parent traversal, separator/case/prefix
collisions, symlinks/reparse entries, length/hash mismatches, decompression
budget exhaustion, incompatible target/cohort/key and missing closure members.
Validate the complete inventory before atomic publication/extraction into
owned storage. Interrupted output preserves the previous valid artifact.
Native identities, loader pairings, link order and SDK requirements retain
their existing verification, including when exact external SDK inputs must be
supplied separately. Artifact trust follows
[projection](../compiler/projection-interface.md), never an embedded key alone.

The prelude is intentionally small: foundational identities such as Unit,
Never, Option, Result, Span, and StringView. In bound position it also
supplies the structural predicate `Copy` (`requires T: Copy`), a compiler
builtin identity rather than a declaration (decision GC4); a module's own
declaration named `Copy` shadows it like any prelude name. It provides no
ambient services and does not weaken exact module resolution.

Prelude `Option` and `Result` come from the authenticated Buk.Std.Kernel
identity in the declared dependency graph. The compiler does not fetch Kernel
or add a dependency to make them available. Explicit imports, current-module
and local declarations keep the ordinary shadowing order. `attempt` requests
the authenticated Result application directly, even when a user declaration
owns the spelling `Result`; a graph without that identity cannot use `attempt`.

The canonical form omits prelude names. An explicit import member is
redundant only when it is proven so by resolved identity: it resolves to
exactly the identity the prelude would supply for that name in that module,
and removing it changes no resolution in the module. A redundant member is a
canonical-fix warning, and its fix removes only that member without changing
any resolved identity. An import that gives a prelude spelling a different
declaration (a user `Result`) changes meaning and is not redundant.

An executable selects one Main. Minimal programs need no allocator:

    export func Main(): i32
    {
        return 42;
    }

Programs needing process-root allocation declare it explicitly:

    export func Main(args: Args, in storage: Allocator): i32 fails StartupError
    {
        ...
    }

Generated startup supplies the System-backed process-root Allocator to that
declared lexical capability. It is not a global allocator and ordinary APIs
have no System fallback. Typed startup failure is reported at the runtime
boundary and maps to a failing process status; Panic is contained/reported by
startup policy, Trap terminates, and ordinary typed failure/process exit remain
distinct.

Fallible entry signatures are `export func Main(): i32 fails E` and
`export func Main() fails E`. Success exits with the returned i32 or 0 for
Unit. An escaped typed failure first runs Main's ordinary armed cleanup.
Startup then owns the failure and exits with status 1 after reporting and
discharging it. A MustDrop failure requires its exact `@cleanup` role; otherwise
admission names the failure type and suggests catching and discharging it in
Main. Startup teardown and allocator-balance checks follow that discharge.

Under D-2026-10-07-18, formatting selects the authenticated
`Std.Kernel.Format.DisplayFormat.Display` nominal conformance, through ordinary
generic instantiation and verified calls, with
`Std.Platform.ErrorOutput.Standard` as the TextWriter. These declarations come
from the already declared graph; no package is fetched or added and source
imports solely for startup reporting are unnecessary. A selected conformance
with missing Platform is a located Main diagnostic suggesting the dependency
or handling/reporting the failure inside Main. Without the canonical protocol
or conformance, startup writes `error: <failure type name>` and a newline to
stderr without requiring Platform.

Formatted reporting writes `error: `, calls Display with Look on the original
failure, and writes a newline if Display succeeds. It does not allocate,
buffer or sanitize formatter output; a formatter may itself write newlines.
A typed writer failure stops the attempt without retry or recursion. Its value
is disposed normally and the escaped original is discharged exactly once.
Original cleanup is armed before user formatting, so formatter Panic uses
ordinary armed cleanup and startup's Panic exit policy; Trap remains fatal
without cleanup. Original cleanup follows normal/write-failure reporting.

.bki contents and contract identity are owned by
[compiler projection](../compiler/projection-interface.md).

Native dependency entries declare headers/includes/defines/language mode,
Clang/tool identity and FFI treaty inputs under the same logical identity;
manifests also declare `unsafe.reasons = "strict"` and any exact
requested Raw FFI modules. Trusted
authority is an authenticated resolved-graph grant, never self-granted source
metadata. Source `@link(sqlite)` associates a Raw module's declarations with
the manifest key; it cannot name or override physical inputs. Raw
modules own exact bindings; safe modules own treaty-generated or
audited domain APIs. `unsafe.raw_ffi = "deny"` is the default even when unsafe
blocks are permitted. An audited request becomes effective only through an
authenticated workspace/lock grant for each exact declaring or calling module;
generated binding receipts and compiler-owned Std platform grants use the same
resolved authority. Source and package manifests cannot self-grant RawFfi.

Resolved-authority grants bind normalized root/package locations and every
dependency edge, every complete manifest, ordered native facts and their content,
target, toolchain and compiler build. Every package currently requesting raw FFI,
trusted primitives or canonical semantics, including an unselected requester,
binds its full Buk source and its complete dependency closure's source. Buk
source outside those closures is excluded, so ordinary application edits retain
the grant. Current declarations and manifests recompute the requesting set on
each validation; a source-only new request invalidates the old grant. Explicit
selection still grants only the selected requesters. Optimization profile is
excluded; compilation identities and cache keys retain full source identity.

The unsafe-reason setting applies uniformly to every module in the package and
inherits from workspace policy unless the package selects a stricter value.
RawFfi authorization is deliberately module-exact and may only narrow the
authenticated graph grant; it is not a reason-policy override or target/profile-
dependent safety weakening.

Unicode and optional globalization data roots are declared meta inputs with
unique artifact slots; normal builds have no network authority. Target policy
distinguishes baseline-required from permitted specialized ISA features.
Build-host CPU detection is never an input. Runtime Cpu.Features is explicit
program behavior, not package resolution.

## Restricted-construction aggregates

CORE-OPAQUE-AGGREGATE-001 accepts the implemented `sealed struct` and
`sealed union` forms. [N2](../roadmap/history/claude-follow-up-reassessment-2026-09-14.md)
supersedes P6's earlier opaque-aggregate spelling; there is no dual syntax.
The implementation is bounded to the ownership, projection, and source-free
consumer rules below; it does not add per-field visibility or auto-forwarding.
They expose one readable aggregate shape at their declaration visibility while
reserving construction and field/payload mutation or extraction to the defining
module. Existing `opaque Name: Repr` retains hidden representation/extraction.

Outside the module, Look field access and Look patterns are legal. Construction
literals/contextual cases, with-updates, Change field projections and Take of a
field/payload reject. Whole-value transfer remains legal. View backing follows
the aggregate owner and the ordinary field contract. Look access does not remove
interior mutation supported by a field's own Share/Sync API; authors needing
stronger invariants expose a narrower view or keep the existing opaque wrapper.

Field/case names, payload types and exhaustive shape are public API and affect
projection hashes and API diff. Physical layout is not stable without its
separate ABI contract. Module construction authority must survive imported
capsules; source-free consumers cannot forge constructors or mutation access.
No per-field visibility or privileged test-package access accompanies the form.

### Hidden inline opaque representation

The same acceptance permits `opaque Name { fields; members }` alongside
`opaque Name: Repr`. Inline fields form an anonymous hidden product owned by
the existing nominal opaque declaration. Inside the defining module, ordinary
field access and initialization use that representation; outside it, fields
cannot be read, matched, constructed, changed or extracted. Exported methods
remain explicit and conformances never forward automatically.

Sealed types publish their readable shape and module authority. Opaque types
publish their contract and authenticated layout/representation dependencies,
without exposing private field names as source API. Both retain actual backing,
cleanup and crossing facts, including through generic executable capsules.
S12's name-first field/parameter syntax applies when these later forms land.
No properties, mixed visibility or public auxiliary Representation type is
required. Aggregate ownership remains the ordinary law; hidden fields do not
erase borrowed backing or internal-view construction obligations.
