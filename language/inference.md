# Expression-local type inference

**Status:** CORE-INFERENCE-001 A/B is implemented by S02 and delayed integer
defaulting is implemented by S05. Their [S02](../roadmap/history/s02-inference-acceptance.md)
and [S05](../roadmap/history/s05-inference-numeric-acceptance.md) acceptance inventories
record the concrete surface and execution evidence.

This document owns the extent and scheduling of local type evidence. Generic
identity, ownership, failure, execution, numeric operations, array representation
and projection retain their existing topic owners.

> State a semantic choice once; infer its uniquely determined local consequences.

Inference may connect independently available facts across an expression. It
must not choose a collection family, nominal implementation, error domain,
allocator, erasure representation, capture snapshot or stronger authority merely
to admit shorter code. Constraints validate a substitution; they do not search
for a concrete type. Explicit annotations and applications may deliberately pin
a contract even when inference currently agrees.

## Region and evidence

A region is one expression with its existing expected context: for example a
binding initializer, assignment RHS, return operand or argument inside a selected
outer call. Structural subexpressions can share type equations through known
parameter, field, tuple-component, array-element and result positions. Parentheses
and transparent aliases do not cut off that context. A nested initializer that
introduces a named local must itself finish typing; later statements cannot
retroactively solve that local's type.

Named function declarations retain explicit parameter types and the existing
meaning of an omitted return annotation: Unit. Called function bodies are not
searched for application inference. The body of a fresh contextual callback is
part of its expression and may supply result evidence under the rules below.

Ordinary name/receiver resolution first selects the declaration or nominal owner
and maps arguments to parameters. Evidence then consists of that owner's shape,
receiver and argument types, explicit type/const arguments, expected result,
already-resolved associated projections, and ready fresh callback results.
Direct matching may recover T and N from a known `[T; N]` shape, or a constructor
and arguments from an already admitted nominal HKT application. Normalized aliases
that erase information do not recover it from spelling history. No algebraic
inversion of lengths, type-function inversion or associated-family search.

All variables required for the expression's concrete contract must resolve at
the region boundary. Missing evidence, conflicting anchors and an unsupported
inference dependency are distinct outcomes. No universal `_` hole
is added: existing `_` constructor-hole semantics are unchanged.

## Whole-call evidence and source order

Independently available evidence from **any** argument of a resolved call may
type another argument, including one that appears earlier in source. Named
argument order does not determine the type solution. It still determines the
existing runtime evaluation and ownership-event order.

```buk
struct Cell { Value: i32; }
func Use[T](value: T, func action(item: T): i32): i32 {
    return action(value);
}

// Both have T = Cell under the final rule.
Use(value: Cell { Value: 42 }, action: |item| item.Value);
Use(action: |item| item.Value, value: Cell { Value: 42 });
```

Reading a selected MakeCell function's declared result is type evidence, not
execution of MakeCell. Type discovery cannot construct a capture environment,
retire an owner, advance a borrow generation, discharge a resource, evaluate an
argument twice or make a later runtime value available earlier. All supplied
arguments are validated even when earlier evidence suffices; later contradictions
must not be ignored. Existing explicit generic arguments constrain this same
solution and never authorize coercion.

The source-order validation must still reject a first closure construction that
takes an owner followed by another argument that borrows that retired owner.
Failure or Panic while evaluating an earlier argument still prevents evaluation
of later arguments and follows the existing partial-construction cleanup law.

LA1 applies equally through structural positions and selected results:

```buk
func Pick[T](values: Span[T], seed: T): T requires T: Copy { return seed; }
func PickFixed[T](values: [T; 3], seed: T): T requires T: Copy { return seed; }
func Wrap[T](value: Option[T], fallback: T): T requires T: Copy { return fallback; }
func Find(): Option[u64] { return .Some(42); }

let data: [i64; 3] = [1, 2, 3];
let selected = Pick(data.AsSpan(), 40);              // i64
let reversed = Pick(seed: 40, values: data.AsSpan()); // i64
let fixed = PickFixed(data, 40);                    // i64
let nominal = Wrap(fallback: 0, value: Find());      // u64
let indexed = Same(data[0], 40);                    // i64
```

