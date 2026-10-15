# TEST-POINTS-001: compiler test points and the `runtime-test` build option

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (a new compiler primitive, build and artifact identity, artifact admission, LLVM lowering) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; PANIC-REPORT-001 (`StaticText`, the type of a point's name); FFI-VARIADIC-001 (seams over variadic externs pass their variadic arguments to the hook; it lands just before this slice in writer B's chain); STD-CORE-001 M1 (`bukc test`, which accepts the option); ASYNC-PROTOCOL-001 M1 (entry gate E6: both validation lanes) |
| Unblocks | STD-SYSTEM-001 M1 (fault injection at OS seams, lost-wakeup interleavings, syscall counts); ASYNC-FRAMES-001 M3.6 (transition points, pauses and counters, which it reuses instead of building); later fault-injection rows such as STD-PLATFORM-002's flush and close failures |
| Decisions | SR28 (the mechanism lands here and ASYNC-FRAMES-001 reuses it); SR3 (deterministic gates, including syscall counts); SR12 (the leak-check test build, which shares the option channel); AT8; SB13; this slice's design gate, a `proposed` entry that adds Kernel and attribute vocabulary and so waits for owner ratification |
| Profile | advanced-concurrency, which exists once ASYNC-PROTOCOL-001 M1 has landed (entry gate E6, before this slice; SR3) |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

One compiler-owned mechanism lets a test pause threads, inject faults and count
events at named points in Buk code. The points are live only in builds that
select the `runtime-test` option; a production build contains nothing of them.

There are two kinds of point, with one hook route:
- a **seam**: an `extern` declaration marked `@test_point`. In a test build,
  every call to it can be observed before and after, paused, or replaced by an
  injected result.
- a **transition point**: a call to Kernel's `TestPoint(name)` in a Buk body,
  a position that a test can observe and pause.

STD-SYSTEM-001 puts seams on its OS calls. ASYNC-FRAMES-001 puts transition
points on its runtime protocol, and reuses the option, the hook route and the
inventory entry instead of building its own.

## Why now

- **STD-SYSTEM-001 M1 needs it.** Its fault-injection, interleaving and
  structural rows cover thread start failure, EINTR, EAGAIN and ETIMEDOUT
  results, a waiter paused between its Buk-side state check and the wait call
  (where a lost wake-up would happen), and "an uncontended lock and unlock
  performs no syscall" (plan §8: syscall counts through test points).
- **ASYNC-FRAMES-001 M3.6 designed the same mechanism** for Std.Runtime alone.
  SR28 moves it here, so Std.Sys and Std.Runtime share one owner.
- **Nothing exists yet.**
  - There are no test points and no `runtime-test` option.
  - Nothing conditional reaches Buk source: the manifest admits no feature,
    profile or test table (`Loader.parseManifest`), no attribute selects code
    by build, and `const if` and manifest features are Era 2 design
    (META-STATIC-001).
  - `CodegenPolicy.Instrumentation` exists in the codegen identity, but
    `Abi.validPolicy` pins it to `none`.
- **What link-time replacement can and cannot do.**
  `LlvmDeclarations.declareFunctions` declares every foreign function as a plain
  external symbol; nothing in `src/` uses a `dllimport` storage class. A linked
  C fixture can therefore replace an OS function on both lanes today:
  `tests/Buk.Tests/ThreadNativeFixtureTests.fs` replaces `CreateThread`,
  `HeapAlloc`, `HeapReAlloc`, `HeapFree`, `GetProcessHeap`, `GetLastError` and
  `pthread_create`. The plan's "Windows dllimports cannot be interposed" is not
  the reason for this slice. The real limits of that route are:
  - it replaces a symbol for the whole executable, including the test's own
    infrastructure and the startup code;
  - it has no call-site or operation identity: one `syscall` symbol serves
    futex wait, futex wake and every other system call;
  - forwarding to the real function needs `dlsym(RTLD_NEXT, …)` or
    `GetProcAddress`;
  - it has no point where Buk code makes no OS call, so it cannot serve the
    runtime's protocol transitions;
  - it would stop working on Windows if imports adopted `dllimport` storage.

## Design gate

Three choices are open. The slice records them as one `proposed` decision with
the recommended defaults below. G1 adds Kernel and attribute vocabulary, so the
owner ratifies the decision before implementation starts.

