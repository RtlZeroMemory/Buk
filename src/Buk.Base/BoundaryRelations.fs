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
    // An exclusive borrow names a finite upper-bound source set (RE1): the value is
    // backed by one of the sources, and callers loan every source exclusively.
    | ExclusiveBorrow of BoundaryPlace * BoundaryPlace list
    | BackedBy of BoundaryPlace * BoundaryPlace list
    | InvalidatedBy of BoundaryPlace * BoundaryEvent
    | RetainedUntil of BoundaryPlace * BoundaryEvent
    | GenerationBound of BoundaryPlace * BoundaryPlace
    // FN2 (REPLACE-RESULT-BACKING-001): the result carries the dependencies the token
    // input's payload had at entry (a Change input, or a directly held Look write token,
    // BP-R134) and borrows nothing of the token place. Inferred only
    // for the moved-out payload of a Replace whose token provably still names its entry
    // referent with no write reaching it first; never default-read; refines only itself.
    | PriorBackedBy of BoundaryPlace * BoundaryPlace
    | Disjoint of BoundaryPlace * BoundaryPlace
    | NoSuspendWhileLive of BoundaryPlace
    | CrossingRequirement of BoundaryPlace * CrossingFact
    // Decision FR1: a fact of the typed failure payload, the function's second exit value.
    // The inner relation is result-shaped (its target is rooted at ResultRoot and means the
    // failure payload's path) and is one of Owned, SharedBorrow, ExclusiveBorrow and
    // BackedBy; RelationDescriptor.create refuses any other inner kind and a nested
    // failure. A function with no failure fact has an owned failure payload. Result readers
    // never see these facts: callers read them only for an invoke's failure value
    // (RelationDescriptor.failure).
    | FailureRelation of BoundaryRelation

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

/// The production state of a body-bearing function's boundary contract (decision BA6,
/// compiler/borrow-solver.md "Summary production on MIR"): stated by its source or
/// published by its capsule (Explicit: the body must refine it), produced by MIR's summary
/// scheduler (Verified: a re-derivation must equal it), or not produced (Unavailable: no
/// reader may take its empty facts as "independent" or "no access"; admission rejects it).
type ContractState =
    | Unavailable
    | Verified
    | Explicit

/// One body-bearing function's admitted contracts, each with its production state: the
/// result relations (P3) and the access summary (P5).
type AdmittedContract =
    { RelationState: ContractState
      Relations: RelationDescriptor
      AccessState: ContractState
      AccessSummary: AccessSummary }

/// The admitted MIR's body-derived contracts (P8): every body-bearing function's and
/// template's relation and access contracts and every conformance's associated relations
/// after P3b.
/// Projection publishes these, never a body's HIR facts; MirAdmission is its one producer.
type ContractTable =
    { Functions: Map<FunctionId, AdmittedContract>
      Conformances: Map<ConformanceId, (string * AssociatedRelationValue) list> }

type RelationDescriptorError =
    | InvalidBoundaryParameter of int
    | InvalidBoundaryReceiver
    | BoundaryAuthorityMismatch of BoundaryPlace
    | EmptyBoundarySources of BoundaryPlace
    | ConflictingBoundaryBorrow of BoundaryPlace
    | ContradictoryBoundaryDisjoint of BoundaryPlace * BoundaryPlace
    | InvalidFailureRelation of BoundaryRelation

[<RequireQualifiedAccess>]
module RelationDescriptorError =
    /// User text for a descriptor error, naming places through `place` (joins-gate O1: never the
    /// internal record).
    let describe (place: BoundaryPlace -> string) =
        function
        | InvalidBoundaryParameter index -> $"the relation names parameter {index}, which the function does not have"
        | InvalidBoundaryReceiver -> "the relation names 'self', but the function has no receiver"
        | BoundaryAuthorityMismatch target -> $"'{place target}' is not passed with the authority the relation needs"
        | EmptyBoundarySources target -> $"the relation for '{place target}' names no source"
        | ConflictingBoundaryBorrow target ->
            $"'{place target}' is stated as two different borrows (shared and exclusive, or exclusive from different sources); one path can carry only one borrow"
        | ContradictoryBoundaryDisjoint(left, right) ->
            $"'{place left}' and '{place right}' overlap, so they cannot be stated disjoint"
        // FR1: a failure fact wraps one result-shaped borrow, exclusive borrow, backing or owned fact.
        | InvalidFailureRelation _ ->
            "a failure fact names the failure payload with one borrow, exclusive borrow, backing or owned fact"

/// The passing modes of one boundary's inputs, as its callers pass them.
/// ParameterModes follows the argument order, with a method receiver first; a
/// callable's invocation environment has its own mode. Every consumer that must know
/// how a boundary root is passed reads it here, so the transfer-source rule (BA1)
/// has one definition.
type BoundarySignature =
    { HasReceiver: bool
      EnvironmentMode: PassingMode option
      ParameterModes: PassingMode list }

[<RequireQualifiedAccess>]
module BoundarySignature =
    let create hasReceiver environmentMode parameterModes =
        { HasReceiver = hasReceiver
          EnvironmentMode = environmentMode
          ParameterModes = parameterModes }

    /// The one receiver-offset rule: the position of a receiver or parameter root in
    /// an argument or parameter list that holds the receiver at zero. No bound check;
    /// `item` and `argumentIndex` check the list.
    let rootIndex hasReceiver place =
        match place.Root with
        | ReceiverRoot when hasReceiver -> Some 0
        | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
        | _ -> None

    /// The boundary root of a position in such a list (the inverse of `rootIndex`).
    let indexRoot hasReceiver index =
        if hasReceiver && index = 0 then
            ReceiverRoot
        else
            ParameterRoot(index - if hasReceiver then 1 else 0)

    /// The item of an argument or parameter list (receiver at zero) at a boundary root.
    let item hasReceiver place items =
        rootIndex hasReceiver place
        |> Option.bind (fun index -> List.tryItem index items)

    /// The argument index of a receiver or parameter root (the receiver at zero).
    let argumentIndex signature place =
        rootIndex signature.HasReceiver place
        |> Option.filter (fun index -> index < signature.ParameterModes.Length)

    /// The mode a caller passes a boundary root with; None for the result and for a
    /// root the signature does not have.
    let modeOf signature place =
        match place.Root with
        | EnvironmentRoot -> signature.EnvironmentMode
        | _ ->
            argumentIndex signature place
            |> Option.bind (fun index -> List.tryItem index signature.ParameterModes)

    /// BA1, the one definition of a transfer source: an input its caller passes by
    /// Take. Named as a `BackedBy` source, it gives the result path the supplied
    /// value's transitive borrowing dependencies. (A `func take` environment is
    /// Take too, but signature validation admits no fact that names it.) It creates no loan of the caller's argument
    /// storage, adds no exclusive authority and restores no downgraded authority; the
    /// callee's own storage never backs a result through it (a Take parameter's
    /// storage dies with the callee). Only `BackedBy` may name one: a shared or
    /// exclusive borrow lends from a place, which a transfer does not.
    let isTransferSource signature place = modeOf signature place = Some Take

    /// Retention (CARRIED-LOAN-CONTAINERS-001), the one definition of its target: a
    /// Change input (receiver, parameter or `func change` environment) whose storage
    /// keeps, after the call, a value the call handed it. `BackedBy(target, sources)`
    /// with such a target states it (source spelling `backed_by(self, value)`).
    let isRetentionTarget signature place =
        place.Root <> ResultRoot && modeOf signature place = Some Change

    /// A retention source: a Take input, whose supplied value's dependencies transfer
    /// into the target (BA1's composition), a Look input, whose value the callee
    /// may copy or whose referent it may view again, or a Change input for its
    /// allocation backing only (decision CRS1: an allocation-backed owner such as a
    /// Shared claim retained or moved out of it, never a loan of its storage, its views
    /// or its captures, which stay a callee escape, SEM351). Retention creates no loan
    /// of the source argument's storage and no exclusive authority.
    let isRetentionSource signature place =
        match modeOf signature place with
        | Some Take
        | Some Look
        | Some Change -> true
        | _ -> false

    /// CRS1: a Change retention source keeps only its allocation backing in the target.
    let isBackingOnlyRetentionSource signature place = modeOf signature place = Some Change

    /// The retention of a boundary no verification covers (a foreign or runtime-link
    /// import): every Change input keeps every Take and Look input, since unknown
    /// dependencies are not independence (BA1). A stated retention replaces it.
    let conservativeRetentions signature =
        let inputs =
            signature.ParameterModes
            |> List.indexed
            |> List.map (fun (index, mode) ->
                { Root = indexRoot signature.HasReceiver index
                  Path = [] },
                mode)

        [ for target, targetMode in inputs do
              if targetMode = Change then
                  for source, sourceMode in inputs do
                      if source <> target && (sourceMode = Take || sourceMode = Look) then
                          yield target, source ]

    /// A callable's signature with its environment as parameter zero, matching
    /// `RelationDescriptor.environmentAsFirstParameter`.
    let environmentAsFirstParameter signature =
        { HasReceiver = false
          EnvironmentMode = None
          ParameterModes = (signature.EnvironmentMode |> Option.toList) @ signature.ParameterModes }

