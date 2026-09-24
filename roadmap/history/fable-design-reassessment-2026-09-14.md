# Design gap reassessment — 14 September 2026

The owner requested a full assessment of the fifteen Fable proposals while S11
was implementing Iterator materialization. This record accepts the corrected
targets below, rejects specific unsound or conflicting rules, and preserves
evidence gates. It is a design decision record, not independent review clearance
or implementation evidence. [The roadmap](../roadmap.md) alone owns execution order.

The subsequent [N1–N12 assessment](claude-follow-up-reassessment-2026-09-14.md)
amends this record: N2 replaces P6's spelling with sealed aggregates and adds
hidden inline opaque representation; N1/N7 complete enum/flags behavior;
N4/N5/N6/N10 complete backing and collection requirements; N8/N9/N11/N12
consolidate coherence, repair and naming. Earlier rationale remains historical
where explicitly superseded; canonical owners carry the current target.

Submitted proposal SHA256:
`f5b8102a7d548090acbddbe86ba721f78f6441def223b86bb64155abcbaff903`.
The input is retained in the coordinator's ignored assessment staging directory.

Assessment used the submitted proposal text, canonical language/Std contracts,
the capability ledgers and actual parser, callable model, numeric and Std owners
in the S11 working checkout. S11's work was still changing; conclusions about
its unfinished implementation are deliberately bounded. No new compiler tests
were run for this assessment. Existing validated rows retain their old scope.

## Decision and delivery matrix

