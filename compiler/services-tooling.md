# Compiler Services and Tooling

`Service.numericPolicyWithPolicy` inventories a physical source tree and checks
numeric literals through the existing lexer/parser and ordinary library compiler.
`numericPolicy` supplies default limits. The command is
`bukc numeric-policy <root> --out <report.json> [--strict]`. Report mode writes
current debt and qualification failures; strict mode exits unsuccessfully unless
all discovered sources and package/target pairs qualify and no diagnostic or
numeric violation remains. Reports use `buk.numeric-policy.v3` and record source,
manifest, snapshot and authority inputs with per-file/per-target diagnostics. The
`packages` table attributes the aggregate `mirWork` to each compiled (package,
target): `ownMirWork` is its compilation, `replayedMirWork` the retained work
replayed into later qualifications, `charges` how often either was charged. The
rows sum to `mirWork`, and `distinctMirWork` is the sum of own work (decision MW1),
which equals compiling each (package, target) once unless the run's library memo
evicts an entry and compiles it again. Each run has its own memo, so a report is
a function of its inputs, not of what the process compiled before.

Inventory discovers every manifest and `.buk` file, including ignored/generated
files, all declared source roots and inactive target variants. Missing, orphaned,
multiply owned, escaping or reparse-linked inputs reject coverage. Discovery has
default limits of 65,536 physical entries and depth 128, alongside the existing
package, source and manifest byte bounds. A source must actually participate in
a successful selected library compilation to qualify; discovery alone is not
compilation. Shared sources are checked for both admitted targets; explicitly
targeted sources use their declared targets. External dependency graphs absent
from the inventory cannot qualify it.

Qualification reuses the actual dependency compiler, authenticated imports and
normal binding/Meta/HIR/MIR/projection/codegen owners. It emits temporary objects
and library contracts, stopping before executable-entry selection, linking or
execution. MIR work and imported BKI bytes accumulate across the entire request,
including all package/target checks. Imported bytes count each distinct bundle
admission once per request, because the session admits a bundle once and every
later consumer or replayed library trace reuses that admission. In this aggregate
session, which is a single request, `MaxImportedBytes` therefore bounds the
distinct bundle image bytes the session decodes, verifies and retains (the
decoded contracts it retains are proportional to them), not the number of
qualifications that import them. Capacity and cancellation retain typed
failures. Native byte/entry/depth limits remain per loader invocation; the
reported counters do not measure total compiler work, memory or general binder
recursion. Cross-target compilation is not target execution evidence.

Aggregate MIR/import accounting is selected by the numeric-policy caller on the
shared compilation work context. Ordinary source-free/build callers retain their
existing work policy and cancellation checks; the separate CompilerSession query
limits are unchanged. This slice does not introduce aggregate build limits.

The checker never grants authority. Explicit administration uses
`bukc authority grant [--target <triple>] <manifest> <package>...`; omission selects
the admitted host. The existing authenticated grant owner stores each target in
`.buk/resolved-authority.<escaped-triple>.grant.json` beside the root manifest.
The v5 signed record binds the selected authority rows, every current request
and the complete authority scope computed by `Buk.Project.AuthorityScope`. A grant binds the
build environment (target, toolchain and compiler build identity), the
resolved graph shape, every package manifest, and the full content of every
package that requests authority and of every package in the dependency
closure of a requesting package. A package outside every requesting closure is
bound by its manifest, its position in the graph and its native inputs, but
not by its Buk source bytes. The requesting set is recomputed from the current
manifests and source declarations at every validation, so a source edit that
adds a request is not covered. Compilation caches keep full source identity
whatever the grant binds.
Normalized resolved locations bind a grant to its root; copying it to another
root does not authorize that graph. Old v4 records, duplicate/unknown JSON
members, noncanonical lists and mismatched current scope are rejected. PRJ032
names the changed scope fact. Numeric-policy qualification consumes one bounded
immutable authority capture for both image identities and authenticated state.
Report inputs record present/absent grants and fallback receipts plus
their authenticated RawFfi/Trusted/CanonicalStd outcomes; they expose no keys.

`verifyNumericPolicyInputsWithPolicy` (and the default `verifyNumericPolicyInputs`)
rediscovers inventory and reloads exact target/native/authority inputs. The command
`bukc numeric-policy verify-inputs <root> <report.json>` checks that input evidence
is current; it does not rerun library compilation or prove report execution.
Reports reject malformed/duplicate JSON members, null required members and
inconsistent counters.
Reads and writes are capped at 16 MiB. Output must be outside the audited tree
and recorded inputs, with no linked parent; replacement uses a temporary file.
These checks detect observed drift, not arbitrary concurrent filesystem mutation.
The harness binds the actual generation command and report hash to terminal
execution, then rechecks inputs at receipt issuance and publication.
Native declarations remain visible even when their tables are empty; the normal
manifest owner checks complete string-array, order/group and runtime value
shapes. Shared dependency snapshots are checked once per inventory traversal,
and library compilation stops advancing dependencies after a failure.

