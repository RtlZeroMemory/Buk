// What this file is:
// Tests of the Take retention summary (BORROW-CLOSEOUT-002 C6 B2, decision CLOSEOUT-C6-RETENTION1) that a
// corpus header cannot state: the facts a hands-back or diverting call publishes.
// What it does:
// Binds the corpus case run/fallible-take-routes/b11-carrier-divert-into-change-param and checks that `Use`
// publishes Committed(Keep) for its Take owner and no Discharged fact: `Keep` consumes the carrier and keeps the
// owner in its `stash` argument (parameter-reached `p`), so the `use` of its fresh Holder discharges nothing of it.
// It also checks the re-admitted carriers' Discharged facts and that MIR refuses a forged local summary (MIR057).
// Why and how:
// A Discharged fact tells callers that the owner's borrows ended with its cleanup (BorrowForwarding
// failureDispositionsDischarge); a diverted owner survives in `p`, so that fact would be false (rev-c6-1 F3).
namespace Buk.Tests

open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type TakeRetentionTests() =
    let corpusSource relative =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        File.ReadAllLines(Path.Combine(root, "tests", "corpus", relative))
        |> Array.skipWhile (fun line -> line.StartsWith "//")
        |> String.concat "\n"

    [<Fact; Trait("Category", "TakeRetention")>]
    member _.``a diverting callee is the owner's disposition, never the hands-back use``() =
        // The semantic fixture has no Option, so the case's exit-code helper `Head` reads no element here.
        let bound =
            (corpusSource "run/fallible-take-routes/b11-carrier-divert-into-change-param.buk")
                .Replace(
                    "func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(x) => x, }; }",
                    "func Head(s: Span[i32]): i32 { return 1; }"
                )
            |> Helpers.bind
            |> Helpers.get

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let keep = (functionNamed "Keep").FunctionId
        let published = (functionNamed "Use").TakeFailureDispositions

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 2, [ Committed keep ] ], published)

        Assert.DoesNotContain(
            published |> List.collect snd,
            fun disposition ->
                match disposition with
                | Discharged _ -> true
                | _ -> false
        )

    // CO-R125: a write-capable argument is parameter-reached by its referent root. `Save` holds the
    // MutView it passes to the retaining `Keep` (RetainedIn = [0]) in a local `w` projected from its
    // parameter, so the owner stays in parameter-reached storage: Committed(Keep), never a
    // Discharged fact and no SEM174. (The corpus row derives the view from a parameter span through
    // GetMutChecked; the semantic fixture has no Option, so this binds the projection form.)
    [<Fact; Trait("Category", "TakeRetention")>]
    member _.``a local view over a parameter publishes the retaining callee as the disposition``() =
        let bound =
            "module Main; enum A { X } struct Holder { L: List[i32]; } struct Bag { W: MutView[Holder]; } func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } func Keep(w: MutView[Holder], take l: List[i32]) { w.Set(take Holder { L: take l }); } func Save(b: Bag, v: i32, take l: List[i32]): i32 fails A { let w = b.W; Keep(w, take l); return try FA(v); } export func Main(): i32 { return 42; }"
            |> Helpers.bind
            |> Helpers.get

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let keep = (functionNamed "Keep").FunctionId
        let published = (functionNamed "Save").TakeFailureDispositions

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 2, [ Committed keep ] ], published)

    // CO-R106: a hands-back callee that retains the owner nowhere (RetainedIn = []) beside a caller-local
    // write-capable argument is a carrier: the `use` of its Holder discharges the owner (Discharged(Close)).
    [<Theory; Trait("Category", "TakeRetention")>]
    [<InlineData("run/fallible-take-routes/bb1-u1-receiver-change-keep.buk")>]
    [<InlineData("run/fallible-take-routes/bb1-u6-write-token-keep.buk")>]
    [<InlineData("run/control/fallible-take-use-hand-back-local-change.buk")>]
    member _.``a non-retaining hands-back callee beside a caller-local argument is discharged by the use``
        (relative: string)
        =
        let bound = corpusSource relative |> Helpers.bind |> Helpers.get

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let close = (functionNamed "Close").FunctionId

        Assert.Equal<(int * TakeFailureDisposition list) list>(
            [ 1, [ Discharged close ] ],
            (functionNamed "Use").TakeFailureDispositions
        )

    // CO-R64 (a): MIR re-derives each published summary from the body and admits it only when the summary
    // covers the derived may-flow. `Keep` stores the owner in its `change` parameter (RetainedIn = [0]); a
    // forged summary that drops that position is refused (MIR057), and the binder's own summary is admitted.
    [<Theory; Trait("Category", "TakeRetention")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``MIR refuses a local retention summary its body does not support``(forge: bool) =
        let bound =
            (corpusSource "run/fallible-take-routes/bb1-u7-change-param-divert.buk")
                .Replace(
                    "func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(x) => x, }; }",
                    "func Head(s: Span[i32]): i32 { return 1; }"
                )
            |> Helpers.bind
            |> Helpers.get

        let keep = (bound.Module.Functions |> List.find (_.Name >> (=) "Keep")).FunctionId

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable forged = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun function' ->
                                if forge && function'.FunctionId = keep then
                                    forged <- forged + 1

                                    { function' with
                                        TakeRetentions =
                                            function'.TakeRetentions
                                            |> List.map (fun (position, _) ->
                                                position, { HandsBack = false; RetainedIn = [] }) }
                                else
                                    function') })
                generic

        match forge, result with
        | true, Error problem ->
            Assert.Equal(1, forged)
            Assert.Contains("MIR057 invalid take retention", problem)
        | true, Ok _ -> failwith "MIR admitted a forged retention summary"
        | false, Ok _ -> ()
        | false, Error problem -> failwith problem

    // CO-R98: the summary rides in the function declaration row (projection-22). A row decodes with its
    // summary; a projection-21 row without the field, and noncanonical retaining positions, are refused.
    [<Fact; Trait("Category", "TakeRetention")>]
    member _.``a declaration row carries its take retention summary and a row without it is refused``() =
        let input = ProjectionFixture.input ()

        let declaration =
            input.Declarations
            |> List.find (fun candidate ->
                match candidate.Shape with
                | FunctionDeclaration _ -> true
                | _ -> false)

        let function' =
            match declaration.Shape with
            | FunctionDeclaration value -> value
            | _ -> failwith "unreachable"

        let summary =
            [ 0,
              { HandsBack = true
                RetainedIn = [ 1; 2 ] } ]

        let encoded =
            ProjectionCodec.encodeDeclarations
                [ { declaration with
                      Shape =
                          FunctionDeclaration
                              { function' with
                                  TakeRetentions = summary } } ]
            |> System.Text.Encoding.UTF8.GetString

        let fields = encoded.TrimEnd('\n').Split('\t')

        let shape =
            fields[5]
            |> System.Convert.FromBase64String
            |> System.Text.Encoding.UTF8.GetString

        let withShape (text: string) =
            let copy = Array.copy fields
            copy[5] <- System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes text)
            System.Text.Encoding.UTF8.GetBytes(System.String.Join("\t", copy) + "\n")

        Assert.EndsWith("|0=1:1.2", shape)

        match ProjectionCodec.decodeDeclarations (withShape shape) with
        | Ok [ decoded ] ->
            match decoded.Shape with
            | FunctionDeclaration value -> Assert.Equal<(int * TakeRetention) list>(summary, value.TakeRetentions)
            | other -> failwithf "unexpected declaration %A" other
        | other -> failwithf "a canonical take retention summary was refused: %A" other

        let withoutField = shape.Substring(0, shape.LastIndexOf '|')

        for forged in
            [ withoutField
              shape.Replace("|0=1:1.2", "|0=1:2.1")
              shape.Replace("|0=1:1.2", "|0=2:1")
              // Non-canonical spellings of the same values (R1-2): a leading zero in the row
              // index, in a retaining position, or a padded hands-back flag.
              shape.Replace("|0=1:1.2", "|00=1:1.2")
              shape.Replace("|0=1:1.2", "|0=1:01.2")
              shape.Replace("|0=1:1.2", "|0=1:1.02")
              shape.Replace("|0=1:1.2", "|0=01:1.2") ] do
            match ProjectionCodec.decodeDeclarations (withShape forged) with
            | Error(Malformed _) -> ()
            | other -> failwithf "a malformed take retention row was decoded: %A" other

    // CO-R119: generic templates and their instances are re-derived on the same path as plain functions (a
    // forged local template is MIR057), and a coverage failure on an imported capsule template or an instance
    // of one is reported as an invalid imported fact (BKI253), on a local function as MIR057.
    [<Fact; Trait("Category", "TakeRetention")>]
    member _.``a forged template summary is refused and a capsule's is reported as an invalid imported fact``() =
        let source =
            (corpusSource "run/fallible-take-routes/bb1-u7-change-param-divert.buk")
                .Replace(
                    "func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(x) => x, }; }",
                    "func Head(s: Span[i32]): i32 { return 1; }"
                )
                .Replace(
                    "func Keep(change stash: Plain, take l: List[i32], in storage: Allocator): Holder",
                    "func Keep[T](change stash: Plain, take l: List[i32], tag: T, in storage: Allocator): Holder"
                )
                .Replace("use h = Keep(change p, take l);", "use h = Keep(change p, take l, 1);")

        let bound = source |> Helpers.bind |> Helpers.get

        let keep =
            (bound.Module.FunctionTemplates
             |> List.map _.Function
             |> List.find (_.Name >> (=) "Keep"))
                .FunctionId

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        FunctionTemplates =
                            program.FunctionTemplates
                            |> List.map (fun template ->
                                if template.Function.FunctionId = keep then
                                    { template with
                                        Function =
                                            { template.Function with
                                                TakeRetentions =
                                                    template.Function.TakeRetentions
                                                    |> List.map (fun (position, _) ->
                                                        position, { HandsBack = false; RetainedIn = [] }) } }
                                else
                                    template) })
                generic

        match result with
        | Error problem -> Assert.Contains("MIR057 invalid take retention", problem)
        | Ok _ -> failwith "MIR admitted a forged template retention summary"

        let template = FunctionId.create 7
        let instance = FunctionId.create 8
        let local = FunctionId.create 9
        let published = { HandsBack = false; RetainedIn = [] }

        let derived =
            Some
                { HandsBack = false
                  RetainedIn = [ 0 ] }

        let report functionId =
            MirTakeRetention.report
                (Set.singleton template)
                (fun candidate -> if candidate = instance then Some template else None)
                (fun _ -> Some "picks/Keep")
                (fun _ -> Some 12)
                "Main"
                (functionId, 1, Some published, derived)

        Assert.StartsWith("BKI253 published take retention of capsule template picks/Keep", report template)
        Assert.StartsWith("BKI253 published take retention of capsule template picks/Keep", report instance)
        Assert.StartsWith("MIR057 invalid take retention in Main", report local)
