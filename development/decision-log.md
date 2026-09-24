# Owner decision log

This log records owner decisions that change language design, product priority
or development process. It is the single place where a session looks up
"has this been decided?". The canonical topic owners (language, compiler, Std,
development documents) carry the resulting normative text; this file records the
decision, its rationale and its implementation slice.

## How decisions are made

- Anyone (owner, coordinator, implementation session, reviewer) may open a
  decision entry with status `proposed`, a recommended default and the slices it
  blocks.
- A `proposed` entry becomes `ratified` when the owner accepts it, or
  automatically **48 hours** after it was recorded if the owner has not objected
  and the entry names a default. Independent work continues meanwhile.
- An entry that fixes irreversible public semantics (source syntax or meaning,
  public API or ABI, projected contract or artifact format that published code
  would depend on) is never ratified automatically. It waits for explicit owner
  ratification; work that does not depend on it continues.
- When the owner delegates design authority for a period (as on 24 September
  2026, to the coordinating session acting as architect), an entry may be
  recorded with status `decided under the owner's delegation (<date>); owner
  notified`. Such an entry has the force of a ratified decision, including for
  public semantics. The coordinator reports every such entry to the owner when
  the delegated work ends, and the owner may reverse any of them with a new
  entry. The owner confirmed this rule on 24 September 2026.
- A ratified decision is implemented by the slice named in its entry. Until that
  slice lands, current source and current evidence keep their existing meaning:
  "ratified design" is not "implemented".
- Human-study or open-ended evidence gates are not used to hold language
  decisions indefinitely. Dogfood evidence informs a decision; it does not
  replace one.

## 2026-09-24 product and language reconciliation

Source: the critical analysis in
[assessments/buk-critical-analysis-2026-09-24.md](../roadmap/assessments/buk-critical-analysis-2026-09-24.md),
ratified by the owner on 24 September 2026 ("implement all of your suggestions").

### Language decisions

