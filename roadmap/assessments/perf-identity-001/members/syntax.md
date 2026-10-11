# PERF-IDENTITY-001 member SYNTAX: completion matrix

Member SYNTAX of the Sprint 4 integration wave of
[PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md): T4.2 (file-relative parse
products and parse keys) and T4.3 (ID1 closure and defer names), on branch
`slice/perf-identity-001-syntax`, base `68061041`. Rulings: plan §10.1 and §10.5 and the
coordinator journal (R7, R8, R10, R11, R12, R13). Timings are indicative (shared machine,
nine writers); mirWork deltas are exact.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, before GO)

### T4.2: what happens today (base `68061041`)

- `Parser.parseMember` (`Syntax.fs`) lexes a member, adds `member.Base` to every lexeme and
  lexical diagnostic range, then parses: the product is born in package space, so it depends
  on the member's base (and its member-order file id).
- The only parse cache is `CompilerSession.Parse()`: per-member queries keyed
  `ParseFile:{RelativePath}:{Base}:{hash}` in the request's `QueryExecutor` (session routes
  only: check, explain, editor). An insertion in file 1 changes the base, and so the key, of
  every later file. Its fingerprints are `Parser.dump` (declaration names plus a diagnostic
  count), which is not an exact product fingerprint.
- The build routes do not cache at all and parse the root package several times per request:
  `FfiBindgen.deriveAuthorityFacts` (memoized by package content in `AuthorityFactCache`),
  `PackageCompilation` `import-parse` (root tree for import selection, and lazily each direct
  dependency on SEM212), `SourceFreeCompilation.selectPublished`, `sf-parse`
  (`SourceFreeCompilation` ~383) and `leaf-parse-bind` for libraries.
  `NumericPolicyService` parses single Std files (base zero, no package space).
- The parser is translation-equivariant: every syntax range is a token range or a sum or
  difference of token ranges (no re-lexing, no `SyntheticOrigin` use, no absolute constant
  ranges in `parseCore`); file ids appear only in `SyntaxTree.FileId` and `ModuleSyntax.FileId`.

### T4.2: design

- **Owner, `Syntax.fs` (`Parser`, next to today's `rebase`):**
  - `Parser.parseFile cancellation source`: the file-relative product (lex and parse at
    offset 0), exactly today's `parseWithCancellation`.
  - `Parser.rebase (member: SourceMember) tree`: the one function that maps a file-relative
    product into package space: every `TextRange` + `member.Base`, `FileId` and every
    `ModuleSyntax.FileId` := the member's file id, `ModuleSyntax.File` := its relative path.
    Base 0 skips the range walk (one-member packages pay nothing). Written as one exhaustive
    `let rec` group (every record built in full, never `{ x with }`, no wildcard arms), so a
    new syntax field or form fails to compile until it is rebased.
  - `parseMember` = `rebase member (parseFile member.Source)` (the lex-at-base route is
    deleted); `mergeMembers` unchanged; `parsePackageWith (product: SourceMember -> SyntaxTree)
    sources` is the one composition, `parsePackageWithCancellation` is it with `parseFile`.
  - `Parser.identity`: the parser identity of the key, the `ModuleVersionId`s of the
    assemblies that compute a parse product (`Buk.SourceSyntax`, `Buk.Base`). Chosen over a
    version constant because it changes whenever parser code can change (deterministic builds,
    HS3) and needs no manual bump; products are host memory only (R12), so it never has to
    survive a process.
- **The one parse route, inside `CompilerSession.Parse()` (R25: DRIVER moves it verbatim to a
  top-level `parsePackage` that every route calls):**
  - Per member a query `ParseFile:{relative path}:{content hash}:{Parser.identity}` whose
    product is file-relative (`Parser.parseFile`), rebased on retrieval (`Parser.rebase`); the
    merged tree is `ParsePackage:{sources identity}:{primary}:{Parser.identity}`, read from
    `snapshot.Sources` (not through the constant-key `Manifest:package` query), so one executor
    shared by two snapshots stays exact. Counter `files-parsed` (R10) counts `ParseFile`
    computes, not retrievals. Fingerprints are key hashes (exact: the product is a pure function
    of the key); the `Parser.dump` fingerprints are deleted (B2).
  - Cross-request reuse is whatever executor the driver retains (FRONT2/T4.9) unless QUESTION 1
    rules a process-wide content-keyed table (`SingleFlightLru`, precedent `AuthorityFactCache`);
    parse products carry no trust, authority, grant, target or request input either way.
  - Within one request the build routes' repeated root parses (`deriveAuthorityFacts`,
    `import-parse`, `selectPublished`, `sf-parse`) become one once DRIVER routes them through
    `parsePackage`.
