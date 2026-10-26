# Requests from writer `meta` (W5)

Each request names the target file and section, the exact change and the reason. Decisions cited are in
`.wave/decisions/meta.md` (D-170–D-183) until merged. design/08-interp-meta.md is normative for every rule restated
here; until a request lands, design/08 and the decision rows win (D-101).

## To `types` (design/03, design/01, design/04)

**RQ-meta-1. design/03 §4.6, taint (NEW-R03-12, D-176).** Replace item 2 ("Taint") with:
> Taint is two bits, `target` and `options`, carried by every `EvalResult` and every interned constant (`V` entry).
> There are no per-value shadow bits inside an evaluation: a result's bits are the union over its read-set. Target
> sources: every `build.Target` read, every layout query (`meta.SizeOf`, `AlignOf`, `OffsetOf`, and every
> compile-time fold of `TypeQuery`), and `CpuHas` answered at compile time. Options sources: every `build.Options`
> read and `build.Mode`. A `Const` read contributes the read constant's bits. Constructed declarations and splice
> outputs carry the bits of the evaluation that produced them (`GenDecl.taint`, design/08 §4.5). Enforcement is
> unchanged (ZK0640, D-46).

Also add to `EvalResult` (03 §4.6 struct) the field `unsafe_reached: UnsafeReach` (`None | Trusted | User`, D-174),
and to the `V` payload "its two taint bits and its `unsafe_reached` class (2 bits)". Why: design/08 §7.8 moved to this
model; 03 and 08 must state it identically.

**RQ-meta-2. design/03 §4.1 and §3.2, the generated-declarations layer (NEW-R03-15, D-178).**
- `DeclKind::Struct { view: bool, constructed: bool }` and `DeclKind::Enum { view: bool, constructed: bool }`.
  `constructed` is true for `struct N[…] = $(e)` / `enum N[…] = $(e)` (D-171); such a declaration has no members in
  `DeclTable`. Add `DeclTable.constructed: Vec<DeclId>` beside `splices`.
- Add the S3 query `GenDecls(module, target)` to §3.1/§3.2, produced by `sig` from `EvalResult`s: `{ decls:
  IndexVec<GenDeclId, GenDecl>, by_name, members_of: Map<DeclId, MemberRange> }` (the `GenDecl` struct is in
  design/08 §4.5), keyed by the module's `header_hash`, the result hashes of its splice and construct evaluations and
  the evaluator version. `DeclTable` stays syntax-only (INV-RES-1 unchanged).
- Name resolution order in §4.2: module scope = `DeclTable.by_name` ∪ `GenDecls.by_name`; a lookup that misses
  `DeclTable` demands `GenDecls(M)` (all splices and constructors of `M` together); a clash is ZK0651.
- A source signature of `M` that names a generated declaration of `M` whose evaluation reads that signature is a
  query cycle (ZK0631), with the path in the message.
- `EvalPurpose` gains `Construct`. Derive bounds (D-173) are an S3 pure function in `sig`/`coherence`, not an
  evaluation: S2 reserves `DeriveHead` with bounds pending; S3 reduces `FieldType: I` for each non-skipped field
  through the conformance index, coinductively for the head itself; ZK0654 when no conformance discharges an
  obligation. Index rule 3 of §4.1 should say "bounds pending" instead of implying the head is complete at S2.
