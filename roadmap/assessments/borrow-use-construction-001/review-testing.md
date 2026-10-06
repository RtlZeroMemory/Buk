# BORROW-USE-CONSTRUCTION-001 independent outcome review

Reviewer: GPT-6.1 Sol, Codex agent `/root/use_outcomes_review`.
Reviewed worktree: `F:/Buk-worktrees/borrow-use-construction-001` (read-only).
Base: `50b2396920a1473db36e40fa15c11174cfd71b37`.
Final correction head: `a935cbe85707ee76079a0a50e244b5eb0818e8b1`.
Final correction treeIdentity: `12d41fac431248eeb347f3eb716b6505437bac03`.
Candidate trackedContentDigest: `581827fd25c08e41c923e7771127df6cb18dfe1bb5a2f21afb9b7fb02760debf`.
Final compilerSha256: `59468f2127e0afea9981702dfd21f84f7a5e34284f83e0b1c2b215dd8a2849cb`, in-process, captured at the final head with sourceChanges=false.
The initial review covered head `aefe45aa1ee3be131cad6138381e3b106de5c1dc`, tree `3f9cd5a9bc8d81196ab57dfd909f25c46712fbd6`; the subsequent review covers its correction and immediate consequences. No clearance is inferred from another reviewer.

## Result

Clear within this bounded slice: no unresolved confirmed code or evidence blocker within this surface. The final bounded batch, strict unchanged store and every exact-input assigned/supplement/artifact comparison were inspected and pass. The preserved whole comparison is explicitly failed and incomplete for the one g6a input migration and unchanged historical failures; this report does not claim a green whole qualification.

## Required standards and scope

Read/applied and SHA256-hashed in the reviewed worktree:

| Standard | SHA256 |
| --- | --- |
| `development/buk-code-standards.md` | `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` |
| `development/buk-stdlib-code-standards.md` | `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30` |
| `development/fsharp-code-standards.md` | `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` |

Read AGENTS/CONTEXT, the exact slice/assignment/PR contract, the ownership/control-patterns/failure/source-ergonomics owners, relevant capability/architecture rows, greenfield rules, testing strategy and review language policy. Applied `spec-alignment`, `strategic-maintainability`, `test-adequacy`, `correctness` and `buk-source-ergonomics` lenses. Std production source is unchanged, so its numeric/public-resource rules are not newly exercised. Test fixture literals and authenticated test-kernel declarations are not new production Std APIs.

## Independent contract and implementation assessment

Ownership requires acquisition before arming, one static cleanup registration, visible consuming transfer/disarm and preserved Shared/Weak claims. Typed failure and Panic clean armed owners; failed initialization arms nothing; Trap runs no cleanup. Match subject/guard observations and Copy component reads do not become the returned owner. Raw aliases of existing MustDrop owners are not fresh acquisition.

The initial fresh-product/match HIR cases were valid compositions rejected by the old shallow freshness classification. The repaired HIR checker composes freshness over aggregate components and selected arm results while preserving independent expression/ownership verification. `BodyBinding.bindArmResult` routes an active-use local through ordinary transfer rules, yielding SEM120 instead of an internal HIR047. Pattern-owned results and explicit consuming-call arms retain their existing accepted behavior.

The subject boundary was independently raised during this review. Expected: an observed whole/scalar/guard subject with fresh result yields 142 and two Handle cleanups. Actual before correction: SEM171 on both base and the initial candidate, before the HIR subject restriction could be reached. The repaired owner is `src/Buk.Semantics/Binding/BoundFlow.fs:595`, with freshness composition at `src/Buk.Semantics/Hir/HirExpressionVerification.fs:81`. It classifies only result ownership, skips proven Copy components and uses the existing creating/consuming operation cases at their shared owner. The duplicated top-level Use primitive exemption was deleted. The HIR check uses the existing `CopyBoundTypes`-aware disposition query. Permanent owner/scalar/guard-subject and Copy-field regressions plus the native trace22/count2 rows now pass. These are bounded owner repairs; no new intrinsic, compatibility route, fabricated cleanup fact or weakened cleanup verifier was found.

The final scoped correction uses `BoundOperation.unaryEffect = PrimitiveEffect.ClaimCount`, whose owner independently contains exactly Retain/Downgrade/Upgrade, rather than respelling those operations. The gate ratchets shrink BodyBinding structural spellings 13 to 10 and catch-all allowance 9 to 8; neither widens admission. The g6a catch-handler-yields-local body still returns armed a without consuming transfer. SEM120 at that raw arm is the appropriate earlier ordinary-transfer rejection, replacing the later SEM171 freshness diagnostic. Its matrix/corpus expectations alone changed; original bytes are preserved, and both bodies were independently checked unchanged from `module Main;` onward. The exact new-header base supplement still rejects SEM171. This is a rejected-to-rejected diagnostic/oracle migration, not new acceptance.

