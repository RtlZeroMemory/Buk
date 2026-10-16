# OWNER-FACTS-001: ownership, cleanup and crossing facts for Std owners written in Buk

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (language semantics of obligations, cleanup, StorageReclaim and crossing; borrow relations; trusted roles; projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; OPAQUE-BOUNDS-001 (the type-level `requires T: MustDrop` of every owner); RAWCELL-001 (the type-level trusted-role machinery and the shared crossing classifier); ALLOC-PROTOCOL-001 (capability construction from a provider, which the backing relation keys on); EDGE-RECLAIM-001 (entry gate E1: every StorageReclaim site the release joins). Borrow outcomes: the scratch backing loans that BORROW-CORE-001 reworks for C33 (SCRATCH-CLAIM-CONTAINER-ESCAPE-001), which this slice generalizes from `issueScratchBackingLoans`; the total disposition join for fallible Take (BORROW-CORE-001). It takes from BORROW-QUALIFY-001's assessment whether allocation backing beyond scratch is qualified; if it is not, this slice builds it under its own Tier-C gate (plan §4). |
| Unblocks | STD-MEMORY-001: M1 (wrapping test allocators hold an inner capability), M2 (RawStorage and inline Uninit become payload carriers), M3 (Arena, FixedStorage, Pool), M4–M7 (Box, OwnedArray, List, SmallList, Shared and Weak); STD-COLLECTIONS-001 (RawTable, B-tree, Deque); STD-SYSTEM-001 M3 (conditional MustDrop for locks, SR18); GENERIC-SEND-BOUND-001 (makes role crossing provable inside generic bodies); EXIT-CLEANUP-001 (lane order: it extends this slice's cleanup paths) |
| Decisions | SR29 (this slice); SR18; SR9; SR12; BF-G3 (its container clause is superseded; its ratified rules stay); GC5; MP1; BA1, BA2, BA4, BA6, BA12; P5; SB13 |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3); the plan schedules this slice in phase S1, after entry gate E6 |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

A Std owner written in Buk over raw storage gets the facts the compiler gives
its builtin containers today:
1. **Payload carriers.** `RawStorage[T]` and inline `Uninit[T]` carry T's
   obligation into the owner that holds them. They are not MustDrop roots.
2. **Conditional cleanup.** A generic owner may declare `@cleanup`. It is
   MustDrop exactly when its payload carries an obligation. This supersedes
   BF-G3's container clause and keeps BF-G3's ratified rules.
3. **Release.** An owner over raw storage runs its `@cleanup` as its
   StorageReclaim when its payload carries no obligation. So `List[String]`
   frees its strings without `use` (design gate 1).
4. **Capability backing.** A captured allocator capability is a backing
   relation on its provider. A value backed by a provider that is not Share
   cannot cross, and an owner may hold the capability it wraps.
5. **Crossing roles.** `unique-owner` and `shared-refcount` give owners over raw
   pointers their Send and Share facts.

## Why now

- **No conditional obligation for owners in Buk** (compiler finding F2,
  blocker).
  - `@cleanup` needs a MustDrop owner and exactly a `take self` receiver
    (`DeclarationContracts.finishCleanupMember`: SEM161–SEM163).
  - `DeclarationCompletion.validateCleanupGroup` computes the owner's MustDrop
    status with no MustDrop scope, so a generic owner passes SEM162 only through
    `@must_drop` or a concrete MustDrop field.
  - Only builtins carry their payload's obligation:
    `OwnershipObligations.cleanupShape` gives Box, List, OwnedArray and
    SmallList `CleanupAggregate(false, payload)` and makes Shared and Weak
    roots. `Uninit`, Atomic and raw pointers visit no payload.
  - A Buk `List[T]` would therefore lose `List[File]`'s obligation, or force
    `use` on `List[i32]`, which SR18 and charter laws 8 and 9 rule out (API
    finding A3).
- **Nobody reclaims payload storage.** Today the backend does it for builtins
  only:
  - `LlvmCleanup.reclaimValueWith` walks a List's count and reclaims each
    `String` element.
  - `LayoutPlan.cleanupPlan` roots `StorageTypes` at `MirBox`, `MirList` and
    `MirOwnedArray`.
  - Container cleanup is synthesized by
    `DeclarationCompletion.completeCollectionCleanup` from
    `StorageBinding.collectionCleanupDemand`.

  A Buk List hides its elements from field-wise reclaim, so `List[String]`
  would leak every string. SR29 names no owner for this; this slice takes it.
- **No crossing for owners over raw pointers** (sceptic finding #3).
  - Raw pointers have no crossing facts in any producer (`CrossingNone`; see
    ThreadCrossingTests, "Thread Spawn rejects raw-pointer capture without
    crossing treaty").
  - concurrency.md admits nonstructural crossing only through authenticated
    evidence, and nothing can assert crossing today: `conform X to Send` is
    SEM086, and only negative roots (`@no_send`, `@no_suspend`) exist.
  - So Box, List, OwnedArray, Pool, Shared and Weak in Buk would be NoSend, or
    Send by fiat.
- **No backing for user providers.**
  - Allocation backing loans exist only for scratch:
    `BorrowIssue.issueScratchBackingLoans` through `scratchAllocatorOwners` and
    `MirScratchAllocator`.
  - A Look `Allocator` parameter is "the caller's allocator", with no loan in
    the body.
  - With Arena and user providers (ALLOC-PROTOCOL-001), an Arena-backed List
    could move to another thread and allocate or reclaim there while the
    Arena's own thread allocates: a data race in safe code.
  - `TypeDefinitions.storageProblems` rejects an `Allocator` field ("Allocator
    cannot be stored in a user type", SEM148). That stops CountingAllocator
    (STD-MEMORY-001 M1) and Arena (M3) from holding the capability they wrap.
- **BF-G3 is not reflected in the container designs** (consistency finding
  #21). OPAQUE-BOUNDS-001 places the permission at type level; this slice
  relies on it.

**One candidate with ALLOC-PROTOCOL-001** (coordinator ruling BP-R70). This
slice and ALLOC-PROTOCOL-001 land as one candidate inside the readiness bundle
(c), so no state of origin/main admits user allocator providers without the
provider backing loan and the `ShareRequired` crossing demand of Scope 4.

## Design gate

The three choices below fix public semantics, so they wait for explicit owner
ratification.

**1. Payload storage of an obligation-free instantiation** (`List[String]`,
`Box[String]`, `Shared[String]`).

| Option | Rule |
| --- | --- |
| (a) | The owner's one `@cleanup` is its **release**. `use` registers it when the payload carries an obligation; otherwise StorageReclaim runs it where the final owner dies. StorageReclaim runs only the cleanups of raw owners (Scope 1.3); every other conditional owner reclaims its fields, and its cleanup runs only through `use`. |
| (b) | A separate storage-release member (for example `@reclaim`) beside `@cleanup`. Each raw owner writes two members, and Shared splits its count protocol between them. |
| (c) | Every conditional `@cleanup`, raw owner or not, runs at StorageReclaim for obligation-free payloads. That is close to a destructor for user types, which ownership.md rules out. |

Recommended default: (a). It runs Buk code at StorageReclaim only where
field-wise reclaim cannot describe the ownership, which takes unsafe code
(carrier fields) or an authenticated role. It amends ownership.md's
"StorageReclaim is compiler-defined and not user implementable" for raw owners
only. The release has StorageReclaim's own contract: Direct, infallible,
noalloc, no_panic and no_trap.

**2. Where carrier status lives.**

| Option | Rule |
| --- | --- |
| (i) | **Field position.** A field of type `RawStorage[T]`, `Uninit[T]` or `[Uninit[T]; N]` makes its owner carry T's obligation. As standalone values the carrier types carry nothing: a RawStorage local reclaims only its allocation, and Uninit stays Copy (SR9). Payloads inside a standalone carrier are the unsafe author's duty, stated by the unsafe members that move them. |
| (ii) | **Carrier types.** `RawStorage[T]` is MustDrop when T is, without being a root, and leaves only through an unsafe vacate member. `Uninit[T]` is Copy only for obligation-free T, which amends SR9. |

Recommended default: (i). It keeps SR9 and RAWSTORAGE-001's "not MustDrop" and
adds no vacate ceremony.

**3. Capability fields.**

| Option | Rule |
| --- | --- |
| (a) | An `Allocator` field is admitted in any struct or union. The value carries the stored capability's backing relation. |
| (b) | It is admitted only in raw owners and allocator providers; SEM148 stays elsewhere. |

Recommended default: (a). The backing relation is what makes storage sound, and
it does not depend on the holder. Tuples, generic arguments, returns, failures
and `using` keep SEM148 under both options.

## Scope

1. **Payload carriers** (gate 2 (i)).
   1. `OwnershipObligations.builtinOwnership` gains a payload-carrier class.
      `cleanupShape` gives a carrier `CleanupAggregate(false, [])` as a
      standalone value. A field whose type is a carrier, or a RawCell, fixed
      array or tuple of carriers (`RawCell[Uninit[T]]` included), contributes
      the carrier's payload to its owner's cleanup shape. The consumers `requiresCleanup`, `classifyType` and
      `DeclarationCompletion.typeObligationFree` follow. The three
      representation adapters (`OwnershipObligations.semanticRepresentation`,
      `HirTypeDefinition.ownershipRepresentation`,
      `MirFacts.ownershipRepresentation`) agree, checked by
      OwnershipAgreementTests.
   2. **When the carriers exist.** STD-MEMORY-001 M2 introduces `RawStorage`
      and makes `Uninit` inline (SR9). It then classifies both as carriers by
      adding them to the class. Acceptance 1 and 2 run in M2, whose acceptance
      includes them.
   3. **Raw owners.** A struct, union or opaque type is a raw owner when it has
      a carrier field (Scope 1.1) or a `unique-owner` or `shared-refcount` role
      (Scope 5). A raw owner is MoveOnly and declares exactly one `@cleanup`,
      its release. A raw owner without one is a new located SEM diagnostic.
2. **Conditional cleanup** (SR29).
   1. **MustDrop status.** A type that declares `@cleanup` without
      `@must_drop` is MustDrop exactly when its payload carries an obligation.
      Its payload is:
      - its field types;
      - the payload types of its carrier fields;
      - the payload parameters its owner role names.

      For a generic owner whose fields name its parameters, this is SR29's
      "exactly when its parameters carry obligations". It also keeps a concrete
      obligation field, which a parameters-only reading would lose. `@must_drop`
      together with `@cleanup` stays an unconditional root.
   2. **Admission.** `DeclarationCompletion.validateCleanupGroup` computes
      `ownerAdmitted` with the owner's own type parameters in the MustDrop scope
      (`isMustDropUnder` with `mustDropScope`). SEM162 then admits an owner that
      is MustDrop for some instantiation, and every raw owner.
   3. **Applications.** `publishCleanupTargets` and `requestCleanupApplication`
      treat applications by payload:
      - If the payload carries an obligation, the application gets its cleanup
        target, as today.
      - Otherwise a raw owner's application gets a release target, and any
        other owner's application gets no target.

      HIR045 (`HirVerification`) and `MirContracts.invalidCleanupRoles` accept a
      cleanup role on an owner that is MustDrop only conditionally.
   4. **Bounds.** The owner declares `requires T: MustDrop`, BF-G3's
      permission, once at type level (OPAQUE-BOUNDS-001; SR29), and GC5
      merges it into the cleanup template and every member. An unbounded
      owner parameter still admits only obligation-free arguments (SEM095 from
      `FunctionApplications.unpermittedObligationProblem`).
   5. **BF-G3's container clause is superseded.**
      - A Std-declared owner disposes of its payload only through its own
        cleanup and the policy it captures (`Discharge[T]`).
      - The implicit exact-`@cleanup` discharge stays for the compiler-owned
        Box and Shared until STD-MEMORY-001 deletes them (M4, M7). That is
        `LlvmCleanup`'s `dischargeChild` path and SEM165 at `Shared.Create`.
        STD-MEMORY-001 re-expresses BF-G3's ratified rule as the synthesized
        default policy for a payload with an exact `@cleanup` (an owner
        question in the plan).
      - BF-G3's ratified rules stay: the `requires T: MustDrop` permission;
        SEM095 at the application for an unbounded parameter; templates checked
        at the template with T as a MustDrop root (SEM166, SEM167, SEM170, MP1);
        no errors after instantiation (BA12).
3. **Release** (gate 1 (a)).
   1. **Where it runs.** Wherever StorageReclaim reclaims a final raw owner
      whose payload carries no obligation: scope end and nested scope exit
      (EDGE-RECLAIM-001), an overwritten place, a discarded temporary, an edge
      reclaim, a cancellation snapshot's reclaims, and a field of a reclaimed
      aggregate.
   2. **Owners.**
      - `TypeDefinitions.storageReachableTypes` and
        `MirFacts.storageReachableTypes` include raw owners, so
        `MirTransforms.primitiveWithWork`, the one StorageReclaim owner, inserts
        their reclaims.
      - `LayoutPlan.cleanupPlan` adds release targets to
        `CodegenModel.CleanupDependencyPlan`, beside `Targets`, `StorageTypes`
        and `DischargeTypes`.
      - `LlvmCleanup.reclaimValueWith` calls a raw owner's release target
        instead of reclaiming its fields.
   3. **Ending an owner without its release.**
      - The release's own `self` is reclaimed field by field at the end of the
        release, with no recursion.
      - Inside the owner's own module, a `take self` member may end `self`
        without the release by destructuring it or moving a field out. Its
        fields can be raw pointers that carry no obligation, so this ends the
        payload's obligation. It is an unsafe operation of the `detach_handle`
        category, which `language/unsafe-ffi.md` documents and
        `Ffi.UnsafeCategory` gains here; its reason names where the payload
        went. Outside the owner's module, or without a reasoned unsafe block,
        it is rejected.
      - **Exhausted owners.** A raw owner whose carriers hold no initialized
        payload (an iterator that reported its end) may end without its
        release. The `for` expansion does so on exhaustion. On an early exit
        the release runs: an owner with a captured policy disposes of the
        remaining payload through it, and an owner without one (the
        fixed-array iterator) has a release only for obligation-free
        payloads, so an obligation-carrying residual stays linear
        (arrays.md).
      - Every other final death runs the release when the payload is
        obligation-free, and is an unresolved obligation when it is MustDrop,
        as today.
   4. **Contract.** The release has the cleanup contract (SEM168), which equals
      StorageReclaim's. When StorageReclaim runs a release that observes its exit
      (EXIT-CLEANUP-001), it passes Normal.
   5. **Verification.** `MirFlowVerification`'s `dischargeLosesObligation`
      (MIR055) still rejects reclaiming a MustDrop instantiation. A new MIR check
      requires that the reclaim of an obligation-free raw owner lowers to its
      release.
   6. **What stays.** The builtin containers keep their compiler reclaim and
      synthesized cleanups until STD-MEMORY-001 deletes each family. The
      release is the one replacement owner.
4. **Capability backing and crossing** (SR29; gate 3 (a)).
   1. **Construction.** A capability built from a provider place (`in: arena`,
      through ALLOC-PROTOCOL-001's capability construction) carries a Look
      `BackingLoan` on that place. `BorrowIssue.issueScratchBackingLoans`
      generalizes from scratch to every capability built from a local provider,
      and scratch becomes one case. An owner that captures the capability, in
      RawStorage or in a field, carries the loan through the existing
      allocation-backing carriers (`AllocationBackingLoans`).
   2. **Static backing.** The capabilities that generated startup mints for
      `Main` and that `bukc test` mints (SR12) have static backing with a Share
      provider, like a string literal's backing. They carry no loan, and every
      crossing of their values is satisfied.
   3. **Type-level facts.** The `Allocator` type contributes Send and Share to
      its holder's structural facts. Today it has none (`CrossingNone`).
      Its provider's crossing is checked only through the backing relation,
      which covers the capability value itself as well as every value backed by
      it.
   4. **Crossing.** A crossing demand on a value that carries an allocation
      backing loan, the capability itself included, adds a `ShareRequired`
      demand on the provider place (`BorrowAccesses.addThreadCaptureDemands`,
      `crossingEvidence`). `Relations.solve` checks it, with SEM350 on failure.
      So neither an Arena's capability nor an Arena-backed List can enter
      another context while Arena is not Share.
   5. **Capability parameters.**
      - A Look `Allocator` parameter, a StorageDestination included, and every
        value backed by it carry a boundary backing dependency on that
        parameter.
      - When the body crosses such a value, MIR relation inference
        (`MirRelationInference`, BA6) exports `CrossingRequirement(storage,
        ShareRequired)` (`BoundaryRelations`), and `BorrowExports` verifies it.
      - Each caller proves the requirement for its provider at the call
        (`BorrowAccesses.addBoundaryCrossingDemands`) or forwards it to its own
        boundary.
      - The requirement projects as an ordinary crossing relation
        (`ProjectionEncoding`, BKI110).
   6. **Capability fields.** `TypeDefinitions.storageProblems` admits an
      `Allocator` field in a struct or union. The value carries the stored
      capability's backing relation, and a result that holds a capability
      derived from a storage parameter is backed by that parameter (BA1, BA2).
5. **Crossing roles.** These use RAWCELL-001's type-level role machinery: the
   attribute on types, `Ffi.trustedTypeKey` grants, projection, and the shared
   classifier with its four producers.
   1. **Spelling.** Payload lists may be empty or name several of the
      declaration's own type parameters.
      - `@trusted(unique-owner, T)`: the type exclusively owns its payload
        values through raw storage.
      - `@trusted(shared-refcount, T)`: the type is one of several claims on one
        payload, counted by atomics.

      A role vouches for crossing and payload only. The counting protocol of
      Shared and Weak (orderings, overflow, upgrade) is STD-MEMORY-001 M7's code
      and evidence.
   2. **Raw components.** `RawStorage[T]` crosses as T does (Send when T is
      Send, Share when T is Share), plus Scope 4's backing relation, so
      containers over RawStorage need no role. Ptr, MutPtr, NullablePtr,
      NullableMutPtr and Allocation have no crossing facts by representation.
      Under a role, they contribute the role's payload condition:

      | Role | Send | Share | Sync |
      | --- | --- | --- | --- |
      | unique-owner | every payload is Send | every payload is Share | never |
      | shared-refcount | every payload is Send and Share | every payload is Send and Share | never |

      - Every other component contributes its own facts; a RawCell is never
        Share.
      - Explicit `@no_send` and `@no_suspend` still win.
      - The backing relation of Scope 4 still applies.
      - Shared-refcount's Share also needs T: Send. A claim observed from
        another context can Retain there, and the last release may then run
        there. effects-capabilities.md requires T: Share for observation and
        Send for final cleanup.
   3. **Payload obligation.** A role's payload parameters are payload for
      Scope 2: `Shared[File]` is MustDrop and `Shared[String]` is not.
   4. **Admission.** The roles are admitted in Std.Kernel, Std.Memory,
      Std.Thread and Std.Runtime, through canonical authority and a grant.
      Elsewhere they are SEM306.
   5. **Generic bodies.** With an unbounded T, a role owner's crossing is not
      proven. GENERIC-SEND-BOUND-001's `requires T: Send` makes it provable.
   6. **Inventory.** `buk.trusted/unique-owner` and `buk.trusted/shared-refcount`
      join RAWCELL-001's `type-crossing-roles` family, with hostile evidence.

## Out of scope

- RawStorage, inline Uninit, the containers, the allocators and Pool
  (STD-MEMORY-001 M1–M7).
- How a Buk owner stores the `Discharge[T]` policy it captures (STD-MEMORY-001
  M4).
- Arena invalidation beyond the backing relation. A `change self` Reset already
  conflicts with live backed values; SR12 deletes marks and rewinds; the rest
  is STD-MEMORY-001 M3.
- The `requires T: Send` bound (GENERIC-SEND-BOUND-001), `synchronized-owner`
  (RAWCELL-001) and exit-aware cleanup (EXIT-CLEANUP-001).
- Deleting the builtin containers' synthesized cleanups and reclaim code
  (STD-MEMORY-001, per family).

## Acceptance

1. **Carriers** (runs in STD-MEMORY-001 M2, which introduces them). An owner
   with a `RawStorage[T]` field and a release:
   - requires `use` for a File payload;
   - needs no `use` for a String payload, and frees every string (a
     CountingAllocator balances);
   - frees its buffer for an i32 payload.
2. **Carriers** (runs in M2). An owner with `[Uninit[T]; N]` behaves the same.
   A standalone RawStorage local and an Uninit local carry no obligation.
3. **Conditional cleanup.** Take `Holder[T] requires T: Closeable`, where
   `Closeable` declares `Close(take self)`, with a conditional `@cleanup` that
   closes its payload.
   - `Holder[File]` requires `use` and closes once on scope end, typed failure
     and Panic.
   - `Holder[Token]`, with an obligation-free Token, needs no `use`.
   - A Holder that also has a concrete File field is MustDrop for every T.
   - A cleanup that discards a bounded payload is SEM166 or SEM170 at the
     template.
4. **Release on a role owner.** A canonical-named fixture package with a test
   grant declares `RawBag[T]` over a `MutPtr[T]` from the C allocator, with
   `@trusted(unique-owner, T)`.
   - `RawBag[String]` frees its string on scope end, nested scope exit, typed
     failure, Panic, overwrite, a discarded temporary, and as a field of a
     reclaimed aggregate.
   - The release never runs twice.
   - An `IntoInner(take self)` that detaches the owner (unsafe `detach_handle`)
     runs no release. Detaching outside the owner's module, or without a
     reasoned unsafe block, is rejected.
   - A raw owner with no cleanup is rejected.
5. **Shared-refcount.** A shared fixture `RcBag[T] requires T: Closeable` with
   `@trusted(shared-refcount, T)`: the last claim's release closes the payload
   exactly once. `RcBag[File]` requires `use`; `RcBag[Token]` does not.
6. **Crossing table.** Each role yields the table's facts for payloads that are
   Send, Share, both and neither, and never Sync. An owner over a raw pointer
   without a role is NoSend (SEM297, SEM350).
7. **Backing.**
   - A value built with `in:` a provider that is not Share (an
     ALLOC-PROTOCOL-001 provider with a RawCell counter) cannot enter a scoped
     child (SEM350) or an unscoped thread.
   - The provider cannot be changed or moved while a backed value lives.
   - A Share provider (atomic counters) admits scoped crossing.
   - Values backed by Main's System capability cross as they do today.
8. **Capability parameters.**
   - A helper that crosses a storage-backed value exports
     `CrossingRequirement(storage, share)`.
   - A caller that passes a non-Share provider, or a scratch allocator, is
     rejected at the call, which names the provider.
   - Main and `bukc test` satisfy the requirement.
9. **Capability fields.**
   - A wrapping provider `Counting { Inner: Allocator; Live: Atomic[usize]; }`
     compiles, and values built from it carry the inner capability's backing.
   - A scratch capability stored in a field cannot leave its scratch block.
   - Tuples, generic arguments, returns and failures stay SEM148.
10. **Hostile.** Each case is rejected:
    - a role in a non-admitted package, an ungranted role, a wrong payload name,
      or two roles on one type;
    - a forged role in HIR, MIR or a `.bki`;
    - a `.bki` that drops a release target or claims a release on a type that is
      not a raw owner.
11. **SF.** A consumer with `.bki`-only dependencies gets the same MustDrop
    status, release behavior, crossing facts and diagnostics as a source build.
12. **No silent change.** The builtin containers behave as before, and the
    existing corpus passes. The review report lists every program the slice
    newly rejects, with the reason; the expected ones are crossings of
    scratch-backed values.
13. **Combined with ALLOC-PROTOCOL-001** (one candidate). A List backed by a
    user provider escaping the provider's scope is rejected, and a List whose
    provider is not Share crossing into a thread is rejected (two COR fail
    cases, also ALLOC-PROTOCOL-001's acceptance 7).

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR run, in STD-MEMORY-001 M2 | carriers (acceptance 1–2) | both |
| T2 | UNIT (xUnit) | the carrier class and owner payloads in `OwnershipObligations`; OwnershipAgreementTests | both |
| T3 | COR run + COR fail | conditional cleanup (acceptance 3) | both |
| T4 | UNIT (xUnit, native) | the release at every reclaim site, with a counting allocator (acceptance 4–5) | both |
| T5 | UNIT (xUnit) + COR fail | the crossing table (acceptance 6) | both |
| T6 | COR run + COR fail | backing and capability parameters (acceptance 7–8) | both |
| T7 | COR run + COR fail | capability fields (acceptance 9) | both |
| T8 | UNIT (xUnit) | hostile roles, release targets and projection rows (acceptance 10) | both |
| T9 | SF | source-free parity (acceptance 11) | both |
| T10 | STR | at O2, the release of an obligation-free fixture over a trivially reclaimable payload compiles to the provider reclaim alone | both |

## Std use

- **STD-MEMORY-001:**
  - M1: CountingAllocator and FailingAllocator hold the inner capability.
  - M2: RawStorage and inline Uninit are carriers.
  - M3: Arena and FixedStorage are Send and not Share structurally: RawStorage
    chunks and a RawCell of a `BumpRegion` whose fields are `usize` addresses,
    not raw pointers (RAWCELL-001's default). Pool needs no role for the same
    reason.
  - M4: Box and OwnedArray. M5: List, String and the builders.
  - M6: SmallList and Kernel's fixed-array IntoIter are inline carriers with
    structural crossing.
  - M7: Shared and Weak are `shared-refcount`.
- **STD-COLLECTIONS-001:** HashMap's RawTable, the B-tree and Deque.
- **STD-SYSTEM-001 M3:** Mutex, RwLock and Once are MustDrop only for
  obligation-carrying payloads (SR18).

## Adoption list

- Removes: RAWCELL-001's limit that CacheCell admits only obligation-free T.
  CacheCell gains a conditional `@cleanup` and a type-level
  `requires T: MustDrop`.
- Creates: none.

## Documents and ledgers to update

- `language/ownership.md`: payload carriers; conditional cleanup; the release
  and the StorageReclaim amendment; BF-G3's container clause superseded.
- `language/generics-interfaces.md`: generic owners with conditional cleanup
  (the type-level permission is OPAQUE-BOUNDS-001's).
- `language/concurrency.md` and `language/effects-capabilities.md`: the two
  roles; capability backing in crossing.
- `language/memory-allocation.md`: a captured capability as a backing relation;
  capability fields; capability parameters' crossing requirement.
- `language/unsafe-ffi.md`: duties for payloads in standalone carriers.
- `std/memory-storage.md` and `std/collections.md`: conditional MustDrop,
  release and crossing for owners.
- `compiler/borrow-solver.md` and `compiler/projection-interface.md`: backing
  loans for providers; release targets; roles.
- `status/compiler-primitives.json`: the two roles in `type-crossing-roles`.
- `status/language-capabilities.json`: `lang.mustdrop-use-static-cleanup`,
  `lang.storage-reclaim-system-allocation` and `lang.advanced-concurrency`, each
  with its evidence tests.
- `development/decision-log.md`: a note on BF-G3's row recording the
  supersession; the three gate rulings.
- `status/compiler-architecture.json` and `development/test-affinity.json` for
  new files.

## Flagship use

None: compiler mechanism. First use in STD-MEMORY-001 M1.
