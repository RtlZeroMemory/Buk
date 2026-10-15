# INLINE-CAPSULE-001: inlinable bodies for non-generic functions across packages

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (projection format and verification, hostile decoding, source-free transport, LLVM linkage) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; BKI-ENCODING-001 (entry gate E4: the canonical capsule encoding and hash); CAPSULE-PRIVATE-DISPATCH-001 (landed: capsule closures and owner references); GENERIC-EFFECT-001 (lane order only, the R1 writer A chain) |
| Unblocks | STD-CORE-001 M4 (Kernel hot paths called from other packages, and their MEAS rows); STD-COLLECTIONS-001 M1 (the STR gate that the HashMap lookup loop calls no `DefaultHasher.WriteU64` symbol); every SB15 thin generic shell whose small non-generic core is called from a consumer's instantiation |
| Decisions | SB15; CP2, CP3, CP5, CP6, OC14; MR5; SR3, SR13; LTO/PGO stay parked ([slices README](README.md), "Parked or frozen"); this slice's design gate, a `proposed` entry that adds attribute vocabulary; its recommended default is approved by the owner, 2026-10-15 (plan §4) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3); stdlib-core before that |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

A non-generic function marked `@inlinable` ships its verified body in its
package's `.bki` as an executable capsule. A dependent package compiles its
direct calls against that body, so LLVM can inline them at O2. The producer's
native symbol stays the function's one identity.

This is not LTO. There is no bitcode, no link-time optimization and no
whole-program step; LTO and PGO stay parked. It is the
[LLVM strategy](../../optimization/llvm-strategy.md)'s "authenticated lazy
implementation companion", built from the existing verified capsule format.

## Why now

There is no cross-package inlining today:
- Only generic templates get capsules. `ProjectionClosure.projectBoundModule`
  builds a capsule for each template it reaches and publishes the public
  roots; a non-generic function never has one.
- A consumer reaches every non-generic function of another package through
  its native symbol. `ImportedDeclarations.prepare` turns a contract with no
  capsule and a `CodeSymbol` into an `ImportedFunction`, and
  `LlvmDeclarations.declareFunctions` declares it without a body. The symbol
  is `ProjectionIdentity.codeSymbol` of the declaration key.
- The same holds for a private non-generic helper that a generic capsule
  calls: it travels as a private declaration with its `CodeSymbol`, and the
  consumer's instantiation calls the producer's object.
- `src/` contains no `available_externally`, `alwaysinline`, `inlinehint`,
  `linkonce_odr`, LTO or bitcode companion. The compiler report's F23 found
  this.

The rewrite moves hot paths into Buk across package boundaries:
- SR13's `DefaultHasher.WriteU64` is a few operations in Kernel. A
  `HashMap[u64, V]` instantiated in a consumer, or a hash callback in Std.Memory's
  non-generic table core, calls it once per key.
- The Buk-bodied StringView members and the integer text cores (STD-CORE-001
  M4) are called from every package.
- SB15 makes generic Std code a thin shell over non-generic cores. The shell
  is instantiated in the consumer and calls the core through the producer's
  symbol.

Each such call is an opaque external call: no inlining, no constant
propagation, no loop optimization across it. STD-CORE-001 M4's MEAS rows and
STD-COLLECTIONS-001 M1's STR gate cannot hold without this slice.

## Design gate

Three choices are open. The slice records them as one `proposed` decision with
the recommended defaults below. G1 adds attribute vocabulary, so the owner
ratifies it before implementation starts.