- **Tests (new `SourceParseTests.fs`, Slice=syntax):** (1) insertion before the first
  declaration of file 1 of a three-member package: `files-parsed` = 1 for the edited state, the
  retained-route tree equals a clean parse of the final state (structural equality, which fixes
  every downstream product), and so do its diagnostics; (2) rebase oracle over every corpus and
  `lib/` file: a reflection walk collects every `TextRange` of `parseFile` and of
  `rebase member` (base > 0) and checks each is shifted by exactly the base, file ids and
  module paths replaced, nothing else changed; (3) a member moved by adding a file before it
  (new file id) is retrieved and rebased; (4) a golden captured at the parent
  (`tests/fixtures/perf-parity/t4-2.json`): SHA-256 of a canonical dump of every multi-member
  package tree (bsum, the corpus multi-file packages, Std packages) through the lex-at-base
  route, re-checked through the new route (identical package-space trees).
- **Pricing plan (indicative, `BUK_HOST=0` and in-process):** parse spans per request on bsum
  and the 50k program at parent and head (expected: several root parses per request become
  one); `parseFile` versus `rebase` cost per file on the 50k members (retrieval must be well
  under a parse); mirWork by `numeric-policy -Strict` at parent and head (must be unchanged).
- **Risks:** memory of the process table (bounded by entry count; T4.9 owns the host plateau
  and ceiling); a missed range in `rebase` (guarded by the exhaustive construction and the
  reflection oracle and the parent golden).
- **R25 note:** DRIVER moves `Parse()` verbatim into a top-level `parsePackage`; this change
  stays inside `Parse()` and `Syntax.fs` (QUESTION 1 decides whether the file-product table is
  request-scoped or process-wide).

### T4.3 (ID1; R55, R58, R59) and routed leaks (R43, R60): what happens today

- Thunks: `ClosureBinding.thunk` names closures `closure_at_{closureRange.Start}`, `deferThunk`
  names defers `defer_at_{range.Start}` (package-space offsets). Both are built inside the
  enclosing declaration's one `BodyState` (`BodyBinding.prepareDefinition`); the `header` is
  always the top-level declaration's and nothing records a parent thunk. Function IDs are
  allocated after the closure body is bound (post-order) and several sites bind out of source
  order (match arms, `Spawn` receiver first, `OwnedArray.Create` storage first), so creation
  order cannot give ordinals (R59).
- Keys: `ProjectionSourceIndex.functionPath` gives `<pkg>/<module>/function/closure_at_N`
  (thunks never carry an owner), independent of the enclosing declaration's key; library code
  symbols are `codeSymbol(key)` (A20), so concrete thunk symbols move with the key; the
  consumer recovers a thunk's Name from the key's last segment.
- C3/R43a: closure environment types are named `Closure{TypeId}` and keyed
  `<prefix>/type/Closure<TypeId>` with `.../field/capture{i}`; the name reaches type display
  (D6) and the async ABI digest (A21). C4: generative domains are keyed `.../generative/{index}`
  by `List.indexed` in `FunctionApplications` order. C5: generic capsules write package-space
  `Start/Length` of unsafe evidence and unsafe call sites (`ProjectionGenericBody` ~248-268,
  read back `ProjectionRehydration` ~142); other capsule origins are `SyntheticOrigin`.
  R43b/R43c: take-failure dispositions (`Set.toList`) and derived constraints (`Seq.sort`,
  TypeId-first) keep dense-ID order in the encoder.
- Constant initializers bind with a synthetic header and reject any published thunk (SEM322);
  no thunk survives one. IT4 rounds rebind whole bodies and discard round thunks; the final
  bind publishes once.

### T4.3: design

