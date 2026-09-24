# S11 replacement-worker handoff — 14 September 2026

This is an **unfinished checkpoint**, not S11 acceptance or a publication receipt.
The owner requested a replacement external Grok worker. Reviews, GPT Pro and
review subagents remain deferred. Finish S11 and stop; no automatic next-slice
dispatch is authorized by this handoff.

## Starting state and recovery

The validated base is S10 `bae6f173bc65a625cfc512e8668d9f09a6cba847`.
The checkpoint branch is `codex/s11-handoff-20260914`. It preserves the pending
compiler/Kernel work and the owner's approved design/roadmap edits together.
The coordinator retains the same uncommitted candidate on local main in
`F:\Buk`, so the replacement can finish and use the ordinary receipt-bound
publication path from the validated base. Do not reset that checkout or replay
the checkpoint over it. Local `.buk/product-workers/S11/checkpoint.json` records
the checkpoint commit/tree and remote verification after the push.

If recovering on another machine, use the checkpoint as the source of the
candidate relative to S10. Final publication still requires a reconciled local
main, an exact successful S3 receipt and the harness's remote-base checks;
checkpoint ancestry is not a successful S11 publication.

The old `.buk/product-workers/S11/grok-handoff/state.md` describes the earlier
stopped-Sol state. Its MIR035 blocker is historical. This note supersedes that
starting diagnosis. Do not discard the earlier associated-type/import repairs.

## What is observed, and what remains a report

The outgoing Grok reports the original dual-target MIR035 failure repaired and
the streaming qualification passing with Map-only Kernel. Preserve that work,
but do not treat an earlier pass as evidence for the expanded current tree.

After the first checkpoint, the outgoing worker made one more Kernel edit.
The owner then explicitly confirmed stopping it. The final checkpoint includes
that edit; do not replay the older MapError fix over the final source blindly.

Final source inspection confirms:

- Kernel contains real Iterator default methods and adapter structs for Map,
  Filter and MapError, plus a new unvalidated Collect prototype.
- Filter calls `FilterKeepOrAdvance` recursively for each rejected item.
- MapError now consistently uses Look invocation/outer Look for the converter
  and Take for its error parameter. That corrects the source-level authority
  mismatch identified below, but the final edit has no retained passing test.
- Collect now has a Change receiver, a single Error type argument, From
  prerequisites, and an iterative `CollectIntoList`/`CollectStep` helper chain.
  Its accepted target selection, omission/error rules, Copy restriction and
  ownership/failure contract are not established by this prototype.
- Syntax changes accept generic `Error = E` labels. That alone does not
  implement omitted-error selection, inference or the complete experiment.
- HIR/MIR/projection/import changes and diagnostic instrumentation remain in
  the candidate. A complete S11 acceptance report and terminal receipt do not.

The last inspected retained run is
`.buk/test-results/99dc29189da34839b5f1e8b58235acb0/k3nig_NULLPTRXDE_2026-09-14_18_17_47_net10.0.trx`:
one executed test, zero passed, one failed. The test is
`Buk.Tests.NativeTests.S03-S10 streaming sources qualify on both admitted targets`.
It reports SEM121 plus cascading SEM030/SEM063/SEM319. The preceding retained
run reached HIR027 in `InvokeMapErrorConvert`. Both reports predate the final
Kernel edit at 18:28:44 local time. The coordinator has not rebuilt or rerun
that edit; do not describe the old SEM121 as a reproduced final-tree failure.

## Repair order and concrete guidance

### 1. Verify the final MapError correction before changing the compiler

Read [callable authority](../../language/callables.md). There are three independent
positions, already supported by the parser:

- Outer `take (...) convert` moves the callback into the adapter.
- `func change(...)` permits repeated invocation through Change; `func take(...)`
  consumes the callback itself on invocation.
- `(take SourceError)` inside the parentheses makes the error parameter Take.

`func take(SourceError)` therefore does **not** make SourceError a Take
parameter. Before the final edit, the helper also received `convert` with outer
Look while its caller supplied `change self.Convert`.

The final source has this consistent Look-callback shape, using current
type-first syntax. Check it first; it is not yet a tested repair:

