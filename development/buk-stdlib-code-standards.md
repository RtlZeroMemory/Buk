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

## Std rewrite source profile

**Status:** proposed with the [Std rewrite plan](../roadmap/stdlib-rewrite-plan.md)
(decision SR26); binding once STD-REWRITE-PLAN-001 lands.

This profile applies to every `.buk` file that a Std rewrite slice writes or
changes, and to every later Std change. It sharpens the sections above; it
does not relax them.
- Each sprint's reviewers apply it line by line within their surface.
- Each violation is a finding. The writer either fixes it or records the
  concrete semantic reason the rule does not apply.
- "The compiler made me" is not a reason. Repair the owner instead.
- Size numbers below are review prompts, not lint thresholds.

### Language forms

- **Final forms.** Write the forms of the plan's language baseline:
  - value `if` and value-block tails, instead of helper functions, flags
    assigned in branches, or a `match` over `bool` (or one `is` test) whose
    only job is choosing a value. An exhaustive `match` over an enum or union
    stays the partitioning form;
  - `_ = expression;` for a discarded value that is proven free of obligations;
  - `try` on every propagated failure edge, including fallible insertion that
    hands back a `Rejected` owner (SR31);
  - failure sets (`A | B`), instead of wrapper unions;
  - pattern alternatives;
  - target-typed `.Case`;
  - inferred closure capture and parameter modes where one principal result
    exists; an explicit list or mode stays only as a deliberate pin;
  - name-first declarations, default parameter values and named payloads;
  - text constants for protocol text or text reused with one meaning.
- **Rejected forms.** These are findings:
  - `Ignore()` helpers and `let ignored` bindings;
  - relay locals that only carry an expected type;
  - forwarding `catch`;
  - nested `match` pyramids where `is`, a value `if` or a failure set
    expresses the same thing;
  - a `bool` returned only to satisfy an arm's type.
- **Iteration.** Use `for` over Kernel iterators and adapters, and `Collect`
  to materialize. Call `Next` by hand only when the algorithm needs residual
  or state control.

### Structure and size

- **Modules.** One concern per module. Root modules hold only canonical
  declarations and the members of declared types. Algorithms live in named
  core modules (for example `Spans`, `Bytes`, `Text`, `Hashing`, `Storage`,
  `RawTable`, `BTree`), never in grab-bag helper modules. The list is
  illustrative; each sprint spec names its own.
- **Thin generic shells** (SB15). A generic function whose loop performs no
  operation of its type parameters other than size, move or bulk copy
  delegates that loop to a non-generic core. A generic body over 20 formatter
  lines states in review why its loop needs the type parameters.
- **Function size.** A body over 60 formatter lines, or nested deeper than
  four levels, needs a review reason. A named algorithm core that carries its
  performance comment is exempt: its structure follows its cited reference.
  Split by meaning, never mechanically.
- **Target code.** Target-specific code exists only in the Sys ABI base, the
  `.Native` modules of `Std.Sys` and `Std.Sys.Host`, and the Std.Runtime
  backend modules the async sprint plan names. Every other package is shared
  code with no target branches and no per-target files.
- **Forwarding.** An owner reaches the view algorithms through the Kernel
  forwarding interfaces (`TextSource`, `SpanSource`, `MutableSpanSource`;
  SR32); their default members are the one sanctioned forward. Any other
  member, helper, alias, adapter or wrapper type that only renames or forwards
  is a finding (code standard 19).

### Performance

- **Algorithms once, on views.** An algorithm is written once over
  `Span`/`MutableSpan`/`StringView` and reached from owners through the
  forwarding interfaces.
- **Named algorithms.** Each algorithm core in its sprint's performance table
  names its algorithm, reference and complexity beside its declaration, and
  has its MEAS row (plan section 10).
- **Bulk primitives.** Copy and move of contiguous data, fill, and comparison
  of byte-comparable data use the bulk primitives (SR10). An element loop for
  any of them is a finding.
- **Allocation.**
  - A container never allocates its own storage per element. Elements that
    are owners are the caller's data model.
  - Reserve once, from SizeHint, a known count or a measured bound.
  - Grow geometrically.
  - Never call `Reserve(1)` in a loop; fallible insertion propagates with
    `try`.
