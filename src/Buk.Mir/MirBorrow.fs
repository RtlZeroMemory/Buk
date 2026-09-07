namespace Buk.Mir

open Buk.Base
open MirCore

[<RequireQualifiedAccess>]
module internal MirBorrow =
    let private boundaryConflicts checkWork select builtins (body: UncheckedMir) =
        let effectiveTypes =
            body.Types @ materializeApplicationsWithWork checkWork builtins false body

        let typeDefinitions =
            effectiveTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            materializeFunctionsWithWork checkWork builtins false body
            |> inferMaterializedRelationsWithWork checkWork builtins typeDefinitions body
            |> Result.defaultWith invalidOp

        let functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications

        let functionsById =
            functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let crossingFacts = crossingFactsForType builtins typeDefinitions fixedArrays
        let closureCaptures = closureCaptureParameters checkWork body functions

        functions
        |> List.collect (fun function' ->
            let mutableLocals =
                (function'.Parameters
                 |> List.choose (fun parameter ->
                     if parameter.Mode = Change then
                         Some parameter.LocalId
                     else
                         None))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, true, _) -> Some local
                           | _ -> None)))
                |> Set.ofList

            verifyBoundaryLoans
                builtins
                (body.TypeConstructors
                 |> List.map (fun constructor -> constructor.TypeId, constructor)
                 |> Map.ofList)
                (body.TypeApplications
                 |> List.map (fun application -> application.TypeId, application)
                 |> Map.ofList)
                typeDefinitions
                fixedArrays
                crossingFacts
                functionsById
                closureCaptures
                (body.ImportedFunctions
                 |> List.map (fun imported -> imported.FunctionId, imported)
                 |> Map.ofList)
                interfaceMethods
                body.Conformances
                mutableLocals
                function'
            |> snd
            |> select)

    let borrowConflictsWithWork checkWork (MirBody(builtins, _, body): MirBody<SemanticGenericState>) =
        boundaryConflicts checkWork fst builtins body

    let borrowConflicts body = borrowConflictsWithWork ignore body

    let borrowRelationExplanations (MirBody(_, _, body): MirBody<SemanticGenericState>) =
        let associated =
            body.Conformances
            |> List.collect _.AssociatedRelations
            |> List.choose (fun (name, value) ->
                match value with
                | ExactRelation descriptor ->
                    let normalized =
                        if descriptor = RelationDescriptor.independent then
                            ".Independent"
                        elif descriptor = RelationDescriptor.stableShared then
                            ".StableShared"
                        elif descriptor = RelationDescriptor.sharedLend then
                            ".SharedLend"
                        elif descriptor = RelationDescriptor.exclusiveLend then
                            ".ExclusiveLend"
                        else
                            ".Forwarded (normalized exact)"

                    let expansion =
                        match RelationDescriptor.relations descriptor with
                        | [] -> "Independent"
                        | relations -> relations |> List.map string |> String.concat "; "

                    Some $"{name} = {normalized}; expansion = {expansion}"
                | ForwardedRelation -> None)

        let place value =
            let root =
                match value.Root with
                | ReceiverRoot -> "self"
                | ParameterRoot index -> $"parameter[{index}]"
                | ResultRoot -> "result"

            root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

        let presentation descriptor =
            let relations = RelationDescriptor.relations descriptor

            let exact expected =
                RelationDescriptor.create expected |> Result.exists ((=) descriptor)

            let borrowed =
                relations
                |> List.tryPick (function
                    | SharedBorrow(target, [ source ]) -> Some(target, source, false)
                    | ExclusiveBorrow(target, source) -> Some(target, source, true)
                    | _ -> None)

            match borrowed with
            | Some(target, source, exclusive) ->
                let facts =
                    [ if exclusive then
                          ExclusiveBorrow(target, source)
                      else
                          SharedBorrow(target, [ source ])
                      BackedBy(target, [ source ]) ]

                let untilChange = facts @ [ InvalidatedBy(target, NextChange source) ]
                let authority = if exclusive then "Exclusive" else "Shared"

                if exact untilChange then
                    Some($"{place target} = .{authority}UntilChange({place source})")
                elif exact facts then
                    Some($"{place target} = .{authority}From({place source})")
                else
                    None
            | None ->
                match relations with
                | [ RetainedUntil(target, Release owner) ] -> Some($"{place target} = .RetainedBy({place owner})")
                | _ -> None

        let explain sourceRequirement label descriptor =
            presentation descriptor
            |> Option.map (fun normal ->
                let facts =
                    RelationDescriptor.relations descriptor
                    |> List.map (fun relation -> $"  {relation}")
                    |> String.concat "\n"

                $"{label}\ninferred presentation:\n  {normal}\nnormalized truth:\n{facts}\nsource requirement:\n  {sourceRequirement}")

        let boundaries =
            (body.Functions
             |> List.choose (fun function' ->
                 explain "none # body-bearing" $"function {function'.FunctionId}" function'.Relations))
            @ (body.Interfaces
               |> List.collect _.Methods
               |> List.choose (fun method' ->
                   explain
                       "finite presentation or exact atoms # bodyless"
                       $"interface method {method'.FunctionId}"
                       method'.Relations))

        (associated @ boundaries) |> List.distinct

    let private sourceOrigins (body: UncheckedMir) functionId =
        let sourceFunction, localMap =
            body.FunctionApplications
            |> List.tryFind (fun application -> application.FunctionId = functionId)
            |> Option.map (fun application -> application.TemplateFunctionId, application.LocalIds |> Map.ofList)
            |> Option.defaultValue (functionId, Map.empty)

        let sourceLocal local =
            localMap
            |> Map.tryFindKey (fun _ materialized -> materialized = local)
            |> Option.defaultValue local

        let sourcePoint includeCurrent (blockId, index) =
            body.SourcePoints
            |> List.filter (fun point ->
                point.FunctionId = sourceFunction
                && point.BlockId = blockId
                && (if includeCurrent then
                        point.Index <= index
                    else
                        point.Index < index))
            |> List.sortByDescending _.Index
            |> List.tryHead
            |> Option.map _.Origin

        let localOrigin local =
            body.LocalOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction && entry.LocalId = sourceLocal local)
            |> Option.map _.Origin

        sourceFunction, localOrigin, sourcePoint

    let suspensionConflictsWithWork checkWork (MirBody(_, _, source) as body) =
        MirTransforms.instantiateWithWork checkWork body
        |> Result.bind (MirTransforms.prepareSpecializationWithWork checkWork)
        |> Result.map (fun (builtins, _, prepared, crossingProblems) ->
            ((crossingProblems |> List.map fst)
             @ boundaryConflicts checkWork snd builtins prepared)
            |> List.distinct
            |> List.map (fun conflict ->
                let _, localOrigin, sourcePoint = sourceOrigins source conflict.FunctionId
                conflict, localOrigin conflict.Place.Root, sourcePoint true conflict.Location))

    let suspensionConflicts body = suspensionConflictsWithWork ignore body

    let borrowConflictOrigins (MirBody(_, _, body): MirBody<SemanticGenericState>) (conflict: BorrowConflict) =
        let sourceFunction, localOrigin, sourcePoint =
            sourceOrigins body conflict.FunctionId

        let sourceOrigin =
            conflict.SourceParameterIndex
            |> Option.bind (fun index ->
                body.LocalOrigins
                |> List.filter (fun entry -> entry.FunctionId = sourceFunction)
                |> List.tryItem index
                |> Option.map _.Origin)
            |> Option.orElseWith (fun () -> localOrigin conflict.Source.Root)

        { FunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
          SourceOrigin = sourceOrigin
          BackingOrigins = conflict.Backings |> List.map (fun (backing, _) -> localOrigin backing.Root)
          ItemOrigin =
            localOrigin conflict.Item.Root
            |> Option.orElseWith (fun () -> sourcePoint false conflict.IssuedLocation)
          IssuedOrigin = sourcePoint false conflict.IssuedLocation
          WitnessUseOrigin = conflict.WitnessUseLocation |> Option.bind (sourcePoint true)
          ConflictOrigin = sourcePoint true conflict.ConflictLocation }
