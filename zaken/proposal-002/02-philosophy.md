# 2. Design philosophy

Zaken is a native systems language for people and AI agents who want three
things together:
- memory safety without lifetime annotations;
- Go-like simplicity;
- build times measured in milliseconds per edit (a target, **E**: [12-performance](12-performance.md) §12.5).

It keeps Buk's ordinary language. It rejects the idea that made Buk heavy:
proving every fact statically and inferring public facts from function bodies.

**The goal (OD-7, D-94, owner-ratified).** Zig-class performance and memory
control, Rust-class safety and Go-class concurrency, competitive in every
domain. Build speed and runtime speed are equal top priorities: HIR, MIR and
code generation are designed for the optimizer from the start, and debug and
release profiles separate the two speed goals.

**Stack first (D-96, owner-ratified).** Stack allocation is as first-class as
heap allocation. A program with no heap allocation is fully functional and
fast: no language feature allocates implicitly, fixed arrays `T[N]` are values,
result placement is guaranteed, and task stacks never move.

**Metaprogramming is a headline (D-95, owner-ratified).** One compile-time
language, ordinary Zaken run by the MIR interpreter, with type construction and
collectors, checked at the definition site.

## 2.1 Principles

**P1. Safe means safe.** Safe Zaken has no undefined behavior. Unsafety lives
only inside `unsafe "reason" { }` blocks and `extern` declarations, and every
one names its reason. When safety conflicts with any other goal, safety wins.
The design question is then how to keep the safe solution simple.

**P2. Static where the proof is simple; dynamic where it would be complex.**
A static proof that needs new vocabulary, a whole-program analysis or a second
producer is replaced by a cheap runtime check that fails loudly. Bounds checks,
overflow checks, arena-lifetime counts and `Cell` borrows are examples. Buk
tried to prove everything; the `backed_by`, generation and disposition
vocabularies were the price. Zaken states each runtime check it adds, with its
cost, in [04-memory](04-memory.md) and [15-edge-cases](15-edge-cases.md).

**P3. Declared at the boundary, inferred inside.** Every fact another module can
depend on is written in a signature:
- types and parameter modes;
- which parameters a returned view depends on;
- the error set.

