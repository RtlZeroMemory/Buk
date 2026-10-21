// What this file is:
// ProjectionIndexVerify exposes shared raw semantic-index checks.
// What it does:
// Provides bounded declaration, boundary-place and conformance identity verification.
// Why and how:
// This signature exposes no bundle constructor: a structurally sound raw index has no authenticated import authority.
namespace Buk.Semantics

open Buk.Base

module internal ProjectionIndexVerify =
    /// Completed public head comparisons, owned by one immutable admission; no admission authority.
    type PublicConformanceComparisons

    val createPublicConformanceComparisons:
        TypeApplicationContract list -> ConformanceContract list -> PublicConformanceComparisons

    val validBoundaryPlacePathsIndexed:
        Map<StableKey, DeclarationContract> ->
        Map<StableKey, TypeApplicationContract> ->
        bool ->
        ParameterContract list ->
        BoundaryPlace list ->
            bool

    val normalizeScalarConstantWithEvidenceIndexed:
        Map<StableKey, DeclarationContract> ->
        Map<StableKey, TypeApplicationContract> ->
        Map<StableKey, FixedArrayContract> ->
        ConstantEvaluationBudget ->
        (ContentHash -> Result<RelationSummary, BkiError>) ->
        DeclarationContract list ->
        TypeApplicationContract list ->
        FixedArrayContract list ->
        ConformanceContract list ->
        Map<StableKey, StableKey> ->
        Map<StableKey, StableKey> ->
        Map<StableKey, ScalarConstantTermContract> ->
        ScalarConstantTermContract ->
        ConstraintContract list option ->
            Result<ScalarConstantTermContract, BkiError>

    val normalizeScalarConstant:
        ConstantEvaluationBudget ->
        (ContentHash -> Result<RelationSummary, BkiError>) ->
        DeclarationContract list ->
        TypeApplicationContract list ->
        FixedArrayContract list ->
        ConformanceContract list ->
        Map<StableKey, StableKey> ->
        Map<StableKey, StableKey> ->
        Map<StableKey, ScalarConstantTermContract> ->
        ScalarConstantTermContract ->
            Result<ScalarConstantTermContract, BkiError>

    val signatureSelectionEvidenceIndexed:
        Map<StableKey, DeclarationContract> ->
        Map<StableKey, TypeApplicationContract> ->
        Map<StableKey, FixedArrayContract> ->
        Map<StableKey, ScalarConstantTermContract> ->
        Map<StableKey, StableKey> ->
        ConstantEvaluationBudget ->
        (ContentHash -> Result<RelationSummary, BkiError>) ->
        DeclarationContract list ->
        TypeApplicationContract list ->
        FixedArrayContract list ->
        ConformanceContract list ->
            (Set<StableKey> -> ConstraintContract list -> StableKey list -> bool)

    val validBoundaryPlacePaths:
        DeclarationContract list ->
        TypeApplicationContract list ->
        bool ->
        ParameterContract list ->
        BoundaryPlace list ->
            bool

    /// Whether every result-rooted place's path names fields of `resultType`; any other root
    /// is invalid.
    val validResultPlacePaths:
        DeclarationContract list -> TypeApplicationContract list -> StableKey -> BoundaryPlace list -> bool

    val validLockOrderPathsIndexed:
        Map<StableKey, DeclarationContract> ->
        Map<StableKey, TypeApplicationContract> ->
        bool ->
        ParameterContract list ->
        LockOrderSummary ->
            bool

    val executionContract: ExecutionKind -> ExecutionContract
    val effectContract: Set<EffectDomain> -> BlockingPolicy -> EffectContract

    val callableTypeIdentity:
        CallableIdentityFlags ->
        PassingMode ->
        PassingMode list ->
        StableKey list ->
        string ->
        EffectContract ->
        string list ->
        BoundaryAccess list ->
            string

    val callableExecutionIdentity: ExecutionContract -> string
    val tryExactProjectedOwner: Set<StableKey> -> DeclarationContract -> StableKey option

    val validProjectedGenerativeContract:
        DeclarationContract list ->
        TypeApplicationContract list ->
        FixedArrayContract list ->
        ProjectionTypeIndex.ProjectedTypeIndex option ->
        (StableKey * int) list ->
        StableKey option ->
        StableKey list ->
        StableKey option ->
        ConcurrencyPrimitive option ->
        ParameterContract list ->
        (int * TakeFailureDispositionContract list) list ->
        StableKey ->
        StableKey option ->
        ConstraintContract list ->
            bool

    val validDispositionCategory:
        (StableKey -> bool) ->
        (StableKey -> bool) ->
        (StableKey -> bool) ->
        bool ->
        StableKey ->
        TakeFailureDispositionContract ->
            bool

    val conformanceMatchChildren:
        Map<StableKey, TypeApplicationContract> -> StableKey -> StableKey -> (StableKey * StableKey) list option

    val verifySemanticIndex:
        PublicConformanceComparisons option ->
        StableKey ->
        (ContentHash -> Result<RelationSummary, BkiError>) ->
        (ContentHash -> bool) ->
        (ContentHash -> bool) ->
        Set<StableKey> ->
        Set<StableKey> ->
        DeclarationContract list ->
        TypeApplicationContract list ->
        FixedArrayContract list ->
        ConformanceContract list ->
            Result<unit, BkiError>

    val verifySemanticIndexIndexed:
        Map<StableKey, DeclarationContract> ->
        Map<StableKey, TypeApplicationContract> ->
        Map<StableKey, FixedArrayContract> ->
            (PublicConformanceComparisons option
                -> StableKey
                -> (ContentHash -> Result<RelationSummary, BkiError>)
                -> (ContentHash -> bool)
                -> (ContentHash -> bool)
                -> Set<StableKey>
                -> Set<StableKey>
                -> DeclarationContract list
                -> TypeApplicationContract list
                -> FixedArrayContract list
                -> ConformanceContract list
                -> Result<unit, BkiError>)
