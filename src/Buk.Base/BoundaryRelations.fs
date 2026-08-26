namespace Buk.Base

type BoundaryRoot =
    | ReceiverRoot
    | ParameterRoot of int
    | ResultRoot

type BoundaryPlace =
    { Root: BoundaryRoot
      Path: string list }

type BoundaryEvent =
    | NextChange of BoundaryPlace
    | Reset of BoundaryPlace
    | Rewind of BoundaryPlace
    | Release of BoundaryPlace

type CrossingFact =
    | ShareRequired
    | SendRequired
    | StableAddressRequired

type BoundaryRelation =
    | Owned of BoundaryPlace
    | SharedBorrow of BoundaryPlace * BoundaryPlace list
    | ExclusiveBorrow of BoundaryPlace * BoundaryPlace
    | BackedBy of BoundaryPlace * BoundaryPlace list
    | InvalidatedBy of BoundaryPlace * BoundaryEvent
    | RetainedUntil of BoundaryPlace * BoundaryEvent
    | GenerationBound of BoundaryPlace * BoundaryPlace
    | NoSuspendWhileLive of BoundaryPlace
    | CrossingRequirement of BoundaryPlace * CrossingFact

type RelationDescriptor = private RelationDescriptor of BoundaryRelation list

type RelationDescriptorError =
    | InvalidBoundaryParameter of int
    | EmptyBoundarySources of BoundaryPlace

[<RequireQualifiedAccess>]
module RelationDescriptor =
    let private places relation =
        match relation with
        | Owned place
        | NoSuspendWhileLive place
        | CrossingRequirement(place, _) -> [ place ]
        | SharedBorrow(place, sources)
        | BackedBy(place, sources) -> place :: sources
        | ExclusiveBorrow(place, source)
        | GenerationBound(place, source) -> [ place; source ]
        | InvalidatedBy(place, event)
        | RetainedUntil(place, event) ->
            let eventPlace =
                match event with
                | NextChange value
                | Reset value
                | Rewind value
                | Release value -> value

            [ place; eventPlace ]

    let create relations =
        let normalize =
            function
            | SharedBorrow(place, sources) -> SharedBorrow(place, sources |> List.distinct |> List.sort)
            | BackedBy(place, sources) -> BackedBy(place, sources |> List.distinct |> List.sort)
            | relation -> relation

        let normalized = relations |> List.map normalize |> List.distinct |> List.sort

        let errors =
            [ for relation in normalized do
                  match relation with
                  | SharedBorrow(place, [])
                  | BackedBy(place, []) -> yield EmptyBoundarySources place
                  | _ -> ()

                  for place in places relation do
                      match place.Root with
                      | ParameterRoot index when index < 0 -> yield InvalidBoundaryParameter index
                      | _ -> () ]
            |> List.distinct
            |> List.sort

        if errors.IsEmpty then
            Ok(RelationDescriptor normalized)
        else
            Error errors

    let relations (RelationDescriptor relations) = relations

    let independent = RelationDescriptor []

    let flatMapCanStoreInner stableBacking (RelationDescriptor relations) =
        stableBacking
        || (relations
            |> List.forall (function
                | Owned _ -> true
                | _ -> false))
