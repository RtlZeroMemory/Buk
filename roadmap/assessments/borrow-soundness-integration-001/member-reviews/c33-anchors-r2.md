# Recheck round 2: SCRATCH-CLAIM-CONTAINER-ESCAPE-001, surface 3 (diagnostic anchors, record and gates)

Reviewer: REV-C33-ANCHORS, model `claude-opus-5-5 (medium)`/buk-reviewer. Same reviewer as round 1, context kept.

**Candidate:**
- Code candidate: `306f402db`
- Final commit: `2b50f778e`
- Tree: `9af78e365fddfbe2a49fdc0bb962096cd82d465f`

**Scope:** `c39a31f8e..2b50f778e`, which is the slice's own commits after the Sprint 1 merge `c39a31f8e`. The only merge on the first-parent chain is that one.

**Lenses:** spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture, buk-source-ergonomics.

**Standards** (SHA256; none changed in this delta, I checked with `git diff --stat`):
- `development/buk-code-standards.md`: `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23`
- `development/buk-stdlib-code-standards.md`: `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b`
- `development/fsharp-code-standards.md`: `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d`

**Builds:** interim only, with `NuGetAudit=false` set for the build command alone. I built and tested in my own temporary worktree `rev-c33-anchors-2` at `2b50f778e`, with private caches, and removed it afterwards.

## Round-1 findings

| Round 1 | Status | Evidence |
| --- | --- | --- |
| F1 [P2] the Collect failure-path case does not pin exactly-once discharge | **Fixed** (A1) | Both mirrors now count each discharge (`Hits.Write(Hits.Read().WrappingAdd(1))`), so a double discharge exits 42. The t3-2, t3-fp1 and t4-5 rows are recaptured with a `#c33-round1` note. Corpus and PerfParity pass. |
| F2 [P2] the MirMaterialization anchor stamp is untested and dead | **Fixed** (A2), stamp removed | The `Origin` field, the stamp and the resets are gone from `MirMaterialization.fs`. The 4 located Collect cases are still pinned through the `ImportedGenericHir` fallback, and corpus positions pass. |
| F3 [P3] the ModeParity R69 comment is stale | **Fixed** (A3) | The comment now says the pin only keeps the two modes alike and names the corpus expectations that guard R69. |
| F4 [P3] duplicate lookups; text-only Std note; self-referencing related note | **Fixed or disposed** (A4) | The lookups are folded into the `true, existing` arms. The text-only note is recorded. The related note is kept because `BorrowDiagnosticTests` pins it, which is an acceptable disposition. |
| F5 [P3] only the first demander of a shared application is reported | **Recorded** (A5) | Recorded as a deterministic known limit. |

## New findings
There are no P1 or P2 findings. All four below are P3: three are record-accuracy points and one is diagnostic text quality. None blocks clearance.

### N1 [P3] The record still describes the removed MirMaterialization stamp
- **Location:** `roadmap/assessments/scratch-claim-container-escape-001/README.md:104-105`, in the section "Located diagnostics in dependency generics".
- **Problem:** it still says "`MirMaterialization` stamps the demanding application's anchor on applications it interns". A2 in the same record removed that stamp.
- **Fix:** delete the clause, or point it at A2.

### N2 [P3] The `ed973fe28` evidence line calls a different selection "the same"
- **Location:** README "Evidence", second bullet.
- **What the TRX files show:**
  - The `ed973fe28` TRX `b98c3e6f…` (5,957 tests) contains no FactProducerGateTests.
  - The final TRX `80dffba4…` (5,985 tests) contains 28 of them. The difference is exactly 28.
  - At that code the gate itself failed twice (TRX `dab6a365…`: "core borrow producers keep only their allowlisted catch-alls" and "borrow functions stay within the size ceiling"). Those two failures are what `306f402db` fixed.
- **Fix:** state that the earlier selection lacked FactProducerGateTests and that the gate failed 2 of 28 there before `306f402db`.

### N3 [P3] The record attributes the "taken once" dedup to the backing recovery only
- **Location:** README "A hang the slice had introduced"; code at `src/Buk.Mir/BorrowRecovery.fs` around lines 2100-2112.
- **Problem:** `taken` and `flowAcyclic` sit in the shared recovery loop, so they apply to the borrow recovery too. That is why the two t3-7 rows' loan numbers move. The `#c33-round2` fixture notes describe this correctly.
- **Fix:** in the README, say "the origin recovery (borrow and backing)".

### N4 [P3] Diagnostic text for the token cases
1. **The callee-region case uses the generic text.**
   - `scratch-claim-container-token-callee-region` (58:19 in `PutLocal`) still reads "a borrowed value in 'PutLocal' … outlives what it borrows from".
   - The value it stores is backed by a callee-local scratch region, so the `PastScratchRegion` text from round-1 P1 would name the region.
