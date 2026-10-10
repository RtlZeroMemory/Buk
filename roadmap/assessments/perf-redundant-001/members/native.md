# PERF-REDUNDANT-001 member NATIVE: completion matrix

Member NATIVE of the Sprint 1 integration wave: T1.10(b), T1.11, T1.12, T1.13
(LLVM and native path, LK1). Branch `slice/perf-redundant-001-native`, base
`5ee3fece`. Order: T1.11, T1.13, T1.12, T1.10(b).

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <owner>)`.

## Tasks

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T1.11(a) | Skip the post-pipeline LLVM verify when no pass pipeline ran; keep it when one ran | open | | |
| T1.11(b) | In-memory object emission (`TargetMachineEmitToMemoryBuffer`); temp-file route deleted | open | | KILL: any memory/file byte difference keeps the file route |
| T1.11(c) | `Inspect: bool` build option; one emission captures both texts; lazies become `Result<string,_> option`; every reader migrated (tests, `bukc emit`, `measure`); lazy re-emission deleted | open | | ruling §10.2 T1.11(c) |
| T1.11-inv | Identical object bytes memory vs file: golden `tests/fixtures/perf-parity/t1-11.json` over bsum, Rift, Weave and a corpus sample, captured at the parent | open | | |
| T1.11-inv2 | Identical inspection text | open | | |
| T1.11-test | `BackendTests` (bytes equal across routes, inspection text equal); `LibraryArtifactCacheTests` | open | | |
| T1.11-acc | `llvm-emit` for bsum falls >= 10% | open | | indicative (shared machine, R4) |
| T1.13 | Write outputs only when they change: copies (length + SHA-256 source = destination) and in-memory bytes (length + SHA-256 of existing file); link unconditional | open | | |
| T1.13-test | Build twice: unchanged files' last-write times unchanged and contents equal; corrupted destination rewritten | open | | |
| T1.13-acc | bsum unchanged build <= 0.75 s together with T1.12 | open | | indicative (R4) |
| T1.12 | `ToolchainFileLease` (new file after `ChildProcess.fs`, architecture ledger); every toolchain/native-input/payload route uses it; Linux discovery memoized per `PATH`; delete the 1-second lease, `toolchainIdentity` and LinkPlan's own hashing | open | | LK1 |
| T1.12-test | Replace file (new file ID) rehashes; modify in place while not held rehashes; held handle prevents write (Windows); equal tuple no rehash (counter) | open | | |
| T1.12-linux | `pwsh ./tools/buk.ps1 linux-test -Slice native` | open | | |
| T1.12-acc | `link-verify` span <= 15 ms for bsum | open | | indicative (R4) |
| T1.12-kill | A hostile replacement must rehash | open | | KILL otherwise |
| T1.10(b) | RA1: repeats of > 64 flattened elements lower to memory (constant global + memcpy, memset, counted store loop); <= 64 unchanged byte for byte | open | | |
| T1.10(b)-test | Corpus `run/` `[42; 4096]` u8 and i32, `[Cell{..}; 4096]` struct repeat with exact reads; `BackendTests` rows kept, `[4096 x i32]` assertion updated under RA1 | open | | |
| T1.10(b)-kill | Bytes unchanged for programs without large repeats (t1-11 goldens) | open | | |
| T1.10(b)-acc | `[42; 4096]` compiles in <= 2 s | open | | indicative (R4) |

## Member evidence

| Obligation | Disposition | Evidence |
| --- | --- | --- |
| Identical outputs (diagnostics, `.bki`, objects) except RA1 programs | open | |
| `BackendTests`, `LibraryArtifactCacheTests`, native and link suites, `ImportAdmissionTests`, corpus `run/` sample | open | |
| `pwsh ./tools/buk.ps1 check` | open | |

## Failed hypotheses

None yet.