The same structural matcher descends nested nominal applications: matching
`Boxed[Option[T]]` with `Boxed[Option[u64]]`, or `Boxed[[T; 3]]` with
`Boxed[[i64; 3]]`, fixes T before a sibling literal defaults. Known fixed-array
element reads supply the same independent evidence. Reading these shapes does
not evaluate indexes.
Selected member chains share their receiver evidence within discovery.
The anchor also makes `Fold(data.AsSpan(), 0, |acc, item| acc + item)` ready with i64
callback inputs, including when the named callback precedes the span argument.
With `bytes: [u8; 4]`, `Pick(bytes.AsSpan(), 300)` reports SEM006 at `300`.
A separately typed `seed: i32` remains an exact SEM019 argument conflict beside
an i64 span; its value is never retyped. Two independently typed incompatible
arguments remain conflicts. Only `Same(1, 2)` without an anchor defaults to i32.

Independently typed elements inside inline list/repeat arrays also anchor siblings:

```buk
let big: i64 = 1;
let list = PickFixed([2, big, 3], 40); // i64
let repeat = PickFixed([big; 3], 40); // i64
```

Discovery retains independently fixed children within one inference region and
contextualizes unresolved children under their common element contract. Repeat
extents use the same normalized constant owner and cumulative body budget as
ordinary repeats. Runtime bindings shadow constants even when their types match.
Earlier lexical constants inside fresh callbacks retain their normalized values;
inner constant declarations shadow outer constants through the same scope owner.
The ordinary binder evaluates each list element once in source order and the
repeat operand once, including at extent zero, and checks extent, Copy, backing
and cleanup rules. Discovery never evaluates runtime values.

A bind-only element may still supply no independent discovery evidence. If
actual integer defaults then conflict with a later fixed result, related spans
identify the literals that defaulted to i32. Existing typed i32 values never
invent default origins. The simultaneous default law is unchanged.

## Ready callbacks and output evidence

A fresh callback can be typed when the selected slot provides its callable
shape and uniquely known input types/parameter authority. Result type variables
may remain open. The body's normal expression result or own explicit return
operands may then determine them. This extends existing contextual callback
result machinery; it is not standalone lambda inference.

```buk
func Transform[T, R](input: T, func transform(item: T): R): R {
    return transform(input);
}

// Once input fixes T, its member result can fix R.
let score = Transform(user, |item| item.Score);
```

Use one bounded monotone worklist: solve known equations, type newly ready
callbacks, add their result equations and continue. A first callback's result
may type a second callback's input, regardless of named-argument order. No
backtracking among candidate nominal types or speculative callable policies.
Nested callback returns belong to the nested callback. Existing block fallthrough,
return compatibility and Never rules remain: a nonreturning path contributes no
arbitrary concrete result; incompatible normal results do not synthesize a union.
An unanchored `.None` or two mutually unknown callback inputs may remain unsolved.

Type evidence does not synthesize invocation, escape, failure or execution
policy. Preserve the principal closure authority freeze and the existing local
native callback-error rule. An enclosing `fails`/catch cannot select a new callback
error domain or widen an infallible callback. Distinct native errors require the
existing explicit policy; no union search. Direct/Suspending mismatch remains
an error. No automatic Take/Copy/Clone/Retain/Shared, allocation or task wrapper.

The type owner may stage immutable equations and callback summaries before
source-order value validation. It must reuse existing binding/ownership owners,
not add a parallel binder or ownership solver. Speculative type discovery must
not allocate divergent semantic identities or leak provisional state on failure.
Before HIR, every callback and selected call has one fully normalized contract.

## Expected structure and anchored matches

