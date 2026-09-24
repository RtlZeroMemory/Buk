# S02 — Expression-local inference acceptance

CORE-INFERENCE-001 A/B implements the selected-call and selected-nominal surface
in [the scoped queue](post-refactor-slices.md). Semantics remain owned by
[language inference](../../language/inference.md). Publication requires the settled
three-report review and semantic-generics-interfaces receipt; this inventory is
not a receipt.

## Implementation

ExpressionInference reuses its structural equation matcher for calls and nominal
field/payload equations. Immutable name/type summaries discover independently
available arguments and ready callback results; a monotone region loop propagates
them without constructing runtime locals, captures, loans or cleanup events.
DeclarationCompletion retains selection and semantic interning. Enclosing generic
parameters are rigid identities; unknown parameters of a selected application
remain inference variables. Explicit arguments pin the same substitution.

BodyBinding validates every supplied argument once in source order. Product HIR
retains source field order; MIR evaluates and snapshots those values before
reordering completed values for the declaration's physical layout. The HIR
verifier independently requires every declared field identity exactly once.

Expected types reach products, tuples, aliases, returns and nested selected calls.
Known callback inputs admit expression/block result evidence, including declared
instance calls, tuple locals and pattern-bound payloads in separate arm scopes.
Selected products/cases/factories use fields, payloads and expected owner types;
partial explicit arguments still constrain the result. Match arms may provide one
exact solved nominal anchor. No global case-family search is performed.

QueryLimits.MaxInferenceWork charges the equation and discovery recursion under
the existing request budget/cancellation owner, including nested calls and source
flow summaries. API explanations retain local argument/callback/field witnesses
and available local annotation/return origins. Unknown imported source origins
are not fabricated as consumer ranges. Conflicts use a distinct conflict reason
at the expression; missing evidence retains the required-type-arguments reason.

## Executable acceptance

The following checked-in tests are the executable inventory. The publication
receipt binds the actual settled run, counts, platform and report hashes.

| Requirement | Evidence owner and independent oracle |
| --- | --- |
| Whole-call substitution, callbacks and expected structure | ExpressionInferenceTests and GenericCallbackContextTests: both named orders; explicit references; two-callback chains; nested return isolation; field/tuple/alias/return/nested expected context; missing/cyclic/conflicting evidence and separately bound initializer negatives |
| Selected nominal construction and match anchors | ExpressionInferenceTests: product/case/factory inference, positional/named partial pins, expected List owner, missing Result error/collection element rejection, both arm orders and conflicting/unqualified anchors |
| Source evidence and phase admission | ExpressionInferenceTests: exact annotation/argument/payload substrings; independent duplicate typed HIR field-ID mutation rejects HIR009 |
| Runtime ordering | NativeTests: whole-call capture snapshots distinguish named orders; argument counter remains one; product markers run in supplied field order while physical fields retain their declared identities |
| Failure and cleanup | NativeTests: native callback error beneath distinct outer error; owned collections discharge residual resource payloads includes explicit/inferred failed/Panic argument traces FR, with later argument/callback markers absent; unprotected MustDrop pre-entry capture remains MIR057 |
| Source-free reconstruction | NativeTests: source-present First then source-deleted unseen Second generic callback and nominal product/case/factory consumers, explicit/inferred pairs, native exit 42 |
| Work and cancellation | QueryTests: measured nested/wide callback work, exact exhausted work key/count, cancelled binding uncached, fresh adequately budgeted binding succeeds and passes HIR admission |
| Existing contract distinctions | Callable/HKT regression tests retain explicit capture pins, retired-owner rejection, failure identity, infallible/Never and Direct/Suspending checks; ordinary validators remain authoritative |

Native/source-deleted evidence here is Windows x86-64 in the same test process.
It does not establish fresh-process distribution or Linux execution. The complete
terminal profile also checks architecture, HIR/MIR/LLVM, native spine and truth.

## Preserved boundaries and next work

Integer literals retain current commitments; delayed defaulting is S05. No
constraint/associated-family search, cross-statement inference, ownerless factory,
implicit authority escalation, callback error union, new callable representation,
runtime completion or general Meta capability is added. Existing strict no-capture
pins and explicit transfer sites remain meaningful.

Std numeric policy remains report mode and whole-Std migration remains S08.
S01 constant/index ownership and opaque compiler admission remain unchanged in
scope. The next fresh worker is S03, CORE-IO-002 then CORE-IO-003. This worker
publishes S02, sends the verified handoff and stops.
