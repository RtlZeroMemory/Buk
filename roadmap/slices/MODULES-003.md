# MODULES-003: multi-file diagnostic location residuals

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | B |
| Depends on | MODULES-001 |
| Unblocks | precise multi-file diagnostics for the flagship and the LSP |
| Decisions | MD3 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Close the location residuals that MODULES-001's final review left: every
diagnostic of a multi-module package names the member file and the source node
that caused it, or is honestly package-level. Split from MODULES-001 under W4.

## Why now

MODULES-001 made the synthetic origin (`SyntheticOrigin`, 0+0) never a
diagnostic location (decision MD3): a producer anchors at a real node or reports
package-level. Some producers still fall back to package-level although a real
source site exists, and a single-module package prints a package-level
diagnostic without any location note.

## Scope

- **Body-level normalization sites.** `DeclarationCompletion.NormalizationSites`
  is pushed only by declaration type syntax (`resolveTypeWithConstraints`,
  `resolveNameWithConstraints`). Type syntax inside bodies (struct literals such as
  `Tag[Allocator] { ... }`, explicit call type arguments) does not push a site, so
  a SEM148/SEM281/SEM283/SEM103 raised there is package-level, and a template
  field instantiated with an invalid argument reports a second, file-less copy
  beside the located one. Push the body syntax ranges through the same owner and
  report each failure once.
- **Location assertions.** Pin the member-file location of SEM282 (interface
  application in a non-primary member, anchored at the member name), SEM233 and
  SEM319 (a source witness in a non-primary member), and a PRJ032 cascade that
  contains a package-level binder diagnostic.
- **Single-module package-level rendering.** `Diagnostics.localize` adds the
  `package: <manifest>` note only for composite packages; a file-less diagnostic
  of a single-module package renders with no location at all. Attach the note
  for every package.
- **Source-free MIR localization.** Pin a MIR rejection in a non-primary member
  of a source-free package consumer (`compilePublishedPackageSourceFree`).
- **Generic interface methods in a non-primary module.** Pin a regression: an
  interface with a generic method (and a conformance that implements it) is
  declared in a non-primary member module, and a caller in another module of
  the same package, and a consumer package, dispatch through it on the source
  and source-free paths. It works by probe after MODULES-001 but no test
  pins it.
- **FFI tooling in multi-module packages.** `bukc explain ffi` rows name each
  extern's declaring module (any module may declare externs since MODULES-002),
  and `bukc unsafe-map` reports member `file:line` positions instead of
  package-space offsets.
- **Architecture guard.** Extend the synthetic-origin scanner in
  `CompilerPrimitiveInventoryTests` to multi-line `TextRange.create` calls and
  suffixed literals.

## Out of scope

Match-coverage cascades (DIAG-003 item 17); per-module namespaces ([MODULES-NAMESPACE-001](MODULES-NAMESPACE-001.md)).

## Acceptance

- A body-level `Tag[Allocator] { ... }` in a non-primary member reports one
  SEM148 at that syntax in that member.
- The SEM282, SEM233 and SEM319 location cells pass with member-file positions.
- A PRJ032 cascade that contains a package-level binder diagnostic is pinned.
- A MIR diagnostic (for example SEM202) in a non-primary member of a
  source-free package consumer is localized to that member, with its related
  spans.
- A package-level diagnostic of a single-module package renders with the
  manifest note.
- The generic-interface-method regression builds and runs on both paths.

## Documents and ledgers to update

`development/decision-log.md` (MD3 residual closed), `compiler/diagnostics.md`
if it lists location rules.
