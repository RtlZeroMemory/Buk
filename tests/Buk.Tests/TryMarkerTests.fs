// What this file is:
// Focused contract tests for explicit native failure propagation.
// What it does:
// Checks ordinary and callable call scopes, D12 Result transitions, explicit
// handling, canonical redundancy and independent closure bodies.
// Why and how:
// A small authenticated Kernel fixture uses the ordinary binder. Tests inspect
// admitted bodies and rejected source ranges without loading unmigrated Std.
namespace Buk.Tests

open Buk.Base
open Buk.Semantics
open Buk.Compiler
open System.IO
open System.Text
open Xunit

[<Trait("Slice", "semantics")>]
type TryMarkerTests() =
    let bind source =
        Helpers.bindKernelFixture
            (Helpers.semanticContext ())
            ("module Main; export union Never {} export union Result[T,E] { Ok(T), Err(E) } enum Error { Bad } "
             + source)

    let errors source =
        match bind source with
        | Error problems -> problems
        | Ok _ -> failwith "expected a rejected failure contract"

    [<Fact>]
    member _.``unmarked ordinary propagation names the failing call``() =
        let problems =
            errors
                "func Read(): i32 fails Error { fail .Bad; } func Forward(): i32 fails Error { return Read(); } export func Main(): i32 { return 42; }"

        let problem = Assert.Single problems
        Assert.Equal("SEM410", problem.Id)
        Assert.Contains("Read", problem.Message)
        Assert.True(problem.Range.IsSome)

    [<Fact>]
    member _.``one prefix covers nested calls while handling needs no prefix``() =
        bind
            "func Read(value: i32): i32 fails Error { return value; } func Add(left: i32, right: i32): i32 { return left + right; } func Forward(): i32 fails Error { return try Add(Read(20), Read(22)); } export func Main(): i32 { return Forward() catch { _ => 0, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``native call edge and Result reentry are distinct``() =
        let program =
            bind
                "func Read(): Result[i32,Error] fails Error { return .Ok(42); } func Once(): Result[i32,Error] fails Error { return try Read(); } func Twice(): i32 fails Error { return try (try Read()); } export func Main(): i32 { return Twice() catch { _ => 0, }; }"
            |> Helpers.get

        let once = program.Module.Functions |> List.find (fun value -> value.Name = "Once")

        let twice =
            program.Module.Functions |> List.find (fun value -> value.Name = "Twice")

        Assert.True(
            once.Body.Statements
            |> List.exists (function
                | BoundReturn(_, { Kind = BoundCall _ }, _) -> true
                | _ -> false)
        )

        Assert.True(
            twice.Body.Statements
            |> List.exists (function
                | BoundReturn(_, { Kind = BoundTryResult({ Kind = BoundCall _ }, _, _, _, _, _, _, _) }, _) -> true
                | _ -> false)
        )

    [<Fact>]
    member _.``catch handler calls are covered by the leading prefix``() =
        bind
            "func Read(): i32 fails Error { fail .Bad; } func Forward(): i32 fails Error { return try Read() catch { _ => Read(), }; } export func Main(): i32 { return Forward() catch { _ => 42, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``explicit fail is visible while its operand call still requires a marker``() =
        let problem =
            errors
                "func Make(): Error fails Error { return .Bad; } func Forward(): i32 fails Error { fail Make(); } export func Main(): i32 { return 42; }"
            |> Assert.Single

        Assert.Equal("SEM410", problem.Id)

        bind
            "func Forward(): i32 fails Error { fail .Bad; } export func Main(): i32 { return Forward() catch { _ => 42, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``Never substitution is infallible but an open template stays potentially failing``() =
        let program =
            bind
                "func Read[E](): i32 fails E { return 42; } func Forward[E](): i32 fails E { return try Read[E](); } export func Main(): i32 { return Read[Never](); }"
            |> Helpers.get

        Assert.DoesNotContain(program.Module.CanonicalFixCandidates, fun fix -> fix.Id = "CAN020")

    [<Fact>]
    member _.``redundant prefix is an admitted located canonical removal``() =
        let program =
            bind "func Read(): i32 { return 42; } export func Main(): i32 { return try Read(); }"
            |> Helpers.get

        let fix =
            program.Module.CanonicalFixCandidates
            |> List.filter (fun fix -> fix.Id = "CAN020")
            |> Assert.Single

        Assert.Equal("", fix.Replacement)
        Assert.True(fix.Range.Length > 0)

    [<Fact>]
    member _.``await try is rejected at the wrapper``() =
        let problems =
            errors "func Read(): i32 { return 42; } export func Main(): i32 { return await try Read(); }"

        Assert.Contains(problems, fun problem -> problem.Id = "SEM411")

    [<Fact>]
    member _.``a prefix outside a closure does not cover its body``() =
        let problems =
            errors
                "func Read(): i32 fails Error { fail .Bad; } func Apply(func action(): i32 fails Error): i32 fails Error { return try action(); } func Forward(): i32 fails Error { return try Apply(|| Read()); } export func Main(): i32 { return 42; }"

        Assert.Contains(problems, fun problem -> problem.Id = "SEM410" && problem.Message.Contains("Read"))

        bind
            "func Read(): i32 fails Error { return 42; } func Apply(func action(): i32 fails Error): i32 fails Error { return try action(); } func Forward(): i32 fails Error { return try Apply(|| try Read()); } export func Main(): i32 { return Forward() catch { _ => 0, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``attempt materializes the native call edge``() =
        bind
            "func Read(): i32 fails Error { fail .Bad; } export func Main(): i32 { let result: Result[i32,Error] = attempt Read(); return match result { .Ok(value) => value, .Err(_) => 42, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``rejected propagation repair precedes await and authenticates its source``() =
        let source =
            "module Main; export enum Error { Bad } export interface Reader { func Read(self): i32 fails Error suspends; } export func Forward[R](reader: R): i32 fails Error requires R: Reader { return await R.Read(reader); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains(report.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM410")

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN019") |> Assert.Single

        Assert.Equal(source.IndexOf("await R.Read", System.StringComparison.Ordinal), fix.Range.Start)
        Assert.Equal("try ", fix.Replacement)
        Assert.Equal("machine-applicable", fix.Applicability)

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        Assert.Contains("try await R.Read(reader)", repaired)

        Assert.True(
            Service.applySemanticFix (Encoding.UTF8.GetBytes(source + " ")) fix
            |> Result.isError
        )

    [<Fact>]
    member _.``redundant prefix is a service warning with its removal``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return try 42; }"

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let warning =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "CAN020")
            |> Assert.Single

        Assert.Equal("warning", warning.Severity)
        Assert.Contains(report.Fixes, fun fix -> fix.Id = warning.Id && fix.Replacement = "")