## Source and native assertion matrix

The complete original n10/p23/wildcard bodies were read. Original and permanent source SHA256 values match `tests/borrow-matrix/use-construction/provenance.json`; their copied input identities match the qualification records. Permanent source retains original liveness logic.

| Case | Required and observed focused result |
| --- | --- |
| Original nested product n10 | exit 42; Outer/Handle trace 1212, four cleanups |
| Original p23 true branch | exit 142; one Handle cleanup, trace 2 |
| p23 false neighbor | exit 107; one Handle cleanup, trace 2 |
| Failed initializer | exit 107; only prior Handle cleanup, trace 2; failed r not cleaned |
| Whole/scalar/guard subject and Copy-field + Retain neighbors | exit 142; trace 22, two Handle cleanups |
| Selected initializer Panic | native final-reclaim oracle exit 42 only after trace 2/count 1 and one allocation/free |
| Selected initializer Trap | nonzero native termination excluding cleanup-marker exit 44 |
| Direct/wildcard/nested raw active-use returns | located SEM120 with explicit take advice |
| Consuming-call arm and consuming binding-pattern neighbors | preserve exit 42 acceptance |
| Generic source and source-free consumer | exit 149, exercising true and false generic branches and original liveness checks |

The counter theory in `tests/Buk.Tests/FfiTests.fs:51` authenticates canonical Option via the existing test-kernel authority route. It inserts hooks into the exact Handle/Outer cleanup bodies and checks the original outcome before accepting the native counter result. Its allocator permits exactly one allocation and one final reclaim and rejects duplicate/foreign frees. This establishes observed role counts/order, final backing balance, and the original Shared/Weak liveness oracles. Panic checks balance at final reclaim; Trap deliberately asserts absence of the Handle cleanup marker without a reclaim promise.

The permanent wildcard corpus oracle checks SEM120 at 17:79. The captured nested diagnostic is located at the raw inner h. The source owner is `src/Buk.Semantics/Binding/BodyBinding.fs:9592`. `tests/Buk.Tests/ResourceConstructionTests.fs:87` starts from admitted HIR and replaces aggregate/match results with raw owner aliases, requiring HIR004. Its match seed includes an observed resource subject and guard. A second valid seed removes both consuming call passes/disarms and still requires exactly HIR047 active cleanup owner escapes return at line 128. These controls exercise independent admission, not an arbitrary failure.

## Observed evidence and limits

Read saved writer execution results; this reviewer ran no builds/tests and wrote only this report outside the worktree. Read-only commands included `git diff/show/status/log`, `rg`, source/JSON/TRX reads and SHA256 checks.

`claim-correction-focused.log` records 92/92 passed, zero skipped. Its TRX independently contains ten passed native counter rows and the three passed malformed-HIR rows. Earlier failed fixture/type-inference runs remain failed history and are superseded by the corrected focused run; they are not counted as green evidence.

The preserved own base compiler digest is `db74002374bae31608ffc73ca13ab3305839b649ef6845ec62840465caf8404e`; all eight copied compiler assembly hashes were independently checked against the captured identity. Own base-whole has 3221 inputs (3084 ok, 60 unsupported, 41 known failures, 25 false rejections, seven wrong diagnostics, four internal errors). It contains historical3218 plus the exact original3. Qualification's compiler digest differs, so its snapshot is reference evidence; the slice correctly uses its own exact-base run.

The earlier eleven-case base supplement remains preserved, including two originally unsupported SEM118 probe spellings. The separate exact-current-input baseline has ten cases, seven internal errors and three already-correct neighbors. Initial comparisons remain observational (`passed:false`, unreviewed dispositions) and are superseded by the final reviewed comparisons below. The subject3 and Copy-field1 supplements independently reproduce SEM171 on the saved base compiler. The g6a new-header supplement preserves its new input identity against that same immutable compiler, while the whole baseline and saved original matrix/corpus bytes retain their old identities.

Final evidence root: `F:/Buk-worktrees/borrow-use-construction-001/.buk/reviews/borrow-use-construction-001/`. Each comparison JSON and embedded exact-input disposition was inspected independently; the summary alone was not used for clearance.

| Qualified comparison | Cases | Reviewed differences | Problems | Result |
| --- | ---: | ---: | ---: | --- |
| `compare-store` unchanged inputs | 3033 | 0 | 0 | pass |
| `compare-assigned` exact original permanent inputs | 10 | 7 | 0 | pass |
| `compare-subjects` | 3 | 3 | 0 | pass |
| `compare-copy` | 1 | 1 | 0 | pass |
| `compare-oracle` exact new-header g6a input | 1 | 1 | 0 | pass |
| `final-artifact` | 1 | 1 | 0 | pass |
| `compare-whole` preserved original scope | 3221 | 3 | 35 | refused/failed; complete=false |

