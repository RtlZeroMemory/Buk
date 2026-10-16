# BP-R128 comparison: explain borrow's producer, old versus new

Ruling BP-R128 lets EXPLAIN migrate the conflict half of the t3-7, t4-11d and t4-5 (t3-7 group)
perf-parity goldens to the one producer `MirAdmission.semanticGenericRejectionsWithWork`, on
condition of a per-case semantic comparison (rejected, codes, order), unchanged admission and no
verdict move. This folder is that comparison.

## How it ran (2026-10-17)

- Harness: `ExplainParityCompare.old.fs.txt` and `.new.fs.txt` (one-off test class
  `Category=ExplainParityCompare`; not part of the tree). For every t3-7 corpus row (100) and every
  t4-11d corpus and generated row (123) it writes: group, case, SHA-256 of the build's admission
  (`session.InstantiatedMir()`, or `Pipeline.instantiate` for generated bodies; `ok` when accepted),
  whether the producer rejects, and the producer's diagnostic codes in its order.
- Old: temporary worktree `F:/Buk-worktrees/explain-compare-old-tmp` at `2a116dd87` (WITNESS merged,
  before the producer switch) with the old harness added to `Buk.Tests.fsproj`;
  `BUK_EXPLAIN_COMPARE_OUT=<this folder>/compare-old.tsv pwsh ./tools/buk.ps1 test -Filter Category=ExplainParityCompare`.
- New: branch head `653e4bbbe` with the new harness, the same command writing `compare-new.tsv`.
- `python compare.py` prints the result below.

## Result

| Check | Result |
| --- | --- |
| Cases | 223 (100 t3-7, 120 t4-11d corpus, 3 generated) |
| Build admission hash differences | **0** (no verdict moves) |
| Explain rejects a program the build accepts | 0 old, 0 new |
| Explained rejections lost | 0 |
| Newly explained rejections | 93 |
| Codes changed where both rejected | 2 |
| New head code = the case's `expect-error` | 115 of 115 SemanticGeneric-stage rejections |
| Rejected before SemanticGeneric (MirGeneric fails) | 15, identical old and new |

## Every difference explained

- **93 newly explained rejections.** The old producer re-solved only boundary borrow conflicts
  (`boundaryConflicts`), so a program the build rejects at SemanticGeneric for another source
  violation (SEM125 argument conflicts, SEM351 escapes, SEM356, SEM359) had an empty explanation.
  The new producer returns the build's own SemanticGeneric rejections, so each of these programs is
  explained by exactly the diagnostic the build reports (its `expect-error`). The build verdict of
  every one is unchanged (admission hashes equal) and every one is a `fail/` corpus case.
- **2 changed code lists** (`carried-loan-callee-mutview-target`, `g2a-rr10f-closure-in-struct-returned`):
  old `SEM202`, new `SEM351,SEM202`. The build reports SEM351 (both cases' `expect-error`, G12);
  the old re-solve saw only the SEM202 boundary conflict. The new list is every rejection of the
  reported class in DS1 order, head first.
- Every other case has identical rejected flags and identical codes in identical order.
