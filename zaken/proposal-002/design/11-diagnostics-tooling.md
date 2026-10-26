# Zaken engineering design: diagnostics and tooling (DIAG)

The diagnostic data model, the JSON contract `zaken.diagnostic.v1`, the code
space and its budget, fixes and the proof harness, the explain database, and
the tool surfaces built on them: `zaken query`, LSP, MCP, `outline`, test
events and `api diff`.

Status: design for review. Nothing here is implemented or measured. Normative
inputs: [../13-agent-tooling.md](../13-agent-tooling.md) (AF-L5, AF-L7, AF-C1
to AF-C9, AF-T1 to AF-T8, AF-D1 to AF-D5), [../02-philosophy.md](../02-philosophy.md)
P8 and §2.4 (≤ 250 user-facing codes), [../12-performance.md](../12-performance.md)
T11 to T13, [../05-errors.md](../05-errors.md) §5.9, and
[00-architecture.md](00-architecture.md).

## 1. Purpose and scope

Every fact the compiler reports reaches people, editors and agents through one
object. P8 fixes the direction: the structured object is the product, and every
rendering (terminal, LSP, MCP, SARIF) is derived from it. This document defines
that object and the tools that serve compiler facts without recomputing them.

**In scope:**
1. `zaken_diag`: the Rust data model, codes and their registry, message
   templates, renderers, the JSON schema, the explain database.
2. The code space ZK0001–ZK0999: blocks per subsystem, the ≤ 250 user-facing
   budget, stability rules (AF-C1).
3. Exit codes (AF-C9), used by every command ([01-driver-query-cache](01-driver-query-cache.md) §4.6).
4. The fix model and the AF-C3 proof harness.
5. Cascade suppression (AF-C8) and "did you mean" suggestions (AF-D5).
6. The servers hosted in `zaken_driver`: `query`, `lsp`, `mcp`, `outline`,
   `test_runner`, `api_diff`: their operations, payloads and latency targets.

**Non-goals:**
- Deciding any diagnostic's condition. Each code's producer (SYN, RES, TYP,
  BCK, ANL, INT, CG) decides when it fires and fills its facts. This document
  fixes the shape, not the analysis.
- Warnings. There are none (AF-C7). Advice lives in `zaken lint`, outside the
  compiler's code space.
- The query engine, caching and scheduling ([01-driver-query-cache](01-driver-query-cache.md)).
- The formatter algorithm ([02-syntax](02-syntax.md) §4.8); this document only
  wires it into `fmt`, `fix` and LSP formatting.
- A debugger adapter (DAP) and a hosted documentation site.

## 2. Owner

| Module | Contents |
| --- | --- |
| `zaken_diag::model` | `Diagnostic`, `Label`, `DiagSpan`, `Facts`, `Fix`, `OriginFrame` |
| `zaken_diag::codes` | Generated from `codes.toml`: `Code` constants, block table, message templates, fact keys per code, fix status |
| `zaken_diag::render` | Human renderer, JSON writer, SARIF mapping |
| `zaken_diag::explain` | The explain database (`explain/ZKnnnn.md`, embedded at build time) |
| `zaken_diag::suggest` | Edit-distance ranking for "did you mean" over candidate sets supplied by the producer |
| `zaken_diag::sink` | `DiagSink`: collection, cascade suppression, ordering |
| `zaken_driver::query` | `zaken query` operations (§4.8) |
| `zaken_driver::lsp`, `zaken_driver::mcp` | Servers (§4.9, §4.10) |
| `zaken_driver::outline`, `test_runner`, `api_diff` | §4.11–§4.13 |
| `codes.toml` | The versioned code index; removing or renumbering an entry fails the repository check |

`zaken_diag` depends only on `zaken_base`. Adding a code is a change to
`codes.toml` reviewed with the producer's change; the block owner (§4.4)
approves it.

## 3. Interfaces

```rust
// zaken_diag
pub struct DiagSink { /* per query execution; owned by the producer */ }
impl DiagSink {
    pub fn emit(&mut self, d: Diagnostic);
    pub fn poison(&mut self, key: CauseKey);           // later diagnostics with this cause are suppressed
    pub fn finish(self) -> Box<[Diagnostic]>;          // sorted, deduplicated
}
pub fn build(code: Code, primary: Label) -> DiagBuilder; // .secondary(..).fact(..).fix(..).alternative(..)
pub fn render_human(d: &Diagnostic, files: &dyn SourceMap, out: &mut dyn Write, color: bool);
pub fn write_json(d: &Diagnostic, files: &dyn SourceMap, out: &mut Vec<u8>); // zaken.diagnostic.v1, one line
pub fn to_sarif(ds: &[Diagnostic], files: &dyn SourceMap) -> serde_json::Value;
pub fn explain(code: Code) -> Option<&'static ExplainEntry>;

pub trait SourceMap {                                  // implemented by the driver over the current revision
    fn path(&self, f: FileId) -> &str;                 // package-relative, forward slashes
    fn resolve(&self, s: DiagSpan) -> (FileId, TextRange); // anchors resolved through item_anchors (SYN §3.1)
    fn line_index(&self, f: FileId) -> &LineIndex;
    fn text(&self, f: FileId) -> &[u8];
}
```

**Facts produced:** none semantic. `zaken_diag` produces renderings. The
servers read: `ModuleDiagnostics`, `Signature`, `ModuleInterface`, `BodyHir`,
`BodyFacts`, `Eval`, `TestPlan` and the graph's reverse edges, all through
the engine ([01](01-driver-query-cache.md) §4.2). **Every answer is computed by
the code that compiles** (13 §13.4): a query operation demands the owner's
query and formats its result; it never re-derives a fact.

