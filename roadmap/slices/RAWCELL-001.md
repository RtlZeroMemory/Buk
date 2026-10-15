# RAWCELL-001: RawCell, address-sensitive passing and the synchronized-owner role

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (language semantics of Look passing and interior mutation; ABI plan; crossing facts; a type-level trusted role with grants and projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; DECL-VIEWS-001 (`@builtin_representation` and the declaration-keyed member table: RawCell is a Std.Kernel declaration); PANIC-REPORT-001 (the static reason of CacheCell's recursion Panic); OPAQUE-BOUNDS-001 (`MutCell[T] requires T: Copy`). STD-CORE-001 M3 re-keys the Atomic identity into Kernel (SR4) and touches the same crossing producers; whichever lands second rebases. |
| Unblocks | ALLOC-PROTOCOL-001 (its counting test provider); STD-MEMORY-001 M1 (the test allocators mutate state behind a Look `self`) and M3 (Arena and FixedStorage cursors); OWNER-FACTS-001 (it adds two roles on this slice's type-level role machinery); STD-SYSTEM-001 M1 (`Std.Sys.NativeLock`) and M3 (inline Mutex, RwLock, Once and Condition); ASYNC-WAITABLES-001 (the Runtime mutex built on the same protocol) |
| Decisions | SR29 (this slice); SR20 (movable inline lock words rely on the passing rule); SR4; SR9 (provider state, through ALLOC-PROTOCOL-001); SR26 (unsafe module lists); SR33 (`unsafe AsPtr`/`AsMutPtr`); VS1 (the passing owner this slice extends); BA4 (one crossing definition); P5; SB13 |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3); the plan schedules this slice in phase S1, after entry gate E6 |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md); absorbs [CELL-001](CELL-001.md)) |

## Goal

Std can write interior mutation and synchronized owners in Buk:
1. **`RawCell[T]`** (Std.Kernel root) is the one interior-mutation primitive.
   Safe code reaches its value through Change or Take; a Look path reaches it
   only through `unsafe AsPtr`/`AsMutPtr`.
2. **Address-sensitive passing.** Atomic, RawCell and every aggregate that holds
   one by value reach a Look parameter or receiver by address, never as a bit
   copy. This holds for direct, callable and erased calls, closure captures and
   async frames.
3. **The type-level trusted role `synchronized-owner`**, with its attribute,
   grant schema, projection and every crossing producer. A Std lock is Share and
   Sync under its payload's conditions.
4. **`MutCell[T]` and `CacheCell[T]`** (CELL-001) in `Std.Cells`, written
   over RawCell.

## Why now

- **Look arguments are copied** (compiler report F3). There are no alias facts
  to suppress: the backend emits no `readonly` or `noalias` anywhere. Its only
  parameter attributes are C `byval`/`align` from
  `LlvmDeclarations.foreignParameterAttributes`. The copies are real:
  - `MirParameterPassing.ofSignature` passes a Look parameter or receiver by
    address only when a SharedBorrow or BackedBy relation names it
    (`borrowedRoots`) and `borrowCapable` holds. Otherwise
    `LlvmFunctions.emitFunctions` allocas a copy in the callee.
  - `LlvmAtomics.emit` acts on `atomicAddress receiver`, which is that copy for
    a by-value parameter.
  - Callable and erased boundaries lend by address (`undetermined`,
    `ofErasedSlot`). But `LlvmCallables.bridgeParameter`
    (`PassByAddress, PassByValue`) and `LlvmCallables.emitErasedThunks` load the
    value again when the concrete target is by value.
  - `RuntimePlan.planFunction` stores a by-value parameter in the async frame
    (`RuntimeValue`).

  So `Mutex[T] { State: Atomic[u32], … }` passed as `self` to a method whose
  result does not borrow `self` takes its compare-exchange on the callee's copy.
