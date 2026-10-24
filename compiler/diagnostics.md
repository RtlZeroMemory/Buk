# Diagnostics

This document owns diagnostic data, error categories, stage ownership,
ordering, explanations, fix-its, and rendering boundaries.

Every source diagnostic contains stable ID, severity/category, stage owner,
primary span, concise message, related spans/notes, safe fix-its, structured
facts, exact unsupported reason, and explanation cause identity.

Report one diagnostic per independent root cause and suppress derivative
cascades without hiding unrelated errors. A changed inferred public guarantee
names its originating operation and API effect. Proven equivalent fixes are
distinct from intent-changing alternatives: Clone, unsafe, Shared, erasure,
relaxed ceilings and changed failure policy cannot be offered as equivalence
without proof. Repair identity and application are owned by
[services](services-tooling.md).

[Local inference](../language/inference.md) records equation provenance, expected
context, selected substitutions and defaults in canonical semantic facts. Missing
evidence, conflicting evidence, proven multiple solutions, unsupported dependency
and work-limit exhaustion are distinct; a bounded refusal is not proof of
ambiguity. Explain and repairs consume these facts. Removing an explicit local
type/generic/capture pin is an optional simplification that names the lost
constraint, not an automatic equivalent repair based only on today's result.

Generated diagnostics may have no physical primary file. Their origin DAG
selects a generated node plus expansion/derive site, quotation, splice,
generator, and reflected target; ordering uses these stable identities.

The compiler distinguishes source diagnostics, unsupported blockers,
cancellation, capacity/allocation, project/file/package/tool/link/platform
failure, and compiler invariant failure.

Malformed source never becomes an internal exception. An invariant failure
names the broken compiler invariant and does not masquerade as user error.

A diagnostic names source entities by their source names: a local, parameter,
function, interface or type as written. Internal identities (`function#101`,
`local #3`, `type#7`) never appear in a user diagnostic's message, notes or
related-span labels; an entity without a recorded source name is described in
words ("a function without a source name", "the borrowed place"). Each related
span carries a label that states its role, such as "'items' is borrowed here"
or "'first' is used later here"; the primary span is where the rule is broken.

### Member calls and fixed-array literals

The binder owns these codes; each names one distinct error.

