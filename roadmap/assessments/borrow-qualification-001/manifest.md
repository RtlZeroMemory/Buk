# BORROW-QUALIFICATION-001 repair and evidence manifest

Base: `915bc76fc9dcd1ad78703fe5197178ee92ba55c2` (PR59).
This slice reconciles the original finite borrow completion inventory and runs
the final supported-core qualification. PR48–59 implementation/review evidence
is reused within its exact scope; the dated historical inputs remain unchanged.

## i18 invariant and owning repair

Authenticated machine builtins have the size selected by
`Buk.Codegen.ValueLayout.tryBuiltin`, whether their nominal Std declarations
are loaded or the bootstrap builtin is used without Std. The storage-types
inventory admits no-Std StringView; its descriptor layout is16 bytes/alignment8.
LLVM must consume that same policy when sizing allocation elements.

The original `i18-llvm-ownedarray-stringview-nostd.buk` is preserved unchanged.
The freshly built base reproduces CMP001 in
`.buk/reviews/borrow-qualification-001/base-pr59-i18/snapshot.json`.
`LlvmTypes.sizeOf` duplicates builtin sizes but omits StringView and indexes an
absent nominal layout. Its allocation consumer is `LlvmTerminators`.

Replace the duplicate table with `ValueLayout.tryBuiltin` using the admitted
target; nominal types still require their exact planned layout. A target-policy
error remains an invariant at this already-admitted backend boundary. No source
refusal, primitive, verifier relaxation or compatibility route is added.

The bounded regression matrix includes the original compile/exit42, no-Std
OwnedArray zero/two elements with actual StringView byte/count observations,
generic initializer specialization, Box payload sizing, live backing mutation
refusal and last-use acceptance. A public generic producer is exercised through
the existing genuine published-artifact driver. Existing target/C scalar and
nominal-layout tests cover unchanged sibling policy. The repair changes sizing,
not resource cleanup; cleanup claims use native counters in the assigned
composition fixtures and prerequisite evidence.

## Final scope and exclusions

Keep the raw whole store and all three historical probe directories beside
individual source/oracle reconciliation and a separately executable corrected
scope. The canonical PR54 judge/comparator stays unchanged. Unsupported features
and conservative precision limits receive a concrete program, contract reason,
current owner and named next work; they do not count as validated behavior.
The sole named linkage exception is CALLABLE-THUNK-LINK-001/LNK006.

After required repairs and reconciliation, freeze tracked files for one full
suite, planned deterministic triples/twins plus fixed regressions, required
cheap gates, exact whole comparisons, bounded source-unavailable artifacts and
the three existing-fixture iterator/callback/runtime compositions. No extra
seed or unrestricted census. Three independent Sol6.1 XHIGH reviewers assess
semantic reconciliation, canonical ownership/standards and exact evidence.
