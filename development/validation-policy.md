# Validation Policy

This document owns validation stages, conditional lanes, receipts, reuse, and
stopping.

Use cheap checks while editing, one root profile on settled tracked input, and
never rerun unchanged evidence for confidence.

Compiler-refactor planning, roadmap reconciliation and code-standard prose use
`foundation` when no compiler source/project or executable behavior changes.
Do not rerun the compiler suite merely to re-establish the published baseline.
Actual F# extraction and comment adoption in production source use the matching
compiler profile once the bounded candidate settles. S0/S1 remain focused;
conditional lanes follow changed invariants, with no unrelated Cartesian matrix
or separate validation tower for each moved helper. A failed required check
still requires repair and the S3/receipt rules hold.

S0 edit loop: formatter, verified incremental Release build (the stamp is reused
or only changed projects rebuild; `check -Stage S0` never forces a full rebuild),
focused tests (`test -Affected`, `test -Filter`, corpus cases). F# uses
the pinned repository-local Fantomas 7.0.6 route because the pinned .NET SDK
reports F# projects unsupported by `dotnet format`; editors define no second
formatting truth.

Normal builds enable F# warning 1182 and treat it as an error. Remove unused
locals and helper arguments; retain required pattern slots and effectful
evaluation. This compiler check does not establish whole-program API reachability.

The format lane includes a checked `.fs` input/output fixture and the repository
command remains the single formatter entry point.

For repository-owned Buk source, Std, Runtime, dogfood, generated Buk, examples,
or public Buk API work, [Buk source code standards](buk-code-standards.md) are a
required policy input. S0/S1 editing should use the standard as a design
checklist; the tiered reviews cover the Buk-source ergonomics lens whenever Buk
source, language documents or standards change. This check is semantic and must
not be replaced by regex style policing.

S1 checkpoint: affected Release projects, relevant tests, focused architecture/
dependency checks, policy/reference integrity where changed, and git diff
--check.

S2 conditional: only triggered truth/docs, Buk-source ergonomics, borrow
soundness, projection/import/API diff, ABI/native, LLVM, benchmark,
async/runtime, unsafe/FFI, package graph, query invalidation, fuzz/negative-path,
and platform lanes.

The Buk-source ergonomics lane checks avoidable ceremony: forwarding `catch`,
per-function error wrappers, Result-as-universal-failure, Operation as the
default async wrapper, unnecessary relation annotations/cloning/erasure,
allocator plumbing, misuse of `use`, detached work, hidden allocation/dispatch,
and advanced language features used without a unique semantic need. Std/Runtime
must provide the paved low-ceremony surface even when a lower implementation
layer necessarily uses a power-road primitive.

Meta/derive changes trigger evaluator equivalence, stage stability, authority,
dynamic invalidation, hygiene, expansion cycles, cross-package executables,
artifact conflicts, generated-source maps, derive-imitability evidence, and
proof that generated Buk follows the same source standards as handwritten Buk.

S3 terminal: exactly one selected root profile after known findings are repaired,
the configured (tiered) review policy is satisfied, and truth reconciliation has
settled the tracked identity. S3 is the only stage that forces a full Release
rebuild. Its independent non-build checks run concurrently with the test suite.
The receipt follows that run. A slice branch then lands with `land` (verified
fast-forward of `origin/main`, which GitHub records as the PR merge); the
main-checkout route uses `publish`. CI and nightly jobs consume these same
profiles and receipts rather than becoming another truth system.

Measurement and qualification (optimization profiles, compile-time and runtime
corpora, Linux lanes, fuzzing) run as the nightly job, not as publication slices
(decision P6). A slice that changes performance-relevant code reports the
relevant measurements from the nightly baseline and its own focused runs.

Generated test output is disposable. `pwsh ./tools/buk.ps1 clean` lists stale
`.buk/test-artifacts`, `artifacts/tests` and unreferenced `.buk/test-results`
directories, and `clean -Apply` deletes them. The test helpers prune their own
artifacts older than `BUK_TEST_ARTIFACT_RETENTION_HOURS` (default 24).

Every implemented terminal profile includes Markdown reference integrity and
stale-contract checks. This makes the canonical Buk-source policy links part of
the validated tracked identity while leaving semantic ergonomics to the
configured author/independent check rather than a brittle token linter.

The ignored v2 JSON receipt binds prospective raw content, base commit, Git tree
(including modes/deletions), toolchain/platform, exact profile, executed steps,
command arguments, fresh TRX counts/report hashes, review-policy mode, attestation
hashes and timestamps.
Truth settles before S3 and is checked unchanged afterward. Unignored additions
are inputs; generated ignored files are outside that set and relevant artifacts
have their own hashes. Configured conditional lanes do not prove execution.
Linux execution uses an immutable container image and records its toolchain.
Historical v1 receipts remain historical evidence and cannot authorize v2
publication. Test reports are rechecked before receipt issuance and publication.

