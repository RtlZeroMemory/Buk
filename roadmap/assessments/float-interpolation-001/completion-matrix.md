# FLOAT-001 / INTERP-001 completion matrix (PR68)

This matrix is kept by the Claude takeover writer on `slice/float-001`, starting
7 October 2026 at `be54b458` (base PR65 `4972dbcc`). It has one row per item of
the [consolidation handoff](consolidation-handoff-2026-10-07.md) and per member
acceptance obligation of [FLOAT-001](../../slices/FLOAT-001.md) and
[INTERP-001](../../slices/INTERP-001.md).

Dispositions:
- `open`
- `implemented-unverified`
- `done` (executed evidence)
- `invalid-input`
- `obsolete-oracle`
- `dependency(<PR/owner>)`
- `out-of-scope(<reason>, <spec>)`

Evidence names the exact tests, the run (TRX id under `.buk/test-results/`) and
the executed counts as passed/total. The counts come from the TRX rows. All
runs are Windows x64 unless a row says otherwise. Historical failures are kept
at the end.

Runs referenced:

| Run | Selection | Result | TRX |
| --- | --- | --- | --- |
| T1 | broad focused (handoff filter + identity minting + new source-free test) | 271/276; 5 failed (see history) | `4d7c6bc8216f44928bb97b63cc15df89` |
| T2 | `shared capture` + `generic interpolation report` | 7/7 | `e5f0de6f3bdf4ef8abb70a9fcb6c97da` |
| T3 | MIR/projection regression: `Category=MIR\|Projection\|MemorySafety\|BorrowCore`, MirVerifierTests, GenericCopyBoundTests | 1223/1224; 1 stale golden (see history) | `4d159a6634a34182ab8ef80e1a629cbd` |
| T4 | T1 selection + `sealed phase fingerprints`, after B/A/relock | **277/277** | `c440692121764e5f9abdb5730605fd6e` |
| T5 | portable shims: `interpolation evaluates`, `owned interpolation` | 2/2 | `ba0c4e3dcb5b4dae8dc837f4e1899a8c` |
| T6 | `interpolation rejects unformattable` | 2/2 | `4a119a7dec66479ba59674f8b2537d34` |
| N1 | `numeric-policy -Strict` on `4021df94`'s lib | compliant, 0 violations, 40/40 qualifications, 0 unqualified; mirWork 7,116,952; ImportedBytes 13,370,157 | `.buk/takeover-numeric-strict.json`, SHA-256 `a45ea99882465d2782a2196bb433507186304cbafff78636349d19e9bcfb6fe6` |

T4's 277 rows:
- corpus: 39 (all `floats/` and `interpolation/` cells);
- NumericPolicyTests: 135;
- FactProducerGateTests: 28;
- CompilerPrimitiveInventoryTests: 18;
- GenericCopyBoundTests: 15;
- HIR/MIR float: 8;
- shared capture: 6;
- source-free float and projected f32: 6;
- the remaining native dogfood, startup and identity rows.

## Handoff items

