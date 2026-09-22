// What this file is:
// Program is the command-line entry point for the compiler host.
// What it does:
// Dispatches the supported argument forms to Service or bindgen and prints their results.
// Why and how:
// The CLI preserves diagnostic, infrastructure, cancellation and capacity exit categories;
// semantic decisions and artifact construction stay with the invoked owners. Measure routes
// write opt-in nested timing JSON without changing ordinary build keys or admission.
namespace Buk.Compiler

open System
open System.IO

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
        | CompilationCancelled ->
            Console.Error.WriteLine("compilation cancelled")
            3
        | CompilationCapacity capacity ->
            Console.Error.WriteLine($"capacity: {capacity.Limit} limit {capacity.Maximum} exceeded at {capacity.Key}")
            4

    let private printResult (result: Result<string, CompilerFailure>) =
        match result with
        | Ok value ->
            Console.Write value
            0
        | Error failure -> printFailure failure

    // Report mode writes the observed debt without failing solely on noncompliance.
    // Strict mode still writes the report, then maps noncompliance to exit status one.
    let private numericPolicy directory output strict =
        match Service.numericPolicy directory strict with
        | Error failure -> printFailure failure
        | Ok report ->
            match Service.writeNumericPolicyReport output report with
            | Error failure -> printFailure failure
            | Ok path ->
                Console.WriteLine(
                    $"numeric-policy: {report.Files.Length} sources, {report.Violations} violations, compliant={report.Compliant}; {path}"
                )

                if strict && not report.Compliant then 1 else 0

    [<EntryPoint>]
    let main arguments =
        match arguments with
        | [| "numeric-policy"; directory; "--out"; output |] -> numericPolicy directory output false
        | [| "numeric-policy"; directory; "--out"; output; "--strict" |] -> numericPolicy directory output true
        | [| "numeric-policy"; "verify-inputs"; directory; report |] ->
            match
                Service.readNumericPolicyReport report
                |> Result.bind (Service.verifyNumericPolicyInputs directory)
            with
            | Ok() ->
                Console.WriteLine "numeric-policy inputs verified"
                0
            | Error failure -> printFailure failure
        | [| "build"; manifest; "--out"; output; "--profile"; profile |]
        | [| "build"; manifest; "--profile"; profile; "--out"; output |] ->
            match Service.buildWithOptimization profile manifest output with
            | Ok artifact ->
                Console.WriteLine artifact.ExecutablePath
                0
            | Error failure -> printFailure failure
        | [| "build"; manifest; "--out"; output |] ->
            match Service.build manifest output with
            | Ok artifact ->
                Console.WriteLine artifact.ExecutablePath
                0
            | Error failure -> printFailure failure
        | [| "measure"; "native"; manifest; "--out"; output; "--profile"; profile |]
        | [| "measure"; "native"; manifest; "--profile"; profile; "--out"; output |] ->
            let buildOut =
                Path.Combine(Path.GetTempPath(), "buk-measure-" + Guid.NewGuid().ToString("N"))

            try
                match Service.measureNativeWithOptimization profile manifest buildOut output with
                | Ok path ->
                    Console.WriteLine path
                    0
                | Error failure -> printFailure failure
            finally
                if Directory.Exists buildOut then
                    Directory.Delete(buildOut, true)
        | [| "measure"; "native"; manifest; "--out"; output; "--build-out"; buildOut; "--profile"; profile |]
        | [| "measure"; "native"; manifest; "--profile"; profile; "--out"; output; "--build-out"; buildOut |]
        | [| "measure"; "native"; manifest; "--build-out"; buildOut; "--out"; output; "--profile"; profile |]
        | [| "measure"; "native"; manifest; "--build-out"; buildOut; "--profile"; profile; "--out"; output |] ->
            match Service.measureNativeWithOptimization profile manifest buildOut output with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "measure"; "native"; manifest; "--out"; output |] ->
            let buildOut =
                Path.Combine(Path.GetTempPath(), "buk-measure-" + Guid.NewGuid().ToString("N"))

            try
                match Service.measureNative manifest buildOut output with
                | Ok path ->
                    Console.WriteLine path
                    0
                | Error failure -> printFailure failure
            finally
                if Directory.Exists buildOut then
                    Directory.Delete(buildOut, true)
        | [| "measure"; "native"; manifest; "--out"; output; "--build-out"; buildOut |]
        | [| "measure"; "native"; manifest; "--build-out"; buildOut; "--out"; output |] ->
            match Service.measureNative manifest buildOut output with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "measure"; "session"; manifest; "--out"; output |] ->
            match Service.measureSession manifest output with
            | Ok() -> 0
            | Error failure -> printFailure failure
        | [| "build"; manifest; "--out"; output; "--locked" |]
        | [| "build"; "--locked"; manifest; "--out"; output |] ->
            match Service.buildLocked manifest output with
            | Ok artifact ->
                Console.WriteLine artifact.ExecutablePath
                0
            | Error failure -> printFailure failure
        | [| "build"; manifest; "--out"; output; "--locked"; "--profile"; profile |]
        | [| "build"; manifest; "--locked"; "--profile"; profile; "--out"; output |]
        | [| "build"; "--locked"; manifest; "--out"; output; "--profile"; profile |]
        | [| "build"; "--locked"; "--profile"; profile; manifest; "--out"; output |] ->
            match Service.buildLockedWithOptimization profile manifest output with
            | Ok artifact ->
                Console.WriteLine artifact.ExecutablePath
                0
            | Error failure -> printFailure failure
        | [| "resolve"; manifest |] ->
            match Service.resolvePackages manifest with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "resolve"; manifest; "--profile"; profile |]
        | [| "resolve"; "--profile"; profile; manifest |] ->
            match Service.resolvePackagesWithOptimization profile manifest with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "package"; manifest; "--out"; output |] ->
            match Service.package manifest output with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "package"; manifest; "--out"; output; "--profile"; profile |]
        | [| "package"; manifest; "--profile"; profile; "--out"; output |] ->
            match Service.packageWithOptimization profile manifest output with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "emit"; "llvm"; manifest; "--profile"; profile; "--raw" |]
        | [| "emit"; "llvm"; manifest; "--raw"; "--profile"; profile |] ->
            Service.emitLlvmWithOptimization profile true manifest |> printResult
        | [| "emit"; "llvm"; manifest; "--profile"; profile |] ->
            Service.emitLlvmWithOptimization profile false manifest |> printResult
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
        | values when
            values.Length >= 6
            && values[0] = "authority"
            && values[1] = "grant"
            && values[2] = "--target"
            ->
            match Service.grantResolvedAuthorityForTarget values[3] values[4] (values[5..] |> Array.toList) with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | values when values.Length >= 4 && values[0] = "authority" && values[1] = "grant" ->
            let manifest = values[2]
            let packages = values[3..] |> Array.toList

            match Service.grantResolvedAuthority manifest packages with
            | Ok path ->
                Console.WriteLine path
                0
            | Error failure -> printFailure failure
        | [| "ffi"; "verify"; manifest |] -> Service.verifyFfiTreaties manifest |> printResult
        | [| "unsafe-map"; manifest |] -> Service.unsafeMap manifest false |> printResult
        | [| "unsafe-map"; "--json"; manifest |]
        | [| "unsafe-map"; manifest; "--json" |] -> Service.unsafeMap manifest true |> printResult
        | [| "explain"; "api"; beforeManifest; afterManifest; "--json" |] ->
            Service.semanticApiDifference beforeManifest afterManifest
            |> Result.map (Service.renderSemanticExplanation true)
            |> printResult
        | [| "explain"; subject; "--json"; manifest |]
        | [| "explain"; subject; manifest; "--json" |] ->
            Service.semanticExplanation subject manifest
            |> Result.map (Service.renderSemanticExplanation true)
            |> printResult
        | [| "explain"; "ffi"; manifest |] -> Service.explainFfi manifest |> printResult
        | [| "explain"; "api"; beforeManifest; afterManifest |] ->
            Service.semanticApiDifference beforeManifest afterManifest
            |> Result.map (Service.renderSemanticExplanation false)
            |> printResult
        | [| "explain"; "concurrency"; manifest |]
        | [| "concurrency-map"; manifest |] ->
            Service.semanticReport "concurrency" manifest
            |> Result.map Service.renderSemanticReport
            |> printResult
        | [| "facts"; operation; manifest |] ->
            Service.semanticReport operation manifest
            |> Result.map Service.renderSemanticReport
            |> printResult
        | [| "explain"; subject; manifest |] ->
            Service.semanticExplanation subject manifest
            |> Result.map (Service.renderSemanticExplanation false)
            |> printResult
        | _ ->
            Console.Error.WriteLine(
                "usage: bukc build [--locked] <buk.toml> --out <directory> [--profile baseline|o2|o3|size|size-aggressive] | bukc measure native <buk.toml> --out <sample.json> [--profile baseline|o2|o3|size|size-aggressive] [--build-out <directory>] | bukc measure session <buk.toml> --out <sample.json> | bukc resolve <buk.toml> [--profile baseline|o2|o3|size|size-aggressive] | bukc package <buk.toml> --out <archive.zip> [--profile baseline|o2|o3|size|size-aggressive] | bukc emit <hir|mir|llvm|c-header> <buk.toml> | bukc ffi bindgen <header> --module <name> --link <dependency> --out <file> | bukc authority grant [--target <triple>] <buk.toml> <package>... | bukc numeric-policy <root> --out <report.json> [--strict] | bukc numeric-policy verify-inputs <root> <report.json> | bukc ffi verify <buk.toml> | bukc unsafe-map [--json] <buk.toml> | bukc explain <ownership|failure|storage|borrow|execution|api> [--json] <buk.toml> | bukc explain api <before.toml> <after.toml> [--json] | bukc explain <ffi|concurrency> <buk.toml> | bukc concurrency-map <buk.toml> | bukc facts <check|allocation|borrow|iterator|ownership|failure|concurrency|test> <buk.toml>"
            )

            2