- **Scanning.** Byte and text scanning goes through the Kernel cores
  (`IndexOf`, UTF-8, Two-Way). No per-byte Option-returning accessor inside a
  loop.
- **Bounds checks.** A hot loop iterates through an iterator, or by index with
  a bound the optimizer can prove. Unchecked access follows SR10: the reason
  names the proved bound, and a recorded benchmark shows the checked form is
  slower.
- **Copies.** No copy of a large value merely to observe it; borrow a view.

### Safety

- **Unsafe placement.** Unsafe code lives only in modules that the package
  manifest lists under `[unsafe] modules`, each with its invariant family.
  Each sprint spec gives the initial list for its packages, for example:
  - Kernel: Spans, Bytes, Text, Hashing, Cells, Atomics and the view
    declarations;
  - Memory: Storage, Allocators, Collections.RawTable, Collections.BTree and
    the Shared and Pool cores;
  - Sync: the lock core; Thread: the start record;
  - every `.Native` module and the ABI base.

  Std lint fails on unsafe code elsewhere and reports counts per module.
- **Unsafe reasons.** Every unsafe reason names the invariant it relies on
  (bounds, initialization, alignment, aliasing, lifetime, or a foreign
  guarantee) and where that invariant is established.
- **Safe signatures.** No raw pointer or native handle appears in any safe Std
  signature. Raw accessors are `unsafe AsPtr`/`AsMutPtr`, and the runtime's
  handle accessor is `unsafe AsNativeHandle` (SR24, SR33).

### API

- **Charter rules.**
  - One public name per operation. An operation with the meaning of a charter
    canonical verb uses that verb; other operations use a domain verb.
    Unpositioned insertion is `Add`; `Insert` is positional.
  - `in:` for new ownership, Option for absence, and small failure domains,
    composed as failure sets where needed (SR21).
  - A taken owner is returned on failure (`Rejected[T, E]` for fallible
    insertion, or a documented domain outcome), or its contract names its
    discharge through a captured policy.
  - No public field on a resource, guard or scope type.
  - The conventions of SR33 and SR39: `IsEmpty()` beside every `Count()`;
    `ByteLength()` for byte quantities; `Try*` only for a non-blocking variant
    of a blocking or suspending operation (the `TryFrom` protocol keeps its
    name); `IndexOf` for an element, `Find` for a subsequence, `Position` for
    an iterator item.
- **Construction** (SR39). An owner's `Create(…, in storage)` never allocates
  and never fails, so ordinary construction needs no `try`. A value
  constructor that validates may fail but never allocates; a constructor that
  allocates is named for it (`Allocate`, `From*`). A growable owner adds
  `WithCapacity(capacity, …, in storage) fails AllocError`. Node-based owners
  have only `Create`.
- **Naming doctrine** (SR39). The verb states the semantics; nothing else
  varies it.

  | Family | Rule | Examples |
  | --- | --- | --- |
  | Construction | `Create` builds a value from parts; `WithCapacity` reserves; `From*` converts another representation (the target owns it); `Of[T]` derives from a type | `List.Create(in:)`, `List.WithCapacity(n, in:)`, `Instant.FromUnix(seconds, nanoseconds)`, `Layout.Of[T]()` |
  | Acquisition | a domain verb that names the OS action | `Files.OpenRead`, `TcpStream.Connect`, `TcpListener.Bind`, `Command.Spawn`, `Termination.Install` |
  | Process singletons | `Current()`; console streams `Standard()`, `StandardError()` | `Args.Current()`, `Output.Standard()` |
  | Access | `Get(key or index)` and `GetMut` return Option; `[i]` is the panicking place on contiguous owners; properties are nouns without `Get` | `map.Get(word)`, `list[i]`, `file.Metadata()` |
  | Views | `As*` is free, borrows and cannot fail | `AsView`, `AsSpan`, `AsPath`, `AsOsText`, `AsText` |
  | Conversions | `To*` builds a new value that may allocate (`in:`) or validate (`fails`); `Into*` consumes `self` | `ToOwned(in:)`, `ToText() fails Utf8Error`, `IntoIter`, `IntoInner` |
  | Insertion | `Add` is unpositioned; `Insert(index, …)` is positional; `AddFirst` for the front end; `Set(key, value)` stores and returns what it displaced | `list.Add`, `deque.AddFirst`, `map.Set` |
  | Removal | `Remove(index)` panics past Count; `Remove(key)` returns an Option; `Pop` is the natural end only; `PopFirst`/`PopLast` name an end; `RemoveWhere` filters in place | `list.Remove(i)`, `map.Remove(k)`, `heap.Pop()` |
  | Iteration | `Iter` (shared), `Mut` (exclusive), `IntoIter` (consuming); `Keys`, `Values`, `ValuesMut` | `for x in take list` calls `IntoIter` |
  | Lifecycle | `Close` releases an OS resource; `Release` ends a loan, lock or count; `Finish` completes fallibly and returns the result; `Abandon` discards incomplete work; `Build` finishes a builder | `file.Close()`, `guard.Release()`, `writer.Finish()` |
  | Policies | a captured policy parameter is `discharge` (maps: `keyDischarge`, `valueDischarge`) | `Create[D](…, using discharge: D)` |
  | Abbreviations | none in public names except `IO`, `Ptr` and established protocol names | `ByteLength`, not `Len` |
