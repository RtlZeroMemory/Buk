// What this file is:
// The Hir public facade.
// What it does:
// Exposes raw lowering, checked admission and stable inspection entry points.
// Why and how:
// Implementation belongs to the earlier domain owners; the opaque verification signature prevents this facade from constructing accepted values.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

[<RequireQualifiedAccess>]
module Hir =
    let patternResidueFree = HirTypes.patternResidueFreeWithFacts

    let patternSpace builtins definitions projectedType =
        HirTypes.patternSpaceWithFacts builtins definitions projectedType

    let closureEnvironmentTypes = HirFacts.closureEnvironmentTypes
    let expressionStops = HirFacts.expressionStops

    let statementDiverges statement =
        HirFacts.statementDivergesWithFacts (fun _ -> false) statement

    let bodyLocals = HirFacts.bodyLocals
    let bodyPatternLocals = HirFacts.bodyPatternLocals
    let bodyPatternOrigins = HirFacts.bodyPatternOrigins
    let bodyTypes = HirFacts.bodyTypes
    let bodyClosureFields = HirFacts.bodyClosureFields
    let bodyCallTargets = HirFacts.bodyCallTargets
    let bodyCallSites = HirFacts.bodyCallSites
    let bodyInterfaceCalls = HirFacts.bodyInterfaceCalls
    let copyBoundTypes = HirFacts.copyBoundTypes
    let extendPrimitiveAuthority = HirAuthority.extendPrimitiveAuthority
    let tryScalarConstantTerm = HirTypes.tryScalarConstantTerm
    let lower = HirLowering.lower

    let lowerWithReuse = HirLowering.lowerWithReuse
    let createUnchecked = HirLowering.createUnchecked
    // Test conveniences (ruling R30): the Paranoid value, claims checked and every queried summary
    // re-solved, a difference being invariant HIR088. Production code passes its own
    // HirContractCheck to HirVerification; an architecture test keeps src/ off these two.
    let verify builtins program =
        (HirVerification.verify HirContractCheck.ResolvedComparison builtins program).Result

    let verifyLibrary builtins program =
        (HirVerification.verifyLibrary HirContractCheck.ResolvedComparison builtins program).Result

    let value = HirVerification.value
    let requiresExecutableEntry = HirVerification.requiresExecutableEntry
    let containsBreakForCurrentLoop = HirFacts.containsBreakForCurrentLoop

    let exitFacts verified =
        HirVerification.value verified |> HirFacts.exitFacts

    let fingerprint program = StructuralFingerprint.ofValue program

    /// The structural identity of a verified program apart from its source ranges: two
    /// programs that differ only in where their text sits (a repair that moves code, SVC011)
    /// share it, while any other difference, which the lossy `dump` may print alike, does not.
    let rangeInsensitiveFingerprint verified =
        HirVerification.value verified
        |> StructuralFingerprint.ofValueExcluding (fun runtimeType -> runtimeType = typeof<TextRange>)

    let dump verified =
        let program = HirVerification.value verified

        let rec expression (value: HirExpression) =
            match value.Kind with
            | HirAssociatedConstant selection -> $"const.associated#{TypeId.value selection.Subject}.{selection.Name}"
            | HirConstantParameter parameter -> $"const.parameter#{TypeId.value parameter}"
            | HirInt32Constant number -> $"const.i32 {number}"
            | HirFloatConstant bits -> $"const.float-bits {bits}"
            | HirInt64Constant number -> $"const.i64 {number}"
            | HirUnsignedConstant number -> $"const.u {number}"
            | HirStringConstant bytes -> $"const.string {System.Convert.ToHexString(bytes.AsSpan())}"
            | HirBooleanConstant boolean -> $"const.bool {boolean.ToString().ToLowerInvariant()}"
            | HirUnitConstant -> "const.unit"
            | HirBlockValue(statements, tail) ->
                let contents = statements |> List.map (statement 0) |> String.concat ""
                $"block.value {{\n{contents}yield {expression tail}\n}}"
            | HirScratchAllocator(local, capacity) ->
                $"scratch-allocator local#{LocalId.value local} capacity={capacity}"
            | HirLocal local -> $"local#{LocalId.value local}"
            | HirFunctionAddress target -> $"function-address#{FunctionId.value target}"
            | HirInterfaceMethodAddress(subject, interfaceId, target, _) ->
                $"interface-method-address#{TypeId.value subject}:{InterfaceId.value interfaceId}:{FunctionId.value target}"
            | HirClosedThunk(target, captures, resultType, failureType) ->
                let fields =
                    captures
                    |> List.map (fun (field, capture) -> $"field#{FieldId.value field}=({expression capture})")
                    |> String.concat ", "

                let failure =
                    failureType |> Option.map (TypeId.value >> string) |> Option.defaultValue "none"

                $"closed-thunk#{FunctionId.value target} result#{TypeId.value resultType} failure#{failure} {{{fields}}}"
            | HirCallableCall(callable, failureType, _, arguments) ->
                let failure =
                    failureType |> Option.map (TypeId.value >> string) |> Option.defaultValue "none"

                let values = arguments |> List.map expression |> String.concat ", "
                $"callable-call failure#{failure} ({expression callable}) ({values})"
            | HirAtomicOperation(operation, _, operands) ->
                let rendered = operands |> List.map expression |> String.concat ", "
                $"atomic.{operation} ({rendered})"
            | HirFloatOperation(operation, operands) ->
                let rendered = operands |> List.map expression |> String.concat ", "
                $"float.{FloatOperation.name operation} ({rendered})"
            | HirIntegerNamed(operation, operands) ->
                let rendered = operands |> List.map expression |> String.concat ", "
                $"integer-named.{IntegerNamedOperation.encode operation} ({rendered})"
            | HirStructuredCallbackScope(target, operands) ->
                let rendered = operands |> List.map expression |> String.concat ", "
                $"structured-callback-scope#{FunctionId.value target} ({rendered})"
            | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
                $"mutable-span.get-disjoint-mut({expression left}, {expression right})"
            | HirTransfer(retires, disarm, value) ->
                let marker = if retires then "!" else ""

                let cleanup =
                    disarm
                    |> Option.map (CleanupId.value >> string >> (+) "#")
                    |> Option.defaultValue ""

                $"transfer{marker}{cleanup} ({expression value})"
            | HirPass(index, mode, retires, disarm, value) ->
                let marker = if retires then "!" else ""

                let cleanup =
                    disarm
                    |> Option.map (CleanupId.value >> string >> (+) "#")
                    |> Option.defaultValue ""

                $"arg{index}:{mode.ToString().ToLowerInvariant()}{marker}{cleanup} ({expression value})"
            | HirCall(target, _, failure, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                let edge = if failure.IsSome then " fails" else ""
                $"call{edge} func#{FunctionId.value target}({rendered})"
            | HirBoxCreate(_, _, arguments) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                $"box.create({rendered})"
            | HirListReserve(receiver, additional, _) -> $"list.reserve({expression receiver}, {expression additional})"
            | HirListAdd(_, receiver, value, _, _, _, _) -> $"list.add({expression receiver}, {expression value})"
            | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                $"small-list.set({expression receiver}, {expression index}, {expression value})"
            | HirInterfaceCall(subject, interfaceId, target, _, failure, arguments, _) ->
                let rendered = arguments |> List.map expression |> String.concat ", "
                let edge = if failure.IsSome then " fails" else ""
                $"interface{edge} type#{TypeId.value subject} interface#{InterfaceId.value interfaceId} func#{FunctionId.value target}({rendered})"
            | HirOpaquePack(implementer, value) -> $"opaque type#{TypeId.value implementer} ({expression value})"
            | HirErasedPack(implementer, interfaceId, value) ->
                $"erase type#{TypeId.value implementer} interface#{InterfaceId.value interfaceId} ({expression value})"
            | HirUnary(_, operand) -> $"neg ({expression operand})"
            | HirFixedArray values ->
                let rendered = values |> List.map expression |> String.concat ", "
                $"array [{rendered}]"
            | HirFixedArrayRepeat(value, length) -> $"array.repeat {length} ({expression value})"
            | HirBinary(left, operation, right) -> $"{operation} ({expression left}) ({expression right})"
            | HirProduct(typeId, fields) ->
                let rendered =
                    fields
                    |> List.map (fun (field, value) -> $"field#{FieldId.value field}: {expression value}")
                    |> String.concat ", "

                $"type#{TypeId.value typeId} {{ {rendered} }}"
            | HirField(receiver, field) -> $"({expression receiver}).field#{FieldId.value field}"
            | HirSumCase(typeId, caseId, payload) ->
                let rendered = payload |> List.map expression |> String.concat ", "
                $"type#{TypeId.value typeId}.case#{CaseId.value caseId}({rendered})"
            | HirMatch(subject, _, arms, _) -> $"match {expression subject} {{ {arms.Length} arms }}"
            | HirIs(subject, _, pattern, _, negated) ->
                let prefix = if negated then "is not" else "is"
                $"{prefix} ({expression subject}) {pattern}"
            | HirFail(_, value, _, _) -> $"fail ({expression value})"
            | HirCatch(value, _, handler, _) -> $"catch ({expression value}) ({expression handler})"
            | HirAttempt(value, _, _, _, _) -> $"attempt ({expression value})"
            | HirTryResult(value, _, _, _, _, _, _, _) -> $"try ({expression value})"
            | HirAwait(_, value) -> $"await ({expression value})"
            | HirPanic -> "panic"
            | HirTrap -> "trap"

        and statement indent (value: HirStatement) =
            let prefix = String.replicate indent "  "

            match value with
            | HirLocalDeclaration(local, _, value, _) -> $"{prefix}local#{LocalId.value local} = {expression value}\n"
            | HirAssignment(local, value, _) -> $"{prefix}local#{LocalId.value local} <- {expression value}\n"
            | HirFieldAssignment(target, value, _) -> $"{prefix}{expression target} <- {expression value}\n"
            | HirExpressionStatement(value, _) -> $"{prefix}{expression value}\n"
            | HirReturn(_, value, _) -> $"{prefix}return {expression value}\n"
            | HirIf(condition, whenTrue, whenFalse, _) ->
                let trueText = whenTrue |> List.map (statement (indent + 1)) |> String.concat ""
                let falseText = whenFalse |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}if {expression condition}\n{trueText}{prefix}else\n{falseText}"
            | HirWhile(condition, body, _) ->
                let bodyText = body |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}while {expression condition}\n{bodyText}"
            | HirLoop(body, _) ->
                let bodyText = body |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}loop\n{bodyText}"
            | HirAwaitFor(body, _) ->
                let bodyText = body |> List.map (statement (indent + 1)) |> String.concat ""
                $"{prefix}await-for\n{bodyText}"
            | HirBreak _ -> $"{prefix}break\n"
            | HirContinue _ -> $"{prefix}continue\n"
            | HirDefer(cleanupId, target, captures, _) ->
                let captureText =
                    captures
                    |> List.map (fun (local, mode, _, cleanup) ->
                        let cleanupText =
                            cleanup
                            |> Option.map (CleanupId.value >> string >> (+) "#")
                            |> Option.defaultValue ""

                        $"local#{LocalId.value local}:{mode}{cleanupText}")
                    |> String.concat ","

                $"{prefix}defer#{CleanupId.value cleanupId} func#{FunctionId.value target}({captureText})\n"
            | HirUse(cleanupId, local, target, value, _) ->
                let targetText =
                    match target with
                    | StaticCleanupTarget target -> $"func#{FunctionId.value target}"
                    | CallableEnvironmentCleanupTarget typeId -> $"callable-type#{TypeId.value typeId}"

                $"{prefix}use#{CleanupId.value cleanupId} local#{LocalId.value local} {targetText} = {expression value}\n"
            | HirBlock(body, _) -> body |> List.map (statement indent) |> String.concat ""

        program.Bodies
        |> List.map (fun body ->
            let bodyText = body.Statements |> List.map (statement 1) |> String.concat ""
            $"hir body#{BodyId.value body.BodyId} func#{FunctionId.value body.FunctionId}\n{bodyText}")
        |> String.concat ""