- **Allocators come first.** `AllocatorProvider` members take a Look `self`, and
  providers mutate state only through RawCell or atomics (SR9,
  ALLOC-PROTOCOL-001). The test allocators (STD-MEMORY-001 M1) and Arena and
  FixedStorage (M3) need this before STD-SYSTEM-001 (F26, A4, sceptic #2).
- **Sync has no producer outside atomics, and the producers disagree** (F17).
  - Sync comes only from `CrossingAtomicPayload` in `Concurrency.queryCrossingFacts`,
    and `CrossingAggregate` drops Sync.
  - MIR (`MirFacts.queryCrossingFacts`) and MIR async
    (`MirAsync.prepareSpecialization`) build `CrossingAtomicPayload` for Atomic.
    The binder (`TypeDefinitions.crossingShape`) and HIR
    (`HirExpressionVerification.crossingFactTableWithFacts`) build
    `CrossingPayload`, so they never derive Sync.
  - Trusted roles are function-level only. `DeclarationContracts.trustedContract`
    takes a `FunctionHeader`; `typeAttributeProblems` rejects `@trusted` on a
    type (SEM156); grants key functions and members (`Ffi.trustedFunctionKey`,
    `Ffi.trustedMemberKey`).
- **CELL-001's gate** asked how `MutCell.Set(self, value)` mutates through Look
  and how a Std type declares NoSend. SR29 answers the first; the existing
  `@no_send` type attribute answers the second.

## Design gate

**RawCell crossing.** Moving a RawCell moves its only value, and a move is
rejected while any loan exists. Sharing it is the unsafe part.

| Option | Rule | Consequence |
| --- | --- | --- |
| (a) | RawCell[T] is Send exactly when T is Send; it is never Share or Sync. | A holder is never Share or Sync unless `synchronized-owner` states it. MutCell and CacheCell declare `@no_send`, as memory-storage.md and effects-capabilities.md require. Arena and FixedStorage need no role to move. |
| (b) | RawCell is NoSend by representation, like a raw pointer. | MutCell and CacheCell need no attribute, but every Std owner that must move between threads needs a trusted role only to be Send. |

Recommended default: (a). It needs fewer trusted roles: trust is spent only
where sharing is asserted. Crossing facts are projected and API-diff relevant
(concurrency.md), so the choice waits for explicit owner ratification. Scope 1.6
and the `@no_send` attributes of Scope 4 wait for it; the rest of the slice does
not.

## Scope

1. **`RawCell[T]`** in the Std.Kernel root (SK2: authenticated declarations stay
   in the root).
   1. Declaration, authenticated by canonical identity:

      ```buk
      @builtin_representation(raw_cell)
      export opaque RawCell[T] requires T: MustDrop
      {
          export func Create(take value: T): RawCell[T] [noalloc];
          export func GetMut(change self): MutView[T] [noalloc, borrows(result, self)];
          export func IntoInner(take self): T [noalloc];
          export unsafe func AsPtr(self): Ptr[T] [noalloc, backed_by(result, self)];
          export unsafe func AsMutPtr(self): MutPtr[T] [noalloc, backed_by(result, self)];
      }
      ```

   2. **Representation.** T inline, with T's size and alignment. New kinds
      `RawCellType`, `HirRawCell` and `MirRawCell` sit beside the Atomic kinds,
      with a `PlannedAggregate` layout in `LayoutPlanning.layoutTypes`
      (`LayoutPlan.fs`). The members bind through DECL-VIEWS-001's
      declaration-keyed member table; `AsPtr`/`AsMutPtr` lower to the address
      of the receiver's place.
   3. **Ownership.** `OwnershipObligations.builtinOwnership` classifies it as a
      MoveOnly value whose cleanup shape visits T: `RawCell[File]` carries
      File's obligation like an ordinary field and leaves through `IntoInner`.
      A holder is never Copy (`isDispositionCopy`). The three representation
      adapters (`OwnershipObligations.semanticRepresentation`,
      `HirTypeDefinition.ownershipRepresentation`,
      `MirFacts.ownershipRepresentation`) agree, checked by
      OwnershipAgreementTests.
   4. **Interior mutation law.** A write through `AsMutPtr` of a RawCell reached
      by Look is the one admitted interior mutation; every other Look place
      stays immutable. The write is a `raw_pointer_deref` unsafe operation
      (SEM257 outside a reasoned block). Its reason states why no other access
      overlaps: a single context and no live view into the cell, or a
      synchronized-owner protocol.
   5. **No cached copies.** The compiler never keeps a copy of a RawCell's
      contents across a call, an atomic operation or an unsafe write. RawCell
      is not Copy, so `MirLowering`'s operand sequencing never snapshots it.
      No emitter may attach `readonly`, `noalias` or `invariant.load` facts to
      memory inside an address-sensitive value. None is emitted today; the rule
      binds future emitters.
   6. **Crossing** (per the gate default). `Concurrency.queryCrossingFacts`
      gains a RawCell shape: Send exactly when the payload is Send; never Share
      or Sync. `@no_send` and `@no_suspend` roots still apply (`applyRoots`).
   7. **No C ABI.** RawCell is not C-ABI compatible: `AbiPlanning.foreignType`
      rejects it with ABI012, as it rejects Atomic.
   8. **Inventory.** RawCell's identity enters `status/compiler-primitives.json`
      as irreducible. Its reason is address identity plus crossing (F3), not
      alias facts. Its hostile evidence covers lookalike, HIR, MIR and
      projection forgery, and registry governance.
2. **Address-sensitive passing** (SR29).
   1. **Definition.** One predicate, beside `MirParameterPassing.borrowCapable`
      with its HIR twin in `HirTypeDefinition`. A type is address-sensitive
      when it is:
      - Atomic or RawCell; or
      - a struct, union, tuple, opaque, fixed array or inline collection that
        holds an address-sensitive value by value; or
      - an inline `Uninit[T]` of an address-sensitive T, once STD-MEMORY-001 M2
        makes Uninit inline.

      Raw pointers, views, spans, heap owners, callables and erased interfaces
      are never address-sensitive, because their referents live elsewhere.
   2. **Rule.** A Look parameter or receiver of an address-sensitive type is
      `PassByAddress` in every passing producer, whatever its relations say:
      - `ofSignature`, and so `ofFunction` and the non-FFI `ofImported`;
      - `ofClosureBody` (every Look capture is already by address);
      - `undetermined` and `ofCallable` (they already lend borrow-capable Look
        arguments; the reason becomes explicit);
      - `ofErasedSlot`, for its non-receiver slots.

      VS1's relation rule is unchanged; this is a second reason for
      by-address passing. Change is already by address, and Take still moves.
   3. **Adapters and thunks.** With both sides by address,
      `LlvmCallables.bridgeParameter` and `LlvmCallables.emitErasedThunks`
      forward the pointer. A by-value bridge of an address-sensitive type
      becomes an internal error, and a CodegenReady check over the ABI plan
      (`AbiPlanning.plan`, `ParameterPassing` and `CallablePassing`) rejects it
      first.
   4. **Async frames.** `RuntimePlan.planFunction` stores such a parameter as
      `RuntimePointer`. MIR lowering materializes a computed address-sensitive
      Look argument of a suspending call in a frame-retained local before the
      call (`MirLowering.materializeOwnedTemporary`), as its operand sequencing
      already does for computed Copy arguments. So
      `LlvmValues.passChildArgument`, which fails closed on a non-place
      by-address argument, always receives a place.
   5. **FFI.** Foreign imports keep the C convention. An address-sensitive type
      cannot appear in a C signature (ABI012), and a C export with one in Look
      position stays ABI017.
   6. **Moves.** Take relocates an address-sensitive value. Moves are already
      rejected while any loan exists, so no observer sees the old address.
      A futex or WaitOnAddress wait holds a Look loan for its whole duration.
   7. **Projection.** Passing is computed per instance, generic capsules
      included. Address sensitivity is a projected type fact, a root flag beside
      `MoveOnlyRoot` in the `ProjectionEncoding` type record, so a source-free
      consumer computes the same passing for an imported function over an
      opaque type. `ProjectionIndexVerify.verifySemanticIndexCore` rejects a
      flag that disagrees with the record's projected fields.
3. **Type-level trusted roles and `synchronized-owner`** (F17).
   1. **Attribute.** On a struct, union or opaque declaration:
      - `@trusted(synchronized-owner, exclusive: T)`: the protocol gives T only
        exclusive access (Mutex).
      - `@trusted(synchronized-owner, shared: T)`: concurrent readers also
        observe T (RwLock, Once).
      - `@trusted(synchronized-owner)`: no payload (Condition).
   2. **Admission.** `DeclarationContracts.typeAttributeProblems` admits
      `trusted` on types. A new type-level contract check beside
      `trustedContract` requires:
      - a known type-level role;
      - payload arguments that name the declaration's own type parameters, each
        once;
      - a hidden representation (an `opaque` declaration, or a type that is not
        exported), so the payload is reachable only through the type's members.
        An exported struct or union would expose construction and
        destructuring (`language/syntax.md`);
      - at most one type-level role per type;
      - a declaring package among the role's canonical Std packages: Std.Kernel,
        Std.Sys (for `Std.Sys.NativeLock`, SR20), Std.Memory, Std.Sync and
        Std.Runtime, checked through `Ffi.authorizeCanonicalStd`;
      - a grant for the declaration.

      Failure is SEM306 at the attribute, as for function roles.
   3. **Grant schema.**
      - `Ffi.TrustedPrimitive` gains `synchronized-owner` (stable key
        `buk.trusted/synchronized-owner`), classified as a type-level role.
      - `FfiBindgen.trustedPrimitives` scans type declarations and keys them
        with a new `Ffi.trustedTypeKey` = `{package}/{module}/type/{name}`.
      - Rows reuse `ResolvedTrustedPrimitive { Declaration; Primitive }` in
        `.buk/resolved-authority.<triple>.grant.json`. If the new key kind needs
        a schema change, `buk.resolved-authority.v5` (`FfiBindgen.validGrantImage`)
        moves to v6.
      - `Ffi.grantTrusted` (FFI020) and `DeclarationCompletion.trustedPrimitive`
        resolve the role. The resolved role and its payload modes reach
        `SemanticTypeDefinition` (beside `NoSendRoot`) and the HIR and MIR type
        definitions.
   4. **Crossing.** For a type with the role:
      - Send is structural; RawCell fields follow Scope 1.6.
      - Share and Sync hold when every `exclusive` payload is Send, every
        `shared` payload is Send and Share, and every component other than a
        RawCell or an Atomic is Share.
      - The role vouches for the RawCell components of the type's own fields,
        through plain aggregates, never through another role type, a raw
        pointer or a heap owner.
      - Sync implies Share; `Relations.solve` already accepts Sync for a Share
        demand. Explicit `@no_send` and `@no_suspend` still win.
   5. **One classifier, four producers** (BA4).
      - The RawCell and role shapes are added once, in
        `Concurrency.queryCrossingFacts`.
      - They are built identically by the binder (`TypeDefinitions.crossingShape`
        through `DeclarationCompletion.crossingFacts`), HIR
        (`HirExpressionVerification.crossingFactTableWithFacts`), MIR
        (`MirFacts.createCrossingFacts`) and MIR async
        (`MirAsync.prepareSpecialization`).
      - The binder and HIR switch Atomic to `CrossingAtomicPayload`, so Sync no
        longer appears only at MIR level.
      - A crossing agreement test, like OwnershipAgreementTests, checks that
        all four return the same facts.
   6. **Projection.**
      - The role and its payload modes join the type declaration record in
        `ProjectionEncoding`, beside `MoveOnlyRoot`, `MustDropRoot`,
        `NoSendRoot` and `NoSuspendRoot`.
      - `ProjectionPresentation` prints the attribute. `ProjectionApiDiff`
        treats a role change as a crossing change.
      - `ProjectionIndexVerify.verifySemanticIndexCore` checks the shape.
      - Source-free admission re-derives the role from the dependency's own
        grant, as it re-derives canonical keys (`PackageCompilation.sourceFreeImports`
        → `FfiBindgen.capturedCanonical`). A `.bki` that claims a role its grant
        lacks is rejected.
      - The HIR and MIR authority seals (`HirAuthority`; the
        `MirAuthority.verifyEventEffectAuthority` pattern) reject a forged role.
   7. **Inventory.** A new family `type-crossing-roles` holds
      `buk.trusted/synchronized-owner`, classified irreducible. The rationale:
      interior mutation and raw ownership cannot prove Share or Sync
      structurally, and concurrency.md admits nonstructural crossing only
      through authenticated evidence. Its hostile evidence covers lookalike,
      ungranted, signature shape, HIR, MIR and projection forgery, and registry
      governance. OWNER-FACTS-001 adds two roles to the family.
4. **`MutCell[T]` and `CacheCell[T]`** in `Std.Cells` (CELL-001). The
   module joins Kernel's `[unsafe] modules` list (SR26).

   ```buk
   @no_send
   export opaque MutCell[T] requires T: Copy
   {
       export func Create(value: T): MutCell[T] [noalloc];
       export func Get(self): T [noalloc];
       export func Set(self, value: T) [noalloc];
   }

   @no_send
   export opaque CacheCell[T]
   {
       export func Create(): CacheCell[T] [noalloc];
       export func Get(self): Option[View[T]] [backed_by(result, self)];
       export func GetOrInit[E](self, must_drop func take init(): T fails E): View[T] fails E
           [backed_by(result, self)];
       export func IntoInner(take self): Option[T];
   }
   ```

   - Both are opaque, so their RawCell fields stay hidden.
   - **MutCell** holds `RawCell[T]`. `Set` writes through `AsMutPtr` in one
     reasoned block: the cell is NoSend and never Share, and T is Copy, so no
     view into it exists.
   - **CacheCell** holds a `RawCell[CacheState]` (`Empty`, `Initializing`,
     `Ready`) and a `RawCell[Option[T]]`. It is write-once and failure-atomic:
     - `GetOrInit` registers `init` for cleanup at entry (AT4).
     - When the cell is Ready, the initializer's cleanup runs without invoking
       it.
     - While `Initializing`, a recursive call panics with a static reason
       (PANIC-REPORT-001).
     - Typed failure or Panic in `init` restores `Empty` through a `use`d guard
       whose cleanup clears the state. The success path consumes the guard
       explicitly, so no exit kind is needed.
   - **CacheCell's T is unbounded**, so it admits only obligation-free T
     (BF-G3). OWNER-FACTS-001's conditional `@cleanup` widens it (adoption list).

## Out of scope

- Deleting the seven bootstrap-temporary lock roles and re-keying lock-order
  facts: STD-SYSTEM-001 M3 does both, with the Buk locks (SR20).
- The `unique-owner` and `shared-refcount` roles, obligation carriers and
  capability crossing (OWNER-FACTS-001).
- Exit-aware cleanup (EXIT-CLEANUP-001).
- Safe atomic pointers, public fences and Atomic's move into Kernel (SR4,
  STD-CORE-001 M3).