| # | Choice | Options | Recommended default |
| --- | --- | --- | --- |
| G1 | What makes a body inlinable | (a) an explicit `@inlinable` attribute; (b) a fixed size rule: every exported non-generic body below a node count ships automatically | (a). The author decides which bodies become part of the bundle's executable surface, and review sees it. A size rule would make bundle content and consumer compile work change silently when an edit moves a body across the threshold, and its constant would need tuning. Size stays visible through SB15's per-capsule size report (STD-LINT-001) and the numeric-policy imported-bytes record; there is no compiler size cap. |
| G2 | How a consumer emits the body | (a) an `available_externally` definition under the producer's symbol; (b) a private copy (`buk_fn_<id>`), the route generic instantiations use | (a). One LLVM function per identity: inlined calls use the body, other calls and address uses resolve to the producer's object at link time, and LLVM drops the definition after optimization. Under `baseline`, the CLI default, nothing is duplicated. The definition and the producer's object come from one verified body: the capsule hash binds the body, and one library receipt binds the bundle and its object. (b) needs no cross-object equivalence, but it duplicates every un-inlined body in every consumer object and splits call identity from address identity. |
| G3 | Private callees | (a) a non-exported `@inlinable` function ships inside the closure of a published capsule that reaches it; (b) only exported functions may be `@inlinable` | (a). A small private helper is inlinable without becoming public API. A private helper without the attribute stays a private declaration called through its symbol, as today. |

## Scope

1. **Attribute and admission** (`src/Buk.Semantics/Binding/DeclarationContracts.fs`
   `functionAttributeProblems`; the declaration contract checks).
   - `@inlinable` is admitted on a body-bearing, non-generic function or
     method, of any visibility, whose published execution is Direct.
   - It is a located SEM diagnostic on: a generic function, a member of a
     generic type and an interface default (they already ship capsules); an
     `extern`, a bodyless trusted or compiler-primitive declaration; a
     Suspending or Selectable function; a `@export(.C)` function.
   - `language/syntax.md`'s structural attribute vocabulary gains
     `inlinable`.
2. **Producer** (`src/Buk.Semantics/Projection/ProjectionClosure.fs`
   `projectBoundModule`; `ProjectionGenericBody.fs`;
   `ProjectionDeclarations.fs` `projectValues`; `ProjectionCompanions.fs`).
   - An exported `@inlinable` function is a capsule root beside
     `publicGenericRoots`. Its root definition is compiled from
     `hirProgram.Bodies`; `ProjectionGenericBody.genericHirBody` already
     encodes any `HirBody`, and a non-generic definition has no generic
     parameters.
   - `closeCapsule` adds a reached non-exported `@inlinable` function as a
     further definition, for inline roots and for generic capsules alike (G3).
     Every other reached private function stays a private declaration with its
     `CodeSymbol`.
   - The declaration names both the capsule and its native symbol.
     `projectValues` keeps `CodeSymbol` for an inlinable declaration; it still
     clears it for a generic one.
   - The capsule is stored in the existing executable-capsule section class
     (`generics/<hash>` today) in the BKI-ENCODING-001 encoding. Its identity is
     the hash of its canonical bytes (`ProjectionCompanions.rehashGenericCapsule`);
     its `BodyKey` carries the body hash. The field
     `DeclarationContract.GenericCapsule` now covers both kinds; renaming it
     `Capsule` in the same edit is allowed.
3. **Identity.**
   - `ProjectionCompanions.publicContractHash` already blanks the capsule
     reference and `CodeSymbol`. Adding or removing `@inlinable`, and editing an
     inlinable body, therefore leave PublicContractHash unchanged, and
     dependents do not rebind.
   - `ProjectionApiDiff.semanticDiff` reports adding or removing an inline body
     as its own change label (`inline-body`), not as a signature change.
4. **Verification** (`ProjectionIndexVerify.fs`, `ProjectionConformanceVerify.fs`,
   `ProjectionGenericVerify.fs`, `ProjectionBundle.fs`). The invariants that
   forbid a callable with both a capsule and a native symbol are relaxed only
   for a non-generic, Direct, body-bearing function that is not a C export:
   - the "generic callable has a native symbol" check in the semantic index;
   - `ProjectionConformanceVerify.genericDefinitionMatchesDeclaration`, which
     matches only declarations without a symbol (BKI229);
   - the symbol rule stays: the symbol must be `codeSymbol` of the declaration
     key.

   The capsule then takes the generic route: `ProjectionBundle.loadGeneric`,
   `verifyAdmittedCapsule`, `loadGenericSection` (hash check, BKI304) and
   `ProjectionGenericVerify.verifyCapsuleIndexed`, whose `verifyCapsuleCore`
   checks closure, relations, contracts, unsafe evidence and ownership
   (BKI243). A capsule that names another package's declaration is refused
   (CP6).
