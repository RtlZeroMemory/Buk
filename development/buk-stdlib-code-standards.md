# Buk Stdlib code standards

**Status:** owner-required standard, adopted 2026-09-07. Existing source is not
declared compliant by adoption. STD-MODERN-001 must finish the entire migration
after its compiler prerequisites. The published CORE-ARCH-001 refactor preserved
this debt; S08 in the current product queue completes the migration and strict
integration. Earlier touched-source compliance does not complete that sweep.

This document specializes [Buk source code standards](buk-code-standards.md)
for every implemented Std package, public API, target implementation and
generated production Buk source. Language topic owners define semantics. This
standard defines how Std expresses those semantics. Apply both standards during
implementation and every independent slice review.

## Scope and quality bar

Std must demonstrate final, ordinary Buk using the capabilities implemented by
the current goal. Review public contracts and their implementations together.
Cover every `lib/**/src/**/*.buk` source, all source roots declared by Std
manifests, Windows/Linux variants, and generated production sources. A new or
renamed package is included automatically. The current baseline is 19 packages
and 30 source files, not a permanent allowlist.

Implemented Thread/Sync/Runtime code is included even while broader runtime
capabilities remain incomplete. Completing absent future APIs is separate from
modernizing existing behavior. A compiler defect that forces avoidable source
ceremony is a prerequisite to repair, not final clearance.

## Numeric values: named constants only

Every numeric literal or fixed encoded value used by Std source must be expressed
through a meaningful named `const`, with one typed structural exception: literal
zero may appear as Start of a semantically admitted `Range[usize]` or
`RangeInclusive[usize]`, including endpoint types established by surrounding
context. Recognition uses the authenticated compiler shape after a successful
package bind, never spelling, nearby names, a file allowlist or a second parser.
Open slice bounds (`[..end]`, `[start..]`, `[..]`) express the same first-index
or current-Count structure without a numeric token and need no exemption.
Computed runtime values remain ordinary expressions; this rule does not turn
dynamic data into constants. Every other numeric literal token is permitted only
in the initializer of a named constant declaration. This includes one, negative
values, floating values when admitted, masks, shifts, status/sentinel codes,
array capacities, indexes, repetition counts, enum discriminants, defaults,
layout and FFI attribute arguments. There is no small-number or platform-code
exemption.

Implicit compiler-assigned enum tags require no artificial discriminants;
explicit discriminants follow the rule. Character/byte spelling must not be used
to conceal a fixed numeric protocol value; name that value at its domain owner.
Comments and literal text are not numeric expressions. An expression embedded
inside an interpolated string is code and follows the rule. Numeric array/table
data may appear inside a named constant initializer; an anonymous table or
ordinary `let` binding is not a constant definition. A decimal/hex/binary spelling
or digit separator does not change the rule. Booleans and Unit are not numbers.

```rust
// Intended constant syntax; compiler breadth is completed by CORE-CONST-001.
const EndOfInputCount: usize = 0;
const CopyBufferBytes: usize = 4096;
const InitialBufferByte: u8 = 0;
const NativeSuccess: i32 = 0;

// In a body:
if count == EndOfInputCount { return; }
let buffer: [u8; CopyBufferBytes] = [InitialBufferByte; CopyBufferBytes];
```

Choose each name for its actual meaning; do not reuse a count constant as a byte
through a cast simply because its value matches.

Constants describe meaning, units and ownership of policy:

- Keep a constant at the narrowest legal owner that shares its meaning. Reuse an
  existing constant for the same concept; equal numeric values do not establish
  equal meaning.
- Prefer `EndOfInputCount`, `NativeSuccess`, `BytesPerWord` or a domain-specific
  first-index/capacity name. Reject `Magic42`, `Value4096`, indiscriminate `Zero`
  or `One` catalogs, an unrelated global Constants module, and one alias per use
  that merely hides a literal. A constant table groups one genuine data domain,
  not unrelated numbers gathered to evade review.
- Native constants retain exact ABI type, target and platform meaning; comments
  explain provenance where needed. No safe integer/address conversion is implied.
- Express derived constants using existing constants and the ordinary const
  evaluator. Do not copy computed values into unrelated owners.
- Do not move entire executable algorithms, impure calls or dynamic data into
  nominal constant initializers to avoid the rule. Initializers obey the frozen
  effect-free, stage-stable constant semantics and finite evaluation limits.
- Keep API exposure deliberate. Implementation constants are not exported only
  to satisfy the policy. Public const dependencies must project correctly.

CORE-CONST-001 owns missing language admission and the compiler-backed literal
check. No regex-based alternate Buk parser, global suppression, generated-source
exclusion or mutable magic-number baseline is an acceptable final gate.

## Ordinary source and inference

Use body/expected-contract inference for mechanically repeated facts with one
principal result. Keep `change` and `take` visible at actual authority uses;
omit redundant closure capture/parameter modes and generic arguments. Meaningful
local type annotations, explicit applications and parameter/capture pins remain
valid assertions under [the inference contract](../language/inference.md).
No comment/marker is required on each assertion; its actual contract/readability
purpose must survive review. Current normalized equality alone does not authorize
automatic removal. Explicit `[]` and pinned captures retain their distinct semantics. Never infer Copy, Clone,
Retain or stronger ownership merely to allow escape.

Prefer declaration-shaped callback parameters. Avoid callable aliases used only
to conceal modifier stacks, local annotations used only to relay a call's expected
type, and adapters that merely repackage an existing protocol. The Thread
discharger should use the existing Discharge policy after its compiler boundary
is repaired. First-class `scoped` is a real contract today; no blanket deletion
or invented escaping default is permitted.

