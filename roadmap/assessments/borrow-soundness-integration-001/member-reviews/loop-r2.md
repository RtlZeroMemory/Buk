# Review: LOOP-CALL-RESULT-ORIGINS-001, recheck round 2: loop-carried call-result origins (soundness, completeness, precision)

Reviewer: claude-opus-5-5 (medium)/buk-reviewer (REV-LOOP)
Candidate: commit `2d04bbcf2`, base `a7010d238` (round 1 was `00675ecee`), tree `9b1efbb5987fde35c474a08d9d90befb7202dc6a`
Surface: loop-carried call-result origins (soundness, completeness, precision)
Lenses: spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture
Standards (SHA256, all three unchanged in the delta):
- `fsharp-code-standards.md` d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
- `buk-code-standards.md` 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
- `buk-stdlib-code-standards.md` af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b

Scope checked: `git diff 00675ecee 2d04bbcf2` (`BorrowIssue.fs`, `compiler/borrow-solver.md`, `BorrowRelationNativeTests.fs`, 15 new fail cases and 17 new run cases, the record and the spec), against ruling BP-R56.

**Verdict: clear.** F1, F2 and F3 are all fixed, and I found nothing new.

## Round-1 findings

### F1 [P2] Shapes the fix closes were not pinned: fixed
- **Corpus.** Every shape from round 1 now has a fail case and a read-first twin under `borrow-loop-call-result/`: p01, p04b, p04c, p05, p06b, p07b, p08, p09, p10, p11, p12, p15, p19 and p20. The directories hold 24 fail cases and 30 run cases.
- **Cross-package (p18).** Pinned by the new Fact in `BorrowRelationNativeTests.fs`: "a loop-carried copied descriptor from another package keeps its backedge loans". It covers both the source build and `compilePublishedSourceFree` (SEM202), plus a twin that runs 42. So the source-free cell from round 1 is now covered.
- **The `DefinedAt` read-point branch is pinned in both directions:**
  - `fail/copy-through-earlier-result`: `w = Pass(s)` reads the loop-carried `s`, then `v = w`.
  - `run/result-read-at-its-call`: the call reads `s` before `s = list.AsSpan()`.
- **The `DefinedAt` mutant.** I did not build it, because that would mean editing tracked sources. My reasoning is that the mutant moves the read point to `v`'s own store. The store `s = list.AsSpan()` reaches that point, so the copy would take `list`'s loan and `result-read-at-its-call` would get SEM202. That matches the writer's mutant run (`z-read-earlier-precise` rejected).
- **Run:** `test -Filter "DisplayName~borrow-loop-call-result/|FullyQualifiedName~loop-carried copied descriptor"` gave 55/55.

### F2 [P2] Two copy routes with different filters: fixed
- **One owner.** `copyReachingLoans` (`BorrowIssue.fs` ≈2003–2030) is now the only copy rule, with one filter and one dedupe key:
  - **Filter:** not a carrier guard, carrier overlaps the source, and `reachesCopiedRead`.
  - **Dedupe key:** the shared `CopiedDescriptorLoans` set over (issue point, carrier, place, kind, allocation backing).
- **Same rule in both places.** `forwardCopiedDescriptor` only records the descriptor and calls that rule. `issueCopiedDescriptorLoans` calls the same rule to a fixpoint. The unconditional copy is gone.
- **Why the rule still runs during collection.** Later source forms read `Issues` in entry order, so applying the rule early keeps the copies visible to them. That is one rule applied twice, not two routes.
- **Solver document.** `compiler/borrow-solver.md` states the single rule, including "an earlier value … overwritten before the call … is not copied".

### F3 [P3] Doc comment on the wrong type: fixed
`CopiedDescriptor` now sits above the `///` block. The `///` block documents `LoanIssueContext` again and lists copied descriptors. Verified in the diff.

## Specific checks requested

### (1) One owner
Confirmed, as described under F2. Termination still holds: copies are issued only at a fixed (`IssuePoint`, `Carrier`) per descriptor, for existing (place, kind) pairs, and each key is added once.

