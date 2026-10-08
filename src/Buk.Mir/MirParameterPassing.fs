// What this file is:
// MirParameterPassing owns the physical passing of every Buk parameter and receiver.
// What it does:
// Maps a function's modes and boundary relations, or a dynamic boundary's modes and
// parameter types, to by-value or by-address passing.
// Why and how:
// A Look parameter named as a borrow or backing source must reach the callee as the
// caller's place, or a derived view would point into the callee's frame. A closure
// body's Look capture is the captured place for the same reason: a closure it creates
// captures that place again. The ABI plan records the result; every declaration, call,
// adapter and runtime entry reads it.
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

    /// MIR's view of a type for the EL1 classifier (BorrowClassifier.create); the
    /// binder and HIR describe the same kinds, so every layer reads one contract alike.
    let borrowView (definition: MirTypeDefinition) =
        let fields (values: MirFieldDefinition list) =
            values |> List.map (fun field -> field.Name, field.Type)

        let cases () =
            definition.Cases |> List.map (fun case -> case.Name, fields case.Fields)

        match definition.Kind with
        | MirView _
        | MirSpan _ -> BorrowLeaf false
        | MirMutView _
        | MirMutableSpan _ -> BorrowLeaf true
        | MirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer), _) ->
            BorrowLeaf false
        | MirViewStruct -> BorrowComposite(true, false, fields definition.Fields, cases (), [])
        | MirStruct
        | MirUnion
        | MirFailureSet _
        | MirEnum -> BorrowComposite(false, false, fields definition.Fields, cases (), [])
        | MirTuple elements -> BorrowComposite(false, false, fields definition.Fields, cases (), elements)
        | MirOpaque representation ->
            BorrowComposite(false, true, fields definition.Fields, cases (), [ representation ])
        | MirBox payload
        | MirList payload
        | MirSmallList(payload, _, _)
        | MirSmallListIterator payload
        | MirOwnedArray payload
        | MirAtomic payload
        | MirShared payload -> BorrowLender(Some [ payload ])
        | MirCallable _ -> BorrowLender None
        | MirWeak payload -> BorrowPlain(Some [ payload ])
        | MirErasedInterface _ -> BorrowPlain None
        | MirFlagsEnum
        | MirRawPointer _
        | MirCFunctionPointer _ -> BorrowPlain(Some [])

    /// The EL1 classifier over MIR's catalogs. A type without a definition (a scalar)
    /// neither lends nor borrows; `isParameter` names the type parameters of generic
    /// bodies (the summary scheduler's P3c), which may carry a borrow once substituted.
    let borrowClassifier
        (stringView: TypeId)
        (isParameter: TypeId -> bool)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        BorrowClassifier.create
            stringView
            isParameter
            (fun typeId ->
                Map.tryFind typeId fixedArrays
                |> Option.map (fun array -> array.ElementTypeId, ConstantExtent.isZero array.Length))
            (fun typeId -> Map.tryFind typeId typeDefinitions |> Option.map borrowView)

    /// Whether each parameter type is a directly held write token (MutView, MutableSpan):
    /// passed by Look it lends exclusive authority over its referent (OD2b), so a
    /// boundary relation may name it as an exclusive source.
    let writeTokenDefinition (definition: MirTypeDefinition) = borrowView definition = BorrowLeaf true

    let writeToken (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions |> Option.exists writeTokenDefinition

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

    /// A closure body's leading parameters are its captures (`captures`, from
    /// MirFacts.closureCaptureParameters). Every Look capture is an address: the
    /// environment holds the captured place's address, and a closure the body creates
    /// captures the parameter by address in turn. Loading the value into the body's
    /// frame would make that inner environment point into the body's frame, which a
    /// Thread Scope body leaves before the Scope joins the child it spawned.
    let ofClosureBody borrowCapable (captures: Set<LocalId>) (function': MirFunction) =
        List.map2
            (fun (parameter: MirParameter) passing ->
                if parameter.Mode = Look && captures.Contains parameter.LocalId then
                    PassByAddress
                else
                    passing)
            function'.Parameters
            (ofFunction borrowCapable function')

    /// Foreign imports keep the C convention: only Change is an address.
    let ofImported borrowCapable (function': MirImportedFunction) =
        let relations =
            match function'.Ffi with
            | Some _ -> RelationDescriptor.independent
            | None -> function'.Relations

        ofSignature borrowCapable function'.HasReceiver function'.ParameterModes function'.ParameterTypes relations

    // A boundary whose contract is not known where the call is lowered cannot rely on
    // relation facts: an empty callable contract is no independence proof, one callable
    // type accepts many targets, and a generic call site's application is read only at
    // its substitution. Such a boundary lends every borrow-capable Look argument (its
    // place, never a copy), and a by-value target receives the value loaded from it.
    let undetermined borrowCapable (modes: PassingMode list) (types: TypeId list) =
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
        undetermined borrowCapable contract.ParameterModes contract.ParameterTypes

    /// An erased slot's receiver is its data pointer, which is always an address.
    let ofErasedSlot borrowCapable (method': MirInterfaceMethod) =
        match undetermined borrowCapable method'.ParameterModes method'.ParameterTypes with
        | _ :: tail when method'.HasReceiver -> PassByAddress :: tail
        | passing -> passing
