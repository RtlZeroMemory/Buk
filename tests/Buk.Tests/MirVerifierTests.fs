namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

type MirTests() =
    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``compiler suspension primitive authority cannot be forged``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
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
                            CompilerPrimitive = Some SuspendExecution }) }

        let assertPrimitiveAuthorityRejected result =
            match result with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged compiler primitive authority reached verified HIR"

        Hir.verify builtins forgedHir |> assertPrimitiveAuthorityRejected

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    CompilerPrimitive = Some SuspendExecution }) })
                generic
        with
        | Error message -> Assert.Contains("MIR063", message)
        | Ok _ -> failwith "forged compiler primitive reached specialization"

        let package = "trusted_runtime"

        let declaration =
            Ffi.trustedFunctionKey package "Trusted.Runtime" "SuspendExecutionOnce"

        let authority =
            Ffi.grantTrusted true package (Map.ofList [ declaration, TrustedSuspendExecution ]) "test receipt"
            |> Helpers.get

        let trustedHir =
            Helpers.parse
                "module Trusted.Runtime; export trusted func SuspendExecutionOnce(i32 value): i32 { return value; }"
            |> Binding.bindPackageModule package None (Some authority) context
            |> Helpers.get
            |> fun bound -> Hir.lower { Module = bound; Main = None }

        let trustedBody = trustedHir.Bodies |> List.exactlyOne

        Hir.verifyLibrary
            builtins
            { trustedHir with
                Bodies =
                    [ { trustedBody with
                          OwnerTypeId = Some builtins.I32 } ] }
        |> assertPrimitiveAuthorityRejected

        Hir.verifyLibrary
            builtins
            { trustedHir with
                CExports = [ trustedBody.FunctionId, "park" ] }
        |> assertPrimitiveAuthorityRejected

        let rejectHir transform =
            Hir.verifyLibrary
                builtins
                { trustedHir with
                    Bodies = [ transform trustedBody ] }
            |> assertPrimitiveAuthorityRejected

        rejectHir (fun body -> { body with Parameters = [] })

        rejectHir (fun body ->
            { body with
                Parameters = body.Parameters |> List.map (fun parameter -> { parameter with Mode = Take }) })

        rejectHir (fun body -> { body with ResultType = builtins.U32 })

        rejectHir (fun body ->
            { body with
                FailureType = Some builtins.I32 })

        rejectHir (fun body -> { body with Pure = false })

        rejectHir (fun body ->
            { body with
                Effects = Set.singleton EffectDomain.Io })

        rejectHir (fun body -> { body with Statements = [] })

        let trustedGeneric =
            trustedHir
            |> Hir.verifyLibrary builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rejected transform =
            match Pipeline.tryAdmitSemanticGenericUnchecked transform trustedGeneric with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "invalid compiler primitive shape reached specialization"

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            OwnerTypeId = Some builtins.I32 }) })

        rejected (fun body ->
            { body with
                CExports = [ trustedBody.FunctionId, "park" ] })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with Parameters = [] }) })

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            ResultType = builtins.U32 }) })

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            FailureType = Some builtins.I32 }) })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with NoAlloc = false }) })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with Blocks = [] }) })

    [<Fact; Trait("Category", "Callable")>]
    member _.``callable widening cannot invent noalloc``() =
        match
            Helpers.bind
                "module Main; func Value(): i32 { return 42; } func Apply(func action(): i32 [noalloc]): i32 { return action(); } export func Main(): i32 { let broad: scoped func(): i32 = Value; return Apply(broad); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | Ok _ -> failwith "broad callable was strengthened to noalloc"

    [<Fact; Trait("Category", "Callable")>]
    member _.``unsafe callable identity and invocation remain explicit``() =
        let source body =
            "module Main; unsafe func Value(): i32 { return 42; } export func Main(): i32 { "
            + body
            + " }"

        match Helpers.bind (source "let action: scoped func(): i32 = Value; return 0;") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "unsafe target became a safe callable"

        match Helpers.bind (source "let action: unsafe scoped func(): i32 = Value; return action();") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM240")
        | Ok _ -> failwith "unsafe callable invoked without a reason"

        Helpers.bind (
            source
                "let action: unsafe scoped func(): i32 = Value; unsafe \"the target contract is accepted by this test\" { return action(); }"
        )
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``callable address effects are authenticated by HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Value(): i32 { if false { panic; } return 42; } export func Main(): i32 { let action: scoped func(): i32 = Value; return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let strengthenHir (program: HirProgram) =
            let mutable changed = false

            let types =
                program.Types
                |> List.map (fun (definition: HirTypeDefinition) ->
                    match definition.Kind with
                    | HirCallable contract ->
                        changed <- true

                        { definition with
                            Kind = HirCallable { contract with NoPanic = true } }
                    | _ -> definition)

            Assert.True(changed)
            { program with Types = types }

        Assert.Equal(Error "HIR060 invalid function-pointer address", Hir.verify builtins (strengthenHir hir))

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let strengthenMir (body: UncheckedMir) =
            let mutable changed = false

            let types =
                body.Types
                |> List.map (fun (definition: MirTypeDefinition) ->
                    match definition.Kind with
                    | MirCallable contract ->
                        changed <- true

                        { definition with
                            Kind = MirCallable { contract with NoPanic = true } }
                    | _ -> definition)

            Assert.True(changed)
            { body with Types = types }

        match Pipeline.tryAdmitSemanticGenericUnchecked strengthenMir generic with
        | Error problem -> Assert.Contains("MIR078", problem)
        | Ok _ -> failwith "MIR callable address exceeded its no_panic contract"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``unsafe callable addresses are authenticated by HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; unsafe func Value(): i32 { return 42; } export func Main(): i32 { let action: unsafe scoped func(): i32 = Value; return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let eraseUnsafe (types: HirTypeDefinition list) =
            types
            |> List.map (fun definition ->
                match definition.Kind with
                | HirCallable contract when contract.UnsafeCallerObligation ->
                    { definition with
                        Kind =
                            HirCallable
                                { contract with
                                    UnsafeCallerObligation = false } }
                | _ -> definition)

        Assert.Equal(
            Error "HIR060 invalid function-pointer address",
            Hir.verify
                builtins
                { hir with
                    Types = eraseUnsafe hir.Types }
        )

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let eraseMirUnsafe (body: UncheckedMir) =
            { body with
                Types =
                    body.Types
                    |> List.map (fun definition ->
                        match definition.Kind with
                        | MirCallable contract when contract.UnsafeCallerObligation ->
                            { definition with
                                Kind =
                                    MirCallable
                                        { contract with
                                            UnsafeCallerObligation = false } }
                        | _ -> definition) }

        match Pipeline.tryAdmitSemanticGenericUnchecked eraseMirUnsafe generic with
        | Error problem -> Assert.Contains("MIR078", problem)
        | Ok _ -> failwith "MIR callable address lost its unsafe caller obligation"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``callable ownership and closed thunk capture modes are authenticated``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; export func Main(): i32 { let answer = 42; let action: scoped func(): i32 = [answer] || answer; return action(); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(
            Hir.verify
                builtins
                { hir with
                    Types =
                        hir.Types
                        |> List.map (fun definition ->
                            match definition.Kind with
                            | HirCallable _ -> { definition with MoveOnlyRoot = true }
                            | _ -> definition) }
            |> Result.isError
        )

        let mutable hirChanged = false

        let forgeHirCapture (expression: HirExpression) =
            match expression.Kind with
            | HirClosedThunk(target, captures, resultType, failureType) ->
                let captures =
                    captures
                    |> List.map (fun (field, capture) ->
                        match capture.Kind with
                        | HirPass(index, _, _, cleanup, nested) ->
                            hirChanged <- true

                            field,
                            { capture with
                                Kind = HirPass(index, Take, true, cleanup, nested) }
                        | _ -> field, capture)

                { expression with
                    Kind = HirClosedThunk(target, captures, resultType, failureType) }
            | _ -> expression

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, mutable', value, origin) ->
                                        HirLocalDeclaration(local, mutable', forgeHirCapture value, origin)
                                    | statement -> statement) }) }

        Assert.True(hirChanged)
        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Types =
                            body.Types
                            |> List.map (fun definition ->
                                match definition.Kind with
                                | MirCallable _ -> { definition with MoveOnlyRoot = true }
                                | _ -> definition) })
                generic
            |> Result.isError
        )

        let mutable mirChanged = false

        let forgeMirCapture (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                let captures =
                    captures
                    |> List.map (fun (field, capture) ->
                        match capture.Kind with
                        | MirPass(index, _, _, cleanup, nested) ->
                            mirChanged <- true

                            field,
                            { capture with
                                Kind = MirPass(index, Take, true, cleanup, nested) }
                        | _ -> field, capture)

                { value with
                    Kind = MirClosedThunk(target, captures, resultType, failureType, cleanup) }
            | _ -> value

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
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeMirCapture value)
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic |> Result.isError)
        Assert.True(mirChanged)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``CodegenReady authenticates closure environment cleanup plans``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let validReady =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Alternate(take Resource value) [noalloc, no_panic, no_trap] { value.Close(); return; } func Consume(take Resource value): i32 { let result = value.Value; value.Close(); return result; } export func Main(): i32 { use first = Resource { Value: 20 }; use second = Resource { Value: 22 }; let action: scoped func take(): i32 = [take first, take second] || Consume(take first) + Consume(take second); return action(); }"

        let valid = Pipeline.value validReady

        let captures, cleanup =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, cleanup) }) when
                    cleanup.Actions.Length > 1
                    ->
                    Some(captures, cleanup)
                | _ -> None)

        let expectedCleanupOrder = captures |> List.map fst |> List.rev

        let actualCleanupOrder =
            cleanup.Actions
            |> List.collect (function
                | MirClosureDeferredThunk(_, captures) ->
                    captures
                    |> List.choose (fun (field, mode, _) -> if mode = Take then Some field else None)
                | MirClosureStaticCleanup(field, _, _)
                | MirClosureIntrinsicCleanup(field, _, _)
                | MirClosureCallableCleanup(field, _) -> [ field ])

        Assert.Equal<FieldId list>(expectedCleanupOrder, actualCleanupOrder)

        let mutable changed = false

        let omitCleanup (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) when
                not cleanup.Actions.IsEmpty || not cleanup.Reclaims.IsEmpty
                ->
                changed <- true

                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { Origins = []
                              Actions = []
                              Reclaims = [] }
                        ) }
            | _ -> value

        let forged =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, omitCleanup value)
                                                | instruction -> instruction) }) }) }

        Assert.True(changed)

        match Pipeline.tryAdmitUnchecked builtins forged with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted an omitted closure cleanup plan"

        let mutable reordered = false

        let reorderCleanup (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) when cleanup.Actions.Length > 1 ->
                reordered <- true

                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { cleanup with
                                Actions = List.rev cleanup.Actions }
                        ) }
            | _ -> value

        let reorderedBody =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, reorderCleanup value)
                                                | instruction -> instruction) }) }) }

        Assert.True(reordered)
        Assert.True(Pipeline.tryAdmitUnchecked builtins reorderedBody |> Result.isError)

        let originalCleanupTarget, cleanupType =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(_, { Kind = MirClosedThunk(_, _, _, _, cleanup) }) ->
                    cleanup.Actions
                    |> List.tryPick (function
                        | MirClosureStaticCleanup(_, typeId, target) -> Some(target, typeId)
                        | _ -> None)
                | _ -> None)
            |> List.head

        let alternateCleanupTarget =
            valid.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> originalCleanupTarget
                && function'.Parameters |> List.map _.Mode = [ Take ]
                && function'.Parameters |> List.map _.Type = [ cleanupType ]
                && function'.ResultType = builtins.Unit
                && function'.FailureType.IsNone)
            |> _.FunctionId

        let forgeCleanupAction rewrite (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { cleanup with
                                Actions = cleanup.Actions |> List.map rewrite }
                        ) }
            | _ -> value

        let forgeBody rewrite =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeCleanupAction rewrite value)
                                                | instruction -> instruction) }) }) }

        let substitutedTarget =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) when target = originalCleanupTarget ->
                    MirClosureStaticCleanup(field, typeId, alternateCleanupTarget)
                | action -> action)

        match Pipeline.tryAdmitUnchecked builtins substitutedTarget with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted a same-signature closure cleanup target substitution"

        let coordinatedTargetSubstitution =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) when target = originalCleanupTarget ->
                    MirClosureStaticCleanup(field, typeId, alternateCleanupTarget)
                | action -> action)

        let coordinatedTargetSubstitution =
            { coordinatedTargetSubstitution with
                Functions =
                    coordinatedTargetSubstitution.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(target,
                                                                                         captures,
                                                                                         resultType,
                                                                                         failureType,
                                                                                         cleanup) } as value)) ->
                                                    let origins =
                                                        cleanup.Origins
                                                        |> List.map (fun (cleanupId, action) ->
                                                            cleanupId,
                                                            match action with
                                                            | MirClosureStaticCleanup(field, typeId, target) when
                                                                target = originalCleanupTarget
                                                                ->
                                                                MirClosureStaticCleanup(
                                                                    field,
                                                                    typeId,
                                                                    alternateCleanupTarget
                                                                )
                                                            | other -> other)

                                                    MirStoreLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    target,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    { cleanup with Origins = origins }
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> coordinatedTargetSubstitution) validReady with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "sealed authority admitted coordinated closure cleanup origin and target forgery"

        let substitutedKind =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) ->
                    MirClosureDeferredThunk(target, [ field, Take, typeId ])
                | action -> action)

        match Pipeline.tryAdmitUnchecked builtins substitutedKind with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted a static-to-deferred closure cleanup substitution"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``implicit closure captures beneath await are rewritten to thunk parameters``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self, i32 value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped func take(): i32 suspends; func Run[T](T waiter): i32 requires T: Waiter { let captured = 42; let action: Work = || await T.Wait(waiter, captured); return await action(); } export func Main(): i32 { return 42; }"
        |> Pipeline.value
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``CodegenReady rejects captured closure environments outside frame-backed locals``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let captured = 41; let action: scoped func(): i32 = [captured] || captured; let resumed = await waiter.Wait(); return action() + resumed; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let capturedClosure =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(_, ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) when not captures.IsEmpty ->
                    Some value
                | _ -> None)

        let expectAsyncRejection description rewrite =
            let forged = rewrite valid

            match Pipeline.tryAdmitUnchecked builtins forged with
            | Error problem -> Assert.Contains("MIR051", problem)
            | Ok _ -> failwith $"CodegenReady admitted captured closure environment through {description}"

        expectAsyncRejection "a nested fixed-array value" (fun body ->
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
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) when
                                                    not captures.IsEmpty
                                                    ->
                                                    MirStoreLocal(
                                                        local,
                                                        { Kind = MirFixedArrayValue [ value ]
                                                          Type = value.Type }
                                                    )
                                                | instruction -> instruction) }) }) })

        expectAsyncRejection "a field store" (fun body ->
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
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) when
                                                    not captures.IsEmpty
                                                    ->
                                                    MirStoreField(local, [], value)
                                                | instruction -> instruction) }) }) })

        expectAsyncRejection "a terminator return" (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if
                            function'.Execution = Suspending
                            && (function'.Blocks
                                |> List.exists (fun block ->
                                    block.Instructions
                                    |> List.exists (function
                                        | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                                            not captures.IsEmpty
                                        | _ -> false)))
                        then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Terminator = Some(MirReturn capturedClosure) }
                                        else
                                            block) }
                        else
                            function') })

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``captured closures used by immediate Direct calls remain valid in suspending bodies``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Apply(func action(): i32): i32 { return action(); } func Run(erased Waiter waiter): i32 { let captured = 20; let before = Apply([captured] || captured); let resumed = await waiter.Wait(); return before + Apply([captured] || captured + 22) + resumed - 42; } export func Main(): i32 { return 42; }"
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``async frame rejects conflicting retained closure layouts``() =
        let admitted =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let captured = 41; let action: scoped func(): i32 = [captured] || captured; let resumed = await waiter.Wait(); return action() + resumed; } export func Main(): i32 { return 42; }"

        let ready = Pipeline.value admitted
        let builtins = Pipeline.builtins admitted

        let run =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    block.Instructions
                    |> List.exists (function
                        | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) -> not captures.IsEmpty
                        | _ -> false)))

        let forged =
            { run with
                Blocks =
                    run.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions =
                                block.Instructions
                                |> List.collect (function
                                    | MirStoreLocal(local,
                                                    ({ Kind = MirClosedThunk(target,
                                                                             (field, capture) :: captures,
                                                                             resultType,
                                                                             failureType,
                                                                             cleanup) } as stored)) ->
                                        let conflicting =
                                            { stored with
                                                Kind =
                                                    MirClosedThunk(
                                                        target,
                                                        (field, { capture with Type = builtins.I64 }) :: captures,
                                                        resultType,
                                                        failureType,
                                                        cleanup
                                                    ) }

                                        [ MirStoreLocal(local, stored); MirStoreLocal(local, conflicting) ]
                                    | instruction -> [ instruction ]) }) }

        let forgedReady =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = forged.FunctionId then
                            forged
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked builtins forgedReady with
        | Error problem -> Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "CodegenReady admitted conflicting retained closure layouts"

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``sealed authority authenticates exact async cancellation cleanup and reclaim plans``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Alternate(take Resource value) [noalloc, no_panic, no_trap] { value.Close(); return; } func Consume(take Box[i32] box): i32 { return 1; } func Run(erased Waiter waiter, in: Allocator storage): i32 fails AllocError { use firstResource = Resource { Value: 1 }; use secondResource = Resource { Value: 2 }; let firstBox = Box[i32].Create(20); let secondBox = Box[i32].Create(22); let resumed = await waiter.Wait(); firstResource.Close(); secondResource.Close(); return Consume(take firstBox) + Consume(take secondBox) + resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, plan =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        if
                            point.Cancellation.Actions.Length >= 2
                            && point.Cancellation.Reclaims.Length >= 2
                        then
                            Some(function'.FunctionId, point.Cancellation)
                        else
                            None)))

        let originalCleanupTarget, cleanupType =
            plan.Actions
            |> List.pick (function
                | MirStaticCleanup(_, typeId, cleanup) -> Some(cleanup, typeId)
                | _ -> None)

        let alternateCleanupTarget =
            body.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> originalCleanupTarget
                && (function'.Parameters |> List.map _.Mode) = [ Take ]
                && (function'.Parameters |> List.map _.Type) = [ cleanupType ]
                && function'.ResultType = (Pipeline.builtins ready).Unit
                && function'.FailureType.IsNone)
            |> _.FunctionId

        let forge rewrite =
            fun (current: UncheckedMir) ->
                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewrite point.Cancellation
                                                        InvokeCancellation =
                                                            point.InvokeCancellation |> Option.map rewrite }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewrite cancellation,
                                                                invokeCancellation |> Option.map rewrite
                                                            )
                                                        | instruction -> instruction) }) }) }

        let exactRejection description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted {description} cancellation forgery"

        exactRejection "omitted cleanup" (fun current ->
            { current with
                Origins = []
                Actions = [] })

        exactRejection "extra cleanup" (fun current ->
            let _, action = current.Origins.Head

            let extraId =
                current.Origins
                |> List.choose (function
                    | MirRegisteredCleanup cleanupId, _ -> Some(CleanupId.value cleanupId)
                    | _ -> None)
                |> List.append [ 0 ]
                |> List.max
                |> fun value -> MirRegisteredCleanup(CleanupId.create (value + 1000000))

            { current with
                Origins = current.Origins @ [ extraId, action ]
                Actions = current.Actions @ [ action ] })

        exactRejection "reordered cleanup" (fun current ->
            { current with
                Origins = List.rev current.Origins
                Actions = List.rev current.Actions })

        exactRejection "same-signature cleanup target substitution" (fun current ->
            let replace =
                function
                | MirStaticCleanup(local, typeId, cleanup) when cleanup = originalCleanupTarget ->
                    MirStaticCleanup(local, typeId, alternateCleanupTarget)
                | action -> action

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (cleanupId, action) -> cleanupId, replace action)
                Actions = current.Actions |> List.map replace })

        exactRejection "omitted storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = []
                Reclaims = [] })

        exactRejection "extra storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = current.ReclaimOrigins @ [ current.ReclaimOrigins.Head ]
                Reclaims = current.Reclaims @ [ current.Reclaims.Head ] })

        exactRejection "reordered storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = List.rev current.ReclaimOrigins
                Reclaims = List.rev current.Reclaims })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates distinct same-type ownership sites``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } interface Waiter { func Wait(self, take Resource first, take Resource second): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Resource first, take Resource second): i32 { return await waiter.Wait(take first, take second); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, plan =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        let canonical =
                            point.Cancellation.Origins
                            |> List.choose (function
                                | MirCanonicalLocalCleanup(local, typeId), action -> Some(local, typeId, action)
                                | _ -> None)

                        if canonical.Length = 2 then
                            Some(function'.FunctionId, point.Cancellation)
                        else
                            None)))

        let forge rewrite =
            fun (current: UncheckedMir) ->
                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewrite point.Cancellation }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewrite cancellation,
                                                                invokeCancellation
                                                            )
                                                        | instruction -> instruction) }) }) }

        let reject description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted {description} canonical rollback forgery"

        let canonical =
            plan.Origins
            |> List.choose (function
                | MirCanonicalLocalCleanup(local, typeId), action -> Some(local, typeId, action)
                | _ -> None)

        Assert.Equal(2, canonical.Length)
        Assert.Equal(2, canonical |> List.map (fun (local, _, _) -> local) |> Set.ofList |> Set.count)

        let rollbackType = canonical.Head |> fun (_, typeId, _) -> typeId

        let expectedRollbackOrder =
            body.Functions
            |> List.find (fun function' -> function'.FunctionId = target)
            |> _.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Take && parameter.Type = rollbackType then
                    Some parameter.LocalId
                else
                    None)
            |> List.rev

        Assert.Equal<LocalId list>(expectedRollbackOrder, canonical |> List.map (fun (local, _, _) -> local))

        reject "wrong ownership site" (fun current ->
            let local, typeId, _ = canonical.Head

            let replacement =
                MirCanonicalLocalCleanup(LocalId.create (LocalId.value local + 1000000), typeId)

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup(actual, _) when actual = local -> replacement, action
                        | _ -> origin, action) })

        reject "duplicated same-type ownership site" (fun current ->
            let firstOrigin, _ =
                current.Origins
                |> List.find (
                    fst
                    >> function
                        | MirCanonicalLocalCleanup _ -> true
                        | _ -> false
                )

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup _ -> firstOrigin, action
                        | _ -> origin, action) })

        reject "swapped ownership-site actions" (fun current ->
            let canonicalActions =
                current.Origins
                |> List.choose (function
                    | MirCanonicalLocalCleanup _, action -> Some action
                    | _ -> None)
                |> List.rev

            let mutable index = 0

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup _ ->
                            let replacement = canonicalActions[index]
                            index <- index + 1
                            origin, replacement
                        | _ -> origin, action) })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates a field-qualified ownership place``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } struct Holder { Resource Value; } interface Waiter { func Wait(self, take Resource value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Holder holder): i32 { return await waiter.Wait(take holder.Value); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, place =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.Cancellation.Origins
                        |> List.tryPick (function
                            | MirCanonicalPlaceCleanup place, MirStaticPlaceCleanup(actionPlace, _) when
                                place = actionPlace
                                ->
                                Some(function'.FunctionId, place)
                            | _ -> None))))

        Assert.Single(place.FieldPath) |> ignore

        let forge rewrite =
            fun (current: UncheckedMir) ->
                let rewritePlan (plan: MirCancellationPlan) =
                    { plan with
                        Origins =
                            plan.Origins
                            |> List.map (fun (origin, action) ->
                                match origin, action with
                                | MirCanonicalPlaceCleanup actual, MirStaticPlaceCleanup(actionPlace, cleanup) when
                                    actual = place && actionPlace = place
                                    ->
                                    let replacement = rewrite place
                                    MirCanonicalPlaceCleanup replacement, MirStaticPlaceCleanup(replacement, cleanup)
                                | _ -> origin, action)
                        Actions =
                            plan.Actions
                            |> List.map (function
                                | MirStaticPlaceCleanup(actual, cleanup) when actual = place ->
                                    MirStaticPlaceCleanup(rewrite place, cleanup)
                                | action -> action) }

                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewritePlan point.Cancellation
                                                        InvokeCancellation =
                                                            point.InvokeCancellation |> Option.map rewritePlan }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewritePlan cancellation,
                                                                invokeCancellation |> Option.map rewritePlan
                                                            )
                                                        | instruction -> instruction) }) }) }

        let reject description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted a forged rollback {description}"

        reject "field path" (fun current ->
            let owner, field = current.FieldPath.Head

            { current with
                FieldPath = [ owner, FieldId.create (FieldId.value field + 1000000) ] })

        reject "field type" (fun current ->
            { current with
                Type = TypeId.create (TypeId.value current.Type + 1000000) })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates a field-qualified storage reclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Holder { List[i32] Value; } interface Waiter { func Wait(self, take List[i32] value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Holder holder): i32 { return await waiter.Wait(take holder.Value); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let reclaim =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.Cancellation.Reclaims
                        |> List.tryFind (fun place -> not place.FieldPath.IsEmpty))))

        Assert.Single(reclaim.FieldPath) |> ignore

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``partial move with an owned sibling is rejected before rollback planning``() =
        let context = Helpers.semanticContext ()

        let result =
            Helpers.parse
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } struct Holder { Resource First; Resource Second; } interface Waiter { func Wait(self, take Resource value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Holder holder): i32 { return await waiter.Wait(take holder.First); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context

        match result with
        | Error diagnostics ->
            Assert.True(
                diagnostics
                |> List.exists (fun diagnostic ->
                    diagnostic.Id = "SEM124"
                    && diagnostic.Message = "field transfer requires consuming its single-field owner")
            )
        | Ok _ -> failwith "partial move with an owned sibling reached rollback planning"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``noalloc bodies cannot hide indirect allocation``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Value(): i32 { return 42; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { return Apply(Value); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let claimHirNoAlloc =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = hir.MainFunctionId.Value then
                            body
                        else
                            { body with NoAlloc = true }) }

        Assert.True(Hir.verify builtins claimHirNoAlloc |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = body.MainFunctionId.Value then
                                    function'
                                else
                                    { function' with NoAlloc = true }) })
                generic
        with
        | Error problem -> Assert.Contains("MIR059", problem)
        | Ok _ -> failwith "MIR noalloc body invoked an allocating callable"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged passing modes``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let valid =
            Helpers.codegenReadySource
                "module Main; func Identity(i32 value): i32 { return value; } export func Main(): i32 { return Identity(42); }"
            |> Pipeline.value

        let forged =
            let forgeValue (value: MirValue) =
                match value.Kind with
                | MirCall(target, [ argument ]) ->
                    let passed =
                        match argument.Kind with
                        | MirPass(_, _, _, _, nested) -> nested
                        | _ -> argument

                    { value with
                        Kind =
                            MirCall(
                                target,
                                [ { argument with
                                      Kind = MirPass(0, Take, false, None, passed) } ]
                            ) }
                | _ -> value

            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeValue value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(forgeValue value)
                                                | terminator -> terminator) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged retirement and mutable authority``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let moved =
            Helpers.codegenReadySource
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Pipeline.value

        let retiredLocal =
            moved.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirEvaluate { Kind = MirCall(_,
                                               [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }
                | MirStoreLocal(_,
                                { Kind = MirCall(_,
                                                 [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }) ->
                    Some local
                | _ -> None)

        let useAfterTake =
            { moved with
                Functions =
                    moved.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> moved.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                @ [ MirEvaluate
                                                        { Kind = MirLoadLocal retiredLocal
                                                          Type = builtins.I32 } ] }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins useAfterTake |> Result.isError)

        let changed =
            Helpers.codegenReadySource
                "module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Pipeline.value

        let immutableChange =
            { changed with
                Functions =
                    changed.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirDeclareLocal(local, true, type') ->
                                                    MirDeclareLocal(local, false, type')
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins immutableChange |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authenticates complete product retirement until CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @move_only struct Pair[T] { T Left; T Right; } func Add(i32 left, i32 right): i32 { return left + right; } func Consume(take Pair[i32] pair): i32 { return match pair { Pair { Left: left, Right: right } => Add(left, right), }; } export func Main(): i32 { return Consume(take Pair[i32] { Left: 20, Right: 22 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mapRetirement (change: MirInstruction list -> int -> MirInstruction list) (body: UncheckedMir) =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if changed then
                                    block
                                else
                                    match
                                        block.Instructions
                                        |> List.tryFindIndex (function
                                            | MirRetireLocal _ -> true
                                            | _ -> false)
                                    with
                                    | Some index ->
                                        changed <- true

                                        { block with
                                            Instructions = change block.Instructions index }
                                    | None -> block) })

            Assert.True(changed)
            { body with Functions = functions }

        let retirement (instructions: MirInstruction list) index =
            match instructions[index] with
            | MirRetireLocal(local, typeId) -> local, typeId
            | _ -> failwith "expected product retirement"

        let invalid changes =
            changes
            |> List.iteri (fun index change ->
                let actual =
                    Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement change) generic

                Assert.True(
                    Result.isError actual,
                    sprintf "hostile product-retirement mutation %d returned %A" index actual
                ))

        invalid
            [ fun instructions index ->
                  instructions
                  |> List.mapi (fun current instruction -> current, instruction)
                  |> List.choose (fun (current, instruction) ->
                      if current = index - 2 || current = index - 1 then
                          None
                      else
                          Some instruction)
              fun instructions index ->
                  let duplicate =
                      match instructions[index - 1] with
                      | MirStoreLocal(_, value) -> value
                      | _ -> failwith "expected field move"

                  instructions
                  |> List.mapi (fun current instruction ->
                      if current = index - 3 then
                          match instruction with
                          | MirStoreLocal(local, _) -> MirStoreLocal(local, duplicate)
                          | _ -> failwith "expected field move"
                      else
                          instruction)
              fun instructions index -> instructions |> List.insertAt (index - 4) instructions[index - 1]
              fun instructions index ->
                  let local, _ = retirement instructions index
                  instructions |> List.updateAt index (MirRetireLocal(local, builtins.I32))
              fun instructions index ->
                  let marker = instructions[index]
                  marker :: (instructions |> List.removeAt index) ]

        let postRetirementUse (instructions: MirInstruction list) index =
            let local, typeId = retirement instructions index

            instructions
            |> List.insertAt
                (index + 1)
                (MirEvaluate
                    { Kind = MirLoadLocal local
                      Type = typeId })

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement postRetirementUse) generic
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            function
            | MirRetireLocal _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR rejects overlapping aggregate retirement projections``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Inner { Token Value; } struct Outer { Inner Nested; i32 Count; } func DrainToken(take Token token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func DrainInner(take Inner inner): i32 [noalloc, no_panic, no_trap] { return match inner { Inner { Value: token } => DrainToken(take token), }; } func Consume(take Outer outer): i32 { return match outer { Outer { Nested: Inner { Value: token }, Count: count } => DrainToken(take token) + count, }; } export func Main(): i32 { return Consume(take Outer { Nested: Inner { Value: Token { Value: 20 } }, Count: 22 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge (body: UncheckedMir) =
            let outer = body.Types |> List.find (fun type' -> type'.Name = "Outer")
            let inner = body.Types |> List.find (fun type' -> type'.Name = "Inner")
            let nested = outer.Fields |> List.find (fun field -> field.Name = "Nested")

            let consume =
                body.Functions
                |> List.find (fun function' ->
                    function'.ResultType = builtins.I32
                    && (match function'.Parameters with
                        | [ { Mode = Take; Type = typeId } ] -> typeId = outer.TypeId
                        | _ -> false))

            let drainInner =
                body.Functions
                |> List.find (fun function' ->
                    function'.ResultType = builtins.I32
                    && (match function'.Parameters with
                        | [ { Mode = Take; Type = typeId } ] -> typeId = inner.TypeId
                        | _ -> false))

            let alias =
                [ yield!
                      body.Functions
                      |> List.collect (fun function' -> function'.Parameters |> List.map _.LocalId)
                  yield!
                      body.Functions
                      |> List.collect (fun function' -> function'.Blocks)
                      |> List.collect _.Instructions
                      |> List.choose (function
                          | MirDeclareLocal(local, _, _) -> Some local
                          | _ -> None) ]
                |> List.map LocalId.value
                |> List.max
                |> (+) 1
                |> LocalId.create

            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    if function'.FunctionId <> consume.FunctionId then
                        function'
                    else
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    if changed then
                                        block
                                    else
                                        match
                                            block.Instructions
                                            |> List.tryFindIndex (function
                                                | MirRetireLocal(_, typeId) -> typeId = outer.TypeId
                                                | _ -> false)
                                        with
                                        | None -> block
                                        | Some index ->
                                            changed <- true

                                            let owner =
                                                match block.Instructions[index] with
                                                | MirRetireLocal(local, _) -> local
                                                | _ -> failwith "expected retirement"

                                            let aliasValue =
                                                { Kind =
                                                    MirField(
                                                        { Kind = MirLoadLocal owner
                                                          Type = outer.TypeId },
                                                        nested.FieldId
                                                    )
                                                  Type = inner.TypeId }

                                            let consumeAlias =
                                                MirEvaluate
                                                    { Kind =
                                                        MirCall(
                                                            drainInner.FunctionId,
                                                            [ { Kind =
                                                                  MirPass(
                                                                      0,
                                                                      Take,
                                                                      true,
                                                                      None,
                                                                      { Kind = MirLoadLocal alias
                                                                        Type = inner.TypeId }
                                                                  )
                                                                Type = inner.TypeId } ]
                                                        )
                                                      Type = builtins.I32 }

                                            { block with
                                                Instructions =
                                                    (block.Instructions |> List.take index)
                                                    @ [ MirDeclareLocal(alias, false, inner.TypeId)
                                                        MirStoreLocal(alias, aliasValue)
                                                        block.Instructions[index]
                                                        consumeAlias ]
                                                    @ (block.Instructions |> List.skip (index + 1)) }) })

            Assert.True(changed)
            { body with Functions = functions }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forge generic |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authenticates complete sum retirement until CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } union Packet { Pair(i32, Token), Other(i32, Token) } func Drain(take Token token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Add(i32 left, i32 right): i32 { return left + right; } func Touch(change Packet packet) [noalloc, no_panic, no_trap] { return; } func Make(): Packet { return Packet.Pair(20, Token { Value: 22 }); } func Consume(take Packet packet): i32 { return match packet { .Pair(left, right) => Add(left, Drain(take right)), .Other(left, right) => Add(left, Drain(take right)), }; } export func Main(): i32 { return Consume(take Make()); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rec hasCasePayload (value: MirValue) =
            match value.Kind with
            | MirCasePayload _ -> true
            | MirTransfer(_, _, nested) -> hasCasePayload nested
            | _ -> false

        let mapRetirement
            (change: UncheckedMir -> MirInstruction list -> int -> MirInstruction list)
            (body: UncheckedMir)
            =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if changed then
                                    block
                                else
                                    match
                                        block.Instructions
                                        |> List.tryFindIndexBack (function
                                            | MirRetireLocal _ -> true
                                            | _ -> false)
                                    with
                                    | Some index when
                                        index > 0
                                        && (match block.Instructions[index - 1] with
                                            | MirStoreLocal(_, value) -> hasCasePayload value
                                            | _ -> false)
                                        ->
                                        changed <- true

                                        { block with
                                            Instructions = change body block.Instructions index }
                                    | _ -> block) })

            Assert.True(changed)
            { body with Functions = functions }

        let invalid changes =
            changes
            |> List.iter (fun change ->
                Assert.True(
                    Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement change) generic
                    |> Result.isError
                ))

        invalid
            [ fun _ instructions index -> instructions |> List.removeAt (index - 1) |> List.removeAt (index - 2)
              fun _ instructions index ->
                  let duplicate =
                      match instructions[index - 1] with
                      | MirStoreLocal(_, value) -> value
                      | _ -> failwith "expected case payload move"

                  instructions
                  |> List.mapi (fun current instruction ->
                      if current = index - 3 then
                          match instruction with
                          | MirStoreLocal(local, _) -> MirStoreLocal(local, duplicate)
                          | _ -> failwith "expected case payload move"
                      else
                          instruction)
              fun _ instructions index ->
                  instructions
                  |> List.updateAt
                      (index - 1)
                      (match instructions[index - 1] with
                       | MirStoreLocal(local,
                                       { Kind = MirCasePayload(receiver, caseId, fieldId)
                                         Type = typeId }) ->
                           MirStoreLocal(
                               local,
                               { Kind = MirCasePayload(receiver, CaseId.create (CaseId.value caseId + 1000000), fieldId)
                                 Type = typeId }
                           )
                       | _ -> failwith "expected case payload move")
              fun _ instructions index ->
                  let marker = instructions[index]
                  marker :: (instructions |> List.removeAt index)
              fun body instructions index ->
                  match instructions[index] with
                  | MirRetireLocal(local, typeId) ->
                      let touch =
                          body.Functions
                          |> List.find (fun (function': MirFunction) ->
                              function'.ResultType = builtins.Unit
                              && (match function'.Parameters with
                                  | [ { Role = Ordinary
                                        Mode = Change
                                        Type = parameterType } ] -> parameterType = typeId
                                  | _ -> false))

                      instructions
                      |> List.insertAt
                          index
                          (MirEvaluate
                              { Kind =
                                  MirCall(
                                      touch.FunctionId,
                                      [ { Kind =
                                            MirPass(
                                                0,
                                                Change,
                                                false,
                                                None,
                                                { Kind = MirLoadLocal local
                                                  Type = typeId }
                                            )
                                          Type = typeId } ]
                                  )
                                Type = builtins.Unit })
                  | _ -> failwith "expected sum retirement" ]

        let postRetirementUse _ (instructions: MirInstruction list) index =
            match instructions[index] with
            | MirRetireLocal(local, typeId) ->
                instructions
                |> List.insertAt
                    (index + 1)
                    (MirEvaluate
                        { Kind = MirLoadLocal local
                          Type = typeId })
            | _ -> failwith "expected sum retirement"

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement postRetirementUse) generic
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            function
            | MirRetireLocal _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier requires case proof before payload projection``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let valid =
            Helpers.codegenReadySource
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let input = Maybe.Some(42); return match input { .None => 0, .Some(value) => value, }; }"
            |> Pipeline.value

        let definition = valid.Types |> List.exactlyOne
        let case = definition.Cases |> List.find (fun value -> not value.Fields.IsEmpty)
        let field = case.Fields |> List.exactlyOne
        let function' = valid.Functions |> List.exactlyOne
        let entry = function'.Blocks.Head

        let subjectLocal =
            entry.Instructions
            |> List.choose (function
                | MirStoreLocal(local, value) when value.Type = definition.TypeId -> Some local
                | _ -> None)
            |> List.head

        let forgedPayload =
            { Kind =
                MirCasePayload(
                    { Kind = MirLoadLocal subjectLocal
                      Type = definition.TypeId },
                    case.CaseId,
                    field.FieldId
                )
              Type = field.Type }

        let forged =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              { entry with
                                  Instructions = entry.Instructions @ [ MirEvaluate forgedPayload ] }
                              :: function'.Blocks.Tail } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates typed failure successors and edge values``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { return F() catch { .Bad => 42, }; }"
            |> Pipeline.value

        let main =
            valid.Functions
            |> List.find (fun function' -> function'.FunctionId = valid.MainFunctionId.Value)

        let invokeBlock, target, success, failure =
            main.Blocks
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirInvoke(target, _, success, failure)) -> Some(block, target, success, failure)
                | _ -> None)

        let missingFailureTarget =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = invokeBlock.Id then
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirInvoke(target, arguments, success, _) ->
                                                            MirInvoke(target, arguments, success, BlockId.create 999)
                                                        | terminator -> terminator) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingFailureTarget |> Result.isError)

        let sharedOutcomeTarget =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = invokeBlock.Id then
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirInvoke(target, arguments, success, _) ->
                                                            MirInvoke(target, arguments, success, success)
                                                        | terminator -> terminator) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins sharedOutcomeTarget |> Result.isError)

        let failureType =
            valid.Functions
            |> List.find (fun function' -> function'.FunctionId = target)
            |> _.FailureType
            |> Option.get

        let wrongEdgeValue =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = success then
                                            { block with
                                                Instructions =
                                                    MirEvaluate
                                                        { Kind = MirInvokeFailure invokeBlock.Id
                                                          Type = failureType }
                                                    :: block.Instructions }
                                        else
                                            block) }) }

        match Pipeline.tryAdmitUnchecked builtins wrongEdgeValue with
        | Error message -> Assert.Equal("MIR035 invalid invoke failure edge value", message)
        | Ok _ -> failwith $"forged failure value crossed success edge to bb{BlockId.value failure}"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates nominal Result try edges``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): Result[i32,E] { return Result[i32,E].Ok(42); } func G(): i32 fails E { return try F(); } export func Main(): i32 { return G() catch { .Bad => 0, }; }"
            |> Pipeline.value

        let forged =
            { valid with
                TypeApplications =
                    valid.TypeApplications
                    |> List.map (fun application ->
                        match application.FieldIds with
                        | (source, _) :: rest ->
                            { application with
                                FieldIds = (source, FieldId.create 999) :: rest }
                        | [] -> application) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

        let duplicateParameters =
            { valid with
                TypeTemplates =
                    valid.TypeTemplates
                    |> List.map (fun template ->
                        if template.Definition.Name = "Result" then
                            { template with
                                Parameters =
                                    [ template.Parameters[0]
                                      { template.Parameters[1] with
                                          TypeId = template.Parameters[0].TypeId } ] }
                        else
                            template) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins duplicateParameters |> Result.isError)

        let application = valid.TypeApplications |> List.head

        let builtinApplication =
            { valid with
                TypeApplications =
                    { application with
                        TypeId = builtins.Bool
                        Arguments = builtins.Bool :: application.Arguments.Tail
                        Concrete = false }
                    :: valid.TypeApplications }

        Assert.True(Pipeline.tryAdmitUnchecked builtins builtinApplication |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates Panic call continuations``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let panicking =
            Helpers.codegenReadySource "module Main; func F(): i32 { panic; } export func Main(): i32 { return F(); }"
            |> Pipeline.value

        let main =
            panicking.Functions
            |> List.find (fun function' -> function'.FunctionId = panicking.MainFunctionId.Value)

        let missingEdge =
            { panicking with
                Functions =
                    panicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> main.FunctionId then
                            function'
                        else
                            let invoke =
                                main.Blocks
                                |> List.pick (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(target, arguments, _, _)) -> Some(block, target, arguments)
                                    | _ -> None)

                            let block, target, arguments = invoke

                            { main with
                                Blocks =
                                    [ { block with
                                          Terminator =
                                              Some(
                                                  MirReturn
                                                      { Kind = MirCall(target, arguments)
                                                        Type = main.ResultType }
                                              ) } ] }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingEdge |> Result.isError)

        let swallowed =
            { panicking with
                Functions =
                    panicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> main.FunctionId then
                            function'
                        else
                            let panic =
                                main.Blocks
                                |> List.pick (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(_, _, _, panic)) -> Some panic
                                    | _ -> None)

                            { main with
                                Blocks =
                                    main.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = panic then
                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirReturn
                                                            { Kind = MirInt32Constant 42
                                                              Type = main.ResultType }
                                                    ) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins swallowed |> Result.isError)

        let nestedCall =
            Helpers.codegenReadySource
                "module Main; func F(i32 value): i32 { panic; } export func Main(): i32 { return F(42); }"
            |> Pipeline.value

        let nestedForgery =
            { nestedCall with
                Functions =
                    nestedCall.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nestedCall.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match block.Terminator with
                                        | Some(MirInvokePanic(target, arguments, success, panic)) ->
                                            let nested =
                                                { Kind = MirCall(target, arguments)
                                                  Type = function'.ResultType }

                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirInvokePanic(
                                                            target,
                                                            [ { Kind = MirPass(0, Look, false, None, nested)
                                                                Type = nested.Type } ],
                                                            success,
                                                            panic
                                                        )
                                                    ) }
                                        | _ -> block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins nestedForgery |> Result.isError)

        let nonPanicking =
            Helpers.codegenReadySource
                "module Main; func F(): i32 { return 42; } export func Main(): i32 { return F(); }"
            |> Pipeline.value

        let target =
            nonPanicking.Functions
            |> List.find (fun function' -> function'.FunctionId <> nonPanicking.MainFunctionId.Value)

        let forgedEdge =
            { nonPanicking with
                Functions =
                    nonPanicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nonPanicking.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    [ { Id = BlockId.create 0
                                        Instructions = []
                                        Terminator =
                                          Some(
                                              MirInvokePanic(target.FunctionId, [], BlockId.create 1, BlockId.create 2)
                                          ) }
                                      { Id = BlockId.create 1
                                        Instructions = []
                                        Terminator =
                                          Some(
                                              MirReturn
                                                  { Kind = MirInvokeSuccess(BlockId.create 0)
                                                    Type = function'.ResultType }
                                          ) }
                                      { Id = BlockId.create 2
                                        Instructions = []
                                        Terminator = Some MirPanic } ] }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forgedEdge |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier intersects definite assignment at joins``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let valid = Helpers.codegenReady 1 |> Pipeline.value
        let function' = valid.Functions |> List.exactlyOne
        let local = LocalId.create 999

        let load =
            { Kind = MirLoadLocal local
              Type = builtins.I32 }

        let forged =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              [ { Id = BlockId.create 0
                                  Instructions = []
                                  Terminator =
                                    Some(
                                        MirBranch(
                                            { Kind = MirBooleanConstant true
                                              Type = builtins.Bool },
                                            BlockId.create 1,
                                            BlockId.create 2
                                        )
                                    ) }
                                { Id = BlockId.create 1
                                  Instructions =
                                    [ MirDeclareLocal(local, false, builtins.I32)
                                      MirStoreLocal(
                                          local,
                                          { Kind = MirInt32Constant 1
                                            Type = builtins.I32 }
                                      ) ]
                                  Terminator = Some(MirGoto(BlockId.create 3)) }
                                { Id = BlockId.create 2
                                  Instructions = []
                                  Terminator = Some(MirGoto(BlockId.create 3)) }
                                { Id = BlockId.create 3
                                  Instructions = []
                                  Terminator = Some(MirReturn load) } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``all five MIR states verify into CodegenReady``() =
        let ready = Helpers.codegenReady 42
        Assert.Contains("mir CodegenReady", Pipeline.dump ready)
        Assert.Contains("MirLoadLocal", Pipeline.dump ready)

    [<Fact; Trait("Category", "MIR")>]
    member _.``defer MIR enforces LIFO and erases before CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; export func Main(): i32 { var value = 0; { defer { value = 1; } defer { value = 2; } } return value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let wrongOrder (body: UncheckedMir) =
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
                                                | MirRunCleanups cleanupIds -> MirRunCleanups(List.rev cleanupIds)
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked wrongOrder generic |> Result.isError)

        let forgedCall (body: UncheckedMir) =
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
                                                | MirRegisterCleanup(cleanupId, MirDeferredThunk(_, captures)) ->
                                                    MirRegisterCleanup(
                                                        cleanupId,
                                                        MirDeferredThunk(body.MainFunctionId.Value, captures)
                                                    )
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgedCall generic |> Result.isError)

        let unreachable (body: UncheckedMir) =
            let function' =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId.Value)

            let action =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | MirRegisterCleanup(_, action) -> Some action
                    | _ -> None)

            { body with
                Functions =
                    [ { function' with
                          Blocks =
                              function'.Blocks
                              @ [ { Id = BlockId.create 999
                                    Instructions = [ MirRegisterCleanup(CleanupId.create 999, action) ]
                                    Terminator =
                                      Some(
                                          MirReturn
                                              { Kind = MirInt32Constant 42
                                                Type = builtins.I32 }
                                      ) } ] } ] }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked unreachable generic |> Result.isError)

        let livenessGeneric =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let retireDeferredLocal (body: UncheckedMir) =
            let consume =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId <> body.MainFunctionId.Value)

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> body.MainFunctionId.Value then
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
                                                    | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) as registration when
                                                        captures |> List.exists (fun (_, mode, _, _) -> mode = Look)
                                                        ->
                                                        let source, _, typeId, _ =
                                                            captures |> List.find (fun (_, mode, _, _) -> mode = Look)

                                                        let argument =
                                                            { Kind =
                                                                MirPass(
                                                                    0,
                                                                    Take,
                                                                    true,
                                                                    None,
                                                                    { Kind = MirLoadLocal source
                                                                      Type = typeId }
                                                                )
                                                              Type = typeId }

                                                        [ registration
                                                          MirEvaluate
                                                              { Kind = MirCall(consume.FunctionId, [ argument ])
                                                                Type = typeId } ]
                                                    | instruction -> [ instruction ]) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked retireDeferredLocal livenessGeneric
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            fun instruction ->
                match instruction with
                | MirRegisterCleanup _
                | MirRunCleanups _ -> true
                | _ -> false
        )

        let phaseEscape =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.mapi (fun index block ->
                                    if index = 0 then
                                        { block with
                                            Instructions =
                                                MirRunCleanups [ CleanupId.create 999 ] :: block.Instructions }
                                    else
                                        block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins phaseEscape |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``defer runs for Fail and Panic but bypasses Trap``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; union E { Bad } func F(): i32 fails E { var marker = 0; defer { marker = 7; } fail E.Bad; } func P(): i32 { var marker = 0; defer { marker = 8; } panic; } func T(): i32 { var marker = 0; defer { marker = 9; } trap; } func Maybe(): i32 { if false { panic; } return 1; } func Across(): i32 { var marker = 0; defer { marker = 6; } return Maybe(); } export func Main(): i32 { return Across() + 41; }"
            |> Pipeline.value

        let thunk value =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.collect _.Instructions
                |> List.exists (function
                    | MirStoreLocal(_, { Kind = MirInt32Constant candidate }) -> candidate = value
                    | _ -> false))
            |> _.FunctionId

        let terminalCalls predicate value =
            let target = thunk value

            ready.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> predicate block.Terminator)
            |> List.collect _.Instructions
            |> List.exists (function
                | MirEvaluate { Kind = MirCall(candidate, _) } -> candidate = target
                | _ -> false)

        Assert.True(
            terminalCalls
                (function
                | Some(MirFail _) -> true
                | _ -> false)
                7
        )

        Assert.True(terminalCalls ((=) (Some MirPanic)) 8)
        Assert.True(terminalCalls ((=) (Some MirPanic)) 6)
        Assert.False(terminalCalls ((=) (Some MirTrap)) 9)

    [<Fact; Trait("Category", "MIR")>]
    member _.``CodegenReady requires final Box storage reclaim``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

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
                                        Instructions =
                                            block.Instructions
                                            |> List.filter (function
                                                | MirStorageReclaim _ -> false
                                                | _ -> true) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

        let mutable duplicated = false

        let doubleReclaim =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStorageReclaim _ when not duplicated ->
                                                    duplicated <- true
                                                    [ instruction; instruction ]
                                                | _ -> [ instruction ]) }) }) }

        Assert.True duplicated
        Assert.True(Pipeline.tryAdmitUnchecked builtins doubleReclaim |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged Box aliases and composites``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let boxType =
            ready.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let holder: MirTypeDefinition =
            { TypeId = TypeId.create 999
              Name = "Holder"
              Kind = MirStruct
              Representation = None
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = [] }

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { ready with
                    Types = ready.Types @ [ holder ] }
            |> Result.isError
        )

        let duplicate = LocalId.create 999
        let mutable injected = false

        let aliased =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStoreLocal(source, value) when
                                                    not injected && value.Type = boxType
                                                    ->
                                                    injected <- true

                                                    [ instruction
                                                      MirDeclareLocal(duplicate, false, boxType)
                                                      MirStoreLocal(
                                                          duplicate,
                                                          { Kind = MirLoadLocal source
                                                            Type = boxType }
                                                      ) ]
                                                | _ -> [ instruction ]) }) }) }

        match Pipeline.tryAdmitUnchecked builtins aliased with
        | Error message -> Assert.Contains("MIR056", message)
        | Ok _ -> failwith "forged Box alias reached code generation"

        let forgedFailure =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.Parameters |> List.exists (fun parameter -> parameter.Type = boxType) then
                            { function' with
                                FailureType = Some boxType }
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked builtins forgedFailure with
        | Error message -> Assert.Contains("MIR036", message)
        | Ok _ -> failwith "forged Box failure type reached code generation"

        let authorityContext = Helpers.semanticContext ()
        let authorityBuiltins = Helpers.builtins authorityContext

        let authorityGeneric =
            Helpers.parse
                "module Main; interface Owner { func Observe(Self value, take Box[i32] box): i32; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule authorityContext
            |> Result.bind (EntryPoint.validateExecutable authorityBuiltins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify authorityBuiltins
            |> Helpers.get
            |> Pipeline.lower authorityBuiltins

        let forgeAuthority (authority: UncheckedMir) =
            { authority with
                Interfaces =
                    authority.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        ParameterModes =
                                            method'.ParameterModes
                                            |> List.map (function
                                                | Take -> Look
                                                | mode -> mode) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeAuthority authorityGeneric
            |> Result.isError
        )

        let secondOwner = LocalId.create 995
        let mutable duplicatedInvoke = false

        let duplicateInvoke =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStoreLocal(_, ({ Kind = MirInvokeSuccess _ } as value)) when
                                                    not duplicatedInvoke && value.Type = boxType
                                                    ->
                                                    duplicatedInvoke <- true

                                                    [ instruction
                                                      MirDeclareLocal(secondOwner, false, boxType)
                                                      MirStoreLocal(secondOwner, value) ]
                                                | _ -> [ instruction ]) }) }) }

        match Pipeline.tryAdmitUnchecked builtins duplicateInvoke with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "duplicate Box invoke result reached code generation"

        let returning =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Make(in: Allocator storage): Box[i32] fails AllocError { let box = Box[i32].Create(42); return box; } func Run(in: Allocator storage): i32 fails AllocError { let box = Make(); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let returningBoxType =
            returning.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let mutable reusedAtReturn = false

        let danglingReturn =
            { returning with
                Functions =
                    returning.Functions
                    |> List.map (fun function' ->
                        if function'.ResultType <> returningBoxType then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match
                                            block.Instructions
                                            |> List.tryPick (function
                                                | MirStoreLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) when
                                                    value.Type = returningBoxType
                                                    ->
                                                    Some(local, value)
                                                | _ -> None)
                                        with
                                        | Some(local, value) when not reusedAtReturn ->
                                            reusedAtReturn <- true

                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    @ [ MirStorageReclaim(local, returningBoxType) ]
                                                Terminator = Some(MirReturn value) }
                                        | _ -> block) }) }

        match Pipeline.tryAdmitUnchecked builtins danglingReturn with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "reused Box invoke result escaped through return"

    [<Fact; Trait("Category", "MIR")>]
    member _.``Box Take cannot forge nonretiring Copy metadata``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let boxType =
            ready.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let rec unretire (value: MirValue) =
            let kind =
                match value.Kind with
                | MirPass(index, Take, true, disarm, passed) when value.Type = boxType ->
                    MirPass(index, Take, false, disarm, passed)
                | MirCall(target, arguments) -> MirCall(target, arguments |> List.map unretire)
                | other -> other

            { value with Kind = kind }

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
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) -> MirStoreLocal(local, unretire value)
                                                | MirEvaluate value -> MirEvaluate(unretire value)
                                                | other -> other)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(unretire value)
                                                | MirInvokeNoPanic(target, arguments, success) ->
                                                    MirInvokeNoPanic(target, arguments |> List.map unretire, success)
                                                | other -> other) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``Trap never runs StorageReclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Stop(take Box[i32] box): i32 { trap; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Stop(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let stop =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks |> List.exists (fun block -> block.Terminator = Some MirTrap))

        Assert.DoesNotContain(
            stop.Blocks |> List.collect _.Instructions,
            fun instruction ->
                match instruction with
                | MirStorageReclaim _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``Panic continuation reclaims a live Box``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func MaybePanic(): i32 { if false { panic; } return 0; } func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); let ignored = MaybePanic(); return Consume(take box) + ignored; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let cleanupPanic =
            ready.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> block.Terminator = Some MirPanic)
            |> List.exists (fun block ->
                block.Instructions
                |> List.exists (function
                    | MirStorageReclaim _ -> true
                    | _ -> false))

        Assert.True cleanupPanic

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects phase CFG and result errors``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins
        let valid = Helpers.codegenReady 1 |> Pipeline.value
        let function' = valid.Functions |> List.exactlyOne
        let block = function'.Blocks |> List.exactlyOne

        let badTarget =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              [ { block with
                                    Terminator = Some(MirGoto(BlockId.create 99)) } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins badTarget |> Result.isError)
        Assert.True(Pipeline.tryAdmitUnchecked builtins valid |> Result.isError)

        let missingTerminator =
            { valid with
                Functions =
                    [ { function' with
                          Blocks = [ { block with Terminator = None } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingTerminator |> Result.isError)

        let invalidResult =
            { valid with
                Functions =
                    [ { function' with
                          ResultType = TypeId.create 0 } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidResult |> Result.isError)

        let invalidMainParameter =
            { valid with
                Functions =
                    [ { function' with
                          Parameters =
                              [ { LocalId = LocalId.create 999
                                  Role = Ordinary
                                  Mode = Look
                                  Type = builtins.Allocator } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidMainParameter |> Result.isError)

        let allocatorReady =
            Helpers.codegenReadySource "module Main; export func Main(in: Allocator storage): i32 { return 42; }"
            |> Pipeline.value

        let allocatorFunction = allocatorReady.Functions |> List.exactlyOne
        let allocatorBlock = allocatorFunction.Blocks |> List.exactlyOne
        let allocatorParameter = allocatorFunction.Parameters |> List.exactlyOne

        let invalidAllocatorLocal =
            { allocatorReady with
                Functions =
                    [ { allocatorFunction with
                          Blocks =
                              [ { allocatorBlock with
                                    Instructions =
                                        [ MirDeclareLocal(LocalId.create 998, false, builtins.Allocator)
                                          MirStoreLocal(
                                              LocalId.create 998,
                                              { Kind = MirLoadLocal allocatorParameter.LocalId
                                                Type = builtins.Allocator }
                                          ) ] } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorLocal |> Result.isError)

        let transportedAllocatorReady =
            Helpers.codegenReadySource
                "module Main; func Inspect(in: Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(in: storage); }"
            |> Pipeline.value

        let inspectFunction =
            transportedAllocatorReady.Functions
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorReady.MainFunctionId.Value)

        let replaceInspect replacement =
            { transportedAllocatorReady with
                Functions =
                    transportedAllocatorReady.Functions
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = inspectFunction.FunctionId then
                            replacement
                        else
                            candidate) }

        let invalidAllocatorParameter =
            replaceInspect
                { inspectFunction with
                    Parameters =
                        inspectFunction.Parameters
                        |> List.map (fun parameter -> { parameter with Role = Ordinary }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorParameter |> Result.isError)

        let invalidAllocatorFailure =
            replaceInspect
                { inspectFunction with
                    FailureType = Some builtins.Allocator }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorFailure |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let invalidRecursive =
            { valid with
                Types =
                    [ { TypeId = recursiveTypeId
                        Name = "Recursive"
                        Kind = MirStruct
                        Representation = None
                        MoveOnlyRoot = false
                        MustDropRoot = false
                        NoSendRoot = false
                        NoSuspendRoot = false
                        Fields =
                          [ { FieldId = FieldId.create 999
                              Name = "Self"
                              Type = recursiveTypeId } ]
                        Cases = [] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidRecursive |> Result.isError)
