# BORROW-BOX-ELEMENT-ACCESS-001 — outcomes review

Reviewer: GPT-6.1 Sol, `/root/review_outcomes`. Verdict: **clear within this bounded slice**. Blockers: none. Optional improvements: none required. No whole-core qualification is claimed.

Reviewed worktree: `F:/Buk-worktrees/borrow-box-element-access-001`; base `01708438570c44188594bab95bc748b27fd626f0`; final execution tree `9f41014c333757d84b1cba795d87389cf7335406`; patch `ed76c945137c0726784cc87adee0ad1c5d8dde71f2cbadc00515283eafd6e85a`. Candidate compiler digest: `f2c6f3b7e7d39999447de82c2ab087ca022697b719e7acd1583733182215a6ad`. Base compiler digest: `b227c1681f8a4b9da7a0133faf6fb1b74d753f5661367a200dfe23d2829d1b03`.

Read AGENTS/CONTEXT, the slice and manifest, external Sol prompt/PR contract, relevant ledgers, arrays/borrowing/ownership/source-ergonomics and Box contracts, BA1/BF-G10R2, review/testing/greenfield policies, and the full production/test diff including added cases. Review commands were read-only `rg`, `Get-Content`, `git diff`, JSON inspection and `Get-FileHash`. I ran no builds or tests; execution was queued through the writer and independently checked from retained results.

**Spec alignment.** Checked element places grant shared observation, not Box ownership; Copy Span descriptors retain backing and owner dependencies (arrays.md, borrowing.md and BA1). The direction “array containing Box” differs from BF-G10R2's unsupported “Box payload containing storage owners.” Direct Box fields, element extraction and other explicit exclusions retain their diagnostics.

**Strategic maintainability.** StorageBinding reuses the local Box.Get operation; BodyBinding dispatches a shared place to that owner; HIR verifies observation without admitting a non-Copy owner copy; BorrowIssue resolves the authenticated physical place. MIR uses the existing temporary materializer, local ID allocator and statement scope. The MustDrop check follows the existing observed place spine to its actual root. No new primitive, backend algorithm, compatibility route, authority grant bypass or dependency was added.

**Test adequacy.** Independently reconstructed and checked this finite matrix:

| Requirement | Verified evidence |
| --- | --- |
| Fixed-array generic identity and field-array Get read actual payload | identity/field-array/original relation case exit 42; no allocation-failure fallback returns 42 |
| Descriptor backing and owner lifetime | backing write/drop and owner drop reject SEM202 with relevant source/use witnesses; last-use reuse exits 49 |
| Alternative sources remain distinct | both branch choices individually check 42 versus 7, then sum to 49; either live source mutation rejects SEM202 |
| Shared authority and writable control | immutable holder and mutable-local Get reject writes through shared View; local GetMut writes and reads 42 |
| Extraction and checked extent | IntoInner through view SEM207, element Take SEM124, out-of-range SEM219, direct Box field SEM150 |
| Temporary disposition | direct/array temporary reads execute 42; kept direct Box view SEM354; copied Span from computed array SEM202 at scope expiry |
| MustDrop observation | fresh Box/array roots SEM166; held Take Box reads then IntoInner transfers payload into use; borrowed MustDrop element seed is admission-only |
| Artifact-only generic consumer | producer source and original main removed before explicit .bki-only compilation; linked consumer exits 42; injected live backing write rejects consumer SEM202 |
| Independent HIR admission | valid seed plus separately forged ordinary owner-copy and wrong-receiver fixtures reject exact HIR054 reasons |

The initial mutable-local shared-Get fixture rejected an unsupported assignment target. Its corrected bound-payload form now rejects specifically “field assignment cannot cross a shared View”; this finding is resolved. The initially invalid `use Box` control was replaced by the valid Take/IntoInner/payload-use neighbor. The array expiry diagnostic is intentionally ordinary place-loan SEM202, distinct from the direct computed-Box SEM354.

The reused allocationOracle identifies referent allocation tag 1 and Box allocation tag 2, requires exactly one allocation per tag and one release per allocation, catches duplicate/unknown frees, and checks payload 42 while referent backing is live. Fixed Box backing is unreclaimed after its read; direct and array temporary Box backing is reclaimed immediately after the observing statement. All five native variants pass. Failure branches and duplicate-free exits differ from 42. The isolated exact-input native supplement rejects Get with SEM039 on base and executes 42 on candidate. Earlier PRJ011/PRJ010 setup attempts remain failed evidence.

**Evidence reconciliation.** Focused corrected matrix: 25/25 ok. Focused corrected tests: 248/248, zero skipped; TRX hash `802504edf344a9f9d3a64f241c78f9ad571f628a7351aca16f34c52e28d6311d` matches. Final reviewed combined tests: 6,295/6,295, zero skipped; TRX hash `977357a9eed19354ccc7194ef2125ef6415888e56493cca1abaf29fd05a9bf4c` matches. These include all 25 corpus cases, allocation variants, source-free and HIR fixtures. Recorded candidate/base assembly hashes match their retained binaries. The earlier 6,075-test run is historical pre-correction evidence.

Independently verified baseline composition: 3,122 original records plus the exact 25-case supplement, 13 replacements and 12 additions, 3,134 unique IDs and zero merge mismatches. Full before/after comparison has the same 3,134 IDs: 3,116 full records identical; 18 changes equal the saved changed-record set. Eight acceptances are the array temporary, field-array, identity, last-use, borrowed MustDrop admission, direct temporary, two-source and original fixed-box Get cases. Each follows the contracts above; the admission-only seed makes no runtime claim. Ten rejection transitions now reach seven SEM202 lifetime/authority conflicts, two SEM166 MustDrop refusals and one SEM354 computed-argument expiry. There are zero lost acceptances or changed internal/tool outcomes. Comparison exit 1 denotes the inspected 18 differences, not identical results; the earlier directory-argument invocation is failed setup evidence.

Whole store: 2,950 cases = 2,851 ok + 56 unsupported + 43 known failures. Wrong-code, false-rejection, wrong-diagnostic, internal-error, no-verdict, tool-error and stale-known-failure classes are all zero. Six legacy raw internal/infrastructure outcomes remain unchanged in the wider snapshot; existing marks and excluded surfaces remain visible.

Standards applied within this surface (SHA-256):

- `development/fsharp-code-standards.md`: `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` — phase/ID owners, accurate headers, narrow existing helpers and exact outcome assertions.
- `development/buk-code-standards.md`: `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` — ordinary checked places, visible Take, explicit storage and semantic cleanup.
- `development/buk-stdlib-code-standards.md`: `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30` — applied to Std contract/use context; Std production source and public APIs are unchanged. The Std numeric-literal rule does not govern non-Std test data.