2. **The caller-side token rejection gives no pointer to the storing call.**
   - p2 `write-token` reports correctly at `return take items` (75:5), with notes for 'temp' and 'Run'.
   - It has no note pointing at the call that stored the claim, `Step(change source, slot)` at line 72. A related note "retained through write token 'slot' here" would make the diagnostic self-explanatory.
- **Owner:** `MirSourceDiagnostics` and the `PastScratchRegion` producer.
- **Note:** the location is right, and it does not depend on the return. A variant that only drops `items` after the region is still rejected, with SEM329 at the scratch block and a note at the later cleanup use.

## Checked with no finding
- **Locations of every new fail pin:**
  - I built all 26 new fail cases (`c39a31f8e..2b50f778e`) as packages with `bukc-host build --jobs 1|2|8`.
  - Diagnostics are byte-identical across job counts for 26/26.
  - The first diagnostic's code and position equal the `expect-error` header for 26/26. This includes p2 `write-token` at SEM351 75:5, `token-callee-region` at 58:19 in the helper, the BP-R49 closure pins, and `token-callable-frame-store` at 18:5.
- **Gate refactor (`306f402db`), checked by reading the code:**
  - `BorrowForms.invokeFailure` is total over `MirValueKind`.
  - `failureBacking` and `MirRelationInference.failurePayloadCall` map `Some p when cond` / `Some _ | None` exactly onto the old `MirInvokeFailure p when cond` / `_`.
  - `invokedCallable` is the same terminator lookup, now shared.
  - `writeTokenRetentions` is a verbatim move with partial application. Behaviour is equivalent.
  - `FactProducerGateAllowlist.fs` is unchanged by the slice, and FactProducerGateTests pass 28/28, so the new catch-alls are gone without allowlist entries. The remaining `_` arms in the delta are over unguarded types (`MirTypeDefinitionKind`, option and dictionary results).
- **`#c33-round2` rows:**
  - Only t3-7 `alias-write-live-closure` and `two-live-closures` change, with their t4-5 decided forms. Each carries old and new hashes and the explanation.
  - The round-1 diagnostic-text rows (t3-7, t4-11d) and the A1 rows (t3-2, t3-fp1, t4-5) are attributed as `#c33-round1`.
  - PerfParity passes.
- **Record against the TRX, which I counted myself:**
  - `80dffba4…` has `<Counters total=5985 executed=5985 passed=5985 failed=0>`, 5,985 `UnitTestResult` entries, and the test assembly from the writer's worktree.
  - It includes FfiTests "initialized pointer arrays" 15/15, "generic Replace" 1/1, `deep-*` 12, RuntimeOracle 63, ModeParity 57, BorrowDiagnostic 57 and FactProducerGate 28.
  - The record's claim matches. The only exceptions are N2 and N3.
- **Corpus naming and mirrors:**
  - All 43 new corpus cases have a `tests/borrow-matrix/g10b/<same name>` mirror.
  - Each mirror's body from `module` onward is byte-identical to its corpus case.
  - Each mirror names its corpus twin, and its `expect-verdict` (reject plus code, or accept) agrees with the corpus header. That held for 43/43.
  - The four `sf-*` library pairs are present. Names follow the `scratch-claim-container-*` / `*-valid` convention.
- **Determinism of `flowAcyclic` and `taken`:** the result is a pure function of the graph shape, held in a thread-safe `ConditionalWeakTable`, and the set uses structural keys. Nothing depends on the job count; the 26/26 identical outputs confirm this.

## Evidence
- `buk.ps1 build` (full Release rebuild, `NuGetAudit=false`): exit 0. `buk.ps1 grants`: PASS.
- My test run, `buk.ps1 test -Filter 'FullyQualifiedName~FactProducerGate|FullyQualifiedName~BorrowDiagnosticTests|Category=PerfParity|FullyQualifiedName~ModeParityTests|FullyQualifiedName~C33|DisplayName~initialized pointer arrays|DisplayName~generic Replace returns|DisplayName~scratch-claim|DisplayName~token-callable-frame|DisplayName~claim-change-call-fresh|DisplayName~claim-look-source|DisplayName~collect-fail-path'`, run through heavy.ps1: **680/680 passed** (TRX `f3ffc4b3…`). It included:

| Group | Count |
| --- | --- |
| FactProducerGate | 28 |
| BorrowDiagnostic | 57 |
| ModeParity | 57 |
| C33 oracle rows | 4 |
| FfiTests pointer-array | 15 |
| generic Replace | 1 |
| corpus rows | 55 |
| PerfParity rows | all |

- Determinism and location sweep: 26 fail cases × 3 job counts = 78 builds. 26/26 identical, 26/26 at the header position.
- TRX inspection of the writer's runs `80dffba4`, `b98c3e6f`, `dab6a365` and `a461275c` (counters and failed names), for N2.

## Verdict
**clear.** The four P3 findings N1–N4 are recommended for the next record or fix commit; none blocks.

Final identity addendum: treeIdentity 9af78e365fddfbe2a49fdc0bb962096cd82d465f
