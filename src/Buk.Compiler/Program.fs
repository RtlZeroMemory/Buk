namespace Buk.Compiler

open System

module Program =
    let private printFailure failure =
        match failure with
        | UserDiagnostics diagnostics ->
            diagnostics
            |> Buk.Semantics.Diagnostics.order
            |> List.iter (Buk.Semantics.Diagnostics.render >> Console.Error.WriteLine)

            1
        | InfrastructureFailure message ->
            Console.Error.WriteLine($"infrastructure: {message}")
            2

    let private printResult (result: Result<string, CompilerFailure>) =
        match result with
        | Ok value ->
            Console.Write value
            0
        | Error failure -> printFailure failure

    [<EntryPoint>]
    let main arguments =
        match arguments with
        | [| "build"; manifest; "--out"; output |] ->
            match Service.build manifest output with
            | Ok artifact ->
                Console.WriteLine artifact.ExecutablePath
                0
            | Error failure -> printFailure failure
        | [| "emit"; "hir"; manifest |] -> Service.emitHir manifest |> printResult
        | [| "emit"; "mir"; manifest |] -> Service.emitMir manifest |> printResult
        | [| "emit"; "llvm"; manifest |] -> Service.emitLlvm manifest |> printResult
        | [| "emit"; "c-header"; manifest |] -> Service.emitCHeader manifest |> printResult
        | [| "ffi"; "bindgen"; header; "--module"; moduleName; "--link"; dependency; "--out"; output |] ->
            match FfiBindgen.generate header moduleName dependency output with
            | Ok path ->
                Console.WriteLine path
                0
            | Error message ->
                Console.Error.WriteLine message
                2
        | [| "ffi"; "bindgen"; manifest; "--link"; dependency; "--module"; moduleName; "--out"; output |] ->
            match Service.generateFfiBindings manifest dependency moduleName output with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "ffi"; "authorize"; manifest |] ->
            match Service.authorizeRawFfi manifest with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "ffi"; "verify"; manifest |] -> Service.verifyFfiTreaties manifest |> printResult
        | [| "unsafe-map"; manifest |] -> Service.unsafeMap manifest false |> printResult
        | [| "unsafe-map"; "--json"; manifest |]
        | [| "unsafe-map"; manifest; "--json" |] -> Service.unsafeMap manifest true |> printResult
        | [| "explain"; "borrow"; manifest |] -> Service.explainBorrow manifest |> printResult
        | [| "explain"; "ffi"; manifest |] -> Service.explainFfi manifest |> printResult
        | [| "facts"; operation; manifest |] ->
            Service.semanticReport operation manifest
            |> Result.map Service.renderSemanticReport
            |> printResult
        | _ ->
            Console.Error.WriteLine(
                "usage: bukc build <buk.toml> --out <directory> | bukc emit <hir|mir|llvm|c-header> <buk.toml> | bukc ffi bindgen <header> --module <name> --link <dependency> --out <file> | bukc ffi authorize <buk.toml> | bukc ffi verify <buk.toml> | bukc unsafe-map [--json] <buk.toml> | bukc explain <borrow|ffi> <buk.toml> | bukc facts <check|allocation|borrow|iterator|ownership|failure|test> <buk.toml>"
            )

            2
