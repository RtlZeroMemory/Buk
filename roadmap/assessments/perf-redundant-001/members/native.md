# PERF-REDUNDANT-001 member NATIVE: completion matrix

Member NATIVE of the Sprint 1 integration wave: T1.10(b), T1.11, T1.12, T1.13
(LLVM and native path, LK1). Branch `slice/perf-redundant-001-native`, base
`5ee3fece`. Order: T1.11, T1.13, T1.12, T1.10(b).

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <owner>)`.

Time numbers are indicative (ruling R4): six writers share the machine.
Measurements use `pwsh ./tools/buk.ps1 scale -Workloads bsum -Repeat 5
-OrdinaryBuilds -SkipRust` with the MEAS `5c8bc4cf` scale scripts applied
uncommitted (ruling R5'); raw data under the worktree's ignored `.buk/perf/`.

## Tasks

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T1.11(a) | Skip the post-pipeline LLVM verify when no pass pipeline ran; keep it when one ran | implemented-unverified | `f88412a6` `LlvmModule.withModuleCore`: `None` pipeline acts on the verified module; `Some` runs passes then `TryVerify` | Byte parity below; LLVM004 post-pass path unchanged for o2/o3/size |
| T1.11(b) | In-memory object emission; temp-file route deleted | implemented-unverified | `f88412a6` `LlvmModule.emitObjectBytes` (`TargetMachineEmitToMemoryBuffer`, `GetBufferStart/Size`, `Marshal.Copy`, `DisposeMemoryBuffer`); `emitObjectWith` has no directory, `TryEmitToFile` or `ReadAllBytes` | KILL not triggered: no byte difference (T1.11-inv) |
| T1.11(c) | `Inspect` build option; one emission captures both texts; lazies become `Result<string,_> option`; readers migrated; lazy re-emission deleted | implemented-unverified | `f88412a6`: `BuildOptions { Inspect }` (ServiceModel); `NativeBuild.buildWithOptions` is the one entry, `Service.buildInspected`/`buildInspectedWithOptimization` pass `{ Inspect = true }` (ruling R8); store hit: the captured inspection compile is the one emission. Readers: `SemanticOperations.emitResolved` (`bukc emit llvm`), `reportBuild` (`measure`), 31 test build sites in 12 files | Deleted: `SourceFreeConsumerCompilation.NativeInspection`; both `lazy (Backend.emitVerifiedInspected...)` closures in `SourceFreeCompilation.compilePreparedSourceFreeModules`; `NativeBuild` `nativeInspection` lazy; `BuildArtifact.RawLlvmText/LlvmText` lazies |
| T1.11-inv | Identical object bytes memory vs file; goldens over bsum, Rift, Weave and a corpus sample captured at the parent | done | `tests/fixtures/perf-parity/t1-11.json` (260 hashes: 108 objects, 22 executables, 44 LLVM texts, 86 `.bki` projection payloads; 3 dogfood + 19 corpus cases incl. `repeat-arrays/repeat-small.buk`) captured twice in a detached worktree at `e4bdb1b2` (parent compiler) with identical results; `.bki` compared by `Projection.physicalContentIdentity` (manifest `Authority` and `Signature` excluded; ruling R17), raw `.bki` bytes differ per process by their ephemeral signature. `NativeOutputParityTests` at `f88412a6`: 21/21 passed (TRX `.buk/test-results/5940bc556ace42b58dc23097b161223c`) | |
| T1.11-inv2 | Identical inspection text | done | Same run: 42 raw/optimized text hashes equal to the parent's lazy re-emission texts | |
| T1.11-test | `BackendTests`, `LibraryArtifactCacheTests` | done | `f88412a6`: filter `BackendTests|LibraryArtifactCacheTests|LibraryCompilationMemoTests|Buk.Tests.OptimizationTests|OptimizationConsumerTests|CapsuleDispatchTests|CompilerCliTests` 273/273 passed (TRX `.buk/test-results/2d72ae72128f421c9928e0b8e74ef896`) | `LibraryArtifactCacheTests` "a retained executable demands one captured inspection..." rewritten: inspected cold build renders 2 texts once; plain build has `None`; inspected store hit compiles nothing in the build (`compile-consumer` 0, `llvm-emit` 0) and returns equal texts |
| T1.11-acc | `llvm-emit` for bsum falls >= 10% | measured-short (indicative -4.9%, shared machine; ruling R17) | Interleaved A/B parent image vs `f88412a6` image, bsum N=5 (`.buk/perf/ab-parent-t1-11`): private-edit `llvm-emit` 541.1 [513.5-648.8] -> 514.6 [481.5-587.3] ms (-4.9%); cold 2941.7 -> 2781.4 (-5.4%); dependency-warm 512.6 -> 538.2 (+5.0%, noise). Earlier sequential runs: 503.3 vs 499.4 ms | The coordinator re-measures on the quiet machine at the gate (R17). The run ended with the harness's 'settled identity changed' because tracked files were edited mid-run; both compiler images were fixed copies, so the samples stand |
| T1.13 | Write outputs only when they change | done | `NativeBuild.writeOutput` (root object: length, then SHA-256 of the existing file vs the bytes) and `copyOutput` (dependency objects, `.bki`, runtime payloads: length, then SHA-256 source vs destination); link unconditional | Staging materialization (`LibraryCompilationMemo.materialize`) writes into a fresh `buk-build-<guid>` directory per build, so no destination ever exists there: nothing to compare. CLI `.bki` copies always differ across processes (per-process ephemeral signer), so only objects and payloads skip in CLI builds |
| T1.13-test | Build twice: unchanged files' last-write times unchanged and contents equal; corrupted destination rewritten | done | `NativeOutputParityTests` "T1.13 a rebuild keeps unchanged outputs and rewrites corrupted and missing ones" (same-length corrupted `.bki`, truncated root object, deleted dependency object): passes with the change (TRX `.buk/test-results/c8dc00080b314bcc8bda7009c97ad084`, 23/23 with the goldens); fails before it (pre-T1.13 `NativeBuild.fs`: last-write time moved, TRX `.buk/test-results/a18394444d254175be4b413d130a46d7`) | |
| T1.13-acc | bsum unchanged build <= 0.75 s together with T1.12 | open | | |
| T1.12 | `ToolchainFileLease`; every route uses it; Linux discovery memoized per `PATH`; 1-second lease, separate `toolchainIdentity` hashing and LinkPlan's own hashing deleted | implemented-unverified | `74c40e05`: `src/Buk.Compiler/ToolchainFileLease.fs` (fsproj after `ChildProcess.fs`, `status/compiler-architecture.json` host files and lifetime text). Routes: `CompilationHost.toolchainIdentity` (load, `rootDiagnosticSource`, grants in `SemanticOperations`, `NumericPolicyService`, source-free routes via `toolchainObservation`), `link-system-hash`, SDK libraries, `LinkPlan.createManyWithNative`/`verify` (linker, native inputs, SDK, payloads, system libraries) through an `identity` reader; `NativeBuild` holds `ToolchainFileLease.hold ()` from `link-plan` through `link-execute` and payload copies; Linux `which clang` memoized per `PATH` value in `discoverLinker` | Deleted: `PinnedToolchainFingerprints` (one-second lease, timer, `DigestComputations`), `hostToolchainIdentity`, `CompilationHost.FileIdentity`/`localFileIdentity`/externs (moved into the lease), `toolchainIdentity`'s own stream hash (the name now denotes the one lease route), every `File.ReadAllBytes`/`OpenRead` hash in `LinkPlan`. Design note: a record is trusted only when its last-write and change times are older than 2 s before its hashing (racy-window rule, stricter than LK1's text; it only adds rehashes). The loader's snapshot hashes of native inputs/payloads (`Project.fs`, capacity-accounted `readNative`) are unchanged: they are input identity, not link verification |
| T1.12-test | Replace file rehashes; in-place write rehashes; held handle prevents write; equal tuple no rehash | done | `ToolchainFileLeaseTests` 10/10 (TRX `.buk/test-results/dcd66a674e6f4df0a2b5883853901896`): equal tuple (8 concurrent + 1) hashes once; replaced file with equal size and restored last-write rehashes (count 2); in-place same-size write with restored last-write rehashes (change time); racy write rehashes; link scope blocks write/delete/move and releases on dispose (Windows); disposed scope refuses; failures record nothing; junction retarget; alternate stream; same-length linker replacement fails `verifyLinkPlan` with LNK012. Same run: `BackendTests` 45, `CompilerPrimitiveInventoryTests` 18, `ImportAdmissionTests` 26, `LibraryArtifactCacheTests` 41, `NativeOutputParityTests` 23 (outputs unchanged), `OptimizationTests` 14; 177/177 | |
| T1.12-linux | `pwsh ./tools/buk.ps1 linux-test -Slice native` | open | | |
| T1.12-acc | `link-verify` span <= 15 ms for bsum | open | Parent: private-edit 107.5 ms, unchanged 92.7 ms (`.buk/perf/scale-parent`) | |
| T1.12-kill | A hostile replacement must rehash | done (not triggered) | Replacement with equal size and restored last-write time rehashes through the new file ID; in-place same-size write with restored last-write time rehashes through the change time; both tested above | |
| T1.10(b) | RA1 large repeats lower to memory; <= 64 unchanged | open | | |
| T1.10(b)-test | Corpus `[42; 4096]` u8/i32, `[Cell{..}; 4096]`; `BackendTests` rows kept and RA1 assertion updated | open | | |
| T1.10(b)-kill | Bytes unchanged for programs without large repeats | open | | |
| T1.10(b)-acc | `[42; 4096]` compiles in <= 2 s | open | | |

## Member evidence

| Obligation | Disposition | Evidence |
| --- | --- | --- |
| Identical outputs (diagnostics, `.bki`, objects) except RA1 programs | open | |
| `BackendTests`, `LibraryArtifactCacheTests`, native and link suites, `ImportAdmissionTests`, corpus `run/` sample | open | |
| `pwsh ./tools/buk.ps1 check` | open | |

## Failed hypotheses

None yet.
