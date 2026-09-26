# IMPORTED-MEMBER-PREREQ-DIAG-001: name the unmet conformance prerequisite of an imported member

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | B |
| Depends on | MEMBER-RESOLUTION-002 (landed); GENERIC-COPY-BOUND-001 |
| Unblocks | an honest diagnostic for a member call whose only provider is a conformance the owner does not satisfy |
| Decisions | MR7, DG1, GC4 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A call such as `holder.Get()` on another package's `Holder[Token]`, where
`Get` comes only from `conform[T] Holder[T] to Getter requires T: Copy` (or
any other prerequisite) that `Token` does not meet, says why no member
matched.

## Why now

Member selection drops a conformance whose prerequisites the owner does not
meet. The resulting SEM105 on an imported type is remapped to SEM363 ("package
'<pkg>' exports no member 'Get'", MR7). The location is right, but the message
is false: the package exports the member, through a public conformance whose
bound fails. Within one package the same program reports SEM105 ("type has no
constrained interface method"), which does not name the bound either.
GENERIC-COPY-BOUND-001 pins the current SEM363 in `GenericCopyBoundTests`
(`an imported Copy bound conformance does not match a move only argument on
both paths`) and the local SEM105 in
`tests/corpus/fail/generics/copy-bound-bound-conformance-unmatched.buk`.

## Scope

- Member selection reports that a candidate conformance was dropped, and for
  which prerequisite. When no member remains and such a conformance exists, the
  diagnostic at the member name names the conformance and the unmet
  prerequisite (a nominal interface or the structural `Copy` bound). This
  applies both locally and across packages, source and source-free.
- SEM363 stays for a name that no candidate, not even a dropped one, provides.

## Acceptance

- Corpus `fail` cases, local and imported (source and source-free): an unmet
  `Copy` prerequisite and an unmet nominal prerequisite, each located at the
  member name, with the prerequisite in the message.
- The two GENERIC-COPY-BOUND-001 pins above move to the new diagnostic.
- An imported name with no candidate at all still reports SEM363.
