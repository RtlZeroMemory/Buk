namespace Buk.Tests

open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type BooleanTests() =
    [<Fact; Trait("Category", "Native")>]
    member _.``negated pattern exits expose bindings and evaluate the subject once``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
union Maybe { None, Some(i32) }
func Make(change calls: i32, value: Maybe): Maybe { calls = calls + 1; return value; }
func Pick(change calls: i32, value: Maybe): i32 {
    if Make(change calls, value) is not .Some(item) { return 0; }
    return item;
}
export func Main(): i32 {
    var calls = 0;
    let hit = Pick(change calls, Maybe.Some(42));
    let miss = Pick(change calls, Maybe.None);
    if calls != 2 { return 0; }
    return hit + miss;
}
"""

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``negated pattern preserves the matched resource for cleanup``() =
        let source =
            """module Main;
@must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } }
union Wrap { None, Have(Resource) }
func Make(value: bool): Wrap {
    if value { return Wrap.Have(Resource { Value: 42 }); }
    return Wrap.None;
}
func Pick(value: bool): i32 {
    if Make(value) is not .Have(resource) { return 0; }
    let result = resource.Value;
    resource.Close();
    return result;
}
export func Main(): i32 { return Pick(true) + Pick(false); }
"""

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``nonbinding negated patterns remain ordinary Boolean expressions``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
union Maybe { None, Some(i32) }
export func Main(): i32 {
    let none = Maybe.None;
    let some = Maybe.Some(42);
    let noneIsNotSome = none is not .Some(_);
    let someIsNotSome = some is not .Some(_);
    if noneIsNotSome and not someIsNotSome { return 42; }
    return 0;
}
"""

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``owning field pattern take remains a complete owner transfer``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } struct Holder { State: Maybe; } func Probe(take holder: Holder): i32 { if holder.State is not .Some(take item) { return 0; } return item.Value; } export func Main(): i32 { return Probe(take Holder { State: Maybe.Some(Token { Value: 42 }) }); }"

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``negated pattern borrows a Change parameter``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Token { Value: i32; } union Choice { Wanted(Token), Other(Token) } func Probe(change value: Choice): i32 { if value is not .Wanted(item) { return 0; } return item.Value; } export func Main(): i32 { var value = Choice.Wanted(Token { Value: 42 }); return Probe(change value); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``plain MoveOnly residual patterns reclaim storage without cleanup``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Token { Value: i32; } union Choice { Wanted(Token), Other(Token) } func Probe(): i32 { if Choice.Other(Token { Value: 7 }) is not .Wanted(_) { return 0; } return 42; } export func Main(): i32 { return Probe(); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(0, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``mixed residual patterns clean only exact MustDrop payloads``() =
        let source =
            "module Main; @move_only struct Token { Value: i32; } @move_only @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } union Choice { Wanted(Token), Plain(Token), Owned(Resource) } func Probe(): i32 { if Choice.Owned(Resource { Value: 8 }) is not .Wanted(_) { return 0; } return 42; } export func Main(): i32 { return Probe(); }"

        let ready = Helpers.codegenReadySource source |> Pipeline.value

        let resourceType = ready.Types |> List.find (fun type' -> type'.Name = "Resource")

        let cleanupTarget =
            ready.Functions
            |> List.find (fun function' -> function'.IsCleanup && function'.OwnerTypeId = Some resourceType.TypeId)

        let cleanupCalls =
            ready.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirEvaluate { Kind = MirCall(target, _) } when target = cleanupTarget.FunctionId -> Some target
                | _ -> None)

        Assert.Equal(1, cleanupCalls.Length)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(0, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``transitive MustDrop residual fields reject an incomplete wrapper cleanup plan``() =
        // The residual payload (a Wrapper holding a Resource) has no exact cleanup, so no
        // residual cleanup can discharge the temporary subject: SEM166 at binding (G3b-2),
        // before MIR would fail closed (MIR055).
        let source =
            "module Main; @move_only struct Token { Value: i32; } @move_only @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Wrapper { Owned: Resource; } union Choice { Wanted(Token), Wrapped(Wrapper) } func Probe(): i32 { if Choice.Wrapped(Wrapper { Owned: Resource { Value: 8 } }) is not .Wanted(_) { return 0; } return 42; } export func Main(): i32 { return Probe(); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM166")
        | Ok _ -> failwith "transitive MustDrop residual escaped without an exact wrapper cleanup"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``unresolved nested residual fields reject incomplete cleanup plan``() =
        let source =
            "module Main; @move_only struct Token { Value: i32; } struct Wrapper[T] { Owned: T; } union Choice[T] { Wanted(i32), Wrapped(Wrapper[T]) } func Probe[T](take value: T): i32 { if Choice[T].Wrapped(Wrapper[T] { Owned: take value }) is not .Wanted(_) { return 0; } return 42; } export func Main(): i32 { return Probe[Token](take Token { Value: 7 }); }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let complete = Hir.lower bound

        let admit hir =
            hir
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        admit complete |> Helpers.get |> ignore

        // Binding now completes concrete body types. Remove precisely this nested
        // application's facts to preserve the unresolved-cleanup fault injection.
        let templates =
            complete.TypeTemplates
            |> List.filter (fun template -> template.Definition.Name = "Wrapper" || template.Definition.Name = "Choice")
            |> List.map (fun template -> template.Definition.TypeId)
            |> Set.ofList

        Assert.Equal(2, templates.Count)

        let token =
            complete.Types |> List.find (fun definition -> definition.Name = "Token")

        let applications =
            complete.TypeApplications
            |> List.filter (fun application ->
                application.Concrete
                && templates.Contains application.TemplateTypeId
                && application.Arguments = [ token.TypeId ])

        Assert.Equal(2, applications.Length)
        Assert.Equal<Set<TypeId>>(templates, applications |> List.map _.TemplateTypeId |> Set.ofList)
        let removed = applications |> List.map _.TypeId |> Set.ofList

        let unresolved =
            { complete with
                Types =
                    complete.Types
                    |> List.filter (fun definition -> not (removed.Contains definition.TypeId))
                TypeApplications =
                    complete.TypeApplications
                    |> List.filter (fun application -> not (removed.Contains application.TypeId)) }

        let result = admit unresolved

        match result with
        | Error problem -> Assert.True(problem.StartsWith("MIR055") || problem.StartsWith("MIR016"), problem)
        | Ok _ -> failwith "unresolved nested residual escaped without a conservative cleanup decision"

    [<Fact; Trait("Category", "Native")>]
    member _.``concrete copy specialization controls unresolved nested residuals``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Wrapper[T] { Owned: T; } union Choice[T] { Wanted(i32), Wrapped(Wrapper[T]) } func Probe[T](take value: T): i32 { if Choice[T].Wrapped(Wrapper[T] { Owned: take value }) is not .Wanted(_) { return 0; } return 42; } export func Main(): i32 { return Probe[i32](take 7); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(0, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``borrowed pattern aliases cannot be transferred``() =
        match
            Helpers.bind
                "module Main; @move_only struct Token { Value: i32; } union Inner { None, Some(Token) } union Outer { None, Some(Inner) } func Consume(take value: Token) { return; } func Probe(value: Outer) { if value is .Some(item) { if item is .Some(nested) { let alias = nested; Consume(take alias); } } return; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "borrowed pattern alias was transferable"

    [<Fact; Trait("Category", "Native"); Trait("Category", "StdCore")>]
    member _.``negated pattern binds through the standard Option consumer``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; func Pick(value: Option[i32]): i32 { if value is not .Some(item) { return 0; } return item; } export func Main(): i32 { return Pick(Option[i32].Some(42)); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``negated pattern preserves a retained loan``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } union Maybe { None, Some(TestView) } func Borrow(source: Cell): Maybe [borrows(result.Some, source), retained_until(result.Some, release(source))] { return Maybe.Some(TestView { Value: source.Value }); } func Release(take source: Cell) [invalidated_by(source, release(source))] { } func Probe(take source: Cell): i32 [invalidated_by(source, release(source))] { let result = Borrow(source); if result is not .Some(item) { return 0; } let value = item.Value; Release(take source); return value; } export func Main(): i32 { return Probe(take Cell { Value: 42 }); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Copy pattern takes remain ordinary values``() =
        match
            Helpers.bind
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if value is not .Some(take item) { return 0; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"
        with
        | Ok _ -> ()
        | Error diagnostics -> failwithf "Copy pattern take was rejected: %A" diagnostics

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``fixed-array pattern takes preserve borrowed provenance``() =
        match
            Helpers.bind
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Probe(value: [Maybe; 1]): i32 { if value[0] is not .Some(take item) { return 0; } return item.Value; } export func Main(): i32 { return Probe([Maybe.Some(Token { Value: 42 })]); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "fixed-array View pattern take was admitted"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrowed fixed-array patterns lower without owner retirement``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } union Maybe { None, Some(Resource) } func Probe(value: [Maybe; 1]): i32 { if value[0] is not .Some(item) { return 0; } return item.Value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        match Hir.verify builtins hir with
        | Error problem -> failwithf "borrowed fixed-array pattern failed HIR verification: %s" problem
        | Ok verified ->
            verified
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
            |> Helpers.get
            |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``retained loans reject invalidation before the surviving pattern use``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } union Maybe { None, Some(TestView) } func Borrow(source: Cell): Maybe [borrows(result.Some, source), retained_until(result.Some, release(source))] { return Maybe.Some(TestView { Value: source.Value }); } func Release(take source: Cell) [invalidated_by(source, release(source))] { } func Probe(take source: Cell): i32 [invalidated_by(source, release(source))] { let result = Borrow(source); if result is not .Some(item) { return 0; } Release(take source); return item.Value; } export func Main(): i32 { return Probe(take Cell { Value: 42 }); }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        match Hir.verify builtins hir with
        | Error problem -> Assert.StartsWith("HIR053", problem)
        | Ok verified ->
            match
                verified
                |> Pipeline.lower builtins
                |> Pipeline.tryAdmitSemanticGenericUnchecked id
            with
            | Error problem -> Assert.StartsWith("MIR061", problem)
            | Ok _ -> failwith "retained loan survived invalidation before its pattern use"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("copy")>]
    [<InlineData("borrowed")>]
    [<InlineData("take")>]
    [<InlineData("take-change")>]
    [<InlineData("partial")>]
    [<InlineData("shadow")>]
    [<InlineData("inaccessible")>]
    [<InlineData("overlap")>]
    [<InlineData("temporary")>]
    [<InlineData("invalidation")>]
    member _.``negated patterns preserve ownership and name boundaries``(caseName: string) =
        let source =
            match caseName with
            | "copy" ->
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if value is not .Some(item) { return 0; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"
            | "borrowed" ->
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Probe(value: Maybe): i32 { if value is not .Some(item) { return 0; } return item.Value; } export func Main(): i32 { return Probe(Maybe.Some(Token { Value: 42 })); }"
            | "take" ->
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Make(): Maybe { return Maybe.Some(Token { Value: 42 }); } func Consume(take item: Token): i32 { return item.Value; } func Probe(): i32 { if Make() is not .Some(take item) { return 0; } return Consume(take item); } export func Main(): i32 { return Probe(); }"
            | "take-change" ->
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Probe(change value: Maybe): i32 { if value is not .Some(take item) { return 0; } return item.Value; } export func Main(): i32 { return Probe(change Maybe.Some(Token { Value: 42 })); }"
            | "partial" ->
                "module Main; @move_only struct Token { Value: i32; } struct Pair { Left: Token; Right: i32; } union Maybe { None, Some(Pair) } func Make(): Maybe { return Maybe.Some(Pair { Left: Token { Value: 40 }, Right: 2 }); } func Consume(take item: Token): i32 { return item.Value; } func Probe(): i32 { if Make() is not .Some(Pair { Left: item, Right: marker }) { return 0; } return Consume(take item) + marker; } export func Main(): i32 { return Probe(); }"
            | "shadow" ->
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { let item = 7; if value is not .Some(item) { return 0; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"
            | "inaccessible" ->
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if value is not .Missing(item) { return 0; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"
            | "overlap" ->
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Consume(take item: Token): i32 { return item.Value; } func Probe(take value: Maybe): i32 { if value is not .Some(item) { return 0; } return Consume(take item) + match take value { .None => 0, .Some(_) => 0, }; } export func Main(): i32 { return Probe(Maybe.Some(Token { Value: 42 })); }"
            | "temporary" ->
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Probe(): Token { scratch Maybe.Some(Token { Value: 42 }) as value { if value is not .Some(item) { panic; } return take item; } } export func Main(): i32 { return 42; }"
            | "invalidation" ->
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Mutate(change value: Maybe) { return; } func Probe(change value: Maybe): i32 { if value is not .Some(item) { return 0; } Mutate(change value); return item.Value; } export func Main(): i32 { return Probe(change Maybe.Some(Token { Value: 42 })); }"
            | _ -> failwithf "unknown ownership matrix case '%s'" caseName

        let result = Helpers.bind source

        match caseName, result with
        | ("copy" | "borrowed" | "take" | "partial"), Ok _ ->
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | ("take-change" | "shadow" | "inaccessible" | "overlap" | "temporary" | "invalidation"), Error diagnostics ->
            let expectedId =
                match caseName with
                | "take-change" -> "SEM207"
                | "shadow" -> "SEM047"
                | "inaccessible" -> "SEM053"
                | "overlap" -> "SEM118"
                | "temporary" -> "SEM322"
                | "invalidation" -> "SEM122"
                | _ -> failwithf "unknown rejected ownership case '%s'" caseName

            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expectedId)
        | _, Ok _ -> failwithf "negated ownership boundary '%s' was admitted" caseName
        | _, Error diagnostics -> failwithf "negated ownership case '%s' was rejected: %A" caseName diagnostics

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", true)>]
    [<InlineData("let y = if flag { x = 3; 4 } else { 5 }; _ = y;", false)>]
    [<InlineData("let y = if flag { let z = x; z } else { 5 }; _ = y;", true)>]
    member _.``single-merge fix sees writes inside value blocks``(after: string, expected: bool) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; func Pick(flag: bool): i32 {{ var x = 0; if flag {{ x = 1; }} else {{ x = 2; }} {after} return x; }} export func Main(): i32 {{ return Pick(true) + 41; }}"

        let report =
            Service.semanticReport "check" (System.IO.Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.Empty report.Diagnostics
        Assert.Equal(expected, report.Fixes |> List.exists (fun fix -> fix.Id = "CAN005"))

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``value block results are initialized not overwritten``() =
        // A value block's result local is written exactly once, by its tail: PR66's
        // initialize-versus-overwrite distinction needs MirInitializeLocal there.
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "module Main; func Pick(flag: bool): i32 { let y = if flag { let z = 1; z + 2 } else { let w = 4; w + 1 }; return y; } export func Main(): i32 { return Pick(true) + 39; }"
            |> Helpers.bindKernelFixture context
            |> Helpers.get
            |> Hir.lower

        let pickId =
            hir.Bodies |> List.find (fun body -> body.Name = "Pick") |> _.FunctionId

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        let mutable captured = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                captured <- Some body
                body)
            generic
        |> Helpers.get

        let pick =
            captured.Value.Functions
            |> List.find (fun (function': MirFunction) -> function'.FunctionId = pickId)

        let instructions = pick.Blocks |> List.collect _.Instructions

        let stores =
            instructions
            |> List.choose (function
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)

        let initialized =
            instructions
            |> List.choose (function
                | MirInitializeLocal(local, _) -> Some local
                | _ -> None)

        Assert.Empty stores
        // z, w, both block results, the join result and y.
        Assert.True(initialized.Length >= 6, sprintf "%A" initialized)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical fixes do not rewrite negated is ladders``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Choice { A, B, C } func Pick(choice: Choice): i32 { if choice is not .A { return 1; } else { if choice is not .B { return 2; } else { return 3; } } } export func Main(): i32 { return Pick(Choice.A); }"

        let report =
            Service.semanticReport "check" (System.IO.Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.DoesNotContain(report.Fixes, fun fix -> fix.Id = "CAN009")

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("loop { }")>]
    [<InlineData("while true { }")>]
    [<InlineData("Stop();")>]
    member _.``all exiting negative pattern bodies preserve scope facts``(exitBody: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            $"module Main; union Never {{ }} union Maybe {{ None, Some(i32) }} func Stop(): Never {{ panic; }} func Probe(value: Maybe): i32 {{ if value is not .Some(item) {{ {exitBody} }} return item; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.bindKernelFixture context
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("break;")>]
    [<InlineData("continue;")>]
    member _.``targeted loop exits preserve negative pattern scope``(exitBody: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                $"module Main; union Maybe {{ None, Some(i32) }} func Probe(value: Maybe): i32 {{ while true {{ if value is not .Some(item) {{ {exitBody} }} return item; }} return 0; }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``incorrectly targeted loop exits reject a surviving pattern``() =
        match
            Helpers.bind
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(42); if value is not .Some(item) { break; } return item; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM028")
        | Ok _ -> failwith "an incorrectly targeted loop exit was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("if value is not .Some(item) { } return item;", "SEM015")>]
    [<InlineData("if value is not .Some(item) and true { return item; } return 0;", "SEM048")>]
    [<InlineData("if value is not .Some(item) { return 0; } else { return item; }", "SEM048")>]
    [<InlineData("let valid = value is not .Some(item); return 0;", "SEM048")>]
    [<InlineData("while value is not .Some(item) { return 0; } return item;", "SEM048")>]
    [<InlineData("return match true { true if value is not .Some(item) => item, _ => 0, };", "SEM048")>]
    member _.``negated pattern bindings reject incomplete or restricted scopes``(body: string, expectedId: string) =
        match
            Helpers.bind
                $"module Main; union Maybe {{ None, Some(i32) }} export func Main(): i32 {{ let value = Maybe.Some(42); {body} }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expectedId)
        | Ok _ -> failwith "negated pattern binding escaped an invalid scope"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``negated pattern scope restriction emits SEM048``() =
        match
            Helpers.bind
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(42); if value is not .Some(item) and true { return item; } return 0; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM048")
        | Ok _ -> failwith "compound negated pattern binding escaped its scope restriction"

    [<Fact; Trait("Category", "Native")>]
    member _.``nested surviving pattern bindings remain branch-local``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if true { if value is not .Some(item) { return 0; } return item; } return 7; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested surviving MustDrop pattern owners cannot cross a branch scope``() =
        match
            Helpers.bind
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union Maybe { None, Some(Resource) } func Make(): Maybe { return Maybe.Some(Resource { Value: 42 }); } func Probe(): i32 { if true { if Make() is not .Some(item) { return 0; } item.Value; } return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM170")
        | Ok _ -> failwith "nested surviving MustDrop owner crossed a branch scope"

    [<Fact; Trait("Category", "Native")>]
    member _.``copy surviving pattern bindings permit loop control``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { while true { if value is not .Some(item) { break; } continue; } return 42; } export func Main(): i32 { return Probe(Maybe.None); }"

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested surviving MustDrop pattern owners cannot cross a loop backedge``() =
        match
            Helpers.bind
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union Maybe { None, Some(Resource) } func Make(): Maybe { return Maybe.Some(Resource { Value: 42 }); } func Probe(): i32 { while true { if Make() is not .Some(item) { break; } item.Value; } return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM170")
        | Ok _ -> failwith "nested surviving MustDrop owner crossed a loop backedge"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged scope exit with a live nested pattern owner``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union Maybe { None, Some(Resource) } func Make(): Maybe { return Maybe.Some(Resource { Value: 42 }); } func Probe(): i32 { { if Make() is not .Some(item) { return 0; } item.Close(); } return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirBlock(block, origin) when not changed ->
                                        let filtered =
                                            block
                                            |> List.filter (function
                                                | HirExpressionStatement({ Kind = HirCall _ }, _) when not changed ->
                                                    changed <- true
                                                    false
                                                | _ -> true)

                                        HirBlock(filtered, origin)
                                    | statement -> statement) }) }

        Assert.True changed

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR046", message)
        | Ok _ -> failwith "forged scope exit dropped a live nested pattern owner"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged negated binding dominance``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if value is not .Some(item) { return 0; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirIf(condition, _, no, origin) when not changed ->
                                        changed <- true
                                        HirIf(condition, [], no, origin)
                                    | statement -> statement) }) }

        Assert.True changed

        match Hir.verify builtins forged with
        | Error message -> Assert.StartsWith("HIR003 ", message)
        | Ok _ -> failwith "forged negated binding crossed a non-diverging branch"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("break;")>]
    [<InlineData("continue;")>]
    member _.``HIR rejects forged loop control with a live nested pattern owner``(exitBody: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union Maybe {{ None, Some(Resource) }} func Make(): Maybe {{ return Maybe.Some(Resource {{ Value: 42 }}); }} func Probe(): i32 {{ while true {{ if Make() is not .Some(item) {{ break; }} item.Close(); {exitBody} }} return 42; }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirWhile(condition, loopBody, origin) when not changed ->
                                        let filtered =
                                            loopBody
                                            |> List.filter (function
                                                | HirExpressionStatement({ Kind = HirCall _ }, _) when not changed ->
                                                    changed <- true
                                                    false
                                                | _ -> true)

                                        HirWhile(condition, filtered, origin)
                                    | statement -> statement) }) }

        Assert.True changed

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR046", message)
        | Ok _ -> failwith "forged loop control dropped a live nested pattern owner"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged negated bindings in while and match guards``() =
        let verify source mutate =
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let hir =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower

            Hir.verify builtins hir |> Helpers.get |> ignore
            let forged = mutate hir

            match Hir.verify builtins forged with
            | Error message -> Assert.Contains("HIR019", message)
            | Ok _ -> failwith "forged negated binding crossed a forbidden HIR context"

        verify
            "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { while value is .Some(item) { return item; } return 0; } export func Main(): i32 { return Probe(Maybe.None); }"
            (fun hir ->
                let mutable changed = false

                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirWhile(({ Kind = HirIs(subject, subjectLocal, pattern, resultLocal, false) } as condition),
                                                   body,
                                                   origin) when not changed ->
                                            changed <- true

                                            HirWhile(
                                                { condition with
                                                    Kind = HirIs(subject, subjectLocal, pattern, resultLocal, true) },
                                                body,
                                                origin
                                            )
                                        | statement -> statement) }) })

        verify
            "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { return match true { true if value is .Some(item) => item, _ => 0, }; } export func Main(): i32 { return Probe(Maybe.None); }"
            (fun hir ->
                let mutable changed = false

                let rewrite (value: HirExpression) =
                    match value.Kind with
                    | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                        { value with
                            Kind =
                                HirMatch(
                                    subject,
                                    subjectLocal,
                                    arms
                                    |> List.map (fun arm ->
                                        match arm.Condition with
                                        | Some(({ Kind = HirIs(value, valueLocal, pattern, resultLocal, false) } as condition)) when
                                            not changed
                                            ->
                                            changed <- true

                                            { arm with
                                                Condition =
                                                    Some(
                                                        { condition with
                                                            Kind =
                                                                HirIs(value, valueLocal, pattern, resultLocal, true) }
                                                    ) }
                                        | _ -> arm),
                                    resultLocal
                                ) }
                    | _ -> value

                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, value, origin) -> HirReturn(local, rewrite value, origin)
                                        | statement -> statement) }) })

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects explicit take from a borrowed pattern subject``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Probe(take value: Maybe): i32 { if value is .Some(take item) { return item.Value; } return 0; } export func Main(): i32 { return Probe(Maybe.None); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.Name = "Probe" then
                            { body with
                                Parameters =
                                    body.Parameters |> List.map (fun parameter -> { parameter with Mode = Look }) }
                        else
                            body) }

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR032", message)
        | Ok _ -> failwith "forged borrowed pattern subject crossed HIR verification"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit take rejects a borrowed pattern local``() =
        match
            Helpers.bind
                "module Main; @move_only struct Token { Value: i32; } union Inner { None, Some(Token) } union Outer { None, Some(Inner) } func Probe(value: Outer): i32 { if value is .Some(item) { if item is .Some(take nested) { return nested.Value; } } return 0; } export func Main(): i32 { return Probe(Outer.None); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "explicit take from a borrowed pattern local was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``borrowed pattern bindings cannot be moved after matching``() =
        match
            Helpers.bind
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Consume(take value: Token): i32 { return value.Value; } func Probe(value: Maybe): i32 { if value is .Some(item) { return Consume(take item); } return 0; } export func Main(): i32 { return Probe(Maybe.None); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "borrowed pattern binding was moved after matching"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``change-derived aliases cannot be transferred``() =
        match
            Helpers.bind
                "module Main; @move_only struct Token { Value: i32; } func Consume(take value: Token): i32 { return value.Value; } func Probe(change value: Token): i32 { let alias = value; return Consume(take alias); } export func Main(): i32 { return 0; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "change-derived alias acquired ownership"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``view subjects reject explicit pattern takes``() =
        match
            Helpers.bind
                "module Main; union Maybe { None, Some(i32) } func Probe(value: View[Maybe]): i32 { if value is not .Some(take item) { return 0; } return item; } export func Main(): i32 { return 0; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "explicit pattern take from a View subject was admitted"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR permits explicit takes from a Copy ViewRead subject``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } func Probe(value: View[Maybe]): i32 { if value is not .Some(item) { return 0; } return item; } export func Main(): i32 { return 0; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let mutable changed = false
        let mutable bindingLocal = None

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | (HirIf(condition, yes, no, origin) as statement) ->
                                        match condition.Kind with
                                        | HirIs(subject,
                                                subjectLocal,
                                                HirCasePattern(typeId, caseId, [ HirBinding(local, _, _) ]),
                                                resultLocal,
                                                true) ->
                                            changed <- true
                                            bindingLocal <- Some local

                                            let payload = typeId

                                            let read: HirExpression =
                                                { Kind = HirUnary(HirViewRead, subject)
                                                  Type = payload
                                                  Origin = subject.Origin }

                                            let condition: HirExpression =
                                                { Kind =
                                                    HirIs(
                                                        read,
                                                        subjectLocal,
                                                        HirCasePattern(
                                                            typeId,
                                                            caseId,
                                                            [ HirBinding(
                                                                  local,
                                                                  true,
                                                                  Buk.SourceSyntax.SyntheticOrigin.range
                                                              ) ]
                                                        ),
                                                        resultLocal,
                                                        true
                                                    )
                                                  Type = builtins.Bool
                                                  Origin = origin }

                                            HirIf(condition, yes, no, origin)
                                        | _ -> statement
                                    | HirReturn(returnLocal,
                                                ({ Kind = HirUnary(HirViewRead, { Kind = HirLocal local }) } as value),
                                                origin) when bindingLocal = Some local ->
                                        HirReturn(returnLocal, { value with Kind = HirLocal local }, origin)
                                    | statement -> statement) }) }

        Assert.True changed

        match Hir.verify builtins forged with
        | Ok _ -> ()
        | Error problem -> failwithf "Copy ViewRead pattern take was rejected: %s" problem

    [<Fact; Trait("Category", "Native")>]
    member _.``Never in a failed pattern branch preserves the surviving binding``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if value is not .Some(item) { panic; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``positive borrowed pattern bindings remain non-consuming``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Token { Value: i32; } union Maybe { None, Some(Token) } func Probe(value: Maybe): i32 { if value is .Some(item) { return item.Value; } return 0; } export func Main(): i32 { let value = Maybe.Some(Token { Value: 42 }); return Probe(value); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR rejects a forged negated pattern branch target``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let ready =
            Helpers.codegenReadySource
                "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe): i32 { if value is not .Some(item) { return 0; } return item; } export func Main(): i32 { return Probe(Maybe.Some(42)); }"
            |> Pipeline.value

        let mutable changed = false

        let forged =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirBranch(value, _, failure) when not changed ->
                                                    changed <- true
                                                    MirBranch(value, BlockId.create 999999, failure)
                                                | other -> other) }) }) }

        Assert.True changed

        match Pipeline.tryAdmitUnchecked builtins forged with
        | Error message -> Assert.StartsWith("MIR015 ", message)
        | Ok _ -> failwith "forged negated pattern branch target crossed MIR verification"

    [<Fact; Trait("Category", "Native")>]
    member _.``Boolean operators short circuit and preserve successful bindings``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
