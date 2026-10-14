# Runtime-oracle activation and consumer contract

BuildRequest is the sole reader of `BUK_RUNTIME_ORACLE` from the immutable request
snapshot. Empty selects `none`; the explicit mode is `poison-quarantine-v1`.
Unknown spellings fail CGN004 at Codegen's policy owner and cannot hit an ordinary
physical artifact. Neither mode changes MIR admission or verification policy.

Abi's loader planning and identity functions take instrumentation as an explicit
input. CompilationDriver keys include it; CompilerSession passes it, including
source-free drivers. LibraryCompilationMemo binds it for all dependency/prepared
products. NativeBuild uses the same mode when requesting the executable identity,
and rejects a nonempty dependency object missing the oracle native anchor (ORC002).
Each new library object has a retained `llvm.used` reference to its selected
`__buk_runtime_instrumentation_<mode>` anchor. Only the matching executable defines
that anchor. Disabled mode emits no oracle instructions or allocator wrappers.

Suite initialization must set `BUK_RUNTIME_ORACLE=poison-quarantine-v1` before
creating any parallel cases or compile host. Controls use independent immutable
requests and private output/store roots, never mutable per-case global toggles.
Corpus must assert the actual CodegenIdentity and every linked nonempty object
anchor before launching a Run artifact. Matrix CLI and in-process/source-deleted
routes must record selected mode plus producer/dependency/consumer object hashes
and refusal/infrastructure outcomes. These consumers never implement storage.
The exact shared harness/matrix patch is staged privately under `.buk/oracle` for
INT/CENSUS adoption, without competing edits to their owned files.

Private transfer artifacts at this checkpoint (not executed evidence):

| File under `.buk/oracle/` | SHA256 | Basis |
| --- | --- | --- |
| `consumer-seam.patch` | `05eae1d8e22329e42cc3720927490d85d19b1696d54498525b9c493bb49b25ed` | Shared consumer files at fetched base `f542889c50698bcf42873b74bb2dd5ba39918eeb`; `git apply --check --ignore-space-change` passed. |
| `call-access-control.patch` | `794274ffaf802027c8fb6f99c2bc85c29bda0a10e002bc98e7030dad15700d35` | Explicit Mir project DefineConstants delta; no faulty image built. |

INT must retain adopted patch metadata and actual image observations in its public
assessment. These private patch paths are not required inputs of a qualifying
CENSUS anchor and do not attest matrix execution or CALL-ACCESS detection.

A nonproduction H08 image applies an exact tracked Mir project delta defining
`BUK_ORACLE_CALL_ACCESS_CONTROL`. Its one define suppresses only callable-site `addArgumentAccesses`.
Boundary invalidation/crossing and ordinary operand/loan analysis remain;
direct/interface application is unchanged. Record the control source/project
delta, compiler bytes, assembly bytes and pinned native outputs. A fresh normal
build must restore production SEM202. An environment-only toggle without a
changed compiler image is not control evidence. The harness's build identity
binds that exact tracked project delta; the first member lease does not build a
control image. No optional environment/MSBuild control property ships.

`RuntimeInstrumentation` in Codegen owns the admitted mode, native anchor and
reserved violation marker `BUK_RUNTIME_ORACLE_VIOLATION_V1`. LlvmStorage emits
that exact stderr line through AbiPlan's existing target process-error sink and
then exits with 125 on Windows. Startup failure reporting uses the same sink
owner. The logical outstanding-allocation trap retains its existing ordering.
Corpus rejects the marker independently of its expected exit. The private matrix
patch preserves the actual native exit and full stderr, copies an exact marker
to the existing outcome `failure` field, and classifies it as wrong-code before
comparing expectations. Ordinary stderr and a clean expected exit125 keep their
prior behavior. Replayed matrix outcomes retain that failure marker. No program
is judged safe merely because the marker was absent.

