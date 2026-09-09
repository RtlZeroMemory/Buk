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
still requires repair and the existing independent review/S3/receipt rules hold.

S0 edit loop: formatter, affected project build, focused tests/fixture. F# uses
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
checklist; terminal publication requires a settled read-only Buk-source
ergonomics review. This review is semantic and must not be replaced by regex
style policing.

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

S3 terminal: exactly one selected root profile after independent deep review,
root fixes, targeted rereview, and truth reconciliation have settled the tracked
identity. The receipt follows that run; then the writer commits and publishes
by pushing `origin/main`. Bootstrap uses no PR, merge queue, or CI gate. Later CI
must consume these same profiles and receipts rather than becoming another
truth system.

Every implemented terminal profile includes Markdown reference integrity and
stale-contract checks. This makes the canonical Buk-source policy links part of
the validated tracked identity while leaving semantic ergonomics to the
required independent review rather than a brittle token linter.

The ignored v2 JSON receipt binds prospective raw content, base commit, Git tree
(including modes/deletions), toolchain/platform, exact profile, executed steps,
command arguments, fresh TRX counts/report hashes, review hashes and timestamps.
Truth settles before S3 and is checked unchanged afterward. Unignored additions
are inputs; generated ignored files are outside that set and relevant artifacts
have their own hashes. Configured conditional lanes do not prove execution.
Linux execution uses an immutable container image and records its toolchain.
Historical v1 receipts remain historical evidence and cannot authorize v2
publication. Test reports are rechecked before receipt issuance and publication.

`semantic-generics-interfaces` and `stdlib-core` also execute `numeric-policy`
over the complete repository `lib` tree. Their `numericPolicyMode` is currently
`report`: a passed step may retain nonzero debt and failed compilation
qualifications, and cannot claim Std compliance. The receipt binds exactly one
generation command, output hash, inventory identity, mode and result. Issuance,
publication preflight and the post-commit-hook check rediscover source membership
and revalidate target/native/authority inputs with the current built compiler.
Verification rejects stale Release inputs/outputs instead of rebuilding them.

Final STD-MODERN-001 integration must settle both profile modes as `strict` and
execute the selected integration S3 with zero violations, no file diagnostics,
complete source coverage and every target qualification passed. Publication
rejects removal or downgrade of any previously strict profile regardless of
which profile is selected for the candidate. This machine gate complements the
complete source/API inventory and independent meaningful-name/ergonomics review;
it cannot replace those obligations or infer native execution from compilation.
`pwsh ./tools/buk.ps1 harness-test -WithCompiler` additionally runs the real
numeric-policy generation/receipt/publication fixture after verifying a current
Release build. The ordinary harness self-test remains available before builds.

A green receipt is reusable only while tracked content, toolchain, platform
requirements, profile definition, and relevant external inputs are unchanged.
The conservative build stamp hashes the full prospective input set, Release
outputs and toolchain. Changed inputs, missing/changed outputs or failed builds
invalidate it. Every stamp-producing build establishes current locked restore
and forces a Release rebuild; `test` and compiler/native execution first verify
that stamp. File existence/timestamps alone cannot authorize reuse. Narrowing
build inputs later requires measured cost and equally strong dependency proof.

Every test invocation gets a unique results directory. Missing/malformed TRX,
zero execution, all-skipped filters, failed/incomplete runs or disagreement
between counters and individual outcomes fails the invocation. Compile-only
acceptance cannot replace execution. Never relabel a failure as success from
exit code alone.

## Settled review and publication

Copy `identity` values into the review attestation after actual reviews settle.
This is a schema example; replace placeholders with real evidence:

```json
{
  "schemaVersion": "buk.review.v1",
  "goal": "CORE-EXPR-001",
  "profile": "semantic-panic-trap",
  "baseIdentity": "<baseIdentity>",
  "trackedContentDigest": "<trackedContentDigest>",
  "treeIdentity": "<treeIdentity>",
  "paths": ["<every path emitted by identity>"],
  "unresolvedConfirmedFindings": [],
  "reviews": [
    {"reviewer": "<actual reviewer A>", "lenses": ["correctness", "architecture"], "verdict": "clear", "report": ".buk/reviews/<slice>/semantic-architecture.md", "standards": [
      {"path": "development/buk-code-standards.md", "sha256": "<current hash>", "applied": true},
      {"path": "development/buk-stdlib-code-standards.md", "sha256": "<current hash>", "applied": true},
      {"path": "development/fsharp-code-standards.md", "sha256": "<current hash>", "applied": true}
    ]},
    {"reviewer": "<actual reviewer B>", "lenses": ["buk-source-ergonomics"], "verdict": "clear", "report": ".buk/reviews/<slice>/product.md", "standards": [
      {"path": "development/buk-code-standards.md", "sha256": "<current hash>", "applied": true},
      {"path": "development/buk-stdlib-code-standards.md", "sha256": "<current hash>", "applied": true},
      {"path": "development/fsharp-code-standards.md", "sha256": "<current hash>", "applied": true}
    ]},
    {"reviewer": "<actual reviewer C>", "lenses": ["evidence", "harness"], "verdict": "clear", "report": ".buk/reviews/<slice>/evidence.md", "standards": [
      {"path": "development/buk-code-standards.md", "sha256": "<current hash>", "applied": true},
      {"path": "development/buk-stdlib-code-standards.md", "sha256": "<current hash>", "applied": true},
      {"path": "development/fsharp-code-standards.md", "sha256": "<current hash>", "applied": true}
    ]}
  ]
}
```

