# Oracle publication custody and original-history recovery

[Portable manifest](publication-storage-001-manifest.json) resolves all eight
copied originals through repository-relative retainedPath values under
[evidence/publication-storage-001/](evidence/publication-storage-001/).
Original absolute paths and report/execution fields remain unchanged historical
provenance; reading the retained files requires none of those private locations.
[Local verification](publication-storage-001-local-verification.json) records
copy hashes/lengths/raw blobs, standard Git bundle verification and all54 map
domains/ordered parent checks. No compiler, harness or remote action ran.

| Identity | Exact object / meaning |
| --- | --- |
| Original Oracle head / tree | c00aee7275ff13c7e6694911c4e8982a4d905496 / 8d44331ca0e6f61b0c9b5ef380bb9c0ef05dda39 |
| Sole bundle prerequisite | f542889c50698bcf42873b74bb2dd5ba39918eeb |
| Locally mapped LFS head / tree | 19759963c1d3189ea3e4e03ee0ade9801386def1 / b19b652c30abc124c6a3304c03b4c0017f7bc49b; unadopted |
| Original archive | 49,998,969 bytes; SHA256 c0abd53fd369f0c576dda8c8dbb0ff97a1036f33af8c100117e7bf33953fbe30; preserves54 original commits above the prerequisite |
| Logical/raw LLVM image | 108,977,152 bytes; SHA256/LFS OID 1369ddbef3d965397138e892953d3b34053bd70a95d7c03ddbbda77f33199cf1; original raw Git blob e128d4d8b627dd2f3f3fff835b41473765183463 |
| LFS pointer transport blob | 134 bytes; Git blob 1dd580b28ca3c90f24839d5adc903da8612cf9fd; never an image hash or executable image |

The manifest names the exact four logical libLLVM.dll evidence paths. Their
approved mapping and original full transport proof are retained byte-for-byte.
The proof's54-commit/topology/metadata/non-target and2199 materialized-file
observations remain original evidence, with newExecution=false. They are not
repinned to this custody commit or to the mapped LFS head. The independent
tooling consultation and later delivery addendum retain their original scope;
neither supplies final Tier-C, Sprint qualification or a receipt.

## Recover original history locally

Use a separate recovery clone that already contains the prerequisite. The
bundle intentionally excludes earlier base history. Verify its SHA256 and size
against the manifest, then run these standard Git commands from that clone's
repository root:

```powershell
git cat-file -e "f542889c50698bcf42873b74bb2dd5ba39918eeb^{commit}"
git bundle verify roadmap/assessments/borrow-baseline-integration-001/evidence/publication-storage-001/oracle-original-history-c00aee72.bundle
git bundle list-heads roadmap/assessments/borrow-baseline-integration-001/evidence/publication-storage-001/oracle-original-history-c00aee72.bundle
git fetch roadmap/assessments/borrow-baseline-integration-001/evidence/publication-storage-001/oracle-original-history-c00aee72.bundle refs/heads/slice/borrow-baseline-oracle-001:refs/heads/codex/recovery-borrow-baseline-oracle-c00aee72
git rev-parse "codex/recovery-borrow-baseline-oracle-c00aee72^{tree}"
git rev-list --count codex/recovery-borrow-baseline-oracle-c00aee72 ^f542889c50698bcf42873b74bb2dd5ba39918eeb
```

Expected sole advertised head is originalc00aee72; expected recovered tree is
8d44331c and range count54. Full values are in the table and preserved proof.
The recovered local history restores the original source/tree objects and raw
LLVM Git blob. Keep it separate from publication history: do not merge or push
this original raw-image ancestry into the mapped branch. These recovery import
instructions were not executed during custody packaging; only verification,
head/prerequisite and existing local object/map checks ran.

## Delivery remains unresolved

The retained native Git LFS result records exit2. The exact original tool output
records0/1 objects uploaded and the repository LFS budget rejection; its outer
PowerShell tool exit1 follows the upload failure. These are distinct outcomes.
No remote payload delivery, Git ref/PR publication or qualification follows from
successful local materialization. No billing or remote reference was changed by
this custody work. A fresh LFS clone still lacks demonstrated remote availability.

The original bundle/archive is intact; quota rejection is not a defect in those
original bytes. The locally verified mapped history remains unadopted. An
alternative representation requires the pending owner's answer and a separate
verified adoption authorization. No gzip payload/proposal or shared consumer
patch is part of this active custody package. Oracle adoption, PERF reconciliation
and all final Sprint1 review/measurement/validation/readiness obligations remain.
