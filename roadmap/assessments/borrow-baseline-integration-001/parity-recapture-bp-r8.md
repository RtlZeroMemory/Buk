# PERF parity golden recapture (ruling BP-R8)

Decided Sprint 1 output change, not a verdict change: ordinary builds declare `@__buk_runtime_instrumentation_none`
(the positive mode the mixed-mode refusal needs) and `CodegenPolicy.identity` carries `Instrumentation`, which re-keys
support helper symbols. Recapture commit: the one commit after `BP-R8 tooling`; base goldens are those of origin/main
`ef13ad251`. Capture: `BUK_PARITY_CAPTURE=<dir> pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~NativeOutputParityTests.T1.11|FullyQualifiedName~InterfaceRequestTests.T1.7|FullyQualifiedName~SourceParseTests.T4.2'`
(28/28) on tree content of `cb86db8ec` plus the capture tooling commit. Verification script: every key set equal to the
golden's; every changed key is a support partition, an executable or an LLVM text; every changed LLVM text with its one
`@__buk_runtime_instrumentation_none = constant i8 1` line removed equals the prior t4-6 decided-form hash
(`NativeOutputParity.decidedLlvm`, ported); no bucket object and no `.bki` payload changed; all 22 captured Std/probe
support objects of t1-7 contain the anchor symbol; t4-2 changes only by the new package below.

