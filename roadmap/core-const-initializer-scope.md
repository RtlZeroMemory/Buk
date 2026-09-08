# CORE-CONST-001 — associated initializer lexical scope

This bounded constituent repairs REC-5263-03 after output-integrity publication
`bc232367f1913e444bf0479aa98087fe0fd70e1a`. Select semantic-generics-interfaces,
with scope/cache, projection and native checks. Native authority and report
output integrity are published; index admission is the next independent repair.

Interface defaults and conformance constant initializers must preserve their
owner's lexical type identities. A module type or alias named Self or T cannot
redirect an abstract reference. Conformance Self denotes the actual target.
Reuse Binding's existing name substitutions and SemanticContext identities in
the isolated initializer binder, then retain ordinary typed Meta evaluation.
No new evaluator, generic identity allocation or dependent-value implementation.

Compare collisions, aliases and absence neighbors; retain uniform defaults,
conformance values, exact substituted slot typing and unsupported dependent
refusals. Validate normalized metadata/API identity and source-deleted native
consumers. Existing generic-interface breadth limits remain independent.

The initializer binder now accepts its owner's existing lexical substitution
alongside the real generic parameters. Interface Self retains its existing
abstract identity; conformance Self retains its concrete target. The same map
classifies nominal syntax: represented definitions remain eligible for nominal
methods/cases, while abstract names hide colliding module owners. Ordinary
constants retain their owner parameters and the existing typed Meta evaluator.

The original nine regressions reproduced seven failures, including selection of
99 from a colliding module Self instead of target Seed 42. The first correction
left one inconsistent case-selection diagnostic; shared lexical classification
removed it. Independent review then identified concrete Self method/case paths:
three Self forms failed while the three explicit-owner neighbors passed in
`a9132729adad47969e47b35d6cf04963`. The classification now preserves represented
nominal definitions, including materialized generic owners.

Scope checks compare module structs, aliases and absence neighbors. Generic
interface defaults still stop at the existing SEM108 admission gate; those
neighbors do not execute initializer binding or prove generic-interface breadth.
Typed skipped calls/cases compare Self with explicit owners. Projection compares
normalized Self.Seed with literal 42 and retains changed-value API differences.
The native fixture deletes producer and entry sources, imports the published
bundle in the same process, asserts normalized associated metadata and executes
generic dispatch. Metadata assertions establish the scalar value; native exit 42
alone is not its oracle. No fresh-process compiler qualification is claimed.

The final focused filter passed 104 tests with zero skips on Windows in
`b4b12384b10e44eda33a0f4815aaf512` and Linux in
`91ede9f1d7fb47aca39081340c578e46`. Both include the lexical, scalar, generic
inherent-owner, normalized-API and source-deleted native checks. Linux used image
`sha256:127b8c8043080d7ba32f01ec8c50c16d89a5586c1cb8562154e78ccebc405e31`;
host restoration completed. An earlier Linux build was rejected because the
writer changed tracked evidence files during the build; it supplies no passing
test evidence. The rerun held inputs fixed.

Concrete Self with a missing member now reports SEM056, matching its explicit
owner; abstract Self still reports SEM015. This follows resolved owner identity
rather than preserving the old unknown-Self error for a concrete target.

The slice requires three settled independent read-only reports and a matching
semantic-generics-interfaces receipt before publication. Wider constant/static
positions, indexing, inference and whole-Std outcomes remain open; existing
518 numeric violations are unchanged. Index type/place admission is next.
