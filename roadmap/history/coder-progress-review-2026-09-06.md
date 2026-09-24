# Coder progress and continuation review — 2026-09-06

The entry review found four substantive compiler slices with recorded publication,
independent reviews and passing Windows evidence. At that point the resource slice
was unfinished and failed a focused regression before its new native cases executed.
The platform interruption is a separate problem: available task records contain
a generic cybersecurity flag, not a rejected shell command or a named trigger.

## Published work and evidence

| Slice | Commit | Resulting behavior | Recorded full-suite pass |
| --- | --- | --- | --- |
| CORE-EXPR-001 | `0f63ffa83f5d226d0d4b54598b33027e709a8111` | Source-order value snapshots; controlled AddReserved Panic and incoming-resource disposition | 791 |
| CORE-NEG-001 | `d9f57bebbcac98e3fdbbd9c791ba34ca83f47c03` | Checked i32/i64 negation and signed minimum literals | 805 |
| CORE-BOOL-001 | `bb6c9a4d6b3f2ae65039df379bf2a2dbef0a8fed` | not/and/or, short-circuit effects, is dominance and conditional ownership | 832 |
| CORE-CMP-001 | `301d52054b9d79a13a299776bbfceb52e9dba7f5` | Authenticated nominal Eq/Ord, primitive conformances, contextual nullary cases and projected conformance/symbol consistency | 883 |

These counts are successive suites, not four disjoint sets of tests. Each
`semantic-panic-trap` receipt also records HIR/MIR/LLVM tests and native smoke.
This review independently checked all 16 referenced TRX files, their hashes and
passing outcomes, plus stored review/attestation hashes. No mismatch was found.
Local main/origin-main reflogs record matching commits and update-by-push events.
The remote was not modified or freshly queried during this review.

Source review confirms that primitive conformances use ordinary Look and inferred
body facts. First-party Boolean migration replaces the old unary spelling without
introducing an ownership/API mechanism. The roadmap distinguishes bounded
source-deleted consumer parity from fresh-process artifact qualification and
does not claim Linux/runtime completion. Those are material limits on the evidence.

The last published suite was not rerun in this review: the current checkout has
unfinished production edits. Historical passing evidence is not evidence that
the current working tree is green.

## Published-feature finding: P2 — fail payloads miss the failure context

The new contextual nullary-case branch at Binding.fs:4138 uses `expectedType`,
but the FailExpression path at :4313 binds its payload without selecting the
known failure domain. This leaves an ordinary failure case without the context
already declared by `fails Failure`:

```buk
module Main;
enum Failure { Bad }
func F(): i32 fails Failure { fail .Bad; }
export func Main(): i32 { return F() catch { .Bad => 42, }; }
```

An isolated fixture with `fail Failure.Bad` compiled and packaged successfully
through `tools/buk.ps1 package`. Changing only that payload to `.Bad` failed with
SEM055 (“case selection requires an expected sum type”), plus a cascading SEM030.
Sources remain under `.buk/reviews/coder-progress-2026-09-06/fail-explicit/` and
`fail-contextual/`. These are compilation/package checks, not native execution.

The same producer path inherits a success-type expectation in `return fail .Bad`.
When success and failure enums share that case name, an available From conversion
could select and convert the success-domain case instead of constructing the
failure-domain case. That stronger consequence is source-derived, not an executed
miscompile in this review.

Bind the payload using the known failure expectation while preserving the
separate success type of the non-returning expression. Captured failure must
preserve its native domain and ambiguity rules, not invent a type from an outer
success expectation. Add the ordinary `fail .Bad` regression and a same-spelling
success/failure enum test with a conversion. This is a narrow follow-up to
CORE-CMP-001; it should not silently broaden the stop-after-resource instruction.

## Resource continuation evidence — 2026-09-06

The findings below record the entry tree, not the repaired candidate. Binding now
rejects unsupported OwnedArray control with SEM151/SEM152, and HIR matches the
rejection field pair before inspecting it. Armed Set/Add testing also exposed and
repaired success/rejection cleanup-stack disagreement. Imported Discharge testing
repaired public conformance/interface closure and exact imported method selection.
The five focused semantic cases passed in
`.buk/test-results/6419c6b2708e4271b2106862cab95bac/`; that invocation's native
case failed and is not passing native evidence. The repaired complete native
fixture passed in `.buk/test-results/c7b59e63fc904e9caafa89daf322e0bf/`, including
all twelve source-free Set combinations. The roadmap states the finite matrix and
nonclaims. Final certification belongs to the resource S3 receipt and reviewed
publication, not to this historical review or a prior slice's receipt.

The first resource S3 then executed 888 tests: 885 passed and three dogfood/Std
native fixtures failed on incomplete imported Iterator application closure. It
produced no passing receipt (`.buk/test-results/b4a7f47911784de7a92eab80ffc98b22/`).
The repair merges authenticated external applications into the existing canonical
pool. The resource and Std.Platform fixtures passed in
`.buk/test-results/ec5971bbf4784f16883421c5e9e3dccc/`; Rift and Weave passed in
`.buk/test-results/d9e57faf0c60462ba745dcde09137a30/`. The repaired candidate
requires fresh settled review and its own S3.