- Any LLVM alias metadata. This slice only forbids it for address-sensitive
  memory.

## Acceptance

1. **The copied lock word.** A struct holding an `Atomic[u32]` lock word, with
   `TryLock(self): bool` as a compare-exchange 0→1, returns `true` then `false`
   for two calls on one value. This holds when the lock is reached as a direct
   Look parameter, a method receiver, a callable value, an erased interface
   call, a Look closure capture, and a suspending function's parameter across
   a suspension point. The direct and receiver cases fail before the change
   (regression).
2. Two Look aliases of one RawCell observe each other's writes through
   `AsMutPtr`, within a call and after it (no stale copy).
3. **STR.** In the IR, every Look parameter, callable or erased bridge and
   async frame slot of an address-sensitive type is a pointer. No aggregate load
   of one reaches a call argument, adapter or thunk. A hostile ABI plan that
   bridges one by value is rejected at CodegenReady.
4. Passing is unchanged for every type that is not address-sensitive: an ABI
   plan diff over the corpus changes only address-sensitive parameters.
5. **RawCell.**
   - `AsPtr`/`AsMutPtr` outside an unsafe block are SEM257; `GetMut` and
     `IntoInner` are safe.
   - `RawCell[T]` is MoveOnly, and a struct that holds one is not Copy.
   - RawCell in an extern signature is ABI012.
   - `RawCell[File]` must be consumed, by `IntoInner` or by its holder.
   - `RawCell[T]` is declared `requires T: MustDrop` (BF-G3), so a MustDrop
     payload reaches `Create`, `GetMut` and `IntoInner`; CacheCell stays
     unbounded on purpose (its adoption entry).
