# BORROW-ALIASES-001: borrowed aliases, joins and capture authority

Lane C; review tier C. Base `5eb4d89f9b1ebda4959ce70f5b201472cfc86b79`.
Status: implemented in this PR; three reviews and bounded evidence complete; owner review and merge pending.

Preserve descriptor non-ownership, referent authority and backing when a
supported held token passes through a local alias or match-result join.
Capture/defer writes obey the same direct-token versus shared-holder rule as
ordinary assignment. Existing result relations carry returned loans.

The seven required matrix cases and their reproduced failures are recorded in
[the manifest](../assessments/borrow-aliases-001/manifest.md). All six positives
must execute at 42; the immutable-wrapper defer must report located SEM202.

Owners: PatternBinding/BodyBinding and PlaceBinding/ClosureBinding for source
admission; HirBorrowedFacts for canonical borrowed-local facts; MirLowering for
implicit local handoffs; independent MirCleanupVerification/MirFlowVerification
and existing borrow/relation owners for admission, liveness and backing.
Contracts: BA10, OD2b and BF-G4A; language ownership, borrowing, callables and
control-patterns; BORROW-FIX-ROUND-001 hard rules. Preserve BORROW-CLEANUP-001.

Finite evidence covers both alternatives, nested and diverging arms, generic
and separate published-package consumers, last-use reborrowing, live conflicts,
Take/escape/downgrade negatives, true ownership and exact backing release,
closure/defer execution and independent malformed-transfer admission.

Excluded: BA10 demand precision, general descriptor reassignment, mixed-state
precision, borrowed storage mutators, W05, loop availability, field-precise
captures, failure relation design, callable coercion, source-hidden harness
qualification, Box/IntoInner, old SMALL1 capsule bounds and broad refactoring.

The supplied Sol PR contract replaces automatic landing. Build and snapshot the
base once; focus inner checks; format; obtain three independent GPT-6.1 Sol
reviews; fix confirmed blockers; run the combined final checks, matrix and
classified comparison once; publish through slice-pr and stop before merge.