union Maybe { None, Some(i32) }
func Probe(change calls: i32, value: bool): bool { calls = calls + 1; return value; }
export func Main(): i32
{
    var calls = 0;
    let skippedAnd = false and Probe(change calls, true);
    let skippedOr = true or Probe(change calls, false);
    if skippedAnd or not skippedOr { return 1; }
    if calls != 0 { return 2; }
    let evaluated = true and Probe(change calls, true) and Probe(change calls, true);
    if not evaluated or calls != 2 { return 3; }
    if true or false and false { } else { return 4; }
    let value = Maybe.Some(42);
    if value is .Some(item) and item == 42 { return item; }
    return 5;
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let value = Outer.Nested(Maybe.Some(42)); if value is .Nested(inner) and (inner is .Some(item) and item > 0) { return item; } return 1;")>]
    [<InlineData("let value = Maybe.Some(42); if value is .Some(item) and (item > 0 or item < -10) { return item; } return 1;")>]
    [<InlineData("var value = Maybe.Some(42); var result = 0; while value is .Some(item) and item > 0 { result = item; value = Maybe.None; } return result;")>]
    [<InlineData("let value = Maybe.Some(42); return match true { true if value is .Some(item) and item > 0 => item, _ => 1, };")>]
    [<InlineData("let value = Maybe.Some(42); let valid = value is .Some(item) and item == 42; if valid { return 42; } return 1;")>]
    [<InlineData("let skipped = false and panic; if skipped { return 1; } let skippedOr = true or panic; if skippedOr { return 42; } return 2;")>]
    [<InlineData("let skipped = false and Fail() catch { .Bad => true, }; let skippedOr = true or Fail() catch { .Bad => false, }; if not skipped and skippedOr { return 42; } return 1;")>]
    [<InlineData("let taken = true and Fail() catch { .Bad => true, }; if taken { return 42; } return 1;")>]
    member _.``Boolean success scopes and skipped exits execute natively``(body: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; union Maybe {{ None, Some(i32) }} union Outer {{ Nested(Maybe) }} enum E {{ Bad }} func Fail(): bool fails E {{ fail E.Bad; }} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("if value is .Some(item) or item == 42 { return 42; }")>]
    [<InlineData("if not (value is .Some(item)) { return item; }")>]
    [<InlineData("if value is .Some(item) and item > 0 { } else { return item; }")>]
    [<InlineData("if value is .Some(item) and item > 0 { } return item;")>]
    [<InlineData("if (value is .Some(item) or true) and item == 42 { return item; }")>]
    [<InlineData("let valid = value is .Some(item) and item > 0; return item;")>]
    member _.``Boolean binding proofs do not escape their success scope``(body: string) =
        match
            Helpers.bind
                $"module Main; union Maybe {{ None, Some(i32) }} export func Main(): i32 {{ let value = Maybe.Some(42); {body} return 0; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM015")
        | Ok _ -> failwith "unproven pattern binding escaped its success scope"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``not owns unary Boolean syntax and inequality remains admitted``() =
        let rejected =
            Helpers.parse "module Main; export func Main(): i32 { if !true { return 0; } return 42; }"

        Assert.Contains(rejected.Diagnostics, fun diagnostic -> diagnostic.Id = "LEX001")

        let accepted =
            Helpers.parse "module Main; export func Main(): i32 { if not false and 1 != 2 { return 42; } return 0; }"

        Assert.Empty accepted.Diagnostics

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects a Boolean operator that loses pattern dominance``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(42); if value is .Some(item) and item == 42 { return item; } return 0; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirIf(({ Kind = HirBinary(left, HirAnd, right) } as condition), yes, no, origin) ->
                                        changed <- true

                                        HirIf(
                                            { condition with
                                                Kind = HirBinary(left, HirOr, right) },
                                            yes,
                                            no,
                                            origin
                                        )
                                    | statement -> statement) }) }

        match Hir.verify builtins forged with
        | Error _ -> ()
        | Ok _ -> failwith "disjunction authenticated conjunction-only pattern bindings"

        Assert.True(changed)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("false and Consume(take guard)")>]
    [<InlineData("true or Consume(take guard)")>]
    member _.``Boolean joins reject unmatched continuing resource consumption``(expression: string) =
        match
            Helpers.bind
                $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} func Consume(take value: Resource): bool {{ value.Close(); return true; }} export func Main(): i32 {{ use guard = Resource {{ Value: 1 }}; let ignored = {expression}; return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "conditionally consumed resource crossed a continuing join"

    [<Fact; Trait("Category", "Native")>]
    member _.``Boolean operators observe Copy views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; func Run(in storage: Allocator): i32 fails AllocError { var value = try Box[bool].Create(false); let observed = value.Get(); if not observed and (observed or true) { return 42; } return 1; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Async")>]
    member _.``Boolean conditional await reaches verified async plans``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self): bool suspends always [pure, noalloc, no_panic, no_trap]; } func And(waiter: erased Waiter, flag: bool): bool { return flag and await waiter.Wait(); } func Or(waiter: erased Waiter, flag: bool): bool { return flag or await waiter.Wait(); } export func Main(): i32 { return 42; }"
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("and")>]
    [<InlineData("or")>]
    member _.``Boolean joins preserve incoming failure disposition``(operation: string) =
        match
            Helpers.bind
                $"module Main; @move_only struct Token {{ Value: i32; }} enum E {{ Bad }} func Consume(take token: Token): bool {{ return true; }} func Run(take token: Token, flag: bool): bool fails E {{ let ignored = flag {operation} Consume(take token); fail E.Bad; }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "conditional Take hid an incoming failure obligation"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData(false, false)>]
    [<InlineData(true, false)>]
    [<InlineData(false, true)>]
    [<InlineData(true, true)>]
    member _.``HIR rejects conditional loss of incoming ownership``(disjunction: bool, fallible: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let declaration =
            if fallible then
                "@move_only struct Resource { Value: i32; } enum E { Bad }"
            else
                "@must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } }"

        let cleanup = if fallible then "" else "value.Close();"
        let failure = if fallible then "fails E" else ""

        let hir =
            Helpers.parse
                $"module Main; {declaration} func Consume(take value: Resource): bool {{ {cleanup} return true; }} func Pick(take value: Resource): bool {failure} {{ return Consume(take value); }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, ({ Kind = HirCall _; Type = resultType } as value), origin) when
                                        resultType = builtins.Bool
                                        ->
                                        changed <- true

                                        let left =
                                            { value with
                                                Kind = HirBooleanConstant disjunction }

                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirBinary(left, (if disjunction then HirOr else HirAnd), value) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR046", message)
        | Ok _ -> failwith "short-circuit join hid a required owner"