6. **Crossing** (gate default).
   - `RawCell[u32]` moves into a thread.
   - A Look of a RawCell holder cannot enter a scoped child (SEM350).
   - MutCell and CacheCell cannot be sent (SEM297/SEM350) or kept across an
     await in a relocating context.
7. **synchronized-owner.**
   - A canonical-package fixture `Lock[T]` with
     `@trusted(synchronized-owner, exclusive: T)` over `RawCell[T]` and an
     Atomic is Share and Sync when T is Send, and enters a scoped child by Look.
   - With `shared: T`, it also needs T: Share.
   - A non-Send T makes it neither Share nor Sync.
8. **Hostile roles.** Each case is rejected:
   - the role in a non-admitted package, even with a grant;
   - an ungranted role;
   - a payload argument that is not a type parameter, an exported struct whose
     fields are public, or two roles on one type;
   - the role on a function;
   - a forged role in HIR or MIR;
   - a `.bki` that adds or changes a role without the dependency's grant.
9. **SF.** A consumer with `.bki`-only dependencies computes the same passing
   for imported functions over address-sensitive opaque types, and the same
   crossing for role types, with the same diagnostics as a source build.
10. The binder, HIR, MIR and MIR async return the same crossing facts for a
    matrix of Atomic, RawCell, role, aggregate, raw-pointer and view types.
