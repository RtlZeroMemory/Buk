# MEMBER-RESOLUTION-001: member calls through conformances, cross-package member lookup and structured identity keys

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (member resolution semantics, projection identity keys) |
| Depends on | MODULES-NAMESPACE-001 (landed) |
| Unblocks | PARSE-001 (`<int>.Parse` is a static member reached across packages; formerly through IMPORTED-STATIC-MEMBER-001) |
| Decisions | MR1, MR2, MR3, MR4 (MR5 recorded here, implemented by MEMBER-RESOLUTION-002) |
| Profile | stdlib-core |
| Status | landed |

A scope correction of the MODULES-NAMESPACE-001 bundle: its reviewers found
these defects, and the owner wants them fixed rather than deferred. One owner,
member lookup, plus small hygiene items found in the same reviews. It absorbs
[IMPORTED-STATIC-MEMBER-001](IMPORTED-STATIC-MEMBER-001.md) (lane G) and
[DIAG-003](DIAG-003.md) item 24.

## Goal

A member call on a concrete type (`value.M(...)`, `Type.M(...)`) selects its
target by one rule, the same inside a package, across packages and
source-free: an accessible inherent member, else the members of accessible
conformances, deduplicated by function identity. One candidate is called;
several conformance members are an error listing them; an inaccessible-only
candidate is a visibility error. An interface-qualified call selects one
conformance's member explicitly, shadowed or not.

## Scope

1. **Member calls through conformances (MR1–MR3).** Conformance members are
   candidates of a member call whether or not the interface is imported (a
   conformance is a coherence fact, not a name). A conformance member's
   visibility follows its conformance: package-wide inside the declaring
   package, and across packages only for a public (projected) conformance.
   Inherent members keep their own keyword. Lookup has two tiers and never
   looks at argument types: an accessible inherent member shadows conformance
   members of its name; otherwise one accessible conformance member is the
   target and several are SEM390, listing each interface and suggesting the
   interface-qualified form.
2. **Interface-qualified calls (MR4).** `I.M(receiver, args...)` calls the
   member `M` of the receiver type's conformance to `I`; the receiver is the
   explicit first argument with its ownership marker. `I` is a source name
   (M10). A receiver type without a conformance to `I` is a located
   diagnostic; `I.M()` with a receiverless member selects nothing and stays a
   diagnostic.
3. **Non-exported members across packages (DIAG-003 item 24).** A member of an
   imported type that its package does not export reports SEM363 naming the
   member, its type and its package, instead of SEM105 (receiver calls) or
   SEM056 (static calls on a type without cases).
4. **Imported receiverless conformance members (IMPORTED-STATIC-MEMBER-001).**
   `PointFmt.Make(7)` resolves when the type, its interface and conformance
   come from another package, from source and source-free, under the same
   selection rules (including builtin heads, such as `i32.Make(7)`).
5. **Structured identity keys.** Semantic keys are read by position (package,
   module, then kind and name pairs), never by searching for a keyword
   substring, so a module or package named like a key keyword (`member`,
   `type`, `function`, ...) projects and imports correctly.
6. **Fixed-array literal codes.** The fixed-array literal errors stop reusing
   the import codes SEM211/SEM212: SEM391 (literal length mismatch), SEM392
   (literal against a non-array expected type), SEM393 (repeat against a
   non-array expected type).
7. **Opaque-access rows in canonical order** (found by this slice's
   keyword-module regression). A generic capsule that reads the fields of two
   sealed types was refused by its own package (BKI229 opaque-access): the
   producer listed the rows in semantic-ID order, the verifier recomputes
   them in key order. The producer now emits them in key order.
8. **Hygiene.** The `CompilerSession` type comment matches MN6, and
   QUERY-DRIVER-001's acceptance names its intended SEM017→SEM211 change.

## Out of scope

- The session route without import resolution (QUERY-DRIVER-001).
- Overload ranking, extension methods, implicit conversions.
- Split out after two review rounds (W4) into
  [MEMBER-RESOLUTION-002](MEMBER-RESOLUTION-002.md): member selection on
  applications of generic types; on-demand admission of dependency
  conformances whatever the package imports (MR5, amending CP5); a dependency's
  conformance of a third package's type; a parity-strict `memberOf` with
  grammar-checked fixture keys; a static member that is not exported on an
  imported type with cases; the MIR031 internal error on a default-fulfilled
  generic-head slot.

## Acceptance

Probe repros from the MODULES-NAMESPACE-001 reviews (all reproduced on
161ae081):

- **p5, false rejection.** Package-internal `Crate` with conformances to
  `Parts.A.SA` and `Parts.B.SB`, each declaring `Scale`; `c.Scale()` in
  Parts.B was SEM363 "member 'Scale' is private to module Parts.A". Now each
  module's call selects deterministically by MR3: both conformances are
  accessible package-wide, so the call is SEM390 listing SA and SB, and
  `SB.Scale(c)` runs (exit 42).
- **p5c, silent selection.** One module, `Crate` conforms to `S1` and `S2`,
  both with `Scale`; `c.Scale()` silently called S1's (exit 42). Now SEM390
  listing both; `S2.Scale(c)` selects S2's.
- **Inherent shadowing.** An inherent `Scale` beside a conformance member
  `Scale`: `c.Scale()` is the inherent one, `Scaling.Scale(c)` the
  conformance's.
- **Item 24.** `holder.Count()` on an imported `Holder` whose `Count` is not
  exported was SEM105; now SEM363 naming `Count`, `Holder` and package `lib`.
- **Imported static member.** `PointFmt.Make(7)` across packages was SEM056
  "unknown case"; now runs (exit 42) from source and source-free; two imported
  conformances providing `Make` are SEM390; a non-public conformance's `Make`
  is not a candidate; a real unknown case still reports SEM056.
- **Module named `member`.** A dependency with `module member;` failed with
  BKI201; it now builds and runs, and so does every module named after a key
  keyword.
- Fixed-array literal errors report SEM391–SEM393.
- A generic capsule reading two sealed types' fields builds (was BKI229), from
  source and source-free.
- First-party code (lib/, dogfood/, tests/) builds under the two-tier rule;
  the count of conformance-only ambiguities is reported in the slice's final
  report (the one-tier rule first ruled hit Std.Platform's console writers,
  which is why MR3 was amended).

## Tests

Corpus run and fail cases for single-package member selection and MR4; F#
tests for the multi-package and source-free cases; a projection regression
over module names equal to every key keyword; corpus cases for SEM391–SEM393.

## Documents and ledgers to update

`language/generics-interfaces.md` (member calls: selection, ambiguity,
interface-qualified form), `language/modules-packages.md` (conformance member
visibility), `language/evolution.md` (adding a conformance can make a member
call ambiguous), `compiler/diagnostics.md`, `development/decision-log.md`
(MR1–MR4), DIAG-003 item 24, IMPORTED-STATIC-MEMBER-001 (landed here),
`status/language-capabilities.json`, the roadmap lane rows.

## Flagship use

None required.
