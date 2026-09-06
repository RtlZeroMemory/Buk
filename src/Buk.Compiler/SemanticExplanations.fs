namespace Buk.Compiler

open System
open System.Text.Json
open Buk.Base
open Buk.Semantics

module internal SemanticExplanations =
    let subjects =
        set [ "ownership"; "failure"; "storage"; "borrow"; "execution"; "api" ]

    let private execution =
        function
        | DirectContract -> "Direct"
        | SelectableContract -> "Selectable"
        | SuspendingContract -> "Suspending"

    let private disposition =
        function
        | ReturnedContract -> "Returned"
        | TransferredContract key -> "Transferred: " + StableKey.value key
        | DischargedContract key -> "Discharged: " + StableKey.value key
        | EnvironmentDischargedContract key -> "EnvironmentDischarged: " + StableKey.value key
        | CommittedContract key -> "Committed: " + StableKey.value key
        | InvokedContract key -> "Invoked: " + StableKey.value key

    let contracts
        subject
        snapshot
        fileIdentity
        hash
        (declarations: DeclarationContract list)
        (relations: RelationSummary list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        =
        let relationIndex =
            relations |> List.map (fun value -> value.Hash, value.Descriptor) |> Map.ofList

        let selected kind = subject = "api" || subject = kind

        let explain (declaration: DeclarationContract) =
            let key = StableKey.value declaration.DeclarationKey

            let fact kind properties =
                { Kind = kind
                  Subject = key
                  Properties = properties }

            let truth =
                [ match declaration.Shape with
                  | FunctionDeclaration value ->
                      if subject = "api" then
                          yield
                              fact
                                  "signature"
                                  ([ "result", StableKey.value value.ResultType ]
                                   @ (value.Parameters
                                      |> List.mapi (fun index parameter ->
                                          $"parameter[{index}]",
                                          $"{parameter.Name}; {parameter.Role}; {parameter.Mode}; {StableKey.value parameter.TypeKey}")))

                      if selected "ownership" then
                          yield
                              fact
                                  "ownership"
                                  (value.Parameters
                                   |> List.mapi (fun index parameter ->
                                       $"parameter[{index}]", $"{parameter.Mode}; {StableKey.value parameter.TypeKey}"))

                      if selected "failure" then
                          yield
                              fact
                                  "failure"
                                  ([ "failure",
                                     value.FailureType |> Option.map StableKey.value |> Option.defaultValue "none"
                                     "controlled-panic", string value.MayPanic
                                     "fatal-trap", string value.MayTrap ]
                                   @ (value.TakeFailureDispositions
                                      |> List.map (fun (index, values) ->
                                          $"parameter[{index}]", values |> List.map disposition |> String.concat "; ")))

                      if selected "storage" then
                          yield
                              fact
                                  "storage"
                                  ([ "allocation-ceiling", if value.NoAlloc then "noalloc" else "may-allocate" ]
                                   @ (value.Parameters
                                      |> List.mapi (fun index parameter -> index, parameter)
                                      |> List.choose (fun (index, parameter) ->
                                          if parameter.Role = StorageDestination then
                                              Some($"parameter[{index}]", "StorageDestination")
                                          else
                                              None)))

                      if selected "execution" then
                          yield
                              fact
                                  "execution"
                                  [ "contract", execution value.Execution
                                    "actual", execution value.ActualExecution
                                    "blocking", string value.Effects.Blocking
                                    "effects", value.Effects.Domains |> List.map string |> String.concat ", " ]

                      if selected "borrow" then
                          yield
                              fact
                                  "access"
                                  (value.Accesses |> List.mapi (fun index access -> string index, string access))
                  | TypeDeclaration value when selected "ownership" ->
                      yield
                          fact
                              "ownership"
                              [ "move-only-root", string value.MoveOnlyRoot
                                "must-drop-root", string value.MustDropRoot
                                "no-suspend-root", string value.NoSuspendRoot
                                "no-send-root", string value.NoSendRoot ]
                  | _ -> ()
                  if selected "borrow" then
                      for relationHash in declaration.Relations do
                          match Map.tryFind relationHash relationIndex with
                          | Some descriptor ->
                              yield
                                  fact
                                      "borrow"
                                      (RelationDescriptor.relations descriptor
                                       |> List.mapi (fun index relation -> string index, string relation))
                          | None -> ()
                  if subject = "api" then
                      yield
                          fact
                              "api"
                              [ "declaration", key
                                "module", StableKey.value declaration.ModuleKey
                                "source-form", Projection.synthesizeDeclaration fixedArrays declaration ] ]

            let missingRelation =
                declaration.Relations
                |> List.exists (fun key -> not (relationIndex.ContainsKey key))

            { SubjectIdentity = key
              Name = declaration.Name
              Truth = truth
              Cause = "verified public declaration contract"
              Witnesses = []
              Consequence = "Consumers must satisfy this normalized public contract."
              UnsupportedReason =
                if missingRelation && selected "borrow" then
                    Some "A referenced relation summary was not supplied."
                elif truth.IsEmpty then
                    Some "This declaration has no facts for the selected subject in the current explanation view."
                else
                    Some "The public contract does not retain the private operation that introduced an inferred fact." }

        let conformanceExplanations =
            if subject <> "api" && subject <> "borrow" then
                []
            else
                conformances
                |> List.sortBy _.ConformanceKey
                |> List.map (fun conformance ->
                    let key = StableKey.value conformance.ConformanceKey

                    let associated =
                        conformance.AssociatedItems
                        |> List.map (fun (name, value) ->
                            name,
                            match value with
                            | AssociatedTypeContract key -> StableKey.value key
                            | AssociatedConstructorContract(arity, key) -> $"arity {arity}: {StableKey.value key}"
                            | AssociatedConstContract value -> string value
                            | AssociatedRelationContract hash ->
                                Map.tryFind hash relationIndex
                                |> Option.map (RelationDescriptor.relations >> List.map string >> String.concat "; ")
                                |> Option.defaultValue ("unavailable relation: " + ContentHash.value hash))

                    { SubjectIdentity = key
                      Name =
                        "conformance "
                        + StableKey.value conformance.TargetTypeKey
                        + " to "
                        + StableKey.value conformance.InterfaceKey
                      Truth =
                        [ { Kind = "conformance"
                            Subject = key
                            Properties =
                              [ "target", StableKey.value conformance.TargetTypeKey
                                "interface", StableKey.value conformance.InterfaceKey ]
                              @ associated
                              @ (conformance.MemberBindings
                                 |> List.map (fun (slot, implementation) ->
                                     StableKey.value slot, StableKey.value implementation)) } ]
                      Cause = "verified nominal conformance contract"
                      Witnesses = []
                      Consequence =
                        "Consumers use these selected members and associated facts without repeating implementation search."
                      UnsupportedReason =
                        Some "The public conformance does not retain private implementation source locations." })

        { SchemaVersion = 1
          Subject = subject
          SnapshotIdentity = snapshot
          FileIdentity = fileIdentity
          PublicContractHash = Some hash
          Explanations =
            (declarations |> List.sortBy _.DeclarationKey |> List.map explain)
            @ conformanceExplanations
          Diagnostics = []
          Repairs = []
          UnsupportedReason =
            Some
                "Private operation history is unavailable except for reported borrow and execution witnesses; repairs are limited to authenticated canonical candidates." }

    let renderJson (report: SemanticExplanationReportV1) =
        JsonSerializer.Serialize(
            report,
            JsonSerializerOptions(WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase)
        )

    let unsupported subject snapshot file reason : SemanticExplanationReportV1 =
        { SchemaVersion = 1
          Subject = subject
          SnapshotIdentity = snapshot
          FileIdentity = Some file
          PublicContractHash = None
          Explanations = []
          Diagnostics = []
          Repairs = []
          UnsupportedReason = Some reason }

    let rejected subject snapshot file (diagnostics: Diagnostic list) =
        let diagnostics =
            diagnostics |> Diagnostics.order |> List.map SemanticServices.semanticDiagnostic

        { SchemaVersion = 1
          Subject = subject
          SnapshotIdentity = snapshot
          FileIdentity = Some file
          PublicContractHash = None
          Explanations =
            diagnostics
            |> List.map (fun diagnostic ->
                let identity =
                    snapshot
                    + ":"
                    + diagnostic.Id
                    + ":"
                    + (diagnostic.Range
                       |> Option.map (fun range -> $"{range.Start}:{range.Length}")
                       |> Option.defaultValue "file")

                { SubjectIdentity = identity
                  Name = diagnostic.Id
                  Truth =
                    [ { Kind = "source-rejection"
                        Subject = identity
                        Properties =
                          [ "diagnostic", diagnostic.Id
                            "owner", diagnostic.Stage
                            "category", diagnostic.Category ] } ]
                  Cause = diagnostic.Message
                  Witnesses =
                    (diagnostic.Range
                     |> Option.map (fun range -> { Role = "primary"; Range = range })
                     |> Option.toList)
                    @ (diagnostic.Related
                       |> List.map (fun range -> { Role = "related"; Range = range }))
                  Consequence = "The source is rejected by the named compiler stage."
                  UnsupportedReason =
                    Some "The diagnostic owner did not supply a verified public contract or an equivalent repair." })
          Diagnostics = diagnostics
          Repairs = []
          UnsupportedReason =
            Some "Source rejection prevented a verified public contract; no repair equivalence was proven." }

    let renderHuman (report: SemanticExplanationReportV1) =
        [ yield $"{report.Subject}: snapshot {report.SnapshotIdentity}"
          yield! report.FileIdentity |> Option.map (fun file -> "file: " + file) |> Option.toList
          yield "locations: zero-based UTF-16 offsets, start:length"
          for explanation in report.Explanations do
              yield $"{explanation.Name} ({explanation.SubjectIdentity})"

              for fact in explanation.Truth do
                  for name, value in fact.Properties do
                      yield $"  {fact.Kind}.{name}: {value}"

              yield $"  cause: {explanation.Cause}"

              for witness in explanation.Witnesses do
                  yield $"  {witness.Role}: {witness.Range.Start}:{witness.Range.Length}"

              yield $"  consequence: {explanation.Consequence}"

              yield!
                  explanation.UnsupportedReason
                  |> Option.map (fun reason -> $"  unknown: {reason}")
                  |> Option.toList
          for diagnostic in report.Diagnostics do
              yield $"{diagnostic.Id}: {diagnostic.Message}"

              yield!
                  diagnostic.Range
                  |> Option.map (fun range -> $"  primary: {range.Start}:{range.Length}")
                  |> Option.toList

              for range in diagnostic.Related do
                  yield $"  related: {range.Start}:{range.Length}"

              for note in diagnostic.Notes do
                  yield "  note: " + note
          for repair in report.Repairs do
              for fix in repair.Fixes do
                  yield $"repair {fix.Id}: {fix.Message} at {fix.Range.Start}:{fix.Range.Length}"
                  yield "  replacement: " + JsonSerializer.Serialize(fix.Replacement)

                  yield
                      $"  preconditions: snapshot {repair.SnapshotIdentity}; file {repair.FileIdentity}; source {repair.SourceFingerprint}"

                  yield $"  expected public contract: unchanged {repair.ExpectedPublicContractHash}"
          yield!
              report.UnsupportedReason
              |> Option.map (fun reason -> $"unknown: {reason}")
              |> Option.toList ]
        |> String.concat Environment.NewLine
        |> fun text -> text + Environment.NewLine
