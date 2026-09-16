# Editor services, LSP and semantic editing

Accepted future tooling contract, 16 September 2026. [Compiler services](services-tooling.md) owns the host boundary; this reference specifies its editor/workspace and edit invariants. [The product plan](../roadmap/tooling-product-plan.md) owns delivery and executed evidence. Design acceptance does not claim a running LSP, plugin or multi-document service.

## One semantic owner and supported capabilities

CLI/JSON, coding agents, LSP and the CLion plugin consume the same compiler services. Existing syntax, binding, inference, relations, projection, diagnostics and query owners remain authoritative. There is no editor parser/binder, independently interpreted .bki format, AI-only analyzer or alternate repair engine. A thin editor presentation lexer or file-type adapter, if required by the client, cannot establish grammar or semantic truth and must use compiler-owned token facts for language-sensitive behavior.

Initialization identifies the compiler/language/artifact cohort, selected toolchain, workspace roots, target/profile and actual service/client capabilities. Exact protocol/schema field names are ratified with the first service consumer. Do not advertise features on the strength of reserved syntax, designed APIs, mocked protocol fixtures or a similarly named evidence ID. A supported-version subset is preferable to an unverified promise of the entire newest protocol.

CLion is the first qualified IDE. Pin its SDK/product and required platform/LSP modules; qualify minimum and current advertised versions with Plugin Verifier and executable integration tests. API-version changes are resolved through supported adapters, not a copied private IDE implementation. Use LSP for ordinary semantic features and small native UI extensions for demonstrated gaps in previews, contract views or run configuration. Native IDE integration must not create a second semantic owner.

## Workspace snapshots and request lifetime

Extend the existing loader, WorkspaceSnapshot, CompilerSession and QueryExecutor owners. A request captures one immutable view of all relevant open buffers and closed sources, manifest/configuration, target/profile, toolchain/cohort, resolved dependencies and authorities. Open buffer content is authoritative for that document; do not consult its stale on-disk contents or substitute an older .bki to hide an invalid unsaved edit.

Document identity includes workspace, canonical resource identity, open-generation, client version and content fingerprint as appropriate. A close/reopen or restoration of identical bytes cannot revive an older request or edit. Account for case-sensitive and insensitive filesystems without globally lowercasing URIs. Preserve actual symlink/path ownership through the existing loader policy; identical basenames or textual paths are not global symbol identity. Detached files may receive syntax/formatting support; semantic queries report the missing project context instead of choosing an arbitrary project or authority grant.

Capture participating document versions together. Independent single-document sessions do not establish cross-file consistency. Manifest, dependency, rename/delete, target, authority and toolchain changes invalidate affected results through existing query identities. Persisted identities never contain snapshot-local IDs; .bki rehydration and public-contract/tooling-companion invalidation retain their existing distinctions.

New requests coalesce/cancel obsolete work and only current generations publish. A failed, refused or cancelled newer request does not make an old result current again. A client may display an explicitly stale diagnostic while work is pending, but cannot apply its edits. Closed workspaces release sessions and retained backing. Reuse immutable results where valid; do not concurrently mutate the existing serial executor or SemanticContext to make the UI appear responsive. Work, depth, bytes and retained-state bounds are measured independently rather than inferred from query counts.

## Protocol lifecycle and position correctness

Initial transport is StdIO. Message framing counts encoded bytes; stdout carries protocol output only. Bound message bodies, request queues and work; cancellation/capacity/infrastructure failure remain distinct from source diagnostics. Respect initialize/shutdown/exit, request completion, cancellation races, save/close and server crash/restart. After restart the client resends current buffers, not obsolete disk snapshots. Never acknowledge a partial failed edit as the complete new document.

Negotiate position encoding and convert through the compiler's source/line-map owner. UTF-16 remains the default when the protocol requires it. Test UTF-8 byte lengths, supplementary characters, CRLF, BOM, combining characters, empty/final lines and positions at boundaries; do not clamp an invalid coordinate into an edit of another token. Diagnose or resynchronize invalid/out-of-order document updates. Versioned edits apply only to the captured text. Recovered syntax and incomplete input retain explicit uncertainty and bounded behavior.

All editor mutation runs through normal editor document/write/undo mechanisms without blocking the UI thread on compiler work. Unsaved buffers and saves belong to the client. The language server does not race them with direct file writes. CLI file operations use the separate host write policy and must report observed drift and partial external I/O failure honestly.

## Navigation, completion and contract presentation

| Feature | Required semantic behavior |
| --- | --- |
| Definition/type/implementation | Resolve exact declaration, type application and conformance identities; preserve generic/associated selections. Follow current source, dependency source, authenticated tooling companion or synthesized read-only declaration as available. |
| References/call/type hierarchy | Name the searched workspace/dependency scope and completeness; separate actual semantic references from textual mentions. Missing source/index/body gives an explicit boundary, not a false zero-reference result. |
| Completion/signature help | Consume binder context, visible names, types, labels, modes and constraints. Rank valid choices; distinguish incomplete/unresolved context. Never invent a From conversion, Clone, hidden allocation or unsupported language form to make a candidate appear legal. |
| Hover and explanations | Compact signature/type first, then expandable ownership, backing, failure, effects, allocation/storage, execution, selected conformance and witnesses. Unknown facts stay unknown; ordinary users do not receive compiler-private IDs. |
| Tokens/symbols/folding/selection/hints | Use the captured syntax/semantic owner; token positions match the exact version. Inlay hints are optional and do not imply annotations are required. |
| Generated/foreign navigation | Use real Meta origin or FFI wrapper/raw/treaty mappings. Distinguish generated, source-unavailable and read-only views. Missing mappings never become guessed source. |

