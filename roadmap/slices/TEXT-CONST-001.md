# TEXT-CONST-001: text constants (`const Name: StringView = "literal";`)

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (source syntax and meaning, projected contract) |
| Depends on | none across lanes (follows MODULES-NAMESPACE-001 in lane L1) |
| Unblocks | PRELUDE-RESULT-001 (lane order only); FLAGSHIP-001 (bsum column headings, pain point 15) |
| Decisions | F2 (ratified by the owner, 2026-09-25), OC10 (owner ruling, 2026-09-25, amendment 9: literal-only scope kept, hash acceptance corrected), OG1, SC3, M6 |
| Profile | stdlib-core |
| Status | implemented candidate; focused evidence, tier C review and S3 pending |

The owner ratified F2 on 25 September 2026. The design constraints below were
settled by the wave-2 coordinator under the owner's delegation, and this spec is
their record.

## Goal

A module or a nominal type can name a piece of text once:

```buk
export const Title: StringView = "bsum";

struct Report
{
    ...
    const Separator: StringView = ", ";
}
```

The constant is usable wherever a `StringView` is, in this package and in
dependent packages, including source-free consumers.

## Why now

Every named piece of text is a function today. bsum's column headings are a
`Heading(column)` function because a text constant is rejected with `SEM322
constants require an admitted integer or Boolean type` (PAIN-POINTS #15). The
feature is small, needs no constant evaluation over text, and removes a
recurring workaround before the Era 1 flagship grows.

## Scope

- **Declaration.** `const Name: StringView = "literal";` at module scope and
  inside struct/view-struct, enum/union and opaque bodies (inherent scope). The
  type annotation is required and is exactly `StringView`.
- **Visibility and projection.** The same rules as scalar constants
  ([M6](../../development/decision-log.md#2026-09-24-modules-001-design-gates);
  `language/types.md` "Inherent scalar constants"): module-private by default,
  `internal` package-wide, `export` projected under its module-qualified
  identity. An exported inherent constant requires an exported owner. Inherent
  constants share the member namespace with fields, cases and methods and are
  selected as `Type.Name`. Generic owners are admitted: a text constant does
  not depend on the owner's parameters, so every application (`Box[i32].Label`,
  or the same constant through an alias) sees the same literal.
- **Initializer.** Exactly one string literal, with the SC3 escape set. There is
  no constant evaluation over text: no concatenation, no reference to another
  text constant, no call, no conditional. Any other initializer of a
  `StringView` constant is a user diagnostic that says a text constant takes a
  single string literal. SEM322's wording and scope change accordingly: the
  generic "constants require an admitted integer or Boolean type" message names
  the admitted types including `StringView`, and the text-specific message
  covers a non-literal initializer.
- **Value.** A text constant is a static `StringView`: its bytes live in static
  storage, it carries no borrow relation to any local or parameter, and it
  outlives every use. A use behaves exactly like the same string literal written
  at the use site (the same static-lifetime view), so it may be returned,
  stored in a struct field of type `StringView` and passed anywhere a
  `StringView` is accepted.
- **Uses in bodies.** A use normalizes into public, generic and source-free
  bodies exactly as a scalar constant value does, without exposing a private
  constant's declaration: a private text constant used by an exported generic
  body reaches the consumer as its literal text inside the capsule.
- **Projection.** An exported text constant is projected to `.bki` as its
  literal text (UTF-8 bytes, length-prefixed or escaped in the existing
  projection encoding; the projection owner chooses) under the existing
  authenticated owner/member projection key. A source-free consumer reads it
  and uses it like a source consumer.
- **Identity and hashing (OC10).** An exported constant's value is part of
  the public contract: changing its literal changes PublicContractHash. A
  private constant is not public API. When a private literal reaches only an
  exported generic's body, changing it changes that generic's capsule and body
  identity (GenericCapsuleHash, BodyImplementationIdentity) and invalidates the
  consumer specializations that instantiated it; it does not by itself change
  PublicContractHash. A private constant that no exported body reaches changes
  neither.

## Out of scope

- Local text constants (`const` in a statement block). They stay rejected, and
  the diagnostic says that text constants are admitted at module and inherent
  scope. This can be relaxed later without changing accepted programs.
- Interface/conformance associated constants of type `StringView`.
- Constant evaluation over text of any kind (concatenation, slicing, length as
  a constant, formatting) and text constants of other types (`String`, byte
  strings, `Span[u8]`).
- Text in patterns (`match` on string literals). That belongs to the pattern
  owner, not here.

## Design notes and known code sites

- Constant binding: `src/Buk.Semantics/Binding/ConstantBinding.fs` (the SEM322
  sites at the module and local initializer paths) and the inherent/associated
  constant paths in `src/Buk.Semantics/Binding/DeclarationCompletion.fs`.
- Scalar constant values go through the typed scalar recipe in
  `src/Buk.Semantics/Meta.fs`. A text constant is not a scalar recipe. Add a
  distinct text-constant value (the literal's decoded bytes) with one owner, and
  do not stretch the scalar evaluator to carry text.
- String literals already lower to static data. A text constant use reuses that
  literal lowering, and no second static-data path is added.
- Projection: `compiler/projection-interface.md` owns the `.bki` encoding. Extend
  the constant member record rather than adding a parallel table.

## Acceptance

- A module-scope and an inherent text constant compile and run: printing them
  gives the exact literal bytes, including every SC3 escape and a non-ASCII
  `\u{h}` scalar.
- A text constant is returned from a function, stored in a struct field and
  passed to a Std API that takes `StringView`. None of these needs a borrow or
  a lifetime at the use site.
- Visibility: a private constant used from another module is rejected naming
  both files. An `internal` constant is usable package-wide after an import. An
  `export` constant is usable from a dependent package. An exported inherent
  constant on a non-exported owner is rejected.
- Negative: `const X: StringView = "a" + "b";`, `const X: StringView = Other;`,
  `const X: StringView = F();`, `const X: StringView = 1;`,
  `const X: i32 = "a";` and a missing type annotation are each rejected with
  a user diagnostic (exit 1) at the initializer, and the message says what is
  admitted.
- A local `const X: StringView = "a";` is rejected with the scope message.
- A byte-character initializer (`const X: StringView = b'a';`, a `u8`
  literal) is rejected as the wrong type. An interface associated requirement
  `const Name: StringView;` and a conformance member that supplies one stay
  rejected with a user diagnostic (guard for the out-of-scope case).
- A generic owner `struct Box[T] { const Label: StringView = "x"; }` is
  selected as `Box[i32].Label` and through an alias, and both print `x`.
- A source-free consumer (a dependency consumed from its `.bki` only) uses an
  exported text constant and prints the same bytes.
- A generic function whose body uses a private text constant, instantiated from
  another package, prints the literal.
- Hashing (OC10), F# tests over two builds of one library:
  - changing the literal of an exported constant changes PublicContractHash;
  - changing a private constant used only by an exported generic body leaves
    PublicContractHash unchanged, changes that generic's capsule/body identity,
    and a dependent consumer that instantiated the generic is rebuilt and
    prints the new literal (source-free route included, native execution);
  - changing a private constant that no exported body uses leaves both
    PublicContractHash and every capsule identity unchanged.

## Tests

- Corpus run cases (`tests/corpus/run/`): module constant, inherent constant,
  generic-owner constant (applied and through an alias), escapes and
  non-ASCII, return/store/pass, use inside a generic body.
- Corpus fail cases (`tests/corpus/fail/`): each negative initializer
  (including the byte character `b'a'`), wrong declared type, missing annotation, local text
  constant, associated `StringView` requirement and conformance member, private and internal
  visibility violations, exported member on a private owner.
- F# tests: the source-free consumer and cross-package generic instantiation
  (the corpus runner cannot express a `.bki`-only dependency), and the contract
  hash cases.

## Std use

Survey `lib/` for functions whose only job is to return a literal and for
repeated literals that name one concept, and convert them to text constants.
At the time this spec was written, the only literal-returning function is
Std.Json's `BooleanText`, which selects between two literals and is not a pure
constant. If the survey finds nothing to convert, the landing report says so
explicitly.

## Adoption list

Empty. Stand-ins written before this slice lands are added here by their
writers.

## Documents and ledgers to update

- `language/types.md` ("Inherent scalar constants" becomes the constants owner
  for scalar and text constants, or gains a text-constant section) and
  `language/grammar.md` (the constant admission paragraph).
- `compiler/projection-interface.md` (the projected text constant).
- `status/language-capabilities.json`: add a text-constant row or extend the
  constants evidence with executed test IDs.
- `development/decision-log.md` F2: name this slice as landed.
- `dogfood/bsum/PAIN-POINTS.md` row 15.

## Flagship use

bsum replaces `Heading(column)` with text constants for its column headings
(PAIN-POINTS #15) and deletes the function. It also drops the local `let`
that `HeadingWidth` binds the heading to, if DECL-VIEWS-001 has made
`StringView` members callable on a constant by then.

## Computed-constant successor

META-MEMORY-001 extends this slice's literal/static-data owner with computed
aggregate/text constants and whole-graph Freeze. Literal admission here does not
establish ordinary function execution, Scratch or general CTFE. The successor
must preserve exact target/source-free data and reject hidden request addresses.
