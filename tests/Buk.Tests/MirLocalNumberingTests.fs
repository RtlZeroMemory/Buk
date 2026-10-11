// What this file is:
// Tests of PERF-IDENTITY-001 T4.5 (member MIRID): function-local MIR local numbering and the
// application local maps it relies on. `MirLocalNumberingTests` is an xUnit class of the MIR
// domain.
// What it does:
// Pins that a template-to-copy local map fails closed: a template local without a copy (or a
// copy without a template local) is an invariant failure at every owner that maps through an
// application (instantiation's body rewrite, the boundary-loan program, borrow diagnostics),
// never the raw local id. Pins that every function numbers its own locals from one (closures,
// defers and instances included) and that adding an unrelated function moves no other function's
// locals.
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

    // The locals of one function in a deterministic structural walk order.
    static let localSequence (function': MirFunction) =
        let flags =
            System.Reflection.BindingFlags.Public
            ||| System.Reflection.BindingFlags.NonPublic

        let locals = ResizeArray<int>()

        let rec walk (value: obj) =
            match value with
            | null
            | :? string
            | :? FunctionId -> ()
            | :? LocalId as local -> locals.Add(LocalId.value local)
            | _ ->
                let valueType = value.GetType()

                if valueType.IsPrimitive || valueType.IsEnum then
                    ()
                elif Microsoft.FSharp.Reflection.FSharpType.IsRecord(valueType, flags) then
                    Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(value, flags)
                    |> Array.iter walk
                elif Microsoft.FSharp.Reflection.FSharpType.IsTuple valueType then
                    Microsoft.FSharp.Reflection.FSharpValue.GetTupleFields value |> Array.iter walk
                elif (value :? System.Collections.IEnumerable) then
                    for item in value :?> System.Collections.IEnumerable do
                        walk item
                elif Microsoft.FSharp.Reflection.FSharpType.IsUnion(valueType, flags) then
                    let _, items =
                        Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(value, valueType, flags)

                    items |> Array.iter walk

        walk (box function')
        List.ofSeq locals

    static let loweredFunctions (source: string) =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let _, body = ApplicationLocalsShape.parts (box (Pipeline.lower builtins hir))
        (body.FunctionTemplates |> List.map _.Function) @ body.Functions

    // Closures (with captures), a defer, a pattern match and a generic application.
    static let shapes =
        "type Work = func(): i32; func Apply(value: i32): i32 { var offset = value + 1; let add: Work = [copy offset] || offset + 1; defer { offset = 0; } return match add() { 0 => 1, other => other, }; } func Keep[T](take value: T): T { let kept = value; return kept; } export func Main(): i32 { let start = 20; return Apply(Keep(start)) + 1; }"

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

    [<Fact>]
    member _.``every function numbers its own locals from one, below every temporary of lowering``() =
        let functions = loweredFunctions ("module Main; " + shapes)

        let withLocals =
            functions
            |> List.filter (fun function' -> not (localSequence function').IsEmpty)

        Assert.True(withLocals.Length >= 3)

        for function' in withLocals do
            let locals = localSequence function' |> List.distinct
            Assert.Equal(1, List.min locals)
            // Lowering numbers its temporaries from 1 <<< 30 and renames them into the function's
            // own space when the function is complete.
            Assert.True(List.max locals <= 4096, $"function {function'.FunctionId} keeps local {List.max locals}")

        // Equal function-local numbers occur in several functions: every cross-function table must
        // key by (function, local), which the corpus' native runs of closures, async frames,
        // defers, cleanups and instances exercise.
        Assert.True(
            withLocals
            |> List.filter (fun function' -> localSequence function' |> List.contains 1)
            |> List.length
            >= 3
        )

    [<Fact>]
    member _.``a function's locals do not move when an unrelated function is added before it``() =
        let original = loweredFunctions ("module Main; " + shapes) |> List.map localSequence

        let edited =
            loweredFunctions (
                "module Main; func Unrelated(value: i32): i32 { let doubled = value + value; let tripled = doubled + value; return match tripled { 0 => doubled, other => other, }; } "
                + shapes
            )
            |> List.map localSequence

        Assert.Equal(original.Length + 1, edited.Length)

        // Removing exactly one function's sequence from the edited program gives the original's.
        Assert.Contains([ 0 .. edited.Length - 1 ], fun index -> List.removeAt index edited = original)

    [<Fact>]
    member _.``a new local of a function comes from that function's own space``() =
        for function' in loweredFunctions ("module Main; " + shapes) do
            let locals = localSequence function'
            let expected = (0 :: locals |> List.max) + 1
            Assert.Equal(LocalId.create expected, MirFunctionLocals.next function')

    [<Fact>]
    member _.``the boundary-loan program rejects a template local the application does not map``() =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithWork ignore builtins

        let body = produced.Body
        let sourceLocals = Set.ofList body.SourceLocals

        // Drop one declared-local row of the application, as a corrupted sealed mapping would.
        let application, row =
            body.ApplicationLocals
            |> List.pick (fun application ->
                application.LocalIds
                |> List.tryFind (fun (template, _) -> sourceLocals.Contains(application.TemplateFunctionId, template))
                |> Option.map (fun row -> application, row))

        // Annotated: a partial application (an added parameter) must not compile as a value.
        let program (applications: MirApplicationLocals list) : BoundaryLoanProgram =
            let definitions = body.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList
            let arrays = body.FixedArrays |> List.map (fun row -> row.TypeId, row) |> Map.ofList

            BorrowModel.boundaryLoanProgram
                body.Phase
                ignore
                (MirFacts.functionStructures ())
                builtins
                (body.TypeConstructors |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
                (body.TypeApplications |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
                definitions
                arrays
                (MirFacts.createCrossingFacts builtins definitions arrays)
                (body.Functions |> List.map (fun row -> row.FunctionId, row) |> Map.ofList)
                (MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body body.Functions)
                (body.ImportedFunctions
                 |> List.map (fun row -> row.FunctionId, row)
                 |> Map.ofList)
                Map.empty
                (MirFacts.conformanceIndex body.Conformances)
                produced.States
                sourceLocals
                (Set.ofList body.SourcePatternLocals)
                applications
                (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                (MirFacts.genericParameterTypes body)
                (MirFacts.copyBoundTypes body)
                Map.empty
                (MirDiagnosticOrder.pointOrder body)

        program body.ApplicationLocals |> ignore

        let forged =
            body.ApplicationLocals
            |> List.map (fun candidate ->
                if candidate = application then
                    { candidate with
                        LocalIds = candidate.LocalIds |> List.filter ((<>) row) }
                else
                    candidate)

        Assert.Throws<InvalidOperationException>(fun () -> program forged |> ignore)
        |> ignore
