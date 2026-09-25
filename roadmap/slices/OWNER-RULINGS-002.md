# OWNER-RULINGS-002: ratify OD2a (with OD2b) and CP6 (with OC14)

| Field | Value |
| --- | --- |
| Lane | none (coordinator documentation slice) |
| Minimum review tier | A (decision log and roadmap only) |
| Depends on | OWNER-RULINGS-001 (landed) |
| Unblocks | VIEW-WRITE-001 (item 10 of MEMORY-SAFETY-001) implementation |
| Decisions | OD2a (ratified as B), OD2b, CP6 (ratified), OC14 |
| Profile | docs |
| Status | landed |

## Goal

Record the owner's rulings of 25 September 2026 on the two items that
OWNER-RULINGS-001 left open, and carry them into the specs that implement them.

## Rulings

- **OD2a: option (B), with the owner's consistency amendment (OD2b).** A
  directly held `MutView`/`MutableSpan` token passed by Look lends exclusive
  referent authority; it never permits replacing or consuming the caller's
  token. Shared access through a containing value cannot regain write
  authority through forwarding, aliases, generics, callables or `.bki`.
  Conflicts are tracked by overlapping backing, not variable spelling; reborrow
  lifetime is preserved through returned views and suspension; disjoint
  exclusive views remain usable. The same rule governs MutableSpan element
  writes (the Change/`var` requirement that existed only because of span
  indexing is removed) and mutable-subview methods. All semantic owners and the
  shared compiler mechanisms change together: this is implementation, owned by
  VIEW-WRITE-001 inside MEMORY-SAFETY-001.
- **CP6: kept, with the wording OC14.** Only the owner publishes and defines a
  capsule. Foreign owner references remain legal; foreign ownership claims and
  copied definitions do not. BKI243 and inherited-default application
  reconstruction stay. The canonical wording in
  `compiler/projection-interface.md` is updated by BKI-ENCODING-001, the next
  slice that owns that document.

## Scope

- `development/decision-log.md`: OD2b and OC14 rows; OD2a and CP6 status
  updated.
- `roadmap/slices/VIEW-WRITE-001.md`: the decided receiver and authority rule,
  the scope (every semantic owner plus the shared compiler mechanisms) and the
  acceptance rows for the amendment.
- `roadmap/slices/MEMORY-SAFETY-001.md`: decisions and item 10 text.
- `roadmap/slices/BKI-ENCODING-001.md`: the OC14 wording task.
- `roadmap/roadmap.md`: the rulings note.

The semantic owner documents (`language/*.md`, `std/foundation-api.md`) are
changed by VIEW-WRITE-001 together with the compiler mechanisms, at the
owner's direction ("this is more than a documentation rewrite"), so normative
text and implementation land together.

## Acceptance

`truth` and `diff-check` pass (docs profile); the tier-A review confirms that
the recorded text matches the owner's rulings.