| Proposal | Disposition | Canonical owner / acceptance ID | Delivery |
| --- | --- | --- | --- |
| P1 bits, widths, integer APIs | Accept bits and named operations; split ordinary-width closure from wide integers; defer a broad Integer interface until its consumer | [Types](../../language/types.md#integer-operations-amendment); CORE-BITS-001 | After S13; range prerequisites included, wide integers at a measured consumer |
| P2 ranges and slicing | Accept with bounded cardinality, inclusive-end and authority corrections | [Arrays](../../language/arrays.md#range-values-and-slice-expressions), [iteration](../../language/iteration.md#range-iteration); CORE-RANGE-001 | After bits; alongside the narrow P12 migration |
| P3 negated pattern / early exit | Accept, with owned residuals and real CFG dominance | [Control](../../language/control-patterns.md#negated-pattern-and-surviving-bindings); CORE-PATTERN-EXIT-001 | After range foundations, before parser/API breadth |
| P4 value if | Retain the already accepted experiment; reject immediate admission | [Control experiment](../../language/control-patterns.md#conditional-expressions-and-value-blocks); existing D03 | Human comparison gate remains; eligible work continues while it is pending |
| P5 mandatory export facts | Reject mandatory repetition; retain deliberate pins and strengthen API drift visibility | [Borrowing](../../language/borrowing.md#public-contract-stability), [services](../../compiler/services-tooling.md#failure-sites-and-public-contract-drift); existing D02/D08 | Contract tooling / source-free product lane |
| P6 restricted-construction aggregates | Accept public readable shape; N2 names it sealed and reserves opaque for hidden representation | [Modules](../../language/modules-packages.md#restricted-construction-aggregates); CORE-OPAQUE-AGGREGATE-001 | With first validated-header/parser consumer, before serialization breadth |
| P7 automatic cleanup tier / default resource discharge | Reject both automatic tier and unique-cleanup default | [Ownership](../../language/ownership.md#resource-policy-reassessment); existing D04 | Preserve current law in S13 and Runtime |
| P8 delete effects / capability taxonomy | Reject deletion; accept completion of explicit platform authority | [Effects](../../language/effects-capabilities.md#platform-authority-completion); CORE-PLATFORM-AUTHORITY-001 | Before new OS/Runtime IO breadth; with real root/native integration |
| P9 callable result relations | Accept contract completion; reject blanket all-input defaults and dangling environment example | [Callables](../../language/callables.md#borrowed-callable-results); CORE-CALLABLE-RELATION-001 | First prerequisite of S13 resource/lending composition, after P16/S12 |
| P10 N-way selection | Accept homogeneous bounded Any, retain distinct heterogeneous Two role; reject Operation.Map premise | [Runtime](../../std/runtime-async.md#bounded-n-way-selection); STD-SELECT-N-001 | Operation/ExternalCompleter and containment first; before N-source Beacon use |
| P11 nominal arithmetic | Accept finite static operator contracts, consumer-led | [Generics](../../language/generics-interfaces.md#nominal-arithmetic-contracts); CORE-ARITHMETIC-CONFORMANCE-001 | With Duration/Instant or another concrete scalar consumer before temporal/SIMD breadth |
| P12 structural literals | Accept narrowly recognized range-zero source form; reject magnitude-wide and arbitrary offset/mask exemptions | [Std standard](../../development/buk-stdlib-code-standards.md#structural-range-start-zero); STD-STRUCTURAL-LITERALS-001 | Atomic compiler-policy/standard/Std migration in range lane; current strict policy stays active |
| P13 doctrine/reference fixes | Accept corrections; do not add general overload search or misstate declaration rules | [Syntax](../../language/syntax.md), [Normal Buk](../../language/normal-buk.md), [grammar](../../language/grammar.md), [Foundation](../../std/foundation-api.md) | Documentation reconciliation now; executable examples follow feature admission |
| P14 propagated failure rendering | Accept one service-backed call-site contract; distinguish it from resource disposition | [Services](../../compiler/services-tooling.md#failure-sites-and-public-contract-drift); CORE-FAILURE-SITES-001 | Core service with artifact/API lane, editor rendering with LSP |
| P15 Foundation conveniences | Accept one Create default, SplitAt, consuming Option helpers and examples, with ownership checks | [Foundation](../../std/foundation-api.md#foundation-convenience-amendments); STD-FOUNDATION-POLISH-001 | Relevant collection/resource consumer; no separate convenience-family lane |
| P16 name-first declarations (owner follow-up) | Accept uniform named value slots; preserve inferred names and semantic roles; complete the typed-closure annotation gap | [Grammar](../../language/grammar.md#name-first-declaration-target), [migration plan](name-first-declarations-plan.md); CORE-DECLARATIONS-001 | Dedicated S12 after S11; former callable/resource S12 moves to S13 |

All new capability rows start at designed-implement-later, with no evidence IDs.
A bounded historical core row does not imply that these additions are available.

## P1 — real omission, materially underestimated implementation

The grammar lacks bit operations and %=; the Windows UTF-8 conversion uses
multiply/divide/remainder and named radix constants. This is a real systems-code
gap. Bit operators and named integer behavior are accepted. Ordinary Boolean
and/or/not remain separate; masks retain semantic names.

The proposed "every C-descendant agrees" statement is false: Go puts shifts and
bit-and with multiplication and bit-or/xor with addition.
[Go specification](https://go.dev/ref/spec#Operator_precedence).
Buk chooses its own documented precedence and rejects unparenthesized mixed
arithmetic/bit families. Parentheses, closure bars, pattern alternatives, neutral
brackets, compound assignment and incomplete editor input need parser tests.

Shifts apply to integers, not flags: shifting can create undeclared flag bits.
Flags admit and/or/xor and complement masked to declared bits. Has means all
requested bits, so Has(Empty) is true; IsEmpty tests no set bits. Unknown raw flag
bits require checked admission. Signed right shift is arithmetic; unsigned is
logical. A u32 shift count outside the operand width Panics before lowering;
negative counts cannot satisfy that parameter. Rotate counts reduce modulo width.
LLVM itself returns poison for oversized shifts, so a bare IR instruction is not
a checked Buk implementation. [LLVM reference](https://llvm.org/docs/LangRef.html#shl-instruction).

The existing implemented widths are i32/i64/u8/u16/u32/usize. Designed i8/i16/u64
are not already implemented. isize belongs to ordinary target-width closure;
i128/u128 remain a separate consumer-led width extension, with layout, calling
convention, constants, conversions, backend and target evidence. C.SSize remains
an exact foreign type. No wholesale wide-integer prerequisite blocks ranges.

Named operation semantics must distinguish overflow from invalid division/counts.
The owning type document freezes those cases. A sealed Integer contract is
allowed only for the concrete operations needed by generic range code; a catalogue
of every possible integer member is not a prerequisite.

## P2 — accept the value/iterator split; complete the boundary cases

The design refers to ranges, while the expression grammar does not admit them.
A Copy endpoint value and separate Iterator state fit Buk's one Iterator road.
There is no basis for claiming Rust "regretted" its choice; that opinion is not
evidence for Buk's design.

Half-open reversed ranges are empty; reversed or out-of-bounds *slices* Panic.
Inclusive maximum endpoints must terminate without computing maximum + one.
Reversal of an empty range must not subtract from its lower endpoint.
StepBy uses a positive usize stride; zero Panics and reverse direction uses Rev.
Length cannot promise an infallible usize over a full inclusive usize domain;
use checked cardinality (TryLength) rather than silently wrapping or allocating.

A var owner is not permission to issue an exclusive view. Shared slicing is the
default; exclusive slicing requires an explicit Change use, with existing
disjointness/retention and invalidation rules. Index endpoints evaluate once in
source order. Fusion and bounds-check elimination remain measured optimization,
not an extra MIR family or source-admission prerequisite.

## P3 — accept; this is more than binder scope

Early-exit extraction addresses a real verbosity problem without adding guard,
let-else or Option failure propagation. The surviving success edge may introduce
bindings after a standalone negated-pattern if whose body has no normal exit.

The proposal's "diverging block owns nothing" is only true for an obligation-free
unmatched alternative such as Option.None. A different sum's unmatched case can
own resources. Take tests, nested payloads and partially moved products require
exact residual ownership on both edges; no-match is not permission to discard.

Acceptance must include return/fail/Panic/Trap, break/continue targets, Never
calls, nondivergent bodies, shadowing, reassignment, nested alternatives and
same-process/source-free joins. A borrowed temporary must stay live for the
surviving binding or be rejected. HIR/MIR must independently authenticate the
same join; a binder-only rename is insufficient.

## P4 — the existing gate has not been satisfied

D03 already specifies this candidate, including expected types, ownership,
cleanup, failure, await and malformed input. The existing gate requires
unfamiliar readers comparing at least three real sites, recording comprehension
time and errors. Dogfood examples establish use cases, not those human results.
An Option match is not itself a Boolean value-if candidate.

Keep the accepted experiment and its exact human gate. Deferred independent
review is not a waiver of this separate human evidence requirement. Do not
promote syntax or normalize Boolean value matches to it before admission.
No general tail blocks or ternary are introduced.

## P5 — fix drift visibility without reversing principal inference

The premise that public result relations cannot be pinned is false:
borrowing.md permits source pins. syntax.md and async-execution.md already allow
a deliberate Selectable suspends ceiling that differs from the inferred body.
A Direct implementation may reserve that contract. It is not the same thing as
declaring the implementation Suspending.

Effects, noalloc and safety ceilings also affect caller/boundary legality, even
when they do not add an await token. They cannot be excluded on the premise
that only borrowing and execution are API. The existing semantic API-diff owner
is the right place to display and, against a selected baseline, enforce drift.

Do not require an export modifier stack or force buk fix to materialize every
inferred result relation. Keep optional deliberate pins, normalized projection,
definition-linked drift diagnostics and an explicit baseline. No baseline means
no claim of compatibility checking. Relation refinement uses the existing
algebra including invalidation and retention, not a naive source-set subset.

## P6 — accepted public shape, revised by N2

The final spelling is sealed struct/sealed union. Hidden representation remains
opaque, including N2's inline fields. The authority rationale below is retained;
there is no opaque struct/opaque union compatibility route.

Read-only fields plus module-owned construction save forwarding accessors for
validated data. The form is accepted. Exported field/case names and payload
types are public API; changing them or adding an exhaustive union case may break
consumers. Private physical layout does not erase that dependency.

Construction, with-update, field replacement, Change projection and Take
extraction are module-owned. Ordinary whole-value transfer remains legal.
An external Look pattern does not move a field. Interior mutation through a
shared-capable field is still possible under that field's own contract; read-only
projection is not deep immutability. An invariant depending on forbidden interior
mutation needs a more restrictive exported view or the existing opaque wrapper.

No mixed field visibility, fabricated raw view, privileged test-package
constructor, or alternate representation path is introduced. Producer authority,
projection hashes and source-free rejection of forged construction must be tested.

## P7 — retain explicit resource policy

The proposal correctly identifies repetition, but a unique cleanup method
identifies a valid abandonment operation, not the policy the caller intended.
Automatically choosing FileWriter.Abandon cannot establish Finish success;
similarly, cancel/drain is not successful result consumption.

Direct/infallible/noalloc/no-Panic cleanup is not necessarily nonblocking,
constant-time or bounded in recursive depth. The proposal also incorrectly
describes StorageReclaim as recursively discharging element obligations; the
ownership owner explicitly forbids it. Lists, shared final release and recursive
payloads make the claimed structural bound especially misleading.

KEEP MustDrop/use and one captured Discharge. COLLAPSE repeated forwarding by
the already supported lexical using selection and verified obligation-free
default. Do not add an automatic resource tier or extend default_noop to unique
cleanup, including the P7-lite fallback. Preserve container mutation policy
validity and value-specific callable proofs. These are semantic obligations,
not evidence of accidental generic boilerplate.

## P8 — authority and effects answer different questions

The inconsistent *completion* of Platform authority is real. Authority answers
which operation a value permits; an effect summary records what an operation
may do. Holding a capability does not prove it is used, and taking a handle
can carry authority without a new named using slot. FFI also needs resolved-graph
permission. Deleting the taxonomy would remove audited facts and API checks.

Complete explicit platform roots and narrow authority before new OS/Runtime IO
breadth. Reuse nominal values/interfaces and current lexical using parameters;
the proposed local using binding is not currently admitted and is not added.
Call-site `using runtime` is likewise not Buk syntax. Root extraction passes
explicit ordinary arguments into a function whose using parameters forward them.

Withholding FileSystem is not a sandbox for code with other handles, native
authority or untrusted binary execution. Fake backends need ordinary explicitly
conformed interfaces and authorized factories; package kind grants no access
to private constructors. Preserve capability declarations and effects until
any future simplification demonstrates semantic equivalence; this assessment
authorizes no deletion of either.

## P9 — confirmed type-contract gap, with safety corrections

The parser has no callable relation slot, and SemanticModel.CallableContract
has no Relations or AccessSummary field. Function headers and call analysis do
have relation machinery. Thus this is a real missing first-class contract,
not evidence that all existing callback execution is undefined.

Complete named callable inputs, result-path presentations and normalized
relation/access identity using existing owners. Any required representation
change must reach substitution, aliases, conversion, HIR/MIR verification,
projection, hashing, erasure and source-free import in one slice.

The all-Look default is not Rust's one-input elision rule.
[Rust reference](https://doc.rust-lang.org/reference/lifetime-elision.html).
A union of input names also does not automatically preserve invalidators,
retention, nested paths or exclusive authority. Infer only a principal complete
contract from body and expected context; an ambiguous bodyless contract must
state its finite relation. A result from a destroyed func take environment
cannot borrow from self merely because a relation annotation says so.
Lending from a surviving environment requires its actual invocation loan.

## P10 — accept bounded N-way selection, correct the owner graph

Operation.Map is explicitly excluded by Buk's operation/wrapper design.
Ordinary Receive returns a semantic result; split-phase Begin-style APIs create
Operations. The submitted example is therefore not executable Buk.

Any handles a homogeneous fixed array of Operations with bounded storage and
source-order priority. A producer may use an explicit event sum for homogeneity;
there is no implicit boxing, Map adapter or new select syntax. Heterogeneous Two
keeps a distinct role in the same Select owner; do not generate Three/Four/etc.
Two is removed only if a future replacement preserves that capability and its
ownership surface with real migration evidence.

DrainSet must own the loser operations, their result disposal policy and required
runtime containment. It is not by itself a Discharge[T] implementation. Allocation
rejection must return the untouched operation array or complete a proved transfer;
it must not silently cancel, drop or strand the inputs. Zero sources, deadline
ties, already-completed sources and cancellation races are explicit acceptance
cases. This feature belongs after actual Operation/ExternalCompleter/containment.

## P11 — accepted finite dispatch, not arbitrary operator overloading

Nominal Add/Sub/Mul/Div/Rem/Neg can reuse the conformance model, with fixed symbols,
exact operands and associated Output. No conversion chain, output-driven search
or overload ranking chooses a candidate. Operators stay Direct, pure, noalloc
and free of typed failure; checked arithmetic Panic remains observable.

Compound assignment must evaluate the destination/place and RHS exactly once,
preserving reservation and value snapshots. Textual `a = a + b` is not a lowering
algorithm. The output must be assignable to Self and all incoming/resource exits
must remain proved. Nominal bit operator breadth is deferred to an actual bitset
consumer; spelling a Not interface must not overload Boolean not.

Land the finite contracts with Duration/Instant or another concrete scalar
consumer. Do not make every future interface a prerequisite of built-in bits.

## P12 — the problem is contextual; magnitude exemptions are wrong

0/1/2/-1 can be protocol tags, platform sentinels, flags and domain limits.
Arbitrary offsets and masks can be the most important constants in a decoder.
An identifier somewhere in an enclosing expression is not evidence that a mask
has a meaningful name. The proposed exemptions would bypass the current
compiler-backed rule rather than improve its precision.

Accept one narrow first amendment: literal zero as the Start of an admitted
Range[usize] or RangeInclusive[usize] value, where it denotes the first index.
It is selected by typed semantic shape, not a name or regex. Open slice bounds
already spell the zero structurally as `[..end]`. Keep all other domain numbers,
including strides other than the range protocol's implicit unit, named.

Do not enable this exception in prose alone. The range lane must atomically
update the compiler check, standard, skill/agent instructions, strict report
identity and actual source migration, with positive and negative witnesses.
Until then the existing zero-violation gate and every historical receipt keep
their exact meaning. Broader structural exceptions need concrete evidence.

## P13 — fix real drift; reject accidental new language rules

- Receiver authority is declared on self; ordinary Change/Take arguments carry
  call-site markers subject to the existing Copy/fresh-value rules.
- Failure propagation remains implicit in one declared domain; catch/attempt
  mark handling boundaries. This is a design choice, not an absent operator.
- Keep text Append and give formatted append the distinct AppendFormat role.
  A conformance fulfillment rule inspecting multiple inherent candidates does
  not establish general call overloading. No search is added for two doc lines.
- Let/var/const are name-first; parameters and fields are type-first, even when
  they have defaults. Static declarations and product field labels follow their
  own grammar. "All initialized declarations are name-first" is false.
- The actual S07 parser requires `scratch capacity as name { ... }`. Fix the
  grammar to require as/name; the proposal's optional binding does not match it.
  Fix Arena.Create to StorageDestination. Width/range sketches remain explicitly
  designed until their lanes land.
- Publish a compact Normal Buk entry reference with links to power roads.
  A fixed forty-page target is not a correctness or usability requirement.

## P14 — expose propagation separately from resource disposition

Existing failure explanation includes some source-operation and conversion
facts. It does not prove a complete per-call editor rendering contract.
Returned/Transferred/Discharged/Committed describe Take-owner disposition, not
the list of all calls that can propagate failure. Keep those records distinct.

The canonical service must identify each native failure domain, handler or
propagation destination and selected direct From edge, including nested calls,
generic specialization, catch and attempt. Source-free input can expose public
contracts, not unavailable private body sites. Never invent a site from a
signature or a source-text scan.

A configurable editor hint is on by default when supported; formatter/source
remain unchanged. CLI, JSON, LSP and AI consume one bounded semantic query with
stable source identities. Repair must recheck and preserve evaluation behavior.

## P15 — small APIs still have ownership contracts

Prefer List.Create with a default empty capacity over a competing WithCapacity
constructor. Empty construction captures the selected storage/payload policy
and allocates nothing until required growth. It must not fabricate a different
Discharge rule or silently change existing capacity behavior.

Use SplitAt for shared halves, matching SplitAtMut's existing terminology.
Shared halves retain source backing; mutable halves require proved disjointness.
Option.Map and UnwrapOr consume an owned Option when transferring a non-Copy
payload. An eagerly evaluated non-Copy fallback still needs disposition on Some;
do not silently destroy it. The initial UnwrapOr may remain Copy-payload-only
until an actual ownership-preserving consumer justifies a broader API.
Map must preserve callback failure/execution/backing and explicitly dispose any
unused owned callback environment. No hidden cleanup or clone is permitted.

Add Rejected.Value/Error pattern examples with explicit Take where appropriate.
These conveniences accompany real collection consumers and do not reopen
Option-to-failure conversion or create a second Iterator materializer.

## Acceptance discipline

New language work requires finite parser/admission/negative cases, independent
HIR/MIR verification, normalized .bki/API identity, source-free consumers and
actual supported native targets where semantics reach execution. Same-process
source removal and Linux source qualification are not fresh-process or Linux
native evidence. Operation traces must cover ownership on failure/Panic and
cancellation when applicable.

Human comparison remains required only where explicitly frozen, notably D03.
The owner has deferred independent reviewers and GPT Pro; an author attestation
must say deferred rather than claiming clearance. Only the active worker
integrates these documents and publishes them through the matching harness gate.
S11's implementation scope is unchanged. Each later substantial slice gets one
fresh GPT-5.6 Sol Medium worker after verified completion of its predecessor.

## P16 — name-first declarations, owner follow-up

Accepted. Struct declaration/initialization and function/local declaration order
currently differ. Put named value slots before their types, retain prefix
roles/authority and unchanged use-site labels. This supersedes retaining
type-first parameters/fields as the final target; P13's account of the current
compiler remains accurate until migration.

The qualification matters: this does not require annotations on inferred names,
types on implicit receivers, names on anonymous callable slots, or a new local
using statement. StorageDestination is a role, not another Look/Change/Take
mode. Initializer presence was never the rule for defaulted parameters/fields.

The [complete S12 plan](name-first-declarations-plan.md) covers grammar, whole
active-source migration, generators, embedded source tests, repairs, source maps,
normalized/public-contract parity, current references and native/source-free
acceptance. The parser currently lacks typed closure parameter admission, so
that example needs a real implementation extension. A lossless formatter by
itself cannot perform all this work.

The owner's later [throughput priority](development-throughput-plan.md) inserts
test-suite integration and measured compiler speed work after S11 and before
S12. Name-first remains the first feature change before further callable/API
forms multiply the migration. Move callable relations/resource lending intact to S13. No permanent
dual syntax, source-version framework or rewrite of immutable historical
receipts is authorized. The target is designed-only until actual publication.
