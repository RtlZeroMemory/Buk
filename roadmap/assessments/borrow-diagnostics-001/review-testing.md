# BORROW-DIAGNOSTICS-001 — independent tests and observable outcomes review

Reviewer: `/root/diagnostic_evidence`. Requested/configured model: `gpt-6.1-sol`, reasoning `xhigh`, context fork `none`. The backend runtime model identity is not exposed. One independent review round, including targeted rechecks of corrections. Lenses: **spec-alignment**, **strategic-maintainability**, **test-adequacy**.

**Disposition:** no confirmed blocker remains within this review surface. Strict store, focused and published-artifact comparisons pass. **Whole qualification remains refused for 33 explicitly owned residuals.** These statements have different scopes.

## Exact identities and method

Worktree: `F:/Buk-worktrees/borrow-diagnostics-001`.

| Record | Identity |
|---|---|
| Exact base | `08b34f0064101f3393547bc4c1659326fc80aba9` |
| Final reviewed assertion tree | `857e9959cf2017b7a8da86e7f0da4f6e9df4a413` |
| Final tracked content digest | `fe3025e118dff9d93ffbf571376cbd80ea2a141a7d6605286bc75c09b54cb0b6` |
| Final production test tree | `079cb55577f04cd270b838077d7c1a9b4ed0690d` |
| Header-corrected matrix tree | `809dd86f298eb5ae903e6c1622f6daf76b538229` |
| Final matrix compiler aggregate | `9bf7c95bc9a51405bcfdf44922c49d816c5033584fa807fa92a9f67fd83a7343` |

Production is unchanged across the last two tree transitions. The first changes two corpus headers; the second strengthens one related-span assertion. Matrix inputs are unchanged by the final assertion correction. Earlier passing evidence remains associated with its earlier identity; it is not relabeled as a final execution.

I read AGENTS/CONTEXT, the assigned prompt and PR contract, slice/manifest, diagnostic backlog, canonical ownership/borrow/callable/array/effect/source-origin contracts, ledgers and review standards. I independently inspected the base diff, source fixtures, phase facts, saved raw probes, TRX/log results, input hashes, complete comparisons and per-case dispositions. Store/focused rows exactly equal their final whole-snapshot rows, with unique IDs. No worktree edits, builds or test executions were performed by this reviewer; requested probes ran through the writer.

## Executed evidence

Paths below are relative to `.buk/reviews/borrow-diagnostics-001/` in the worktree.

| Evidence | Actual result |
|---|---|
| `final-batch-verified.log`, earlier tree `66c7d053…` | 6,244/6,244 passed; zero failures/skips |
| `presentation-focused-clear.log`, production tree `079cb555…` | 81/81 passed; zero failures/skips |
| `final-presentation-batch.log`, production tree `079cb555…` | 6,251 executed; 6,249 passed, two corpus-header failures, zero skips |
| `final-corpus-header-corrections-verified.log`, tree `809dd86f…` | The same two failing cases passed 2/2 after header-only correction; zero skips |
| `final-witness-assertion.log`, final tree `857e9959…` | Strengthened witness regression passed 1/1; zero skips; TRX `937d2f3f86534c2b83ef61c178816612` |
| Architecture, format, lock, scalar records | Architecture plus 46 rejection controls passed; formatting passed; ten locks current; generated scalars current |

This is an honest composite, **not one fully green final broad invocation**. Failed exploratory and no-match records remain failed evidence and were not used for clearance.

| Strict comparison | Cases / reviewed changes | Result |
|---|---:|---|
| `store-candidate/comparison.json` | 3,025 / 498 | complete/pass; zero problems |
| `focused-candidate/comparison.json` | 33 / 16 | complete/pass; zero problems |
| `comparison-artifact-qualified.json` | 2 / 1 | complete/pass; zero problems |
| `comparison-whole-qualified.json` | 3,209 / 543 | incomplete/fail; 33 problems |

