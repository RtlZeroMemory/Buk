// What this file is:
// ProjectionIndexVerify is the shared semantic-index verification owner.
// What it does:
// Checks canonical identities, declaration shape, conformance overlap and bounded graph closure.
// Why and how:
// Emission and bundle admission run these identical checks; success alone grants no bundle authority.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionIndexVerify =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex

    let validBoundaryPlacePathsIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        hasReceiver
        (parameters: ParameterContract list)
        (places: BoundaryPlace list)
        =
        let parameters = List.toArray parameters
        let mutable boundaryWork = 0

        let charge amount =
            boundaryWork <- boundaryWork + amount
            boundaryWork <= 1048576

        let parameterType place =
            match place.Root with
            | ReceiverRoot when hasReceiver && parameters.Length > 0 -> Some parameters[0].TypeKey
            | ParameterRoot index ->
                let index = index + if hasReceiver then 1 else 0

                if index >= 0 && index < parameters.Length then
                    Some parameters[index].TypeKey
                else
                    None
            | _ -> None

        let substituteBoundaryType substitutions root =
            let resolved = Dictionary<StableKey, StableKey>()
            let active = HashSet<StableKey>()
            let pending = Stack<StableKey * bool>()
            let mutable valid = true
            pending.Push(root, false)

            while pending.Count > 0 && valid do
                if not (charge 1) then
                    valid <- false
                else
                    let typeKey, expanded = pending.Pop()

                    if not (resolved.ContainsKey typeKey) then
                        match Map.tryFind typeKey substitutions with
                        | Some replacement -> resolved[typeKey] <- replacement
                        | None ->
                            match Map.tryFind typeKey applications with
                            | Some application when application.HoleIndexes.IsEmpty ->
                                let children = application.TemplateKey :: application.ArgumentKeys

                                if expanded then
                                    active.Remove typeKey |> ignore

                                    if children |> List.forall resolved.ContainsKey then
                                        resolved[typeKey] <-
                                            typeApplicationKey
                                                resolved[application.TemplateKey]
                                                (application.ArgumentKeys |> List.map (fun key -> resolved[key]))
                                    else
                                        valid <- false
                                elif active.Add typeKey then
                                    pending.Push(typeKey, true)

                                    children
                                    |> List.rev
                                    |> List.iter (fun child ->
                                        if not (resolved.ContainsKey child) then
                                            pending.Push(child, false))
                                else
                                    valid <- false
                            | _ -> resolved[typeKey] <- typeKey

            if valid && resolved.ContainsKey root then
                Some resolved[root]
            else
                None

        let definition typeKey =
            match Map.tryFind typeKey applications with
            | Some application when application.HoleIndexes.IsEmpty ->
                match Map.tryFind application.TemplateKey byKey with
                | Some { Shape = TypeDeclaration template } when
                    template.GenericParameters.Length = application.ArgumentKeys.Length
                    ->
                    Some(
                        template,
                        List.zip (template.GenericParameters |> List.map snd) application.ArgumentKeys
                        |> Map.ofList
                    )
                | _ -> None
            | _ ->
                match Map.tryFind typeKey byKey with
                | Some { Shape = TypeDeclaration type' } -> Some(type', Map.empty)
                | _ -> None

        let validPath typeKey path =
            let pending = Stack<StableKey * string list>()
            let mutable valid = false
            pending.Push(typeKey, path)

            while pending.Count > 0 && not valid && charge 1 do
                let currentType, remaining = pending.Pop()

                match remaining with
                | [] -> valid <- true
                | name :: rest ->
                    match definition currentType with
                    | Some(type', substitutions) when
                        type'.Kind = StructContract
                        || type'.Kind = ViewStructContract
                        || (match type'.Kind with
                            | TupleContract _ -> true
                            | _ -> false)
                        ->
                        if charge type'.Fields.Length then
                            type'.Fields
                            |> List.tryFind (fun field -> field.Name = name)
                            |> Option.bind (fun field -> substituteBoundaryType substitutions field.TypeKey)
                            |> Option.iter (fun fieldType -> pending.Push(fieldType, rest))
                    | Some(type', substitutions) when type'.Kind = UnionContract || type'.Kind = EnumContract ->
                        if charge type'.Cases.Length then
                            type'.Cases
                            |> List.tryFind (fun case' -> case'.Name = name)
                            |> Option.iter (fun case' ->
                                match rest with
                                | [] -> valid <- true
                                | fieldName :: fieldRest when charge case'.Fields.Length ->
                                    case'.Fields
                                    |> List.tryFind (fun field -> field.Name = fieldName)
                                    |> Option.bind (fun field -> substituteBoundaryType substitutions field.TypeKey)
                                    |> Option.iter (fun fieldType -> pending.Push(fieldType, fieldRest))

                                    match case'.Fields with
                                    | [ field ] ->
                                        substituteBoundaryType substitutions field.TypeKey
                                        |> Option.iter (fun fieldType -> pending.Push(fieldType, rest))
                                    | _ -> ()
                                | _ -> ())
                    | _ -> ()

            valid

        let validPlace place =
            parameterType place
            |> Option.exists (fun typeKey -> validPath typeKey place.Path)

        places |> List.forall validPlace

    let validBoundaryPlacePaths
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        hasReceiver
        (parameters: ParameterContract list)
        (places: BoundaryPlace list)
        =
        places.IsEmpty
        || validBoundaryPlacePathsIndexed
            (declarations
             |> List.map (fun value -> value.DeclarationKey, value)
             |> Map.ofList)
            (typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList)
            hasReceiver
            parameters
            places

    let validLockOrderPathsIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        hasReceiver
        (parameters: ParameterContract list)
        (summary: LockOrderSummary)
        =
        let places =
            summary.Acquisitions
            @ (summary.Edges |> List.collect (fun edge -> [ edge.Before; edge.After ]))

        LockOrderSummary.validate hasReceiver (parameters.Length - if hasReceiver then 1 else 0) summary
        && validBoundaryPlacePathsIndexed byKey applications hasReceiver parameters places

    let validLockOrderPaths
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        hasReceiver
        (parameters: ParameterContract list)
        summary
        =
        LockOrderSummary.validate hasReceiver (parameters.Length - if hasReceiver then 1 else 0) summary
        && validBoundaryPlacePaths
            declarations
            typeApplications
            hasReceiver
            parameters
            (summary.Acquisitions
             @ (summary.Edges |> List.collect (fun edge -> [ edge.Before; edge.After ])))

    let executionContract execution =
        match execution with
        | Direct -> DirectContract
        | Selectable -> SelectableContract
        | Suspending -> SuspendingContract

    let effectContract domains blocking =
        { Domains =
            EffectDomain.all
            |> List.choose (fun (domain, _) -> if Set.contains domain domains then Some domain else None)
          Blocking = blocking }

    let validEffectContract nonBlocking (effects: EffectContract) =
        let canonical =
            EffectDomain.all
            |> List.choose (fun (domain, _) ->
                if List.contains domain effects.Domains then
                    Some domain
                else
                    None)

        (effects.Domains = canonical)
        && nonBlocking = (effects.Blocking = BlockingPolicy.NonBlocking)

    let callableTypeIdentity
        (unsafeCallerObligation: bool)
        (scoped: bool)
        (escaping: bool)
        (noAlloc: bool)
        (nonBlocking: bool)
        (noPanic: bool)
        (noTrap: bool)
        (invocation: PassingMode)
        (parameterModes: PassingMode list)
        referencedTypes
        execution
        effects
        =
        String.concat
            "|"
            [ string unsafeCallerObligation
              string scoped
              string escaping
              string noAlloc
              string nonBlocking
              string noPanic
              string noTrap
              string invocation
              String.concat "," (parameterModes |> List.map string)
              String.concat "," (referencedTypes |> List.map StableKey.value)
              execution
              ProjectionCodec.encodeEffectContract effects ]
        |> ContentHash.ofString
        |> ContentHash.value

    let callableExecutionIdentity =
        function
        | DirectContract -> "Direct"
        | SelectableContract -> "Selectable"
        | SuspendingContract -> "Suspending"

    let validCallableTypeIdentity declarationKey kind =
        match kind with
        | CallableTypeContract(unsafeCallerObligation,
                               scoped,
                               escaping,
                               noAlloc,
                               nonBlocking,
                               noPanic,
                               noTrap,
                               invocation,
                               parameterModes,
                               parameters,
                               result,
                               failure,
                               execution,
                               effects) ->
            let identity =
                callableTypeIdentity
                    unsafeCallerObligation
                    scoped
                    escaping
                    noAlloc
                    nonBlocking
                    noPanic
                    noTrap
                    invocation
                    parameterModes
                    (parameters @ [ result ] @ (failure |> Option.toList))
                    (callableExecutionIdentity execution)
                    effects

            StableKey.value declarationKey = "buk.structural/type/callable/" + identity
        | CFunctionPointerContract(convention, parameters, result) ->
            declarationKey = cFunctionPointerTypeKey convention parameters result
        | TupleContract elements -> declarationKey = tupleTypeKey elements
        | _ -> true

    let tryExactProjectedOwner (owners: Set<StableKey>) (declaration: DeclarationContract) =
        let key = StableKey.value declaration.DeclarationKey
        let suffix = $"/member/{declaration.Name}"

        if key.Length > suffix.Length && key.EndsWith(suffix, StringComparison.Ordinal) then
            StableKey.create (key.Substring(0, key.Length - suffix.Length))
            |> Result.toOption
            |> Option.filter owners.Contains
        else
            None

    let validProjectedGenerativeContract
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (sharedTypeIndex: ProjectedTypeIndex option)
        (constructorParameters: (StableKey * int) list)
        (ownerType: StableKey option)
        (genericParameters: StableKey list)
        (marker: StableKey option)
        (concurrencyPrimitive: ConcurrencyPrimitive option)
        (parameters: ParameterContract list)
        (takeFailureDispositions: (int * TakeFailureDispositionContract list) list)
        resultType
        failureType
        (constraints: ConstraintContract list)
        =
        match marker with
        | None -> concurrencyPrimitive <> Some RuntimeHostEntry
        | Some marker ->
            let typeIndex =
                sharedTypeIndex
                |> Option.defaultWith (fun () -> projectedTypeIndex declarations typeApplications fixedArrays)

            let mutable cutoff = false

            let contains =
                fun key ->
                    let found, exceeded = projectedTypeContainsIndexed typeIndex Map.empty marker key

                    cutoff <- cutoff || exceeded
                    found

            let escapingCallableContainsMarker =
                typeIndex.EscapingCallableKeys
                |> List.exists (fun key -> cutoff || contains key)

            let carriers =
                parameters
                |> List.filter (fun parameter -> parameter.Role = Ordinary && contains parameter.TypeKey)

            let validSupport =
                parameters
                |> List.forall (fun parameter ->
                    not (contains parameter.TypeKey)
                    || parameter.Role = Ordinary
                    || (parameter.Role = UsingCapability && parameter.Mode = Look))

            let validCarrierDisposition =
                parameters
                |> List.tryFindIndex (fun parameter -> contains parameter.TypeKey)
                |> Option.bind (fun index -> takeFailureDispositions |> List.tryFind (fst >> (=) index))
                |> Option.forall (fun (_, dispositions) ->
                    dispositions
                    |> List.forall (function
                        | DischargedContract _
                        | EnvironmentDischargedContract _
                        | CommittedContract _
                        | InvokedContract _ -> true
                        | ReturnedContract
                        | TransferredContract _ -> false))

            let validCarrier (parameter: ParameterContract) =
                Map.tryFind parameter.TypeKey typeIndex.Declarations
                |> Option.exists (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration type' ->
                        match type'.Kind with
                        | CallableTypeContract(_,
                                               scoped,
                                               escaping,
                                               _,
                                               nonBlocking,
                                               _,
                                               _,
                                               invocation,
                                               _,
                                               callableParameters,
                                               callableResult,
                                               callableFailure,
                                               _,
                                               _) ->
                            parameter.Role = Ordinary
                            && parameter.Mode = Take
                            && scoped
                            && not escaping
                            && invocation = Take
                            && (callableParameters |> List.exists contains)
                            && not (contains callableResult)
                            && (callableFailure |> Option.forall (contains >> not))
                        | _ -> false
                    | _ -> false)

            let lexicalSupportSubjects =
                parameters
                |> List.choose (fun parameter ->
                    if parameter.Role = UsingCapability then
                        Some parameter.TypeKey
                    else
                        None)
                |> Set.ofList

            concurrencyPrimitive = Some RuntimeHostEntry
            && (genericParameters |> List.filter ((=) marker) |> List.length) = 1
            && (constructorParameters |> List.exists (fst >> (=) marker) |> not)
            && (ownerType |> Option.forall (contains >> not))
            && carriers.Length = 1
            && (carriers |> List.forall validCarrier)
            && validSupport
            && validCarrierDisposition
            && not escapingCallableContainsMarker
            && not (contains resultType)
            && (failureType |> Option.forall (contains >> not))
            && (constraints
                |> List.forall (fun constraint' ->
                    not (contains constraint'.SubjectTypeKey)
                    && ((constraint'.ArgumentTypeKeys |> List.forall (contains >> not))
                        || lexicalSupportSubjects.Contains constraint'.SubjectTypeKey)))
            && not cutoff



    let validDispositionCategory isType isInfallibleFunction isTakeCallable allowUnknown parameterType =
        function
        | ReturnedContract -> true
        | TransferredContract key -> isType key || allowUnknown
        | DischargedContract key
        | CommittedContract key -> isInfallibleFunction key || allowUnknown
        | InvokedContract key
        | EnvironmentDischargedContract key -> key = parameterType && (isTakeCallable key || allowUnknown)

    let conformanceMatchChildren (applicationsByKey: Map<StableKey, TypeApplicationContract>) expected found =
        match Map.tryFind expected applicationsByKey, Map.tryFind found applicationsByKey with
        | Some left, Some right when
            left.TemplateKey = right.TemplateKey
            && left.HoleIndexes = right.HoleIndexes
            && left.ArgumentKeys.Length = right.ArgumentKeys.Length
            ->
            Some(List.zip left.ArgumentKeys right.ArgumentKeys)
        | _ -> None

    let verifySemanticIndex
        hasRelation
        hasGeneric
        (additionalTypes: Set<StableKey>)
        (additionalCallables: Set<StableKey>)
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        =
        let hasDuplicate (key: 'a -> 'b) (values: 'a list) =
            values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

        let declarationKeys = declarations |> List.map _.DeclarationKey |> Set.ofList
        let applicationKeys = typeApplications |> List.map _.TypeKey |> Set.ofList
        let fixedArrayKeys = fixedArrays |> List.map _.TypeKey |> Set.ofList
        let conformanceKeys = conformances |> List.map _.ConformanceKey |> Set.ofList

        let byKey =
            declarations
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList

        let applicationsByKey: Map<StableKey, TypeApplicationContract> =
            typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let typeOwnerKeys =
            Set.union
                (declarations
                 |> List.choose (fun declaration ->
                     match declaration.Shape with
                     | TypeDeclaration _ -> Some declaration.DeclarationKey
                     | _ -> None)
                 |> Set.ofList)
                applicationKeys

        let memberOwnerKeys =
            Set.unionMany
                [ declarations
                  |> List.choose (fun declaration ->
                      match declaration.Shape with
                      | TypeDeclaration _
                      | InterfaceDeclaration _ -> Some declaration.DeclarationKey
                      | _ -> None)
                  |> Set.ofList
                  applicationKeys
                  conformanceKeys ]

        let conformancesByKey =
            conformances
            |> List.map (fun value -> value.ConformanceKey, value)
            |> Map.ofList

        let cyclicParent =
            let states = Dictionary<StableKey, byte>()
            let mutable cyclic = false
            let mutable work = 0

            for conformance in conformances do
                if not cyclic && not (states.ContainsKey conformance.ConformanceKey) then
                    let path = ResizeArray<StableKey>()
                    let mutable current = Some conformance.ConformanceKey

                    while current.IsSome && not cyclic do
                        work <- work + 1

                        if work > 65536 then
                            cyclic <- true
                        else
                            let key = current.Value

                            match states.TryGetValue key with
                            | true, 1uy -> cyclic <- true
                            | true, _ -> current <- None
                            | _ ->
                                states[key] <- 1uy
                                path.Add key

                                current <-
                                    Map.tryFind key conformancesByKey
                                    |> Option.bind _.ParentConformanceKey
                                    |> Option.filter conformancesByKey.ContainsKey

                    for key in path do
                        states[key] <- 2uy

            cyclic

        let invalidParent conformance =
            conformance.ParentConformanceKey
            |> Option.exists (fun parentKey ->
                parentKey = conformance.ConformanceKey
                || not (conformanceKeys.Contains parentKey)
                || (Map.tryFind parentKey conformancesByKey
                    |> Option.exists (fun parent ->
                        parent.InterfaceKey <> conformance.InterfaceKey
                        || (parent.MemberBindings |> List.map fst |> Set.ofList)
                           <> (conformance.MemberBindings |> List.map fst |> Set.ofList)
                        || (parent.AssociatedItems |> List.map fst |> Set.ofList)
                           <> (conformance.AssociatedItems |> List.map fst |> Set.ofList))))

        let identityProblem =
            hasDuplicate _.DeclarationKey declarations
            || hasDuplicate (fun (value: TypeApplicationContract) -> value.TypeKey) typeApplications
            || hasDuplicate (fun (value: FixedArrayContract) -> value.TypeKey) fixedArrays
            || hasDuplicate
                (fun (application: TypeApplicationContract) ->
                    application.TemplateKey, application.ArgumentKeys, application.HoleIndexes)
                typeApplications
            || hasDuplicate (fun (array: FixedArrayContract) -> array.ElementTypeKey, array.Length) fixedArrays
            || hasDuplicate _.ConformanceKey conformances
            || not (Set.intersect declarationKeys applicationKeys).IsEmpty
            || not (Set.intersect declarationKeys fixedArrayKeys).IsEmpty
            || not (Set.intersect declarationKeys conformanceKeys).IsEmpty
            || not (Set.intersect applicationKeys fixedArrayKeys).IsEmpty
            || not (Set.intersect applicationKeys conformanceKeys).IsEmpty
            || not (Set.intersect fixedArrayKeys conformanceKeys).IsEmpty
            || conformances
               |> List.exists (fun conformance ->
                   hasDuplicate fst conformance.AssociatedItems
                   || hasDuplicate fst conformance.MemberBindings
                   || invalidParent conformance)
            || cyclicParent

        let resolvedTypeShapes = resolvedTypeShapeTable declarations typeApplications
        let resolvedTypeShape _ typeKey = resolvedTypeShapes typeKey

        let fixedArraysByKey: Map<StableKey, FixedArrayContract> =
            fixedArrays
            |> List.map (fun (value: FixedArrayContract) -> value.TypeKey, value)
            |> Map.ofList

        let dispositionCopy =
            projectedDispositionCopy declarations typeApplications fixedArrays

        let constructorParameterArities =
            declarations |> List.collect _.ConstructorParameters |> Map.ofList

        let constructorArity key =
            Map.tryFind key constructorParameterArities
            |> Option.orElseWith (fun () ->
                Map.tryFind key applicationsByKey
                |> Option.bind (fun application ->
                    if application.HoleIndexes.IsEmpty then
                        None
                    else
                        Some application.HoleIndexes.Length))

        let validName (value: string) =
            Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)

        let builtinType key =
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)
            |> Option.exists (BuiltinTypeIdentity.arity >> (=) 0)

        let concreteType key =
            builtinType key
            || additionalTypes.Contains key
            || (applicationsByKey |> Map.tryFind key |> Option.exists _.HoleIndexes.IsEmpty)
            || fixedArraysByKey.ContainsKey key
            || match Map.tryFind key byKey with
               | Some { Shape = TypeDeclaration _ } -> true
               | _ -> false

        let declaredGenericKeys =
            Set.union
                (declarations
                 |> List.collect (fun declaration ->
                     match declaration.Shape with
                     | ConstantDeclaration _ -> []
                     | TypeDeclaration type' -> type'.GenericParameters |> List.map snd
                     | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
                     | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
                     | InterfaceDeclaration interface' ->
                         [ yield interface'.SelfTypeKey
                           yield! interface'.GenericParameters |> List.map snd
                           yield! interface'.AssociatedTypes |> List.map (fun (_, item, _) -> item)
                           yield!
                               interface'.Methods
                               |> List.collect (fun method' -> method'.GenericParameters |> List.map snd) ])
                 |> Set.ofList)
                (conformances |> List.collect _.GenericParameters |> Set.ofList)

        let declaredType key =
            concreteType key
            || (not (Map.containsKey key constructorParameterArities)
                && declaredGenericKeys.Contains key)

        let genericParameter (declaration: DeclarationContract) key =
            match declaration.Shape with
            | ConstantDeclaration _ -> false
            | TypeDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | TypeAliasDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | FunctionDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | InterfaceDeclaration value ->
                value.SelfTypeKey = key
                || (value.GenericParameters |> List.exists (snd >> (=) key))
                || (value.AssociatedTypes |> List.exists (fun (_, item, _) -> item = key))
                || (value.AssociatedConstructors |> List.exists (fun (_, item, _, _) -> item = key))
                || (value.Methods
                    |> List.exists (fun method' -> method'.GenericParameters |> List.exists (snd >> (=) key)))

        let genericType declaration key =
            not (Map.containsKey key constructorParameterArities)
            && genericParameter declaration key

        let validType declaration key =
            concreteType key
            || genericType declaration key
            || (match declaration.Shape with
                | TypeDeclaration type' ->
                    match type'.Kind with
                    | CallableTypeContract _
                    | CFunctionPointerContract _
                    | TupleContract _ -> declaredType key
                    | _ -> false
                | _ -> false)
            || declaration.GenericCapsule.IsSome

        let validConstraint declaration (constraint': ConstraintContract) =
            match Map.tryFind constraint'.InterfaceKey byKey with
            | Some { Shape = InterfaceDeclaration interface' } ->
                let kindMatches parameter argument =
                    match Map.tryFind parameter constructorParameterArities with
                    | Some arity -> constructorArity argument = Some arity
                    | None -> validType declaration argument

                kindMatches interface'.SelfTypeKey constraint'.SubjectTypeKey
                && interface'.GenericParameters.Length = constraint'.ArgumentTypeKeys.Length
                && (List.zip (interface'.GenericParameters |> List.map snd) constraint'.ArgumentTypeKeys
                    |> List.forall (fun (parameter, argument) -> kindMatches parameter argument))
            | Some _ -> false
            | None ->
                declaration.GenericCapsule.IsSome
                && (validType declaration constraint'.SubjectTypeKey
                    || genericParameter declaration constraint'.SubjectTypeKey)
                && (constraint'.ArgumentTypeKeys
                    |> List.forall (fun argument ->
                        validType declaration argument || genericParameter declaration argument))

        let validParameter declaration (parameter: ParameterContract) =
            let builtin key =
                BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

            let allocator = builtin parameter.TypeKey = Some BuiltinTypeIdentity.Allocator

            let constrainedAllocator =
                match declaration.Shape with
                | FunctionDeclaration function' ->
                    function'.Constraints
                    |> List.exists (fun constraint' ->
                        constraint'.SubjectTypeKey = parameter.TypeKey
                        && builtin constraint'.InterfaceKey = Some BuiltinTypeIdentity.Allocator
                        && constraint'.ArgumentTypeKeys.IsEmpty)
                | _ -> false

            validName parameter.Name
            && validType declaration parameter.TypeKey
            && (match parameter.Role with
                | Ordinary -> not allocator || parameter.Mode = Look
                | UsingCapability -> not allocator && parameter.Mode = Look
                | StorageDestination -> (allocator || constrainedAllocator) && parameter.Mode = Look)

        let validParameterRoles (parameters: ParameterContract list) =
            parameters
            |> List.filter (fun parameter -> parameter.Role = StorageDestination)
            |> List.length
            |> fun count -> count <= 1

        let validAccessSummary hasReceiver (parameters: ParameterContract list) accesses =
            let parameterArray = List.toArray parameters

            let mode place =
                match place.Root with
                | ReceiverRoot when hasReceiver && parameterArray.Length > 0 -> Some parameterArray[0].Mode
                | ParameterRoot index ->
                    let index = index + if hasReceiver then 1 else 0

                    if index >= 0 && index < parameterArray.Length then
                        Some parameterArray[index].Mode
                    else
                        None
                | _ -> None

            accesses = (accesses |> AccessSummary.create |> AccessSummary.accesses)
            && validBoundaryPlacePathsIndexed
                byKey
                applicationsByKey
                hasReceiver
                parameters
                (accesses |> List.map _.Target)
            && (accesses
                |> List.forall (fun access ->
                    match access.AccessKind, mode access.Target with
                    | AccessLook, Some _
                    | AccessRetain, Some _
                    | AccessChange, Some Change
                    | AccessChange, Some Take
                    | AccessInvalidate, Some Change
                    | AccessInvalidate, Some Take
                    | AccessTake, Some Take -> true
                    | _ -> false))

        let validConstant typeKey value =
            match BuiltinTypeIdentity.tryParseStableKey (StableKey.value typeKey), value with
            | Some BuiltinTypeIdentity.I32, Int32ConstantContract _
            | Some BuiltinTypeIdentity.I64, Int64ConstantContract _
            | Some BuiltinTypeIdentity.USize, UnsignedConstantContract _
            | Some BuiltinTypeIdentity.Bool, BooleanConstantContract _ -> true
            | Some BuiltinTypeIdentity.U8, UnsignedConstantContract value -> value <= uint64 Byte.MaxValue
            | Some BuiltinTypeIdentity.U16, UnsignedConstantContract value -> value <= uint64 UInt16.MaxValue
            | Some BuiltinTypeIdentity.U32, UnsignedConstantContract value -> value <= uint64 UInt32.MaxValue
            | _ -> false

        let validDispositions
            (declaration: DeclarationContract)
            (failureType: StableKey option)
            (parameters: ParameterContract list)
            (rows: (int * TakeFailureDispositionContract list) list)
            =
            let takeIndices =
                parameters
                |> List.indexed
                |> List.choose (fun (index, parameter) ->
                    if parameter.Mode = Take && not (dispositionCopy parameter.TypeKey) then
                        Some index
                    else
                        None)

            let validDisposition parameterType =
                validDispositionCategory
                    (validType declaration)
                    (fun key ->
                        Map.tryFind key byKey
                        |> Option.exists (fun target ->
                            match target.Shape with
                            | FunctionDeclaration function' -> function'.FailureType.IsNone
                            | _ -> false))
                    (fun key ->
                        Map.tryFind key byKey
                        |> Option.exists (fun target ->
                            match target.Shape with
                            | TypeDeclaration { Kind = CallableTypeContract(_,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            Take,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _,
                                                                            _) } -> true
                            | _ -> false))
                    declaration.GenericCapsule.IsSome
                    parameterType

            (if failureType.IsSome then
                 rows |> List.map fst = takeIndices
             else
                 rows.IsEmpty)
            && rows = (rows |> List.distinct |> List.sort)
            && (rows
                |> List.forall (fun (index, dispositions) ->
                    List.contains index takeIndices
                    && not dispositions.IsEmpty
                    && dispositions = (dispositions |> List.distinct |> List.sort)
                    && (dispositions |> List.forall (validDisposition parameters[index].TypeKey))))

        let validAuthenticatedTypeShape (declaration: DeclarationContract) (type': TypeDeclarationContract) =
            match AuthenticatedTypeIdentity.tryStableKey (StableKey.value declaration.DeclarationKey) with
            | None -> true
            | Some identity ->
                let expected = AuthenticatedTypeIdentity.shape identity
                let parameters = type'.GenericParameters |> List.map snd

                let parameter index = parameters |> List.tryItem index

                let fields =
                    type'.Fields
                    |> List.map (fun field ->
                        expected.Fields
                        |> List.tryFindIndex (fst >> (=) field.Name)
                        |> Option.bind (fun fieldIndex ->
                            let _, parameterIndex = expected.Fields[fieldIndex]

                            parameter parameterIndex
                            |> Option.filter ((=) field.TypeKey)
                            |> Option.map (fun _ -> field.Name)))

                let cases =
                    type'.Cases
                    |> List.map (fun case' ->
                        expected.Cases
                        |> List.tryFind (fst >> (=) case'.Name)
                        |> Option.bind (fun (_, parameterIndexes) ->
                            if case'.Fields.Length <> parameterIndexes.Length then
                                None
                            else
                                List.zip case'.Fields parameterIndexes
                                |> List.forall (fun (field, parameterIndex) ->
                                    parameter parameterIndex = Some field.TypeKey)
                                |> fun valid -> if valid then Some case'.Name else None))

                type'.GenericParameters |> List.map fst = expected.GenericParameters
                && (match expected.Kind, type'.Kind with
                    | AuthenticatedStruct, StructContract
                    | AuthenticatedUnion, UnionContract
                    | AuthenticatedEnum, EnumContract -> true
                    | _ -> false)
                && type'.Representation.IsNone
                && not type'.MoveOnlyRoot
                && not type'.MustDropRoot
                && not type'.NoSendRoot
                && not type'.NoSuspendRoot
                && fields = (expected.Fields |> List.map (fst >> Some))
                && cases = (expected.Cases |> List.map (fst >> Some))

        let shapeProblem (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration type' ->
                if
                    not (validAuthenticatedTypeShape declaration type')
                    || type'.Fields
                       |> List.exists (fun field ->
                           (not (validName field.Name)
                            && (match type'.Kind with
                                | TupleContract _ -> false
                                | _ -> true))
                           || not (validType declaration field.TypeKey))
                    || type'.Cases
                       |> List.exists (fun case ->
                           not (validName case.Name)
                           || case.Fields
                              |> List.exists (fun field ->
                                  not (validName field.Name) || not (validType declaration field.TypeKey)))
                    || type'.GenericParameters
                       |> List.exists (fun (name, key) ->
                           not (validName name) || not (genericParameter declaration key))
                    || (match type'.Kind with
                        | OpaqueContract payload -> not (validType declaration payload)
                        | TupleContract elements ->
                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || type'.Representation.IsSome
                            || not type'.Cases.IsEmpty
                            || elements.Length <> type'.Fields.Length
                            || (elements |> List.exists (validType declaration >> not))
                            || (List.zip elements type'.Fields
                                |> List.mapi (fun index (element, field) ->
                                    field.Name <> string index || field.TypeKey <> element)
                                |> List.contains true)
                        | CFunctionPointerContract(_, parameters, result) ->
                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || not (validType declaration result)
                            || (parameters |> List.exists (validType declaration >> not))
                        | CallableTypeContract(_,
                                               scoped,
                                               escaping,
                                               _,
                                               nonBlocking,
                                               _,
                                               _,
                                               invocation,
                                               modes,
                                               parameters,
                                               result,
                                               failure,
                                               _,
                                               effects) ->
                            let callableType key =
                                declaredType key || declaration.GenericCapsule.IsSome

                            not (validCallableTypeIdentity declaration.DeclarationKey type'.Kind)
                            || not (validEffectContract nonBlocking effects)
                            || scoped && escaping
                            || type'.MoveOnlyRoot <> (invocation = Take)
                            || modes.Length <> parameters.Length
                            || not (callableType result)
                            || (failure |> Option.exists (callableType >> not))
                            || (parameters |> List.exists (callableType >> not))
                        | _ -> false)
                then
                    Some "invalid typed declaration shape"
                else
                    None
            | ConstantDeclaration(typeKey, value) ->
                let invalidOwner =
                    if (StableKey.value declaration.DeclarationKey).Contains("/member/", StringComparison.Ordinal) then
                        match
                            tryExactProjectedOwner typeOwnerKeys declaration
                            |> Option.bind (fun key -> Map.tryFind key byKey)
                        with
                        | Some { Shape = TypeDeclaration _ } -> false
                        | _ -> true
                    else
                        StableKey.value declaration.DeclarationKey
                        <> StableKey.value declaration.ModuleKey + "/const/" + declaration.Name

                if
                    invalidOwner
                    || not (validConstant typeKey value)
                    || value = UnitConstantContract
                    || not declaration.ConstructorParameters.IsEmpty
                    || not declaration.Relations.IsEmpty
                    || declaration.GenericCapsule.IsSome
                    || declaration.CodeSymbol.IsSome
                then
                    Some "invalid constant declaration contract"
                else
                    None
            | TypeAliasDeclaration alias ->
                if
                    alias.GenericParameters
                    |> List.exists (fun (name, key) -> not (validName name) || not (genericParameter declaration key))
                    || (not (validType declaration alias.TargetTypeKey)
                        && constructorArity alias.TargetTypeKey |> Option.isNone)
                then
                    Some "invalid type alias contract"
                else
                    None
            | FunctionDeclaration function' ->
                let cleanupOwner =
                    tryExactProjectedOwner typeOwnerKeys declaration
                    |> Option.bind (fun owner ->
                        match Map.tryFind owner byKey, Map.tryFind owner applicationsByKey with
                        | Some { Shape = TypeDeclaration { MustDropRoot = true } }, _ -> Some owner
                        | _, Some application ->
                            match Map.tryFind application.TemplateKey byKey with
                            | Some { Shape = TypeDeclaration { MustDropRoot = true } } -> Some owner
                            | _ when
                                match
                                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey)
                                with
                                | Some BuiltinTypeIdentity.List
                                | Some BuiltinTypeIdentity.SmallList
                                | Some BuiltinTypeIdentity.SmallListIterator
                                | Some BuiltinTypeIdentity.OwnedArray
                                | Some BuiltinTypeIdentity.Shared
                                | Some BuiltinTypeIdentity.Weak -> true
                                | _ -> false
                                ->
                                Some owner
                            | _ -> None
                        | _ -> None)

                let dispositionsValid =
                    validDispositions
                        declaration
                        function'.FailureType
                        function'.Parameters
                        function'.TakeFailureDispositions

                let cleanupValid =
                    not function'.IsCleanup
                    || (function'.HasReceiver
                        && function'.Parameters.Length = 1
                        && function'.Parameters.Head.Name = "self"
                        && function'.Parameters.Head.Role = Ordinary
                        && function'.Parameters.Head.Mode = Take
                        && (cleanupOwner
                            |> Option.exists (fun owner ->
                                owner = function'.Parameters.Head.TypeKey || declaration.GenericCapsule.IsSome))
                        && BuiltinTypeIdentity.tryParseStableKey (StableKey.value function'.ResultType) = Some
                            BuiltinTypeIdentity.Unit
                        && function'.FailureType.IsNone
                        && function'.NoAlloc
                        && not function'.MayPanic
                        && not function'.MayTrap
                        && function'.Execution = DirectContract)

                let primitiveValid =
                    match function'.CompilerPrimitive with
                    | None -> true
                    | Some primitive ->
                        let validate =
                            match primitive with
                            | SuspendExecution ->
                                CompilerPrimitiveContract.validSuspendExecution (
                                    BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.I32
                                )
                            | ProcessArgumentCount
                            | ProcessArgument ->
                                CompilerPrimitiveContract.validProcessArguments
                                    primitive
                                    (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize)
                                    (fun key ->
                                        StableKey.create key
                                        |> Result.toOption
                                        |> Option.bind (fun key -> Map.tryFind key applicationsByKey)
                                        |> Option.exists (fun application ->
                                            BuiltinTypeIdentity.tryParseStableKey (
                                                StableKey.value application.TemplateKey
                                            ) = Some BuiltinTypeIdentity.Span
                                            && application.HoleIndexes.IsEmpty
                                            && (match application.ArgumentKeys with
                                                | [ element ] ->
                                                    match
                                                        BuiltinTypeIdentity.tryParseStableKey (
                                                            StableKey.value element
                                                        )
                                                    with
                                                    | Some BuiltinTypeIdentity.U8
                                                    | Some BuiltinTypeIdentity.U16 -> true
                                                    | _ -> false
                                                | _ -> false)))

                        declaration.GenericCapsule.IsNone
                        && function'.Ffi.IsNone
                        && function'.ConcurrencyPrimitive.IsNone
                        && function'.RuntimeLinkRole.IsNone
                        && not function'.MayPanic
                        && (function'.MayTrap = (primitive = ProcessArgument))
                        && validate
                            { GenericArity = function'.GenericParameters.Length
                              OwnerType = tryExactProjectedOwner typeOwnerKeys declaration |> Option.map StableKey.value
                              IsCleanup = function'.IsCleanup
                              HasReceiver = function'.HasReceiver
                              UnsafeCallerObligation = function'.UnsafeCallerObligation
                              CExported = function'.CExported
                              ParameterRoles = function'.Parameters |> List.map _.Role
                              ParameterModes = function'.Parameters |> List.map _.Mode
                              ParameterTypes = function'.Parameters |> List.map (_.TypeKey >> StableKey.value)
                              ResultType = StableKey.value function'.ResultType
                              FailureType = function'.FailureType |> Option.map StableKey.value
                              Pure = function'.Pure
                              NoAlloc = function'.NoAlloc
                              NonBlocking = function'.NonBlocking
                              Effects = function'.Effects.Domains |> Set.ofList
                              Blocking = function'.Effects.Blocking
                              ActualExecution =
                                match function'.ActualExecution with
                                | DirectContract -> Direct
                                | SelectableContract -> Selectable
                                | SuspendingContract -> Suspending
                              PublishedExecution =
                                match function'.Execution with
                                | DirectContract -> Direct
                                | SelectableContract -> Selectable
                                | SuspendingContract -> Suspending
                              HasBody =
                                declaration.CodeSymbol.IsSome
                                || (declaration.GenericCapsule.IsSome
                                    && additionalCallables.Contains declaration.DeclarationKey) }

                let concurrencyPrimitiveValid =
                    let memberDeclaration =
                        tryExactProjectedOwner typeOwnerKeys declaration |> Option.isSome

                    let receiver mode =
                        memberDeclaration
                        && function'.HasReceiver
                        && (function'.Parameters
                            |> List.tryHead
                            |> Option.exists (fun parameter -> parameter.Mode = mode))

                    let common =
                        function'.CompilerPrimitive.IsNone
                        && function'.Ffi.IsNone
                        && not function'.CExported
                        && function'.RuntimeLinkRole.IsNone

                    match function'.ConcurrencyPrimitive with
                    | None -> true
                    | Some RuntimeHostEntry ->
                        common
                        && memberDeclaration
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                        && function'.GenerativeParameter.IsSome
                        && function'.ActualExecution = DirectContract
                        && function'.Execution = DirectContract
                    | Some MutexAcquire
                    | Some MutexScopedAcquire
                    | Some RwLockReadAcquire
                    | Some RwLockWriteAcquire
                    | Some RwLockScopedReadAcquire
                    | Some RwLockScopedWriteAcquire -> common && receiver Change && not function'.IsCleanup
                    | Some LockGuardRelease ->
                        common
                        && receiver Take
                        && function'.IsCleanup
                        && function'.Parameters.Length = 1
                    | Some RetainedCallbackFinish ->
                        common
                        && receiver Take
                        && function'.Parameters.Length = 1
                        && (not function'.IsCleanup
                            || (BuiltinTypeIdentity.tryParseStableKey (StableKey.value function'.ResultType) = Some
                                    BuiltinTypeIdentity.Unit
                                && function'.FailureType.IsNone))
                    | Some RetainedCallbackStart ->
                        common
                        && memberDeclaration
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                    | Some RuntimeScopeSpawn -> common && receiver Change && not function'.IsCleanup
                    | Some StructuredCallbackScope ->
                        common
                        && not memberDeclaration
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                        && (function'.Parameters |> List.map _.Role) = [ Ordinary
                                                                         Ordinary
                                                                         Ordinary
                                                                         StorageDestination ]
                        && (function'.Parameters |> List.map _.Mode) = [ Look; Take; Take; Look ]
                    | Some StructuredChildStart ->
                        common
                        && receiver Change
                        && not function'.IsCleanup
                        && (function'.Parameters |> List.map _.Mode) = [ Change; Take ]

                let generativeValid =
                    let owner = tryExactProjectedOwner typeOwnerKeys declaration

                    validProjectedGenerativeContract
                        declarations
                        typeApplications
                        fixedArrays
                        None
                        declaration.ConstructorParameters
                        owner
                        (function'.GenericParameters |> List.map snd)
                        function'.GenerativeParameter
                        function'.ConcurrencyPrimitive
                        function'.Parameters
                        function'.TakeFailureDispositions
                        function'.ResultType
                        function'.FailureType
                        function'.Constraints
                    && (function'.GenerativeParameter.IsNone || declaration.GenericCapsule.IsSome)
                    && (function'.GenerativeParameter.IsNone || owner.IsSome)

                let runtimeLinkValid =
                    let common =
                        declaration.GenericCapsule.IsNone
                        && function'.GenericParameters.IsEmpty
                        && function'.CompilerPrimitive.IsNone
                        && function'.ConcurrencyPrimitive.IsNone
                        && function'.Ffi.IsNone
                        && not function'.CExported
                        && not function'.UnsafeCallerObligation
                        && not function'.HasReceiver
                        && not function'.IsCleanup
                        && function'.FailureType.IsNone
                        && function'.ActualExecution = DirectContract
                        && function'.Execution = DirectContract
                        && not (
                            (StableKey.value declaration.DeclarationKey).Contains("/member/", StringComparison.Ordinal)
                        )

                    match function'.RuntimeLinkRole with
                    | None -> true
                    | Some ForeignThreadStartSupport ->
                        common && (function'.Parameters |> List.map _.Mode) = [ Look; Look ]
                    | Some ForeignThreadJoinSupport ->
                        common
                        && (function'.Parameters |> List.map _.Mode) = [ Take ]
                        && BuiltinTypeIdentity.tryParseStableKey (StableKey.value function'.ResultType) = Some
                            BuiltinTypeIdentity.Bool

                if
                    not (validType declaration function'.ResultType)
                    || (function'.FailureType |> Option.exists (validType declaration >> not))
                    || not (validParameterRoles function'.Parameters)
                    || (function'.Parameters |> List.exists (validParameter declaration >> not))
                    || (function'.GenericParameters
                        |> List.exists (fun (name, key) ->
                            not (validName name) || not (genericParameter declaration key)))
                    || (function'.GenerativeParameter
                        |> Option.exists (fun marker ->
                            function'.GenericParameters |> List.exists (snd >> (=) marker) |> not))
                    || (function'.Constraints |> List.exists (validConstraint declaration >> not))
                    || (function'.HasReceiver
                        && (function'.Parameters.IsEmpty || function'.Parameters.Head.Name <> "self"))
                    || not (validEffectContract function'.NonBlocking function'.Effects)
                    || not (validAccessSummary function'.HasReceiver function'.Parameters function'.Accesses)
                    || not (
                        validLockOrderPathsIndexed
                            byKey
                            applicationsByKey
                            function'.HasReceiver
                            function'.Parameters
                            function'.LockOrder
                    )
                    || not dispositionsValid
                    || not cleanupValid
                    || not primitiveValid
                    || not concurrencyPrimitiveValid
                    || not generativeValid
                    || not runtimeLinkValid
                then
                    Some "invalid callable contract"
                elif declaration.GenericCapsule.IsSome && declaration.CodeSymbol.IsSome then
                    Some "generic callable has a native symbol"
                elif
                    declaration.GenericCapsule.IsNone
                    && not (
                        additionalCallables.Contains declaration.DeclarationKey
                        && declaration.CodeSymbol.IsNone
                    )
                    && (match function'.CExported, function'.Ffi, declaration.CodeSymbol with
                        | true, None, Some symbol -> symbol <> declaration.Name
                        | true, _, _ -> true
                        | false, Some _, Some symbol ->
                            String.IsNullOrWhiteSpace symbol || symbol |> Seq.exists Char.IsControl
                        | false, Some _, None -> true
                        | false, None, symbol -> symbol <> Some(codeSymbol declaration.DeclarationKey))
                then
                    Some "invalid package-stable native symbol"
                else
                    None
            | InterfaceDeclaration interface' ->
                let associatedNames =
                    (interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name))
                    @ (interface'.AssociatedConstructors |> List.map (fun (name, _, _, _) -> name))
                    @ (interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name))
                    @ (interface'.AssociatedRelations |> List.map fst)

                let methodNames = interface'.Methods |> List.map _.Name
                let memberPrefix = StableKey.value declaration.DeclarationKey + "/member/"
                let interfacePrefix = StableKey.value declaration.DeclarationKey

                let symbolicKeys =
                    interface'.SelfTypeKey :: (interface'.GenericParameters |> List.map snd)
                    @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                    @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))

                let canonicalSymbols =
                    StableKey.value interface'.SelfTypeKey = interfacePrefix + "/Self"
                    && (interface'.GenericParameters
                        |> List.forall (fun (name, key) -> StableKey.value key = interfacePrefix + "/parameter/" + name))
                    && (interface'.AssociatedTypes
                        |> List.forall (fun (name, key, _) ->
                            StableKey.value key = interfacePrefix + "/associated/" + name))
                    && (interface'.AssociatedConstructors
                        |> List.forall (fun (name, key, _, _) ->
                            StableKey.value key = interfacePrefix + "/associated/" + name))

                let defaultNoopValid =
                    not interface'.DefaultNoop
                    || (match interface'.GenericParameters, interface'.Methods with
                        | [ _, payload ], [ method' ] ->
                            not method'.HasReceiver
                            && method'.GenericParameters.IsEmpty
                            && method'.Parameters.Length = 1
                            && method'.Parameters.Head.Role = Ordinary
                            && method'.Parameters.Head.Mode = Take
                            && method'.Parameters.Head.TypeKey = payload
                            && BuiltinTypeIdentity.tryParseStableKey (StableKey.value method'.ResultType) = Some
                                BuiltinTypeIdentity.Unit
                            && method'.FailureType.IsNone
                            && method'.NoAlloc
                            && method'.NoPanic
                            && method'.NoTrap
                            && method'.Execution = DirectContract
                        | _ -> false)

                if not canonicalSymbols then
                    Some $"noncanonical interface symbolic identity: {declaration.Name}"
                elif symbolicKeys.Length <> (symbolicKeys |> Set.ofList |> Set.count) then
                    Some $"duplicate interface symbolic identity: {declaration.Name}"
                elif
                    not (genericParameter declaration interface'.SelfTypeKey)
                    || not defaultNoopValid
                    || associatedNames.Length <> (associatedNames |> Set.ofList |> Set.count)
                    || methodNames.Length <> (methodNames |> Set.ofList |> Set.count)
                    || associatedNames |> List.exists (validName >> not)
                    || methodNames |> List.exists (validName >> not)
                    || interface'.AssociatedTypes
                       |> List.exists (fun (_, _, defaultType) ->
                           defaultType |> Option.exists (validType declaration >> not))
                    || interface'.AssociatedConstructors
                       |> List.exists (fun (_, key, arity, defaultType) ->
                           arity <= 0
                           || Map.tryFind key constructorParameterArities <> Some arity
                           || defaultType |> Option.exists (fun value -> constructorArity value <> Some arity))
                    || interface'.AssociatedConsts
                       |> List.exists (fun (_, typeKey, defaultValue) ->
                           not (validType declaration typeKey)
                           || defaultValue |> Option.exists (validConstant typeKey >> not))
                    || interface'.Methods
                       |> List.exists (fun method' ->
                           StableKey.value method'.MemberKey <> memberPrefix + method'.Name
                           || not (validParameterRoles method'.Parameters)
                           || method'.Parameters
                              |> List.exists (fun parameter -> not (validParameter declaration parameter))
                           || not (validType declaration method'.ResultType)
                           || method'.FailureType |> Option.exists (validType declaration >> not)
                           || not (validEffectContract method'.NonBlocking method'.Effects)
                           || method'.GenericParameters
                              |> List.exists (fun (name, key) ->
                                  not (validName name) || not (genericParameter declaration key))
                           || not (
                               validDispositions
                                   declaration
                                   method'.FailureType
                                   method'.Parameters
                                   method'.TakeFailureDispositions
                           )
                           || method'.Relations |> List.exists (hasRelation >> not)
                           || not (validAccessSummary method'.HasReceiver method'.Parameters method'.Accesses))
                then
                    Some "invalid typed interface contract"
                else
                    None

        let declarationProblem =
            declarations
            |> List.tryPick (fun declaration ->
                let structuralType =
                    match declaration.Shape with
                    | TypeDeclaration { Kind = TupleContract _ }
                    | TypeDeclaration { Kind = CallableTypeContract _ }
                    | TypeDeclaration { Kind = CFunctionPointerContract _ } -> true
                    | _ -> false

                let genericKeys =
                    match declaration.Shape with
                    | ConstantDeclaration _ -> []
                    | TypeDeclaration shape -> shape.GenericParameters |> List.map snd
                    | TypeAliasDeclaration shape -> shape.GenericParameters |> List.map snd
                    | FunctionDeclaration shape -> shape.GenericParameters |> List.map snd
                    | InterfaceDeclaration shape ->
                        shape.SelfTypeKey
                        :: ((shape.GenericParameters |> List.map snd)
                            @ (shape.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                            @ (shape.Methods
                               |> List.collect (fun method' -> method'.GenericParameters |> List.map snd)))

                if
                    hasDuplicate fst declaration.ConstructorParameters
                    || declaration.ConstructorParameters
                       |> List.exists (fun (key, arity) -> arity <= 0 || not (List.contains key genericKeys))
                then
                    Some "invalid constructor parameter contract"
                elif not structuralType && not (validName declaration.Name) then
                    Some "invalid declaration name"
                elif
                    match declaration.Shape with
                    | FunctionDeclaration _ when
                        (StableKey.value declaration.DeclarationKey).Contains("/member/", StringComparison.Ordinal)
                        ->
                        tryExactProjectedOwner memberOwnerKeys declaration |> Option.isNone
                    | _ -> false
                then
                    Some "function member identity does not match its exact owner and name"
                elif
                    not structuralType
                    && not (
                        (StableKey.value declaration.DeclarationKey)
                            .StartsWith(StableKey.value declaration.ModuleKey + "/", StringComparison.Ordinal)
                    )
                    && not (
                        applicationKeys
                        |> Seq.exists (fun application ->
                            (StableKey.value declaration.DeclarationKey)
                                .StartsWith(StableKey.value application + "/member/", StringComparison.Ordinal))
                    )
                then
                    Some
                        $"declaration is outside its module identity: declaration={StableKey.value declaration.DeclarationKey} module={StableKey.value declaration.ModuleKey}"
                elif declaration.Relations |> List.exists (hasRelation >> not) then
                    Some "missing relation companion"
                elif declaration.GenericCapsule |> Option.exists (hasGeneric >> not) then
                    Some
                        $"missing generic capsule: declaration={StableKey.value declaration.DeclarationKey} capsule={declaration.GenericCapsule |> Option.map ContentHash.value}"
                elif
                    declaration.CodeSymbol.IsSome
                    && not (
                        match declaration.Shape with
                        | FunctionDeclaration _ -> true
                        | _ -> false
                    )
                then
                    Some "non-callable declaration has a native symbol"
                else
                    shapeProblem declaration
                    |> Option.map (fun problem -> $"{problem}: {declaration.Name}"))

        let conformanceProblem =
            conformances
            |> List.tryPick (fun conformance ->
                match Map.tryFind conformance.InterfaceKey byKey with
                | Some { Shape = InterfaceDeclaration interface' } ->
                    let associated = conformance.AssociatedItems |> Map.ofList
                    let members = conformance.MemberBindings |> Map.ofList

                    let substitution =
                        [ yield interface'.SelfTypeKey, conformance.TargetTypeKey
                          yield! List.zip (interface'.GenericParameters |> List.map snd) conformance.InterfaceArguments
                          yield!
                              interface'.AssociatedTypes
                              |> List.choose (fun (name, key, _) ->
                                  match Map.tryFind name associated with
                                  | Some(AssociatedTypeContract value) -> Some(key, value)
                                  | _ -> None)
                          yield!
                              interface'.AssociatedConstructors
                              |> List.choose (fun (name, key, _, _) ->
                                  match Map.tryFind name associated with
                                  | Some(AssociatedConstructorContract(_, value)) -> Some(key, value)
                                  | _ -> None) ]
                        |> Map.ofList

                    let substitute key =
                        Map.tryFind key substitution |> Option.defaultValue key

                    let requiredAssociated =
                        (interface'.AssociatedTypes
                         |> List.map (fun (name, _, _) -> name, "type", None, None))
                        @ (interface'.AssociatedConstructors
                           |> List.map (fun (name, _, arity, _) -> name, "constructor", None, Some arity))
                        @ (interface'.AssociatedConsts
                           |> List.map (fun (name, typeKey, _) -> name, "const", Some typeKey, None))
                        @ (interface'.AssociatedRelations
                           |> List.map (fun (name, _) -> name, "relation", None, None))
                        |> List.map (fun (name, kind, typeKey, arity) -> name, (kind, typeKey, arity))
                        |> Map.ofList

                    let associatedValid =
                        associated.Count = requiredAssociated.Count
                        && requiredAssociated
                           |> Map.forall (fun name (kind, typeKey, arity) ->
                               match kind, typeKey, arity, Map.tryFind name associated with
                               | "type", _, _, Some(AssociatedTypeContract key) -> concreteType key
                               | "constructor", _, Some expected, Some(AssociatedConstructorContract(actual, key)) ->
                                   actual = expected && constructorArity key = Some expected
                               | "const", Some expected, _, Some(AssociatedConstContract value) ->
                                   validConstant (substitute expected) value
                               | "relation", _, _, Some(AssociatedRelationContract hash) -> hasRelation hash
                               | _ -> false)

                    let membersValid =
                        members.Count = interface'.Methods.Length
                        && interface'.Methods
                           |> List.forall (fun method' ->
                               match Map.tryFind method'.MemberKey members with
                               | Some bound ->
                                   match Map.tryFind bound byKey with
                                   | Some { Shape = FunctionDeclaration _ } -> true
                                   | _ -> additionalCallables.Contains bound
                               | None -> false)

                    let selfKindValid =
                        match Map.tryFind interface'.SelfTypeKey constructorParameterArities with
                        | Some arity -> constructorArity conformance.TargetTypeKey = Some arity
                        | None -> concreteType conformance.TargetTypeKey

                    let constraintsValid =
                        (conformance.Constraints.IsEmpty
                         || applicationsByKey.ContainsKey conformance.TargetTypeKey)
                        && (conformance.Constraints
                            |> List.forall (fun prerequisite ->
                                (conformance.GenericParameters
                                 |> List.exists (fun key -> key = prerequisite.SubjectTypeKey))
                                && prerequisite.ArgumentTypeKeys.IsEmpty
                                && (match Map.tryFind prerequisite.InterfaceKey byKey with
                                    | Some { Shape = InterfaceDeclaration required } ->
                                        required.GenericParameters.IsEmpty
                                    | _ -> false)))

                    let interfaceArgumentsValid =
                        interface'.GenericParameters.Length = conformance.InterfaceArguments.Length
                        && (List.zip interface'.GenericParameters conformance.InterfaceArguments
                            |> List.forall (fun ((_, parameter), argument) ->
                                match Map.tryFind parameter constructorParameterArities with
                                | Some arity -> constructorArity argument = Some arity
                                | None -> concreteType argument))

                    if not selfKindValid then
                        Some "conformance target type is not declared"
                    elif not constraintsValid then
                        Some "invalid conformance prerequisites"
                    elif conformance.InterfaceArguments.Length <> interface'.GenericParameters.Length then
                        Some "conformance interface arity mismatch"
                    elif not interfaceArgumentsValid then
                        Some "conformance interface argument type is not declared"
                    elif not associatedValid then
                        Some "invalid conformance associated items"
                    elif not membersValid then
                        Some
                            $"invalid conformance member bindings: {StableKey.value conformance.ConformanceKey} members={members
                                                                                                                         |> Map.toList
                                                                                                                         |> List.map (fun (slot, bound) -> StableKey.value slot, StableKey.value bound, Map.containsKey bound byKey)} required={interface'.Methods
                                                                                                                                                                                                                                                |> List.map (fun method' -> StableKey.value method'.MemberKey)}"
                    else
                        None
                | _ -> Some "conformance interface is not declared")

        let associatedSlots =
            declarations
            |> List.collect (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration interface' ->
                    interface'.AssociatedTypes |> List.map (fun (_, slot, _) -> slot, interface')
                | _ -> [])
            |> Map.ofList

        let applicationProblem =
            typeApplications
            |> List.tryPick (fun (application: TypeApplicationContract) ->
                let parameterKinds =
                    match BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) with
                    | Some identity when BuiltinTypeIdentity.arity identity > 0 ->
                        Some(List.replicate (BuiltinTypeIdentity.arity identity) None)
                    | _ ->
                        match Map.tryFind application.TemplateKey constructorParameterArities with
                        | Some arity -> Some(List.replicate arity None)
                        | None when Map.containsKey application.TemplateKey associatedSlots ->
                            let interface' = associatedSlots[application.TemplateKey]
                            Some(List.replicate (interface'.GenericParameters.Length + 1) None)
                        | None ->
                            Map.tryFind application.TemplateKey byKey
                            |> Option.bind (fun declaration ->
                                match declaration.Shape with
                                | TypeDeclaration type' when not type'.GenericParameters.IsEmpty ->
                                    type'.GenericParameters
                                    |> List.map (fun (_, key) -> Map.tryFind key constructorParameterArities)
                                    |> Some
                                | _ -> None)

                let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                let canonicalHoles =
                    application.HoleIndexes = (application.HoleIndexes |> List.distinct |> List.sort)
                    && application.HoleIndexes
                       |> List.forall (fun index -> index >= 0 && index < length)

                let arguments = Queue<StableKey>(application.ArgumentKeys)
                let holes = application.HoleIndexes |> Set.ofList

                let slots =
                    if canonicalHoles then
                        [ 0 .. length - 1 ]
                        |> List.map (fun index ->
                            if holes.Contains index then
                                None
                            else
                                Some(arguments.Dequeue()))
                        |> Some
                    else
                        None

                let kindValid =
                    match parameterKinds, slots with
                    | Some kinds, Some slots when kinds.Length = slots.Length ->
                        List.zip kinds slots
                        |> List.forall (function
                            | _, None -> true
                            | Some expectedArity, Some argument -> constructorArity argument = Some expectedArity
                            | None, Some argument ->
                                constructorArity argument |> Option.isNone && declaredType argument)
                    | _ -> false

                let expectedIdentity =
                    slots
                    |> Option.map (fun slots ->
                        if application.HoleIndexes.IsEmpty then
                            typeApplicationKey application.TemplateKey application.ArgumentKeys
                        else
                            typeConstructorKey application.TemplateKey slots)

                if
                    not canonicalHoles
                    || (Map.containsKey application.TemplateKey associatedSlots
                        && not application.HoleIndexes.IsEmpty)
                    || Some application.TypeKey <> expectedIdentity
                    || not kindValid
                then
                    let declaredGenerics = additionalTypes |> Seq.map StableKey.value |> Seq.toList

                    Some
                        $"invalid type application '{StableKey.value application.TypeKey}' from '{StableKey.value application.TemplateKey}': arguments={application.ArgumentKeys
                                                                                                                                                        |> List.map (fun key -> StableKey.value key, declaredType key)} holes={application.HoleIndexes} kinds={parameterKinds} canonical={canonicalHoles} identity={Some application.TypeKey = expectedIdentity} kind={kindValid} declaredGenerics={declaredGenerics}"
                else
                    None)

        let fixedArrayProblem =
            fixedArrays
            |> List.tryPick (fun array ->
                if
                    array.TypeKey <> fixedArrayKey array.ElementTypeKey array.Length
                    || not (declaredType array.ElementTypeKey)
                then
                    Some "invalid fixed-array type"
                else
                    None)

        let mutable conformanceMatchWork = 0

        let chargeConformanceMatch () =
            conformanceMatchWork <- conformanceMatchWork + 1

            if conformanceMatchWork > 1048576 then
                invalidOp "BND001 projection conformance matching exceeds the admitted work budget"

        let conformanceMatchChildren = conformanceMatchChildren applicationsByKey

        let conformanceBindings (general: ConformanceContract) (specific: ConformanceContract) =
            if
                general.InterfaceKey <> specific.InterfaceKey
                || general.InterfaceArguments.Length <> specific.InterfaceArguments.Length
            then
                None
            else
                let parameters = general.GenericParameters |> Set.ofList

                SemanticTypeGraph.tryMatchPairs
                    chargeConformanceMatch
                    parameters
                    conformanceMatchChildren
                    ((general.TargetTypeKey, specific.TargetTypeKey)
                     :: List.zip general.InterfaceArguments specific.InterfaceArguments)

        let conformanceSubsumes general specific =
            conformanceBindings general specific |> Option.isSome

        let specializationContractMatches (parent: ConformanceContract) (child: ConformanceContract) =
            match conformanceBindings parent child with
            | None -> false
            | Some bindings ->
                let rec substitute visiting key =
                    match Map.tryFind key bindings with
                    | Some value when not (Set.contains key visiting) -> substitute (Set.add key visiting) value
                    | _ ->
                        match Map.tryFind key applicationsByKey with
                        | Some application ->
                            if application.HoleIndexes.IsEmpty then
                                typeApplicationKey
                                    (substitute (Set.add key visiting) application.TemplateKey)
                                    (application.ArgumentKeys |> List.map (substitute (Set.add key visiting)))
                            else
                                let holes = application.HoleIndexes |> Set.ofList
                                let supplied = Queue<StableKey>(application.ArgumentKeys)
                                let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                                typeConstructorKey
                                    (substitute (Set.add key visiting) application.TemplateKey)
                                    [ for index in 0 .. length - 1 do
                                          if holes.Contains index then
                                              yield None
                                          else
                                              yield Some(substitute (Set.add key visiting) (supplied.Dequeue())) ]
                        | None -> key

                let normalize =
                    function
                    | AssociatedTypeContract key -> AssociatedTypeContract(substitute Set.empty key)
                    | AssociatedConstructorContract(arity, key) ->
                        AssociatedConstructorContract(arity, substitute Set.empty key)
                    | value -> value

                (parent.AssociatedItems
                 |> List.map (fun (name, value) -> name, normalize value)
                 |> Map.ofList) = (child.AssociatedItems |> Map.ofList)
                && (parent.MemberBindings |> List.map fst |> Set.ofList) = (child.MemberBindings
                                                                            |> List.map fst
                                                                            |> Set.ofList)

        let conformancesOverlap (left: ConformanceContract) (right: ConformanceContract) =
            if
                left.InterfaceKey <> right.InterfaceKey
                || left.InterfaceArguments.Length <> right.InterfaceArguments.Length
            then
                false
            else
                let variables =
                    Set.union (left.GenericParameters |> Set.ofList) (right.GenericParameters |> Set.ofList)

                let pending = Stack<StableKey * StableKey>()
                let visited = HashSet<StableKey * StableKey>()
                let mutable bindings = Map.empty
                let mutable matched = true

                let resolve root =
                    let seen = HashSet<StableKey>()
                    let mutable current = root
                    let mutable following = true

                    while following && seen.Add current do
                        chargeConformanceMatch ()

                        match Map.tryFind current bindings with
                        | Some next -> current <- next
                        | None -> following <- false

                    current

                pending.Push(left.TargetTypeKey, right.TargetTypeKey)

                for pair in List.zip left.InterfaceArguments right.InterfaceArguments |> List.rev do
                    pending.Push pair

                while matched && pending.Count > 0 do
                    chargeConformanceMatch ()
                    let left, right = pending.Pop()
                    let left, right = resolve left, resolve right

                    if left = right || not (visited.Add((left, right))) then
                        ()
                    elif variables.Contains left then
                        bindings <- Map.add left right bindings
                    elif variables.Contains right then
                        bindings <- Map.add right left bindings
                    else
                        match conformanceMatchChildren left right with
                        | Some pairs ->
                            for pair in List.rev pairs do
                                pending.Push pair
                        | None -> matched <- false

                matched

        let conformanceModule (key: StableKey) =
            let value = StableKey.value key
            let marker = "/conformance/"
            let index = value.IndexOf(marker, StringComparison.Ordinal)
            if index < 0 then value else value.Substring(0, index)

        let specializationProblem =
            let buckets =
                conformances
                |> List.groupBy (fun conformance -> conformance.InterfaceKey, conformance.InterfaceArguments.Length)
                |> Map.ofList

            let mutable work = 0
            let mutable exceeded = false

            let charge action left right =
                work <- work + 1

                if work > 1048576 then
                    exceeded <- true
                    false
                else
                    action left right

            conformances
            |> List.tryPick (fun child ->
                if exceeded then
                    Some "conformance specialization exceeds the bounded work budget"
                else
                    let candidates =
                        Map.tryFind (child.InterfaceKey, child.InterfaceArguments.Length) buckets
                        |> Option.defaultValue []

                    let overlapping =
                        candidates
                        |> List.filter (fun candidate ->
                            candidate.ConformanceKey <> child.ConformanceKey
                            && charge conformancesOverlap candidate child)

                    let subsumes left right = charge conformanceSubsumes left right

                    let identical =
                        overlapping
                        |> List.exists (fun candidate -> subsumes candidate child && subsumes child candidate)

                    let ambiguous =
                        overlapping
                        |> List.exists (fun candidate -> not (subsumes candidate child || subsumes child candidate))

                    let parents =
                        overlapping
                        |> List.filter (fun parent -> subsumes parent child && not (subsumes child parent))
                        |> Specialization.immediateParents subsumes child

                    let expectedParent =
                        match parents with
                        | [ parent ] -> Some parent
                        | _ -> None

                    if exceeded then
                        Some "conformance specialization exceeds the bounded work budget"
                    elif identical || ambiguous || parents.Length > 1 then
                        Some "invalid or ambiguous specialization overlap"
                    elif expectedParent |> Option.map _.ConformanceKey <> child.ParentConformanceKey then
                        Some "invalid specialization parent"
                    elif
                        expectedParent
                        |> Option.exists (fun parent -> not (specializationContractMatches parent child))
                    then
                        Some "specialization contract mismatch"
                    elif
                        expectedParent
                        |> Option.exists (fun parent ->
                            conformanceModule parent.ConformanceKey
                            <> conformanceModule child.ConformanceKey)
                    then
                        Some "foreign specialization parent"
                    else
                        None)

        let cyclicStructuralType =
            let pending = Dictionary<StableKey, int>()
            let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()

            let structural key =
                applicationsByKey.ContainsKey key || fixedArraysByKey.ContainsKey key

            let add key dependencies =
                let dependencies = dependencies |> List.filter structural |> List.distinct
                pending[key] <- dependencies.Length

                for dependency in dependencies do
                    match dependents.TryGetValue dependency with
                    | true, values -> values.Add key
                    | false, _ -> dependents[dependency] <- ResizeArray([ key ])

            for KeyValue(key, (application: TypeApplicationContract)) in applicationsByKey do
                add key (application.TemplateKey :: application.ArgumentKeys)

            for KeyValue(key, array) in fixedArraysByKey do
                add key [ array.ElementTypeKey ]

            let ready =
                Queue<StableKey>(
                    pending
                    |> Seq.choose (fun pair -> if pair.Value = 0 then Some pair.Key else None)
                )

            let mutable completed = 0

            while ready.Count > 0 do
                let key = ready.Dequeue()
                completed <- completed + 1

                match dependents.TryGetValue key with
                | true, values ->
                    for dependent in values do
                        pending[dependent] <- pending[dependent] - 1

                        if pending[dependent] = 0 then
                            ready.Enqueue dependent
                | false, _ -> ()

            completed <> applicationsByKey.Count + fixedArraysByKey.Count

        match
            (if identityProblem then
                 Some "duplicate or colliding semantic identity"
             else
                 None)
            |> Option.orElse declarationProblem
            |> Option.orElse applicationProblem
            |> Option.orElse fixedArrayProblem
            |> Option.orElse specializationProblem
            |> Option.orElse (
                if cyclicStructuralType then
                    Some "cyclic structural type"
                else
                    None
            )
            |> Option.orElse conformanceProblem
        with
        | Some problem -> Error(VerificationFailed $"BKI201 {problem}")
        | None -> Ok()
