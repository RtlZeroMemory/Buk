# GRANT-SCOPE-001: authority grants survive edits of non-requesting packages

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (trust contract, authority) |
| Depends on | none across lanes (follows COMPILER-CACHE-001 in lane C) |
| Unblocks | DIAG-003 (lane order only); FLAGSHIP-001 and every application's edit-build loop outside the test harness (bsum pain point 20) |
| Decisions | F3 (ratified by the owner, 2026-09-25), OC11 (owner ruling, 2026-09-25, amendment 10: the full dependency-closure rule, recomputed requests, full source identity in cache keys), OC12, OG1, MD2, LP1 |
| Profile | stdlib-core |
| Status | partly delivered: the F3 scope owner (Buk.Project AuthorityScope, strict resolved-authority grants and the FfiTests authority-scope matrix) landed with [COMPILE-SCALE-002](COMPILE-SCALE-002.md) on 5 October 2026; open: an end-to-end application edit over a real Std graph, the bsum dogfood row, an extern-without-request row, a grant copied from another target, and applications that declare builtin protocol names counting as requesters |

The owner ratified F3 on 25 September 2026 and required this spec to state
exactly which facts the grant still binds, with hostile tests. The design
below was settled by the wave-2 coordinator under the owner's delegation, and
the owner kept it the same day (OC11, amendment 10) with three explicit
requirements, which items 4 and 5 and the paragraphs after them implement:
- the full requesting-package dependency-closure rule: every package in the
  dependency closure of a requesting package is bound by its full content, not
  only the requesting package itself;
- requests are recomputed from the current manifests and source declarations
  at every validation, never read from the grant record or a cache;
- build cache keys keep full source identity: the grant's narrower scope never
  narrows what a compilation cache or the library memo keys on.

## Goal

Editing the source of an application that requests no authority itself no
longer invalidates the resolved-authority grant for its graph. The loop
edit → `bukc build` works without a new `bukc authority grant …`, and no edit
can gain authority that was not granted.

## Why now

