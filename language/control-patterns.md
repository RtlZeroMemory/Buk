# Buk Control Flow and Patterns

This document owns statement control, exhaustive dispatch, refutable tests,
match-arm conditions, pattern binding, and control-flow joins.

Use match for exhaustive partitioning, is for one refutable pattern, and if for
a Boolean condition. Buk has no standalone guard statement.

## Restricted conditional-expression experiment

Evaluation of this candidate is ratified on 2026-09-05; source admission is
conditional on the readability gate below. Until it passes, the grammar and
production source retain statement `if` and value-producing `match`.

```buk
// Candidate syntax, not an implemented-source example.
let label = if equal { "equal" } else { "different" };
let limit = if small { 16 } else if medium { 64 } else { 256 };
```

The candidate has exactly these rules:

1. Value-position `if` requires `else`; each braced value branch contains one
   expression, without a terminating semicolon or preceding statements.
2. `else if` recursively extends the conditional. Conditions and branch values
   otherwise use ordinary expressions.
3. Evaluate the condition once and only the selected branch. Use existing match
   joins for type, Never, ownership, loans, failure, effects and execution;
   expected-type `.Case` uses the same rules.
4. Introduce no new value/failure conversion, anonymous failure union,
   common-base search or ownership mechanism. Existing single-direct-From
   typed-failure propagation is unchanged.
5. Statement `if` remains statement control. General blocks acquire no tail
   values; multi-statement function bodies retain explicit return.
6. A completed if/else-if chain is a primary expression. Ordinary postfix and
   outer `catch` after its final brace apply to the whole chain; a catch inside
   a branch remains local. Parentheses remain optional grouping.
7. Lower through existing joins with source origins; add no MIR execution family.

Compare at least three real Boolean value-selection sites against match with
unfamiliar readers, including ownership/failure behavior. Record comprehension
errors and time, including negative results. Admit only with clear readability
benefit and no worse semantic comprehension. Otherwise retain the existing
grammar. Admission atomically updates grammar, source doctrine, formatting,
diagnostics and examples; equivalent user code gains no subjective warnings.

Acceptance covers selected-branch traces, Never, expected types, direct From,
Take/partial cleanup, escaping loans, await, else-if postfix/catch scope,
malformed/missing else, formatter idempotence and source-free contract equality.
Reject statement lists in value branches. No general tail blocks, ternary,
`then`, or second guard family accompanies this experiment.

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

The final [local inference rules](inference.md#expected-structure-and-anchored-matches)
pass known result context to every arm. Without outer context, agreeing explicit
solved nominal arms may anchor contextual arms in either source order. No global
case search, common-base conversion or branch-local ownership-state mixing is
permitted. This amendment does not admit value-producing `if` or bypass its gate.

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
types.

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
The restricted-if human gate above remains independent and unchanged.
