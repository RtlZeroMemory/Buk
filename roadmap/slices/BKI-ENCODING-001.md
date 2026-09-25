# BKI-ENCODING-001: one canonical raw `.bki` encoding with interned identities

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (projection format, hostile decoding, source-free transport) |
| Depends on | CAPSULE-PRIVATE-DISPATCH-001 (landed first in lane G); IMPORT-ONCE-001 (landed; both change the import decode and admission path; the encoding rewrite goes second) |
| Unblocks | the next slice that adds projected shapes in lane G (GENERIC-IFACE-001, being specified by lane S; its shapes are then encoded once, in the new format); Std capacity headroom |
| Decisions | CP3, CP2, SB15 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A `.bki` bundle has one canonical raw encoding. Every section is a sequence of
length-prefixed UTF-8 and binary fields. No field is base64 at any nesting level.
Module-qualified identities are interned in a per-bundle string table. The
identity of a bundle, a section or a capsule is the hash of its canonical bytes.

## Why now

The current encoding nests base64 up to three levels deep. For example, a capsule's
definitions are rows of tab-separated fields whose names are base64, and the whole
list is base64 again. Measured after CAPSULE-PRIVATE-DISPATCH-001's owner-shared
capsules, on the bundles of a Kernel, Memory and Platform consumer:

| Bundle set | Today | One raw encoding | Raw plus deflate (not adopted) |
| --- | --- | --- | --- |
| `Buk.Std.Kernel.bki` (all sections) | 1,015 KB | 612 KB (-40%) | 95 KB |
| The ten Std bundles of that consumer | 1,549 KB | 939 KB (-39%) | 161 KB |
| Their generic capsule sections | 1,117 KB | 572 KB (-49%) | 68 KB |

The numeric-policy session charges every imported bundle by size, so the encoding
is part of the capacity rule (SB15). STD-KERNEL-001 also measured that
module-qualified identities make `Kernel.bki` grow with every module split.
Interning belongs with the encoding: it is a representation concern, not a cache
concern.

GENERIC-IFACE-001 adds new projected shapes. Rewriting the format first means
those shapes are encoded once.

## Scope

- **Capsule ownership wording (OC14).** `compiler/projection-interface.md`
  states CP6 in the owner's words: only the owner publishes and defines a
  capsule; foreign owner references remain legal; foreign ownership claims and
  copied definitions are refused (BKI243); an inherited default's application
  is reconstructed from the conformance.
- **Encoding.** One canonical raw encoding for every section: manifest,
  declarations, conformances, type applications, fixed arrays, relations, generic
  capsules, target overlays, tooling and native companions. Fields are
  length-prefixed. Counts and lengths are bounded before allocation. The encoding
  is canonical: one byte sequence per value, with sorted rows and no optional
  padding.
- **Interning.** A per-bundle string table holds module-qualified identities
  (package, module and declaration keys and their nested paths). Every other
  section refers to them by index. The table is ordered canonically and has no
  duplicates.
- **Identity.** Content hashes, the signed manifest and capsule hashes are
  computed over the canonical bytes. Encoding the same projection input twice
  yields identical bytes.
- **Greenfield.** There is no reader for the old format. An old bundle is
  rejected with a clear diagnostic that names the rebuild, and the library is
  rebuilt. The cohort changes.
- Update `compiler/projection-interface.md` (physical encoding and the string
  table) and the hostile-input rules it lists.

## Out of scope

- Transport compression. It is a future option, not adopted by CP3. Its scope is
  archive and transport level for DIST-001: hashes stay over the uncompressed
  canonical bytes, and the decoder enforces declared-size and inflate-ratio
  limits.
- Capsule sharing and closure precision (CAPSULE-PRIVATE-DISPATCH-001).
- Import-once caching (IMPORT-ONCE-001).

## Acceptance

- Size regressions for the numbers above. At least these hold:
  - `Buk.Std.Kernel.bki` is at most 60% of its size before this slice;
  - generic capsule sections are at most 55% of their size before this slice;
  - no section contains a base64 field.
- Adding a module to a package does not repeat its module-qualified identities
  in every section (a string-table regression).
- Hostile decode tests are rejected with their exact BKI diagnostics:
  - truncated fields, sections and string tables;
  - oversized lengths and counts;
  - non-canonical encodings (unsorted rows, redundant length forms, trailing bytes);
  - duplicate string-table entries;
  - out-of-range string-table indices.
- Bytes are deterministic: emitting the same package twice yields identical
  bundles and hashes.
- An old-format bundle is rejected with the rebuild diagnostic.
- Source-free consumers pass unchanged, including CAPSULE-PRIVATE-DISPATCH-001's
  acceptance shapes on the source-free path.
- Record the numeric-policy session imports before and after.

## Documents and ledgers to update

- `compiler/projection-interface.md`
- `status/compiler-architecture.json`, if files move

## Flagship use

Compiler-only. `dogfood/bsum` rebuilds against the new bundles.
