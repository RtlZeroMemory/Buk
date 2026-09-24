# Buk tooling product plan — CLion first

Accepted future tooling design, 16 September 2026, following repository inspection and official protocol/platform documentation. The owner selected JetBrains, specifically **CLion**, as the first editor. This document records the owner-adopted delivery and acceptance contracts; it is not an implementation receipt or permission to publish a parallel branch to main. Existing semantic owners remain authoritative.

## Decision

Start tooling now with **TOOL-FORMAT-001: a production Buk formatter, service and CLI**, in Grok's own worktree. This is the smallest useful complete product with low overlap with active S13. Next deliver a CLion editing vertical through the existing compiler service and LSP. Develop semantic refactoring after dependency-aware workspace transactions are real. Deliver native debug information before claiming source debugging; richer debugging follows its language/Runtime prerequisites.

Do not assign Grok a single task to build the entire formatter, LSP, refactorer and debugger. Those have different owners and evidence. Tooling can progress alongside language development without replacing the current S13/S14 sequence or bringing advanced optimization forward.

## What exists, and what does not

Audit base: published main and fresh origin/main were both `f5330a92782c546eb028dcbd69e5c21f0c9dd975`. The live main checkout also contains active unpublished S13 and harness changes. Observations below are source-inspected, not new executed qualification. They describe a moving checkout, not an atomic S13 candidate or publication receipt. Recheck touched owners at implementation.

| Surface | Actual foundation found | Remaining product gap |
| --- | --- | --- |
| Language/editor architecture | [Services](../compiler/services-tooling.md), [syntax](../compiler/source-syntax.md), [projection](../compiler/projection-interface.md), [incrementality](../compiler/incremental-compilation.md) already specify one compiler truth, lazy .bki, snapshots and thin adapters. | This plan consolidates product tiers, editor compatibility, ownership of edits, debugger acceptance and delivery gates. Their implementation and product qualification remain open. |
| Formatting | `src/Buk.SourceSyntax/Syntax.fs` retains lexemes/trivia; `Lexer.reconstruct` returns original spelling. SourceSyntaxTests prove lossless reconstruction and stable parsing. | No production Buk formatting service/CLI found. `tools/buk.ps1 format` currently invokes Fantomas for F#, not a Buk formatter. Reconstruction/idempotent parsing is not layout formatting. |
| Explanations/repairs | `Service`, `SemanticOperations`, `SemanticExplanations`, `CanonicalFixes` and `CompilerSession` expose structured explanations, candidates, exact fingerprint edits and a verified single-document repair path. | `applySemanticRepairInSession` explicitly rejects packages with dependencies (SVC009), accepts only binder-authenticated candidates (SVC014), compares verified HIR/public contract and verifies MIR. Broad source-syntax suggestions are not thereby safe automatic repairs. Multi-document transactions are absent. |
| Requested match rewrite | `CanonicalFixes.sourceCanonicalFixes` includes CAN009 for a narrow same-local returning `is` ladder; source standards already favor exhaustive algebraic match. | This is not a general if-to-match engine or evidence that every candidate passes the authenticated repair service. Preserve evaluation, binding, comments, effects and cleanup before offering an applicable edit. |
| Editor snapshots | `SemanticDocument.Update` checks a version; `entryTypecheckLatest`/QueryRequests provide cancellation and latest-result suppression. | SemanticDocument owns the one member file of a single-module package; WorkspaceSnapshot contains the package member sources (PackageSources) plus dependencies. Document explanations construct a new CompilerSession/QueryExecutor. A retained multi-document workspace editor service is not already implemented. |
| .bki tooling | Public contracts, declaration presentation, API diff, source-free queries and lazy relation loading exist. | No complete LSP adapter/command found. Evidence labels mentioning LSP do not establish a working server or installed plugin. Source-free symbols, references and navigation need an actual editor consumer. |
| Debugging | Semantic origins, layout/ABI planning and the documented map/backend boundary exist. | No LLVM DIBuilder/debug-record emission or source-debug command found in the inspected production paths. .bki contracts do not provide runtime variable locations or PC-to-source mappings. No end-to-end Buk source-debugging claim is supported. |

## One service, three user experiences

The compiler remains the only parser/binder/type/contract/projection/proof owner. CLI/JSON for humans and coding agents, LSP, and the CLion plugin consume the same service results. A future DAP or native-debugger adapter consumes admitted build maps and a real debugger, not another compiler.