- **Places and sources** (SR35, SR36, SR38).
  - A member that lends an element returns a `View` or `MutView`. Callers write
    through it with `op=`, `Set` or `Replace`, and Std never adds a `Get`/`Set`
    pair where a token suffices.
  - A contiguous owner conforms to `SpanSource`/`MutableSpanSource`, so it
    indexes and slices without a named accessor.
  - An API that only reads a borrowed path, OS string, text or span takes the
    matching source (`PathSource`, `OsTextSource`, `TextSource`,
    `SpanSource[E]`), as a thin inline shell over a non-generic core. Literals
    and owners pass with no conversion call.
  - Anything that allocates, validates, copies or loses information stays a
    named call with `in:`, `fails` or `Lossy`.
- **Payload-generic types** (SR29, SR33).
  - A type generic over a payload declares `requires T: MustDrop` once, at type
    level (OPAQUE-BOUNDS-001), so read-only members admit obligation-carrying
    payloads.
  - An owner that stores a Discharge policy takes it generically:
    `Create[D](…, using discharge: D) requires D: Discharge[T]`.
  - Every member that stores a value states its retention fact
    (`backed_by(self, value)` or `backed_by(result, value)`).
- **API shape.** Each sprint shows one paved call site per new public type,
  reviewed against the source-ergonomics questions. In particular:
  - a same-domain fallible insertion propagates with `try`, without a catch;
  - a storage-only value needs no `use`; a type is MustDrop only for a
    semantic resource or a captured payload obligation (SR18);
  - a literal path or argument needs no conversion call at all (SR38);
  - formatting reaches every sink through `Print` and `$"…"` (SR17).
- **Documentation.** Every export has a doc comment with an example that
  `bukc test` builds and runs as a doc-test. The comment states ownership,
  failure, allocation and blocking behavior when they are not obvious from the
  signature.
- **Signature tables.** Each milestone's first deliverable is its public
  signature table, reviewed before its implementation.
- **Projection.** Public facts are deliberate. Do not export an implementation
  constant, helper or representation only to satisfy a check.

### Tests

- **Every export.** `@test` unit tests cover the behavioral, negative and
  boundary cases of every export.
- **Algorithms and containers.**
  - Algorithms have differential or exhaustive tests against a reference.
  - Containers have model tests with recorded seeds.
  - Generic owners have cases with MustDrop elements as well as Copy ones.
- **Allocation.** Allocating paths have FailingAllocator and CountingAllocator
  rows.
- **Platforms.** Platform behavior has Platform-tagged native tests on both
  lanes.
- **Regressions.** Each repaired defect gets a failing-before regression.

### Additional review questions

- Is there a shorter correct form in the language baseline?
- Does each algorithm core use its named algorithm and the bulk primitives?
- Is every unsafe invariant stated, minimal and placed in a listed module?
- Would an engineer copying this code learn the right Buk?
