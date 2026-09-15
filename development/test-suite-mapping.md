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
startup/file-release live in `NativeIoTests`, `OwnedArray`/`fixed-array once`
cases in `NativeCollectionTests`, and multi-package linking in
`NativeExecutionTests`. Mutex/rwlock/once/atomic/lock-order cases remain
`NativeConcurrencyTests`.

## Multi-type file splits

- `SyntaxBindingTests.fs` → one file per existing type.
- `SemanticTests.fs` → header/resource/foundation/must-drop files, with foundation native cases split by domain.
- `MemoryBorrowTests.fs` → explanation, primitive memory, borrow relations, plus native borrow execution.
- `BackendTests.fs` → backend LLVM vs semantic closure.

Category, HostileTestId and PrimitiveEvidence attributes are unchanged.