| # | Choice | Options | Recommended default |
| --- | --- | --- | --- |
| G1 | Source vocabulary | (a) `@test_point` on extern declarations for seams, and Kernel's `TestPoint(name: StaticText)` for transitions; (b) `TestPoint` calls only, placed around call sites, with a value-returning form for injection at each call | (a). A seam sits on the one ABI-base declaration of its symbol (SR6), so every call is covered without source noise, and an injected result replaces exactly the call it belongs to. |
| G2 | Who may use points | (a) any package; (b) authenticated Std packages only | (a). A point costs nothing outside `runtime-test` builds, and a library author can test their own protocol with it. Std is the first user. |
| G3 | OS-call faults | (a) seams, as plan §8 says; (b) keep link-time symbol replacement for faults and use points only for transitions | (a). One named route serves faults, pauses and counts, per declaration rather than per executable (Why now lists the limits of (b)). Under (a), the existing symbol-replacement fixtures move to seams when their packages are rewritten (Std use). |

## Scope

1. **The `runtime-test` option.**
   - **CLI.** `CommandLine.commands` and `Flag` (`src/Buk.Compiler/CommandLine.fs`)
     gain a `--runtime-test` switch on `build`, `measure native`, `resolve`,
     `package`, `emit llvm` and `test`. It combines with every `--profile`
     value. `Program.fs` dispatches it, and the `Service` build entry points
     take it, so tests can request it in process.
   - **Graph-wide.** Every package of one build is compiled in the same mode.
   - **Identity.** The option enters:
     - `WorkspaceSnapshot.Identity` (`Loader.loadCore`);
     - the lock (`Loader.lockBytes`): a `--locked` build in the other mode fails
       PRJ024;
     - `LibraryCompilationMemo.key`, and so the persistent store;
     - `CodegenPolicy.Instrumentation`, which `Abi.validPolicy` then admits as
       `none` or `runtime-test`, and through `CodegenPolicy.identity` the
       CodegenIdentity, executable receipts and `executableKey`.
   - **Artifacts.** The bundle manifest records the mode. Each consumer refuses
     a bundle built in another mode, as it checks a target overlay, with a
     diagnostic naming both modes. PublicContractHash does not include the
     mode.
   - **One option channel.** SR12's leak-check test build (STD-MEMORY-001) is the
     other test-build option. `CodegenPolicy.Instrumentation` becomes the
     canonical sorted set of test-build options. Whichever of the two slices
     lands first builds the set and its CLI, identity, lock and manifest
     plumbing; the second only adds its member.
2. **Transition points** (`lib/Std.Kernel`; `src/Buk.Semantics/Ffi.fs`
   `TrustedPrimitive`; `src/Buk.Semantics/Binding/DeclarationContracts.fs`
   `trustedContract`; `src/Buk.Semantics/Binding/FunctionSignatures.fs`
   `validateDeclaration`; the HIR, MIR and LLVM primitive owners).
   - Kernel declares, without a body:
     `@trusted(test-point) export func TestPoint(name: StaticText) [noalloc, nonblocking, no_panic, no_trap];`
     It is the new trusted primitive `buk.trusted/test-point`, and the Kernel
     grant gains it. Like every export it has a doc comment with an example
     (SR26); the example builds in a production build, where the call does
     nothing.
   - A call binds and lowers to one compiler primitive in HIR and MIR, the same
     in every mode. HIR, MIR, generic capsules and `.bki` facts are therefore
     mode-independent. Only the backend reads the mode: it emits nothing in a
     production build and a hook call in a `runtime-test` build.
   - The declared facts are the production contract. In a `runtime-test` build
     the hook may pause the calling thread; that is the purpose of the build,
     and it exists nowhere else.
   - The primitive is not `pure`, so no MIR transform removes or reorders it.
     Region verifiers, such as ASYNC-FRAMES-001's LeafLock rules, see a Direct,
     noalloc call with no syscall.
   - A name that is not a `StaticText` (for example a runtime `StringView`) is a
     located SEM diagnostic.