## 4. Data structures

### 4.1 The diagnostic model

```rust
pub struct Code(NonZeroU16);                 // 1..=999, rendered "ZK0120"
pub enum Severity { Error }                  // AF-C7: the compiler has no other level

pub struct Diagnostic {
    pub code: Code,
    pub message: Text,                       // rendered from the code's template and facts at build time
    pub primary: Label,                      // exactly one (AF-C2)
    pub secondary: Vec<Label>,               // each labelled; producer order
    pub facts: Facts,                        // AF-C4: expected/found, conflicting operations, …
    pub fix: Option<Fix>,                    // at most one, machine-applicable and proven (AF-C3)
    pub alternatives: Vec<Text>,             // choices left to the reader
    pub notes: Vec<Text>,                    // "= note:" lines; derived from facts where possible
    pub origin: Vec<OriginFrame>,            // generated code: the chain to the @derive or splice site (AF-L5)
    pub cause: Option<CauseKey>,             // for cascade suppression (§7.2)
}
pub struct Label { pub span: DiagSpan, pub text: Text }
pub enum DiagSpan {
    File { file: FileId, range: TextRange },          // syntax-level diagnostics (S1), keyed by file content
    Item(AnchoredRange),                              // S2–S9 diagnostics: token-relative (02-syntax §3.3);
}                                                     // AnchoredRange is zaken_base data, resolved by zaken_syntax::resolve
pub struct Facts(Vec<(FactKey, FactValue)>);           // sorted by key; keys declared per code in codes.toml
pub enum FactValue { Str(Text), Int(i64), Bool(bool), Span(DiagSpan), Type(Text), List(Vec<FactValue>) }
pub struct Fix { pub title: Text, pub edits: Vec<Edit> } // edits non-overlapping, sorted
pub struct Edit { pub span: DiagSpan, pub new_text: Text }
pub struct OriginFrame { pub span: DiagSpan, pub label: Text } // e.g. "expanded from @derive(Eq) here"
pub type Text = Box<str>;
```

**Positions stay out of products (INV-X-6).** Diagnostics produced by body,
signature and analysis queries carry `DiagSpan::Item` spans: an item anchor
plus non-trivia token ordinals and byte offsets inside tokens
([02-syntax](02-syntax.md) §3.3). A line inserted above a function, or any
whitespace or comment edit inside it, leaves those products byte-identical
(E1) and the stored spans still resolve to the right text; the renderer
resolves them through the current revision's tree and anchor table. Facts that mention a position (`loanLiveUntil` in
13 §13.3) are `FactValue::Span` and are rendered as `"line:col"` at output
time. Messages never contain positions.

**Standard fact keys** (used by many codes; a code may add its own):
`expected`, `found` (types, as rendered by `zaken_sema`), `place`,
`loanKind`, `conflict`, `loanCreatedBy`, `loanLiveUntil`, `errorSet`,
`missing`, `idiom` (AF-L7), `candidates` (suggestions), `evalTrace`.

### 4.2 Spans and positions in output

- `line` is 1-based. `col` is a 1-based **UTF-8 byte** column. `endLine` and
  `endCol` are exclusive. For ASCII text the byte column equals the character
  column, and byte columns are what every tool can compute without Unicode
  tables.
- `file` is the path relative to the package root, with forward slashes.
  Generated files appear as `.zaken/gen/<hash>/<name>.zk`.
- LSP ranges are converted to the client's negotiated `positionEncoding`:
  `utf-8` when the client offers it (LSP 3.17), otherwise `utf-16`. The
  `Diagnostic.data` payload keeps the byte columns of the JSON object, so the
  payload is byte-identical across transports (AF-C6).

### 4.3 The JSON contract `zaken.diagnostic.v1`