| Code | Error |
| --- | --- |
| `SEM363` | A name private to its module, or declared by another module that this module must import (ModuleScope); a member of another module's type that is private; or a member another package's type does not export, receiver or static (the message names the member, its type and the package). On an imported type without cases the text is "package '<pkg>' exports no member '<M>' of '<T>'", which holds whether or not a private member of that name exists. On an imported type with cases, a static call whose name is no case reports SEM056 at the name with the note "or a member that package '<pkg>' does not export": private members are not contract, so the importer cannot tell a non-exported member from an unknown case (decision MR7) |
| `SEM390` | A member call on a concrete owner (including an application of a generic type, whose template's inherent members are its tier 1) without an accessible inherent member of that name has several accessible conformance members after sealed specialization keeps the most specific conformance per interface; the message lists each interface (with its arguments). For receiver members a note per candidate of an interface without arguments suggests the interface-qualified call; for receiverless members a note says no call form selects one |
| `SEM391` | A fixed-array literal has a different number of elements than the expected array type |
| `SEM392` | A fixed-array literal whose expected type is not a fixed array |
| `SEM393` | A fixed-array repeat whose expected type is not a fixed array |
| `SEM394` | An interface-qualified call whose receiver type has no conformance to the interface, at the receiver |
| `SEM395` | An interface-qualified call without a receiver: the member is receiverless, or no receiver argument is written or typed |
| `SEM396` | An interface-qualified call naming a member the interface does not declare |
| `SEM398` | A `break` or `continue` written in a `while` condition (inside a value block there) that would leave an enclosing loop; nested loops and closures in the condition keep their own exits (decision SE-W1) |

### Recursive types

The binder owns these codes ([recursive types](../language/types.md#recursive-types)).
Every report is ordered by the package source path of its file, then source
offset, like every other binder diagnostic.

| Code | Error | Location and multiplicity |
| --- | --- | --- |
| `SEM044` | An inline-only cycle: a type contains itself through fields, case payloads, tuples, opaque representations, or fixed-array and SmallList elements of any extent, zero included. The message names the inline member and suggests storing it through Box, List or OwnedArray | each member declaration of the inline-recursive component in the current package; applications and types that only reach the component get no report |
| `SEM150` | A storage-recursive component that carries a cleanup obligation root: "type 'Node' owns storage recursively and carries a cleanup obligation through field 'File' (Handle); recursive storage must be obligation-free". The root is a cleanup obligation (a `must_drop` callable member included), a Shared or Weak claim, an erased interface owner, or an obligation the walk cannot prove absent | each declaration whose own member introduces the root; each source syntax that requests an obligation-carrying concrete application or a type containing one (written or inferred, inherited by consequence applications, never the template's copied origin); in a function or conformance template with a MustDrop-permitted parameter, each collection payload syntax, owner construction site and suspension point that would reclaim such an application implicitly, the suspension form naming every held value |
| `SEM417` | A storage-recursive component without a finite value; the message names the members and suggests `Option[Box[...]]` or a collection | once per component, at its first member declaration |

Precedence: SEM044 suppresses SEM150 and SEM417 for the same component; SEM150
and SEM417 are independent. At a suspension point, SEM150 (amendment K42)
suppresses the cancellation exit's SEM170 for that suspension (decision
EI-CANCEL-MUSTDROP: a MustDrop owner live at a suspension and not registered),
because `use` cannot register recursive storage without an exact cleanup; the
binder's cancellation reports are emitted after the K42 check. A NoSuspend value
(a lock guard) held at a suspension is MIR's SEM349 there, never the binder's
SEM170. GR1's SEM080 suppresses SEM044 for a growing
application, because no inline cycle is materialized for it. The backend keeps
two fail-closed backstops that no admitted program reaches:
`LLVM003 inline recursive cleanup graph` (plan time) and
`LLVM003 obligation-carrying recursive cleanup graph` (at the reclaim cut).

### Callable environments

The binder owns these codes ([callables](../language/callables.md#the-obligation-permission-must_drop),
[CALLABLE-ENV-DROP-001](../roadmap/slices/CALLABLE-ENV-DROP-001.md)).

| Code | Error |
| --- | --- |
| `SEM418` | A closure environment with an obligation-class Take capture (classified by the captured type) converted to an unmarked callable type, at the first such capture: the capture-list entry, or an inferred capture's first consuming `take` in the body. The message names the capture, its type, the obligation path ("through field 'File' (Handle)", "through callable 'job' (...)") and the expected callable type; a related span marks the expected type's origin where the binder has one in the same file (a `let`/`use` annotation, a declared result, the callee's parameter for an argument, or the struct field for a field initializer; an imported callee or field has none, and an alias or type-parameter origin is not emitted because callable type identities are structural); the help suggests declaring the type `must_drop`, invoking the closure there, or keeping the value outside the closure. Variant: an obligation-class capture with no canonical cleanup the binding package can see ("which has no canonical cleanup, so no callable type can hold it") is rejected for every callable type, with the help to consume it first or pass it as an argument |
| `SEM419` | `must_drop` on a `func` or `func change` type, at the `must_drop` token: a repeatable callable cannot take ownership of its environment |

An existing `must_drop` value coerced to an unmarked callable type keeps the
site's mismatch code (`SEM019` for an argument or store, `SEM025` for an
assignment) with the note "a must_drop callable may carry cleanup obligations;
'<type>' admits only obligation-free environments"; an unmarked value at a
`must_drop` outer `change` slot gets the invariant-slot note. For a closure
literal, the order is SEM299, SEM227, the escaping-contract rejection, SEM418,
then SEM351, and only the first applies. Holders of `must_drop` callables use
the existing MustDrop codes (SEM166, SEM170, SEM149, SEM203, SEM174, SEM095,
SEM144, SEM306). The HIR closure verification (`HIR079`) rejects a closed thunk
typed as an unmarked callable with an obligation-class capture, an invariant
that source cannot reach.

`SEM321` is retired (CALLABLE-ENV-DROP-001, CE1). It rejected an
ownership-bearing closure bound by `let` unless the next statement invoked it,
and K37 A20 extended it to every store into an aggregate or storage owner. An
unmarked callable's environment is now obligation-free by its type and is
reclaimed as storage wherever its holder dies, so storing or dropping one is
admitted; an obligation-carrying environment needs a `must_drop` type (SEM418),
whose holders follow the MustDrop codes above. The code is not reused.

### MIR rejection classification

MIR admission rejects a body with a `MirRejection`. The producer classifies it by
the rule that fails; no consumer classifies a rejection by its message text. A
rule is user-caused when a program can break it; a user-caused rule is always a
user diagnostic (exit code 1), whether or not its producer has witness spans.

| Rule family | Producer | Classification | User diagnostic and anchor |
| --- | --- | --- | --- |
| Conflicting loan, access or invalidated backing, with a witness pair | Boundary borrow solver (`MirBorrow`) | User | `SEM202` at the conflicting activation; related spans label the borrow, the later use, the borrowed place (with its field path, or the expression of a statement temporary), the borrowed value and any backing; a structured child's Change reservation is reported as such, with its activation when located. Notes give the fact first and `help:` advice derived from what happens there; a change conflict names both repairs (use before the change, or borrow again after it), which observe different values, so it says `no automatic fix:` and offers none (BORROW-WITNESS-001) |
| Conflicting loan, access or invalidated backing that no witness accounts for | Boundary borrow solver | User | `SEM202` at the conflict's statement, otherwise the enclosing function; each such conflict is reported beside the witnessed ones of the function |
| A value held across a suspension without NoSuspend freedom, a retained backing or the required resume context | Boundary borrow solver; async frame planner (`MirAsync`) | User | `SEM349` at the statement that suspends; the value's declaration and its nearest later use (the one that keeps it live across the suspension) are labelled |
| Runtime-erased Selectable dispatch: a callable invocation whose `suspends` callable type stays Selectable after specialization (the whole-program refinement cannot fix one execution for its values: a value enters inside an aggregate from an import, an interface, a boundary parameter or a pointer, or its producers disagree), or a call of an imported function whose execution is Selectable; the language rejects it ([async execution](../language/async-execution.md)) | Async specialization (`MirAsync.prepareSpecialization`) | User | `SEM421` at the invocation or call; an invoked value's declaration is labelled |
| A crossing requirement without proof of the crossing fact | Boundary borrow solver | User | `SEM350` at the crossing statement |
| A borrowed value escaping into storage, a result or a failure without an authenticated relation, or a borrowed call result kept in storage that is not direct immutable storage | Boundary export and store checks (`MirBorrow`) | User | `SEM351` at the escaping statement or exit |
| A scratch region ending while a loan of its scratch backing is still held (a scope-end access of the scratch allocator's backing loan), or an exit from inside a scratch block while an owner outside it still holds storage allocated in the region | Boundary borrow solver (`MirBorrow`, a `ScopeEndAccess` conflict on a scratch backing loan); scratch exit check (`BorrowIssue`, `ScratchRegionExitHolder`, PR69 review A3) | User | `SEM329` at the region end or at the exit; the binder's lexical-region check reports the same code for direct escapes it sees first |
| An owner taken by a fallible call still live on its failure edge | Flow verifier (`MirFlowVerification`) | User | `SEM352` at the failing exit |
| A call's invalidation of a parameter that the enclosing contract does not cover: a stated contract that omits it (body-bearing contracts infer it, DG2), or a bodyless or imported declaration | Boundary event authentication (`BorrowExports`) | User, Unsupported category | `SEM353` at the call, suggesting `invalidated_by(...)` |
| A borrowed result of a computed argument has no caller-owned place to keep it alive | MIR boundary loan recovery or fixed-array span binding | User | `SEM354` at the call. When the witness is a statement temporary the message names its expression (the receiver whose result dies), and the fix `CAN023` binds it to a fresh local before the statement when the statement is a `let`/`var` whose initializer starts with that receiver; it is machine-applicable when the temporary's type runs no user cleanup, otherwise maybe-incorrect |
| An interface method whose stated result facts name invalid sources, backing or authority, or whose borrowed result path has no EL1 default reading (a writable path with two or more exclusive-capable sources, or nothing that could back it) | Interface declaration completion (`BodylessReading`) | User | `SEM355` at the method declaration; notes list each fixing annotation as a `hint:` (never applied) |
| An implementation method does not refine its interface method's borrowed-result facts or stated access summary; an interface default body's result relations exceed its method contract | Summary verification at SemanticGeneric (`MirSummaryScheduler.refinementViolations`, P6 of BA6) | User | `SEM356` at the method; a default body's access outside its own stated ceiling is `SEM201` at the access |
| A call through a callable value of unknown origin whose borrowed result path has no EL1 default reading | Callable call binding (`CallableContract.missingReading`) | User | `SEM357` at the call, or at a coercion of such a value to a callable type with stated facts; notes list each fixing annotation as a `hint:` over the callable's parameters by position |
| A return of a body with a stated result relation whose backing lies outside the stated sources | Boundary export check (`BorrowExports`, P6 of BA6) | User | `SEM358` at that return |
| A fail exit of a body with stated failure facts whose payload's backing lies outside the stated failure sources (decision FR1) | Boundary export check (`BorrowExports.verifyStatedFailureExit`) | User | `SEM358` at that `fail` (or `try`) |
| A fail exit of a body with a stated contract and an empty stated failure set (the owned-payload ceiling) whose payload borrows from or is backed by an input (decisions FR1, FAIL-EXIT1) | Boundary export check (`BorrowExports.verifyStatedFailureExit`) | User | `SEM358` at that `fail` (or `try`), naming the owned-payload ceiling (the function states no failure relation) and advising `borrows(failure, <source>), backed_by(failure, <source>)`; a payload of the function's own frame or temporaries stays `SEM351` |
| Fully resolved shared and exclusive result origins occupy one public path and cannot reduce to an admitted summary (a shared source above an exclusive one whose ancestor is not authorised for an exclusive borrow; a defensive guard no source program reaches since B0-above, BP-R167/BP-R186: no corpus example) | Result normalization (`InferredBorrowOrigin`) and boundary export admission (`BorrowExports`) | User, Unsupported category | `SEM410` at the producer's return; expose separate public paths, return ownership or use an authenticated unsafe/trusted boundary. Unresolved or absent summaries and malformed descriptors stay internal errors. |
| A function or closure coerced to a callable type whose (completed) relations or accesses it does not refine | Summary verification at SemanticGeneric (`MirSummaryScheduler.refinementViolations`, P6 of BA6) | User | `SEM359` at the coercion, or at the closure it creates |
| A raw view or span reconstruction (`View.FromRaw`, `MutView.FromRaw`, `Span.FromRaw`, `MutableSpan.FromRaw`) whose derived pointer facts and unsafe assertions do not prove provenance, live backing, initialization, alignment, change access or extent (RAW-RECONSTRUCTION-DIAG-001) | Raw provenance verifier (`Provenance`) | User | `SEM397` at the reconstruction, naming the first missing proof |
| A body access outside the body's stated access summary (`[access ...]`) | Summary verification at SemanticGeneric (`MirSummaryScheduler.refinementViolations`, P6 of BA6) | User | `SEM201` at the first such access |
| A relation presentation naming a source that cannot lend (a `take` parameter, a Copy scalar by value), a multi-owner `.RetainedBy`, or split exclusive facts on one place | Signature binding | User | `SEM201` at the declaration |
| Conflicting call authority: two facts of one call's arguments (lent places, borrows the arguments create or already carry, passes nested in them) over overlapping places conflict under the one argument rule (`ArgumentAuthority`, BORROW-OWNERS-002) | Boundary call checks (`BorrowArguments`); MIR033 and HIR027 (imported capsule HIR only) check the same rule as invariants | User | `SEM125` at the call |
| A write token lent by Look (to a callee or a closure capture) that the function reaches through a Look parameter that is not itself a token (a shared downgrade, OD2b); only a generic instance reaches MIR with one, since the binder rejects it in concrete code | Boundary call checks (`BorrowAccesses`) | User | `SEM202` at the call or closure, in the generic body |
| Structural relation errors, work-limit cutoffs, unrecognized imported places, relation-inference failure and every other verifier, transform and authority check | All MIR owners | Invariant | none: internal compiler error |

#### MIR061 and MIR062 recovery problems (DIAG-003 items 14 and 15)

Every `RecoveryProblem.set` site of the borrow recovery (`BorrowAccesses`, `BorrowArguments`,
`BorrowExports`, `BorrowForwarding`, `BorrowIssue`, `BorrowRecovery`, `BorrowSolve`, `MirBorrow`)
is classified here. A user-caused site records a rule (`RecoveryProblem.setRule`) and is a user
diagnostic above; the sites below record only a problem text and stay compiler invariants, each
for the reason given. A valid program that reaches one is a compiler bug (a census internal-error
row), never a user error.

| Problem text (MIR061 unless noted) | Classification and reason |
| --- | --- |
| `... exceeds the bounded work limit` (borrow origin, stable backing, stable backing cycle, stable owner paths, indexed reservation, pointer payload, local escape, scratch exit, contract inference, callback origin) | Invariant: a capacity cutoff, not a property of the program; a located capacity failure is BORROW-CORE-001 T2.6's |
| `SplitAtMut affine range exceeds the bounded proof domain`, `GetDisjointMut result exceeds the bounded proof domain` | Invariant: proof-domain capacity, as above |
| `invalid MutableSpan.SplitAtMut source`, `invalid MutableSpan.GetDisjointMut source`, `invalid MutableSpan partition source`, `partition Next source is not a mutable local`, `partition result alias does not reach its partition`, `GetDisjointMut result carrier is not retained` | Invariant: lowering produces these operations only on a mutable local; a source that is not one is rejected by the binder first (SEM202/SEM207 on the receiver) |
| `invalid compiler-known view source`, `an argument window reserves a value that names no place`, `cyclic argument sequencing temporary`, `initializer result requires immediate immutable storage` | Invariant: shapes of lowering's own temporaries |
| `scratch backing source is not resolved at this result`, `pointer payload backing is not resolved at this read`, `repeated allocation cannot establish stable backing identity` | Invariant: recovery could not resolve a backing the lowering created |
| `boundary relation requires dedicated import`, `invalid imported boundary place` | Invariant: an imported contract the importer did not authenticate; a source-free consumer must get the with-source diagnostic (DIAG-003 item 13) |
| `forwarded relation cannot weaken its source loan`, `borrowed argument forwarding is not yet admitted` | Invariant: an inference limitation; a valid program that reaches it (the loop-carried `SplitAtMut` over a `List` span, census row `internal/splitatmut-list-cursor-forwarded-weaken`, TOTAL-MIR TM-35) is an internal-error repair, not a diagnostic |
| `declared Disjoint is not produced by distinct exclusive loans`, `Disjoint targets must name authenticated exclusive results` | Invariant: a stated `disjoint(...)` is checked at the declaration (SEM201, `ContradictoryBoundaryDisjoint`); the body check authenticates it |
| MIR062 `relation contract of function#... was not produced`, `invalid inferred relation summary ...: inference failed`, `overlapping exclusive results lack Disjoint` | Invariant: summary production; a stated contract a body breaks is SEM358 (`statedWitness`) instead |
| MIR062 `invalid inferred relation summary ...: inferred=...; declared=...` | Invariant for a Verified or materialized contract; a stated contract's violation is SEM358 |

When one function's check records both a user-caused rule and an invariant
problem, in either order, the user-caused rule is reported: the invariant is
often its consequence (relation inference fails on the escaping result), and an
independent invariant still fails the build as an internal compiler error once
the program is fixed. A solver witness is recorded only when no earlier problem
exists. Witnesses are located against the SemanticGeneric
body, whose application table maps every instantiated function and local back to
its source, so a violation inside a generic instance is reported in the generic's
source. A diagnostic without witness spans names its function and notes that the
precise spans are not yet reported. An invariant is reported as an internal
compiler error: the CLI prints the verifier's text and a note that the failure is
a compiler bug to report, and exits with code 5.

Witness positions and report grouping (BORROW-WITNESS-001 DIAG):

- A witness is located at the nearest source point at or before it in its block.
  `MirLowering` records, for each block, the statement it was created for; a block's
  instructions before its first source point (a pattern binding's store, a branch on a
  condition, an arm's planned cleanup or end reclaim) are located at that statement,
  so they no longer fall back to the function's head (PLANNED-SITE-ORIGIN-001,
  DIAG-INLINE-ORIGIN-001 item 4). Only the function's entry block, created before any
  statement, keeps the head fallback. No MIR local, instruction or terminator is added.
- One borrow of a named place is one SEM202 (DIAG-003 item 23, audit H-22): the later
  conflicts with the same live borrow (same source place and issue point) become notes
  "the same borrow also conflicts here" of the earliest located one. A loan without a
  named source or issue keeps one report per conflict point and borrowed place.
- A borrow that carries the place's own name (a closure capture, a structured child's
  reservation) is named by the call that took it: "'value' is changed here while the
  borrow taken by the call to 'Spawn' is still live" (DIAG-003 item 16).
- Constant-substitution problems (SEM322-SEM325, SEM327) raised while a generic
  application is instantiated are located at the application's use site (DIAG-003
  item 25).

MIR selection is canonical (decision DS1, `MirDiagnosticOrder`). MIR verification
rejects a program with one function's violation: of the failing functions (source
violations before invariants) it reports the first in canonical source order, the
start of the declaration in the package source space (members are placed in ordinal
relative-path order, so this is file path, then offset; a generic application takes
its template's position), then the function's stable key. Within one function, an
analysis that holds several candidate problems (the solver's errors and witnesses,
the recovery's rules, the shared-write scan, the irreducible-return witness, the
flow post-passes) takes the least in point order: the block's source position (its
first instruction with a source range, else the function's start), the instruction
index, the rule (conflicts at the point, write authority, borrow, argument and
access, precede crossings, escapes and relation or contract problems), then the
block; the solver's errors
at one point follow their explicit key (the error kind, then the function-local loan
numbers). The flow fixpoint, the cleanup drain and the MIR055 edge check stop at their first problem in worklist order, which is a function of
the function's own MIR alone. Instantiation-limit reports (SEM080, SEM385) follow
canonical request order: requesting bodies in declaration-phase order (bare-`fails`
inference rounds, free functions, type members, interface defaults, conformances;
closures inside their body), then syntax order within a body, breadth first, one
report per growth cycle. Dense IDs, list order and scheduling never select a
diagnostic. Functions with one source origin (generic instances and closures of
one declaration) are ordered by their canonical FunctionKeys stable key. SEM150
applications with equal displayed text still keep type order.

Lexer, parser, project, semantics, HIR, MIR, borrowing, projection, ABI/layout,
and backend own their diagnostics. Later stages may attach context but cannot
reinterpret error as success. Unsupported input fails closed.

The compiler numeric-policy service reports `STD001` at each original integer
literal token outside a named constant's value expression, except a token whose
value is 0, 1 or 2 in any spelling (decimal, hex, binary, with separators), which
is exempt everywhere by decision D5; `-1` is unary minus on an exempt token. Its
stage is `numeric-policy` and its category is Semantic. Beyond that value
exemption, type annotations, attributes, patterns, tuple selectors and array
dimensions receive no independent exemption. The canonical parser supplies
initializer ranges; comments and ordinary string text contain no numeric tokens.
A range alone proves no compliance: syntax errors, unsupported spellings and
ordinary constant/type/ownership failures retain their owning diagnostics and
prevent strict acceptance. Meaningful naming remains a source review obligation;
this diagnostic does not infer a constant's intended role.

Meta diagnostics distinguish stage instability, undeclared authority, hygiene,
category/type mismatch, view/executable schema, imported artifact, cycles,
budgets, output conflicts, stale receipts, and generated coherence. Derive
diagnostics name the exact option, field, variant, or competing producer.
Typed metadata diagnostics name invalid definition shape, target, duplicate
nonrepeatable attachment, unknown/missing/duplicate argument, wrong type/default,
unstable payload field path, inaccessible projected definition, or malformed
imported value.

Conformance diagnostics require an explicit nominal relationship and, for omitted functions,
name missing/inaccessible/ambiguous inherent candidates or the exact normalized
receiver, generic, label, disposition, type, result/failure, execution, effect,
allocation, backing, safety, or crossing mismatch. They never offer accidental
structural conformance or a generated wrapper.
Interface-value diagnostics distinguish a named static generic parameter, an
`opaque Interface` static return, and an `erased Interface` runtime value.
Deleted bare-interface parameter/return sugar is rejected with the applicable
final form. Diagnostics also reject `erased` on non-interface values, hidden
boxing/materialization, and attempts to expose or reselect an opaque return's
concrete implementer.

Callable diagnostics render `func`, `func change`, and `func take` invocation
kinds separately from the outer Look/Change/Take of the callable and from each
parameter disposition. They reject the obsolete invocation-kind prefix shapes
and diagnose insufficient target type for erased callable conversion without
overload ranking.

Execution diagnostics use semantic Direct, Selectable, and Suspending facts. A
possibly suspending call points to the required explicit `await`; a liveness
failure points to the exact suspension site and value that cannot cross it.
Diagnostics never suggest an execution keyword, generic, interface constraint,
or `requires` clause.

Using diagnostics distinguish a missing directly satisfying lexical candidate,
multiple visible candidates, and an ownership-disposition-unavailable candidate;
unavailable candidates are excluded before ambiguity counting. They suggest an
ordinary labeled explicit argument. There is no cycle
diagnostic because no recursive search exists.

Parser diagnostics own malformed neutral postfix brackets and bounded recovery.
After binding, diagnostics distinguish invalid generic application, invalid
index expression, generic arity/kind mismatch, and genuinely ambiguous bracket
application. Standalone `guard` is rejected; guidance uses if/match/fail and
ordinary CFG refinement.

Native-array diagnostics distinguish syntax/type/literal/layout/ownership
failures rather than routing them through generic-application errors. They name
non-const or non-`usize` N, const-evaluation failure, unrepresentable total
layout, element-count mismatch, empty `[]` without an expected `[T; 0]`,
non-Copy `[value; N]`, compile-time-known or runtime checked out-of-range
indexing, illegal direct Take that would leave an array hole, unresolved
MustDrop partial initialization/replacement disposition, and an attempted move
of inline array/SmallList backing while a View/Span remains live. The stale
`Array[T,N]` spelling is rejected with the canonical `[T; N]` form; no
compatibility alias is suggested. SmallList full-capacity diagnostics name the
rejected owner and `CapacityError`, never suggest heap/System fallback.
OwnedArray diagnostics distinguish fixed runtime length from List growth and do
not suggest Add/Reserve/Grow as alternate spellings.

Visibility diagnostics reject field/case modifiers because visibility is
inherited, and point representation-hiding intent to `opaque` rather than
silently treating public fields as private.

Unsafe/FFI diagnostics cover missing/vague reasons, unauthorized Raw extern
declaration/import/call (including attempted unsafe-block bypass), unsafe indirect calls,
trusted leakage, nullable assumptions, Out/Uninit state, packed alignment,
missing/conflicting treaty evidence, impossible cleanup, retained-backing
invalidation, callback escape/thread/containment, error-capture ordering,
detach/double ownership, unsupported C shapes/classifiers, CAbiSafe field paths,
unknown foreign allocation under a noalloc ceiling, unknown logical dependency,
missing/ambiguous target realization, invalid archive group/whole-archive use,
runtime payload collision, ambient-search attempt, and export/link conflicts.
They name symbol, module/grant, wrapper, fact/evidence, unsafe
category, ABI decision, and the shortest typed witness. C-array diagnostics keep
Buk `[T; N]` value layout distinct from Clang-adjusted array parameters/pointer
decay and reject assuming default Buk fixed-array layout is a C ABI contract.

Ownership diagnostics reject every fallible Take whose failure edge does not
prove exactly one Returned, Transferred, Discharged, Committed, or Reclaimed disposition.
They identify the owner, operation, edge, and surviving owner/failure field or
Discharge plan. Storage diagnostics distinguish compiler-owned automatic
StorageReclaim from MustDrop semantic cleanup and explicit graceful
finalization; they never suggest `use` merely to reclaim memory.

Boundary-relation diagnostics render finite source places, backing,
invalidators, retention, generations, NoSuspend, and crossing requirements.
Bodyless/interface/foreign contracts missing necessary relations diagnose the
missing place relation. Irreducible exported provenance suggests returning
ownership, redesigning the API, or an audited unsafe/trusted boundary. Lending
Iterator diagnostics carry ItemRelation through adapters; unsafe lazy FlatMap
reports that it would retain an iterator borrowing movable adapter state and
suggests stable storage or an explicit loop.

Lending diagnostics name the source place, yielded item, authenticated backing,
invalidator, last use, and conflicting `Next`/Change, including the applicable
generation, reset, or rewind event. They distinguish Change reservation from
successful activation. Forged/opaque ItemRelation forwarding, `.Borrowed`, safe
View fabrication, integer/address fabrication, and taking the underlying value
through View/MutView fail closed with the source and expected authority named.

Panic diagnostics distinguish typed failure, compiler-owned cross-frame Panic,
containment, and fatal Trap. C exports/callbacks without authenticated Panic
mapping or fatal-domain policy reject; diagnostics never describe Panic as a
user exception or allow it to unwind across C.

Text diagnostics cover invalid UTF-8, Rune literal, byte boundary, forbidden
text indexing/Length, builder invalidation/use-after-Build, Grapheme escape,
path/native leakage, embedded NUL, and ambient/comparison-policy misuse.
Formatting names placeholder/specifier/type/width/precision/formatter, sink
failure, hidden materialization, capture escape, and obligation-bearing erased
captures without canonical cleanup. An inferred shared-capture escape names the
first carrier edge (return, durable store, spawn, erasure, or FFI retention)
that exceeded the proven scope; bounded lazy adapter storage is accepted. SIMD names invalid lane/
shuffle/index, partial extent, stale proof, alias/alignment/overflow blocker,
unsupported ISA/target, missing feature guard, and fallback/variant mismatch.

Ordering is deterministic by package, file, range, stage, and ID. Cancelled or
stale snapshot results are not published as current diagnostics.

Explanation records show origin facts, selected declaration/conversion,
ownership/backing/loan/invalidation chain, allocation/storage, execution,
optimization proof/blocker, and public .bki contract. Explain tools render
these facts rather than reanalyze. Array explanations show canonical element/N
identity, inline versus separate backing, current checked-bound proof/blocker,
and whether a live view blocks owner relocation.

Imported-interface diagnostics distinguish bounded decode failure, semantic or
relation/ownership verification failure, authentication/trust failure, hash or
companion mismatch, wrong target, and incompatible compiler cohort. They do not
accept a well-formed artifact as authority for safety facts. Imported native
array facts reject noncanonical N, forged inline-backing/relocation truth, and
impossible target layout.

A fix-it is offered only when safe in the exact snapshot. It cannot invent
conversion bodies, weaken safety, add broad imports, hide allocation, or
suppress diagnostics. A stage that proves a repair attaches it to its diagnostic
(`Diagnostic.Fixes`) with a computed applicability (machine-applicable or
maybe-incorrect); fixes are never derived from rendered text. The CLI JSON writes
each diagnostic's `severity` and `fixes`, and the service report's diagnostics carry
the same facts, related spans with their labels included (BORROW-WITNESS-001 T3.5).
Diagnostics are ordered by file, start, stage, id and then message. Two diagnostics
equal in all of these (they differ only in related spans or notes) keep their
producer's order, which is deterministic (one solver, decision DS1).

Tests cover typed structure, related ranges, rendering, CLI/LSP parity,
malformed input, and explanation chains. Adversarial cases cover silently lost
fallible owners, StorageReclaim/MustDrop confusion, malformed finite relations,
lending/FlatMap, fixed-array partial-init/inline-relocation/resource-disposition
failures, cross-frame Panic cleanup and C containment, hostile `.bki`
counts/hashes/forged safety, snapshot-ID rehydration, lazy companion loading,
and callable-kind ambiguity.

Temporal diagnostics cover unresolved LocalDateTime (suggest AtOffset/Map),
invalid fields/offset, unsupported leap second, overflow, Period ordering or
missing adjustment, unknown/ambiguous/skipped zone, TZDB identity/replay,
mixed monotonic domain, escaping generative clock domain, wall-clock deadline,
ambient provider, and inconsistent
zoned persistence. Concurrency diagnostics show the shortest capture/backing/
crossing witness, mismatched scope E, missing per-child T discharge, forgotten
Join/detach attempt, child invalidation, guard
escape/await/reentrancy, blocking in runtime context, poison repair, definite
versus potential lock cycle, pending ownership, invalid atomic order/strength/
target, volatile confusion, data-race access pair, and parallel safety versus
profitability blocker.
