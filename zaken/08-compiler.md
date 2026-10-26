# 08 — Compiler, `.zki` interfaces, and agent tooling

Buk's compiler lessons, inverted ([01-diagnosis.md](01-diagnosis.md) §3):
**one IR, verify by construction, content identities, no re-derivation
of spelled contracts, diagnostics as a product surface.**

## 1. Pipeline

```text
source ─▶ parse (error-recovering, full-fidelity tree)
       ─▶ resolve + typecheck (query DB; per-module, demand-driven)
       ─▶ comptime eval (the one MIR interpreter)
       ─▶ MIR (single, typed; borrow check runs here, on CFGs)
       ─▶ mono + cleanup planning (defer/onfail/reclaim as MIR facts)
       ─▶ LLVM   (release)        ─▶ .zki projection (any check/build)
       ─▶ Cranelift [E2, fast dev builds]
```

- **Full-fidelity syntax tree** from the start (Roslyn/rust-analyzer
  lesson, inverted): comments and trivia survive, so `fmt`, fixes and
  the LSP never re-parse differently. One parser, used by compiler,
  LSP, `expand`, `fmt` and doc-tests. Parser drift between tools is
  thereby unrepresentable.
- **One MIR, typed by construction.** Buk needed paranoid re-verifiers
  because later phases could break earlier invariants; Zaken's MIR
  constructors refuse ill-typed shapes, and verification is (a) debug
  assertions always on in compiler CI, (b) an audit pass available as
  `--verify=paranoid` for compiler development — never a tax on user
  builds, never a second semantic definition.
- **Borrow check on MIR CFGs**, Buk's architecture (least fixed
  point over loans/origins), with Buk's witnesses preserved as
  first-class products (§5).
- **Query DB, demand-driven** (rustc/Salsa-shaped, deliberately
  smaller): the unit is the module-item; identities are content
  hashes of canonical forms — never allocation order across a
  boundary. Buk's replay/identity economy exists because identities
  were positional; content identity deletes that subsystem.

## 2. Implementation language: Zig, with an E0 bake-off gate