- `api` for generated items (§4.7): exported generated declarations and constructed types enter `api` exactly like
  source items: `ItemRef` by name, payload from the materialized header, hash over content only (never the
  generator's identity). The `tooling` section carries their origin (generator `ItemRef`, site, input hashes).

**RQ-meta-3. design/03 §4.7, `.zki` (NEW-R03-5, D-175, D-177).**
- **Section kind 6, `collect`.** Per (module, target): entries sorted by (registry type key, item key). Each entry:
  `registry: ItemRefEnc` (the type `R`), `item: ItemRefEnc` (the registrant), `kind: u8` (DeclKind tag: func, struct,
  enum, const), `payload: Option<ConstEnc>` (for `@register(r)`), `payload_hash: Hash128`. After the entries, a
  sub-hash table: one `(registry ItemRefEnc, Hash128)` per distinct registry type in the module, over that type's
  entries. The section has its own key tag and is included in `assembly_key`; `assemble` takes 6 sections. A
  registration changes no `api` hash; a registrant's body edit changes nothing in the section.
- `@register(R)` / `@register(r)` is indexed at S2 as an attribute (syntax only); the registry type is resolved and
  the payload evaluated at S3. Registrants must be exported (ZK0661, reported by RES at S3). Splice outputs may not
  register (ZK0661).
- **Closure check for `meta.Collect`.** The scope is the dependency closure of the demanding package (the package of
  the `EvalSite`); the driver supplies, per package in the closure, the module sub-hashes for `R`, and the closure's
  package-set hash. ZK0660 is the cycle a signature-demanded collection forms with a registrant module that depends
  on the collecting module.
- **Shape hash (D-175).** For each exported type, store `shape_hash` = BLAKE3 over the `header_hash` of every member
  in declaration order, private members included, **beside** the `api` entry and excluded from the module interface
  hash, so E5a's "0 importer bodies" holds while evaluations that read a shape re-run. Also expose per-type `props`
  and `layout` hashes for evaluation read-sets (this overlaps NEW-R03-14).
- E13 / DEL-RES-M5-1: keep "registry splices" (module-local `meta.Module().Decls().WithAttribute`) and add collectors
  and their `collect` section to DEL-RES-M5-1.

**RQ-meta-4. design/01-driver-query-cache.md §3 query table, row `Eval` (R8-2, D-175, D-177).** Replace the reads
column with: "callee closure MIR hashes; reflection answers with their hashes: shapes (all members, private
included), resolved field types, layouts per target, type properties, attribute lists, conformance answers (present
or absent), module declaration lists, signatures read; `collect` sub-hashes of the demanding package's closure;
options and target read; `EmbeddedBytes` read; constants read; evaluator version (08 §4.6)". Add a row `GenDecls`
(S3, module, from splice and construct `Eval`s, D-178) and add `collect` to the `ModuleInterface` sections. Add
REQ-DRV-E13b beside REQ-DRV-E13: "registration added for `R`: only collections of `R` whose scope contains it
re-run; unchanged output stops invalidation". Why: MW-16's `meta.SizeOf` hole was that `Eval` did not record
`Layout`.

**RQ-meta-5. design/04-types-hir.md.**
- §4 HIR line `Quote { fragment: QuoteId, holes: ListRange<ExprId> }, // meta.Code (M5)`: the milestone is **M4**
  (D-57); the type is `meta.Expr[T]` for `quote(e)` and `meta.Code` for the item, member and arm forms (D-172).
- S4 checks every `quote` once, at the quote, as a generic body whose parameters are its holes and `meta.Self`
  (design/08 §7.10 has the hole table: expression, element-list, statement-list (applied), type, field, name, case,
  binder, code and constant holes; what each assumes). It sets `QuoteTemplate.defers` when a `meta.Name` is used as a
  reference or an expression of unknown type is spliced. An operation that needs a bound the hole's type does not
  carry is ZK0657 (INT block, emitted by TYP). A quote reference to a non-exported declaration is ZK0656.
- Compile-time-only types (D-170): a function whose declared signature mentions a `meta.*` handle type is
  compile-time-only; a run-time body that calls one or names such a type is ZK0627 (INT block, emitted by TYP at S4).
- Constructed declarations' `TypeDef` is produced from `GenDecls` (RQ-meta-2); `@derive` heads on them follow D-173.

## To `syntax` (design/02, 03-language)

**RQ-meta-6. design/02 §4.4 grammar (D-171, D-172).**
- `StructDecl = [ "export" ] [ "view" ] "struct" Name [ GenericParams ] ( BraceList<Member> | "=" "$(" Expr ")" ) .`
  and the same alternative for `EnumDecl`.
- `QuoteExpr = "quote" ( "(" Expr ")" | "{" Seps [ Item { T Seps Item } Seps ] "}" | "struct" BraceList<Member> |
  "enum" BraceList<EnumMember> | "match" ArmList ) .`
- A22 (`$(…)` meanings) gains: inside a member quote, a `$(…)` in member position splices a member list; in a pattern
  inside `quote match`, `.$(c)` is a case hole and `$(n)` a binder hole; `$(e)(args)` is an applied hole (expression
  or, in statement position, one statement per element); in an array literal's element list, `$(xs)` splices
  elements; a `test` name may be a constant hole. All remain legal only inside `quote` (ZK0024), except the type
  splice and the new `= $(…)` declaration form.
- Parse-node kinds: `ConstructedDecl` (or a flag on `StructDecl`/`EnumDecl`), `MemberQuote`, `ArmQuote`,
  `AppliedSplice`.