```buk
// Iterator.MapError parameter:
take (func(take Self.Error): Error) convert

// MapErrorIterator field:
(func(take I.Error): Error) Convert;

// Internal invocation helper, if still necessary:
func InvokeMapErrorConvert[SourceError, Error](
    (func(take SourceError): Error) convert,
    take SourceError error,
): Error
{
    return convert(take error);
}
```

The matching helper call is `self.Convert, take error`. If the accepted callback
surface must admit mutable captures, consistently use `func change(take E)`,
outer Change on the helper and `change self.Convert` at the helper call; a Look
callback remains admissible to that invocation contract. Do not mix the two
shapes. Prefer direct invocation when it preserves the same facts. Do not change
the error to Look to silence diagnostics: an owned non-Copy error must transfer
exactly once. Do not consume a stored one-shot callback through Change without
a real state transition.

Relevant owners: `SourceSyntax/Syntax.fs` (`parseInvocation`,
`parseCallableSignature`), `Binding/TypeSyntaxBinding.fs`,
`Binding/ArgumentBinding.fs` (SEM121), `Binding/ClosureBinding.fs`, and
`Hir/HirOwnershipVerification.fs` (HIR027). First prove the small callback case
with a non-Copy error, then qualify Kernel. SEM319 may be a consequence of a
body that failed earlier binding; do not independently patch every cascade.

### 2. Replace recursive filtering with ordinary iteration

Use the existing `loop`/`while` or `await for` machinery and supported pattern
control. Read actual accepted tests before choosing syntax: match arms are
expressions; inserting a raw `return` statement in an expression arm is not a
compiler bug. Do not add S12/S13 pattern or general block-expression breadth.

Filter must use bounded stack for an arbitrarily long rejected prefix. Preserve
one upstream pull and at most one predicate invocation per item, no eager pulls,
and immediate failure ordering. Keep one Next path. Copy values can still carry
backing, so `.Independent` is not justified merely by Copy classification;
preserve the actual admitted ItemRelation or diagnose unsupported cases.

### 3. Complete the existing Iterator member Collect for Copy items

Use the existing List construction/growth and storage owners. List primitives
are compiler-owned; do not search for or invent a second Buk List implementation.
Start at `BodyBinding.fs` (`bindListCreate` and List member handling) and the
existing storage/ownership owners. A private helper may hold the loop, but
the public API remains `.Collect(...)`, with List target selection/inference.
A free public Collect and a receiver changed merely to evade ownership are not
substitutes for the accepted contract.

The final prototype is now a concrete starting point: its `while more` plus
`CollectStep` avoids statements inside match-expression arms and avoids
per-item recursion. Retain that progress where correct. Its single generic
Error parameter does not establish `.Collect[List[_]]` target selection, and
names such as `CollectAddCopyItem` do not enforce Copy. Establish the actual
admitted item classification and receiver/residual behavior through existing
owners; do not invent a Copy interface or a no-op resource policy. The helper's
`catch { error => fail error }` is forwarding ceremony to remove on settlement.

Separate these reported failures rather than treating them as one limitation:

- **SEM174:** every fallible Take owner needs a real Returned, Transferred,
  Discharged or Committed disposition. Trace the source, partial destination,
  incoming/rejected item and failure payload at each exit. Inspect
  `BodyState.fs`, `PatternBinding.fs`, and `FunctionSummaries.fs`, especially
  interface-default disposition publication. Copy items do not prove that the
  iterator or error payload is obligation-free. Repair lost verified facts;
  never skip the check or invent a discharge policy.
- **SEM095:** trace method/default-body prerequisites through
  `DeclarationCompletion.fs`, `FunctionApplications.fs`,
  `ConformanceBinding.fs`, HIR and imported generic contracts. Distinguish a
  missing declared constraint from a declared constraint lost during
  specialization. Reuse the direct From eligibility machinery. Do not change
  global conformance matching to accept every unresolved generic argument.
- **HIR048:** capture the small bound/HIR transfer shape and trace
  `ArgumentBinding.fs`, `BodyBinding.fs`, `HirLowering.fs`,
  `HirTypes.fs` transfer facts and `HirExpressionVerification.fs`. A valid local
  move must carry the right retirement, cleanup and permitted-position facts.
  `take` on a temporary, a borrowed owner, or an unsupported placement is not
  automatically valid; never turn off placement verification globally.
