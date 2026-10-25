// What this file is:
// BorrowForms owns the total classifiers of MIR value forms that the borrow fact producers share.
// What it does:
// Classifies a value as a call (direct, interface, callable, structured callback scope, or the
// success result of an invoke terminator) or no call, a terminator as the call it makes, and an
// argument with its passing form or a value without one, and a value by the parts it is built
// from (a wrapped operand, a product's fields, a closure's captures).
// Why and how:
// BA3: every IR form has an explicit treatment at the classifier that owns its fact, and producers
// reuse the classification instead of repeating a match with a catch-all. Each classifier names
// every MirValueKind case once, so a new form fails to compile here until it is classified.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

/// The call a value makes, if it is one.
[<RequireQualifiedAccess>]
type ValueCall =
    | DirectCall of FunctionId * MirValue list
    | InterfaceCall of TypeId * InterfaceId * FunctionId * MirValue list * TypeId list
    | CallableCall of MirValue * MirValue list
    /// A structured callback scope (Std.Thread Scope): a call of its trusted scope function with
    /// the scope's arguments, the body closure among them.
    | ScopeCall of FunctionId * MirValue list
    /// The success result of the call in the predecessor block's invoke terminator.
    | InvokedCall of BlockId
    | NotACall

/// An argument's passing form: `MirPass` with its index, mode, receiver flag and cleanup, or a
/// value without one.
[<RequireQualifiedAccess>]
type ValuePassing =
    | PassedArgument of index: int * mode: PassingMode * receiver: bool * cleanup: CleanupId option * value: MirValue
    | NoPassingForm

/// The parts a value is built from, for the write tokens held inside it (BORROW-CLOSEOUT-001
/// CLOSEOUT-C): the operand a pass or transfer wraps, a product literal's fields, a closure's
/// captured values, or no such form.
[<RequireQualifiedAccess>]
type ValueParts =
    | Wrapped of MirValue
    | Product of (FieldId * MirValue) list
    | Captures of MirValue list
    | NoParts

