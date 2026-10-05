# Independent semantic review

Reviewer: **GPT-6.1 Sol**, agent `/root/semantic_review`, xhigh; independent read-only review.
Base: `6bf9876e04b06ff6e129b183cb1d33b5995abfc1`.
Reviewed execution tree: `fc8747987a5598e3e481c901e5d0df879ad99418`.
Tracked content digest: `593d9d3d8ebec958500fc3f81a41d3d16a02b828c5fa6e8ececcde41557ec166`.
Patch identity: `a21e9b2559a25c6a7a5add0586c9a14246505069f08e60c629f9b20634be71ca`.

**Verdict: clear for this tree and bounded implementation. Blocking findings: none. Optional findings: none. Later tracked changes require re-attestation.**

## Individual lenses

- **spec-alignment:** checked the slice, manifest, reconciliation contracts and canonical BA1, EL1/EL1a, RE3/RE5, borrowing, ownership, callables, arrays and BF-G10R2. Copy readonly view descriptors preserve shared payload authority and backing; Change grants slot authority. Take transfers compose existing dependencies. Mixed opaque authority remains the exact MIR062 pair under owner-approved `BORROW-OPAQUE-ADMISSION-001`; no irreducible public normal form was introduced. The fixed-array Box identity is supported transfer acceptance only. Required `BORROW-BOX-ELEMENT-ACCESS-001` retains exact SEM039/SEM149/SEM150 access residues and must complete payload qualification. SEM149's Box parameter Take rule remains canonical; Box-of-storage and nested-payload restrictions remain intact.
- **strategic-maintainability:** independently traced all four production owners and the added `MirFacts` support delta through bodyless readings, generic application, callable boundaries, forwarding, export verification and public import. The classifier traverses complete carried payloads, writable siblings and unknown generic roots without publishing hidden representation. One `lendsShared` predicate serves inference and completion, requires known readonly paths and Copy, and excludes writable/unresolved payloads. `carriedFacts` is an exact cohesive extraction. IntoIter transfers the owner instead of lending destroyed owner storage. `refines` drops an unused shared ceiling only for a covering, already-authorized all-Take transfer with no overlapping actual lending atom; other dependencies and guarantees still compare. The repaired opcode match retains explicit shared unary semantics. `concreteCopyQuery` reuses the canonical Copy owner/cache. No weakened export verifier, primitive, shim, duplicate analysis, new cache owner or architecture allowlist expansion remains.
- **test-adequacy:** read all new fixtures and their complete negative/boundary matrix, existing ownership/projection siblings, malformed refinement cases and the full boundary-return method. Pick/Hidden/Duplicate correctly use shared Copy facts; Rewrite retains into the whole Change holder (BA8); dishonest sources/conformance and forged direct/aggregate/terminator authorities still reject. All 19 new corpus bodies match their matrix counterparts. Live writes, last use, both branch selections, old/new retention, recursion, exclusive Copy refusal, owner escape and overlapping exclusive source reads are covered. Source-deleted producer and consumer compilation uses only published artifacts, checks 42/42/1 separately, executes 85, and retains SEM202/SEM095 negatives. The changed Choose relation executes 1; the measurement helper actually compares fresh/retained object bytes and rejects inequality. Box/List native counters observe live backing, then one referent and carrier reclaim each.

## Every new whole-comparison acceptance

All names below are under `tests/borrow-matrix/`; each source was independently read.

| Input | Result | Canonical justification |
| --- | --- | --- |
| `g2b2/rr14-viewstruct-get-valid.buk` | MIR061 → 42 | Copy readonly descriptor returns shared backing from the Change slot. |
| `g2b2/rr15a-viewstruct-swap-valid.buk` | SEM351 → 43 | Old descriptor keeps old backing; replacement dependencies are retained in the Change slot. |
| `relation-completion/box-callable-valid.buk` | MIR061 → 42 | BA1 Take transfer preserves the Box's Span dependency through the callable; its unused environment ceiling is harmless. |
| `relation-completion/fixed-box-identity.buk` | MIR061 → 1 | BA1 transfers carried array elements; subsequent mutation follows their last use. No payload-read/reclaim qualification is claimed. |
| `relation-completion/get-last-use.buk` | MIR061 → 42 | Shared Copy backing remains through its read and ends before slot replacement/source mutation. |
| `relation-completion/into-ownedarray.buk` | MIR062 → 42 | Existing BF-ITER consumes/transfers the owning array; an actual yielded value is read. |
| `relation-completion/list-identity-valid.buk` | MIR061 → 42 | BA1 moves exclusive MutableSpan dependencies with the List; consuming iteration preserves them. |
| `relation-completion/pick-both-sources.buk` | MIR061 → 43 | RE1 shared alternatives retain both possible sources; each selection is separately checked as 42/1. |
| `relation-completion/recursive-copy.buk` | MIR061 → 42 | Shared Copy completion converges across the mutual recursive component without stronger payload authority. |

## Executed evidence inspected

- Independently compared `baseline-combined/snapshot.json` and `candidate-snapshot/snapshot.json`: 3,109 identical IDs; nine new acceptances, four MIR061→SEM202 refusals, two SEM351→SEM202 refusals. No lost acceptance, changed successful exit, new internal or tool error. Six historical internal/infrastructure outcomes remain unchanged. Full diagnostic comparison additionally found two sound g2a changes: Hidden's shared authority and attribution to the returned whole value keeping the source live. All changed cases were reviewed; no raw-pointer or unrelated acceptance was introduced.
- `final-tests-corrected.json`: **6,044 executed / 6,044 passed / 0 skipped**; read the retained TRX including gates, boundary method, artifacts, native counters and changed-input test. TRX SHA256: `c85d07bbae801e04f56bda429e71b15c37ba7f15eb2372498096e20dd0a9eaeb`. Architecture receipt passed.
- Exact native Box: base MIR061→candidate 42. Exact isolated native List: base MIR061→candidate 42. The combined List grant-cache collision is preserved as failed harness evidence under `BORROW-EVIDENCE-001`, not counted as a successful execution. Isolation changes no source or authority rule.

## Standards applied and acknowledged

- Both Buk standards: `development/buk-code-standards.md` — SHA256 `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`; `development/buk-stdlib-code-standards.md` — SHA256 `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`. Checked explicit authority/backing/cleanup and fixture idioms. No production Std/API or numeric-policy change exists.
- F# standard: `development/fsharp-code-standards.md` — SHA256 `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`. Checked owner/dependency direction, complete per-root mutation lifetime, classification, module/invariant documentation and independent admission. Greenfield and review-language requirements were also applied.

All evidence above belongs to the writer. This reviewer performed only source/contract/evidence reads, read-only Git comparisons/hashes and this outside-worktree report write; no compiler/test execution, tracked edit or repository mutation.