5. **Consumer** (`src/Buk.Compiler/SourceFreeDependencies.fs`;
   `src/Buk.Semantics/Imports/ImportedDeclarations.fs`, `ImportedGenericHir.fs`;
   `ProjectionRehydration.fs`).
   - CP5 selection loads the capsule of an inlinable declaration that a body
     calls directly, once per session, on the same lazy and charged route as
     generic capsules. Binding-only and editor requests never load it.
   - `ImportedDeclarations.prepare` binds the imported function to its
     rehydrated body, and `ImportedDeclarations.selectDefinition` requires the
     selected definition to equal the authenticated declaration (BKI229).
   - The body passes ordinary HIR verification and the whole MIR spine in the
     consumer, as an instantiated generic body does.
   - The copy keeps the declaration's projected contract: parameter passing,
     exit plan, effects and relations come from the declaration, never from
     facts re-derived from the body. Its LLVM type therefore equals the
     external declaration's.
   - Profiles without an IR pass pipeline (`baseline`, `development`) load no
     inline capsule and declare the function without a body. G2 makes this
     equivalent, and it keeps default builds from paying for the bodies.
6. **Backend** (`src/Buk.Codegen/CodegenModel.fs`;
   `src/Buk.Backend.Llvm/LlvmDeclarations.fs` `declareFunctions`).
   - The codegen unit records each inline copy with the producer's
     `CodeSymbol`.
   - `declareFunctions` defines it under that symbol with
     `available_externally` linkage, where it declares a bodyless import
     today. Calls and address uses name that one function.
   - This is the first use of that linkage. `compiler/llvm-backend.md` records
     the rule: only an authenticated, verified inline capsule produces it.
7. **Interactions.**
   - A body that calls an extern compiles the call into the consumer's
     object. The producer's native closure is already in the consumer's link,
     and the capsule's unsafe evidence is verified as for generic capsules.
   - A Panic in an inlined body reports the producer's site, by the rule
     PANIC-REPORT-001 sets for generic capsule bodies.
   - TEST-POINTS-001's points in an inlinable body lower by the consumer's
     build mode, which is the same graph-wide mode the producer used.
8. **Incremental rebuild effects** (`compiler/incremental-compilation.md`).
   - Today every dependent library product and executable receipt already
     rebuilds on any producer source edit: `LibraryCompilationMemo.key` embeds
     each dependency's key, and `executableKey` binds every loaded bundle's
     section bytes. Inline capsules add no invalidation edge and no cache
     channel.
   - The designed early cutoff, where only codegen units that record an
     imported body become stale, treats the inline capsule hash exactly as a
     generic capsule hash. The document says so.

## Out of scope

- LTO, ThinLTO, PGO, bitcode companions and link-time inlining (parked).
- Inlining Suspending functions; their async companions stay as they are.
- Inlining through erased dispatch or callable values; only direct calls,
  including statically dispatched interface calls, use the body.
- A compiler size cap or an automatic size rule (G1).
- CTFE companions (Era 2). They are expected to reuse this capsule format; this
  slice implements no compile-time execution.
- Marking Std functions `@inlinable`; the consuming milestones do that (Std
  use).

## Acceptance

1. **Admission.** `@inlinable` binds on a non-generic exported function, a
   non-generic method of a non-generic type, a non-generic conformance member
   and a private function. Each refused shape of Scope item 1 is a located SEM
   diagnostic.
2. **Inlining (STR).** A consumer package's O2 loop that calls an inlinable
   producer function contains no call to the producer's symbol, and the
   function body appears inlined. The same call to a function without the
   attribute stays an external call. This holds for:
   - a direct call;
   - a statically dispatched interface call from a generic body instantiated in
     the consumer;
   - a call from a generic capsule body to a private `@inlinable` helper (G3).
3. **Baseline.** Under `baseline` the consumer loads no inline capsule, its
   LLVM IR contains no `available_externally` definition, and the call is
   external.
4. **Identity.** The producer's object exports the symbol unchanged. A consumer
   that takes the function's address and calls it indirectly gets the
   producer's symbol. Results, failures and the Panic exit status are equal
   with and without inlining, and so is the Panic location once
   PANIC-REPORT-001 has landed.
