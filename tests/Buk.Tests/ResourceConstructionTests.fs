// What this file is:
// Semantic admission and language-behavior tests. `ResourceConstructionTests` is one xUnit collection in that domain.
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
type ResourceConstructionTests() =

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "HIR")>]
    member _.``use freshness rejects raw owners inside admitted initializer shapes``(branch: bool) =
        let initializer =
            if branch then
                "match seed { _ if seed.Value == 42 => Make(seed), _ => Make(seed), }"
            else
                "Outer { Inner: Make(seed) }"

        let read = if branch then "r.Value" else "r.Inner.Value"

        let source =
            $"module Main; @must_drop struct R {{ Value: i32; @cleanup func Close(take self) {{}} }} @must_drop struct Outer {{ Inner: R; @cleanup func Close(take self) {{ self.Inner.Close(); }} }} func Make(seed: R): R {{ return R {{ Value: seed.Value }}; }} func Run(flag: bool): i32 {{ use seed = R {{ Value: 42 }}; use r = {initializer}; return {read}; }} export func Main(): i32 {{ return Run(true); }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let hir = Helpers.bindKernelFixture context source |> Helpers.get |> Hir.lower
        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                if body.Name <> "Run" then
                    body
                else
                    let seed =
                        body.Statements
                        |> List.pick (function
                            | HirUse(_, local, _, _, _) -> Some local
                            | _ -> None)

                    { body with
                        Statements =
                            body.Statements
                            |> List.map (function
                                | HirUse(cleanup, local, target, value, origin) when local <> seed ->
                                    changed <- true
                                    let raw = { value with Kind = HirLocal seed }

                                    let value =
                                        match value.Kind with
                                        | HirProduct(typeId, fields) ->
                                            { value with
                                                Kind =
                                                    HirProduct(
                                                        typeId,
                                                        fields
                                                        |> List.map (fun (field, fieldValue) ->
                                                            field, { fieldValue with Kind = HirLocal seed })
                                                    ) }
                                        | HirMatch(subject, temporary, arms, result) ->
                                            { value with
                                                Kind =
                                                    HirMatch(
                                                        subject,
                                                        temporary,
                                                        arms |> List.map (fun arm -> { arm with Value = raw }),
                                                        result
                                                    ) }
                                        | _ -> raw

                                    HirUse(cleanup, local, target, value, origin)
                                | statement -> statement) })

        Assert.True(changed)
        Assert.Equal(Error "HIR004 malformed statement", Hir.verify builtins { hir with Bodies = bodies })

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR independently rejects an active use returned through match without disarm``() =
        let source =
            "module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) {} } func Pass(take h: R): R { return take h; } func Make(flag: bool): R { use h = R { Value: 42 }; return match flag { true => Pass(take h), false => Pass(take h), }; } export func Main(): i32 { use r = Make(true); return r.Value; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let hir = Helpers.bindKernelFixture context source |> Helpers.get |> Hir.lower
        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                { body with
                    Statements =
                        body.Statements
                        |> List.map (function
                            | HirReturn(local, ({ Kind = HirMatch(subject, temporary, arms, result) } as value), origin) ->
                                let arms =
                                    arms
                                    |> List.map (fun arm ->
                                        match arm.Value.Kind with
                                        | HirCall(_, _, _, [ { Kind = HirPass(_, Take, true, Some _, operand) } ]) ->
                                            changed <- changed + 1
                                            { arm with Value = operand }
                                        | _ -> arm)

                                HirReturn(
                                    local,
                                    { value with
                                        Kind = HirMatch(subject, temporary, arms, result) },
                                    origin
                                )
                            | statement -> statement) })

        Assert.Equal(2, changed)

        Assert.Equal(
            Error "HIR047 active cleanup owner escapes return",
            Hir.verify builtins { hir with Bodies = bodies }
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``SmallList Set retains consuming index availability``() =
        let source =
            "module Main; @move_only struct Payload { Value: i32; } func Index(take value: Payload): usize { return 0; } func Run(): Payload fails Rejected[Payload,BoundsError] { var items = SmallList[Payload, 1].Create(); let first = Payload { Value: 11 }; let second = Payload { Value: 42 }; return try items.Set(Index(take first), take second); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempKernelSourcePackage source
        let output = Path.Combine(root, "out")
        Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get |> ignore

        let packages =
            [ "Buk.Std.Kernel", true; "Buk.Std.Memory", true ]
            |> List.map (fun (package, direct) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), direct)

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
            "module Main; @move_only struct Payload { Value: i32; } func Index(take value: Payload): usize { return 0; } func Run(): Payload fails Rejected[Payload,BoundsError] { var items = SmallList[Payload, 1].Create(); let value = Payload { Value: 42 }; return items.Set(Index(take value), take value); } export func Main(): i32 { return 42; }"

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
            $"module Main; {attribute} struct Holder {{ Value: i32; func Consume({mode}self): i32 {{ return self.Value; }} }} func PassView(value: View[Holder]): View[Holder] {{ return value; }} func Read(value: View[Holder]): i32 {{ return PassView(value).Consume(); }} export func Main(): i32 {{ return 42; }}"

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
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Make(): Resource fails i32 {{ {ending} }} func Consume(take value: Resource): i32 {{ let answer = value.Value; value.Close(); return answer; }} export func Main(): i32 {{ return Consume(try attempt Make()) catch {{ error => error, }}; }}"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "Native")>]
    [<InlineData("struct Holder { Value: i32; func Read(self): i32 { return self.Value; } }", "Read()")>]
    [<InlineData("struct Holder { Value: i32; func Echo[T](self, value: T): T requires T: Copy { return value; } }",
                 "Echo(42)")>]
    [<InlineData("interface Reader { func Read(self): i32; } struct Holder { Value: i32; } conform Holder to Reader { func Read(self): i32 { return self.Value; } }",
                 "Read()")>]
    member _.``general method receiver binds its consuming operand once``(declarations: string, methodCall: string) =
        let source =
            $"module Main; {declarations} func Pass(take value: Holder): Holder {{ return take value; }} export func Main(): i32 {{ let holder = Holder {{ Value: 42 }}; return Pass(take holder).{methodCall}; }}"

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
            $"module Main; struct Holder {{ Value: i32; func Read(self, later: i32): i32 {{ return 0; }} }} func Pass(take value: Holder): Holder {{ return take value; }} func Later(): i32 fails i32 {{ {ending} }} export func Main(): i32 {{ let holder = Holder {{ Value: 7 }}; return Pass(take holder).Read(Later()) catch {{ error => error, }}; }}"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) source with
        | Ok _ -> failwith "owning receiver transfer preceded a later argument exit"
        | Error diagnostics ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``general method receiver keeps its consumed input retired``() =
        let source =
            "module Main; struct Holder { Value: i32; func Read(self): i32 { return self.Value; } } func Pass(take value: Holder): Holder { return take value; } export func Main(): i32 { let holder = Holder { Value: 42 }; let result = Pass(take holder).Read(); return holder.Value; }"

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
                | BoundFlow.RequiresOwnedValue _ ->
                    demands.Add "value"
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
            $"module Main; enum E {{ Bad }} union Result[T,F] {{ Ok(T), Err(F) }} @must_drop struct R {{ @cleanup func Close(take self) {{ return; }} }} func Maybe(): i32 fails E {{ fail E.Bad; }} func Consume(code: i32, take value: R): i32 {{ value.Close(); return code; }} func Recover(take value: R): i32 {{ value.Close(); return 42; }} func Run(take value: R): i32 {{ {body} }} export func Main(): i32 {{ return 42; }}"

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
            $"module Main; enum E {{ Bad }} @must_drop struct R {{ @cleanup func Close(take self) {{ return; }} }} func Maybe(): i32 fails E {{ fail E.Bad; }} func Consume(code: i32, take value: R): i32 {{ value.Close(); return code; }} func Recover(take value: R): i32 {{ value.Close(); return 42; }} func Run(take incoming: R): i32 {{ {binding} return Consume(Maybe(), take {owner}) catch {{ .Bad => Recover(take {owner}), }}; }} export func Main(): i32 {{ return 42; }}"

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
    [<InlineData("let values = (try Make(), Later());")>]
    [<InlineData("let value = Observe(try Make(), Later());")>]
    [<InlineData("let value = Outcome.Pair(try Make(), Later());")>]
    member _.``fresh nested storage result requires disposition before later calls``(construction: string) =
        let source =
            $"module Main; struct Wrapper {{ Values: List[i32]; }} union Outcome {{ Pair(Wrapper, i32) }} func Make(in storage: Allocator): Wrapper fails AllocError {{ return Wrapper {{ Values: try List[i32].Create(1) }}; }} func Later(): i32 {{ return 42; }} func Observe(value: Wrapper, code: i32): i32 {{ return code; }} func Run(in storage: Allocator): i32 fails AllocError {{ {construction} return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
        | Ok _ -> failwith "nested storage result crossed later call without disposition"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let values: [List[i32]; 2] = [try List[i32].Create(1), try List[i32].Create(1)];")>]
    [<InlineData("let values = (try List[i32].Create(1), try List[i32].Create(1));")>]
    [<InlineData("let values = Pair { First: try List[i32].Create(1), Second: try List[i32].Create(1) };")>]
    [<InlineData("let values = Pair { First: try List[i32].Create(1), Second: panic };")>]
    member _.``fresh storage prefix rejects before a later controlled exit``(construction: string) =
        let source =
            $"module Main; struct Pair {{ First: List[i32]; Second: List[i32]; }} func Run(in storage: Allocator): i32 fails AllocError {{ {construction} return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
        | Ok _ -> failwith "fresh storage prefix was admitted without disposition"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``HIR rejects fresh storage array prefix independently``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Run(in storage: Allocator): i32 fails AllocError { let first = try List[i32].Create(1); let second = try List[i32].Create(1); let values: [List[i32]; 2] = [take first, take second]; return 42; } export func Main(): i32 { return 42; }"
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
                "module Main; union Option[T] { None, Some(T) } func Initialize(index: usize): i32 { return 42; } func Run(values: Span[i32], in storage: Allocator): i32 fails AllocError { let items = try OwnedArray[i32].Create(1, Initialize); let index: usize = 0; let found: Option[View[i32]] = values.GetChecked(index); return 42; } export func Main(): i32 { return 42; }"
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
                    | (MirInitializeLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) | MirStoreLocal(local,
                                                                                                           ({ Kind = MirInvokeSuccess _ } as value))) ->
                        Some(local, value)
                    | _ -> None)

            match fresh with
            | None -> function'
            | Some(owner, freshValue) ->
                let instruction =
                    function
                    | (MirInitializeLocal(local, _) | MirStoreLocal(local, _)) when local = owner -> None
                    | MirStorageReclaim place when place.Root = owner -> None
                    | MirRetireLocal(local, _) when local = owner -> None
                    | (MirInitializeLocal(local, ({ Kind = MirBinary(_, MirSpanGetChecked, index) } as value)) | MirStoreLocal(local,
                                                                                                                               ({ Kind = MirBinary(_,
                                                                                                                                                   MirSpanGetChecked,
                                                                                                                                                   index) } as value))) ->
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
                "module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Make(): R [noalloc, no_panic, no_trap] { return R { Value: 1 }; } func Consume(take owner: R, code: i32): i32 { owner.Close(); return code; } func Run(stop: bool): i32 { if stop { panic; } return Consume(Make(), 42); } export func Main(): i32 { return Run(false); }"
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
                                    | (MirInitializeLocal(local, result) | MirStoreLocal(local, result)) ->
                                        MirStoreLocal(local, value result)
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
                                                | (MirInitializeLocal(local, call) | MirStoreLocal(local, call)) when
                                                    (fresh call).IsSome
                                                    ->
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
                "module Main; func Initialize(index: usize): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { var count: usize = 0; let items = try OwnedArray[i32].Create(1, Initialize); return 42; } export func Main(): i32 { return 42; }"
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
                                                | (MirInitializeLocal(_,
                                                                      ({ Kind = MirInvokeSuccess _
                                                                         Type = owner } as value)) | MirStoreLocal(_,
                                                                                                                   ({ Kind = MirInvokeSuccess _
                                                                                                                      Type = owner } as value))) when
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
                                                | (MirInitializeLocal(local, _) | MirStoreLocal(local, _))
                                                | MirSnapshotLocal(local, _)
                                                | MirRetireLocal(local, _) when ownerLocals.Contains local -> []
                                                | MirStorageReclaim place when ownerLocals.Contains place.Root -> []
                                                | other -> [ other ]) }) }) }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(changed)

        match result with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "fresh storage result escaped"

    [<Fact; Trait("Category", "Native")>]
    member _.``materialized resource owner survives nonexiting match``() =
        let source =
            "module Main; @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Make(): R [noalloc, no_panic, no_trap] { return R { Value: 1 }; } func Consume(take owner: R, code: i32): i32 { owner.Close(); return code; } export func Main(): i32 { use owner = Make(); let code = match false { true => 0, false => 42, }; return Consume(take owner, code); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership before later exiting operand remains rejected``() =
        let source =
            "module Main; enum E { Bad } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Later(): i32 fails E { fail E.Bad; } func Consume(take owner: Resource, code: i32): i32 { owner.Close(); return code; } func Run(): i32 fails E { use owner = Resource { Value: 1 }; return Consume(take owner, try Later()); } export func Main(): i32 { return 42; }"

        Assert.True(Helpers.bind source |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``initialized prefix panic narrows with concrete interface specialization``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Readable { func Read(): i32; } struct Answer { Value: i32; } conform Answer to Readable { func Read(): i32 { return 42; } } func Initialize[T](index: usize): i32 requires T: Readable { return T.Read(); } func Run(in storage: Allocator): i32 fails AllocError { let items = try OwnedArray[i32].Create(1, Initialize[Answer]); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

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
                "module Main; func Initialize(change counter: i32, index: usize): i32 { counter = 1; panic; } func Run(in storage: Allocator): i32 fails AllocError { var counter = 0; let items = try OwnedArray[i32].Create(3, [change counter] |index| Initialize(change counter, index)); return 42; } export func Main(): i32 { return 42; }"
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
                "module Main; func RepeatTaken(take captured: i32, index: usize): i32 { return captured; } func Initialize(change counter: i32, index: usize): i32 { counter = 1; return 42; } func Run(in storage: Allocator): i32 fails AllocError { var counter = 0; let items = try OwnedArray[i32].Create(3, [change counter] |index| Initialize(change counter, index)); return 42; } export func Main(): i32 { return 42; }"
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
            "module Main; enum E { Bad } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } "
            + "func Earlier(): i32 fails E { "
            + (if fails then "fail E.Bad;" else "return 42;")
            + " } "
            + "func Consume(code: i32, take owner: Resource): i32 { owner.Close(); return code; } "
            + "func Run(): i32 fails E { use owner = Resource { Value: 1 }; return Consume(try Earlier(), take owner); } export func Main(): i32 { return Run() catch { .Bad => 42, }; }"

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
                "module Main; func Observe(value: "
                + arrayType
                + "): i32 { return 42; } export func Main(): i32 { return 42; }"
            )

        match Abi.plan Helpers.target ready with
        | Error message -> Assert.Contains("ABI011", message)
        | Ok _ -> failwith "hostile inline extent reached emission"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``zero size aggregate fields retain logical layout cost``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Zero { Items: [i32; 0]; } struct Pair { A: Zero; B: Zero; } func Observe(value: [Pair; 65536]): i32 { return 42; } export func Main(): i32 { return 42; }"

        match Abi.plan Helpers.target ready with
        | Error message -> Assert.Contains("ABI011", message)
        | Ok _ -> failwith "zero size aggregate erased logical places"

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData(0)>]
    [<InlineData(65536)>]
    member _.``inline layout accepts admitted logical extent boundary``(extent: int) =
        let ready =
            Helpers.codegenReadySource
                $"module Main; func Observe(value: [i32; {extent}]): i32 {{ return 42; }} export func Main(): i32 {{ return 42; }}"

        let planned = Abi.plan Helpers.target ready |> Helpers.get
        Assert.True(Abi.verify planned)

    [<Fact; Trait("Category", "Native")>]
    member _.``zero capacity SmallList preserves rejected ownership``() =
        let source =
            "module Main; func Run(): i32 fails Rejected[i32,CapacityError] { var items = SmallList[i32, 0].Create(); if items.Count() != 0 { return 1; } if items.Capacity() != 0 { return 2; } try items.Add(42); return 3; } export func Main(): i32 { return Run() catch { failure => failure.Value, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
