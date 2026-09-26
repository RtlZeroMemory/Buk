# MEMBER-RESOLUTION-002: generic applications, on-demand conformance admission and foreign-head conformances

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (member resolution semantics, projection contract and admission) |
| Depends on | MEMBER-RESOLUTION-001 (landed) |
| Unblocks | the MR1 and MR3 limits stated in `language/generics-interfaces.md`; PARSE-001 and HASH-001 add builtin-head conformances that rely on on-demand admission |
| Decisions | MR1, MR3, MR4, MR5 (amends CP5); recorded here: MR6 (MR5 realization), MR7 (item 6), MR8 (specialized parents in generic bodies), MR9 (key grammar) |
| Profile | stdlib-core |
| Status | landed |

Split out of [MEMBER-RESOLUTION-001](MEMBER-RESOLUTION-001.md) after two
review rounds (W4). Its reports are under
`.buk/reviews/member-resolution-001/` of that slice (surface A round 2,
surface B round 2, surface C round 2); the repros below come from them.

## Goal

Member calls follow MR3 for every owner, including applications of generic
types, local and imported. Across packages, a call reaches any conformance in
the dependency closure (MR5), admitted on demand and cheaply.

## Scope

1. **Generic applications under MR3.** For `Crate[i32]`, local or imported:
   tier 1 is the template's accessible inherent members (instantiated for the
   application); tier 2 is the conformance members of the application, from
   concrete-application heads and generic heads alike, with sealed
   specialization selecting the child over its parent before candidates are
   counted. Candidates come from the resolved conformances of the owner
   (local drafts and `Imports.Conformances`, with interface names and
   arguments), not from template headers labelled by local drafts. Slots that
   an interface default fulfils or that are bound to an inherent member are
   candidates like the non-generic ones (bound identity, or the interface
   route).
2. **MIR031 on a default-fulfilled generic-head slot (regression pin).** `c.Get()` and
   `G1.Get(c)` on `Crate[i32]` with `conform[T] Crate[T] to G1;` (default
   `Get`) failed with "MIR031 interface dispatch implementation does not satisfy
   its exact contract". The failure no longer reproduces after
   GENERIC-CATCH-ARGUMENT-001 (cc95ebff); q3 and q3c are pinned as corpus run
   cases (exit 42), and the imported form runs from source and source-free.
3. **On-demand conformance admission (MR5, amends CP5).** Each bundle projects
   a conformance index keyed by (head type identity, member name) and by
   (head type identity, interface identity). A member lookup that misses in
   the loaded set consults the index and admits only the matching
   conformances through ordinary bundle admission (authenticated, once per
   session, keyed as IMPORT-ONCE-001). Nothing is admitted eagerly. CP5's
   reach fixpoint stays the rule for capsule closures. The index is part of
   the public contract identity; bundle verification checks that every index
   row names a conformance the bundle declares.
4. **Foreign-head conformances.** A dependency's conformance of a third
   package's type (Lib declares `conform Base.Pt to Lib.Doubler`) is projected
   and reachable through the index built from the conformances a bundle
   declares, whatever package owns their heads. SEM363 never blames the
   head's package for a member another package's conformance declares.
5. **Key grammar.** `StableKey.memberOf` becomes parity-strict (the last
   step, not the last two segments); projection fixtures migrate to
   `<package>/<module>/<kind>/<name>` keys; the index verifier rejects
   declaration keys outside the grammar.
6. **Static members of imported types with cases.** Decided (MR7, amending the
   first ruling that asked for SEM363): `Choice.Secret(7)` on an imported union
   whose `Secret` is not exported, and a genuinely unknown `Choice.Nope(7)`,
   both report SEM056 at the name with the note "or a member that package
   '<pkg>' does not export". Private members are not contract, so the importer
   cannot tell the two apart; a type without cases keeps SEM363 "exports no
   member". Pinned from source and source-free.

## Acceptance

- **Specialization.** `conform[T] Crate[T] to Getting` (1000) with the child
  `conform Crate[i32] to Getting` (40): `Crate[i32]` method, static and
  qualified calls select the child, `Crate[bool]` the parent; no SEM390.
  Imported `Boxed[i32].Read()` with a parent and child selects the child (it
  ran the parent silently in the round-2 attempt).
- **Inherent shadowing on applications.** A template's inherent `Get` beside
  `conform Crate[i32] to Getting { Get }`: `c.Get()` is the inherent member
  (base picks the conformance, exit 234 instead of 42); imported
  `Boxed[i32].Count()` with an exported inherent `Count` and conformance
  members is the inherent member.
- **Ambiguity on applications.** A concrete-application conformance and a
  generic-head conformance to different interfaces, both providing `Get`, are
  SEM390; an imported `Boxed[bool].Take()` with two generic-head conformances
  lists `Taking, Taking2` (not "inherent, inherent").
- **Generic-head slots.** m11 (a private inherent `Get` bound to
  `conform[T] Crate[T] to Getting;`, called from another module) runs; q2 (a
  default-fulfilled generic-head `G1.Get` beside a concrete `G2.Get`) is
  SEM390; q10 (`Crate[i32].Zero()` from a generic-head default) runs.
