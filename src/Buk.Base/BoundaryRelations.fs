// What this file is:
// Stage-independent boundary places and relation, access and lock-order summaries.
// What it does:
// Canonicalizes finite facts, checks consistency and remaps receiver/result paths.
// Why and how:
// Canonical values let binding, imported contracts and IR verification compare the same
// facts without depending on each other. Construction checks structure; signature-aware
// validation separately checks available roots and passing authority.

namespace Buk.Base

type BoundaryRoot =
    | ReceiverRoot
    // Callable contracts use self for the captured invocation environment; it
    // is distinct from a function receiver because func take destroys it.
    | EnvironmentRoot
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
    | SyncRequired
    | ThreadLocalRequired
    | NoSendRequired
    | NoSuspendRequired
    | StableAddressRequired

type BoundaryRelation =
    | Owned of BoundaryPlace
    | SharedBorrow of BoundaryPlace * BoundaryPlace list
    | ExclusiveBorrow of BoundaryPlace * BoundaryPlace
    | BackedBy of BoundaryPlace * BoundaryPlace list
    | InvalidatedBy of BoundaryPlace * BoundaryEvent
    | RetainedUntil of BoundaryPlace * BoundaryEvent
    | GenerationBound of BoundaryPlace * BoundaryPlace
    | Disjoint of BoundaryPlace * BoundaryPlace
    | NoSuspendWhileLive of BoundaryPlace
    | CrossingRequirement of BoundaryPlace * CrossingFact

type RelationDescriptor =
    private
    | RelationDescriptor of BoundaryRelation list
    | UnspecifiedRelationDescriptor

type BoundaryAccessKind =
    | AccessLook
    | AccessChange
    | AccessTake
    | AccessInvalidate
    | AccessRetain

type OpaqueReceiverMode =
    | OpaqueDirect
    | OpaqueView
    | OpaqueMutView

type BoundaryAccess =
    { AccessKind: BoundaryAccessKind
      Target: BoundaryPlace }

type AccessSummary = private AccessSummary of BoundaryAccess list

type LockOrderEdge =
    { Before: BoundaryPlace
      After: BoundaryPlace }

type LockOrderSummary =
    { Acquisitions: BoundaryPlace list
      Edges: LockOrderEdge list
      Unknown: bool }

// LockOrderSummary canonicalizes acquisitions and edges, then validates receiver/parameter paths;
// Unknown remains explicit because normalization cannot infer missing lock behavior.
[<RequireQualifiedAccess>]
module LockOrderSummary =
    let empty =
        { Acquisitions = []
          Edges = []
          Unknown = false }

    let create acquisitions edges unknown =
        { Acquisitions = acquisitions |> List.distinct |> List.sort
          Edges = edges |> List.distinct |> List.sort
          Unknown = unknown }

    let validate hasReceiver parameterCount summary =
        let valid place =
            let rootValid =
                match place.Root with
                | ReceiverRoot -> hasReceiver
                | EnvironmentRoot -> false
                | ParameterRoot index -> index >= 0 && index < parameterCount
                | ResultRoot -> false

            rootValid && (place.Path |> List.forall (System.String.IsNullOrEmpty >> not))

        summary = create summary.Acquisitions summary.Edges summary.Unknown
        && summary.Acquisitions |> List.forall valid
        && summary.Edges |> List.forall (fun edge -> valid edge.Before && valid edge.After)

type AssociatedRelationValue =
    | ExactRelation of RelationDescriptor
    | ForwardedRelation

type AssociatedRelationApplication =
    { Name: string
      Target: BoundaryPlace
      Source: BoundaryPlace }

type RelationDescriptorError =
    | InvalidBoundaryParameter of int
    | InvalidBoundaryReceiver
    | BoundaryAuthorityMismatch of BoundaryPlace
    | EmptyBoundarySources of BoundaryPlace
    | ConflictingBoundaryBorrow of BoundaryPlace
    | ContradictoryBoundaryDisjoint of BoundaryPlace * BoundaryPlace