The object of 13 §13.3 is normative; v1 adds three optional fields: `notes`,
`origin` (required by AF-L5, absent from the example) and the shape of `fix`.

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "zaken.diagnostic.v1",
  "type": "object",
  "required": ["schema", "code", "severity", "message", "primary", "secondary", "facts", "fix", "alternatives", "explain"],
  "additionalProperties": false,
  "properties": {
    "schema":   { "const": "zaken.diagnostic.v1" },
    "code":     { "type": "string", "pattern": "^ZK[0-9]{4}$" },
    "severity": { "const": "error" },
    "message":  { "type": "string", "minLength": 1 },
    "primary":  { "$ref": "#/$defs/span" },
    "secondary":{ "type": "array", "items": { "$ref": "#/$defs/span" } },
    "facts":    { "type": "object", "additionalProperties": { "$ref": "#/$defs/fact" } },
    "fix":      { "oneOf": [ { "type": "null" }, { "$ref": "#/$defs/fix" } ] },
    "alternatives": { "type": "array", "items": { "type": "string" } },
    "notes":    { "type": "array", "items": { "type": "string" } },
    "origin":   { "type": "array", "items": { "$ref": "#/$defs/span" } },
    "explain":  { "type": "string", "pattern": "^zaken explain ZK[0-9]{4}$" }
  },
  "$defs": {
    "span": { "type": "object", "additionalProperties": false,
      "required": ["file", "line", "col", "endLine", "endCol", "label"],
      "properties": { "file": {"type": "string"}, "line": {"type": "integer", "minimum": 1},
        "col": {"type": "integer", "minimum": 1}, "endLine": {"type": "integer", "minimum": 1},
        "endCol": {"type": "integer", "minimum": 1}, "label": {"type": "string"} } },
    "fact": { "oneOf": [ {"type": "string"}, {"type": "integer"}, {"type": "boolean"},
                         {"type": "array", "items": { "$ref": "#/$defs/fact" }} ] },
    "fix": { "type": "object", "additionalProperties": false, "required": ["title", "edits"],
      "properties": { "title": {"type": "string"},
        "edits": { "type": "array", "minItems": 1, "items": { "type": "object", "additionalProperties": false,
          "required": ["file", "line", "col", "endLine", "endCol", "newText"],
          "properties": { "file": {"type": "string"}, "line": {"type": "integer"}, "col": {"type": "integer"},
            "endLine": {"type": "integer"}, "endCol": {"type": "integer"}, "newText": {"type": "string"} } } } } }
  }
}
```

- Key order in the output is fixed (the order of `required`, then `notes`,
  `origin`), so payloads are byte-comparable.
- `primary.label` may be empty; `secondary` labels may not (AF-C2).
- **Streams.** `--format json` writes JSON Lines: one diagnostic per line in
  the order of INV-DRV-1, then one summary line
  `{"schema":"zaken.summary.v1","command":"check","errors":3,"exitCode":1,"durationMs":412}`.
- **Versioning.** Fields are only added, never removed or retyped, within v1.
  A breaking change is `zaken.diagnostic.v2`, served alongside v1 for one
  edition.

### 4.4 The code space

**Rules (AF-C1).** A code is never reused or renumbered. A code whose
condition disappears is marked `retired` in `codes.toml` and keeps its explain
entry, with a migration note when a removed form is involved (AF-D2). Each
block belongs to one subsystem document, which allocates inside it.

| Block | Owner (design doc) | Subject | Budget at 1.0 | Codes fixed by the chapters |
| --- | --- | --- | ---: | --- |
| ZK0001–ZK0099 | SYN ([02](02-syntax.md) §4.9) | Lexing, parsing, syntax validation, foreign idioms | 50 | — |
| ZK0100–ZK0199 | BCK ([06-borrowck](06-borrowck.md)) and ANL ([07-analyses](07-analyses.md)) | Ownership. Sub-blocks: 0110–0119 view kinds and boundaries (BCK); 0120–0129 loan conflicts (BCK); 0130–0139 lambdas and captures (BCK); 0140–0149 scopes and task crossing (BCK 0140–0142, ANL 0143); 0150–0159 moves, initialization and drops (ANL); 0170–0179 arena and allocator rules (TYP 0170); 0180–0189 arena reset (BCK); 0160–0169 and 0190–0199 reserved | 45 | ZK0110–ZK0115, ZK0120–ZK0128, ZK0130–ZK0132, ZK0140–ZK0143, ZK0150–ZK0153, ZK0170, ZK0180 (as allocated by 06 and 07; see §12 item 5) |
| ZK0200–ZK0299 | RES ([03-resolve-interfaces](03-resolve-interfaces.md)) | Names, imports, modules, visibility, naming convention, coherence, `.zki` | 30 | ZK0240 `null`/`nil` (AF-L7), ZK0241 foreign member names `.Count()`, `.Length` (AF-L7) |
| ZK0300–ZK0399 | TYP ([04-types-hir](04-types-hir.md)) | Types, inference, generics, interfaces, conversions, patterns, exhaustiveness | 40 | — |
| ZK0400–ZK0449 | ANL ([07-analyses](07-analyses.md)) | Failure: `try`, `catch`, `attempt`, `fail`, discards, must-finish | 15 | ZK0416–ZK0421 (05 §5.9), ZK0422 (07) |
| ZK0450–ZK0599 | reserved | Future language features | 0 | — |
| ZK0600–ZK0699 | INT ([08-interp-meta](08-interp-meta.md)) and TYP | Compile-time evaluation, budgets, reflection, generators, `quote`/splice, `$"…"` holes and specs, taint | 25 | ZK0610 format hole or spec; ZK0620–ZK0623, ZK0630–ZK0631, ZK0640, ZK0650–ZK0652 (08) |
| ZK0700–ZK0749 | ANL/CG | `unsafe`, `extern`, FFI, `@repr` | 8 | — |
| ZK0750–ZK0799 | DRV ([01](01-driver-query-cache.md)) | Manifest, lock, versions, options, `[unsafe] allow`, target files, vendor | 20 | — |
| ZK0800–ZK0849 | CG ([09-codegen](09-codegen.md)) | User-facing build and link errors (instantiation depth, missing `Main`, unsupported target, link failure with a named symbol) | 5 | ZK0801 instantiation depth exceeded (09) |
| ZK0850–ZK0899 | DIAG | Tool-level user errors: test runner (snapshot mismatch reporting, bad filter), `api diff` inputs, `fix` conflicts | 7 | — |
| ZK0900–ZK0999 | DRV/DIAG | Infrastructure and internal (**not** counted against the 250) | — | ZK0900 internal compiler error, ZK0901 input I/O error, ZK0902 cache discarded (log only), ZK0903 toolchain component missing (linker, C compiler), ZK0904 capacity exceeded, ZK0905 cancelled, ZK0906 daemon protocol mismatch, ZK0907 cache lock timeout |

The block budgets sum to 245, leaving 5 for a later amendment, within the 250
of 02 §2.4. The repository check counts allocated,
non-retired codes per block and in total (INV-X-9). `zaken lint` findings use
the same JSON shape with codes `ZL0001`–`ZL0999` and `"severity": "lint"`
under the separate schema `zaken.lint.v1`; they never come from `check` or
`build` and do not count against the budget.

`codes.toml` entry:

```toml
[ZK0120]
name     = "borrow-conflict-exclusive"   # stable kebab-case id
block    = "BCK"
status   = "active"                      # active | retired
since    = "2027"                        # edition
message  = "`{op}` needs exclusive access to `{place}`, but {holder} is still reading it"
facts    = ["place", "loanKind", "conflict", "loanCreatedBy", "loanLiveUntil"]
fix      = "none"                        # none | proven | candidate (candidate is never emitted as `fix`)
```

### 4.5 Exit codes (AF-C9)

| Code | Meaning | Examples |
| ---: | --- | --- |
| 0 | Success | Clean `check`; all tests passed |
| 1 | User error | Any ZK0001–ZK0899 diagnostic; failing tests; invalid command line |
| 2 | Infrastructure | ZK0901, ZK0903, ZK0906, ZK0907; network failure in a fetch |
| 3 | Capacity | ZK0904: memory limit, a file over 4 GiB (u32 offsets), id space exhausted, disk full |
| 4 | Internal error | ZK0900: a compiler panic or broken invariant, with a reproducer command |
| 130 | Cancelled | ZK0905: Ctrl-C, or an LSP or MCP request cancelled |

`zaken run` and `zaken test` pass a program's exit code through once it has
started (101 for a panic, 05 §5.11); the JSON summary's `"exitSource":
"program"` distinguishes it. The highest-priority class wins when several
apply: internal > capacity > infrastructure > user > cancelled.

### 4.6 The fix model

1. **At most one fix per diagnostic**, and only machine-applicable ones. A
   repair that needs a choice goes to `alternatives`.
2. A code may emit `fix` only when `codes.toml` says `fix = "proven"`, which
   requires the harness of §7.3 to pass on every corpus case of that code. A
   producer can construct a `candidate` fix, which is tested but rendered as
   an alternative.
3. Edits are non-overlapping, sorted, inside files of the root package (never
   in dependencies, Std or `.zaken/gen`), and produce formatter-canonical text
   for the edited lines. `zaken fix` still formats touched files afterwards.
4. Edit spans use the same `DiagSpan` form (`AnchoredRange` from
   `zaken_base`), so a fix inside a body is position-free in the product and
   is resolved at output time by the driver's `SourceMap`, which calls
   `zaken_syntax::resolve`.
5. `zaken fix` applies all fixes, re-checks, and repeats to a fixpoint (at
   most 8 rounds). Two fixes that overlap in one round: the one whose
   diagnostic sorts first applies; the other waits a round.

### 4.7 The explain database

One file per code, `zaken_diag/explain/ZK0120.md`, embedded in the binary:

````markdown
---
code: ZK0120
title: Exclusive access while a view is live
---
A place cannot be changed while a view of it is still used. …

wrong:
```zaken expect: error ZK0120
let price = prices.Get("apple")!
prices.Insert("pear", 3)
Use(price)
```
right:
```zaken expect: ok
let price = prices.Get("apple")!
Use(price)
prices.Insert("pear", 3)
```
````

- Each entry is ≤ 300 tokens, counted with the agents' tokenizer by the
  repository check (AF-C5).
- Both examples are compiled by the corpus runner: the wrong one must produce
  exactly that code, the right one must be clean.
- Foreign-idiom codes (ZK0040–ZK0054, ZK0240, ZK0241) list each idiom in one
  line and give one wrong/right pair for the most common one.
- `zaken explain ZK0120 --json` returns `{"code", "title", "body", "wrong",
  "right"}`.

### 4.8 `zaken query` operations

Positions are `file:line:col` (§4.2 units). Output is `zaken.query.v1`:
`{"schema":"zaken.query.v1","op":…,"args":…,"result":…}`; `--format human`
prints a short text rendering. Each operation names the query it demands; none
computes anything itself.

| Operation | Result | Computed by | Milestone |
| --- | --- | --- | --- |
| `type-at F:L:C` | Type, kind (scalar, owned, view), mode, and for views the dependency set | `BodyHir` (TYP) | M2 |
| `signature Name` | Full signature with the `from` set (declared or defaulted, marked which) and the error set | `Signature` (RES) | M2 |
| `outline Module` | §4.11 | `ModuleInterface` | M2 |
| `can-fail Name` | Error set and, per member, the callee it comes from | `BodyFacts` errors (ANL) | M3 |
| `loans-at F:L:C` | Live loans: place, kind, creator span, extent | `BodyFacts` loans (BCK), recomputed for that function if evicted | M3 |
| `callers Name`, `callees Name` | Call graph within the package or across it (`--package`) | `BodyHir` resolved calls, via reverse edges | M3 |
| `allocates Name`, `blocks Name`, `unsafe Name` | Whether it takes `in alloc`, reaches a Std blocking operation, or reaches `unsafe`, with one witness path | Call graph plus Std's declared blocking and `unsafe` items; a tool answer, never a language fact (10 §10.4) | M4 |
| `effects Name` | The three answers above in one object (the spelling 10 §10.4 uses) | As above | M4 |
| `expand Item` | Generated declarations, origin spans, chosen `const if` arms | `Eval`, generator outputs (INT) | M4 (basic derive, D-57) |
| `instances [Name]` | Instances per generic and their emitted size (15's monomorphization report) | `Instance`, `PartitionObject` | M4 |
| `impact File` | Modules and tests whose results can change after an edit of that file | Driver reverse cone over `api` hashes ([01](01-driver-query-cache.md) §7.3) | M3 |

### 4.9 LSP (3.17)

`zaken lsp` speaks LSP 3.17 over stdio and shares the engine
([01](01-driver-query-cache.md) §4.7).

| Feature | LSP methods | Source | Latency target | Milestone |
| --- | --- | --- | --- | --- |
| Lifecycle, `positionEncoding` negotiation (utf-8 preferred) | `initialize`, `shutdown` | — | — | M6 |
| Incremental sync | `didOpen`, `didChange` (incremental), `didSave`, `didClose` | Editor buffers override disk inputs | — | M6 |
| Pull diagnostics | `textDocument/diagnostic`, `workspace/diagnostic` | `ModuleDiagnostics`; `data` = the v1 object | T11: ≤ 100 ms p95 after a keystroke | M6 |
| Quick fixes | `textDocument/codeAction` (`quickfix`, `isPreferred` for the AF-C3 fix) | `fix` | ≤ 50 ms | M6 |
| Hover | `textDocument/hover` | `type-at`, `signature`, docs | T12: ≤ 30 ms | M6 |
| Inlay hints | `textDocument/inlayHint` | Inferred `let` types; defaulted view dependencies (`from(self)`) on signatures and calls | ≤ 50 ms | M6 |
| Completion | `textDocument/completion`, `completionItem/resolve` | Scope names, members from signatures, Std index | T12: ≤ 50 ms | M6 |
| Navigation | `definition`, `typeDefinition`, `references`, `implementation` (conformances) | Resolution, reverse edges | T12: ≤ 20 ms (definition) | M6 |
| Rename | `prepareRename`, `rename` | References; refuses across dependency boundaries | ≤ 200 ms | M6 |
| Symbols | `documentSymbol`, `workspace/symbol` | Syntax tree, module index | ≤ 50 ms | M6 |
| Signature help | `textDocument/signatureHelp` | `Signature` | ≤ 30 ms | M6 |
| Call hierarchy | `prepareCallHierarchy`, `incomingCalls`, `outgoingCalls` | `callers`, `callees` | ≤ 100 ms | M6 |
| Formatting | `textDocument/formatting` (whole document only; no options are read) | `zaken_syntax::format` | ≤ 50 ms per 10K lines | M6 |
| Structure | `foldingRange`, `selectionRange`, `semanticTokens/full` and `/delta` | Syntax tree | ≤ 30 ms | M6 |
| Cold open | — | Store warm start | T13: ≤ 1.5 s at 100K lines | M6 |

Pull diagnostics are primary; `textDocument/publishDiagnostics` is sent only
to clients that lack pull support. Not provided: code lens, document links,
on-type formatting and range formatting (the last two would allow
non-canonical partial forms).

### 4.10 MCP tools

`zaken mcp` serves the Model Context Protocol over stdio. Every tool returns
structured content in the v1 shapes; none returns rendered prose only.

| Tool | Input | Output |
| --- | --- | --- |
| `check` | `{paths?: string[]}` | Diagnostics (v1 objects) and the summary |
| `fix` | `{paths?: string[], codes?: string[]}` | Edits applied, remaining diagnostics |
| `explain` | `{code}` | §4.7 JSON |
| `query` | `{op, args}` for every §4.8 operation | `zaken.query.v1` |
| `outline` | `{module}` | §4.11 |
| `test` | `{filter?, seed?}` | `zaken.test.v1` events |
| `build` | `{release?: bool}` | Diagnostics, executable path, timings |
| `doc` | `{query}` | Matching Std and package items from the real index (AF-D5: never invented) |
| `api_diff` | `{old, new}` | §4.13 report |
| `format` | `{paths?}` | Changed files |

### 4.11 Outline

`zaken outline <module>` prints the exported interface as Zaken source with
bodies elided: imports used by exported signatures, exported types with
exported fields, method and function signatures with their `fails`,
`from`/`like` and `requires` clauses, conformances, constants with values,
and one-line doc summaries. Private items are omitted.

```zaken
// outline: acme/server/http (from .zki api section)
export struct Request {
    export method: Method
    export func Header(self, name: str): ?str
}
export func Parse(bytes: []byte, in alloc): Request fails ParseError
extend Request: Debug
```

`--json` returns `{"module", "items": [{"kind", "name", "signature", "doc"}]}`.
AF-T7: the output is ≤ 1/10 of the module's source tokens, measured on Std.

### 4.12 Test events `zaken.test.v1`

- **Test identity.** `<module path>::<test name>` for `test "…"` blocks (the
  name string is part of the identity; two tests with one name in a module are
  a RES error), and `<module path>::bench:<Func>` for `@bench` functions. IDs
  are stable under file moves within a module and under reordering.
- **Order.** Tests run in parallel; events are emitted in ascending ID order
  (results are buffered). `--live` streams in completion order and adds a
  `seq` field.
- **Events**, one JSON object per line:

| `event` | Fields |
| --- | --- |
| `plan` | `count`, `seed` (the run's property-test seed), `filter` |
| `result` | `id`, `outcome` (`pass` \| `fail` \| `skip`), `durationMs`, `seed` (when property-based), `failure` (`message`, `primary` span, `diagnostic` when compile-time, `trace` error-return trace, `expected`/`found` for `expect.Eq`) |
| `snapshot` | `id`, `file`, `status` (`match` \| `mismatch` \| `updated`), `diff` |
| `bench` | `id`, `iterations`, `nsPerIter`, `bytesPerIter` |
| `output` | `id`, `stream`, `text` (captured; included only for failing tests unless `--show-output`) |
| `summary` | `passed`, `failed`, `skipped`, `durationMs`, `exitCode`, `rerun` (the exact command with `--seed`) |

Rerunning with the printed seed reproduces the failure (AF-T4).

### 4.13 `zaken api diff`

`zaken api diff <old> <new>` takes two revisions (a VCS revision, a directory
or a set of `.zki` files) and compares the `api` sections item by item.

| Change | Class |
| --- | --- |
| Exported item added | compatible |
| Exported item removed or renamed | breaking |
| Parameter added, removed, retyped, or its mode changed | breaking |
| Result type changed | breaking |
| Error set: member added | breaking (callers' `catch` stops being exhaustive) |
| Error set: member removed | breaking (callers' arms naming it become ZK0417) |
| `from` set widened | breaking (callers' views live longer) |
| `from` set narrowed | compatible |
| Enum case added | breaking (exhaustive `match`) |
| Exported field added | compatible unless the struct has no private field (literals break) |
| Type became `local`, gained needs-drop or must-finish, or changed kind | breaking |
| Type lost `local` | compatible |
| Conformance added | compatible; removed: breaking |
| Interface method added without a default | breaking; with a default: compatible |
| `layout` only (private field) | compatible; reported as "re-emit only" |
| Constant value changed | breaking when used in types (`comptime` read); otherwise reported as behavioural |

Every breaking finding carries a **witness**: a small program generated from a
per-class template that compiles against `old` and fails against `new`. The
witness is compiled on both sides before it is reported; a finding whose
witness does not behave so is reported as `unconfirmed`. Output:
`zaken.apidiff.v1` with `findings: [{item, class, change, witness}]`.
Exit code 1 when any breaking finding exists.

### 4.14 Transports

| Transport | Carries |
| --- | --- |
| CLI human | `render_human` (below) |
| CLI JSON | §4.3 JSON Lines |
| LSP | `Diagnostic{range, severity: 1, code, source: "zaken", message, relatedInformation: secondary, data: v1 object}` |
| MCP | The v1 object as structured content |
| SARIF 2.1.0 | `result{ruleId: code, level: "error", message, locations: [primary], relatedLocations: secondary, fixes: [fix], properties: {zaken: v1 object}}` |

Human rendering, derived from the object (05 §5.9 form):

```
error[ZK0416]: failure of `fs.ReadText` is not handled
  --> src/config.zk:7:16
   |
 7 |     let text = fs.ReadText(path)
   |                ^^^^^^^^^^^^^^^^^ can fail with `io.IoError`
   |
   = note: `LoadConfig` declares `fails ConfigError | io.IoError`
   = fix (machine-applicable): propagate:  let text = try fs.ReadText(path)
   = alternatives: handle with `catch`, keep as data with `attempt`