- My examples use a typed allocator parameter `in alloc: meta.EvalArena` (D-292's typed `AllocParam`). If D-292's
  spelling differs, tell me and I will respell.
- 03-language: mention constructed declarations in the declaration list and the five quote forms where `quote` is
  described. No keyword is added (36/36 unchanged).

## To `std` (design/12, 10-stdlib)

**RQ-meta-7. design/12 §3.2–§3.3, §4.4.**
- Language attributes list (§3.2, "Language-defined things are not lang items"): add `@register` and the
  `@deriver(F, skip: A)` form; `@oracle_shim` (also A14).
- Compile-time handles (same list): `meta.Type`, `meta.Decl`, `meta.Code` plus `meta.Expr[T]`, `meta.TypeOf[B]`,
  `meta.FieldOf[B]`, `meta.Name`, `meta.Entry[R]`, `meta.Site`, `meta.Self`, `meta.EvalArena`. They are
  compile-time-only types (D-170), not lang items.
- I23 `MetaQuery`: its description "pure read" becomes "a pure read of S3 facts, the target, options, declared
  inputs or `collect` sections, or one of the evaluation-local operations `Log`, `Freeze` and `Site`". New `MetaOp`
  selectors (no new identity): `Shape`, `FieldType`, `Layout`, `Props`, `Attrs`, `Conf`, `As`, `AsFunc`, `Apply`,
  `ModDecls`, `Collect`, `Log`, `Freeze`, `Site`. The intrinsic count stays 25 of 25.
- `std/meta` contents: the frozen 1.0 list of design/08 §9.1 (D-182), including `meta.Arena`, `meta.Freeze`,
  `meta.AllOf`/`AnyOf`, `meta.Collect`, `meta.Log`, `meta.Apply`, `meta.SizeOf`/`AlignOf`/`OffsetOf`.
- Std derivers in 1.0: `Eq`, `Hash`, `Ordered`, `Copy`, `Debug`, `Default`, `json.Serialize`, `json.Deserialize`,
  with `@deriver(…, skip: …)` on each interface: `Eq`, `Hash` and `Ordered` share `eq.Skip`; `Debug` uses
  `debug.Skip`. Please place the attribute structs: my text spells them `eq.Skip` and `debug.Skip`, which needs Std
  modules (or prelude qualifiers) `eq` and `debug` in `std/core`. If you choose other paths, tell me and I will
  respell.

## To `build` (09-modules-build)

**RQ-meta-8. 09 §9.5 and §9.7 (M-8, D-179).**
- Manifest key `[comptime] steps = <int>` (default 2×10⁸): the per-package clean-build budget of compile-time steps;
  shown by `zaken tree` and the registry beside the package's recorded cold steps.
- §9.7: the build program reads files only through `embed` under the manifest's roots, and every path it passes to
  an action must lie under a declared root (`[native]` sources, headers, `embed`); ZK0623 otherwise.
- R8 budget input: compile-time interpretation is ≤ 5% of T3's CPU and ≤ 1.3% of T4's on the R8-5 workspace (E,
  design/08 §7.14); T3/T4 must be measured with the workspace's comptime load and its generated lines.

## To `testing` (design/13)

**RQ-meta-9. design/13 §7.4 E-suite and corpus families (R8-2, D-175, D-177, D-179).**
- **E5a** gains two required fixtures (design/08 §7.9): stale `Eq` (private field added to a `@derive(Eq)` type:
  evaluations 1, bodies 1, importer bodies 0) and stale `meta.SizeOf` (private field added to a type whose size an
  importer's private constant reads: evaluations 1, importer bodies ≤ readers of the constant). Invariant text:
  "0 importer bodies except readers of evaluations whose read-set contains the type's shape or layout hash; objects ≤
  partitions that read the type's `layout` hash".
- **E11** also covers a constructor body (a constructed declaration).
- **E13b (new):** "Registration added for `R` in any package of the closure: only collections of `R` whose scope
  contains it re-run; bodies ≤ the new declaration plus readers of the collector's output" (the trace in design/08
  §7.15: 1 evaluation, 2 bodies, ≤ 2 objects). Gated from M5.
- **R8-5 workspace comptime load** (per 100K source lines): 1,000 types with `@derive(Eq, Hash, Debug)`, 10
  schema-driven module splices, 20 constructed declarations, two body-demanded 64K-entry table builders (design/08
  §7.14).
- Corpus families: `comptime/unsafe/`, `comptime/budget/package/`, `meta/construct/`, `meta/collect/` (with
  `trace/`), `meta/quote/typed/`, `meta/derive/bounds/`, `meta/derive/skip/`, the enum-shape matrix for every Std
  deriver, `incr/e5a/`.

## To `tooling` (design/11, 13-agent-tooling)

**RQ-meta-10. design/11 §4.4 ZK0600–ZK0699 row.** Codes fixed by design/08, 23 of 25: ZK0610 format hole or spec;
ZK0620 operation refused at compile time; ZK0621 compile-time evaluation reached undefined behaviour in `unsafe` code
(oracle verification, D-174; this replaces the old "unsafe in an untrusted package" meaning, which was never shipped);
ZK0622 constant whose type needs drop; ZK0623 input outside a declared root; ZK0624 evaluation over budget; ZK0625
package over budget; ZK0626 compile-time evaluation failed or panicked; ZK0627 compile-time-only type or function at
run time; ZK0630 upstream rule; ZK0631 evaluation cycle; ZK0632 shape query on an opaque generic parameter; ZK0640
tainted value in an exported position; ZK0650 derive output does not match its head; ZK0651 generated name clash;
ZK0652 invalid generated identifier; ZK0653 hole does not fit (owner, landing `Self`, unresolved deferred
reference); ZK0654 derive bound cannot be discharged; ZK0655 constructed declaration's value is not a member list of
its kind; ZK0656 quote references a non-exported declaration; ZK0657 operation needs a bound the hole does not carry;
ZK0660 collection cycle; ZK0661 invalid registrant.

**RQ-meta-11. design/11 §4 (origin) and 13-agent-tooling (D-180).**
- `OriginFrame`s for generated code: first the quote node's span in the generator source, then the hole that
  supplied the value, then the generator's call path, then the generation site (`@derive`, splice or constructed
  declaration). INV-DIAG-11 covers constructed declarations too.