| Candidate | For | Against | Verdict |
| --- | --- | --- | --- |
| **Zig** | simple, explicit, fast builds; arenas/indices natural for IRs; C interop for LLVM; single binary; its own comptime ethos matches Zaken's | young std; agents write less of it (mitigated: it is small and regular) | **primary** |
| Rust | best ecosystem; agents fluent | borrow checker fights graph/arena compiler structures (rustc's own workaround patterns are a literature); slow iteration — the exact complaint about Buk, transplanted | fallback if E0 fails |
| Go | fastest agent iteration; great tooling | GC pauses in a latency-gated checker; no sum types → stringly IR code; weak enums | rejected |
| F#/.NET (Buk today) | proven by Buk | measured friction: explicit compile order, headers, reflection bans, ReadyToRun pack machinery (`development/fsharp-code-standards.md`) | rejected |
| Zaken itself | dogfooding | bootstrap ordering; std/compiler co-evolution chaos in E1 | self-host gate in E3, not E1 |

**E0 gate (before Era 1 commits):** implement the same slice —
lexer, parser, resolver, checker skeleton, MIR skeleton, one borrow
fixture set — in Zig (2 weeks timeboxed) and score against written
criteria (build from clean < 60 s, check latency on a generated 50k
module, agent task success on 10 canned compiler chores). If Zig
fails, fall back to Rust with the same slice. The gate is measured,
not vibes — and whichever wins, the *language design does not change*,
because semantics are defined on values and MIR, not on host idioms.

Self-host criterion (E3): the Zaken compiler's checker is rewritten
in Zaken only when (a) std E2 is done, (b) the port is differential-
tested against the Zig original, and (c) build time does not regress.
Until then, "written in Zig" is a feature: the bootstrap chain is
`zig cc` + LLVM, both single downloads.

## 3. `.zki`: the interface file (Buk `.bki`, second iteration)

Buk proved the concept ([compiler/projection-interface.md](../compiler/projection-interface.md)):
publish finite facts, never proof traces. Zaken keeps the concept,
cuts the surface:

- Signed manifest + lazily-loaded hash sections; canonical bytes =
  package identity (content addressing end-to-end).
- Contents: declarations with **spelled contracts** (types, `fails`
  sets, the ≤ 7 borrow facts, cost facts), error code tables, layout
  commitments, and *verified generic/meta capsules* (checked MIR for
  generic bodies — owner-shared, never copied, Buk BKI243 rule).
- Hostile-input verification on load: a `.zki` is untrusted input to
  every consumer; consumer checks are named diagnostics, not crashes
  (Buk's BKI253/255 pattern, generalized from day one).
- No loan/origin/point identities ever project (Buk's rule). Proofs
  are recomputed from facts at the consumer, or the fact is rejected.
- `zaken api-diff a.zki b.zki` is a shipped, boring, fast tool — the
  foundation of semver enforcement and of agent impact analysis.

## 4. Budgets and performance gates (frozen before breadth, P8)

| Gate | E1 target (measured on CI hardware, published) |
| --- | --- |
| `zaken check` after 1-line edit, 50k-line package | < 1 s |
| `zaken check` cold, 50k-line package | < 8 s |
| `zaken build` hello-CLI, cached deps | < 2 s |
| hello-CLI binary size (release, stripped) | ≤ 300 KB |
| comptime: CRC table + 3 derives over 200 types | < 1 s total |
| full repo test suite | < 10 min, sharded, affected-only inner loop < 60 s |

Missing a gate freezes feature work (P8). Targets are deliberately
Buk's missed GT numbers, restated as *entry conditions* instead of
carried aspirations.

## 5. Agent tooling contract (the actual headline feature)

Every command speaks `--json` with a versioned schema; the human
rendering is a *view* of the same structure, so the two can never
disagree:

- `zaken check|build|run|test|fmt|expand|explain|api-diff|audit|graph`
- **Diagnostics:** stable code, severity, primary span + labeled
  secondary spans, *witness* object (loan graph, failure path,
  suspension chain, expansion origin), and ranked fixes as concrete
  text edits with preconditions. A fix the compiler cannot apply
  itself is not offered in JSON mode. Fix application is convergent:
  applying the top fix never re-raises the same code at the same span.
- **Facts API** (same schema over LSP): borrow loans/live ranges,
  failure sites and sets, may-suspend/may-block leaves, allocation
  sites, concurrency map (scopes, channels), meta expansion tree,
  unsafe index. Agents plan from facts instead of grepping prose.
- **`zaken explain <code|fn|error>`**: the long-form text lives with
  the definition (error variants, diagnostics), so help and
  implementation cannot drift.
- **LSP = the query DB**, one implementation from E1 (hover,
  diagnostics, fixes, expansion peek). Editors are not the product;
  the facts are.
- **Determinism for agents:** seeded scheduling in tests, stable
  diagnostic ordering, byte-identical JSON for identical inputs.
  An agent can open an issue with a seed and a JSON blob, and a
  maintainer (or another agent) can reproduce it exactly.

## 6. Testing the compiler

- Corpus-first, file-based cases (run / check / compile-fail with
  expected codes *and* expected fix results) — Buk's corpus discipline
  kept, fix-result assertions added.
- Borrow fixture matrix generated over the loan/escape lattice
  (Buk's generator direction) with a native memory-error oracle
  (sanitizer/valgrind lanes) as the soundness net.
- Differential meta tests: every derive against handwritten impls;
  every expansion golden-filed.
- Fuzz: parser (arbitrary bytes → never crash), `.zki` loader
  (hostile sections), borrow program fuzzer with oracle comparison.
- Agent regression suite `[E2]`: canned broken programs; score =
  fraction an agent fixes to green using only `--json` + `explain`
  within N rounds. This number is published per release. It is how
  "agent-first" stays a measurement instead of a slogan.
