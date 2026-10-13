# Runtime oracle completion matrix

Every disposition is provisional. IMPLEMENTED means code/test construction, not passing evidence.

| ID | Obligation | Disposition | Evidence / open acceptance |
| --- | --- | --- | --- |
| O01 | H08 exact source / distinct control image | IMPLEMENTED | Control seam and paired 42/221 test; execution pending. |
| O02 | raw free/read paired control | IMPLEMENTED | Native fixture uses HeapAlloc/HeapFree disabled and real emitted owner enabled; actual pin pending. |
| O03 | c1 escaped-claim payload read | IMPLEMENTED | Tracked c1-read fixture and paired poison-dependent test; execution pending. |
| O04 | valid sizes 0/1/alignment/multiple blocks | IMPLEMENTED | Native size matrix and reuse test; execution pending. |
| O05 | allocation/resize failure preservation | IMPLEMENTED | Actual max-size allocation/resize refusal boundaries; original-live test; execution pending. |
| O06 | unobserved/self-compared/elided reads | IMPLEMENTED | Volatile unobserved/self-compared reads and native -O2 unused read; execution pending. |
| O07 | interior and adjacent stale writes | IMPLEMENTED | Entire retired payload and front/end guards affect exit125; execution pending. |
| O08 | no reuse through intervening allocations | IMPLEMENTED | 100 intervening physical allocations; execution pending. |
| O09 | duplicate/unknown/provider/context injections | IMPLEMENTED | Native duplicate/unknown tests plus actual local capability raw-pointer/FFI corruption producer experiment; REPAIR test evidence, source/native reach unresolved pending execution. |
| O10 | growth move/prefix/read/write old | IMPLEMENTED | Native move/prefix/stale-write matrix and multiple-growth Scratch source; execution pending. |
| O11 | same/shrink/null/zero resize | IMPLEMENTED | Every nonnull resize moves; null path uses existing System allocate branch; execution pending. |
| O12 | fall-through/nested lexical Scratch | IMPLEMENTED | StorageDead hooks and existing ScratchStorageTests; execution pending. |
| O13 | break/continue/reentry/capacity/alignment | IMPLEMENTED | Actual StorageDead plus terminal hooks and existing tests; execution pending. |
| O14 | return-local vs caller-owned region | IMPLEMENTED | Function-local ScratchSlots only; paired source return tests; execution pending. |
| O15 | typed fail/catch/unarmed initializer | IMPLEMENTED | Null-initialized contexts and after-payload terminal hooks; execution pending. |
| O16 | controlled panic/capacity conversion | IMPLEMENTED | Both panic producers end local Scratch; execution pending. |
| O17 | trap/kill/timeout/fatal limits | IMPLEMENTED | Paired actual Scratch trap retains fatal path; kill/timeout/fatal exhaustion have no sweep guarantee; execution pending. |
| O18 | mandatory same-owner reservation/end | QUESTION | Native fixture calls exact emitted helper; execution and bounded final acceptance pending, no Arena waiver. |
| O19 | region children/siblings/reentry | IMPLEMENTED | Native actual parent/child/sibling fixture; no Arena reset/rewind API claim; execution pending. |
| O20 | original c1 | IMPLEMENTED | Verbatim tracked slice source; paired recording pending; C33 stays contract-unsound. |
| O21 | original c3 | IMPLEMENTED | Tracked canonical g10b loop plus slice scratch/escape reconstruction; paired recording pending. |
| O22 | safe claim neighbors | IMPLEMENTED | Existing g10b valid source and planned inner-region neighbor; execution pending. |
| O23 | all corpus/matrix/source-deleted activation | IMPLEMENTED | One policy/key/anchor contract; private shared patch pending INT adoption and execution. |
| O24 | normal/oracle/control/cache/host/prepared | IMPLEMENTED | Request/memo/executable/anchor identity implemented; PR78 refresh and route evidence pending. |
| O25 | logical balance/reclaim/suite budgets | QUESTION | Existing leak-before-sweep owner order, paired Shared/Weak/closure and exit125 marker collision tests; execution pending. Aggregate leak baseline remains existing-contract research; suite timing/memory waits post-performance. |

| Preparation ID | Disposition | Owning evidence / remaining acceptance |
| --- | --- | --- |
| R1 | IMPLEMENTED | LlvmStorage native allocation/retire/moving-resize owner; tests pending. |
| R2 | IMPLEMENTED | LlvmValues/Functions/Terminators actual Scratch entry/end hooks; tests pending. |
| R3 | QUESTION | O18/O19 exact emitted parent/child mechanism; Arena unavailable and final review acceptance pending. |
| R4 | IMPLEMENTED | BuildRequest/Abi single policy with driver/memo/executable identity and native anchors. |
| R5 | IMPLEMENTED | Three explicit paired controls constructed; no caught result claimed. |
| R6 | IMPLEMENTED | O01–O25 matrix and raw/source/native tests; remaining execution explicit. |
| R7 | IMPLEMENTED | Tracked c1/c3 and read-through successor with reconstruction provenance; execution pending. |
| R8 | QUESTION | SOLVER owns 19 live / 8 production-dead field inventory; member does not duplicate it. |
| R9 | QUESTION | SOLVER owns DenseParity sensitivity/goldens; independent member evidence required. |
| R10 | QUESTION | SOLVER owns raw C04/C05/C06/C07/C09 current-behavior regression evidence. |
| R11 | QUESTION | SOLVER owns C05 three-valued production experiment; no oracle safety adjudication. |
| R12 | QUESTION | SOLVER owns C20 three-valued production experiment; no oracle safety adjudication. |
| R13 | QUESTION | PR78 actual landed overlap/cache/partition re-anchor belongs to post-performance INT. |
