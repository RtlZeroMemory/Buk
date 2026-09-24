# S08 implemented-Std modernization acceptance

S08 completes the finite `STD-MODERN-001` sweep over the implemented Std package graph discovered from `lib/**/buk.toml`. The entry report at base `1f2c42d26e565273943193e2d1bb7545708751ff` found 19 roots, 30 production sources, 475 numeric-policy violations and 5/38 passing source-target qualifications. The settled strict report has inventory identity `c2efe30cbb12182a262c83cf5e2dae336cf3f3ad94d53c12f1b537da2fe9d24d`, zero violations and 38/38 passing qualifications.

The immutable predecessor publication is the S07 `semantic-storage-reclaim` receipt `.buk/receipts/semantic-storage-reclaim/e41251059037ffb3f3a46630b93beea18f01b9f1-65b1428c5e13101d8e6bab15f5b5a9f640fc7eef25bb4980f5582fad730920f7.json`, SHA256 `e8c7eed1298e8cc4e145ec83552e805be26c91ce1a79eea784526373a7ec9f43`. It establishes the entry base; it is not substituted for S08 qualification.

## Exact production-source inventory

`KEEP` means the source remains the one greenfield owner after self-review. Files needing no textual edit were still compiled and qualified. Hashes are the exact source hashes in the settled compiler-backed strict report; the report itself is ignored candidate evidence and the terminal receipt re-executes the policy.

| Production source | SHA256 | Disposition |
| --- | --- | --- |
| `lib/Std.IO/src/io.buk` | `9ecf0cf96674e81fba073e10388450d5a40f3984ce92e7d1ed115f5c2e99b04e` | KEEP |
| `lib/Std.Json/src/json.buk` | `07e7ef91769375b1f3c0898bfbc5b04a58029f5446010d4bc1aa08644717c3eb` | KEEP |
| `lib/Std.Kernel/src/kernel.buk` | `2c8f74bfe5813e9592bd20ecaeefdf4a25f7e3e451b64d8aff12f084c895d06c` | KEEP |
| `lib/Std.Memory/src/memory.buk` | `d9db41f8a70f1c5c6c6fbb698ebbf6b808e9b51661e18b4c290a590c760f1852` | KEEP |
| `lib/Std.Platform/src/linux.buk` | `b498d7e6094e2e48a37f1abb2c6e699e0def9e2ec649e57ca1645a1c14255fba` | KEEP |
| `lib/Std.Platform/src/windows.buk` | `cadd68a329730ab200aab2dc8cefdca1ae535516d3f8c2dc17c7ad310521e16e` | KEEP |
| `lib/Std.Runtime/src/runtime.buk` | `8c090af5fb07c8e23760e3b75721cbd72161d551bdc1fa5b0e5b171ece2a8d6c` | KEEP |
| `lib/Std.Sync/src/sync.buk` | `f7fec668db98867da7d0fee27227ce753c7bf2f1062b7855817d352a4781928f` | KEEP |
| `lib/Std.Sys.Arguments/src/linux.buk` | `b8b114face152688fa636080b40b8134e37cdeeaa82115565d3122d2fa7afda0` | KEEP |
| `lib/Std.Sys.Arguments/src/windows.buk` | `ffad2703ff232a3ff835af1023794be75d81eb8058be4f2e9a985226bc60f906` | KEEP |
| `lib/Std.Sys.Console/src/linux.buk` | `7fd936453fee8cb3a87aa1982b88a171353152df95d2b5c36a23c31fc889d0fc` | KEEP |
| `lib/Std.Sys.Console/src/windows.buk` | `7363a0aee1578211572108a0a4bb5e4710ee431c9928711d6c31d020fb0cb253` | KEEP |
| `lib/Std.Sys.Environment/src/linux.buk` | `9720e3fb05514902295878f6c5b2222d0685f6a259822bb8e1a36c7daa0f34a8` | KEEP |
| `lib/Std.Sys.Environment/src/windows.buk` | `a3b6f0d76d5e109b0aef72862e619c60bfd968564d514655a7004397b58949bc` | KEEP |
| `lib/Std.Sys.Files/src/linux.buk` | `fdd307481e68677d6d6fa295661ad4102a191b181df4eaad123c5014363bb6e8` | KEEP |
| `lib/Std.Sys.Files/src/windows.buk` | `17bb5392fbc16f3388540651923fee2d5eed09a3fac9f6a41d2f985e6276738b` | KEEP |
| `lib/Std.Sys.Process/src/linux.buk` | `c612830553cbc11cbe9dc06ca76eeafde7246af42d2e6697c3cc1dcd6f655c71` | KEEP |
| `lib/Std.Sys.Process/src/windows.buk` | `6631c5bdaca70e82aadc17be4096af62910275ef61dbf7bc3ca590cb17d7f2ab` | KEEP |
| `lib/Std.Sys.Scheduling/src/linux.buk` | `356aa5222483c83d6f5ed4fac2dfcb845edd13e19779740b08210317217f0161` | KEEP |
| `lib/Std.Sys.Scheduling/src/windows.buk` | `59ea84059397c83f0dc5dffeef8d87bfdb2c36052f3b973ec7ca27c6e051e03f` | KEEP |
| `lib/Std.Sys.Sync.Mutex/src/linux.buk` | `7fd7698a1c5a665597e1508dfcab272ab2808cbc1ef665e3477933a6c3b864b8` | KEEP |
| `lib/Std.Sys.Sync.Mutex/src/windows.buk` | `b59e0969e6a5a862f52b9ec0a26387cbc2981cf946eea13ff409b8df2c1f8eda` | KEEP |
| `lib/Std.Sys.Sync.RwLock/src/linux.buk` | `1caef0bbea6c3e8deacf08365743ec8b7bec2089d9203282c469427efc9db300` | KEEP |
| `lib/Std.Sys.Sync.RwLock/src/windows.buk` | `566c13c1737e0fabde48e88a6163332790f5cedebbf4c9d9c75f170f110aa3e3` | KEEP |
| `lib/Std.Sys.Threading/src/linux.buk` | `9176802cd5d81eb5f635b79c2ec147908a7cf78e88813f9f24eaaa7172e799ca` | KEEP |
| `lib/Std.Sys.Threading/src/windows.buk` | `071f290b2fdb2dcd68534f28bc53b10e1be12ddbc5771ff987c00313d14851db` | KEEP |
| `lib/Std.Sys.Time/src/linux.buk` | `ba38c9606339ce65206038e7663ca06bfda7d48e4261dae23f561ea2b2a0072b` | KEEP |
| `lib/Std.Sys.Time/src/windows.buk` | `717382dc5d9720f8e7068492e600e7e1506eb7156b4b92bed3d8fae30eb38e34` | KEEP |
| `lib/Std.Testing/src/testing.buk` | `b7324bbaf8761f7035b01b3db5ec5e576ede90bbec2462e3f3b18d345ea17814` | KEEP |
| `lib/Std.Thread/src/thread.buk` | `12e2c0cd59b4b3db86a8be1f18d358e7546f856a83f6c8a69663aea7efc6ff71` | KEEP |

