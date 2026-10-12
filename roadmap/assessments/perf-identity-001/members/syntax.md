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

Evidence runs (generation 2, all `DOTNET_PROCESSOR_COUNT=2`, heavy runs through the R70 slot
wrapper; TRX under `.buk/test-results/`):

- **E1** `723e05bf` plus a temporary key-length log (env-gated, removed before commit):
  `Category=Corpus|GeneratedNameTests`, 4792/4792 passed (corpus 4784).
- **E2** `723e05bf`: `SourceParseTests|GeneratedNameTests|ClosureContextTests|QueryTests|
  CompilerCliTests|EarlyCutoffTests|Slice=architecture`, 450/450 passed.
- **E3** `723e05bf` plus uncommitted dump hooks (`diag-dump.patch`, `BUK_BKI_DUMP`): corpus
  4787/4788 (the one failure is T1.7, the Std `.bki`/object golden: decided change, see E5);
  `Category=BorrowMatrixSample` (seed `efbff990`) 4/4 passed.
- **E4** full-diagnostics comparison, parent `68061041` (experiment worktree) versus E3
  (`compare.py`): corpus 4756 cases in both, **0 changed**; matrix 3005 in both, 1 changed:
  `generated/pairs/m-xslice-varalias-assign-while-before-same.buk` exit 2 to 0, where the
  parent's outcome was `LNK006 linker failed (-1073741523)`, `STATUS_COMMITMENT_LIMIT`: a
  machine out-of-memory failure during the parent capture (infrastructure, R70), not a change.
  No diagnostic text changed; no corpus or matrix case prints a thunk name (the R58 list is
  empty).
- **E5** legacy-spelling proof (R8). An uncommitted env switch restored only the parent
  spellings: thunk names `closure_at_<offset>`/`defer_at_<offset>`, `Closure<TypeId>`, offset
  keys, index-ordered module generative keys, package-space capsule positions, dense-ID
  take-failure and constraint order. With it, `Category=PerfParity|Category=Projection|
  Slice=projection|Bki|SpecializationResidual|SealedShapeParity|ImportFacts|WireClosureParity`
  passed 970/973; the 3 failures are exactly the tests that assert the new spelling
  (GeneratedNameTests x2, the ProjectionHostile C5 position). Without the switch the same
  selection fails 267 golden rows (DeferPlanParity 67, ReclaimPlanParity 71,
  SpecializationResidual 44, ImportFacts T2.1 27, WireClosureParity T3.13 27,
  NativeOutputParity T1.11 17, PrimitiveParity 11, SealedShape 1, InterfaceRequest T1.7 1). So
  every committed-golden delta is the decided ID1/ID1b/C5 change and nothing else; no golden
  was edited (R8); INT re-captures them.
- **E6** Std `.bki` rows, parent versus E3 (`bki_id1.py`: recursive base64 decode, generated
  keys and names, capsule references and body hashes normalized): 20 archives; changed rows:
  40 ID1-only (Runtime and Sync declarations whose capsule reference or thunk key changed), 20
  ID1-reordered (8 Kernel conformance rows with constraints ordered by stable spelling, R43c;
  12 capsules whose entries are sorted by a key whose spelling changed), 27 C5-position
  (capsule unsafe positions now definition-relative: one number per capsule, two in
  `Channel.Create`), **0 other**. Manifest rows differ only by section hashes and the
  per-process signer. Std at the parent carried 11 offset keys (`function/closure_at_N`,
  `function/defer_at_N`); at head they are `/closure/<n>` and `/defer/<n>` below their
  declarations, and thunks of generic type methods sit below the structural application's
  member key.
- **E7** the T4.3 fix commit (early keying of environments and domains, BKI229 owner prefix):
  `Category=Corpus|PerfParity|Projection|Slice=projection|Bki|Slice=architecture|` the focused
  classes `|AsyncExecutionTests|SpecializationResidual|SealedShapeParity|ImportFacts|
  WireClosureParity`: 6218 run, 5951 passed; the 267 failures are exactly the E5 golden rows
  plus `ProjectionConcurrencyTests.generative contracts reject forged public scope metadata`,
  whose two forged cross-capsule domain cases are now refused by the identity check (BKI217:
  the domain is keyed below another declaration) before BKI229/BKI201; the expectations were
  updated and the class passes (`ProjectionConcurrencyTests|GeneratedNameTests|
  ProjectionHostileTests` 79/79). R78: both forged cases now run twice, keyed below Exercise
  (BKI217) and keyed inside the capsule's own namespace, which still reaches BKI229 (unrelated
  application) and BKI201 (incomplete rekey): `ProjectionConcurrencyTests` 7/7 at `5dffdee5`.

