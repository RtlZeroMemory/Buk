# EXIT-CLEANUP-001: a cleanup observes the edge that runs it

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (language semantics of cleanup; MIR phase contracts; the ABI of cleanup functions; projection; an authenticated Kernel identity) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; OWNER-FACTS-001 (lane order: this slice extends the conditional `@cleanup` and release paths it adds, and both edit `DeclarationContracts.validCleanupContract`); STD-CORE-001, landed before phase S2 (the `@test` substrate the UNIT rows use) |
| Unblocks | STD-SYSTEM-001 M3 (lock guards poison on the Panic edge); ASYNC-WAITABLES-001 (the Runtime mutex poisons the same way) |
| Decisions | SR29 (this slice); SR20 (poison and Repair keep their meaning); AT4 (one-shot callbacks); MP1; BF-G3 (cleanup templates); SR4 and SK2 (authenticated declarations stay in the Kernel root) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3); the plan schedules this slice in phase S2 |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

A `@cleanup` method may declare a compiler-supplied parameter
`exit: CleanupExit`. The compiler passes the exit of the edge on which it runs
the cleanup's registration. The parameter is not part of the call surface:
- an explicit call is the Normal edge;
- projection shows `Release(take self)`.

Lock guards use it to poison on the Panic edge only.

## Why now

- **Guards cannot poison.** synchronization.md says that Panic during exclusive
  mutation sets poison while ownership is held, and then the guard's release
  runs. Today Std.Sync does this in source, in `lib/Std.Sync/src/sync.buk`:
  - `WithLock` sets `Poisoned = true` before the callback and clears it after
    the callback returns through `attempt`, while a `defer` unlocks. That costs
    two writes per lock.
  - The advanced `Lock()` guard never poisons. `MutexGuard.Release`
    (`@trusted(lock-guard-release)`) only unlocks.
  - No compiler code sets poison on a Panic edge.

  SR20's inline locks need the guard's cleanup to know the edge.
- **A cleanup cannot learn its edge.**
  - `DeclarationContracts.validCleanupContract` requires
    `Parameters.IsEmpty` (SEM163).
  - `MirRunCleanups of CleanupId list` carries IDs only.
  - `MirTransforms.expandDefers` turns each action into
    `MirCall(target, [owner])` and drains the whole stack inside the `MirFail`
    and `MirPanic` blocks.
  - Cancellation plans (`MirCancellationPlan`) run their actions in
    `LlvmAsyncFunctions.emitCancellationFunctions`.
  - About a dozen sites assume exactly one parameter (Scope 5).
- **Explicit calls must not forge Panic.** With an ordinary second parameter,
  `guard.Release()` would have to pass an exit and could pass `.Panic` (API
  finding D1). SR29 makes the exit compiler-supplied.
- **It is a multi-phase change** (compiler finding F15), so it gets its own
  slice and design gate.

## Design gate

The two choices below fix public semantics, so they wait for explicit owner
ratification.

**1. Which exits are distinct, and how async cancellation maps.**

Exits that run cleanup today:
- scope end, return, break and continue, through `runDefers` and
  `MirRunCleanups`;
- typed failure, in `MirFail` blocks;
- Panic, in dedicated `MirPanic` blocks;
- cancellation, through the await and invoke cancellation plans, after exit
  drain (runtime-machinery §7).

Trap (`MirTrap`) and process exit run no cleanup.

| Option | Cases | Meaning |
| --- | --- | --- |
| A | `Normal`, `Panic` | Panic is the Panic edge. Normal is every other edge, including typed failure and cancellation, and every explicit call. |
| B | `Normal`, `Panic`, `Cancel` | As A, but a cancellation plan passes Cancel. |
| C | `Normal`, `Failure`, `Panic`, `Cancel` | Every edge kind (the first draft of STD-SYSTEM-001). |

Recommended default: A.
- **Poison needs exactly "Panic or not".**
  - Typed failure does not poison (synchronization.md).
  - Cancellation cannot interrupt an exclusive section. It is observed only at
    suspension points (async-execution.md). A Std.Sync guard is NoSuspend, so
    it is never live at one. A Runtime mutex action cannot await (AT4), and
    cancellation is observed only before its grant commits (runtime-async.md).