1. **Format:** deterministic whitespace/layout, preserving source meaning, token spelling and comment contents/order.
2. **Inspect/refactor:** explain a semantic opportunity; preview an exact edit, proof/intent classification, affected scope and public-contract consequences; apply through versioned transactions and recheck.
3. **Debug:** observe an actual stopped process with build-matched source, layouts and variable locations. Static ownership explanations are distinguished from observed runtime state.

This separation does not require separate user workflows: CLion can expose Reformat, intentions/quick fixes, a contract tool window and Run/Debug naturally. It prevents formatting-on-save from silently changing control flow or declared intent.

## LSP and CLion target experience

Use the compiler's authenticated .bki declaration/conformance index and relevant lazy relation chunks for package symbols, signatures, constraints, return backing, failure, allocation and execution facts. Normal display does not fetch generic bodies or run compile-time code. Workspace overlays supply current unsaved source facts; .bki is not an index of private local variables or the whole workspace.

Deliver in useful tiers:

- **Editing foundation:** document lifecycle, exact Unicode/position conversion, cancellation/stale suppression, live syntax/semantic diagnostics, document/range formatting, local/public symbols, definition and hover for admitted constructs, plus dependency declarations without dependency source. Ship one real CLion plugin and an end-to-end unsaved-edit fixture.
- **Writing/navigation:** context-aware completion and signature help from the binder, type/member/conformance navigation, references, workspace symbols, semantic tokens, folding/selection, optional inlay hints. Completion distinguishes legal, incomplete and conflicting authority/type choices; it never suggests unsupported future syntax as an available feature.
- **Contract understanding:** compact type/signature by default; expandable failure, Look/Change/Take, backing/last-use, storage/cleanup, suspension and selected implementation facts with source witnesses. An unavailable proof has an explicit reason. Avoid displaying every contract as permanent inlay noise.
- **Refactoring:** local rename first, then bounded workspace rename and semantic actions through the common transaction owner. Public/source-free boundaries are explicit; do not rename text in binary dependencies or promise whole-program references without an available index.
- **Later generated-code support:** read-only expanded declarations and origin navigation once Meta/derive exists. Show generator/quotation origins without silently executing generators on hover. Runtime and specialized-debug views wait for their actual contracts.

Navigation fallback follows the existing authority: current source, dependency source, authenticated tooling companion, synthesized read-only declaration, generated origin or FFI chain as applicable. Source-unavailable views are visibly synthetic and never editable. Do not invent implementation source from signatures.

### Protocol and client policy

Use an established supported JSON-RPC/LSP transport if one fits the actual .NET host; assess current dependencies before adding one. Do not implement a second compiler service behind a third-party language framework. Protocol versions/capabilities are negotiated; keep the initial surface within the tested CLion-supported subset, not every feature in the newest specification. StdIO is the initial transport; framing is byte-counted and logs use stderr. Cap messages/work, preserve cancellation/capacity classifications, and reject invalid/stale/out-of-order edits without corrupting the workspace.

Pin a CLion SDK and declare plugin dependencies against that product. Current JetBrains documentation includes LSP integration for CLion; range formatting/rename and API class names depend on the platform version (the API changed at 2026.1.4). Select a tested minimum/release pair at implementation, run Plugin Verifier and actual CLion integration tests. Do not copy an older blog sample unverified. LSP supplies semantics; add thin JetBrains UI adapters only for a demonstrated missing experience such as a dedicated contract panel or preview. No Kotlin parser/binder or mandatory ReSharper backend is introduced.

### Workspace and AI contracts

Extend the existing snapshot/query/loader owners for a versioned workspace overlay rather than composing isolated documents that cannot see each other's unsaved changes. One immutable request view includes open buffers, closed-source fingerprints, manifest/target/cohort and dependency identities. Keep the existing serial query executor isolated; do not concurrently mutate its SemanticContext to achieve responsiveness. Coalesce requests and cancel obsolete work; release closed sessions and demonstrate bounded retained memory.

CLI/JSON and editor responses carry stable subjects, snapshot/file versions, diagnostics with related ranges, explanation witnesses, capability/support reasons and edit preconditions. Coding agents use the same facts and transaction results; no separate AI analyzer or unrestricted command execution is needed. Tool discovery reports implemented capabilities only. Project opening/hover/formatting does not implicitly run builds, test binaries, FFI tools or Meta. Apply existing workspace authority/trust for explicit execution; .bki/tooling companions are authenticated data, not executable editor configuration.

## Formatter and semantic refactoring