| ID | Item | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- | --- |
| H1 | Recheck the three post-275 repairs | done | NumericPolicyTests, Buk.sln, compiler-primitives.json | T1/T4: NumericPolicyTests 135/135, `semantic identity minting` and CompilerPrimitiveInventoryTests 18/18, `bsum summarizes` and statistics passed | |
| H2 | Complete `check` checkpoint | done (per candidate; rerun on each) | harness gates | First takeover check (gate tests 33/33, TRX `443f0f3059704efbb1027b5a28312ee1`) stopped at stale locks after the Kernel edit; relocked in `2348d11c`. | Final `check` runs on the final candidate after the predecessor merges. |
| H3 | Whole-lib strict numeric policy and SB15 delta | done (pre-predecessor candidate; final ERA1 tree rerun) | NumericPolicyService, lib, MIR owners | N1; ERA1 final tree: compliant, 40/40, mirWork 9,648,558, ImportedBytes 14,041,611 (integration record row NUMERIC) | See "Numeric-policy capacity" below. |
| H4 | Integrated PR66 capture/backing behavior | done | MirLowering `materializeOwnedTemporary` (MirInitializeLocal, statement scope) | T4: interpolation corpus 28/28, `interpolation evaluates…`, `owned interpolation…`, source-deleted generic capture, MIR/HIR shared capture | The shared-capture MIR forge was stale after PR66, because `let` now lowers to MirInitializeLocal. The forge was updated, not weakened. |
| H5 | Linux ABI/link/runtime | done (ERA1 Linux lane, run `f0b3b2bb` 90/90: the float C bridge test, the floats and interpolation corpus; outside the S3 profile) | AbiPlan, LinkPlan, LLVM | | The `linux-test` run is scheduled near-final. The two allocation shims were made portable for it (`ef8af88b`, T5). |
| H6 | Source-free real typed writer failure and owner cleanup | done (Windows) | NativeCollectionTests | T2/T4: `generic interpolation report surfaces typed sink failure and releases owners with sources deleted` | Covers nested generic Report/Inner, typed `SinkError.Full(at)`, an exact written prefix, padded signed zero, `.2` precision and one owner release on both routes. Runs from source and with the library and Kernel sources deleted. |
| H7 | Final independent review, attestation, S3 | dependency(coordinator) | coordinator | | |
| H8 | Docs and ledgers reconciled to executed evidence | done (pre-merge candidate) | language/types.md, language/c-abi.md, std/formatting.md, language/syntax.md, status ledgers | | Specs `Status: landed`; CONTEXT.md and project-state gaps removed; roadmap lane rows; ledger rows stay `implemented` (no S3 receipt yet), pending-review blockers removed, Linux not claimed. Merge deltas rechecked after PR69/PR67. |
| H9 | Predecessor merges PR69, PR67 | done (ERA1 integration steps 1-3: PR69, PR67 and PR68 merged on one branch; ERA1 final review s3-F3) | coordinator | ERA1 integration record, merge sequence | PR66 is merged (`a2d95a5f`). |

## Resolved diagnoses carried from the handoff

| ID | Mechanism | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R1 | Nested method-generic conformance closure (`internConcreteConformanceMethods`) for MIR039 | done | T4: GenericCopyBoundTests 15/15, including the deleted-source interpolation `42:1.25` | It interns only concrete applications reached from executable bodies. |
| R2 | Fresh body LocalIds for discovered applications (MIR009) | done | T4 (same cases) | |
| R3 | Completed localContext frontier in MirLowering | done | T4 (same cases) | |
| R4 | Projection closure over generic constraints (BKI201) | done | T4: `generic interface method…`, `projected f32 constants` | |
| R5 | Readonly capture is observation (HIR048); imported generic Copy facts | done | T4: `interpolation evaluates…` (later-hole cleanup), GenericCopyBoundTests | |
| P1 | Public radix validation | done | T4: `public-radix-{0,1,128}-panics` corpus | |
| P2 | Public g=0 normalization | done | T4: `static-presentations`, `boundaries-and-render-capacity` | |
| P3 | Float capacity/conversion/zero/NaN boundaries | done | T4: `boundaries-and-render-capacity`, `checked-conversion-matrix` | |

## FLOAT-001 acceptance

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| F1 | NaN comparisons | done (Windows) | T4 `run/floats/ieee-arithmetic` | |
| F2 | Signed zero preserved | done (Windows) | T4 `ieee-arithmetic`, `named-math`, `float C bridges…` | |
| F3 | Overflow to infinity without panic | done (Windows) | T4 `ieee-arithmetic` | |
| F4 | TryFrom boundaries (NaN, inf, fractional, out of range) | done (Windows) | T4 `checked-conversion-matrix`, `conversions-and-order` | |
| F5 | Rounding directions (D14) | done (Windows) | T4 `named-math`, `conversions-and-order`, `literal-const-bits` | |
| F6 | FFI round trip of float and double | done (Windows; Linux in the ERA1 Linux lane, run `f0b3b2bb`) | T4 `float C bridges retain width signed zero and NaN bits through host ABI` | Linux under H5. |
| F7 | Constants under FB2 | done | T4 `literal-const-bits`, `fail/floats/const-arithmetic`, `projected f32 constants…` | |
| F8 | Literal spelling, inference, located negatives | done | T4 `contextual-inference`, `decimal-text`, `fail/floats/malformed-exponent`, `fail/floats/eq-conformance` | |
| F9 | Numeric policy recognizes float tokens | done | T4 NumericPolicyTests 135/135; N1 | |
| F10 | Flagship statistics (D23) | done (Windows) | T4 `bsum statistics example combines exact totals before rounded division` | |
| F11 | Docs/ledger `lang.floats` | done | language/types.md, language/c-abi.md; `lang.floats` implemented | H8 |

