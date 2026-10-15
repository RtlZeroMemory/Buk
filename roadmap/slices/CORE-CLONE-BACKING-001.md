# CORE-CLONE-BACKING-001: the Clone backing rule

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (borrow and backing semantics of duplication) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001), plan §4; the qualified checker's backing facts (BORROW-QUALIFY-001's assessment) |
| Unblocks | DERIVE-002's Clone half; hand-written Clone of owners with internal views in Std (STD-MEMORY-001, STD-COLLECTIONS-001) |
| Decisions | the Clone backing acceptance of `language/derivation.md` (canonical owner); coordinator ruling BP-R70 (filed as a readiness row instead of a reject-only Clone derive) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (stub; readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md), bundle (f); design gate open) |

## Goal

Implement the [Clone backing acceptance](../../language/derivation.md#clone-backing-acceptance)
that `language/derivation.md` names as a prerequisite of Clone derivation:
duplication preserves the product and backing law, reconstructs the admitted
internal view shape and rejects everything else with the field and the missing
proof.

## Why now

DERIVE-002's Clone half and the Std owners that clone values with internal
views need it; a reject-only Clone derive without it would need a ruling that
amends the canonical owner, and none exists.

## Scope

To be completed at the design gate, from the canonical owner's text:
- the initial reconstructible shape: a view into a cloned contiguous owned
  sibling with authenticated origin, stable offset, extent and compatible
  element layout; the backing is cloned first, the view reconstructed through
  checked operations, then the owner published;
- bounded offset arithmetic, correct for empty and zero-sized cases;
- rejection, with the field and the missing proof, of unproven pool
  references, relocation-sensitive inline self-reference, dependency cycles
  and unsupported reconstruction chains;
- partial allocation failure releasing only newly created state;
- the same checks for hand-written Clone.

## Out of scope

The derive itself (DERIVE-002); reconstruction shapes beyond the initial one.

## Acceptance

To be numbered at the design gate. At minimum: each rejection class above has a
COR fail case naming the field; the admitted shape clones and runs with the view
pointing into the new owner; an allocation failure midway leaves the original
intact and leaks nothing; source-free parity.

## Tests

COR run and fail cases; FI rows; SF cases.

## Std use

DERIVE-002; Clone of List-backed owners with views in STD-MEMORY-001 and
STD-COLLECTIONS-001.

## Adoption list

None yet.

## Documents and ledgers to update

`language/derivation.md` (the rule moves from designed to implemented),
`language/borrowing.md` if the backing law gains a stated case,
`status/language-capabilities.json`.

## Flagship use

None required.