Std profiles also execute `numeric-policy` over the complete repository `lib`
tree in `strict` mode: zero violations, no file diagnostics, complete coverage
and passing target qualifications are required. Integer literals 0, 1 and 2 are
exempt (decision D5). Historical `report`
receipts may retain debt or failed qualifications and do not claim compliance.
The receipt binds exactly one
generation command, output hash, inventory identity, mode and result. Issuance,
publication preflight and the post-commit-hook check rediscover source membership
and revalidate target/native/authority inputs with the current built compiler.
Verification rejects stale Release inputs/outputs instead of rebuilding them.

Preserve the completed STD-MODERN-001 strict integration in later slices. Publication
rejects removal or downgrade of any previously strict profile regardless of
which profile is selected for the candidate. This machine gate complements the
complete source/API inventory and meaningful-name/ergonomics check;
it cannot replace those obligations or infer native execution from compilation.
`pwsh ./tools/buk.ps1 harness-test -WithCompiler` additionally runs the real
numeric-policy generation/receipt/publication fixture after verifying a current
Release build. The ordinary harness self-test remains available before builds.

A green receipt is reusable only while tracked content, toolchain, platform
requirements, profile definition, and relevant external inputs are unchanged.
The Release build stamp hashes the admitted project graph, explicit and discovered
compile inputs (including consumed ignored files), shared build/restore inputs,
restore assets, project reference assemblies, target outputs and toolchain.
Unsupported MSBuild imports/targets reject reuse. No-change and documentation-only
edits reuse verified outputs. Changed project inputs force their compilation;
dependents rebuild when the actual reference assembly changes, while copied
runtime outputs are refreshed. Changed restore, graph, SDK, build definitions or
outputs force locked restore and a full rebuild. Failed/interrupted builds issue
no stamp. `test` and compiler/native execution verify the current stamp. Content
and output bytes, never timestamps alone, authorize reuse. Test inputs and full
candidate identity are checked again after execution; a changed candidate cannot
acquire a terminal receipt.

Every test invocation gets a unique results directory. Missing/malformed TRX,
zero execution, all-skipped filters, failed/incomplete runs or disagreement
between counters and individual outcomes fails the invocation. Compile-only
acceptance cannot replace execution. Never relabel a failure as success from
exit code alone.

## Settled review and publication

`development/agent-workflow-profiles.json` owns the global review policy. Since
24 September 2026 the mode is `tiered`: the harness computes the minimum tier
(A/B/C) from the changed paths and requires one reviewer (A), one reviewer plus a
recorded mid-slice pre-review (B), or three distinct reviewers (C). See the
[slice review policy](slice-review-policy.md). Historical `strict` and
`deferred-combined` receipts remain valid history.

