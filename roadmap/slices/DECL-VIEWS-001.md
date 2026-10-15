# DECL-VIEWS-001: builtin views are declared in Std.Kernel

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (builtin identity, projection identity, binder dispatch) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; CAPSULE-PRIVATE-DISPATCH-001 (landed); GENERIC-IFACE-001 (entry gate E5); OPAQUE-RESULT-001 (the view iteration members return opaque iterators) |
| Unblocks | STD-CORE-001 M2 (the Kernel view API in Buk); ALLOC-PROTOCOL-001 (`@builtin_representation(allocator)`); RAWCELL-001 (RawCell is a Kernel declaration); PLACE-LOAN-001 (the `View`/`MutView` member table) |
| Decisions | SB1, SB11, SB13, P5; SR8, SR10 and the plan §4 row of the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (readiness slice of the Std rewrite plan) |

This spec replaces the working name STD-BUILTIN-DECL-001 used while the
program was planned.

## Goal

`StringView`, `Span[T]`, `MutableSpan[T]`, `View[T]` and `MutView[T]` get a
Std.Kernel declaration that owns their API. The compiler supplies only the
representation, through `@builtin_representation(...)` (for example
`@builtin_representation(string_view)`), the same way Kernel already owns
`Option`. This slice builds the mechanism and moves the existing members; the
full Kernel view API in Buk is STD-CORE-001 M2.

## Why now

Methods on builtin views are resolved today by spelling inside the binder
(`StorageBinding.fs`, `BodyBinding.fs`, for example the `"ByteLength"` arm for
`builtins.StringView`). That is a second API owner, the source of the
name-hijack bug class, and the reason Std writes free helpers (`TextEquals`,
`TextContains`, `TextStartsWith`) instead of methods. The verifiers also found
that builtin names resolve before imports (`TypeSyntaxBinding.fs`) and are
reserved (`BindingModel.fs`), and that about forty projection and import sites
interpret `buk.builtin/*` keys. Declaring first makes the `.bki` identity of
these types the Std identity, so later representation changes cause no API
churn (SB11 phase 1).

## Scope

1. **`@builtin_representation(<name>)`.** A compiler-known structural attribute
   on a Std type declaration that binds it to a compiler-owned representation.
   It is admitted only in the authenticated Std package that owns the
   representation, and one representation has exactly one declaration.
2. **A declaration-keyed member table.** Bodyless trusted members of a
   representation-bound declaration bind to compiler cores through one table
   keyed by the declaration identity and member name. The table is projected,
   so source-free consumers bind the same cores. It replaces the binder's
   spelling arms; it is not a per-member trusted role (one table entry per
   member, with its shape check, instead of a TrustedPrimitive case and five
   evidence dimensions each).
3. **Declarations** in Std.Kernel for the five views with every member the
   binder resolves by spelling today. Each view declares
   `requires T: MustDrop` at type level (BF-G3), so `Span[File].Count()` keeps
   working. Members that need the machine stay
   trusted bodyless members (`Count`, `AsPtr`, `FromRaw`,
   `StringView.FromTrustedUtf8`, `AsBytes`, the narrowing, `SplitAtMut` and
   `GetDisjointMut` loan-minting cores); everything else becomes Kernel source.
4. **Literals and slices.** String literals and slice expressions keep their
   compiler identities regardless of imports; the identities are the Kernel
   declarations', and the implicit Kernel dependency (SR8; Scope 8)
   makes them nameable everywhere.
5. **Deletions.** The binder's spelling arms for the five views, by match arm
   (they are interleaved with container and `Join` arms, which stay until
   their sprint), and every test that pins them (greenfield).
6. **Free text helpers become methods**: `TextEquals` → `==` through Eq,
   `TextContains` → `Contains`, `TextStartsWith` → `StartsWith`. Migrate every
   first-party use in the same slice (SB7).
6a. **Checked access renames** (SR36; this slice owns it, coordinator ruling
   BP-R70). The views' and fixed arrays' `GetChecked` and `GetMutChecked`
   become `Get` and `GetMut`, declared once in the member table (fixed arrays
   keep their compiler-owned surface, renamed). A `bukc fix` canonical fix
   rewrites every caller, and every first-party use in `lib/`, `dogfood/` and
   `tests/` migrates in this slice through it (SB7). No old spelling remains.