The active [CORE-EXPLAIN-001 checkpoint](../roadmap/history/core-explain-001.md) implements
`bukc explain ownership|failure|storage|borrow|execution|api [--json] <manifest>`
and `bukc explain api <before-manifest> <after-manifest> [--json]` over
`SemanticExplanationReportV1`. This is an incomplete implementation checkpoint,
not completion of the designed surfaces below. Public source/source-free views
share projection facts; local borrow witnesses retain roles and source ranges.
Human locations explicitly use zero-based UTF-16 offsets and retain diagnostic
notes. API differences include previous/current normalized facts.
`explain borrow` has one producer and one renderer (EXPLAIN-BORROW-QUERY-001,
ruling BP-R97): the build's own SemanticGeneric verification
(`MirAdmission.semanticGenericRejectionsWithWork`: the reachable function set,
its Verified(function) products and every rejection of the reported class in
DS1 order, whose head the build reports) and the borrow branch of
`CompilerSession.Explain`. Its diagnostics are the build's rendered diagnostics;
its witnesses, explanation identities and diagnostics name their member file
(`File`) with file-local offsets, so the borrow subject serves source
dependencies and composite packages (the other subjects keep SVC007/SVC017).
A materialized application the build never verifies is not explained. A driver
failure of the explained package (a revoked authority grant, PRJ032) takes the one
failure route of every driver failure (BORROW-WITNESS-001 DIAG item 3):
`explain borrow` returns the source-rejection document that carries the
failure's diagnostics, and explains no borrow, rather than an error result. The
normalized relation facts of private functions are the semantic `borrow`
operation's facts (`semanticReport "borrow"`); there is no separate text route.
Accepted source-operation records append resolved Take call-entry retirement and
cleanup transfer, typed-failure continuation/conversion, selected storage
destination and explicit Panic witnesses. They read the existing bound snapshot
after library projection verification. They do not claim path-sensitive execution
history, infer Copy from non-retirement, or treat an OwnedArray initializer
descriptor as an eager call. Explicit auxiliary allocators are never described as
implicit forwarding candidates. Public/source-free contract rows remain identical;
source-free records cannot supply these private operation ranges.

Source closure facts additionally explain inferred or pinned capture authority,
contextual or explicit parameter authority, nested-demand witnesses and recorded
capture retirement/cleanup transfer. Copy retains its explicit source choice
separately from normalized Take; initializer indices retain source Look separately
from normalized Take. Facts have source identities and UTF-16 witnesses, never
private compiler IDs. They imply no annotation-removal repair. Each fact charges
`explanation-work` before deduplication; this does not bound recursive binding.

`semanticExplanationRequest` uses the existing cancellation/limits policy;
`semanticExplanation` supplies defaults. Source traversal charges each visited
statement/expression to `explanation-work`, bounded by `MaxEvaluations`, separately
from query evaluation counts. Repair preflight retains the token and limits and
propagates cancellation/capacity; an ordinary unproven repair remains optional.
Execution explanations retain local NoSuspend and missing retained-backing
crossings from the existing specialization/frame and relation owners. Witnesses
name the live value and the statement containing suspension; identities include
the normalized requirement. Generic witnesses use the original source mapping.
Missing source origins for generated values are explicitly reported as unknown.
Query records expose the currently retained cache-entry generation, including a
stale successful value after a failed attempt. Baseline measurements reach body,
MIR and codegen-unit queries, repeat them and release their executor roots. These
generation counts are not heap-byte or distinct-object measurements.
No repair is offered for these intent-dependent crossings. Erased-interface
source explanations return an explicit unsupported report before projection.
Erased artifact projection, repair and API comparison retain the unresolved
BKI101 projection limitation.

`applySemanticRepair` accepts exact snapshot/file/fingerprint/public-hash
preconditions and authenticated binder canonical candidates. It stages and
rechecks immutable replacement bytes before returning a result. Explanation,
candidate selection and repair proof share one immutable compiler session.
`openSemanticDocument` owns one in-memory source document;
`semanticDocumentExplanation` returns its captured version and report.
`applySemanticDocumentRepair` uses the same proof and commits only if that version
is still current. `Update` also requires the current version, and every accepted
update gets a fresh version even when restoring identical bytes. Reads return
owned byte copies. This does not persist files; a save/LSP adapter remains open.
Source dependency
requests and broader explanation detail remain recorded in the checkpoint.

