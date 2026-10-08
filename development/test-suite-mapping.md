# Test suite path mapping

Historical reports keep their original file and type names. Live filters and
acceptance FQNs use the types below. Method display names are unchanged.

## Type moves

| Previous type | New type | Slice |
| --- | --- | --- |
| `BorrowRelationTests` | `BorrowRelationTests` | `borrow` |
| `BorrowRelationTests` | `BorrowRelationNativeTests` | `borrow` |
| `CheckedArithmeticTests` | `CheckedArithmeticNativeTests` | `native` |
| `CheckedArithmeticTests` | `CheckedArithmeticSemanticTests` | `semantics` |
| `MirTests` | `MirVerifierTests` | `mir` |
| `MirTests` | `MirBorrowTests` | `mir` |
| `MirTests` | `MirAsyncTests` | `mir` |
| `MirTests` | `HirVerifierTests` | `mir` |
| `NativeTests` | `NativeConcurrencyTests` | `concurrency` |
| `NativeTests` | `NativeExecutionTests` | `native` |
| `NativeTests` | `NativeCallableTests` | `native` |
| `NativeTests` | `NativeCollectionTests` | `native` |
| `NativeTests` | `NativeIoTests` | `native` |
| `NativeTests` | `NativeDogfoodTests` | `stdlib` |
| `NativeTests` | `NativeGenericTests` | `native` |
| `NativeTests` | `NativeStdTests` | `stdlib` |
| `NativeTests` | `NativeAdmissionTests` | `semantics` |
| *(new S11)* | `IteratorTests` | `native` |
| `ProjectionCoreTests` | `ProjectionFormatTests` | `projection` |
| `ProjectionCoreTests` | `ProjectionExecutionTests` | `projection` |
| `ProjectionCoreTests` | `ProjectionConcurrencyTests` | `concurrency` |
| `ProjectionCoreTests` | `ProjectionHostileTests` | `projection` |
| `RuntimeScopeTests` | `RuntimeScopeNativeTests` | `runtime` |
| `RuntimeScopeTests` | `RuntimeScopeTests` | `runtime` |
| `SemanticFoundationTests` | `SemanticFoundationOwnershipTests` | `semantics` |
| `SemanticFoundationTests` | `SemanticFoundationNativeTests` | `semantics` |
| `SemanticFoundationTests` | `SemanticFoundationTests` | `semantics` |
| `SemanticFoundationTests` | `SemanticFoundationGenericTests` | `semantics` |

Mechanical `once` matches were corrected after the first split: Windows
file-release lives in `NativeIoTests`, `OwnedArray`/`fixed-array once` cases in
`NativeCollectionTests`, and Mutex/rwlock/once/atomic/lock-order cases remain
`NativeConcurrencyTests`. The collection rebalance below later moved Windows
startup to `NativeStartupTests` and multi-package linking to
`NativePublishedReaderTests`.

## Collection rebalance

xUnit runs each class as one serial collection, so classes that took several
minutes were split into domain classes of at most about 150 s (from TRX
durations). Every new class keeps the original class-level `Category`/`Slice`
traits; method-level traits and display names are unchanged. Unlisted methods
stayed in their previous type.