| Golden | Key | Old | New | Attribution |
| --- | --- | --- | --- | --- |
| t1-11 | `corpus/basic-exit.buk/corpus.exe` | `0b72d0b3ce288d7f` | `dd91e3b1b7c63472` | links the changed support partition |
| t1-11 | `corpus/basic-exit.buk/corpus.support.obj` | `aaa3187a9cb48aa4` | `d333c8053458d9b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/basic-exit.buk/optimized.ll` | `edf29099981a3849` | `92c8b43ca691a6f8` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/basic-exit.buk/raw.ll` | `ffe204f938314c7a` | `c4e1c5036447b515` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Runtime.support.obj` | `3f6696df6a88642b` | `eea0de7ee9f046a3` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Sys.Scheduling.support.obj` | `a7f81c9471b17d73` | `9b23575eaa655f7a` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/corpus.exe` | `2b4b6f750a1937a2` | `520d9c50983fb233` | links the changed support partition |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/corpus.support.obj` | `05be6cd341c56d29` | `233d5626fec58513` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/optimized.ll` | `efaa3f647cec6689` | `6db9745aab6fc2de` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/closure-environment/a35-await-taken-callable-local.buk/raw.ll` | `c2d876aa72dd621f` | `c5334cc72357b0b9` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/derive-structural.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/derive-structural.buk/corpus.exe` | `7d74554a4e5a66c2` | `d846836ac233c428` | links the changed support partition |
| t1-11 | `corpus/derive-structural.buk/corpus.support.obj` | `95eaf8ac0d183e49` | `e78a8172814d3b7b` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/derive-structural.buk/optimized.ll` | `2ec040dfc42cd859` | `1da0a6e1d1bb9070` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/derive-structural.buk/raw.ll` | `d1091ce1f8c7fcd6` | `7eac7cad52eef9e6` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/failure-set-generic.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/failure-set-generic.buk/corpus.exe` | `0f6f5e6f5b2726cb` | `56d7d7b9e0e894f1` | links the changed support partition |
| t1-11 | `corpus/failure-set-generic.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/failure-set-generic.buk/optimized.ll` | `cebfe23e0c675851` | `e1c3ae8e4bcecda8` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/failure-set-generic.buk/raw.ll` | `74b2af079fe0022e` | `117bd02b73c2ae8d` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/fixed-array-sum.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/fixed-array-sum.buk/corpus.exe` | `81a3a001ce138f31` | `0d52b6aa83a30458` | links the changed support partition |
| t1-11 | `corpus/fixed-array-sum.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/fixed-array-sum.buk/optimized.ll` | `da9a50397da15a07` | `c91c48a3ee26beb8` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/fixed-array-sum.buk/raw.ll` | `49a113fe011a95d0` | `b588989a4436dd32` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/floats/checked-conversion-matrix.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/floats/checked-conversion-matrix.buk/corpus.exe` | `c9b85352d43fa6a2` | `6eab70c5376522db` | links the changed support partition |
| t1-11 | `corpus/floats/checked-conversion-matrix.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/floats/checked-conversion-matrix.buk/optimized.ll` | `13b0c2ccf260e9d6` | `45eb3af5b063b641` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/floats/checked-conversion-matrix.buk/raw.ll` | `38b18095f49e3d56` | `c3d25021479b7ec7` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/generics/argument-snapshot-concrete-later-change.buk/corpus.exe` | `fa5744a2769fe51c` | `fd7c7a14f34f22e6` | links the changed support partition |
| t1-11 | `corpus/generics/argument-snapshot-concrete-later-change.buk/corpus.support.obj` | `297f0d5827df0d35` | `5337aa09855ad910` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/generics/argument-snapshot-concrete-later-change.buk/optimized.ll` | `8ec0d581598e4ba4` | `3dd03efc29376d11` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/generics/argument-snapshot-concrete-later-change.buk/raw.ll` | `1fc3efc86a9588e4` | `11baab96c2d8a489` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/corpus.exe` | `fdacf5c3b5d19533` | `927195a351054b14` | links the changed support partition |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/corpus.support.obj` | `dea0c8286276ab81` | `43d384bdfbe19a94` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/optimized.ll` | `cbe54eac102f9a40` | `ad593d1eff5b54a7` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/interpolation/all-scalar-displays.buk/raw.ll` | `8a9eb32419eb8a56` | `f52f7598f524bb02` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.IO.Buffered.support.obj` | `15cd7ddd28262619` | `3d55bcfef4602d0f` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/corpus.exe` | `6f18f7d0d313da7f` | `7652371e3dc8d020` | links the changed support partition |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/corpus.support.obj` | `0a3b14d501808627` | `067e163da77c486d` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/optimized.ll` | `6147d2d82eef6e84` | `9ea05b809afbf7cb` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/io-lines/capacity-plus-one-grows.buk/raw.ll` | `76b58a65e627bab0` | `98989610e7fba7f1` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/iterator-map-filter-collect.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/iterator-map-filter-collect.buk/corpus.exe` | `bbe0aac6a2463fae` | `44957c3e9a91220a` | links the changed support partition |
| t1-11 | `corpus/iterator-map-filter-collect.buk/corpus.support.obj` | `acfd817d5acc3b2d` | `44ce7b9298603256` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/iterator-map-filter-collect.buk/optimized.ll` | `c5d8b9d7b8378c94` | `538c0d4391a493e2` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/iterator-map-filter-collect.buk/raw.ll` | `2ac8429b6ed07834` | `68983d96ad0fd68f` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/modules-three/corpus.exe` | `118e943a7c23ebed` | `c29b5a7f71eae2c5` | links the changed support partition |
| t1-11 | `corpus/modules-three/corpus.support.obj` | `297f0d5827df0d35` | `5337aa09855ad910` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/modules-three/optimized.ll` | `144d00fad14530a4` | `9af3e8fc74af36cf` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/modules-three/raw.ll` | `edd45b4841969ab9` | `e7439f28afe2db61` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/panic-exit-code.buk/corpus.exe` | `48f880b18ae6a04e` | `f76909453a635cf4` | links the changed support partition |
| t1-11 | `corpus/panic-exit-code.buk/corpus.support.obj` | `297f0d5827df0d35` | `5337aa09855ad910` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/panic-exit-code.buk/optimized.ll` | `e32d980af88d3e75` | `6ceeeac0c9fecd8c` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/panic-exit-code.buk/raw.ll` | `35ea266d144e5f60` | `88c802673a23e8b9` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/recursive-storage/array-of-option-box.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/recursive-storage/array-of-option-box.buk/corpus.exe` | `7001e88fedda6290` | `a9bd7e0d4319231c` | links the changed support partition |
| t1-11 | `corpus/recursive-storage/array-of-option-box.buk/corpus.support.obj` | `acfd817d5acc3b2d` | `44ce7b9298603256` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/recursive-storage/array-of-option-box.buk/optimized.ll` | `6626060bdc504baf` | `1804e45731054db2` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/recursive-storage/array-of-option-box.buk/raw.ll` | `46f2314f41b3d872` | `c15060c9f768c6c8` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/repeat-arrays/repeat-small.buk/corpus.exe` | `3cd75b1d16e11b90` | `3e4529af45640527` | links the changed support partition |
| t1-11 | `corpus/repeat-arrays/repeat-small.buk/corpus.support.obj` | `aaa3187a9cb48aa4` | `d333c8053458d9b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/repeat-arrays/repeat-small.buk/optimized.ll` | `c49f7d84c4db14cf` | `7f167398c18496eb` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/repeat-arrays/repeat-small.buk/raw.ll` | `4f56d5994d415440` | `0b0e091883ca859b` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/corpus.exe` | `f000d523e45940cb` | `37e8f79a753e44ce` | links the changed support partition |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/corpus.support.obj` | `65ac8bbee8b80ba8` | `5395a6d2888bffc8` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/optimized.ll` | `546928ebf3667c39` | `0ec57b97ac7d5d0d` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/scalars/atomic-new-widths.buk/raw.ll` | `e2e0e62181768248` | `d1fa3e1197fac01a` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/std-kernel/option-eq-ord.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/std-kernel/option-eq-ord.buk/corpus.exe` | `227fae555df17910` | `2d9f16d9d10ffd35` | links the changed support partition |
| t1-11 | `corpus/std-kernel/option-eq-ord.buk/corpus.support.obj` | `95eaf8ac0d183e49` | `e78a8172814d3b7b` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/std-kernel/option-eq-ord.buk/optimized.ll` | `2a07c023eda45ff8` | `58668bbeaacfa28a` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/std-kernel/option-eq-ord.buk/raw.ll` | `cf9b25ebaaa55837` | `0f68f7d93252373f` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/corpus.exe` | `19ae69fd38297176` | `0d7d68e11816049a` | links the changed support partition |
| t1-11 | `corpus/stdout-hello.buk/corpus.support.obj` | `dea0c8286276ab81` | `43d384bdfbe19a94` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/stdout-hello.buk/optimized.ll` | `a7abf4d090d2a001` | `3427ab17ea4fbc5c` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/stdout-hello.buk/raw.ll` | `26fa5ec9e300db63` | `bcf11c33460cee59` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/corpus.exe` | `0d78ba7dbe60d72f` | `969489c425bd4821` | links the changed support partition |
| t1-11 | `corpus/text/display-owned-string.buk/corpus.support.obj` | `be1565df51fc902c` | `3ec537d83743bd02` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/text/display-owned-string.buk/optimized.ll` | `663c3fa3a28a8753` | `35fc68602962969a` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/text/display-owned-string.buk/raw.ll` | `8b319428cf39f86b` | `2819419d53717012` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/typed-failure-catch.buk/corpus.exe` | `0c1ae16f1cd5047f` | `015110a1c7df950b` | links the changed support partition |
| t1-11 | `corpus/typed-failure-catch.buk/corpus.support.obj` | `297f0d5827df0d35` | `5337aa09855ad910` | support partition: anchor + re-keyed helpers |
| t1-11 | `corpus/typed-failure-catch.buk/optimized.ll` | `120d9897b90e6d99` | `f1c4ebf5b0f11704` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `corpus/typed-failure-catch.buk/raw.ll` | `fff89a3f05c86616` | `c48b3f002cbb5dd7` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `dogfood/Rift/Buk.Rift.exe` | `03220bdb85d0b050` | `33bf409ab20c235c` | links the changed support partition |
| t1-11 | `dogfood/Rift/Buk.Rift.support.obj` | `fa006b71236ca3ce` | `16d01774b36a1301` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Rift/optimized.ll` | `a7f5bac03c749955` | `774155dc4ea7f790` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `dogfood/Rift/raw.ll` | `4d15933189dc0b46` | `55769cc3186e76dc` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `dogfood/Weave/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/Buk.Weave.exe` | `67a00b436da2c4d4` | `c07138cb3544d515` | links the changed support partition |
| t1-11 | `dogfood/Weave/Buk.Weave.support.obj` | `7de74d991e1509c1` | `85245494c4fc8f04` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/Weave/optimized.ll` | `467092233092b744` | `0ad6a94daa8ebcbf` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `dogfood/Weave/raw.ll` | `b4e10e141e9fdb39` | `94a6d779a451abca` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `dogfood/bsum/Buk.Bsum.exe` | `9b808e10c94b84f1` | `6a1295d4d74d81b6` | links the changed support partition |
| t1-11 | `dogfood/bsum/Buk.Bsum.support.obj` | `d91ca76a1306d379` | `0754837c54aa8d2d` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-11 | `dogfood/bsum/optimized.ll` | `d27dc842ae49f1da` | `59661b56f2b01279` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `dogfood/bsum/raw.ll` | `45523c2c030c4cfd` | `f7c33541eaefefbc` | LLVM text: anchor-stripped decided form equals t4-6 |
| t1-11 | `o2/dogfood/bsum/Buk.Bsum.exe` | `961e0c782758ee13` | `ebd5bb90652b23a1` | links the changed support partition |
| t1-11 | `o2/dogfood/bsum/Buk.Bsum.support.obj` | `910252b7cffbda37` | `f2d0e6645b534ea0` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.IO.support.obj` | `0ab6c2b040ac2552` | `869b75d2b3a8c01b` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Kernel.support.obj` | `5fe0e6eb3d72ca08` | `9bb6ca7cd273bffe` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Platform.support.obj` | `4e04a65937cb5432` | `b763c8528077a80f` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Sys.Arguments.support.obj` | `07a7a3fec3a93ca2` | `eecfe3e45a6154eb` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Sys.Console.support.obj` | `f81cbba55aaa257f` | `88729b7d9cd2957d` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Sys.Environment.support.obj` | `3e62f42b545eae12` | `819c7afd4da19078` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Sys.Files.support.obj` | `772d6545c87c0810` | `4fe90dae9b2bcacf` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Sys.Process.support.obj` | `c30aec2d5d833493` | `3283a320b4298393` | support partition: anchor + re-keyed helpers |
| t1-11 | `o2/dogfood/bsum/Buk.Std.Sys.Time.support.obj` | `e1ac3b0860a45532` | `f2fb5354e999000a` | support partition: anchor + re-keyed helpers |
| t1-7 | `probe/t17-probe.support.obj` | `79dc05efcc328ee6` | `be293264cc77f389` | support partition: anchor + re-keyed helpers |
| t1-7 | `probe/test.support.obj` | `00f9383c1bb75edb` | `18ff8203970f9119` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.IO.Buffered.support.obj` | `15cd7ddd28262619` | `3d55bcfef4602d0f` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Json.support.obj` | `4609e5c73786c19b` | `3ca13d8aa5af5128` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Runtime.support.obj` | `3f6696df6a88642b` | `eea0de7ee9f046a3` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Scheduling.support.obj` | `a7f81c9471b17d73` | `9b23575eaa655f7a` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Testing.support.obj` | `fbeb0a7a4a084b0b` | `96f3262dadf036fc` | support partition: anchor + re-keyed helpers |
| t1-7 | `std/Buk.Std.Thread.support.obj` | `2fddb28007f3d744` | `2a0f63fe936545c5` | support partition: anchor + re-keyed helpers |
| t4-6 | `corpus/basic-exit.buk/optimized.ll` | `07fd21ba48d6a95a` | `7b33cd8b9d1f35fd` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/basic-exit.buk/raw.ll` | `78c501ee01cd1199` | `3d3bbbbf5c991af2` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/closure-environment/a35-await-taken-callable-local.buk/optimized.ll` | `1bbd2032bd614a06` | `8251d8301cee2d60` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/closure-environment/a35-await-taken-callable-local.buk/raw.ll` | `da693b2abcf4a919` | `666849a9c21c5cf7` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/derive-structural.buk/optimized.ll` | `6384e17d7717078a` | `fb65d5c1c38415a5` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/derive-structural.buk/raw.ll` | `6fbed40446ba7ae1` | `e433f95e3e143cd1` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/failure-set-generic.buk/optimized.ll` | `01fb454fec9ad0fe` | `6b3b13d7ac7bc7a8` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/failure-set-generic.buk/raw.ll` | `31b0924d9c36fae0` | `ac2a08aecd943550` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/fixed-array-sum.buk/optimized.ll` | `8fbc303b6d10aa84` | `8b53eaff8751fd3e` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/fixed-array-sum.buk/raw.ll` | `1af7d70921540d5b` | `e1056e43a0a095a6` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/floats/checked-conversion-matrix.buk/optimized.ll` | `b9b7c6108e980671` | `ca65f936ffbd97a7` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/floats/checked-conversion-matrix.buk/raw.ll` | `7b53123c0e6f9e81` | `46a37742d8d808bb` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/generics/argument-snapshot-concrete-later-change.buk/optimized.ll` | `3fcd39db8146c33f` | `433d96fccec19140` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/generics/argument-snapshot-concrete-later-change.buk/raw.ll` | `d808c60c0a815d3b` | `102b0182cdba0abd` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/interpolation/all-scalar-displays.buk/optimized.ll` | `e3e706f2a380ecd3` | `04047b1b7b3d8291` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/interpolation/all-scalar-displays.buk/raw.ll` | `111a33609fce0e81` | `0e5a01ed4139d195` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/io-lines/capacity-plus-one-grows.buk/optimized.ll` | `107b7803ffe06b98` | `ff3f4c410b3e15ed` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/io-lines/capacity-plus-one-grows.buk/raw.ll` | `c8849a54563bd0f6` | `18c716eddd46a793` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/iterator-map-filter-collect.buk/optimized.ll` | `20e4765607faaac0` | `92dff7f4699df5f2` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/iterator-map-filter-collect.buk/raw.ll` | `20c9a02f50aa426c` | `b70b2b895161aa40` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/modules-three/optimized.ll` | `6f5cbf0ad398d606` | `50ea174ead25baa3` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/modules-three/raw.ll` | `2a159432e7120a43` | `8274ebc6e2c38c4a` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/panic-exit-code.buk/optimized.ll` | `6e941d51151b976f` | `2489f61743f402f7` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/panic-exit-code.buk/raw.ll` | `7c8bfe0b9487233e` | `bd91d8b641dca0c2` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/recursive-storage/array-of-option-box.buk/optimized.ll` | `e08c331049a1e172` | `61eb0d7796233b6a` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/recursive-storage/array-of-option-box.buk/raw.ll` | `e3a1a1ab57aaeddc` | `a0f00de004dd3036` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/repeat-arrays/repeat-small.buk/optimized.ll` | `c8bfbd6fe23d9664` | `df79e7186e326fbd` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/repeat-arrays/repeat-small.buk/raw.ll` | `8ea10646255aea72` | `a9b662fcb3a53558` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/scalars/atomic-new-widths.buk/optimized.ll` | `89fb3b966fdf57e6` | `95b5d2b8f7222c0b` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/scalars/atomic-new-widths.buk/raw.ll` | `9884e01db17ad3f0` | `e8e7ee4c5ecec9b5` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/std-kernel/option-eq-ord.buk/optimized.ll` | `899fa9b57e44743b` | `df122383c98c2e62` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/std-kernel/option-eq-ord.buk/raw.ll` | `2993661036165f50` | `2c84e7db9f4c2b07` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/stdout-hello.buk/optimized.ll` | `e312abb14e94ea6a` | `ae65e2cfd87d85d1` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/stdout-hello.buk/raw.ll` | `07dde1ab0902de0b` | `e2531dd390d422a3` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/text/display-owned-string.buk/optimized.ll` | `29bf0044fa9d96b5` | `be6564eebdbb854d` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/text/display-owned-string.buk/raw.ll` | `56b84a6473bd0026` | `751ef09043c82330` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/typed-failure-catch.buk/optimized.ll` | `a296a01144372563` | `30c64768637852dd` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `corpus/typed-failure-catch.buk/raw.ll` | `79ce87f4b0f8266f` | `6cb1264df05a25f5` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `dogfood/Rift/optimized.ll` | `d93c8fe2f96b8c4f` | `7a501839a95ac69a` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `dogfood/Rift/raw.ll` | `2ab0ebc1aec898de` | `cc861c38f6174668` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `dogfood/Weave/optimized.ll` | `6ccf9e1aa0922d9d` | `3540b0c778ece62b` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `dogfood/Weave/raw.ll` | `991585e7c214e10d` | `6e64fab92ee4a194` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `dogfood/bsum/optimized.ll` | `99a6f74c95da01e7` | `1f9d195e26144fa5` | decided text incl. anchor; anchor-stripped equals old |
| t4-6 | `dogfood/bsum/raw.ll` | `646bba2caac797c4` | `8d147a1c61442a91` | decided text incl. anchor; anchor-stripped equals old |
| t4-2 | `tests/corpus/fail/borrow-baseline/multi-member-witness` | `—` | `3d763751de79e6cb` | new Sprint 1 CONTRACT corpus package (92nd tree), other 91 unchanged |

## BP-R41 addendum: t3-13 and t2-1 (missed by the BP-R8 capture)

The BP-R8 capture filter named only T1.11, T1.7 and T4.2, so the two other families that hash native
outputs, `WireClosureParityTests` T3.13 (`t3-13`) and `ImportFactsTests` T2.1 (`t2-1`), kept pre-anchor
rows. A sweep of every parity golden family on `3520ab7f3` (`Category=PerfParity|Category=WireClosure|Category=ImportFacts|Category=MirPlans|Category=MirWork`,
1116/1160, TRX `.buk/test-results/f9f174ab…`) failed only those 44 rows: 17 T3.13 and 27 T2.1 cases; every
other family passed. Capture: `BUK_PARITY_CAPTURE=<dir> pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~T3.13 corpus sample|FullyQualifiedName~T2.1 corpus sample|FullyQualifiedName~T2.1 dogfood'`
(66/66) at `3520ab7f3`; goldens-only commit `fb6e8ac95`. Verification: each captured key set equals its golden's (t3-13
211, t2-1 560); every changed key is a support partition or an executable; no closure, bucket object,
`.bki` payload or diagnostics row changed. Every changed Std support object (35 in t3-13, 134 in
t2-1) moves from exactly the old to exactly the new hash of the same object in the t1-11/t1-7 table above;
the remaining support rows are the program's own support partition (`corpus.support.obj`,
`borrow-cleanup-generic.support.obj`), whose bucket objects are unchanged. Hashes below are the first 16 hex digits.

