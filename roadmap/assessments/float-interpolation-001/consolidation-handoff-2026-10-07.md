# FLOAT-001 / INTERP-001 interim consolidation handoff

Worker B, `slice/float-001`, `F:/Buk-worktrees/float-001`, initial/base commit
`4972dbcc5f7c74685849201647009906e4d4f860`. On 7 October the human directed
the workers to open their incomplete PRs without finishing every check or bug
fix, hand off to Astra for integration, then use one consolidation worker.
This supersedes the earlier per-worker REVIEWED/READY/S3 sequence for interim
integration. This branch has **no final review clearance or S3 receipt**.
The final committed HEAD/tree and PR URL accompany the coordinator HANDOFF;
they cannot be embedded in their own commit. Preserve this worktree and its
ignored evidence. Astra alone merges; B does not rebase or land.

## Implemented and exercised

- IEEE f32/f64 identities, 4/8-byte layouts, direct contextual decimal rounding,
  delayed f64 default, exact representation constants and unary negation,
  arithmetic/comparisons/remainder, named math, bits and explicit conversions.
  Floats cannot acquire canonical Eq/Ord. LLVM uses ordinary IEEE operations,
  fused MulAdd and no fast-math/contraction. The float corpus covers NaN,
  signed zero, overflow, conversion widths/bounds and narrowing ties/subnormals.
- Non-generic ordinary Buk float rendering, thin generic Display shells and
  f/e/g/shortest presentation. Capacity/precision-324 and f32/f64 extrema,
  halfway cases, public general precision zero and invalid public radix cases
  passed. Public radix 0/1/128 panic before trusted UTF-8 construction.
- One interpolation lexer/parser with nested expression and brace handling;
  static formatter/specifier selection; typed ordinary FormatValue/FormatPair/
  FormatSpecValue products; distinct WriteFormat/AppendFormat; String.Format
  with explicitly named storage. TextWriter retains one Write(StringView) slot.
- Readonly captures retain exact typed View and tracked place/backing. Computed
  values use existing MIR local/statement-scope materialization. Holes evaluate
  once, left to right, all before the first write. Take/Change capture markers,
  escaping owner backing, retained loans through aliases/later holes and fresh
  MustDrop capture without disposition reject. Named MustDrop capture/wrappers
  and nested/transitive backing negatives passed.
- NativeCollectionTests observes cleanup after sink and later-hole failure,
  once-only evaluation and no formatting allocation in the exercised direct
  route. Owned materialization observes named storage, normal release, initial
  allocation failure and later builder-growth failure, including no invalid or
  double release. Its C shim honestly supports in-place HeapReAlloc.
- Windows native C.Float/C.Double bridge tests preserve widths, negative zero,
  NaN bits and numeric results. Source-deleted generic float constants,
  arithmetic and closures passed. Generic interpolation deletes library and
  Kernel sources and verifies each byte of `42:1.25`, including the move-only
  nominal formatter and a sink whose associated Error is Never.
- HIR/MIR mutation tests reject malformed float bits/arity/domain/width and
  readonly-capture payload/authority/untracked-place errors. Projection tests
  reject bad f32 constant bits/payloads and malformed instantiated float bodies.
- bsum/Weave output migrations retain existing output contracts. The separate
  bsum statistics example composes the current internal Aggregate source and
  has exact native outputs for unequal inputs, combined ratio 4.33 and empty/
  blank n/a cases. Rift's three direct noalloc report cases remain unchanged
  and passed in the latest broad focused run.

See the [acceptance manifest](README.md), slice specs and canonical language/Std
owners for the full contract. Executed scope is Windows; a source-free check is
not fresh-process distribution qualification or Linux execution.

## Implemented but awaiting verification

