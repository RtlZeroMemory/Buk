// What this file is:
// Tests of PERF-IDENTITY-001 T4.5 (member MIRID): function-local MIR local numbering and the
// application local maps it relies on. `MirLocalNumberingTests` is an xUnit class of the MIR
// domain.
// What it does:
// Pins that a template-to-copy local map fails closed: a template local without a copy (or a
// copy without a template local) is an invariant failure at every owner that maps through an
// application (instantiation's body rewrite, the boundary-loan program, borrow diagnostics),
// never the raw local id.
// Why and how:
// With locals numbered per function, a raw template id names an unrelated local of the instance
// (wrong code), so the maps must be total. The forged cases drop one application row from a
// lowered SemanticGeneric body and drive the owners directly.
namespace Buk.Tests

open System
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirIdentity")>]
type MirLocalNumberingTests() =
    // One ordinary application of a template with a declared and a pattern local.
    static let source =
        "module Main; func Keep[T](take value: T, flag: i32): T { let kept = value; let level = match flag { 1 => 1, other => other + 1, }; _ = level; return kept; } export func Main(): i32 { return Keep(42, 1); }"

    static let lowered () =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let _, body = ApplicationLocalsShape.parts (box (Pipeline.lower builtins hir))
        builtins, body

    // The body with the application's last row removed, that row, and the application.
    static let withoutLastRow (body: UncheckedMir) =
        let application =
            body.FunctionApplications
            |> List.find (fun application -> application.LocalIds.Length >= 2)

        let removed = List.last application.LocalIds

        let forged =
            { body with
                FunctionApplications =
                    body.FunctionApplications
                    |> List.map (fun candidate ->
                        if candidate = application then
                            { candidate with
                                LocalIds = List.take (application.LocalIds.Length - 1) application.LocalIds }
                        else
                            candidate) }

        forged, removed, application

    [<Fact>]
    member _.``an application local map is total: an unmapped local is an invariant failure``() =
        let functionId = FunctionId.create 9

        let rows =
            [ LocalId.create 1, LocalId.create 7; LocalId.create 2, LocalId.create 8 ]

        let copies = Map.ofList rows
        let templates = MirApplicationLocals.templates rows

        Assert.Equal(LocalId.create 8, MirApplicationLocals.copyOf functionId copies (LocalId.create 2))
        Assert.Equal(LocalId.create 1, MirApplicationLocals.templateOf functionId templates (LocalId.create 7))

        Assert.Throws<InvalidOperationException>(fun () ->
            MirApplicationLocals.copyOf functionId copies (LocalId.create 3) |> ignore)
        |> ignore

        Assert.Throws<InvalidOperationException>(fun () ->
            MirApplicationLocals.templateOf functionId templates (LocalId.create 3)
            |> ignore)
        |> ignore

    [<Fact>]
    member _.``instantiation rejects a template local the application does not map``() =
        let builtins, body = lowered ()
        Assert.True(MirMaterialization.materializeFunctions builtins true body |> Result.isOk)
        let forged, _, _ = withoutLastRow body

        Assert.Throws<InvalidOperationException>(fun () ->
            MirMaterialization.materializeFunctions builtins true forged |> ignore)
        |> ignore

    [<Fact>]
    member _.``a borrow diagnostic of an instance rejects a copy local without a template local``() =
        let _, body = lowered ()
        let forged, (_, removedCopy), application = withoutLastRow body
        let _, keptCopy = application.LocalIds.Head

        let _, localOrigin, _, _, _ =
            BorrowDiagnostics.sourceOrigins forged application.FunctionId

        localOrigin keptCopy |> ignore

        Assert.Throws<InvalidOperationException>(fun () -> localOrigin removedCopy |> ignore)
        |> ignore