`explainSourceFreeRequest` takes an authenticated dependency, the existing
`QueryExecutor`, and a cancellation token. It queries the public contract and
referenced relation summaries through the same typed failure boundary as source
compilation. Callers own `BeginRequest()` between retained requests: this method
does not reset evaluation budgets or sticky capacity failure. `Release()` drops
query backing; the caller still owns the authenticated dependency. The convenience
`explainSourceFree` entry point uses a fresh executor. Authentication and initial
rehydration precede this request and are not included in its query counters.
Lazy relation queries charge their validated encoded section length before loading
or decoding through `QueryExecutor.ChargeWork`. `MaxImportedBytes` defaults to
134,217,728; `RequestWork["imported-bytes"]` records charged encoded relation bytes,
including refused work. Retained hits perform no load and incur no charge.
`BeginRequest` and `Release` reset these work counters with the other request state.
Other import sections are outside this policy route. Initial artifact admission
is charged separately, once per distinct admission, by aggregate sessions such as
the numeric policy.

`entryTypecheckRequest` accepts `QueryLimits.MaxSyntaxCharacters` (default
4,194,304 UTF-16 code units per entry source). The parse query checks this policy
before token/tree construction and returns `CompilationCapacity` with limit
`syntax-characters`; equality is admitted. This is request policy, not a grammar
restriction. Source loading already occurred, so this limit does not bound loader
I/O or the source buffer. Stage capacity is sticky until `BeginRequest()` and
cannot become a successful parent result even if a callback ignores the error.

`MaxSourceBytes` defaults to 16,777,216 per recursively loaded entry file. The
loader checks length before byte-buffer allocation and observes cancellation
between reads of at most 64 KiB and before returning a snapshot. Byte capacity
precedes UTF-8 validation; cancellation and capacity map to their typed compiler
outcomes. Shared defaults additionally limit manifests to 1 MiB each, total loaded
source bytes to 128 MiB, unique packages to 256 and active loader recursion to 128.
Cached dependencies are counted once; direct Loader.load uses the same defaults.
Native inputs remain outside these bounds.

`entryTypecheckLatest` runs the same entry check through a caller-owned
`QueryRequests<Result<Diagnostic list, CompilerFailure>>`. One coordinator serves
one stream of replacements. Starting a request clears its published result and
cancels the previous request; only the current uncancelled generation may set
`Latest`. A refused newer request also supersedes the old one. The default permits
two active generations; cancellation does not free a slot until work actually
finishes. `Release` clears the retained result and requests cancellation; disposal
also prevents new admission. Callback failures are reported after all captured
cancellations are attempted.

This is a service publication boundary, not a complete LSP adapter. Consumers use
the coordinator's current publication; previously returned values held by external
callers cannot be revoked. Generation counters describe coordinator-owned active
requests and the published result, not all compiler heap/backing generations.

This document owns the compiler service and adapter boundary for CLI, editor,
formatter, docs, debugging, explain, maps, and tests.

Buk.Compiler assembles workspace, query, check, build, projection, maps,
formatting, and debug-information services. Results are snapshot-bound typed
contracts. Console/protocol rendering remains adapter-owned.

CLI parses arguments and renders. LSP translates requests. Formatter consumes
lossless syntax/trivia. Docs consume projection. Debug consumes compiler maps
and a real native debugger. Explain/maps render compiler facts. Conformance
calls services directly. No adapter owns a parser, loader, binder, semantic
cache, or artifact truth.

Supported-form/API discovery reports only the active compiler/cohort surface.
Reserved design examples never become available APIs by document lookup.
Compilation checks and execution of declared tests are separate results;
the test command must execute assertions and report failures truthfully.

Canonical repairs bind snapshot, exact file identities/fingerprints, diagnostic
cause, preconditions, replacements and expected public-contract effect.
Separate proven equivalent edits from choices requiring program intent.
Inference explanations reuse [canonical local equations](../language/inference.md)
and their evidence/default origins; adapters do not rerun inference. Removing a
local type, explicit generic application or capture pin may discard intent even
when today's normalized contract agrees. Offer it with the lost constraint
identified; do not classify it as an automatic equivalent repair.
Begin with single-file atomic application: reject stale/overlapping edits,
stage replacements, apply at the stated scope, then recheck through the same
service. Invalid transactions change no file. Multi-file transactions are
admitted only for a real fix, with interruption recovery and exact scope.
No AI-specific analyzer, parser, cache or repair semantics is introduced.

