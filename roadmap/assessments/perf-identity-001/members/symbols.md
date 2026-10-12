# PERF-IDENTITY-001 member SYMBOLS: completion matrix

Member SYMBOLS of the Sprint 4 integration wave of
[PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md): T4.5 (the `MirFunction`
stable key) and T4.6 (stable private symbols, decision CS-NATIVE2 symbol half), on
branch `slice/perf-identity-001-symbols`, base `68061041`. Rulings: plan §10.1 and
§10.5, journal R5, R6, R7, R8, R11. Tier C; review surface: LLVM symbols, function
keys and object determinism (M2 pre-review, R4). Numbers are member evidence on a
shared machine; sprint gates are measured by the coordinator.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, at `68061041`)

### Facts that decide the design

1. **Where `MirFunction`s are born.** Three constructions and one re-identifying copy:
   `MirLowering.lowerFunction` (~5132, from a `HirBody`: ordinary functions, methods,
   conformance members, interface defaults, closures, defers, default-noop witnesses,
   entry reporters, templates), `MirMaterialization` (~3578, every instance, both the
   HIR-requested applications and the ones MIR interns itself in
   `internConcreteApplication` ~2318 and `internConcreteConformanceMethods` ~1799),
   and `MirSummaryScheduler.applicationMember` (~673, `{ template with FunctionId =
   application.FunctionId }`, a view used by P3b, the verifier and P6). No MIR-level
   synthetic function exists; thunks, adapters, cleanup routines, runtime programs and
   startup code are LLVM-only helpers.
2. **The declaration key already exists, in projection only.**
   `ProjectionSourceIndex.prepare` computes `FunctionKeys` (`functionPath` ~785,
   `functionOwnerPath` ~971: conformance member `{conformance}/member/{name}`, interface
   default `{interface}/default/{name}`, owner type `{type}/member/{name}`, otherwise
   `{package}/{module}/function/{name}`; local extern `{prefix}/ffi/{name}`; interface
   slot `{interface}/member/{name}`; application `genericFunctionApplicationKey`
   (`ProjectionIdentity` ~341) `{template}/application/{hash(args)}`). It runs only for
   libraries; executables never compute function keys. The binder computes a different
   function key (`Binding.fs` ~409-433, owner type for conformance members) only to key
   generic parameters, and does not store it.
3. **Type keys exist without projection.** The binder registers declared, imported,
   builtin and parameter type keys (`Binding.fs` ~245-300) and snapshots them into
   `HirProgram.StableTypeKeys` → `MirProgram.StableTypeKeys`; `SemanticTypeCatalog.
   stableTypeKey` derives structural keys from them (MIR already rebuilds such a catalog
   in `MirMaterialization` ~128 and `MirLowering` ~5797).
4. **Today's private names.** `buk_fn_{FunctionId}` (`LlvmDeclarations` ~277, ~425) for
   every function without a projection-owned symbol: every function of an executable,
   instances in a library. Library functions keep `buk_<32 hex>` from
   `ProjectionIdentity.codeSymbol` (public, `.bki`-visible: unchanged, KILL). Async
   companions are `__buk_async_init_<sha256(symbol)>_<digest>`: they follow the symbol.
   LLVM silently renames a duplicate `AddFunction` name (`.1`), so a duplicate is not even
   detected today.

### Contract C1 (proposed): one function key

