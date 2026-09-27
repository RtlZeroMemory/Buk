# CALL-ACCESS-002: call arguments reach elements, write tokens and by-value reads

| Field | Value |
| --- | --- |
| Lane | M (borrow story) |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [CALL-ACCESS-001](CALL-ACCESS-001.md) (slice M2), [BORROW-STORY-001](BORROW-STORY-001.md) slice M3 |
| Decisions | P1, OD2b, BA3, BA5 |
| Profile | stdlib-core |
| Status | landed as BORROW-STORY-001 slice M6 (BA5: this file is the spec) |

## Goal

A call applies every access its arguments make: a Change pass of a field of
an array element writes that element; a callee that writes through a write
token it holds by Look changes the token's referent; and a Look argument
passed by value is read by the caller at the call, whatever the callee's
summary says. All three were wrong code on main after M2 (P1), found by M2's
review (`backlog-borrow-m2.md`: (a) F1, (a) F2, (c) F6).

## Items

1. **A field of an array element passed by `change`.** `Bump(change a[0].Y)`
   recorded no write: MIR's place lookup had no arm for an element (an
   unchecked index or a checked index's success value). The argument place
   lookup of the borrow solver (`MirBorrow.solveAccesses`, `argumentPlace`)
   names the element: a constant index is that element, an affine index its
   affine element, any other index every element. It serves the summary path
   (`argumentAccessPlace`), the parameter-modes path and the argument reads;
   the shared `place` walk takes the element resolver as a parameter, so the
   field/view traversal stays one function.
2. **A write through a Look write token (BR-80).** A callee that takes a
   `MutableSpan` or `MutView` by Look and writes through it was summarized as a
   read. Choice: the access summary records the write as `AccessChange` of the
   token parameter, meaning a Change of its referent (OD2b: a directly held
   token passed by Look lends exclusive referent authority). The caller applies
   it through the argument's own place, a write of the token local, which
   conflicts with every live view derived from the token and not with the
   token's own loan of its backing. In the summary walk
   (`FunctionSummaries.inferAccessSummary`), a Look pass of a write token is a
   Change of the passed place, so a nested forwarding is summarized without
   reading the callee's summary. A token reached through a Look container
   stays a read (the shared downgrade). Without an available summary (a
   callable type, an interface slot) the parameter modes apply, and a Look
   pass of a write token is a write. Every summary admission reads one authority
   table, `AccessSummary.admits` (`Buk.Base`): the MIR admission
   (`MirContracts.validAccessSummary`, MIR061) and the `.bki` admissions
   (`ProjectionIndexVerify`, `ProjectionGenericVerify`, BKI201) admit a Change on
   a Look write-token parameter, so a library can export such a function. Rejected alternative: the caller treating every Look token
   pass as a write, which would reject a read-only callee's call and put the
   token's access in two owners.
3. **By-value Look arguments are read (the coordinator's ruling).** M2's H-25
   rule let a summarized call read a place argument "only as the summary
   says" for every passing. Now one helper (`readArguments`) decides the reads
   of a call's arguments, for instruction calls and invoke terminators alike:
   an argument the callee receives by address (a Change place, or a Look
   place that `MirParameterPassing.ofSignature` lends by address) defers to the
   summary; every other argument, a Look argument passed by value included, is
   read where the caller evaluates it and checked against live exclusive loans
   (SEM202). H-25's other-field program (`b.Bump()`, a Change receiver) keeps
   building. A function that takes a struct by Look and value while an
   exclusive view of one of its fields is live is SEM202 again, as before M2.

## Acceptance

| Case (tests/corpus/.../memory-safety/) | Expected |
| --- | --- |
| fail/call-access-field-of-element-pass, -variable-index, -of-field; fail/call-access-scalar-field-of-element | SEM202 at the call (exit 7 before) |
| fail/call-access-field-of-element-invoke | SEM202 at the call (internal error MIR002 before; the valid form still gives MIR002, a lowering item on the backlog) |
| run/call-access-field-of-element-after-last-use, -look-shared | exit 42 |
| fail/call-access-look-token-write, -write-nested, -write-invoke, -pointer-write, -split-write, -callable | SEM202 at the call (exit 7 before) |
| run/call-access-look-token-read-only, -write-after-last-use | exit 42 |
| fail/call-access-by-value-array, -copy-field, -last-argument, -struct, -struct-scalar-read, -invoke, -receiver | SEM202 at the call (exit 42 before) |
| run/call-access-by-value-other-field, -after-last-use; run/call-access-lent-look-other-field | exit 42 |
| run/call-access-exclusive-field-other-field (H-25) and every M2 case | unchanged |

Source-free: `BorrowRelationNativeTests` "source-free Look write token writes are
applied" (a library exporting a Look-token writer and a generic forwarder: the
consumer builds and runs, and a call under a live derived view is SEM202), and
the matrix cases `m6/i2-source-free-*`.

The 34 programs of `tests/borrow-matrix/m6/` state the same verdicts. Four of
them are guards that were already rejected before the slice (the nested-array
cases, the MutView field write and the first-argument invoke read). No case
produces `internal compiler error` or `infrastructure:` text.

## Also in this slice: evaluation order at lent arguments (coordinator's P2)

B3 (3d690cd4) made a generic application without a contract lend its
borrow-capable Look arguments by address (`MirParameterPassing.undetermined`),
and lowering kept a lent argument's place even when a later argument of the same
call writes it: `SelectSnapshot(current, ReplaceSnapshot(change current, next))`
inside a generic body returned 42 instead of 41 (wrong code; also
`ProjectionExecutionTests` "real bound package projects and compiles
source-free"), and the forged-snapshot test in CheckedArithmeticSemanticTests
became vacuous. Fix (`MirLowering.lowerExpressionsWithLending`): a lent Look
place is kept only when no later argument may write its root local
(`mayWriteRoot`: any use of the root other than a Look pass, a field read or an
element read); otherwise it is snapshotted at evaluation, as before B3, and a
contract that borrows it is still rejected at the call (MIR066, VS5). The
canonical HIR child traversal (`HirExpression.children`) is made public for it.

| Case | Expected |
| --- | --- |
| run/generics/argument-snapshot-generic-later-change, -later-change-struct | exit 41 (42 before) |
| run/generics/argument-snapshot-concrete-later-change, -later-take; run/memory-safety/argument-snapshot-callable-later-change | exit 41 |
| fail/generics/argument-snapshot-generic-later-take-owned | SEM125 at the Take |
| CheckedArithmeticSemanticTests "generic operand snapshots reject malformed definitions" | the forged self-snapshot is MIR061 (its program now has a known contract, so a snapshot exists) |

`captureDependencies` (M3) also fails closed with MIR061 on a cyclic sequencing
temporary instead of returning no dependency.
