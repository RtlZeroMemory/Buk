# Fix cycle: full read of design/03-resolve-interfaces.md and 15-edge-cases.md

Reader: Opus 5.5, medium effort, read-only (`buk-reviewer`). This was the first full read of both documents.
Verdict as delivered: **blocked**, with 5 P1 findings in design/03 and 1 in 15.

This reproduces the report as delivered. Dispositions are in the fix report's matrix (owners: design/03 →
`types`; 15 → `memory`; the cross-cutting decision is D-292).

## design/03-resolve-interfaces.md

**NEW-R03-1 [P1] E1–E3 fire on generic results that R6 excludes.**
- 03:310–317 says: "If the result type is not a view kind and mentions no type parameter: `NotAView`… Otherwise
  E1…".
- R6 (06:149) applies E1–E4 only when the declared result is a view kind regardless of type arguments.
- So `Pop(change self): ?T` and `Identity[T](x: T): T` get E1 or E3 instead of rule G alone, and
  `List[String].Pop()` would wrongly borrow the list.
- Step 4's "mentions only type parameters" differs from R7's "a view kind only through type parameters".
- Fix: apply steps 2–3 only when the result is a view kind for every argument choice; otherwise `GenericOnly`,
  with R7's wording.

**NEW-R03-2 [P1] Does rule G change the mode of an E1–E3 member?**
- 03:326–328 says: "`Inherit` iff … or rule G gives the member".
- In `Get(self): view T`, `self` is both the E1 member and in `generic_inherit`. Reading "G gives the member" as
  making it inherit drops the borrow on the list, which reintroduces the F2 counterexample (06:191).
- Fix: R9 sets the mode only for members found in steps 2–3. G only adds to `generic_inherit`, and a source found
  by both carries both a borrow and an inherit.

**NEW-R03-3 [P1] `PropsScheme` cannot express "Copy only if every argument is Copy".**
- 03:378 is `PropBit { Const(bool), AnyArg(BitSet16), …}`. D-48 and R2 need an AND over the arguments, and
  `AnyArg` is an OR. A Copy instance holding a non-Copy argument is a double drop.
- Fix: add `AllArgs(BitSet16)`, define each variant's semantics, and define argument indexing when const generic
  arguments are present.

**NEW-R03-4 [P1] The canonical type encoding collides and is incomplete.**
- 03:581 is `0x21 | any I | u8 mode (view/change)`, so `AnyMode::Owned` (`Box[any I]`) and `view any I` share one
  `StableTypeKey`.
- These have no encoding: `*change T`, `T[*]`, `change T[*]`, `T[*:0]`, the distinct C scalars (D-91), `Range[T]`
  (D-76), and the ABI of `extern "C" (A) => R` function types.
- The integer row says bit 7 is the sign bit, yet `isize` = 0x7F.
- Fix: add a tag for each form and bump `encoding_version`.

**NEW-R03-5 [P1] The D-106 collector section does not exist.**
- 03:524 has `SectionDir[5] Section[5]`, plus `assemble(…, [_; 5])` and five inputs in `assembly_key`.
- `@register(R)` is absent from `DeclKind`, the attributes and `api`, and E13 and DEL-RES-M5-1 still describe
  registry splices.
- Fix: add section kind 6 (`collect`) with a key tag; index `@register` at S2; include the section in
  `assembly_key`; specify the closure check for `meta.Collect`.

**NEW-R03-6 [P1] D-104 borrowed allocator handles have no dependency path.**
- 03:280 is `AllocParam { pub name: Symbol } // never a dependency source`, and step 2 rejects `from(alloc)`.
- A container over a borrowed handle is a view kind whose only possible source is that handle, so returning such a
  container is either impossible or has no stated dependency.
- `AllocParam` has no type, so `in alloc: A` cannot monomorphize.
- Fix: `AllocParam` gets a `ty`; a borrowed-class `in` parameter becomes a borrow-mode source (this changes R5);
  the allocator class is recorded in `api`. **Decided as D-292.**

**NEW-R03-7 [P2] D-105 default type arguments cannot be represented.**
- `GenericParam::Type { name, bounds }` (03:304) has no default, nothing rejects a non-trailing default, and the
  `T`/`F` payloads do not carry defaults.
- Fix: add `default: Option<TypeId>`. Substitute omitted arguments before encoding, so `List[int]` and
  `List[int, mem.Heap]` hash identically.

**NEW-R03-8 [P2] The D-103 bracket-group rule has no owner in §4.2.** Add it to `resolve_path`, and state the
nesting order for 0x18 (`u8[4][16]`).

**NEW-R03-9 [P2] Declared facts missing from `Signature` and `TypeProps`** (03:296, 375):
- `noalloc`/`no_panic` (D-99), which also belong in the ZK0116 conformance comparison;
- an `unsafe func` bit;
- `cancel_case` (D-59);
- `@interior` (R13);
- `@may_dangle` (R23), which importers' drop checks need;
- full `@repr` (`packed`, `union`, `transparent`, `@align`) and `@c_layout` (D-91), where only `repr_c: bool`
  exists;
- `NoDrop` in `Bound` (D-54).

**NEW-R03-10 [P2] `Signature` does not offer what BCK consumes.**
- 06:107/129 expect `Passing` (R10), `DepSpec`, `WriteBack` and `from` spans; 03 has `ViewDeps` and `ChangeFlow`,
  with no `Passing` and no spans.
- `Passing` must be in `api`.
- 03:323 says S4 offers the E4 fix, while 06 R6 says BCK computes it.
- Fix: unify the names and add `passing`.

