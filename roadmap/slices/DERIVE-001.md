# DERIVE-001: compiler-known derives (`From`, `Eq`, `Hash`, `Ord`, `Debug`, `Clone`)

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | TEXT-DEBUG-001 (the `Debug` interface, for the Debug derive) |
| Unblocks | STD-CORE-001 M5 and every later sprint of the [Std rewrite plan](../stdlib-rewrite-plan.md) (derived Eq, Hash, Ord, Debug and Clone in Std); STD-COLLECTIONS-001 (keys, Debug); error-union ergonomics |
| Decisions | D4 (amended by SR17: Debug and Clone join this slice); SR13; SR27 |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (readiness slice of the Std rewrite plan) |

## Goal

`@derive(From, Eq, Hash, Ord, Debug, Clone)` works now through the compiler-known derive stage
already cemented in `language/source-ergonomics.md` §7 and
`language/derivation.md`, without waiting for general Meta (Era 2 M3).

## Why now

- Every error union pays about seven lines per variant in hand-written `From`
  conformances (Rift: 21 lines for three cases).
- Kernel hand-writes 36 `Eq`/`Ord`/`From`/`TryFrom` blocks.
- HashMap keys need `Eq` + `Hash`.

## Scope

- **`From`** on a union: for each unary payload case whose payload type is unique
  among eligible cases, generate `conform U to From[Payload]` whose `From` moves
  the payload (Direct, pure, noalloc, infallible, no_panic, no_trap).
  - Duplicate eligible payload types are an error naming both cases.
  - No conversion chains.
- **`Eq`** on structs, unions and enums: field-wise or case-wise equality.
  - Every field or payload must conform to `Eq`; otherwise an error names the
    field.
  - Enums already have intrinsic Eq/Hash (S15). Derive on an enum is accepted as
    redundant only if the design gate says so (recommended: reject as redundant
    with a canonical fix).
- **`Hash`**: requires `Eq` (derived or explicit). Feeds fields in declaration
  order through the Kernel hashing protocol. Keep the generated code's
  dependency on the protocol surface, not on `HashState` internals. If this
  slice lands before STD-CORE-001 M3, that milestone moves the synthesizer to
  the `Hasher` protocol (SR13) and adds `@derive(Key)` (SR27). If it lands
  after M3, it targets `Hasher` itself and adds `@derive(Key)`, which gives
  Key, plus HashKey and OrderedKey where the type has Hash or Ord.
- **`Ord`**: lexicographic in declaration order. Unions order by case index, then
  payload. Requires `Eq`.
- **`Debug`**: field-wise and case-wise presentation through the Kernel `Debug`
  interface with TEXT-DEBUG-001's format and OD7 escaping. Every field or
  payload must conform to `Debug`.
- **`Clone`**: field-wise `Clone(self, in storage: Allocator): Self fails
  AllocError`; a Copy field is copied. This slice implements the reject half of
  [Clone backing](../../language/derivation.md#clone-backing-acceptance): a view
  of external data is copied and keeps its backing, but a field that refers
  into a sibling owned field (an internal reference) rejects with the field and
  the missing proof. Reconstruction of such views stays with
  CORE-CLONE-BACKING-001. A partial allocation failure releases only the newly
  created state.
- Generated conformances are ordinary declarations for HIR, MIR and projection:
  - they appear in `.bki` exactly as hand-written ones would;
  - they are explainable (`bukc explain` shows them);
  - they never get extra authority (derivation law).
- Migrate first-party boilerplate: Rift/Weave `From` blocks, and Kernel
  primitive conformances where a derive applies (primitive scalars keep their
  explicit conformances unless the compiler provides them intrinsically).

## Out of scope

Clone reconstruction of internal views (CORE-CLONE-BACKING-001), `FormatWith`,
serialization derives (Era 2, META-JSON-001), and user-defined derives (Meta).

## Design notes and known code sites

- Structural attribute `derive` is already in the vocabulary (`language/syntax.md`).
  Find where attributes are bound (`src/Buk.Semantics/Binding/DeclarationCompletion.fs`
  or `TypeDefinitions.fs`) and synthesize conformance declarations before
  conformance resolution. Do not add a second conformance route.
- The generated code should come from one small generator per derive, emitting
  bound declarations with synthetic spans pointing at the `@derive` attribute.
  Diagnostics inside generated code must point there.
- META-DERIVE-001 re-expresses these derives as ordinary Buk functions in Era 2
  and deletes the compiler generators after runtime/contract/source-free parity.
  Use ordinary generated admission here; do not create a permanent privileged path.

## Acceptance

- `From`:
  - each eligible case gets a conformance, and propagation through `fails` works;
  - duplicate payload types are rejected;
  - a non-unary case is skipped (documented) or rejected. State which.
- `Eq`/`Hash`/`Ord` on nested structs and unions with generic parameters
  generate `requires T: Eq` where needed.
- A missing field conformance is rejected with the field path.
- `@derive(Hash)` or `@derive(Ord)` on a type that has neither a derived nor an
  explicit `Eq` is rejected, naming the missing `Eq`.
- Empty types: on a field-less struct, derived `Eq` makes all values equal,
  `Ord` compares them equal and `Hash` gives every value the same hash. A
  derive that would generate nothing (for example `@derive(From)` on a union
  with no eligible unary case, or any derive on a union with no cases if such a
  union is admitted) is rejected or accepted as stated by the design gate
  (recommended: reject it as vacuous with a canonical fix that removes it).
- Recursive types: a type that refers to itself through an indirection
  (`Box[Tree]`, `List[Tree]`), and a pair of mutually recursive types, derive
  `Eq`, `Hash` and `Ord`. Requirement synthesis terminates (no unbounded
  `requires` expansion), and comparing and hashing two deep values works at
  run time.
- `Debug` output of nested structs, unions and escaped text matches
  TEXT-DEBUG-001's format exactly.
- `Clone` of a struct of owners clones each field into the given storage; a
  type with an internal reference is rejected naming the field; an allocation failure
  midway leaves the original intact and leaks nothing (FailingAllocator once
  STD-MEMORY-001 M1 exists, a corpus fixture before).
- Source-free: a derived conformance in a library is usable by a consumer with
  source deleted.
- Explain output lists the generated conformances.

## Tests

Corpus run cases (error-union propagation with derived `From`; equality and
ordering tables; empty and recursive types), fail cases (duplicate payload
types, non-Eq field, `Hash`/`Ord` without `Eq`, vacuous derive).

## Documents and ledgers to update

`language/derivation.md` (the compiler-known stage is now implemented, listing
the admitted derives), `language/source-ergonomics.md` §7,
`status/language-capabilities.json`: add a new row `lang.compiler-known-derive`
(implemented with evidence tests when this slice lands).

## Flagship use

Every flagship error union uses `@derive(From)`.
