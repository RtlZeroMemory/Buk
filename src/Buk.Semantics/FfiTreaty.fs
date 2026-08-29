namespace Buk.Semantics

open System
open System.Text.Json

type RawFfiDeclarationFacts =
    { Symbol: string
      Target: string
      NativeDependency: string
      ParameterCount: int
      PointerParameters: Set<int>
      OutParameters: Set<int>
      CallbackParameters: Set<int>
      ReturnsPointer: bool
      RawFfiAuthenticated: bool
      EvidenceIdentities: Set<string> }

type VerifiedSafeFfiAdapter =
    { Symbol: string
      NativeDependency: string
      Facts: TreatyFact list
      Blocking: BlockingPolicy
      Affinity: string option
      ErrorConvention: ForeignErrorConvention option
      ImmediateErrorCapture: string option
      Cleanup: string option
      BorrowedBacking: string option
      RetainedUntil: string option
      CallbackPolicy: (CallbackCardinality * CallbackConcurrency * CallbackReentrancy * CallbackThread) option
      CallbackUnregister: (string * string) option
      PanicContainment: PanicContainment option }

[<RequireQualifiedAccess>]
module TreatyVerifier =
    let private stringProperty (value: JsonElement) (name: string) =
        match value.TryGetProperty name with
        | true, property when property.ValueKind = JsonValueKind.String -> Ok(property.GetString())
        | _ -> Error $"treaty property '{name}' must be a string"

    let private intProperty (value: JsonElement) (name: string) =
        match value.TryGetProperty name with
        | true, property when property.TryGetInt32() |> fst -> Ok(property.GetInt32())
        | _ -> Error $"treaty property '{name}' must be an integer"

    let private optionalString (value: JsonElement) (name: string) =
        match value.TryGetProperty name with
        | false, _ -> Ok None
        | true, property when property.ValueKind = JsonValueKind.String -> Ok(Some(property.GetString()))
        | _ -> Error $"treaty property '{name}' must be a string"

    let private parseDisposition =
        function
        | "borrowed" -> Ok FfiBorrowed
        | "returned" -> Ok FfiReturned
        | "transferred" -> Ok FfiTransferred
        | "discharged" -> Ok FfiDischarged
        | "committed" -> Ok FfiCommitted
        | value -> Error $"unsupported ownership disposition '{value}'"

    let private parseEvidence (value: JsonElement) =
        stringProperty value "kind"
        |> Result.bind (fun kind ->
            stringProperty value "anchor"
            |> Result.bind (fun anchor ->
                stringProperty value "authority"
                |> Result.bind (fun authority ->
                    stringProperty value "identity"
                    |> Result.map (fun identity ->
                        { Kind = kind
                          Anchor = anchor
                          Authority = authority
                          Identity = identity }))))

    let private parseFact (value: JsonElement) =
        stringProperty value "kind"
        |> Result.bind (fun kind ->
            let disposition name =
                stringProperty value name |> Result.bind parseDisposition

            let nullability name =
                stringProperty value name
                |> Result.bind (function
                    | "nonnull" -> Ok Nullability.NonNull
                    | "nullable" -> Ok Nullability.Nullable
                    | other -> Error $"unsupported nullability '{other}'")

            match kind with
            | "parameter-nullability" ->
                intProperty value "parameter"
                |> Result.bind (fun index ->
                    nullability "value"
                    |> Result.map (fun fact -> ParameterNullability(index, fact)))
            | "result-nullability" -> nullability "value" |> Result.map ResultNullability
            | "parameter-disposition" ->
                intProperty value "parameter"
                |> Result.bind (fun index ->
                    stringProperty value "outcome"
                    |> Result.bind (fun outcome ->
                        disposition "value"
                        |> Result.map (fun fact -> ParameterDisposition(index, outcome, fact))))
            | "result-ownership" -> disposition "value" |> Result.map ResultOwnership
            | "initializes-out" ->
                intProperty value "parameter"
                |> Result.bind (fun index ->
                    stringProperty value "outcome"
                    |> Result.map (fun outcome -> InitializesOut(index, outcome)))
            | "buffer-length" ->
                intProperty value "buffer"
                |> Result.bind (fun buffer ->
                    intProperty value "length"
                    |> Result.map (fun length -> BufferLength(buffer, length)))
            | "borrowed-backing" -> stringProperty value "value" |> Result.map BorrowedBacking
            | "invalidated-by" -> stringProperty value "value" |> Result.map TreatyInvalidatedBy
            | "retained-until" -> stringProperty value "value" |> Result.map TreatyRetainedUntil
            | "cleanup-with" -> stringProperty value "value" |> Result.map CleanupWith
            | "error-convention" -> stringProperty value "value" |> Result.map ErrorConvention
            | "blocking" ->
                stringProperty value "value"
                |> Result.bind (function
                    | "nonblocking" -> Ok(TreatyFact.Blocking BlockingPolicy.NonBlocking)
                    | "blocking" -> Ok(TreatyFact.Blocking BlockingPolicy.Blocking)
                    | "unknown" -> Ok(TreatyFact.Blocking BlockingPolicy.BlockingUnknown)
                    | other -> Error $"unsupported blocking policy '{other}'")
            | "affinity" -> stringProperty value "value" |> Result.map Affinity
            | "callback-policy" ->
                stringProperty value "cardinality"
                |> Result.bind (function
                    | "once" -> Ok Once
                    | "many" -> Ok Many
                    | other -> Error $"unsupported callback cardinality '{other}'")
                |> Result.bind (fun cardinality ->
                    stringProperty value "concurrency"
                    |> Result.bind (function
                        | "serialized" -> Ok Serialized
                        | "concurrent" -> Ok Concurrent
                        | other -> Error $"unsupported callback concurrency '{other}'")
                    |> Result.bind (fun concurrency ->
                        stringProperty value "reentrancy"
                        |> Result.bind (function
                            | "nonreentrant" -> Ok NonReentrant
                            | "reentrant" -> Ok Reentrant
                            | other -> Error $"unsupported callback reentrancy '{other}'")
                        |> Result.bind (fun reentrancy ->
                            stringProperty value "thread"
                            |> Result.map (fun thread ->
                                let thread =
                                    match thread with
                                    | "registering-context" -> RegisteringContext
                                    | "any-foreign-thread" -> AnyForeignThread
                                    | name -> NamedAffinity name

                                CallbackPolicy(cardinality, concurrency, reentrancy, thread)))))
            | "callback-unregister" ->
                stringProperty value "symbol"
                |> Result.bind (fun symbol ->
                    stringProperty value "quiescence"
                    |> Result.map (fun quiescence -> CallbackUnregister(symbol, quiescence)))
            | "callback-panic" ->
                optionalString value "terminate-domain"
                |> Result.bind (function
                    | Some domain -> Ok(CallbackPanic(TerminateDomain domain))
                    | None ->
                        match value.TryGetProperty "map-to" with
                        | true, code when code.TryGetInt64() |> fst -> Ok(CallbackPanic(MapPanicTo(code.GetInt64())))
                        | _ -> Error "callback-panic requires terminate-domain or map-to")
            | other -> Error $"unsupported treaty fact '{other}'")

    let parse (json: string) =
        try
            use document = JsonDocument.Parse json
            let root = document.RootElement

            stringProperty root "schemaVersion"
            |> Result.bind (fun schemaVersion ->
                stringProperty root "symbol"
                |> Result.bind (fun symbol ->
                    optionalString root "target"
                    |> Result.bind (fun target ->
                        match root.TryGetProperty "facts" with
                        | true, facts when facts.ValueKind = JsonValueKind.Array ->
                            facts.EnumerateArray()
                            |> Seq.fold
                                (fun state fact ->
                                    state
                                    |> Result.bind (fun values ->
                                        parseFact fact
                                        |> Result.bind (fun parsed ->
                                            match fact.TryGetProperty "evidence" with
                                            | true, evidence ->
                                                parseEvidence evidence
                                                |> Result.map (fun evidence ->
                                                    { Fact = parsed; Evidence = evidence } :: values)
                                            | _ -> Error "treaty fact requires evidence")))
                                (Ok [])
                            |> Result.map (fun facts ->
                                { SchemaVersion = schemaVersion
                                  Symbol = symbol
                                  Target = target
                                  Facts = List.rev facts })
                        | _ -> Error "treaty facts must be an array")))
        with problem ->
            Error $"invalid treaty JSON: {problem.Message}"

    let verify (declaration: RawFfiDeclarationFacts) requirements (treaty: FfiTreaty) =
        let invalidIndex index =
            index < 0 || index >= declaration.ParameterCount

        let contradictions =
            treaty.Facts
            |> List.groupBy (fun item ->
                match item.Fact with
                | ParameterNullability(index, _) -> $"nullability:{index}"
                | ResultNullability _ -> "result-nullability"
                | ParameterDisposition(index, outcome, _) -> $"disposition:{index}:{outcome}"
                | ResultOwnership _ -> "result-ownership"
                | InitializesOut(index, outcome) -> $"initializes:{index}:{outcome}"
                | BufferLength(index, _) -> $"buffer:{index}"
                | fact -> $"{fact}")
            |> List.choose (fun (key, values) ->
                if values |> List.map _.Fact |> List.distinct |> List.length > 1 then
                    Some $"conflicting treaty facts for {key}"
                else
                    None)

        let invalidFacts =
            treaty.Facts
            |> List.choose (fun item ->
                match item.Fact with
                | ParameterNullability(index, _) when
                    invalidIndex index || not (declaration.PointerParameters.Contains index)
                    ->
                    Some $"nullability fact does not match raw pointer parameter {index}"
                | ResultNullability _ when not declaration.ReturnsPointer ->
                    Some "result nullability requires a raw pointer result"
                | ParameterDisposition(index, _, _) when invalidIndex index ->
                    Some $"disposition parameter {index} is absent"
                | InitializesOut(index, _) when not (declaration.OutParameters.Contains index) ->
                    Some $"initialization fact does not match Out parameter {index}"
                | BufferLength(buffer, length) when
                    invalidIndex buffer
                    || invalidIndex length
                    || not (declaration.PointerParameters.Contains buffer)
                    ->
                    Some "buffer/length fact does not match the raw declaration"
                | ErrorConvention value when Ffi.tryErrorConvention value |> Option.isNone ->
                    Some $"unsupported foreign error convention '{value}'"
                | _ -> None)

        let boundaryErrors =
            [ if not declaration.RawFfiAuthenticated then
                  "RawFfi authority is not authenticated"
              if treaty.Symbol <> declaration.Symbol then
                  $"treaty symbol '{treaty.Symbol}' does not match '{declaration.Symbol}'"
              if treaty.Target |> Option.exists ((<>) declaration.Target) then
                  "treaty target does not match the selected target"
              if
                  treaty.Facts
                  |> List.exists (fun fact -> fact.Evidence.Anchor <> declaration.NativeDependency)
              then
                  "treaty evidence does not match the logical native dependency"
              if
                  treaty.Facts
                  |> List.exists (fun fact -> not (declaration.EvidenceIdentities.Contains fact.Evidence.Identity))
              then
                  "treaty evidence identity is not authenticated by the native dependency graph" ]

        let errors = boundaryErrors @ contradictions @ invalidFacts

        if errors.IsEmpty then
            Ffi.verifyTreaty requirements treaty
        else
            Error errors

    let planSafeAdapter (declaration: RawFfiDeclarationFacts) (treaty: FfiTreaty) =
        let structuralRequirements =
            [ for index in declaration.PointerParameters do
                  NeedsParameterNullability index
              for index in declaration.OutParameters do
                  NeedsOutInitialization(index, "success")
              if not declaration.CallbackParameters.IsEmpty then
                  NeedsCallbackPolicy
                  NeedsCallbackPanicContainment
              if declaration.ReturnsPointer then
                  NeedsResultNullability
                  NeedsResultOwnership
              NeedsBlocking ]

        let ownershipRequirements =
            treaty.Facts
            |> List.choose (fun item ->
                match item.Fact with
                | ResultOwnership FfiBorrowed -> Some NeedsBorrowedBacking
                | ResultOwnership(FfiReturned | FfiTransferred) -> Some NeedsCleanup
                | _ -> None)

        let callbackRequirements =
            if
                not declaration.CallbackParameters.IsEmpty
                && treaty.Facts
                   |> List.exists (fun item ->
                       match item.Fact with
                       | TreatyRetainedUntil _ -> true
                       | _ -> false)
            then
                [ NeedsCallbackUnregister ]
            else
                []

        verify declaration (structuralRequirements @ ownershipRequirements @ callbackRequirements) treaty
        |> Result.map (fun _ ->
            let facts = treaty.Facts |> List.map _.Fact

            { Symbol = declaration.Symbol
              NativeDependency = declaration.NativeDependency
              Facts = facts
              Blocking =
                facts
                |> List.choose (function
                    | TreatyFact.Blocking value -> Some value
                    | _ -> None)
                |> List.exactlyOne
              Affinity =
                facts
                |> List.tryPick (function
                    | Affinity value -> Some value
                    | _ -> None)
              ErrorConvention =
                facts
                |> List.tryPick (function
                    | ErrorConvention value -> Ffi.tryErrorConvention value
                    | _ -> None)
              ImmediateErrorCapture =
                facts
                |> List.tryPick (function
                    | ErrorConvention value -> Ffi.tryErrorConvention value |> Option.bind Ffi.immediateErrorCapture
                    | _ -> None)
              Cleanup =
                facts
                |> List.tryPick (function
                    | CleanupWith value -> Some value
                    | _ -> None)
              BorrowedBacking =
                facts
                |> List.tryPick (function
                    | BorrowedBacking value -> Some value
                    | _ -> None)
              RetainedUntil =
                facts
                |> List.tryPick (function
                    | TreatyRetainedUntil value -> Some value
                    | _ -> None)
              CallbackPolicy =
                facts
                |> List.tryPick (function
                    | CallbackPolicy(cardinality, concurrency, reentrancy, thread) ->
                        Some(cardinality, concurrency, reentrancy, thread)
                    | _ -> None)
              CallbackUnregister =
                facts
                |> List.tryPick (function
                    | CallbackUnregister(symbol, quiescence) -> Some(symbol, quiescence)
                    | _ -> None)
              PanicContainment =
                facts
                |> List.tryPick (function
                    | CallbackPanic value -> Some value
                    | _ -> None) })
