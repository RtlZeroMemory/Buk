# BORROW-CLOSEOUT-002 member C11: completion matrix

Member C11 (CLOSEOUT-NEXT3): four pre-existing, fail-closed internal errors. Writer C11-1, branch
`slice/borrow-closeout-002-c11-002`, base `3cf422e1c`. Rows are applied to the census by CO-INT.

| Row | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| `internal-error/closure-env-associated-constraint-HIR023` | closed: located rejection (SEM351) for the probe; valid twins run 42 | `DeclarationCompletion.allocateClosureEnvironment`: the environment template is closed under the enclosing constraints and carries them, substituted | `tests/corpus/fail/closeout-c11/closure-env-associated-lend-store.buk`, `tests/corpus/run/closeout-c11/closure-env-associated-item-capture.buk`, `tests/corpus/run/closeout-c11/closure-env-constraint-chain.buk` | see HIR023 below |
| `internal-error/binder-parallel-replay-duplicate-type` | open | | | |
| `internal-error/opaque-mutview-take-store-MIR056` | open | | | |
| `internal-error/gi02-match-move-out-of-look-MIR032` | open | | | |

## HIR023 (CLOSURE-ENV-CONSTRAINTS-001)

- Invariant: a closure environment template carries every enclosing constraint whose subject mentions
  one of its parameters, and its parameters are closed under those constraints' arguments, so every
  associated projection it names (`I.Item`) has its proving constraint in the template's own scope.
- Before the fix (base `3cf422e1c` binary): the census probe and
  `run/closeout-c11/closure-env-associated-item-capture.buk` fail with `infrastructure: ConsumerVerification
  HIR023 invalid generic type application metadata: associated constraint ...` (exit 2).
- After: the probe gives `SEM351 @ 30:115` (the store, the closure-free lend-mutate verdict) in Production
  and under `BUK_VERIFY=shadow-assert`; both run twins build and run 42 in Production, shadow-assert and an
  oracle build (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`).
- The constraint-chain twin (`U: From[I.Item]`, capturing only `U` values) also ran 42 with the closure
  disabled: no current verifier observes a template constraint that names a parameter outside its template,
  so it pins the chained shape positively; the closure is the well-formedness rule, not a verdict change.
- Corpus under `BUK_VERIFY=shadow-assert`: `DisplayName~closeout-c11` 8/8 passed
  (`.buk/test-results/88b9e22b746141c291145f5c0a65ce6b/k3nig_NULLPTRXDE_2026-10-23_09_40_03_net10.0.trx`);
  `DisplayName~closure|callable|thunk` 1614/1614 passed
  (`.buk/test-results/c140c2907e114a508bc844e25f05829b/k3nig_NULLPTRXDE_2026-10-23_09_40_44_net10.0.trx`).
