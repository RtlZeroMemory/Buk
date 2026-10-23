# Member review RECHECK 2: BORROW-PRECISION-REPAIRS-001 (REPAIRS): precision-repairs soundness

**Verdict: clear.** Neither relaxation in the delta let an unsafe program through. Every unsafe probe was rejected, and every accepted probe returned 42 natively and in oracle builds, in both verify modes.

- **Member:** REPAIRS, recheck of the delta `50fc463ec..189b099b6` (4 commits: 1730dbe0d DQ-13, c18084f0c and 85568ecd4 v-let plus the single projection, 189b099b6 the matrix E6 record).
- **Head:** 189b099b61af61d4130a613f69b6f0289fb58dc0, branch `slice/borrow-precision-repairs-001`.
- **Tree:** b1c076d22ab47a43d06e7b8fdbc05e2f36388ee7.
- **Model:** claude-opus-5-5 (medium), reviewer rev-repairs-1.
- **Lenses:** spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture.
- **Standards SHA-256 at the candidate:** the delta does not touch these files.
  - fsharp-code-standards.md: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
  - buk-code-standards.md: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
  - slice-review-policy.md: 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995
- **Worktrees:** both left in place, not removed.
  - `F:/Buk-worktrees/rev-repairs-1`, now detached at 189b099b6.
  - `F:/Buk-worktrees/rev-repairs-1-base`, at 6383be76b.

## Verdict per rule change

| Change | Verdict | Basis |
| --- | --- | --- |
| `RelationDescriptor.resultSources`, the one projection now used by `authenticatesReturnedLoan`, `returnedCallPaths` and `scanLocalBacking` (P3-1) | not weakening, no behaviour change | `BoundaryEvent` has exactly four cases (NextChange, Reset, Rewind, Release), and all four are matched, so no event path is dropped. `authorizes` gives the same issue kinds as the old guarded arms; NextChange maps to `InvalidationLoan` through `invalidationLoanKind`. `scanLocalBacking` still flags only Shared, Exclusive and BackedBy sources. |
| DQ-13: `argumentConsumesTake` also accepts a Take argument the callee transfers, when the invoke's success value materializes the borrowed result again (`transferMaterialized`) | not weakening | A retention still requires `recordedRetention`. Only the terminator path receives the new predicate; the value path passes `fun _ -> false`. The predicate requires the borrowed call to be inside `materializedBorrowedCalls` of the `MirInvokeSuccess` value, so every entry that reads the success value re-checks the borrow. |
| v-let, part 1: `scanLocalBacking` reads a `MirTransfer` as the value it moves | not weakening | The scan reaches the local's single-store initializer, or reports the local itself. Loan authentication still runs separately. |
| v-let, part 2: `returnedCallPaths` follows `BorrowForms.movedLocal` to the local's initializer | not weakening | A local that is stored twice, or partially overwritten, either has no single initializer or carries loans that no source argument holds. Both cases fail closed, and the probes confirm it. |

## Counterexample hunt

Unless a probe says otherwise, each verdict below is the same in all four modes: Production, shadow-assert, oracle with Production, and oracle with shadow-assert.

**DQ-13**

| Probe | What it tries | Result |
| --- | --- | --- |
| d1 | `let m = Pass(take Ex(change a)); a[0] = 5;`, then use `m` | SEM202 |
| d2 | A callee that both transfers and retains (`Keep(take View(a), change h)`), then writes `a` while `h` is live | SEM202 |
| d3 | The transferred borrow stored into an outer variable that outlives `a` | SEM202 "'a' goes out of scope" |
| d4 | The materialized result next to `change a` in the same call | SEM125 |
| d5b | Partial transfer: Take into a struct field (`Wrap1(take Ex(change a))`), read beside `View(a)` | SEM125 |
| d5c | The same shape with `View(b)` (valid twin) | accepted, 42 |
| d6b / d6c / d6d | A failing callee whose failure value carries the Take-transferred view | all three SEM351, raised at the callee PassF ("escapes into … a failure"), so the caller path is never reached |