```

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-DIAG-1 | Every emitted diagnostic validates against `zaken.diagnostic.v1` | Schema validation over the compile-fail corpus (AF-C2) |
| INV-DIAG-2 | Exactly one primary span; every secondary span has a non-empty label | Same; also enforced by `DiagBuilder` types |
| INV-DIAG-3 | Byte-identical payloads across CLI JSON, LSP `data` and MCP for the same diagnostic | Golden tests (AF-C6) |
| INV-DIAG-4 | Codes are stable: no `codes.toml` entry is removed, renumbered or reused; retired codes keep their explain entry | Repository check against the previous release's index (AF-C1) |
| INV-DIAG-5 | Budget: allocated, non-retired user-facing codes ≤ 250 in total and within each block's budget | Repository check (INV-X-9) |
| INV-DIAG-6 | Every active code has an explain entry ≤ 300 tokens whose two examples compile as declared | Explain test (AF-C5) |
| INV-DIAG-7 | Every `fix` is proven: applying it removes the diagnostic, adds none, and is idempotent | §7.3 harness (AF-C3), target 100% |
| INV-DIAG-8 | Diagnostic products contain no absolute position | E1 test: products byte-identical after inserting a line above the item |
| INV-DIAG-9 | Rendering is deterministic: same objects and sources give the same bytes | Double-run test |
| INV-DIAG-10 | The compiler has no warning level: `Severity` has one variant in `zaken_diag`, and no code path emits lint codes from `check` or `build` | Architecture test (AF-C7) |
| INV-DIAG-11 | Every diagnostic whose primary span lies in generated code has a non-empty `origin` ending at a `@derive` or splice site | Corpus of generator errors (AF-L5: 100%) |
| INV-DIAG-12 | Query operations, LSP and MCP call only engine queries; no server module re-derives a semantic fact | Architecture test: servers may not name analysis internals, only query kinds and AST views |
| INV-DIAG-13 | Messages come from `codes.toml` templates; the facts a template uses are declared for the code | Generator check at build time |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-DIAG-1 | Type and ownership diagnostics carry `expected`/`found`; ownership diagnostics carry both conflicting operations with spans | Field presence ≥ 95% on the compile-fail corpus (AF-C4) |
| REQ-DIAG-2 | Root cause first; cascades suppressed | Cascades ≤ 10% of diagnostics on a mutation corpus (AF-C8) |
| REQ-DIAG-3 | Unresolved names get suggestions from the real index only | Top-1 correct ≥ 70% on the plausible-nonexistent-call corpus (AF-D5); 0 suggested names that do not exist |
| REQ-DIAG-4 | Foreign idioms reach green through `zaken fix` alone | `foreign/` corpus 100% (AF-L7) |
| REQ-DIAG-5 | Old-form programs reach green through `zaken fix` alone for two editions | Edition corpus (AF-D2) |
| REQ-DIAG-6 | `zaken test`: schema-valid events, stable IDs, deterministic order, reproducible seeds | Schema validation; rerun test (AF-T4) |
| REQ-DIAG-7 | `api diff` detects ≥ 95% of a corpus of known breaking changes, with confirmed witnesses | Breaking-change corpus (AF-T5) |
| REQ-DIAG-8 | `outline` ≤ 1/10 of the module's source tokens | Measured on Std (AF-T7) |
| REQ-DIAG-9 | LSP and MCP conformance per tool and method in §4.9–§4.10 | Conformance tests (AF-T6) |
| REQ-DIAG-10 | Latency: T11 ≤ 100 ms p95, T12 ≤ 50/30/20 ms, T13 ≤ 1.5 s | Daemon benchmark at 100K lines |
| REQ-DIAG-11 | Rendering 10,000 diagnostics ≤ 50 ms (human) and ≤ 20 ms (JSON) | Micro-benchmark; derived from keeping output below 10% of T3 on a badly broken program |
| REQ-DIAG-12 | `zaken explain` answers in ≤ 10 ms with no project loaded | CLI benchmark |
| REQ-DIAG-13 | The fix harness covers every code with `fix = "proven"` on every corpus case of that code | Harness report |

## 7. Algorithms

### 7.1 Ordering and deduplication

`DiagSink::finish` sorts by (resolved file path, primary start, code, message)
after anchors are resolved at output time, and removes exact duplicates (same
code, primary span and message). Products store diagnostics in producer order
within one query, which is deterministic because queries are pure; the global
order is imposed at output.

### 7.2 Cascade suppression (AF-C8)

- **Poison keys.** A producer that reports a root error marks what it
  invalidated: an unresolved name poisons the binding, a type error poisons
  the expression's type (`Error` type), a syntax `Error` node poisons its
  subtree. `CauseKey` is a stable key of that entity.
- Producers check poison before emitting: a diagnostic whose subject involves
  a poisoned key is dropped and counted (`diagnostics_suppressed`).
- Cross-query: a body whose signature has an error is checked with the
  erroneous parts poisoned; a body with syntax `Error` nodes is checked outside
  those subtrees only.
- Measured by the mutation corpus: each mutation has one intended root; extra
  diagnostics count as cascades.

### 7.3 The AF-C3 fix harness

For every compile-fail corpus case and every mutation-corpus case whose
diagnostic has a `fix` or a `candidate` fix:
1. Check the program; record the diagnostic set D.
2. Apply the fix's edits to a copy.
3. Check again; record D'.
4. **Removes:** no diagnostic with the same code remains at the mapped
   primary span.
5. **Adds nothing:** D' ⊆ D minus the fixed diagnostic, after mapping spans
   through the edit. Any new code fails the case.
6. **Idempotent:** running `zaken fix` on the result changes no byte.
7. **Canonical:** `zaken fmt --check` on the edited lines passes.
8. Repeat 1–7 with the edited file parsed incrementally (daemon path) and
   compare.

A code is `proven` only when all its cases pass; one failure demotes it to
`candidate` in the same change that found it. Cost: one extra `check` per
case, using the cache, so a corpus of 2,000 fix cases adds about the time of
re-checking 2,000 single functions.

### 7.4 Suggestions (AF-D5)

The producer passes the candidate set it can see (names in scope, members of
the receiver's type, Std index entries reachable by import). `suggest` ranks
by Damerau–Levenshtein distance ≤ max(2, len/3), then by kind match, then by
module proximity, and returns at most 3. Known foreign spellings
(`.Count()` → `Len`, `null` → `none`) are a fixed table that outranks
distance. A suggestion is a `fix` only when there is exactly one candidate at
distance ≤ 2 and the code is `proven`; otherwise candidates go to
`facts.candidates` and `alternatives`.

### 7.5 `api diff` witnesses

Per change class a template generates the minimal user of the item that the
change breaks: a call with the old argument list, an exhaustive `match` over
the old cases, a `catch` arm naming the removed member, a view kept alive
across a call for a widened `from` set, a `spawn` crossing for a `local`
flip. The witness package depends on the `old` interface, is checked against
both interfaces with the normal compiler, and is reported only when it is
clean against `old` and fails against `new`.

### 7.6 LSP scheduling

Requests map to engine demands at `Critical` priority; a new `didChange`
cancels outstanding diagnostic computations (ZK0905 internally, never shown).
Pull diagnostics for the open documents are computed first, then the
workspace. Hover and completion read cached signatures and the last checked
HIR of the enclosing function; if the function is dirty they re-check only
that function (one `BodyHir`), which keeps T12.

Rejected alternatives: separate analysis code for the editor (the
rust-analyzer/rustc split, which creates two producers of every fact);
push-only diagnostics (no cancellation of stale results).

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-DIAG-1 | A machine-applicable fix changes meaning or introduces errors | wrong code | §7.3 harness | Demote to `candidate`; regression case |
| FAIL-DIAG-2 | Absolute positions leak into a product, so E1 re-checks or diagnostics point at stale lines | performance cliff / wrong output | INV-DIAG-8 | Convert to `DiagSpan::Item` |
| FAIL-DIAG-3 | Cascades flood the output and agents chase secondary errors | false rejection (noise) | AF-C8 measure | Add poison keys at the root producer |
| FAIL-DIAG-4 | Payloads differ between transports | wrong output | INV-DIAG-3 goldens | One writer function for all transports |
| FAIL-DIAG-5 | A suggestion names something that does not exist | wrong output | AF-D5 corpus: 0 invented | Suggestions only from producer-supplied candidates |
| FAIL-DIAG-6 | The code budget is exhausted | process | INV-DIAG-5 | Merge codes by subject with distinguishing facts before allocating; a budget increase needs a 02 §2.4 amendment |
| FAIL-DIAG-7 | A query, hover or LSP answer computed differently from the compiler | wrong output | INV-DIAG-12 architecture test | Route through the engine query |
| FAIL-DIAG-8 | LSP latency misses T11/T12 at scale | performance cliff | Daemon benchmark | Narrow the demanded queries; never cache a second copy of analysis results |
| FAIL-DIAG-9 | Test event order varies between runs | wrong output (flaky tooling) | Determinism test | Buffer and emit in ID order |
| FAIL-DIAG-10 | An `api diff` witness misclassifies | false rejection / missed break | Witness double-compile | Report as `unconfirmed`; fix the template |

## 9. Deliverables

| ID | Deliverable | Acceptance |
| --- | --- | --- |
| DEL-DIAG-M0-1 | `zaken_diag` model, `codes.toml` with blocks and budgets, JSON writer, human renderer skeleton, schema file | Schema self-test; budget check in the repository check command (00 §9 M0) |
| DEL-DIAG-M0-2 | Exit codes and `zaken explain` with the explain test runner | Exit-code tests; explain entries for ZK0900–ZK0907 |
| DEL-DIAG-M1-1 | Diagnostic shape for the Phase 1 prototypes (borrow and error toy IR) using v1 | Prototype diagnostics validate against v1 |
| DEL-DIAG-M2-1 | Sink, ordering, cascade suppression; `DiagSpan::Item` resolution | INV-DIAG-1/2/8/9; AF-C1–C3 harness green (16 Phase 2a exit) |
| DEL-DIAG-M2-2 | Fix harness §7.3; explain entries for every code allocated so far | INV-DIAG-6, -7 |
| DEL-DIAG-M2-3 | `query type-at`, `signature`, `outline`; test events on the interpreter | Schema validation; AF-T4 |
| DEL-DIAG-M3-1 | `can-fail`, `loans-at`, `callers`, `callees`, `impact`; ownership facts | AF-C4 ≥ 95%; AF-C8 ≤ 10% |
| DEL-DIAG-M4-1 | `allocates`, `blocks`, `unsafe`, `effects`, `instances`; native test runner with snapshots and benches; suggestions | AF-D5 ≥ 70%; snapshot tests |
| DEL-DIAG-M4-2 | `origin` traces for derived code; `expand` (minimal `quote` and basic derive arrive at M4, D-57) | INV-DIAG-11 on the derive corpus |
| DEL-DIAG-M5-1 | `origin` traces for module splices and the build program | INV-DIAG-11 (AF-L5 100%) on all generator corpora |
| DEL-DIAG-M6-1 | LSP 3.17 features of §4.9; MCP tools of §4.10; SARIF; `api diff` with witnesses | AF-T5, AF-T6; T11–T13 |
| DEL-DIAG-M7-1 | Code space audit and freeze for 1.0; edition migration diagnostics | INV-DIAG-4/5; AF-D2 corpus |

## 10. Tests

- **Corpus families:** `diag-schema/` (every compile-fail case validated
  against v1), `fix/` (AF-C3 cases), `foreign/` (AF-L7), `explain/` (the
  examples), `suggest/` (AF-D5), `apidiff/` (known breaking and compatible
  changes), `generated-errors/` (AF-L5), `editions/` (AF-D2).
- **Mutation corpus** for AF-C8 and the fix harness: token deletions,
  swapped arguments, missing `try`, wrong mode markers, renamed members.
- **Golden transport tests** (INV-DIAG-3) and LSP/MCP conformance suites.
- **Benchmarks:** E1 (no diagnostic product changes); T11–T13 in the daemon
  benchmark; REQ-DIAG-11 rendering.
- **Lattice axes:** the BCK and ANL lattices assert codes and required facts
  per cell (each generated rejection must name its code and both operations).

## 11. Review checklist

1. New code: in the right block, within budget, `codes.toml` entry with
   template and fact keys, explain entry with compiled examples, corpus case.
2. Fix: proven by the harness, or `candidate`; edits inside the root package
   only.
3. Spans: body-level diagnostics use `DiagSpan::Item`; no position in
   messages or facts other than `FactValue::Span`.
4. Exactly one primary; labelled secondaries; `expected`/`found` present for
   type errors; both operations for ownership errors.
5. Cascade: does the producer poison what it invalidated?
6. Servers: does the change compute anything instead of demanding a query?
7. Schema: fields only added; key order unchanged.

## 12. Open items

1. **13 §13.3's example has no `origin` field**, but AF-L5 requires origin
   traces. Default: v1 includes optional `origin` and `notes` (§4.3), and 13
   §13.3 should say the example shows the required fields only.
2. **`zaken query effects` (10 §10.4) versus `allocates`/`blocks`/`unsafe`
   (13 §13.4).** Default: both exist; `effects` returns the three answers in
   one object. 13 §13.4 should list `effects` and `instances` (15).
3. **Lint codes.** AF-C7 puts advice in `zaken lint` but no chapter gives
   lint findings a code space. Default: `ZL0001–ZL0999` under
   `zaken.lint.v1`, outside the 250 budget.
4. **Column units.** 13 §13.3 does not say what `col` counts. Default: UTF-8
   bytes, 1-based, exclusive ends (§4.2).
5. **Code conflicts between subsystem documents** (needs the BCK and ANL
   owners to agree; DIAG owns the allocation):
   (a) **ZK0150 is allocated twice**: 06-borrowck R23 uses it for "a source is
   dropped while a user `Drop` of a view still needs it"; 07-analyses uses
   ZK0150–ZK0153 for moves and initialization. Default: 07 keeps
   ZK0150–ZK0153 (the moves sub-block); 06's drop-check code becomes ZK0129,
   the last code of the loan-conflict sub-block (a drop is a use of loans).
   (b) **ZK0141 and ZK0142** are listed by 06 as BCK diagnostics (and 00 §5,
   as amended, makes scope regions a borrow-checker rule) but by 07 as
   reported by `analysis::tasks`. Default: BCK reports them; 07's `tasks`
   row should list only ZK0143.