Today the grant's root identity and every row's identity are the recursive
`authorityIdentity` in `src/Buk.Compiler/FfiBindgen.fs`. It hashes every
package's manifest, sources, native inputs and dependencies, target and
toolchain. Any edit of the application's own source therefore changes the
root identity, and the next build fails with `PRJ032 … existing grant … does
not cover the current graph` (bsum PAIN-POINTS #20). Outside the test harness,
which grants automatically, every edit costs a manual grant.

## Scope: what the grant binds

One owner, in `Buk.Project`, computes the **authority scope identity** of a
resolved graph. It is distinct from the snapshot/build identity that
compilation caches and the in-process memo still use (LP1), and the grant
binds it instead of the recursive `authorityIdentity`. After this slice only
caches bind the snapshot/build identity. The LP1 rationale that "authority
grants bind it" is superseded for grants by F3 and this spec, and
[LOCK-PORTABLE-001](LOCK-PORTABLE-001.md) carries the same note. The authority scope
identity covers exactly these facts:

1. **Build environment:** target triple, toolchain identity and compiler build
   identity, as today. If the compiler build identity is not already part of
   the toolchain identity, the slice adds it. The profile is treated as today:
   the optimization profile stays out, so one grant serves the baseline and the
   opt-in LLVM profiles. Any profile fact that today's identity does hash stays
   bound.
2. **Resolved package graph:** every package's name, version, source kind
   (path, registry, git, workspace) and normalized resolved location, and every
   dependency edge (from-package, alias, to-package). Nothing in item 2 is
   derived from source bytes. In particular, it does not include the
   host-independent lock identity of LP1 or the snapshot identity, because both
   hash sources. That is also why this slice does not depend on
   LOCK-PORTABLE-001.
3. **Every manifest:** the complete manifest bytes of every package in the
   graph, requesting or not. Authority requests (`unsafe.raw_ffi_modules`,
   `unsafe.reasons`, trusted and canonical requests) and dependency
   declarations live there.
4. **Requesting packages and their closure:** for every package that requests
   authority (raw FFI modules, trusted primitives or canonical Std semantics),
   all the content today's `authorityIdentity` hashes: manifest, Buk sources,
   native inputs and their order, runtime payloads and native resources. The
   same applies to every package in the dependency closure of a requesting
   package. This is the snapshot's content, not the snapshot/build identity
   value, so the optimization profile stays out, as item 1 says.
5. **Non-requesting packages outside every requesting closure:** their
   manifest (item 3), their position in the graph (item 2) and their native
   facts (native inputs and their order, runtime payloads, native resources,
   with their content identities, as today's `authorityIdentity` hashes them),
   but **not their Buk source bytes**. This is typically the application root,
   and also intermediate libraries above Std that request nothing. Native facts
   stay bound because they are not edited in the ordinary edit-build loop, and
   the manifest hash alone does not cover the file content behind them. The
   only fact F3 removes is Buk source.

Whether a package *requests* authority is computed from its current manifest
**and** its current source declarations (trusted declarations and canonical
semantics are declared in source; `authorityFacts` derives them today). The
grant record lists the requesting packages. At validation the compiler
recomputes the request set from the current graph: a package outside the
granted rows must still request nothing. A source edit that makes a
non-requesting package request authority therefore moves it into the
requesting class, which the grant does not cover, and the build fails with
PRJ032. Independently, the existing per-module authority checks (MD2) still
reject `extern`, `@trusted` or raw FFI in a module without a granted request.
Excluding source bytes from the identity never excludes a package from the
request check.

**The grant record names what it binds.** The record is signed as today (DPAPI
on Windows) and carries a new schema version (the old `buk.resolved-authority.v4`
records are rejected, not migrated). It records the authority scope identity,
the build environment facts of item 1, the requesting rows (as today), and for
each package whether it is bound by source (item 4) or by manifest, position
and native facts without Buk source (item 5). The PRJ032 explanation names the fact that changed.

## Out of scope

- Compilation cache keys and the in-process library memo. They keep the full
  snapshot/build identity (a source edit still recompiles the edited package).
  Where they include grant facts today (`compiler/incremental-compilation.md`),
  they include the new record's identity.
- Distribution trust (DIST-001) and projection signing.
- Changing which declarations need authority, or the per-module authority
  rules (MD2).
- `development/validation-policy.md` and the harness `grants` command. The
  printed PRJ032 command form is unchanged, so `grants` keeps working.

## Design notes and known code sites

- `src/Buk.Compiler/FfiBindgen.fs`: `ResolvedAuthorityGrant`, `grantPayload`,
  `authorityIdentity`, `requestedRow`, `grantResolvedAuthority`, `validGrant`.
  Move the identity computation to its single owner in `Buk.Project`, next to
  the snapshot and lock identities, and delete the recursive
  `authorityIdentity` rather than keeping it beside the new one.
- `src/Buk.Compiler/LibraryCompilationMemo.fs` and `NativeBuild.fs` read grant
  state and must use the same owner.
- The requesting closure is computed over the resolved graph once per
  validation from the parse-once `authorityFacts`, never by reparsing per
  query.

## Acceptance (hostile matrix)

Each case builds an application over a Std graph with a valid grant, applies
one change, and builds again without re-granting.

| Change | Expected |
| --- | --- |
| Edit the application's source (non-requesting root): body, new function, new module | Build succeeds with the same grant (the F3 point, PAIN-POINTS #20) |
| Edit a non-requesting intermediate library outside every requesting closure | Build succeeds with the same grant |
| A non-requesting package's native input, runtime payload or native resource file bytes change | PRJ032 |
| The application manifest adds an authority request (`raw_ffi_modules`, trusted or canonical) | PRJ032 |
| Any other manifest byte changes in any package (for example a dependency declaration or an `unsafe.reasons` value) | PRJ032 |
| The application source adds `extern`, a `@trusted` declaration, a canonical semantic or a raw FFI import without a manifest request | Rejected: PRJ032, or the per-module authority check. Never admitted. |
| Edit a requesting package's source (for example Std.Kernel or Std.Sys) | PRJ032 |
| Edit a non-requesting library inside a requesting package's dependency closure | PRJ032 |
| A dependency is added, removed or retargeted (alias to a different package or version, or a different source kind) | PRJ032 |
| Target, toolchain or compiler build identity changes, or a bound profile fact changes | PRJ032 |
| Optimization profile changes (baseline versus opt-in LLVM profile) | The build succeeds with the same grant, as today |
| The grant record is forged (bad signature), tampered (any field edited and re-serialized), reordered, duplicated or of the old schema | Rejected |
| A grant record copied from another root or target | Rejected |
| A non-requesting package outside every requesting closure gains a request through a source edit only (a `@trusted` declaration or canonical semantic, no manifest change) | PRJ032: the recomputed request set no longer matches the granted rows |
| A requesting package drops its request (its last `@trusted` declaration removed) | PRJ032: the recomputed request set differs from the granted rows |
| A non-requesting package inside a requesting closure is edited in a way that changes no public contract (a private body) | PRJ032 (closure packages are bound by full content, whatever the edit) |
| The application's source is edited (grant still valid) | the build succeeds with the same grant, and the edited package is recompiled: the library memo and the compilation cache miss on its full source identity (measure output shows the recompilation) |

## Tests

- F# tests in the authority/grant test module for every row of the matrix,
  each using a private copy of a fixture graph (never a tracked lock or
  manifest).
- A test that the authority scope identity is computed by one function and is
  distinct from the snapshot/build identity: a root source edit changes the
  build identity and leaves the authority scope identity unchanged.
- A test that the request set is recomputed at validation from the current
  parse-once `authorityFacts`, never read from the record: a record whose
  listed requesting rows were edited (and re-signed with the test key) is
  rejected when they disagree with the recomputed set.
- Corpus coverage is not applicable (grants are graph-level). The dogfood
  build test for bsum edits a private copy of the source and rebuilds without
  re-granting.

## Std use

None. Std packages all request authority, so they stay fully bound.

## Adoption list

Empty.

## Documents and ledgers to update

- `compiler/services-tooling.md` ("Authentication still binds the actual root,
  target, snapshots and selected packages" becomes the exact list above).
- `compiler/incremental-compilation.md` (grant facts in cache keys).
- `language/modules-packages.md` and `language/unsafe-ffi.md`, where they
  describe what a resolved-authority grant binds.
- `status/compiler-architecture.json` if the owner moves between projects, and
  the ledger row that owns resolved authority, with executed evidence.
- `development/decision-log.md` F3: name this slice as landed.
- `dogfood/bsum/PAIN-POINTS.md` row 20.

## Flagship use

bsum's edit-build loop: after one `bukc authority grant`, editing
`dogfood/bsum/src/*.buk` and running `bukc build` succeeds. The dogfood test
exercises this on a private copy.