### Formatter contract

Use the existing source lexemes, syntax ranges and parser. Add the layout owner in `Buk.SourceSyntax`; expose it through Buk.Compiler and the CLI, retaining the eight compiler assemblies. No regex-only parser, semantic binder dependency or wholesale AST model rewrite.

Initial style follows repository examples: four spaces; declaration/control block braces on their own lines; short expression match arms on one line when they fit; structured wrapping for long arguments/generics/initializers; a soft 100-column target; LF and one final newline under the repository default. Literal and comment interiors remain unchanged even when they exceed the width. These concrete defaults are the formatter task policy, not a retroactive claim about existing enforcement. Keep configuration finite; preserve explicit EOL input options needed by editors rather than implement a new style DSL.

The service returns deterministic nonoverlapping edits with source identity/fingerprint, requested and actual scope, diagnostics and unsupported reasons. Whole-file and safe syntax-aligned range formatting are supported; range widening is explicit and returned, never an unnoticed whole-file edit. No token insertion/removal/reordering, literal normalization, name/annotation cleanup or semantic rewrite is part of format. Untouched comments retain bytes and order. Handle line-comment boundaries and token adjacency explicitly. A malformed document or ambiguous recovery region may yield no edits with a precise reason; never repair missing tokens or discard skipped text under the name of formatting.

Reparse and test significant token equality, parse shape/diagnostic preservation where applicable, trivia preservation and idempotence. Semantically invalid but syntactically valid source remains formatable. File, stdin, check and write modes plus explicitly selected project/file sets use the existing source-inventory owner; do not silently traverse external dependencies or generated output. Check-only mode does not write. Batch writes preflight inputs, replace per file and report exact partial outcomes on external I/O failure rather than promise an unimplemented cross-file transaction. File writes stage output and reject observed content drift; no filesystem operation can claim arbitrary concurrent external writes are impossible. Never bulk-reformat Std while its dedicated rewrite and S13 are active.

### Refactoring classifications

| Kind | Contract |
| --- | --- |
| Mechanical formatting | Same source program; may run on save when enabled. |
| Proved equivalent repair | Exact compiler-authenticated rule/preconditions; before/after verification and public-contract preservation; eligible for explicit safe fix-all within its proven scope. |
| Intent/API transformation | User chooses; preview affected declarations/callers, authority/cost and public-contract changes. Rechecking proves validity, not that the user intended the change. |
| Unproved/unsupported suggestion | Explain the blocker; do not fabricate an applicable edit. |

Repeated tests of one stable closed subject can become an exhaustive match when proof covers binding scope, exhaustiveness, one-time evaluation and unchanged effects/failure/cleanup. Independent Boolean conditions and intentional early-return control do not become match merely to satisfy a style preference; CAN003 already recognizes the opposite direction for appropriate Boolean Unit matches. One-line arms are a layout choice once the semantic shape is chosen.

Early-return transformations must preserve defer/use registration, scope exits, evaluation order, return values, resource residuals and loan joins. Pattern-binding variants require published S14; existing Boolean cases can be admitted separately only when proved. Later introduce/extract local/function, inline, change signature, imports and rename require their own capture, passing-mode, failure/execution and public-contract tests. Removing an inferred type/generic/capture pin may remove future intent even when today's code is equivalent; show that loss and do not silently remove it on save.

Workspace edits bind all participating source versions/fingerprints, exact symbol identities, affected scope and public-contract expectation. Revalidate before application and after the client's committed change. The editor owns unsaved buffers, undo and saving; the server must not race it with direct disk writes. Multi-file atomicity depends on negotiated client transaction/failure handling; preview or refuse unsupported operations instead of promising universal all-or-nothing application. Define recovery for partial external/client failure. Matching HIR is useful for the current bounded repair path; do not weaken it or equate mere recompilation with semantic equivalence when extending rules.

## Debugging: native foundation before polished views

### DEBUG-001 — real source stepping

Add admitted debug source maps through existing HIR/MIR/Codegen owners into LLVM metadata and native symbol artifacts. Tie maps to compiler cohort, source contents, target ABI, codegen/profile and final object/executable identity. Carry functions/lexical scopes, statement locations, parameters and local value locations; preserve mappings through specialization and cleanup blocks. Select actual CodeView/PDB on the Windows toolchain and DWARF on qualified Linux paths, verifying pinned LLVM binding support rather than assuming a format is available.

