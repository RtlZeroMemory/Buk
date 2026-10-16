// What this file is:
// The EntryPoint executable-admission policy.
// What it does:
// Selects a top-level Main and checks its exported signature and execution constraints.
// Why and how:
// General binding already produced the module; keeping startup restrictions here lets
// library modules bind without pretending that every source must be an executable.

namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module EntryPoint =
    let private diagnostic id (module': BoundModule) range message =
        { Id = id
          Category = Semantic
          Stage = "entry-point"
          FileId = Some module'.FileId
          Range = Some range
          Message = message
          Related = []
          Fixes = []
          Notes = [] }

    // The entry file's module is the package's primary module; its name is free. In a
    // multi-module package, Main must be declared by that module; another module may declare
    // its own function named Main.
    let validateExecutable (builtins: BuiltinTypes) (module': BoundModule) =
        let definitions =
            module'.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            module'.FixedArrays
            |> List.map (fun array ->
                array.TypeId, OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
            |> Map.ofList

        let isMustDrop typeId =
            OwnershipObligations.requiresCleanup
                UnknownRequiresCleanup
                (OwnershipObligations.isCopyScalar builtins)
                (fun typeId ->
                    Map.tryFind typeId fixedArrays
                    |> Option.orElseWith (fun () ->
                        Map.tryFind typeId definitions
                        |> Option.map OwnershipObligations.semanticCleanupShape))
                typeId

        let cleanup typeId =
            (module'.Functions
             |> List.exists (fun function' -> function'.IsCleanup && function'.OwnerTypeId = Some typeId))
            || (module'.ImportedFunctions
                |> List.exists (fun function' -> function'.IsCleanup && function'.OwnerTypeId = Some typeId))

        let mains =
            module'.Functions
            |> List.filter (fun function' -> function'.OwnerTypeId.IsNone && function'.Name = "Main")

        let entryMains =
            mains
            |> List.filter (fun main -> module'.Modules.Functions[main.FunctionId] = module'.Name)

        match
            mains
            |> List.tryHead
            |> Option.map (fun main -> module'.Modules.Functions[main.FunctionId], main),
            entryMains
        with
        | Some(declaring, main), [] when declaring <> module'.Name ->
            Error
                [ diagnostic
                      "SEM368"
                      module'
                      main.Origin
                      $"Main is declared by module {declaring}; it must be declared by the entry file's module {module'.Name}" ]
        | _, candidates ->
            match candidates with
            | [] ->
                Error
                    [ diagnostic
                          "SEM001"
                          module'
                          module'.ModuleOrigin
                          $"entry module {module'.Name} has no Main function" ]
            // Two `Main` functions in one module bind one name twice (SEM370 at binding).
            | _ :: _ :: _ -> invalidOp "binding admitted two Main functions in the entry module"
            | [ main ] when not main.Exported ->
                Error [ diagnostic "SEM002" module' main.Origin "Main must be exported" ]
            | [ main ] when
                match main.Parameters with
                | [] -> false
                | [ parameter ] ->
                    not (
                        parameter.Role = StorageDestination
                        && parameter.Mode = Look
                        && parameter.Type = builtins.Allocator
                    )
                | _ -> true
                ->
                Error [ diagnostic "SEM004" module' main.Origin "Main accepts only one 'in: Allocator' parameter" ]
            | [ main ] when
                main.ResultType <> builtins.I32
                && not (main.ResultType = builtins.Unit && main.FailureType.IsSome)
                ->
                Error
                    [ diagnostic
                          "SEM005"
                          module'
                          main.Origin
                          "Main must return i32, or Unit with a declared failure type" ]
            | [ main ] when
                main.FailureType
                |> Option.exists (fun failure ->
                    isMustDrop failure
                    && not (
                        cleanup failure
                        || (Map.tryFind main.FunctionId module'.EntryFailureReports
                            |> Option.exists (fun plan -> plan.Cleanup.IsSome))
                    ))
                ->
                let failure = main.FailureType.Value

                let name =
                    Map.tryFind failure definitions
                    |> Option.map _.Name
                    |> Option.defaultValue (string failure)

                Error
                    [ diagnostic
                          "SEM138"
                          module'
                          main.Origin
                          $"Main failure type '{name}' has MustDrop obligations without an exact @cleanup role; catch and discharge the failure inside Main" ]
            | [ main ] when
                Map.tryFind main.FunctionId module'.EntryFailureReports
                |> Option.exists _.MissingFormattingSink
                ->
                Error
                    [ diagnostic
                          "SEM005"
                          module'
                          main.Origin
                          "Main failure conforms to canonical DisplayFormat; declare the Std.Platform dependency for stderr reporting, or catch and report the failure inside Main" ]
            | [ main ] when main.ActualExecution = Suspending ->
                Error
                    [ diagnostic
                          "SEM316"
                          module'
                          main.Origin
                          "suspending Main requires an explicit RuntimeHost boundary" ]
            | [ main ] -> Ok { Module = module'; Main = Some main }