### (2) Memo soundness
The memo `CopiedDescriptorReach` is keyed on (loan, carrier, read point). It lives in the `LoanIssueContext`, which `collectLoans` creates, so it ends when collection ends. `carrierReaches` reads only these inputs:
- **The recovery graph:** immutable.
- **`StoreAt`:** set before the entry walk.
- **`EnteredEdges`, `ForwardedEdges` and `ForwardedAt`:**
  - Inside `collectLoans`, the only write is `issueCallbackStoredViews` (≈2846). It covers just the loans that call has issued, right after it issues them.
  - `issueCompilerKnownLoans` (≈1755) is defined before `forwardCopiedDescriptor` (≈2033). Under F# ordering it cannot call it, so no reach query can see such a loan before its edge exists.
  - `BorrowForwarding`'s writes (≈404) run after `collectLoans`, when the memo is gone.

Inside the fixpoint, two things change, and neither can make a cached answer stale:
- New copies get fresh loan IDs, so they get fresh keys.
- A guard can gain carriers (`retainCarriedLoans`), but each carrier is its own key.

So no stale "not reaching" answer can survive. Any answer computed without store facts is `true`, which is conservative.

### (3) Precision gains
I ran each case natively and under `poison-quarantine-v1`. The safety argument holds in each:
- **`overwritten-source-before-call` (q07):** 42 / 42. At the call, `s` holds `other`'s view, and the `list` view was overwritten before the read. `v` aliases `other`, which `list.Add` does not free.
- **`overwritten-source-each-trip` (q08):** 42 / 42. Each trip stores `other`'s view into `s` before `Pass(s)`. The backedge `list` store is killed by that overwrite before it reaches the read.
- **`result-read-at-its-call`:** 42 / 42. `Pass(s)` reads `s` at `w`'s definition, while `s` holds `other`. The later `s = list.AsSpan()` does not change what `w`/`v` alias.

Two extra probes of mine test the boundary of this gain:
- **f04** (the `w`/`v` split inside a loop, with `s` reset to `other` before the backedge): accepted, 0 / 0, and safe.
- **f05** (same, but `s = list.AsSpan()` on one trip's backedge): correctly SEM202.

### (4) Shapes and mutant
See F1.

## Evidence
- **Build.** Own worktree at `2d04bbcf2`, built with `NuGetAudit=false` (disclosed); exit 0.
- **Probes on this candidate, native and under the oracle.** All results match round 1 and the record:
  - p00–p20: all rejected (SEM202, or the unrelated binding errors that also occur on the base).
  - q01–q09: accepted, with equal native and oracle exits. q07 and q08 are now 42 / 42.
  - p17-async: SEM202.
  - p18 cross-package: SEM202.
- **New field and whole-store probes:**
  - f01 (`h.S = list.AsSpan()` straight-line) and f03 (field overwrite, precision): SEM351, the existing x-field row (BP-R53/R55), unchanged by this slice.
  - f02 (whole `h = Holder{…list…}` stored on the backedge, `Pass(h.S)`): SEM202, correct.
- **Corpus-wide.** `test -Filter 'Category=Corpus'` through the heavy slot gave 4885/4885 (6 m 59 s). No fail case flipped to accepted.
- **`BUK_JOBS` 1/2/8.**
  - p04c: identical rejection diagnostics.
  - Accepted builds: my build logs differed by md5, but I wrote each to a different output path, so this comparison proves nothing either way.
  - The writer's output-hash evidence (`evidence/jobs/`) covers output parity; I did not re-derive it.

## Lenses
- **spec-alignment:** The single rule matches BP-R56 and the solver document. The flip list names exactly the three precision gains plus the defect shapes, and the corpus run shows nothing else.
- **strategic-maintainability:** One owner; the shared dedupe and memo state are documented in the context record; no dead path remains.
- **test-adequacy:** The round-1 matrix is pinned, including the read-point branch, the cross-package path and the source-free path. Reverting the fix fails the 24 fail cases and the cross-package Fact. Reintroducing the unconditional copy fails q07, q08 and `result-read-at-its-call`.

## Limitations
- I did not build the `DefinedAt` mutant. I relied on the reasoning above and the writer's mutant run.
- I did not rerun the borrow-matrix sample, the dogfood builds, numeric policy, or the cost and output-hash parity of jobs. The writer's evidence covers those.
- My round-2 probes f01–f05 and the `c-*` copies were lost when I removed the temporary worktree. The round-1 probes remain at `F:/Buk/.buk/product-workers/loop-call-result-origins-001/reviewers/rev-loop/`.

Final identity addendum: treeIdentity 9b1efbb5987fde35c474a08d9d90befb7202dc6a
