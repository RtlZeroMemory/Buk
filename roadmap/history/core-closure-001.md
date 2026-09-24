# CORE-CLOSURE-001 bounded implementation slices

The [closure freeze](../principal-closure-authority-inference-freeze.md) owns the full
acceptance matrix. This lane is entered after explanation acceptance publication
`cb523f8d`. Each complete behavior receives its own review, S3 and publication.

## Current frontier — 2026-09-07

The saved goal now also schedules CORE-CLOSURE-002 in
[the modernization plan](../stdlib-modernization-plan.md): direct Discharge policy
forwarding, explicit outer callable authority and removal of adapter/namespace
ceremony through their compiler owners. That new acceptance does not mark this
lane's broader freeze matrix complete. The entire implemented Stdlib receives a
final standards review and migration after the scheduled compiler improvements.

Published increments below remain bounded evidence, not full freeze closure.
[The earlier independent review](strategic-reconciliation-2026-09-07.md) reproduced
retired explicit captures reaching HIR027, expression/block callback disagreement
under an outer catch, and duplicate closure-parameter acceptance (REC-0703–0705).
The P1 ownership/borrow lane published as `b4976dcb` and `26140de7`.
The bounded repair below published as `0ea71e27`; its semantic-panic-trap receipt
records 1,423 full-suite passes, 102 HIR, 145 MIR, 30 LLVM checks and native exit
42, zero skips. [Review at 6bf09679](strategic-reconciliation-6bf09679.md) retested
the original cases and confirmed those bounded repairs. REC-0706's historical downstream
source-free failure remains unproven; collector omissions and current consumer
execution are separate claims.
Pre-entry capture cleanup, general retained crossing and full freeze acceptance
remain open. The roadmap owns the next publication, not this chronology.

## Capture admission, failure isolation and callable children — published `0ea71e27`

`Binding.bindRepeatedCallback` now rejects unavailable explicit capture sources
with ordinary SEM117 before constructing an inner binding. Copy, Look, Change
and Take share this guard, including unused pinned captures. Its closure-local
name set rejects duplicate parameters and capture/parameter collisions with
SEM011 while preserving outer and nested shadowing. The source arity itself is
checked, including extra parameters under a zero-parameter contract (SEM227).
Failure capture is initialized and restored at the shared callback boundary;
expression and block callbacks receive their own expected failure contract.
An outer catch cannot widen an infallible callback (SEM127).
An expected failure containing an active generic inference variable collects
native failure evidence before ordinary callable unification. Concrete failure
contracts still propagate/convert normally; distinct native failures cannot
silently select the first. This uses the existing inference-marker owner and
does not add partial contextual sum-constructor inference.

The four HIR package collectors now recurse through `HirExpression.children`.
That owner also exposes structured callback arguments. Collector-specific types,
capture fields, direct/thunk/runtime targets, interface tuples and cleanup targets
remain intact; use initializers are visited for calls and interface dispatch.
No alternative binder, traversal framework or package route is introduced.

| Interaction | Finite evidence |
| --- | --- |
| Capture construction and independent phase defense | `explicit capture requires an available source even when unused`, available/inferred neighbors, and `HIR independently rejects a capture moved after source retirement` |
| Parameter admission and shadowing | `closure parameter names and source arity require admission`; existing nested parameter native execution and SmallList capture/parameter collision |
| Local failure context | `callback failure context is local beneath an outer catch`: expression/block, contextual/qualified failures, nested callback restoration; `outer catch cannot widen an infallible callback contract`; existing `block callbacks isolate outer Take owners on return and failure` observes and consumes the saved owner after handling callback failure |
| Collector operands | `generic body discovers calls beneath callable arguments and use initializers`; `generic body collectors retain facts beneath callable and use operands`: nominal type, thunk capture field and exact interface tuples |
| Generic reconstruction | `contextual closure parameters execute through source free generic capsules`: Boolean/integer nested calls and resource initializers, source-present and after source deletion, native exit 42 |
| Generic failure slots | `generic callback failure slots infer native errors before conversion`: plain/structured failures, expression/block and explicit-argument controls; negative tests preserve one native error type, failure shape and concrete contracts |

The initial affected suite passed 223/223 with no skips. The final focused run
passed 13/13, including the added collector and failure-context cases and the
existing SmallList collision neighbor. Baseline negative runs and fixture errors
remain retained; three independent read-only reviews and the selected
`semantic-panic-trap` receipt gate publication.
The first terminal candidate failed 11 of 1,414 tests at Runtime generic callback
inference (1,403 passed, no skips), so it produced no receipt. The corrected
shared inference flag passed 15 direct failure-context checks and all 11 prior
Runtime failures plus both source-deleted generic consumers (13/13). These
include the existing scheduled-Scope rejection and resource-disposition cases;
their expectations remain unchanged. Both final failure-shape/concrete-contract
negative checks passed (2/2). Renewed review and the successful terminal validation
of the corrected candidate preceded the publication recorded above.
Published-capsule compilation is in the same test process, followed by native
execution; it does not qualify fresh-process compilation, Linux, pre-entry cleanup
or the full closure freeze. Historical source-free impact of each omitted
collector is not inferred from these current passing consumers.

