# BORROW-RELATION-COMPLETION-001 architecture review

**CLEAR.** Confirmed blockers: none outstanding. Optional improvements: none required.

Reviewer: GPT-6.1 Sol, independent agent `/root/architecture_review`. Base: `6bf9876e04b06ff6e129b183cb1d33b5995abfc1`. Reviewed execution tree: `fc8747987a5598e3e481c901e5d0df879ad99418`, plus subsequent `tests/Buk.Tests/CompilerCliTests.fs` SHA256 `05d2570178436e741af5df055779bb35207e5cfbca8f2e2728945d89cdc59558`. Read-only review: no builds, tests, compiler probes or repository mutations; report edits remained outside the worktree. Applied ponytail's existing-owner/root-cause guidance.

## Specification alignment

Read the supplied workflow/prompt contracts, AGENTS/CONTEXT, slice/census, BA1/EL1/RE3/BF-G10R2, borrowing/ownership/callables/arrays/source ergonomics, relevant ledgers/architecture, borrow-solver schedule and strategic-fix/review rules.

Body inference and generic completion share `MirRelationInference.lendsShared`. Concrete bodies use canonical concrete Copy classification; applications use the current template's Copy bound and substituted type. Only resolved, nonempty, entirely read-only descriptor/view-struct paths qualify. Copy retains shared payload authority and backing; Change slot authority does not strengthen it. Precise carried field sources remain explicit; writable/unknown payloads are not downgraded.

BorrowClassifier is the shared binder/HIR/MIR type-view owner. The replacement held-payload walk visits every sibling, known storage payload and nonzero array element, preserves writable unions/generic unknowns and terminates recursive graphs with fresh root-local state. Hidden callable/erased captures retain their existing separate contract. IntoIter transfers owner dependencies under BF-ITER; ordinary storage-derived views still cannot escape a destroyed Take owner.

The BA1 refinement remains in BoundaryRelations: an unused shared ceiling is removed only for a covered, nonempty whole-path Take transfer with no actual overlapping lending atom. Other dependencies/guarantees remain compared. BorrowExports.preciseSource/statedCovers/weakensSource and unavailable/Verified-contract rejection are preserved.

## Strategic maintainability and corrections

MirSummaryScheduler remains the sole SCC/application producer; MirRelationInference remains the body-origin owner. SharedCopyTypes is catalog-local immutable data. Scheduling, phase admission, memo keys, normalization budgets, proof receipts and ID allocation are unchanged. The superseded held walk is removed; no parallel policy, primitive, shim, dependency or allowance is added.

The gate correction keeps the sole concrete Copy-bound construction in MirFacts.concreteCopyBound. concreteCopyQuery and copyQueries share completeRootQueries; caches remain invocation-local and publish only complete root answers, preserving miss cycle/work bounds. originMode retains its explicit conversion arm and original two IR fallback arms. `inferFrom` shrinks from 1,383 to 1,382 lines. The extracted carriedFacts mapping uses the existing inPlaceSources owner. All five production headers, the BorrowClassifier overview and the corrected canonical P3c paragraph are accurate.

## Test adequacy and inspected evidence

Inspected real RR14/15a reads, old/new-source conflicts, both two-source selections, last-use reuse, exclusive Copy refusal, recursion, projection and owner-escape controls; classifier unknown/zero/writable/recursive boundaries; malformed transfer/refinement neighbors; and existing fixed-point, exhaustion, forged-summary and application invalidation fixtures.

Artifact-only consumption deletes producer source, reads published .bki, separately checks copied/old/new values and executes 85, with backing/Copy negatives. Box/List native tests observe live referent backing and exactly one final referent/carrier release, with zero duplicate/error/semantic-cleanup counts. Changed-input tests compare fresh/retained current results; the added unchanged-caller discriminator confirms retained proof hits, changes only Choose's source and requires matching fresh/retained SEM202.

Independently inspected hash-matching final TRX: **6,044/6,044 passed, zero skipped**, including both corrected gates, boundary-return, artifact-only and Box/List native tests. The discriminator's focused TRX passes **1/1, zero skipped**. `final-architecture.json` records architecture passed. Independently compared all **3,109** complete snapshot records: **17 changes**, **3,092 unchanged**, no added/missing IDs. Changes comprise nine intended acceptances, six invalid cases reaching expected borrow diagnostics and two explanation changes. No lost acceptance or new internal/tool outcome appears. Store: **2,925** records, **2,825 ok / 57 unsupported / 43 known failures**, every error/wrong-code/stale class zero.

Owner-approved follow-ups stay explicit: BORROW-OPAQUE-ADMISSION-001 retains both MIR062 marks; BORROW-BOX-ELEMENT-ACCESS-001 retains the fixed-array identity acceptance and SEM039/SEM149/SEM150 residues. No fixed-array payload-read or native reclaim qualification is claimed.

Individual lenses: `spec-alignment`, `strategic-maintainability`, `test-adequacy`; assigned collective lens: `architecture`.

Standards read, applied and re-hashed:

- `development/buk-code-standards.md`: SHA256 `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`.
- `development/buk-stdlib-code-standards.md`: SHA256 `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`.
- `development/fsharp-code-standards.md`: SHA256 `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`.

Buk fixtures preserve visible change/take and explicit storage. Production Std source/APIs are unchanged, so Std numeric/public-surface migration requirements are not exercised. The writer's zero-warning build supplies FS1182 evidence; this reviewer did not re-execute it.