## INTERP-001 acceptance

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| I1 | Holes of every admitted Std DisplayFormat type and nominal user conformers | done | T4 `all-scalar-displays`, `default-values`, `must-drop-named-and-wrappers` (user Token), `public-format-product`, source-free move-only Token | |
| I2 | Unknown specifier rejected statically | done | T4 `fail/interpolation/unknown-specifier`; T6 SEM344 | |
| I3 | Non-Format hole rejected naming the type | done | T6 SEM342 message names `'Plain'`; T4 `missing-conformance` | |
| I4 | Brace escapes | done | T4 `expressions-and-escapes`, `unmatched-right-brace` | |
| I5 | Sink interpolation performs no allocation | done (Windows; exercised route only, D22) | T4/T5 `interpolation evaluates before writes and cleans owners…without formatting allocation` | |
| I6 | Once-only left-to-right evaluation before the first write; loans from capture | done | T4 `capture-once`, `later-hole-move`, `later-hole-mutation`, `alias-keeps-loan`, `interpolation evaluates…` | |
| I7 | `String.Format` with named storage and failure | done (Windows) | T4/T5 `owned interpolation allocates only named storage…`, corpus `owned-materialization` | |
| I8 | First-party adoption: bsum, Weave; Rift kept direct (D22); Std.Testing has no assembled output | done | T4 `bsum…` (4), `Weave…`, `Rift reports directly without allocation…` (3) | Rift interpolation is out-of-scope(GENERIC-EFFECT-001). |
| I9 | Docs/ledgers | done | std/formatting.md, language/syntax.md; `lang.interpolation`, `std.text-output` implemented | H8 |

## Numeric-policy capacity (coordinator decisions B and A)

The first post-merge `grants` failed: whole-lib mir-work exceeded the 10,000,000
limit at Std.Sys.Threading. Local, uncommitted instrumentation found the cause:
- Cumulative work was 11,279,943 at `be54b458` (pre-merge) and 11,275,797 at
  `a2d95a5f`, so PR66 was not the cause.
- Each of about 33 qualifications replays Kernel's work. Kernel grew from about
  85K (base Kernel source) to about 330K.
- Semantic-generic verification materialized 76 applications and kept 10. The
  other 66 were residual-generic DisplayFormat candidate requests: 21
  conformances × 3 generic `T.Display` sites in FormatValue, FormatPair and
  View.

The limit was not changed. Owner changes (`7efca8ca`), which are cross-PR
contracts for PR70:
- `MirMaterialization.materializeFunctionsWithWork` takes a new
  `MaterializationSelection`. `AllApplications` is unchanged.
  `ReachableApplications(roots, targets)` materializes only applications that
  a root or a materialized body targets, and keeps the AllApplications order.
- In `MirVerification.verifyUncheckedWithStructures`, the semantic-generic
  phase computes its roots first and materializes reachable applications only.
  It also memoizes `functionTargets` per body.
- `MirTransforms.resolveInterfaceCalls` no longer rescans functions already in
  the monotone Panic fixpoint.

Safety argument for reachable materialization. The change reduces work; it
does not weaken the verifier. Seven facts support this:

1. **Same verified set.** Before the change, semantic-generic verification
   already materialized every application, then kept only the `needed`
   closure (roots: the targets of every function and template, the concrete
   applications, Main, C exports, conformance bindings, interface methods and
   imported cleanup targets). Only that closure entered `effectiveFunctions`
   and was verified. The unreached bodies were built and discarded unverified.
   The new selection computes the same closure from the same roots and the same
   `functionTargets`. Test V1 (below) shows it returns exactly that subset, in
   the same order and with the same bodies.
