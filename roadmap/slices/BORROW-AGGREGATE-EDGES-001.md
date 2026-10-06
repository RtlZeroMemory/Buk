# BORROW-AGGREGATE-EDGES-001

Status: implemented in this PR on the PR58 base; qualification remains separate.

Repair two existing aggregate ownership boundaries under the settled finite
relation and temporary-storage contracts. Assignment: the owner's
`sol-prompt-08b-aggregate-edges.md` of 6 October 2026.

1. Generated `OwnedArray` initializers returning a product or sum containing
   `List` must carry authenticated nested result/storage paths across HIR and
   MIR. q6 and semicolon-only q5 must reject their live-view consumption at
   source; their legal producers and consuming controls must work.
2. h1's fresh produced `Pair` token projection must preserve array backing and
   write authority while reclaiming its unselected `List` exactly once at the
   ordinary temporary boundary. Reclaim does not discharge semantic MustDrop.

Canonical owners: [borrowing](../../language/borrowing.md),
[ownership](../../language/ownership.md), [arrays](../../language/arrays.md),
[control/patterns](../../language/control-patterns.md),
[failure](../../language/failure.md),
[source ergonomics](../../language/source-ergonomics.md);
`HirTypes`/`HirCallContracts`, generated initializer relation production,
`MirFacts`/`MirContracts`, `MirLowering`, `MirFlowVerification`, and the existing
temporary transfer/reclaim and cleanup verification owners.

The representation-hidden collection boundary retains every backing origin at
its enclosing public prefix. Fresh projection uses the existing complete-product
retirement proof, including canonical fixed-array and contextual Copy facts.
The borrowed-result export owner preserves its actual loan-source witness.

Finite evidence matrix: original q6, original q5 (SYN030 reference), q5 with only
its missing semicolon, original h1 with only dependency header; product/sum
valid consumption and backing escape; a fresh-token native mutation/reclaim
counter; nested aggregate native backing disposal and controlled exit; existing
held-reborrow, semantic-obligation and temporary-backed escape guards; a bounded
source-unavailable published consumer if relation/template transport changes;
malformed HIR/MIR controls only for changed admission invariants. Preserve exact
original and executed hashes, the base compiler and whole before/after scope.

Excluded: i18 layout, LNK006, public failure relations, generic Send, View-write,
affine precision, nested Box facilities, escaping closures, new audit/generator
triples and the full suite. One writer, three independent Sol XHIGH reviews,
one combined bounded final check batch, attached PR and READY to orchestrator;
no worker merge. Qualification refreshes affected evidence after merge.

Executed outcomes, every changed verdict and retained historical refusals are
recorded in the [slice evidence](../assessments/borrow-aggregate-edges-001.md).