// RelationDescriptor owns canonical construction, refinement and boundary substitution; remapping
// re-enters construction because substitutions can introduce conflicts.
[<RequireQualifiedAccess>]
module RelationDescriptor =
    let places relation =
        match relation with
        | Owned place
        | NoSuspendWhileLive place
        | CrossingRequirement(place, _) -> [ place ]
        | SharedBorrow(place, sources)
        | BackedBy(place, sources) -> place :: sources
        | ExclusiveBorrow(place, source)
        | GenerationBound(place, source)
        | Disjoint(place, source) -> [ place; source ]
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
        let rec prefix left right =
            match left, right with
            | [], _ -> true
            | left :: leftRest, right :: rightRest when left = right -> prefix leftRest rightRest
            | _ -> false

        let overlaps left right =
            left.Root = right.Root
            && (prefix left.Path right.Path || prefix right.Path left.Path)

        let normalize =
            function
            | SharedBorrow(place, sources) -> SharedBorrow(place, sources |> List.distinct |> List.sort)
            | BackedBy(place, sources) -> BackedBy(place, sources |> List.distinct |> List.sort)
            | Disjoint(left, right) when right < left -> Disjoint(right, left)
            | relation -> relation

        // Merge each target's shared-borrow/backing sources before checking conflicts:
        // splitting or reordering source sets must not change descriptor identity.
        // Ancestor and descendant paths count as overlapping places.
        let individuallyNormalized = relations |> List.map normalize

        let combineSources select rebuild =
            individuallyNormalized
            |> List.choose select
            |> List.groupBy fst
            |> List.map (fun (place, values) ->
                values |> List.collect snd |> List.distinct |> List.sort |> rebuild place)

        let combinedShared =
            combineSources
                (function
                | SharedBorrow(place, sources) -> Some(place, sources)
                | _ -> None)
                (fun place sources -> SharedBorrow(place, sources))

        let combinedBacking =
            combineSources
                (function
                | BackedBy(place, sources) -> Some(place, sources)
                | _ -> None)
                (fun place sources -> BackedBy(place, sources))

        let normalized =
            individuallyNormalized
            |> List.filter (function
                | SharedBorrow _
                | BackedBy _ -> false
                | _ -> true)
            |> fun others -> others @ combinedShared @ combinedBacking
            |> List.distinct
            |> List.sort

        let errors =
            [ for relation in normalized do
                  match relation with
                  | SharedBorrow(place, [])
                  | BackedBy(place, []) -> yield EmptyBoundarySources place
                  | Disjoint(left, right) when overlaps left right -> yield ContradictoryBoundaryDisjoint(left, right)
                  | _ -> ()

                  match relation with
                  | ExclusiveBorrow(place, source) when
                      normalized
                      |> List.exists (function
                          | SharedBorrow(candidate, _) when overlaps candidate place -> true
                          | ExclusiveBorrow(candidate, candidateSource) when
                              overlaps candidate place && candidateSource <> source
                              ->
                              true
                          | _ -> false)
                      ->
                      yield ConflictingBoundaryBorrow place
                  | _ -> ()

                  for place in places relation do
                      match place.Root with
                      | ParameterRoot index when index < 0 -> yield InvalidBoundaryParameter index
                      | _ -> ()

              ]
            |> List.distinct
            |> List.sort

        if errors.IsEmpty then
            Ok(RelationDescriptor normalized)
        else
            Error errors

    let relations descriptor =
        match descriptor with
        | RelationDescriptor relations -> relations
        | UnspecifiedRelationDescriptor -> []

    // Empty facts can mean either a proven independent boundary or an omitted
    // bodyless contract. Keep that distinction at the canonical descriptor owner.
    let unspecified = UnspecifiedRelationDescriptor

    let isUnspecified descriptor =
        match descriptor with
        | UnspecifiedRelationDescriptor -> true
        | RelationDescriptor _ -> false

    let refines expected actual =
        match expected, actual with
        | UnspecifiedRelationDescriptor, _
        | _, UnspecifiedRelationDescriptor -> false
        | RelationDescriptor expected, RelationDescriptor actual ->
            let covers broader narrower =
                broader.Root = narrower.Root
                && broader.Path.Length <= narrower.Path.Length
                && List.take broader.Path.Length narrower.Path = broader.Path

            let sourcesCover broader narrower =
                narrower
                |> List.forall (fun source -> broader |> List.exists (fun candidate -> covers candidate source))

            let eventCovers broader narrower =
                match broader, narrower with
                | NextChange left, NextChange right
                | Reset left, Reset right
                | Rewind left, Rewind right
                | Release left, Release right -> covers left right
                | _ -> false

            let matches broader narrower =
                match broader, narrower with
                | Owned left, Owned right
                | NoSuspendWhileLive left, NoSuspendWhileLive right -> covers right left
                | SharedBorrow(leftTarget, leftSources), SharedBorrow(rightTarget, rightSources)
                | BackedBy(leftTarget, leftSources), BackedBy(rightTarget, rightSources) ->
                    covers leftTarget rightTarget && sourcesCover leftSources rightSources
                | SharedBorrow(leftTarget, leftSources), ExclusiveBorrow(rightTarget, rightSource) ->
                    covers leftTarget rightTarget && sourcesCover leftSources [ rightSource ]
                | ExclusiveBorrow(leftTarget, leftSource), ExclusiveBorrow(rightTarget, rightSource)
                | GenerationBound(leftTarget, leftSource), GenerationBound(rightTarget, rightSource) ->
                    covers leftTarget rightTarget && covers leftSource rightSource
                | Disjoint(leftTarget, leftSource), Disjoint(rightTarget, rightSource) ->
                    // Disjointness is a positive region guarantee. A disjoint child pair
                    // says nothing about overlap in their ancestors, so prefix coverage
                    // is not sound here. Keep the admitted implication exact and unordered
                    // until a shared region model proves a weaker one.
                    (leftTarget = rightTarget && leftSource = rightSource)
                    || (leftTarget = rightSource && leftSource = rightTarget)
                | InvalidatedBy(leftTarget, leftEvent), InvalidatedBy(rightTarget, rightEvent)
                | RetainedUntil(leftTarget, leftEvent), RetainedUntil(rightTarget, rightEvent) ->
                    covers leftTarget rightTarget && eventCovers leftEvent rightEvent
                | CrossingRequirement(left, leftFact), CrossingRequirement(right, rightFact) ->
                    leftFact = rightFact && covers left right
                | _ -> false

            // Relation refinement keeps the canonical fact count and requires coverage in
            // both directions. Access ceilings below instead allow an unused permission.
            expected.Length = actual.Length
            && (actual
                |> List.forall (fun relation -> expected |> List.exists (fun value -> matches value relation)))
            && (expected
                |> List.forall (fun relation -> actual |> List.exists (matches relation)))

    // An omitted requirement imposes no boundary constraint; it never becomes an
    // independence fact. A specified requirement may only be met by a completed
    // descriptor, so unresolved bodyless contracts cannot cross that boundary.
    let satisfies required actual =
        isUnspecified required
        || (not (isUnspecified actual) && refines required actual)

    /// Checks a signature's relations against its parameter authority. `writeTokens`
    /// follows `parameterModes` (receiver at zero) and marks the parameters whose type
    /// is a directly held write token (MutView, MutableSpan): passing one by Look lends
    /// exclusive authority over its referent, so it may be an exclusive source.
    let validateSignatureWithEnvironment
        hasReceiver
        environmentMode
        parameterModes
        (writeTokens: bool list)
        descriptor
        =
        let relations = relations descriptor
        // Mode lists include a method receiver at zero; ParameterRoot indices exclude
        // it. Apply the offset at lookup without changing the stored boundary paths.
        let receiverOffset = if hasReceiver then 1 else 0
        let parameterCount = List.length parameterModes - receiverOffset

        let modeIndex place =
            match place.Root with
            | ReceiverRoot when hasReceiver -> Some 0
            | ParameterRoot index when index >= 0 && index < parameterCount -> Some(index + receiverOffset)
            | _ -> None

        let mode place =
            match place.Root with
            | EnvironmentRoot -> environmentMode
            | _ -> modeIndex place |> Option.bind (fun index -> List.tryItem index parameterModes)

        let exclusiveAuthority place =
            match mode place with
            | Some Change -> true
            | Some Look ->
                modeIndex place
                |> Option.bind (fun index -> List.tryItem index writeTokens)
                |> Option.defaultValue false
            | _ -> false

        let rootErrors place =
            match place.Root with
            | ReceiverRoot when not hasReceiver -> [ InvalidBoundaryReceiver ]
            | EnvironmentRoot when environmentMode.IsNone -> [ InvalidBoundaryReceiver ]
            | EnvironmentRoot when environmentMode = Some Take -> [ BoundaryAuthorityMismatch place ]
            | ParameterRoot index when index < 0 || index >= parameterCount -> [ InvalidBoundaryParameter index ]
            | _ -> []

        let eventPlace =
            function
            | NextChange place
            | Reset place
            | Rewind place
            | Release place -> place

        [ for relation in relations do
              for place in places relation do
                  yield! rootErrors place

              match relation with
              | SharedBorrow(_, sources) ->
                  for source in sources do
                      if mode source <> Some Look && mode source <> Some Change then
                          yield BoundaryAuthorityMismatch source
              | ExclusiveBorrow(_, source) when not (exclusiveAuthority source) ->
                  yield BoundaryAuthorityMismatch source
              | InvalidatedBy(target, event) when target = eventPlace event ->
                  let admitted =
                      match event, mode target with
                      | Release _, Some Take
                      | (NextChange _ | Reset _ | Rewind _), Some Change -> true
                      | _ -> false

                  if not admitted then
                      yield BoundaryAuthorityMismatch target
              | _ -> () ]
        |> List.distinct
        |> List.sort

    let validateSignature hasReceiver parameterModes writeTokens descriptor =
        validateSignatureWithEnvironment hasReceiver None parameterModes writeTokens descriptor

    let independent = RelationDescriptor []

    let private item = { Root = ResultRoot; Path = [] }
    let private iterator = { Root = ReceiverRoot; Path = [] }

    let private exact relations =
        create relations |> Result.defaultWith (fun _ -> invalidOp "invalid preset")

    let stableShared =
        exact [ SharedBorrow(item, [ iterator ]); BackedBy(item, [ iterator ]) ]

    let sharedLend =
        exact
            [ SharedBorrow(item, [ iterator ])
              BackedBy(item, [ iterator ])
              InvalidatedBy(item, NextChange iterator) ]

    let exclusiveLend =
        exact
            [ ExclusiveBorrow(item, iterator)
              BackedBy(item, [ iterator ])
              InvalidatedBy(item, NextChange iterator) ]

    // A partitioned item keeps the source's backing but is disjoint from the
    // complement retained by the iterator. Unlike a lend, later Next calls do
    // not invalidate an earlier item.
    let exclusivePartition =
        exact
            [ ExclusiveBorrow(item, iterator)
              BackedBy(item, [ iterator ])
              Disjoint(item, iterator) ]

    let isAssociatedPreset descriptor =
        [ independent; stableShared; sharedLend; exclusiveLend; exclusivePartition ]
        |> List.contains descriptor

    let apply target source descriptor =
        if isUnspecified descriptor then
            Error []
        elif
            relations descriptor
            |> List.exists (places >> List.exists (fun place -> place.Root = EnvironmentRoot))
        then
            // EnvironmentRoot belongs to a concrete callable environment. An
            // associated relation has only target/source coordinates, so
            // accepting it here would silently alias the environment to the
            // receiver and publish a false backing fact.
            Error []
        else
            let relations = relations descriptor

            let place value =
                match value.Root with
                | ResultRoot ->
                    { target with
                        Path = target.Path @ value.Path }
                | ReceiverRoot ->
                    { source with
                        Path = source.Path @ value.Path }
                | EnvironmentRoot -> invalidOp "validated relation unexpectedly contains EnvironmentRoot"
                | ParameterRoot _ -> value

            let event =
                function
                | NextChange value -> NextChange(place value)
                | Reset value -> Reset(place value)
                | Rewind value -> Rewind(place value)
                | Release value -> Release(place value)

            relations
            |> List.map (function
                | Owned value -> Owned(place value)
                | SharedBorrow(value, sources) -> SharedBorrow(place value, sources |> List.map place)
                | ExclusiveBorrow(value, source) -> ExclusiveBorrow(place value, place source)
                | BackedBy(value, sources) -> BackedBy(place value, sources |> List.map place)
                | InvalidatedBy(value, invalidator) -> InvalidatedBy(place value, event invalidator)
                | RetainedUntil(value, invalidator) -> RetainedUntil(place value, event invalidator)
                | GenerationBound(value, source) -> GenerationBound(place value, place source)
                | Disjoint(left, right) -> Disjoint(place left, place right)
                | NoSuspendWhileLive value -> NoSuspendWhileLive(place value)
                | CrossingRequirement(value, fact) -> CrossingRequirement(place value, fact))
            |> create

    // Inversion requires each place to lie under exactly one of target and source.
    // Overlapping prefixes are ambiguous even when either could supply a suffix;
    // rejecting both-match cases prevents silently choosing the wrong authority root.
    let unapply target source descriptor =
        let relations = relations descriptor

        if isUnspecified descriptor then
            Error []
        else
            let suffix prefix value =
                if
                    prefix.Root = value.Root
                    && prefix.Path.Length <= value.Path.Length
                    && List.take prefix.Path.Length value.Path = prefix.Path
                then
                    Some(List.skip prefix.Path.Length value.Path)
                else
                    None

            let place value =
                match suffix target value, suffix source value with
                | Some path, None -> Ok { Root = ResultRoot; Path = path }
                | None, Some path -> Ok { Root = ReceiverRoot; Path = path }
                | _ -> Error(BoundaryAuthorityMismatch value)

            let event =
                function
                | NextChange value -> place value |> Result.map NextChange
                | Reset value -> place value |> Result.map Reset
                | Rewind value -> place value |> Result.map Rewind
                | Release value -> place value |> Result.map Release

            let mapSources rebuild value sources =
                place value
                |> Result.bind (fun value ->
                    sources
                    |> List.fold
                        (fun state source ->
                            state
                            |> Result.bind (fun values -> place source |> Result.map (fun source -> source :: values)))
                        (Ok [])
                    |> Result.map (List.rev >> rebuild value))

            relations
            |> List.fold
                (fun state relation ->
                    state
                    |> Result.bind (fun values ->
                        match relation with
                        | Owned value -> place value |> Result.map Owned
                        | SharedBorrow(value, sources) ->
                            mapSources (fun value sources -> SharedBorrow(value, sources)) value sources
                        | ExclusiveBorrow(value, source) ->
                            place value
                            |> Result.bind (fun value ->
                                place source |> Result.map (fun source -> ExclusiveBorrow(value, source)))
                        | BackedBy(value, sources) ->
                            mapSources (fun value sources -> BackedBy(value, sources)) value sources
                        | InvalidatedBy(value, invalidator) ->
                            place value
                            |> Result.bind (fun value ->
                                event invalidator |> Result.map (fun event -> InvalidatedBy(value, event)))
                        | RetainedUntil(value, invalidator) ->
                            place value
                            |> Result.bind (fun value ->
                                event invalidator |> Result.map (fun event -> RetainedUntil(value, event)))
                        | GenerationBound(value, source) ->
                            place value
                            |> Result.bind (fun value ->
                                place source |> Result.map (fun source -> GenerationBound(value, source)))
                        | Disjoint(left, right) ->
                            place left
                            |> Result.bind (fun left ->
                                place right |> Result.map (fun right -> Disjoint(left, right)))
                        | NoSuspendWhileLive value -> place value |> Result.map NoSuspendWhileLive
                        | CrossingRequirement(value, fact) ->
                            place value |> Result.map (fun value -> CrossingRequirement(value, fact))
                        |> Result.map (fun relation -> relation :: values)))
                (Ok [])
            |> Result.mapError List.singleton
            |> Result.bind (List.rev >> create)

    // Only exact selected relations can be instantiated. Missing/forwarded selections
    // return Error [] as unresolved selection, distinct from structural errors from create.
    let instantiateAssociated selected applications direct =
        if isUnspecified direct then
            Error []
        else
            let selected = selected |> Map.ofList

            applications
            |> List.fold
                (fun state application ->
                    state
                    |> Result.bind (fun accumulated ->
                        match Map.tryFind application.Name selected with
                        | Some(ExactRelation descriptor) ->
                            apply application.Target application.Source descriptor
                            |> Result.map (fun applied -> relations applied @ accumulated)
                        | _ -> Error []))
                (Ok(relations direct))
            |> Result.bind create

    let receiverAsFirstParameter descriptor =
        if isUnspecified descriptor then
            Error []
        else
            let relations = relations descriptor

            let place value =
                match value.Root with
                | ReceiverRoot -> { value with Root = ParameterRoot 0 }
                | EnvironmentRoot -> value
                | ParameterRoot index ->
                    { value with
                        Root = ParameterRoot(index + 1) }
                | ResultRoot -> value

            let event =
                function
                | NextChange value -> NextChange(place value)
                | Reset value -> Reset(place value)
                | Rewind value -> Rewind(place value)
                | Release value -> Release(place value)

            relations
            |> List.map (function
                | Owned value -> Owned(place value)
                | SharedBorrow(value, sources) -> SharedBorrow(place value, sources |> List.map place)
                | ExclusiveBorrow(value, source) -> ExclusiveBorrow(place value, place source)
                | BackedBy(value, sources) -> BackedBy(place value, sources |> List.map place)
                | InvalidatedBy(value, invalidator) -> InvalidatedBy(place value, event invalidator)
                | RetainedUntil(value, invalidator) -> RetainedUntil(place value, event invalidator)
                | GenerationBound(value, source) -> GenerationBound(place value, place source)
                | Disjoint(left, right) -> Disjoint(place left, place right)
                | NoSuspendWhileLive value -> NoSuspendWhileLive(place value)
                | CrossingRequirement(value, fact) -> CrossingRequirement(place value, fact))
            |> create

    let firstParameterAsReceiver descriptor =
        if isUnspecified descriptor then
            Error []
        else
            let relations = relations descriptor

            let place value =
                match value.Root with
                | ParameterRoot 0 -> { value with Root = ReceiverRoot }
                | ParameterRoot index when index > 0 ->
                    { value with
                        Root = ParameterRoot(index - 1) }
                | EnvironmentRoot -> value
                | _ -> value

            let event =
                function
                | NextChange value -> NextChange(place value)
                | Reset value -> Reset(place value)
                | Rewind value -> Rewind(place value)
                | Release value -> Release(place value)

            relations
            |> List.map (function
                | Owned value -> Owned(place value)
                | SharedBorrow(value, sources) -> SharedBorrow(place value, sources |> List.map place)
                | ExclusiveBorrow(value, source) -> ExclusiveBorrow(place value, place source)
                | BackedBy(value, sources) -> BackedBy(place value, sources |> List.map place)
                | InvalidatedBy(value, invalidator) -> InvalidatedBy(place value, event invalidator)
                | RetainedUntil(value, invalidator) -> RetainedUntil(place value, event invalidator)
                | GenerationBound(value, source) -> GenerationBound(place value, place source)
                | Disjoint(left, right) -> Disjoint(place left, place right)
                | NoSuspendWhileLive value -> NoSuspendWhileLive(place value)
                | CrossingRequirement(value, fact) -> CrossingRequirement(place value, fact))
            |> create

    let environmentAsFirstParameter descriptor =
        if isUnspecified descriptor then
            Ok descriptor
        else
            let relations = relations descriptor

            let place value =
                match value.Root with
                | EnvironmentRoot -> { value with Root = ParameterRoot 0 }
                | ParameterRoot index ->
                    { value with
                        Root = ParameterRoot(index + 1) }
                | _ -> value

            let event =
                function
                | NextChange value -> NextChange(place value)
                | Reset value -> Reset(place value)
                | Rewind value -> Rewind(place value)
                | Release value -> Release(place value)

            relations
            |> List.map (function
                | Owned value -> Owned(place value)
                | SharedBorrow(value, sources) -> SharedBorrow(place value, sources |> List.map place)
                | ExclusiveBorrow(value, source) -> ExclusiveBorrow(place value, place source)
                | BackedBy(value, sources) -> BackedBy(place value, sources |> List.map place)
                | InvalidatedBy(value, invalidator) -> InvalidatedBy(place value, event invalidator)
                | RetainedUntil(value, invalidator) -> RetainedUntil(place value, event invalidator)
                | GenerationBound(value, source) -> GenerationBound(place value, place source)
                | Disjoint(left, right) -> Disjoint(place left, place right)
                | NoSuspendWhileLive value -> NoSuspendWhileLive(place value)
                | CrossingRequirement(value, fact) -> CrossingRequirement(place value, fact))
            |> create

    // Closure thunks flatten captured environment fields before callable
    // parameters. Rebase that physical parameter prefix to the callable's
    // logical environment boundary, then shift the callable parameters back
    // to their contract indices.
    let closureParametersAsEnvironment captureCount descriptor =
        if captureCount < 0 then
            Error []
        elif isUnspecified descriptor then
            Ok descriptor
        else
            let relations = relations descriptor

            let place value =
                match value.Root with
                | ParameterRoot index when index >= 0 && index < captureCount -> { value with Root = EnvironmentRoot }
                | ParameterRoot index when index >= captureCount ->
                    { value with
                        Root = ParameterRoot(index - captureCount) }
                | _ -> value

            let event =
                function
                | NextChange value -> NextChange(place value)
                | Reset value -> Reset(place value)
                | Rewind value -> Rewind(place value)
                | Release value -> Release(place value)

            relations
            |> List.map (function
                | Owned value -> Owned(place value)
                | SharedBorrow(value, sources) -> SharedBorrow(place value, sources |> List.map place)
                | ExclusiveBorrow(value, source) -> ExclusiveBorrow(place value, place source)
                | BackedBy(value, sources) -> BackedBy(place value, sources |> List.map place)
                | InvalidatedBy(value, invalidator) -> InvalidatedBy(place value, event invalidator)
                | RetainedUntil(value, invalidator) -> RetainedUntil(place value, event invalidator)
                | GenerationBound(value, source) -> GenerationBound(place value, place source)
                | Disjoint(left, right) -> Disjoint(place left, place right)
                | NoSuspendWhileLive value -> NoSuspendWhileLive(place value)
                | CrossingRequirement(value, fact) -> CrossingRequirement(place value, fact))
            |> create

    let flatMapCanStoreInner stableBacking descriptor =
        let relations = relations descriptor

        if isUnspecified descriptor then
            false
        else
            stableBacking
            || (relations
                |> List.forall (function
                    | Owned _ -> true
                    | _ -> false))