3. **Seams** (`DeclarationContracts.functionAttributeProblems` and
   `externHeaderProblems`; `FunctionSignatures.externHeader`;
   `ImportedFfiBoundary` in `SemanticModel.fs`;
   `src/Buk.Backend.Llvm/LlvmCallables.fs` `emit`, the `MirCall` arm).
   - `@test_point` is admitted only on an `extern` whose parameters and result
     are integers, pointers or Unit, the shapes of the ABI base. Any other
     placement or shape is a located SEM diagnostic.
   - `FunctionSignatures.externHeader` sets a new `ImportedFfiBoundary.TestPoint`
     field. It is projected in the FFI boundary in the BKI-ENCODING-001 format,
     so every dependent lowers calls to the seam the same way. It is the same
     in both modes. Bundle verification rejects it on a declaration without an
     FFI boundary.
   - In a `runtime-test` build, `LlvmCallables.emit` surrounds each call to a
     seam: the Before hook (which may pause or inject), the real call unless
     injected, then the After hook (which may pause and sees the result). In
     every other build it emits the plain call.
   - Variadic arguments (FFI-VARIADIC-001) reach the hook like fixed ones.
4. **Hook route** (`src/Buk.Backend.Llvm/LlvmStartup.fs` and the point lowering
   in the backend). Only `runtime-test` executables have it.
   - The startup of a `runtime-test` executable defines one C-ABI handler slot
     and its installer. Every object that contains a point references the slot,
     so such an object cannot link into a production executable.
   - The ABI, documented in `compiler/llvm-backend.md`:

     ```c
     typedef struct BukTestPoint {
         const uint8_t* name;   /* UTF-8, not NUL-terminated */
         uint32_t name_bytes;
         uint32_t kind;         /* 0 transition, 1 seam */
     } BukTestPoint;

     /* phase: 0 At (transition); 1 Before (seam; words are the arguments);
        2 After (seam; words are the arguments, *result holds the real result).
        Return 0 to proceed. Return 1 at Before to inject: the call is skipped
        and *result becomes its result. The return value at At and After is
        ignored. */
     typedef uint32_t (*BukTestPointHandler)(const BukTestPoint* point, uint32_t phase,
                                             const uint64_t* words, uint32_t count,
                                             uint64_t* result);

     void buk_test_points_install(BukTestPointHandler handler);
     ```

   - Arguments widen to 64-bit words by their own signedness, and pointers pass
     as addresses. An injected word converts to the extern's result type.
   - A seam's name is its extern's projected key
     (`<package>/<module>/ffi/<name>`). A transition's name is its `StaticText`.
     Each point site has one read-only descriptor in `runtime-test` objects.
   - Before a handler is installed, every point proceeds. The handler runs on
     the thread that reaches the point, and the slot is read with acquire
     ordering.
   - **Error channels.** The hook route saves the error channel (last-error,
     errno) before every handler call and restores it after, so a handler that
     makes OS calls never disturbs Std's capture. For an injected failure the
     After phase does not run, and the handler sets the extern's error channel
     (`SetLastError` on Windows, `errno` on POSIX), which the route then
     preserves, so Std's capture code reads it exactly as after a real
     failure. A function that
     returns its error, such as `pthread_create`, gets the error as its
     injected result.
   - Pause policy and counters belong to the test's C fixture, on the existing
     `RuntimeSupport` route (`tests/Buk.Tests/RuntimeSupport.fs`). The compiler
     emits no counter.
5. **Zero cost and identity.**
   - Outside `runtime-test`, no object contains a hook or slot reference, a
     point descriptor or a point name, and a point's primitive emits no
     instruction.
   - PublicContractHash, capsule hashes, HIR and MIR are equal in both modes.
   - Points in generic capsule bodies, and in INLINE-CAPSULE-001's inlinable
     bodies, lower by the consumer's mode, which is the graph-wide mode of the
     producer's build.
6. **Inventory** (`status/compiler-primitives.json`). A `test-points` family,
   classified `irreducible`, with the identity `buk.trusted/test-point`, its
   owners, its verifier rules and hostile evidence for every required dimension,
   so `CompilerPrimitiveInventoryTests` passes. Its reason: zero-cost named
   interposition. A Buk body has no conditional compilation until Meta's
   manifest features (META-STATIC-001, Era 2), so only the compiler can place a
   hook in test builds and nothing in production. When those features land, a
   decision may move the points onto them.
