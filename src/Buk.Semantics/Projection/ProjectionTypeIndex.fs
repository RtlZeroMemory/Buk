// What this file is:
// ProjectionTypeIndex indexes the projected type graph.
// What it does:
// Resolves application shapes, bounded reachability and public ABI array/layout facts.
// Why and how:
// Request-local dictionaries cache only structural facts and charge the original work budgets.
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

module internal ProjectionTypeIndex =
    open ProjectionIdentity
    open ProjectionCodec

    /// Whether a projected type is a directly held write token (an application of
    /// MutView or MutableSpan), which lends exclusive referent authority by Look (OD2b).
    let writeTokenKey (typeApplications: Map<StableKey, TypeApplicationContract>) key =
        Map.tryFind key typeApplications
        |> Option.bind (fun application ->
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey))
        |> Option.exists (function
            | BuiltinTypeIdentity.MutView
            | BuiltinTypeIdentity.MutableSpan -> true
            | _ -> false)

    /// Whether a projected parameter type's write authority is decided only by
    /// substitution (AccessSummary.instantiate): a generic parameter or associated type
    /// slot in `parameters`, or an application of one (`T.Item`).
    let undeterminedKey (typeApplications: Map<StableKey, TypeApplicationContract>) (parameters: Set<StableKey>) key =
        parameters.Contains key
        || Map.tryFind key typeApplications
           |> Option.exists (fun application -> parameters.Contains application.TemplateKey)

    /// The associated type slots of the projected interfaces.
    let associatedSlotKeys (declarations: DeclarationContract seq) =
        declarations
        |> Seq.collect (fun declaration ->
            match declaration.Shape with
            | InterfaceDeclaration value -> value.AssociatedTypes |> List.map (fun (_, slot, _) -> slot)
            | _ -> [])
        |> Set.ofSeq

    let realizedFixedArrayKeys
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        =
        let realized = HashSet<StableKey>()

        BuiltinTypeIdentity.all
        |> List.map (fst >> BuiltinTypeIdentity.stableKey)
        |> List.iter (fun value -> StableKey.create value |> Result.iter (realized.Add >> ignore))

        declarations
        |> List.iter (fun declaration ->
            match declaration.Shape with
            | TypeDeclaration shape when shape.GenericParameters.IsEmpty ->
                match shape.Kind with
                | OpaqueContract _
                | OpaqueInlineContract -> ()
                | ScalarConstantArgumentContract { Kind = ScalarValueContract _ } ->
                    realized.Add declaration.DeclarationKey |> ignore
                | ScalarConstantArgumentContract _ -> ()
                | CFunctionPointerContract _ -> ()
                | _ -> realized.Add declaration.DeclarationKey |> ignore
            | _ -> ())

        let pending = Dictionary<StableKey, int>()
        let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()

        let add key dependencies =
            let dependencies =
                dependencies |> List.distinct |> List.filter (realized.Contains >> not)

            pending[key] <- dependencies.Length

            for dependency in dependencies do
                match dependents.TryGetValue dependency with
                | true, values -> values.Add key
                | false, _ -> dependents[dependency] <- ResizeArray([ key ])

        typeApplications
        |> List.iter (fun application -> add application.TypeKey application.ArgumentKeys)

        fixedArrays
        |> List.iter (fun array -> add array.TypeKey (array.ElementTypeKey :: extentDependencies array.Length))

        let ready = Queue<StableKey>(realized)

        for KeyValue(key, count) in pending do
            if count = 0 && realized.Add key then
                ready.Enqueue key

        while ready.Count > 0 do
            let key = ready.Dequeue()

            match dependents.TryGetValue key with
            | true, values ->
                for dependent in values do
                    pending[dependent] <- pending[dependent] - 1

                    if pending[dependent] = 0 && realized.Add dependent then
                        ready.Enqueue dependent
            | false, _ -> ()

        fixedArrays
        |> List.choose (fun array ->
            if realized.Contains array.TypeKey then
                Some array.TypeKey
            else
                None)
        |> Set.ofList

    let validFixedArrayLayouts fixedArrays (target: TargetOverlay) =
        if
            (target.PointerBits <> 32 && target.PointerBits <> 64)
            || (target.Layouts
                |> List.exists (fun (_, layout) -> layout.Size < 0 || layout.Alignment <= 0))
            || (target.Layouts |> List.map fst |> Set.ofList |> Set.count)
               <> target.Layouts.Length
        then
            false
        else
            let layouts = target.Layouts |> Map.ofList
            let resolved = Dictionary<StableKey, uint64 * int>()

            let builtin key =
                match
                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)
                    |> Option.bind (BuiltinTypeIdentity.primitiveLayout target.PointerBits)
                with
                | Some layout -> Some layout
                | None ->
                    Map.tryFind key layouts
                    |> Option.map (fun value -> uint64 value.Size, value.Alignment)

            let arrays =
                fixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

            let pending = HashSet<StableKey>(arrays.Keys)
            let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()
            let ready = Queue<StableKey>()
            let mutable valid = true

            let resolve key (elementSize, alignment) =
                let array = arrays[key]

                let length =
                    match array.Length with
                    | KnownExtentContract length -> Some length
                    | DependentExtentContract _ -> None

                let stride =
                    if elementSize = 0UL then
                        0UL
                    else
                        ((elementSize + uint64 alignment - 1UL) / uint64 alignment) * uint64 alignment

                if
                    (length.IsNone
                     || (target.PointerBits = 32 && length.Value > uint64 UInt32.MaxValue))
                    || (stride <> 0UL && length.Value > uint64 Int32.MaxValue / stride)
                then
                    valid <- false
                else
                    let expectedSize = stride * length.Value

                    match Map.tryFind key layouts with
                    | Some actual when uint64 actual.Size = expectedSize && actual.Alignment = alignment ->
                        resolved[key] <- expectedSize, alignment
                        pending.Remove key |> ignore
                        ready.Enqueue key
                    | _ -> valid <- false

            for KeyValue(key, array) in arrays do
                if arrays.ContainsKey array.ElementTypeKey then
                    match dependents.TryGetValue array.ElementTypeKey with
                    | true, values -> values.Add key
                    | false, _ -> dependents[array.ElementTypeKey] <- ResizeArray([ key ])
                else
                    match builtin array.ElementTypeKey with
                    | Some element -> resolve key element
                    | None -> valid <- false

            while valid && ready.Count > 0 do
                let key = ready.Dequeue()

                match dependents.TryGetValue key, resolved.TryGetValue key with
                | (true, values), (true, element) -> values |> Seq.iter (fun dependent -> resolve dependent element)
                | _ -> ()

            valid && pending.Count = 0

    let private declarationTypeReferences (declaration: DeclarationContract) =
        match declaration.Shape with
        | TypeDeclaration type' ->
            [ match type'.Kind with
              | ScalarConstantArgumentContract term -> yield! scalarConstantDependencies term
              | OpaqueContract payload -> yield payload
              | TupleContract elements -> yield! elements
              | FailureSetContract members -> yield! members
              | CFunctionPointerContract(_, parameters, result) ->
                  yield result
                  yield! parameters
              | CallableTypeContract { ParameterKeys = parameters
                                       ResultKey = result
                                       FailureKey = failure } ->
                  yield result
                  yield! Option.toList failure
                  yield! parameters
              | _ -> ()
              yield! type'.Fields |> List.map _.TypeKey
              yield! type'.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey)
              yield! Option.toList type'.IntegerRepresentation ]
        | TypeAliasDeclaration alias -> [ alias.TargetTypeKey ]
        | _ -> []

    let trySymbolicTypeKeys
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

        for declaration in declarations do
            match declaration.Shape with
            | TypeDeclaration { Kind = ScalarConstantArgumentContract { Kind = ScalarValueContract _ } } -> ()
            | TypeDeclaration { Kind = ScalarConstantArgumentContract _ } ->
                symbolicTypes.Add declaration.DeclarationKey |> ignore
            | TypeDeclaration shape when not shape.GenericParameters.IsEmpty ->
                symbolicTypes.Add declaration.DeclarationKey |> ignore
            | _ -> ()

        let declarationDependencies =
            declarations
            |> List.map (fun declaration -> declaration.DeclarationKey, declarationTypeReferences declaration)

        let nodeCount =
            int64 typeApplications.Length
            + int64 fixedArrays.Length
            + int64 declarationDependencies.Length

        let edgeCount =
            (typeApplications
             |> List.sumBy (fun application -> int64 application.ArgumentKeys.Length))
            + int64 fixedArrays.Length
            + (declarationDependencies |> List.sumBy (snd >> List.length >> int64))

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

            for owner, dependencies in declarationDependencies do
                dependencies |> List.iter (fun dependency -> depend dependency owner)

            for application in typeApplications do
                application.ArgumentKeys
                |> List.iter (fun argument ->
                    depend argument application.TypeKey

                    // A generic conformance head (`Boxed[T]` of `conform[T] Boxed[T]`)
                    // has no layout: its parameter is a symbolic root.
                    if StableKey.isConformanceParameter argument then
                        symbolicTypes.Add argument |> ignore)

                if not application.HoleIndexes.IsEmpty then
                    symbolicTypes.Add application.TypeKey |> ignore

            for array in fixedArrays do
                depend array.ElementTypeKey array.TypeKey

                extentDependencies array.Length
                |> List.iter (fun key -> depend key array.TypeKey)

                if not (extentDependencies array.Length).IsEmpty then
                    symbolicTypes.Add array.TypeKey |> ignore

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

            symbolicTypes |> Set.ofSeq |> Ok

    let tryPublicAbiTypeKeys declarations typeApplications fixedArrays =
        trySymbolicTypeKeys declarations typeApplications fixedArrays
        |> Result.map (fun symbolicTypes ->
            let realizedArrays =
                realizedFixedArrayKeys declarations typeApplications fixedArrays

            [ yield!
                  declarations
                  |> List.choose (fun declaration ->
                      match declaration.Shape with
                      | TypeDeclaration { Kind = OpaqueContract _ }
                      | TypeDeclaration { Kind = ScalarConstantArgumentContract _ } -> None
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
            |> Set.ofList)

    let publicAbiTypeKeys declarations typeApplications fixedArrays =
        tryPublicAbiTypeKeys declarations typeApplications fixedArrays
        |> Result.defaultWith (fun problem -> invalidOp $"{problem}")

    type ProjectedTypeIndex =
        { Declarations: Map<StableKey, DeclarationContract>
          DeclarationChildren: Map<StableKey, StableKey list>
          EscapingCallableKeys: StableKey list
          Applications: Map<StableKey, TypeApplicationContract>
          Arrays: Map<StableKey, FixedArrayContract>
          Parents: Dictionary<StableKey, ResizeArray<StableKey>>
          Closures: Dictionary<StableKey, HashSet<StableKey>>
          mutable Work: int64
          mutable Exceeded: bool }

    // Immutable lookup maps may be shared; graph budgets and closures always belong
    // to this combined public/private capsule invocation.
    let projectedTypeIndexIndexed
        (declarations: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        (arrays: Map<StableKey, FixedArrayContract>)
        =
        let parents = Dictionary<StableKey, ResizeArray<StableKey>>()
        let mutable edges = 0

        let add child parent =
            edges <- edges + 1

            match parents.TryGetValue child with
            | true, values -> values.Add parent
            | false, _ -> parents[child] <- ResizeArray([ parent ])

        let declarationChildren =
            declarations |> Map.map (fun _ -> declarationTypeReferences)

        let escapingCallableKeys =
            declarations
            |> Map.toList
            |> List.choose (fun (key, declaration) ->
                match declaration.Shape with
                | TypeDeclaration type' ->
                    match type'.Kind with
                    | CallableTypeContract { Escaping = true }
                    | CFunctionPointerContract _ -> Some key
                    | _ -> None
                | _ -> None)

        declarationChildren
        |> Map.iter (fun parent children -> children |> List.iter (fun child -> add child parent))

        applications
        |> Map.iter (fun parent application -> application.ArgumentKeys |> List.iter (fun child -> add child parent))

        arrays
        |> Map.iter (fun parent array ->
            (array.ElementTypeKey :: extentDependencies array.Length)
            |> List.iter (fun child -> add child parent))

        { Declarations = declarations
          DeclarationChildren = declarationChildren
          EscapingCallableKeys = escapingCallableKeys
          Applications = applications
          Arrays = arrays
          Parents = parents
          Closures = Dictionary()
          Work = int64 edges
          Exceeded = edges > 65536 }

    let projectedTypeIndex declarations typeApplications fixedArrays =
        projectedTypeIndexIndexed
            (declarations
             |> List.map (fun (value: DeclarationContract) -> value.DeclarationKey, value)
             |> Map.ofList)
            (typeApplications
             |> List.map (fun (value: TypeApplicationContract) -> value.TypeKey, value)
             |> Map.ofList)
            (fixedArrays
             |> List.map (fun (value: FixedArrayContract) -> value.TypeKey, value)
             |> Map.ofList)

    let projectedTypeContainsIndexed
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

    let tryResolvedTypeShapeIndexed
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
                                    | OpaqueInlineContract -> OpaqueInlineContract
                                    | TupleContract elements -> TupleContract(elements |> List.map replace)
                                    | FailureSetContract members -> FailureSetContract(members |> List.map replace)
                                    | CallableTypeContract callable ->
                                        CallableTypeContract
                                            { callable with
                                                ParameterKeys = callable.ParameterKeys |> List.map replace
                                                ResultKey = replace callable.ResultKey
                                                FailureKey = callable.FailureKey |> Option.map replace }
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

    // One resolution table over prebuilt lookups: its cache and work bound live as long as the
    // returned function, so each caller decides the scope the bound covers.
    let private resolvedTypeShapeLookup
        (byKey: Map<StableKey, DeclarationContract>)
        (applicationsByKey: Map<StableKey, TypeApplicationContract>)
        =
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

    let private declarationsByKey (declarations: DeclarationContract list) =
        declarations
        |> List.map (fun value -> value.DeclarationKey, value)
        |> Map.ofList

    let private applicationsByTypeKey (typeApplications: TypeApplicationContract list) =
        typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

    let private fixedArraysByTypeKey (fixedArrays: FixedArrayContract list) =
        fixedArrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

    let resolvedTypeShapeTable
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        =
        resolvedTypeShapeLookup (declarationsByKey declarations) (applicationsByTypeKey typeApplications)

    let tryResolvedTypeShape declarations typeApplications root =
        resolvedTypeShapeTable declarations typeApplications root

    // One Copy query over prebuilt lookups; the resolution table is fresh for each root.
    let private projectedDispositionCopyQuery
        (byKey: Map<StableKey, DeclarationContract>)
        (applicationsByKey: Map<StableKey, TypeApplicationContract>)
        (fixedArraysByKey: Map<StableKey, FixedArrayContract>)
        (copyBound: CopyBounds<StableKey>)
        root
        =
        let resolvedTypeShape = resolvedTypeShapeLookup byKey applicationsByKey

        // The projection catalog's adapter onto the ownership catalog (BA4): a declared
        // shape is its representation and stored members, as in the binder, HIR and MIR.
        let declaredShape (shape: TypeDeclarationContract) =
            let representation =
                match shape.Kind with
                | OpaqueContract typeKey -> OpaqueRepresentation typeKey
                | _ -> DeclaredRepresentation

            OwnershipObligations.copyShape
                shape.MoveOnlyRoot
                shape.MustDropRoot
                ((shape.Fields |> List.map _.TypeKey)
                 @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey)))
                representation

        // A builtin application's shape comes from its template's identity; its first
        // type argument is its payload (the SmallList capacity is not a member).
        let shape typeKey =
            match Map.tryFind typeKey applicationsByKey, Map.tryFind typeKey fixedArraysByKey with
            | Some application, _ ->
                match BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) with
                | Some identity ->
                    BuiltinRepresentation(identity, List.truncate 1 application.ArgumentKeys)
                    |> OwnershipObligations.copyShape false false []
                    |> Some
                | None -> resolvedTypeShape typeKey |> Option.map declaredShape
            | _,
              Some { Length = KnownExtentContract length
                     ElementTypeKey = element } ->
                Some(OwnershipObligations.fixedArrayCopyShape (KnownExtent length) element)
            | _, Some _ -> None
            | _ -> resolvedTypeShape typeKey |> Option.map declaredShape

        OwnershipObligations.isDispositionCopy
            copyBound
            (StableKey.value >> OwnershipObligations.isCopyScalarKey)
            shape
            root

    /// The proven Copy bound of projected constraint rows (decision GC4): the subjects of the
    /// builtin Copy predicate rows with no arguments. The capsule and index verifiers build
    /// their bounds here, the projected counterpart of GenericBounds.copyBounds.
    let isProjectedCopyRow (constraint': ConstraintContract) =
        BuiltinPredicateIdentity.tryParseStableKey (StableKey.value constraint'.InterfaceKey) = Some
            BuiltinPredicateIdentity.Copy
        && constraint'.ArgumentTypeKeys.IsEmpty

    let projectedCopyBound (constraints: ConstraintContract seq) =
        constraints
        |> Seq.filter isProjectedCopyRow
        |> Seq.map _.SubjectTypeKey
        |> Set.ofSeq
        |> CopyBounds.proven

    /// The Copy bound one declaration's Take-failure rows are re-derived under (IE-04,
    /// BF-G5C): the Copy rows of its own constraints and of every conformance that binds it
    /// as a member, the projected counterpart of the binder's per-template scope. Generic
    /// parameter keys are not unique across a bundle (a member reuses its conformance's
    /// keys, and a forged bundle may reuse any), so a declaration never borrows a bound
    /// from another declaration that shares a key. Staged: the member index is built once.
    let declarationCopyBound (conformances: ConformanceContract seq) =
        let memberConstraints =
            conformances
            |> Seq.collect (fun conformance ->
                conformance.MemberBindings
                |> Seq.map (fun binding -> binding.Target, conformance.Constraints))
            |> Seq.groupBy fst
            |> Seq.map (fun (target, rows) -> target, rows |> Seq.collect snd |> List.ofSeq)
            |> Map.ofSeq

        fun (declarationKey: StableKey) (constraints: ConstraintContract list) ->
            constraints
            @ (Map.tryFind declarationKey memberConstraints |> Option.defaultValue [])
            |> projectedCopyBound

    // `copyBound` holds the generic parameter keys a `requires T: Copy` row proves Copy
    // (decision GC4); any other generic parameter has no shape and is not Copy.
    // Staged: applying the index builds the lookup tables once, and the returned query
    // reuses them for every bound and root. Each root still gets a fresh resolution table,
    // so its cache and work bound cover exactly one query, as when the tables were rebuilt.
    let projectedDispositionCopyIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applicationsByKey: Map<StableKey, TypeApplicationContract>)
        (fixedArraysByKey: Map<StableKey, FixedArrayContract>)
        =
        fun (copyBound: CopyBounds<StableKey>) root ->
            projectedDispositionCopyQuery byKey applicationsByKey fixedArraysByKey copyBound root

    /// Whether a projected type is MustDrop: OwnershipObligations.requiresCleanup over the
    /// projection catalog, as the binder's isMustDrop reads a source type outside every
    /// MustDrop scope (a declared root, or a type storing one, a Shared or Weak claim
    /// included). A key the catalog cannot place carries no cleanup, so a cleanup owner it
    /// would admit is refused (fail-closed). TV-12: the index verifier's `@cleanup` owner rule.
    /// A walk that exhausts requiresCleanup's node or edge bound reads as MustDrop, exactly as the
    /// binder's SEM162 reading does, so producer and verifier agree; refusing there alone would
    /// refuse a library the binder admitted (review r1 P3-5, reported for a ruling).
    let projectedMustDropIndexed
        (byKey: Map<StableKey, DeclarationContract>)
        (applicationsByKey: Map<StableKey, TypeApplicationContract>)
        (fixedArraysByKey: Map<StableKey, FixedArrayContract>)
        =
        fun root ->
            let resolvedTypeShape = resolvedTypeShapeLookup byKey applicationsByKey

            let declaredShape (shape: TypeDeclarationContract) =
                let representation =
                    match shape.Kind with
                    | OpaqueContract typeKey when not shape.InlineOpaque -> OpaqueRepresentation typeKey
                    | _ -> DeclaredRepresentation

                OwnershipObligations.cleanupShape
                    shape.MustDropRoot
                    ((shape.Fields |> List.map _.TypeKey)
                     @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey)))
                    representation

            let shape typeKey =
                match Map.tryFind typeKey applicationsByKey, Map.tryFind typeKey fixedArraysByKey with
                | Some application, _ ->
                    match BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) with
                    | Some identity ->
                        BuiltinRepresentation(identity, List.truncate 1 application.ArgumentKeys)
                        |> OwnershipObligations.cleanupShape false []
                        |> Some
                    | None -> resolvedTypeShape typeKey |> Option.map declaredShape
                | _,
                  Some { Length = KnownExtentContract length
                         ElementTypeKey = element } ->
                    Some(OwnershipObligations.fixedArrayCleanupShape (KnownExtent length) element)
                | _, Some _ -> None
                | _ -> resolvedTypeShape typeKey |> Option.map declaredShape

            OwnershipObligations.requiresCleanup
                UnknownHasNoCleanup
                (StableKey.value >> OwnershipObligations.isCopyScalarKey)
                shape
                root
