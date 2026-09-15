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

type ConstantParameterHeaderTests() =
    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("Tag[20 + 22]")>]
    [<InlineData("Tag[Answer]")>]
    member _.``const generic arguments share normalized nominal identity``(typeName: string) =
        Helpers.bind
            $"module Main; const Answer: usize = 42; struct Tag[const N: usize] {{ i32 Value; }} func Check(Tag[42] value): i32 {{ return value.Value; }} export func Main(): i32 {{ return Check({typeName} {{ Value: 42 }}); }}"
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``const generic function arguments and parameter expressions bind``() =
        Helpers.bind
            "module Main; func Value[const N: usize](): usize { return N + 1; } export func Main(): i32 { if Value[40 + 1]() == 42 { return 42; } return 1; }"
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Wrong: u8 = 42; func Value[const N: usize]() {} export func Main(): i32 { Value[Wrong](); return 42; }")>]
    [<InlineData("func Value[const N: usize](N value) {} export func Main(): i32 { return 42; }")>]
    member _.``const generic arguments reject wrong width and runtime type confusion``(source: string) =
        match Helpers.bind ("module Main; " + source) with
        | Error diagnostics ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM327" || diagnostic.Id = "SEM078")
        | Ok _ -> failwith "invalid constant argument type was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``const parameter headers retain exact usize kind and distinct identity``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let tree = Helpers.parse "module Main; struct Buffer[T, const N: usize] {}"
        Assert.Empty tree.Diagnostics
        let headers, _, diagnostics = DeclarationIndex.declareTypes builtins tree context
        Assert.Empty diagnostics
        let header = Assert.Single headers
        Assert.Equal(ConstKind builtins.USize, header.Parameters[1].Kind)
        Assert.NotEqual(header.TypeId, header.Parameters[1].TypeId)
        Assert.NotEqual(header.Parameters[0].TypeId, header.Parameters[1].TypeId)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const N: i32")>]
    [<InlineData("const N: bool")>]
    [<InlineData("const N: usize, const N: usize")>]
    [<InlineData("N, const N: usize")>]
    member _.``invalid const parameter headers reject before allocating the invalid slot``(parameters: string) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let tree = Helpers.parse $"module Main; struct Buffer[{parameters}] {{}}"
        Assert.Empty tree.Diagnostics
        let _, _, diagnostics = DeclarationIndex.declareTypes builtins tree context
        Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM081")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Read[T](): i32 { let values: [i32; T.Capacity] = [42; 2]; return values[0]; }")>]
    [<InlineData("func Count[T, const N: usize](): usize requires T: Sized { return N; } func Read[T](): usize { return Count[T,T.Capacity](); }")>]
    [<InlineData("const Hidden: usize = T.Capacity; func Read[T](): usize requires T: Sized { return Hidden; }")>]
    member _.``required associated constants need their own declaration evidence``(declaration: string) =
        let source =
            $"module Main; interface Sized {{ const Capacity: usize; }} {declaration} export func Main(): i32 {{ return 42; }}"

        let tree = Helpers.parse source
        Assert.Empty tree.Diagnostics

        match Helpers.bind source with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "unowned constraint evidence authorized a required constant"

type ResourceConstructionTests() =
    [<Fact; Trait("Category", "HIR")>]
    member _.``SmallList Set retains consuming index availability``() =
        let source =
            "module Main; @move_only struct Payload { i32 Value; } func Index(take Payload value): usize { return 0; } func Run(): Payload fails Rejected[Payload,BoundsError] { var items = SmallList[Payload, 1].Create(); let first = Payload { Value: 11 }; let second = Payload { Value: 42 }; return items.Set(Index(take first), take second); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempKernelSourcePackage source
        let output = Path.Combine(root, "out")
        Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get |> ignore

        let packages =
            [ "Buk.Std.Kernel", [ "CapacityError"; "Never"; "Option"; "Rejected"; "Result" ]
              "Buk.Std.Memory", [ "BoundsError" ] ]
            |> List.map (fun (package, names) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let compiled =
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (File.ReadAllBytes(Path.Combine(root, "src", "main.buk")))
                packages
            |> Helpers.get

        let hir = Hir.value compiled.Hir
        let builtins = SemanticContext.builtins compiled.Bound.Context
        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                if body.Name <> "Run" then
                    body
                else
                    let first =
                        body.Statements
                        |> List.choose (function
                            | HirLocalDeclaration(local, _, _, _) -> Some local
                            | _ -> None)
                        |> List.item 1

                    { body with
                        Statements =
                            body.Statements
                            |> List.map (function
                                | HirReturn(local,
                                            ({ Kind = HirSmallListSet(receiver,
                                                                      index,
                                                                      payload,
                                                                      rejected,
                                                                      valueField,
                                                                      errorField,
                                                                      failure) } as value),
                                            origin) ->
                                    match payload.Kind with
                                    | HirPass(position, mode, retires, cleanup, passed) ->
                                        changed <- changed + 1

                                        let payload =
                                            { payload with
                                                Kind =
                                                    HirPass(
                                                        position,
                                                        mode,
                                                        retires,
                                                        cleanup,
                                                        { passed with Kind = HirLocal first }
                                                    ) }

                                        HirReturn(
                                            local,
                                            { value with
                                                Kind =
                                                    HirSmallListSet(
                                                        receiver,
                                                        index,
                                                        payload,
                                                        rejected,
                                                        valueField,
                                                        errorField,
                                                        failure
                                                    ) },
                                            origin
                                        )
                                    | _ -> failwith "expected passed collection payload"
                                | statement -> statement) })

        Assert.Equal(1, changed)

        match Hir.verify builtins { hir with Bodies = bodies } with
        | Error problem -> Assert.Equal("HIR027 use of retired local", problem)
        | Ok _ -> failwith "HIR accepted payload reuse after the index consumed its owner"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``SmallList Set source rejects owner reused after consuming index``() =
        let source =
            "module Main; @move_only struct Payload { i32 Value; } func Index(take Payload value): usize { return 0; } func Run(): Payload fails Rejected[Payload,BoundsError] { var items = SmallList[Payload, 1].Create(); let value = Payload { Value: 42 }; return items.Set(Index(take value), take value); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempKernelSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error problem -> Assert.Contains("SEM117", sprintf "%A" problem)
        | Ok _ -> failwith "consuming index left its owner available"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("", "take ", true); InlineData("@move_only", "take ", false)>]
    [<InlineData("", "", true); InlineData("@move_only", "", true)>]
    member _.``general method receiver preserves proven Copy View adaptation``
        (attribute: string, mode: string, accepted: bool)
        =
        let source =
            $"module Main; {attribute} struct Holder {{ i32 Value; func Consume({mode}self): i32 {{ return self.Value; }} }} func PassView(View[Holder] value): View[Holder] {{ return value; }} func Read(View[Holder] value): i32 {{ return PassView(value).Consume(); }} export func Main(): i32 {{ return 42; }}"

        let context = Helpers.semanticContext ()
        let result = Helpers.bindKernelFixture context source

        if accepted then
            result
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get
            |> ignore
        else
            match result with
            | Ok _ -> failwith "non-Copy View receiver acquired Take authority"
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("return Resource { Value: 42 };", 42); InlineData("fail 21;", 21)>]
    member _.``Take of a Result payload consumes its generated owner``(ending: string, expected: int) =
        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Make(): Resource fails i32 {{ {ending} }} func Consume(take Resource value): i32 {{ let answer = value.Value; value.Close(); return answer; }} export func Main(): i32 {{ return Consume(try attempt Make()) catch {{ error => error, }}; }}"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "Native")>]
    [<InlineData("struct Holder { i32 Value; func Read(self): i32 { return self.Value; } }", "Read()")>]
    [<InlineData("struct Holder { i32 Value; func Echo[T](self, T value): T { return value; } }", "Echo(42)")>]
    [<InlineData("interface Reader { func Read(self): i32; } struct Holder { i32 Value; } conform Holder to Reader { func Read(self): i32 { return self.Value; } }",
                 "Read()")>]
    member _.``general method receiver binds its consuming operand once``(declarations: string, methodCall: string) =
        let source =
            $"module Main; {declarations} func Pass(take Holder value): Holder {{ return take value; }} export func Main(): i32 {{ let holder = Holder {{ Value: 42 }}; return Pass(take holder).{methodCall}; }}"

        let context = Helpers.semanticContext ()
        let bound = Helpers.bindKernelFixture context source |> Helpers.get

        bound
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("fail 42;"); InlineData("panic;")>]
    member _.``general method receiver preserves later argument exit ordering``(ending: string) =
        let source =
            $"module Main; struct Holder {{ i32 Value; func Read(self, i32 later): i32 {{ return 0; }} }} func Pass(take Holder value): Holder {{ return take value; }} func Later(): i32 fails i32 {{ {ending} }} export func Main(): i32 {{ let holder = Holder {{ Value: 7 }}; return Pass(take holder).Read(Later()) catch {{ error => error, }}; }}"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) source with
        | Ok _ -> failwith "owning receiver transfer preceded a later argument exit"
        | Error diagnostics ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``general method receiver keeps its consumed input retired``() =
        let source =
            "module Main; struct Holder { i32 Value; func Read(self): i32 { return self.Value; } } func Pass(take Holder value): Holder { return take value; } export func Main(): i32 { let holder = Holder { Value: 42 }; let result = Pass(take holder).Read(); return holder.Value; }"

        let context = Helpers.semanticContext ()

        match Helpers.bindKernelFixture context source with
        | Ok _ -> failwith "consumed receiver input became available again"
        | Error diagnostics ->
            let retired =
                diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM117")

            let diagnostic = Assert.Single retired

            let expected =
                source
                    .Replace("module Main;", "module Std.Kernel;")
                    .LastIndexOf("holder.Value", StringComparison.Ordinal)

            Assert.Equal(expected, diagnostic.Range.Value.Start)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(false); InlineData(true)>]
    member _.``transfer discovery preserves demand order and stops after the first obligation``(mustDrop: bool) =
        let builtins = Helpers.semanticContext () |> Helpers.builtins
        let origin = TextRange.create 0 0

        let value =
            { Kind = BoundUnitConstant
              Type = builtins.Unit
              Origin = origin }

        let passed =
            { value with
                Kind = BoundPass(0, Take, false, None, value) }

        let transferred =
            { value with
                Kind = BoundTransfer(true, None, value) }

        let aggregate =
            { value with
                Kind = BoundFixedArray [ passed; transferred ] }

        let demands = ResizeArray<string>()

        let found =
            BoundFlow.transferRequirements aggregate
            |> Seq.exists (function
                | BoundFlow.RequiresOwnedStorage _ ->
                    demands.Add "storage"
                    false
                | BoundFlow.RequiresMustDrop _ ->
                    demands.Add "drop"
                    mustDrop
                | BoundFlow.AlwaysTransfers ->
                    demands.Add "transfer"
                    true)

        Assert.True found

        let expected =
            if mustDrop then
                [ "storage"; "drop" ]
            else
                [ "storage"; "drop"; "transfer" ]

        Assert.Equal<string list>(expected, demands |> Seq.toList)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("return Consume(Maybe() catch { .Bad => Maybe(), }, take value) catch { .Bad => Recover(take value), };",
                 true)>]
    [<InlineData("return Consume(Maybe() catch { .Bad => Maybe(), }, take value) catch { .Bad => 42, };", false)>]
    [<InlineData("let outcome: Result[i32,E] = attempt (Maybe() catch { .Bad => Maybe(), }); value.Close(); return 42;",
                 true)>]
    [<InlineData("let outcome: Result[i32,E] = attempt Consume(Maybe(), take value); return 42;", false)>]
    member _.``nested captured edges preserve the caller ownership state``(body: string, admitted: bool) =
        let source =
            $"module Main; enum E {{ Bad }} union Result[T,F] {{ Ok(T), Err(F) }} @must_drop struct R {{ @cleanup func Close(take self) {{ return; }} }} func Maybe(): i32 fails E {{ fail E.Bad; }} func Consume(i32 code, take R value): i32 {{ value.Close(); return code; }} func Recover(take R value): i32 {{ value.Close(); return 42; }} func Run(take R value): i32 {{ {body} }} export func Main(): i32 {{ return 42; }}"

        let context = Helpers.semanticContext ()

        match Helpers.bindKernelFixture context source with
        | Ok bound ->
            Assert.True(admitted)

            bound
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get
            |> ignore
        | Error diagnostics ->
            Assert.False(admitted, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``HIR rejects captured failure that skips its caller owner disposition``(retained: bool) =
        let binding = if retained then "use retained = take incoming;" else ""
        let owner = if retained then "retained" else "incoming"

        let source =
            $"module Main; enum E {{ Bad }} @must_drop struct R {{ @cleanup func Close(take self) {{ return; }} }} func Maybe(): i32 fails E {{ fail E.Bad; }} func Consume(i32 code, take R value): i32 {{ value.Close(); return code; }} func Recover(take R value): i32 {{ value.Close(); return 42; }} func Run(take R incoming): i32 {{ {binding} return Consume(Maybe(), take {owner}) catch {{ .Bad => Recover(take {owner}), }}; }} export func Main(): i32 {{ return 42; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let rec rewrite statement =
            match statement with
            | HirBlock(statements, origin) -> HirBlock(List.map rewrite statements, origin)
            | HirReturn(local, ({ Kind = HirCatch(value, error, handler, result) } as expression), origin) ->
                changed <- true

                let handler =
                    { handler with
                        Kind = HirInt32Constant 42 }

                HirReturn(
                    local,
                    { expression with
                        Kind = HirCatch(value, error, handler, result) },
                    origin
                )
            | other -> other

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements = List.map rewrite body.Statements }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Error problem -> Assert.True(problem.StartsWith("HIR046") || problem.StartsWith("HIR047"), problem)
        | Ok _ -> failwith "captured failure forgot the caller-owned resource"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let values = (Make(), Later());")>]
    [<InlineData("let value = Observe(Make(), Later());")>]
    [<InlineData("let value = Outcome.Pair(Make(), Later());")>]
    member _.``fresh nested storage result requires disposition before later calls``(construction: string) =
        let source =
            $"module Main; struct Wrapper {{ List[i32] Values; }} union Outcome {{ Pair(Wrapper, i32) }} func Make(in: Allocator storage): Wrapper fails AllocError {{ return Wrapper {{ Values: List[i32].Create(1) }}; }} func Later(): i32 {{ return 42; }} func Observe(Wrapper value, i32 code): i32 {{ return code; }} func Run(in: Allocator storage): i32 fails AllocError {{ {construction} return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
        | Ok _ -> failwith "nested storage result crossed later call without disposition"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let values: [List[i32]; 2] = [List[i32].Create(1), List[i32].Create(1)];")>]
    [<InlineData("let values = (List[i32].Create(1), List[i32].Create(1));")>]
    [<InlineData("let values = Pair { First: List[i32].Create(1), Second: List[i32].Create(1) };")>]
    [<InlineData("let values = Pair { First: List[i32].Create(1), Second: panic };")>]
    member _.``fresh storage prefix rejects before a later controlled exit``(construction: string) =
        let source =
            $"module Main; struct Pair {{ List[i32] First; List[i32] Second; }} func Run(in: Allocator storage): i32 fails AllocError {{ {construction} return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
        | Ok _ -> failwith "fresh storage prefix was admitted without disposition"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``HIR rejects fresh storage array prefix independently``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Run(in: Allocator storage): i32 fails AllocError { let first = List[i32].Create(1); let second = List[i32].Create(1); let values: [List[i32]; 2] = [take first, take second]; return 42; } export func Main(): i32 { return 42; }"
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
                        let allocations =
                            body.Statements
                            |> List.choose (function
                                | HirLocalDeclaration(_, _, ({ Kind = HirBoxCreate _ } as value), _) -> Some value
                                | _ -> None)

                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local,
                                                          mutable',
                                                          ({ Kind = HirFixedArray _ } as value),
                                                          origin) when allocations.Length = 2 ->
                                        changed <- true

                                        HirLocalDeclaration(
                                            local,
                                            mutable',
                                            { value with
                                                Kind = HirFixedArray allocations },
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(changed)
        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR rejects observing fresh storage through checked access``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } func Initialize(usize index): i32 { return 42; } func Run(Span[i32] values, in: Allocator storage): i32 fails AllocError { let items = OwnedArray[i32].Create(1, Initialize); let index: usize = 0; let found: Option[View[i32]] = values.GetChecked(index); return 42; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable changed = false

        let forgeFunction (function': MirFunction) =
            let fresh =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.tryPick (function
                    | MirStoreLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) -> Some(local, value)
                    | _ -> None)

            match fresh with
            | None -> function'
            | Some(owner, freshValue) ->
                let instruction =
                    function
                    | MirStoreLocal(local, _) when local = owner -> None
                    | MirStorageReclaim(local, _) when local = owner -> None
                    | MirRetireLocal(local, _) when local = owner -> None
                    | MirStoreLocal(local, ({ Kind = MirBinary(_, MirSpanGetChecked, index) } as value)) ->
                        changed <- true

                        Some(
                            MirStoreLocal(
                                local,
                                { value with
                                    Kind = MirBinary(freshValue, MirListGetChecked, index) }
                            )
                        )
                    | other -> Some other

                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            { block with
                                Instructions = block.Instructions |> List.choose instruction }) }

        let forge (body: UncheckedMir) =
            { body with
                Functions = body.Functions |> List.map forgeFunction }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(changed)

        match result with
        | Error message ->
            // View-source verification may reject before the ownership pass.
            Assert.True(message.StartsWith("MIR046") || message.StartsWith("MIR061"), message)
        | Ok _ -> failwith "checked access was accepted as disposition of a fresh owner"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("branch")>]
    [<InlineData("discard")>]
    [<InlineData("missing")>]
    [<InlineData("duplicate")>]
    [<InlineData("inline-discard")>]
    member _.``MIR rejects fresh resource result abandoned across a branch``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Make(): R [noalloc, no_panic, no_trap] { return R { Value: 1 }; } func Consume(take R owner, i32 code): i32 { owner.Close(); return code; } func Run(bool stop): i32 { if stop { panic; } return Consume(Make(), 42); } export func Main(): i32 { return Run(false); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable changed = false
        let mutable observed = ""

        let forgeFunction (function': MirFunction) =
            let candidate =
                function'.Blocks
                |> List.tryPick (fun first ->
                    match first.Terminator with
                    | Some(MirBranch(condition, panic, skipped)) ->
                        let producer =
                            function'.Blocks
                            |> List.find (fun block -> block.Id = skipped)
                            |> fun block ->
                                match block.Instructions, block.Terminator with
                                | [], Some(MirGoto target) -> target
                                | _ -> skipped

                        function'.Blocks
                        |> List.tryPick (fun second ->
                            match second.Terminator with
                            | Some(MirInvokeNoPanic(target, arguments, consumer)) when
                                second.Id = producer && second.Instructions.IsEmpty
                                ->
                                Some(first.Id, condition, panic, skipped, producer, target, arguments, consumer)
                            | _ -> None)
                    | _ -> None)

            match candidate with
            | None -> function'
            | Some(first, condition, panic, skipped, producer, target, arguments, consumer) ->
                changed <- true

                let rec value (item: MirValue) =
                    let kind =
                        match item.Kind with
                        | MirInvokeSuccess id when id = producer -> MirInvokeSuccess first
                        | MirPass(a, b, c, d, nested) -> MirPass(a, b, c, d, value nested)
                        | MirCall(target, values) -> MirCall(target, List.map value values)
                        | other -> other

                    { item with Kind = kind }

                let blocks =
                    function'.Blocks
                    |> List.filter (fun block -> skipped = producer || block.Id <> skipped)
                    |> List.map (fun block ->
                        let terminator =
                            if block.Id = first then
                                Some(MirInvokeNoPanic(target, arguments, producer))
                            elif block.Id = producer then
                                Some(MirBranch(condition, panic, consumer))
                            else
                                block.Terminator
                                |> Option.map (function
                                    | MirReturn result -> MirReturn(value result)
                                    | other -> other)

                        { block with
                            Terminator = terminator
                            Instructions =
                                block.Instructions
                                |> List.map (function
                                    | MirStoreLocal(local, result) -> MirStoreLocal(local, value result)
                                    | other -> other) })

                if mutation = "branch" then
                    { function' with Blocks = blocks }
                else
                    let rec fresh (item: MirValue) =
                        match item.Kind with
                        | MirInvokeSuccess _ -> Some item
                        | _ -> MirValue.children item |> List.tryPick fresh

                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if block.Id <> consumer then
                                    block
                                else
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (function
                                                | MirStoreLocal(local, call) when (fresh call).IsSome ->
                                                    let empty =
                                                        MirStoreLocal(
                                                            local,
                                                            { Kind = MirInt32Constant 42
                                                              Type = call.Type }
                                                        )

                                                    match mutation with
                                                    | "discard" -> [ MirEvaluate((fresh call).Value); empty ]
                                                    | "missing" -> [ empty ]
                                                    | "inline-discard" ->
                                                        [ MirEvaluate
                                                              { Kind = MirCall(target, arguments)
                                                                Type = (fresh call).Value.Type }
                                                          MirStoreLocal(local, call) ]
                                                    | _ -> [ MirEvaluate call; MirStoreLocal(local, call) ]
                                                | other -> [ other ]) }) }

        let forge (body: UncheckedMir) =
            observed <- sprintf "%A" (body.Functions |> List.map _.Blocks)

            { body with
                Functions = List.map forgeFunction body.Functions }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(changed, observed)

        match result with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "fresh resource escaped"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("missing")>]
    [<InlineData("count")>]
    [<InlineData("iterator")>]
    member _.``MIR requires disposition of storage only construction results``(observation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; func Initialize(usize index): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { var count: usize = 0; let items = OwnedArray[i32].Create(1, Initialize); return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable changed = false

        let forge (body: UncheckedMir) =
            let countLocal =
                body.Functions
                |> List.collect _.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | MirDeclareLocal(local, true, typeId) when typeId = builtins.USize -> Some local
                    | _ -> None)

            let owners =
                body.Functions
                |> List.collect _.Blocks
                |> List.choose (fun block ->
                    match block.Terminator with
                    | Some(MirBoxCreate(_, owner, _, _, _, _)) -> Some owner
                    | _ -> None)
                |> Set.ofList

            let ownerLocals =
                body.Functions
                |> List.collect _.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirDeclareLocal(local, _, typeId) when owners.Contains typeId -> Some local
                    | _ -> None)
                |> Set.ofList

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
                                                | MirStoreLocal(_,
                                                                ({ Kind = MirInvokeSuccess _
                                                                   Type = owner } as value)) when
                                                    owners.Contains owner
                                                    ->
                                                    changed <- true

                                                    if observation = "count" then
                                                        [ MirStoreLocal(
                                                              countLocal,
                                                              { Kind = MirUnary(MirListCount, value)
                                                                Type = builtins.USize }
                                                          ) ]
                                                    elif observation = "iterator" then
                                                        [ MirEvaluate
                                                              { Kind = MirUnary(MirListIntoIter, value)
                                                                Type = value.Type } ]
                                                    else
                                                        []
                                                | MirDeclareLocal(local, _, _)
                                                | MirStoreLocal(local, _)
                                                | MirSnapshotLocal(local, _)
                                                | MirRetireLocal(local, _)
                                                | MirStorageReclaim(local, _) when ownerLocals.Contains local -> []
                                                | other -> [ other ]) }) }) }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(changed)

        match result with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "fresh storage result escaped"

    [<Fact; Trait("Category", "Native")>]
    member _.``materialized resource owner survives nonexiting match``() =
        let source =
            "module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Make(): R [noalloc, no_panic, no_trap] { return R { Value: 1 }; } func Consume(take R owner, i32 code): i32 { owner.Close(); return code; } export func Main(): i32 { use owner = Make(); let code = match false { true => 0, false => 42, }; return Consume(take owner, code); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership before later exiting operand remains rejected``() =
        let source =
            "module Main; enum E { Bad } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Later(): i32 fails E { fail E.Bad; } func Consume(take Resource owner, i32 code): i32 { owner.Close(); return code; } func Run(): i32 fails E { use owner = Resource { Value: 1 }; return Consume(take owner, Later()); } export func Main(): i32 { return 42; }"

        Assert.True(Helpers.bind source |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``initialized prefix panic narrows with concrete interface specialization``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Readable { func Read(): i32; } struct Answer { i32 Value; } conform Answer to Readable { func Read(): i32 { return 42; } } func Initialize[T](usize index): i32 requires T: Readable { return T.Read(); } func Run(in: Allocator storage): i32 fails AllocError { let items = OwnedArray[i32].Create(1, Initialize[Answer]); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let dump = Pipeline.dump ready
        Assert.Contains("initialize-prefix", dump)
        Assert.DoesNotContain("panic bb", dump)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("missing")>]
    [<InlineData("target")>]
    [<InlineData("panic")>]
    [<InlineData("alias")>]
    [<InlineData("capture-type")>]
    [<InlineData("capture-index")>]
    [<InlineData("capture-place")>]
    [<InlineData("result-type")>]
    member _.``MIR rejects forged initialized prefix plans``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; func Initialize(change i32 counter, usize index): i32 { counter = 1; panic; } func Run(in: Allocator storage): i32 fails AllocError { var counter = 0; let items = OwnedArray[i32].Create(3, [change counter] |index| Initialize(change counter, index)); return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get |> ignore
        let mutable changed = false

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirBoxCreate(payload, owner, arguments, success, failure, Some plan) ->
                                                    changed <- true

                                                    let arguments =
                                                        arguments
                                                        |> List.map (fun argument ->
                                                            match argument.Kind with
                                                            | MirCall(target, captures) ->
                                                                { argument with
                                                                    Type =
                                                                        if mutation = "result-type" then
                                                                            builtins.Bool
                                                                        else
                                                                            argument.Type
                                                                    Kind =
                                                                        MirCall(
                                                                            target,
                                                                            captures
                                                                            |> List.map (fun capture ->
                                                                                match capture.Kind with
                                                                                | MirPass(index,
                                                                                          mode,
                                                                                          retires,
                                                                                          cleanup,
                                                                                          nested) ->
                                                                                    let nested =
                                                                                        if
                                                                                            mutation = "capture-type"
                                                                                        then
                                                                                            { Kind =
                                                                                                MirBooleanConstant
                                                                                                    true
                                                                                              Type = builtins.Bool }
                                                                                        elif
                                                                                            mutation = "capture-place"
                                                                                        then
                                                                                            { Kind =
                                                                                                MirInt32Constant 0
                                                                                              Type = builtins.I32 }
                                                                                        else
                                                                                            nested

                                                                                    { capture with
                                                                                        Kind =
                                                                                            MirPass(
                                                                                                (if
                                                                                                     mutation = "capture-index"
                                                                                                 then
                                                                                                     index + 1
                                                                                                 else
                                                                                                     index),
                                                                                                mode,
                                                                                                retires,
                                                                                                cleanup,
                                                                                                nested
                                                                                            ) }
                                                                                | _ -> capture)
                                                                        ) }
                                                            | _ -> argument)

                                                    let plan =
                                                        match mutation with
                                                        | "missing" -> None
                                                        | "target" ->
                                                            Some
                                                                { plan with
                                                                    Initializer = function'.FunctionId }
                                                        | "panic" -> Some { plan with Panic = None }
                                                        | "alias" -> Some { plan with Panic = Some success }
                                                        | _ -> Some plan

                                                    MirBoxCreate(payload, owner, arguments, success, failure, plan)
                                                | other -> other) }) }) }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(changed)
        Assert.True(Result.isError result)

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("type")>]
    [<InlineData("place")>]
    [<InlineData("index")>]
    [<InlineData("immutable")>]
    [<InlineData("take")>]
    [<InlineData("copy")>]
    member _.``HIR authenticates repeatable initializer captures``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func RepeatTaken(take i32 captured, usize index): i32 { return captured; } func Initialize(change i32 counter, usize index): i32 { counter = 1; return 42; } func Run(in: Allocator storage): i32 fails AllocError { var counter = 0; let items = OwnedArray[i32].Create(3, [change counter] |index| Initialize(change counter, index)); return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let takenTarget =
            hir.Bodies |> List.find (fun body -> body.Name = "RepeatTaken") |> _.FunctionId

        let capture (expression: HirExpression) =
            match expression.Kind with
            | HirPass(index, mode, retires, cleanup, nested) ->
                changed <- true

                let value =
                    match mutation with
                    | "type" ->
                        { nested with
                            Kind = HirBooleanConstant true
                            Type = builtins.Bool }
                    | "place" ->
                        { nested with
                            Kind = HirInt32Constant 0 }
                    | _ -> nested

                { expression with
                    Kind =
                        HirPass(
                            (if mutation = "index" then index + 1 else index),
                            (if mutation = "take" || mutation = "copy" then
                                 Take
                             else
                                 mode),
                            (retires || mutation = "take"),
                            cleanup,
                            value
                        ) }
            | _ -> expression

        let rec rewrite statement =
            match statement with
            | HirBlock(statements, origin) -> HirBlock(List.map rewrite statements, origin)
            | HirLocalDeclaration(local,
                                  mutable',
                                  ({ Kind = HirBoxCreate(payload, failure, arguments) } as expression),
                                  origin) ->
                let arguments =
                    arguments
                    |> List.map (fun argument ->
                        match argument.Kind with
                        | HirCall(target, effect, conversion, captures) ->
                            { argument with
                                Kind =
                                    HirCall(
                                        (if mutation = "take" || mutation = "copy" then
                                             takenTarget
                                         else
                                             target),
                                        effect,
                                        conversion,
                                        List.map capture captures
                                    ) }
                        | _ -> argument)

                HirLocalDeclaration(
                    local,
                    mutable',
                    { expression with
                        Kind = HirBoxCreate(payload, failure, arguments) },
                    origin
                )
            | HirLocalDeclaration(local, true, value, origin) when mutation = "immutable" ->
                HirLocalDeclaration(local, false, value, origin)
            | _ -> statement

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements = List.map rewrite body.Statements }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Ok _ when mutation = "copy" -> ()
        | Error message when mutation <> "copy" -> Assert.Contains("HIR041", message)
        | result -> failwithf "unexpected initializer capture admission: %A" result

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``exiting work before ownership transfer preserves its original owner``(fails: bool) =
        let source =
            "module Main; enum E { Bad } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } "
            + "func Earlier(): i32 fails E { "
            + (if fails then "fail E.Bad;" else "return 42;")
            + " } "
            + "func Consume(i32 code, take Resource owner): i32 { owner.Close(); return code; } "
            + "func Run(): i32 fails E { use owner = Resource { Value: 1 }; return Consume(Earlier(), take owner); } export func Main(): i32 { return Run() catch { .Bad => 42, }; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData("[i32; 65537]")>]
    [<InlineData("[Unit; 18446744073709551615]")>]
    [<InlineData("[[Unit; 256]; 257]")>]
    member _.``inline layout rejects hostile logical extents before emission``(arrayType: string) =
        let ready =
            Helpers.codegenReadySource (
                "module Main; func Observe("
                + arrayType
                + " value): i32 { return 42; } export func Main(): i32 { return 42; }"
            )

        match Abi.plan Helpers.target ready with
        | Error message -> Assert.Contains("ABI011", message)
        | Ok _ -> failwith "hostile inline extent reached emission"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``zero size aggregate fields retain logical layout cost``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Zero { [i32; 0] Items; } struct Pair { Zero A; Zero B; } func Observe([Pair; 65536] value): i32 { return 42; } export func Main(): i32 { return 42; }"

        match Abi.plan Helpers.target ready with
        | Error message -> Assert.Contains("ABI011", message)
        | Ok _ -> failwith "zero size aggregate erased logical places"

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData(0)>]
    [<InlineData(65536)>]
    member _.``inline layout accepts admitted logical extent boundary``(extent: int) =
        let ready =
            Helpers.codegenReadySource
                $"module Main; func Observe([i32; {extent}] value): i32 {{ return 42; }} export func Main(): i32 {{ return 42; }}"

        let planned = Abi.plan Helpers.target ready |> Helpers.get
        Assert.True(Abi.verify planned)

    [<Fact; Trait("Category", "Native")>]
    member _.``zero capacity SmallList preserves rejected ownership``() =
        let source =
            "module Main; func Run(): i32 fails Rejected[i32,CapacityError] { var items = SmallList[i32, 0].Create(); if items.Count() != 0 { return 1; } if items.Capacity() != 0 { return 2; } items.Add(42); return 3; } export func Main(): i32 { return Run() catch { failure => failure.Value, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

