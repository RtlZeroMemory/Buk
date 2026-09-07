namespace Buk.Mir

[<RequireQualifiedAccess>]
module Pipeline =
    let valueChildren = MirValue.children
    let valueHasCheckedIndex = MirCore.valueHasCheckedIndex
    let blockHasCheckedIndex = MirCore.blockHasCheckedIndex
    let infer = MirCore.infer
    let inferWithWork = MirCore.inferWithWork
    let lower = MirCore.lower
    let instantiate = MirTransforms.instantiate
    let instantiateWithWork = MirTransforms.instantiateWithWork
    let specialize = MirTransforms.specialize
    let specializeWithWork = MirTransforms.specializeWithWork
    let primitive = MirTransforms.primitive
    let primitiveWithWork = MirTransforms.primitiveWithWork
    let codegenReady = MirTransforms.codegenReady
    let codegenReadyWithWork = MirTransforms.codegenReadyWithWork
    let value = MirTransforms.value
    let builtins = MirTransforms.builtins
    let nativeThreadTemplates = MirTransforms.nativeThreadTemplates
    let fingerprint = MirTransforms.fingerprint
    let verifiedFingerprint = MirTransforms.verifiedFingerprint
    let dump = MirTransforms.dump
    let borrowConflicts = MirBorrow.borrowConflicts
    let borrowConflictsWithWork = MirBorrow.borrowConflictsWithWork
    let borrowRelationExplanations = MirBorrow.borrowRelationExplanations
    let borrowConflictOrigins = MirBorrow.borrowConflictOrigins
    let suspensionConflicts = MirBorrow.suspensionConflicts
    let suspensionConflictsWithWork = MirBorrow.suspensionConflictsWithWork
    let tryAdmitUnchecked = MirCore.tryAdmitUnchecked
    let tryAdmitSemanticGenericUnchecked = MirCore.tryAdmitSemanticGenericUnchecked
    let tryAdmitInstantiatedUnchecked = MirTransforms.tryAdmitInstantiatedUnchecked
    let tryAdmitCodegenReadyUnchecked = MirTransforms.tryAdmitCodegenReadyUnchecked
