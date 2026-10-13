# Every-live-field seed contract

All 100 deterministic inputs use a five-point chain and separate place/loan
identities for independent witnesses. Seed `s` adds `100*s` to identities.
All listed fields are nonempty in every input except the scalar policy.
The permanent test requires both the named delta and a complete hash delta; work
telemetry alone is insufficient. Synthetic witness selection is checked while
errors and loan states stay equal.

Executed provisionally: the ordinary fixture replay in the retained 146/146
focus passed this test, including all **1,900** mutations, named semantic
assertions and historical hash deltas. Its exact source/image identities are in
`evidence/focus-before.json` and match `focus-after.json`. No timing claim is
derived from this bounded contract test.

SSR1 found a default formatter limit in the original baseline hash: 18 of 118
LiveLoans rows were omitted. The full structural comparisons and named semantic
assertions remain valid. The integration's counted atomic encoder now has an
actual L10-002 capture1/1 checking100 seeds/1900 semantic sensitivities on its
true source A2. The actual B2 ordinary replay also passed all nine DenseParity
rows, including99/100/101/118 tails, every collection/field/scalar and nested
truncation refusal, with both capture flags absent. [Golden provenance](golden-provenance.md)
retains the old hash scope and authentic old/new100-key delta with separate
A2/B2 tuples. Post-performance/final qualification remains pending.

| Field cleared | Named semantic delta |
| --- | --- |
| Points | InvalidPoint at issue p0 |
| Edges | DeadLoanUse for loan1's later p4 use |
| Loans | UnknownLoan loan1 |
| LoanUses | loan1 loses intermediate p1 liveness/conflict |
| LoanKills | loan2 loses DeadLoanUse and gains WriteAccess conflict p1 |
| ChangeReservations | UnknownLoan loan3; reserved/active facts disappear |
| Accesses | ConflictingAccess errors disappear |
| AffineFacts | same-root symbolic indices loan4/5 gain conflict p0 |
| DisjointLoans | independently trusted loan6/7 pair gains conflict p0 |
| SameAuthorityLoans | separately reissued loan8/9 pair gains conflict p0 |
| SharedStrongClaims | retained-suspension backing requirement fails |
| SharedLoanBackings | same requirement fails with claims/carrier still present |
| SharedBackingReleases | MoveAccess physical backing conflicts despite live sibling claim |
| LoanCarriers | live exclusive loan12 loses WriteThrough authorization |
| CrossingEvidence | satisfied Send demand at root84 becomes unsatisfied |
| CrossingDemands | deliberately unsatisfied root85 demand disappears |
| SuspensionResumePolicy (perturbed) | MayRelocateExecutionContext fails ThreadLocal context |
| SuspensionDemands | NoSuspendAcrossSuspension disappears |
| SyntheticPoints | used-later witness changes from source p4 to nearer synthetic p2 |

Read, Write, WriteThrough, Move, Invalidate, ScopeEnd, Reset, Rewind and Release
all have actual access consumers. All twelve LoanKind cases are deterministic,
including matching reset/rewind/release retention and invalidation consumers.
The live-self WriteThrough witness avoids depending on C05's defect.

FN4-dead fields remain empty and are asserted empty: DisjointPlaces, Backings,
PlaceBackings, Invalidations, RegionChildren, Marks, BackingsAfterMarks, Rewinds.
Raw reset/rewind/release kind coverage does not claim current production
Reset/Arena reachability. Affine negative/cutoff, crossing closure, retained
claim release and same-point boundaries remain covered by existing raw tests
and the promoted C06/C07 controls, not invented public facts.