7. **Async text.** STD-REWRITE-OWNERS-001 (its async item, formerly STD-REWRITE-PLAN-001 Scope item 9)
   applies exactly these edits to `roadmap/slices/ASYNC-FRAMES-001.md`; this
   slice checks them at its review:
   - **Depends on row.** Append: "TEST-POINTS-001 (the `runtime-test` option,
     test points and hook route that M3.6 reuses)".
   - **Entry criteria.** Replace "Sprint 1 has recorded the gap of its
     `runtime-test` probe, which this sprint closes (M3.6)." with
     "TEST-POINTS-001 has landed: the `runtime-test` option, test points and the
     hook route exist on the base, and M3.6 reuses them."
   - **M3.6 heading.** Replace "(owners: the compiler's build options,
     Std.Runtime and the `RuntimeSupport` test helpers)" with "(owners:
     Std.Runtime and the `RuntimeSupport` test helpers; the mechanism is
     TEST-POINTS-001's)".
   - **M3.6, the sentences that build the mechanism.** Replace the
     **Selection**, **Mechanism** and **Inventory** bullets with one bullet:
     "**Points.** Std.Runtime marks each protocol transition (publish, park,
     notify, enqueue, dequeue, retire, release and pool operation) with one
     TEST-POINTS-001 transition point. In `runtime-test` builds the
     `RuntimeSupport` C fixture installs the handler, pauses and resumes threads
     at named points, and keeps the structural counters (park, enqueue, wake,
     pool operation and allocation, and syscalls through the Std.Sys seams)."

   The **Proof of absence** bullet, the sentence "Hooks add no exported API and
   are never a second scheduling route", acceptance 25 and T26 stay; they now
   check Std.Runtime under this mechanism. Nothing else in ASYNC-FRAMES-001
   changes for this slice.

## Out of scope

- Placing seams and points in Std. STD-SYSTEM-001 and ASYNC-FRAMES-001 do that
  (Std use).
- Fixture libraries for pausing and counting beyond the tests of this slice.
- Value-changing transition points, such as forcing a compare-exchange to fail.
- A `runtime-test` mode for single packages inside a production graph.
- The leak-check option's own behavior (SR12, STD-MEMORY-001).

## Acceptance

1. **Option and identity.** `--runtime-test` is accepted by the commands of
   Scope item 1 with every profile, and is a usage error elsewhere. Building
   one package in both modes gives two library-memo entries and two
   CodegenIdentities, and a production build after a `runtime-test` build
   reuses nothing from it. A `--locked` build in the other mode fails PRJ024.
2. **No mixing.** A `runtime-test` bundle offered to a production consumer, and
   the reverse, is refused at admission with a diagnostic naming both modes.
3. **Transition points.** In a `runtime-test` build, a fixture handler records
   the names of `TestPoint` calls in program order on each thread. It pauses
   thread A at a named point while thread B runs to completion, then resumes A,
   and the observed order is exactly that. A name that is not a `StaticText` is
   a SEM diagnostic.
4. **Seams on both lanes.** In a `runtime-test` build, with a seam on a system
   function (Windows: a kernel32 function such as `GetCurrentThreadId`; Linux:
   glibc `getpid`, and the variadic `syscall`):
   - Before and After receive the arguments, including variadic ones, and After
     receives the real result;
   - an injection skips the real call and returns the injected value;
   - an injected failure whose handler sets the error channel is read by Buk
     code through `GetLastError` or `errno`;
   - `@test_point` on a non-extern, or on an extern with an aggregate parameter
     or result, is a SEM diagnostic.
5. **Exact pause position.** A fixture reproduces the check-then-wait window:
   thread A reads a word and pauses at the Before phase of a futex (Linux) or
   `WaitOnAddress` (Windows) seam; thread B changes the word and wakes; A
   resumes, and its wait returns at once because the value no longer matches.
6. **Zero cost (STR).**
   - Production objects of the fixture packages and of `Std.Kernel` contain no
     hook or slot reference, no point descriptor and no point name.
   - The production O2 IR of a function with points equals, after symbol
     normalization, the IR of the same function in a package that differs only
     by having no points.
   - PublicContractHash and capsule hashes are equal in both modes.
7. **Source-free parity.** A dependent of a package with seams and points, built
   against its source and against its `.bki` alone, emits the same hooks in a
   `runtime-test` build and none in a production build.
