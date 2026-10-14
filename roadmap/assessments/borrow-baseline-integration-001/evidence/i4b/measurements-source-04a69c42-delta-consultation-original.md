# Preliminary I4b measurements source recheck

Reviewer `/root/measurements_source_review`, inherited `gpt-6.1-sol` / `xhigh` developer session, with actual metadata verification owned by root. Reviewed frozen INT commit `04a69c42989b53fb5f4c82f5e723fa85f53bba7f`, tree `0bf75f6a7eb55440f4032a3e2e75614d356cf6cf`, using exact `git show`, exact diff and blob identity reads. Moving HEAD is not the reviewed source.

This resumes original reports `495b6eda9a9548c1129ea36e36274a37fa56a827dd08cb16984de6795b4fe58a`, counter supplement `13d75209dc584b07b0b375841f991097f44083563da242e4fb7b59cff6561e9c`, and eac delta report `1da66cff561220f04109b473fad07eaf7ccd14152192288b5ac89513e3f53fd8`. They remain immutable. This is source-only preliminary review, not final Tier C attestation, a review round, personal safety-row/benchmark execution or numerical/runtime clearance. I4b actual results are pending and are not inferred from source.

## Finding dispositions

**MSR-1 — source repair now uses the actual callable membership contract.** `tools/buk.ps1:1452` types the argument as `Collections.Generic.IDictionary[string,object]`; lines 1461–1462 call `ContainsKey` for the two optional arrays. The sole top-level scale caller at 3789 supplies the actual script `$PSBoundParameters`. Outer admitted values remain forwarded without a new empty/null policy. This addresses both the original parameter-scope defect and the first repair's actual non-generic `Contains` failure.

The existing five source-authentic compiler-free wrapper cases remain unchanged: actual copied script binders, dispatch, wrapper and generator definitions; custom 0/1 loans and 3/5 summaries, zero-only, omitted defaults, explicit empty and null admission parity; exact arrays, bound status, generated identities/dimensions and source bytes. No adapter, reflection invocation, alternate generator or new CLI route was added. Disposition: **repair addressed in source; actual I4b wrapper execution still required**.

The eac source consultation's provisional repair conclusion did not catch PowerShell runtime resolution of the explicit non-generic interface member. The retained failed harness provides the concrete correction. That earlier source conclusion remains historical and cannot be counted as an executed wrapper pass.

**MSR-2 — previously reviewed shared live telemetry repair is unchanged.** `tools/compile-scale.ps1` is byte-identical as a Git blob to the eac source reviewed in `1da66cff`. The live `Get-ScaleCells` projection and pathology schema still use the sole `Get-TelemetrySummary` owner. Five-observation completeness and measured-zero versus null/absence are checked through four populations across seven actual resource fields; scalar columns derive from the summaries, with missing allocation/peak rendered as a dash. No surviving-value median, new aggregator or client/host basis change is introduced by I4b. Disposition: **source repair preserved; authentic harness projections and final numerical qualification remain pending**.

**MSR-3 / counter provenance — correct construction-snapshot contract and real seams are preserved.** The methodology blob is unchanged from eac. It continues to describe actual `instantiated-summary-*` observations of generic-product construction snapshots, old values published on Generic-hit/Instantiate-compute, no fresh observation on Instantiate hit, counter reset/delta lifetime, failure missingness and independent replayed request work. The real Service request-report rows, measured CompilerSession Generic/Instantiate seam and existing component-edit seam remain the appropriate owners. Scheduler, phase admission, driver, query and work semantics are unchanged. Disposition: **source claim repaired; report/reuse assertions remain unexecuted on the new tuple**.

**MSR-4 — exact whole-histogram comparison is now authored.** `SummaryProductionTests.fs:676–682` selects both histogram families from the genuine complete generic-product `ReuseCounts`, prefixes each key with `instantiated-` and constructs the expected map. Lines 684–688 select those exact report histogram families from the actual cold report map. Line 691 asserts typed map equality, so extra keys, missing keys and wrong values fail rather than passing a subset check. Imported/support templates remain included by the genuine package session; the source Node/Main subgraph is not substituted for the whole report population. Existing ring/DAG boundary, repeat-cache/work and provenance assertions remain. Disposition: **test-adequacy repair addressed in source; exact equality still requires its real I4b execution**. If execution fails, investigate actual scope/aggregation; do not weaken back to a subset.

**I4 FS0072 build qualification — minimal annotation repair is authored.** `MirQueryFamilyTests.fs:378` explicitly types the existing filter key as `string`. Predicate, counter assertions, whole graph histogram equality, original physical component-compute count, clean fingerprint and work parity are unchanged. This is a test type-inference repair, not a scheduler or accounting change. Disposition: **source cause repaired; only an authentic build of this new candidate can close the earlier actual build failure**.

No additional confirmed defect was found in the bounded three-file I4b source delta. This statement does not clear an unbuilt or unexecuted candidate.