## Entry-slice findings

### P1 — Source binding and HIR disagree on an OwnedArray-valued catch

The new fixture at [NativeTests.fs](../tests/Buk.Tests/NativeTests.fs) constructs
an OwnedArray using a catch that returns the owned array type. In the inspected
checkout, Binding.fs:866–872 classifies Box/List for the existing owner-valued
control restriction; Hir.fs:4540–4546 additionally classifies OwnedArray.
HirCatch at :9351 and its handler's HirMatch therefore reject what source binding
admitted. This is an existing producer/verifier inconsistency newly exposed by
the unfinished resource fixture, not an established regression from the four
published slices.

The focused command was executed against the entry working tree:

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~owned collections discharge residual resource payloads'
```

It failed: one failed test, zero passed, `ConsumerVerification / HIR003 malformed
expression HirCatch`, at NativeTests.fs:1961 while building the fixture.
The actual TRX is retained under `.buk/test-results/a1f6b218175f4600b0dd2bb86532fae2/`.

Reconcile source admission with the existing ownership/provenance restriction
and add a source-diagnostic regression. For the bounded Set test, propagate
allocation failure to a scalar-return boundary or use a justified existing
failure conversion. Do not erase HIR's guard merely to accept this fixture.
Admission of general owner-valued control requires its real provenance proof.

### P2 — Malformed Set rejection metadata can cause a host indexing exception

[Hir.fs](../src/Buk.Semantics/Hir.fs):8222 reads `rejected.Fields[1]` before the
two-field check at :8230. A rejection type with fewer fields can throw instead
of returning the intended HIR059 verifier rejection. This predates the pending
patch, but it is relevant to the slice's required invalid-IR evidence.

Match the field list as exactly `[valueField; errorField]` before reading either
field, then validate the field identities/types. Inspect the sibling List.Add
checker for the same ordering. Add a small malformed-layout unit fixture that
asserts a typed verifier failure rather than a host exception.

### P2 — The new native cases have no execution evidence yet

All 12 new artifacts are constructed eagerly before the execution assertions at
NativeTests.fs:2482. The build failure above therefore establishes zero native
Set cleanup traces. It must not be reported as partial success of those cases.
Keep build/execution outcomes visible by family and exit path; separate test
cases would make failures easier to localize than enlarging the existing large
native test indefinitely.

The pending `BoundSmallListSet -> false` change in `retainsOwnerLocal` is justified:
Set's returned value has independent ownership, despite its borrowed collection
receiver. HIR retains its Take/rejection checks, MIR preserves incoming ownership
on rejection, and LLVM retrieves the previous value before installing the new one.
In addition to the fresh-literal cases, test an already armed `use incoming`
passed with `take` through both success and rejection. Verify that the old cleanup
is disarmed and exactly one new owner is cleaned; retain alias-rejection evidence.

The one-use `AllocationFailed(): OwnedArray[Resource] { panic; }` fixture helper
is also unnecessary ceremony. After resolving the control-admission issue, use
direct Panic or ordinary propagation where its semantics permit. Replacing the
helper alone does not fix the OwnedArray-valued catch restriction.

## Platform interruption and goal correction

The task **Start autonomous Buk execution**, ID
`01a071e8-a4a0-7d50-b046-15caa674deb2`, contains repeated failed turns whose notice
begins “This content was flagged for possible cybersecurity risk.” The latest
inspected turn, `01a07577-2ff6-7032-859e-f578cb0265ea`, has no tool actions. Earlier
flagged turns show ordinary compiler reads/edits and local tests. Available records
do not identify a classifier rule, suspicious operation or triggering phrase.
They do not support blaming the word “adversarial” as an established cause.

The coder had already acknowledged a request to use precise compiler-testing
language and still encountered the flag. The change therefore goes beyond word
replacement: reviewer prompts now specify repository paths, local actions,
finite fixtures and expected semantics. Review depth, exact technical names,
negative tests, three independent clearances and publication checks remain intact.

[Workflow](../../development/agent-workflow.md) now distinguishes test failure,
command approval denial, platform classification and transient tool failure.
It records actual notices and scope, prohibits automatic policy-retry/model/task
rotation, and directs unresolved suspected false positives through supported
feedback. Official guidance acknowledges that unrelated activity can be flagged
and recommends `/feedback` when available. No wording can guarantee prevention.
[OpenAI Codex guidance](https://developers.openai.com/codex/cyber-safety/).

## Exact continuation boundary

The coder's latest visible user instruction was to finish, commit and push only
CORE-RESOURCE-001, then stop. The
[saved executor goal](../autonomous-product-execution-goal.md) now begins with that
bounded continuation. The full-program loop remains available only for a later
explicitly authorized run. This review did not restart the coder or send it a
new instruction.

Preserve the four original unfinished paths: Binding.fs, NativeTests.fs,
project-state.json and roadmap.md. The current review adds documentation only;
it does not finish, discard or certify those production changes. A terminal
receipt/publication must wait for the resource fixes, passing focused tests and
independent settled reviews. The current failing tree must not receive a green
handoff merely because its documentation passes structural checks.