## Contextual parameters and pinned capture sets — published `08b01bc8`

Source syntax now preserves omitted capture lists versus explicit empty/nonempty
lists, and omitted parameter modifiers versus explicit Change/Take. The existing
`Binding.bindRepeatedCallback` adopts the expected source-facing parameter mode
only when omitted; explicit modes remain constraints. Normalized parameter modes
stay unchanged, including OwnedArray's source-facing Look/normalized Take index.

The same free-variable walk infers Look only for omitted lists. An explicit list
rejects every residual free variable, including one required through a nested
closure. Listed captures retain their existing binding IDs, authority, retirement,
cleanup and backing transitions. No inferred state enters HIR/MIR or projection.

Native acceptance exposed an inherited generic-only callable target-overlay
fallback of 16 bytes, while ABI planning and LLVM use 24. The fallback and concrete
planning now share `ValueLayout.callable`; BKI503 remains the consumer gate.
C function pointers retain their separate eight-byte layout.

The initial corrected focused run passed 17 tests, zero skips, clean Release
in `.buk/test-results/ed373a61a38840c7b36cab355f3c8a99`. It covers syntax omission,
contextual Look/Change/Take, explicit mismatch, valid and rejected pinned/nested
capture sets, equal normalized HIR/MIR, hostile capture-mode mutation, native
Drain/OwnedArray, and generic callable execution after producer/app source deletion.
The generic value in this fixture is i32; it is not non-Copy resource-transfer
evidence. The settled affected run passed 106 tests, zero skips, clean Release
in `.buk/test-results/526d2e22bf2845f898ec61699b79219e`, including existing callable
and concurrency suites and the authenticated callable-overlay neighbor: 16-byte
contracts reject with BKI503 at the exact callable key, while 24-byte contracts
produce object code. Three independent read-only reviews and targeted rereviews
found no remaining confirmed defect. Terminal `semantic-panic-trap` S3 passed
993 tests, zero skips, 62 HIR / 89 MIR / 30 LLVM checks and native exit 42;
the matching receipt published `08b01bc8c17a454174fed154d4465ef92fad4f95`.

Principal Change/Take inference, projected-place and nested demand, capture-time
resource retirement/cleanup, explicit Copy snapshots, real inference explanations,
and the full concurrency/escape matrix remain subsequent work in this lane.
No automatic removal of deliberately pinned source lists is introduced. Runtime,
fresh-process distribution and Linux obligations remain open.

## Principal Change capture — published `ea9eb770`

The existing free-variable demand walk now emits Look or Change captures for
omitted lists. Change follows ordinary argument authority, projected field roots,
mutable collection operations and both scoped-spawn receivers. Nested capture
arguments propagate their normalized authority outward. Explicit lists remain
constraints; immutable roots and incompatible invocation kinds still reject.
Retiring Take remains deferred. Bare proven-Copy passing to a Take parameter is
observation at capture time, not an inferred owning snapshot.

Acceptance covers original scalar/field/collection backing after invocation,
mixed nested Change/Look captures, Drain and ascending/zero-count OwnedArray
initializers, contextual ThreadScope mutation and overlapping-child rejection,
and a genuinely captured scope receiver with explicit/inferred Change and pinned
Look neighbors. Direct normalized HIR/MIR dumps agree; the nested case checks
exact capture-to-parameter references and modes, then HIR/MIR admission and native
backing, because local-ID allocation order differs between source spellings.

A generic `Mutate[T]` constrained by a nominal Setter captures `value` by Change;
the consumer observes its original Cell storage after source-present and
producer/app-source-deleted execution. Public contract hashes agree across
explicit/inferred source. This remains same-process Windows evidence, not
fresh-process distribution or non-Copy resource-transfer acceptance.

The corrected targeted run passed seven tests with zero skips in
`.buk/test-results/6ba49affa4de406991075778fc19f842`. The broader affected run passed 123 tests, zero skips, in `.buk/test-results/ebedf199d52c49f39f17e69897e26368`. After strengthening the mixed-capture result assertion, all four native backing cases passed in `.buk/test-results/e65d5d294ec54faeb1268f5cefab2adb`, zero skips. Three independent read-only reviews and targeted rereviews are clear;
terminal S3 passed 1010 tests, zero skips, 62 HIR / 89 MIR / 30 LLVM checks
and native exit 42. The matching receipt published
`ea9eb770d07f4d12136bf7d981251e1128906d48`.

