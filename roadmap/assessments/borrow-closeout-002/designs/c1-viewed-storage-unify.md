# C1 design: one owner of the storage a value views (CO-R174 F4, CO-R176)

Status: OPEN, in-sprint, owned by C1 (owner ruling CO-R176). It is done before freeze when budget
allows. It is not a post-landing follow-up.

## Invariant

One function answers which places a token, view or token-holding value views, at a path. Every
borrow reader derives its answer from that function, so a new shape is either handled once for
both or rejected once for both.

## The two readers today

- `BorrowIssue.valueViews` (`viewed`, `viewedSteps`, `viewedAliases`; the loan check):
  - Place-based: it walks a `Place` with projections over `BorrowOriginFacts`.
  - It reads the per-path definitions in `Views.Definitions`, affine repoints and
    `tokenRetentions`, `transferredViews`, and `callSteps` through `boundaryPlaces`.
  - It compiles after `MirRelationInference` (fsproj 36 and 35).
- `MirRelationInference.elementWriteSources` and `elementRootOf` (relation inference's element
  roots):
  - It works on local-root sets, built while the summary scheduler infers relations, with only
    `resolveCall`.
  - CO-R174 made it as wide as `valueViews` on the reviewed axes: set-valued roots, aggregate parts,
    every lending or backing result relation, and fail closed.
- Shared today: the part selection `BorrowForms.constructedParts`.

## Module shape

- A new file, `BorrowViewedStorage.fs`, before `MirRelationInference` (CO-R4: a new mechanism of
  more than about 150 lines goes in a new file). It has the maintainer header, a fsproj entry and an
  architecture-ledger entry.
- `viewedPlaces: ViewedStorageInputs -> PlaceProjection list -> MirValue -> Place list`.
- `ViewedStorageInputs` is a record of:
  - the type definitions and fixed arrays;
  - a definitions table: each local's whole stores and field stores at a path, the part
    `Views.Definitions` already holds, built from the MIR body alone so inference can build it;
  - a call reader: relations, arguments and access summary, which is `resolveCall` for inference
    and `resolvedCall` for the loan check;
  - optional repoint facts (affine `Ineligible` and token retentions), empty in inference, which
    stays flow-insensitive and fails closed instead.
- It holds the rules that today live in both readers:
  - a place stands for itself below the path;
  - a constructed value selects its parts;
  - a pass or transfer continues into its operand;
  - field and case projections are prepended to the path;
  - checked indices and exclusive or partition classifications view their operand;
  - payload-preserving operations continue into their operand;
  - consuming iterators view their source;
  - calls view their `ExclusiveBorrow` sources and continue into their `BackedBy` sources;
  - an unnamed write token fails closed.

## Both readers moved

- The loan check: `valueViews` becomes `viewedPlaces` with the origin-facts inputs. `viewedSteps`
  and `viewedAliases` keep their memo and walk over the returned places.
- Inference: `elementRootOf` takes `Place.Root` of `viewedPlaces [] value` per store, plus the
  set-union and fixed point it has now. `elementWriteSources` is deleted (greenfield).

## BorrowIssue split it needs

- `valueViews` and its helpers (`standingPlace`, `transferredViews`, `callSteps`,
  `partitionOperand`, `collapsedPlace`) leave BorrowIssue for the new file.
- That move is the BorrowIssue split of CO-R4 and CO-R55. Doing both in one change means BorrowIssue
  is split once, not twice. It needs CO-INT's agreement on timing, because CO-INT owns the
  post-merge split.

## Evidence plan

- The regression set is every probe set of C1: rev-c1-1 169, rev-c1-2 139, rev-c1-3 118, rev-c1-4
  38 and rev-c1-5 56 + 9 twins, their source-free sets in both library modes, the tracked
  `borrow-matrix/c1`, and the #16 m16 sets.
- Run native and oracle builds, and diff with `.buk/c18/r233diff.py` against this round's records.
  The target is zero moved verdicts.
- Then the borrow-matrix sample (heavy), one corpus shadow run (with StdCore and dogfood), the
  focused selection under shadow-assert and Production, `check` and `grants`.
- Any moved verdict is a unification defect: fix the shared function, never a reader.

## Risks

- The loan check's per-path precision. Inference must not lose precision against today's local
  sets, and the loan check must not gain a fail-closed arm that rejects valid programs.
  - Measure with the valid halves first.
- Flow sensitivity. The repoint facts exist only on the loan-check side.
  - Make them an explicit input, never an implicit difference.
- Work bounds. `viewedPlaces` must stay memoized per inputs, because the loan check calls it per
  place. Inference must charge `checkWork`; mirWork must stay exact unless a ruling changes it.
- Merge conflicts with other members' BorrowIssue edits. Land it after the last member merge,
  together with CO-INT's split.