| Previous type | New type | Slice | Moved methods |
| --- | --- | --- | --- |
| `RuntimeScopeNativeTests` | `ThreadResultNativeTests` | `runtime` | Thread block result inference isolates nested and failure results; Thread inferred block capture cleans once on each controlled exit; Thread general method receiver consumes nested handle once; Thread Join returns the worker typed failure; Thread root contains Panic as the canonical PanicReport; Thread outcome identity ignores structural decoys |
| `RuntimeScopeNativeTests` | `ThreadSpawnNativeTests` | `runtime` | Thread Spawn transfers owned work into one joinable native handle; Thread Spawn uses generic and expected context on the retained path; Thread Spawn accepts an explicit Copy snapshot without retiring its source; Thread mixed Copy and Take captures preserve one resource cleanup (rows with `block: False`) |
| `RuntimeScopeNativeTests` | `ThreadCaptureCleanupNativeTests` | `runtime` | Thread mixed Copy and Take captures preserve one resource cleanup (rows with `block: True`); joining ThreadHandle transfers a completed payload exactly once; Thread owned capture cleans up exactly once on typed failure; Thread owned capture cleans up exactly once on Panic; Thread Trap remains process fatal and never becomes Panicked |
| `RuntimeScopeNativeTests` | `ThreadScopeNativeTests` | `runtime` | Thread Scope preallocates starts joins and returns ordered events; Thread Scope joins two children before a failing body returns; Thread Scope capacity rejection returns work without an event; Thread Scope accepts SplitAtMut siblings (rows with `pinned: True`) |
| `RuntimeScopeNativeTests` | `ThreadScopeCaptureNativeTests` | `runtime` | Thread Scope lends mutable state until every child is joined; nested closure captures the mutable Thread Scope receiver; Thread Scope accepts SplitAtMut siblings (rows with `pinned: False`); Thread Scope lends shared state through join |
| `RuntimeScopeNativeTests` | `ThreadNativeFixtureTests` | `runtime` | Thread Scope allocation failure discharges the uninvoked body; Thread Scope start rejection returns work and records one ordered event; Thread allocation rejection returns invokable Work without starting a child; Thread platform rejection returns Work and reclaims caller storage; pattern branch and loop cleanup has an exact native trace; Thread rejected Work cleans captured resource without invoking body |
| `RuntimeScopeNativeTests` | `RuntimeScopeDirectNativeTests` | `runtime` | Runtime Scope admits direct struct backed closed work; Runtime Scope direct work completes its borrowed capture before parent resumes; Runtime Scope direct work retires its Take capture at construction |
| `RuntimeScopeTests` | `ThreadCrossingTests` | `runtime` | Thread Spawn explicit arguments preserve crossing and result checks; Thread Copy does not grant borrowed or NoSend authority; Thread Copy cannot detach a borrowed span from its backing; later argument failure rejects an unprotected block capture; recursive Box source is rejected before Thread crossing classification; Thread Spawn rejects raw-pointer capture without crossing treaty; Thread Spawn rejects a NoSend lock guard; lock guard live across await is rejected |
| `RuntimeScopeTests` | `ThreadBoundaryTests` | `runtime` | thread boundaries reject NoSend result and failure payloads; lock guard views cannot escape or alias the protected owner; dropping an unjoined ThreadHandle is ownership rejected; Thread Scope rejects parent mutation while a mutable child is live; Thread Scope rejects overlapping mutable siblings; Thread Scope rejects mutation while a shared child is live; native structured physical plans authenticate carriers and zero length alignment |
| `RuntimeOperationTests` | `RuntimeConfigTests` | `runtime` | Deadline domain mismatch is rejected statically; every `RuntimeConfig rejects ...` method; RuntimeHost rejects an oversized root frame before allocation; RuntimeHost maps allocator rejection to Start before body commit; RuntimeHost discharges rejected bodies once and transfers committed bodies; RuntimeHost traps when native backing release fails |
| `RuntimeOperationTests` | `RuntimeCancellationTests` | `runtime` | nested capacity failure cancels active owners in exact reverse order; cancellation reclaims resource-bearing list owners; cancellation after a completed child reuses its slot and cleans once; Trap does not run controlled async cleanup; field-qualified child rollback cleans exactly once before and after commit; post-resume checked bounds Panic cleans owned state exactly once |
| `NativeIoTests` | `NativeIoCopyTests` | `native` | every `S03 ...` method except S03-S10 streaming sources qualify on both admitted targets |
| `NativeIoTests` | `NativeIoReadUpToTests` | `native` | Std IO fills across short reads and preserves buffer after failure (rows with `readExact: False`) |
| `NativeIoTests` | `NativeIoReadExactTests` | `native` | Std IO fills across short reads and preserves buffer after failure (rows with `readExact: True`) |
| `NativeIoTests` | `NativeStartupTests` | `native` | POSIX startup preserves empty repeated and invalid UTF8 arguments; Windows startup owns native argument backing once across completion |
| `NativeExecutionTests` | `NativeStartupTests` | `native` | startup argument views respect startup and snapshot lifetimes; startup argument consumer uses successful rejected and early-exit pattern inputs |
| `NativeExecutionTests` | `NativePublishedReaderTests` | `native` | generic inherent Reader adapter preserves distinct errors through published IO; returned and stored backing stay independent through published generic carriers; whole Change retention agrees through published Reader capsules; ReadExact transports owned reader errors through published capsules; multiple direct public dependencies compile and link once |
| `NativeExecutionTests` | `NativeWriteFailureTests` | `native` | WriteAll and Copy preserve owned failure payloads after progress; Output Writer reports invalid stdout and empty WriteAll never invokes its writer; From Take preserves Copy reuse unless explicitly taken; native failure barriers precede one conversion and identity bypasses From; From result cannot borrow storage from its consumed source |
| `NativeCollectionTests` | `ResidualReplacementNativeTests`, `ResidualOwnedReplacementNativeTests`, `ResidualExitNativeTests`, `ResidualCaptureNativeTests`, `ResidualOperandNativeTests`, `ResidualConstructionNativeTests`, `ResidualSourceFreeNativeTests` | `native` | owned collections discharge residual resource payloads (see below) |
| `OptimizationTests` | `OptimizationConsumerTests` | `optimization` | O2 preserves representative range collection and file consumers |
| *(new)* | `CorpusTests0` … `CorpusTests15` | `corpus` | corpus case, one row per `tests/corpus` file; sixteen shards that run in parallel (each takes every sixteenth case) |

A theory whose rows were divided between two classes keeps one body in a
shared case module (`ThreadMixedCaptureCase`, `ThreadScopeSplitCase`,
`ShortReadCase`); both classes declare the same method name, so
`FullyQualifiedName~<method>` still selects every row.

The former `owned collections discharge residual resource payloads` Fact is
now a theory with a `group` argument. `ResidualPayloadCases.runGroup` runs the
unchanged programs and assertions of one group: `set-small`, `set-owned`,
`set-other`, `container-exits`, `scalar-exits`, `captures`, `fixed-arrays`,
`operands`, `inference-pre-entry`, `construction` and `source-free` (the former
normal/failure/panic cases are in `container-exits`). A Fact in
`ResidualReplacementNativeTests` checks that the shard classes name every group
exactly once. `RuntimeSupport` holds the Thread/Runtime package builders that
were private `let` helpers of the runtime classes.

## Multi-type file splits

- `SyntaxBindingTests.fs` → one file per existing type.
- `SemanticTests.fs` → header/resource/foundation/must-drop files, with foundation native cases split by domain.
- `MemoryBorrowTests.fs` → explanation, primitive memory, borrow relations, plus native borrow execution.
- `BackendTests.fs` → backend LLVM vs semantic closure.
- `NativeResidualPayloadTests.fs` holds `ResidualPayloadCases` and its seven shard classes.

Category, HostileTestId and PrimitiveEvidence attributes are unchanged.
