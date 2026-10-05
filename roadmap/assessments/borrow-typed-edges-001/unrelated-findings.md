# Boundaries outside BORROW-TYPED-EDGES-001

- Scope.Spawn's generic W permission: transferring a MustDrop resource into
  the captured work environment is rejected with SEM095. Owner: Runtime Scope
  public generic contract, BF-G3 consumer qualification (P3). Reproducer: the
  retained early `typed-scope-*` native artifacts call `Work(take resource)`
  inside Spawn. The tested supported form creates its resource inside Work;
  no permission is widened here.
- Library callable symbols: adding non-generic Left/Right callable producers
  to a source-present/published consumer can produce duplicate
  `buk_callable_1` (LNK006). Owner: LlvmCallables link identity (P2), explicitly
  excluded by prompt 3. Generic published bodies avoid library-owned adapter
  emission and cover the in-scope contract. The failed temporary packages are
  retained under the early test result's diagnostic paths.

- Parallel copied native-package grant requests can cross-contaminate requested
  root names (`resolved authority package was not requested`). Owner: compiler
  service resolved-authority request lifetime / BorrowMatrixEngine isolation
  (P2 tooling). Reproducer: the nine distinct root packages in the preserved
  `counter-inputs`, combined with Jobs=8. Every same-source candidate succeeds
  in its own Jobs=1 process. Raw parallel failures are retained; the final
  2,903-case store and 3,087-case source comparison have no such tool errors.
  No runner redesign or compiler authority change is included in this slice.