type SemanticFoundationTests() =
    let program =
        "module Main;\n"
        + "func Compute(i32 limit): i32 {\n"
        + "  var total: i32 = 0; var i = 0;\n"
        + "  while i < limit {\n"
        + "    i = i + 1;\n"
        + "    if i == 2 { continue; }\n"
        + "    total = total + i;\n"
        + "    if total > 10 { break; }\n"
        + "  }\n"
        + "  return total;\n"
        + "}\n"
        + "export func Main(): i32 { let answer = Compute(6); return answer; }\n"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("return Make() catch { _ => Empty(), };", "SEM152")>]
    [<InlineData("return match true { true => Make(), false => Empty(), };", "SEM152")>]
    [<InlineData("if true { let items = Make(); } return Empty();", "SEM151")>]
    member _.``OwnedArray control requires source owner provenance``(body: string, code: string) =
        let source =
            "module Main; func Make(in: Allocator storage): OwnedArray[i32] fails AllocError { let values = List[i32].Create(0); return OwnedArray[i32].FromList(take values); } func Empty(): OwnedArray[i32] { panic; } func Run(in: Allocator storage): OwnedArray[i32] fails AllocError { "
            + body
            + " } export func Main(): i32 { return 42; }"

        match Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ()) with
        | Ok _ -> failwith "owner-valued control unexpectedly admitted"
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``HIR collection rejection fields reject malformed layouts``(set: bool) =
        let source =
            "module Main; enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } struct Invalid { i32 Value; i32 Other; i32 Extra; } "
            + (if set then
                   "func Recover(Rejected[i32,BoundsError] failure): i32 { return failure.Value; } "
               else
                   "func Recover(Rejected[i32,CapacityError] failure) { return; } ")
            + "export func Main(): i32 { var items = SmallList[i32, 1].Create(); "
            + (if set then
                   "return items.Set(0, 42) catch { failure => Recover(failure), };"
               else
                   "items.Add(42) catch { failure => Recover(failure), }; return 42;")
            + " }"

        let root = Helpers.tempKernelSourcePackage source
        let output = Path.Combine(root, "out")
        Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get |> ignore

        let packages =
            [ "Buk.Std.Kernel", [ "CapacityError"; "Never"; "Option"; "Rejected"; "Result" ]
              "Buk.Std.Memory", [ "BoundsError" ] ]
            |> List.map (fun (package, names) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let compiled =
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (File.ReadAllBytes(Path.Combine(root, "src", "main.buk")))
                packages
            |> Helpers.get

        let builtins = SemanticContext.builtins compiled.Bound.Context
        let hir = Hir.value compiled.Hir

        Hir.verify builtins hir |> Helpers.get |> ignore

        let rejected =
            hir.Types |> List.find (fun definition -> definition.Name = "Invalid")

        let fields = rejected.Fields

        let forge (value: HirExpression) =
            match value.Kind with
            | HirCatch(operand, _, _, _) ->
                match operand.Kind with
                | HirSmallListSet(receiver, index, payload, _, valueField, errorField, failure) ->
                    { operand with
                        Kind =
                            HirSmallListSet(receiver, index, payload, rejected.TypeId, valueField, errorField, failure) }
                | HirListAdd(small, receiver, payload, _, valueField, errorField, failure) ->
                    { operand with
                        Kind = HirListAdd(small, receiver, payload, rejected.TypeId, valueField, errorField, failure) }
                | _ -> value
            | _ -> value

        let forgeStatement =
            function
            | HirReturn(local, value, origin) -> HirReturn(local, forge value, origin)
            | HirExpressionStatement(value, origin) -> HirExpressionStatement(forge value, origin)
            | statement -> statement

        for malformed in
            [ []
              [ fields[0] ]
              fields
              List.rev fields
              [ { fields[0] with Type = builtins.Bool }; fields[1] ] ] do
            let forged =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements = body.Statements |> List.map forgeStatement })
                    Types =
                        hir.Types
                        |> List.map (fun definition ->
                            if definition.TypeId = rejected.TypeId then
                                { definition with Fields = malformed }
                            else
                                definition) }

            Assert.Equal(
                Error(
                    if set then
                        "HIR059 invalid collection Set"
                    else
                        "HIR041 invalid List.Add"
                ),
                Hir.verify builtins forged
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``authenticated atomic case roles survive declaration reordering``() =
        let relaxed, acquire, sequential =
            CaseId.create 91, CaseId.create 92, CaseId.create 93

        let roles =
            AtomicSemantics.authenticateCases
                LoadOrderType
                [ "SeqCst", sequential; "Relaxed", relaxed; "Acquire", acquire ]
            |> Option.get

        Assert.Equal(AtomicOrderRole AtomicRelaxed, roles[relaxed])
        Assert.Equal(AtomicOrderRole AtomicAcquire, roles[acquire])
        Assert.Equal(AtomicOrderRole AtomicSequentiallyConsistent, roles[sequential])

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``structural tuples infer project fields pattern-match and execute natively``() =
        let source =
            "module Main; func First[T](take (T, i32) pair): T { return match pair { (value, _) => value, }; } export func Main(): i32 { let pair = (40, 2); return First(take pair) + 2; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("let", "");
      InlineData("var", "left = left + 1; right = right - 1; if left != 21 or right != 21 { return 0; }");
      Trait("Category", "SemanticCore");
      Trait("Category", "HIR")>]
    member _.``Copy tuple bindings preserve source reuse and reject forged retirement``(kind: string, mutate: string) =
        let source =
            $"module Main; export func Main(): i32 {{ let pair = (20, 22); {kind} (left, right) = pair; {mutate} let (again, last) = pair; if again != 20 or last != 22 {{ return 0; }} return left + right; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.collect (fun statement ->
                                    match statement with
                                    | HirLocalDeclaration(local, _, value, origin) when changed = 0 ->
                                        changed <- changed + 1

                                        [ statement
                                          HirExpressionStatement(
                                              { Kind =
                                                  HirTransfer(
                                                      true,
                                                      None,
                                                      { Kind = HirLocal local
                                                        Type = value.Type
                                                        Origin = origin }
                                                  )
                                                Type = value.Type
                                                Origin = origin },
                                              origin
                                          ) ]
                                    | _ -> [ statement ]) }) }

        Assert.Equal(1, changed)
        Assert.Equal(Error "HIR048 invalid storage transfer placement", Hir.verify builtins forged)
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``tuple ownership follows its elements``() =
        let source =
            "module Main; @must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Drain(take Token token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Consume(take (Token, i32) pair): i32 { return match pair { (token, value) => Drain(take token) + value, }; } export func Main(): i32 { return Consume(take (Token { Value: 40 }, 2)); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``interface typed lexical using selects one nominal stateful provider``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct Stateful { i32 Value; func Read(self): i32 { return self.Value; } } conform Stateful to Reader; func Through(using Reader reader): i32 { return reader.Read(); } func Forward(using Stateful provider): i32 { return Through(); } export func Main(): i32 { let provider = Stateful { Value: 42 }; return Forward(provider: provider); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic interface typed using is lexical deterministic and explicitly overridable``() =
        let source =
            "module Main; interface Consumer[T] { func Consume(take T value); } struct Stateful { i32 Base; } conform Stateful to Consumer[i32] { func Consume(take i32 value) { return; } } func Through(using Consumer[i32] consumer): i32 { return 42; } func Echo[T](T value, using Consumer[i32] consumer): T { return value; } func Forward(using Stateful first, using Stateful second): i32 { return Through(consumer: second) + Echo[i32](0, consumer: second); } export func Main(): i32 { let first = Stateful { Base: 1 }; let second = Stateful { Base: 40 }; return Forward(first: first, second: second); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for rejected in
            [ "module Main; interface Reader { func Read(self): i32; } struct Stateful { i32 Value; func Read(self): i32 { return self.Value; } } conform Stateful to Reader; func Through(using Reader reader): i32 { return reader.Read(); } export func Main(): i32 { return Through(); }"
              "module Main; interface Reader { func Read(self): i32; } struct Stateful { i32 Value; func Read(self): i32 { return self.Value; } } conform Stateful to Reader; func Through(using Reader reader): i32 { return reader.Read(); } func Ambiguous(using Stateful first, using Stateful second): i32 { return Through(); } export func Main(): i32 { return 42; }"
              "module Main; interface Reader { func Read(self): i32; } struct Left { i32 Value; func Read(self): i32 { return self.Value; } } struct Right { i32 Value; func Read(self): i32 { return self.Value; } } conform Left to Reader; conform Right to Reader; func Through(using Reader reader): i32 { return reader.Read(); } func Ambiguous(using Left left, using Right right): i32 { return Through[Left](); } export func Main(): i32 { return 42; }"
              "module Main; func Hidden[__buk_using_0](__buk_using_0 value): __buk_using_0 { return value; } export func Main(): i32 { return 42; }" ] do
            let rejectedRoot = Helpers.tempSourcePackage rejected

            Assert.True(
                Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out"))
                |> Result.isError
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``default noop capability is nominal obligation checked and lexically subordinate``() =
        let defaulted =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } func Through[T](take T value, using Cleanup[T] cleanup): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { return Through[i32](42); }"

        let defaultedRoot = Helpers.tempSourcePackage defaulted

        let artifact =
            Service.build (Path.Combine(defaultedRoot, "buk.toml")) (Path.Combine(defaultedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let explicit =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Stateful { i32 Value; } conform Stateful to Cleanup[Resource] { func Cleanup(take Resource value) [noalloc, no_panic, no_trap] { value.Close(); return; } } func Through(take Resource value, using Cleanup[Resource] cleanup): i32 { cleanup.Cleanup(take value); return 42; } func Forward(using Stateful provider): i32 { return Through(take Resource { Value: provider.Value }); } export func Main(): i32 { let provider = Stateful { Value: 7 }; return Forward(provider: provider); }"

        let explicitRoot = Helpers.tempSourcePackage explicit

        let explicitArtifact =
            Service.build (Path.Combine(explicitRoot, "buk.toml")) (Path.Combine(explicitRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run explicitArtifact.ExecutablePath)

        for rejected in
            [ "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Through(take Resource value, using Cleanup[Resource] cleanup): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { return Through(take Resource { Value: 1 }); }"
              "module Main; interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } func Through(take i32 value, using Cleanup[i32] cleanup): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { return Through(1); }" ] do
            let rejectedRoot = Helpers.tempSourcePackage rejected

            match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
            | other -> failwithf "expected SEM144, found %A" other

        for malformed in
            [ "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value); } export func Main(): i32 { return 42; }"
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } conform Unit to Cleanup[i32]; export func Main(): i32 { return 42; }" ] do
            let malformedRoot = Helpers.tempSourcePackage malformed

            match Service.build (Path.Combine(malformedRoot, "buk.toml")) (Path.Combine(malformedRoot, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM315")
            | other -> failwithf "expected SEM315, found %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``default noop rejects storage and reference-count obligations``() =
        let prefix =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } "

        for owner in
            [ "Box[i32]"
              "List[i32]"
              "OwnedArray[i32]"
              "Shared[i32]"
              "Weak[i32]"
              "[Box[i32]; 1]"
              "[List[i32]; 1]"
              "[OwnedArray[i32]; 1]"
              "[Shared[i32]; 1]" ] do
            let source =
                prefix
                + $"func Bad(take {owner} value, using Cleanup[{owner}] cleanup): i32 {{ cleanup.Cleanup(take value); return 42; }} func Probe(take {owner} value): i32 {{ return Bad(take value); }} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
            | Ok _ -> failwith $"{owner} reached a no-op consuming provider"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``copy-only diamond cleanup classification is bounded``() =
        let wrappers =
            [ yield "struct Leaf { i32 Value; }"
              for index in 1..28 do
                  yield $"struct Node{index} {{ Node{index - 1} Left; Node{index - 1} Right; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let source =
            $"module Main; {wrappers} func Echo(Node28 value): Node28 {{ return value; }} func Drop(take Node28 value) {{ return; }} export func Main(): i32 {{ return 42; }}"

        Helpers.codegenReadySource source |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``array-bearing diamond owner paths have a finite work bound``() =
        let wrappers =
            [ yield "struct Leaf { OwnedArray[i32] Value; }"
              for index in 1..28 do
                  yield $"struct Node{index} {{ Node{index - 1} Left; Node{index - 1} Right; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            Helpers.parse
                $"module Main; {wrappers} func Drop(take Node28 value) {{ return; }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady

        match result with
        | Error message -> Assert.StartsWith("MIR061 stable owner paths exceed the bounded work limit", message)
        | Ok _ -> failwith "array-bearing diamond enumerated beyond the owner-path budget"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``crossing facts solve recursive owned type fixed points``() =
        let scalar = TypeId.create 1000
        let node = TypeId.create 1001
        let nodeBox = TypeId.create 1002
        let left = TypeId.create 1003
        let right = TypeId.create 1004
        let leftBox = TypeId.create 1005
        let rightBox = TypeId.create 1006
        let visits = System.Collections.Generic.Dictionary<TypeId, int>()

        let facts =
            Concurrency.crossingFacts ((=) scalar) (fun value ->
                visits[value] <-
                    match visits.TryGetValue value with
                    | true, count -> count + 1
                    | false, _ -> 1

                match value with
                | value when value = node -> Some(CrossingAggregate(false, false, [ nodeBox ]))
                | value when value = nodeBox -> Some(CrossingPayload(false, false, node))
                | value when value = left -> Some(CrossingAggregate(false, false, [ rightBox ]))
                | value when value = rightBox -> Some(CrossingPayload(false, false, right))
                | value when value = right -> Some(CrossingAggregate(false, false, [ leftBox ]))
                | value when value = leftBox -> Some(CrossingPayload(false, false, left))
                | _ -> None)

        for typeId in [ node; nodeBox; left; right; leftBox; rightBox ] do
            Assert.Contains(SendRequired, facts typeId)
            Assert.Contains(ShareRequired, facts typeId)
            Assert.DoesNotContain(SyncRequired, facts typeId)

        for _ in 1..1024 do
            facts node |> ignore
            facts left |> ignore

        Assert.All(visits.Values, fun count -> Assert.Equal(1, count))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``failed crossing discovery leaves no partial cache``() =
        let state = Concurrency.createCrossingState ()
        let mutable ready = false
        let visits = System.Collections.Generic.Dictionary<string, int>()

        let resolve name =
            visits[name] <-
                match visits.TryGetValue name with
                | true, count -> count + 1
                | false, _ -> 1

            match name with
            | "root" -> Ok(Some(CrossingAggregate(false, false, [ "cached"; "child" ])))
            | "child" when not ready -> Error "unfinished declaration"
            | "child" -> Ok(Some(CrossingNone(true, false)))
            | _ -> Ok(Some(CrossingAggregate(false, false, [])))

        let facts = Concurrency.queryCrossingFacts state (fun _ -> false) resolve

        facts "cached" |> Helpers.get |> ignore

        for _ in 1..16400 do
            Assert.Equal(Error "unfinished declaration", facts "root")

        ready <- true
        let completed = facts "root" |> Helpers.get
        Assert.Contains(NoSendRequired, completed)
        Assert.DoesNotContain(SendRequired, completed)
        Assert.Equal<Set<CrossingFact>>(completed, facts "root" |> Helpers.get)
        Assert.Equal(1, visits["cached"])
        Assert.Equal(16401, visits["root"])
        Assert.Equal(16401, visits["child"])

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``nested crossing queries can commit shared staged shapes``() =
        let state = Concurrency.createCrossingState ()

        let rec resolve name : Result<CrossingShape<string> option, string> =
            match name with
            | "root" -> Ok(Some(CrossingAggregate(false, false, [ "shared"; "trigger" ])))
            | "trigger" ->
                Concurrency.queryCrossingFacts state (fun _ -> false) resolve "shared"
                |> Result.map (fun _ -> Some(CrossingAggregate(false, false, [])))
            | _ -> Ok(Some(CrossingNone(true, false)))

        let facts = Concurrency.queryCrossingFacts state (fun _ -> false) resolve
        let completed = facts "root" |> Helpers.get
        Assert.Contains(NoSendRequired, completed)
        Assert.DoesNotContain(SendRequired, completed)
        Assert.Equal<Set<CrossingFact>>(completed, facts "root" |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``nested crossing queries preserve the cumulative node limit``() =
        let state = Concurrency.createCrossingState ()

        let rec resolve value : Result<CrossingShape<int> option, string> =
            match value with
            | -1 ->
                Concurrency.queryCrossingFacts state (fun _ -> false) resolve 0
                |> Result.map (fun _ -> Some(CrossingAggregate(false, false, [])))
            | 0 -> Ok(Some(CrossingAggregate(false, false, [ 1..16383 ])))
            | _ -> Ok(Some(CrossingAggregate(false, false, [])))

        let facts = Concurrency.queryCrossingFacts state (fun _ -> false) resolve

        let error =
            Assert.Throws<System.InvalidOperationException>(fun () -> facts -1 |> ignore)

        Assert.Contains("node budget", error.Message)
        Assert.Contains(SendRequired, facts 0 |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``completed containment shares repeated suffix work``() =
        let mutable work = 0L

        let charge () =
            work <- work + 1L

            if work > 1048576L then
                invalidOp "containment work exceeded"

        let cached = System.Collections.Generic.Dictionary<int, bool>()

        let tryCached node =
            match cached.TryGetValue node with
            | true, result -> Some result
            | _ -> None

        for root in 1..1500 do
            let result, completed =
                SemanticTypeGraph.containsWithWork
                    charge
                    tryCached
                    (fun node -> if node = 0 then [] else [ node - 1 ])
                    0
                    root

            for node, value in completed do
                cached[node] <- value

            Assert.True result

        Assert.True(work < 15000L)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``completed containment caches only finished cycle results``() =
        let children =
            function
            | 0 -> [ 1; 4 ]
            | 1 -> [ 0; 2 ]
            | 2 -> [ 3 ]
            | 4 -> [ 5 ]
            | 5 -> [ 4 ]
            | _ -> []

        let result, completed =
            SemanticTypeGraph.containsWithWork ignore (fun _ -> None) children 3 0

        let values = Map.ofList completed
        Assert.True result

        for node in [ 0; 1; 2; 3 ] do
            Assert.True values[node]

        for node in [ 4; 5 ] do
            Assert.False values[node]

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``semantic containment fails deterministically at its cumulative work ceiling``() =
        let nodes = [ 0..2047 ]

        let contains =
            SemanticTypeGraph.containment nodes (fun node -> if node = 0 then [] else [ node - 1 ])
            |> SemanticTypeGraph.contains

        Assert.True(contains 0 2047)

        let problem =
            Assert.Throws<InvalidOperationException>(fun () ->
                for needle in 1..1024 do
                    contains needle 2047 |> ignore)

        Assert.Equal("BND001 semantic type containment exceeds the admitted work budget", problem.Message)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``value cycle classification includes mutual cycles and their wrappers``() =
        let source =
            "module Main; struct A { B Value; } struct B { A Value; } struct Outer { A Value; } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.Equal(
                3,
                diagnostics
                |> List.filter (fun diagnostic -> diagnostic.Id = "SEM044")
                |> List.length
            )
        | Ok _ -> failwith "mutual recursive value layouts were admitted"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``default noop substitutes generic and structural payload shapes``() =
        let prefix =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } struct Pair[T] { T Value; } func Through[T](take T value, using Cleanup[T] cleanup): i32 { cleanup.Cleanup(take value); return 42; } "

        let admitted =
            prefix
            + "func PairProbe(take Pair[i32] value): i32 { return Through[Pair[i32]](take value); } func TupleProbe(take (i32, bool) value): i32 { return Through(take value); } func ViewProbe(take View[i32] value): i32 { return Through[View[i32]](take value); } func SpanProbe(take Span[i32] value): i32 { return Through[Span[i32]](take value); } func AtomicProbe(take Atomic[i32] value): i32 { return Through[Atomic[i32]](take value); } func ArrayProbe(take [i32; 1] value): i32 { return Through[[i32; 1]](take value); } func EmptyOwnerArrayProbe(take [Box[i32]; 0] value): i32 { return Through[[Box[i32]; 0]](take value); } export func Main(): i32 { return 42; }"

        match Helpers.bind admitted with
        | Ok _ -> ()
        | Error diagnostics -> failwithf "obligation-free structural payload was rejected: %A" diagnostics

        for rejected in
            [ prefix
              + "func Bad(take Pair[Box[i32]] value): i32 { return Through[Pair[Box[i32]]](take value); } export func Main(): i32 { return 42; }"
              prefix
              + "func BadArray(take [Box[i32]; 1] value): i32 { return Through[[Box[i32]; 1]](take value); } export func Main(): i32 { return 42; }" ] do
            match Helpers.bind rejected with
            | Error diagnostics ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144" || diagnostic.Id = "SEM150")
            | Ok _ -> failwith "structural substitution erased a Box ownership obligation"

    [<Fact;
      Trait("Category", "SemanticCore");
      Trait("Category", "Architecture");
      HostileTestId("SEM-PRIM-SCALAR-AUTH");
      HostileTestId("SEM-PROTOCOL-LOOKALIKE");
      PrimitiveFamilyEvidence("semantic-support-types", "ordinary-lookalike-denial", "SEM-PRIM-SCALAR-AUTH");
      PrimitiveFamilyEvidence("atomic-support-types", "ordinary-lookalike-denial", "SEM-PRIM-SCALAR-AUTH");
      PrimitiveFamilyEvidence("protocols", "ordinary-lookalike-denial", "SEM-PROTOCOL-LOOKALIKE")>]
    member _.``ordinary lookalike support types never acquire compiler semantics``() =
        let hostile =
            [ "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } export func Main(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => Ignore(), }; return 0; }",
              "SEM206"
              "module Main; enum LoadOrder { Relaxed, Acquire, SeqCst } export func Main(): i32 { let value = Atomic[i32].Create(42); return value.Load(LoadOrder.SeqCst); }",
              "SEM302"
              "module Main; interface From[S] { func From(take S value): Self; } export func Main(): i32 { return 42; }",
              "SEM108" ]

        for source, expected in hostile do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
            | Ok _ -> failwith $"ordinary lookalike reached {expected} semantics"

        let renderType identity =
            let shape = AuthenticatedTypeIdentity.shape identity

            let name =
                AuthenticatedTypeIdentity.stableKey identity |> _.Split('/') |> Array.last

            let genericParameters =
                match shape.GenericParameters with
                | [] -> ""
                | values -> "[" + String.concat "," values + "]"

            let typeAt index = shape.GenericParameters[index]

            let fields =
                shape.Fields
                |> List.map (fun (field, index) -> $"{typeAt index} {field};")
                |> String.concat " "

            let cases =
                shape.Cases
                |> List.map (fun (caseName, indices) ->
                    match indices with
                    | [] -> caseName
                    | values -> caseName + "(" + (values |> List.map typeAt |> String.concat ",") + ")")
                |> String.concat ", "

            match shape.Kind with
            | AuthenticatedStruct -> $"struct {name}{genericParameters} {{ {fields} }}"
            | AuthenticatedUnion -> $"union {name}{genericParameters} {{ {cases} }}"
            | AuthenticatedEnum -> $"enum {name} {{ {cases} }}"

        for identity in AuthenticatedTypeIdentity.all do
            let source =
                $"module Main; {renderType identity} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error _ -> ()
            | Ok program -> Assert.False(program.Module.AuthenticatedTypes.ContainsKey identity)

        let protocolLookalikes =
            [ "Allocator", "interface Allocator { func Allocate(self): i32; }"
              "Iterator", "interface Iterator { func Next(change self): i32; }"
              "From", "interface From[S] { func From(take S value): Self; }"
              "TryFrom", "interface TryFrom[S] { func TryFrom(S value): Self; }"
              "Eq", "interface Eq { func Equals(self, Self other): bool [pure, noalloc]; }"
              "Ord",
              "enum Ordering { Less, Equal, Greater } interface Eq { func Equals(self, Self other): bool [pure, noalloc]; } interface Ord requires Self: Eq { func Compare(self, Self other): Ordering [pure, noalloc]; }"
              "Result", "interface Result { func Value(self): i32; }"
              "Never", "interface Never { func Value(self): i32; }"
              "Rejected", "interface Rejected { func Value(self): i32; }"
              "Option", "interface Option { func Value(self): i32; }"
              "Discharge",
              "@default_noop interface Discharge[T] { func Discharge(take T value) [noalloc, no_panic, no_trap]; }" ]
            |> Map.ofList

        let protocolNames =
            [ yield! BuiltinProtocolIdentity.all |> List.map snd
              yield!
                  AuthenticatedProtocolIdentity.all
                  |> List.map (AuthenticatedProtocolIdentity.stableKey >> _.Split('/') >> Array.last) ]

        for name in protocolNames do
            let declaration = protocolLookalikes[name]
            let source = $"module Main; {declaration} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error _ -> ()
            | Ok program -> Assert.Empty program.Module.AuthenticatedProtocols

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic lexical conformance matches nested callable contracts exactly``() =
        let positive =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped noalloc no_panic no_trap func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take Work[T,T] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } func Through[T](take Work[T,T] value, using Cleanup[Work[T,T]] cleanup): i32 { cleanup.Cleanup(take value); return 42; } func Forward[T](take Work[T,T] value, using Provider provider): i32 { return Through[T](take value); } export func Main(): i32 { let provider = Provider.Value; let work: Work[i32,i32] = || 1; return Forward[i32](take work, provider: provider); }"

        positive |> Helpers.bind |> Helpers.get |> ignore

        let rejected =
            [ "repeated generic consistency",
              // One conformance parameter appearing twice must resolve to one identity.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped noalloc no_panic no_trap func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take Work[T,T] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } func Through(take Work[i32,bool] value, using Cleanup[Work[i32,bool]] cleanup): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take Work[i32,bool] value, using Provider provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }"
              "result/failure mismatch",
              // Fixed result/failure members are part of the callable identity.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped noalloc no_panic no_trap func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,i32]] { func Cleanup(take Work[T,i32] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } func Through(take Work[bool,bool] value, using Cleanup[Work[bool,bool]] cleanup): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take Work[bool,bool] value, using Provider provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }"
              "callable invocation mode mismatch",
              // Invocation authority cannot be widened while selecting a provider.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type TakeWork[T] = scoped noalloc no_panic no_trap func take(): T; type LookWork[T] = scoped noalloc no_panic no_trap func(): T; enum Provider { Value } conform[T] Provider to Cleanup[TakeWork[T]] { func Cleanup(take TakeWork[T] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } func Through(take LookWork[i32] value, using Cleanup[LookWork[i32]] cleanup): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take LookWork[i32] value, using Provider provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }"
              "callable execution mismatch",
              // Direct and Suspending callable ceilings are distinct conformance evidence.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type DirectWork[T] = scoped noalloc no_panic no_trap func take(): T; type SuspendsWork[T] = scoped noalloc no_panic no_trap func take(): T suspends; enum Provider { Value } conform[T] Provider to Cleanup[DirectWork[T]] { func Cleanup(take DirectWork[T] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } func Through(take SuspendsWork[i32] value, using Cleanup[SuspendsWork[i32]] cleanup): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take SuspendsWork[i32] value, using Provider provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }" ]

        for name, source in rejected do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Equal("SEM144", diagnostics.Head.Id)
            | Ok _ -> failwithf "%s reached the ownership-bearing default" name

        let ownedDefault =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } type Work = scoped noalloc no_panic no_trap func take(): i32; func Through(take Work value, using Cleanup[Work] cleanup): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { use resource = Resource { Value: 1 }; let work: Work = [take resource] || resource.Value; return Through(take work); }"

        match Helpers.bind ownedDefault with
        | Error diagnostics -> Assert.Equal("SEM144", diagnostics.Head.Id)
        | Ok _ -> failwith "an owned callable environment reached the default-noop provider"

        let storedDefaults =
            [ "capture-free", "let work: Work = || 1; return Through(take work);"
              "Look-only", "let value = 1; let work: Work = [value] || value; return Through(take work);"
              "Copy Take", "let value = 1; let work: Work = [take value] || value; return Through(take work);" ]

        for name, body in storedDefaults do
            let source =
                "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func take(): i32; func Through(take Work value, using Cleanup[Work] cleanup): i32 { cleanup.Cleanup(take value); return 42; } func Stored(): i32 { "
                + body
                + " } export func Main(): i32 { return Stored(); }"

            match Helpers.bind source with
            | Ok _ -> ()
            | Error diagnostics -> failwithf "%s stored callable lost exact no-op evidence: %A" name diagnostics

        let overlapping =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take Work[T,T] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } conform[U] Provider to Cleanup[Work[i32,U]] { func Cleanup(take Work[i32,U] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } export func Main(): i32 { return 42; }"

        match Helpers.bind overlapping with
        | Error diagnostics -> Assert.Equal<string list>([ "SEM294"; "SEM294" ], diagnostics |> List.map _.Id)
        | Ok _ -> failwith "structurally overlapping callable conformances reached coherence"

        let recursivelyDisjoint =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take Work[T,T] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } conform[U] Provider to Cleanup[Work[U,[U; 1]]] { func Cleanup(take Work[U,[U; 1]] value) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } export func Main(): i32 { return 42; }"

        recursivelyDisjoint |> Helpers.bind |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Projection")>]
    member _.``generic nested callable conformance is equal source free``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-generic-conformance-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            // Keep this projection-parity fixture Direct so its provider can consume the scoped value
            // immediately; suspending owned-callable disposal is exercised by the RuntimeHost lanes.
            File.WriteAllText(
                Path.Combine(library, "src", "cleanup.buk"),
                "module Generic.Cleanup; @default_noop export interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } export type Work[T] = scoped noalloc no_panic no_trap func take(): T; export enum Provider { Value } conform[T] Provider to Cleanup[Work[T]] { func Cleanup(take Work[T] value) [noalloc, no_panic, no_trap] { value(); return; } } export func Through[T](take Work[T] value, using Cleanup[Work[T]] cleanup): i32 { cleanup.Cleanup(take value); return 42; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"generic-conformance\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Generic.Cleanup.{Provider,Through}; export func Main(): i32 { let provider = Provider.Value; return Through[i32](|| 1, cleanup: provider); }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"generic-conformance-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ngeneric-conformance = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``default noop callable evidence is exact owned environment evidence``() =
        let prefix =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func take(): i32; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Consume(take Resource resource): i32 [noalloc, no_panic, no_trap] { resource.Close(); return 1; } func Invoke(take Work work, using Cleanup[Work] cleanup): i32 { cleanup.Cleanup(take work); return 42; } "

        let captureFreeRoot =
            Helpers.tempSourcePackage (prefix + "export func Main(): i32 { return Invoke(|| 1); }")

        let captureFree =
            Service.build (Path.Combine(captureFreeRoot, "buk.toml")) (Path.Combine(captureFreeRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run captureFree.ExecutablePath)

        let captureFreeAliasRoot =
            Helpers.tempSourcePackage (
                prefix
                + "export func Main(): i32 { let first: Work = || 1; let second: Work = first; return Invoke(take second); }"
            )

        let captureFreeAlias =
            Service.build (Path.Combine(captureFreeAliasRoot, "buk.toml")) (Path.Combine(captureFreeAliasRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run captureFreeAlias.ExecutablePath)

        let lookCapturedRoot =
            Helpers.tempSourcePackage (
                prefix
                + "func Look(take Resource resource): i32 { let answer = Invoke([resource] || resource.Value); resource.Close(); return answer; } export func Main(): i32 { return Look(take Resource { Value: 1 }); }"
            )

        let lookCaptured =
            Service.build (Path.Combine(lookCapturedRoot, "buk.toml")) (Path.Combine(lookCapturedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run lookCaptured.ExecutablePath)

        let explicitRoot =
            Helpers.tempSourcePackage (
                prefix
                + "enum Stateful { Value } conform Stateful to Cleanup[Work] { func Cleanup(take Work value) [noalloc, no_panic, no_trap] { let ignored = value(); return; } } func Owned(take Resource resource, using Stateful provider) { let ignored = Invoke([take resource] || Consume(take resource)); return; } export func Main(): i32 { let provider = Stateful.Value; Owned(take Resource { Value: 1 }, provider: provider); return 42; }"
            )

        let explicit =
            Service.build (Path.Combine(explicitRoot, "buk.toml")) (Path.Combine(explicitRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run explicit.ExecutablePath)

        let freeThenOwned =
            prefix
            + "func Free(): i32 { return Invoke(|| 1); } func Owned(take Resource resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } export func Main(): i32 { return Free(); }"

        let ownedThenFree =
            prefix
            + "func Owned(take Resource resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } func Free(): i32 { return Invoke(|| 1); } export func Main(): i32 { return Free(); }"

        let ownedAlias =
            prefix
            + "func Owned(take Resource resource): i32 { let first: Work = [take resource] || Consume(take resource); let second: Work = first; return Invoke(take second); } export func Main(): i32 { return Owned(take Resource { Value: 1 }); }"

        for rejected in [ freeThenOwned; ownedThenFree; ownedAlias ] do
            let rejectedRoot = Helpers.tempSourcePackage rejected

            match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
            | other -> failwithf "expected capture-bearing SEM144, found %A" other

        let doubleTakeRoot =
            Helpers.tempSourcePackage (
                prefix
                + "export func Main(): i32 { use resource = Resource { Value: 1 }; let work: Work = [take resource] || Consume(take resource); resource.Close(); let ignored = work(); return 42; }"
            )

        match Service.build (Path.Combine(doubleTakeRoot, "buk.toml")) (Path.Combine(doubleTakeRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | other -> failwithf "expected use-after-capture rejection, found %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``functions locals calls and control cross HIR and MIR``() =
        let root = Helpers.tempSourcePackage program
        let manifest = Path.Combine(root, "buk.toml")
        let hir = Service.emitHir manifest |> Helpers.get
        let mir = Service.emitMir manifest |> Helpers.get
        Assert.Contains("call func#", hir)
        Assert.Contains("local#", hir)
        Assert.Contains("branch", mir)
        Assert.Contains("goto", mir)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``functions locals calls and control execute natively``() =
        let root = Helpers.tempSourcePackage program

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(13, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer runs lexical actions in reverse order on scope and loop exits``() =
        let source =
            "module Main; export func Main(): i32 { var marker = false; var lifo = false; { defer { lifo = marker; } defer { marker = true; } } var continued = false; var broken = false; var i = 0; while i < 3 { i = i + 1; defer { continued = true; } if i == 1 { continue; } defer { broken = true; } break; } if lifo { if continued { if broken { return 42; } } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``general defer thunks execute calls conditionals and LIFO natively``() =
        let source =
            "module Main; func Set(change i32 value) [noalloc, no_panic, no_trap] { value = 42; return; } export func Main(): i32 { var value = 0; { defer { if true { Set(change value); } } defer { value = 20; } } return value; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export func Main(): i32 { defer { } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { return; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { panic; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { trap; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { var value = 1; defer { value = value / 1; } return 42; }")>]
    [<InlineData("module Main; union E { Bad } export func Main(): i32 { defer { fail E.Bad; } return 42; }")>]
    member _.``defer rejects empty control-transfer and effectful actions``(source: string) =
        Assert.True(Helpers.bind source |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer admits general safe actions and pins captures``() =
        let source =
            "module Main; func Value(): i32 { return 1; } export func Main(): i32 { var value = 0; defer { value = Value(); } return value; }"

        Helpers.bind source |> Helpers.get |> ignore

        let retirement =
            "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } let ignored = Consume(take source); return output + ignored; }"

        match Helpers.bind retirement with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM155")
        | Ok _ -> failwith "active defer local was retired"

        let deferredReinitialization =
            "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 1; let ignored = Consume(take value); defer { value = 2; } return value + ignored; }"

        match Helpers.bind deferredReinitialization with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> failwith "deferred assignment reinitialized its target at registration"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer preserves Return and Fail payloads before cleanup``() =
        let source =
            "module Main; union E { Bad(i32) } func R(): i32 { var value = 1; defer { value = 2; } return value; } func F(): i32 fails E { var value = 1; defer { value = 2; } fail E.Bad(value); } export func Main(): i32 { let failed = F() catch { .Bad(value) => value, }; return R() + failed + 40; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export func Main(): i32 { let value = 1; value = 2; return value; }")>]
    [<InlineData("module Main; export func Main(): i32 { return Missing(); }")>]
    [<InlineData("module Main; export func Main(): i32 { if 1 { return 1; } return 0; }")>]
    [<InlineData("module Main; export func Main(): i32 { break; return 0; }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { return 1; } }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { let hidden = 1; } return hidden; }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { let hidden = 1; } else { return hidden; } return 0; }")>]
    member _.``invalid ordinary semantics fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``structs and safe view structs execute through native layout``() =
        let source =
            "module Main;\n"
            + "export struct Pair { i32 Left; i32 Right; }\n"
            + "view struct PairView { i32 Left; i32 Right; }\n"
            + "func Sum(Pair value): i32 { return value.Left + value.Right; }\n"
            + "func SumView(PairView value): i32 { return value.Left + value.Right; }\n"
            + "export func Main(): i32 {\n"
            + "  let pair = Pair { Right: 22, Left: 19 };\n"
            + "  let pairView = PairView { Left: 1, Right: 0 };\n"
            + "  return Sum(pair) + SumView(pairView);\n"
            + "}\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains("field#", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; struct Pair { i32 Left; i32 Right; } export func Main(): i32 { let p = Pair { Left: 1 }; return 0; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; } export func Main(): i32 { let p = Pair { Left: true }; return 0; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; } export func Main(): i32 { let p = Pair { Left: 1, Other: 2 }; return 0; }")>]
    [<InlineData("module Main; struct Node { Node Next; } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; i32 Right; } export func Main(): i32 { let p = Pair { Left: 1, Right: 2 }; return match p { Pair { Left } => Left, }; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; } export func Main(): i32 { let p = Pair { Left: 1 }; return match p { Pair { Other: value, .. } => value, }; }")>]
    member _.``invalid product layouts and construction fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "MIR"); Trait("Category", "Native")>]
    member _.``non-Copy product retirement commits after guards and covers nested fields``() =
        let source =
            "module Main; @move_only struct Pair { i32 Left; i32 Right; } @move_only struct Inner { i32 Left; i32 Right; } @move_only struct Outer { Inner Inner; i32 Tail; } @must_drop struct Resource { i32 Left; i32 Right; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return match self { Resource { Left: left, Right: right } => Ignore(left, right), }; } } func Ignore(i32 left, i32 right) [noalloc, no_panic, no_trap] { return; } func Guarded(take Pair pair): i32 { return match pair { Pair { Left: left, Right: right } if left < 0 => 0, Pair { Left: left, Right: right } => left + right, }; } func Nested(take Outer outer): i32 { return match outer { Outer { Inner: Inner { Left: left, Right: right }, Tail: tail } => left + right + tail, }; } export func Main(): i32 { let pair = Pair { Left: 20, Right: 22 }; let outer = Outer { Inner: Inner { Left: 20, Right: 1 }, Tail: 21 }; { use resource = Resource { Left: 1, Right: 1 }; } return Guarded(take pair) + Nested(take outer) - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "MIR"); Trait("Category", "Native")>]
    member _.``aggregate retirement omits and wildcards only Copy fields``() =
        let source =
            "module Main; @must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Envelope { i32 Tag; i32 Count; Token Resource; } func Drain(take Token token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Consume(take Envelope envelope): i32 { return match envelope { Envelope { Tag: _, Resource: token, .. } => Drain(take token), }; } export func Main(): i32 { return Consume(take Envelope { Tag: 1, Count: 2, Resource: Token { Value: 42 } }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; @move_only struct R { i32 Value; } @move_only struct Pair { i32 Left; R Right; } func Bad(take Pair pair): i32 { return match pair { Pair { Left: left, .. } => left, }; } export func Main(): i32 { return 42; }",
                 "SEM207")>]
    [<InlineData("module Main; @move_only struct Pair { i32 Left; i32 Right; } func Bad(Pair pair): i32 { return match pair { Pair { Left: left, Right: right } => left + right, }; } export func Main(): i32 { return 42; }",
                 "SEM207")>]
    [<InlineData("module Main; @move_only struct Pair { i32 Left; i32 Right; } func Bad(change Pair pair): i32 { return match pair { Pair { Left: left, Right: right } => left + right, }; } export func Main(): i32 { return 42; }",
                 "SEM207")>]
    [<InlineData("module Main; @must_drop struct Pair { i32 Left; i32 Right; @cleanup func Close(take self) { return; } } func Bad(take Pair pair): i32 { return match pair { Pair { Left: left, Right: right } => left + right, }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @move_only struct R { i32 Value; } union Choice { Empty, Item(i32, R) } func Bad(take Choice choice): i32 { return match choice { .Empty => 0, .Item(value, _) => value, }; } export func Main(): i32 { return 42; }",
                 "SEM207")>]
    [<InlineData("module Main; @must_drop union Choice { Item(i32), @cleanup func Close(take self) { return; } } func Bad(take Choice choice): i32 { return match choice { .Item(value) => value, }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    member _.``non-Copy aggregate retirement rejects partial borrowed and cleanup-bypassing matches``
        (source: string, expected: string)
        =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith $"expected {expected}"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``closed sums patterns and guarded match execute natively``() =
        let source =
            "module Main;\n"
            + "enum Color { Red, Green, Blue }\n"
            + "union Maybe { None, Some(i32) }\n"
            + "union Nested { Missing, Present(Maybe) }\n"
            + "struct Cell { Maybe Value; bool Active; }\n"
            + "func ColorValue(Color color): i32 {\n"
            + "  return match color { .Red => 1, .Green => 2, .Blue => 3, };\n"
            + "}\n"
            + "func Value(Maybe input): i32 {\n"
            + "  return match input {\n"
            + "    .None => 0,\n"
            + "    .Some(value) if value > 40 => value,\n"
            + "    .Some(_) => 1,\n"
            + "  };\n"
            + "}\n"
            + "func Make(): Maybe { return Maybe.Some(42); }\n"
            + "func Direct(): i32 {\n"
            + "  return match Make() { .None => 0, .Some(value) => value, };\n"
            + "}\n"
            + "func NestedValue(Nested input): i32 {\n"
            + "  return match input {\n"
            + "    .Missing => 0,\n"
            + "    .Present(candidate) if candidate is .Some(value) => value,\n"
            + "    .Present(_) => 0,\n"
            + "  };\n"
            + "}\n"
            + "func NestedPattern(Nested input): i32 {\n"
            + "  return match input {\n"
            + "    .Missing => 0,\n"
            + "    .Present(.Some(value)) => value,\n"
            + "    .Present(_) => 0,\n"
            + "  };\n"
            + "}\n"
            + "func Exact(Maybe input): i32 {\n"
            + "  let exact = input is .Some(42);\n"
            + "  if exact { return 42; }\n"
            + "  return 0;\n"
            + "}\n"
            + "func Range(Maybe input): i32 {\n"
            + "  if input is .Some(40..=50) { return 42; }\n"
            + "  return 0;\n"
            + "}\n"
            + "func Unbox(Cell box): i32 {\n"
            + "  return match box {\n"
            + "    Cell { Value: .Some(value), Active: true } => value,\n"
            + "    Cell { .. } => 0,\n"
            + "  };\n"
            + "}\n"
            + "func UnboxIs(Cell box): i32 {\n"
            + "  if box is Cell { Value: .Some(value), Active: true } { return value; }\n"
            + "  return 0;\n"
            + "}\n"
            + "export func Main(): i32 {\n"
            + "  let input = Maybe.Some(Direct());\n"
            + "  let nested = Nested.Present(input);\n"
            + "  let box = Cell { Value: input, Active: true };\n"
            + "  if input is .Some(inner) {\n"
            + "    return Value(input) + inner - 42 + ColorValue(Color.Red) - 1 + NestedValue(nested) - 42 + NestedPattern(nested) - 42 + Exact(input) - 42 + Range(input) - 42 + Unbox(box) - 42 + UnboxIs(box) - 42;\n"
            + "  }\n"
            + "  return 0;\n"
            + "}\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains("match", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)

        let llvm = Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Equal(1, llvm.Split("call %buk_type_", StringSplitOptions.None).Length - 1)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic union application reaches native execution``() =
        let source =
            "module Main; union Maybe[T] { None, Some(T) } func Value(Maybe[i32] input): i32 { return match input { .None => 0, .Some(value) => value, }; } export func Main(): i32 { return Value(Maybe[i32].Some(42)); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``typed failure remains control while Result remains ordinary data``() =
        let source =
            "module Main;\n"
            + "union CheckError { Bad(i32) }\n"
            + "union Result[T,E] { Ok(T), Err(E) }\n"
            + "func Check(i32 value): i32 fails CheckError { if value < 0 { fail CheckError.Bad(2); } return value; }\n"
            + "func Propagate(): i32 fails CheckError { return Check(42); }\n"
            + "func CatchIt(): i32 { return Check(-1) catch { .Bad(code) => code + 40, }; }\n"
            + "func AttemptIt(): i32 fails CheckError { let stored: Result[i32,CheckError] = attempt Check(42); return try stored; }\n"
            + "func Data(): i32 { let stored: Result[i32,CheckError] = attempt Check(-1); return match stored { .Ok(value) => value, .Err(_) => 42, }; }\n"
            + "export func Main(): i32 { let propagated = Propagate() catch { .Bad(code) => code, }; let attempted = AttemptIt() catch { .Bad(code) => code, }; return propagated + CatchIt() + attempted + Data() - 126; }\n"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let hir = Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("catch", hir)
        Assert.Contains("attempt", hir)
        Assert.Contains("try", hir)
        let mir = Service.emitMir (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("invoke", mir)
        Assert.Contains("try-result", mir)
        let llvm = Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("%buk_exit_", llvm)
        Assert.Contains("invoke_tag", llvm)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested capture try temporaries and fail expressions preserve control``() =
        let source =
            "module Main; "
            + "union E { Bad } union Result[T,E] { Ok(T), Err(E) } struct S { bool Flag; } union U { Flag(bool) } "
            + "func Inner(): i32 fails E { fail E.Bad; } "
            + "func Outer(i32 value): i32 fails E { return value; } "
            + "func Nested(): i32 { let result = attempt Outer(Inner() catch { .Bad => 42, }); return match result { .Ok(value) => value, .Err(_) => 0, }; } "
            + "func Make(change i32 count): Result[i32,E] { count = count + 1; return Result[i32,E].Ok(42); } "
            + "func Temporary(change i32 count): i32 fails E { return try Make(change count); } "
            + "func AssignFail(): i32 fails E { var value = 0; value = fail E.Bad; return value; } "
            + "func CatchFail(): i32 { return fail E.Bad catch { .Bad => 1, }; } "
            + "func Composite(): i32 { return (Inner() + 1) catch { .Bad => 1, }; } "
            + "func CatchTry(): i32 { let stored = Result[i32,E].Err(E.Bad); return (try stored) catch { .Bad => 1, }; } "
            + "func AttemptFail(): i32 { let stored = attempt (fail E.Bad); return match stored { .Ok(_) => 0, .Err(_) => 1, }; } "
            + "func CrossCatch(): bool { return (fail E.Bad) catch { .Bad => true, }; } "
            + "func AttemptContext(): i32 { let stored: Result[bool,E] = attempt (fail E.Bad); return match stored { .Ok(_) => 0, .Err(_) => 1, }; } "
            + "func CrossAssign(): i32 fails E { var flag = false; flag = fail E.Bad; return 0; } "
            + "func CatchDiverges(): i32 fails E { return (fail E.Bad) catch { .Bad => fail E.Bad, }; } "
            + "func ProductFail(): S fails E { return S { Flag: fail E.Bad }; } "
            + "func SumFail(): U fails E { return U.Flag(fail E.Bad); } "
            + "func InferredCatch(): i32 { let flag = (fail E.Bad) catch { .Bad => true, }; if flag { return 1; } return 0; } "
            + "func AssignNestedFail(): i32 fails E { var value = 0; value = (fail E.Bad) + 1; return value; } "
            + "func ConditionFail(): i32 fails E { if (fail E.Bad) == 0 { return 0; } return 0; } "
            + "export func Main(): i32 { var count = 0; let temporary = Temporary(change count) catch { .Bad => 0, }; let assigned = attempt AssignFail(); let failure = match assigned { .Ok(_) => 0, .Err(_) => 1, }; let nestedAssigned = attempt AssignNestedFail(); let nestedFailure = match nestedAssigned { .Ok(_) => 0, .Err(_) => 1, }; let condition = attempt ConditionFail(); let conditionFailure = match condition { .Ok(_) => 0, .Err(_) => 1, }; let crossAssigned = attempt CrossAssign(); let crossFailure = match crossAssigned { .Ok(_) => 0, .Err(_) => 1, }; let diverged = attempt CatchDiverges(); let divergedFailure = match diverged { .Ok(_) => 0, .Err(_) => 1, }; let product: Result[S,E] = attempt ProductFail(); let productFailure = match product { .Ok(_) => 0, .Err(_) => 1, }; let sum: Result[U,E] = attempt SumFail(); let sumFailure = match sum { .Ok(_) => 0, .Err(_) => 1, }; var cross = 0; if CrossCatch() { cross = 1; } return Nested() + temporary + count + failure + CatchFail() + Composite() + CatchTry() + AttemptFail() + nestedFailure + conditionFailure + AttemptContext() + crossFailure + divergedFailure + productFailure + sumFailure + InferredCatch() + cross - 57; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``typed failure selects one direct nominal From edge``() =
        let source =
            "module Main; import Std.Kernel.{From}; "
            + "union Low { Bad(i32) } union High { Low(Low) } union Result[T,E] { Ok(T), Err(E) } "
            + "conform High to From[Low] { func From(take Low value): High { return High.Low(value); } } "
            + "func LowCall(): i32 fails Low { fail Low.Bad(42); } "
            + "func HighCall(): i32 fails High { return LowCall(); } "
            + "func NativeCatch(): i32 fails High { return LowCall() catch { .Bad(code) => code, }; } "
            + "func TryConvert(): i32 fails High { let stored: Result[i32,Low] = attempt LowCall(); return try stored; } "
            + "export func Main(): i32 { let converted = HighCall() catch { .Low(_) => 42, }; let native = NativeCatch() catch { .Low(_) => 0, }; let tried = TryConvert() catch { .Low(_) => 42, }; return converted + native + tried - 84; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``panic propagates to startup while trap remains fatal``() =
        let build source =
            let root = Helpers.tempSourcePackage source

            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let panic =
            build
                "module Main; func Deep(): i32 { panic; } func Middle(): i32 { return Deep() + 1; } export func Main(): i32 { return Middle(); }"

        Assert.Equal(101, Helpers.run panic.ExecutablePath)

        let distinct =
            build
                "module Main; union E { Bad } func Both(): i32 fails E { panic; } export func Main(): i32 { return Both() catch { .Bad => 42, }; }"

        Assert.Equal(101, Helpers.run distinct.ExecutablePath)

        let interfacePanic =
            build
                "module Main; interface Value { func Get(Self value): i32; } struct Cell { i32 Item; } conform Cell to Value { func Get(Cell value): i32 { panic; } } func Use[T](T value): i32 requires T: Value { return T.Get(value); } export func Main(): i32 { return Use[Cell](Cell { Item: 0 }); }"

        Assert.Equal(101, Helpers.run interfacePanic.ExecutablePath)

        let mixedInterface =
            "module Main; interface Value { func Get(Self value): i32; } struct Safe { i32 Item; } struct Boom { i32 Item; } conform Safe to Value { func Get(Safe value): i32 { return value.Item; } } conform Boom to Value { func Get(Boom value): i32 { panic; } } func Use[T](T value): i32 requires T: Value { return T.Get(value); } "

        let safe =
            build (
                mixedInterface
                + "export func Main(): i32 { return Use[Safe](Safe { Item: 42 }); }"
            )

        Assert.Equal(42, Helpers.run safe.ExecutablePath)

        let boom =
            build (
                mixedInterface
                + "export func Main(): i32 { return Use[Boom](Boom { Item: 0 }); }"
            )

        Assert.Equal(101, Helpers.run boom.ExecutablePath)

        let conversionSource =
            "module Main; import Std.Kernel.{From}; union Low { Bad } union High { Low(Low) } conform High to From[Low] { func From(take Low value): High { panic; } } "

        let implicitConversionRoot =
            Helpers.tempKernelSourcePackage (
                conversionSource
                + "func LowCall(): i32 fails Low { fail Low.Bad; } func HighCall(): i32 fails High { return LowCall(); } export func Main(): i32 { return HighCall() catch { .Low(_) => 42, }; }"
            )

        Assert.True(
            Service.build
                (Path.Combine(implicitConversionRoot, "buk.toml"))
                (Path.Combine(implicitConversionRoot, "out"))
            |> Result.isError
        )

        let explicitConversionRoot =
            Helpers.tempKernelSourcePackage (
                conversionSource
                + "export func Main(): i32 { return match High.From(Low.Bad) { .Low(_) => 42, }; }"
            )

        let conversionPanic =
            Service.build
                (Path.Combine(explicitConversionRoot, "buk.toml"))
                (Path.Combine(explicitConversionRoot, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run conversionPanic.ExecutablePath)

        let trap =
            build
                "module Main; func Deep(): i32 { trap; } func Middle(): i32 { return Deep() + 1; } export func Main(): i32 { return Middle(); }"

        let trapExit = Helpers.run trap.ExecutablePath
        Assert.NotEqual(42, trapExit)
        Assert.NotEqual(101, trapExit)

        let contextual =
            build
                "module Main; func Match(bool value): i32 { return match value { true => panic, false => 42, }; } func TrapMatch(bool value): bool { return match value { true => trap, false => true, }; } func Equality(): i32 { let value = panic == true; return 0; } func Negate(): i32 { let value = -panic; return 0; } export func Main(): i32 { let ignored = TrapMatch(false); return Match(false); }"

        Assert.Equal(42, Helpers.run contextual.ExecutablePath)

        let takeFailure =
            build
                "module Main; union E { Bad(i32) } func Consume(take i32 value): i32 { return value; } func F(): i32 fails E { let resource = 42; let comparison = (fail E.Bad(Consume(take resource))) == true; return 0; } export func Main(): i32 { return F() catch { .Bad(code) => code, }; }"

        Assert.Equal(42, Helpers.run takeFailure.ExecutablePath)

        let root =
            Helpers.tempSourcePackage
                "module Main; func Deep(): i32 { panic; } export func Main(): i32 { return Deep(); }"

        Assert.Contains("panic", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)
        Assert.Contains("panic bb", Service.emitMir (Path.Combine(root, "buk.toml")) |> Helpers.get)
        Assert.Contains("main_tag", Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Box create binds through explicit System storage``() =
        let source =
            "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains(
            (if OperatingSystem.IsWindows() then
                 "@HeapAlloc"
             else
                 "@malloc"),
            artifact.LlvmText
        )

        Assert.Contains((if OperatingSystem.IsWindows() then "@HeapFree" else "@free"), artifact.LlvmText)
        Assert.Contains("storage_is_balanced", artifact.LlvmText)

        let ready = Helpers.codegenReadySource source

        let reclaims =
            (Pipeline.value ready).Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStorageReclaim(local, typeId) -> Some(local, typeId)
                | _ -> None)

        Assert.Single reclaims |> ignore

        let plan = Abi.plan Helpers.target ready |> Helpers.get
        Assert.Single plan.Layout.StorageOwners |> ignore

        Assert.Equal(
            (if OperatingSystem.IsWindows() then
                 "kernel32.lib"
             else
                 "libc"),
            plan.Layout.SystemAllocator.Library
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``in: Allocator resolves explicit and lexical destinations``() =
        let source =
            "module Main; func Allocate(i32 value, in: Allocator storage): i32 { return value; } func Explicit(in: Allocator storage): i32 { return Allocate(40, in: storage); } func Lexical(in: Allocator storage): i32 { return Allocate(41); } func Auxiliary(Allocator extra, in: Allocator storage): i32 { return Allocate(42, in: extra); } func Leading(in: Allocator storage, i32 value): i32 { return value; } func Into(change i32 output): i32 { output = output + 1; return output; } export func Main(in: Allocator system): i32 { var output = 40; let written = Into(into: change output); return Explicit(in: system) + Lexical() + Auxiliary(system) + Leading(42) + written - 164; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("%buk_captured_allocator = type { i64, i64 }", artifact.LlvmText)

        let allocatorLayout =
            source
            |> Helpers.codegenReadySource
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Layout.CapturedCapabilities
            |> List.exactlyOne

        Assert.Equal(16, allocatorLayout.Size)
        Assert.Equal(8, allocatorLayout.Alignment)

        let ordered =
            Helpers.tempSourcePackage
                "module Main; func Next(change i32 counter): i32 { counter = counter + 1; return counter; } func Pair(i32 first, i32 second): i32 { return first * 10 + second; } export func Main(): i32 { var counter = 0; return Pair(second: Next(change counter), first: Next(change counter)) + 21; }"

        let orderedArtifact =
            Service.build (Path.Combine(ordered, "buk.toml")) (Path.Combine(ordered, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run orderedArtifact.ExecutablePath)

        let interfaceRouting =
            Helpers.tempSourcePackage
                "module Main; interface Factory { func Make(Self value, in: Allocator storage): i32; } struct Cell { i32 Value; } conform Cell to Factory { func Make(Cell value, in: Allocator storage): i32 { return value.Value; } } func Explicit[T](T value, in: Allocator storage): i32 requires T: Factory { return T.Make(value, in: storage); } func Lexical[T](T value, in: Allocator storage): i32 requires T: Factory { return T.Make(value); } export func Main(in: Allocator system): i32 { let cell = Cell { Value: 21 }; return Explicit[Cell](cell, in: system) + Lexical[Cell](cell); }"

        let interfaceArtifact =
            Service.build (Path.Combine(interfaceRouting, "buk.toml")) (Path.Combine(interfaceRouting, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run interfaceArtifact.ExecutablePath)

        let consumedCandidate =
            Helpers.tempSourcePackage
                "module Main; func Route[T](take T consumed, using T storage): T { return storage; } func Pick[T](using T first, using T second): T { return Route[T](take first); } export func Main(): i32 { return Pick[i32](first: 0, second: 42); }"

        let candidateArtifact =
            Service.build (Path.Combine(consumedCandidate, "buk.toml")) (Path.Combine(consumedCandidate, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run candidateArtifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Allocate(in: Allocator storage): i32 { return 42; } export func Main(): i32 { return Allocate(); }")>]
    [<InlineData("module Main; func Allocate(in: Allocator storage): i32 { return 42; } func Auxiliary(Allocator extra): i32 { return Allocate(); } export func Main(in: Allocator storage): i32 { return Auxiliary(storage); }")>]
    [<InlineData("module Main; func Allocate(in: Allocator storage): i32 { return 42; } func Ambiguous(in: Allocator first, in: Allocator second): i32 { return Allocate(); } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Allocate(i32 value, in: Allocator storage): i32 { return value; } export func Main(in: Allocator storage): i32 { return Allocate(in: storage, 42); }")>]
    [<InlineData("module Main; func Consume(take i32 first, i32 second): i32 { return first + second; } export func Main(): i32 { let value = 21; return Consume(first: take value, second: value); }")>]
    [<InlineData("module Main; func Route[T](take T consumed, using T storage): T { return storage; } func AllRetired[T](using T only): T { return Route[T](take only); } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Factory { func Make(Self value, in: Allocator storage): i32; } struct Cell { } conform Cell to Factory { func Make(Cell value, Allocator storage): i32 { return 42; } } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Allocator { i32 Id; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Box { i32 Id; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct AllocError { i32 Id; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Allocator { func Get(Self value): i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Consume(take Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Consume(storage); }")>]
    [<InlineData("module Main; func Inspect(using Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(); }")>]
    [<InlineData("module Main; func Inspect(in: Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(storage); }")>]
    [<InlineData("module Main; func Inspect(in: Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(value: storage); }")>]
    [<InlineData("module Main; func Inspect(using i32 value): i32 { return value; } export func Main(): i32 { return Inspect(42); }")>]
    [<InlineData("module Main; func Use(in: Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { let duplicate = storage; return Use(in: storage) + Use(in: duplicate) - 42; }")>]
    [<InlineData("module Main; func Identity[T](T value): T { return value; } export func Main(in: Allocator storage): i32 { let duplicate = Identity[Allocator](storage); return 42; }")>]
    [<InlineData("module Main; struct Holder { Allocator Storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Holder { Box[i32] Storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { let box = Box[Allocator].Create(storage); return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Observe(Box[i32] box): i32 { return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Replace(change Box[i32] box): i32 { return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Identity[T](T value): T { return value; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); let duplicate = Identity[Box[i32]](box); return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Echo(take Box[i32] box): Box[i32] { return match true { true => box, false => box, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Fail(take Box[i32] box): i32 fails Box[i32] { fail box; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Fail(Self value): i32 fails Box[i32]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Observe(Self value, Box[i32] box): i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { return match box { _ => 42, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { let matched = box is _; return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { if box is _ { return 42; } return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { return match true { true if box is _ => 42, _ => 0, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { if true { let box = Box[i32].Create(42); } return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { loop { let box = Box[i32].Create(42); break; } return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { Box[i32].Create(42); return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Return(in: Allocator storage): Allocator { return storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Fail(in: Allocator storage): i32 fails Allocator { fail storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface From[S] { func From(using S value): Self; } struct E { } conform E to From[Allocator] { func From(in: Allocator value): E { return E { }; } } export func Main(): i32 { return 42; }")>]
    member _.``using selection has no local fallback or ambiguity``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union A { Value } union B { Value } func F(): i32 fails A { fail A.Value; } func G(): i32 fails B { return F(); } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; union E { Value } func F(): i32 fails E { fail E.Value; } export func Main(): i32 { return F(); }")>]
    [<InlineData("module Main; union E { Value } export func Main(): i32 { return attempt 42; }")>]
    [<InlineData("module Main; union E { Bad } union Result { Ok(i32), Err(E) } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { let value = attempt F(); return 0; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E), Other } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { let value = attempt F(); return 0; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,E] { Ok(i32), Err(E) } func F(): bool fails E { fail E.Bad; } export func Main(): i32 { let value: Result[bool,E] = attempt F(); return 0; }")>]
    [<InlineData("module Main; union A { Value } union B { A(A) } union C { B(B) } interface From[S] { func From(take S value): Self; } conform B to From[A] { func From(take A value): B { return B.A(value); } } conform C to From[B] { func From(take B value): C { return C.B(value); } } func F(): i32 fails A { fail A.Value; } func G(): i32 fails C { return F(); } export func Main(): i32 { return 0; }")>]
    member _.``invalid typed failure boundaries fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``failing constrained interface calls propagate and capture``() =
        let source =
            "module Main; union E { Bad } interface Fallible { func Get(Self value): i32 fails E; } interface QuietFallible { func Get(Self value): i32 fails E; } struct Safe { i32 Value; } struct Boom { i32 Value; } struct Quiet { i32 Value; } conform Safe to Fallible { func Get(Safe value): i32 fails E { fail E.Bad; } } conform Boom to Fallible { func Get(Boom value): i32 fails E { if value.Value == 0 { panic; } fail E.Bad; } } conform Quiet to QuietFallible { func Get(Quiet value): i32 fails E { fail E.Bad; } } func Propagate[T](T value): i32 fails E requires T: QuietFallible { return T.Get(value); } func Capture[T](T value): i32 requires T: Fallible { return T.Get(value) catch { .Bad => 21, }; } export func Main(): i32 { let propagated = Propagate[Quiet](Quiet { Value: 1 }) catch { .Bad => 0, }; return propagated + Capture[Safe](Safe { Value: 1 }) + Capture[Boom](Boom { Value: 1 }); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get
        let specialized = instantiated |> Pipeline.specialize |> Helpers.get
        specialized |> Pipeline.primitive |> Helpers.get |> ignore

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR rejects a failing interface slot forged as a value call``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; union E { Bad } interface Mixed { func Read(Self value): i32; func Get(Self value): i32 fails E; } struct Cell { i32 Value; } conform Cell to Mixed { func Read(Cell value): i32 { return value.Value; } func Get(Cell value): i32 fails E { fail E.Bad; } } func Use[T](T value): i32 requires T: Mixed { return T.Read(value); } export func Main(): i32 { return Use[Cell](Cell { Value: 42 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge (body: UncheckedMir) =
            let failingSlot =
                body.Interfaces
                |> List.collect _.Methods
                |> List.find (fun method' -> method'.FailureType.IsSome)
                |> _.FunctionId

            let forgeValue (value: MirValue) =
                match value.Kind with
                | MirInterfaceCall(subject, interfaceId, _, arguments, interfaceArguments) ->
                    { value with
                        Kind = MirInterfaceCall(subject, interfaceId, failingSlot, arguments, interfaceArguments) }
                | _ -> value

            let forgeFunction function' =
                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            { block with
                                Instructions =
                                    block.Instructions
                                    |> List.map (function
                                        | MirStoreLocal(local, value) -> MirStoreLocal(local, forgeValue value)
                                        | MirEvaluate value -> MirEvaluate(forgeValue value)
                                        | instruction -> instruction)
                                Terminator =
                                    block.Terminator
                                    |> Option.map (function
                                        | MirReturn value -> MirReturn(forgeValue value)
                                        | terminator -> terminator) }) }

            { body with
                Functions = body.Functions |> List.map forgeFunction
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function = forgeFunction template.Function }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
        | Error problem -> Assert.Contains("MIR031", problem)
        | Ok _ -> failwith "forged failing interface value call reached specialization"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic function applications instantiate distinct bodies``() =
        let source =
            "module Main; func Identity[T](T value): T { return value; } func Through[T](T value): T { return Identity[T](value); } export func Main(): i32 { let flag = Through[bool](true); if flag { return Through[i32](42); } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic function substitutes product identities``() =
        let source =
            "module Main; struct Crate[T] { T Value; } func Unbox[T](Crate[T] box): T { return box.Value; } export func Main(): i32 { return Unbox[i32](Crate[i32] { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested generic call arguments discover every application``() =
        let source =
            "module Main; func Identity[T](T value): T { return value; } func Outer[T](T value): T { return value; } func Compose[T](T value): T { return Outer[T](Identity[T](value)); } export func Main(): i32 { return Compose[i32](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``principal generic calls infer arguments receiver and expected result``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Holder { i32 Value; func Keep[T](self, T value): T { return value; } } func Identity[T](T value): T { return value; } func Empty[T](): Option[T] { return Option[T].None; } func Convert[S,T](S value): Option[T] { value; return Option[T].None; } export func Main(): i32 { let direct = Identity(40); let empty: Option[i32] = Empty(); let converted: Option[bool] = Convert(42); empty; converted; let holder = Holder { Value: 0 }; return direct + holder.Keep(2); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    member _.``integer defaults wait for peer array and callback evidence``() =
        let source =
            "module Main; const ByteConst: u8 = 42; func Pair[T](T first, T second): T { second; return first; } func Same[T](T seed, func map(T): T): T { return map(seed); } func Bridge[T,U](T first, U second, func map(T): U): U { first; second; return map(first); } func Cascade[T,R](T seed, func map(T): R): R { return map(seed); } func Pick[T,R](T seed, func map(T): R, R fallback): R { fallback; return map(seed); } func Make[T](func make(): T): T { return make(); } func Identity[T](T value): T { return value; } export func Main(): i32 { let byte: u8 = 42; let first = Pair(0, byte); let second = Pair(byte, 0); let fromConst = Pair(0, ByteConst); let forward = [0, byte]; let reverse = [byte, 0]; let constantArray = [0, ByteConst]; let nested = [Same(0, |item| item), byte]; let same = Same(0, |item| item); let merged = Bridge(0, 0, |item| item); let typedSeed: i32 = 0; let seeded = Pick(typedSeed, |item| byte, 0); let expected: u8 = Pick(0, |item| byte, 0); let made = Make(|| { let value = 42; return value; }); let mixed = Make(|| { if false { return 0; } return byte; }); let later = Cascade(0, |item| { item; return 42; }); let tuple = Identity((42, true)); tuple; merged; later; if first == 0 { if second == byte { if fromConst == 0 { if forward[1] == byte { if reverse[0] == byte { if constantArray[1] == byte { if nested[1] == byte { if same == 0 { if seeded == byte { if expected == byte { if mixed == byte { return made; } } } } } } } } } } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference"); Trait("Category", "Const")>]
    member _.``lexical constants keep precedence over module constants during delayed inference``() =
        let source =
            "module Main; const Width: u8 = 42; func Pair[T](T first, T second): T { second; return first; } func Make[T](func make(): T): T { return make(); } export func Main(): i32 { const Width: i32 = 42; let local = Pair(0, Width); let inherited = Make(|| Pair(0, Width)); if local == 0 { if inherited == 0 { return 42; } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    [<InlineData("Same(256, byte)", "SEM006")>]
    [<InlineData("[256, byte]", "SEM006")>]
    [<InlineData("[byte, 256]", "SEM006")>]
    [<InlineData("Same(true, 0)", "SEM083")>]
    [<InlineData("Pick(0, |item| byte, 0)", "SEM083")>]
    [<InlineData("[typed, byte]", "SEM014")>]
    [<InlineData("[byte, typed]", "SEM014")>]
    member _.``integer peer conflicts diagnose independently of source order``(expression: string, expected: string) =
        let source =
            $"module Main; func Same[T](T first, T second): T {{ second; return first; }} func Pick[T,R](T seed, func map(T): R, R fallback): R {{ fallback; return map(seed); }} export func Main(): i32 {{ let byte: u8 = 1; let typed: i32 = 1; let value = {expression}; value; return 0; }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun problem -> problem.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    member _.``named argument order does not choose an integer width``() =
        let source =
            "module Main; func Same[T](T first, T second): T { second; return first; } export func Main(): i32 { let byte: u8 = 42; let value = Same(second: byte, first: 0); let checked: u8 = value; checked; return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    member _.``array defaulting resumes nominal discovery independent of element order``() =
        let source =
            "module Main; union Maybe[T] { None, Some(T) } func Empty[T](): Maybe[T] { return .None; } export func Main(): i32 { let forward = [Empty(), Maybe.Some(0)]; let reverse = [Maybe.Some(0), Empty()]; forward; reverse; return 42; }"

        source |> Helpers.bind |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "NumericConversion")>]
    member _.``exact checked and truncating integer conversions share public contracts``() =
        let source =
            "module Main; import Std.Kernel.{From,NumericConversionError,TryFrom}; func Exact[T,S](take S value): T requires T: From[S] { return T.From(take value); } func Checked[T,S](S value): T fails NumericConversionError requires T: TryFrom[S] { return T.TryFrom(value); } export func Main(): i32 { let byte: u8 = 42; let explicit = Exact[i64,u8](byte); let inferred: i64 = Exact(byte); let checked: u8 = Checked(42) catch { .OutOfRange => 0, }; let rejected = u8.TryFrom(256) catch { .OutOfRange => 42, }; let wrapped = u8.Truncate(298); if explicit == inferred { return i32.From(checked) + i32.From(rejected) + i32.From(wrapped) - 84; } return 0; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "NumericConversion")>]
    member _.``integer conversion admission is the finite six width matrix``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let ordinary =
            [ builtins.I32
              builtins.I64
              builtins.U8
              builtins.U16
              builtins.U32
              builtins.USize ]

        let exact =
            Set.ofList
                [ builtins.I32, builtins.I64
                  builtins.U8, builtins.U16
                  builtins.U8, builtins.U32
                  builtins.U8, builtins.USize
                  builtins.U8, builtins.I32
                  builtins.U8, builtins.I64
                  builtins.U16, builtins.U32
                  builtins.U16, builtins.USize
                  builtins.U16, builtins.I32
                  builtins.U16, builtins.I64
                  builtins.U32, builtins.USize
                  builtins.U32, builtins.I64 ]

        for source in ordinary do
            for target in ordinary do
                Assert.Equal(
                    Set.contains (source, target) exact,
                    IntegerConversion.admits builtins ExactIntegerConversion source target
                )

                Assert.Equal(
                    source <> target,
                    IntegerConversion.admits builtins TruncatingIntegerConversion source target
                )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference"); Trait("Category", "Const")>]
    member _.``resolved u8 const arithmetic rejects overflow at its intermediate width``() =
        let source =
            "module Main; const Sum: u8 = 250 + 10; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun problem -> problem.Id = "SEM323")
        | Ok _ -> failwith "overflowing u8 constant reached a bound module"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``partial generic calls combine positional labeled and inferred arguments``() =
        let source =
            "module Main; func Pick[T,U](T value, U selected): T { selected; return value; } export func Main(): i32 { return Pick[i32](20, true) + Pick[U: bool](22, true); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``redundant explicit generic arguments have a proven omission fix``() =
        let context = Helpers.semanticContext ()

        let program =
            Helpers.parse
                "module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { return Identity[i32](42); }"
            |> Binding.bindModule context
            |> Helpers.get

        let fix = program.CanonicalFixCandidates |> List.exactlyOne
        Assert.Equal("CAN004", fix.Id)
        Assert.Equal("", fix.Replacement)
        Assert.Contains(("proof", "principal-local-inference"), fix.Facts)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union Option[T] { None, Some(T) } func Empty[T](): Option[T] { return Option[T].None; } export func Main(): i32 { Empty(); return 0; }",
                 "SEM083")>]
    [<InlineData("module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { let value: bool = Identity(42); value; return 0; }",
                 "SEM083")>]
    [<InlineData("module Main; interface Marker { } func Keep[T](T value): T requires T: Marker { return value; } export func Main(): i32 { return Keep(42); }",
                 "SEM095")>]
    [<InlineData("module Main; func Pick[T,U](T left, U right): T { right; return left; } export func Main(): i32 { return Pick[Missing: i32](42, true); }",
                 "SEM229")>]
    [<InlineData("module Main; func Pick[T,U](T left, U right): T { right; return left; } export func Main(): i32 { return Pick[T: i32, T: i32](42, true); }",
                 "SEM230")>]
    [<InlineData("module Main; func Pick[T,U](T left, U right): T { right; return left; } export func Main(): i32 { return Pick[U: bool, i32](42, true); }",
                 "SEM231")>]
    member _.``generic inference ambiguity conflicts constraints and labels fail deterministically``
        (source: string, expected: string)
        =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nominal conformance dispatches named static method``() =
        let source =
            "module Main; interface Valued { type Item = i32; const Default: i32 = 1; func Value(Self input): i32; } struct Cell { i32 Value; func Value(Cell input): i32 { return input.Value; } } conform Cell to Valued; func Read[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read[Cell](Cell { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit conformance binds associated items and adaptation body``() =
        let source =
            "module Main; interface Valued { type Item; const Default: i32; func Value(Self input): Self.Item; } struct Cell { i32 Value; } conform Cell to Valued { type Item = i32; const Default: i32 = 42; func Value(Cell input): i32 { return input.Value; } } func Keep[T](T value): T requires T: Valued { return value; } export func Main(): i32 { let cell = Keep[Cell](Cell { Value: 42 }); return cell.Value; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``look change and take execute with their frozen authority``() =
        let source =
            "module Main; func Bump(change i32 value): i32 { value = value + 1; return value; } func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 41; let changed = Bump(change value); let consumed = Consume(take value); return changed + consumed - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``bare Copy take stays live and assignment reinitializes explicit take``() =
        let source =
            "module Main; func Consume(take i32 value): i32 { return value; } func BeforeChange(i32 copy, change i32 value): i32 { value = value + 2; return copy; } export func Main(): i32 { var value = 20; let copy = Consume(value); let ordered = BeforeChange(value, change value); let moved = Consume(take value); value = 2; return copy + ordered + moved + value - 22; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership joins preserve only surviving control edges``() =
        let source =
            "module Main; enum Choice { A, B } func Consume(take i32 value): i32 { return value; } func Match(Choice choice): i32 { let value = 21; let selected = match choice { .A => Consume(take value), .B => Consume(take value), }; return selected + 21; } func Diverge(): i32 { let value = 42; if true { let consumed = Consume(take value); return consumed; } return value; } export func Main(): i32 { return Match(Choice.A) + Diverge() - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``pattern matching does not resurrect a consumed owner``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Consume(take Resource value) { value.Close(); } func Run(take Resource value): i32 { Consume(take value); return match true { true => 42, false => 0, }; } export func Main(): i32 { use value = Resource { Value: 1 }; return Run(take value); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic static dispatch preserves Change authority``() =
        let source =
            "module Main; interface Bumpable { func Bump(change Self value): i32; } struct Cell { i32 Value; func Bump(change Cell value): i32 { value = Cell { Value: value.Value + 1 }; return value.Value; } } conform Cell to Bumpable; func Apply[T](change T value): i32 requires T: Bumpable { return T.Bump(change value); } export func Main(): i32 { var cell = Cell { Value: 41 }; let changed = Apply[Cell](change cell); return changed + cell.Value - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(value); }",
                 "SEM119")>]
    [<InlineData("module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { let value = 42; return Edit(change value); }",
                 "SEM122")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return value; }",
                 "SEM117")>]
    [<InlineData("module Main; func Consume[T](take T value): T { return value; } func Forward[T](T value): T { return Consume[T](value); } export func Main(): i32 { return 42; }",
                 "SEM120")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; if true { let consumed = Consume(take value); } return value; }",
                 "SEM117")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; while true { let consumed = Consume(take value); } return 0; }",
                 "SEM123")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 42; loop { let consumed = Consume(take value); break; value = 42; } return value; }",
                 "SEM123")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 42; let consumed = Consume(take value); while false { value = 42; } return value; }",
                 "SEM117")>]
    [<InlineData("module Main; struct Cell { i32 Value; } func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let cell = Cell { Value: 42 }; return Consume(cell.Value); }",
                 "SEM124")>]
    [<InlineData("module Main; func Both(change i32 left, change i32 right): i32 { return left + right; } export func Main(): i32 { var value = 21; return Both(change value, change value); }",
                 "SEM125")>]
    [<InlineData("module Main; func Ordered(change i32 left, i32 right): i32 { return left + right; } export func Main(): i32 { var value = 21; return Ordered(change value, value); }",
                 "SEM125")>]
    [<InlineData("module Main; struct Owner[T] { T Value; } func Both[T](change Owner[T] owner, T value): T { return value; } func Forward[T](change Owner[T] owner): T { return Both[T](change owner, owner.Value); } export func Main(): i32 { return 42; }",
                 "SEM125")>]
    [<InlineData("module Main; struct Owner[T] { T Value; i32 Count; } func Use[T](T first, i32 second, change Owner[T] third): i32 { return second; } func Forward[T](change Owner[T] owner): i32 { return Use[T](owner.Value, owner.Count, change owner); } export func Main(): i32 { return 42; }",
                 "SEM125")>]
    member _.``invalid ownership authority fails closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; interface Convert[T] { } export func Main(): i32 { return 0; }", "SEM108")>]
    [<InlineData("module Main; interface A { } interface B { } struct Cell { } conform Cell to A requires Cell: B; export func Main(): i32 { return 0; }",
                 "SEM113")>]
    [<InlineData("module Main; interface A { func Value(Self input): i32 requires Self: A; } export func Main(): i32 { return 0; }",
                 "SEM325")>]
    [<InlineData("module Main; interface Valued { type Item; func Value(Self input): Self.Item; } struct Cell { i32 Value; } conform Cell to Valued { type Item = i32; func Value(Cell input): i32 { return input.Value; } } func Read[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return 0; }",
                 "SEM019")>]
    [<InlineData("module Main; union E { Bad } interface Fallible[F] { func Get(Self input): i32 fails F; } func Read[T](T value): i32 requires T: Fallible[E] { return T.Get(value) catch { _ => 0, }; } export func Main(): i32 { return 0; }",
                 "SEM108")>]
    member _.``unsupported interface variants fail closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            Assert.True(
                diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = expected),
                $"expected {expected}, got {diagnostics |> List.map _.Id}"
            )
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``constrained associated error propagates through generic dispatch``(fail: bool) =
        let failure = if fail then "true" else "false"

        let source =
            $"""
module Main;
union ReadError {{ Broken(i32) }}
interface Reader {{
    type Error;
    func Read(change self): i32 fails Self.Error;
}}
struct Input {{
    bool Fail;
    func Read(change self): i32 fails ReadError {{
        if self.Fail {{ fail ReadError.Broken(43); }}
        return 42;
    }}
}}
conform Input to Reader {{ type Error = ReadError; }}
func ReadOne[R](change R input): i32 fails R.Error requires R: Reader {{
    return input.Read();
}}
export func Main(): i32 {{
    var input = Input {{ Fail: {failure} }};
    return ReadOne(change input) catch {{ .Broken(value) => value, }};
}}
"""

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal((if fail then 43 else 42), Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Fallible { type Error; func Get(Self input): i32 fails Self.Error; } union E { Bad } struct Cell { i32 Value; } conform Cell to Fallible { type Error = E; func Get(Cell input): i32 fails E { fail E.Bad; } } func Read[T](T value): i32 requires T: Fallible { return T.Get(value) catch { _ => 42, }; } export func Main(): i32 { return Read(Cell { Value: 0 }); }")>]
    [<InlineData("interface Valued { type Item; func Value(Self input): Self.Item; } struct Cell { i32 Value; } conform Cell to Valued { type Item = i32; func Value(Cell input): i32 { return input.Value; } } func Read[T](T value): T.Item requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read(Cell { Value: 42 }); }")>]
    [<InlineData("interface Valued { type First; type Item = Self.First; func Value(Self input): Self.Item; } struct Cell { i32 Value; } conform Cell to Valued { type First = i32; func Value(Cell input): i32 { return input.Value; } } func Read[T](T value): T.Item requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read(Cell { Value: 42 }); }")>]
    [<InlineData("interface Valued { type Item; func Read(take self): Self.Item; } struct Cell[T] { T Value; } conform[T] Cell[T] to Valued { type Item = T; func Read(take Cell[T] input): T { return take input.Value; } } func ReadOne[R](take R value): R.Item requires R: Valued { return value.Read(); } export func Main(): i32 { let flag = ReadOne(take Cell[bool] { Value: true }); if flag { return ReadOne(take Cell[i32] { Value: 42 }); } return 0; }")>]
    member _.``constrained associated signatures retain exact result and caught failure``(body: string) =
        let root = Helpers.tempSourcePackage ("module Main; " + body)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("struct Cell[A] { A Value; func Read(self): i32 { return 42; } } conform[B] Cell[B] to Valued { type Item = i32; }",
                 "Cell[bool] { Value: true }")>]
    [<InlineData("struct Cell[A] { A Value; func Read(take self): A { return take self.Value; } } conform[B] Cell[B] to Valued { type Item = B; }",
                 "Cell[i32] { Value: 42 }")>]
    [<InlineData("struct Cell[A] { A Value; func Read(take self): A { return take self.Value; } } conform Cell[i32] to Valued { type Item = i32; }",
                 "Cell[i32] { Value: 42 }")>]
    [<InlineData("struct Pair[A,B] { B Value; func Read(take self): B { return take self.Value; } } conform[X,Y] Pair[Y,X] to Valued { type Item = X; }",
                 "Pair[bool,i32] { Value: 42 }")>]
    member _.``generic inherent conformance normalizes owner arguments``(declarations: string, value: string) =
        let mode =
            if declarations.Contains("Read(take self)") then
                "take "
            else
                ""

        let source =
            $"module Main; interface Valued {{ type Item; func Read({mode}self): Self.Item; }} {declarations} func ReadOne[R]({mode}R value): R.Item requires R: Valued {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne({mode}{value}); }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Valued { type Item; func Read(take self): Self.Item; } struct Packet[T] { T Value; } struct Cell[A] { A Value; func Read(take self): A { return take self.Value; } } conform[B] Cell[Packet[B]] to Valued { type Item = Packet[B]; } func ReadOne[R](take R value): R.Item requires R: Valued { return value.Read(); } export func Main(): i32 { let flag = ReadOne(take Cell[Packet[bool]] { Value: Packet[bool] { Value: true } }); let number = ReadOne(take Cell[Packet[i32]] { Value: Packet[i32] { Value: 42 } }); if flag.Value { return number.Value; } return 0; }")>]
    [<InlineData("interface Mapper { func Map[M](self, take M value): M; } struct Pair[A,B] { A First; B Second; func Map[M](self, take M value): M { return take value; } } conform[X,Y] Pair[Y,X] to Mapper; func Apply[R,M](R receiver, take M value): M requires R: Mapper { return R.Map[M](receiver, take value); } export func Main(): i32 { let pair = Pair[bool,i32] { First: true, Second: 17 }; let flag = Apply[Pair[bool,i32],bool](pair, true); if flag { return Apply[Pair[bool,i32],i32](pair, 42); } return 0; }")>]
    member _.``generic inherent conformance keeps nested and method arguments distinct``(body: string) =
        let root = Helpers.tempSourcePackage ("module Main; " + body)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore"); Trait("Category", "SemanticCore")>]
    member _.``generic inherent conformance preserves borrowed results``(retire: bool) =
        let retirement = if retire then "Touch(change cell);" else ""

        let source =
            $"module Main; interface Getter {{ func Get(self): Span[u8] [relation result = .SharedFrom(self)]; }} struct Cell[A] {{ A Marker; [u8;1] Value; func Get(self): Span[u8] {{ return self.Value.AsSpan(); }} }} conform[B] Cell[B] to Getter; func Read[R](R value): Span[u8] requires R: Getter {{ return value.Get(); }} func Touch(change Cell[bool] value) {{ value.Marker = false; }} export func Main(): i32 {{ var cell = Cell[bool] {{ Marker: true, Value: [42] }}; let borrowed = Read(cell); {retirement} if borrowed.Count() == 1 {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact ->
            Assert.False retire
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error error ->
            Assert.True(retire, sprintf "%A" error)

            Assert.True(
                (sprintf "%A" error).Contains("SEM202")
                || (sprintf "%A" error).Contains("MIR061"),
                sprintf "%A" error
            )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Reader { func Read(self): i32; } struct Cell[A] { A Value; func Read(self): i32 { return 9; } } conform[B] Cell[B] to Reader { func Read(self): i32 { return 42; } }")>]
    member _.``generic inherent conformance preserves explicit implementation``(declarations: string) =
        let root =
            Helpers.tempSourcePackage (
                $"module Main; {declarations} func ReadOne[R](R value): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell[bool] {{ Value: true }}); }}"
            )

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``declared interface prerequisites imply conditional requirements``(constrained: bool) =
        let requirement = if constrained then "Strong" else "Unrelated"

        let source =
            $"module Main; interface Gate {{}} interface Strong requires Self: Gate {{}} interface Unrelated {{}} interface Ready {{}} struct Wrap[T] {{ T Value; }} conform[T] Wrap[T] to Ready requires T: Gate; func Need[R](): i32 requires R: Ready {{ return 42; }} func Bridge[T](): i32 requires T: {requirement} {{ return Need[Wrap[T]](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``parameterized interface prerequisites preserve their arguments``(constrained: bool) =
        let argument = if constrained then "i32" else "bool"

        let source =
            $"module Main; interface Gate[A] {{ func Consume(take A value); }} interface Strong[A] requires Self: Gate[A] {{ func Consume(take A value); }} func Need[T,A](): i32 requires T: Gate[A] {{ return 42; }} func Bridge[T](): i32 requires T: Strong[i32] {{ return Need[T,{argument}](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``interface prerequisite substitution reaches nested arguments``(constrained: bool) =
        let argument = if constrained then "i32" else "bool"

        let source =
            $"module Main; struct Wrap[A] {{ A Value; }} interface Gate[A] {{ func Consume(take A value); }} interface Strong[A] requires Self: Gate[Wrap[A]] {{ func Consume(take A value); }} func Need[T,A](): i32 requires T: Gate[Wrap[A]] {{ return 42; }} func Bridge[T](): i32 requires T: Strong[i32] {{ return Need[T,{argument}](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``interface prerequisites can constrain an argument subject``(constrained: bool) =
        let subject = if constrained then "A" else "T"

        let source =
            $"module Main; interface Gate {{}} interface Strong[A] requires A: Gate {{ func Consume(take A value); }} func Need[T](): i32 requires T: Gate {{ return 42; }} func Bridge[T,A](): i32 requires T: Strong[A] {{ return Need[{subject}](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``transitive prerequisites preserve their subject``(constrained: bool) =
        let subject = if constrained then "T" else "U"

        let source =
            $"module Main; interface Gate {{}} interface Middle requires Self: Gate {{}} interface Strong requires Self: Middle {{}} interface Ready {{}} struct Wrap[T] {{ T Value; }} conform[T] Wrap[T] to Ready requires T: Gate; func Need[R](): i32 requires R: Ready {{ return 42; }} func Bridge[T,U](): i32 requires {subject}: Strong {{ return Need[Wrap[T]](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``cyclic interface assumptions do not manufacture prerequisites``(constrained: bool) =
        let extra = if constrained then ", Self: Gate" else ""

        let source =
            $"module Main; interface Gate {{}} interface Strong requires Self: Middle {{}} interface Middle requires Self: Strong{extra} {{}} func Need[T](): i32 requires T: Gate {{ return 42; }} func Bridge[T](): i32 requires T: Strong {{ return Need[T](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``implied assumptions stay outside sibling application caches``(reverse: bool) =
        let valid = "func Hint(self): i32 requires T: Strong { return Need[Wrap[T]](); }"
        let invalid = "func Read(self): i32 { return Need[Wrap[T]](); }"
        let methods = if reverse then invalid + valid else valid + invalid

        let source =
            $"module Main; interface Gate {{}} interface Strong requires Self: Gate {{}} interface Ready {{}} struct Wrap[T] {{ T Value; }} conform[T] Wrap[T] to Ready requires T: Gate; func Need[R](): i32 requires R: Ready {{ return 42; }} struct Cell[T] {{ T Value; {methods} }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")
        | Ok _ -> failwith "unconstrained sibling borrowed another declaration's implication"

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``generic inherent prerequisites stay in the caller scope``(constrained: bool) =
        let requirement = if constrained then " requires T: Marked" else ""

        let source =
            $"module Main; interface Marked {{}} interface Ready {{}} struct Wrapped[T] {{ T Value; }} conform[T] Wrapped[T] to Ready requires T: Marked; func Require[R](): i32 requires R: Ready {{ return 42; }} struct Cell[T] {{ T Value; func Hint(self): i32 requires T: Marked {{ return Require[Wrapped[T]](); }} func Read(self): i32{requirement} {{ return Require[Wrapped[T]](); }} }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False constrained
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``generic inherent prerequisites survive nested application expansion``(constrained: bool) =
        let evidence = if constrained then "conform Token to Marked;" else ""

        let source =
            $"module Main; interface Marked {{}} interface Reader {{ func Read(self): i32; }} struct Token {{ bool Flag; }} {evidence} func Check[T](): i32 requires T: Marked {{ return 42; }} struct Cell[A] {{ A Value; func Read(self): i32 requires A: Marked {{ return Check[A](); }} }} conform[B] Cell[B] to Reader requires B: Marked; func ReadOne[R](R value): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell[Token] {{ Value: Token {{ Flag: true }} }}); }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact ->
            Assert.True constrained
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error error ->
            Assert.False(constrained, sprintf "%A" error)
            Assert.Contains("SEM095", sprintf "%A" error)

    [<Theory;
      InlineData("HIR", false);
      InlineData("HIR", true);
      InlineData("MIR", false);
      InlineData("MIR", true);
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``generic inherent prerequisites survive typed admission``(phase: string, bareHead: bool) =
        let source =
            "module Main; interface Gate {} interface Reader { func Read(self): i32; } struct Adapter[T] { i32 Value; func Read(self): i32 requires T: Gate { return self.Value; } } conform[T] Adapter[T] to Reader requires T: Gate; export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get

        if phase = "HIR" then
            let forged =
                { hir with
                    Conformances =
                        hir.Conformances
                        |> List.map (fun value ->
                            if bareHead then
                                { value with
                                    TargetTypeId = value.Parameters.Head.TypeId }
                            else
                                { value with Constraints = [] }) }

            match Hir.verify builtins forged with
            | Error problem -> Assert.StartsWith("HIR", problem)
            | Ok _ -> failwith "forged conformance admitted"
        else
            let generic = Pipeline.lower builtins verified
            Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun program ->
                        { program with
                            Conformances =
                                program.Conformances
                                |> List.map (fun value ->
                                    if bareHead then
                                        { value with
                                            TargetTypeId = value.Parameters.Head.TypeId }
                                    else
                                        { value with Constraints = [] }) })
                    generic
            with
            | Error problem -> Assert.StartsWith("MIR", problem)
            | Ok _ -> failwith "forged conformance admitted"

    [<Theory; InlineData("HIR"); InlineData("MIR"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``implied interface prerequisites survive typed admission``(phase: string) =
        let source =
            "module Main; interface Gate {} interface Strong requires Self: Gate {} interface Reader { func Read(self): i32; } struct Adapter[T] { i32 Value; func Read(self): i32 requires T: Gate { return self.Value; } } conform[T] Adapter[T] to Reader requires T: Strong; export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get

        if phase = "HIR" then
            let forged =
                { hir with
                    Interfaces = hir.Interfaces |> List.map (fun value -> { value with Constraints = [] }) }

            match Hir.verify builtins forged with
            | Error problem -> Assert.StartsWith("HIR", problem)
            | Ok _ -> failwith "removed implied prerequisite admitted"
        else
            let generic = Pipeline.lower builtins verified
            Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun program ->
                        { program with
                            Interfaces = program.Interfaces |> List.map (fun value -> { value with Constraints = [] }) })
                    generic
            with
            | Error problem -> Assert.StartsWith("MIR", problem)
            | Ok _ -> failwith "removed implied prerequisite admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "conform[X] Cell[X] to Reader requires X: Marked;", "SEM095")>]
    [<InlineData("", "conform[X] Cell[X] to Reader;", "SEM100")>]
    member _.``generic inherent conformance does not erase implementation prerequisites``
        (evidence: string, conformance: string, expected: string)
        =
        let source =
            $"module Main; interface Marked {{ }} interface Reader {{ func Read(self): i32; }} struct Token {{ bool Value; }} {evidence} struct Cell[A] {{ A Value; func Read(self): i32 requires A: Marked {{ return 42; }} }} {conformance} func ReadOne[R](R value): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell[Token] {{ Value: Token {{ Value: true }} }}); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "unproved implementation prerequisite was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Reader { type Error; } struct Input { i32 Value; } conform Input to Reader;", "SEM096")>]
    [<InlineData("interface Reader { type Error; } struct Input { i32 Value; } conform Input to Reader { type Error = i32; type Error = bool; }",
                 "SEM114")>]
    [<InlineData("interface Reader { type Error; } interface Other { type Error; } func Read[R](R input): i32 fails R.Error requires R: Reader, R: Other { return 42; }",
                 "SEM103")>]
    [<InlineData("interface Reader { type Error; } func Read[R](R input): i32 fails R.Error { return 42; }", "SEM103")>]
    [<InlineData("interface Reader { type Error; } func Convert[R,S](R.Error value): S.Error requires R: Reader, S: Reader { return value; }",
                 "SEM019")>]
    [<InlineData("interface Valued { type Item; func Read(self): Self.Item; } struct Cell[T] { T Value; func Read(self): bool { return true; } } conform[T] Cell[T] to Valued { type Item = i32; }",
                 "SEM100")>]
    [<InlineData("interface Reader { type Error = Self.Error; } struct Input { i32 Value; } conform Input to Reader;",
                 "SEM103")>]
    [<InlineData("interface Reader { type Error = Self.Later; type Later = i32; }", "SEM103")>]
    [<InlineData("interface Reader { type Error = [Self.Error; 0]; } struct Input { i32 Value; } conform Input to Reader;",
                 "SEM103")>]
    member _.``associated error constraints do not infer missing or interchangeable bindings``
        (body: string, expected: string)
        =
        match Helpers.bind ("module Main; " + body + " export func Main(): i32 { return 42; }") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwithf "expected %s" expected

    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("HIR", "arity")>]
    [<InlineData("HIR", "slot")>]
    [<InlineData("HIR", "constraint")>]
    [<InlineData("HIR", "concrete")>]
    [<InlineData("HIR", "runtime")>]
    [<InlineData("HIR", "fields")>]
    [<InlineData("HIR", "cases")>]
    [<InlineData("HIR", "constructor")>]
    [<InlineData("HIR", "unrelated")>]
    [<InlineData("HIR", "failure")>]
    [<InlineData("MIR", "arity")>]
    [<InlineData("MIR", "slot")>]
    [<InlineData("MIR", "constraint")>]
    [<InlineData("MIR", "concrete")>]
    [<InlineData("MIR", "runtime")>]
    [<InlineData("MIR", "fields")>]
    [<InlineData("MIR", "cases")>]
    [<InlineData("MIR", "constructor")>]
    [<InlineData("MIR", "unrelated")>]
    [<InlineData("MIR", "failure")>]
    member _.``associated projections require exact slot shape and constraint``(phase: string, change: string) =
        let source =
            "module Main; interface Reader { type Error; func Read(change self): i32 fails Self.Error; } struct Input { i32 Value; func Read(change self): i32 fails i32 { return self.Value; } } conform Input to Reader { type Error = i32; } func ReadOne[R](change R input): i32 fails R.Error requires R: Reader { return input.Read(); } export func Main(): i32 { var input = Input { Value: 42 }; return ReadOne(change input) catch { _ => 0, }; }"

        let source =
            if change = "unrelated" then
                source
                + " interface Other { type Error; } func Ignore[S](S value): i32 requires S: Other { return 0; }"
            else
                source

        let bound = Helpers.bind source |> Helpers.get
        let builtins = SemanticContext.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get

        let reader =
            bound.Module.Interfaces
            |> List.find (fun interface' -> interface'.Name = "Reader")

        let _, slot, _ = Assert.Single reader.AssociatedTypes

        let projection =
            hir.TypeApplications
            |> List.filter (fun application ->
                application.TemplateTypeId = slot
                && match application.Arguments with
                   | subject :: _ -> subject <> reader.SelfTypeId
                   | [] -> false)
            |> Assert.Single

        let constructorId, _ = SemanticContext.addType bound.Module.Context

        let definition =
            hir.Types |> List.find (fun definition -> definition.Name = "Input")

        let ownerId = definition.TypeId
        let field = (Assert.Single definition.Fields).FieldId
        let caseId, _ = SemanticContext.addCase bound.Module.Context
        let mutable rewrites = 0

        if phase = "HIR" then
            let changed =
                match change with
                | "arity" ->
                    { hir with
                        TypeApplications = [ { projection with Arguments = [] } ] }
                | "slot" ->
                    { hir with
                        TypeApplications =
                            [ { projection with
                                  TemplateTypeId = builtins.I32 } ] }
                | "concrete" ->
                    { hir with
                        TypeApplications = [ { projection with Concrete = true } ] }
                | "constraint" ->
                    { hir with
                        FunctionTemplates =
                            hir.FunctionTemplates
                            |> List.map (fun template -> { template with Constraints = [] }) }
                | "constructor" ->
                    { hir with
                        TypeConstructors =
                            [ { TypeId = constructorId
                                TemplateTypeId = slot
                                HoleCount = 1
                                Arguments = [ None ] } ] }
                | "unrelated" ->
                    let templates =
                        hir.FunctionTemplates
                        |> List.map (fun template ->
                            let constraints =
                                template.Constraints
                                |> List.filter (fun constraint' -> constraint'.InterfaceId <> reader.InterfaceId)

                            { template with
                                Constraints = constraints })

                    { hir with
                        FunctionTemplates = templates }
                | "runtime" ->
                    { hir with
                        Types =
                            { definition with
                                TypeId = projection.TypeId }
                            :: hir.Types }
                | "failure" ->
                    let templates =
                        hir.FunctionTemplates
                        |> List.map (fun template ->
                            let statements =
                                template.Body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, origin) ->
                                        match value.Kind with
                                        | HirInterfaceCall(subject,
                                                           interfaceId,
                                                           target,
                                                           _,
                                                           failure,
                                                           arguments,
                                                           interfaceArguments) ->
                                            rewrites <- rewrites + 1

                                            let value =
                                                { value with
                                                    Kind =
                                                        HirInterfaceCall(
                                                            subject,
                                                            interfaceId,
                                                            target,
                                                            Some builtins.Bool,
                                                            failure,
                                                            arguments,
                                                            interfaceArguments
                                                        ) }

                                            HirReturn(local, value, origin)
                                        | _ -> HirReturn(local, value, origin)
                                    | statement -> statement)

                            { template with
                                Body =
                                    { template.Body with
                                        Statements = statements } })

                    { hir with
                        FunctionTemplates = templates }
                | "fields" ->
                    { hir with
                        TypeApplications =
                            [ { projection with
                                  FieldIds = [ field, field ] } ] }
                | "cases" ->
                    { hir with
                        TypeApplications =
                            [ { projection with
                                  CaseIds = [ caseId, caseId ] } ] }
                | _ -> failwith "unknown mutation"

            let expected =
                if change = "failure" then
                    "HIR024 invalid interface call signature"
                else
                    "HIR023 invalid generic type application metadata"

            match Hir.verify builtins changed with
            | Error message -> Assert.StartsWith(expected, message)
            | Ok _ -> failwithf "expected %s" expected
        else
            let generic = Pipeline.lower builtins verified

            let result =
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        let projection =
                            body.TypeApplications
                            |> List.filter (fun application ->
                                application.TemplateTypeId = slot
                                && match application.Arguments with
                                   | subject :: _ -> subject <> reader.SelfTypeId
                                   | [] -> false)
                            |> Assert.Single

                        let definition =
                            body.Types |> List.find (fun definition -> definition.TypeId = ownerId)

                        match change with
                        | "arity" ->
                            { body with
                                TypeApplications = [ { projection with Arguments = [] } ] }
                        | "slot" ->
                            { body with
                                TypeApplications =
                                    [ { projection with
                                          TemplateTypeId = builtins.I32 } ] }
                        | "concrete" ->
                            { body with
                                TypeApplications = [ { projection with Concrete = true } ] }
                        | "constraint" ->
                            { body with
                                FunctionTemplates =
                                    body.FunctionTemplates
                                    |> List.map (fun template -> { template with Constraints = [] }) }
                        | "constructor" ->
                            { body with
                                TypeConstructors =
                                    [ { TypeId = constructorId
                                        TemplateTypeId = slot
                                        Arguments = [ None ] } ] }
                        | "unrelated" ->
                            let templates =
                                body.FunctionTemplates
                                |> List.map (fun template ->
                                    let constraints =
                                        template.Constraints
                                        |> List.filter (fun constraint' ->
                                            constraint'.InterfaceId <> reader.InterfaceId)

                                    { template with
                                        Constraints = constraints })

                            { body with
                                FunctionTemplates = templates }
                        | "runtime" ->
                            { body with
                                Types =
                                    { definition with
                                        TypeId = projection.TypeId }
                                    :: body.Types }
                        | "failure" ->
                            let templates =
                                body.FunctionTemplates
                                |> List.map (fun template ->
                                    let blocks =
                                        template.Function.Blocks
                                        |> List.map (fun block ->
                                            match block.Terminator with
                                            | Some(MirFail({ Kind = MirInvokeFailure _ } as failed)) ->
                                                rewrites <- rewrites + 1

                                                { block with
                                                    Instructions =
                                                        block.Instructions
                                                        @ [ MirEvaluate { failed with Type = builtins.Bool } ] }
                                            | _ -> block)

                                    { template with
                                        Function =
                                            { template.Function with
                                                Blocks = blocks } })

                            { body with
                                FunctionTemplates = templates }
                        | "fields" ->
                            { body with
                                TypeApplications =
                                    [ { projection with
                                          FieldIds = [ field, field ] } ] }
                        | "cases" ->
                            { body with
                                TypeApplications =
                                    [ { projection with
                                          CaseIds = [ caseId, caseId ] } ] }
                        | _ -> failwith "unknown mutation")
                    generic

            let expected =
                if change = "failure" then
                    "MIR035 invalid invoke failure edge value"
                else
                    "MIR030 invalid generic application metadata"

            match result with
            | Error message -> Assert.StartsWith(expected, message)
            | Ok _ -> failwithf "expected %s" expected

        Assert.Equal((if change = "failure" then 1 else 0), rewrites)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(true); return 0; }")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(); return 0; }")>]
    [<InlineData("module Main; enum Bad { Value(i32) } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; flags enum Access { Read, Write } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; enum Color { Red, Blue } export func Main(): i32 { return match Color.Red { .Red => 1, }; }")>]
    [<InlineData("module Main; enum Color { Red, Blue } export func Main(): i32 { return match Color.Red { .Red => 1, .Red => 2, .Blue => 3, }; }")>]
    [<InlineData("module Main; export func Main(): i32 { return match true { true => 1, true if false => 2, false => 3, }; }")>]
    [<InlineData("module Main; export func Main(): i32 { return match 1 { 2..2 => 1, _ => 0, }; }")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(1); if value is .Some(inner) { let copy = inner; } return inner; }")>]
    [<InlineData("module Main; interface Marker { } struct Cell { i32 Value; } func Keep[T](T value): T requires T: Marker { return value; } export func Main(): i32 { let cell = Keep[Cell](Cell { Value: 42 }); return cell.Value; }")>]
    [<InlineData("module Main; interface Valued { func Value(Self input): i32; } struct Cell { func Value(Cell input): bool { return true; } } conform Cell to Valued; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface HasItem { type Item; } struct Cell { i32 Value; } conform Cell to HasItem; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface Marker { } struct Cell { i32 Value; } conform Cell to Marker; conform Cell to Marker; export func Main(): i32 { return 0; }")>]
    member _.``invalid sum construction and matches fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