// RelationDescriptor owns canonical construction, refinement and boundary substitution; remapping
// re-enters construction because substitutions can introduce conflicts.
[<RequireQualifiedAccess>]
module RelationDescriptor =
    let rec places relation =
        match relation with
        | FailureRelation inner -> places inner
        | Owned place
        | NoSuspendWhileLive place
        | CrossingRequirement(place, _) -> [ place ]
        | SharedBorrow(place, sources)
        | ExclusiveBorrow(place, sources)
        | BackedBy(place, sources) -> place :: sources
        | GenerationBound(place, source)
        | PriorBackedBy(place, source)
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

    /// One relation with every place (target, sources and event places) mapped by
    /// `place`, inside a failure fact too (FR1).
    let rec mapPlaces (place: BoundaryPlace -> BoundaryPlace) relation =
        let event =
            function
            | NextChange value -> NextChange(place value)
            | Reset value -> Reset(place value)
            | Rewind value -> Rewind(place value)
            | Release value -> Release(place value)

        match relation with
        | FailureRelation inner -> FailureRelation(mapPlaces place inner)
        | Owned value -> Owned(place value)
        | SharedBorrow(value, sources) -> SharedBorrow(place value, sources |> List.map place)
        | ExclusiveBorrow(value, sources) -> ExclusiveBorrow(place value, sources |> List.map place)
        | BackedBy(value, sources) -> BackedBy(place value, sources |> List.map place)
        | InvalidatedBy(value, invalidator) -> InvalidatedBy(place value, event invalidator)
        | RetainedUntil(value, invalidator) -> RetainedUntil(place value, event invalidator)
        | GenerationBound(value, source) -> GenerationBound(place value, place source)
        | PriorBackedBy(value, source) -> PriorBackedBy(place value, place source)
        | Disjoint(left, right) -> Disjoint(place left, place right)
        | NoSuspendWhileLive value -> NoSuspendWhileLive(place value)
        | CrossingRequirement(value, fact) -> CrossingRequirement(place value, fact)

    let private createPlain relations =
        let rec prefix left right =
            match left, right with
            | [], _ -> true
            | left :: leftRest, right :: rightRest when left = right -> prefix leftRest rightRest
            | _ -> false

        let overlaps left right =
            left.Root = right.Root
            && (prefix left.Path right.Path || prefix right.Path left.Path)

        // A source place covered by another source of the same atom is subsumed
        // (RELATION-ANY-SOURCE-002): a loan or backing of `other` covers `other.Bytes`,
        // so `.SharedFrom(other, other.Bytes)` and `.SharedFrom(other)` are one identity.
        let canonicalSources sources =
            let sources = List.distinct sources

            sources
            |> List.filter (fun source ->
                sources
                |> List.exists (fun other ->
                    other <> source && other.Root = source.Root && prefix other.Path source.Path)
                |> not)
            |> List.sort

        let normalize =
            function
            | SharedBorrow(place, sources) -> SharedBorrow(place, canonicalSources sources)
            | ExclusiveBorrow(place, sources) -> ExclusiveBorrow(place, canonicalSources sources)
            | BackedBy(place, sources) -> BackedBy(place, canonicalSources sources)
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
            |> List.map (fun (place, values) -> values |> List.collect snd |> canonicalSources |> rebuild place)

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
                  | ExclusiveBorrow(place, [])
                  | BackedBy(place, []) -> yield EmptyBoundarySources place
                  | Disjoint(left, right) when overlaps left right -> yield ContradictoryBoundaryDisjoint(left, right)
                  | _ -> ()

                  match relation with
                  // Separate exclusive facts over one place are conjunctive claims, never
                  // alternatives: only one atom's source list states "any of these". A shared
                  // borrow beside an exclusive one is the mixed-authority pair (FN3 stage 2,
                  // class B) only on the exact same place with sources that do not overlap;
                  // any other overlap conflicts.
                  | ExclusiveBorrow(place, sources) when
                      normalized
                      |> List.exists (function
                          | SharedBorrow(candidate, candidateSources) when overlaps candidate place ->
                              candidate <> place
                              || candidateSources
                                 |> List.exists (fun shared -> sources |> List.exists (overlaps shared))
                          | ExclusiveBorrow(candidate, candidateSources) when
                              overlaps candidate place && candidateSources <> sources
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

    // Decision FR1: the failure facts are canonicalized among themselves, exactly as the
    // result facts are, and kept wrapped; an inner kind other than Owned, SharedBorrow,
    // ExclusiveBorrow and BackedBy over a ResultRoot target, or a nested failure, is refused.
    let create relations =
        let failures, ordinary =
            relations
            |> List.partition (function
                | FailureRelation _ -> true
                | _ -> false)

        let admitted relation =
            match relation with
            | FailureRelation(Owned target as inner)
            | FailureRelation(SharedBorrow(target, _) as inner)
            | FailureRelation(ExclusiveBorrow(target, _) as inner)
            | FailureRelation(BackedBy(target, _) as inner) when target.Root = ResultRoot -> Some inner
            | _ -> None

        let refused =
            failures
            |> List.filter (admitted >> Option.isNone)
            |> List.map InvalidFailureRelation

        match createPlain ordinary, createPlain (failures |> List.choose admitted) with
        | Ok(RelationDescriptor ordinary), Ok(RelationDescriptor inner) when refused.IsEmpty ->
            Ok(RelationDescriptor(ordinary @ (inner |> List.map FailureRelation)))
        | ordinary, inner ->
            let errors =
                function
                | Error errors -> errors
                | Ok _ -> []

            Error(errors ordinary @ errors inner @ refused |> List.distinct |> List.sort)

    let relations descriptor =
        match descriptor with
        | RelationDescriptor relations -> relations
        | UnspecifiedRelationDescriptor -> []

    /// Each relation whose target is a result path, once per source place: a borrow's
    /// or a backing's listed sources, an invalidation's or retention's event place, a
    /// generation bound's source. The one projection that result-relation readers share.
    let resultSources descriptor =
        relations descriptor
        |> List.collect (fun relation ->
            match relation with
            | SharedBorrow(({ Root = ResultRoot } as target), sources)
            | ExclusiveBorrow(({ Root = ResultRoot } as target), sources)
            | BackedBy(({ Root = ResultRoot } as target), sources) ->
                sources |> List.map (fun source -> relation, target, source)
            | InvalidatedBy(({ Root = ResultRoot } as target),
                            (NextChange source | Reset source | Rewind source | Release source))
            | RetainedUntil(({ Root = ResultRoot } as target),
                            (NextChange source | Reset source | Rewind source | Release source))
            | GenerationBound(({ Root = ResultRoot } as target), source) -> [ relation, target, source ]
            | _ -> [])

    /// Decision FR1: the failure payload's facts, unwrapped (result-shaped, rooted at
    /// ResultRoot), as a descriptor a caller reads for an invoke's failure value. A
    /// descriptor with no failure fact reads as independent (an owned payload).
    let failure descriptor =
        relations descriptor
        |> List.choose (function
            | FailureRelation inner -> Some inner
            | _ -> None)
        |> RelationDescriptor

    /// The descriptor without its failure facts: the result and input facts only.
    let withoutFailure descriptor =
        match descriptor with
        | UnspecifiedRelationDescriptor -> descriptor
        | RelationDescriptor relations ->
            relations
            |> List.filter (function
                | FailureRelation _ -> false
                | _ -> true)
            |> RelationDescriptor

    /// The descriptor with `failure`'s facts (result-shaped) as its failure facts, replacing
    /// any it had.
    let withFailure (failure: BoundaryRelation list) descriptor =
        (relations (withoutFailure descriptor)) @ (failure |> List.map FailureRelation)
        |> create

    // Empty facts can mean either a proven independent boundary or an omitted
    // bodyless contract. Keep that distinction at the canonical descriptor owner.
    /// The descriptor with every place (targets, sources and event places) mapped by
    /// `place`; None when a place does not map or the mapped relations are not canonical.
    let tryMapPlaces (place: BoundaryPlace -> BoundaryPlace option) descriptor =
        let event =
            function
            | NextChange value -> place value |> Option.map NextChange
            | Reset value -> place value |> Option.map Reset
            | Rewind value -> place value |> Option.map Rewind
            | Release value -> place value |> Option.map Release

        let places values =
            values
            |> List.fold
                (fun state value -> Option.map2 (fun mapped value -> value :: mapped) state (place value))
                (Some [])
            |> Option.map List.rev

        let rec relation =
            function
            | FailureRelation inner -> relation inner |> Option.map FailureRelation
            | Owned value -> place value |> Option.map Owned
            | SharedBorrow(value, sources) ->
                Option.map2 (fun value sources -> SharedBorrow(value, sources)) (place value) (places sources)
            | ExclusiveBorrow(value, sources) ->
                Option.map2 (fun value sources -> ExclusiveBorrow(value, sources)) (place value) (places sources)
            | BackedBy(value, sources) ->
                Option.map2 (fun value sources -> BackedBy(value, sources)) (place value) (places sources)
            | InvalidatedBy(value, invalidator) ->
                Option.map2
                    (fun value invalidator -> InvalidatedBy(value, invalidator))
                    (place value)
                    (event invalidator)
            | RetainedUntil(value, invalidator) ->
                Option.map2
                    (fun value invalidator -> RetainedUntil(value, invalidator))
                    (place value)
                    (event invalidator)
            | GenerationBound(value, source) ->
                Option.map2 (fun value source -> GenerationBound(value, source)) (place value) (place source)
            | PriorBackedBy(value, source) ->
                Option.map2 (fun value source -> PriorBackedBy(value, source)) (place value) (place source)
            | Disjoint(left, right) -> Option.map2 (fun left right -> Disjoint(left, right)) (place left) (place right)
            | NoSuspendWhileLive value -> place value |> Option.map NoSuspendWhileLive
            | CrossingRequirement(value, fact) ->
                place value |> Option.map (fun value -> CrossingRequirement(value, fact))

        relations descriptor
        |> List.fold
            (fun state value -> Option.map2 (fun mapped value -> value :: mapped) state (relation value))
            (Some [])
        |> Option.bind (List.rev >> create >> Result.toOption)

    let unspecified = UnspecifiedRelationDescriptor

    let isUnspecified descriptor =
        match descriptor with
        | UnspecifiedRelationDescriptor -> true
        | RelationDescriptor _ -> false

    /// Whether a relation states retention: a `BackedBy` whose target is an input, not
    /// the result. Signature validation admits only a Change input as its target
    /// (`BoundarySignature.isRetentionTarget`), so this needs no signature.
    let isRetention relation =
        match relation with
        | BackedBy(target, _) -> target.Root <> ResultRoot
        | _ -> false

    /// Whether relations state a result fact: an atom describing the result, an owned
    /// result included. A contract or slot stating none (at most retention, failure or
    /// access facts) is unstated and leaves its result to the caller default (CO-R143);
    /// this one test is read by every conformance-refinement reader.
    let describesResult (relations: BoundaryRelation list) =
        relations
        |> List.exists (function
            | Owned { Root = ResultRoot }
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _)
            | InvalidatedBy({ Root = ResultRoot }, _)
            | RetainedUntil({ Root = ResultRoot }, _)
            | GenerationBound({ Root = ResultRoot }, _)
            | PriorBackedBy({ Root = ResultRoot }, _) -> true
            | _ -> false)

    // Whether the contract `actual` may stand where `expected` is required, both in the
    // coordinates of `signature`; `comparesBacking` selects how allocation backing reads
    // (refines, refinesConformance). A transfer from an input that `holdsNoView` (its type
    // holds no view, so its supplied value carries no loan but its allocation backing)
    // issues no loan and is never compared; every other transfer is compared.
    // `upperBound` is the callable-type mode (FN3 stage 2, class A): required upper-bound
    // atoms need no supplied match, so a supplied contract may name fewer atoms; otherwise
    // the canonical fact count is kept and coverage is required in both directions.
    let rec private refinesWith
        comparesBacking
        upperBound
        signature
        (holdsNoView: BoundaryPlace -> bool)
        (writable: BoundaryPlace -> bool)
        expected
        actual
        =
        let failureFacts =
            List.choose (function
                | FailureRelation inner -> Some inner
                | _ -> None)

        let resultFacts =
            List.filter (function
                | FailureRelation _ -> false
                | _ -> true)

        match expected, actual with
        | UnspecifiedRelationDescriptor, _
        | _, UnspecifiedRelationDescriptor -> false
        // FR1: the failure facts refine their own counterparts by the same rule, separately.
        | RelationDescriptor expected, RelationDescriptor actual when
            not (
                (failureFacts expected).IsEmpty && (failureFacts actual).IsEmpty
                || refinesWith
                    comparesBacking
                    upperBound
                    signature
                    holdsNoView
                    writable
                    (RelationDescriptor(failureFacts expected))
                    (RelationDescriptor(failureFacts actual))
            )
            ->
            false
        | RelationDescriptor expected, RelationDescriptor actual ->
            let expected = resultFacts expected
            let actual = resultFacts actual

            let covers broader narrower =
                broader.Root = narrower.Root
                && broader.Path.Length <= narrower.Path.Length
                && List.take broader.Path.Length narrower.Path = broader.Path

            let withoutAllocationBacking relations =
                let lent target source =
                    relations
                    |> List.exists (function
                        | SharedBorrow(borrowed, sources)
                        | ExclusiveBorrow(borrowed, sources) ->
                            (covers borrowed target || covers target borrowed)
                            && sources |> List.exists (fun value -> covers value source || covers source value)
                        | _ -> false)

                relations
                |> List.choose (function
                    | BackedBy(({ Root = ResultRoot } as target), sources) ->
                        match
                            sources
                            |> List.filter (fun source ->
                                let transfer = BoundarySignature.isTransferSource signature source

                                (transfer && not (holdsNoView source))
                                || (comparesBacking && not transfer)
                                || lent target source)
                        with
                        | [] -> None
                        | kept -> Some(BackedBy(target, kept))
                    | relation -> Some relation)

            let expected = withoutAllocationBacking expected
            let actual = withoutAllocationBacking actual

            // Kind for kind (FN3 stage 2): a required shared borrow of a writable place, a
            // mixed-authority pair's shared half included, is never met by a supplied
            // exclusive borrow on or under it. Its callers would keep reading a source the
            // value writes. Writability comes from the result type where it is known, and a
            // required exclusive partner on the same place witnesses it otherwise.
            let requiredWritable target =
                writable target
                || expected
                   |> List.exists (function
                       | ExclusiveBorrow(partner, _) -> partner = target
                       | _ -> false)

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
                | Owned left, Owned right -> covers right left
                // NoSuspendWhileLive restricts the caller: in the callable-type mode a supplied
                // atom must lie on or under a required one (class A, the restriction direction).
                | NoSuspendWhileLive left, NoSuspendWhileLive right ->
                    if upperBound then covers left right else covers right left
                // Class A, rule 2: an owned supplied path refines any upper-bound requirement
                // covering it; callers of the wider contract only loan more than needed. The
                // writability key goes with this cross-kind match as with every other (BP-R114):
                // a required shared atom of a writable place is met only through its exclusive
                // partner, which covers the same owned path.
                | SharedBorrow(leftTarget, _), Owned right when upperBound ->
                    not (requiredWritable leftTarget) && covers leftTarget right
                | (ExclusiveBorrow(leftTarget, _) | BackedBy(leftTarget, _)), Owned right when upperBound ->
                    covers leftTarget right
                | SharedBorrow(leftTarget, leftSources), SharedBorrow(rightTarget, rightSources)
                | BackedBy(leftTarget, leftSources), BackedBy(rightTarget, rightSources) ->
                    covers leftTarget rightTarget && sourcesCover leftSources rightSources
                // Source lists are upper bounds (RE1): a supplied borrow may name fewer
                // sources. A shared supplied borrow refines an exclusive requirement, whose
                // callers loan every source more strongly than needed. An exclusive supplied
                // borrow meets a shared requirement only on a read-only required place
                // (`requiredWritable`): RE5 admits a shared borrow of a writable path only
                // as the shared half of a mixed pair (BodylessReading.sharedOnWritable).
                | SharedBorrow(leftTarget, leftSources), ExclusiveBorrow(rightTarget, rightSources) ->
                    not (requiredWritable leftTarget)
                    && covers leftTarget rightTarget
                    && sourcesCover leftSources rightSources
                | ExclusiveBorrow(leftTarget, leftSources), ExclusiveBorrow(rightTarget, rightSources)
                | ExclusiveBorrow(leftTarget, leftSources), SharedBorrow(rightTarget, rightSources) ->
                    covers leftTarget rightTarget && sourcesCover leftSources rightSources
                | GenerationBound(leftTarget, leftSource), GenerationBound(rightTarget, rightSource) ->
                    covers leftTarget rightTarget && covers leftSource rightSource
                // FN2: the prior-payload atom refines only an identical atom.
                | PriorBackedBy(leftTarget, leftSource), PriorBackedBy(rightTarget, rightSource) ->
                    leftTarget = rightTarget && leftSource = rightSource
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

            // An until-change list invalidates the result at the next change of every
            // listed source. A supplied contract that does not borrow from a listed source
            // at all need not repeat that source's invalidation: it only restricts callers
            // of the wider contract. A source the supplied contract does borrow keeps its
            // invalidation fact, so stable and lending contracts stay distinct.
            let borrowsFrom relations target source =
                relations
                |> List.exists (function
                    | SharedBorrow(borrowed, sources)
                    | ExclusiveBorrow(borrowed, sources) ->
                        covers borrowed target
                        && sources |> List.exists (fun value -> covers value source || covers source value)
                    | _ -> false)

            let unborrowedListedInvalidation relation =
                match relation with
                | InvalidatedBy(target, NextChange source) ->
                    borrowsFrom expected target source && not (borrowsFrom actual target source)
                | _ -> false

            let expected = expected |> List.filter (unborrowedListedInvalidation >> not)

            // EL1 can bound a read-only result by a lent environment and a Take
            // payload. A body returning only that payload transfers its existing
            // loans (BA1), without borrowing the environment. The shared atom is
            // an unused dependency ceiling in this case, not a missing guarantee.
            // Require a whole-path transfer and keep every actual lending atom.
            let transferredInstead relation =
                match relation with
                | SharedBorrow(target, _) ->
                    not (
                        actual
                        |> List.exists (function
                            | SharedBorrow(place, _)
                            | ExclusiveBorrow(place, _) -> covers place target || covers target place
                            | _ -> false)
                    )
                    && (actual
                        |> List.exists (function
                            | BackedBy(place, sources) as transfer when
                                covers place target
                                && not sources.IsEmpty
                                && sources |> List.forall (BoundarySignature.isTransferSource signature)
                                ->
                                expected |> List.exists (fun bound -> matches bound transfer)
                            | _ -> false))
                | _ -> false

            let expected = expected |> List.filter (transferredInstead >> not)

            // A stated retention is an upper bound: a supplied contract may retain into
            // fewer targets from fewer sources, never more; its callers then keep fewer
            // loans on their containers than the wider contract makes them keep.
            let expectedRetained, expected = expected |> List.partition isRetention
            let actualRetained, actual = actual |> List.partition isRetention

            let retentionCovered =
                actualRetained
                |> List.forall (fun relation -> expectedRetained |> List.exists (fun value -> matches value relation))

            // Every supplied atom is matched by a required one. In the callable-type mode
            // (class A) the required upper-bound atoms need no supplied match; only the
            // guarantees callers rely on, every required Disjoint and Owned, must be met.
            // Otherwise relation refinement keeps the canonical fact count and requires
            // coverage in both directions. Access ceilings instead allow an unused permission.
            // FN2's prior-payload atom refines only itself (it was ratified before class A
            // and is not one of A's upper-bound atoms), so it is exact in both modes.
            let guarantee relation =
                match relation with
                | Disjoint _
                | Owned _
                | PriorBackedBy _ -> true
                | _ -> false

            retentionCovered
            && (upperBound || expected.Length = actual.Length)
            && (actual
                |> List.forall (fun relation -> expected |> List.exists (fun value -> matches value relation)))
            && (expected
                |> List.filter (fun relation -> not upperBound || guarantee relation)
                |> List.forall (fun relation -> actual |> List.exists (matches relation)))

    /// Whether the contract `actual` may stand where `expected` is required for a callable
    /// type and the value coerced to it. Allocation backing is not compared: a result
    /// path's `BackedBy` source that is neither a transfer (a Take input, BA1) nor lent
    /// by a shared or exclusive borrow of that path states only whose allocation holds
    /// the value, and a callable type admits it implicitly (its callers assume it of
    /// every allocation-backed argument).
    /// Class A (FN3 stage 2, BP-R114): the callable-type mode, in which a supplied contract
    /// may name fewer atoms than the type (every supplied atom covered by a required one,
    /// every required Disjoint and Owned met), since callers loan by the type's contract.
    let refines signature holdsNoView writable expected actual =
        refinesWith false true signature holdsNoView writable expected actual

    /// Whether a conformance member's contract `actual` refines its interface slot's
    /// contract `expected` (instantiated with the conformance's associated relations).
    /// Allocation backing is compared (decision CONFREF1): a caller issues a backing loan
    /// for every non-transfer `BackedBy` source of a result path (`lending`), so a member
    /// whose result lives in an input's allocation refines only a slot that states that
    /// backing. Otherwise a call through the slot and the same call resolved to the
    /// member would issue different loans.
    let refinesConformance signature holdsNoView writable expected actual =
        refinesWith true false signature holdsNoView writable expected actual

    /// The fact-count refinement with allocation backing not compared (the callable
    /// refinement before FN3 class A). A callable type whose result shape is not known
    /// yet (a generic result: RE5 cannot be checked, so class A's upper bound could admit
    /// a value an instance refuses) is admitted by it, and a member's mismatch
    /// presentation reads it to tell an unstated backing apart from any other difference.
    let refinesExact signature holdsNoView writable expected actual =
        refinesWith false false signature holdsNoView writable expected actual

    /// CONFREF1's one member-against-slot rule, which P6 (MirSummaryScheduler), the MIR
    /// verifier (MirContracts.invalidConformanceTarget) and BKI202
    /// (ProjectionConformanceVerify) all apply (VERIFIER-CONFORMANCE-EMPTY-SLOT-001). An input
    /// root holds no view when `holdsNoViewType` admits its type (`parameterTypes`, the
    /// receiver at zero); a type a reader cannot place may hold one. An empty slot reading (a
    /// generic Self result) cannot name the Owned fact a member's body infers for a result
    /// that can carry a borrow: that fact only adds the guarantee that the result holds none,
    /// so it refines the empty reading. Every other fact, and a stated slot reading, is
    /// compared exactly. BA11 (BORROW-PRECISION-001 T4.1): a slot whose published reading
    /// describes no result path is also met by `completed`, its transfer reading over the
    /// member's types (BorrowClassifier.instantiatedSlotReading), as every caller through the
    /// slot reads it; the member refines the slot when it refines either reading. `writable`
    /// is the kind-for-kind writability of a result place (FN3 stage 2, `refinesWith`).
    /// An unstated slot (`slotUnstated`: the slot states no result fact, CO-R143: no
    /// result-targeted atom among its direct relations (`describesResult`; a retention
    /// or failure fact alone states none) and no associated-relation application, so
    /// its published reading states no result fact) leaves its result to the caller
    /// default (G10B): every caller
    /// through it already follows the result into each caller-default source, so a member
    /// `BackedBy` of a result path whose sources are all caller-default sources of the
    /// slot signature (`callerDefaultType`, the one caller-default source predicate of
    /// CO-R78, as the export check's TV-11 reading admits for a stated contract) refines
    /// it. A stated slot whose reading expands to no result atom (an `.Independent`
    /// associated relation applied at a result path) is not unstated: it states its
    /// result fact, and is compared exactly throughout, as is every borrow and retention.
    let refinesConformanceSlot
        signature
        hasReceiver
        (parameterTypes: 'Type list)
        (holdsNoViewType: 'Type -> bool)
        (callerDefaultType: 'Type -> bool)
        (slotUnstated: bool)
        writable
        published
        completed
        actual
        =
        let describesResult = describesResult (relations published)

        let callerDefaultBacking =
            function
            | BackedBy({ Root = ResultRoot }, sources) ->
                sources
                |> List.forall (fun source ->
                    BoundarySignature.item hasReceiver source parameterTypes
                    |> Option.exists callerDefaultType)
            | _ -> false

        let actual =
            match actual with
            | RelationDescriptor members when published = RelationDescriptor [] || not describesResult ->
                let admitted relation =
                    (published = RelationDescriptor []
                     && (match relation with
                         | Owned _ -> true
                         | _ -> false))
                    || (slotUnstated && not describesResult && callerDefaultBacking relation)

                match members |> List.filter (admitted >> not) with
                | kept when kept.Length = members.Length -> actual
                | kept -> create kept |> Result.defaultValue actual
            | _ -> actual

        let refines contract =
            refinesConformance
                signature
                (fun place ->
                    BoundarySignature.item hasReceiver place parameterTypes
                    |> Option.exists holdsNoViewType)
                writable
                contract
                actual

        refines published || refines completed

    // An omitted requirement imposes no boundary constraint; it never becomes an
    // independence fact. A specified requirement may only be met by a completed
    // descriptor, so unresolved bodyless contracts cannot cross that boundary.
    /// An omitted requirement reads no retention, since callers of an interface slot or
    /// callable type keep no loans on a Change input unless its contract states them
    /// (CARRIED-LOAN-CONTAINERS-001): a supplied contract that retains does not meet it.
    /// It reads no failure fact either (decision FR1): callers through it assume an owned
    /// failure payload, so a supplied contract whose failure payload borrows does not meet it.
    /// `refine` is the refinement mode: `refines` for a callable type (`satisfies`),
    /// `refinesExact` for an unknown result shape and a member's mismatch presentation.
    let satisfiesBy refine signature holdsNoView writable required actual =
        if isUnspecified required then
            relations actual
            |> List.forall (fun relation ->
                not (isRetention relation)
                && (match relation with
                    | FailureRelation _ -> false
                    | _ -> true))
        else
            not (isUnspecified actual)
            && refine signature holdsNoView writable required actual

    let satisfies signature holdsNoView writable required actual =
        satisfiesBy refines signature holdsNoView writable required actual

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
        let signature = BoundarySignature.create hasReceiver environmentMode parameterModes
        let mode = BoundarySignature.modeOf signature
        let parameterCount = List.length parameterModes - (if hasReceiver then 1 else 0)

        let exclusiveAuthority place =
            match mode place with
            | Some Change -> true
            | Some Look ->
                BoundarySignature.argumentIndex signature place
                |> Option.bind (fun index -> List.tryItem index writeTokens)
                |> Option.defaultValue false
            | _ -> false

        let rootErrors place =
            match place.Root with
            | ReceiverRoot when not hasReceiver -> [ InvalidBoundaryReceiver ]
            | EnvironmentRoot when environmentMode.IsNone -> [ InvalidBoundaryReceiver ]
            // A consumed environment no longer exists after the call. It is not a
            // transfer source either: callers cannot yet follow a closure's captures
            // into a result, so no fact may name it.
            | EnvironmentRoot when environmentMode = Some Take -> [ BoundaryAuthorityMismatch place ]
            | ParameterRoot index when index < 0 || index >= parameterCount -> [ InvalidBoundaryParameter index ]
            | _ -> []

        let eventPlace =
            function
            | NextChange place
            | Reset place
            | Rewind place
            | Release place -> place

        // FR1: a failure fact's inner relation obeys the result rules (its target is the
        // failure payload, rooted at ResultRoot, so it is never a retention).
        let unwrapped =
            relations
            |> List.map (function
                | FailureRelation inner -> inner
                | relation -> relation)

        [ for relation in unwrapped do
              for place in places relation do
                  yield! rootErrors place

              match relation with
              // Retention names whole inputs: a Change input and the Take inputs, Look
              // inputs and other Change inputs (CRS1, allocation backing only) whose
              // values it keeps; not write tokens passed by Look or Change, whose referent
              // is lent for the call only (OD2b).
              | BackedBy(target, sources) when target.Root <> ResultRoot ->
                  if
                      not (BoundarySignature.isRetentionTarget signature target)
                      || not target.Path.IsEmpty
                  then
                      yield BoundaryAuthorityMismatch target

                  for source in sources do
                      let writeToken =
                          (mode source = Some Look || mode source = Some Change)
                          && (BoundarySignature.argumentIndex signature source
                              |> Option.bind (fun index -> List.tryItem index writeTokens)
                              |> Option.defaultValue false)

                      if
                          not (BoundarySignature.isRetentionSource signature source)
                          || not source.Path.IsEmpty
                          || source.Root = target.Root
                          || writeToken
                      then
                          yield BoundaryAuthorityMismatch source
              | SharedBorrow(_, sources) ->
                  for source in sources do
                      if mode source <> Some Look && mode source <> Some Change then
                          yield BoundaryAuthorityMismatch source
              | ExclusiveBorrow(_, sources) ->
                  for source in sources do
                      if not (exclusiveAuthority source) then
                          yield BoundaryAuthorityMismatch source
              // FN2: a result path's prior payload names one whole Change or Look input that
              // is a directly held write token (the token a Replace exchanges through; a Look
              // write token lends exclusive authority over its referent, BP-R134).
              | PriorBackedBy(target, source) ->
                  if target.Root <> ResultRoot then
                      yield BoundaryAuthorityMismatch target

                  let writeToken =
                      BoundarySignature.argumentIndex signature source
                      |> Option.bind (fun index -> List.tryItem index writeTokens)
                      |> Option.defaultValue false

                  if
                      (mode source <> Some Change && mode source <> Some Look)
                      || not source.Path.IsEmpty
                      || not writeToken
                  then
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

    /// BA1: the (result path, transfer source) pairs through which a boundary's result
    /// carries a supplied value's dependencies. Every consumer reads transfers here.
    let transfers signature descriptor =
        relations descriptor
        |> List.collect (function
            | BackedBy(({ Root = ResultRoot } as target), sources) ->
                sources
                |> List.filter (BoundarySignature.isTransferSource signature)
                |> List.map (fun source -> target, source)
            | _ -> [])

    /// FN2: the (result path, write-token input) pairs through which a boundary's result is the
    /// payload the input's referent held at the call: the result carries what that payload
    /// carried, and no loan of the token place. Every consumer reads them here.
    let priorPayloads descriptor =
        relations descriptor
        |> List.choose (function
            | PriorBackedBy(({ Root = ResultRoot } as target), source) -> Some(target, source)
            | _ -> None)

    /// Retention: the (Change input place, source input) pairs through which a call
    /// leaves the dependencies of the values it is handed in a Change input's storage,
    /// composed as a transfer into that input (BA1). Every consumer reads retention
    /// here; a caller's container then carries the loans the source argument carries.
    /// A `BackedBy` beside a shared or exclusive borrow of the same input is that
    /// borrow's backing, a lending relation into an input that no boundary admits
    /// yet (BorrowCalls.unsupportedBoundary), not retention.
    let retentions signature descriptor =
        let relations = relations descriptor

        let lentInto target =
            relations
            |> List.exists (function
                | SharedBorrow(borrowed, _)
                | ExclusiveBorrow(borrowed, _) -> borrowed = target
                | _ -> false)

        relations
        |> List.collect (function
            | BackedBy(target, sources) when
                BoundarySignature.isRetentionTarget signature target && not (lentInto target)
                ->
                sources
                |> List.filter (BoundarySignature.isRetentionSource signature)
                |> List.map (fun source -> target, source)
            | _ -> [])

    /// The descriptor without its transfer sources and retention facts: what the
    /// boundary lends from its callers' places. Neither a transfer nor a retention
    /// creates a loan of an argument's storage (BA1), so caller loans, argument
    /// lending and backing checks read only this part.
    let lending signature descriptor =
        match descriptor with
        | UnspecifiedRelationDescriptor -> descriptor
        | RelationDescriptor relations ->
            relations
            |> List.choose (function
                | BackedBy(target, _) when target.Root <> ResultRoot -> None
                | BackedBy(target, sources) ->
                    match sources |> List.filter (BoundarySignature.isTransferSource signature >> not) with
                    | [] -> None
                    | kept -> Some(BackedBy(target, kept))
                // FN2: a prior payload lends nothing of the token or its referent.
                | PriorBackedBy _ -> None
                | relation -> Some relation)
            |> List.sort
            |> RelationDescriptor

    let validateSignature hasReceiver parameterModes writeTokens descriptor =
        validateSignatureWithEnvironment hasReceiver None parameterModes writeTokens descriptor

    // Two exclusive results whose source lists share an overlapping source need an
    // explicit Disjoint fact; otherwise the summary claims two live exclusive views of
    // one place. Both HIR and MIR relation verification use this one check.
    let hasOverlappingExclusiveWithoutDisjoint descriptor =
        let relations = relations descriptor

        let exclusive =
            relations
            |> List.choose (function
                | ExclusiveBorrow(target, sources) -> Some(target, sources)
                | _ -> None)

        let boundaryOverlaps left right =
            left.Root = right.Root
            && (let shared = min left.Path.Length right.Path.Length
                List.take shared left.Path = List.take shared right.Path)

        let declaredDisjoint left right =
            relations
            |> List.exists (function
                | Disjoint(first, second) -> (first = left && second = right) || (first = right && second = left)
                | _ -> false)

        exclusive
        |> List.indexed
        |> List.exists (fun (index, (leftTarget, leftSources)) ->
            exclusive
            |> List.skip (index + 1)
            |> List.exists (fun (rightTarget, rightSources) ->
                leftSources
                |> List.exists (fun leftSource -> rightSources |> List.exists (boundaryOverlaps leftSource))
                && not (declaredDisjoint leftTarget rightTarget)))

    // The one source-ready spelling of a descriptor that is exactly one normal
    // presentation, rendered as "target = .Presentation(sources)". The caller owns
    // how places are spelled; any other descriptor has no presentation.
    let presentation (place: BoundaryPlace -> string) descriptor =
        let relations = relations descriptor

        let exact expected =
            create expected |> Result.exists ((=) descriptor)

        let render target name sources =
            let sources = sources |> List.map place |> String.concat ", "
            $"{place target} = .{name}({sources})"

        let borrowed =
            relations
            |> List.tryPick (function
                | SharedBorrow(target, sources) -> Some(target, sources, false)
                | ExclusiveBorrow(target, sources) -> Some(target, sources, true)
                | _ -> None)

        match borrowed with
        | Some(target, sources, exclusive) ->
            let facts =
                [ if exclusive then
                      ExclusiveBorrow(target, sources)
                  else
                      SharedBorrow(target, sources)
                  BackedBy(target, sources) ]

            let untilChange =
                facts
                @ (sources |> List.map (fun source -> InvalidatedBy(target, NextChange source)))

            let authority = if exclusive then "Exclusive" else "Shared"

            if exact untilChange then
                Some(render target $"{authority}UntilChange" sources)
            elif exact facts then
                Some(render target $"{authority}From" sources)
            else
                None
        | None ->
            match relations with
            | [ RetainedUntil(target, Release owner) ] -> Some(render target "RetainedBy" [ owner ])
            | _ -> None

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
            [ ExclusiveBorrow(item, [ iterator ])
              BackedBy(item, [ iterator ])
              InvalidatedBy(item, NextChange iterator) ]

    // A partitioned item keeps the source's backing but is disjoint from the
    // complement retained by the iterator. Unlike a lend, later Next calls do
    // not invalidate an earlier item.
    let exclusivePartition =
        exact
            [ ExclusiveBorrow(item, [ iterator ])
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
            |> List.exists (fun relation ->
                (match relation with
                 | FailureRelation _ -> true
                 | _ -> false)
                || places relation |> List.exists (fun place -> place.Root = EnvironmentRoot))
        then
            // An associated relation states no failure fact (FR1): its ResultRoot is the
            // slot's target, so a failure fact would be read as the target's.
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

            relations |> List.map (mapPlaces place) |> create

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
                        | FailureRelation _ as failure -> Error(InvalidFailureRelation failure)
                        | Owned value -> place value |> Result.map Owned
                        | SharedBorrow(value, sources) ->
                            mapSources (fun value sources -> SharedBorrow(value, sources)) value sources
                        | ExclusiveBorrow(value, sources) ->
                            mapSources (fun value sources -> ExclusiveBorrow(value, sources)) value sources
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
                        | PriorBackedBy(value, source) ->
                            place value
                            |> Result.bind (fun value ->
                                place source |> Result.map (fun source -> PriorBackedBy(value, source)))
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

            relations |> List.map (mapPlaces place) |> create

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

            relations |> List.map (mapPlaces place) |> create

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

            relations |> List.map (mapPlaces place) |> create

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
            |> List.choose (function
                | FailureRelation _ as failure -> Some(mapPlaces place failure)
                | Owned value -> Some(Owned(place value))
                | SharedBorrow(value, sources) -> Some(SharedBorrow(place value, sources |> List.map place))
                | ExclusiveBorrow(value, sources) -> Some(ExclusiveBorrow(place value, sources |> List.map place))
                // A capture that keeps another capture's value stays inside the
                // environment (MIR follows it at each invocation); only a retention
                // from an invocation parameter describes the callable's boundary.
                | BackedBy(value, sources) when value.Root <> ResultRoot && (place value).Root = EnvironmentRoot ->
                    match
                        sources
                        |> List.map place
                        |> List.filter (fun source -> source.Root <> EnvironmentRoot)
                    with
                    | [] -> None
                    | sources -> Some(BackedBy(place value, sources))
                | BackedBy(value, sources) -> Some(BackedBy(place value, sources |> List.map place))
                | InvalidatedBy(value, invalidator) -> Some(InvalidatedBy(place value, event invalidator))
                | RetainedUntil(value, invalidator) -> Some(RetainedUntil(place value, event invalidator))
                | GenerationBound(value, source) -> Some(GenerationBound(place value, place source))
                | PriorBackedBy(value, source) -> Some(PriorBackedBy(place value, place source))
                | Disjoint(left, right) -> Some(Disjoint(place left, place right))
                | NoSuspendWhileLive value -> Some(NoSuspendWhileLive(place value))
                | CrossingRequirement(value, fact) -> Some(CrossingRequirement(place value, fact)))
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

// RelationAtom is the one explicit text of a boundary relation: identity hashes, projection
// encoding, presentation fallbacks and borrow explanations render relations through it, never
// through reflective union text (NR1, PERF-IDENTITY-001 R68). Place names are base64 of their
// UTF-8 bytes, so the separators never occur inside a name.
[<RequireQualifiedAccess>]
module RelationAtom =
    let private utf8 = System.Text.UTF8Encoding(false, true)

    let private encodeName (value: string) =
        System.Convert.ToBase64String(utf8.GetBytes value)

    let ofPlace (place: BoundaryPlace) =
        let root =
            match place.Root with
            | ReceiverRoot -> "r"
            | EnvironmentRoot -> "e"
            | ResultRoot -> "o"
            | ParameterRoot index -> $"p{index}"

        String.concat "/" (root :: (place.Path |> List.map encodeName))

    let ofEvent (event: BoundaryEvent) =
        match event with
        | NextChange place -> "n:" + ofPlace place
        | Reset place -> "s:" + ofPlace place
        | Rewind place -> "w:" + ofPlace place
        | Release place -> "l:" + ofPlace place

    let rec render (relation: BoundaryRelation) =
        match relation with
        // Decision FR1: one prefix before the result-shaped inner atom.
        | FailureRelation inner -> "failure:" + render inner
        | Owned place -> "owned|" + ofPlace place
        | SharedBorrow(place, sources) ->
            "shared|"
            + ofPlace place
            + "|"
            + (sources |> List.map ofPlace |> String.concat ",")
        | ExclusiveBorrow(place, sources) ->
            "exclusive|"
            + ofPlace place
            + "|"
            + (sources |> List.map ofPlace |> String.concat ",")
        | BackedBy(place, sources) ->
            "backed|"
            + ofPlace place
            + "|"
            + (sources |> List.map ofPlace |> String.concat ",")
        | InvalidatedBy(place, event) -> "invalidated|" + ofPlace place + "|" + ofEvent event
        | RetainedUntil(place, event) -> "retained|" + ofPlace place + "|" + ofEvent event
        | GenerationBound(place, source) -> "generation|" + ofPlace place + "|" + ofPlace source
        | PriorBackedBy(place, source) -> "prior|" + ofPlace place + "|" + ofPlace source
        | Disjoint(left, right) -> "disjoint|" + ofPlace left + "|" + ofPlace right
        | NoSuspendWhileLive place -> "nosuspend|" + ofPlace place
        | CrossingRequirement(place, fact) ->
            let value =
                match fact with
                | ShareRequired -> "share"
                | SendRequired -> "send"
                | SyncRequired -> "sync"
                | ThreadLocalRequired -> "thread-local"
                | NoSendRequired -> "no-send"
                | NoSuspendRequired -> "no-suspend"
                | StableAddressRequired -> "stable"

            "crossing|" + ofPlace place + "|" + value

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

    /// Whether a parameter passed in `mode` may carry an access of `kind`: the one
    /// authority table every summary admission reads. Look reads; Change also writes
    /// and invalidates; Take also consumes. A directly held write token (`writeToken`:
    /// a MutView or MutableSpan) passed by Look lends exclusive authority over its
    /// referent (OD2b), so it may carry a Change of that referent, never a Take.
    let admits writeToken mode kind =
        match kind, mode with
        | AccessLook, _
        | AccessRetain, _
        | (AccessChange | AccessInvalidate), (Change | Take)
        | AccessTake, Take -> true
        | AccessChange, Look -> writeToken
        | (AccessInvalidate | AccessTake), _ -> false

    /// The summary of one instance of a generic body. Before substitution a Look
    /// parameter whose type may be a write token (a type parameter or an associated
    /// type) is summarized like a token: a write through a Look pass of it is a
    /// Change (OD2b). `lookWriteToken` says, per root, whether the instance's parameter
    /// is Look and a directly held write token (None: not a Look parameter). A Change
    /// of a Look parameter that is not a token is a read in the instance: a Look
    /// non-token lends no write authority, so `admits` holds for every instance.
    let instantiate (lookWriteToken: BoundaryPlace -> bool option) summary =
        accesses summary
        |> List.map (fun access ->
            match access.AccessKind, lookWriteToken access.Target with
            | AccessChange, Some false -> { access with AccessKind = AccessLook }
            | _ -> access)
        |> create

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


/// How one type holds borrows, as the consulting layer's type catalog classifies it.
/// A leaf is one borrowed path; BorrowPaths names the sub-paths that may hold borrows
/// (struct fields, sum payloads) with their types. UnknownBorrow marks a type whose
/// borrows are not known yet, such as a generic parameter before substitution.
type BorrowShape<'Type> =
    | NoBorrow
    | ReadOnlyBorrow
    | WritableBorrow
    | UnknownBorrow
    | BorrowPaths of (string list * 'Type) list

/// The authority with which a bodyless boundary's input can back a result path
/// (decision EL1): shared for Look inputs and a Look invocation's environment,
/// exclusive for Change parameters and a Change invocation's environment,
/// exclusive referent authority for a directly held write token passed by Look
/// (OD2b), and a transfer for a Take input whose value carries borrows or a Take
/// invocation's environment (BA1). A transfer lends nothing itself; it is a
/// potential exclusive source only when the supplied value can carry a writable
/// borrow.
type BodylessSourceAuthority =
    | SharedSource
    | ExclusiveSource
    | WriteTokenSource
    | TransferSource of writable: bool

type BodylessSource =
    { Place: BoundaryPlace
      Authority: BodylessSourceAuthority }

/// Why a borrowed result path has no default reading: a writable path with several
/// exclusive-capable sources needs an annotation (rule 3, a policy), and a path with
/// no source that can back it has no sound reading at all.
type BodylessReadingProblem =
    | AmbiguousExclusiveSources of BoundaryPlace * BoundaryPlace list
    | NoBackingSource of BoundaryPlace * writable: bool

/// The outcome of the default reading for one boundary.
type BodylessReadingOutcome =
    /// The result's borrowed paths, or its inputs' sources, are not known yet.
    | ReadingUndetermined
    /// The relations the reading adds; empty when every borrowed path is stated.
    | ReadingAdds of BoundaryRelation list
    /// Borrowed paths without a reading, with the relations of the paths that have one.
    | ReadingMissing of BodylessReadingProblem list * BoundaryRelation list

/// EL1, the one default reading for bodyless boundaries (interface methods without
/// a body and callable types). Each borrowed path of the result is read separately:
/// a writable path is exclusive from its only exclusive-capable source, a read-only
/// path is shared from every source ("any of them", RE1 and EL1a), and the result's
/// contract is the union. Paths already described by stated borrow facts keep them.
/// Missing facts are never read as independence: a path without a reading is a
/// problem for the consulting boundary to report.
[<RequireQualifiedAccess>]
module BodylessReading =
    let private covers broader narrower =
        broader.Root = narrower.Root
        && broader.Path.Length <= narrower.Path.Length
        && List.take broader.Path.Length narrower.Path = broader.Path

    /// The borrowed result paths of a type, each with whether it can write; None when
    /// a reachable type's borrows are not known yet.
    let borrowedPaths (shape: 'Type -> BorrowShape<'Type>) (resultType: 'Type) =
        // A type's paths, relative to the place it sits at, depend only on the type,
        // except where a recursive type is cut (a type already on the walk's stack reads
        // as borrowing nothing). A subtree walked without any cut cannot reach a type on
        // the stack (that type would reach the subtree's root back, a cut), so its paths
        // are memoized per type: a type reached along many field paths (a diamond of
        // struct fields) is walked once, not once per path.
        let memo =
            System.Collections.Generic.Dictionary<'Type, (string list * bool) list option>(HashIdentity.Structural)

        let prefixed suffix paths =
            paths |> Option.map (List.map (fun (path, writable) -> suffix @ path, writable))

        // The type's relative paths and whether its subtree was walked without a cut.
        let rec walk visiting typeId =
            if Set.contains typeId visiting then
                Some [], false
            else
                match memo.TryGetValue typeId with
                | true, paths -> paths, true
                | false, _ ->
                    let paths, cutFree =
                        match shape typeId with
                        | NoBorrow -> Some [], true
                        | ReadOnlyBorrow -> Some [ [], false ], true
                        | WritableBorrow -> Some [ [], true ], true
                        | UnknownBorrow -> None, true
                        | BorrowPaths children ->
                            let visiting = Set.add typeId visiting

                            children
                            |> List.fold
                                (fun (paths, cutFree) (suffix, child) ->
                                    let childPaths, childCutFree = walk visiting child

                                    Option.map2 (fun paths added -> paths @ added) paths (prefixed suffix childPaths),
                                    cutFree && childCutFree)
                                (Some [], true)

                    if cutFree then
                        memo[typeId] <- paths

                    paths, cutFree

        walk Set.empty resultType |> fst

    /// Whether a result place can write: a writable borrowed path of the result type lies
    /// on, under or above it. False while a reachable type's borrows are not known yet;
    /// refinement then reads writability from a required exclusive partner instead.
    let writableResultPlace (shape: 'Type -> BorrowShape<'Type>) (resultType: 'Type) =
        let paths = borrowedPaths shape resultType

        fun (target: BoundaryPlace) ->
            target.Root = ResultRoot
            && paths
               |> Option.exists (
                   List.exists (fun (path, writable) ->
                       let place = { Root = ResultRoot; Path = path }
                       writable && (covers target place || covers place target))
               )

    /// The result paths a stated shared borrow names although a writable borrowed path
    /// lies on or under them, RE5's one classifier. A shared contract lets callers keep
    /// reading its sources, so it never describes a path that can write, except as the
    /// shared half of a mixed-authority pair: an exclusive borrow of the same exact place
    /// beside it (FN3 stage 2, class B). Refinement relies on this when it lets an
    /// exclusive supplied borrow meet a shared requirement. None while a reachable type's
    /// borrows are not known yet.
    let sharedOnWritable
        (shape: 'Type -> BorrowShape<'Type>)
        (statedRelations: BoundaryRelation list)
        (resultType: 'Type)
        =
        borrowedPaths shape resultType
        |> Option.map (fun paths ->
            let paired target =
                statedRelations
                |> List.exists (function
                    | ExclusiveBorrow(partner, _) -> partner = target
                    | _ -> false)

            statedRelations
            |> List.choose (function
                | SharedBorrow({ Root = ResultRoot } as target, _) when
                    not (paired target)
                    && paths
                       |> List.exists (fun (path, writable) ->
                           let place = { Root = ResultRoot; Path = path }
                           writable && (covers target place || covers place target))
                    ->
                    Some target
                | _ -> None))

    // A path is stated by a borrow or ownership fact, or by `backed_by` naming only
    // transfer sources (BA1: the one spelling of a transfer states the path). A part
    // of a transferred input (`p.Span` of a Take `p`) is transferred with it.
    let private stated (sources: BodylessSource list) (relations: BoundaryRelation list) target =
        let transfer place =
            sources
            |> List.exists (fun source ->
                covers source.Place place
                && (match source.Authority with
                    | TransferSource _ -> true
                    | SharedSource
                    | ExclusiveSource
                    | WriteTokenSource -> false))

        relations
        |> List.exists (function
            | SharedBorrow(borrowed, _)
            | ExclusiveBorrow(borrowed, _) -> covers borrowed target || covers target borrowed
            | BackedBy(borrowed, backing) when not backing.IsEmpty && List.forall transfer backing ->
                covers borrowed target || covers target borrowed
            | PriorBackedBy(borrowed, _) -> covers borrowed target || covers target borrowed
            | Owned owned -> covers owned target
            | _ -> false)

    let private lends (source: BodylessSource) =
        match source.Authority with
        | TransferSource _ -> false
        | SharedSource
        | ExclusiveSource
        | WriteTokenSource -> true

    let private exclusiveCapable (source: BodylessSource) =
        match source.Authority with
        | ExclusiveSource
        | WriteTokenSource
        | TransferSource true -> true
        | SharedSource
        | TransferSource false -> false

    /// A read of `target` from `sources`: a shared borrow of the lending ones and the
    /// backing of all, so a transfer source never becomes a borrowed place (BA1).
    let private sharedFrom target (sources: BodylessSource list) =
        let lending = sources |> List.filter lends |> List.map _.Place |> List.distinct

        [ if not lending.IsEmpty then
              SharedBorrow(target, lending)
          BackedBy(target, sources |> List.map _.Place |> List.distinct) ]

    let private readPath (sources: BodylessSource list) (path, writable) =
        let target = { Root = ResultRoot; Path = path }

        if writable then
            // A directly held write token passed by Look lends exclusive referent
            // authority (OD2b), so it backs a writable path exclusively, as body
            // inference records it: no access through the token until the last use.
            // A single transfer source carries its own authority into the path and
            // adds none (BA1); several candidates, transfers included, keep rule 3.
            match sources |> List.filter exclusiveCapable with
            | [ { Place = source
                  Authority = TransferSource _ } ] -> Ok [ BackedBy(target, [ source ]) ]
            | [ { Place = source } ] -> Ok [ ExclusiveBorrow(target, [ source ]); BackedBy(target, [ source ]) ]
            | [] -> Error(NoBackingSource(target, true))
            | several -> Error(AmbiguousExclusiveSources(target, several |> List.map _.Place))
        elif sources.IsEmpty then
            Error(NoBackingSource(target, false))
        else
            Ok(sharedFrom target sources)

    /// The default reading of the result paths that stated facts leave undescribed.
    /// `sources` is None when an input's source authority is not known yet.
    let read
        (shape: 'Type -> BorrowShape<'Type>)
        (sources: BodylessSource list option)
        (statedRelations: BoundaryRelation list)
        (resultType: 'Type)
        =
        match borrowedPaths shape resultType, sources with
        | Some paths, _ when
            paths
            |> List.forall (fun (path, _) ->
                stated (sources |> Option.defaultValue []) statedRelations { Root = ResultRoot; Path = path })
            ->
            ReadingAdds []
        | None, _
        | _, None -> ReadingUndetermined
        | Some paths, Some sources ->
            let readings =
                paths
                |> List.filter (fun (path, _) ->
                    not (stated sources statedRelations { Root = ResultRoot; Path = path }))
                |> List.map (readPath sources)

            let added =
                readings
                |> List.collect (function
                    | Ok relations -> relations
                    | Error _ -> [])

            match
                readings
                |> List.choose (function
                    | Error problem -> Some problem
                    | Ok _ -> None)
            with
            | [] -> ReadingAdds added
            | problems -> ReadingMissing(problems, added)

    /// What a caller that must still apply a contract without a reading loans: rule 3
    /// is a policy, so an exclusive borrow of every exclusive-capable source is sound,
    /// and a path with no exclusive-capable source borrows every source. Missing
    /// facts never become independence.
    let conservative (sources: BodylessSource list) problem =
        match problem with
        | AmbiguousExclusiveSources(target, candidates) ->
            let lending =
                sources
                |> List.filter (fun source -> lends source && List.contains source.Place candidates)
                |> List.map _.Place
                |> List.distinct

            [ if not lending.IsEmpty then
                  ExclusiveBorrow(target, lending)
              BackedBy(target, sources |> List.map _.Place |> List.distinct) ]
        | NoBackingSource _ when sources.IsEmpty -> []
        | NoBackingSource(target, _) -> sharedFrom target sources

    /// A read-only contract widened to the whole result: every shared borrow and backing
    /// named on the result root with the union of their sources. A body's inferred summary
    /// names the whole result, so it refines the widened contract; the widening only
    /// coarsens. A contract with any other atom keeps its paths, since an exclusive and
    /// a shared borrow cannot share a root.
    let widenedToResult (relations: BoundaryRelation list) =
        let whole = { Root = ResultRoot; Path = [] }

        let places select =
            relations |> List.collect select |> List.distinct

        if
            relations
            |> List.forall (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _) -> true
                | _ -> false)
        then
            let shared =
                places (function
                    | SharedBorrow(_, sources) -> sources
                    | _ -> [])

            let backing =
                places (function
                    | BackedBy(_, sources) -> sources
                    | _ -> [])

            [ if not shared.IsEmpty then
                  SharedBorrow(whole, shared)
              if not backing.IsEmpty then
                  BackedBy(whole, backing) ]
        else
            relations

    /// widenedToResult at top-level part granularity, for a reading split per part
    /// (MirTemplateResultFlow, PLACES S2): the shared borrows and backings under each
    /// top-level part of the result are named on the part root with the union of their
    /// sources, so the parts keep separate sources. Body inference names a value the
    /// body carried into a part at the place that value occupies (the whole part, or a
    /// sub-part of it), never at a signature leaf below it, so only a part-root atom is
    /// an upper bound of every atom inference can state for that part. The widening
    /// carries widenedToResult's precondition: a contract with any other atom keeps
    /// its paths, exactly as bodyBound leaves it.
    let widenedToParts (relations: BoundaryRelation list) =
        let partOf (place: BoundaryPlace) =
            match place.Path with
            | [] -> []
            | part :: _ -> [ part ]

        if
            relations
            |> List.forall (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _) -> true
                | _ -> false)
        then
            let parts =
                relations
                |> List.map (function
                    | SharedBorrow(target, _)
                    | BackedBy(target, _) -> partOf target
                    | _ -> [])
                |> List.distinct

            parts
            |> List.collect (fun part ->
                let target = { Root = ResultRoot; Path = part }

                let sources select =
                    relations |> List.collect select |> List.distinct

                let shared =
                    sources (function
                        | SharedBorrow(named, places) when partOf named = part -> places
                        | _ -> [])

                let backing =
                    sources (function
                        | BackedBy(named, places) when partOf named = part -> places
                        | _ -> [])

                [ if not shared.IsEmpty then
                      SharedBorrow(target, shared)
                  if not backing.IsEmpty then
                      BackedBy(target, backing) ])
        else
            relations

    /// A reading made an upper bound of a body's inferred summary, as an application's
    /// contract must be (GENERIC-CALLABLE-RESULT-001). A body returns what it reaches
    /// through a source exclusively when the source is exclusive-capable, even on a
    /// read-only path, so a shared borrow's exclusive-capable sources become an exclusive
    /// borrow; the result is then widened (`widen`) where it is read-only. None when
    /// that would split one shared borrow into a mixed-authority pair.
    let private boundWith widen (sources: BodylessSource list) (relations: BoundaryRelation list) =
        let exclusive =
            sources
            |> List.filter (fun source ->
                match source.Authority with
                | ExclusiveSource
                | WriteTokenSource -> true
                | SharedSource
                | TransferSource _ -> false)
            |> List.map _.Place
            |> Set.ofList

        // A shared borrow of a read-only path with both exclusive-capable and shared sources
        // would become the mixed-authority pair. The bound never emits it (FN3 stage 2,
        // BP-R114): None, so its consumers keep today's fallback (an Unavailable component, a
        // template's relations for an application).
        let split =
            relations
            |> List.map (function
                | SharedBorrow(target, places) ->
                    let exclusivePlaces, sharedPlaces = places |> List.partition exclusive.Contains

                    if not sharedPlaces.IsEmpty && not exclusivePlaces.IsEmpty then
                        None
                    elif exclusivePlaces.IsEmpty then
                        Some [ SharedBorrow(target, sharedPlaces) ]
                    else
                        Some [ ExclusiveBorrow(target, exclusivePlaces) ]
                | relation -> Some [ relation ])

        if split |> List.forall Option.isSome then
            split |> List.collect Option.get |> widen |> Some
        else
            None

    let bodyBound sources relations =
        boundWith widenedToResult sources relations

    /// bodyBound widened per top-level part instead of to the whole result, for a
    /// reading a template's body split per part (MirTemplateResultFlow, PLACES S2):
    /// each part keeps its own sources on its part root, which covers every place
    /// the instance body's inference can name inside that part.
    let partBound sources relations =
        boundWith widenedToParts sources relations

    /// The fixing annotations a diagnostic lists for a path without a reading: each
    /// single source and, for several, the "any of them" list, followed by the
    /// candidates the caller adds (such as a known body's inferred contract). They are
    /// hints only; the compiler never applies one (OD3).
    let hints (place: BoundaryPlace -> string) problem =
        match problem with
        | AmbiguousExclusiveSources(target, candidates) ->
            let single =
                candidates
                |> List.map (fun source -> $"[relation {place target} = .ExclusiveFrom({place source})]")

            let listed = candidates |> List.map place |> String.concat ", "
            single @ [ $"[relation {place target} = .ExclusiveFrom({listed})]" ]
        | NoBackingSource _ -> []
