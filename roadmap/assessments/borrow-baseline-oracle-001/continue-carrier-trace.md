# Continue fixture carrier trace

This compiler-free trace follows two genuine failed source attempts. The
[first](evidence/boundaries-001/index.json) was6/5/1/0 at dc67a337/980e19b1;
the [scoped-view replay](evidence/boundaries-002/index.json) was1/0/1/0 at
e11353d4/42cd5ae2. Both diagnosed SEM329 before a native continue program
existed. The latter's exact diagnostic names inner's backing loan into payload
at618+26, later payload use808+56 (the capture pointer expression), and
continue1088+9. Neither attempt produced a rejected MIR dump. Exact hidden
carrier local/loan/edge IDs are therefore unobserved.

The scalar `before: i32` is not a confirmed payload carrier. The canonical
[BodylessReading.read](../../../src/Buk.Base/BoundaryRelations.fs) adds no
reading for a result with no borrow paths. BorrowRecovery.canCarryView and
canCarryLoan classify views/loan-holding aggregates and allocation-backed
owners; undescribedBacking additionally gates allocation-backed result types.
BorrowIssue.storedBorrowValues reports calls only through
BorrowCalls.borrowsResult. An ordinary scalar does not become allocation-backed
merely because its bodyless native producer receives a pointer. The proposed
scalar-carrying explanation is rejected by these owner gates, rather than
reported as an observed scalar escape.

The actual named payload and derived pointer remain relevant.
[BorrowIssue.issueCompilerKnownLoans](../../../src/Buk.Mir/BorrowIssue.fs)
issues Shared Get backing and tracks raw-pointer carriers. BorrowAccesses
useCarriers includes derived lifetime loans, loanUses follows reachable CFG
uses, and addScopeKills requires storage end for every still-reaching derived
root. BorrowRecovery.carrierReaches reads the actual stores and entered/forwarded
edges through the shared MirStoreRecovery owner. A block ending the named
payload alone does not establish that every derived hidden carrier ended.

[MirLowering](../../../src/Buk.Mir/MirLowering.fs) gives named block locals
MirStorageDead and ends scopes on continue. Its Copy snapshotValue emits hidden
declarations/snapshots without declareInScope; materializeTemporary uses the
ordinary statement frame, and declareCopyArgument has a separate iteration
extent. The completed lowerOperands computation and final passing facts decide
which mechanism applies. The authentic admitted fallthrough LLVM shows the
connected span-address store into local_10, load_10 into the native capture,
and its scalar result into local_1. Those IDs belong only to the old admitted
fallthrough image. They are not substituted for the rejected continue MIR.

The changed source-derived hypothesis confines Get/view/pointer computation to
an ordinary body-bearing `Capture(owner: Shared[Cell]): i32` helper. Existing
corpus `relations/shared-get-inferred-relation.buk` already uses a Shared Look
parameter and ordinary Get. The helper owns no Scratch or cleanup claimant;
its inferred scalar result carries no view. Run calls it while its inner
reservation is live, performs ordinary Shared Release, and observes live42
through the same audited volatile probe. Run then observes ordinary42/oracle221
after fallthrough/break/continue while Run and outer are still active. The helper
return cannot retire Run's inner reservation or satisfy the post-inner poison
proof through terminal fallback. The emitted witness will separately retain
the actual helper activation/symbol and the enclosing Run activation with its
real helper call, both lifetime probes, end calls and context clear. Missing
admission, linkage or witnesses fails the test.

At preparation this was an unexecuted fixture REPAIR hypothesis, with no
confirmed compiler defect. Native capture ABI/body, volatile reads,
42/221 outputs and marker expectations remain byte-identical. No API,
intrinsic, verifier or production storage owner changes. Shared source and
witness changes affect all three lexical rows, so the request is exact3,
with predicted six native observations/18 ordered objects; actual TRX and
artifacts remain authoritative. The three logical-count rows and their five
native observations/15 objects stay on the original dc67 tuple, authenticated
by byte-equivalent source/helper/native rendering and the unchanged normal
compiler image. There is no synthetic6/6 at the new tuple. Both failed attempts,
proposed omission criteria and independent delta review remain explicit.

The hypothesis was then executed on be5a7650/5f46e6de:
[Boundaries-003](evidence/boundaries-003/index.json) passed all3 rows, with six
stable native observations/18 ordered objects. Actual fallthrough/break/continue
outputs each prove live42 before exit and ordinary42/oracle221 after exit in
Run. Separate actual helper/Run activations and scalar helper symbol are retained;
no Scratch context/region end or Shared cleanup appears in the helper witness.
The original rejected MIR IDs remain unobserved and are not reconstructed from
this newly admitted LLVM. Check passed33/33/ten locks before failing authentic
raw-patch whitespace. A scoped retention/check repair and independent result
reconciliation remain required; neither failure packet nor tuple is repinned.

Fresh [check-only004](evidence/boundaries-check-004/index.json) subsequently passed
all gates/33 architecture tests/ten locks at c35ca0eb/60afa573, with every execution
input/image and original24 native assets unchanged. Lexical runtime observations
remain exclusively on be5 and logical controls on dc67; no native replay or6/6
at the metadata tuple is claimed. Independent actual-result reconciliation remains.

The original2530496e actual-result reconciliation now closes OSR1's bounded
test-adequacy finding on be5 and independently verifies the actual continue CFG,
six phase pairs/18 ordered objects and full146-file retention. It preserves
OSR2's separate dc67 scope and verifies nine fresh check artifacts. The rejected
direct-source causes/hidden MIR IDs remain unadjudicated; no production/verdict
defect or omission-mutant execution is inferred. Root authorizes the local
provisionalREADY freeze with the matrix's external dependencies explicit.
