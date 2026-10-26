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
    pub fix: Option<Fix>,                    // at most one, machine-applicable and proven-green (AF-C3, D-258)
    pub alternatives: Vec<Text>,             // choices left to the reader
    pub notes: Vec<Text>,                    // "= note:" lines; derived from facts where possible
    pub origin: Vec<OriginFrame>,            // generated code, in order: quote node, hole, generator call path, site (D-180)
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
| ZK0001–ZK0099 | SYN ([02](02-syntax.md) §4.9) | Lexing, parsing, syntax validation, foreign idioms | 50 | 47 active: ZK0001–ZK0028, ZK0030–ZK0033 and ZK0040–ZK0054 as 02 §4.9 allocates them (ZK0029 retired, D-250; ZK0032 misplaced dimension group, ZK0033 fields mixed with elements); ZK0050 includes the removed prefix arrays (D-251) |
| ZK0100–ZK0199 | BCK ([06-borrowck](06-borrowck.md)) and ANL ([07-analyses](07-analyses.md)) | Ownership. Sub-blocks: 0110–0119 view kinds and boundaries (BCK); 0120–0129 loan conflicts (BCK); 0130–0139 lambdas and captures (BCK); 0140–0149 scopes and task crossing (BCK 0140–0142, ANL 0143); 0150–0159 moves, initialization and drops (ANL); 0170–0179 arena and allocator rules (owner TYP, rules in [16-memory-control](16-memory-control.md)); 0180–0189 arena reset (BCK); 0160–0169 and 0190–0199 reserved | 45 | 35 active: ZK0110–ZK0117 (ZK0116 conformance mismatch, checked by SIG, D-90; ZK0117 a `const` whose type is not `Shareable`, D-113), ZK0120–ZK0122 (ZK0123 retired, D-86), ZK0125–ZK0129 (ZK0129 drop-check, D-69), ZK0130–ZK0133 (ZK0132 `local` function type coerced to non-`local`; ZK0133 a `take` lambda that would box without a static- or counted-class `in`, D-222), ZK0140–ZK0143, ZK0150–ZK0153, ZK0170 arena element with drop glue, ZK0171 `@noalloc` violation, ZK0172 `@no_panic` violation, ZK0173 no `in` allocator in scope, ZK0174 omitted allocator argument where `mem.Heap` does not exist, ZK0177 allocator argument mismatch or non-stored allocator type (D-215, D-105), ZK0180 |
| ZK0200–ZK0299 | RES ([03-resolve-interfaces](03-resolve-interfaces.md) §11.1) | Names, imports, modules, visibility, naming convention, bracket groups, coherence, `.zki` | 30 | 27 active: ZK0201–ZK0213 (ZK0211 bracket-group errors, D-103; ZK0212 default type arguments, D-105), ZK0220–ZK0223, ZK0230–ZK0231, ZK0240 `null`/`nil` and ZK0241 foreign member names (AF-L7), ZK0250–ZK0252, ZK0262–ZK0264 (ZK0264 two error-set members sharing a tag, D-207) |
| ZK0300–ZK0399 | TYP ([04-types-hir](04-types-hir.md) §11.1) | Types, inference, generics, interfaces, conversions, patterns, exhaustiveness | 40 | 5 active: ZK0300 unsatisfied bound, ZK0330 ambiguity with two or more candidates (a member call, or an unqualified `.Case` over an error set, D-255), ZK0340 growing instantiation cycle (D-156), ZK0341 expression over constant parameters in a type, ZK0342 invalid constant parameter type or negative length. ZK0350–ZK0352 are not allocated (04 §11.1) |
| ZK0400–ZK0449 | ANL ([07-analyses](07-analyses.md)) | Failure: `try`, `catch`, `attempt`, `fail`, discards, must-finish | 15 | 8 active: ZK0416–ZK0421 (05 §5.9; ZK0419 cancel-carrying wildcard or drop, D-138), ZK0420 and ZK0423 (07); ZK0422 is allocated in this block and emitted by TYP (04 §7.4, D-87) |
| ZK0450–ZK0599 | reserved | Future language features | 0 | — |
| ZK0600–ZK0699 | INT ([08-interp-meta](08-interp-meta.md)) and TYP | Compile-time evaluation, budgets, reflection, generators, constructed declarations, collectors, `quote`/splice, `$"…"` holes and specs, taint | 25 | 23 active (D-170–D-183): ZK0610 format hole or spec; ZK0620 operation refused at compile time; ZK0621 compile-time evaluation reached undefined behaviour in `unsafe` code (oracle verification, D-174; replaces the never-shipped "unsafe in an untrusted package"); ZK0622 constant whose type needs drop; ZK0623 input outside a declared root; ZK0624 evaluation over budget; ZK0625 package over budget; ZK0626 evaluation failed or panicked; ZK0627 compile-time-only type or function at run time; ZK0630 upstream rule; ZK0631 evaluation cycle; ZK0632 shape query on an opaque generic parameter; ZK0640 tainted value in an exported position; ZK0650 derive output does not match its head; ZK0651 generated name clash; ZK0652 invalid generated identifier; ZK0653 hole does not fit; ZK0654 derive bound cannot be discharged; ZK0655 constructed declaration's value is not a member list of its kind; ZK0656 quote references a non-exported declaration; ZK0657 operation needs a bound the hole does not carry; ZK0660 collection cycle; ZK0661 invalid registrant |
| ZK0700–ZK0749 | FFI ([15-ffi-unsafe](15-ffi-unsafe.md) §11; amendment A12) | `unsafe`, `extern`, header import, `bind.toml`, `@repr` | 8 | 8 active (INV-FFI-21: no new codes): ZK0700 `unsafe func` without a `/// Requires:` section; ZK0701 an unsafe operation (U1–U7) outside `unsafe`; ZK0702 `@may_dangle` outside Std, or an `ffi.Movable` conformance outside Std and generated modules; ZK0703 an invalid `@repr` or a view of a packed field; ZK0704 a `bind.toml` fact error, rendered with `facts.missing` for a missing required key, an RM-3 or RM-4 condition, or a retained callback without `reentrant`, and for collisions; ZK0705 a header-import failure, or a use of a skipped declaration naming its root; ZK0706 a layout or ABI mismatch; ZK0707 a non-C-representable `extern` or export, or an exported handle type that is `local` or a view |
| ZK0750–ZK0799 | DRV ([01](01-driver-query-cache.md)) | Manifest, lock, versions, options, `[unsafe] allow`, target files, vendor | 20 | ZK0755 a yanked version in the lock under `--locked`; ZK0756 `zaken publish` of a package with a `path` dependency |
| ZK0800–ZK0849 | CG ([09-codegen](09-codegen.md)) | User-facing build and link errors (instantiation budget, missing `Main`, unsupported target, link failure with a named symbol) | 5 | 4: ZK0801 instantiation budget exceeded (2^20 instances, 2^16 type nodes, D-156); ZK0802 native library not found, or a duplicate symbol (A12); ZK0803 frame above 64 KiB and ZK0804 generic instance bloat are **lint-class** (D-257): `zaken lint`, `query frame-size` and `query instances --size` report them, `check` and `build` never do (AF-C7); Std's repository check runs `zaken lint --deny ZK0804` (D-203, REQ-CG-16) |
| ZK0850–ZK0899 | DIAG | Tool-level user errors: test runner (snapshot mismatch reporting, bad filter), `api diff` inputs, `fix` conflicts | 7 | — |
| ZK0900–ZK0999 | DRV/DIAG | Infrastructure and internal (**not** counted against the 250) | — | ZK0900 internal compiler error, ZK0901 input I/O error, ZK0902 cache discarded (log only), ZK0903 toolchain component missing (linker, C compiler), ZK0904 capacity exceeded, ZK0905 cancelled, ZK0906 daemon protocol mismatch, ZK0907 cache lock timeout |