Scoped callable composition remains an explicit unfinished acceptance obligation:
capturing a scoped callable parameter in another closure currently produces
SEM299, including immediate higher-order invocation. The durable-storage gate was
not weakened to admit it. A finite reproducer is a generic function taking
`change T value` and `func action(change T): i32`, then invoking a nested closure
whose body is `action(change value)`. The generated environment's scoped-field
classification and actual escape/backing proof need one-owner repair before
claiming that composition. The following slice addresses bounded Take and resource
cleanup; Copy snapshots, inference explanations and the full freeze matrix remain open.


## Principal Take and ownership preservation — published `a88784f5`

Omitted lists now infer retiring Take through direct, projected and nested body
uses. Repeatable invocations, mixed Change/Take demand, pinned exclusions and
borrowed non-Copy ownership acquisition reject. Caller cleanup identities are
isolated while generated bodies bind; construction retires/disarms each captured
owner once, and the body owns its independent discharge obligation.

Shared HIR/MIR admission rejects retiring non-Copy Look roots. Change permits
strong reconstruction of the exact root, but requires restoration at normal,
typed-failure and controlled Panic exits. Ordinary-call Panic edges are checked
in MIR. Only declared naked generic parameter types defer unresolved Copy
classification; concrete materialized MIR must verify them. This does not infer
Copy or exempt constructed resource types. Observational aggregate matches retain
the original root; consuming matches and result extraction check retirement.

The exposed Once path previously retired its entire borrowed owner across calls
that could Panic. GetOrInit now updates its State field after proving an empty
case, retains the owner during initialization and restores State on typed failure.
The obsolete whole-owner helper chain is deleted. Catch success context and fail
payload context use their respective semantic types, including generic handlers.

Non-Copy union field replacement requires a proven current empty case, no exact
cleanup owner, authenticated field path and a destination surviving RHS evaluation.
Condition effects are evaluated in source order; Change and mutable/consuming
callable effects invalidate facts. Loops and AwaitFor conservatively clear facts.
This is bounded empty-case acceptance, not general active-case analysis or hidden
destruction of a previous payload.

Native capture acceptance covers sixteen ordered transfer/recovery routes across
direct, explicit, inferred and nested forms and four pre-invocation failure/Panic
abandonment routes, with one observable resource release per route. Separate
native restoration and empty-case transfer returns 42; its empty cleanup body is
not an observable destruction-count assertion. The generic source-free closure
fixture still transports i32, and remains same-process Windows evidence.

Focused empty-case checks passed 6/6 in
`.buk/test-results/0be66e9f9f764bae88c7e1038884a008`; Once/runtime checks passed 2/2
in `.buk/test-results/cfa8b558f024456792dba5a14afa5a5f`. Both malformed MIR field
updates passed in `.buk/test-results/a12106ccafe642dd92373ca4f6a2601f`; normal/failure/
Panic rejection and native strong restoration passed 4/4 in
`.buk/test-results/5e4a84313c7d462b86caefd4d3498895`. All have zero skips. The final focused closure/ownership run passed 53/53,
zero skips, in `.buk/test-results/c6b75d5ff7394dd387a92bdf9a4a3dad`, including
normal/typed-failure exact-root restoration and repeated borrowed case observation.
That observation check exposed an unconditional owning MIR spill; stable
observation-only aggregate subjects now retain their original place.
An earlier full run passed 1034/1036; its two unresolved-generic classification
regressions were repaired and checked. Replacement full validation and terminal
S3 then completed: 1044 tests, zero skips, 62 HIR / 89 MIR / 30 LLVM
checks and native exit 42. Three independent reviews and targeted rereviews
cleared the exact candidate; its matching receipt published
`a88784f5ad1b0b66187eff6c7a2e32af4687c85e`.

Explicit Copy snapshots, scoped callable composition, inference explanations and
the remaining closure freeze matrix stay open. Broader Once captured-discharge,
Runtime, source-free artifact/fresh-process and Linux obligations remain open.


## Explicit Copy snapshots — published `2c79f674`

`copy` is a contextual capture modifier. `[copy value]` requires proven structural
Copy and snapshots at construction without retiring or disarming the original.
`[copy]` still observes a binding named copy; `[copy copy]` snapshots that binding.
Explicit capture sets stay pinned and inference never chooses Copy to satisfy an
escape or crossing boundary.

