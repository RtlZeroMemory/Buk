# Review: BORROW-CLOSEOUT-002 — qualification gate evidence, batch 3 (RECHECK f4344de2b..f51096e39)

The recheck is **clear**. F1, F2 and F3 are fixed, every P3 pin I asked for is in the census, and all 9 new pins reproduce their header positions exactly (oracle snapshot and native compile, same result). I found only three non-blocking P3s.

Reviewer: claude-opus-5-5/buk-reviewer (the addendum's CO-R2 asks for the header `claude-opus-5-5 (xhigh)`)
Candidate: base=f51096e3973d62f305e39f26f69abb1183491a7b digest=a791fbee0ae7565cf00d45697b82851a21aae11ab0362adf99a3f0868ac4a6e9 tree=d295769b5c7b22a2db7e00391e65307447d1186a
Surface: qualification gate evidence, batch 3 (rows 1–6 and 11 rechecked; the P3 pins for rows 7, 9, 10 and the residual row)
Lenses: spec-alignment, strategic-maintainability, test-adequacy, soundness
Standards SHA-256 (unchanged):
- `development/fsharp-code-standards.md`: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
- `development/buk-code-standards.md`: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
- `development/slice-review-policy.md`: 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995

Worktree: `F:/Buk-worktrees/rev-gates-3`, now detached at `f51096e39`. I left it in place.

Scope checked: the deltas in `gates/batch.py`, `gates/batch-3.md`, the census rows of batch 3 plus `residual/stable-shared-conformance-admits-reallocating-next`, the README deviations, `census-contract.md`, and the 9 new `tests/corpus/fail/borrow-closeout-gates/gates-*` pins.

Verdict: **clear**

## Per-row status

| Row | r1 finding | Recheck |
|---|---|---|
| 1, 2 g10b2 | F1 | **Closed.** The argument is replaced with my text and names the matrix case as the BP-R148 correct rejection. Four twins added: after-block-escapes (matrix and corpus), u6, u7. 6 twins in total. |
| 3–6 rr15 | F2, P3-1, P3-2 | **Closed.** The shared-loan argument is in. rr15b-pull-item-kept-across-write is added. P3-2 is recorded as the residual row with the `gates-rr15-u1` pin. |
| 7 plus-chain | P3-3 | Pin `gates-r3-u1` added and reviewed. |
| 9 v11 | P3-4 | v11-local-scratch and sf-v11-call-result-backing added (3 twins, reviewed). |
| 10 shared-retain | P3-5 | `gates-sh-u1/u2/u3` added (4 twins, reviewed). |
| 11 BB1 | F3 | **Closed.** The four hand-back boundaries plus bb1-u1 and bb1-u6 are the twins; join-a-p-assign stays as an extra. The argument is rewritten to match. |

## Deviations: does each keep the record truthful?

1. **The g10b2 matrix case stays a case reference.** Truthful.
   - The census contract defines `caseRefs` as neutral "case references" (`census-contract.md:21`), not as valid programs.
   - The ledger refuses a self twin (`BorrowBaselineLedgerTests.fs:1474`), so keeping it as a reference is forced.
   - The case's header says `reject SEM351`, and the recorded `contractArgument` calls it the BP-R148 correct rejection.
   - Nothing in the census claims it is a valid program. The one exception is the rendered label; see P3-a.
2. **CO-R20(b): soundness-row pins move from `unsafeTwinRefs` to references.** Truthful by the same neutral `caseRefs` rule. These six rows are not in batch 3; I did not inspect their arguments.
3. **Former references' observations move to `historicalObservations`.** This follows `census-contract.md:203` (stale observations are preserved, never re-pinned). It does not apply to batch 3: all 13 rows have 0 historical observations and no row lost a reference.

## Findings
### P3-a [minor] The rendered label calls a correct rejection a "valid reference"
Location: `roadmap/assessments/borrow-closeout-002/gates/batch.py:288` renders every `caseRefs` entry under "- Valid references:".

In rows 1–2 that label sits above the matrix case, which shows "rejected SEM351@11:81". The argument text corrects this, but the label itself still claims validity. The same applies to the CO-R20(b) soundness rows in batches 1–2.

Fix: label the list "References", or tag rejected references "(correct rejection)".
Owner to fix: CO-INT.

### P3-b [minor] Rows 1–2 still say `false-rejection`
Their closing disposition should read "not a false rejection (BP-R148 correct rejection; panic-free forms run)", not "repaired".

### P3-c [minor] Row 12 still lists `member-review-pending`
rev-repairs-1 r2 was CLEAR on the R4 return authentication (`returnedCallPaths`, programme journal line 1633). If that review covers this row, the gap can be answered by citing it.

## Executed on tree d295769b
I rebuilt and reran `grants` (both PASS), because the delta touches compiler code (`src/Buk.Mir/BorrowCalls.fs`, `src/Buk.Mir/BorrowRecovery.fs`). Everything ran under shadow-assert.

**Oracle snapshot, 28 cases:**
- All 9 new pins are rejected exactly at their header positions:

  | Pin | Diagnostic |
  |---|---|
  | `gates-bb1-u1` | SEM174@22:18 |
  | `gates-bb1-u6` | SEM174@17:18 |
  | `gates-g10b2-u6` | SEM351@13:112 |
  | `gates-g10b2-u7` | SEM351@11:99 |
  | `gates-r3-u1` | SEM202@13:141 |
  | `gates-rr15-u1` | SEM202@32:42 |
  | `gates-sh-u1` | SEM351@17:5 |
  | `gates-sh-u2` | SEM351@13:9 |
  | `gates-sh-u3` | SEM351@13:9 |

- The 9 newly listed twins are located:
  - after-block-escapes: SEM351@10:81 (matrix), @12:81 (corpus)
  - rr15b-pull-item-kept-across-write: SEM202@31:5
  - the four hand-back boundaries: SEM174 at 17:14+18:18, 16:64, 17:18, 17:18
  - v11-local-scratch: SEM351@39:9
  - sf-v11-call-result-backing: SEM351@13:9
- The 9 valid references of rows 1–6 and 11 run 42 in oracle builds. All 9 runs carry the poison-quarantine-v1 instrumentation, with 0 violations.
- The g10b2 matrix case is still SEM351@11:81.

**Native leg (no oracle):**
- The same 9 references exit 42, built with `codegen=no-oracle` according to the native-link evidence.
- The 19 rejected cases give the same diagnostic and position when compiled natively.

**Pin bodies:** byte-identical to my r1 probes apart from the headers. The positions shift by the added header lines, consistently.

No `bukc-host` from this worktree is left running.

## Lenses
- **spec-alignment:** the new texts match the executed behaviour: the shared-loan reading, the controlled-exit rule from BP-R148, and the `ownership.md` hand-back boundaries.
- **strategic-maintainability:** the records are generated by script (`batch.py`, `review-census.py`). The evidence identity is now stamped (`EVIDENCE_IDENTITY`, `git_identity`).
- **test-adequacy:** every r1 pin and twin request is present and executed. There are no new gaps.

## Limitations
- I did not inspect the CO-R20(b) soundness rows of batches 1–2; deviation 2 is judged on the census-contract rule only.
- I did not rerun published-artifact mode for the sf twin in this recheck (it ran in both modes in r1).
- I re-executed only the delta cases and the rechecked rows' references on the new tree, not all 75 batch cases.

Final identity addendum: treeIdentity d295769b5c7b22a2db7e00391e65307447d1186a