The block budgets sum to 245, leaving 5 for a later amendment, within the 250
of 02 §2.4. Active codes today: 47 + 35 + 27 + 5 + 8 + 23 + 8 + 2 + 4 = **159**
of 245 (the DIAG block allocates none yet). The repository check counts
allocated, non-retired codes per block and in total (INV-X-9), and fails when
a code cited by a design document is not in this table. `zaken lint` findings use
the same JSON shape with codes `ZL0001`–`ZL0999` and `"severity": "lint"`
under the separate schema `zaken.lint.v1`; they never come from `check` or
`build` and do not count against the budget. A **lint-class** ZK code
(`severity = "lint"`, D-257: today ZK0803 and ZK0804) is a checker finding that
keeps its ZK number because a query also reports it; it is emitted only under
`zaken.lint.v1` and counts against its block.

`codes.toml` entry:

```toml
[ZK0120]
name     = "borrow-conflict-exclusive"   # stable kebab-case id
block    = "BCK"
status   = "active"                      # active | retired
since    = "2027"                        # edition
message  = "`{op}` needs exclusive access to `{place}`, but {holder} is still reading it"
facts    = ["place", "loanKind", "conflict", "loanCreatedBy", "loanLiveUntil"]
fix      = "none"                        # none | proven-green | candidate (candidate is never emitted as `fix`)
severity = "error"                      # error | lint (lint-class codes are emitted only by `zaken lint` and queries, D-257)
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
2. A code may emit `fix` only when `codes.toml` says `fix = "proven-green"`, which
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
```zaken
// corpus: reject ZK0120
func Wrong(change prices: Map[str, int]) {
    let price = prices.Get("apple")!
    prices.Insert("pear", 3)
    _ = price
}
```
right:
```zaken
// corpus: accept
func Right(change prices: Map[str, int]) {
    let price = prices.Get("apple")!
    _ = price
    prices.Insert("pear", 3)
}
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

