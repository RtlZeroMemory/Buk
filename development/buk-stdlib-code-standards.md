# Buk Stdlib code standards

**Status:** owner-required standard, adopted 2026-09-07 and amended by decision
D5 on 2026-09-24. The implemented Std is migrated (S08) and the numeric-policy
step is strict for Std profiles.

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
renamed package is included automatically. The current baseline is 20 packages
and 31 source files, not a permanent allowlist.

Implemented Thread/Sync/Runtime code is included even while broader runtime
capabilities remain incomplete. Completing absent future APIs is separate from
modernizing existing behavior. A compiler defect that forces avoidable source
ceremony is a prerequisite to repair, not final clearance.

## Ordinary source forms

Use the authenticated Kernel prelude for `Option` and `Result`; omit an explicit
import member when it resolves to that same identity. Keep imports of user-owned
names. Use `_ = expression;` for an intentional discard only after handling typed
failure and proving the result has no MustDrop obligation. Empty arm blocks are
`{}`. A value-if supplies a value from each live arm; arm-local statements precede
its tail expression. Statement-position match/catch blocks have statements and no
tail expression. Prefer these forms to no-op or single-arm helper functions.

Name shared literal text with `const Name: StringView = "literal";` at module or
inherent scope. Text constants have static backing; local and associated text
constants and computed initializers remain outside the admitted scope.

## Numeric values: named constants for domain numbers

Decision D5 (24 September 2026, [decision log](decision-log.md)) replaces the
earlier "no small-number exemption" rule. Integer literal tokens whose value is
0, 1 or 2 may appear anywhere in Std source, in any spelling (decimal, hex,
binary, with separators); a negative such as `-1` is unary minus applied to an
exempt token. Every other numeric literal token is permitted only in the
initializer of a named constant declaration. This includes masks, shifts,
status/sentinel codes, array capacities, repetition counts, enum discriminants,
defaults, layout and FFI attribute arguments, and floating values when admitted.
Computed runtime values remain ordinary expressions; this rule does not turn
dynamic data into constants. The compiler-backed numeric-policy step enforces
the rule strictly for Std.

Use a named constant for 0, 1 or 2 when the number has a domain meaning worth a
name (`NativeSuccess`, `StandardErrorHandle`); do not create names such as
`CountedEntry = 1` or `NextFrontierSlot = 1` merely because a literal appears.

Implicit compiler-assigned enum tags require no artificial discriminants;
explicit discriminants follow the rule. Character/byte spelling must not be used
to conceal a fixed numeric protocol value; name that value at its domain owner.
Comments and literal text are not numeric expressions. An expression embedded
inside an interpolated string is code and follows the rule. Numeric array/table
data may appear inside a named constant initializer; an anonymous table or
ordinary `let` binding is not a constant definition. A decimal/hex/binary spelling
or digit separator does not change the rule. Booleans and Unit are not numbers.

```buk
const CopyBufferBytes: usize = 4096;
const NativeSuccess: i32 = 0;

// In a body:
if count == 0 { return; }
let buffer: [u8; CopyBufferBytes] = [0; CopyBufferBytes];
if status != NativeSuccess { fail FileError.Native(status); }
```

Choose each name for its actual meaning; do not reuse a count constant as a byte
through a cast simply because its value matches.

Constants describe meaning, units and ownership of policy:

- Keep a constant at the narrowest legal owner that shares its meaning. Reuse an
  existing constant for the same concept; equal numeric values do not establish
  equal meaning.
- Prefer `NativeSuccess`, `BytesPerWord` or a domain-specific capacity name.
  Reject `Magic42`, `Value4096`, indiscriminate `Zero` or `One` catalogs, an
  unrelated global Constants module, and one alias per use that merely hides a
  literal. A constant table groups one genuine data domain,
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

The compiler-backed literal check (`bukc numeric-policy`) is the only gate. No
regex-based alternate Buk parser, global suppression, generated-source exclusion
or mutable magic-number baseline is acceptable.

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

Failure sets follow IT4 ([failure](../language/failure.md)): an exported
non-generic Std API spells one small nominal error; an exported generic
signature may spell a set computed from its type parameters (for example
`Self.Error | AllocError`). Bare `fails` stays on private helpers. Do not add a
hand-written wrapper error where a generic set already says the same thing.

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
the historical [modernization plan](../roadmap/history/stdlib-modernization-plan.md) for background; the [roadmap](../roadmap/roadmap.md) owns execution and the SB decisions in the [decision log](decision-log.md) own the Std program.

## Structural range Start zero

Decision D5 subsumes STD-STRUCTURAL-LITERALS-001. A range Start zero is exempt
by its value like every other token valued 0, 1 or 2, so the policy no longer
depends on a typed `Range[usize]`/`RangeInclusive[usize]` Start and the binder
records no structural zero facts. There is still no rule that an identifier
near a mask makes a larger literal meaningful. Report identity is
`buk.numeric-policy.v3`. Historical S08 compliance and receipts retain their
exact original policy scope; a policy amendment never retroactively clears debt.
