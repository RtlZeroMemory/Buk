# Buk Agent Guide

Read `status/project-state.json`, `status/compiler-architecture.json`, the
relevant language/Std capability ledger, `roadmap/roadmap.md`, the development
workflow/validation/F# standards, and the canonical semantic/compiler owners
for the active `/goal`.

When writing, reviewing, generating, or designing repository-owned Buk source,
Std, Runtime, dogfood, examples, or public Buk APIs, also read and apply
[Buk source code standards](development/buk-code-standards.md). Language owners
define semantics; the source standard defines the paved low-ceremony way
first-party Buk uses them. Native fixed-array or bounded contiguous-storage work
must also read [arrays](language/arrays.md); do not reconstruct old Ktulu
`Array[T,N]` semantics or invent a compatibility type.

- Treat `/goal` as bounded scope and preserve the frozen design.
- Follow one-owner greenfield law. Delete replacements; never retain
  Legacy/Old/New/V2/Compat paths or alternate parser, binder, HIR, MIR,
  backend, or package routes.
- Use `pwsh ./tools/buk.ps1 ...` as the only repository command entry point.
- Keep F# boring and dependency ordered. Create no empty future projects.
- Keep binding language-generic inside the active subset: bind modules,
  declarations, signatures, primitive types, and bodies before executable-entry
  policy selects `Main`. IDs come only from their semantic-context owner; no
  numeric ID convention or impossible-state user diagnostic belongs in binding.
- First-party Buk must expose semantic intent, not compiler ceremony. Same-domain
  failure propagates without forwarding catches; ordinary suspension returns the
  semantic result rather than an Operation wrapper; relations, erasure,
  allocation plumbing, cloning, and resource machinery appear only when their
  unique semantics are actually required.
- Native fixed arrays use only `[T; N]`; SmallList is inline/no-spill,
  OwnedArray is fixed runtime length, and List is the growable owner. Prefer
  Span/MutableSpan when exact N is not semantic. Never hide recursive resource
  destruction or allocator fallback inside a fixed/bounded collection.
- Every settled change containing production Buk/Std/Runtime/dogfood source or
  public Buk API work gets a read-only **Buk-source ergonomics** adversarial
  review using the checklist in the code standard. Avoidable ceremony is a
  confirmed finding, not a stylistic preference.
- `origin/main` is the bootstrap publication boundary. Broad work uses one
  writer and read-only reviewers, then exactly one S3 root validation.
- Reconcile machine truth only from real implementation and evidence. Deferred
  design remains accepted, and implementation inconvenience never reopens the
  freeze.