| Item | Reproducer / expected result | Owner and last diagnosis |
| --- | --- | --- |
| Three fixes after the last 275-case run | `test -Filter 'FullyQualifiedName~NumericPolicyTests\|DisplayName~semantic identity minting\|DisplayName~bsum summarizes'`; all must pass. No post-fix test invocation was started. | NumericPolicyTests now replaces obsolete `const Value = 1.5` refusal with forbidden `1.5 + 2.0`; imported-library qualification also exports f32/f64 literal constants. Buk.sln now lists the statistics example. compiler-primitives.json now records the two exact canonical product-demand uses and diagnostic rendering use. These changes built successfully in the final locks invocation. |
| Complete checkpoint after repairs | `check` must pass truth, format, build, architecture, scalar regeneration, locks, diff and gate tests. Last check failed 2/33 before the repairs. | The later 275-case run passed both fact-producer ratchets: use the shared exhaustive MirValue.isViewRead classifier and MirInstruction.declaration; obsolete MirTransforms allowlist entries were removed. Do not add a new wildcard/size exception. Final format passed; final lock check passed 10/10. No new complete check ran. |
| Whole-lib strict numeric policy and SB15 delta | `numeric-policy -Strict -Output <report>` on the integrated candidate; zero violations, full target qualification and honest ImportedBytes provenance. No candidate report was generated. | NumericPolicy recognizes float tokens, including in holes; classifier/range tests passed. The old malformed/unsupported float-literal test was outdated. D25 forbids reconstructing 4972 solely for a baseline. Preserve compiler/graph/inventory differences when comparing to an authentic pre-B report. |
| Integrated PR66 capture/backing behavior | Re-run the float/interpolation corpus, source-deleted generic capture and native cleanup cases after integration. Retain caller backing and reject local escape without early/double cleanup. | This branch has NOT incorporated PR66. Reuse MirInitializeLocal versus overwrite, MirFacts.StorageActivations MAY-freshness/scope ends, computed-Copy argument backing and source-bearing pattern owners. Do not create a parallel lifetime algorithm. |
| Linux ABI/link/runtime | Existing native float bridge and float/interpolation corpus filters under `linux-test`, when the consolidation plan schedules them. Exact IEEE values, output and cleanup must match Windows. | C.Float/C.Double layouts and LLVM operands are implemented; LinkPlan creation AND replay include Linux `-lm`. Windows SDK linker identity includes UCRT. Linux native was not executed; no Linux behavior or coverage is claimed. |
| Source-free real typed writer failure and cleanup interactions | Add/use a bounded consumer of generic Report with a real typed-error writer that fails on a selected write; execute from source and with sources deleted, asserting exact failure and resource releases. | The general mechanism exists and direct native typed-failure/cleanup passed. The current deleted-source consumer exercises Never, exact bytes and a nominal move-only formatter. Combined source-free typed-error, computed-owner cleanup, maximum presentation and generic nesting interactions are not yet evidenced; no current failing case is known. |
| Final independent review/attestation/S3 | Three independent distinct surfaces under the live policy; exact candidate/standards hashes and evidenceClaims for new ledger states/IDs, then authentic stdlib-core receipt. | No final reviews, attestation, full suite or S3 were run. Current ledger rows are implemented with pending blockers; never relabel this interim PR as validated. |

## Missing or incomplete work

FLOAT-001 and INTERP-001 have implementations for the assigned finite feature
surface. Their **combined closeout is incomplete**: predecessor integration,
the verification matrix above, final review/evidence claims and authentic S3
publication remain. Broader combined tests may reveal additional bugs; the
passing bounded cases do not imply full-suite clearance. There is no known
assigned language feature silently omitted and described here as only a test
failure.

Whole-repository `try`/`await` migration belongs to the C/consolidation work,
not this branch. Current B sources still use the predecessor failure spelling;
merge the semantic owner before migrating bsum/Weave/statistics/Std formatting.
The statistics Main catches its Run failure with exit 2, so error-rendering
Main changes in A need deliberate integration. Preserve the program's exact
golden output rather than uniformly rewriting literal writes.

## Confirmed failures and resolved diagnosis

The last broad run was **275 executed, 272 passed, 3 failed, 0 skipped**. Its
failures were the obsolete numeric-policy float-constant negative, the missing
statistics solution item and three missing inventory admissions. They are
repaired in the frozen source but **not test-rechecked**. No additional runtime
defect is presently confirmed within the executed B surface. Do not infer
clearance from that statement.

The source-free specialization loop is resolved in the exercised consumer:

1. MIR039 was caused by a missing concrete nested method-generic conformance
   application. `internConcreteConformanceMethods` now selects canonical method
   slots/arguments, uses the shared structural substitution catalog, and follows
   only direct applications reached from executable/selected generic bodies.
   An outer FormatPair method existed; the inner typed View formatter's concrete
   recipe did not. Seeding every imported recipe instead reaches unused iterator
   methods and is rejected (MIR051); it is not the repair.
2. After that repair MIR009 reported duplicate **LocalIds**, not duplicate
   FunctionIds, BodyIds or imported-function collisions. The shared discovered
   application factory now allocates fresh parameter/declaration locals through
   SemanticContext for each concrete body, including lowered snapshots.
3. Fresh IDs still collided because MirLowering's record evaluated Context
   before later FunctionApplications allocated snapshot locals. The returned
   record now publishes the completed localContext frontier. The subsequent
   eight-case and 275-case runs passed the deleted-source interpolation case.
4. Earlier BKI201 was missing closure over generic type constraints, including
   StaticFormatValue. ProjectionClosure/ProjectionGenericVerify traverse those
   constraints. Boundary type containment remains storage-based. Earlier
   HIR048 classified readonly capture of an existing owner as a transfer;
   HirTypes.containsTransfer treats BorrowPlace as observation, while evaluation
   exit analysis still recurses. Native later-hole cleanup then passed.