Positive activation evidence names request source/tree, source hash, mode/version,
compiler/test assembly hashes, ordered native objects, toolchain/link identity,
optimization profile and stdout/stderr/exit/termination. Warm/prepared/source-free
outputs bind those same facts. PR78 may change object-set/cache owners; INT must
re-anchor and re-execute them on the landed performance tree.

Qualifying CENSUS observations name an `anchorId` whose retained public assessment
JSON binds the actual source commit/tree and compiler/test/driver identity tuple,
command, counted result and evidence hash. Private native artifacts and TRX are
supplemental. Earlier observations remain tied to their original tuple when INT
refreshes the post-performance baseline; no later image can repair a missing pin.

## Inspected performance overlap

Read-only overlap check on 13 October: fetched performance ref
`origin/slice/perf-parallel-001` is `591789fccff121f6a83e241496585d1b122486da`,
not a landed dependency. Comparing it with `f542889c` confirms changes in
LlvmStorage, LlvmDeclarations and LlvmLowering, BuildRequest, CompilerBuildIdentity,
CompilationDriver, CompilerSession, LibraryCompilationMemo, NativeBuild,
SourceFreeCompilation and NativeSupport. Its storage declaration adds `ownsSupport`
and `HelperNaming`; allocator operations/providers become externally named per
package/policy and only the support owner defines provider globals. Its native
route adds EmissionPlan/NativeObjects and ordered object sets. INT must attach
these oracle globals to the actual final executable/support partition, preserve
one process definition, derive every ordered object from the final artifact
owner and refresh anchor/cache/source-free evidence. This observed overlap is
not review clearance or authority on the eventual landed performance tree.

## Prepared local object-identity repair

L2's exit-only rows had no per-program pins. Seven further source rows retained
root-only observations while their private output contained a dependency object.
These authentic historical records remain incomplete and unchanged. Their current
directory contents cannot retroactively establish execution order or stability.

The L8 repair uses an internal NativeBuild observation scope at the single
canonical plan/linker-start owner. One request claims the explicit output root and
captures its observer once. Only immutable snapshots leave the owner; callbacks
never receive a mutable ProcessStartInfo, plan or objects. The scope restores on
normal and exception exits, and callback/snapshot failures return separately from
the action's result. The ordinary route, arguments, verification, cache key and
receipt decision are unchanged. With no observer there is no extra hashing/IO.

Plan metadata gives the published object mapping and resolved native inputs/order.
Launch metadata gives actual staged arguments and hashes while inputs still exist;
completion gives linker output/exit and repeated hash witnesses. Receipt reuse has
its own state and never records a new launch. Ordered objects come from canonical
arguments matched to those actual mappings, including FFI ObjectFile inputs;
inventory sorting supplies no proof. Source fixtures validate each emitted object
anchor, retain actual C/compiler/archive/link commands and record native objects,
executable, compiler/test/driver/tool identities before and after each native run.
Both mode outcomes finish before outcome assertions. The separate H08 lease uses
the same observation route and retains paired normal rejection diagnostics without
claiming an executable or native guard reach for rejected source.

The first L8 attempt is retained on its executed source/image tuple. Internal F#
record serialization produced empty objects, so those portable snapshots are
incomplete. Its scope fact proved actual linker completion in memory, while no
native program executed. L8b changes only the test producer to explicitly project
all fourteen observation fields, four object fields and six native-input fields;
its portable schema/readback assertions cover the affected sibling paths. Earlier
empty records are never reconstructed, substituted or retagged.

The c1 observer reads the actual returned List live pointer. The pre-run witness
binds its emitted Resource, State and Shared control types, List backing/cursor/
count and span/FFI pointer chain to source/native/LLVM hashes. Native declarations
must match these materialized owner facts; the original escaped-claim recipe and
cleanup timing are preserved. O09/O11 bind the existing Shared Cell Get view
before borrowing its byte-array field through AsSpan. O11 calls the actual
captured System resize/reclaim without making false restricted-effect claims.
No HIR admission or storage owner changes.