Positions are `file:line:col` (§4.2 units). Each operation names the query it
demands; none computes anything itself. `--format human` prints a short text
rendering of the same object.

**Envelope and versioning (D-259).** Every answer is
`{"schema":"zaken.query.v1","op","args","result"}` where `result` has the
per-operation schema `zaken.query.<op>.v<n>` named in the table and published
as JSON Schema in `zaken_diag/schemas/` (golden-tested, §10). Rules:
- adding an optional field keeps `v<n>`; removing or retyping a field, or
  changing a field's meaning, makes `v<n+1>`;
- the server answers the newest version unless the request passes
  `"accept": {"<op>": n}`; it serves the two newest versions of each
  operation (AF-D2's two-edition rule);
- unknown fields must be ignored by clients; enums are open (an unknown
  variant is reported, not rejected).

**Stable identifiers.** A `SymbolId` is the text
`<package>@<version>/<module path>:<item path>` with `#<kind>` and, for an
overload-free member, `.<Member>`: `std@1.0/fs:ReadText#func`,
`acme/server@0.3.1/http:Request.Header#method`. It is derived from the
item's `StableId` (design/03 §4.1), never from a position, so it survives
edits, reformatting and moves within the module. A `Loc` is
`{"file","line","col","endLine","endCol"}`, rendered at answer time from an
`AnchoredRange`. Types are rendered as Zaken source (`u8[]`, `?view T`) plus
a `kind` (`scalar`, `owned`, `view`).

| Operation | Result schema | Computed by | Milestone |
| --- | --- | --- | --- |
| `type-at F:L:C` | `type-at.v1 {type, kind, mode, deps?: [Dep]}` | `BodyHir` (TYP) | M2 |
| `signature Name` | `signature.v1 {symbol, text, params: [Param], result?, fails: [Type], deps: {set, source: "declared"\|"defaulted"}, attrs}` | `Signature` (RES) | M2 |
| `outline Module` | §4.11 | `ModuleInterface` | M2 |
| `can-fail Name` | `can-fail.v1 {symbol, set: [{member, via: [SymbolId]}]}` | `BodyFacts` errors (ANL) | M3 |
| `loans-at F:L:C` | `loans-at.v1 {loans: [{place, kind, creator: Loc, liveUntil: Loc, createdBy}]}` | `BodyFacts` loans (BCK), recomputed if evicted | M3 |
| `callers Name`, `callees Name` | `calls.v1 {symbol, edges: [{symbol, at: Loc, dispatch}]}` (`--package` crosses packages) | `BodyHir` resolved calls, reverse edges | M3 |
| `allocates`, `blocks`, `unsafe Name` | `effect.v1 {symbol, answer, declared?, witness: [SymbolId]}` | Call graph plus Std's declared blocking and `unsafe` items, and the declared `@noalloc`/`@no_panic` facts (D-99) | M4 |
| `effects Name` | `effects.v1 {symbol, allocates, blocks, unsafe, witnesses}`; for compile-time evaluation sites, `unsafe` comes from the `unsafe_reached` class (D-88, D-180) | As above | M4 |
| `alloc-sites Name` | `alloc-sites.v1 {sites: [{at: Loc, allocator, class: "static"\|"counted"\|"borrowed", bytes?}]}` (MEM §7.7, D-216) | `BodyFacts` | M4 |
| `expand Item [--log] [--debug]` | `expand.v1 {item, generated: [{text, origin: [OriginFrame]}], constIfArms, readSet: [text], steps, unsafeReached}`; `--log` adds evaluation log lines, `--debug` runs under the DAP front end `zaken_driver::dap` (D-180) | `Eval`, generator outputs (INT) | M4 (basic derive, D-57); `--debug` M5 |
| `comptime [--cold]` | `comptime.v1 {evaluations: [{site: Loc, steps, cached}], packageSteps}` | `Eval` counters | M5 |
| `instances [Name] [--size]` | `instances.v1 {generic, instances: [{args, bytes?, partitions}]}`; `--size` adds the emitted size and the ZK0804 candidates | `Instance`, `PartitionObject` | M4 |
| `frame-size Name` | `frame-size.v1 {symbol, frameBytes, largestLocals: [{name, bytes}], worstChainFromSpawn?}` (D-203) | CG frame records | M4 |
| `impact File` | `impact.v1 {modules: [SymbolId], tests: [TestId]}` | Driver reverse cone over `api` hashes ([01](01-driver-query-cache.md) §7.3) | M3 |

Related commands with the same JSON discipline: `zaken audit` (every unsafe
block, `extern`, `@shareable`, D-81) and `zaken audit memory --level
heap-free|static-memory` (MEM §7.7, D-216); `zaken build --comptime-log
<pattern>` (D-180). `zaken lint` adds two notes: an untyped allocator slot
adapted at a call (IN-3) and a redundant `try` (D-211).

Three complete answers (golden files `query/golden/*.json`):

```json
{"schema": "zaken.query.v1", "op": "signature", "args": {"name": "std/text.Words"},
 "result": {"schema": "zaken.query.signature.v1",
  "symbol": "std@1.0/text:Words#func",
  "text": "export func Words(s: str): Words",
  "params": [{"name": "s", "mode": "look", "type": "str", "kind": "view"}],
  "result": {"type": "Words", "kind": "view"},
  "fails": [],
  "deps": {"set": ["s"], "source": "defaulted"},
  "attrs": []}}
```

```json
{"schema": "zaken.query.v1", "op": "loans-at", "args": {"at": "src/filter.zk:14:13"},
 "result": {"schema": "zaken.query.loans-at.v1",
  "loans": [{"place": "list", "kind": "shared",
             "creator": {"file": "src/filter.zk", "line": 12, "col": 14, "endLine": 12, "endCol": 18},
             "liveUntil": {"file": "src/filter.zk", "line": 16, "col": 1, "endLine": 16, "endCol": 2},
             "createdBy": "for-iterator"}]}}
```

```json
{"schema": "zaken.query.v1", "op": "effects", "args": {"name": "acme/server/http.Parse"},
 "result": {"schema": "zaken.query.effects.v1",
  "symbol": "acme/server@0.3.1/http:Parse#func",
  "allocates": {"answer": true, "declared": "in alloc", "witness": ["std@1.0/collections:List.Push#method"]},
  "blocks": {"answer": false, "witness": []},
  "unsafe": {"answer": false, "witness": []}}}
```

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
| `query` | `{op, args, accept?}` for every §4.8 operation | `zaken.query.v1` with the typed `result` of §4.8 |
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
// corpus: parse
// outline: acme/server/http (from .zki api section)
export struct Request {
    export method: Method
    export func Header(self, name: str): ?str
}
export func Parse(bytes: byte[], in alloc): Request fails ParseError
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

### 4.15 ZAB: the experiment protocol (R13-1, D-260)

ZAB ([13-agent-tooling](../13-agent-tooling.md) §13.6) is run as a
preregistered experiment. This section is sufficient to replicate it.

1. **Preregistration.** Before the first run of a protocol version, the task
   list (by hash), the metrics, the gates, the analysis below, the harness
   commit and the tokenizer (by hash; AF-L1 and AF-C5 count with it) are
   committed as `zab/protocol-vN.toml`. Any change after a run is a
   new version; results always name their version.
2. **Tasks.** Eight families (13 §13.6), 130 tasks. Family 8 (concurrency, 10
   tasks): fan-out with `WaitAll`, a channel pipeline, an accept loop with a
   scope handle, a timeout with `Within`, each reporting first-compile success
   (R-Y2). Every task has hidden tests and a reference solution in each
   language; the Rust and Go controls are written by the same authors to the
   same specification, and a pilot keeps their human solve times within ±25%
   of the Zaken task's (U).
3. **Holdout.** 30% of each family is never published while in use: not in
   documentation, examples, the corpus or any repository the agents can read.
   Held-out tasks are retired and published one edition later, and replaced.
   Results are reported for the public and the holdout split separately; a
   gap above 10 points is reported as a contamination signal.
4. **Tool parity.** Each language gets the same agent and model version, the
   same sampling settings and seeds, the same budget (60 tool calls, 15
   compile or test runs, 20 min wall time per task, U), the same tool shape
   (check, test, format, explain/doc lookup: `zaken check`/`cargo check`/`go
   vet`, and so on) and the same documentation budget (a reference of
   ≤ 35K tokens per language, AF-L1).
5. **Metrics.** pass@1 on hidden tests; compile rounds to green; **fix rounds**
   (applications of `zaken fix` or the control's equivalent), counted and
   published; tokens; wall time; invented identifiers (names absent from the
   real index, AF-D5); fix-application success; regressions in previously
   passing tests.
6. **Gates.** An **absolute floor**: Zaken pass@1 ≥ 0.6 on families 1–3 (U).
   A **relative ranking**: Zaken pass@1 ≥ 0.9× the Go control on families 1–3,
   and rounds-to-green ≤ the Rust control's on family 2. At most one invented
   identifier per ten tasks. A gate passes when its point estimate meets it;
   each estimate is published with a 95% bootstrap interval over tasks.
7. **Repetitions.** ≥ 5 runs per task and language; every run is published,
   including failed and aborted runs, with the transcript, tool calls,
   diagnostics and the harness log.
8. **Replication.** `zab run --protocol vN --lang zaken|rust|go` in the
   published container reproduces a run; the analysis script recomputes every
   reported number from the published logs.
9. **Use of the results.** ZAB steers documentation, diagnostics and Std
   naming. A language change it suggests still needs a decision row; ZAB
   re-checks D-Q3, D-Q8 and D-Q14 (13 §13.6).

Gate: M3 pilot (families 1, 2 and 8, public split only); M6 full protocol.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-DIAG-1 | Every emitted diagnostic validates against `zaken.diagnostic.v1` | Schema validation over the compile-fail corpus (AF-C2) |
| INV-DIAG-2 | Exactly one primary span; every secondary span has a non-empty label | Same; also enforced by `DiagBuilder` types |
| INV-DIAG-3 | Byte-identical payloads across CLI JSON, LSP `data` and MCP for the same diagnostic | Golden tests (AF-C6) |
| INV-DIAG-4 | Codes are stable: no `codes.toml` entry is removed, renumbered or reused; retired codes keep their explain entry | Repository check against the previous release's index (AF-C1) |
| INV-DIAG-5 | Budget: allocated, non-retired user-facing codes ≤ 250 in total and within each block's budget | Repository check (INV-X-9) |
| INV-DIAG-6 | Every active code has an explain entry ≤ 300 tokens whose two examples compile as declared | Explain test (AF-C5) |
| INV-DIAG-7 | Every `fix` is proven-green: applying it removes the diagnostic, adds none, is idempotent, and, for the classes of §7.3a, preserves meaning on its goldens | §7.3 harness (AF-C3), target 100% |
| INV-DIAG-8 | Diagnostic products contain no absolute position | E1 test: products byte-identical after inserting a line above the item |
| INV-DIAG-9 | Rendering is deterministic: same objects and sources give the same bytes | Double-run test |
| INV-DIAG-10 | The compiler has no warning level: `Severity` has one variant in `zaken_diag`, and no code path emits lint codes from `check` or `build` | Architecture test (AF-C7) |
| INV-DIAG-11 | Every diagnostic whose primary span lies in generated code has a non-empty `origin` ending at a `@derive`, splice, constructed-declaration or collector site (D-180) | Corpus of generator errors (AF-L5: 100%) |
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
| REQ-DIAG-13 | The fix harness covers every code with `fix = "proven-green"` on every corpus case of that code, and every §7.3a class on its goldens | Harness report |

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

A code is `proven-green` only when all its cases pass (the word means "green
on its corpus", not a proof of correctness); one failure demotes it to
`candidate` in the same change that found it. Cost: one extra `check` per
case, using the cache, so a corpus of 2,000 fix cases adds about the time of
re-checking 2,000 single functions.

### 7.3a Semantic-preservation goldens (R13-3)

Steps 4–7 show that a fix compiles, not that it keeps the program's meaning.
A fix class that can change behaviour while staying green is marked
`preserves = "golden"` in `codes.toml` and is proven-green only when, in
addition, each of its golden programs runs to the same observable result
(exit code, stdout, test events) before the fix (in the interpreter, for a
program that does not yet compile) and after it, under `zaken test --oracle`.
The classes are:

| Class | Why it can change meaning | Golden family |
| --- | --- | --- |
| `class` → `struct` (ZK0045) | Reference aliasing becomes value copying: a mutation through one name no longer shows through another | `fix-golden/class-struct/`: two names, one mutation, an observed read |
| `x := e` → `var x = e` (ZK0053) | Go's `:=` may reassign an existing `x`; the fix always declares, so it shadows instead (02 §4.7) | `fix-golden/colon-eq/`: an outer `x` read after the block |
| `x++` → `x += 1` (ZK0053) | In an expression position the foreign post-increment yields the old value | `fix-golden/incr/` (statement position only; expression position gets no fix) |
| Postfix `?` → `try` (ZK0047) | `?` on an optional in Rust returns `None`; `try` propagates an error set member | `fix-golden/question/`: the fix is offered only on fallible calls |
| `&&`/`\|\|` → `and`/`or` (ZK0042) | None (same short-circuit order, D-290); listed to keep it tested | `fix-golden/logic/` |
| Removed prefix arrays → postfix (ZK0050, D-251) | Group order: `[4][16]u8` must become `u8[4][16]`, not `u8[16][4]` | `fix-golden/arrays/`: index every element of a nested array |
| Signature-clause reordering (ZK0020) and `from(…)` insertion (ZK0114, ZK0125) | A wrong dependency set changes what a caller may keep | `fix-golden/deps/` |
| Removed-form migrations across editions (AF-D2) | A renamed Std API can differ in behaviour | one golden per migration |

A new fix whose code is not in this table must state in its `codes.toml`
entry why it cannot change meaning; the review checklist (§11) checks it.

### 7.4 Suggestions (AF-D5)

The producer passes the candidate set it can see (names in scope, members of
the receiver's type, Std index entries reachable by import). `suggest` ranks
by Damerau–Levenshtein distance ≤ max(2, len/3), then by kind match, then by
module proximity, and returns at most 3. Known foreign spellings
(`.Count()` → `Len`, `null` → `none`) are a fixed table that outranks
distance. A suggestion is a `fix` only when there is exactly one candidate at
distance ≤ 2 and the code is `proven-green`; otherwise candidates go to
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
2. Fix: proven-green by the harness, or `candidate`; edits inside the root package
   only. A fix that can change meaning is in §7.3a with goldens, or its
   `codes.toml` entry says why it cannot.
3. Spans: body-level diagnostics use `DiagSpan::Item`; no position in
   messages or facts other than `FactValue::Span`.
4. Exactly one primary; labelled secondaries; `expected`/`found` present for
   type errors; both operations for ownership errors.
5. Cascade: does the producer poison what it invalidated?
6. Servers: does the change compute anything instead of demanding a query?
7. Schema: fields only added; key order unchanged; a removed or retyped
   query field bumps that operation's version (§4.8).

## 12. Open items

1. **Closed (D-68).** v1 includes the optional `origin` field for
   generated-code traces, and `notes` (§4.3); 13 §13.3's example shows the
   required fields only.
2. **Closed (D-88).** `effects` returns the three answers in one object, and
   `allocates`, `blocks` and `unsafe` remain single queries; 13 §13.4 lists
   `effects`, `instances`, `frame-size` and `alloc-sites`.
3. **Closed (D-68).** Lint findings use `ZL0001–ZL0999` under
   `zaken.lint.v1`, outside the 250 budget.
4. **Closed (D-68).** `col` counts UTF-8 bytes, 1-based, with exclusive ends
   (§4.2).
5. **Closed (D-69).** Code ownership between subsystem documents: 07 keeps
   ZK0150–ZK0153 (moves and drops); 06's drop-check is ZK0129, the last code of
   the loan-conflict sub-block; ZK0140–ZK0142 are BCK's, and 07's `tasks`
   reports only ZK0143. 06 and 07 now say so.
6. **Closed (D-257).** AF-C7 holds against D-203's word "warning": ZK0803 and
   ZK0804 are lint-class codes (`severity = "lint"`), emitted only under
   `zaken.lint.v1` by `zaken lint` and the queries; Std's check denies
   ZK0804.
