// What this file is:
// SignatureBinding interprets the admitted bracket-contract syntax.
// What it does:
// Binds effects, boundary relations, finite relation presentations and declared access.
// Why and how:
// It translates syntax into shared semantic descriptors, using caller-owned path
// validation and associated-relation lookup. It neither infers body relations nor
// searches for conformance candidates, and canonical descriptor validation remains shared.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

module internal SignatureBinding =
    let bindRelationDescriptor (tokens: Token list) =
        match tokens with
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "Independent" } ] -> Ok(ExactRelation RelationDescriptor.independent)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "StableShared" } ] -> Ok(ExactRelation RelationDescriptor.stableShared)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "SharedLend" } ] -> Ok(ExactRelation RelationDescriptor.sharedLend)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "ExclusiveLend" } ] -> Ok(ExactRelation RelationDescriptor.exclusiveLend)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "ExclusivePartition" } ] -> Ok(ExactRelation RelationDescriptor.exclusivePartition)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "Forwarded" } ] -> Ok ForwardedRelation
        | _ ->
            Error
                "associated relation must be .Independent, .StableShared, .SharedLend, .ExclusiveLend, .ExclusivePartition, or .Forwarded"

    let private relationNames =
        set
            [ "borrows"
              "backed_by"
              "invalidated_by"
              "retained_until"
              "generation_bound"
              "prior_backed_by"
              "disjoint"
              "no_suspend_while_live"
              "crossing_requirement" ]

    let private relationPresentationNames =
        set
            [ "SharedFrom"
              "ExclusiveFrom"
              "SharedUntilChange"
              "ExclusiveUntilChange"
              "RetainedBy" ]

    /// An access kind's source keyword, as `access <kind>` writes it, for diagnostics (NR1:
    /// spelled out, never the union's reflective text).
    let accessKindName =
        function
        | AccessLook -> "look"
        | AccessChange -> "change"
        | AccessTake -> "take"
        | AccessInvalidate -> "invalidate"
        | AccessRetain -> "retain"

    let private effectNames =
        set [ "pure"; "noalloc"; "nonblocking"; "no_panic"; "no_trap" ]

    let bindEffectNames (items: BracketItemSyntax list) =
        items
        |> List.choose (fun item ->
            match item.Tokens with
            | [ { Kind = Identifier; Text = name } ] when effectNames.Contains name -> Some name
            | _ -> None)
        |> Set.ofList

    // Effect-domain declaration and the blocking ceiling are separate facts.
    // Other bracket items are left for their owner; repeated equal blocking claims
    // are accepted, while contradictory ceilings stop this fold.
    let bindDeclaredEffects (items: BracketItemSyntax list) =
        let parseDomains tokens =
            let rec loop domains remaining =
                match remaining with
                | [] -> Ok domains
                | [ { Kind = Identifier; Text = name } ] ->
                    EffectDomain.tryParse name
                    |> Option.map (fun domain -> Ok(Set.add domain domains))
                    |> Option.defaultValue (Error $"unknown effect domain '{name}'")
                | { Kind = Identifier; Text = name } :: { Kind = Comma } :: rest ->
                    EffectDomain.tryParse name
                    |> Option.map (fun domain -> loop (Set.add domain domains) rest)
                    |> Option.defaultValue (Error $"unknown effect domain '{name}'")
                | _ -> Error "uses(...) requires a comma-separated list of effect domains"

            loop Set.empty tokens

        let folders state item =
            state
            |> Result.bind (fun (declared: DeclaredEffects) ->
                match item.Tokens with
                | { Kind = Identifier; Text = "uses" } :: { Kind = LeftParen } :: rest when
                    not rest.IsEmpty && (List.last rest).Kind = RightParen
                    ->
                    parseDomains (rest |> List.take (rest.Length - 1))
                    |> Result.map (fun domains ->
                        { declared with
                            Domains = Set.union declared.Domains domains
                            DomainsSpecified = true })
                | [ { Kind = Identifier
                      Text = "nonblocking" } ] ->
                    match declared.Blocking with
                    | None
                    | Some BlockingPolicy.NonBlocking ->
                        Ok
                            { declared with
                                Blocking = Some BlockingPolicy.NonBlocking }
                    | _ -> Error "nonblocking and Blocking are mutually exclusive"
                | [ { Kind = Identifier; Text = "Blocking" } ] ->
                    match declared.Blocking with
                    | None
                    | Some BlockingPolicy.Blocking ->
                        Ok
                            { declared with
                                Blocking = Some BlockingPolicy.Blocking }
                    | _ -> Error "nonblocking and Blocking are mutually exclusive"
                | _ -> Ok declared)

        items
        |> List.fold
            folders
            (Ok
                { Domains = Set.empty
                  DomainsSpecified = false
                  Blocking = None })

    // Split only commas outside nested event parentheses, preserving token order.
    // This splitter does not validate balanced syntax; the specific place/event
    // binder below remains responsible for malformed argument diagnostics.
    let private splitRelationArguments (tokens: Token list) =
        let rec split depth (current: Token list) arguments (remaining: Token list) =
            match remaining with
            | [] -> List.rev (List.rev current :: arguments)
            | (token: Token) :: rest when token.Kind = TokenKind.Comma && depth = 0 ->
                split depth [] (List.rev current :: arguments) rest
            | (token: Token) :: rest ->
                let nextDepth =
                    match token.Kind with
                    | TokenKind.LeftParen -> depth + 1
                    | TokenKind.RightParen -> depth - 1
                    | _ -> depth

                split nextDepth (token :: current) arguments rest

        split 0 [] [] tokens

    /// The one source-lending predicate of relation presentations (RELATION-ANY-SOURCE-002,
    /// CS-12): a source lends unless it is a whole input whose type is a Copy scalar, which
    /// holds nothing a result could borrow or be backed by, whatever its passing mode. The
    /// function, interface-method and callable-type binders all read it here. It reads the
    /// builtin scalar table, not the EL1 classifier, because user types are not yet complete
    /// when a header is bound.
    let sourceLends (isCopyScalar: TypeId -> bool) (parameterTypes: TypeId list) (place: BoundaryPlace) =
        not place.Path.IsEmpty
        || (match place.Root with
            | ParameterRoot index -> parameterTypes |> List.tryItem index |> Option.forall (isCopyScalar >> not)
            | _ -> true)

    let bindFunctionRelations
        (receiverMode: PassingMode option)
        (environmentMode: PassingMode option)
        (parameters: ParameterSyntax list)
        (validatePath: BoundaryRoot -> string list -> bool)
        // Decision FR1: whether the boundary has a typed failure payload a `failure` target can
        // name (a function or interface method that fails; never a callable type).
        (admitsFailure: bool)
        (writeToken: BoundaryRoot -> bool)
        (lendsWrite: BoundaryRoot -> bool)
        (sourceLends: BoundaryPlace -> bool)
        (resolveApplied: string -> AssociatedRelationValue option)
        (items: BracketItemSyntax list)
        =
        let map2 mapping left right =
            match left, right with
            | Ok left, Ok right -> Ok(mapping left right)
            | Error message, _
            | _, Error message -> Error message

        let sequenceResults values =
            List.foldBack (map2 (fun value rest -> value :: rest)) values (Ok [])

        let parameterNames =
            parameters
            |> List.mapi (fun index parameter ->
                parameter.Name |> Option.map (fun name -> name.Text, index, parameter.Mode))
            |> List.choose id

        // A descriptor error's places in the declaration's own names (joins-gate O1).
        let describeErrors (errors: RelationDescriptorError list) =
            let placeName (place: BoundaryPlace) =
                let root =
                    match place.Root with
                    | ReceiverRoot
                    | EnvironmentRoot -> "self"
                    | ResultRoot -> "result"
                    | ParameterRoot index ->
                        parameterNames
                        |> List.tryPick (fun (name, candidate, _) -> if candidate = index then Some name else None)
                        |> Option.defaultValue $"parameter {index}"

                root + (place.Path |> List.map (fun name -> "." + name) |> String.concat "")

            match errors with
            | [] -> "the relation cannot be applied to these places"
            | errors ->
                errors
                |> List.map (RelationDescriptorError.describe placeName)
                |> String.concat "; "

        let bindPlace (tokens: Token list) =
            let rec bindPath path (remaining: Token list) =
                match remaining with
                | [] -> Ok(List.rev path)
                | (dot: Token) :: (name: Token) :: rest when
                    dot.Kind = TokenKind.Dot && name.Kind = TokenKind.Identifier
                    ->
                    bindPath (name.Text :: path) rest
                | _ -> Error "boundary place must be receiver, parameter, result, or a dotted field"

            match tokens with
            | (token: Token) :: rest when token.Kind = TokenKind.Identifier ->
                let root = token.Text
                let rendered = tokens |> List.map _.Text |> String.concat ""

                let boundaryRoot =
                    if root = "self" && receiverMode.IsSome then
                        Some ReceiverRoot
                    elif root = "self" && environmentMode.IsSome then
                        Some EnvironmentRoot
                    elif root = "result" then
                        Some ResultRoot
                    else
                        parameterNames
                        |> List.tryPick (fun (name, index, _) ->
                            if name = root then Some(ParameterRoot index) else None)

                match boundaryRoot, bindPath [] rest with
                | Some root, Ok path when validatePath root path -> Ok { Root = root; Path = path }
                | Some _, Ok _ -> Error $"unknown boundary path '{rendered}'"
                | None, _ -> Error $"unknown boundary place '{root}'"
                | _, Error message -> Error message
            | _ -> Error "boundary place is missing"

        let sourceMode place =
            match place.Root with
            | ReceiverRoot -> receiverMode
            | EnvironmentRoot -> environmentMode
            | ParameterRoot index -> parameters |> List.tryItem index |> Option.map _.Mode
            | ResultRoot -> None

        let bindEvent (tokens: Token list) =
            match tokens with
            | { Kind = Identifier; Text = name } :: { Kind = LeftParen } :: rest when rest.Length >= 2 ->
                match List.last rest with
                | { Kind = RightParen } ->
                    bindPlace (rest |> List.take (rest.Length - 1))
                    |> Result.bind (fun place ->
                        match name with
                        | "next_change" -> Ok(NextChange place)
                        | "reset" -> Ok(Reset place)
                        | "rewind" -> Ok(Rewind place)
                        | "release" -> Ok(Release place)
                        | _ -> Error $"unknown boundary event '{name}'")
                | _ -> Error "boundary event is missing ')'"
            | _ -> Error "boundary event must be next_change, reset, rewind, or release"

        // `backed_by` into an input states retention (CARRIED-LOAN-CONTAINERS-001): the
        // one definition (RelationDescriptor.validateSignatureWithEnvironment) admits a
        // whole Change input as its target and whole Take inputs or Look inputs that are
        // not write tokens as its sources.
        let retention relation =
            match relation with
            // Interim (C5, ruling CO-R41): a retention into a callable's environment is not
            // carried onto the Change captures it lands in until the creation-site carrier
            // exists, so the caller would lose the retained loans. Refused, fail closed.
            | BackedBy({ Root = EnvironmentRoot }, _) ->
                Error
                    "'backed_by(self, ...)' on a callable type is not admitted yet: a retention into the callable's environment is not carried onto its captures (C5 item (b))"
            | BackedBy(target, _) when target.Root <> ResultRoot ->
                let modes = (receiverMode |> Option.toList) @ (parameters |> List.map _.Mode)

                let tokens =
                    (if receiverMode.IsSome then
                         [ writeToken ReceiverRoot ]
                     else
                         [])
                    @ (parameters |> List.mapi (fun index _ -> writeToken (ParameterRoot index)))

                match RelationDescriptor.create [ relation ] with
                | Ok descriptor when
                    RelationDescriptor.validateSignatureWithEnvironment
                        receiverMode.IsSome
                        environmentMode
                        modes
                        tokens
                        descriptor
                    |> List.isEmpty
                    ->
                    Ok relation
                | _ ->
                    Error
                        "'backed_by' into an input states retention: its target must be a whole Change input and its sources whole Take inputs or Look inputs that are not write tokens"
            | _ -> Ok relation

        let bindRelation (item: BracketItemSyntax) =
            match item.Tokens with
            | { Kind = Identifier; Text = name } :: { Kind = LeftParen } :: rest when
                relationNames.Contains name && rest.Length >= 1
                ->
                match List.last rest with
                | { Kind = RightParen } ->
                    let arguments = rest |> List.take (rest.Length - 1) |> splitRelationArguments

                    let place index =
                        match arguments |> List.tryItem index with
                        | Some value -> bindPlace value
                        | None -> Error "relation argument is missing"

                    let exact count =
                        if arguments.Length = count then
                            Ok()
                        else
                            Error $"'{name}' expects {count} arguments"

                    match name with
                    | "borrows" when arguments.Length >= 2 ->
                        map2
                            (fun target sources -> target, sources)
                            (place 0)
                            (arguments.Tail |> List.map bindPlace |> sequenceResults)
                        |> Result.bind (fun (target, sources) ->
                            if sources |> List.forall (sourceMode >> (=) (Some Change)) then
                                Ok(ExclusiveBorrow(target, sources))
                            elif sources |> List.forall (sourceMode >> (=) (Some Look)) then
                                Ok(SharedBorrow(target, sources))
                            else
                                Error "borrows sources must all be Look, or all Change for an exclusive borrow")
                    | "backed_by" when arguments.Length >= 2 ->
                        map2
                            (fun target sources -> BackedBy(target, sources))
                            (place 0)
                            (arguments.Tail |> List.map bindPlace |> sequenceResults)
                        |> Result.bind retention
                    | "invalidated_by" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target event -> InvalidatedBy(target, event)) (place 0) (bindEvent arguments[1]))
                    | "retained_until" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target event -> RetainedUntil(target, event)) (place 0) (bindEvent arguments[1]))
                    | "generation_bound" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target source -> GenerationBound(target, source)) (place 0) (place 1))
                    // FN2: `prior_backed_by(result, slot)`, the payload a write token's referent (a
                    // Change input or a directly held Look write token, BP-R134)
                    // held at entry; its admission is the signature check's and the body's.
                    | "prior_backed_by" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target source -> PriorBackedBy(target, source)) (place 0) (place 1))
                    | "disjoint" ->
                        exact 2
                        |> Result.bind (fun () -> map2 (fun left right -> Disjoint(left, right)) (place 0) (place 1))
                    | "no_suspend_while_live" ->
                        exact 1 |> Result.bind (fun () -> place 0 |> Result.map NoSuspendWhileLive)
                    | "crossing_requirement" ->
                        exact 2
                        |> Result.bind (fun () ->
                            let fact =
                                match arguments[1] with
                                | [ { Kind = Identifier; Text = "share" } ] -> Ok ShareRequired
                                | [ { Kind = Identifier; Text = "send" } ] -> Ok SendRequired
                                | [ { Kind = Identifier; Text = "sync" } ] -> Ok SyncRequired
                                | [ { Kind = Identifier
                                      Text = "thread_local" } ] -> Ok ThreadLocalRequired
                                | [ { Kind = Identifier; Text = "no_send" } ] -> Ok NoSendRequired
                                | [ { Kind = Identifier
                                      Text = "no_suspend" } ] -> Ok NoSuspendRequired
                                | [ { Kind = Identifier
                                      Text = "stable_address" } ] -> Ok StableAddressRequired
                                | _ ->
                                    Error
                                        "crossing requirement must be share, send, sync, thread_local, no_send, no_suspend, or stable_address"

                            map2 (fun target value -> CrossingRequirement(target, value)) (place 0) fact)
                    | _ -> Error $"malformed '{name}' relation"
                | _ -> Error $"'{name}' relation is missing ')'"
            | _ -> Error "malformed boundary relation"

        // The finite source presentations expand into the same exact relation
        // atoms as explicit contracts. Shared observation may come from Look or
        // Change. Exclusive access requires Change, or a directly held write token
        // passed by Look, which lends exclusive referent authority; no Take is
        // inferred here. A borrow presentation takes a source list meaning "backed by
        // one of these" (RE1): an upper bound whose every source keeps the
        // presentation's authority and invalidation. Order and duplicates normalize
        // away, so a one-element list is the single-source presentation. RetainedBy
        // names exactly one owner.
        let bindPresentation (item: BracketItemSyntax) =
            match item.Tokens with
            | { Text = "relation" } :: rest ->
                match rest |> List.tryFindIndex (fun token -> token.Kind = Equal) with
                | Some equals when equals > 0 ->
                    let targetTokens = rest |> List.take equals
                    let presentation = rest |> List.skip (equals + 1)

                    match presentation with
                    | { Kind = Dot } :: { Kind = Identifier; Text = name } :: { Kind = LeftParen } :: sourceTokens when
                        relationPresentationNames.Contains name
                        && sourceTokens.Length >= 2
                        && (List.last sourceTokens).Kind = RightParen
                        ->
                        let sourceTokens = sourceTokens |> List.take (sourceTokens.Length - 1)

                        let sources =
                            sourceTokens
                            |> splitRelationArguments
                            |> List.map bindPlace
                            |> sequenceResults
                            |> Result.map List.distinct

                        map2 (fun target sources -> target, sources) (bindPlace targetTokens) sources
                        |> Result.bind (fun (target, sources) ->
                            let lending () =
                                match sources |> List.filter (sourceLends >> not) with
                                | [] -> Ok()
                                | _ when name = "RetainedBy" -> Ok()
                                | _ ->
                                    Error
                                        "relation presentation sources must be able to lend: a Copy scalar input holds nothing a result can borrow"

                            let shared () =
                                if
                                    sources
                                    |> List.forall (fun source ->
                                        sourceMode source = Some Look || sourceMode source = Some Change)
                                then
                                    Ok [ SharedBorrow(target, sources); BackedBy(target, sources) ]
                                else
                                    Error "shared relation presentation sources must use Look or Change authority"

                            let exclusive () =
                                let exclusiveAuthority source =
                                    match sourceMode source with
                                    | Some Change -> true
                                    | Some Look -> writeToken source.Root
                                    | _ -> false

                                if sources |> List.forall exclusiveAuthority then
                                    Ok [ ExclusiveBorrow(target, sources); BackedBy(target, sources) ]
                                else
                                    Error
                                        "exclusive relation presentation sources must use Change authority or be write tokens passed by Look"

                            let untilChange relations =
                                relations
                                @ (sources |> List.map (fun source -> InvalidatedBy(target, NextChange source)))

                            lending ()
                            |> Result.bind (fun () ->
                                match name, sources with
                                | "SharedFrom", _ -> shared ()
                                | "ExclusiveFrom", _ -> exclusive ()
                                | "SharedUntilChange", _ -> shared () |> Result.map untilChange
                                | "ExclusiveUntilChange", _ -> exclusive () |> Result.map untilChange
                                | "RetainedBy", [ source ] -> Ok [ RetainedUntil(target, Release source) ]
                                | "RetainedBy", _ -> Error "'.RetainedBy' names exactly one owner"
                                | _ -> Error "unknown relation presentation"))
                    | { Kind = Dot } :: { Kind = Identifier; Text = name } :: _ when
                        relationPresentationNames.Contains name
                        ->
                        Error $"malformed '.{name}' relation presentation"
                    | _ -> Error "unknown relation presentation"
                | _ -> Error "relation presentation requires 'relation target = .Presentation(source, ...)'"
            | _ -> Error "malformed relation presentation"

        // Resolve only the named associated relation supplied by the caller.
        // Exact descriptors are checked at these places; Forwarded retains a
        // symbolic application for its later owner rather than guessing atoms.
        let bindApplied (item: BracketItemSyntax) =
            match item.Tokens with
            | { Kind = Identifier; Text = "applies" } :: { Kind = LeftParen } :: rest when rest.Length >= 1 ->
                match List.last rest with
                | { Kind = RightParen } ->
                    let arguments = rest |> List.take (rest.Length - 1) |> splitRelationArguments

                    if arguments.Length < 2 then
                        Error "'applies' expects a relation and at least one boundary place"
                    else
                        let relationName =
                            match arguments.Head with
                            | [ { Kind = Identifier; Text = "Self" }; { Kind = Dot }; { Kind = Identifier; Text = name } ] ->
                                Some name
                            | _ -> None

                        arguments.Tail
                        |> List.map bindPlace
                        |> sequenceResults
                        |> Result.bind (fun places ->
                            match relationName |> Option.bind resolveApplied with
                            | Some(ExactRelation descriptor) when places.Length = 2 ->
                                RelationDescriptor.apply places[0] places[1] descriptor
                                |> Result.map (fun _ ->
                                    { Name = relationName.Value
                                      Target = places[0]
                                      Source = places[1] })
                                |> Result.mapError describeErrors
                            | Some(ExactRelation _) -> Error "'applies' expects exactly target and source places"
                            | Some ForwardedRelation when places.Length = 2 ->
                                Ok
                                    { Name = relationName.Value
                                      Target = places[0]
                                      Source = places[1] }
                            | Some ForwardedRelation -> Error "'applies' expects exactly target and source places"
                            | None -> Error "unknown associated relation in 'applies'")
                | _ -> Error "'applies' contract is missing ')'"
            | _ -> Error "malformed 'applies' contract"

        let bindAccess (item: BracketItemSyntax) =
            match item.Tokens with
            | { Text = "access" } :: { Text = kind } :: placeTokens ->
                let kind =
                    match kind with
                    | "look" -> Ok AccessLook
                    | "change" -> Ok AccessChange
                    | "take" -> Ok AccessTake
                    | "invalidate" -> Ok AccessInvalidate
                    | "retain" -> Ok AccessRetain
                    | _ -> Error "access kind must be look, change, take, invalidate, or retain"

                // The one admission table (AccessSummary.admits) that MIR and both `.bki`
                // verifiers read: a Look parameter that is, or may become, a write token
                // may carry a Change (OD2b), so a stated ceiling can cover what MIR infers.
                map2 (fun kind place -> kind, place) kind (bindPlace placeTokens)
                |> Result.bind (fun (kind, place) ->
                    match sourceMode place with
                    | Some mode when AccessSummary.admits (lendsWrite place.Root) mode kind ->
                        Ok { AccessKind = kind; Target = place }
                    | _ -> Error $"access {accessKindName kind} lacks parameter authority")
            | _ -> Error "access contract must be 'access <kind> <place>'"

        items
        |> List.map (fun item ->
            match item.Tokens with
            | [ { Kind = Identifier; Text = name } ] when effectNames.Contains name -> Ok([], [], [])
            | [ { Kind = Identifier; Text = "Blocking" } ] -> Ok([], [], [])
            | { Kind = Identifier; Text = "uses" } :: { Kind = LeftParen } :: _ -> Ok([], [], [])
            // Decision FR1: the target `failure` names the whole typed failure payload, the
            // function's second exit value. It binds as a result-shaped fact that the
            // relation wraps; only `borrows` and `backed_by` state one.
            | ({ Kind = Identifier; Text = name } as relation) :: ({ Kind = LeftParen } as opening) :: (target: Token) :: ({ Kind = Comma } :: _ as rest) when
                relationNames.Contains name
                && target.Kind = Identifier
                && target.Text = "failure"
                ->
                if not admitsFailure then
                    Error "'failure' names a typed failure payload: this boundary has none to name"
                elif name = "borrows" || name = "backed_by" then
                    bindRelation
                        { item with
                            Tokens = relation :: opening :: { target with Text = "result" } :: rest }
                    |> Result.map (fun relation -> [ FailureRelation relation ], [], [])
                else
                    Error $"'{name}' cannot state a failure fact: only borrows and backed_by name the failure payload"
            | { Kind = Identifier; Text = name } :: _ when relationNames.Contains name ->
                bindRelation item |> Result.map (fun relation -> [ relation ], [], [])
            | { Text = "relation" } :: _ -> bindPresentation item |> Result.map (fun relations -> relations, [], [])
            | { Kind = Identifier; Text = "applies" } :: _ ->
                bindApplied item |> Result.map (fun application -> [], [ application ], [])
            | { Text = "access" } :: _ -> bindAccess item |> Result.map (fun access -> [], [], [ access ])
            | { Text = name } :: _ -> Error $"unsupported function contract '{name}'"
            | [] -> Error "empty function contract")
        |> sequenceResults
        |> Result.bind (fun values ->
            values
            |> List.collect (fun (relations, _, _) -> relations)
            |> RelationDescriptor.create
            |> Result.mapError describeErrors
            |> Result.map (fun descriptor ->
                descriptor,
                (values |> List.collect (fun (_, applications, _) -> applications)),
                (values
                 |> List.collect (fun (_, _, accesses) -> accesses)
                 |> AccessSummary.create)))