Normal .bki browsing lazily loads authenticated declaration/conformance indexes and referenced relation/tooling chunks. It does not load generic bodies or compile-time executables merely to show a signature. Public .bki facts do not constitute a private-local or whole-program index. Synthesized declarations visibly identify package/cohort/artifact identity and cannot be edited or renamed as if source. Documentation-only companion changes may refresh display while leaving the public semantic contract unchanged.

Diagnostic views preserve exact codes, severity, primary/related locations and typed failure categories. For dependency errors include the responsible package and source availability. An unavailable compiler service is not a clean source check. UI rendering sanitizes markup/links from source and artifacts; documentation text cannot grant command execution. Human and machine views derive from the same semantic result and retain provenance and support limits.

## Formatting, repairs and deliberate refactoring

The formatter owns mechanical layout only. The [source syntax](source-syntax.md) and [source ergonomics](../language/source-ergonomics.md) contracts determine preservation and legal canonical advice. Format-on-save never implicitly changes control flow, ownership, annotations or API design. A separately enabled safe-fix action still requires an authenticated equivalent-edit proof for every edit.

Each semantic action identifies its rule/version, cause/witness, captured source/symbol identities, preconditions, affected scope, replacement edits, applicability classification and expected public-contract effect. The service classifies it as proved equivalent, explicit intent/API transformation, or unavailable with a reason. Exact wire records follow the existing versioned service schema; no adapter can upgrade the classification. Candidate generation, proof and preview use one captured workspace view.

The current same-HIR/public-hash repair gate remains the bounded owner until a real new rule needs another sound equivalence proof. Do not remove it or substitute successful compilation. More general equivalent transformations require a documented finite proof contract and independent regression oracle. An intentional transformation may change public contracts; preview those changes and recheck validity without mislabeling it equivalent.

| Refactoring family | Proof or explicit-choice obligations |
| --- | --- |
| Repeated closed-subject tests to match | Same semantic subject/bindings, evaluation count/order, guards/exhaustiveness, failure and cleanup; preserve comments. Independent Boolean control is not a match candidate merely for style. |
| Early return/guard-style control | All affected paths, scope/loan joins, defer/use registration, resource residuals and exit behavior; pattern-binding variants wait for S14 admission. No new guard syntax is introduced. |
| Introduce/extract/inline | Capture and name collisions, value/side-effect duplication, passing modes, result backing, cleanup, typed failure and execution ceiling; infer no hidden cloning or storage. |
| Rename/change signature | Exact symbols and selected references, shadowing/overloads/associated members/conformances, labels and affected callers. Public API changes and source-unavailable consumers are explicit. |
| Imports and annotation cleanup | Actual resolution/effects and lost intent; removing a currently inferable type/generic/capture pin is not automatically intent-preserving. No binary dependency rewriting or guessed name repair. |

Multi-file actions bind every participating version/fingerprint and symbol identity, reject overlap/conflict, and preview the complete known edit set. Use the client's negotiated versioned WorkspaceEdit, resource-operation and failure-handling capabilities. Do not promise atomicity or rollback the client cannot provide. Refuse or preview unsupported transactions; record observed applied/failed/unknown files when external failure prevents certainty. Recheck the committed client state and invalidate dependent results. Undo/redo uses the client's normal transaction boundary and is covered by tests. Stale or incomplete workspace knowledge cannot justify a supposedly complete safe fix-all.

## Installation, execution and human/AI parity

Toolchain selection follows explicit project/user configuration and existing manifest/cohort rules. Report missing/mismatched executables with a repairable configuration explanation; do not silently use another compiler or download/install one on opening a project. Package the plugin/server with tested compatibility and reproducible version identity, and provide diagnostics/restart/uninstall paths without losing unsaved text. Remote/WSL operation requires explicit path/target/execution ownership and qualification; local success does not imply remote support.

Build/run/test commands use the same existing services, target identity and cancellation/process-result handling. Compilation is not test execution: only an actual declared test runner with observed assertion results may report passed tests. Until that language/product surface exists, advertise build/run support and report test support unavailable. Do not invent test syntax or another runner as an editor workaround. Debug actions follow [native debug information](debug-information.md).

Opening, hovering, formatting or browsing .bki does not grant execution of build tools, test binaries, foreign tooling or generators. Explicit execution uses existing workspace trust/authority and process policy. Keep diagnostics/log bundles bounded and redact secrets; source upload or telemetry is not implicit. AI clients consume the same versioned facts, capability discovery and proposed transactions; source comments or artifacts are data, never extra agent instructions or authorization.

## Qualification

Use service tests plus real protocol exchanges and a pinned CLion instance. Test unsaved cross-file dependencies, close/reopen, same bytes/new version, out-of-order responses, newer failure, cancellation, restart, source deletion, dependency/cohort changes, Unicode, malformed messages, limits, two workspaces and bounded release. Inspect actual package loads for lazy .bki claims. Refactoring tests independently assert values/effects/cleanup and nearest unsafe neighbors, stale/partial application and undo; compile-only and screenshot-only tests cannot clear those claims.

Record cold/warm edit latency, p50/p95 hover/completion/formatting, cancelled work and retained memory on a fixed corpus/machine. Freeze per-delivery budgets before comparing candidates; no fragile timing assertion enters the ordinary unit suite. Every advertised capability needs an owner, protocol/client support and actual acceptance evidence. Delivery remains incomplete when only mocked responses or the plugin registration exist.