**NEW-R03-11 [P2] The cross-target check contradicts D-46.**
- 03:695 says that types (`K` entries) may not differ across targets. D-46 allows target-derived values in
  exported signatures of platform-named modules (`u8[PathMax]`).
- Comparing non-tainted `V` entries also forces per-target S4/S7.
- Fix: exclude every `V` entry and target-tainted positions in platform modules, with a per-entry taint bit.

**NEW-R03-12 [P2] The taint model contradicts 08 §7.8.** 03:489 has two per-value bits (Target, Options), while
08:524–531 has one per evaluation and counts `meta.SizeOf` as target. D-46 needs the distinction, so 08 must move,
and 03 should name layout queries as a Target-taint source.

**NEW-R03-13 [P2] `V` entries are placed in `api` but produced after bodies.**
- 03:507–513 and 639: the `api` hash is the module interface hash, yet `V` comes from S7, while `api_section` is
  an S3 query and 09:129–131 promises `api` before bodies.
- Line 532 says "S9 layout", contrary to D-56.
- Fix: give `V` entries their own producer and slot, either a sub-section or a hash excluded from the interface
  hash.

**NEW-R03-14 [P2] The read and key surface is incomplete.**
- S3 keys (03:113–116) omit absent item and member lookups and `Name`/`Import` reads (04 §3.4).
- The `Props` read needs a props hash, which 03 does not define, and `MemberIndex` (D-41) needs a member-name index,
  which 03 does not offer.
- Private types in `layout` `P` rows are not in the `inline` closure hash, and private drop and props facts are
  stored nowhere.
- So generic instances in importers can go stale.

**NEW-R03-15 [P2] Splices and D-95 type construction leave the declaration table undefined.** 08:617 has splice
outputs joining the declaration table, but INV-RES-1 makes `DeclTable` syntax-only. Undefined:
- the declaration table after splices run;
- splice order relative to header resolution;
- whether splice outputs can be exported;
- how constructed nominal types enter `api`.

**NEW-R03-16 [P2] The W1 flow test is narrower than R11.** 03:347's "or a type parameter that `q`'s type is"
produces no row for `Extend(change self: List[T], items: T[])`, so ZK0127 is a false positive. Fix: "`q`'s type
mentions a type parameter that `p`'s type mentions"; state whether the test is shallow.

**NEW-R03-17 [P2] The import root uses the wrong manifest.** 03:244 says "root manifest", but each package has its
own `[dependencies]` with aliases (09 §9.5). Use the importing package's manifest.

**NEW-R03-18 [P3] Stale and wording issues.**
- Prefix spellings at 328, 350, 392, 573 and 577.
- §12 is titled "Open items", against D-89.
- 00:114 and 116 say `sig::props`/`sig::coherence`.
- `Hash128` in 04 and 32-byte hashes in 03, with no truncation rule.
- The `module_graph` `tables` callback takes no target.
- Line 521: NFC normalization must apply to identifiers only, never to string constant bytes.
- `ConstEnc` lacks enums and tuples.
- Overlap bucketing for `extend[T] T: I` has no head constructor.
- The REQ-RES-12/13 numbers are unlabelled (D/E/U).
- The 16-parameter limit of `DepSource::Param(u16)` versus `BitSet16` is unstated.

## 15-edge-cases.md

**NEW-E15-1 [P1] The event-bus verdict does not follow from R24.**
- 15:63–69: `take (e) => mine.Update(…)` captures `mine: Shared[…]`, which is `local` (D-71).
- R24 gives such a lambda a `local` function type that never coerces to non-`local`, but the field is
  `List[take (Event) => void]`.
- There is no spelling for a `local` function type, and the exported `Bus` would compute `local` without declaring
  it.
- Fix: define the local function-type spelling and declare `@local` on `Bus`, or switch to `AtomicShared`. Add the
  program as a corpus case.

**NEW-E15-2 [P2] Normalize is stale under D-93/D-104/D-105.**
- 15:32 says "the allocator is a handle, not storage".
- Under D-105, the fix "return `String`" needs an allocator type parameter.
- "With an explicit `from(text)`" is redundant, because E3 already picks `text`.
- The text should say that `Cow[str]` owns a `String`, so R9 gives borrow.

**NEW-E15-3 [P2] Risk R7 is stale under D-95.** Restate it as the build-speed cost of type construction and
collectors, keeping D-Q13.

**NEW-E15-4 [P3] Other stale or unclear items.**
- 15:99–101: add D-83's `extern "C" (A) => R` and `ffi.Callback`.
- S4 (124): "mutually disjoint" holds only for shared results (R19).
- R9 (178): the PR #87 risk is obsolete.
- 15:5: "H1–H23" should include H24.
- 15:47: `change []byte` should be `change byte[]`.
- 15:67: `Shared.New` needs `in alloc` in scope.
- No block carries a corpus marker.
- §15.2 could add D-290 and D-103 as resolved ambiguities.

## Checked with no finding

- Byte arithmetic: header 128 bytes, `SectionDir` 64, `KeyRow` 56.
- The ZK0116 conformance check matches 06.
- Orphan, overlap and visibility rules match D-43 and D-Q10. D-43's "imports" is read as transitive, which should
  be stated.
- These are consistent with the current rules:
  - S1–S3 and S5–S15;
  - S9 (`Drop` on failure paths);
  - the map case (ZK0120);
  - the task loop (ZK0140, R27);
  - `Drop(take self)`.

**Sections read.** All of design/03 (886 lines), all of 15 (178 lines), and all of 17 (178 lines). Excerpts of
design/04, 06, 08, 09, 15, chapter 09 and 04-memory.
