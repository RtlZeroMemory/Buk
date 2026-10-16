# PARITY design note (T5.1)

**Owners.** `tools/borrow-matrix.ps1` stays the one owner of the case format, the plan, the
oracle and the classes. It gains the parity subset (`Get-ParitySubset`), a parity plan (each
subset case planned twice: `source-path` and `published-artifact`), and a parity judge that
pairs the two outcomes. The in-process `BorrowMatrixEngine` builds both entries unchanged;
`BorrowMatrixArtifact.build` is the source-free route (producer built, scratch source removed,
consumer admitted through `compilePublishedPackageSourceFree...`). No second pipeline.

**Data flow.** `parity` (full, on demand) and `parity-plan`/`parity-classify` (tests) →
plan.json entries `<id>@source-path` / `<id>@published-artifact` → engine outcome.json per entry →
judge: equal verdict signature (accepted with exit, rejected, internal) and the same ordered
diagnostic-ID list; the published side must record `sourceUnavailable = true`. A missing side,
a tool error, an internal error on either side, or a published side that never reached its
source-free stage fails closed (class `parity-divergence` or the existing class).

**Subset.** (a) every stored cross-package matrix pair (`main.buk` + `lib.buk` under
`tests/borrow-matrix`); (b) every generated library cell (B=library) of `triples`, seed 1;
(c) library-shaped corpus cases (definition under QUESTION; recommended: every single-file corpus
case with a non-empty `deps`, its consumer compiled against its dependencies' published `.bki`).
The published-artifact route is generalised to a case without `lib.buk` for (c).

**S3 sample (fixed in the spec).** All stored pairs, plus a base-commit-seeded draw from (b) and
(c); a case-count ceiling asserted by the test; wall time recorded, indicative.

**Negative control.** A fixture pair whose published producer is built from a variant library
lacking one relation fact the source library has; the test plans it, swaps the published side's
library before the build, and requires the judge to name the divergence and exit 1.

**Contracts from others.** Later facts (matrix rows L1–L6) arrive as stored pairs and corpus
cases; the subset picks them up by shape, so MERGE-BASE needs a rerun and recount only.

**Risks.** Cost of (c) (about 3,800 cases, two builds each): the full run goes through the heavy
slot. Divergences in non-borrow corpus cases are still findings. Path differences between the
modes are not compared (IDs only, per the spec).

**KILL plan.** Two failed approaches to the generalised published route → (c) is reported as a
shortfall with data, never narrowed silently.

**Evidence.** Runner selftest; `BorrowParityTests` (subset, sample, negative control) in
Production and shadow-assert; full run directory and report; `Slice=architecture`; `check`.
