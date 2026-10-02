# G10B review round 1 (writer 3), candidate 4d4d1559 on base 00f81d0e

Three buk-reviewer agents (Opus 5.5, medium), foreground, one message. Full reports were returned as
agent messages (ids a71d696b1fb2a953a rules, af5f0de16669c06c0 code, a20419b31cba06a57 tests); probes
under F:\Buk-worktrees\borrow-fix-g10b-scratch\review-a\, review-b\, review-c\.

## (a) rules: blocked
- F1 BLOCKING: carriesLoan's backing-only clause dropped closure capture loans held by Box/Shared/List
  of a closure holder (c3, c5, c6, c8, c9, c12; d2c use after free). FIXED: carriesLoan back to
  `not raw || canCarryView`; cases g10b-shared-holder-closure-view-write, g10b-shared-closure-inline-span-write,
  g10b-box-holder-closure-list-realloc (SEM202, corpus mirrors).
- F2: a closure capturing the scratch allocator returns a backed List (base too). Marked case
  g10b-closure-captured-scratch-allocator-escape (G10B2).
- Confirmed StringMap.Add backed|r|p0,p1 true (and fixes base wrong code g1). After the fix round the
  RetentionHolders widening was routed to G10B2 (false rejections), so Std .bki is now identical to
  base; g1 is case g10b-stringmap-scratch-key-outer (marked G10B2).

## (b) code: blocked
- F1 BLOCKING (same as (a) F1): fixed as above.
- F2 gate copies and alias names (non-blocking; partly addressed: forwarding/exports alias the view gate).
- F3 undescribedBacking duplicates BorrowCalls.borrowsResult; AllocationBackingOnly naming (backlog).
- F4 comment/duplicate valueClassification call; projectedHoldsNoView ~175 lines (backlog).

## (c) tests: blocked
- F1 BLOCKING-classified: Retain of a raw-pointer-holding claim escapes (base too): marked case
  g10b-raw-pointer-claim-retain-escapes (G10B2).
- F2: Downgrade outer-valid MIR062 (base too): marked case g10b-downgrade-weak-outer-valid (G10B2).
- F3: ten aggregate/return cases are rejected only by binder SEM329 (G10B2 must re-verify) (backlog).
- F4: missing valid neighbours (backlog). F5: HIR047 mark renamed to G6/RR-17. F6: raw-pointer case
  documented as compile-only.

## Found by the writer after the review
- corpus run/borrow-fix-g4b2a/g4b2a-n13 and run/borrow-fix-g4a/rr01a*: false SEM351 from the
  RetentionHolders widening (item 5) -> widening removed, G10B2.
- corpus run/borrow-fix-g4a/rr01d-field-store-block-local-holder-valid: false SEM351 from the widened
  forwarding gate -> BorrowForwarding reads canCarryView; retention rejections stay SEM202.
