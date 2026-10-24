// What this file is:
// Semantic admission and language-behavior tests. `MustDropUseTests` is one xUnit collection in that domain.
// What it does:
// Binds source, verifies HIR/MIR neighbors and runs selected native proofs.
// Why and how:
// Unit-layer cases stay off the native pipeline so they can run beside host execution. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type MustDropUseTests() =
    // Callees that keep a taken argument: in their result (a callable, or an aggregate holding one)
    // or in a `change` argument (BP-R57 N1, BP-R58).
    static let retainingCallees =
        "func Hold(take f: func take()): func take() { return f; } "
        + "struct FH { F: func take(); } func HoldS(take f: func take()): FH { return FH { F: f }; } "
        + "func Stash(change box: Holder, take l: List[i32]) { box.L = take l; } "
        + "func Push(change into: List[List[i32]], take l: List[i32]) { into.AddReserved(take l); } "
        + "func Touch(change h: Holder, take l: List[i32]) { Eat(take l); } "


    let source consume =
        $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Make(): Resource {{ return Resource {{ Value: 42 }}; }} export func Main(): i32 {{ use resource = Make(); {consume} return 42; }}"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``attributes receivers use and omitted Unit result parse canonically``() =
        let tree = Helpers.parse (source "")
        Assert.Empty tree.Diagnostics
        let resource = tree.Types |> List.exactlyOne
        Assert.Equal("must_drop", resource.Attributes.Head.Text)
        Assert.Equal(Some Take, resource.Methods.Head.Receiver)
        Assert.True(resource.Methods.Head.ReturnType.IsNone)

        match
            tree.Functions
            |> List.find (fun function' -> function'.Name.Value.Text = "Main")
            |> _.Body.Head
        with
        | UseStatement(Some name, None, _, _) -> Assert.Equal("resource", name.Text)
        | statement -> failwithf "unexpected use syntax: %A" statement

        Assert.Contains(
            (Helpers.parse "module Main; struct R { func Bad(self value: i32) { return; } }").Diagnostics,
            fun diagnostic -> diagnostic.Id = "SYN173"
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("")>]
    [<InlineData("resource.Close();")>]
    member _.``Unit cleanup and consuming disarm lower natively``(consume: string) =
        let root = Helpers.tempSourcePackage (source consume)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic cleanup specializes for two owners natively``() =
        let source =
            "module Main; func Ignore[T](value: T) { return; } @must_drop struct Resource[T] { Value: T; @cleanup func Close(take self) { Ignore[T](self.Value); return; } } export func Main(): i32 { { use first = Resource[i32] { Value: 1 }; } { use second = Resource[bool] { Value: true }; } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR and MIR authenticate exact generic cleanup specialization``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @must_drop struct Resource[T] { Value: T; @cleanup func Close(take self) { return; } } export func Main(): i32 { { use first = Resource[i32] { Value: 1 }; } { use second = Resource[bool] { Value: true }; } return 42; }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let uses =
            hir.Bodies
            |> List.collect _.Statements
            |> List.collect (function
                | HirBlock(body, _) -> body
                | statement -> [ statement ])
            |> List.choose (function
                | HirUse(_, _, StaticCleanupTarget target, value, _) -> Some(target, value.Type)
                | _ -> None)

        let firstTarget, firstType = uses[0]
        let secondTarget, _ = uses[1]
        Assert.NotEqual(firstTarget, secondTarget)

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirBlock([ HirUse(cleanup, local, StaticCleanupTarget target, value, origin) ],
                                               blockOrigin) when target = firstTarget && value.Type = firstType ->
                                        HirBlock(
                                            [ HirUse(cleanup, local, StaticCleanupTarget secondTarget, value, origin) ],
                                            blockOrigin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirRegisterCleanup(cleanup, MirStaticCleanup(local, typeId, target)) when
                                                    target = firstTarget
                                                    ->
                                                    MirRegisterCleanup(
                                                        cleanup,
                                                        MirStaticCleanup(local, typeId, secondTarget)
                                                    )
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic defer thunk follows its enclosing application``() =
        let source =
            "module Main; func Identity[T](input: T): T requires T: Copy { return input; } func Deferred[T](input: T): T requires T: Copy { var marker = 0; defer { marker = Identity[i32](marker); } return input; } export func Main(): i32 { let number = Deferred[i32](42); let flag = Deferred[bool](true); if flag { return number; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer preserves its internal use cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Make(): Resource { return Resource { Value: 1 }; } export func Main(): i32 { defer { use inner = Make(); inner.Close(); } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop return transfer survives other active cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Make(): Resource { use value = Resource { Value: 42 }; var marker = 0; defer { marker = 1; } return take value; } export func Main(): i32 { use value = Make(); let result = value.Value; return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop return and aggregate carriers rearm cleanup natively``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } @must_drop struct Pair { Item: Resource; @cleanup func Close(take self) { return; } } @must_drop union Choice { Item(Resource), @cleanup func Close(take self) { return; } } func Make(): Resource { use value = Resource { Value: 1 }; return take value; } func MakePair(): Pair { use value = Make(); return Pair { Item: take value }; } func MakeChoice(): Choice { use value = Make(); return Choice.Item(take value); } export func Main(): i32 { { use pair = MakePair(); } { use choice = MakeChoice(); } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``deferred Take consumes its still-readable use owner at cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { use resource = Resource { Value: 42 }; defer { resource.Close(); } let result = resource.Value; return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``mutable owner can be reinitialized after deferred Take``() =
        let source =
            "module Main; @move_only struct Token { Value: i32; } func Consume(take value: Token) { return; } export func Main(): i32 { var token = Token { Value: 1 }; { defer { Consume(take token); } } token = Token { Value: 42 }; let result = token.Value; Consume(take token); return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``fallible Take discharged and committed dispositions execute natively``() =
        let source =
            "module Main; union E { Bad } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Commit(take value: Resource) { value.Close(); return; } func DischargeOnFailure(take value: Resource): i32 fails E { value.Close(); fail E.Bad; } func CommitThenFail(take value: Resource): i32 fails E { Commit(take value); fail E.Bad; } export func Main(): i32 { use first = Resource { Value: 1 }; let a = DischargeOnFailure(take first) catch { .Bad => 20, }; use second = Resource { Value: 2 }; let b = CommitThenFail(take second) catch { .Bad => 22, }; return a + b; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``condition Take does not revive a MustDrop owner``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @must_drop struct Resource { @cleanup func Close(take self) { return; } } func Consume(take value: Resource): bool { value.Close(); return true; } func Good(take value: Resource): i32 { if Consume(take value) { return 42; } return 0; } export func Main(): i32 { return 42; }"

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        bound |> Hir.lower |> Hir.verify builtins |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Rejected failure payload returns fallible Take owner``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union E { Bad } struct Rejected[T,F] { Value: T; Error: F; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Reject(take value: Resource): i32 fails Rejected[Resource,E] { fail Rejected[Resource,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { return 42; }"

        let bound =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let reject =
            bound.Module.Functions |> List.find (fun function' -> function'.Name = "Reject")

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 0, [ Returned ] ], reject.TakeFailureDispositions)

        let hir = bound |> Hir.lower
        let verified = Hir.verify builtins hir |> Helpers.get
        verified |> Pipeline.lower builtins |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``fallible Take treats only elementwise Copy SmallList as Copy``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let copy =
            "module Main; union E { Bad } func Reject(take values: SmallList[i32, 4]): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let reject = copy.Module.Functions |> List.find (_.Name >> (=) "Reject")
        Assert.Empty reject.TakeFailureDispositions

        copy
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady
        |> Helpers.get
        |> ignore

        [ "module Main; union E { Bad } @move_only struct Token { Value: i32; } func Reject(take values: SmallList[Token, 4]): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }"
          "module Main; union E { Bad } @move_only opaque Token: i32 { } func Reject(take value: Token): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }"
          "module Main; union E { Bad } opaque Owner: OwnedArray[i32] { } func Reject(take value: Owner): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }" ]
        |> List.iter (fun nonCopy ->
            match Helpers.bind nonCopy with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM174")
            | Ok _ -> failwith "a non-Copy aggregate was admitted as Copy")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take value: R): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } func Bad[T](take value: T): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } func Drop[T](take value: T) { return; } func Bad[T](take value: T): i32 fails E { if true { fail E.Bad; } Drop[T](take value); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take value: R): i32 fails E { if true { fail E.Bad; } value.Close(); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Bad(take value: R): i32 fails E { let n = try Maybe(); value.Close(); return n; } export func Main(): i32 { return 42; }")>]
    member _.``fallible Take missing generic and late dispositions diagnose``(source: string) =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM174")
        | Ok _ -> failwith "fallible Take disposition was assumed"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Bad(take value: R): i32 fails E { if true { value.Close(); } let n = try Maybe(); return n; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(take value: R, code: i32) { value.Close(); return; } func Bad(take value: R): i32 fails E { Consume(take value, try Maybe()); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(code: i32, take value: R): i32 { value.Close(); return code; } func Bad(take value: R): i32 { return Consume(Maybe(), take value) catch { .Bad => 42, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(code: i32, take value: R): i32 { value.Close(); return code; } func Bad(take value: R): i32 { let outcome = attempt Consume(Maybe(), take value); return 42; } export func Main(): i32 { return 42; }")>]
    member _.``conditional and argument-order failure cannot strand Take``(source: string) =
        match Helpers.bind source with
        | Error _ -> ()
        | Ok _ -> failwith $"fallible edge stranded a taken owner: {source}"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``catch cannot discard a Rejected MustDrop carrier``() =
        let source =
            "module Main; union E { Bad } struct Rejected[T,F] { Value: T; Error: F; } @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Reject(take value: R): i32 fails Rejected[R,E] { fail Rejected[R,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { use value = R { Value: 1 }; return Reject(take value) catch { _ => 42, }; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
        | Ok _ -> failwith "catch discarded a Rejected MustDrop carrier"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``attempt cannot hide a Rejected MustDrop carrier in Result``() =
        let source =
            "module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } struct Rejected[T,F] { Value: T; Error: F; } @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Reject(take value: R): i32 fails Rejected[R,E] { fail Rejected[R,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { use value = R { Value: 1 }; let outcome = attempt Reject(take value); return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
        | Ok _ -> failwith "attempt hid a Rejected MustDrop carrier"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Returned disposition supports MoveOnly failure payload``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @move_only struct R { Value: i32; } union E { Bad(R) } func Reject(take value: R): i32 fails E { fail E.Bad(take value); } export func Main(): i32 { return 42; }"

        let bound =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let reject =
            bound.Module.Functions |> List.find (fun function' -> function'.Name = "Reject")

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 0, [ Returned ] ], reject.TakeFailureDispositions)

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let instantiated =
            generic
            |> MirText.instantiate
            |> Result.mapError ((+) "instantiate: ")
            |> Helpers.get

        let specialized =
            instantiated
            |> MirText.specialize
            |> Result.mapError ((+) "specialize: ")
            |> Helpers.get

        let primitive =
            specialized
            |> MirText.primitive
            |> Result.mapError ((+) "primitive: ")
            |> Helpers.get

        primitive
        |> MirText.codegenReady
        |> Result.mapError ((+) "codegen: ")
        |> Helpers.get
        |> ignore

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR and MIR authenticate fallible Take disposition summaries``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Finish(take value: R): i32 fails E { value.Close(); fail E.Bad; } export func Main(): i32 { return 42; }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FailureType.IsSome then
                            { body with
                                TakeFailureDispositions = [ 0, [ Returned ] ] }
                        else
                            body) }

        Assert.Equal(Error "HIR049 invalid fallible Take disposition", Hir.verify builtins forgedHir)

        let semantic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FailureType.IsSome then
                            { function' with
                                TakeFailureDispositions = [ 0, [ Returned ] ] }
                        else
                            function') }

        Assert.Equal(
            Error "MIR063 boundary event effect authority mismatch",
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMir semantic
        )

        let erased = Helpers.codegenReadySource source |> Pipeline.value

        let missingErasedDisposition =
            { erased with
                Functions =
                    erased.Functions
                    |> List.map (fun function' ->
                        if function'.FailureType.IsSome then
                            { function' with
                                TakeFailureDispositions = [] }
                        else
                            function') }

        Assert.Equal(
            Error "MIR057 invalid fallible Take disposition",
            Pipeline.tryAdmitUnchecked builtins missingErasedDisposition
        )

        let forgedErasedDisposition =
            { erased with
                Functions =
                    erased.Functions
                    |> List.map (fun function' ->
                        if function'.FailureType.IsSome then
                            { function' with
                                TakeFailureDispositions = [ 0, [ Returned ] ] }
                        else
                            function') }

        Assert.Equal(
            Error "MIR057 invalid fallible Take disposition",
            Pipeline.tryAdmitUnchecked builtins forgedErasedDisposition
        )

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "SemanticCore");
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``consuming storage into use publishes its exact cleanup disposition``(fromList: bool) =
        let owner, initializer =
            if fromList then
                "List[R]", "OwnedArray[R].FromList(take incoming)"
            else
                "Box[R]", "incoming.IntoInner()"

        let source =
            $"module Main; union E {{ Bad }} @must_drop struct R {{ @cleanup func Close(take self) {{ return; }} }} func Go(take incoming: {owner}): i32 fails E {{ use payload = {initializer}; fail E.Bad; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let go = bound.Module.Functions |> List.find (_.Name >> (=) "Go")

        let cleanup =
            match
                go.Body.Statements
                |> List.tryPick (function
                    | BoundUse(_, _, StaticCleanupTarget target, _, _) -> Some target
                    | _ -> None)
            with
            | Some target -> target
            | None -> failwith "the payload must have a statically authenticated cleanup"

        let expected = [ 0, [ Discharged cleanup ] ]
        Assert.Equal<(int * TakeFailureDisposition list) list>(expected, go.TakeFailureDispositions)
        let hir = bound |> Hir.lower
        let body = hir.Bodies |> List.find (_.FunctionId >> (=) go.FunctionId)
        Assert.Equal<(int * TakeFailureDisposition list) list>(expected, body.TakeFailureDispositions)
        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        let mutable captured = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            captured <- Some body
            body)
        |> Helpers.get
        |> ignore

        let function' =
            captured.Value.Functions |> List.find (_.FunctionId >> (=) go.FunctionId)

        Assert.Equal<(int * TakeFailureDisposition list) list>(expected, function'.TakeFailureDispositions)

    // Hostile self-certification: the advertised Discharged disposition stays intact
    // while the payload's actual cleanup registration is deleted or retargeted. HIR and
    // MIR re-derive the disposition from the registration, so both reject the body.
    [<Theory;
      InlineData(false, "delete");
      InlineData(false, "retarget");
      InlineData(true, "delete");
      InlineData(true, "retarget");
      Trait("Category", "SemanticCore");
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``an advertised Discharged disposition without its exact cleanup registration is rejected``
        (fromList: bool, mutation: string)
        =
        let owner, initializer =
            if fromList then
                "List[R]", "OwnedArray[R].FromList(take incoming)"
            else
                "Box[R]", "incoming.IntoInner()"

        let source =
            $"module Main; union E {{ Bad }} @must_drop struct R {{ @cleanup func Close(take self) {{ return; }} }} func Other(take value: R) {{ value.Close(); }} func Go(take incoming: {owner}): i32 fails E {{ use payload = {initializer}; fail E.Bad; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let go = bound.Module.Functions |> List.find (_.Name >> (=) "Go")
        let other = bound.Module.Functions |> List.find (_.Name >> (=) "Other")

        Assert.True(
            go.TakeFailureDispositions
            |> List.exists (
                snd
                >> List.exists (function
                    | Discharged _ -> true
                    | _ -> false)
            )
        )

        let hir = bound |> Hir.lower
        let mutable changed = 0

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> go.FunctionId then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirUse(cleanup, local, StaticCleanupTarget _, value, origin) when
                                            mutation = "retarget"
                                            ->
                                            changed <- changed + 1
                                            HirUse(cleanup, local, StaticCleanupTarget other.FunctionId, value, origin)
                                        | HirUse(_, local, StaticCleanupTarget _, value, origin) ->
                                            changed <- changed + 1
                                            HirLocalDeclaration(local, false, value, origin)
                                        | statement -> statement) }) }

        Assert.Equal(1, changed)

        // The rejection is the re-derived disposition (HIR049), not the MustDrop leak check.
        match Hir.verify builtins forgedHir with
        | Error problem -> Assert.StartsWith("HIR049 invalid fallible Take disposition", problem)
        | Ok _ -> failwith "HIR admitted a forged Discharged payload"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        changed <- 0

        let forgeMir (program: UncheckedMir) =
            { program with
                Functions =
                    program.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> go.FunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.collect (function
                                                    | MirRegisterCleanup(cleanup, MirStaticCleanup(local, typeId, _)) when
                                                        mutation = "retarget"
                                                        ->
                                                        changed <- changed + 1

                                                        [ MirRegisterCleanup(
                                                              cleanup,
                                                              MirStaticCleanup(local, typeId, other.FunctionId)
                                                          ) ]
                                                    | MirRegisterCleanup(_, MirStaticCleanup _) ->
                                                        changed <- changed + 1
                                                        []
                                                    | instruction -> [ instruction ]) }) }) }

        let admitted = Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic
        Assert.True(changed >= 1)

        match admitted with
        | Error rejection -> Assert.Contains("MIR057 invalid fallible Take disposition", sprintf "%A" rejection)
        | Ok _ -> failwith "MIR admitted a forged Discharged payload"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR checks each fallible Take failure branch``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; union E { Bad } @move_only struct R { Value: i32; } func Consume(take value: R) { return; } func Finish(take value: R, first: bool): i32 fails E { if first { Consume(take value); fail E.Bad; } Consume(take value); fail E.Bad; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let consume =
            bound.Module.Functions
            |> List.find (fun function' -> function'.Name = "Consume")
            |> _.FunctionId

        let finish =
            bound.Module.Functions
            |> List.find (fun function' -> function'.Name = "Finish")
            |> _.FunctionId

        let semantic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let removeOneDisposition (body: UncheckedMir) =
            let mutable removed = false

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> finish then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        let instructions =
                                            block.Instructions
                                            |> List.choose (fun instruction ->
                                                match instruction with
                                                | MirEvaluate { Kind = MirCall(target, _) } when
                                                    not removed && target = consume
                                                    ->
                                                    removed <- true
                                                    None
                                                | _ -> Some instruction)

                                        if removed then
                                            { block with
                                                Instructions = instructions }
                                        else
                                            match block.Terminator with
                                            | Some(MirInvokeNoPanic(target, _, success)) when target = consume ->
                                                removed <- true

                                                { block with
                                                    Instructions = instructions
                                                    Terminator = Some(MirGoto success) }
                                            | Some(MirInvokePanic(target, _, success, _)) when target = consume ->
                                                removed <- true

                                                { block with
                                                    Instructions = instructions
                                                    Terminator = Some(MirGoto success) }
                                            | _ ->
                                                { block with
                                                    Instructions = instructions }) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked removeOneDisposition semantic with
        | Error problem -> Assert.Equal("MIR057 fallible Take owner escapes failure", problem)
        | Ok _ -> failwith "one valid branch masked a missing fallible Take disposition"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``consuming condition disarms and panic-capable call preserves cleanup``() =
        let condition =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } func Consume(take self): bool { self.Close(); return true; } } export func Main(): i32 { use resource = Resource { Value: 1 }; if resource.Consume() { return 42; } return 0; }"

        let conditionRoot = Helpers.tempSourcePackage condition

        let conditionArtifact =
            Service.build (Path.Combine(conditionRoot, "buk.toml")) (Path.Combine(conditionRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run conditionArtifact.ExecutablePath)

        let acrossPanic =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Maybe(): i32 { if false { panic; } return 1; } export func Main(): i32 { use resource = Resource { Value: 1 }; return Maybe() + 41; }"

        let panicRoot = Helpers.tempSourcePackage acrossPanic

        let panicArtifact =
            Service.build (Path.Combine(panicRoot, "buk.toml")) (Path.Combine(panicRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run panicArtifact.ExecutablePath)

        let scalarFed =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { let n = 1; use resource = Resource { Value: n }; return n + 41; }"

        let scalarRoot = Helpers.tempSourcePackage scalarFed

        let scalarArtifact =
            Service.build (Path.Combine(scalarRoot, "buk.toml")) (Path.Combine(scalarRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run scalarArtifact.ExecutablePath)

        let terminalArm =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { use resource = Resource { Value: 1 }; if true { resource.Close(); return 42; } return 0; }"

        let terminalRoot = Helpers.tempSourcePackage terminalArm

        let terminalArtifact =
            Service.build (Path.Combine(terminalRoot, "buk.toml")) (Path.Combine(terminalRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run terminalArtifact.ExecutablePath)

        let branchLocal =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { if true { use resource = Resource { Value: 1 }; } return 42; }"

        let branchRoot = Helpers.tempSourcePackage branchLocal

        let branchArtifact =
            Service.build (Path.Combine(branchRoot, "buk.toml")) (Path.Combine(branchRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run branchArtifact.ExecutablePath)

        let capturedFail =
            "module Main; union E { Bad } @must_drop struct Resource { @cleanup func Close(take self) { return; } } func Recover(take resource: Resource): i32 { let value = (fail E.Bad) catch { .Bad => 42, }; resource.Close(); return value; } export func Main(): i32 { return 42; }"

        Helpers.codegenReadySource capturedFail |> Pipeline.value |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; @unknown struct R { } export func Main(): i32 { return 42; }", "SEM156")>]
    [<InlineData("module Main; @must_drop @must_drop struct R { } export func Main(): i32 { return 42; }", "SEM157")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM163")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self): i32 { return 0; } } export func Main(): i32 { return 42; }",
                 "SEM163")>]
    [<InlineData("module Main; struct R { @cleanup func Close(take self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM162")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func A(take self) { return; } @cleanup func B(take self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM160")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { panic; } } export func Main(): i32 { return 42; }",
                 "SEM168")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { trap; } } export func Main(): i32 { return 42; }",
                 "SEM168")>]
    [<InlineData("module Main; @must_drop struct R[T] { Value: i32; @cleanup func Close[U](take self) { return; } } export func Main(): i32 { use value = R[i32] { Value: 1 }; return 42; }",
                 "SEM159")>]
    [<InlineData("module Main; func Bad(take self) { return; } export func Main(): i32 { return 42; }", "SEM154")>]
    [<InlineData("module Main; struct R { Value: i32; } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM164")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; func Release(take self) { return; } } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; func Abandon(take self) { return; } } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; unsafe func Detach(take self): i32 { return self.Value; } @cleanup func Close(take self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { use a = R { Value: 1 }; use b = a; return 42; }",
                 "SEM171")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Escape(): R { use a = R { Value: 1 }; return a; } export func Main(): i32 { return 42; }",
                 "SEM120")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Leak(take value: R) { panic; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Leak(take value: R, stop: bool) { return match stop { true => panic, false => value.Close(), }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { return 1; } func Consume(take value: R): i32 { value.Close(); return 1; } func Leak(take value: R): i32 { return Maybe() catch { .Bad => Consume(take value), }; } export func Main(): i32 { return 42; }",
                 "SEM169")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } @must_drop struct Pair { Item: R; Code: i32; @cleanup func Close(take self) { return; } } func Maybe(): i32 { return 1; } func Bad(): Pair { use value = R { Value: 1 }; return Pair { Item: take value, Code: Maybe() }; } export func Main(): i32 { return 42; }",
                 "SEM173")>]
    [<InlineData("module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } @must_drop struct Pair { Item: R; Code: i32; @cleanup func Close(take self) { return; } } func Make(): R { return R { Value: 1 }; } func Maybe(): i32 { return 1; } func Bad(): Pair { return Pair { Item: Make(), Code: Maybe() }; } export func Main(): i32 { return 42; }",
                 "SEM173")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } @must_drop opaque Pair { First: R; Second: R; @cleanup func Close(take self) { return match self { Pair { First: first, Second: second } => CloseBoth(take first, take second), }; } } func CloseBoth(take first: R, take second: R) { first.Close(); second.Close(); return; } func Maybe(): R fails E { fail E.Bad; } func Bad(): Pair fails E { return Pair { First: R { Value: 1 }, Second: try Maybe() }; } export func Main(): i32 { return 42; }",
                 "SEM173")>]
    member _.``MustDrop and cleanup contracts fail closed``(program: string, expected: string) =
        match Helpers.bind program with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwithf "expected %s" expected

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => 0, .None => 0, };")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => panic, .None => 0, };")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => fail 7, .None => 0, };")>]
    [<InlineData("return (match Wrap.Have(R { Value: 42 }) { .Have(value) => fail 7, .None => 0, }) catch { _ => 42, };")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) { return 0; } return 0;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) { } return 0;")>]
    [<InlineData("while Wrap.Have(R { Value: 42 }) is .Have(value) { if true { break; } value.Close(); } return 0;")>]
    [<InlineData("while Wrap.Have(R { Value: 42 }) is .Have(value) { if true { continue; } value.Close(); } return 0;")>]
    [<InlineData("while Wrap.Have(R { Value: 42 }) is .Have(value) { } return 0;")>]
    [<InlineData("return (match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(Maybe(), take value), .None => 0, }) catch { _ => 42, };")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(42 / Divisor(), take value), .None => 0, };")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(Panicking(), take value), .None => 0, };")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) and Stop() { value.Close(); } return 0;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) and false { value.Close(); } return 0;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) or false { } return 0;")>]
    [<InlineData("if not (Wrap.Have(R { Value: 42 }) is .Have(value)) { } return 0;")>]
    [<InlineData("return match true { true if Wrap.Have(R { Value: 42 }) is .Have(extra) => 0, _ => 0, };")>]
    [<InlineData("return match (R { Value: 42 }, 1) { (value, code) => code, };")>]
    [<InlineData("return Reject() catch { value => 0, };")>]
    member _.``branch-local MustDrop payload requires disposition``(body: string) =
        let source =
            $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} func Reject(): i32 fails R {{ fail R {{ Value: 42 }}; }} func Maybe(): i32 fails i32 {{ fail 7; }} func Divisor(): i32 {{ return 0; }} func Panicking(): i32 {{ panic; }} func Stop(): bool {{ panic; }} func Consume(code: i32, take value: R): i32 {{ value.Close(); return code; }} func Run(): i32 fails i32 {{ {body} }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM170")
        | Ok _ -> failwith "branch-local resource obligation disappeared"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(take value), .None => 0, };")>]
    [<InlineData("return match Wrap.Have(R { Value: 42 }) { .Have(value) => trap, .None => 0, };")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) { use owned = take value; return 42; } return 0;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) { defer { value.Close(); } return 42; } return 0;")>]
    [<InlineData("while Wrap.Have(R { Value: 42 }) is .Have(value) { use owned = take value; break; } return 42;")>]
    [<InlineData("use owned = match Wrap.Have(R { Value: 42 }) { .Have(value) => value, .None => R { Value: 0 }, }; return owned.Value;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) { let code = Safe(); value.Close(); return code; } return 0;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) and trap { } return 0;")>]
    [<InlineData("while Wrap.Have(R { Value: 42 }) is .Have(value) and trap { } return 0;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) and true { value.Close(); } return 42;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) and not false { value.Close(); } return 42;")>]
    [<InlineData("if Wrap.Have(R { Value: 42 }) is .Have(value) and (true or false) { value.Close(); } return 42;")>]
    [<InlineData("return match true { true if Wrap.Have(R { Value: 42 }) is .Have(extra) => Consume(take extra), _ => 0, };")>]
    [<InlineData("return match (R { Value: 42 }, 1) { (value, code) => Consume(take value), };")>]
    [<InlineData("return Reject() catch { value => Consume(take value), };")>]
    [<InlineData("return (Reject() catch { value => fail value, }) catch { value => Consume(take value), };")>]
    [<InlineData("return (match Wrap.Have(R { Value: 42 }) { .Have(value) => fail value, .None => 0, }) catch { value => Consume(take value), };")>]
    member _.``branch-local MustDrop payload preserves explicit disposition``(body: string) =
        let source =
            $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} func Reject(): i32 fails R {{ fail R {{ Value: 42 }}; }} func Safe(): i32 {{ return 42; }} func Consume(take value: R): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ {body} }}"

        let context = Helpers.semanticContext ()

        Helpers.parse source
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("union Wrap { Have(i32), None } func Read(input: Wrap): i32 { return match input { .Have(value) => 42, .None => 42, }; }")>]
    [<InlineData("union Wrap { Have(View[R]), None } func Read(input: Wrap): i32 { return match input { .Have(value) => value.Value, .None => 42, }; }")>]
    member _.``Copy and borrowed pattern payloads need no owning disposition``(declarations: string) =
        Helpers.bind (
            $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} {declarations} export func Main(): i32 {{ return 42; }}"
        )
        |> Helpers.get
        |> ignore

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore")>]
    member _.``growing List Add protects an active pattern owner on Panic``(helper: bool) =
        let append =
            if helper then
                "Append(change values)"
            else
                "values.Add(1) catch { failure => Ignore(failure), }"

        let source =
            $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} struct Rejected[T,E] {{ Value: T; Error: E; }} func Ignore(failure: Rejected[i32,AllocError]) {{ return; }} func Append(change values: List[i32]) {{ values.Add(1) catch {{ failure => Ignore(failure), }}; }} func Run(in storage: Allocator): i32 fails AllocError {{ var values = try List[i32].Create(0); if Wrap.Have(R {{ Value: 42 }}) is .Have(value) {{ {append}; value.Close(); }} return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM170")
        | Ok _ -> failwith "growth Panic abandoned a pattern owner"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "HIR")>]
    member _.``HIR rejects a discarded owning match payload``(panicBefore: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } union Wrap { Have(R), None } func Panicking(): i32 { panic; } func Consume(take value: R): i32 { value.Close(); return 42; } export func Main(): i32 { return match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(take value), .None => 0, }; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let panicking =
            hir.Bodies |> List.find (fun body -> body.Name = "Panicking") |> _.FunctionId

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local,
                                                ({ Kind = HirMatch(subject, subjectLocal, first :: rest, resultLocal) } as value),
                                                origin) ->
                                        changed <- true

                                        let first =
                                            { first with
                                                Value =
                                                    { first.Value with
                                                        Kind =
                                                            if panicBefore then
                                                                HirBinary(
                                                                    { first.Value with
                                                                        Kind = HirCall(panicking, None, None, []) },
                                                                    HirAdd,
                                                                    first.Value
                                                                )
                                                            else
                                                                HirInt32Constant 0 } }

                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirMatch(subject, subjectLocal, first :: rest, resultLocal) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR046", message)
        | Ok _ -> failwith "discarded owning match payload passed HIR verification"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "HIR")>]
    member _.``HIR failure transport must disarm the outgoing cleanup``(captured: bool) =
        let functionSource =
            if captured then
                "func F(): i32 { use value = R { Value: 42 }; return (fail value) catch { error => Consume(take error), }; }"
            else
                "func F(): i32 fails R { use value = R { Value: 42 }; fail value; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse (
                $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take value: R): i32 {{ value.Close(); return 42; }} {functionSource} export func Main(): i32 {{ return 42; }}"
            )
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let rec rewrite (expression: HirExpression) =
            let kind =
                match expression.Kind with
                | HirFail(local, { Kind = HirTransfer(true, Some _, value) }, failureType, failure) ->
                    changed <- true
                    HirFail(local, value, failureType, failure)
                | HirCatch(value, local, handler, result) -> HirCatch(rewrite value, local, rewrite handler, result)
                | HirTransfer(retire, cleanup, value) -> HirTransfer(retire, cleanup, rewrite value)
                | kind -> kind

            { expression with Kind = kind }

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirExpressionStatement(value, origin) ->
                                        HirExpressionStatement(rewrite value, origin)
                                    | HirReturn(local, value, origin) -> HirReturn(local, rewrite value, origin)
                                    | statement -> statement) }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR047 active cleanup owner escapes failure", message)
        | Ok _ -> failwith "failure escaped while its cleanup remained armed"

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "MIR")>]
    member _.``MIR rejects a branch-local owner lost at a join``(reverse: bool, loop: bool) =
        let main =
            if loop then
                "while Wrap.Have(R { Value: 42 }) is .Have(value) { let ignored = Consume(take value); } return 0;"
            else
                "return match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(take value), .None => 0, };"

        let ready =
            Helpers.codegenReadySource (
                $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} func Consume(take value: R): i32 {{ value.Close(); return 42; }} export func Main(): i32 {{ {main} }}"
            )

        let body = Pipeline.value ready

        let resource =
            body.Types |> List.find (fun definition -> definition.Name = "R") |> _.TypeId

        let consume =
            body.Functions
            |> List.find (fun function' ->
                not function'.IsCleanup
                && function'.Parameters
                   |> List.exists (fun parameter -> parameter.Type = resource && parameter.Mode = Take))
            |> _.FunctionId

        let mutable changed = false

        let rewrite (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Instructions =
                                        block.Instructions
                                        |> List.map (function
                                            | (MirInitializeLocal(local, ({ Kind = MirCall(target, _) } as value)) | MirStoreLocal(local,
                                                                                                                                   ({ Kind = MirCall(target,
                                                                                                                                                     _) } as value))) when
                                                target = consume
                                                ->
                                                changed <- true
                                                MirStoreLocal(local, { value with Kind = MirInt32Constant 0 })
                                            | instruction -> instruction) })

                        let blocks =
                            if reverse then
                                blocks.Head :: List.rev blocks.Tail
                            else
                                blocks

                        { function' with Blocks = blocks }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready with
        | Error message ->
            Assert.True(changed)
            Assert.Contains("MIR055", message)
        | Ok _ -> failwith "branch-local obligation disappeared at MIR join"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop and MoveOnly propagate ownership``() =
        let transitive =
            "module Main; @must_drop struct Leaf { Value: i32; @cleanup func Close(take self) { return; } } struct Wrapper { Item: Leaf; } func Make(): Wrapper { return Wrapper { Item: Leaf { Value: 1 } }; } export func Main(): i32 { let value = Make(); return 42; }"

        match Helpers.bind transitive with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM166")
        | Ok _ -> failwith "transitive MustDrop value was admitted as an ordinary binding"

        let moveOnly =
            "module Main; @move_only struct Token { Value: i32; } func Consume(take value: Token) { return; } export func Main(): i32 { let value = Token { Value: 1 }; Consume(value); return 42; }"

        match Helpers.bind moveOnly with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM120")
        | Ok _ -> failwith "MoveOnly value was implicitly copied"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``branch-only resource consumption is rejected before MIR``() =
        let program = source "if true { resource.Close(); }"

        match Helpers.bind program with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "asymmetric resource ownership reached HIR"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("if flag { Consume(take token); }")>]
    [<InlineData("let ignored = match flag { true => Consume(take token), false => true, };")>]
    [<InlineData("let ignored = Maybe() catch { .Bad => Consume(take token), };")>]
    member _.``control joins preserve incoming Take failure disposition``(body: string) =
        let program =
            $"module Main; @move_only struct Token {{ Value: i32; }} enum E {{ Bad }} func Consume(take token: Token): bool {{ return true; }} func Maybe(): bool fails E {{ return true; }} func Run(take token: Token, flag: bool): bool fails E {{ {body} fail E.Bad; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind program with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "control join hid an incoming failure obligation"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData(false, false)>]
    [<InlineData(true, false)>]
    [<InlineData(false, true)>]
    [<InlineData(true, true)>]
    member _.``HIR joins reject forged incoming ownership loss``(useMatch: bool, mustDrop: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let declaration =
            if mustDrop then
                "@must_drop struct Token { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } }"
            else
                "@move_only struct Token { Value: i32; }"

        let cleanup = if mustDrop then "token.Close();" else ""

        let body =
            if useMatch then
                "let ignored = match flag { true => Consume(take token), false => Consume(take token), };"
            else
                "if flag { Consume(take token); } else { Consume(take token); }"

        let hir =
            Helpers.parse
                $"module Main; {declaration} enum E {{ Bad }} func Consume(take token: Token): bool {{ {cleanup} return true; }} func Run(take token: Token, flag: bool): bool fails E {{ {body} fail E.Bad; }} export func Main(): i32 {{ return 42; }}"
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
                                    | HirIf(condition, _, no, origin) ->
                                        changed <- true
                                        HirIf(condition, [], no, origin)
                                    | HirLocalDeclaration(local,
                                                          mutable',
                                                          ({ Kind = HirMatch(subject,
                                                                             subjectLocal,
                                                                             first :: rest,
                                                                             resultLocal) } as value),
                                                          origin) ->
                                        changed <- true

                                        let first =
                                            { first with
                                                Value =
                                                    { first.Value with
                                                        Kind = HirBooleanConstant true } }

                                        HirLocalDeclaration(
                                            local,
                                            mutable',
                                            { value with
                                                Kind = HirMatch(subject, subjectLocal, first :: rest, resultLocal) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR046", message)
        | Ok _ -> failwith "forged control join hid an incoming obligation"

    [<Theory; Trait("Category", "MIR")>]
    [<InlineData("if flag { Consume(take token); } else { Consume(take token); } fail E.Bad;")>]
    [<InlineData("if flag { return true; } Consume(take token); fail E.Bad;")>]
    [<InlineData("let ignored = match flag { true => Consume(take token), false => Consume(take token), }; fail E.Bad;")>]
    [<InlineData("let ignored = match flag { true => Consume(take token), false => panic, }; fail E.Bad;")>]
    [<InlineData("let ignored = match flag { true => panic, false => Consume(take token), }; fail E.Bad;")>]
    member _.``control joins retain only normal incoming ownership successors``(body: string) =
        Helpers.codegenReadySource
            $"module Main; @move_only struct Token {{ Value: i32; }} enum E {{ Bad }} func Consume(take token: Token): bool {{ return true; }} func Run(take token: Token, flag: bool): bool fails E {{ {body} }} export func Main(): i32 {{ return 42; }}"
        |> ignore

    [<Theory; Trait("Category", "MIR")>]
    [<InlineData("panic", "panic")>]
    [<InlineData("panic", "trap")>]
    [<InlineData("trap", "panic")>]
    [<InlineData("trap", "trap")>]
    member _.``terminal match arms do not invent a normal owner exit``(first: string, second: string) =
        Helpers.codegenReadySource
            $"module Main; @must_drop struct Token {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} func Consume(take token: Token): bool {{ token.Close(); return true; }} func Run(take token: Token, flag: bool): bool {{ return match flag {{ true => match Consume(take token) {{ true => {first}, false => {first}, }}, false => match Consume(take token) {{ true => {second}, false => {second}, }}, }}; }} export func Main(): i32 {{ return 42; }}"
        |> ignore

    [<Fact; Trait("Category", "MIR")>]
    member _.``Panic runs static cleanup and Trap bypasses it``() =
        let lower terminal =
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            Helpers.parse (source terminal)
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Pipeline.value

        let cleanupCalls expected terminal =
            lower terminal
            |> _.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> block.Terminator = expected)
            |> List.collect _.Instructions
            |> List.filter (function
                | MirEvaluate { Kind = MirCall(_, [ { Kind = MirPass(_, Take, true, None, _) } ]) } -> true
                | _ -> false)
            |> List.length

        Assert.Equal(1, cleanupCalls (Some MirPanic) "panic;")
        Assert.Equal(0, cleanupCalls (Some MirTrap) "trap;")

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR and MIR require authenticated use provenance``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse (source "")
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirUse(_, local, _, value, origin) ->
                                        HirLocalDeclaration(local, false, value, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let deleteRegistration (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.filter (function
                                                | MirRegisterCleanup(_, MirStaticCleanup _) -> false
                                                | _ -> true) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked deleteRegistration generic
            |> Result.isError
        )

        let replayCleanup (body: UncheckedMir) =
            let action =
                body.Functions
                |> List.collect _.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | MirRegisterCleanup(_, (MirStaticCleanup _ as action)) -> Some action
                    | _ -> None)

            let replayId = CleanupId.create 996

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (function
                                                | MirRunCleanups _ as run ->
                                                    [ run
                                                      MirRegisterCleanup(replayId, action)
                                                      MirRunCleanups [ replayId ] ]
                                                | instruction -> [ instruction ]) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked replayCleanup generic
            |> Result.isError
        )

        let consumeContext = Helpers.semanticContext ()
        let consumeBuiltins = Helpers.builtins consumeContext

        let consumingHir =
            Helpers.parse (source "resource.Close();")
            |> Binding.bindModule consumeContext
            |> Result.bind (EntryPoint.validateExecutable consumeBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgeDisarm replacement =
            let expression (value: HirExpression) =
                match value.Kind with
                | HirCall(target, failure, disposition, arguments) ->
                    { value with
                        Kind =
                            HirCall(
                                target,
                                failure,
                                disposition,
                                arguments
                                |> List.map (fun argument ->
                                    match argument.Kind with
                                    | HirPass(index, mode, retires, Some _, passed) ->
                                        { argument with
                                            Kind = HirPass(index, mode, retires, replacement, passed) }
                                    | _ -> argument)
                            ) }
                | _ -> value

            { consumingHir with
                Bodies =
                    consumingHir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirExpressionStatement(value, origin) ->
                                        HirExpressionStatement(expression value, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify consumeBuiltins (forgeDisarm None) |> Result.isError)

        Assert.True(
            Hir.verify consumeBuiltins (forgeDisarm (Some(CleanupId.create 999)))
            |> Result.isError
        )

        let obligationContext = Helpers.semanticContext ()
        let obligationBuiltins = Helpers.builtins obligationContext

        let obligationHir =
            Helpers.parse
                "module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Dispose(take value: R) { value.Close(); return; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule obligationContext
            |> Result.bind (EntryPoint.validateExecutable obligationBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgedObligation =
            { obligationHir with
                Bodies =
                    obligationHir.Bodies
                    |> List.map (fun body ->
                        if
                            not body.IsCleanup
                            && (body.Parameters |> List.exists (fun parameter -> parameter.Mode = Take))
                        then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.filter (function
                                        | HirExpressionStatement _ -> false
                                        | _ -> true) }
                        else
                            body) }

        Assert.True(Hir.verify obligationBuiltins forgedObligation |> Result.isError)

        let returnCleanup = CleanupId.create 997
        let returnOwner = LocalId.create 997

        let forgedReturn =
            let target = hir.Bodies |> List.find _.IsCleanup |> _.FunctionId

            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.ResultType <> builtins.I32 && not body.IsCleanup then
                            match body.Statements with
                            | [ HirReturn(returnLocal, value, origin) ] ->
                                { body with
                                    Statements =
                                        [ HirUse(returnCleanup, returnOwner, StaticCleanupTarget target, value, origin)
                                          HirReturn(
                                              returnLocal,
                                              { Kind = HirLocal returnOwner
                                                Type = value.Type
                                                Origin = origin },
                                              origin
                                          ) ] }
                            | _ -> body
                        else
                            body) }

        Assert.True(Hir.verify builtins forgedReturn |> Result.isError)

        let cleanupTarget = obligationHir.Bodies |> List.find _.IsCleanup |> _.FunctionId

        let aliasLocal = LocalId.create 998
        let aliasCleanup = CleanupId.create 998

        let forgedAlias =
            { obligationHir with
                Bodies =
                    obligationHir.Bodies
                    |> List.map (fun body ->
                        match
                            body.IsCleanup, body.Parameters |> List.tryFind (fun parameter -> parameter.Mode = Take)
                        with
                        | false, Some parameter ->
                            { body with
                                Statements =
                                    HirUse(
                                        aliasCleanup,
                                        aliasLocal,
                                        StaticCleanupTarget cleanupTarget,
                                        { Kind = HirLocal parameter.LocalId
                                          Type = parameter.Type
                                          Origin = body.Origin },
                                        body.Origin
                                    )
                                    :: body.Statements }
                        | _ -> body) }

        Assert.True(Hir.verify obligationBuiltins forgedAlias |> Result.isError)

        let obligationMir =
            obligationHir
            |> Hir.verify obligationBuiltins
            |> Helpers.get
            |> Pipeline.lower obligationBuiltins

        let forgeMirAlias (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        match
                            function'.IsCleanup,
                            function'.Parameters |> List.tryFind (fun parameter -> parameter.Mode = Take)
                        with
                        | false, Some parameter ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions =
                                                    [ MirDeclareLocal(aliasLocal, false, parameter.Type)
                                                      MirStoreLocal(
                                                          aliasLocal,
                                                          { Kind = MirLoadLocal parameter.LocalId
                                                            Type = parameter.Type }
                                                      )
                                                      MirRegisterCleanup(
                                                          aliasCleanup,
                                                          MirStaticCleanup(aliasLocal, parameter.Type, cleanupTarget)
                                                      ) ]
                                                    @ block.Instructions }
                                        else
                                            block) }
                        | _ -> function') }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMirAlias obligationMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "SourceErgonomics")>]
    member _.``untrusted user generativity is rejected``() =
        let source =
            "module Main; opaque Token[C]: i32 { } @generative(C) func Invoke[C,R](func take body(Token[C]): R): R { return body(Token[C] { Value: 0 }); } export func Main(): i32 { return Invoke(|token| 42); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM309")
        | Ok _ -> failwith "untrusted user generativity was admitted"

    [<Theory;
      InlineData("", "", 11);
      InlineData("func Read(self): i32 { return 22; }", "", 22);
      InlineData("func Read(self): i32 { return 22; }", "func Read(self): i32 { return 33; }", 33);
      Trait("Category", "SemanticCore")>]
    member _.``S04 nominal fulfillment chooses explicit inherent then default``
        (inherent: string, explicitBody: string, expected: int)
        =
        let source =
            $"module Main; interface Reader {{ func Read(self): i32 {{ return 11; }} }} struct Cell {{ Value: i32; {inherent} }} conform Cell to Reader {{ {explicitBody} }} func ReadOne[R](value: R): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell {{ Value: 0 }}); }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Read(change self): i32 [pure, noalloc, no_panic, no_trap] { return 22; }")>]
    [<InlineData("func Read(self): bool [pure, noalloc, no_panic, no_trap] { return true; }")>]
    [<InlineData("func Read(self): i32 fails i32 [pure, noalloc, no_panic, no_trap] { fail 22; }")>]
    member _.``S04 nonempty incompatible candidates cannot select a default``(inherent: string) =
        let source =
            $"module Main; interface Reader {{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] {{ return 11; }} }} struct Owner {{ Value: i32; {inherent} }} conform Owner to Reader; export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "SEM100")
        | Ok _ -> failwith "incompatible accessible inherent member fell back to default"
    // Root: replace SEM100 only with the actual settled contract-mismatch
    // diagnostic if renamed; never broaden this to any diagnostic.

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``S04 equal explicit witnesses retain their selected identity``() =
        let entry =
            Helpers.bind
                "module Main; interface Reader { func Read(self): i32 [pure, noalloc] { return 11; } } struct Owner { Value: i32; func Read(self): i32 [pure, noalloc] { return 22; } } conform Owner to Reader { func Read(self): i32 [pure, noalloc] { return 22; } } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let conformance = Assert.Single entry.Module.Conformances
        let selected = Assert.Single conformance.MethodBindings
        Assert.Equal(ExplicitFulfillment, selected.Kind)

        let target =
            entry.Module.Functions
            |> List.find (fun function' -> function'.FunctionId = selected.Target)

        Assert.Equal(Some conformance.ConformanceId, target.ConformanceId)

        let inherent =
            entry.Module.Functions
            |> List.find (fun function' -> function'.Name = "Read" && function'.ConformanceId.IsNone)

        Assert.NotEqual(inherent.FunctionId, selected.Target)

    [<Theory;
      InlineData("HIR", false, false);
      InlineData("HIR", false, true);
      InlineData("HIR", true, false);
      InlineData("HIR", true, true);
      InlineData("MIR", false, false);
      InlineData("MIR", false, true);
      InlineData("MIR", true, false);
      InlineData("MIR", true, true);
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      Trait("Category", "SemanticCore")>]
    member _.``S04 selected fulfillment target and kind remain authoritative``
        (phase: string, explicitWitness: bool, replaceTarget: bool)
        =
        let implementation =
            if explicitWitness then
                "{ func Read(self): i32 { return 42; } }"
            else
                ";"

        let source =
            $"module Main; interface Reader {{ func Read(self): i32; }} struct Cell {{ Value: i32; func Read(self): i32 {{ return 42; }} func Other(self): i32 {{ return 42; }} }} conform Cell to Reader {implementation} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get
        let selected = (Assert.Single hir.Conformances).MethodBindings |> Assert.Single
        let alternate = hir.Bodies |> List.find (fun body -> body.Name = "Other")

        let expectedKind =
            if explicitWitness then
                ExplicitFulfillment
            else
                InherentFulfillment

        Assert.Equal(expectedKind, selected.Kind)
        Assert.NotEqual(selected.Target, alternate.FunctionId)

        let forged =
            if replaceTarget then
                { selected with
                    Target = alternate.FunctionId }
            else
                { selected with
                    Kind =
                        if explicitWitness then
                            InherentFulfillment
                        else
                            ExplicitFulfillment }

        if phase = "HIR" then
            let candidate =
                { hir with
                    Conformances =
                        hir.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                MethodBindings = [ forged ] }) }

            match Hir.verify builtins candidate with
            | Error problem -> Assert.Equal("HIR055 compiler primitive authority mismatch", problem)
            | Ok _ -> failwith "changed producer-selected HIR fulfillment was admitted"
        else
            let generic = Pipeline.lower builtins verified
            Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

            let result =
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun program ->
                        { program with
                            Conformances =
                                program.Conformances
                                |> List.map (fun conformance ->
                                    { conformance with
                                        MethodBindings = [ forged ] }) })
                    generic

            match result with
            | Error problem -> Assert.Equal("MIR063 boundary event effect authority mismatch", problem)
            | Ok _ -> failwith "changed producer-selected MIR fulfillment was admitted"

    [<Theory; InlineData("HIR"); InlineData("MIR"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``S04 interface default identity must name its executable template``(phase: string) =
        let source =
            "module Main; interface Reader { func Read(self): i32 { return 42; } } struct Cell { Value: i32; } conform Cell to Reader; export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get
        let unrelated = hir.Bodies |> List.find (fun body -> body.Name = "Main")
        let method' = (Assert.Single hir.Interfaces).Methods |> Assert.Single
        Assert.True(method'.DefaultImplementation.IsSome)
        Assert.NotEqual(method'.DefaultImplementation, Some unrelated.FunctionId)

        if phase = "HIR" then
            let candidate =
                { hir with
                    Interfaces =
                        hir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun value ->
                                        { value with
                                            DefaultImplementation = Some unrelated.FunctionId }) }) }

            match Hir.verify builtins candidate with
            | Error problem -> Assert.StartsWith("HIR", problem)
            | Ok _ -> failwith "ordinary function was admitted as an interface default template"
        else
            let generic = Pipeline.lower builtins verified
            Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

            let result =
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun program ->
                        { program with
                            Interfaces =
                                program.Interfaces
                                |> List.map (fun interface' ->
                                    { interface' with
                                        Methods =
                                            interface'.Methods
                                            |> List.map (fun value ->
                                                { value with
                                                    DefaultImplementation = Some unrelated.FunctionId }) }) })
                    generic

            match result with
            | Error problem -> Assert.StartsWith("MIR", problem)
            | Ok _ -> failwith "ordinary function was admitted as a MIR interface default template"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR")>]
    member _.``S04 default identity is sealed after template erasure``(eraseDefault: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 42; } } struct Owner { Value: i32; } conform Owner to Reader; func Through[T](value: T): i32 requires T: Reader { return value.Read(); } export func Main(): i32 { return Through(Owner { Value: 0 }); }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let generic = Pipeline.lower builtins hir
        let instantiated = MirText.instantiate generic |> Helpers.get

        Pipeline.tryAdmitInstantiatedUnchecked
            (fun program ->
                Assert.Empty(program.FunctionTemplates)
                Assert.NotEmpty(program.Interfaces)
                program)
            instantiated
        |> Helpers.get
        |> ignore

        let forge (body: UncheckedMir) =
            { body with
                Interfaces =
                    body.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        HasDefault = not eraseDefault
                                        DefaultImplementation = if eraseDefault then None else Some method'.FunctionId }) }) }

        match Pipeline.tryAdmitInstantiatedUnchecked forge instantiated with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwith "instantiated default identity changed after body erasure"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``S04 selection diagnoses two already compatible inherent candidates``() =
        // Normal source rejects duplicate same-owner method declarations with
        // SEM003. This bounded leaf test exercises the candidate-set invariant
        // itself without falsely claiming an overloaded source surface exists.
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc]; } export func Main(): i32 { return 42; }"

        let entry = Helpers.bind source |> Helpers.get

        let method' =
            entry.Module.Interfaces |> List.exactlyOne |> _.Methods |> List.exactlyOne

        let first, context = SemanticContext.addFunction entry.Module.Context
        let second, context = SemanticContext.addFunction context
        let body, _ = SemanticContext.addBody context

        let header identity : FunctionHeader =
            { Syntax = FunctionSignatures.emptySyntax ()
              FunctionId = identity
              BodyId = body
              Name = "Read"
              Exported = false
              CExported = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = Some method'.ParameterTypes.Head
              ConformanceId = None
              IsCleanup = false
              HasReceiver = true
              GenericParameters = []
              GenerativeParameter = None
              Constraints = []
              ParameterNames = method'.ParameterNames
              ParameterRoles = method'.ParameterRoles
              ParameterModes = method'.ParameterModes
              ParameterTypes = method'.ParameterTypes
              ResultType = method'.ResultType
              FailureType = method'.FailureType
              Pure = method'.Pure
              NoAlloc = method'.NoAlloc
              NonBlocking = method'.NonBlocking
              NoPanic = method'.NoPanic
              NoTrap = method'.NoTrap
              DeclaredEffects =
                { Domains = method'.Effects
                  DomainsSpecified = true
                  Blocking = Some method'.Blocking }
              ExecutionCeiling = Inferred
              Relations = method'.Relations
              AccessSummary = method'.AccessSummary }

        let conformance, next = SemanticContext.addConformance context
        let otherConformance, _ = SemanticContext.addConformance next
        let localRows = ResizeArray([ header first ])

        let candidates =
            ConformanceBinding.methodCandidates
                localRows
                [ header second
                  header second
                  { header second with
                      ConformanceId = Some otherConformance } ]

        let identities conformance =
            candidates conformance "Read" |> List.map _.FunctionId

        Assert.Equal<FunctionId list>([ first; second; second ], identities conformance)
        Assert.Equal<FunctionId list>([ second ], identities otherConformance)
        let earlier = candidates conformance "Read"
        localRows.Add(header first)
        Assert.Equal<FunctionId list>([ first; second; second ], earlier |> List.map _.FunctionId)
        Assert.Equal<FunctionId list>([ first; first; second; second ], identities conformance)

        localRows.Add(
            { header first with
                ConformanceId = Some conformance }
        )

        Assert.Equal<FunctionId list>([ first ], identities conformance)

        localRows.Add(
            { header second with
                ConformanceId = Some conformance }
        )

        Assert.Equal<FunctionId list>([ first; second ], identities conformance)
        Assert.Empty(candidates conformance "Missing")

        match
            ConformanceBinding.selectMethod
                (Helpers.parse source)
                (TextRange.create 0 0)
                method'
                (false, (method', first))
                true
                [ header first, []; header second, [] ]
        with
        | Error diagnostic -> Assert.Equal("SEM101", diagnostic.Id)
        | Ok _ -> failwith "multiple compatible inherent candidates selected one target"

    // FALLIBLE-JOIN-DISPOSITION-001 (census Join(a)): a path that stores the fallible Take owner
    // into a local, inside an aggregate, has no verified disposition on its later failure edge, so
    // the function is SEM174 whatever its other path commits. Before the fix each shape published
    // Committed(Eat) for the path where Eat never ran.
    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let held = Holder { L: take l };")>]
    [<InlineData("var held = Holder { L: take l };")>]
    [<InlineData("let held: Holder = Holder { L: take l };")>]
    [<InlineData("var held = Holder { L: Make() }; held = Holder { L: take l };")>]
    [<InlineData("var held = Holder { L: Make() }; held.L = take l;")>]
    [<InlineData("let held = (take l, 0);")>]
    [<InlineData("let held = match v { 0 => Holder { L: take l }, _ => Holder { L: take l }, };")>]
    // BP-R43 J1: a store hidden behind an aggregate call argument, a local container and a Box
    // (review join-r1 F1: idcall, optid, listadd, boxcreate). `use held = CH { L: take l };` (usenoeat)
    // is Discharged by CH's cleanup since CLOSEOUT-C6-CARRIER1, like `use held = CH.Create(take l);`.
    [<InlineData("let held = Id(Holder { L: take l });")>]
    [<InlineData("let held = Id(match v { _ => Holder { L: take l }, });")>]
    [<InlineData("var items = List[List[i32]].Create(2) catch { _ => trap, }; items.AddReserved(take l);")>]
    [<InlineData("let boxed = Box[List[i32]].Create(take l) catch { _ => trap, };")>]
    // BP-R43 J3: a callee that hands the owner back in its result is not the caller's disposition
    // (join-r1 F3: wrapcall); the owner then sits in a local.
    [<InlineData("let held = Wrap(take l);")>]
    // BP-R57 N1 (join-r2 thunkhold, thunkholdS): a taken thunk capturing the owner passed into a
    // callee that hands it back (a callable result, or an aggregate holding one).
    [<InlineData("let g = Hold([take l] || Eat(take l));")>]
    [<InlineData("let g = HoldS([take l] || Eat(take l));")>]
    // BP-R58 (join-r2 stash, smap): a callee that may keep the owner in a `change` argument rooted
    // in a caller local; the call-site rule, since owner types carry no retention fact.
    [<InlineData("var hh = Holder { L: Make() }; Stash(change hh, take l);")>]
    [<InlineData("var items = List[List[i32]].Create(2) catch { _ => trap, }; Push(change items, take l);")>]
    // BP-R61's non-Copy twin (`Touch(change hh, take l)` where Touch keeps nothing) is re-admitted
    // by its retention summary (CLOSEOUT-C6-RETENTION1, u6): pinned as TouchLocal below.
    member _.``a fallible Take owner stored into an aggregate local on one path is SEM174``(stored: string) =
        let source =
            "module Main; enum A { X } struct Holder { L: List[i32]; } func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return xs; } "
            + "func Eat(take l: List[i32]) { return; } func Id(take h: Holder): Holder { return h; } "
            + "func Wrap(take l: List[i32]): Holder { return Holder { L: take l }; } "
            + "@must_drop struct CH { L: List[i32]; @cleanup func Close(take self) { return; } } "
            + retainingCallees
            + "func Save(v: i32, take l: List[i32], in storage: Allocator): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } "
            + stored
            + " return try FA(v); } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Equal<string list>([ "SEM174" ], diagnostics |> List.map _.Id |> List.distinct)
        | Ok bound ->
            let save = bound.Module.Functions |> List.find (_.Name >> (=) "Save")
            failwith $"published %A{save.TakeFailureDispositions} for a path where Eat never ran"

    // The valid twins keep their exact published dispositions: Committed on every path, Returned in
    // an aggregate failure payload, an aggregate (or a callee's result) holding the owner returned on
    // success after a committing failure path, an aggregate local that does not hold the owner, a
    // consuming callee whose result holds no storage, and an insertion into a `change` container.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``fallible Take twins publish exactly the dispositions that happen``() =
        let source =
            "module Main; enum A { X } struct Holder { L: List[i32]; } struct Rejected { L: List[i32]; } "
            + "func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return xs; } "
            + "func Eat(take l: List[i32]) { return; } "
            + "func Committed(v: i32, take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } Eat(take l); return try FA(v); } "
            + "func ReturnedInPayload(v: i32, take l: List[i32]): i32 fails Rejected { if v == 0 { Eat(take l); return 0; } fail Rejected { L: take l }; } "
            + "func ReturnedAggregate(v: i32, take l: List[i32]): Holder fails A { if v == 1 { Eat(take l); fail A.X; } return Holder { L: take l }; } "
            + "func UnrelatedLocal(v: i32, take l: List[i32], in storage: Allocator): i32 fails A { let held = Holder { L: Make() }; Eat(take l); return try FA(v); } "
            + "func Wrap(take l: List[i32]): Holder { return Holder { L: take l }; } func Count(take l: List[i32]): i32 { return 1; } "
            + "func ReturnedWrap(v: i32, take l: List[i32]): Holder fails A { if v == 1 { Eat(take l); fail A.X; } return Wrap(take l); } "
            + "func CountedThenFail(v: i32, take l: List[i32]): i32 fails A { let n = Count(take l); return try FA(v) + n; } "
            + "func IntoParameter(v: i32, change into: List[List[i32]], take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } into.AddReserved(take l); return try FA(v); } "
            + "func HolderIntoParameter(v: i32, change into: List[Holder], take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } into.AddReserved(Holder { L: take l }); return try FA(v); } "
            + "func Stash(change box: Holder, take l: List[i32]) { box.L = take l; } func EatH(take h: Holder) { return; } "
            + "func StashIntoParameter(v: i32, change box: Holder, take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } Stash(change box, take l); return try FA(v); } "
            + "func CountI(change n: i32, take l: List[i32]) { n = n + 1; Eat(take l); } "
            + "func CounterLocal(v: i32, take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } var n = 0; CountI(change n, take l); return try FA(v) + n; } "
            + "func FieldMove(v: i32, take h: Holder): i32 fails A { if v == 0 { EatH(take h); return try FA(v); } Eat(take h.L); return try FA(v); } "
            + "func Touch(change h: Holder, take l: List[i32]) { Eat(take l); } "
            + "func TouchLocal(v: i32, take l: List[i32], in storage: Allocator): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } var hh = Holder { L: Make() }; Touch(change hh, take l); return try FA(v); } "
            + "export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let eat = (functionNamed "Eat").FunctionId

        let published name =
            (functionNamed name).TakeFailureDispositions
            |> List.map (fun (index, values) -> index, Set.ofList values)

        let expect expected name =
            Assert.Equal<(int * Set<TakeFailureDisposition>) list>(expected, published name)

        expect [ 1, set [ Committed eat ] ] "Committed"
        // CO-R76: the Eat path returns before any failure edge, so only the payload disposition
        // (at this function's own failure edge) is published.
        expect [ 1, set [ Returned ] ] "ReturnedInPayload"
        expect [ 1, set [ Committed eat ] ] "ReturnedAggregate"
        expect [ 1, set [ Committed eat ] ] "UnrelatedLocal"
        // A callee that hands the owner back is never the disposition (BP-R43 J3); one whose result
        // holds no storage commits it.
        expect [ 1, set [ Committed eat ] ] "ReturnedWrap"
        expect [ 1, set [ Committed (functionNamed "Count").FunctionId ] ] "CountedThenFail"
        expect [ 2, set [ Committed eat ] ] "IntoParameter"
        // An aggregate holding the owner inserted into a caller's container (Std StringMap.Add).
        expect [ 2, set [ Committed eat ] ] "HolderIntoParameter"
        // A callee keeping the owner in a parameter-reached `change` argument stays its disposition
        // (BP-R58, join-r2 smapparam); a taken field of a single-field owner moves the owner, so the
        // call that consumes it is recorded (BP-R57 N5, join-r2 fieldmove2).
        expect [ 2, set [ Committed eat; Committed (functionNamed "Stash").FunctionId ] ] "StashIntoParameter"
        expect [ 1, set [ Committed eat; Committed (functionNamed "EatH").FunctionId ] ] "FieldMove"
        // A disposition-Copy local `change` argument cannot hold the owner (BP-R61); a non-Copy
        // one is discharged by a callee whose retention summary keeps nothing (CLOSEOUT-C6-RETENTION1).
        expect [ 1, set [ Committed eat; Committed (functionNamed "CountI").FunctionId ] ] "CounterLocal"
        expect [ 1, set [ Committed eat; Committed (functionNamed "Touch").FunctionId ] ] "TouchLocal"
        bound |> Hir.lower |> Hir.verify builtins |> Helpers.get |> ignore

    // MIR authenticates an imported Committed disposition against its target (BP-R57 N4): a callee
    // that hands the owner back in its result (Wrap, a callable result Hold) is never one, so an
    // import publishing it is MIR057, while the same import committing to a consuming callee (Eat)
    // passes that validation. The import is a synthetic library twin of `Save`.
    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "MIR")>]
    [<InlineData("Eat", true)>]
    [<InlineData("Wrap", false)>]
    [<InlineData("Hold", false)>]
    member _.``MIR refuses an imported Committed disposition naming a hands-back callee``
        (target: string, admitted: bool)
        =
        let source =
            "module Main; enum A { X } struct Holder { L: List[i32]; } "
            + "func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "func Eat(take l: List[i32]) { return; } "
            + "func Wrap(take l: List[i32]): Holder { return Holder { L: take l }; } "
            + "func Hold(take f: func take()): func take() { return f; } "
            + "func Save(v: i32, take l: List[i32]): i32 fails A { Eat(take l); return try FA(v); } "
            + "export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let committed = (functionNamed target).FunctionId
        let save = (functionNamed "Save").FunctionId
        let erased = Helpers.codegenReadySource source |> Pipeline.value

        let forge (body: UncheckedMir) =
            let prototype = body.Functions |> List.find (_.FunctionId >> (=) save)

            let imported: MirImportedFunction =
                { FunctionId = FunctionId.create 900001
                  Name = "SaveImported"
                  LinkName = "save_imported"
                  Ffi = None
                  UnsafeCallerObligation = false
                  OwnerTypeId = None
                  ConcurrencyPrimitive = None
                  RuntimeLinkRole = None
                  IsCleanup = false
                  HasReceiver = false
                  ParameterRoles = prototype.Parameters |> List.map _.Role
                  ParameterModes = prototype.Parameters |> List.map _.Mode
                  ParameterTypes = prototype.Parameters |> List.map _.Type
                  TakeFailureDispositions = [ 1, [ Committed committed ] ]
                  TakeRetentions = []
                  ResultType = prototype.ResultType
                  FailureType = prototype.FailureType
                  Pure = prototype.Pure
                  NoAlloc = prototype.NoAlloc
                  NonBlocking = prototype.NonBlocking
                  Effects = prototype.Effects
                  Blocking = prototype.Blocking
                  MayPanic = true
                  MayTrap = true
                  Execution = prototype.PublishedExecution
                  AsyncAbiDigest = None
                  Relations = prototype.Relations
                  AccessSummary = prototype.AccessSummary
                  OpaqueAccess = None
                  StatedRelations = false }

            { body with
                ImportedFunctions = imported :: body.ImportedFunctions }

        match Pipeline.tryAdmitUnchecked builtins (forge erased) with
        | Ok _ -> Assert.True(admitted, $"MIR admitted an imported Committed({target})")
        // The honest import passes the disposition validation (MIR057); this unchecked admission
        // then stops at its authority gate (MIR064), which follows it.
        | Error problem when admitted -> Assert.StartsWith("MIR064", problem)
        | Error problem -> Assert.Equal("MIR057 invalid fallible Take disposition", problem)

    // The independent HIR derivation (HirCallContracts) applies the same rule. Each row is a valid
    // twin whose second path keeps a fresh `Make()` value somewhere and then commits `l` with
    // `Eat(take l)`; the forgery moves `l` into that last `Make()` position and drops the `Eat`
    // statement, so the body keeps the binder's published Committed(Eat) for a path where Eat never
    // runs. HIR049 refuses it whatever the store form (BP-R43 J4).
    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("let held = Holder { L: Make() };")>]
    [<InlineData("var held = Holder { L: Make() }; held = Holder { L: Make() };")>]
    [<InlineData("var held = Holder { L: Make() }; held.L = Make();")>]
    [<InlineData("let slot = Slot.Full(Make());")>]
    [<InlineData("let held = match v { _ => Holder { L: Make() }, };")>]
    [<InlineData("use held = CH { L: Make() };")>]
    [<InlineData("let held = Id(Holder { L: Make() });")>]
    [<InlineData("let held = Wrap(Make());")>]
    [<InlineData("var items = List[List[i32]].Create(2) catch { _ => trap, }; items.AddReserved(Make());")>]
    // BP-R58: a callee keeping the owner in a caller-local `change` argument (stash, smap).
    [<InlineData("var hh = Holder { L: Make() }; Stash(change hh, Make());")>]
    [<InlineData("var items = List[List[i32]].Create(2) catch { _ => trap, }; Push(change items, Make());")>]
    // BP-R57 N1: the forgery moves `l` into the last taken capture of a thunk the callee hands back.
    [<InlineData("let m = Make(); let g = Hold([take m] || Eat(take m));")>]
    [<InlineData("let m = Make(); let g = HoldS([take m] || Eat(take m));")>]
    member _.``HIR refuses a published disposition for a path that stores the owner``(shape: string) =
        let source =
            "module Main; enum A { X } struct Holder { L: List[i32]; } union Slot { Full(List[i32]), Empty } "
            + "func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return xs; } "
            + "func Eat(take l: List[i32]) { return; } func Id(take h: Holder): Holder { return h; } "
            + "func Wrap(take l: List[i32]): Holder { return Holder { L: take l }; } "
            + "@must_drop struct CH { L: List[i32]; @cleanup func Close(take self) { return; } } "
            + retainingCallees
            + "func Save(v: i32, take l: List[i32], in storage: Allocator): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } "
            + shape
            + " Eat(take l); return try FA(v); } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let save = functionNamed "Save"
        let eat = (functionNamed "Eat").FunctionId
        let make = (functionNamed "Make").FunctionId
        let hir = Hir.lower bound
        hir |> Hir.verify builtins |> Helpers.get |> ignore

        let isMake (value: HirExpression) =
            match value.Kind with
            | HirCall(target, _, _, _) -> target = make
            | _ -> false

        // Rewrites the `target`-th `Make()` call (pre-order) into `moved`; `seen` counts the calls.
        // A take argument becomes `take l` itself, any other position a transfer of `l`.
        let rewrite (owner: HirExpression, cleanup) target (statements: HirStatement list) =
            let mutable seen = 0

            let next () =
                seen <- seen + 1
                seen - 1 = target

            let rec expression (value: HirExpression) =
                if isMake value then
                    if next () then
                        { owner with
                            Kind = HirTransfer(true, cleanup, owner) }
                    else
                        value
                else
                    let kind =
                        match value.Kind with
                        | HirProduct(typeId, fields) ->
                            HirProduct(typeId, fields |> List.map (fun (field, nested) -> field, expression nested))
                        | HirSumCase(typeId, case, values) -> HirSumCase(typeId, case, List.map expression values)
                        | HirMatch(subject, local, arms, result) ->
                            HirMatch(
                                expression subject,
                                local,
                                arms
                                |> List.map (fun arm ->
                                    { arm with
                                        Value = expression arm.Value }),
                                result
                            )
                        | HirCall(target, typeId, failure, values) ->
                            HirCall(target, typeId, failure, List.map expression values)
                        | HirPass(index, Take, _, _, nested) when isMake nested ->
                            if next () then
                                HirPass(index, Take, true, cleanup, owner)
                            else
                                value.Kind
                        | HirPass(index, mode, retires, passCleanup, nested) ->
                            HirPass(index, mode, retires, passCleanup, expression nested)
                        | HirBinary(left, operator, right) -> HirBinary(expression left, operator, expression right)
                        | HirTransfer(retires, cleanup, nested) -> HirTransfer(retires, cleanup, expression nested)
                        | HirCatch(nested, local, handler, result) ->
                            HirCatch(expression nested, local, expression handler, result)
                        | HirListAdd(flag, receiver, added, typeId, first, second, failure) ->
                            HirListAdd(flag, expression receiver, expression added, typeId, first, second, failure)
                        // A taken capture of a local counts as a `Make()` position.
                        | HirClosedThunk(thunk, captures, typeId, environment) ->
                            HirClosedThunk(
                                thunk,
                                captures
                                |> List.map (fun (field, capture) ->
                                    match capture.Kind with
                                    | HirPass(index, Take, _, _, { Kind = HirLocal _ }) when next () ->
                                        field,
                                        { capture with
                                            Kind = HirPass(index, Take, true, cleanup, owner) }
                                    | _ -> field, capture),
                                typeId,
                                environment
                            )
                        | other -> other

                    { value with Kind = kind }

            let statement =
                function
                | HirLocalDeclaration(local, isMutable, value, range) ->
                    HirLocalDeclaration(local, isMutable, expression value, range)
                | HirAssignment(local, value, range) -> HirAssignment(local, expression value, range)
                | HirFieldAssignment(place, value, range) -> HirFieldAssignment(place, expression value, range)
                | HirExpressionStatement(value, range) -> HirExpressionStatement(expression value, range)
                | HirUse(cleanup, local, cleanupTarget, value, range) ->
                    HirUse(cleanup, local, cleanupTarget, expression value, range)
                | other -> other

            let rewritten = List.map statement statements
            rewritten, seen

        let forge (body: HirBody) =
            // The committing `Eat(take l)` of the second path, at the top level after the `if`.
            let index, moved =
                body.Statements
                |> List.indexed
                |> List.findBack (fun (_, statement) ->
                    match statement with
                    | HirExpressionStatement({ Kind = HirCall(target, _, _, _) }, _) -> target = eat
                    | _ -> false)
                |> fun (index, statement) ->
                    match statement with
                    | HirExpressionStatement({ Kind = HirCall(_,
                                                              _,
                                                              _,
                                                              [ { Kind = HirPass(_, Take, _, cleanup, owner) } ]) },
                                             _) -> index, (owner, cleanup)
                    | _ -> failwith "the second path must commit `l` with Eat(take l)"

            let remaining = body.Statements |> List.removeAt index
            let _, count = rewrite moved -1 remaining

            if count = 0 then
                failwith $"the twin must keep a Make() value on its second path: %A{remaining}"

            let statements, _ = rewrite moved (count - 1) remaining
            { body with Statements = statements }

        // The forgery publishes the binder's set, and also that set plus Committed of a retaining
        // callee the forged path calls: the disposition an IR derivation without the BP-R57 N1 /
        // BP-R58 rules would compute, so the row fails unless the HIR rule itself refuses it.
        let retained =
            [ "Stash"; "Push"; "Hold"; "HoldS" ]
            |> List.filter (fun name -> shape.Contains(name + "("))
            |> List.map (fun name -> Committed (functionNamed name).FunctionId)

        let forgedWith (published: TakeFailureDisposition list -> TakeFailureDisposition list) =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = save.FunctionId then
                            let forgedBody = forge body

                            { forgedBody with
                                TakeFailureDispositions =
                                    forgedBody.TakeFailureDispositions
                                    |> List.map (fun (index, values) -> index, published values) }
                        else
                            body) }

        for forged in
            [ forgedWith id
              forgedWith (fun values -> values @ retained |> List.distinct |> List.sort) ] do
            match Hir.verify builtins forged with
            | Error problem -> Assert.Equal("HIR049 invalid fallible Take disposition", problem)
            | Ok _ ->
                let forgedSave =
                    forged.Bodies |> List.find (fun body -> body.FunctionId = save.FunctionId)

                failwith $"the forged body verified: %A{forgedSave.TakeFailureDispositions} %A{forgedSave.Statements}"

    // FALLIBLE-TAKE-RECLAIM-001 (BB1): the explicit `_ = owner;` discard publishes Reclaimed of the
    // owner's own type beside the other paths' dispositions, the use of an infallible hand-back call
    // publishes the registered cleanup's Discharged, and HIR and MIR re-derive both exactly.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``fallible Take Reclaimed and hand-back use dispositions are published and re-derived``() =
        let source =
            "module Main; enum A { X } struct Plain { L: List[i32]; } "
            + "@must_drop struct Holder { L: List[i32]; func Create(take l: List[i32]): Holder { return Holder { L: take l }; } @cleanup func Close(take self) { return; } } "
            + "func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "func Eat(take l: List[i32]) { return; } "
            + "func Discard(v: i32, take l: List[i32]): i32 fails A { _ = l; return try FA(v); } "
            + "func DiscardStruct(v: i32, take p: Plain): i32 fails A { _ = p; return try FA(v); } "
            + "func Mixed(v: i32, take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } _ = l; return try FA(v); } "
            + "func NoEdge(v: i32, take l: List[i32]): i32 fails A { if v == 0 { _ = l; return 0; } Eat(take l); return try FA(v); } "
            + "func Use(v: i32, take l: List[i32]): i32 fails A { use h = Holder.Create(take l); return try FA(v); } "
            + "func Forward(v: i32, take l: List[i32]): i32 fails A { return try Discard(v, take l); } "
            + "export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let parameterType name index =
            (functionNamed name).Parameters[index].Type

        let eat = (functionNamed "Eat").FunctionId

        let close =
            bound.Module.Functions
            |> List.find (fun function' -> function'.Name = "Close" && function'.IsCleanup)

        let published name =
            (functionNamed name).TakeFailureDispositions
            |> List.map (fun (index, values) -> index, Set.ofList values)

        let expect expected name =
            Assert.Equal<(int * Set<TakeFailureDisposition>) list>(expected, published name)

        let list = parameterType "Discard" 1
        expect [ 1, set [ Reclaimed list ] ] "Discard"
        expect [ 1, set [ Reclaimed(parameterType "DiscardStruct" 1) ] ] "DiscardStruct"
        expect [ 1, set [ Committed eat; Reclaimed list ] ] "Mixed"
        // CO-R76: only the disposition a failure edge follows is published; NoEdge's discard path
        // returns before any edge, so its Reclaimed is not in the fact.
        expect [ 1, set [ Committed eat ] ] "NoEdge"
        expect [ 1, set [ Discharged close.FunctionId ] ] "Use"
        expect [ 1, set [ Reclaimed list ] ] "Forward"

        let hir = bound |> Hir.lower
        hir |> Hir.verify builtins |> Helpers.get |> ignore
        Helpers.codegenReadySource source |> Pipeline.value |> ignore

        // A forged Reclaimed on a body that commits the owner instead, and one naming another type,
        // are refused by the independent HIR derivation (HIR049).
        let forged name (dispositions: TakeFailureDisposition list) =
            let target = (functionNamed name).FunctionId

            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = target then
                            { body with
                                TakeFailureDispositions = [ 1, dispositions ] }
                        else
                            body) }

        for forgery in
            [ forged "Use" [ Reclaimed list ]
              forged "Discard" [ Reclaimed builtins.I32 ]
              forged "Discard" [ Committed eat ] ] do
            Assert.Equal(Error "HIR049 invalid fallible Take disposition", Hir.verify builtins forgery)

    // MIR authenticates an imported Reclaimed disposition (BB1): it must name the parameter's own type,
    // which carries no cleanup obligation, so a MustDrop owner or another type is MIR057.
    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "MIR")>]
    [<InlineData("own", true)>]
    [<InlineData("other", false)>]
    [<InlineData("mustdrop", false)>]
    member _.``MIR authenticates an imported Reclaimed disposition``(shape: string, admitted: bool) =
        let source =
            "module Main; enum A { X } "
            + "@must_drop struct Holder { L: List[i32]; @cleanup func Close(take self) { return; } } "
            + "func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "func Save(v: i32, take l: List[i32]): i32 fails A { _ = l; return try FA(v); } "
            + "func Keep(v: i32, take h: Holder): i32 fails A { use kept = take h; return try FA(v); } "
            + "export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let prototypeName = if shape = "mustdrop" then "Keep" else "Save"
        let prototypeId = (functionNamed prototypeName).FunctionId

        let reclaimedType (prototype: MirFunction) =
            if shape = "other" then
                builtins.I32
            else
                prototype.Parameters[1].Type

        let erased = Helpers.codegenReadySource source |> Pipeline.value

        let forge (body: UncheckedMir) =
            let prototype = body.Functions |> List.find (_.FunctionId >> (=) prototypeId)

            let imported: MirImportedFunction =
                { FunctionId = FunctionId.create 900002
                  Name = "SaveImported"
                  LinkName = "save_imported"
                  Ffi = None
                  UnsafeCallerObligation = false
                  OwnerTypeId = None
                  ConcurrencyPrimitive = None
                  RuntimeLinkRole = None
                  IsCleanup = false
                  HasReceiver = false
                  ParameterRoles = prototype.Parameters |> List.map _.Role
                  ParameterModes = prototype.Parameters |> List.map _.Mode
                  ParameterTypes = prototype.Parameters |> List.map _.Type
                  TakeFailureDispositions = [ 1, [ Reclaimed(reclaimedType prototype) ] ]
                  TakeRetentions = []
                  ResultType = prototype.ResultType
                  FailureType = prototype.FailureType
                  Pure = prototype.Pure
                  NoAlloc = prototype.NoAlloc
                  NonBlocking = prototype.NonBlocking
                  Effects = prototype.Effects
                  Blocking = prototype.Blocking
                  MayPanic = true
                  MayTrap = true
                  Execution = prototype.PublishedExecution
                  AsyncAbiDigest = None
                  Relations = prototype.Relations
                  AccessSummary = prototype.AccessSummary
                  OpaqueAccess = None
                  StatedRelations = false }

            { body with
                ImportedFunctions = imported :: body.ImportedFunctions }

        match Pipeline.tryAdmitUnchecked builtins (forge erased) with
        | Ok _ -> Assert.True(admitted, $"MIR admitted an imported Reclaimed ({shape})")
        // The honest import passes the disposition validation (MIR057); this unchecked admission
        // then stops at its authority gate (MIR064), which follows it.
        | Error problem when admitted -> Assert.StartsWith("MIR064", problem)
        | Error problem -> Assert.Equal("MIR057 invalid fallible Take disposition", problem)

    // Source-free consumers keep BB1's and BB3's verdicts (FALLIBLE-TAKE-RECLAIM-001,
    // GENERIC-PANIC-EDGE-001): a library publishing Reclaimed (`_ = l;`) and the hand-back use's
    // Discharged runs natively from source and from its `.bki` alone, a source-free caller forwarding
    // its owner inherits Reclaimed, an unbounded generic still rejects a MustDrop argument at the call
    // (SEM095) and the `requires T: MustDrop` permission admits it.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-free consumers keep the Reclaimed hand-back and generic MustDrop verdicts``() =
        let prelude =
            "module Main; import Keeper.Api.{A, Save, Use, Pass, PassPermitted}; "
            + "@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } } "
            + "func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return xs; } "
            + "func Outer(v: i32, take l: List[i32]): i32 fails A { return try Save(v, take l); } "

        let consumer =
            prelude
            + "export func Main(in storage: Allocator): i32 { let a = Save(40, Make()) catch { _ => 0, }; let b = Use(1, Make()) catch { _ => 1, }; let c = Outer(1, Make()) catch { _ => 1, }; use cell = PassPermitted(Cell { Value: 0 }); return a + b + c + cell.Value; }"

        let root = Helpers.tempKernelSourcePackage consumer
        let library = Path.Combine(root, "keeper")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "api.buk")

        File.WriteAllText(
            librarySource,
            "module Keeper.Api; export enum A { X } "
            + "export func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } "
            + "export func Save(v: i32, take l: List[i32]): i32 fails A { _ = l; return try FA(v); } "
            + "@must_drop struct Holder { L: List[i32]; func Create(take l: List[i32]): Holder { return Holder { L: take l }; } @cleanup func Close(take self) { return; } } "
            + "export func Use(v: i32, take l: List[i32]): i32 fails A { use h = Holder.Create(take l); return try FA(v); } "
            + "export func Pass[T](take value: T): T { return take value; } "
            + "export func PassPermitted[T](take value: T): T requires T: MustDrop { return take value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"keeper\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "keeper = { path = \"keeper\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compile source =
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (System.Text.Encoding.UTF8.GetBytes(source: string))
                [ StableKey.create "keeper" |> Helpers.get, Path.Combine(output, "keeper.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match
            compile (
                prelude
                + "export func Main(): i32 { use cell = Pass(Cell { Value: 42 }); return cell.Value; }"
            )
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")
        | Error failure -> failwithf "unexpected source-free failure: %A" failure
        | Ok _ -> failwith "a source-free unbounded generic admitted a MustDrop argument"