A known surrounding type reaches record fields, tuple components, returns,
selected nested calls and every value-producing match arm. It adds no control
family and no implicit tail-return blocks. Value-producing `if` branches receive
the same expected type through the
[conditional-expression rules](control-patterns.md#conditional-expressions-and-value-blocks).

Without an outer expected match result, independently typed arms supply the
result anchor. A typed local, parameter, field, selected call result or other
fixed type is an anchor, and so is a fully qualified case with solved
arguments; an unqualified case name and a bare integer literal are not. Match
arms join exactly as array elements do: every integer-literal arm stays
unresolved until the anchor is known and then adopts it, so
`match mode { .A => 0, .B => count }` with `count: usize` is `usize` in either
arm order, and `.A => 256` against a `u8` arm is a `u8` literal range
diagnostic. A nominal arm solved through the default batch (`Option.Some(42)`)
anchors its contextual siblings. A `catch` expression has its handled
expression's success type, so as an arm or an array element it anchors its
siblings before any default, and its own literal arms join that type. An arm
whose type is known only once it is bound anchors the literal arms before they
default. Only when no arm supplies an anchor do the literal arms default to i32
together. A `panic`, `fail` or `trap` arm supplies no anchor, and neither does
a call whose result type is `Never`; such a call is not yet accepted as a value
of another type. The same match has the same type as a generic call argument or
an array element. Two anchors that do not agree after
ordinary normalization are one exact type conflict, reported at the arm that
contradicts the first anchor; there is no widening or common-type search.
Never arms do not select an arbitrary result. Once an anchor exists,
contextual arms are checked against it. `catch` handler arms join the same way
with the handled expression's success value.

```buk
let selected = match enabled {
    false => .None,
    true => Option[i32].Some(score),
};
```

Two unqualified cases do not authorize global case-name search. A conflicting
nominal arm remains an error; no common-base, anonymous-sum or conversion search.
Type discovery across arms does not merge branch-local names, refinements, loans
or resource states. Only the selected arm executes.

## Already-selected nominal construction

Omitted generic arguments on a named product, sum-case owner or inherent factory
may be solved from the known nominal declaration, explicit arguments, field or
payload types and expected result. The existing parser/member owners classify
these forms; no universal ownerless `.Create(...)` syntax is introduced.

```buk
struct Pair[A, B] { First: A; Second: B; }

let pair = Pair { First: user.Id, Second: user.Active };
let present = Option.Some(user.Id);
var ids: List[u64] = List.Create(capacity: InitialCapacity, in: storage);
```

The selected name still chooses Pair, Option or List. An unconstrained List.Create
does not infer its element type from the allocator/capacity or a later Add.
Result.Ok(payload) cannot invent the missing error type, including Never. Use
an explicit `Result[User, ReadError]` context. No omitted owner argument may
change overload/conformance selection or authorize moving a borrowed field.
Explicit `take` remains required at real transfer sites.

## Delayed integer defaulting — separate semantic amendment

This is the implemented change from first-element/default-as-encountered inference,
built on the shared structural inference work. Integer defaults remain
**i32**; the change is when genuinely unconstrained literals become i32.
Floating literal behavior is outside this amendment.

FLOAT-001 uses the same delayed-default region for decimal floating literals.
An exact f32 or f64 expected type, typed operand or selected generic argument
anchors a floating literal before defaulting. Unconstrained floating literals
default to f64; integer literals still default to i32. The selected width parses
the decimal spelling directly, so an f32 literal is not rounded through f64.
Already typed integer and floating values do not widen or convert implicitly.

Within one region, retain unresolved integer-literal variables through the
existing arithmetic/operand type equations. This includes parentheses, unary
negation and literal-only arithmetic where the operator's own typing permits
it. Gather available exact expected/concrete anchors before defaulting. An
existing typed local, parameter, named const, selected function result, explicit
numeric type or nominal wrapper is already fixed; its value never becomes an
untyped literal merely because the compiler knows the number.

An expected `[T; N]` still types every element. Without it, all concrete element
anchors must name the same T; unresolved literals may adopt that T. There is no
numeric widening or best-common-type search. The literal count still supplies N.
Empty arrays still require enough expected context to determine T and zero N.

| With `byte: u8` | Required final result |
| --- | --- |
| `[0, byte]` or `[byte, 0]` | `[u8; 2]` |
| `[256, byte]` | u8 literal range diagnostic |
| `[typedI32, byte]` | exact type conflict, even if typedI32 holds zero |
| `[1, 2, 3]` | `[i32; 3]` without stronger context |
| `match m { .A => 0, .B => byte }` | `u8`, in either arm order |
| `[250 + 10, byte]` | `+` is checked at u8; its existing overflow behavior applies |
| `[(250 + 10) - 10, byte]` | the first u8 addition still overflows; fitting final arithmetic cannot rescue it |

This is target typing, not i32 computation followed by conversion. Ordinary
runtime checked arithmetic retains Panic on overflow; a const-required
evaluation reports the existing compile-time overflow diagnostic. This amendment
does not require every ordinary constant-looking arithmetic expression to become
a source rejection. Optimization preserves the same observable outcome and
cleanup as the explicitly target-typed reference program.

Run non-default evidence propagation to a fixed point, then commit **all**
remaining unanchored integer-literal equivalence classes to i32 in one simultaneous
batch after canonical equality merging. Do not default a convenient callback
input first and postpone another eligible class to obtain a preferred answer.
Resume the worklist: defaults may make a callback ready, and new literal classes
discovered in its body participate in the next fixed point and default batch.
Committed defaults never reopen; fixed types never enter a default batch.

For a selected `Pick[T, R](seed: T, func map(item: T): R, fallback: R): R`, with
`byte: u8`, `Pick(0, |item| byte, 0)` defaults both T and R to i32, then diagnoses
the callback's u8 result conflict. A previously typed i32 seed, or a u8 expected
call result, allows the relevant evidence to propagate before the batch and
admits the call. For `Same[T](seed: T, func map(item: T): T): T`, `Same(0, |item| item)`
still succeeds with T = i32. This bounded rule needs no dependency-ranking or
cycle-solving algorithm merely to select defaults.

Defaults are not retried at wider widths to rescue a later conflict. Cycles
outside these readiness rules remain an
unsupported/insufficient-evidence form, even if an unrestricted solver might find
a mathematical solution. Source order and candidate enumeration cannot choose
different numeric types. Constant evaluation starts from the resolved typed
expression and uses the same Meta owner and checked intermediate widths.

Std numeric policy is unchanged: literal values belong in meaningful named const
initializers. A named const's declared/inferred type is a declaration boundary;
use-site inference cannot retype it. No digit catalog, literal exemption or
anonymous runtime helper is authorized by this amendment.

## Diagnostics, bounded work and preserved intent

One inference owner records parameter/field/result equations, source provenance,
chosen defaults and the selected normalized result. Explain and editor services
consume those facts. Distinguish missing evidence, conflicting evidence,
unsupported form, proven multiple admissible solutions, and work-limit exhaustion.
Do not claim mathematical ambiguity merely because the bounded rules cannot
solve a form. Cancellation/capacity remain typed compiler outcomes.

Charge region nodes, equations, callback activations and nested work to the
existing request/query limits; nesting must not reset an unlimited per-call
budget. Observe cancellation. Cache successful results and deterministic semantic
failures with their snapshot/type-context identity; cancellation and exhausted
request capacity are not reusable no-solution facts. A fresh uncancelled request
with sufficient budget may succeed on the same source. No partial successful HIR,
projection or stale editor explanation after failure or cancellation.

An annotation can communicate an intentional local API boundary. Source standards
prefer inference over mechanical transcription, not over a meaningful assertion.
Removing a type annotation, explicit generic application or capture list must be
an offered simplification with its lost constraint/pinning described; present
normalized equality alone does not authorize an automatic equivalent repair.

## Exclusions

No broad later-statement inference, untyped/typed standalone callable-contract
inference, general associated-item inference, universal inference `_`, named
function signature inference, global structural field/case search, type/const
inversion or automatic failure-domain/representation/storage selection is added.
The existing sealed Iterator inference exception remains sealed. Iterator
Error-target experimentation and owned/advanced erasure keep their actual
consumer/admission gates; examples cannot manufacture those implementations.