8. **Hostile inputs.**
   - A bundle carrying the seam flag on a declaration without an FFI boundary
     is refused.
   - A `test-point` trusted role claimed by a declaration other than Kernel's
     `TestPoint` is refused by grant authentication or `trustedContract`.
9. **Inventory.** The `test-points` family exists with hostile evidence for each
   required dimension, and `CompilerPrimitiveInventoryTests` passes.
10. **Async text.** `roadmap/slices/ASYNC-FRAMES-001.md` carries exactly the
    edits of Scope item 7.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT | CLI switch, snapshot and lock identity, memo keys, CodegenIdentity; PRJ024 across modes (acceptance 1) | both |
| T2 | UNIT | mode refusal at bundle admission (acceptance 2) | both |
| T3 | NAT | transition order and pause/resume across two threads (acceptance 3) | both |
| T4 | COR fail | `tests/corpus/fail/test-points/*.buk`: non-static name; misplaced or ill-shaped `@test_point` (acceptance 3, 4) | both |
| T5 | NAT + FI | seam Before/After, injection, error channels, variadic arguments (acceptance 4) | both |
| T6 | NAT | the check-then-wait window under a seam pause (acceptance 5) | both |
| T7 | STR | production symbol and string scan; IR equality with and without points; hash equality across modes (acceptance 6) | both |
| T8 | SF | dependent hooks from source and from `.bki` only, in both modes (acceptance 7) | both |
| T9 | UNIT | hostile seam flag; forged `test-point` role; inventory governance (acceptance 8, 9) | both |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

- **STD-SYSTEM-001 M1** marks the ABI-base externs of threads, waiting, sleeping
  and clocks with `@test_point` (for example `CreateThread`, `pthread_create`,
  `WaitOnAddress`, `WakeByAddressSingle`, `WakeByAddressAll`, `syscall`,
  `clock_nanosleep` and the waitable-timer calls). On top of them it writes:
  - FI rows: thread start failure; EINTR during sleep; EAGAIN and ETIMEDOUT from
    a wait;
  - the lost-wakeup interleavings of `Std.Sys.Wait` and the Std.Sync locks;
  - the STR row: an uncontended lock and unlock make no seam call.
- **ASYNC-FRAMES-001 M3** marks the runtime's protocol transitions (Scope item 7).
- **Adoption list (SB8).** The symbol-replacement fixtures in
  `tests/Buk.Tests/ThreadNativeFixtureTests.fs` stand in for seams. STD-SYSTEM-001
  M1 replaces them with seams and FailingAllocator rows when it rewrites the
  thread start path they test. After that, no test replaces an OS symbol at
  link time.

## Documents and ledgers to update

- `compiler/services-tooling.md`: the `--runtime-test` switch. Its `--profile`
  list also gains `development`, which `CommandLine` already accepts.
- `compiler/incremental-compilation.md`: the option in snapshot, memo, lock and
  codegen identities.
- `compiler/llvm-backend.md`: hook lowering and the hook ABI.
- `language/unsafe-ffi.md` and `language/syntax.md`: the `test_point`
  attribute on externs.
- `std/foundation-api.md` (Kernel `TestPoint`) and `std/testing.md` (test
  points and `runtime-test` builds).
- `development/testing-strategy.md`: fault injection through seams; syscall
  counts.
- `status/compiler-primitives.json`: the `test-points` family.
- `roadmap/slices/ASYNC-FRAMES-001.md`: Scope item 7.
- Further async text that also says Sprint 2 builds the mechanism (outside
  STD-REWRITE-OWNERS-001's async item today, so that slice must add it):
  - `roadmap/async-sprint-plan.md` §4: the shared-infrastructure bullet
    "`runtime-test` builds with transition hooks and structural counters
    (Sprint 2)", the "Test builds" paragraph, and the FI row "Linked C fixtures
    replacing allocator, thread, clock or OS entry points";
  - `roadmap/slices/ASYNC-PROTOCOL-001.md` M5: the probe's "*built by Sprint 2*"
    becomes "*built by TEST-POINTS-001*".
- `development/decision-log.md`: the gate's entry and its disposition.
- `development/test-affinity.json`: rules for the new test files.

## Flagship use

None. `dogfood/bsum` never builds in `runtime-test` mode, and its production
build is unchanged (acceptance 6).