Use CLion custom build/run configuration and its qualified native debugger first. Do not force a CMake migration, build a second debugger engine, or assume CLion's LSP client is also a generic DAP client. A later DAP frontend can reuse LLDB-DAP for another client when useful. Registration of .buk breakpoints/source positions and debugger compatibility require actual CLion evidence, not just successful process launch.

First acceptance is a real Buk program: set a source breakpoint, stop at the correct line, step into/over/out, inspect scalar/record/union locals, observe typed failure and cleanup, resume and terminate. Verify shadowed locals, generic instantiations, stale/mismatched symbols, missing source and unmapped synthetic instructions. Windows x64 is the first concrete host; source-target qualification alone cannot claim Linux debugger execution. Debugging is not gated on every optimizer, but OPT-GEN-001 and debug policy must share profile/build identity. Later optimized execution honestly reports unavailable/optimized-out values.

### DEBUG-002 — readable Buk values and failures

Render enums/unions, Option/typed failure, text/bytes/paths, spans/collections, closures and resource state through build-matched layouts. Bound memory reads and element counts; handle invalid tags/pointers, moved or expired values and non-UTF text honestly. Expand views without executing user getters, formatting methods or allocations in the target. Distinguish static ownership facts from live runtime observations. .bki enables public type interpretation; private locals/layouts require an explicitly supplied matching debug companion, not a leak of private API metadata.

Typed `fail` is not necessarily a native exception. Break-on-failure/Panic/Trap needs distinct source/lowering events and real behavior evidence. Default inspection is non-mutating. A future Buk expression evaluator must preserve Buk semantics and explicitly separate target-calling/mutating operations; do not silently route Buk watch expressions through a C++ expression parser.

### DEBUG-003 — Runtime, generated code and optimized builds

After real Runtime/Meta consumers, add logical async task/parent stacks, suspended-frame values, cancellation/drain state, cleanup context and generated-code origin navigation. Physical and logical stacks stay distinct. Meta debugging observes the existing evaluator and captured execution/receipts; it does not run a generator again to invent a trace. Add source remapping/remote sessions, dumps and optimized/inlined stepping only with debugger/target tests. A synthetic UI without these data owners is not delivery.

## Delivery order and parallel work

These are tooling work labels, not replacements for S14 or premature capability IDs. Each is a separate complete publication with three independent reviews.

| Lane | Runnable outcome | Dependency / safe timing |
| --- | --- | --- |
| TOOL-FORMAT-001 | Buk layout service, CLI check/write/stdin path, range support and full syntax/trivia/failure matrix. | Start Grok now from fresh published main in its own worktree. Most source owners are outside S13; small Program/Service/project/harness edits still need reconciliation. |
| TOOL-EDITOR-001 | Open a Buk project in CLion, edit an unsaved file, get current diagnostics, format it, inspect a public/imported signature and navigate to source or a synthesized declaration. | After the formatter and the necessary workspace-overlay/position/symbol queries are implemented in their existing owners. Reconcile with published S13 before semantic service work; do not bolt a protocol onto inadequate document state. |
| TOOL-EDITOR-002 | Useful completion/signature help, references, symbols, hints and contract explanations with honest scope. | After editor snapshot/transport identity is qualified; feature coverage grows with language support. No requirement for full Meta or Runtime. |
| TOOL-REFACTOR-001 | Safe intentions and reviewed workspace rename; preview/undo, stale rejection, proof/intent classification and dependency-aware recheck. | After workspace transactions; S14 before its pattern early-return actions. Prefer existing authenticated rules first. |
| DEBUG-001 / 002 | Real native stepping, then Buk value/failure views. | Dedicated backend-owner work after active S13 settles; coordinate with optimized-build identity. Can precede full Meta/Runtime and does not require LSP completion. |
| DEBUG-003 and generated tooling | Real async/generated/optimized debugging and editor features. | Only after the relevant Runtime/Meta/optimization contracts exist. |

User authorization permits a tooling implementation worktree; main still has one integration publisher. Grok must not edit F:\Buk, borrow its dirty S13 source, run its harness, merge or push main. Use a fresh `codex/tool-format-001` branch in a distinct path from current origin/main, record the base, and keep build/test/output directories worktree-local. Current owner source/testing/review instructions apply even if the published base predates their documentation. Small shared adapter/harness changes are reported explicitly; broad semantic/layout/projection changes are out of the first formatter assignment.