11. **Cells.**
    - MutCell `Get`/`Set` work through Look.
    - CacheCell is write-once and failure-atomic: typed failure and Panic leave
      it Empty and a retry succeeds.
    - Recursion panics with its reason.
    - When Ready, `init` is cleaned up without being invoked, including an
      `init` closure that captures a `@must_drop` value (CE7: the parameter is
      `must_drop func take`).
12. `MutCell` of a non-Copy T and `CacheCell` of a MustDrop T are SEM095 at the
    application.
13. Existing atomic, Std.Sync and Std.Runtime tests pass unchanged.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR run | the copied lock word through each passing form of acceptance 1 | both |
| T2 | COR run | RawCell aliases; MutCell; CacheCell success, failure, retry, Panic and recursion (contained in a structured Thread child) | both |
| T3 | STR | IR shape of address-sensitive parameters, bridges, thunks and frame slots; the ABI plan diff over the corpus | both |
| T4 | UNIT (xUnit) | `MirParameterPassing` over the type matrix; the CodegenReady by-value bridge rejection (hostile) | both |
| T5 | COR fail | SEM257, ABI012, SEM095, SEM297/SEM350 and suspension negatives for RawCell, MutCell and CacheCell | both |
| T6 | UNIT (xUnit) | the crossing agreement test (acceptance 10); OwnershipAgreementTests extended to RawCell | both |
| T7 | UNIT (xUnit) + COR | synchronized-owner positives on a canonical-named fixture package with a test grant; every rejection of acceptance 8 | both |
| T8 | SF | passing and crossing parity for `.bki`-only consumers; a hostile `.bki` that forges a role or clears address sensitivity | both |
| T9 | UNIT (xUnit) | grant rows for type keys; schema validation of the grant image | both |
| T10 | COR run, COR fail | `RawCell[File]` through `Create`, `GetMut` and `IntoInner`; the same program against a RawCell declared without `requires T: MustDrop` is SEM095 (a fixture twin) | both |
| T11 | COR run | a Ready CacheCell cleans up an obligation-carrying `init` closure without invoking it | both |

