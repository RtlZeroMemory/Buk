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
          Notes = [] }

    let validateExecutable (builtins: BuiltinTypes) (module': BoundModule) =
        if module'.Name <> "Main" then
            Error [ diagnostic "SEM007" module' (TextRange.create 0 0) "entry source must declare module Main" ]
        else
            match
                module'.Functions
                |> List.filter (fun function' -> function'.OwnerTypeId.IsNone && function'.Name = "Main")
            with
            | [] -> Error [ diagnostic "SEM001" module' (TextRange.create 0 0) "entry module has no Main function" ]
            | _ :: second :: _ ->
                Error [ diagnostic "SEM003" module' second.Origin "entry module has duplicate Main functions" ]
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
            | [ main ] when main.ResultType <> builtins.I32 ->
                Error [ diagnostic "SEM005" module' main.Origin "Main must return i32" ]
            | [ main ] when main.FailureType.IsSome ->
                Error
                    [ diagnostic
                          "SEM138"
                          module'
                          main.Origin
                          "Main typed failure requires the later Startup failure policy" ]
            | [ main ] when main.ActualExecution = Suspending ->
                Error
                    [ diagnostic
                          "SEM316"
                          module'
                          main.Origin
                          "suspending Main requires an explicit RuntimeHost boundary" ]
            | [ main ] -> Ok { Module = module'; Main = Some main }