- **Type** `FunctionKey = { Declaration: StableKey; Arguments: StableKey list }`
  (`Arguments` empty for a declared function; the instance's argument type keys in
  order). `FunctionKey.text` is the canonical spelling (ordinal comparison; DIAG's DS1
  tiebreak and MIRQ's family keys read it); `FunctionKey.digest` is the full SHA-256
  (64 hex) of a length-prefixed UTF-8 encoding of declaration and arguments (R5 `fn64`).
- **Owner** `src/Buk.Semantics/FunctionKeys.fs` (compile order after `Binding/Binding.fs`,
  before `Hir/HirModel.fs`; `status/compiler-architecture.json` row): `declaration`
  (projection's rule above, moved verbatim, over resolvers for module prefix, type,
  conformance and interface keys), `instance template arguments`, `digest`, `text`.
  `genericFunctionApplicationKey` moves here (projection calls it). Projection's
  `functionPath`/`functionOwnerPath`/extern/slot code is replaced by calls (QUESTION Q1);
  unchanged `.bki` payload goldens prove the move exact.
- **Recording.** `HirLowering.lowerBody` sets a new `HirBody.StableKey` from
  `FunctionKeys.declaration` with resolvers over the HIR catalog (binder type keys,
  conformance keys by `SemanticTypeCatalog.conformanceKey`, interface keys); imported
  template bodies take their `DeclarationKey`. `MirLowering` copies it into
  `MirFunction.StableKey`. `MirFunctionApplication.StableKey` is set where applications
  are created (`MirLowering` ~6221 from HIR applications; `MirMaterialization.
  concreteFunctionApplication` ~1680) by `FunctionKeys.instance (template key)
  (argument keys)`; materialization (~3578) and `applicationMember` read it. Argument
  keys come from one MIR type-key resolver (`MirTypeKeys`, new small module in
  `Buk.Mir`, over `MirProgram.StableTypeKeys` plus the program's structural types),
  which the backend also uses for helper names. A body without a derivable key is an
  invariant failure, never a fallback.
- **Closures and defers** get whatever name the binder records (`closure_at_<offset>` at
  base); SYNTAX's ID1 spelling (R7) arrives through the same `declaration` function with
  no change on my side (Q2).

### Symbols (T4.6, R5, R6)

- **Private functions** `__buk_<pkg8>_<fn64>`: `pkg8` = first 8 hex of
  SHA-256(`CodegenUnit.ModuleName`, the package stable key; verify equality with the
  projection package key), `fn64` = `FunctionKey.digest`. One owner
  `src/Buk.Codegen/NativeSymbols.fs` (`privateFunction`, `literal`, `helper`,
  `comdatSelection`). The symbol table (exported/C names first, private names for the
  rest) is built once before declaration by `NativeSymbols.functionTable`, which rejects
  two distinct functions with one symbol deterministically (sorted by key text; message
  names both keys) as an invariant failure, never a link error. Every module symbol
  creation goes through one `addUnique` that refuses LLVM's silent renaming.
- **Literals** (`buk_text_{count}`, `LlvmValues` ~47): `__buk_lit_<64 hex>` over (kind,
  LLVM type `[N x i8]`, alignment, bytes, `CodegenPolicy.identity`), `linkonce_odr`,
  constant, explicit alignment, in a COMDAT of the same name; selection from
  `Target.classifyCodegen` (the one target owner): `WindowsX64` → `exactmatch`,
  `LinuxX64Llvm` → `any` (R6).
- **Helpers** (38 `"buk_` sites at base; row S.4 lists each): counter- or dense-ID-named
  helpers become `__buk_helper_<64 hex>` over (package, owner, role, discriminator):
  per-site thunks (`buk_callable_N`, `buk_async_callable_N`, `buk_callable_cleanup_N`,
  `buk_thread_N`, `buk_structured_child_N`) by owner symbol (a new `FunctionState.Owner`,
  the symbol of the function or helper being emitted) plus a per-owner ordinal in
  emission order; module-cached helpers by their cache identity in stable keys: callable
  adapters (target `FunctionKey`, callable type key), structured event discharge (event
  type key), erased thunks (target member `FunctionKey`, slot), recursive reclaim routines
  (sorted member type keys), runtime host programs (host `FunctionKey`). `buk_repeat`
  constants (RA1) are owner-named (Q5). Fixed one-per-module names (allocator providers
  and routines, `buk_runtime_program_enqueue`/`allocate_frame`/`release_frame`,
  `buk_async_request_cancel`, `buk.trap`) are already stable: unchanged. LLVM named
  struct types (`buk_type_N`, `buk_exit_N`, `buk_async_frame_N`,
  `buk_callable_exit_N`, `buk_shared_control_N`) are not symbols and never reach an
  object (debug info `none`): unchanged (Q4).

### Deleted code

The `buk_fn_{FunctionId}` fallback (both sites), `HelperCaches.NativeThreadThunkIndex`,
the `stringLiterals.Count` naming, projection's private copy of the function-key rule
and `ProjectionIdentity.genericFunctionApplicationKey` (moved), the tests' `buk_fn_\d+`,
`buk_text_0` and `buk_reclaim_recursive_\d+` pins (migrated).

### Contracts with other members

- SYNTAX: closure/defer key spelling inside `FunctionKeys.declaration` (Q1, Q2);
  projection edit is theirs unless ruled otherwise.
- MIRID: one field `MirFunction.StableKey` (and `MirFunctionApplication.StableKey`) plus
  the lines that set it in `MirLowering`/`MirMaterialization`; numbering untouched.
- SCC: one line in `MirSummaryScheduler.applicationMember` (`StableKey =
  application.StableKey`).
- DIAG: reads `FunctionKey.text` for the DS1 tiebreak at integration.
- FRONT: none (no `Binding/` edit); HIR model and lowering get one field and one line.
- AUDIT: raw-ID test owners (`FiniteScalarNativeTests`, `NativeCollectionTests`
  `buk_text_0`, `BackendTests` reclaim names) are mine for CS-NATIVE2.
- INT: comparator over ID1 names and stable symbols together; parity golden composition.

### Tests (new file `tests/Buk.Tests/NativeSymbolTests.fs`, Slice=backend)

1. Module insertion: an executable of two modules; inserting a function at the top of one
   module leaves every private symbol of the other (functions, instances, helpers,
   literals) unchanged, compared on the LLVM module and on the COFF object symbol tables
   (a small COFF reader in the test); fails at the parent (renumbered `buk_fn_N`).
2. Duplicate symbol: `NativeSymbols.functionTable` with an injected duplicate key fails
   with the deterministic invariant message (both orders give the same message).
3. Literal dedupe: a library and an executable both using one text literal; both objects
   define `__buk_lit_<h>` in an `exactmatch` COMDAT; link succeeds; the run returns the
   expected code.
4. ELF: IR for `x86_64-unknown-linux-gnu` carries `comdat any`; Windows `exactmatch`.
5. Same-policy determinism: fresh build and rebuild give byte-identical objects and
   executables (bsum and a corpus sample).
6. Key parity: for every Std library, `MirFunction.StableKey.Declaration` of each local
   declared function equals projection's `FunctionKeys` entry.
7. Migrations listed above; `PerfParity` deltas (Q3).

### Pricing and measurement plan

- mirWork: `numeric-policy -Strict` at parent and head; expected exactly 5,925,947
  (key computation charges no work).
- Time (indicative, R13, `BUK_HOST=0`, A/B interleaved N ≥ 5): bsum and 50k private
  edit, `llvm-emit` and `link-execute` columns (COMDAT literals add sections; hashing
  adds string work).
- Size: total bytes of Std objects and bsum executable, parent vs head; `scale`
  allocation column.
- Proof of the decided delta: parent-vs-head LLVM text of every parity case,
  rename-normalized (names mapped by first occurrence; literal linkage/COMDAT lines
  normalized) must be identical; counts by kind (functions, literals, helpers).

### Risks

1. HIR-side resolvers could give a key different from projection's for some function
   (conformance key or structural owner type): test 6, and projection reading the same
   owner, catch it.
2. Two legitimate functions with one key would turn an accepted program into an
   invariant failure: the whole corpus and Std run the check; a hit stops and is reported.
3. `stableTypeKey` may lack an owner for some codegen type (BND001): corpus evidence;
   no fallback.
4. COMDAT literals raise object size and link time: measured, reported.
5. Shared-file conflicts (projection, HIR, MIR model, scheduler): kept to the listed
   lines.

## Matrix

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| K.1 | `FunctionKeys` owner: declaration rule, instance, digest, text | implemented-unverified | 8b4a8c94; b682e9a3 adds `programTypeKeys` and `generativeDomainPaths` (R71) | C1/R37; projection rule moved (R38); `entry` kind for `$Main*` reporters |
| K.2 | `HirBody.StableKey` for every local body; imported templates by `DeclarationKey` | done | 8b4a8c94 (`HirLowering.lowerBody` via `FunctionKeys.localKeys`, `ImportedDeclarations`); interface slots get `HirInterfaceMethod.StableKey`; whole corpus, Std and dogfood compile (rows INV.3, E.1) | `BoundModule.IdentityPackage` (R50) |
| K.3 | `MirFunction.StableKey` at lowering; `MirFunctionApplication.StableKey` at both creation sites; materialization and `applicationMember` read it | done | 8b4a8c94; 5f396471 carries `StableInterfaceKeys` (instance keys over associated constants); every corpus, Std, dogfood and borrow-matrix program lowers (E.1) | applications keyed after the record is built (drafts keep local allocation order) |
| K.4 | `MirTypeKeys` resolver for instance arguments and helper names | implemented-unverified | 8b4a8c94 (`src/Buk.Mir/MirTypeKeys.fs`); b682e9a3: the program's type keys now include closure environments (binder declaration rule `<pkg>/<module>/type/<name>`, projection's key) and generative domains (`<pkg>/<module>/generative/<i>`, R71), carried by `HirProgram.StableTypeKeys` (HirLowering, ImportedGenericHir) | failed hypothesis (g1 handoff (a)-(c)): the 92 PlanEquality failures were not plan inequality but BND001 (no key for generative domain / closure environment type), i.e. every async/RuntimeHost/runtime-scope program failed to compile at 4b053500 |
| K.5 | Projection computes function keys through the owner (no second rule) | implemented-unverified | 8b4a8c94; `FunctionKeyParityTests` (20 Std libraries) pass at b682e9a3 (TRX ede081bb, 580/580 with NativeSymbolTests and PlanEqualityTests): every projected function and explicit conformance member key is a binder-side key; identity package equals projection's package (R50). Std `.bki` payload goldens: pending PerfParity run | R38 |
| K.6 | No key from a dense ID, counter or offset | done (INT) | function keys read declaration keys; closures/defers keep the binder's name (`closure_at_<offset>`, R39) and environment types their binder name (`Closure<TypeId>`, leak C3), generative domains projection's index (leak C4): all three are SYNTAX's ID1 changes and land through `FunctionKeys` (`declarationPath`, `programTypeKeys`, `generativeDomainPaths`) with no SYMBOLS change (R39, R55, R71) **Final combined disposition:** SYNTAX ID1/C4 is merged; NativeSymbolTests insertion oracle includes a closure, defer and generative RuntimeHost application, and the former-name collision fixture builds and runs; Frozen combined owning selections 7,851/7,851 and 2,954/2,954; exact test names and TRXs in section 17; original member evidence remains historical ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | |
| K.7 | A body without a key is an invariant failure | done | `FunctionKeys.localKeys` and `MirTypeKeys` raise (BKI216 no module, BND001 no type owner) instead of a fallback; `HirLowering` invalidOps on a body missing from the key map; MIR application without a keyed template invalidOps | the corpus run found three missing-key classes (generative domains, closure environments, interface keys) and they were fixed at the key owner, never by a fallback |
| S.1 | `__buk_<pkg8>_<fn64>` replaces `buk_fn_{FunctionId}` (`LlvmDeclarations` both sites) | done | 4b053500 (`NativeSymbols.privateFunction`, `LlvmDeclarations.declareFunctions`/`declareInitializers` take the table; both `buk_fn_` fallbacks deleted); `NativeSymbolTests` insertion test; LLVM of every parity case (INV.5) | R5 |
| S.2 | Duplicate symbol check before declaration; `addUnique` for every symbol | done | `NativeSymbols.functionTable` (CGN010, pair sorted by key text), built in `LlvmModule.withModuleCore` before any declaration; `addUniqueFunction`/`addUniqueGlobal` for helpers; test `two functions with one stable key fail with one deterministic invariant` (forward and reversed orders, exported-name collision) | R5, R61 |
| S.3 | Literals `__buk_lit_<64 hex>`, `linkonce_odr`, COMDAT, selection by target owner | done | `NativeSymbols.literal`, `LlvmState.literalConstant`, `NativeSymbols.literalComdatSelection` over `Target.classifyCodegen`; tests `a text literal of a library and its executable links as one exactmatch COMDAT` (both COFF objects define the symbol, link succeeds, exit 42) and `literal COMDAT selection follows the target object format` (`comdat any` in the ELF IR, ELF object emitted; `exactmatch` on Windows) | R6 |
| S.4 | 38 `"buk_` sites → stable or unchanged | done | 4b053500: per-site helpers (`buk_callable_cleanup_N`, `buk_async_callable_N`, `buk_callable_N`, `buk_thread_N`, `buk_structured_child_N`, `buk_repeat`) → `siteHelperName` (owner symbol + role + per-owner ordinal); cached helpers (callable/async callable adapters, erased thunks, structured event discharge, recursive reclaim routines, runtime host programs) → `keyedHelperName` (stable keys); `buk_text_N` → literal; fixed one-per-module names and LLVM struct type names unchanged (R41). `NativeThreadThunkIndex` deleted. Rename-normalized LLVM identity (INV.5) covers helpers (6) and async initializers (9) | A4-A19 of the leak table (R60) |
| S.5 | Async companions and cancel symbols follow the new symbol | done | no code change: `__buk_async_init_<sha256(symbol)>_<digest>` hashes the function symbol; 9 async initializers rename-identical in the parity cases (INV.5) | |
| INV.1 | Same-policy determinism: fresh = rebuild byte parity (objects, executables) | done | the head capture run (BUK_PARITY_CAPTURE, fresh builds) and the later compare run (TRX 8190e19a, 130/130) produced byte-identical objects, executables and LLVM texts for all 22 native parity cases plus the Std, import-fact and wire-closure cases; `T1.13 a rebuild keeps unchanged outputs` passes | |
| INV.2 | Public ABI, projection-owned symbols, `.bki` symbol facts unchanged | done | no `.bki` payload changes in any parity chain: 95 (t1-11), 21 (t1-7), 117 (t2-1), 23 (t3-13) payload keys equal their goldens at head; test `the stable symbol parity deltas replace only native outputs`; library bound functions keep `codeSymbol(key)` (R61) | KILL not triggered |
| INV.3 | Runtime unchanged: native suites, corpus run cases | done | E.1 run at 5f396471 content: whole corpus (run cases execute), borrow-matrix sample, `Category=Native`, `NativeSpine`; full-diagnostics comparison INV.4 | first head corpus run (b682e9a3) failed 13 (BKI101 on erased interface types, fixed f7d6c7e2); first Native run failed 1 (associated-constant instance key, fixed 5f396471) |
| INV.4 | Diagnostics unchanged | done | full-diagnostics comparison (R59; DIAG's INT dump patch applied uncommitted on both sides, `compare.py`): parent `68061041` (exp worktree) vs head f7d6c7e2 content: corpus 4756 cases in both, 0 changed; borrow-matrix sample (base seed efbff990) 3005 cases in both, 0 changed | complete documents incl. related spans and notes |
| INV.5 | Parity goldens: CS-NATIVE2 delta listed with rename-normalized proof | done (INT FP1) | deltas (R40; composed from a head capture by `.buk/symbols-diag/compose.py`, committed goldens untouched): `t4-6-over-t1-11` (48 objects, 16 executables, 44 LLVM texts; unchanged: 95 `.bki` payloads, 70 objects, 7 executables), `t4-6-over-t1-7` (5 Std objects; unchanged 21 `.bki`, 17 objects), `t4-6-over-t2-1` (61 objects, 27 executables; unchanged 117 `.bki`, 39 import-fact keys, 83 objects), `t4-6-over-t3-13` (31 objects, 14 executables; unchanged 23 `.bki`, 49 wire-closure keys, 9 objects, 3 executables). Proof: parent (68061041, exp worktree) vs head LLVM texts of all 22 native parity cases (raw and optimized, 44 texts) are identical after rename normalization (generated names renamed by first occurrence, literal linkage/COMDAT/alignment spelling normalized; `.buk/symbols-diag/llnorm.py`): 324 functions, 6 helpers, 9 async initializers, 59 literals (59 COMDAT lines) over the raw texts. New test `the stable symbol parity deltas replace only native outputs`. MIR StructuralFingerprint goldens (DeferPlan 122, ReclaimPlan 168, PrimitiveParity 50, SpecializationResidual 50, Materialization 1, SealedShape 2 rows fail at head, TRX 8d22810f): integration-only(FP1 re-capture, R8): the fingerprint covers the new `MirFunction.StableKey`, `MirFunctionApplication.StableKey` and `IdentityPackage` fields; otherwise unchanged MIR is evidenced by identical mirWork, zero full-diagnostics delta and rename-identical LLVM **Final combined disposition:** The one R90/R91 folded golden set and recomputing decided-delta proofs pass unchanged in phase 2; section 10 preserves all historical captures; Frozen combined owning selections 7,851/7,851 and 2,954/2,954; exact test names and TRXs in section 17; original member evidence remains historical ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | Q3/R40, R8 |
| T.1 | Module-insertion symbol test (fails at parent) | done | `NativeSymbolTests.inserting a declaration in one module renames nothing else` passes (TRX 8190e19a): every `__buk_` definition of the observed module keeps its name and body (dense LLVM value names normalized until MIRID lands), COFF symbol sets only grow, runs exit 42. Fails at the parent (the test itself needs the new API, so shown with the parent compiler on the same two programs, `.buk/symbols-probes/ins-{a,b}`): inserting `Inserted` into `Main` renames every function of the untouched `App.Zed` module (`buk_fn_4..7` → `buk_fn_5..8`, adapter `buk_callable_adapter_4_57` → `_5_57`) | |
| T.2 | Duplicate-symbol injection test | done | `two functions with one stable key fail with one deterministic invariant` (TRX 8190e19a) | |
| T.3 | Cross-package literal dedupe, exactmatch, runtime evidence | done | `a text literal of a library and its executable links as one exactmatch COMDAT` (TRX 8190e19a) | |
| T.4 | ELF `comdat any` | done | `literal COMDAT selection follows the target object format` emits the ELF object (`x86_64-unknown-linux-gnu`) and checks `comdat any`; Linux lane not run (packet) | |
| T.5 | Key parity with projection (Std) | done | `FunctionKeyParityTests` (20 Std libraries; TRX 8190e19a) | |
| RUN.1 | Focused run (`NativeSymbolTests`, `FunctionKeyParityTests`, `PlanEqualityTests`) | done | b682e9a3 content: TRX `.buk/test-results/ede081bb966948fd94d42e27f179ecda`, 580 executed, 580 passed (92 PlanEquality rows that failed at 4b053500 pass; R71) | g1 run (truncated) superseded; NativeSymbolTests bugs were test-source bugs (exit arithmetic, `usize` length) plus dense LLVM value names (`%local_N`, `%load_N`), normalized until MIRID's function-local renumbering lands at INT |
| T.6 | Migrate `FiniteScalarNativeTests` ~333, `NativeCollectionTests` ~991, `BackendTests` ~1084/~1372 | done | 4b053500 (regexes over `__buk_` names); pass in the Native group (E.1) | G1/G4/G5 (R60); G7 unchanged (struct type names, R41) |
| P.1 | mirWork unchanged (base 5,925,947) | done | `numeric-policy -Strict` at f7d6c7e2 content: mirWork 5,925,947 (distinct 1,102,345), 0 violations (`.buk/perf/np-symbols-head.json`) | key computation charges no work |
| P.2 | Time indicative: bsum (`llvm-emit`, `link-execute`, total) | done (indicative, R13) | cold `bukc build dogfood/bsum` (Std compiled from source, private caches, `BUK_HOST=0`), parent 68061041 vs head 5f396471, interleaved N=5 (`.buk/symbols-diag/ab.ps1`, `--report`): wall median 10,213 ms (9,966–11,238) vs 10,226 ms (9,907–11,559), +0.1%; `llvm-emit` (all units) 2,257 (2,248–2,446) vs 2,319 (2,283–2,584), +2.7%; `link-execute` (the COMDAT literal link cost, R41) 158 (124–284) vs 165 (137–273), +4%; ranges overlap in every column. 50k row not run (no 50k change mechanism here; the integration gate measures it) | hashing names adds string work inside `llvm-emit` |
| P.3 | Object size and allocation | done (indicative) | same runs: managed allocation median 2,998,033,952 vs 3,010,451,168 bytes (+0.4%); all published objects 279,779 vs 291,530 bytes (+4.2%), bsum root object 37,249 vs 47,986 (+10,737: 64-hex symbol names in the COFF string table and one COMDAT section per literal); executable 229,376 bytes, unchanged | the owner of the size cost is the R5 name width (`fn64`) and per-literal COMDAT sections; executables do not grow |
| D.1 | `compiler/llvm-backend.md` "Native symbol names"; architecture rows; test-affinity rule | done | 4b053500, 37331796 (program type keys); `status/compiler-architecture.json` rows for FunctionKeys, MirTypeKeys, NativeSymbols; `development/test-affinity.json` rule for `NativeSymbolTests.fs` | |
| H4 | AsyncAbiDigest renders runtime programs with `string`/%A | skipped-ruling(R69) | | NR1 debt on DIAG's %A allowlist; follow-up when the runtime program grammar changes; no anchor change |
| R.1 | Code-symbol rule: projection EmittedSymbols (every library bound function) unchanged; every other local function private `__buk_<pkg8>_<fn64>` | implemented-unverified | | one private-symbol owner; table checked whole (CGN010) |
| R56 | Every synthesized function has a key no user declaration produces; no valid program rejected by the duplicate check | done (no spelling change needed) | probes at b682e9a3 content (binder identical to the parent: acceptance cannot differ): r56a user `TryFrom` on a finite-scalar enum → SEM326 duplicate inherent member (the synthesized member is reserved); r56b user `Release`/`DischargeRemaining` on a struct owning `List[i32]` → builds, exit 42 (collection cleanup is owned by the builtin collection type, which no user declaration can extend); r56c `@derive(Eq)` plus a user inherent `Equals` → builds, exit 42 (derived members are keyed under their synthesized conformance, `<conformance>/member/Equals`, inherent ones under the type); default-noop witnesses exist only where the conformance lacks the member. Whole corpus and borrow-matrix sample: no CGN010 (row E.1) | probes under `.buk/symbols-probes` (ignored) |
| E.1 | READY evidence: corpus, native suites, link/`LinkReceiptTests`, `PerfParity`, `Slice=architecture`, primitive inventory, `check` | done | 5f396471 content: TRX `.buk/test-results/3cc9aa6b29b94130abe99644f1b7c7a8`, 6876 executed, 6876 passed, harness test evidence issued (`Category=Corpus`, `BorrowMatrixSample` seed efbff990, `Native`, `NativeSpine`, `Slice=architecture`, `CompilerPrimitiveInventoryTests`, `FactProducerGateTests`, every `~Link` class incl. `LinkReceiptTests`, native parity chains `NativeOutputParityTests`/`InterfaceRequestTests`/`ImportFactsTests`/`WireClosureParityTests` with the T4.6 deltas, `NativeSymbolTests`, `FunctionKeyParityTests`, `PlanEqualityTests`, `NativeGenericTests`); `pwsh ./tools/buk.ps1 check` PASS. MIR fingerprint `PerfParity` classes: integration-only(FP1), INV.5 | no full suite (brief) |
| RV1.F1 | Review r1 F1 (R85): every keyed helper named by its whole cache identity | done | 6572314c: erased thunks by interface stable key (`UncheckedMir.StableInterfaceKeys`, an invariant failure without one) and implementing type key, the cache key `(TypeId, InterfaceId)`; audit of every `keyedHelperName` call: callable and async-callable adapters `(FunctionId, TypeId)` → target key + callable type key, structured event discharge `TypeId` → event type key, reclaim routines component → sorted member type keys (components are disjoint), runtime host `FunctionId` → function key; corpus `run/views/erased-two-interfaces-one-inherent-method.buk` (exit 42; at c4ab663a it failed `LLVM002 native symbol '__buk_helper_…' is already defined`, review r1 reproduction) passes in E.2; `llvm-backend.md` corrected | the parity chains contain no erased-interface case: no t4-6 delta changed (chains pass, E.2) |
| RV1.F2 | Review r1 F2: a user function named `closure_at_<n>`/`defer_at_<n>` equals a closure/defer key (CGN010) | done (INT) | ruling R85 option (a): **landing dependency**, SYMBOLS lands only with or after SYNTAX's ID1 nested `closure`/`defer` steps (R55); stated in `llvm-backend.md` (residual bullet) **Final combined disposition:** SYNTAX ID1/C4 is merged; NativeSymbolTests insertion oracle includes a closure, defer and generative RuntimeHost application, and the former-name collision fixture builds and runs; Frozen combined owning selections 7,851/7,851 and 2,954/2,954; exact test names and TRXs in section 17; original member evidence remains historical ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | INT merges SYNTAX before or with SYMBOLS and adds the regression (user functions named like the old closure/defer names at the offsets of real ones, build and run) on the combined tree |
| RV1.F3 | Review r1 F3: closures, defers and generative domains still move with edits in modules before them | done (INT) | 6572314c: `llvm-backend.md` "Residual until ID1 and C4" states it; the no-offset claim narrowed **Final combined disposition:** SYNTAX ID1/C4 is merged; NativeSymbolTests insertion oracle includes a closure, defer and generative RuntimeHost application, and the former-name collision fixture builds and runs; Frozen combined owning selections 7,851/7,851 and 2,954/2,954; exact test names and TRXs in section 17; original member evidence remains historical ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | INT extends `inserting a declaration in one module renames nothing else` with a closure, a defer and a generative application (`RuntimeHost.Run`) in the observed module after the edit |
| RV1.F4 | Review r1 F4: insertion test covers per-site helpers and repeat constants | done | 6572314c: Zed (after the edit) gains a 70-element repeat constant; a second observed module `App.Abel` (`src/abel.buk`, before `main.buk` in package space, so its closure offsets stay put until ID1) gains a capturing closure and an 80-element repeat; the inserted function adds a capturing closure and a 66-element repeat; the test asserts the owner-named repeat globals exist and compares helper globals' bodies too; passes in E.2 | repeats of 64 elements or fewer are stored inline (`repeatAggregateLimit`), so the test uses larger ones |
| RV1.F5 | Review r1 F5: key parity per FunctionId and HIR key injectivity | done | 6572314c: `FunctionKeyParityTests` compares, for every bound function that is not a C export, `codeSymbol(HIR key)` with projection's emitted symbol of the same FunctionId (`CompilerSession.PublicProjectionSymbols`, a query over the one public projection pipeline `ProjectPublic`), and asserts `FunctionKeys.localKeys` is injective; 20 Std libraries pass in E.2 | Std.IO binds no function (re-exports only) |
| RV1.F6 | Review r1 F6: materialization keys, uncharged catalog rebuilds, `LlvmState.fs` header | done | 6572314c: materialization keeps `FunctionKeys.instance` over its own growing catalog's walker, reason recorded at the site (`MirTypeKeys` follows `MirMaterialization` in compile order because `ofProgram` builds its catalog with materialization's builder; the catalog's own `StableTypeKeys` memo is the resolver there); `LlvmState.fs` header names `HelperNaming`, `siteHelperName`/`keyedHelperName`, `literalConstant`, `addUnique*` | **For MIRQ / PERF-PARALLEL costing:** `MirTypeKeys.ofProgram` rebuilds the structural substitution catalog with work sink `ignore`, once in MIR lowering and once per codegen unit (lazily, on the first type-keyed helper): real compute the work meter does not charge. Pre-existing, listed only: a function name over 240 characters fails `CMP001 … BKI101 invalid stable key` at parent and head (StableKey/binder owner) |
| E.2 | Evidence after the r1 fixes | done | 6572314c content: READY selection TRX `.buk/test-results/731a309d7e2d4c83aff2e2b0ca955d5e`, 6877 executed, 6877 passed (E.1's selection + the new corpus case); focused `NativeSymbolTests`/`FunctionKeyParityTests`/`PerfParity`/native parity chains TRX `f639b2d27b0d451b8d4abac2cf65493c`: all pass except the 393 MIR StructuralFingerprint goldens that fail by design (integration-only FP1, R8; same 393 as at c4ab663a); `check` PASS | |