## Std use

- STD-MEMORY-001 M1: CountingAllocator and FailingAllocator keep their state in
  atomics or RawCell.
- STD-MEMORY-001 M3: Arena and FixedStorage cursors live in RawCell; Arena is
  Send but not Share.
- STD-SYSTEM-001 M1: `Std.Sys.NativeLock` (SRW or pthread mutex) with
  `@trusted(synchronized-owner)`.
- STD-SYSTEM-001 M3:
  - `Mutex[T]`, an opaque over `{ State: Atomic[u32]; Poisoned: RawCell[bool];
    Value: RawCell[T] }`, with `@trusted(synchronized-owner, exclusive: T)`;
  - RwLock and Once with `shared: T`; Condition with no payload.
- ASYNC-WAITABLES-001: the Runtime mutex.
- Every package: MutCell and CacheCell replace Change threading used only to
  update a counter or a cache.

## Adoption list

- Creates: CacheCell admits only obligation-free T. The entry goes on
  OWNER-FACTS-001's adoption list, whose conditional `@cleanup` removes it.
- Removes: none.

## Documents and ledgers to update

- `language/ownership.md`: the Look passing rule for address-sensitive types;
  interior mutation through RawCell.
- `language/concurrency.md` and `language/effects-capabilities.md`: RawCell
  crossing; `synchronized-owner` as authenticated crossing evidence.
- `language/unsafe-ffi.md`: `AsPtr`/`AsMutPtr` on RawCell.
- `language/types.md`: Atomic, RawCell and aggregates holding them by value are
  MoveOnly, except an inline `Uninit` (Copy, SR9), which is still passed by
  address in Look position.
- `language/c-abi.md`: RawCell is not C-ABI compatible.
- `language/callables.md`: the callable and erased passing rule.
- `std/memory-storage.md` and `std/synchronization.md`: the cells, RawCell and
  the role.
- `std/foundation-api.md`: the RawCell, MutCell and CacheCell declarations.
- `status/compiler-primitives.json`: the RawCell identity; the
  `type-crossing-roles` family.
- `status/language-capabilities.json` (`lang.ownership-modes`,
  `lang.advanced-concurrency`) and `status/stdlib-capabilities.json` (the cells),
  each with its evidence tests.
- `status/compiler-architecture.json` and `development/test-affinity.json` for
  new files.
- `development/decision-log.md`: the RawCell crossing ruling; CELL-001's gate
  closed.
- `roadmap/slices/CELL-001.md`: a header line naming RAWCELL-001 as its owner.

## Flagship use

None: compiler mechanism. First use in STD-MEMORY-001 M1.