- **Failure and Cancel cases invite success-dependent cleanup**, such as
  committing on Normal. ownership.md forbids that: cleanup is the
  abandonment-safe fallback, and Finish and Commit are explicit consuming
  operations.
- **Cost.** A Cancel case added later breaks exhaustive matches over
  `CleanupExit`. Std therefore tests `exit is .Panic`, and a new case needs an
  owner decision.

How async cancellation maps under A:
- A frame cancelled at an await first drains its pending operations, then runs
  its cancellation plan. Each exit-observing cleanup in the plan gets Normal.
- A child's Panic that `completeAsync` redirects to a parent that is already
  cancelling runs the parent's cancellation plan, also with Normal.
- A Panic inside a suspending frame runs that frame's panic block with Panic,
  then completes with the panic tag.
- Shield, `WithDeadline` and the exit drain are unchanged.

Under B, the same plans pass Cancel instead. B fits if the owner wants
cancellation observable even though no planned consumer reads it.

**2. Declaration form.**

| Option | Form |
| --- | --- |
| (i) | A declared second parameter, `@cleanup func Release(take self, exit: CleanupExit)`. No call site may supply it. |
| (ii) | An intrinsic `CleanupExit.Current()`, valid only directly in a cleanup body. |

Recommended default: (i). The form is visible in the declaration, there is no
ambient value, and the ABI follows from the signature without reading the body.

## Scope

1. **`CleanupExit`** in the Std.Kernel root. It is not a prelude name.

   ```buk
   export enum CleanupExit { Normal, Panic }
   ```

   - It is authenticated by an `AuthenticatedTypeIdentity` row in `Builtins.fs`
     (`CleanupExitType`, `"Buk.Std.Kernel"`, `"Std.Kernel"`, `"CleanupExit"`)
     with an `AuthenticatedEnum` shape and exact cases.
   - `ProjectionIndexVerify.validAuthenticatedTypeShape` checks it.
   - HIR and MIR map a constant's case index to an exit, as `orderValue` maps
     the atomic orders.
   - A same-shaped enum in another module has no meaning.
2. **Declaration.**
   - `validCleanupContract` admits no parameter, or exactly one Look parameter
     of the authenticated `CleanupExit` type, with no default value. Anything
     else stays SEM163.
   - The function records `ObservesExit` beside `IsCleanup`: `FunctionHeader`,
     `BoundFunction`, `HirBody`, `HirImportedFunction`, the MIR function records,
     and projection's `FunctionContract` and `GenericDefinition`.
   - In the body, `exit` is an ordinary Copy binding.
   - SEM168 (`FunctionSummaries.cleanupActionSafe`) is unchanged.
3. **Call surface.**
   - An explicit call names no exit: `guard.Release();`. The binder supplies
     `CleanupExit.Normal` as a hidden argument, and `ArgumentBinding.pass` still
     disarms the `use`.
   - A call that writes an exit argument, positional or named, is rejected by a
     new located SEM diagnostic.
   - Every compiler-generated call outside the registration stack passes
     Normal:
     - `MirLowering`'s `addCaseCleanup`;
     - `LlvmCleanup.dischargeOwnedValue`;
     - `LlvmCallables.emitClosureCleanup`;
     - the StorageReclaim release of OWNER-FACTS-001.

     Discharge policies are ordinary code, so their calls are explicit and pass
     Normal.
   - Consequence (SR29): a cleanup that disposes of a nested owner by an
     explicit call passes Normal to it. Only the registration an edge reaches
     observes that edge. Std's guards are registered directly with `use`, so
     poisoning holds for both the paved and the advanced lock APIs.
