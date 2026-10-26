# 03 — Buk audit: Std, modules/packages, .bki, build pipeline, tooling

> **Errata (2026-10-27).** From the fix-cycle full read ([reviews/fix-cycle/reader-b-research-and-buk-facts.md](../reviews/fix-cycle/reader-b-research-and-buk-facts.md)).
> This report is not rewritten; these corrections take precedence (D-101).
> - **NEW-RS03-1.** `find lib -name '*.buk'` returns 56 because 17 packages contain a `.buk` cache directory: Std is
>   39 files plus 17 directories (`git ls-files lib | grep '\.buk$'`: 39 files, 9,167 lines).
> - **NEW-RS03-2.** 259,473 compiler lines (`find src -name '*.fs'`) include untracked and generated files; the
>   tracked figure is 259,305 in 248 files.
> - **NEW-RS03-3.** Diagnostic codes: "about 850" omits ABI 22, SVC 16, LLVM 7 and CGN 5. The pattern
>   `[A-Z]{2,4}[0-9]{3}` gives 906 tokens in 24 prefixes; the top 16 families sum to 897; SEM = 345 holds.
> - **NEW-RS03-4.** Grants are not a Windows-only crypto dependency: other hosts use HMAC-SHA256
>   (`FfiBindgen.fs:84-101`).
> - **NEW-RS03-5 (recalled facts).** Cargo has no permission for a dependency's `unsafe` (`[lints] unsafe_code`
>   covers one's own crate); Go enables cgo through `CGO_ENABLED` or build tags, not `go.mod`. "Most fast-building
>   languages ship typed HIR/AST for generics" is doubtful: Rust ships MIR in rmeta and Go its unified IR; the
>   difference from Buk is re-verification.
> - **NEW-RS03-6.** Buk's "no Try twins" law (`F:\Buk\std\charter.md:75`) is kept by Zaken (D-211), which
>   reverses D-96's first text; 18 §18.4 row G7 records it.

Audit of `F:\Buk` at `main` 3cf422e1c (2026-10-26), read-only. Every fact cites
`path:line` (paths relative to `F:\Buk`). Feature state uses five classes:

- **works**: ledger `validated` or `implemented` with evidence, or exercised by
  tests/receipts;
- **partial**: ledger `implementation-active`, or implemented with named gaps;
- **designed**: ledger `designed-*`, or specified in a language/compiler/std
  owner document with no implementation;
- **planned**: a queued/proposed slice with no code;
- **unknown**: no evidence either way found.

Sections separate **Facts** from **Interpretation**. `showcase/` is never used.

---

## 0. Measurements taken for this audit

| Quantity | Value | Source |
| --- | --- | --- |
| F# compiler, all `src/**/*.fs` | 259,473 lines | `find src -name '*.fs' \| xargs cat \| wc -l` |
| Std (`lib/**/*.buk`) | 9,167 lines, 39 files, 20 packages | `find lib -name '*.buk'`; `ls lib` |
| Largest Std files | `Std.Kernel/src/scalars.buk` 1,519 (generated), `Std.Runtime/src/runtime.buk` 1,257, `Std.Platform/src/windows.buk` 999, `linux.buk` 743 | wc |
| Projection (`src/Buk.Semantics/Projection/*.fs`) | 21,748 lines, 20 files | wc |
| Imports (`src/Buk.Semantics/Imports/*.fs`) | 4,630 lines | wc |
| Source-free / store / cache (`SourceFreeDependencies` 2,135, `SourceFreeCompilation` 779, `LibraryArtifactStore` 1,678, `LibraryCompilationMemo` 923, `LibraryCacheKey` 373, `ImportAdmission` 183, `DependencyImports` 336) | ≈6,400 lines | wc |
| Manifest/loader `src/Buk.Project/Project.fs` | 2,344 lines (one file) | wc |
| Authority + bindgen `src/Buk.Compiler/FfiBindgen.fs` | 1,464 lines | wc |
| Client `src/Buk.Client/*.fs` | 995 lines | wc |
| Harness `tools/buk.ps1` | 4,503 lines | wc |
| Corpus test cases `tests/corpus/**/*.buk` | 5,944 files | find |
| Distinct diagnostic code literals in `src/` | ≈850 (SEM 345, SYN 131, BKI 124, MIR 82, HIR 68, PRJ 31, FFI 20, CAN 17, LNK 13, BND 8, LEX 6, others 1 each) | `grep -oE '(BKI|SEM|…)[0-9]{3}'` |
| `bukc explain <code>` catalogue | 30 codes | `src/Buk.Compiler/DiagnosticExplanations.fs:1-10` + grep |
| MIR operator cases | 72 unary (`MirModel.fs:32`), 45 binary (`MirModel.fs:111`) | awk count |
| Compiler primitive inventory | 112 identities in 11 families; 1 family (8 identities, trusted runtime bridges) bootstrap-temporary | `status/compiler-primitives.json` (`primitiveFamilies`; trusted-runtime-bridges at :350) |

The brief said Std is 56 files; I count 39 `.buk` files (9,167 lines). The line
total agrees with the brief; the file count does not. The rewrite plan's survey
says "7,940 lines in 20 packages, 1,081 of them generated" at `4972dbcc`
(`roadmap/stdlib-rewrite-plan.md:66-67`).

---

## 1. Modules, packages, namespaces, manifests, locks

### Facts

**Module.** "Every `.buk` file under the package root is a member module…
Each member file is exactly one module and begins with its declaration"
(`language/modules-packages.md:9-13`). Module names are declared, not derived
from paths; a dotted prefix confers no parent/child relationship
(`modules-packages.md:19-23`). Identity = package identity + module name
(`:23-24`). Duplicate module names after target selection are an error naming
both files (`:24-26`).

**Cycles.** Declarations of all member modules are collected package-wide before
any body is bound, so modules of one package may import each other cyclically;
package dependencies form a DAG (`modules-packages.md:28-32`).

**Namespace.** Each module has its own top-level namespace; duplicate binding of
a name in one module (declaration vs import, two imports) is an error naming
both (`modules-packages.md:47-55`). Resolution order: own declarations →
imports (same package, then dependencies) → prelude (`:57-59`). Exact
resolution; "Wildcard lookup and suffix matching are not supported" (`:88`).
Transitively loaded declarations are semantic identities, never source names
(`:62-66`).

**Visibility.** Private by default (file-scoped, since file = module);
`internal` = package-wide; `export` = projected through `.bki` under
`<package>/<module>/...` (`modules-packages.md:102-108`). Fields/cases inherit
the containing declaration's visibility; no per-field visibility
(`:119-123`). `opaque` and `sealed` give module-owned construction
(`:125-128`, `:520-561`). Inherent members only inside the type declaration;
no reopening; conformance legal when the package owns type or interface
(orphan rule) (`:130-133`).

