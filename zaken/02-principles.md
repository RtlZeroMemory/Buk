# 02 — Principles for a language that stays simple in the agent era

Buk's constitution optimizes for *minimum total reasoning burden*
([language/constitution.md](../language/constitution.md)). Zaken keeps
that objective and makes it measurable. A principle you cannot test is
a slogan; each principle below has a test a reviewer can run.

## P1. One obvious way, one owner

Every concept has exactly one spelling and one owning document. No
second syntax for the same meaning, no convenience alias.

*Test:* grep the spec for synonyms. Buk counter-examples to avoid:
`in:`/`into:`/`in storage:`; `$` in three roles; `struct` and
`view struct`.

## P2. Authority and cost are visible at the use site

Mutation (`change`), transfer (`take`), allocation, suspension
(`await`), failure propagation (`try`), dynamic dispatch (`any I`),
cleanup (`defer`) — if it costs or it authorizes, it is written where
it happens. Nothing hides allocation, dispatch, async or errors.

*Test:* read a function body alone. You can list everything it may
mutate, allocate, await and fail with, without opening a callee.

## P3. Public contracts are spelled; private ones may be inferred

This is Zaken's deliberate reversal of Buk's deepest choice. Inside a
module, inference is welcome. At a `pub` boundary, the contract —
types, `fails` set, borrow outcome (returned view is `view[T]` of
*which* parameter, if any) — is text. Inference *proposes* it; `fmt`
can insert it on promotion to `pub`; the file *contains* it.

Why: an agent (or human) reading a signature must not need a solver.
A compiler diffing APIs must not re-derive them. Buk measured the cost
of the other choice (contract inference and re-derivation were the top
MIR charges, [01-diagnosis.md](01-diagnosis.md)).

*Test:* `zaken api-diff` on two versions reads only declarations and
`.zki` files, never bodies.

## P4. The agent-need test for every feature

A proposed feature is admitted only if an AI agent can, for it:

1. **discover** it through the facts API / `zaken explain`, without
   reading prose documentation;
2. **misuse** it and receive a located diagnostic (stable code, primary
   span, witness) with ranked, machine-applicable fixes;
3. **apply** a fix and converge (fixes never oscillate);
4. **diff** its effect on the public contract before landing.

Fail any leg: cut it or defer it to a later era. This is also the
*human* test — agents are just the strictest new readers. A feature
only an expert can debug from a solver dump fails P4 for everyone.

## P5. Errors are data with types, codes and witnesses

Failure is the most common "effect" in real programs, so it gets the
best machinery, not the leftover machinery ([04-errors.md](04-errors.md)).
Same test as P4, applied at runtime: an agent triaging a failed run
gets structured error values (code, payload, origin, path), never a
string to scrape.

## P6. Metaprogramming is ordinary code, run earlier

No second language for compile time. No token trees as the user model.
Types are values; generation is typed construction; the build file is
a normal program ([05-metaprogramming.md](05-metaprogramming.md)).
Determinism is part of the semantics: same inputs, same expansion,
byte-identical, cacheable, diffable (`zaken expand`).

*Test:* every std derive (`Eq`, `Hash`, JSON) is library code an agent
can read, copy and adapt. The compiler contains no derive.

## P7. Deterministic cleanup, structured lifetime of work

Resources are released by scope: `defer`, linear `must_drop` types,
storage reclaim. Concurrent work lives inside a `scope`; nothing
detaches. Cancellation drains; it never silently abandons a cleanup
obligation ([06-concurrency.md](06-concurrency.md)).

## P8. Performance is a gate, not a hope — and gates freeze features

Era exit gates are numeric (compile latency, binary size of hello-CLI,
runtime benchmarks vs C/Rust controls) and frozen *before* the era's
feature work starts. A red gate freezes new features until green. This
rule exists because Buk carried GT1–GT5 misses across sprints while
breadth landed on top ([01-diagnosis.md](01-diagnosis.md)).

## P9. Truth has three states, forever separated

Designed / implemented / evidenced, in ledgers, as Buk does. A feature
with no executed test does not exist for users. Documentation must say
which era a facility belongs to; Era 3 facilities may not appear in
Era 1 examples.

## P10. Small enough to hold: budgets are design tools

Budgets are not (only) safety valves; they are how a small team keeps
its own system comprehensible:

- language: a keyword budget (target ≤ 40) — a new keyword must retire
  a concept or win a comparison against spelling it in the library;
- compiler: file and function size caps (Buk's 12k-line binder file is
  the counter-example); one IR; verify by construction;
- process: mandatory reading set per slice stays short (this folder +
  the touched owner), affected tests are the default inner loop, full
  gates run on integration candidates.

## Anti-goals (decided, with the reason each is refused)

| Refused | Why |
| --- | --- |
| User lifetimes, elision rules | The whole point: Buk proved the two-layer alternative buildable. |
| Token/proc macros | Ungreppable, untyped, tooling-hostile; Jai/Zig show ordinary code subsumes them. |
| HKT, specialization, orphan impls | Solver puzzles; fail P4 leg 2; monomorphized generics + meta cover the real cases. |
| Resumable effect handlers as errors | Beautiful, but control flow becomes invisible (P2) and borrow × resume is research-grade. `fails` is the pragmatic 90%. |
| Tracing GC | Non-deterministic cleanup (P7) and pause/finalizer semantics fight explicit storage. |
| Exceptions (hidden edges) | Invisible failure (P2); `fails` + `try` is the visible form. |
| Detached spawn / fire-and-forget | Leaks obligations; structured scopes only. |
| Ambient compile-time IO, comptime globals | Destroys reproducibility and caching (P6). `build.zaken` is the one declared exception. |
| Inferred public contracts | P3. Also Buk's top compile-cost center. |
| `unsafe impl Send`-style user assertions | Race freedom must be derived, never asserted ([06-concurrency.md](06-concurrency.md)). |
| String-to-code (`mixin`, `eval`) | No spans, no hygiene, no facts. Generation is typed (`quote`). |
| Depth before breadth | Buk's core mistake ([01-diagnosis.md](01-diagnosis.md)): no era may deepen a mechanism while a day-one surface item is missing. |

## The sustainability question, answered directly

"Does an AI agent need this feature?" is asked of every mechanism in
[09-comparison.md](09-comparison.md). The pattern of answers: agents
need *fewer, more regular* features than expert humans lobby for, and
*much better machinery around them* (facts, fixes, diffs, expansion
views). Zaken spends its complexity budget there. A language that an
agent can operate at 3 a.m. with only `--json` diagnostics is also the
language a tired human can operate. That is the sense in which Zaken
is "predesigned for the agentic era": not AI *in* the language, but a
language whose every surface is machine-checkable, machine-fixable and
machine-explainable — with humans as first-class readers of the same
artifacts.