**v-let**

| Probe | What it tries | Result |
| --- | --- | --- |
| l1 | Stored twice on different paths (`if n > 0 { q = P(take l2, local.AsSpan()); }`) | SEM351 "outlives 'local'" |
| l2 | Partial overwrite of a view field (`q.A = local.AsSpan()`) | SEM351 |
| l3 | A chain of moved locals holding a view of a local (`let r = q; return r;`) | SEM351 |
| l5b | Store inside a loop | SEM351 |
| l6 | Store chosen by a value `if` | SEM351 |
| l8 | Owner field overwritten with a scratch List, returned inside the region | SEM329 |
| l4 | A view of the moved local taken before the move (`let v = q.L.AsSpan()`) | accepted, 42 |
| l7 | A valid moved chain | accepted, 42 |

**Accepted cells:** all return 42 in all four modes.
- DQ-13 pins: dq13-take-transfer-then-look-valid, dq13-nested-take-transfer-valid.
- v-let pins: r4-wrap-local-then-return-valid, r4-wrap-take-param-local-then-return-valid, r4-wrap-outer-two-moved-fields-valid.
- Earlier cells: r4-wrap-outer-list-valid, rr15b, rr15d, both plus-chain cells, r4-direct-wrap ×2, r4-slot-described.
- My probes q9, l4, l7, d5c. q4 (round 2's false rejection) now runs 42.

**Earlier unsafe probes:** q1, q2b and q3 stay SEM358; q2c and q7 stay SEM329; q5, q6 and q8 stay SEM351. q2 is SEM124, a front-end error, so it is an invalid probe and not a finding.

**Invalid probes:** d5, d6, d7 and l5 failed in the front end (SEM202 "field assignment requires a mutable root", SEM174 fallible-Take disposition, SEM123). d5b, d6b–d6d and l5b replace them.

## Findings

- **P1:** none.
- **P2:** none.
- **P3-1 (not blocking; I did not check whether base 6383be76b behaves the same).**
  - **What:** a callee whose failure value carries a Take-transferred view is rejected at the callee (SEM351). An example is `PassF(take s: MutableSpan[u8], n): MutableSpan[u8] fails Bad`, where `Bad` is a view struct `{ S: MutableSpan[u8] }`.
  - **Effect:** the failure path of DQ-13 cannot be expressed today. The failure cell is checked only by construction, not by a probe that reaches the caller.
  - **Proposed fix:** if this callee is meant to be valid, add a census row for this false rejection of failure relations (it may belong to RESIDUALS's FR-03 failure-relation atom). Once it is accepted, pin d6b as a fail case.
- **P3-2:** l1, l2, l6, l8, d2 and d5b would be cheap extra pins for the two relaxations: the multi-store, partial-overwrite, scratch-field, retain-and-transfer and field-transfer cells.

## Evidence

- `pwsh ./tools/buk.ps1 build` and `grants` passed at 189b099b6, through machine.ps1 light slots only, with private `BUK_CACHE_DIR` and `BUK_CACHE_KEY_DIR`.
- `borrow-matrix.ps1 run` in all four modes:
  - **probes6** (39 cases):
    - ok in every mode: 34;
    - the same five non-ok in every mode, all invalid probes: d5, d6, l5 and q2 wrong-diagnostic, d7 false-rejection.
  - **probes7** (6 cases): 6 ok in every mode.
- Output folders, under `F:/Buk-worktrees/rev-repairs-1/.buk/product-workers/borrow-precision-repairs-001/reviewers/rev-repairs-1/`: `run6-*` and `run7-*` (one each for prod, shadow, oracle-shadow, oracle-prod).

## Limitations

- I did not rerun the writer's xUnit selection or count its TRX.
- I did not check job-count parity.
- The failure-carrying DQ-13 cell cannot be reached at the caller (P3-1).

Final identity addendum: treeIdentity b1c076d22ab47a43d06e7b8fdbc05e2f36388ee7