2. **No artifact carries these bodies.** `verifyUncheckedWithStructures`
   returns its input body (`Ok body`). Materialized application bodies are
   local to verification, so no emitted or published artifact (MIR, LLVM,
   object, `.bki`, capsule) contains one. The equivalence check found
   byte-identical HIR, MIR, LLVM, facts, objects and executables, and `.bki`
   differing only in signer regions.
3. **Codegen materializes for itself.** Code generation consumes the
   instantiate phase (`MirTransforms.instantiateWithWork`), whose
   materialization is unchanged (`AllApplications`, concrete only). Its
   functions are then verified by the instantiated, specialized, primitive
   and codegen-ready admissions.
4. **Consumers materialize for themselves.** Projection and capsules publish
   HIR templates and the application recipe list, not MIR application bodies.
   A consumer that reaches an application the library left unreached
   instantiates it from the template in its own compilation, where its own
   pipeline materializes and verifies it.
   - Evidence: the deleted-source interpolation consumers
     (`interpolation generic readonly capture and precision survive deleted
     sources` and `generic interpolation report surfaces typed sink failure…`).
   - They reach Kernel's DisplayFormat candidate applications, such as the
     i32 and move-only Token Display for the consumer's sink. Those were
     unreached and unmaterialized in the Kernel library, and the consumers
     verify and execute them (exact bytes, typed failure, owner release).
5. **One behavioral difference.** Materializing an unreached body could
   record a constant-normalization failure, which verification turned into an
   InvariantViolation. Such a body is now not materialized. A body actually
   reached (here or in a consumer) still normalizes its constants in its
   consumer's materialization. There, executable materialization rejects an
   unresolved constant ("…remains unresolved in executable materialization").
   No test in the T3/T4 selections relied on the removed rejection.
6. **Memoized targets.** `functionTargets` is memoized by the identity of the
   body object, and bodies are immutable within one verification.
7. **Panic fixpoint.** Membership in the Panic fixpoint is monotone, so
   skipping known members cannot change the fixpoint.

V1: `MirVerifierTests.reachable materialization is the needed subset of every
application` passed 1/1 (TRX `10680a17db8d49f8bf673962dd8a7779`).
- AllApplications materializes the two method-generic candidates A.Put and
  B.Put at Use's own W.
- ReachableApplications leaves both out.
- Otherwise the two selections return the same function identities, in the
  same order and with the same block counts as the needed filter.

SB15 (`99a45439`): FormatSpecValue's generic Display delegates width and
alignment to the non-generic `PlanPadding`. The other float/format generics
were already thin shells over Render32/Render64/UnsignedText/SignedText.

Equivalence check (`.buk/equiv/`): bsum, Rift, Weave and a Kernel-only program
were built with the compiler with and without B.
- HIR, MIR and LLVM emission, `facts check`, objects and executables are
  byte-identical.
- `.bki` files differ only in the 64-byte regions that also differ between two
  runs of one compiler (signer/trust).

Result (N1): mirWork 7,116,952 (PR66 reference 4,519,379; 71% of the limit) and
ImportedBytes 13,370,157 (PR66 12,845,495; +4.1%). Further owner-level headroom
would come from the binder's eager per-implementation requests for
method-generic interface calls. That is pre-existing behavior and is not changed
here.

Final ERA1 tree (the four PRs, RECURSIVE-STORAGE-001 and CALLABLE-ENV-DROP-001
combined): mirWork 9,648,558 (96.5% of the unchanged 10M limit) and ImportedBytes
14,041,611, compliant with 40/40 qualifications (integration record row NUMERIC).

## Integration log

- 7 October: merged origin/main PR66 `5b05b3e5` as `a2d95a5f`. Conflicts:
  - BodyBinding compound fixed-array index snapshot: adopted PR66's receiver
    and dynamic-index snapshot. A float constant is never an index.
  - compiler-primitives.json: kept both the MirViewReplace and the BorrowPlace
    rationale and rules.
  - MirModel.payloadWrites: gained the float cases.
  - Interpolation capture already used `MirInitializeLocal` through
    `materializeOwnedTemporary`. No parallel lifetime pass was added.

## Historical failures