Inference runs inside function bodies and never crosses a module boundary. A body
edit therefore never changes another module's compilation. This one rule
removes the largest structural cause of Buk's cost (see
[01-buk-assessment](01-buk-assessment.md) §1.4). It also makes incremental
builds, API stability and agent reasoning local. Facts computed from type
*definitions* (a type's kind, `local`, needs-drop) are part of the type's
declared interface and are hashed into it; facts computed from function
*bodies* never cross a boundary.

**P4. One way to do each thing.** One loop protocol, one error mechanism, one
concurrency construct, one compile-time language and one formatter with no
options. Two constructs for one concept double what every reader, agent and
compiler phase must handle.

**P5. Visible authority, invisible plumbing.** Mutation (`change`), ownership
transfer (`take`), failure propagation (`try`), unsafety and task creation are
visible where they happen. The machinery stays out of sight: allocator
forwarding, drop calls, the scheduler and view-dependency bookkeeping. Zaken
deliberately does *not* mark suspension points; [07-concurrency](07-concurrency.md)
explains the trade.

**P6. Library before language.** If a capability can be a library over at most
one compiler primitive, it is a library. The compiler knows memory, integers,
calls and a fixed list of intrinsics. It does not know about List, HashMap,
Span, Shared, Mutex or the scheduler.

**P7. Build speed is a semantic property.** Every feature must state its
invalidation story: what is hashed, what is re-checked after an edit, and in
parallel with what. A feature that needs whole-program analysis is rejected or
redesigned. Checked generics, declared generation points and P3 all come from
this principle.

**P8. Everything the compiler knows, a tool can ask.** The compiler's facts are
queryable through structured output, with stable codes and spans. These include
types, modes, view dependencies, error sets, generated code and the reasons for
each rejection. The human-readable rendering is derived from the machine form,
never the other way round.

**P9. Breadth first.** A language is usable when real programs can be written,
not when its hardest proofs are precise. Every milestone ends with a larger
program written in Zaken.

**P10. Small enough to hold in mind.** The language reference
([03-language](03-language.md)) has a hard size budget (§2.4). A change that
breaks the budget must remove something.

## 2.2 Priorities when goals conflict

Goals are ranked. When two conflict, the higher one wins and the lower one gets
the best design that remains.

1. **Soundness.** No undefined behavior in safe code.
2. **Simplicity of the model.** Fewer concepts a reader must know to predict
   what code does.
3. **Locality.** Local reasoning and build speed are one goal: both need facts
   to stay where they are declared.
4. **Runtime performance, co-equal with build speed (D-94).** No hidden
   allocation, no hidden dispatch, no GC, and an uncompromised release
   profile. Cheap checks (a branch, a counter) are acceptable where they remove
   a proof, and each is priced (REQ-CG-8). Rank 3 and rank 4 do not trade
   against each other by default: a design that loses either needs a decision
   row.
5. **Expressiveness.** What cannot be expressed simply goes to the standard
   library, to a runtime check or to `unsafe` with a reason.

How the ranking decides real conflicts:

| Conflict | Decision | Example |
| --- | --- | --- |
| Expressiveness vs simplicity | Simplicity. The lost case moves to Std or a runtime check. | Structs with two independent borrowed fields are not expressible; use indices or an owned copy ([04-memory](04-memory.md) §4.9) |
| An elegant abstraction vs build speed | Build speed. | Staged generics (Buk Meta V2) are replaced by declared generators ([08-metaprogramming](08-metaprogramming.md)) |
| Static precision vs a runtime check | A runtime check, if it is cheap, loud and rare. | Arena reset with live containers aborts instead of carrying `backed_by` facts ([04-memory](04-memory.md) §4.7) |
| Zero-cost vs simplicity | Simplicity in the model, never at the price of an unavoidable hot-path cost: the release code must match what a Zig or Rust programmer would write (D-94). | Stackful tasks cost memory per task, which a program avoids by using fewer tasks; the async state-machine transform is not built ([07-concurrency](07-concurrency.md)) |
| Inference vs declaration at a boundary | Declaration, with a default rule so most signatures say nothing. | View results default to depending on `self` ([04-memory](04-memory.md) §4.3) |
| Familiar syntax vs one consistent rule | One rule. Familiarity decides between equally consistent options. | `(x) => e` for every function value and function type ([03-language](03-language.md)) |

## 2.3 The feature admission test

Every feature, including ones carried over from Buk, answers these ten
questions in its section. A feature that cannot answer them well is left out.

1. What real problem does it solve, and how often does that problem occur?
2. Can the compiler, the standard library or an existing mechanism solve it more simply?
3. What new syntax or concepts does it add?
4. What are its interactions with memory safety, types, errors, concurrency and metaprogramming? A cross-boundary *proof* interaction is a red flag (lesson 2 in [01-buk-assessment](01-buk-assessment.md) §1.7).
5. What does it cost the compiler: which phase, which IR forms, and how many lines?
6. What is its invalidation story (P7)?
7. Does it make code easier for a human to read?
8. Does an AI agent need it, and why? Does it make code easier for an agent to generate, change and verify?
9. Can it be explained in one paragraph of the reference?
10. Is the benefit worth maintaining forever?

## 2.4 Complexity budgets

Budgets turn "simple" into something measurable. Each one is enforced by a
check in the Zaken repository from the first commit (`tools/zaken_check.py`
now, `zaken dev check` from M0). The Zaken counts are counts of the design
(**D**, recounted by the checker); the Buk counts are measurements of Buk.

| Budget | Limit (owner budget) | Zaken today (D) | Buk today, for scale |
| --- | --- | --- | --- |
| Reserved keywords | 36 | 36 reserved; 52 meaningful spellings with contextual words and operators' word forms; 41 counted like Buk's lexer, which also reserves `true`, `false`, `as`, `view` and `requires` (D-256) | 58 |
| Language reference ([03-language](03-language.md)) | ≤ 35,000 tokens | measured at M0 | ≈150,000 tokens (10,595 lines of `language/*.md`, **E** at ≈ 14 tokens per line) |
| User-facing diagnostic codes | ≤ 250 at 1.0 | registered in design/11 | ≈ 892 codes (≈ 524 user-facing; the count depends on the prefixes included) |
| Compiler intrinsics | ≤ 25 identities | 25 identities with 139 operation selectors (D-221, D-320; [design/12](design/12-std.md) §3.5) | 72 unary MIR operators, plus methods dispatched by spelling. Buk had no SIMD, atomics or reflection intrinsics, which account for most of Zaken's selectors; there is no like-for-like count |
| Lang items | ≤ 20 identities | 20 identities with 59 members (design/12 §3.5) | no lang-item table; containers live in the compiler |
| IRs between syntax and the backend | 2 (typed tree, MIR) | 2 | 4 (syntax, bound tree, HIR, MIR with 5 phases) |
| Compiler source file | ≤ 1,500 lines, no allowlist | — (nothing implemented) | up to 13,340 lines |
| Facts inferred across a module boundary | 0 | 0 | ≈10 dimensions |
| View-semantics rules | ≤ 30 | 27 ([design/06](design/06-borrowck.md)) | no rule table; a 12-atom relation algebra (audit RC6) |

The token count of the reference is measured with the tokenizer of the agents
the project uses, and reported by the repository's check command.

## 2.5 What Zaken is not

- **Not Rust with Buk's keywords.** No lifetimes in any form, no trait solver
  with coherence puzzles beyond a simple orphan rule, no async colouring, no
  procedural macros. The syntax draws on Go, Zig and C#
  ([03-language](03-language.md) §3.12 explains each choice).
- **Not a garbage-collected language.** Memory is reclaimed deterministically.
  `Shared[T]` reference counting is a library type, used when the programmer
  chooses it.
- **Not "safe by runtime" like Go.** The borrow checker rejects data races and
  use-after-free statically. Runtime checks cover only cases where a static
  proof would need new language machinery, and each is listed.
- **Not a research vehicle.** No feature enters because it is novel. Novelty is
  spent in three places: lifetime-free views with declared dependencies, build
  speed, and a compile-time language that constructs types (D-95).