- **SEM102/SEM010:** helper methods do not belong as extra conformance members;
  associated projections require the appropriate constrained scope. Put private
  helpers in ordinary module scope with real prerequisites instead of repeatedly
  trying unrelated declaration shapes.

Use the actual declared errors of List creation and insertion. A rejected
insertion can carry the incoming owner; it is not automatically AllocError.
Avoid unnecessary Take of Copy item/Option temporaries. Keep broader resource
items and lending materialization in S13, while correctly handling the source,
allocator backing and owned errors that the bounded S11 surface actually admits.

### 4. Settle the local Error-selection experiment as specified

Canonical acceptance is
[ITER-ERROR-001](../abstraction-composition-plan.md#iter-error-001-deliberate-pipeline-error-selection)
and [iteration](../../language/iteration.md). Omitted selection preserves strict
MergeFailure (`Never/E`, `E/Never`, `E/E`; otherwise reject) and the named
CollectError reductions. Explicit local `Error = E` admits Never, identity or
one eligible direct consuming From edge. E remains E even when contributors
are infallible. Do not require synthetic From conformances for Never/identity.
Do not infer E from the enclosing `fails`, expected collection type or a later
adapter. Conversion discovery must not become open-ended search.

Use existing generic selection, type normalization and selected conversion
identities. Adapter algorithms stay ordinary Buk; no name-based Map/Collect
lowering or new dependent-default framework. Compare inferred/explicit and
source/source-free instantiations. Remove forwarding catches when the same
failure domain or admitted direct conversion already expresses the operation;
keep meaningful MapError/catch translation.

The experiment's canonical accept/reject decision remains evidence-driven.
Implementation inconvenience or elapsed time is not evidence for rejecting it.
Do not broaden explicit selection to every adapter before Map/Collect admission.

## Finite checks and completion

Read AGENTS, the current roadmap, both Buk source standards, the F# standard,
and the relevant canonical owners. Then work in coherent changes with focused
checks, not repeated full towers. Useful existing entry points are:

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~S03-S10 streaming sources qualify on both admitted targets'
pwsh ./tools/buk.ps1 numeric-policy -Strict -WithCompiler -Output .buk/product-workers/S11/qualification.json
```

Use a tiny local regression to diagnose one invariant before repeating expensive
package/native qualification. Check nonzero executed counts. After two similar
failures, stop syntax guessing: capture expected/actual facts at the earliest
failing owner, change the hypothesis, and repair that owner once. Keep detailed
IR/TRX output in ignored files; report only the first cause and relevant IDs.

Required evidence includes a real native file/read/parse/collect pipeline,
equivalent explicit loop and MapError/catch version; compare exact values,
errors, invocation order and cleanup. Include a long Filter rejection prefix,
empty/nonempty collection, construction/insertion failure, owned errors,
identity/Never, infallible contributors with explicit E, missing/duplicate/
ineligible conversion edges, successive adapters and source-free consumers.
Retain existing hostile HIR/MIR/projection checks. In particular, the new
empty-slot-relation rule must preserve actual ownership/backing obligations;
a past green test does not authorize accepting arbitrary extra relations.

Write the S11 acceptance/experiment result and truthful ledger updates. Remove
temporary dumps and numeric-ID probes, retain concise useful diagnostics, and
apply author ergonomics checks. Obtain fresh identity/attestation with exact
standard hashes under deferred review, run one successful settled
`stdlib-core` terminal S3, and publish through `buk.ps1 publish`. Verify remote
main and save `.buk/product-workers/S11/handoff.md` with commit, receipt,
attestation, evidence, experiment decision and remaining bounded nonclaims.
No fake receipt, missing test, weakened verifier or mere checkpoint closes S11.

Stop after that handoff. The next order is test-suite branch integration, then
[PERF-DEV-001](development-throughput-plan.md), then S12 and S13. Preserve all
approved roadmap/design changes. The broader Stdlib subsystem/algorithm/OS
modernization roadmap will be drafted separately after more language progress;
do not start that work here.