| Row | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| T4.2 file-relative products, one rebase beside the `Syntax.fs` rebase | done | `SourceParseTests` (E2, E7): rebase oracle over 91 repository packages; golden `t4-2.json` (parent capture, 91 package trees) equal through the new route | `Parser.parseFile`, `Parser.rebase` (exhaustive full-record `Rebase` module); lex-at-base route deleted |
| T4.2 parse key (relative path, content hash, parser identity) | done | `QueryTests` pins `ParseFile:12:src/main.buk:` (E2) | `Parser.identity` = MVIDs of `Buk.SourceSyntax` and `Buk.Base`: it changes exactly when parser code can change; products are host memory (R12) |
| T4.2 every parse site through the same key and rebase | done (INT/DRIVER) | **Final combined disposition:** DriverParse.parsePackage owns the keyed file-relative parse for all routes; root-once and insertion/rebase/golden oracles pass in combined source/driver selections ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | `CompilerSession.Parse()` is the one keyed route; the build routes' root parses join it when DRIVER moves `Parse()` into the one driver's `parsePackage` (R25); R62 Q1: request executor only |
| T4.2 counter `files-parsed` (R10) | done | `SourceParseTests` insertion test: 3, then 4 | counts computes, not retrievals |
| T4.2 B1/B2 base-free key, exact fingerprints | done | E2 | `ModuleHeader()` fingerprint is `Parser.packageFingerprint` (one line outside `Parse()`, reported to DRIVER); the outer key stays `ParsePackage` (capacity key text is DRIVER's DK1, R66) |
| T4.2 test: insertion before file 1 recomputes file 1 only, diagnostics identical | done | `an insertion in the first member recomputes only that member's parse` (E2) | shared executor and `Invalidate Manifest:package`; tree and diagnostics equal a clean parse |
| T4.2 acceptance: parse reuse 100% of unchanged files | done | same test: both unchanged members retrieved | |
| T4.2 cost (indicative) | done | `parsetime.fsx`, 211 members of 91 repository packages, 7 runs: `parseFile` median 32.0 ms (24.0-93.7), `rebase` median 4.6 ms (4.0-17.5) | a retrieval plus rebase costs about 14% of a parse; build-route parse counts move with DRIVER |
| T4.3 key grammar (R55), `isDeclarationKey` | done | `generated keys extend declaration keys by closure and defer steps` | `StableKey.generated`, `environment`, `name` |
| T4.3 ordinals from a syntax walk (R59, R62 Q2) | done | `closures and defers are numbered per kind in source order within their parent` (nested, defer in closure, closure in defer, match arms, method, conformance member, interface default) | `GeneratedNames.fs` pre-order walk; a defer is a scope |
| T4.3 display names (R58) | done | same test; consumer through `StableKey.name` | `closure_<n>`, `defer_<n>`; an interface default keeps its name `Shape.Twice.default` |
| T4.3 environment names unique within their closure (HIR011) | done (revised in r1 F4) | `ClosureContextTests` failed `HIR011 duplicate type name in one module` before the fix; `Hold` and `Keep` both own a `closure_0_environment` in the names test | HIR011's per-module name check exempts closure environments (`HirTypeModules.isClosureEnvironment`; the namespace carries no semantic ID); binding asserts one environment per origin and an origin for every published environment (SEM420); the check is unchanged for every other type |
| T4.3 KILL: uniqueness | done | `a duplicate function key is reported` (BKI252 over projected functions); no BKI252 in the corpus (E1, E3) or Std | declaration keys are unique (BKI217/204/203); ordinals are unique per kind within a parent; `closure`/`defer` are not declaration step kinds; thunks come only from `ClosureExpression`/`DeferStatement` syntax (desugaring creates none) |
| T4.3 insertion before a function keeps its keys | done | `an insertion before the declarations changes no generated name`; `closure keys in the interface survive an insertion before their declaration` (`.bki` rows) | |
| T4.3 closure in a constant initializer | done | `a closure in a constant initializer is still refused with SEM322` (2 cases, nested too); same diagnostic at parent and head (`bukc facts check`) | |
| T4.3 EarlyCutoffTests offset-shifting edit | done | `an offset-shifting private edit before a closure capsule cuts off`: 1 miss, 2 hits, root hit (3 misses at the parent) | `compiler/incremental-compilation.md` updated |
| T4.3 Std `.bki` diff by row kind | done | E6 | 0 unexplained rows |
| G6 `ClosureContextTests` migration | done | E2 | origin table instead of raw IDs |
| T4.3 key length versus 240 (R59, R62 Q3) | done | E1 key log: longest generated key 125 characters (`buk.structural/type-application/<hash>/member/WithLockUntil/defer/0`), 15 distinct generated keys projected; the parent's longest offset key was 52 (`Buk.Std.Runtime/Std.Runtime/function/closure_at_33415`) | nothing nears 240 (executables are not projected in phase 1); generated keys are capped at 1024 (BKI101 at creation, never `invalidOp`), declaration keys at 240; no documented reason for 240 exists (CORE-ARCH-001 Batch B, no rationale) |
| R59 application key over 240 | done (pre-existing, confirmed) | `an application key over 240 characters is refused by invalidOp today` | stub for INT |
| R59 raw-view site name inside a closure | done (pre-existing, confirmed) | parent `bukc build`: infrastructure `HIR083 unsafe evidence does not authenticate this raw view reconstruction site`; `known defect: a raw view reconstructed inside a closure fails verification` pins it | the site names the declaration, verification checks the thunk body's name; ID1 changes the name, not the mismatch; stub for INT |
| C3/R43a environment names and keys | done | E6, the names test | key `<closure key>/environment`, display `closure_<n>_environment`, fields `/field/capture<i>` |
| C4 generative domain keys from origins | done | `AsyncExecutionTests.generative call sites remint private domains through projection`, `ProjectionConcurrencyTests.generative contracts reject forged public scope metadata` (E7) | `<allocating declaration key>/generative/<k>`, k = call-site order within the declaration; `ProjectionSourceIndex.generativeDomainPaths` is self-contained (R71); environments and domains are keyed before conformance keys (an applied conformance may name them); the consumer check (BKI229) now requires the prefix `<capsule definition key>/generative/` instead of the module |
| C5 capsule positions definition-relative | done | E6: 27 capsules, one number each; `ProjectionHostileTests` raw reconstruction expectation is definition-relative | two encode sites |
| R43b take-failure disposition order (ID1b) | done | E5 | `ProjectionCodec.canonicalTakeFailures`; no Std row changed by it |
| R43c derived constraint order (ID1b) | done | E6: 8 Kernel conformance rows reordered | |
| Full-diagnostics comparison against the parent | done | E4 | 0 corpus changes; R58 text list empty |
| Whole corpus | done | E1, E3, E7 | |
| `Slice=architecture`, `PerfParity`, projection and `.bki` suites, `ClosureContextTests` | done | E2, E5, E7 | PerfParity deltas are the decided change only (E5) |
| Borrow-matrix sample | done | E3: 4/4 | |
| mirWork unchanged (base 5,925,947) | done | `numeric-policy -Strict -Output .buk/perf/np-syntax.json` at `5dffdee5` after `grants`: mirWork 5,925,947 (distinct 1,102,345), 39 sources, 0 violations | unchanged |
| `check` | done | `pwsh ./tools/buk.ps1 check` at the READY commit: truth, format, build, architecture (33/33), locks, scalars, diff-check passed | |

## Review r1 fixes (generation 3, ruling R81)

Review `syntax-r1.md` (blocked: F1, F2 P1; F3-F5 P3). Fixes at `69e9e894` and `34c6c97c`.
Every regression fails at `57fa7cff`: the four corpus cases were built with the `57fa7cff`
compiler (`bukc-host build`, private stores) before the fix: both index cases
`CMP001 System.InvalidOperationException: no closure of the declaration body starts at source
offset ...`, both bare-`fails` cases `HIR011 duplicate type name in one module`; after the fix
all four build and exit 42 (corpus run, R1).

- **R1** `34c6c97c`: `Category=Corpus|PerfParity|Projection|Slice=projection|Bki|Slice=architecture|`
  `AsyncExecutionTests|SpecializationResidual|SealedShapeParity|ImportFacts|WireClosureParity|`
  `ClosureContextTests|EarlyCutoffTests|SourceParseTests`, through the R70 slot wrapper:
  6038 run, 5772 passed, 266 failed (the four new corpus cases passed). The failures are exactly E7's golden rows (normalized name diff against E7: equal
  but for `ProjectionConcurrencyTests.generative contracts reject forged public scope metadata`,
  fixed at `5dffdee5`); the legacy-spelling proof (E5) is unchanged. A first run at
  `69e9e894` also failed `CompilerPrimitiveInventoryTests.the synthetic origin is never a
  diagnostic location` (the duplicate-origin invariant fell back to a zero range); fixed at
  `34c6c97c` by reporting both invariants at the environment's own origin.