## Command-line interface

`bukc` is the CLI adapter: `CommandLine` owns the argument grammar and usage text,
`Program` owns dispatch, presentation and exit codes, and every command calls a
compiler service. Flags may appear anywhere after `bukc`, before or after the
command words. Each flag has one arity across all commands: `--out`, `--profile`,
`--build-out`, `--module`, `--link`, `--target` and `--diagnostics` take the next
token as their value; `--locked`, `--strict`, `--raw`, `--json`, `--rotate-key`
and `--help` are switches. An unknown, repeated, value-less, disallowed or missing required flag
and a wrong positional count are usage errors. The command is the longest table
path that prefixes the positionals, so `numeric-policy verify-inputs` is not
`numeric-policy <root>`.

| Command | Positionals | Flags (required in bold) |
| --- | --- | --- |
| `build` | `<buk.toml>` | **`--out <directory>`**, `--profile`, `--locked` |
| `measure native` | `<buk.toml>` | **`--out <sample.json>`**, `--profile`, `--build-out <directory>` |
| `measure session` | `<buk.toml>` | **`--out <sample.json>`** |
| `resolve` | `<buk.toml>` | `--profile`, `--locked` |
| `package` | `<buk.toml>` | **`--out <archive.zip>`**, `--profile` |
| `emit hir`, `emit mir`, `emit c-header` | `<buk.toml>` | none |
| `emit llvm` | `<buk.toml>` | `--profile`, `--raw` (requires `--profile`) |
| `ffi bindgen` | `<header>` or `<buk.toml>` | **`--module <name>`**, **`--link <dependency>`**, **`--out <file>`** |
| `ffi verify` | `<buk.toml>` | none |
| `authority grant` | `<buk.toml> <package>...` | `--target <triple>` |
| `numeric-policy` | `<root>` | **`--out <report.json>`**, `--strict` |
| `numeric-policy verify-inputs` | `<root> <report.json>` | none |
| `unsafe-map` | `<buk.toml>` | `--json` |
| `explain` | `<code>`, `<subject> <buk.toml>` or `api <before.toml> <after.toml>` | `--json` (subjects) |
| `concurrency-map` | `<buk.toml>` | none |
| `facts` | `<operation> <buk.toml>` | none |
| `cache clean` | none | `--rotate-key` |
| `help` | none | none |

`--profile` names `baseline`, `o2`, `o3`, `size` or `size-aggressive`. `--help`
and `help` print the usage summary and exit 0. `explain` subjects are
`ownership`, `failure`, `storage`, `borrow` and `execution` (human or `--json`),
`api` over two manifests, and the text reports `ffi` and `concurrency`.
`explain <code>` (a diagnostic code such as `SEM202`, matched before the
subjects) prints that code's catalogue entry without a manifest: what the
diagnostic means, why, a minimal program that reports it and its fix
(`DiagnosticExplanations`, DIAG-003 item 2). The catalogue covers the 30 most
frequent codes of `tests/corpus`, SEM202 and SEM349 among them;
`DiagnosticExplanationTests` compiles every example (it reports exactly its
code) and every fix (it builds). An uncovered code is a usage error naming it.

Every bukc command attaches the per-user persistent library cache
([incremental compilation](incremental-compilation.md), decisions PC1–PC5).
`BUK_CACHE_MAX_BYTES` sets its size cap (default 2 GiB; `0` or an invalid value
turns it off), `BUK_CACHE_DIR` its location and `BUK_CACHE_KEY_DIR` its key
directory. When the key store cannot be used, a human-format command prints
`warning: persistent library cache disabled (<reason>): <repair>` once on stderr
and proceeds without the cache. `cache clean` removes every entry and, with
`--rotate-key`, the key. It fails with infrastructure code `CACHE001` (exit 2)
when the store has no location, or when an entry or the key could not be
removed; the message says what was already removed.

`facts <operation> <buk.toml>` prints one semantic report on stdout. It binds
the package through the build's own route: the dependency libraries compile and
load with their closure, the package's imports select their declarations, and
the package binds against those prepared imports. `facts check` and `build`
therefore report the same source diagnostics through binding, entry validation,
completed imported HIR and MIR admission, including their member-file positions.
Names exported only from target-selected dependency sources use that same route.
The command exits 1 when
the report holds an error-severity diagnostic, and 0 otherwise.

`ffi bindgen` routes by its input: a path ending in `.toml` (any case) is a Buk
manifest, and bindgen runs Clang over the one header of the declared C native
dependency named by `--link`, with that dependency's Clang path, include roots,
defines and options and the snapshot's target. Any other input is a C header
generated for the default Windows target with `clang` from the path. A missing
header, Clang failure, unsupported declaration or unknown, duplicate or non-C
native dependency is an infrastructure failure.

