# Buk Control Flow and Patterns

This document owns statement control, exhaustive dispatch, refutable tests,
match-arm conditions, pattern binding, and control-flow joins.

Use match for exhaustive partitioning, is for one refutable pattern, and if for
a Boolean condition. Buk has no standalone guard statement.

## Conditional expressions and value blocks

Ratified change ([decision D3](../development/decision-log.md#language-decisions)):
the compiler implements these rules through ordinary match joins and lexical
cleanup. The capability ledger records the executed scope and publication evidence.

```buk
let label = if equal { "equal" } else { "different" };
let limit = if small { 16 } else if medium { 64 } else { 256 };
let more = match candidate
{
    .None => false,
    .Some(item) =>
    {
        items.AddReserved(take item);
        true
    },
};
_ = output.Write("done");
```

The rules:

1. Value-position `if` requires `else`. A value branch of `if`, and a block
   used as a `match` arm body in value position, may contain statements
   followed by one final tail expression without a terminating semicolon. That
   expression is the branch value.
2. `else if` recursively extends the conditional. Conditions and branch values
   otherwise use ordinary expressions.
3. Evaluate the condition once and only the selected branch. Use existing match
   joins for type, Never, ownership, loans, failure, effects and execution;
   expected-type `.Case` uses the same rules.
4. Introduce no new value/failure conversion, anonymous failure union,
   common-base search or ownership mechanism. Existing single-direct-From
   typed-failure propagation is unchanged.
5. Statement `if` remains statement control. Blocks outside value-position
   `if`/`match` branches acquire no tail values; multi-statement function
   bodies retain explicit return.
6. A completed if/else-if chain is a primary expression. Ordinary postfix and
   outer `catch` after its final brace apply to the whole chain; a catch inside
   a branch remains local. Parentheses remain optional grouping.
7. Lower through existing joins with source origins; add no MIR execution family.
8. `_ = expression;` evaluates and discards a value. It is rejected (SEM167)
   for a concrete MustDrop value and for a `requires T: MustDrop` parameter. An
   unbounded generic `T` admits only arguments without cleanup obligations
   (decision BF-G3), so it may be discarded; a Look `T` stays borrowed and
   cannot be given away (GC4). Discarding a named binding (`_ = name;`) depends
   on what the name holds (ERA1 ruling FR1 C1): an owned binding (a `let`/`var`
   local, a Take parameter, a pattern owner) moves into the discard and is
   reclaimed where the statement ends, so a later use is SEM117; a borrowed
   binding (a Look or Change parameter, a Look `T`, a borrowed local) is a
   no-op that reads it and gives nothing away. A fallible function that discards
   a Take owner has no verified disposition for it (SEM174, until
   FALLIBLE-TAKE-RECLAIM-001). `{}` is a valid Unit arm body in `match` and
   `catch`.
9. Statement-position match and catch arm blocks contain ordinary statements
   and no tail expression. Normal fallthrough yields Unit; absence of a normal
   successor yields Never. Return and fail leave the enclosing function;
   break/continue target the enclosing loop and retain ordinary cleanup. Catch
   still joins the successful operand with its handlers: a Unit handler cannot
   discard a non-Unit success or any MustDrop/error obligation.
10. A `break` or `continue` inside a `while` condition (for example in a value
   `if` block there) is rejected (SEM398, decision SE-W1): the condition is
   neither inside nor outside the loop body. Loops and closures nested in the
   condition keep their own exits.

Acceptance covers selected-branch traces, Never, expected types, direct From,
Take/partial cleanup, escaping loans, await, else-if postfix/catch scope,
malformed/missing else, tail expressions outside value position (rejected),
formatter idempotence and source-free contract equality. No general tail
blocks, ternary, `then`, or second guard family accompanies this feature.

## Current control and refinement

    let kind = match byte
    {
        b'0'..=b'9'               => .Digit,
        b'a'..=b'z' | b'A'..=b'Z' => .Letter,
        _                          => .Other,
    };

The subject is evaluated once. Match arms produce compatible values or Never.
Closed domains require coverage; open or unbounded domains require an
unconditioned fallback. Match-arm conditions do not provide unconditional
coverage.

### Scalar literal patterns

A scalar subject (any ordinary integer width or `Rune`) matches literal and
range patterns:

- A literal is an integer literal, written with `-` for a negative value of a
  signed subject, a Rune literal `'A'` for a `Rune` subject, or a byte literal
  `b'A'` for a `u8` subject. Each literal is checked against the subject type
  with the rules for literal expressions: an integer outside the subject's
  range, a negative literal for an unsigned subject, an invalid character
  literal and a literal of another family (a Rune literal in a `u8` match, an
  integer literal in a `Rune` match) are rejected.
- `lower..=upper` matches the inclusive range and `lower..upper` excludes the
  upper bound; both bounds are literals of the subject's family. The exclusive
  upper bound of a `Rune` range steps over the surrogate gap, so
  `'\0'..'\u{E000}'` ends at `'\u{D7FF}'`. An empty range (`5..5`, `9..=1`, an
  exclusive range ending at the type's minimum) is rejected.
- Signed subjects compare signed; unsigned subjects and `Rune` compare
  unsigned (Rune by scalar value).
- Coverage is by value. A scalar match is exhaustive when its unconditioned
  arms together cover every value of the subject type (for `Rune`, every
  Unicode scalar value), so `0..=255` covers `u8` and `-128..=-1` with
  `0..=127` covers `i8`; otherwise it needs a fallback arm. Arms may overlap,
  and the first matching arm wins. The same value coverage applies to a scalar
  pattern nested in a tuple, case payload or product field (see
  [coverage](#coverage)).

### Coverage

Coverage is decided over the whole pattern tree, not only the outermost
pattern. A match is exhaustive when every value of the subject is matched by
some unconditioned arm: a case is covered when the payload patterns of its
unconditioned arms together cover the payload, a tuple or product when its
arms cover every combination of field values, a Boolean by `true` and
`false`, and a scalar by the union of its intervals. Generic payloads
(`Outer[Inner]`) are covered through their instantiated cases.

    match value
    {
        .Wrap(.A)    => 1,
        .Wrap(.B(_)) => 2,
        .Other       => 3,
    }

Flags values, generic parameters and foreign opaque types have no closed case
set: only a wildcard or binding covers them. A match that is not exhaustive is
one diagnostic at the match that names one uncovered pattern, for example
`.Wrap(.B(_))`, `10` or `(false, false)`. An arm whose values are all matched
by earlier unconditioned arms is unreachable, for every subject kind: a `_` or
binding arm after arms that already cover a closed enum, union, Boolean or
scalar subject is unreachable. A closed sum makes adding a case breaking, so
such a fallback could only hide a future case from the exhaustiveness check;
extensible data uses `open` sums, whose external fallback is never redundant. A conditioned arm is checked for reachability but covers nothing.
An arm whose result fails to type still covers its pattern, so one arm's error
does not also report the match as not exhaustive.

A storage owner (a `Box`, `List` or owned array payload)
that an arm or an `is` condition binds must be moved out wherever its scope
joins another path: at the end of an arm or an `is` block, at the edges of an
`and`, `or` or `not` condition, and at a `break` or `continue` that leaves the
scope. Leaving it unmoved there is rejected at the binding, as a storage `let` in
a nested scope is; a `return`, `fail` or `panic` exit reclaims it, and `_` leaves
the payload in the subject.

The implemented pattern subset is wildcard, binding leaves (with `take`),
Boolean and scalar literals, scalar ranges, cases, tuples and products with
one rest, and left-associative alternatives (`|`) at every refutable-pattern
position. `name @ pattern` remains designed and unimplemented. A `let` or `var` binding admits a name or a tuple of names;
any other pattern there (a literal, a case, a nested tuple or a product) is one
syntax error located at that pattern.

The final [local inference rules](inference.md#expected-structure-and-anchored-matches)
pass known result context to every arm. Without outer context, a concretely
typed arm (a typed local, call result or solved nominal value) anchors
contextual and integer-literal arms in either source order. No global
case search, common-base conversion or branch-local ownership-state mixing is
permitted. Value-producing `if` follows the conditional-expression rules above,
not this inference amendment.

    if value is .Some(item) and item.Enabled
    {
        Use(item);
    }

Bindings from is flow only where success dominates: the right side of `and`, the
if success block, and a while body. They never flow
through `or`, negation, a failure branch, or beyond the proof.

    if input.Count() < 4
    {
        fail .Truncated;
    }

    // Reaching here proves input.Count() >= 4.
    ReadHeader(input);

Extract a value for later use with exhaustive match:

    let user = match value
    {
        .Some(user) => user,
        .None => fail .MissingUser,
    };

Loop filtering uses ordinary control:

    if not item.Active
    {
        continue;
    }

When one branch diverges through return, fail, break, continue, panic, trap,
unreachable, or another Never-producing expression, non-binding facts about an
already-declared place that are proven by reaching the surviving edge remain
available after the statement. This dominance rule depends only on the absence
of a normal successor; Panic's controlled cleanup and Trap's fatal no-cleanup
edge do not change it. Fresh bindings from a positive `is` do not escape an
`if`; the admitted negated extension below is the one all-exiting exception.

Pattern precedence is primary, then optional `name @ pattern`, then
left-associative alternatives. The primary algebra includes wildcard, binding
leaves, literals, cases, nested tuples/products, scalar ranges, view patterns,
and one rest. A match-arm condition follows a pattern with `if`;
it is not part of the pattern algebra. A false condition continues to the next
arm.

An arm pattern's bindings are visible in its condition and result expression.
Bindings introduced by `is` inside the condition follow ordinary dominance
within that condition/result. Neither category reaches a later arm or escapes
the match, and a conditioned arm contributes no unconditional coverage.

Loops are `while expression block`, `for pattern in expression block`, and
`await for pattern in expression block`. `loop block` is unconditional. A loop
pattern must be irrefutable for Iterator.Item unless an explicit FilterMap-like
adapter performs selection. Break/continue labels bind the nearest named loop.

    match user
    {
        User { Id: id, Name: name, .. } if id == wanted => Use(name),
        _ => {},
    }

“View pattern” means the ordinary product/case pattern applied to a view value;
it adds no extractor production. View matching does not allocate or duplicate
exclusive tokens. Matching a
mutable view through Look yields read-only element/rest bindings. Ownership
mode derives from scrutinee authority and uses; patterns have no borrow glyphs.
A `take name` pattern explicitly consumes that binding from an owned scrutinee;
Take is legal only on binding leaves/payload bindings, not arbitrary pattern
expressions. Whole-subject transfer is `match take subject`. An unmarked name
follows the scrutinee's ordinary Look/Copy disposition. `name @ pattern` binds
the whole matched value with subject-derived authority and never implicitly
takes it. Alternatives introduce identical names, binding modes, and compatible
types. A guarded alternative arm binds from its first matching member, runs its
guard once, and on guard failure continues with the next arm; a later matching
member is not retried (decision PA-G1, proposed).

    match take message
    {
        Message.Data(take bytes) => Process(take bytes),
        Message.Close => {},
    }

Break and continue may be labeled. CFG joins preserve transfer, borrow, cleanup,
and resource facts. Controlled exits run armed use/defer registrations in
reverse order.

## Negated pattern and surviving bindings

CORE-PATTERN-EXIT-001 admits `value is not pattern` as the canonical negated
test. No guard, let-else, Option failure conversion or new cleanup mechanism
is introduced.

A standalone if with a binding negated-pattern condition and no else may expose
the positive pattern's bindings after the statement only when every path of the
body has no normal successor. Return/fail/Panic/Trap and a correctly targeted
break/continue or Never call qualify by the existing CFG law. Binding forms with
else and compound Boolean conditions are outside this initial extension.
A nondivergent body establishes no new post-if binding. Negated bindings in
`while`, match guards, value position, `else`, or compound Boolean conditions
are rejected. Nonbinding negation continues to follow ordinary Boolean rules.

Evaluate the scrutinee once. Surviving bindings have the same Look/Copy/explicit
Take rules as a positive pattern. A moved temporary or unmatched alternative
may carry residual resource obligations: each edge must preserve, transfer or
explicitly discharge them. Do not infer that a failed pattern owns nothing.
Loans keep actual backing alive; temporary escape and invalidation still reject.

Extend the existing binder and HIR/MIR dominance/ownership owners together.
Negative cases include incomplete divergence, inaccessible bindings, overlapping
Take, unmatched resource alternatives and shadowing. Formatting may normalize
equivalent negation only after admission and a semantics-preserving scope check.
