# EXEC-ERGO-001: `await` only where suspension is possible

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | none (after TRY-MARKER-001 in lane order to avoid double migration churn) |
| Unblocks | ITER-ADAPT-001 ergonomics, synchronous iterator code without `await` |
| Decisions | D2 |
| Profile | stdlib-core |
| Status | landed (PR70, bundle ERROR-COMPOSE-001, with the [ERA1 integration](ERA1-INTEGRATION-001.md)) |

## Goal

Synchronous code never writes `await`. Today this is required:

```text
SEM230 call to 'function#101' has Selectable execution and requires source await
SEM230 call to 'Run' has Selectable execution and requires source await
```

That is the output after removing `await` from the fully Direct
`Counter → Map → Filter → Collect` fixture
(`tests/fixtures/native-spine/s18-o2/iterator-filter-map-fold`). `Iterator.Next`
is declared `suspends` (Selectable), so every generic consumer is treated as a
possible suspension site. The requirement also propagates up to callers such as
`Run` and `Main`.

## Semantics (normative after this slice)

- At a call site, the binder resolves the callee's execution for the concrete
  arguments available at binding time. If it is Direct, the call is not a
  suspension site and `await` is not written. A redundant `await` is a
  canonical-fix warning, not an error.
- An inferred-Selectable body whose every call is statically Direct for its
  concrete instantiation is Direct for that caller. Specialization already erases
  Direct machinery; this makes the source agree with it.
- Generic code over a type parameter `I: Iterator` still writes `await` where
  `I.Next` is unresolved (Selectable). That is the honest case.

## Scope

- Execution resolution for concrete instantiations in the binder.
- Rewrite the SEM230 diagnostic to name the callee (fixing the `function#101`
  leak) and to explain why the call may suspend.
- The canonical-fix warning for redundant `await`.
- Remove unneeded `await` from first-party Buk: the fixtures, `lib/`
  concrete-type uses, and tests.

## Out of scope

Changing the one Iterator protocol. Runtime changes.

## Design notes and known code sites

- Execution inference: `src/Buk.Semantics/Binding/FunctionSummaries.fs` and the
  SEM230 site in the binder. The MIR async pass is `src/Buk.Mir/MirAsync.fs`;
  specialization already computes the Direct selection. Reuse that selection
  logic instead of duplicating it.
- Public contracts: a body's *published* execution class must stay stable across
  edits (`language/evolution.md`). Caller-side elision uses the callee's selected
  execution for the concrete instantiation, not a change to the callee's public
  contract.

## Acceptance

- The Direct iterator pipeline compiles without `await` and produces the same
  executable behavior.
- A suspending iterator still requires `await` (and `await for`).
- A generic function over `I: Iterator` still requires `await`.
- Redundant `await` gives a warning with a fix.
- Source-free consumers see the same result.

## Tests

Corpus run cases (no-await pipeline), fail cases (missing `await` on a genuinely
suspending call), warning snapshot.

## Documents and ledgers to update

`language/async-execution.md` (the await rule), `language/iteration.md`,
`AI.md`, `language/normal-buk.md`, and a new row in
`status/language-capabilities.json` (implemented with evidence tests when this
slice lands; the language documents gate the new rule on that row). It landed as
`lang.execution-ergonomics`; this spec called it `lang.await-elision` at design
time (ERA1 final review s4-F6).

## Flagship use

Iterator pipelines in the flagship without `await`.
