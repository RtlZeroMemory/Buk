// What this file is:
// MirParameterPassing owns the physical passing of every Buk parameter and receiver.
// What it does:
// Maps a function's modes and boundary relations, or a dynamic boundary's modes and
// parameter types, to by-value or by-address passing.
// Why and how:
// A Look parameter named as a borrow or backing source must reach the callee as the
// caller's place, or a derived view would point into the callee's frame. The ABI plan
// records the result; every declaration, call, adapter and runtime entry reads it.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

/// How one parameter crosses a native Buk call boundary.
type MirParameterPassing =
    /// The callee receives a copy of the value.
    | PassByValue
    /// The callee receives the address of the caller's place.
    | PassByAddress

[<RequireQualifiedAccess>]
module MirParameterPassing =
    // Only shared-borrow and backing sources can name a Look place: an exclusive
    // source is a Change parameter, which is always passed by address.
    let private borrowedRoots relations =
        RelationDescriptor.relations relations
        |> List.collect (function
            | SharedBorrow(_, sources)
            | BackedBy(_, sources) -> sources |> List.map _.Root
            | _ -> [])
        |> Set.ofList

    /// Whether a Look parameter's own storage can back a view: an aggregate with
    /// fields, cases or elements. Scalars, enums and handle types (views, spans,
    /// pointers, heap owners, callables) lend only what they point to, so a copy of
    /// the handle lends the same storage.
    let borrowCapable
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        =
        Map.containsKey typeId fixedArrays
        || (match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirStruct | MirViewStruct | MirUnion | MirTuple _ | MirOpaque _ | MirSmallList _ | MirSmallListIterator _ | MirAtomic _) ->
                true
            | _ -> false)

    /// Whether a parameter can be the source of a borrowed callable result when the
    /// callable states no result fact (CallableContract.callerRelations): its own
    /// storage can back a view, or it owns or captures storage that can (heap owners
    /// and callable environments). HirTypeDefinition.borrowSource and the binder's
    /// callable source check classify the same kinds.
    let borrowSource
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        =
        borrowCapable typeDefinitions fixedArrays typeId
        || (match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirBox _ | MirList _ | MirOwnedArray _ | MirShared _ | MirCallable _) -> true
            | _ -> false)

    /// Whether each parameter type is a directly held write token (MutView, MutableSpan):
    /// passed by Look it lends exclusive authority over its referent (OD2b), so a
    /// boundary relation may name it as an exclusive source.
    let writeToken (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
        | Some(MirMutView _ | MirMutableSpan _) -> true
        | _ -> false

    let writeTokens typeDefinitions (types: TypeId list) =
        types |> List.map (writeToken typeDefinitions)

    /// The passing of each parameter in mode order. With a receiver, index 0 is the
    /// receiver and ParameterRoot indices exclude it, as in RelationDescriptor. A Look
    /// parameter is an address when a relation names it as a source and its own
    /// storage can back a view.
    let ofSignature
        borrowCapable
        hasReceiver
        (modes: PassingMode list)
        (types: TypeId list)
        (relations: RelationDescriptor)
        =
        let borrowed = borrowedRoots relations
        let receiverOffset = if hasReceiver then 1 else 0

        List.zip modes types
        |> List.mapi (fun index (mode, typeId) ->
            match mode with
            | Change -> PassByAddress
            | Take -> PassByValue
            | Look ->
                let root =
                    if hasReceiver && index = 0 then
                        ReceiverRoot
                    else
                        ParameterRoot(index - receiverOffset)

                if borrowed.Contains root && borrowCapable typeId then
                    PassByAddress
                else
                    PassByValue)

    let ofFunction borrowCapable (function': MirFunction) =
        ofSignature
            borrowCapable
            function'.HasReceiver
            (function'.Parameters |> List.map _.Mode)
            (function'.Parameters |> List.map _.Type)
            function'.Relations

    /// Foreign imports keep the C convention: only Change is an address.
    let ofImported borrowCapable (function': MirImportedFunction) =
        let relations =
            match function'.Ffi with
            | Some _ -> RelationDescriptor.independent
            | None -> function'.Relations

        ofSignature borrowCapable function'.HasReceiver function'.ParameterModes function'.ParameterTypes relations

    // A dynamic boundary cannot rely on relation facts: an empty callable contract
    // is no independence proof, and one callable type accepts many targets. Callable
    // values and erased interface slots therefore pass every borrow-capable Look
    // parameter by address, and their adapters load the value for a by-value target.
    let private dynamicBoundary borrowCapable (modes: PassingMode list) (types: TypeId list) =
        List.map2
            (fun mode typeId ->
                match mode with
                | Change -> PassByAddress
                | Take -> PassByValue
                | Look -> if borrowCapable typeId then PassByAddress else PassByValue)
            modes
            types

    /// Callable parameters have no receiver; the environment is not a parameter.
    let ofCallable borrowCapable (contract: CallableContract) =
        dynamicBoundary borrowCapable contract.ParameterModes contract.ParameterTypes

    /// An erased slot's receiver is its data pointer, which is always an address.
    let ofErasedSlot borrowCapable (method': MirInterfaceMethod) =
        match dynamicBoundary borrowCapable method'.ParameterModes method'.ParameterTypes with
        | _ :: tail when method'.HasReceiver -> PassByAddress :: tail
        | passing -> passing