## Immutable failures and route separation

The retained first-I4 packet still names failed source `eac47946a626829f97e21b3a62d45a51079802ea` / tree `1128d1591f072779d460be8dccfedf23c6ab2f29`: build exit 1 with FS0072 at MirQueryFamily 379/380; independently authorized compiler-free harness exit 1 with `Contains` overload failure; focus58 and check unattempted, with no TRX/result counts. Neither the five wrapper cases nor the 28 N5 projections is qualified by that failed attempt. Four partial physical test-output files are not a successful loaded compiler/test assembly tuple; old selected CLI files remain separate physical observations.

I independently compared all 19 committed I4 artifact Git blobs with the original packet's recorded `rawBlob` values on this frozen ref: **19 entries, zero mismatches**. This is committed-byte preservation evidence, not execution performed by this reviewer. Original reports are included in those preserved entries.

The packet-retention record preserves original generated working SHA256 `05af9f9ab57f4ca73329c10e2a8e6d27cc486efcc18e0a7bc29212241eb693a0`, raw blob `d345f30c854b24372f963e7499ea9f135929ca76`, and former newline-normalized committed blob `fc280d581fd9eb8838e529e68ca0a1c2c269801f`. Its assessment-local exact copy retains the original failed source/time/claims; it is not a new execution, repin or clearance. The original path/history remain retained.

The current report seams use actual in-process loaded IL Service/CompilerSession routes. Selected old CLI host/R2R/compiler/client files are separate identity observations, not current report telemetry. No native workload, benchmark, C11 attribution, N5 numerical gate, personal census-row proof, final affected check or S3 result follows from these source repairs. The original CM01–CM16 crosswalk and original MEAS source/observation/evidence dispositions are not replaced.

## Exact unchanged owner identities

Comparisons against eac establish these unchanged blobs on 04a69c42:

| Owner | Git blob |
| --- | --- |
| `tools/compile-scale.ps1` | `8bc4bce457b90828475008094923f31d8503872f` |
| `src/Buk.Mir/MirSummaryScheduler.fs` | `dc6797bf73b1ccf0519ee86822fc6d6b090571f1` |
| `src/Buk.Mir/MirAdmission.fs` | `1958946cac6a2a11287ae8225430be91699b8f1d` |
| `src/Buk.Mir/MirWork.fs` | `81219a2f5f1a2017b19b3fb06a866bfb112998df` |
| `src/Buk.Compiler/CompilationDriver.fs` | `b45f34c8b739efab8b2e53cd330e065d565d92f7` |
| `src/Buk.Semantics/Query.fs` | `2bbcc4c7d5f4eab789b2254981a3b3658cbb348b` |
| MEAS `methodology.md` | `093532de7ae3875472cf5f23fa043d188d1694b8` |

The only tools/src/tests diff since eac is the explicit dictionary/ContainsKey contract, explicit F# key annotation, and exact report histogram map assertion. The frozen MEAS assessment subtree has no new delta in this interval.

## Applied individual lenses and standards

**Spec alignment:** exact wrapper intent, complete telemetry populations, whole actual histogram identity and construction/current-request distinction are preserved. Existing compiler language, work and admission contracts remain authoritative. No future fuzz/control absence or pending budget becomes clearance.

**Strategic maintainability:** repairs remain at the sole wrapper and existing test predicates/maps, using the unchanged generator, real report/session, query-family and telemetry owners. No duplicate mechanism or semantic accounting change was found.

**Test adequacy:** the true wrapper boundary still has five admissible/omitted/empty/null selections, live telemetry has 28 N5 consumer projections, exact histogram equality now rejects the nearest extra/missing-key neighbors, and the type annotation preserves the intended family assertions. None substitutes for actual I4b build/focus/harness/check results. I4's failed counts/absence remain distinct.

The required standards are unchanged blobs versus eac and retain their earlier fully read/applied identities:

| Standard | SHA256 |
| --- | --- |
| `development/fsharp-code-standards.md` | `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d` |
| `development/buk-code-standards.md` | `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23` |
| `development/buk-stdlib-code-standards.md` | `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b` |

F# explicit types, preserved owners/work order and meaningful negative/boundary tests apply. Generated Buk/source authority and deliberately pinned fixture relations are unchanged. Std source/API/D5 enforcement is not changed or newly qualified. Original risk-tier, greenfield, orchestration, neutral review-language and ponytail rules remain applied.

Only bounded frozen source/Git/text/JSON-metadata/blob reads were performed. No compiler, test, benchmark, heavy command, writer contact, merge or tracked/member mutation was performed by this reviewer. This new original is written only in ROOT's ignored execution directory; prior reports are not overwritten. Actual I4b results require separate post-RELEASE reconciliation against their precise tuple.

Skipped: running I4b and final personal row/benchmark/post-PERF review. Risk: all source dispositions remain provisional until the actual new build and bounded report/wrapper/telemetry evidence settle.