4. **Lowering by position.**
   - `MirRunCleanups` stays the normal-exit form: only `runDefers` emits it, for
     fallthrough, return, break and continue. It therefore needs no edge kind.
   - `MirTransforms.expandDefers` chooses each expanded call's exit from where
     it drains:

     | Drain site | Exit |
     | --- | --- |
     | `MirRunCleanups` | Normal |
     | a `MirFail` block | Normal |
     | a dedicated `MirPanic` block | Panic |
     | an await or invoke cancellation snapshot (`MirCancellationSnapshot`) | per gate 1 (Normal under A) |

   - `emitCleanup` appends the exit constant as a second argument for
     `MirStaticCleanup` and `MirStaticPlaceCleanup` targets that observe exit.
     Intrinsic, callable and deferred actions are unchanged.
   - Cancellation plans carry the exit: `MirAsync.plan` keeps it in
     `MirAwaitPoint.Cancellation` and `InvokeCancellation`, and
     `LlvmAsyncFunctions.emitCancellationFunctions` (`emitAction`) passes it.
5. **Verification and the one-parameter sites.**
   - `MirFlowVerification.panicContinuation` and
     `validExpandedCleanupInstruction`: in a dedicated panic block, a call to an
     exit-observing cleanup carries exactly the Panic constant.
   - MIR053 (invalid cleanup function) admits the two-parameter form.
   - `MirCleanupVerification.verifyCleanupFlow`: a call to an exit-observing
     cleanup outside a panic continuation or a cancellation plan passes Normal.
     The Panic constant anywhere else is a new MIR diagnostic.
   - `MirAsync`'s `cancellationPlansValid` checks a plan's exit.
   - These sites accept the two-parameter form:
     - `HirOwnershipVerification.verifyBody` (HIR007) and `cleanupReceiver`;
     - `HirTypes.checkTransfers`;
     - `HirCallContracts.importedCleanupWithFacts`;
     - `MirFacts.importedCleanup`.

     The synthesized cleanups of `StorageBinding.collectionCleanup` keep one
     parameter.
6. **ABI and LLVM.**
   - The exit is a trailing internal-ABI parameter after `self`, carried as the
     enum's integer representation.
   - `LlvmDeclarations.declareFunctions` declares it only for exit-observing
     cleanups, so every other cleanup keeps its signature.
   - Explicit calls and expansions pass a constant, which inlining folds.
   - Panic stays the hidden exit tag (`CodegenModel.PlannedFunctionExit.PanicTag`).
     No unwinding or landing pad is added.
7. **Projection.**
   - `FunctionContract` and `GenericDefinition` carry `ObservesExit`.
     `Parameters` stays `[self]`, the call surface.
   - `ProjectionEncoding.encodeDeclarations`, `encodeGenericDefinition` and their
     decoders carry the flag.
   - `ProjectionIndexVerify.cleanupValid`: the flag requires `IsCleanup`, the
     authenticated CleanupExit identity and the rest of today's cleanup contract.
   - `ProjectionConformanceVerify.genericDefinitionMatchesDeclaration` compares
     the flag.
   - `ProjectionApiDiff.semanticDiff` reports a change of the flag as an ABI
     change, not a source change.
   - `ProjectionPresentation.synthesizeDeclaration` prints
     `@cleanup export func Release(take self);`.
   - `ProjectionGenericBody` and `ProjectionRehydration` carry the exit binding
     of a capsule's cleanup body.
   - A source-free consumer's `use` of an imported exit-observing type passes
     the edge's exit. A `.bki` whose flag disagrees with its capsule, its
     cleanup shape or the authenticated identity is rejected by
     `ProjectionIndexVerify`; any other edit fails bundle authentication
     (`ProjectionBundle.authenticate`).
8. **Inventory.** `Buk.Std.Kernel/Std.Kernel/type/CleanupExit` joins the
   `semantic-support-types` family with hostile evidence: lookalike, HIR, MIR
   and projection forgery, and registry governance.

## Out of scope

- Std.Sync guards, poison and Repair (STD-SYSTEM-001 M3); the Runtime mutex
  (ASYNC-WAITABLES-001); deleting the seven lock roles (STD-SYSTEM-001 M3).
- Exit observation in `defer` actions, Discharge policies, callable environments
  and StorageReclaim.
- Forwarding an exit to a nested cleanup through an explicit call. SR29 makes
  every explicit call Normal; changing that needs an owner decision.
- Trap and process exit, which run no cleanup (`MirTrap`; `compiler/mir.md`).
- Unwinding and landing pads.

## Acceptance