Grok produces a coherent branch commit, actual focused evidence, three independent reports, verified finding dispositions and a handoff; it does not claim a main publication receipt. The integration owner rebases/merges at a safe boundary, rechecks changed evidence, obtains final-candidate review acknowledgments and the matching strict terminal harness receipt before publishing. If Grok lacks independent reviewers, it reports review pending rather than manufacturing clearance. A ready formatter can integrate after S13; an unfinished tooling branch does not block S14, and rebasing later must cover syntax admitted since its base. No permanent parser/formatter compatibility fork is created.

## Quality and negative evidence

Use existing test domains and harness, with isolated temporary roots and bounded work. No new broad test framework or a fragile timing assertion in the ordinary unit suite.

- **Formatter:** all admitted syntax, nested/neutral brackets, comments between every relevant token class, literals/interpolation, CRLF/LF/BOM and non-ASCII; same significant tokens, compatible parse result, comment order/content, idempotence, exact range boundaries; malformed/unclosed input, cancellation, limits and stale/write failures. Known expected output and corrupting mutations complement round trips. Snapshot tests alone are insufficient.
- **Editor:** open/change/close/reopen/save, unsaved cross-file dependencies, same text with newer version, out-of-order replies, rapid edits/cancel, failed newer request, capacity recovery, renamed/deleted manifests/imports, Unicode/UTF-16 edges, workspace isolation, server crash/restart. Keep protocol stdout clean. Verify source-free hover uses lazy data and malformed/cohort-mismatched artifacts reject.
- **Refactoring:** positive and nearest unsafe neighbor per rule; side-effecting/rebound subjects, guarded/overlapping patterns, incomplete divergence, resource alternatives, callbacks, aliasing, cleanup order, annotation intent, name capture and binary dependency boundaries. Stale/overlap/partial-apply and undo paths are required. Actual values/traces/cleanup, not compilation alone, support semantic claims.
- **Debug:** break/step/locals in a real process; generic/cleanup/source-free boundaries; moved/unavailable values, bad memory/lengths, stale executable/symbol pairing, missing source; platform-specific target evidence and no target side effects during automatic display.

Measure cold/warm edit-to-diagnostic, hover/completion, formatting latency, cancelled work, retained memory and package loading on a fixed small/medium/large corpus. Freeze acceptance budgets after the baseline and before evaluating candidates; report p50/p95 and machine/toolchain. The objective is responsive editing without whole native builds per keystroke. Do not claim fast workspace incrementality or bounded memory from the existence of QueryExecutor alone.

## Canonical owners and acceptance

Keep [compiler services](../compiler/services-tooling.md) as the service/refactoring/debug boundary owner, [source syntax](../compiler/source-syntax.md) as parsing/trivia owner, [projection](../compiler/projection-interface.md) as .bki owner, and [source ergonomics](../language/source-ergonomics.md) as rewrite legality. The accepted subordinate [editor services reference](../compiler/editor-services.md) owns workspace/protocol/edit invariants; [debug information](../compiler/debug-information.md) owns compiler/debugger identity, location and observation invariants. [Tooling milestones](tooling-optimization-milestones.md) link this delivery plan. Those references extend the existing service and backend authorities without duplicating language semantics. Do not expand AGENTS with this task bookkeeping or promote capability state before evidence.

The owner has adopted these tooling requirements and requested the complete Grok formatter assignment. Formatter execution/completion is not inferred from prompt preparation. Editor/refactoring/debug stages remain designed, not implemented. Exact wire/schema records are completed with the first actual consumer under these accepted invariants; unspecified field spelling is not permission to weaken the contract.

## External references checked 16 September 2026