5. Imported generic Copy prerequisites now use existing HIR representation facts
   from the completed/generated snapshot and ordinary constrained conformance
   selection. MIR uses existing copyQueries/Copy bounds and materialized types.
   Do not invent an independent Copy classifier or weaken MIR admission.

Temporary eprintfn identity/dispatch tracing was removed. Preserve the original
trace logs below if an integration regression needs comparison. Never omission
in an earlier Sink fixture was itself malformed: TextWriter's Error=Never slot
still requires matching `fails Never`; the current fixture preserves it.

## Decisions and incoming overlaps

- D14 / FB1: nearest-even machine arithmetic and RoundFrom; Round halfway away
  from zero; directional Floor/Ceil/Trunc; exact From only for the whole source
  range; TryFrom accepts finite, integral, in-range values; totalOrder by bits;
  Min/Max one-NaN and signed-zero rules; fused MulAdd, fmod remainder, no implicit
  casts/contraction or arithmetic NaN-payload guarantee.
- D14 / FB2: literal/reference/sign-negation constants are bit-exact; reject
  arithmetic/math/conversion const folding pending native bit-parity evidence.
- D14 / IB1: nominal DisplayFormat and one TextWriter.Write slot; distinct
  WriteFormat/AppendFormat; default shortest/-0/nan/inf/-inf, fixed `.2`, f/e
  fractional precision, g significant precision/default 6/zero normalized to 1,
  maximum 324; x/b unsigned. Public presentation guards share the rendering core.
- D16 / IB2: exact internal readonly place capture through existing ownership,
  loans, backing, materialization and cleanup; no backend-only alloca, public
  constructor, authority restoration or type erasure. All holes precede writes;
  fresh MustDrop needs explicit disposition; no Take/Change holes.
- D22 / IB3: Rift Report retains direct Output.Write and all three existing
  noalloc/failure tests. Its interpolation adoption is recorded in
  GENERIC-EFFECT-001. Std.Testing has no assembled message output to migrate.
  Allocation counting covers the exercised core, not arbitrary nonallocating
  sinks/user formatters or generic effect inference. Do not add an effect solver,
  name exception, weaker/deleted test or fake noalloc summary here.
- D23 / FB3: bsum statistics remains outside production src; the existing native
  test composes current aggregate source only in its ephemeral package. Exact
  integer totals precede RoundFrom/division; count all bytes including terminators
  and blanks per nonblank data line, zero => n/a before division. No new switch,
  table column, public package, copied scanner or exported internal API.
- D25: absent initial numeric-policy baseline is not a blocker. The preserved
  PR66 report is a historical reference, not an already-B-integrated 'before'.
  The former planned A-final-S3 predecessor baseline is superseded by the new
  consolidation workflow; Astra must select and name actual comparison evidence.

PR66 (`5b05b3e56f74cf82538adcd1763d7945bb3edd65`) and borrow precision are
incoming prerequisites. Expect overlap in MirLowering, MirModel, MirFacts,
MirMaterialization, MirContracts, MirFlow/ValueVerification, Borrow* producers,
HIR/Binding/Imports/Projection and ledgers. A changes shared parser/constant/
pattern/failure/entry owners. C changes generic dispatch, effects, errors and
await/try; inspect Never specialization and matched effect ceilings together.
Preserve B's exact floating operation/bit domains, authenticated ordinary product
identities, scope capture and final Context frontier when reconciling.

## Actual final commands and retained evidence

All commands used the worktree harness with DOTNET_PROCESSOR_COUNT=1 and both
DOTNET_DefaultStackSize/COMPlus_DefaultStackSize=2000000. The commands below
record runs; they are not requests for B to restart them.

