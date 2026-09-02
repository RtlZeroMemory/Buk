namespace Buk.Mir

[<RequireQualifiedAccess>]
module Pipeline =
    let valueChildren = MirValue.children
    let valueHasCheckedIndex = MirCore.valueHasCheckedIndex
    let blockHasCheckedIndex = MirCore.blockHasCheckedIndex
    let infer = MirCore.infer
    let lower = MirCore.lower
    let instantiate = MirTransforms.instantiate
    let specialize = MirTransforms.specialize
    let primitive = MirTransforms.primitive
    let codegenReady = MirTransforms.codegenReady
    let value = MirTransforms.value
    let builtins = MirTransforms.builtins
    let nativeThreadTemplates = MirTransforms.nativeThreadTemplates
    let fingerprint = MirTransforms.fingerprint
    let verifiedFingerprint = MirTransforms.verifiedFingerprint
    let dump = MirTransforms.dump
    let borrowConflicts = MirBorrow.borrowConflicts
    let borrowRelationExplanations = MirBorrow.borrowRelationExplanations
    let borrowConflictOrigins = MirBorrow.borrowConflictOrigins
    let tryAdmitUnchecked = MirCore.tryAdmitUnchecked
    let tryAdmitSemanticGenericUnchecked = MirCore.tryAdmitSemanticGenericUnchecked
    let tryAdmitCodegenReadyUnchecked = MirTransforms.tryAdmitCodegenReadyUnchecked
