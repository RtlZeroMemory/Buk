# Expression-local inference alignment and delivery

**Accepted:** 2026-09-08 owner request, based on the supplied “Better inference
for Buk” analysis of implementation `52634454`.
**Canonical semantics:** [expression-local inference](../../language/inference.md).
**Schedule owner:** [the roadmap](../roadmap.md), preserving its five broad groups.
**Implementation status:** CORE-INFERENCE-001 A/B implemented in S02 and
CORE-INFERENCE-002 implemented in S05. The [S02](s02-inference-acceptance.md)
and [S05](s05-inference-numeric-acceptance.md) acceptance inventories qualify
their evidence.

## Decision and evidence

Accept whole-call evidence, uniform ready-callback output propagation, expected
types through ordinary structure, inference for selected nominal constructors,
and match-arm anchors. Accept delayed integer defaulting as a separately
specified semantic amendment, not a hidden optimization. Keep standalone callable
inference and general associated/later-statement/underscore/API inference outside
this program. No new collection, conversion or ownership policy is inferred.

Pre-S02 read-only inspection established the former restriction:
`GenericCallbackContextTests` in `tests/Buk.Tests/GenericCallbackContextTests.fs` explicitly
accepted value-before-callback and rejected reversed named arguments. An expected
result can already supply context. Existing Binding collects preceding bound
argument evidence, has callback result witnesses, target-types known product
fields/tuple elements and seeds uncontextualized matches from an encountered arm.
HktTests already proves constructor identity from a local equation. These are
historical code/test contracts. S02 replaces the named-order rejection with
paired positive, contradictory-evidence and source-order ownership checks.

The supplied analysis correctly distinguishes existing mechanisms from incomplete
coverage. Do not create new Map/Thread/Transform inference systems, claim HKT
inference wholly absent, or relabel every proposed example a confirmed bug.
The current array first-element rule is intentional existing design and is
superseded only by the explicit final rule and its scheduled implementation.

KEEP: nominal selection, explicit authority/storage/error/representation choices,
principal capture inference, one typed Meta owner and one binder/ownership path.
COLLAPSE: source-position-dependent collection of type facts and duplicated
callback-result/context special cases into the shared local mechanism.
DELETE when replaced: the preceding-arguments-only restriction and its old
negative expectation, duplicated inference routes, displaced typed staging locals
and stale first-element defaulting claims. No compatibility inference mode.

## Placement in the running five-slice program

The native-handle and all four repair groups are published, as is CORE-ARCH-001.
Resume the unfinished outcomes under the [scoped queue](post-refactor-slices.md);
do not replay completed repairs.

| Broad group | Added constituent and ordering |
| --- | --- |
| 1: constants/indexing | CONST → INDEX → **CORE-INFERENCE-001 A** shared expected-flow/whole-call/ready-callback equations → **B** selected nominal construction and anchored matches |
| 2: streaming IO | Use the completed ordinary inference in Writer/WriteAll/Copy; preserve independent IO/error/byte acceptance |
| 3: conformance/conversion | CONFORMANCE → NUMERIC A consuming From/eligibility → **CORE-INFERENCE-002** delayed integer defaulting → NUMERIC B finite numeric/native matrix |
| 4: callable contracts | Reuse CORE-INFERENCE-001 in full Thread/Discharge/outer-authority/module-owner integration; do not build its ordinary type solver again |
| 5: storage and Std | Scratch uses typed capacities; the exhaustive Std sweep applies all completed inference and numeric rules while retaining deliberate assertions |

These add two real semantic outcomes under existing owners, not new identities
for the five product groups. Existing evidence and all prior outcome acceptance
remain required. The current queue publishes A then B together as complete S02;
INFERENCE-002 precedes numeric breadth inside S05. These are internal dependency
stages, with one whole-slice review/selected S3/publication per assigned task. This
supersedes the earlier separate-constituent gate schedule without reducing acceptance.

## CORE-INFERENCE-001 A: one local context and callback path

Owners: existing Syntax/Binding/SignatureBinding/SemanticContext, HIR/MIR,
Projection and semantic explanation/service owners. Selected profile:
semantic-generics-interfaces, with ownership/Panic/source-free/native and query
limits as triggered. No new assembly, unresolved public IR or second solver.

Complete known expected flow through fields, tuples, aliases, returns, nested
selected calls and contextually typed match arms. Resolve the callee and argument
mapping first; collect type evidence without value-state side effects from any
independently typed argument. Use a bounded deterministic readiness worklist for
fresh callbacks whose inputs are known and results can complete local equations.
Direct structural HKT/const recovery stays within already admitted forms; no
implementation-body, constraint, associated-function or algebraic search.

Preserve the current numeric literal commitments throughout A/B. For example,
using a later u8 argument to retarget an earlier defaulted `0` already changes
literal semantics; that belongs to CORE-INFERENCE-002. Shared discovery must not
silently deliver it early. After consuming From settles conversion identity,
implement delayed defaulting before numeric breadth so that matrix and its
consumers are migrated against the final typing rule.

Required paired acceptance (inferred versus explicitly typed reference):

- Value-before-callback and reversed named-argument call infer identical selected
  declarations/substitutions; runtime argument/capture traces retain each source
  order. Later contradictory arguments still reject.
- Known-input Transform expression and block callbacks infer their outputs; a two-callback chain passes
  result type to the next input in either named-argument order. Nested callback
  returns do not become outer results. Missing/cyclic input evidence, conflicting
  results and unanchored `.None` reject with the owning inference reason.