| Golden | Key | Old | New | Attribution |
| --- | --- | --- | --- | --- |
| t3-13 | `corpus/check/generic-requires.buk/corpus.exe` | `0a201183cca6ab25` | `796e248fb4fcf119` | links the changed support partitions |
| t3-13 | `corpus/check/generic-requires.buk/corpus.support.obj` | `297f0d5827df0d35` | `5337aa09855ad910` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/check/memory-safety/interface-result-shared-source.buk/corpus.exe` | `108a8fe86372fbe4` | `7c01f3f40316baea` | links the changed support partitions |
| t3-13 | `corpus/check/memory-safety/interface-result-shared-source.buk/corpus.support.obj` | `aaa3187a9cb48aa4` | `d333c8053458d9b2` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/check/modules-alias-beside-conformed-type/corpus.exe` | `ab0afc9763648cb7` | `607ed63ea0f501fe` | links the changed support partitions |
| t3-13 | `corpus/check/modules-alias-beside-conformed-type/corpus.support.obj` | `aaa3187a9cb48aa4` | `d333c8053458d9b2` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/borrow-fix-g10r2/generic-body-ownedarray.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/borrow-fix-g10r2/generic-body-ownedarray.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/borrow-fix-g10r2/generic-body-ownedarray.buk/corpus.exe` | `201873eb90752e3c` | `13f665499542de2b` | links the changed support partitions |
| t3-13 | `corpus/run/borrow-fix-g10r2/generic-body-ownedarray.buk/corpus.support.obj` | `8aa401a755f2462f` | `be8fdbcf1a44627d` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t3-13 | `corpus/run/borrow-fix-g4b2b2b/g4b2b2b-list-full-addreserved-after-next-panics.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/borrow-fix-g4b2b2b/g4b2b2b-list-full-addreserved-after-next-panics.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/borrow-fix-g4b2b2b/g4b2b2b-list-full-addreserved-after-next-panics.buk/corpus.exe` | `fe33f11b43aef7af` | `ce7c0f8e208c19eb` | links the changed support partitions |
| t3-13 | `corpus/run/borrow-fix-g4b2b2b/g4b2b2b-list-full-addreserved-after-next-panics.buk/corpus.support.obj` | `48fefd3576030802` | `88af42cc2a5a8132` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t3-13 | `corpus/run/borrow-fix-g6c/call-result-reads-owner-in-if.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/borrow-fix-g6c/call-result-reads-owner-in-if.buk/corpus.exe` | `8b985f8a4c7ffafa` | `5dd0b57763d92324` | links the changed support partitions |
| t3-13 | `corpus/run/borrow-fix-g6c/call-result-reads-owner-in-if.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/box-take/aggregate-tuple-valid.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/box-take/aggregate-tuple-valid.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/box-take/aggregate-tuple-valid.buk/corpus.exe` | `8ca787151e4e49fc` | `92c0915a270cd011` | links the changed support partitions |
| t3-13 | `corpus/run/box-take/aggregate-tuple-valid.buk/corpus.support.obj` | `8aa401a755f2462f` | `be8fdbcf1a44627d` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t3-13 | `corpus/run/edge-reclaim/catch-moved-aggregate.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/edge-reclaim/catch-moved-aggregate.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/edge-reclaim/catch-moved-aggregate.buk/corpus.exe` | `5531ba65de3d76d6` | `73371c41cdf20f48` | links the changed support partitions |
| t3-13 | `corpus/run/edge-reclaim/catch-moved-aggregate.buk/corpus.support.obj` | `48fefd3576030802` | `88af42cc2a5a8132` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t3-13 | `corpus/run/interpolation/public-radix-128-panics.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/interpolation/public-radix-128-panics.buk/corpus.exe` | `beb2c76e3eefb641` | `7e8f88b3f9fd4236` | links the changed support partitions |
| t3-13 | `corpus/run/interpolation/public-radix-128-panics.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/callable-borrow-contract-take-argument.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/callable-borrow-contract-take-argument.buk/corpus.exe` | `823f5a859eb8c1b1` | `7ae01e2d5a878ca6` | links the changed support partitions |
| t3-13 | `corpus/run/memory-safety/callable-borrow-contract-take-argument.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/g11b/other-root-check-control.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/g11b/other-root-check-control.buk/corpus.exe` | `16c75f817bf3cbb2` | `acddfa87420fa9ea` | links the changed support partitions |
| t3-13 | `corpus/run/memory-safety/g11b/other-root-check-control.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/g3b2-u06-is-option-temp-binding.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/g3b2-u06-is-option-temp-binding.buk/corpus.exe` | `ce5eabaf3464ad47` | `51b73a47a9fa81ae` | links the changed support partitions |
| t3-13 | `corpus/run/memory-safety/g3b2-u06-is-option-temp-binding.buk/corpus.support.obj` | `95eaf8ac0d183e49` | `e78a8172814d3b7b` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/g4b2d-guard-loop-backedge-definite-kill-valid.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/g4b2d-guard-loop-backedge-definite-kill-valid.buk/corpus.exe` | `a66049762f13b1b3` | `3ebe240be9311a8c` | links the changed support partitions |
| t3-13 | `corpus/run/memory-safety/g4b2d-guard-loop-backedge-definite-kill-valid.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/shared-downgrade-generic-var-holder-token.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/memory-safety/shared-downgrade-generic-var-holder-token.buk/corpus.exe` | `28d51f500809dc08` | `ef01b89ea5ac97f1` | links the changed support partitions |
| t3-13 | `corpus/run/memory-safety/shared-downgrade-generic-var-holder-token.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/corpus.exe` | `44985f50cbe51dce` | `ce298b48d07f5039` | links the changed support partitions |
| t3-13 | `corpus/run/recursive-storage/bounded-template-explicit-disposal.buk/corpus.support.obj` | `86f8431e59569c96` | `d3dc54c7c101f949` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t3-13 | `corpus/run/relations/nested-element-store-retention.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/relations/nested-element-store-retention.buk/corpus.exe` | `d006415b93b460df` | `3b3f08c428c11627` | links the changed support partitions |
| t3-13 | `corpus/run/relations/nested-element-store-retention.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/views/look-receiver-view-into-move-only-self.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t3-13 | `corpus/run/views/look-receiver-view-into-move-only-self.buk/corpus.exe` | `7069f47b188039fd` | `f51e109413799350` | links the changed support partitions |
| t3-13 | `corpus/run/views/look-receiver-view-into-move-only-self.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-aliases/arm-change-mutview-field-return.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-aliases/arm-change-mutview-field-return.buk/corpus.exe` | `baf9b799ae82883e` | `e4c5b117885ca928` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-aliases/arm-change-mutview-field-return.buk/corpus.support.obj` | `da07c2ab7a729965` | `695cb1d368de0794` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-aliases/c03-var-holder-is-token-let-alias-look.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-aliases/c03-var-holder-is-token-let-alias-look.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-aliases/c03-var-holder-is-token-let-alias-look.buk/corpus.exe` | `beb90f245c68aadc` | `83c49add939ee63d` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-aliases/c03-var-holder-is-token-let-alias-look.buk/corpus.support.obj` | `ef359e25c6b0c3c5` | `5eb36fe55ea38c9d` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-cleanup/ib01-is-borrowed-owner.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-cleanup/ib01-is-borrowed-owner.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-cleanup/ib01-is-borrowed-owner.buk/corpus.exe` | `ddecbbdc559786f4` | `8365d01c89416961` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-cleanup/ib01-is-borrowed-owner.buk/corpus.support.obj` | `48fefd3576030802` | `88af42cc2a5a8132` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-cleanup/published-generic/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-cleanup/published-generic/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-cleanup/published-generic/borrow-cleanup-generic.exe` | `d05db7617e8ff63b` | `318a0435cd89fc72` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-cleanup/published-generic/borrow-cleanup-generic.support.obj` | `71bd5e1e5229c47d` | `d2684a1ee8306486` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-fix-g1c/generic-consume-outcome.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c/generic-consume-outcome.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c/generic-consume-outcome.buk/Buk.Std.Thread.support.obj` | `2fddb28007f3d744` | `2a0f63fe936545c5` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c/generic-consume-outcome.buk/corpus.exe` | `2376d68e4cd11d29` | `5938cd5d1e134952` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-fix-g1c/generic-consume-outcome.buk/corpus.support.obj` | `61c47b3de0d3bc7d` | `1673bd4c044d2f17` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Runtime.support.obj` | `3f6696df6a88642b` | `eea0de7ee9f046a3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Sys.Scheduling.support.obj` | `a7f81c9471b17d73` | `9b23575eaa655f7a` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/corpus.exe` | `7d0d2dbb62dd3246` | `f18566762cb032f8` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk/corpus.support.obj` | `f52d7b78d796eaa5` | `d3c75107596bcdc6` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-fix-g1c2/thread-scope-send-failure.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/thread-scope-send-failure.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/thread-scope-send-failure.buk/Buk.Std.Thread.support.obj` | `2fddb28007f3d744` | `2a0f63fe936545c5` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g1c2/thread-scope-send-failure.buk/corpus.exe` | `b88246e42c7f07bc` | `36c4ca10108f42d6` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-fix-g1c2/thread-scope-send-failure.buk/corpus.support.obj` | `347505767b7ddd92` | `734f7cf04c213163` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/borrow-fix-g4b2b3/g4b2b3-vo-span-tuple-binding.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-fix-g4b2b3/g4b2b3-vo-span-tuple-binding.buk/corpus.exe` | `35298d0f780c6a88` | `4a782f4ff41d68f4` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-fix-g4b2b3/g4b2b3-vo-span-tuple-binding.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-typed-edges/iface-bounded-result-coerced.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/borrow-typed-edges/iface-bounded-result-coerced.buk/corpus.exe` | `191ce72cca440a0b` | `616ef769a64d23f1` | links the changed support partitions |
| t2-1 | `corpus/run/borrow-typed-edges/iface-bounded-result-coerced.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/corpus.exe` | `039799f916e85842` | `8f197803abdd707f` | links the changed support partitions |
| t2-1 | `corpus/run/box-take/two-boxes-each-once.buk/corpus.support.obj` | `86f8431e59569c96` | `d3dc54c7c101f949` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Runtime.support.obj` | `3f6696df6a88642b` | `eea0de7ee9f046a3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Sys.Scheduling.support.obj` | `a7f81c9471b17d73` | `9b23575eaa655f7a` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/corpus.exe` | `aa09cde70d504a3c` | `b7dc4f861f3c747c` | links the changed support partitions |
| t2-1 | `corpus/run/closure-environment/a35-await-taken-callable-use.buk/corpus.support.obj` | `05be6cd341c56d29` | `233d5626fec58513` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/corpus.exe` | `149f2e9d7de1248b` | `15a61fcd0efc15c4` | links the changed support partitions |
| t2-1 | `corpus/run/failure/fallible-main-display-owned.buk/corpus.support.obj` | `e3f56643c6e56b5d` | `731a5ff98dd244d0` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/corpus.exe` | `2b0a261c04b352a2` | `2f56b23eb1dc1b1a` | links the changed support partitions |
| t2-1 | `corpus/run/interpolation/bare-defaults-and-maximum-precision.buk/corpus.support.obj` | `dea0c8286276ab81` | `43d384bdfbe19a94` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/public-radix-0-panics.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/interpolation/public-radix-0-panics.buk/corpus.exe` | `c88d3d90313b8bc8` | `9432ba7d9d856d9b` | links the changed support partitions |
| t2-1 | `corpus/run/interpolation/public-radix-0-panics.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.IO.Buffered.support.obj` | `15cd7ddd28262619` | `3d55bcfef4602d0f` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Memory.support.obj` | `876881a5b7a5592b` | `3b943e4e43503367` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/corpus.exe` | `172ab511dda34921` | `e1874e21a983af47` | links the changed support partitions |
| t2-1 | `corpus/run/io-lines/growing-across-reads.buk/corpus.support.obj` | `0a3b14d501808627` | `067e163da77c486d` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/carried-loan-stated-retention-no-store.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/carried-loan-stated-retention-no-store.buk/corpus.exe` | `c55840fb906663b2` | `741b2fe1bc2b2290` | links the changed support partitions |
| t2-1 | `corpus/run/memory-safety/carried-loan-stated-retention-no-store.buk/corpus.support.obj` | `acfd817d5acc3b2d` | `44ce7b9298603256` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/g11c/excl-interface-result-control.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/g11c/excl-interface-result-control.buk/corpus.exe` | `675e49ea225eaaae` | `fa2c9dcc69ba9ccf` | links the changed support partitions |
| t2-1 | `corpus/run/memory-safety/g11c/excl-interface-result-control.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/g3b4-fr27-order-copy-reversed.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/g3b4-fr27-order-copy-reversed.buk/corpus.exe` | `85828aebcbdbca3b` | `17817c748e4aca76` | links the changed support partitions |
| t2-1 | `corpus/run/memory-safety/g3b4-fr27-order-copy-reversed.buk/corpus.support.obj` | `acfd817d5acc3b2d` | `44ce7b9298603256` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/g9b-valid-take-nested-whole-field-store.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/g9b-valid-take-nested-whole-field-store.buk/corpus.exe` | `a945d3b3e201a9f9` | `f38ee08aa53165b2` | links the changed support partitions |
| t2-1 | `corpus/run/memory-safety/g9b-valid-take-nested-whole-field-store.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/take-inline-view-beside-view.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/memory-safety/take-inline-view-beside-view.buk/corpus.exe` | `d1645fa505be3ead` | `7ac213a182a8f090` | links the changed support partitions |
| t2-1 | `corpus/run/memory-safety/take-inline-view-beside-view.buk/corpus.support.obj` | `ce50add0aaabfc55` | `a4a718b23ceeb448` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-imports/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-imports/corpus.exe` | `d9ad4be3172d1e46` | `19b7eddcc3a9de68` | links the changed support partitions |
| t2-1 | `corpus/run/modules-dependency-imports/corpus.support.obj` | `95eaf8ac0d183e49` | `e78a8172814d3b7b` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Runtime.support.obj` | `3f6696df6a88642b` | `eea0de7ee9f046a3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sync.support.obj` | `40c22740c4db2cdf` | `452adbd76edc338b` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Scheduling.support.obj` | `a7f81c9471b17d73` | `9b23575eaa655f7a` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Sync.Mutex.support.obj` | `06e014a9c3004cc4` | `50412fb800ce1f07` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Sync.RwLock.support.obj` | `2758820b2001e7c4` | `855b90877fab9048` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Threading.support.obj` | `835e7e3512140f32` | `a791bbb94f36de35` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/modules-dependency-same-name/corpus.exe` | `22966929cc4476bf` | `20b3412cfce72a16` | links the changed support partitions |
| t2-1 | `corpus/run/modules-dependency-same-name/corpus.support.obj` | `b4da4887c9f731bb` | `1f8267f299601a0c` | program support partition: anchor + re-keyed helpers (bucket objects unchanged) |
| t2-1 | `corpus/run/recursive-storage/owned-callable-field-node.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/recursive-storage/owned-callable-field-node.buk/corpus.exe` | `348669c2e15f72c3` | `8846257e30169859` | links the changed support partitions |
| t2-1 | `corpus/run/recursive-storage/owned-callable-field-node.buk/corpus.support.obj` | `acfd817d5acc3b2d` | `44ce7b9298603256` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/store-reclaim/loop-restore-then-break.buk/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `corpus/run/store-reclaim/loop-restore-then-break.buk/corpus.exe` | `c357993827d2ec08` | `1fc10f95058ca376` | links the changed support partitions |
| t2-1 | `corpus/run/store-reclaim/loop-restore-then-break.buk/corpus.support.obj` | `acfd817d5acc3b2d` | `44ce7b9298603256` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Rift.exe` | `03220bdb85d0b050` | `33bf409ab20c235c` | links the changed support partitions |
| t2-1 | `dogfood/Rift/Buk.Rift.support.obj` | `fa006b71236ca3ce` | `16d01774b36a1301` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Rift/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/Weave/Buk.Weave.exe` | `67a00b436da2c4d4` | `c07138cb3544d515` | links the changed support partitions |
| t2-1 | `dogfood/Weave/Buk.Weave.support.obj` | `7de74d991e1509c1` | `85245494c4fc8f04` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Bsum.exe` | `9b808e10c94b84f1` | `6a1295d4d74d81b6` | links the changed support partitions |
| t2-1 | `dogfood/bsum/Buk.Bsum.support.obj` | `d91ca76a1306d379` | `0754837c54aa8d2d` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.IO.support.obj` | `89ef91168c28bdaa` | `85bd215cee20ca48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Kernel.support.obj` | `441c233e79fc3e3c` | `298bdcbd4c71ea48` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Platform.support.obj` | `e7efffb8e580716b` | `d39c959856ca4913` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Sys.Arguments.support.obj` | `fe51943b4a5b7586` | `28883d18e4e06544` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Sys.Console.support.obj` | `323cdb3346a0e7dc` | `d16fc808c7958ea3` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Sys.Environment.support.obj` | `cf89f66756e09735` | `30f0e89ecdcfff93` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Sys.Files.support.obj` | `9726080956f0d009` | `b843bd012def05b2` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Sys.Process.support.obj` | `666ee702d6e3879d` | `c18ec15d262bcb72` | Std support partition: same old/new pair as the BP-R8 table |
| t2-1 | `dogfood/bsum/Buk.Std.Sys.Time.support.obj` | `28f9a79257f9bee5` | `3e4c32dc6fbf20a1` | Std support partition: same old/new pair as the BP-R8 table |