1. A cleanup that records its exit in an Atomic the test owns sees Normal on
   scope end, return, break and continue, and when a typed failure propagates
   past its registration.
2. It sees Panic on a Panic edge:
   - in a structured Thread child, where the parent reads the record after the
     join;
   - in a test that `bukc test` contains;
   - in a suspending function's panic block.
3. An explicit call `guard.Release()` sees Normal and disarms the `use`.
4. A frame cancelled through today's request-cancel path runs its cleanups with
   gate 1's exit. That path is `LlvmAsyncFunctions.startAsyncChild` requesting
   cancellation (`buk_async_request_cancel`) when a child start exhausts frame
   capacity.
5. **Declarations and calls.**
   - Writing an exit argument at a call is rejected with the new SEM diagnostic.
   - A second cleanup parameter of another type or mode is SEM163.
   - On a method that is not `@cleanup`, a `CleanupExit` parameter is an
     ordinary parameter with no special meaning.
6. **Hostile MIR.** A cleanup call that passes Panic outside a panic
   continuation, and a panic-continuation call that passes Normal, are rejected.
7. A user enum named `CleanupExit` in another package does not satisfy the
   declaration rule. Forged CleanupExit identities in HIR, MIR and projection
   are rejected.
8. **SF.** A consumer with `.bki`-only dependencies:
   - gets the same exits through `use`, and Normal through explicit calls;
   - gets the same behavior from a generic exit-observing guard instantiated
     from a capsule;
   - rejects a `.bki` that flips the flag;
   - presents the cleanup as `Release(take self)`.
9. **STR.**
   - A cleanup without `exit` has unchanged IR and ABI.
   - An explicit call passes a constant.
   - At O2, the Normal path of an inlined exit-observing release has no exit
     test.
10. The existing cleanup tests (the `@cleanup` cases under `tests/corpus/run`,
    MustDropUseTests) pass unchanged.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR run | the Normal exits of acceptance 1 | both |
| T2 | COR run | the Panic edge in a structured Thread child and in a suspending frame | both |
| T3 | UNIT | a Panic contained by `bukc test` | both |
| T4 | NAT | the cancellation path of acceptance 4 | both |
| T5 | COR fail | the declaration and call-site rejections of acceptance 5 | both |
| T6 | UNIT (xUnit) | `expandDefers` exits by drain site; cancellation plan exits; the hostile MIR of acceptance 6 | both |
| T7 | UNIT (xUnit) + COR fail | the authenticated identity of acceptance 7 | both |
| T8 | SF | acceptance 8, including the hostile `.bki` | both |
| T9 | STR | acceptance 9 | both |

## Std use

STD-SYSTEM-001 M3:
- `MutexGuard[T]` and the RwLock write guard declare
  `@cleanup func Release(take self, exit: CleanupExit)`. It sets poison when
  `exit is .Panic`, then unlocks.
- `WithLock` and `WithWrite` register the guard, so the poison writes around
  each callback go away.
- Read guards ignore the exit. Once commits explicitly on success, and its
  guard restores `Empty` on every other exit, so it needs no exit either.

ASYNC-WAITABLES-001 uses the same guard for the Runtime mutex.

## Adoption list

None.

## Documents and ledgers to update

- `language/ownership.md`: exit-aware cleanup, the call surface, and the rule
  that explicit calls are Normal.
- `language/failure.md`: cleanups on the Panic edge see Panic.
- `language/async-execution.md`: the exit a cancellation plan passes.
- `language/syntax.md`: the compiler-supplied cleanup parameter.
- `std/synchronization.md`: guards poison through the exit.
- `std/foundation-api.md`: `CleanupExit` in Kernel.
- `compiler/mir.md`: exits chosen by drain site.
- `compiler/projection-interface.md`: `ObservesExit`.
- `status/compiler-primitives.json`: the CleanupExit identity.
- `status/language-capabilities.json`: `lang.mustdrop-use-static-cleanup`
  gains the exit-aware contract with its evidence tests.
- `status/compiler-architecture.json` and `development/test-affinity.json` for
  new files.

## Flagship use

None: compiler mechanism. First use in STD-SYSTEM-001 M3.