Source capture modes now distinguish Look/Change/Take/Copy. Copy normalizes to the
existing `Take, false, None` value capture and a Take generated parameter. Ordinary
Look/Change/Take callable invocations use the existing value environment layout;
repeatable admission requires Copy proof for nonretiring Take. Generated bodies
may consume their per-invocation Copy value while the stored snapshot remains.
No new HIR/MIR capture variant, backend route or public projection encoding exists.

OwnedArray initializer and SmallList Drain captures authenticate index, exact
wrapper/payload type, Change place, retirement/cleanup and Copy proof. Existing MIR
snapshot operations materialize Copy captures before repetition, including the
last capture. Drain's malformed Copy wrapper around a non-Copy nested value
rejects independently in HIR and MIR.

Focused evidence: six initial native/admission checks passed with zero skips in
`.buk/test-results/0fcc4103a44942c6b5d3ca1b2e938f99`. The later source/native run
passed thirteen checks including nested structural snapshots, repeated local Take,
original-binding availability, OwnedArray element values, Drain seed use and an
i32 snapshot inside a source-deleted generic capsule; its three new mutation
fixtures initially had syntax errors (`1b099b8249324563ae1b42e468597e75`). After
fixture repair, four phase checks passed with zero skips in
`.buk/test-results/d65be619eb2748e1ac140f3bf8ffbfa6`, covering lost Copy proof,
retirement, unrelated cleanup, Drain nested-type forgery and a distinct immutable
snapshot local before repetition. The broader affected run passed 104 tests,
zero skips, in `.buk/test-results/6d04a6cde5304317b2f2e94ffb422515`.
The first terminal run passed 1057/1058, zero skips, in
`.buk/test-results/5f1d7eaa45d945ca903cea972fbfdcc2`. Its existing initializer
negative had become exactly the newly legal Copy representation. Independent
review confirmed retaining that form as a positive and changing the Take negative
to require retirement, preserving all other malformed cases. Replacement terminal
S3 passed 1059 tests, zero skips, 67 HIR / 93 MIR / 30 LLVM checks and native exit 42. Three independent reviews and targeted rereviews cleared the candidate; the matching receipt published `2c79f674667070b1ac26bb29c697e7339202c943`.

This source-free evidence is same-process Windows and captures i32, not an
unconstrained generic T snapshot. Unknown generic Copy requests reject. Retained
Thread crossing, scoped callable composition, inference explanations and the
remaining freeze matrix still need their own acceptance; existing gates remain.
Runtime, Once captured-discharge, fresh-process distribution and Linux stay open.

## Source closure authority explanations — published `1ef4e121`

The existing binder demand walk records source-only capture and parameter facts.
Omitted captures explain their principal Look/Change/Take demand; pinned captures
explain their explicit choice, including Copy separately from normalized Take.
Contextual parameter facts preserve source-facing modes independently of internal
normalization. Stronger demand replaces its witness atomically; nested demand
points to the nested closure construction. Retirement and armed cleanup transfer
come from the same capture-construction metadata.

`explain ownership|api` renders these facts only after accepted binding and public
projection verification. Each fact is charged to the existing explanation-work
limit before source-identity deduplication. A per-body generated-target lookup
avoids rescanning all previous closures. HIR, MIR and projection remain unchanged;
source-free reports expose public facts, not private closure ranges. These facts
never authorize removing intentional annotations or capture-set pins.

Focused validation passed 74 tests, zero skips, in
`.buk/test-results/69c0a2c8513c40ecbade8c326267f7ed`. Cases cover inferred
Look/Change/Take, nested Look-to-Change witness replacement, resource cleanup
transfer, explicit Copy and pinned Look/Change/Take, UTF-16 offsets, contextual
Change and initializer Look/normalized Take, 80 shallow closures under a refused
work budget and successful retry, public/source-free parity and private-edit hash
stability. Existing canonical repairs remain available outside closure ranges.
The earlier 19/20 run had an overbroad assertion rejecting an unrelated proven
terminal-return repair; the replacement checks closure ranges specifically.

A separate 80-term addition fixture crashed the test host in recursive expression
binding (`.buk/test-results/8249ddc220e74c599c826c6780da4285`, zero executed tests).
The shallow closure budget fixture isolates explanation traversal; it does not
repair that binder defect. See [bounded-query work](core-query-001.md).

This is bounded explanation acceptance. Explicit/contextual Take parameter and
nested Take explanation cases, retained Copy crossing, scoped callable composition
and the remaining freeze matrix stay open. Runtime, Once captured-discharge,
fresh-process distribution and Linux obligations remain incomplete. Three independent reviews cleared the settled candidate. S3 passed 1065 tests,
zero skips, 67 HIR / 93 MIR / 30 LLVM checks and native exit 42; its matching
receipt published `1ef4e121d9e210374ae41e032e41e18c855ece6b`.
## Generic scoped callback composition — published `5507937f`

