// What this file is:
// The public MIR pipeline facade and admitted-output renderer.
// What it does:
// Routes phase transitions through MirAdmission and exposes existing observations.
// Why and how:
// Raw workers remain below admission; rendering reads only the admitted value.
namespace Buk.Mir

open Buk.Base

[<RequireQualifiedAccess>]
module Pipeline =
    let valueChildren = MirValue.children
    let valueHasCheckedIndex = MirFacts.valueHasCheckedIndex
    let blockHasCheckedIndex = MirFacts.blockHasCheckedIndex
    let infer = MirRelationInference.infer
    let inferWithWork = MirRelationInference.inferWithWork
    let lower = MirAdmission.lower
    let lowerWithWork = MirAdmission.lowerWithWork
    let lowerUnderPolicy = MirAdmission.lowerUnderPolicy
    let contracts = MirAdmission.contracts
    let verifiedContracts = MirAdmission.verifiedContracts
    let checkedContracts = MirAdmission.checkedContracts
    let resultOriginsProblems = MirAdmission.resultOriginsProblems
    // The policy-less transitions are Paranoid conveniences for tests and tools; every src/ caller
    // uses the explicit-policy `...WithWork` forms (ruling R26, enforced by an architecture test).
    let instantiate = MirAdmission.instantiate
    let instantiateWithWork = MirAdmission.instantiateWithWork
    let specialize = MirAdmission.specialize
    let specializeWithWork = MirAdmission.specializeWithWork
    let primitive = MirAdmission.primitive
    let primitiveWithWork = MirAdmission.primitiveWithWork
    let codegenReady = MirAdmission.codegenReady
    let codegenReadyWithWork = MirAdmission.codegenReadyWithWork
    let codegenReadyWithChain = MirAdmission.codegenReadyWithChain
    let value = MirAdmission.value
    let builtins = MirAdmission.builtins
    let nativeThreadTemplates = MirAdmission.nativeThreadTemplates

    /// The capture parameters of each closure body that only closure thunks call.
    let closureCaptureParameters (body: UncheckedMir) =
        MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body body.Functions

    let fingerprint = MirAdmission.fingerprint
    let verifiedFingerprint = MirAdmission.verifiedFingerprint
    let verifiedDeclarationFingerprint = MirAdmission.verifiedDeclarationFingerprint
    let reuseCounts = MirAdmission.reuseCounts
    let workTrace = MirAdmission.workTrace
    let verifiedWorkTrace = MirAdmission.verifiedWorkTrace
    let verifiedReuseCounts = MirAdmission.verifiedReuseCounts
    let shadowRejections = MirAdmission.shadowRejections
    let verifiedShadowRejections = MirAdmission.verifiedShadowRejections

    let semanticGenericRejectionsWithWork =
        MirAdmission.semanticGenericRejectionsWithWork

    let borrowRelationExplanations = MirAdmission.borrowRelationExplanations
    let suspensionConflictsWithWork = MirAdmission.suspensionConflictsWithWork
    let locateSourceViolation = MirAdmission.locateSourceViolation
    let tryAdmitUnchecked = MirAdmission.tryAdmitUnchecked
    let tryAdmitSemanticGenericUnchecked = MirAdmission.tryAdmitSemanticGenericUnchecked
    let tryAdmitInstantiatedUnchecked = MirAdmission.tryAdmitInstantiatedUnchecked
    let tryAdmitSpecializedUnchecked = MirAdmission.tryAdmitSpecializedUnchecked
    let tryAdmitPrimitiveUnchecked = MirAdmission.tryAdmitPrimitiveUnchecked
    let tryAdmitCodegenReadyUnchecked = MirAdmission.tryAdmitCodegenReadyUnchecked

    let dump admitted =
        let body = MirAdmission.value admitted
        let value (value: MirValue) = sprintf "%A" value.Kind

        let initializationText plan =
            plan
            |> Option.map (fun plan ->
                $" initialize-prefix func#{FunctionId.value plan.Initializer}"
                + (plan.Panic
                   |> Option.map (fun block -> $" panic bb{BlockId.value block}")
                   |> Option.defaultValue ""))
            |> Option.defaultValue ""

        let terminator =
            function
            | Some(MirReturn result) -> $"return {value result}"
            | Some(MirFail result) -> $"fail {value result}"
            | Some(MirInvoke(target, _, success, failure)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirInvokeNoPanic(target, _, success)) ->
                $"invoke-no-panic func#{FunctionId.value target} bb{BlockId.value success}"
            | Some(MirInvokePanic(target, _, success, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                "callable-invoke bb"
                + string (BlockId.value success)
                + (failure
                   |> Option.map (fun block -> " fail bb" + string (BlockId.value block))
                   |> Option.defaultValue "")
                + (panic
                   |> Option.map (fun block -> " panic bb" + string (BlockId.value block))
                   |> Option.defaultValue "")
            | Some(MirInterfaceInvoke(_, _, target, _, success, failure, _)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirInterfaceInvokeNoPanic(_, _, target, _, success, _)) ->
                $"interface-invoke-no-panic func#{FunctionId.value target} bb{BlockId.value success}"
            | Some(MirInterfaceInvokePanic(_, _, target, _, success, panic, _)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, success, failure, panic, _)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirBoxCreate(_, _, _, success, failure, initialization)) ->
                $"box-create bb{BlockId.value success} fail bb{BlockId.value failure}"
                + initializationText initialization
            | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
                $"system-box-allocate bb{BlockId.value success} fail bb{BlockId.value failure}"
                + initializationText initialization
            | Some(MirListReserve(_, _, success, failure)) ->
                $"list-reserve bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSystemListReserve(_, _, success, failure)) ->
                $"system-list-reserve bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSmallListAdd(_, _, success, failure)) ->
                $"small-list-add bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSmallListSet(_, _, _, success, failure)) ->
                $"small-list-set bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirCheckedBinary(_, operation, _, _, success, panic)) ->
                $"checked-{operation} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirCheckedBinaryFailure(_, operation, _, _, _, _, _, success, failure, _, _)) ->
                $"checked-{operation} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirCheckedRefCount(operation, _, _, success, panic)) ->
                $"checked-{operation} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirTryResult(_, _, success, _, failure)) ->
                $"try-result bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some MirPanic -> "panic"
            | Some MirTrap -> "trap"
            | Some(MirGoto target) -> $"goto bb{BlockId.value target}"
            | Some(MirBranch(condition, yes, no)) ->
                $"branch {value condition} bb{BlockId.value yes} bb{BlockId.value no}"
            | Some MirUnreachable -> "unreachable"
            | None -> "invalid"

        let functions =
            body.Functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block -> $"bb{BlockId.value block.Id}: {terminator block.Terminator}")
                    |> String.concat "\n" in

                $"func#{FunctionId.value function'.FunctionId}\n{blocks}\n")
            |> String.concat ""

        $"mir CodegenReady {body.ModuleName}\n{functions}"
