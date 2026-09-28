// What this file is:
// The ratchet allowlists of the BA3 architecture gates (FactProducerGateTests).
// What it does:
// Lists, per file and function, today's catch-all arms over IR forms in the core borrow
// producers and in the other fact producers, and today's functions over the 150/60-line ceiling outside the Borrow* modules.
// Why and how:
// Each entry is (file, function, count, reason). "closed" names why the catch-all's answer fails
// closed or is conservative; "open question" marks an arm whose absence answer the audit could
// not settle (BORROW-OWNERS-007 PLAN section 2.2); the follow-up makes each explicit. The gate
// fails on a new site and on an entry whose count is too high, so the lists only shrink.
namespace Buk.Tests

module internal FactProducerGateAllowlist =
    // The core borrow producers' remaining catch-alls: precision recognizers, delegations and
    // the hand-written operator lists that wait for the total operator-loan classifier.
    let coreCatchAlls: (string * string * int * string) list =
        [ "src/Buk.Mir/BorrowAccesses.fs",
          "addValueAccesses",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "allowed",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowAccesses.fs",
          "at",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowAccesses.fs",
          "changeConsumer",
          1,
          "open question: only Pass and call forms consume a change; atomics, structured callback scopes and awaits count as non-consumers"
          "src/Buk.Mir/BorrowAccesses.fs",
          "childCarriersByPoint",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowAccesses.fs",
          "crossingDemands",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "descriptorReads",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "indexed",
          1,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/BorrowAccesses.fs",
          "lentToken",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowAccesses.fs",
          "modes",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowAccesses.fs",
          "movesStableBacking",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "passed",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowAccesses.fs",
          "passing",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowAccesses.fs",
          "readPlaces",
          1,
          "open question: operator write/read effects listed by hand (1039) and non-Pass captures (1034) read nothing; must come from the primitive effect table (BA4) and the capture classifier"
          "src/Buk.Mir/BorrowAccesses.fs",
          "readValuePlaces",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "reserve",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "stableReceiver",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAccesses.fs",
          "unwrapped",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowAffine.fs",
          "affineValueFor",
          1,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/BorrowAffine.fs",
          "argumentElementPlace",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowAffine.fs",
          "branchFacts",
          2,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/BorrowAffine.fs",
          "changed",
          1,
          "open question: only calls change affine roots; MirAtomicOperation and MirStructuredCallbackScope keep facts (audit 262/300)"
          "src/Buk.Mir/BorrowAffine.fs",
          "changedRootsAfterTerminator",
          1,
          "closed: affine facts are over integer locals; a non-invoke terminator writes no integer root except its result, which the store kills"
          "src/Buk.Mir/BorrowAffine.fs",
          "factsAfterInstruction",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowAffine.fs",
          "loaded",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAffine.fs",
          "namesArgumentPlace",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowAffine.fs",
          "parameterIndex",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowAffine.fs",
          "passed",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowAffine.fs",
          "passedLocalRoot",
          1,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/BorrowAffine.fs",
          "pending",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowArguments.fs",
          "checkedElement",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowArguments.fs",
          "children",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowArguments.fs",
          "created",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowArguments.fs",
          "direct",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowArguments.fs",
          "evaluated",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowArguments.fs",
          "lentFacts",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowArguments.fs",
          "modes",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowArguments.fs",
          "passed",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowCalls.fs",
          "compilerKnownLoan",
          1,
          "open question: about 100 unary/binary operators and MirScratchAllocator issue no compiler-known loan; needs the total operator-loan classifier (PointerTake, ScratchAllocator named by the audit; SplitAt/GetDisjointMut handled by BorrowIssue)"
          "src/Buk.Mir/BorrowCalls.fs",
          "compilerKnownLoanSource",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/BorrowCalls.fs", "direct", 1, "open question: unclassified by rule; read the arm"
          "src/Buk.Mir/BorrowCalls.fs",
          "environment",
          2,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant; closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowCalls.fs",
          "isForeign",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowCalls.fs",
          "literal",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowCalls.fs",
          "valueBoundaryAt",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowExports.fs", "function'", 1, "open question: unclassified by rule; read the arm"
          "src/Buk.Mir/BorrowExports.fs",
          "graph",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowExports.fs",
          "mutable",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowExports.fs",
          "recoveredOrigins",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowExports.fs",
          "returned",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowExports.fs",
          "returnedPlaces",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowExports.fs",
          "returns",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowForwarding.fs",
          "borrowedArguments",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowForwarding.fs",
          "canCarryBorrow",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowForwarding.fs",
          "closureSources",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowForwarding.fs",
          "conflicts",
          2,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowForwarding.fs",
          "directlyCarries",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowForwarding.fs",
          "escapingStore",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowForwarding.fs",
          "exactMaterialization",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowForwarding.fs",
          "materializedBorrowedCalls",
          1,
          "open question: calls nested in MirAwait, callable-call arguments, atomics and callback scopes are not found (audit 5449/3169)"
          "src/Buk.Mir/BorrowForwarding.fs",
          "mutable",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowForwarding.fs",
          "ordinaryTerminator",
          1,
          "open question: callable invokes and container terminators are not ordinary"
          "src/Buk.Mir/BorrowForwarding.fs",
          "ordinaryValue",
          1,
          "open question: callable calls and awaited calls are not ordinary: forwarding skips them"
          "src/Buk.Mir/BorrowForwarding.fs",
          "returnedDirectly",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowForwarding.fs",
          "storeAt",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowForwarding.fs",
          "storesDirectBorrow",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowIssue.fs",
          "argumentPlace",
          2,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms; closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowIssue.fs",
          "canonicalDisjointSource",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowIssue.fs",
          "context",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowIssue.fs", "detachedScalar", 1, "closed: false keeps the loan: conservative"
          "src/Buk.Mir/BorrowIssue.fs",
          "evaluation",
          1,
          "open question: only MutableSpanNext evaluates a partition step"
          "src/Buk.Mir/BorrowIssue.fs",
          "initialized",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowIssue.fs",
          "issuePartitionLoans",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowIssue.fs",
          "issueStoredLoans",
          1,
          "open question: element-view loans only for the fixed-array index operators (848); other instructions issue none (1088, selector)"
          "src/Buk.Mir/BorrowIssue.fs", "loan", 1, "open question: only SharedGet is a shared-owner loan"
          "src/Buk.Mir/BorrowIssue.fs",
          "remainingCarrier",
          1,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/BorrowIssue.fs",
          "unverifiedCall",
          2,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowIssue.fs",
          "value",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowIssue.fs",
          "viewed",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowIssue.fs",
          "walk",
          3,
          "open question: capture-dependency walk: a non-callable-typed value (struct holding a closure) yields no captured places; aggregates are covered today by carried-loan forwarding (capture-loan-nested-struct-write passes). MirStructuredChildStart thunk -> [] and MirScopeSpawn fall through: R2 scope, re-verify"
          "src/Buk.Mir/BorrowPlaces.fs",
          "placeWith",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowRecovery.fs",
          "at",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowRecovery.fs",
          "destination",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowRecovery.fs",
          "elementStorageCore",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowRecovery.fs",
          "found",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowRecovery.fs",
          "immutableInitializers",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowRecovery.fs",
          "initializers",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowRecovery.fs",
          "localTypes",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowRecovery.fs",
          "mutable",
          1,
          "open question: loan-origin recovery: forms outside the listed views and calls recover no origin (1172 `()`)"
          "src/Buk.Mir/BorrowRecovery.fs",
          "pending",
          1,
          "open question: call forms other than the three direct kinds report nothing (a callback scope, an await)"
          "src/Buk.Mir/BorrowRecovery.fs",
          "place",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/BorrowRecovery.fs",
          "recoverAggregate",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowRecovery.fs",
          "recoverValue",
          4,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowRecovery.fs",
          "resolve",
          1,
          "open question: shared-retain recovery resolves only the listed wrappers"
          "src/Buk.Mir/BorrowRecovery.fs",
          "resolveAllocation",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowRecovery.fs",
          "resultCall",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/BorrowRecovery.fs",
          "storeCounts",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowRecovery.fs",
          "unknownCaptures",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowSolve.fs",
          "retainedSource",
          3,
          "open question: Shared retain sources only from SharedRetain/CheckedRefCount"
          "src/Buk.Mir/BorrowSolve.fs", "sharedReleasePoints", 1, "open question: only SharedRelease releases"
          "src/Buk.Mir/BorrowTokenReach.fs", "binaryStep", 1, "open question: unclassified by rule; read the arm"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "elementOperation",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "localTypes",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "locals",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "moves",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "projectionRoot",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "retired",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "storeUse",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "terminatorUse",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "wholeMove",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/BorrowTokenReach.fs",
          "writeUse",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirBorrow.fs",
          "argumentTemporaries",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirBorrow.fs",
          "materialized",
          2,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirBorrow.fs",
          "mutableLocals",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirBorrow.fs", "success", 1, "closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirRelationInference.fs",
          "changed",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "changesArgument",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "copiedRawDescriptor",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "derived",
          2,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirRelationInference.fs",
          "elementRoot",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "elementRoots",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "factsComposite",
          1,
          "open question: composite relation facts only for the listed forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "hasCanonicalDisjointOperation",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "inputs",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "mutable",
          4,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "originMode",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirRelationInference.fs",
          "owned",
          1,
          "open question: an owned value has no relation (audit MRI 564, same as HR 828)"
          "src/Buk.Mir/MirRelationInference.fs",
          "place",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "projected",
          1,
          "open question: projection recognition by a partial list"
          "src/Buk.Mir/MirRelationInference.fs",
          "returned",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "returnedLocal",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "rootLocal",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "sourceFactsComposite",
          1,
          "open question: composite source facts only for the listed forms"
          "src/Buk.Mir/MirRelationInference.fs",
          "splitResult",
          1,
          "open question: only the listed split operators are split results"
          "src/Buk.Mir/MirRelationInference.fs",
          "storageView",
          2,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms; closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "storeCounts",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirRelationInference.fs",
          "storedValues",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirRelationInference.fs",
          "unresolved",
          2,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirRelationInference.fs",
          "value",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirRelationInference.fs",
          "wholeStores",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "aliases",
          2,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "changedReceiver",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "coerced",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "declared",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "describesResult",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "descriptor",
          2,
          "open question: unclassified by rule; read the arm; open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "fromValue",
          2,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms; closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "mutableLocals",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "operands",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "origin",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "placeOperands",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "places",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms" ]

    let catchAlls: (string * string * int * string) list =
        [ "src/Buk.Mir/MirFacts.fs",
          "binaryFunctionTargets",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "cancellationTargets",
          3,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirFacts.fs",
          "checkedPredecessorValue",
          2,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/MirFacts.fs",
          "cleanupTarget",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirFacts.fs",
          "direct",
          3,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms; closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFacts.fs",
          "discharge",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirFacts.fs",
          "heldPlace",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "initializationDescriptor",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "instruction",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFacts.fs",
          "instructionFacts",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFacts.fs",
          "lendsHeldWriteToken",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "mutablePlace",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFacts.fs",
          "mutablePlaceOrScopedCallable",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFacts.fs",
          "mutatorRetention",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "rootAndPath",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "snapshotSource",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirFacts.fs",
          "snapshotSources",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFacts.fs",
          "terminator",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "terminatorFacts",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "unaryFunctionTargets",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFacts.fs",
          "validDischargeAddress",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFacts.fs",
          "validIntrinsicCleanup",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFacts.fs",
          "valueFacts",
          1,
          "open question: unlisted value forms contribute no effect facts (check that children are folded)"
          "src/Buk.Mir/MirFacts.fs",
          "valueHasCheckedIndex",
          1,
          "closed: precision recognizer: absence takes the conservative path (no narrowing, whole place, unknown index)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "authenticatedProjection",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "callValue",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "captureModes",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/MirFlowVerification.fs", "changedRoots", 1, "open question: an unlisted form changes no root"
          "src/Buk.Mir/MirFlowVerification.fs",
          "checkedValue",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "claimInvokeOwners",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirFlowVerification.fs",
          "consumesLeft",
          1,
          "open question: an unlisted binary operator consumes neither operand"
          "src/Buk.Mir/MirFlowVerification.fs", "containsLoad", 1, "open question: absence answer for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "declarations",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "dependsOnCasePayload",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "dependsOnOtherCasePayload",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "discharge",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "hasUnauthenticatedPanicCall",
          1,
          "open question: absence answer for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "hasUncheckedOperation",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs", "inheritedFacts", 1, "open question: an unlisted form inherits no facts"
          "src/Buk.Mir/MirFlowVerification.fs",
          "invalidDispatch",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "invokeValues",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs", "mayChangeEnvironment", 1, "closed: recurses through MirValue.children"
          "src/Buk.Mir/MirFlowVerification.fs", "merge", 1, "closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "mutable",
          3,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; open question: absence answer (no loan/access/place/fact) for unlisted forms; closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "nextFacts",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/MirFlowVerification.fs",
          "outgoingOwnership",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "ownership",
          1,
          "open question: an unlisted value form passes the ownership walk unchanged (Ok available)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "ownershipArguments",
          2,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true); closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "passed",
          3,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true); closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/MirFlowVerification.fs",
          "place",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "predecessors",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "provenanceTypes",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "retiringOwner",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirFlowVerification.fs",
          "rootLocal",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "scratchLocals",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "stores",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "suspendPoints",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "terminatorValues",
          1,
          "closed: duplicate of the canonical terminator traversal: replace by MirTerminator.values"
          "src/Buk.Mir/MirFlowVerification.fs",
          "transitiveOnly",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFlowVerification.fs", "usesLocal", 1, "open question: absence answer for unlisted forms"
          "src/Buk.Mir/MirFlowVerification.fs",
          "validCleanupValue",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "validEdges",
          1,
          "closed: validity predicate: an unlisted form is rejected (fails closed)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "validExpandedCleanupInstruction",
          5,
          "closed: validity predicate: an unlisted form is rejected (fails closed); closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "validPath",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "validProvenanceInstruction",
          5,
          "closed: validity predicate: an unlisted form is rejected (fails closed); closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Mir/MirFlowVerification.fs",
          "validStorageDischarge",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "values",
          2,
          "closed: selects named instruction/statement forms; every other form carries none of this fact; closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifiedCaptures",
          1,
          "closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyControlledExit",
          1,
          "closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyInvokeArguments",
          2,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant; closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyStorageCreate",
          1,
          "closed: fails closed (error, invariant or problem)"
          "src/Buk.Mir/MirFlowVerification.fs",
          "writeToken",
          1,
          "closed: argument without a passing form: unreachable, MIR032 rejects it; make it an invariant"
          "src/Buk.Mir/MirModel.fs",
          "isStaticConstant",
          1,
          "closed: false is conservative: the value needs a caller-owned place"
          "src/Buk.Mir/MirModel.fs",
          "typeOperands",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Mir/MirModel.fs",
          "valueEffect",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "borrowedBound",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "boundSubject",
          2,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true); closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "boundValue",
          5,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "coerceCallableArgument",
          2,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true); closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "elementLocals",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "externalFieldAuthority",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "failureValue",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "initializerProblem",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "isBorrowed",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "known",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "left",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs", "moved", 1, "open question: unclassified by rule; read the arm"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "negatedPatternLocals",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "outgoing",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "ownsFreshResult",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "payload",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "previousPatternSubjects",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "reject",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "requireDischarge",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "requirements",
          1,
          "closed: fails closed (error, invariant or problem)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "restoreNegatedBindings",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "result",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "resultType",
          2,
          "closed: fails closed (error, invariant or problem)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "right",
          2,
          "closed: fails closed (error, invariant or problem); closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "snapshotPlace",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "start",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "statements",
          1,
          "closed: fails closed (error, invariant or problem)"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "terminalRoot",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BodyBinding.fs",
          "value",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "applicationExpressionLocals",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "applicationStatementLocals",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "capturedFailures",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "changedReceiver",
          1,
          "open question: pointer-unary operations with RetiresLocal are not a change (unsafe only)"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "conditionCanReturnWithFacts",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "containsBreakForCurrentLoop",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "expand",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "expressionDivergesWithFacts",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "expressionDrainTargets",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "expressionLocals",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "mayExitBeforeStorage",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "own",
          2,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "owningClosureCandidates",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "placeRoot",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "retainedOwnerLocals",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "statementCalls",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "statementDeferredTargets",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "statementDivergesWithFacts",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "statementDrainTargets",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "statementInterfaceCalls",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "staysInCurrentLoop",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "throughIndex",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/BoundFlow.fs",
          "transferRequirements",
          3,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/ClosureBinding.fs",
          "repeatableGeneration",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/ClosureBinding.fs",
          "visit",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "analyzeExpression",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "behavior",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "directTakenLocal",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "dispositions",
          2,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms; closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "expressionFacts",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "expressionSafe",
          3,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "mutable",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "pushStatements",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "statement",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "statementFacts",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "statementSafe",
          3,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Hir/HirBorrowedFacts.fs",
          "next",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Hir/HirBorrowedFacts.fs",
          "statementExpressions",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Hir/HirBorrowedFacts.fs",
          "stores",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Hir/HirBorrowedFacts.fs",
          "subjectRoot",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirModel.fs",
          "children",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirModel.fs",
          "expressionEffect",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "arguments",
          3,
          "closed: fails closed (error, invariant or problem); closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "authorityConflict",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "cleanupOwnerUsedWithFacts",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "continues",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "deferredReadsWithFacts",
          1,
          "open question: unlisted forms read nothing in a defer"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "directNegated",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "effects",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "hasCapturedExit",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "introduced",
          1,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "known",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "next",
          4,
          "closed: selects named instruction/statement forms; every other form carries none of this fact"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "oldEmpty",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "outgoing",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "owner",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "ownershipExpressionCoreWithFacts",
          1,
          "open question: an unlisted expression passes the ownership walk unchanged (Ok available)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs", "place", 1, "open question: unlisted forms have no place"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "propagates",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "refine",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "retiredLocalsWithFacts",
          1,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "retiringOwner",
          2,
          "closed: delegates to a total traversal or producer; the explicit arm lists the forms and calls it; closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "rootPlace",
          1,
          "open question: argument-conflict root place: unlisted forms have none (HIR027)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "singleFieldOwnerWithFacts",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "singleFieldRoot",
          1,
          "open question: absence answer (no loan/access/place/fact) for unlisted forms"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "storedType",
          1,
          "closed: identity or conservative default (no wrapper to strip, keeps the value, or answers true)"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "verifyCleanupExpressionCoreWithFacts",
          1,
          "open question: an unlisted expression passes cleanup verification unchanged (Ok state)" ]

    let sizes: (string * string * int * string) list =
        [ "src/Buk.Mir/MirRelationInference.fs",
          "inferFrom",
          1,
          "over the ceiling (top 1239 lines); split by the follow-up"
          "src/Buk.Mir/MirRelationInference.fs",
          "factsComposite",
          1,
          "over the ceiling (nested 101 lines); split by the follow-up"
          "src/Buk.Mir/MirRelationInference.fs",
          "sourceFactsComposite",
          1,
          "over the ceiling (nested 102 lines); split by the follow-up"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "witnessedAccesses",
          1,
          "over the ceiling (top 335 lines); split by the follow-up"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "produceWithBudget",
          1,
          "over the ceiling (top 228 lines); split by the follow-up"
          "src/Buk.Mir/MirSummaryScheduler.fs",
          "refinementViolations",
          1,
          "over the ceiling (top 172 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyFunction",
          1,
          "over the ceiling (top 3024 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "invokeValues",
          1,
          "over the ceiling (nested 144 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyFormWithMode",
          1,
          "over the ceiling (nested 64 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyStorageCreate",
          1,
          "over the ceiling (nested 111 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "simulate",
          1,
          "over the ceiling (nested 1782 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "checkInstruction",
          1,
          "over the ceiling (nested 495 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "aggregateStoreAuthority",
          1,
          "over the ceiling (nested 103 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "verifyControlledExit",
          1,
          "over the ceiling (nested 125 lines); split by the follow-up"
          "src/Buk.Mir/MirFlowVerification.fs",
          "checkTerminator",
          1,
          "over the ceiling (nested 915 lines); split by the follow-up"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "expressionFacts",
          1,
          "over the ceiling (nested 69 lines); split by the follow-up"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "validateEffects",
          1,
          "over the ceiling (top 167 lines); split by the follow-up"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "finalizedInterfaces",
          1,
          "over the ceiling (nested 61 lines); split by the follow-up"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "analyzeTake",
          1,
          "over the ceiling (top 316 lines); split by the follow-up"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "analyzeParameter",
          1,
          "over the ceiling (nested 195 lines); split by the follow-up"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs",
          "analyzeExpression",
          1,
          "over the ceiling (nested 134 lines); split by the follow-up"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "sequence",
          1,
          "over the ceiling (nested 70 lines); split by the follow-up"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "next",
          3,
          "over the ceiling (nested 61 lines, nested 77 lines, nested 270 lines); split by the follow-up"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "ownershipExpressionCoreWithFacts",
          1,
          "over the ceiling (top 549 lines); split by the follow-up"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "verifyCleanupExpressionCoreWithFacts",
          1,
          "over the ceiling (top 155 lines); split by the follow-up"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs",
          "verifyOwnershipStatementsWithFacts",
          1,
          "over the ceiling (top 410 lines); split by the follow-up" ]
