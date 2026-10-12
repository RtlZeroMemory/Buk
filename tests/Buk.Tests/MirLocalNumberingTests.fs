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

// The raw HIR translator shares semantic leaf owners with MIR and never grants admission.
// Exact expected operands, mixed trees and deep inputs pin its complete traversal.
[<Trait("Slice", "hir"); Trait("Category", "MirIdentity")>]
type HirIdentityRewriteTests() =
    static let template =
        Helpers.bind "module Main; export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> Hir.lower
        |> _.Bodies
        |> List.head

    static let mapping =
        { BoundRewrite.identity with
            Type = TypeId.value >> ((+) 100) >> TypeId.create
            Field = FieldId.value >> ((+) 200) >> FieldId.create
            Case = CaseId.value >> ((+) 300) >> CaseId.create
            Function = FunctionId.value >> ((+) 400) >> FunctionId.create
            Body = BodyId.value >> ((+) 500) >> BodyId.create
            Local = LocalId.value >> ((+) 600) >> LocalId.create
            Cleanup = CleanupId.value >> ((+) 700) >> CleanupId.create
            Interface = InterfaceId.value >> ((+) 800) >> InterfaceId.create
            Range = fun range -> { range with Start = range.Start + 900 } }

    // Builders spell the expected translated identities directly, without invoking the walker.
    static let rows shifted =
        let type' n =
            TypeId.create (n + if shifted then 100 else 0)

        let field n =
            FieldId.create (n + if shifted then 200 else 0)

        let case n =
            CaseId.create (n + if shifted then 300 else 0)

        let target n =
            FunctionId.create (n + if shifted then 400 else 0)

        let local n =
            LocalId.create (n + if shifted then 600 else 0)

        let cleanup n =
            CleanupId.create (n + if shifted then 700 else 0)

        let interface' n =
            InterfaceId.create (n + if shifted then 800 else 0)

        let range n =
            TextRange.create (n + if shifted then 900 else 0) 2

        let item kind : HirExpression =
            { Kind = kind
              Type = type' 3
              Origin = range 1 }

        let operand = item (HirLocal(local 7))

        let edge =
            HirPropagate(HirFailureSetConversion(type' 10, type' 11, [ type' 12, Some(target 13) ]))

        let evidence =
            { Site = UnsafeSiteId.create "Main" "Value" AssumeAlignment (range 14)
              Reason = "caller alignment"
              AssertedProofClasses = Set.singleton AlignmentProof }

        let pattern =
            HirAlternativePattern
                [ HirCasePattern(type' 3, case 5, [ HirBinding(local 7, true, range 4) ])
                  HirProductPattern(
                      type' 3,
                      [ field 4, HirScalarPattern(type' 3, SignedPatternValue 1L, SignedPatternValue 2L) ]
                  ) ]

        let arm: HirMatchArm =
            { Pattern = pattern
              Selection = Some(type' 3)
              Condition = Some operand
              Value = operand
              Origin = range 4 }

        let plan =
            { Orders = [ AtomicAcquireRelease; AtomicAcquire ]
              ResultCases =
                Some
                    { Exchanged = case 5
                      Mismatch = case 6
                      Spurious = Some(case 7) } }

        [ HirConstantParameter(type' 3)
          HirAssociatedConstant
              { Subject = type' 3
                Interface = interface' 9
                Arguments = [ type' 10 ]
                Name = "Length" }
          HirLocal(local 7)
          HirFunctionAddress(target 6)
          HirInterfaceMethodAddress(type' 3, interface' 9, target 6, [ type' 10 ])
          HirTransfer(true, Some(cleanup 8), operand)
          HirPass(0, Take, true, Some(cleanup 8), operand)
          HirCall(target 6, Some(type' 10), Some edge, [ operand ])
          HirCallableCall(operand, Some(type' 10), Some edge, [ operand ])
          HirClosedThunk(target 6, [ field 4, operand ], type' 3, Some(type' 10))
          HirBoxCreate(type' 3, edge, [ operand ])
          HirListReserve(operand, operand, edge)
          HirListAdd(false, operand, operand, type' 3, field 4, field 5, edge)
          HirSmallListSet(operand, operand, operand, type' 3, field 4, field 5, edge)
          HirInterfaceCall(type' 3, interface' 9, target 6, Some(type' 10), Some edge, [ operand ], [ type' 12 ])
          HirOpaquePack(type' 3, operand)
          HirErasedPack(type' 3, interface' 9, operand)
          HirUnary(HirViewFromRaw evidence, operand)
          HirUnary(HirMutViewFromRaw evidence, operand)
          HirUnary(HirRetainedCallbackFinish(target 6), operand)
          HirUnary(HirProcessArgumentCount(target 6), operand)
          HirUnary(HirProcessArgument(target 6), operand)
          HirBinary(operand, HirSpanFromRaw evidence, operand)
          HirBinary(operand, HirMutableSpanFromRaw evidence, operand)
          HirBinary(operand, HirRetainedCallbackStart(target 6), operand)
          HirBinary(operand, HirScopeSpawn(target 6), operand)
          HirBinary(operand, HirStructuredChildStart(target 6), operand)
          HirAtomicOperation(AtomicCompareExchangeWeak, plan, [ operand ])
          HirStructuredCallbackScope(target 6, [ operand ])
          HirMutableSpanGetDisjointMutChecked(operand, operand, type' 3, case 5, case 6, edge)
          HirProduct(type' 3, [ field 4, operand ])
          HirFixedArray [ operand ]
          HirFixedArrayRepeat(operand, DependentExtent(type' 3))
          HirField(operand, field 4)
          HirSumCase(type' 3, case 5, [ operand ])
          HirMatch(operand, local 7, [ arm ], local 8)
          HirBlockValue([ HirAssignment(local 7, operand, range 4) ], operand)
          HirIs(operand, local 7, pattern, local 8, true)
          HirFail(local 7, operand, type' 3, edge)
          HirCatch(operand, local 7, operand, local 8)
          HirAttempt(operand, case 5, case 6, local 7, local 8)
          HirTryResult(operand, case 5, field 4, case 6, field 5, local 7, type' 3, edge)
          HirAwait(AwaitForProtocol(target 6), operand)
          HirScratchAllocator(local 7, DependentExtent(type' 3)) ]
        |> List.map item

    [<Fact>]
    member _.``HIR translation rewrites semantic leaves nested patterns and body headers``() =
        let raw, expected = rows false, rows true

        let body shifted expressions =
            let d offset n = n + if shifted then offset else 0
            let range n = TextRange.create (d 900 n) 2

            { template with
                FunctionId = FunctionId.create (d 400 1)
                BodyId = BodyId.create (d 500 2)
                OwnerTypeId = Some(TypeId.create (d 100 3))
                Parameters =
                    [ { LocalId = LocalId.create (d 600 4)
                        Role = Ordinary
                        Mode = Take
                        Type = TypeId.create (d 100 5)
                        Origin = range 6 } ]
                ResultType = TypeId.create (d 100 7)
                FailureType = Some(TypeId.create (d 100 8))
                TakeFailureDispositions =
                    [ 0,
                      [ Transferred(TypeId.create (d 100 9))
                        Discharged(FunctionId.create (d 400 10))
                        EnvironmentDischarged(TypeId.create (d 100 11))
                        Committed(FunctionId.create (d 400 12))
                        Invoked(TypeId.create (d 100 13))
                        Returned ] ]
                UnsafeCalls =
                    [ { Target = HirUnsafeFunction(FunctionId.create (d 400 14))
                        Origin = range 15
                        Reason = "caller" }
                      { Target = HirUnsafeCallable(TypeId.create (d 100 16))
                        Origin = range 17
                        Reason = "callable" } ]
                Statements =
                    expressions
                    |> List.map (fun value -> HirReturn(LocalId.create (d 600 18), value, range 19))
                Origin = range 20 }

        Assert.Equal<HirBody>(body true expected, HirIdentityRewrite.body mapping (body false raw))
        Assert.Equal<HirBody>(body false raw, HirIdentityRewrite.body BoundRewrite.identity (body false raw))

    [<Fact>]
    member _.``HIR cleanup statements and observing mappings share the same complete walk``() =
        let raw = List.head (rows false)

        let statement =
            HirBlock(
                [ HirUse(
                      CleanupId.create 8,
                      LocalId.create 7,
                      StaticCleanupTarget(FunctionId.create 6),
                      raw,
                      raw.Origin
                  )
                  HirUse(
                      CleanupId.create 9,
                      LocalId.create 10,
                      CallableEnvironmentCleanupTarget(TypeId.create 11),
                      raw,
                      raw.Origin
                  )
                  HirDefer(
                      CleanupId.create 8,
                      FunctionId.create 6,
                      [ LocalId.create 7, Take, TypeId.create 3, Some(CleanupId.create 9) ],
                      raw.Origin
                  )
                  HirIf(
                      raw,
                      [ HirWhile(raw, [ HirContinue raw.Origin ], raw.Origin) ],
                      [ HirLoop([ HirBreak raw.Origin ], raw.Origin) ],
                      raw.Origin
                  )
                  HirAwaitFor(
                      [ HirLocalDeclaration(LocalId.create 7, true, raw, raw.Origin)
                        HirFieldAssignment(raw, raw, raw.Origin)
                        HirExpressionStatement(raw, raw.Origin) ],
                      raw.Origin
                  ) ],
                raw.Origin
            )

        let seen = System.Collections.Generic.HashSet<int>()

        let observing =
            { BoundRewrite.identity with
                Function =
                    fun id ->
                        seen.Add(FunctionId.value id) |> ignore
                        id }

        let body =
            { template with
                Statements = [ statement ] }

        Assert.Equal<HirBody>(body, HirIdentityRewrite.body observing body)
        Assert.Contains(6, seen)
        let moved = HirIdentityRewrite.body mapping body

        match moved.Statements with
        | [ HirBlock(HirUse(cleanup, local, StaticCleanupTarget target, _, origin) :: HirUse(_,
                                                                                             _,
                                                                                             CallableEnvironmentCleanupTarget typeId,
                                                                                             _,
                                                                                             _) :: HirDefer(_,
                                                                                                            deferred,
                                                                                                            captures,
                                                                                                            _) :: _,
                     _) ] ->
            Assert.Equal(CleanupId.create 708, cleanup)
            Assert.Equal(LocalId.create 607, local)
            Assert.Equal(FunctionId.create 406, target)
            Assert.Equal(TypeId.create 111, typeId)
            Assert.Equal(FunctionId.create 406, deferred)

            Assert.Equal<(LocalId * PassingMode * TypeId * CleanupId option) list>(
                [ LocalId.create 607, Take, TypeId.create 103, Some(CleanupId.create 709) ],
                captures
            )

            Assert.Equal(TextRange.create 901 2, origin)
        | _ -> invalidOp "fixture lost its cleanup statements"

    [<Fact>]
    member _.``HIR deep mixed value blocks and patterns use a bounded call stack``() =
        let depth = 20000

        let mutable value: HirExpression =
            { Kind = HirLocal(LocalId.create 1)
              Type = TypeId.create 2
              Origin = TextRange.create 3 1 }

        for _ in 1..depth do
            value <-
                { value with
                    Kind =
                        HirBlockValue(
                            [ HirExpressionStatement(value, value.Origin) ],
                            { value with Kind = HirUnitConstant }
                        ) }

        let mutable pattern = HirBinding(LocalId.create 4, true, TextRange.create 5 1)

        for _ in 1..depth do
            pattern <- HirAlternativePattern [ pattern ]

        let body =
            { template with
                Statements =
                    [ HirExpressionStatement(value, value.Origin)
                      HirExpressionStatement(
                          { value with
                              Kind =
                                  HirIs(
                                      { value with Kind = HirUnitConstant },
                                      LocalId.create 6,
                                      pattern,
                                      LocalId.create 7,
                                      false
                                  ) },
                          value.Origin
                      ) ] }

        let shifted = HirIdentityRewrite.body mapping body

        let mutable node =
            match shifted.Statements.Head with
            | HirExpressionStatement(value, _) -> value
            | _ -> invalidOp "fixture root"

        let mutable count = 0

        while count < depth do
            match node.Kind with
            | HirBlockValue([ HirExpressionStatement(child, origin) ], tail) ->
                Assert.Equal(TextRange.create 903 1, origin)
                Assert.Equal(TypeId.create 102, tail.Type)
                node <- child
                count <- count + 1
            | _ -> invalidOp "deep mixed tree ended early"

        Assert.Equal(HirLocal(LocalId.create 601), node.Kind)

        match shifted.Statements[1] with
        | HirExpressionStatement({ Kind = HirIs(_, _, root, _, _) }, _) ->
            let mutable current = root

            for _ in 1..depth do
                match current with
                | HirAlternativePattern [ child ] -> current <- child
                | _ -> invalidOp "deep pattern ended early"

            Assert.Equal(HirBinding(LocalId.create 604, true, TextRange.create 905 1), current)
        | _ -> invalidOp "fixture pattern root"

    [<Fact>]
    member _.``HIR rewrite equals lowering the same translated bound bodies``() =
        let bound =
            Helpers.bind
                "module Main; func Keep[T](take value: T): T { let held = value; return held; } export func Main(): i32 { let value = match 1 { 1 => 42, other => other, }; return Keep(value); }"
            |> Helpers.get

        let localMapping =
            { BoundRewrite.identity with
                Local = LocalId.value >> ((+) 1000) >> LocalId.create
                Range =
                    fun range ->
                        { range with
                            Start = range.Start + 2000 } }

        let before = Hir.lower bound

        let shifted =
            { bound with
                Module =
                    { bound.Module with
                        Functions = List.map (BoundRewrite.function' localMapping) bound.Module.Functions
                        FunctionTemplates =
                            bound.Module.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Function = BoundRewrite.function' localMapping template.Function }) } }
            |> Hir.lower

        Assert.Equal<HirBody list>(shifted.Bodies, List.map (HirIdentityRewrite.body localMapping) before.Bodies)

        Assert.Equal<HirBody list>(
            shifted.FunctionTemplates |> List.map _.Body,
            before.FunctionTemplates
            |> List.map (_.Body >> HirIdentityRewrite.body localMapping)
        )

    [<Fact>]
    member _.``HIR nested semantic and unsafe coordinate refusals reach their actual owners``() =
        let expression =
            rows false
            |> List.find (fun value ->
                match value.Kind with
                | HirTryResult _ -> true
                | _ -> false)

        let body =
            { template with
                Statements = [ HirExpressionStatement(expression, expression.Origin) ] }

        let rejected =
            { mapping with
                Field = fun _ -> invalidOp "unmapped result field" }

        Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.body rejected body |> ignore)
        |> ignore

        let awaited =
            rows false
            |> List.find (fun value ->
                match value.Kind with
                | HirAwait _ -> true
                | _ -> false)

        let rejected =
            { mapping with
                Function =
                    fun id ->
                        if id = FunctionId.create 6 then
                            invalidOp "unmapped await protocol"
                        else
                            mapping.Function id }

        Assert.Throws<InvalidOperationException>(fun () ->
            HirIdentityRewrite.body
                rejected
                { body with
                    Statements = [ HirExpressionStatement(awaited, awaited.Origin) ] }
            |> ignore)
        |> ignore

        let unsafe =
            rows false
            |> List.find (fun value ->
                match value.Kind with
                | HirUnary(HirViewFromRaw _, _) -> true
                | _ -> false)

        let rejected =
            { mapping with
                Range =
                    fun range ->
                        if range.Start = 14 then
                            invalidOp "unrepresentable unsafe coordinate"
                        else
                            mapping.Range range }

        Assert.Throws<InvalidOperationException>(fun () ->
            HirIdentityRewrite.body
                rejected
                { body with
                    Statements = [ HirExpressionStatement(unsafe, unsafe.Origin) ] }
            |> ignore)
        |> ignore

    [<Fact>]
    member _.``HIR nested unmapped identities and source ranges refuse a complete result``() =
        for expression in rows false do
            let body =
                { template with
                    Statements = [ HirExpressionStatement(expression, expression.Origin) ] }

            let rejecting =
                { mapping with
                    Type = fun _ -> invalidOp "unmapped HIR type" }

            Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.body rejecting body |> ignore)
            |> ignore

        let raw =
            { template with
                Statements = [ HirExpressionStatement(List.head (rows false), TextRange.create 1 2) ] }

        let rejecting =
            { mapping with
                Range = fun _ -> invalidOp "unrepresentable HIR coordinate" }

        Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.body rejecting raw |> ignore)
        |> ignore

    [<Fact>]
    member _.``HIR declaration observations cover implicit roles while references keep their original mappings``() =
        let expressions = rows false
        let raw = List.head expressions

        let body =
            { template with
                Parameters =
                    [ { LocalId = LocalId.create 4
                        Role = Ordinary
                        Mode = Look
                        Type = raw.Type
                        Origin = raw.Origin } ]
                Statements =
                    [ yield!
                          expressions
                          |> List.map (fun value -> HirReturn(LocalId.create 18, value, value.Origin))
                      HirLocalDeclaration(LocalId.create 56, false, raw, raw.Origin)
                      HirUse(
                          CleanupId.create 8,
                          LocalId.create 55,
                          StaticCleanupTarget(FunctionId.create 6),
                          raw,
                          raw.Origin
                      )
                      HirDefer(
                          CleanupId.create 9,
                          FunctionId.create 6,
                          [ LocalId.create 55, Look, raw.Type, Some(CleanupId.create 99) ],
                          raw.Origin
                      ) ] }

        let localRoles = ResizeArray<LocalId * IdentityLocalDeclaration>()
        let cleanupRoles = ResizeArray<CleanupId * IdentityCleanupDeclaration>()

        let observers: IdentityDeclarations =
            { Local = (fun local role -> localRoles.Add(local, role))
              Cleanup = (fun cleanup role -> cleanupRoles.Add(cleanup, role)) }

        let ordinaryCalls, observingCalls = ResizeArray<LocalId>(), ResizeArray<LocalId>()

        let withCalls (calls: ResizeArray<LocalId>) =
            { mapping with
                Local =
                    fun local ->
                        calls.Add local
                        mapping.Local local }

        let ordinary = HirIdentityRewrite.body (withCalls ordinaryCalls) body

        let observing =
            HirIdentityRewrite.bodyWithDeclarations (Some observers) (withCalls observingCalls) body

        Assert.Equal<HirBody>(ordinary, observing)
        Assert.Equal<LocalId list>(List.ofSeq ordinaryCalls, List.ofSeq observingCalls)

        Assert.Equal<Set<IdentityLocalDeclaration>>(
            Set.ofList
                [ IdentityLocalDeclaration.ParameterValue
                  IdentityLocalDeclaration.PatternValue
                  IdentityLocalDeclaration.DefinedValue
                  IdentityLocalDeclaration.MatchSubject
                  IdentityLocalDeclaration.MatchResult
                  IdentityLocalDeclaration.IsSubject
                  IdentityLocalDeclaration.IsResult
                  IdentityLocalDeclaration.FailValue
                  IdentityLocalDeclaration.CatchError
                  IdentityLocalDeclaration.CatchResult
                  IdentityLocalDeclaration.AttemptSuccess
                  IdentityLocalDeclaration.AttemptError
                  IdentityLocalDeclaration.TryValue
                  IdentityLocalDeclaration.ScratchAllocator
                  IdentityLocalDeclaration.ReturnValue
                  IdentityLocalDeclaration.UseValue ],
            localRoles |> Seq.map snd |> Set.ofSeq
        )

        Assert.Equal<(CleanupId * IdentityCleanupDeclaration) list>(
            [ CleanupId.create 708, IdentityCleanupDeclaration.UseCleanup
              CleanupId.create 709, IdentityCleanupDeclaration.DeferCleanup ],
            List.ofSeq cleanupRoles
        )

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
