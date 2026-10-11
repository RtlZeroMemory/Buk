// What this file is:
// Replay tests of body products kept across requests (PERF-IDENTITY-001 FRONT2, T4.7 c/d).
// What it does:
// Binds programs twice on one retained executor, so the second binding replays the first
// binding's kept body products, and compares the result with a fresh binding of the same
// source: over every bindable corpus program unchanged, after an edit that only moves later
// positions, and after an edit that also renumbers later bodies' locals.
// Why and how:
// Replay must equal a fresh bind exactly (spec T4.7, ruling R11): the bound module's structural
// fingerprint covers every function, template, type and store-derived table the binder
// publishes, so a missing replayed write, a wrong identity or an unmoved range shows as a
// fingerprint difference. The Kernel-renamed binder fixture binds without imports.
namespace Buk.Tests

open System
open System.IO
open System.Threading
open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics"); Trait("Category", "BodyReplay")>]
type BodyReplayTests() =
    static let reasons = System.Collections.Generic.Dictionary<string, int64>()

    let kernel (text: string) =
        text.Replace("module Main;", "module Std.Kernel;")

    // One request of a retained executor: the binding and the bodies it bound.
    let request (queries: QueryExecutor) (text: string) =
        queries.ResetStatistics()
        queries.BeginRequest()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = CancellationToken.None
              Package = "Buk.Std.Kernel"
              Environment = "body-replay-tests" }

        let result =
            Binding.bindPackageModuleObserving
                (fun _ _ -> ())
                (Some reuse)
                "Buk.Std.Kernel"
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                (Helpers.parse (kernel text))

        queries.RetainCurrent()

        for name, count in queries.Counters() do
            if name.StartsWith "DEV-" then
                lock reasons (fun () ->
                    reasons[name] <- (match reasons.TryGetValue name with | true, v -> v | _ -> 0L) + count)

        let counter name =
            queries.Counters()
            |> List.tryFind (fst >> (=) name)
            |> Option.map snd
            |> Option.defaultValue 0L

        result, counter "bodies-bound", counter "DEV-demanded"

    let fresh (text: string) =
        Binding.bindPackageModuleObserving
            (fun _ _ -> ())
            None
            "Buk.Std.Kernel"
            (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
            (Helpers.semanticContext ())
            (Helpers.parse (kernel text))

    let outcome (result: Result<BoundModule, Diagnostic list>) =
        match result with
        | Ok bound ->
            "ok "
            + (Microsoft.FSharp.Reflection.FSharpType.GetRecordFields(typeof<BoundModule>)
               |> Array.map (fun field ->
                   field.Name + "=" + (ContentHash.value (StructuralFingerprint.ofValue (field.GetValue bound))).Substring(0, 8))
               |> String.concat " ")
        | Error problems ->
            "error "
            + (problems
               |> List.map (fun problem -> $"{problem.Id} {problem.Range} {problem.Message}")
               |> String.concat "; ")

    let corpus () =
        let root =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "tests", "corpus")

        [ for kind in [ "check"; "run" ] do
              for file in
                  Directory.EnumerateFiles(Path.Combine(root, kind), "*.buk", SearchOption.AllDirectories)
                  |> Seq.sort do
                  let text = File.ReadAllText file

                  if not (text.Contains "import ") then
                      Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'), text ]

    // The source offset just inside the first ordinary body's opening brace, if any.
    let firstBody (text: string) =
        let tree = Helpers.parse (kernel text)
        let lexemes = BodyReuse.lexemes tree

        tree.Functions
        |> List.filter (fun function' -> function'.InferredFailure.IsNone)
        |> List.choose (BodyReuse.span lexemes)
        |> List.sortBy fst
        |> List.tryHead
        |> Option.map (fun (start, _) -> start + 1)

    // Replays `before`'s kept products into a binding of `after` and compares it with a fresh
    // binding of `after`; returns a violation and whether any body replayed.
    let compare (before: string) (after: string) =
        let queries = QueryExecutor(QueryLimits.defaults, true, true)
        let first, _, _ = request queries before
        let replayed, bound, demanded = request queries after
        let expected = outcome (fresh after)
        let actual = outcome replayed

        match first with
        | Error _ -> None, false
        | Ok _ ->
            let difference =
                if expected = actual then
                    None
                else
                    let left = expected.Split ' '
                    let right = actual.Split ' '

                    if left.Length = right.Length then
                        Array.zip left right
                        |> Array.filter (fun (a, b) -> a <> b)
                        |> Array.map (fun (a, _) -> a.Split('=')[0])
                        |> String.concat ","
                        |> Some
                    else
                        Some $"replay {actual} <> fresh {expected}"

            difference, demanded > bound

    let sweep (edit: string -> string option) =
        let violations = ResizeArray<string>()
        let mutable compared = 0
        let mutable reused = 0

        for name, text in corpus () do
            match edit text with
            | None -> ()
            | Some after ->
                try
                    match compare text after with
                    | Some violation, _ -> violations.Add $"{name}: {violation}"
                    | None, replayed ->
                        compared <- compared + 1

                        if replayed then
                            reused <- reused + 1
                with error ->
                    violations.Add $"{name}: {error.Message}"

        compared, reused, List.ofSeq violations

    [<Fact>]
    member _.``positions encode relative to their body or in layer coordinates and decode after a move``() =
        let spans = BodyReuse.spans [ 10, 20; 30, 45 ]
        let moved = BodyReuse.spans [ 10, 25; 35, 50 ]

        for position in [ 0; 9; 20; 25; 29; 45; 60 ] do
            let encoded = BodyReuse.encode spans None position |> Option.get
            let expected = if position >= 45 then position + 5 elif position >= 20 then position + 5 else position
            Assert.Equal(expected, BodyReuse.decode moved None encoded)

        Assert.Equal(None, BodyReuse.encode spans None 15)
        Assert.Equal(Some 5, BodyReuse.encode spans (Some(30, 45)) 35)
        Assert.Equal(40, BodyReuse.decode moved (Some(35, 50)) 5)

    [<Fact>]
    member _.``an unchanged program replays every body exactly``() =
        let compared, reused, violations = sweep Some
        Assert.True(violations.IsEmpty, $"{violations.Length} violations: " + String.concat " || " (List.truncate 25 violations))
        Assert.True(compared > 400, $"only {compared} corpus programs compared")
        Assert.True(reused * 10 > compared * 9, $"only {reused} of {compared} programs replayed a body; " + String.concat ", " (reasons |> Seq.map (fun pair -> $"{pair.Key}={pair.Value}")))

    [<Fact>]
    member _.``a comment in the first body moves every later body and replay stays exact``() =
        let edit (text: string) =
            firstBody text
            |> Option.map (fun offset -> text.Insert(offset, " /* moved */ "))

        let compared, reused, violations = sweep edit
        Assert.True(violations.IsEmpty, $"{violations.Length} violations: " + String.concat " || " (List.truncate 25 violations))
        Assert.True(compared > 400, $"only {compared} corpus programs compared")
        Assert.True(reused * 2 > compared, $"only {reused} of {compared} programs replayed a body; " + String.concat ", " (reasons |> Seq.map (fun pair -> $"{pair.Key}={pair.Value}")))

    [<Fact>]
    member _.``a new local in the first body renumbers later bodies and replay stays exact``() =
        let edit (text: string) =
            firstBody text
            |> Option.map (fun offset -> text.Insert(offset, " let replay_edit_local: i32 = 0; "))

        let _, _, violations = sweep edit
        Assert.True(violations.IsEmpty, $"{violations.Length} violations: " + String.concat " || " (List.truncate 25 violations))