7. **The fixed-array surface stays compiler-owned.** `[T; N]` is not declared
   (`language/arrays.md`); only its iteration result types change in
   STD-CORE-001 M5.
8. **The implicit Kernel dependency** (SR8's first bullet), so view members
   resolve in packages without a Kernel dependency: 32 no-deps corpus run
   cases call them today.
   - `Buk.Project` resolves `Buk.Std.Kernel` from the toolchain's Std root
     (`lib/` beside the compiler build in a checkout) as a dependency of every
     package except Kernel itself; STD-CORE-001 M1's test overlays inherit it.
     `buk.lock` records it like any dependency.
   - An explicit dependency on Kernel is admitted when it resolves to that same
     package identity; any other Kernel is a project diagnostic.
   - Kernel's canonical-Std authority is keyed to the toolchain trust root
     (`FfiBindgen.authenticateCanonicalStd`), so a graph whose only Std package
     is the implicit Kernel builds without a per-graph grant. A graph with other
     Std packages, or with an authority request, keeps its grant.
     GRANT-SCOPE-001 records the rule.
   - `lib/Std.IO` has no dependencies today and uses `Span[u8]`; it gains Kernel
     implicitly with no manifest change.
   - `@prelude` and the prelude list stay with STD-CORE-001 M2.
9. **Ledger schema (SB13).** Add a bootstrap class for builtin *types* with
   evidence dimensions that fit types (ordinary-lookalike denial, forgery
   denial in HIR, MIR and projection, a live removal trigger), and reclassify
   the five views in `status/compiler-primitives.json` with the evidence tests.
   ALLOC-PROTOCOL-001 and STD-MEMORY-001 reuse the class.

## Out of scope

- Containers (STD-MEMORY-001) and the Allocator (ALLOC-PROTOCOL-001).
- The new view algorithms and the bulk primitives (STD-CORE-001 M2–M4).
- The `@prelude` mechanism and the prelude list (STD-CORE-001 M2).
- Changing any view representation.

## Acceptance

1. A user type with a method named like a view method (`ByteLength`,
   `Get`) is never selected for a view receiver, and a view receiver
   never selects a user function (regressions for the name-hijack class).
2. `@builtin_representation` outside the authenticated Std owner of that
   representation, or twice for one representation, is rejected with a user
   diagnostic.
3. Every existing view operation keeps its behavior; the full suite passes
   unchanged apart from the deleted spelling-arm tests.
4. A source-free consumer calls view members through the projected member
   table; a forged table entry is rejected.
5. The primitives ledger shows the five identities in the new class with
   passing hostile evidence.
6. Numeric-policy session imports are recorded before and after (SB15). Above
   85% of the import limit the slice stops.
7. A package with no dependencies calls view members, from source and
   source-free.
8. A graph whose only Std package is the implicit Kernel builds without a
   grant; an explicit dependency on the same Kernel is admitted; a Kernel of
   another identity is a project diagnostic and gets no trust; `lib/Std.IO`
   builds with no manifest change.
9. `GetChecked` and `GetMutChecked` are gone from the views and fixed arrays:
   the old spellings are unknown members with the canonical fix to `Get` and
   `GetMut`, and a structural search of `lib/`, `dogfood/` and `tests/` finds
   none.

## Tests

COR run and fail cases; SF and hostile projection cases; the primitive
inventory test.

## Std use

STD-CORE-001 M2 writes the Kernel view API in Buk on this mechanism.

## Adoption list

- `TextEquals`, `TextContains`, `TextStartsWith` (Std.Kernel) and their callers
  in Std.Memory: replaced by methods here.

## Documents and ledgers to update

`std/foundation-api.md`, `std/text-unicode.md`, `language/syntax.md` (attribute
vocabulary), `compiler/projection-interface.md`,
`status/compiler-primitives.json` (with the implicit Kernel's toolchain trust
and acceptance 8 as its evidence), `status/stdlib-capabilities.json`;
`language/modules-packages.md` and `std/package-architecture.md` (the implicit
Kernel); GRANT-SCOPE-001 records the implicit Kernel rule.

## Flagship use

None directly; bsum benefits through STD-CORE-001.
