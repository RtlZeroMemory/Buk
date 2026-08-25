# Buk Agent Guide

Read `status/project-state.json`, `status/compiler-architecture.json`, the
relevant language/Std capability ledger, `roadmap/roadmap.md`, the development
workflow/validation/F# standards, and the canonical semantic/compiler owners
for the active `/goal`.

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
- `origin/main` is the bootstrap publication boundary. Broad work uses one
  writer and read-only reviewers, then exactly one S3 root validation.
- Reconcile machine truth only from real implementation and evidence. Deferred
  design remains accepted, and implementation inconvenience never reopens the
  freeze.
