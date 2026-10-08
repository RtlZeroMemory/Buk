# Normal Buk

This is the programmer entry reference for ordinary first-party Buk. It links
to exact contracts rather than duplicating their advanced rules. Current support
comes from the [language](../status/language-capabilities.json) and
[Std](../status/stdlib-capabilities.json) ledgers and their bounded evidence.
A designed API in a topic document is not automatically executable.

## Write the ordinary form

| Intent | Normal spelling / rule | Exact owner |
| --- | --- | --- |
| Immutable / mutable local | `let value: T = expression;` / `var value: T = expression;`; omit a redundant local type | [Syntax](syntax.md) |
| Named text | `const Title: StringView = "title";` at module or inherent scope; one literal only | [Types](types.md#text-constants) |
| Discard | `_ = expression;` only with a proof of no MustDrop obligation | [Control](control-patterns.md) |
| Named semantic number | `const BufferBytes: usize = 4096;`; Std names numeric policy/units | [Std standard](../development/buk-stdlib-code-standards.md) |
| Parameter / field | `value: T` / `Field: T;`, including declarations with defaults | [Grammar](grammar.md) |
| Function result | `func Read(value: T): U fails E { return result; }`; Unit omits its result annotation | [Syntax](syntax.md) |
| Observe | Ordinary argument; Look is the default | [Ownership](ownership.md) |
| Mutate / transfer | `Update(change value);` / `Consume(take value);` under Copy/fresh-value rules | [Ownership](ownership.md) |
| Method receiver | `value.Method()`; self/change self/take self is declared by the method | [Ownership](ownership.md) |
| Optional data | Match Option; use contextual `.None` and `.Some(value)` when the expected type uniquely fixes the sum | [Inference](inference.md) |
| Typed failure | Declare the domain; same-domain failure propagates; catch handles, attempt makes Result data | [Failure](failure.md) |
| Value selection | Value `if` for Boolean policy; exhaustive `match` for algebraic partitioning | [Control](control-patterns.md) |
| Storage destination | `in storage: Allocator` at the boundary, `in: arena` at selection; forward the one destination internally | [Memory](memory-allocation.md) |
| Bounded lexical storage | `scratch Capacity as temp { ... }`; no fallback or escape | [Memory](memory-allocation.md) |
| Resource fallback | `use file = File.OpenRead(path);`; successful consuming Finish is distinct from cleanup | [Ownership](ownership.md) |
| Capture / callback | `\|item\| Check(item)`; infer principal capture/parameter authority, retain actual change/take uses | [Callables](callables.md) |
| Generic application | Omit type arguments only with one principal local result; explicit arguments pin a deliberate contract | [Inference](inference.md) |
| Interface | Explicit nominal conform; matching methods alone do not conform | [Generics](generics-interfaces.md) |
| Iteration | One Iterator protocol, exact Next; `for item in values.Mut()` for mutable collection iteration | [Iteration](iteration.md) |
| Materialization | The designed boundary is `.Collect(...)`; use only target/error/resource breadth with executable evidence | [Iteration](iteration.md) |
| Suspension | Explicit await when the selected contract requires it; ordinary async returns the semantic value | [Execution](async-execution.md) |
| Contracts | Infer ordinary body facts; use optional finite pins when their distinct API guarantee matters | [Borrowing](borrowing.md) |

The rows are spelling fragments, not complete programs. Application helpers and
future APIs must be admitted before examples are promoted as executable guides.

## Keep the decisions visible

A borrowed view is not an owner. Use AsView to observe an existing owner and the
documented ownership materializer when an independent lifetime is required.
Do not insert Clone, Retain, boxing, allocation or stronger capture authority
just to silence an escape error.

A resource has both a success operation and an abandonment policy when its
domain needs them. Finish may fail; cleanup cannot stand in for successful work.
Containers capture their selected resource policy once. Storage reclamation
alone does not perform semantic element cleanup.

Result is ordinary success/error data. Option is presence/absence data.
Both names come from the authenticated Std.Kernel prelude when that package is
in the dependency graph; omit redundant imports of those identities.
Neither requires wrapping every ordinary function. Avoid forwarding catches
that merely repeat the enclosing error domain.

For an Option-returning function, a known return type such as
Option[OsStringView] supplies the constructor context: returning `.None` or
`.Some(view)` need not repeat Option[OsStringView]. An unknown type still needs
an anchor; the compiler does not search unrelated sums for a matching case.

## Reach for a power road only when it adds meaning

Explicit capture pins choose snapshots or ownership. Exact relation atoms state
a boundary not otherwise expressible by the finite presentation. Erasure buys
representation independence; split-phase Operation buys completion authority
separate from the ordinary semantic result. Each has a specific purpose.

Use [explain and API diff](../compiler/services-tooling.md) to inspect inferred
contracts and their changes. The current service is partial; full per-call
failure hints are a designed completion, not a source obligation.

## Accepted additions are still separate from current source

Bits, value ranges/slices, early-exit pattern bindings and
restricted-construction aggregates from the
[September proposal matrix](../roadmap/history/fable-design-reassessment-2026-09-14.md)
are admitted source within the bounds their capability rows record. Callable
result relations remain designed; do not emit their syntax before the capability
ledger records them as implemented. Value `if` and value blocks follow the
[ratified conditional-expression rules](control-patterns.md#conditional-expressions-and-value-blocks)
and are implemented with the bounded evidence in their capability row. There is no
general tail block, ternary, local using declaration, universal propagation
token, automatic resource destructor tier or Operation.Map.

Named slots are already `value: T` and `Field: T;`, with `in storage: Allocator`
and `using capability: C` at declarations. Calls still use `in: arena`. Inferred
names and implicit receivers gain no mandatory type annotations. Callable
result-contract completion remains designed.
