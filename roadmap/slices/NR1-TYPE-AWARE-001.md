# NR1-TYPE-AWARE-001: a type-aware check for reflective printing in identities and orders

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (publication gate code: the NR1 architecture gate) |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | retiring the shrink-only `%A` allowlist (NR1 debt) |
| Decisions | NR1; rulings R35, R69 of PERF-IDENTITY-001 |
| Profile | foundation |
| Status | queued (follow-up) |

## Goal

No identity text, sort key or ordering in the compiler is built by reflective printing
(`%A`, `sprintf "%A"`, union `ToString()`, `string x` over a union or record), because its text
follows the F# printer, not a stated grammar. The gate decides it from types, not syntax.

## Problem

PERF-IDENTITY-001 member DIAG made the NR1 architecture gate catch reflective printing in sort
keys syntactically (`tools/buk.ps1` near `# NR1`, with a shrink-only allowlist). Ruling R35:
union `ToString()` and `string x` outside sort keys are not syntactically decidable, so the gate
cannot see them; a type-aware (IL) check is this follow-up, and the known sites are in AUDIT's
table (`roadmap/assessments/perf-identity-001/members/audit.md`). Ruling R69: `AsyncAbiDigest`
is built from `string`/`%A` of normalized runtime programs (`RuntimePrograms.fs`,
`RuntimePlan.normalizedHost`); it is deterministic within one compiler identity, which every key
binds, so it stays on the allowlist as a named row; render runtime programs explicitly when their
grammar next changes (that changes every `__buk_async_abi_*` anchor and the libraries'
provided/required anchors once).

## Scope

- An IL-level check over the compiler assemblies: calls to the F# printer or `ToString` on union
  and record types whose result reaches a hash, a key, a comparison or a sort.
- Replace each found site with an explicit renderer that produces byte-identical text (pinned by
  a test over the type's values), or list it with its reason; the allowlist only shrinks.
- The async ABI rendering (R69) when the runtime-program grammar next changes.