A generic function can accept `change T value` and `func action(change T): i32`,
then immediately invoke a nested closure calling `action(change value)`. A caller
can supply `|value| Add42(change value)` without repeating the generic argument,
parameter mode or capture list. Native generic and nongeneric fixtures observe
original Cell backing and detect duplicate invocation by adding 42 exactly once.

The existing generic structural matcher now exposes partial results. Before binding
an unresolved callable argument, it incorporates newly bound preceding argument
types and the expected result, using canonical substitution for that callable.
Arguments are never replayed or reordered; later arguments supply no backward
context. Explicit arguments stay constraints, conflicting later evidence rejects,
and final specialization still requires a complete unique solution. Cached partial
results avoid repeatedly scanning the whole bound prefix. This is not a whole-binder
work or cancellation bound.

HIR's existing actual closure-environment walk now uses the shared expression-child
owner and recognizes applications of the same environment template. It covers
callable invocation children and AwaitFor bodies. Service reuses that collector on
rehydrated capsule bodies to pass template identities through imported binding.
That classification only defers the imported durable-field check; combined HIR
independently authenticates closure fields, application mappings and escape rules.
No generated-name rule, new representation, projection encoding or MIR route exists.

Initial generic binding failed SEM019, then HIR084 after contextual typing was
repaired. Source-deleted composition then exposed imported-binding SEM299. Each
failure was repaired at its existing owner. A mistaken AwaitFor pattern caused a
build failure before tests and was corrected to its actual two-field shape.
The integrated focused run passed 14 tests in
`.buk/test-results/3faf98a1a98946debf949d1595c6c886`. Broader validation passed
124 tests, zero skips, clean Release in
`.buk/test-results/e066ac00405649c38c4f32882cce699f`. It covers preceding and
expected-result inference, partial explicit arguments, nested generic carriers,
32 callback arguments with later conflict rejection, durable-field and orphan
closure rejection, and malformed generic field mappings. A separate native
callable-invocation traversal check passed one test, zero skips, in
`.buk/test-results/dbecb4d89f554e44b09d038fae773d2f`.

The existing generic capsule fixture now composes callbacks before and after
producer/app source deletion, preserves public contract hash parity and returns
native 42. Its assigning helper checks backing, not exact invocation count. This
is same-process Windows evidence, not fresh-process distribution or non-Copy
resource transfer. AwaitFor collector coverage has no dedicated native composition
fixture. Retained Copy crossing, remaining explanation cases, the full closure
freeze, runtime/Once, fresh-process source-free and Linux obligations remain open.
Three independent reviews and targeted rereviews cleared the candidate. Terminal
checks initially all passed, but receipt issuance rejected method-only theory
names in review metadata. Exact parameterized TRX names were reviewed and the
replacement S3 passed 1086 tests, zero skips, 71 HIR / 93 MIR / 30 LLVM checks
and native exit 42. The matching receipt published
`5507937f0c8e6ed2e7a4e7d4d5034408a2c37b65`.

## Retained Thread Copy snapshots — published 1174497

Explicit `[copy seed]` can cross Thread.Spawn when the captured value independently
proves Copy and Send. It normalizes to Take without retirement or cleanup transfer;
no inferred Look/Change capture is promoted to satisfy retention. Existing Take
captures and result/failure Send checks remain. HIR/MIR now authenticate actual
capture fields, positional indices and nested/wrapper type equality at this route.
The existing backend evaluates capture values before allocation/start and returns
them in Work when start fails. No new capture kind, runtime or projection route exists.

Windows native evidence distinguishes success/source availability from timing:
the normal child reads its snapshot and the original remains usable after Join.
Allocation/platform rejection tests mutate the original to 99 before invoking
returned Work, which must retain 21; allocator/start/free counters and exact error
variants remain checked. Mixed Take resource plus Copy cases observe one cleanup
on direct success/failure, use-return/use-failure, and conditional Panic. Explicit
capture lists are intentional because Copy pins the complete capture set.
Borrowed Look/Change, non-Copy, NoSend and borrowed Span captures still reject.

The Panic fixture exposed an independent Primitive MIR disposition mismatch:
`use owned = take resource` had lowered to authenticated cleanup calls on owned,
but disposition reconstruction searched only registration/cancellation actions.
The existing cleanup-local lookup now recognizes those lowered calls as well.
It does not replace per-exit ownership verification. A CodegenReady mutation
removing Panic cleanup alone rejects MIR055 despite a surviving return cleanup;
removing all cleanup calls rejects MIR057. The declared fallible contract is kept.

