// What this file is:
// Contract tests for the binder's query nodes (PERF-IDENTITY-001 T4.7).
// What it does:
// Pins today's cross-body fact behavior as edit scripts (a before and an after program,
// each bound clean), body-overlay isolation and the defects the overlay removes.
// Why and how:
// A small authenticated Kernel fixture uses the ordinary binder in process. Each fact
// script states which other function's diagnostic or contract an edit must change, so
// FRONT2's incremental comparator can replay the same pair through reuse.
namespace Buk.Tests

open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics"); Trait("Category", "BinderNodes")>]
type BinderNodeTests() =
    let prefix =
        "module Main; export union Never {} export union Result[T,E] { Ok(T), Err(E) } enum ReadError { Missing } "

    let bind source =
        Helpers.bindKernelFixture (Helpers.semanticContext ()) (prefix + source)

    let accepted source =
        match bind source with
        | Ok program -> program
        | Error problems ->
            problems
            |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
            |> String.concat "; "
            |> failwithf "expected an admitted program: %s"

    let readA =
        "func ReadA(code: i32): i32 fails ReadError { if code < 0 { fail ReadError.Missing; } return code; } "

    let failureMembers (program: ExecutableProgram) name =
        let function' =
            program.Module.Functions
            |> List.append (program.Module.FunctionTemplates |> List.map _.Function)
            |> List.find (fun function' -> function'.Name = name)

        function'.FailureType

    // Defect (PERF-IDENTITY-001 FRONT §6.2): a generic bare-`fails` template applied by an
    // earlier inferred body keeps the applied header of its first request.
    [<Fact(Skip = "defect FRONT §6.2 (SEM129 at 68061041); fixed by discarding speculative overlays (F3)")>]
    member _.``a generic bare-fails template applied before its inference completes is admitted``() =
        let program =
            accepted (
                readA
                + "func F(code: i32): i32 fails { return try G(1, code); } "
                + "func G[T](value: T, code: i32): i32 fails { return try ReadA(code); } "
                + "export func Main(): i32 { return F(-1) catch { error: ReadError => 42, }; }"
            )

        Assert.True((failureMembers program "F").IsSome)

    // Control for §6.2: the same program with the template declared before its caller.
    [<Fact>]
    member _.``a generic bare-fails template declared before its caller is admitted``() =
        let program =
            accepted (
                readA
                + "func G[T](value: T, code: i32): i32 fails { return try ReadA(code); } "
                + "func F(code: i32): i32 fails { return try G(1, code); } "
                + "export func Main(): i32 { return F(-1) catch { error: ReadError => 42, }; }"
            )

        Assert.True((failureMembers program "F").IsSome)

    // Defect (PERF-IDENTITY-001 FRONT §6.1): every inference round binds a bare-`fails` body
    // again, and each round's closure environment type stays published.
    [<Fact(Skip = "defect FRONT §6.1 (3 environments for 1 closure at 68061041); fixed by discarding speculative overlays (F3)")>]
    member _.``inference rounds publish one closure environment per closure``() =
        let program =
            accepted (
                readA
                + "func Apply(take callback: (func (i32): i32 fails ReadError), value: i32): i32 fails ReadError { return try callback(value); } "
                + "func H(code: i32): i32 fails { return try Apply(|item| try ReadA(item + code), code); } "
                + "export func Main(): i32 { return H(-1) catch { error: ReadError => 42, }; }"
            )

        let environments =
            program.Module.Types
            |> List.filter (fun definition -> definition.Name.StartsWith "Closure")

        Assert.Single environments |> ignore

    // Defect (PERF-IDENTITY-001 FRONT §6.1): inference rounds rebind a generic closure and
    // leave type applications of templates the rounds dropped.
    [<Fact>]
    member _.``inference rounds leave no type application of a dropped closure template``() =
        let program =
            accepted (
                readA
                + "func Apply[T](value: T, take callback: (func (T): i32 fails ReadError)): i32 fails ReadError { return try callback(value); } "
                + "func H[T](value: T, code: i32): i32 fails { return try Apply(value, |item| try ReadA(code)); } "
                + "export func Main(): i32 { return H(1, -1) catch { error: ReadError => 42, }; }"
            )

        let known =
            Seq.append
                (program.Module.TypeTemplates |> Seq.map _.Definition.TypeId)
                (program.Module.Types |> Seq.map _.TypeId)
            |> Set.ofSeq

        let dangling =
            program.Module.TypeApplications
            |> List.filter (fun application -> not (known.Contains application.TemplateTypeId))

        Assert.Empty dangling