Every command accepts `--diagnostics human|json`; other values are usage errors.
Output on success goes to stdout; failures and usage errors go to stderr. Human
mode renders each source diagnostic as `path:line:column: ID [stage] message`
with the source line, a caret underline and each related span as a located note
with its label (`note: path:line:column: 'items' is borrowed here`); a
diagnostic without a known file keeps the structural form. An internal compiler
error prints `internal compiler error: <message>` and a note that the failure is
a compiler bug to report. JSON mode writes exactly one
`buk.cli-diagnostics.v1` object:

- `schemaVersion`: `"buk.cli-diagnostics.v1"`.
- `failure`: `diagnostics`, `infrastructure`, `internal`, `cancelled`,
  `capacity` or `usage`.
- `diagnostics`: an ordered array (for `diagnostics` only). Each item has `id`,
  `severity` (`"error"`: every source diagnostic is an error), `category`,
  `stage`, `path`, `line`, `column`, `endLine`, `endColumn` (one-based; the end
  is exclusive), `start` and `length` (UTF-16 source offsets), `message`,
  `related` (objects with the same location members), `notes` (strings) and
  `fixes`. Each `related` object also has `label`, the related span's role.
  Location members are `null` when the file or range is unknown.
- `fixes`: the repairs the producing stage proved for that diagnostic (an empty
  array when none). Each fix is `{id, applicability, start, length,
  replacement, message}`: the canonical fix id (for example `CAN023`), the
  applicability (`machine-applicable`: applying it keeps the program's meaning;
  `maybe-incorrect`: it compiles but may change an observable effect, so it
  needs review), the UTF-16 range it replaces (`length` 0 inserts), the
  replacement text and a one-line description. A CLI fix carries no `path` and
  no source fingerprint: it applies to the diagnostic's own `path` only (fixes
  that would leave that file are dropped). The service's canonical fixes carry
  their file and source fingerprint instead.
- `message`: the infrastructure, internal-error or usage message.
- `key`, `limit`, `maximum`, `observed`: the exceeded query key, limit name,
  configured maximum and observed amount (for `capacity` only).
- `function`, `sourceOffset` (optional, `capacity` only): present only when one
  function owns the crossing, today the borrow relation solve of one function
  (`relation-points`, `relation-edges`, `relation-facts`,
  `relation-retained-facts` and `relation-work`; BORROW-CORE-001 T2.6) and the
  borrow value recovery of one function (key `borrow-recovery`: `mir-work`, the
  10M steps of one recovery query; `recovery-depth`, 256 nested recoveries; and
  `derived-write-work`, 30M steps of the function's derived-write joins over all
  its queries; BP-R238). The derived-write limit bites on many storage-owning
  writes through one derived token in one function: thirty field stores and
  eight closures capturing the token compile; fifty and more reach the refusal
  (base `ffe430cce` failed fifty with the internal BND001 relation budget).
  `function` is that function's stable key text (for example
  `<package>/Main/function/Main`). `sourceOffset` is the start of the
  function's source range: a zero-based UTF-16 offset into the source file of
  the module that declares it, the same unit as a diagnostic's `start`. It is
  absent when the function has no source range (a synthetic function).
  Request-wide limits carry neither member.

The human form of a capacity failure is
`capacity: <limit> limit <maximum> exceeded at <key>`; a located one appends
` in function <function>`, then ` (source offset <sourceOffset>)` when the
offset is known (`QueryCapacity.describe`). The explain routes and the compile
host print the same text; the session API returns the typed `QueryCapacity`
with the same `Location`.

A usage error honors `--diagnostics json` when the flag was read before the
error: classification stops at the first malformed flag, and an invalid format
value is itself reported as human text.

The service reports carry the same facts per diagnostic (`SemanticDiagnosticV1`):
`Id`, `File`, `Severity`, `Category`, `Stage`, `Range`, `Message`, `Related` and
`Notes`. Each `Related` entry is `{Start, Length, Label}`, with the same role
label as the CLI's `related.label`; `Label` was added to schema version 1 as an
additive member (BORROW-WITNESS-001 T3.5). A test holds the service DTO and the
CLI JSON to identical facts over the diagnostic snapshot corpus.