A malformed negative fixture used reserved `view` as a capture name and exhausted
memory in parser recovery. Both capture and parameter loops now use the existing
position-progress guard; global expect/delimiter behavior is unchanged. Six small
malformed lists recover the next function, and 128 repeated invalid keywords
produce finite diagnostics. Pre-cancellation still throws; arrival during recovery
and whole-parser work/latency bounds are not established. The valid borrowed Span
negative is separate from this malformed-source regression.

Focused evidence passed 18/18, zero skips, clean Release in
`.buk/test-results/17b77089aacb45b082e26899b5b4d979`. The later independent HIR/MIR
capture-mutation fact passed 1/1 in
`.buk/test-results/bfd10147711c44baa334fff529f7e89a`, covering lost Copy/Send proof,
field identity, index, payload type, attached cleanup and borrowed mode.
Earlier failures remain evidence: initial SEM227 reproduction
`eb2af7d477464fae9fddf0f168bc0828`; fixture MustDrop/Panic mistakes
`6f9f4222499246e0a447505e6e869a54` and `b868af191869454e8b2c59ff3aef3fc3`;
parser OOM plus Primitive MIR057 in `2a575166518944dbaf06f25ea7e1324a`;
after parser repair 10/11 passed with the remaining disposition failure in
`3c5e824b8f9a40108d9e48d76a37fe16`. The two cleanup-removal mutations first ran
1/2 in `21638c02ac554a9c834bd2c4f9c48c98`: both rejected, but the all-removed
case correctly returned MIR057 rather than the fixture's expected MIR055.
The assertion now distinguishes them. Temporary debug output is removed.

Broader affected validation passed 223 tests, zero skips, clean Release in
`.buk/test-results/d043923fb3e74f4d8938e2ba8be5b24a`, including both corrected
cleanup-removal assertions and the callable/concurrency/parser neighbors. Final
independent reviews and targeted rereviews cleared the settled identity. Terminal S3 passed 1109 tests, zero skips, 71 HIR / 95 MIR / 30 LLVM checks and native exit 42. The matching receipt published `1174497060108f81034402d0af09ee9331920cbc`. This is bounded Thread.Spawn
Windows acceptance; general retained/foreign
callbacks, source-free retained generic capsules, the remaining closure explanation
matrix, runtime/Once, fresh-process distribution and Linux remain unfinished.

## Inferred disjoint scoped-child writes — published 6987426

The existing scoped-child route now has a complete Windows source/native fixture
for two disjoint writes through inferred captures and contextual scope authority.
The pinned comparison uses the same operations. Both children must start; checked
writes must leave 20 and 22 in their respective original fixed-array elements,
observed only after Thread.Scope returns. Returned Work on start rejection cannot
satisfy the started-count check. The source imports canonical Option through the
test package's explicit Std.Kernel dependency.

The same fixture rejects two children capturing the same half and parent mutation
after a child starts, in both inferred and pinned forms, specifically with MIR061.
Older parent-mutation and overlapping-child assertions also require MIR061 rather
than accepting any MIR failure. This reuses the existing binding, relation, MIR
and native owners; no compiler contract or phase check changed.

Initial fixture failures remain recorded: missing Option in
`.buk/test-results/a80e68ca87f249538ab85070cc5fa089`, then undeclared direct Kernel
import in `.buk/test-results/e403715f3484486faccef20f4d13b626`.
The corrected pair passed 2/2 in `101c2fd14dd843a692598d7c13d2c195`; the same-half
extension passed 4/4 in `4db81ee4440242b1982d820cd3c1200c`; six variants plus two
older neighbors passed 8/8 in `faef478edc224156a316d84b1a6e3689`. Independent review
then strengthened each element's expected value and removed the older parent
fixture's alternative crossing diagnostic. The settled affected run passed 224/224
with zero skips (`8b1e076a9efe40ec932b1609199403e9`). Three independent reviews
and targeted rereviews cleared the candidate. S3 passed 1114 tests, zero skips,
71 HIR / 95 MIR / 30 LLVM checks and native exit 42. The matching receipt published
`6987426ee596673a411f155419886ae73f962ee8`.

This is bounded acceptance through the named WriteHalves orchestration helper.
It does not establish the freeze's multistatement closure spelling, general
owner move/drop/reset/rewind rejection, source-free scoped generic parity, or
full closure acceptance. Those, the remaining explanation cases, runtime/Once,
fresh-process distribution and Linux obligations remain open.
## Nested Take and parameter explanations — published 08f03cc4

The existing source-authority owner has executable acceptance for nested Take
captures and contextual/explicit Take parameters. A nested Resource transfer
produces two distinct capture facts: both retire, but only the outer construction
transfers the caller's armed cleanup. Its witness is the inner closure expression;
the inner fact points at the actual take use. Both ownership and api queries must
retain these exact distinctions and UTF-16 ranges.