// AccessSummary removes covered accesses and checks actual accesses against a ceiling; root/path
// prefixes and authority define coverage without body or type information.
[<RequireQualifiedAccess>]
module AccessSummary =
    // Change and Take each include Look, but neither includes the other; invalidation
    // and retention remain separate effects rather than extra passing authorities.
    let private coversKind broader narrower =
        broader = narrower
        || (narrower = AccessLook && (broader = AccessChange || broader = AccessTake))

    let create accesses =
        let covers broader narrower =
            broader.Root = narrower.Root
            && broader.Path.Length <= narrower.Path.Length
            && List.take broader.Path.Length narrower.Path = broader.Path

        accesses
        |> List.distinct
        |> List.sort
        |> List.filter (fun access ->
            accesses
            |> List.exists (fun candidate ->
                candidate <> access
                && coversKind candidate.AccessKind access.AccessKind
                && covers candidate.Target access.Target)
            |> not)
        |> AccessSummary

    let accesses (AccessSummary accesses) = accesses

    let independent = AccessSummary []

    let environmentAsFirstParameter summary =
        let place value =
            match value.Root with
            | EnvironmentRoot -> { value with Root = ParameterRoot 0 }
            | ParameterRoot index ->
                { value with
                    Root = ParameterRoot(index + 1) }
            | _ -> value

        summary
        |> accesses
        |> List.map (fun access ->
            { access with
                Target = place access.Target })
        |> create

    let closureParametersAsEnvironment captureCount summary =
        if captureCount < 0 then
            invalidArg "captureCount" "capture count cannot be negative"
        else
            let place value =
                match value.Root with
                | ParameterRoot index when index >= 0 && index < captureCount -> { value with Root = EnvironmentRoot }
                | ParameterRoot index when index >= captureCount ->
                    { value with
                        Root = ParameterRoot(index - captureCount) }
                | _ -> value

            summary
            |> accesses
            |> List.map (fun access ->
                { access with
                    Target = place access.Target })
            |> create

    let refines (AccessSummary ceiling) (AccessSummary actual) =
        let covers broader narrower =
            broader.Root = narrower.Root
            && broader.Path.Length <= narrower.Path.Length
            && List.take broader.Path.Length narrower.Path = broader.Path

        actual
        |> List.forall (fun access ->
            ceiling
            |> List.exists (fun candidate ->
                coversKind candidate.AccessKind access.AccessKind
                && covers candidate.Target access.Target))
