# Native debug information and Buk debugging

Accepted future contract, 16 September 2026. This reference specifies the debug producer/consumer boundary under [compiler services](services-tooling.md). [ABI/layout](abi-layout.md), [LLVM backend](llvm-backend.md), source origins and language ownership/failure/Runtime semantics remain authoritative. The [tooling plan](../roadmap/tooling-product-plan.md) defines staged delivery; no source-debugging implementation is claimed by this design.

## Native debugger, compiler-owned meaning

Reuse a real native debugger through CLion's qualified build/run/debug integration. Buk supplies truthful compiler maps and symbols; it does not implement another process-control engine or let an adapter infer language semantics from mangled names. A future DAP client may reuse a supported native DAP adapter. LSP support alone does not establish a DAP client, breakpoint integration or debugger backend.

The first product is a real source breakpoint, step and locals session. Rich values, failure policy, remote sessions, logical Runtime stacks, generated code and optimized debug fidelity are later complete increments with their own data owners. A UI mock, emitted metadata record or successful process launch is not an end-to-end debug claim.

## Identity, source and metadata ownership

Debug data binds source content and origins, compiler/language/artifact cohort, specialization, target/data layout/ABI, debug and optimization profiles, object/link identities and final executable/symbol identity. Existing query/build identity includes debug policy; do not reuse artifacts from a different profile or source snapshot. Debug/display companions are distinct from public .bki semantic truth and follow existing redaction/authentication and invalidation policy.

HIR/MIR retain admitted source origins and lexical/value relationships; lowering/transforms preserve, update or explicitly invalidate locations. Codegen plans bind those facts to concrete storage, scopes and machine functions. LLVM emits its supported native debug metadata/records and the actual target toolchain produces symbols. Extend these owners; do not recover variable lifetimes or reconstruct source by parsing LLVM names in the plugin.

Required mappings include compilation units/files, functions and instantiated origins, lexical scopes, statement/inline locations, parameters/locals, concrete type/layout and location availability. Cleanup, failure carriers and generated helper instructions have explicit artificial/original source status so stepping does not pretend they are user statements. A location is not valid after its scope/storage ends merely because old bytes remain readable. Shadowed locals and distinct generic instances retain distinct identities.

Source mapping never invents missing implementation. Resolve current matching source, explicitly mapped source or an authorized debug companion; show content/build mismatch or absence. A synthesized .bki signature is not a substitute for the missing function body. Private locals/fields may be shown only from supplied matching debug data, without converting hidden representation into public API. Source path remapping must remain paired with content/build checks; symbols and paths alone do not prove equivalence.

## Platforms and profiles

Windows x64 is the initial concrete host; qualify the actual LLVM/Windows linker/CLion debugger combination, including CodeView/PDB where supported. Linux DWARF needs its own executable debugger evidence. Do not claim support from cross-compilation, object inspection or another debugger version. Choose supported language/debug encodings with the actual consumer; an unavailable Buk expression evaluator is not solved by claiming Buk has C++ semantics.

Provide an ordinary development profile with useful native debug information and an optimized-with-symbols profile when the optimization baseline exists. Both use the same language/compiler route. Debug metadata is not permission to alter allocation, failure or cleanup semantics. Optimized code may legitimately lack locations or reorder/coalesce stepping points: mark unavailable/optimized-out/inlined cases honestly rather than manufacture values. Do not inhibit every optimization merely to promise an impossible source-level execution trace.

Every concrete target/debugger/profile combination publishes its supported breakpoint, step, value and symbol-loading matrix. Pin tested toolchain/plugin versions. A symbol-format or profile change invalidates the corresponding artifacts and evidence. OPT-GEN-001 and debug delivery coordinate build identity but neither waits for all advanced optimization or all Runtime/Meta features.

## Session and inspection correctness

A debugger handle/value belongs to one process identity and stopped-state generation. Resume, step, restart or attach invalidates prior location/value handles as appropriate; a later stop cannot reuse stale addresses as if they still name the same Buk value. Scope all state to its session/thread/frame. Breakpoint resolution, stop reason, actual location, thread and frame are observable; unresolved or relocated breakpoints are explicit.

Automatic inspection is bounded and non-mutating. Read only admitted initialized value locations with matching layouts and the stopped process's memory availability. Validate tags, counts and pointer/extent relationships before expanding values; cap recursion, reads, string/collection lengths and handle cycles. Corrupt target memory, inactive payloads, uninitialized/moved/expired values and non-UTF text remain visible as such. Do not execute getters, user formatting methods, allocation or cleanup in order to display a value. Show raw bytes when no valid higher-level interpretation exists.

Render enums/unions/flags, Option and failure carriers, text/bytes/native paths, arrays/spans/collections, closures and owned/resource values as their actual Buk forms as supported. Distinguish compiler-known static ownership/backing facts from runtime observations: a static relation is not a live borrowed-value counter. The debugger may expose raw memory deliberately, but normal value views must not describe dead storage as a valid live source object.

Initial watches can be limited to implemented non-mutating name/field/index inspection. Later general expression evaluation reuses real Buk parsing/typing/execution semantics and has an explicit supported subset. Target-calling or mutating evaluation is a distinct user action, never implicit in hover or collection expansion; it cannot silently Take a resource, suspend or invoke foreign code. Do not pass Buk watch text to a C++ evaluator and call the result Buk support.

## Failures, cleanup, Runtime and generated code

Typed `fail`, controlled Panic and fatal Trap are separate policies. Typed failure can be a normal machine return with a carrier, not a native exception. Break-on-failure and handler/conversion navigation require actual lowering/event maps and one well-defined stop position. Preserve first-failure ordering, resource disposition and cleanup context. Trap has no in-domain cleanup/continuation guarantee. A debug session cannot label every failure as an exception or promise safe continuation after a terminal event.

Logical async stacks require real Runtime task/parent/frame identities, suspension and cancellation/drain state. Show physical and logical stacks separately. Suspended frame inspection depends on real live storage; completion/cancellation invalidates obsolete handles. Do not reconstruct task ancestry from symbol naming or display a child as terminal merely because cancellation was requested. These features follow the Runtime consumers, not speculative debugger-owned registries.

Meta/derive views consume existing evaluator records and authenticated source-origin DAGs. Show generated versus user code, specialization/inlining and generator/quotation origins where available. Debugging or displaying an expansion does not re-execute a generator to invent another result. Remote/WSL and postmortem sessions need explicit target/path/symbol identity and their own platform support; local success is not evidence for them.

## Acceptance and hostile evidence

DEBUG-001 must launch an actual Buk program in the selected debugger, resolve a source breakpoint, stop on the correct statement, step into/over/out, inspect scalar and aggregate locals, resume and terminate with independently expected output. Verify a failure/cleanup path and generic specialization as well as ordinary success. Native CLI debugger checks and actual CLion breakpoint/source registration both matter; one does not prove the other.

Later value/failure work adds inactive union payloads, empty/large/malformed collections, non-UTF text, moved values, stale stop handles, recursion/cycles, unreadable memory and no-target-call assertions. Include wrong/missing executable/symbol/source pairings, renamed source roots, shadowing, missing debug records and optimized-out locations. Failure tests distinguish caught/propagated typed errors, Panic cleanup and Trap policy without weakening compiler semantics.

Runtime/generated/optimized claims require their real consumers and independent state/value/cleanup oracles. Record target, compiler/debugger/plugin version, profile, executable/symbol hashes and limitations. Missing platform or client evidence is an explicit unqualified capability, never a fabricated passing result.