| ID | Decision | Status | Implementation slice |
| --- | --- | --- | --- |
| D1 | Every call that propagates typed failure is marked with a `try` prefix. `try` has one meaning: "a failure may leave here" (a failing call or a `Result` value). `catch` handles, `attempt` materializes. The single direct `From` conversion is unchanged. | ratified | [TRY-MARKER-001](../roadmap/slices/TRY-MARKER-001.md) |
| D2 | `await` is written only where the selected call can actually suspend. When the callee's execution is statically Direct at the call site, `await` is not required; a redundant `await` is a canonical-fix warning. | ratified | [EXEC-ERGO-001](../roadmap/slices/EXEC-ERGO-001.md) |
| D3 | `if` is admitted as a value expression. Blocks in value position of `if`/`match` may end with a tail expression. `_ = expression;` discards a value. `{}` is a valid Unit arm in `match` and `catch`. The restricted-if human-study gate is withdrawn. General tail-valued statement blocks remain rejected. | ratified | [SYNTAX-ERGO-001](../roadmap/slices/SYNTAX-ERGO-001.md) |
| D4 | The compiler-known derive stage (`@derive(From, Eq, Hash, Ord)`, later `Clone` and `Format`) is pulled forward to Era 1 instead of waiting for general Meta. User meta later re-implements the same derives and the compiler versions are deleted. | ratified | [DERIVE-001](../roadmap/slices/DERIVE-001.md) |
| D5 | Std numeric-literal policy: integer literals with value 0, 1 or 2 are exempt everywhere; every other literal in Std source still needs a named constant. The strict gate stays for Std. | ratified; implemented in this reconciliation | numeric-policy tool + [Std standard](buk-stdlib-code-standards.md) |
| D6 | Adapter error composition should not require `Error: From[A], Error: From[B]` constraint pairs on every adapter. Direction: inferred error sets for private and generic adapter bodies; a standard two-error failure union is the fallback. The exact design is settled inside the slice's design gate. | ratified direction; exact design settled by IT1–IT5 | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
| D7 | `Main` may declare `fails E`. Startup maps an escaped failure to a one-line stderr report and exit status 1. | ratified | [SYNTAX-ERGO-001](../roadmap/slices/SYNTAX-ERGO-001.md) |
| D8 | Normative language documents contain semantics only: no ticket IDs, dates, evidence or delivery talk. Rationale and history live in `roadmap/`. Every ```` ```buk ```` block is parser-checked in CI once the formatter lane exists. | ratified; cleanup started in this reconciliation | [DOC-LINT-001](../roadmap/slices/DOC-LINT-001.md) |
| D9 | The constitution's "no ambient service" promise means no *hidden* services. Std platform IO is reachable through explicit calls; capability-scoped platform authority (CORE-PLATFORM-AUTHORITY-001) stays designed but is no longer a prerequisite for Std IO work. `System` is the process-root allocator value handed to `Main`, never a hidden fallback. | ratified | documentation (this reconciliation) |
| D10 | Package source is multi-file. A package is a module graph, not one file. | ratified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| D11 | `C` is a reserved module-scope declaration name (types, aliases, interfaces, functions, constants, module paths). C ABI identities `C.*` are compiler-owned, so such a declaration cannot hijack a path such as `C.Size.From`. Locals, generic parameters and members may still be named `C` and shadow the qualifier lexically. | ratified by the owner on 24 September 2026; implemented in this reconciliation | normative sentence in [C ABI](../language/c-abi.md#exact-raw-types) |
| D12 | Edge rules for the D1 `try` marker: `try` covers the failure edges of the calls in its operand and re-enters a `Result` only when its operand has no failure edge that an inner `try` has not already covered (for `f(): Result[A, E1] fails E2`, `try f()` propagates E2 and yields the `Result`; `try (try f())` also re-enters E1); a `try` with nothing to cover is redundant (canonical-fix warning); `try` inside a closure body propagates to the closure's own failure contract. | ratified by the owner on 24 September 2026 (approval of the Zig-style `try` keyword); the TRY-MARKER-001 design gate may refine wording but not these rules without a new entry | [TRY-MARKER-001](../roadmap/slices/TRY-MARKER-001.md) |

### Priority decisions

| ID | Decision | Status |
| --- | --- | --- |
| P1 | The live queue is ordered by "what does the next real program need", not by semantic dependency depth. Correctness bugs still come first. | ratified |
| P2 | High fan-out foundations come first: diagnostics, multi-file packages, scalars and floats, text formatting, derive, value-`if`, then collections. | ratified |
| P3 | Every Era-1 feature slice lands at least one use in the flagship application in the same publication. | ratified |
| P4 | Precision lanes are frozen to bug fixes: BKI inference/lending precision, opaque consumer precision, borrow-finish breadth, HKT, specialization, generative domains. | ratified |
| P5 | New library capability is written in Buk. The compiler adds a primitive only when it is irreducible. Container builtins (`List`, `OwnedArray`, `Box`, `SmallList`, `Shared`, `Weak`) migrate to Std behind one new storage primitive (RAWSTORAGE-001), parity-gated. | ratified |
| P6 | Measurement and qualification are CI/nightly output, not publication slices. | ratified |
| P7 | DIST-001 (fresh-process source-free distribution, formerly "D10"; not decision D10) is parked until just before a first external release. Its reviewed branch `codex/d10-source-free-libraries` (4052722) is preserved. | ratified |
| P8 | COMPILER-PERF-001's partial wins may merge individually; its all-or-nothing scorecard is retired. | ratified |

### Process decisions

| ID | Decision | Status |
| --- | --- | --- |
| W1 | Review depth is risk-tiered (A: one reviewer, B: one reviewer plus a mid-slice pre-review, C: three reviewers). The harness computes the minimum tier from changed paths. See [slice review policy](slice-review-policy.md). | ratified; harness mode `tiered` |
| W2 | Slices are developed on `slice/<id>` branches in their own worktrees, opened as draft PRs, and published by `buk.ps1 land` (fast-forward of the validated branch head onto `origin/main`). `publish` on local `main` remains available. | ratified |
| W3 | Parallel lanes with disjoint path ownership run concurrently. Each lane has one writer; `origin/main` is the only integration point. | ratified |
| W4 | A slice that is not clear after two review rounds or twelve working hours is split; the finished part lands. | ratified |
| W5 | Implementation sessions and reviews use Claude Code with Opus 5.5 at **medium** effort (owner choice, 24 September 2026). Lanes run as parallel sessions or agents, one writer per lane; reviewers are `buk-reviewer` agents at the same model and effort. Every report names its real reviewer model. | ratified |
| W6 | The owner directed that this reconciliation be integrated straight onto `origin/main` (24 September 2026) rather than as queued slices. It was assembled from parallel agent branches, reviewed at tier C by three independent `buk-reviewer` agents (every finding fixed, or explicitly deferred into DIAG-002), validated with the `stdlib-core` S3 profile, and published with `land`. | recorded |

## 2026-09-24 SCALAR-001 scalar decisions

Decided under the owner's delegation (2026-09-24) by the coordinator acting as
architect, on the SCALAR-001 lane writer's recommendation; owner notified. The
normative text lives in [types](../language/types.md),
[syntax](../language/syntax.md) and [C ABI](../language/c-abi.md).

| ID | Decision | Status | Implementation slice |
| --- | --- | --- | --- |
| SC1 | `From` exists only where the conversion is exact on every admitted target: isize and usize count as any width from 32 to 64 bits. u64→usize, i64→isize, u32→isize and isize↔usize are `TryFrom`; usize→u64 and isize→i64 are `From`. The same program is never valid on one target and invalid on another. | decided under the owner's delegation (2026-09-24); owner notified | [SCALAR-001](../roadmap/slices/SCALAR-001.md) |
| SC2 | Hexadecimal and binary literals are range-checked by value, like decimal (`0xFF` is 255 and is not an `i8`). Prefixes are lowercase `0x`/`0b`; `_` separates digits. One `IntegerLiteral` decoder serves the lexer, the binder and the Std numeric policy. | decided under the owner's delegation (2026-09-24); owner notified | SCALAR-001 |
| SC3 | One escape set for string and character literals: `\"`, `\'`, `\\`, `\n`, `\r`, `\t`, `\0`, `\u{h}`, with `\u{h}` limited to Unicode scalar values. `b'A'` is always `u8`, ASCII only, and takes no `\u`. | decided under the owner's delegation (2026-09-24); owner notified | SCALAR-001 |
| SC4 | Rune is a compiler builtin scalar (u32 representation) with no arithmetic or bit operations, ordered by scalar value. `u32.From(Rune)` is exact; `Rune.TryFrom(u32)` is Std.Kernel source. Its only primitive is the unsafe trusted representation cast `Rune.FromTrustedScalar(u32)`, gated like `StringView.FromTrustedUtf8`. | decided under the owner's delegation (2026-09-24); owner notified | SCALAR-001 |
| SC5 | Exact C bridges pair each integer with the same-width, same-signedness C scalar on every target (C.SChar, C.UChar, C.Short, C.UShort, C.Int, C.UInt, C.LongLong, C.ULongLong, C.SSize↔isize, C.Size↔usize). `isize↔C.SSize` replaces the former `i64↔C.SSize` stand-in. C.Char, C.Long, C.ULong and C.WChar have no bridge. | decided under the owner's delegation (2026-09-24); owner notified | SCALAR-001 |
| SC6 | `Atomic[T]` admits every ordinary integer, including u64, i8, i16 and isize. | decided under the owner's delegation (2026-09-24); owner notified | SCALAR-001 |
| SC7 | Std.Kernel `TryFrom` bodies share one form: `Truncate`, then a round-trip check and a sign check using only the literal 0. It replaces the per-pair named maximum constants. | decided under the owner's delegation (2026-09-24); owner notified | SCALAR-001 |
| SC8 | Deferred: literal patterns for every integer width and Rune (including `b'0'..=b'9'`) to [SCALAR-PATTERN-001](../roadmap/slices/SCALAR-PATTERN-001.md); integer `Hash` conformances to [HASH-001](../roadmap/slices/HASH-001.md); i128/u128 to [SCALAR-002](../roadmap/slices/SCALAR-002.md) (parked). | decided under the owner's delegation (2026-09-24); owner notified | follow-up specs |