- [JetBrains LSP API and supported features](https://plugins.jetbrains.com/docs/intellij/language-server-protocol.html): CLion support, version-dependent features and current API change; pin/recheck at implementation.
- [JetBrains product/module compatibility](https://plugins.jetbrains.com/docs/intellij/plugin-compatibility.html): declare actual CLion/LSP/debugger dependencies and verify the target product.
- [CLion custom build targets](https://www.jetbrains.com/help/clion/custom-build-targets.html) and [custom application configuration](https://www.jetbrains.com/help/clion/custom-build-application.html): reuse Buk build and native executable configuration.
- [CLion debugger options](https://www.jetbrains.com/help/clion/configuring-debugger-options.html): debugger/toolchain choice is platform-specific.
- [LSP specification](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.18/specification/) and [versioned workspace edits](https://github.com/microsoft/language-server-protocol/blob/gh-pages/_specifications/lsp/3.17/types/workspaceEdit.md): capability negotiation, document/transaction semantics; newer specification availability does not establish client support.
- [LLVM 20.1 source-level debugging](https://releases.llvm.org/20.1.0/docs/SourceLevelDebugging.html): metadata, variable locations and native debug consumers for the pinned compiler family.
- [LLDB-DAP](https://lldb.llvm.org/use/lldbdap.html): possible reuse for a later DAP client, not an assumed CLion transport.

## Delivery qualification matrix

| Delivery | Current design/assignment truth | Minimum completion witness |
| --- | --- | --- |
| TOOL-FORMAT-001 | Owner-requested full assignment; execution not verified here. | Full admitted syntax/corpus, file/stdin/project/range/check/write behavior, preservation and hostile-input evidence, three reviews and qualified integration. |
| DOC-INTEGRITY-002 | Designed formatter/source-service example corpus; not yet an executable gate. | Classified admitted/rejected/future examples, compiler-owned parsing/formatting, fragment fixtures and an executable prose-preservation migration regression. |
| TOOL-EDITOR-001 | Designed; workspace/service foundations required. | Actual CLion unsaved cross-file edit, current diagnostics, formatting, hover and source/source-free navigation, lifecycle and malformed-protocol tests. |
| TOOL-EDITOR-002 | Designed; depends on the first editor vertical. | Actual compiler-context completion/signature help/references/symbols/hints and scoped contract explanations; lazy imports, cancellation and recorded latency/memory evidence. |
| TOOL-REFACTOR-001 | Designed; dependency-aware transactions required. | Rule proof/intent records, previews, rename/capture and unsafe-neighbor tests, stale/partial application, recheck and undo in the actual client. S14 gates its pattern actions. |
| DEBUG-001 | Designed; native debug producer/consumer required. | Real break/step/locals/source/failure/cleanup session, matched symbols/build, explicit per-platform qualification. |
| DEBUG-002 | Designed; depends on debug locations and real type layouts. | Bounded Buk value/failure displays including corruption/moved/unavailable cases, no implicit target execution and stale-stop rejection. |
| DEBUG-003 / generated tooling | Designed; gated by actual Runtime/Meta/optimization consumers. | Real logical stacks, frame/cancellation state, generated origins and optimized/remote/dump behavior for each advertised supported combination. |

Each editor delivery includes installation, version/cohort configuration, capability reporting, restart recovery and actual tested CLion compatibility. Public packaging/Marketplace release is a separate explicit publication action, not implied by a local plugin smoke test. Build/run/test integration uses actual services; a compilation result cannot be relabeled a passed test. No new language test syntax is admitted by this plan. Human/AI clients share the same facts and edit preconditions. Foundation/product performance budgets are fixed against a named corpus before candidate comparison, with limitations reported honestly.

## Future generator admission

[CORE-GENERATOR-001](generator-iterators-plan.md) extends the ordinary lossless
parser/formatter with yields and yield statements when the language lane is
implemented. Do not block the current formatter worker on unimplemented syntax
or make formatting perform a state-machine refactor. Compiler services must
explain factory versus Next effects, yielded Item/Error/backing and captured
cleanup policies. CLion navigation/debugging uses compiler source maps for
parked yield, pending await, live locals and cleanup; step/inspect must not run
Next or re-evaluate a callback. Typed refactoring from a manual adapter requires
full outcome/ownership equivalence, including nonfused None and retryable
errors, and an explicit preview. No generator UI implementation is claimed.

## Documentation example qualification

DOC-INTEGRITY-002 is part of formatter/source-service qualification, following
the immediate reference/fence gate repair. Build an explicit inventory of
normative Buk examples, separating admitted source, intended rejection and
future/candidate syntax. Use the existing compiler syntax/formatting owner;
record fragment context or compile fixtures where required. Do not create a
regex Buk parser or claim future examples compile. Existing non-Buk fence tags
used for highlighting are not evidence of the embedded language: classify the
examples explicitly and correct misleading tags during that inventory.

Acceptance includes preserved non-code prose/trivia during a syntax migration,
all admitted declaration positions (including named sum payloads), targeted
rejection diagnostics, deterministic formatting and reparse/idempotence checks.
Keep an executable prose-preservation fixture containing declaration-like prose
and actual Buk declarations so a whole-document rewrite demonstrably fails.
Every excluded/future example has a reason and owning language lane, not an
unbounded skip list. Full semantic/native claims require the corresponding
compiler/package/runtime evidence. Extend the normal harness only after that
corpus is qualified; current reference checking is not parser qualification.
