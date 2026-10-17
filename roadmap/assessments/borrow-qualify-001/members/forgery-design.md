# FORGERY design note (T5.2, T5.3)

**Owners.** Tests only, plus `status/compiler-primitives.json` (evidence rows) and
`language/borrowing.md` (trust-boundary citation). No compiler owner changes unless a
forgery is admitted; then BLOCKED with the program, and the fix goes to its owner.

**Per-identity evidence (T5.2).** New class `PrimitiveForgeryBreadthTests`
(`tests/Buk.Tests/PrimitiveForgeryBreadthTests.fs`, own test-affinity rule). Three theories,
HIR, MIR and descriptor, whose `MemberData` rows are the stable keys of the five catalogs
(`BuiltinTypeIdentity`, `BuiltinProtocolIdentity`, `AuthenticatedTypeIdentity`,
`AuthenticatedProtocolIdentity`, `TrustedPrimitive`). Each row dispatches by an exhaustive
match on the identity, so a new identity is a compile error until it has a forging form.
Each row asserts its exact code and its genuine twin (the same body unforged) admitted.
New attribute `PrimitiveIdentityEvidence(dimension, testId)`; the governance test in
`CompilerPrimitiveInventoryTests` evaluates the theory's MemberData and requires its rows to
equal the family identities. `PrimitiveFamilyEvidence` is refused for the three forgery
dimensions (it claims identities a test may not touch). The inventory's forgery
`representativeIdentities` become the full identity lists of the new test ids.

**Borrow-fact descriptor matrix (T5.2, F7).** A genuine self-contained library L (Cell, Holder,
SplitView, SplitBoth with `disjoint`, a shared view accessor) is built natively; consumer runs
42 from source and source-free, and a violating consumer is rejected with the genuine `.bki`.
Rows (atom kind x invariant class): authentication (byte edit of a relation section, attacker
signer) and structural (re-emit of a malformed atom: contradictory `Disjoint`, a place outside
the signature, an empty source set, a non-result `Disjoint`). Rows are data; later atoms
(PriorBackedBy, Reclaimed, CRS1, joins A/B/B0, T2.12b) are new rows at MERGE-BASE.
FN7: a well-formed change under the trusted signer is recorded as the producer-trust boundary.

**T5.3.** L doubles as the positive pin (source-deleted SplitBoth, accepted source-free, native
and oracle). The negative pin builds a library whose SplitBoth returns the same index twice:
the build fails with MIR061 from `disjointAuthenticated`. `borrowing.md` cites both tests.

**Contracts from others.** RELATIONS/OWNERSHIP/RESIDUALS/JOINS/EXITS: the atom spelling and
the expected importer code for each new atom, at MERGE-BASE.

**Risks.** (1) A descriptor form may be accepted for some primitive (the verifier checks
contract shape, not authority): then the row picks a shape that violates that primitive's
contract; if no form is refused, that is a finding (BLOCKED), never a skipped row.
(2) Builtin protocols other than Allocator have no HIR/MIR carrier of their own; they resolve
to an authenticated identity. QUESTION sent; default = resolution rows, no cannot-forge.

**KILL.** Two failed approaches to one family's forging form stop that row with data.

**Evidence.** Focused class + governance + touched classes in both verification modes;
native runs (plain and oracle) for L; `Slice=architecture`; `check`.