- Pre-takeover broad focused run: 275 executed, 272 passed, 3 failed (TRX
  `3a9d4a9b61484151a79f4c7b81aea379`).
- Pre-takeover `check`: gate tests 31/33 (TRX `769b770b361c4b9088670feb468fb222`).
- Post-merge `grants`: capacity, mir-work over 10M (see above).
- T1: 5 failures.
  - Four MIR shared-capture forge cases changed 0 instructions after PR66
    (stale forge, updated).
  - One new source-free test used a width on a generic hole, which the
    language rejects with SEM344 ("does not support a static presentation").
    The test was corrected to pad a concrete f64.
- T3: `sealed phase fingerprints…` golden mismatch from the f32/f64 builtin
  identities. This shows from the generic phase, before any MIR change.
  Goldens updated in `f60dea42`.

## Review round 1 findings (consolidation-r1, candidate `9ccf40ad`)

Runs: R2-A, the broad affected selection (T4 filter plus SourceSyntaxTests,
`scalars/`, `tuple`, the new MIR tests and the hole diagnostics): 594/598, TRX
`75056837be3e498aa9c7223ae7324dc6`. Its four failures were authoring errors in
new tests (a `view` keyword used as a name, `true.Render` lending a computed
receiver, an unescaped newline). R2-B reran those 12 `public-`/`bare-defaults`
cases: 12/12, TRX `eea88bef040e468bbd379418de71bf8c`. "Before" runs are on the
unfixed compiler.