Exit codes: 0 success; 1 source diagnostics or a strict numeric-policy failure;
2 infrastructure failure; 3 cancelled; 4 capacity exceeded; 5 internal compiler
error (a compiler invariant failed, see [MIR rejection
classification](diagnostics.md#mir-rejection-classification)); 64 usage error.

## Unified semantic explanation contract

`buk explain` is one compiler-service product surface over canonical semantic
facts, not a family of unrelated command implementations. Subjects select a
view over one snapshot-bound explanation model. The model may include, when
relevant:

```text
ownership / Look-Change-Take
failure and fallible-Take disposition
allocation / storage / StorageReclaim
borrowing / backing / invalidation / access
execution / suspension / crossing / blocking
Iterator protocol selection and ItemRelation
capability/effect authority
conformance / specialization
FFI / native link / ABI-layout evidence
meta / derive / generated provenance
query/rebuild cause and public-contract change
```

Every explanation has the same conceptual shape:

1. **subject** — stable source/declaration/expression identity in the current
   snapshot;
2. **normalized truth** — the semantic facts actually consumed by later stages
   and projected where public;
3. **cause/witness** — the smallest source operation, selected contract or
   authenticated boundary that introduced the relevant fact;
4. **consequence** — why the program is accepted/rejected or why an API/rebuild
   consequence follows;
5. **minimum repair** — only when a machine-proven semantics-preserving repair
   exists, with preconditions and expected public-contract effect;
6. **unsupported/unknown reason** — explicit when the active cohort cannot prove
   a stronger answer.

Human CLI rendering, structured JSON/protocol output, LSP hover/actions and
coding-agent consumption use this same result. An adapter may filter or format
fields but cannot recompute semantic truth or invent a different repair. Stable
public facts use `.bki` identities; compiler-private LoanId/OriginId/CFG/query
implementation details remain outside the ordinary model except in an explicit
expert debug view.

The initial paved command vocabulary is:

    buk explain ownership
    buk explain failure
    buk explain storage
    buk explain borrow
    buk explain execution
    buk explain iterator
    buk explain effects
    buk explain api

Existing specialist subjects such as specialization, optimization, FFI, link,
meta/derive, Unicode, temporal and concurrency remain views over the same
service contract as they land. Command spelling is adapter policy; the typed
explanation result and semantic facts are canonical. `buk explain api` reports
the normalized public contract, its origin/ceiling, source-free identity and the
API-diff consequence of the current candidate where available.

Planned surfaces include:

    buk check
    buk build
    buk emit hir|mir|llvm|asm
    buk explain ownership|failure|storage|borrow|execution|iterator|effects|api
    buk explain specialization|optimization
    buk expand [--derive]
    buk explain meta|derive
    buk bindgen
    buk explain ffi <symbol-or-wrapper>
    buk explain link
    buk unsafe-map [--json]
    buk layout <type>
    buk emit c-header
    buk explain unicode
    buk format
    buk doc
    buk test

Command spelling is adapter policy; queries/facts are canonical.

Expansion services render canonical generated Buk, receipts, exact dependency
reads, authority, budgets, artifacts, and multi-origin source maps. LSP provides
generated-source navigation and expansion lenses. Meta debugging traces the one
typed evaluator through retained query records; adapters never re-execute a
generator to invent another answer.

Formatting is deterministic, syntax-based, trivia-preserving, recovery-safe,
and idempotent. LSP overlays are immutable snapshot inputs with cancellation
and stale suppression. Hover/completion/navigation/actions use CLI-equivalent
semantics.

Ordinary hover/explain renders Look/Change/Take, values changed/taken, each
fallible owner's Returned/Transferred/Discharged/Committed failure disposition,
owned/borrowed result and finite backing/invalidator relation, execution ceiling,
allocation/storage/StorageReclaim, MustDrop cleanup, and crossing/affinity. It
never exposes LoanId, OriginId, RegionId, or PointId outside an explicitly
expert solver-debug view.

Borrow explain renders a lending Iterator's normalized ItemRelation preset and
exact finite expansion, source place, yielded item, backing, invalidator, last
use, conflicting `Next`/Change activation, and generation/reset/rewind witness.
It consumes solver facts and never infers forwarding or provenance from source
spelling.

Go-to-definition prefers current source, dependency source, tooling-companion
mapping, synthesized read-only declaration from the semantic index, generated
origin, or FFI wrapper/raw/treaty chain in that order. Rename stops honestly at
source-unavailable boundaries. LSP hover and ordinary binding load no generic
body or meta capsule merely to display a declaration.

Debug maps bind origins, symbols, lowered functions, locals, types,
ABI/layout, and artifact identity. The adapter never advertises process control
without a working backend.

All tools use the same query engine. Latency comes from reuse/cutoff/focus, not
duplicate compiler paths. Unsupported facts are omitted with an exact reason,
never guessed from spelling or LLVM names.

Each public query is named by `QueryKey<'T>`. The internal cache identity is the
printable name plus the exact result `System.Type`; callers cannot evaluate an
arbitrary string as an unrelated result type. Dependency records keep compact
printable names, while invalidation, cycle detection, cancellation, retry, and
fingerprint cutoff remain properties of the same serial in-memory executor.

Service results crossing snapshots contain stable keys/content hashes and are
rehydrated to current-snapshot handles. Stale dense IDs are never reused. A
rebuild-cause explanation is the query record's actual dependency/cutoff story,
not an adapter reconstruction.

FFI explain combines Raw/generated origins, logical native dependency, selected
target link input, treaty evidence, ownership and
retention witnesses, callback/blocking/thread policy, AbiPlan/LayoutPlan,
symbol/logical-dependency/LinkPlan facts, and unsafe categories. Header and unsafe-map services consume
typed query/projection facts; they never scan source or generated text.
Link explain renders the final deterministic order, transitive origin,
artifact/SDK identity, groups, whole-archive decisions, and runtime payloads
from LinkPlan/RuntimePackagePlan rather than reconstructing flags.

Unicode explain reports data/generator identity. Formatting explain reports
segments, formatter, sink, capture backing, allocation, and explicit locale
absence/presence. Optimization explain reports vector plan/blocker, logical and
physical lowering, proofs, tail, target feature/guard, and fallback. CLI/LSP
never rerun competing analyses.

Temporal explain reports nominal meaning, mapping/resolver, TZDB/schema/data
identity, clock source/domain, timeout versus cancellation, and persistence
choice. `buk explain concurrency <function>` and `buk concurrency-map [--json]`
report capture crossing/backing/join, active locks and abstract order paths,
blocking, suspension hazards, channel/permit ownership, atomic publication,
parallel plan/blocker, and definite/proven/potential/unknown classification from
the canonical query records.

During capsule import, Service uses Hir.closureEnvironmentTypes on rehydrated bodies
and actual field/application identities. It passes those environment template IDs
to imported binding so fresh applications retain the scoped environment role.
This only defers the durable-field rejection for those applications; combined HIR
still authenticates their closure construction and checks escapes independently.
No name heuristic or additional BKI field supplies this role. Current composed
callback source-free execution evidence remains same-process Windows.

## Failure sites and public contract drift

CORE-FAILURE-SITES-001 completes the existing semantic explanation service with
a record for every resolved fallible call site. Each record identifies source
range/stable semantic origin, native failure domain, handling boundary or
propagation destination and selected identity/Never/direct From conversion.
Take-owner Returned/Transferred/Discharged/Committed facts remain separate
ownership records. Nested calls, catch, attempt and generic specialization must
not be misreported as unconditionally propagating.

CLI function filtering and JSON consume that same bounded query. LSP renders a
configurable hint on propagating calls, enabled by default when implemented;
formatting and stored source acquire no marker. Source-free input exposes the
authenticated public contract, not invented private body locations.
Incomplete/unknown results are explicit; no text scan or second editor inference
engine substitutes for semantic facts.

Extend the existing API-diff route to connect actual inferred changes and
deliberately published ceilings to the changed definition and selected prior
public baseline. Include execution, failure, relation/access, effects,
allocation, safety and ownership consequences. Compatibility checking requires
that explicit baseline and its identity; no baseline implies no drift guarantee.
Optional pins remain optional. Repairs use the existing equivalent-edit/recheck
protocol and never force redundant annotations onto every export.

These are designed completion targets. Current SemanticExplanationReportV1 and
its retained evidence do not establish this complete per-call/editor matrix.
Native/source-free records, handler/conversion cases, stable JSON, work limits
and cancellation are the acceptance boundary; LSP presentation follows the same
service when editor delivery is eligible.

### Contract and explanation acceptance

Complete CORE-FAILURE-SITES-001 and baseline-linked drift with the existing
packaging/service vertical, before claiming third-party public-contract stability.
CLI/JSON is the first consumer; a complete LSP is not a prerequisite. Test body
edits with equal published summaries, changed access/effect/failure facts, valid
and exceeded deliberate ceilings, absent/stale baselines, generic specialization
and authenticated source-free declarations. Report source operations and exact
old/new guarantees; body bytes alone do not imply a semantic API break.

Each rejected borrowing/execution case needs a compact plain-language cause,
the conflicting operation and relevant source/backing/last-use or invalidator
witness. A solver atom or diagnostic ID alone is not sufficient user explanation.
Nearest valid/invalid neighbors, unsupported facts, cancellation and work limits
must preserve honest results. Fixes remain snapshot-bound and proof-qualified;
an explanatory suggestion is not automatically an equivalent edit.

## Borrow repair policy

N9 completes the existing equivalent-edit service under D08 and
CORE-FAILURE-SITES-001. Rank relevant suggestions as: end/reorder last use;
narrow the callee's proved access; split/partition; transfer a dead source;
store identity through an index/Handle; explicitly duplicate or retain.
This is a guidance order, not an equivalence classification.

Only an individually proved, snapshot-bound edit with satisfied preconditions
is machine-applicable as an equivalent `buk fix`. Reordering must preserve
effects, reads, failure/Panic order, cleanup and alias observations. Access
narrowing requires the callee's actual summary. Split, Take and Handle rewrites
also need proof; otherwise they are explicit intent choices, even when the
edited program compiles. A dead source alone proves no cleanup/policy equivalence.

Clone, ToOwned and Retain are never automatic borrow/backing/invalidation
repairs. Describe their actual allocation, failure, identity, cleanup and
remaining backing consequences. Retain preserves object identity and need not
allocate; Clone can retain external view dependencies; ToOwned remains bounded
by its destination. Do not label every duplication as detachment.

CLI, JSON and LSP use this same semantic result and explicit unsupported reasons.
Test stale snapshots, missing proof, observable reordering counterexamples,
source/destination escapes and refusal to auto-apply duplication. No editor-side
heuristic or new repair engine supplies authority absent from the compiler.


## CLion-first product acceptance

The [tooling product plan](../roadmap/tooling-product-plan.md) audits the current
implementation and records the accepted future delivery contracts. CLion is the owner's first IDE;
CLI/JSON and LSP remain editor-independent clients of this service. This section
adds owner-adopted acceptance requirements, not implementation evidence. The subordinate [editor services](editor-services.md) and [debug-information](debug-information.md) references specify the detailed workspace/protocol/edit and native-debug contracts; they do not introduce another semantic owner.

Formatting and semantic editing have different authority. Formatting changes
layout only through existing lossless syntax/trivia, preserving token spelling,
comments and meaning; versioned whole-file/range results report their exact
scope. Unsupported recovery produces no destructive repair. The product plan
specifies initial layout defaults for the first formatter task. `Lexer.reconstruct`
is not formatting, and the repository's Fantomas command remains F# tooling.
Semantic transformations use authenticated rules, explicit proof/intent
classification, preview, exact affected identities and recheck. Independent
Boolean control does not become algebraic match for aesthetic uniformity.

The existing single-document repair service does not establish dependency-aware
or multi-file transactions. Extend its snapshot/loader/query owners for current
unsaved workspace overlays before advertising those capabilities. Distinguish
mechanical formatting, proven equivalent repair, intentional API transformation
and unsupported suggestion. Compiling an edited program is not an equivalence
proof. Annotation removal may discard user intent even with equal current types.

LSP and coding-agent results use the same stable subjects, content identities,
witnesses, public contracts and capability/support reasons. Position encoding,
message framing, cancellation, capacity, failed-newer-request suppression and
workspace isolation have executable protocol tests. The editor owns its buffers,
undo and saves; versioned workspace edits cannot promise client-independent
multi-file atomicity. Refuse/preview operations where required transaction
capabilities are unavailable and report partial external failure honestly.

Public .bki browsing uses authenticated lazy indexes/relations and synthesized
read-only declarations when source is absent. It does not create a local-variable
index, invent implementation text or run generic/Meta executables for display.
Completion and symbol lookup come from compiler queries, not an editor grammar
or a Kotlin type checker. Native JetBrains UI extensions may improve preview and
contract presentation without becoming semantic owners. Pin and verify actual
CLion/LSP modules and versions rather than assuming equal API availability in
all JetBrains products. Opening a project does not silently grant execution of
build tools, test programs, foreign tools or generators.

Native debugging requires build-matched compiler origins, lexical scopes,
statement and variable locations, concrete layouts and native symbols. .bki
alone is insufficient. First qualify a real source breakpoint/step/locals path
through a supported CLion debugger and the Buk build; do not build a second
process debugger or assume LSP supplies debugger control. Typed failure, Panic
and Trap are distinct stopping policies. Automatic value inspection performs
bounded reads without executing user formatting/getters in the target; moved,
expired, unavailable and optimized-out values stay explicit. Runtime logical
stacks and Meta/generated origins are later consumers of real runtime/evaluator
facts, never reconstructions guessed from lowered names. Correct debug maps and
optimized builds share source/target/profile/artifact identity; debug symbols do
not freeze or promise recoverability of values optimization has removed.
