# IMPORTED-STATIC-MEMBER-001: receiverless conformance members on imported types

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | none across lanes; follows DECL-VIEWS-001 in lane G |
| Unblocks | receiverless constructors and factories from interface conformances across packages; PARSE-001 (`<int>.Parse`) |
| Decisions | none new (member resolution owner) |
| Profile | stdlib-core |
| Status | landed |

Landed in lane L1 as part of [MEMBER-RESOLUTION-001](MEMBER-RESOLUTION-001.md),
which owns member lookup (decisions MR1-MR4). Its acceptance is covered by
`MemberResolutionTests`.

## Goal

A receiverless conformance member of an imported type can be called on that
type across packages, for example `PointFmt.Make(7)`, exactly as it can in the
defining package.

## Why now

Found by the IFACE-GENERIC-001 reviewers; it reproduces on 51a7c14. The call
fails with SEM056 when the type and its conformance come from another package,
so interface-provided factories are unusable across package boundaries.

## Scope

- Member resolution for imported conformances: receiverless members of a
  conformance projected with an imported type are found by `Type.Member(...)`
  lookup, from source and source-free, with the same selection rules as
  local conformances (ambiguity and visibility unchanged).
- Repair the resolution owner, not the diagnostic.

## Out of scope

- New conformance or visibility rules.
- Receiver-bearing member lookup (already works).

## Design notes and known code sites

- The repro reaches SEM056 "unknown case … on …" in
  `src/Buk.Semantics/Binding/ConstructionBinding.fs`; the fix belongs where
  `Type.Member` lookup consults imported conformances, so that a conformance
  member is found before falling back to case selection.

## Acceptance

- `PointFmt.Make(7)` compiles and runs natively when `PointFmt`, its interface
  and its conformance are in another package, from source and source-free.
- Two imported conformances providing the same receiverless member are
  reported as ambiguous, as locally.
- A receiverless member of a non-exported conformance is not visible.
- A real unknown case still reports SEM056.

## Tests

Corpus run and compile-fail cases with a multi-package graph; source-free
variant.

## Documents and ledgers to update

`status/language-capabilities.json` (generics/interfaces row evidence),
`language/generics-interfaces.md` only if the lookup rule is not already
stated.

## Flagship use

None required (infrastructure).