| ID | Finding | Fix (owner) | Regression | Before | After |
| --- | --- | --- | --- | --- | --- |
| C1 | f64 `%` and other float libcalls crashed on domain errors (static libucrt, CRT never initialised) | CompilationHost.systemLibraryPaths links the self-initialising `ucrt.lib` (ucrtbase.dll) | corpus `run/floats/opaque-special-values` (opaque `%`, Round/Floor/Ceil/Trunc, MulAdd special values; f32 and f64) | exit 0xC0000005, TRX of `.buk/r2-before-c123.log` | R2-A pass |
| C2 | `t.0.1` lexed as a float | Lexer: a number right after a member dot is an integer member token | corpus `run/floats/nested-tuple-member`; SourceSyntaxTests `member positions and Unicode escapes keep their token kinds` (6) | SYN022/SYN013 | R2-A pass |
| C3 | `\u{..}` in interpolation text opened a hole | Lexer `escapeEnd`, shared by string and interpolation text; ERA1 merge-round minor: a malformed escape with its closing brace (`$"\u{zz}"`) runs to that brace, so it is SEM209 at the escape instead of LEX006 at the brace | corpus `run/interpolation/unicode-escapes`; `fail/interpolation/malformed-unicode-escape` (SEM209 at the escape); `fail/interpolation/malformed-unicode-escape-closed` (closed and unclosed `\u{zz`, SEM209 at the escape; LEX006 before the ERA1 fix); ERA1 run `c05f14fd` | LEX003 / no SEM209 | R2-A pass; ERA1 done |
| C4 | returned capture of a Look parameter gave MIR062 | MirRelationInference `TransparentBorrow` admits `MirBorrowPlace` (**cross-PR contract: PR69 rewrites MirRelationInference; keep BorrowPlace a transparent borrow of its operand place**) | corpus `run/interpolation/returned-parameter-capture` (direct and field), `fail/interpolation/returned-capture-outlives-move` (SEM202); GenericCopyBoundTests `returned generic interpolation capture borrows its parameter with sources deleted` | MIR062 (`.buk/r2-before-c4.log`) | R2-A pass |
| C5 | Copy hole lending an owned temporary before an exiting hole gave HIR048 | BoundFlow.transferRequirements exempts BorrowPlace (the HirTypes rule); the interpolation binder applies the call-argument ordering contract to holes (SEM173) | `fail/interpolation/owned-temporary-transfer-before-exit` (SEM173); neighbour `run/interpolation/owned-temporary-before-exiting-hole` (borrowed temporary before an exit, Copy hole after) | HIR048 infrastructure | R2-A pass |
| C6 | Notation threshold | FB5 in float-text.buk; std/formatting.md | `run/interpolation/notation-thresholds` (10, 100, 120, 1e15, 1e16, f32 2^24+4, 1e-4, 1e-5 under default, g, .3g) | `1e+1`, `1e+2` per reviewer probes | R2-A pass |
| C7 | Inconsistent public guards | format.buk `RequirePlainSpec`/`RequireUnsignedSpec`, float radix, PlanPadding alignment | `public-{signed-radix,unsigned-style,float-radix,bool-precision,text-style,alignment}-panics`, neighbour `public-plain-configurations` | printed `-42`/`1.5` per reviewer probes | R2-B pass |
| C8 | Literal overflow silent | FB6 (**proposed**, default implemented; the decision stays open for the owner) in NumericBinding.floatLiteral; language/types.md | `fail/floats/literal-overflow` (SEM006 f64 and f32, and the exact f32 overflow midpoint 2^128 - 2^103, which ties to even and overflows), neighbour `run/floats/literal-underflow-and-extremes` (one below the midpoint is the largest f32, bits 0x7f7fffff); ERA1 run `c05f14fd` | `inf` per reviewer probes | R2-A pass; midpoint pinned at ERA1 |
| C9 | Spec digits escaped D5 | NumericPolicy classifies interpolation spec digit runs | NumericPolicyTests `numeric policy reports original token ranges…` new case `2.0,12,3,7,1_0,1.5,3` | not reported | R2-A pass |
| C10 | Exact-From negatives | tests | `fail/floats/{i32-to-f32,i64-to-f64,u64-to-f64,f64-to-f32}-is-not-exact` (SEM205), `run/floats/exact-from-widths` | (behaviour already correct) | R2-A pass |
| C11 | Missing matrix cells | tests | `run/interpolation/bare-defaults-and-maximum-precision`, `fail/interpolation/change-marker` (SEM121), `fail/interpolation/pack-across-await-write` (SEM202), `run/interpolation/hole-failure-enclosing-catch`, notation thresholds (C6), bsum statistics `mixed: bytes=7 data=2 ratio=3.50` | — | R2-A/R2-B pass |
| C12 | Stale docs | README worker/predecessor text and TRX, finishing-map, matrix H2 | — | — | done |
| C13 | Allocation counter ignored refused attempts | NativeCollectionTests shim counts every attempt; presentations must not attempt any | `interpolation evaluates before writes…` | — | R2-A pass |
| C14 | Duplicate constant, naming, encoding | `DecimalRadix` internal in FloatText, reused by Format; generator emits PascalCase (`F32SignMask`, `F64I8Minimum`); binder encoding cross-check | `run/interpolation/spec-encoding-matches-kernel`; `scalars` gate | — | R2-A pass |
| C15 | reachesPanic follows all successors | recorded in FB4 | MirVerifierTests `an interface invoke before a reachable panic keeps the caller's panic edge` and (ERA1) `a fallible interface invoke before a reachable panic keeps the caller's panic edge` (MirInvokeFailurePanic kept); ERA1 run `c05f14fd` | Not discriminating, by analysis and a mutant: `resolveInterfaceCalls` dispatches every non-erased interface invoke terminator to a direct invoke before classification, and bounded erased dispatch (pure, noalloc, no_panic, no_trap) lowers to an instruction-level call, so a base-like classification that stops at interface invoke terminators passes both tests (ERA1 mutant run `a7e59212`). The suspected base under-approximation is not reachable from source; the fallback stays as the conservative direction. | R2-A pass; ERA1 analysed |
| C16 | Imported Copy proof re-prepared per query | ImportedGenericHir memoizes prepared type facts per generated-collection frontier | existing GenericCopyBoundTests and source-free interpolation consumers | — | R2-A pass |
| C17 | Forges did not isolate rules | HIR/MIR shared-capture forges with valid control, exact codes, MutView-result forge | `HIR shared capture…` (4), `MIR shared capture…` (5) | — | TRX `700e9cbe6e2446f28330718e5725382a` 11/11 |

H2 correction: a `check` did pass on `9ccf40ad` (gate tests 33/33, TRX
`e9fea3526e064a8bb0f398db7abca088`); the final candidate reruns it.
