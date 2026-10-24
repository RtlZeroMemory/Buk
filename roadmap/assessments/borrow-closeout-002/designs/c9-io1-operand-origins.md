# C9 IO-1: operand-level origins of inline calls (design note, BORROW-CLOSEOUT-002 C9)

Census rows `diagnostic/io-1-inline-call-origins` (DIAG IO-1, IO-A). Status: GO (CO-R82), implemented in the variant ruled by CO-R108 (see "As built" at the end).

**Invariant (one sentence).** Every diagnostic located at a MIR point whose access, loan or rule comes from a
value nested inside the point's instruction (an inline call, a BA13 panic-free operation) is located at that
value's own source range when lowering recorded one, and at the point's statement otherwise; an origin never
changes what is accepted, what is computed or any semantic identity.

**Today.** `MirSourcePoint = {FunctionId; BlockId; Index; Origin}` locates an instruction index. An inline call
is a `MirValue` nested in an instruction (`MirInitializeLocal(x, F(G(a), H(b)))`); it has no identity, so
`BorrowDiagnostics.sourcePoint` falls back to the nearest earlier point (the statement). C9 already repaired the
cases where the value starts its own block: a match/catch arm value is its own point (g4b2b3), and IO-4 locates
a block at the statement it was created for.

**Record.** A new list `MirBody.OperandOrigins: MirOperandOrigin list`, `{FunctionId; BlockId; Index;
Operand: int list; Origin: TextRange}`, beside `SourcePoints` (not inside it, so every reader of points is
unchanged). `Operand` is the path of the value inside the instruction or terminator, in the order of
`MirInstruction.values` / `MirTerminator.blockValues` and then `MirValue` children (one canonical enumerator,
`MirOperandPath.children`, new, ~40 lines, beside `MirInstruction.values` in MirModel).

**Who records it.** `MirLowering.lowerExpression`: a `HirCall`, `HirInterfaceCall`, `HirCallableCall` or BA13
panic-free operation lowered to a value (not a terminator) records its HIR origin against the instruction that
finally holds it. Lowering does not know the final path while it builds the value, so it records
`value -> origin` in a lowering-local table keyed by reference (`HashIdentity.Reference`, the values are fresh
records), and at body end one walk over each instruction's operands resolves the paths (cost: one pass over
operands; no change to instructions, locals or terminators). Retracted or renamed instructions
(`retractInstruction`, guard copies) shift the index exactly as source points do (same helper).

**Who carries it.** The access, loan and rule facts already carry `(BlockId, index)`. The ones derived from a
nested value gain `Operand: int list option`: `BorrowAccesses` (accesses of call arguments), `BorrowIssue`
(loans issued by a call value) and `RelationInput`'s points stay unchanged (the solver sees the same points; the
operand path rides on the conflict witness only: `BorrowConflict.ConflictOperand`, `SourcedBorrowConflict`).

**Who resolves it.** `BorrowDiagnostics.sourcePoint` (called from `Pipeline.locateSourceViolation`): with an
operand path, the operand origin at `(block, index, path)` or its nearest recorded ancestor path, else today's
point. `MirSourceDiagnostics` is unchanged (it reads the located ranges).

**Identity and work.** Origins are presentation facts: `OperandOrigins` is excluded from MIR fingerprints and
body identity exactly as `SourcePoints` are (check `MirFacts`/body replay key: the replayed body carries them
as data, never hashed), so no artifact, `.bki`, cache key, codegen golden or `mirWork` count moves
(`mirWork` counts solver/recovery units, which do not read origins). Evidence: numeric policy mirWork exact,
`BodyReplayTests`, `BodyReuseParityTests`, codegen goldens unchanged.

**Position moves.** Every diagnostic whose witness is a nested call value moves from its statement to the call
(expected: tens of corpus headers, mostly SEM202/SEM125/SEM351 in `fail/borrow-*`, `fail/memory-safety*`, and the
BA13 relabelled fixtures, which regain their original columns). Re-pin by script
(`roadmap/assessments/borrow-closeout-002/members/c9-io1-repin.py`): run the corpus once under shadow-assert,
take each case whose only difference is a position of an expected code (same codes, same count), rewrite its
header position and append one attribution line to the matrix (`case: old -> new, IO-1`); any code or count
difference stops the script (verdict move: not allowed). Explain goldens re-captured only for fixtures whose
diff is a location, each attributed.

**Size.** ~300-450 lines: MirModel (~60), MirLowering (~80), BorrowAccesses/BorrowIssue witness path (~100),
BorrowDiagnostics resolution (~40), fact-producer gate allowlist if needed, tests (~80: a nested-call conflict
pinned at its call; an identity test that OperandOrigins do not change the MIR fingerprint), plus the re-pin
script. Risk: a fact path that drops the operand falls back to today's location (never worse).

**As built (CO-R108 variant).** No fact producer carries an operand path. `MirModel.MirOperandOrigin
{Point; Call}` records, per instruction index, the pre-order ordinal of a value-level call among the call forms
there (`MirOperandOrigins.calls`, read through `BorrowForms.call`) with the call's HIR origin; lowering registers
each call value by reference in `lowerExpression` and `MirOperandOrigins.record` resolves ordinals once per body
before the local renaming (the ordinal survives renames and the retained body product, which carries the list
beside its source points). `BorrowDiagnostics.operandOrigin` resolves a conflict's location (the change: the
`Source` root; the issue, at the instruction before its point: the `Source` root; the later use: the `Item` root)
to the deepest recorded call whose operands hold every load of that local; any load outside it keeps the
statement. Identity: `OperandOrigins` is outside the declaration digest (the emission planner's key) and no
verifier, fact producer or backend names it (MirVerifierTests "operand origins change no verdict input,
declaration digest or backend input", which also admits a stripped body); the body's full structural fingerprint
hashes it exactly as it hashes `SourcePoints`. Not covered: BA13 panic-free operations (an index is not a call
form), and rule violations (SEM351/SEM358) keep their statement points.