Use only lenses actually reviewed. Correctness/architecture are required;
source/API and harness paths trigger their additional lenses. Required lenses are
collective properties of the complete review set; they are not tied one-to-one to
reviewer identities.

Every reviewer, regardless of lens, applies the general Buk source standard and
[Buk Stdlib code standards](buk-stdlib-code-standards.md) within the reviewed
scope. Every entry requires exactly one canonical path/current lowercase SHA256/
Boolean `applied: true` acknowledgement for each of those standards. F# source,
project or standard changes additionally require the F# standard as shown above;
omit that third entry for other candidates. Missing, duplicate, aliased, stale
or string-valued acknowledgements reject settlement. Reports must actually state
application and concrete findings/non-applicability; the writer must not invent
acknowledgements while assembling JSON. Receipt and publication recheck hashes.

These checks bind review to the current standards; they do not prove semantic
compliance. Existing Std numeric debt remains open until CORE-CONST-001 supplies
the compiler-backed check and STD-MODERN-001 migrates all sources. The final
whole-Std numeric check and complete source/API coverage are mandatory executed
gates before claiming modernization, including both target source variants.

The default terminal gate requires at least three distinct independent reviewer
reports. The reviewers may be local subagents, or a real independently supplied
human/external-model review whose report is faithfully stored under
`.buk/reviews/<slice>/`. The root may not author a report and label it
independent, invent a reviewer identity, or clear a finding on another reviewer's
behalf.

A platform/service event that prevents one local reviewer from running does not
convert that missing review into clearance. Use another real independent review
source if one is available and if it actually covers the missing required lens.
If no independent source is available, publication remains blocked. This avoids
both endless retries and silent weakening of the review gate.

All confirmed findings must be fixed or explicitly rejected with evidence
through targeted rereview. Any content/base/tree or review-file change
invalidates settlement; refresh the affected review before a new terminal run.

Exactly one S3 means one terminal run per settled candidate, not one attempt
regardless of failure. A failed S3 emits no passing receipt. Fix the cause,
review the changed candidate, then run its S3. Do not repeat unchanged successful
towers or proceed to push after failure.

`publish` requires exact successful profile steps, intact executed test evidence,
unchanged toolchain/reviews/content/tree, ordinary index tracking (no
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
must pass in that selected S3, and the receipt retains its TRX evidence. Reviewers
still check meaning, native execution versus compilation, target breadth, owner
changes and claims in prose: matching a test name cannot establish those facts.
Unchanged historical evidence is not re-certified by a docs/harness receipt.
The protocol assumes trusted repository tools and honest reports; it cannot
cryptographically prove independent judgment.

After two similar failures, stop repetition, classify the stage, trace
producer/consumer typed facts, change hypothesis or invoke bounded read-only
recovery, then run only the smallest invalidated check.

Reviewers inspect independently and do not run broad cold towers. The writer
fixes confirmed findings with focused checks, then runs S3 once. A Buk-source
ceremony finding is confirmed when an existing paved composition preserves the
same semantics with less exposed mechanism; rejecting it requires a concrete
semantic reason.

Review prompts follow [Neutral Subagent Review Language Policy](review-language-policy.md):
name the exact compiler invariant, phase, malformed input, ownership failure,
performance bound, or source-ergonomics question being checked. Neutral wording
changes no acceptance requirement; malformed inputs, forged phase data, negative
ownership cases, and verifier mutation tests remain required where the feature
contract makes them relevant.

Handoff reports profile, commands/results, receipt identity, triggered lanes,
reused evidence, blockers/nonclaims, diff-check status, and for Buk-source work
the ergonomics-review result plus retained explicit power-road mechanisms and
why they are necessary.

Unsafe/FFI changes trigger reason/trust, treaty/bindgen/meta, resource/borrow,
callback/completion, projection/header, target C-ABI, bidirectional Clang-oracle,
LLVM/native-library, and one-backend lanes as applicable. A call convention or
target is supported only with matching classifier and cross-language evidence.
Safe first-party wrappers are additionally reviewed against the source standard:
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
