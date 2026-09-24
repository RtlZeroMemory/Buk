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
| D6 | Adapter error composition should not require `Error: From[A], Error: From[B]` constraint pairs on every adapter. Direction: inferred error sets for private and generic adapter bodies; a standard two-error failure union is the fallback. The exact design is settled inside the slice's design gate. | ratified direction | [ERROR-COMPOSE-001](../roadmap/slices/ERROR-COMPOSE-001.md) |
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