Take parameter facts retain the expected-contract or explicit source origin,
normalized Take mode and corresponding parameter/authority-use witness. Capture
retirement/cleanup fields are absent from parameter facts. Both source spellings
consume the resource through the ordinary callable contract and execute native42.
No compiler or explanation route changed; these tests reuse the existing owners.

All four focused cases passed with zero skips and clean Release in
`.buk/test-results/94eb844e7d3a4363a4f018ca832ad3bb`. Three independent reviews and targeted rereviews cleared the candidate. The affected run passed 152 tests (`028bb78e961b4c899d77e2ae00c474b2`); terminal S3 passed 1118 tests, zero skips, 71 HIR / 95 MIR / 30 LLVM checks and native exit 42. The matching receipt published `08f03cc4a1cc0feaae85ba3a0aa64d49e7cfd5ca`. This closes the named Take
explanation evidence gaps, not the entire closure freeze matrix. Block-bodied
closures, broader owner invalidation, source-free retained/scoped generic parity,
runtime/Once, fresh-process distribution and Linux obligations remain open.

## Expected-contract block callbacks — published 80253e4e

Callbacks with an expected result contract now accept ordinary statement blocks.
The parser reuses block parsing, and binding reuses statement binding and return
completion. Callback result, failure, loop, cleanup and parameter authority state
is isolated from the enclosing body. Inferred captures traverse assignments,
branches, loops and deferred actions; pinned lists still constrain that inference.
Expression callbacks retain their capture-before-return-local allocation order.

Direct Thread.Scope blocks now execute the same two disjoint writes as the named
helper, with both children started, exact original elements 20/22 after join and
native result 42. Inferred/pinned, helper/block, same-half and parent-write variants
retain specific MIR061 rejection. Other blocks cover nested parameter shadowing,
generic Take callables, local mutation, defer, return/failure, outer-owner isolation,
and the existing same-process Windows source-deleted generic capsule comparison.
The mixed Thread resource cases invoke blocks through Work/Dispatch; they do not
establish direct Thread.Spawn block syntax. Their shared counter proves one cleanup
on success, failure, use, defer and Panic. Empty cleanup fixtures prove admission
and transport only.

The reached consuming-defer repair keeps owners readable until scope exit. HIR
accounts for authenticated pending Take defers on controlled exits and retires
scope-local deferred owners and their exact captured cleanup registrations when
that scope ends. Deferred liveness covers use initializers and AwaitFor bodies;
duplicate consuming registrations reject. MIR applies ownership discharge at the
exact authenticated LIFO cleanup instruction. Pending failure/Panic protection is
semantic-phase evidence; Primitive/CodegenReady still require actual lowered calls.
Ordinary deferred actions use the existing committed-target classification, while
real cleanup functions retain discharged-target classification.

Fallible Take capture summaries compose only through a known actual Take closure
argument whose exact consumer parameter has a singleton verified Invoked summary.
Construction alone supplies no invocation evidence. Abandoned, mixed and wrong-
parameter invocation cases reject with SEM174. Both consumer and generated-body
dependencies participate in the existing bounded worklist and invalidation; both
summary paths normalize callable markers. A concrete conformance phase fixture
routes the actual dispatcher through its source-allocated interface slot. No new
IR, callable family, ownership authority or package route is introduced.

Focused evidence includes 12 scoped-write variants (`e233b78454634fada0a3dcedb340a1cc`),
8 defer checks (`3398463252f04ec2a3856e10ad477f1a`), 148 HIR/MIR checks including
removed return/failure/Panic cleanup calls (`ad45687d5adb43abbe81ef1a96ff1957`),
7 resource block native cases (`7cf82b77eede499b8030f8643bcdffd9`), and 3 invocation
rejections (`47fef7c93902449baaccb525aa5e7406`). The affected run passed 345 tests,
zero skips, clean Release (`689f8e28248f4956a52231abd504dddb`). The final two phase checks passed with clean Release and zero skips (`bfdac66982d94e9e9c27e41c3d2eac0b`). The interface fixture verifies transformed SemanticGeneric input and the original source through CodegenReady; the untrusted mutation API deliberately issues no trusted phase wrapper. Three independent reviews and targeted rereviews cleared the settled input. Terminal S3 passed 1164 tests, zero skips, 72 HIR / 100 MIR / 30 LLVM checks and native exit 42. The matching receipt published `80253e4e69d3061c2f06df6b31ff700fa2a6fe75`.