An alias retained for a repeatedly used domain contract needs an inspected
readability/semantic reason. Do not replace it with a struct or opaque wrapper
solely to satisfy an alias count. Ordinary data uses structs/unions; borrowed
products use views; opaque identity protects construction or representation.
Remove dummy numeric opaque namespace carriers through the proper module and
authenticated owner when no value abstraction is needed.

## Failure, resources and storage

Same-domain failure propagates without a forwarding catch. Preserve catches
that restore state, translate a real domain, recover or choose policy. Result
is stored outcome data, Option is absence, and Panic/Trap/cancellation remain
separate. Ordinary suspension returns its semantic result through explicit
await; retain Operation only for genuine split-phase completion.

Use `use` only for a semantic resource obligation. Keep meaningful Finish/Stop,
cleanup, rejected-owner recovery, Discharge and StorageReclaim distinct. Never
hide resource destruction in storage reclamation or discard a failure payload
that owns a resource.

Forward one StorageDestination through `in:`. Auxiliary allocators remain
explicit. No hidden System fallback, spill, Clone, Shared, erasure or buffer.
Use `[T; N]`, SmallList, OwnedArray and List for their actual storage shape;
prefer Span/MutableSpan at boundaries that do not require exact N. Inline does
not promise native-stack placement. Keep safe checked indexing and the existing
Iterator protocol, `.Mut()`, `.Collect(...)` and builder `Build` transfer.

## Native boundaries and public API

Use the exact safe numeric conversion when it expresses an operation. Do not
simulate integer conversion with a temporary array, pointer reinterpretation
and unsafe read. Genuine FFI retains exact C identities, audited authority,
reason strings, error-capture ordering, lifetime and callback containment.
Never weaken provenance, retention or cleanup to shorten a wrapper.

API changes preserve or deliberately reconcile authority, failure, effects,
allocation, backing, execution, crossing and projected identity. Update ordinary
consumers, source-free consumers, docs and generated code in the same slice.
Delete replaced alternatives; keep no compatibility overloads or second owner.

## Consuming API names

Apply the [consuming-receiver naming standard](buk-code-standards.md#consuming-receiver-names).
Names communicate the actual transfer, completion, abandonment or residual
discharge action; `take self` remains the semantic authority. A fixed verb list
would mislabel legitimate APIs and is not a lint rule. Document consumption and
failure disposition, including on adapters, without adding call-site ceremony
or compatibility aliases. Check new/touched APIs during their normal slice;
this amendment does not initiate a rename sweep.

## Review and harness enforcement

Every independent slice reviewer reads this standard and the general Buk source
standard, checks the changed behavior within their lens, and states applicable
findings or why a requirement is not exercised. F# changes additionally require
the F# standard. A named source-ergonomics specialist does not relieve the other
reviewers of this duty.

The harness requires every reviewer entry to acknowledge the exact required
standards by repository path and SHA256. Missing, duplicate, stale or incomplete
acknowledgements reject settlement; receipts retain those identities. Semantic
quality remains an independently reviewed claim, not something a hash proves.

During the scheduled migration, existing numeric debt remains explicitly open.
Reviewers must identify newly exposed debt and the required constant-owner
prerequisite; they cannot call a package modernized while it violates this rule.
CORE-CONST-001 must add a lexer/parser-backed diagnostic for numeric tokens
outside named const initializers through the existing compiler/harness route.
Its strict whole-Std mode must discover all manifests/source roots and reject
unsupported or malformed source rather than report a false clean result.

Final STD-MODERN-001 acceptance requires zero numeric-policy violations, zero
unresolved ceremony findings and an exact inventory disposition for every
production file and public surface. Each retained explicit mechanism has a
semantic reason. Changed or newly discovered source reopens affected coverage.
The final check is required by the terminal profile and its receipt; invoking a
standalone linter or writing a clear report is not a substitute.

## Review questions

- Does each numeric use name its meaning, with literals confined to valid named
  constant definitions and correct widths/units/target semantics?
- Does the source express domain behavior with principal inference, and retain
  explicit authority only where it matters?
- Is each alias, adapter, catch, allocation, clone, resource binding, opaque
  owner and low-level boundary justified by actual behavior?
- Are success, failure, Panic and applicable cancellation/retention paths still
  correct, including rejected incoming values and cleanup order?
- Do source-free callers and target variants see the same intended contracts?
- Have sibling sources and consumers been updated and obsolete owners removed?

See [validation policy](validation-policy.md) for exact settlement and
[the modernization plan](../roadmap/stdlib-modernization-plan.md) for execution.

## Structural range Start zero

STD-STRUCTURAL-LITERALS-001 is active with CORE-RANGE-001. Literal zero is
admitted only as Start of a semantically authenticated `Range[usize]` or
`RangeInclusive[usize]` value. Direct product construction of those types follows
the same typed Start rule. End, Last, stride, index, protocol, status, mask,
capacity and offset zeros stay named. Unresolved, failed or unqualified sources
cannot produce the exemption. Report identity is `buk.numeric-policy.v2`.

There is no blanket 0/1/2/-1 exemption, arbitrary stride/index exemption, or rule
that an identifier near a mask makes its literal meaningful. Other semantic
numbers stay named. Historical S08 compliance and receipts retain their exact
original policy scope; a policy amendment never retroactively clears debt.