[<RequireQualifiedAccess>]
module internal BorrowForms =
    let call (value: MirValue) =
        match value.Kind with
        | MirCall(target, arguments) -> ValueCall.DirectCall(target, arguments)
        | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
            ValueCall.InterfaceCall(subject, interfaceId, target, arguments, interfaceArguments)
        | MirCallableCall(callable, arguments) -> ValueCall.CallableCall(callable, arguments)
        | MirStructuredCallbackScope(target, arguments) -> ValueCall.ScopeCall(target, arguments)
        // Constants and code addresses call nothing.
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        // Place reads, wrappers and aggregates call nothing themselves; a call nested in them
        // is a child that producers reach through MirValue.children.
        | MirLoadLocal _
        | MirTransfer _
        | MirPass _
        | MirOpaquePack _
        | MirErasedPack _
        | MirField _
        | MirCaseTest _
        | MirCasePayload _
        | MirProduct _
        | MirSumCase _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirClosedThunk _
        // Primitive operations have compiler-owned contracts (the operator loan and effect
        // tables), not call boundaries.
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirScratchAllocator _ -> ValueCall.NotACall
        | MirInvokeSuccess predecessor -> ValueCall.InvokedCall predecessor
        // An invoke's failure payload is the callee's error value, no call result; an awaited
        // value's call is the awaited value's own form.
        | MirInvokeFailure _
        | MirAwait _ -> ValueCall.NotACall

    let passing (value: MirValue) =
        match value.Kind with
        | MirPass(index, mode, receiver, cleanup, nested) ->
            ValuePassing.PassedArgument(index, mode, receiver, cleanup, nested)
        // Every other form is an operand without a passing form: lowering wraps ordinary call
        // and capture arguments in MirPass (MIR032), while compiler-owned operations (an owner
        // creation's allocator or capacity, a structured scope's transferred operands, checked
        // operands) pass bare values.
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> ValuePassing.NoPassingForm

    /// The call a terminator makes: an invoke of a function, an interface method or a
    /// callable value. Owner creation, reservation and checked operations have compiler-owned
    /// contracts, and control transfers call nothing.
    let terminatorCall (terminator: MirTerminator) =
        match terminator with
        | MirInvoke(target, arguments, _, _)
        | MirInvokeNoPanic(target, arguments, _)
        | MirInvokePanic(target, arguments, _, _)
        | MirInvokeFailurePanic(target, arguments, _, _, _) -> ValueCall.DirectCall(target, arguments)
        | MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, _, interfaceArguments)
        | MirInterfaceInvoke(subject, interfaceId, target, arguments, _, _, interfaceArguments)
        | MirInterfaceInvokePanic(subject, interfaceId, target, arguments, _, _, interfaceArguments)
        | MirInterfaceInvokeFailurePanic(subject, interfaceId, target, arguments, _, _, _, interfaceArguments) ->
            ValueCall.InterfaceCall(subject, interfaceId, target, arguments, interfaceArguments)
        | MirCallableInvoke(callable, arguments, _, _, _) -> ValueCall.CallableCall(callable, arguments)
        | MirReturn _
        | MirFail _
        | MirBoxCreate _
        | MirSystemBoxAllocate _
        | MirListReserve _
        | MirSystemListReserve _
        | MirSmallListAdd _
        | MirSmallListSet _
        | MirCheckedBinary _
        | MirCheckedBinaryFailure _
        | MirCheckedRefCount _
        | MirTryResult _
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirBranch _
        | MirUnreachable -> ValueCall.NotACall

    /// The block whose invoke terminator's typed-failure payload a value is (`MirInvokeFailure`),
    /// or None for every other form.
    let invokeFailure (value: MirValue) =
        match value.Kind with
        | MirInvokeFailure predecessor -> Some predecessor
        | MirPass _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// The parts a value is built from (ValueParts).
    let parts (value: MirValue) =
        match value.Kind with
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested) -> ValueParts.Wrapped nested
        | MirProduct(_, fields) -> ValueParts.Product fields
        | MirClosedThunk(_, captures, _, _, _) -> ValueParts.Captures(captures |> List.map snd)
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirCall _
        | MirCallableCall _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> ValueParts.NoParts

    /// The parts of a constructed value (a struct or tuple product, a fixed-array literal or
    /// repeat, a sum case) a place path selects, each with the rest of the path; None for a
    /// value that is no constructed aggregate. `Some path` selects as a write token at that
    /// path reads it (BorrowIssue.valueViews: a field, an element, every element for an index
    /// it cannot name, a case payload; a whole constructed value is its own storage); None
    /// selects every part, as relation inference's element roots read an aggregate holding
    /// tokens (MirRelationInference.elementWriteSources, CO-R174). The one part selection.
    let constructedParts
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (projections: PlaceProjection list option)
        (value: MirValue)
        =
        let every parts =
            parts |> List.map (fun part -> [], part)

        match value.Kind with
        | MirProduct(_, fields) ->
            let selected =
                match projections with
                | None -> every (List.map snd fields)
                | Some(FieldProjection field :: rest) ->
                    fields
                    |> List.filter (fst >> (=) field)
                    |> List.map (fun (_, part) -> rest, part)
                | Some _ -> []

            Some selected
        | MirFixedArrayValue elements ->
            let selected =
                match projections with
                | None -> every elements
                | Some [] -> []
                | Some(IndexProjection index :: rest) ->
                    List.tryItem index elements
                    |> Option.toList
                    |> List.map (fun part -> rest, part)
                | Some(_ :: rest) -> elements |> List.map (fun part -> rest, part)

            Some selected
        // Every element of a repeat literal is its one element.
        | MirFixedArrayRepeat(element, _) ->
            let selected =
                match projections with
                | None -> every [ element ]
                | Some [] -> []
                | Some(_ :: rest) -> [ rest, element ]

            Some selected
        | MirSumCase(typeId, caseId, values) ->
            let selected =
                match projections with
                | None -> every values
                | Some(CaseFieldProjection(case, field) :: rest) when case = caseId ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition -> definition.Cases |> List.tryFind (_.CaseId >> (=) caseId))
                    |> Option.bind (fun case -> case.Fields |> List.tryFindIndex (_.FieldId >> (=) field))
                    |> Option.bind (fun index -> List.tryItem index values)
                    |> Option.toList
                    |> List.map (fun part -> rest, part)
                | Some _ -> []

            Some selected
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirField _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    /// The passing mode of an argument; a value without a passing form is read (Look).
    let passingMode (value: MirValue) =
        match passing value with
        | ValuePassing.PassedArgument(_, mode, _, _, _) -> mode
        | ValuePassing.NoPassingForm -> Look

    /// The local a value moves out whole by itself: a retiring transfer of the local, or a
    /// retiring Take pass of it. Nested values are classified on their own.
    let movedLocal (value: MirValue) =
        match value.Kind with
        | MirTransfer(true, _, { Kind = MirLoadLocal local })
        | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> Some local
        | MirTransfer _
        | MirPass _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None