## Acceptance-to-evidence map

| Acceptance | Evidence |
| --- | --- |
| Complete implemented inventory | Manifest discovery found 19 roots and 30 sources; the strict report records every exact source hash above. No generated production source or target variant is excluded. |
| Semantic numeric constants | Compiler-backed `numeric-policy -Strict` reports zero violations. Values name protocol, ABI, capacity, index, count, status, time and ownership roles; no Zero/One catalog, suppression, wrapper, cast concealment or frozen allowance was added. |
| Honest target qualification | Ordinary library compilation passes all 38 Windows/Linux source-target qualifications with authenticated exact authority inputs. This is source compilation evidence; native execution remains the terminal host lane. |
| Permanent strict integration | `semantic-generics-interfaces` and `stdlib-core` both select `numericPolicyMode: strict`; freshness-only checking is not used as acceptance. |
| Runtime included | The entire existing `Std.Runtime` source is in the inventory and qualification. The aggregate request required 2,795,627 MIR work, so the shared bounded ceiling was raised from 1,000,000 to 10,000,000; the existing exact/exceeded aggregate-budget regression remains the owner of fail-closed accounting. |
| Source ergonomics | Genuine IO/error translation catches, Sync state restoration, split-phase `Operation`, explicit resource `use`, bodyless Iterator relations and narrow reasoned unsafe/FFI blocks remain. No absent Runtime/Iterator/erasure API, forwarding wrapper, alternate package route or compatibility owner was invented. |
| Review policy | The writer applied both Buk source standards and the F# standard. Independent per-slice review is honestly deferred under `deferred-combined`; no reviewer report is claimed. |

The terminal `stdlib-core` S3 is the publication gate and owns the full Windows test/verifier/native evidence plus regenerated strict numeric report. Linux native execution is not claimed by this Windows worker. Remaining Runtime breadth, source-free fresh-process qualification, advanced Iterator/error materialization, writable-file work, Channel completion and Beacon remain separate post-queue lanes.