- **R2** focused: `GeneratedNameTests|ProjectionHostileTests|ClosureContextTests|EarlyCutoffTests|`
  `SourceParseTests|ProjectionConcurrencyTests` 146/147 (the take-failure test forged the base64 shape field wrongly; fixed: `GeneratedNameTests|ProjectionHostileTests` 77/77),
  `CompilerPrimitiveInventoryTests|GeneratedNameTests|ClosureContextTests` 85/85 at `34c6c97c`.

| Finding | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| F1 (P1) closure in an index bracket crashed | done | corpus `run/generated-names/closure-in-index-expression`, `closure-in-index-place` (42; crash at `57fa7cff`); `closures inside index brackets are numbered in source position` pins the ordinals of an index expression, an index place and nested brackets (`|| zero` 0, `|| one` 1, `|| first` 2, `|| Pick(...)` 3, inner `3/0`) and binds | `GeneratedNames` walks `BracketExpression` explicitly: `nested`, then each item parsed by `Parser.parseExpressionTokens` (the binder's parser, same package-space tokens) in source position; generic-argument items parse harmlessly. A missed range is `SEM420 compiler invariant: ... has no generated origin` on the body, never an exception. Other `parseExpressionTokens` sites are declaration-level constant extents and attributes (no body closure) |
| F2 (P1) bare-`fails` inference rounds published environments (HIR011) | done | corpus `run/generated-names/bare-fails-capturing-closure`, `bare-fails-capturing-closures-two-functions` (42; HIR011 at `57fa7cff`); `inference rounds of a bare fails body publish no closure environment` (library `.bki` builds, runs 42, no `/type/closure_` row) | `inferFailureMembers` truncates `Declaration.SyntheticTypes` beside the other round stores (the only writer is `allocateClosureEnvironment`; a generic environment's template is already truncated with `SyntheticTypeTemplates`). Binding asserts every published environment has an origin and no two share one (SEM420 at the environment's origin). Minimal rollback on SYNTAX's branch; FRONT's speculative-overlay discard supersedes it at integration (R45, R81) |
| F3 (P3) decoders accepted noncanonical order | done | `conformance constraints out of canonical order are refused` (BKI115); `take-failure dispositions out of canonical order are refused` (BKI154, parameters and dispositions; the canonical forms decode) | the decoders compare the encoded spellings with the encoder's ordinal order |
| F4 (P3) environment namespace carried a dense FunctionId | done | `ClosureContextTests`, names test, R1 (no HIR011) | chosen: exemption plus origin assertion (the handoff's second option). A structural `<module>/<declaration name>` namespace can collide for same-named methods of different owners or conformances and would reject valid programs; the stable declaration key lands HIR-side only with SYMBOLS' `FunctionKeys` (R38), where INT may name the namespace from it |
| F5 (P3) header width; 1024 cap for any key with a generated kind | done | `only generated steps after a declaration key take the generated cap` (package declaration prefixes with `member`/`default`, structural `buk.*` members admitted; `buk.*` and non-declaration prefixes over 240 refused) | `PackageSource.fs` header reflowed |
| r2 F7 (P3) capsule definitions did not check take-failure parameter order | done | `capsule take-failure parameters out of canonical order are refused` (reordered and duplicated indexes, BKI154); `ProjectionHostileTests` 65/65; `PerfParity|Projection|Slice=projection|Bki|` the parity classes: 1009 run, 266 failed, exactly the E7 golden rows (no capsule byte changed) | one shared `canonicalTakeFailureRows` for the declaration and generic-definition decoders; the generic-definition encoder now writes through `canonicalTakeFailures`/`encodeTakeFailureDisposition` like the declaration row. r2 F6 (SEM420 classification) is integration-only (R86) |

## Generation 1 to 2 (rotation)

Generation 1 wrote T4.2 and T4.3 unbuilt (WIP commit); parent captures are in the experiment
worktree `F:/Buk-worktrees/perf-s4-syntax-exp` (detached `68061041`): `.buk/cap/t4-2.json`
(committed as the golden), `.buk/bki/*.bki` (Std at parent), `.buk/diag/parent/` (full
diagnostics dump). Handoff: `.buk/rotation/handoff-g2.md` (ignored).
