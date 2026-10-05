# Architecture review — BORROW-OPAQUE-ADMISSION-001

Reviewer: GPT-6.1 Sol, `/root/architecture_review`, read-only architecture and code-standards review.
Base: cb8b4891735f9141e6fdc45da104b3572bfddeb2.
Reviewed frozen execution treeIdentity: 66aa7e101af95def3e6b40bb823e3c4dff5d9acf.
Tracked digest: 1f432a232bfdc129011c6e094187da030674165cfb45891f5bde524063343deb.
Patch identity: 820e0f22e32b3af78d579443a0c9b1f727bd3a9e8b160139acb5a790f0b9093b.

Verdict: clear. Source ownership, code standards and final executed evidence support the bounded repair. No unresolved confirmed findings. Documentary-only publication follow-ups preserve this execution binding.

## Confirmed blockers

None remain. The initial new guarded-IR catch-all in BorrowExports.irreducibleWitness/returns was confirmed against FactProducerScan.catchAlls and its unchanged core allowlist. The writer removed that match and passed the existing verifyResultContract/returned block selection into the helper. Reinspection confirms there is one selector, the other use remains IsEmpty, and no allowlist expansion occurred.

## Spec alignment

Applied the slice, manifest, assigned Sol prompt/PR contract, AGENTS/CONTEXT, borrowing.md boundary algebra, types.md opaque/backing rules, BA1/BA6 and EL1/RE3. The existing public algebra rejects shared and exclusive access on one public result path; body-bearing declarations must infer a reducible public summary. SEM410 records unsupported producer admission, not new mixed-authority support. Historical accept-42/SEM202 expectations remain explicit comments.

InferredBorrowOrigin owns typed normalization: homogeneous Look/Change remain admitted; mixed Look/Change produces MixedBorrowAuthorities; Take/other unavailable normalization remains Ok None. MirRelationInference first checks strict completeness of every return and convergence, then projects public paths and invokes that owner. MirSummaryScheduler distinguishes Ok None templates from known Error; known irreducibility cannot become a verified empty template result. BorrowExports independently re-infers against admitted calls, permitting located IrreducibleResultRelation only for Unavailable/Explicit state. Forged Verified contracts are rejected by MirSummaryScheduler.verifyVerified before source remapping, and missing state-table coverage remains MIR062. Descriptor.create admission is unchanged. MirSourceDiagnostics maps the typed rule, never MIR062 text, to Unsupported SEM410 with return-point/function fallback and public-path text.

## Strategic maintainability

One normalization owner, one MIR inference route, existing scheduler and export admission owners. No syntax/name-specific opaque branch, second verifier, hidden-field publication, descriptor weakening, new primitive, mutable shared fact/cache, ID allocation or project-order change. Removed unused inferWithCatalog wrapper; callers use the existing owner-backing path. The typed failure does not confer admitted construction rights. Source maps retain the existing terminator location mechanism. Generic, explicit/stated, nested visible-path and static callable paths were inspected. Production headers remain accurate about ownership; new local comments explain strict completeness and the join witness. BorrowExports functions stay below the 150/60 ceilings; allowlisted inferFrom shrinks, and no allowlist changed.

## Test adequacy

Read the complete base-to-working-tree production/test diff and all added files, including 15 matrix programs, 17 corpus programs, slice and manifest. Corpus bodies match their matrix/direct-seed counterparts after metadata. Positive shared/exclusive opaque and field-visible programs read distinct 42/1 inputs and require exit 43; live shared backing writes and exclusive backing writes/reads require SEM202. Generic, stated relation, nested opaque path and callable coercion producer cases require SEM410. The parameter-only callable remains separately accepted; its run result is only an admission control, not invocation evidence.

The artifact test physically deletes source, compiles and links the published consumer, observes exit 43, and checks both backing write conflicts. Its separate mixed library build requires single located Unsupported SEM410 naming Make, so it does not pretend a refused producer yielded a consumer artifact. Direct seed tests require a range containing return and repair advice. The normalization unit test distinguishes known mix from a Take mixture. Existing descriptor malformed-input, forged Verified-summary and missing/Unavailable projection table fixtures were inspected; independent admission stays intact.

Read final writer evidence directly: final-tests.json records 6,095/6,095 passed and zero skipped from this worktree assembly. Its passed-test list includes core/other catch-all gates, borrow size gate, exact located SEM410 seeds, artifact-only backing/native test, malformed descriptor, forged Verified and missing/Unavailable projection controls. architecture.json is passed. store/report.md and evidence-draft.json record 2,965 cases: 2,868 ok, 56 unsupported, 41 known failures, and zero wrong-code, false-rejection, wrong-diagnostic, internal/tool error or stale marks. The full comparison has matching 3,149 ID sets: six internal-to-located Unsupported SEM410 producer transitions and 3,143 identical records; no acceptance gain/loss. The nested case names result.Hidden; the remaining five name result. Comparison exit 1 is deliberately inspected differences, not a green comparison assertion. Existing ce01/i01 HIR027, i18/no-Std CMP001 and callable-thunk LNK006 remain explicit separate-owner nonclaims.

The base compiler digest is d818166c859c688d983b4e53a3ef5ce150ef6d9d6cdf50d80be2edaea6239807; final candidate compiler digest is c28fef9899262d4c97d5cc11ff4d598843e332b33f34c5beecf1ba89595acba5. The 3,134-record base plus 15 additions and two exact-input replacements forms the 3,149-record comparison baseline. Nine retained source copies match; normal scratch cleanup is disclosed and absent copies are not claimed as byte-comparison proof. All 42 recorded production/test source hashes independently match current files; post-execution treeIdentity matches the reviewed tree. No build, test, matrix or scratch execution was performed by this reviewer. Commands were read-only git diff/status, Get-Content/Get-FileHash, rg searches and file-content comparisons. Inspected the narrow documentary follow-up: assessment README.md/evidence.json, language-capabilities.json and BORROW-FIX-ROUND-001.md. The assessment reports the executed identities, six producer-only changes, retained internal outcomes and unsupported public extension accurately. All three new evidence IDs are attached only to lang.borrow-core; its validated state is unchanged and no evidence was removed. The backlog adds one implemented-in-this-PR admission row after the historical G2B3 disposition. Nine retained-copy metadata/prose agree. These documentary-only additions preserve the execution binding; copying finalized reports and completing truth/whitespace checks remain publication bookkeeping for the writer.
## Optional improvements

Add a narrowly targeted invalid-state fixture for one resolved mixed return plus one unresolved return, asserting internal MIR062 rather than SEM410, and a forged Verified mixed template fixture. Existing checks and static ordering support the invariant, but these would directly protect the new known-versus-unresolved distinction. Repair owner: existing SummaryProductionTests/independent MIR admission fixture; no production change implied.

## Standards

- development/fsharp-code-standards.md applied; SHA256 8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a.
- development/buk-code-standards.md applied to added/changed Buk and embedded source; SHA256 2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205.
- development/buk-stdlib-code-standards.md: non-applicable to implementation, no Std source edits; recorded SHA256 c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30.
- development/greenfield-rules.md, review-language-policy.md and slice-review-policy.md applied.

Mandatory individual lenses: spec-alignment, strategic-maintainability, test-adequacy. Collective surfaces covered here: architecture, correctness, buk-source-ergonomics. This report does not infer clearance from another reviewer.