- **Spelling owner (`StableIdentity.fs`, R55):** `StableKey.generated declarationKey steps`
  spells `<declaration key>/closure/<n>` and `/defer/<n>` (nested steps append);
  `isDeclarationKey` admits trailing `closure/<n>` and `defer/<n>` steps after a declaration.
  Display Name `closure_<n>` / `defer_<n>` from the last step (R58), producer and consumer
  (`ImportedDeclarations` reads the last two key segments).
- **Ordinals (R59):** a new small syntax walker (`GeneratedNames.fs`, Binding) runs once per
  declaration body: pre-order, depth-first source order over `SyntaxParts` plus closure bodies
  and defer actions, per-kind ordinals within the innermost enclosing generated function or
  declaration (QUESTION 2: a defer is a scope like a closure), keyed by the closure/defer
  syntax range. A pure function of the declaration's syntax: a body bound alone (phase-2
  replay), an IT4 round and the final bind give the same names. Exhaustive matches, no
  wildcard (FactProducerGate).
- **Origin record:** per thunk (and per environment type) the binder records
  `GeneratedOrigin = { Declaration: FunctionId; Steps: GeneratedStep list }` in one table beside
  `DeclarationModuleTable` (one new field; no new `BoundFunction` field, which has ~20
  construction sites in other members' files). `BodyState` carries the walker's map; `thunk`
  and `deferThunk` take the origin instead of a range for naming.
- **Keys:** one local branch in `functionPath`: a generated function's key is
  `StableKey.generated (key of origin.Declaration) origin.Steps` (R38: INT moves the branch into
  `FunctionKeys.declaration`). C3: the environment type is named and keyed from its closure's
  key (QUESTION 4); its capture field keys follow. C4: generative domain keys from their origin
  (owning declaration key and parameter), not `List.indexed`. C5: capsule positions become
  body-relative (offset from the generic definition's origin), priced first with a scope report
  before committing. R43b/R43c: the encoder orders by stable-key text (ID1b).
- **Uniqueness (KILL obligation):** declaration keys are unique (BKI217/BKI204/BKI203 reject
  duplicates downstream); within one parent the walker gives distinct ordinals per kind;
  `closure`/`defer` are not declaration step kinds, so no generated key equals a declaration
  key; thunks come only from `ClosureExpression` and `DeferStatement` syntax (desugaring creates
  neither: `for`/`try for` use synthetic tokens; default witnesses, interface defaults and entry
  helpers are named otherwise). New invariant at key assignment: a duplicate function key is an
  invariant failure (today the map keeps the last silently), forced by an injected duplicate.
- **Tests (new `GeneratedNameTests.fs`, Slice=projection):** insertion before a function keeps
  its closure/defer keys (key level and `.bki` row level); nested closures, defer in closure,
  closure in defer, two closures in one body; out-of-source-order binding sites (match arms,
  `Spawn`, `OwnedArray.Create`); closures in a type method, a conformance method and an
  interface default; a generic function's thunk template and application key; a closure in a
  constant initializer (SEM322 unchanged); the injected duplicate; C3/C4/C5 stability under an
  insertion; R59 confirmations: an application key over 240 characters (`invalidOp` today) and
  the raw-view evidence name mismatch inside closures (skipped facts naming their follow-up if
  real). G6: `ClosureContextTests` 330/356/366/479 migrate to the origin table.
- **Decided-change evidence:** a recomputing test/script diffing Std `.bki` contents parent
  versus head by row kind (only closure/defer key rows and their symbols, environment type
  rows, generative rows, capsule positions and ID1b-ordered rows change); full-diagnostics
  comparison against the parent listing every text change (`closure_at_<offset>` to
  `closure_<n>` in SEM230, the borrow TemplateName fallback and facts; `Closure<TypeId>`
  displays), IDs and positions unchanged; moved PerfParity goldens listed with counts (R8),
  never edited.
- **Length risk (R59):** today a thunk key does not contain its declaration's key; after ID1 it
  does, so a closure in a declaration whose key exceeds about 230 characters (less when nested)
  fails BKI101 where it passes today. Measured before committing (longest ID1 key over
  Std/corpus/dogfood, parent and head); QUESTION 3.
- **EarlyCutoffTests** "an offset-shifting private edit misses until stable closure names":
  re-evaluated after ID1 and C5 (a hit if nothing else carries offsets into the capsule).

## Matrix

| Row | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| T4.2 file-relative products, one rebase beside `Syntax.fs` rebase | implemented-unverified | unbuilt (WIP commit) | `Parser.parseFile`, `Parser.rebase` (module `Rebase`, exhaustive), lex-at-base deleted |
| T4.2 parse key (relative path, content hash, parser identity) | implemented-unverified | unbuilt | `Parser.identity` = MVIDs of Buk.SourceSyntax and Buk.Base; key `ParseFile:{len}:{rel}:{hash}:{identity}` |
| T4.2 every parse site through the same key and rebase | open | | `Parse()` here; build routes via DRIVER's `parsePackage` (R25); QUESTION 1 |
| T4.2 counter `files-parsed` (R10) | implemented-unverified | unbuilt | `queries.Count "files-parsed"` in the ParseFile compute |
| T4.2 B1/B2: base-free key, exact `Parse()` fingerprints | implemented-unverified | unbuilt | `Parser.packageFingerprint`; ModuleHeader fingerprint too (one line outside Parse(), report to DRIVER); outer key stays `ParsePackage` (capacity Key is user-visible) |
| T4.2 test: insertion before file 1 recomputes file 1 only, diagnostics identical | implemented-unverified | unbuilt | `SourceParseTests` (shared executor + Invalidate Manifest:package) |
| T4.2 rebase oracle (corpus, `lib/`) and parent golden `t4-2.json` | implemented-unverified | golden captured at parent 68061041 (91 packages, exp worktree) | oracle test unbuilt |
| T4.2 acceptance: parse reuse 100% of unchanged files | open | | |
| T4.3 key grammar (R55), `isDeclarationKey` | implemented-unverified | unbuilt | `StableKey.generated/environment/name`, caps 240/1024 (R62 Q3) |
| T4.3 ordinals from a syntax walk (R59) | implemented-unverified | unbuilt | `GeneratedNames.fs`; defer is a scope (R62 Q2) |
| T4.3 display names (R58), producer and consumer | implemented-unverified | unbuilt | |
| T4.3 KILL: uniqueness proof, duplicate-key invariant | implemented-unverified | unbuilt | `ProjectionSourceIndex.uniqueFunctionKeys` BKI252 |
| T4.3 tests (insertion, nested, generated, constant, conformance) | implemented-unverified | unbuilt | `GeneratedNameTests` (expected names of methods may need adjusting) |
| T4.3 Std `.bki` diff by row kind | open | | |
| G6 `ClosureContextTests` migration | implemented-unverified | unbuilt | |
| T4.3 key length versus 240 (R59) | open | | QUESTION 3 |
| R59 confirmations: application key > 240; raw-view name mismatch | open | | |
| C3/R43a/D6/A21 closure environment names and keys | implemented-unverified | unbuilt | R62 Q4 spelling |
| C4 generative domain keys from origins | implemented-unverified | unbuilt | `GenerativeSites`; `GenerativeDomains`/`GenerativeDomainOrigins` deleted |
| C5 capsule positions body-relative (priced first) | implemented-unverified | unbuilt; scope small (two encode sites) | price by `.bki` diff |
| R43b take-failure disposition order (ID1b) | implemented-unverified | unbuilt | `ProjectionCodec.canonicalTakeFailures` |
| R43c derived constraint order (ID1b) | implemented-unverified | unbuilt | conformance row sorts constraints |
| Full-diagnostics comparison against parent | open | | |
| Whole corpus, `Slice=architecture`, `PerfParity`, projection/`.bki` suites, `ClosureContextTests` | open | | |
| mirWork unchanged (`numeric-policy -Strict`, base 5,925,947) | open | | |
| `check` | open | | |

## Generation 1 to 2 (rotation)

Generation 1 wrote T4.2 and T4.3 unbuilt (WIP commit); parent captures are in the experiment
worktree `F:/Buk-worktrees/perf-s4-syntax-exp` (detached `68061041`): `.buk/cap/t4-2.json`
(committed as the golden), `.buk/bki/*.bki` (Std at parent), `.buk/diag/parent/` (full
diagnostics dump). Handoff: `.buk/rotation/handoff-g2.md` (ignored).