| Last invocation | Actual result / preserved log |
| --- | --- |
| `format` | Passed; 0 production files / 1 test file formatted in the last run, no errors. [log](F:/Buk-worktrees/float-001/.buk/float-final-format.log) |
| `check` | Truth, format, build and architecture passed; gate tests 33 total, 31 passed/2 failed (before subsequent ratchet repairs). [log](F:/Buk-worktrees/float-001/.buk/float-final-check.log), TRX `769b770b361c4b9088670feb468fb222`. No final successful checkpoint. |
| Focused `test` (exact filter below) | 275 total, 272 passed/3 failed, 0 skipped, 89.4s test invocation. [log](F:/Buk-worktrees/float-001/.buk/float-final-focused.log), [TRX](F:/Buk-worktrees/float-001/.buk/test-results/3a9d4a9b61484151a79f4c7b81aea379/k3nig_NULLPTRXDE_2026-10-07_19_09_06_net10.0.trx) |
| `locks -Apply` (already active when handoff arrived) | Finished cleanly. Full Release build 92.6s, 0 warnings/errors; ReadyToRun 13.5s; PASS lock-check: 10 tracked locks current, stale ones regenerated. [log](F:/Buk-worktrees/float-001/.buk/float-final-locks.log). This is the final build; no post-fix tests were started. |

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~FactProducerGateTests|FullyQualifiedName~CompilerPrimitiveInventoryTests|FullyQualifiedName~NumericPolicyTests|DisplayName~floats/|DisplayName~interpolation/|DisplayName~HIR float|DisplayName~MIR float|DisplayName~shared capture|DisplayName~source-free float bodies|DisplayName~projected f32 constants|FullyQualifiedName~GenericCopyBoundTests|DisplayName~float C bridges|DisplayName~interpolation evaluates|DisplayName~owned interpolation|DisplayName~Rift reports|DisplayName~bsum|DisplayName~Weave|DisplayName~generic interface method|DisplayName~authenticated source type identities|DisplayName~authenticated protocol identity'
```

Other useful preserved ignored evidence:

- [frontier/capsule run](F:/Buk-worktrees/float-001/.buk/snapshot-frontier-capsules.log):
  eight tests passed, TRX `590b5791c1084e4daeb1ca4808dc826d`.
- [owned-allocation successful TRX](F:/Buk-worktrees/float-001/.buk/test-results/28f930acc57641ccbacf6c2abe970c87/k3nig_NULLPTRXDE_2026-10-07_18_42_41_net10.0.trx):
  owned allocation, direct cleanup and generic-method cases passed. The earlier
  [owned/dispatch log](F:/Buk-worktrees/float-001/.buk/reachable-methods-owned-allocation.log)
  failed two of three: the fixture's HeapReAlloc stub rejected normal growth,
  and the source-free case still lacked the final Context fix. Do not confuse
  that intermediate failure with the subsequent passing TRX.
- [statistics successful TRX](F:/Buk-worktrees/float-001/.buk/test-results/19bc803474c6484490b6269dbe04f8ed/k3nig_NULLPTRXDE_2026-10-07_18_28_53_net10.0.trx)
  and [boundary TRX](F:/Buk-worktrees/float-001/.buk/test-results/4e2f08ca5b4a402f82f3db7b40e61903/k3nig_NULLPTRXDE_2026-10-07_18_33_04_net10.0.trx):
  statistics and float boundary cases passed respectively; the latter still had
  one source-free failure before the final frontier repair. The earlier
  [example log](F:/Buk-worktrees/float-001/.buk/float-capture-example.log)
  records pre-repair fixture failures, not those successful reruns.
- [original dispatch facts](F:/Buk-worktrees/float-001/.buk/dispatch-recipe.txt),
  [method-generic trace](F:/Buk-worktrees/float-001/.buk/method-generic-capture.log),
  [local collision trace](F:/Buk-worktrees/float-001/.buk/concrete-local-allocation.log),
  [identity/capsule trace](F:/Buk-worktrees/float-001/.buk/function-identity-float-capsule.log).
- [PR66 numeric baseline](F:/Buk/.buk/orchestration/2026-10-07/numeric-baselines/pr66-numeric-policy.json)
  and [provenance](F:/Buk/.buk/orchestration/2026-10-07/numeric-baselines/README.md):
  strict/compliant, 0 violations, ImportedBytes 12,845,495; mirWork 4,519,379;
  raw SHA256 `2cdacc0d5aeceb8e7f18f9d9c26c9103c15590c77f054fa852208f45b7c251ab`.

## Review state and out-of-scope facilities

The sole reviewer, `gpt-6.1-sol`, XHIGH, `/root/language_review`, completed two
bounded read-only preliminary turns on the uncommitted branch based on 4972;
no exact reviewed tree/commit attestation or final report was produced. Its
preserved findings are public radix validation, public g=0 normalization and
float capacity/conversion/zero/NaN boundary evidence. Repairs and focused tests
for those passed; this is not independent final recheck clearance. The other
two final reviewer agents were never spawned. All agents and invocations are
stopped at handoff. No new review, measurement, build/test expansion, full suite,
S3, rebase or land will be started by B.

Genuinely deferred roadmap facilities: number parsing (PARSE-001), generic
effect inference/Rift adoption (GENERIC-EFFECT-001), Debug, WriteRune as a
TextWriter default, runtime/localized format strings, transcendental math,
SIMD/fast-math, i128/u128 and broad fresh-process distribution. Rejecting
unproved float constant arithmetic is the decided contract, not an accidental
missing constant evaluator. Linux execution and final verification are pending
coverage obligations, not deferred language functionality.
