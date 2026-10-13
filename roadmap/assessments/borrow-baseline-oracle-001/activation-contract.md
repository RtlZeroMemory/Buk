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

A nonproduction H08 image sets `BukOracleCallAccessControl=true` in the Mir
project. Its one define suppresses only callable-site `addArgumentAccesses`.
Boundary invalidation/crossing and ordinary operand/loan analysis remain;
direct/interface application is unchanged. Record the control source/project
delta, compiler bytes, assembly bytes and pinned native outputs. A fresh normal
build must restore production SEM202. An environment-only toggle without a
changed compiler image is not control evidence. The harness's build identity
must include this property or the control must be built under an exact tracked
project delta; the first member lease does neither.

Positive activation evidence names request source/tree, source hash, mode/version,
compiler/test assembly hashes, ordered native objects, toolchain/link identity,
optimization profile and stdout/stderr/exit/termination. Warm/prepared/source-free
outputs bind those same facts. PR78 may change object-set/cache owners; INT must
re-anchor and re-execute them on the landed performance tree.
