# GRANT-SCOPE-001: grant scope excludes non-requesting root source

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (resolved-authority trust) |
| Depends on | FOR-FIELD-FORWARD-001 (lane order) |
| Unblocks | bsum's edit-build loop without repeated grants |
| Decisions | F3 |
| Profile | stdlib-core |
| Status | queued (owner-ratified design, not implemented) |

## Goal

Editing a root application's own source does not invalidate its
resolved-authority grant when that root requests no authority. A grant still
authorizes only the exact resolved graph and authority request set it signed.

## Why now

bsum requests no authority itself, but its Std dependencies do. Today the
root's source hash is in `RootIdentity`, so every bsum edit produces PRJ032
until the user runs `bukc authority grant` again.

## Scope

- At the single resolved-authority identity owner, omit the root package's
  source identity only when its freshly derived requested authority row is
  empty. Keep that source in the identity when the root requests RawFfi,
  canonical semantics or trusted primitives. Do not change compilation or
  artifact cache identities, which must still track the root's source.
- The authenticated root identity still binds its package name and manifest
  hash, exact resolved dependency aliases and package identities, target,
  toolchain identity and native input/order/payload/resource identities. Every
  dependency's source identity remains bound, whether or not it requests
  authority. Each selected authority package row also binds its manifest hash,
  source identity, native facts, exact RawFfi modules, canonical semantic roles
  and trusted declaration-to-primitive pairs. The signed rows remain canonical,
  unique, selected from current requests and current in full. Changing any
  bound fact invalidates the grant.
- An edited root source must still be parsed for new authority requests before
  deciding the source exemption. A new root request makes the exemption
  inapplicable and requires a fresh grant; source and manifest alone never
  self-grant. Keep the existing signature and explicit grant command as the
  only authority admission.

## Out of scope

Relaxing grants for non-root packages, distribution trust, cache admission,
automatic grants, or any weakening of RawFfi/trusted checks.

## Design notes and known code sites

`src/Buk.Compiler/FfiBindgen.fs` owns `authorityIdentity`, `requestedRow` and
`validGrant`; the current recursive identity includes root source. Its
`ResolvedAuthorityPackage` rows and DPAPI signature enforce the exact request
scope. `compiler/services-tooling.md`, `language/modules-packages.md` and
`language/unsafe-ffi.md` own the documented trust contract.

## Acceptance

- Grant bsum's Std authority once; edit only bsum source without adding an
  authority request; the next build succeeds without regranting and recompiles
  the changed application. Revert or make several edits with the same result.
- Hostile cases: adding a root RawFfi, trusted or canonical request; editing
  any dependency's source or manifest; changing a selected package's request
  list, root manifest, native inputs/order/payload/resource facts, graph edge
  or alias, target or toolchain; each makes the old grant unusable and reports
  PRJ032 where authority is needed.
- A forged, corrupted, duplicate, reordered or wrong-target grant is rejected.
  A non-requesting root source edit never turns an unauthorized declaration
  into an authorized one, including across concurrent edit/build races.
- A root that requests authority remains source-bound; its own source edit
  invalidates the old grant. Ordinary source changes still invalidate build
  artifacts and tracked locks through their separate identities.

## Tests

Focused F# grant/admission tests for the positive edit loop and each hostile
identity/request class; native build of the edited root and a concurrent
authority-input mutation test. No compile-only claim substitutes for admission.

## Std use

None; Std remains the granted dependency.

## Adoption list

None.

## Documents and ledgers to update

`compiler/services-tooling.md`, `language/modules-packages.md`,
`language/unsafe-ffi.md`, and the relevant capability ledger only if an
implemented/evidenced state changes.

## Flagship use

Demonstrate the edit-build loop in bsum and remove pain point 20.
