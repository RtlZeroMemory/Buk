# S05 delayed inference and numeric conversion acceptance

S05 implements CORE-INFERENCE-002 and CORE-NUMERIC-001 part B on the S04 base `419c449878b52161c9d24f176ab3106f3ba86a1b`. The matching `semantic-generics-interfaces` terminal receipt governs publication.

## Implemented behavior

Integer literals remain unresolved while whole-call evidence can still anchor their equality class. The existing bounded inference worklist merges literal, argument, result and ready-callback equations before simultaneously defaulting unresolved visible integer classes to `i32`. Later callback-body discovery forms a later batch and cannot reopen a settled default. Binary arithmetic uses either concrete integer operand symmetrically; fixed-array inference scans every element before choosing its one concrete anchor or the `i32` fallback. Conflicting concrete anchors diagnose without source-order dependence. Every added callable-shape substitution and worklist traversal charges the existing inference budget.

The finite integer family is `i32`, `i64`, `u8`, `u16`, `u32` and `usize`, plus exact same-width native bridges between `usize`/`C.Size` and `i64`/`C.SSize`. `From` exists only where every source value is representable in the target. Every other distinct pair in the six-width family uses checked `TryFrom`, returning authenticated `NumericConversionError.OutOfRange`; `Truncate` explicitly requests modular narrowing. There is no conversion-chain search, implicit widening, universal cast, float execution or new numeric width.

One generic integer-conversion operation carries exact versus truncating mode through semantic binding, HIR, MIR, projection rehydration and LLVM lowering. HIR and MIR independently reject an altered mode/type pair. Selected `TryFrom` uses the ordinary conformance path and source-free generic closure. Explicit imports ignore internal member declaration keys, so public `From` and `TryFrom` interface names do not collide with their projected conformance methods. Console target sources use the public conversions after their existing sentinel/range checks.

## Executable evidence

Tests are in [SemanticTests](../tests/Buk.Tests/SemanticTests.fs), [BackendTests](../tests/Buk.Tests/BackendTests.fs), [CheckedArithmeticTests](../tests/Buk.Tests/CheckedArithmeticTests.fs), [NativeTests](../tests/Buk.Tests/NativeTests.fs) and [ProjectionTests](../tests/Buk.Tests/ProjectionTests.fs). The ignored review attestation maps these claims to the exact terminal execution and review reports.

| Invariant | Runnable test | Independent result |
| --- | --- | --- |
| Delayed equality-class default | `integer defaults wait for peer array and callback evidence` | Array order, `Same(0, |item| item)`, later callback bodies, typed seed and expected result agree before default |
| Conflict and order independence | `integer peer conflicts diagnose independently of source order` and `named argument order does not choose an integer width` | Mixed concrete anchors and simultaneous `Pick` conflict diagnose identically under permutations |
| Finite public surface | `exact checked and truncating integer conversions share public contracts` | Generic and inferred `From`, successful/failing `TryFrom`, and explicit `Truncate` execute as 42 |
| Matrix completeness | `integer conversion admission is the finite six width matrix` and `canonical Std Kernel source binds and runs through an executable package` | Exact pairs equal representability; the 18 remaining distinct pairs are checked |
| Projection/authentication | `integer conversion mode mutations fail both semantic verifiers` and `projected integer conversion preserves mode and rejects a hostile rewrite` | HIR and MIR reject a retyped exact/truncating operation; projection rehydrates the valid mode and rejects a forged wire operation |
| Runtime overflow | `inferred u8 arithmetic Panic runs armed use and defer cleanup` and `checked integer matrix rejects every non-exact boundary family natively` | Inferred u8 overflow takes Panic cleanup; all 18 checked families reject their nearest invalid boundary, representative boundary neighbors succeed, and the operand is evaluated once |
| Constant overflow | `resolved u8 const arithmetic rejects overflow at its intermediate width` | `const Sum: u8 = 250 + 10` diagnoses SEM323 |
| Source-free generic conversion | `checked numeric conformance survives source deleted generic instantiation` | Producer i32 and fresh consumer u8 delayed-default instantiations plus fresh bool/u32 checked conversion execute after producer, consumer and Kernel source deletion |
| Native ABI bridges | `native integer bridges execute in both directions` | `usize`/`C.Size` and `i64`/`C.SSize` exact bridges execute in both directions |

## Qualification and remaining limits

Focused and terminal native evidence is Windows x64; this profile has no Linux lane. Source deletion and fresh generic instantiation occur in the same test/compiler process; this does not establish fresh-process distribution or Linux execution. The native-width model is limited to the currently admitted x64 targets.

The matrix covers only the ratified six ordinary widths and exact native aliases. It does not add float execution, conversion chaining, an implicit cast, a universal conversion interface or new integer widths. CORE-NUMERIC-001 does not clear existing numeric literal debt across Std: S08 still owns the exhaustive migration and report. S06 callable-contract work, S07 storage work and remaining runtime obligations are separate slices. The eight production assemblies and existing semantic owners are preserved.
