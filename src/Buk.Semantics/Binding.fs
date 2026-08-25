namespace Buk.Semantics

open System.Globalization
open Buk.Base
open Buk.SourceSyntax

type BoundExpression = Int32Constant of int32

type BoundBody =
    { ResultType: TypeId
      ReturnExpression: BoundExpression }

type BoundFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      ParameterCount: int
      ResultType: TypeId
      Body: BoundBody
      Origin: TextRange }

type BoundModule =
    { ModuleId: ModuleId
      Name: string
      FileId: SourceFileId
      Functions: BoundFunction list }

type ExecutableProgram =
    { Module: BoundModule
      Main: BoundFunction }

[<RequireQualifiedAccess>]
module Binding =
    let private diagnostic id (tree: SyntaxTree) range message =
        { Id = id
          Category = Semantic
          Stage = "binding"
          FileId = Some tree.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }

    let private syntaxDiagnostics (tree: SyntaxTree) =
        tree.Diagnostics
        |> List.map (fun problem ->
            { Id = problem.Id
              Category = Syntax
              Stage = "syntax"
              FileId = Some tree.FileId
              Range = Some problem.Range
              Message = problem.Message
              Related = []
              Notes = [] })

    let private bindType
        (context: SemanticContext)
        (tree: SyntaxTree)
        (syntax: Token option)
        : Result<TypeId, Diagnostic> =
        match syntax |> Option.map _.Text with
        | Some "i32" -> Ok((SemanticContext.builtins context).I32)
        | Some name ->
            Error(diagnostic "SEM005" tree (TextRange.create 0 0) $"unsupported return type '{name}'; expected i32")
        | None -> Error(diagnostic "SEM005" tree (TextRange.create 0 0) "missing return type")

    let private bindFunction (tree: SyntaxTree) (context: SemanticContext) (syntax: FunctionSyntax) =
        let returnValue =
            syntax.ReturnValue
            |> Option.bind (fun token ->
                match System.Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Some value
                | false, _ -> None)

        match syntax.Name |> Option.map _.Text, returnValue, bindType context tree syntax.ReturnType with
        | Some name, Some value, Ok resultType ->
            let functionId, context = SemanticContext.addFunction context
            let bodyId, context = SemanticContext.addBody context

            Ok(
                { FunctionId = functionId
                  BodyId = bodyId
                  Name = name
                  Exported = syntax.ExportKeyword.IsSome
                  ParameterCount = syntax.Parameters.Length
                  ResultType = resultType
                  Body =
                    { ResultType = resultType
                      ReturnExpression = Int32Constant value }
                  Origin = syntax.Range },
                context
            )
        | None, _, _ -> Error(diagnostic "SEM008" tree syntax.Range "function name is missing")
        | _, None, _ -> Error(diagnostic "SEM006" tree syntax.Range "function must return an i32 integer literal")
        | _, _, Error problem -> Error problem

    let bindModule (context: SemanticContext) (tree: SyntaxTree) =
        if not (List.isEmpty tree.Diagnostics) then
            Error(syntaxDiagnostics tree)
        else
            match tree.ModulePath with
            | [] -> Error [ diagnostic "SEM007" tree (TextRange.create 0 0) "module declaration is missing" ]
            | modulePath ->
                let moduleName = modulePath |> List.map _.Text |> String.concat "."
                let moduleId, mutableContext = SemanticContext.addModule context
                let mutable currentContext = mutableContext
                let functions = ResizeArray<BoundFunction>()
                let errors = ResizeArray<Diagnostic>()

                for syntax in tree.Functions do
                    match bindFunction tree currentContext syntax with
                    | Ok(bound, nextContext) ->
                        functions.Add bound
                        currentContext <- nextContext
                    | Error problem -> errors.Add problem

                if errors.Count > 0 then
                    Error(errors |> Seq.toList)
                else
                    Ok
                        { ModuleId = moduleId
                          Name = moduleName
                          FileId = tree.FileId
                          Functions = functions |> Seq.toList }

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

    let validateExecutable i32 (module': BoundModule) =
        if module'.Name <> "Main" then
            Error [ diagnostic "SEM007" module' (TextRange.create 0 0) "entry source must declare module Main" ]
        else
            let candidates =
                module'.Functions |> List.filter (fun function' -> function'.Name = "Main")

            match candidates with
            | [] -> Error [ diagnostic "SEM001" module' (TextRange.create 0 0) "entry module has no Main function" ]
            | _ :: second :: _ ->
                Error [ diagnostic "SEM003" module' second.Origin "entry module has duplicate Main functions" ]
            | [ main ] ->
                if not main.Exported then
                    Error [ diagnostic "SEM002" module' main.Origin "Main must be exported" ]
                elif main.ParameterCount <> 0 then
                    Error [ diagnostic "SEM004" module' main.Origin "Main parameters are unsupported in NS-001" ]
                elif main.ResultType <> i32 then
                    Error [ diagnostic "SEM005" module' main.Origin "Main must return i32" ]
                else
                    Ok { Module = module'; Main = main }