- **MIR031.** q3 and q3c run (exit 42).
- **Admission whatever the imports.** Lib declares `conform i32 to Tripler`
  and `conform i32 to Tripler2`, both with `Triple`; `x.Triple()` is SEM390
  whether the consumer imports none, one, or (in a sibling module) the other
  interface; `Tripler.Triple(x)` runs; from source and source-free.
- **Foreign heads.** `MakePt().Double()`, `Doubler.Double(p)` and
  `Lib.Twice(MakePt())` with `requires T: Doubler` run across Base, Lib and
  the app, from source and source-free.
- **Budget (measured, stated in the final report).** `bukc measure native
  dogfood/bsum/buk.toml`: build time and managed allocations within noise of
  the base (the eager alternative measured 22.5 s / 18.3 GB against 18.2 s /
  12.2 GB); numeric-policy session imports within noise of the base.
- **Index verification.** A signed bundle whose index names a conformance it
  does not declare is refused; a changed index changes the public contract
  hash.

- **Admission is exact (MR6).** A consumer whose only use of Lib's
  conformances is `x.Quad()` admits exactly `conform i32 to Quad`; one that
  names no member admits none; the semantic-services route and the published
  source-free route admit the same set. The member demand ignores comments and
  string contents. An imported generic that calls a member through a bound on
  a builtin head (`Apply[T] requires T: Tripler`) still reaches its conformance
  through CP5, from source and source-free.
- **Specialization in a generic body (MR8).** `c.Get()` on `c: Crate[U]`
  instantiated at `Crate[i32]` runs the specializing child.
- **Unknown static names on imported types with cases (MR7).** `Choice.Secret`
  and `Choice.Nope` both report SEM056 with the package note, from source and
  source-free.

## Tests

Corpus run and fail cases for the single-package cells; F# multi-package
cases (source and source-free) in `MemberResolutionTests`; projection hostile
tests for the index; a characterization of the closure size of a
Std-dependent source-free compile.

## Documents and ledgers to update

`language/generics-interfaces.md` (drop the two current limits),
`compiler/projection-interface.md` (the conformance index and consumer
selection), `development/decision-log.md` (MR5 status when implemented),
`compiler/diagnostics.md`, `status/language-capabilities.json`, the roadmap
lane rows.

## Flagship use

None required.

## Landed note

- **Budget (measured on this machine, 26 September 2026, while other lanes ran
  tests, so wall times carry that noise).** `bukc measure native
  dogfood/bsum/buk.toml`, base origin/main 1479a428 against the candidate,
  interleaved three times each: managed allocations 12.325/12.326/12.326 GB
  (base) against 12.278/12.285/12.268 GB (candidate, -0.4%); wall
  17.8/18.6/16.4 s against 18.7/17.5/16.8 s (within noise). Before two owner
  fixes (an allocation-free key-grammar check, and one conformance-verification
  context per selected closure instead of one per conformance in
  `SourceFreeDependencies`) the candidate measured +1.2%. Numeric-policy
  imported bytes: 12,724,047 against 12,804,777 (+0.63%, deterministic), which
  is exactly the new `conformance-index` section; bundle and admission counts
  are unchanged. BKI-ENCODING-001 compacts every section, this one included.
- **Found defects (pre-existing, filed in lane G).** A conformance with a
  constant-parameter head ICEs (MIR031) in every call form:
  [CONST-HEAD-DISPATCH-001](CONST-HEAD-DISPATCH-001.md). An explicit method
  type argument on a template method binds the owner's parameter:
  [OWNER-METHOD-ARGUMENTS-001](OWNER-METHOD-ARGUMENTS-001.md). A dependency's
  conformance on a structural head is never published:
  [STRUCTURAL-HEAD-PUBLICATION-001](STRUCTURAL-HEAD-PUBLICATION-001.md). A
  private template member bound to a public generic-head conformance fails
  across packages (MissingSection):
  [PRIVATE-BOUND-MEMBER-PUBLICATION-001](PRIVATE-BOUND-MEMBER-PUBLICATION-001.md).
  A capsule local of a transitive package's iterator type ICEs (MIR019):
  [CAPSULE-TRANSITIVE-TYPE-001](CAPSULE-TRANSITIVE-TYPE-001.md).
- **Review round 1 fixes.** The member demand includes the `for` expansion's
  members (ForLoopMembers); the index lists associated constants; a specialized
  parent routes through the interface only on an open owner and then counts as
  its conformance's slot; the `NoMember` fallback no longer offers conformance
  members (an unmet generic-head prerequisite is a no-member error at the
  call); the `buk.` root is reserved (PRJ008, BKI251); SEM363 and MR7 apply to
  applications a consumer instantiates. Conformance ownership on load is filed
  as [COHERENCE-OWNERSHIP-001](COHERENCE-OWNERSHIP-001.md): the binder does not
  enforce the ownership rule today, and compiler-synthesized finite-scalar
  conversions (`conform i32 to From[Color]`) own neither head nor interface.
