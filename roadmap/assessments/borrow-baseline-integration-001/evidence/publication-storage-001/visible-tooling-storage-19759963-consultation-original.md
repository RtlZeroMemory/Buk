What this change does: The isolated Oracle publication history stores four authentic libLLVM.dll evidence images through standard Git LFS. It preserves the original 54-commit history in a verified Git bundle and retains historical execution identities and reports without rewriting them.

Reviewer: visible tooling reviewer chat 01a1376a-8801-7bc3-b635-e8b4abb880bd, gpt-6.1-sol, xhigh. Model and effort were verified from this chat's own turn_context metadata. Date: 2026-10-14 (Asia/Tbilisi). Surface: preliminary Oracle evidence storage, recovery and evidence integrity. Individual lenses applied: spec-alignment, strategic-maintainability, test-adequacy.

This is an independent, read-only preliminary consultation. It supplies no final review or review-round credit, Sprint READY, S3 receipt, publication clearance, compiler verdict claim or semantic ratification. I own no source worktree and started no subagent or writer conversation.

The exact frozen objects reviewed were:

| Object | Identity |
| --- | --- |
| Original Oracle commit | c00aee7275ff13c7e6694911c4e8982a4d905496 |
| Original Oracle tree | 8d44331ca0e6f61b0c9b5ef380bb9c0ef05dda39 |
| Publication commit | 19759963c1d3189ea3e4e03ee0ade9801386def1 |
| Publication tree | b19b652c30abc124c6a3304c03b4c0017f7bc49b |
| Authentic unchanged base | f542889c50698bcf42873b74bb2dd5ba39918eeb |

Original repository: C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-oracle-001.
Publication repository: C:/Users/k3nig/.codex/worktrees/ae84/Buk/.buk/orchestration/2026-10-13/borrow-baseline-001/execution/publication-storage/oracle-lfs-publication-c00aee72.
Proof directory: the publication repository's parent.

**Confirmed findings: none within this preliminary storage scope.**

The following results come from my own successful Git reads and hashes, rather than treating the coordinator's report as clearance:

- The CSV has exactly 54 original/publication pairs, with unique keys and values. Its domains equal the complete original and publication commit sets above the authentic base. The original head maps to the exact publication head.
- All 54 mapped commits preserve ordered parent edges. Every unchanged external parent remains its original object; the base is an ancestor of the publication head.
- All 54 preserve every non-tree/non-parent commit header and the complete message bytes, including author and committer timezone offsets. My final comparison used a byte-preserving Latin-1 view of raw commit output, rather than a formatted Git log or a lossy text decoder.
- All 54 .gitattributes blobs are exactly the original bytes followed by the same four exact path-specific LFS lines. No other attribute bytes changed.
- I inspected all 113 raw tree-diff entries across the 54 pairs. Exactly 54 are the permitted attribute change; 59 are occurrences of the four permitted image changes. All modes remain 100644, every delta is a modification, and every image occurrence maps raw blob e128d4d8b627dd2f3f3fff835b41473765183463 to pointer blob 1dd580b28ca3c90f24839d5adc903da8612cf9fd. There are no other path, content or mode deltas at any mapped commit.
- The four target paths have 22, 17, 13 and 7 changed historical occurrences respectively for originals-byte-witness-001 and boundaries-byte-witness-001/-002/-003. The tip differs at only those four paths and .gitattributes.
- Effective attributes read from the frozen publication commit are filter=lfs, diff=lfs, merge=lfs and text unset for all four targets. The preserved nested evidence/.gitattributes does not override the LFS filter. Other original evidence retains its byte-preserving attributes.
- Every publication image materialization is exactly 108977152 bytes, SHA256 1369ddbef3d965397138e892953d3b34053bd70a95d7c03ddbbda77f33199cf1 and raw Git blob e128d4d8b627dd2f3f3fff835b41473765183463. The four original worktree image files also retain that exact length and SHA256.
- Each Git pointer contains exactly the standard version, SHA256 OID and size lines for that payload. The pointer Git blob is 134 bytes and has identity 1dd580b28ca3c90f24839d5adc903da8612cf9fd. That identity is a transport blob hash, never an image hash. Both the publication clone's LFS cache and F:/Buk/.git/lfs/objects cache contain the exact payload length and SHA256.
- I independently hashed every materialized file in the original frozen evidence tree: all 2202 raw Git blob hashes match the original frozen entries. I separately verified all 2199 unique artifact entries in the supplied transport proof against their materialized SHA256 and original blob identities. All 2182 expected SHA256 rows in the frozen retention-audit-003 index agree with that proof. There were zero failures.
- The four original source-consultation reports remain ordinary, unchanged Git blobs and are included in the full byte verification. Their exact original SHA256 values match the retained source-consultations-001 index. All other original reports, source files, ledgers, receipts and execution records are unchanged by the exhaustive mapped-tree comparison.
- I enumerated the entire publication ancestry, including the base history: 42438 reachable objects and 26807 blobs. The raw LLVM blob is not reachable. Zero ordinary Git blobs exceed 104857600 bytes. The largest reachable blob is 8341504 bytes. This check was not restricted to the tip or the newly introduced range.
- The original bundle is exactly 49998969 bytes and SHA256 c0abd53fd369f0c576dda8c8dbb0ff97a1036f33af8c100117e7bf33953fbe30. Independent git bundle verify succeeded in both repositories. Its sole advertised head is the frozen original Oracle branch; its sole declared prerequisite is the authentic base f542889c50698bcf42873b74bb2dd5ba39918eeb. That prerequisite is in the publication ancestry.

