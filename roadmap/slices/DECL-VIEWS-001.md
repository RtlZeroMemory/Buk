# DECL-VIEWS-001: builtin views are declared in Std.Kernel

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (builtin identity, projection identity, binder dispatch) |
| Depends on | CAPSULE-PRIVATE-DISPATCH-001 (landed); GENERIC-IFACE-001 (lane order) |
| Unblocks | STRING-001, ITER-TERMINAL-001 (`Span.Sort`, `BinarySearch` as Kernel source), DECL-CONTAINERS-001, UNICODE-001 |
| Decisions | SB1, SB11, SB13, P5 |
| Profile | stdlib-core |
| Status | queued |

This spec replaces the working name STD-BUILTIN-DECL-001 used while the
program was planned.

## Goal

`StringView`, `Span[T]` and `MutableSpan[T]` get a Std.Kernel declaration that
owns their whole API. The compiler supplies only the representation, through
`@builtin_representation(...)` (for example `@builtin_representation(string_view)`),
the same way Kernel already owns `Option`. Their methods are ordinary Kernel
source or bodyless trusted declarations. The binder's spelling dispatch for
these types is deleted.

## Why now

Methods on builtin views are resolved today by name inside the binder
(`BodyBinding.fs`, for example the `"ByteLength"` case for
`builtins.StringView`). That is a second API owner, it is the source of the
name-hijack bug class, and it forces Std to write free helpers
(`TextEquals`, `TextContains`, `TextStartsWith`) instead of methods. STRING-001
and ITER-TERMINAL-001 would otherwise add more intrinsics. Declaring first also
makes the `.bki` identity of these types the Std identity, so a later change of
representation causes no API churn (SB11 phase 1).

## Scope

- `@builtin_representation(<name>)`: a compiler-known structural attribute on
  a Std type declaration that binds the declaration to a compiler-owned
  representation. It is admitted only in the authenticated Std package that owns
  the representation (Std.Kernel for the views; Std.Memory for the containers,
  from DECL-CONTAINERS-001), and one representation has exactly one
  declaration.
- Declarations in Std.Kernel for StringView, Span and MutableSpan with every
  method that the binder resolves by spelling today. Methods that need the
  machine (length, pointer, trusted construction such as
  `StringView.FromTrustedUtf8`) stay trusted bodyless members; everything else
  becomes Kernel source.
- Delete the binder's spelling dispatch for these three types and every test
  that pins it (greenfield).
- Free text helpers become methods: `TextEquals` → `==` through Eq,
  `TextContains` → `Contains`, `TextStartsWith` → `StartsWith`. Migrate every
  first-party use in the same slice (SB7).
- Projection: the projected identity of these types and their members is the
  Std declaration's; source-free consumers resolve members through the Kernel
  bundle.
- Ledger schema (SB13): add a bootstrap class for builtin *types* with evidence
  dimensions that fit types (for example ordinary-lookalike denial, forgery
  denial in HIR, MIR and projection, and a live removal trigger), and reclassify
  StringView, Span and MutableSpan to it in `status/compiler-primitives.json`,
  with the evidence tests. This is the first slice that needs the class;
  DECL-CONTAINERS-001, MIGRATE-HEAP-001, MIGRATE-HEAP-002 and ALLOC-PROTOCOL-001
  reuse it.

## Out of scope

- Containers (DECL-CONTAINERS-001) and the Allocator (ALLOC-PROTOCOL-001).
- New text operations (STRING-001).
- Changing the view representation.

## Acceptance

- A user type with a method named like a view method (`ByteLength`,
  `GetChecked`) is never selected for a StringView or Span receiver, and a
  StringView receiver never selects a user function (regressions for the
  name-hijack class).
- `@builtin_representation` outside the authenticated Std owner of that
  representation, or twice for one representation, is rejected with a user
  diagnostic.
- Every existing view operation keeps its behavior; the full suite passes
  unchanged apart from the deleted spelling-dispatch tests.
- A source-free consumer calls view methods through the Kernel bundle.
- The primitives ledger shows the three identities in the new class with
  passing hostile evidence.
- Numeric-policy session imports are recorded before and after (SB15). If the
  slice would take the session above 85% of the import limit, it stops and
  waits for the capacity rule's prerequisites (CAPSULE-PRIVATE-DISPATCH-001 and
  IMPORT-ONCE-001, landed).

## Tests

Corpus run and fail cases; projection hostile cases; the primitive inventory
test.

## Std use

Std.Memory and Std.Platform call view methods instead of the free text helpers,
and `String`'s text operations forward to the view methods.

## Adoption list

- `TextEquals`, `TextContains`, `TextStartsWith` (Std.Kernel) and their callers
  in Std.Memory: replaced by methods here.
- `String.ToOwned(value: StringView, in:)` (Std.Memory), a static stand-in for
  `view.ToOwned(in:)`: becomes the `ToOwned` conformance of StringView here
  (the one owner of that conversion; STRING-001 only uses it).

## Documents and ledgers to update

`std/foundation-api.md`, `std/text-unicode.md`, `language/syntax.md` (attribute
vocabulary), `compiler/projection-interface.md`,
`status/compiler-primitives.json`, `status/stdlib-capabilities.json`.

## Flagship use

None directly; the flagship benefits through STRING-001.