All seven assigned changes have matching before/after record hashes, exactInput=true and reviewed=true: generic source to accepted149, failed initializer to accepted107, p23 false to accepted107, n10 to accepted42, p23 original to accepted142, nested raw use to SEM120 at 16:100, and original wildcard to SEM120 at 16:79. The explicit consuming-call arm, consuming binding-pattern and direct-negative neighbors were already correct and stay unchanged. Subject3 and Copy-field1 become accepted142. The new-header g6a remains rejected, changing SEM171 to located SEM120 at 7:59. The artifact changes genuine producer-stage failure to consumer-stage accepted149. No reviewed disposition turns a raw owner alias into acceptance.

The whole comparison reviews only its three unchanged-input original additions. It explicitly reports the g6a input/mode migration twice (scope and case refusal), plus the same 33 historical failures: 25 false rejections, seven wrong diagnostics and one i18 internal error. Its complete=false and passed=false are preserved, with no metadata rebase/merge. The final whole capture itself contains 3235 cases: 3101 ok, 60 unsupported, 41 known failures, 25 false rejections, seven wrong diagnostics and one internal error. Exact current-input comparisons supply the additional fourteen source rows separately; this does not relabel the historical whole qualification green.

`F:/Buk-worktrees/borrow-use-construction-001-scratch/final-corrected-run.log` records build pass, the bounded test filter 5800/5800 pass with zero skipped, store3048 pass (2950 ok, 57 unsupported, 41 known failures), and format pass. The first final ladder's 5797 passes/three failures, store wrong diagnostic and formatter process crash remain preserved failed history; the final correction supersedes them. Final truth, locks, scalars and sourcearchitecture logs pass. The corrected run later stops on the default whitespace check; that failure is recorded separately below and does not change the completed runtime evidence.

Final snapshots independently name compiler59468f… at the frozen head. Runner revision `61e1088725fdc4dc04ea506d08cb062e44cf7ec48a157d3d7b5036339d714aa4`, generator revision `b91d8505aa6dcec74d2bb4fad1ba10b452e4fbbaf867ac16c781cb6db886625b`, and library input `5efbf472299413916c5f01544d97bccea5d3de7001e5ffdefbd5d2c4ee24a4c3` are unchanged from base. Artifact driver identities are unchanged: `BorrowMatrixArtifact.fs` `266adcdc795584d174556793fce86590f49fb35726baed2f923ed2677787c900`, `BorrowMatrixToolTests.fs` `4ba748f7b8b3277383e799e1519d867dfff09372c238d674918eabbad495d219`. Final engineBinary SHA256 is `991b3dc475e7a4fed0bf603787d110ad12a4b37314e4d7aaea3713fbf6be5862`.

The artifact driver was read independently: it copies published BKI/object bytes, removes producer source/manifests, then invokes `compilePublishedPackageSourceFree`. Final artifact execution records consumer stage, sourceUnavailable=true, consumerImportReached=true, consumer object `405d36c58b011914a1811055b533df31b8a380ff327da6f3474850da35c1b45b` and exit149. This is genuine source-free generic execution.

Default base-to-head `git diff --check` refuses 22 new blank lines at EOF in byte-preserved original/derived source copies, as saved in `final-diff.log`. The separately saved `final-diff-preserved-inputs.log` is empty. This reviewer independently ran the read-only bounded check with only `core.whitespace=-blank-at-eof`: exit0, empty output. Other whitespace checks remain enabled. Retaining the copied bytes preserves the exact provenance/baseline identities; the default check is not reported as passed.

No full suite or generated triples were launched. Native evidence is on the admitted Windows host, not cross-platform qualification. The normal counter pool is not poisoned after free and does not timestamp every intermediate lifetime event; the report claims its explicit counts/order/liveness, not exhaustive use-after-free proof. No further boundary test is required for the bounded repair on the inspected evidence.

The post-execution assessment README was spot-checked against these independently inspected records. Its outcome counts, comparison/refusal split, native limitations, exact executed head/tree/compiler identities and preserved failed history agree with the evidence. Documentary assembly does not constitute a new compiler execution.

## Blockers and optional notes

Confirmed blockers: none within the bounded slice after correction and final evidence review. No missing regression was found for the repaired invariant; the counter limitations above bound the claim.

Optional existing-tool follow-up: `tools/borrow-matrix.ps1:1027` rejects a saved-run reclassification when both identities say in-process but their compiler directory strings differ only by a trailing separator. The preserved first-ladder `store-classification.log`, `engine.json` and `execution-identity.json` confirm those values; the GetFullPath equality still preserves that difference. This command was refused before rewriting reports. The original plan/results remain preserved, and required fresh store/snapshot reports are unaffected. No new compiler or tooling change is requested for this slice.
