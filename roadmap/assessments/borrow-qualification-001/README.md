# Supported borrow-core qualification — 6 October 2026

This candidate closes the finite borrow fix round's supported scope and repairs
the legal no-Std StringView allocation internal. LLVM allocation sizing now
consumes `Codegen.ValueLayout.tryBuiltin` rather than a duplicate width table.
New OwnedArray and Box tests observe descriptor counts and distinct bytes;
live-backing mutation and escape still reject. No new primitive or admission
exception is introduced.

The final qualification results and exact identities are recorded in
`evidence.json`. Until that record and the three reviewer reports are complete,
this assessment is a candidate, not clearance. Base is PR59
`915bc76fc9dcd1ad78703fe5197178ee92ba55c2`.

The [requirement table](requirements.md) covers the original eight objectives,
their required splits, G4B2B/G6/G8 and RR40/42. The
[individual historical reconciliation](historical-reconciliation.json) retains
all33 original bodies/oracles/PR54 and PR57 results beside corrected executable
inputs. [Debt reconciliation](debt-reconciliation.md) retains all68 CS/DOC/TG
rows individually. Historical reports are not rewritten or judged by a new
wrapper. A fail-closed limitation remains a limitation rather than a permanent
language ban.

The raw store/probe comparison continues to expose obsolete-oracle and precision
disagreements. Strict qualification is claimed only for the declared supported
store, reviewed exact compiler changes, corrected executable scope and generated
admitted forms. Missing/skipped/twin/no-verdict classes and exclusions must be
reported explicitly; no counts are converted into a soundness percentage.

Three compositions provide complementary evidence. The borrowed-data
Filter/Map/Collect example uses explicit allocator storage, reads16/26, consumes
two items summing42 and then mutates caller input after the borrow ends; it has
no per-allocation native oracle. `NativeCallableTests.MapError preserves item
ownership and converts only a real failure` observes item values22,3/0, real
failure conversion once and per-ID semantic cleanup once. The runtime Change
replacement fixture observes reached body/control paths, resource cleanup once
and tagged allocation frees on success and cancellation; it does not prove
callee pending-Yield cancellation. PR59's aggregate tests separately assert
3normal/3failure frees against6 allocations.

The latent Abandon check is a ready, loan-carrying value Operation created by a
public completer. It contains no pending native work. BA15 remains the future
pending containment law: Abandon cannot release backing before terminal drain.
Raw unpinned suspending-frame views remain rejected. Stable escaping closure,
associated-item/failure-root, precision, nested storage, Channel and broader
generic facilities remain deferred. LNK006 is the explicit separately scheduled
CALLABLE-THUNK-LINK-001 exception.

Qualification runs under the final BA5/BA7/BA18 exception, with one full suite
and one independent three-reviewer round. It does not fabricate an S3 receipt
or rerun the full suite to package one. On merge of the completed reviewed
qualification, AGENTS/CONTEXT restore ordinary tiered review, `check`, authentic
S3 profiles/receipts and `land -Rebase`. The orchestrator's completion audit and
merge are required for whole closeout; this branch does not perform them.
