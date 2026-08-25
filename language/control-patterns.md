# Buk Control Flow and Patterns

This document owns statement control, exhaustive dispatch, refutable tests,
match-arm conditions, pattern binding, and control-flow joins.

Use match for exhaustive partitioning, is for one refutable pattern, and if for
a Boolean condition. Buk has no standalone guard statement.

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
edge do not change it. Fresh pattern bindings do not escape an `if`.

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
