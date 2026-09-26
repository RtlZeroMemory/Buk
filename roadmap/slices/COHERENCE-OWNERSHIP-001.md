# COHERENCE-OWNERSHIP-001: enforcing who may declare a conformance

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, projection verification) |
| Depends on | MEMBER-RESOLUTION-002 (landed) |
| Unblocks | coherence across packages: no two packages can publish overlapping conformances |
| Decisions | generics-interfaces.md "Package ownership and coherence"; MR5; P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | queued (found by the MEMBER-RESOLUTION-002 reviews; pre-existing on origin/main 1479a428) |

## Goal

The ownership rule is enforced where it is stated: a conformance may be
declared only by the package defining the interface or the outermost nominal
head constructor. A violation is a located source diagnostic, and a bundle
that declares such a conformance is refused on signing and loading.

## Finding

The binder accepts an orphan conformance: a package depending on `base`
(`export struct Pt`, `export interface Shown { func Show(self): i32; }`) builds
and runs `import Base.{MakePt, Pt, Shown}; conform Pt to Shown { ... }` and
`MakePt().Show()` without a diagnostic.
MEMBER-RESOLUTION-002 publishes a conformance on another package's nominal
head only when the declaring package defines the interface, so such orphans
stay unpublished (the consumer's SEM363 then names the head's package), but
within the declaring package they still take effect. An orphan on a builtin
head (`conform i32 to Base.Shown` declared by a third package) is still
published and consumed, as before MEMBER-RESOLUTION-002, because builtin heads
are published whatever package owns the interface. A load-time check (proposed as BKI250
in the MEMBER-RESOLUTION-002 review) cannot land first: compiler-synthesized
finite-scalar conversions (`conform i32 to From[Color]` for `enum Color: i32`)
own neither the head nor the interface, so the rule needs a decided position on
interface arguments (a local type in an interface argument, as in Rust's orphan
rule) before either check exists.

## Scope

1. Decide whether a local type in an interface argument confers ownership
   (record the choice in the decision log; the wave-3 orchestrator rules on it
   when the slice is scheduled, under the owner's delegation of 25 September
   2026 (WAVE3-DELEGATION-001), and a choice fixing irreversible public
   semantics still waits for the owner's ratification). Recommendation (MEMBER-RESOLUTION-002): yes, a
   package owns a conformance when it defines the interface, the outermost
   nominal head, or a nominal type that appears in an interface argument
   (the Rust orphan rule's local-type clause), so the synthesized
   `conform i32 to From[Color]` of `enum Color: i32` stays legal without an
   exception. Within today's admitted subset (no user generic interfaces,
   SEM108) no two packages can then publish overlapping conformances; once
   GENERIC-IFACE-001 admits generic interface arguments, the rule also needs
   an ordering clause (Rust's "first local type, with no uncovered parameter
   before it"), since `conform i32 to I[X, U]` and `conform i32 to I[U, Y]`
   in two packages would overlap.
2. Enforce the rule in the binder with a located diagnostic, and migrate
   `lib/`, `dogfood/` and `tests/` (SB7).
3. Verify it on signing and loading, with a hostile test.

## Tests

Corpus fail cases for a foreign head with a foreign interface; F# multi-package
cases; a hostile re-signed bundle.