## 2026-09-24 iterator failure composition and adapter foundation

Ratified by the owner (not a delegate) in the conversation on 24 September
2026. IT1–IT5 settle the exact design that D6 left to ERROR-COMPOSE-001's
design gate. Together, IT1–IT10 supersede ITER-ERROR-001's strict-merge-only
rule (`MergeFailure` diagnosing distinct pairs, and the explicit `Error = E`
selection on `Map`/`Collect`), the sentence in
[generators](../language/generators.md) that excludes error unions and
inference, the non-fused Iterator paragraphs in
[iteration](../language/iteration.md) and [generators](../language/generators.md),
`yield next`, the generator plan's "recovery after failure" and "accidental
fused None" matrix cells, and the Look-only restriction on transforming
callbacks. The normative documents that state the superseded rules
([failure](../language/failure.md), [iteration](../language/iteration.md),
[generators](../language/generators.md), [grammar](../language/grammar.md),
[generics and interfaces](../language/generics-interfaces.md), and the
generator extensions in [HIR](../compiler/hir.md) and [MIR](../compiler/mir.md))
are updated by the implementing slices named in each spec, not by this entry; until those slices
land, current source and evidence keep their existing meaning.

| ID | Decision | Rationale | Status | Implementation slice |
| --- | --- | --- | --- | --- |
| IT1 | **Failure sets.** The type `A \| B`, n-ary by flattening (no variadic generics). Normalization flattens nested sets, drops `Never`, removes duplicates by type identity and orders members canonically by stable type identity; a singleton normalizes to its member and an all-`Never` set to `Never`. It generalizes today's strict `MergeFailure`: `Never/E → E` and `E/E → E` are unchanged, and two distinct types form a set instead of a diagnostic, so every program valid today keeps identical types. There is no source constructor: set values arise only from failure and are materialized into `Result[T, A \| B]` by `attempt`. `.bki` projects the canonical order; generic members normalize at instantiation; adding or removing a member in a public signature is a breaking change. | Removes the `Error: From[A], Error: From[B]` constraint pairs and the extra `Error` parameter from every adapter while keeping failure closed, nominal per member and projectable. | ratified by the owner on 24 September 2026 | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
| IT2 | **Propagation.** `E` propagates into any set containing `E` (injection). A set converts into a nominal `E` only if every member converts by identity, `Never`, or exactly one eligible direct `From`, using the existing per-member eligibility facts. A set converts into another set only if it is a subset. No chains and no `Into` search. A missing member is a diagnostic that names it, with a fix to add a derived `From` case. | Reuses the single direct `From` rule member by member; no new conversion search. | ratified by the owner on 24 September 2026 | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
| IT3 | **Handling.** `catch` and `match` select set members by type with a type-ascribed arm (`error: ParseError => …`); exhaustiveness is checked over the members. A partial `catch` narrows the set: unhandled members keep propagating and still need `try` (D1). The originating stage is not tracked; programs that need it use `MapError` or wrapper errors. | Handling stays type-directed and exhaustive; narrowing keeps D1's marker meaning. | ratified by the owner on 24 September 2026 | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
| IT4 | **Bare `fails`.** Private body-bearing functions, closures and private generators may write bare `fails`, which infers the normalized set of escaping failures (extending today's "one stable type" rule). Public, exported, bodyless, interface, trusted and foreign boundaries spell `E`, which may itself be a spelled set. Std standard: exported non-generic Std APIs spell a small nominal error; exported generic signatures may use sets computed from their type parameters. | Inference stays inside private bodies; every public boundary remains spelled and reviewable. | ratified by the owner on 24 September 2026 | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
| IT5 | **One route.** The explicit output-error selection `Map[Error = E]` and `Collect[…, Error = E]` (the gated S11 experiment) is deleted. `MapError` is the only adapter-level mapping. Adapters and terminals compute `Self.Error \| CallbackError`; `Collect` computes `Self.Error \| AllocError`. | Greenfield: one owner for adapter error mapping instead of two parallel routes. | ratified by the owner on 24 September 2026 | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
| IT6 | **Opaque adapter results.** Std adapters return `opaque Iterator[Item = …, Error = …]` with relation and execution projected, never named Std adapter structs. The implementer stays hidden, so it can later become a generator body with no API change. Requires [OPAQUE-RESULT-001](../roadmap/slices/OPAQUE-RESULT-001.md) (complete ordinary static opaque results: generic, associated-item constraints, capsules, source-free), which is also the first blocker of CORE-GENERATOR-001. | Keeps adapter implementations replaceable without public API churn. | ratified by the owner on 24 September 2026 | [OPAQUE-RESULT-001](../roadmap/slices/OPAQUE-RESULT-001.md), [ITER-ADAPT-001](../roadmap/slices/ITER-ADAPT-001.md) |
| IT7 | **Terminals.** `Fold`, `Count`, `Any`, `All`, `Find`, `Position`, `Last`, `Min`/`Max`, `Sum`. Failure is `Self.Error \| CallbackError`; they are Direct when the source is Direct (D2) and aggregate without materializing. They live in the separate slice ITER-TERMINAL-001, together with the span algorithms `Sort`/`SortBy`/`BinarySearch`. | Terminals need only IT1–IT5, not opaque results, so they land earlier than the adapters. | ratified by the owner on 24 September 2026 | [ITER-TERMINAL-001](../roadmap/slices/ITER-TERMINAL-001.md) |
| IT8 | **Generators.** The accepted design ([generators](../language/generators.md)) is kept, except that `yield next` is removed from it entirely: the fused contract (IT9) makes it unnecessary, and greenfield rules remove it. Generator-bodied Std adapters are ordinary `for`/`yield` loops with `try` where a callback fails (for example `for item in source { yield transform(take item); }`); ordinary unhandled failure terminates the generator, which is exactly the fused contract. Private generators may write bare `fails` (IT4). CORE-GENERATOR-001 becomes the first item of Era 2; it rewrites `language/generators.md` and `roadmap/generator-iterators-plan.md` (removing the `yield next` rules, the nonterminal-failure boundary, the parked-candidate abandonment for forwarded failures and the related matrix rows), and Std adapters migrate their bodies to generators then. | Generators replace adapter implementers behind the IT6 opaque results without changing public signatures; with fused iteration a plain `for`/`yield` body has the right failure behavior. | ratified by the owner on 24 September 2026 | [CORE-GENERATOR-001](../roadmap/slices/CORE-GENERATOR-001.md) |
| IT9 | **Fused iteration.** Once `Next` returns `None` or fails with `Iterator.Error`, every later `Next` returns `None`. This is part of the Iterator contract, of the same kind as the Eq laws: not a safety property, but every Std source and adapter guarantees it. `Iterator.Error` means fatal failure of the iteration; recoverable per-item errors are data, items of type `Result[T, E]` (for example `Map(\|line\| attempt ParseRecord(line))`), which consumers skip or count explicitly. | Non-fused semantics existed only to preserve earlier adapter behavior. Their one real use, recovery after a bad item, is more explicit as `Result` items, and they were the sole reason for `yield next` and for Std adapters not being plain generators. | ratified by the owner on 24 September 2026 | [ITER-ADAPT-001](../roadmap/slices/ITER-ADAPT-001.md) (contract text in `language/iteration.md`; existing `Map`/`Filter`/`MapError` become fused, done after a callback failure; fused-contract check in the adapter test kit), [CORE-GENERATOR-001](../roadmap/slices/CORE-GENERATOR-001.md) (removes `yield next`) |
| IT10 | **Consuming transform callbacks.** Transforming and accumulating callbacks receive the item by Take: `Map`, `FilterMap`, and `Fold` (accumulator and item both by Take, returning the new accumulator). Predicates observe by Look: `Filter`, `Any`, `All`, `Find`, `Position`, `TakeWhile`, `SkipWhile`. Lambda parameter modes are inferred from the expected callable type, so `\|line\| Parse(line)` needs no annotation; for Copy items nothing changes at call sites. | Mapping owned or MustDrop items to new owned values requires ownership; Look callbacks force adapters to discharge originals after the callback. The Look restriction was kept only because the older design did not widen it. | ratified by the owner on 24 September 2026 | [ITER-TERMINAL-001](../roadmap/slices/ITER-TERMINAL-001.md) (`Fold`), [ITER-ADAPT-001](../roadmap/slices/ITER-ADAPT-001.md) (`Map`, `FilterMap`); ERROR-COMPOSE-001 migrates only the error part of the signatures |

## 2026-09-24 DIAG-002 diagnostics decisions

Decided under the owner's delegation (2026-09-24) by the coordinator acting as
architect, on the DIAG-002 lane writer's recommendation; owner notified.

| ID | Decision | Status | Owner |
| --- | --- | --- | --- |
| DG1 | MIR rejections are classified by the rule that fails, not by whether the producer has a witness pair. Every user-caused MIR rule is a user diagnostic with exit code 1, anchored at the most specific span the producer knows (its point, otherwise the enclosing function), naming source entities; a rule without witness spans says so in a note. Only invariant rules are internal compiler errors (exit code 5, bug-report hint). When one function records both, the user-caused rule is reported. The families and their diagnostics are listed in [diagnostics](../compiler/diagnostics.md#mir-rejection-classification); precise witness spans for the coarse families are DIAG-003 work. | decided under the owner's delegation (2026-09-24); owner notified | [DIAG-002](../roadmap/slices/DIAG-002.md), [DIAG-003](../roadmap/slices/DIAG-003.md) |
| DG2 | A body-bearing function that invalidates a borrowed parameter through a call without declaring `invalidated_by(...)` is a compiler limitation, not a broken language rule: body-bearing contracts are inferred ([borrowing](../language/borrowing.md)), but invalidation events are not inferred yet. It is reported as `SEM353`, an Unsupported-category user diagnostic (exit code 1) that suggests pinning the invalidation; implementing the inference is DIAG-003 work. | decided under the owner's delegation (2026-09-24); owner notified | [DIAG-002](../roadmap/slices/DIAG-002.md), [DIAG-003](../roadmap/slices/DIAG-003.md) |

## 2026-09-24 generic interface methods (IFACE-GENERIC-001)

The owner delegated design decisions to the coordinator acting as architect.
These entries were decided under that delegation (2026-09-24); the owner was notified.

| ID | Decision | Status | Implementation slice |
| --- | --- | --- | --- |
| IG1 | Omitted method arguments of a generic interface method are inferred by the ordinary local application inference whatever the receiver: a concrete type, a bound type parameter (receiver or receiverless call), or a sibling in a default body. The selected slot contract, including its own bounds, is the inference template; no second inference algorithm exists. Written method arguments stay valid. Rationale: `value.Display(change writer)` must not depend on whether `value` is concrete; explicit `[W]` everywhere in Std would have to be migrated back out. | decided under the owner's delegation (2026-09-24); owner notified | [IFACE-GENERIC-001](../roadmap/slices/IFACE-GENERIC-001.md) |
| IG2 | A call through a bound uses the slot's contract: written and inferred method arguments must satisfy the slot's own bounds (SEM095 at the call), and a bound never changes which candidate is selected. A call on a concrete receiver is a static call to the selected conformance member and uses that member's own contract, which must lie within the slot's ceilings; a member that requires more than its slot or exceeds a slot ceiling is rejected. Rationale: bodyless members publish ceilings (`language/generics-interfaces.md`); a member may be tighter than its slot, and weaker `requires` bounds are the same refinement. | decided under the owner's delegation (2026-09-24); owner notified | [IFACE-GENERIC-001](../roadmap/slices/IFACE-GENERIC-001.md) |
| IG3 | Inside an interface default body, a whole `Self` projection written in the body and the same whole projection in a sibling member's contract are one type: a sibling's `fails Self.Error` propagates into the default by identity, and a whole `Self.Item` argument or result flows unchanged. A nested projection such as `Wrap[Self.Item]` is not yet unified and is rejected with a user diagnostic, never miscompiled. Rationale: the default body is the interface's own contract; the nested case needs one representation at the default-template owner. | decided under the owner's delegation (2026-09-24); owner notified | [IFACE-GENERIC-001](../roadmap/slices/IFACE-GENERIC-001.md); nested projections: [DEFAULT-SELF-REPR-001](../roadmap/slices/DEFAULT-SELF-REPR-001.md) |
| IG4 | (IG4' as refined; replaces the original IG4, which would have rejected every default body on a method-generic slot and broken Std's `Iterator` adapters.) A conformance member, explicit or auto-bound inherent, that overrides the default body of a method-generic interface method is rejected at that member (SEM380, not yet supported). Defaults themselves stay. This is an implementation restriction, not a language change: a bound call binds a method-generic default directly, so an override would be bypassed; with no override possible, that route is always the correct dispatch. Rationale: remove the unsound route without breaking `Iterator.Map`/`Filter`/`MapError`/`Collect`. | decided under the owner's delegation (2026-09-24); owner notified | [IFACE-GENERIC-001](../roadmap/slices/IFACE-GENERIC-001.md); lifted by [IFACE-GENERIC-DEFAULT-001](../roadmap/slices/IFACE-GENERIC-DEFAULT-001.md) |
| IG5 | A conformance member fulfills a generic interface method by binding the slot's method parameters by position: equal arity and kinds, names may differ, and the member may require less of them than the slot grants but not more. Rationale: ordinary alpha-equivalence of generic signatures under the interface callable ceiling already stated in `language/generics-interfaces.md`. | decided under the owner's delegation (2026-09-24); owner notified | [IFACE-GENERIC-001](../roadmap/slices/IFACE-GENERIC-001.md) |

## 2026-09-24 MODULES-001 design gates

The owner delegated these design decisions to the coordinator acting as architect.
Recorded by the L1 lane writer while implementing
[MODULES-001](../roadmap/slices/MODULES-001.md); normative text lives in
[modules and packages](../language/modules-packages.md).

| ID | Decision | Status | Implementation slice |
| --- | --- | --- | --- |
| M1 | Module names are declared and authoritative, never derived from the file path. Every member file starts with `module <Dotted.Name>;`; its path and file name do not constrain it. A dotted prefix confers no parent/child visibility; `internal` is the only package-wide visibility. Rationale: this is how every package already names its module (`lib/Std.Kernel/src/kernel.buk` declares `module Std.Kernel;`), and renaming a file never renames a module. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| M2 | Module names are unique per package after target selection. A module's identity is (package identity, module name). Two selected files that declare the same module name are rejected with a diagnostic naming both files; target-specific files may declare the same module for different targets (`Std.Platform`'s `windows.buk` and `linux.buk`). An import resolves a module path exactly, among the current package's modules and its direct dependencies' exported modules; ambiguity is an error. A dependency module without exports is resolved only when nothing else has its path, so the import reports its names as internal to that dependency. One path-to-owner table serves both the ambiguity check and the routing of imports to dependencies. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| M3 | Import cycles are allowed inside a package: declarations are collected package-wide before any body is bound, so a package is one module graph. Cycles among constants or type definitions are still reported by their existing owners (constant evaluation, recursive layout). The package dependency graph stays a DAG. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| M4 | The manifest has one spelling for target-specific sources: `[source.targets."<triple>"] paths = [ ... ]` replaces `path`. A file listed for any target belongs only to the targets that list it; unlisted files are shared. Every manifest migrates and the `path` field is deleted. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| M5 | The executable `entry` file holds `Main`; its module name is free (conventionally `Main`). Other files are ordinary member modules. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| M6 | Visibility: the default is module-private, which is file-private because a file is one module; `internal` is package-wide; `export` is projected through `.bki` with module-qualified identities. A private or internal violation names both files. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| MD1 | One owner for "the module of a declaration": the member module extents in the syntax tree (`PackageModules`). The binder records every declaration's module once (`BoundModule.Modules`): top-level declarations their declaring module, conformance members their conformance's, inherent members their owner type's, interface default templates their interface's, generative domains the module of the function whose body allocates them. Projection identities, capsule verification and authority requests read that record or that owner; a missing record is an invariant failure, never a primary-module guess. Structural tuples and compiler-synthesized declarations without a source extent (default-noop conformances and their witnesses, builtin application, view and obligation definitions) record the package's primary module (the entry member of an executable, otherwise the first member in ordinal path order). | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| MD2 | Authority is per exact module. `raw_ffi_modules` requests RawFfi for each listed member module whichever module is primary, and a raw FFI import needs the importing module's authority; trusted and canonical requests name each declaration's own module. The resolved-authority identity uses the package source identity (`PackageSources.identity`). | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| MD3 | No range-0 guessing in a multi-module package: the producer of a package-level diagnostic marks it as such by giving it no file and no range, and it is reported against the package manifest; a diagnostic with a range is always localized to the member that contains it, including a zero-width range at the start of the first member. Declarations without source carry the named `SyntheticOrigin`, which is never a diagnostic location: producers anchor at the real use or declaration (type normalization failures at the type syntax being resolved, interface applications at the member name) or report package-level, and an architecture test rejects any literal zero range or fallback to the synthetic origin. Body-level normalization sites and the remaining location cells are owned by [MODULES-003](../roadmap/slices/MODULES-003.md). Entry, import-conflict and RawFfi-import diagnostics carry precise anchors (the entry module header, the import member with the conflicting declaration as a related span, the importing `import`). | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| MD4 | Semantic reports (`bukc facts`) name each diagnostic's and fix's member file (`file`), with ranges local to that file and each fix fingerprinted by its own file; the report fingerprint covers the package. | decided under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
| M7 | Bounded first delivery, relaxable later without breaking programs: (1) a package is one top-level declaration namespace, so two modules of one package cannot declare the same top-level name (module privacy and per-module imports still apply); (2) module attributes and `extern` declarations stay in single-module packages. Rationale: the package is bound as one unit and its lower phases key declarations by name; [MODULES-002](../roadmap/slices/MODULES-002.md) owns both relaxations. | accepted as a bounded delivery by the coordinator under the owner's delegation (2026-09-24); owner notified | [MODULES-001](../roadmap/slices/MODULES-001.md) |