**Evidence identities and portability.** The approved proposal correctly distinguishes the new transport history from the history on which programs actually executed. Original packet fields such as sourceCommit, tree, originalPath, runtime-image SHA256, diagnostics, native results and historical audit statuses remain historical facts. The separate current transport proof says newExecution=false. For example, retention-audit-003 still names its original auditedCommit 4648178baf422bd651f472f767f186278663fea0 and original auditedActualTree d95477bad200933cab902a35f3ec20cf033b99bb. It was not relabelled as a verification of the migrated tree.

The proposal at scoped-storage-proposal.md:36 requires the original bundle, hash, prerequisite, recovery instructions and one-to-one map in eventual public integration evidence. That is a sound portable recovery design: a clone containing the authentic base can verify the bundled file and import its advertised original branch into a separate local recovery ref using ordinary Git. The original source/tree objects and raw LLVM blob are recovered through that archive; they do not need to become ancestors of the publication branch. The original archive file itself is below the stated ordinary-Git file limit. No new production codec, loader or compiler route is needed.

The eventual public manifest and recovery instructions have not yet been added to this frozen publication copy. This is explicit planned integration work, not a defect falsely attributed to the deliberately narrow storage transformation. Before claiming durable public recovery, the integration record must retain the exact bundle and map, identify original versus publication commits/trees, distinguish raw-image SHA256/size/raw Git blob from pointer blob/OID/size, use repository-relative recovery artifact paths, and explain standard LFS materialization. Historical absolute paths can remain verbatim as historical provenance; readers need the separate relative retained locations. Recovery must import the original history locally without merging or pushing that raw-blob ancestry into the new publication branch.

I have not imported the bundle into a fresh repository or fetched an LFS payload from a remote server. The bundle hash/header/prerequisite checks and local materialized bytes are verified; actual final public artifact custody and remote availability remain for the eventual integrated/publication candidate. The existing old retention audit scripts and reports should remain historical and unchanged. They must not be weakened or relabelled to treat pointers as the old raw images.

**Spec alignment.** BORROW-BASELINE-001's goal and invariants require zero compiler-verdict changes and honest executed evidence. BORROW-BASELINE-ORACLE-001 leaves final authority and S3 with post-performance integration. The human's scoped storage permission authorizes the four-path history migration; it does not ratify outstanding public semantic choices. The exhaustive non-target tree comparison establishes that this transformation changed no compiler source, native runtime owner, corpus verdict, DenseParity golden, ledger fact or existing report. The archived original history plus explicit mapping implements the approved exception to ordinary member-history preservation.

**Strategic maintainability.** Standard Git LFS owns transport, and standard Git bundles own historical recovery. The migration adds no alternate runtime allocation owner, source-present/source-free route, special intrinsic or compatibility mechanism. I inspected root and nested attribute interaction, the historical raw-byte audit, the separate current verification helper, the object map and the two LFS caches. The one-off helper verify-scoped-transport.ps1 was read but never executed: its writes would overwrite the authentic coordinator proof. The gzip backup is outside the production representation and is unnecessary to the approved bundle/LFS recovery path.

**Test adequacy.** The storage scenario matrix was derived from the approved proposal and applied independently:

