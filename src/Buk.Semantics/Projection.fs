namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

[<RequireQualifiedAccess>]
module Projection =
    open ProjectionCodec

    let fixedArrayKey = ProjectionCodec.fixedArrayKey
    let typeApplicationKey = ProjectionCodec.typeApplicationKey
    let typeConstructorKey = ProjectionCodec.typeConstructorKey
    let tryParseFixedArrayLength = ProjectionCodec.tryParseFixedArrayLength
    let codeSymbol = ProjectionCodec.codeSymbol
    let realizedFixedArrayKeys = ProjectionCodec.realizedFixedArrayKeys

    let genericFunctionApplicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let shape = argumentKeys |> List.map StableKey.value |> String.concat ","

        StableKey.create $"{StableKey.value templateKey}/application/{ContentHash.value (ContentHash.ofString shape)}"
        |> Result.defaultWith invalidOp

    let private cFunctionPointerTypeKey convention parameters result =
        let convention = if convention = C then "c" else "winapi"

        let identity =
            convention
            + "|"
            + String.concat "," (parameters |> List.map StableKey.value)
            + "|"
            + StableKey.value result
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type/c-function/{identity}"
        |> Result.defaultWith invalidOp

    let private tupleTypeKey elements =
        elements
        |> List.map StableKey.value
        |> String.concat ","
        |> ContentHash.ofString
        |> ContentHash.value
        |> fun identity -> StableKey.create $"buk.structural/type/tuple/{identity}"
        |> Result.defaultWith invalidOp

    let private validBoundaryPlacePathsIndexed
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

    let internal validBoundaryPlacePaths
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

    let private validLockOrderPathsIndexed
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

    let private validLockOrderPaths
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

    let private executionContract execution =
        match execution with
        | Direct -> DirectContract
        | Selectable -> SelectableContract
        | Suspending -> SuspendingContract

    let private effectContract domains blocking =
        { Domains =
            EffectDomain.all
            |> List.choose (fun (domain, _) -> if Set.contains domain domains then Some domain else None)
          Blocking = blocking }

    let private validEffectContract nonBlocking (effects: EffectContract) =
        let canonical =
            EffectDomain.all
            |> List.choose (fun (domain, _) ->
                if List.contains domain effects.Domains then
                    Some domain
                else
                    None)

        (effects.Domains = canonical)
        && nonBlocking = (effects.Blocking = BlockingPolicy.NonBlocking)

    let private callableTypeIdentity
        unsafeCallerObligation
        scoped
        escaping
        noAlloc
        nonBlocking
        noPanic
        noTrap
        invocation
        parameterModes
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

    let private callableExecutionIdentity =
        function
        | DirectContract -> "Direct"
        | SelectableContract -> "Selectable"
        | SuspendingContract -> "Suspending"

    let private validCallableTypeIdentity declarationKey kind =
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

    let tryPublicAbiTypeKeys
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        =
        let maxNodes = 16384
        let maxEdges = 65536

        let symbolicTypes =
            declarations
            |> List.collect (fun declaration ->
                match declaration.Shape with
                | ConstantDeclaration _ -> []
                | TypeDeclaration shape -> shape.GenericParameters |> List.map snd
                | TypeAliasDeclaration shape -> shape.GenericParameters |> List.map snd
                | FunctionDeclaration shape -> shape.GenericParameters |> List.map snd
                | InterfaceDeclaration shape ->
                    shape.SelfTypeKey
                    :: ((shape.GenericParameters |> List.map snd)
                        @ (shape.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                        @ (shape.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                        @ (shape.Methods
                           |> List.collect (fun method' -> method'.GenericParameters |> List.map snd))))
            |> HashSet<StableKey>

        let nodeCount = int64 typeApplications.Length + int64 fixedArrays.Length

        let edgeCount =
            (typeApplications
             |> List.sumBy (fun application -> int64 application.ArgumentKeys.Length))
            + int64 fixedArrays.Length

        if nodeCount > maxNodes || edgeCount > maxEdges then
            Error(VerificationFailed "BKI504 public ABI type graph exceeds the bounded projection budget")
        else
            let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()

            let depend dependency owner =
                let values =
                    match dependents.TryGetValue dependency with
                    | true, values -> values
                    | _ ->
                        let values = ResizeArray<StableKey>()
                        dependents[dependency] <- values
                        values

                values.Add owner

            for application in typeApplications do
                application.ArgumentKeys
                |> List.iter (fun argument -> depend argument application.TypeKey)

                if not application.HoleIndexes.IsEmpty then
                    symbolicTypes.Add application.TypeKey |> ignore

            for array in fixedArrays do
                depend array.ElementTypeKey array.TypeKey

            let pending = Queue<StableKey>(symbolicTypes)

            while pending.Count > 0 do
                let symbolic = pending.Dequeue()

                match dependents.TryGetValue symbolic with
                | true, values ->
                    values
                    |> Seq.iter (fun owner ->
                        if symbolicTypes.Add owner then
                            pending.Enqueue owner)
                | _ -> ()

            let realizedArrays =
                realizedFixedArrayKeys declarations typeApplications fixedArrays

            [ yield!
                  declarations
                  |> List.choose (fun declaration ->
                      match declaration.Shape with
                      | TypeDeclaration { Kind = OpaqueContract _ } -> None
                      | TypeDeclaration _ -> Some declaration.DeclarationKey
                      | _ -> None)
              yield!
                  typeApplications
                  |> List.choose (fun application ->
                      if symbolicTypes.Contains application.TypeKey then
                          None
                      else
                          Some application.TypeKey)
              yield!
                  fixedArrays
                  |> List.choose (fun array ->
                      if realizedArrays.Contains array.TypeKey then
                          Some array.TypeKey
                      else
                          None) ]
            |> Set.ofList
            |> Ok

    let publicAbiTypeKeys declarations typeApplications fixedArrays =
        tryPublicAbiTypeKeys declarations typeApplications fixedArrays
        |> Result.defaultWith (fun problem -> invalidOp $"{problem}")

    type private ProjectedTypeIndex =
        { Declarations: Map<StableKey, DeclarationContract>
          DeclarationChildren: Map<StableKey, StableKey list>
          EscapingCallableKeys: StableKey list
          Applications: Map<StableKey, TypeApplicationContract>
          Arrays: Map<StableKey, FixedArrayContract>
          Parents: Dictionary<StableKey, ResizeArray<StableKey>>
          Closures: Dictionary<StableKey, HashSet<StableKey>>
          mutable Work: int64
          mutable Exceeded: bool }

    let private projectedTypeIndex
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        =
        let declarations =
            declarations
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList

        let applications =
            typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let arrays =
            fixedArrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let parents = Dictionary<StableKey, ResizeArray<StableKey>>()
        let mutable edges = 0

        let add child parent =
            edges <- edges + 1

            match parents.TryGetValue child with
            | true, values -> values.Add parent
            | false, _ -> parents[child] <- ResizeArray([ parent ])

        let declarationReferences (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration type' ->
                [ match type'.Kind with
                  | OpaqueContract payload -> yield payload
                  | TupleContract elements -> yield! elements
                  | CFunctionPointerContract(_, parameters, result) ->
                      yield result
                      yield! parameters
                  | CallableTypeContract(_, _, _, _, _, _, _, _, _, parameters, result, failure, _, _) ->
                      yield result
                      yield! Option.toList failure
                      yield! parameters
                  | _ -> ()
                  yield! type'.Fields |> List.map _.TypeKey
                  yield! type'.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey) ]
            | TypeAliasDeclaration alias -> [ alias.TargetTypeKey ]
            | _ -> []

        let declarationChildren = declarations |> Map.map (fun _ -> declarationReferences)

        let escapingCallableKeys =
            declarations
            |> Map.toList
            |> List.choose (fun (key, declaration) ->
                match declaration.Shape with
                | TypeDeclaration type' ->
                    match type'.Kind with
                    | CallableTypeContract(_, _, true, _, _, _, _, _, _, _, _, _, _, _)
                    | CFunctionPointerContract _ -> Some key
                    | _ -> None
                | _ -> None)

        declarationChildren
        |> Map.iter (fun parent children -> children |> List.iter (fun child -> add child parent))

        applications
        |> Map.iter (fun parent application -> application.ArgumentKeys |> List.iter (fun child -> add child parent))

        arrays |> Map.iter (fun parent array -> add array.ElementTypeKey parent)

        { Declarations = declarations
          DeclarationChildren = declarationChildren
          EscapingCallableKeys = escapingCallableKeys
          Applications = applications
          Arrays = arrays
          Parents = parents
          Closures = Dictionary()
          Work = int64 edges
          Exceeded = edges > 65536 }

    let private projectedTypeContainsIndexed
        (index: ProjectedTypeIndex)
        (substitutions: Map<StableKey, StableKey>)
        needle
        root
        =
        if substitutions.IsEmpty then
            index.Work <- index.Work + 1L

            if index.Work > 1048576L then
                index.Exceeded <- true

            let closure =
                match index.Closures.TryGetValue needle with
                | true, values -> values
                | false, _ ->
                    let values = HashSet<StableKey>()
                    let pending = Queue<StableKey>()
                    values.Add needle |> ignore
                    pending.Enqueue needle

                    while pending.Count > 0 && not index.Exceeded do
                        let current = pending.Dequeue()
                        index.Work <- index.Work + 1L

                        if values.Count > 16384 || index.Work > 1048576L then
                            index.Exceeded <- true
                        else
                            match index.Parents.TryGetValue current with
                            | true, parents ->
                                for parent in parents do
                                    index.Work <- index.Work + 1L

                                    if index.Work > 1048576L then
                                        index.Exceeded <- true
                                    elif values.Add parent then
                                        pending.Enqueue parent
                            | false, _ -> ()

                    index.Closures[needle] <- values
                    values

            closure.Contains root, index.Exceeded
        else
            let declarations = index.Declarations
            let applications = index.Applications
            let arrays = index.Arrays

            let pending = Stack<StableKey>()
            let visited = HashSet<StableKey>()
            let mutable visits = 0
            let mutable edges = 0
            let mutable found = false
            let mutable exceeded = index.Exceeded
            pending.Push root

            let enqueue key =
                edges <- edges + 1
                index.Work <- index.Work + 1L

                if edges > 65536 || index.Work > 1048576L then
                    exceeded <- true
                else
                    pending.Push key

            let resolve key =
                let substitutionPath = HashSet<StableKey>()
                let mutable current = key
                let mutable resolving = true

                while resolving && not exceeded do
                    if current = needle then
                        found <- true
                        resolving <- false
                    elif not (substitutionPath.Add current) then
                        resolving <- false
                    else
                        match Map.tryFind current substitutions with
                        | Some replacement ->
                            edges <- edges + 1
                            index.Work <- index.Work + 1L
                            exceeded <- edges > 65536 || index.Work > 1048576L
                            current <- replacement
                        | None -> resolving <- false

                current

            while pending.Count > 0 && not found && not exceeded do
                let key = resolve (pending.Pop())

                if key = needle then
                    found <- true
                elif visited.Add key then
                    visits <- visits + 1
                    index.Work <- index.Work + 1L

                    if visits > 16384 || index.Work > 1048576L then
                        exceeded <- true
                    else
                        Map.tryFind key index.DeclarationChildren |> Option.iter (List.iter enqueue)

                        Map.tryFind key applications
                        |> Option.iter (_.ArgumentKeys >> List.iter enqueue)

                        Map.tryFind key arrays |> Option.iter (_.ElementTypeKey >> enqueue)

            index.Exceeded <- index.Exceeded || exceeded
            found, exceeded

    let private tryExactProjectedOwner (owners: Set<StableKey>) (declaration: DeclarationContract) =
        let key = StableKey.value declaration.DeclarationKey
        let suffix = $"/member/{declaration.Name}"

        if key.Length > suffix.Length && key.EndsWith(suffix, StringComparison.Ordinal) then
            StableKey.create (key.Substring(0, key.Length - suffix.Length))
            |> Result.toOption
            |> Option.filter owners.Contains
        else
            None

    let private validProjectedGenerativeContract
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



    let private tryResolvedTypeShapeIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applicationsByKey: Map<StableKey, TypeApplicationContract>)
        root
        =
        let visited = HashSet<StableKey>()
        let mutable current = Some root
        let mutable result = None
        let mutable work = 0

        while current.IsSome && result.IsNone && work < 16384 do
            work <- work + 1
            let typeKey = current.Value
            current <- None

            if visited.Add typeKey then
                match Map.tryFind typeKey byKey, Map.tryFind typeKey applicationsByKey with
                | Some { Shape = TypeDeclaration shape }, _ -> result <- Some shape
                | Some { Shape = TypeAliasDeclaration alias }, _ -> current <- Some alias.TargetTypeKey
                | _, Some application ->
                    match Map.tryFind application.TemplateKey byKey with
                    | Some template ->
                        let genericParameters, shape =
                            match template.Shape with
                            | TypeDeclaration shape -> shape.GenericParameters, Choice1Of2 shape
                            | TypeAliasDeclaration alias -> alias.GenericParameters, Choice2Of2 alias.TargetTypeKey
                            | _ -> [], Choice2Of2 application.TemplateKey

                        if genericParameters.Length = application.ArgumentKeys.Length then
                            let substitution =
                                List.zip (genericParameters |> List.map snd) application.ArgumentKeys
                                |> Map.ofList

                            let replace key =
                                Map.tryFind key substitution |> Option.defaultValue key

                            match shape with
                            | Choice2Of2 target -> current <- Some(replace target)
                            | Choice1Of2 shape ->
                                let kind =
                                    match shape.Kind with
                                    | OpaqueContract representation -> OpaqueContract(replace representation)
                                    | TupleContract elements -> TupleContract(elements |> List.map replace)
                                    | CallableTypeContract(unsafeCallerObligation,
                                                           scoped,
                                                           escaping,
                                                           noAlloc,
                                                           nonBlocking,
                                                           noPanic,
                                                           noTrap,
                                                           invocation,
                                                           modes,
                                                           parameters,
                                                           result,
                                                           failure,
                                                           execution,
                                                           effects) ->
                                        CallableTypeContract(
                                            unsafeCallerObligation,
                                            scoped,
                                            escaping,
                                            noAlloc,
                                            nonBlocking,
                                            noPanic,
                                            noTrap,
                                            invocation,
                                            modes,
                                            parameters |> List.map replace,
                                            replace result,
                                            failure |> Option.map replace,
                                            execution,
                                            effects
                                        )
                                    | other -> other

                                result <-
                                    Some
                                        { shape with
                                            Kind = kind
                                            Fields =
                                                shape.Fields
                                                |> List.map (fun field ->
                                                    { field with
                                                        TypeKey = replace field.TypeKey })
                                            Cases =
                                                shape.Cases
                                                |> List.map (fun case' ->
                                                    { case' with
                                                        Fields =
                                                            case'.Fields
                                                            |> List.map (fun field ->
                                                                { field with
                                                                    TypeKey = replace field.TypeKey }) }) }
                    | None -> ()
                | _ -> ()

        result

    let private resolvedTypeShapeTable
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        =
        let byKey =
            declarations
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList

        let applicationsByKey =
            typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let cache = Dictionary<StableKey, TypeDeclarationContract option>()
        let mutable work = 0

        fun root ->
            match cache.TryGetValue root with
            | true, result -> result
            | _ ->
                let path = ResizeArray<StableKey>()
                let visiting = HashSet<StableKey>()
                let mutable current = Some root
                let mutable cached = None
                let mutable bounded = true

                while current.IsSome && cached.IsNone && bounded do
                    work <- work + 1

                    if work > 1048576 then
                        bounded <- false
                    else
                        let key = current.Value

                        match cache.TryGetValue key with
                        | true, result -> cached <- Some result
                        | _ when not (visiting.Add key) -> bounded <- false
                        | _ ->
                            path.Add key

                            match Map.tryFind key byKey, Map.tryFind key applicationsByKey with
                            | Some { Shape = TypeAliasDeclaration alias }, _ -> current <- Some alias.TargetTypeKey
                            | _, Some application ->
                                current <-
                                    Map.tryFind application.TemplateKey byKey
                                    |> Option.bind (fun template ->
                                        match template.Shape with
                                        | TypeAliasDeclaration alias when
                                            alias.GenericParameters.Length = application.ArgumentKeys.Length
                                            ->
                                            let substitution =
                                                List.zip
                                                    (alias.GenericParameters |> List.map snd)
                                                    application.ArgumentKeys
                                                |> Map.ofList

                                            Some(
                                                Map.tryFind alias.TargetTypeKey substitution
                                                |> Option.defaultValue alias.TargetTypeKey
                                            )
                                        | _ -> None)
                            | _ -> current <- None

                let result =
                    match cached with
                    | Some result -> result
                    | None when bounded -> tryResolvedTypeShapeIndexed byKey applicationsByKey root
                    | None -> None

                for key in path do
                    cache[key] <- result

                result

    let internal tryResolvedTypeShape declarations typeApplications root =
        resolvedTypeShapeTable declarations typeApplications root

    let private projectedDispositionCopy
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        root
        =
        let applicationsByKey =
            typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let fixedArraysByKey =
            fixedArrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let resolvedTypeShape = resolvedTypeShapeTable declarations typeApplications

        let isBuiltin typeKey =
            match BuiltinTypeIdentity.tryParseStableKey (StableKey.value typeKey) with
            | Some(BuiltinTypeIdentity.I32 | BuiltinTypeIdentity.I64 | BuiltinTypeIdentity.U8 | BuiltinTypeIdentity.U16 | BuiltinTypeIdentity.U32 | BuiltinTypeIdentity.USize | BuiltinTypeIdentity.Bool | BuiltinTypeIdentity.Unit | BuiltinTypeIdentity.StringView | BuiltinTypeIdentity.AllocError | BuiltinTypeIdentity.CVoid | BuiltinTypeIdentity.CChar | BuiltinTypeIdentity.CSChar | BuiltinTypeIdentity.CUChar | BuiltinTypeIdentity.CShort | BuiltinTypeIdentity.CUShort | BuiltinTypeIdentity.CInt | BuiltinTypeIdentity.CUInt | BuiltinTypeIdentity.CLong | BuiltinTypeIdentity.CULong | BuiltinTypeIdentity.CLongLong | BuiltinTypeIdentity.CULongLong | BuiltinTypeIdentity.CSize | BuiltinTypeIdentity.CSSize | BuiltinTypeIdentity.CFloat | BuiltinTypeIdentity.CDouble | BuiltinTypeIdentity.CWChar | BuiltinTypeIdentity.CBool) ->
                true
            | _ -> false

        let aggregate (shape: TypeDeclarationContract) =
            let representation =
                match shape.Kind with
                | OpaqueContract typeKey -> [ typeKey ]
                | _ -> []

            DispositionAggregate(
                shape.MoveOnlyRoot,
                shape.MustDropRoot,
                representation
                @ (shape.Fields |> List.map _.TypeKey)
                @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey))
            )

        let shape typeKey =
            match Map.tryFind typeKey applicationsByKey, Map.tryFind typeKey fixedArraysByKey with
            | Some application, _ ->
                match BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) with
                | Some(Box | List | OwnedArray) -> Some DispositionStorageOwner
                | Some SmallList ->
                    application.ArgumentKeys
                    |> List.tryHead
                    |> Option.map (fun payload -> DispositionAggregate(false, false, [ payload ]))
                | _ -> resolvedTypeShape typeKey |> Option.map aggregate
            | _, Some array -> Some(DispositionFixedArray(array.Length, array.ElementTypeKey))
            | _ -> resolvedTypeShape typeKey |> Option.map aggregate

        OwnershipObligations.isDispositionCopy isBuiltin shape root

    let private validDispositionCategory isType isInfallibleFunction isTakeCallable allowUnknown parameterType =
        function
        | ReturnedContract -> true
        | TransferredContract key -> isType key || allowUnknown
        | DischargedContract key
        | CommittedContract key -> isInfallibleFunction key || allowUnknown
        | InvokedContract key
        | EnvironmentDischargedContract key -> key = parameterType && (isTakeCallable key || allowUnknown)

    let private conformanceMatchChildren (applicationsByKey: Map<StableKey, TypeApplicationContract>) expected found =
        match Map.tryFind expected applicationsByKey, Map.tryFind found applicationsByKey with
        | Some left, Some right when
            left.TemplateKey = right.TemplateKey
            && left.HoleIndexes = right.HoleIndexes
            && left.ArgumentKeys.Length = right.ArgumentKeys.Length
            ->
            Some(List.zip left.ArgumentKeys right.ArgumentKeys)
        | _ -> None

    let private verifySemanticIndex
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
            | Some BuiltinTypeIdentity.Bool, BooleanConstantContract _
            | Some BuiltinTypeIdentity.Unit, UnitConstantContract -> true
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
                        | Some { Shape = TypeDeclaration owner } -> not owner.GenericParameters.IsEmpty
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

    let genericDefinitionMatchesDeclaration
        capsuleHash
        capsuleDefinitionKey
        (definition: GenericDefinition)
        (declaration: DeclarationContract)
        =
        match declaration with
        | { Shape = FunctionDeclaration contract
            GenericCapsule = contractCapsule
            CodeSymbol = None
            Relations = relations } ->
            (definition.DefinitionKey <> capsuleDefinitionKey
             || contractCapsule = Some capsuleHash)
            && (contract.GenericParameters |> List.map snd) = definition.GenericParameters
            && contract.GenerativeParameter = definition.GenerativeParameter
            && contract.Constraints = definition.Constraints
            && contract.Parameters = definition.Parameters
            && contract.ResultType = definition.ResultType
            && contract.FailureType = definition.FailureType
            && contract.IsCleanup = definition.IsCleanup
            && contract.UnsafeCallerObligation = definition.UnsafeCallerObligation
            && contract.CompilerPrimitive = definition.CompilerPrimitive
            && contract.ConcurrencyPrimitive = definition.ConcurrencyPrimitive
            && contract.RuntimeLinkRole = definition.RuntimeLinkRole
            && contract.HasReceiver = (definition.Parameters
                                       |> List.tryHead
                                       |> Option.exists (fun parameter -> parameter.Name = "self"))
            && contract.Pure = definition.Pure
            && contract.NoAlloc = definition.NoAlloc
            && contract.NonBlocking = definition.NonBlocking
            && contract.Effects = definition.Effects
            && contract.MayPanic = definition.MayPanic
            && contract.MayTrap = definition.MayTrap
            && contract.ActualExecution = definition.ActualExecution
            && contract.Execution = definition.Execution
            && contract.EntersRuntimeHost = definition.EntersRuntimeHost
            && contract.TakeFailureDispositions = definition.TakeFailureDispositions
            && relations = definition.Relations
            && contract.Accesses = definition.Accesses
            && contract.LockOrder = definition.LockOrder
        | _ -> false

    let private verifyConformanceSemanticsIndexed
        relation
        (byKey: Map<StableKey, DeclarationContract>)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (genericDefinitions: Map<StableKey, GenericDefinition>)
        (functionApplications: GenericFunctionApplication list)
        (conformances: ConformanceContract list)
        conformance
        =
        let descriptor hashes =
            hashes
            |> List.map (fun hash ->
                match relation hash with
                | Some value -> Ok value
                | None -> Error(VerificationFailed "BKI202 relation companion is unavailable"))
            |> collect
            |> Result.bind (
                List.collect RelationDescriptor.relations
                >> RelationDescriptor.create
                >> Result.mapError (fun _ -> VerificationFailed "BKI202 invalid relation composition")
            )

        match Map.tryFind conformance.InterfaceKey byKey with
        | Some { Shape = InterfaceDeclaration interface' } ->
            let associated = conformance.AssociatedItems |> Map.ofList
            let members = conformance.MemberBindings |> Map.ofList

            let substitution =
                [ yield interface'.SelfTypeKey, conformance.TargetTypeKey
                  yield! List.zip (interface'.GenericParameters |> List.map snd) conformance.InterfaceArguments
                  for name, typeKey, _ in interface'.AssociatedTypes do
                      match Map.tryFind name associated with
                      | Some(AssociatedTypeContract value) -> yield typeKey, value
                      | _ -> ()
                  for name, typeKey, _, _ in interface'.AssociatedConstructors do
                      match Map.tryFind name associated with
                      | Some(AssociatedConstructorContract(_, value)) -> yield typeKey, value
                      | _ -> () ]
                |> Map.ofList

            let substitutionProblem =
                if substitution.Count > 16384 then
                    Some "BKI202 conformance substitution exceeds the bounded graph budget"
                else
                    let completed = HashSet<StableKey>()
                    let mutable steps = 0
                    let mutable problem = None

                    for root in Map.keys substitution do
                        if problem.IsNone && not (completed.Contains root) then
                            let path = HashSet<StableKey>()
                            let mutable current = root
                            let mutable walking = true

                            while walking && problem.IsNone do
                                steps <- steps + 1

                                if steps > 65536 then
                                    problem <- Some "BKI202 conformance substitution exceeds the bounded graph budget"
                                elif completed.Contains current then
                                    walking <- false
                                elif not (path.Add current) then
                                    problem <- Some "BKI202 cyclic conformance substitution"
                                else
                                    match Map.tryFind current substitution with
                                    | Some replacement -> current <- replacement
                                    | None -> walking <- false

                            path |> Seq.iter (completed.Add >> ignore)

                    problem

            let mutable applications =
                typeApplications
                |> List.map (fun (value: TypeApplicationContract) -> value.TypeKey, value)
                |> Map.ofList

            let fixedArrays =
                fixedArrays
                |> List.map (fun (value: FixedArrayContract) -> value.TypeKey, value)
                |> Map.ofList

            let obligationFree initialSubstitutions root =
                let work = Stack<bool * Map<StableKey, StableKey> * StableKey>()
                let active = HashSet<Map<StableKey, StableKey> * StableKey>()
                let completed = HashSet<Map<StableKey, StableKey> * StableKey>()
                let mutable nodes = 0
                let mutable edges = 0
                let mutable environmentWork = 0L
                let mutable valid = true

                let resolve substitutions key =
                    let seen = HashSet<StableKey>()
                    let mutable current = key
                    let mutable resolving = true

                    while resolving && valid do
                        if not (seen.Add current) then
                            valid <- false
                        else
                            match Map.tryFind current substitutions with
                            | Some replacement ->
                                edges <- edges + 1
                                valid <- edges <= 65536
                                current <- replacement
                            | None -> resolving <- false

                    current

                let enqueue substitutions key =
                    edges <- edges + 1

                    if edges > 65536 then
                        valid <- false
                    else
                        work.Push(false, substitutions, key)

                enqueue initialSubstitutions root

                while work.Count > 0 && valid do
                    let exiting, substitutions, unresolved = work.Pop()
                    environmentWork <- environmentWork + int64 substitutions.Count
                    valid <- environmentWork <= 1048576L
                    let key = resolve substitutions unresolved
                    let state = substitutions, key

                    if not valid then
                        ()
                    elif exiting then
                        active.Remove state |> ignore
                        completed.Add state |> ignore
                    elif completed.Contains state then
                        ()
                    elif active.Contains state then
                        valid <- false
                    else
                        nodes <- nodes + 1
                        valid <- nodes <= 16384

                        if valid then
                            active.Add state |> ignore
                            work.Push(true, substitutions, key)

                            let builtin = BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

                            match builtin, Map.tryFind key applications, Map.tryFind key fixedArrays with
                            | Some(Box | List | OwnedArray | Shared | Weak), _, _ -> valid <- false
                            | Some _, _, _ -> ()
                            | None, _, Some array ->
                                if array.Length > 0UL then
                                    enqueue substitutions array.ElementTypeKey
                            | None, Some application, None ->
                                match
                                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey)
                                with
                                | Some(Box | List | OwnedArray | Shared | Weak) -> valid <- false
                                | Some View
                                | Some MutView
                                | Some Span
                                | Some MutableSpan
                                | Some Atomic
                                | Some Ptr
                                | Some MutPtr
                                | Some NullablePtr
                                | Some NullableMutPtr
                                | Some Out
                                | Some OutPtr
                                | Some Uninit -> ()
                                | Some SmallList ->
                                    match application.ArgumentKeys with
                                    | payload :: _ -> enqueue substitutions payload
                                    | [] -> valid <- false
                                | _ ->
                                    match Map.tryFind application.TemplateKey byKey with
                                    | Some { Shape = TypeDeclaration type' } when
                                        type'.GenericParameters.Length = application.ArgumentKeys.Length
                                        ->
                                        let arguments = application.ArgumentKeys |> List.map (resolve substitutions)

                                        let substitutions =
                                            List.zip (type'.GenericParameters |> List.map snd) arguments
                                            |> List.fold
                                                (fun state (parameter, argument) -> Map.add parameter argument state)
                                                substitutions

                                        enqueue substitutions application.TemplateKey
                                    | _ -> valid <- false
                            | None, None, None ->
                                match Map.tryFind key byKey with
                                | Some { Shape = TypeDeclaration type' } ->
                                    if type'.MustDropRoot then
                                        valid <- false
                                    else
                                        match type'.Kind with
                                        | CallableTypeContract _ -> valid <- false
                                        | OpaqueContract representation -> enqueue substitutions representation
                                        | TupleContract elements -> elements |> List.iter (enqueue substitutions)
                                        | _ -> ()

                                        type'.Fields @ (type'.Cases |> List.collect _.Fields)
                                        |> List.iter (fun field -> enqueue substitutions field.TypeKey)
                                | _ -> valid <- false

                valid

            let defaultNoopBindingValid =
                if not interface'.DefaultNoop then
                    true
                else
                    match interface'.GenericParameters, interface'.Methods, conformance.InterfaceArguments with
                    | [ _ ], [ method' ], [ payload ] when
                        Map.tryFind method'.MemberKey members = Some method'.MemberKey
                        ->
                        obligationFree Map.empty payload
                    | _ -> true

            let substitutionEvaluator substitutions =
                let resolved = Dictionary<StableKey, StableKey>()
                let mutable nodes = 0
                let mutable edges = 0

                let associatedTypeSlots =
                    byKey
                    |> Map.values
                    |> Seq.collect (fun declaration ->
                        match declaration.Shape with
                        | InterfaceDeclaration interface' ->
                            interface'.AssociatedTypes |> List.map (fun (_, slot, _) -> slot)
                        | _ -> [])
                    |> Set.ofSeq

                fun root ->
                    let active = HashSet<StableKey>()
                    let pending = Stack<bool * StableKey>()
                    let mutable problem: BkiError option = None
                    pending.Push(false, root)

                    let value key =
                        match resolved.TryGetValue key with
                        | true, replacement -> replacement
                        | false, _ -> key

                    let children key =
                        match Map.tryFind key substitutions with
                        | Some replacement -> [ replacement ]
                        | None ->
                            match Map.tryFind key applications, Map.tryFind key fixedArrays with
                            | Some application, _ when associatedTypeSlots.Contains application.TemplateKey ->
                                application.ArgumentKeys
                            | Some application, _ -> application.TemplateKey :: application.ArgumentKeys
                            | None, Some array -> [ array.ElementTypeKey ]
                            | None, None ->
                                match Map.tryFind key byKey with
                                | Some { Shape = TypeDeclaration type' } ->
                                    match type'.Kind with
                                    | CallableTypeContract(_, _, _, _, _, _, _, _, _, parameters, result, failure, _, _) ->
                                        parameters @ [ result ] @ Option.toList failure
                                    | CFunctionPointerContract(_, parameters, result) -> parameters @ [ result ]
                                    | TupleContract elements -> elements
                                    | _ -> []
                                | _ -> []

                    while pending.Count > 0 && problem.IsNone do
                        let exiting, key = pending.Pop()

                        if resolved.ContainsKey key then
                            ()
                        elif exiting then
                            active.Remove key |> ignore

                            match Map.tryFind key substitutions with
                            | Some replacement -> resolved[key] <- value replacement
                            | None ->
                                match Map.tryFind key applications, Map.tryFind key fixedArrays with
                                | Some application, _ ->
                                    let template =
                                        if associatedTypeSlots.Contains application.TemplateKey then
                                            application.TemplateKey
                                        else
                                            value application.TemplateKey

                                    let arguments = application.ArgumentKeys |> List.map value

                                    if not application.HoleIndexes.IsEmpty then
                                        let supplied = Queue<StableKey>(arguments)
                                        let holes = application.HoleIndexes |> Set.ofList
                                        let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                                        resolved[key] <-
                                            typeConstructorKey
                                                template
                                                [ for index in 0 .. length - 1 do
                                                      if holes.Contains index then
                                                          yield None
                                                      else
                                                          yield Some(supplied.Dequeue()) ]
                                    else
                                        match Map.tryFind template applications with
                                        | Some constructor when not constructor.HoleIndexes.IsEmpty ->
                                            let supplied = Queue<StableKey>(arguments)
                                            let fixedArguments = Queue<StableKey>(constructor.ArgumentKeys)
                                            let holes = constructor.HoleIndexes |> Set.ofList

                                            let length =
                                                constructor.ArgumentKeys.Length + constructor.HoleIndexes.Length

                                            resolved[key] <-
                                                if supplied.Count = constructor.HoleIndexes.Length then
                                                    typeApplicationKey
                                                        constructor.TemplateKey
                                                        [ for index in 0 .. length - 1 do
                                                              if holes.Contains index then
                                                                  yield supplied.Dequeue()
                                                              else
                                                                  yield fixedArguments.Dequeue() ]
                                                else
                                                    key
                                        | _ ->
                                            let normalized = typeApplicationKey template arguments

                                            applications <-
                                                Map.add
                                                    normalized
                                                    { TypeKey = normalized
                                                      TemplateKey = template
                                                      ArgumentKeys = arguments
                                                      HoleIndexes = [] }
                                                    applications

                                            resolved[key] <- normalized
                                | None, Some array ->
                                    resolved[key] <- fixedArrayKey (value array.ElementTypeKey) array.Length
                                | None, None ->
                                    match Map.tryFind key byKey with
                                    | Some { Shape = TypeDeclaration type' } ->
                                        match type'.Kind with
                                        | CallableTypeContract(unsafeCallerObligation,
                                                               scoped,
                                                               escaping,
                                                               noAlloc,
                                                               nonBlocking,
                                                               noPanic,
                                                               noTrap,
                                                               invocation,
                                                               parameterModes,
                                                               parameterTypes,
                                                               resultType,
                                                               failureType,
                                                               execution,
                                                               effects) ->
                                            let parameters = parameterTypes |> List.map value
                                            let result = value resultType
                                            let failure = failureType |> Option.map value
                                            let referenced = parameters @ [ result ] @ Option.toList failure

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
                                                    referenced
                                                    (callableExecutionIdentity execution)
                                                    effects

                                            match StableKey.create $"buk.structural/type/callable/{identity}" with
                                            | Ok replacement -> resolved[key] <- replacement
                                            | Error detail ->
                                                problem <-
                                                    Some(
                                                        VerificationFailed
                                                            $"BKI202 invalid substituted callable identity: {detail}"
                                                    )
                                        | CFunctionPointerContract(convention, parameters, result) ->
                                            resolved[key] <-
                                                cFunctionPointerTypeKey
                                                    convention
                                                    (parameters |> List.map value)
                                                    (value result)
                                        | TupleContract elements ->
                                            resolved[key] <- elements |> List.map value |> tupleTypeKey
                                        | _ -> resolved[key] <- key
                                    | _ -> resolved[key] <- key
                        elif not (active.Add key) then
                            problem <- Some(VerificationFailed "BKI202 cyclic conformance type graph")
                        else
                            nodes <- nodes + 1
                            let nested = children key
                            edges <- edges + nested.Length

                            if nodes > 16384 || edges > 65536 then
                                problem <-
                                    Some(
                                        VerificationFailed
                                            "BKI202 conformance substitution exceeds the bounded graph budget"
                                    )
                            else
                                pending.Push(true, key)
                                nested |> List.rev |> List.iter (fun child -> pending.Push(false, child))

                    match problem with
                    | Some problem -> Error problem
                    | None -> Ok(value root)

            if substitutionProblem.IsSome then
                Error(VerificationFailed substitutionProblem.Value)
            elif not defaultNoopBindingValid then
                Error(VerificationFailed "BKI202 @default_noop cannot discharge an ownership-bearing payload")
            else
                interface'.Methods
                |> List.map (fun method' ->
                    let recipe =
                        Map.tryFind method'.MemberKey members
                        |> Option.bind (fun key ->
                            functionApplications
                            |> List.tryFind (fun application -> application.ApplicationKey = key))

                    let boundContract =
                        Map.tryFind method'.MemberKey members
                        |> Option.bind (fun key ->
                            let key = recipe |> Option.map _.TemplateKey |> Option.defaultValue key

                            match Map.tryFind key byKey with
                            | Some { Shape = FunctionDeclaration bound
                                     Relations = boundRelations } -> Some(bound, boundRelations)
                            | _ ->
                                Map.tryFind key genericDefinitions
                                |> Option.map (fun definition ->
                                    ({ GenericParameters =
                                        definition.GenericParameters |> List.mapi (fun index key -> $"T{index}", key)
                                       GenerativeParameter = definition.GenerativeParameter
                                       Constraints = definition.Constraints
                                       IsCleanup = definition.IsCleanup
                                       HasReceiver =
                                         definition.Parameters
                                         |> List.tryHead
                                         |> Option.exists (fun parameter -> parameter.Name = "self")
                                       Parameters = definition.Parameters
                                       ResultType = definition.ResultType
                                       FailureType = definition.FailureType
                                       Pure = definition.Pure
                                       NoAlloc = definition.NoAlloc
                                       NonBlocking = definition.NonBlocking
                                       Effects = definition.Effects
                                       MayPanic = definition.MayPanic
                                       MayTrap = definition.MayTrap
                                       ActualExecution = definition.ActualExecution
                                       Execution = definition.Execution
                                       EntersRuntimeHost = definition.EntersRuntimeHost
                                       CExported = false
                                       Ffi = None
                                       UnsafeCallerObligation = definition.UnsafeCallerObligation
                                       CompilerPrimitive = definition.CompilerPrimitive
                                       ConcurrencyPrimitive = definition.ConcurrencyPrimitive
                                       RuntimeLinkRole = definition.RuntimeLinkRole
                                       Accesses = definition.Accesses
                                       LockOrder = definition.LockOrder
                                       TakeFailureDispositions = definition.TakeFailureDispositions },
                                     definition.Relations)))
                        |> Option.bind (fun (bound, relations) ->
                            match recipe with
                            | None -> Some(bound, relations)
                            | Some application when bound.GenericParameters.Length = application.ArgumentKeys.Length ->
                                let ownerCount = bound.GenericParameters.Length - method'.GenericParameters.Length

                                if
                                    ownerCount < 0
                                    || (application.ArgumentKeys |> List.skip ownerCount)
                                       <> (method'.GenericParameters |> List.map snd)
                                then
                                    None
                                else
                                    let bindings =
                                        List.zip (bound.GenericParameters |> List.map snd) application.ArgumentKeys
                                        |> Map.ofList

                                    let evaluate = substitutionEvaluator bindings
                                    let mutable valid = true

                                    let substitute key =
                                        match evaluate key with
                                        | Ok value -> value
                                        | Error _ ->
                                            valid <- false
                                            key

                                    let normalized =
                                        { bound with
                                            GenericParameters = method'.GenericParameters
                                            Constraints =
                                                bound.Constraints
                                                |> List.map (fun constraint' ->
                                                    { constraint' with
                                                        SubjectTypeKey = substitute constraint'.SubjectTypeKey
                                                        ArgumentTypeKeys =
                                                            List.map substitute constraint'.ArgumentTypeKeys })
                                            Parameters =
                                                bound.Parameters
                                                |> List.map (fun parameter ->
                                                    { parameter with
                                                        TypeKey = substitute parameter.TypeKey })
                                            ResultType = substitute bound.ResultType
                                            FailureType = bound.FailureType |> Option.map substitute
                                            TakeFailureDispositions =
                                                bound.TakeFailureDispositions
                                                |> List.map (fun (index, values) ->
                                                    index,
                                                    values
                                                    |> List.map (function
                                                        | TransferredContract key ->
                                                            TransferredContract(substitute key)
                                                        | value -> value)) }

                                    if valid then Some(normalized, relations) else None
                            | Some _ -> None)

                    match boundContract with
                    | Some(bound, boundRelations) ->
                        let boundMethodParameters =
                            if recipe.IsSome then
                                Some bound.GenericParameters
                            elif bound.GenericParameters.Length >= conformance.GenericParameters.Length then
                                Some(bound.GenericParameters |> List.skip conformance.GenericParameters.Length)
                            else
                                None

                        let matchingGenericParameters =
                            boundMethodParameters
                            |> Option.exists (fun parameters -> method'.GenericParameters.Length = parameters.Length)

                        let boundMethodParameters = boundMethodParameters |> Option.defaultValue []

                        let methodSubstitution =
                            if matchingGenericParameters then
                                List.zip
                                    (method'.GenericParameters |> List.map snd)
                                    (boundMethodParameters |> List.map snd)
                                |> List.fold
                                    (fun current (source, target) -> Map.add source target current)
                                    substitution
                            else
                                substitution

                        let evaluateSubstitution = substitutionEvaluator methodSubstitution
                        let mutable substitutionFailure = None

                        let substitute key =
                            match evaluateSubstitution key with
                            | Ok replacement -> replacement
                            | Error problem ->
                                substitutionFailure <- Some problem
                                key

                        let expectedParameters =
                            method'.Parameters
                            |> List.map (fun value ->
                                { value with
                                    TypeKey = substitute value.TypeKey })

                        let expectedFailure = method'.FailureType |> Option.map substitute

                        let failureMatches =
                            bound.FailureType = expectedFailure
                            || (bound.FailureType.IsNone
                                && expectedFailure
                                   |> Option.exists (fun key ->
                                       Map.tryFind key byKey
                                       |> Option.exists (fun declaration ->
                                           AuthenticatedTypeIdentity.tryStableKey (StableKey.value key) = Some
                                               NeverType
                                           && match declaration.Shape with
                                              | TypeDeclaration { Kind = UnionContract; Cases = [] } -> true
                                              | _ -> false)))

                        let parametersMatch =
                            bound.Parameters.Length = expectedParameters.Length
                            && (List.zip bound.Parameters expectedParameters
                                |> List.forall (fun (actual, expected) ->
                                    actual.Role = expected.Role
                                    && actual.Mode = expected.Mode
                                    && actual.TypeKey = expected.TypeKey))

                        let signatureMatches =
                            let available =
                                conformance.Constraints
                                @ (interface'.Constraints
                                   |> List.map (fun value ->
                                       { value with
                                           SubjectTypeKey = substitute value.SubjectTypeKey
                                           ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map substitute }))

                            let available =
                                Specialization.expandPrerequisites
                                    (fun (assumption: ConstraintContract) ->
                                        match Map.tryFind assumption.InterfaceKey byKey with
                                        | Some { Shape = InterfaceDeclaration assumed } when
                                            assumed.GenericParameters.Length = assumption.ArgumentTypeKeys.Length
                                            ->
                                            let bindings =
                                                List.zip
                                                    (assumed.GenericParameters |> List.map snd)
                                                    assumption.ArgumentTypeKeys
                                                |> Map.ofList
                                                |> Map.add assumed.SelfTypeKey assumption.SubjectTypeKey

                                            let evaluate = substitutionEvaluator bindings

                                            let normalize key =
                                                match evaluate key with
                                                | Ok replacement -> replacement
                                                | Error problem ->
                                                    substitutionFailure <- Some problem
                                                    key

                                            assumed.Constraints
                                            |> List.map (fun value ->
                                                { value with
                                                    SubjectTypeKey = normalize value.SubjectTypeKey
                                                    ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map normalize })
                                        | _ -> [])
                                    available

                            let mutable matchWork = 0

                            let charge () =
                                matchWork <- matchWork + 1

                                if matchWork > 1048576 then
                                    invalidOp "BND001 projection conformance matching exceeds the admitted work budget"

                            let candidates (required: ConstraintContract) =
                                conformances
                                |> List.choose (fun candidate ->
                                    if
                                        candidate.InterfaceKey <> required.InterfaceKey
                                        || candidate.InterfaceArguments.Length <> required.ArgumentTypeKeys.Length
                                    then
                                        None
                                    else
                                        SemanticTypeGraph.tryMatchPairs
                                            charge
                                            (Set.ofList candidate.GenericParameters)
                                            (conformanceMatchChildren applications)
                                            ((candidate.TargetTypeKey, required.SubjectTypeKey)
                                             :: List.zip candidate.InterfaceArguments required.ArgumentTypeKeys)
                                        |> Option.map (fun bindings ->
                                            let evaluate = substitutionEvaluator bindings

                                            let normalize key =
                                                match evaluate key with
                                                | Ok key -> key
                                                | Error problem ->
                                                    substitutionFailure <- Some problem
                                                    key

                                            candidate.ConformanceKey,
                                            candidate.ParentConformanceKey,
                                            candidate.Constraints
                                            |> List.map (fun value ->
                                                { value with
                                                    SubjectTypeKey = normalize value.SubjectTypeKey
                                                    ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map normalize })))

                            let expectedDispositions =
                                method'.TakeFailureDispositions
                                |> List.map (fun (index, values) ->
                                    index,
                                    values
                                    |> List.map (function
                                        | TransferredContract key -> TransferredContract(substitute key)
                                        | value -> value))

                            matchingGenericParameters
                            && Specialization.provesPrerequisites
                                (fun requirement -> List.contains requirement available)
                                candidates
                                bound.Constraints
                            && bound.HasReceiver = method'.HasReceiver
                            && parametersMatch
                            && bound.ResultType = substitute method'.ResultType
                            && failureMatches
                            && bound.TakeFailureDispositions = expectedDispositions
                            && (not method'.Pure || bound.Pure)
                            && (not method'.NoAlloc || bound.NoAlloc)
                            && (not method'.NonBlocking || bound.NonBlocking)
                            && (not method'.NoPanic || not bound.MayPanic)
                            && (not method'.NoTrap || not bound.MayTrap)
                            && (method'.Execution = SelectableContract || bound.Execution = method'.Execution)
                            && bound.EntersRuntimeHost = method'.EntersRuntimeHost

                        match substitutionFailure with
                        | Some problem -> Error problem
                        | None ->
                            descriptor method'.Relations
                            |> Result.bind (fun direct ->
                                method'.RelationApplications
                                |> List.map (fun application ->
                                    match Map.tryFind application.Name associated with
                                    | Some(AssociatedRelationContract hash) ->
                                        descriptor [ hash ]
                                        |> Result.bind (fun value ->
                                            RelationDescriptor.apply application.Target application.Source value
                                            |> Result.mapError (fun _ ->
                                                VerificationFailed "BKI202 invalid associated relation application"))
                                    | _ ->
                                        Error(
                                            VerificationFailed
                                                "BKI202 associated relation application is unfulfilled"
                                        ))
                                |> collect
                                |> Result.bind (fun applied ->
                                    RelationDescriptor.create (
                                        RelationDescriptor.relations direct
                                        @ (applied |> List.collect RelationDescriptor.relations)
                                    )
                                    |> Result.mapError (fun _ ->
                                        VerificationFailed "BKI202 invalid expected member relations"))
                                |> Result.bind (fun expected ->
                                    descriptor boundRelations
                                    |> Result.bind (fun actual ->
                                        let relationsMatch = RelationDescriptor.refines expected actual

                                        if signatureMatches && relationsMatch then
                                            Ok()
                                        else
                                            Error(
                                                VerificationFailed
                                                    $"BKI202 conformance member contract mismatch for '{method'.Name}': receiver={bound.HasReceiver = method'.HasReceiver}, parameters={parametersMatch} actual={bound.Parameters
                                                                                                                                                                                                                 |> List.map (fun parameter -> parameter.Role, parameter.Mode, StableKey.value parameter.TypeKey)} expected={expectedParameters
                                                                                                                                                                                                                                                                                                                             |> List.map (fun parameter -> parameter.Role, parameter.Mode, StableKey.value parameter.TypeKey)} generics={bound.GenericParameters |> List.map (snd >> StableKey.value)}/{conformance.GenericParameters |> List.map StableKey.value}, result={bound.ResultType = substitute method'.ResultType}, failure={failureMatches}, execution={method'.Execution = SelectableContract || bound.Execution = method'.Execution}, relations={relationsMatch}, effects={signatureMatches}"
                                            ))))
                    | _ -> Error(VerificationFailed "BKI202 conformance member target is unavailable"))
                |> collect
                |> Result.map ignore
        | _ -> Error(VerificationFailed "BKI202 conformance interface is unavailable")

    let verifyConformanceSemantics
        relation
        (declarations: DeclarationContract list)
        typeApplications
        fixedArrays
        genericDefinitions
        functionApplications
        conformances
        conformance
        =
        verifyConformanceSemanticsIndexed
            relation
            (declarations
             |> List.map (fun value -> value.DeclarationKey, value)
             |> Map.ofList)
            typeApplications
            fixedArrays
            genericDefinitions
            functionApplications
            conformances
            conformance

    let private readExact (stream: Stream) (count: int) =
        let bytes = Array.zeroCreate<byte> count
        let mutable offset = 0

        while offset < count do
            let read = stream.Read(bytes, offset, count - offset)

            if read = 0 then
                raise (EndOfStreamException())

            offset <- offset + read

        bytes

    let private loadSection (parsed: ParsedBundle) (name: string) =
        match Map.tryFind name parsed.Entries with
        | None -> Error(MissingSection name)
        | Some entry ->
            try
                use stream =
                    new FileStream(parsed.ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read)

                stream.Position <- entry.Offset
                let bytes = readExact stream entry.Length

                if ContentHash.ofBytes bytes <> entry.Hash then
                    Error(HashMismatch $"BKI301 section '{name}' hash mismatch")
                else
                    parsed.Loaded.Add name |> ignore
                    Ok bytes
            with :? IOException as problem ->
                Error(Malformed $"BKI125 {problem.Message}")

    let relationSummary descriptor =
        let provisional =
            { Hash = ContentHash.ofString ""
              Descriptor = descriptor }

        { provisional with
            Hash = encodeRelation provisional |> ContentHash.ofBytes }

    let rehashGenericCapsule (capsule: GenericCapsule) =
        let provisional =
            { capsule with
                Hash = ContentHash.ofString "" }

        { provisional with
            Hash = encodeGeneric provisional |> ContentHash.ofBytes }

    let executableGenericCapsule definition body privateClosure relationInputs cohort definitions applications =
        { Hash = ContentHash.ofString ""
          DefinitionKey = definition
          BodyKey = body
          PrivateClosure = privateClosure
          RelationInputs = relationInputs
          Cohort = cohort
          Definitions = definitions
          Applications = applications
          PrivateDeclarations = []
          PrivateTypeApplications = []
          PrivateFixedArrays = []
          PrivateConformances = [] }
        |> rehashGenericCapsule

    let targetOverlayWithAsyncContracts triple pointerBits layouts asyncAbis asyncAbiAnchors =
        let provisional =
            { Hash = ContentHash.ofString ""
              Triple = triple
              PointerBits = pointerBits
              Layouts = layouts
              AsyncAbis = asyncAbis
              AsyncAbiAnchors = asyncAbiAnchors }

        { provisional with
            Hash = encodeTarget provisional |> ContentHash.ofBytes }

    let asyncAbiAnchor package runtimeDigest =
        StableKey.value package + ":" + runtimeDigest
        |> System.Text.Encoding.UTF8.GetBytes
        |> System.Security.Cryptography.SHA256.HashData
        |> Convert.ToHexString
        |> _.ToLowerInvariant()
        |> (+) "__buk_async_abi_"

    let nativeThreadAbiAnchor digest = "__buk_native_thread_abi_" + digest

    let targetOverlayWithAsyncAbis triple pointerBits layouts asyncAbis =
        let digest =
            [ triple
              string pointerBits
              layouts
              |> List.map (fun (key, layout) -> $"{StableKey.value key}:{layout.Size}:{layout.Alignment}")
              |> String.concat "|"
              asyncAbis
              |> List.map (fun (symbol, value) -> $"{symbol}:{value}")
              |> String.concat "|" ]
            |> String.concat "|"
            |> System.Text.Encoding.UTF8.GetBytes
            |> System.Security.Cryptography.SHA256.HashData
            |> Convert.ToHexString
            |> _.ToLowerInvariant()

        targetOverlayWithAsyncContracts triple pointerBits layouts asyncAbis [ "__buk_async_abi_" + digest ]

    let targetOverlay triple pointerBits layouts =
        targetOverlayWithAsyncAbis triple pointerBits layouts []

    let toolingCompanion declarations =
        let provisional =
            { Hash = ContentHash.ofString ""
              Declarations = declarations }

        { provisional with
            Hash = encodeTooling provisional |> ContentHash.ofBytes }

    let nativeCompanion requirements =
        let provisional =
            { Hash = ContentHash.ofString ""
              Requirements = requirements }

        { provisional with
            Hash = encodeNative provisional |> ContentHash.ofBytes }

    let private projectBoundModule
        package
        cohort
        builtins
        externalDeclarations
        externalGenerics
        externalRelations
        externalTypeApplications
        (panicFunctions: Set<FunctionId>)
        (trapFunctions: Set<FunctionId>)
        (hirProgram: HirProgram)
        (boundModule: BoundModule)
        targets
        tooling
        native
        =
        let stable value = key value
        let prefix = StableKey.value package + "/" + boundModule.Name
        let lockOrder = (Concurrency.analyze boundModule).Summaries
        let typeKeys = Dictionary<TypeId, StableKey>()
        let resolvedStructuralDeclarations = Dictionary<StableKey, DeclarationContract>()

        let addType typeId value =
            stable value
            |> Result.map (fun stableKey ->
                typeKeys[typeId] <- stableKey
                stableKey)

        let addStableType typeId stableKey =
            typeKeys[typeId] <- stableKey
            Ok stableKey

        let externalFunctions =
            externalDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | FunctionDeclaration function' -> Some(StableKey.value declaration.DeclarationKey, function')
                | _ -> None)
            |> Map.ofList

        let externalInterfaces =
            externalDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration _ -> Some(declaration.Name, declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let externalTypes =
            externalDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration _ -> Some(declaration.Name, declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let externalTypeContracts =
            externalDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration type' -> Some(declaration.Name, type')
                | _ -> None)
            |> Map.ofList

        let externalDeclarationKeys =
            externalDeclarations |> List.map _.DeclarationKey |> Set.ofList

        let externalGenericDefinitions =
            externalGenerics
            |> List.collect _.Definitions
            |> List.map (fun definition -> StableKey.value definition.DefinitionKey, definition)
            |> Map.ofList

        let externalGenericParameterHashes =
            externalGenerics
            |> List.collect (fun capsule ->
                capsule.Definitions
                |> List.collect (fun definition ->
                    definition.GenericParameters
                    |> List.map (fun parameter -> parameter, capsule.Hash)))
            |> Map.ofList

        let importedFunctions =
            boundModule.ImportedFunctions @ boundModule.ImportedFunctionTemplates
            |> List.distinctBy _.FunctionId

        let importedFunctionKeys =
            importedFunctions
            |> List.map (fun function' -> function'.FunctionId, function'.DeclarationKey)
            |> Map.ofList

        let foreignFunctionTypes =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCFunctionPointer(convention, parameters, result) ->
                    Some(definition.TypeId, (convention, parameters, result))
                | _ -> None)
            |> Map.ofList

        let callableTypes =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let tupleTypes =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let hirTypesById =
            hirProgram.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let builtinTypes =
            BuiltinTypeIdentity.all
            |> List.map (fun (identity, _) -> BuiltinTypes.id builtins identity, BuiltinTypeIdentity.stableKey identity)

        let seedResults =
            [ for typeId, name in builtinTypes do
                  yield addType typeId name

              for definition in boundModule.Types do
                  if
                      not (
                          foreignFunctionTypes.ContainsKey definition.TypeId
                          || callableTypes.ContainsKey definition.TypeId
                          || tupleTypes.ContainsKey definition.TypeId
                      )
                  then
                      match Map.tryFind definition.Name externalTypes with
                      | Some key -> yield addStableType definition.TypeId key
                      | None -> yield addType definition.TypeId $"{prefix}/type/{definition.Name}"

              for template in boundModule.TypeTemplates do
                  match Map.tryFind template.Definition.Name externalTypes with
                  | Some key -> yield addStableType template.Definition.TypeId key
                  | None -> yield addType template.Definition.TypeId $"{prefix}/type/{template.Definition.Name}"

                  match Map.tryFind template.Definition.Name externalTypeContracts with
                  | Some contract when contract.GenericParameters.Length = template.Parameters.Length ->
                      for parameter, (_, key) in List.zip template.Parameters contract.GenericParameters do
                          yield addStableType parameter.TypeId key
                  | _ ->
                      for parameter in template.Parameters do
                          yield
                              addType
                                  parameter.TypeId
                                  $"{prefix}/type/{template.Definition.Name}/parameter/{parameter.Name}"

              for alias in boundModule.TypeAliases |> List.filter (not << _.Imported) do
                  for parameter in alias.Parameters do
                      yield addType parameter.TypeId $"{prefix}/alias/{alias.Name}/parameter/{parameter.Name}"

              for interface' in boundModule.Interfaces do
                  let interfacePrefix =
                      externalInterfaces
                      |> Map.tryFind interface'.Name
                      |> Option.map StableKey.value
                      |> Option.defaultValue $"{prefix}/interface/{interface'.Name}"

                  yield addType interface'.SelfTypeId $"{interfacePrefix}/Self"

                  for parameter in interface'.Parameters do
                      yield addType parameter.TypeId $"{interfacePrefix}/parameter/{parameter.Name}"

                  for name, associatedType, _ in interface'.AssociatedTypes do
                      yield addType associatedType $"{interfacePrefix}/associated/{name}"

                  for name, parameter, _ in interface'.AssociatedConstructors do
                      yield addType parameter.TypeId $"{interfacePrefix}/associated/{name}"

                  for method' in interface'.Methods do
                      for parameter in method'.GenericParameters do
                          yield
                              addType
                                  parameter.TypeId
                                  $"{interfacePrefix}/member/{method'.Name}/parameter/{parameter.Name}"

              for function' in importedFunctions do
                  match Map.tryFind function'.DeclarationKey externalFunctions with
                  | Some contract when contract.Parameters.Length = function'.ParameterTypes.Length ->
                      for typeId, parameter in List.zip function'.ParameterTypes contract.Parameters do
                          yield addStableType typeId parameter.TypeKey

                      yield addStableType function'.ResultType contract.ResultType

                      match function'.FailureType, contract.FailureType with
                      | Some typeId, Some key -> yield addStableType typeId key
                      | _ -> ()
                  | _ -> ()

              for template in hirProgram.FunctionTemplates do
                  match
                      Map.tryFind template.Body.FunctionId importedFunctionKeys
                      |> Option.bind (fun key -> Map.tryFind key externalGenericDefinitions)
                  with
                  | Some definition when definition.GenericParameters.Length = template.Parameters.Length ->
                      for parameter, key in List.zip template.Parameters definition.GenericParameters do
                          yield addStableType parameter.TypeId key
                  | _ -> ()

              for index, domain in
                  boundModule.FunctionApplications
                  |> List.choose _.GenerativeDomain
                  |> List.distinct
                  |> List.indexed do
                  yield addType domain $"{prefix}/generative/{index}" ]

        seedResults
        |> collect
        |> Result.bind (fun _ ->
            let applications =
                boundModule.TypeApplications
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let constructors =
                boundModule.TypeConstructors
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let fixedArrays =
                boundModule.FixedArrays
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let typeChildren typeId =
                match
                    Map.tryFind typeId applications, Map.tryFind typeId fixedArrays, Map.tryFind typeId constructors
                with
                | Some application, _, _ -> application.TemplateTypeId :: application.Arguments
                | _, Some array, _ -> [ array.ElementTypeId ]
                | _, _, Some constructor -> constructor.TemplateTypeId :: (constructor.Arguments |> List.choose id)
                | _ ->
                    match
                        Map.tryFind typeId foreignFunctionTypes,
                        Map.tryFind typeId tupleTypes,
                        Map.tryFind typeId callableTypes
                    with
                    | Some(_, parameters, result), _, _ -> parameters @ [ result ]
                    | _, Some elements, _ -> elements
                    | _, _, Some contract ->
                        contract.ParameterTypes
                        @ [ contract.ResultType ]
                        @ (contract.FailureType |> Option.toList)
                    | _ -> []

            let structuralType typeId =
                applications.ContainsKey typeId
                || fixedArrays.ContainsKey typeId
                || constructors.ContainsKey typeId
                || foreignFunctionTypes.ContainsKey typeId
                || callableTypes.ContainsKey typeId
                || tupleTypes.ContainsKey typeId

            let resolvedStructuralTypes = HashSet<TypeId>()
            let mutable stableTypeWork = 0L

            let resolveType root =
                let active = HashSet<TypeId>()
                let pending = Stack<TypeId * bool>()
                let mutable failure = None
                pending.Push(root, false)

                let value typeId = typeKeys[typeId]

                while pending.Count > 0 && failure.IsNone do
                    stableTypeWork <- stableTypeWork + 1L

                    if stableTypeWork > 1048576L then
                        invalidOp "BND001 projection stable type resolution exceeds the admitted work budget"

                    let typeId, expanded = pending.Pop()

                    if
                        typeKeys.ContainsKey typeId
                        && (not (structuralType typeId) || resolvedStructuralTypes.Contains typeId)
                    then
                        ()
                    elif expanded then
                        active.Remove typeId |> ignore

                        let resolved =
                            match
                                Map.tryFind typeId applications,
                                Map.tryFind typeId fixedArrays,
                                Map.tryFind typeId constructors
                            with
                            | Some application, _, _ ->
                                Ok(
                                    typeApplicationKey
                                        (value application.TemplateTypeId)
                                        (application.Arguments |> List.map value)
                                )
                            | None, Some array, _ -> Ok(fixedArrayKey (value array.ElementTypeId) array.Length)
                            | None, None, Some constructor ->
                                Ok(
                                    typeConstructorKey
                                        (value constructor.TemplateTypeId)
                                        (constructor.Arguments |> List.map (Option.map value))
                                )
                            | None, None, None ->
                                match Map.tryFind typeId foreignFunctionTypes with
                                | Some(convention, parameters, result) ->
                                    Ok(
                                        cFunctionPointerTypeKey
                                            convention
                                            (parameters |> List.map value)
                                            (value result)
                                    )
                                | None ->
                                    match Map.tryFind typeId tupleTypes with
                                    | Some elements -> Ok(tupleTypeKey (elements |> List.map value))
                                    | None ->
                                        match Map.tryFind typeId callableTypes with
                                        | None -> Error(VerificationFailed "BKI211 semantic type has no stable owner")
                                        | Some contract ->
                                            let keys = typeChildren typeId |> List.map value

                                            let identity =
                                                callableTypeIdentity
                                                    contract.UnsafeCallerObligation
                                                    contract.Scoped
                                                    contract.Escaping
                                                    contract.NoAlloc
                                                    contract.NonBlocking
                                                    contract.NoPanic
                                                    contract.NoTrap
                                                    contract.Invocation
                                                    contract.ParameterModes
                                                    keys
                                                    (string contract.Execution)
                                                    (effectContract contract.Effects contract.Blocking)

                                            stable $"buk.structural/type/callable/{identity}"
                                            |> Result.map (fun key ->
                                                let definition = Map.tryFind typeId hirTypesById

                                                resolvedStructuralDeclarations[key] <-
                                                    { DeclarationKey = key
                                                      ModuleKey =
                                                        stable "buk.structural"
                                                        |> Result.defaultWith (fun _ ->
                                                            invalidOp "invalid structural module key")
                                                      Name =
                                                        "Callable_" + ((StableKey.value key).Split('/') |> Array.last)
                                                      ConstructorParameters = []
                                                      Shape =
                                                        TypeDeclaration
                                                            { Kind =
                                                                CallableTypeContract(
                                                                    contract.UnsafeCallerObligation,
                                                                    contract.Scoped,
                                                                    contract.Escaping,
                                                                    contract.NoAlloc,
                                                                    contract.NonBlocking,
                                                                    contract.NoPanic,
                                                                    contract.NoTrap,
                                                                    contract.Invocation,
                                                                    contract.ParameterModes,
                                                                    keys |> List.take contract.ParameterTypes.Length,
                                                                    keys[contract.ParameterTypes.Length],
                                                                    (if contract.FailureType.IsSome then
                                                                         Some keys[keys.Length - 1]
                                                                     else
                                                                         None),
                                                                    executionContract contract.Execution,
                                                                    effectContract contract.Effects contract.Blocking
                                                                )
                                                              GenericParameters = []
                                                              Representation = None
                                                              MoveOnlyRoot =
                                                                definition
                                                                |> Option.map _.MoveOnlyRoot
                                                                |> Option.defaultValue (contract.Invocation = Take)
                                                              MustDropRoot =
                                                                definition
                                                                |> Option.map _.MustDropRoot
                                                                |> Option.defaultValue false
                                                              NoSendRoot =
                                                                definition
                                                                |> Option.map _.NoSendRoot
                                                                |> Option.defaultValue false
                                                              NoSuspendRoot =
                                                                definition
                                                                |> Option.map _.NoSuspendRoot
                                                                |> Option.defaultValue false
                                                              Fields = []
                                                              Cases = [] }
                                                      Relations = []
                                                      GenericCapsule = None
                                                      CodeSymbol = None }

                                                key)

                        match resolved with
                        | Error error -> failure <- Some error
                        | Ok key ->
                            typeKeys[typeId] <- key
                            resolvedStructuralTypes.Add typeId |> ignore
                    elif active.Add typeId then
                        pending.Push(typeId, true)

                        for child in typeChildren typeId |> List.rev do
                            if
                                not (
                                    typeKeys.ContainsKey child
                                    && (not (structuralType child) || resolvedStructuralTypes.Contains child)
                                )
                            then
                                pending.Push(child, false)
                    else
                        failure <- Some(VerificationFailed "BKI210 cyclic stable type shape")

                match failure with
                | Some error -> Error error
                | None -> Ok(value root)

            let functionPath (function': BoundFunction) =
                match function'.OwnerTypeId with
                | None -> Ok $"{prefix}/function/{function'.Name}"
                | Some owner ->
                    resolveType owner
                    |> Result.map (fun owner -> $"{StableKey.value owner}/member/{function'.Name}")

            let semanticTypeIds =
                seq {
                    yield! typeKeys.Keys
                    yield! applications |> Map.keys
                    yield! fixedArrays |> Map.keys
                    yield! constructors |> Map.keys
                    yield! foreignFunctionTypes |> Map.keys
                    yield! tupleTypes |> Map.keys
                    yield! callableTypes |> Map.keys

                    for typeId in
                        Seq.concat
                            [ applications |> Map.keys
                              fixedArrays |> Map.keys
                              constructors |> Map.keys
                              foreignFunctionTypes |> Map.keys
                              tupleTypes |> Map.keys
                              callableTypes |> Map.keys ] do
                        yield! typeChildren typeId
                }
                |> Set.ofSeq

            let privateAliasParameters =
                boundModule.TypeAliases
                |> List.filter (fun alias -> not alias.Imported && not alias.Exported)
                |> List.collect _.Parameters
                |> List.map _.TypeId
                |> Set.ofList

            let privateAliasDependentTypeIds =
                SemanticTypeGraph.typesReaching semanticTypeIds typeChildren privateAliasParameters

            let templateTypeDefinitions = boundModule.TypeTemplates |> List.map _.Definition

            let templateTypeDefinitionIds =
                templateTypeDefinitions |> List.map _.TypeId |> Set.ofList

            let boundTypeDefinitions =
                templateTypeDefinitions
                @ (boundModule.Types
                   |> List.filter (fun definition -> not (templateTypeDefinitionIds.Contains definition.TypeId)))

            let boundTypeIds = boundTypeDefinitions |> List.map _.TypeId |> Set.ofList

            let hirOnlyStructuralTypes =
                hirProgram.Types
                |> List.choose (fun definition ->
                    if boundTypeIds.Contains definition.TypeId then
                        None
                    else
                        let kind =
                            match definition.Kind with
                            | HirCallable contract -> Some(CallableType contract)
                            | HirCFunctionPointer(convention, parameters, result) ->
                                Some(CFunctionPointerType(convention, parameters, result))
                            | HirTuple elements -> Some(TupleType elements)
                            | _ -> None

                        kind
                        |> Option.map (fun kind ->
                            { TypeId = definition.TypeId
                              Name = definition.Name
                              Exported = false
                              Kind = kind
                              Representation = definition.Representation
                              MoveOnlyRoot = definition.MoveOnlyRoot
                              MustDropRoot = definition.MustDropRoot
                              NoSendRoot = definition.NoSendRoot
                              NoSuspendRoot = definition.NoSuspendRoot
                              Fields =
                                definition.Fields
                                |> List.map (fun field ->
                                    { FieldId = field.FieldId
                                      Name = field.Name
                                      Type = field.Type
                                      Origin = TextRange.create 0 0 })
                              Cases = []
                              Origin = TextRange.create 0 0 }))

            let typeDefinitions = boundTypeDefinitions @ hirOnlyStructuralTypes

            let structuralTypeIds =
                hirProgram.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | HirCallable _
                    | HirCFunctionPointer _
                    | HirTuple _ -> Some definition.TypeId
                    | _ -> None)
                |> Set.ofList

            let projectedTypeDefinitionIds =
                typeDefinitions
                |> List.filter (fun definition ->
                    structuralTypeIds.Contains definition.TypeId
                    || not (privateAliasDependentTypeIds.Contains definition.TypeId))
                |> List.map _.TypeId
                |> Set.ofList

            let interfaceKeys =
                boundModule.Interfaces
                |> List.map (fun value ->
                    match Map.tryFind value.Name externalInterfaces with
                    | Some key -> Ok(value.InterfaceId, key)
                    | None ->
                        stable $"{prefix}/interface/{value.Name}"
                        |> Result.map (fun key -> value.InterfaceId, key))
                |> collect
                |> Result.bind (fun values ->
                    stable (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.Allocator)
                    |> Result.map (fun allocator ->
                        values
                        |> Map.ofList
                        |> Map.add BuiltinProtocolIdentity.allocatorInterfaceId allocator))

            let stableOwners =
                interfaceKeys
                |> Result.bind (fun interfaceKeys ->
                    let mutable stableShapeWork = 0L

                    let chargeStableShape amount =
                        stableShapeWork <- stableShapeWork + int64 amount

                        if stableShapeWork > 1048576L then
                            invalidOp "BND001 projection stable type shape exceeds the admitted work budget"

                    let conformanceKey (conformance: SemanticConformance) =
                        match conformance.DeclarationKey, Map.tryFind conformance.InterfaceId interfaceKeys with
                        | Some imported, _ -> stable imported
                        | None, None -> Error(VerificationFailed "BKI212 conformance interface has no stable owner")
                        | None, Some interfaceKey ->
                            if conformance.Parameters.IsEmpty then
                                resolveType conformance.TargetTypeId
                                |> Result.bind (fun target ->
                                    conformance.InterfaceArguments
                                    |> List.map resolveType
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        let head =
                                            StableKey.value target
                                            + ":"
                                            + StableKey.value interfaceKey
                                            + "["
                                            + (arguments |> List.map StableKey.value |> String.concat ",")
                                            + "]"

                                        stable $"{prefix}/conformance/{ContentHash.value (hashText head)}"))
                            else
                                let parameters =
                                    conformance.Parameters
                                    |> List.indexed
                                    |> List.map (fun (index, parameter) -> parameter.TypeId, (index, parameter))
                                    |> Map.ofList

                                let shapes = Dictionary<TypeId, string>()
                                let active = HashSet<TypeId>()

                                let typeShape root =
                                    let pending = Stack<TypeId * bool>()
                                    let mutable failure = None
                                    pending.Push(root, false)

                                    let value typeId = shapes[typeId]

                                    while pending.Count > 0 && failure.IsNone do
                                        let typeId, expanded = pending.Pop()
                                        chargeStableShape 1

                                        if shapes.ContainsKey typeId then
                                            ()
                                        elif expanded then
                                            active.Remove typeId |> ignore

                                            let rendered =
                                                match Map.tryFind typeId parameters with
                                                | Some(index, parameter) ->
                                                    match parameter.Kind with
                                                    | ConcreteTypeKind -> $"${index}:type"
                                                    | ConstructorKind arity -> $"${index}:constructor:{arity}"
                                                    | ConstKind valueType -> $"${index}:const:{value valueType}"
                                                | None ->
                                                    match typeKeys.TryGetValue typeId with
                                                    | true, key -> StableKey.value key
                                                    | false, _ ->
                                                        match
                                                            Map.tryFind typeId applications,
                                                            Map.tryFind typeId fixedArrays,
                                                            Map.tryFind typeId constructors
                                                        with
                                                        | Some application, _, _ ->
                                                            let arguments =
                                                                application.Arguments
                                                                |> List.map value
                                                                |> String.concat ","

                                                            $"application({value application.TemplateTypeId};{arguments})"
                                                        | None, Some array, _ ->
                                                            $"array({value array.ElementTypeId};{array.Length})"
                                                        | None, None, Some constructor ->
                                                            let arguments =
                                                                constructor.Arguments
                                                                |> List.map (
                                                                    Option.map value >> Option.defaultValue "_"
                                                                )
                                                                |> String.concat ","

                                                            $"constructor({value constructor.TemplateTypeId};{arguments})"
                                                        | None, None, None ->
                                                            match Map.tryFind typeId foreignFunctionTypes with
                                                            | Some(convention, parameterTypes, resultType) ->
                                                                let parameters =
                                                                    parameterTypes
                                                                    |> List.map value
                                                                    |> String.concat ","

                                                                $"c-function({convention};{parameters};{value resultType})"
                                                            | None ->
                                                                match Map.tryFind typeId tupleTypes with
                                                                | Some elements ->
                                                                    let elements =
                                                                        elements
                                                                        |> List.map value
                                                                        |> String.concat ","

                                                                    $"tuple({elements})"
                                                                | None ->
                                                                    match Map.tryFind typeId callableTypes with
                                                                    | Some contract ->
                                                                        let referenced =
                                                                            contract.ParameterTypes
                                                                            @ [ contract.ResultType ]
                                                                            @ (contract.FailureType |> Option.toList)
                                                                            |> List.map value

                                                                        let identity =
                                                                            [ string contract.UnsafeCallerObligation
                                                                              string contract.Scoped
                                                                              string contract.Escaping
                                                                              string contract.NoAlloc
                                                                              string contract.NonBlocking
                                                                              string contract.NoPanic
                                                                              string contract.NoTrap
                                                                              string contract.Invocation
                                                                              String.concat
                                                                                  ","
                                                                                  (contract.ParameterModes
                                                                                   |> List.map string)
                                                                              String.concat "," referenced
                                                                              string contract.Execution ]
                                                                            |> String.concat "|"

                                                                        $"callable({identity})"
                                                                    | None -> ""

                                            if String.IsNullOrEmpty rendered then
                                                failure <-
                                                    Some(
                                                        VerificationFailed "BKI211 semantic type has no stable owner"
                                                    )
                                            else
                                                chargeStableShape rendered.Length
                                                shapes[typeId] <- rendered
                                        else
                                            match typeKeys.TryGetValue typeId with
                                            | true, key -> shapes[typeId] <- StableKey.value key
                                            | false, _ when not (active.Add typeId) ->
                                                failure <- Some(VerificationFailed "BKI210 cyclic stable type shape")
                                            | false, _ ->
                                                let children =
                                                    match Map.tryFind typeId parameters with
                                                    | Some(_, { Kind = ConstKind valueType }) -> [ valueType ]
                                                    | Some _ -> []
                                                    | None -> typeChildren typeId

                                                pending.Push(typeId, true)

                                                for child in List.rev children do
                                                    if not (shapes.ContainsKey child) then
                                                        pending.Push(child, false)

                                    match failure with
                                    | Some error -> Error error
                                    | None -> Ok shapes[root]

                                typeShape conformance.TargetTypeId
                                |> Result.bind (fun target ->
                                    conformance.InterfaceArguments
                                    |> List.map typeShape
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        let head =
                                            target
                                            + ":"
                                            + StableKey.value interfaceKey
                                            + "["
                                            + String.concat "," arguments
                                            + "]"

                                        stable $"{prefix}/conformance/{ContentHash.value (hashText head)}"))

                    boundModule.Conformances
                    |> List.map (fun conformance ->
                        conformanceKey conformance
                        |> Result.map (fun key -> conformance.ConformanceId, key))
                    |> collect
                    |> Result.bind (fun values ->
                        let conformanceKeys = values |> Map.ofList

                        [ for conformance in boundModule.Conformances do
                              let owner = conformanceKeys[conformance.ConformanceId]

                              for parameter in conformance.Parameters do
                                  if not (typeKeys.ContainsKey parameter.TypeId) then
                                      yield
                                          addType
                                              parameter.TypeId
                                              $"{StableKey.value owner}/parameter/{parameter.Name}" ]
                        |> collect
                        |> Result.bind (fun _ ->
                            let functionOwnerPath (function': BoundFunction) =
                                match
                                    function'.ConformanceId
                                    |> Option.bind (fun conformanceId -> Map.tryFind conformanceId conformanceKeys)
                                with
                                | Some conformance -> Ok $"{StableKey.value conformance}/member/{function'.Name}"
                                | None -> functionPath function'

                            [ for template in boundModule.FunctionTemplates do
                                  for parameter in template.Parameters do
                                      if not (typeKeys.ContainsKey parameter.TypeId) then
                                          yield
                                              functionOwnerPath template.Function
                                              |> Result.bind (fun owner ->
                                                  addType parameter.TypeId $"{owner}/parameter/{parameter.Name}") ]
                            |> collect
                            |> Result.map (fun _ -> interfaceKeys, conformanceKeys, functionOwnerPath))))

            stableOwners
            |> Result.bind (fun (interfaceKeys, conformanceKeys, functionOwnerPath) ->
                let functionKeyValues = ResizeArray<FunctionId * StableKey>()

                let allFunctions =
                    boundModule.Functions @ (boundModule.FunctionTemplates |> List.map _.Function)
                    |> List.distinctBy _.FunctionId

                let applicationFunctionIds =
                    boundModule.FunctionApplications |> List.map _.FunctionId |> Set.ofList

                let projectedFunctions =
                    allFunctions
                    |> List.filter (fun function' -> not (applicationFunctionIds.Contains function'.FunctionId))

                let addFunctionKey (function': BoundFunction) =
                    functionOwnerPath function'
                    |> Result.bind stable
                    |> Result.map (fun key -> functionKeyValues.Add(function'.FunctionId, key))

                allFunctions
                |> List.map addFunctionKey
                |> collect
                |> Result.bind (fun _ ->
                    importedFunctions
                    |> List.map (fun function' ->
                        let localFfiPrefix = $"ffi/{boundModule.Name}/"

                        (if
                             function'.Ffi.IsSome
                             && function'.DeclarationKey.StartsWith(localFfiPrefix, StringComparison.Ordinal)
                         then
                             stable $"{prefix}/ffi/{function'.Name}"
                         else
                             stable function'.DeclarationKey)
                        |> Result.map (fun key -> functionKeyValues.Add(function'.FunctionId, key)))
                    |> collect)
                |> Result.bind (fun _ ->
                    boundModule.Interfaces
                    |> List.collect (fun interface' ->
                        interface'.Methods
                        |> List.map (fun method' ->
                            stable $"{StableKey.value interfaceKeys[interface'.InterfaceId]}/member/{method'.Name}"
                            |> Result.map (fun key -> functionKeyValues.Add(method'.FunctionId, key))))
                    |> collect)
                |> Result.bind (fun _ ->
                    boundModule.FunctionApplications
                    |> List.collect _.Arguments
                    |> List.distinct
                    |> List.map resolveType
                    |> collect)
                |> Result.bind (fun _ ->
                    let baseFunctionKeys = functionKeyValues |> Seq.toList |> Map.ofList

                    let applicationContractEntries =
                        boundModule.FunctionApplications
                        |> List.map (fun application ->
                            let templateKey =
                                Map.tryFind application.TemplateFunctionId baseFunctionKeys
                                |> Option.defaultWith (fun () ->
                                    invalidOp "projected generic application template has no stable identity")

                            let argumentKeys =
                                application.Arguments |> List.map (fun typeId -> typeKeys[typeId])

                            let applicationKey = genericFunctionApplicationKey templateKey argumentKeys

                            application.FunctionId,
                            { ApplicationKey = applicationKey
                              TemplateKey = templateKey
                              ArgumentKeys = argumentKeys
                              GenerativeDomain =
                                application.GenerativeDomain |> Option.map (fun typeId -> typeKeys[typeId])
                              Concrete = application.Concrete })

                    let canonicalApplicationMap key values =
                        values
                        |> List.groupBy key
                        |> List.map (fun (identity, copies) ->
                            if copies |> List.forall ((=) copies.Head) then
                                Ok(identity, copies.Head)
                            else
                                Error(
                                    VerificationFailed
                                        "BKI217 generic function applications disagree on a shared semantic identity"
                                ))
                        |> collect
                        |> Result.map Map.ofList

                    let applicationsByFunction =
                        applicationContractEntries
                        |> canonicalApplicationMap fst
                        |> Result.map (Map.map (fun _ -> snd))

                    let applicationsByIdentity =
                        applicationContractEntries
                        |> List.map snd
                        |> canonicalApplicationMap _.ApplicationKey

                    applicationsByFunction
                    |> Result.bind (fun applicationContracts ->
                        applicationsByIdentity
                        |> Result.bind (fun localApplicationsByKey ->
                            let functionKeys =
                                boundModule.FunctionApplications
                                |> List.fold
                                    (fun keys application ->
                                        match Map.tryFind application.FunctionId applicationContracts with
                                        | Some contract ->
                                            Map.add application.FunctionId contract.ApplicationKey keys
                                        | None -> keys)
                                    baseFunctionKeys

                            let emittedSymbols =
                                boundModule.Functions
                                |> List.map (fun function' ->
                                    function'.FunctionId,
                                    if function'.CExported then
                                        function'.Name
                                    else
                                        codeSymbol functionKeys[function'.FunctionId])
                                |> Map.ofList

                            Ok conformanceKeys
                            |> Result.bind (fun conformanceKeys ->
                                let relationSummaries = Dictionary<ContentHash, RelationSummary>()

                                let relationHash descriptor =
                                    let summary = relationSummary descriptor
                                    relationSummaries[summary.Hash] <- summary
                                    summary.Hash

                                let constContract (expression: BoundExpression) =
                                    match expression.Kind with
                                    | BoundInt32Constant value -> Ok(Int32ConstantContract value)
                                    | BoundInt64Constant value -> Ok(Int64ConstantContract value)
                                    | BoundUnsignedConstant value -> Ok(UnsignedConstantContract value)
                                    | BoundBooleanConstant value -> Ok(BooleanConstantContract value)
                                    | BoundUnitConstant -> Ok UnitConstantContract
                                    | _ -> Error(VerificationFailed "BKI213 associated const is not stage-stable")

                                let passingMode =
                                    function
                                    | Look -> "look"
                                    | Change -> "change"
                                    | Take -> "take"

                                let functionSignature (parameters: BoundParameter list) (resultType: TypeId) =
                                    parameters
                                    |> List.map (fun parameter ->
                                        resolveType parameter.Type
                                        |> Result.map (fun typeKey ->
                                            (match parameter.Role with
                                             | Ordinary -> ""
                                             | UsingCapability -> "using-"
                                             | StorageDestination -> "storage-")
                                            + passingMode parameter.Mode
                                            + " "
                                            + StableKey.value typeKey
                                            + " "
                                            + parameter.Name))
                                    |> collect
                                    |> Result.bind (fun parameters ->
                                        resolveType resultType
                                        |> Result.map (fun result ->
                                            "(" + String.concat "," parameters + "):" + StableKey.value result))

                                let functionParameters (parameters: BoundParameter list) =
                                    parameters
                                    |> List.map (fun parameter ->
                                        resolveType parameter.Type
                                        |> Result.map (fun typeKey ->
                                            { Name = parameter.Name
                                              Role = parameter.Role
                                              Mode = parameter.Mode
                                              TypeKey = typeKey }))
                                    |> collect

                                let interfaceMethodShape (method': SemanticInterfaceMethod) =
                                    if
                                        method'.ParameterNames.Length <> method'.ParameterTypes.Length
                                        || method'.ParameterNames.Length <> method'.ParameterModes.Length
                                        || method'.ParameterNames.Length <> method'.ParameterRoles.Length
                                    then
                                        Error(VerificationFailed "BKI215 malformed interface method parameters")
                                    else
                                        [ 0 .. method'.ParameterNames.Length - 1 ]
                                        |> List.map (fun index ->
                                            resolveType method'.ParameterTypes[index]
                                            |> Result.map (fun typeKey ->
                                                (match method'.ParameterRoles[index] with
                                                 | Ordinary -> ""
                                                 | UsingCapability -> "using-"
                                                 | StorageDestination -> "storage-")
                                                + passingMode method'.ParameterModes[index]
                                                + " "
                                                + StableKey.value typeKey
                                                + " "
                                                + method'.ParameterNames[index]))
                                        |> collect
                                        |> Result.bind (fun parameters ->
                                            resolveType method'.ResultType
                                            |> Result.bind (fun result ->
                                                (match method'.FailureType with
                                                 | Some failure -> resolveType failure
                                                 | None ->
                                                     BuiltinProtocolIdentity.Never
                                                     |> BuiltinProtocolIdentity.stableKey
                                                     |> stable)
                                                |> Result.map (fun failure ->
                                                    let applications =
                                                        method'.RelationApplications
                                                        |> List.map (fun application ->
                                                            application.Name
                                                            + "("
                                                            + relationPlace application.Target
                                                            + ","
                                                            + relationPlace application.Source
                                                            + ")")
                                                        |> String.concat ","

                                                    method'.Name
                                                    + "("
                                                    + String.concat "," parameters
                                                    + "):"
                                                    + StableKey.value result
                                                    + "!"
                                                    + StableKey.value failure
                                                    + (if String.IsNullOrEmpty applications then
                                                           ""
                                                       else
                                                           "[" + applications + "]"))))

                                let typeDeclaration (definition: SemanticTypeDefinition) =
                                    resolveType definition.TypeId
                                    |> Result.bind (fun declarationKey ->
                                        let fieldShapes =
                                            match definition.Kind with
                                            | OpaqueType _ -> []
                                            | _ ->
                                                definition.Fields
                                                |> List.map (fun field ->
                                                    resolveType field.Type
                                                    |> Result.map (fun fieldType ->
                                                        { Name = field.Name
                                                          TypeKey = fieldType }))

                                        let caseShapes =
                                            definition.Cases
                                            |> List.map (fun case ->
                                                case.Fields
                                                |> List.map (fun field ->
                                                    resolveType field.Type
                                                    |> Result.map (fun fieldType ->
                                                        { Name = field.Name
                                                          TypeKey = fieldType }))
                                                |> collect
                                                |> Result.map (fun fields ->
                                                    { Name = case.Name; Fields = fields }))

                                        fieldShapes
                                        |> collect
                                        |> Result.bind (fun fields ->
                                            caseShapes
                                            |> collect
                                            |> Result.bind (fun cases ->
                                                (match definition.Kind with
                                                 | OpaqueType payload ->
                                                     resolveType payload |> Result.map OpaqueContract
                                                 | StructType -> Ok StructContract
                                                 | ViewStructType -> Ok ViewStructContract
                                                 | EnumType -> Ok EnumContract
                                                 | FlagsEnumType -> Ok FlagsEnumContract
                                                 | UnionType -> Ok UnionContract
                                                 | TupleType elements ->
                                                     elements
                                                     |> List.map resolveType
                                                     |> collect
                                                     |> Result.map TupleContract
                                                 | CFunctionPointerType(convention, parameters, result) ->
                                                     parameters
                                                     |> List.map resolveType
                                                     |> collect
                                                     |> Result.bind (fun parameters ->
                                                         resolveType result
                                                         |> Result.map (fun result ->
                                                             CFunctionPointerContract(
                                                                 convention,
                                                                 parameters,
                                                                 result
                                                             )))
                                                 | CallableType contract ->
                                                     contract.ParameterTypes
                                                     |> List.map resolveType
                                                     |> collect
                                                     |> Result.bind (fun parameters ->
                                                         resolveType contract.ResultType
                                                         |> Result.bind (fun result ->
                                                             (match contract.FailureType with
                                                              | Some failure ->
                                                                  resolveType failure |> Result.map Some
                                                              | None -> Ok None)
                                                             |> Result.map (fun failure ->
                                                                 CallableTypeContract(
                                                                     contract.UnsafeCallerObligation,
                                                                     contract.Scoped,
                                                                     contract.Escaping,
                                                                     contract.NoAlloc,
                                                                     contract.NonBlocking,
                                                                     contract.NoPanic,
                                                                     contract.NoTrap,
                                                                     contract.Invocation,
                                                                     contract.ParameterModes,
                                                                     parameters,
                                                                     result,
                                                                     failure,
                                                                     executionContract contract.Execution,
                                                                     effectContract
                                                                         contract.Effects
                                                                         contract.Blocking
                                                                 ))))
                                                 | _ ->
                                                     Error(
                                                         VerificationFailed
                                                             "BKI211 unsupported projected type kind"
                                                     ))
                                                |> Result.map (fun kind ->
                                                    let genericParameters =
                                                        match
                                                            boundModule.TypeTemplates
                                                            |> List.tryFind (fun template ->
                                                                template.Definition.TypeId = definition.TypeId)
                                                        with
                                                        | Some template ->
                                                            template.Parameters
                                                            |> List.map (fun parameter ->
                                                                parameter.Name, typeKeys[parameter.TypeId])
                                                        | None -> []

                                                    let inheritedDeclaration =
                                                        externalDeclarations
                                                        |> List.tryFind (fun declaration ->
                                                            declaration.DeclarationKey = declarationKey)

                                                    let inheritedCapsule =
                                                        inheritedDeclaration |> Option.bind _.GenericCapsule

                                                    let genericCapsule =
                                                        inheritedCapsule
                                                        |> Option.orElseWith (fun () ->
                                                            match kind with
                                                            | CallableTypeContract(_,
                                                                                   _,
                                                                                   _,
                                                                                   _,
                                                                                   _,
                                                                                   _,
                                                                                   _,
                                                                                   _,
                                                                                   _,
                                                                                   parameters,
                                                                                   result,
                                                                                   failure,
                                                                                   _,
                                                                                   _) ->
                                                                result :: (failure |> Option.toList)
                                                                @ parameters
                                                                |> List.choose (fun key ->
                                                                    Map.tryFind
                                                                        key
                                                                        externalGenericParameterHashes)
                                                                |> List.distinct
                                                                |> function
                                                                    | [ hash ] -> Some hash
                                                                    | _ -> None
                                                            | _ -> None)

                                                    { DeclarationKey = declarationKey
                                                      ModuleKey =
                                                        inheritedDeclaration
                                                        |> Option.map _.ModuleKey
                                                        |> Option.defaultWith (fun () ->
                                                            stable (
                                                                match definition.Kind with
                                                                | CFunctionPointerType _
                                                                | CallableType _ -> "buk.structural"
                                                                | _ -> prefix
                                                            )
                                                            |> Result.defaultWith (fun _ ->
                                                                invalidOp "invalid module key"))
                                                      Name =
                                                        match definition.Kind with
                                                        | CFunctionPointerType _ ->
                                                            "CFunctionPointer_"
                                                            + ((StableKey.value declarationKey).Split('/')
                                                               |> Array.last)
                                                        | CallableType _ ->
                                                            "Callable_"
                                                            + ((StableKey.value declarationKey).Split('/')
                                                               |> Array.last)
                                                        | _ -> definition.Name
                                                      ConstructorParameters =
                                                        boundModule.TypeTemplates
                                                        |> List.tryFind (fun template ->
                                                            template.Definition.TypeId = definition.TypeId)
                                                        |> Option.map (fun template ->
                                                            template.Parameters
                                                            |> List.choose (fun parameter ->
                                                                match parameter.Kind with
                                                                | ConstructorKind arity ->
                                                                    Some(typeKeys[parameter.TypeId], arity)
                                                                | _ -> None))
                                                        |> Option.defaultValue []
                                                      Shape =
                                                        TypeDeclaration
                                                            { Kind = kind
                                                              GenericParameters = genericParameters
                                                              Representation = definition.Representation
                                                              MoveOnlyRoot = definition.MoveOnlyRoot
                                                              MustDropRoot = definition.MustDropRoot
                                                              NoSendRoot = definition.NoSendRoot
                                                              NoSuspendRoot = definition.NoSuspendRoot
                                                              Fields = fields
                                                              Cases = cases }
                                                      Relations = []
                                                      GenericCapsule = genericCapsule
                                                      CodeSymbol = None }))))

                                let mutable genericCapsules = Map.empty<FunctionId, GenericCapsule>

                                let rec expressionFacts
                                    (functions: HashSet<FunctionId>)
                                    (types: HashSet<TypeId>)
                                    (expression: BoundExpression)
                                    =
                                    types.Add expression.Type |> ignore

                                    let nested = expressionFacts functions types

                                    match expression.Kind with
                                    | BoundFunctionAddress functionId -> functions.Add functionId |> ignore
                                    | BoundClosedThunk(functionId, captures, resultType, failureType) ->
                                        functions.Add functionId |> ignore
                                        types.Add resultType |> ignore
                                        failureType |> Option.iter (fun typeId -> types.Add typeId |> ignore)
                                        captures |> List.iter (fun (_, value) -> nested value)
                                    | BoundUnary((BoundRetainedCallbackFinish target | BoundProcessArgumentCount target | BoundProcessArgument target),
                                                 value) ->
                                        functions.Add target |> ignore
                                        nested value
                                    | BoundTransfer(_, _, value)
                                    | BoundPass(_, _, _, _, value)
                                    | BoundOpaquePack(_, value)
                                    | BoundErasedPack(_, _, value)
                                    | BoundUnary(_, value)
                                    | BoundField(value, _)
                                    | BoundFail(_, value, _, _)
                                    | BoundAttempt(value, _, _, _, _) -> nested value
                                    | BoundAwait(_, value) -> nested value
                                    | BoundAtomicOperation(_, _, values) -> values |> List.iter nested
                                    | BoundStructuredCallbackScope(functionId, values) ->
                                        functions.Add functionId |> ignore
                                        values |> List.iter nested
                                    | BoundCall(functionId, _, _, arguments) ->
                                        functions.Add functionId |> ignore
                                        arguments |> List.iter nested
                                    | BoundCallableCall(callable, _, _, arguments) ->
                                        nested callable
                                        arguments |> List.iter nested
                                    | BoundBoxCreate(typeId, _, arguments) ->
                                        types.Add typeId |> ignore
                                        arguments |> List.iter nested
                                    | BoundListReserve(receiver, additional, _) ->
                                        nested receiver
                                        nested additional
                                    | BoundListAdd(_, receiver, value, rejectedType, _, _, _) ->
                                        types.Add rejectedType |> ignore
                                        nested receiver
                                        nested value
                                    | BoundSmallListSet(receiver, index, value, rejectedType, _, _, _) ->
                                        types.Add rejectedType |> ignore
                                        nested receiver
                                        nested index
                                        nested value
                                    | BoundInterfaceCall(_, _, functionId, _, _, arguments, interfaceArguments) ->
                                        interfaceArguments |> List.iter (fun typeId -> types.Add typeId |> ignore)
                                        functions.Add functionId |> ignore
                                        arguments |> List.iter nested
                                    | BoundBinary(left,
                                                  (BoundRetainedCallbackStart target | BoundScopeSpawn target | BoundStructuredChildStart target),
                                                  right) ->
                                        functions.Add target |> ignore
                                        nested left
                                        nested right
                                    | BoundBinary(left, _, right)
                                    | BoundCatch(left, _, right, _) ->
                                        nested left
                                        nested right
                                    | BoundProduct(typeId, fields) ->
                                        types.Add typeId |> ignore
                                        fields |> List.iter (snd >> nested)
                                    | BoundFixedArray values -> values |> List.iter nested
                                    | BoundFixedArrayRepeat(value, _) -> nested value
                                    | BoundSumCase(typeId, _, values) ->
                                        types.Add typeId |> ignore
                                        values |> List.iter nested
                                    | BoundMatch(subject, _, arms, _) ->
                                        nested subject

                                        arms
                                        |> List.iter (fun arm ->
                                            arm.Condition |> Option.iter nested
                                            nested arm.Value)
                                    | BoundIs(subject, _, _, _) -> nested subject
                                    | BoundTryResult(value, _, _, _, _, _, typeId, _) ->
                                        types.Add typeId |> ignore
                                        nested value
                                    | BoundInt32Constant _
                                    | BoundInt64Constant _
                                    | BoundUnsignedConstant _
                                    | BoundStringConstant _
                                    | BoundBooleanConstant _
                                    | BoundUnitConstant
                                    | BoundLocal _
                                    | BoundPanic
                                    | BoundTrap -> ()

                                let rec statementFacts
                                    (functions: HashSet<FunctionId>)
                                    (types: HashSet<TypeId>)
                                    (statement: BoundStatement)
                                    =
                                    match statement with
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionFacts functions types value
                                    | BoundUse(_, _, target, value, _) ->
                                        target
                                        |> CleanupTarget.functionId
                                        |> Option.iter (functions.Add >> ignore)

                                        target |> CleanupTarget.typeId |> Option.iter (types.Add >> ignore)
                                        expressionFacts functions types value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionFacts functions types target
                                        expressionFacts functions types value
                                    | BoundIf(condition, thenBody, elseBody, _) ->
                                        expressionFacts functions types condition
                                        thenBody |> List.iter (statementFacts functions types)
                                        elseBody |> List.iter (statementFacts functions types)
                                    | BoundWhile(condition, body, _) ->
                                        expressionFacts functions types condition
                                        body |> List.iter (statementFacts functions types)
                                    | BoundLoop(body, _)
                                    | BoundAwaitFor(body, _)
                                    | BoundBlock(body, _) -> body |> List.iter (statementFacts functions types)
                                    | BoundDefer(_, functionId, _, _) -> functions.Add functionId |> ignore
                                    | BoundBreak _
                                    | BoundContinue _ -> ()

                                let templatesById =
                                    boundModule.FunctionTemplates
                                    |> List.map (fun template -> template.Function.FunctionId, template)
                                    |> Map.ofList

                                let applicationTemplates =
                                    boundModule.FunctionApplications
                                    |> List.map (fun application ->
                                        application.FunctionId, application.TemplateFunctionId)
                                    |> Map.ofList

                                let templateFunctionId functionId =
                                    Map.tryFind functionId applicationTemplates |> Option.defaultValue functionId

                                let genericConstraints (template: SemanticFunctionTemplate) =
                                    template.Constraints
                                    |> List.map (fun constraint' ->
                                        resolveType constraint'.Subject
                                        |> Result.bind (fun subject ->
                                            match Map.tryFind constraint'.InterfaceId interfaceKeys with
                                            | None ->
                                                Error(
                                                    VerificationFailed
                                                        "BKI212 generic constraint has no stable owner"
                                                )
                                            | Some interface' ->
                                                constraint'.Arguments
                                                |> List.map resolveType
                                                |> collect
                                                |> Result.map (fun arguments ->
                                                    { SubjectTypeKey = subject
                                                      InterfaceKey = interface'
                                                      ArgumentTypeKeys = arguments })))
                                    |> collect

                                let hirTemplates =
                                    hirProgram.FunctionTemplates
                                    |> List.map (fun template -> template.Body.FunctionId, template)
                                    |> Map.ofList

                                let fieldKeys = Dictionary<FieldId, StableKey>()
                                let caseKeys = Dictionary<CaseId, StableKey>()

                                let fieldSegment index name =
                                    match name with
                                    | "" -> $"item{index}"
                                    | "<representation>" -> "representation"
                                    | name -> name

                                for definition in
                                    hirProgram.Types @ (hirProgram.TypeTemplates |> List.map _.Definition) do
                                    if
                                        not (
                                            foreignFunctionTypes.ContainsKey definition.TypeId
                                            || callableTypes.ContainsKey definition.TypeId
                                        )
                                    then
                                        let owner =
                                            resolveType definition.TypeId
                                            |> Result.defaultWith (fun _ ->
                                                invalidOp "projected type has no stable identity")

                                        match definition.Kind with
                                        | HirOpaque _ ->
                                            for field in definition.Fields do
                                                fieldKeys[field.FieldId] <-
                                                    stable $"{StableKey.value owner}/field/Value"
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid projected field key")
                                        | _ ->
                                            for index, field in definition.Fields |> List.indexed do
                                                fieldKeys[field.FieldId] <-
                                                    stable
                                                        $"{StableKey.value owner}/field/{fieldSegment index field.Name}"
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid projected field key")

                                        for case in definition.Cases do
                                            let caseKey =
                                                stable $"{StableKey.value owner}/case/{case.Name}"
                                                |> Result.defaultWith (fun _ ->
                                                    invalidOp "invalid projected case key")

                                            caseKeys[case.CaseId] <- caseKey

                                            for index, field in case.Fields |> List.indexed do
                                                fieldKeys[field.FieldId] <-
                                                    stable
                                                        $"{StableKey.value caseKey}/field/{fieldSegment index field.Name}"
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid projected field key")

                                let typeTemplates =
                                    boundModule.TypeTemplates
                                    |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                                    |> Map.ofList

                                for application in boundModule.TypeApplications do
                                    match Map.tryFind application.TemplateTypeId typeTemplates with
                                    | None -> ()
                                    | Some template ->
                                        match resolveType application.TypeId with
                                        | Error _ -> ()
                                        | Ok owner ->
                                            let appliedCases = application.CaseIds |> Map.ofList
                                            let appliedFields = application.FieldIds |> Map.ofList

                                            let complete =
                                                template.Fields @ (template.Cases |> List.collect _.Fields)
                                                |> List.forall (fun field ->
                                                    appliedFields.ContainsKey field.FieldId)
                                                && (template.Cases
                                                    |> List.forall (fun case' ->
                                                        appliedCases.ContainsKey case'.CaseId))

                                            if complete then
                                                for index, field in template.Fields |> List.indexed do
                                                    fieldKeys[appliedFields[field.FieldId]] <-
                                                        stable
                                                            $"{StableKey.value owner}/field/{fieldSegment index field.Name}"
                                                        |> Result.defaultWith (fun _ ->
                                                            invalidOp "invalid projected field key")

                                                for case' in template.Cases do
                                                    let caseKey =
                                                        stable $"{StableKey.value owner}/case/{case'.Name}"
                                                        |> Result.defaultWith (fun _ ->
                                                            invalidOp "invalid projected case key")

                                                    caseKeys[appliedCases[case'.CaseId]] <- caseKey

                                                    for index, field in case'.Fields |> List.indexed do
                                                        fieldKeys[appliedFields[field.FieldId]] <-
                                                            stable
                                                                $"{StableKey.value caseKey}/field/{fieldSegment index field.Name}"
                                                            |> Result.defaultWith (fun _ ->
                                                                invalidOp "invalid projected field key")

                                let genericHirBody (body: HirBody) =
                                    let locals = Dictionary<LocalId, int64>()
                                    let cleanups = Dictionary<CleanupId, int64>()

                                    let ordinal (values: Dictionary<'id, int64>) value =
                                        match values.TryGetValue value with
                                        | true, index -> index
                                        | false, _ ->
                                            let index = int64 values.Count
                                            values.Add(value, index)
                                            index

                                    body.Parameters
                                    |> List.iter (fun parameter -> ordinal locals parameter.LocalId |> ignore)

                                    let local value = ordinal locals value
                                    let cleanup value = ordinal cleanups value
                                    let optionalCleanup = Option.map cleanup >> Option.defaultValue -1L
                                    let unitKey = typeKeys[builtins.Unit]

                                    let node kind typeKey keys numbers flags texts children =
                                        { Kind = kind
                                          NodeTypeKey = typeKey
                                          Keys = keys
                                          Numbers = numbers
                                          Flags = flags
                                          Texts = texts
                                          Children = children }

                                    let typed kind typeId keys numbers flags texts children =
                                        resolveType typeId
                                        |> Result.map (fun typeKey ->
                                            node kind typeKey keys numbers flags texts children)

                                    let functionKey functionId =
                                        Map.tryFind functionId functionKeys
                                        |> Option.map Ok
                                        |> Option.defaultValue (
                                            Error(
                                                VerificationFailed "BKI226 generic HIR call has no stable owner"
                                            )
                                        )

                                    let interfaceKey interfaceId =
                                        Map.tryFind interfaceId interfaceKeys
                                        |> Option.map Ok
                                        |> Option.defaultValue (
                                            Error(
                                                VerificationFailed
                                                    "BKI212 generic HIR interface has no stable owner"
                                            )
                                        )

                                    let fieldKey fieldId =
                                        match fieldKeys.TryGetValue fieldId with
                                        | true, value -> Ok value
                                        | _ ->
                                            Error(
                                                VerificationFailed "BKI226 generic HIR field has no stable owner"
                                            )

                                    let caseKey caseId =
                                        match caseKeys.TryGetValue caseId with
                                        | true, value -> Ok value
                                        | _ ->
                                            Error(
                                                VerificationFailed "BKI226 generic HIR case has no stable owner"
                                            )

                                    let mode =
                                        function
                                        | Look -> "look"
                                        | Change -> "change"
                                        | Take -> "take"

                                    let unsafeEvidence (evidence: UnsafeReconstructionEvidence) =
                                        let range = UnsafeSiteId.range evidence.Site

                                        let asserted proof =
                                            evidence.AssertedProofClasses.Contains proof

                                        [ int64 range.Start; int64 range.Length ],
                                        [ asserted ProvenanceProof
                                          asserted AlignmentProof
                                          asserted ExtentProof
                                          asserted InitializationProof ],
                                        [ UnsafeSiteId.moduleName evidence.Site
                                          UnsafeSiteId.declarationName evidence.Site
                                          Ffi.unsafeCategoryName (UnsafeSiteId.category evidence.Site)
                                          evidence.Reason ]

                                    let unsafeCallEvidence target targetKey category origin =
                                        body.UnsafeCalls
                                        |> List.tryFind (fun site -> site.Target = target && site.Origin = origin)
                                        |> Option.map (fun site ->
                                            [ int64 site.Origin.Start; int64 site.Origin.Length ],
                                            [ StableKey.value functionKeys[body.FunctionId]
                                              StableKey.value targetKey
                                              category
                                              site.Reason ])
                                        |> Option.defaultValue ([], [])

                                    let unary =
                                        function
                                        | HirNegate -> "negate"
                                        | HirNot -> "not"
                                        | HirUSizeFromU8 -> "usize-from-u8"
                                        | HirUSizeFromU32 -> "usize-from-u32"
                                        | HirU32TruncateUSize -> "u32-truncate-usize"
                                        | HirU16FromU8 -> "u16-from-u8"
                                        | HirI32TruncateU32 -> "i32-truncate-u32"
                                        | HirCSizeFromUSize -> "c-size-from-usize"
                                        | HirUSizeTruncateI64 -> "usize-truncate-i64"
                                        | HirNullPointer -> "null-pointer"
                                        | HirPointerNullable -> "pointer-nullable"
                                        | HirPointerIsNotNull -> "pointer-is-not-null"
                                        | HirViewRead -> "view-read"
                                        | HirPointerRead -> "pointer-read"
                                        | HirPointerTake -> "pointer-take"
                                        | HirOwnedArrayAsPointer -> "owned-array-pointer"
                                        | HirPointerReinterpret -> "pointer-reinterpret"
                                        | HirViewFromRaw _ -> "view-from-raw"
                                        | HirMutViewFromRaw _ -> "mut-view-from-raw"
                                        | HirAssumeNonNull -> "assume-non-null"
                                        | HirOutTake -> "out-take"
                                        | HirAssumeInit -> "assume-init"
                                        | HirUninitCreate -> "uninit-create"
                                        | HirStringByteCount -> "string-byte-count"
                                        | HirBoxGet -> "box-get"
                                        | HirBoxGetMut -> "box-get-mut"
                                        | HirSharedGet -> "shared-get"
                                        | HirSharedRetain -> "shared-retain"
                                        | HirSharedDowngrade -> "shared-downgrade"
                                        | HirSharedRelease -> "shared-release"
                                        | HirWeakUpgrade -> "weak-upgrade"
                                        | HirWeakRelease -> "weak-release"
                                        | HirSpanCount -> "span-count"
                                        | HirMutableSpanCount -> "mutable-span-count"
                                        | HirMutableSpanAsSpan -> "mutable-span-as-span"
                                        | HirSpanAsPointer -> "span-as-pointer"
                                        | HirMutableSpanAsPointer -> "mutable-span-as-pointer"
                                        | HirStringAsBytes -> "string-as-bytes"
                                        | HirSpanUtf8View -> "span-utf8-view"
                                        | HirSpanIter -> "span-iter"
                                        | HirMutableSpanIter -> "mutable-span-iter"
                                        | HirMutableSpanMut -> "mutable-span-mut"
                                        | HirSpanNext -> "span-next"
                                        | HirMutableSpanNext -> "mutable-span-next"
                                        | HirFixedArrayCount -> "fixed-array-count"
                                        | HirFixedArrayAsSpan -> "fixed-array-as-span"
                                        | HirFixedArrayAsMutableSpan -> "fixed-array-as-mutable-span"
                                        | HirListCount -> "list-count"
                                        | HirListCapacity -> "list-capacity"
                                        | HirListIsEmpty -> "list-is-empty"
                                        | HirListAsSpan -> "list-as-span"
                                        | HirListAsMutableSpan -> "list-as-mutable-span"
                                        | HirListIntoIter -> "list-into-iter"
                                        | HirListNext -> "list-next"
                                        | HirListDischargeRemaining -> "list-discharge-remaining"
                                        | HirOwnedArrayFromList -> "owned-array-from-list"
                                        | HirSmallListCreate -> "small-list-create"
                                        | HirSmallListDischargeRemaining -> "small-list-discharge-remaining"
                                        | HirSmallListCount -> "small-list-count"
                                        | HirSmallListCapacity -> "small-list-capacity"
                                        | HirSmallListClear -> "small-list-clear"
                                        | HirSmallListIntoIter -> "small-list-into-iter"
                                        | HirSmallListAsSpan -> "small-list-as-span"
                                        | HirSmallListAsMutableSpan -> "small-list-as-mutable-span"
                                        | HirRetainedCallbackFinish _ -> "retained-callback-finish"
                                        | HirProcessArgumentCount _ -> "process-argument-count"
                                        | HirProcessArgument _ -> "process-argument"

                                    let binary =
                                        function
                                        | HirAnd -> "and"
                                        | HirOr -> "or"
                                        | HirAdd -> "add"
                                        | HirSubtract -> "subtract"
                                        | HirMultiply -> "multiply"
                                        | HirDivide -> "divide"
                                        | HirRemainder -> "remainder"
                                        | HirEqual -> "equal"
                                        | HirNotEqual -> "not-equal"
                                        | HirLess -> "less"
                                        | HirLessEqual -> "less-equal"
                                        | HirGreater -> "greater"
                                        | HirGreaterEqual -> "greater-equal"
                                        | HirPointerWrite -> "pointer-write"
                                        | HirPointerOffset -> "pointer-offset"
                                        | HirStringGetByteChecked -> "string-get-byte-checked"
                                        | HirSpanPrefix -> "span-prefix"
                                        | HirMutableSpanSplitAt -> "mutable-span-split-at"
                                        | HirSpanFromRaw _ -> "span-from-raw"
                                        | HirMutableSpanFromRaw _ -> "mutable-span-from-raw"
                                        | HirSpanGetChecked -> "span-get-checked"
                                        | HirMutableSpanGetChecked -> "mutable-span-get-checked"
                                        | HirMutableSpanGetMutChecked -> "mutable-span-get-mut-checked"
                                        | HirFixedArrayGetChecked -> "fixed-array-get-checked"
                                        | HirFixedArrayGetMutChecked -> "fixed-array-get-mut-checked"
                                        | HirFixedArrayIndex -> "fixed-array-index"
                                        | HirFixedArrayIntoIter -> "fixed-array-into-iter"
                                        | HirListGetChecked -> "list-get-checked"
                                        | HirListAddReserved -> "list-add-reserved"
                                        | HirSmallListRemove -> "small-list-remove"
                                        | HirSmallListDrain -> "small-list-drain"
                                        | HirRetainedCallbackStart _ -> "retained-callback-start"
                                        | HirScopeSpawn _ -> "scope-spawn"
                                        | HirStructuredChildStart _ -> "structured-child-start"

                                    let failure =
                                        function
                                        | HirCapture -> Ok(node "failure.capture" unitKey [] [] [] [] [])
                                        | HirPropagate HirFailureIdentity ->
                                            Ok(node "failure.identity" unitKey [] [] [] [] [])
                                        | HirPropagate(HirFailureFrom functionId) ->
                                            functionKey functionId
                                            |> Result.map (fun key ->
                                                node "failure.from" unitKey [ key ] [] [] [] [])

                                    let rec pattern value =
                                        match value with
                                        | HirWildcard -> Ok(node "pattern.wildcard" unitKey [] [] [] [] [])
                                        | HirBinding localId ->
                                            Ok(node "pattern.binding" unitKey [] [ local localId ] [] [] [])
                                        | HirInt32Pattern value ->
                                            Ok(node "pattern.i32" unitKey [] [ int64 value ] [] [] [])
                                        | HirInt32RangePattern(lower, upper, inclusive) ->
                                            Ok(
                                                node
                                                    "pattern.i32-range"
                                                    unitKey
                                                    []
                                                    [ int64 lower; int64 upper ]
                                                    [ inclusive ]
                                                    []
                                                    []
                                            )
                                        | HirBooleanPattern value ->
                                            Ok(node "pattern.bool" unitKey [] [] [ value ] [] [])
                                        | HirCasePattern(typeId, caseId, payload) ->
                                            resolveType typeId
                                            |> Result.bind (fun typeKey ->
                                                caseKey caseId
                                                |> Result.bind (fun caseKey ->
                                                    payload
                                                    |> List.map pattern
                                                    |> collect
                                                    |> Result.map (fun children ->
                                                        node
                                                            "pattern.case"
                                                            unitKey
                                                            [ typeKey; caseKey ]
                                                            []
                                                            []
                                                            []
                                                            children)))
                                        | HirProductPattern(typeId, fields) ->
                                            resolveType typeId
                                            |> Result.bind (fun typeKey ->
                                                fields
                                                |> List.map (fun (fieldId, value) ->
                                                    fieldKey fieldId
                                                    |> Result.bind (fun key ->
                                                        pattern value
                                                        |> Result.map (fun child ->
                                                            node
                                                                "pattern.field"
                                                                unitKey
                                                                [ key ]
                                                                []
                                                                []
                                                                []
                                                                [ child ])))
                                                |> collect
                                                |> Result.map (fun children ->
                                                    node "pattern.product" unitKey [ typeKey ] [] [] [] children))

                                    and expression (value: HirExpression) =
                                        let typed' kind keys numbers flags texts children =
                                            typed kind value.Type keys numbers flags texts children

                                        let expressions values =
                                            values |> List.map expression |> collect

                                        match value.Kind with
                                        | HirInt32Constant number -> typed' "i32" [] [ int64 number ] [] [] []
                                        | HirInt64Constant number -> typed' "i64" [] [ number ] [] [] []
                                        | HirUnsignedConstant number ->
                                            typed' "unsigned" [] [] [] [ string number ] []
                                        | HirStringConstant bytes ->
                                            typed' "string" [] (bytes |> Array.map int64 |> Array.toList) [] [] []
                                        | HirBooleanConstant boolean -> typed' "bool" [] [] [ boolean ] [] []
                                        | HirUnitConstant -> typed' "unit" [] [] [] [] []
                                        | HirLocal localId -> typed' "local" [] [ local localId ] [] [] []
                                        | HirFunctionAddress target ->
                                            functionKey target
                                            |> Result.bind (fun key ->
                                                let numbers, texts =
                                                    unsafeCallEvidence
                                                        (HirUnsafeFunction target)
                                                        key
                                                        "function"
                                                        value.Origin

                                                typed' "function.address" [ key ] numbers [] texts [])
                                        | HirAtomicOperation(operation, plan, operands) ->
                                            let cases =
                                                match plan.ResultCases with
                                                | None -> []
                                                | Some cases ->
                                                    [ yield cases.Exchanged
                                                      yield cases.Mismatch
                                                      yield! cases.Spurious |> Option.toList ]

                                            cases
                                            |> List.map caseKey
                                            |> collect
                                            |> Result.bind (fun keys ->
                                                expressions operands
                                                |> Result.bind (fun children ->
                                                    typed'
                                                        "atomic"
                                                        keys
                                                        []
                                                        []
                                                        (string operation
                                                         :: (plan.Orders |> List.map AtomicSemantics.encodeOrder))
                                                        children))
                                        | HirStructuredCallbackScope(target, operands) ->
                                            functionKey target
                                            |> Result.bind (fun targetKey ->
                                                expressions operands
                                                |> Result.bind (
                                                    typed' "structured-callback-scope" [ targetKey ] [] [] []
                                                ))
                                        | HirClosedThunk(target, captures, resultType, failureType) ->
                                            functionKey target
                                            |> Result.bind (fun targetKey ->
                                                resolveType resultType
                                                |> Result.bind (fun resultKey ->
                                                    (failureType
                                                     |> Option.map resolveType
                                                     |> Option.defaultValue (Ok unitKey))
                                                    |> Result.bind (fun failureKey ->
                                                        captures
                                                        |> List.map (fun (field, capture) ->
                                                            fieldKey field
                                                            |> Result.bind (fun fieldKey ->
                                                                expression capture
                                                                |> Result.map (fun capture ->
                                                                    node
                                                                        "closed-thunk.capture"
                                                                        unitKey
                                                                        [ fieldKey ]
                                                                        []
                                                                        []
                                                                        []
                                                                        [ capture ])))
                                                        |> collect
                                                        |> Result.bind (fun children ->
                                                            typed'
                                                                "closed-thunk"
                                                                [ targetKey; resultKey; failureKey ]
                                                                []
                                                                [ failureType.IsSome ]
                                                                []
                                                                children))))
                                        | HirTransfer(retires, disarm, child) ->
                                            expression child
                                            |> Result.bind (fun child ->
                                                typed'
                                                    "transfer"
                                                    []
                                                    [ optionalCleanup disarm ]
                                                    [ retires ]
                                                    []
                                                    [ child ])
                                        | HirPass(index, passing, retires, disarm, child) ->
                                            expression child
                                            |> Result.bind (fun child ->
                                                typed'
                                                    "pass"
                                                    []
                                                    [ int64 index; optionalCleanup disarm ]
                                                    [ retires ]
                                                    [ mode passing ]
                                                    [ child ])
                                        | HirCall(target, failureType, callFailure, arguments) ->
                                            functionKey target
                                            |> Result.bind (fun targetKey ->
                                                (match failureType with
                                                 | Some typeId -> resolveType typeId |> Result.map Some
                                                 | None -> Ok None)
                                                |> Result.bind (fun failureTypeKey ->
                                                    (match callFailure with
                                                     | Some callFailure ->
                                                         failure callFailure |> Result.map List.singleton
                                                     | None -> Ok [])
                                                    |> Result.bind (fun failureNode ->
                                                        expressions arguments
                                                        |> Result.bind (fun arguments ->
                                                            let numbers, texts =
                                                                unsafeCallEvidence
                                                                    (HirUnsafeFunction target)
                                                                    targetKey
                                                                    "function"
                                                                    value.Origin

                                                            typed'
                                                                "call"
                                                                (targetKey :: Option.toList failureTypeKey)
                                                                numbers
                                                                [ failureTypeKey.IsSome; callFailure.IsSome ]
                                                                texts
                                                                (failureNode @ arguments)))))
                                        | HirCallableCall(callable, failureType, callFailure, arguments) ->
                                            let callableType = callable.Type

                                            expression callable
                                            |> Result.bind (fun callable ->
                                                (match failureType with
                                                 | Some typeId -> resolveType typeId |> Result.map Some
                                                 | None -> Ok None)
                                                |> Result.bind (fun failureTypeKey ->
                                                    (match callFailure with
                                                     | Some callFailure ->
                                                         failure callFailure |> Result.map List.singleton
                                                     | None -> Ok [])
                                                    |> Result.bind (fun failureNode ->
                                                        expressions arguments
                                                        |> Result.bind (fun arguments ->
                                                            let numbers, texts =
                                                                unsafeCallEvidence
                                                                    (HirUnsafeCallable callableType)
                                                                    callable.NodeTypeKey
                                                                    "callable"
                                                                    value.Origin

                                                            typed'
                                                                "callable.call"
                                                                (Option.toList failureTypeKey)
                                                                numbers
                                                                [ failureTypeKey.IsSome; callFailure.IsSome ]
                                                                texts
                                                                (callable :: failureNode @ arguments)))))
                                        | HirBoxCreate(payload, callFailure, arguments) ->
                                            resolveType payload
                                            |> Result.bind (fun payloadKey ->
                                                failure callFailure
                                                |> Result.bind (fun failureNode ->
                                                    expressions arguments
                                                    |> Result.bind (fun arguments ->
                                                        typed'
                                                            "box-create"
                                                            [ payloadKey ]
                                                            []
                                                            []
                                                            []
                                                            (failureNode :: arguments))))
                                        | HirListReserve(receiver, additional, callFailure) ->
                                            failure callFailure
                                            |> Result.bind (fun failureNode ->
                                                expressions [ receiver; additional ]
                                                |> Result.bind (fun arguments ->
                                                    typed' "list-reserve" [] [] [] [] (failureNode :: arguments)))
                                        | HirListAdd(smallList,
                                                     receiver,
                                                     value,
                                                     rejectedType,
                                                     valueField,
                                                     errorField,
                                                     callFailure) ->
                                            resolveType rejectedType
                                            |> Result.bind (fun rejectedKey ->
                                                fieldKey valueField
                                                |> Result.bind (fun valueFieldKey ->
                                                    fieldKey errorField
                                                    |> Result.bind (fun errorFieldKey ->
                                                        failure callFailure
                                                        |> Result.bind (fun failureNode ->
                                                            expressions [ receiver; value ]
                                                            |> Result.bind (fun arguments ->
                                                                typed'
                                                                    "list-add"
                                                                    [ rejectedKey
                                                                      valueFieldKey
                                                                      errorFieldKey ]
                                                                    []
                                                                    [ smallList ]
                                                                    []
                                                                    (failureNode :: arguments))))))
                                        | HirSmallListSet(receiver,
                                                          index,
                                                          value,
                                                          rejectedType,
                                                          valueField,
                                                          errorField,
                                                          callFailure) ->
                                            resolveType rejectedType
                                            |> Result.bind (fun rejectedKey ->
                                                fieldKey valueField
                                                |> Result.bind (fun valueFieldKey ->
                                                    fieldKey errorField
                                                    |> Result.bind (fun errorFieldKey ->
                                                        failure callFailure
                                                        |> Result.bind (fun failureNode ->
                                                            expressions [ receiver; index; value ]
                                                            |> Result.bind (fun arguments ->
                                                                typed'
                                                                    "small-list-set"
                                                                    [ rejectedKey
                                                                      valueFieldKey
                                                                      errorFieldKey ]
                                                                    []
                                                                    []
                                                                    []
                                                                    (failureNode :: arguments))))))
                                        | HirInterfaceCall(subject,
                                                           interfaceId,
                                                           target,
                                                           failureType,
                                                           callFailure,
                                                           arguments,
                                                           interfaceArguments) ->
                                            resolveType subject
                                            |> Result.bind (fun subjectKey ->
                                                interfaceKey interfaceId
                                                |> Result.bind (fun interfaceKey ->
                                                    functionKey target
                                                    |> Result.bind (fun targetKey ->
                                                        interfaceArguments
                                                        |> List.map resolveType
                                                        |> collect
                                                        |> Result.bind (fun interfaceArgumentKeys ->
                                                            (match failureType with
                                                             | Some typeId ->
                                                                 resolveType typeId |> Result.map Some
                                                             | None -> Ok None)
                                                            |> Result.bind (fun failureTypeKey ->
                                                                (match callFailure with
                                                                 | Some callFailure ->
                                                                     failure callFailure
                                                                     |> Result.map List.singleton
                                                                 | None -> Ok [])
                                                                |> Result.bind (fun failureNode ->
                                                                    expressions arguments
                                                                    |> Result.bind (fun arguments ->
                                                                        typed'
                                                                            "interface-call"
                                                                            ([ subjectKey
                                                                               interfaceKey
                                                                               targetKey ]
                                                                             @ interfaceArgumentKeys
                                                                             @ Option.toList failureTypeKey)
                                                                            [ int64
                                                                                  interfaceArgumentKeys.Length ]
                                                                            [ failureTypeKey.IsSome
                                                                              callFailure.IsSome ]
                                                                            []
                                                                            (failureNode @ arguments))))))))
                                        | HirOpaquePack(implementer, child) ->
                                            resolveType implementer
                                            |> Result.bind (fun key ->
                                                expression child
                                                |> Result.bind (fun child ->
                                                    typed' "opaque-pack" [ key ] [] [] [] [ child ]))
                                        | HirErasedPack(implementer, interfaceId, child) ->
                                            resolveType implementer
                                            |> Result.bind (fun implementerKey ->
                                                interfaceKey interfaceId
                                                |> Result.bind (fun interfaceKey ->
                                                    expression child
                                                    |> Result.bind (fun child ->
                                                        typed'
                                                            "erased-pack"
                                                            [ implementerKey; interfaceKey ]
                                                            []
                                                            []
                                                            []
                                                            [ child ])))
                                        | HirUnary(((HirRetainedCallbackFinish target | HirProcessArgumentCount target | HirProcessArgument target) as operation),
                                                   child) ->
                                            functionKey target
                                            |> Result.bind (fun target ->
                                                expression child
                                                |> Result.bind (fun child ->
                                                    typed'
                                                        ("unary." + unary operation)
                                                        [ target ]
                                                        []
                                                        []
                                                        []
                                                        [ child ]))
                                        | HirUnary((HirViewFromRaw evidence | HirMutViewFromRaw evidence as operation),
                                                   child) ->
                                            expression child
                                            |> Result.bind (fun child ->
                                                let integers, booleans, texts = unsafeEvidence evidence

                                                typed'
                                                    ("unary." + unary operation)
                                                    []
                                                    integers
                                                    booleans
                                                    texts
                                                    [ child ])
                                        | HirUnary(operation, child) ->
                                            expression child
                                            |> Result.bind (fun child ->
                                                typed' ("unary." + unary operation) [] [] [] [] [ child ])
                                        | HirBinary(left, HirScopeSpawn target, right) ->
                                            functionKey target
                                            |> Result.bind (fun target ->
                                                expressions [ left; right ]
                                                |> Result.bind (
                                                    typed' "binary.runtime-scope-spawn" [ target ] [] [] []
                                                ))
                                        | HirBinary(left, HirRetainedCallbackStart target, right) ->
                                            functionKey target
                                            |> Result.bind (fun target ->
                                                expressions [ left; right ]
                                                |> Result.bind (
                                                    typed' "binary.retained-callback-start" [ target ] [] [] []
                                                ))
                                        | HirBinary(left, HirStructuredChildStart target, right) ->
                                            functionKey target
                                            |> Result.bind (fun target ->
                                                expressions [ left; right ]
                                                |> Result.bind (
                                                    typed' "binary.structured-child-start" [ target ] [] [] []
                                                ))
                                        | HirBinary(left,
                                                    (HirSpanFromRaw evidence | HirMutableSpanFromRaw evidence as operation),
                                                    right) ->
                                            expressions [ left; right ]
                                            |> Result.bind (fun children ->
                                                let integers, booleans, texts = unsafeEvidence evidence

                                                typed'
                                                    ("binary." + binary operation)
                                                    []
                                                    integers
                                                    booleans
                                                    texts
                                                    children)
                                        | HirBinary(left, operation, right) ->
                                            expressions [ left; right ]
                                            |> Result.bind (typed' ("binary." + binary operation) [] [] [] [])
                                        | HirProduct(typeId, fields) ->
                                            resolveType typeId
                                            |> Result.bind (fun typeKey ->
                                                fields
                                                |> List.map (fun (fieldId, value) ->
                                                    fieldKey fieldId
                                                    |> Result.bind (fun key ->
                                                        expression value
                                                        |> Result.map (fun value ->
                                                            node "field" unitKey [ key ] [] [] [] [ value ])))
                                                |> collect
                                                |> Result.bind (typed' "product" [ typeKey ] [] [] []))
                                        | HirFixedArray values ->
                                            expressions values |> Result.bind (typed' "fixed-array" [] [] [] [])
                                        | HirFixedArrayRepeat(value, length) ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                typed' "fixed-array-repeat" [] [] [] [ string length ] [ value ])
                                        | HirField(receiver, fieldId) ->
                                            fieldKey fieldId
                                            |> Result.bind (fun key ->
                                                expression receiver
                                                |> Result.bind (fun receiver ->
                                                    typed' "field-get" [ key ] [] [] [] [ receiver ]))
                                        | HirSumCase(typeId, caseId, values) ->
                                            resolveType typeId
                                            |> Result.bind (fun typeKey ->
                                                caseKey caseId
                                                |> Result.bind (fun caseKey ->
                                                    expressions values
                                                    |> Result.bind (
                                                        typed' "sum-case" [ typeKey; caseKey ] [] [] []
                                                    )))
                                        | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                                            expression subject
                                            |> Result.bind (fun subject ->
                                                arms
                                                |> List.map (fun arm ->
                                                    pattern arm.Pattern
                                                    |> Result.bind (fun pattern ->
                                                        (match arm.Condition with
                                                         | Some condition ->
                                                             expression condition |> Result.map List.singleton
                                                         | None -> Ok [])
                                                        |> Result.bind (fun condition ->
                                                            expression arm.Value
                                                            |> Result.map (fun value ->
                                                                node
                                                                    "match-arm"
                                                                    unitKey
                                                                    []
                                                                    []
                                                                    [ arm.Condition.IsSome ]
                                                                    []
                                                                    (pattern :: condition @ [ value ])))))
                                                |> collect
                                                |> Result.bind (fun arms ->
                                                    typed'
                                                        "match"
                                                        []
                                                        [ local subjectLocal; local resultLocal ]
                                                        []
                                                        []
                                                        (subject :: arms)))
                                        | HirIs(subject, subjectLocal, valuePattern, resultLocal) ->
                                            expression subject
                                            |> Result.bind (fun subject ->
                                                pattern valuePattern
                                                |> Result.bind (fun pattern ->
                                                    typed'
                                                        "is"
                                                        []
                                                        [ local subjectLocal; local resultLocal ]
                                                        []
                                                        []
                                                        [ subject; pattern ]))
                                        | HirFail(localId, child, failureType, callFailure) ->
                                            resolveType failureType
                                            |> Result.bind (fun failureKey ->
                                                expression child
                                                |> Result.bind (fun child ->
                                                    failure callFailure
                                                    |> Result.bind (fun failureNode ->
                                                        typed'
                                                            "fail"
                                                            [ failureKey ]
                                                            [ local localId ]
                                                            []
                                                            []
                                                            [ child; failureNode ])))
                                        | HirCatch(value, localId, handler, resultLocal) ->
                                            expressions [ value; handler ]
                                            |> Result.bind (
                                                typed' "catch" [] [ local localId; local resultLocal ] [] []
                                            )
                                        | HirAttempt(value, success, failureCase, payloadLocal, resultLocal) ->
                                            caseKey success
                                            |> Result.bind (fun successKey ->
                                                caseKey failureCase
                                                |> Result.bind (fun failureKey ->
                                                    expression value
                                                    |> Result.bind (fun value ->
                                                        typed'
                                                            "attempt"
                                                            [ successKey; failureKey ]
                                                            [ local payloadLocal; local resultLocal ]
                                                            []
                                                            []
                                                            [ value ])))
                                        | HirTryResult(value,
                                                       success,
                                                       successField,
                                                       failureCase,
                                                       failureField,
                                                       payloadLocal,
                                                       failureType,
                                                       callFailure) ->
                                            [ caseKey success
                                              fieldKey successField
                                              caseKey failureCase
                                              fieldKey failureField ]
                                            |> collect
                                            |> Result.bind (fun keys ->
                                                resolveType failureType
                                                |> Result.bind (fun failureKey ->
                                                    expression value
                                                    |> Result.bind (fun value ->
                                                        failure callFailure
                                                        |> Result.bind (fun failureNode ->
                                                            typed'
                                                                "try-result"
                                                                (keys @ [ failureKey ])
                                                                [ local payloadLocal ]
                                                                []
                                                                []
                                                                [ value; failureNode ]))))
                                        | HirPanic -> typed' "panic" [] [] [] [] []
                                        | HirTrap -> typed' "trap" [] [] [] [] []
                                        | HirAwait(site, value) ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                match site with
                                                | ExplicitAwait -> typed' "await" [] [] [ false ] [] [ value ]
                                                | AwaitForProtocol target ->
                                                    functionKey target
                                                    |> Result.bind (fun targetKey ->
                                                        typed' "await" [ targetKey ] [] [ true ] [] [ value ]))

                                    let rec statement value =
                                        let statements values = values |> List.map statement |> collect

                                        let statementNode kind numbers flags texts children =
                                            node kind unitKey [] numbers flags texts children

                                        match value with
                                        | HirLocalDeclaration(localId, mutable', value, _) ->
                                            expression value
                                            |> Result.map (fun value ->
                                                statementNode
                                                    "statement.local"
                                                    [ local localId ]
                                                    [ mutable' ]
                                                    []
                                                    [ value ])
                                        | HirAssignment(localId, value, _) ->
                                            expression value
                                            |> Result.map (fun value ->
                                                statementNode
                                                    "statement.assign"
                                                    [ local localId ]
                                                    []
                                                    []
                                                    [ value ])
                                        | HirFieldAssignment(target, value, _) ->
                                            [ target; value ]
                                            |> List.map expression
                                            |> collect
                                            |> Result.map (statementNode "statement.field-assign" [] [] [])
                                        | HirExpressionStatement(value, _) ->
                                            expression value
                                            |> Result.map (fun value ->
                                                statementNode "statement.expression" [] [] [] [ value ])
                                        | HirReturn(localId, value, _) ->
                                            expression value
                                            |> Result.map (fun value ->
                                                statementNode
                                                    "statement.return"
                                                    [ local localId ]
                                                    []
                                                    []
                                                    [ value ])
                                        | HirIf(condition, yes, no, _) ->
                                            expression condition
                                            |> Result.bind (fun condition ->
                                                statements yes
                                                |> Result.bind (fun yes ->
                                                    statements no
                                                    |> Result.map (fun no ->
                                                        statementNode
                                                            "statement.if"
                                                            [ int64 yes.Length ]
                                                            []
                                                            []
                                                            (condition :: yes @ no))))
                                        | HirWhile(condition, body, _) ->
                                            expression condition
                                            |> Result.bind (fun condition ->
                                                statements body
                                                |> Result.map (fun body ->
                                                    statementNode "statement.while" [] [] [] (condition :: body)))
                                        | HirLoop(body, _) ->
                                            statements body
                                            |> Result.map (statementNode "statement.loop" [] [] [])
                                        | HirAwaitFor(body, _) ->
                                            statements body
                                            |> Result.map (statementNode "statement.await-for" [] [] [])
                                        | HirBreak _ -> Ok(statementNode "statement.break" [] [] [] [])
                                        | HirContinue _ -> Ok(statementNode "statement.continue" [] [] [] [])
                                        | HirDefer(cleanupId, target, captures, _) ->
                                            functionKey target
                                            |> Result.bind (fun targetKey ->
                                                captures
                                                |> List.map (fun (localId, passing, typeId, disarm) ->
                                                    resolveType typeId
                                                    |> Result.map (fun typeKey ->
                                                        node
                                                            "capture"
                                                            unitKey
                                                            [ typeKey ]
                                                            [ local localId; optionalCleanup disarm ]
                                                            []
                                                            [ mode passing ]
                                                            []))
                                                |> collect
                                                |> Result.map (fun captures ->
                                                    { statementNode
                                                          "statement.defer"
                                                          [ cleanup cleanupId ]
                                                          []
                                                          []
                                                          captures with
                                                        Keys = [ targetKey ] }))
                                        | HirUse(cleanupId, localId, target, value, _) ->
                                            let kind, targetKey =
                                                match target with
                                                | StaticCleanupTarget target ->
                                                    "statement.use", functionKey target
                                                | CallableEnvironmentCleanupTarget typeId ->
                                                    "statement.use-callable", resolveType typeId

                                            targetKey
                                            |> Result.bind (fun targetKey ->
                                                expression value
                                                |> Result.map (fun value ->
                                                    { statementNode
                                                          kind
                                                          [ cleanup cleanupId; local localId ]
                                                          []
                                                          []
                                                          [ value ] with
                                                        Keys = [ targetKey ] }))
                                        | HirBlock(body, _) ->
                                            statements body
                                            |> Result.map (statementNode "statement.block" [] [] [])

                                    body.Statements |> List.map statement |> collect

                                let compileGenericDefinition (template: SemanticFunctionTemplate) =
                                    let projectedBody =
                                        Map.tryFind template.Function.FunctionId hirTemplates
                                        |> Option.map (_.Body >> genericHirBody)
                                        |> Option.defaultValue (
                                            Error(
                                                VerificationFailed
                                                    "BKI228 generic HIR template body is unavailable"
                                            )
                                        )

                                    let takeFailureDispositions =
                                        template.Function.TakeFailureDispositions
                                        |> List.map (fun (index, dispositions) ->
                                            dispositions
                                            |> List.map (function
                                                | Returned -> Ok ReturnedContract
                                                | Transferred typeId ->
                                                    resolveType typeId |> Result.map TransferredContract
                                                | EnvironmentDischarged typeId ->
                                                    resolveType typeId
                                                    |> Result.map EnvironmentDischargedContract
                                                | Discharged functionId ->
                                                    Map.tryFind functionId functionKeys
                                                    |> Option.map (DischargedContract >> Ok)
                                                    |> Option.defaultValue (
                                                        Error(
                                                            VerificationFailed
                                                                "BKI224 unresolved take-failure discharge identity"
                                                        )
                                                    )
                                                | Committed functionId ->
                                                    Map.tryFind functionId functionKeys
                                                    |> Option.map (CommittedContract >> Ok)
                                                    |> Option.defaultValue (
                                                        Error(
                                                            VerificationFailed
                                                                "BKI224 unresolved take-failure commit identity"
                                                        )
                                                    )
                                                | Invoked _ ->
                                                    resolveType template.Function.Parameters[index].Type
                                                    |> Result.map InvokedContract)
                                            |> collect
                                            |> Result.map (fun dispositions -> index, dispositions))
                                        |> collect

                                    template.Parameters
                                    |> List.map (fun parameter -> resolveType parameter.TypeId)
                                    |> collect
                                    |> Result.bind (fun genericParameters ->
                                        genericConstraints template
                                        |> Result.bind (fun constraints ->
                                            functionParameters template.Function.Parameters
                                            |> Result.bind (fun parameters ->
                                                resolveType template.Function.ResultType
                                                |> Result.bind (fun resultType ->
                                                    (match template.Function.FailureType with
                                                     | None -> Ok None
                                                     | Some failure -> resolveType failure |> Result.map Some)
                                                    |> Result.bind (fun failureType ->
                                                        takeFailureDispositions
                                                        |> Result.bind (fun takeFailureDispositions ->
                                                            projectedBody
                                                            |> Result.map (fun projectedBody ->
                                                                { DefinitionKey =
                                                                    functionKeys[template.Function.FunctionId]
                                                                  GenericParameters = genericParameters
                                                                  GenerativeParameter =
                                                                    template.GenerativeParameter
                                                                    |> Option.map (fun typeId ->
                                                                        typeKeys[typeId])
                                                                  Constraints = constraints
                                                                  Parameters = parameters
                                                                  ResultType = resultType
                                                                  FailureType = failureType
                                                                  IsCleanup = template.Function.IsCleanup
                                                                  UnsafeCallerObligation =
                                                                    template.Function.UnsafeCallerObligation
                                                                  CompilerPrimitive =
                                                                    template.Function.CompilerPrimitive
                                                                  ConcurrencyPrimitive =
                                                                    template.Function.ConcurrencyPrimitive
                                                                  RuntimeLinkRole =
                                                                    template.Function.RuntimeLinkRole
                                                                  Pure = template.Function.Pure
                                                                  NoAlloc = template.Function.NoAlloc
                                                                  NonBlocking =
                                                                    template.Function.NonBlocking
                                                                  Effects =
                                                                    effectContract
                                                                        template.Function.Effects
                                                                        template.Function.Blocking
                                                                  MayPanic =
                                                                    panicFunctions.Contains
                                                                        template.Function.FunctionId
                                                                  MayTrap =
                                                                    trapFunctions.Contains
                                                                        template.Function.FunctionId
                                                                  ActualExecution =
                                                                    executionContract
                                                                        template.Function.ActualExecution
                                                                  Execution =
                                                                    executionContract
                                                                        template.Function.PublishedExecution
                                                                  EntersRuntimeHost =
                                                                    template.Function.EntersRuntimeHost
                                                                  Relations =
                                                                    if
                                                                        RelationDescriptor.relations
                                                                            template.Function.Relations
                                                                        |> List.isEmpty
                                                                    then
                                                                        []
                                                                    else
                                                                        [ relationHash
                                                                              template.Function.Relations ]
                                                                  Accesses =
                                                                    template.Function.AccessSummary
                                                                    |> AccessSummary.accesses
                                                                  LockOrder =
                                                                    Map.tryFind
                                                                        template.Function.FunctionId
                                                                        lockOrder
                                                                    |> Option.defaultValue
                                                                        LockOrderSummary.empty
                                                                  TakeFailureDispositions =
                                                                    takeFailureDispositions
                                                                  Body = projectedBody })))))))

                                let exportedTypeIds =
                                    [ yield! builtinTypes |> List.map fst
                                      yield! boundModule.Types |> List.filter _.Exported |> List.map _.TypeId
                                      yield!
                                          boundModule.TypeTemplates
                                          |> List.filter _.Definition.Exported
                                          |> List.map _.Definition.TypeId ]
                                    |> Set.ofList

                                let rec nominalTypeId typeId =
                                    match Map.tryFind typeId constructors, Map.tryFind typeId applications with
                                    | Some constructor, _ -> nominalTypeId constructor.TemplateTypeId
                                    | None, Some application -> nominalTypeId application.TemplateTypeId
                                    | None, None -> typeId

                                let exportedInterfaceIds =
                                    boundModule.Interfaces
                                    |> List.filter _.Exported
                                    |> List.map _.InterfaceId
                                    |> Set.ofList

                                let publicConformanceMethods =
                                    boundModule.Conformances
                                    |> List.filter (fun conformance ->
                                        exportedInterfaceIds.Contains conformance.InterfaceId
                                        && exportedTypeIds.Contains(nominalTypeId conformance.TargetTypeId))
                                    |> List.collect _.MethodBindings
                                    |> List.map (snd >> templateFunctionId)
                                    |> Set.ofList

                                let publicGenericRoots =
                                    boundModule.FunctionTemplates
                                    |> List.filter (fun template ->
                                        template.Function.Exported
                                        || (template.Function.OwnerTypeId
                                            |> Option.exists (nominalTypeId >> exportedTypeIds.Contains))
                                        || publicConformanceMethods.Contains template.Function.FunctionId)
                                    |> List.map (fun template -> template.Function.FunctionId)
                                    |> Set.ofList

                                let nativeThreadRuntimeClosure =
                                    importedFunctions
                                    |> List.choose (fun function' ->
                                        function'.RuntimeLinkRole
                                        |> Option.bind (fun _ ->
                                            stable function'.DeclarationKey |> Result.toOption))
                                    |> List.sortBy StableKey.value

                                boundModule.FunctionTemplates
                                |> List.map (fun template ->
                                    let referencedFunctions = HashSet<FunctionId>()
                                    let referencedTypes = HashSet<TypeId>()
                                    let visitedTemplates = HashSet<FunctionId>()
                                    let pendingTemplates = Queue<SemanticFunctionTemplate>()
                                    pendingTemplates.Enqueue template

                                    boundModule.Conformances
                                    |> List.collect _.MethodBindings
                                    |> List.map snd
                                    |> List.filter (fun target ->
                                        templateFunctionId target = template.Function.FunctionId)
                                    |> List.iter (fun target -> referencedFunctions.Add target |> ignore)

                                    while pendingTemplates.Count > 0 do
                                        let current = pendingTemplates.Dequeue()

                                        if visitedTemplates.Add current.Function.FunctionId then
                                            let directFunctions = HashSet<FunctionId>()

                                            current.Function.Body.Statements
                                            |> List.iter (statementFacts directFunctions referencedTypes)

                                            for functionId in directFunctions do
                                                referencedFunctions.Add functionId |> ignore

                                                let templateId = templateFunctionId functionId

                                                match Map.tryFind templateId templatesById with
                                                | Some nested -> pendingTemplates.Enqueue nested
                                                | None -> ()

                                    let relationInputs =
                                        if
                                            RelationDescriptor.relations template.Function.Relations
                                            |> List.isEmpty
                                        then
                                            []
                                        else
                                            [ relationHash template.Function.Relations ]

                                    let definition = functionKeys[template.Function.FunctionId]

                                    let definitions =
                                        visitedTemplates
                                        |> Seq.choose (fun functionId -> Map.tryFind functionId templatesById)
                                        |> Seq.distinctBy _.Function.FunctionId
                                        |> Seq.map compileGenericDefinition
                                        |> Seq.toList
                                        |> collect

                                    let applications =
                                        referencedFunctions
                                        |> Seq.choose (fun functionId ->
                                            Map.tryFind functionId applicationContracts)
                                        |> Seq.toList
                                        |> List.distinctBy _.ApplicationKey

                                    definitions
                                    |> Result.map (fun definitions ->
                                        let bodyShape =
                                            definitions
                                            |> List.find (_.DefinitionKey >> (=) definition)
                                            |> _.Body
                                            |> encodeGenericHir
                                            |> hashText

                                        let body =
                                            stable
                                                $"{StableKey.value definition}/body/{ContentHash.value bodyShape}"
                                            |> Result.defaultWith (fun _ -> invalidOp "invalid body key")

                                        let capsule =
                                            executableGenericCapsule
                                                definition
                                                body
                                                (match template.Function.ConcurrencyPrimitive with
                                                 | Some RetainedCallbackStart
                                                 | Some RetainedCallbackFinish -> nativeThreadRuntimeClosure
                                                 | _ -> [])
                                                relationInputs
                                                cohort
                                                definitions
                                                applications

                                        genericCapsules <-
                                            Map.add template.Function.FunctionId capsule genericCapsules

                                        capsule))
                                |> collect
                                |> Result.bind (fun _ ->
                                    typeDefinitions
                                    |> List.map typeDeclaration
                                    |> collect
                                    |> Result.bind (fun rawTypeDeclarations ->
                                        let declarationEntries = List.zip typeDefinitions rawTypeDeclarations

                                        let typeDeclarations =
                                            declarationEntries
                                            |> List.choose (fun (definition, declaration) ->
                                                if projectedTypeDefinitionIds.Contains definition.TypeId then
                                                    Some declaration
                                                else
                                                    None)

                                        let templateDefinitionIds =
                                            boundModule.TypeTemplates
                                            |> List.map (fun template -> template.Definition.TypeId)
                                            |> Set.ofList

                                        let closureTypeDeclarations =
                                            declarationEntries
                                            |> List.groupBy (snd >> _.DeclarationKey)
                                            |> List.map (fun (_, entries) ->
                                                entries
                                                |> List.tryFind (fun (definition, _) ->
                                                    templateDefinitionIds.Contains definition.TypeId)
                                                |> Option.defaultValue entries.Head
                                                |> snd)

                                        let aliasDeclarations =
                                            boundModule.TypeAliases
                                            |> List.filter (not << _.Imported)
                                            |> List.map (fun alias ->
                                                let declarationKey =
                                                    stable $"{prefix}/alias/{alias.Name}"
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid alias key")

                                                { DeclarationKey = declarationKey
                                                  ModuleKey =
                                                    stable prefix
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid module key")
                                                  Name = alias.Name
                                                  ConstructorParameters =
                                                    alias.Parameters
                                                    |> List.choose (fun parameter ->
                                                        match parameter.Kind with
                                                        | ConstructorKind arity ->
                                                            Some(typeKeys[parameter.TypeId], arity)
                                                        | _ -> None)
                                                  Shape =
                                                    TypeAliasDeclaration
                                                        { GenericParameters =
                                                            alias.Parameters
                                                            |> List.map (fun parameter ->
                                                                parameter.Name, typeKeys[parameter.TypeId])
                                                          TargetTypeKey =
                                                            resolveType alias.TargetTypeId
                                                            |> Result.defaultWith (fun problem ->
                                                                raise (InvalidOperationException $"{problem}")) }
                                                  Relations = []
                                                  GenericCapsule = None
                                                  CodeSymbol = None })

                                        let constantKey (constant: SemanticConstant) =
                                            match constant.OwnerTypeId with
                                            | Some owner ->
                                                resolveType owner
                                                |> Result.bind (fun key ->
                                                    stable $"{StableKey.value key}/member/{constant.Name}")
                                            | None -> stable $"{prefix}/const/{constant.Name}"

                                        let constantDeclarations =
                                            boundModule.Constants
                                            |> List.filter (not << _.Imported)
                                            |> List.map (fun constant ->
                                                resolveType constant.Value.Type
                                                |> Result.bind (fun typeKey ->
                                                    constContract constant.Value
                                                    |> Result.bind (fun value ->
                                                        constantKey constant
                                                        |> Result.map (fun key ->
                                                            { DeclarationKey = key
                                                              ModuleKey =
                                                                stable prefix
                                                                |> Result.defaultWith (fun _ ->
                                                                    invalidOp "invalid module key")
                                                              Name = constant.Name
                                                              ConstructorParameters = []
                                                              Shape = ConstantDeclaration(typeKey, value)
                                                              Relations = []
                                                              GenericCapsule = None
                                                              CodeSymbol = None }))))
                                            |> collect

                                        let takeFailureDispositions (parameterTypes: TypeId list) values =
                                            values
                                            |> List.map (fun (index, dispositions) ->
                                                dispositions
                                                |> List.map (function
                                                    | Returned -> Ok ReturnedContract
                                                    | Transferred typeId ->
                                                        resolveType typeId |> Result.map TransferredContract
                                                    | EnvironmentDischarged typeId ->
                                                        resolveType typeId
                                                        |> Result.map EnvironmentDischargedContract
                                                    | Discharged functionId ->
                                                        Map.tryFind functionId functionKeys
                                                        |> Option.map (DischargedContract >> Ok)
                                                        |> Option.defaultValue (
                                                            Error(
                                                                VerificationFailed
                                                                    "BKI224 unresolved take-failure discharge identity"
                                                            )
                                                        )
                                                    | Committed functionId ->
                                                        Map.tryFind functionId functionKeys
                                                        |> Option.map (CommittedContract >> Ok)
                                                        |> Option.defaultValue (
                                                            Error(
                                                                VerificationFailed
                                                                    "BKI224 unresolved take-failure commit identity"
                                                            )
                                                        )
                                                    | Invoked _ ->
                                                        resolveType parameterTypes[index]
                                                        |> Result.map InvokedContract)
                                                |> collect
                                                |> Result.map (fun values -> index, values))
                                            |> collect

                                        let valueDeclarations =
                                            projectedFunctions
                                            |> List.map (fun (function': BoundFunction) ->
                                                let genericTemplate =
                                                    boundModule.FunctionTemplates
                                                    |> List.tryFind (fun template ->
                                                        template.Function.FunctionId = function'.FunctionId)

                                                let genericParameters =
                                                    genericTemplate
                                                    |> Option.map (fun template ->
                                                        template.Parameters
                                                        |> List.map (fun parameter ->
                                                            parameter.Name, typeKeys[parameter.TypeId]))
                                                    |> Option.defaultValue []

                                                genericTemplate
                                                |> Option.map genericConstraints
                                                |> Option.defaultValue (Ok [])
                                                |> Result.bind (fun constraints ->
                                                    functionParameters function'.Parameters
                                                    |> Result.bind (fun parameters ->
                                                        resolveType function'.ResultType
                                                        |> Result.bind (fun resultType ->
                                                            (match function'.FailureType with
                                                             | None -> Ok None
                                                             | Some failure ->
                                                                 resolveType failure |> Result.map Some)
                                                            |> Result.bind (fun failure ->
                                                                takeFailureDispositions
                                                                    (function'.Parameters
                                                                     |> List.map (fun parameter ->
                                                                         parameter.Type))
                                                                    function'.TakeFailureDispositions
                                                                |> Result.map
                                                                    (fun takeFailureDispositions ->
                                                                        { DeclarationKey =
                                                                            functionKeys[function'.FunctionId]
                                                                          ModuleKey =
                                                                            stable prefix
                                                                            |> Result.defaultWith
                                                                                (fun _ ->
                                                                                    invalidOp
                                                                                        "invalid module key")
                                                                          Name = function'.Name
                                                                          ConstructorParameters =
                                                                            genericTemplate
                                                                            |> Option.map
                                                                                (fun template ->
                                                                                    template.Parameters
                                                                                    |> List.choose
                                                                                        (fun parameter ->
                                                                                            match
                                                                                                parameter.Kind
                                                                                            with
                                                                                            | ConstructorKind arity ->
                                                                                                Some(
                                                                                                    typeKeys[parameter.TypeId],
                                                                                                    arity
                                                                                                )
                                                                                            | _ -> None))
                                                                            |> Option.defaultValue []
                                                                          Shape =
                                                                            FunctionDeclaration
                                                                                { GenericParameters =
                                                                                    genericParameters
                                                                                  GenerativeParameter =
                                                                                    genericTemplate
                                                                                    |> Option.bind
                                                                                        _.GenerativeParameter
                                                                                    |> Option.map
                                                                                        (fun typeId ->
                                                                                            typeKeys[typeId])
                                                                                  Constraints =
                                                                                    constraints
                                                                                  IsCleanup =
                                                                                    function'.IsCleanup
                                                                                  HasReceiver =
                                                                                    function'.HasReceiver
                                                                                  Parameters = parameters
                                                                                  ResultType = resultType
                                                                                  FailureType = failure
                                                                                  Pure = function'.Pure
                                                                                  NoAlloc =
                                                                                    function'.NoAlloc
                                                                                  NonBlocking =
                                                                                    function'.NonBlocking
                                                                                  Effects =
                                                                                    effectContract
                                                                                        function'.Effects
                                                                                        function'.Blocking
                                                                                  MayPanic =
                                                                                    panicFunctions.Contains
                                                                                        function'.FunctionId
                                                                                  MayTrap =
                                                                                    trapFunctions.Contains
                                                                                        function'.FunctionId
                                                                                  ActualExecution =
                                                                                    executionContract
                                                                                        function'.ActualExecution
                                                                                  Execution =
                                                                                    executionContract
                                                                                        function'.PublishedExecution
                                                                                  EntersRuntimeHost =
                                                                                    function'.EntersRuntimeHost
                                                                                  CExported =
                                                                                    function'.CExported
                                                                                  Ffi = None
                                                                                  UnsafeCallerObligation =
                                                                                    function'.UnsafeCallerObligation
                                                                                  CompilerPrimitive =
                                                                                    function'.CompilerPrimitive
                                                                                  ConcurrencyPrimitive =
                                                                                    function'.ConcurrencyPrimitive
                                                                                  RuntimeLinkRole =
                                                                                    function'.RuntimeLinkRole
                                                                                  Accesses =
                                                                                    function'.AccessSummary
                                                                                    |> AccessSummary.accesses
                                                                                  LockOrder =
                                                                                    Map.tryFind
                                                                                        function'.FunctionId
                                                                                        lockOrder
                                                                                    |> Option.defaultValue
                                                                                        LockOrderSummary.empty
                                                                                  TakeFailureDispositions =
                                                                                    takeFailureDispositions }
                                                                          Relations =
                                                                            if
                                                                                RelationDescriptor.relations
                                                                                    function'.Relations
                                                                                |> List.isEmpty
                                                                            then
                                                                                []
                                                                            else
                                                                                [ relationHash
                                                                                      function'.Relations ]
                                                                          GenericCapsule =
                                                                            Map.tryFind
                                                                                function'.FunctionId
                                                                                genericCapsules
                                                                            |> Option.map _.Hash
                                                                          CodeSymbol =
                                                                            if function'.CExported then
                                                                                Some function'.Name
                                                                            elif
                                                                                Map.containsKey
                                                                                    function'.FunctionId
                                                                                    genericCapsules
                                                                            then
                                                                                None
                                                                            else
                                                                                Map.tryFind
                                                                                    function'.FunctionId
                                                                                    emittedSymbols }))))))
                                            |> collect

                                        let valueDeclarations =
                                            valueDeclarations
                                            |> Result.bind (fun functions ->
                                                constantDeclarations
                                                |> Result.map (fun constants -> functions @ constants))

                                        valueDeclarations
                                        |> Result.bind (fun valueDeclarations ->
                                            let interfaceDeclarations =
                                                boundModule.Interfaces
                                                |> List.filter (fun interface' ->
                                                    not (
                                                        externalDeclarationKeys.Contains
                                                            interfaceKeys[interface'.InterfaceId]
                                                    ))
                                                |> List.map (fun interface' ->
                                                    let associatedTypes =
                                                        interface'.AssociatedTypes
                                                        |> List.map (fun (name, typeId, defaultType) ->
                                                            resolveType typeId
                                                            |> Result.bind (fun typeKey ->
                                                                (match defaultType with
                                                                 | None -> Ok None
                                                                 | Some value ->
                                                                     resolveType value |> Result.map Some)
                                                                |> Result.map (fun defaultType ->
                                                                    name, typeKey, defaultType)))

                                                    let associatedConstructors =
                                                        interface'.AssociatedConstructors
                                                        |> List.map (fun (name, parameter, defaultType) ->
                                                            (match parameter.Kind with
                                                             | ConstructorKind arity -> Ok arity
                                                             | _ ->
                                                                 Error(
                                                                     VerificationFailed
                                                                         "BKI214 associated constructor has a concrete kind"
                                                                 ))
                                                            |> Result.bind (fun arity ->
                                                                (match defaultType with
                                                                 | None -> Ok None
                                                                 | Some value ->
                                                                     resolveType value |> Result.map Some)
                                                                |> Result.map (fun defaultType ->
                                                                    name,
                                                                    typeKeys[parameter.TypeId],
                                                                    arity,
                                                                    defaultType)))

                                                    let associatedConsts =
                                                        interface'.AssociatedConsts
                                                        |> List.map (fun (name, typeId, defaultValue) ->
                                                            resolveType typeId
                                                            |> Result.bind (fun typeKey ->
                                                                defaultValue
                                                                |> Option.map constContract
                                                                |> Option.defaultValue (
                                                                    Ok UnitConstantContract
                                                                )
                                                                |> Result.map (fun value ->
                                                                    name,
                                                                    typeKey,
                                                                    if defaultValue.IsSome then
                                                                        Some value
                                                                    else
                                                                        None)))

                                                    let associatedRelations =
                                                        interface'.AssociatedRelations
                                                        |> List.map (fun (name, relation) ->
                                                            match relation with
                                                            | ExactRelation descriptor ->
                                                                let hash = relationHash descriptor
                                                                Ok(name, hash)
                                                            | ForwardedRelation ->
                                                                Error(
                                                                    VerificationFailed
                                                                        "BKI214 forwarded relation must normalize before projection"
                                                                ))

                                                    let methods =
                                                        interface'.Methods
                                                        |> List.map (fun method' ->
                                                            [ 0 .. method'.ParameterNames.Length - 1 ]
                                                            |> List.map (fun index ->
                                                                resolveType method'.ParameterTypes[index]
                                                                |> Result.map (fun typeKey ->
                                                                    { Name = method'.ParameterNames[index]
                                                                      Role = method'.ParameterRoles[index]
                                                                      Mode = method'.ParameterModes[index]
                                                                      TypeKey = typeKey }))
                                                            |> collect
                                                            |> Result.bind (fun parameters ->
                                                                resolveType method'.ResultType
                                                                |> Result.bind (fun resultType ->
                                                                    (match method'.FailureType with
                                                                     | None -> Ok None
                                                                     | Some failure ->
                                                                         resolveType failure
                                                                         |> Result.map Some)
                                                                    |> Result.bind (fun failureType ->
                                                                        takeFailureDispositions
                                                                            method'.ParameterTypes
                                                                            method'.TakeFailureDispositions
                                                                        |> Result.map
                                                                            (fun takeFailureDispositions ->
                                                                                let relations =
                                                                                    if
                                                                                        RelationDescriptor.relations
                                                                                            method'.Relations
                                                                                        |> List.isEmpty
                                                                                    then
                                                                                        []
                                                                                    else
                                                                                        [ relationHash
                                                                                              method'.Relations ]

                                                                                { MemberKey =
                                                                                    functionKeys[method'.FunctionId]
                                                                                  Name = method'.Name
                                                                                  GenericParameters =
                                                                                    method'.GenericParameters
                                                                                    |> List.map
                                                                                        (fun parameter ->
                                                                                            parameter.Name,
                                                                                            typeKeys[parameter.TypeId])
                                                                                  HasReceiver =
                                                                                    method'.HasReceiver
                                                                                  Parameters = parameters
                                                                                  ResultType = resultType
                                                                                  FailureType =
                                                                                    failureType
                                                                                  TakeFailureDispositions =
                                                                                    takeFailureDispositions
                                                                                  Pure = method'.Pure
                                                                                  NoAlloc =
                                                                                    method'.NoAlloc
                                                                                  NonBlocking =
                                                                                    method'.NonBlocking
                                                                                  Effects =
                                                                                    effectContract
                                                                                        method'.Effects
                                                                                        method'.Blocking
                                                                                  NoPanic =
                                                                                    method'.NoPanic
                                                                                  NoTrap = method'.NoTrap
                                                                                  Execution =
                                                                                    executionContract
                                                                                        method'.Execution
                                                                                  EntersRuntimeHost =
                                                                                    method'.EntersRuntimeHost
                                                                                  Relations = relations
                                                                                  Accesses =
                                                                                    AccessSummary.accesses
                                                                                        method'.AccessSummary
                                                                                  RelationApplications =
                                                                                    method'.RelationApplications
                                                                                    |> List.map
                                                                                        (fun application ->
                                                                                            { Name =
                                                                                                application.Name
                                                                                              Target =
                                                                                                application.Target
                                                                                              Source =
                                                                                                application.Source }) })))))

                                                    associatedTypes
                                                    |> collect
                                                    |> Result.bind (fun associatedTypes ->
                                                        associatedConstructors
                                                        |> collect
                                                        |> Result.bind (fun associatedConstructors ->
                                                            associatedConsts
                                                            |> collect
                                                            |> Result.bind (fun associatedConsts ->
                                                                associatedRelations
                                                                |> collect
                                                                |> Result.bind (fun associatedRelations ->
                                                                    methods
                                                                    |> collect
                                                                    |> Result.bind (fun methods ->
                                                                        interface'.Constraints
                                                                        |> List.map (fun constraint' ->
                                                                            resolveType
                                                                                constraint'.Subject
                                                                            |> Result.bind
                                                                                (fun subject ->
                                                                                    match
                                                                                        Map.tryFind
                                                                                            constraint'.InterfaceId
                                                                                            interfaceKeys
                                                                                    with
                                                                                    | None ->
                                                                                        Error(
                                                                                            VerificationFailed
                                                                                                "BKI212 interface constraint has no stable owner"
                                                                                        )
                                                                                    | Some interfaceKey ->
                                                                                        constraint'.Arguments
                                                                                        |> List.map
                                                                                            resolveType
                                                                                        |> collect
                                                                                        |> Result.map
                                                                                            (fun
                                                                                                arguments ->
                                                                                                { SubjectTypeKey =
                                                                                                    subject
                                                                                                  InterfaceKey =
                                                                                                    interfaceKey
                                                                                                  ArgumentTypeKeys =
                                                                                                    arguments })))
                                                                        |> collect
                                                                        |> Result.map
                                                                            (fun constraints ->
                                                                                { DeclarationKey =
                                                                                    interfaceKeys[interface'.InterfaceId]
                                                                                  ModuleKey =
                                                                                    stable prefix
                                                                                    |> Result.defaultWith
                                                                                        (fun _ ->
                                                                                            invalidOp
                                                                                                "invalid module key")
                                                                                  Name = interface'.Name
                                                                                  ConstructorParameters =
                                                                                    [ match
                                                                                          interface'.SelfKind
                                                                                      with
                                                                                      | ConstructorKind arity ->
                                                                                          yield
                                                                                              typeKeys[interface'.SelfTypeId],
                                                                                              arity
                                                                                      | _ -> ()
                                                                                      for parameter in
                                                                                          interface'.Parameters do
                                                                                          match
                                                                                              parameter.Kind
                                                                                          with
                                                                                          | ConstructorKind arity ->
                                                                                              yield
                                                                                                  typeKeys[parameter.TypeId],
                                                                                                  arity
                                                                                          | _ -> ()
                                                                                      for _,
                                                                                          parameter,
                                                                                          _ in
                                                                                          interface'.AssociatedConstructors do
                                                                                          match
                                                                                              parameter.Kind
                                                                                          with
                                                                                          | ConstructorKind arity ->
                                                                                              yield
                                                                                                  typeKeys[parameter.TypeId],
                                                                                                  arity
                                                                                          | _ -> () ]
                                                                                  Shape =
                                                                                    InterfaceDeclaration
                                                                                        { SelfTypeKey =
                                                                                            typeKeys[interface'.SelfTypeId]
                                                                                          DefaultNoop =
                                                                                            interface'.DefaultNoop
                                                                                          GenericParameters =
                                                                                            interface'.Parameters
                                                                                            |> List.map
                                                                                                (fun
                                                                                                    parameter ->
                                                                                                    parameter.Name,
                                                                                                    typeKeys[parameter.TypeId])
                                                                                          Constraints =
                                                                                            constraints
                                                                                          AssociatedTypes =
                                                                                            associatedTypes
                                                                                          AssociatedConstructors =
                                                                                            associatedConstructors
                                                                                          AssociatedConsts =
                                                                                            associatedConsts
                                                                                          AssociatedRelations =
                                                                                            associatedRelations
                                                                                          Methods =
                                                                                            methods }
                                                                                  Relations =
                                                                                    ((associatedRelations
                                                                                      |> List.map snd)
                                                                                     @ (methods
                                                                                        |> List.collect
                                                                                            _.Relations))
                                                                                    |> List.distinct
                                                                                    |> List.sort
                                                                                  GenericCapsule = None
                                                                                  CodeSymbol = None })))))))
                                                |> collect

                                            interfaceDeclarations
                                            |> Result.bind (fun interfaceDeclarations ->
                                                boundModule.Conformances
                                                |> List.map (fun (conformance: SemanticConformance) ->
                                                    match
                                                        Map.tryFind conformance.InterfaceId interfaceKeys
                                                    with
                                                    | None ->
                                                        Error(
                                                            VerificationFailed
                                                                "BKI212 conformance interface has no stable owner"
                                                        )
                                                    | Some interfaceKey ->
                                                        resolveType conformance.TargetTypeId
                                                        |> Result.bind (fun target ->
                                                            let associatedTypes =
                                                                conformance.AssociatedTypes
                                                                |> List.map (fun (name, typeId) ->
                                                                    resolveType typeId
                                                                    |> Result.map (fun typeKey ->
                                                                        name,
                                                                        AssociatedTypeContract typeKey))

                                                            let associatedRelations =
                                                                conformance.AssociatedRelations
                                                                |> List.map (fun (name, value) ->
                                                                    match value with
                                                                    | ExactRelation descriptor ->
                                                                        Ok(
                                                                            name,
                                                                            AssociatedRelationContract(
                                                                                relationHash descriptor
                                                                            )
                                                                        )
                                                                    | ForwardedRelation ->
                                                                        Error(
                                                                            VerificationFailed
                                                                                "BKI214 forwarded relation must normalize before projection"
                                                                        ))

                                                            let associatedConstructors =
                                                                conformance.AssociatedConstructors
                                                                |> List.map (fun (name, typeId) ->
                                                                    resolveType typeId
                                                                    |> Result.bind (fun typeKey ->
                                                                        boundModule.Interfaces
                                                                        |> List.find (
                                                                            _.InterfaceId
                                                                            >> (=) conformance.InterfaceId
                                                                        )
                                                                        |> _.AssociatedConstructors
                                                                        |> List.tryFind
                                                                            (fun (candidate, _, _) ->
                                                                                candidate = name)
                                                                        |> Option.bind
                                                                            (fun (_, parameter, _) ->
                                                                                match parameter.Kind with
                                                                                | ConstructorKind arity ->
                                                                                    Some arity
                                                                                | _ -> None)
                                                                        |> Option.map (fun arity ->
                                                                            name,
                                                                            AssociatedConstructorContract(
                                                                                arity,
                                                                                typeKey
                                                                            ))
                                                                        |> Option.map Ok
                                                                        |> Option.defaultValue (
                                                                            Error(
                                                                                VerificationFailed
                                                                                    "BKI214 associated constructor arity is unavailable"
                                                                            )
                                                                        )))

                                                            let associatedConsts =
                                                                conformance.AssociatedConsts
                                                                |> List.map (fun (name, value) ->
                                                                    constContract value
                                                                    |> Result.map (fun value ->
                                                                        name,
                                                                        AssociatedConstContract value))

                                                            associatedTypes
                                                            @ associatedConstructors
                                                            @ associatedRelations
                                                            @ associatedConsts
                                                            |> collect
                                                            |> Result.bind (fun associated ->
                                                                conformance.MethodBindings
                                                                |> List.map (fun (contract, bound) ->
                                                                    match
                                                                        Map.tryFind contract functionKeys,
                                                                        Map.tryFind bound functionKeys
                                                                    with
                                                                    | Some contract, Some bound ->
                                                                        Ok(contract, bound)
                                                                    | _ ->
                                                                        Error(
                                                                            VerificationFailed
                                                                                "BKI224 unresolved conformance member identity"
                                                                        ))
                                                                |> collect
                                                                |> Result.map (fun members ->
                                                                    { ConformanceKey =
                                                                        conformanceKeys[conformance.ConformanceId]
                                                                      ParentConformanceKey =
                                                                        conformance.ParentConformanceId
                                                                        |> Option.map (fun parent ->
                                                                            conformanceKeys[parent])
                                                                      GenericParameters =
                                                                        conformance.Parameters
                                                                        |> List.map (fun parameter ->
                                                                            typeKeys[parameter.TypeId])
                                                                      ConstructorParameters =
                                                                        conformance.Parameters
                                                                        |> List.choose (fun parameter ->
                                                                            match parameter.Kind with
                                                                            | ConstructorKind arity ->
                                                                                Some(
                                                                                    typeKeys[parameter.TypeId],
                                                                                    arity
                                                                                )
                                                                            | _ -> None)
                                                                      TargetTypeKey = target
                                                                      Constraints =
                                                                        conformance.Constraints
                                                                        |> List.map (fun value ->
                                                                            { SubjectTypeKey =
                                                                                typeKeys[value.Subject]
                                                                              InterfaceKey =
                                                                                interfaceKeys[value.InterfaceId]
                                                                              ArgumentTypeKeys =
                                                                                value.Arguments
                                                                                |> List.map
                                                                                    (fun typeId ->
                                                                                        typeKeys[typeId]) })
                                                                      InterfaceKey = interfaceKey
                                                                      InterfaceArguments =
                                                                        conformance.InterfaceArguments
                                                                        |> List.map (fun typeId ->
                                                                            typeKeys[typeId])
                                                                      AssociatedItems = associated
                                                                      MemberBindings = members }))))
                                                |> collect
                                                |> Result.bind (fun conformances ->
                                                    let typeApplicationContracts =
                                                        boundModule.TypeApplications
                                                        |> List.map
                                                            (fun (application: SemanticTypeApplication) ->
                                                                resolveType application.TypeId
                                                                |> Result.bind (fun typeKey ->
                                                                    resolveType application.TemplateTypeId
                                                                    |> Result.bind (fun templateKey ->
                                                                        application.Arguments
                                                                        |> List.map resolveType
                                                                        |> collect
                                                                        |> Result.map
                                                                            (fun argumentKeys ->
                                                                                { TypeKey = typeKey
                                                                                  TemplateKey =
                                                                                    templateKey
                                                                                  ArgumentKeys =
                                                                                    argumentKeys
                                                                                  HoleIndexes = [] }))))

                                                    let typeConstructorContracts =
                                                        boundModule.TypeConstructors
                                                        |> List.map
                                                            (fun (constructor: SemanticTypeConstructor) ->
                                                                resolveType constructor.TypeId
                                                                |> Result.bind (fun typeKey ->
                                                                    resolveType constructor.TemplateTypeId
                                                                    |> Result.bind (fun templateKey ->
                                                                        constructor.Arguments
                                                                        |> List.choose id
                                                                        |> List.map resolveType
                                                                        |> collect
                                                                        |> Result.map
                                                                            (fun argumentKeys ->
                                                                                { TypeKey = typeKey
                                                                                  TemplateKey =
                                                                                    templateKey
                                                                                  ArgumentKeys =
                                                                                    argumentKeys
                                                                                  HoleIndexes =
                                                                                    constructor.Arguments
                                                                                    |> List.indexed
                                                                                    |> List.choose
                                                                                        (fun
                                                                                            (index, value) ->
                                                                                            if
                                                                                                value.IsNone
                                                                                            then
                                                                                                Some
                                                                                                    index
                                                                                            else
                                                                                                None) }))))

                                                    typeApplicationContracts @ typeConstructorContracts
                                                    |> collect
                                                    |> Result.bind (fun typeApplications ->
                                                        boundModule.FixedArrays
                                                        |> List.map (fun array ->
                                                            resolveType array.TypeId
                                                            |> Result.bind (fun typeKey ->
                                                                resolveType array.ElementTypeId
                                                                |> Result.map (fun elementTypeKey ->
                                                                    { TypeKey = typeKey
                                                                      ElementTypeKey = elementTypeKey
                                                                      Length = array.Length })))
                                                        |> collect
                                                        |> Result.map (fun fixedArrays ->
                                                            typeApplications, fixedArrays))
                                                    |> Result.bind (fun (typeApplications, fixedArrays) ->
                                                        let mutable projectionProblem = None

                                                        let canonicalBy key description values =
                                                            values
                                                            |> List.groupBy key
                                                            |> List.map (fun (_, copies) ->
                                                                if
                                                                    copies |> List.forall ((=) copies.Head)
                                                                then
                                                                    copies.Head
                                                                else
                                                                    projectionProblem <-
                                                                        Some(
                                                                            VerificationFailed
                                                                                $"BKI217 {description} disagree on a shared semantic identity"
                                                                        )

                                                                    copies.Head)

                                                        let typeApplications =
                                                            externalTypeApplications @ typeApplications
                                                            |> canonicalBy _.TypeKey "type applications"

                                                        let fixedArrays =
                                                            fixedArrays |> List.distinctBy _.TypeKey

                                                        let expandedApplications =
                                                            ResizeArray(typeApplications)

                                                        let expandedFixedArrays = ResizeArray(fixedArrays)

                                                        let applicationsByKey =
                                                            Dictionary<StableKey, TypeApplicationContract>(
                                                                typeApplications
                                                                |> Seq.map (fun application ->
                                                                    KeyValuePair(
                                                                        application.TypeKey,
                                                                        application
                                                                    ))
                                                            )

                                                        let applicationsByShape =
                                                            Dictionary<StableKey * StableKey list, StableKey>(
                                                                typeApplications
                                                                |> Seq.map (fun application ->
                                                                    KeyValuePair(
                                                                        (application.TemplateKey,
                                                                         application.ArgumentKeys),
                                                                        application.TypeKey
                                                                    ))
                                                            )

                                                        let fixedArraysByKey =
                                                            Dictionary<StableKey, FixedArrayContract>(
                                                                fixedArrays
                                                                |> Seq.map (fun array ->
                                                                    KeyValuePair(array.TypeKey, array))
                                                            )

                                                        let fixedArraysByShape =
                                                            Dictionary<StableKey * uint64, StableKey>(
                                                                fixedArrays
                                                                |> Seq.map (fun array ->
                                                                    KeyValuePair(
                                                                        (array.ElementTypeKey, array.Length),
                                                                        array.TypeKey
                                                                    ))
                                                            )

                                                        let pendingApplications = Queue(typeApplications)

                                                        let substituteApplication substitution root =
                                                            let resolved =
                                                                Dictionary<StableKey, StableKey>()

                                                            let active = HashSet<StableKey>()
                                                            let pending = Stack<StableKey * bool>()
                                                            pending.Push(root, false)

                                                            let value key =
                                                                match resolved.TryGetValue key with
                                                                | true, replacement -> replacement
                                                                | false, _ -> key

                                                            while pending.Count > 0 do
                                                                let key, expanded = pending.Pop()

                                                                match Map.tryFind key substitution with
                                                                | Some replacement ->
                                                                    resolved[key] <- replacement
                                                                | None when resolved.ContainsKey key -> ()
                                                                | None when expanded ->
                                                                    active.Remove key |> ignore

                                                                    match
                                                                        applicationsByKey.TryGetValue key,
                                                                        fixedArraysByKey.TryGetValue key
                                                                    with
                                                                    | (false, _), (false, _) ->
                                                                        resolved[key] <- key
                                                                    | (false, _), (true, array) ->
                                                                        let element =
                                                                            value array.ElementTypeKey

                                                                        match
                                                                            fixedArraysByShape.TryGetValue(
                                                                                (element, array.Length)
                                                                            )
                                                                        with
                                                                        | true, existing ->
                                                                            resolved[key] <- existing
                                                                        | false, _ ->
                                                                            let typeKey =
                                                                                fixedArrayKey
                                                                                    element
                                                                                    array.Length

                                                                            let concrete =
                                                                                { TypeKey = typeKey
                                                                                  ElementTypeKey = element
                                                                                  Length = array.Length }

                                                                            fixedArraysByKey[typeKey] <-
                                                                                concrete

                                                                            fixedArraysByShape[(element,
                                                                                                array.Length)] <-
                                                                                typeKey

                                                                            expandedFixedArrays.Add concrete
                                                                            resolved[key] <- typeKey
                                                                    | (true, application), _ ->
                                                                        let arguments =
                                                                            application.ArgumentKeys
                                                                            |> List.map value

                                                                        match
                                                                            applicationsByShape.TryGetValue(
                                                                                (application.TemplateKey,
                                                                                 arguments)
                                                                            )
                                                                        with
                                                                        | true, existing ->
                                                                            resolved[key] <- existing
                                                                        | false, _ ->
                                                                            let typeKey =
                                                                                typeApplicationKey
                                                                                    application.TemplateKey
                                                                                    arguments

                                                                            let concrete =
                                                                                { TypeKey = typeKey
                                                                                  TemplateKey =
                                                                                    application.TemplateKey
                                                                                  ArgumentKeys = arguments
                                                                                  HoleIndexes = [] }

                                                                            applicationsByKey[typeKey] <-
                                                                                concrete

                                                                            applicationsByShape[(application.TemplateKey,
                                                                                                 arguments)] <-
                                                                                typeKey

                                                                            expandedApplications.Add
                                                                                concrete

                                                                            pendingApplications.Enqueue
                                                                                concrete

                                                                            resolved[key] <- typeKey
                                                                | None when active.Add key ->
                                                                    pending.Push(key, true)

                                                                    match
                                                                        applicationsByKey.TryGetValue key,
                                                                        fixedArraysByKey.TryGetValue key
                                                                    with
                                                                    | (true, application), _ ->
                                                                        application.ArgumentKeys
                                                                        |> List.rev
                                                                        |> List.iter (fun dependency ->
                                                                            pending.Push(dependency, false))
                                                                    | (false, _), (true, array) ->
                                                                        pending.Push(
                                                                            array.ElementTypeKey,
                                                                            false
                                                                        )
                                                                    | _ -> ()
                                                                | None -> resolved[key] <- key

                                                            value root

                                                        while pendingApplications.Count > 0 do
                                                            let application = pendingApplications.Dequeue()

                                                            typeDeclarations
                                                            |> List.tryFind (fun declaration ->
                                                                declaration.DeclarationKey = application.TemplateKey)
                                                            |> Option.iter (fun declaration ->
                                                                match declaration.Shape with
                                                                | TypeDeclaration shape when
                                                                    shape.GenericParameters.Length = application.ArgumentKeys.Length
                                                                    ->
                                                                    let substitution =
                                                                        List.zip
                                                                            (shape.GenericParameters
                                                                             |> List.map snd)
                                                                            application.ArgumentKeys
                                                                        |> Map.ofList

                                                                    [ yield!
                                                                          shape.Fields
                                                                          |> List.map _.TypeKey
                                                                      yield!
                                                                          shape.Cases
                                                                          |> List.collect (fun case' ->
                                                                              case'.Fields
                                                                              |> List.map _.TypeKey) ]
                                                                    |> List.iter (
                                                                        substituteApplication substitution
                                                                        >> ignore
                                                                    )
                                                                | _ -> ())

                                                        let valueDeclarations =
                                                            valueDeclarations
                                                            |> List.map (fun declaration ->
                                                                match declaration.Shape with
                                                                | FunctionDeclaration shape ->
                                                                    typeApplications
                                                                    |> List.tryPick (fun application ->
                                                                        let prefix =
                                                                            StableKey.value
                                                                                application.TypeKey
                                                                            + "/member/"

                                                                        if
                                                                            (StableKey.value
                                                                                declaration.DeclarationKey)
                                                                                .StartsWith(
                                                                                    prefix,
                                                                                    StringComparison.Ordinal
                                                                                )
                                                                        then
                                                                            typeDeclarations
                                                                            |> List.tryPick
                                                                                (fun template ->
                                                                                    match
                                                                                        template.Shape
                                                                                    with
                                                                                    | TypeDeclaration type' when
                                                                                        template.DeclarationKey = application.TemplateKey
                                                                                        && type'.GenericParameters.Length = application.ArgumentKeys.Length
                                                                                        ->
                                                                                        Some(
                                                                                            List.zip
                                                                                                (type'.GenericParameters
                                                                                                 |> List.map
                                                                                                     snd)
                                                                                                application.ArgumentKeys
                                                                                            |> Map.ofList
                                                                                        )
                                                                                    | _ -> None)
                                                                        else
                                                                            None)
                                                                    |> Option.map (fun substitution ->
                                                                        let replace =
                                                                            substituteApplication
                                                                                substitution

                                                                        { declaration with
                                                                            Shape =
                                                                                FunctionDeclaration
                                                                                    { shape with
                                                                                        Parameters =
                                                                                            shape.Parameters
                                                                                            |> List.map
                                                                                                (fun
                                                                                                    parameter ->
                                                                                                    { parameter with
                                                                                                        TypeKey =
                                                                                                            replace
                                                                                                                parameter.TypeKey })
                                                                                        ResultType =
                                                                                            replace
                                                                                                shape.ResultType
                                                                                        FailureType =
                                                                                            shape.FailureType
                                                                                            |> Option.map
                                                                                                replace
                                                                                        Constraints =
                                                                                            shape.Constraints
                                                                                            |> List.map
                                                                                                (fun
                                                                                                    constraint' ->
                                                                                                    { constraint' with
                                                                                                        SubjectTypeKey =
                                                                                                            replace
                                                                                                                constraint'.SubjectTypeKey
                                                                                                        ArgumentTypeKeys =
                                                                                                            constraint'.ArgumentTypeKeys
                                                                                                            |> List.map
                                                                                                                replace }) } })
                                                                    |> Option.defaultValue declaration
                                                                | _ -> declaration)

                                                        let typeApplications =
                                                            expandedApplications
                                                            |> Seq.distinctBy _.TypeKey
                                                            |> Seq.toList

                                                        let fixedArrays =
                                                            expandedFixedArrays
                                                            |> Seq.distinctBy _.TypeKey
                                                            |> Seq.toList

                                                        let ffiDeclarations =
                                                            boundModule.ImportedFunctions
                                                            |> List.filter (fun function' ->
                                                                function'.Ffi.IsSome
                                                                && function'.DeclarationKey.StartsWith(
                                                                    $"ffi/{boundModule.Name}/",
                                                                    StringComparison.Ordinal
                                                                ))
                                                            |> List.map (fun function' ->
                                                                List.zip
                                                                    function'.ParameterNames
                                                                    (List.zip3
                                                                        function'.ParameterRoles
                                                                        function'.ParameterModes
                                                                        function'.ParameterTypes)
                                                                |> List.map
                                                                    (fun (name, (role, mode, typeId)) ->
                                                                        resolveType typeId
                                                                        |> Result.map (fun typeKey ->
                                                                            { Name = name
                                                                              Role = role
                                                                              Mode = mode
                                                                              TypeKey = typeKey }))
                                                                |> collect
                                                                |> Result.bind (fun parameters ->
                                                                    resolveType function'.ResultType
                                                                    |> Result.map (fun resultType ->
                                                                        { DeclarationKey =
                                                                            functionKeys[function'.FunctionId]
                                                                          ModuleKey =
                                                                            stable prefix
                                                                            |> Result.defaultWith
                                                                                (fun _ ->
                                                                                    invalidOp
                                                                                        "invalid module key")
                                                                          Name = function'.Name
                                                                          ConstructorParameters = []
                                                                          Shape =
                                                                            FunctionDeclaration
                                                                                { GenericParameters = []
                                                                                  GenerativeParameter =
                                                                                    None
                                                                                  Constraints = []
                                                                                  IsCleanup = false
                                                                                  HasReceiver = false
                                                                                  Parameters = parameters
                                                                                  ResultType = resultType
                                                                                  FailureType = None
                                                                                  Pure = false
                                                                                  NoAlloc =
                                                                                    function'.NoAlloc
                                                                                  NonBlocking =
                                                                                    function'.NonBlocking
                                                                                  Effects =
                                                                                    effectContract
                                                                                        function'.Effects
                                                                                        function'.Blocking
                                                                                  MayPanic = false
                                                                                  MayTrap = false
                                                                                  ActualExecution =
                                                                                    DirectContract
                                                                                  Execution =
                                                                                    DirectContract
                                                                                  EntersRuntimeHost =
                                                                                    function'.EntersRuntimeHost
                                                                                  CExported = false
                                                                                  Ffi = function'.Ffi
                                                                                  UnsafeCallerObligation =
                                                                                    function'.UnsafeCallerObligation
                                                                                  CompilerPrimitive =
                                                                                    None
                                                                                  ConcurrencyPrimitive =
                                                                                    None
                                                                                  RuntimeLinkRole = None
                                                                                  Accesses =
                                                                                    function'.AccessSummary
                                                                                    |> AccessSummary.accesses
                                                                                  LockOrder =
                                                                                    function'.LockOrder
                                                                                  TakeFailureDispositions =
                                                                                    [] }
                                                                          Relations = []
                                                                          GenericCapsule = None
                                                                          CodeSymbol =
                                                                            Some function'.LinkName })))
                                                            |> collect
                                                            |> Result.defaultWith (fun problem ->
                                                                raise (
                                                                    InvalidOperationException $"{problem}"
                                                                ))

                                                        let exportedKeys =
                                                            [ yield!
                                                                  boundModule.Constants
                                                                  |> List.filter (fun value ->
                                                                      value.Exported && not value.Imported)
                                                                  |> List.map (fun value ->
                                                                      constantKey value
                                                                      |> Result.defaultWith (fun _ ->
                                                                          invalidOp "invalid constant key"))
                                                              yield!
                                                                  typeDefinitions
                                                                  |> List.filter _.Exported
                                                                  |> List.map (fun definition ->
                                                                      typeKeys[definition.TypeId])
                                                              yield!
                                                                  boundModule.TypeAliases
                                                                  |> List.filter _.Exported
                                                                  |> List.map (fun alias ->
                                                                      stable $"{prefix}/alias/{alias.Name}"
                                                                      |> Result.defaultWith (fun _ ->
                                                                          invalidOp "invalid alias key"))
                                                              yield!
                                                                  projectedFunctions
                                                                  |> List.filter _.Exported
                                                                  |> List.map (fun function' ->
                                                                      functionKeys[function'.FunctionId])
                                                              yield!
                                                                  ffiDeclarations
                                                                  |> List.map _.DeclarationKey
                                                              yield!
                                                                  boundModule.Interfaces
                                                                  |> List.filter _.Exported
                                                                  |> List.map (fun interface' ->
                                                                      interfaceKeys[interface'.InterfaceId]) ]
                                                            |> List.filter (
                                                                externalDeclarationKeys.Contains >> not
                                                            )
                                                            |> Set.ofList

                                                        let availableTypeApplications =
                                                            externalTypeApplications
                                                            @ (externalGenerics
                                                               |> List.collect _.PrivateTypeApplications)
                                                            @ typeApplications
                                                            |> canonicalBy _.TypeKey "type applications"

                                                        let templateArities =
                                                            availableTypeApplications
                                                            |> List.groupBy _.TemplateKey
                                                            |> List.map (fun (key, applications) ->
                                                                let arities =
                                                                    applications
                                                                    |> List.map (fun application ->
                                                                        application.ArgumentKeys.Length
                                                                        + application.HoleIndexes.Length)
                                                                    |> List.distinct

                                                                arities
                                                                |> function
                                                                    | [ arity ] -> key, arity
                                                                    | _ ->
                                                                        projectionProblem <-
                                                                            Some(
                                                                                VerificationFailed
                                                                                    "BKI217 type applications disagree on template arity"
                                                                            )

                                                                        key, arities.Head)
                                                            |> Map.ofList

                                                        let templateDeclarationArities =
                                                            declarationEntries
                                                            |> List.choose
                                                                (fun (definition, declaration) ->
                                                                    if
                                                                        templateDefinitionIds.Contains
                                                                            definition.TypeId
                                                                    then
                                                                        Some(
                                                                            declaration.DeclarationKey,
                                                                            declaration
                                                                        )
                                                                    else
                                                                        None)
                                                            |> List.groupBy fst
                                                            |> List.map (fun (key, entries) ->
                                                                let arities =
                                                                    entries
                                                                    |> List.choose
                                                                        (fun (_, declaration) ->
                                                                            match declaration.Shape with
                                                                            | TypeDeclaration type' ->
                                                                                Some
                                                                                    type'.GenericParameters.Length
                                                                            | _ -> None)
                                                                    |> List.distinct

                                                                match arities with
                                                                | [ arity ] -> key, arity
                                                                | _ ->
                                                                    projectionProblem <-
                                                                        Some(
                                                                            VerificationFailed
                                                                                "BKI217 type template declarations disagree on arity"
                                                                        )

                                                                    key,
                                                                    arities
                                                                    |> List.tryHead
                                                                    |> Option.defaultValue 0)
                                                            |> Map.ofList

                                                        let allDeclarations =
                                                            externalDeclarations
                                                            @ (externalGenerics
                                                               |> List.collect _.PrivateDeclarations)
                                                            @ (resolvedStructuralDeclarations.Values
                                                               |> Seq.toList)
                                                            @ closureTypeDeclarations
                                                            @ aliasDeclarations
                                                            @ valueDeclarations
                                                            @ ffiDeclarations
                                                            @ interfaceDeclarations
                                                            |> List.groupBy _.DeclarationKey
                                                            |> List.map (fun (key, candidates) ->
                                                                let expectedArity =
                                                                    Map.tryFind key templateArities
                                                                    |> Option.orElseWith (fun () ->
                                                                        Map.tryFind
                                                                            key
                                                                            templateDeclarationArities)

                                                                let exact =
                                                                    match expectedArity with
                                                                    | Some arity ->
                                                                        candidates
                                                                        |> List.filter (fun declaration ->
                                                                            match declaration.Shape with
                                                                            | TypeDeclaration type' ->
                                                                                type'.GenericParameters.Length = arity
                                                                            | _ -> false)
                                                                    | None -> candidates

                                                                match exact with
                                                                | [] ->
                                                                    projectionProblem <-
                                                                        Some(
                                                                            VerificationFailed
                                                                                $"BKI201 no exact declaration matches template arity for '{StableKey.value key}'"
                                                                        )

                                                                    candidates.Head
                                                                | copies ->
                                                                    let semanticShape declaration =
                                                                        declaration.ModuleKey,
                                                                        declaration.Name,
                                                                        declaration.ConstructorParameters,
                                                                        declaration.Shape,
                                                                        declaration.Relations

                                                                    let semanticCopies =
                                                                        copies
                                                                        |> List.distinctBy semanticShape

                                                                    if semanticCopies.Length > 1 then
                                                                        projectionProblem <-
                                                                            Some(
                                                                                VerificationFailed
                                                                                    $"BKI217 declaration shapes for '{StableKey.value key}' disagree on a shared semantic identity"
                                                                            )

                                                                    let capsules =
                                                                        copies
                                                                        |> List.choose _.GenericCapsule
                                                                        |> List.distinct

                                                                    let symbols =
                                                                        copies
                                                                        |> List.choose _.CodeSymbol
                                                                        |> List.distinct

                                                                    if
                                                                        capsules.Length > 1
                                                                        || symbols.Length > 1
                                                                    then
                                                                        projectionProblem <-
                                                                            Some(
                                                                                VerificationFailed
                                                                                    $"BKI217 declaration enrichments for '{StableKey.value key}' disagree"
                                                                            )

                                                                    { semanticCopies.Head with
                                                                        GenericCapsule =
                                                                            capsules |> List.tryHead
                                                                        CodeSymbol =
                                                                            symbols |> List.tryHead })

                                                        let generativeDomainKeys =
                                                            [ yield!
                                                                  boundModule.FunctionApplications
                                                                  |> List.choose _.GenerativeDomain
                                                                  |> List.map (fun domain ->
                                                                      typeKeys[domain])
                                                              yield!
                                                                  externalGenerics
                                                                  |> List.collect _.Applications
                                                                  |> List.choose _.GenerativeDomain ]
                                                            |> Set.ofList

                                                        // A generative template marker is a declared type variable in the
                                                        // public signature. Only domains minted by applications are private;
                                                        // treating the marker itself as a private domain removes the scoped
                                                        // carrier type needed to authenticate the call.
                                                        let generativeTemplateMarkers =
                                                            allDeclarations
                                                            |> List.choose (fun declaration ->
                                                                match declaration.Shape with
                                                                | FunctionDeclaration function' ->
                                                                    function'.GenerativeParameter
                                                                | _ -> None)
                                                            |> Set.ofList

                                                        let privateGenerativeDomainKeys =
                                                            Set.difference
                                                                generativeDomainKeys
                                                                generativeTemplateMarkers

                                                        let structuralTypeReferences =
                                                            typeKeys
                                                            |> Seq.choose (fun pair ->
                                                                let typeId = pair.Key
                                                                let key = pair.Value

                                                                match
                                                                    Map.tryFind typeId callableTypes,
                                                                    Map.tryFind typeId foreignFunctionTypes,
                                                                    Map.tryFind typeId tupleTypes
                                                                with
                                                                | Some contract, _, _ ->
                                                                    Some(
                                                                        key,
                                                                        contract.ParameterTypes
                                                                        @ [ contract.ResultType ]
                                                                        @ Option.toList
                                                                            contract.FailureType
                                                                        |> List.map (fun referenced ->
                                                                            typeKeys[referenced])
                                                                    )
                                                                | None, Some(_, parameters, result), _ ->
                                                                    Some(
                                                                        key,
                                                                        result :: parameters
                                                                        |> List.map (fun referenced ->
                                                                            typeKeys[referenced])
                                                                    )
                                                                | None, None, Some elements ->
                                                                    Some(
                                                                        key,
                                                                        elements
                                                                        |> List.map (fun referenced ->
                                                                            typeKeys[referenced])
                                                                    )
                                                                | _ -> None)
                                                            |> Map.ofSeq

                                                        let declarationsByKey =
                                                            allDeclarations
                                                            |> List.map (fun declaration ->
                                                                declaration.DeclarationKey, declaration)
                                                            |> Map.ofList

                                                        let typeReferences key =
                                                            match
                                                                applicationsByKey.TryGetValue key,
                                                                fixedArraysByKey.TryGetValue key
                                                            with
                                                            | (true, application), _ ->
                                                                application.TemplateKey
                                                                :: application.ArgumentKeys
                                                            | (false, _), (true, array) ->
                                                                [ array.ElementTypeKey ]
                                                            | _ ->
                                                                let structural =
                                                                    Map.tryFind key structuralTypeReferences
                                                                    |> Option.defaultValue []

                                                                match Map.tryFind key declarationsByKey with
                                                                | Some { Shape = TypeDeclaration shape } ->
                                                                    let kind =
                                                                        match shape.Kind with
                                                                        | OpaqueContract payload ->
                                                                            [ payload ]
                                                                        | CFunctionPointerContract(_,
                                                                                                   parameters,
                                                                                                   result) ->
                                                                            result :: parameters
                                                                        | CallableTypeContract(_,
                                                                                               _,
                                                                                               _,
                                                                                               _,
                                                                                               _,
                                                                                               _,
                                                                                               _,
                                                                                               _,
                                                                                               _,
                                                                                               parameters,
                                                                                               result,
                                                                                               failure,
                                                                                               _,
                                                                                               _) ->
                                                                            result :: Option.toList failure
                                                                            @ parameters
                                                                        | _ -> []

                                                                    structural
                                                                    @ kind
                                                                    @ (shape.Fields |> List.map _.TypeKey)
                                                                    @ (shape.Cases
                                                                       |> List.collect (fun case' ->
                                                                           case'.Fields
                                                                           |> List.map _.TypeKey))
                                                                | _ -> structural

                                                        let reverseTypeReferences =
                                                            let reverse =
                                                                Dictionary<StableKey, ResizeArray<StableKey>>()

                                                            let add child parent =
                                                                match reverse.TryGetValue child with
                                                                | true, parents -> parents.Add parent
                                                                | false, _ ->
                                                                    let parents = ResizeArray<StableKey>()
                                                                    parents.Add parent
                                                                    reverse[child] <- parents

                                                            let nodes =
                                                                [ yield! applicationsByKey.Keys
                                                                  yield! fixedArraysByKey.Keys
                                                                  yield! declarationsByKey.Keys
                                                                  yield! Map.keys structuralTypeReferences ]
                                                                |> Set.ofList

                                                            let mutable edges = 0

                                                            for node in nodes do
                                                                for referenced in typeReferences node do
                                                                    edges <- edges + 1

                                                                    if edges <= 65536 then
                                                                        add referenced node

                                                            if nodes.Count > 16384 || edges > 65536 then
                                                                projectionProblem <-
                                                                    Some(
                                                                        VerificationFailed
                                                                            "BKI504 projected type dependency graph exceeds the bounded projection budget"
                                                                    )

                                                            reverse

                                                        let dependencyClosure (seeds: Set<StableKey>) =
                                                            let reached = HashSet<StableKey>(seeds)
                                                            let pending = Queue<StableKey>(seeds)
                                                            let mutable edges = 0

                                                            while pending.Count > 0
                                                                  && reached.Count <= 16384
                                                                  && edges <= 65536 do
                                                                let current = pending.Dequeue()

                                                                match
                                                                    reverseTypeReferences.TryGetValue
                                                                        current
                                                                with
                                                                | true, parents ->
                                                                    edges <- edges + parents.Count

                                                                    if edges <= 65536 then
                                                                        for parent in parents do
                                                                            if reached.Add parent then
                                                                                pending.Enqueue parent
                                                                | false, _ -> ()

                                                            if
                                                                pending.Count > 0
                                                                || reached.Count > 16384
                                                                || edges > 65536
                                                            then
                                                                projectionProblem <-
                                                                    Some(
                                                                        VerificationFailed
                                                                            "BKI504 projected type dependency closure exceeds the bounded projection budget"
                                                                    )

                                                            reached

                                                        let generativeTypeDependents =
                                                            dependencyClosure privateGenerativeDomainKeys

                                                        let exportedTypeOwners =
                                                            let owners = HashSet<StableKey>(exportedKeys)
                                                            let pending = Queue<StableKey>(exportedKeys)

                                                            let applicationsByTemplate =
                                                                typeApplications
                                                                |> List.groupBy _.TemplateKey
                                                                |> Map.ofList

                                                            while pending.Count > 0 do
                                                                let owner = pending.Dequeue()

                                                                Map.tryFind owner applicationsByTemplate
                                                                |> Option.defaultValue []
                                                                |> List.iter (fun application ->
                                                                    if owners.Add application.TypeKey then
                                                                        pending.Enqueue application.TypeKey)

                                                            owners

                                                        let publicConformances =
                                                            conformances
                                                            |> List.filter (fun conformance ->
                                                                (exportedTypeOwners.Contains
                                                                    conformance.TargetTypeKey
                                                                 || (BuiltinTypeIdentity.tryParseStableKey (
                                                                         StableKey.value
                                                                             conformance.TargetTypeKey
                                                                     )
                                                                     |> Option.isSome))
                                                                && (exportedKeys.Contains
                                                                        conformance.InterfaceKey
                                                                    || externalDeclarations
                                                                       |> List.exists (fun declaration ->
                                                                           declaration.DeclarationKey = conformance.InterfaceKey
                                                                           && match declaration.Shape with
                                                                              | InterfaceDeclaration _ ->
                                                                                  true
                                                                              | _ -> false))
                                                                && not (
                                                                    generativeTypeDependents.Contains
                                                                        conformance.TargetTypeKey
                                                                )
                                                                && (conformance.InterfaceArguments
                                                                    |> List.forall (
                                                                        generativeTypeDependents.Contains
                                                                        >> not
                                                                    )))

                                                        let publicConformanceKeys =
                                                            publicConformances
                                                            |> List.map _.ConformanceKey
                                                            |> Set.ofList

                                                        let publicKeys =
                                                            publicConformances
                                                            |> List.collect (fun conformance ->
                                                                conformance.InterfaceKey
                                                                :: (conformance.MemberBindings
                                                                    |> List.map snd))
                                                            |> Set.ofList
                                                            |> Set.union exportedKeys

                                                        let nodeReferences nodes =
                                                            let rec node (value: GenericHirNode) =
                                                                value.NodeTypeKey :: value.Keys
                                                                @ (value.Children |> List.collect node)

                                                            nodes |> List.collect node

                                                        let declarationReferences declaration =
                                                            match declaration.Shape with
                                                            | ConstantDeclaration(typeKey, _) -> [ typeKey ]
                                                            | TypeDeclaration shape ->
                                                                (match shape.Kind with
                                                                 | OpaqueContract key -> [ key ]
                                                                 | CFunctionPointerContract(_,
                                                                                            parameters,
                                                                                            result) ->
                                                                     result :: parameters
                                                                 | CallableTypeContract(_,
                                                                                        _,
                                                                                        _,
                                                                                        _,
                                                                                        _,
                                                                                        _,
                                                                                        _,
                                                                                        _,
                                                                                        _,
                                                                                        parameters,
                                                                                        result,
                                                                                        failure,
                                                                                        _,
                                                                                        _) ->
                                                                     result :: (failure |> Option.toList)
                                                                     @ parameters
                                                                 | _ -> [])
                                                                @ (shape.GenericParameters |> List.map snd)
                                                                @ (shape.Fields |> List.map _.TypeKey)
                                                                @ (shape.Cases
                                                                   |> List.collect (fun case' ->
                                                                       case'.Fields |> List.map _.TypeKey))
                                                            | TypeAliasDeclaration shape ->
                                                                shape.TargetTypeKey
                                                                :: (shape.GenericParameters |> List.map snd)
                                                            | FunctionDeclaration shape ->
                                                                shape.ResultType
                                                                :: (shape.FailureType |> Option.toList)
                                                                @ (shape.GenericParameters |> List.map snd)
                                                                @ (shape.Constraints
                                                                   |> List.collect (fun constraint' ->
                                                                       constraint'.SubjectTypeKey
                                                                       :: constraint'.InterfaceKey
                                                                       :: constraint'.ArgumentTypeKeys))
                                                                @ (shape.Parameters |> List.map _.TypeKey)
                                                                @ (shape.TakeFailureDispositions
                                                                   |> List.collect
                                                                       (fun (_, dispositions) ->
                                                                           dispositions
                                                                           |> List.choose (function
                                                                               | ReturnedContract -> None
                                                                               | TransferredContract key
                                                                               | DischargedContract key
                                                                               | EnvironmentDischargedContract key
                                                                               | CommittedContract key
                                                                               | InvokedContract key ->
                                                                                   Some key)))
                                                            | InterfaceDeclaration shape ->
                                                                shape.SelfTypeKey
                                                                :: (shape.GenericParameters |> List.map snd)
                                                                @ (shape.Constraints
                                                                   |> List.collect (fun constraint' ->
                                                                       constraint'.SubjectTypeKey
                                                                       :: constraint'.InterfaceKey
                                                                       :: constraint'.ArgumentTypeKeys))
                                                                @ (shape.AssociatedTypes
                                                                   |> List.collect (fun (_, key, value) ->
                                                                       key :: Option.toList value))
                                                                @ (shape.AssociatedConstructors
                                                                   |> List.collect
                                                                       (fun (_, key, _, value) ->
                                                                           key :: Option.toList value))
                                                                @ (shape.AssociatedConsts
                                                                   |> List.map (fun (_, key, _) -> key))
                                                                @ (shape.Methods
                                                                   |> List.collect (fun method' ->
                                                                       method'.MemberKey
                                                                       :: method'.ResultType
                                                                       :: (method'.FailureType
                                                                           |> Option.toList)
                                                                       @ (method'.GenericParameters
                                                                          |> List.map snd)
                                                                       @ (method'.Parameters
                                                                          |> List.map _.TypeKey)))

                                                        let publicTypeReferences = HashSet<StableKey>()
                                                        let pendingPublicTypes = Queue<StableKey>()

                                                        let addPublicType key =
                                                            if publicTypeReferences.Add key then
                                                                pendingPublicTypes.Enqueue key

                                                        publicKeys |> Seq.iter addPublicType

                                                        for conformance in publicConformances do
                                                            addPublicType conformance.TargetTypeKey

                                                            conformance.InterfaceArguments
                                                            |> List.iter addPublicType

                                                            conformance.AssociatedItems
                                                            |> List.iter (fun (_, item) ->
                                                                match item with
                                                                | AssociatedTypeContract key
                                                                | AssociatedConstructorContract(_, key) ->
                                                                    addPublicType key
                                                                | AssociatedRelationContract _
                                                                | AssociatedConstContract _ -> ())

                                                        for application in typeApplications do
                                                            let memberPrefix =
                                                                StableKey.value application.TypeKey
                                                                + "/member/"

                                                            if
                                                                publicKeys
                                                                |> Seq.exists (fun key ->
                                                                    (StableKey.value key)
                                                                        .StartsWith(
                                                                            memberPrefix,
                                                                            StringComparison.Ordinal
                                                                        ))
                                                            then
                                                                addPublicType application.TypeKey

                                                        let applicationsByType =
                                                            typeApplications
                                                            |> List.map (fun application ->
                                                                application.TypeKey, application)
                                                            |> Map.ofList

                                                        let arraysByType =
                                                            fixedArrays
                                                            |> List.map (fun array -> array.TypeKey, array)
                                                            |> Map.ofList

                                                        let declarationsByType =
                                                            allDeclarations
                                                            |> List.map (fun declaration ->
                                                                declaration.DeclarationKey, declaration)
                                                            |> Map.ofList

                                                        while pendingPublicTypes.Count > 0 do
                                                            let key = pendingPublicTypes.Dequeue()

                                                            Map.tryFind key applicationsByType
                                                            |> Option.iter (fun application ->
                                                                addPublicType application.TemplateKey

                                                                application.ArgumentKeys
                                                                |> List.iter addPublicType

                                                                Map.tryFind
                                                                    application.TemplateKey
                                                                    declarationsByType
                                                                |> Option.iter (fun declaration ->
                                                                    match declaration.Shape with
                                                                    | TypeDeclaration shape when
                                                                        shape.GenericParameters.Length = application.ArgumentKeys.Length
                                                                        ->
                                                                        let substitution =
                                                                            List.zip
                                                                                (shape.GenericParameters
                                                                                 |> List.map snd)
                                                                                application.ArgumentKeys
                                                                            |> Map.ofList

                                                                        [ yield!
                                                                              shape.Fields
                                                                              |> List.map _.TypeKey
                                                                          yield!
                                                                              shape.Cases
                                                                              |> List.collect
                                                                                  (fun case' ->
                                                                                      case'.Fields
                                                                                      |> List.map
                                                                                          _.TypeKey) ]
                                                                        |> List.map (
                                                                            substituteApplication
                                                                                substitution
                                                                        )
                                                                        |> List.iter addPublicType
                                                                    | _ -> ()))

                                                            Map.tryFind key arraysByType
                                                            |> Option.iter (fun array ->
                                                                addPublicType array.ElementTypeKey)

                                                            Map.tryFind key declarationsByType
                                                            |> Option.iter (
                                                                declarationReferences
                                                                >> List.iter addPublicType
                                                            )

                                                        let privateGenericParameters =
                                                            let publicFunctionParameterIds =
                                                                boundModule.FunctionTemplates
                                                                |> List.filter (fun template ->
                                                                    publicKeys.Contains
                                                                        functionKeys[template.Function.FunctionId])
                                                                |> List.collect _.Parameters
                                                                |> List.map _.TypeId
                                                                |> Set.ofList

                                                            let enclosingParameterIds =
                                                                [ yield!
                                                                      boundModule.TypeTemplates
                                                                      |> List.collect _.Parameters
                                                                      |> List.map _.TypeId
                                                                  yield!
                                                                      boundModule.Interfaces
                                                                      |> List.collect (fun interface' ->
                                                                          (interface'.Parameters
                                                                           |> List.map _.TypeId)
                                                                          @ (interface'.Methods
                                                                             |> List.collect
                                                                                 (fun method' ->
                                                                                     method'.GenericParameters
                                                                                     |> List.map _.TypeId))) ]
                                                                |> Set.ofList

                                                            let nonPrivateFunctionParameterIds =
                                                                Set.union
                                                                    publicFunctionParameterIds
                                                                    enclosingParameterIds

                                                            [ yield!
                                                                  boundModule.FunctionTemplates
                                                                  |> List.filter (fun template ->
                                                                      not (
                                                                          publicKeys.Contains
                                                                              functionKeys[template.Function.FunctionId]
                                                                      ))
                                                                  |> List.collect _.Parameters
                                                                  |> List.filter (fun parameter ->
                                                                      not (
                                                                          nonPrivateFunctionParameterIds.Contains
                                                                              parameter.TypeId
                                                                      ))
                                                                  |> List.map (fun parameter ->
                                                                      typeKeys[parameter.TypeId])
                                                              yield!
                                                                  boundModule.TypeAliases
                                                                  |> List.filter (fun alias ->
                                                                      not alias.Imported
                                                                      && not alias.Exported)
                                                                  |> List.collect _.Parameters
                                                                  |> List.map (fun parameter ->
                                                                      typeKeys[parameter.TypeId]) ]
                                                            |> Set.ofList

                                                        let mutable declarationDependencyEdges = 0

                                                        for declaration in allDeclarations do
                                                            let bound =
                                                                match declaration.Shape with
                                                                | TypeDeclaration type' ->
                                                                    type'.GenericParameters
                                                                    |> List.map snd
                                                                    |> Set.ofList
                                                                | _ -> Set.empty

                                                            for referenced in
                                                                declarationReferences declaration
                                                                |> List.filter (bound.Contains >> not) do
                                                                declarationDependencyEdges <-
                                                                    declarationDependencyEdges + 1

                                                                if declarationDependencyEdges <= 65536 then
                                                                    match
                                                                        reverseTypeReferences.TryGetValue
                                                                            referenced
                                                                    with
                                                                    | true, parents ->
                                                                        parents.Add
                                                                            declaration.DeclarationKey
                                                                    | false, _ ->
                                                                        let parents =
                                                                            ResizeArray<StableKey>()

                                                                        parents.Add
                                                                            declaration.DeclarationKey

                                                                        reverseTypeReferences[referenced] <-
                                                                            parents

                                                        if declarationDependencyEdges > 65536 then
                                                            projectionProblem <-
                                                                Some(
                                                                    VerificationFailed
                                                                        "BKI504 declaration dependency graph exceeds the bounded projection budget"
                                                                )

                                                        let generativeDomainDependents =
                                                            dependencyClosure privateGenerativeDomainKeys

                                                        let privateGenericDependents =
                                                            dependencyClosure privateGenericParameters

                                                        let publicTypeApplications =
                                                            typeApplications
                                                            |> List.filter (fun application ->
                                                                publicTypeReferences.Contains
                                                                    application.TypeKey
                                                                && not (
                                                                    generativeDomainDependents.Contains
                                                                        application.TypeKey
                                                                )
                                                                && not (
                                                                    privateGenericDependents.Contains
                                                                        application.TypeKey
                                                                ))

                                                        let publicTypeApplicationKeys =
                                                            publicTypeApplications
                                                            |> List.map _.TypeKey
                                                            |> Set.ofList

                                                        let privateGenericApplicationPrefixes =
                                                            typeApplications
                                                            |> List.filter (fun application ->
                                                                privateGenericDependents.Contains
                                                                    application.TypeKey)
                                                            |> List.map (fun application ->
                                                                StableKey.value application.TypeKey
                                                                + "/member/")

                                                        let publicFixedArrays =
                                                            fixedArrays
                                                            |> List.filter (fun array ->
                                                                publicTypeReferences.Contains array.TypeKey
                                                                && not (
                                                                    generativeDomainDependents.Contains
                                                                        array.TypeKey
                                                                )
                                                                && not (
                                                                    privateGenericDependents.Contains
                                                                        array.TypeKey
                                                                ))

                                                        let publicFixedArrayKeys =
                                                            publicFixedArrays
                                                            |> List.map _.TypeKey
                                                            |> Set.ofList

                                                        let publicTypeDeclarationKeys =
                                                            allDeclarations
                                                            |> List.choose (fun declaration ->
                                                                match declaration.Shape with
                                                                | TypeDeclaration _ when
                                                                    publicTypeReferences.Contains
                                                                        declaration.DeclarationKey
                                                                    && not (
                                                                        generativeDomainDependents.Contains
                                                                            declaration.DeclarationKey
                                                                    )
                                                                    && not (
                                                                        privateGenericDependents.Contains
                                                                            declaration.DeclarationKey
                                                                    )
                                                                    ->
                                                                    Some declaration.DeclarationKey
                                                                | _ -> None)
                                                            |> Set.ofList

                                                        let localDefinitionsByParameter =
                                                            genericCapsules
                                                            |> Map.values
                                                            |> Seq.collect
                                                                (fun (capsule: GenericCapsule) ->
                                                                    capsule.Definitions)
                                                            |> Seq.collect
                                                                (fun (definition: GenericDefinition) ->
                                                                    definition.GenericParameters
                                                                    |> Seq.map (fun parameter ->
                                                                        parameter, definition))
                                                            |> Map.ofSeq

                                                        let localDefinitionsByKey =
                                                            genericCapsules
                                                            |> Map.values
                                                            |> Seq.collect
                                                                (fun (capsule: GenericCapsule) ->
                                                                    capsule.Definitions)
                                                            |> Seq.map (fun definition ->
                                                                definition.DefinitionKey, definition)
                                                            |> Map.ofSeq

                                                        let closeCapsule capsule =
                                                            let references = HashSet<StableKey>()
                                                            let pendingReferences = Queue<StableKey>()

                                                            let addReference key =
                                                                if references.Add key then
                                                                    pendingReferences.Enqueue key

                                                            capsule.PrivateClosure |> List.iter addReference

                                                            let definitions =
                                                                Dictionary<StableKey, GenericDefinition>()

                                                            let applications =
                                                                Dictionary<
                                                                    StableKey,
                                                                    GenericFunctionApplication
                                                                 >()

                                                            let includeDefinition
                                                                (definition: GenericDefinition)
                                                                =
                                                                if
                                                                    definitions.TryAdd(
                                                                        definition.DefinitionKey,
                                                                        definition
                                                                    )
                                                                then
                                                                    addReference definition.DefinitionKey

                                                                    definition.GenericParameters
                                                                    |> List.iter addReference

                                                                    definition.Parameters
                                                                    |> List.iter (fun parameter ->
                                                                        addReference parameter.TypeKey)

                                                                    addReference definition.ResultType

                                                                    definition.FailureType
                                                                    |> Option.iter addReference

                                                                    definition.TakeFailureDispositions
                                                                    |> List.collect
                                                                        (fun (_, dispositions) ->
                                                                            dispositions
                                                                            |> List.choose (function
                                                                                | ReturnedContract -> None
                                                                                | TransferredContract key
                                                                                | DischargedContract key
                                                                                | EnvironmentDischargedContract key
                                                                                | CommittedContract key
                                                                                | InvokedContract key ->
                                                                                    Some key))
                                                                    |> List.iter addReference

                                                                    definition.Constraints
                                                                    |> List.iter (fun constraint' ->
                                                                        addReference
                                                                            constraint'.SubjectTypeKey

                                                                        addReference
                                                                            constraint'.InterfaceKey

                                                                        constraint'.ArgumentTypeKeys
                                                                        |> List.iter addReference)

                                                                    nodeReferences definition.Body
                                                                    |> List.iter addReference

                                                            let closureDeclarations =
                                                                capsule.PrivateDeclarations
                                                                @ allDeclarations
                                                                |> canonicalBy
                                                                    _.DeclarationKey
                                                                    "generic closure declarations"

                                                            for definition in capsule.Definitions do
                                                                includeDefinition definition

                                                                definition.TakeFailureDispositions
                                                                |> List.collect (fun (_, dispositions) ->
                                                                    dispositions
                                                                    |> List.choose (function
                                                                        | ReturnedContract -> None
                                                                        | TransferredContract key
                                                                        | DischargedContract key
                                                                        | EnvironmentDischargedContract key
                                                                        | CommittedContract key
                                                                        | InvokedContract key -> Some key))
                                                                |> List.iter addReference

                                                                for constraint' in definition.Constraints do
                                                                    addReference constraint'.SubjectTypeKey

                                                                    addReference constraint'.InterfaceKey

                                                                    constraint'.ArgumentTypeKeys
                                                                    |> List.iter addReference

                                                                nodeReferences definition.Body
                                                                |> List.iter addReference

                                                            for application in capsule.Applications do
                                                                applications[application.ApplicationKey] <-
                                                                    application

                                                                addReference application.ApplicationKey

                                                                addReference application.TemplateKey

                                                                application.ArgumentKeys
                                                                |> List.iter addReference

                                                            let availableTypeApplicationsByKey =
                                                                availableTypeApplications
                                                                |> List.map (fun application ->
                                                                    application.TypeKey, application)
                                                                |> Map.ofList

                                                            let fixedArraysByKey =
                                                                fixedArrays
                                                                |> List.map (fun array ->
                                                                    array.TypeKey, array)
                                                                |> Map.ofList

                                                            let closureDeclarationsByKey =
                                                                closureDeclarations
                                                                |> List.map (fun declaration ->
                                                                    declaration.DeclarationKey, declaration)
                                                                |> Map.ofList

                                                            let conformancesByKey =
                                                                conformances
                                                                |> List.map (fun conformance ->
                                                                    conformance.ConformanceKey, conformance)
                                                                |> Map.ofList

                                                            let finiteConformancesByInterface =
                                                                conformances
                                                                |> List.filter (fun conformance ->
                                                                    not (
                                                                        generativeDomainDependents.Contains
                                                                            conformance.TargetTypeKey
                                                                    )
                                                                    && (conformance.InterfaceArguments
                                                                        |> List.forall (
                                                                            generativeDomainDependents.Contains
                                                                            >> not
                                                                        )))
                                                                |> List.groupBy _.InterfaceKey
                                                                |> Map.ofList

                                                            let ownerKeys =
                                                                Seq.concat
                                                                    [ availableTypeApplicationsByKey
                                                                      |> Map.keys
                                                                      closureDeclarationsByKey |> Map.keys ]
                                                                |> Seq.map (fun key ->
                                                                    StableKey.value key, key)
                                                                |> Map.ofSeq

                                                            let includeConformance conformance =
                                                                addReference conformance.ConformanceKey
                                                                addReference conformance.TargetTypeKey
                                                                addReference conformance.InterfaceKey

                                                                conformance.InterfaceArguments
                                                                |> List.iter addReference

                                                                conformance.Constraints
                                                                |> List.iter (fun prerequisite ->
                                                                    addReference
                                                                        prerequisite.SubjectTypeKey

                                                                    addReference prerequisite.InterfaceKey

                                                                    prerequisite.ArgumentTypeKeys
                                                                    |> List.iter addReference)

                                                                conformance.AssociatedItems
                                                                |> List.iter (fun (_, item) ->
                                                                    match item with
                                                                    | AssociatedTypeContract key
                                                                    | AssociatedConstructorContract(_, key) ->
                                                                        addReference key
                                                                    | AssociatedRelationContract _
                                                                    | AssociatedConstContract _ -> ())

                                                                conformance.MemberBindings
                                                                |> List.iter (fun (contract, bound) ->
                                                                    addReference contract
                                                                    addReference bound)

                                                            while pendingReferences.Count > 0 do
                                                                let key = pendingReferences.Dequeue()
                                                                let value = StableKey.value key

                                                                for index = 0 to value.Length - 1 do
                                                                    if value[index] = '/' then
                                                                        Map.tryFind
                                                                            (value.Substring(0, index))
                                                                            ownerKeys
                                                                        |> Option.iter addReference

                                                                Map.tryFind key localDefinitionsByKey
                                                                |> Option.iter includeDefinition

                                                                Map.tryFind key localDefinitionsByParameter
                                                                |> Option.iter includeDefinition

                                                                Map.tryFind key localApplicationsByKey
                                                                |> Option.iter (fun application ->
                                                                    if
                                                                        applications.TryAdd(
                                                                            key,
                                                                            application
                                                                        )
                                                                    then
                                                                        addReference
                                                                            application.TemplateKey

                                                                        application.ArgumentKeys
                                                                        |> List.iter addReference)

                                                                Map.tryFind
                                                                    key
                                                                    availableTypeApplicationsByKey
                                                                |> Option.iter (fun application ->
                                                                    addReference application.TemplateKey

                                                                    application.ArgumentKeys
                                                                    |> List.iter addReference)

                                                                Map.tryFind key fixedArraysByKey
                                                                |> Option.iter (fun array ->
                                                                    addReference array.ElementTypeKey)

                                                                Map.tryFind key closureDeclarationsByKey
                                                                |> Option.iter (
                                                                    declarationReferences
                                                                    >> List.iter addReference
                                                                )

                                                                Map.tryFind key conformancesByKey
                                                                |> Option.iter includeConformance

                                                                Map.tryFind
                                                                    key
                                                                    finiteConformancesByInterface
                                                                |> Option.iter (
                                                                    List.iter includeConformance
                                                                )

                                                            let privateDeclarations =
                                                                let definitionKeys =
                                                                    definitions.Keys
                                                                    |> Seq.toList
                                                                    |> Set.ofList

                                                                let privilegedDefinitionKeys =
                                                                    definitions.Values
                                                                    |> Seq.choose (fun definition ->
                                                                        if
                                                                            definition.CompilerPrimitive.IsSome
                                                                            || definition.ConcurrencyPrimitive.IsSome
                                                                            || definition.RuntimeLinkRole.IsSome
                                                                            || definition.EntersRuntimeHost
                                                                            || definition.UnsafeCallerObligation
                                                                        then
                                                                            Some definition.DefinitionKey
                                                                        else
                                                                            None)
                                                                    |> Set.ofSeq

                                                                closureDeclarations
                                                                |> List.map (fun declaration ->
                                                                    if
                                                                        privilegedDefinitionKeys.Contains
                                                                            declaration.DeclarationKey
                                                                    then
                                                                        { declaration with
                                                                            GenericCapsule = None
                                                                            CodeSymbol = None }
                                                                    else
                                                                        declaration)
                                                                |> List.filter (fun declaration ->
                                                                    let privateGenericMember =
                                                                        privateGenericApplicationPrefixes
                                                                        |> List.exists (fun prefix ->
                                                                            (StableKey.value
                                                                                declaration.DeclarationKey)
                                                                                .StartsWith(
                                                                                    prefix,
                                                                                    StringComparison.Ordinal
                                                                                ))

                                                                    not (
                                                                        match declaration.Shape with
                                                                        | TypeDeclaration _ ->
                                                                            publicTypeDeclarationKeys.Contains
                                                                                declaration.DeclarationKey
                                                                        | _ ->
                                                                            publicKeys.Contains
                                                                                declaration.DeclarationKey
                                                                            && not privateGenericMember
                                                                    )
                                                                    && (not (
                                                                            definitionKeys.Contains
                                                                                declaration.DeclarationKey
                                                                        )
                                                                        || privilegedDefinitionKeys.Contains
                                                                            declaration.DeclarationKey)
                                                                    && references.Contains
                                                                        declaration.DeclarationKey)

                                                            let privateTypeApplications =
                                                                availableTypeApplications
                                                                |> List.filter (fun application ->
                                                                    references.Contains application.TypeKey
                                                                    && not (
                                                                        publicTypeApplicationKeys.Contains
                                                                            application.TypeKey
                                                                    ))

                                                            let retainedGenerativeDomains =
                                                                privateTypeApplications
                                                                |> List.collect _.ArgumentKeys
                                                                |> Set.ofList

                                                            localApplicationsByKey
                                                            |> Map.values
                                                            |> Seq.filter (fun application ->
                                                                application.GenerativeDomain
                                                                |> Option.exists
                                                                    retainedGenerativeDomains.Contains)
                                                            |> Seq.iter (fun application ->
                                                                applications.TryAdd(
                                                                    application.ApplicationKey,
                                                                    application
                                                                )
                                                                |> ignore)

                                                            let privateFixedArrays =
                                                                ((externalGenerics
                                                                  |> List.collect _.PrivateFixedArrays)
                                                                 @ fixedArrays)
                                                                |> List.distinctBy _.TypeKey
                                                                |> List.filter (fun array ->
                                                                    references.Contains array.TypeKey
                                                                    && not (
                                                                        publicFixedArrayKeys.Contains
                                                                            array.TypeKey
                                                                    ))

                                                            let privateConformances =
                                                                ((externalGenerics
                                                                  |> List.collect _.PrivateConformances)
                                                                 @ conformances)
                                                                |> List.distinctBy _.ConformanceKey
                                                                |> List.filter (fun conformance ->
                                                                    references.Contains
                                                                        conformance.ConformanceKey
                                                                    && not (
                                                                        publicConformanceKeys.Contains
                                                                            conformance.ConformanceKey
                                                                    ))

                                                            let value =
                                                                let privateClosure =
                                                                    [ yield!
                                                                          privateDeclarations
                                                                          |> List.map _.DeclarationKey
                                                                      yield!
                                                                          privateTypeApplications
                                                                          |> List.map _.TypeKey
                                                                      yield!
                                                                          privateFixedArrays
                                                                          |> List.map _.TypeKey
                                                                      yield!
                                                                          privateConformances
                                                                          |> List.map _.ConformanceKey
                                                                      yield!
                                                                          capsule.Definitions
                                                                          |> List.choose
                                                                              (fun definition' ->
                                                                                  if
                                                                                      definition'.DefinitionKey = capsule.DefinitionKey
                                                                                  then
                                                                                      None
                                                                                  else
                                                                                      Some
                                                                                          definition'.DefinitionKey)
                                                                      yield!
                                                                          applications.Values
                                                                          |> Seq.map _.ApplicationKey ]
                                                                    |> List.distinct
                                                                    |> List.sort

                                                                let privateRelationInputs =
                                                                    privateConformances
                                                                    |> List.collect (fun conformance ->
                                                                        conformance.AssociatedItems
                                                                        |> List.choose (function
                                                                            | _,
                                                                              AssociatedRelationContract hash ->
                                                                                Some hash
                                                                            | _ -> None))

                                                                { capsule with
                                                                    Definitions =
                                                                        definitions.Values |> Seq.toList
                                                                    Applications =
                                                                        applications.Values |> Seq.toList
                                                                    PrivateClosure = privateClosure
                                                                    RelationInputs =
                                                                        capsule.RelationInputs
                                                                        @ privateRelationInputs
                                                                        |> List.distinct
                                                                        |> List.sort
                                                                    PrivateDeclarations =
                                                                        privateDeclarations
                                                                    PrivateTypeApplications =
                                                                        privateTypeApplications
                                                                    PrivateFixedArrays = privateFixedArrays
                                                                    PrivateConformances =
                                                                        privateConformances }

                                                            { value with
                                                                Hash =
                                                                    encodeGeneric value
                                                                    |> ContentHash.ofBytes }

                                                        let externalCapsulesByDefinition =
                                                            externalGenerics
                                                            |> List.collect (fun capsule ->
                                                                capsule.Definitions
                                                                |> List.map (fun definition ->
                                                                    definition.DefinitionKey, capsule))
                                                            |> Map.ofList

                                                        let closeExecutable capsule =
                                                            let definitions =
                                                                Dictionary<StableKey, GenericDefinition>()

                                                            let applications =
                                                                Dictionary<
                                                                    StableKey,
                                                                    GenericFunctionApplication
                                                                 >()

                                                            let privateClosure =
                                                                HashSet<StableKey>(capsule.PrivateClosure)

                                                            let privateDeclarations =
                                                                Dictionary<StableKey, DeclarationContract>()

                                                            let privateTypeApplications =
                                                                Dictionary<
                                                                    StableKey,
                                                                    TypeApplicationContract
                                                                 >()

                                                            let privateFixedArrays =
                                                                Dictionary<StableKey, FixedArrayContract>()

                                                            let privateConformances =
                                                                Dictionary<StableKey, ConformanceContract>()

                                                            let pending =
                                                                Queue<GenericFunctionApplication>()

                                                            capsule.Definitions
                                                            |> List.iter (fun definition ->
                                                                definitions[definition.DefinitionKey] <-
                                                                    definition)

                                                            capsule.Applications
                                                            |> List.iter (fun application ->
                                                                applications[application.ApplicationKey] <-
                                                                    application

                                                                pending.Enqueue application)

                                                            capsule.PrivateDeclarations
                                                            |> List.iter (fun value ->
                                                                privateDeclarations[value.DeclarationKey] <-
                                                                    value)

                                                            capsule.PrivateTypeApplications
                                                            |> List.iter (fun value ->
                                                                privateTypeApplications[value.TypeKey] <-
                                                                    value)

                                                            capsule.PrivateFixedArrays
                                                            |> List.iter (fun value ->
                                                                privateFixedArrays[value.TypeKey] <- value)

                                                            capsule.PrivateConformances
                                                            |> List.iter (fun value ->
                                                                privateConformances[value.ConformanceKey] <-
                                                                    value)

                                                            while pending.Count > 0 do
                                                                let application = pending.Dequeue()

                                                                match
                                                                    Map.tryFind
                                                                        application.TemplateKey
                                                                        externalCapsulesByDefinition
                                                                with
                                                                | Some external ->
                                                                    external.PrivateClosure
                                                                    |> List.iter (
                                                                        privateClosure.Add >> ignore
                                                                    )

                                                                    external.PrivateDeclarations
                                                                    |> List.iter (fun value ->
                                                                        privateDeclarations[value.DeclarationKey] <-
                                                                            value)

                                                                    external.PrivateTypeApplications
                                                                    |> List.iter (fun value ->
                                                                        privateTypeApplications[value.TypeKey] <-
                                                                            value)

                                                                    external.PrivateFixedArrays
                                                                    |> List.iter (fun value ->
                                                                        privateFixedArrays[value.TypeKey] <-
                                                                            value)

                                                                    external.PrivateConformances
                                                                    |> List.iter (fun value ->
                                                                        privateConformances[value.ConformanceKey] <-
                                                                            value)

                                                                    external.Definitions
                                                                    |> List.iter (fun definition ->
                                                                        definitions.TryAdd(
                                                                            definition.DefinitionKey,
                                                                            definition
                                                                        )
                                                                        |> ignore)

                                                                    external.Applications
                                                                    |> List.iter (fun nested ->
                                                                        if
                                                                            not (
                                                                                applications.ContainsKey
                                                                                    nested.ApplicationKey
                                                                            )
                                                                        then
                                                                            applications[nested.ApplicationKey] <-
                                                                                nested

                                                                            pending.Enqueue nested)
                                                                | _ -> ()

                                                            { capsule with
                                                                Definitions =
                                                                    definitions.Values |> Seq.toList
                                                                Applications =
                                                                    applications.Values |> Seq.toList
                                                                PrivateClosure =
                                                                    privateClosure |> Seq.toList
                                                                PrivateDeclarations =
                                                                    privateDeclarations.Values |> Seq.toList
                                                                PrivateTypeApplications =
                                                                    privateTypeApplications.Values
                                                                    |> Seq.toList
                                                                PrivateFixedArrays =
                                                                    privateFixedArrays.Values |> Seq.toList
                                                                PrivateConformances =
                                                                    privateConformances.Values |> Seq.toList }

                                                        let generics =
                                                            genericCapsules
                                                            |> Map.filter (fun functionId _ ->
                                                                publicGenericRoots.Contains functionId)
                                                            |> Map.values
                                                            |> Seq.map (closeExecutable >> closeCapsule)
                                                            |> Seq.toList

                                                        let genericHashes =
                                                            generics
                                                            |> List.map (fun capsule ->
                                                                capsule.DefinitionKey, capsule.Hash)
                                                            |> Map.ofList

                                                        let genericParameterHashes =
                                                            generics
                                                            |> List.collect (fun capsule ->
                                                                capsule.Definitions
                                                                |> List.collect (fun definition ->
                                                                    definition.GenericParameters
                                                                    |> List.map (fun parameter ->
                                                                        parameter, capsule.Hash)))
                                                            |> Map.ofList

                                                        let publicDeclarations =
                                                            allDeclarations
                                                            |> List.filter (fun declaration ->
                                                                not (
                                                                    privateGenericApplicationPrefixes
                                                                    |> List.exists (fun prefix ->
                                                                        (StableKey.value
                                                                            declaration.DeclarationKey)
                                                                            .StartsWith(
                                                                                prefix,
                                                                                StringComparison.Ordinal
                                                                            ))
                                                                )
                                                                && (match declaration.Shape with
                                                                    | TypeDeclaration _ ->
                                                                        publicTypeDeclarationKeys.Contains
                                                                            declaration.DeclarationKey
                                                                    | _ -> true)
                                                                && (publicKeys.Contains
                                                                        declaration.DeclarationKey
                                                                    || (match declaration.Shape with
                                                                        | TypeDeclaration _
                                                                        | FunctionDeclaration _ ->
                                                                            publicTypeReferences.Contains
                                                                                declaration.DeclarationKey
                                                                        | _ -> false)))
                                                            |> List.map (fun declaration ->
                                                                let capsule =
                                                                    Map.tryFind
                                                                        declaration.DeclarationKey
                                                                        genericHashes
                                                                    |> Option.orElseWith (fun () ->
                                                                        match declaration.Shape with
                                                                        | TypeDeclaration shape ->
                                                                            match shape.Kind with
                                                                            | CallableTypeContract(_,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   _,
                                                                                                   parameters,
                                                                                                   result,
                                                                                                   failure,
                                                                                                   _,
                                                                                                   _) ->
                                                                                result
                                                                                :: (failure
                                                                                    |> Option.toList)
                                                                                @ parameters
                                                                                |> List.choose
                                                                                    (fun key ->
                                                                                        Map.tryFind
                                                                                            key
                                                                                            genericParameterHashes)
                                                                                |> List.distinct
                                                                                |> function
                                                                                    | [ hash ] ->
                                                                                        Some hash
                                                                                    | _ -> None
                                                                            | _ -> None
                                                                        | _ -> None)

                                                                match capsule with
                                                                | Some hash ->
                                                                    { declaration with
                                                                        GenericCapsule = Some hash }
                                                                | None -> declaration)

                                                        let requiredGenericCapsules = HashSet<ContentHash>()

                                                        let requireCapsules declarations =
                                                            declarations
                                                            |> List.choose _.GenericCapsule
                                                            |> List.iter (
                                                                requiredGenericCapsules.Add >> ignore
                                                            )

                                                        requireCapsules publicDeclarations

                                                        generics
                                                        |> List.collect _.PrivateDeclarations
                                                        |> requireCapsules

                                                        let mutable closureChanged = true

                                                        while closureChanged do
                                                            closureChanged <- false

                                                            externalGenerics
                                                            |> List.filter (fun capsule ->
                                                                requiredGenericCapsules.Contains
                                                                    capsule.Hash)
                                                            |> List.collect _.PrivateDeclarations
                                                            |> List.choose _.GenericCapsule
                                                            |> List.iter (fun hash ->
                                                                closureChanged <-
                                                                    requiredGenericCapsules.Add hash
                                                                    || closureChanged)

                                                        let generics =
                                                            generics
                                                            @ (externalGenerics
                                                               |> List.filter (fun capsule ->
                                                                   requiredGenericCapsules.Contains
                                                                       capsule.Hash))
                                                            |> List.distinctBy _.Hash

                                                        match projectionProblem with
                                                        | Some problem -> Error problem
                                                        | None ->
                                                            Ok(
                                                                { Package = package
                                                                  Cohort = cohort
                                                                  Declarations = publicDeclarations
                                                                  TypeApplications = publicTypeApplications
                                                                  FixedArrays = publicFixedArrays
                                                                  Conformances = publicConformances
                                                                  Relations =
                                                                    externalRelations
                                                                    @ (relationSummaries.Values
                                                                       |> Seq.toList)
                                                                    |> List.distinctBy _.Hash
                                                                  Generics = generics
                                                                  Targets = targets
                                                                  Tooling = tooling
                                                                  Native = native },
                                                                emittedSymbols
                                                            )))))))))))))

    let projectModuleWithClosureAndSymbols
        externalDeclarations
        externalGenerics
        externalRelations
        externalTypeApplications
        package
        cohort
        builtins
        (boundModule: BoundModule)
        (verified: VerifiedHir)
        targets
        tooling
        native
        =
        let hir: HirProgram = Hir.value verified
        let panicFunctions, trapFunctions = Hir.exitFacts verified

        let reproduced = Some(Hir.lower { Module = boundModule; Main = None })

        let localTemplates =
            boundModule.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList

        let localHirTemplates =
            hir.FunctionTemplates
            |> List.filter (fun template -> localTemplates.Contains template.Body.FunctionId)

        let sameBody (left: HirBody) (right: HirBody) =
            { left with
                Relations = right.Relations } = right

        match reproduced with
        | None -> Error(VerificationFailed "BKI222 projection requires a verified semantic body")
        | Some reproduced when
            reproduced.Bodies.Length <> hir.Bodies.Length
            || not (List.forall2 sameBody reproduced.Bodies hir.Bodies)
            || reproduced.FunctionTemplates.Length <> localHirTemplates.Length
            || not (
                List.forall2
                    (fun (left: HirFunctionTemplate) (right: HirFunctionTemplate) ->
                        left.Parameters = right.Parameters
                        && left.Constraints = right.Constraints
                        && sameBody left.Body right.Body)
                    reproduced.FunctionTemplates
                    localHirTemplates
            )
            ->
            Error(VerificationFailed "BKI221 projection input does not match verified HIR")
        | Some _ ->
            let bodyRelations =
                (hir.Bodies |> List.map (fun (body: HirBody) -> body.FunctionId, body.Relations))
                @ (hir.FunctionTemplates
                   |> List.map (fun (template: HirFunctionTemplate) ->
                       template.Body.FunctionId, template.Body.Relations))
                |> Map.ofList

            let interfaces =
                hir.Interfaces |> List.map (fun value -> value.InterfaceId, value) |> Map.ofList

            let conformances =
                hir.Conformances
                |> List.map (fun value -> value.ConformanceId, value)
                |> Map.ofList

            let normalizeFunction (function': BoundFunction) =
                { function' with
                    Relations = bodyRelations[function'.FunctionId] }

            let normalized =
                { boundModule with
                    Functions = boundModule.Functions |> List.map normalizeFunction
                    FunctionTemplates =
                        boundModule.FunctionTemplates
                        |> List.map (fun template ->
                            { template with
                                Function = normalizeFunction template.Function })
                    Interfaces =
                        boundModule.Interfaces
                        |> List.map (fun interface' ->
                            let verifiedInterface = interfaces[interface'.InterfaceId]

                            let methods =
                                verifiedInterface.Methods
                                |> List.map (fun method' -> method'.FunctionId, method')
                                |> Map.ofList

                            { interface' with
                                AssociatedRelations = verifiedInterface.AssociatedRelations
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        let verifiedMethod = methods[method'.FunctionId]

                                        { method' with
                                            Relations = verifiedMethod.Relations
                                            RelationApplications = verifiedMethod.RelationApplications }) })
                    Conformances =
                        boundModule.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedRelations = conformances[conformance.ConformanceId].AssociatedRelations }) }

            projectBoundModule
                package
                cohort
                builtins
                externalDeclarations
                externalGenerics
                externalRelations
                externalTypeApplications
                panicFunctions
                trapFunctions
                hir
                normalized
                targets
                tooling
                native

    let projectModuleWithClosure
        externalDeclarations
        externalGenerics
        externalRelations
        externalTypeApplications
        package
        cohort
        builtins
        boundModule
        verified
        targets
        tooling
        native
        =
        projectModuleWithClosureAndSymbols
            externalDeclarations
            externalGenerics
            externalRelations
            externalTypeApplications
            package
            cohort
            builtins
            boundModule
            verified
            targets
            tooling
            native
        |> Result.map fst

    let projectModule package cohort builtins boundModule verified targets tooling native =
        projectModuleWithClosure [] [] [] [] package cohort builtins boundModule verified targets tooling native

    let inputPublicContract (input: ProjectionInput) =
        let relationHashes =
            (input.Declarations |> List.collect _.Relations)
            @ (input.Conformances
               |> List.collect _.AssociatedItems
               |> List.choose (function
                   | _, AssociatedRelationContract hash -> Some hash
                   | _ -> None))

        publicContractHash
            input.Declarations
            input.TypeApplications
            input.FixedArrays
            (encodeConformances input.Conformances)
            relationHashes

    let private loadGenericSection parsed hash =
        let name = $"generics/{ContentHash.value hash}"

        loadSection parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI304 generic capsule identity mismatch for '{name}'")
            else
                decodeGeneric hash bytes)

    let private conformanceApplicationKeys
        load
        (declarations: DeclarationContract list)
        (conformances: ConformanceContract list)
        =
        let capsules = Dictionary<ContentHash, Result<GenericCapsule, BkiError>>()

        let read hash =
            match capsules.TryGetValue hash with
            | true, value -> value
            | _ ->
                let value = load hash
                capsules.Add(hash, value)
                value

        let declared = declarations |> List.map _.DeclarationKey |> Set.ofList

        conformances
        |> List.collect _.MemberBindings
        |> List.map snd
        |> List.distinct
        |> List.filter (declared.Contains >> not)
        |> List.map (fun target ->
            declarations
            |> List.tryFind (fun declaration ->
                declaration.GenericCapsule.IsSome
                && (StableKey.value target)
                    .StartsWith(
                        StableKey.value declaration.DeclarationKey + "/application/",
                        StringComparison.Ordinal
                    ))
            |> function
                | None -> Ok None
                | Some declaration ->
                    read declaration.GenericCapsule.Value
                    |> Result.map (fun (capsule: GenericCapsule) ->
                        capsule.Applications
                        |> List.tryFind (fun application ->
                            application.ApplicationKey = target
                            && application.TemplateKey = declaration.DeclarationKey
                            && genericFunctionApplicationKey application.TemplateKey application.ArgumentKeys = target
                            && (capsule.Definitions
                                |> List.exists (fun definition ->
                                    definition.DefinitionKey = application.TemplateKey
                                    && definition.GenericParameters.Length = application.ArgumentKeys.Length)))
                        |> Option.map _.ApplicationKey))
        |> collect
        |> Result.map (List.choose id >> Set.ofList)

    let emit (signer: ProjectionSigner) (path: string) (input: ProjectionInput) =
        let targetTypes =
            tryPublicAbiTypeKeys input.Declarations input.TypeApplications input.FixedArrays

        let semanticIndex =
            lazy
                (conformanceApplicationKeys
                    (fun hash ->
                        input.Generics
                        |> List.tryFind (fun capsule -> capsule.Hash = hash)
                        |> Option.map Ok
                        |> Option.defaultValue (Error(MissingSection $"generics/{ContentHash.value hash}")))
                    input.Declarations
                    input.Conformances
                 |> Result.bind (fun applications ->
                     verifySemanticIndex
                         (fun hash -> input.Relations |> List.exists (fun relation -> relation.Hash = hash))
                         (fun hash -> input.Generics |> List.exists (fun generic -> generic.Hash = hash))
                         Set.empty
                         applications
                         input.Declarations
                         input.TypeApplications
                         input.FixedArrays
                         input.Conformances))

        let realizedArrays =
            realizedFixedArrayKeys input.Declarations input.TypeApplications input.FixedArrays

        let invalidTargetCoverage =
            match targetTypes with
            | Error _ -> false
            | Ok targetTypes ->
                input.Targets
                |> List.exists (fun target ->
                    target.Layouts |> List.map fst |> Set.ofList <> targetTypes
                    || not (
                        validFixedArrayLayouts
                            (input.FixedArrays
                             |> List.filter (fun array -> realizedArrays.Contains array.TypeKey))
                            target
                    ))

        let duplicateTargetTriples =
            input.Targets |> List.countBy _.Triple |> List.exists (snd >> (<) 1)

        let asyncSymbols =
            Seq.append input.Declarations (input.Generics |> Seq.collect _.PrivateDeclarations)
            |> Seq.choose (fun declaration ->
                match declaration.Shape, declaration.CodeSymbol with
                | FunctionDeclaration function', Some symbol when function'.ActualExecution = SuspendingContract ->
                    Some symbol
                | _ -> None)
            |> Set.ofSeq

        let invalidAsyncCoverage =
            input.Targets
            |> List.exists (fun target ->
                let symbols = target.AsyncAbis |> List.map fst

                let validAnchor (symbol: string) =
                    [ "__buk_async_abi_"; "__buk_native_thread_abi_" ]
                    |> List.tryFind symbol.StartsWith
                    |> Option.exists (fun prefix ->
                        symbol.Length = prefix.Length + 64
                        && symbol.Substring(prefix.Length)
                           |> Seq.forall (fun value -> Uri.IsHexDigit value && not (Char.IsUpper value)))

                let asyncAnchors =
                    target.AsyncAbiAnchors
                    |> List.filter (_.StartsWith("__buk_async_abi_", StringComparison.Ordinal))

                let nativeThreadAnchors =
                    target.AsyncAbiAnchors
                    |> List.filter (_.StartsWith("__buk_native_thread_abi_", StringComparison.Ordinal))

                Set.ofList symbols <> asyncSymbols
                || List.distinct symbols |> List.length <> symbols.Length
                || asyncAnchors.Length <> 1
                || nativeThreadAnchors.Length > 1
                || target.AsyncAbiAnchors.Length
                   <> (target.AsyncAbiAnchors |> List.distinct |> List.length)
                || target.AsyncAbiAnchors |> List.exists (validAnchor >> not)
                || target.AsyncAbis
                   |> List.exists (fun (_, digest) ->
                       digest.Length <> 64
                       || digest
                          |> Seq.exists (fun value -> not (System.Uri.IsHexDigit value) || Char.IsUpper value)))

        if Result.isError targetTypes then
            targetTypes |> Result.map (fun _ -> ContentHash.ofString "")
        elif Result.isError semanticIndex.Value then
            semanticIndex.Value |> Result.map (fun () -> ContentHash.ofString "")
        elif duplicateTargetTriples then
            Error(VerificationFailed "BKI207 duplicate target triple")
        elif invalidTargetCoverage then
            Error(VerificationFailed "BKI218 target layout coverage differs from the public ABI type set")
        elif invalidAsyncCoverage then
            let expected = asyncSymbols |> Set.toList |> String.concat ","

            let actual =
                input.Targets |> List.collect _.AsyncAbis |> List.map fst |> String.concat ","

            Error(VerificationFailed $"BKI220 target async ABI coverage differs: expected={expected} actual={actual}")
        elif
            input.Relations
            |> List.exists (fun value -> ContentHash.ofBytes (encodeRelation value) <> value.Hash)
            || input.Generics
               |> List.exists (fun value -> ContentHash.ofBytes (encodeGeneric value) <> value.Hash)
            || input.Targets
               |> List.exists (fun value ->
                   ContentHash.ofBytes (encodeTarget value) <> value.Hash
                   || not (validTriple value.Triple)
                   || (value.PointerBits <> 32 && value.PointerBits <> 64)
                   || value.Layouts |> List.exists (snd >> validLayout >> not))
            || input.Tooling
               |> Option.exists (fun value -> ContentHash.ofBytes (encodeTooling value) <> value.Hash)
            || input.Native
               |> Option.exists (fun value -> ContentHash.ofBytes (encodeNative value) <> value.Hash)
        then
            Error(VerificationFailed "BKI206 companion identity does not match canonical content")
        else
            let declarations = encodeDeclarations input.Declarations
            let typeApplications = encodeTypeApplications input.TypeApplications
            let fixedArrays = encodeFixedArrays input.FixedArrays
            let conformances = encodeConformances input.Conformances

            let payloads =
                [ yield "declarations", declarations
                  yield "type-applications", typeApplications
                  yield "fixed-arrays", fixedArrays
                  yield "conformances", conformances

                  for relation in input.Relations do
                      yield $"relations/{ContentHash.value relation.Hash}", encodeRelation relation

                  for capsule in input.Generics do
                      yield $"generics/{ContentHash.value capsule.Hash}", encodeGeneric capsule

                  for target in input.Targets do
                      yield $"targets/{target.Triple}/{ContentHash.value target.Hash}", encodeTarget target

                  match input.Tooling with
                  | Some tooling -> yield $"tooling/{ContentHash.value tooling.Hash}", encodeTooling tooling
                  | None -> ()

                  match input.Native with
                  | Some native -> yield $"native/{ContentHash.value native.Hash}", encodeNative native
                  | None -> () ]

            let references =
                payloads
                |> List.map (fun (name, bytes) -> name, ContentHash.ofBytes bytes)
                |> List.sortBy fst

            let publicContract = inputPublicContract input

            let manifest =
                encodeManifest signer input.Package input.Cohort publicContract references

            writeArchive path (("manifest", manifest) :: payloads)
            |> Result.map (fun () -> publicContract)

    let openBundle (path: string) =
        try
            let info = FileInfo path

            if not info.Exists then
                Error(Malformed $"BKI126 bundle does not exist: {path}")
            elif info.Length > maxArchiveBytes then
                Error(Malformed "BKI127 bundle exceeds size limit")
            else
                use stream =
                    new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)

                if readExact stream magic.Length <> magic then
                    Error(Malformed "BKI128 invalid bundle magic")
                else
                    let count = BinaryPrimitives.ReadInt32LittleEndian(readExact stream 4)

                    if count < 1 || count > maxSections then
                        Error(Malformed "BKI129 invalid section count")
                    else
                        let entries = ResizeArray<SectionEntry>()

                        for _ in 1..count do
                            let nameLength = int (BinaryPrimitives.ReadUInt16LittleEndian(readExact stream 2))

                            if nameLength < 1 || nameLength > 240 then
                                raise (InvalidDataException "BKI130 invalid section name length")

                            let name = utf8.GetString(readExact stream nameLength)
                            let offset = BinaryPrimitives.ReadInt64LittleEndian(readExact stream 8)
                            let length = BinaryPrimitives.ReadInt32LittleEndian(readExact stream 4)
                            let hashText = utf8.GetString(readExact stream 64)

                            match contentHash hashText with
                            | Error _ -> raise (InvalidDataException "BKI131 invalid directory hash")
                            | Ok hash ->
                                entries.Add
                                    { Name = name
                                      Offset = offset
                                      Length = length
                                      Hash = hash }

                        let payloadStart = stream.Position
                        let ordered = entries |> Seq.toList

                        if
                            ordered |> List.map _.Name
                            <> (ordered
                                |> List.map _.Name
                                |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)))
                            || ordered |> List.distinctBy _.Name |> List.length <> ordered.Length
                            || ordered
                               |> List.exists (fun entry ->
                                   not (validateSectionName entry.Name)
                                   || entry.Length < 0
                                   || entry.Length > maxSectionBytes)
                        then
                            Error(Malformed "BKI132 noncanonical or invalid directory")
                        else
                            let mutable expectedOffset = payloadStart
                            let mutable valid = true

                            for entry in ordered do
                                valid <- valid && entry.Offset = expectedOffset
                                expectedOffset <- expectedOffset + int64 entry.Length

                            if not valid || expectedOffset <> info.Length then
                                Error(Malformed "BKI133 overlapping, gapped, or truncated sections")
                            else
                                let parsed =
                                    { ArchivePath = info.FullName
                                      Entries = ordered |> List.map (fun entry -> entry.Name, entry) |> Map.ofList
                                      Manifest = Unchecked.defaultof<_>
                                      Loaded = HashSet<string>(StringComparer.Ordinal) }

                                loadSection parsed "manifest"
                                |> Result.bind decodeManifest
                                |> Result.bind (fun manifest ->
                                    let directoryRefs =
                                        ordered
                                        |> List.filter (fun entry -> entry.Name <> "manifest")
                                        |> List.map (fun entry -> entry.Name, entry.Hash)

                                    if manifest.Sections <> directoryRefs then
                                        Error(HashMismatch "BKI302 manifest/directory references differ")
                                    else
                                        Ok { parsed with Manifest = manifest })
        with
        | :? DecoderFallbackException -> Error(Malformed "BKI104 invalid UTF-8")
        | :? EndOfStreamException -> Error(Malformed "BKI134 truncated bundle")
        | :? InvalidDataException as problem -> Error(Malformed problem.Message)
        | :? IOException as problem -> Error(Malformed $"BKI125 {problem.Message}")

    let authenticate
        (trust: ProjectionTrust)
        (expectedPackage: StableKey)
        (expectedCohort: string)
        (parsed: ParsedBundle)
        =
        if parsed.Manifest.Package <> expectedPackage then
            Error(AuthenticationFailed "BKI402 package identity mismatch")
        elif parsed.Manifest.Cohort <> expectedCohort then
            Error(WrongCohort $"BKI403 expected cohort '{expectedCohort}'")
        elif parsed.Manifest.Authority <> trust.Authority then
            Error(AuthenticationFailed "BKI404 signing authority mismatch")
        else
            let unsigned =
                manifestUnsigned
                    parsed.Manifest.Authority
                    parsed.Manifest.Package
                    parsed.Manifest.Cohort
                    parsed.Manifest.PublicContract
                    parsed.Manifest.Sections

            let valid =
                try
                    use authority = RSA.Create()
                    let mutable read = 0
                    authority.ImportSubjectPublicKeyInfo(trust.PublicKey, &read)

                    authority.VerifyData(
                        utf8.GetBytes unsigned,
                        Convert.FromBase64String parsed.Manifest.Signature,
                        HashAlgorithmName.SHA256,
                        RSASignaturePadding.Pkcs1
                    )
                with
                | :? FormatException
                | :? CryptographicException -> false

            if valid then
                Ok(AuthenticatedBundle parsed)
            else
                Error(AuthenticationFailed "BKI405 manifest signature verification failed")

    let verify (AuthenticatedBundle parsed) =
        loadSection parsed "declarations"
        |> Result.bind decodeDeclarations
        |> Result.bind (fun declarations ->
            loadSection parsed "type-applications"
            |> Result.bind decodeTypeApplications
            |> Result.bind (fun typeApplications ->
                loadSection parsed "fixed-arrays"
                |> Result.bind decodeFixedArrays
                |> Result.bind (fun fixedArrays ->
                    loadSection parsed "conformances"
                    |> Result.bind decodeConformances
                    |> Result.bind (fun conformances ->
                        let duplicateKeys values =
                            values |> List.countBy id |> List.exists (snd >> (<) 1)

                        let declarationKeys = declarations |> List.map _.DeclarationKey
                        let conformanceKeys = conformances |> List.map _.ConformanceKey

                        let duplicateTargetTriples =
                            parsed.Manifest.Sections
                            |> List.choose (fun (name, _) ->
                                let parts = name.Split('/')

                                if parts.Length = 3 && parts[0] = "targets" then
                                    Some parts[1]
                                else
                                    None)
                            |> List.countBy id
                            |> List.exists (snd >> (<) 1)

                        let nativeRequirements =
                            parsed.Manifest.Sections
                            |> List.choose (fun (name, _) ->
                                if name.StartsWith("native/", StringComparison.Ordinal) then
                                    name.Substring("native/".Length) |> ContentHash.tryParse
                                else
                                    None)
                            |> List.map (fun hash ->
                                loadSection parsed $"native/{ContentHash.value hash}"
                                |> Result.bind (decodeNative hash))
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value
                                        |> Result.map (fun companion -> companion.Requirements @ accumulated)))
                                (Ok [])

                        let ffiRequirement (contract: DeclarationContract) =
                            match contract.Shape with
                            | FunctionDeclaration { Ffi = Some ffi } ->
                                if
                                    not ffi.RawFfiAuthenticated || String.IsNullOrWhiteSpace ffi.NativeDependency
                                then
                                    Error(VerificationFailed "BKI239 projected FFI authority is invalid")
                                else
                                    let owner =
                                        StableKey.value contract.ModuleKey |> fun value -> value.Split('/')[0]

                                    StableKey.create $"{owner}/native/{ffi.NativeDependency}"
                                    |> Result.mapError (fun _ ->
                                        VerificationFailed "BKI239 projected FFI native identity is invalid")
                                    |> Result.map Some
                            | _ -> Ok None

                        let ffiRequirements =
                            declarations
                            |> List.map ffiRequirement
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value
                                        |> Result.map (Option.fold (fun values key -> key :: values) accumulated)))
                                (Ok [])

                        if duplicateTargetTriples then
                            Error(VerificationFailed "BKI207 duplicate target triple")
                        elif duplicateKeys declarationKeys || duplicateKeys conformanceKeys then
                            Error(VerificationFailed "BKI203 duplicate semantic identity")
                        else
                            nativeRequirements
                            |> Result.bind (fun nativeRequirements ->
                                ffiRequirements
                                |> Result.bind (fun ffiRequirements ->
                                    let available = Set.ofList nativeRequirements

                                    match ffiRequirements |> List.tryFind (available.Contains >> not) with
                                    | Some missing ->
                                        Error(
                                            VerificationFailed
                                                $"BKI240 projected FFI native requirement is missing: '{StableKey.value missing}'"
                                        )
                                    | None ->
                                        conformanceApplicationKeys
                                            (loadGenericSection parsed)
                                            declarations
                                            conformances
                                        |> Result.bind (fun applications ->
                                            verifySemanticIndex
                                                (fun hash ->
                                                    parsed.Entries.ContainsKey
                                                        $"relations/{ContentHash.value hash}")
                                                (fun hash ->
                                                    parsed.Entries.ContainsKey
                                                        $"generics/{ContentHash.value hash}")
                                                Set.empty
                                                applications
                                                declarations
                                                typeApplications
                                                fixedArrays
                                                conformances)))
                            |> Result.bind (fun () ->
                                let relationReferences =
                                    (declarations |> List.collect _.Relations)
                                    @ (conformances
                                       |> List.collect (fun conformance ->
                                           conformance.AssociatedItems
                                           |> List.choose (function
                                               | _, AssociatedRelationContract hash -> Some hash
                                               | _,
                                                 (AssociatedTypeContract _ | AssociatedConstructorContract _ | AssociatedConstContract _) ->
                                                   None)))

                                let missingRelation =
                                    relationReferences
                                    |> List.distinct
                                    |> List.tryFind (fun relationHash ->
                                        not (
                                            parsed.Entries.ContainsKey
                                                $"relations/{ContentHash.value relationHash}"
                                        ))

                                let actualPublicContract =
                                    publicContractHash
                                        declarations
                                        typeApplications
                                        fixedArrays
                                        (encodeConformances conformances)
                                        relationReferences

                                match missingRelation with
                                | Some relation -> Error(MissingSection $"relations/{ContentHash.value relation}")
                                | None when actualPublicContract <> parsed.Manifest.PublicContract ->
                                    Error(HashMismatch "BKI308 public contract identity mismatch")
                                | None ->
                                    Ok
                                        { Parsed = parsed
                                          Manifest = parsed.Manifest
                                          Declarations = declarations
                                          TypeApplications = typeApplications
                                          FixedArrays = fixedArrays
                                          Conformances = conformances })))))

    let declarations (verified: VerifiedBundle) = verified.Declarations
    let typeApplications (verified: VerifiedBundle) = verified.TypeApplications
    let fixedArrays (verified: VerifiedBundle) = verified.FixedArrays
    let conformances (verified: VerifiedBundle) = verified.Conformances
    let publicContract (verified: VerifiedBundle) = verified.Manifest.PublicContract

    let loadedSections (verified: VerifiedBundle) =
        verified.Parsed.Loaded |> Seq.sort |> Seq.toList

    let targetHashes (verified: VerifiedBundle) =
        verified.Parsed.Entries
        |> Map.keys
        |> Seq.choose (fun name ->
            if name.StartsWith("targets/", StringComparison.Ordinal) then
                let index = name.LastIndexOf('/')
                ContentHash.tryParse (name.Substring(index + 1))
            else
                None)
        |> Seq.toList

    let findDeclaration (key: StableKey) (verified: VerifiedBundle) =
        verified.Declarations |> List.tryFind (fun value -> value.DeclarationKey = key)

    let relationSectionBytes (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"relations/{ContentHash.value hash}"

        match Map.tryFind name verified.Parsed.Entries with
        | Some entry -> Ok entry.Length
        | None -> Error(MissingSection name)

    let loadRelation (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"relations/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind decodeRelation
        |> Result.bind (fun descriptor ->
            let actual =
                encodeRelation { Hash = hash; Descriptor = descriptor } |> ContentHash.ofBytes

            if actual <> hash then
                Error(HashMismatch $"BKI303 relation identity mismatch for '{name}'")
            else
                Ok { Hash = hash; Descriptor = descriptor })

    let loadGeneric (hash: ContentHash) (expectedCohort: string) (verified: VerifiedBundle) =
        let name = $"generics/{ContentHash.value hash}"

        loadGenericSection verified.Parsed hash
        |> Result.bind (fun capsule ->
            let rec nodes values =
                values |> List.collect (fun value -> value :: nodes value.Children)

            let nestedKey prefix category name =
                StableKey.create $"{StableKey.value prefix}/{category}/{name}"
                |> Result.toOption

            let declarationKeys (declaration: DeclarationContract) =
                let nested =
                    match declaration.Shape with
                    | ConstantDeclaration _ -> []
                    | TypeDeclaration shape ->
                        [ yield! shape.GenericParameters |> List.map snd
                          match shape.Kind with
                          | OpaqueContract _ ->
                              yield! nestedKey declaration.DeclarationKey "field" "Value" |> Option.toList
                          | _ -> ()
                          for field in shape.Fields do
                              yield! nestedKey declaration.DeclarationKey "field" field.Name |> Option.toList
                          for case' in shape.Cases do
                              match nestedKey declaration.DeclarationKey "case" case'.Name with
                              | None -> ()
                              | Some caseKey ->
                                  yield caseKey

                                  for field in case'.Fields do
                                      yield! nestedKey caseKey "field" field.Name |> Option.toList ]
                    | TypeAliasDeclaration shape -> shape.GenericParameters |> List.map snd
                    | InterfaceDeclaration shape ->
                        shape.SelfTypeKey :: (shape.GenericParameters |> List.map snd)
                        @ (shape.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                        @ (shape.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                        @ (shape.Methods
                           |> List.collect (fun method' ->
                               method'.MemberKey :: (method'.GenericParameters |> List.map snd)))
                    | FunctionDeclaration shape -> shape.GenericParameters |> List.map snd

                declaration.DeclarationKey :: nested

            let declarationReferences (declaration: DeclarationContract) =
                declaration.Relations |> ignore

                match declaration.Shape with
                | ConstantDeclaration(typeKey, _) -> [ typeKey ]
                | TypeDeclaration shape ->
                    (match shape.Kind with
                     | OpaqueContract key -> [ key ]
                     | CFunctionPointerContract(_, parameters, result) -> result :: parameters
                     | CallableTypeContract(_, _, _, _, _, _, _, _, _, parameters, result, failure, _, _) ->
                         result :: (failure |> Option.toList) @ parameters
                     | _ -> [])
                    @ (shape.Fields |> List.map _.TypeKey)
                    @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey))
                | TypeAliasDeclaration shape -> shape.TargetTypeKey :: (shape.GenericParameters |> List.map snd)
                | FunctionDeclaration shape ->
                    shape.ResultType :: (shape.FailureType |> Option.toList)
                    @ (shape.GenericParameters |> List.map snd)
                    @ (shape.Constraints
                       |> List.collect (fun constraint' ->
                           constraint'.SubjectTypeKey
                           :: constraint'.InterfaceKey
                           :: constraint'.ArgumentTypeKeys))
                    @ (shape.Parameters |> List.map _.TypeKey)
                    @ (shape.TakeFailureDispositions
                       |> List.collect (fun (_, dispositions) ->
                           dispositions
                           |> List.choose (function
                               | ReturnedContract -> None
                               | TransferredContract key
                               | DischargedContract key
                               | EnvironmentDischargedContract key
                               | CommittedContract key
                               | InvokedContract key -> Some key)))
                | InterfaceDeclaration shape ->
                    shape.SelfTypeKey
                    :: (shape.Constraints
                        |> List.collect (fun constraint' ->
                            constraint'.SubjectTypeKey
                            :: constraint'.InterfaceKey
                            :: constraint'.ArgumentTypeKeys))
                    @ (shape.AssociatedTypes
                       |> List.collect (fun (_, key, value) -> key :: Option.toList value))
                    @ (shape.AssociatedConstructors
                       |> List.collect (fun (_, key, _, value) -> key :: Option.toList value))
                    @ (shape.AssociatedConsts |> List.map (fun (_, key, _) -> key))
                    @ (shape.Methods
                       |> List.collect (fun method' ->
                           method'.ResultType :: (method'.FailureType |> Option.toList)
                           @ (method'.Parameters |> List.map _.TypeKey)))

            let allDeclarations = verified.Declarations @ capsule.PrivateDeclarations

            let allTypeApplications =
                (verified.TypeApplications @ capsule.PrivateTypeApplications)

            let allFixedArrays = verified.FixedArrays @ capsule.PrivateFixedArrays

            let allTypeIndex =
                projectedTypeIndex allDeclarations allTypeApplications allFixedArrays

            let dispositionCopy =
                projectedDispositionCopy allDeclarations allTypeApplications allFixedArrays

            let allConformances = (verified.Conformances @ capsule.PrivateConformances)

            let duplicate key values =
                values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

            let publicDeclarationKeys =
                verified.Declarations |> List.collect declarationKeys |> Set.ofList

            let publicSemanticKeys =
                Set.unionMany
                    [ publicDeclarationKeys
                      verified.TypeApplications |> List.map _.TypeKey |> Set.ofList
                      verified.FixedArrays |> List.map _.TypeKey |> Set.ofList
                      verified.Conformances
                      |> List.collect (fun conformance -> conformance.ConformanceKey :: conformance.GenericParameters)
                      |> Set.ofList ]

            let privateDeclarationKeys =
                capsule.PrivateDeclarations |> List.collect declarationKeys |> Set.ofList

            let privateRootDeclarationKeys =
                capsule.PrivateDeclarations |> List.map _.DeclarationKey |> Set.ofList

            let definitionKeys = capsule.Definitions |> List.map _.DefinitionKey |> Set.ofList

            let applicationKeys =
                capsule.Applications |> List.map _.ApplicationKey |> Set.ofList

            let generativeDomains = capsule.Applications |> List.choose _.GenerativeDomain

            let functionReferences =
                (capsule.Definitions
                 |> List.collect (fun definition -> definition.Body |> nodes |> List.collect _.Keys))
                @ (allConformances |> List.collect _.MemberBindings |> List.map snd)
                |> Set.ofList

            let invalidUnreferencedApplication =
                capsule.Applications
                |> List.exists (fun application -> not (functionReferences.Contains application.ApplicationKey))

            let generativeDomainPrefix =
                allDeclarations
                |> List.tryFind (fun declaration -> declaration.DeclarationKey = capsule.DefinitionKey)
                |> Option.map (fun declaration -> StableKey.value declaration.ModuleKey + "/generative/")

            let invalidGenerativeDomainKey =
                generativeDomains
                |> List.exists (fun domain ->
                    match generativeDomainPrefix with
                    | None -> true
                    | Some prefix ->
                        let value = StableKey.value domain

                        not (value.StartsWith(prefix, StringComparison.Ordinal))
                        || not (Regex.IsMatch(value.Substring(prefix.Length), "^(0|[1-9][0-9]*)$")))

            let invalidEscapingGenerativeCallable =
                allDeclarations
                |> List.exists (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration type' ->
                        match type'.Kind with
                        | CallableTypeContract(_, _, true, _, _, _, _, _, _, _, _, _, _, _) ->
                            generativeDomains
                            |> List.exists (fun domain ->
                                projectedTypeContainsIndexed allTypeIndex Map.empty domain declaration.DeclarationKey
                                |> fun (found, exceeded) -> found || exceeded)
                        | CFunctionPointerContract _ ->
                            generativeDomains
                            |> List.exists (fun domain ->
                                projectedTypeContainsIndexed allTypeIndex Map.empty domain declaration.DeclarationKey
                                |> fun (found, exceeded) -> found || exceeded)
                        | _ -> false
                    | _ -> false)

            let occupiedIdentityKeys =
                Set.unionMany
                    [ publicSemanticKeys
                      privateDeclarationKeys
                      capsule.PrivateTypeApplications |> List.map _.TypeKey |> Set.ofList
                      capsule.PrivateFixedArrays |> List.map _.TypeKey |> Set.ofList
                      capsule.PrivateConformances
                      |> List.collect (fun conformance -> conformance.ConformanceKey :: conformance.GenericParameters)
                      |> Set.ofList
                      definitionKeys
                      applicationKeys
                      capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList ]

            let invalidIdentity =
                duplicate (fun (value: GenericDefinition) -> value.DefinitionKey) capsule.Definitions
                || duplicate (fun (value: GenericFunctionApplication) -> value.ApplicationKey) capsule.Applications
                || duplicate (fun (value: DeclarationContract) -> value.DeclarationKey) capsule.PrivateDeclarations
                || duplicate (fun (value: TypeApplicationContract) -> value.TypeKey) capsule.PrivateTypeApplications
                || duplicate (fun (value: FixedArrayContract) -> value.TypeKey) capsule.PrivateFixedArrays
                || duplicate (fun (value: ConformanceContract) -> value.ConformanceKey) capsule.PrivateConformances
                || not (Set.intersect publicSemanticKeys privateRootDeclarationKeys).IsEmpty
                || capsule.PrivateTypeApplications
                   |> List.exists (fun application ->
                       publicSemanticKeys.Contains application.TypeKey
                       || privateRootDeclarationKeys.Contains application.TypeKey)
                || capsule.PrivateFixedArrays
                   |> List.exists (fun array ->
                       publicSemanticKeys.Contains array.TypeKey
                       || privateRootDeclarationKeys.Contains array.TypeKey)
                || capsule.PrivateConformances
                   |> List.exists (fun conformance ->
                       publicSemanticKeys.Contains conformance.ConformanceKey
                       || privateRootDeclarationKeys.Contains conformance.ConformanceKey)
                || not (Set.intersect definitionKeys applicationKeys).IsEmpty
                || not (Set.intersect (generativeDomains |> Set.ofList) occupiedIdentityKeys).IsEmpty
                || invalidGenerativeDomainKey

            let referenced =
                (capsule.Definitions
                 |> List.collect (fun definition ->
                     definition.DefinitionKey :: definition.GenericParameters
                     @ (definition.Parameters |> List.map _.TypeKey)
                     @ [ definition.ResultType ]
                     @ (definition.FailureType |> Option.toList)
                     @ (definition.Constraints
                        |> List.collect (fun constraint' ->
                            constraint'.SubjectTypeKey
                            :: constraint'.InterfaceKey
                            :: constraint'.ArgumentTypeKeys))
                     @ (definition.TakeFailureDispositions
                        |> List.collect (fun (_, dispositions) ->
                            dispositions
                            |> List.choose (function
                                | ReturnedContract -> None
                                | TransferredContract key
                                | DischargedContract key
                                | EnvironmentDischargedContract key
                                | CommittedContract key
                                | InvokedContract key -> Some key)))
                     @ (definition.Body
                        |> nodes
                        |> List.collect (fun node -> node.NodeTypeKey :: node.Keys))))
                @ (capsule.Applications
                   |> List.collect (fun application ->
                       [ application.ApplicationKey; application.TemplateKey ]
                       @ application.ArgumentKeys
                       @ (application.GenerativeDomain |> Option.toList)))
                @ (capsule.PrivateDeclarations
                   |> List.collect (fun declaration -> declarationKeys declaration @ declarationReferences declaration))
                @ (capsule.PrivateTypeApplications
                   |> List.collect (fun application ->
                       application.TypeKey :: application.TemplateKey :: application.ArgumentKeys))
                @ (capsule.PrivateFixedArrays
                   |> List.collect (fun array -> [ array.TypeKey; array.ElementTypeKey ]))
                @ (capsule.PrivateConformances
                   |> List.collect (fun conformance ->
                       conformance.ConformanceKey
                       :: conformance.TargetTypeKey
                       :: conformance.InterfaceKey
                       :: conformance.InterfaceArguments
                       @ (conformance.Constraints
                          |> List.collect (fun prerequisite ->
                              prerequisite.SubjectTypeKey
                              :: prerequisite.InterfaceKey
                              :: prerequisite.ArgumentTypeKeys))
                       @ (conformance.MemberBindings
                          |> List.collect (fun (left, right) -> [ left; right ]))))
                |> Set.ofList

            let declarationsByKey =
                allDeclarations
                |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
                |> Map.ofList

            let allTypeApplicationsByKey =
                allTypeApplications
                |> List.map (fun application -> application.TypeKey, application)
                |> Map.ofList

            let allFixedArraysByKey =
                allFixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

            let typeOwnerKeys =
                Set.union
                    (allDeclarations
                     |> List.choose (fun declaration ->
                         match declaration.Shape with
                         | TypeDeclaration _ -> Some declaration.DeclarationKey
                         | _ -> None)
                     |> Set.ofList)
                    (allTypeApplicationsByKey.Keys |> Set.ofSeq)

            let genericParameterKeys =
                (capsule.Definitions |> List.collect _.GenericParameters)
                @ (allConformances |> List.collect _.GenericParameters)
                |> Set.ofList

            let allowed =
                let applicationKeys =
                    allTypeApplications
                    |> List.collect (fun application ->
                        Map.tryFind application.TemplateKey declarationsByKey
                        |> Option.map (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration shape ->
                                [ for field in shape.Fields do
                                      yield! nestedKey application.TypeKey "field" field.Name |> Option.toList
                                  for case' in shape.Cases do
                                      match nestedKey application.TypeKey "case" case'.Name with
                                      | None -> ()
                                      | Some caseKey ->
                                          yield caseKey

                                          for field in case'.Fields do
                                              yield! nestedKey caseKey "field" field.Name |> Option.toList ]
                            | _ -> [])
                        |> Option.defaultValue [])

                Set.unionMany
                    [ allDeclarations |> List.collect declarationKeys |> Set.ofList
                      (allTypeApplications |> List.map _.TypeKey) @ applicationKeys |> Set.ofList
                      allFixedArrays |> List.map _.TypeKey |> Set.ofList
                      allConformances
                      |> List.collect (fun conformance -> conformance.ConformanceKey :: conformance.GenericParameters)
                      |> Set.ofList
                      capsule.Definitions |> List.map _.DefinitionKey |> Set.ofList
                      capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList
                      capsule.Applications |> List.map _.ApplicationKey |> Set.ofList
                      capsule.Applications |> List.choose _.GenerativeDomain |> Set.ofList ]

            let definitions =
                capsule.Definitions
                |> List.map (fun definition -> definition.DefinitionKey, definition)
                |> Map.ofList

            let isType key =
                BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome
                || allTypeApplicationsByKey.ContainsKey key
                || allFixedArraysByKey.ContainsKey key
                || genericParameterKeys.Contains key
                || (Map.tryFind key declarationsByKey
                    |> Option.exists (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration _
                        | TypeAliasDeclaration _ -> true
                        | _ -> false))

            let isInfallibleFunction key =
                (Map.tryFind key declarationsByKey
                 |> Option.exists (fun declaration ->
                     match declaration.Shape with
                     | FunctionDeclaration function' -> function'.FailureType.IsNone
                     | _ -> false))
                || (Map.tryFind key definitions |> Option.exists (_.FailureType.IsNone))

            let resolvedCapsuleTypeShape =
                resolvedTypeShapeTable allDeclarations allTypeApplications

            let isTakeCallable key =
                resolvedCapsuleTypeShape key
                |> Option.exists (fun shape ->
                    match shape.Kind with
                    | CallableTypeContract(_, _, _, _, _, _, _, Take, _, _, _, _, _, _) -> true
                    | _ -> false)

            let invalidDefinitionContract (definition: GenericDefinition) =
                match Map.tryFind definition.DefinitionKey declarationsByKey with
                | Some declaration ->
                    genericDefinitionMatchesDeclaration hash capsule.DefinitionKey definition declaration
                    |> not
                | None ->
                    definition.DefinitionKey = capsule.DefinitionKey
                    || definition.CompilerPrimitive.IsSome
                    || definition.ConcurrencyPrimitive.IsSome
                    || definition.RuntimeLinkRole.IsSome
                    || definition.EntersRuntimeHost
                    || definition.UnsafeCallerObligation

            let invalidDefinitionContractKey =
                capsule.Definitions
                |> List.tryFind invalidDefinitionContract
                |> Option.map _.DefinitionKey

            let functionApplicationsByKey =
                capsule.Applications
                |> List.map (fun application -> application.ApplicationKey, application)
                |> Map.ofList

            let functionUnsafeCache = Dictionary<StableKey, bool option>()
            let mutable functionUnsafeWork = 0

            let functionUnsafe key =
                match functionUnsafeCache.TryGetValue key with
                | true, result -> result
                | _ ->
                    let path = ResizeArray<StableKey>()
                    let visiting = HashSet<StableKey>()
                    let mutable current = Some key
                    let mutable result = None
                    let mutable done' = false

                    while current.IsSome && not done' do
                        functionUnsafeWork <- functionUnsafeWork + 1

                        if functionUnsafeWork > 1048576 then
                            done' <- true
                        else
                            let candidate = current.Value

                            match functionUnsafeCache.TryGetValue candidate with
                            | true, cached ->
                                result <- cached
                                done' <- true
                            | _ when not (visiting.Add candidate) -> done' <- true
                            | _ ->
                                path.Add candidate

                                match Map.tryFind candidate definitions with
                                | Some definition ->
                                    result <- Some definition.UnsafeCallerObligation
                                    done' <- true
                                | None ->
                                    match Map.tryFind candidate declarationsByKey with
                                    | Some { Shape = FunctionDeclaration contract } ->
                                        result <- Some contract.UnsafeCallerObligation
                                        done' <- true
                                    | _ ->
                                        current <-
                                            Map.tryFind candidate functionApplicationsByKey |> Option.map _.TemplateKey

                                        if current.IsNone then
                                            done' <- true

                    for candidate in path do
                        functionUnsafeCache[candidate] <- result

                    result

            let callableUnsafe key =
                resolvedCapsuleTypeShape key
                |> Option.bind (fun shape ->
                    match shape.Kind with
                    | CallableTypeContract(unsafe', _, _, _, _, _, _, _, _, _, _, _, _, _) -> Some unsafe'
                    | _ -> None)

            let validUnsafeCallEvidence required owner target category (node: GenericHirNode) =
                match required, node.Numbers, node.Texts with
                | false, [], [] -> true
                | true, [ start; length ], [ evidenceOwner; evidenceTarget; evidenceCategory; reason ] ->
                    start >= 0L
                    && start <= int64 Int32.MaxValue
                    && length >= 0L
                    && length <= int64 Int32.MaxValue
                    && evidenceOwner = StableKey.value owner
                    && evidenceTarget = StableKey.value target
                    && evidenceCategory = category
                    && not (String.IsNullOrWhiteSpace reason)
                | _ -> false

            let invalidUnsafeCallEvidence =
                capsule.Definitions
                |> List.tryPick (fun definition ->
                    definition.Body
                    |> nodes
                    |> List.tryFind (fun node ->
                        match node.Kind, node.Keys, node.Children with
                        | "call", target :: _, _
                        | "function.address", [ target ], _ ->
                            functionUnsafe target
                            |> Option.forall (fun required ->
                                not (
                                    validUnsafeCallEvidence required definition.DefinitionKey target "function" node
                                ))
                        | "callable.call", _, callable :: _ ->
                            callableUnsafe callable.NodeTypeKey
                            |> Option.forall (fun required ->
                                not (
                                    validUnsafeCallEvidence
                                        required
                                        definition.DefinitionKey
                                        callable.NodeTypeKey
                                        "callable"
                                        node
                                ))
                        | _ -> false))

            let scopedTypeEscapes substitutions forbiddenTypes (definition: GenericDefinition) =
                let containsForbidden key =
                    forbiddenTypes
                    |> List.exists (fun marker ->
                        projectedTypeContainsIndexed allTypeIndex substitutions marker key
                        |> fun (found, exceeded) -> found || exceeded)

                definition.Body
                |> nodes
                |> List.exists (fun node ->
                    if node.Kind = "closed-thunk.capture" then
                        node.Children |> List.exists (_.NodeTypeKey >> containsForbidden)
                    elif node.Kind = "opaque-pack" || node.Kind = "erased-pack" then
                        node.Keys |> List.tryHead |> Option.exists containsForbidden
                    else
                        false)

            let invalidGenerativeDefinition (definition: GenericDefinition) =
                let declaration = Map.tryFind definition.DefinitionKey declarationsByKey

                let constructorParameters =
                    declaration |> Option.map _.ConstructorParameters |> Option.defaultValue []

                let exactOwner =
                    declaration
                    |> Option.bind (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration _ -> tryExactProjectedOwner typeOwnerKeys declaration
                        | _ -> None)

                let forbiddenScopedTypes =
                    [ yield! generativeDomains
                      yield! definition.GenerativeParameter |> Option.toList ]
                    |> List.distinct

                not (
                    validProjectedGenerativeContract
                        allDeclarations
                        allTypeApplications
                        allFixedArrays
                        (Some allTypeIndex)
                        constructorParameters
                        exactOwner
                        definition.GenericParameters
                        definition.GenerativeParameter
                        definition.ConcurrencyPrimitive
                        definition.Parameters
                        definition.TakeFailureDispositions
                        definition.ResultType
                        definition.FailureType
                        definition.Constraints
                )
                || (definition.GenerativeParameter.IsSome && exactOwner.IsNone)
                || scopedTypeEscapes Map.empty forbiddenScopedTypes definition

            let invalidDefinitionAccess (definition: GenericDefinition) =
                let hasReceiver =
                    definition.Parameters
                    |> List.tryHead
                    |> Option.exists (fun parameter -> parameter.Name = "self")

                let parameterArray = List.toArray definition.Parameters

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

                definition.Accesses
                <> (definition.Accesses |> AccessSummary.create |> AccessSummary.accesses)
                || not (
                    validBoundaryPlacePaths
                        allDeclarations
                        allTypeApplications
                        hasReceiver
                        definition.Parameters
                        (definition.Accesses |> List.map _.Target)
                )
                || (definition.Accesses
                    |> List.exists (fun access ->
                        match access.AccessKind, mode access.Target with
                        | AccessLook, Some _
                        | AccessRetain, Some _
                        | AccessChange, Some Change
                        | AccessChange, Some Take
                        | AccessInvalidate, Some Change
                        | AccessInvalidate, Some Take
                        | AccessTake, Some Take -> false
                        | _ -> true))

            let invalidDefinitionDispositions (definition: GenericDefinition) =
                let parameterArray = List.toArray definition.Parameters

                let takeIndices =
                    definition.Parameters
                    |> List.indexed
                    |> List.choose (fun (index, parameter) ->
                        if parameter.Mode = Take && not (dispositionCopy parameter.TypeKey) then
                            Some index
                        else
                            None)

                let rows = definition.TakeFailureDispositions

                (if definition.FailureType.IsSome then
                     rows |> List.map fst <> takeIndices
                 else
                     not rows.IsEmpty)
                || rows <> (rows |> List.distinct |> List.sort)
                || (rows
                    |> List.exists (fun (index, dispositions) ->
                        if index < 0 || index >= parameterArray.Length then
                            true
                        else
                            let parameter = parameterArray[index]

                            dispositions.IsEmpty
                            || dispositions <> (dispositions |> List.distinct |> List.sort)
                            || (dispositions
                                |> List.exists (
                                    validDispositionCategory
                                        isType
                                        isInfallibleFunction
                                        isTakeCallable
                                        false
                                        parameter.TypeKey
                                    >> not
                                ))))

            let invalidDefinition =
                capsule.Definitions
                |> List.exists (fun definition ->
                    definition.Body.IsEmpty
                    || invalidGenerativeDefinition definition
                    || invalidDefinitionAccess definition
                    || invalidDefinitionDispositions definition
                    || (definition.GenerativeParameter
                        |> Option.exists (fun marker -> definition.GenericParameters |> List.contains marker |> not))
                    || ((definition.Parameters
                         |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                         |> List.length) > 1)
                    || (definition.Parameters
                        |> List.exists (fun parameter ->
                            let builtin key =
                                BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

                            let allocator = builtin parameter.TypeKey = Some BuiltinTypeIdentity.Allocator

                            let constrainedAllocator =
                                definition.Constraints
                                |> List.exists (fun constraint' ->
                                    constraint'.SubjectTypeKey = parameter.TypeKey
                                    && builtin constraint'.InterfaceKey = Some BuiltinTypeIdentity.Allocator
                                    && constraint'.ArgumentTypeKeys.IsEmpty)

                            match parameter.Role with
                            | Ordinary -> allocator && parameter.Mode <> Look
                            | UsingCapability -> allocator || parameter.Mode <> Look
                            | StorageDestination ->
                                (not allocator && not constrainedAllocator) || parameter.Mode <> Look))
                    || not (
                        let hasReceiver =
                            definition.Parameters
                            |> List.tryHead
                            |> Option.exists (fun parameter -> parameter.Name = "self")

                        validLockOrderPathsIndexed
                            declarationsByKey
                            allTypeApplicationsByKey
                            hasReceiver
                            definition.Parameters
                            definition.LockOrder
                    ))

            let invalidGenerativeApplications =
                invalidEscapingGenerativeCallable
                || not (ScopedRuntimeDomain.areFresh generativeDomains)
                || (capsule.Applications
                    |> List.exists (fun application ->
                        let marker =
                            Map.tryFind application.TemplateKey definitions
                            |> Option.bind _.GenerativeParameter
                            |> Option.orElseWith (fun () ->
                                Map.tryFind application.TemplateKey declarationsByKey
                                |> Option.bind (fun declaration ->
                                    match declaration.Shape with
                                    | FunctionDeclaration contract -> contract.GenerativeParameter
                                    | _ -> None))

                        let parameters =
                            Map.tryFind application.TemplateKey definitions
                            |> Option.map _.GenericParameters
                            |> Option.orElseWith (fun () ->
                                Map.tryFind application.TemplateKey declarationsByKey
                                |> Option.bind (fun declaration ->
                                    match declaration.Shape with
                                    | FunctionDeclaration contract ->
                                        Some(contract.GenericParameters |> List.map snd)
                                    | _ -> None))
                            |> Option.defaultValue []

                        let markerIndex =
                            marker
                            |> Option.bind (fun marker -> parameters |> List.tryFindIndex ((=) marker))

                        let expected =
                            markerIndex
                            |> Option.bind (fun index -> application.ArgumentKeys |> List.tryItem index)

                        let leakedDomain =
                            match markerIndex, application.GenerativeDomain with
                            | Some index, Some _ ->
                                application.ArgumentKeys
                                |> List.indexed
                                |> List.exists (fun (argumentIndex, argument) ->
                                    argumentIndex <> index
                                    && (generativeDomains
                                        |> List.exists (fun domain ->
                                            projectedTypeContainsIndexed allTypeIndex Map.empty domain argument
                                            |> fun (found, exceeded) -> found || exceeded)))
                            | None, None -> false
                            | _ -> true

                        let instantiatedScopedTypeEscape =
                            match Map.tryFind application.TemplateKey definitions with
                            | Some definition when
                                definition.GenericParameters.Length = application.ArgumentKeys.Length
                                ->
                                let substitutions =
                                    List.zip definition.GenericParameters application.ArgumentKeys |> Map.ofList

                                scopedTypeEscapes substitutions generativeDomains definition
                            | _ -> false

                        application.ApplicationKey
                        <> genericFunctionApplicationKey application.TemplateKey application.ArgumentKeys
                        || application.GenerativeDomain <> expected
                        || leakedDomain
                        || instantiatedScopedTypeEscape))

            let invalidDefinitionRelations =
                capsule.Definitions
                |> List.exists (fun definition ->
                    definition.Relations
                    |> List.map (fun hash -> loadRelation hash verified)
                    |> collect
                    |> Result.bind (
                        List.collect (_.Descriptor >> RelationDescriptor.relations)
                        >> RelationDescriptor.create
                        >> Result.map ignore
                        >> Result.mapError (fun _ -> VerificationFailed "BKI205 invalid generic relation composition")
                    )
                    |> Result.isError)

            let invalidPrimitiveDefinition =
                capsule.Definitions |> List.exists (_.CompilerPrimitive >> Option.isSome)

            let privateIndex =
                verifySemanticIndex
                    (fun relation ->
                        match loadRelation relation verified with
                        | Ok _ -> true
                        | Error _ -> false)
                    (fun generic ->
                        generic = hash
                        || verified.Parsed.Entries.ContainsKey $"generics/{ContentHash.value generic}")
                    (Set.union
                        (capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList)
                        (Set.union
                            (capsule.Applications |> List.choose _.GenerativeDomain |> Set.ofList)
                            (capsule.PrivateConformances |> List.collect _.GenericParameters |> Set.ofList)))
                    (Set.ofList (
                        (capsule.Definitions |> List.map _.DefinitionKey)
                        @ (capsule.Applications |> List.map _.ApplicationKey)
                    ))
                    allDeclarations
                    allTypeApplications
                    allFixedArrays
                    allConformances

            let invalidPrivateConformance =
                capsule.PrivateConformances
                |> List.map (
                    verifyConformanceSemanticsIndexed
                        (fun relation -> loadRelation relation verified |> Result.toOption |> Option.map _.Descriptor)
                        declarationsByKey
                        allTypeApplications
                        allFixedArrays
                        (capsule.Definitions
                         |> List.map (fun definition -> definition.DefinitionKey, definition)
                         |> Map.ofList)
                        capsule.Applications
                        allConformances
                )
                |> collect
                |> Result.map ignore

            if capsule.Cohort <> expectedCohort || capsule.Cohort <> verified.Manifest.Cohort then
                Error(WrongCohort "BKI405 generic capsule cohort mismatch")
            elif
                capsule.PrivateClosure |> List.distinct |> List.length
                <> capsule.PrivateClosure.Length
            then
                Error(VerificationFailed "BKI204 duplicate generic private closure identity")
            elif
                capsule.RelationInputs @ (capsule.Definitions |> List.collect _.Relations)
                |> List.distinct
                |> List.exists (fun relation ->
                    match loadRelation relation verified with
                    | Ok _ -> false
                    | Error _ -> true)
            then
                Error(VerificationFailed "BKI205 generic capsule references an unverified relation")
            elif capsule.PrivateClosure |> List.exists (referenced.Contains >> not) then
                Error(VerificationFailed "BKI208 generic capsule private closure is not closed by verified IR")
            elif
                not (definitions.ContainsKey capsule.DefinitionKey)
                || invalidDefinition
                || invalidPrimitiveDefinition
            then
                Error(VerificationFailed "BKI229 generic capsule has invalid executable definitions")
            elif invalidDefinitionContractKey.IsSome then
                Error(
                    VerificationFailed
                        $"BKI229 generic public contract disagrees with its executable definition: {StableKey.value invalidDefinitionContractKey.Value}"
                )
            elif invalidUnsafeCallEvidence.IsSome then
                let node = invalidUnsafeCallEvidence.Value

                let target =
                    node.Keys
                    |> List.tryHead
                    |> Option.map StableKey.value
                    |> Option.defaultValue "<callable>"

                Error(VerificationFailed $"BKI229 generic HIR unsafe call evidence is invalid: {node.Kind}:{target}")
            elif invalidDefinitionRelations then
                Error(VerificationFailed "BKI205 generic capsule has invalid relation composition")
            elif invalidGenerativeApplications then
                Error(VerificationFailed "BKI229 generic capsule has invalid generative application metadata")
            elif invalidIdentity then
                Error(VerificationFailed "BKI217 generic capsule has duplicate or colliding semantic identity")
            elif invalidUnreferencedApplication then
                Error(VerificationFailed "BKI229 generic capsule contains an unreachable function application")
            elif Result.isError privateIndex then
                privateIndex
                |> Result.mapError (fun problem ->
                    VerificationFailed $"{problem}: generic capsule '{StableKey.value capsule.DefinitionKey}'")
                |> Result.map (fun () -> capsule)
            elif Result.isError invalidPrivateConformance then
                invalidPrivateConformance |> Result.map (fun () -> capsule)
            elif
                referenced
                |> Set.exists (fun key ->
                    not (allowed.Contains key)
                    && not (BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome)
                    && (StableKey.value key)
                        .StartsWith(StableKey.value verified.Manifest.Package + "/", StringComparison.Ordinal))
            then
                let undeclared =
                    referenced
                    |> Set.filter (fun key ->
                        not (allowed.Contains key)
                        && not (BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome)
                        && (StableKey.value key)
                            .StartsWith(StableKey.value verified.Manifest.Package + "/", StringComparison.Ordinal))
                    |> Set.toList
                    |> List.map StableKey.value
                    |> String.concat ", "

                Error(
                    VerificationFailed $"BKI217 generic capsule references undeclared semantic identity: {undeclared}"
                )
            else
                Ok capsule)

    let rehydrateGenericBody
        (definitionKey: StableKey)
        (resolveType: StableKey -> TypeId option)
        (resolveFunction: StableKey -> FunctionId option)
        (resolveInterface: StableKey -> InterfaceId option)
        (resolveField: StableKey -> FieldId option)
        (resolveCase: StableKey -> CaseId option)
        (allocateLocal: unit -> LocalId)
        (allocateCleanup: unit -> CleanupId)
        (parameters: HirParameter list)
        (body: GenericHirNode list)
        =
        let locals = Dictionary<int64, LocalId>()
        let cleanups = Dictionary<int64, CleanupId>()
        let unsafeCalls = ResizeArray<HirUnsafeCallSite>()

        parameters
        |> List.iteri (fun index parameter -> locals[int64 index] <- parameter.LocalId)

        let local index =
            if index < 0L || index > int64 maxRows then
                Error(VerificationFailed "BKI229 generic HIR local ordinal is invalid")
            else
                match locals.TryGetValue index with
                | true, value -> Ok value
                | false, _ ->
                    let value = allocateLocal ()
                    locals.Add(index, value)
                    Ok value

        let cleanup index =
            if index < 0L || index > int64 maxRows then
                Error(VerificationFailed "BKI229 generic HIR cleanup ordinal is invalid")
            else
                match cleanups.TryGetValue index with
                | true, value -> Ok value
                | false, _ ->
                    let value = allocateCleanup ()
                    cleanups.Add(index, value)
                    Ok value

        let optionalCleanup index =
            if index = -1L then
                Ok None
            else
                cleanup index |> Result.map Some

        let required resolver label key =
            resolver key
            |> Option.map Ok
            |> Option.defaultValue (
                Error(VerificationFailed $"BKI229 generic HIR {label} identity '{StableKey.value key}' is unavailable")
            )

        let origin = TextRange.create 0 0

        let unsafeEvidence
            (start: int64)
            (length: int64)
            (proofFlags: bool list)
            (moduleName: string)
            (declarationName: string)
            (category: string)
            (reason: string)
            =
            if
                start < 0L
                || start > int64 Int32.MaxValue
                || length < 0L
                || length > int64 Int32.MaxValue
                || String.IsNullOrWhiteSpace moduleName
                || String.IsNullOrWhiteSpace declarationName
                || category <> Ffi.unsafeCategoryName RawViewReconstruction
                || reason.Trim().Length = 0
            then
                Error(VerificationFailed "BKI229 generic HIR unsafe evidence is invalid")
            else
                match proofFlags with
                | [ provenance; alignment; extent; initialization ] ->
                    Ok
                        { Site =
                            UnsafeSiteId.create
                                moduleName
                                declarationName
                                RawViewReconstruction
                                (TextRange.create (int start) (int length))
                          Reason = reason
                          AssertedProofClasses =
                            [ provenance, ProvenanceProof
                              alignment, AlignmentProof
                              extent, ExtentProof
                              initialization, InitializationProof ]
                            |> List.choose (fun (asserted, proof) -> if asserted then Some proof else None)
                            |> Set.ofList }
                | _ -> Error(VerificationFailed "BKI229 generic HIR unsafe proof set is invalid")

        let mode =
            function
            | "look" -> Ok Look
            | "change" -> Ok Change
            | "take" -> Ok Take
            | _ -> Error(VerificationFailed "BKI229 generic HIR passing mode is invalid")

        let unsafeCallEvidence target targetKey category numbers texts =
            match numbers, texts with
            | [], [] -> Ok origin
            | [ start; length ], [ evidenceOwner; evidenceTarget; evidenceCategory; reason ] ->
                if
                    start >= 0L
                    && start <= int64 Int32.MaxValue
                    && length >= 0L
                    && length <= int64 Int32.MaxValue
                    && evidenceOwner = StableKey.value definitionKey
                    && evidenceTarget = StableKey.value targetKey
                    && evidenceCategory = category
                    && not (String.IsNullOrWhiteSpace reason)
                then
                    let site =
                        { Target = target
                          Origin = TextRange.create (int start) (int length)
                          Reason = reason }

                    unsafeCalls.Add site
                    Ok site.Origin
                else
                    Error(VerificationFailed "BKI229 generic HIR unsafe call evidence is invalid")
            | _ -> Error(VerificationFailed "BKI229 generic HIR unsafe call evidence is invalid")

        let unary =
            function
            | "negate" -> Some HirNegate
            | "not" -> Some HirNot
            | "usize-from-u8" -> Some HirUSizeFromU8
            | "usize-from-u32" -> Some HirUSizeFromU32
            | "u32-truncate-usize" -> Some HirU32TruncateUSize
            | "u16-from-u8" -> Some HirU16FromU8
            | "i32-truncate-u32" -> Some HirI32TruncateU32
            | "c-size-from-usize" -> Some HirCSizeFromUSize
            | "usize-truncate-i64" -> Some HirUSizeTruncateI64
            | "null-pointer" -> Some HirNullPointer
            | "pointer-nullable" -> Some HirPointerNullable
            | "pointer-is-not-null" -> Some HirPointerIsNotNull
            | "view-read" -> Some HirViewRead
            | "pointer-read" -> Some HirPointerRead
            | "pointer-take" -> Some HirPointerTake
            | "owned-array-pointer" -> Some HirOwnedArrayAsPointer
            | "pointer-reinterpret" -> Some HirPointerReinterpret
            | "assume-non-null" -> Some HirAssumeNonNull
            | "out-take" -> Some HirOutTake
            | "assume-init" -> Some HirAssumeInit
            | "uninit-create" -> Some HirUninitCreate
            | "string-byte-count" -> Some HirStringByteCount
            | "box-get" -> Some HirBoxGet
            | "box-get-mut" -> Some HirBoxGetMut
            | "shared-get" -> Some HirSharedGet
            | "shared-retain" -> Some HirSharedRetain
            | "shared-downgrade" -> Some HirSharedDowngrade
            | "shared-release" -> Some HirSharedRelease
            | "weak-upgrade" -> Some HirWeakUpgrade
            | "weak-release" -> Some HirWeakRelease
            | "span-count" -> Some HirSpanCount
            | "mutable-span-count" -> Some HirMutableSpanCount
            | "mutable-span-as-span" -> Some HirMutableSpanAsSpan
            | "span-as-pointer" -> Some HirSpanAsPointer
            | "mutable-span-as-pointer" -> Some HirMutableSpanAsPointer
            | "string-as-bytes" -> Some HirStringAsBytes
            | "span-utf8-view" -> Some HirSpanUtf8View
            | "span-iter" -> Some HirSpanIter
            | "mutable-span-iter" -> Some HirMutableSpanIter
            | "mutable-span-mut" -> Some HirMutableSpanMut
            | "span-next" -> Some HirSpanNext
            | "mutable-span-next" -> Some HirMutableSpanNext
            | "fixed-array-count" -> Some HirFixedArrayCount
            | "fixed-array-as-span" -> Some HirFixedArrayAsSpan
            | "fixed-array-as-mutable-span" -> Some HirFixedArrayAsMutableSpan
            | "list-count" -> Some HirListCount
            | "list-capacity" -> Some HirListCapacity
            | "list-is-empty" -> Some HirListIsEmpty
            | "list-as-span" -> Some HirListAsSpan
            | "list-as-mutable-span" -> Some HirListAsMutableSpan
            | "list-into-iter" -> Some HirListIntoIter
            | "list-next" -> Some HirListNext
            | "owned-array-from-list" -> Some HirOwnedArrayFromList
            | "small-list-create" -> Some HirSmallListCreate
            | "small-list-discharge-remaining" -> Some HirSmallListDischargeRemaining
            | "list-discharge-remaining" -> Some HirListDischargeRemaining
            | "small-list-count" -> Some HirSmallListCount
            | "small-list-capacity" -> Some HirSmallListCapacity
            | "small-list-clear" -> Some HirSmallListClear
            | "small-list-into-iter" -> Some HirSmallListIntoIter
            | "small-list-as-span" -> Some HirSmallListAsSpan
            | "small-list-as-mutable-span" -> Some HirSmallListAsMutableSpan
            | _ -> None

        let atomic =
            function
            | "AtomicCreate" -> Some AtomicCreate
            | "AtomicIsAlwaysLockFree" -> Some AtomicIsAlwaysLockFree
            | "AtomicLoad" -> Some AtomicLoad
            | "AtomicStore" -> Some AtomicStore
            | "AtomicExchange" -> Some AtomicExchange
            | "AtomicFetchAdd" -> Some AtomicFetchAdd
            | "AtomicCompareExchange" -> Some AtomicCompareExchange
            | "AtomicCompareExchangeWeak" -> Some AtomicCompareExchangeWeak
            | _ -> None

        let binary =
            function
            | "and" -> Some HirAnd
            | "or" -> Some HirOr
            | "add" -> Some HirAdd
            | "subtract" -> Some HirSubtract
            | "multiply" -> Some HirMultiply
            | "divide" -> Some HirDivide
            | "remainder" -> Some HirRemainder
            | "equal" -> Some HirEqual
            | "not-equal" -> Some HirNotEqual
            | "less" -> Some HirLess
            | "less-equal" -> Some HirLessEqual
            | "greater" -> Some HirGreater
            | "greater-equal" -> Some HirGreaterEqual
            | "pointer-write" -> Some HirPointerWrite
            | "pointer-offset" -> Some HirPointerOffset
            | "string-get-byte-checked" -> Some HirStringGetByteChecked
            | "span-prefix" -> Some HirSpanPrefix
            | "mutable-span-split-at" -> Some HirMutableSpanSplitAt
            | "span-get-checked" -> Some HirSpanGetChecked
            | "mutable-span-get-checked" -> Some HirMutableSpanGetChecked
            | "mutable-span-get-mut-checked" -> Some HirMutableSpanGetMutChecked
            | "fixed-array-get-checked" -> Some HirFixedArrayGetChecked
            | "fixed-array-get-mut-checked" -> Some HirFixedArrayGetMutChecked
            | "fixed-array-index" -> Some HirFixedArrayIndex
            | "fixed-array-into-iter" -> Some HirFixedArrayIntoIter
            | "list-get-checked" -> Some HirListGetChecked
            | "list-add-reserved" -> Some HirListAddReserved
            | "small-list-remove" -> Some HirSmallListRemove
            | "small-list-drain" -> Some HirSmallListDrain
            | _ -> None

        let rec pattern node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "pattern.wildcard", [], [], [], [], [] -> Ok HirWildcard
            | "pattern.binding", [], [ index ], [], [], [] -> local index |> Result.map HirBinding
            | "pattern.i32", [], [ value ], [], [], [] when
                value >= int64 Int32.MinValue && value <= int64 Int32.MaxValue
                ->
                Ok(HirInt32Pattern(int32 value))
            | "pattern.i32-range", [], [ lower; upper ], [ inclusive ], [], [] when
                lower >= int64 Int32.MinValue
                && lower <= int64 Int32.MaxValue
                && upper >= int64 Int32.MinValue
                && upper <= int64 Int32.MaxValue
                ->
                Ok(HirInt32RangePattern(int32 lower, int32 upper, inclusive))
            | "pattern.bool", [], [], [ value ], [], [] -> Ok(HirBooleanPattern value)
            | "pattern.case", [ typeKey; caseKey ], [], [], [], children ->
                required resolveType "type" typeKey
                |> Result.bind (fun typeId ->
                    required resolveCase "case" caseKey
                    |> Result.bind (fun caseId ->
                        children
                        |> List.map pattern
                        |> collect
                        |> Result.map (fun values -> HirCasePattern(typeId, caseId, values))))
            | "pattern.product", [ typeKey ], [], [], [], children ->
                required resolveType "type" typeKey
                |> Result.bind (fun typeId ->
                    children
                    |> List.map (fun child ->
                        match child.Kind, child.Keys, child.Numbers, child.Flags, child.Texts, child.Children with
                        | "pattern.field", [ fieldKey ], [], [], [], [ value ] ->
                            required resolveField "field" fieldKey
                            |> Result.bind (fun fieldId -> pattern value |> Result.map (fun value -> fieldId, value))
                        | _ -> Error(VerificationFailed "BKI229 malformed generic HIR product pattern"))
                    |> collect
                    |> Result.map (fun fields -> HirProductPattern(typeId, fields)))
            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR pattern")

        and failure node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "failure.capture", [], [], [], [], [] -> Ok HirCapture
            | "failure.identity", [], [], [], [], [] -> Ok(HirPropagate HirFailureIdentity)
            | "failure.from", [ key ], [], [], [], [] ->
                required resolveFunction "function" key
                |> Result.map (HirFailureFrom >> HirPropagate)
            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR failure")

        and expression node =
            required resolveType "type" node.NodeTypeKey
            |> Result.bind (fun typeId ->
                let finish kind =
                    Ok
                        { Kind = kind
                          Type = typeId
                          Origin = origin }

                let finishAt at kind =
                    finish kind |> Result.map (fun value -> { value with Origin = at })

                match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
                | "i32", [], [ value ], [], [], [] when value >= int64 Int32.MinValue && value <= int64 Int32.MaxValue ->
                    finish (HirInt32Constant(int32 value))
                | "i64", [], [ value ], [], [], [] -> finish (HirInt64Constant value)
                | "unsigned", [], [], [], [ value ], [] ->
                    match UInt64.TryParse value with
                    | true, value -> finish (HirUnsignedConstant value)
                    | _ -> Error(VerificationFailed "BKI229 malformed generic unsigned constant")
                | "string", [], bytes, [], [], [] when bytes |> List.forall (fun value -> value >= 0L && value <= 255L) ->
                    finish (HirStringConstant(bytes |> List.map byte |> List.toArray))
                | "bool", [], [], [ value ], [], [] -> finish (HirBooleanConstant value)
                | "unit", [], [], [], [], [] -> finish HirUnitConstant
                | "local", [], [ index ], [], [], [] -> local index |> Result.bind (HirLocal >> finish)
                | "function.address", [ key ], evidence, [], texts, [] ->
                    required resolveFunction "function" key
                    |> Result.bind (fun target ->
                        unsafeCallEvidence (HirUnsafeFunction target) key "function" evidence texts
                        |> Result.bind (fun at -> finishAt at (HirFunctionAddress target)))
                | "closed-thunk", [ targetKey; resultKey; failureKey ], [], [ hasFailure ], [], children ->
                    required resolveFunction "function" targetKey
                    |> Result.bind (fun target ->
                        required resolveType "result type" resultKey
                        |> Result.bind (fun resultType ->
                            (if hasFailure then
                                 required resolveType "failure type" failureKey |> Result.map Some
                             else
                                 Ok None)
                            |> Result.bind (fun failureType ->
                                children
                                |> List.map (fun child ->
                                    match
                                        child.Kind,
                                        child.Keys,
                                        child.Numbers,
                                        child.Flags,
                                        child.Texts,
                                        child.Children
                                    with
                                    | "closed-thunk.capture", [ fieldKey ], [], [], [], [ capture ] ->
                                        required resolveField "capture field" fieldKey
                                        |> Result.bind (fun field ->
                                            expression capture |> Result.map (fun capture -> field, capture))
                                    | _ -> Error(VerificationFailed "BKI229 malformed closed-thunk capture"))
                                |> collect
                                |> Result.bind (fun captures ->
                                    finish (HirClosedThunk(target, captures, resultType, failureType))))))
                | "transfer", [], [ disarm ], [ retires ], [], [ child ] ->
                    optionalCleanup disarm
                    |> Result.bind (fun disarm ->
                        expression child
                        |> Result.bind (fun child -> finish (HirTransfer(retires, disarm, child))))
                | "pass", [], [ index; disarm ], [ retires ], [ passing ], [ child ] when
                    index >= int64 Int32.MinValue && index <= int64 Int32.MaxValue
                    ->
                    mode passing
                    |> Result.bind (fun passing ->
                        optionalCleanup disarm
                        |> Result.bind (fun disarm ->
                            expression child
                            |> Result.bind (fun child ->
                                finish (HirPass(int index, passing, retires, disarm, child)))))
                | "call", target :: optionalFailureType, evidence, [ hasFailureType; hasFailure ], texts, children ->
                    required resolveFunction "function" target
                    |> Result.bind (fun target ->
                        unsafeCallEvidence (HirUnsafeFunction target) node.Keys.Head "function" evidence texts
                        |> Result.bind (fun at ->
                            (match hasFailureType, optionalFailureType with
                             | false, [] -> Ok None
                             | true, [ failureType ] ->
                                 required resolveType "failure type" failureType |> Result.map Some
                             | _ -> Error(VerificationFailed "BKI229 malformed generic call failure type"))
                            |> Result.bind (fun failureType ->
                                (match hasFailure, children with
                                 | false, children -> Ok(None, children)
                                 | true, failureNode :: children ->
                                     failure failureNode |> Result.map (fun failure -> Some failure, children)
                                 | _ -> Error(VerificationFailed "BKI229 malformed generic call failure"))
                                |> Result.bind (fun (callFailure, arguments) ->
                                    arguments
                                    |> List.map expression
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        finishAt at (HirCall(target, failureType, callFailure, arguments)))))))
                | "callable.call",
                  optionalFailureType,
                  evidence,
                  [ hasFailureType; hasFailure ],
                  texts,
                  callableNode :: children ->
                    (match hasFailureType, optionalFailureType with
                     | false, [] -> Ok None
                     | true, [ failureType ] -> required resolveType "failure type" failureType |> Result.map Some
                     | _ -> Error(VerificationFailed "BKI229 malformed callable failure type"))
                    |> Result.bind (fun failureType ->
                        (match hasFailure, children with
                         | false, children -> Ok(None, children)
                         | true, failureNode :: children ->
                             failure failureNode |> Result.map (fun failure -> Some failure, children)
                         | _ -> Error(VerificationFailed "BKI229 malformed callable failure"))
                        |> Result.bind (fun (callFailure, arguments) ->
                            expression callableNode
                            |> Result.bind (fun callable ->
                                unsafeCallEvidence
                                    (HirUnsafeCallable callable.Type)
                                    callableNode.NodeTypeKey
                                    "callable"
                                    evidence
                                    texts
                                |> Result.bind (fun at ->
                                    arguments
                                    |> List.map expression
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        finishAt
                                            at
                                            (HirCallableCall(callable, failureType, callFailure, arguments)))))))
                | "box-create", [ payloadKey ], [], [], [], failureNode :: arguments ->
                    required resolveType "payload type" payloadKey
                    |> Result.bind (fun payload ->
                        failure failureNode
                        |> Result.bind (fun callFailure ->
                            arguments
                            |> List.map expression
                            |> collect
                            |> Result.bind (fun arguments -> finish (HirBoxCreate(payload, callFailure, arguments)))))
                | "list-reserve", [], [], [], [], [ failureNode; receiver; additional ] ->
                    failure failureNode
                    |> Result.bind (fun callFailure ->
                        expression receiver
                        |> Result.bind (fun receiver ->
                            expression additional
                            |> Result.bind (fun additional ->
                                finish (HirListReserve(receiver, additional, callFailure)))))
                | "list-add",
                  [ rejectedKey; valueFieldKey; errorFieldKey ],
                  [],
                  [ smallList ],
                  [],
                  [ failureNode; receiver; value ] ->
                    required resolveType "rejected type" rejectedKey
                    |> Result.bind (fun rejectedType ->
                        required resolveField "rejected value field" valueFieldKey
                        |> Result.bind (fun valueField ->
                            required resolveField "rejected error field" errorFieldKey
                            |> Result.bind (fun errorField ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression receiver
                                    |> Result.bind (fun receiver ->
                                        expression value
                                        |> Result.bind (fun value ->
                                            finish (
                                                HirListAdd(
                                                    smallList,
                                                    receiver,
                                                    value,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    callFailure
                                                )
                                            )))))))
                | "small-list-set",
                  [ rejectedKey; valueFieldKey; errorFieldKey ],
                  [],
                  [],
                  [],
                  [ failureNode; receiver; index; value ] ->
                    required resolveType "rejected type" rejectedKey
                    |> Result.bind (fun rejectedType ->
                        required resolveField "rejected value field" valueFieldKey
                        |> Result.bind (fun valueField ->
                            required resolveField "rejected error field" errorFieldKey
                            |> Result.bind (fun errorField ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression receiver
                                    |> Result.bind (fun receiver ->
                                        expression index
                                        |> Result.bind (fun index ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                finish (
                                                    HirSmallListSet(
                                                        receiver,
                                                        index,
                                                        value,
                                                        rejectedType,
                                                        valueField,
                                                        errorField,
                                                        callFailure
                                                    )
                                                ))))))))
                | "interface-call",
                  subjectKey :: interfaceKey :: targetKey :: remainingTypeKeys,
                  [ interfaceArgumentCount ],
                  [ hasFailureType; hasFailure ],
                  [],
                  children when
                    interfaceArgumentCount >= 0L
                    && interfaceArgumentCount <= int64 remainingTypeKeys.Length
                    ->
                    let interfaceArgumentKeys, optionalFailureType =
                        remainingTypeKeys |> List.splitAt (int interfaceArgumentCount)

                    required resolveType "subject type" subjectKey
                    |> Result.bind (fun subject ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            required resolveFunction "function" targetKey
                            |> Result.bind (fun target ->
                                interfaceArgumentKeys
                                |> List.map (required resolveType "interface argument type")
                                |> collect
                                |> Result.bind (fun interfaceArguments ->
                                    (match hasFailureType, optionalFailureType with
                                     | false, [] -> Ok None
                                     | true, [ failureType ] ->
                                         required resolveType "failure type" failureType |> Result.map Some
                                     | _ ->
                                         Error(
                                             VerificationFailed
                                                 "BKI229 malformed generic interface-call failure type"
                                         ))
                                    |> Result.bind (fun failureType ->
                                        (match hasFailure, children with
                                         | false, children -> Ok(None, children)
                                         | true, failureNode :: children ->
                                             failure failureNode
                                             |> Result.map (fun failure -> Some failure, children)
                                         | _ ->
                                             Error(
                                                 VerificationFailed
                                                     "BKI229 malformed generic interface-call failure"
                                             ))
                                        |> Result.bind (fun (callFailure, arguments) ->
                                            arguments
                                            |> List.map expression
                                            |> collect
                                            |> Result.bind (fun arguments ->
                                                finish (
                                                    HirInterfaceCall(
                                                        subject,
                                                        interfaceId,
                                                        target,
                                                        failureType,
                                                        callFailure,
                                                        arguments,
                                                        interfaceArguments
                                                    )
                                                ))))))))
                | "opaque-pack", [ implementerKey ], [], [], [], [ child ] ->
                    required resolveType "implementer type" implementerKey
                    |> Result.bind (fun implementer ->
                        expression child
                        |> Result.bind (fun child -> finish (HirOpaquePack(implementer, child))))
                | "erased-pack", [ implementerKey; interfaceKey ], [], [], [], [ child ] ->
                    required resolveType "implementer type" implementerKey
                    |> Result.bind (fun implementer ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            expression child
                            |> Result.bind (fun child -> finish (HirErasedPack(implementer, interfaceId, child)))))
                | "atomic", caseKeys, [], [], operation :: orderTexts, operands ->
                    match atomic operation, orderTexts |> List.map AtomicSemantics.tryDecodeOrder with
                    | Some operation, orders when orders |> List.forall Option.isSome ->
                        caseKeys
                        |> List.map (required resolveCase "atomic result case")
                        |> collect
                        |> Result.bind (fun cases ->
                            let resultCases =
                                match cases with
                                | [] -> Some None
                                | [ exchanged; mismatch ] ->
                                    Some(
                                        Some
                                            { Exchanged = exchanged
                                              Mismatch = mismatch
                                              Spurious = None }
                                    )
                                | [ exchanged; mismatch; spurious ] ->
                                    Some(
                                        Some
                                            { Exchanged = exchanged
                                              Mismatch = mismatch
                                              Spurious = Some spurious }
                                    )
                                | _ -> None

                            match resultCases with
                            | None -> Error(VerificationFailed "BKI229 malformed atomic result cases")
                            | Some resultCases ->
                                operands
                                |> List.map expression
                                |> collect
                                |> Result.bind (fun operands ->
                                    finish (
                                        HirAtomicOperation(
                                            operation,
                                            { Orders = orders |> List.choose id
                                              ResultCases = resultCases },
                                            operands
                                        )
                                    )))
                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR atomic operation")
                | "structured-callback-scope", [ targetKey ], [], [], [], operands ->
                    required resolveFunction "structured callback scope primitive" targetKey
                    |> Result.bind (fun target ->
                        operands
                        |> List.map expression
                        |> collect
                        |> Result.bind (fun operands -> finish (HirStructuredCallbackScope(target, operands))))
                | "unary.process-argument-count", [ targetKey ], [], [], [], [ child ] ->
                    required resolveFunction "startup argument primitive" targetKey
                    |> Result.bind (fun target ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(HirProcessArgumentCount target, child))))
                | "unary.process-argument", [ targetKey ], [], [], [], [ child ] ->
                    required resolveFunction "startup argument primitive" targetKey
                    |> Result.bind (fun target ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(HirProcessArgument target, child))))
                | "unary.retained-callback-finish", [ targetKey ], [], [], [], [ child ] ->
                    required resolveFunction "thread primitive" targetKey
                    |> Result.bind (fun target ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(HirRetainedCallbackFinish target, child))))
                | "binary.retained-callback-start", [ targetKey ], [], [], [], [ storage; child ] ->
                    required resolveFunction "retained callback primitive" targetKey
                    |> Result.bind (fun target ->
                        expression storage
                        |> Result.bind (fun storage ->
                            expression child
                            |> Result.bind (fun child ->
                                finish (HirBinary(storage, HirRetainedCallbackStart target, child)))))
                | ("unary.view-from-raw" | "unary.mut-view-from-raw" as kind),
                  [],
                  [ start; length ],
                  proofFlags,
                  [ moduleName; declarationName; category; reason ],
                  [ child ] ->
                    unsafeEvidence start length proofFlags moduleName declarationName category reason
                    |> Result.bind (fun evidence ->
                        expression child
                        |> Result.bind (fun child ->
                            finish (
                                HirUnary(
                                    (if kind = "unary.view-from-raw" then
                                         HirViewFromRaw evidence
                                     else
                                         HirMutViewFromRaw evidence),
                                    child
                                )
                            )
                            |> Result.map (fun expression ->
                                { expression with
                                    Origin = UnsafeSiteId.range evidence.Site })))
                | kind, [], [], [], [], [ child ] when kind.StartsWith("unary.", StringComparison.Ordinal) ->
                    match unary (kind.Substring("unary.".Length)) with
                    | Some operation ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(operation, child)))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR unary operation")
                | "binary.runtime-scope-spawn", [ targetKey ], [], [], [], [ left; right ] ->
                    required resolveFunction "runtime primitive" targetKey
                    |> Result.bind (fun target ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right -> finish (HirBinary(left, HirScopeSpawn target, right)))))
                | "binary.structured-child-start", [ targetKey ], [], [], [], [ left; right ] ->
                    required resolveFunction "structured child start primitive" targetKey
                    |> Result.bind (fun target ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right ->
                                finish (HirBinary(left, HirStructuredChildStart target, right)))))
                | ("binary.span-from-raw" | "binary.mutable-span-from-raw" as kind),
                  [],
                  [ start; length ],
                  proofFlags,
                  [ moduleName; declarationName; category; reason ],
                  [ left; right ] ->
                    unsafeEvidence start length proofFlags moduleName declarationName category reason
                    |> Result.bind (fun evidence ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right ->
                                finish (
                                    HirBinary(
                                        left,
                                        (if kind = "binary.span-from-raw" then
                                             HirSpanFromRaw evidence
                                         else
                                             HirMutableSpanFromRaw evidence),
                                        right
                                    )
                                )
                                |> Result.map (fun expression ->
                                    { expression with
                                        Origin = UnsafeSiteId.range evidence.Site }))))
                | kind, [], [], [], [], [ left; right ] when kind.StartsWith("binary.", StringComparison.Ordinal) ->
                    match binary (kind.Substring("binary.".Length)) with
                    | Some operation ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right -> finish (HirBinary(left, operation, right))))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR binary operation")
                | "product", [ typeKey ], [], [], [], fields ->
                    required resolveType "product type" typeKey
                    |> Result.bind (fun owner ->
                        fields
                        |> List.map (fun field ->
                            match
                                field.Kind, field.Keys, field.Numbers, field.Flags, field.Texts, field.Children
                            with
                            | "field", [ fieldKey ], [], [], [], [ value ] ->
                                required resolveField "field" fieldKey
                                |> Result.bind (fun fieldId ->
                                    expression value |> Result.map (fun value -> fieldId, value))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR product field"))
                        |> collect
                        |> Result.bind (fun fields -> finish (HirProduct(owner, fields))))
                | "fixed-array", [], [], [], [], values ->
                    values
                    |> List.map expression
                    |> collect
                    |> Result.bind (fun values -> finish (HirFixedArray values))
                | "fixed-array-repeat", [], [], [], [ length ], [ value ] ->
                    match System.UInt64.TryParse length with
                    | true, length ->
                        expression value
                        |> Result.bind (fun value -> finish (HirFixedArrayRepeat(value, length)))
                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR fixed-array repeat")
                | "field-get", [ fieldKey ], [], [], [], [ receiver ] ->
                    required resolveField "field" fieldKey
                    |> Result.bind (fun fieldId ->
                        expression receiver
                        |> Result.bind (fun receiver -> finish (HirField(receiver, fieldId))))
                | "sum-case", [ typeKey; caseKey ], [], [], [], values ->
                    required resolveType "sum type" typeKey
                    |> Result.bind (fun owner ->
                        required resolveCase "case" caseKey
                        |> Result.bind (fun caseId ->
                            values
                            |> List.map expression
                            |> collect
                            |> Result.bind (fun values -> finish (HirSumCase(owner, caseId, values)))))
                | "match", [], [ subjectLocal; resultLocal ], [], [], subject :: arms ->
                    local subjectLocal
                    |> Result.bind (fun subjectLocal ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression subject
                            |> Result.bind (fun subject ->
                                arms
                                |> List.map (fun arm ->
                                    match arm.Kind, arm.Keys, arm.Numbers, arm.Flags, arm.Texts, arm.Children with
                                    | "match-arm", [], [], [ false ], [], [ patternNode; value ] ->
                                        pattern patternNode
                                        |> Result.bind (fun pattern ->
                                            expression value
                                            |> Result.map (fun value ->
                                                { Pattern = pattern
                                                  Condition = None
                                                  Value = value
                                                  Origin = origin }))
                                    | "match-arm", [], [], [ true ], [], [ patternNode; condition; value ] ->
                                        pattern patternNode
                                        |> Result.bind (fun pattern ->
                                            expression condition
                                            |> Result.bind (fun condition ->
                                                expression value
                                                |> Result.map (fun value ->
                                                    { Pattern = pattern
                                                      Condition = Some condition
                                                      Value = value
                                                      Origin = origin })))
                                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR match arm"))
                                |> collect
                                |> Result.bind (fun arms ->
                                    finish (HirMatch(subject, subjectLocal, arms, resultLocal))))))
                | "is", [], [ subjectLocal; resultLocal ], [], [], [ subject; patternNode ] ->
                    local subjectLocal
                    |> Result.bind (fun subjectLocal ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression subject
                            |> Result.bind (fun subject ->
                                pattern patternNode
                                |> Result.bind (fun valuePattern ->
                                    finish (HirIs(subject, subjectLocal, valuePattern, resultLocal))))))
                | "fail", [ failureTypeKey ], [ localIndex ], [], [], [ child; failureNode ] ->
                    required resolveType "failure type" failureTypeKey
                    |> Result.bind (fun failureType ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression child
                            |> Result.bind (fun child ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    finish (HirFail(localId, child, failureType, callFailure))))))
                | "catch", [], [ localIndex; resultLocal ], [], [], [ value; handler ] ->
                    local localIndex
                    |> Result.bind (fun localId ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression value
                            |> Result.bind (fun value ->
                                expression handler
                                |> Result.bind (fun handler ->
                                    finish (HirCatch(value, localId, handler, resultLocal))))))
                | "attempt", [ successKey; failureKey ], [ payloadLocal; resultLocal ], [], [], [ value ] ->
                    required resolveCase "success case" successKey
                    |> Result.bind (fun success ->
                        required resolveCase "failure case" failureKey
                        |> Result.bind (fun failureCase ->
                            local payloadLocal
                            |> Result.bind (fun payloadLocal ->
                                local resultLocal
                                |> Result.bind (fun resultLocal ->
                                    expression value
                                    |> Result.bind (fun value ->
                                        finish (
                                            HirAttempt(value, success, failureCase, payloadLocal, resultLocal)
                                        ))))))
                | "try-result",
                  [ successKey; successFieldKey; failureKey; failureFieldKey; failureTypeKey ],
                  [ payloadLocal ],
                  [],
                  [],
                  [ value; failureNode ] ->
                    required resolveCase "success case" successKey
                    |> Result.bind (fun success ->
                        required resolveField "success field" successFieldKey
                        |> Result.bind (fun successField ->
                            required resolveCase "failure case" failureKey
                            |> Result.bind (fun failureCase ->
                                required resolveField "failure field" failureFieldKey
                                |> Result.bind (fun failureField ->
                                    required resolveType "failure type" failureTypeKey
                                    |> Result.bind (fun failureType ->
                                        local payloadLocal
                                        |> Result.bind (fun payloadLocal ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                failure failureNode
                                                |> Result.bind (fun callFailure ->
                                                    finish (
                                                        HirTryResult(
                                                            value,
                                                            success,
                                                            successField,
                                                            failureCase,
                                                            failureField,
                                                            payloadLocal,
                                                            failureType,
                                                            callFailure
                                                        )
                                                    )))))))))
                | "await", [], [], [ false ], [], [ value ] ->
                    expression value
                    |> Result.bind (fun value -> finish (HirAwait(ExplicitAwait, value)))
                | "await", [ targetKey ], [], [ true ], [], [ value ] ->
                    required resolveFunction "function" targetKey
                    |> Result.bind (fun target ->
                        expression value
                        |> Result.bind (fun value -> finish (HirAwait(AwaitForProtocol target, value))))
                | "panic", [], [], [], [], [] -> finish HirPanic
                | "trap", [], [], [], [], [] -> finish HirTrap
                | _ -> Error(VerificationFailed $"BKI229 unsupported generic HIR expression '{node.Kind}'"))

        let rec statement node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "statement.return", [], [ returnLocal ], [], [], [ value ] ->
                local returnLocal
                |> Result.bind (fun returnLocal ->
                    expression value
                    |> Result.map (fun value -> HirReturn(returnLocal, value, origin)))
            | "statement.expression", [], [], [], [], [ value ] ->
                expression value
                |> Result.map (fun value -> HirExpressionStatement(value, origin))
            | "statement.local", [], [ localIndex ], [ mutable' ], [], [ value ] ->
                local localIndex
                |> Result.bind (fun localId ->
                    expression value
                    |> Result.map (fun value -> HirLocalDeclaration(localId, mutable', value, origin)))
            | "statement.assign", [], [ localIndex ], [], [], [ value ] ->
                local localIndex
                |> Result.bind (fun localId ->
                    expression value
                    |> Result.map (fun value -> HirAssignment(localId, value, origin)))
            | "statement.field-assign", [], [], [], [], [ target; value ] ->
                expression target
                |> Result.bind (fun target ->
                    expression value
                    |> Result.map (fun value -> HirFieldAssignment(target, value, origin)))
            | "statement.if", [], [ yesCount ], [], [], condition :: children when
                yesCount >= 0L && yesCount <= int64 children.Length
                ->
                expression condition
                |> Result.bind (fun condition ->
                    let yesNodes, noNodes = children |> List.splitAt (int yesCount)

                    yesNodes
                    |> List.map statement
                    |> collect
                    |> Result.bind (fun yes ->
                        noNodes
                        |> List.map statement
                        |> collect
                        |> Result.map (fun no -> HirIf(condition, yes, no, origin))))
            | "statement.while", [], [], [], [], condition :: body ->
                expression condition
                |> Result.bind (fun condition ->
                    body
                    |> List.map statement
                    |> collect
                    |> Result.map (fun body -> HirWhile(condition, body, origin)))
            | "statement.loop", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirLoop(body, origin))
            | "statement.await-for", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirAwaitFor(body, origin))
            | "statement.break", [], [], [], [], [] -> Ok(HirBreak origin)
            | "statement.continue", [], [], [], [], [] -> Ok(HirContinue origin)
            | "statement.defer", [ targetKey ], [ cleanupIndex ], [], [], captures ->
                required resolveFunction "defer function" targetKey
                |> Result.bind (fun target ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        captures
                        |> List.map (fun capture ->
                            match
                                capture.Kind,
                                capture.Keys,
                                capture.Numbers,
                                capture.Flags,
                                capture.Texts,
                                capture.Children
                            with
                            | "capture", [ typeKey ], [ localIndex; disarmIndex ], [], [ passing ], [] ->
                                local localIndex
                                |> Result.bind (fun localId ->
                                    mode passing
                                    |> Result.bind (fun passing ->
                                        required resolveType "capture type" typeKey
                                        |> Result.bind (fun typeId ->
                                            optionalCleanup disarmIndex
                                            |> Result.map (fun disarm -> localId, passing, typeId, disarm))))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR defer capture"))
                        |> collect
                        |> Result.map (fun captures -> HirDefer(cleanupId, target, captures, origin))))
            | "statement.use", [ targetKey ], [ cleanupIndex; localIndex ], [], [], [ value ] ->
                required resolveFunction "use function" targetKey
                |> Result.bind (fun target ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression value
                            |> Result.map (fun value ->
                                HirUse(cleanupId, localId, StaticCleanupTarget target, value, origin)))))
            | "statement.use-callable", [ typeKey ], [ cleanupIndex; localIndex ], [], [], [ value ] ->
                required resolveType "use callable type" typeKey
                |> Result.bind (fun typeId ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression value
                            |> Result.map (fun value ->
                                HirUse(cleanupId, localId, CallableEnvironmentCleanupTarget typeId, value, origin)))))
            | "statement.block", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirBlock(body, origin))
            | _ -> Error(VerificationFailed $"BKI229 unsupported generic HIR statement '{node.Kind}'")

        body
        |> List.map statement
        |> collect
        |> Result.map (fun statements -> statements, unsafeCalls |> Seq.toList)

    let loadTarget (hash: ContentHash) (triple: string) (verified: VerifiedBundle) =
        let suffix = "/" + ContentHash.value hash

        let matches =
            verified.Parsed.Entries
            |> Map.keys
            |> Seq.filter (fun name ->
                name.StartsWith("targets/", StringComparison.Ordinal)
                && name.EndsWith(suffix, StringComparison.Ordinal))
            |> Seq.toList

        match matches with
        | [ name ] ->
            loadSection verified.Parsed name
            |> Result.bind (fun bytes ->
                if ContentHash.ofBytes bytes <> hash then
                    Error(HashMismatch $"BKI305 target overlay identity mismatch for '{name}'")
                else
                    decodeTarget hash bytes)
            |> Result.bind (fun overlay ->
                let realizedArrays =
                    realizedFixedArrayKeys verified.Declarations verified.TypeApplications verified.FixedArrays

                let targetTypes =
                    tryPublicAbiTypeKeys verified.Declarations verified.TypeApplications verified.FixedArrays

                if overlay.Triple <> triple then
                    Error(WrongTarget $"BKI501 target overlay is for '{overlay.Triple}'")
                else
                    targetTypes
                    |> Result.bind (fun targetTypes ->
                        if overlay.Layouts |> List.map fst |> Set.ofList <> targetTypes then
                            Error(
                                VerificationFailed
                                    "BKI218 target layout coverage differs from the public ABI type set"
                            )
                        elif
                            not (
                                validFixedArrayLayouts
                                    (verified.FixedArrays
                                     |> List.filter (fun array -> realizedArrays.Contains array.TypeKey))
                                    overlay
                            )
                        then
                            Error(VerificationFailed "BKI218 invalid fixed-array target layout")
                        else
                            Ok overlay))
        | [] -> Error(MissingSection $"target/{ContentHash.value hash}")
        | _ -> Error(VerificationFailed "BKI207 duplicate target overlay identity")

    let loadTooling (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"tooling/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI306 tooling identity mismatch for '{name}'")
            else
                decodeTooling hash bytes)

    let loadNative (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"native/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI307 native identity mismatch for '{name}'")
            else
                decodeNative hash bytes)

    let semanticDiff before after =
        ProjectionApiDiff.semanticDiff before after

    let semanticPackageDiff
        beforeDeclarations
        beforeFixedArrays
        beforeConformances
        afterDeclarations
        afterFixedArrays
        afterConformances
        =
        ProjectionApiDiff.semanticPackageDiff
            beforeDeclarations
            beforeFixedArrays
            beforeConformances
            afterDeclarations
            afterFixedArrays
            afterConformances

    let synthesizeDeclaration fixedArrays (declaration: DeclarationContract) =
        let arrays =
            fixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

        let renderType key =
            let dimensions = ResizeArray<uint64>()
            let visited = HashSet<StableKey>()
            let mutable current = key
            let mutable complete = false

            while not complete do
                match Map.tryFind current arrays with
                | Some array when visited.Add current ->
                    dimensions.Add array.Length
                    current <- array.ElementTypeKey
                | _ -> complete <- true

            let name = StableKey.value current

            let baseName =
                BuiltinTypeIdentity.tryParseStableKey name
                |> Option.map BuiltinTypeIdentity.name
                |> Option.defaultValue name

            let rendered = StringBuilder(baseName.Length + dimensions.Count * 8)

            for _ in dimensions do
                rendered.Append('[') |> ignore

            rendered.Append baseName |> ignore

            for length in dimensions |> Seq.rev do
                rendered.Append("; ").Append(length).Append(']') |> ignore

            rendered.ToString()

        let typeName = renderType

        let mode =
            function
            | Look -> "look"
            | Change -> "change"
            | Take -> "take"

        let execution =
            function
            | DirectContract -> "Direct"
            | SelectableContract -> "Selectable"
            | SuspendingContract -> "Suspending"

        let generics values =
            values
            |> List.map fst
            |> function
                | [] -> ""
                | values -> "[" + String.concat ", " values + "]"

        let constraints values =
            values
            |> List.map (fun constraint' ->
                let arguments =
                    constraint'.ArgumentTypeKeys
                    |> List.map typeName
                    |> function
                        | [] -> ""
                        | values -> "[" + String.concat ", " values + "]"

                typeName constraint'.SubjectTypeKey
                + ": "
                + typeName constraint'.InterfaceKey
                + arguments)
            |> function
                | [] -> ""
                | values -> " requires " + String.concat ", " values

        let parameters values =
            values
            |> List.map (fun parameter ->
                (match parameter.Role with
                 | Ordinary -> ""
                 | UsingCapability -> "using "
                 | StorageDestination -> "in: ")
                + mode parameter.Mode
                + " "
                + typeName parameter.TypeKey
                + " "
                + parameter.Name)
            |> String.concat ", "

        let failure value =
            value
            |> Option.map (fun key -> " fails " + typeName key)
            |> Option.defaultValue ""

        let constant =
            function
            | Int32ConstantContract value -> string value
            | Int64ConstantContract value -> string value
            | UnsignedConstantContract value -> string value
            | BooleanConstantContract value -> if value then "true" else "false"
            | UnitConstantContract -> "()"

        let effects isPure noAlloc effectContract mayPanic mayTrap =
            let blocking =
                match effectContract.Blocking with
                | BlockingPolicy.NonBlocking -> "NonBlocking"
                | BlockingPolicy.Blocking -> "Blocking"
                | BlockingPolicy.BlockingUnknown -> "BlockingUnknown"

            " effects["
            + String.concat
                ", "
                [ if isPure then "Pure" else "Impure"
                  if noAlloc then "NoAlloc" else "MayAlloc"
                  "Uses("
                  + (effectContract.Domains |> List.map EffectDomain.name |> String.concat ",")
                  + ")"
                  blocking
                  if mayPanic then "MayPanic" else "NoPanic"
                  if mayTrap then "MayTrap" else "NoTrap" ]
            + "]"

        let interfaceEffects isPure noAlloc effectContract noPanic noTrap =
            effects isPure noAlloc effectContract (not noPanic) (not noTrap)

        let dispositions values =
            values
            |> List.map (fun (index, values) ->
                string index
                + "="
                + (values
                   |> List.map (function
                       | ReturnedContract -> "Returned"
                       | TransferredContract key -> "Transferred(" + typeName key + ")"
                       | DischargedContract key -> "Discharged(" + typeName key + ")"
                       | EnvironmentDischargedContract key -> "EnvironmentDischarged(" + typeName key + ")"
                       | CommittedContract key -> "Committed(" + typeName key + ")"
                       | InvokedContract key -> "Invoked(" + typeName key + ")")
                   |> String.concat "|"))
            |> function
                | [] -> ""
                | values -> " take_failure[" + String.concat ", " values + "]"

        let relations values =
            values
            |> List.map ContentHash.value
            |> function
                | [] -> ""
                | values -> " relations[" + String.concat ", " values + "]"

        match declaration.Shape with
        | TypeDeclaration value ->
            let kind =
                match value.Kind with
                | StructContract -> "struct"
                | ViewStructContract -> "view struct"
                | EnumContract -> "enum"
                | FlagsEnumContract -> "flags enum"
                | UnionContract -> "union"
                | TupleContract _ -> "tuple"
                | OpaqueContract _ -> "opaque"
                | CFunctionPointerContract _ -> "extern function pointer"
                | CallableTypeContract _ -> "callable"

            let members =
                value.Fields
                |> List.map (fun field -> typeName field.TypeKey + " " + field.Name)
                |> fun fields ->
                    fields
                    @ (value.Cases
                       |> List.map (fun case' ->
                           case'.Name
                           + (case'.Fields
                              |> List.map (fun field -> typeName field.TypeKey + " " + field.Name)
                              |> function
                                  | [] -> ""
                                  | fields -> "(" + String.concat ", " fields + ")")))

            let ownership =
                [ if value.MoveOnlyRoot then
                      "move_only"
                  if value.MustDropRoot then
                      "must_drop"
                  if value.NoSendRoot then
                      "no_send"
                  if value.NoSuspendRoot then
                      "no_suspend" ]
                |> function
                    | [] -> ""
                    | values -> " [" + String.concat ", " values + "]"

            let members = String.concat "; " members
            $"{kind} {declaration.Name}{generics value.GenericParameters}{ownership} {{ {members} }}{relations declaration.Relations}"
        | ConstantDeclaration(typeKey, value) -> $"const {declaration.Name}: {typeName typeKey} = {constant value}"
        | TypeAliasDeclaration value ->
            $"type {declaration.Name}{generics value.GenericParameters} = {typeName value.TargetTypeKey}"
        | FunctionDeclaration value ->
            let cleanup = if value.IsCleanup then "@cleanup " else ""
            $"{cleanup}func {declaration.Name}{generics value.GenericParameters}({parameters value.Parameters}): {typeName value.ResultType}{failure value.FailureType}{constraints value.Constraints} // {execution value.Execution}{effects value.Pure value.NoAlloc value.Effects value.MayPanic value.MayTrap}{dispositions value.TakeFailureDispositions}{relations declaration.Relations}"
        | InterfaceDeclaration value ->
            let associated =
                [ yield!
                      value.AssociatedTypes
                      |> List.map (fun (name, key, default') ->
                          "type "
                          + name
                          + ": "
                          + typeName key
                          + (default'
                             |> Option.map (fun value -> " = " + typeName value)
                             |> Option.defaultValue ""))
                  yield!
                      value.AssociatedConsts
                      |> List.map (fun (name, key, value) ->
                          "const "
                          + name
                          + ": "
                          + typeName key
                          + (value |> Option.map (constant >> (+) " = ") |> Option.defaultValue ""))
                  yield!
                      value.AssociatedRelations
                      |> List.map (fun (name, hash) -> "relation " + name + " = " + ContentHash.value hash) ]

            let members =
                value.Methods
                |> List.map (fun method' ->
                    let applications =
                        method'.RelationApplications
                        |> List.map (fun application ->
                            application.Name
                            + "("
                            + relationPlace application.Target
                            + " <- "
                            + relationPlace application.Source
                            + ")")
                        |> function
                            | [] -> ""
                            | values -> " applies[" + String.concat ", " values + "]"

                    $"func {method'.Name}{generics method'.GenericParameters}({parameters method'.Parameters}): {typeName method'.ResultType}{failure method'.FailureType} // {execution method'.Execution}{interfaceEffects method'.Pure method'.NoAlloc method'.Effects method'.NoPanic method'.NoTrap}{dispositions method'.TakeFailureDispositions}{applications}{relations method'.Relations}")
                |> fun members -> associated @ members
                |> String.concat "; "

            $"interface {declaration.Name}{generics value.GenericParameters}{constraints value.Constraints} {{ {members} }}{relations declaration.Relations}"

    let describeRelation descriptor =
        match RelationDescriptor.relations descriptor with
        | [] -> "independent"
        | relations -> relations |> List.map relationAtom |> String.concat "; "