Copy `identity` values into the attestation after the candidate settles. The
tiered template is in the [review policy](slice-review-policy.md#attestation-format)
and the `buk-review` skill. The historical deferred-mode schema below is kept
for reading old receipts only:

```json
{
  "schemaVersion": "buk.review.v1",
  "reviewMode": "deferred-combined",
  "goal": "CORE-EXPR-001",
  "profile": "semantic-panic-trap",
  "baseIdentity": "<baseIdentity>",
  "trackedContentDigest": "<trackedContentDigest>",
  "treeIdentity": "<treeIdentity>",
  "paths": ["<every path emitted by identity>"],
  "unresolvedConfirmedFindings": [],
  "reviews": [],
  "authorStandards": [
    {"path": "development/buk-code-standards.md", "sha256": "<current hash>", "applied": true},
    {"path": "development/buk-stdlib-code-standards.md", "sha256": "<current hash>", "applied": true},
    {"path": "development/fsharp-code-standards.md", "sha256": "<current hash>", "applied": true}
  ]
}
```

`authorStandards` requires exactly one canonical path/current lowercase SHA256/
Boolean `applied: true` acknowledgement for both Buk standards. F# source,
project or standard changes additionally require the F# standard as shown above;
omit that third entry for other candidates. Missing, duplicate, aliased, stale
or string-valued acknowledgements reject settlement. Receipt and publication
recheck hashes and require their recorded mode to match the live policy.

These checks bind review to the current standards; they do not prove semantic
compliance. S08 completed the CORE-CONST-001/STD-MODERN-001 baseline. Subsequent
source changes must preserve the executed strict whole-Std numeric check and
complete source/API coverage, including both target source variants.

Tiered and strict modes require the tier's distinct independent reports,
required collective lenses, standard acknowledgements and zero unresolved
confirmed findings. Additionally, **each** review entry must contain the exact lens strings
`spec-alignment`, `strategic-maintainability` and `test-adequacy`; two other reviewers cannot
cover a missing individual check. The report supplies the [test scenario matrix](testing-strategy.md#required-scenario-matrix), canonical clauses,
material assumption/decision evidence, shared repair owner and justification for
any special handling, per [workflow](agent-workflow.md#specification-alignment-and-strategic-fixes).
The existing `buk.review.v1` lenses and hashed reports carry these checks; no
new receipt framework is introduced. Missing or case-mismatched individual
lenses reject review admission and publication. Harness self-tests exercise
omission by one reviewer while the others still supply the lens. This enforces
recorded coverage, not the truth of judgment: consolidation must verify reports. No mode reinterprets absent, incomplete or
stale reports as clear; they may remain as historical artifacts but are not receipt
evidence. Every known confirmed finding still requires repair or evidence-backed
rejection before attestation.

Exactly one S3 means one terminal run per settled candidate, not one attempt
regardless of failure. A failed S3 emits no passing receipt. Fix the cause,
settle the changed candidate, then run its S3. Do not repeat unchanged successful
towers or proceed to push after failure.

`publish` requires exact successful profile steps, intact executed test evidence,
unchanged toolchain/review policy/attestation/content/tree, ordinary index tracking (no
assume-unchanged/skip-worktree), and no unfinished Git operation. It supports
local main at the receipt base, or the exact single-child commit previously
created from that receipt for retry. It requires one identical origin fetch/push
URL; aliases and multiple destinations must be reconciled explicitly rather than
assuming they identify one repository. It checks the remote base, staged and
committed tree, pushes the verified immutable commit without force, then checks
the remote tip. A failed push preserves that commit.

`truth` checks structure and consistency; an evidence string alone proves no
test ran. The harness compares the two capability ledgers and project feature
states with the base commit. Every new implemented/validated state or evidence
ID requires one `evidenceClaims` entry in the review attestation:

```json
{"path": "status/language-capabilities.json", "id": "lang.panic-trap", "claim": "evidence:COREEXPR001.reservation-panic", "tests": ["<exact passing TRX testName>"]}
```

Put entries in an `evidenceClaims` array beside `reviews`; omit it only when
there are no new claims. State claims use `state:implemented` or
`state:validated`; project feature IDs use their feature keys. Each named test
must pass in that selected S3, and the receipt retains its TRX evidence. The author
attestation records meaning, native execution versus compilation, target breadth,
owner changes and claims honestly: matching a test name cannot establish those facts.
Unchanged historical evidence is not re-certified by a docs/harness receipt.
The protocol assumes trusted repository tools and honest reports; it cannot
cryptographically prove independent judgment.

After two similar failures, stop repetition, classify the stage, trace
producer/consumer typed facts, change hypothesis or invoke bounded read-only
recovery, then run only the smallest invalidated check.

The writer fixes confirmed findings with focused checks, then runs S3 once. A Buk-source
ceremony finding is confirmed when an existing paved composition preserves the
same semantics with less exposed mechanism; rejecting it requires a concrete
semantic reason.

Combined/strict review prompts follow [Neutral Subagent Review Language Policy](review-language-policy.md):
name the exact compiler invariant, phase, malformed input, ownership failure,
performance bound, or source-ergonomics question being checked. Neutral wording
changes no acceptance requirement; malformed inputs, forged phase data, negative
ownership cases, and verifier mutation tests remain required where the feature
contract makes them relevant.

Handoff reports profile, commands/results, receipt identity, triggered lanes,
reused evidence, blockers/nonclaims, diff-check status, and for Buk-source work
the ergonomics-check result plus retained explicit power-road mechanisms and
why they are necessary.

Unsafe/FFI changes trigger reason/trust, treaty/bindgen/meta, resource/borrow,
callback/completion, projection/header, target C-ABI, bidirectional Clang-oracle,
LLVM/native-library, and one-backend lanes as applicable. A call convention or
target is supported only with matching classifier and cross-language evidence.
Safe first-party wrappers are additionally checked against the source standard:
raw status/null/sentinel, Operation, allocation, or pointer machinery must not
leak into the paved surface without a unique capability reason.

SIMD/text changes trigger scalar-equivalence, SIMD memory safety, target/ISA,
UTF-8, Unicode iterator/data, builder ownership/backing, native path/C-string,
ordinal/ASCII/Unicode comparison, formatting direct-sink, explicit
globalization/ambient-state, query cutoff, MIR/proof/LLVM, and fresh-reader
lanes. Performance claims additionally require hardware-exercised benchmarks.

Temporal/concurrency changes additionally trigger TMV concept/DST/TZDB/clock/
Period lanes; crossing, Mutex, async synchronization, lock-order, atomic,
native-thread, Polonius, data-race, parallelism, and fresh-reader lanes. Target
atomics/native threading require platform execution. Timeout/cancellation tests
use fake monotonic time. Public contract changes verify `.bki`, API diff,
incremental cutoff, HIR/MIR/CodegenReady, LLVM order, and explain parity.

## Documentation gate boundary

The existing `design-reference-integrity` lane checks local Markdown file and
heading destinations and fenced-block structure. Harness self-tests inject
missing/corrupted targets; a passing link check does not establish correct prose
or valid Buk examples. Documentation migrations additionally review the
prose-preservation boundary in [agent workflow](agent-workflow.md#specification-preserving-documentation-changes).

The parser-backed admitted/rejected/future example corpus is a separate delivery
obligation of [formatter/source services](../roadmap/tooling-product-plan.md#documentation-example-qualification).
Until implemented and qualified, it is planned work, not an implied S3 check.
Documentation-only reconciliation uses the existing foundation profile; include
changed harness self-tests when the checker itself changes. Do not rerun an
unchanged compiler tower solely for prose restoration.