- Expected types arrive through record/tuple fields, return aliases and nested
  calls without helper locals. Extracting an unanchored initializer to a separate
  binding may legitimately require an annotation; later use does not back-propagate.
- Explicit generic/capture pins remain constraints. First-argument Take then
  later borrow, mutable capture conflicts, failed argument construction, MustDrop
  pre-entry cleanup and Direct/Suspending mismatch retain the existing outcomes.
- Native callback error identity remains separate from an outer fails/catch;
  no common-error search or infallible-to-fallible widening.
- Reordered local type evidence, source-free generic consumers, normalized HIR/
  MIR facts, API identity and source explanations agree with explicit references.
- Nested/wide calls and callback chains have aggregate work limits, cancellation,
  deterministic diagnostics and no successful artifact after partial failure.
  Reusing the same source in a fresh uncancelled, adequately budgeted request
  must succeed when otherwise valid; interruption is not cached as a type error.

Change the old named-order negative only with the full positive/ownership/conflict
regression replacement. Existing successful callbacks and HKT evidence remain
regressions, not work to discard. Integrate explanation provenance with this
constituent; a future editor UI is not a prerequisite for compiler facts.

## CORE-INFERENCE-001 B: named construction and anchored joins

After A, use the same equations for Pair field-derived arguments, expected
List.Create owner arguments and Option.Some payload arguments. Preserve nominal
selection, visibility, labels/defaults, explicit Take and source evaluation order.
No unqualified universal constructor or general associated-item inference.

An explicit solved nominal match arm can supply the result to another contextual
arm regardless of arm order. Expected match results reach every arm. Distinct
nominal anchors conflict; unqualified case names do not select a family. Keep
branch-local names/refinements/cleanup separate and execute only the selected arm.

Prove explicit/inferred product/sum/factory source and source-free parity,
incomplete Result error/List element refusals, partially explicit arguments,
wrong field/payload types, multiple nominal anchors, borrowed/owned field transfer,
typed-failure/Panic construction cleanup and branch evaluation traces. Select
semantic-generics-interfaces with actual projection/native/ownership lanes.
CORE-INFERENCE-001 is incomplete until both A and B meet acceptance and publish in S02.

## CORE-INFERENCE-002: delayed integer defaulting

Use the existing Binding/Meta/operator/array and diagnostic owners after the
shared local mechanism and consuming-conversion contract have settled. Profile:
semantic-generics-interfaces with Panic/const/projection/native and query evidence.

Implement the exact table and defaulting worklist in the language owner. Concrete
type anchors precede integer defaults, but fixed locals/consts/parameters never
change type. Cover argument permutations and all array element orders, literal-
only arithmetic, signed minima, overflow/underflow, unanchored i32 fallback,
explicit expected types, callback readiness after defaulting and later conflicts.
Pin simultaneous default batches after equality merging: the language owner's
`Same(0, |item| item)` succeeds, while `Pick(0, |item| byte, 0)` conflicts after
T/R default together; typed-seed and expected-u8 variants succeed. Reverse named
arguments and callback traversal order; require identical outcomes. Newly exposed
body literals enter a later batch, without reopening earlier defaults.
Operators retain their own operand/result equations; Boolean result context does
not invent an integer width for unrelated comparison operands.

Prove `[0, byte]`, out-of-range `[256, byte]`, typed-i32 conflict, and all-literal
fallback. `[250 + 10, byte]` binds u8 addition with existing runtime Panic;
the scalar required-const reference `const Sum: u8 = 250 + 10;` diagnoses overflow.
This does not require array-valued constants or general Meta execution. An intermediate
overflow cannot disappear because a later operation returns into range. Do not
implement this as widening, eager rejection of all runtime arithmetic or a cast.
Compare exact output/Panic/cleanup with explicitly typed programs, including
source-free capsules and API changes where defaulting intentionally changes type.

Both numeric profile/source standards and named const boundaries stay intact.
Migrate tests/examples whose admission intentionally changes; retain rejected
mixed typed values and the literal-free production Std policy. This is required
before final Std clearance, not permission to pull in ordinary float execution.

## Source standards, editing and integration

Meaningful local result annotations, explicit generic applications and capture
lists may pin intent. Automatic erasure of that pin is not an equivalent repair
merely because today's normalized types agree. Redundant staging locals and
modifier aliases still need their compiler prerequisite removed. Retained first-
party annotations need the actual contract/readability purpose, not repetition
by default. No special comment or marker is required on each intentional
assertion. Update affected examples, tests, generators and consumers with each
implementation; revisit all patterns during final Std modernization.

The CallableBox example exercises these rules only after its actual owned-erasure
consumer gate. Iterator Collect still requires an explicit family or expected
collection type; its error-target experiment retains its separate gate. No absent
advanced API blocks the ordinary selected-call constituent.

Strategic documentation reviews clear these design amendments only. Include
changed documents and current standard hashes in their actual candidate review;
foundation applies only at a clean documentation-only boundary. Never publish a
mixed compiler tree as documentation or overwrite another writer's active work.

Each fresh worker reads this plan when its assigned row requires it. The
[current queue](post-refactor-slices.md) preserves the five-group dependency order
as eight substantial publications. A worker completes only its assigned row,
publishes, sends the coordinator its verified handoff and stops; the coordinator
dispatches the next fresh task without routine confirmation or periodic supervision.
Full Std integration remains the end of this authorized queue; missing required
inference or source-standard acceptance remains unfinished.