The store has 2,927 `ok`, 57 `unsupported`, 41 `known-failure`. Focused cases are 13 accepted programs actually returning 42 and 20 expected rejections. Whole results are 3,075 `ok`, 60 `unsupported`, 41 `known-failure`, 25 `false-rejection`, seven `wrong-diagnostic`, one `internal-error`. The observational whole comparison is complete with zero comparison problems; its `passed=false` is not qualification clearance.

## Three-lens findings

**Spec-alignment:** exact base/candidate inputs preserve admission, runtime outputs and ordered diagnostic IDs/counts except four authorized HIR027-to-SEM207 repairs: existing ce01/i01 and their two new paired source fixtures. All remain rejected. I inspected the detailed field changes, including sibling SEM201/351/354/358 and mixed SEM207/095 cases. No unexplained acceptance or runtime change remains.

**Strategic-maintainability:** corrections use canonical conflict, passing, call-origin and effect owners. They do not introduce alternate admission routes, weaker HIR verification or fixture-specific compiler behavior. The temporary extra source-local mechanism was removed after tracing the actual facts.

**Test-adequacy:** exact primary and related ranges replace weak suffix checks; negatives cover retained loans, retiring Take, bound child values, unknown source places and last-rejection preservation. Runtime neighbors establish real acceptance/output. Genuine CapsuleChains publication deletes producer and first-consumer source before importing the bad consumer. The malformed HIR fixture still independently rejects HIR027 (`tests/Buk.Tests/BindingHirTests.fs:134`).

| Resolved finding / owning location | Expected and observed after repair |
|---|---|
| `BorrowArguments.fs:556`; SEM125 advice | Hoist advice requires an actual computation and canonical conflict removal. Surviving created loans, explicit retiring Take and an already bound child receive no false hoist advice; corresponding negatives pass. |
| `MirSourceDiagnostics.fs:262`; SEM202 witnesses | A current-operation loan is not a later borrower. The exact array probe has Issue=Use=Conflict; the final regression forbids every related write span and preserves `v.Value` as the later use. Distinct real borrowers remain represented. |
| `MirSourceDiagnostics.fs:433`; SEM356 origin | One genuine-origin fallback supplies range/file/unavailable-span decision consistently. The source-free consumer contract is located exactly; genuinely unlocated forwarded conformance retains the truthful limitation note. |
| `FunctionSummaries.fs:846`; SmallList cleanup cause | Allocation-free SmallList operations say they lack a compiler `noalloc` proof, without asserting allocation or panic. Canonical effects control panic wording. Conservative admission remains owned by `FunctionSummaries.effectSafeCore`. |
| `BorrowDiagnosticTests.fs:313`; SEM202 grouping | Unknown semantic roots remain distinct; duplicate identical facts collapse. Existing diagnostic-count fixtures and last-rejection checks pass. No SEM202 corpus oracle was swept. |
| `BorrowDiagnosticTests.fs:223`; contract/coercion assertions | Six contract cases and coercion cases pin genuine member/expression bounds and meaningful related declarations; result, retention and access dimensions remain distinct. |

## Remaining qualification ownership and limits

Confirmed **slice-surface blockers: none**. Optional suggestions: none.

Whole qualification blockers remain the 32 historical disagreements in `roadmap/assessments/borrow-evidence-001/historical-probe-owners.json`, plus i18's existing LLVM `sizeOf` KeyNotFound/CMP001 under BORROW-QUALIFICATION-001. Their source/oracle/outcome discrepancies are retained with explicit owners, including View-write, failure-payload relations, precision, modernization and nested cleanup. Narrow strict passes do not clear them.

Compilation and runtime 42 do not establish exactly-once cleanup/free counts; no such instrumentation or claim is present. No Linux, fresh-process whole-matrix or unexecuted suite result is inferred.

Independently verified standard SHA256s: F# `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`; Buk `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`; Std `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`.