| Invariant / negative neighbor | Expected result | Evidence personally checked |
| --- | --- | --- |
| Missing, duplicated or substituted commit mapping | Reject an incomplete or non-bijective history | Full map-domain equality, uniqueness and 54/54 reachable sets |
| Reordered/dropped parent or changed metadata | Reject history/provenance drift | All parent edges and non-tree/non-parent raw commit bytes |
| Changed non-target file, mode or extra attribute | Reject scope expansion | All 54 raw tree comparisons; exact attribute bytes |
| Tip-only pointer conversion with raw ancestor left behind | Reject publication ancestry | Entire 42438-object ancestry and every blob size |
| Wrong pointer OID/size or attribute override | Reject ineffective/incorrect LFS storage | Four pointer records, 134-byte pointer identity and frozen effective attributes |
| Missing/truncated/stale materialized image | Reject payload substitution | Four publication and four original image SHA256/length checks; both local caches |
| Changed original report or evidence packet bytes | Reject evidence drift | All 2202 frozen evidence files, 2199 SHA256 entries and 2182 prior expected hashes |
| Wrong archive or unavailable prerequisite | Reject recovery claim | Bundle length/SHA256, two real bundle verifications, sole head/prerequisite and base ancestry |
| New transport ID presented as old execution identity | Reject historical relabelling | Unchanged packet/audit blobs, explicit newExecution=false and separate mapping |
| Actual remote/fresh-clone recovery | Remains unclaimed until performed | Not performed in this preliminary scope |

No compiler test, benchmark, native execution, format/build, harness check, grants or S3 ran. The required personal census and benchmark checks belong to the later final Sprint-1 review and have not been credited here.

The principal successful commands were git cat-file commit/blob, git rev-list --parents <frozen-head> ^<authentic-base>, git diff --raw --no-renames --no-abbrev <mapped-original> <mapped-publication>, git ls-tree -r <frozen-head>, git check-attr --source=<frozen-head>, git rev-list --objects <publication-head>, git cat-file --batch-check, git hash-object --no-filters --stdin-paths (without -w), git bundle verify/list-heads <exact-bundle>, git merge-base --is-ancestor <authentic-base> <publication-head>, and Get-FileHash -Algorithm SHA256. Aggregation ran in memory and wrote no scratch proof files. An initial unnecessary git status --short at F:/Buk was unpinned and is excluded from review evidence; it was read-only and moved no files or refs. Two reviewer-only aggregation attempts failed on PowerShell output/JSON serialization before being corrected in memory; only successful results above support this report.

The supplied authentic map and transport proof also retain their expected hashes:

| Retained artifact | SHA256 |
| --- | --- |
| oracle-lfs-c00aee72-object-map.csv | a57d344ae82e0c087ff9ac73c5a6e7a2c08e4ab796e57b67cbe3e3c589c96c16 |
| oracle-lfs-c00aee72-transport-verification.json | bcc67c64461de867509d498cbfacf063d85d1b285c638754d01e3d42a641d7c2 |
| oracle-original-history-c00aee72-proof.json | f136e0dfa55f867f8b6654aa2980a375e2a83f48d5e37d91944535866a6784d1 |
| scoped-storage-proposal.md | 42fc462b280872c05a16fbe65a6b4570456859018c6d99941ac89219162a790c |
| verify-scoped-transport.ps1 | fd1fc41c830c97306da778cf0ac7e53291bfbf54e2a0dbc89753238d976a4715 |

Standards and contracts were read/applied within the storage surface. Their original and publication Git blobs are identical. The source standards apply here by preserving source/authority/cleanup contracts and rejecting a substitute production mechanism; no Buk or F# style migration was in scope.

| Policy / contract | SHA256 |
| --- | --- |
| AGENTS.md | 276411b20165c0c51d5a85d3e22029dc6e3cf32770c1435500d84cfe37111dac |
| CONTEXT.md | 6d255c831ee333ef92397143f89aebe8e45b92bd9c5c978c6a633281482850d9 |
| development/buk-code-standards.md | 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23 |
| development/buk-stdlib-code-standards.md | af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b |
| development/slice-review-policy.md | 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995 |
| development/review-language-policy.md | 6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953 |
| development/orchestration.md | e74ad3d28eee8ce9f523c336efec0ec205ebdad0c6c94e6b324b8675cfa6e806 |
| development/validation-policy.md | 1e250c86901ccec79630b12e47918e964bd3ce21b2a7b1f7d5196a20d01a7391 |
| development/greenfield-rules.md | 6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d |
| development/testing-strategy.md | cce34ee9cc2176a12423d69a4b8c93defec20b4e1e6dd11f424d0a68d561622b |
| development/agent-workflow.md | 81d3680e8917953fc5287a1c3bf63b6fbf705c701b1623ca4c927d9c4e81a900 |
| roadmap/slices/BORROW-BASELINE-001.md | b539a7a95940e63f3c2a04120571f30463623f7ffd2802ed92f5e6baef5c2e26 |
| roadmap/slices/BORROW-BASELINE-ORACLE-001.md | c13830e15979ef19525cc009d405ad793af4702080bd00b052351d5148a244ea |

Verdict: no material storage, maintainability or evidence-integrity defect found in the exact frozen transformation. This preliminary result supports only the coordinator's scoped storage disposition. Final integrated review, public manifest/recovery verification, authentic executed Sprint evidence and S3 remain required.