Earlier failures are retained: initial block fixtures had callable-declaration,
Panic-protection and diagnostic-expectation mistakes (`601ecd81f6c94707962de4d16925d15c`).
The corrected fixtures exposed deferred ownership and missing invocation composition
(`781daaca5a3e403681280b68bf36c4e0`, `bb4047269e72463da3a7e7c82c50bf3a`,
`92be10bc79014f1896a19fbcb7d6113b`). A conditional-owner assertion was corrected to
SEM169 (`fe26d5c6b67d43839d43781a3e9bb105`). The broader 306/308 run exposed expression
identity-order parity (`dcc9113166dd4d249dde4b4dd880b0b5`); the repair passed all
18 boundary/parity cases (`467c9e5f644d4a3a959e4e5463d2ab22`). Initial interface and
before-entry test assumptions failed (`bdd7d34114e1423cb8e94e6ceb4949bb`). The actual
interface/resolver checks passed, but attempted before-entry native cleanup was
rejected with MIR057 (`5aaee1be00274ab19431387bd876e182`). The regression now requires
that exact rejection after Binding/HIR admission; it claims no cleanup execution.

At that publication, blocks without an expected result contract remained unsupported. Named-local closure
summary tracking, mixed invocation/abandonment composition, pre-entry capture cleanup
transport, broader retained/foreign callbacks and the full freeze matrix remain
open. Parser evidence covers malformed-block recovery and pre-cancellation, not a
general arrival-time/work bound. Source-free evidence remains the exercised generic
substitutions in one Windows process. Runtime/Once, fresh-process distribution and
Linux obligations remain unfinished.

## Direct Thread.Spawn block results — published 796c8924

Direct `Thread.Spawn(|| { ... })` now infers one exact result type from its
ordinary return operands. Each operand binds once without a result expectation;
explicit Take reuses the ordinary transfer owner. Nested callbacks have isolated
result witnesses. Expected-contract blocks and expression callbacks retain their
existing paths. Unit fallthrough and return completion reuse the statement owner.

This is syntactic return checking, like declared bodies: `panic; return 42;`
supplies an i32 witness, while `return 42; return false;` rejects with SEM026.
A return operand which always exits supplies no witness. With no such concrete
witness and no normal fallthrough, SEM227 requires a result contract. Non-Unit
fallthrough still rejects with SEM030. No enclosing result type is borrowed.

Stopping returns become expression statements while preserving operand signatures,
origins and evaluation order. Only a nonretiring transfer marker without captured
cleanup is removed. HIR independently uses its existing stopping-expression proof
and then fully verifies the expression; actual owned-result discards still reject
with HIR044 and forged call result metadata with HIR026. No verifier is bypassed.

Finite Windows native cases cover i32/bool/Unit, branch order, loops, a generic
Identity call with concrete i32 result, nested typed blocks, failure and Panic,
all-bottom match, and a taken Resource result. Direct inferred Take capture with
`use` requires a started child, its selected exact result/failure/Panic outcome,
and an observed cleanup count of one. NoSend results and borrowed captures reject
with SEM297 and SEM227 respectively. Empty-cleanup result fixtures prove transport
and admission, not a cleanup count. Generic Identity does not establish symbolic
generic block-result inference or a fresh-process/source-free Thread.Spawn lane.

Initial 15 checks passed (`b6f1adcce369425699fccbff8f7d1772`). The 20/23 run
(`84cfbade0bea48f28a15382a75a7c90b`) exposed fixture mistakes: unsupported expression
if, missing use, and partial owned-result matching. A test rebuild then failed on
two F# fixture identifiers/overloads. The 29/34 run
(`43b3cd1a092241ea84884be7566d74b2`) exposed the return-only transfer marker at the
HIR statement boundary, a mutation fixture that missed that wrapper, and the wrong
borrowed-capture diagnostic. Review also found an unexpected-failure success mask;
each outcome now checks its selected branch. The repaired 33/34 run
(`47227a8391534a1eb6c50312d779454c`) passed all implementation/phase/native cases;
its remaining borrowed-capture expectation was still stale and is corrected.
The affected run passed 321 tests, zero skips, with clean Release (`af74ec6c9d9d4c58bf724380189f68e3`), including all 34 new inference/ownership/phase cases. Three independent reviews and targeted rereviews found no remaining confirmed finding. Final identity rereview cleared the candidate. Terminal S3 passed 1198 tests, zero skips, 75 HIR / 100 MIR / 30 LLVM checks and native exit 42. The matching receipt published `796c8924e231615e090d1bd219c5592697f4f864`.

The full closure freeze matrix, symbolic generic retained/scoped source-free parity,
pre-entry capture cleanup transport, runtime/Once, fresh-process distribution,
general query work bounds and Linux obligations remain open.