- `zaken expand <item>` gains `--log` and `--debug` and prints the read-set in words, steps and the
  `unsafe_reached` class; `zaken query comptime [--cold]`; `zaken build --comptime-log <pattern>`; the DAP front end
  `zaken_driver::dap`. `zaken query effects` (D-88) answers "reaches unsafe" for evaluation sites from the class.
  13-agent-tooling §13.4 (the `expand Item` row at :139) and the D-70 list should name these flags.

## To `process` (16-roadmap, design/14)

**RQ-meta-12. 16 §16.2 Phase 3 and 4, design/14 §4.**
- Phase 3 (M4): "minimal reflection and **typed** `quote`; field-derived derive bounds; Std derivers `Eq`, `Hash`,
  `Ordered`, `Copy`, `Debug`, `Default`".
- Phase 4 (M5): add "**type construction** (constructed declarations) and **collectors** (D-95, D-106)", "`expand
  --debug`", "per-package compile-time budget measured on the R8-5 workspace".
- M3 exit: "1.0 metaprogramming subset frozen by name (R6-5, D-182; design/08 §9.1)".
- M1: DEL-INT-M1-3 (the comptime `unsafe` fixture on the toy-IR oracle, R6-1).
- design/14 tiers: `zaken_interp::comptime`'s unsafe-class logic is Tier 3 (design/08 §2).

## To the owner of 14-comparison

**RQ-meta-13. 14-comparison row D6** reads "Metaprogramming Model B: one compile-time language; derive and module
splices only". Replace with: "One compile-time language with six declared entry points: `const`, `@derive`, type
construction, module splices, collectors and `build.zk` (D-95, D-170)", decisions "D-95, D-170–D-183", and keep the
link to 08. Any Power row about metaprogramming should cite 08 §8.14 and claim no unqualified win (D-95's honesty
rule).

## To `perf` (12-performance)

**RQ-meta-14. 12 §12.3 row 9 and the "Generators and module splices" row, §12.4.** Add: "compile-time budgets are
per evaluation (10⁷ steps) and per package on a clean build (2×10⁸ steps, `[comptime] steps`); interpretation is
planned at ≤ 5% of T3's CPU on the R8-5 workspace (E, design/08 §7.14); collectors are keyed by `collect` sub-hashes
(E13b)". The row at :78 can stay; add collectors beside registry splices.

## To the coordinator (17-open-questions)

**RQ-meta-15.** Merge D-170–D-183. Notes for the record: D-174 refines D-58 (user `unsafe` at compile time is
allowed and verified); D-176 supersedes design/08's former single per-evaluation taint bit; D-177 refines D-106's
notation (`@register(R)` or `@register(r)`); D-179 redefines a step as one MIR statement or terminator, which changes
REQ-INT-4's unit. D-58's intrinsic names `meta_query`, `meta_emit`, `build_declare` are 12-std's `MetaQuery`,
`MetaEmit`, `BuildDeclare` (I23–I25); design/08 now uses only the latter.
