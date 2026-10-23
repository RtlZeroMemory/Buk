# Member review RECHECK: BORROW-PRECISION-REPAIRS-001 (REPAIRS): precision-repairs soundness

**Verdict: clear.** I found no P1 or P2 in the delta f92764107..50fc463ec. The relaxed return authentication held against every counterexample I built, natively and in oracle builds, in both modes. The use-after-free I reported in round 1 is still accepted at this head, but it is the pre-existing BP-R199 defect, now fixed on another branch.

- **Member:** REPAIRS, recheck of the delta `f92764107..50fc463ec` (one commit, 50fc463ec, written by REPAIRS-W3).
- **Head:** 50fc463ec4b2f9f49aca480ad36ed771d28a8a03, branch `slice/borrow-precision-repairs-001`.
- **Tree:** f5270489e52b2698944d8a1600af7ffcaba80d65.
- **Model:** claude-opus-5-5 (medium), reviewer rev-repairs-1.
- **Lenses:** spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture.
- **Standards SHA-256 at the candidate:** the delta does not touch these files.
  - fsharp-code-standards.md: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
  - buk-code-standards.md: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
  - slice-review-policy.md: 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995
- **Worktrees:** I left both in place and removed neither.
  - `F:/Buk-worktrees/rev-repairs-1` is now detached at 50fc463ec.
  - `F:/Buk-worktrees/rev-repairs-1-base` is at 6383be76b.

## Verdict per rule change

| Change | Verdict | Basis |
| --- | --- | --- |
| `BorrowExports.returnedCallPaths` plus the second branch of `authenticatesReturnedLoan` | not weakening | It applies only when the returned value as a whole carries the loan, and it fails closed when no path is found. It collects every result relation whose source argument holds one of the loan's carriers, and every collected path must be authenticated by the function's own relation of the matching kind. An argument that names no place counts as holding the loan, which is stricter. Take transfers are `BackedBy` relations from a Take source (`RelationDescriptor.transfers`), so they are included. A scratch local or a callee local can never be a covered source, so such loans cannot be authenticated this way. |
| `BorrowForwarding.scalarBorrowedSource` skips arguments that Take moves into the result | not weakening | It only changes whether the call is read as exact. The escaping loan is still checked by `authenticateReturn` and by the scratch exit checks, and the probes below show they still reject. |

## Counterexample hunt

Every case below gives the same verdict in all four modes: Production, shadow-assert, oracle with Production, and oracle with shadow-assert.

| Probe | What it tests | Result |
| --- | --- | --- |
| q1 | A stated contract `[borrows(result.A, a)]` while `Mk(a, b)` also routes `b` into `result.B` (a partial path, view loans) | SEM358 in Outer |
| q2b | A stated contract `[borrows(result.A,a), backed_by(result.L,storage)]` that omits the Take transfer of `m` into `result.M`; the caller passes a List from scratch and keeps the result after the scratch block | SEM358 in Wrap |
| q2c | The same program with an inferred contract | SEM329 at the caller |
| q3 | A callee whose stated contract omits its real Take transfer, with the outer function returning a List from its own scratch region | SEM358 in P |
| q5 | A view of a local, routed into another result path | SEM351 "outlives 'local'" |
| q6 | A view of an owner local, through a Look call | SEM351 "outlives 'l'" |
| q7 | The caller passes scratch as `storage`, and the result outlives the scratch block | SEM329 |
| q8 | A moved owner that can carry a borrow (`List[Span]` holding views of a local array) | SEM351 "outlives 'local'" |
| q4 | The known false rejection, returning through a local (`let q = P(take l, a); return q;`) | still SEM351, as the writer recorded; no ICE |
| q2 | My first attempt at the partial-backing case | invalid probe: SEM124, field transfer from a single-field owner. q2b replaces it. |

- **Round-1 unsafe probes** are all still rejected: r1u1–r1u6, r3u1, r3u2, r4u1–r4u3.
- **Accepted probes** all run and return 42 in all four modes:
  - rr15b and rr15d;
  - both plus-chain cells;
  - r4-direct-wrap-outer-storage, -take-transfer-beside-view and r4-slot-described-take-transfer-scratch-use;
  - r4-wrap-outer-list-valid, which is new;
  - r1v1, r3v1, r3v2;
  - q9, which is new: a valid Wrap that moves two Lists into two result fields.
- **BP-R199 (out of surface):** v10 is still accepted at this head with exit -572662307 (0xDDDDDDDD). This is not a regression. It is fixed on borrow-core-checked-binary-001 (d5e3b37cf), and FINAL-INT merges that fix.

## Findings

- **P1:** none.
- **P2:** none. My round-1 P2 is closed. The residual is fixed and pinned as a run case at 42, with fail twins that carry locations:
  - r4-wrap-outer-list-scratch-caller: SEM329 @ 15:5;
  - r4u1: SEM329;
  - r4u2 and r4u3: SEM351.

  The record's owner analysis, a return-authentication reading rather than an inference gap, is consistent with what I see: SEM351 "outlives 'storage'" came from authentication. My round-1 owner guess (relation inference) was wrong.
- **P3-1:** `returnedCallPaths` (`BorrowExports.fs`, the new function before `authenticatesReturnedLoan`) lists result-relation kinds a second time, beside `authenticatedWhere` and `resolvedCall`'s lending readers. A shared "result relation → (target, source)" projection in `RelationDescriptor` would keep a single traversal (BA3). Not blocking.
- **P3-2:** q1, q2b and q9 would be useful partial-path pins: a stated contract that omits a view path, one that omits a Take transfer, and a valid case with two moved fields. Not blocking.
- **Round-1 P3s:** both closed. Row R1n now cites the E3 full snapshot, and r3u1 and r3u2 are pinned with locations.

## Evidence

- `pwsh ./tools/buk.ps1 build` and `grants` passed at 50fc463ec. I used machine.ps1 light slots only, with private `BUK_CACHE_DIR` and `BUK_CACHE_KEY_DIR`.
- `borrow-matrix.ps1 run` was run in all four modes:
  - `probes4` (33 cases): 31 ok in every mode; the other two are q2 (my invalid probe) and v10 (wrong code from BP-R199).
  - `probes5` (2 cases): 2 ok in every mode.
- Outputs are under `F:/Buk-worktrees/rev-repairs-1/.buk/product-workers/borrow-precision-repairs-001/reviewers/rev-repairs-1/` (`run4-*`, `run5-*`).

## Limitations

- I did not rerun the writer's focused xUnit selection (817 tests) or count its TRX.
- I did not check job-count parity.

Final identity addendum: treeIdentity f5270489e52b2698944d8a1600af7ffcaba80d65