5. **Contract hash.** Adding `@inlinable`, removing it and editing an inlinable
   body leave PublicContractHash unchanged and change the capsule hash.
   API diff reports `inline-body` when the attribute is added or removed.
6. **Rebuild.** After an inlinable body edit, a dependent's object changes and
   its program's behavior follows the new body, in one build. The dependent's
   semantic-service public projection cuts off (no rebind).
7. **Source-free parity.** A consumer compiled against producer source and
   against the `.bki` alone, in a fresh process with the source deleted, emits
   identical LLVM IR for the call sites and the `available_externally`
   definitions.
8. **Hostile bundles.** Each is refused with its exact diagnostic:
   - changed capsule bytes without re-signing (BKI304);
   - a re-signed capsule whose body breaks the declaration's contract: it
     allocates under `noalloc`, may panic under `no_panic`, returns a wider
     relation than projected, or changes the failure type (BKI229);
   - a declaration naming both a capsule and a symbol while generic,
     Suspending, a C export or bodyless;
   - a declaration whose capsule section is missing, or whose capsule root
     names another declaration;
   - an inline capsule for another package's declaration (BKI243).
9. **Owner text.** `compiler/projection-interface.md` says that a bundle carries
   the capsules of the generics and the inlinable functions its package
   declares, and states the relaxed symbol rule.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR fail | `tests/corpus/fail/inline/*.buk`: refused shapes (acceptance 1) | both |
| T2 | STR | O2 IR of consumer loops: direct, statically dispatched and generic-capsule-to-private-helper calls; non-inlinable control (acceptance 2) | both |
| T3 | STR | `baseline` consumer IR and objects (acceptance 3) | both |
| T4 | NAT | address use, results, failures and Panic status and location with and without inlining (acceptance 4) | both |
| T5 | UNIT | PublicContractHash and capsule hash across attribute and body edits; API diff label (acceptance 5) | both |
| T6 | UNIT | rebuild after a body edit: dependent object changes, public projection cuts off (acceptance 6) | both |
| T7 | SF | source-present against `.bki`-only consumer IR, fresh process, source deleted (acceptance 7) | both |
| T8 | UNIT | hostile bundles through `CapsuleChains.rewriteSigned`, so only semantic verification can refuse (acceptance 8) | both |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

- **STD-CORE-001 M4** marks the small non-generic Kernel cores that other
  packages call in loops: `DefaultHasher.WriteU64` and `Finish` (declared in
  M3), and the cores its MEAS rows name, such as the UTF-8 decoding step. The
  list is part of M4's signature table, and STD-LINT-001's per-capsule size
  report covers them.
- **STD-COLLECTIONS-001 M1** marks the small helpers of the SwissTable core and
  adds the STR row: the O2 lookup loop of `HashMap[u64, V]`, instantiated in a
  consumer package, contains no call to `DefaultHasher.WriteU64`'s symbol.

## Adoption list

None. No Std stand-in exists for this feature today.

## Documents and ledgers to update

- `compiler/projection-interface.md`: inline capsules, CP6 ownership for them
  and the relaxed native-symbol rule.
- `compiler/incremental-compilation.md`: the inline capsule hash in the
  imported-body identity.
- `compiler/llvm-backend.md`: `available_externally` and its one admitted
  producer.
- `optimization/llvm-strategy.md`: the implementation companion is realized by
  verified capsules, not bitcode; LTO and PGO stay later.
- `language/syntax.md`: the `inlinable` attribute.
- `compiler/diagnostics.md`: the new SEM identities.
- `development/decision-log.md`: the gate's entry and its disposition.
- `status/language-capabilities.json`: evidence rows on `lang.projection-core`;
  no state change.
- `status/compiler-architecture.json`, if files are added.
- `development/test-affinity.json`: rules for the new test files.

## Flagship use

None directly. `dogfood/bsum` builds with the default `baseline` profile, which
loads no inline capsule (acceptance 3). Its first effect is through
STD-CORE-001 M4's Kernel text cores in optimized builds.