**Imports.** Named imports `import Accounts.Users.{UserId};` are required for
same-package modules (`modules-packages.md:96-98`). The doc example shows
`import Std.Json as Json;` (`:17`), but the only corpus use of `as`
(`tests/corpus/fail/modules-structure/src/main.buk:9`) is an expected
rejection (SEM361), and no `run` corpus case uses `as`. Binding a module by its
last segment (`import Std.Files;` → `Files`) is a proposed readiness slice
(`roadmap/slices/MODULE-ALIAS-001.md:1`; `roadmap/stdlib-rewrite-plan.md:206`).

**Prelude.** Small: Unit, Never, Option, Result, Span, StringView, plus the
`Copy` predicate in bound position (`modules-packages.md:409-414`). Prelude
Option/Result come from the authenticated Buk.Std.Kernel identity in the
declared graph; "The compiler does not fetch Kernel or add a dependency"
(`:416-421`). So every program that wants `Option` must list Std.Kernel as a
path dependency.

**Manifest — designed surface.** The owner doc lists package name/version/kind
(`library|object|static-library|shared-library|executable`), root, entry,
`source.targets.<triple>.paths`, dependencies (`path` or `artifact` ZIP +
exact SemVer assertion), `package.files`, `license_files`,
`workspace.members`, `features`, target/profile, `meta.inputs`, `unsafe.*`,
`native.*` (`modules-packages.md:247-271`), with a large native-dependency
model (link order algebra, import libraries vs DLLs, runtime payloads, loader
identities) (`:273-330`). It states "These general Meta facilities are design,
not current manifest/parser evidence" (`:244-245`).

**Manifest — implemented surface.** `src/Buk.Project/Project.fs` is a
hand-written line/regex TOML subset. Accepted tables: `[package]`,
`[dependencies]`, `[unsafe]`, `[native.*]`, `[source.targets."…"]`
(`Project.fs:719-735`); any other table is `PRJ002 unsupported manifest table`
(`:741-743`). Package fields: only `name, version, kind, root, entry`
(`:803-813`). A dependency must be exactly
`name = { path = "...", version = "x.y.z" }`; `artifact` is not accepted
(`:751-790`). So `[workspace]`, `[features]`, `[meta]`, `package.files`,
`license_files` and `artifact` dependencies are **designed only**.

**Dependency resolution.** Only manifest-relative `path` dependencies; the
version is an exact-SemVer assertion, not a constraint solved against a
registry (`modules-packages.md:255`, `Project.fs:780-782`). No registry, no
version ranges, no fetching. Example: bsum lists three Std packages by relative
path (`dogfood/bsum/buk.toml:8-11`); Std.Platform lists eight sibling Std
packages (`lib/Std.Platform/buk.toml:7-15`).