type MustDropUseTests() =
    let source consume =
        $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Make(): Resource {{ return Resource {{ Value: 42 }}; }} export func Main(): i32 {{ use resource = Make(); {consume} return 42; }}"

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
        | UseStatement(Some name, _, _) -> Assert.Equal("resource", name.Text)
        | statement -> failwithf "unexpected use syntax: %A" statement

        Assert.Contains(
            (Helpers.parse "module Main; struct R { func Bad(self i32 value) { return; } }").Diagnostics,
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
            "module Main; func Ignore[T](T value) { return; } @must_drop struct Resource[T] { T Value; @cleanup func Close(take self) { Ignore[T](self.Value); return; } } export func Main(): i32 { { use first = Resource[i32] { Value: 1 }; } { use second = Resource[bool] { Value: true }; } return 42; }"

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
            "module Main; @must_drop struct Resource[T] { T Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { { use first = Resource[i32] { Value: 1 }; } { use second = Resource[bool] { Value: true }; } return 42; }"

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
            "module Main; func Identity[T](T input): T { return input; } func Deferred[T](T input): T { var marker = 0; defer { marker = Identity[i32](marker); } return input; } export func Main(): i32 { let number = Deferred[i32](42); let flag = Deferred[bool](true); if flag { return number; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer preserves its internal use cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Make(): Resource { return Resource { Value: 1 }; } export func Main(): i32 { defer { use inner = Make(); inner.Close(); } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop return transfer survives other active cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Make(): Resource { use value = Resource { Value: 42 }; var marker = 0; defer { marker = 1; } return take value; } export func Main(): i32 { use value = Make(); let result = value.Value; return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop return and aggregate carriers rearm cleanup natively``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } @must_drop struct Pair { Resource Item; @cleanup func Close(take self) { return; } } @must_drop union Choice { Item(Resource), @cleanup func Close(take self) { return; } } func Make(): Resource { use value = Resource { Value: 1 }; return take value; } func MakePair(): Pair { use value = Make(); return Pair { Item: take value }; } func MakeChoice(): Choice { use value = Make(); return Choice.Item(take value); } export func Main(): i32 { { use pair = MakePair(); } { use choice = MakeChoice(); } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``deferred Take consumes its still-readable use owner at cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use resource = Resource { Value: 42 }; defer { resource.Close(); } let result = resource.Value; return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``mutable owner can be reinitialized after deferred Take``() =
        let source =
            "module Main; @move_only struct Token { i32 Value; } func Consume(take Token value) { return; } export func Main(): i32 { var token = Token { Value: 1 }; { defer { Consume(take token); } } token = Token { Value: 42 }; let result = token.Value; Consume(take token); return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``fallible Take discharged and committed dispositions execute natively``() =
        let source =
            "module Main; union E { Bad } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Commit(take Resource value) { value.Close(); return; } func DischargeOnFailure(take Resource value): i32 fails E { value.Close(); fail E.Bad; } func CommitThenFail(take Resource value): i32 fails E { Commit(take value); fail E.Bad; } export func Main(): i32 { use first = Resource { Value: 1 }; let a = DischargeOnFailure(take first) catch { .Bad => 20, }; use second = Resource { Value: 2 }; let b = CommitThenFail(take second) catch { .Bad => 22, }; return a + b; }"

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
            "module Main; @must_drop struct Resource { @cleanup func Close(take self) { return; } } func Consume(take Resource value): bool { value.Close(); return true; } func Good(take Resource value): i32 { if Consume(take value) { return 42; } return 0; } export func Main(): i32 { return 42; }"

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
            "module Main; union E { Bad } struct Rejected[T,F] { T Value; F Error; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Reject(take Resource value): i32 fails Rejected[Resource,E] { fail Rejected[Resource,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { return 42; }"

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
            "module Main; union E { Bad } func Reject(take SmallList[i32, 4] values): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }"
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
        |> Pipeline.instantiate
        |> Result.bind Pipeline.specialize
        |> Result.bind Pipeline.primitive
        |> Result.bind Pipeline.codegenReady
        |> Helpers.get
        |> ignore

        [ "module Main; union E { Bad } @move_only struct Token { i32 Value; } func Reject(take SmallList[Token, 4] values): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }"
          "module Main; union E { Bad } @move_only opaque Token: i32 { } func Reject(take Token value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }"
          "module Main; union E { Bad } opaque Owner: OwnedArray[i32] { } func Reject(take Owner value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }" ]
        |> List.iter (fun nonCopy ->
            match Helpers.bind nonCopy with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM174")
            | Ok _ -> failwith "a non-Copy aggregate was admitted as Copy")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take R value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } func Bad[T](take T value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } func Drop[T](take T value) { return; } func Bad[T](take T value): i32 fails E { if true { fail E.Bad; } Drop[T](take value); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take R value): i32 fails E { if true { fail E.Bad; } value.Close(); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Bad(take R value): i32 fails E { let n = Maybe(); value.Close(); return n; } export func Main(): i32 { return 42; }")>]
    member _.``fallible Take missing generic and late dispositions diagnose``(source: string) =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM174")
        | Ok _ -> failwith "fallible Take disposition was assumed"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Bad(take R value): i32 fails E { if true { value.Close(); } let n = Maybe(); return n; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(take R value, i32 code) { value.Close(); return; } func Bad(take R value): i32 fails E { Consume(take value, Maybe()); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(i32 code, take R value): i32 { value.Close(); return code; } func Bad(take R value): i32 { return Consume(Maybe(), take value) catch { .Bad => 42, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(i32 code, take R value): i32 { value.Close(); return code; } func Bad(take R value): i32 { let outcome = attempt Consume(Maybe(), take value); return 42; } export func Main(): i32 { return 42; }")>]
    member _.``conditional and argument-order failure cannot strand Take``(source: string) =
        match Helpers.bind source with
        | Error _ -> ()
        | Ok _ -> failwith $"fallible edge stranded a taken owner: {source}"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``catch cannot discard a Rejected MustDrop carrier``() =
        let source =
            "module Main; union E { Bad } struct Rejected[T,F] { T Value; F Error; } @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Reject(take R value): i32 fails Rejected[R,E] { fail Rejected[R,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { use value = R { Value: 1 }; return Reject(take value) catch { _ => 42, }; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
        | Ok _ -> failwith "catch discarded a Rejected MustDrop carrier"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``attempt cannot hide a Rejected MustDrop carrier in Result``() =
        let source =
            "module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } struct Rejected[T,F] { T Value; F Error; } @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Reject(take R value): i32 fails Rejected[R,E] { fail Rejected[R,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { use value = R { Value: 1 }; let outcome = attempt Reject(take value); return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
        | Ok _ -> failwith "attempt hid a Rejected MustDrop carrier"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Returned disposition supports MoveOnly failure payload``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @move_only struct R { i32 Value; } union E { Bad(R) } func Reject(take R value): i32 fails E { fail E.Bad(take value); } export func Main(): i32 { return 42; }"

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
            |> Pipeline.instantiate
            |> Result.mapError ((+) "instantiate: ")
            |> Helpers.get

        let specialized =
            instantiated
            |> Pipeline.specialize
            |> Result.mapError ((+) "specialize: ")
            |> Helpers.get

        let primitive =
            specialized
            |> Pipeline.primitive
            |> Result.mapError ((+) "primitive: ")
            |> Helpers.get

        primitive
        |> Pipeline.codegenReady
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
            "module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Finish(take R value): i32 fails E { value.Close(); fail E.Bad; } export func Main(): i32 { return 42; }"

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

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR checks each fallible Take failure branch``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; union E { Bad } @move_only struct R { i32 Value; } func Consume(take R value) { return; } func Finish(take R value, bool first): i32 fails E { if first { Consume(take value); fail E.Bad; } Consume(take value); fail E.Bad; } export func Main(): i32 { return 42; }"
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
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } func Consume(take self): bool { self.Close(); return true; } } export func Main(): i32 { use resource = Resource { Value: 1 }; if resource.Consume() { return 42; } return 0; }"

        let conditionRoot = Helpers.tempSourcePackage condition

        let conditionArtifact =
            Service.build (Path.Combine(conditionRoot, "buk.toml")) (Path.Combine(conditionRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run conditionArtifact.ExecutablePath)

        let acrossPanic =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Maybe(): i32 { if false { panic; } return 1; } export func Main(): i32 { use resource = Resource { Value: 1 }; return Maybe() + 41; }"

        let panicRoot = Helpers.tempSourcePackage acrossPanic

        let panicArtifact =
            Service.build (Path.Combine(panicRoot, "buk.toml")) (Path.Combine(panicRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run panicArtifact.ExecutablePath)

        let scalarFed =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { let n = 1; use resource = Resource { Value: n }; return n + 41; }"

        let scalarRoot = Helpers.tempSourcePackage scalarFed

        let scalarArtifact =
            Service.build (Path.Combine(scalarRoot, "buk.toml")) (Path.Combine(scalarRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run scalarArtifact.ExecutablePath)

        let terminalArm =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use resource = Resource { Value: 1 }; if true { resource.Close(); return 42; } return 0; }"

        let terminalRoot = Helpers.tempSourcePackage terminalArm

        let terminalArtifact =
            Service.build (Path.Combine(terminalRoot, "buk.toml")) (Path.Combine(terminalRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run terminalArtifact.ExecutablePath)

        let branchLocal =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { if true { use resource = Resource { Value: 1 }; } return 42; }"

        let branchRoot = Helpers.tempSourcePackage branchLocal

        let branchArtifact =
            Service.build (Path.Combine(branchRoot, "buk.toml")) (Path.Combine(branchRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run branchArtifact.ExecutablePath)

        let capturedFail =
            "module Main; union E { Bad } @must_drop struct Resource { @cleanup func Close(take self) { return; } } func Recover(take Resource resource): i32 { let value = (fail E.Bad) catch { .Bad => 42, }; resource.Close(); return value; } export func Main(): i32 { return 42; }"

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
    [<InlineData("module Main; @must_drop struct R[T] { i32 Value; @cleanup func Close[U](take self) { return; } } export func Main(): i32 { use value = R[i32] { Value: 1 }; return 42; }",
                 "SEM159")>]
    [<InlineData("module Main; func Bad(take self) { return; } export func Main(): i32 { return 42; }", "SEM154")>]
    [<InlineData("module Main; struct R { i32 Value; } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM164")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; func Release(take self) { return; } } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; func Abandon(take self) { return; } } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; unsafe func Detach(take self): i32 { return self.Value; } @cleanup func Close(take self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use a = R { Value: 1 }; use b = a; return 42; }",
                 "SEM171")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Escape(): R { use a = R { Value: 1 }; return a; } export func Main(): i32 { return 42; }",
                 "SEM120")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Leak(take R value) { panic; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Leak(take R value, bool stop) { return match stop { true => panic, false => value.Close(), }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { return 1; } func Consume(take R value): i32 { value.Close(); return 1; } func Leak(take R value): i32 { return Maybe() catch { .Bad => Consume(take value), }; } export func Main(): i32 { return 42; }",
                 "SEM169")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } @must_drop struct Pair { R Item; i32 Code; @cleanup func Close(take self) { return; } } func Maybe(): i32 { return 1; } func Bad(): Pair { use value = R { Value: 1 }; return Pair { Item: take value, Code: Maybe() }; } export func Main(): i32 { return 42; }",
                 "SEM173")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } @must_drop struct Pair { R Item; i32 Code; @cleanup func Close(take self) { return; } } func Make(): R { return R { Value: 1 }; } func Maybe(): i32 { return 1; } func Bad(): Pair { return Pair { Item: Make(), Code: Maybe() }; } export func Main(): i32 { return 42; }",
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
            $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} func Reject(): i32 fails R {{ fail R {{ Value: 42 }}; }} func Maybe(): i32 fails i32 {{ fail 7; }} func Divisor(): i32 {{ return 0; }} func Panicking(): i32 {{ panic; }} func Stop(): bool {{ panic; }} func Consume(i32 code, take R value): i32 {{ value.Close(); return code; }} func Run(): i32 fails i32 {{ {body} }} export func Main(): i32 {{ return 42; }}"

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
            $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} func Reject(): i32 fails R {{ fail R {{ Value: 42 }}; }} func Safe(): i32 {{ return 42; }} func Consume(take R value): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ {body} }}"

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
    [<InlineData("union Wrap { Have(i32), None } func Read(Wrap input): i32 { return match input { .Have(value) => 42, .None => 42, }; }")>]
    [<InlineData("union Wrap { Have(View[R]), None } func Read(Wrap input): i32 { return match input { .Have(value) => value.Value, .None => 42, }; }")>]
    member _.``Copy and borrowed pattern payloads need no owning disposition``(declarations: string) =
        Helpers.bind (
            $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} {declarations} export func Main(): i32 {{ return 42; }}"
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
            $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} struct Rejected[T,E] {{ T Value; E Error; }} func Ignore(Rejected[i32,AllocError] failure) {{ return; }} func Append(change List[i32] values) {{ values.Add(1) catch {{ failure => Ignore(failure), }}; }} func Run(in: Allocator storage): i32 fails AllocError {{ var values = List[i32].Create(0); if Wrap.Have(R {{ Value: 42 }}) is .Have(value) {{ {append}; value.Close(); }} return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM170")
        | Ok _ -> failwith "growth Panic abandoned a pattern owner"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "HIR")>]
    member _.``HIR rejects a discarded owning match payload``(panicBefore: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } union Wrap { Have(R), None } func Panicking(): i32 { panic; } func Consume(take R value): i32 { value.Close(); return 42; } export func Main(): i32 { return match Wrap.Have(R { Value: 42 }) { .Have(value) => Consume(take value), .None => 0, }; }"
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
                $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take R value): i32 {{ value.Close(); return 42; }} {functionSource} export func Main(): i32 {{ return 42; }}"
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
                $"module Main; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union Wrap {{ Have(R), None }} func Consume(take R value): i32 {{ value.Close(); return 42; }} export func Main(): i32 {{ {main} }}"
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
                                            | MirStoreLocal(local, ({ Kind = MirCall(target, _) } as value)) when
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
            "module Main; @must_drop struct Leaf { i32 Value; @cleanup func Close(take self) { return; } } struct Wrapper { Leaf Item; } func Make(): Wrapper { return Wrapper { Item: Leaf { Value: 1 } }; } export func Main(): i32 { let value = Make(); return 42; }"

        match Helpers.bind transitive with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM166")
        | Ok _ -> failwith "transitive MustDrop value was admitted as an ordinary binding"

        let moveOnly =
            "module Main; @move_only struct Token { i32 Value; } func Consume(take Token value) { return; } export func Main(): i32 { let value = Token { Value: 1 }; Consume(value); return 42; }"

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
            $"module Main; @move_only struct Token {{ i32 Value; }} enum E {{ Bad }} func Consume(take Token token): bool {{ return true; }} func Maybe(): bool fails E {{ return true; }} func Run(take Token token, bool flag): bool fails E {{ {body} fail E.Bad; }} export func Main(): i32 {{ return 42; }}"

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
                "@must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } }"
            else
                "@move_only struct Token { i32 Value; }"

        let cleanup = if mustDrop then "token.Close();" else ""

        let body =
            if useMatch then
                "let ignored = match flag { true => Consume(take token), false => Consume(take token), };"
            else
                "if flag { Consume(take token); } else { Consume(take token); }"

        let hir =
            Helpers.parse
                $"module Main; {declaration} enum E {{ Bad }} func Consume(take Token token): bool {{ {cleanup} return true; }} func Run(take Token token, bool flag): bool fails E {{ {body} fail E.Bad; }} export func Main(): i32 {{ return 42; }}"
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
            $"module Main; @move_only struct Token {{ i32 Value; }} enum E {{ Bad }} func Consume(take Token token): bool {{ return true; }} func Run(take Token token, bool flag): bool fails E {{ {body} }} export func Main(): i32 {{ return 42; }}"
        |> ignore

    [<Theory; Trait("Category", "MIR")>]
    [<InlineData("panic", "panic")>]
    [<InlineData("panic", "trap")>]
    [<InlineData("trap", "panic")>]
    [<InlineData("trap", "trap")>]
    member _.``terminal match arms do not invent a normal owner exit``(first: string, second: string) =
        Helpers.codegenReadySource
            $"module Main; @must_drop struct Token {{ i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} func Consume(take Token token): bool {{ token.Close(); return true; }} func Run(take Token token, bool flag): bool {{ return match flag {{ true => match Consume(take token) {{ true => {first}, false => {first}, }}, false => match Consume(take token) {{ true => {second}, false => {second}, }}, }}; }} export func Main(): i32 {{ return 42; }}"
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
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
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
                "module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Dispose(take R value) { value.Close(); return; } export func Main(): i32 { return 42; }"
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
            $"module Main; interface Reader {{ func Read(self): i32 {{ return 11; }} }} struct Cell {{ i32 Value; {inherent} }} conform Cell to Reader {{ {explicitBody} }} func ReadOne[R](R value): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell {{ Value: 0 }}); }}"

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
            $"module Main; interface Reader {{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] {{ return 11; }} }} struct Owner {{ i32 Value; {inherent} }} conform Owner to Reader; export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "SEM100")
        | Ok _ -> failwith "incompatible accessible inherent member fell back to default"
    // Root: replace SEM100 only with the actual settled contract-mismatch
    // diagnostic if renamed; never broaden this to any diagnostic.

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``S04 equal explicit witnesses retain their selected identity``() =
        let entry =
            Helpers.bind
                "module Main; interface Reader { func Read(self): i32 [pure, noalloc] { return 11; } } struct Owner { i32 Value; func Read(self): i32 [pure, noalloc] { return 22; } } conform Owner to Reader { func Read(self): i32 [pure, noalloc] { return 22; } } export func Main(): i32 { return 42; }"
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
            $"module Main; interface Reader {{ func Read(self): i32; }} struct Cell {{ i32 Value; func Read(self): i32 {{ return 42; }} func Other(self): i32 {{ return 42; }} }} conform Cell to Reader {implementation} export func Main(): i32 {{ return 42; }}"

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
            "module Main; interface Reader { func Read(self): i32 { return 42; } } struct Cell { i32 Value; } conform Cell to Reader; export func Main(): i32 { return 42; }"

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
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 42; } } struct Owner { i32 Value; } conform Owner to Reader; func Through[T](T value): i32 requires T: Reader { return value.Read(); } export func Main(): i32 { return Through(Owner { Value: 0 }); }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let generic = Pipeline.lower builtins hir
        let instantiated = Pipeline.instantiate generic |> Helpers.get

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
