# BORROW-CLOSEOUT-002 member C5: completion matrix

Member C5 (callable environment facts; design `../designs/c5-callable-env-facts.md`, coordinator rulings
CO-R9 and CO-R36). Writer C5-1, branch `slice/borrow-closeout-002-c5-001`, base `8e75e18f4` (MERGE-BASE of
the integration at `f5961acdb`). CO-INT applies the census rows below.

| Row / item | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| (a) local: rev-exits-bpr256 r1 F2 z10, z10b, z11 (BP-R256 exits record) | closed: accepted, runs 42 (oracle); write-while-live twins SEM202 | `BorrowCalls.closureEnvironmentCaptures` (new, one owner), read by `BorrowCalls.valueBoundaryAt` (the environment argument of a call through a callable; replaces `borrowedCapturePlaces`) and `BorrowForwarding.storesBorrowedResult` (a stored or passed call result) | `tests/corpus/run/borrow-closeout-c5/env-backing-*.buk` (9), `tests/corpus/fail/borrow-closeout-c5/env-backing-*.buk` (12) | see (a) local below |
| (a) unknown origin (helper invoking a Look callable parameter) | closed: accepted, runs 42 (oracle); twins rejected | `BorrowForwarding.referentPlace`, `storesBorrowedResult` (callee: a callable parameter's loan is its environment, retained as `backed_by(l, f)`); `RetainedDependencies.EnvironmentPlace` issued by `BorrowIssue.callRetentions` and checked by `BorrowForwarding.environmentEscape` (caller: the callable's own loans, frame environment included, are replaced by its creation-site backing, only when the target cannot hold the callable and the creation resolves) | `tests/corpus/{run,fail}/borrow-closeout-c5/env-backing-helper-*.buk` (7 run, 9 fail), `tests/Buk.Tests/CallableEnvironmentTests.fs` (source-free pair) | corpus + CallableIdentity + CallableEnvironment under shadow-assert 6000/6000, PASS stamp (`.buk/test-results/85c82092202e4ae79f914560ed91e6c4/`) |
| soundness/callable-stated-environment-retention-not-carried (CO-R41 interim) | closed fail-closed: refused (SEM311 at the type, BKI223 at import) until (b) | `SignatureBinding` retention rule; `Projection.relationSignatureMismatch` (callable types) | `tests/corpus/fail/borrow-closeout-c5/env-retention-*.buk` (4) | before: oracle exit 7 on integration 395fa68b9; after: SEM311; focused 1027/1027 under shadow-assert (`.buk/test-results/b0e1031d83a34ac8b414366713660287/`); BKI223 path has no forged-bundle test yet |
| (b) `backed_by(self, x)` on `func change` (backlog/FR-05) | open | | | |
| (c) `backed_by(result\|failure, self)` on `func take` (backlog/FR-06) | open | | | |
| (d) FR1 failure facts on callable types (backlog/IE-40) | open | | | |

## (a) local: callable-value backing at creation

- Invariant: a callable value's environment is backed by the union of what its captures hold. A Look or
  Change capture contributes its place. A by-value borrow leaf (span or view) contributes its own backing.
  Any other by-value capture is owned storage that only the environment backs. Such an environment, or a
  callable whose creating literal is not known, keeps naming the callable value (unchanged behaviour).
- Known creation (CO-R36): the literal itself, or an immutable (`let`) local whose single initializer chain
  reaches a literal. A `var` callable is never resolved, even one that is never reassigned (named precision
  limit; z10 written with `var f` stays SEM351). Neither is a callable read from a field, nor a callable
  passed by `change`.
- Before (base binary): z10 `SEM351 @ 11:91`, z10b `SEM351` (frame environment), z11 `SEM351 @ 12:77`,
  under the same probe text as the pins.
- After, with an oracle build (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`) for each run case:
  - Run 42: z10, z10b, z11, the copied callable local, the captured local view, the by-value view in Main,
    and the CO-R36 companions (reassigned var, change-passed callable, overwritten field callable).
  - SEM202 twins (write while the result lives): z10, z10b, z11, main-view, reassigned var (second
    closure's source), change-passed callable, overwritten field callable.
  - SEM351 twins: local view escape, Look-captured local array, copied array (`[copy arr, copy s]`),
    copied view struct with an owned field, and a reassigned callable.
- Corpus (all cases) under `BUK_VERIFY=shadow-assert`: 5975/5975 passed
  (`.buk/test-results/1ab66651462e4a119ee854f54c1ab23c/k3nig_NULLPTRXDE_2026-10-23_16_36_37_net10.0.trx`). The harness
  issued no evidence stamp because documents (this matrix, `language/callables.md`, the decision log) were edited
  during the run. No compiler or test input changed.
- Language and records: `language/callables.md` "Borrowed callable results" (environment-backed results), decision CENV1.