**Target-specific sources.** `[source.targets."<triple>"] paths = [...]`;
unlisted files are shared (`modules-packages.md:254`; used in
`lib/Std.Platform/buk.toml:17-21`). Works (ledger `lang.multi-file-packages`
implemented; blocker: "Linux-target member selection has loader-level evidence
only", `status/language-capabilities.json:50`).

**Lock file.** `buk.lock` is deterministic JSON, schema `buk.lock.v3`, recording
target, profile, toolchain identity (`dotnet-10.0.303|llvm-20.1.2|linker:<sha>`),
each package's manifest hash, source hash, per-file hashes, identity and
dependency identities (`dogfood/bsum/buk.lock:1-40`; 14,010 bytes for a
five-module program with three Std deps). `bukc build` refreshes it;
`--locked` rejects missing (PRJ023) or stale (PRJ024) locks
(`modules-packages.md:341-347`).

**Workspaces/monorepo.** `workspace.members` is designed
(`modules-packages.md:162-163`, `:258`) and not parsed (`Project.fs:741-743`).
The repository itself is a set of 20 sibling path-dependency packages under
`lib/` plus the harness (`tools/buk.ps1`).

| Feature | State | Evidence |
| --- | --- | --- |
| file = module, declared names, intra-package cycles | works | `lang.multi-file-packages` implemented, 22 evidence IDs (`status/language-capabilities.json:50`) |
| private/internal/export visibility, per-module namespaces | works | same row: `MODULES001.internal-rejected-from-dependent`, `MODULESNAMESPACE001.*` |
| target-specific source lists | works (Windows); partial (Linux loader-only) | same row blockers |
| path dependencies + exact version assertion | works | `Project.fs:751-790` |
| `buk.lock`, `--locked` | works | `modules-packages.md:341-347`, bsum lock |
| `import X as Y` for dependency modules | unknown (no run evidence; same-package alias rejected) | corpus grep |
| `import Std.Files;` module binding | planned | `MODULE-ALIAS-001` proposed |
| workspace, features, meta.inputs, package.files, artifact deps | designed | parser rejects (`Project.fs:741`) |
| registry / version solving | unknown: no owner document designs one (exact assertions only; "No online registry… is required", `compiler/projection-interface.md:571-572`) | — |
| `build.buk` build scripts | designed (`modules-packages.md:238-241`) | — |

### Interpretation

- The module model is clean and agent-friendly: one file, one declared module,
  explicit named imports, no wildcard, no re-exports (`std/package-architecture.md:29-31`).
  Explicit, greppable, and an agent can resolve any name from the file alone
  plus one import line. Worth keeping almost unchanged.
- Decoupling module names from paths means a tool (or agent) cannot find a
  module's file from its name without a project index. Zaken should
  probably make the path canonical (module name = path under root), which keeps
  the explicitness and removes a lookup table.
- The package story is the weak part: every Std package is a separate
  manifest and a relative path dependency, so a hello-world with Option and
  console output lists several `../../lib/Std.*` paths. A real toolchain needs
  an implicit, versioned `std` dependency, a workspace file, and some
  dependency source beyond relative paths.
- The manifest parser is a regex line reader inside a 2,344-line file that also
  owns targets, snapshots and lock serialization. Zaken should use a real TOML
  (or simpler) parser with a schema, and keep loading, resolution and lock
  writing apart.

---

## 2. `.bki` package interfaces

### Facts

**Shape.** "One logical Buk Package Interface bundle required to compile a
dependent package without dependency source", made of independently
content-addressed logical sections: manifest/index, modules, declarations,
conformances, `relations/<hash>`, `generics/<GenericCapsuleHash>`,
`compiletime/<hash>` (reserved), `targets/<triple>/<hash>`, `native/<hash>`,
`tooling/<hash>` (`compiler/projection-interface.md:6-22`). Ordinary binding
and LSP load only the declaration/conformance index and referenced chunks,
never generic bodies eagerly (`:26-29`).

**What is projected** (`projection-interface.md:38-44`): identity,
visibility, signatures, interfaces/conformances/constraints and resolved member
fulfillment, typed metadata, logical native requirements, failure, effects,
allocation, backing, finite public relation summaries, callable access
summaries, fallible-Take disposition, StorageReclaim/MustDrop/cleanup,
execution class (Direct/Selectable/Suspending, `:45-47`), crossing, safety,
representation, public ABI facts and generic templates.

- Borrow facts at boundaries: ten relation atoms (Owned, SharedBorrow,
  ExclusiveBorrow, BackedBy, InvalidatedBy, RetainedUntil, GenerationBound,
  NoSuspendWhileLive, CrossingRequirement, Disjoint) over canonical finite
  places (`:263-278`), plus a separate `AccessSummary` of
  Look/Change/Take/Invalidate/Retain place sets (`:311-325`). Local loan,
  region and CFG IDs are forbidden (`:306-309`).
- Callable types carry an eight-flag contract (unsafe, scoped, escaping,
  must_drop, noalloc, nonblocking, no_panic, no_trap) in their structural key
  (`:228-238`).
- **Capsules** (generic bodies): verified SemanticGeneric MIR plus parameters,
  constraints, private helper/type/conformance closure, relation/access inputs,
  contracts, cohort, content hash and verifier receipt (`:426-432`). Shared by
  owner reference, never copied; a bundle carries only its own generics' capsules
  (BKI243/BKI244) (`:97-122`). A consumer "loads its whole dependency closure"
  (`:113`) and re-verifies admitted capsule bodies against their bounds
  (`:194-197`, BKI250/BKI253).
- A `conformance-index` keyed by head type supports on-demand admission of
  dependency conformances by member names the consumer writes (decision MR5/MR6)
  (`:84-96`, `:131-150`).
- Identity keys are positional strings `<package>/<module>/<kind>/<name>`,
  ≤240 characters; closure/defer thunks keyed by depth-first index (`:152-171`).
- Excluded: private bodies, spans, comments, timestamps, paths, local proofs
  (`:407-411`).

**Identities and early cutoff.** `PublicContractHash` hashes canonical public
semantics; a contract-preserving body edit leaves it unchanged
(`projection-interface.md:416-424`; `compiler/incremental-compilation.md:25-26`).
Separate identities: BodyImplementationIdentity, CodegenIdentity, executable
companion identity (`incremental-compilation.md:42-61`). ToolingHash changes
never alter PublicContractHash (`projection-interface.md:444-446`).

**Versioning.** Independent versions for language, container, type encoding,
relation summary, generic IR, compile-time IR, tooling, target overlay, native
closure (`projection-interface.md:581-584`). Cohort steps happen with format
changes: callable flags moved the cohort to `projection-20`; Sprint 3-5 borrow
work to `projection-21` and `relation-3`; "A `.bki` of an earlier cohort is
refused at admission and rebuilt from source" (`:238-246`). "does not promise
arbitrary compiler-version portability" (`:583-584`).

**Trust.** Every companion is hostile bytes, with bounded decoding
(`projection-interface.md:448-457`). Pipeline: `ParsedBundle` → RSA-SHA256
signature over the canonical manifest → `AuthenticatedBundle` → structural and
semantic verification → `VerifiedBundle` (`:476-485`). "The matching private key
is process-local compiler authority… A new compiler process therefore cannot
trust arbitrary filesystem bundles from an unrelated process without an
admitted authority or local source reverification" (`:479-485`). Cross-process
reuse goes through the persistent cache, whose per-user HMAC authenticates
entries; a hit is re-signed with the process's ephemeral signer (`:530-536`).
"The cache authenticates reuse by the same user on the same machine only. It is
not a security boundary against same-user code" (`:537-539`). Persistent
public-key pins for distribution are "the ratified distribution target"
(`:561-572`); acceptance requires a fresh process with source deleted (`:574-579`).
`compiler/trusted-base.md:43` restates: imported `.bki` is always fully
verified, in every mode (VC1); producer-trusted conclusions of native-only
bodies (`Disjoint`) are not detectable by the consumer (FN7).

**Uses.**
- source-free compilation: works for the in-tree scope. Ledger
  `lang.projection-core` is `implemented` with ~50 evidence IDs including
  `PC001.source-free-compilation`, `PC001.hostile-decode`,
  `PC001.semantic-api-diff`, `S05.numeric-source-deleted-windows`
  (`status/language-capabilities.json:24`). Blocker: "strict stdlib-core S3 and
  origin publication remain pending" for BKI-CONTRACT-001.
- early cutoff: works (see §4).
- API diff: `bukc explain api <before.toml> <after.toml> [--json]`
  (`src/Buk.Compiler/CommandLine.fs:236`), `ProjectionApiDiff.fs` (190 lines).
  The diff is defined over ownership, failure, relations, AccessSummary,
  execution, allocation, cleanup, crossing, layout and FFI
  (`projection-interface.md:603-613`).
- distribution: `bukc package` exists (`CommandLine.fs:191`), but source-free
  library products are "a ratified artifact contract; implementation and
  fresh-process evidence remain incomplete" (`modules-packages.md:357-363`).
  DIST-001 (source-free distribution) is parked (`CONTEXT.md:146`).
- editor/hover: designed (`projection-interface.md:674-689`; `compiler/editor-services.md:3`).

**Size.** The projection owner doc is 717 lines (`compiler/projection-interface.md`);
the implementation is ~21.7K lines in Projection plus ~4.6K in Imports plus
~6.4K in source-free/store/cache code — roughly 32K lines, about 12% of the
compiler. Verification alone: `ProjectionIndexVerify.fs` 3,657,
`ProjectionGenericVerify.fs` 1,805, `ProjectionConformanceVerify.fs` 1,348;
encoding `ProjectionEncoding.fs` 3,374. 124 distinct BKI codes.

| Feature | State |
| --- | --- |
| Lazy sectioned bundle, content-addressed sections | works (`PC001.stable-section-identities`, `PC001.lazy-companion-loading`) |
| Signatures, effects, failure, execution, ownership, borrow relation summaries | works (`lang.projection-core`, `ERGO002.normalized-relation-round-trip`) |
| Generic capsules (verified MIR), re-verified at import | works in-tree (`PC001.generic-private-closure`, `S11.collect-source-free-windows`) |
| Hostile-input decoding and verification | works (`PC001.hostile-decode`, `PC001.hostile-native-array`) |
| PublicContractHash early cutoff | works (§4) |
| API diff | works (`PC001.semantic-api-diff`) |
| Cross-process / cross-machine trust (public-key pins) | designed |
| Distributable source-free library artifacts | partial (`bukc package` exists; evidence incomplete); DIST-001 parked |
| Compile-time executable companions | designed (reserved, `projection-interface.md:18`) |
| Editor/LSP consumption | designed |

### Interpretation

- The core idea is right and is Buk's most reusable asset: a machine-checked,
  content-addressed, lazily loaded public contract that carries everything a
  separate compiler needs (types, effects, failure, ownership, borrow summaries,
  execution class), with a stable public-contract hash separate from body
  identity. That gives early cutoff, API diff and source-free consumption from
  one artifact.
- Its cost is high: about 32K lines, 124 BKI codes, and a cohort change (and
  full rebuild) for each format change. Most of the complexity comes from what
  Buk projects, not from the container: ten relation atoms plus access summaries,
  eight callable flags, async task-byte summaries, generative domains, Meta
  companions. A simpler language projects fewer facts, so its `.bki` is
  smaller.
- The trust layering (ephemeral RSA per process, re-sealed by a per-user HMAC
  cache, distribution pins not built) gives assurance against same-user
  tampering that the docs themselves call "not a security boundary"
  (`projection-interface.md:537-539`). For Zaken: content hashes for integrity,
  full re-verification of imported facts (VC1), and a single optional signature
  for distributed artifacts. Drop the per-process signer.
- Generic capsules that ship verified MIR and are re-verified by the consumer
  are expensive (re-verification shows up in perf records, §4). A simpler design
  ships generic bodies as typed HIR/AST plus their checked contract, and
  instantiates them in the consumer. That is what most fast-building
  languages do, and the borrow facts that need re-verification would be fewer.
- Keep: the separate identities (public contract vs body vs codegen vs tooling),
  lazy sections, hostile-input decoding, API diff from the same artifact, and
  "one projection owner feeds codegen symbols too"
  (`projection-interface.md:68-71`).

---

## 3. Authority and grants

### Facts

**What it protects.** Three kinds of requests need a "resolved-authority grant":
raw FFI (`unsafe.raw_ffi = "audited"` + exact `raw_ffi_modules`), trusted
primitives (`@trusted(...)`), and canonical semantics (packages that own
compiler-authenticated identities such as Std.Kernel's Option)
(`src/Buk.Compiler/FfiBindgen.fs:8-15`, `:163-170`;
`language/modules-packages.md:483-507`). "Source and package manifests cannot
self-grant RawFfi" (`modules-packages.md:495`). Raw FFI is denied by default
even inside unsafe blocks (`std/package-architecture.md:129-136`).

**What a grant binds.** Normalized root/package locations, every dependency
edge, every manifest, ordered native facts and content, target, toolchain and
compiler build; each requesting package's full source and its dependency
closure's source; non-requesting sources excluded, "so ordinary application
edits retain the grant" (`modules-packages.md:497-507`). Decision F3 (exclude
non-requesting sources) was proposed 2026-09-24 and ratified 2026-09-25
(`development/decision-log.md:741`); CONTEXT.md says an application that
declares a builtin protocol name still counts as a requester (GRANT-SCOPE-001
open cells). The bsum friction row (#20, `dogfood/bsum/PAIN-POINTS.md:42`) is
the historical form of this problem and still says "proposed".

**How grants are stored and signed.** A grant file at
`<manifest dir>/.buk/resolved-authority.<triple>.grant.json`
(`FfiBindgen.fs:157-162`). On Windows the payload is protected with current-user
DPAPI (`dpapi:` prefix); on other hosts with HMAC-SHA256 over a key injected
through the request environment (`FfiBindgen.fs:84-101`); verification fails
closed (`:103-127`). `UserDataProtection.fs:1-10` is the single DPAPI owner, also
used for the library-cache key.

**Workflow.** `bukc authority grant [--target <triple>] <buk.toml> <package>...`
(`CommandLine.fs:200`). The harness command `grants` issues Std grants and
prepares `lib/` (`modules-packages.md:352-355`); measured at 88.2 s on the GT5
machine (`roadmap/assessments/perf-parallel-001/gate.md:97`). Without a grant,
errors used to appear "inside Std"; now PRJ032 replaces the cascade with the
grant command (`FfiBindgen.fs:11-12`, `:914-916`;
`.claude/skills/buk-debug/SKILL.md` §1). Tests grant automatically
(`CONTEXT.md:251-252`).

**Designed extension.** "Explicit platform authority" (authenticated entry
roots, least-authority values) is `designed-implement-later`
(`status/language-capabilities.json:42`; `language/effects-capabilities.md:144-162`).
"capability alone is not a sandbox for untrusted native code"
(`effects-capabilities.md:164`).

| Feature | State |
| --- | --- |
| Raw FFI deny-by-default, module-exact audited requests | works (`MODULES001.rawffi-per-importing-module-windows`, `MODULES002.sibling-extern-rawffi-authority-windows`) |
| Grant files, DPAPI/HMAC signing, PRJ032 | works |
| F3: application edits keep the grant | works with named open cells (GRANT-SCOPE-001) |
| Explicit platform authority values | designed |

### Interpretation

- The goal is good: a package should not be able to call raw FFI, or claim to
  be `Option`, just by saying so in its manifest. The mechanism is a poor fit:
  a per-user, per-machine signature over a whole resolved graph, which protects
  against an attacker who can already write files as the same user. It adds a
  manual step (or harness step) to every new graph, a Windows-only crypto
  dependency, and a class of "errors inside Std" that needed a dedicated
  diagnostic.
- For Zaken: make canonical identities a compiler-known property of the
  toolchain's own std (no grant needed: the std ships with the compiler); and
  make FFI permission a declarative manifest fact visible in review and
  surfaced by a `deps audit`/lock diff, as Cargo/Go treat `unsafe`/cgo, instead
  of a signed local grant. If supply-chain policy is wanted, enforce it at
  dependency-add time (lockfile + policy file), not on every build.

---

## 4. Build pipeline and caching

### Facts

**Pipeline owners.** `bukc build` compiles the package graph through
parse → bind → HIR lower/verify → MIR (verified once at SemanticGeneric in
Production; Paranoid and Shadow modes for tests/S3) → LLVM per partition → link
(`CONTEXT.md:29-31`; `compiler/incremental-compilation.md:18-24`,
`:718-760`).

**Mechanisms.**
- *Persistent per-user library cache* (COMPILER-CACHE-001): HMAC-authenticated
  entries, 2 GiB default cap, `BUK_CACHE_DIR`, `BUK_CACHE_KEY_DIR`
  (`CommandLine.fs:244-247`; `projection-interface.md:530-539`).
  `LibraryArtifactStore` holds library `.bki`, physical receipts and
  completed-link receipts, with an append-only authenticated index
  (`src/Buk.Compiler/LibraryArtifactStore.fs:1-15`).
- *Prepared Std*: `bukc prepare <buk.toml>...` publishes library packages into
  the store; later builds whose keys match (profile, toolchain, grant scopes,
  closure images) are served from it (`modules-packages.md:349-355`). Measured:
  first bsum build with prepared Std 4.05 s vs 10.22 s from an empty store
  (`roadmap/assessments/perf-products-001/README.md:61`).
- *Early cutoff* (ECUT1): keys bind the closure's interface vectors; "a private
  Kernel edit recompiles exactly Kernel"; Kernel edit → bsum 9.34 → 5.72 s
  (`perf-products-001/README.md:60`).
- *Completed-link receipt* (XR1): an unchanged build skips verification, linker
  and payload copies (`perf-products-001/README.md:64`).
- *Compile host* `bukc host` + NativeAOT client `bukc`: one long-lived process
  per user and compiler image, named pipe, byte-exact passthrough, one-shot
  fallback (`incremental-compilation.md:575-637`; `perf-products-001/README.md:67-68`).
  It "runs one request at a time in arrival order; requests for other
  workspaces queue" (`incremental-compilation.md:635-637`); exits after 600 s
  idle or above a 4 GiB heap ceiling (`:639-644`).
- *Parallelism and partitions* (PERF-PARALLEL-001): one worker budget, parallel
  body binding, MIR by component/function, native objects per stable partition
  with a partition object cache; results identical for every job count (JOBS1)
  (`incremental-compilation.md:718-751`). Still conservative: HIR package-wide,
  body validity binds the whole declaration layer, host heap grows across edits
  (`:753-760`).

**What invalidates what.** PublicContractHash controls dependent
binding/projection fan-out; body edits change BodyImplementationIdentity and
invalidate only codegen units that recorded that body; CodegenIdentity covers
concrete MIR, imported bodies, target, ABI, profile, LLVM/toolchain
(`incremental-compilation.md:26-61`). A one-body edit re-emits one partition
(`gate.md:143`). Cohort changes invalidate all `.bki` (`projection-interface.md:244-246`).

**Measured (GT5, 2026-10-14, Ryzen 7 9800X3D 8C/16T, jobs 16)**
(`roadmap/assessments/perf-parallel-001/gate.md:53-54`, `:121-143`):

| Scenario | Measured | Target | Verdict |
| --- | ---: | ---: | --- |
| CLI bsum unchanged | 0.891 s | — | informative |
| Host bsum unchanged | 177.7 ms | ≤ 30 ms | missed (Sprint 2 had 58.7 ms, `perf-products-001/README.md:35`) |
| CLI bsum private edit | 3.10 s | — | informative |
| Host bsum private edit | 0.494 s | ≤ 0.3 s | missed |
| CLI bsum first build, prepared Std | 2.85 s | — | informative |
| Host Kernel edit → bsum | 0.824 s | — | informative |
| CLI 50k-line private edit | 19.6 s | — | informative |
| Host 50k private edit | 10.66 s | ≤ 1 s | missed |
| CLI 50k cold (Std prepared) | 23.55 s | ≤ 8 s | missed |
| 50k edit managed allocation | 22.5 GB | end state ≤ 10 GB | informative |
| 50k cold phases (jobs 8): front end / MIR / LLVM | 3.29 / 9.63 / 5.13 s | ≤ 1.5 / 3.0 / 2.0 s | missed |
| mirWork (strict numeric policy) | 5,344,379 | exact | met |
| one-body edit re-emits partitions | 1 | ≤ 2 | met |
| S3 (full validation) | 23.98 min | ≤ 16 min | missed |
| host heap growth over 50 cycles | +27.1% | ≤ 5% | missed |

Parallel share: CLI 50k cold 37.4%, private edit 11.7%; via host −4% (no gain)
(`gate.md:145-150`). Baseline before the programme: CLI 50k cold 56.2 s, edit
67.4 s, bsum private edit 3.78 s (`gate.md:125-133`). Before the cache, a bsum
build took ~17 s, "Std was recompiled every time" (`dogfood/bsum/PAIN-POINTS.md:43`).

### Interpretation

- Five sprints of work gave a 2–3x improvement, but the end-state targets were
  missed by 2–10x, and the remaining time is mostly MIR (9.6 s of a 23.5 s cold
  50k build). That is the cost of Buk's semantics: inferred borrow relations,
  verification at each phase, capsule re-verification. It is not missing
  caching. For a "very fast builds" language the lesson is upstream: fewer
  whole-function inference passes, one verifier, and instantiation cheap enough
  that no capsule re-verification is needed.
- Good ideas to keep: separate contract and body identities (early cutoff),
  per-partition object cache, completed-link no-op, deterministic results
  independent of job count, a prepared/precompiled std shipped with the
  toolchain.
- The compile host is a workaround for .NET JIT/start-up and in-process
  memoization. It is single-request, needs heap-ceiling restarts, and its heap
  grows. A compiler in a natively compiled language with a content-addressed
  on-disk cache gets most of the benefit with less machinery. A daemon then only
  needs to serve the LSP.
- Std preparation is tied to authority grants (`grants` = prepare + grant,
  88 s). Shipping a prebuilt std with the toolchain removes both.

---

## 5. Standard library

### Facts

**Layering today** (`std/package-architecture.md:11-21`): Kernel → Sys ABI base
(`Std.Sys.Win32`, `Std.Sys.Posix`) → Sys concerns → Memory tier (Memory, Json) →
Platform tier (Platform, IO, IO.Buffered, Sync, Thread) → Runtime → Testing.
No re-exports; "every public name has exactly one owning module" (`:29-31`).
Physical names `Buk.Std.*`, public module paths `Std.*` (`:33-34`). Kernel never
allocates and has no host capability (`:52-55`). The ABI-base packages do not
exist yet; each Sys package declares and exports its own externs
(`package-architecture.md:171`; plan: "94 `extern`s are exported from nine of
the ten Sys packages… GetLastError is declared six times",
`stdlib-rewrite-plan.md:76-81`).

**The compiler/Std boundary.** SB1–SB15 (`development/decision-log.md:718-732`),
in short:
- SB1: builtin types are declared in Std; the compiler supplies only the
  representation (`@builtin_representation`).
- SB2: Kernel never allocates; `Collect[C]` needs `C: FromIterator`.
- SB3/SB4: tiered acyclic graph; shared code first, with target parity part
  of the contract.
- SB5: scalar conformances are generated (`tools/generate-scalars.ps1`).
- SB6: "No lying API": no placeholders, opaque guards, honest ledgers.
- SB7: each language change migrates `lib/`, `dogfood/` and `tests/`.
- SB8: adoption lists instead of TODO comments.
- SB9: mechanical Std lint.
- SB10: a language feature lands before the Std slice it reshapes.
- SB11: three de-shimming phases.
- SB12: the Allocator becomes a Kernel protocol.
- SB13: a truthful primitive ledger (permanent substrate vs bootstrap-temporary).
- SB14: the Memory module layout.
- SB15: thin generic shells over non-generic cores, and a capsule-size
  capacity rule.

**How much of "Std" is compiler code today.** "List, OwnedArray, Box, SmallList,
Shared, Weak, the views, Range, the System allocator, hashing and the leak check
live in the binder, MIR and LLVM IR. Their methods are resolved by spelling in
about 2,500 lines of binder tables… About 45 of 69 `MirUnaryOperator` cases,
about 16 of 44 `MirBinaryOperator` cases and six storage terminators exist only
for them. RAWSTORAGE-001 measured 11–19 files touched per intrinsic"
(`stdlib-rewrite-plan.md:56-64`). Current counts: 72 unary / 45 binary MIR
operator cases (`src/Buk.Mir/MirModel.fs:32`, `:111`). The primitive inventory
lists 112 identities in 11 families, all "irreducible" except the eight trusted
runtime bridges (`status/compiler-primitives.json:350`). The inventory does not list
the container intrinsics as primitives; the plan counts them as compiler code to
delete.

**Std quality today** (`stdlib-rewrite-plan.md:66-87`): StringMap is a linear
scan; text and bytes copy byte by byte ("nothing emits memcpy"); three UTF-8
decoders; Hash has no conformances; JSON is a toy; Testing is 19 lines; the
Windows Mutex makes a kernel syscall per lock; "Runtime is a polling
simulation". The owner considers today's `lib/` disposable (CONTEXT.md, Lanes S).

**Capability states** (`status/stdlib-capabilities.json`, 27 rows):

| Area | Ledger row → state | Class |
| --- | --- | --- |
| Kernel vocabulary (Option/Result/Iterator/protocols) | `std.kernel` validated | works |
| Package graph, files, process, console, paths, FFI basics | `std.foundation` validated; `std.ffi-foundation` validated | works (Windows; Linux partial) |
| Memory (List/Box/views, compiler-owned) | `std.memory` implemented; "Arena… does not exist" | partial |
| Text output / formatting / interpolation | `std.text-output` implemented | works (Windows) |
| Standard input | `std.standard-input` implemented | works (Windows) |
| Disjoint mutable access, range literals | validated | works |
| Async runtime | `std.async-core` implementation-active ("BlockingExecutor is not production-real", "Untested exports") | partial |
| Threads/sync/channels | `std.advanced-concurrency` implementation-active ("Channel is not on its frozen public surface") | partial |
| Number parsing | `std.parse` designed-implement-later | designed (PARSE-001) |
| Hashing protocol, hashers | `std.hash` designed-implement-later | designed |
| HashMap/HashSet/OrderedMap/Deque etc. | `std.queues` designed; HashMap in STD-COLLECTIONS-001 | designed/planned |
| Unicode text (UTF-8 validation, graphemes) | `std.unicode-text` designed | designed |
| JSON | `std.json` designed ("only an owned Document over bytes…") | designed (toy exists) |
| Testing | `std.testing` designed ("only Expect(bool) and ExpectEqual(i32, i32) with no discovery or runner") | designed |
| Byte cursors, cells, pool/handles | designed | designed |
| Temporal/globalization, SIMD, parallel | designed-implement-later | designed |
| Networking | none in ledger; STD-PLATFORM-002 includes "networking" (`stdlib-rewrite-plan.md:519`) | planned |

**The Std rewrite plan.** Cemented and owner-ratified (SR1–SR39), not started;
it cannot start before BORROW-CLOSEOUT-002 lands (`stdlib-rewrite-plan.md:3-17`,
`:21-25`). Eight sprints: Kernel core → owned storage in Buk (Allocator protocol,
RawStorage, Arena, List/Box/Shared in Buk) → OS substrate and native concurrency
→ text and number text → hashing and collections → platform and IO (including
networking) → data (serialization, JSON, time, random, testing breadth) →
integration and audit (`:509-520`). It is preceded by about 44 readiness
slices "run as about 16 bundled landings" (`:887-890`) and touches about 700
corpus files (`:895-897`). End state (`:152-206`): Std.Kernel (views,
atomics, cells, protocols, iterators, byte/text algorithms, hashing core),
Std.IO in the Kernel tier, Std.Sys core plus Sys.Host over one ABI base,
Time/Random below Memory, Std.Unicode, Std.Serialization; module paths one
level under `Std` named by concept (`Std.Collections`, `Std.Text`, `Std.Files`,
…) independent of package names (SR37). Stays in the compiler: scalars, `[T; N]`,
views' representations and trusted cores, raw pointers, atomics, bulk memory
primitives, Allocator capability and StorageReclaim, `for` expansion, process
entry, closures, suspension, the test runner's containment (`:208-240`). Leaves
the compiler: binder spelling tables, every container/Range/hashing intrinsic,
the System provider IR, container cleanup synthesis (`:242-252`).

**Performance bar** (`stdlib-rewrite-plan.md:731-757`), with a named algorithm
for each component: pdqsort and driftsort-style stable sort, SWAR byte search
and Two-Way, Ryu/Eisel–Lemire float text, foldhash, SwissTable HashMap, B-tree
OrderedMap, three-state futex mutex, Arc-style Shared, Neri–Schneider dates, a
validating pull JSON parser, xoshiro256**, each with a Rust/C baseline.

**Charter laws** (`std/charter.md:6-23`): one canonical name per operation;
`fails E` for procedure failure and Result for data; Option for absence;
explicit `in:` allocator; no global allocator; no Try twins; views as the
algorithm substrate; `@cleanup` resources; no hidden heap/runtime/blocking;
every public symbol documented with a compiling example; projected API grammar
linted. Canonical verbs: Create, Clone, ToOwned, Parse, From, As*, To*, Get,
GetChecked, Find, Add, Set, Remove, Reserve, … (`:25-28`).

### Interpretation

- What Std has is a small, mostly Windows-validated substrate. A
  programmer-facing library (collections, hashing, parsing, Unicode, JSON,
  testing, networking, a production async runtime) is designed but not built.
  For Zaken, Buk's Std is a design source, not code to port.
- The rewrite plan is the most valuable Std artifact. The ideas worth
  carrying into Zaken:
  1. The compiler owns only irreducible machine concepts; every container is
     ordinary library code over a small raw-storage/allocator substrate (SB1,
     SB11, SB13). Buk's main problem is the reverse: containers are resolved
     by spelling in the binder, with 11–19 files touched per intrinsic.
  2. Kernel never allocates; allocation is explicit and passed (SB2, charter
     4-5).
  3. Strict tiering and no re-exports, with one owner per public name, checked
     mechanically (SB3, SB9).
  4. Shared code first, target files minimal, behaviour parity as part of the
     contract (SB4).
  5. A named algorithm with a Rust/C baseline for each hot path
     (plan §10).
  6. Thin generic shells over non-generic cores (SB15). This matters a lot
     for build speed and code size.
  7. Generated code for repetitive scalar families (SB5).
  8. Each language change migrates the library itself (SB7).
- Ideas to simplify: the explicit `in storage: Allocator` parameter on every
  allocating API is principled but verbose. Zaken could keep explicit
  allocators while letting a scoped default be the paved path. The 39 SR
  decisions, 44 readiness slices and eight sprints show how much compiler work
  Std depends on in Buk. A simpler language should let Std be written in
  ordinary code from day one.
- Packages vs modules: SR37 (`stdlib-rewrite-plan.md:186-188`) separates
  user-facing module paths from physical packages. For Zaken this is a reason
  to make std one versioned unit that ships with the toolchain, with internal
  layering enforced by lint rather than by 20 manifests.

---

## 6. Diagnostics and agent tooling

### Facts

**Diagnostic model.** "Every source diagnostic contains stable ID,
severity/category, stage owner, primary span, concise message, related
spans/notes, safe fix-its, structured facts…" (`compiler/diagnostics.md:6-8`).
One diagnostic per root cause; cascades suppressed (`:10-11`). Internal IDs
never appear in messages; related spans carry role labels (`:37-43`).

**Rendering.**
- Human: `file:line:column: ID [stage] message` + source excerpt + `note:`
  lines with file:line:col (`src/Buk.Semantics/Diagnostics.fs:164-182`). Related
  spans without a location fall back to "offset start+length" (`:173`), and
  diagnostics without a file fall back to plain `render` (`:182`). The Sept-24
  "byte offsets" complaint is fixed for located diagnostics.
- JSON: `--diagnostics json` on every command writes one
  `buk.cli-diagnostics.v1` object to stderr with `id, severity, category,
  stage, path, line, column, endLine, endColumn, start, length, message,
  related[], notes[], fixes[{id, applicability, start, length, replacement,
  message}]`, plus `failure` kinds diagnostics/infrastructure/internal/
  cancelled/capacity/usage (`src/Buk.Compiler/Program.fs:72-196`;
  `CommandLine.fs:240-242`). Exit codes: 0 success, 1 source diagnostics,
  2 infrastructure, 3 cancelled, 4 capacity, 5 ICE, 64 usage
  (`CommandLine.fs:242-243`; `Program.fs:61-68`).
- Codes: ≈850 distinct code literals (§0). 30 have a curated `bukc explain
  <code>` entry with an example and a fix that the tests compile
  (`DiagnosticExplanations.fs:1-29`).

**Semantic inspection commands** (`CommandLine.fs:175-209`, usage `:217-239`):
`emit hir|mir|llvm|c-header`, `explain <ownership|failure|storage|borrow|
execution|api> [--json]`, `explain api before after`, `explain ffi|concurrency`,
`facts <check|allocation|borrow|iterator|ownership|failure|concurrency|test>`,
`unsafe-map [--json]`, `concurrency-map`, `measure native|session`,
`numeric-policy`. Restriction: "semantic documents, explanations and source
repairs require a single-module package (SVC017)"
(`status/language-capabilities.json:50`; `src/Buk.Compiler/SemanticOperations.fs:93`).

**Missing user commands.** The command table has no `run`, `test`, `check`,
`fmt`/`format`, `fix`, `new`/`init`, `doc` or `lsp` (`CommandLine.fs:175-209`).
AI.md's repair loop says `buk check` → structured facts → canonical fix → test
(`AI.md:280-286`), and source-ergonomics designs `buk check --json`
(`language/source-ergonomics.md:578`), but those commands do not exist.
Canonical fixes exist as data (`CanonicalFixes.fs`, 722 lines; JSON `fixes[]`)
but there is no applier command; SB7 says "until the `bukc fix` command exists,
the slice applies the fixes that `bukc facts` reports"
(`development/decision-log.md:725`).

**Formatter.** FORMAT-001 is queued on an unmerged ~4K-line branch,
depending on the Std rewrite entry gates (`roadmap/slices/FORMAT-001.md:1-20`).
bsum is hand-formatted (`dogfood/bsum/PAIN-POINTS.md:44`). State: planned.

**LSP.** "Accepted future tooling contract… Design acceptance does not claim a
running LSP" (`compiler/editor-services.md:3`); CLion first
(`:11`). State: designed.

**Test runner.** No Buk-level runner: Std.Testing is `Expect(bool)` and
`ExpectEqual(i32, i32)` (`lib/Std.Testing/src/testing.buk:5`, `:13`);
TEST-001 (`@test`, `bukc test`) is queued behind a design gate
(`roadmap/slices/TEST-001.md:1-25`). Testing is done by the F# xUnit suite and
5,944 file-based corpus cases with header directives (`// corpus: run|fail|check`,
`// deps:`, `// expect-exit:`, `// expect-stdout:`, `// expect-error: SEM117 @ 12:9`)
run in 16 parallel shards (`tests/corpus/README.md:1-40`). Full suite ≈13–16
min (`tests/corpus/README.md:7-9` for sharding); S3 measured 23.98 min (`gate.md:138`).

**Harness.** `pwsh ./tools/buk.ps1` (4,503 lines) is the only entry point:
`context`, `slice-start`, `build`, `test -Affected`, `check`, `identity`,
`grants`, `validate -Profile … -ReviewReport …`, `land -Rebase -Receipt …`
(`CONTEXT.md:149-165`). Its outputs are JSON receipts binding
candidate identity, results and review hashes (`CONTEXT.md:275`
"Receipt"); test-affinity rules in `development/test-affinity.json`.

**Agent guidance.** `AI.md` (309 lines) defines "Normal Buk" and escalation
levels 0–3 (`AI.md:247-275`) and tells agents not to use
"ratified-but-unimplemented" forms (`AI.md:14-15`). Skills: buk-slice (142
lines), buk-review (107), buk-corpus (60), buk-debug (59), buk-stdlib (33/61)
(`.claude/skills/*/SKILL.md`, `.agents/skills/buk-stdlib/SKILL.md`). buk-debug
maps code prefixes to phase owners and relies on `emit`/`explain`/`facts`
(`.claude/skills/buk-debug/SKILL.md` §2-3).

| Tool | State |
| --- | --- |
| Stable diagnostic IDs, spans, related labels, JSON schema v1, exit codes | works |
| Machine-applicable fixes in diagnostics | works (data); no applier command |
| `explain <code>` | partial (30 codes of ≈850) |
| `explain`/`facts` semantic reports | partial (single-module packages for documents/explanations/repairs) |
| API diff | works |
| HIR/MIR/LLVM dumps | works |
| Formatter | planned (FORMAT-001, unmerged branch) |
| LSP | designed |
| `bukc test`, `@test` | planned (TEST-001) |
| `buk check --json` | designed (`language/source-ergonomics.md:578`); absent from `CommandLine.fs:175-209` |
| `bukc run/new/fix/doc` | unknown: absent from the command table, no owner spec found in this audit |
| Corpus-golden tests | works (5,944 cases) |

### Interpretation — what an agent finds hard in Buk today

1. **No fast "check" loop.** There is no type-check-only command; the
   cheapest full signal is `bukc build`, about 0.5–3 s for bsum and 10–20 s for
   a 50k-line program (§4). An agent's inner loop is build-and-run.
2. **Discovering what is implemented.** The documents describe a much larger
   language than the compiler accepts (AI.md warns about this, `AI.md:14-15`;
   the manifest doc's own example uses rejected tables). An agent needs the
   capability ledgers to know what works. Zaken should document only what
   ships, with the design elsewhere.
3. **Std breadth.** There is no HashMap, number parsing, UTF-8 validation or
   line splitting (`PAIN-POINTS.md:12-19`), so agents write scanners by hand.
4. **Setup friction.** Relative-path Std dependencies, authority grants,
   lock rewriting ("don't run it inside tracked fixtures without restoring the
   lock", buk-debug §1), and a compile host that may serve a stale image.
5. **Diagnostic depth vs explanation breadth.** The JSON is good; 30 of ≈850
   codes have explanations, and the semantic explain/facts tools work on
   single-module packages only.
6. **Process weight.** Tiered reviews, S3 receipts, 16–24 min validation and a
   4.5K-line PowerShell harness. This is right for a compiler with soundness
   claims, but it is a heavy loop for small changes.
7. **No formatter.** Agent edits cause style churn; FORMAT-001 lists "agent
   edits without style churn" as what it unblocks (`FORMAT-001.md:8`).

---

## 7. Lessons for Zaken

### Keep

- **File = module, explicit named imports, no wildcards, no re-exports, one
  owner per public name** (`modules-packages.md:9-13`, `:88`;
  `package-architecture.md:29-31`). This is the best agent ergonomics in Buk.
- **Three-level visibility (private/internal/export) with no per-field
  visibility**, and `opaque`/`sealed` for construction control
  (`modules-packages.md:102-128`).
- **Intra-package cycles allowed, package DAG** (`:28-32`).
- **A projected interface artifact with separate public-contract, body,
  codegen and tooling identities**: early cutoff, API diff and source-free
  consumption from one artifact (`projection-interface.md:416-446`).
- **Lazy, content-addressed sections, hostile-input decoding and full
  verification of imported facts** (`:24-29`, `:448-457`; VC1 in
  `trusted-base.md:43`).
- **Deterministic lock file with content hashes** and a `--locked` mode
  (`modules-packages.md:332-347`).
- **Determinism as a build invariant**: identical outputs for every job count
  and between fresh and incremental builds (JOBS1,
  `incremental-compilation.md:720-724`); partition object cache;
  completed-link no-op.
- **Structured diagnostics with stable IDs, role-labelled related spans,
  machine-applicable fixes, a JSON schema and typed exit codes**
  (`Program.fs:72-196`), and the rule "one diagnostic per root cause"
  (`diagnostics.md:10-12`).
- **Explanations whose examples are compiled by tests**
  (`DiagnosticExplanations.fs:6-9`), and file-based corpus tests with header
  directives (`tests/corpus/README.md`).
- **Std doctrine**: compiler owns only machine primitives; Kernel never
  allocates; containers in library code; named algorithms with baselines; thin
  generic shells over non-generic cores; generated scalar families; library
  migrated by the language change (SB1–SB15; plan §10).
- **Capability ledgers** separating designed, implemented and evidenced
  states. Useful for agents if they are generated rather than hand-maintained.

### Simplify

- **`.bki` contents.** Project the facts a simpler type system has: types,
  signatures, effects/failure, ownership modes, a small fixed set of borrow
  summaries if borrowing stays. Fewer facts means fewer cohort bumps and fewer
  verification codes (Buk has 124).
- **Generics in interfaces.** Ship typed generic bodies plus checked contracts
  and instantiate in the consumer, instead of verified MIR capsules re-verified
  at import (`projection-interface.md:426-432`, `:194-205`).
- **Manifest.** A schema-validated manifest with `name, version, kind, entry,
  [dependencies], [targets.<triple>]`, implicit std, `[workspace]` from day
  one. Drop the designed-but-unparsed breadth (`modules-packages.md:247-330`)
  until each part has a user. Keep the native-dependency model as a later,
  separate design.
- **Module naming.** Derive module names from paths (or check that they
  match) so tools can find a module's file without an index.
- **Std packaging.** One std unit versioned with the toolchain and shipped
  prebuilt; internal tiers enforced by lint, not 20 manifests with relative
  paths.
- **Diagnostics.** Keep the model, but write an explanation for every code
  when it is created, not after the fact (30 of ≈850 is the Buk outcome).

### Replace

- **Authority grants → declarative policy.** Canonical identities belong to
  the toolchain-shipped std (no grant). FFI and unsafe permissions are manifest
  facts surfaced in lock diffs and an audit command. No per-user DPAPI/HMAC
  signature on builds (`FfiBindgen.fs:84-127`).
- **Three local trust roots → content hashes plus one optional distribution
  signature.** Buk has a per-process RSA signer, a per-user HMAC cache key and
  a DPAPI grant key, all against same-user tampering
  (`projection-interface.md:476-539`; `FfiBindgen.fs:84-101`).
- **Compile host as the main speed mechanism → a fast native compiler plus an
  on-disk content-addressed cache.** Keep a daemon only for the LSP. Buk's host
  is single-request with heap-ceiling restarts and +27% heap growth
  (`incremental-compilation.md:635-644`; `gate.md:139`).
- **PowerShell harness as the only entry point → the compiler CLI owns the
  user workflow** (`zk new/check/build/run/test/fmt/fix/doc/lsp`). Project
  governance (reviews, receipts) stays a separate tool.

### Drop

- **Grant-scoped cache keys and authority inside library cache identity**
  (`modules-packages.md:349-355`). With no grants, a cache key is a content key.
- **Ephemeral per-process projection signing** (`projection-interface.md:476-485`).
- **Module paths independent of physical packages and file paths** (SR37,
  `modules-packages.md:19-23`), unless a concrete need appears.
- **A designed surface far ahead of the implementation in user-facing docs.**
  Buk's manifest, LSP, Meta and distribution docs describe features that do not
  exist, so agents need ledgers to tell them apart.

### Build-speed design implications (interpretation from §4)

Buk's measured floor after five performance sprints is 23.5 s cold and 10.7 s
for a warm one-body edit on 50k lines, with MIR at about 40% of cold time (jobs-16 exclusive phase sum 9.50 s of 23.55 s wall, indicative per `gate.md:141`)
(`gate.md:131-142`). Caching did its job (early cutoff, one partition per
edit). What remains is per-function analysis and verification cost. A Zaken
target of sub-second edits on 50k lines requires:
- (a) type checking without whole-body inference across phases;
- (b) one verifier, not a verifier at each phase plus Paranoid/Shadow modes;
- (c) cheap generic instantiation;
- (d) a compiler that does not pay a managed-runtime start-up per command;
- (e) parallelism designed in from the start, since Buk retrofitted it for a
  37% gain on cold builds and none through the host (`gate.md:145-150`).
